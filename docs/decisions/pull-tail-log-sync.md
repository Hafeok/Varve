---
set: pull-tail-log-sync
namespace: varve
adr: 0257
decisions:
  - key: ATailIsCommitRecordsUnchanged
    statement: "A tail is the log records of the closed commits after a position, byte for byte as the source's log holds them, so every copy has the same header hash at every position; segment headers, trailers and seals are not sent, and each copy's segments are its own"
  - key: TheCursorIsAPositionAndItsHeaderHash
    statement: "A replica asks for what follows a position and that position's header hash, read from its own log; it keeps no other state and may ask a different source each time"
  - key: TheContractIsBytesNotATransport
    statement: "Varve.Store writes a tail to a Stream and applies one from a Stream, a request has a fixed-width encoding, and Varve.Store opens no connection: the transport is the host's, a file included"
  - key: ATailSaysHowItEnded
    statement: "The tail is a versioned format read forever, with an opening frame, tagged record frames and a closing frame that says caught-up, limit, source-behind, other-history or source-damaged with the source's head; a tail with no closing frame was cut off, and the commits verified before the cut are kept"
  - key: VerifiedWholeBeforeAppended
    statement: "A replica verifies a commit whole against its own head, by the checks an open makes, before any byte of it reaches log/; the first commit that fails ends the tail with nothing of it or after it appended, and the replica stays open at the last good commit"
  - key: AReplicaOwnsItsStorageAndCommitsNothing
    statement: "A replica is a dataset over memory, file or browser storage it alone owns, whose head moves only by applying a tail and whose commit requests are refused; it writes its own segments under the writer's flush rule, recovers as a writer does and pulls again what recovery discarded; an object store is refused"
  - key: AForkIsReportedNeverResolved
    statement: "When the source has another header hash at the replica's position the replica changes nothing; the last common position is found by binary search over header hashes, and which history is right is the application's to decide"
  - key: ALargeCommitIsStagedOutsideTheLog
    statement: "A commit past 64 MiB is staged under derived/ until it has verified and only then copied to log/, and a tail cut inside a staged commit resumes at a record"
  - key: ATailIsForAReaderOfTheWholeLog
    statement: "A tail is the raw log and is given only to a peer that may read all of it, which the host decides; the server gains no route for it without an ADR of its own, and a source in erasure mode refuses to write a tail until #203 rules on erasure across copies"
  - key: AReplicaMayBeOpenedForWriting
    statement: "Dataset.OpenAsync on a replica's storage makes it an ordinary dataset, and nothing marks the storage as a replica; a fork that follows is reported at the next pull, before anything is appended"
---

The rulings of [ADR 0257](../adr/0257-pull-tail-log-sync.md), one line each,
filed unaccepted by the session for #480 (ADR 0066); every citation is `CS0618`
until the maintainer accepts them. `AReplicaMayBeOpenedForWriting` is
the maintainer's answer of 2026-12-30, filed unaccepted like the rest.
