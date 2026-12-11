# Session, 2026-12-08: Oxigraph through a Rust harness (#381, part 1)

Developed with AI assistance under human review, by a cloud session that is not the maintainer's delegate (ADR 0239). The record, with the prompts, is [2026-12-08-issue-381-oxigraph-through-a-rust-harness.md](../traceability/2026-12-08-issue-381-oxigraph-through-a-rust-harness.md).

## Pull request

| PR | Work | Completes | Hosted result |
|---|---|---|---|
| [#443](https://github.com/Hafeok/Varve/pull/443) | the harness, `expected.json`, the README's section, ADR 0027 amended | none: #381 part 1, open on the by-value question | reported on #381 for its final head |

## Decisions, all filed unaccepted

- **ADR 0027**, amended 2026-12-08: Oxigraph through a Rust harness.
- Three keys in `benchmarking`: `OxigraphThroughRustHarness`, `AnswerCheckedBeforeTime` and `DurabilityStatedPerWriteRow`.

## Issues

- **Worked on:** #381 (part 1), with the plan, the rulings, the by-value question and progress posted there.
- **Commented:** #35, on its bar moving to the harness's figure, with the pyoxigraph 0.5.13 figure, and on why the harness's figure waits.
- **Opened:**
  - #434, eight writers flushing after every commit stall in RocksDB;
  - #440, BSBM on disk, part 2;
  - #441, a scheduled report after part 2.

## 2026-12-11: the by-value ruling

The maintainer ruled (b) on #381. A continuing session (record: [2026-12-11-issue-381-equal-by-value.md](../traceability/2026-12-11-issue-381-equal-by-value.md)) merged `main`, gave the harness's check a second equality for the `StoreDataset` rows only, re-measured those rows on both sides on one container, removed `update.py` and `store.py`, and recorded the harness's figure on #35. BSBM Q10 stays untimed.

## Waiting on the maintainer

- Acceptance of the ADR 0027 amendment and its three keys.
