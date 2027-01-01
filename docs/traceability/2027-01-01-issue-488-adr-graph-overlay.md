# The graph overlay ADR

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#488](https://github.com/Hafeok/Varve/issues/488) (opened, the work log). Related: [#453](https://github.com/Hafeok/Varve/issues/453), [#468](https://github.com/Hafeok/Varve/issues/468), [#469](https://github.com/Hafeok/Varve/issues/469) |
| **Pull request** | the ADR's, docs only, from `claude/project-thread-7e6dnv` |
| **Date** | 2027-01-01 |
| **Tool** | Claude Code, a cloud session in a thread of the maintainer's project |
| **Model** | `claude-opus-5-6`, from the session's own metadata |
| **Session identifier** | `session_01NbWSYPzXyhUP1Jnrt1yHj2` |
| **Branch** | `claude/project-thread-7e6dnv`, from `main` at 4cef99c |
| **ADRs** | [0259](../adr/0259-an-overlay-whose-delta-is-held-in-graphs.md) (filed unaccepted) |

## The prompt

The maintainer asked:

> a read-only view of base plus delta graphs, minus retract graphs, in scope before dataset branching?

A coordinating session answered that it was, as a composition on the read
side, and listed five things an ADR had to settle: the order of operations,
graph names, blank nodes, pinning, and performance, where it asked for an
indexed anti-join. It offered to have the ADR drafted and checked against the
accepted ones. The maintainer answered:

> Yes please do that

## The report

**Where the ADR departs from that answer.**
- It proposed layer 3. The overlay is at layer 1, beside ADR 0017's, for that
  ADR's own reason.
- It asked for an indexed anti-join. Measured, an index lookup per quad costs
  ten times the scan it filters, so the ADR asks for a merge, with the lookup
  as the fallback.

**The prototype behind the numbers** was a throwaway console program over the
public API, not kept. It implemented the lookup in full, and the merge for one
retract graph only.

**The number** is 0259, because 0256, 0257 and 0258 are in open pull requests.

**Left to the maintainer:** acceptance of the eight rulings.
