//! A household-only read over an ordered set of saved calendar budgets.
//! Comparison is about targets. No opening balance, postings or forecasts.
use crate::{
    Result,
    budget::plus,
    budget_period, budget_plan,
    budget_targets::{self, AllocationLine, Settings},
    year_plans,
};
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    year: Option<i32>,
    anchor_day: Option<u32>,
    #[serde(default)]
    plans: Vec<i64>,
}
#[derive(Serialize)]
pub struct Report {
    scope: &'static str,
    currency: &'static str,
    metric: &'static str,
    anchor_day: u32,
    year: Option<i32>,
    years: Vec<i32>,
    periods: Vec<budget_period::Range>,
    available: Vec<Choice>,
    reference: Option<i64>,
    series: Vec<Series>,
}
#[derive(Serialize)]
struct Choice {
    id: i64,
    name: String,
    archived: bool,
}
#[derive(Serialize)]
struct Series {
    id: i64,
    name: String,
    archived: bool,
    excluded_notes: usize,
    points: Vec<Point>,
}
#[derive(Serialize)]
struct Point {
    month_id: i64,
    revision: i64,
    income: Option<i64>,
    expenses: Option<i64>,
    net: Option<i64>,
    cumulative: Option<i64>,
    net_change: Option<i64>,
    status: &'static str,
    lines: Vec<Line>,
}
#[derive(Serialize)]
struct Line {
    category: String,
    flow: &'static str,
    reference: Option<i64>,
    amount: Option<i64>,
    impact: Option<i64>,
}
// Category identity includes direction. An expense cap contributes only the
// amount left after the children already counted in the category lines.
type Items = BTreeMap<(&'static str, String), (String, i64)>;
fn point(
    c: &Connection,
    month: &str,
    plan: i64,
    revision: i64,
    cumulative: &mut Option<i64>,
) -> Result<(Point, Items)> {
    let targets = budget_plan::targets(c, month, plan)?;
    let settings = Settings::read(c, month, plan, &targets)?;
    let mut income = None;
    let mut costs = vec![];
    let mut items = Items::new();
    for ((key, is_income), (label, layer)) in &settings.categories {
        let Some(amount) = layer.effective() else {
            continue;
        };
        let flow = if *is_income {
            plus(income.get_or_insert(0), amount)?;
            "Income"
        } else {
            costs.push(AllocationLine {
                category: label,
                planned: Some(amount),
                actual: 0,
                postings: &[],
            });
            "Expense"
        };
        items.insert((flow, key.clone()), (label.clone(), amount));
    }
    let allocation = budget_targets::allocation(&settings, &costs)?;
    let expenses =
        (!costs.is_empty() || !settings.caps.is_empty()).then_some(allocation.expense_plan);
    for group in allocation.groups {
        if let Some(cap) = group.cap {
            let spare = cap.checked_sub(group.allocated).ok_or("Cap overflow")?;
            items.insert(
                ("Cap remainder", group.category.to_ascii_lowercase()),
                (group.category, spare),
            );
        }
    }
    let status = match (income, expenses) {
        (None, None) => "no_targets",
        (None, _) => "missing_income",
        (_, None) => "missing_expenses",
        _ => "planned",
    };
    let net = match (income, expenses) {
        (Some(i), Some(e)) => Some(i.checked_sub(e).ok_or("Budget overflow")?),
        _ => None,
    };
    if let (Some(total), Some(n)) = (cumulative.as_mut(), net) {
        plus(total, n)?;
    } else {
        *cumulative = None;
    }
    Ok((
        Point {
            month_id: plan,
            revision,
            income,
            expenses,
            net,
            cumulative: *cumulative,
            status,
            net_change: None,
            lines: vec![],
        },
        items,
    ))
}

fn compare(reference: &Items, other: &Items, comparable: bool) -> Result<Vec<Line>> {
    let mut lines = vec![];
    for key in reference
        .keys()
        .chain(other.keys())
        .collect::<BTreeSet<_>>()
    {
        let a = reference.get(key);
        let b = other.get(key);
        let category = b.or(a).ok_or("Missing comparison row")?.0.clone();
        let (reference, amount) = (a.map(|x| x.1), b.map(|x| x.1));
        let impact = if comparable {
            let (x, y) = (reference.unwrap_or(0), amount.unwrap_or(0));
            Some(
                (if key.0 == "Income" {
                    y.checked_sub(x)
                } else {
                    x.checked_sub(y)
                })
                .ok_or("Difference overflow")?,
            )
        } else {
            None
        };
        lines.push(Line {
            category,
            flow: key.0,
            reference,
            amount,
            impact,
        });
    }
    lines.sort_by_key(|r| std::cmp::Reverse(r.impact.unwrap_or(0).unsigned_abs()));
    Ok(lines)
}

pub fn read(c: &Connection, req: Request) -> Result<Report> {
    if req.anchor_day.unwrap_or(1) != 1 || req.year.is_some_and(|y| !(1900..=9998).contains(&y)) {
        return Err("Compare saved calendar budgets for one year. Pay cycles cannot be aligned to these targets.".into());
    }
    let mut years = vec![];
    let mut default_year = None;
    if c.table_exists(None, "year_plans")? {
        let mut stmt =
            c.prepare("SELECT year,COUNT(*) FROM year_plans GROUP BY year ORDER BY year DESC")?;
        let mut cursor = stmt.query([])?;
        while let Some(row) = cursor.next()? {
            let y: i32 = row.get(0)?;
            years.push(y);
            if default_year.is_none() && row.get::<_, i64>(1)? >= 2 {
                default_year = Some(y);
            }
        }
    }
    let year = req.year.or(default_year).or_else(|| years.first().copied());
    let mut report = Report {
        scope: "household",
        currency: crate::currency::code(c)?,
        metric: "cumulative_planned_surplus",
        anchor_day: 1,
        year,
        years,
        periods: vec![],
        available: vec![],
        reference: None,
        series: vec![],
    };
    let Some(y) = year else {
        if !req.plans.is_empty() {
            return Err("No matching saved years.".into());
        }
        return Ok(report);
    };
    let saved = year_plans::list(c, y)?;
    report.available = saved
        .iter()
        .map(|p| Choice {
            id: p.id,
            name: p.name.clone(),
            archived: p.archived,
        })
        .collect();
    let ids: Vec<_> = if req.plans.is_empty() {
        saved.iter().take(2).map(|s| s.id).collect()
    } else {
        req.plans
    };
    if ids.len() > 8 || ids.iter().collect::<BTreeSet<_>>().len() != ids.len() {
        return Err("Choose up to eight distinct saved plans.".into());
    }
    report.reference = ids.first().copied();
    for i in 1..=12 {
        report
            .periods
            .push(budget_period::bounds(&format!("{y}-{i:02}-01"), 1)?);
    }
    let mut base = vec![];
    for id in ids {
        let plan = saved
            .iter()
            .find(|s| s.id == id)
            .ok_or("Select budgets with the same calendar year.")?;
        let mut series = Series {
            id,
            name: plan.name.clone(),
            archived: plan.archived,
            excluded_notes: plan.notes.len(),
            points: vec![],
        };
        let mut running = Some(0);
        for (i, range) in report.periods.iter().enumerate() {
            let (mut p, items) = point(
                c,
                &range.start,
                plan.ids[i],
                plan.revisions[i],
                &mut running,
            )?;
            if report.series.is_empty() {
                p.lines = compare(&items, &items, p.net.is_some())?;
                base.push(items);
            } else {
                p.lines = compare(
                    &base[i],
                    &items,
                    p.net.is_some() && report.series[0].points[i].net.is_some(),
                )?;
            }
            let reference_net = report
                .series
                .first()
                .map(|s| s.points[i].net)
                .unwrap_or(p.net);
            if let (Some(net), Some(prior)) = (p.net, reference_net) {
                p.net_change = Some(net.checked_sub(prior).ok_or("Difference overflow")?);
            }
            series.points.push(p);
        }
        report.series.push(series);
    }
    Ok(report)
}
