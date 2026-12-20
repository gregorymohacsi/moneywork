//! Read-only household expense check. The selected plan and projection come
//! directly from Budget. Only completed, evidenced intervals inform suggestions.
use crate::{Result, budget, budget_period, budget_year, date, export_windows, get_i, get_str};
use chrono::Months;
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeMap;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    month: String,
    as_of: String,
    anchor_day: Option<u32>,
    forecast_account_id: i64,
    #[serde(default)]
    plan_id: i64,
    #[serde(default)]
    scenario_id: i64,
}

#[derive(Serialize)]
pub struct Check {
    scope: &'static str,
    currency: &'static str,
    forecast_account_id: i64,
    plan_id: i64,
    scenario_id: i64,
    period: budget_period::Range,
    as_of: String,
    actual_status: String,
    unreviewed: i64,
    unclassified: i64,
    history: Vec<Interval>,
    comparable: usize,
    rows: Vec<Finding>,
}
#[derive(Serialize)]
struct Interval {
    start: String,
    end: String,
    evidence: &'static str,
}
#[derive(Serialize)]
struct Finding {
    category: String,
    state: &'static str,
    target_source: String,
    target: Option<i64>,
    parent_cap: Option<String>,
    actual: Option<i64>,
    projected: Option<i64>,
    suggestion: Option<i64>,
    occurrences: usize,
    history: Vec<Value>,
    postings: Vec<Value>,
}

#[derive(Default)]
struct Prior {
    category: String,
    history: Vec<Value>,
    postings: Vec<Value>,
    total: i128,
}

// A window of reviewed file selections is distinct from reconciliation.
// No extrapolation over unknown dates, partially selected files, late
// account openings or a known unmatched closing for the comparison period.
fn evidence(c: &Connection, range: &budget_period::Range, cut: &str) -> Result<&'static str> {
    evidence_with(c, range, cut, &[])
}

pub(crate) fn evidence_with(
    c: &Connection,
    range: &budget_period::Range,
    cut: &str,
    verified: &[(i64, export_windows::Span)],
) -> Result<&'static str> {
    if range.end.as_str() > cut {
        return Ok("unfinished");
    }
    let state = budget_year::status_for(c, range, cut)?;
    let mut q = c.prepare("SELECT id,opening_date FROM accounts WHERE opening_date<=?1")?;
    let mut active = false;
    let mut exported = true;
    let mut awaiting = false;
    for item in q.query_map([&range.end], |r| {
        Ok((r.get::<_, i64>(0)?, r.get::<_, String>(1)?))
    })? {
        let (id, opening) = item?;
        active = true;
        if opening > range.start {
            return Ok("partial");
        }
        let bank = crate::inbox::bank_through(c, id, &range.end)?;
        if bank["date"]
            .as_str()
            .is_some_and(|d| d >= range.start.as_str())
            && bank["difference_cents"].as_i64().is_some_and(|n| n != 0)
        {
            if !bank["after_export"].is_object() {
                return Ok("mismatch");
            }
            awaiting = true;
        }
        let start = date(&range.start)?;
        let end = date(&range.end)?;
        exported &= if verified.is_empty() {
            export_windows::covers(c, id, start, end)?
        } else {
            export_windows::covers_with(c, id, start, end, verified)?
        };
    }
    Ok(if awaiting {
        "partial"
    } else if state == "covered" {
        "reconciled"
    } else if active && exported {
        "export"
    } else {
        state
    })
}
pub(crate) fn recognised(s: &str) -> bool {
    !s.trim().is_empty()
        && !s.eq_ignore_ascii_case("Uncategorised")
        && !crate::transfer_review::transfer_label(&s)
}
fn parent(work: &Value, key: &str) -> Option<String> {
    work["allocation"]["groups"]
        .as_array()?
        .iter()
        .filter(|g| g["cap"].is_i64())
        .filter_map(|g| g["category"].as_str())
        .filter(|name| {
            key.eq_ignore_ascii_case(name) || key.starts_with(&(name.to_ascii_lowercase() + " / "))
        })
        .max_by_key(|s| s.len())
        .map(str::to_owned)
}
pub fn read(c: &Connection, req: Request) -> Result<Check> {
    let anchor = req.anchor_day.unwrap_or(budget_period::saved(c)?);
    let period = budget_period::bounds(&req.month, anchor)?;
    let workspace = budget::household_plan(
        c,
        anchor,
        req.forecast_account_id,
        &req.month,
        &req.as_of,
        req.scenario_id,
        0,
        req.plan_id,
    )?;
    let status = get_str(&workspace, "actual_status")?;
    let mut comparable = 0;
    let mut history = Vec::new();
    let mut prior: BTreeMap<String, Prior> = BTreeMap::new();
    for offset in (1..=3).rev() {
        let Some(month) = date(&req.month)?.checked_sub_months(Months::new(offset)) else {
            continue;
        };
        let Ok(range) = budget_period::bounds(&month.to_string(), anchor) else {
            continue;
        };
        let proof = evidence(c, &range, &req.as_of)?;
        if matches!(proof, "reconciled" | "export") {
            comparable += 1;
            let lines =
                budget::posted_lines(c, &range.start, &range.end, None, &Default::default())?;
            for ((key, income), line) in lines {
                if income || !recognised(&line.category) || line.actual <= 0 {
                    continue;
                }
                let past = prior.entry(key).or_default();
                past.category = line.category;
                past.total += i128::from(line.actual);
                past.history
                    .push(json!({"start":range.start,"end":range.end,"spent":line.actual}));
                for p in line.postings {
                    past.postings.push(serde_json::to_value(p)?);
                }
            }
        }
        history.push(Interval {
            start: range.start,
            end: range.end,
            evidence: proof,
        });
    }

    let mut current = BTreeMap::new();
    for row in workspace["rows"]
        .as_array()
        .ok_or("Budget rows unavailable")?
    {
        let name = get_str(row, "category")?;
        if row["flow"] == "Expense" && recognised(name) {
            current.insert(name.to_ascii_lowercase(), row);
        }
    }
    // A regular category might not have appeared yet in the selected period.
    for (key, previous) in &prior {
        if previous.history.len() >= 2 {
            current.entry(key.clone()).or_insert(&Value::Null);
        }
    }
    let mut rows = Vec::new();
    for (key, row) in current {
        let mut past = prior.remove(&key).unwrap_or_default();
        let category = row["category"]
            .as_str()
            .unwrap_or(&past.category)
            .to_owned();
        let source = row["target_source"].as_str().unwrap_or("unset");
        let target = if source == "unset" {
            None
        } else {
            Some(get_i(row, "planned")?)
        };
        let cap = parent(&workspace, &key);
        let occurrences = past.history.len();
        let actual_value = row["actual"].as_i64().unwrap_or(0);
        let projected_value = row["projected"].as_i64().unwrap_or(0);
        // No line for a missing month is not a posted zero. A nonzero
        // schedule can still be shown independently of missing actuals.
        let known = matches!(status, "to_date" | "covered");
        let actual = (known || actual_value > 0).then_some(actual_value);
        let projected =
            (known || actual.is_some() || projected_value != 0).then_some(projected_value);
        let state = match target {
            Some(0) => "explicit_zero",
            Some(t) if actual.is_some_and(|n| n > t) => "over_target",
            Some(t) if projected.is_some_and(|n| n > t) => "over_forecast",
            Some(_) => "planned",
            None if cap.is_some() => "group_cap",
            None if occurrences >= 2 => "recurring_gap",
            None => "no_target",
        };
        let suggestion = if state == "recurring_gap" {
            let n = comparable as i128;
            Some(i64::try_from((past.total + n / 2) / n)?)
        } else {
            None
        };
        let mut postings = row["postings"].as_array().cloned().unwrap_or_default();
        postings.append(&mut past.postings);
        rows.push(Finding {
            category,
            state,
            target_source: source.into(),
            target,
            parent_cap: cap,
            actual,
            projected,
            suggestion,
            occurrences,
            history: past.history,
            postings,
        });
    }
    rows.sort_by_key(|r| match r.state {
        "recurring_gap" => 0,
        "over_target" | "over_forecast" => 1,
        "explicit_zero" => 2,
        "no_target" => 3,
        _ => 4,
    });
    Ok(Check {
        scope: "household",
        currency: crate::currency::code(c)?,
        forecast_account_id: req.forecast_account_id,
        plan_id: req.plan_id,
        scenario_id: req.scenario_id,
        period,
        as_of: get_str(&workspace, "as_of")?.into(),
        actual_status: status.into(),
        unreviewed: get_i(&workspace, "unreviewed")?,
        unclassified: get_i(&workspace, "unclassified")?,
        history,
        comparable,
        rows,
    })
}
