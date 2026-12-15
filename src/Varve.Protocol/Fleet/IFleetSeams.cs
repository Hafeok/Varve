// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Varve.Management.Model;
using Varve.Protocol.Model;
using Varve.Rdf;
using Varve.Store;
using Varve.Store.Log;

namespace Varve.Protocol;

/// <summary>
/// Where a write is sent (ADR 0168): the host's knowledge of who writes each
/// dataset of its fleet, and of the system dataset. A host that is a fleet of
/// one leaves it unset, and every write is local.
/// </summary>
[Contract(typeof(WriteRoutingByForwarding.WriterDirectorySeam), Role = "the host's answer to who writes a dataset, or the system dataset")]
public interface IWriterDirectory
{
    /// <summary>This instance's name, sent in the hop header of what it forwards.</summary>
    WriterName Instance { get; }

    /// <summary>Who writes <paramref name="target"/>, as this instance last learned.</summary>
    ValueTask<WriterRoute> RouteAsync(WriterTarget target, CancellationToken cancellationToken);

    /// <summary>
    /// What a forward learned: the writer named was not the writer, or could
    /// not be reached. The next route is read again.
    /// </summary>
    void Stale(WriterTarget target);

    /// <summary>
    /// The instance that holds <paramref name="target"/>'s writer epoch as the
    /// store records it now, whatever this instance believes its own role is:
    /// what a superseded writer names in its refusal (ADR 0242). Null when no
    /// other instance holds it, or the directory cannot tell; by default, null.
    /// </summary>
    ValueTask<WriterHolder?> HolderAsync(WriterTarget target, CancellationToken cancellationToken) => ValueTask.FromResult<WriterHolder?>(null);
}

/// <summary>
/// The management plane as the data plane needs it (ADRs 0163, 0165): the
/// position whose grants are in force here, one advance of the system
/// follower when a request asks for more, and the check that keeps the
/// management positions a dataset records from decreasing.
/// </summary>
[Contract(typeof(TheManagementPlane.GrantsAtAppliedPosition), Role = "the host's applied management position and its advance")]
public interface IManagementAuthority
{
    /// <summary>The management position whose grants this instance enforces now.</summary>
    ManagementPosition Applied { get; }

    /// <summary>Advances the system follower once; returns the position applied after.</summary>
    ValueTask<ManagementPosition> AdvanceAsync(CancellationToken cancellationToken);

    /// <summary>
    /// The validator a write to <paramref name="dataset"/>, authorised at
    /// <paramref name="authorised"/>, carries into the sequencer: it refuses
    /// the commit with <c>management-behind</c> when the dataset's log
    /// already records a later position (ADR 0165).
    /// </summary>
    ICommitValidator OrderOf(DatasetName dataset, ManagementPosition authorised);
}

/// <summary>
/// A follower advanced on demand (ADR 0164): before a read, when its last
/// advance is older than the host's interval or the read asks for a later
/// position.
/// </summary>
[Contract(typeof(TheTier1Follower.FollowOnDemand), Role = "the host's on-demand advance of a follower before a read")]
public interface IDatasetFollowing
{
    /// <summary>
    /// Advances <paramref name="dataset"/>, a follower, when its last advance
    /// is older than the interval or <paramref name="atLeast"/> is above its head.
    /// </summary>
    ValueTask FollowAsync(DatasetName name, Dataset dataset, Position? atLeast, CancellationToken cancellationToken);
}

/// <summary>
/// The management plane's state in this instance (ADR 0163): the system
/// dataset it holds, as writer or follower, the grants it enforces, and what
/// readiness and <c>/manage/system</c> report. The management endpoints read
/// and commit through it; a host with no management plane leaves it unset.
/// </summary>
[Contract(typeof(TheManagementPlane.SystemDatasetPerFleet), Role = "the host's system dataset and its grants")]
public interface IManagementPlane
{
    /// <summary>The fleet's system dataset, as this instance holds it.</summary>
    Dataset System { get; }

    /// <summary>The grants at the position this instance has applied.</summary>
    Varve.Management.GrantTable Table { get; }

    /// <summary>What <c>/manage/system</c> and readiness report.</summary>
    ManagementStatus Status { get; }

    /// <summary>The validator every commit to the system dataset runs (ADR 0166): the code validator over the graphs it touches.</summary>
    ICommitValidator Validator { get; }

    /// <summary>
    /// Checks each shapes binding of <paramref name="proposed"/> against the
    /// dataset it gates, where this instance holds it, before the management
    /// commit is submitted (ADR 0169's R4): the refusal of the first one
    /// refused, as a validator's report, or null. None by default.
    /// </summary>
    IReadOnlyList<RdfTerm>? CheckBindings(Declarations proposed) => null;

    /// <summary>
    /// Takes the run of <paramref name="dataset"/>'s event declarations move
    /// on this instance, waiting for a run in progress (ADR 0167, amended for
    /// #254): one run at a time, so a request's answer is about its own run.
    /// Disposing the result ends the run. By default every run proceeds at
    /// once.
    /// </summary>
    ValueTask<System.IDisposable> EnterMoveAsync(DatasetName dataset, CancellationToken cancellationToken) =>
        ValueTask.FromResult<System.IDisposable>(new EveryMoveRun());

    /// <summary>
    /// Takes the run of <paramref name="dataset"/>'s event declarations move
    /// on this instance if none is in progress, without waiting: null when
    /// one is. The interval loop's resume takes it so, and leaves a move to
    /// the run that holds it (ADR 0167, amended for #254). By default every
    /// run proceeds at once.
    /// </summary>
    System.IDisposable? TryEnterMove(DatasetName dataset) => new EveryMoveRun();

    /// <summary>
    /// The shipping targets of <paramref name="proposed"/> whose provider the
    /// compatibility page compiled into this build does not list as verified
    /// (ADR 0184 decision 9). An apply is never refused for one: its answer
    /// carries a notice for each. None by default.
    /// </summary>
    IReadOnlyList<UntestedTarget> UntestedTargets(Declarations proposed) => [];

    /// <summary>
    /// The first dataset <paramref name="proposed"/> declares a copy
    /// (<c>varve:copyOf</c>) that this instance can see is written in this
    /// fleet with no lineage naming that source (ADR 0185 decision 10), or
    /// null. The apply is refused for it before anything is committed. Where
    /// the instance cannot see it, the store unread or the dataset another
    /// instance's, the answer is null and readiness reports the
    /// contradiction once the declaration is applied. None by default.
    /// </summary>
    ValueTask<CopyRefusal?> CheckCopiesAsync(Declarations proposed, CancellationToken cancellationToken) => default;

    /// <summary>A shapes binding of <paramref name="dataset"/> at the applied position, with its classification where this instance holds the dataset; null when there is no such binding. None by default.</summary>
    BindingDescription? DescribeBinding(DatasetName dataset, RdfTerm binding) => null;

    /// <summary>
    /// A TBox binding of <paramref name="dataset"/> at the applied position,
    /// with the graphs whose content forces a full read of a schema it
    /// meets, where this instance holds the dataset (ADR 0194); null when
    /// there is no such binding. None by default.
    /// </summary>
    TBoxBindingDescription? DescribeTBoxBinding(DatasetName dataset, RdfTerm binding) => null;

    /// <summary>
    /// What <c>GET /manage/datasets/{name}/state</c> reports of a dataset's
    /// handover (ADR 0180 point 7): the writer epoch, whether this instance is
    /// a warm standby, the writer set, and the epoch history, written as
    /// fields of the state's object. Null when the dataset is in no object
    /// store, so it has no epoch. None by default.
    /// </summary>
    ValueTask<System.Action<System.Text.Json.Utf8JsonWriter>?> DescribeHandoverAsync(DatasetName dataset, CancellationToken cancellationToken) => default;

    /// <summary>
    /// A takeover request (ADR 0179 point 6): this instance, a warm standby
    /// of <paramref name="dataset"/> (the system dataset when null), claims
    /// the epoch after <paramref name="epoch"/> with the trigger
    /// <c>probe</c>, only if the writer record still shows it. Answered here,
    /// never forwarded: it acts on the store, and it must work when the
    /// system writer is the instance that failed. Null when this instance has
    /// no object store, so no epoch to take. None by default.
    /// </summary>
    ValueTask<TakeoverOutcome?> TakeoverAsync(DatasetName? dataset, TakeoverEpoch epoch, CancellationToken cancellationToken) => default;

    /// <summary>
    /// The fleet that wrote the commit of <paramref name="dataset"/> at
    /// <paramref name="position"/>, where it is not this one (ADR 0185
    /// decision 8): every commit of a replica, and every commit at or below
    /// a promoted copy's promoted position. Null for a commit this fleet
    /// wrote. It is asked only for what a foreign commit's recorded position
    /// meant, events and audit, and never for authorisation. None by default.
    /// </summary>
    ValueTask<ForeignFleet?> ForeignFleetAsync(DatasetName dataset, Position position, CancellationToken cancellationToken) => default;

    /// <summary>
    /// Promotes the replica <paramref name="dataset"/> on this instance (ADR
    /// 0185 decision 4): answered here and never forwarded, since it acts on
    /// the store and not on a declaration. Null where this instance has no
    /// object store. None by default.
    /// </summary>
    ValueTask<PromotionAnswer?> PromoteAsync(DatasetName dataset, PromotionAsk ask, CancellationToken cancellationToken) => default;
}

/// <summary>The run of a move on a host that does not keep moves one at a time: ending it releases nothing.</summary>
internal sealed class EveryMoveRun : System.IDisposable
{
    public void Dispose()
    {
    }
}
