# The target framework ADR, and the plan for the move to .NET 11

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim. The
> transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#427](https://github.com/Hafeok/Varve/issues/427) (opened, the work log; linked from [#15](https://github.com/Hafeok/Varve/issues/15)); opened [#428](https://github.com/Hafeok/Varve/issues/428) (ruling 6's nightly job) |
| **Pull request** | the ADR's, docs only, from `claude/clever-mayer-45y0bj` |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code, a cloud session started from the desktop app |
| **Model** | `claude-opus-5-5`, configured and last served, from the session's own metadata |
| **Session identifier** | `session_01NbWSYS7eRQ5L1FqaVeKrJy` |
| **Branch** | `claude/clever-mayer-45y0bj`, from `main` at 953331a |
| **ADRs** | [0255](../adr/0255-the-latest-generally-available-dotnet-and-csharp.md) (filed unaccepted, accepted 2026-12-15); [0008](../adr/0008-target-framework-and-language.md) (superseded in part, by 0255) |
| **Plan** | [#427, comment of 2026-12-08](https://github.com/Hafeok/Varve/issues/427#issuecomment-7515681145) |

## The prompt

The maintainer attached his proposal, `varve-adr-latest-ga-dotnet.md`
(2026-11-20); it is filed as ADR 0255, its text unchanged, with a number,
a status, links and a section "How it is filed" added. The prompt and its
addendum, as pasted:

> @"varve-adr-latest-ga-dotnet.md" Session prompt: Varve moves to .NET 11, under a new target framework ADR
> Paste into a fresh session on `Hafeok/varve`, with `varve-adr-latest-ga-dotnet.md` attached. Read `AGENTS.md` first and follow it in full. Then read ADR 0008 (the target framework policy), ADR 0224 (the dependency register), #287 (the publish-age rule), and `tests/Varve.Benchmarks/README.md`.
> If the ADR proposal is not attached, stop and say so. Do not rebuild it from this prompt.
> What this is
> The maintainer has ruled that Varve runs on the latest .NET and C# that is generally available. .NET 11 went GA on 2026-11-10 with C# 15. Varve is on .NET 10 (SDK `10.0.404`, `net10.0`).
> The attached proposal supersedes ADR 0008. This session files it and makes the first move under it. Open one issue for the work, linked from #15.
> Two pull requests, in this order:
>
> 1. The ADR and the move to `net11.0`, with Runtime Async off.
> 2. Runtime Async, measured, then on or off by the numbers.
>
> Step 1 — the ADR and the move
> The ADR
>
> * File the proposal as an ADR at the next free number, with its seven rulings as a decision set, unaccepted. Mark ADR 0008 superseded in the ADR index.
> * Keep the "Open point" on ruling 5 in the text. It is the maintainer's to close.
> * Cite the rulings from what implements them: `Directory.Build.props` and `global.json` are not code, so say in the plan where each citation goes. The pull request is then red on `CS0618` until he accepts; say on it whether that is the only failure.
>
> The move
>
> * `global.json` to the current .NET 11 SDK, `rollForward: latestPatch`. `Directory.Build.props` to `net11.0`. Every `eng/` program, the samples, the CI images and the container base images with it.
> * `Varve.Analyzers` stays on `netstandard2.0`. Move its Roslyn version only if the new compiler requires it, and say so.
> * Set Runtime Async explicitly off in `Directory.Build.props`, whatever the default is, so its state is visible in one place. Step 2 changes that line.
> * Change no code to use a new language or library feature. No unions, no collection expression arguments, no Zstandard, no new APIs. Code changes only where the new compiler or runtime requires one, and each is listed in the pull request with the reason.
> * The public API baseline does not change. If it does, stop and say why.
> * The required .NET is stated in the README's first lines and in each package description, read from one place (ruling 5, and the maintainer's ruling of 2026-11-19: a user must never expect one thing and get another).
>
> The gate (ruling 3 of the ADR)
>
> * Every W3C suite and every existing gate passes, unchanged.
> * The three hosts run: embedded, server, browser. The trimmed and Native AOT builds have no new warning.
> * The benchmark mix before and after, on the same runner, with the noise stated. A regression beyond it is a finding, not something to tune away here.
> * Every breaking change Microsoft lists for .NET 11, ASP.NET Core 11, the SDK and C# 15, as a table: "does not apply", or what was done, with the test that shows it. At least these need a real answer:
>    * `IHost.RunAsync`/`StopAsync` now throw when a `BackgroundService` fails (the fleet loops);
>    * `Math.Round` and the decimal and floating-point conversions are corrected (`Varve.Xsd`);
>    * `DeflateStream`/`GZipStream` write headers for an empty payload (any byte-exact format or digest);
>    * restore no longer searches the global packages folder for a higher version, and the NuGet locks directory moved (the lockfiles);
>    * OpenAPI documents default to 3.2;
>    * named mutexes on Unix default to user scope;
>    * the x64 minimum is now `x86-64-v2` (the operator guide's requirements page says so).
>
> Step 2 — Runtime Async
> Runtime Async moves suspension and resumption from compiler state machines into the runtime. It is set per project with `<Features>runtime-async=on</Features>`.
>
> * Measure the benchmark mix with it off and on, same runner, same commit: point queries and writes over HTTP at one and several clients, `INSERT DATA`, bulk load, and the commit path alone. Report throughput, p50 and p99, and allocations per operation.
> * Report the published size of the server, the CLI, the trimmed build and the browser bundle, off and on.
> * The browser host: say which runtime it uses in .NET 11, whether Runtime Async is supported there, and what the build does if it is not.
> * Ambient state: continuations skip `ExecutionContext` capture when there is none. List every `AsyncLocal` and every custom awaiter, `IValueTaskSource` and async method builder in `src/`, with a test that holds each under Runtime Async.
> * The decision is by the numbers (ruling 4). On where it is faster or equal; off where it is slower, per project if they differ. The ADR records which, with the table. If the answer is not clear, put the table on the issue and ask.
>
> Plan questions
> Post the plan on the issue and wait for the maintainer's answer before changing anything.
>
> 1. The exact SDK and runtime versions, and the ADR's number.
> 2. Every package that must move for .NET 11, with its new version, its publish date against #287's 48-hour rule, and its register entry. Say whether any is not yet available for `net11.0`.
> 3. The CI and base images: which entries in `.github/ci-images.yaml` change, and whether any image must be mirrored by the maintainer first. No Docker Hub pulls.
> 4. The breaking-change table, as far as it can be filled before building.
> 5. The browser host's runtime in .NET 11, and whether the trimmed and AOT hosts build today on the new SDK with no change.
> 6. Whether the DD analyzers package and `Varve.Analyzers` load in the new compiler unchanged.
> 7. Open pull requests: this change touches every lockfile, so every open branch will conflict with it. List the open pull requests and propose the order: which land before the move, and which merge `main` after it.
> 8. Which release carries the move, and whether step 2 shares it.
> 9. The benchmark runner: which one, its noise from three repeated runs on .NET 10, and what difference you will call real.
>
> Not in this work
>
> * Multi-targeting. The packages target `net11.0` only (ruling 5).
> * Any use of new language or library features. Each is its own issue if worth doing.
> * The published benchmark run against Oxigraph (#381).
>
> How this lands
>
> * Issues are the work log. Comment on #15 when you start, with the new issue's number. Decisions, questions and blockers go on the issue when they arise. Work you find and don't do becomes its own issue at once.
> * You are a cloud session, not the maintainer's delegate (ADR 0239). File every decision unaccepted. Never write `accepted-by` on a decision set, and never land.
> * Never write the approval line, for any hash, anywhere, including in a report. Report a head as "head `<sha>`", with its hosted result after reading every failed job.
> * Descriptions and trailers. Each description carries one `Completes:` line, and the completing commit a `Closes #N` trailer. No closing keyword in a description.
> * The descriptor is format 2, at the next free preview number when it lands, with `accepted-by: mailto:emil@okkels-klein.dk`. Write its digests with `eng/release.cs --sbom` on the merge with `main`, and again whenever `main` moves. Never edit a descriptor that `main` already holds (#358).
> * The ADR's status line reads "Accepted — filed unaccepted by …".
> * Commits: as `Claude (Emil) <claude+emil@okkels-klein.dk>`, signed with the agent key. Never `git commit -s`. The co-author trailer is exactly `Co-Authored-By: Claude <noreply@anthropic.com>`; no commit message names a model.
> * Branches: `claude/dotnet-11-<issue>` and `claude/runtime-async-<issue>`. If a push is refused, say so on the issue with the exact refusal and do not try another route.
> * Lockfiles are regenerated with `dotnet run eng/lockfiles.cs`, never by hand.
> * When `main` moves, merge it in. Never rebase a pushed branch, and never force-push.
> * No suppression or downgrade of DD or VARVE rules, and none of the trimming or AOT analyzers. Never weaken a gate to make a test pass. A new warning from the .NET 11 analyzers is fixed or is a finding on the issue.
>
> Close-out
> `docs/sessions/2026-11-<name>.md` and a `docs/traceability/` record per pull request: the pull requests, the ADR's number, the versions before and after, the breaking-change table, every code change the move forced, the benchmark and size tables for the move and for Runtime Async, the Runtime Async decision per project, and anything deferred as a linked issue. Update README Status and requirements, `AGENTS.md`, `docs/roadmap.md`, `eng/status.cs` and the changelog. Addendum to the .NET 11 move prompt (2026-12-08)
> Paste this below `varve-claude-code-dotnet-11-move.md`, with `varve-adr-latest-ga-dotnet.md` attached. Where they differ, this addendum wins.
> The plan and the ADR only, for now
> This session posts its plan and files the ADR, and builds nothing else until the maintainer says go. The move touches every lockfile and `Directory.Build.props`, so it would conflict with every open pull request. The maintainer's go is expected after `v0.1.0-preview.24` has been published.
>
> 1. Now: answer the plan questions on the issue, with the breaking-change table filled as far as can be done without pushing. You may build and test the move in a scratch worktree to fill the table and the package list; push nothing from it.
> 2. The ADR may be filed now in a pull request of its own, from `main`, docs and decision set only, with its rulings unaccepted. It changes no build setting, and the description says so.
> 3. The move itself starts only when the maintainer says go on the issue.
>
> What has changed since the prompt was written
>
> * `v0.1.0-preview.23` is published (2026-11-27). Use it as the "before" for package and size comparisons.
> * #399 is fixed (#409): `Varve.Inference.Tests` no longer stalls. Use runs from after 2026-11-26 for the benchmark baseline.
> * Inference part 2 has landed and has a readiness fix in flight (#416). The breaking change "`IHost.RunAsync`/`StopAsync` throw when a `BackgroundService` fails" now also covers the inference projection's passes and their cancellation: say what each does on .NET 11.
> * Replication tier 3 has landed (#338): the shipper runs off the sequencer. Include it in the same answer.
> * Required checks on `main` now include `learn (ubuntu-latest)` and `learn (trimmed)`. The learning track's samples build against the `Varve.*` packages and must move with the repository.
> * Test step limits exist (#410, and #405 in progress): if .NET 11 makes a step slower, say so in the plan, so the limits are not hit by the move.
> * Known intermittent tests: #254 (fixed by #374, not yet landed) and #404. A failure of either in your runs is not the move; name it and do not re-run past anything else.
> * The ADR number: check `main` and every open pull request again before filing; numbers have moved.
> * When a pull request adds or changes a required check, its description says that every open branch must merge `main` after it lands.

## The report

**This session's scope** was the addendum's points 1 and 2: the plan, and
the ADR in a pull request of its own. The move waits for the maintainer's
go on #427.

**The ADR.** 0255, the next free number after checking `main` (last 0254),
every open pull request (none adds an ADR) and every remote branch (none
holds 0255 or above). It is filed with its seven rulings as the decision set
`the-latest-generally-available-dotnet-and-csharp`, unaccepted, and its open
point on ruling 5 is kept. The index marks 0008 superseded in part: target
framework, SDK pin, when to move and multi-targeting. ADR 0008's set is left
as it is until acceptance, as 0015's was while 0138 was unaccepted. Nothing
cites the new rulings, so the pull request is not red on `CS0618`.
`eng/decision-sets.cs` passes (1,738 decisions, 1,731 accepted: the seven
are these), and a build on SDK 10.0.404 generates the ledger without a
`DDGEN` finding.

**The plan**, posted on #427, came from a scratch move on SDK 11.0.100, in a
worktree pushed nowhere, and the same run of `main` on SDK 10.0.404 on the
same machine. In short:

- every test job, `conformance`, `pack`, `sbom`, `restore`,
  `register-packages` and `api-freeze-fixtures` pass on .NET 11;
- the server, the AOT smoke and the Web UI publish with no IL, trim or AOT
  warning;
- forced changes:
  - NU1510: two `Microsoft.Extensions` references, now in the shared
    framework, leave `Varve.Protocol.Client`;
  - CS0104: a new BCL `Closure` collides with `Varve.Inference.Closure` in
    the benchmarks;
  - bunit 2.11.3 resolves .NET 11 RC packages; 2.15.2 with AngleSharp
    1.10.5 fixes it;
  - new analyzer findings: CA2016 ×54, BL0016 ×19, CA1517 ×2 and three in
    tests;
- findings put to the maintainer:
  - the plain `browser-wasm` projects do not build, because the default
    browser runtime pack is CoreCLR in .NET 11;
  - the Web UI is 81.9 kB over ADR 0205's budget, all of it runtime growth;
  - `xsd:decimal(double)` returns correctly rounded digits now;
  - the image's base moves from Ubuntu `noble` to `resolute`;
  - the benchmark runner's noise is 3–43% between three identical runs.

The full answers and the breaking-change table are on #427, not repeated
here.

**Found work, filed:** #428, ruling 6's nightly job.

**Not done here, by the addendum:** the move and Runtime Async. Their records
are written with their pull requests.
