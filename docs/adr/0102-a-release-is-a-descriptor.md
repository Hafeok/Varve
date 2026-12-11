# 0102 — A release is a descriptor, and landing it cuts it

## Status

**Accepted — filed unaccepted by the release-descriptor session of #73,
2026-10-08** (ADR 0066). Decided by the maintainer on the plan for #73;
acceptance is the maintainer's act on the pull request.

**Supersedes [0085](0085-a-release-per-milestone.md)** whole. 0085's rule
that every milestone ends in a release stands, restated here; how a release
is cut, where its notes come from and what holds the next milestone change.

**Supersedes one ruling of [0088](0088-only-checked-commits-reach-main.md)**,
`HumanReviewGatesReleases`: a release is still gated by human review, but the
review is the approval of the descriptor's pull request, not the `release`
environment's reviewer (0088's amendment of 2026-10-08).

**Amends [0087](0087-the-identity-map.md) rule 3** so that an approved pull
request's head can land through `land/` (0087's amendment of 2026-10-08).

**Complements [0029](0029-publishing-and-versioning.md)** (the tag publishes),
**[0035](0035-semantic-versioning.md)** (the number) and
**[0072](0072-format-version-1.md)** (the storage format a release names).

**Credit.** The descriptor's shape is taken from
[mindovermachine-dev/actor-indexed-determination](https://github.com/mindovermachine-dev/actor-indexed-determination):
its `spec/release-format.md`, its release workflow and its validator were read
for behaviour; nothing is copied, and ours is C# under `eng/`. Where this
differs, the differences are listed below with their reasons.

**Revisit condition:** a descriptor that was valid, landed at its approved
head, passed every gate, and still could not be cut for a reason outside the
repository (the App's permissions, the tag ruleset, nuget.org). That is the
path this ADR claims has no human step; the first time it needs one, it is
revisited.

**Amended 2026-10-13** (ADR 0068), by milestone Client and integration of #93 under ADR
[0128](0128-varve-delta-and-the-read-forever-rule.md): `basis` gains
`delta-format`; see the end.

**Amended 2026-10-27** (ADR 0068), by readiness B for #119 under ADR
[0224](0224-supply-chain-transparency.md): descriptor format 2, with an `sbom:`
list naming every artefact and its SBOM's digest; see the end.

**Amended 2026-11-10** (ADR 0068), by #248: a format-2 descriptor's `date`
is the day its `sbom:` digests were last written, and `eng/land.cs` refuses
one more than three days old; see the end.

## Context

A release is a decision, and this repository files decisions: an ADR, a
ledger entry, an approval on a head. Under ADR 0085 the one decision still
taken by a command was the release itself. `eng/changelog.cs --release` cut a
section, a commit carried it, and **the maintainer tagged that commit by
hand**. `release pending` could only remind the next milestone's pull request
when the tag had slipped.

Three things were wrong with that shape:

- **Nothing reviewed the release.** The pull request that carried the cut was
  reviewed for its code; the decision to publish was the tag, made afterwards
  by a person with a credential, and then a second approval in the `release`
  environment. Neither approval was on a file anyone could read in the
  history.
- **The notes were generated.** The release's text was the commit subjects
  of its range. They are a record of the work, not an account of the release
  for someone consuming the packages.
- **The tag was not checked against anything.** Whether the storage format
  the release writes was the one ADR 0072 promises to read for ever, whether
  its ADRs were accepted, whether its milestone was done: all of that was a
  sentence in a report.

`actor-indexed-determination` had solved the same problem by making the
release a file: adding `releases/<version>.yaml` to a pull request proposes
the release, and merging it cuts it. Its history also records the one way
that shape fails, at v5.14.0 and v5.15.1: the ratified head was not the
merged head, so what was cut was not exactly what was approved.

## Decision

### The descriptor

A release is proposed by **`releases/<version>.yaml`**, a strict subset of
YAML read by `eng/lib/Releases.cs` (no package, hard constraint 4):

```yaml
format: 1
version: v0.1.0-preview.2
title: The protocols and the server
date: 2026-10-20
basis:
  - issue: 11
  - storage-format: 1
  - adr: "0091"
accepted-by: mailto:emil@okkels-klein.dk
summary: |
  The release notes, written.
```

- **`version`**: SemVer 2.0.0 with its prerelease, prefixed `v`, without
  build metadata; equal to the file's name; after every `v*` tag by
  precedence; never reused. Their format forbids a prerelease; ours needs
  `-preview.N` (ADR 0029).
- **`title`**: one line, no version; the tag message is `<version> —
  <title>`.
- **`date`**: the preparation date, which is `CHANGELOG.md`'s heading. Not
  in theirs; ours needs it because the changelog is a projection and must be
  deterministic.
- **`commit`**: optional. Omitted is normal: the release is cut at the commit
  that lands the descriptor. Set, it is a retro-cut, and it must be an
  ancestor of `main`.
- **`basis`**: mandatory, and every line is resolved at the commit under
  release.
  - `issue: N`, one per milestone issue the release closes, at least one:
    a commit in the range from the previous `v*` tag closes it with a
    trailer line (`Closes #N`), and the release workflow confirms it exists.
  - `adr: NNNN`, **complete both ways**: exactly the ADRs added since the
    previous tag, each with status Accepted. Ledger keys are not basis lines;
    `--draft` prints them as information.
  - `storage-format: n`, exactly one: equal to `FormatVersion.Current` in
    `Varve.Store`. **ADR 0072's read-forever commitment becomes a reviewed
    line**: the release that first writes a format says so, in a file a human
    approved.
- **`accepted-by`**: `mailto:` a human in `eng/identities.json` who may
  approve for every agent that authored a commit in the range (ADR 0087).
  The approval on the pull request's head is the evidence; the line names who
  gave it, and the validator checks they could.
- **`summary`**: the release notes, written and reviewed in the pull request.
- **`prerelease`** is derived from the version, not declared.
- **Immutable once cut.** A version with a tag is skipped, and a change to its
  descriptor fails `eng/release.cs --check`; a correction is a new version,
  which NuGet's immutability requires anyway.

The format, the rules and why the descriptor rather than the tag are in
`docs/releases.md`, which is versioned with the format.

### Landing it cuts it

`.github/workflows/release.yml`, on a push to `main` that changes `releases/`:

1. **plan** (`eng/release.cs --plan`): validates every descriptor, finds the
   one with no tag (one at a time), resolves its basis at the commit under
   release, checks the project's status there (below), and applies **the
   head guard**: that commit carries a successful `agent review` check run
   from the gates App.
2. **gates**: `ci.yml`, called at the commit under release, which may be
   older than `main`'s head when `commit` is set. Every gate CI runs on a pull
   request, the AOT publishes and the public API baselines included, and the
   ledger, register and licence-header gates. The jobs that judge a range
   (`dco`, `release pending`, issue references) are skipped: the range landed
   through them already, and its base is not this event's.
3. **cut**: the gates App, with a token minted from the `gates` environment,
   creates the annotated tag and pushes it, then closes the issues its basis
   names.

**A valid descriptor whose gates fail is not cut, and leaves no tag.** It is
retried by dispatching the workflow once the fix has landed.

The tag starts `publish.yml`, which runs its gates again, reads the GitHub
Release's title and notes from the descriptor, pushes to nuget.org, and then
creates the GitHub Release, with the gates App's token.

### The App tags, never GITHUB_TOKEN, never a person

The tag and the GitHub Release are created by the gates App (`varve-gates`).

- **The identity rule.** ADR 0087's map says who decides and who executes:
  the maintainer accepted (the approval on the head, named by `accepted-by`)
  and the App executed. A composite identity, as theirs uses ("Emil Klein -
  Claude Code AI"), says neither.
- **The mechanism.** A tag pushed with `GITHUB_TOKEN` starts no workflow, so
  `publish.yml` (`on: push: tags: [v*]`) would never run and nothing would be
  published. A push by an App's installation token is an event like any
  other, and starts it.

The App needs Contents: read & write. It bypasses the `v*` tag ruleset, and
the `gates` environment admits `v*` tags for `publish.yml`'s release job.
The maintainer's bypass stays, to repair a tag; a tag made by hand publishes
nothing, because `publish.yml` fails without the version's descriptor.

The `release` environment keeps its restriction to `main` and `v*` tags and
loses its reviewer. Its name stays in the OIDC claim, so nuget.org's trusted
publishing policy is unchanged.

### The head guard, and why it is needed here

Their miss, the ratified head not being the merged head, **can happen under
ADR 0088 as it stands.** 0088 lets a pull request merge by the merge button,
and the session pull requests that will carry descriptors have so far landed
that way (#70, #71): the merge commit GitHub creates is not the head that was
approved. A descriptor cut at such a commit would be a release nobody
approved exactly.

So the release is cut only at a commit that is itself an approved head: **the
commit under release carries a successful `agent review` check run from the
gates App**. That App posts its verdict only on a pull request's head
(`pull_request_target`, `issue_comment`) or a `land/` head, and never on a
merge commit. A descriptor landed by the merge button is therefore not cut
and leaves no tag. **It is recovered by a retro-cut:** a new pull request
with `commit:` set to the approved head, which is an ancestor of `main` and
carries the run. That is the one legitimate use of `commit`.

To make the right landing possible, **ADR 0087 rule 3 is amended**: a `land/`
range with agent commits is admitted when its head is a pull request's head
carrying the gates App's successful `agent review`. The maintainer pushes the
approved head to `land/<name>`, and the existing fast-forward
(`git push origin <sha>:main`, ADR 0088) does the rest: the merged head is
the reviewed head. `eng/release.cs --check` prints this instruction on every
pull request that proposes a release. Other pull requests land as before.

**If ADR 0088 is ever made fast-forward only**, the guard holds trivially and
can stay; it is the guard that was named as the first thing to add if 0088
were relaxed, and 0088 is already that relaxed.

### CHANGELOG.md is a projection

The descriptor is the one place a version's notes are written.
`eng/changelog.cs` renders `CHANGELOG.md` from `releases/` and nothing else:
each descriptor's date, title and summary, newest first by precedence.
`--release <version>` folds a descriptor in;
`--check` compares byte for byte and fails on a hand edit or on a descriptor
not folded in. What is unreleased is a view of the commits, `--unreleased`,
printed and not committed.

### A milestone issue closes with its descriptor

`eng/release-pending.cs` inverts. It no longer reminds; it gates: **a change
that closes a milestone issue** (a commit in the range says `Closes #N`, and
`#N` is in `docs/roadmap.md`'s milestone table, read at the base) **adds a
descriptor whose basis names `issue: N`**, or the `release pending` check
fails. ADR 0085's reminder, a milestone held until the one before it was
tagged, is gone: the release is no longer a step after the merge that can
slip.

### A milestone is complete when it is released

**A milestone is complete when a release names its issue in `basis`**, not
when its issue is closed. The issue is closed to match, by the cut, with the
gates App's token. The `Closes #N` trailer keeps one job: it is the signal
`release pending` reads to require the descriptor in the same pull request.

**`v0.1.0-preview.1` is recorded, not cut.** It was tagged by hand before
descriptors existed. `releases/v0.1.0-preview.1.yaml` records it:
- pinned to the tagged commit, `a9f0c24`;
- with the milestone issues it completed, #4 to #9;
- with its `CHANGELOG.md` section as the summary.

A descriptor whose tag exists and whose `commit` is that tag's commit is a
record. The cut skips it, and only its shape and storage format are checked:
its issues were closed by hand, and its ADRs predate any basis.

**A closing keyword stands only as a trailer line.** GitHub acts on a
closing keyword and a number anywhere in a message that reaches `main`, and
milestone Operability (#12) was closed by a commit quoting one in prose.
`eng/issue-refs.cs` refuses one anywhere but a line of its own (`Closes #N`).
#12 is reopened by hand.

### Status is a checked projection

`README.md` ships inside every package (`eng/package-metadata.cs`), and
`v0.1.0-preview.1` shipped one two milestones stale: "Milestone 5c",
"Nothing is published yet", 2,803 conformance cases where the baseline held
2,927. `eng/status.cs --check` runs in `eng/ci.cs`, and in the plan at the
commit under release. It checks four statements against what they describe:
- **The Status section's opening line** names the latest release (the newest
  descriptor, cut or being cut) and the last milestone it closed.
- **The conformance total** equals the baseline's line count.
- **The package table** has every packable project with its declared
  `<ArchLayer>`, and no "not built" row names a project that exists.
- **A roadmap heading says *(complete)*** exactly when every issue the
  roadmap's table gives it is in a release's basis.

The pending descriptor counts as released. It is the one being cut, and the
files must say so at the commit that is tagged; counting only tagged
descriptors would turn `main` red at every cut until a follow-up edit.

Its failure paths are `tests/fixtures/status/`.

### The dry run

`workflow_dispatch` with `dry_run: true`, and every push to
`land/release-**`, run the plan and every gate and create nothing; the step
summary says what would have been tagged, on which commit, by whom, with
which message. With nothing pending, the dry run plans
`tests/fixtures/releases/dry-run/`, so the path is exercised before it is
first used.

## Alternatives considered

- **Keep the manual tag** (ADR 0085). The release stays an unreviewed act by
  a credential holder, and its basis stays prose. Rejected: it is the escaped
  decision this ADR exists to file.
- **Tag from the changelog heading**: cut when a `## [<version>]` section
  lands. The section was generated from commit subjects, so the notes would
  still not be written, and nothing would resolve a basis; a generated
  heading is a weaker proposal than a reviewed file, and `CHANGELOG.md` would
  be both the input and the output of the cut.
- **GitHub's release UI.** Creates the tag and the notes in one form, outside
  the repository: the decision leaves no reviewed file, runs no gate at the
  commit it tags, and is made by a person's session, which is exactly the
  credential and the human step this removes. It is also the one path that
  tags with whoever clicked, not with the App.
- **A head guard by API only**, comparing the merged pull request's head with
  the commit. Needs the pull request to be found from the commit, which a
  `land/` landing does not have; the App's check run is on the commit itself,
  whichever way it landed.
- **Generated notes with a written preface.** Two places to write a release's
  text, and the generated half is already a command away (`--unreleased`).

## Consequences

- **No human step and no person's credential after the approval.** The
  maintainer approves the descriptor's pull request and fast-forwards `main`
  through `land/`; the App tags, `publish.yml` publishes, and the App creates
  the GitHub Release.
- **The maintainer grants the gates App Contents and Issues: read & write.**
  Until then, the cut fails when its token is minted, before anything is
  created.
- **A close-out brings `README.md`'s Status section and the roadmap heading
  current**, or the plan refuses the cut. A README is never published that
  describes another release.
- **A milestone's close-out pull request carries its descriptor**, and lands
  through `land/` at its approved head. Milestone 7b is the first:
  `releases/v0.1.0-preview.2.yaml`, `Closes #11`, `eng/changelog.cs
  --release`, and a `land/` fast-forward rather than the merge button.
- **`CHANGELOG.md` loses its `[Unreleased]` entries**, which were commit
  subjects; `eng/changelog.cs --unreleased` prints them.
- **`basis` grows with each release**, one `adr:` line per ADR first shipped;
  `eng/release.cs --draft` computes them.
- **The dry-run fixture names the next version**, and goes stale once that
  version is cut; the close-out that cuts it updates or removes it.
- **The `release pending` check keeps its name**, which ruleset 1 requires;
  its meaning changes.
- **A gate failure costs a retry, not a broken release**: no tag, so nothing
  reaches nuget.org.

## Checks

- **Checked against the accepted ADRs** (0001–0101). **Supersedes 0085**;
  supersedes **0088**'s `HumanReviewGatesReleases`; **amends 0087** rule 3.
  Consistent with **0029** (the tag publishes, through trusted publishing,
  the claim unchanged), **0033** (the descriptor's pull request carries its
  issue), **0035** (precedence), **0036** (the validator is a job in
  `eng/ci.cs`), **0066** (filed unaccepted), **0068** (the amendments are
  dated), **0072** (the storage format is a basis line) and **0086** (the
  gate lives in `eng/` until it is ported).
- **Layer ownership.** None; this is the build and the release process.
- **Analyzer rule.** None. The rules read git history, the identity map and
  GitHub's check runs, which no compilation sees. Their failure paths are
  `tests/fixtures/releases/`, run by the `release-fixtures` job of
  `eng/ci.cs`.
- **Open questions owned.** None.

## Amendment, 2026-10-13 — `delta-format` in the basis

Filed by milestone Client and integration of #93, unaccepted until the
maintainer accepts it (ADR 0066). `basis` gains one more kind,
**`delta-format: n`**: exactly one, equal to `DeltaFormat.Current` in
`src/Varve.Delta/DeltaFormat.cs` at the commit under release, resolved as
`storage-format` is. It is required in every descriptor whose commit carries
that file. A descriptor already cut has no such file at its commit and stays
valid unchanged, as rule 9 requires. `--draft` writes the line, and
`eng/status.cs` reports the value. `docs/releases.md` §1 and §2 say the same.
The format version of the descriptor stays 1: the change adds a kind, and
every descriptor that was valid stays valid.

The reasoning is ADR 0128's. **The ledger.** The rulings of this ADR stand;
the ruling of this block is `DeltaFormatIsInTheBasis`, unaccepted until the
maintainer accepts it.

## Amendment, 2026-10-27 — descriptor format 2: `sbom:`

Filed by readiness B for #119 under ADR 0224, unaccepted until the maintainer
accepts it (ADR 0066). The maintainer approved the shape on #119, and it was
posted on #167, whose Web UI bundle uses it.

**The descriptor format goes to 2** and gains one list, `sbom:`. It has one
line per artefact the release ships:

```yaml
format: 2
sbom:
  - nupkg: Varve.Rdf sha256:…
  - tool: Varve.Server sha256:…
  - image: ghcr.io/hafeok/varve sha256:…
  - binary: varve-0.1.0-preview.N-linux-x64.tar.gz sha256:…
  - asset: varve-webui-0.1.0-preview.N.zip sha256:…
```

- **The kinds:**
  - `nupkg`, a library package;
  - `tool`, the tool package;
  - `image`, the container image;
  - `binary`, a CLI binary, by its release asset's name;
  - `asset`, any other release asset, the Web UI bundle among them.
- **The digest is the SHA-256 of the artefact's SBOM, not of the artefact.**
  - The descriptor is part of the commit that builds the artefacts, and a
    package or binary embeds that commit, so a descriptor cannot hold its own
    build's digest.
  - An SBOM can be held: it is deterministic, carries no commit, and is
    created at the descriptor's `date` (ADR 0224 point 2).
  - The artefact's bytes are bound by its attestations, whose subject is the
    artefact's digest, and by the release's attested `SHA256SUMS`.
- **`eng/sbom.cs` writes the lines** (`sbom.txt`) after a restore, and
  `--draft` says how. They are checked in three places:
  - `eng/release.cs` (`release` in `eng/ci.cs`, and the plan) requires format
    2 at every commit that carries `eng/sbom.cs`, with a line for every
    packable project of `Varve.slnx` and for the image, and no `nupkg`, `tool`
    or `image` line for anything else;
  - `ci.yml` regenerates every pending descriptor's SBOMs at its version and
    date, and fails a digest that differs, on the pull request;
  - `publish.yml` does the same at the tag, before anything is pushed.
- **A format-1 descriptor stays valid as it is** (rule 9). Every release cut
  before this amendment is format 1. `docs/releases.md` §1 and §2 describe
  format 2.

**The ledger.** The rulings of this ADR stand; the ruling of this block is
`TheDescriptorNamesEveryArtefactsSbom`, unaccepted until the maintainer
accepts it.

## Amendment, 2026-11-10 — `date` follows the digests

Filed by the session for #248 (step 3 of the "issues are the work log"
session), on the maintainer's ruling on #248 of 2026-11-10, unaccepted until
he accepts it (ADR 0066). It adds detail to what `date` means for a format-2
descriptor, and leaves ADR 0224 as it is.

**The problem.** `date` was the day the descriptor was written, set once by
`--draft`. A milestone pull request takes days to land, and its digests are
rewritten on the way, while the date stays. Under ADR 0224 point 2 (D3) every
SBOM is created at `date`, so a correction by hand changes every digest:
preview.18's descriptor says 2026-10-27, and its digests were last written on
2026-11-06, the day it landed.

**The detail.** The preparation date is **the day the digests were last
written**, which is the preparation date of the artefacts being released:
- `eng/release.cs -- --sbom <version>` runs `eng/sbom.cs` created at the
  current UTC day, replaces the `sbom:` block with its `sbom.txt` and sets
  `date:` to that day in one edit, then regenerates `CHANGELOG.md`;
- `eng/land.cs -- N` refuses a descriptor the head adds or changes whose
  `date:` is more than three days before the landing day (UTC), and prints
  that command. Three days is the release gate's freshness window;
- a descriptor with no `sbom:` block keeps its date, and a cut descriptor is
  never edited (rule 9), so preview.18 keeps 2026-10-27.

`CHANGELOG.md` is still a projection that does not depend on when the cut
ran. `docs/releases.md` rule 3 and rule 11 say the same.

**Not chosen:**
- a second field, `sbom-created:`, beside a free `date:`: a format bump to
  fix a date, for two fields that move together anyway;
- the landing day exactly: a landing across midnight, or one waiting a day,
  would need a new head and a new run for nothing;
- the tag's date: `CHANGELOG.md` is generated inside the pull request,
  before any tag exists.

**The ledger.** No ruling changes; the block adds detail to the descriptor's
`date` (ADR 0068 point 2).

## Amendment, 2026-11-11 — chain builds are not releases

Filed by the session for #230 with ADR
[0243](0243-chain-builds-ahead-of-main.md), unaccepted until the maintainer
accepts it (ADR 0066). It adds detail to what a release is, and changes no
ruling.

- **A chain build is outside a release's scope** (0243 point 4,
  `ThreeBuildClasses`):
  - it has no descriptor, no `CHANGELOG.md` entry and no `v*` tag;
  - it publishes to a GitHub Release marked prerelease, never to nuget.org;
  - it is not read forever.
- **The release workflow refuses `chain/*`**, a branch or a tag, and a commit
  that only a `chain/*` ref reaches. The chain-build workflow refuses a commit
  that is not a chain stable tag. Both checks are built in step 4 of #230.
- **A release can ride in a landing train**, as its last member, and at most
  one per train (0243 point 10). The release is cut from the train's head,
  which is the commit `main` is fast-forwarded to. The human review that gates
  it is still the approval of the descriptor's pull request on its own head;
  the train's head is that head merged onto `main` by a reproducible
  `Landing-only: merge`.

## Amendment, 2026-12-08 — a descriptor main holds is closed

Filed by a cloud session for #358, and accepted by the maintainer on 2026-12-08
(ADR 0066). Decided by the maintainer on the plan for #358.

**What happened.** `v0.1.0-preview.22`'s descriptor landed on `main` at
`fac57cf0` on 2026-11-18, and its tag was cut about 20 hours later.
- **The gate's rule.** `eng/release.cs --check` counted a descriptor as
  proposed while the clone had no tag for it. It refused an edit only to a
  tagged descriptor.
- **What it did to open branches.** Every branch that merged `main` in the gap
  was told to add its own ADRs to preview.22's basis. #345's session did so,
  and the gate accepted it. preview.22 was then published without that line,
  and the edit had to be reverted.
- **Local runs.** The verdict depended on which tags the clone had fetched.

**The ruling.**
- **A descriptor that `main`'s tree holds is closed**, whether or not its tag
  exists yet.
  - **Proposed** means: in HEAD's `releases/`, and not held by the base. That
    is the pull request's base, a push to `main`'s `before`, or `origin/main`.
    Nothing else is proposed.
  - A branch's new ADRs belong to the next release. The gate never asks for a
    line to be added to a descriptor `main` holds.
- **A change to a closed descriptor is refused, and so is its deletion.** The
  refusal says: `main holds vX, so it is closed, tagged or not; a landed
  descriptor is never edited, and a correction is a new version`.
  - Nothing is exempt. `eng/land.cs` writes no descriptor, so no exception is
    reserved for it.
  - This replaces the tag-only refusal. The refusal it narrows is `ADR N is
    first shipped by vX and is not in basis` raised against a closed
    descriptor, which no longer occurs.
- **The definition is written once,** in `eng/release.cs`, as `--proposed
  [--base <ref>] [--release <version>]`.
  - `--check`, `--sbom`, `ci.yml`'s SBOM step and `publish.yml`'s dry run use
    it. #333's job will too.
  - `--release <version>` makes that version count as proposed. It is how
    `release.yml`'s call of `ci.yml` (a new `version` input) names the release
    it cuts when a cut is retried by hand and `main` already holds the
    descriptor.
  - With no base, `--check` and `--proposed` refuse and say so. They never fall
    back to tags.
- **No tag is read when a pull request's descriptors are judged.** A proposed
  descriptor resolves against the releases the base holds:
  - **version:** never one the base holds, and after every version it holds,
    by SemVer precedence;
  - **previous release:** the newest descriptor the base holds that comes
    before it;
  - **ADRs shipped already:** the ADRs at the newest earlier descriptor that
    pins a `commit:` (a record or a retro-cut), and every later one's `adr:`
    lines. Each was checked complete when it landed;
  - **`issue:`:** closed by a trailer reachable from the commit under release,
    and named by no earlier descriptor. A milestone is released once;
  - **the range `accepted-by` covers:** from the previous release's
    `commit:`, else from the merge base of every commit that added its file,
    to the commit under release. The file can have been added on two branches,
    both merged; up to three adders were found. The merge base is an ancestor
    of the cut, so the range never loses a commit the release shipped. It may
    hold more;
  - **a record:** pinned to a commit, and older than a release the base holds.
- **`--plan` still reads tags to find what is pending**: a descriptor on
  `main` with no tag. That is the cutter's question, not a pull request's.
  Its basis resolves as above, against what the commit under release holds
  besides the release itself.

**Verified against `main` on 2026-12-08, with the full history:**
- **ADRs.** For all 21 descriptors after the two records, the ADRs-shipped set
  equals the ADRs at the previous tag.
- **`accepted-by`.** For preview.4 to preview.23, the derived range holds
  every commit of `previous-tag..tag`. Its extra authors are the same agent
  under its other address, or `dependabot[bot]`, which is exempt. So the
  verdict is unchanged for every release. preview.3's boundary is preview.2's
  record `commit:`, which equals its tag.
- **Every cut.** `--plan`, run at each of the 21 cuts with that cut's own tag
  deleted, resolves every basis with no problem.

**How it reads the rulings already in force.** `VersionsAreNeverReused` says
"after every v* tag" and "a cut descriptor is immutable". Under this ruling a
version is never one `main` holds, and immutability starts when `main` holds
the descriptor, before the tag. `BasisResolvesAtTheCommitUnderRelease`'s
"range" is the one above. Their statements are left as they were accepted.
Restating them would unaccept them, and that is the maintainer's call.

**The gates this changes:** `release` (`eng/release.cs --check`),
`eng/release.cs --sbom`, `ci.yml`'s step *The proposed release's SBOM
digests*, and `publish.yml`'s dry-run plan. The fixtures are
`tests/fixtures/release-closed/`, run by the `release-closed-fixtures` job of
`eng/ci.cs`. Each case is judged with every tag, with all but the newest, and
with none, and gives the same verdict each time.

**Left out.**
- `eng/api-freeze.cs` keeps a second, tag-based definition of "proposed".
  That is #431.
- Cutting the tag in the landing, so that there is no gap at all, is #429.

**The ledger.** The ruling of this block is `ADescriptorMainHoldsIsClosed`,
accepted by the maintainer on 2026-12-08.
