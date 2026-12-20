//! A pasted plan stays in memory until explicit approval. Only the selected
//! missing targets enter the normal dated baseline and its existing undo log.
use super::{Change, Kind, Period, record, revision, settings};
use crate::{Result, budget_period, budget_targets, cents};
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeSet;

#[derive(Serialize, Deserialize, PartialEq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Input {
    pub(super) month: String,
    pub(super) anchor_day: u32,
    pub(super) text: String,
}
#[derive(Serialize, Deserialize, PartialEq, Debug)]
#[serde(deny_unknown_fields)]
pub(crate) struct Target {
    pub(crate) category: String,
    pub(crate) flow: String,
    pub(crate) proposed: i64,
    current: Option<i64>,
}
#[derive(Serialize, Deserialize, PartialEq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Review {
    input: Input,
    saved_day: u32,
    revision: i64,
    start: String,
    end: String,
    pub(crate) targets: Vec<Target>,
}

fn amount(unit: &str, raw: &str) -> Result<i64> {
    let raw = raw.trim();
    let raw = if unit == "NZD" { raw.strip_prefix("NZ$").unwrap_or(raw).trim() } else { raw };
    let symbol = match unit { "EUR" => '€', "GBP" => '£', _ => '$' };
    let raw = raw.strip_prefix(symbol).unwrap_or(raw).trim();
    let whole = raw.split('.').next().unwrap_or("");
    if whole.contains(',') {
        for (i, p) in whole.split(',').enumerate() {
            if !p.bytes().all(|c| c.is_ascii_digit())
                || (i == 0 && !(1..=3).contains(&p.len()))
                || (i > 0 && p.len() != 3)
            {
                return Err("Check the thousands separators.".into());
            }
        }
    }
    if raw
        .split_once('.')
        .is_some_and(|(_, fraction)| fraction.contains(','))
    {
        return Err("Use a decimal point for cents.".into());
    }
    let n = cents(&raw.replace(',', ""))?;
    if n < 0 {
        return Err("Use a positive target or explicit zero.".into());
    }
    Ok(n)
}

pub fn preview(c: &Connection, input: &Input) -> Result<Review> {
    let range = budget_period::bounds(&input.month, input.anchor_day)?;
    if input.text.len() > 16384 {
        return Err("Paste up to 100 budget lines.".into());
    }
    let layers = settings(c, &range.start, 0)?;
    let mut names = BTreeSet::new();
    let mut targets = Vec::new();
    let mut totals = [0_i64; 2];
    for (i, line) in input.text.lines().enumerate() {
        if line.trim().is_empty() {
            continue;
        }
        if targets.len() >= 100 {
            return Err("Paste up to 100 budget lines.".into());
        }
        let columns: Vec<_> = if line.contains('\t') {
            line.split('\t').map(str::trim).collect()
        } else {
            line.split('=').map(str::trim).collect()
        };
        let (flow, category, raw) = match columns.as_slice() {
            [cat, n] => (
                if cat.to_ascii_lowercase().starts_with("income / ") {
                    "Income"
                } else {
                    "Expense"
                },
                *cat,
                *n,
            ),
            [f, cat, n] if matches!(*f, "Income" | "Expense") => (*f, *cat, *n),
            _ => {
                return Err(format!(
                    "Line {} needs a category and amount. Use a tab or =.",
                    i + 1
                )
                .into());
            }
        };
        let category = budget_targets::category_key(category)?;
        let key = category.to_ascii_lowercase();
        if category.len() > 160
            || category.starts_with(['=', '+', '-', '@', '['])
            || category.chars().any(char::is_control)
            || matches!(
                key.split(" / ").next().unwrap_or(""),
                "uncategorised"
                    | "transfer"
                    | "transfers"
                    | "savings"
                    | "reserve"
                    | "reserves"
                    | "total"
                    | "subtotal"
            )
            || (key.starts_with("income / ") && flow != "Income")
        {
            return Err(format!(
                "Line {} needs an income or expense category. Omit totals, savings and transfers.",
                i + 1
            )
            .into());
        }
        if !names.insert(key) {
            return Err(format!("Combine the repeated category on line {}.", i + 1).into());
        }
        let proposed = amount(crate::currency::code(c)?, raw).map_err(|_| {
            format!(
                "Check the amount on line {}. Use at most two decimal places.",
                i + 1
            )
        })?;
        let sum = &mut totals[usize::from(flow == "Income")];
        *sum = sum.checked_add(proposed).ok_or("Budget total too large.")?;
        let current = layers.lookup(Kind::Category, category, flow).effective();
        targets.push(Target {
            category: category.to_string(),
            flow: flow.to_string(),
            current,
            proposed,
        });
    }
    if targets.is_empty() {
        return Err("Paste or type one or more targets.".into());
    }
    Ok(Review {
        input: Input {
            month: input.month.clone(),
            anchor_day: input.anchor_day,
            text: input.text.clone(),
        },
        saved_day: budget_period::saved(c)?,
        revision: revision(c)?,
        start: range.start,
        end: range.end,
        targets,
    })
}

pub fn save(c: &Connection, reviewed: Review, rows: Vec<usize>, approve: bool) -> Result<Value> {
    if !approve || rows.is_empty() || c.is_autocommit() {
        return Err("Review and approve at least one target.".into());
    }
    if preview(c, &reviewed.input)? != reviewed {
        return Err("The budget changed. Review again.".into());
    }
    let mut unique = BTreeSet::new();
    let mut changes = Vec::new();
    for i in rows {
        let r = reviewed.targets.get(i).ok_or("Unknown target.")?;
        if !unique.insert(i) || r.current.is_some() {
            return Err("Add only missing targets once.".into());
        }
        changes.push(Change {
            month: reviewed.start.clone(),
            plan_id: 0,
            category: r.category.clone(),
            flow: r.flow.clone(),
            kind: Kind::Category,
            period: Period::ThisMonth,
            before: None,
            after: Some(r.proposed),
            inherited: None,
        });
    }
    budget_period::save(c, reviewed.input.anchor_day, reviewed.saved_day, true)?;
    for change in &changes {
        change.apply(c)?;
    }
    let revision = record(c, "setup", &changes, None)?;
    Ok(
        json!({"history_revision":revision,"added":changes.len(),"start":reviewed.start,"end":reviewed.end}),
    )
}