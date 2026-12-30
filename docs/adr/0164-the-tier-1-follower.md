# 0164 — The tier-1 follower: a dataset that tails its writer's log on the same store

## Status

**Accepted — filed unaccepted by milestone Management plane of #105,
2026-10-19** (ADR 0066). Acceptance is the maintainer's act on the pull
request. Decided by the maintainer on the plan of #105, 2026-10-19:
- a follower refreshes by probing the next slot, with no LIST polling (it needs none);
- it follows on demand, except the system dataset, which it follows on an
  interval.

**Refines** ADR [0136](0136-one-writer-by-an-epoch-and-a-log-slot-fence.md)
point 5's "a follower attaching the writer's catalog": the follower
attaches the catalog, then keeps tailing the log.

**Amended 2026-11-10** (ADR 0068), by #227, unaccepted until the maintainer
accepts it (ADR 0066): what the server's default memtable limit means for
point 5, and what a follower's open keeps
([ADR 0244](0244-memory-bounds-for-writing-checkpointing-and-reopening.md)).
See the end.

**Amended 2026-12-30** (ADR 0068), by #476, unaccepted until the maintainer
accepts it (ADR 0066): a follower reads with no write window. See the end.

## Context

ADR 0136 lets any number of read-only opens of a dataset sit beside its
writer, but a read-only open is a snapshot. It lists `log/` once and never
learns of a later commit.

The management plane (ADR 0163) needs every instance of a fleet to read:
- the system dataset, for its grants;
- every data dataset it does not write, since any instance serves reads and
  forwards writes (ADR 0168).

Replication (#97) builds handover on the same thing. So the follower is built
once, here, with no handover and no promotion.

An object store bills per request, and an idle fleet should cost nothing.
A follower that lists `log/` on a timer would pay a LIST per dataset per
interval, forever.

## Decision

1. **The contract is in `Varve.Store`.**
   - `ITailingStorage : IStorage` adds `ValueTask<bool> RefreshAsync(CancellationToken)`.
   - A refresh learns what the writer has appended since the last one, adopts
     it, and returns whether there was anything.
   - **Adopting is the writer's own check** (ADR 0136 point 2): each chunk's
     self-hash, slot, offset, predecessor hash, content hash, and an epoch no
     lower than the chunk before. A chunk that does not verify is an error,
     never skipped.
2. **`Dataset.OpenFollowerAsync(ITailingStorage, DatasetOptions)`** opens a
   dataset as a follower. It is an ordinary `Dataset`:
   - pinned reads, as-of reads, the commits resource and `Subscribe` work as
     on any open;
   - **`AdvanceAsync`** refreshes the storage, reads the commits closed since
     the head, verifies them as an open does (I6), and applies them to the
     commit index, the default projection and the graph versions. A torn or
     unclosed tail is ignored until a later advance finds it closed;
   - `Head` is the applied position;
   - **every write is refused** with `CommitOutcome.Unavailable` and the reason
     "follower", and a checkpoint is refused, as on any read-only open (ADR
     0139). A follower runs no maintenance.
3. **`Varve.Store.ObjectStorage` implements it** for `ObjectStorageAccess.ReadOnly`.
   A refresh **probes the next slot with a GET**: chunk *k*+1 of the newest
   segment it holds, or chunk 0 of the next segment once it holds a seal.
   - **A found chunk** is adopted, and the probe goes on to the slot after it.
   - **A 404 is nothing new, after one check.** On a 404 the refresh also
     probes for the probed segment's consolidated object.
     - **Why the check.** Consolidation deletes every chunk of a sealed
       segment but its fences, and it deletes them only after the
       consolidated object exists (ADR 0136 point 4, ADR 0135). So a seal the
       follower has not seen can disappear, together with the chunks before
       it. When it has, the consolidated object is there.
     - **What a found object does.** It is adopted whole, checked against
       every byte the follower already holds of the segment, and the probe
       moves to the next segment.
     - **What it costs.** An idle refresh is two GETs that both answer 404.
       This is the one deviation from "a 404 means nothing new", and the
       operator guide states the cost.
   - **Nothing is listed.** The maintainer's rule allowed a LIST to adopt
     across a seal. The consolidated-object probe makes it unnecessary.
   - **The writer's catalog** is attached when the follower opens or
     re-opens (point 5), and is not re-read on a refresh.
   - **Like every read-only open, a refresh never probes conditional writes,
     claims, or writes** (ADR 0136 point 5).
4. **A follower advances on demand.** The host advances a follower in three
   cases:
   - **A read arrives** and its last advance is older than
     `Varve:Fleet:FollowInterval` (default one second).
   - **A request names a minimum.** It carries `Varve-Min-Position` or
     `Varve-Min-Management-Position` above the applied position, and the
     follower advances once before answering.
   - **The system dataset,** the one exception, is advanced on the interval,
     because grants must move without data reads.

   An idle dataset makes no requests at all. The interval decides how soon a
   follower learns, never whether what it learns is right: there is no
   timeout in any decision (ADR 0136 point 9).
5. **Bounded memory.** A follower's projection grows in memory from the
   writer's extents.
   - When it has applied more than `DatasetOptions.MemtableLimit` quads since
     its open, the host re-opens it from the writer's newest catalog.
   - Reads already pinned keep the old dataset until they end.
6. **The reader contract of Extent maintenance (#110) is a stated hook.**
   - On each catalog re-read, the follower holds that catalog version. It
     reports this through one internal call, which does nothing until #110
     lands.
   - It is safe meanwhile because nothing deletes a shared extent yet (ADR
     0139, `DeletionWaitsForExtentMaintenance`).
   - Whichever of #110 and #105 lands second turns the call into #110's
     announcement under `readers/`.
7. **The file backend has no follower.** ADR 0075 never built a read-only
   open of a file dataset, and a fleet of one has no other reader.

## Alternatives considered

- **List `log/` on every refresh.** A LIST per dataset per interval, the cost
  the maintainer refused. The slot is deterministic, so a GET answers the same
  question.
- **One GET per refresh, trusting a 404.** It is wrong across a seal that
  consolidation removed before the follower saw it.
- **A LIST to adopt across a seal.** It is allowed by the maintainer's rule
  and not needed: a consolidated segment is found by its name.
- **Follow every dataset on a timer.** An idle fleet would pay requests for
  ever.
- **Store change notifications** (Event Grid, S3 events). Faster, but they
  depend on a provider. The probe is the same everywhere, and a notification
  may later shorten the interval without changing a decision.

## Consequences

- **What Replication (#97) reuses unchanged:** `ITailingStorage`,
  `OpenFollowerAsync`, `AdvanceAsync`, the probe and lag on readiness. It adds
  warmness, the takeover claim and promotion.
- **`Varve.Store`'s baseline** gains `ITailingStorage`,
  `Dataset.OpenFollowerAsync`, `Dataset.AdvanceAsync` and `Dataset.IsFollower`.
- **The operator guide** states the cost:
  - per data dataset: two GETs per advance of an idle follower, at most one
    advance per interval, and only while reads arrive;
  - for the system dataset: the same, on every interval.
- **The fleet test** asserts that an idle dataset made no request over its run.

## Checks

- **Checked against the accepted ADRs** (0001–0147). It touches:
  - **0018** (the backend still does not parse the log; the store's reader
    does);
  - **0072** (the follower verifies the chain as an open does);
  - **0134** (GETs only);
  - **0135** (consolidation);
  - **0136** (refined as above);
  - **0139** (the catalog attached, then re-read).

  No conflict.
- **Layer ownership.**
  - `Varve.Store` (4): the contract and the advance.
  - `Varve.Store.ObjectStorage` (5): the probe.
  - `Varve.Server` (6): when to advance.
- **Analyzer rule.** None.
- **Open questions owned.** None.

## Amendment, 2026-10-20 — the reader-contract hook, wired

By milestone Extent maintenance (#110), which landed after #105 part 1, as
point 6 asks. ADR 0160 rules what it does, so no ruling is added here.

- **The hook becomes the announcement.** A follower opens with
  `Dataset.OpenAsync`, which announces the catalog version it loads in the
  follower's reader record, `readers/<id>`, and confirms it before reading
  (ADR 0160, announce then confirm). The no-op `Hold` call in
  `ObjectDerivedStore` is removed; the test
  `a_follower_announces_the_catalog_version_it_opened` holds the follower's
  record to the version it opened, and a re-opened follower's to the newer
  one.
- **What a follower holds, it retains.** `AdvanceAsync` tails the log and
  re-reads no catalog, so a follower announces the version it opened from
  until it is opened again. The writer keeps every set that version names;
  `retention` on readiness and `varve storage` show the bytes (ADR 0162).
- **A writer and a follower of one dataset on one server** hold a reader
  record each. Unconfigured, each keeps its own id in its own cache
  (`CachePath/{name}` and `CachePath/_followers/{name}`). With
  `Varve:ObjectStorage:ReaderId` set, the writer's record is that id and the
  follower's is the id with `-follower`, so the two never overwrite each
  other's record while a placement changes.

## Amendment, 2026-10-27 — standbys follow on the interval; the epoch a refresh saw; point 5 built

Filed by Replication part 1 (#165), unaccepted until the maintainer accepts
it (ADR 0066).

- **A standby advances on the interval**, like the system dataset. That is
  [ADR 0180](0180-warm-standbys-and-the-writer-set.md)'s ruling
  `StandbysFollowOnTheInterval`. `FollowOnDemand` stands for every other
  follower.
- **The object-storage follower reports the highest epoch it adopted**,
  `ObjectStorage.AdoptedEpoch`, so the writer directory learns of a handover
  from a follower's advance (ADR 0179 point 12). The epoch is the backend's
  (ADR 0135), so `ITailingStorage` and its ruling, `TailingStorageContract`,
  are unchanged.
- **Point 5 is built.** A follower that has applied more than `MemtableLimit`
  quads since its open is re-opened from the writer's newest catalog, with
  pinned reads keeping the old dataset.

## Amendment, 2026-11-10 — a follower under the memtable's new default

Filed by #227 with ADR 0244, unaccepted until the maintainer accepts it
(ADR 0066).

Point 5 re-opens a follower from the writer's newest catalog once its
memtable has grown by `MemtableLimit` since it opened. Two things change
around it, and the rule itself does not:

- **The server's default limit follows the heap limit** (ADR 0244 point 5),
  so a follower in a small container is re-opened sooner: in 512 MB, after
  about 117,000 entries where it was 1,000,000.
- **A follower's open flushes nothing.** A writer's open now writes the
  memtable to a run whenever it fills (ADR 0244 point 2); a follower writes
  no run, so what its open replays is bounded by the distance to its
  writer's catalog, as before. It does keep the scan's commit bodies only
  up to 8 MiB of log, and none once it is open.

## Amendment, 2026-11-20 — a follower of a replica

Filed by Replication part 2 (#166) under [ADR 0184](0184-log-shipping.md), unaccepted (ADR 0066), and accepted by the maintainer on 2026-11-24.

- **A replica is followed as any dataset is.** Its log, its sets and its
  catalog are the source's objects, byte for byte, so a follower opens it
  with no change.
- **A follower of a replica is bounded by the replica's catalog,** which
  the shipper publishes last in a round. Until a round has shipped one, it
  replays the log.
- **A member that would write the dataset follows a replica as a standby,**
  tailing on the interval, so that it is warm when an operator promotes.
- **It opens at the two moments a shipper passes through:** the newest
  segment holding only its opening chunk, or its trailer and no seal
  chunk. That was #384, and the amendment below is its fix.

**The ledger.** No ruling changes.

## Amendment, 2026-11-20 — a follower opens at the last whole record and never appends

Filed for #384. It changes no ruling, and was read by the maintainer with
#393.

**What was wrong.** A follower's open ran the writer's open of the log.
Where the newest segment was not whole, that open repairs it: it appends an
abandoned trailer, or seals the segment. A follower's storage refuses both,
so the follower did not open:

```
InvalidOperationException: The dataset is open read-only; it claimed no writer epoch.
```

**When the newest segment is not whole.** The writer opens a segment in two
creates, and closes one in two:

| State | Between which two creates |
|---|---|
| the newest segment holds only its opening chunk | the opening chunk, and the chunk with the segment header |
| the newest segment has its trailer and no seal chunk | the chunk with the trailer, and the seal chunk |

A follower met either when its writer stopped there, for as long as no
writer opened the dataset again, and for an instant under a live writer. A
shipping target (ADR 0184) is in the first state at every segment roll,
because its shipper copies the source's chunks in order.

**The rule.**
- **A follower opens at the last whole record.** What follows it in the
  newest segment is left as it is: an opening chunk with nothing after it,
  a torn tail, a trailer with no seal.
- **A follower never appends, flushes or seals.** Its open reads the log
  and writes nothing to it. That was already this ADR's rule for every
  write after the open; it now holds for the open too.
- **The repair is the writer's alone.** A writer that opens the dataset
  makes it, as before. A follower that takes the writing over (ADR 0179
  point 8) opens the log again as a writer, after its claim, and makes it
  then.
- **A follower reads on across the repair.** An abandoned trailer and a
  seal are what an advance already reads past.

**The ledger.** No ruling changes. `FollowerIsAnOrdinaryDataset` says every
write is refused, and the open now keeps it.

**Tests.** `FollowerTornTailTests`, one per state: the writer is stopped
between the two creates; a follower opens at the last commit that was
acknowledged, reads every position, and creates, replaces and deletes
nothing under `log/`; a writer that opens afterwards repairs the segment
and commits, and the follower's advance reaches its head. Both fail before
the change with the exception above.

## Amendment, 2026-12-30 — a follower has no write window

Filed for #476, unaccepted until the maintainer accepts it (ADR 0066).

**What was wrong.** Point 2 has a follower verify commits "as an open does",
and a writer's open makes an allowance: a break followed by later commits
only within 4 MiB reads as a batch torn by power loss, and the log opens at
the position before it (ADR 0124 point 8). A follower made the same
allowance. A replica that copied a 201-commit log with one changed byte
opened at position 119 and reported nothing, with 81 commits that verify
after the break. A segment is append-only, so the changed byte stays.

**The rule.** A follower reads with a window of 0, which is I6 as it stood
before the window:

| After the bytes that do not verify | A writer's open | A follower: open, advance, takeover |
|---|---|---|
| nothing, or an unfinished commit | opens before them | opens before them |
| a later commit within 4 MiB | opens before them | **refuses** |
| a later commit 4 MiB or more on | refuses | refuses |
| an abandoned trailer, its writer's recovery | reads up to the head it names, and on | the same |

**Why a follower differs.**
- **The window is for recovery.** A writer that lost power must open its own
  log, or it writes no more. A follower recovers nothing: its bytes are a
  copy, and what it refuses can be copied again.
- **On an object store the state cannot occur.** A flush is one object,
  created whole in the next slot (ADR 0135), so no batch is kept in part
  with a later member.
- **On another storage it can, and refusing is right.** A copy of a log whose
  writer lost power, taken before that writer recovered, refuses until the
  abandoned trailer has been copied too; then it opens. A replica that lost
  power itself and kept a later write without an earlier one refuses, and its
  log is copied again.

**What it does not do.**
- Damage in the newest commit still reads as torn, because nothing can tell
  the two apart. The advance refuses once a later commit arrives behind it.
- A writer's open is unchanged, a replica opened as a writer included. Its
  silence about the commits it passes over is #477.

**Alternatives considered.**
- *Verify in the storage, before the bytes are appended.* The object-storage
  follower does, by its chunks' hashes. A storage does not parse the log (ADR
  0018), so for any other the store's reader is the one place that can.
- *Drop the window for writers too.* It would refuse logs that a power loss
  alone produced, which ADR 0124 decided against.
- *An option.* No host has a reason to choose the silent reading for a copy.

**The ledger.** One ruling is added, `AFollowerHasNoWriteWindow`.
`FollowerIsAnOrdinaryDataset` and ADR 0072's `TornBatchWithinTheWriteWindow`
are unchanged; the second is now a writer's rule.

**Tests.** `FollowerDamagedLogTests`: the reproduction over a file replica; a
change at every byte of a small log; a copy cut at every byte of its newest
commit, which opens and then reads on; damage that a later commit arrives
behind, refused by the advance and by a takeover before it claims; and a torn
batch its writer recovered from, which is followed.
