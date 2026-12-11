// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

//! The workloads, each on the files Varve's export wrote, each checked
//! against Varve's answer before it is timed. They are the ones the
//! pyoxigraph scripts timed, with the operations the scripts called, through
//! the crate:
//!
//! - `bsbm`: the BSBM-style mix and the large CONSTRUCT (`bsbm.py`);
//! - `update`: `INSERT DATA`, `DELETE/INSERT WHERE` and RDFC-1.0 (`update.py`);
//! - `store`: commits, scans and lookups (`store.py`);
//! - `bulk`: the bulk loader (`bulk.py`);
//! - `concurrent`: single-quad commits from 1 and 8 threads, the counterpart
//!   of Varve's `--concurrent-commits`.
//!
//! The four scripts named are removed, `bsbm.py` and `bulk.py` on 2026-12-08
//! and `update.py` and `store.py` on 2026-12-11; git keeps them.
//!
//! Every write to RocksDB runs twice: with Oxigraph's default, which returns
//! before RocksDB's write-ahead log is synced (the crate offers no per-write
//! sync), and with `Store::flush()` after every commit, which flushes
//! RocksDB's memtables to its data files. Neither is called synced.

use crate::answer::{self, Answer, Failure};
use crate::expect::{agreement, describe, require_count, Agreement, Equality, Expected};
use crate::json::Json;
use crate::measure::{rate_line, repeat};
use oxigraph::io::{RdfFormat, RdfParser, RdfSerializer};
use oxigraph::model::dataset::{CanonicalizationAlgorithm, CanonicalizationHashAlgorithm};
use oxigraph::model::{Dataset, GraphNameRef, NamedNode, Quad, QuadRef};
use oxigraph::sparql::{PreparedSparqlQuery, SparqlEvaluator};
use oxigraph::store::Store;
use std::fs::File;
use std::io::BufReader;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, Instant};

// ---------------------------------------------------------------- support

fn scratch() -> PathBuf {
    std::env::var_os("TMPDIR").map(PathBuf::from).unwrap_or_else(std::env::temp_dir)
}

/// The directory stores on disk are made in, and the mount it is on.
pub fn scratch_description() -> String {
    let dir = scratch();
    let canonical = std::fs::canonicalize(&dir).unwrap_or(dir.clone());
    let mounts = std::fs::read_to_string("/proc/mounts").unwrap_or_default();
    let mount = mounts
        .lines()
        .filter_map(|l| {
            let fields: Vec<&str> = l.split(' ').collect();
            (fields.len() >= 4 && canonical.starts_with(fields[1])).then(|| (fields[1].len(), format!("{} on {} ({}, {})", fields[0], fields[1], fields[2], fields[3])))
        })
        .max_by_key(|(len, _)| *len)
        .map(|(_, m)| m)
        .unwrap_or_else(|| "unknown mount".into());
    format!("{}, {mount}", dir.display())
}

static NEXT: AtomicU64 = AtomicU64::new(0);

/// A new, empty directory for a store on disk; removed when dropped.
struct ScratchDir(PathBuf);

impl ScratchDir {
    fn new(prefix: &str) -> Result<ScratchDir, Failure> {
        let path = scratch().join(format!("{prefix}-{}-{}", std::process::id(), NEXT.fetch_add(1, Ordering::Relaxed)));
        std::fs::create_dir_all(&path)?;
        Ok(ScratchDir(path))
    }

    fn bytes(&self) -> u64 {
        fn walk(path: &Path) -> u64 {
            std::fs::read_dir(path)
                .map(|entries| {
                    entries
                        .flatten()
                        .map(|e| match e.metadata() {
                            Ok(m) if m.is_dir() => walk(&e.path()),
                            Ok(m) => m.len(),
                            Err(_) => 0,
                        })
                        .sum()
                })
                .unwrap_or(0)
        }
        walk(&self.0)
    }
}

impl Drop for ScratchDir {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.0);
    }
}

/// How a write to RocksDB is acknowledged, as each row states it.
#[derive(Clone, Copy, PartialEq, Eq)]
enum Durability {
    /// Oxigraph's default: the transaction returns once RocksDB has its write;
    /// the write-ahead log is not synced per write.
    Default,
    /// `Store::flush()` after every commit: RocksDB's memtables flushed to its
    /// data files before the commit counts as done.
    FlushEveryCommit,
}

impl Durability {
    const BOTH: [Durability; 2] = [Durability::Default, Durability::FlushEveryCommit];

    fn label(self) -> &'static str {
        match self {
            Durability::Default => "RocksDB, Oxigraph's default (no per-commit sync)",
            Durability::FlushEveryCommit => "RocksDB, Store::flush() after every commit",
        }
    }

    fn after_commit(self, store: &Store) -> Result<(), Failure> {
        if self == Durability::FlushEveryCommit {
            store.flush()?;
        }
        Ok(())
    }
}

fn read_quads(path: &Path) -> Result<Vec<Quad>, Failure> {
    let file = BufReader::new(File::open(path).map_err(|e| format!("{}: {e}", path.display()))?);
    let mut quads = Vec::new();
    for quad in RdfParser::from_format(RdfFormat::NQuads).for_reader(file) {
        quads.push(quad?);
    }
    Ok(quads)
}

fn store_lines(store: &Store) -> Result<Vec<String>, Failure> {
    let mut lines = Vec::new();
    for quad in store.iter() {
        lines.push(answer::quad_line(&quad?)?);
    }
    Ok(lines)
}

/// The full check: Oxigraph's whole store against Varve's answer. Only the
/// `StoreDataset` workloads (update and store) check a whole store, so the
/// check allows equality by value (ruling (b) on #381; see `Equality`).
fn check_store(expected: &Expected, name: &str, store: &Store) -> Result<Agreement, Failure> {
    let want = expected.answer(name)?;
    let got = answer::of_quad_lines(store_lines(store)?, true);
    println!("  check {}", describe(name, want, &got, Equality::ByValue));
    Ok(agreement(want, &got, Equality::ByValue))
}

fn ms(d: Duration) -> String {
    format!("{:.1} ms", d.as_secs_f64() * 1e3)
}

// ---------------------------------------------------------------- bsbm

/// The BSBM-style mix and the large CONSTRUCT over an in-memory store. The
/// query is parsed once, outside the time, as Varve's benchmark parses it
/// in its set-up; the time is evaluation and reading every solution.
pub fn bsbm(dir: &Path) -> Result<bool, Failure> {
    let expected = Expected::read(&dir.join("expected.json"))?;
    let store = Store::new()?;
    let started = Instant::now();
    store.load_from_reader(RdfFormat::NTriples, BufReader::new(File::open(dir.join("bsbm.nt"))?))?;
    println!("bsbm: {} triples in memory, loaded in {}", store.len()?, ms(started.elapsed()));
    let queries = Json::parse(&std::fs::read_to_string(dir.join("queries.json"))?)?;
    let mut all_agree = true;
    for pair in queries.as_array().ok_or("queries.json is not an array")? {
        let items = pair.as_array().ok_or("a query is not a pair")?;
        let name = items[0].as_str().ok_or("a query has no name")?;
        let text = items[1].as_str().ok_or("a query has no text")?;
        let query = SparqlEvaluator::new().parse_query(text)?;
        let run_once = || -> Result<Answer, Failure> {
            answer::of_results(query.clone().on_store(&store).execute()?)
        };
        let want = expected.answer(name)?;
        let got = run_once()?;
        println!("  check {}", describe(name, want, &got, Equality::Exact));
        if !agreement(want, &got, Equality::Exact).agrees() {
            all_agree = false;
            continue;
        }
        let mut failure = None;
        let stats = repeat(5, 30, |_| {
            let begin = Instant::now();
            let rows = count_results(&store, &query);
            let elapsed = begin.elapsed();
            match rows {
                Ok(rows) if rows == want.count => {}
                Ok(rows) => failure = Some(format!("{name}: {rows} rows in a timed run where Varve's answer has {}", want.count)),
                Err(e) => failure = Some(e.to_string()),
            }
            elapsed
        });
        if let Some(failure) = failure {
            return Err(failure.into());
        }
        println!("{name:26} {}  rows {}", stats.line(), want.count);
    }
    Ok(all_agree)
}

/// Reads every solution or triple of a query and counts them, as Varve's
/// benchmark and pyoxigraph's script do: no set is built inside the time. The
/// check before the first run has already found the triples distinct and equal
/// to Varve's, and each timed run's count must still be Varve's.
fn count_results(store: &Store, query: &PreparedSparqlQuery) -> Result<u64, Failure> {
    use oxigraph::sparql::QueryResults;
    Ok(match query.clone().on_store(store).execute()? {
        QueryResults::Solutions(solutions) => {
            let mut n = 0;
            for s in solutions {
                s?;
                n += 1;
            }
            n
        }
        QueryResults::Graph(triples) => {
            let mut n = 0;
            for t in triples {
                t?;
                n += 1;
            }
            n
        }
        QueryResults::Boolean(_) => 1,
    })
}

// ---------------------------------------------------------------- update

/// `INSERT DATA` into a new in-memory store, parsing inside the time;
/// `DELETE/INSERT WHERE` over the million quads; RDFC-1.0 of three graphs.
pub fn update(dir: &Path) -> Result<bool, Failure> {
    let expected = Expected::read(&dir.join("expected.json"))?;
    let mut all_agree = true;

    for n in [10_000u64, 100_000] {
        let name = format!("insert-{n}");
        let text = std::fs::read_to_string(dir.join(format!("{name}.ru")))?;
        let run = |store: &Store| -> Result<Duration, Failure> {
            let begin = Instant::now();
            SparqlEvaluator::new().parse_update(&text)?.on_store(store).execute()?;
            Ok(begin.elapsed())
        };
        let check = Store::new()?;
        run(&check)?;
        let agreed = check_store(&expected, &name, &check)?;
        if !agreed.agrees() {
            all_agree = false;
            continue;
        }
        drop(check);
        let mut failure = None;
        let stats = repeat(2, 10, |_| {
            let store = Store::new().expect("a memory store");
            let elapsed = run(&store).unwrap_or_else(|e| {
                failure = Some(e.to_string());
                Duration::ZERO
            });
            if let Err(e) = store.len().map_err(Failure::from).and_then(|len| require_count(&name, n, len as u64)) {
                failure = Some(e.to_string());
            }
            elapsed
        });
        if let Some(failure) = failure {
            return Err(failure.into());
        }
        println!("{name:22} {}{}", stats.line(), agreed.mark());
    }

    // DELETE/INSERT WHERE: the move and its reverse over one loaded store.
    let store = Store::new()?;
    let begin = Instant::now();
    store.load_from_reader(RdfFormat::NQuads, BufReader::new(File::open(dir.join("store.nq"))?))?;
    println!("delete-insert-where: {} quads loaded in {}", store.len()?, ms(begin.elapsed()));
    let requests = [std::fs::read_to_string(dir.join("move.ru"))?, std::fs::read_to_string(dir.join("back.ru"))?];
    let mut turn = 0usize;
    let mut request = |store: &Store| -> Result<Duration, Failure> {
        let text = &requests[turn & 1];
        turn += 1;
        let begin = Instant::now();
        SparqlEvaluator::new().parse_update(text)?.on_store(store).execute()?;
        Ok(begin.elapsed())
    };
    request(&store)?;
    request(&store)?;
    let moved = |store: &Store| -> Result<Answer, Failure> {
        let predicate = NamedNode::new("http://example.org/store/predicate/3")?;
        let mut lines = Vec::new();
        for quad in store.quads_for_pattern(None, Some(predicate.as_ref()), None, None) {
            let quad = quad?;
            if !quad.graph_name.is_default_graph() {
                lines.push(answer::quad_line(&quad)?);
            }
        }
        Ok(answer::of_quad_lines(lines, true))
    };
    let after_pair = "delete-insert-where, the store after each pair";
    let named = "delete-insert-where, predicate 3 in named graphs";
    let after = check_store(&expected, after_pair, &store)?;
    let pair = if after.agrees() {
        let got = moved(&store)?;
        println!("  check {}", describe(named, expected.answer(named)?, &got, Equality::ByValue));
        match agreement(expected.answer(named)?, &got, Equality::ByValue) {
            Agreement::Differs => Agreement::Differs,
            Agreement::Exact => after,
            Agreement::ByValue => Agreement::ByValue,
        }
    } else {
        Agreement::Differs
    };
    if pair.agrees() {
        let mut failure = None;
        let stats = repeat(4, 16, |_| {
            request(&store).unwrap_or_else(|e| {
                failure = Some(e.to_string());
                Duration::ZERO
            })
        });
        if let Some(failure) = failure {
            return Err(failure.into());
        }
        // 20 requests, an even number: the store is where it started.
        if check_store(&expected, after_pair, &store)? != after {
            return Err("the store after the timed requests is not Varve's".into());
        }
        println!("{:22} {}{}", "delete-insert-where", stats.line(), pair.mark());
    } else {
        all_agree = false;
    }
    drop(store);

    // RDFC-1.0: canonicalise a copy (the copy is not timed) and serialise it as
    // N-Quads inside the time, as Varve produces the canonical document.
    for name in ["canon-blank", "canon-twins", "canon-blank1000"] {
        let mut source = Dataset::new();
        for quad in RdfParser::from_format(RdfFormat::NTriples).for_reader(BufReader::new(File::open(dir.join(format!("{name}.nt")))?)) {
            source.insert(&quad?);
        }
        let run = || -> Result<(Duration, Vec<u8>), Failure> {
            let mut copy = source.clone();
            let begin = Instant::now();
            copy.canonicalize(CanonicalizationAlgorithm::Rdfc10 { hash_algorithm: CanonicalizationHashAlgorithm::Sha256 });
            let mut serializer = RdfSerializer::from_format(RdfFormat::NQuads).for_writer(Vec::new());
            for quad in copy.iter() {
                serializer.serialize_quad(quad)?;
            }
            let output = serializer.finish()?;
            Ok((begin.elapsed(), output))
        };
        let (_, output) = run()?;
        // Oxigraph writes in its own order; the canonical document is the lines sorted.
        let mut lines: Vec<&[u8]> = output.split(|b| *b == b'\n').filter(|l| !l.is_empty()).collect();
        lines.sort();
        let mut document = Vec::with_capacity(output.len());
        for line in lines {
            document.extend_from_slice(line);
            document.push(b'\n');
        }
        let want = expected.answer(name)?;
        let got = answer::of_document(&document);
        println!("  check {}", describe(name, want, &got, Equality::Exact));
        if !agreement(want, &got, Equality::Exact).agrees() {
            all_agree = false;
            continue;
        }
        let mut failure = None;
        let stats = repeat(2, 10, |_| match run() {
            Ok((elapsed, _)) => elapsed,
            Err(e) => {
                failure = Some(e.to_string());
                Duration::ZERO
            }
        });
        if let Some(failure) = failure {
            return Err(failure.into());
        }
        println!("{name:22} {}  {} triples", stats.line(), source.len());
    }

    Ok(all_agree)
}

// ---------------------------------------------------------------- store

enum Backing {
    Memory,
    Disk(Durability),
}

impl Backing {
    fn all() -> [Backing; 3] {
        [Backing::Memory, Backing::Disk(Durability::Default), Backing::Disk(Durability::FlushEveryCommit)]
    }

    fn label(&self) -> &'static str {
        match self {
            Backing::Memory => "memory (Store::new())",
            Backing::Disk(d) => d.label(),
        }
    }

    /// The directory first, so that a binding `let (_dir, store)` drops the
    /// store, which closes RocksDB, before the directory is removed.
    fn open(&self) -> Result<(Option<ScratchDir>, Store), Failure> {
        match self {
            Backing::Memory => Ok((None, Store::new()?)),
            Backing::Disk(_) => {
                let dir = ScratchDir::new("oxigraph-harness")?;
                let store = Store::open(&dir.0)?;
                Ok((Some(dir), store))
            }
        }
    }

    fn after_commit(&self, store: &Store) -> Result<(), Failure> {
        match self {
            Backing::Memory => Ok(()),
            Backing::Disk(d) => d.after_commit(store),
        }
    }
}

/// The on-disk store's commits and scans (`store.py`), and the same in memory.
pub fn store(dir_export: &Path) -> Result<bool, Failure> {
    let expected = Expected::read(&dir_export.join("expected.json"))?;
    let quads = read_quads(&dir_export.join("store.nq"))?;
    let singles = read_quads(&dir_export.join("commit-singles.nq"))?;
    let first = &quads[..100_000];
    let mut all_agree = true;

    type Workload<'a> = (&'a str, u64, Box<dyn Fn(&Store, &Backing) -> Result<Duration, Failure> + 'a>);
    let workloads: Vec<Workload<'_>> = vec![
        (
            "commit, 100,000 quads in one transaction",
            100_000,
            Box::new(|store: &Store, backing: &Backing| {
                let begin = Instant::now();
                store.extend(first.iter().cloned())?;
                backing.after_commit(store)?;
                Ok(begin.elapsed())
            }),
        ),
        (
            "commit, 100,000 quads in 100 transactions of 1,000",
            100_000,
            Box::new(|store: &Store, backing: &Backing| {
                let begin = Instant::now();
                for chunk in first.chunks(1_000) {
                    store.extend(chunk.iter().cloned())?;
                    backing.after_commit(store)?;
                }
                Ok(begin.elapsed())
            }),
        ),
        (
            "commit, 1,000 single-quad transactions into 100,000",
            101_000,
            Box::new(|store: &Store, backing: &Backing| {
                store.extend(first.iter().cloned())?;
                // The set-up ends with a flush on disk, as store.py's did, so
                // that every run starts from the same state; not timed.
                if matches!(backing, Backing::Disk(_)) {
                    store.flush()?;
                }
                let begin = Instant::now();
                for quad in &singles {
                    store.insert(quad)?;
                    backing.after_commit(store)?;
                }
                Ok(begin.elapsed())
            }),
        ),
    ];

    for backing in Backing::all() {
        for (name, count, run) in &workloads {
            let (_dir, check) = backing.open()?;
            run(&check, &backing)?;
            let agreed = check_store(&expected, name, &check)?;
            if !agreed.agrees() {
                all_agree = false;
                continue;
            }
            drop(check);
            let mut failure = None;
            let stats = repeat(1, 5, |_| {
                let result = backing.open().and_then(|(dir, store)| {
                    let elapsed = run(&store, &backing)?;
                    require_count(name, *count, store.len()? as u64)?;
                    drop(store);
                    drop(dir);
                    Ok(elapsed)
                });
                result.unwrap_or_else(|e| {
                    failure = Some(e.to_string());
                    Duration::ZERO
                })
            });
            if let Some(failure) = failure {
                return Err(failure.into());
            }
            println!("{name} | {} | {}{}", backing.label(), stats.line(), agreed.mark());
        }
    }

    // Scans over the million quads: on disk loaded by the bulk loader as
    // store.py loaded them (its bulk_load calls parallel_load_from_file), and
    // in memory.
    let predicate = quads[3].predicate.clone();
    let subjects: Vec<_> = (0..10_000).map(|i| quads[i * 97].subject.clone()).collect();
    for on_disk in [true, false] {
        let (dir, store) = if on_disk { Backing::Disk(Durability::Default).open()? } else { Backing::Memory.open()? };
        let begin = Instant::now();
        if on_disk {
            let mut loader = store.bulk_loader();
            loader.parallel_load_from_file(RdfFormat::NQuads, dir_export.join("store.nq"))?;
            loader.commit()?;
            store.flush()?;
        } else {
            store.extend(quads.iter().cloned())?;
        }
        let where_ = if on_disk { "on disk" } else { "in memory" };
        println!("scans {where_}: {} quads loaded in {}", store.len()?, ms(begin.elapsed()));
        if let Some(dir) = &dir {
            println!("scans on disk: {} bytes after the bulk load, {:.1} per quad", dir.bytes(), dir.bytes() as f64 / 1e6);
        }
        all_agree &= scans(&expected, &store, predicate.as_ref(), &subjects, where_)?;
        drop(store);
        drop(dir);
    }

    Ok(all_agree)
}

fn scans(
    expected: &Expected,
    store: &Store,
    predicate: oxigraph::model::NamedNodeRef<'_>,
    subjects: &[oxigraph::model::NamedOrBlankNode],
    where_: &str,
) -> Result<bool, Failure> {
    let mut all_agree = true;
    type Pattern<'a> = (Option<oxigraph::model::NamedOrBlankNodeRef<'a>>, Option<oxigraph::model::NamedNodeRef<'a>>, Option<GraphNameRef<'a>>);
    let scans: Vec<(&str, Vec<Pattern<'_>>, bool)> = vec![
        ("scan, every quad", vec![(None, None, None)], true),
        ("scan, one predicate", vec![(None, Some(predicate), None)], true),
        ("scan, the default graph", vec![(None, None, Some(GraphNameRef::DefaultGraph))], true),
        ("scan, 10,000 subject lookups", subjects.iter().map(|s| (Some(s.as_ref()), None, None)).collect(), false),
    ];
    for (name, patterns, distinct) in scans {
        let mut lines = Vec::new();
        for (s, p, g) in &patterns {
            for quad in store.quads_for_pattern(*s, *p, None, *g) {
                lines.push(answer::quad_line(&quad?)?);
            }
        }
        let want = expected.answer(name)?;
        let got = answer::of_quad_lines(lines, distinct);
        println!("  check {}", describe(name, want, &got, Equality::ByValue));
        let agreed = agreement(want, &got, Equality::ByValue);
        if !agreed.agrees() {
            all_agree = false;
            continue;
        }
        let mut failure = None;
        let stats = repeat(3, 10, |_| {
            let begin = Instant::now();
            let mut n = 0u64;
            for (s, p, g) in &patterns {
                for quad in store.quads_for_pattern(*s, *p, None, *g) {
                    if let Err(e) = quad {
                        failure = Some(e.to_string());
                    }
                    n += 1;
                }
            }
            let elapsed = begin.elapsed();
            if n != want.count {
                failure = Some(format!("{name}: {n} quads in a timed run where Varve's answer has {}", want.count));
            }
            elapsed
        });
        if let Some(failure) = failure {
            return Err(failure.into());
        }
        println!("{name} | {where_} | {}{}", stats.line(), agreed.mark());
    }
    Ok(all_agree)
}

// ---------------------------------------------------------------- bulk

/// The bulk loader on an N-Quads file, into an empty store on disk:
/// `bulk_loader().parallel_load_from_file`, as pyoxigraph's `bulk_load(path=…)`
/// calls it, then `commit`; and the same with a flush after the commit.
pub fn bulk(file: &Path, runs: usize) -> Result<bool, Failure> {
    let expected_path = PathBuf::from(format!("{}.expected.json", file.display()));
    let expected = Expected::read(&expected_path)?;
    let want = expected.answer("bulk load")?.clone();
    for durability in Durability::BOTH {
        let mut checked = false;
        let mut times = Vec::new();
        let mut sizes = Vec::new();
        for _ in 0..runs {
            let dir = ScratchDir::new("oxigraph-bulk")?;
            let store = Store::open(&dir.0)?;
            let begin = Instant::now();
            let mut loader = store.bulk_loader();
            loader.parallel_load_from_file(RdfFormat::NQuads, file)?;
            loader.commit()?;
            durability.after_commit(&store)?;
            let elapsed = begin.elapsed();
            if checked {
                require_count("bulk load", want.count, store.len()? as u64)?;
            } else {
                let got = answer::of_quad_lines(store_lines(&store)?, true);
                println!("  check {}", describe("bulk load", &want, &got, Equality::Exact));
                if !agreement(&want, &got, Equality::Exact).agrees() {
                    return Ok(false);
                }
                checked = true;
            }
            drop(store);
            let size = dir.bytes();
            println!(
                "  run: {:.1} s, {:.0} quads/s, {:.2} GB on disk ({:.1} B/quad)",
                elapsed.as_secs_f64(),
                want.count as f64 / elapsed.as_secs_f64(),
                size as f64 / 1e9,
                size as f64 / want.count as f64
            );
            times.push(elapsed);
            sizes.push(size);
        }
        let stats = crate::measure::Stats { warm: 0, runs: times.clone() };
        let rates: Vec<f64> = times.iter().map(|t| want.count as f64 / t.as_secs_f64()).collect();
        println!(
            "bulk load, {} quads | {} | {} | {} | {:.1}–{:.1} B/quad",
            want.count,
            durability.label(),
            stats.line(),
            rate_line(&rates, "quads/s"),
            *sizes.iter().min().unwrap() as f64 / want.count as f64,
            *sizes.iter().max().unwrap() as f64 / want.count as f64
        );
    }
    Ok(true)
}

// ---------------------------------------------------------------- concurrent

/// Single-quad commits from 1 and 8 threads for `seconds`, after one second
/// of warm-up, each row `runs` times into a new store: the counterpart of
/// Varve's `--concurrent-commits`, with the same quads. The check is the
/// count: every commit's quad is distinct, so the store holds one a commit.
pub fn concurrent(seconds: u64, runs: usize) -> Result<bool, Failure> {
    for backing in Backing::all() {
        for writers in [1usize, 8] {
            let mut rates = Vec::new();
            for _ in 0..runs {
                let (_dir, store) = backing.open()?;
                let count = AtomicU64::new(0);
                let run_for = |length: u64| -> Result<(), Failure> {
                    let end = Instant::now() + Duration::from_secs(length);
                    std::thread::scope(|scope| -> Result<(), Failure> {
                        let handles: Vec<_> = (0..writers)
                            .map(|w| {
                                let store = &store;
                                let count = &count;
                                let backing = &backing;
                                scope.spawn(move || -> Result<(), String> {
                                    let p = NamedNode::new_unchecked("http://ex/p");
                                    let o = NamedNode::new_unchecked(format!("http://ex/w{w}"));
                                    while Instant::now() < end {
                                        let n = count.fetch_add(1, Ordering::Relaxed) + 1;
                                        let s = NamedNode::new_unchecked(format!("http://ex/s{n}-{length}"));
                                        store.insert(QuadRef::new(&s, &p, &o, GraphNameRef::DefaultGraph)).map_err(|e| e.to_string())?;
                                        backing.after_commit(store).map_err(|e| e.to_string())?;
                                    }
                                    Ok(())
                                })
                            })
                            .collect();
                        for handle in handles {
                            handle.join().map_err(|_| "a writer panicked")??;
                        }
                        Ok(())
                    })
                };
                // A run that has not ended a minute after its writers should
                // have stopped is reported as stalled, with where it stands,
                // and the harness exits: its writers cannot be stopped from
                // outside, and no time is reported for the row.
                let (done, watch) = std::sync::mpsc::channel::<()>();
                let label = backing.label();
                let run = rates.len() + 1;
                let limit = Duration::from_secs(1 + seconds + 60);
                let watchdog = std::thread::spawn(move || {
                    if let Err(std::sync::mpsc::RecvTimeoutError::Timeout) = watch.recv_timeout(limit) {
                        println!(
                            "concurrent commits | {label} | {writers} writers | STALLED: run {} of {runs} had not ended {} s after its writers were due to stop; no time is reported",
                            run,
                            limit.as_secs() - 1 - seconds
                        );
                        std::process::exit(3);
                    }
                });
                run_for(1)?;
                let warm = count.swap(0, Ordering::Relaxed);
                run_for(seconds)?;
                drop(done);
                watchdog.join().map_err(|_| "the watchdog panicked")?;
                let timed = count.load(Ordering::Relaxed);
                require_count("concurrent commits", warm + timed, store.len()? as u64)?;
                rates.push(timed as f64 / seconds as f64);
            }
            println!("concurrent commits | {} | {writers} writers | {}", backing.label(), rate_line(&rates, "commits/s"));
        }
    }
    Ok(true)
}
