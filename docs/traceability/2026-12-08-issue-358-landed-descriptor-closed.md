# A descriptor main holds is closed, tagged or not (#358)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompts are verbatim
> below. The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#358](https://github.com/Hafeok/Varve/issues/358), completed. Filed from it: [#429](https://github.com/Hafeok/Varve/issues/429) (cutting the tag at landing) and [#431](https://github.com/Hafeok/Varve/issues/431) (`eng/api-freeze.cs` keeps its own definition of "proposed"). Related: [#345](https://github.com/Hafeok/Varve/issues/345), [#214](https://github.com/Hafeok/Varve/issues/214) |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code 2.1.339, a cloud session. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). |
| **Session identifier** | `session_01NbWSYRovpUc3cXpLN5AL6Y` |
| **Branch** | `claude/landed-descriptor-closed-358`, from `main` at 953331a7 |
| **ADRs** | [0102](../adr/0102-a-release-is-a-descriptor.md) amended 2026-12-08, unaccepted (ledger key `ADescriptorMainHoldsIsClosed`) |

## The prompts

The session prompt, of which this is step 1 (steps 2 and 3 are #333 and
#405, with records of their own):

> Session prompt: the release and CI gates hold up — a landed descriptor is closed (#358), stale digests caught locally (#333), a stalled test names itself (#405)
> Paste into a fresh session on `Hafeok/varve`. Read `AGENTS.md` first and follow it in full, then #358, #333 and #405 with every comment, ADR 0102 (release descriptors) and the `release-process` rulings it cites, ADR 0007 and the dependency register, and #410 (the first slice of #405, which added step limits).
> This replaces the prompt of 2026-11-20 for #214, #358 and #333. #214 is done (#371).
> Why
> Three defects cost the project days this month:
>
> 1. #358. While a landed descriptor's tag was uncut, the `release` gate read it as still proposed and told every branch that merged `main` to add its ADRs to it. One session did (#345), on a release then published without that line. The gate's verdict also depends on whether tags were fetched.
> 2. #333. `eng/ci.cs` passes locally with a descriptor whose digests hosted CI refuses, because it never checks them against a fresh build of the merge with `main`.
> 3. #405. A stalled test step ran silent for up to six hours and named no test. #399 did this on most branches for three days. #410 added a 45-minute limit on the `Varve.Inference` step and a job limit on `pipeline (devcontainer)`. Every other step, and `eng/ci.cs` locally, still waits for ever, and only `Varve.Store.Tests` can take a hang dump.
>
> Three pull requests, one per issue, in this order. None carries a release descriptor.
> Step 1 — #358: a descriptor on `main` is closed
> Post your plan on #358 and wait for the maintainer's answer before building. The plan answers:
>
> 1. How the gate decides "proposed" today, with file and line, and what CI's checkout fetches. Say exactly how the verdict depends on fetched tags.
> 2. The rule you propose. The ruling to implement:
>    * a descriptor that `main` holds is closed, whether or not its tag exists yet;
>    * a branch's new ADRs belong to the next release, and the gate never asks for a line to be added to a descriptor `main` already holds;
>    * a change to a descriptor `main` holds is refused, apart from what `eng/land.cs` itself writes. Say whether anything legitimate edits a landed descriptor today.
> 3. How the gate knows what `main` holds without depending on fetched tags: on a pull request, on a landing branch, on `main`, and in a local run.
> 4. Whether the tag can be cut in the landing itself, so the gap does not exist. Say what `PublishedBytesAreTestedBytes` and `TagPublishesOnlyThroughGate` rule, and whether cutting the tag at landing is consistent with them. This is a question for the maintainer, not something to build without his answer.
>
> Fixtures, at least:
>
> * a branch with a new ADR while `main` holds an untagged descriptor: passes, and is not told to edit it;
> * a branch that edits a descriptor `main` holds: refused, with the reason;
> * a branch that proposes the next descriptor: held to its basis as today;
> * the same commit judged the same with and without tags fetched.
>
> File the ruling unaccepted, as a dated amendment to ADR 0102.
> Step 2 — #333: `eng/ci.cs` checks a proposed descriptor's digests against the merge with `main`
>
> * A job in `eng/ci.cs` that, for each proposed descriptor, regenerates the SBOMs and checks them with `eng/sbom.cs --descriptor`, as `ci.yml` does.
> * Locally it runs against the merge with `main`, refusing on a conflict, so it reads what the pull request's CI will read.
> * Where Syft is missing, the job says so and fails unless told by name to skip the image. It never passes in silence.
> * Fixtures: a descriptor stale against `main` fails; one current against `main` passes.
> * Use step 1's definition of "proposed". Do not write a second one.
>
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
> These change gates
>
> * Say on each pull request which gate it changes, and whether any refusal is removed or narrowed. Step 1 narrows one: the gate stops demanding a basis line in a closed descriptor. Name the refusal that replaces it.
> * All three are for the maintainer to accept and approve himself. Do not ask his delegate to accept their rulings. If any step touches `eng/land.cs`, `eng/agent-review.cs` or `eng/lib/Approvals.cs`, say so first on the issue and wait.
> * Never weaken a gate to make a test pass. A fixture that needs a gate to be looser is a finding.
> * Required checks: if a step adds a required check to `main`'s ruleset, the description says that every open branch must merge `main` after it lands.
>
> How this lands
>
> * Issues are the work log. Comment on each issue when you start it. Decisions, questions and blockers go there when they arise. Work you find and don't do becomes its own issue at once.
> * You are a cloud session, not the maintainer's delegate (ADR 0239). File every decision unaccepted. Never write `accepted-by` on a decision set, and never land.
> * Never write the approval line, for any hash, anywhere, including in a report. Report a head as "head `<full 40-character sha>`", with its hosted result after reading every failed job.
> * Each description carries `Completes: #N` for its issue, and the completing commit `Closes #N`. No closing keyword in a description.
> * Never edit a descriptor that `main` holds, whatever a gate's message says.
> * ADR status lines read "Accepted — filed unaccepted by …".
> * Commits: as `Claude (Emil) <claude+emil@okkels-klein.dk>`, signed with the agent key. Never `git commit -s`. The co-author trailer is exactly `Co-Authored-By: Claude <noreply@anthropic.com>`; no commit message names a model.
> * Branches: one per pull request, named `claude/<what>-<issue>`. If a push to a new branch is refused, say so on the issue with the exact refusal and do not try another route.
> * No new package without a register entry and an ADR. Regenerate lockfiles with `dotnet run eng/lockfiles.cs`.
> * When `main` moves, merge it in. Never rebase a pushed branch, and never force-push.
> * No suppression or downgrade of DD or VARVE rules.
>
> Close-out
> `docs/sessions/2026-11-<name>.md` and a `docs/traceability/` record per pull request: the pull requests, issues closed, how "proposed" was decided before and after, the maintainer's answer on cutting the tag at landing, the step limits before and after, and anything deferred as a linked issue.
The maintainer's answers to the plans, relayed on 2026-12-08:

> For the release gates session (#358, #333, #405).
>
> Both plans are accepted. The maintainer's answers:
>
> #358
> 1. The rule is accepted: closed if `main`'s tree holds the descriptor,
>    proposed only if the branch adds it, defined once behind
>    `eng/release.cs --proposed`. `release.yml` passes the version being
>    cut to `ci.yml`, as you found.
> 2. The range `accepted-by` must cover: derive it without tags, from the
>    commit on `main` that added the previous descriptor's file. Verify
>    it against all 21 descriptors, as you did for the ADR sets, and
>    report any that differ. After this, nothing in the gate reads tags.
> 3. No exception for `eng/land.cs`. Nothing edits a landed descriptor,
>    and none is reserved.
> 4. Cutting the tag at landing: open it as its own issue, with what ADR
>    0102's "every gate runs at the commit under release" would need,
>    and preview.23's day between landing and tag (2026-11-26 to 27) as
>    the case. Do not build it here.
>
> #333
> 5. `--skip-image`: accepted. It prints what it skipped, and it is
>    refused when the run is in CI.
>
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
>
> The two `release-process` rulings named in the prompt are the
> analyzers repository's; disregard them, as you did.
>
> All three pull requests are the maintainer's own to accept and approve.
> Go ahead in the order #358, #333, #405.
## The report

The pull request's description is the report: how "proposed" was decided
before and after, the gates changed, the refusal narrowed and the one that
replaces it, the fixtures, and the old gate's failure on a clone with no
tags. The comments on #358 hold the plan, the answers and the verification
of the tag-free boundaries against all 21 descriptors after the records,
including a correction: the first checks ran in a shallow clone and were
run again after unshallowing it.

In short:

- **Before:** a descriptor was proposed when no `v*` tag in the clone
  named it, so the verdict depended on which tags were fetched. With none,
  `main` itself failed with 5080 problems.
- **After:** a descriptor is closed when the base's tree holds it, and
  proposed only when the branch adds it, defined once behind
  `eng/release.cs --proposed`. The previous release, the ADRs shipped
  already and `accepted-by`'s range all come from the descriptors the base
  holds. Nothing in `--check` reads a tag. `--plan` still reads them, to
  find what is pending to cut.
- **Cutting the tag at landing** was not built. The maintainer opened it as
  its own question, #429, with preview.23's day between landing (2026-11-26)
  and tag (2026-11-27) as the case.
