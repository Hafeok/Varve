# 0259 — An overlay whose delta is held in graphs: base, less the retract graphs, plus the delta graphs

## Status

**Accepted — filed unaccepted by the session for #488, 2027-01-01** (ADR
0066): a proposal until the maintainer accepts it. Acceptance is the
maintainer's act on the pull request. No code cites its rulings, and none is
written before acceptance.

**Supersedes nothing.** It is a second overlay beside
[ADR 0017](0017-validator-contract-and-overlay.md)'s, with the same law.

Records decision set
[`an-overlay-whose-delta-is-held-in-graphs`](../decisions/an-overlay-whose-delta-is-held-in-graphs.md).

## Context

A change that is proposed and not yet made can be kept in the dataset as
data: one named graph holds the triples it adds, another those it removes.
Reading the dataset *as if the change were made* is what is missing.

- **By query it is a rewrite of every pattern**, `FILTER NOT EXISTS { GRAPH
  <removed> { … } }` and a `UNION`. A property path cannot be rewritten that
  way, because the removed edge is inside the path.
- **Nothing but a query can do it.** SHACL validation, serialisation and
  canonicalisation read an `IQuadSource`, so a proposed change cannot be
  validated before it is made.

ADR 0017's `QuadOverlay` has the right law, `(B \ R) ∪ A`. Its delta is two
arrays in memory, made for a commit's delta. A change kept in graphs is
already indexed in six orders, and may be as large as its base.

This is the read half of a branch, and only that. The brief asks that
branching is not blocked; it is not built here.

## Decision

```mermaid
flowchart LR
    subgraph S["source (one position, already scoped)"]
        G["graph G"]
        H["every other graph"]
    end
    D["delta graphs D₁ … Dₙ"]
    R["retract graphs R₁ … Rₘ"]
    G --> M1["∖"]
    R --> M1
    M1 --> M2["∪"]
    D --> M2
    M2 --> VG["G, as the view shows it"]
    H -->|unchanged| V["the view: an IQuadSource"]
    VG --> V
    V --> C["evaluator, SHACL, writers"]
```

**1. The law.** A **graph overlay** is a source `S` and a list of layers. A
layer names one graph `g` and its change: delta graphs `D` and retract graphs
`R`. Over triples:

```
V_g = (S_g ∖ ⋃R) ∪ ⋃D
```

- **Retract masks the base only, and a delta wins.** A triple in both is
  shown. That is ADR 0017's law, and what T1 step 3 gives a request that
  retracts all of `R` and then asserts all of `D`.
- **The two may overlap, and need not be effective.** `QuadDelta` refuses an
  overlap because a commit's delta must be exact (I2). Here they are data
  somebody wrote: retracting an absent triple, or adding a present one,
  contributes nothing.
- **It is a set.** A triple in the base and in two delta graphs is returned
  once.

**2. The view is the whole dataset, as it would be with the change made.**

| Graph of `S` | In the view |
|---|---|
| layered, the default graph included | `V_g`, under its own name |
| used as a delta or retract graph, and not layered | not there |
| any other | unchanged |

- **`GRAPH ?g` binds `g`, never a change graph**, and a view graph with no
  triple is not enumerated. ADR 0198 took the same side for the closure's
  views: the real graph is the answer.
- **A graph is layered at most once.** Two layers for one graph are refused,
  because their order would decide the answer. A change on top of a change is
  an overlay over an overlay, which says the order.
- A layer reads `S`, never another layer's result.

**3. Each change graph is read from a source of its own.** An input is a
quad source and a graph of it. Usually that source is `S`. It may be another
view of the same dataset, so each input may have a position of its own:

| Want | Source | Layer on `G` |
|---|---|---|
| the change, on today's data | head | `+D −R`, both at the head |
| the change, on the data it was written against | as of `p` | `+D −R`, both at the head |
| what `G` has gained since `p` | head | `−G` as of `p` |
| what `G` has lost since `p` | as of `p` | `−G` at the head |

- The consistent case is the plain one: one pin for everything.
- A later position knows terms an earlier one does not. So a term is looked
  up in every input, and is denied only when all deny it (ADR 0022, `DenialCoversQuadsNotYetLoaded`).
- The overlay owns no view. The caller pins, and disposes after the results
  end (ADR 0052).

**4. All inputs share one handle space, and that is checked.** Handles are
only comparable where they come from one dictionary.
- A source may name its **handle space**: an optional contract in
  `Varve.Rdf`, as `IDistinctTermSource` is. Two sources with the same space
  give one term one handle. Views of one open `Dataset` share theirs, and a
  wrapper passes on its inner's.
- An input that is not `S` itself, and does not name the same space as `S`,
  is **refused when the overlay is built**. Without the check, two datasets
  would be joined on unrelated ids, and answer.

**5. Blank nodes are the dataset's own, so a change can name them.** Within
one handle space a blank node is its id (ADR 0012), so a retract graph that
holds a base node's triple removes it.
- **How it gets there matters.** SPARQL Update's `INSERT { GRAPH <removed> {
  … } } WHERE { … }` carries the node itself, and so does
  `RequestTerm.Existing`. A loaded file never does: its labels are fresh
  nodes (ADRs 0044, 0098), so its blank triples retract nothing.
- **Across datasets there is no such identity**, and point 4 refuses it. An
  overlay by isomorphism is not offered.

**6. Removal is a merge, or an index lookup, and never a set in memory.**
- **Merge.** A source may say what **order** a match is returned in: a second
  optional contract, which also promises that equal terms have equal handles.
  Where every input of a layer names the same order for a pattern, the base,
  the delta and the retract cursors are walked together. The store can
  promise it: the order depends only on which positions are bound
  (`RunCursor.Plan`), at the head and as of a position.
- **Lookup.** Otherwise each base quad is looked up in each change input by
  `Contains`. This is also the choice when a change input's estimate is far
  above the base's. The input decides equality there, by its own rule.
- **The choice changes the cost, never the answer.**
- **Nothing is held per quad**: one cursor and one quad per input.
- **A pattern over several graphs** is one scan of the other graphs, and then
  each layered graph by itself.

**7. Estimates are honest** (ADR 0049). A layer whose change inputs all count
exactly zero for a pattern answers the base's estimate. Any other answers
base plus delta, which is an upper bound, as an estimate. Distinct-term seeks
and graph versions are passed on for a graph with no layer, and not offered
for a layered one.

**8. Restrictions go inside, and a change of the dataset's shape goes
outside.** In composition order, innermost first:
1. a view of the store;
2. what a caller may see: `GraphScopedQuadSource`, `RowScopedQuadSource`, and
   #468's and #469's restricted sources when they exist;
3. **the graph overlay**, over inputs that each went through step 2;
4. what maps graphs to other graphs: a chosen default graph, and #453's
   union.

- **Scoping outside would leak.** The scope would judge a delta graph's
  triples by the name `g`, which the caller reads.
- **Scoped inside, the view holds only what the caller could compute.** A
  change graph it cannot read is an empty one, as ADR 0107 point 4 has it for
  `FROM`. So two callers may see two results of one change.

**9. It is read-only, and a library type.** The type is `GraphOverlay` in
`Varve.Rdf`, layer 1, beside `QuadOverlay`. `Varve.Store` gains the two
optional contracts of points 4 and 6 on its views, and nothing else.
- **Making the change** is a SPARQL Update request, one commit (ADR 0057): a
  `DELETE` from `R` and then an `INSERT` from `D`.
- **No HTTP surface, no declaration and no stored view here.** A view named on
  the wire needs an ADR of its own: how it is named, its `ETag` when inputs
  have several positions, and the refusals under the closure. An overlay has
  no materialised closure, since that is a function of what was committed
  (ADR 0195).

### One instance

`G` holds `:a :next :b`, `:b :next :c` and `:c :next :d`. `R` holds `:b :next
:c`. `D` holds `:b :next :d`.

```csharp
using DatasetView now = dataset.Pin();
IQuadSource proposed = new GraphOverlay(now,
    [new GraphLayer(g, asserted: [new(now, d)], retracted: [new(now, r)])]);
```

| Query | `now` | `proposed` |
|---|---|---|
| `GRAPH :G { :a :next+ ?x }` | `:b :c :d` | `:b :d` |
| `GRAPH ?g { ?s ?p ?o }`, distinct `?g` | `:G :D :R` | `:G` |

The names of the types are the code pull request's. A graph in this API is a
`GraphPattern`, not a bare handle: `TermHandle.None` means the default graph
in a quad, so an unknown name passed on as a handle would silently layer the
default graph.

## What was measured

A throwaway prototype on `main` at 4cef99c, not kept.

**The law.** 60 generated histories, two delta and two retract graphs that
overlap each other and the base, on a named and on the default graph. The
same change was then committed. Over 43,200 patterns in every graph mode, the
overlay equalled the dataset after the commit, with no duplicate. This ran
the lookup; the merge was held to it by its counts below.

**The cost.** File backend after a checkpoint, 500,000 triples in `G`, one
retract graph, Intel Xeon at 2.10 GHz, 4 cores, .NET 10, medians of five in
one process. Not BenchmarkDotNet.

| Full scan, per base quad | 1,000 retracted | 50,000 | 250,000 | Memory a scan |
|---|---:|---:|---:|---|
| `G` alone | 20 ns | 20 ns | 20 ns | |
| Merge | 21 ns | 29 ns | 40 ns | not measured |
| Lookup per quad | 216 ns | 217 ns | 200 ns | 544 bytes |
| A hash set of the retract graph | 48 ns | 73 ns | 158 ns | 128 KiB to 22 MiB |

| One subject, 10 quads | |
|---|---:|
| `G` alone | 0.7–0.9 µs |
| Merge | 1.4–1.5 µs |
| Lookup | 2.9–3.2 µs |

So an indexed lookup per quad is not enough on a scan: it costs ten times the
scan. That is why point 6 asks for an order.

## Alternatives considered

- **`(S_g ∪ D) ∖ R`**, retract last. A retract graph would then also hide
  what the change itself adds. It also differs from the commit the change
  becomes, which retracts and then asserts.
- **The view as one graph**, with the rest of the dataset gone. Simpler, and
  it loses `GRAPH`, and every pattern that joins `G` with a graph the change
  does not touch. `FROM <g>` over the view gives it.
- **Load the change graphs into a `QuadDelta`** and use `QuadOverlay`. No new
  type. Rejected for memory, which grows with the change, and because
  `QuadDelta` rightly refuses an overlap.
- **Lookup only, no order contract.** Less API. Rejected on the measurement.
- **Rewrite the query.** Serves queries only, and not paths.
- **Translate handles**, so that inputs may come from different datasets.
  Each quad would be externalised and looked up again, on the hottest path.
  Blank nodes would still have no answer. A change from elsewhere is loaded
  into graphs first.
- **Commit the change, and read before it with an as-of read.** No new read
  path, but everyone else reads the proposal as fact meanwhile.

## Consequences

- **A proposed change can be queried, validated and serialised before it is
  made**, by code that does not know it is reading a proposal.
- **Nothing detects that a base has moved.** The overlay on today's head
  applies the change as written. Whether it still means what its author meant
  is the application's question. Reading it on the position it was written
  against (point 3) is how to compare.
- **The change graphs are ordinary graphs.** Everybody who reads them sees
  them in an ordinary read, the feed carries them, and removing one is a
  commit.
- **A scan with many change graphs costs a cursor each.** Hundreds of small
  ones are better merged into one by an update.
- **A new graph can be layered** by staging its name (ADR 0058's
  `DatasetView.Stage`).
- **Branching is not blocked, and not begun.** A branch needs a log of its own
  positions and identities. What carries over is the law, the `GRAPH`
  behaviour and the cost.
- **What must change with the code,** none of it here: specification §6, a
  rule beside R4; `docs/spec/rdf-model.md`; the public API baselines of
  `Varve.Rdf` and `Varve.Store`; the benchmark and its README; the source
  table in `tests/QuadSourceContract.cs`'s users.

## Checks

- **Checked against the accepted ADRs** (0001–0255), the unaccepted
  0256–0258, and the proposals #468 and #469. Touches:
  - **0012, 0044, 0098**: blank node identity, unchanged.
  - **0017**: the same law and layer. A validator still reads only the
    pending overlay and its delta; nothing here is on the commit path.
  - **0022**: handles are opaque; the denial rule extended over several
    inputs.
  - **0041, 0138, 0177**: one order per pattern shape, at any position.
  - **0049**: estimates.
  - **0052, 0095**: the caller owns every pin.
  - **0057, 0058**: how a change is made, and a name staged.
  - **0107, 0235**: scopes wrap the inputs.
  - **0195, 0198**: no closure over an overlay; `?g` binds the real graph.
  - **0251**: "graph view" already names a Web UI component, so this is a
    graph overlay.
  - **0257 (#480)**: a pulled replica has its source's ids, but is another
    open dataset, so point 4 refuses to mix the two.
  - **#468, #469**: their restrictions are inside (point 8), as their rows are
    computed from what was committed.

  No conflict.
- **Hard constraints.** Managed code, no dependency, no reflection, nothing
  specific to a host. The merge is `[HotPath]`.
- **Layer ownership.** `Varve.Rdf` (1): the overlay and both optional
  contracts. `Varve.Store` (4): its views implement them.
- **Analyzer rule.** None new. `VARVE0003` checks the merge. The handle space
  is a check at run time, because an analyzer cannot see it.
- **Tests, with the code:**
  - for generated histories and changes, the overlay equals the dataset after
    the change is committed, for every pattern and graph mode, by merge and
    by lookup;
  - the same with every input at a generated position;
  - for a generated scope, the overlay over scoped inputs equals the overlay
    over the sub-dataset the caller reads;
  - `tests/QuadSourceContract.cs`, with a term only the latest input knows;
  - blank nodes: one carried by an update is removed, one from a file is not;
  - inputs from two datasets, and one graph layered twice, are refused;
  - an estimate that says exact equals the count;
  - a source that names an order returns it;
  - zero bytes per quad, and a BenchmarkDotNet row for both paths.
- **Open questions owned.** None.
