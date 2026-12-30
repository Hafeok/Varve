# 0256 — A follower that owns its derived data checkpoints it

## Status

**Accepted — filed unaccepted by the session for #479, 2026-12-30** (ADR
0066). Until the maintainer accepts it, it is a proposal, and the rulings it
would change stand. Acceptance is his act on the pull request.

**Supersedes in part**, on acceptance, each ruling moving to this ADR's set
under its key, restated as the end of this ADR gives it (ADR 0068 point 4):
- [ADR 0164](0164-the-tier-1-follower.md) point 2, `FollowerIsAnOrdinaryDataset`:
  a checkpoint is refused only where `derived/` is shared, and "a follower
  runs no maintenance" holds only there;
- [ADR 0164](0164-the-tier-1-follower.md) point 5, `FollowerReopensFromTheCatalog`:
  it is the rule of shared storage;
- [ADR 0244](0244-memory-bounds-for-writing-checkpointing-and-reopening.md)
  point 2, `TheOpenStaysWithinTheWritersBound`: a follower that owns its
  `derived/` flushes during its open.

**Amends** [ADR 0213](0213-cached-derived-data-is-verified-before-use.md),
on acceptance: "a follower writes nothing" to repair a damaged set becomes "a
follower on shared storage".

No format changes, and no public member is added.

Records decision set
[`a-follower-that-owns-its-derived-data-checkpoints-it`](../decisions/a-follower-that-owns-its-derived-data-checkpoints-it.md).

**Revisit condition:** a storage whose `derived/` is shared by several
processes and which cannot implement `IExtentReaders`. Point 1's test would
then need a member of its own.

## Context

A dataset has two halves, and a follower's right to write each is a separate
question:

| Where the follower runs | `log/` is written by | `derived/` holds | Whose `derived/` |
|---|---|---|---|
| on the writer's object store (ADR 0164) | the epoch's writer | the writer's sets and catalog | shared |
| on a log shipping target (ADR 0184) | the shipper | the sets shipped to it | shared |
| **on its own copy of the log** | whatever copies the bytes | **only what the follower puts there** | **its own** |

ADR 0164 was written for the first row. It refuses a follower's checkpoint
because its writer's are attached at open. In the third row there is no such
writer, and three things follow:

1. **Every open replays the whole log.** Nothing ever writes a catalog.
2. **Memory is not bounded.** A follower never flushes its memtable. Its bound
   is to be opened again from the writer's newest catalog (0164 point 5), and
   here there is none: the reopened follower replays into the same memory.
3. **The way round it writes to the log.** Opening the copy as a writer allows
   a checkpoint. But if the copy was cut inside a record, that open appends an
   abandoned trailer and seals the segment. The copy is then no longer a byte
   prefix of its source.

**Measured** with a throwaway prototype on `main` at 4cef99c: a log of 1,000
commits copied by its bytes and cut 20 bytes short, so the follower opens at
999. Time per open, the best of five rounds of 20, Release, .NET 10.0.16, a
4-core cloud container:

| Quads a commit | Storage | No checkpoint | With one at the head |
|---:|---|---:|---:|
| 1 | memory | 12.0 ms | 2.7 ms |
| 1 | files | 11.4 ms | 3.8 ms |
| 10 | memory | 32.6 ms | 2.8 ms |
| 10 | files | 37.2 ms | 3.7 ms |

- The follower's checkpoint left the log's length as it was, through a log
  whose create, append, seal and manifest write all throw. The same copy
  opened as a writer grew by 104 bytes and was sealed.
- What remains with a checkpoint is the scan that verifies the header chain
  (I6). It grows with the number of commits, and a checkpoint does not
  shorten it on a log that is not an `ISegmentCursor`.
- This is a small measurement, made to choose a design. The implementation's
  pull request owes a benchmark with a stated dataset.

## Decision

**1. Who may write `derived/` is decided by who owns it, not by whether the
dataset may append to the log.**

```mermaid
flowchart TD
    D["a dataset wants to write derived/"] --> R{"storage implements IExtentReaders?"}
    R -- "no: derived/ is this dataset's own" --> Y["may write it, follower or writer"]
    R -- "yes: derived/ is shared" --> E{"holds the writer's epoch?"}
    E -- yes --> Y
    E -- "no: a follower" --> N["refused, as today (ADRs 0139, 0164)"]
```

- **The test is one the store already makes.** `IExtentReaders` is the
  contract of a storage more than one instance reads extents from (ADR 0160).
  On a storage without it, today's follower open already deletes every set its
  catalog does not name, as the only process there may. In the prototype's
  run, a follower's open with no catalog removed all ten blobs of a set and
  its companions.
- `ITailingStorage`'s documentation states the obligation this rests on: a
  tailing storage whose `Derived` another process also uses implements
  `IExtentReaders`.
- **Shared storage is unchanged.** On an object store, and on a shipping
  target, only the epoch's writer or the shipper writes sets and the catalog.

**2. A follower that owns its `derived/` maintains it as a writer does.**
- `CheckpointAsync` and `DropCheckpointAsync` work at any closed position up to
  the follower's head.
- `DatasetOptions.Checkpoints`, `ExtentMerges`, `MemtableLimit`, `CommitCache`
  and `Maintenance` mean what they mean on a writer. With
  `MaintenanceMode.Background` an advance starts maintenance when it is due, as
  a commit does. With `Off` the host calls `MaintainAsync`, which is what a
  browser or a phone that schedules its own work wants.
- Maintenance covers flushes, run merges, commit index paging, checkpoints,
  extent merges, and the rewrite of a damaged set (ADR 0213). It does **not**
  cover `IStorageMaintenance`, which consolidates the log and stays the
  writer's.
- `CheckpointPolicy.Never` stays the default. A host that wants fast opens asks
  for a policy.

**3. A follower still never writes its log.**
- Open, advance, checkpoint and maintenance create no segment, append nothing,
  seal nothing and write no manifest. A torn tail stays as it is, and the next
  bytes copied continue it.
- **One flush is kept.** An open flushes the newest open segment before it
  derives anything from it (specification §4, version 1.9; ADR 0214). It
  changes no byte. A follower on synchronised storage does this today.
- A checkpoint covers only commits the follower has closed and verified. An
  unclosed record above the head is never in it.

**4. Its memory is bounded as a writer's is.**
- An advance that finds the memtable at `WaitBoundFactor` × `MemtableLimit`
  waits for maintenance's next step before it reads more, under the conditions
  a commit does (ADR 0244 point 1).
- An open under background maintenance flushes as it replays (ADR 0244
  point 2).
- One advance applies everything its refresh brought, so a storage that copies
  a long log hands it over in several refreshes. That is the storage's to
  bound.
- `ReopenDue` keeps its meaning. A flush empties the memtable, so it does not
  come due on such a follower while its flushes succeed.

**What is on disk is only ever a cache of this log.** Each set and the catalog
name the header hash of the commit they end at. If the copied log is lost,
shortened or replaced below a checkpoint, the hash or the head does not match,
and the checkpoint is a miss (ADR 0072). A checkpoint is computed from the
follower's own verified log and never taken from a peer, so it adds nothing to
trust.

**A follower that becomes the writer keeps its projection.** `TakeWriteAsync`
already continues from the follower's state, and now also from its sets.

### One instance

A phone holds a copy of another device's log, 201 commits, and its options say
`EveryCommits = 100`:

| Step | `log/` | `derived/` | An open replays |
|---|---|---|---:|
| copied up to 120, cut inside commit 121 | 120 closed, a torn tail | empty | 120 commits |
| opened, then maintained | unchanged | a set `(0, 120]`, a catalog at 120 | 0 |
| the rest is copied, advance to 201 | 201 closed | unchanged | 81 |
| maintenance: 81 since the newest, not due | unchanged | unchanged | 81 |

## Alternatives considered

- **Ship the writer's checkpoints with the log.** `ShipAsync` (ADR 0083) and
  log shipping (ADR 0184) do. A follower would then have to trust, or verify by
  replaying, sets made elsewhere, and a peer that ships only log bytes has none
  to give. It remains right on an object store.
- **Let the host open the copy as a writer to checkpoint it.** Today's way
  round. It repairs the tail, so the copy stops being the source's bytes, and
  nothing stops a commit from forking it.
- **An open for write that skips the repair.** A third kind of open, whose
  writer can checkpoint and cannot commit. That is a follower under another
  name.
- **Allow `CheckpointAsync` only, with no maintenance.** The smallest change,
  and it fixes the open. It leaves the memtable and the commit index unbounded
  between opens, and gives a chain of sets that nothing merges.
- **An explicit ownership member, on the storage or in `DatasetOptions`.**
  Clearer to read. But it can disagree with `IExtentReaders`, and the open
  already acts on that. Two answers to one question is the worse risk; the
  revisit condition names when it would be needed.
- **Let a follower on shared storage flush runs to its local cache.** Those
  are its own too (ADR 0139). But it would go on holding the catalog version it
  opened at, and so hold back the writer's deletions (ADR 0160). Opening again
  bounds its memory and releases them.

## Consequences

- **An open of a replica costs its header scan and the log above its newest
  checkpoint.** The scan stays proportional to the number of commits.
- **A replica with a policy uses more disk.** Its sets are the size of the
  log's changes, and maintenance keeps the present state in runs beside them
  (ADR 0244 point 4). A device short of space leaves the policy at `Never` or
  drops checkpoints, and loses only time.
- **Checkpoints differ between replicas** of one log, in their windows and
  names. I7 makes their answers equal, so nothing compares their bytes.
- **Varve ships no storage of the third row today.** The file backend has no
  follower (ADR 0164 point 7), and this ADR adds none. It serves a host's own
  `ITailingStorage`. A replica that pulls commits from a peer is
  another ADR's, proposed beside this one; if it owns its storage, point 1
  covers it however it is opened.
- **A checkpoint does not detect damage in the log below it.** What an open
  does with a flipped byte is a separate defect with its own fix.

## What else must change, with the implementation

This pull request is documents only. The one that implements it changes:

| What | Change |
|---|---|
| `Dataset.cs`, `Follower.cs`, `Maintenance.cs`, `DatasetExtents.cs` | the refusal, the open's flush, the advance's wait and maintenance start, `IStorageMaintenance` left out for a follower, `RepairDue` |
| `IStorage.cs`, `Follower.cs`, `Dataset.cs` documentation | `ITailingStorage`'s obligation; when a checkpoint is refused |
| [`log-and-projection-model.md`](../spec/log-and-projection-model.md) T2 | who may create a checkpoint: whoever owns the derived store |
| `AGENTS.md`, the store's README | a follower that owns its `derived/` |

**Tests it owes**, through the public contracts:
- **The log is never written.** Over generated histories, copied in pieces cut
  at any byte, with opens, advances, checkpoints, drops and maintenance in any
  order: the dataset's view of the log throws on every write but a flush, and
  the copy stays a byte prefix of the source.
- **Equivalence.** At every closed position the follower's as-of read equals
  the source's, with any policy, before and after it is opened again (I7, I8).
- **A checkpoint above the log is a miss.** The copy shortened below its newest
  checkpoint, or replaced by another log, opens at what the log holds.
- **Bounds.** The memtable stays under the bound of point 4 across advances
  and an open.
- **Shared storage still refuses**, on an object store and on a shipping
  target.
- A crash between a set and its catalog, on the file backend's fault harness.

The prototype ran the first two in one fixed schedule: 300 commits, pieces of 1
to 3,000 bytes, a checkpoint every 10 commits, maintenance off and in the
background. The answers and the log's bytes matched the source. In the
background run the memtable reached 571 entries under a limit of 200, because
the prototype had no wait: that is why point 4 has one.

## The rulings it changes, restated

Until acceptance they stay in their sets as they are: a filed, unaccepted
decision does not take an accepted ruling's place (as with 0138 over 0015). On
acceptance they move here with these statements:

- **`FollowerIsAnOrdinaryDataset`** — Dataset.OpenFollowerAsync opens a dataset
  whose AdvanceAsync applies the commits closed since its head, verified as an
  open verifies them; reads work as on any open, every write is refused, and a
  checkpoint is refused where derived/ is shared.
- **`FollowerReopensFromTheCatalog`** — On storage whose derived/ is shared, a
  follower that has applied more than MemtableLimit quads since its open is
  re-opened from the writer's newest catalog, reads pinned to the old one
  ending on it.
- **`TheOpenStaysWithinTheWritersBound`** — its accepted text, with "is not a
  follower" read as "is not a follower on shared storage".

## Checks

- **Checked against the accepted ADRs** (0001–0255). It contradicts 0164, 0244
  and 0213 where the Status section says, and touches:
  - **0015, 0078, 0138:** what a checkpoint is, its policy, and that dropping
    one loses nothing. Unchanged.
  - **0072, 0139:** derived data that does not match the log is a miss, and a
    set is published before the catalog that names it. Relied on.
  - **0075, 0164 point 7:** no read-only open of a file dataset. Unchanged.
  - **0083:** a replica made by `ShipAsync` arrives with a checkpoint. If it is
    then followed on its own storage, the follower continues that chain.
  - **0084:** maintenance is off in a browser unless the host asks. Unchanged.
  - **0134, 0136, 0160, 0184, 0185:** on an object store a follower writes its
    reader record and nothing else, and a shipping target is written by its
    shipper alone. Unchanged.
  - **0179:** a follower that takes the writing over. Unchanged.
  - **0214:** the flush of what an open adopts. Kept (point 3).
  - **0216:** no format is added or changed.
- **Specification** 1.9: T2 lets a checkpoint be created at any closed position
  by any policy, and does not say by whom. I6, I7 and I8 hold as written.
- **Hosts.** Nothing here needs reflection, a native asset or a thread: with
  maintenance off it runs in a browser as a writer's does.
- **Layer ownership.** `Varve.Store`, layer 4.
- **Analyzer rule.** None. The rule is one of behaviour, and the log that
  throws on every write is its test.
- **Open questions owned.** None.
