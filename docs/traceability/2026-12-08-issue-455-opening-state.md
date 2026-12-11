# A dataset being opened is listed `opening`, and is not ready

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim
> where it is quoted. The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#455](https://github.com/Hafeok/Varve/issues/455), split from [#404](https://github.com/Hafeok/Varve/issues/404) |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session (claude.ai/code), not the maintainer's delegate (ADR 0239) |
| **Model** | not written by the tool: its environment does not put a model identifier in a file pushed to a repository. The session gave it in its chat reply, and the maintainer fills it in here |
| **Session identifier** | `session_01NbWSYShh3XyxMHBQtApVnR` |
| **Branch** | `claude/opening-state-404`, from `claude/failed-not-closed-404` at 3066db46 |
| **ADRs** | [ADR 0163](../adr/0163-the-management-plane.md), amended 2026-12-08, filed unaccepted: `ADatasetBeingOpenedIsListedOpening` |

## The prompt

The maintainer's answer to the findings on #404:

> (c): fix the first-open window in a second pull request, straight
> after, on a branch of its own:
>
> 1. A new `opening` state in `DatasetState`, listed as such, and counted
>    by readiness as not ready with a reason. Not `closed` with a reason.
> 2. Say which ADR owns the dataset states, and file a dated amendment
>    there, unaccepted, cited from the code.
> 3. Say what a warm standby following another writer is listed as, and
>    show it is not `opening`. Say what a dataset waiting on a held lease
>    is listed as after its first attempt fails.
> 4. The `Varve.Protocol` baseline diff in the description, and what the
>    typed client and the Web UI do with a state they did not know.
> 5. A test that holds the first open on a signal and reads the list and
>    readiness, failing on `main`.

## The report

- **The owner.** ADR 0163 (the management plane) owns the listed states,
  through `StateIsAResource` and `ReadinessIsEveryDatasetOpenAndWithinLag`.
  ADR 0113 point 2 already names `opening` among the states that are not
  ready. The amendment is dated 2026-12-08 and filed unaccepted; the
  citation is on `OpenDatasets`.
- **The state.** `DatasetState.Opening = 3`. An entry that is `Closed` and
  holds nothing becomes `Opening`, with a reason, when this instance starts
  to open it as a writer or a standby. A file dataset's reason names the
  lease wait (ADR 0116). A dataset that failed stays `Failed` while its open
  is tried again (#447).
- **Readiness** lists it `opening`, with its reason, and is not ready.
- **A warm standby** is `opening` only during its own first open, then
  `open` with role `standby` while it follows; a test shows both.
- **A held lease.** After its first attempt fails the dataset is `failed`,
  with the lease in its reason, and stays so while it is tried again.
- **The typed client** keeps a state it does not know as its string. **The
  Web UI** shows an unknown state in the neutral tone, and now `opening` as
  a warning.
- **The test** holds the first open by a signal (the `Opening` seam) and
  reads the list and readiness. It fails without the fix 3 runs of 3
  (`closed`), and passes 3 of 3 with it.
