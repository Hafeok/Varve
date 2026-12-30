# A follower has no write window (#476)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The transcript itself is
> held by the maintainer.

| | |
|---|---|
| **Issues** | [#476](https://github.com/Hafeok/Varve/issues/476), completed. Filed from it: [#477](https://github.com/Hafeok/Varve/issues/477) |
| **Date** | 2026-12-30 |
| **Tool** | Claude Code, a cloud session started from a project thread. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | `claude-opus-5-6` |
| **Session identifier** | `session_01NbWSYSK2n7ovcZXYcTB6LC` |
| **Branch** | `claude/project-thread-o2w9p8`, from `main` at 4cef99c |
| **ADRs** | [0164](../adr/0164-the-tier-1-follower.md) amended, unaccepted |

## The prompt

An assessment of Varve for another project had probed a replica fed with raw
log bytes, and listed "Verify the tail before appending it" first among what
Varve should do. The maintainer answered the list with "Yes all of them". The
session was then given this, written by the project's coordinating session:

> Fix the bug in the first table row of the attached post. A probe (main
> 4cef99c) copied raw log bytes into a file replica through ISegmentStore plus
> a custom ITailingStorage. One flipped byte mid-log, in a log smaller than the
> 4 MiB write window, was not refused: the follower opened silently at position
> 119 of 201. There is no truncate, so bad bytes stay. Reproduce it in a test.
> Make a corrupt record that is not at the tail fail loudly. Keep a torn final
> record recoverable. Then open a PR following the repo's ADR and analyzer
> rules.

## The report

**Cause.** Not an oversight in the reader but an accepted allowance applied
too widely. ADR 0124 point 8 lets an open read a break as a torn batch when
later commits follow only within 4 MiB, because a power loss can leave that in
a writer's own log. A follower read with the same window.

**What was decided, for the maintainer to accept.** A follower reads with a
window of 0, on its open, its advances and its takeover. A writer's open is
unchanged, because dropping its window contradicts ADR 0124.

**What was measured.** Before the change, three of the five tests in
`FollowerDamagedLogTests` failed, each because the log opened: the 201-commit
file replica, a change at each byte of a five-commit log (the first byte tried
opened at position 0), and damage with a later commit behind it. The two about
recoverable tails passed before and after.

**What was found.** A writer's open has the same silence, and seals the
shorter head in with an abandoned trailer. That is #477, and it needs a
decision.
