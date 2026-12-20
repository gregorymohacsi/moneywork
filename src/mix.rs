//! Posted income and expense composition. The schedule defines dates only.
use crate::{Result, budget_year, date, schedule, spending};
use chrono::{Datelike, Days};
use rusqlite::Connection;
use serde::{Deserialize, Serialize};

#[derive(Deserialize, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum Period {
    MonthToDate,
    YearToDate,
    PayCycle,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    period: Period,
    as_of: String,
    schedule_id: Option<i64>,
}

#[derive(Serialize)]
pub struct Slice {
    category: String,
    cents: i64,
    share: String,
    postings: Vec<spending::Share>,
}
#[derive(Serialize)]
pub struct Mix {
    period: Period,
    from: String,
    through: String,
    next_payday: Option<String>,
    schedule: Option<schedule::Schedule>,
    account_id: Option<i64>,
    account_name: Option<String>,
    currency: &'static str,
    coverage: &'static str,
    received: Option<i64>,
    spent: Option<i64>,
    net: Option<i64>,
    income: Vec<Slice>,
    expenses: Vec<Slice>,
}

pub fn sources(c: &Connection, account: Option<i64>) -> Result<Vec<schedule::Schedule>> {
    let ids = if let Some(id) = account {
        vec![c.query_row("SELECT id FROM accounts WHERE id=?1", [id], |r| r.get(0))?]
    } else {
        c.prepare("SELECT id FROM accounts ORDER BY id")?
            .query_map([], |r| r.get(0))?
            .collect::<rusqlite::Result<Vec<i64>>>()?
    };
    let mut result = Vec::new();
    for id in ids {
        result.extend(schedule::list(c, id)?.into_iter().filter(|s| s.cents > 0));
    }
    Ok(result)
}

fn share(n: i64, total: i64) -> String {
    // Positive slices only. Rounding must not hide a small real category.
    let tenths = (i128::from(n) * 1000 + i128::from(total) / 2) / i128::from(total);
    match tenths {
        0 => "<0.1%".into(),
        1000 if n < total => ">99.9%".into(),
        t if t % 10 == 0 => format!("{}%", t / 10),
        t => format!("{}.{}%", t / 10, t % 10),
    }
}

pub fn read(c: &Connection, account: Option<i64>, req: Request) -> Result<Mix> {
    let cut = date(&req.as_of)?;
    if !(2..=9998).contains(&cut.year()) {
        return Err("Unsupported cutoff.".into());
    }
    let mut next = None;
    let mut schedule = None;
    let start = match (&req.period, req.schedule_id) {
        (Period::YearToDate, None) => cut.with_ordinal(1).unwrap().to_string(),
        (Period::MonthToDate, None) => cut.with_day(1).unwrap().to_string(),
        (Period::PayCycle, Some(id)) => {
            let s = sources(c, account)?
                .into_iter()
                .find(|s| s.id == id)
                .ok_or("Choose an existing recurring income schedule in this scope.")?;
            let dates = schedule::expand(&s, cut - Days::new(370), cut + Days::new(370))?;
            let start = dates
                .iter()
                .rev()
                .find(|e| e.date <= req.as_of)
                .ok_or("No payday on or before this cutoff.")?
                .date
                .clone();
            next = Some(
                dates
                    .iter()
                    .find(|e| e.date > req.as_of)
                    .ok_or("No following payday on this schedule.")?
                    .date
                    .clone(),
            );
            schedule = Some(s);
            start
        }
        _ => return Err("Specify a recurring income schedule only for This pay cycle.".into()),
    };
    let report = spending::read(
        c,
        account,
        spending::Scope {
            from: start,
            through: req.as_of,
            category: None,
        },
        spending::View::IncomeSpending,
    )?;
    let coverage =
        budget_year::period_status(c, &report.from, &report.through, &report.through, account)?;
    let known = coverage != "missing";
    let mut income = Vec::new();
    let mut expenses = Vec::new();
    for row in report.categories {
        let (credits, debits) = row.postings.into_iter().partition(|p| p.cents > 0);
        if row.received > 0 {
            income.push(Slice {
                category: row.category.clone(),
                cents: row.received,
                share: share(row.received, report.received),
                postings: credits,
            });
        }
        if row.spent > 0 {
            expenses.push(Slice {
                category: row.category,
                cents: row.spent,
                share: share(row.spent, report.spent),
                postings: debits,
            });
        }
    }
    for ring in [&mut income, &mut expenses] {
        ring.sort_by_key(|s| std::cmp::Reverse(s.cents));
    }
    Ok(Mix {
        period: req.period,
        from: report.from,
        through: report.through,
        next_payday: next,
        schedule,
        account_id: account,
        account_name: report.account_name,
        currency: crate::currency::code(c)?,
        coverage,
        received: known.then_some(report.received),
        spent: known.then_some(report.spent),
        net: known.then_some(report.net),
        income,
        expenses,
    })
}
