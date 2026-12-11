// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

//! Oxigraph's answer in the canonical form Varve's `expected.json` holds
//! (`tests/Varve.Benchmarks/Answers.cs`): a count and, for a set of rows,
//! the SHA-256 of its lines sorted by their UTF-8 bytes.
//!
//! - solutions: a first line of the projected variables' names, then one line
//!   per solution, each term in N-Triples syntax or empty when unbound,
//!   separated by tabs; the solution lines sorted, duplicates kept;
//! - triples and quads: N-Triples or N-Quads lines, distinct, sorted;
//! - a document: its bytes as written.
//!
//! A blank node is refused, not hashed: its label is the engine's own.

use oxigraph::model::{GraphName, NamedOrBlankNode, Quad, Term, Triple};
use oxigraph::sparql::QueryResults;
use sha2::{Digest, Sha256};
use std::fmt::Write;

#[derive(Debug, Clone, PartialEq, Eq)]
pub struct Answer {
    pub kind: &'static str,
    pub count: u64,
    pub sha256: Option<String>,
    /// Varve's answer with every xsd:integer and xsd:decimal literal in its
    /// canonical form. It times a run only where the workload's equality is
    /// `Equality::ByValue` (the `StoreDataset` rows); for a query it only says
    /// why the check failed.
    pub sha256_by_value: Option<String>,
    /// How many xsd:integer and xsd:decimal literals in Varve's answer are
    /// not in canonical form: the number a by-value agreement rests on.
    pub by_value_literals: Option<u64>,
}

pub type Failure = Box<dyn std::error::Error>;

fn hex(bytes: &[u8]) -> String {
    let mut out = String::with_capacity(bytes.len() * 2);
    for b in bytes {
        write!(out, "{b:02x}").unwrap();
    }
    out
}

fn digest(header: Option<&str>, lines: &[String], distinct: bool) -> (u64, String) {
    let mut hash = Sha256::new();
    if let Some(header) = header {
        hash.update(header.as_bytes());
        hash.update(b"\n");
    }
    let mut count = 0;
    for (index, line) in lines.iter().enumerate() {
        if distinct && index > 0 && lines[index - 1] == *line {
            continue;
        }
        count += 1;
        hash.update(line.as_bytes());
        hash.update(b"\n");
    }
    (count, hex(&hash.finalize()))
}

fn term(term: &Term) -> Result<String, Failure> {
    if matches!(term, Term::BlankNode(_)) {
        return Err("an answer holds a blank node; its label is the engine's own and is not hashed".into());
    }
    Ok(term.to_string())
}

fn subject(subject: &NamedOrBlankNode) -> Result<String, Failure> {
    if matches!(subject, NamedOrBlankNode::BlankNode(_)) {
        return Err("an answer holds a blank node; its label is the engine's own and is not hashed".into());
    }
    Ok(subject.to_string())
}

pub fn triple_line(t: &Triple) -> Result<String, Failure> {
    Ok(format!("{} {} {} .", subject(&t.subject)?, t.predicate, term(&t.object)?))
}

pub fn quad_line(q: &Quad) -> Result<String, Failure> {
    let s = subject(&q.subject)?;
    let o = term(&q.object)?;
    Ok(match &q.graph_name {
        GraphName::DefaultGraph => format!("{s} {} {o} .", q.predicate),
        GraphName::NamedNode(g) => format!("{s} {} {o} {g} .", q.predicate),
        GraphName::BlankNode(_) => {
            return Err("an answer holds a blank node graph name; its label is the engine's own".into());
        }
    })
}

/// Reads a query's results to the end and returns its answer.
pub fn of_results(results: QueryResults<'_>) -> Result<Answer, Failure> {
    match results {
        QueryResults::Solutions(solutions) => {
            let header = solutions.variables().iter().map(|v| v.as_str()).collect::<Vec<_>>().join("\t");
            let mut lines = Vec::new();
            for solution in solutions {
                let solution = solution?;
                let mut line = String::new();
                for (index, value) in solution.values().iter().enumerate() {
                    if index > 0 {
                        line.push('\t');
                    }
                    if let Some(value) = value {
                        line.push_str(&term(value)?);
                    }
                }
                lines.push(line);
            }
            lines.sort();
            let (count, sha) = digest(Some(&header), &lines, false);
            Ok(Answer { kind: "solutions", count, sha256: Some(sha), sha256_by_value: None, by_value_literals: None })
        }
        QueryResults::Graph(triples) => {
            let mut lines = Vec::new();
            for t in triples {
                lines.push(triple_line(&t?)?);
            }
            lines.sort();
            let (count, sha) = digest(None, &lines, true);
            Ok(Answer { kind: "triples", count, sha256: Some(sha), sha256_by_value: None, by_value_literals: None })
        }
        QueryResults::Boolean(_) => Err("a workload query answered a boolean".into()),
    }
}

/// Lines of quads, sorted, as a set (`distinct`) or a multiset.
pub fn of_quad_lines(mut lines: Vec<String>, distinct: bool) -> Answer {
    lines.sort();
    let (count, sha) = digest(None, &lines, distinct);
    Answer { kind: "quads", count, sha256: Some(sha), sha256_by_value: None, by_value_literals: None }
}

pub fn of_document(bytes: &[u8]) -> Answer {
    Answer {
        kind: "document",
        count: bytes.iter().filter(|b| **b == b'\n').count() as u64,
        sha256: Some(hex(&Sha256::digest(bytes))),
        sha256_by_value: None,
        by_value_literals: None,
    }
}
