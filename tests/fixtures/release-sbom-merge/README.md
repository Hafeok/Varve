# The release-sbom job's fixtures

Cases for `eng/release-sbom.cs --fixtures` (#333; ADR 0102, amended
2026-10-27 and 2026-12-08). A gate that has never failed is a gate nobody has
tested (`docs/testing.md` §5).

The job checks each proposed descriptor's `sbom:` lines against the SBOMs
generated from what the pull request's CI will build: locally, the merge of
the branch with `main`. Each case is a scratch repository built by the script
itself, so nothing here is checked in but this page. Each scratch repository
holds:
- the real `eng/release.cs`, with the libraries it includes, which says what
  is proposed;
- a stand-in for `eng/sbom.cs`. It writes one line from `packages.lock.json`'s
  SHA-256, and with `--syft` an `image:` line, and holds the descriptor to
  them. The real comparison is proven by the `sbom-fixtures` job
  (`tests/fixtures/sbom-descriptor`);
- a stand-in for `eng/ci.cs --only restore`.

What moves a digest is `main` moving the lockfile after the branch was cut,
which is what happened on #308.

```
dotnet run eng/release-sbom.cs -- --fixtures
```

The `release-sbom-merge-fixtures` job in `eng/ci.cs` runs it.

| Case | What it is | Verdict |
|---|---|---|
| `stale-against-main` | the descriptor was written before `main` moved the lockfile | refused: the merge's SBOM differs |
| `stale-passes-on-the-branch-alone` | the same branch, judged against its own base | passes, so only the merge catches it |
| `current-against-main` | the descriptor was written against `main` as it is now, and the branch has not merged it | passes |
| `conflict` | the branch and `main` both change the lockfile | refused, naming the path |
| `syft-missing` | no Syft on `PATH` and no `--skip-image` | refused |
| `syft-given` | Syft given: the `image:` line is generated and checked | passes |
| `skip-image-locally` | `--skip-image` outside CI | passes, saying the `image:` line is not checked |
| `skip-image-in-ci` | `--skip-image` with `GITHUB_ACTIONS=true` | refused |
| `nothing-proposed` | a branch with no descriptor | passes, generating nothing |

A case also fails if it leaves its scratch worktree behind.
