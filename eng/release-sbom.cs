// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

// A proposed release's SBOM digests, checked against what the pull request's
// CI will build (#333; ADR 0102, amended 2026-10-27; ADR 0225).
//
//   dotnet run eng/release-sbom.cs [-- [--base <ref>] [--release <version>]
//       [--syft <syft>] [--skip-image]]
//   dotnet run eng/release-sbom.cs -- --fixtures
//
// For each proposed descriptor that has an `sbom:` block, the SBOMs are
// generated again at the descriptor's version and date, and
// `eng/sbom.cs --descriptor` holds every line to them. The Web UI bundle's
// packages must also be in the image's SBOM (ADR 0245). ci.yml's step
// *The proposed release's SBOM digests* runs this script, and so does the
// `release-sbom` job of `eng/ci.cs`. There is one definition.
//
// **Proposed** is `eng/release.cs --proposed`'s (ADR 0102, amended
// 2026-12-08, #358): a descriptor the base does not hold. This script asks
// it, and has no rule of its own.
//
// **What is built.** On a pull request, GitHub's checkout already is the
// merge of the branch with main, and that is what is checked. Locally, the
// branch alone is not what CI will read: a lockfile or a base image that main
// moved changes the digests (#308). So, outside CI, when the base is not
// already in HEAD:
//   - `git merge-tree --write-tree <base> HEAD` makes the merge;
//   - a conflict refuses, naming the paths;
//   - the merge is checked out into a scratch worktree, restored with that
//     tree's own `eng/ci.cs --only restore`, and checked there with that
//     tree's own scripts;
//   - the worktree is removed afterwards.
// HEAD is the committed state: an uncommitted change is not in the merge.
// When the base is in HEAD already, or the run is in CI, the checkout is
// checked in place. A push is checked as the commit it is.
//
// **Syft.** The `image:` line needs Syft to scan the base image. Where Syft is
// not on PATH and not given with --syft, the job fails and says so. It never
// passes in silence. `--skip-image`, by that name, checks everything but the
// image's line and prints that the line was not checked. It is refused in CI
// (GITHUB_ACTIONS=true), where Syft is installed.
//
// --fixtures builds scratch repositories and runs this script in each, with
// stand-ins for eng/sbom.cs and eng/ci.cs and the real eng/release.cs
// (tests/fixtures/release-sbom-merge/README.md).
//
// Exit codes: 0 every proposed descriptor matches, or none names SBOMs;
// 1 a digest differs, the merge conflicts, or Syft is missing; 2 could not run.

using System.Diagnostics;
using System.Text;
using System.Text.Json;

string? baseRef = null;
string? release = null;
string? syft = null;
bool skipImage = false;
bool fixtures = false;

for (int i = 0; i < args.Length; i++)
{
    string? next = i + 1 < args.Length ? args[i + 1] : null;

    switch (args[i])
    {
        case "--base" when next is not null: baseRef = next; i++; break;
        case "--release" when next is not null: release = next; i++; break;
        case "--syft" when next is not null: syft = next; i++; break;
        case "--skip-image": skipImage = true; break;
        case "--fixtures": fixtures = true; break;
        default:
            Console.Error.WriteLine($"release-sbom: '{args[i]}' is not an option (see the header of eng/release-sbom.cs).");
            return 2;
    }
}

if (fixtures)
{
    return Fixtures.Run(Path.Combine(Paths.FindRepositoryRoot(Directory.GetCurrentDirectory()), "eng", "release-sbom.cs"));
}

string repositoryRoot = Paths.FindRepositoryRoot(Directory.GetCurrentDirectory());
bool inCi = string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.Ordinal);

if (skipImage && inCi)
{
    Console.Error.WriteLine("release-sbom: --skip-image is refused in CI. CI installs Syft, and every line of a proposed descriptor is checked there, the image's among them.");
    return 2;
}

// Proposed, by the one definition, at HEAD as checked out. The merge adds
// only what main holds, which is closed, so it proposes the same files.
List<string> proposedArguments = ["run", "eng/release.cs", "--", "--proposed"];
if (baseRef is not null)
{
    proposedArguments.AddRange(["--base", baseRef]);
}

if (release is not null)
{
    proposedArguments.AddRange(["--release", release]);
}

(int listed, string proposedText) = Shell.Capture(repositoryRoot, "dotnet", proposedArguments);
if (listed != 0)
{
    Console.Error.WriteLine("release-sbom: eng/release.cs --proposed could not say which descriptors are proposed.");
    return 2;
}

List<string> proposed = [.. proposedText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
    .Where(path => File.ReadAllLines(Path.Combine(repositoryRoot, path)).Contains("sbom:", StringComparer.Ordinal))];

if (proposed.Count == 0)
{
    Console.WriteLine("ok  release-sbom: no proposed descriptor names SBOMs; nothing to generate");
    return 0;
}

Console.WriteLine($"note release-sbom: {proposed.Count} proposed descriptor(s) name SBOMs: {string.Join(", ", proposed)}");

syft ??= Shell.OnPath("syft");
if (syft is null && !skipImage)
{
    Console.Error.WriteLine("FAIL: Syft is not on PATH, so the image: line of " + string.Join(", ", proposed) + " cannot be generated, and a check without it would pass in silence.");
    Console.Error.WriteLine("      Install Syft v1.54.0, the version ci.yml installs, or give its path with --syft <syft>.");
    Console.Error.WriteLine("      To check every other line and leave the image's unchecked, pass --skip-image by name (refused in CI).");
    return 1;
}

if (skipImage)
{
    foreach (string path in proposed)
    {
        Console.WriteLine($"skip release-sbom: the image: line of {path} is NOT checked (--skip-image); CI checks it");
    }

    syft = null;
}

// Where the descriptors are checked: in place, or in the merge with the base.
string tree = repositoryRoot;
string? worktree = null;
string? effectiveBase = baseRef ?? (Shell.Succeeds(repositoryRoot, "git", ["rev-parse", "--verify", "--quiet", "origin/main^{commit}"]) ? "origin/main"
    : Shell.Succeeds(repositoryRoot, "git", ["rev-parse", "--verify", "--quiet", "main^{commit}"]) ? "main" : null);

if (inCi)
{
    Console.WriteLine(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GITHUB_BASE_REF"))
        ? "note release-sbom: in CI, on a push: the commit pushed is checked as it is"
        : "note release-sbom: in CI, on a pull request: the checkout is GitHub's merge with the base, checked in place");
}
else if (effectiveBase is null)
{
    Console.Error.WriteLine("release-sbom: no base to merge with (no origin/main or main); fetch main or give --base <ref>.");
    return 2;
}
else if (Shell.Succeeds(repositoryRoot, "git", ["merge-base", "--is-ancestor", effectiveBase, "HEAD"]))
{
    Console.WriteLine($"note release-sbom: {effectiveBase} is in HEAD already, so HEAD is what the pull request's CI builds; checked in place");
}
else
{
    (int merged, string mergeOutput) = Shell.Capture(repositoryRoot, "git", ["merge-tree", "--write-tree", "--name-only", "--no-messages", effectiveBase, "HEAD"]);
    string[] mergeLines = mergeOutput.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    if (merged == 1)
    {
        Console.Error.WriteLine($"FAIL: HEAD does not merge with {effectiveBase}; the pull request's CI could not build it either. Conflicting paths:");
        foreach (string path in mergeLines.Skip(1))
        {
            Console.Error.WriteLine($"      {path}");
        }

        Console.Error.WriteLine($"      Merge {effectiveBase} into the branch, then run this again.");
        return 1;
    }

    if (merged != 0 || mergeLines.Length == 0)
    {
        Console.Error.WriteLine($"release-sbom: git merge-tree failed ({merged}).");
        return 2;
    }

    (int committed, string commit) = Shell.Capture(repositoryRoot, "git",
        ["-c", "user.name=release-sbom", "-c", "user.email=release-sbom@localhost", "commit-tree", "--no-gpg-sign", mergeLines[0],
         "-p", "HEAD", "-p", effectiveBase, "-m", "release-sbom: HEAD merged with " + effectiveBase]);
    if (committed != 0)
    {
        Console.Error.WriteLine("release-sbom: could not record the merge as a commit.");
        return 2;
    }

    worktree = Path.Combine(Path.GetTempPath(), "varve-release-sbom-" + Guid.NewGuid().ToString("N")[..12]);
    if (Shell.Run(repositoryRoot, "git", ["worktree", "add", "--quiet", "--detach", worktree, commit.Trim()]) != 0)
    {
        Console.Error.WriteLine("release-sbom: could not check the merge out into a scratch worktree.");
        return 2;
    }

    tree = worktree;
    Console.WriteLine($"note release-sbom: checking the merge of HEAD with {effectiveBase}, {commit.Trim()[..12]}, in {worktree}");
}

try
{
    if (worktree is not null && Shell.Run(tree, "dotnet", ["run", "eng/ci.cs", "--", "--only", "restore"]) != 0)
    {
        Console.Error.WriteLine("release-sbom: the merge did not restore.");
        return 2;
    }

    bool failed = false;
    string[] binaries = [.. NativeRuntimeIdentifiers(tree).SelectMany(static rid => new[] { "--binary", rid })];

    foreach (string path in proposed)
    {
        string version = Path.GetFileNameWithoutExtension(path);
        string? date = File.ReadAllLines(Path.Combine(tree, path))
            .Where(static line => line.StartsWith("date:", StringComparison.Ordinal))
            .Select(static line => line["date:".Length..].Trim().Trim('"', '\''))
            .FirstOrDefault();

        if (date is null)
        {
            Console.Error.WriteLine($"FAIL: {path} has no date:, so its SBOMs have no creation time (eng/release.cs --check names this too)");
            failed = true;
            continue;
        }

        string output = Path.Combine(Path.GetTempPath(), $"varve-release-sbom-{version}-{Guid.NewGuid().ToString("N")[..8]}");
        List<string> sbom = ["run", "eng/sbom.cs", "--", "--version", version.TrimStart('v'), "--created", date, "--out", output];
        if (syft is not null)
        {
            sbom.AddRange(["--syft", syft]);
        }

        sbom.AddRange(binaries);
        sbom.AddRange(["--descriptor", path]);

        try
        {
            if (Shell.Run(tree, "dotnet", sbom) != 0)
            {
                failed = true;
                Console.Error.WriteLine($"FAIL: {path}'s sbom: lines are not the SBOMs {(worktree is null ? "this checkout" : "the merge with " + effectiveBase)} generates; run eng/release.cs --sbom {version} after merging the base");
                continue;
            }

            if (WebUiMissingFromImage(output) is { } missing)
            {
                failed = true;
                Console.Error.WriteLine($"FAIL: {path}: the image's SBOM lacks the Web UI bundle's packages (ADR 0245):");
                foreach (string package in missing)
                {
                    Console.Error.WriteLine($"      {package}");
                }
            }
        }
        finally
        {
            if (Directory.Exists(output))
            {
                Directory.Delete(output, recursive: true);
            }
        }
    }

    if (!failed)
    {
        Console.WriteLine($"ok  release-sbom: {proposed.Count} proposed descriptor(s) match the SBOMs {(worktree is null ? "of this checkout" : "of the merge with " + effectiveBase)}{(skipImage ? ", the image's line not checked" : "")}");
    }

    return failed ? 1 : 0;
}
finally
{
    if (worktree is not null)
    {
        Shell.Run(repositoryRoot, "git", ["worktree", "remove", "--force", worktree]);
        Shell.Run(repositoryRoot, "git", ["worktree", "prune"]);
    }
}

// The RIDs the CLI ships, as ci.yml reads them.
static IEnumerable<string> NativeRuntimeIdentifiers(string tree)
{
    string props = Path.Combine(tree, "Directory.Build.props");
    if (!File.Exists(props))
    {
        return [];
    }

    string? value = System.Xml.Linq.XDocument.Load(props).Descendants("VarveNativeRuntimeIdentifiers").Select(static e => e.Value).FirstOrDefault();
    return value?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];
}

// Every package of the Web UI bundle's SBOM, by name and version, is in the
// image's, under an SPDXRef-webui- identifier. Null when it holds, or when no
// image SBOM was written.
static List<string>? WebUiMissingFromImage(string output)
{
    string image = Path.Combine(output, "image", "varve.spdx.json");
    if (!File.Exists(image))
    {
        return null;
    }

    string? asset = Directory.Exists(Path.Combine(output, "asset"))
        ? Directory.EnumerateFiles(Path.Combine(output, "asset"), "varve-webui-*.zip.spdx.json").FirstOrDefault()
        : null;
    if (asset is null)
    {
        return ["(no Web UI bundle SBOM was written beside the image's)"];
    }

    static IEnumerable<(string Id, string Entry)> Packages(string path)
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        return [.. document.RootElement.GetProperty("packages").EnumerateArray().Select(static p =>
            (p.GetProperty("SPDXID").GetString() ?? "",
             $"{p.GetProperty("name").GetString()} {(p.TryGetProperty("versionInfo", out JsonElement v) ? v.GetString() : "null")}"))];
    }

    HashSet<string> inImage = [.. Packages(image).Where(static p => p.Id.StartsWith("SPDXRef-webui-", StringComparison.Ordinal)).Select(static p => p.Entry)];
    List<string> missing = [.. Packages(asset).Select(static p => p.Entry).Distinct(StringComparer.Ordinal).Where(entry => !inImage.Contains(entry)).Order(StringComparer.Ordinal)];
    return missing.Count == 0 ? null : missing;
}

static class Paths
{
    public static string FindRepositoryRoot(string start)
    {
        for (DirectoryInfo? directory = new(start); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "Varve.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new InvalidOperationException("Could not find the repository root (no Varve.slnx above the current directory).");
    }
}

static class Shell
{
    public static int Run(string directory, string fileName, IEnumerable<string> arguments, IDictionary<string, string?>? environment = null)
    {
        ProcessStartInfo start = Start(directory, fileName, arguments, environment);
        Console.WriteLine($"$ {fileName} {string.Join(' ', start.ArgumentList)}");
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start '{fileName}'.");
        process.WaitForExit();
        return process.ExitCode;
    }

    public static (int ExitCode, string Output) Capture(string directory, string fileName, IEnumerable<string> arguments, IDictionary<string, string?>? environment = null, bool error = false)
    {
        ProcessStartInfo start = Start(directory, fileName, arguments, environment);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = error;
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start '{fileName}'.");
        Task<string> standardError = error ? process.StandardError.ReadToEndAsync() : Task.FromResult("");
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, output + standardError.Result);
    }

    public static bool Succeeds(string directory, string fileName, IEnumerable<string> arguments)
    {
        ProcessStartInfo start = Start(directory, fileName, arguments, null);
        start.RedirectStandardOutput = true;
        start.RedirectStandardError = true;
        using Process process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start '{fileName}'.");
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit();
        return process.ExitCode == 0;
    }

    public static string? OnPath(string name) =>
        (Environment.GetEnvironmentVariable("PATH") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .SelectMany(directory => OperatingSystem.IsWindows() ? new[] { Path.Combine(directory, name + ".exe") } : [Path.Combine(directory, name)])
            .FirstOrDefault(File.Exists);

    static ProcessStartInfo Start(string directory, string fileName, IEnumerable<string> arguments, IDictionary<string, string?>? environment)
    {
        ProcessStartInfo start = new() { FileName = fileName, WorkingDirectory = directory, UseShellExecute = false };
        foreach (string argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        foreach ((string key, string? value) in environment ?? new Dictionary<string, string?>())
        {
            if (value is null)
            {
                start.Environment.Remove(key);
            }
            else
            {
                start.Environment[key] = value;
            }
        }

        return start;
    }
}

// --- fixtures ----------------------------------------------------------------------
//
// Each case is a scratch repository with a Varve.slnx, the real eng/release.cs
// and the libraries it includes, and two stand-ins:
//   - eng/sbom.cs writes one line, `nupkg: Fixture sha256:<packages.lock.json's
//     SHA-256>`, and with --syft an `image:` line, and holds the descriptor to
//     them as the real one does. The real comparison is proven by the
//     sbom-fixtures job (tests/fixtures/sbom-descriptor);
//   - eng/ci.cs --only restore succeeds.
// So what moves the digest is main moving the lockfile after the branch was
// cut, which is what happened on #308.
static class Fixtures
{
    const string Lock1 = "{ \"version\": 1, \"dependencies\": { \"Fixture.Dependency\": \"1.0.0\" } }\n";
    const string Lock2 = "{ \"version\": 1, \"dependencies\": { \"Fixture.Dependency\": \"1.0.1\" } }\n";
    const string Lock3 = "{ \"version\": 1, \"dependencies\": { \"Fixture.Dependency\": \"2.0.0\" } }\n";

    const string SbomStandIn = """
        // This Source Code Form is subject to the terms of the Mozilla Public
        // License, v. 2.0. If a copy of the MPL was not distributed with this
        // file, You can obtain one at https://mozilla.org/MPL/2.0/.
        // A stand-in for eng/sbom.cs, written by eng/release-sbom.cs --fixtures.
        using System.Security.Cryptography;
        string? descriptor = null; bool syft = false;
        for (int i = 0; i < args.Length; i++) { if (args[i] == "--descriptor") descriptor = args[++i]; if (args[i] == "--syft") syft = true; }
        List<string> lines = [$"nupkg: Fixture sha256:{Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes("packages.lock.json")))}"];
        if (syft) lines.Add("image: ghcr.io/hafeok/varve sha256:" + new string('0', 64));
        string[] declared = [.. File.ReadAllLines(descriptor!).Where(l => l.StartsWith("  - ")).Select(l => l[4..].Trim())];
        bool ok = true;
        foreach (string line in lines)
        {
            string key = line[..line.IndexOf(" sha256:")];
            string? actual = declared.FirstOrDefault(d => d.StartsWith(key + " "));
            if (actual is null) { ok = false; Console.Error.WriteLine($"FAIL: {descriptor} has no sbom line for {key}; generated: {line}"); }
            else if (actual != line) { ok = false; Console.Error.WriteLine($"FAIL: {descriptor} says '{actual}', generated '{line}'"); }
        }
        if (ok) Console.WriteLine($"ok  {descriptor}'s sbom lines match the {lines.Count} generated SBOM(s)");
        return ok ? 0 : 1;
        """;

    const string CiStandIn = """
        // This Source Code Form is subject to the terms of the Mozilla Public
        // License, v. 2.0. If a copy of the MPL was not distributed with this
        // file, You can obtain one at https://mozilla.org/MPL/2.0/.
        // A stand-in for eng/ci.cs, written by eng/release-sbom.cs --fixtures.
        Console.WriteLine("restored (stand-in)");
        return 0;
        """;

    sealed record Case(string Name, string Description, Action<Scratch> Build, string[] Arguments, int Exit, string[] Says, bool InCi = false, bool HideSyft = true);

    static readonly Case[] All =
    [
        new("stale-against-main", "the branch's descriptor was written before main moved the lockfile",
            s => { s.Branch(); s.Descriptor(Lock1); s.Commit("the descriptor, on the branch's base"); s.MainMoves(Lock2); },
            ["--skip-image"], 1, ["checking the merge of HEAD with main", "says 'nupkg: Fixture sha256:" + Digest(Lock1) + "', generated 'nupkg: Fixture sha256:" + Digest(Lock2) + "'", "are not the SBOMs the merge with main generates"]),
        new("stale-passes-on-the-branch-alone", "the same branch, judged against its own base, passes: only the merge catches it",
            s => { s.Branch(); s.Descriptor(Lock1); s.Commit("the descriptor, on the branch's base"); s.MainMoves(Lock2); },
            ["--skip-image", "--base", "main~1"], 0, ["main~1 is in HEAD already", "match the SBOMs of this checkout"]),
        new("current-against-main", "the descriptor written against main as it is now, on a branch that has not merged main",
            s => { s.Branch(); s.Descriptor(Lock2); s.Commit("the descriptor, against main's lockfile"); s.MainMoves(Lock2); },
            ["--skip-image"], 0, ["checking the merge of HEAD with main", "match the SBOMs of the merge with main"]),
        new("conflict", "the branch and main both change the lockfile",
            s => { s.Branch(); s.Write("packages.lock.json", Lock3); s.Descriptor(Lock3); s.Commit("the branch's own lockfile"); s.MainMoves(Lock2); },
            ["--skip-image"], 1, ["HEAD does not merge with main", "packages.lock.json"]),
        new("syft-missing", "no Syft on PATH and no --skip-image",
            s => { s.Branch(); s.Descriptor(Lock1); s.Commit("the descriptor"); },
            [], 1, ["Syft is not on PATH", "pass --skip-image by name"]),
        new("syft-given", "Syft given: the image's line is generated and checked",
            s => { s.Branch(); s.Descriptor(Lock1, image: true); s.Commit("the descriptor"); },
            ["--syft", "/bin/true"], 0, ["match the SBOMs of this checkout"]),
        new("skip-image-locally", "--skip-image outside CI checks the rest and says what it skipped",
            s => { s.Branch(); s.Descriptor(Lock1, image: true); s.Commit("the descriptor"); },
            ["--skip-image"], 0, ["the image: line of releases/v0.2.0.yaml is NOT checked (--skip-image)", "the image's line not checked"]),
        new("skip-image-in-ci", "--skip-image in CI is refused",
            s => { s.Branch(); s.Descriptor(Lock1); s.Commit("the descriptor"); },
            ["--skip-image"], 2, ["--skip-image is refused in CI"], InCi: true),
        new("nothing-proposed", "a branch with no descriptor",
            s => { s.Branch(); s.Write("notes.txt", "a change\n"); s.Commit("a change"); s.MainMoves(Lock2); },
            [], 0, ["no proposed descriptor names SBOMs"]),
    ];

    public static int Run(string script)
    {
        string root = Paths.FindRepositoryRoot(Directory.GetCurrentDirectory());
        bool allAsNamed = true;

        foreach (Case @case in All)
        {
            string directory = Path.Combine(Path.GetTempPath(), "varve-release-sbom-fixture-" + @case.Name + "-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                Scratch scratch = new(directory, root);
                @case.Build(scratch);

                Dictionary<string, string?> environment = new()
                {
                    ["GITHUB_ACTIONS"] = @case.InCi ? "true" : null,
                    ["GITHUB_BASE_REF"] = null,
                    ["GITHUB_EVENT_BEFORE"] = null,
                    ["GITHUB_REF"] = null,
                };

                if (@case.HideSyft)
                {
                    environment["PATH"] = string.Join(Path.PathSeparator, (Environment.GetEnvironmentVariable("PATH") ?? "")
                        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                        .Where(static d => !File.Exists(Path.Combine(d, "syft")) && !File.Exists(Path.Combine(d, "syft.exe"))));
                }

                (int exit, string output) = Shell.Capture(directory, "dotnet", ["run", script, "--", .. @case.Arguments], environment, error: true);
                List<string> missing = [.. @case.Says.Where(said => !output.Contains(said, StringComparison.Ordinal))];
                bool leftWorktree = Directory.EnumerateDirectories(Path.GetTempPath(), "varve-release-sbom-*")
                    .Any(path => !path.Contains("-fixture-", StringComparison.Ordinal) && File.Exists(Path.Combine(path, ".git"))
                        && File.ReadAllText(Path.Combine(path, ".git")).Contains(directory, StringComparison.Ordinal));

                if (exit == @case.Exit && missing.Count == 0 && !leftWorktree)
                {
                    Console.WriteLine($"ok   {@case.Name}: exit {exit}, saying {string.Join("; ", @case.Says.Select(static s => $"'{s}'"))}");
                }
                else
                {
                    allAsNamed = false;
                    Console.Error.WriteLine($"FAIL {@case.Name} ({@case.Description}): exit {exit}, expected {@case.Exit}"
                        + (missing.Count > 0 ? $"; did not say {string.Join("; ", missing.Select(static s => $"'{s}'"))}" : "")
                        + (leftWorktree ? "; left its scratch worktree behind" : ""));
                    Console.Error.WriteLine(output);
                }
            }
            finally
            {
                if (Directory.Exists(directory))
                {
                    foreach (string file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories))
                    {
                        File.SetAttributes(file, FileAttributes.Normal);
                    }

                    Directory.Delete(directory, recursive: true);
                }
            }
        }

        if (allAsNamed)
        {
            Console.WriteLine($"ok  every release-sbom fixture gives its verdict ({All.Length} case(s))");
        }

        return allAsNamed ? 0 : 1;
    }

    static string Digest(string content) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(content)));

    sealed class Scratch
    {
        readonly string directory;

        public Scratch(string directory, string root)
        {
            this.directory = directory;
            Directory.CreateDirectory(directory);
            Git("init", "--quiet", "--initial-branch=main");
            Write("Varve.slnx", "<Solution />\n");
            Write("eng/release.cs", File.ReadAllText(Path.Combine(root, "eng", "release.cs")));
            foreach (string library in Directory.EnumerateFiles(Path.Combine(root, "eng", "lib"), "*.cs"))
            {
                Write("eng/lib/" + Path.GetFileName(library), File.ReadAllText(library));
            }

            Write("eng/identities.json", File.ReadAllText(Path.Combine(root, "eng", "identities.json")));
            Write("eng/sbom.cs", SbomStandIn);
            Write("eng/ci.cs", CiStandIn);
            Write("packages.lock.json", Lock1);
            Write("releases/v0.1.0.yaml", """
                format: 1
                version: v0.1.0
                title: Milestone 1
                date: 2026-12-01
                commit: 0000000000000000000000000000000000000000
                basis:
                  - issue: 1
                """);
            Commit("main: the first release, and its lockfile");
        }

        public void Branch() => Git("checkout", "--quiet", "-b", "branch");

        public void Descriptor(string lockfile, bool image = false) => Write("releases/v0.2.0.yaml",
            "format: 2\nversion: v0.2.0\ntitle: Milestone 2\ndate: 2026-12-08\nbasis:\n  - issue: 2\nsbom:\n"
            + (image ? "  - image: ghcr.io/hafeok/varve sha256:" + new string('0', 64) + "\n" : "")
            + "  - nupkg: Fixture sha256:" + Digest(lockfile) + "\n");

        public void MainMoves(string lockfile)
        {
            Git("checkout", "--quiet", "main");
            Write("packages.lock.json", lockfile);
            Commit("main moves the lockfile");
            Git("checkout", "--quiet", "branch");
        }

        public void Write(string path, string content)
        {
            string full = Path.Combine(directory, path);
            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            File.WriteAllText(full, content.ReplaceLineEndings("\n"));
        }

        public void Commit(string message)
        {
            Git("add", "--all");
            Git("-c", "user.name=Claude (Emil)", "-c", "user.email=claude+emil@okkels-klein.dk", "commit", "--quiet", "--no-verify", "--no-gpg-sign", "-m", message);
        }

        void Git(params string[] arguments)
        {
            (int exit, string output) = Shell.Capture(directory, "git", ["-c", "core.hooksPath=/dev/null", .. arguments], error: true);
            if (exit != 0)
            {
                throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed in {directory}: {output}");
            }
        }
    }
}
