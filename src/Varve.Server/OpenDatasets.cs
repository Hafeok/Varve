// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Microsoft.Extensions.Logging;
using Varve.Management.Model;
using Varve.Protocol;
using Varve.Protocol.Model;
using Varve.Store;
using Varve.Store.Log;
using Varve.Store.ObjectStorage;
using Varve.Store.ObjectStorage.Model;
using Backend = Varve.Store.ObjectStorage.ObjectStorage;

namespace Varve.Server;

/// <summary>
/// The server's datasets (ADRs 0093, 0101, 0163, 0164): the ones the
/// management plane declares, at the position this instance has applied, each
/// opened in its role. A dataset placed on this instance is opened as its
/// writer; one in the object store placed elsewhere is followed (ADR 0164);
/// a file or memory dataset placed elsewhere is not held here. A dataset
/// declared closed is closed on every instance; one no longer declared is
/// released, and its writer deletes its storage. A dataset that fails to open
/// is kept as <see cref="DatasetState.Failed"/> with its reason, and tried
/// again on every round.
/// </summary>
[Contract(typeof(TheManagementPlane.ADatasetBeingOpenedIsListedOpening), Role = "the datasets this instance holds, each listed open, opening, closed or failed")]
internal sealed partial class OpenDatasets : IDatasetResolver, IDatasetAdministration, IAsyncDisposable
{
    private readonly Lock _gate = new();
    private readonly SortedDictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    private readonly string? _root;
    private readonly TimeProvider _clock;
    private readonly TimeSpan _leaseWait;
    private readonly ILogger _logger;
    private readonly GroupCommitOptions _groupCommit;
    private readonly ExtentMergePolicy _merges;
    private readonly Varve.Rdf.QuadCount _memtableLimit;
    private readonly ByteCount _seekDirectoryCache;
    private readonly ObjectStores? _objects;
    private readonly ManagementOrder _order;
    private readonly IdempotencyKeys _keys;
    private readonly WriterAddress? _address;
    private readonly Func<string, bool> _moved;
    private readonly TimeSpan _round;

    internal OpenDatasets(ServerSettings settings, ObjectStores? objects, ManagementOrder order, IdempotencyKeys keys, TimeProvider clock, ILogger logger, Func<string, bool> moved)
    {
        _keys = keys;
        _moved = moved;
        _round = settings.Fleet.FollowInterval;
        _objects = objects;
        _order = order;
        _groupCommit = new GroupCommitOptions
        {
            MaxRecords = settings.Store.GroupCommit.MaxRecords,
            MaxBytes = new ByteCount(settings.Store.GroupCommit.MaxBytes),
        };
        _root = string.IsNullOrWhiteSpace(settings.DatasetsRoot) ? null : settings.DatasetsRoot;
        _clock = clock;
        _leaseWait = settings.Lease.WaitFor;
        _logger = logger;
        _address = settings.Fleet.InternalUrl is { } url ? new WriterAddress(url) : null;
        _memtableLimit = new Varve.Rdf.QuadCount(settings.Store.MemtableLimit ?? MemtableDefault.For(MemtableDefault.HeapLimit()));
        _seekDirectoryCache = new ByteCount(settings.Store.SeekDirectoryCacheBytes);
        _merges = new ExtentMergePolicy
        {
            Enabled = settings.Store.ExtentMerges.Enabled,
            FanOut = settings.Store.ExtentMerges.FanOut,
            MaxSetBytes = new ByteCount(settings.Store.ExtentMerges.MaxSetBytes),
        };
    }

    public bool TryResolve(DatasetName name, [NotNullWhen(true)] out Dataset? dataset)
    {
        lock (_gate)
        {
            if (_entries.TryGetValue(name.Value, out Entry? entry) && entry.State == DatasetState.Open)
            {
                dataset = entry.Dataset;
                return dataset is not null;
            }
        }

        dataset = null;
        return false;
    }

    /// <summary>The local derived store of an open dataset (ADR 0174): a file dataset's; null otherwise.</summary>
    internal IDerivedStore? LocalDerivedOf(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) && entry.State == DatasetState.Open ? entry.LocalDerived : null;
        }
    }

    /// <summary>This instance's role in a dataset; none when it does not know the dataset.</summary>
    /// <summary>What contradicts the dataset's declaration as a copy while this instance writes it (ADR 0185 decision 10), or none.</summary>
    internal string? CopyContradictionOf(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) ? entry.CopyContradiction : null;
        }
    }

    /// <summary>Whether the dataset is declared a copy and waits for its first shipping round (ADR 0185 decision 10): not open, and not a failure.</summary>
    internal bool AwaitsShipping(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) && entry.State == DatasetState.Failed && entry.AwaitsShipping;
        }
    }

    /// <summary>What the dataset's lineage said when this instance last read it (ADR 0185): a replica takes no write.</summary>
    internal ReplicaState ReplicaOf(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) ? entry.Replica : ReplicaState.None;
        }
    }

    internal DatasetRole? RoleOf(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) ? entry.Role : null;
        }
    }

    /// <summary>The head of every dataset this instance holds open, in name order (ADR 0244 point 6).</summary>
    internal void HeadsInto(List<Varve.Store.Log.Position> heads)
    {
        lock (_gate)
        {
            foreach (Entry entry in _entries.Values)
            {
                if (entry is { State: DatasetState.Open, Dataset: { } dataset })
                {
                    heads.Add(dataset.Head);
                }
            }
        }
    }

    /// <summary>
    /// A test's seam, null in production: awaited before each attempt to open
    /// a dataset, with its name. A test holds an attempt here and reads what
    /// the instance reports while it is made (#404).
    /// </summary>
    internal Func<string, CancellationToken, ValueTask>? Opening { get; set; }

    public IReadOnlyList<DatasetEntry> List()
    {
        List<DatasetEntry> list = [];

        lock (_gate)
        {
            foreach ((string name, Entry entry) in _entries)
            {
                Dataset? dataset = entry.Dataset;
                list.Add(new DatasetEntry(
                    new DatasetName(name),
                    entry.State,
                    entry.Storage,
                    DatasetOrigin.Declared,
                    entry.Reason,
                    dataset?.Id,
                    dataset?.Head,
                    entry.Role) { Failure = entry.State == DatasetState.Failed ? entry.Failure : null });
            }
        }

        return list;
    }

    // Datasets are declared (ADR 0163), never opened or closed by an
    // imperative call: the management endpoints commit
    // declarations, and every instance converges to them.
    public ValueTask<AdminOutcome> OpenAsync(DatasetName name, CancellationToken cancellationToken) => ValueTask.FromResult(AdminOutcome.Failed);

    public ValueTask<AdminOutcome> CloseAsync(DatasetName name, CancellationToken cancellationToken) => ValueTask.FromResult(AdminOutcome.Failed);

    /// <summary>
    /// Converges the datasets to <paramref name="declarations"/>, as
    /// <paramref name="placement"/> places them, and their settings to the
    /// declared ones at <paramref name="applied"/>. A failed dataset is tried
    /// again, and a placement waiting on a release checked, on every call.
    /// </summary>
    internal async Task ReconcileAsync(Declarations declarations, ManagementPosition applied, Placement placement, CancellationToken cancellationToken)
    {
        List<(string Name, Entry Entry)> gone = [];

        lock (_gate)
        {
            foreach ((string name, Entry entry) in _entries)
            {
                if (!declarations.Datasets.ContainsKey(name))
                {
                    gone.Add((name, entry));
                }
            }

            foreach ((string name, _) in gone)
            {
                _entries.Remove(name);
            }
        }

        foreach ((string name, Entry entry) in gone)
        {
            bool wrote = entry.Role == DatasetRole.Writer;
            await entry.ReleaseAsync().ConfigureAwait(false);

            if (wrote)
            {
                // The writer deletes what it wrote: all of it, and not undoable (ADR 0106).
                await DeleteStorageAsync(name, entry.Storage, cancellationToken).ConfigureAwait(false);
                ReconcileLog.Deleted(_logger, name);
            }
        }

        foreach ((string name, DatasetDeclaration declared) in declarations.Datasets)
        {
            DatasetStorage storage = declared.Storage switch
            {
                StorageKind.Memory => DatasetStorage.Memory,
                StorageKind.ObjectStorage => DatasetStorage.ObjectStorage,
                _ => DatasetStorage.File,
            };
            Entry? entry;
            bool fresh = false;

            lock (_gate)
            {
                if (!_entries.TryGetValue(name, out entry))
                {
                    entry = new Entry(storage) { HoldOff = new ClaimHoldOff(_round, _clock, SystemProbeRandomness.Instance), Degraded = new OwnRelease(_clock) };
                    _entries[name] = entry;
                    fresh = true;
                }
            }

            // Asked once a round (ADR 0163, amended 2026-11-10): after a failure
            // against the store, this instance does not claim the dataset yet.
            entry.Held = entry.HoldOff?.Round() ?? false;
            entry.Degraded?.Round(
                writing: entry.State == DatasetState.Open && entry.Role == DatasetRole.Writer && !entry.Superseded,
                spillFailing: entry.Dataset?.SpillFailure is not null);

            // ADR 0185 decision 3: a replica is followed, and the start rule never runs while its lineage says so.
            if (await FollowsAReplicaAsync(name, entry, declared, placement, storage, fresh, cancellationToken).ConfigureAwait(false))
            {
                ReportOpen(name, entry);
                continue;
            }

            if (placement.HasWriterSet(declared, storage))
            {
                await ConvergeMemberAsync(name, entry, declared, placement, fresh, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await ConvergeAsync(name, entry, placement.RoleOf(declared, storage), declared, placement, fresh, cancellationToken).ConfigureAwait(false);
            }

            if (entry.State == DatasetState.Open && entry.Role == DatasetRole.Writer && entry.Dataset is { } written)
            {
                await ConvergeSettingsAsync(new DatasetName(name), written, declared, applied, placement, cancellationToken).ConfigureAwait(false);
            }

            ReportOpen(name, entry);
        }
    }

    /// <summary>
    /// Whether <paramref name="name"/> is a replica, or a copy whose
    /// promotion did not finish, and so is followed here and not claimed
    /// (ADR 0185 decisions 3 and 6).
    /// </summary>
    /// <remarks>
    /// The lineage is read once for a dataset this instance does not write,
    /// and again each round only while it says replica: that is how a member
    /// learns that another one promoted it. A member that would write the
    /// dataset follows it as a standby, tailing on the interval, so that it
    /// is warm when an operator promotes. This is not a store failure: the
    /// claim hold-off is not entered, and nothing is logged as one.
    /// </remarks>
    [DesignDecision(typeof(PromotionAcrossCopies.AReplicaIsNeverOpenedForWrite), Scope = ExceptionScope.Boundary)]
    private async Task<bool> FollowsAReplicaAsync(string name, Entry entry, DatasetDeclaration declared, Placement placement, DatasetStorage storage, bool fresh, CancellationToken cancellationToken)
    {
        entry.AwaitsShipping = false;
        bool holding = entry.State == DatasetState.Open && entry.Role == DatasetRole.Writer;

        // Declared a copy while this instance writes it (decision 10): the writer keeps writing, and readiness says
        // at once that the declaration and the store disagree. Read once per declaration, and again after a failure.
        if (declared.CopyOf is null || !holding || _objects is null || storage != DatasetStorage.ObjectStorage)
        {
            entry.CopyContradiction = null;
            entry.CopyChecked = null;
        }
        else if (entry.CopyChecked != declared.CopyOf)
        {
            try
            {
                entry.CopyContradiction = await _objects.CopyContradictionAsync(name, declared.CopyOf, cancellationToken).ConfigureAwait(false);
                entry.CopyChecked = declared.CopyOf;
            }
            catch (Exception error) when (error is System.IO.IOException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.InvalidDataException)
            {
                // Not read this round: asked again at the next.
            }
        }

        if (storage != DatasetStorage.ObjectStorage || _objects is null || declared.Closed || holding || (entry.ReplicaRead && entry.Replica == ReplicaState.None))
        {
            return false;
        }

        try
        {
            entry.Replica = await _objects.ReplicaStateAsync(name, cancellationToken).ConfigureAwait(false);
            entry.ReplicaRead = true;
        }
        catch (Exception error) when (error is System.IO.IOException or System.Net.Http.HttpRequestException or TimeoutException or System.IO.InvalidDataException)
        {
            // Not read this round: what was known stands, and an unknown one is found at the claim itself.
        }

        if (entry.Replica == ReplicaState.None && declared.CopyOf is null)
        {
            return false;
        }

        if (entry.Replica == ReplicaState.None)
        {
            // Declared a copy (ADR 0185 decision 3), and the store does not say replica. This fleet never
            // creates a dataset under such a declaration: only the source's shipper makes a copy.
            entry.ReplicaRead = false;

            try
            {
                if (!await _objects.ExistsAsync(name, cancellationToken).ConfigureAwait(false))
                {
                    entry.AwaitsShipping = true;
                    await WaitForTheCopyAsync(name, entry, "It is declared a copy of the dataset under '" + declared.CopyOf!.Prefix + "' at " + declared.CopyOf.Store
                        + ", and waits for the first shipping round: the source's shipper writes its lineage record and its log. Nothing is created here (ADR 0185).", DatasetFailure.Transient).ConfigureAwait(false);
                    return true;
                }

                if (await _objects.PromotedAtAsync(name, cancellationToken).ConfigureAwait(false) is null)
                {
                    await WaitForTheCopyAsync(name, entry, "It is declared a copy, and the store holds a dataset under its name that has no lineage record: that one is no copy, and is not written here. "
                        + "Remove varve:copyOf if it is this fleet's own dataset, or ship to another prefix (ADR 0185).", DatasetFailure.Configuration).ConfigureAwait(false);
                    return true;
                }
            }
            catch (Exception error) when (error is System.IO.IOException or System.Net.Http.HttpRequestException or TimeoutException)
            {
                await WaitForTheCopyAsync(name, entry, "It is declared a copy, and its store could not be read this round: " + error.Message, DatasetFailure.Transient).ConfigureAwait(false);
                return true;
            }

            // A promoted copy whose promotion finished: this fleet's own dataset from here on.
            entry.ReplicaRead = true;
            return false;
        }

        bool member = placement.HasWriterSet(declared, storage) ? placement.IsMember(declared) : placement.RoleOf(declared, storage) == DatasetRole.Writer;
        DatasetRole role = member ? DatasetRole.Standby : DatasetRole.Follower;

        if (entry.State != DatasetState.Open || entry.Role != role)
        {
            await SwitchAsync(name, entry, role, wait: fresh, abdicate: null, cancellationToken).ConfigureAwait(false);
        }
        else if (role == DatasetRole.Standby)
        {
            await TailAsync(name, entry, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    // A dataset declared a copy that is not there to follow yet: closed, with why. It is no failed open: nothing
    // is logged as one, and the claim hold-off is not entered.
    private static async Task WaitForTheCopyAsync(string name, Entry entry, string reason, DatasetFailure failure)
    {
        _ = name;

        if (entry.State == DatasetState.Open)
        {
            await entry.ReleaseAsync().ConfigureAwait(false);
        }

        entry.Placed(DatasetRole.Follower);
        entry.Fail(reason, failure);
    }

    // A writer's open that failed is logged at warning once (#251), and at
    // debug each round after it until the dataset has been open again: its
    // reason differs from attempt to attempt, a probe's key being random, so
    // a store that stays down would otherwise be a warning every attempt.
    // Readiness carries the latest reason. A follower waiting for its writer
    // to create the dataset is not a failure, and is silent.
    private void ReportOpen(string name, Entry entry)
    {
        if (entry.State == DatasetState.Open)
        {
            entry.Reported = false;
            return;
        }

        if (entry.State != DatasetState.Failed || entry.Role != DatasetRole.Writer || entry.Reason is not { } reason)
        {
            return;
        }

        string epoch = entry.FailedEpoch is { } taken ? taken.ToString(System.Globalization.CultureInfo.InvariantCulture) : "none taken";

        if (entry.Reported)
        {
            ReconcileLog.OpenStillFailing(_logger, name, epoch, reason);
            return;
        }

        entry.Reported = true;
        ReconcileLog.OpenFailed(_logger, name, epoch, entry.HoldOff?.Wait.TotalSeconds ?? 0, reason);
    }

    // What an open failed with, and what caused it: a store's write that
    // failed every attempt names the object, and its cause the status the
    // store answered.
    private static string Causes(Exception error)
    {
        System.Text.StringBuilder text = new(error.Message);

        for (Exception? cause = error.InnerException; cause is not null; cause = cause.InnerException)
        {
            text.Append(" Caused by: ").Append(cause.Message);
        }

        return text.ToString();
    }

    // The epoch a failed open as the writer left this instance holding, for
    // the log: the record's, when it names this instance and is not released.
    private async Task<long?> HeldEpochAsync(string name)
    {
        if (_objects is not { } objects)
        {
            return null;
        }

        try
        {
            return await objects.ReadWriterAsync(name, CancellationToken.None).ConfigureAwait(false) is { Released: null } record && record.Holder == objects.Instance
                ? record.Epoch.Value
                : null;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            return null;
        }
    }

    // Settings stay a commit kind of the dataset (ADR 0021), and its writer
    // converges them (ADR 0163 point 10): when the declared settings differ
    // from the dataset's, a Settings commit carries the management position
    // it converged to (ADR 0165). Its agent is the writer instance; its cause
    // names the position.
    private async Task ConvergeSettingsAsync(DatasetName name, Dataset dataset, DatasetDeclaration declared, ManagementPosition applied, Placement placement, CancellationToken cancellationToken)
    {
        if (declared.DefaultAccessScope is not { } scope)
        {
            return;
        }

        AccessScope wanted = scope == HistoryScope.Current ? AccessScope.Current : AccessScope.AllHistory;

        if (dataset.Settings.DefaultAccessScope == wanted)
        {
            return;
        }

        string position = applied.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        CommitMetadata metadata = new()
        {
            Agent = Varve.Rdf.RdfTerm.Iri(System.Text.Encoding.UTF8.GetBytes("urn:varve:writer:" + Uri.EscapeDataString(placement.Instance.Value))),
            Cause = Varve.Rdf.RdfTerm.Literal(System.Text.Encoding.UTF8.GetBytes("the declared settings at management position " + position)),
            Attachments = [Varve.Rdf.RdfTerm.Literal(System.Text.Encoding.UTF8.GetBytes(position), Varve.Rdf.RdfTerm.Iri(System.Text.Encoding.UTF8.GetBytes(ManagementOrder.PositionDatatype)))],
        };

        try
        {
            CommitResult result = await dataset.ChangeSettingsAsync(new SettingsChange { DefaultAccessScope = wanted }, metadata, null, cancellationToken).ConfigureAwait(false);

            if (result.Outcome == CommitOutcome.Committed)
            {
                _order.Observe(name, applied);
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            // Tried again on the next round.
            ReconcileLog.SettingsFailed(_logger, name.Value, error.Message);
        }
    }

    private async Task ConvergeAsync(string name, Entry entry, DatasetRole role, DatasetDeclaration declared, Placement placement, bool fresh, CancellationToken cancellationToken)
    {
        if (declared.Closed)
        {
            if (entry.State != DatasetState.Closed)
            {
                await entry.ReleaseAsync().ConfigureAwait(false);
            }

            entry.Placed(role);
            return;
        }

        if (entry.State == DatasetState.Open && entry.Role == DatasetRole.Follower && role == DatasetRole.Follower && !entry.AwaitingRelease && entry.Dataset is { ReopenDue: true })
        {
            // A follower that has applied more than MemtableLimit since its
            // open is opened again from the writer's newest catalog (ADR 0164
            // point 5); reads pinned to the old one finish on it.
            ReconcileLog.Reopened(_logger, name);
            await SwitchAsync(name, entry, DatasetRole.Follower, wait: false, abdicate: null, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (entry.State == DatasetState.Open && entry.Role == role && !entry.AwaitingRelease && !(role == DatasetRole.Writer && entry.Superseded))
        {
            return;
        }

        if (entry.State == DatasetState.Open && entry.Role == DatasetRole.Writer && role == DatasetRole.Writer && entry.Superseded)
        {
            // Superseded where it is placed: it stays superseded, serving
            // reads, and never claims on its own (ADR 0136), unless the newer
            // holder handed the dataset over by releasing it for placement
            // (ADR 0163 point 12), as a mistaken system writer does once it
            // learns it was superseded.
            WriterRecord? handed = await _objects!.ReadWriterAsync(name, cancellationToken).ConfigureAwait(false);

            if (handed is not { Released: ReleaseReason.Placement } || handed.Holder == placement.Instance)
            {
                return;
            }

            // The superseded writer holds the local cache's lease, which the
            // claim needs, and serves only reads: it is released first.
            await entry.ReleaseAsync().ConfigureAwait(false);
            await OpenEntryAsync(name, entry, DatasetRole.Writer, wait: true, cancellationToken).ConfigureAwait(false);
            return;
        }


        if (role != DatasetRole.Writer)
        {
            entry.AwaitingRelease = false;
        }
        else if (entry.Storage == DatasetStorage.ObjectStorage && (!fresh || entry.AwaitingRelease))
        {
            // A placement change, by events (ADR 0163 point 12): the newly
            // placed instance claims once it observes the old writer's
            // release. Until then it follows. At start an instance claims
            // its placement whatever the record says, fencing any
            // predecessor: the orchestrator's restart is the recovery. A
            // failed open tried again is not a start: it claims only from a
            // release too, or it would fence a writer placed since.
            WriterRecord? record = await _objects!.ReadWriterAsync(name, cancellationToken).ConfigureAwait(false);

            if (record is { Released: null } && record.Holder != placement.Instance)
            {
                if (entry.State != DatasetState.Open || entry.Role != DatasetRole.Follower)
                {
                    await SwitchAsync(name, entry, DatasetRole.Follower, wait: true, abdicate: null, cancellationToken).ConfigureAwait(false);
                }

                entry.AwaitingRelease = true;
                return;
            }

            entry.AwaitingRelease = false;
        }

        // Placed elsewhere: abdicate with the reason, so the new writer
        // claims on seeing it (ADR 0136 point 6).
        ReleaseReason? abdicate = entry.State == DatasetState.Open && entry.Role == DatasetRole.Writer && role != DatasetRole.Writer ? ReleaseReason.Placement : null;

        // A claim in an object store that failed is held off before it is
        // made again (ADR 0163, amended 2026-11-10): each one takes an epoch.
        bool claims = role == DatasetRole.Writer && entry.Storage == DatasetStorage.ObjectStorage;

        if (claims && entry.Held)
        {
            return;
        }

        // A dataset that failed is tried again every round, without the
        // lease wait its first open had: its holder may have released it.
        bool wait = fresh || entry.State != DatasetState.Failed;
        await SwitchAsync(name, entry, role, wait, abdicate, cancellationToken).ConfigureAwait(false);

        if (claims)
        {
            entry.Claimed(entry.State == DatasetState.Open && entry.Role == DatasetRole.Writer);
        }
    }

    // The dataset in its new role is opened first, then takes the entry's
    // place, and only then is the old one released: a request resolves one
    // or the other, never neither. A file dataset's lease is one per
    // directory, so it is released before it is taken again.
    private async Task SwitchAsync(string name, Entry entry, DatasetRole role, bool wait, ReleaseReason? abdicate, CancellationToken cancellationToken)
    {
        // A dataset not yet open here, and not failed, is listed opening while
        // it is opened, also where the open runs on a staged entry (#404).
        entry.BeginOpening(role);

        if (entry.Storage == DatasetStorage.File)
        {
            // An entry that holds nothing, as a failed open leaves it, is tried
            // again as it is. Released first, it would read Closed with no
            // reason for as long as the open is tried, and be listed closed and
            // counted ready while it is failing (#404).
            if (!entry.HoldsNothing)
            {
                await entry.ReleaseAsync().ConfigureAwait(false);
            }

            await OpenEntryAsync(name, entry, role, wait, cancellationToken).ConfigureAwait(false);
            return;
        }

        // A read-only open of an object-storage dataset keeps its cache in the
        // followers' directory. A follower's next open there is staged beside
        // it, so reads go on; one that has taken an epoch in place, claimed or
        // failing after the claim, holds that directory as a writer, and is
        // closed before its next read-only open, as a file dataset's is.
        if (entry.Storage == DatasetStorage.ObjectStorage && entry.State == DatasetState.Open && entry.OpenedToFollow && entry.Objects is { Epoch: not null } && role is DatasetRole.Follower or DatasetRole.Standby)
        {
            if (abdicate is { } released)
            {
                entry.ReleaseFor(released);

                if (released == ReleaseReason.Placement)
                {
                    ReconcileLog.Abdicated(_logger, name);
                }
            }

            await entry.ReleaseAsync().ConfigureAwait(false);
            await OpenEntryAsync(name, entry, role, wait, cancellationToken).ConfigureAwait(false);
            return;
        }

        Entry staged = new(entry.Storage);
        await OpenEntryAsync(name, staged, role, wait, cancellationToken).ConfigureAwait(false);

        if (staged.State == DatasetState.Failed && entry.State == DatasetState.Open && entry.Role != DatasetRole.Elsewhere && role != DatasetRole.Elsewhere)
        {
            // The old role keeps serving; the new one is tried next round.
            ReconcileLog.SwitchFailed(_logger, name, staged.Reason ?? "no reason");
            return;
        }

        if (abdicate is { } reason)
        {
            entry.ReleaseFor(reason);

            if (reason == ReleaseReason.Placement)
            {
                ReconcileLog.Abdicated(_logger, name);
            }
        }

        Entry previous;

        lock (_gate)
        {
            previous = entry.Take(staged);
        }

        await previous.ReleaseAsync().ConfigureAwait(false);
    }

    /// <summary>
    /// Closes every dataset: each drains its sequencer, so a commit in progress
    /// finishes, then releases its lease (ADR 0101). The active segment is not
    /// sealed.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        List<Entry> entries;

        lock (_gate)
        {
            entries = [.. _entries.Values];
            _entries.Clear();
        }

        foreach (Entry entry in entries)
        {
            // A writer in an object store releases for shutdown: what is in
            // flight is answered writer-stepped-down (ADR 0179 point 6).
            entry.StepDownForShutdown();
            await entry.ReleaseAsync().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// The highest writer epoch an open follower's storage has adopted, or
    /// none: the writer directory compares it with its route's (ADR 0179
    /// point 12).
    /// </summary>
    internal long? AdoptedEpochOf(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) ? entry.AdoptedEpoch : null;
        }
    }

    /// <summary>
    /// Whether an open dataset's storage no longer holds its writer epoch
    /// (ADR 0136): readiness reports it <c>superseded</c>.
    /// </summary>
    internal bool IsSuperseded(DatasetName name)
    {
        lock (_gate)
        {
            return _entries.TryGetValue(name.Value, out Entry? entry) && entry.Superseded;
        }
    }

    // Opens the entry's dataset in the role; on failure the entry is Failed
    // with the reason and nothing is held.
    private async Task OpenEntryAsync(string name, Entry entry, DatasetRole role, bool wait, CancellationToken cancellationToken)
    {
        if (Opening is { } opening)
        {
            await opening(name, cancellationToken).ConfigureAwait(false);
        }

        entry.Placed(role);
        entry.FailedEpoch = null;

        if (role == DatasetRole.Elsewhere)
        {
            return;
        }

        entry.BeginOpening(role);

        // The bounds are a durable backend's; the memory backend has no flush
        // for a batch to share, and writes each request alone (ADR 0124).
        // The event catalogue's check gates every write path (ADR 0145).
        DatasetOptions options = new() { Clock = _clock, Name = name, GroupCommit = entry.Storage == DatasetStorage.Memory ? null : _groupCommit, ExtentMerges = _merges, MemtableLimit = _memtableLimit, SeekDirectoryCache = _seekDirectoryCache, Validators = [new EventCatalogueValidator(new DatasetName(name), () => _moved(name)), new ReportGraphGuard(), new InferenceGraphGuard()] };

        try
        {
            if (entry.Storage == DatasetStorage.Memory)
            {
                entry.Opened(await Dataset.CreateAsync(new MemoryStorage(), new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false), null);
                return;
            }

            if (entry.Storage == DatasetStorage.ObjectStorage)
            {
                if (_objects is null)
                {
                    entry.Fail("Varve:ObjectStorage is not configured, so an ObjectStorage dataset has nowhere to be.", DatasetFailure.Configuration);
                    return;
                }

                bool follows = role is DatasetRole.Follower or DatasetRole.Standby;

                if (follows && !await _objects.ExistsAsync(name, cancellationToken).ConfigureAwait(false))
                {
                    entry.Fail("Its writer has not created it yet; it is followed once it has.");
                    return;
                }

                Backend objects = await _objects.OpenAsync(name, follows ? ObjectStorageAccess.ReadOnly : ObjectStorageAccess.Write, _address, cancellationToken).ConfigureAwait(false);

                try
                {
                    Dataset dataset;

                    if (follows)
                    {
                        dataset = await Dataset.OpenFollowerAsync(objects, options, cancellationToken).ConfigureAwait(false);
                    }
                    else
                    {
                        bool held = !(await objects.Log.ReadManifestAsync(cancellationToken).ConfigureAwait(false)).IsEmpty;
                        dataset = held
                            ? await Dataset.OpenAsync(objects, options, cancellationToken).ConfigureAwait(false)
                            : await Dataset.CreateAsync(objects, new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false);
                    }

                    entry.Opened(dataset, objects);
                }
                catch
                {
                    // The epoch it had taken, for the log, before the close releases it.
                    entry.FailedEpoch = objects.Epoch?.Value;
                    await objects.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }
            else
            {
                if (_root is null)
                {
                    entry.Fail("Varve:DatasetsRoot is not configured, so a File dataset has nowhere to be.", DatasetFailure.Configuration);
                    return;
                }

                string directory = Path.Combine(_root, name);
                bool exists = Directory.Exists(Path.Combine(directory, "log"));
                FileStorage files = await LeaseAsync(name, directory, wait ? _leaseWait : TimeSpan.Zero, cancellationToken).ConfigureAwait(false);

                try
                {
                    Dataset dataset = exists
                        ? await Dataset.OpenAsync(files, options, cancellationToken).ConfigureAwait(false)
                        : await Dataset.CreateAsync(files, new DatasetId(Guid.NewGuid()), options, cancellationToken).ConfigureAwait(false);
                    entry.Opened(dataset, files);
                }
                catch
                {
                    await files.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }

            if (role == DatasetRole.Writer && entry.Dataset is { } written)
            {
                await SeedOrderAsync(new DatasetName(name), written, cancellationToken).ConfigureAwait(false);
                WarmKeys(name, written);
            }
        }
        catch (DatasetIsReplicaException replica) when (role == DatasetRole.Writer)
        {
            // Found at the claim itself (ADR 0185 decision 3): followed from here on, and not a failure.
            entry.Replica = replica.IsPromotionIncomplete ? ReplicaState.PromotionIncomplete : ReplicaState.Replica;
            entry.ReplicaRead = true;
            await OpenEntryAsync(name, entry, DatasetRole.Standby, wait, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (entry.Storage == DatasetStorage.ObjectStorage && role == DatasetRole.Writer)
            {
                entry.FailedEpoch ??= await HeldEpochAsync(name).ConfigureAwait(false);
            }

            entry.Fail(Causes(error), Classify(error));
        }
    }

    /// <summary>
    /// Whether a retry can help a dataset that failed to open (ADR 0242): a
    /// log that does not verify is damage, and a format this build does not
    /// read needs an upgrade; anything else is tried again.
    /// </summary>
    internal static DatasetFailure Classify(Exception error)
    {
        for (Exception? cause = error; cause is not null; cause = cause.InnerException)
        {
            switch (cause)
            {
                case LogVerificationException:
                    return DatasetFailure.Damaged;
                case UnsupportedFormatException:
                    return DatasetFailure.Configuration;
            }
        }

        return DatasetFailure.Transient;
    }

    // The highest management position the dataset records is its head
    // commit's (ADR 0165): positions never decrease along the log.
    /// <summary>
    /// Starts reading <paramref name="dataset"/>'s idempotency keys from its
    /// log, now that this instance writes it (ADR 0246), and returns without
    /// waiting: the open and a takeover are not made longer, and a keyed
    /// write that comes first waits for the reading. A failure is logged,
    /// and the first keyed write reads the log itself.
    /// </summary>
    internal void WarmKeys(string name, Dataset dataset)
    {
        Task warming = _keys.PrepareAsync(dataset).AsTask();
        _ = warming.ContinueWith(
            done => ReconcileLog.KeysNotWarmed(_logger, name, done.Exception!.GetBaseException().Message),
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted,
            TaskScheduler.Default);
    }

    private async Task SeedOrderAsync(DatasetName name, Dataset dataset, CancellationToken cancellationToken)
    {
        if (dataset.Head.Value == 0)
        {
            return;
        }

        // ADR 0185 decision 8: a commit at or below a promoted copy's promoted position records a position in
        // another fleet's system dataset. The watermark is never seeded from one, or every write here would
        // wait for a management position this fleet may never reach.
        if (_objects is not null && await IsForeignAsync(name, dataset.Head, cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        // The head commit's header alone (#310): the delta is never read.
        CommitHeaderTerms head = await dataset.ReadMetadataAsync(dataset.Head, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<Varve.Rdf.RdfTerm> attachments = head.Attachments;

        if (ManagementOrder.PositionOf(attachments) is { } recorded)
        {
            _order.Observe(name, recorded);
        }
    }

    // Whether the commit at a position was written under the fleet a promoted copy was shipped from. The
    // lineage is read once per open of a dataset this instance writes.
    [DesignDecision(typeof(PromotionAcrossCopies.AManagementPositionBelongsToItsFleet), Scope = ExceptionScope.Boundary)]
    private async Task<bool> IsForeignAsync(DatasetName name, Position position, CancellationToken cancellationToken)
    {
        Entry? entry;

        lock (_gate)
        {
            entry = _entries.TryGetValue(name.Value, out Entry? held) ? held : null;
        }

        if (entry is not { Storage: DatasetStorage.ObjectStorage })
        {
            return false;
        }

        return await _objects!.PromotedAtAsync(name.Value, cancellationToken).ConfigureAwait(false) is { } promoted && position.Value <= promoted.Value;
    }

    private async Task DeleteStorageAsync(string name, DatasetStorage storage, CancellationToken cancellationToken)
    {
        if (storage == DatasetStorage.ObjectStorage && _objects is { } objects)
        {
            await objects.DeleteAsync(name, cancellationToken).ConfigureAwait(false);
        }

        if (storage == DatasetStorage.File && _root is { } root)
        {
            string directory = Path.Combine(root, name);

            if (Directory.Exists(directory))
            {
                // The log, the derived data and the lease file.
                Directory.Delete(directory, recursive: true);
            }
        }
    }

    // A refused lease is waited for, never taken (ADR 0116): a predecessor
    // may still be draining. Retried each second for Varve:Lease:WaitFor,
    // logging who holds it; then the exception stands and the entry fails
    // with the holder as its reason.
    private async Task<FileStorage> LeaseAsync(string name, string directory, TimeSpan leaseWait, CancellationToken cancellationToken)
    {
        DateTimeOffset started = _clock.GetUtcNow();

        while (true)
        {
            try
            {
                return await FileStorage.OpenAsync(new DatasetDirectory(directory), new FileStorageOptions { Clock = _clock }, cancellationToken).ConfigureAwait(false);
            }
            catch (DatasetLeasedException held) when (_clock.GetUtcNow() - started < leaseWait)
            {
                LeaseLog.Waiting(_logger, name, held.Message);
                await Task.Delay(TimeSpan.FromSeconds(1), _clock, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private static partial class LeaseLog
    {
        [LoggerMessage(EventId = 2, Level = LogLevel.Warning, Message = "The dataset '{Name}' is leased elsewhere; waiting for it to be released (ADR 0116): {Holder}")]
        internal static partial void Waiting(ILogger logger, string name, string holder);
    }

    private static partial class ReconcileLog
    {
        [LoggerMessage(EventId = 3, Level = LogLevel.Information, Message = "The dataset '{Name}' is placed on another instance; this instance released its epoch with the reason placement (ADR 0163).")]
        internal static partial void Abdicated(ILogger logger, string name);

        [LoggerMessage(EventId = 4, Level = LogLevel.Warning, Message = "The dataset '{Name}' is no longer declared; its writer deleted its storage (ADR 0163).")]
        internal static partial void Deleted(ILogger logger, string name);

        [LoggerMessage(EventId = 6, Level = LogLevel.Warning, Message = "The dataset '{Name}' did not open in its new role, and keeps its old one until the next round: {Reason}")]
        internal static partial void SwitchFailed(ILogger logger, string name, string reason);

        [LoggerMessage(EventId = 5, Level = LogLevel.Warning, Message = "The dataset '{Name}' did not take its declared settings; tried again on the next round: {Reason}")]
        internal static partial void SettingsFailed(ILogger logger, string name, string reason);

        [LoggerMessage(EventId = 7, Level = LogLevel.Information, Message = "The follower of '{Name}' applied more than its memtable limit since it opened, and opens again from the writer's newest catalog (ADR 0164).")]
        internal static partial void Reopened(ILogger logger, string name);

        [LoggerMessage(EventId = 20, Level = LogLevel.Warning, Message = "The dataset '{Name}' did not open as its writer (epoch: {Epoch}), and is tried again after a hold-off, {HoldOff:0.###} s now and doubling to 30 s while it fails: {Reason}")]
        internal static partial void OpenFailed(ILogger logger, string name, string epoch, double holdOff, string reason);

        [LoggerMessage(EventId = 22, Level = LogLevel.Warning, Message = "The idempotency keys of '{Name}' were not read ahead (ADR 0246); its first keyed write reads them: {Reason}")]
        internal static partial void KeysNotWarmed(ILogger logger, string name, string reason);

        [LoggerMessage(EventId = 21, Level = LogLevel.Debug, Message = "The dataset '{Name}' still does not open as its writer (epoch: {Epoch}): {Reason}")]
        internal static partial void OpenStillFailing(ILogger logger, string name, string epoch, string reason);
    }

    /// <summary>One dataset's slot: its storage, its role, its state, and what it holds while open.</summary>
    [Contract(typeof(WarmStandbysAndTheWriterSet.WarmIsDefaultProjectionCaughtUp), Role = "an open dataset, and whether it is a warm standby")]
    private sealed class Entry(DatasetStorage storage)
    {
        internal DatasetStorage Storage { get; } = storage;

        internal DatasetRole Role { get; private set; } = DatasetRole.Elsewhere;

        internal DatasetState State { get; private set; } = DatasetState.Closed;

        internal string? Reason { get; private set; }

        /// <summary>When failed, whether a retry can help (ADR 0242).</summary>
        internal DatasetFailure Failure { get; private set; }

        internal Dataset? Dataset { get; private set; }

        /// <summary>Whether the entry holds neither a dataset nor its storage, as a failed open leaves it (#404).</summary>
        internal bool HoldsNothing => Dataset is null && Files is null;

        /// <summary>
        /// Marks an entry that is closed and holds nothing as being opened in
        /// <paramref name="role"/>, so that it is listed opening, and not ready,
        /// until its attempt ends opened or failed (ADR 0113 point 2; ADR 0163,
        /// amended 2026-12-08). A failed entry stays failed while it is tried
        /// again, and a dataset placed elsewhere is not opened here at all.
        /// </summary>
        internal void BeginOpening(DatasetRole role)
        {
            if (role != DatasetRole.Elsewhere && State == DatasetState.Closed && HoldsNothing)
            {
                State = DatasetState.Opening;
                Reason = Storage == DatasetStorage.File
                    ? "being opened here; it may be waiting for a lease another process holds, up to Varve:Lease:WaitFor (ADR 0116)"
                    : "being opened here";
            }
        }

        /// <summary>What the dataset's lineage said when it was last read (ADR 0185): a replica is followed and never claimed.</summary>
        internal ReplicaState Replica { get; set; }

        /// <summary>Whether the dataset is declared a copy that its first shipping round has not written yet.</summary>
        internal bool AwaitsShipping { get; set; }

        /// <summary>What contradicts this dataset's declaration as a copy while this instance writes it (ADR 0185 decision 10), or none.</summary>
        internal string? CopyContradiction { get; set; }

        /// <summary>The copy declaration <see cref="CopyContradiction"/> was read for.</summary>
        internal CopySourceDeclaration? CopyChecked { get; set; }

        /// <summary>Whether the lineage has been read since this entry was made.</summary>
        internal bool ReplicaRead { get; set; }

        /// <summary>Placed here and following until the previous writer's release is seen.</summary>
        internal bool AwaitingRelease { get; set; }

        // The storage the dataset was opened on, released after it: a
        // directory's lease, or an object store's epoch (ADR 0136).
        private IAsyncDisposable? Files { get; set; }

        internal bool Superseded => Files is Backend { IsSuperseded: true };

        internal long? AdoptedEpoch => Files is Backend { AdoptedEpoch: { } epoch } ? epoch.Value : null;

        /// <summary>The derived store on this machine, where a projection of the server's own keeps its state (ADR 0174): a file dataset's; none for memory or an object store.</summary>
        internal IDerivedStore? LocalDerived => Files is FileStorage files ? files.Derived : null;

        internal void Placed(DatasetRole role) => Role = role;

        /// <summary>The writer set this instance last applied, to compare the next declaration with (ADR 0180 point 2); none before the first.</summary>
        internal (string? PlacedOn, IReadOnlyList<string> StandbyOn)? Applied { get; set; }

        /// <summary>Whether the start rule has decided this dataset's role in this process (ADR 0180 point 3): set once the dataset is open, so a start whose open failed is decided again.</summary>
        internal bool Started { get; set; }

        /// <summary>The writer epoch a failed open had taken, when it had taken one: for the log.</summary>
        internal long? FailedEpoch { get; set; }

        /// <summary>Whether the failed open was logged at warning since the dataset was last open, so that it is logged once.</summary>
        internal bool Reported { get; set; }

        /// <summary>This instance's hold-off for the dataset (ADR 0163, amended 2026-11-10); none on an entry staged for a switch.</summary>
        internal ClaimHoldOff? HoldOff { get; init; }

        /// <summary>This instance's releases of the dataset for storage-error or local-disk-error, as readiness reports them; none on an entry staged for a switch.</summary>
        internal OwnRelease? Degraded { get; init; }

        /// <summary>Whether this round is one the hold-off sits out: no claim is made in it.</summary>
        internal bool Held { get; set; }

        /// <summary>A claim's outcome, for the hold-off: open as the writer ends it, anything else lengthens it.</summary>
        internal void Claimed(bool opened)
        {
            // A replica found at the claim is not a store that failed (ADR 0185 decision 3).
            if (!opened && Replica != ReplicaState.None)
            {
                return;
            }

            if (opened)
            {
                HoldOff?.Succeeded();
            }
            else
            {
                HoldOff?.Failed();
            }
        }

        /// <summary>Whether the dataset was opened to follow, read-only, in the followers' directory: a standby that claimed in place still is.</summary>
        internal bool OpenedToFollow { get; private set; }

        /// <summary>Whether an advance has completed since the dataset was opened, and whether the last one succeeded (ADR 0180 point 6).</summary>
        internal bool AdvancedSinceOpen { get; private set; }

        internal bool LastAdvanceFailed { get; private set; }

        /// <summary>The storage the dataset is open on, when it is an object store's.</summary>
        internal Backend? Objects => Files as Backend;

        /// <summary>
        /// Whether this standby may claim the dataset (ADR 0180 point 6): it
        /// tails on the interval, its last advance succeeded, its default
        /// projection has caught up with what it applied, it is not due a
        /// re-open, and it has advanced since it opened.
        /// </summary>
        internal bool Warm => Role == DatasetRole.Standby && State == DatasetState.Open && Dataset is { IsFollower: true, ReopenDue: false } dataset
            && AdvancedSinceOpen && !LastAdvanceFailed && dataset.ProjectionPosition == dataset.Head;

        internal void Advanced(bool succeeded)
        {
            AdvancedSinceOpen |= succeeded;
            LastAdvanceFailed = !succeeded;
        }

        internal void Opened(Dataset dataset, IAsyncDisposable? files)
        {
            Dataset = dataset;
            Files = files;
            OpenedToFollow = dataset.IsFollower;
            State = DatasetState.Open;
            Reason = null;
            FailedEpoch = null;
            AdvancedSinceOpen = false;
            LastAdvanceFailed = false;
        }

        internal void Fail(string reason, DatasetFailure failure = DatasetFailure.Transient)
        {
            State = DatasetState.Failed;
            Reason = reason;
            Failure = failure;
        }

        /// <summary>
        /// Takes <paramref name="staged"/>'s role, state and what it holds;
        /// answers an entry holding what this one held, to release.
        /// </summary>
        internal Entry Take(Entry staged)
        {
            Entry previous = new(Storage) { Dataset = Dataset, Files = Files, State = State, Role = Role };
            Dataset = staged.Dataset;
            Files = staged.Files;
            State = staged.State;
            Reason = staged.Reason;
            Failure = staged.Failure;
            FailedEpoch = staged.FailedEpoch;
            Role = staged.Role;
            OpenedToFollow = staged.OpenedToFollow;
            AdvancedSinceOpen = false;
            LastAdvanceFailed = false;
            staged.Dataset = null;
            staged.Files = null;
            return previous;
        }

        internal void StepDownForShutdown()
        {
            if (Files is Backend { ReleaseOnClose: ReleaseReason.Shutdown } && Dataset is { IsFollower: false } writer)
            {
                writer.StepDown(Commands.ObjectLease.Shown(ReleaseReason.Shutdown));
            }
        }

        internal void ReleaseFor(ReleaseReason reason)
        {
            if (Files is Backend objects)
            {
                objects.ReleaseOnClose = reason;

                // The requests in flight are answered writer-stepped-down from here (ADR 0179 point 6).
                if (Dataset is { IsFollower: false } writer)
                {
                    writer.StepDown(Commands.ObjectLease.Shown(reason));
                }
            }
        }

        internal async ValueTask ReleaseAsync()
        {
            Dataset? dataset = Dataset;
            IAsyncDisposable? files = Files;
            Dataset = null;
            Files = null;
            State = DatasetState.Closed;
            Reason = null;

            if (dataset is not null)
            {
                await dataset.DisposeAsync().ConfigureAwait(false);
            }

            if (files is not null)
            {
                await files.DisposeAsync().ConfigureAwait(false);
            }
        }
    }
}

/// <summary>
/// Where datasets are written (ADR 0163 point 12): this instance's name,
/// whether it may claim at all, whether it writes the system dataset, and
/// whether the fleet is one instance.
/// </summary>
[Contract(typeof(WarmStandbysAndTheWriterSet.WriterSetIsPlacedOnAndStandbyOn), Role = "where this instance stands in a dataset's writer set")]
internal sealed record Placement(WriterInstance Instance, bool MayClaim, bool SystemWriter, bool FleetOfOne)
{
    /// <summary>This instance's role in a declared dataset.</summary>
    internal DatasetRole RoleOf(DatasetDeclaration declared, DatasetStorage storage)
    {
        if (FleetOfOne)
        {
            return DatasetRole.Writer;
        }

        bool placedHere = declared.PlacedOn is { } placed ? placed == Instance.Value : SystemWriter;

        if (placedHere && MayClaim)
        {
            return DatasetRole.Writer;
        }

        return storage == DatasetStorage.ObjectStorage ? DatasetRole.Follower : DatasetRole.Elsewhere;
    }

    /// <summary>
    /// Whether a dataset has a writer set beyond its preferred writer (ADR
    /// 0180 point 1): automatic handover, standbys, and an object store. A
    /// fleet of one has none: it writes everything.
    /// </summary>
    internal bool HasWriterSet(DatasetDeclaration declared, DatasetStorage storage) =>
        !FleetOfOne && storage == DatasetStorage.ObjectStorage && declared.AutomaticHandover && declared.StandbyOn.Count > 0;

    /// <summary>Whether this instance is the dataset's preferred writer: its <c>placedOn</c>, or the system writer when none is declared.</summary>
    internal bool IsPreferred(DatasetDeclaration declared) => declared.PlacedOn is { } placed ? placed == Instance.Value : SystemWriter;

    /// <summary>Whether this instance is in the dataset's writer set, and may claim at all.</summary>
    internal bool IsMember(DatasetDeclaration declared) => MayClaim && (IsPreferred(declared) || declared.StandbyOn.Contains(Instance.Value));
}
