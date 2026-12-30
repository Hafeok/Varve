---
set: a-follower-that-owns-its-derived-data-checkpoints-it
namespace: varve
adr: 0256
decisions:
  - key: DerivedDataIsWrittenByItsOwner
    statement: "Who may write derived/ is decided by who owns it, not by whether the dataset may append to the log: on a storage that does not implement IExtentReaders it is the dataset's own, and a follower writes it; on one that does, only the holder of the writer's epoch, or a shipping target's shipper, writes sets and the catalog"
  - key: AnOwningFollowerMaintainsItsDerivedData
    statement: "A follower that owns its derived/ checkpoints, drops checkpoints, flushes, merges, pages its commit index and rewrites damaged sets as a writer does, under the same DatasetOptions, started by an advance or by Dataset.MaintainAsync; it never runs IStorageMaintenance, which is the log's"
  - key: AFollowerNeverWritesItsLog
    statement: "A follower's open, advance, checkpoint and maintenance create no segment, append nothing, seal nothing and write no manifest, so a copied log stays a byte prefix of its source; the open's flush of the newest open segment is kept, and a checkpoint covers only closed, verified commits"
  - key: AnOwningFollowerStaysWithinTheMemtableBound
    statement: "A follower that owns its derived/ and runs background maintenance flushes during its open's replay, and an advance that finds the memtable at WaitBoundFactor times MemtableLimit waits for maintenance's next step before it reads more, under the conditions a commit does"
---

The rulings of [ADR 0256](../adr/0256-a-follower-that-owns-its-derived-data-checkpoints-it.md),
filed unaccepted by the session for #479 (ADR 0066). Every citation is
`CS0618` until the maintainer accepts them.

On acceptance, `FollowerIsAnOrdinaryDataset` and
`FollowerReopensFromTheCatalog` move here from ADR 0164's set, and
`TheOpenStaysWithinTheWritersBound` from ADR 0244's, restated as the ADR's last
section but one gives them (ADR 0068 point 4). Until then they stay where they
are.
