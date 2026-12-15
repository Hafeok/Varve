# A literal used as a class is a shape of its own (#426)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The transcript itself is
> held by the maintainer.

| | |
|---|---|
| **Issues** | [#426](https://github.com/Hafeok/Varve/issues/426), completed |
| **Date** | 2026-12-11 |
| **Tool** | Claude Code, a cloud session started from a project thread. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). |
| **Session identifier** | `session_01NbWSYQNem4L8iLnqtCPciN` (thread), continuing `session_01NbWSYRX4JikPScFa2DSHxt`, which found the cause |
| **Branch** | `claude/project-thread-uywl74`, from `main` at 3d5ca2b |
| **ADRs** | [0193](../adr/0193-rdfs-rdf-and-d-by-rewriting.md) amended 2026-12-11, filed unaccepted and accepted 2026-12-15 |

## The prompt

#426 was filed by a cloud session reading CI for #374: the point 9 property
`Rewriting_equals_the_closure_of_each_named_graph_under_a_graph_variable`
failed once with seed `2NMPrvmQuew4`. The maintainer gave it to the inference
session: check it against the four premise-set defects fixed in #420, say
whether the seed fails on `main` and passes on #420, and if it is a different
defect, reproduce it before anything else. That session reproduced it (3 of
3 on `main` and on #420), shrank it to two triples, found the cause and
proposed a fix on the issue. On 2026-12-11 the maintainer chose "Yes, start
#426" on the question "Start the #426 entailment fix now, on a branch from
main?".

## The report

**Cause.** With `xsd:string rdfs:subClassOf rdfs:Datatype` in the TBox and
`ex:b rdf:type "x"` in the data, `ex:b rdf:type rdfs:Literal` is entailed
(GrdfD1, rdfs9, rdfs13, rdfs9), and the rewriting missed it in every scope
under RDFS and D. Point 2's probes find instances of a meta class only through
asserted `rdf:type` triples, and a literal's datatype typing is never
asserted. Point 3's shapes split the asserted triple between a generic class
(an IRI) and a literal object under a generic predicate, and neither alone
derives rdfs13's consequence.

**Change.** One more shape, `Family.LiteralClass`: a type-like triple whose
class is a literal of a recognised datatype that Σ makes a meta class, the
predicate and the datatype its parameters. It is the literal family's
condition, by datatype under RDF and RDFS and by value under D, and its table
is not folded. The probe was not widened, since that would scan the data's
type-like triples. ADR 0193 has a dated amendment, filed unaccepted, with no
ledger key.

**Tests.** In `RewritingEqualsMaterialisationTests`: the two-triple case in
the default graph, under `GRAPH <g1>` and under `GRAPH ?g`, under RDFS and D;
the same under D by value (`"1"^^xsd:int` and `xsd:decimal`); and the seed
`2NMPrvmQuew4` pinned. All ten fail on `main` at 3d5ca2b and pass with the
change. The suite (35 tests) passes in 20 runs on random seeds and with
`VARVE_LONG_PROPERTIES=1`, and no W3C entailment case in
`Varve.Conformance.Tests` fails.
