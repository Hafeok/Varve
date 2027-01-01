---
set: an-overlay-whose-delta-is-held-in-graphs
namespace: varve
adr: 0259
decisions:
  - key: RetractMasksTheBaseAndADeltaWins
    statement: "A layered graph is its base less every retract graph, plus every delta graph, as a set of triples; a triple in both a retract and a delta graph is shown, and the change graphs may overlap and need not be effective"
  - key: TheViewIsTheDatasetWithTheChangeMade
    statement: "A layered graph is shown under its own name, a change graph that is not layered is not shown, and every other graph is unchanged; a graph is layered at most once"
  - key: EachInputHasASourceOfItsOwn
    statement: "Each change graph is read from a quad source given with it, which may be a view of the same dataset at another position; the caller owns and disposes every view"
  - key: InputsShareOneHandleSpace
    statement: "A source may name its handle space, and an input that neither is the overlay's source nor names the same space is refused when the overlay is built, so inputs of two datasets are never joined"
  - key: RemovalIsAMergeOrALookup
    statement: "A source may name the order a match is returned in; inputs that name the same order are merged, any other is looked up quad by quad, the choice never changes an answer, and no change graph is held in memory"
  - key: OverlayEstimatesAreExactOnlyWhereNoChangeMatches
    statement: "An overlay answers its base's estimate where every change input counts exactly zero for the pattern, and otherwise base plus delta as an estimate"
  - key: RestrictionsInsideTheOverlay
    statement: "Graph and row scopes and every other restriction wrap the overlay's inputs, never the overlay, and a mapping of graphs to other graphs wraps the overlay"
  - key: AGraphOverlayIsAReadOnlyLibraryType
    statement: "The overlay is a read-only quad source in Varve.Rdf; it makes no commit, is not declared or stored, and has no HTTP surface without an ADR of its own"
---

The rulings of [ADR 0259](../adr/0259-an-overlay-whose-delta-is-held-in-graphs.md),
one line each, filed unaccepted by the session for #488 (ADR 0066); every
citation is `CS0618` until the maintainer accepts them.
