# 0167 — Event declarations move to the management plane

## Status

**Accepted — filed unaccepted by milestone Management plane of #105, part 2,
2026-10-23** (ADR 0066). Acceptance is the maintainer's act on the pull
request. Decided by the maintainer on the plan of #105 (2026-10-19), question
6, as approved with the plan's revision, including the revision identifiers
after the move (`m{p}`); and on the part 2 plan (#105, 2026-10-23), for the
credential that carries the copy (point 3) and the cancel (point 4), approved
on 2026-10-25 with two conditions: a switch finished with no fresh request
names the freeze's agent, and a move left `Moving` is reported (point 3). The
cancel is a commit of its own (point 4).

**Amends** ADR [0144](0144-the-event-catalogue.md) (point 6 realised), ADR
[0145](0145-the-event-schema-registry.md) (revision identifiers) and ADR
[0166](0166-varve-management-and-the-vocabulary.md) (four terms; event nodes in a
dataset's graph), each by a dated block (ADR 0068).

**Amended 2026-11-02:** the move's own forward to the system writer answers
by what happened (point 3; see the end, "the move's forward answers by what
happened"; [#216](https://github.com/Hafeok/Varve/issues/216)).

**Amended 2026-11-19, filed unaccepted and accepted by the maintainer on
2026-11-20:** a cancel stays cancelled (points 3
and 4; see the end, "a cancel stays cancelled";
[#254](https://github.com/Hafeok/Varve/issues/254)).

**Related:** ADR [0163](0163-the-management-plane.md) (the planes), ADR
[0165](0165-the-management-position-on-the-commit.md) (the position on the
commit, which decides the boundary) and ADR
[0168](0168-write-routing-by-forwarding.md) (forwarding).

## Context

ADR 0144 point 6 promised that event-schema declarations would become
management declarations "under `/manage/`: the same terms and the same checks
(ADR 0145), in a different home", and that "the rendered events, which depend
only on the declarations in force at each position, and the as-of history of
the catalogue graphs already written" would stay.

Part 1 of the management plane (#131) built everything the move needs:
- a system dataset with a dataset's graph per dataset (ADR 0163);
- the management position each data commit records, which never decreases
  along a dataset's log (ADR 0165);
- forwarding of a write to its writer (ADR 0168).

Three things are hard about the move.
1. **The declarations in force at a commit must not depend on where they are
   read from.** A consumer pins a `dataschema`; a byte that changes across the
   move breaks it.
2. **The catalogue graphs are written by the data plane, on the dataset's
   writer, and the management graphs by the management plane, on the system
   writer.** The two writers can be different instances of the fleet, and
   either can die halfway.
3. **A schema revision is a dataset position** (ADR 0145), and a declaration
   changed on the management plane after the move has no dataset position.

## Decision

1. **The move is per dataset, an explicit act, recorded on both sides.**
   - `POST /manage/datasets/{d}/events/move`, and `varve manage move-events
     <d>`, by an operator or the dataset's admin.
   - The dataset node carries the state, `varve:eventDeclarations`, with
     `varve:Moving` or `varve:Moved`, or no value before a move.
2. **Three steps.**
   - **The freeze.** The system writer commits `varve:eventDeclarations
     varve:Moving` at m₁. The dataset's writer refuses a commit that changes a
     catalogue graph when it is authorised at a management position whose
     declarations say `Moving` or `Moved`: `409 event-catalogue-moved`.
   - **The barrier.** The dataset's writer, having applied m₁, passes one
     probe commit through the dataset's sequencer, authorised at m₁ and refused
     by design. After it, every commit is authorised at m₁ or later (ADR 0165's
     order), so no commit can change a catalogue graph, and the catalogue at
     the head is final.
   - **The copy and the switch.** The dataset's writer reads the catalogue at
     its head and translates each catalogue graph `varve:events-catalogue/
     {enc(G)}` into nodes of `varve:manage/dataset/{d}`: every triple as it
     is, and `varve:sourceGraph G` on each type node (`varve:defaultGraph` for
     the default graph). It sends them as one management write, conditional on
     the version the dataset's graph had at m₁, which replaces `varve:Moving`
     by `varve:Moved`. The system writer commits it at m₂.
3. **The credential.** A management write carries a caller's token, and ADR
   0168 has no peer identity, so the move runs in the caller's request.
   - The move route is routed to the **dataset's** writer, by ADR 0168's
     forwarder. That instance makes the freeze and the switch as management
     writes under the caller's token: locally when it also writes the system
     dataset, otherwise forwarded to the system writer with the caller's
     `Authorization` and the hop header, so that they are never forwarded
     again.
   - **The move is idempotent and resumable.** A request that finds `Moving`
     at the applied position starts at the barrier; one that finds `Moved`
     answers the move done. A writer that also writes the system dataset
     resumes a `Moving` dataset by itself when it converges, with no token.
     Otherwise the next request resumes it, and the CLI retries.
   - **Who a resumed switch names.** A switch committed with no fresh
     request is the act of the agent who authorised the freeze, never of the
     instance. That agent is recorded where every commit records its agent:
     the header of the freeze commit at m₁ (ADR 0094). The switch's commit
     names that agent, and its cause names the resume and m₁. The resume finds
     m₁ in the system dataset's log, as the commit that made the dataset's
     graph say `varve:Moving`. Neither m₁ nor the agent is a value a
     declaration states, so neither can be supplied by the caller of a later
     management write. A freeze committed in anonymous mode names no agent,
     and neither does its resumed switch.
   - **A move left `Moving` is visible, as information only.** The dataset's
     status (`/manage/datasets/{d}/status`), readiness and `GET
     /manage/datasets/{d}/events` report `"events": {"state": "moving",
     "since": m₁}`. They never make the instance unready. The operator guide
     says how to resume (`varve manage move-events`) and how to cancel.
4. **Transitions.** The system dataset's validator allows:
   - none, or `varve:InDataset`, to `Moving` (the freeze);
   - `Moving` to `varve:InDataset` (the cancel);
   - `Moving` to `Moved`, which brings the event nodes.

   `Moved` is final.
   - **A cancel is a management commit of its own,** stating
     `varve:eventDeclarations varve:InDataset` at m₃. Catalogue writes are
     accepted again only for commits authorised at m₃ or later. A commit
     authorised between m₁ and m₃ reads `Moving` there, and is refused.
   - **A copy in flight** fails its version check, reads the state again and
     stops.
   - **The automatic cancel.** The dataset's writer cancels the move itself,
     by the same commit, when the frozen catalogue does not translate
     one-to-one, for example when one node is in two catalogue graphs. The
     move's answer says why.
5. **The boundary is exact.** A data commit renders its events from the
   system dataset if and only if the management position it records is m₂ or
   later. Otherwise it renders from the dataset's catalogue history, as
   before. Commits from before part 1 record no position, and render from the
   dataset. Positions never decrease along a log (ADR 0165), so the boundary
   splits each log into a prefix and a suffix.
6. **The renderer** keeps ADR 0144 point 5's history and adds a second.
   - `EventCatalogueHistory.ContinueFrom(snapshot)` seeds the post-move
     history with the catalogue at the move. A type whose generated schema
     has the same bytes across the move keeps its revision, so its
     `dataschema` is byte-identical.
   - `ManagedEventDeclarations` (`Varve.Protocol`) maps each management commit
     to the dataset's event nodes into the catalogue graphs' change form, at
     the management position, and feeds the post-move history.
   - The views at the head (the list, the AsyncAPI document, a schema) read
     the post-move history at the applied management position. An as-of view
     reads at the position the commit at that position records, the rule
     rendering uses.
7. **Revision identifiers after the move.**
   - A revision minted after the move is `…/versions/{n}/revisions/m{p}`, p
     the management position.
   - Revisions minted before the move keep their bare integers, so every URL
     already served stays immutable, and the two spaces cannot collide.
   - `SchemaRevision.Revision` becomes a `SchemaRevisionId` (breaking before
     1.0).
   - ADR 0145's golden files run unchanged. A new golden case, `moved`,
     crosses the move with an `m{p}` revision.
8. **After the move.**
   - A write to a catalogue graph is refused with `409 event-catalogue-moved`.
     Its `manage` member names `/manage/datasets/{d}/events`.
   - The catalogue graphs' history stays readable as of any position, through
     SPARQL, the Graph Store and `Varve-As-Of`, under the same governor rule
     (ADR 0144 point 3).
   - Declarations are written on the management plane, through `varve apply`
     or `PUT`/`PATCH /manage/datasets/{d}`. `apply` owns the event nodes with
     the rest of the dataset's graph. `GET /manage/datasets/{d}/events` says
     where they are (`in-dataset`, `moving` or `moved`), and answers the
     event nodes as TriG when asked for `application/trig`.
9. **Validation in the new home is the same.** On every commit to the system
   dataset, `ManagementValidator` reads the declarations by the code validator
   (ADR 0166), and checks the event nodes of each dataset's graph it touches
   by `EventDeclarationCheck` over their catalogue-graph translation, before
   and after. That is the same entry point and the same refusals as before the
   move (ADR 0145). SHACL part 2b may change what is behind either entry point
   without changing the move.

## Alternatives considered

- **The system writer copies from its follower of the dataset.** No
  credential is needed, but the system writer cannot know that the catalogue
  at its follower's head is final without a mark in the dataset's log, and a
  mark is a commit to the data.
- **A fleet peer identity, so that a dataset's writer resumes a move by
  itself.** Refused by ADR 0168.
- **Move every dataset at once, at a release.** A fleet would need a
  coordinated stop, and a dataset whose catalogue does not translate would
  block the others.
- **Renumber revisions after the move into dataset positions.** No data commit
  corresponds to a management change, and a number taken from the dataset's
  space could later collide with a revision the catalogue would have minted.
- **Keep both homes writable.** Two sources for the declarations in force
  would need a merge rule, and the boundary would not be a position.

## Consequences

- **Problem type:** `event-catalogue-moved` (`409`).
- **Vocabulary:** `varve:eventDeclarations`, `varve:InDataset`,
  `varve:Moving`, `varve:Moved`, and `varve:sourceGraph` (already listed by ADR
  0166 for part 2).
- **Breaking before 1.0:** `SchemaRevision.Revision` and
  `EventEndpoints.Schema(…, SchemaRevisionId)`.
- **The tests:**
  - 200 generated histories cross a move at a generated point. Each data
    commit renders three ways: from the dataset history without the move (the
    oracle), through the switched path, and replayed twice. The bytes are
    equal wherever the declarations did not change after the move;
  - #93's two rendering properties re-run over the switched path;
  - catalogue writes refused after m₁, at the store and over HTTP;
  - as-of reads of the catalogue graphs equal before and after the move;
  - a crash at every step recovers to a completed move, with nothing lost or
    doubled, and a stop between a freeze and a cancel leaves the catalogue
    frozen until the cancel, reported as `moving since m₁`;
  - about half the generated histories also cross a freeze and a cancel;
  - a switch resumed with no request names the freeze's agent;
  - the fleet suite moves a dataset through a non-writer.
- **The operator guide** gains "Moving event schemas".

## Checks

- **Checked against the accepted ADRs** (0001–0173). It touches:
  - **0144** (point 6 realised; a dated block);
  - **0145** (revision identifiers; a dated block);
  - **0165** (the boundary rests on its order);
  - **0166** (the terms; a dated block);
  - **0168** (the copy is a forwarded management write; no peer identity
    added);
  - **0119** (one problem type).

  No conflict.
- **Layer ownership.**
  - `Varve.Events` (4): `SchemaRevisionId` and `ContinueFrom`.
  - `Varve.Management` (4): the terms, the state and the transitions.
  - `Varve.Protocol` (5): the translation, the boundary, the freeze, the
    routes and the composed validator.
  - `Varve.Server` (6): the move's driver, the barrier and the resume.
- **Analyzer rule.** None.
- **Open questions owned.** None.

## Amendment, 2026-11-02 — the move's forward answers by what happened

Ruled by the maintainer on
[#175](https://github.com/Hafeok/Varve/pull/175), 2026-11-02, and written on
[#216](https://github.com/Hafeok/Varve/issues/216). Filed by the session for
#216 on 2026-11-10.

Point 3 has the dataset's writer forward the freeze and the switch to the
system writer. It did not say what the move answers when that forward fails.
The code answered `503 unavailable`, reason `writer-unreachable`, for every
transport failure, including one after the write had been sent.

**The two answers,** one for each situation:
- **The forward never reached the system writer.** The name did not resolve,
  or no connection, TLS session or proxy tunnel was made, so no byte of the
  write went. Nothing was committed, and the outcome is known. The move is
  answered `503 unavailable` with `reason` `writer-unreachable`, which is ADR
  0168 point 4's answer for a forward that cannot connect.
- **The forward was sent, and its answer was lost.** Any other transport
  failure. The system writer may have committed the freeze or the switch.
  The move is answered `503 commit-outcome-unknown` with `requestId` and no
  `position`, which is ADR 0214's answer for a forwarded write whose answer
  was lost.

**Either way the move is resumable,** as point 3 rules. The next request
finds `Moving` or `Moved` at the applied position, if the write was
committed, and goes on from there.

**What this does not change.** A client's forwarded write
(`Forwarding.ForwardAsync`) keeps the one answer ADR 0214 gave it,
`commit-outcome-unknown`, for both situations. No ruling of the ledger
changes, and no problem type is added.

**Code and tests.** `Forwarding.NeverSent` reads
`HttpRequestException.HttpRequestError`. `ForwardingTests` holds it to the
transport: a refused connection, and one that takes the request and closes.
The fleet suite sends a move through an instance whose system writer's
address refuses, and one whose address takes the request and never answers.

## Amendment, 2026-11-19 — a cancel stays cancelled

Ruled by the maintainer on [#254](https://github.com/Hafeok/Varve/issues/254),
2026-11-19: "a user must never expect one thing and get another. If the
server says the move is cancelled, a write must not then be refused as
moved." The plan posted there was accepted, with fixes (a), (b) and (c) and
the answer to its question A. Filed unaccepted by a cloud session for #254
on 2026-11-19 (ADR 0066), and accepted by the maintainer on 2026-11-20,
written in the decision set by his delegate (ADR 0239).

**What was wrong.** Point 3 says the writer "resumes a `Moving` dataset by
itself". The code's resume ran the move's whole driver with no caller, and
the driver treated `varve:InDataset` as a move to start. The interval loop
picked a dataset as `Moving` from the grants it had applied, then ran the
driver. A cancel committed between the two was undone: the run froze the
catalogue again, so a catalogue write authorised after the cancel, at m₃ or
later, was refused `409 event-catalogue-moved`, against point 4. With a
catalogue that translates, the run went on to `Moved`, which is final. A
request's run whose cancel went stale did the same. Three more answers ran
ahead of their effect:
- a cancel whose write came back with a problem was answered "cancelled";
- a management write that changed nothing, because another commit had
  already put the head in that state, was answered before this instance
  applied that commit;
- a cancel answered by the system writer was not in force at a dataset's
  writer that is another instance until that instance's next interval.

**The rulings.**
1. **The resume finishes a move; it never starts one.** A run of the move
   with no request never freezes the catalogue. Finding `varve:InDataset`,
   it commits nothing. **One run of a dataset's move at a time** on the
   instance that runs it: a move request waits for a run in progress, so its
   answer is about its own run; the interval loop's resume does not wait,
   and leaves the move to the run that holds it.
2. **A cancel found under a run stands.** A run that has seen the move in
   progress, by its own committed freeze or by reading `Moving`, and then
   finds `varve:InDataset`, commits nothing more. A request's run answers
   `409 event-move-cancelled` (member `position`, the management position it
   found the cancel at), which is then always a cancel by apply, a problem
   type with a page and a "What to do"
   (ADR 0242). The client does not retry it: a retry would undo another
   caller's deliberate cancel, and ADR 0246 point 10's list is unchanged. A
   run that judged the catalogue untranslatable, and whose own cancel lost to
   an equal one, answers the `422` it would have answered.
3. **A cancel is answered cancelled only when it is in force here.** It was
   committed, and this instance has applied it. A cancel whose write was
   refused, or could not be made, is answered with that write's problem. A
   management write answered with no change is applied before it is
   answered, as a committed one is.
4. **A write to a moving dataset is decided after one advance.** A write to
   a dataset whose event declarations are `Moving` at the applied position
   advances the system follower once before its grants are pinned, as ADR
   0165 point 5's write does when the dataset records a later position. On a
   follower of the system dataset that is a probe of its next log slot, on
   its writer on an object store a read of the writer record, and on a fleet
   of one nothing. Then the datasets converge to the declarations, under the
   advance's lock.
5. **When the management plane cannot be read,** the advance fails and the
   grants stay at the last applied position (ADR 0163 point 8). A catalogue
   write to a dataset that was `Moving` there is refused `503
   management-behind`, which a client sends again (ADR 0246 point 10), and
   never `409 event-catalogue-moved`, which it does not. Every other write is
   decided as before. `Moved` is final, so a catalogue write to a moved
   dataset is `409 event-catalogue-moved` whatever the plane's state.

**What this does not change.** Points 1 to 7 stand. The transitions of point
4 are the same; this amendment says who may make them, and when an answer
may say one was made. No ruling of ADR 0246 changes.

**Code and tests.** `EventMoves.RunAsync`, `IManagementPlane.EnterMoveAsync`
and `TryEnterMove` (one run at a time), `ManagementAnswers`,
`MovingDatasetWrites`, `Fleet.CatalogueOf` and `EventCatalogueValidator`
(`EventCatalogueState`). `EventMoveTests` holds each interleaving with the
interval loop or a move request held between the move's steps by a signal;
`CancelledMoveAcrossInstancesTests` holds rulings 4 and 5 with two fleets over
a store in memory; `EventMoveModelTests` checks the move against a model over
generated interleavings (docs/testing.md §11).

## Amendment, 2026-11-20 — the events of a commit another fleet wrote

Filed by Replication part 2 (#166) under [ADR 0185](0185-promotion-across-copies-and-the-lineage-record.md), unaccepted (ADR 0066), and accepted by the maintainer on 2026-11-24.

A commit of a promoted copy at or below its promoted position was written
under the source fleet. Its moved event declarations are in that fleet's
system dataset, which is shipped to `fleets/<source-fleet-id>/` on the
copy's store (ADR 0185 decision 8).

- **Such a commit's events are rendered by the declarations in that
  copy,** at the position the commit records, under the name the dataset
  had in the source fleet. A dataset's two fleets are replayed apart, so a
  promoted copy's old commits and its new ones each take their own.
- **An as-of view of the catalogue** at such a commit reads the same copy.
- **Tested** at the catalogue's resolution, with two system datasets, and
  at the server, which names the fleet that wrote a commit. Not tested over
  HTTP between two stores: that is the `shipping (services)` job's.

**The ledger.** No ruling changes.
