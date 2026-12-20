//! The month is a stable navigation key (the month the period starts).
//! Only the budget maps it to a different inclusive interval. No payday rules.
use crate::{Result, budget_history, budget_plan::Edit, budget_targets::Period, date};
use chrono::{Datelike, Months, NaiveDate};
use rusqlite::Connection;
use serde::Serialize;

#[derive(Serialize)]
pub struct Range {
    pub anchor_day: u32,
    pub start: String,
    pub end: String,
}

pub fn bounds(month: &str, anchor_day: u32) -> Result<Range> {
    let month = date(month)?;
    if month.day() != 1 || !(1..=28).contains(&anchor_day) {
        return Err("Use a month key ending in 01 and a start day from 1 to 28.".into());
    }
    let start = month.with_day(anchor_day).ok_or("Invalid budget start")?;
    let end = start
        .checked_add_months(Months::new(1))
        .and_then(|d| d.pred_opt())
        .ok_or("Invalid period end")?;
    if start.year() < 1 || end.year() > 9999 {
        return Err("Choose a period within years 1 to 9999.".into());
    }
    Ok(Range {
        anchor_day,
        start: start.to_string(),
        end: end.to_string(),
    })
}

// Optional v4 extension. Opening an older ledger never installs a table.
pub fn saved(c: &Connection) -> Result<u32> {
    if !c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type='table' AND name='budget_basis')",
        [],
        |r| r.get::<_, bool>(0),
    )? {
        return Ok(1);
    }
    Ok(c.query_row(
        "SELECT anchor_day FROM budget_basis WHERE singleton=1",
        [],
        |r| r.get(0),
    )?)
}

#[derive(Serialize)]
pub struct Basis {
    pub saved_day: u32,
    pub month: String,
    #[serde(flatten)]
    pub range: Range,
}

pub fn inspect(c: &Connection, day: &str, proposed: Option<u32>) -> Result<Basis> {
    let saved_day = saved(c)?;
    let anchor = proposed.unwrap_or(saved_day);
    let on = date(day)?;
    let first = NaiveDate::from_ymd_opt(on.year(), on.month(), 1).ok_or("Invalid month")?;
    let month = if on.day() < anchor {
        first
            .checked_sub_months(Months::new(1))
            .ok_or("Invalid start")?
    } else {
        first
    }
    .to_string();
    Ok(Basis {
        saved_day,
        range: bounds(&month, anchor)?,
        month,
    })
}

pub fn save(c: &Connection, anchor: u32, expected: u32, approve: bool) -> Result<u32> {
    if !approve || !(1..=28).contains(&anchor) || c.is_autocommit() {
        return Err("Approve a household budget start day from 1 to 28.".into());
    }
    if saved(c)? != expected {
        return Err("Budget basis changed. Review it again.".into());
    }
    if expected != anchor {
        c.execute_batch("CREATE TABLE IF NOT EXISTS budget_basis(singleton INTEGER PRIMARY KEY CHECK(singleton=1),anchor_day INTEGER NOT NULL CHECK(anchor_day BETWEEN 1 AND 28))")?;
        c.execute("INSERT INTO budget_basis(singleton,anchor_day) VALUES(1,?) ON CONFLICT(singleton) DO UPDATE SET anchor_day=excluded.anchor_day",[anchor])?;
    }
    Ok(anchor)
}

// Always preserve partial sums. A wholly unobserved period has no posted result.
pub fn mark_unobserved(w: &mut serde_json::Value) {
    use serde_json::Value::Null;
    if w["period"]["anchor_day"] == 1
        || !matches!(w["actual_status"].as_str(), Some("missing" | "future"))
    {
        return;
    }
    for row in w["rows"].as_array_mut().unwrap() {
        for key in ["actual", "remaining", "change"] {
            row[key] = Null;
        }
    }
    if w["detail"].is_object() {
        w["detail"]["actual"] = Null;
    }
    w["allocation"]["expense_actual"] = Null;
    for g in w["allocation"]["groups"].as_array_mut().unwrap() {
        g["actual"] = Null;
    }
}

pub fn edit(
    c: &Connection,
    month: &str,
    anchor: Option<u32>,
    change: Edit,
    approve: bool,
    revision: Option<i64>,
) -> Result<serde_json::Value> {
    // Undo addresses the exact original key in the journal, even after switching views.
    if matches!(change, Edit::Undo { .. }) {
        return budget_history::edit(c, month, change, approve, revision);
    }
    let anchor = anchor.unwrap_or(1);
    // An explicitly addressed annual scenario never edits the live fixed basis.
    if let Edit::Target {
        id, category, flow, ..
    } = &change
    {
        if flow == "Income" && crate::year_plans::member(c, *id)? {
            let owner = c.query_row("SELECT owner FROM year_members WHERE plan=?1", [id], |r| {
                r.get(0)
            })?;
            if crate::year_pay::find(c, owner)?
                .is_some_and(|m| m.category.eq_ignore_ascii_case(category.trim()))
            {
                return Err(
                    "Use Year review > Pay assumptions to change this linked salary.".into(),
                );
            }
        }
        if anchor == 1 && revision.is_some() && crate::year_plans::member(c, *id)? {
            crate::budget_plan::month_ok(month)?;
            return budget_history::edit(c, month, change, approve, revision);
        }
    }
    if anchor != saved(c)? {
        return Err("Check the saved budget basis before editing this period.".into());
    }
    let range = bounds(month, anchor)?;
    if anchor != 1
        && (revision.is_none()
            || !matches!(
                change,
                Edit::Baseline {
                    period: Period::ThisMonth | Period::MonthlyDefault,
                    ..
                }
            ))
    {
        return Err(
            "Review a fixed-period override or shared default with the current history revision."
                .into(),
        );
    }
    budget_history::edit(c, &range.start, change, approve, revision)
}
