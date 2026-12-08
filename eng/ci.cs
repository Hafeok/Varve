// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

// The pipeline. One entry point, the same jobs CI runs.
//
//   dotnet run eng/ci.cs
//   dotnet run eng/ci.cs -- --list
//   dotnet run eng/ci.cs -- --only build --only test-turtle
//   dotnet run eng/ci.cs -- --skip conformance
//   dotnet run eng/ci.cs -- --base origin/main
//   dotnet run eng/ci.cs -- --skip-image
//
// ADR 0036, and the Mind Over Machine stewardship item behind it: pipelines are
// containerised and fully executable from the local development environment.
// The point is not that a developer *can* reproduce CI — they always could, by
// reading the workflow and retyping it — but that there is one definition and
// the workflow calls it. Two descriptions of the same intent drift, and the
// drift is discovered by a red build on something that passed locally.
//
// So .github/workflows/ci.yml runs this file inside the devcontainer image, and
// a developer runs the same file in the same image. What CI adds on top is the
// coverage a single linux container cannot give: the Windows leg, the Native
// AOT publish and run, and the browser WASM build. Those stay outside, and
// ADR 0036 says why rather than pretending otherwise — milestone 3b's CR LF
// defect was visible on Windows alone, and dropping that leg to make a slogan
// true would remove the coverage that earned it.
//
// Jobs run in order and the run stops at the first failure, because everything
// after a failed build is noise. --only and --skip take a job name and may be
// repeated; --list prints the names.
//
// Every test job has a limit (#405): three times its slowest green run in the
// pipeline job since #399's fix, rounded up to 5 minutes, and never under 10.
// At the limit the test process and its children are killed, the job fails,
// and it names the project and the test that was running. Below the limit,
// the test platform's hang dump fires when no test has ended for the slowest
// run, writes a dump and a log naming the tests in flight, and stops the run.
// The limits are in TestLimits, below the jobs.
//
// --skip-image is passed to the release-sbom job alone (#333): where Syft is
// not installed, it checks a proposed descriptor's every line but the image's,
// and says so. It is refused in CI.
//
// Exit codes: 0 all jobs passed, 1 a job failed, 2 could not run.
//
// See docs/adr/0036-containerised-development.md.

using System.Diagnostics;
using System.Text;

string repositoryRoot = FindRepositoryRoot();
Directory.SetCurrentDirectory(repositoryRoot);

List<string> only = [];
List<string> skip = [];
bool list = false;
bool skipImage = false;
string? baseRef = null;

string[] arguments = args;
for (int i = 0; i < arguments.Length; i++)
{
    switch (arguments[i])
    {
        case "--list":
            list = true;
            break;
        case "--only" when i + 1 < arguments.Length:
            only.Add(arguments[++i]);
            break;
        case "--skip" when i + 1 < arguments.Length:
            skip.Add(arguments[++i]);
            break;
        case "--base" when i + 1 < arguments.Length:
            baseRef = arguments[++i];
            break;
        case "--skip-image":
            skipImage = true;
            break;
        default:
            break;
    }
}

string conformanceResults = Path.Combine(repositoryRoot, "artifacts", "conformance");
string packageOutput = Path.Combine(repositoryRoot, "artifacts", "packages");
string sbomOutput = Path.Combine(repositoryRoot, "artifacts", "sbom");

// The order is the dependency order, and it is also cheapest-first: the four
// text gates cost seconds and catch the mistakes that are easiest to make, so
// they run before anything waits on a restore.
List<(string Name, string Description, Func<int> Run)> jobs =
[
    ("register", "every package names the ADR that admits it",
        () => Run("dotnet", Args("run", "eng/dependency-register.cs", baseRef is null ? null : "--", baseRef is null ? null : "--base", baseRef))),

    // The scope check's failure path (tests/fixtures/dependency-register/README.md).
    ("register-fixture", "the register fails a samples-only package referenced from src/ and passes it in a sample",
        () => Run("dotnet", ["run", "eng/dependency-register.cs", "--", "tests/fixtures/dependency-register/failing/Directory.Packages.props"]) == 1
            ? Run("dotnet", ["run", "eng/dependency-register.cs", "--", "tests/fixtures/dependency-register/passing/Directory.Packages.props"])
            : 1),

    // ADR 0224's failure paths, one broken register per check, each copied out
    // of the repository and restored for real where it needs a restore
    // (tests/fixtures/dependency-register/README.md).
    ("register-fixtures", "the register gate fails each broken register for its own reason: unadmitted, stale, dangling, unpinned, unexempted, licence, native",
        () => Run("dotnet", ["run", "eng/dependency-register.cs", "--", "--fixtures", "tests/fixtures/dependency-register"])),

    ("licence-headers", "every .cs file carries the MPL-2.0 notice",
        () => Run("dotnet", ["run", "eng/licence-headers.cs"])),

    ("decision-sets", "every decision set file is well formed, names where it comes from, and is never accepted before it was filed",
        () => Run("dotnet", ["run", "eng/decision-sets.cs"])),

    ("banned-symbols", "every banned symbol cites the decision that bans it",
        () => Run("dotnet", ["run", "eng/banned-symbols.cs"])),

    ("issue-refs", "every commit references a tracked issue",
        () => Run("dotnet", Args("run", "eng/issue-refs.cs", baseRef is null ? null : "--", baseRef is null ? null : "--base", baseRef))),

    ("dco", "every commit is signed off by its author, or by the human responsible for its agent",
        () => Run("dotnet", Args("run", "eng/dco.cs", baseRef is null ? null : "--", baseRef is null ? null : "--base", baseRef))),

    // ADR 0241, #169: the commits a head adds over main, after e684009a, name
    // no model; the commit-msg hook rewrites or refuses when the commit is
    // made, and this is the backstop. Its failure path runs on every build.
    ("model-names", "no commit names a model; a model's identifier is allowed",
        () => Run("dotnet", Args("run", "eng/model-names.cs", baseRef is null ? null : "--", baseRef is null ? null : "--base", baseRef))),
    ("model-names-fixtures", "the model-names check refuses a name in the subject, the body or a trailer, rewrites a co-author trailer, and allows an identifier",
        () => Run("dotnet", ["run", "eng/model-names.cs", "--", "--fixtures", "tests/fixtures/model-names"])),

    // The gate's failure path, proven on every run: the failing fixture must
    // exit 1 and the passing one 0 (tests/fixtures/dco/README.md).
    ("dco-fixture", "the DCO gate fails its failing fixture and passes its passing one",
        () => Run("dotnet", ["run", "eng/dco.cs", "--", "--commits", "tests/fixtures/dco/failing.txt", "--identities", "tests/fixtures/dco/identities.json"]) == 1
            ? Run("dotnet", ["run", "eng/dco.cs", "--", "--commits", "tests/fixtures/dco/passing.txt", "--identities", "tests/fixtures/dco/identities.json"])
            : 1),

    // The format inventory against the code and its fixtures (ADR 0216,
    // docs/formats/README.md), and the gate's own failure path.
    ("formats", "the format inventory matches the version constants in the code, and every fixture under testdata/formats/ verifies",
        () => Run("dotnet", ["run", "eng/formats.cs"])),
    ("formats-fixtures", "the format gate passes and refuses its fixtures as their names say",
        () => Run("dotnet", ["run", "eng/formats.cs", "--", "--fixtures", "tests/fixtures/formats"])),

    // release.cs --sbom's rewrite: the block and the date in one edit, and
    // SBOMs created on another day refused (#248, tests/fixtures/release-sbom/README.md).
    ("release-sbom-fixtures", "release.cs --sbom rewrites a descriptor's digests and date together, and refuses SBOMs created on another day",
        () => Run("dotnet", ["run", "eng/release.cs", "--", "--sbom-fixtures", "tests/fixtures/release-sbom"])),
    // land.cs's closing-trailer checks, before a push and after main moved,
    // and its landing trains, built in a scratch repository, on every run
    // (#209, #277, tests/fixtures/land/README.md).
    ("land-fixtures", "land.cs refuses a missing or unmet Completes: line and a descriptor dated over three days before landing, reports an issue left open after landing, builds, refuses and verifies landing trains, and reads an approval only from a comment that is the approval line whole, with the full sha and never edited, as its fixtures say",
        () => Run("dotnet", ["run", "eng/land.cs", "--", "--fixtures", "tests/fixtures/land"])),

    // The release gate's refusal of stale or red evidence from main, preview and not, proven on
    // every run (ADR 0215, tests/fixtures/release-freshness/README.md).
    ("release-freshness-fixtures", "the release gate's freshness check, preview and not, passes and refuses its fixtures as their names say",
        () => Run("dotnet", ["run", "eng/release-freshness.cs", "--", "--fixtures", "tests/fixtures/release-freshness"])),

    ("required-checks", "every check ruleset 1 requires is a job that reports on pull requests",
        () => Run("dotnet", ["run", "eng/required-checks.cs"])),

    // Its failure path, as for the DCO gate (tests/fixtures/required-checks/README.md).
    ("required-checks-fixture", "the required-checks gate fails its fixture",
        () => Run("dotnet", ["run", "eng/required-checks.cs", "--", "--declaration", "tests/fixtures/required-checks/repo-standard.yaml", "--workflows", "tests/fixtures/required-checks/workflows"]) == 1 ? 0 : 1),

    ("ci-images", "every test container CI starts comes from the mirror at its listed digest, or is an allowed upstream reference",
        () => Run("dotnet", ["run", "eng/ci-images.cs"])),

    // Its failure path (tests/fixtures/ci-images/README.md).
    ("ci-images-fixture", "the CI image gate fails its fixture",
        () => Run("dotnet", ["run", "eng/ci-images.cs", "--", "--root", "tests/fixtures/ci-images"]) == 1 ? 0 : 1),

    ("agent-review-tamper", "a pull request that edits eng/agent-review.cs to always pass still fails under main's copy, and an approval is a whole, unedited comment with the full sha",
        () => Run("dotnet", ["run", "eng/agent-review-tamper.cs"])),

    ("release-pending", "a change that closes a milestone issue carries the release descriptor naming it",
        () => Run("dotnet", Args("run", "eng/release-pending.cs", baseRef is null ? null : "--", baseRef is null ? null : "--base", baseRef))),

    ("changelog", "CHANGELOG.md is the projection of releases/",
        () => Run("dotnet", ["run", "eng/changelog.cs", "--", "--check"])),

    // ADR 0102: every descriptor valid, and every proposed one resolved at the
    // commit under release; it prints how a proposed release lands.
    ("release", "every release descriptor is well formed, and a proposed one's basis resolves",
        () => Run("dotnet", Args("run", "eng/release.cs", "--", "--check", baseRef is null ? null : "--base", baseRef))),

    // README.md ships in every package; its Status section and the roadmap's
    // headings are a checked projection (ADR 0102).
    ("status", "README.md's status and docs/roadmap.md's headings match the releases, the baseline and the projects, and the object-store compatibility page is its generation",
        () => Run("dotnet", ["run", "eng/status.cs", "--", "--check"])),

    ("status-fixtures", "the status check fails each of its fixtures, for its own reason",
        () => Run("dotnet", ["run", "eng/status.cs", "--", "--fixtures", "tests/fixtures/status"])),

    // Its failure paths, proven on every run: each case must fail, and say why
    // (tests/fixtures/releases/README.md).
    ("release-fixtures", "the release validator fails each of its fixtures, for its own reason",
        () => Run("dotnet", ["run", "eng/release.cs", "--", "--fixtures", "tests/fixtures/releases"])),

    // #358: a descriptor main holds is closed, tagged or not; the verdict is
    // the same with every tag, some and none (tests/fixtures/release-closed/README.md).
    ("release-closed-fixtures", "a landed descriptor is closed whether or not its tag exists: a branch's ADRs go to the next release, an edit is refused, and tags change no verdict",
        () => Run("dotnet", ["run", "eng/release.cs", "--", "--closed-fixtures"])),

    // ADR 0225, amended 2026-11-06: a descriptor's sbom line is the generated
    // SBOM's, the Web UI bundle's asset line among them.
    ("sbom-fixtures", "the descriptor's sbom lines are held to the generated SBOMs: a matching digest passes, a differing or missing one is refused",
        () => Run("dotnet", ["run", "eng/sbom.cs", "--", "--fixtures", "tests/fixtures/sbom-descriptor"])),

    // Not a gate: the maintainer's landing helper (ADR 0088). Built here so
    // that it does not rot between landings.
    ("land", "the landing helper builds and prints its usage",
        () => Run("dotnet", ["run", "eng/land.cs", "--", "--help"])),

    // ADR 0224 point 5, amended 2026-10-28: every lockfile was written with the
    // SDK global.json pins, whose own packages (ILLink, ILCompiler) it records.
    // Before the restore, so a lockfile from another patch fails here with
    // the script that regenerates them, not with NuGet's NU1004.
    // ADR 0224 point 5, amended 2026-11-11 (#276): .NET is set up, and
    // workloads installed, only through .github/actions/setup-dotnet, from
    // the workload set of global.json's SDK, which global.json does not name.
    ("sdk-pin", "every workflow sets up .NET and installs workloads only through the composite action, and global.json names no workload set",
        () => Run("dotnet", ["run", "eng/sdk-pin.cs"])),

    // Both of its paths (tests/fixtures/sdk-pin/README.md).
    ("sdk-pin-fixtures", "the SDK pin gate fails its failing fixture and passes its passing one",
        () => Run("dotnet", ["run", "eng/sdk-pin.cs", "--", "--root", "tests/fixtures/sdk-pin/failing"]) == 1
            && Run("dotnet", ["run", "eng/sdk-pin.cs", "--", "--root", "tests/fixtures/sdk-pin/passing"]) == 0 ? 0 : 1),

    // #298: Varve.Classification.Tests was built by every job and run by none.
    ("test-projects", "every test project under tests/ is run by eng/ci.cs or a workflow",
        () => Run("dotnet", ["run", "eng/test-projects.cs"])),

    // Both of its paths (tests/fixtures/test-projects/README.md).
    ("test-projects-fixtures", "the test project gate fails its failing fixture and passes its passing one",
        () => Run("dotnet", ["run", "eng/test-projects.cs", "--", "--root", "tests/fixtures/test-projects/failing"]) == 1
            && Run("dotnet", ["run", "eng/test-projects.cs", "--", "--root", "tests/fixtures/test-projects/passing"]) == 0 ? 0 : 1),

    // ADR 0247: every relative link and anchor of every page the docs site
    // carries, as GitHub resolves them, with exemptions named in
    // eng/site/link-exemptions.txt. The site itself, with its diagrams, is
    // built by ci.yml's docs site job, which has a browser.
    ("site-links", "every link and anchor of every page the docs site carries resolves, or is exempt by name",
        () => Run("dotnet", ["run", "--project", "eng/site", "-p:RestoreLockedMode=true", "--", "check"])),

    // Both of its paths (tests/fixtures/site/README.md).
    ("site-links-fixtures", "the docs site's link gate fails its failing fixture and passes its passing one",
        () => Run("dotnet", ["run", "--project", "eng/site", "-p:RestoreLockedMode=true", "--", "check", "--root", "tests/fixtures/site/failing"]) == 1
            && Run("dotnet", ["run", "--project", "eng/site", "-p:RestoreLockedMode=true", "--", "check", "--root", "tests/fixtures/site/passing"]) == 0 ? 0 : 1),

    // ADR 0247: what a diagram's SVG may hold, proven per file, so that no
    // failing fixture passes behind another (tests/fixtures/site/README.md).
    ("site-svg-fixtures", "the docs site's SVG check fails each failing fixture on its own and passes the passing ones, Mermaid's own output among them",
        () => Directory.EnumerateFiles(Path.Combine(repositoryRoot, "tests", "fixtures", "site", "svg", "failing"), "*.svg").Order(StringComparer.Ordinal)
                .All(file => Run("dotnet", ["run", "--project", "eng/site", "-p:RestoreLockedMode=true", "--", "check-svg", file]) == 1)
            && Run("dotnet", ["run", "--project", "eng/site", "-p:RestoreLockedMode=true", "--", "check-svg", .. Directory.EnumerateFiles(Path.Combine(repositoryRoot, "tests", "fixtures", "site", "svg", "passing"), "*.svg").Order(StringComparer.Ordinal)]) == 0 ? 0 : 1),

    // ADR 0247 point 6: a page with a script is refused after it is written.
    ("site-script-fixture", "the docs site build refuses a page that holds a script",
        () => Run("dotnet", ["run", "--project", "eng/site", "-p:RestoreLockedMode=true", "--", "build", "--root", "tests/fixtures/site/script", "--out", "artifacts/site-script-fixture", "--commit", "0000000000000000000000000000000000000000"]) == 1 ? 0 : 1),

    // ADR 0248 (#129): every procedure in the operator's guide names the
    // job that runs it, or why none can; --report lists the second kind.
    ("procedures", "every procedure in the operator's guide names a job that exists, or says why no job runs it",
        () => Run("dotnet", ["run", "eng/procedures.cs", "--", "--report"])),

    // Both of its paths (tests/fixtures/procedures/README.md).
    ("procedures-fixtures", "the procedure marker gate fails its failing fixture and passes its passing one",
        () => Run("dotnet", ["run", "eng/procedures.cs", "--", "--root", "tests/fixtures/procedures/failing"]) == 1
            && Run("dotnet", ["run", "eng/procedures.cs", "--", "--root", "tests/fixtures/procedures/passing"]) == 0 ? 0 : 1),

    ("lockfiles", "every lockfile was written with global.json's SDK, before a locked restore says so less clearly",
        () => Run("dotnet", ["run", "eng/lockfiles.cs", "--", "--check"])),

    ("lockfiles-fixture", "the lockfile check fails a lockfile written with a newer SDK patch, naming the script",
        () => Run("dotnet", ["run", "eng/lockfiles.cs", "--", "--check", "--lockfiles", "tests/fixtures/lockfiles/newer-patch"]) == 1 ? 0 : 1),

    // The solution, and the projects outside it that have lockfiles: the
    // samples, the benchmarks, the smoke apps and repo-standard. Locked, as CI
    // always restores (ADR 0224), so a lockfile the change forgot fails here.
    ("restore", "restore the solution, and every project outside it with a lockfile, locked",
        RestoreEverything),

    // ADR 0227: the API freeze gate's rule, case by case, against a fixture
    // package packed here in three surfaces, with no network
    // (tests/fixtures/api-freeze/README.md). The gate itself compares with
    // nuget.org, so it is ci.yml's `api freeze` job, not a job here.
    ("api-freeze-fixtures", "the API freeze gate fails an unmarked break, passes a marked one, and from 1.0 wants a new major",
        () => Run("dotnet", ["run", "eng/api-freeze.cs", "--", "--fixtures", "tests/fixtures/api-freeze"])),

    // ADR 0224: every resolved package's licence for its scope, and no native
    // asset in a shipped closure (what eng/native-assets.cs was).
    ("register-packages", "every resolved package's licence is allowed for its scope, and no shipped closure carries a native asset",
        () => Run("dotnet", ["run", "eng/dependency-register.cs", "--", "--packages"])),

    // ADR 0225: an SBOM per artefact, from the restore, written twice and
    // required byte-identical. The binaries' are written for every RID the
    // CLI ships; the image's needs its base scanned, which publish.yml does.
    ("sbom", "an SBOM per shipped artefact, from the locked restore, byte-identical when written twice",
        Sbom),

    // #333: a proposed descriptor's sbom lines against the SBOMs of the merge
    // with main, as the pull request's CI will build them. ci.yml's build job
    // runs the same script, with Syft.
    ("release-sbom", "a proposed descriptor's sbom lines are the SBOMs generated from its merge with main, at its version and date",
        () => Run("dotnet", Args("run", "eng/release-sbom.cs", baseRef is null && !skipImage ? null : "--", baseRef is null ? null : "--base", baseRef, skipImage ? "--skip-image" : null))),

    // Its failure paths: stale against main, a conflict, Syft missing, and
    // --skip-image in CI (tests/fixtures/release-sbom-merge/README.md).
    ("release-sbom-merge-fixtures", "the release-sbom job refuses a descriptor stale against main, a conflict with main, a missing Syft and --skip-image in CI, and passes one current against main",
        () => Run("dotnet", ["run", "eng/release-sbom.cs", "--", "--fixtures"])),

    ("build", "build with warnings as errors",
        () => Run("dotnet", ["build", "Varve.slnx", "--configuration", "Release", "--no-restore"])),

    // The benchmarks are outside Varve.slnx, and not run here (ADR 0027): a
    // benchmark that gates is a flaky build. They are built, because they link
    // conformance sources and reference every package, and in 5c they broke
    // without any gate seeing it. Their own restore: dotNetRDF is theirs alone.
    ("build-benchmarks", "the benchmark project builds; it is not run",
        () => Run("dotnet", ["build", "tests/Varve.Benchmarks/Varve.Benchmarks.csproj", "--configuration", "Release"])),

    // ADR 0249 (#94): the learning track's pages quote what its samples
    // print, byte for byte, and its terms come in the order of
    // docs/learn/terms.md. --run builds each sample against src/, runs it,
    // and compares every section and the final state with expected/; it
    // then runs the static checks.
    ("learn", "the learning track: every sample runs and prints what expected/ holds, every page quotes it, no REC term before its chapter, samples reference only packable projects",
        () => Run("dotnet", ["run", "eng/learn.cs", "--", "--run"])),

    // Its failure paths (tests/fixtures/learn/README.md).
    ("learn-fixtures", "the learning track's gate fails each of its fixtures, for its own reason, and passes its passing one",
        () => Run("dotnet", ["run", "eng/learn.cs", "--", "--fixtures", "tests/fixtures/learn"])),

    // The soak judge's failure path (ADR 0215): every fixture is judged as
    // its name says, a run that misses with 1 and one it cannot judge with 2
    // (tests/fixtures/soak-judge/README.md). The soak itself runs in the
    // release gate, not here.
    ("soak-judge-fixtures", "the soak judge passes, fails and refuses its fixtures as their names say",
        () => Run("dotnet", ["run", "--project", "tests/Varve.Benchmarks/Varve.Benchmarks.csproj", "--configuration", "Release", "--no-build", "--", "--soak-judge-fixtures", "tests/fixtures/soak-judge"])),

    ("test-analyzers", "the analyzer rules and their fixtures",
        () => Test("Varve.Analyzers.Tests")),

    ("test-iri", "Varve.Iri",
        () => Test("Varve.Iri.Tests")),

    ("test-rdf", "Varve.Rdf",
        () => Test("Varve.Rdf.Tests")),

    ("test-turtle", "Varve.Turtle",
        () => Test("Varve.Turtle.Tests")),

    ("test-rdfxml", "Varve.RdfXml: the reader and writer, the round trip, allocation",
        () => Test("Varve.RdfXml.Tests")),

    ("test-jsonld", "Varve.JsonLd: toRdf, expand and fromRdf, the round trip, allocation",
        () => Test("Varve.JsonLd.Tests")),

    ("test-delta", "Varve.Delta: the chunk-boundary oracle, the round trip, version 1 read for ever",
        () => Test("Varve.Delta.Tests")),
    ("test-rec", "the REC portfolio generator: the vendored release, REC's terms, the same bytes for each seed and size",
        () => Test("Varve.Rec.Tests")),

    ("test-learn", "the learning track's data: the slice and every sample's final state conform to the pinned REC 4 shapes, and the pin holds",
        () => Test("Varve.Learn.Tests")),

    ("test-json-canonical", "Varve.Json.Canonical: RFC 8785's vectors, Node's numbers as the oracle, the writer's refusals",
        () => Test("Varve.Json.Canonical.Tests")),

    ("test-derivation", "Varve.Derivation: paths, their reverse and their anchors against a relational oracle, components and refused cycles by reachability, propagation as the least fixpoint",
        () => Test("Varve.Derivation.Tests")),

    ("test-sparql-entailment", "Varve.Sparql.Entailment: rewriting equals the forward-chained closure under RDF, RDFS and D, in the default graph, a named graph and under GRAPH ?g, the answer conditions, literals by value",
        () => Test("Varve.Sparql.Entailment.Tests")),
    ("test-inference", "Varve.Inference: the closure maintained by insertion and retraction equals the closure from scratch at every commit, for each retraction strategy",
        () => Test("Varve.Inference.Tests")),
    ("test-inference-store", "Varve.Inference.Store: every read of the projection at every position is the closure of that position, held or from scratch, under every history ceiling, and a binding past its memory limit stops",
        () => Test("Varve.Inference.Store.Tests")),

    ("test-events", "Varve.Events: rendering replayed byte for byte, the number rule, schema golden files, compatibility, the catalogue's three views, AsyncAPI 3.0, the declaration shapes' agreement with the code",
        () => Test("Varve.Events.Tests")),

    ("test-management", "Varve.Management: the vocabulary's reader and code validator, grants over a caller with templates, the plan's idempotence, TBox bindings and the graphs an apply makes dataset-public",
        () => Test("Varve.Management.Tests")),

    ("test-xsd", "Varve.Xsd, and its properties; the evaluation suites gate it too",
        () => Test("Varve.Xsd.Tests")),

    ("test-store", "Varve.Store, and the specification's section 10 properties",
        () => Test("Varve.Store.Tests")),

    ("test-sparql", "Varve.Sparql: the algebra, the parser, and the round-trip property",
        () => Test("Varve.Sparql.Tests")),

    ("test-sparql-results", "Varve.Sparql.Results: the four readers and writers, the chunk-boundary oracle over every suite result file, the round trip",
        () => Test("Varve.Sparql.Results.Tests")),

    ("test-sparql-evaluation", "Varve.Sparql.Evaluation: the optimiser and store properties, allocation, MD5, cancellation, SERVICE",
        () => Test("Varve.Sparql.Evaluation.Tests")),

    ("test-sparql-store", "Varve.Sparql.Store: SPARQL Update as one commit, and the reference-model property",
        () => Test("Varve.Sparql.Store.Tests")),

    ("test-shacl", "Varve.Shacl: ADR 0150's recursion examples and the greatest-fixpoint property, the report's determinism property, inputs and failures, a store left as it was, incremental validation against a full one at every position, the classification",
        () => Test("Varve.Shacl.Tests")),

    ("test-shacl-sparql", "Varve.Shacl.Sparql: the path differential against the evaluator, dotNetRDF as a differential oracle (ADR 0156), SPARQL constraints maintained incrementally, the refused functions",
        () => Test("Varve.Shacl.Sparql.Tests")),

    ("test-shacl-store", "Varve.Shacl.Store: a reject binding against a full-validation oracle over generated commits, the attachment's digest after the commit, ADR 0169's rules",
        () => Test("Varve.Shacl.Store.Tests")),

    ("test-classification", "Varve.Classification: the classifier against its oracle, fail-closed, the projection equal to one built from scratch, saved state read back (ADRs 0230–0233)",
        () => Test("Varve.Classification.Tests")),

    ("test-protocol", "Varve.Protocol: the endpoints over a real socket, the protocol properties",
        () => Test("Varve.Protocol.Tests")),

    ("test-protocol-client", "Varve.Protocol.Client: the token provider, FollowAsync and FollowEventsAsync resumed from every position, setup, the client's closure",
        () => Test("Varve.Protocol.Client.Tests")),

    ("test-server", "Varve.Server: configuration, anonymous mode, readiness, shutdown, and the permission matrix against an issuer in the test (ADR 0100 layer (a))",
        () => Test("Varve.Server.Tests")),

    ("test-webui", "Varve.WebUi: Blazor in no other src/ closure, the tone mapping, tokens.css generated from tokens.json, the components' markup contract (ADRs 0200, 0206)",
        () => Test("Varve.WebUi.Tests")),

    // tools/repo-standard is its own solution, outside Varve.slnx, and moves to
    // its own repository (ADR 0039). Its jobs are separate so that the move
    // deletes them rather than untangling them. The Native AOT publish and the
    // Action test are in ci.yml, beside Varve's own AOT job.
    ("repo-standard-build", "the repo-standard tool, warnings as errors",
        () => Run("dotnet", ["build", "tools/repo-standard/RepoStandard.slnx", "--configuration", "Release"])),

    ("repo-standard-test", "repo-standard: recorded exchanges, round trip, the rest",
        () => RunTest("repo-standard-test", "tools/repo-standard/tests/RepoStandard.Tests/RepoStandard.Tests.csproj",
            Path.Combine(repositoryRoot, "artifacts", "test-results", "RepoStandard.Tests"), TestLimits.For("RepoStandard.Tests"), []).ExitCode),

    // The limits' failure paths, on every run (#405,
    // tests/fixtures/test-limits/README.md): a test that stalls is dumped and
    // named, and tests that crawl past the limit are stopped and called slow.
    ("test-limit-fixtures", "a stalled test is dumped and named within its limit, and a run that crawls past its limit is stopped, called slow and not stalled, with its slowest tests named",
        TestLimitFixtures),

    ("conformance", "the W3C suites, gated by the ratchet",
        Conformance),

    ("pack", "the publish dry run, and the package metadata",
        Pack),

    // Last, and never a failure: the report reads the Release build, and
    // prints how it moved from the committed baseline (ADR 0063).
    ("decision-report", "the decision-driven report against its baseline; never gates",
        DecisionReport),
];

if (list)
{
    Console.WriteLine("Jobs, in order:");
    Console.WriteLine();

    foreach ((string name, string description, _) in jobs)
    {
        Console.WriteLine($"  {name,-16} {description}");
    }

    return 0;
}

foreach (string name in only.Concat(skip))
{
    if (!jobs.Any(job => string.Equals(job.Name, name, StringComparison.Ordinal)))
    {
        Console.Error.WriteLine($"ci: no job called '{name}'. Run with --list.");
        return 2;
    }
}

// --- run -------------------------------------------------------------------

List<(string Name, bool Passed, TimeSpan Elapsed)> results = [];
string? failedJob = null;

foreach ((string name, string description, Func<int> run) in jobs)
{
    if (only.Count > 0 && !only.Contains(name, StringComparer.Ordinal))
    {
        continue;
    }

    if (skip.Contains(name, StringComparer.Ordinal))
    {
        Console.WriteLine($"--- {name}: skipped");
        continue;
    }

    Console.WriteLine();
    Console.WriteLine($"=== {name} — {description}");
    Console.WriteLine();

    Stopwatch stopwatch = Stopwatch.StartNew();
    int exitCode = run();
    stopwatch.Stop();

    results.Add((name, exitCode == 0, stopwatch.Elapsed));

    if (exitCode != 0)
    {
        failedJob = name;
        break;
    }
}

// --- report ----------------------------------------------------------------

string summary = BuildSummary(results, failedJob);

Console.WriteLine();
Console.WriteLine(summary);

string? stepSummary = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
if (!string.IsNullOrEmpty(stepSummary))
{
    File.AppendAllText(stepSummary, summary + Environment.NewLine);
}

if (failedJob is not null)
{
    Console.Error.WriteLine();
    Console.Error.WriteLine($"FAIL: the '{failedJob}' job failed. Jobs after it did not run.");
    Console.Error.WriteLine($"      Re-run it alone with: dotnet run eng/ci.cs -- --only {failedJob}");
    return 1;
}

if (results.Count == 0)
{
    Console.Error.WriteLine("ci: no jobs ran. Check --only and --skip against --list.");
    return 2;
}

return 0;

// --- jobs ------------------------------------------------------------------

int Test(string project) =>
    RunTest($"test of {project}", $"tests/{project}/{project}.csproj",
        Path.Combine(repositoryRoot, "artifacts", "test-results", project), TestLimits.For(project), []).ExitCode;

// One test project, under its limit (#405). The results directory is emptied
// first, so a hang log in it is this run's. The run's console is read as it
// goes: a test that ended is kept with its time, and not echoed, so the log
// stays as short as it was; everything else is echoed.
//
// What it returns: the run's exit code, or 1 when it was stopped at its limit
// or its hang dump fired. Stopped says which of those happened, for a job that
// otherwise ignores the exit code.
(int ExitCode, bool Stopped) RunTest(string label, string project, string results, TestLimit limit, string[] extra)
{
    if (Directory.Exists(results))
    {
        Directory.Delete(results, recursive: true);
    }

    List<string> arguments =
    [
        "test", "--project", project, "--configuration", "Release",
        "--report-trx", "--results-directory", results,
        "--hangdump", "--hangdump-timeout", limit.HangDump,
        "--output", "detailed",
    ];

    if (!limit.FullDump)
    {
        arguments.AddRange(["--hangdump-type", "Mini"]);
    }

    arguments.AddRange(extra);

    ProcessStartInfo startInfo = new()
    {
        FileName = "dotnet",
        WorkingDirectory = repositoryRoot,
        UseShellExecute = false,
        RedirectStandardOutput = true,
    };

    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    Console.WriteLine($"$ dotnet {string.Join(' ', arguments)}");
    Console.WriteLine($"  limit {limit.Limit.TotalMinutes:0.##} min, hang dump after {limit.HangDump} with no test ending ({limit.From})");

    List<(string Name, TimeSpan Duration)> ended = [];
    System.Text.RegularExpressions.Regex endedLine = new(@"^(passed|failed|skipped) (?<name>.+) \((?<duration>[0-9hms <]+)\)$");
    bool afterEnded = false;

    using Process process = Process.Start(startInfo)
        ?? throw new InvalidOperationException("Could not start 'dotnet'.");

    process.OutputDataReceived += (_, line) =>
    {
        if (line.Data is null)
        {
            return;
        }

        System.Text.RegularExpressions.Match match = endedLine.Match(line.Data);
        if (match.Success)
        {
            lock (ended)
            {
                ended.Add((match.Groups["name"].Value, ParseDuration(match.Groups["duration"].Value)));
            }

            afterEnded = true;
            if (!line.Data.StartsWith("failed ", StringComparison.Ordinal))
            {
                return;
            }
        }
        else if (afterEnded && line.Data.StartsWith("  from ", StringComparison.Ordinal))
        {
            return;
        }
        else
        {
            afterEnded = false;
        }

        Console.WriteLine(line.Data);
    };
    process.BeginOutputReadLine();

    bool exited = process.WaitForExit(limit.Limit);
    if (!exited)
    {
        process.Kill(entireProcessTree: true);
    }

    process.WaitForExit();

    List<string> hangLogs = Directory.Exists(results)
        ? [.. Directory.EnumerateFiles(results, "*_hang.log", SearchOption.AllDirectories).Order(StringComparer.Ordinal)]
        : [];
    List<string> dumps = Directory.Exists(results)
        ? [.. Directory.EnumerateFiles(results, "*.dmp", SearchOption.AllDirectories).Order(StringComparer.Ordinal)]
        : [];

    if (hangLogs.Count > 0)
    {
        Console.Error.WriteLine($"FAIL: {label}: no test ended for {limit.HangDump}, so the hang dump stopped the run. In flight, with how long each had run:");
        foreach (string entry in hangLogs.SelectMany(File.ReadAllLines).Select(static l => l.Trim()).Where(static l => l.Length > 0).Distinct(StringComparer.Ordinal))
        {
            Console.Error.WriteLine($"      {entry}");
        }

        foreach (string dump in dumps)
        {
            Console.Error.WriteLine($"      dump: {Path.GetRelativePath(repositoryRoot, dump)}");
        }

        return (1, true);
    }

    if (!exited)
    {
        Console.Error.WriteLine($"FAIL: {label} ran past its limit of {limit.Limit.TotalMinutes:0.##} min and was stopped. No test was quiet for {limit.HangDump}, so it was slow, not stalled.");
        List<(string Name, TimeSpan Duration)> slowest;
        lock (ended)
        {
            slowest = [.. ended.OrderByDescending(static e => e.Duration).Take(10)];
        }

        if (slowest.Count == 0)
        {
            Console.Error.WriteLine("      No test had finished.");
        }
        else
        {
            Console.Error.WriteLine($"      {ended.Count} test(s) had finished; the slowest:");
            foreach ((string name, TimeSpan duration) in slowest)
            {
                Console.Error.WriteLine($"      {duration.TotalSeconds,8:F1} s  {name}");
            }
        }

        return (1, true);
    }

    return (process.ExitCode, false);
}

// The test platform's durations: "1h 02m 03s 004ms", "1m 05s 000ms", "10ms", "< 1ms".
static TimeSpan ParseDuration(string text)
{
    TimeSpan total = TimeSpan.Zero;
    foreach (System.Text.RegularExpressions.Match part in System.Text.RegularExpressions.Regex.Matches(text, @"(?<n>\d+)(?<unit>ms|h|m|s)"))
    {
        double n = double.Parse(part.Groups["n"].Value, System.Globalization.CultureInfo.InvariantCulture);
        total += part.Groups["unit"].Value switch
        {
            "h" => TimeSpan.FromHours(n),
            "m" => TimeSpan.FromMinutes(n),
            "s" => TimeSpan.FromSeconds(n),
            _ => TimeSpan.FromMilliseconds(n),
        };
    }

    return total;
}

// The fixture project, under limits of seconds so the job is quick: a stall
// must be dumped and named well inside its limit, and a crawl must be stopped
// at its limit and called slow, naming what finished. In each case no test
// process may be left running.
int TestLimitFixtures()
{
    const string project = "tests/fixtures/test-limits/Varve.TestLimits.Fixture.Tests/Varve.TestLimits.Fixture.Tests.csproj";
    string results = Path.Combine(repositoryRoot, "artifacts", "test-results", "test-limit-fixtures");

    if (Run("dotnet", ["build", project, "--configuration", "Release"]) != 0)
    {
        return 2;
    }

    bool ok = true;

    void Expect(bool condition, string what)
    {
        Console.WriteLine($"{(condition ? "ok  " : "FAIL")} {what}");
        ok &= condition;
    }

    // A stall: one test that sleeps for ten minutes, a limit of 90 seconds,
    // and a hang dump after 20.
    TextWriter error = Console.Error;
    StringWriter stallError = new();
    Console.SetError(stallError);
    Stopwatch stall = Stopwatch.StartNew();
    (int stallExit, bool stallStopped) = RunTest("the stall fixture", project, Path.Combine(results, "stall"),
        new TestLimit(TimeSpan.FromSeconds(90), "20s", "a fixture", FullDump: false), ["--filter-class", "Varve.TestLimits.Fixture.Tests.Stall"]);
    stall.Stop();
    Console.SetError(error);
    Console.Error.Write(stallError.ToString());

    Expect(stallExit != 0 && stallStopped, $"the stall failed the job (exit {stallExit})");
    Expect(stall.Elapsed < TimeSpan.FromSeconds(90), $"within its limit of 90 s ({stall.Elapsed.TotalSeconds:F0} s)");
    Expect(stallError.ToString().Contains("Varve.TestLimits.Fixture.Tests.Stall.SleepsPastTheLimit", StringComparison.Ordinal), "the failure names Stall.SleepsPastTheLimit");
    Expect(Directory.Exists(Path.Combine(results, "stall")) && Directory.EnumerateFiles(Path.Combine(results, "stall"), "*.dmp", SearchOption.AllDirectories).Any(), "a dump was written");
    Expect(!FixtureProcessRunning(), "no test process is left");

    // A crawl: ten tests of 6 to 8 seconds each, a limit of 30 seconds, and
    // a hang dump after 20, which no single test reaches.
    StringWriter slowError = new();
    Console.SetError(slowError);
    Stopwatch slow = Stopwatch.StartNew();
    (int slowExit, bool slowStopped) = RunTest("the slow fixture", project, Path.Combine(results, "slow"),
        new TestLimit(TimeSpan.FromSeconds(30), "20s", "a fixture", FullDump: false), ["--filter-class", "Varve.TestLimits.Fixture.Tests.Slow"]);
    slow.Stop();
    Console.SetError(error);
    Console.Error.Write(slowError.ToString());

    Expect(slowExit != 0 && slowStopped, $"the crawl failed the job (exit {slowExit})");
    Expect(slow.Elapsed < TimeSpan.FromSeconds(45), $"at its limit of 30 s ({slow.Elapsed.TotalSeconds:F0} s)");
    Expect(slowError.ToString().Contains("slow, not stalled", StringComparison.Ordinal), "the failure says slow, not stalled");
    Expect(System.Text.RegularExpressions.Regex.IsMatch(slowError.ToString(), @"\d+\.\d s  Varve\.TestLimits\.Fixture\.Tests\.Slow\.Crawl0\d"), "it names the slowest tests that finished, with their times");
    Expect(!Directory.Exists(Path.Combine(results, "slow")) || !Directory.EnumerateFiles(Path.Combine(results, "slow"), "*.dmp", SearchOption.AllDirectories).Any(), "no dump was written: nothing stalled");
    Expect(!FixtureProcessRunning(), "no test process is left");

    Console.WriteLine(ok ? "ok  every test-limit fixture gives its verdict" : "FAIL: a test-limit fixture did not give its verdict");
    return ok ? 0 : 1;
}

static bool FixtureProcessRunning() =>
    Process.GetProcesses().Any(static p =>
    {
        try
        {
            return p.ProcessName.Contains("Varve.TestLimits", StringComparison.Ordinal);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    });

int Conformance()
{
    string submodule = Path.Combine(repositoryRoot, "tests", "w3c", "rdf-tests");

    // An uninitialised submodule makes the suites pass by having nothing in
    // them, which is the failure docs/testing.md §1 pins case counts against.
    // Saying so here costs one directory check and saves an afternoon.
    if (!Directory.Exists(submodule) || !Directory.EnumerateFileSystemEntries(submodule).Any())
    {
        Console.Error.WriteLine("ci: tests/w3c/rdf-tests is empty. Run:");
        Console.Error.WriteLine("      git submodule update --init --recursive");
        return 2;
    }

    // The test run itself is not the gate and its exit code is ignored on
    // purpose (ADR 0007): an exempt case is allowed to fail, and a case outside
    // the baseline is allowed to fail while it is being worked on. The ratchet
    // is what gates, and it fails on a regression, on a case that vanished, and
    // on an exemption with no justification.
    // A run stopped at its limit, or by its hang dump, is not a result the
    // ratchet can judge, and fails the job (#405).
    if (RunTest("conformance", "tests/Varve.Conformance.Tests/Varve.Conformance.Tests.csproj", conformanceResults,
        TestLimits.For("Varve.Conformance.Tests"), []).Stopped)
    {
        return 1;
    }

    return Run("dotnet", ["run", "eng/ratchet.cs", "--", conformanceResults, "--label", "local"]);
}

int DecisionReport()
{
    int exitCode = Run("dotnet", ["run", "eng/decision-report.cs"]);

    if (exitCode != 0)
    {
        Console.WriteLine("decision-report: did not run; it does not gate, so the pipeline goes on.");
    }

    return 0;
}

int Pack()
{
    // A local run leaves the previous run's packages behind, and the metadata
    // gate reads every .nupkg in the directory. Without this, a run checks
    // yesterday's packages as well as today's — which passes for as long as
    // yesterday's were fine and then reports a failure in a package that no
    // longer exists. CI gets a clean workspace and never sees it.
    if (Directory.Exists(packageOutput))
    {
        Directory.Delete(packageOutput, recursive: true);
    }

    // Each package embeds its SBOM (ADR 0224 point 3), which the sbom job
    // wrote for the version MinVer gives this commit.
    int packed = Run("dotnet",
    [
        "pack", "Varve.slnx",
        "--configuration", "Release",
        "--no-build",
        "--output", packageOutput,
        $"-p:VarveSbomDirectory={sbomOutput}",
    ]);

    if (packed != 0)
    {
        return packed;
    }

    // --allow-missing-repository is NOT passed, here or in CI. A package
    // published without a repository link cannot be traced to the commit that
    // built it, and a clone whose origin is a local path is the one case where
    // this legitimately cannot be derived — that case passes the flag by hand.
    return Run("dotnet", ["run", "eng/package-metadata.cs", "--", packageOutput]);
}

int RestoreEverything()
{
    int restored = Run("dotnet", ["restore", "Varve.slnx", "-p:RestoreLockedMode=true"]);

    // The browser apps need the WebAssembly workloads, which the devcontainer
    // installs and a bare machine may not have; without them their restore is
    // skipped here and the register gate names them as not restored.
    bool wasm = Capture("dotnet", ["workload", "list"]).Contains("wasm-tools", StringComparison.Ordinal);

    foreach (string project in OutsideTheSolution())
    {
        if (restored != 0)
        {
            break;
        }

        if (!wasm && (project.Contains("WasmSmoke", StringComparison.Ordinal) || project.Contains("BrowserTests", StringComparison.Ordinal)))
        {
            Console.WriteLine($"skip  {project}: the WebAssembly workloads are not installed");
            continue;
        }

        restored = Run("dotnet", ["restore", project, "-p:RestoreLockedMode=true"]);
    }

    return restored;
}

// Every project with a lockfile that Varve.slnx does not restore.
List<string> OutsideTheSolution()
{
    HashSet<string> members = new(System.Xml.Linq.XDocument.Load(Path.Combine(repositoryRoot, "Varve.slnx"))
        .Descendants("Project")
        .Select(static e => e.Attribute("Path")?.Value?.Replace('\\', '/') ?? ""), StringComparer.Ordinal);

    return [.. Directory.EnumerateFiles(repositoryRoot, "packages.lock.json", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(repositoryRoot, Path.GetDirectoryName(path)!).Replace('\\', '/'))
        .Where(static d => !d.StartsWith("tests/fixtures/", StringComparison.Ordinal) && !d.Split('/').Contains("obj"))
        .Select(d => Directory.EnumerateFiles(Path.Combine(repositoryRoot, d), "*.csproj").Select(p => Path.GetRelativePath(repositoryRoot, p).Replace('\\', '/')).Single())
        .Where(p => !members.Contains(p))
        .Order(StringComparer.Ordinal)];
}

int Sbom()
{
    // The version MinVer gives this commit, so that the packed packages and
    // the SBOMs they embed agree; the creation time is the commit's.
    string version = Capture("dotnet", ["msbuild", "src/Varve.Iri/Varve.Iri.csproj", "-t:MinVer", "-getProperty:MinVerVersion"]).Trim();
    string epoch = Capture("git", ["log", "-1", "--format=%ct"]).Trim();
    string created = DateTimeOffset.FromUnixTimeSeconds(long.Parse(epoch, System.Globalization.CultureInfo.InvariantCulture)).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture);
    string again = Path.Combine(repositoryRoot, "artifacts", "sbom-again");

    if (Directory.Exists(sbomOutput))
    {
        Directory.Delete(sbomOutput, recursive: true);
    }

    string[] binaries = ["--binary", "linux-x64", "--binary", "linux-arm64", "--binary", "win-x64", "--binary", "win-arm64", "--binary", "osx-x64", "--binary", "osx-arm64"];
    int first = Run("dotnet", ["run", "eng/sbom.cs", "--", "--version", version, "--created", created, "--out", sbomOutput, .. binaries]);

    return first != 0
        ? first
        : Run("dotnet", ["run", "eng/sbom.cs", "--", "--version", version, "--created", created, "--out", again, "--check-against", sbomOutput, .. binaries]);
}

// --- helpers ---------------------------------------------------------------

static string[] Args(params string?[] parts) =>
    parts.Where(static part => part is not null).Select(static part => part!).ToArray();

// A command's standard output, for a value a job needs; its failure is the
// job's.
string Capture(string fileName, string[] arguments)
{
    ProcessStartInfo startInfo = new()
    {
        FileName = fileName,
        WorkingDirectory = repositoryRoot,
        RedirectStandardOutput = true,
        UseShellExecute = false,
    };

    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    using Process process = Process.Start(startInfo)
        ?? throw new InvalidOperationException($"Could not start {fileName}.");

    string output = process.StandardOutput.ReadToEnd();
    process.WaitForExit();

    return process.ExitCode == 0
        ? output
        : throw new InvalidOperationException($"{fileName} {string.Join(' ', arguments)} exited {process.ExitCode}.");
}

int Run(string fileName, string[] arguments)
{
    ProcessStartInfo startInfo = new()
    {
        FileName = fileName,
        WorkingDirectory = repositoryRoot,
        UseShellExecute = false,
    };

    foreach (string argument in arguments)
    {
        startInfo.ArgumentList.Add(argument);
    }

    Console.WriteLine($"$ {fileName} {string.Join(' ', arguments)}");

    using Process process = Process.Start(startInfo)
        ?? throw new InvalidOperationException($"Could not start '{fileName}'.");

    process.WaitForExit();

    return process.ExitCode;
}

static string BuildSummary(List<(string Name, bool Passed, TimeSpan Elapsed)> results, string? failedJob)
{
    StringBuilder builder = new();

    builder.AppendLine("## Pipeline");
    builder.AppendLine();
    builder.AppendLine("| Job | Result | Seconds |");
    builder.AppendLine("|---|---|---:|");

    foreach ((string name, bool passed, TimeSpan elapsed) in results)
    {
        builder.AppendLine($"| `{name}` | {(passed ? "pass" : "**fail**")} | {elapsed.TotalSeconds:F1} |");
    }

    if (failedJob is not null)
    {
        builder.AppendLine();
        builder.AppendLine($"Stopped at `{failedJob}`; later jobs did not run.");
    }

    return builder.ToString().TrimEnd();
}

static string FindRepositoryRoot()
{
    DirectoryInfo? directory = new(Directory.GetCurrentDirectory());

    while (directory is not null)
    {
        if (File.Exists(Path.Combine(directory.FullName, "Varve.slnx")))
        {
            return directory.FullName;
        }

        directory = directory.Parent;
    }

    throw new InvalidOperationException("Could not find the repository root (no Varve.slnx above the current directory).");
}

// A test job's limit and its hang dump's timeout (#405).
sealed record TestLimit(TimeSpan Limit, string HangDump, string From, bool FullDump);

// Each test job's limit: three times its slowest green run in the pipeline
// job since #399's fix (19 runs, 2026-11-26 to 2026-12-08), rounded up to 5
// minutes, and never under 10. The hang dump fires when no test has ended for
// the slowest run, rounded up to a minute, and never under 2: the timer
// restarts each time a test ends, so no green run was ever quiet that long.
// A job's time includes its build. Only the store suite needs more than the
// floor; it keeps the full dump it has in ci.yml (#126).
static class TestLimits
{
    static readonly TimeSpan Floor = TimeSpan.FromMinutes(10);

    static readonly Dictionary<string, TestLimit> Measured = new(StringComparer.Ordinal)
    {
        ["Varve.Store.Tests"] = new(TimeSpan.FromMinutes(20), "6m", "3 x 338 s, run 45783037997", FullDump: true),
        ["Varve.Server.Tests"] = new(Floor, "2m", "3 x 107 s, run 46001335906, under the floor", FullDump: false),
        ["Varve.Rec.Tests"] = new(Floor, "2m", "3 x 78 s, run 48026926853, under the floor", FullDump: false),
        ["Varve.Inference.Tests"] = new(Floor, "2m", "3 x 73 s, run 46001335906, under the floor", FullDump: false),
        ["Varve.Analyzers.Tests"] = new(Floor, "2m", "3 x 69 s, run 46001335906, under the floor", FullDump: false),
    };

    public static TestLimit For(string project) =>
        Measured.TryGetValue(project, out TestLimit? limit)
            ? limit
            : new(Floor, "2m", "every green run under 60 s: the floor", FullDump: false);
}
