# Log and projection model

Functional specification, version 1.10.

Status: Accepted. This document is the authority for the behaviour of `Varve.Store`. It changes only together with the ADR that motivates the change, and each change is listed at the top with its date. Section 12 maps the decisions to ADRs.

Changes in version 1.10 (2026-12-30), with ADR 0164's amendment of that date, proposed for #476 and unaccepted until the maintainer accepts it: **a follower has no write window.** I6's allowance for a batch torn by power loss is for a writer that opens its own log. A follower, whose log is a copy, refuses a changed byte that any later commit follows (sections 4 and 10). No byte of storage format 1 changes.

Changes in version 1.9 (2026-10-28), with ADR 0214, proposed by 1.0 readiness A and unaccepted until the maintainer accepts it: **committed means closed and flushed, and a failed batch is answered by the log.** When a batch's write fails, each request is answered by what the log holds: `Committed` when its commit is closed and a flush that returned covers it, outcome unknown when it is closed and no flush confirmed it, and refused when it was never closed, so the committed requests are a prefix of the batch; version 1.7 answered none of them. On a full disk the next write recovers the writer in place, fencing off what no flush confirmed (T1). An open flushes the log's newest open segment before it builds on what it found there (section 4).

Changes in version 1.8 (2026-10-19), with ADR 0165, proposed by milestone Management plane and unaccepted until the maintainer accepts it: **an attachment may be the host's.** `meta`'s attachments are a validator's report or metadata the host attaches to the commit, such as the management position it was authorised under; the host's come first, and the datatype `https://w3id.org/varve/ns#managementPosition` is reserved for that position (section 1, T1 step 5). No byte of storage format 1 changes.

Changes in version 1.7 (2026-10-13), with ADRs 0124 and 0125, proposed by milestone Commit path and unaccepted until the maintainer accepts them: **group commit** — the sequencer still decides one request at a time (steps 1 to 6), against the state including every earlier request it has decided and not yet written, and writes the requests that queued while a write was in flight as one batch with one flush; no request is acknowledged before its batch is durable (section 5, T1). **An expected position may carry a scope of graphs**: a request conflicts when a commit after its position touched a graph in its scope, every graph when none is given, a `Settings` or `Erasure` commit touching every graph (T1 step 1). The default projection maintains the **graph-version index** (section 7). **I6 gains the write window** (section 4, decided by the maintainer on the Commit path pull request): the commits of one batch share a flush, so a power loss can keep a later member and tear an earlier one; a break followed by a later commit's records within the write window reads as torn, as the newest commit's records alone did in version 1.5. Section 10 gains the properties; section 12 lists ADRs 0124 and 0125.

Changes in version 1.6 (2026-10-07), with ADR 0098, proposed by milestone 7a and unaccepted until the maintainer accepts it: **Q1 is closed.** A store blank node crosses a protocol boundary as a blank node whose label is derived from its identity, stable for the dataset's lifetime; a label in a request is always fresh; no skolem IRIs (sections 1 and 11). Section 12 lists ADR 0098, and ADR 0042's amendment, which lets a delivered commit name its handles from the append-only dictionary (section 8).

Changes in version 1.5 (2026-10-02), decided by the maintainer on the milestone 6a pull request: I6 is stated for logs as they are found on disk. A byte changed anywhere a later closed commit or a sealed segment trailer covers refuses; only a byte of the newest commit's records may instead read as a torn write and open at the position before it, and never at the same head with other content (sections 4 and 10). The two cases are tested separately.

Changes in version 1.4 (2026-10-02), decided by the maintainer on the milestone 6a plan: the determinism requirement of §2 binds `log/`; bytes under `derived/` depend on when maintenance ran (section 2). The Records property is widened from a crash at a record boundary to a crash at any byte offset, any reordering of writes up to the flush barrier, and a copy of the directory taken mid-write (section 10). Q2 and Q3 are decided by ADRs 0076 and 0077 (section 11). Section 12 lists ADRs 0070–0077.

Changes in version 1.3 (2026-09-23), with ADR 0047: delta composition is associative over chains of exact deltas and **not** over arbitrary deltas; version 1.2 and earlier claimed a monoid, which was false, and the claim was the maintainer's error (section 6, and R3 in section 10). Every id in `alloc_P` is reachable from `A_P` or `meta_P` through entries, which RDF 1.2 triple terms require (I3). Both were found by milestone 4's property tests.

Changes in version 1.2 (2026-09-23), with ADR 0046: `Settings` commits, like `Erasure` commits, are delivered to every subscriber regardless of filter (section 8). The determinism property holds for crash-free histories (section 10). The named-graph scope in `meta` is a declaration, never enforced by the store (section 1). A note on hashing under source-supplied equality (section 6). Q1 is narrowed to its protocol half, due at milestone 7; the in-process half is decided by ADR 0044 (section 11). Section 12 names the ADR numbers the two "new" rows became, and lists the milestone 4 ADRs.

Changes in version 1.1 (2026-09-22): the cipher is ADR 0028's deterministic AEAD built from HMAC-SHA-256, replacing ADR 0020's AES-CBC composition, which failed its acceptance condition on a real browser build — Q6, section 12. An inline id may encode a literal only when its lexical form is canonical, so that the inline optimisation cannot collapse two terms into one — section 1, TermId, ADR 0012.

Changes in version 1 (2026-09-21), from the last draft (draft 2): private ids are no longer required to be random (section 1). Dataset settings are a commit kind (section 1, T5). "Synchronous" for the default projection is defined, with a failed state (T1, section 7). Access requests are defined by key id with a configurable scope, and the selector is no longer part of erasure (section 9). Q7 is closed. Equality is stated as a property of the quad source (section 6).

Scope: the abstract state machine of `Varve.Store`. No byte-level format, no API shape, no SPARQL. Everything here is stated over dictionary-encoded quads and must hold for every storage backend (memory, file, browser).

## 1. Domains

- **Term**: an RDF 1.2 term (IRI, blank node, literal, triple term).
- **TermId**: an opaque 64-bit identifier with a class carried in its high bits: *canonical*, *blank*, *private*, or *inline* for small values encoded in the id itself, which have no dictionary entry. Ids of the first three classes are counter-allocated by the sequencer (ADR 0012). A literal may take an inline id **only when its lexical form is the canonical one for its datatype**: term identity is lexical (RDF 1.1 Concepts §3.3), and encoding `"1"` and `"01"` as one inline id would make two terms into one.
- **Dictionary** `D`: a partial map from `TermId` to an entry.
  - A canonical entry is a term. `D` restricted to canonical ids is injective: one id per term.
  - A blank id is its own identity. Two blank nodes are equal iff their ids are equal. At a protocol boundary a blank id is written as a blank node whose label is derived from the id, the same in every response; a label received in a request is a fresh node (Q1, ADR 0098).
  - A private entry is `(KeyId, ciphertext)`, where the ciphertext covers the whole term encoding (kind, datatype, language, lexical form). Private ids are allocated independently of content and are not interned: two occurrences of the same term under different keys, or under the same key, may have different ids. Private entries exist only in datasets with erasure mode on.
- **KeyId**: an identifier of a data-subject key, assigned by the key store. It carries no information about the subject. The mapping from data subject to `KeyId`, and the key material, live in the key store (section 9), never in the dataset.
- **Quad**: `(s, p, o, g) ∈ TermId⁴`, where `g` may be the reserved default-graph id.
- **Position**: `P ∈ ℕ`. Position 0 is the empty dataset. Commit positions start at 1 and are dense.
- **Delta**: `δ = (A, R)` with `A, R ⊆ Quad` and `A ∩ R = ∅`.
- **Commit**: `c = (header, alloc, A, R)` with `header = (pos, kind, meta, prev, content)`.
  - `kind ∈ {Data, Erasure, Settings}`.
  - `meta`: timestamp, agent, cause, optional named-graph scope, optional attachments: a validator's (for example a validation report reference) or the host's (for example the management position the commit was authorised under, as a literal of the reserved datatype `varve:managementPosition`; version 1.8, ADR 0165), the host's first. Agent and any other value that can identify a person is a `TermId`, never an inline string, so that it can be a private term. The named-graph scope is a declaration recorded in metadata and is never enforced by the store; validators may enforce it.
  - `prev`: hash of the previous commit's header. `content`: hash of `(alloc, A, R)`.
  - `alloc`: a finite map of fresh `TermId → entry`.
- **Settings**: the dataset's configuration, a fold over `Settings` commits: erasure mode (off by default) and the default access scope (section 9). Settings travel with the log, so every copy of the dataset agrees on them and every change has an agent and a position.
- **Log** `L = c₁ … cₙ`. `head(L) = n`.
- **Record**: the physical unit of append. A commit is one or more records; the last carries a closing flag. The **readable head** is the position of the last closed commit. Records of an unclosed commit are invisible to every read, feed and projection. On recovery an unclosed tail is discarded.

## 2. Environment assumption

The dataset directory of the file backend consists of plain files. It will be copied, backed up, synchronised and checked into version control by people and tools the store knows nothing about. The store cannot reach those copies. Consequences that bind the design:

- The log is never rewritten. No feature may depend on removing bytes from it.
- Nothing that must stay secret or must be deletable is ever written inside the dataset directory. Keys live elsewhere, in the way a signing key is never checked into the repository it signs.
- The directory separates the source of truth (`log/`) from derived data (`derived/`: checkpoints, indexes, projection state). Derived data is reproducible and excluded from version control by an ignore file the store writes at creation.
- Sealed log segments are immutable. Only the active segment changes.
- Bytes are deterministic: the same log yields the same files under `log/` on every machine. Files under `derived/` are reproducible in content, not in bytes: they depend on when maintenance ran.
- Default segment size stays below common hosting limits for single files.

Byte-level layout belongs to the storage ADR. The points above are requirements on it.

## 3. State

The dataset state at position `P` is `S(P) = (D_P, G_P)`:

```
D_0 = ∅                      D_P = D_{P-1} ∪ alloc_P
G_0 = ∅                      G_P = (G_{P-1} \ R_P) ∪ A_P
```

`S(P)` is a pure function of `L[1..P]`. Nothing else is a source of truth. Whether a private entry is readable is a function of the key store, not of `S(P)`.

## 4. Log invariants

- **I1 Dense positions.** `pos(cᵢ) = i`.
- **I2 Effective delta.** `A_P ∩ G_{P-1} = ∅`, `R_P ⊆ G_{P-1}`, `A_P ∩ R_P = ∅`. The log records what changed, not what was requested.
- **I3 Dictionary closure.** Every id in `A_P`, `R_P` and `meta_P` is in `dom(D_P)`. Ids in `alloc_P` are fresh. Every id in `alloc_P` is reachable through entries from `A_P` or `meta_P`: it occurs in one of them, or it is a component of an entry in `alloc_P` that is. A triple term's components are allocated so that its identity can depend on theirs, and may occur nowhere else. Canonical ids are injective over terms; private ids are exempt from injectivity.
- **I4 Non-empty.** A `Data` commit has `A_P ∪ R_P ≠ ∅`. `Erasure` and `Settings` commits have an empty delta.
- **I5 Monotone time.** `ts(c_P) ≥ ts(c_{P-1})`. The sequencer assigns `max(clock, ts(head))`. As-of by timestamp `t` resolves to the greatest `P` with `ts(c_P) ≤ t`.
- **I6 Header chain.** `prev(c_P) = hash(header(c_{P-1}))`, with a fixed value for `P = 1`. Two logs with a common prefix and different continuations are detectably divergent. A store that opens a log whose chain does not verify, or is asked to continue from a head that is not its own, refuses. A changed byte that a later closed commit or a sealed segment trailer covers is a chain that does not verify; a changed byte in the newest commit's records cannot be told from a write that never completed, and opens at the position before it (version 1.5). **The write window** (version 1.7, ADR 0124): the writer never puts more than a fixed number of bytes of records of two or more commits into one flush — 4 MiB in format version 1 — so a changed byte in a commit's records that is followed by a later commit's records only within that many bytes may be a batch torn by power loss, and opens at the position before the changed commit; a later commit's record starting further on was written after a flush, and the log refuses as before. The price, stated: damage to the last write window's bytes of the active segment reads as a torn batch, where version 1.5 refused it for every commit but the newest. **A follower has no window** (version 1.10, ADR 0164): its log is a copy that it never repairs, so a changed byte followed by any later commit's record refuses, on its open and on every advance.

An open takes the closed commits it finds as committed, so it flushes the log's newest open segment before it builds anything on them: a commit whose flush failed in an earlier process is durable, as far as the system can confirm, before a commit index, a checkpoint or an answer depends on it (version 1.9, ADR 0214).

## 5. Transitions

### T1 Commit

Input: an ordered list of assert and retract operations over terms, metadata, an optional expected position, zero or more pre-commit validators, and in erasure mode a classifier (section 9).

There is one sequencer per dataset. It processes requests one at a time. It accepts a request only when the default quad projection is at the readable head, because step 3 reads `G_head`; otherwise it fails with `Unavailable`.

**Group commit** (version 1.7, ADR 0124). Requests that arrive while a write is in flight queue. The sequencer takes them in arrival order and runs steps 1 to 6 for each in turn, where *head* means the state including every earlier request it has accepted and not yet written: each request sees exactly what it would have seen had every earlier one been written alone. Step 7 is then taken once for the batch: every accepted request's records are appended in position order, each commit with its own records, closing flag, position and header-chain link, and one flush makes them durable. No request is answered `Committed` before that flush returns. When the write fails, each request is answered by the log (version 1.9, ADR 0214): `Committed` when its commit is closed and a flush that returned covers it; outcome unknown, with its position, when it is closed and no flush confirmed it, since its record may survive; refused when it was never closed. The committed requests are a prefix of the batch. After a failed flush no later flush vouches for the bytes before it. On a full disk the next request recovers the writer as an open would, on a scan stopped at the last committed position, so that what no flush confirmed is fenced off and never read; any other failed write leaves the dataset failing writes until it is reopened. A request withdrawn by its caller before the sequencer takes it is never written. The batch boundary is not observable in the log, the feed or any result.

1. If an expected position `p` is given, with a scope `S` of graphs (every graph when none is given), and some commit in `(p, head]` touched a graph in `S`: reject with `Conflict(head)`. No state change. A `Data` commit touches the graph of every quad in its delta; a `Settings` or `Erasure` commit touches every graph. So with no scope, any commit after `p` conflicts, and a `p` above the head always does (version 1.7, ADR 0125).
2. Resolve terms to ids. Unknown terms get provisional fresh ids. Blank node labels in the request are scoped to the request: each distinct label maps to one fresh id. An existing blank node is addressed by its store identity (Q1). In erasure mode the classifier assigns term occurrences to `KeyId`s; those occurrences get private ids and encrypted entries.
3. Apply the operations in order to an overlay on `G_head` and take the net result as `δ`. Asserting a present quad, retracting an absent quad, and assert-then-retract of the same absent quad all contribute nothing. This matches SPARQL 1.1 Update 3.1.1 and 3.1.2, where both are without effect. For private terms, "present" is decided by value under the same key, not by id.
4. If `δ` is empty: return `NoChange(head)`. No commit, provisional ids discarded.
5. Run validators against `Overlay(G_head, δ)` and `δ` (R4). A validator may reject, or accept with an attachment. The host's attachments, if any, are recorded before every validator's (version 1.8).
6. On reject: return `Rejected(report)`. No commit, provisional ids discarded.
7. On accept: append the records, make them durable, close the commit. The readable head advances to `head + 1`. Return `Committed(head + 1)`. Under group commit this step is taken for a batch of accepted requests at once, as stated above.

A rejected or empty request leaves no trace in the log or the dictionary.

### T2 Checkpoint

`K_P` is a materialisation of `S(P)` as immutable, directly queryable sorted runs, including the dictionary. It is derived data, not a log entry. Private entries are stored in checkpoints as ciphertext, exactly as in the log.

- **I7 Checkpoint equivalence.** `K_P = fold(L[1..P])`.

Checkpoints may be created at any closed position, by any policy, in the background. Dropping a checkpoint loses nothing. The log before a checkpoint is retained.

### T3 Archive (later)

Moves `L[1..H]` and checkpoints below `H` to cold storage. Constraint fixed now: an as-of read or diff below `H` without the archive attached fails with an explicit error. It never returns a partial answer.

### T4 Erase

See section 9. Erasure appends commits and destroys one key. It changes no existing byte of the log.

### T5 Change settings

Appends a `Settings` commit through the sequencer, with agent and cause. Erasure mode cannot be turned off while any private entry exists in `D`.

## 6. Reads

- **R1 Pinned read.** `Pin()` returns a quad source over `G_P` where `P` is the readable head at the time of the call. The view is stable until released, regardless of later commits. This is an engine-level snapshot with the lifetime of one operation (a query, an update's WHERE evaluation, a validation run). It is not time travel.
- **R2 As-of read.** For any closed `P` at or above the archive horizon: a quad source over `G_P`, served as `Overlay(K_Q, net(L(Q..P]))` for the greatest checkpoint `Q ≤ P` (or `K_0 = ∅`). Cost is proportional to the log distance `P − Q`, not to `|G_P|`.
- **R3 Diff.** `Diff(P₁, P₂) = net(L(P₁..P₂]) = (G_{P₂} \ G_{P₁}, G_{P₁} \ G_{P₂})`. Computed from the log alone.
- **R4 Overlay.** `Overlay(B, (A, R)) = (B \ R) ∪ A` as a quad source, merged at scan time. It is exact when `R ⊆ B` and `A ∩ B = ∅`, which I2 guarantees for every use above. One implementation serves R2 and pre-commit validation. It is defined over the quad source contract and knows nothing about the store.

Delta composition, used by R2 and R3:

```
(A₁, R₁) ; (A₂, R₂) = ((A₁ \ R₂) ∪ (A₂ \ R₁), (R₁ \ A₂) ∪ (R₂ \ A₁))
```

`;` has identity `(∅, ∅)` and is associative over any chain of exact deltas — each exact against the state the previous ones produce — and in particular over any run of a log. It is **not** associative over arbitrary deltas: with `a = (∅, {q})`, `b = (∅, {q})`, `c = ({q}, ∅)`, `(a ; b) ; c = (∅, ∅)` but `a ; (b ; c) = (∅, {q})`. No log holds `a` then `b`, because `b` retracts a quad `a` removed (I2). `net(L(P..Q])` is the composition of the commits' deltas in order, which is a chain.

Equality is a property of the quad source, not of the id: a source supplies the comparison for the term handles it hands out. Term equality seen by readers: canonical and blank ids compare by id. A readable private term compares by decrypted value, against private and canonical terms alike. A shredded private term is equal only to itself. Because a readable private term can equal a canonical one, a source whose dictionary holds private entries must hash every handle by value, whatever its class; with erasure mode off, the hash of a handle is its id.

## 7. Projections

A projection `π` is a state machine `(state, pos)` with `apply(commit)`.

- It receives closed commits in position order.
- Delivery is at-least-once. `apply` of a commit with `pos ≤ pos(π)` is a no-op, which makes the effect exactly-once.
- It persists `pos(π)` atomically with its state.
- It may be dropped and rebuilt from position 0 or from a checkpoint it knows how to read.
- **I8 Rebuild equivalence.** For every `P`, a projection rebuilt by replay to `P` is observationally equal to one maintained incrementally to `P`.
- A projection that holds plaintext derived from private terms (a full-text index, for example) records the `KeyId` with each such entry and purges those entries when it applies an `Erasure` commit for that key. Such state lives under `derived/` and nowhere else.

The default quad projection is updated synchronously in T1 step 7. Synchronous means before the commit call returns, not atomically with the append. Once the records are durable and closed the commit stands, whatever happens to the projection; a derived artefact cannot veto a durable fact. If the update fails, the projection catches up by replay. `Pin()` directly after `Committed(P)` observes `P`. If the default projection cannot reach the head, the dataset enters a failed state in which `Pin()` and T1 fail explicitly until the projection is rebuilt; nothing waits indefinitely. All other projections are asynchronous and may lag: `pos(π) ≤ readable head`.

The default projection includes the **graph-version index** (version 1.7, ADR 0125): for each graph, the position of the last commit that touched it, in the sense of T1 step 1. It is maintained, persisted and rebuilt under the same contract as the rest of the projection, and I8 holds for it.

## 8. Subscriptions

`Subscribe(from: P, filter)` delivers closed commits with position `> P`, in order, at-least-once. The consumer owns its position. A delivered commit can name every handle it carries, because the dictionary is append-only (§3): an entry, once allocated, is in `D` at every later position with the same term (ADR 0042, amended 2026-10-07). A filter (graph or quad pattern) restricts each delivered delta; commits whose filtered delta is empty are skipped, and the next delivered commit carries its true position, so resumption is unaffected. `Settings` and `Erasure` commits are always delivered, regardless of filter.

## 9. Erasure by crypto-shredding

Erasure mode is a per-dataset setting, off by default. When off, no private ids exist, no key store is consulted, and nothing in this section costs anything beyond the reserved id class.

- **Key store.** A contract owned by `Varve.Store`: create a key for a data subject, resolve subject to `KeyId`, fetch key material by `KeyId`, destroy a key. Implementations live outside the dataset directory by construction; the file backend refuses a key store path inside it. The key store is the only mutable, deletable component in the system and needs its own backup policy, which must itself honour destruction.
- **Classifier.** A contract owned by `Varve.Store`, free of SPARQL and SHACL: given the pending operations and the pinned quad source, assign term occurrences to data subjects. Implementations derived from annotated shapes or from queries are layer 5 integrations.
- **Classification gate.** Unclassified personal data that reaches the log can never be erased. In erasure mode, a pre-commit validator should therefore reject literals under properties that no shape has classified as either private or not personal. This is validator policy in the integration layer; the store only provides the hook. It cannot catch personal data inside free text that a shape has declared not personal.
- **Access set.** For a key `K`: `Access(K) =` every dictionary entry under `K`, every quad in any commit that mentions such an id, with the positions and timestamps at which it was asserted and retracted, and the metadata of commits whose agent is under `K`. It is computed by scanning the log by key id, on demand, or from an optional projection. Agents of other commits are included only when canonical or under `K`, to protect other people (GDPR Article 15(4)).
- **Access scope.** `AllHistory` returns `Access(K)`. `Current` restricts it to quads in `G_head`. A request may state the scope; otherwise the dataset's default access scope applies; the default of that setting is `AllHistory`. The setting exists because the call differs between controllers. Below an archive horizon, `AllHistory` fails explicitly unless the archive is attached.
- **Without erasure mode** there are no key ids. Access is then served by a selector, an optional contract from a quad source and a data subject to a set of quads, evaluated over `G_head`. Such a dataset can serve access requests and can never serve erasure.
- **T4 Erase(subject).**
  1. Commit a normal `Data` commit retracting from `G_head` every quad that mentions a term under the subject's key, so the current graph holds no dangling structure. The caller may opt out.
  2. Append an `Erasure` commit whose metadata carries the `KeyId`, agent and cause. It has an empty delta.
  3. Destroy the key in the key store.
  Replicas and subscribers receive the `Erasure` commit through the log and destroy their copy of the key. A party that was given a key and keeps it is outside technical control; towards such parties erasure is a contractual obligation.
- **I9 Plaintext confinement.** At all times, not only after erasure: no file in `log/`, no checkpoint and no record delivered to a filtered subscription contains the plaintext of a private term or any key material. Plaintext derived from private terms exists only in memory and under `derived/`, tagged with its `KeyId`.
- **I10 Erasure soundness.** After `Erase`, every private entry under the destroyed key is unreadable in the log, in every checkpoint, and in every copy of the dataset directory made at any time. I1 to I8 are unaffected, because no log byte changed.
- **What survives.** Structure survives: shredded ids, the predicates between them, and links from shredded nodes to canonical terms (a shredded subject that `worksFor` a public organisation). This is a known limitation. Re-identification from structure is a documented attack on anonymised graphs. Where a link is itself identifying, the classifier can make the object occurrence private as well. Whether the residue counts as anonymous is a legal question.
- **Guarantee for time travel.** As-of reads remain structurally stable forever. Draft 1's "stable modulo erasure" is withdrawn. What changes after erasure is readability of private terms, at every position at once.

## 10. Property tests

| Invariant | Test |
|---|---|
| I2 | For arbitrary request sequences, every committed delta satisfies the three conditions against the model fold. |
| I3 | No id appears before its allocation; no allocation is unreferenced; rejected and empty requests leave the dictionary unchanged. |
| I5 | As-of by timestamp equals as-of by the resolved position. |
| I6 | A single-byte change covered by a later closed commit or a sealed trailer refuses to open; a single-byte change to the newest commit's records refuses or opens at the position before it, with exactly the state there, and never at the same head. With the write window (version 1.7): a change followed by a later commit's record a window or more on refuses; otherwise it refuses or opens before the changed commit with exactly the state there. A follower has no window (version 1.10): a change followed by any later commit refuses. Two continuations of one prefix are reported as divergent. |
| I7 | Checkpoint at `P` plus log tail to `Q` equals full replay to `Q`. |
| I8 | Rebuilt projection equals incrementally maintained projection at every position. |
| R1 | A pinned source returns identical results before and after arbitrary later commits. |
| Group commit | For generated request streams submitted concurrently, the batched history equals the unbatched one commit for commit — positions, deltas, header chain and the bytes of `log/` — under an injected clock, including with a default projection failure injected at a random request; a crash at any byte of a batch's write recovers to the last closed commit; no request is acknowledged before its batch is durable. |
| Scope | Over generated concurrent histories on disjoint and overlapping graph sets, a request conflicts exactly when an intervening commit touched its scope, and a request that commits has the delta it had at its expected position. |
| R2, R4 | As-of via overlay equals as-of via full replay. |
| R3 | `Overlay(G_{P₁}, Diff(P₁, P₂)) = G_{P₂}`; delta composition is associative over chains of exact deltas, and the counterexample in section 6 is not associative. |
| Records | A crash at any byte offset of any write, with the writes since the last flush barrier persisted in any order or torn, recovers to the last closed commit; so does a copy of the directory taken while it was being written. |
| Determinism | For crash-free histories, the same request sequence on two machines yields byte-identical `log/` directories (with an injected clock and, in erasure mode, an injected key store; nothing else in `log/` may depend on the machine or on randomness). A tail abandoned by recovery stays in `log/`, because the log is never rewritten. |
| I9 | For generated private literals with high-entropy markers, a byte scan of `log/` and checkpoints never finds a marker. |
| Access | `Access(K)` before erasure equals the set of quads with at least one term that becomes unreadable after `Erase` of `K`. |
| Settings | Settings at `P` equal the fold of `Settings` commits up to `P`; erasure mode cannot be switched off while private entries exist. |
| I10 | After erasure, reads at every sampled position return the shredded form for every term under the key, and structure is unchanged. |

## 11. Open questions

- **Q1** External form of store-scoped blank node identity at protocol boundaries. **Decided by ADR 0098** (version 1.6): a blank node with a label derived from its id, stable for the dataset's lifetime, out; a fresh node for every label, in; no skolem IRIs, whose cost (a blank node becoming an IRI to every client, and erasure's residue becoming addressable) is recorded there. The in-process form is decided by ADR 0044: an existing blank node is addressed by its handle.
- **Q2** Bulk load and I2: normalising a multi-billion-quad commit needs an index lookup per quad. Loading into an empty dataset is trivial; loading into a populated one needs a stated strategy. **Decided by ADR 0076**: sort into a run and merge-join against the pinned state's runs; implemented at milestone 6c.
- **Q3** Bulk load and validators: the overlay of a multi-record commit does not fit in memory. Either validators are disabled for bulk commits, or the overlay spills. **Decided by ADR 0077**: the overlay scans the delta as a run on disk, and validators are never disabled; implemented at milestone 6c.
- **Q4** How a shredded term appears in SPARQL results and serialisations: unbound, or an opaque IRI in a reserved scheme.
- **Q5** Lookup by private value (`?x foaf:name "Emil"`) cannot use an id. Either scan and decrypt, or a keyed blind index. A blind index is deterministic across subjects and its key is not per subject, so it weakens I10 and needs justification.
- **Q6** Cipher. **Decided by ADR 0028**, subject to its two conditions. The verification ADR 0020 demanded was run at milestone 3a and failed: `Aes.Create()` throws `PlatformNotSupportedException` on browser WASM under .NET 10, and `AesGcm`, `AesCcm` and `ChaCha20Poly1305` all report `IsSupported == false` — no symmetric cipher of any kind runs in a browser. `RandomNumberGenerator`, SHA-256, HMAC-SHA-256, HKDF and `FixedTimeEquals` all do. ADR 0028 therefore builds a deterministic, misuse-resistant AEAD from HMAC-SHA-256 alone in an SIV composition, synchronous on all three hosts. Condition 1 — the primitives run in a browser — is measured and holds. Condition 2 — external cryptographic review of a custom instantiation of a standard composition — is due before milestone 9 ships; if the review rejects the construction, the fallback is that erasure mode does not run in the browser, recorded in its own ADR.
- **Q7** Closed. Access is defined by key id, scope defaults to `AllHistory` and is a dataset setting (section 9). Whether that default is right for a given controller is their legal call.
- **Q8** Granularity of keys: one per data subject is assumed. Data about two subjects in one term (a joint account label) has no single owner.
- **Q9** Whether the structure that survives shredding counts as anonymous. Legal question; the engineering answer is the classifier's ability to make identifying links private.

## 12. ADRs

All Accepted. Three carry a stated condition under which they are to be superseded, because they were accepted ahead of the evidence.

| Decision | ADR | Revisit condition |
|---|---|---|
| Commit model and effective deltas | 0010 | |
| Concurrency: one sequencer, optional expected position | 0011 | |
| Term dictionary: 64-bit ids, class tag, counters, inline small values, blank node identity | 0012 | Milestone 4 benchmarks of index size and scan throughput contradict the choice. No bytes are frozen before milestone 6. |
| Records versus commits, bulk load | 0013 | |
| Header chain and divergence detection | 0014 | |
| Checkpoints, pinned reads, as-of reads, archive horizon | 0015 | |
| Projection contract, synchronous default, erasure in projections | 0016 | |
| Pre-commit validator contract and the overlay quad source | 0017 | |
| Storage abstraction: append-only segment store plus derived blob store, durability declared by the backend | 0018 | The in-memory and browser backends cannot both implement the contract without leaking backend detail. |
| Erasure by crypto-shredding, access requests | 0019 | |
| Cipher: a deterministic AEAD from HMAC-SHA-256 in an SIV composition | 0028 | External cryptographic review rejects the construction. Supersedes 0020, whose AES-CBC composition failed its own acceptance condition on a real browser build. |
| Dataset settings as a commit kind | 0021 | |
| Quad source contract over an opaque 64-bit term handle with source-supplied equality and externalisation | 0022 | Milestone 5 evaluator benchmarks show the opaque handle costs more than it saves. |
| Storage contract members; the memory backend in `Varve.Store` | 0040 | |
| Sorted runs for the default projection and for checkpoints | 0041 | |
| Subscriptions pull from the log | 0042 | |
| Blank node identity in process (Q1, in-process half) | 0044 | |
| The provisional log encoding and in-memory id layout | 0045 | Superseded by 0072, by design. |
| `Settings` commits reach every subscriber; version 1.2 | 0046 | |
| Delta composition over chains; I3 over triple terms; version 1.3 | 0047 | |
| The storage engine is our own: a segment writer for `log/`, sorted runs for `derived/` | 0070 | Tier merges cannot keep up with the commit rate at milestone 7. |
| Synchronous reads of derived data over asynchronous storage | 0071 | A host has no synchronous read (6c decides for the browser). |
| Format version 1, read forever from the first prerelease that writes it | 0072 | |
| Durability per host, declared | 0073 | |
| The private id and entry layout reserved; the key store refused by path | 0074 | |
| One process per dataset directory, by an exclusive handle | 0075 | |
| Bulk load by sort and merge-join (Q2) | 0076 | |
| Bulk load validators scan the delta on disk (Q3) | 0077 | |
| Blank nodes at the protocol boundary: stable labels out, fresh in, no skolem IRIs (Q1); version 1.6 | 0098 | Proposed until the maintainer accepts it on the 7a pull request. |
| Group commit; version 1.7 | 0124 | Proposed until the maintainer accepts it on the Commit path pull request. |
| A failed batch answered by the log; a full disk recovered by the next write; an open flushes what it adopts; version 1.9 | 0214 | Proposed until the maintainer accepts it on 1.0 readiness A's pull request. Supersedes 0124 in part. |
| Per-graph optimistic concurrency and the graph-version index; version 1.7 | 0125 | Proposed until the maintainer accepts it on the Commit path pull request. |
| Host attachments: the management position on the commit; version 1.8 | 0165 | Proposed until the maintainer accepts it on the Management plane pull request. |

Milestone placement: the first durable format (milestone 6) reserves the private id class, the private entry layout and the refusal of a key store path inside the dataset directory. Erasure mode itself is milestone 9, after the SHACL validator, because the shape-derived classifier and the classification gate depend on it.
