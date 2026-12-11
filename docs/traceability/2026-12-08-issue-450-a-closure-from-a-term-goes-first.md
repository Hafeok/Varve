# A closure from a term goes before a wide pattern (#450)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The transcript itself is
> held by the maintainer.

| | |
|---|---|
| **Issues** | [#450](https://github.com/Hafeok/Varve/issues/450), completed. Filed from it: [#461](https://github.com/Hafeok/Varve/issues/461). Its sibling [#451](https://github.com/Hafeok/Varve/issues/451) is a separate pull request from the same session |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session started from a project thread. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). |
| **Session identifier** | `session_01NbWSYQ6dqoiWmdo3Xrns3X` (thread), `session_01NbWSYTB8oCNwnmMogMuA4p` (code) |
| **Branch** | `claude/project-thread-dwkwdh`, from `main` at 2b54362 |
| **ADRs** | [0048](../adr/0048-optimiser-and-evaluator-one-package-algebra-in-algebra-out.md) amended 2026-12-09, accepted 2026-12-09 |

## The prompt

The maintainer asked for a fix session on #450 and #451 after a dry run on a
real dataset found both. The session prompt was written in a design
conversation as `varve-claude-code-fix-450-451.md`; this session did not
receive the file itself, and worked from the conversation's account of it:

- #450 first; the two fixes are independent pull requests.
- Diagnose, then proceed without waiting when the fix is local to one
  package. Stop and ask if a fix needs an ADR, a public API change, a route
  or a format change.
- Cut-off Wednesday 2026-12-09 14:00 (Europe/Berlin).
- #451 is the time defect only; the paged read and commit summary are a
  separate proposal.
- Synthetic data only.

The maintainer's message that started this session: "done - now start the
session in the Trigg file in Varve session i asked for".

## The report

**Cause.** §8.3 estimated every closure as unknown, which sorts after every
known estimate. In `{ <site/7> :hasPart+ ?x . ?x a :Room }` the type pattern
(150,000 rooms) went first, and the closure ran once per room with both ends
bound: 150,000 traversals from `<site/7>` where one was needed. The answer
was right; only the order was wrong.

**Change.** A `PathPattern` with a term at one end is estimated by its first
step from that end (a triple pattern the source can estimate, ADR 0049), plus
one for the zero-length step of `*` and `?`; with terms at both ends, one
row; free at both ends, or a negated property set, still unknown. The rule,
and why a floor is the right order, is in §8.3. Only `Optimiser.Estimates`
changes. No public API, route or format.

**Measured** with #450's own generator (2,000 sites × 5 levels × 15 rooms),
`varve query`, Release, one run each on the session's container:

| Query | Before | After |
|---|---:|---:|
| `hasPart+` alone | 0.36 s (issue) | 0.40 s |
| `hasPart/hasPart` joined with `?x a e:Room` | 0.32 s (issue) | 0.39 s |
| `hasPart+` joined with `?x a e:Room` | 33 s (issue) | 0.37 s |
| `?x a e:Room` joined with `hasPart*` | — | 0.38 s |

The times are process wall times and are dominated by start-up.

**Tests.** `JoinOrderTests`: the closure is placed first for `+`, `*`, an
inverse, an alternative, and either written order; a closure free at both
ends still goes after; the answer equals the unoptimised one. The optimiser
property (§8.6) and the W3C evaluation suites (`Varve.Conformance.Tests`,
2,357 cases) pass.

**Decided after the report.** On 2026-12-09 the maintainer asked for the
§8.3 rule as a dated amendment of ADR 0048, filed unaccepted with the key
`ClosureEstimatedByItsFirstStep`, and for the misordering the floor allows
to be filed: #461, with a synthetic reproduction.
