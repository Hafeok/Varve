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

## Waiting on the maintainer

- The by-value question on #381: may a row whose answer equals Varve's only with `xsd:integer` and `xsd:decimal` made canonical be timed, if it is labelled? Until it is ruled, BSBM Q10 and the `StoreDataset` rows are not timed on Oxigraph, `update.py` and `store.py` stay, and #35 has no harness figure.
- Acceptance of the ADR 0027 amendment and its three keys.
