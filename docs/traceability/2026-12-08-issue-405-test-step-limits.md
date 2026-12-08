# Every test step has a limit and names what it was running (#405)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompts are verbatim
> in the record for #358, which is step 1 of the same session:
> [2026-12-08-issue-358-landed-descriptor-closed.md](2026-12-08-issue-358-landed-descriptor-closed.md).
> The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#405](https://github.com/Hafeok/Varve/issues/405), completed. Follows [#410](https://github.com/Hafeok/Varve/pull/410), its first slice, and [#399](https://github.com/Hafeok/Varve/issues/399), the stall that showed it |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code 2.1.339, a cloud session. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). |
| **Session identifier** | `session_01NbWSYRovpUc3cXpLN5AL6Y` |
| **Branch** | `claude/test-step-limits-405`, from `claude/release-sbom-merge-333` at 58c3e6ca, so it carries #432's and #433's commits until they land. First recorded here as "from `main`", which was wrong (corrected 2026-12-08) |
| **ADRs** | ADR 0007 amended 2026-12-08, filed unaccepted: `HangDumpForEveryTestProject`, to supersede `HangDumpForTheStoreTests` once accepted |

## The prompts

Step 3 of the session prompt:

> Step 3 — #405: every test step has a limit and names what it was running
> Post your plan on #405 before building. It answers:
>
> 1. Every test step in every workflow and in `eng/ci.cs`, with its slowest green run since 2026-11-26 (after #399's fix landed) and its median, from `eng/test-durations.cs` and the hosted runs. Leave out runs that drew #399.
> 2. The limit for each: three times the slowest green run, rounded up to five minutes, with the number and the run it came from. The `Varve.Inference` step's 45 minutes drops to this rule.
> 3. `eng/ci.cs`: it stops a test process at its limit, fails the job, and names the project and the test that was running. Say how it knows the test.
> 4. Hang dumps: reference `Microsoft.Testing.Extensions.HangDump` in each test project, and pass `--hangdump` with a timeout below the step's limit, in `eng/ci.cs` and in each workflow step. Check the register entry under ADR 0007 covers every test project and not only the store suite. If it does not, the plan proposes the amendment to ADR 0007 and the register entry's new scope, and waits.
> 5. Where a dump goes: uploaded as a workflow artifact on failure, never committed.
> 6. Long property tests: whether a CsCheck property can be given a time limit so a hang fails with its seed. If CsCheck cannot, say so; do not add a wall-clock discard of slow samples.
>
> Fixtures: a test that sleeps past a short limit, in a test project made for the fixture, fails the job within the limit and names the test; a dump is produced.

and the maintainer's answers:

> #405
> 6. The limits: three times the slowest green run, rounded up to 5
>    minutes, with a floor of 10 minutes for any step. The store steps
>    may rise to 20 and 25.
> 7. ADR 0007: file the amendment covering every test project,
>    unaccepted. Move the hang-dump package to 2.5.1 if it passes the
>    48-hour rule, with the register entry updated.
> 8. "Slow, not stalled": the message lists the slowest tests that
>    finished, from whatever the run reported.
> 9. CsCheck: no discard of slow samples. For the properties that run
>    longer than a minute, have each choose its seed, print it once at
>    its start, and pass it in, so a hang's output names the seed. List
>    which properties got this.

The plan, with every step's durations and limit:
[#405, comment 7514202420](https://github.com/Hafeok/Varve/issues/405#issuecomment-7514202420).

## The report

The pull request's description is the report. In short:

- **Limits.** Every test step in `ci.yml`, `publish.yml`, `nightly.yml`,
  `release-gate.yml`, `azure-objects.yml`, `azure-objects-faults.yml` and
  `entra-obo.yml` takes three times its slowest green run since
  2026-11-26, rounded up to 5 minutes, never under 10. `Test Varve.Inference`
  goes from 45 to 10; the store steps to 20 and 25. Steps with no green
  run keep their limit (`azure-objects-faults`) or take the same project's
  (`entra-obo`).
- **`eng/ci.cs`.** Each test job runs under a limit and a hang dump below
  it. A dump fails the job naming the tests in flight, from the hang log;
  the limit without a dump kills the process tree and says the run was
  slow, not stalled, with the slowest tests that finished.
- **Hang dumps.** Every test project references
  `Microsoft.Testing.Extensions.HangDump`, now 2.5.1 (published
  2026-10-07). Dumps are uploaded on failure as `hang-dumps-…`, kept 7
  days, and left out of the test-results artifacts.
- **Seeds.** CsCheck's `seed:` fixes only the first sample, so the long
  properties choose a seed, print it once and draw every sample's seed
  from it: Varve.Inference.Store.Tests' `ProjectionPropertyTests` and
  Varve.Inference.Tests' `IncrementalEqualsFromScratchTests`.
- **Fixture.** `test-limit-fixtures` runs `tests/fixtures/test-limits`:
  a sleeping test is dumped and named in about 25 s under a 90-second
  limit, and crawling tests are stopped at 30 s and called slow.
- **The 48-hour rule** is not written anywhere in the repository; 2.5.1
  is two months old, so it passes it as stated.
