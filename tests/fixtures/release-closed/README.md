# Closed-descriptor fixtures

#358, ADR 0102 amended 2026-12-08. A descriptor that `main`'s tree holds is
**closed**, whether or not its tag exists yet. A descriptor is **proposed**
only when the branch adds it and `main` does not hold it. No tag is read.

```
dotnet run eng/release.cs -- --closed-fixtures
```

The `release-closed-fixtures` job in `eng/ci.cs` runs it.

Each case builds a scratch git repository; nothing here is checked in but
this page. Its `main` has three commits of note:

- ADR 0001, then `v0.1.0` (issue #1), **cut and tagged**;
- ADR 0002, then `v0.2.0` (issue #2), **landed**, and tagged only where the
  case says so.

Each case then makes a branch from `main`, and is judged by `--check`
against `main` **three times**: with every tag, with all but the newest, and
with none. All three must give the same exit and say the same things.

| Case | `v0.2.0` tagged | The branch | Verdict |
|---|---|---|---|
| `new-adr-while-untagged` | no | adds ADR 0003 (#345's case) | passes, `0 proposed`, and names neither `v0.2.0.yaml` nor `not in basis` |
| `edit-of-untagged` | no | adds ADR 0003 and its line to `v0.2.0`'s basis (the fix the old gate asked for) | refused: `main holds v0.2.0, so it is closed, tagged or not`, `is never edited` |
| `edit-of-tagged` | yes | adds an issue line to `v0.2.0` | refused the same way |
| `delete-of-untagged` | no | deletes `releases/v0.2.0.yaml` | refused: `is never deleted` |
| `next-release-after-cut` | yes | adds ADR 0003, closes #3 and proposes `v0.3.0` | passes, `after v0.2.0`; ADR 0002 is not asked for |
| `next-release-while-untagged` | no | the same, before `v0.2.0` is cut | passes the same: the boundary is the descriptor `main` holds, not a tag |
| `next-release-missing-adr` | no | adds ADRs 0003 and 0004, and lists only 0003 | refused: `ADR 0004 is first shipped by v0.3.0 and is not in basis` |
| `next-release-reuses-issue` | no | proposes `v0.3.0` naming #2 | refused: `#2 is in v0.2.0's basis already` |

One more judgement, `proposed-release`, runs on `main` itself:
- `--proposed` lists nothing there;
- `--proposed --release v0.2.0` lists `releases/v0.2.0.yaml`. That is how `release.yml`'s call of `ci.yml` names the release it cuts when it retries a cut, after `main` already holds the descriptor.

A failing case prints the check's whole output.
