---
set: target-framework-and-language
namespace: varve
adr: 0008
decisions:
  - key: LangVersionLatest
    statement: "LangVersion is latest rather than a pinned number, deterministic because the SDK is pinned"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
  - key: AnalyzersTargetNetStandard20
    statement: "Varve.Analyzers targets netstandard2.0, the one structural exception, because it must load in the compiler and in Visual Studio"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
  - key: NullableEnabled
    statement: "Nullable reference types are enabled repository-wide"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
  - key: ImplicitUsingsDisabled
    statement: "ImplicitUsings is disabled, so a file's dependencies are visible in the file"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
  - key: WarningsAreErrors
    statement: "TreatWarningsAsErrors, AnalysisLevel latest-recommended and EnforceCodeStyleInBuild are on repository-wide"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
  - key: DocumentationFileGenerated
    statement: "GenerateDocumentationFile is on for every project"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
  - key: DeterministicBuilds
    statement: "Builds are deterministic, with ContinuousIntegrationBuild under CI and EmbedUntrackedSources, so two builds of one commit produce the same bytes"
    accepted-by: mailto:emil@okkels-klein.dk
    accepted-at: 2026-09-20T00:00:00Z
---

The rulings of [ADR 0008](../adr/0008-target-framework-and-language.md) still in force, one line each. The ADR is the
narrative; this is what code cites. Acceptance is transcribed from the ADR's Status (ADR 0062).

Four rulings left this set when [ADR 0255](../adr/0255-the-latest-generally-available-dotnet-and-csharp.md)
was accepted on 2026-12-15, each replaced there under its own key, as ADR 0031's set replaced ADR 0002's:
`TargetCurrentLts` and `SdkPinnedLatestFeature` by `TargetsLatestGenerallyAvailable`, `MoveToNextLtsOnly`
by `MovesWithinTheWindow`, and `NoMultiTargeting` by `LibraryPackagesTargetTheLatestOnly`.
