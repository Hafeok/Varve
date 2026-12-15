# Reading a large commit is linear in its size (#451)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The transcript itself is
> held by the maintainer.

| | |
|---|---|
| **Issues** | [#451](https://github.com/Hafeok/Varve/issues/451), completed for its time defect. Its sibling [#450](https://github.com/Hafeok/Varve/issues/450) is a separate pull request from the same session |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session started from a project thread. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). |
| **Session identifier** | `session_01NbWSYQ6dqoiWmdo3Xrns3X` (thread), `session_01NbWSYTB8oCNwnmMogMuA4p` (code) |
| **Branch** | `claude/project-thread-dwkwdh-451`, from `main` at 2b54362 |
| **ADRs** | none |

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

**Cause.** `Commit.TryExternalise` found a handle among the commit's
allocations by scanning them. The feed writer asks it for every term of every
quad, so writing a commit of n quads with about n fresh terms cost O(n²).
A bulk load is one commit (ADR 0081), so its first commit is exactly that
case. The read of the record itself, the filter and `QuadDelta.Create` are
linear or n log n and were not the cause.

**Change.** A commit with more than 16 allocations answers from a
`FrozenDictionary` of handle to index, built at the first lookup that needs
it (`[Memoized]`, `??=`, so DD0019 holds without a decision: two readers that
race build equal indexes). Up to 16 it still scans, which is cheaper than
building. A handle allocated twice keeps its first index, as the scan did.
No public API, route or format changes.

**Measured** with `varve feed ./d --from 0 --to 1 | wc -c` on N-Quads of one
quad per subject, each with a fresh literal, loaded with `varve load`;
Release, one run each in the session's container:

| Quads in the commit | Before | After |
|---:|---:|---:|
| 20,000 | 1.6 s | 0.43 s |
| 50,000 | 6.9 s | 0.59 s |
| 100,000 | 35.4 s | 0.88 s |
| 2,000,000 | no output after 240 s (issue) | 9.4 s, 258 MB written |

**Tests.** `BehaviourTests.a_commit_with_many_allocations_names_each_as_the_pin_does`:
a 2,000-quad commit names every handle as the pin does, from one thread and
from 16 racing to build the index. `Varve.Store.Tests` and
`Varve.Protocol.Tests` pass.

**Not changed, and still true.** The commit is still decoded whole before
its first line is written, so memory still grows with the commit's size and
the header does not arrive at once. That is the bounded read the separate
proposal (paged delta, commit summary) is for.
