# 0257 — Pull-tail log sync: a replica asks for the commits after a position, over any transport, and verifies each before it appends it

## Status

**Accepted — filed unaccepted by the session for #480, 2026-12-30** (ADR
0066): a proposal until the maintainer accepts it. Acceptance is the maintainer's act on the pull request. No code cites
its rulings, and none is written before acceptance.

**Supersedes nothing.** It meets the revisit condition of
[ADR 0083](0083-replica-bootstrap-is-a-file-copy.md) ("a replica protocol"),
whose `ShipAsync` stands as the one-shot copy.

**Filed beside** two proposals it meets, both unaccepted:
[#479](https://github.com/Hafeok/Varve/issues/479) (ADR 0256, a follower's
own checkpoints) and [#478](https://github.com/Hafeok/Varve/issues/478)
(ADR 0258, signed commits). It needs neither to be accepted.

Records decision set [`pull-tail-log-sync`](../decisions/pull-tail-log-sync.md).

## Context

Four mechanisms move commits between copies today. None gives an embedded
dataset "everything after position N" as a log it can verify.

| | Resumes | Keeps the header chain | Needs no server and no object store |
|---|---|---|---|
| `Dataset.ShipAsync` (0083) | no, fills empty storage once | yes | **yes** |
| Log shipping (0184) | yes, by the target's tail | yes | no, object stores on both sides |
| The commits resource and `FollowAsync` (0129) | yes, by position | **no**, a delta record has no `prev` and no `content` | no, HTTP |
| Raw segment bytes through a custom `ITailingStorage` | by byte offset | yes | yes |

The last row is what an application can build today, and it nearly works.
Two things are wrong with it.

- **Nothing verifies the bytes before they are appended.** A segment has no
  truncate (ADR 0018), so a bad byte stays. In a log under 4 MiB a flipped
  byte opens silently at a shorter head (#476).
- **A byte offset is not a stable cursor.** Recovery of a torn tail appends a
  trailer and starts a new segment (storage format §5), so the copy's
  segments stop ending where the source's do.

What format 1 already gives is a better unit. A record header names its
position, its index in the commit and the previous commit's header hash. It
names no segment (storage format §4.2). **A commit's records are the same
bytes whichever segment holds them.**

A throwaway probe on `main` at 4cef99c, over a log of 60 commits, checked
what this decision rests on:

| Question | Result |
|---|---|
| The source's records, appended to a log with another segment size | Opens. The header hash is equal at every position, the state is equal, and `FindDivergenceAsync` finds nothing. 14 segments became 5 |
| The records read back from that replica | Byte for byte the source's, so a replica can serve another replica |
| A byte copy cut 20 bytes short, opened as a writer, then given the missing commit's records | Equal to the source again. Its segments no longer match the source's, so a byte offset would have resumed in the wrong place |
| One byte changed in the newest commit's records, appended unchecked, 94 offsets tried | All 94 opened at a shorter head, with no error |
| Two copies that part after 41, compared by header hash at chosen positions | Found in 5 questions, and `FindDivergenceAsync`, which reads both logs, agrees |

## Decision

```mermaid
sequenceDiagram
    participant R as Replica
    participant T as Any transport
    participant S as Source (writer, follower or replica)
    R->>T: tail request (dataset, N, hash at N)
    T->>S: the same bytes
    S-->>R: opening frame (manifest, N, hash at N)
    loop each commit after N
        S-->>R: its records, as the log holds them
        Note over R: verify the whole commit against (N, hash)
        Note over R: append, flush, apply. N moves on
    end
    S-->>R: closing frame (why it ended, the source's head)
```

**1. The unit is the commit, as its log records.** A tail is the records of
the closed commits after a position, byte for byte as the source's log holds
them.
- Every copy has the same header hash at every position, so I6 and
  `FindDivergenceAsync` hold between any two of them.
- Timestamps, agents, causes and attachments travel inside the record.
- **Segments are each copy's own.** Segment headers, trailers, seals and
  abandoned bytes are not sent. A replica's `log/` is therefore the same
  history as its source's and not the same files. #292 draws the same line:
  its tree has commit records as leaves, and no segment boundary.

**2. The cursor is a position and its header hash.** A replica asks for what
follows `(N, hash at N)`, which it reads from its own log. It keeps no other
state, and may ask a different source each time.

**3. The contract is bytes, and Varve ships no transport for it.** Two
operations on `Dataset`, in `Varve.Store`:

| Operation | Where | Does |
|---|---|---|
| `WriteTailAsync(TailRequest, Stream)` | on any open dataset | writes one tail |
| `ApplyTailAsync(Stream)` | on a replica | verifies and appends one tail, and returns a `TailResult` |

- A `TailRequest` has a fixed-width encoding, so a transport carries it
  without defining one. It holds the dataset id, the cursor and a limit in
  bytes. A tail ends at the first commit boundary at or past the limit.
- A host connects the two with whatever it has: a socket, Bluetooth, HTTP, a
  message queue, or a file on a USB stick. `Varve.Store` opens no connection.
- `Stream` is in the BCL on every host, the browser included.
- To wait for new commits, a source's host waits on `Dataset.Subscribe`
  before it answers. The tail itself never waits.

**4. The tail is a format, version 1, read forever** (ADR 0216).

| Frame | Holds |
|---|---|
| Opening | magic `VRVS`, version, the 96 bytes of `log/MANIFEST`, the cursor, a self-hash |
| Record, repeated | one log record, header and body, unchanged |
| Closing | why the tail ended, the last position sent, the source's head and its header hash, a self-hash |

- Each frame starts with a one-byte tag. A tag or version the replica does not
  know ends the tail, with nothing after it applied.
- **A tail with no closing frame was cut off.** The commits verified before
  the cut are kept, and the next request continues after them.
- The closing frame says one of:

| Reason | Means | What the replica does |
|---|---|---|
| `CaughtUp` | the source's head was reached | nothing |
| `Limit` | there is more | asks again |
| `SourceBehind` | the source's head is below N | compares the source's head and hash with its own log: equal means the source is only behind |
| `OtherHistory` | the source has another hash at N | stops; decision 7 |
| `SourceDamaged` | a commit of the source did not verify when read | keeps what came before, asks another source |

- The source checks each record against its hashes as it reads it, and sends
  no commit past the head it has acknowledged.

**5. A commit is verified whole before any byte of it reaches `log/`.** The
replica checks what an open checks (I6, storage format §5), against its own
head `(H, h)`:
1. each record header's self-hash, position `H + 1`, `prev` equal to `h`,
   and the index and kind in sequence;
2. each record body against its hash;
3. the commit header: position, kind, `prev`, and `content` over the whole
   body;
4. the body and the header decode under a version this build reads, and the
   commit is not an `Erasure` (ADR 0074).

- **The first commit that fails ends the tail.** Nothing of it or after it is
  appended. The replica stays open at the last good commit, and the result
  names the position and the check.
- **This proves an unbroken history, not an author** (ADR 0014). A peer can
  invent a valid continuation. A check on who wrote a commit runs here, as
  step 5, when signed commits exist (#478).
- As an open does, it trusts that a delta is effective (I2) and does not
  recompute it.

**6. A replica is a dataset that owns its storage and commits nothing of its
own.**
- `Dataset.CreateReplicaAsync(IStorage, Stream, options)` creates one in
  empty storage from a tail that starts at position 0, with the source's
  manifest. `Dataset.OpenReplicaAsync(IStorage, options)` opens it again.
- Its head moves only by `ApplyTailAsync`. A commit request is refused with
  `CommitOutcome.Unavailable`, as on a follower. Reads, as-of reads,
  subscriptions and `WriteTailAsync` work as on any open dataset.
- **It writes its own segments,** with its own segment size, under the
  writer's flush rule: never more than the 4 MiB write window of two or more
  commits in one flush (ADR 0124). The head moves after the flush.
- **After a crash it recovers as a writer does,** and then pulls again what
  recovery discarded. If the source is unreachable it serves the shorter
  head. #477 is about saying so on open, and applies here.
- **It keeps its own checkpoints,** because its `derived/` is its own. The
  rule on who may write `derived/` is ADR 0256's (#479).
- **Its storage is one process's own:** memory, file or browser. An object
  store is refused. A copy there is followed (ADR 0164) or shipped (ADR 0184),
  under an epoch this ADR does not have.
- **A large copy may start from files.** Storage filled by `ShipAsync`, or a
  restored backup, opens as a replica and pulls from there.

**7. A fork is found and reported, never resolved.** On `OtherHistory` the
replica changes nothing.
- `Dataset.FindCommonPositionAsync(hashAt)` finds the last common position by
  binary search, asking the peer for one header hash at a time. A header hash
  covers everything before it, so the search is sound. It takes about log₂ N
  questions, where `LogChain.FindDivergenceAsync` reads both logs whole.
- Which side is right, and what becomes of the other's commits, is the
  application's to decide. Keeping both is not part of this ADR.

**8. A commit too large to hold is staged in `derived/`.** Up to 64 MiB, the
bound an open already uses for one commit, the records are held in memory.
Past that they are written under `derived/pull/` and copied to `log/`, with
their hashes checked again, once the commit has verified.
- A tail cut inside a staged commit resumes at a record: the request carries
  the index of the next one, and 0 means the commit's first.
- A staged commit that fails is deleted, and is asked for again from its
  first record.

**9. A tail is the raw log, and may be given only to a peer that may read all
of it.** Graph grants (ADR 0107) and row rules (ADR 0230) cannot be applied
to it, because removing a quad breaks the chain.
- `Varve.Store` has no callers to authorise. The host decides, before it
  calls `WriteTailAsync`.
- **The server gains no route here.** One needs an ADR of its own, with the
  grant #292 already asks for: the whole raw log, and nothing for a caller
  under row rules.
- A replica is governed where it is served, as a shipped copy is (ADR 0184
  decision 14).
- **Erasure mode across pulled copies is #203's,** as it is for shipped ones
  (ADR 0184 decision 15). Until it rules, a source in erasure mode refuses to
  write a tail.

## Alternatives considered

- **Segment bytes by offset, through `ITailingStorage`.** It needs the least
  code, and the copy is byte-identical until its first recovery. It was the
  starting idea, and is rejected for three reasons:
  - the cursor breaks when a replica recovers a torn tail;
  - a replica could pull only from a source with the same segments;
  - verification would sit in the backend, which does not parse the log (ADR
    0018).
- **Add `prev` and `content` to the delta records.** `content` is a hash over
  term ids and allocations, and a delta record holds terms. A consumer could
  not recompute it, so the chain would be carried and not checkable. Sending
  both would make a second log format.
- **An `ICommitSource` interface for peers to implement.** Its implementers
  would each be a transport adapter that turns bytes into calls and back. Two
  methods over a `Stream` need no adapter, and also work one way, by file.
- **Append records as they arrive and abandon the commit if it fails.** No
  staging, but unverified bytes would enter a log that has no truncate.
- **Extend `ShipAsync` to continue.** It is a push into storage the caller can
  open directly. Between two machines there is no such storage.
- **A Merkle tree to compare copies.** #292 has it, for a release after 1.0.
  Here a replica always holds the whole prefix, so ADR 0014's condition for a
  tree, partial or out-of-order replication, is not met.

## Consequences

- **The change is additive.** `log/` stays format 1, and no existing API
  changes. The new public surface is five members of `Dataset`, `TailRequest`
  and `TailResult`.
- **A flipped byte on the link costs one repeated request.** Damage at rest
  on the source is named by the source. Damage at rest on the replica is what
  #476 and #477 cover.
- **Any copy can serve any other.** A replica that has met three peers holds
  one log, whichever of them sent each commit.
- **A pulled copy is not a shipping target.** ADR 0184 compares objects, and
  ADR 0185 promotes a copy with a lineage record. A pulled copy has neither.
- **A tail's size is the log's.** Each commit costs its fixed record and
  header bytes, so many small commits cost more than one batch of the same
  quads. A transport may compress the stream.
- **What must change with the code,** none of it here: `storage-format.md` (a
  section for the tail, and `derived/pull/`), `log-and-projection-model.md`
  (the replica as a third way to open), the format inventory and its fixture
  (ADR 0216), the public API baseline, and the backup and restore guide.

**In slices,** each ending in passing tests:
1. the format, both operations, the replica over memory and files, commits up
   to 64 MiB. A larger commit is refused by name, with nothing appended;
2. `FindCommonPositionAsync` and the browser backend;
3. staging, and resuming inside a commit.

**Open point, the maintainer's to close: may a replica be opened for
writing?** As drafted, yes. `Dataset.OpenAsync` on a replica's storage makes
it an ordinary dataset, as ADR 0083 has it for a shipped copy, and nothing
marks the storage as a replica. If the source also goes on, the next pull says
`OtherHistory`, before anything is appended. The alternative is a durable
marker that `OpenAsync` refuses, as ADR 0185's lineage record does on an
object store. It would prevent an accidental fork, and it needs a new record
beside `log/` and an explicit act to clear it. The recommendation is no marker
for now: opening for writing is already a separate call, and a marker can be
added later without changing the tail.

## Checks

- **Checked against the accepted ADRs** (0001–0255). Touches:
  - **0014**: the chain is what is transferred and checked; still no
    authentication.
  - **0018, 0040**: storage does not parse the log, and nothing truncates.
  - **0072**: the replica's segments and recovery are format 1's.
  - **0074**: an `Erasure` commit is refused, as an open refuses it.
  - **0075**: a file replica holds the directory's lease.
  - **0083**: its revisit condition is met; its ruling stands.
  - **0107, 0230, 0238**: a tail cannot be filtered, so it is never offered
    to a filtered reader.
  - **0124**: the write window binds the replica's flushes.
  - **0129**: unchanged. `FollowAsync` is for consumers of changes, a tail is
    for copies of the log.
  - **0164**: unchanged. A follower tails storage its writer owns; a replica
    owns its storage. Its point 7, no follower on the file backend, stands.
  - **0184, 0185**: unchanged. 0184 rejected shipping through the change feed
    because the target would get positions and hashes of its own; records
    sent unchanged do not.
  - **0216**: gains a format, by its own rules, with the code.
  - **0240**: a replica holds at most 64 MiB of a commit in transfer.

  No conflict.
- **Hard constraints.** Managed code, no new dependency, no reflection.
  Everything used is BCL: `Stream` and SHA-256, which the log already needs in
  the browser.
- **Layer ownership.** `Varve.Store`, layer 4. A transport is a host's, layer
  6, or an application's.
- **Analyzer rule.** None.
- **Tests, with the code:**
  - for arbitrary histories, record sizes and segment sizes on each side, a
    replica that pulls in tails of arbitrary limits, from an arbitrary choice
    of peers each time, has the source's header hash and state at every
    position;
  - the chunk-boundary oracle over the tail: whole against split at every
    offset;
  - a tail cut at every offset keeps exactly the whole commits before the
    cut, and the next pull completes it;
  - every byte of a tail changed in turn: no commit that differs from the
    source's is appended;
  - a crash at every write of an apply, then a reopen and a pull, ends equal
    to the source;
  - two copies that part at k are found at k, and nothing is appended to
    either;
  - a fixture tail written by the release that introduces the format.
- **Open questions owned.** The open point above.
