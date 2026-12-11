# A dataset that failed to open stays failed while its open is tried again

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim
> where it is quoted. The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#404](https://github.com/Hafeok/Varve/issues/404) |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session (claude.ai/code), not the maintainer's delegate (ADR 0239) |
| **Model** | not written by the tool: its environment does not put a model identifier in a file pushed to a repository. The session gave it in its chat reply, and the maintainer fills it in here |
| **Session identifier** | `session_01NbWSYShh3XyxMHBQtApVnR` |
| **Branch** | `claude/failed-not-closed-404`, from `main` at 2b54362a |
| **ADRs** | none; the first-open window, (c) below, is its own pull request with an amendment |

## The prompt

> `ManagementTests.A_declared_dataset_is_served_after_a_restart_and_one_that_fails_to_open_is_listed_failed`
> expects "failed" and now and then gets "closed" (ManagementTests.cs:233).
> Seen on `main` at 693c328a on 2026-11-24 and on #415 on 2026-12-08.
>
> 1. Find the cause before changing anything. Reproduce it with the
>    `repeat` job under load on Linux and Windows, and post what you find
>    on #404: what lists the dataset, what marks it failed, and which
>    runs first.
> 2. Say whether an operator can see "closed" for a dataset that failed
>    to open. If so it is a product defect and the fix is in the server.
>    If only the test can see it, say why, with the code.
> 3. Say whether #393 (a follower opens at the last whole record) bears
>    on it.
> 4. No sleep, retry or poll is added to the test to get past it.
> 5. A pull request of its own, branch `claude/failed-not-closed-404`,
>    with a test that fails on the old code without relying on timing.
> Post the plan on #404 before changing product code.

The maintainer's answer to the plan, recorded on #404:

> The findings on #404 are accepted. (a) and (b): go, on
> `claude/failed-not-closed-404`, as you planned.
>
> (c): fix the first-open window in a second pull request, straight
> after, on a branch of its own.

## The report

- **Cause.** Every round of the fleet's loop tries a failed dataset again.
  For a file dataset, `SwitchAsync` released the entry first
  (`Entry.ReleaseAsync`: `State = Closed`, `Reason = null`), then tried the
  open, which failed again. A list during the attempt read `closed`.
- **An operator saw it.** `GET /manage/datasets` listed `closed` with no
  reason, and `/health/ready` answered `200 ready` while the instance's only
  dataset could not open.
- **#393** does not bear on it: it changes only how a follower opens its log.
- **Reproduced on `main` at `953331a7`**, under load: 1 in 300 on
  `ubuntu-latest`, 0 in 300 on `windows-latest`, 1 in 200 in the session's
  container.
- **The fix.** An entry that holds nothing, as a failed open leaves it, is
  tried again as it is, and stays `Failed` with its reason. An entry that
  holds its dataset or lease is released first, as before.
- **The test** holds the retry at its attempt by a signal (the `Opening` seam
  on `OpenDatasets`) and reads the list and readiness. It fails on the old
  code 3 runs of 3, and passes 3 of 3 with the fix.
- The gate's figures are in the pull request.
