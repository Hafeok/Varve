# Oxigraph through a Rust harness, answers checked before times (#381, part 1)

> **Recorded contemporaneously**, by the session that did the work, under
> [ADR 0033](../adr/0033-commit-traceability.md). The prompts are verbatim
> below. The transcript itself is held by the maintainer.

| | |
|---|---|
| **Issues** | [#381](https://github.com/Hafeok/Varve/issues/381), part 1; not completed. Filed from it: [#434](https://github.com/Hafeok/Varve/issues/434) (the flush stall), [#440](https://github.com/Hafeok/Varve/issues/440) (BSBM on disk, part 2), [#441](https://github.com/Hafeok/Varve/issues/441) (a scheduled report). Commented: [#35](https://github.com/Hafeok/Varve/issues/35) (its bar moves) |
| **Pull request** | [#443](https://github.com/Hafeok/Varve/pull/443) |
| **Date** | 2026-12-08 |
| **Tool** | Claude Code 2.1.339, a cloud session. Not the maintainer's delegate (ADR 0239 point 1) |
| **Model** | *Left for the maintainer.* This tool's configuration keeps model identifiers out of every file it pushes, so the maintainer fills it in from the session's metadata (ADR 0033, ADR 0241 point 3). The session reported its identifier in its final message. |
| **Session identifier** | `session_01NbWSYTE1vvKTcPvEDueSp6` |
| **Branch** | `claude/oxigraph-harness-381`, from `main` at 953331a7 |
| **ADRs** | [0027](../adr/0027-benchmarking.md) amended 2026-12-08, unaccepted; three keys in [`docs/decisions/benchmarking.md`](../decisions/benchmarking.md), unaccepted |

## The prompts

The session prompt:

> Session prompt: a Rust harness for Oxigraph (#381, part 1)
> Paste into a fresh session on `Hafeok/varve`. Read `AGENTS.md` first and follow it in full. Then read #381, ADR 0027 (benchmarking), `tests/Varve.Benchmarks/README.md` in full, and every script under `tests/Varve.Benchmarks/oxigraph/`.
> What this is
> Varve's comparisons with Oxigraph are made through pyoxigraph, its Python binding, which builds a Python object per solution that the Rust library does not pay for. ADR 0027 says the comparison with Oxigraph proper is owed. 1.0 needs one published run on stated hardware (#381 part 2). This session builds the means: a Rust harness that calls the `oxigraph` crate directly and runs the same workloads on the same files as the .NET benchmarks.
> Part 2, the published run, is not in this session. It needs the dedicated hardware, which does not exist yet.
> Rulings
>
> 1. Behaviour only, never source. Constraint 6: no code copied from Oxigraph. The harness calls the crate's public API and contains nothing of its source.
> 2. Outside every build. The harness lives under `tests/Varve.Benchmarks/oxigraph/`, beside the Python scripts. CI's build never compiles it, nothing shipped depends on it, and no .NET project references it. Say in the plan how a reader builds and runs it.
> 3. Pinned. The `oxigraph` crate version is pinned, `Cargo.lock` is checked in, and the README states the crate version, the Rust toolchain and the build profile beside every row.
> 4. The same workloads, checked equal. Each workload reads the same files as Varve's. Where a workload returns rows, the harness checks the counts against Varve's at setup and refuses to report a time for a run whose answer differs.
> 5. Durability stated beside every write row. Varve flushes each commit; Oxigraph's RocksDB store does not sync by default. Every write row says what each side guarantees. Where Oxigraph can be configured to sync, run both settings.
> 6. Medians and spread, in the form the README's tables use. One run per row is not a result.
> 7. The pyoxigraph rows stay until the harness has replaced each one. Then remove each script, or say why it stays (the differential run against Oxigraph's answers may be one).
> 8. A reader never expects one thing and gets another (the maintainer, 2026-11-19). The rows where Varve is slower are shown with the same prominence as those where it is faster, and figures measured on a shared container say so.
>
> Workloads
> Replacing pyoxigraph wherever a row compares in process:
>
> * the BSBM-style mix (`bsbm.py`);
> * `INSERT DATA` of N quads, and `DELETE/INSERT WHERE` over a million quads (`update.py`), which also settles #35's bar;
> * RDFC-1.0;
> * the on-disk store: commits, scans and lookups (`store.py`);
> * the bulk loader (`bulk.py`).
>
> Plan questions
> Post the plan on #381 and wait for the maintainer's answer before building.
>
> 1. The toolchain in this environment. Whether `rustup`, `cargo` and crates.io are reachable from this session. If not, say so with the exact refusal, and stop: the maintainer decides whether to allow it. Do not fetch crates by another route.
> 2. Where the harness lives, its layout, and how a reader builds and runs it.
> 3. What the dependency register and ADR 0027 record for a Rust program that is not a dependency of anything shipped. Propose the dated amendment to ADR 0027, filed unaccepted: the Oxigraph comparison is no longer deferred, and how it is made.
> 4. For each workload: the files, the operation, what is checked equal, and the pyoxigraph row it replaces.
> 5. Workloads missing from the suite that the published run should have: at least concurrent writers, as-of reads, a large CONSTRUCT, and the inference closure build (Varve only, stated as such). Propose which go into Varve's benchmarks now and which wait.
> 6. What the published run (part 2) needs from the performance environment, and what can be compared on this container now, with the caveat stated.
> 7. Whether a scheduled report on the same hardware should exist afterwards. ADR 0027 rules out a gate; this would be a report.
>
> Gate
>
> * The harness builds and runs from a clean checkout with the steps the README gives.
> * Every workload's answer is checked equal to Varve's before a time is reported.
> * CI's build is unchanged: no job compiles the harness.
> * The README's in-process Oxigraph rows are re-measured with the harness on this container, stated as a shared container, beside the pyoxigraph rows until each is replaced.
>
> Not in this work
>
> * The published run on dedicated hardware (#381 part 2).
> * Any change to Varve's product code. A slow row is a finding and an issue, not a fix here.
> * Any optimisation of Oxigraph's settings beyond the durability setting of ruling 5. Defaults are compared as defaults, and said so.
>
> How this lands
>
> * Issues are the work log. Comment on #381 when you start. Decisions, questions and blockers go there when they arise. Work you find and don't do becomes its own issue at once.
> * You are a cloud session, not the maintainer's delegate (ADR 0239). File every decision unaccepted. Never write `accepted-by` on a decision set, and never land.
> * Never write the approval line, for any hash, anywhere, including in a report. Report a head as "head `<full 40-character sha>`", with its hosted result after reading every failed job.
> * The description carries `Refs #381`, with no closing keyword: #381 stays open for part 2.
> * ADR status lines read "Accepted — filed unaccepted by …".
> * Commits: as `Claude (Emil) <claude+emil@okkels-klein.dk>`, signed with the agent key. Never `git commit -s`. The co-author trailer is exactly `Co-Authored-By: Claude <noreply@anthropic.com>`; no commit message names a model.
> * Branch: `claude/oxigraph-harness-381`. If a push is refused, say so on #381 with the exact refusal and do not try another route.
> * Never edit a release descriptor that `main` holds (#358).
> * When `main` moves, merge it in. Never rebase a pushed branch, and never force-push.
> * No suppression or downgrade of DD or VARVE rules. Never weaken a gate to make a test pass.
>
> Close-out
> `docs/sessions/2026-11-<name>.md` and a `docs/traceability/` record: the pull request, the crate version and toolchain, each workload's figures for Varve, the harness and pyoxigraph side by side, what was checked equal, the pyoxigraph scripts removed or kept and why, and anything deferred as a linked issue.

The maintainer's answer to the plan, posted by the session on #381 as the work log:

> For the Oxigraph harness session (#381).
>
> The plan is accepted. Use branch `claude/oxigraph-harness-381`.
>
> 1. Durability: run every write row with Oxigraph's default and with a
>    `Store::flush()` after every commit. Label each as exactly that, say
>    that the crate offers no per-write sync, and never call the flush
>    "synced". If Varve has a setting that relaxes its flush per commit,
>    run that too, so there is one pair at equal durability; say which
>    setting.
> 2. #35's bar moves to the harness's figure. Record the pyoxigraph and
>    harness figures on #35 and say the bar moved and why.
> 3. Crate 0.5.13, with pyoxigraph 0.5.13 re-run beside it. Note for part
>    2 that the server image moves to the same version.
> 4. The large CONSTRUCT and the Oxigraph side of concurrent writers go
>    in this pull request, each with its Varve counterpart. Split either
>    out if it grows the change well beyond the harness.
>
> Also:
> 5. The build profile: build the harness with the release profile
>    Oxigraph publishes its own binaries with (check its repository's
>    build settings), not cargo's defaults if they differ. State the
>    profile beside the rows. No machine-specific tuning on either side;
>    say what CPU target each side used.
> 6. The answer check: time only queries on which Varve and Oxigraph
>    agree. For any workload query among the differential run's known
>    disagreements, say so and leave it out of the timed rows.
> 7. Say what `expected.json` holds for each workload: counts alone, or a
>    hash of the canonical answer as well. Prefer the hash where the
>    answer is a set of rows.

## The report

**The crate and the toolchain.**
- `oxigraph` 0.5.13, default features (RocksDB from source), pinned `=0.5.13` with `Cargo.lock`.
- rustc 1.100.1, pinned by `rust-toolchain.toml`.
- Oxigraph's own release profile: `lto = true`, `codegen-units = 1`, `panic = "abort"`.
- Baseline x86-64 target (`fxsr,sse,sse2`).

On the .NET side: SDK 10.0.404, runtime 10.0.15, RyuJIT `x86-64-v4` (the host default), BenchmarkDotNet 0.15.8. pyoxigraph 0.5.13 ran beside both.

**The figures.** These are from one sequence on a shared container: Intel Xeon @ 2.30 GHz, 4 cores. Each figure is a median. The README section "Oxigraph through a Rust harness" has the spreads.

| Workload | Varve | Harness | pyoxigraph 0.5.13 | Checked equal |
|---|---:|---:|---:|---|
| BSBM Q1 | 104 µs | 482 µs | 1,027 µs | SHA-256 of the solutions |
| BSBM Q2 | 12.0 µs | 58.4 µs | 110 µs | SHA-256 |
| BSBM Q3 | 131 µs | 1,550 µs | 1,550 µs | SHA-256 |
| BSBM Q4 | 223 µs | 1,570 µs | 1,500 µs | SHA-256 |
| BSBM Q5 | 4.61 ms | 8.09 ms | 10.43 ms | SHA-256 |
| BSBM Q7 | 22.6 µs | 88.9 µs | 145 µs | SHA-256 |
| BSBM Q8 | 18.9 µs | 62.7 µs | 104 µs | SHA-256 |
| BSBM Q10 | 4.23 ms | not timed | 5.54 ms | equal by value only (§13.4) |
| BSBM Qa | 5.83 ms | 14.7 ms | 22.47 ms | SHA-256 |
| BSBM Qc, CONSTRUCT | 38.2 ms | 137 ms | 162 ms | SHA-256 of 84,975 distinct triples |
| RDFC-1.0 Blank / Twins / Blank1000 | 279 / 281 / 217 ms | 315 / 325 / 230 ms | 476 / 397 / 296 ms | the document, byte for byte |
| `INSERT DATA` 10,000 / 100,000 | 44.0 / 410.6 ms | not timed | 30.8 / 337.6 ms | equal by value only |
| `DELETE/INSERT WHERE` over 1M | 227.2 ms | not timed | 147.9 ms | equal by value only |
| commits, three workloads | see the README | not timed | see the README | equal by value only |
| scan, the default graph, memory / disk | 3.90 / 6.30 ms | 123 / 824 ms | — / 943 ms | SHA-256 of 166,666 quads |
| scans, three others | see the README | not timed | see the README | equal by value only |
| bulk load, 10M quads | 47.5 s, synced | 43.1 s default, 41.8 s flushed | 39.8 s | SHA-256 of 10,000,000 quads |
| concurrent commits, memory, 1 / 8 writers | 67,894–75,270 / 61,140–63,026 per s | 461,704 / 169,768 per s | — | the count |
| concurrent, RocksDB flushed per commit, 8 writers | — | **stalled** (#434) | — | — |

**What was checked equal.** Before each workload's first timed run, the harness compares its answer with Varve's `expected.json`: a count, and for a set of rows the SHA-256 of its canonical lines. It times nothing that differs. The only difference found is §13.4's typed literals stored by value. A diagnostic hash shows that Oxigraph's answers equal Varve's with `xsd:integer` and `xsd:decimal` made canonical, exactly. Whether such rows may be timed, labelled, is asked on #381 (issuecomment-7516205580) and was not answered in this session. They stay untimed.

**The scripts.**
- `bsbm.py` and `bulk.py` are removed. The harness times what they timed, with the answer checked.
- `update.py` and `store.py` stay. Their workloads are the untimed ones, and ADR 0027's amendment keeps a pyoxigraph row until the harness replaces it.
- `differential.py` stays. It times nothing, and it records Oxigraph's answers for §13.4.

**The gate.**
- The harness builds and runs from a clean clone with the README's steps. This was checked by cloning the branch, exporting, building `--locked` and running `bsbm`.
- Every answer is checked before a time.
- CI's build is unchanged: no cargo job, and the benchmark project excludes the harness's directory.
- The README's in-process Oxigraph rows are re-measured with the harness on this container, stated as a shared container, beside pyoxigraph 0.5.13. The exception is the rows that wait on the by-value ruling.

**Deferred, each a linked issue:**
- the stall's cause, #434;
- BSBM on disk, #440;
- a scheduled report, #441;
- for part 2, the server image moves to Oxigraph 0.5.13, noted on #381.
