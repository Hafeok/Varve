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
            let by_value_literals = value.get("byValueLiterals").and_then(Json::as_u64);
            answers.push((name.clone(), Answer { kind, count, sha256, sha256_by_value, by_value_literals }));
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

/// Which equality a workload's check allows.
///
/// - `Exact`: Oxigraph's answer is Varve's, term for term. Every query
///   workload (the BSBM mix, the CONSTRUCT), RDFC-1.0 and the bulk load.
/// - `ByValue`: Oxigraph's answer is Varve's, or is Varve's with every
///   xsd:integer and xsd:decimal literal written canonically, and nothing
///   else differs. The `StoreDataset` rows only, by the maintainer's ruling
///   (b) on #381 of 2026-12-11: that data writes non-canonical integers on
///   purpose, and Oxigraph stores typed literals by value
///   (docs/spec/sparql-evaluation.md §13.4). A query is never checked this
///   way: a query answer that differs in its terms is a disagreement.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Equality {
    Exact,
    ByValue,
}

/// How Oxigraph's answer compares with Varve's under a workload's equality.
#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum Agreement {
    /// The same answer, term for term (or count for count where Varve's
    /// answer carries no hash).
    Exact,
    /// The same answer by value only, which the workload's equality allows.
    ByValue,
    /// Not the same: the run is not timed.
    Differs,
}

impl Agreement {
    pub fn agrees(self) -> bool {
        self != Agreement::Differs
    }

    /// What a timed row carries after its figures, so a by-value row is
    /// never read as an exact one.
    pub fn mark(self) -> &'static str {
        match self {
            Agreement::ByValue => " | by value (§13.4)",
            _ => "",
        }
    }
}

fn same_shape(expected: &Answer, actual: &Answer) -> bool {
    expected.kind == actual.kind && expected.count == actual.count
}

fn equal_by_value(expected: &Answer, actual: &Answer) -> bool {
    same_shape(expected, actual) && expected.sha256_by_value.is_some() && expected.sha256_by_value == actual.sha256
}

/// Whether Oxigraph's answer is Varve's. A count is compared always; a hash
/// whenever Varve's answer carries one.
pub fn agreement(expected: &Answer, actual: &Answer, equality: Equality) -> Agreement {
    if same_shape(expected, actual) && (expected.sha256.is_none() || expected.sha256 == actual.sha256) {
        Agreement::Exact
    } else if equality == Equality::ByValue && equal_by_value(expected, actual) {
        Agreement::ByValue
    } else {
        Agreement::Differs
    }
}

/// One line saying how the two answers compare.
pub fn describe(name: &str, expected: &Answer, actual: &Answer, equality: Equality) -> String {
    match agreement(expected, actual, equality) {
        Agreement::Exact => format!(
            "{name}: agrees with Varve ({} {}{})",
            actual.count,
            actual.kind,
            if expected.sha256.is_some() { ", SHA-256 equal" } else { ", count only" }
        ),
        Agreement::ByValue => format!(
            "{name}: agrees with Varve by value: the same {} {}; Oxigraph answers {} typed literals in canonical form \
             (xsd:integer and xsd:decimal: the stored-by-value behaviour of docs/spec/sparql-evaluation.md §13.4)",
            actual.count,
            actual.kind,
            expected.by_value_literals.map_or_else(|| "some".to_owned(), |n| n.to_string())
        ),
        Agreement::Differs if equal_by_value(expected, actual) => format!(
            "{name}: DISAGREES with Varve, not timed: the same {} {}, but its typed literals differ, equal only by value \
             (xsd:integer and xsd:decimal written canonically: the stored-by-value behaviour of docs/spec/sparql-evaluation.md §13.4); \
             this workload's check is exact",
            actual.count, actual.kind
        ),
        Agreement::Differs => format!(
            "{name}: DISAGREES with Varve, not timed: Varve {} {} sha256 {}, Oxigraph {} {} sha256 {}",
            expected.count,
            expected.kind,
            expected.sha256.as_deref().unwrap_or("-"),
            actual.count,
            actual.kind,
            actual.sha256.as_deref().unwrap_or("-")
        ),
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
