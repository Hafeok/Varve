// This Source Code Form is subject to the terms of the Mozilla Public
// License, v. 2.0. If a copy of the MPL was not distributed with this
// file, You can obtain one at https://mozilla.org/MPL/2.0/.

//! Timed runs and what the README's tables quote: the median, with the
//! spread beside it (min, quartiles, max) and how many runs it is of.

use std::time::Duration;

pub struct Stats {
    pub warm: usize,
    pub runs: Vec<Duration>,
}

/// Runs `run` `warm` times untimed and `timed` times timed. Each call returns
/// the time it measured itself, so that a run's set-up and check stay outside
/// it.
pub fn repeat(warm: usize, timed: usize, mut run: impl FnMut(usize) -> Duration) -> Stats {
    for index in 0..warm {
        run(index);
    }
    let runs = (0..timed).map(|index| run(warm + index)).collect();
    Stats { warm, runs }
}

impl Stats {
    fn sorted(&self) -> Vec<Duration> {
        let mut sorted = self.runs.clone();
        sorted.sort();
        sorted
    }

    /// The value at quantile `q` by linear interpolation between ranks.
    fn quantile(sorted: &[Duration], q: f64) -> Duration {
        let position = q * (sorted.len() - 1) as f64;
        let low = position.floor() as usize;
        let high = position.ceil() as usize;
        let fraction = position - low as f64;
        sorted[low].mul_f64(1.0 - fraction) + sorted[high].mul_f64(fraction)
    }

    /// One line in the README's form, in the unit that suits the median.
    pub fn line(&self) -> String {
        let sorted = self.sorted();
        let median = Self::quantile(&sorted, 0.5);
        let (scale, unit) = unit(median);
        let show = |d: Duration| format_value(d.as_secs_f64() * scale);
        format!(
            "median {} {unit} (min {}, IQR {}–{}, max {}; n = {} after {} warm-up)",
            show(median),
            show(sorted[0]),
            show(Self::quantile(&sorted, 0.25)),
            show(Self::quantile(&sorted, 0.75)),
            show(sorted[sorted.len() - 1]),
            sorted.len(),
            self.warm
        )
    }
}

fn unit(d: Duration) -> (f64, &'static str) {
    let seconds = d.as_secs_f64();
    if seconds >= 10.0 {
        (1.0, "s")
    } else if seconds >= 1e-3 {
        (1e3, "ms")
    } else {
        (1e6, "µs")
    }
}

fn format_value(value: f64) -> String {
    if value >= 100.0 {
        format!("{value:.0}")
    } else if value >= 10.0 {
        format!("{value:.1}")
    } else {
        format!("{value:.2}")
    }
}

/// The median and spread of plain numbers, such as commits a second.
pub fn rate_line(values: &[f64], unit: &str) -> String {
    let mut sorted = values.to_vec();
    sorted.sort_by(f64::total_cmp);
    let n = sorted.len();
    let median = if n % 2 == 1 { sorted[n / 2] } else { (sorted[n / 2 - 1] + sorted[n / 2]) / 2.0 };
    format!(
        "median {:.0} {unit} (min {:.0}, max {:.0}; n = {n})",
        median,
        sorted[0],
        sorted[n - 1]
    )
}
