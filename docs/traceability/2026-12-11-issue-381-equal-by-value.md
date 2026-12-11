# The `StoreDataset` rows timed equal by value (#381, part 1, continued)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompt is verbatim
> below. The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#381](https://github.com/Hafeok/Varve/issues/381), part 1; not completed. Commented: [#35](https://github.com/Hafeok/Varve/issues/35) (the harness's figure, its bar) |
| **Pull request** | [#443](https://github.com/Hafeok/Varve/pull/443), continued |
| **Date** | 2026-12-11 |
| **Tool** | Claude Code 2.1.345, a cloud session. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | `claude-opus-5-5` |
| **Session identifier** | `session_01NbWSYRMTr6oGnYdvCxrE3H`, continuing `session_01NbWSYTE1vvKTcPvEDueSp6` |
| **Branch** | `claude/oxigraph-harness-381`, with `main` at ae76d58a merged in |
| **ADRs** | [0027](../adr/0027-benchmarking.md), its unaccepted amendment of 2026-12-08 extended; `AnswerCheckedBeforeTime` in [`docs/decisions/benchmarking.md`](../decisions/benchmarking.md), unaccepted, restated |

## The prompt

The maintainer's answer to the by-value question on #381 ([issuecomment-7516205580](https://github.com/Hafeok/Varve/issues/381#issuecomment-7516205580)), which offered (a) literal, (b) time the `StoreDataset` rows where equal by value exactly, labelled, and (c) a canonical-integer copy of the data:

> b

## The report

**The ruling, recorded** on #381 ([issuecomment-7621871819](https://github.com/Hafeok/Varve/issues/381#issuecomment-7621871819)).

**What changed.**
- The harness's check has two equalities (`expect.rs`, `Equality`). `Exact` for every query, RDFC-1.0 and the bulk load. `ByValue` for the `StoreDataset` workloads only: the same count and the SHA-256 of Varve's answer with `xsd:integer` and `xsd:decimal` made canonical. A by-value row is printed with `| by value (§13.4)` after its figures. Anything else still refuses the time.
- `expected.json` carries `byValueLiterals`, the number of literals in Varve's answer that are not canonical (`Answers.cs`). The harness prints it beside each by-value agreement.
- ADR 0027's amendment and `AnswerCheckedBeforeTime` say so. Both stay unaccepted.
- `update.py` and `store.py` are removed: the harness times every workload they timed.

**The figures, 2026-12-11.** A shared container, Intel Xeon @ 2.10 GHz, 4 cores; one sequence, the harness's `update` and `store` and then Varve's same rows. Every harness check passed, exit 0; every `StoreDataset` row except the default graph's scan agrees by value.

| Workload | Varve | Oxigraph (harness) | Literals canonical |
|---|---:|---:|---:|
| `INSERT DATA` 10,000 / 100,000, memory | 64.7 / 511 ms | **30.8 / 382 ms** | 1,666 / 16,666 |
| `DELETE/INSERT WHERE` over 1M, memory | 231 ms | **161 ms** | 166,666 |
| commits, memory: one of 100,000 / 100 of 1,000 / 1,000 singles | 208 / 381 / 13.5 ms | **128 / 130 / 1.56 ms** | 16,666 / 16,666 / 16,833 |
| commits on disk, Varve synced; Oxigraph default and flushed | 213 / 500 / 145 ms | 1,105 / 1,112 / 9.03 ms; 1,416 / 2,362 / 7,845 ms | as above |
| scans, memory: every quad / one predicate / default graph / lookups | **28.8 / 1.85 / 5.13 / 10.5 ms** | 457 / 54.3 / 136 / 61.1 ms | 166,666 / 9,804 / exact / 16,666 |
| scans, disk | **44.1 / 2.98 / 8.53 / 35.1 ms** | 6,325 / 436 / 1,214 / 905 ms | as above |

**#35.** Its bar is now the harness's 382 ms for `INSERT DATA` of 100,000 quads; Varve's 511 ms is 1.34× that. Recorded on #35.

**Not changed.** BSBM Q10 stays untimed. Every other figure of 2026-12-08 stands as measured on that container.
