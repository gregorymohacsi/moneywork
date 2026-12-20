//! The twelve dated overrides of one category. Read and save share precisely
//! the same bounds, effective layers, plan membership and history checks.
use super::{Change, Kind, Period, Result, cents, record, revision, settings};
use crate::{budget_period, budget_targets::category_key, year_plans};
use chrono::Datelike;
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Clone, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Scope {
    month: String,
    anchor_day: u32,
    plan_id: i64,
    category: String,
    flow: String,
}

#[derive(PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Review {
    scope: Scope,
    plan: String,
    revision: i64,
    periods: Vec<Cell>,
}

#[derive(PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Cell {
    start: String,
    end: String,
    id: i64,
    version: i64,
    target: Option<i64>,
    inherited: Option<i64>,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Update {
    start: String,
    // A missing key is not consent to reset a period.
    #[serde(deserialize_with = "Option::<String>::deserialize")]
    amount: Option<String>,
}

pub fn read(c: &Connection, mut scope: Scope) -> Result<Review> {
    scope.category = category_key(&scope.category)?.to_owned();
    if !matches!(scope.flow.as_str(), "Income" | "Expense") {
        return Err("Choose Income or Expense.".into());
    }
    let date = crate::date(&scope.month)?;
    let year = date.year();
    budget_period::bounds(&scope.month, scope.anchor_day)?;
    let mut ids = vec![0; 12];
    let mut versions = vec![0; 12];
    let mut plan = "Baseline".to_owned();
    if scope.plan_id == 0 {
        if scope.anchor_day != budget_period::saved(c)? {
            return Err("Reopen the budget on its current period basis.".into());
        }
    } else {
        let saved = year_plans::list(c, year)?
            .into_iter()
            .find(|p| p.ids[date.month0() as usize] == scope.plan_id)
            .ok_or("This scenario covers one month. Edit that month or choose a saved year.")?;
        if saved.archived || scope.anchor_day != 1 {
            return Err("Choose an editable calendar year.".into());
        }
        if scope.flow == "Income"
            && saved
                .salary
                .is_some_and(|s| s.category.eq_ignore_ascii_case(&scope.category))
        {
            return Err("Use Year review > Pay assumptions for this salary.".into());
        }
        ids = saved.ids;
        versions = saved.revisions;
        plan = saved.name;
    }
    let mut periods = Vec::with_capacity(12);
    for i in 0..12 {
        let key = format!("{year:04}-{:02}-01", i + 1);
        let range = budget_period::bounds(&key, scope.anchor_day)?;
        let layers =
            settings(c, &range.start, ids[i])?.lookup(Kind::Category, &scope.category, &scope.flow);
        periods.push(Cell {
            start: range.start,
            end: range.end,
            id: ids[i],
            version: versions[i],
            target: if ids[i] == 0 {
                layers.this_month
            } else {
                layers.scenario
            },
            inherited: layers.inherited(),
        });
    }
    Ok(Review {
        scope,
        plan,
        revision: revision(c)?,
        periods,
    })
}

pub fn save(c: &Connection, review: Review, edits: Vec<Update>, approve: bool) -> Result<Value> {
    if !approve || c.is_autocommit() || !(1..=12).contains(&edits.len()) {
        return Err("Review and approve changes to 1–12 periods.".into());
    }
    let current = read(c, review.scope.clone())?;
    if review != current {
        return Err("The budget changed. Open the category again.".into());
    }
    let mut changes = vec![];
    let mut seen = std::collections::BTreeSet::new();
    let mut total = 0i64;
    for cell in &current.periods {
        let mut value = cell.target;
        if let Some(edit) = edits.iter().find(|e| e.start == cell.start) {
            seen.insert(&cell.start);
            value = edit.amount.as_deref().map(cents).transpose()?;
            if value.is_some_and(|n| n < 0) {
                return Err("Enter a nonnegative target.".into());
            }
            if value != cell.target {
                changes.push(Change {
                    month: cell.start.clone(),
                    plan_id: cell.id,
                    category: current.scope.category.clone(),
                    flow: current.scope.flow.clone(),
                    kind: Kind::Category,
                    period: Period::ThisMonth,
                    before: cell.target,
                    after: value,
                    inherited: cell.inherited,
                });
            }
        }
        if let Some(n) = value.or(cell.inherited) {
            total = total.checked_add(n).ok_or("Annual total is too large.")?;
        }
    }
    if seen.len() != edits.len() || changes.is_empty() {
        return Err("Select distinct periods in this year and change at least one amount.".into());
    }
    for change in &changes {
        change.apply(c)?;
    }
    let id = record(c, "category year", &changes, None)?;
    Ok(json!({"history_revision":id,"changed":changes.len(),"planned_cents":total}))
}
