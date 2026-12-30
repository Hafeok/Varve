// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Varve.Rdf;
using Varve.Store.Log;

namespace Varve.Store;

/// <summary>How a <see cref="Dataset"/> is opened.</summary>
public sealed class DatasetOptions
{
    /// <summary>
    /// The clock the sequencer reads. Required: the store never reads the
    /// machine's clock itself, which is what lets two machines fed the same
    /// requests produce the same log bytes (ADR 0011).
    /// </summary>
    public required TimeProvider Clock { get; init; }

    /// <summary>The most body bytes one record carries; a larger commit is several records (ADR 0013).</summary>
    public ByteCount MaxRecordBytes { get; init; } = new(1 << 20);

    /// <summary>The size past which the active segment is sealed and a new one begun (ADR 0018).</summary>
    public ByteCount SegmentBytes { get; init; } = new(64L << 20);

    /// <summary>
    /// Pre-commit validators bound to the dataset: run on every <c>Data</c>
    /// commit, in order, before the request's own (ADR 0058). Each sees the
    /// same pair as a request validator — the proposed state and the delta —
    /// and may reject; every accepting validator's attachment is recorded.
    /// </summary>
    public IReadOnlyList<ICommitValidator> Validators { get; init; } = [];

    /// <summary>
    /// How much the default projection holds in memory before maintenance
    /// writes it to <c>derived/</c> as a run (ADR 0070); below it, opening
    /// replays it from the log. It is counted in **memtable entries**: one
    /// per quad asserted or retracted, and one per term the memtable's
    /// dictionary adds. Measured on .NET 10, an entry holds about 215 bytes
    /// for a quad's six order keys and about 90 for a short term, so the
    /// default of 1,000,000 is roughly 100 to 220 MiB. A follower is opened
    /// again once its memtable has grown by this much since it opened (ADR
    /// 0164 point 5), so it bounds a follower's memory too.
    /// </summary>
    public QuadCount MemtableLimit { get; init; } = new(1_000_000);

    /// <summary>
    /// How many of the newest commits' entries the commit index holds in
    /// memory (ADR 0089): between this and twice this, once there are that
    /// many; maintenance writes the rest to <c>derived/</c>. 4,096 by default:
    /// 320 KiB to 640 KiB of entries, whatever the length of the log; enough
    /// that what reads near the head — the next commit, a subscriber keeping up,
    /// as-of reads within the soak's checkpoint interval of 1,000 — reads memory,
    /// and few enough that a blob of the oldest half is written once in every
    /// 4,096 commits.
    /// </summary>
    public int CommitCache { get; init; } = 4096;

    /// <summary>
    /// The most bytes of extents' seek directories the dataset holds in
    /// memory (ADR 0240). A format-5 extent's seek directory is what an as-of
    /// read inside its set's window finds a key's intervals through: 48
    /// bytes per 128 rows within, and 8 per 128 rows of each column. It grows
    /// with the set's history, so it is read when such a read needs it, kept
    /// here, the least recently used out first, and never held with the set.
    /// 32 MiB by default; zero keeps none, and every such read reads its
    /// directories again. A read is never wrong for it.
    /// </summary>
    public ByteCount SeekDirectoryCache { get; init; } = new(32L << 20);

    /// <summary>
    /// Whether the dataset runs its own maintenance — memtable flushes and
    /// disk merges — on a task it owns, off the sequencer (ADR 0070, ADR 0042's
    /// amendment). <see cref="MaintenanceMode.Background"/> by default, except
    /// in a browser, where it is <see cref="MaintenanceMode.Off"/> until 6c.
    /// With it off, <see cref="Dataset.MaintainAsync"/> runs it when the caller
    /// asks.
    /// </summary>
    public MaintenanceMode Maintenance { get; init; } = OperatingSystem.IsBrowser() ? MaintenanceMode.Off : MaintenanceMode.Background;

    /// <summary>
    /// When the dataset writes checkpoints on its own, as maintenance
    /// (ADR 0078). <see cref="CheckpointPolicy.Never"/> by default.
    /// </summary>
    public CheckpointPolicy Checkpoints { get; init; } = CheckpointPolicy.Never;

    /// <summary>
    /// How the writer merges its extent sets in the background, as maintenance
    /// (ADR 0158, ADR 0159). <see cref="ExtentMergePolicy.Default"/>: fan-out
    /// 4, sets capped at <see cref="ExtentMergePolicy.DefaultMaxSetBytes"/>.
    /// </summary>
    public ExtentMergePolicy ExtentMerges { get; init; } = ExtentMergePolicy.Default;

    /// <summary>
    /// The dataset's name as the host knows it: the <c>db.namespace</c>
    /// dimension of every measurement on the <c>Varve.Store</c> meter (ADR
    /// 0112). The id when the host gives none.
    /// </summary>
    public string? Name { get; init; }

    /// <summary>
    /// How the sequencer groups the commits that queue while a write is in
    /// flight into one write with one flush (ADR 0124). Unset, it follows the
    /// storage's durability: <see cref="GroupCommitOptions.Default"/> on a
    /// durable backend, where a batch shares one flush, and
    /// <see cref="GroupCommitOptions.Off"/> on <see cref="Durability.None"/>,
    /// which has no flush to share. Set, it applies on every backend.
    /// </summary>
    public GroupCommitOptions? GroupCommit { get; init; }

    /// <summary>
    /// Test seam: the write window the reader allows for a torn batch (ADR
    /// 0124), <see cref="LogFormat.WriteWindowBytes"/> unless a test of I6 on
    /// logs written one commit at a time asks for the strict reading, 0.
    /// </summary>
    internal long TornWindow { get; set; } = LogFormat.WriteWindowBytes;

    /// <summary>Test seam: the bytes of log whose bodies an open's scan keeps for its replay (ADR 0244); 8 MiB.</summary>
    internal long OpenBodiesBudget { get; set; } = 8L << 20;

    /// <summary>Test seam: what a checkpoint holds of its window's terms before it spills them (ADR 0244); 16 MiB.</summary>
    internal long CheckpointTermSpillBytes { get; set; } = 16L << 20;

    /// <summary>Test seam: the derived version extent sets are written in — 5 (ADR 0177), or 4 for a dataset an earlier release wrote.</summary>
    internal ushort ExtentVersion { get; set; } = DerivedFormat.ExtentVersion;

    /// <summary>Test seam: awaited after a merge has written its set and before it takes the gate to swap (ADR 0158).</summary>
    internal Func<CancellationToken, ValueTask>? BeforeMergeSwap { get; set; }

    /// <summary>Test seam: throws from the default projection at the positions it returns true for.</summary>
    internal Func<long, bool>? DefaultProjectionFault { get; set; }

    /// <summary>Test seam: true fails the next spill of the memtable to a local run, as a failing disk would.</summary>
    internal Func<bool>? SpillFault { get; set; }

    /// <summary>
    /// Test seam: whether the process's memory load has reached the GC's
    /// high-load threshold; unset, the GC's own measure, which respects a
    /// container's memory limit (ADR 0179 point 6).
    /// </summary>
    internal Func<bool>? MemoryLoadHigh { get; set; }
}

/// <summary>
/// An event-sourced dataset: an append-only log of commits, a default quad
/// projection kept at the head, and reads at any closed position.
/// </summary>
/// <remarks>
/// <para>
/// **The log is the source of truth** (spec §3). A commit is appended, made
/// durable and closed before anything else happens to it; the default
/// projection is then brought to it before the call returns, so
/// <see cref="Pin"/> directly after <see cref="CommitOutcome.Committed"/>
/// observes the commit (§7, ADR 0016).
/// </para>
/// <para>
/// **One sequencer** takes requests one at a time (ADR 0011). Reads never wait
/// for it: a read captures an immutable version and holds it.
/// </para>
/// </remarks>
public sealed partial class Dataset : IAsyncDisposable
{
    private readonly IStorage _storage;
    private readonly DatasetOptions _options;
    private readonly TermDictionary _dictionary;
    private LogWriter _writer;
    private readonly StoreMetrics _metrics;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _damaged = new(StringComparer.Ordinal);
    private readonly SemaphoreSlim _sequencer = new(1, 1);
    private readonly Lock _signalGate = new();
    private readonly Dictionary<Quad, bool> _pending = [];
    private readonly SeekDirectoryCache _seekDirectories;
    private TaskCompletionSource _headAdvanced = NewSignal();
    private volatile State _state;
    private string? _broken;

    // Set when a batch's append failed against the storage (ADR 0124 point 3).
    private volatile bool _appendFailed;
    private volatile string? _steppedDown;
    private volatile bool _disposing;

    // An append failed, so the writer's idea of the log's tail is not to be
    // trusted: the next write recovers it in place, as an open would (ADR
    // 0214 point 2), and until then nothing is staged against it.
    private bool _writerSuspect;
    private volatile bool _storageFull;

    private Dataset(IStorage storage, DatasetId id, DatasetOptions options, TermDictionary dictionary, LogWriter writer, State state)
    {
        _storage = storage;
        Id = id;
        _options = options;
        _dictionary = dictionary;
        _writer = writer;
        _state = state;
        _metrics = new StoreMetrics(options.Name ?? id.ToString());
        _seekDirectories = new SeekDirectoryCache(options.SeekDirectoryCache);
    }

    /// <summary>The bytes of extents' seek directories held in memory, for the gauge (ADR 0240): at most <see cref="DatasetOptions.SeekDirectoryCache"/>.</summary>
    internal long SeekDirectoryBytes => _seekDirectories.Bytes.Value;

    /// <summary>Test seam: how many seek directories have been read from their extents.</summary>
    internal long SeekDirectoryLoadsForTests() => _seekDirectories.Loads;

    /// <summary>The bytes of every commit's records in the log, for the gauge (ADR 0112).</summary>
    internal long LogBytes => _state.LogBytesAt(_state.Head);

    /// <summary>The bytes of the runs and checkpoints held open, for the gauge (ADR 0112).</summary>
    internal long DerivedBytes
    {
        get
        {
            State state = _state;
            long bytes = 0;

            foreach (Run run in state.Index.Runs)
            {
                bytes += run.Blob?.Blob.Length.Value ?? 0;
            }

            foreach (Checkpoint checkpoint in state.Checkpoints)
            {
                bytes += checkpoint.Owned.Blob.Length.Value;
            }

            return bytes;
        }
    }

    /// <summary>The dataset's id, as its manifest records it (ADR 0072).</summary>
    public DatasetId Id { get; }

    /// <summary>The readable head: the position of the last closed commit.</summary>
    public Position Head => new(_state.Head);

    /// <summary>
    /// True in the failed state: the default projection could not reach the
    /// head. <see cref="Pin"/> throws and commits are unavailable until
    /// <see cref="RebuildDefaultProjectionAsync"/> succeeds (spec §7).
    /// </summary>
    public bool IsFailed => _state.Failed is not null;

    /// <summary>
    /// Whether a batch's append failed against the storage, with its retries
    /// spent, so that the writer refuses every later commit until the dataset
    /// is opened again (ADR 0124 point 3). A host whose dataset has a standby
    /// releases the writer epoch then, for <c>storage-error</c>, so that the
    /// standby need not wait for the re-open (ADR 0179 point 6).
    /// </summary>
    public bool AppendFailed => _appendFailed;

    /// <summary>
    /// Steps the writer down for <paramref name="reason"/>, as its host does
    /// when it releases the writer epoch (ADR 0179 point 6): every commit not
    /// yet appended, queued or later, is refused with
    /// <see cref="WriterSteppedDownException"/>, and nothing in it is written.
    /// A batch already being appended finishes. Reads go on.
    /// </summary>
    /// <param name="reason">The release reason as the writer record names it.</param>
    public void StepDown(string reason)
    {
        ArgumentException.ThrowIfNullOrEmpty(reason);
        _steppedDown = reason;
    }

    /// <summary>Why the writer stepped down, or null while it commits (<see cref="StepDown"/>).</summary>
    public string? SteppedDown => _steppedDown;

    /// <summary>
    /// The position the default projection has applied (spec §7): the head,
    /// since a commit's records and its projection are one step of the
    /// sequencer, except where the projection failed and the head went on
    /// to be refused. The admin API reports it beside the head (ADR 0106).
    /// </summary>
    public Position ProjectionPosition => new(_state.Index.Position);

    /// <summary>What the storage promises once a commit returns.</summary>
    public Durability Durability => _storage.Log.Durability;

    /// <summary>The settings at the head.</summary>
    public DatasetSettings Settings => _state.SettingsAt(_state.Head);

    /// <summary>Test seam: the dictionary's counters at the head.</summary>
    internal (long Canonical, long Blank) CountersForTests() => (_state.CanonicalAt(_state.Head), _state.BlankAt(_state.Head));

    /// <summary>Test seam: the clock the dataset was opened with.</summary>
    internal TimeProvider ClockForTests() => _options.Clock;

    /// <summary>Test seam: the commit index of the current state (ADR 0089).</summary>
    internal CommitIndex CommitsForTests() => _state.Commits;

    /// <summary>Test seam: the storage the dataset was opened on.</summary>
    internal IStorage StorageForTests() => _storage;

    internal long MemtableForTests() => _state.Index.MemtableCount;

    // The most the memtable held while the open replayed the log.
    private long _openMemtablePeak;

    /// <summary>Test seam: the most entries the memtable held while this dataset's open replayed the log (ADR 0244).</summary>
    internal long OpenMemtablePeakForTests() => _openMemtablePeak;

    /// <summary>Test seam: the bytes of the log's records after <paramref name="from"/> up to <paramref name="to"/>.</summary>
    internal long LogBytesBetween(long from, long to) => _state.LogBytesAt(to) - _state.LogBytesAt(from);

    /// <summary>The positions that have a checkpoint, ascending.</summary>
    public IReadOnlyList<Position> Checkpoints
    {
        get
        {
            Checkpoint[] checkpoints = _state.Checkpoints;
            Position[] positions = new Position[checkpoints.Length];

            for (int i = 0; i < positions.Length; i++)
            {
                positions[i] = new Position(checkpoints[i].Position);
            }

            return positions;
        }
    }

    /// <summary>
    /// Creates a dataset in empty storage: writes its manifest, with the id
    /// the caller gives (ADR 0072), and opens it.
    /// </summary>
    /// <exception cref="InvalidOperationException">The storage already holds a dataset, or part of one.</exception>
    public static async ValueTask<Dataset> CreateAsync(IStorage storage, DatasetId id, DatasetOptions options, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ValidateOptions(options);

        if (!(await storage.Log.ReadManifestAsync(cancellationToken).ConfigureAwait(false)).IsEmpty
            || (await storage.Log.ListSegmentsAsync(cancellationToken).ConfigureAwait(false)).Count > 0)
        {
            throw new InvalidOperationException("The storage already holds a dataset; open it with Dataset.OpenAsync.");
        }

        await storage.Log.WriteManifestAsync(LogFormat.EncodeManifest(id), cancellationToken).ConfigureAwait(false);
        return await OpenAsync(storage, options, cancellationToken).ConfigureAwait(false);
    }

    // What the open finds closed it takes as committed, and committed means
    // closed and flushed: the newest segment's tail may be records whose
    // flush failed in a process that then closed or reopened the dataset
    // (ADR 0214 point 2). It is flushed before anything is built on it: a
    // commit index, a checkpoint, an answer. On a backend that flushes with
    // fsync; an object store's chunks are durable when acknowledged.
    [DesignDecision(typeof(FileBackendFailureInjection.AnOpenFlushesWhatItAdopts), Scope = ExceptionScope.Boundary)]
    private static async ValueTask FlushWhatTheOpenAdoptsAsync(ISegmentStore log, LogScan scan, CancellationToken cancellationToken)
    {
        if (log.Durability == Durability.Synchronised && scan.Segments.Count > 0 && scan.Segments[^1] is { IsSealed: false } newest)
        {
            await log.FlushAsync(newest.Id, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Opens a dataset: checks its manifest, verifies the log's chain (refusing
    /// one that does not verify), ignores a torn or unclosed tail, and builds
    /// the dictionary and the default projection from the newest valid
    /// checkpoint and the log after it (ADR 0072).
    /// </summary>
    /// <remarks>
    /// Every record and commit header is read; bodies are read only after the
    /// newest checkpoint that names this log, so opening costs the log since
    /// that checkpoint.
    /// </remarks>
    /// <exception cref="LogVerificationException">The log does not verify.</exception>
    /// <exception cref="UnsupportedFormatException">The log is of a format this build does not read.</exception>
    /// <exception cref="InvalidOperationException">The storage holds no dataset.</exception>
    public static ValueTask<Dataset> OpenAsync(IStorage storage, DatasetOptions options, CancellationToken cancellationToken = default) =>
        OpenAsync(storage, options, follower: false, cancellationToken);

    // The open of a writer and of a follower. A follower writes no run: what
    // it replays is bounded by its writer's catalog, not by its own flushes
    // (ADR 0164 point 5).
    private static async ValueTask<Dataset> OpenAsync(IStorage storage, DatasetOptions options, bool follower, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ValidateOptions(options);

        ReadOnlyMemory<byte> manifest = await storage.Log.ReadManifestAsync(cancellationToken).ConfigureAwait(false);

        if (manifest.IsEmpty)
        {
            if ((await storage.Log.ListSegmentsAsync(cancellationToken).ConfigureAwait(false)).Count == 0)
            {
                throw new InvalidOperationException("The storage holds no dataset; create one with Dataset.CreateAsync.");
            }

            throw new LogVerificationException(0, "The log has segments and no manifest.");
        }

        DatasetId id = LogFormat.DecodeManifest(manifest.Span);
        long[] candidates = await CheckpointPositionsAsync(storage.Derived, cancellationToken).ConfigureAwait(false);

        // Bodies are read only after what derived/ claims to hold: the
        // projection's persisted state, or the newest checkpoint. A claim that
        // turns out stale reads the bodies it needs later, one by one.
        var claimed = await DerivedFormat.TryReadStateAsync(storage.Derived, StateName, id, cancellationToken).ConfigureAwait(false);
        var catalog = await ExtentCatalog.TryReadAsync(storage.Derived, id, cancellationToken).ConfigureAwait(false);
        long bodiesAfter = Math.Max(Math.Max(candidates.Length > 0 ? candidates[0] : 0, claimed?.Header.To ?? 0), catalog?.Header.To ?? 0);

        // The commit index is read against the log as the scan passes it:
        // nothing the size of the log is held (ADR 0089). Its versions read
        // through to the dataset's current one once the dataset exists: by
        // an object that holds the dataset and nothing else, because the
        // index keeps what it reads through for as long as the dataset
        // lives, and a closure over this method's locals kept the opener and
        // every commit it had read (ADR 0244, #227).
        Opened owner = new();
        CommitIndexOpener opener = await CommitIndexOpener.StartAsync(storage.Derived, id, options.CommitCache, owner.Commits, options.OpenBodiesBudget, cancellationToken).ConfigureAwait(false);

        // A backend that keeps its log in parts is read from where the catalog
        // says the log continues, and the commit index below it is read when
        // first needed (ADR 0139). A cursor the log does not bear out is ignored.
        LogStart? start = null;

        if (catalog is { Cursor: { } cursor } found && storage.Log is ISegmentCursor parts)
        {
            await parts.ReadFromAsync(new SegmentId(cursor.Segment), new SegmentSlot(cursor.Slot), cancellationToken).ConfigureAwait(false);
            LogStart candidate = new(cursor.Segment, cursor.Offset, found.Header.To, found.Header.ToHash);

            if (await LogReader.ContinuesAtAsync(storage.Log, id, candidate, cancellationToken).ConfigureAwait(false))
            {
                start = candidate;
                Dictionary<long, CommitEntry> pins = [];

                foreach (CatalogPin pin in cursor.Pins)
                {
                    pins[pin.Position] = pin.Entry;
                }

                CommitEntry last = pins[found.Header.To];
                List<CommitSegment> prefixBlobs = opener.PrefixCandidates;
                CommitPrefix prefix = new(found.Header.To, pins, prefixBlobs, PrefixLoader(storage, id, last, found.Header.To, prefixBlobs, found.Sets, pins, owner.NextCommitSequence));
                opener.BeginAt(prefix, cursor);
            }
        }

        // A follower has no write window (ADR 0164, amended 2026-12-30, #476):
        // the allowance for a batch torn by power loss is for the writer that
        // recovers its own log, not for a copy.
        long window = follower ? 0 : options.TornWindow;
        LogScan scan = start is { } from
            ? await LogReader.ScanFromAsync(
                storage.Log, id, from, bodiesAfter, commit => opener.AddAsync(commit, bodiesAfter, cancellationToken), window, cancellationToken).ConfigureAwait(false)
            : await LogReader.ScanAsync(
                storage.Log, id, bodiesAfter, commit => opener.AddAsync(commit, bodiesAfter, cancellationToken), window, cancellationToken).ConfigureAwait(false);
        long head = scan.Head;

        await FlushWhatTheOpenAdoptsAsync(storage.Log, scan, cancellationToken).ConfigureAwait(false);
        CommitIndex commits = await opener.FinishAsync(cancellationToken).ConfigureAwait(false);

        if (commits.Head != head)
        {
            throw new InvalidOperationException("The commit index was not brought to the head.");
        }

        // A follower opens at the last whole record and never appends (ADR 0164, amended 2026-11-20, #384).
        // The repair of the newest segment, an abandoned trailer or a seal, is the writer's alone: a follower
        // that takes the writing over opens the log again as a writer, and makes it then.
        LogWriter writer = follower
            ? LogWriter.Following(storage.Log, id, options.SegmentBytes.Value, (int)options.MaxRecordBytes.Value, scan.Head)
            : await LogWriter.OpenAsync(storage.Log, id, scan, options.SegmentBytes.Value, (int)options.MaxRecordBytes.Value, cancellationToken).ConfigureAwait(false);
        TermDictionary dictionary = new();
        State partial = new(head, commits, IndexVersion.Empty, [], null);
        Dataset dataset = new(storage, id, options, dictionary, writer, partial);
        owner.Dataset = dataset;

        if (start is not null)
        {
            dataset._catalogPins = PinsOf(catalog!.Value.Cursor!);
        }
        dataset._commitSequence = opener.Sequence;

        Checkpoint[] checkpoints = await dataset.LoadCheckpointsAsync(partial, candidates, cancellationToken).ConfigureAwait(false);
        checkpoints = await dataset.WithExtentsAsync(partial, checkpoints, cancellationToken).ConfigureAwait(false);

        // The persisted projection, when it names this log; otherwise the
        // newest checkpoint, or nothing (ADR 0070). Its runs carry the
        // dictionary up to its position (ADR 0079), so only the log after it
        // is read: allocations and quads alike.
        IndexVersion index = await dataset.LoadIndexAsync(partial, checkpoints, cancellationToken).ConfigureAwait(false);

        // The graph-version index is brought to the head from the same
        // bodies, before the replay lets go of each (ADR 0125).
        GraphVersions graphs = await dataset.LoadGraphsAsync(new State(head, commits, index, checkpoints, null), opener.Bodies, cancellationToken).ConfigureAwait(false);

        // The replay stays within the memtable's bound, as the writer that
        // wrote these commits did (ADR 0244): once the memtable holds its
        // limit it is written to derived/ as a run, by the flush maintenance
        // runs, and the replay goes on above it. Only where the dataset runs
        // its own maintenance: with it off the host flushes, and a follower
        // writes no run.
        bool flushes = !follower && options.Maintenance == MaintenanceMode.Background;

        for (long p = index.Position + 1; p <= head; p++)
        {
            LoggedCommit commit = opener.Bodies.Remove(p, out LoggedCommit? read)
                ? read
                : await dataset.ReadLoggedAsync(partial, p, cancellationToken).ConfigureAwait(false);
            index = index.Apply(commit.Asserted, commit.Retracted, partial.TermsOf(commit, p), p);
            dataset._openMemtablePeak = Math.Max(dataset._openMemtablePeak, index.MemtableCount);

            if (flushes && p < head && index.MemtableCount >= options.MemtableLimit.Value)
            {
                dataset._state = new State(head, commits, index, checkpoints, null, graphs);

                try
                {
                    if (await dataset.FlushAsync(cancellationToken).ConfigureAwait(false))
                    {
                        index = dataset._state.Index;
                    }
                }
                catch (Exception error) when (error is not OperationCanceledException)
                {
                    // A spill that fails does not fail the open, as it does
                    // not fail a commit (ADR 0179 point 6): the replay goes
                    // on in memory, and the host reads SpillFailure.
                    index = dataset._state.Index.With(dataset._state.Index.Runs, LeadingBlobRuns(dataset._state.Index));
                    flushes = false;
                }
            }
        }

        if (index.Position != head)
        {
            throw new InvalidOperationException("The default projection was not brought to the head.");
        }

        // Nothing of the scan outlives the open.
        opener.Bodies.Clear();
        dataset._state = new State(head, commits, index, checkpoints, null, graphs);

        // The writer's open is an event of the deletion rule (ADR 0160): what
        // the last run left unnamed goes now, if no record holds it.
        if (storage is IExtentReaders { DeletesExtents: true })
        {
            await dataset.DeleteUnnamedSetsAsync(poll: true, cancellationToken).ConfigureAwait(false);
        }

        return dataset;
    }

    private static void ValidateOptions(DatasetOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(options.Clock);
        ArgumentNullException.ThrowIfNull(options.Validators);
        ArgumentOutOfRangeException.ThrowIfLessThan(options.MaxRecordBytes.Value, 64L, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(options.MaxRecordBytes.Value, int.MaxValue, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.SegmentBytes.Value, 1024L, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.CommitCache, 1, nameof(options));
        ArgumentNullException.ThrowIfNull(options.Checkpoints);
        GroupCommitOptions group = options.GroupCommit ?? GroupCommitOptions.Default;
        ArgumentOutOfRangeException.ThrowIfLessThan(group.MaxRecords, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(group.MaxBytes.Value, 1L, nameof(options));
        ArgumentOutOfRangeException.ThrowIfGreaterThan(group.MaxBytes.Value, LogFormat.WriteWindowBytes, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Checkpoints.EveryCommits ?? 1, 1, nameof(options));
        ArgumentOutOfRangeException.ThrowIfLessThan(options.Checkpoints.EveryLogBytes?.Value ?? 1, 1L, nameof(options));
        ArgumentOutOfRangeException.ThrowIfNegative(options.Checkpoints.Keep, nameof(options));
        ArgumentNullException.ThrowIfNull(options.ExtentMerges);
        options.ExtentMerges.Validate();
    }

    /// <summary>
    /// Spec T1. Normalises the request against the head, runs its validators
    /// over <c>Overlay(G_head, δ)</c>, and appends, makes durable and closes the
    /// commit — or answers without changing anything.
    /// </summary>
    /// <exception cref="ArgumentException">A handle in the request was not issued by this dataset.</exception>
    public async ValueTask<CommitResult> CommitAsync(CommitRequestBuilder request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        return await SequenceAsync(CommitKind.Data, request, request.Metadata, request.ExpectedPosition?.Value, [], cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Spec T5. Appends a <see cref="CommitKind.Settings"/> commit, which needs
    /// an agent and a cause (ADR 0021).
    /// </summary>
    public async ValueTask<CommitResult> ChangeSettingsAsync(
        SettingsChange change, CommitMetadata metadata, Position? expectedPosition = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        ArgumentNullException.ThrowIfNull(metadata);

        if (metadata.Agent.IsNone || metadata.Cause.IsNone)
        {
            throw new ArgumentException("A settings change records who made it and why: give an agent and a cause.", nameof(metadata));
        }

        return await SequenceAsync(CommitKind.Settings, null, metadata, expectedPosition?.Value, LogFormat.EncodeSettings(change), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Test seam: an <see cref="CommitKind.Erasure"/> commit, before erasure mode can produce one.</summary>
    internal ValueTask<CommitResult> AppendErasureAsync(ulong keyId, CommitMetadata metadata, CancellationToken cancellationToken = default)
    {
        byte[] payload = new byte[LogFormat.KeyIdLength];
        System.Buffers.Binary.BinaryPrimitives.WriteUInt64LittleEndian(payload, keyId);
        return SequenceAsync(CommitKind.Erasure, null, metadata, null, payload, cancellationToken);
    }

    /// <summary>
    /// R1: a view of the readable head, stable until disposed whatever commits
    /// follow. An engine snapshot for one operation, not time travel.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **A pinned read lives for one query execution** (ADR 0052). The caller
    /// takes the pin before evaluation begins and disposes it after the last
    /// result has been consumed or the consumer has stopped, whichever comes
    /// first. It is not held across queries, not cached, and not shared
    /// between requests: while it is open the engine cannot release the index
    /// version and checkpoint it reads (ADR 0015, 0041).
    /// </para>
    /// <para>
    /// The evaluator never sees this method. It receives the view as an
    /// <see cref="IQuadSource"/> it does not own, never disposes it, and never
    /// learns that it was a pin (ADR 0005). Disposing the view while results
    /// are still being pulled is a caller error, and the
    /// <see cref="ObjectDisposedException"/> every member then throws is the
    /// honest report of it. The bound on how long a query may run is the
    /// host's: a <see cref="CancellationToken"/> handed to the evaluator, which
    /// the server enforces per request and the embedded caller sets for
    /// itself, if at all.
    /// </para>
    /// </remarks>
    /// <exception cref="DatasetUnavailableException">The dataset is in the failed state.</exception>
    public DatasetView Pin()
    {
        State state = _state;

        if (state.Failed is not null)
        {
            throw new DatasetUnavailableException(state.Failed);
        }

        // The version's blobs are held open until the view is disposed; one a
        // merge has just closed sends us back for the current version.
        while (!state.Index.TryAcquire())
        {
            state = _state;
        }

        IndexVersion held = state.Index;
        TermView terms = state.TermsAt(_dictionary, held.Runs, state.Head);
        return new DatasetView(state.Head, new IndexSource(held, terms), terms, _metrics.Pinned(held.Release), state.Graphs);
    }

    /// <summary>
    /// R2: a view of any closed position, served as the nearest checkpoint at
    /// or below it with the log tail overlaid. Cost is the log distance, not
    /// the dataset's size.
    /// </summary>
    public ValueTask<DatasetView> AsOfAsync(Position position, CancellationToken cancellationToken = default) =>
        AsOfCoreAsync(position.Value, cancellationToken);

    private async ValueTask<DatasetView> AsOfCoreAsync(long position, CancellationToken cancellationToken)
    {
        State state = _state;
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, state.Head);

        Checkpoint? checkpoint = state.CheckpointAtOrBelow(position);

        // Inside an extent set's window, and no checkpoint at the position
        // itself: the set's intervals answer it, at a cost that does not grow
        // with the distance from the set's start (ADR 0138), nor, for a
        // format-5 set, with the set's size (ADR 0177).
        if (checkpoint?.Position != position
            && await InsideSetAsync(state, position, cancellationToken).ConfigureAwait(false) is { } inside)
        {
            IndexVersion within = new(position, inside.Index, inside.Index.Length, inside.Seek);
            TermView insideTerms = state.TermsAt(_dictionary, inside.Terms, position);

            if (inside.Seek is { } seek)
            {
                // Damage met in the sought set is answered without it: the
                // runs below and the log from its start (ADR 0213).
                Run[] below = inside.Index;
                ExtentSet set = seek.Set;
                IndexVersion Below() =>
                    new(position, [.. below, RebuildFromLog(new BlobName(set.Name), set.From, position, retractions: true)], below.Length + 1);

                return new DatasetView(position, new SoughtSource(within, insideTerms, Below), insideTerms, _metrics.Pinned(inside.Release), state.Graphs);
            }

            return new DatasetView(position, new IndexSource(within, insideTerms), insideTerms, _metrics.Pinned(inside.Release), state.Graphs);
        }

        // A checkpoint dropped since the state was read is no longer open.
        while (checkpoint is not null && !checkpoint.TryAcquire())
        {
            state = _state;
            checkpoint = state.CheckpointAtOrBelow(position);
        }

        try
        {
            long from = checkpoint?.Position ?? 0;
            Run[] runs = checkpoint?.Runs ?? [];
            IndexVersion baseIndex = new(from, runs, runs.Length);
            (QuadDelta tail, TermSection tailTerms) = await NetAsync(state, from, position, cancellationToken).ConfigureAwait(false);

            // The checkpoint's dictionary, and the entries the tail allocated.
            Run tailRun = Run.FromDelta([], [], tailTerms, from, position);
            TermView terms = state.TermsAt(_dictionary, [.. runs, tailRun], position);
            IQuadSource source = new IndexSource(baseIndex, terms);

            if (position > from)
            {
                source = new QuadOverlay(source, tail);
            }

            DatasetView view = new(position, source, terms, _metrics.Pinned(checkpoint is null ? null : checkpoint.Release), state.Graphs);
            checkpoint = null;
            return view;
        }
        finally
        {
            checkpoint?.Release();
        }
    }

    /// <summary>I5: the view at the greatest position whose timestamp is at or before <paramref name="timestamp"/>.</summary>
    public ValueTask<DatasetView> AsOfTimestampAsync(CommitTimestamp timestamp, CancellationToken cancellationToken = default) =>
        AsOfAsync(PositionAt(timestamp), cancellationToken);

    /// <summary>The greatest position whose timestamp is at or before <paramref name="timestamp"/>; 0 when none is.</summary>
    public Position PositionAt(CommitTimestamp timestamp) => new(_state.Commits.PositionAt(timestamp.Value.UtcTicks));

    /// <summary>The timestamp of the closed commit at <paramref name="position"/>, from 1 to the head (ADR 0119: a response's <c>Last-Modified</c>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is 0 or after the head.</exception>
    public CommitTimestamp TimestampAt(Position position) =>
        new(new DateTimeOffset(_state.Commits.Entry(position.Value).TimestampTicks, TimeSpan.Zero));

    /// <summary>
    /// R3: <c>(G_to \ G_from, G_from \ G_to)</c>, computed from the log alone.
    /// When <paramref name="from"/> is after <paramref name="to"/> the answer is
    /// the same formula, which is the inverse of the forward diff.
    /// </summary>
    public ValueTask<QuadDelta> DiffAsync(Position from, Position to, CancellationToken cancellationToken = default) =>
        DiffCoreAsync(from.Value, to.Value, cancellationToken);

    private async ValueTask<QuadDelta> DiffCoreAsync(long from, long to, CancellationToken cancellationToken)
    {
        State state = _state;
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        ArgumentOutOfRangeException.ThrowIfNegative(to);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(from, state.Head);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(to, state.Head);

        return from <= to
            ? (await NetAsync(state, from, to, cancellationToken).ConfigureAwait(false)).Delta
            : (await NetAsync(state, to, from, cancellationToken).ConfigureAwait(false)).Delta.Inverse();
    }

    /// <summary>The settings at a closed position: the fold of the settings commits up to it.</summary>
    public ValueTask<DatasetSettings> SettingsAtAsync(Position position, CancellationToken cancellationToken = default)
    {
        State state = _state;
        return new ValueTask<DatasetSettings>(SettingsAt(state, position.Value));
    }

    private static DatasetSettings SettingsAt(State state, long position)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, state.Head);
        return state.SettingsAt(position);
    }

    /// <summary>
    /// T2: materialises the state at a closed position as a checkpoint in the
    /// derived store. Derived data: dropping it loses nothing (ADR 0015).
    /// </summary>
    public ValueTask CheckpointAsync(Position position, CancellationToken cancellationToken = default) =>
        CheckpointCoreAsync(position.Value, cancellationToken);

    // Written off the sequencer, so that a checkpoint never blocks a commit
    // (ADR 0070); published under it. A checkpoint is written as extents
    // (ADR 0139): the window since the newest set, read from the log and
    // sorted outside memory, so it holds the sorts' buffers, never the state
    // it materialises (issue #61).
    private async ValueTask CheckpointCoreAsync(long position, CancellationToken cancellationToken)
    {
        if (IsFollower)
        {
            throw new InvalidOperationException("A follower writes no checkpoint; its writer's are attached when it opens (ADR 0164).");
        }

        long started = _options.Clock.GetTimestamp();
        State state = _state;
        ArgumentOutOfRangeException.ThrowIfNegative(position);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position, state.Head);

        if (position == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(position), "Position 0 is the empty dataset; it needs no checkpoint.");
        }

        await CheckpointExtentsAsync(position, cancellationToken).ConfigureAwait(false);
        _metrics.Checkpointed(_options.Clock.GetElapsedTime(started));
        _metrics.Observe(this);
    }

    /// <summary>Drops a checkpoint. Nothing is lost: an as-of read at that position is slower, never wrong.</summary>
    /// <remarks>
    /// A checkpoint written as extents is one set of a chain (ADR 0139):
    /// dropping it merges its set into the next one, or drops the set when it
    /// is the newest.
    /// </remarks>
    public async ValueTask DropCheckpointAsync(Position position, CancellationToken cancellationToken = default)
    {
        if (Array.Find(_state.Checkpoints, c => c.Position == position.Value) is { Chain: not null })
        {
            await DropExtentCheckpointAsync(position.Value, cancellationToken).ConfigureAwait(false);
            return;
        }

        await EnterSequencerAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            long at = position.Value;
            // The graph-version index first, then its checkpoint: a crash
            // between leaves a checkpoint whose index is rebuilt from the log,
            // never an index without its checkpoint (ADR 0125).
            await _storage.Derived.DeleteAsync(GraphVersions.NameAt(at), cancellationToken).ConfigureAwait(false);
            await _storage.Derived.DeleteAsync(Checkpoint.Name(at), cancellationToken).ConfigureAwait(false);
            Checkpoint? dropped = Array.Find(_state.Checkpoints, c => c.Position == at);
            Checkpoint[] kept = Array.FindAll(_state.Checkpoints, c => c.Position != at);
            _state = _state.WithCheckpoints(kept);

            // Views reading it keep it open until they are disposed.
            dropped?.Owned.Release();
        }
        finally
        {
            _sequencer.Release();
        }
    }

    /// <summary>
    /// §8: closed commits after <paramref name="from"/>, in order, at least
    /// once, each with its delta restricted by the filter. A data commit whose
    /// filtered delta is empty is skipped; settings and erasure commits are
    /// always delivered (ADR 0046). The consumer owns its position (ADR 0042).
    /// </summary>
    public IAsyncEnumerable<Commit> Subscribe(Position from, SubscriptionFilter filter, CancellationToken cancellationToken = default) =>
        SubscribeCore(from.Value, filter, cancellationToken);

    private async IAsyncEnumerable<Commit> SubscribeCore(
        long from, SubscriptionFilter filter, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(from);
        long next = from + 1;

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Task advanced = CurrentSignal();
            State state = _state;

            while (next <= state.Head)
            {
                Commit? commit = await ReadCommitAsync(state, next, filter, cancellationToken).ConfigureAwait(false);
                next++;

                if (commit is not null)
                {
                    yield return commit;
                }
            }

            await advanced.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>§7: applies every closed commit after the projection's position, unfiltered.</summary>
    public async ValueTask CatchUpAsync(IProjection projection, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projection);
        State state = _state;

        for (long p = projection.Position.Value + 1; p <= state.Head; p++)
        {
            Commit commit = (await ReadCommitAsync(state, p, SubscriptionFilter.All, cancellationToken).ConfigureAwait(false))!;
            await projection.ApplyAsync(commit, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// §7: drops a projection's state and replays it — from position 0, or
    /// from the newest checkpoint — up to the head.
    /// </summary>
    public async ValueTask RebuildAsync(IProjection projection, bool fromCheckpoint, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(projection);
        Checkpoint? checkpoint = fromCheckpoint ? _state.CheckpointAtOrBelow(_state.Head) : null;

        if (checkpoint is null)
        {
            await projection.ResetAsync(null, cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using DatasetView view = await AsOfCoreAsync(checkpoint.Position, cancellationToken).ConfigureAwait(false);
            await projection.ResetAsync(view, cancellationToken).ConfigureAwait(false);
        }

        await CatchUpAsync(projection, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Rebuilds the default projection from the newest checkpoint and the log,
    /// which is how the failed state is left (§7).
    /// </summary>
    public async ValueTask RebuildDefaultProjectionAsync(CancellationToken cancellationToken = default)
    {
        await EnterSequencerAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            State state = _state;
            Checkpoint? checkpoint = state.CheckpointAtOrBelow(state.Head);
            IndexVersion index = IndexVersion.Empty;

            if (checkpoint is not null && checkpoint.TryAcquire())
            {
                index = new IndexVersion(checkpoint.Position, checkpoint.Runs, checkpoint.Runs.Length);
            }

            for (long p = index.Position + 1; p <= state.Head; p++)
            {
                LoggedCommit commit = await ReadLoggedAsync(state, p, cancellationToken).ConfigureAwait(false);
                ThrowIfFaulted(p);
                index = index.Apply(commit.Asserted, commit.Retracted, state.TermsOf(commit, p), p);
            }

            IndexVersion previous = state.Index;
            _state = state.WithIndex(index, failed: null);
            await RetireAsync(previous, index, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sequencer.Release();
        }
    }

    /// <summary>
    /// Stops maintenance the dataset is running — a round in progress is
    /// cancelled and leaves <c>derived/</c> as it was — then closes every
    /// derived blob it holds. The storage is the caller's, and stays open.
    /// </summary>
    /// <exception cref="AggregateException">Background maintenance failed; the log is unaffected.</exception>
    public async ValueTask DisposeAsync()
    {
        Exception? failure = await StopMaintenanceAsync().ConfigureAwait(false);

        // The drain (ADR 0101): a commit inside the sequencer finishes, durable
        // and closed, before anything is torn down. Every later entrant sees
        // the flag: a commit is Unavailable, anything else is disposed.
        _disposing = true;
        await _sequencer.WaitAsync(CancellationToken.None).ConfigureAwait(false);
        State state = _state;
        state.Index.Release();
        state.Commits.Release();
        state.Commits.Prefix?.Dispose();

        ReleaseOwned(state.Checkpoints);

        // Runs retired while a view still read them, closed since.
        await DeleteClosedRunsAsync(CancellationToken.None).ConfigureAwait(false);

        // Released, not disposed: a waiter queued behind the drain enters,
        // sees the flag and leaves. A disposed semaphore would never wake it.
        _sequencer.Release();

        if (failure is not null)
        {
            throw new AggregateException("Background maintenance failed; derived/ is behind, and the log is unaffected.", failure);
        }
    }

    // Runs validators in order; false with the first rejection.
    private static bool Validate(
        IEnumerable<ICommitValidator> validators,
        IQuadSource proposed,
        QuadDelta delta,
        Resolver resolver,
        List<ulong> attachments,
        out ValidationVerdict rejected)
    {
        foreach (ICommitValidator validator in validators)
        {
            ValidationVerdict verdict = validator.Validate(proposed, delta);

            if (!verdict.IsAccepted)
            {
                rejected = verdict;
                return false;
            }

            foreach (RdfTerm attachment in verdict.Attachments)
            {
                attachments.Add(resolver.ResolveFinal(attachment));
            }
        }

        rejected = default;
        return true;
    }

    private void ThrowIfFaulted(long position)
    {
        if (_options.DefaultProjectionFault?.Invoke(position) == true)
        {
            throw new InvalidOperationException("Injected default projection fault at position " + position + ".");
        }
    }

    /// <summary>The quads a subscription's filter passes, copied in order; how many.</summary>
    [HotPath(typeof(BriefHardConstraints.AllocationPerQuadIsADefect))]
    private static int Keep(ReadOnlySpan<Quad> quads, in SubscriptionFilter filter, Span<Quad> kept)
    {
        int count = 0;

        for (int i = 0; i < quads.Length; i++)
        {
            if (filter.Matches(in quads[i]))
            {
                kept[count++] = quads[i];
            }
        }

        return count;
    }

    // The dictionary's counters after a commit's allocations, for its header.
    private static (long Canonical, long Blank) Counters(TermView terms, Allocation[] allocations)
    {
        long canonical = terms.CanonicalCount;
        long blank = terms.BlankCount;

        foreach (Allocation allocation in allocations)
        {
            if (TermIds.ClassOf(allocation.Id) == IdClass.Blank)
            {
                blank++;
            }
            else
            {
                canonical++;
            }
        }

        return (canonical, blank);
    }

    private static void AddIds(HashSet<ulong> ids, in Quad quad)
    {
        ids.Add(quad.Subject.Value);
        ids.Add(quad.Predicate.Value);
        ids.Add(quad.Object.Value);
        ids.Add(quad.Graph.Value);
    }

    private static Quad[] Remap(List<Quad> quads, Func<ulong, ulong> map)
    {
        Quad[] result = new Quad[quads.Count];

        for (int i = 0; i < result.Length; i++)
        {
            Quad q = quads[i];
            result[i] = new Quad(
                new TermHandle(map(q.Subject.Value)),
                new TermHandle(map(q.Predicate.Value)),
                new TermHandle(map(q.Object.Value)),
                new TermHandle(map(q.Graph.Value)));
        }

        return result;
    }

    private static DatasetSettings Fold(DatasetSettings before, in CommitHeader header) =>
        header.Kind == CommitKind.Settings ? LogFormat.ApplySettings(before, header.KindPayload, header.Position) : before;

    private static Checkpoint[] Insert(Checkpoint[] checkpoints, Checkpoint checkpoint)
    {
        List<Checkpoint> list = [.. Array.FindAll(checkpoints, c => c.Position != checkpoint.Position), checkpoint];
        list.Sort((a, b) => a.Position.CompareTo(b.Position));
        return [.. list];
    }

    // The positions of the checkpoint blobs, newest first, by name alone.
    private static async ValueTask<long[]> CheckpointPositionsAsync(IDerivedStore derived, CancellationToken cancellationToken)
    {
        List<long> positions = [];

        foreach (BlobName name in await derived.ListAsync(cancellationToken).ConfigureAwait(false))
        {
            if (Checkpoint.TryParseName(name, out long position))
            {
                positions.Add(position);
            }
        }

        positions.Sort((a, b) => b.CompareTo(a));
        return [.. positions];
    }

    // The checkpoints that name this log, oldest first.
    private async ValueTask<Checkpoint[]> LoadCheckpointsAsync(State state, long[] candidates, CancellationToken cancellationToken)
    {
        List<Checkpoint> loaded = [];

        foreach (long position in candidates)
        {
            if (position < 1 || position > state.Head)
            {
                continue;
            }

            LoadedRun? run = await DerivedFormat.TryLoadAsync(_storage.Derived, Checkpoint.Name(position), Id, DerivedFormat.KindCheckpoint, cancellationToken).ConfigureAwait(false);

            if (run is null)
            {
                continue;
            }

            CommitEntry at = state.Commits.Entry(position);

            // A checkpoint names the commit it materialises. One copied beside a
            // different log is a cache miss, never a wrong answer (ADR 0041).
            if (run.Header.From != 0
                || run.Header.To != position
                || !at.HashEquals(run.Header.ToHash)
                || run.CanonicalCount != at.CanonicalCount
                || run.BlankCount != at.BlankCount
                || run.Run.HasRetractions)
            {
                run.Run.Blob!.Release();
                continue;
            }

            loaded.Add(new Checkpoint(run));
        }

        loaded.Reverse();
        return [.. loaded];
    }

    private static TermSection[] TermsOf(Run[] runs)
    {
        TermSection[] terms = new TermSection[runs.Length];

        for (int i = 0; i < runs.Length; i++)
        {
            terms[i] = runs[i].Terms;
        }

        return terms;
    }

    // The net delta of the commits after from up to to, and the dictionary
    // entries they allocated.
    private async ValueTask<(QuadDelta Delta, TermSection Terms)> NetAsync(State state, long from, long to, CancellationToken cancellationToken)
    {
        DeltaChain chain = new();
        List<Allocation> allocations = [];

        for (long p = from + 1; p <= to; p++)
        {
            LoggedCommit commit = await ReadLoggedAsync(state, p, cancellationToken).ConfigureAwait(false);
            chain.Add(commit.Asserted, commit.Retracted);
            allocations.AddRange(commit.Allocations);
        }

        TermSection terms = TermSection.Of(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(allocations), state.CanonicalAt(from));

        if (terms.To != state.CanonicalAt(to))
        {
            throw new LogVerificationException(to, "The dictionary's counters after position " + to + " disagree with its header.");
        }

        return (chain.ToDelta(), terms);
    }

    /// <summary>
    /// <paramref name="run"/>, a run of <c>derived/</c>, from now on healed
    /// from the log when a read finds its blob damaged: its window's net
    /// delta and dictionary entries, read from the log and held in memory
    /// for as long as the run is (ADR 0213). The blob is quarantined at the
    /// same moment.
    /// </summary>
    [DesignDecision(typeof(VerifiedDerivedData.DamageMidReadIsRerunAndResumed), Scope = ExceptionScope.Boundary)]
    internal Run Healing(Run run)
    {
        if (!run.InMemory)
        {
            BlobName name = run.Blob!.Name;
            long from = run.From;
            long to = run.To;
            bool retractions = run.HasRetractions;
            run.HealWith(() => RebuildFromLog(name, from, to, retractions));
        }

        return run;
    }

    /// <summary>The same for a loaded run, which it returns.</summary>
    internal LoadedRun Healing(LoadedRun loaded)
    {
        Healing(loaded.Run);
        return loaded;
    }

    /// <summary>
    /// Writes a projection's bytes, built at <paramref name="position"/> of
    /// this dataset, to <paramref name="store"/> as <paramref name="name"/>,
    /// in a checked envelope: every block of 64 KiB checked, bound to this
    /// dataset and to the commit at the position (ADR 0213). For a projection
    /// kept in the local cache by a package other than the store's, such as
    /// the validation projection (ADR 0174).
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is above the head.</exception>
    public ValueTask WriteCheckedAsync(IDerivedStore store, BlobName name, Position position, ReadOnlyMemory<byte> bytes, CancellationToken cancellationToken = default) =>
        CheckedBlob.WriteAsync(store, name, this, position, bytes, cancellationToken);

    /// <summary>
    /// The bytes <see cref="WriteCheckedAsync"/> wrote as <paramref name="name"/>,
    /// every block verified, with the position they were built at; or null —
    /// a miss, never an error — when there is none, when any byte of it is
    /// damaged, or when it is bound to another dataset or to a commit this
    /// dataset's log does not hold at that position (ADR 0213).
    /// </summary>
    public ValueTask<CheckedContent?> TryReadCheckedAsync(IDerivedStore store, BlobName name, CancellationToken cancellationToken = default) =>
        CheckedBlob.TryReadAsync(store, name, this, cancellationToken);

    /// <summary>The hash of the header of the commit at <paramref name="position"/>; the genesis hash at 0.</summary>
    internal byte[] HeaderHashAt(long position) => position == 0 ? LogFormat.Genesis() : _state.Commits.Entry(position).HeaderHash();

    /// <summary>
    /// The header hash of the commit at <paramref name="position"/>, 32
    /// bytes: what the next commit's header chains to (storage format §4).
    /// A host records it where it states which log a copy continues, as a
    /// promotion's lineage record does (ADR 0185). Position 0 has the
    /// genesis value.
    /// </summary>
    /// <remarks>
    /// <para>
    /// **I/O.** None for the head, nor for any position after the dataset's
    /// last checkpoint: those are in memory. A position at or below the
    /// checkpoint the dataset opened from is in the commit index's prefix,
    /// which is read from the log once, here, if nothing has read it yet.
    /// </para>
    /// <para>
    /// **History.** A log keeps every commit, so every position from 0 to
    /// the head has a hash. There is no retained history below which one is
    /// missing.
    /// </para>
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="position"/> is past the head.</exception>
    public async ValueTask<ReadOnlyMemory<byte>> HeaderHashAsync(Position position, CancellationToken cancellationToken = default)
    {
        State state = _state;
        ArgumentOutOfRangeException.ThrowIfGreaterThan(position.Value, state.Head);

        if (state.Commits.Prefix is { } prefix && position.Value > 0 && !state.Commits.Knows(position.Value))
        {
            await prefix.LoadAsync(cancellationToken).ConfigureAwait(false);
        }

        return position.Value == 0 ? LogFormat.Genesis() : state.Commits.Entry(position.Value).HeaderHash();
    }

    /// <summary>The names of the derived blobs found damaged since the dataset opened (ADR 0213).</summary>
    internal IReadOnlyCollection<string> Damaged => (IReadOnlyCollection<string>)_damaged.Keys;

    // A blob found damaged: noted, so that maintenance writes what it held
    // again, and dropped from a cache that keeps a copy of it, so that the
    // next read fetches it again (ADR 0213).
    [DesignDecision(typeof(VerifiedDerivedData.DamageMidReadIsRerunAndResumed), Scope = ExceptionScope.Boundary)]
    private void Quarantine(BlobName name)
    {
        if (_damaged.TryAdd(name.Value, 0))
        {
            _metrics.Damaged();
        }

        NoteDamagedSet(name);
    }

    /// <summary>Test seam: the run of a window rebuilt from the log, as a damaged read rebuilds it.</summary>
    internal Run RebuildForTests(long from, long to, bool retractions) => RebuildFromLog(new BlobName("test"), from, to, retractions);

    // The run of the window (from, to] from the log: what a run of derived/
    // holds, since a run is its window's net delta. A run with no
    // retractions — the oldest, with nothing below it to retract — keeps
    // none. Read synchronously, by the read that found the damage.
    private Run RebuildFromLog(BlobName name, long from, long to, bool retractions)
    {
        Quarantine(name);
        (QuadDelta delta, TermSection terms) = NetAsync(_state, from, to, CancellationToken.None).AsTask().GetAwaiter().GetResult();
        return Run.FromDelta(delta.Asserted, retractions ? delta.Retracted : [], terms, from, to);
    }

    /// <summary>
    /// The header of the closed commit at <paramref name="position"/>, its
    /// terms resolved, read without its delta (#310): only the record that
    /// closes it is read, and its header is checked against the commit
    /// index's hash. For a reader of metadata alone, which a whole commit
    /// would cost the delta's decoding.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">The position is not a closed commit's.</exception>
    public async ValueTask<CommitHeaderTerms> ReadMetadataAsync(Position position, CancellationToken cancellationToken = default)
    {
        State state = _state;
        long p = position.Value;
        ArgumentOutOfRangeException.ThrowIfLessThan(p, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(p, state.Head);
        CommitEntry entry = state.Commits.Entry(p);
        byte[] previous = p == 1 ? LogFormat.Genesis() : state.Commits.Entry(p - 1).HeaderHash();
        CommitHeader header = await LogReader.ReadHeaderAsync(_storage.Log, Id, entry.Location, p, previous, entry.HeaderHash(), cancellationToken).ConfigureAwait(false);
        return new CommitHeaderTerms(
            this,
            position,
            header.Kind,
            new CommitTimestamp(new DateTimeOffset(header.TimestampTicks, TimeSpan.Zero)),
            header.Agent,
            header.Cause,
            header.GraphScope,
            header.Attachments);
    }

    private ValueTask<LoggedCommit> ReadLoggedAsync(State state, long position, CancellationToken cancellationToken)
    {
        CommitLocation location = state.Commits.Entry(position).Location;
        byte[] previous = position == 1 ? LogFormat.Genesis() : state.Commits.Entry(position - 1).HeaderHash();
        return LogReader.ReadAsync(_storage.Log, Id, location, position, previous, cancellationToken);
    }

    private async ValueTask<Commit?> ReadCommitAsync(State state, long position, SubscriptionFilter filter, CancellationToken cancellationToken)
    {
        LoggedCommit logged = await ReadLoggedAsync(state, position, cancellationToken).ConfigureAwait(false);
        CommitHeader header = logged.Header;
        Quad[] assertedKept = new Quad[logged.Asserted.Length];
        Quad[] retractedKept = new Quad[logged.Retracted.Length];
        ReadOnlySpan<Quad> asserted = assertedKept.AsSpan(0, Keep(logged.Asserted, filter, assertedKept));
        ReadOnlySpan<Quad> retracted = retractedKept.AsSpan(0, Keep(logged.Retracted, filter, retractedKept));

        if (header.Kind == CommitKind.Data && asserted.IsEmpty && retracted.IsEmpty)
        {
            return null;
        }

        HashSet<ulong> mentioned = [.. header.MetadataIds()];

        foreach (Quad quad in asserted)
        {
            AddIds(mentioned, in quad);
        }

        foreach (Quad quad in retracted)
        {
            AddIds(mentioned, in quad);
        }

        List<TermAllocation> allocations = [];

        for (int i = logged.Allocations.Length - 1; i >= 0; i--)
        {
            Allocation allocation = logged.Allocations[i];

            if (!mentioned.Contains(allocation.Id))
            {
                continue;
            }

            if (allocation.IsTriple)
            {
                mentioned.Add(allocation.Subject);
                mentioned.Add(allocation.Predicate);
                mentioned.Add(allocation.Object);
            }

            allocations.Add(new TermAllocation(new TermHandle(allocation.Id), allocation.Term ?? TermAtHead(allocation.Id)));
        }

        allocations.Reverse();
        TermHandle[] attachments = new TermHandle[header.Attachments.Length];

        for (int i = 0; i < attachments.Length; i++)
        {
            attachments[i] = new TermHandle(header.Attachments[i]);
        }

        return new Commit(
            position,
            header.Kind,
            new DateTimeOffset(header.TimestampTicks, TimeSpan.Zero),
            new TermHandle(header.Agent),
            new TermHandle(header.Cause),
            new TermHandle(header.GraphScope),
            attachments,
            QuadDelta.Create(asserted, retracted),
            allocations.ToArray(),
            this);
    }

    // The term of an id in D_head: a blank node's label, an inline value, or
    // a canonical entry (a triple term materialised from its components'),
    // read from the projection's current runs. The dictionary is append-only,
    // so any id a closed commit carries resolves here (ADR 0042, amended
    // 2026-10-07).
    internal RdfTerm TermAtHead(ulong id)
    {
        if (TermIds.ClassOf(id) != IdClass.Canonical)
        {
            return _dictionary.Term([], id);
        }

        while (true)
        {
            IndexVersion index = _state.Index;

            if (index.TryAcquire())
            {
                try
                {
                    return _dictionary.Term(index.Runs, id);
                }
                finally
                {
                    index.Release();
                }
            }
        }
    }

    // Enters the sequencer for work other than a commit; after DisposeAsync
    // has begun, it leaves at once and reports the dataset disposed.
    private async ValueTask EnterSequencerAsync(CancellationToken cancellationToken)
    {
        await _sequencer.WaitAsync(cancellationToken).ConfigureAwait(false);

        if (_disposing)
        {
            _sequencer.Release();
            throw new ObjectDisposedException(nameof(Dataset));
        }
    }

    private Task CurrentSignal()
    {
        lock (_signalGate)
        {
            return _headAdvanced.Task;
        }
    }

    private void Signal()
    {
        TaskCompletionSource advanced;

        lock (_signalGate)
        {
            advanced = _headAdvanced;
            _headAdvanced = NewSignal();
        }

        advanced.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>
    /// What an open hands the commit index to read through to the dataset it
    /// is opening: the dataset, once it exists, and nothing else of the open.
    /// </summary>
    private sealed class Opened
    {
        internal Dataset? Dataset { get; set; }

        internal CommitIndex Commits() => Dataset!._state.Commits;

        internal long NextCommitSequence() => Interlocked.Increment(ref Dataset!._commitSequence);
    }

    /// <summary>Everything a read needs, published as one reference.</summary>
    private sealed class State
    {
        internal State(long head, CommitIndex commits, IndexVersion index, Checkpoint[] checkpoints, string? failed, GraphVersions? graphs = null)
        {
            Graphs = graphs ?? GraphVersions.Empty;
            Head = head;
            Commits = commits;
            Index = index;
            Checkpoints = checkpoints;
            Failed = failed;
        }

        internal long Head { get; }

        /// <summary>The commit index at <see cref="Head"/> (ADR 0089).</summary>
        internal CommitIndex Commits { get; }

        internal IndexVersion Index { get; }

        internal Checkpoint[] Checkpoints { get; }

        internal string? Failed { get; }

        /// <summary>The graph-version index at <see cref="Head"/> (ADR 0125).</summary>
        internal GraphVersions Graphs { get; }

        internal long LogBytesAt(long position) => position == 0 ? 0 : Commits.Entry(position).LogBytes;

        internal long CanonicalAt(long position) => position == 0 ? 0 : Commits.Entry(position).CanonicalCount;

        internal long BlankAt(long position) => position == 0 ? 0 : Commits.Entry(position).BlankCount;

        internal TermView TermsAt(TermDictionary dictionary, Run[] runs, long position) =>
            new(dictionary, runs, CanonicalAt(position), BlankAt(position));

        /// <summary>
        /// A commit read from the log's dictionary entries as a term section,
        /// checked against the counters its header and the one before it name.
        /// </summary>
        internal TermSection TermsOf(LoggedCommit commit, long position)
        {
            long blanks = 0;

            foreach (Allocation allocation in commit.Allocations)
            {
                blanks += TermIds.ClassOf(allocation.Id) == IdClass.Blank ? 1 : 0;
            }

            try
            {
                TermSection terms = TermSection.Of(commit.Allocations, CanonicalAt(position - 1));

                if (terms.To == CanonicalAt(position) && BlankAt(position - 1) + blanks == BlankAt(position))
                {
                    return terms;
                }
            }
            catch (InvalidOperationException)
            {
            }

            throw new LogVerificationException(position, "The dictionary's counters after position " + position + " disagree with its header.");
        }

        internal DatasetSettings SettingsAt(long position) => Commits.SettingsAt(position);

        internal Checkpoint? CheckpointAtOrBelow(long position)
        {
            for (int i = Checkpoints.Length - 1; i >= 0; i--)
            {
                if (Checkpoints[i].Position <= position)
                {
                    return Checkpoints[i];
                }
            }

            return null;
        }

        internal State WithCheckpoints(Checkpoint[] checkpoints) => new(Head, Commits, Index, checkpoints, Failed, Graphs);

        internal State WithIndex(IndexVersion index, string? failed) => new(Head, Commits, index, Checkpoints, failed, Graphs);

        internal State WithCommits(CommitIndex commits) => new(Head, commits, Index, Checkpoints, Failed, Graphs);
    }
}
