// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

//! Records how the harness was built, so every report states it: the
//! compiler, the profile and the CPU features the code was compiled for.

use std::env;
use std::process::Command;

fn main() {
    let rustc = env::var("RUSTC").unwrap_or_else(|_| "rustc".into());
    let version = Command::new(rustc)
        .arg("-V")
        .output()
        .ok()
        .and_then(|o| String::from_utf8(o.stdout).ok())
        .unwrap_or_default();
    println!("cargo:rustc-env=HARNESS_RUSTC={}", version.trim());
    println!(
        "cargo:rustc-env=HARNESS_PROFILE={} (opt-level {})",
        env::var("PROFILE").unwrap_or_default(),
        env::var("OPT_LEVEL").unwrap_or_default()
    );
    println!(
        "cargo:rustc-env=HARNESS_TARGET={} [{}]",
        env::var("TARGET").unwrap_or_default(),
        env::var("CARGO_CFG_TARGET_FEATURE").unwrap_or_default()
    );
    println!("cargo:rerun-if-changed=build.rs");
}
