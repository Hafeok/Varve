// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Varve.Management;
using Varve.Management.Model;
using Varve.Protocol;
using Varve.Protocol.Model;
using Varve.Rdf;
using Varve.Store;
using Varve.Store.Log;
using Varve.Store.ObjectStorage.Model;
using Backend = Varve.Store.ObjectStorage.ObjectStorage;

namespace Varve.Server;

/// <summary>
/// This instance's part in its fleet (ADRs 0163, 0164, 0165, 0168): the
/// system dataset, held as its writer or followed; the grants at the position
/// applied, pinned per request; the datasets, converged to the declarations;
/// the on-demand advance of followers; and the writer directory that tells
/// a write where to go. The system dataset is advanced on the interval; a
/// data follower only when a read arrives (ADR 0164).
/// </summary>
[Contract(typeof(EventDeclarationsMoveToTheManagementPlane.ResumeOnlyFinishesAMove), Role = "the interval loop, which resumes a move a request started and never starts one")]
internal sealed partial class Fleet : IManagementPlane, IManagementAuthority, IDatasetFollowing, IWriterDirectory, IAsyncDisposable
{
    /// <summary>The system dataset's name in the store and under the root: no dataset name can take it (ADR 0093).</summary>
    internal const string SystemName = "_fleet";

    private const string SnapshotKey = "Varve.Server.Fleet.Snapshot";

    private readonly SemaphoreSlim _advance = new(1, 1);
    private readonly ConcurrentDictionary<string, Follow> _follows = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WriterRoute> _routes = new(StringComparer.Ordinal);
    private readonly ServerSettings _settings;
    private readonly ObjectStores? _objects;
    private readonly TimeProvider _clock;
    private readonly ClaimHoldOff _systemHoldOff;
    private readonly ILogger _logger;
    private readonly IHttpContextAccessor _accessor;
    private readonly ManagementOrder _order;
    private readonly ShapesBindings _shapes = new();
    private readonly WriterInstance _instance;
    private readonly bool _mayClaim;
    private readonly string[] _bootstrap;
    private Dataset _system;
    private IAsyncDisposable? _systemStorage;
    private ManagementRole _role;
    private Snapshot _snapshot;
    private bool _placeholder;
    private bool _superseded;

    // The system dataset's warm state, as a standby of it (ADR 0180 point 6).
    private bool _systemAdvanced;
    private bool _systemAdvanceFailed;

    private Fleet(ServerSettings settings, ObjectStores? objects, TimeProvider clock, ILogger logger, IHttpContextAccessor accessor, Dataset system, IAsyncDisposable? storage, ManagementRole role, bool placeholder)
    {
        _settings = settings;
        _objects = objects;
        _clock = clock;
        _systemHoldOff = new ClaimHoldOff(settings.Fleet.FollowInterval, clock, SystemProbeRandomness.Instance);
        _logger = logger;
        _accessor = accessor;
        _order = new ManagementOrder();
        Keys = new IdempotencyKeys(new CommitWindow(settings.Limits.IdempotencyWindow));
        _instance = objects?.Instance ?? new WriterInstance(string.IsNullOrWhiteSpace(settings.ObjectStorage.Instance) ? Environment.MachineName : settings.ObjectStorage.Instance);
        IsFleetOfOne = objects is null;
        _mayClaim = IsFleetOfOne || !string.Equals(settings.Fleet.Writer, "false", StringComparison.OrdinalIgnoreCase);
        _bootstrap = [.. settings.Manage.BootstrapOperators];
        _system = system;
        _systemStorage = storage;
        _role = role;
        _placeholder = placeholder;
        _snapshot = new Snapshot(GrantTable.Empty(_bootstrap), BootstrapState.Absent);
        Datasets = new OpenDatasets(settings, objects, _order, Keys, clock, logger, CatalogueOf);

        // The system dataset's writer warms its keys from the start (ADR 0246).
        if (role == ManagementRole.Writer)
        {
            Datasets.WarmKeys(SystemName, system);
        }
        Instance = new WriterName(_instance.Value);
        Projections = new ValidationProjections(() => Volatile.Read(ref _snapshot).Table.Declarations, Datasets, ReportWait, logger);
        Classifications = new RowClassifications(() => Volatile.Read(ref _snapshot).Table.Declarations, Datasets, ReportWait, logger);
        Inference = new InferenceProjections(() => Volatile.Read(ref _snapshot).Table.Declarations, Datasets, ReportWait, InferenceProjections.Options(settings), logger)
        {
            WithoutMemory = InferenceProjections.NoMemory(settings),
        };
        Entailment = new EntailmentBindingsOfTheFleet(this);
        Validator = new SystemValidator(this);
        Shipping = new Shipping(() => Volatile.Read(ref _snapshot).Table.Declarations, Datasets, objects, settings.Replication, () => System, clock, logger);
    }

    // The source fleets' system datasets beside the copies this fleet serves (ADR 0185 decision 8); none in a fleet of one.
    private ShippedFleets? _shippedFleets;

    /// <inheritdoc />
    public ValueTask<ForeignFleet?> ForeignFleetAsync(DatasetName dataset, Position position, CancellationToken cancellationToken)
    {
        if (_objects is null)
        {
            return default;
        }

        ShippedFleets shipped = LazyInitializer.EnsureInitialized(ref _shippedFleets, () => new ShippedFleets(_objects, Datasets));
        return shipped.OfAsync(dataset, position, cancellationToken);
    }

    /// <summary>The shippers of the datasets this instance ships (ADR 0184).</summary>
    internal Shipping Shipping { get; }

    /// <summary>The datasets' TBox bindings as a query reads them, and their schema caches (ADRs 0193, 0194).</summary>
    internal EntailmentBindingsOfTheFleet Entailment { get; }

    /// <summary>How long a read of a report graph waits for its projection before <c>validation-behind</c> (ADR 0174).</summary>
    internal static readonly TimeSpan ReportWait = TimeSpan.FromSeconds(2);

    /// <summary>The validation projections of the datasets held here (ADR 0174).</summary>
    internal ValidationProjections Projections { get; }

    /// <summary>The classification projections of the datasets held here (ADR 0233).</summary>
    internal RowClassifications Classifications { get; }

    /// <summary>The inference projections of the datasets held here, the seam of tier 2 (ADR 0195).</summary>
    internal InferenceProjections Inference { get; }

    // Whether a dataset's catalogue graphs take writes at the applied position
    // (ADR 0167). Moving is unconfirmed while this instance follows the system
    // dataset and its last advance failed: a cancel may be in force that it
    // has not seen (ADR 0167, amended for #254).
    private EventCatalogueState CatalogueOf(string dataset) =>
        Volatile.Read(ref _snapshot).Table.Declarations.Datasets.TryGetValue(dataset, out DatasetDeclaration? declared)
            ? declared.EventDeclarations switch
            {
                EventDeclarationState.Moved => EventCatalogueState.Frozen,
                EventDeclarationState.Moving => System.IsFollower && Volatile.Read(ref _systemAdvanceFailed) ? EventCatalogueState.Unconfirmed : EventCatalogueState.Frozen,
                _ => EventCatalogueState.Open,
            }
            : EventCatalogueState.Open;

    /// <summary>
    /// Whether <paramref name="dataset"/>'s event declarations are moving at the
    /// applied position: a write to it advances the system follower once
    /// before its grants are pinned (ADR 0167, amended for #254).
    /// </summary>
    internal bool IsMoving(DatasetName dataset) =>
        Volatile.Read(ref _snapshot).Table.Declarations.Datasets.TryGetValue(dataset.Value, out DatasetDeclaration? declared)
        && declared.EventDeclarations == EventDeclarationState.Moving;

    /// <summary>Whether the fleet is this instance alone: no object store, so no follower and no forwarding.</summary>
    internal bool IsFleetOfOne { get; }

    /// <summary>The declared datasets, as this instance holds them.</summary>
    internal OpenDatasets Datasets { get; }

    /// <summary>The client idempotency keys this instance honours as a writer (ADR 0246).</summary>
    internal IdempotencyKeys Keys { get; }

    // ---- start ----

    /// <summary>
    /// Opens the system dataset in this instance's role, records the bootstrap
    /// operators when it is the first writer or <paramref name="recordBootstrap"/>
    /// asks, applies the declarations, and opens the datasets they place here.
    /// </summary>
    internal static Task<Fleet> StartAsync(ServerSettings settings, bool recordBootstrap, TimeProvider clock, ILogger logger, IHttpContextAccessor accessor, CancellationToken cancellationToken) =>
        StartAsync(settings, ObjectStores.From(settings.ObjectStorage, clock), recordBootstrap, clock, logger, accessor, cancellationToken);

    /// <summary>
    /// As above, over <paramref name="objects"/> rather than the store the
    /// settings name: the seam a test uses to run a fleet in one process, on
    /// an in-memory store under a clock it steps (#332). Null is a fleet of one.
    /// </summary>
    internal static async Task<Fleet> StartAsync(ServerSettings settings, ObjectStores? objects, bool recordBootstrap, TimeProvider clock, ILogger logger, IHttpContextAccessor accessor, CancellationToken cancellationToken)
    {
        Fleet fleet;

        try
        {
            fleet = await OpenSystemAsync(settings, objects, clock, logger, accessor, cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            objects?.Dispose();
            throw;
        }

        try
        {
            if (fleet._role == ManagementRole.Writer)
            {
                await fleet.RecordBootstrapAsync(recordBootstrap, cancellationToken).ConfigureAwait(false);
            }
            else if (recordBootstrap)
            {
                throw new InvalidOperationException("--record-bootstrap is the system writer's: this instance follows the system dataset (ADR 0163 point 7).");
            }

            await fleet.AdvanceAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
            await fleet.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        return fleet;
    }

    private static async Task<Fleet> OpenSystemAsync(ServerSettings settings, ObjectStores? objects, TimeProvider clock, ILogger logger, IHttpContextAccessor accessor, CancellationToken cancellationToken)
    {
        DatasetOptions options = new() { Clock = clock, Name = SystemName };

        if (objects is null && settings.DatasetsRoot is { Length: > 0 } root)
        {
            // A fleet of one on the file backend: the system dataset under the root.
            FileStorage files = await FileStorage.OpenAsync(new DatasetDirectory(Path.Combine(root, SystemName)), new FileStorageOptions { Clock = clock }, cancellationToken).ConfigureAwait(false);

            try
            {
                bool exists = !(await files.Log.ReadManifestAsync(cancellationToken).ConfigureAwait(false)).IsEmpty;
                Dataset system = exists
                    ? await Dataset.OpenAsync(files, options, cancellationToken).ConfigureAwait(false)
                    : await Dataset.CreateAsync(files, new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false);
                return new Fleet(settings, null, clock, logger, accessor, system, files, ManagementRole.Writer, placeholder: false);
            }
            catch
            {
                await files.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        if (objects is null)
        {
            // No root and no store: management lives as long as the process.
            FleetLog.MemoryOnly(logger);
            Dataset memory = await Dataset.CreateAsync(new MemoryStorage(), new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false);
            return new Fleet(settings, null, clock, logger, accessor, memory, null, ManagementRole.Writer, placeholder: false);
        }

        if (settings.Fleet.WriterSet is { } set ? await StartsSystemAsync(objects, set, cancellationToken).ConfigureAwait(false) : IsSystemWriter(settings, objects.Instance))
        {
            (Dataset system, Backend storage) = await ClaimSystemAsync(settings, objects, options, cancellationToken).ConfigureAwait(false);
            return new Fleet(settings, objects, clock, logger, accessor, system, storage, ManagementRole.Writer, placeholder: false);
        }

        (Dataset? followed, Backend? tailing) = await FollowSystemAsync(objects, options, cancellationToken).ConfigureAwait(false);

        if (followed is null)
        {
            // The writer has not created it yet: an empty stand-in until it has.
            Dataset empty = await Dataset.CreateAsync(new MemoryStorage(), new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false);
            return new Fleet(settings, objects, clock, logger, accessor, empty, null, ManagementRole.Follower, placeholder: true);
        }

        return new Fleet(settings, objects, clock, logger, accessor, followed, tailing, ManagementRole.Follower, placeholder: false);
    }

    // The start rule for the system dataset's writer set (ADR 0179 point 13,
    // ADR 0180 point 3): the preferred writer claims an empty or released
    // record; a member claims its own record, or one whose holder is not a
    // member. Otherwise a member starts as a standby, and a non-member follows.
    private static async Task<bool> StartsSystemAsync(ObjectStores objects, IReadOnlyList<string> set, CancellationToken cancellationToken)
    {
        string instance = objects.Instance.Value;

        if (!set.Contains(instance, StringComparer.Ordinal))
        {
            return false;
        }

        WriterRecord? record = await objects.ReadWriterAsync(SystemName, cancellationToken).ConfigureAwait(false);

        if (record is null || record.Released is not null)
        {
            return set[0] == instance;
        }

        return record.Holder.Value == instance || !set.Contains(record.Holder.Value, StringComparer.Ordinal);
    }

    /// <summary>Whether this instance is a standby of the system dataset: in its writer set, and not writing it.</summary>
    internal bool IsSystemStandby => _settings.Fleet.WriterSet is { } set && set.Contains(_instance.Value, StringComparer.Ordinal) && _role != ManagementRole.Writer;

    /// <summary>
    /// Whether this instance is a warm standby of the system dataset (ADR
    /// 0180 point 6): it follows it, its last advance succeeded and followed
    /// one since it opened, and its projection has caught up.
    /// </summary>
    internal bool IsSystemWarm => IsSystemStandby && !_placeholder && System is { IsFollower: true } system
        && _systemAdvanced && !_systemAdvanceFailed && system.ProjectionPosition == system.Head;

    private static bool IsSystemWriter(ServerSettings settings, WriterInstance instance) => settings.Fleet.Writer switch
    {
        null => true,
        { } writer when string.Equals(writer, "true", StringComparison.OrdinalIgnoreCase) => true,
        { } writer when string.Equals(writer, "false", StringComparison.OrdinalIgnoreCase) => false,
        { } writer => string.Equals(writer, instance.Value, StringComparison.Ordinal),
    };

    private static async Task<(Dataset, Backend)> ClaimSystemAsync(ServerSettings settings, ObjectStores objects, DatasetOptions options, CancellationToken cancellationToken)
    {
        WriterAddress? address = settings.Fleet.InternalUrl is { } url ? new WriterAddress(url) : null;
        Backend storage = await objects.OpenAsync(SystemName, ObjectStorageAccess.Write, address, cancellationToken).ConfigureAwait(false);

        try
        {
            bool held = !(await storage.Log.ReadManifestAsync(cancellationToken).ConfigureAwait(false)).IsEmpty;
            Dataset system = held
                ? await Dataset.OpenAsync(storage, options, cancellationToken).ConfigureAwait(false)
                : await Dataset.CreateAsync(storage, new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false);
            return (system, storage);
        }
        catch
        {
            await storage.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    private static async Task<(Dataset?, Backend?)> FollowSystemAsync(ObjectStores objects, DatasetOptions options, CancellationToken cancellationToken)
    {
        if (!await objects.ExistsAsync(SystemName, cancellationToken).ConfigureAwait(false))
        {
            return (null, null);
        }

        Backend storage = await objects.OpenAsync(SystemName, ObjectStorageAccess.ReadOnly, null, cancellationToken).ConfigureAwait(false);

        try
        {
            return (await Dataset.OpenFollowerAsync(storage, options, cancellationToken).ConfigureAwait(false), storage);
        }
        catch
        {
            await storage.DisposeAsync().ConfigureAwait(false);
            throw;
        }
    }

    // The first writer of an empty system dataset records the configured
    // bootstrap operators; --record-bootstrap records them again, replacing
    // what is recorded, as an explicit system commit (ADR 0163 point 7).
    private async Task RecordBootstrapAsync(bool replace, CancellationToken cancellationToken)
    {
        List<string> recorded;

        using (DatasetView view = _system.Pin())
        {
            recorded = [.. DeclarationReader.Read(view).Bootstrap];
        }

        bool empty = _system.Head.Value == 0;

        if ((!empty && !replace) || (empty && _bootstrap.Length == 0))
        {
            return;
        }

        RdfTerm graph = ManagementVocabulary.BootstrapGraph;
        RdfTerm predicate = RdfTerm.Iri(Encoding.UTF8.GetBytes(ManagementVocabulary.Namespace + "bootstrapOperator"));
        CommitRequestBuilder request = new()
        {
            ExpectedPosition = _system.Head,
            Metadata = new CommitMetadata { Cause = RdfTerm.Literal(Encoding.UTF8.GetBytes(replace ? "varve serve --record-bootstrap" : "varve serve: the first system writer")) },
        };

        foreach (string principal in recorded)
        {
            request = request.Retract(graph, predicate, RdfTerm.Literal(Encoding.UTF8.GetBytes(principal)), graph);
        }

        foreach (string principal in _bootstrap)
        {
            request = request.Assert(graph, predicate, RdfTerm.Literal(Encoding.UTF8.GetBytes(principal)), graph);
        }

        CommitResult result = await _system.CommitAsync(request, cancellationToken).ConfigureAwait(false);

        if (result.Outcome is not (CommitOutcome.Committed or CommitOutcome.NoChange))
        {
            throw new InvalidOperationException("The bootstrap operators were not recorded: " + result.Outcome + ".");
        }

        FleetLog.BootstrapRecorded(_logger, _bootstrap.Length, result.Position.Value);
    }

    // ---- the management plane ----

    /// <summary>The system dataset, as this instance holds it.</summary>
    public Dataset System => Volatile.Read(ref _system);

    /// <summary>
    /// The head of every dataset this server holds open, the system dataset's
    /// first: what the idle test after a checkpoint compares (ADR 0244 point 6).
    /// </summary>
    internal IReadOnlyList<Position> Heads()
    {
        List<Position> heads = [System.Head];
        Datasets.HeadsInto(heads);
        return heads;
    }

    /// <summary>The grants pinned for this request, or the applied ones outside a request.</summary>
    public GrantTable Table => Pinned().Table;

    /// <summary>The validator of commits to the system dataset (ADR 0166).</summary>
    public ICommitValidator Validator { get; }

    // The runs of each dataset's event move here, one at a time (#254).
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _moveRuns = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public IDisposable? TryEnterMove(DatasetName dataset)
    {
        SemaphoreSlim run = _moveRuns.GetOrAdd(dataset.Value, static _ => new SemaphoreSlim(1, 1));
        return run.Wait(0) ? new MoveRun(run) : null;
    }

    /// <inheritdoc />
    public async ValueTask<IDisposable> EnterMoveAsync(DatasetName dataset, CancellationToken cancellationToken)
    {
        SemaphoreSlim run = _moveRuns.GetOrAdd(dataset.Value, static _ => new SemaphoreSlim(1, 1));

        while (!run.Wait(0, CancellationToken.None))
        {
            if (Advancing is { } advancing)
            {
                // A test orders the wait against the run it waits for: it is
                // held here, and tries again when it is let go.
                await advancing(FleetPause.MoveRunWait, cancellationToken).ConfigureAwait(false);
                continue;
            }

            await run.WaitAsync(cancellationToken).ConfigureAwait(false);
            break;
        }

        return new MoveRun(run);
    }

    private sealed class MoveRun(SemaphoreSlim run) : IDisposable
    {
        private int _ended;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _ended, 1) == 0)
            {
                run.Release();
            }
        }
    }

    /// <summary>
    /// A test's seam, null in production: awaited at the start of every
    /// advance, before the advance takes its turn, and while a move request
    /// waits for a run of its dataset's move in progress. An event move's run
    /// advances at each of its steps, so a test holds a run between two steps
    /// here and orders other requests between them (#254).
    /// </summary>
    internal Func<FleetPause, CancellationToken, ValueTask>? Advancing { get; set; }

    /// <summary>Where <see cref="Advancing"/> holds a flow.</summary>
    internal enum FleetPause
    {
        /// <summary>At the start of an advance.</summary>
        Advance,

        /// <summary>A move request, waiting for a run of its dataset's move in progress.</summary>
        MoveRunWait,
    }

    /// <summary>
    /// A test's seam, null in production: when it answers true, the system
    /// dataset's validator refuses the write, as it refuses a declaration it
    /// does not accept, and nothing is committed (#254).
    /// </summary>
    internal Func<bool>? RefusingManagementWrites { get; set; }

    // The system dataset's validator, refusing as a test asks.
    private sealed class SystemValidator(Fleet fleet) : ICommitValidator
    {
        private readonly RdfTerm[] _refusal = [RdfTerm.Iri("urn:x-varve:management-write-refused"u8)];
        private readonly ManagementValidator _declarations = new();

        public ValidationVerdict Validate(IQuadSource proposed, QuadDelta delta) =>
            fleet.RefusingManagementWrites?.Invoke() == true ? ValidationVerdict.Reject(_refusal) : _declarations.Validate(proposed, delta);
    }

    public ManagementStatus Status
    {
        get
        {
            Snapshot current = Volatile.Read(ref _snapshot);
            Dataset system = System;
            long epoch = _systemStorage is Backend { Writer: { } record } ? record.Epoch.Value : 0;
            string? address = _role == ManagementRole.Writer
                ? _settings.Fleet.InternalUrl
                : _routes.TryGetValue(SystemName, out WriterRoute route) ? route.Address : null;
            return new ManagementStatus(_role, epoch, current.Table.Position, new ManagementPosition(Math.Max(system.Head.Value, current.Table.Position.Value)), current.Bootstrap, address) { Instance = _instance.Value };
        }
    }

    // ---- the authority ----

    /// <summary>The position the grants of this request are at.</summary>
    public ManagementPosition Applied => Pinned().Table.Position;

    /// <summary>The grants in force now, which a request pins at its start (ADR 0163 point 3).</summary>
    internal Snapshot Current => Volatile.Read(ref _snapshot);

    /// <summary>Pins <paramref name="snapshot"/> for the request: every check it makes uses those grants.</summary>
    internal static void Pin(HttpContext context, Snapshot snapshot) => context.Items[SnapshotKey] = snapshot;

    private Snapshot Pinned() => _accessor.HttpContext?.Items[SnapshotKey] as Snapshot ?? Volatile.Read(ref _snapshot);

    /// <summary>
    /// The validators a data write carries, authorised at the request's pinned
    /// management position: the order of positions (ADR 0165); the freeze of
    /// the catalogue graphs once the dataset's event declarations are moving or
    /// moved there (ADR 0167); and the dataset's shapes bindings at that
    /// position (ADR 0169).
    /// </summary>
    public ICommitValidator OrderOf(DatasetName dataset, ManagementPosition authorised)
    {
        ICommitValidator validator = _order.Validator(dataset, authorised);
        Declarations declarations = Pinned().Table.Declarations;

        // Unconfirmed is the dataset's own validator's to refuse, as management-behind (#254).
        if (declarations.Datasets.TryGetValue(dataset.Value, out DatasetDeclaration? declared) && declared.EventDeclarations != EventDeclarationState.InDataset
            && CatalogueOf(dataset.Value) != EventCatalogueState.Unconfirmed)
        {
            validator = new OrderAndShapes(validator, new EventCatalogueFreeze(dataset));
        }

        return _shapes.GateOf(dataset, declarations) is { } gate ? new OrderAndShapes(validator, gate) : validator;
    }

    /// <inheritdoc />
    public IReadOnlyList<RdfTerm>? CheckBindings(Declarations proposed) =>
        ShapesBindings.Check(proposed, name => Datasets.TryResolve(name, out Dataset? dataset) ? dataset : null);

    /// <inheritdoc />
    public IReadOnlyList<UntestedTarget> UntestedTargets(Declarations proposed) => CompatibilityPage.Untested(proposed);

    /// <inheritdoc />
    public async ValueTask<CopyRefusal?> CheckCopiesAsync(Declarations proposed, CancellationToken cancellationToken)
    {
        if (_objects is null)
        {
            return null;
        }

        foreach ((string name, DatasetDeclaration declared) in proposed.Datasets)
        {
            if (declared.CopyOf is not { } copy)
            {
                continue;
            }

            try
            {
                if (await _objects.CopyContradictionAsync(name, copy, cancellationToken).ConfigureAwait(false) is { } detail)
                {
                    return new CopyRefusal(new DatasetName(name), new RefusalDetail(detail));
                }
            }
            catch (Exception error) when (error is IOException or global::System.Net.Http.HttpRequestException or TimeoutException or InvalidDataException)
            {
                // The store was not read, so this instance cannot see it. Readiness reports a contradiction once applied.
            }
        }

        return null;
    }

    /// <inheritdoc />
    public BindingDescription? DescribeBinding(DatasetName dataset, RdfTerm binding)
    {
        GrantTable table = Pinned().Table;
        return ShapesBindings.Describe(dataset, binding, table.Declarations, table.Position, Datasets.TryResolve(dataset, out Dataset? held) ? held : null);
    }

    /// <inheritdoc />
    public TBoxBindingDescription? DescribeTBoxBinding(DatasetName dataset, RdfTerm binding)
    {
        GrantTable table = Pinned().Table;
        if (!table.Declarations.Datasets.TryGetValue(dataset.Value, out DatasetDeclaration? declared))
        {
            return null;
        }

        for (int i = 0; i < declared.TBoxBindings.Count; i++)
        {
            TBoxBindingDeclaration tbox = declared.TBoxBindings[i];
            if (!tbox.Node.Equals(binding))
            {
                continue;
            }

            Varve.Sparql.Entailment.Model.FullReadGraphs? reads = Datasets.TryResolve(dataset, out Dataset? held) ? Entailment.FullReadsOf(dataset, held, i) : null;
            return new TBoxBindingDescription(tbox, table.Position, reads);
        }

        return null;
    }

    /// <inheritdoc />
    public async ValueTask<Action<System.Text.Json.Utf8JsonWriter>?> DescribeHandoverAsync(DatasetName dataset, CancellationToken cancellationToken)
    {
        if (_objects is null
            || !Volatile.Read(ref _snapshot).Table.Declarations.Datasets.TryGetValue(dataset.Value, out DatasetDeclaration? declared)
            || declared.Storage != StorageKind.ObjectStorage)
        {
            return null;
        }

        WriterRecord? record = await _objects.ReadWriterAsync(dataset.Value, cancellationToken).ConfigureAwait(false);
        (_, bool warm) = Datasets.StandbyOf(dataset);
        return json => WriteHandover(json, record, warm, declared);
    }

    // The writer epoch, warm, the writer set and the epoch history (ADR 0180
    // point 7), in the lease command's names (ADR 0179 point 11).
    private static void WriteHandover(System.Text.Json.Utf8JsonWriter json, WriterRecord? record, bool warm, DatasetDeclaration declared)
    {
        json.WriteNumber("epoch", record?.Epoch.Value ?? 0);
        json.WriteBoolean("warm", warm);

        if (record?.Released is { } released)
        {
            json.WriteString("released", Commands.ObjectLease.Shown(released));
        }

        json.WriteStartObject("writerSet");

        if (declared.PlacedOn is { } placed)
        {
            json.WriteString("placedOn", placed);
        }

        json.WriteStartArray("standbyOn");

        foreach (string standby in declared.StandbyOn)
        {
            json.WriteStringValue(standby);
        }

        json.WriteEndArray();
        json.WriteBoolean("automaticHandover", declared.AutomaticHandover);
        json.WriteEndObject();
        json.WriteStartArray("history");

        foreach (EpochClaim claim in record?.History ?? [])
        {
            json.WriteStartObject();
            json.WriteNumber("epoch", claim.Epoch.Value);
            json.WriteString("holder", claim.Holder.Value);
            json.WriteString("trigger", Commands.ObjectLease.Shown(claim.Trigger));

            // Where the holder answers: the automation asks it before a takeover (ADR 0181 point 2).
            if (claim.Address is { } address)
            {
                json.WriteString("address", address.Value);
            }

            if (claim.Released is { } reason)
            {
                json.WriteString("released", Commands.ObjectLease.Shown(reason));
            }

            json.WriteEndObject();
        }

        json.WriteEndArray();
    }

    /// <inheritdoc />
    public async ValueTask<TakeoverOutcome?> TakeoverAsync(DatasetName? dataset, TakeoverEpoch epoch, CancellationToken cancellationToken)
    {
        if (_objects is null)
        {
            return null;
        }

        // Inside the advance, so that no round switches the dataset's storage under the claim.
        await _advance.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (dataset is not { } name)
            {
                return await TakeOverSystemAsync(epoch, cancellationToken).ConfigureAwait(false);
            }

            if (!Volatile.Read(ref _snapshot).Table.Declarations.Datasets.TryGetValue(name.Value, out DatasetDeclaration? declared))
            {
                return new TakeoverOutcome(TakeoverRefusal.HandoverOff, new TakeoverEpoch(0));
            }

            Placement placement = new(_instance, _mayClaim, _role == ManagementRole.Writer, IsFleetOfOne);
            TakeoverOutcome outcome = await Datasets.TakeoverAsync(name.Value, epoch, declared, placement, cancellationToken).ConfigureAwait(false);

            if (outcome.Refusal == TakeoverRefusal.None)
            {
                _routes.TryRemove(name.Value, out _);
            }

            return outcome;
        }
        finally
        {
            _advance.Release();
        }
    }

    /// <inheritdoc />
    public async ValueTask<PromotionAnswer?> PromoteAsync(DatasetName dataset, PromotionAsk ask, CancellationToken cancellationToken)
    {
        if (_objects is null)
        {
            return null;
        }

        // Inside the advance, as a takeover is: no round switches the dataset's storage under the claim.
        await _advance.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            if (!Volatile.Read(ref _snapshot).Table.Declarations.Datasets.TryGetValue(dataset.Value, out DatasetDeclaration? declared))
            {
                return new PromotionAnswer(PromotionRefusal.NotAReplica, new TakeoverEpoch(0), new Position(0));
            }

            Placement placement = new(_instance, _mayClaim, _role == ManagementRole.Writer, IsFleetOfOne);
            PromotionAnswer answer = await Datasets.PromoteAsync(dataset.Value, ask, declared, placement, cancellationToken).ConfigureAwait(false);

            if (answer.Refusal == PromotionRefusal.None)
            {
                _routes.TryRemove(dataset.Value, out _);
                Volatile.Read(ref _shippedFleets)?.Forget(dataset);
            }

            return answer;
        }
        finally
        {
            _advance.Release();
        }
    }

    // The system dataset's takeover (ADR 0179 point 13), by the same rules.
    private async Task<TakeoverOutcome> TakeOverSystemAsync(TakeoverEpoch from, CancellationToken cancellationToken)
    {
        WriterRecord? record = await _objects!.ReadWriterAsync(SystemName, cancellationToken).ConfigureAwait(false);
        long now = record?.Epoch.Value ?? 0;

        if (_settings.Fleet.WriterSet is not { } set)
        {
            return new TakeoverOutcome(TakeoverRefusal.HandoverOff, new TakeoverEpoch(now));
        }

        if (!set.Contains(_instance.Value, StringComparer.Ordinal))
        {
            return new TakeoverOutcome(TakeoverRefusal.NotInWriterSet, new TakeoverEpoch(now));
        }

        // A trigger late or repeated for an old epoch is a visible no-op, whoever holds the dataset now (ADR 0179 point 10).
        if (record is null || now != from.Value)
        {
            return new TakeoverOutcome(TakeoverRefusal.EpochMoved, new TakeoverEpoch(now));
        }

        if (!IsSystemWarm || _systemStorage is not Backend storage)
        {
            return new TakeoverOutcome(TakeoverRefusal.Cold, new TakeoverEpoch(now));
        }

        bool won = await ClaimSystemInPlaceAsync(storage, record, ClaimTrigger.Probe, cancellationToken).ConfigureAwait(false);
        now = (await _objects.ReadWriterAsync(SystemName, cancellationToken).ConfigureAwait(false))?.Epoch.Value ?? now;
        return new TakeoverOutcome(won ? TakeoverRefusal.None : TakeoverRefusal.EpochMoved, new TakeoverEpoch(now));
    }

    /// <summary>The highest management position <paramref name="dataset"/>'s log records, as this writer knows (ADR 0165).</summary>
    internal ManagementPosition Recorded(DatasetName dataset) => _order.Highest(dataset);

    /// <summary>
    /// Advances the system dataset once, when this instance follows it,
    /// compiles the grants at the position reached when it moved, and converges
    /// the datasets to the declarations there.
    /// </summary>
    public async ValueTask<ManagementPosition> AdvanceAsync(CancellationToken cancellationToken)
    {
        if (Advancing is { } advancing)
        {
            await advancing(FleetPause.Advance, cancellationToken).ConfigureAwait(false);
        }

        await _advance.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            await StepAsync(cancellationToken).ConfigureAwait(false);
            return Volatile.Read(ref _snapshot).Table.Position;
        }
        finally
        {
            _advance.Release();
        }
    }

    private async Task StepAsync(CancellationToken cancellationToken)
    {
        await FollowSystemOnceAsync(cancellationToken).ConfigureAwait(false);
        Dataset system = System;
        Snapshot current = Volatile.Read(ref _snapshot);
        bool changed = system.Head.Value != current.Table.Position.Value || current.Bootstrap == BootstrapState.Absent;

        if (changed)
        {
            Declarations declarations;

            using (DatasetView view = system.Pin())
            {
                declarations = DeclarationReader.Read(view);
            }

            current = new Snapshot(GrantTable.Compile(declarations, new ManagementPosition(system.Head.Value), _bootstrap), BootstrapOf(declarations.Bootstrap));
            Volatile.Write(ref _snapshot, current);
        }

        Placement placement = new(_instance, _mayClaim, _role == ManagementRole.Writer, IsFleetOfOne);
        await Datasets.ReconcileAsync(current.Table.Declarations, current.Table.Position, placement, cancellationToken).ConfigureAwait(false);

        // The validation projections follow the bindings in force and the datasets held (ADR 0174).
        foreach (DatasetEntry entry in Datasets.List())
        {
            Projections.Reconcile(entry.Name);
            Classifications.Reconcile(entry.Name);
            Shipping.Reconcile(entry.Name);
        }
    }

    private BootstrapState BootstrapOf(IReadOnlyList<string> recorded)
    {
        if (recorded.Count == 0)
        {
            return BootstrapState.Absent;
        }

        HashSet<string> configured = new(_bootstrap, StringComparer.Ordinal);
        return configured.SetEquals(recorded) ? BootstrapState.Recorded : BootstrapState.Mismatch;
    }

    // The follower's one advance: the stand-in is replaced once the writer
    // has created the system dataset, a superseded writer follows from then
    // on, and a follower refreshes.
    private async Task FollowSystemOnceAsync(CancellationToken cancellationToken)
    {
        if (_objects is null)
        {
            return;
        }

        DatasetOptions options = new() { Clock = _clock, Name = SystemName };

        if (_role == ManagementRole.Writer && _systemStorage is Backend { Writer: { } held } writing && !writing.IsSuperseded)
        {
            // An idle writer makes no write to learn it was superseded: it
            // reads its record on the interval (ADR 0136; the handover ADR's
            // point 9, a mistaken second writer).
            if (await _objects.ReadWriterAsync(SystemName, cancellationToken).ConfigureAwait(false) is { } record && record.Epoch > held.Epoch)
            {
                _superseded = true;
            }
        }

        if (_role == ManagementRole.Writer && (_superseded || _systemStorage is Backend { IsSuperseded: true }))
        {
            // A mistaken second writer, or a successor: this instance is
            // superseded, reports it, and follows (ADR 0136). A member of the
            // writer set rejoins it as a standby instead (ADR 0179 point 10).
            bool member = _settings.Fleet.WriterSet is { } set && set.Contains(_instance.Value, StringComparer.Ordinal);

            if (member)
            {
                FleetLog.Rejoined(_logger);
            }
            else
            {
                FleetLog.Superseded(_logger);
            }

            _role = member ? ManagementRole.Follower : ManagementRole.Superseded;
            _superseded = false;
            await SwapSystemAsync(null, null).ConfigureAwait(false);
            _placeholder = true;
        }

        if (_placeholder)
        {
            (Dataset? followed, Backend? tailing) = await FollowSystemAsync(_objects, options, cancellationToken).ConfigureAwait(false);

            if (followed is null)
            {
                return;
            }

            await SwapSystemAsync(followed, tailing).ConfigureAwait(false);
            _placeholder = false;
            return;
        }

        if (System.IsFollower)
        {
            try
            {
                await System.AdvanceAsync(cancellationToken).ConfigureAwait(false);
                _systemAdvanced = true;
                _systemAdvanceFailed = false;

                // A chunk of a newer epoch means the system writer changed (ADR 0179 point 12).
                if (_systemStorage is Backend { AdoptedEpoch: { } adopted } && _routes.TryGetValue(SystemName, out WriterRoute route) && adopted.Value > route.Epoch)
                {
                    _routes.TryRemove(SystemName, out _);
                }
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                // The grants stay at the last applied position (ADR 0163 point 8).
                _systemAdvanceFailed = true;
                FleetLog.AdvanceFailed(_logger, SystemName, error.Message);
            }

            if (IsSystemStandby)
            {
                await RaceForSystemAsync(cancellationToken).ConfigureAwait(false);
            }
        }
    }

    // A standby of the system dataset reads its writer record on the
    // interval, and claims a release its reason lets it race for, in place
    // (ADR 0179 point 13, ADR 0180 point 4). A loser follows again.
    private async Task RaceForSystemAsync(CancellationToken cancellationToken)
    {
        // Held off after a claim that failed against the store (ADR 0163, amended 2026-11-10).
        if (_systemHoldOff.Round())
        {
            return;
        }

        if (_systemStorage is not Backend storage
            || await _objects!.ReadWriterAsync(SystemName, cancellationToken).ConfigureAwait(false) is not { Released: { } reason } record
            || !MemberDecision.ReleaseRace.Races(reason, _settings.Fleet.WriterSet![0] == _instance.Value, IsSystemWarm))
        {
            return;
        }

        await ClaimSystemInPlaceAsync(storage, record, ClaimTrigger.Abdication, cancellationToken).ConfigureAwait(false);
    }

    // The system dataset claimed in place from the epoch the record showed;
    // a loser follows it again, since its storage may no longer refresh.
    private async Task<bool> ClaimSystemInPlaceAsync(Backend storage, WriterRecord record, ClaimTrigger trigger, CancellationToken cancellationToken)
    {
        WriterAddress? address = _settings.Fleet.InternalUrl is { } url ? new WriterAddress(url) : null;
        bool won;

        try
        {
            won = await System.TakeWriteAsync(
                claim => storage.ClaimInPlaceAsync(_instance, address, SystemProbeRandomness.Instance, trigger, record.Epoch, claim),
                cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            FleetLog.AdvanceFailed(_logger, SystemName, error.Message);
            _systemHoldOff.Failed();
            won = false;
        }

        if (won)
        {
            _systemHoldOff.Succeeded();
            _role = ManagementRole.Writer;
            _routes.TryRemove(SystemName, out _);
            Datasets.WarmKeys(SystemName, System);
            string why = record.Released is { } reason ? Commands.ObjectLease.Shown(reason) : Commands.ObjectLease.Shown(trigger);
            FleetLog.ClaimedSystem(_logger, storage.Epoch?.Value ?? 0, why);
            return true;
        }

        (Dataset? followed, Backend? tailing) = await FollowSystemAsync(_objects!, new DatasetOptions { Clock = _clock, Name = SystemName }, cancellationToken).ConfigureAwait(false);

        if (followed is not null)
        {
            await SwapSystemAsync(followed, tailing).ConfigureAwait(false);
        }

        return false;
    }

    private async Task SwapSystemAsync(Dataset? next, IAsyncDisposable? storage)
    {
        next ??= await Dataset.CreateAsync(new MemoryStorage(), new DatasetId(Guid.NewGuid()), new DatasetOptions { Clock = _clock, Name = SystemName }).ConfigureAwait(false);
        Dataset previous = Interlocked.Exchange(ref _system, next);
        _systemAdvanced = false;
        _systemAdvanceFailed = false;
        IAsyncDisposable? previousStorage = Interlocked.Exchange(ref _systemStorage, storage);
        await previous.DisposeAsync().ConfigureAwait(false);

        if (previousStorage is not null)
        {
            await previousStorage.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The interval loop (ADR 0164): the system dataset is advanced, and the
    /// datasets converged, every <c>Varve:Fleet:FollowInterval</c>.
    /// </summary>
    internal async Task RunAsync(CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(_settings.Fleet.FollowInterval, _clock, stopping).ConfigureAwait(false);
                await TickAsync(stopping).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                return;
            }
            catch (Exception error)
            {
                FleetLog.AdvanceFailed(_logger, SystemName, error.Message);
            }
        }
    }

    /// <summary>
    /// One round of the interval loop, without its wait: the system dataset is
    /// advanced and the datasets converged, then the event moves this instance
    /// can finish alone are resumed. A test drives it to order a round against
    /// requests (#254).
    /// </summary>
    internal async Task TickAsync(CancellationToken cancellationToken)
    {
        await AdvanceAsync(cancellationToken).ConfigureAwait(false);
        await ResumeMovesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Finishes a move of a dataset's event declarations (ADR 0167): set by
    /// the host once its protocol is composed. Null leaves every move to the
    /// request that started it.
    /// </summary>
    internal Func<DatasetName, CancellationToken, Task<bool>>? Resume { get; set; }

    // A move this instance can finish alone: it writes the system dataset and
    // the dataset both (ADR 0167 point 3). Run on the interval, outside the
    // advance, which the move itself takes.
    private async Task ResumeMovesAsync(CancellationToken cancellationToken)
    {
        if (Resume is not { } resume || _role != ManagementRole.Writer)
        {
            return;
        }

        foreach ((string name, DatasetDeclaration declared) in Volatile.Read(ref _snapshot).Table.Declarations.Datasets)
        {
            DatasetName dataset = new(name);

            if (declared.EventDeclarations == EventDeclarationState.Moving && Datasets.RoleOf(dataset) == DatasetRole.Writer)
            {
                bool moved = await resume(dataset, cancellationToken).ConfigureAwait(false);
                FleetLog.MoveResumed(_logger, name, moved);
            }
        }
    }

    // ---- following ----

    public async ValueTask FollowAsync(DatasetName name, Dataset dataset, Position? atLeast, CancellationToken cancellationToken)
    {
        if (!dataset.IsFollower)
        {
            return;
        }

        Follow follow = _follows.GetOrAdd(name.Value, static _ => new Follow());
        long now = _clock.GetTimestamp();

        if (atLeast is not { } wanted || wanted <= dataset.Head)
        {
            if (_clock.GetElapsedTime(Volatile.Read(ref follow.Last), now) < _settings.Fleet.FollowInterval)
            {
                return;
            }
        }

        await follow.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            // Another read advanced it while this one waited.
            if ((atLeast is not { } again || again <= dataset.Head) && _clock.GetElapsedTime(Volatile.Read(ref follow.Last), now) < _settings.Fleet.FollowInterval)
            {
                return;
            }

            await dataset.AdvanceAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref follow.Last, _clock.GetTimestamp());

            // A chunk of a newer epoch means the writer changed: the route is read again (ADR 0179 point 12).
            if (Datasets.AdoptedEpochOf(name) is { } adopted && _routes.TryGetValue(name.Value, out WriterRoute route) && adopted > route.Epoch)
            {
                _routes.TryRemove(name.Value, out _);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // The read is served at what is applied; Varve-Min-Position still
            // refuses it when that is too little.
            FleetLog.AdvanceFailed(_logger, name.Value, error.Message);
        }
        finally
        {
            follow.Gate.Release();
        }
    }

    // ---- the writer directory ----

    public WriterName Instance { get; }

    public async ValueTask<WriterRoute> RouteAsync(WriterTarget target, CancellationToken cancellationToken)
    {
        string name;

        if (target.Dataset is { } dataset)
        {
            if (Datasets.RoleOf(dataset) is not (DatasetRole.Follower or DatasetRole.Standby))
            {
                // Written here, or not held here at all: served, or not found, here.
                return WriterRoute.Local;
            }

            // A replica has no writer to route to (ADR 0185 decision 3). Never kept: a promotion ends it.
            switch (Datasets.ReplicaOf(dataset))
            {
                case ReplicaState.Replica:
                    return new WriterRoute(WriterRouteKind.Replica, null, 0);
                case ReplicaState.PromotionIncomplete:
                    return new WriterRoute(WriterRouteKind.PromotionIncomplete, null, 0);
            }

            name = dataset.Value;
        }
        else
        {
            if (_role == ManagementRole.Writer)
            {
                return WriterRoute.Local;
            }

            name = SystemName;
        }

        if (_routes.TryGetValue(name, out WriterRoute known))
        {
            return known;
        }

        WriterRecord? record = await _objects!.ReadWriterAsync(name, cancellationToken).ConfigureAwait(false);
        WriterRoute route = RouteOf(record);

        // No writer is never kept: the next write reads the record again, the request being the event (ADR 0179 point 12).
        if (route.Kind != WriterRouteKind.NoWriter)
        {
            _routes[name] = route;
        }

        return route;
    }

    /// <summary>
    /// The writer record's holder by its instance name, read from the store,
    /// whatever this instance's role (ADR 0242); null when the record is
    /// absent or released, or names this instance.
    /// </summary>
    public async ValueTask<WriterHolder?> HolderAsync(WriterTarget target, CancellationToken cancellationToken)
    {
        if (_objects is null)
        {
            return null;
        }

        WriterRecord? record = await _objects.ReadWriterAsync(target.Dataset is { } dataset ? dataset.Value : SystemName, cancellationToken).ConfigureAwait(false);
        return record is null || record.Released is not null || record.Holder == _instance
            ? null
            : new WriterHolder(record.Holder.Value, record.Epoch.Value);
    }

    private WriterRoute RouteOf(WriterRecord? record)
    {
        if (record is null)
        {
            return new WriterRoute(WriterRouteKind.NoWriter, null, 0);
        }

        long epoch = record.Epoch.Value;
        EpochClaim? claim = record.History.Count > 0 ? record.History[^1] : null;

        if (record.Released is not null || claim?.Address is not { } address || record.Holder == _instance)
        {
            return new WriterRoute(WriterRouteKind.NoWriter, null, epoch);
        }

        return new WriterRoute(WriterRouteKind.Remote, address.Value, epoch);
    }

    public void Stale(WriterTarget target) => _routes.TryRemove(target.Dataset?.Value ?? SystemName, out _);

    public async ValueTask DisposeAsync()
    {
        await Shipping.DisposeAsync().ConfigureAwait(false);

        if (Volatile.Read(ref _shippedFleets) is { } shippedFleets)
        {
            await shippedFleets.DisposeAsync().ConfigureAwait(false);
        }
        await Projections.DisposeAsync().ConfigureAwait(false);
        await Classifications.DisposeAsync().ConfigureAwait(false);
        await Inference.DisposeAsync().ConfigureAwait(false);
        await Datasets.DisposeAsync().ConfigureAwait(false);
        await _system.DisposeAsync().ConfigureAwait(false);

        if (_systemStorage is not null)
        {
            await _systemStorage.DisposeAsync().ConfigureAwait(false);
        }

        _objects?.Dispose();
        _advance.Dispose();

        foreach (Follow follow in _follows.Values)
        {
            follow.Dispose();
        }
    }

    /// <summary>The grants in force at one position, and the bootstrap state there.</summary>
    internal sealed record Snapshot(GrantTable Table, BootstrapState Bootstrap);

    private sealed class Follow : IDisposable
    {
        internal readonly SemaphoreSlim Gate = new(1, 1);
        internal long Last;

        public void Dispose() => Gate.Dispose();
    }

    private static partial class FleetLog
    {
        [LoggerMessage(EventId = 10, Level = LogLevel.Warning, Message = "Neither Varve:DatasetsRoot nor Varve:ObjectStorage is set: the management plane's system dataset is in memory, and every declaration is lost when the process stops (ADR 0163).")]
        internal static partial void MemoryOnly(ILogger logger);

        [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "Recorded {Count} bootstrap operators at system position {Position} (ADR 0163 point 7).")]
        internal static partial void BootstrapRecorded(ILogger logger, int count, long position);

        [LoggerMessage(EventId = 12, Level = LogLevel.Error, Message = "A newer writer holds the system dataset: this instance is superseded, follows it, and is not ready (ADR 0136).")]
        internal static partial void Superseded(ILogger logger);

        [LoggerMessage(EventId = 13, Level = LogLevel.Warning, Message = "Advancing '{Name}' failed; it serves what it applied: {Reason}")]
        internal static partial void AdvanceFailed(ILogger logger, string name, string reason);

        [LoggerMessage(EventId = 15, Level = LogLevel.Warning, Message = "A newer writer holds the system dataset: this instance rejoins its writer set as a standby (ADR 0179 point 10).")]
        internal static partial void Rejoined(ILogger logger);

        [LoggerMessage(EventId = 16, Level = LogLevel.Information, Message = "This standby claimed the system dataset in place at epoch {Epoch}, on {Reason} (ADR 0179 point 13).")]
        internal static partial void ClaimedSystem(ILogger logger, long epoch, string reason);

        [LoggerMessage(EventId = 14, Level = LogLevel.Information, Message = "Resumed the move of '{Name}''s event declarations to the management plane; moved: {Moved} (ADR 0167).")]
        internal static partial void MoveResumed(ILogger logger, string name, bool moved);
    }
}
