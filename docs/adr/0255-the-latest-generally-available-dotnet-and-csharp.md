# 0255 — Varve targets the latest generally available .NET and C#

## Status

**Accepted — filed unaccepted by the session for #427, 2026-12-08** (ADR
0066), **and accepted by the maintainer on 2026-12-15** (ADR 0239). Proposed by the maintainer on 2026-11-20; the text below is his
proposal, filed as written, with its number and links added. Acceptance is
the maintainer's act on the pull request.

**Supersedes** [ADR 0008](0008-target-framework-and-language.md) as to the
target framework, the SDK pin, when Varve moves, and multi-targeting. ADR
0008's compiler settings (`Nullable`, `ImplicitUsings`, warnings as errors,
the documentation file, deterministic builds), `LangVersion latest` and its
`netstandard2.0` exception for `Varve.Analyzers` are not reversed by this ADR
and stay in force; ruling 7 restates the exception within this policy.

Records decision set
[`the-latest-generally-available-dotnet-and-csharp`](../decisions/the-latest-generally-available-dotnet-and-csharp.md).
ADR 0008's set was left as it was until this ADR was accepted: a filed,
unaccepted decision does not take an accepted ruling's place (as with 0138
over 0015). On acceptance, four of its rulings left it, replaced here. See
"How it is filed", at the end.

The open point on ruling 5 is the maintainer's to close, and is kept.

## Context

ADR 0008 and project constraint 5 say "current LTS .NET and current C#". Varve is on .NET 10 (SDK `10.0.404`, `net10.0`).

.NET 11 reached general availability on 2026-11-10 with C# 15. Three facts change the weighing behind ADR 0008:

- **Support no longer favours the LTS by much.** A standard-term release is now supported for two years and an LTS for three. .NET 10 and .NET 11 both end in November 2028.
- **The runtime now moves in ways a library cannot reach from an older target.** Runtime Async in .NET 11 is enabled per project for `net11.0` targets. Later releases will do the same with other features.
- **Varve ships its own runtime in two of its three hosts.** The server image and the CLI binaries carry the runtime; only the embedded packages depend on what the user has installed.

The maintainer's ruling: Varve runs on the latest .NET and C# that is generally available.

## Decision

1. **`TargetsLatestGenerallyAvailable`.** Every shipped project targets the latest generally available .NET. `global.json` pins that release's SDK with `rollForward: latestPatch`. The language is the C# version that ships with it. Preview language features and `EnablePreviewFeatures` are not used.
2. **`MovesWithinTheWindow`.** When a new .NET reaches general availability, an issue for the move is opened that week, and the move lands within 90 days. Until it lands, `main` stays on the previous release, and the README says which release Varve is on.
3. **`TheMoveIsGated`.** The move is one pull request and lands only when all of these hold on the new target:
   - every W3C suite and every existing gate passes, unchanged;
   - the three hosts run: embedded, server, and browser, and the trimmed and Native AOT builds have no new warning;
   - the benchmark mix shows no regression beyond the stated noise, with the numbers in the pull request;
   - every breaking change Microsoft lists for the release is named in the pull request with "does not apply" or what was done.
   A release that fails the gate is a finding on the issue, with the upstream issue linked. The window in ruling 2 then runs from the fix.
4. **`RuntimeFeaturesAreOnWhenMeasured`.** A runtime feature that is enabled per project (Runtime Async is the first) is turned on in the move, or in a follow-up, with before and after numbers from the benchmark mix. A feature that is slower on our workload stays off, and the ADR records that with the numbers.
5. **`LibraryPackagesTargetTheLatestOnly`.** The `Varve.*` packages target the latest release only. A user on an older .NET stays on the last Varve version that targeted it. The README and each package description state the required .NET in the first lines. *(See "Open point" below; this is the one ruling I would change.)*
6. **`NextReleaseIsWatched`.** From the first release candidate of the next .NET, a nightly job builds and tests `main` against it. It never gates; a failure opens an issue.
7. **`AnalyzersAreOutsideThisRule`.** `Varve.Analyzers` stays on `netstandard2.0`, as Roslyn requires. The Roslyn version it is built against is moved in the same pull request as the SDK when the new compiler needs it.

## Open point: ruling 5

"Latest only" is free today: Varve is in preview and nobody is held to a version. It starts to cost at 1.0.

- **The cost.** Each November, an embedded user on the LTS loses Varve updates, including security fixes, while their runtime has two years of support left. The server and CLI are unaffected, since they carry their runtime.
- **The alternative.** Packages also target the current LTS while it is not the latest (`net10.0;net11.0` until .NET 12). The repository, the hosts and the language are still the latest. It doubles the test matrix and the package contents behind the SBOM digests, and the public API cannot use a language feature the older compiler target cannot consume.
- **Recommendation.** Take ruling 5 as written until 1.0, and decide the alternative as part of the 1.0 support statement, when there is a user to ask.

## Alternatives considered

- **Stay on the LTS (ADR 0008).** Simplest matrix. Rejected: it defers runtime gains by up to two years for one extra year of support that the standard-term release now nearly matches.
- **LTS as the floor, latest as a test leg only.** Finds breaks early but ships none of the gain.
- **Track previews.** Rejected: a preview is not supported, and the browser and AOT hosts are where previews break first.

## Consequences

- A move every November, about two to four weeks of one session, with a release of its own.
- Varve will be on a standard-term release every other year. Its support ends 24 months after release, so ruling 2's window is what keeps Varve from sitting on an unsupported runtime.
- The browser host becomes the usual blocker: it is the last host to get runtime changes. Ruling 3 keeps the move honest about it.
- Performance claims in the README name the .NET release they were measured on.

## What else must change

- Project constraint 5 ("Current LTS .NET and current C#") is reworded to this ADR.
- ADR 0008 is marked superseded in the ADR index.
- `AGENTS.md`, the README's requirements, the operator guide's install page and the learning track's "what you need" name the release from one place, not by hand.
- `.github/ci-images.yaml`, the container base images, `global.json`, `Directory.Build.props`, the lockfiles and the dependency register move in the pull request of each move.

## Not decided here

The move to .NET 11 itself. It is the first use of this ADR: one issue, one session, gated by ruling 3, with Runtime Async measured under ruling 4.

## How it is filed

*Added by the filing session; not part of the maintainer's proposal.*

- **This ADR's pull request is docs only.** It changes no build setting, no
  project file and no workflow; `main` stays on .NET 10 until the move's own
  pull request (#427) lands. Of "What else must change", only the index entry
  is made here. Constraint 5's wording, `AGENTS.md`, the README, the operator
  guide and the learning track change in the move's pull request, because
  until it lands they would state a .NET that `main` is not on.
- **Nothing cites these rulings yet**, so this pull request is not red on
  `CS0618`. The move's pull request cites them, and is red on `CS0618` until
  acceptance; #427 says where each citation goes.
- **ADR 0008's rulings, at acceptance.** Its set keeps what stays in force.
  Four rulings are reversed rather than restated, and each leaves 0008's set
  when this ADR is accepted, replaced by a ruling here under its own key, as
  ADR 0031's set replaced ADR 0002's: `TargetCurrentLts` and
  `SdkPinnedLatestFeature` by `TargetsLatestGenerallyAvailable`;
  `MoveToNextLtsOnly` by `MovesWithinTheWindow`; and `NoMultiTargeting` by
  `LibraryPackagesTargetTheLatestOnly`. No code cites any of the four. The
  maintainer ruled this on #427 on 2026-12-08 (question G): ADR 0031's
  precedent, not a move under the old keys.
