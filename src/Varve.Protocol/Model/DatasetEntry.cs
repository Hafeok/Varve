// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

using DecisionDriven;
using DecisionDriven.Ledger.Varve;
using Varve.Store.Log;

namespace Varve.Protocol.Model;

/// <summary>What a dataset is kept in (ADR 0106): a directory under the host's root, or memory.</summary>
public enum DatasetStorage : byte
{
    /// <summary>A directory under the host's root; durable.</summary>
    File = 0,

    /// <summary>Memory; gone with the process.</summary>
    Memory = 1,

    /// <summary>A prefix in the host's object store; durable as the store is (ADRs 0134, 0139).</summary>
    ObjectStorage = 2,
}

/// <summary>How the host came to know a dataset (ADR 0106).</summary>
public enum DatasetOrigin : byte
{
    /// <summary>Named in the host's configuration.</summary>
    Configured = 0,

    /// <summary>Its directory was found under the root at start, or opened by name later.</summary>
    Discovered = 1,

    /// <summary>Created through the admin API in this process.</summary>
    Created = 2,

    /// <summary>Declared in the fleet's system dataset (ADR 0163).</summary>
    Declared = 3,
}

/// <summary>What this instance is to a dataset (ADRs 0163, 0164).</summary>
public enum DatasetRole : byte
{
    /// <summary>It writes the dataset: it holds its writer epoch, or the dataset is not in an object store.</summary>
    Writer = 0,

    /// <summary>It follows the dataset its writer writes, serves its reads and forwards its writes.</summary>
    Follower = 1,

    /// <summary>The dataset is placed on another instance and not in an object store, so this one cannot serve it.</summary>
    Elsewhere = 2,

    /// <summary>It follows the dataset as a member of its writer set, on the interval, and may claim it when the holder releases it (ADR 0180).</summary>
    Standby = 3,
}

/// <summary>A dataset's state in the host (ADR 0106).</summary>
public enum DatasetState : byte
{
    /// <summary>Open and served.</summary>
    Open = 0,

    /// <summary>Closed by the admin API: its directory is there, it answers nothing, and a restart or <c>open</c> serves it again.</summary>
    Closed = 1,

    /// <summary>A directory that did not open, with the reason; never skipped (ADR 0106).</summary>
    Failed = 2,

    /// <summary>
    /// Being opened, with no open or failed attempt to show yet: its first
    /// open here, or its open after being declared closed, which may wait for
    /// a lease another process holds (ADR 0116). Not ready (ADR 0113 point 2;
    /// ADR 0163, amended 2026-12-08). A dataset that failed stays failed while
    /// its open is tried again.
    /// </summary>
    Opening = 3,
}

/// <summary>The answer to an admin operation on a dataset (ADR 0106).</summary>
public enum AdminOutcome : byte
{
    /// <summary>Done.</summary>
    Done = 0,

    /// <summary>No dataset of that name in the state the operation needs.</summary>
    NotFound = 1,

    /// <summary>A dataset of that name exists, in some state.</summary>
    Exists = 2,

    /// <summary>The dataset is open, and the operation needs it closed.</summary>
    Open = 3,

    /// <summary>The operation failed; <c>DatasetEntry.Reason</c> says why after a failed open.</summary>
    Failed = 4,
}

/// <summary>
/// Why a dataset failed, as far as what to do next goes (ADR 0242): whether a
/// retry can help.
/// </summary>
public enum DatasetFailure : byte
{
    /// <summary>Anything else: the host tries again, and a retry may help.</summary>
    Transient = 0,

    /// <summary>Its log does not verify: no retry fixes it; restore it from a backup.</summary>
    Damaged = 1,

    /// <summary>The host's configuration or build cannot open it: change the setting, or upgrade.</summary>
    Configuration = 2,
}

/// <summary>One dataset the host knows: its name, state, storage, origin, and when open its id and head (ADR 0106).</summary>
public sealed class DatasetEntry
{
    /// <summary>An entry.</summary>
    public DatasetEntry(DatasetName name, DatasetState state, DatasetStorage storage, DatasetOrigin origin, string? reason, DatasetId? id, Position? head, DatasetRole role = DatasetRole.Writer)
    {
        Role = role;
        Name = name;
        State = state;
        Storage = storage;
        Origin = origin;
        Reason = reason;
        Id = id;
        Head = head;
    }

    /// <summary>The name a request uses.</summary>
    public DatasetName Name { get; }

    /// <summary>Open, closed or failed.</summary>
    public DatasetState State { get; }

    /// <summary>Where it is kept.</summary>
    public DatasetStorage Storage { get; }

    /// <summary>Configured, discovered under the root, or created by the admin API.</summary>
    public DatasetOrigin Origin { get; }

    /// <summary>Why it is failed, or null.</summary>
    [DesignDecision(typeof(ModelNamespacesForLayers3To5.FailureTextIsDisplayText), Scope = ExceptionScope.Boundary)]
    public string? Reason { get; }

    /// <summary>When failed, whether a retry can help (ADR 0242); null when not failed.</summary>
    public DatasetFailure? Failure { get; init; }

    /// <summary>The dataset's own identity, when open.</summary>
    public DatasetId? Id { get; }

    /// <summary>The head, when open.</summary>
    public Position? Head { get; }

    /// <summary>What this instance is to the dataset.</summary>
    public DatasetRole Role { get; }
}
