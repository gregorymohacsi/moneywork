//! A single read transaction over the twelve monthly household budgets.
//! Only targets are forward-looking. Never treat a planned payment as posted.
use crate::{
    Result,
    budget::{self, plus},
    budget_history, budget_plan,
    budget_targets::{Layers, Settings},
    date,
};
use chrono::{Datelike, NaiveDate};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    year: i32,
    as_of: String,
    anchor_day: Option<u32>,
    #[serde(default)]
    plans: Vec<Selection>,
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Selection {
    month: String,
    plan_id: i64,
}

fn prediction(observed: bool, actual: i64, scheduled: i64) -> Result<Option<i64>> {
    if !observed && scheduled == 0 {
        return Ok(None);
    }
    Ok(Some(
        actual
            .checked_add(scheduled)
            .ok_or("Budget projection overflow")?,
    ))
}

#[derive(Clone, Serialize, Default)]
pub struct Figures {
    planned: Option<i64>,
    actual: Option<i64>,
    forecast: Option<i64>,
    difference: Option<i64>,
}
impl Figures {
    fn add(&mut self, other: &Self) -> Result<()> {
        if let Some(p) = other.planned {
            plus(self.planned.get_or_insert(0), p)?;
        }
        if let Some(a) = other.actual {
            plus(self.actual.get_or_insert(0), a)?;
        }
        for (target, value) in [
            (&mut self.forecast, other.forecast),
            (&mut self.difference, other.difference),
        ] {
            if let Some(n) = value {
                plus(target.get_or_insert(0), n)?;
            }
        }
        Ok(())
    }
    // Variance compares only periods with both a plan and posting evidence.
    fn values(planned: Option<i64>, actual: Option<i64>, forecast: Option<i64>) -> Result<Self> {
        let difference = match (planned, actual) {
            (Some(p), Some(a)) => Some(a.checked_sub(p).ok_or("Budget difference overflow")?),
            _ => None,
        };
        Ok(Self {
            planned,
            actual,
            forecast,
            difference,
        })
    }
    fn new(planned: i64, actual: i64, observed: bool) -> Self {
        Self {
            planned: Some(planned),
            actual: observed.then_some(actual),
            forecast: None,
            difference: observed.then_some(actual - planned),
        }
    }
}
#[derive(Serialize, Default)]
pub struct Totals {
    income: Figures,
    expenses: Figures,
    surplus: Figures,
    unallocated: i64,
}
impl Totals {
    pub(crate) fn for_period(
        lines: &BTreeMap<(String, bool), budget::Line>,
        limits: &crate::budget_targets::Allocation,
        settings: &Settings,
        observed: bool,
    ) -> Result<Self> {
        let (mut income, mut earned) = (0, 0);
        for line in lines.values().filter(|line| line.flow == "Income") {
            plus(&mut income, line.planned)?;
            plus(&mut earned, line.actual)?;
        }
        let mut totals = Self {
            income: Figures::new(income, earned, observed),
            expenses: Figures::new(limits.expense_plan, limits.expense_actual, observed),
            surplus: Figures::new(
                income - limits.expense_plan,
                earned - limits.expense_actual,
                observed,
            ),
            unallocated: limits.unallocated,
        };
        // Both the monthly workspace and the year sheet use dated household
        // activity. Targets and scenario adjustments are separate from this baseline.
        let (mut inflow, mut outflow) = (0, 0);
        for line in lines.values() {
            plus(
                if line.flow == "Income" {
                    &mut inflow
                } else {
                    &mut outflow
                },
                line.scheduled,
            )?;
        }
        totals.income.forecast = prediction(observed, totals.income.actual.unwrap_or(0), inflow)?;
        totals.expenses.forecast =
            prediction(observed, totals.expenses.actual.unwrap_or(0), outflow)?;
        if totals.income.forecast.is_some() || totals.expenses.forecast.is_some() {
            totals.surplus.forecast = Some(
                totals
                    .income
                    .forecast
                    .unwrap_or(0)
                    .checked_sub(totals.expenses.forecast.unwrap_or(0))
                    .ok_or("Budget projection overflow")?,
            );
        }
        // No targets is a different plan state from an explicit zero budget.
        // Keep spending caps and category targets on the same monthly allocation path.
        let planned_flow = |flow: &str| {
            lines
                .values()
                .any(|line| line.flow == flow && line.layers.effective().is_some())
        };
        let planned_income = planned_flow("Income");
        let planned_expense = planned_flow("Expense")
            || settings
                .caps
                .values()
                .any(|(_, layers)| layers.effective().is_some());
        for (figures, set) in [
            (&mut totals.income, planned_income),
            (&mut totals.expenses, planned_expense),
            (&mut totals.surplus, planned_income || planned_expense),
        ] {
            if !set {
                figures.planned = None;
                figures.difference = None;
            }
        }
        Ok(totals)
    }
    fn add(&mut self, other: &Self) -> Result<()> {
        self.income.add(&other.income)?;
        self.expenses.add(&other.expenses)?;
        self.surplus.add(&other.surplus)?;
        plus(&mut self.unallocated, other.unallocated)
    }
}
#[derive(Serialize)]
pub struct Month {
    month: String,
    #[serde(flatten)]
    range: crate::budget_period::Range,
    through: Option<String>,
    actual_status: &'static str,
    plan_id: i64,
    plan_name: String,
    plan_revision: i64,
    totals: Totals,
}
#[derive(Serialize, Default)]
struct Cell {
    #[serde(flatten)]
    amounts: Figures,
    target_layers: Layers,
    target_source: &'static str,
    posting_ids: BTreeSet<i64>,
}
#[derive(Serialize)]
struct Row {
    category: String,
    flow: String,
    kind: &'static str,
    cells: Vec<Cell>,
    totals: Figures,
}
#[derive(Serialize)]
pub struct Sheet {
    scope: &'static str,
    period: &'static str,
    anchor_day: u32,
    currency: &'static str,
    year: i32,
    as_of: String,
    history_revision: i64,
    months: Vec<Month>,
    rows: Vec<Row>,
    groups: Vec<Row>,
    totals: Totals,
}

// A posting proves activity, not a complete statement. Only consecutive
// reconciliations across all open accounts can prove a fully covered quiet month.
pub fn status_for(
    c: &Connection,
    range: &crate::budget_period::Range,
    as_of: &str,
) -> Result<&'static str> {
    let month = &range.start;
    let start = date(month)?;
    let last = date(&range.end)?;
    let through = date(as_of)?.min(last);
    if through < start {
        return Ok("future");
    }
    let state = period_status(c, month, &through.to_string(), as_of, None)?;
    Ok(if state == "covered" && through < last {
        "to_date"
    } else {
        state
    })
}

// Use the same interval proof for a widget, including a single account.
// Callers bound the window to at most a year. A later statement alone
// cannot prove there was no gap before it.
pub(crate) fn period_status(
    c: &Connection,
    from: &str,
    through: &str,
    as_of: &str,
    account: Option<i64>,
) -> Result<&'static str> {
    let (accounts, covered, observed): (bool, bool, bool) = c.query_row(
        "WITH RECURSIVE days(day) AS (
            VALUES(?1) UNION ALL SELECT date(day,'+1 day') FROM days WHERE day<?2
         ), active AS (
            SELECT id,opening_date FROM accounts WHERE opening_date<=?2 AND (?4 IS NULL OR id=?4)
         ), periods AS (
            SELECT account_id,start,end FROM statements WHERE start<=?2 AND end>=?1 AND end<=?3 AND (?4 IS NULL OR account_id=?4)
         )
         SELECT EXISTS(SELECT 1 FROM active),
            NOT EXISTS(SELECT 1 FROM active a CROSS JOIN days d WHERE d.day<a.opening_date
              OR NOT EXISTS(SELECT 1 FROM periods p WHERE p.account_id=a.id AND d.day BETWEEN p.start AND p.end)),
            EXISTS(SELECT 1 FROM entries WHERE date BETWEEN ?1 AND ?2 AND (?4 IS NULL OR account_id=?4))
            OR EXISTS(SELECT 1 FROM periods)",
        params![from, through, as_of, account],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )?;
    Ok(if accounts && covered {
        "covered"
    } else if observed {
        "partial"
    } else {
        "missing"
    })
}

pub fn read(c: &Connection, req: Request) -> Result<Sheet> {
    let cut = date(&req.as_of)?;
    if !(1..=9998).contains(&req.year) {
        return Err("Choose a calendar year from 1 to 9998.".into());
    }
    let anchor_day = req.anchor_day.unwrap_or(crate::budget_period::saved(c)?);
    if anchor_day != 1 && !req.plans.is_empty() {
        return Err("Named plans belong to calendar months.".into());
    }
    let mut plans = BTreeMap::new();
    for p in req.plans {
        let first = date(&p.month)?;
        if first.day() != 1
            || first.year() != req.year
            || p.plan_id <= 0
            || plans.insert(p.month, p.plan_id).is_some()
        {
            return Err("Choose one saved plan per calendar month in this year.".into());
        }
    }
    let mut sheet = Sheet {
        scope: "household",
        period: if anchor_day == 1 {
            "calendar_year"
        } else {
            "fixed_start_year"
        },
        anchor_day,
        currency: crate::currency::code(c)?,
        year: req.year,
        as_of: req.as_of,
        history_revision: budget_history::revision(c)?,
        months: Vec::new(),
        rows: Vec::new(),
        groups: Vec::new(),
        totals: Totals::default(),
    };
    // Key by category and direction, never by display position across months.
    let mut categories = BTreeMap::<(bool, String), Row>::new();
    let mut groups = BTreeMap::<(bool, String), Row>::new();
    for i in 0..12 {
        let first = NaiveDate::from_ymd_opt(req.year, i as u32 + 1, 1).ok_or("Invalid month")?;
        let month = first.to_string();
        let range = crate::budget_period::bounds(&month, anchor_day)?;
        let through = date(&range.end)?.min(cut).to_string();
        let status = status_for(c, &range, &sheet.as_of)?;
        let observed = !matches!(status, "missing" | "future");
        let id = *plans.get(&month).unwrap_or(&0);
        let overrides = budget_plan::targets(c, &month, id)?;
        let (plan_name, plan_revision) = if id == 0 {
            ("Baseline".to_string(), 0)
        } else {
            c.query_row(
                "SELECT name,revision FROM budget_plans WHERE id=?1 AND month=?2",
                params![id, month],
                |r| Ok((r.get(0)?, r.get(1)?)),
            )?
        };
        let settings = Settings::read(c, &range.start, id, &overrides)?;
        let mut lines = budget::posted_lines(c, &range.start, &through, None, &settings)?;
        let last = date(&range.end)?;
        if last > cut && last.signed_duration_since(cut).num_days() <= 3660 {
            let next = cut
                .succ_opt()
                .ok_or("Invalid date")?
                .max(date(&range.start)?);
            let mut q = c.prepare("SELECT id,opening_date FROM accounts")?;
            for row in q.query_map([], |r| Ok((r.get::<_, i64>(0)?, r.get::<_, String>(1)?)))? {
                let (account, opening) = row?;
                let items = crate::cashflow::pay::dated(
                    c,
                    account,
                    cut,
                    next.max(date(&opening)?),
                    last,
                    0,
                    None,
                )?
                .items;
                budget::apply_dated(c, &mut lines, &range.start, &items, false)?;
            }
        }
        let limits = budget::flow_allocation("Expense", &settings, &lines)?;
        let totals = Totals::for_period(&lines, &limits, &settings, observed)?;
        // Income has the same path syntax, without expense caps. Reuse the
        // monthly allocation walk for both directions, keeping the summaries
        // separate from the editable categories and the household totals.
        let income_tree = budget::flow_allocation("Income", &Settings::default(), &lines)?;
        for (expense, summaries) in [(false, income_tree.groups), (true, limits.groups)] {
            for group in summaries {
                let key = group.category.to_ascii_lowercase();
                let prefix = format!("{key} / ");
                let mut scheduled = 0;
                for ((category, income), line) in &lines {
                    if *income != expense && (category == &key || category.starts_with(&prefix)) {
                        plus(&mut scheduled, line.scheduled)?;
                    }
                }
                let row = groups.entry((expense, key)).or_insert_with(|| Row {
                    category: group.category,
                    flow: if expense { "Expense" } else { "Income" }.into(),
                    kind: "group",
                    cells: (0..12).map(|_| Cell::default()).collect(),
                    totals: Figures::default(),
                });
                row.cells[i] = Cell {
                    amounts: Figures::values(
                        group.cap.or(group.has_plan.then_some(group.allocated)),
                        observed.then_some(group.actual),
                        prediction(observed, group.actual, scheduled)?,
                    )?,
                    posting_ids: group.posting_ids,
                    target_source: if group.cap.is_some() {
                        "cap"
                    } else {
                        "subtotal"
                    },
                    ..Default::default()
                };
            }
        }
        for ((key, is_income), line) in lines {
            let row = categories.entry((!is_income, key)).or_insert_with(|| Row {
                category: line.category,
                flow: line.flow,
                kind: "category",
                cells: (0..12).map(|_| Cell::default()).collect(),
                totals: Figures::default(),
            });
            row.cells[i] = Cell {
                amounts: Figures::values(
                    line.layers.effective(),
                    observed.then_some(line.actual),
                    prediction(observed, line.actual, line.scheduled)?,
                )?,
                target_source: line.layers.source(),
                target_layers: line.layers,
                posting_ids: line.postings.iter().map(|p| p.entry_id).collect(),
            };
        }
        sheet.totals.add(&totals)?;
        sheet.months.push(Month {
            month,
            through: (cut >= date(&range.start)?).then_some(through),
            range,
            actual_status: status,
            plan_id: id,
            plan_name,
            plan_revision,
            totals,
        });
    }
    // A path can be both a direct category and a parent. In months with
    // no children or cap, its direct posting/target is the entire subtotal.
    for (key, mut group) in groups {
        for (i, cell) in group.cells.iter_mut().enumerate() {
            if cell.target_source.is_empty() {
                cell.target_source = "subtotal";
                if let Some(row) = categories.get(&key) {
                    cell.amounts = row.cells[i].amounts.clone();
                    cell.posting_ids = row.cells[i].posting_ids.clone();
                }
                if cell.amounts.actual.is_none() {
                    cell.amounts.actual = sheet.months[i].totals.expenses.actual.map(|_| 0);
                    cell.amounts.forecast = cell.amounts.actual;
                }
            }
            group.totals.add(&cell.amounts)?;
        }
        sheet.groups.push(group);
    }
    for mut row in categories.into_values() {
        for (cell, month) in row.cells.iter_mut().zip(&sheet.months) {
            if cell.target_source.is_empty() {
                cell.target_source = "unset";
                cell.amounts.actual = month.totals.expenses.actual.map(|_| 0);
                cell.amounts.forecast = cell.amounts.actual;
            }
            row.totals.add(&cell.amounts)?;
        }
        sheet.rows.push(row);
    }
    Ok(sheet)
}
