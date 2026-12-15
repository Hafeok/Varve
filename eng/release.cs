// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

// Release descriptors: the validator, and the plan step of the release
// workflow (ADR 0102, docs/releases.md).
//
//   dotnet run eng/release.cs -- --check [--base <ref>]
//   dotnet run eng/release.cs -- --proposed [--base <ref>] [--release <version>]
//   dotnet run eng/release.cs -- --plan [--dry-run] [--landing] [--since <sha>] [--fallback <dir>] [--offline]
//   dotnet run eng/release.cs -- --draft <version>
//   dotnet run eng/release.cs -- --sbom <version> [--syft <syft>] [--binary <rid>]... [--image <p>=<json>]...
//                                 [--today <yyyy-mm-dd>] [--from <dir> | --out <dir>]
//   dotnet run eng/release.cs -- --sbom-fixtures tests/fixtures/release-sbom
//   dotnet run eng/release.cs -- --notes <version> --into <dir>
//   dotnet run eng/release.cs -- --fixtures tests/fixtures/releases
//   dotnet run eng/release.cs -- --closed-fixtures
//
// A release is a decision, and this repository files decisions. Adding
// releases/<version>.yaml to a pull request proposes the release; landing that
// pull request at its approved head cuts it: .github/workflows/release.yml runs
// --plan, then every gate at the commit under release, then the gates App tags
// it. Nothing in the path holds a credential of a person or waits for one.
//
// --- closed and proposed (ADR 0102, amended 2026-12-08; #358) ------------------
//
// A descriptor the base's tree holds is CLOSED, whether or not its tag exists
// yet: main holds it, so it has landed, and nothing is added to it. A
// descriptor HEAD's releases/ holds and the base does not is PROPOSED, and
// nothing else is. The base is the pull request's (GITHUB_BASE_REF), a push to
// main's before, or origin/main (ResolveBase); no tag is read, so a clone with
// every tag, some or none gets the same answer. --proposed prints the
// proposed descriptors' paths, one per line, for every other reader (ci.yml's
// SBOM step, eng/ci.cs's release-sbom job); --release <version> counts that
// version as proposed too, which is how release.yml's call of ci.yml names the
// release it cuts, even when main already holds it (a cut retried by hand).
//
// --- --check (eng/ci.cs, every pull request) -----------------------------------
//
// Every descriptor's shape (lib/Releases.cs), that CHANGELOG.md is the
// projection of releases/, that a closed descriptor is not edited or deleted
// (a correction is a new version), and for each proposed descriptor
// everything its basis says, resolved at the commit under release (`commit:`
// if set, else HEAD) against the releases the base holds:
//
//   version          not held by the base already, and after every version it
//                    holds by precedence: never reused, which NuGet's
//                    immutability requires anyway
//   commit           resolves, and is an ancestor of main
//   issue: N         closed by a commit reachable from the commit under
//                    release (a Closes/Fixes/Resolves #N line), and named by
//                    no earlier descriptor; online, it exists
//   adr: NNNN        complete both ways: exactly the ADRs no earlier release
//                    shipped, each with status Accepted. What shipped is the
//                    ADRs at the newest earlier descriptor with `commit:` (a
//                    record or a retro-cut), and every later one's adr: lines
//   storage-format   equals FormatVersion.Current in Varve.Store, so ADR
//                    0072's read-forever commitment is a reviewed line
//   delta-format     equals DeltaFormat.Current in Varve.Delta, required
//                    whenever the commit carries it (ADR 0128): the change
//                    feed's read-forever commitment, a reviewed line too
//   accepted-by      a human in eng/identities.json who may approve for every
//                    agent that authored a commit in the range: from the
//                    previous release's `commit:`, or else from the merge base
//                    of every commit that added its file (a file added on two
//                    branches has two), to the commit under release. That
//                    range never loses a commit the release ships; it may hold
//                    more (#358, checked against every release)
//
// and prints how the pull request lands: the maintainer pushes its approved
// head to land/<name>, and main is fast-forwarded to it.
//
// --- --plan (the release workflow) ---------------------------------------------
//
// The same, for the descriptors with no tag, at main's head, plus the
// project's status at the commit under release (lib/Status.cs: the README
// that ships in the packages names this release, and the roadmap marks what it
// closes), and two online checks: the issues exist, and the head guard. The guard is why the
// descriptor needs no other: **the commit under release carries a successful
// `agent review` check run from the gates App**, which that App posts only on
// an approved pull request's head or a land/ head (ADR 0087). A merge commit
// GitHub creates never carries one, so a descriptor landed by the merge button
// is not cut and leaves no tag; it is recovered by a retro-cut, `commit:`
// naming the approved head, which is an ancestor of main and carries the run.
//
// --plan is the cutter's question, not a pull request's: a descriptor on main
// with no tag is pending, which is the one place a tag is read. One release
// at a time: two pending descriptors are refused. --since <sha>
// (a push's before) plans only when the push changed releases/, which is what
// a workflow `paths` filter would do were the land/ dry run not on the same
// trigger. --landing is a land/release-** push: the head is not on main yet,
// so it must descend from main instead. A dry run (--dry-run, or --landing)
// does not stop at its findings: it reports them as `problems` and still
// plans, so the workflow runs the gates and shows the tagging identity, and
// its last step fails when anything stood in the way. With --fallback <dir> a
// dry run plans that directory's descriptor when releases/ has nothing
// pending, so the path is exercised before the first real release.
//
// Writes the plan to GITHUB_OUTPUT (count, problems, version, sha, message,
// prerelease, previous) and the table to GITHUB_STEP_SUMMARY when they are
// set.
//
// --- --draft, --notes, --fixtures ----------------------------------------------
//
// --draft prints a descriptor to start from, with the adr: lines and the
// storage format computed, and the ledger keys first shipped as comments
// (information, not basis). --notes writes a version's GitHub Release title
// and notes, for publish.yml. --fixtures runs every case under the directory:
// each must fail, and say what its expect.txt says (tests/fixtures/releases/).
//
// --- --sbom (#248) -----------------------------------------------------------------
//
// Rewrites a pending descriptor's `sbom:` block and its `date:` in one edit,
// then CHANGELOG.md. Under ADR 0224 point 2 (decision D3) the SBOMs are created
// at the descriptor's date, so the two move together: the day the digests are
// written is today (UTC, or --today), eng/sbom.cs is run with --created that
// day, its sbom.txt replaces the block, and `date:` becomes that day
// (docs/releases.md rule 3, amended 2026-11-10). --syft, --binary and --image
// pass through to eng/sbom.cs, which writes to --out (artifacts/sbom by
// default). --from <dir> takes SBOMs already written
// there instead, and refuses them unless every one was created on that day.
// A version the base holds is refused (rule 9: main holds it, so it is
// closed, tagged or not), and so is a descriptor with no
// `sbom:` block, which keeps its date. eng/land.cs refuses a descriptor dated
// more than three days before the landing day and prints this command.
//
// --sbom-fixtures runs the rewrite over every case under the directory, each
// a descriptor.yaml, an sbom/ directory as eng/sbom.cs writes it, today.txt
// and, for a pass- case, expected.yaml; a fail- case must be refused
// (tests/fixtures/release-sbom/README.md).
//
// Exit codes: 0 valid (or planned), 1 findings, 2 could not run.
//
// See docs/adr/0102-a-release-is-a-descriptor.md.

// The identity map and the descriptor reader are shared with other gates.
// CA2266 is off for this file only, for the reason eng/dco.cs gives (ADR 0087).
#:include lib/Identities.cs
#:include lib/Releases.cs
#:include lib/Status.cs
#:include lib/ObjectStores.cs
#:property NoWarn=$(NoWarn);CA2266

using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

string repositoryRoot = FindRepositoryRoot();
Directory.SetCurrentDirectory(repositoryRoot);

string? mode = null;
string? modeArgument = null;
string? baseRef = null;
string? since = null;
string? fallback = null;
string? into = null;
string? release = null;
string releasesPath = Path.Combine(repositoryRoot, ReleaseFormat.Directory);
string changelogPath = Path.Combine(repositoryRoot, "CHANGELOG.md");
bool dryRun = false;
bool landing = false;
bool offline = false;
string? today = null;
string? sbomFrom = null;
string? sbomOut = null;
List<string> sbomArguments = [];

string[] arguments = args;
for (int i = 0; i < arguments.Length; i++)
{
    switch (arguments[i])
    {
        case "--check" or "--plan" or "--proposed" or "--closed-fixtures":
            mode = arguments[i][2..];
            break;
        case "--draft" or "--notes" or "--fixtures" or "--sbom" or "--sbom-fixtures" when i + 1 < arguments.Length:
            mode = arguments[i][2..];
            modeArgument = arguments[++i];
            break;
        case "--base" when i + 1 < arguments.Length:
            baseRef = arguments[++i];
            break;
        case "--release" when i + 1 < arguments.Length:
            release = arguments[++i];
            break;
        case "--since" when i + 1 < arguments.Length:
            since = arguments[++i];
            break;
        case "--fallback" when i + 1 < arguments.Length:
            fallback = Path.GetFullPath(arguments[++i]);
            break;
        case "--into" when i + 1 < arguments.Length:
            into = Path.GetFullPath(arguments[++i]);
            break;
        case "--releases" when i + 1 < arguments.Length:
            releasesPath = Path.GetFullPath(arguments[++i]);
            break;
        case "--changelog" when i + 1 < arguments.Length:
            changelogPath = Path.GetFullPath(arguments[++i]);
            break;
        case "--dry-run":
            dryRun = true;
            break;
        case "--landing":
            landing = true;
            break;
        case "--offline":
            offline = true;
            break;
        case "--today" when i + 1 < arguments.Length:
            today = arguments[++i];
            break;
        case "--from" when i + 1 < arguments.Length:
            sbomFrom = Path.GetFullPath(arguments[++i]);
            break;
        case "--out" when i + 1 < arguments.Length:
            sbomOut = Path.GetFullPath(arguments[++i]);
            break;
        case "--syft" or "--binary" or "--image" when i + 1 < arguments.Length:
            sbomArguments.Add(arguments[i]);
            sbomArguments.Add(arguments[++i]);
            break;
        default:
            Console.Error.WriteLine($"release: '{arguments[i]}' is not an option (see the header of eng/release.cs).");
            return 2;
    }
}

Repository repository = new(repositoryRoot);

try
{
    return mode switch
    {
        "check" => await Check(repository, releasesPath, changelogPath, baseRef ?? ResolveBase(repository), isFixture: false, Console.Out),
        "proposed" => ListProposed(repository, releasesPath, baseRef ?? ResolveBase(repository), release),
        "closed-fixtures" => await ClosedFixtures(),
        "plan" => await Plan(repository, releasesPath, since, fallback, dryRun, landing, offline),
        "draft" => Draft(repository, modeArgument!),
        "notes" => Notes(repository, releasesPath, modeArgument!, into),
        "fixtures" => await Fixtures(repository, Path.GetFullPath(modeArgument!)),
        "sbom" => Sbom(repository, releasesPath, modeArgument!, today, sbomFrom, sbomOut, sbomArguments,
            regenerateChangelog: string.Equals(releasesPath, Path.Combine(repositoryRoot, ReleaseFormat.Directory), StringComparison.Ordinal)),
        "sbom-fixtures" => SbomFixtures(Path.GetFullPath(modeArgument!)),
        _ => Usage(),
    };
}
catch (GitException exception)
{
    Console.Error.WriteLine($"release: {exception.Message}");
    return 2;
}

static int Usage()
{
    Console.Error.WriteLine("release: one of --check, --proposed, --plan, --draft <version>, --notes <version> --into <dir>, --sbom <version>, --fixtures <dir>, --sbom-fixtures <dir>, --closed-fixtures.");
    return 2;
}

// --- --check ---------------------------------------------------------------------

static async Task<int> Check(Repository repository, string releasesPath, string changelogPath, string? baseRef, bool isFixture, TextWriter output, bool online = true)
{
    List<string> problems = [];
    List<Descriptor> descriptors = ReleaseFormat.ReadDirectory(repository.Relative(releasesPath), problems);

    foreach (Descriptor descriptor in descriptors)
    {
        ReleaseFormat.CheckShape(descriptor, problems);
    }

    // CHANGELOG.md is the projection of releases/ (eng/changelog.cs).
    if (File.Exists(changelogPath))
    {
        string? projectUrl = ReleaseFormat.ReadProjectUrl(repository.Root);

        if (projectUrl is null)
        {
            problems.Add("Directory.Build.targets has no PackageProjectUrl, which CHANGELOG.md's links are built from (ADR 0029)");
        }
        else if (problems.Count == 0)
        {
            string committed = File.ReadAllText(changelogPath).ReplaceLineEndings("\n");

            if (committed != ReleaseFormat.RenderChangelog(descriptors, projectUrl))
            {
                problems.Add($"{repository.Relative(changelogPath)} is not the projection of {repository.Relative(releasesPath)}: it was edited by hand, "
                    + "or a descriptor was not folded in (dotnet run eng/changelog.cs)");
            }
        }
    }

    // What main holds is closed (#358): judged by the base's tree, never by a tag.
    if (baseRef is null || !repository.Exists(baseRef))
    {
        problems.Add($"no base to judge the descriptors against ({baseRef ?? "none resolved"}): a descriptor is closed by being on main, and no tag stands in for that; "
            + "fetch main (git fetch origin main) or give --base <ref>");
        return Report(problems, $"{descriptors.Count} descriptor(s)", output);
    }

    ReleaseHistory history = new(repository, baseRef);
    output.WriteLine($"note base {baseRef}: {history.Count} descriptor(s) on it, closed");

    if (!isFixture)
    {
        problems.AddRange(history.EditsOfClosed("HEAD"));
    }

    List<Descriptor> proposed = isFixture ? [.. descriptors.Where(static descriptor => descriptor.Version is not null)] : Proposed(descriptors, history, release: null);

    foreach (Descriptor descriptor in proposed)
    {
        // A release cut before descriptors, recorded afterwards: pinned to its
        // commit, older than a release main holds, checked for what it can
        // be, and never cut.
        if (IsRecord(history, descriptor))
        {
            CheckRecord(repository, descriptor, problems);
            output.WriteLine($"note {descriptor.Version} records a release cut before descriptors, at {descriptor.Commit![..Math.Min(12, descriptor.Commit!.Length)]}; the cut skips it");
            continue;
        }

        Resolution? resolution = Resolve(repository, descriptor, history, problems, landing: false);

        if (resolution is null)
        {
            continue;
        }

        output.WriteLine($"note {descriptor.Version} would be cut at {resolution.Sha[..12]}, after {resolution.Previous ?? "no earlier release"}");

        if (!isFixture && online)
        {
            string? token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
            string? name = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY");

            if (!string.IsNullOrEmpty(token) && !string.IsNullOrEmpty(name))
            {
                await CheckIssuesExist(new Api(token, name), resolution.Issues, descriptor, problems);
            }
            else
            {
                output.WriteLine($"note offline: that {string.Join(", ", resolution.Issues.Select(issue => $"#{issue}"))} exist, and the head guard, are checked by the release workflow");
            }
        }

        if (!isFixture)
        {
            output.WriteLine();
            output.WriteLine($"     {descriptor.Version} lands at its approved head, never by a merge commit (docs/releases.md §3):");
            output.WriteLine("       the maintainer pushes the approved head to land/<name>, CI and agent review run there,");
            output.WriteLine("       and main is fast-forwarded to it: git push origin <approved head>:main.");
            output.WriteLine("       Landed by the merge button instead, it is not cut; recover it with a retro-cut,");
            output.WriteLine("       `commit: <approved head>` in a new pull request (the one legitimate use of commit).");
            output.WriteLine();
        }
    }

    return Report(problems, $"{descriptors.Count} descriptor(s), {proposed.Count} proposed", output);
}

// Proposed (#358, ADR 0102 amended 2026-12-08): a descriptor in releases/
// that the base's tree does not hold, and nothing else; --release names one
// that counts as proposed whatever the base holds (release.yml's call, which
// cuts what main holds). The one definition: --check, --sbom and --proposed
// use it, and every other reader runs --proposed.
static List<Descriptor> Proposed(IEnumerable<Descriptor> descriptors, ReleaseHistory history, string? release) =>
    [.. descriptors.Where(descriptor => descriptor.Version is not null
        && (!history.Holds(descriptor.Version) || string.Equals(descriptor.Version, ReleaseFormat.WithV(release), StringComparison.Ordinal)))];

static int ListProposed(Repository repository, string releasesPath, string? baseRef, string? release)
{
    if (baseRef is null || !repository.Exists(baseRef))
    {
        Console.Error.WriteLine($"release: --proposed needs a base ({baseRef ?? "none resolved"}): a descriptor is proposed when main does not hold it, and no tag stands in for that; fetch main or give --base <ref>.");
        return 2;
    }

    List<string> problems = [];
    List<Descriptor> descriptors = ReleaseFormat.ReadDirectory(repository.Relative(releasesPath), problems);

    if (release is not null && !descriptors.Any(descriptor => descriptor.Version == ReleaseFormat.WithV(release)))
    {
        Console.Error.WriteLine($"release: --release {release} has no descriptor in {repository.Relative(releasesPath)}.");
        return 2;
    }

    foreach (Descriptor descriptor in Proposed(descriptors, new ReleaseHistory(repository, baseRef), release))
    {
        Console.WriteLine(repository.Relative(descriptor.Path).Replace('\\', '/'));
    }

    return 0;
}

static int Report(List<string> problems, string what, TextWriter output)
{
    if (problems.Count == 0)
    {
        output.WriteLine($"ok  releases: {what}");
        return 0;
    }

    output.WriteLine();
    output.WriteLine($"FAIL: {problems.Count} problem(s) in the release descriptors ({what}):");

    foreach (string problem in problems)
    {
        output.WriteLine($"  {problem}");
    }

    output.WriteLine();
    output.WriteLine("See docs/releases.md (ADR 0102).");
    return 1;
}

// --- resolving a descriptor ------------------------------------------------------

static Resolution? Resolve(Repository repository, Descriptor descriptor, ReleaseHistory history, List<string> problems, bool landing)
{
    string path = descriptor.Path;
    string version = descriptor.Version!;

    if (!ReleaseFormat.Version.IsMatch(version))
    {
        return null;
    }

    if (history.Holds(version))
    {
        problems.Add($"{path}: {version} is held by {history.Ref} already (releases/{version}.yaml); versions are never reused, and a correction is a new version");
    }

    string? newest = history.Newest;

    if (newest is not null && ReleaseFormat.Compare(version, newest) <= 0 && !history.Holds(version))
    {
        problems.Add($"{path}: {version} does not come after {newest}, the newest release {history.Ref} holds, by SemVer precedence");
    }

    // The basis is judged against the whole history: a shallow clone would
    // lose the commits that added a descriptor, and with them the range.
    if (repository.IsShallow())
    {
        problems.Add($"{path}: this clone is shallow, so {version}'s basis cannot be resolved; a release needs the full history (git fetch --unshallow, or fetch-depth: 0)");
        return null;
    }

    // The commit under release.
    string main = repository.Exists("origin/main") ? "origin/main" : "main";
    string target = descriptor.Commit ?? "HEAD";
    string? sha = repository.ResolveCommit(target);

    if (sha is null)
    {
        problems.Add($"{path}: commit '{target}' is not a commit in this clone");
        return null;
    }

    if (descriptor.Commit is not null && !repository.IsAncestor(sha, main))
    {
        problems.Add($"{path}: commit {sha[..12]} is not an ancestor of {main}; a release never pins what main does not carry");
    }
    else if (landing && descriptor.Commit is null && !repository.IsAncestor(repository.ResolveCommit(main)!, sha))
    {
        problems.Add($"{path}: the land/ head {sha[..12]} does not descend from {main}, so main cannot be fast-forwarded to it");
    }

    // The releases before this one are the descriptors the base holds, by
    // precedence: no tag is read (#358).
    IReadOnlyList<Descriptor> earlier = history.Before(version);
    Descriptor? previous = earlier.Count == 0 ? null : earlier[^1];

    // issue: each closed by a commit the commit under release carries, and
    // named by no earlier release: a milestone is released once.
    List<CommitInfo> carried = repository.Commits(sha);
    List<int> issues = [];

    foreach (BasisLine issueLine in descriptor.Basis.Where(line => line.Kind == "issue"))
    {
        if (!int.TryParse(issueLine.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int issue))
        {
            continue;
        }

        issues.Add(issue);
        Regex closes = new(@"(?im)^\s*(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)\b:?\s+(?:[\w.-]+/[\w.-]+)?#" + issue + @"\s*$", RegexOptions.CultureInvariant);

        if (!carried.Any(commit => closes.IsMatch(commit.Message)))
        {
            problems.Add($"{path}:{issueLine.Line}: #{issue} is not closed by a commit in the history of {sha[..12]} (no 'Closes #{issue}' trailer); the release closes its milestone");
        }

        if (earlier.FirstOrDefault(release => release.Basis.Any(line => line.Kind == "issue" && line.Value == issueLine.Value)) is { } named)
        {
            problems.Add($"{path}:{issueLine.Line}: #{issue} is in {named.Version}'s basis already; a milestone is released once");
        }
    }

    // adr: complete both ways, against what the earlier releases shipped.
    Dictionary<string, string> adrsAtTarget = repository.Adrs(sha);
    HashSet<string> shipped = history.ShippedAdrs(earlier);
    HashSet<string> firstShipped = [.. adrsAtTarget.Keys.Where(number => !shipped.Contains(number))];
    HashSet<string> listed = [.. descriptor.Basis.Where(line => line.Kind == "adr").Select(line => line.Value)];

    foreach (BasisLine line in descriptor.Basis.Where(line => line.Kind == "adr"))
    {
        if (!adrsAtTarget.TryGetValue(line.Value, out string? file))
        {
            problems.Add($"{path}:{line.Line}: ADR {line.Value} does not exist at {sha[..12]}");
        }
        else if (shipped.Contains(line.Value))
        {
            problems.Add($"{path}:{line.Line}: ADR {line.Value} shipped in {previous?.Version} or before already; basis names what this release ships first");
        }
        else if (!repository.IsAccepted(sha, file))
        {
            problems.Add($"{path}:{line.Line}: ADR {line.Value} is not Accepted at {sha[..12]} ({file})");
        }
    }

    foreach (string missing in firstShipped.Where(number => !listed.Contains(number)).Order(StringComparer.Ordinal))
    {
        problems.Add($"{path}: ADR {missing} is first shipped by {version} and is not in basis; add '  - adr: {missing}'");
    }

    // The range accepted-by covers: from the previous release's boundary to
    // the commit under release.
    string? boundary = previous is null ? null : history.Boundary(previous);
    string range = boundary is null ? sha : $"{boundary[..12]}..{sha[..12]}";
    List<CommitInfo> commits = boundary is null ? carried : repository.Commits(sha, "--not", boundary);

    // storage-format: Varve.Store's.
    BasisLine? formatLine = descriptor.Basis.FirstOrDefault(line => line.Kind == "storage-format");
    int? storage = repository.StorageFormat(sha);

    if (storage is null)
    {
        problems.Add($"{path}: FormatVersion.Current could not be read from {Repository.FormatVersionPath} at {sha[..12]}");
    }
    else if (formatLine is not null && formatLine.Value != storage.Value.ToString(CultureInfo.InvariantCulture))
    {
        problems.Add($"{path}:{formatLine.Line}: storage format {formatLine.Value} is not Varve.Store's, {storage} (FormatVersion.Current); "
            + "a release names the format it writes, read for ever from then on (ADR 0072)");
    }

    // delta-format: Varve.Delta's, required from the first commit that has it.
    CheckDeltaFormat(repository, descriptor, sha, problems);

    // sbom: every artefact the release ships, from the first commit that
    // writes SBOMs.
    CheckSbom(repository, descriptor, sha, problems);

    // accepted-by: a human who may approve for every agent in the range.
    if (descriptor.AcceptedBy is not null && descriptor.AcceptedBy.StartsWith("mailto:", StringComparison.Ordinal))
    {
        List<string> mapProblems = [];
        IdentityMap map = IdentityMap.Parse(repository.Show(sha, IdentityMap.RelativePath) ?? "{}", mapProblems);
        string email = descriptor.AcceptedBy["mailto:".Length..];
        Human? human = map.HumanByEmail(email);

        if (human is null)
        {
            problems.Add($"{path}: accepted-by {email} is not a human in {IdentityMap.RelativePath}");
        }
        else
        {
            foreach (Agent agent in commits.Select(commit => map.AgentByEmail(commit.AuthorEmail)).OfType<Agent>().Distinct())
            {
                if (!map.ActingFor(agent).Contains(human))
                {
                    problems.Add($"{path}: accepted-by {email} may not approve for '{agent.Id}', which authored commits in {range} (ADR 0087)");
                }
            }
        }
    }

    return new Resolution(sha, previous?.Version, issues);
}

// A descriptor for a version cut before descriptors existed: pinned to its
// commit, and older than a release the base holds, so it cannot be a new
// release. No tag is read (#358).
static bool IsRecord(ReleaseHistory history, Descriptor descriptor) =>
    descriptor.Version is not null && descriptor.Commit is not null && !history.Holds(descriptor.Version)
    && history.Newest is { } newest && ReleaseFormat.Compare(descriptor.Version, newest) < 0;

// What a record can be checked for: the storage format its commit writes. Its
// issues were closed by hand and its ADRs predate any basis; it is never cut.
static void CheckRecord(Repository repository, Descriptor descriptor, List<string> problems)
{
    BasisLine? formatLine = descriptor.Basis.FirstOrDefault(line => line.Kind == "storage-format");
    int? storage = repository.StorageFormat(descriptor.Commit!);

    if (formatLine is not null && storage is not null && formatLine.Value != storage.Value.ToString(CultureInfo.InvariantCulture))
    {
        problems.Add($"{descriptor.Path}:{formatLine.Line}: storage format {formatLine.Value} is not the one {descriptor.Version} wrote, {storage}");
    }

    CheckDeltaFormat(repository, descriptor, descriptor.Commit!, problems);
}

// sbom (ADR 0102, amended 2026-10-27): from the first commit that carries
// eng/sbom.cs, a release is format 2, and its sbom list names every artefact
// it ships: each packable project of Varve.slnx (nupkg, or tool for a
// PackAsTool one), the container image, and the Web UI bundle by its asset's
// name while src/Varve.WebUi ships (ADR 0225, amended 2026-11-06). From the
// first commit that carries eng/winget.cs (ADR 0226), also one binary per RID
// the CLI ships, the VarveNativeRuntimeIdentifiers of Directory.Build.props at
// that commit. Another asset line names a file the release carries, which
// publish.yml checks. The digests need the restore,
// which the plan does not run: publish.yml regenerates every SBOM and checks
// each digest with eng/sbom.cs --descriptor before anything is pushed.
static void CheckSbom(Repository repository, Descriptor descriptor, string commit, List<string> problems)
{
    if (repository.Show(commit, "eng/sbom.cs") is null)
    {
        if (descriptor.Sbom.Count > 0)
        {
            problems.Add($"{descriptor.Path}: sbom lines are named, and {commit[..12]} has no eng/sbom.cs to write them");
        }

        return;
    }

    if (descriptor.Format is < 2)
    {
        problems.Add($"{descriptor.Path}: format {descriptor.Format} at {commit[..12]}, which writes SBOMs; a release is format 2 from here, with an sbom line per artefact (ADR 0224 point 7)");
        return;
    }

    SortedSet<string> expected = new(StringComparer.Ordinal) { "image: ghcr.io/hafeok/varve" };
    string? solution = repository.Show(commit, "Varve.slnx");

    foreach (string relative in solution is null ? [] : System.Xml.Linq.XDocument.Parse(solution).Descendants("Project").Select(static e => e.Attribute("Path")?.Value).OfType<string>())
    {
        string? project = repository.Show(commit, relative.Replace('\\', '/'));

        if (project is null)
        {
            continue;
        }

        System.Xml.Linq.XDocument document = System.Xml.Linq.XDocument.Parse(project);
        bool Has(string property) => document.Descendants().Any(e => e.Name.LocalName == property && string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase));

        if (Has("IsPackable"))
        {
            expected.Add($"{(Has("PackAsTool") ? "tool" : "nupkg")}: {Path.GetFileNameWithoutExtension(relative)}");
        }
    }

    if (repository.Show(commit, "eng/winget.cs") is not null && descriptor.Version is { } tagged)
    {
        string version = tagged.TrimStart('v');
        System.Text.RegularExpressions.Match rids = System.Text.RegularExpressions.Regex.Match(
            repository.Show(commit, "Directory.Build.props") ?? "", "<VarveNativeRuntimeIdentifiers>([^<]*)</VarveNativeRuntimeIdentifiers>");

        foreach (string rid in rids.Groups[1].Value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            expected.Add($"binary: varve-{version}-{rid}{(rid.StartsWith("win", StringComparison.Ordinal) ? ".zip" : ".tar.gz")}");
        }
    }

    // The Web UI bundle is published and never packed (ADR 0200): a release
    // asset, named by its file (ADR 0225, amended 2026-11-06).
    if (repository.Show(commit, "src/Varve.WebUi/Varve.WebUi.csproj") is { } webUi
        && System.Xml.Linq.XDocument.Parse(webUi).Descendants().Any(static e => e.Name.LocalName == "VarveShipped" && string.Equals(e.Value.Trim(), "true", StringComparison.OrdinalIgnoreCase))
        && descriptor.Version is { } releasing)
    {
        expected.Add($"asset: varve-webui-{releasing.TrimStart('v')}.zip");
    }

    HashSet<string> named = [.. descriptor.Sbom.Select(static line => $"{line.Kind}: {line.Name}")];

    foreach (string missing in expected.Where(key => !named.Contains(key)))
    {
        problems.Add($"{descriptor.Path}: no sbom line for {missing}; eng/sbom.cs writes it (sbom.txt)");
    }

    foreach (SbomLine line in descriptor.Sbom.Where(line => (line.Kind is "nupkg" or "tool" or "image" or "binary" || line.Name.StartsWith("varve-webui-", StringComparison.Ordinal)) && !expected.Contains($"{line.Kind}: {line.Name}")))
    {
        problems.Add($"{descriptor.Path}:{line.Line}: {line.Kind} {line.Name} is not an artefact {commit[..12]} ships");
    }
}

// delta-format (ADR 0102, amended 2026-10-13): exactly one line equal to
// DeltaFormat.Current when the commit carries src/Varve.Delta/DeltaFormat.cs,
// and none when it does not, so a descriptor cut before the format had a
// version stays valid as it was cut.
static void CheckDeltaFormat(Repository repository, Descriptor descriptor, string commit, List<string> problems)
{
    BasisLine? line = descriptor.Basis.FirstOrDefault(basis => basis.Kind == "delta-format");
    int? delta = repository.DeltaFormat(commit);

    if (delta is null && repository.HasDeltaFormat(commit))
    {
        problems.Add($"{descriptor.Path}: DeltaFormat.Current could not be read from {Repository.DeltaFormatPath} at {commit[..12]}");
    }
    else if (delta is null && line is not null)
    {
        problems.Add($"{descriptor.Path}:{line.Line}: delta format {line.Value} is named, and {commit[..12]} has no {Repository.DeltaFormatPath}");
    }
    else if (delta is not null && line is null)
    {
        problems.Add($"{descriptor.Path}: basis has no 'delta-format' line; add '  - delta-format: {delta}', the change feed's format, read for ever (ADR 0128)");
    }
    else if (delta is not null && line is not null && line.Value != delta.Value.ToString(CultureInfo.InvariantCulture))
    {
        problems.Add($"{descriptor.Path}:{line.Line}: delta format {line.Value} is not Varve.Delta's, {delta} (DeltaFormat.Current); "
            + "a release names the change-feed format it writes, read for ever from then on (ADR 0128)");
    }
}

static async Task CheckIssuesExist(Api api, IReadOnlyList<int> issues, Descriptor descriptor, List<string> problems)
{
    foreach (int issue in issues)
    {
        using JsonDocument? found = await api.TryGet($"issues/{issue}");

        if (found is null)
        {
            problems.Add($"{descriptor.Path}: #{issue} does not exist");
        }
        else if (found.RootElement.TryGetProperty("pull_request", out _))
        {
            problems.Add($"{descriptor.Path}: #{issue} is a pull request, not a milestone's issue");
        }
    }
}

// The head guard: the gates App's `agent review` succeeded on this very commit.
static async Task<string?> HeadGuard(Api api, Repository repository, string sha)
{
    long? app = repository.PinnedIntegration("agent review");

    if (app is null)
    {
        return "'agent review' has no integration_id in .github/repo-standard.yaml, so no App's run can be told from a job's (ADR 0087)";
    }

    using JsonDocument? runs = await api.TryGet($"commits/{sha}/check-runs?check_name={Uri.EscapeDataString("agent review")}&filter=all&per_page=100");

    if (runs is null)
    {
        return $"the check runs of {sha[..12]} could not be read";
    }

    foreach (JsonElement run in runs.RootElement.GetProperty("check_runs").EnumerateArray())
    {
        if (run.GetProperty("app").GetProperty("id").GetInt64() == app
            && run.TryGetProperty("conclusion", out JsonElement conclusion) && conclusion.GetString() == "success")
        {
            return null;
        }
    }

    return $"{sha[..12]} carries no successful 'agent review' from the gates App ({app}), so it is not an approved head; "
        + "a merge commit never is. Recover with a retro-cut: a new descriptor version with `commit: <approved head>` (docs/releases.md §3)";
}

// --- --plan ------------------------------------------------------------------------

static async Task<int> Plan(Repository repository, string releasesPath, string? since, string? fallback, bool dryRun, bool landing, bool offline)
{
    string? outputFile = Environment.GetEnvironmentVariable("GITHUB_OUTPUT");
    string? summaryFile = Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY");
    string verb = dryRun || landing ? "would be" : "will be";
    StringBuilder summary = new();
    List<string> problems = [];

    void Output(string key, string value)
    {
        Console.WriteLine($"plan {key}={value}");

        if (!string.IsNullOrEmpty(outputFile))
        {
            File.AppendAllText(outputFile, $"{key}={value}\n");
        }
    }

    void Summary()
    {
        if (!string.IsNullOrEmpty(summaryFile))
        {
            File.AppendAllText(summaryFile, summary.ToString());
        }
    }

    string title = dryRun || landing ? "Release plan (dry run: nothing is created)" : "Release plan";
    summary.Append(CultureInfo.InvariantCulture, $"### {title}\n\n");

    if (since is not null && !dryRun && !landing && repository.Exists(since)
        && repository.Changes(since, "HEAD", repository.Relative(releasesPath)).Count == 0)
    {
        Console.WriteLine($"ok  nothing under {repository.Relative(releasesPath)} changed since {since[..Math.Min(12, since.Length)]}; nothing to cut");
        summary.Append("Nothing under `releases/` changed in this push; nothing to cut.\n");
        Summary();
        Output("count", "0");
        return 0;
    }

    List<Descriptor> descriptors = ReleaseFormat.ReadDirectory(repository.Relative(releasesPath), problems);
    HashSet<string> tags = repository.Tags();

    foreach (Descriptor descriptor in descriptors)
    {
        ReleaseFormat.CheckShape(descriptor, problems);
    }

    List<Descriptor> pending = [.. descriptors.Where(descriptor => descriptor.Version is not null && !tags.Contains(descriptor.Version))];

    foreach (Descriptor cut in descriptors.Where(descriptor => descriptor.Version is not null && tags.Contains(descriptor.Version)))
    {
        Console.WriteLine($"    cut already  {cut.Version}");
    }

    string source = repository.Relative(releasesPath);

    if (pending.Count == 0 && fallback is not null && dryRun)
    {
        List<Descriptor> fallbackDescriptors = ReleaseFormat.ReadDirectory(repository.Relative(fallback), problems);

        foreach (Descriptor descriptor in fallbackDescriptors)
        {
            ReleaseFormat.CheckShape(descriptor, problems);
        }

        pending = fallbackDescriptors;
        source = repository.Relative(fallback);
        summary.Append(CultureInfo.InvariantCulture, $"`releases/` has nothing pending, so the dry run plans `{source}` instead.\n\n");
    }

    if (pending.Count == 0)
    {
        Report(problems, $"{descriptors.Count} descriptor(s), none pending", Console.Out);
        summary.Append(problems.Count == 0 ? "No pending release: every descriptor has its tag.\n" : "Descriptors are malformed; see the log.\n");
        Summary();
        Output("count", "0");
        return problems.Count == 0 ? 0 : 1;
    }

    if (pending.Count > 1)
    {
        problems.Add($"{pending.Count} descriptors are pending ({string.Join(", ", pending.Select(d => d.Version))}); one release at a time, oldest first");
        Report(problems, "more than one pending", Console.Out);
        summary.Append("More than one descriptor is pending; one release at a time. Nothing is cut.\n");
        Summary();
        Output("count", "0");
        return 1;
    }

    Descriptor release = pending[0];
    Console.WriteLine($"    PENDING      {release.Version} ({source})");

    // The releases before it are what the commit under release holds besides
    // itself; the plan reads tags only to find what is pending.
    Resolution? resolution = problems.Count == 0 ? Resolve(repository, release, new ReleaseHistory(repository, "HEAD", except: release.Version), problems, landing) : null;

    // The project's status, at the commit under release: the README that
    // ships in the packages names this release, and the roadmap marks what it
    // closes (eng/status.cs).
    if (resolution is not null)
    {
        List<string> statusProblems = [];
        ProjectStatus.Check(repository.TreeAt(resolution.Sha), statusProblems);
        problems.AddRange(statusProblems.Select(problem => $"status at {resolution.Sha[..12]}: {problem}"));
    }

    // The online checks.
    List<string> notes = [];

    if (resolution is not null)
    {
        string? token = Environment.GetEnvironmentVariable("GITHUB_TOKEN");
        string? name = Environment.GetEnvironmentVariable("GITHUB_REPOSITORY");

        if (offline)
        {
            notes.Add("offline: the issue's existence and the head guard were **not** checked");
        }
        else if (string.IsNullOrEmpty(token) || string.IsNullOrEmpty(name))
        {
            Console.Error.WriteLine("release: --plan reads the issue and the head's check runs; it needs GITHUB_TOKEN and GITHUB_REPOSITORY (or --offline, for a local look).");
            return 2;
        }
        else
        {
            Api api = new(token, name);
            await CheckIssuesExist(api, resolution.Issues, release, problems);

            if (await HeadGuard(api, repository, resolution.Sha) is string guard)
            {
                problems.Add($"{release.Path}: {guard}");
            }
            else
            {
                notes.Add($"head guard: `{resolution.Sha[..12]}` carries the gates App's successful `agent review`");
            }
        }
    }

    int result = Report(problems, $"{release.Version} from {source}", Console.Out);

    summary.Append("| | |\n|---|---|\n");
    summary.Append(CultureInfo.InvariantCulture, $"| Version | `{release.Version}`{(release.Version is not null && ReleaseFormat.IsPrerelease(release.Version) ? " (prerelease)" : "")} |\n");
    summary.Append(CultureInfo.InvariantCulture, $"| Descriptor | `{repository.Relative(release.Path)}` |\n");

    if (resolution is not null)
    {
        summary.Append(CultureInfo.InvariantCulture, $"| Commit under release | `{resolution.Sha}`{(release.Commit is null ? "" : " (retro-cut)")} |\n");
        summary.Append(CultureInfo.InvariantCulture, $"| Previous release | {(resolution.Previous is null ? "none" : $"`{resolution.Previous}`")} |\n");
        summary.Append(CultureInfo.InvariantCulture, $"| Tag message | {ReleaseFormat.TagMessage(release)} |\n");
        summary.Append(CultureInfo.InvariantCulture, $"| Basis | {string.Join(", ", resolution.Issues.Select(issue => $"#{issue}"))}; {release.Basis.Count(line => line.Kind == "adr")} ADR(s); storage format {release.Basis.FirstOrDefault(line => line.Kind == "storage-format")?.Value}; delta format {release.Basis.FirstOrDefault(line => line.Kind == "delta-format")?.Value ?? "none"} |\n");
        summary.Append(CultureInfo.InvariantCulture, $"| Accepted by | {release.AcceptedBy} |\n");
    }

    summary.Append('\n');

    foreach (string note in notes)
    {
        summary.Append(CultureInfo.InvariantCulture, $"- {note}\n");
    }

    if (problems.Count > 0)
    {
        summary.Append(CultureInfo.InvariantCulture, $"\n**Not cut: {problems.Count} problem(s).** No tag is created.\n\n");

        foreach (string problem in problems)
        {
            summary.Append(CultureInfo.InvariantCulture, $"- {problem}\n");
        }

        Summary();

        // A real cut stops here. A dry run goes on to the gates and the
        // tagging identity, so that one run shows everything that stands in
        // the way; its last step fails on `problems` (release.yml).
        if (!(dryRun || landing) || resolution is null)
        {
            Output("count", "0");
            return result;
        }
    }
    else
    {
        summary.Append(CultureInfo.InvariantCulture, $"\nThe descriptor is valid; `{release.Version}` {verb} tagged on `{resolution!.Sha[..12]}` once every gate passes at that commit.\n");
        Summary();
    }

    Output("problems", problems.Count.ToString(CultureInfo.InvariantCulture));
    Output("count", "1");
    Output("version", release.Version!);
    Output("sha", resolution.Sha);
    Output("message", ReleaseFormat.TagMessage(release));
    Output("prerelease", ReleaseFormat.IsPrerelease(release.Version!) ? "true" : "false");
    Output("previous", resolution.Previous ?? "");
    Output("issues", string.Join(' ', resolution.Issues));
    return 0;
}

// --- --draft -------------------------------------------------------------------------

static int Draft(Repository repository, string requested)
{
    string version = requested.StartsWith('v') ? requested : "v" + requested;

    if (!ReleaseFormat.Version.IsMatch(version))
    {
        Console.Error.WriteLine($"release: '{requested}' is not v<SemVer 2.0.0>.");
        return 2;
    }

    string sha = repository.ResolveCommit("HEAD")!;
    string? previous = repository.PreviousTag(sha);
    Dictionary<string, string> adrs = repository.Adrs(sha);
    Dictionary<string, string> before = previous is null ? [] : repository.Adrs(previous);
    // By key alone: a superseded ruling moves to its new set under the same
    // key, and is not new (docs/decisions/README.md).
    HashSet<string> keysBefore = previous is null ? [] : [.. repository.LedgerKeys(previous).Select(KeyOf)];
    List<string> keys = [.. repository.LedgerKeys(sha).Where(key => !keysBefore.Contains(KeyOf(key))).Order(StringComparer.Ordinal)];

    StringBuilder draft = new();
    draft.Append("# A release descriptor (docs/releases.md). Save as releases/").Append(version).Append(".yaml.\n");
    draft.Append("format: 2\n");
    draft.Append(CultureInfo.InvariantCulture, $"version: {version}\n");
    draft.Append("title: <one line, no version>\n");
    draft.Append(CultureInfo.InvariantCulture, $"date: {DateTime.UtcNow:yyyy-MM-dd}\n");
    draft.Append("basis:\n");
    draft.Append("  - issue: <the milestone issue, closed by a commit in this release>\n");
    draft.Append(CultureInfo.InvariantCulture, $"  - storage-format: {repository.StorageFormat(sha)}\n");

    if (repository.DeltaFormat(sha) is int deltaFormat)
    {
        draft.Append(CultureInfo.InvariantCulture, $"  - delta-format: {deltaFormat}\n");
    }

    foreach (string number in adrs.Keys.Where(number => !before.ContainsKey(number)).Order(StringComparer.Ordinal))
    {
        draft.Append(CultureInfo.InvariantCulture, $"  - adr: \"{number}\"\n");
    }

    draft.Append(CultureInfo.InvariantCulture, $"# Ledger keys first shipped since {previous ?? "the first commit"} ({keys.Count}), for information; basis lists ADRs, not keys:\n");

    foreach (string key in keys)
    {
        draft.Append(CultureInfo.InvariantCulture, $"#   {key}\n");
    }

    draft.Append("# Every artefact's SBOM digest (ADR 0224 point 7), written after a restore. This rewrites the block\n");
    draft.Append("# and sets date: to the day it ran, which is the SBOMs' creation time (docs/releases.md rule 3):\n");
    draft.Append(CultureInfo.InvariantCulture, $"#   dotnet run eng/release.cs -- --sbom {version} --syft <syft v1.54.0> --binary <rid>...\n");
    draft.Append("# publish.yml checks every line before anything is pushed.\n");
    draft.Append("sbom:\n");
    draft.Append("  - <kind: name sha256:digest, from sbom.txt>\n");
    draft.Append("accepted-by: mailto:<the human who approves the pull request>\n");
    draft.Append("summary: |\n  <the release notes, written: what a consumer of the packages needs to know>\n");
    Console.Write(draft.ToString());
    return 0;
}

static string KeyOf(string qualified) => qualified[(qualified.LastIndexOf('.') + 1)..];

// --- --notes -----------------------------------------------------------------------

static int Notes(Repository repository, string releasesPath, string requested, string? into)
{
    string version = requested.StartsWith('v') ? requested : "v" + requested;
    string path = Path.Combine(releasesPath, version + ".yaml");

    if (into is null)
    {
        Console.Error.WriteLine("release: --notes needs --into <dir>.");
        return 2;
    }

    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"release: {version} has no descriptor at {repository.Relative(path)}; a tag is cut from one (ADR 0102).");
        return 1;
    }

    List<string> problems = [];
    Descriptor descriptor = ReleaseFormat.Parse(path, File.ReadAllText(path), problems);
    ReleaseFormat.CheckShape(descriptor, problems);
    string? projectUrl = ReleaseFormat.ReadProjectUrl(repository.Root);

    if (problems.Count > 0 || projectUrl is null)
    {
        problems.ForEach(problem => Console.Error.WriteLine($"  {problem}"));
        Console.Error.WriteLine("release: the descriptor is not valid, or there is no PackageProjectUrl.");
        return 1;
    }

    string? tagged = repository.ResolveCommit($"refs/tags/{version}");
    string? previous = tagged is null ? null : repository.PreviousTag(tagged + "^");

    Directory.CreateDirectory(into);
    File.WriteAllText(Path.Combine(into, "notes.md"), ReleaseFormat.Notes(descriptor, previous, projectUrl));
    File.WriteAllText(Path.Combine(into, "title.txt"), ReleaseFormat.TagMessage(descriptor));
    File.WriteAllText(Path.Combine(into, "prerelease.txt"), ReleaseFormat.IsPrerelease(version) ? "true" : "false");
    Console.WriteLine($"ok  {version}: notes, title and prerelease written to {into}");
    return 0;
}

// --- --fixtures ----------------------------------------------------------------------

// Each directory under the root is a case: releases/, optionally CHANGELOG.md,
// and expect.txt, one line per finding the check must report. Every case must
// fail, and say each of them.
static async Task<int> Fixtures(Repository repository, string root)
{
    List<string> failures = [];
    string[] cases = [.. Directory.GetDirectories(root).Where(directory => File.Exists(Path.Combine(directory, "expect.txt"))).Order(StringComparer.Ordinal)];

    foreach (string directory in cases)
    {
        string name = Path.GetFileName(directory);
        StringWriter output = new();
        int exit = await Check(repository, Path.Combine(directory, "releases"), Path.Combine(directory, "CHANGELOG.md"), ResolveBase(repository), isFixture: true, output, online: false);
        string said = output.ToString();
        string[] expected = [.. File.ReadAllLines(Path.Combine(directory, "expect.txt")).Where(line => line.Trim().Length > 0 && !line.StartsWith('#'))];
        string[] missing = [.. expected.Where(line => !said.Contains(line.Trim(), StringComparison.Ordinal))];

        if (exit == 1 && missing.Length == 0)
        {
            Console.WriteLine($"ok   {name}: fails, saying {string.Join("; ", expected.Select(line => $"'{line.Trim()}'"))}");
        }
        else
        {
            failures.Add(name);
            Console.WriteLine($"FAIL {name}: exit {exit}{(missing.Length == 0 ? "" : $", without saying {string.Join("; ", missing.Select(line => $"'{line.Trim()}'"))}")}");
            Console.WriteLine(said);
        }
    }

    if (cases.Length == 0)
    {
        Console.Error.WriteLine($"release: no cases under {root}.");
        return 2;
    }

    Console.WriteLine(failures.Count == 0
        ? $"ok  every one of {cases.Length} failing release fixture(s) fails, for its own reason"
        : $"FAIL: {failures.Count} fixture(s) did not fail as expected: {string.Join(", ", failures)}");
    return failures.Count == 0 ? 0 : 1;
}

// --- --closed-fixtures (#358) ----------------------------------------------------------

// A landed descriptor is closed whether or not its tag exists. Each case
// builds a scratch repository: a main whose v0.1.0 is cut and whose v0.2.0 has
// landed, a branch, and the verdict expected; every case is judged three ways,
// with every tag, with all but the newest, and with none, and must give the
// same verdict each time (tests/fixtures/release-closed/README.md).
static async Task<int> ClosedFixtures()
{
    string root = Path.Combine(Path.GetTempPath(), $"varve-release-closed-{Environment.ProcessId}");
    List<string> failures = [];
    int ran = 0;

    try
    {
        foreach (ClosedCase fixture in ClosedCase.All)
        {
            string directory = Path.Combine(root, fixture.Name);
            ScratchRepository scratch = ScratchRepository.Create(directory, tagSecond: fixture.SecondTagged);
            fixture.Branch(scratch);
            Repository repository = new(directory);

            foreach ((string how, Action<ScratchRepository> tags) in (ValueTuple<string, Action<ScratchRepository>>[])[
                ("every tag", static _ => { }),
                ("all but the newest tag", static scratch => scratch.DropNewestTag()),
                ("no tag", static scratch => scratch.DropTags())])
            {
                ran++;
                scratch.RestoreTags();
                tags(scratch);
                StringWriter output = new();
                string here = Directory.GetCurrentDirectory();
                Directory.SetCurrentDirectory(directory);
                int exit;

                try
                {
                    exit = await Check(repository, Path.Combine(directory, "releases"), Path.Combine(directory, "CHANGELOG.md"), "main", isFixture: false, output, online: false);
                }
                finally
                {
                    Directory.SetCurrentDirectory(here);
                }

                string said = output.ToString();
                string[] missing = [.. fixture.Says.Where(line => !said.Contains(line, StringComparison.Ordinal))];
                string[] present = [.. fixture.NeverSays.Where(line => said.Contains(line, StringComparison.Ordinal))];

                if (exit == fixture.Exit && missing.Length == 0 && present.Length == 0)
                {
                    Console.WriteLine($"ok   {fixture.Name}, {how}: exit {exit}{(fixture.Says.Length == 0 ? "" : $", saying {string.Join("; ", fixture.Says.Select(line => $"'{line}'"))}")}");
                }
                else
                {
                    failures.Add($"{fixture.Name} ({how})");
                    Console.WriteLine($"FAIL {fixture.Name}, {how}: exit {exit}, expected {fixture.Exit}"
                        + (missing.Length == 0 ? "" : $"; did not say {string.Join("; ", missing.Select(line => $"'{line}'"))}")
                        + (present.Length == 0 ? "" : $"; said {string.Join("; ", present.Select(line => $"'{line}'"))}"));
                    Console.WriteLine(said);
                }
            }
        }

        // --proposed --release names a version main already holds: the
        // release workflow's call for a cut retried by hand.
        {
            ran++;
            string directory = Path.Combine(root, "proposed-release");
            ScratchRepository.Create(directory, tagSecond: false);
            Repository repository = new(directory);
            StringWriter listed = new();
            TextWriter console = Console.Out;
            string here = Directory.GetCurrentDirectory();
            Directory.SetCurrentDirectory(directory);
            Console.SetOut(listed);
            int plain = ListProposed(repository, Path.Combine(directory, "releases"), "main", release: null);
            string none = listed.ToString();
            listed.GetStringBuilder().Clear();
            int named = ListProposed(repository, Path.Combine(directory, "releases"), "main", release: "v0.2.0");
            Console.SetOut(console);
            Directory.SetCurrentDirectory(here);
            string one = listed.ToString().Trim();

            if (plain == 0 && none.Length == 0 && named == 0 && one == "releases/v0.2.0.yaml")
            {
                Console.WriteLine("ok   proposed-release: on main, --proposed lists nothing, and --release v0.2.0 lists releases/v0.2.0.yaml");
            }
            else
            {
                failures.Add("proposed-release");
                Console.WriteLine($"FAIL proposed-release: exits {plain} and {named}; lists '{none.Trim()}' and '{one}'");
            }
        }
    }
    finally
    {
        try
        {
            Directory.Delete(root, recursive: true);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    Console.WriteLine(failures.Count == 0
        ? $"ok  every closed-descriptor fixture gives its verdict, with every tag, some and none ({ran} judgement(s))"
        : $"FAIL: {failures.Count} judgement(s) did not give their verdict: {string.Join(", ", failures)}");
    return failures.Count == 0 ? 0 : 1;
}

// --- helpers ---------------------------------------------------------------------------

// The base of a pull request or push, worked out as eng/issue-refs.cs does.
static string? ResolveBase(Repository repository)
{
    string? prBase = Environment.GetEnvironmentVariable("GITHUB_BASE_REF");

    if (!string.IsNullOrEmpty(prBase))
    {
        return $"origin/{prBase}";
    }

    string? before = Environment.GetEnvironmentVariable("GITHUB_EVENT_BEFORE");
    bool toMain = Environment.GetEnvironmentVariable("GITHUB_REF") == "refs/heads/main";

    if (toMain && !string.IsNullOrEmpty(before))
    {
        return before.Trim('0').Length > 0 && repository.Exists(before) ? before : null;
    }

    return repository.Exists("origin/main") ? "origin/main" : repository.Exists("main") ? "main" : null;
}

// --- --sbom ------------------------------------------------------------------------

static int Sbom(Repository repository, string releasesPath, string requested, string? today, string? from, string? output, List<string> sbomArguments, bool regenerateChangelog)
{
    string version = requested.StartsWith('v') ? requested : "v" + requested;
    string path = Path.Combine(releasesPath, version + ".yaml");

    if (!File.Exists(path))
    {
        Console.Error.WriteLine($"release: no descriptor at {repository.Relative(path)}.");
        return 2;
    }

    // Closed once main holds it, tagged or not (#358).
    string? baseRef = ResolveBase(repository);

    if (baseRef is null || !repository.Exists(baseRef))
    {
        Console.Error.WriteLine("release: --sbom needs a base to tell whether main holds the version (fetch main); no tag stands in for that.");
        return 2;
    }

    if (new ReleaseHistory(repository, baseRef).Holds(version))
    {
        Console.Error.WriteLine($"release: {baseRef} holds {version}, so it is closed, tagged or not; a landed descriptor is never edited, and a correction is a new version (docs/releases.md rule 9).");
        return 1;
    }

    string day = today ?? DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    if (!DateOnly.TryParseExact(day, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _))
    {
        Console.Error.WriteLine($"release: --today '{day}' is not yyyy-mm-dd.");
        return 2;
    }

    if (from is not null && output is not null)
    {
        Console.Error.WriteLine("release: --from reads SBOMs already written and --out names where to write them; give one.");
        return 2;
    }

    string directory = from ?? output ?? Path.Combine(repository.Root, "artifacts", "sbom");
    if (from is null)
    {
        List<string> generate = ["run", "eng/sbom.cs", "--", "--version", version[1..], "--created", day, "--out", directory, .. sbomArguments];
        Console.WriteLine($"$ dotnet {string.Join(' ', generate)}");
        if (RunProcess("dotnet", generate) != 0)
        {
            Console.Error.WriteLine("release: eng/sbom.cs failed; the descriptor is unchanged.");
            return 1;
        }
    }

    (string? rewritten, string? refusal) = SbomRewrite.Apply(File.ReadAllText(path), directory, day);
    if (rewritten is null)
    {
        Console.Error.WriteLine($"release: {repository.Relative(path)}: {refusal}");
        return 1;
    }

    File.WriteAllText(path, rewritten);
    Console.WriteLine($"release: {repository.Relative(path)}: the sbom: block rewritten, and date: {day}.");

    if (!regenerateChangelog)
    {
        Console.WriteLine("release: --releases is not releases/, so CHANGELOG.md is left as it is.");
        return 0;
    }

    List<string> changelog = ["run", "eng/changelog.cs", "--", "--release", version];
    Console.WriteLine($"$ dotnet {string.Join(' ', changelog)}");
    return RunProcess("dotnet", changelog) == 0 ? 0 : 1;
}

static int RunProcess(string file, List<string> arguments)
{
    ProcessStartInfo start = new() { FileName = file, UseShellExecute = false };
    foreach (string argument in arguments)
    {
        start.ArgumentList.Add(argument);
    }

    using Process process = Process.Start(start) ?? throw new InvalidOperationException($"could not start {file}");
    process.WaitForExit();
    return process.ExitCode;
}

static int SbomFixtures(string directory)
{
    int wrong = 0;
    string[] cases = [.. Directory.GetDirectories(directory).Order(StringComparer.Ordinal)];
    foreach (string folder in cases)
    {
        string name = Path.GetFileName(folder);
        string day = File.ReadAllText(Path.Combine(folder, "today.txt")).Trim();
        (string? rewritten, string? refusal) = SbomRewrite.Apply(File.ReadAllText(Path.Combine(folder, "descriptor.yaml")), Path.Combine(folder, "sbom"), day);
        bool expected = name.StartsWith("pass-", StringComparison.Ordinal);
        string expectedPath = Path.Combine(folder, "expected.yaml");
        bool right = expected
            ? rewritten is not null && File.Exists(expectedPath) && rewritten == File.ReadAllText(expectedPath).ReplaceLineEndings("\n")
            : rewritten is null;
        wrong += right ? 0 : 1;
        Console.WriteLine((right ? "ok   " : "FAIL ") + name + ": " + (refusal ?? $"rewritten, date: {day}"));
    }

    Console.WriteLine(cases.Length + " cases, " + wrong + " judged wrong");
    return cases.Length > 0 && wrong == 0 ? 0 : 1;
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

sealed record Resolution(string Sha, string? Previous, IReadOnlyList<int> Issues);

sealed record CommitInfo(string Sha, string AuthorEmail, string Message);

sealed class GitException(string message) : Exception(message);

// The releases a commit holds (#358, ADR 0102 amended 2026-12-08): every
// descriptor in its releases/, closed whether or not its tag exists. What
// they shipped, and where the next release's range starts, are read from
// them and from the history, never from a tag.
sealed class ReleaseHistory
{
    private readonly Repository repository;
    private readonly Dictionary<string, Descriptor> held = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string?> boundaries = new(StringComparer.Ordinal);

    public ReleaseHistory(Repository repository, string reference, string? except = null)
    {
        this.repository = repository;
        Ref = reference;

        foreach (string file in repository.List(reference, ReleaseFormat.Directory).Where(static name => name.EndsWith(".yaml", StringComparison.Ordinal)))
        {
            string relative = $"{ReleaseFormat.Directory}/{file}";
            Descriptor descriptor = ReleaseFormat.Parse(relative, repository.Show(reference, relative) ?? "", []);
            string version = Path.GetFileNameWithoutExtension(file);

            if (version != except)
            {
                held[version] = descriptor;
            }
        }
    }

    public string Ref { get; }

    public int Count => held.Count;

    public bool Holds(string version) => held.ContainsKey(version);

    public string? Newest => held.Keys.Where(static version => ReleaseFormat.Version.IsMatch(version))
        .OrderByDescending(static version => version, Comparer<string>.Create(ReleaseFormat.Compare)).FirstOrDefault();

    // The releases held that come before a version, oldest first.
    public IReadOnlyList<Descriptor> Before(string version) =>
        [.. held.Where(pair => ReleaseFormat.Version.IsMatch(pair.Key) && ReleaseFormat.Compare(pair.Key, version) < 0)
            .OrderBy(static pair => pair.Key, Comparer<string>.Create(ReleaseFormat.Compare))
            .Select(static pair => pair.Value with { Version = pair.Key })];

    // What the releases shipped: the ADRs at the newest one pinned to a
    // commit (a record, or a retro-cut), and every later one's adr: lines,
    // each checked complete when it landed.
    public HashSet<string> ShippedAdrs(IReadOnlyList<Descriptor> earlier)
    {
        int pinned = -1;

        for (int i = earlier.Count - 1; i >= 0 && pinned < 0; i--)
        {
            if (earlier[i].Commit is not null)
            {
                pinned = i;
            }
        }

        HashSet<string> shipped = pinned < 0 ? [] : [.. repository.Adrs(earlier[pinned].Commit!).Keys];

        foreach (Descriptor release in earlier.Skip(pinned + 1))
        {
            shipped.UnionWith(release.Basis.Where(static line => line.Kind == "adr").Select(static line => line.Value));
        }

        return shipped;
    }

    // Where the range after a release starts: its `commit:` when it pins
    // one, else the merge base of every commit that added its file. Each
    // of those holds the descriptor, so the merge base is an ancestor of the
    // cut, and the range never loses a commit the release did not ship.
    public string? Boundary(Descriptor release)
    {
        if (release.Commit is not null)
        {
            return repository.ResolveCommit(release.Commit);
        }

        string version = release.Version!;

        if (!boundaries.TryGetValue(version, out string? boundary))
        {
            List<string> adders = repository.Adders(Ref, $"{ReleaseFormat.Directory}/{version}.yaml");
            boundary = adders.Count switch
            {
                0 => null,
                1 => adders[0],
                _ => repository.MergeBase([.. adders]),
            };
            boundaries[version] = boundary;
        }

        return boundary;
    }

    // A closed descriptor is never edited or deleted (#358): HEAD's bytes are
    // the base's, or HEAD lacks it only because it has not merged main since
    // main gained it. eng/land.cs writes no descriptor, so nothing is exempt.
    public IEnumerable<string> EditsOfClosed(string head)
    {
        string? mergeBase = repository.MergeBase(Ref, head);

        foreach ((string version, Descriptor _) in held.OrderBy(static pair => pair.Key, StringComparer.Ordinal))
        {
            string path = $"{ReleaseFormat.Directory}/{version}.yaml";
            string? ours = repository.Blob(head, path);

            if (ours is null ? mergeBase is not null && repository.Blob(mergeBase, path) is not null : ours != repository.Blob(Ref, path))
            {
                yield return $"{path}: {Ref} holds {version}, so it is closed, tagged or not; a landed descriptor is never "
                    + $"{(ours is null ? "deleted" : "edited")}, and a correction is a new version (docs/releases.md rule 9). "
                    + "A branch's new ADRs belong to the next release.";
            }
        }
    }
}

// The clone, read through git. Every path is read at a commit, never from the
// working tree, so a retro-cut is judged by what it pins.
sealed class Repository(string root)
{
    public const string FormatVersionPath = "src/Varve.Store/Log/FormatVersion.cs";

    public const string DeltaFormatPath = "src/Varve.Delta/DeltaFormat.cs";

    public string Root { get; } = root;

    public string Relative(string path) =>
        path.StartsWith(Root + Path.DirectorySeparatorChar, StringComparison.Ordinal) ? path[(Root.Length + 1)..].Replace('\\', '/') : path;

    public HashSet<string> Tags() =>
        [.. Run("tag", "--list", "v*").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)];

    public bool Exists(string reference) => Try("rev-parse", "--verify", "--quiet", reference + "^{commit}").Exit == 0;

    public string? ResolveCommit(string reference)
    {
        (int exit, string output) = Try("rev-parse", "--verify", "--quiet", reference + "^{commit}");
        return exit == 0 ? output.Trim() : null;
    }

    public bool IsAncestor(string ancestor, string descendant) => Try("merge-base", "--is-ancestor", ancestor, descendant).Exit == 0;

    // The newest v* tag reachable from the commit, by the history.
    public string? PreviousTag(string commit)
    {
        (int exit, string output) = Try("describe", "--tags", "--abbrev=0", "--match", "v*", commit);
        return exit == 0 ? output.Trim() : null;
    }

    public List<(string Status, string File)> Changes(string from, string to, string directory) =>
        [.. Run("diff", "--name-status", "--no-renames", $"{from}...{to}", "--", directory)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('\t'))
            .Where(parts => parts.Length == 2)
            .Select(parts => (parts[0].Trim(), parts[1].Trim()))];

    public bool IsShallow() => Run("rev-parse", "--is-shallow-repository").Trim() == "true";

    // The blob a path names at a commit, or null when the commit lacks it.
    public string? Blob(string commit, string path)
    {
        (int exit, string output) = Try("rev-parse", "--verify", "--quiet", $"{commit}:{path}");
        return exit == 0 ? output.Trim() : null;
    }

    public string? MergeBase(params string[] commits)
    {
        (int exit, string output) = Try(["merge-base", .. commits.Length > 2 ? ["--octopus"] : Array.Empty<string>(), .. commits]);
        return exit == 0 ? output.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim() : null;
    }

    // Every commit that adds a path: it holds the path and no parent does.
    // A descriptor added on two branches, both merged, has two.
    public List<string> Adders(string reference, string path)
    {
        List<string> adders = [];

        foreach (string line in Run("rev-list", "--full-history", "--parents", reference, "--", path).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            string[] ids = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            if (Blob(ids[0], path) is not null && ids.Skip(1).All(parent => Blob(parent, path) is null))
            {
                adders.Add(ids[0]);
            }
        }

        return adders;
    }

    public List<string> List(string commit, string directory) =>
        Try("ls-tree", "--name-only", $"{commit}:{directory}") is (0, string listed)
            ? [.. listed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)]
            : [];

    public List<CommitInfo> Commits(params string[] range) =>
        [.. Run(["log", "--no-merges", "--format=%x01%H%x02%ae%x02%B", .. range])
            .Split('\u0001', StringSplitOptions.RemoveEmptyEntries)
            .Select(record => record.Split('\u0002'))
            .Where(parts => parts.Length == 3)
            .Select(parts => new CommitInfo(parts[0].Trim(), parts[1].Trim(), parts[2]))];

    // The tree of a commit, for the status check.
    public StatusTree TreeAt(string commit) => new(
        path => Show(commit, path),
        directory => Try("ls-tree", "-r", "--name-only", commit, "--", directory) is (0, string listed)
            ? listed.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            : []);

    public string? Show(string commit, string path)
    {
        (int exit, string output) = Try("show", $"{commit}:{path}");
        return exit == 0 ? output : null;
    }

    // ADR number to file name, at a commit.
    public Dictionary<string, string> Adrs(string commit)
    {
        Dictionary<string, string> adrs = new(StringComparer.Ordinal);

        foreach (string file in Run("ls-tree", "--name-only", $"{commit}:docs/adr").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            Match match = Regex.Match(file, @"^(?<number>\d{4})-.+\.md$", RegexOptions.CultureInvariant);

            if (match.Success)
            {
                adrs[match.Groups["number"].Value] = file;
            }
        }

        return adrs;
    }

    // Accepted: the first line of its Status section says so (ADR 0001's form).
    public bool IsAccepted(string commit, string file)
    {
        string? text = Show(commit, $"docs/adr/{file}");

        if (text is null)
        {
            return false;
        }

        string[] lines = text.ReplaceLineEndings("\n").Split('\n');
        int status = Array.FindIndex(lines, line => line.Trim() == "## Status");

        if (status < 0)
        {
            return false;
        }

        string? first = lines.Skip(status + 1).FirstOrDefault(line => line.Trim().Length > 0);
        return first is not null && Regex.IsMatch(first, @"^\**Accepted\b", RegexOptions.CultureInvariant);
    }

    public int? StorageFormat(string commit)
    {
        string? text = Show(commit, FormatVersionPath);
        Match match = text is null ? Match.Empty : Regex.Match(text, @"\bCurrent\s*=>\s*new\((?<value>\d+)\)", RegexOptions.CultureInvariant);
        return match.Success ? int.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture) : null;
    }

    // DeltaFormat.Current at a commit, or null where the file is absent or
    // says no version (HasDeltaFormat tells the two apart).
    public int? DeltaFormat(string commit)
    {
        string? text = Show(commit, DeltaFormatPath);
        Match match = text is null ? Match.Empty : Regex.Match(text, @"\bCurrent\s*=>\s*new\((?<value>\d+)\)", RegexOptions.CultureInvariant);
        return match.Success ? int.Parse(match.Groups["value"].Value, CultureInfo.InvariantCulture) : null;
    }

    public bool HasDeltaFormat(string commit) => Show(commit, DeltaFormatPath) is not null;

    // Every ledger key at a commit, as <set>.<Key>; information for --draft.
    public HashSet<string> LedgerKeys(string commit)
    {
        HashSet<string> keys = new(StringComparer.Ordinal);

        foreach (string file in Run("ls-tree", "--name-only", $"{commit}:docs/decisions").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!file.EndsWith(".md", StringComparison.Ordinal) || file == "README.md")
            {
                continue;
            }

            string text = Show(commit, $"docs/decisions/{file}") ?? "";
            string set = Regex.Match(text, @"(?m)^set:\s*(?<set>\S+)", RegexOptions.CultureInvariant).Groups["set"].Value;

            foreach (Match key in Regex.Matches(text, @"(?m)^\s+-\s+key:\s*(?<key>\w+)", RegexOptions.CultureInvariant))
            {
                keys.Add($"{set}.{key.Groups["key"].Value}");
            }
        }

        return keys;
    }

    // The integration id ruleset 1 pins a required check to, as eng/agent-review.cs reads it.
    public long? PinnedIntegration(string name)
    {
        string path = Path.Combine(Root, ".github", "repo-standard.yaml");
        string[] lines = File.Exists(path) ? File.ReadAllLines(path) : [];

        for (int i = 0; i < lines.Length; i++)
        {
            Match context = Regex.Match(lines[i], @"^\s*-\s*context:\s*(?<name>.+?)\s*$", RegexOptions.CultureInvariant);

            if (!context.Success || context.Groups["name"].Value.Trim('"', '\'') != name)
            {
                continue;
            }

            for (int j = i + 1; j < lines.Length && !Regex.IsMatch(lines[j], @"^\s*-\s", RegexOptions.CultureInvariant); j++)
            {
                Match id = Regex.Match(lines[j], @"^\s*integration_id:\s*(?<id>\d+)\s*$", RegexOptions.CultureInvariant);

                if (id.Success)
                {
                    return long.Parse(id.Groups["id"].Value, CultureInfo.InvariantCulture);
                }
            }
        }

        return null;
    }

    private string Run(params string[] arguments)
    {
        (int exit, string output) = Try(arguments);
        return exit == 0 ? output : throw new GitException($"git {string.Join(' ', arguments)} failed; a release needs the full history and the tags (fetch-depth: 0)");
    }

    private (int Exit, string Output) Try(params string[] arguments)
    {
        ProcessStartInfo start = new()
        {
            FileName = "git",
            WorkingDirectory = Root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new GitException("could not start git");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        _ = error.Result;
        return (process.ExitCode, output);
    }
}

// The repository's REST API, read as data.
sealed class Api
{
    private readonly HttpClient client = new();
    private readonly string root;

    public Api(string token, string repository)
    {
        string api = Environment.GetEnvironmentVariable("GITHUB_API_URL") ?? "https://api.github.com";
        root = $"{api.TrimEnd('/')}/repos/{repository}/";
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("varve-release", "1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
    }

    public async Task<JsonDocument?> TryGet(string path)
    {
        using HttpResponseMessage response = await client.GetAsync(root + path);
        return response.IsSuccessStatusCode ? JsonDocument.Parse(await response.Content.ReadAsStringAsync()) : null;
    }
}

// The rewrite itself, over text, so that the fixtures can judge it.
static class SbomRewrite
{
    static readonly Regex DateLine = new(@"^date:[ \t]*\S*[ \t]*$", RegexOptions.Multiline | RegexOptions.CultureInvariant);

    // The descriptor with its sbom: block replaced by <directory>/sbom.txt and
    // its date: set to day, or why not.
    public static (string? Rewritten, string? Refusal) Apply(string descriptor, string directory, string day)
    {
        string text = descriptor.ReplaceLineEndings("\n");
        string sbomTxt = Path.Combine(directory, "sbom.txt");
        if (!File.Exists(sbomTxt))
        {
            return (null, $"no sbom.txt in {directory}; run eng/sbom.cs first, or drop --from.");
        }

        string expectedCreated = day + "T00:00:00Z";
        foreach (string document in Directory.EnumerateFiles(directory, "*.spdx.json", SearchOption.AllDirectories).Order(StringComparer.Ordinal))
        {
            using JsonDocument spdx = JsonDocument.Parse(File.ReadAllText(document));
            string? created = spdx.RootElement.TryGetProperty("creationInfo", out JsonElement info) && info.TryGetProperty("created", out JsonElement value) ? value.GetString() : null;
            if (created != expectedCreated)
            {
                return (null, $"{Path.GetRelativePath(directory, document)} was created at {created ?? "no time"}, not {expectedCreated}; the digests and the date must be written on the same day (ADR 0224 point 2).");
            }
        }

        if (DateLine.Matches(text).Count != 1)
        {
            return (null, "the descriptor has no single date: line.");
        }

        List<string> lines = [.. text.Split('\n')];
        int start = lines.IndexOf("sbom:");
        if (start < 0)
        {
            return (null, "the descriptor has no sbom: block, so its digests and date stay as they are (format 1).");
        }

        int end = start + 1;
        while (end < lines.Count && lines[end].StartsWith("  ", StringComparison.Ordinal))
        {
            end++;
        }

        string[] block = File.ReadAllText(sbomTxt).ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (block.Length == 0 || block.Any(static line => !line.StartsWith("  - ", StringComparison.Ordinal)))
        {
            return (null, "sbom.txt is empty, or a line is not `  - <kind>: <name> sha256:<digest>`.");
        }

        lines.RemoveRange(start + 1, end - start - 1);
        lines.InsertRange(start + 1, block);
        return (DateLine.Replace(string.Join('\n', lines), "date: " + day), null);
    }
}

// One case of --closed-fixtures: how the branch is made from main, and what
// the check must answer.
sealed record ClosedCase(string Name, bool SecondTagged, Action<ScratchRepository> Branch, int Exit, string[] Says, string[] NeverSays)
{
    private const string Closed = "main holds v0.2.0, so it is closed, tagged or not";

    public static readonly ClosedCase[] All =
    [
        // #345's case: main holds v0.2.0 with no tag, and the branch adds an ADR.
        new("new-adr-while-untagged", false, static scratch => scratch.Branch("topic").Adr("0003").Commit("docs(adr): 0003", "Refs #3"),
            0, ["0 proposed"], ["v0.2.0.yaml", "not in basis"]),
        // The fix the old gate asked for: add the ADR to the landed descriptor.
        new("edit-of-untagged", false, static scratch => scratch.Branch("topic").Adr("0003").AddBasisLine("v0.2.0", "  - adr: \"0003\"").Commit("chore(release): 0003 in v0.2.0", "Refs #3"),
            1, [Closed, "is never edited"], ["not in basis"]),
        new("edit-of-tagged", true, static scratch => scratch.Branch("topic").AddBasisLine("v0.2.0", "  - issue: 3").Commit("chore(release): #3 in v0.2.0", "Refs #3"),
            1, [Closed, "is never edited"], []),
        new("delete-of-untagged", false, static scratch => scratch.Branch("topic").Delete("releases/v0.2.0.yaml").Commit("chore: drop v0.2.0", "Refs #3"),
            1, [Closed, "is never deleted"], []),
        // The next release, proposed after the cut and before it: the boundary
        // is the descriptor main holds, not a tag.
        new("next-release-after-cut", true, static scratch => scratch.Branch("next").Adr("0003").Commit("docs(adr): 0003", "Closes #3").Release("v0.3.0", 3, "0003").Commit("release: v0.3.0", "Refs #3"),
            0, ["1 proposed", "v0.3.0 would be cut at", "after v0.2.0"], ["ADR 0002"]),
        new("next-release-while-untagged", false, static scratch => scratch.Branch("next").Adr("0003").Commit("docs(adr): 0003", "Closes #3").Release("v0.3.0", 3, "0003").Commit("release: v0.3.0", "Refs #3"),
            0, ["1 proposed", "after v0.2.0"], ["ADR 0002", "ADR 0001"]),
        new("next-release-missing-adr", false, static scratch => scratch.Branch("next").Adr("0003").Adr("0004").Commit("docs(adr): 0003 and 0004", "Closes #3").Release("v0.3.0", 3, "0003").Commit("release: v0.3.0", "Refs #3"),
            1, ["ADR 0004 is first shipped by v0.3.0 and is not in basis"], ["ADR 0002 is first shipped", "ADR 0003 is first shipped"]),
        new("next-release-reuses-issue", false, static scratch => scratch.Branch("next").Adr("0003").Commit("docs(adr): 0003", "Refs #3").Release("v0.3.0", 2, "0003").Commit("release: v0.3.0", "Refs #2"),
            1, ["#2 is in v0.2.0's basis already"], []),
    ];
}

// A scratch git repository for the fixtures: main carries v0.1.0 (cut, and
// tagged) and v0.2.0 (landed; tagged or not), with ADRs 0001 and 0002.
sealed class ScratchRepository
{
    private readonly string root;
    private readonly List<(string Tag, string Commit)> tags = [];

    private ScratchRepository(string root) => this.root = root;

    public static ScratchRepository Create(string root, bool tagSecond)
    {
        if (Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }

        Directory.CreateDirectory(root);
        ScratchRepository scratch = new(root);
        scratch.Git("init", "--quiet", "--initial-branch=main");
        scratch.Write(Repository.FormatVersionPath, "static class FormatVersion { public static FormatVersion Current => new(1); }\n");
        scratch.Write(IdentityMap.RelativePath, File.ReadAllText(Path.Combine(FindRoot(), IdentityMap.RelativePath)));
        scratch.Adr("0001").Commit("docs(adr): 0001", "Closes #1");
        scratch.Release("v0.1.0", 1, "0001").Commit("release: v0.1.0", "Refs #1");
        scratch.Tag("v0.1.0");
        scratch.Adr("0002").Commit("docs(adr): 0002", "Closes #2");
        scratch.Release("v0.2.0", 2, "0002").Commit("release: v0.2.0", "Refs #2");

        if (tagSecond)
        {
            scratch.Tag("v0.2.0");
        }

        return scratch;
    }

    public ScratchRepository Branch(string name)
    {
        Git("checkout", "--quiet", "-b", name);
        return this;
    }

    public ScratchRepository Adr(string number)
    {
        Write($"docs/adr/{number}-decision-{number}.md", $"# ADR {number}\n\n## Status\n\nAccepted\n\n## Decision\n\nDecision {number}.\n");
        return this;
    }

    public ScratchRepository Release(string version, int issue, string adr)
    {
        Write($"releases/{version}.yaml",
            $"format: 1\nversion: {version}\ntitle: Milestone {issue}\ndate: 2026-12-08\nbasis:\n  - issue: {issue}\n  - storage-format: 1\n  - adr: \"{adr}\"\n"
            + $"accepted-by: mailto:emil@okkels-klein.dk\nsummary: |\n  Milestone {issue}.\n");
        return this;
    }

    public ScratchRepository AddBasisLine(string version, string line)
    {
        string path = Path.Combine(root, "releases", version + ".yaml");
        File.WriteAllText(path, File.ReadAllText(path).Replace("basis:\n", $"basis:\n{line}\n", StringComparison.Ordinal));
        return this;
    }

    public ScratchRepository Delete(string relative)
    {
        File.Delete(Path.Combine(root, relative));
        return this;
    }

    public ScratchRepository Commit(string subject, string trailer)
    {
        Git("add", "--all");
        Git("-c", "user.name=Claude (Emil)", "-c", "user.email=claude+emil@okkels-klein.dk", "commit", "--quiet", "--no-verify", "--no-gpg-sign", "-m", $"{subject}\n\n{trailer}");
        return this;
    }

    public void Tag(string name)
    {
        string commit = Git("rev-parse", "HEAD").Trim();
        tags.Add((name, commit));
        Git("tag", "--no-sign", name, commit);
    }

    public void DropNewestTag() => Git("tag", "-d", tags[^1].Tag);

    public void DropTags()
    {
        foreach ((string tag, string _) in tags)
        {
            Git("tag", "-d", tag);
        }
    }

    public void RestoreTags()
    {
        foreach ((string tag, string commit) in tags)
        {
            Git("tag", "--no-sign", "--force", tag, commit);
        }
    }

    private void Write(string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private string Git(params string[] arguments)
    {
        ProcessStartInfo start = new()
        {
            FileName = "git",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };

        foreach (string argument in (string[])["-c", "core.hooksPath=/dev/null", "-c", "tag.gpgSign=false", .. arguments])
        {
            start.ArgumentList.Add(argument);
        }

        using Process process = Process.Start(start) ?? throw new GitException("could not start git");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        return process.ExitCode == 0 ? output : throw new GitException($"git {string.Join(' ', arguments)} failed in {root}: {error.Result.Trim()}");
    }

    private static string FindRoot()
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());

        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "Varve.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("no Varve.slnx above the current directory");
    }
}
