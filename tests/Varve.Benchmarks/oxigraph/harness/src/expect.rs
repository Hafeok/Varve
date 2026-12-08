// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

//! Varve's answers, read from the `expected.json` its export wrote, and the
//! check that stands between a run and its time: an answer that differs from
//! Varve's is reported with both sides and never timed.

use crate::answer::{Answer, Failure};
use crate::json::Json;
use std::path::Path;

pub struct Expected {
    answers: Vec<(String, Answer)>,
}

impl Expected {
    pub fn read(path: &Path) -> Result<Expected, Failure> {
        let text = std::fs::read_to_string(path).map_err(|e| format!("{}: {e}", path.display()))?;
        let json = Json::parse(&text)?;
        let members = json.get("answers").and_then(Json::as_object).ok_or("expected.json has no answers")?;
        let mut answers = Vec::new();
        for (name, value) in members {
            let kind = match value.get("kind").and_then(Json::as_str) {
                Some("solutions") => "solutions",
                Some("triples") => "triples",
                Some("quads") => "quads",
                Some("document") => "document",
                other => return Err(format!("{name}: unknown kind {other:?}").into()),
            };
            let count = value.get("count").and_then(Json::as_u64).ok_or_else(|| format!("{name}: no count"))?;
            let sha256 = value.get("sha256").and_then(Json::as_str).map(str::to_owned);
            let sha256_by_value = value.get("sha256ByValue").and_then(Json::as_str).map(str::to_owned);
            answers.push((name.clone(), Answer { kind, count, sha256, sha256_by_value }));
        }
        Ok(Expected { answers })
    }

    pub fn answer(&self, name: &str) -> Result<&Answer, Failure> {
        self.answers
            .iter()
            .find(|(n, _)| n == name)
            .map(|(_, a)| a)
            .ok_or_else(|| format!("expected.json has no answer named {name:?}").into())
    }
}

/// Whether Oxigraph's answer is Varve's. A count is compared always; a hash
/// whenever Varve's answer carries one.
pub fn agrees(expected: &Answer, actual: &Answer) -> bool {
    expected.kind == actual.kind
        && expected.count == actual.count
        && (expected.sha256.is_none() || expected.sha256 == actual.sha256)
}

/// One line saying how the two answers compare.
pub fn describe(name: &str, expected: &Answer, actual: &Answer) -> String {
    if agrees(expected, actual) {
        format!(
            "{name}: agrees with Varve ({} {}{})",
            actual.count,
            actual.kind,
            if expected.sha256.is_some() { ", SHA-256 equal" } else { ", count only" }
        )
    } else if expected.kind == actual.kind
        && expected.count == actual.count
        && expected.sha256_by_value.is_some()
        && expected.sha256_by_value == actual.sha256
    {
        format!(
            "{name}: DISAGREES with Varve, not timed: the same {} {}, but its typed literals differ, equal only by value \
             (xsd:integer and xsd:decimal written canonically: the stored-by-value behaviour of docs/spec/sparql-evaluation.md §13.4)",
            actual.count, actual.kind
        )
    } else {
        format!(
            "{name}: DISAGREES with Varve, not timed: Varve {} {} sha256 {}, Oxigraph {} {} sha256 {}",
            expected.count,
            expected.kind,
            expected.sha256.as_deref().unwrap_or("-"),
            actual.count,
            actual.kind,
            actual.sha256.as_deref().unwrap_or("-")
        )
    }
}

/// Checks a count alone, inside a timed run's loop, where hashing each time
/// would cost more than it tells; the full check ran before the first run.
pub fn require_count(name: &str, expected: u64, actual: u64) -> Result<(), Failure> {
    if expected == actual {
        Ok(())
    } else {
        Err(format!("{name}: {actual} where Varve's answer has {expected}; no time is reported").into())
    }
}
