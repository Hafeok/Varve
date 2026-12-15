---
set: the-latest-generally-available-dotnet-and-csharp
namespace: varve
adr: 0255
decisions:
  - key: TargetsLatestGenerallyAvailable
    statement: "Every shipped project targets the latest generally available .NET, global.json pins that release's SDK with rollForward latestPatch, the language is the C# that ships with it, and no preview language feature or EnablePreviewFeatures is used"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
  - key: MovesWithinTheWindow
    statement: "When a new .NET reaches general availability an issue for the move is opened that week and the move lands within 90 days; until it lands main stays on the previous release and the README says which release Varve is on"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
  - key: TheMoveIsGated
    statement: "The move is one pull request and lands only when every W3C suite and existing gate passes unchanged, the embedded, server and browser hosts run, the trimmed and Native AOT builds have no new warning, the benchmark mix shows no regression beyond the stated noise, and every breaking change Microsoft lists is answered in the pull request; a release that fails is a finding and the window runs from the fix"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
  - key: RuntimeFeaturesAreOnWhenMeasured
    statement: "A runtime feature enabled per project is turned on in the move or a follow-up with before and after numbers from the benchmark mix; one that is slower on Varve's workload stays off, recorded in the ADR with the numbers"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
  - key: LibraryPackagesTargetTheLatestOnly
    statement: "The Varve packages target the latest release only, a user on an older .NET stays on the last Varve version that targeted it, and the README and each package description state the required .NET in their first lines"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
  - key: NextReleaseIsWatched
    statement: "From the first release candidate of the next .NET a nightly job builds and tests main against it; it never gates, and a failure opens an issue"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
  - key: AnalyzersAreOutsideThisRule
    statement: "Varve.Analyzers stays on netstandard2.0 as Roslyn requires, and the Roslyn version it is built against moves in the same pull request as the SDK when the new compiler needs it"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-12-15T00:00:00Z
---

The rulings of [ADR 0255](../adr/0255-the-latest-generally-available-dotnet-and-csharp.md), one line each,
filed unaccepted by the session for #427 (ADR 0066) and accepted by the maintainer on 2026-12-15.

On acceptance, four rulings of ADR 0008 leave its set, each replaced here under its own key:
`TargetCurrentLts` and `SdkPinnedLatestFeature` by `TargetsLatestGenerallyAvailable`,
`MoveToNextLtsOnly` by `MovesWithinTheWindow`, and `NoMultiTargeting` by
`LibraryPackagesTargetTheLatestOnly`. ADR 0008's other rulings stay in its set.
