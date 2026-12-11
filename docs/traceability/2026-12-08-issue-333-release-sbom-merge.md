# A proposed descriptor's digests are checked against the merge with main (#333)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompts are verbatim
> in the record for #358, which is step 1 of the same session:
> [2026-12-08-issue-358-landed-descriptor-closed.md](2026-12-08-issue-358-landed-descriptor-closed.md).
> The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#333](https://github.com/Hafeok/Varve/issues/333), completed. Found on [#308](https://github.com/Hafeok/Varve/issues/308). Builds on [#358](https://github.com/Hafeok/Varve/issues/358) |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code 2.1.339, a cloud session. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). |
| **Session identifier** | `session_01NbWSYRovpUc3cXpLN5AL6Y` |
| **Branch** | `claude/release-sbom-merge-333`, from `claude/landed-descriptor-closed-358` at 0c26d86f, because it uses that branch's `eng/release.cs --proposed` |
| **ADRs** | none decided. ADR 0102 (amended 2026-10-27 and 2026-12-08) and ADR 0225 are applied |

## The prompts

Step 2 of the session prompt:

> Step 2 — #333: `eng/ci.cs` checks a proposed descriptor's digests against the merge with `main`
>
> * A job in `eng/ci.cs` that, for each proposed descriptor, regenerates the SBOMs and checks them with `eng/sbom.cs --descriptor`, as `ci.yml` does.
> * Locally it runs against the merge with `main`, refusing on a conflict, so it reads what the pull request's CI will read.
> * Where Syft is missing, the job says so and fails unless told by name to skip the image. It never passes in silence.
> * Fixtures: a descriptor stale against `main` fails; one current against `main` passes.
> * Use step 1's definition of "proposed". Do not write a second one.

and the maintainer's answer:

> #333
> 5. `--skip-image`: accepted. It prints what it skipped, and it is
>    refused when the run is in CI.

## The report

The pull request's description is the report. In short:

- **Before:** `ci.yml`'s build job alone compared a proposed descriptor's
  `sbom:` lines with a fresh generation, in a bash loop. `eng/ci.cs` never
  did, and locally the branch alone is not what the pull request's CI builds.
- **After:** `eng/release-sbom.cs` is the one definition. `ci.yml`'s step
  and `eng/ci.cs`'s new `release-sbom` job both run it. Locally, when the
  base is not in HEAD, it checks the merge made by `git merge-tree` in a
  scratch worktree, and refuses on a conflict. Without Syft it fails unless
  given `--skip-image`, which says what it skipped and is refused in CI.
- **Proposed** is `eng/release.cs --proposed`'s, from #358; this script
  asks it.
- **Fixtures:** nine cases, in scratch repositories with the real
  `eng/release.cs`. A mutation that skips the merge turns
  `stale-against-main` and `current-against-main` red.
