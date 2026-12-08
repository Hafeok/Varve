# Session, 2026-12-08: the release and CI gates hold up

Developed with AI assistance under human review. The full records, with the
prompts and the maintainer's answers verbatim, are:
- [`2026-12-08-issue-358-landed-descriptor-closed.md`](../traceability/2026-12-08-issue-358-landed-descriptor-closed.md);
- [`2026-12-08-issue-333-release-sbom-merge.md`](../traceability/2026-12-08-issue-333-release-sbom-merge.md);
- [`2026-12-08-issue-405-test-step-limits.md`](../traceability/2026-12-08-issue-405-test-step-limits.md).

A cloud session, not the maintainer's delegate (ADR 0239 point 1). It filed
its decisions unaccepted and posted its heads. It approved, landed, tagged
and accepted nothing. No pull request carries a release descriptor, and none
touches `eng/land.cs`, `eng/agent-review.cs` or `eng/lib/Approvals.cs`.

## Pull requests

| PR | What | Completes |
|---|---|---|
| [#432](https://github.com/Hafeok/Varve/pull/432), `claude/landed-descriptor-closed-358` | A descriptor `main` holds is closed, tagged or not; `eng/release.cs --proposed`; nothing in the gate reads a tag; ADR 0102 amended | #358 |
| [#433](https://github.com/Hafeok/Varve/pull/433), `claude/release-sbom-merge-333` | `eng/release-sbom.cs`: a proposed descriptor's SBOMs regenerated and checked against the merge with `main`, in `eng/ci.cs` and `ci.yml`; `--skip-image` | #333 |
| [#435](https://github.com/Hafeok/Varve/pull/435), `claude/test-step-limits-405` | A limit on every test step; `eng/ci.cs` stops a test at its limit and names it; a hang dump in every test project, at 2.5.1; ADR 0007 amended; seeded long properties | #405 |

#433 was cut from #432's head, because it uses `--proposed`, and #435 from
#433's head. Until they land, #433's diff carries #432's commits, and #435's
carries both. They land in that order.

## "Proposed", before and after

| | Before | After |
|---|---|---|
| A descriptor is proposed when | no `v*` tag for its version is in the clone | the branch adds its file; the base (`main`) does not hold it |
| A descriptor `main` holds, untagged | proposed: a branch merging `main` was told to add its ADRs to it (#345 did) | closed: a branch's new ADRs go to the next release |
| An edit to a landed descriptor | refused only once tagged | refused, and so is a deletion; no exception for `eng/land.cs` |
| The same commit, with and without tags fetched | could be judged differently | judged the same; nothing in the gate reads a tag |
| Where it is defined | a tag test repeated in `eng/release.cs`, `ci.yml` and `publish.yml` | once, behind `dotnet run eng/release.cs -- --proposed [--base] [--release]`; #333's script asks it |

The ruling is ADR 0102's amendment of 2026-12-08, `ADescriptorMainHoldsIsClosed`,
filed unaccepted.

## Cutting the tag at landing (#429)

The prompt asked whether the tag can be cut in the landing itself, so a
landed descriptor never sits untagged. The answer, posted on #358, is yes,
with a change to how one ruling is met:
- `release.yml`'s `cut` would accept the green gates of the
  `land/release-<version>` run for the identical sha, instead of running
  them again.
- ADR 0102's `EveryGateRunsAtTheCommitUnderRelease` holds in substance,
  since the `land/` run runs every gate at that commit. As written, though,
  it needs a dated amendment saying that run meets it.
- The release gate's freshness needs a bound, or a re-check.
- The gates App still tags, and `publish.yml` still runs every gate on the
  tag.
- `PublishedBytesAreTestedBytes` and `TagPublishesOnlyThroughGate` are the
  analyzers repository's rulings. The maintainer said to disregard them here.

preview.23 is the case: landed 2026-11-26 at 12:48, tagged 2026-11-27 at
09:55, 21 hours with the identical sha already green. **The maintainer
ruled it is not built here**; it is #429.

## Test-step limits, before and after

The rule: three times the slowest green run since 2026-11-26, rounded up to 5
minutes, never under 10; the store steps 20 and 25. The full table is on #405.

| | Before | After |
|---|---|---|
| Test steps with a limit, `ci.yml` / `publish.yml` | 3 / 2 | every one |
| `Test Varve.Inference` | 45 | 10 |
| `Test Varve.Store`, ubuntu / windows | 12 / 20 | 20 / 25 |
| `pipeline (devcontainer)` job | 210 | 115 |
| `build` job, ubuntu / windows | none | 65 / 85 |
| nightly store, full depth | 150 | 80 / 115 |
| nightly long properties, per project | 300 | 10 to 145; 300 for Varve.Inference.Tests, which has no green run |
| `eng/ci.cs`, every test job | waited for ever | 20 (`test-store`) or 10 |
| Projects that can take a hang dump | 1 (`Varve.Store.Tests`) | all 37 |

## Issues

- **Closed by the pull requests:** #358, #333, #405.
- **Opened:**
  - #429, cutting the tag at landing (above);
  - #431, `api-freeze` reads a landed, untagged descriptor as proposed and should use #358's definition. It was found while building #358, and is outside its scope.
  - #436, every `pull_request_target` run of `agent-review.yml` has ended in `startup_failure` since 2026-12-07, on every branch. Found while reading the hosted results. The cause is outside the workflow file, and this session cannot read the Actions settings.
- **Deferred, already open:** #408. A closure's work is unbounded. It is why `nightly.yml`'s long run of `Varve.Inference.Tests` has never finished green, and why its limit stays at 300 minutes. With this change, that run now names the property and the seed when it stalls.

## Found

- **CsCheck's `seed:` fixes only the first sample.** A hang therefore named no seed. The long properties now draw every sample's seed from one printed seed (#405).
- **The 48-hour rule for a package version is not written anywhere in the repository.** HangDump 2.5.1 was published 2026-10-07, so it passes the rule as the prompt states it.
- **`entra-obo` and `azure-objects-faults` have no green run** since 2026-11-26. Their limits are not measured.
- **Hosted results.** #432, #433 and #435 were green on their first heads: CI and the Publish dry run succeeded, and no check run failed. On #435, `pipeline (devcontainer)` ran `test-limit-fixtures` in 56 s and named `Stall.SleepsPastTheLimit`. Its `test-store` ran in 270 s, under its 20-minute limit.
- **Locally, `eng/ci.cs` checked the branch, not its merge with `main`.** This is #308's stale descriptor, which #333 now catches.

## Questions for the maintainer

None open. Each pull request's ruling is filed unaccepted, for him to accept:
- ADR 0102's amendment, `ADescriptorMainHoldsIsClosed`;
- ADR 0007's amendment, `HangDumpForEveryTestProject`.
