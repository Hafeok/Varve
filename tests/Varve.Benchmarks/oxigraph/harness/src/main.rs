// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

//! The Oxigraph harness (#381): Oxigraph's own Rust library, through the
//! `oxigraph` crate's public API, on the files Varve's benchmarks export.
//! It contains nothing of Oxigraph's source (constraint 6).
//!
//! Every workload's answer is checked against Varve's (`expected.json`)
//! before a time is taken, and a workload whose answer differs is reported
//! as such and never timed.
//!
//! ```text
//! varve-oxigraph-harness bsbm <bsbm-export-dir>
//! varve-oxigraph-harness update <update-export-dir>
//! varve-oxigraph-harness store <update-export-dir>
//! varve-oxigraph-harness bulk <file.nq> [runs]
//! varve-oxigraph-harness concurrent <seconds> [runs]
//! ```
//!
//! Stores on disk are made under `$TMPDIR` and deleted afterwards.

mod answer;
mod expect;
mod json;
mod measure;
mod workloads;

use answer::Failure;
use std::process::ExitCode;

fn main() -> ExitCode {
    let args: Vec<String> = std::env::args().skip(1).collect();
    print_header();
    let result: Result<bool, Failure> = match args.iter().map(String::as_str).collect::<Vec<_>>().as_slice() {
        ["bsbm", dir] => workloads::bsbm(dir.as_ref()),
        ["update", dir] => workloads::update(dir.as_ref()),
        ["store", dir] => workloads::store(dir.as_ref()),
        ["bulk", file] => workloads::bulk(file.as_ref(), 3),
        ["bulk", file, runs] => runs.parse().map_err(Failure::from).and_then(|r| workloads::bulk(file.as_ref(), r)),
        ["concurrent", seconds] => seconds.parse().map_err(Failure::from).and_then(|s| workloads::concurrent(s, 3)),
        ["concurrent", seconds, runs] => seconds
            .parse()
            .map_err(Failure::from)
            .and_then(|s| runs.parse().map_err(Failure::from).and_then(|r| workloads::concurrent(s, r))),
        _ => {
            eprintln!("usage: varve-oxigraph-harness bsbm <dir> | update <dir> | store <dir> | bulk <file.nq> [runs] | concurrent <seconds> [runs]");
            return ExitCode::from(2);
        }
    };
    match result {
        Ok(true) => ExitCode::SUCCESS,
        Ok(false) => {
            eprintln!("at least one workload disagreed with Varve and was not timed");
            ExitCode::from(1)
        }
        Err(error) => {
            eprintln!("error: {error}");
            ExitCode::from(1)
        }
    }
}

/// What every report states first: the engine, how it was built, and where it ran.
fn print_header() {
    let lock = include_str!("../Cargo.lock");
    let version = lock
        .split("[[package]]")
        .find(|p| p.contains("name = \"oxigraph\"\n"))
        .and_then(|p| p.lines().find(|l| l.starts_with("version = ")))
        .map(|l| l.trim_start_matches("version = ").trim_matches('"'))
        .unwrap_or("unknown");
    let cpu = std::fs::read_to_string("/proc/cpuinfo")
        .ok()
        .and_then(|c| c.lines().find(|l| l.starts_with("model name")).map(|l| l.split(':').nth(1).unwrap_or("").trim().to_owned()))
        .unwrap_or_else(|| "unknown".into());
    let kernel = std::fs::read_to_string("/proc/sys/kernel/osrelease").map(|s| s.trim().to_owned()).unwrap_or_default();
    let threads = std::thread::available_parallelism().map(|n| n.get()).unwrap_or(0);
    println!("# oxigraph {version} (crate, default features), {}", env!("HARNESS_RUSTC"));
    println!(
        "# build: {}, lto = true, codegen-units = 1, panic = abort (Oxigraph's release profile); target {}",
        env!("HARNESS_PROFILE"),
        env!("HARNESS_TARGET")
    );
    println!("# machine: {cpu}, {threads} threads, kernel {kernel}; scratch {}", workloads::scratch_description());
}
