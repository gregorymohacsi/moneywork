//! Sparse changes to a category's baseline. Each start supersedes the previous
//! rate until the next start. A one-month override never splits an interval.
use crate::{
    Result, budget_history, budget_plan,
    budget_targets::{Kind, Settings, category_key},
    cents,
};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};

#[derive(Clone, Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Rate {
    pub month: String,
    pub cents: i64,
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    pub month: String,
    pub category: String,
    pub flow: String,
    pub amount: String,
}
#[derive(Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Review {
    pub start: Rate,
    pub category: String,
    pub flow: String,
    pub revision: i64,
    #[serde(deserialize_with = "Option::<i64>::deserialize")]
    pub existing_cents: Option<i64>,
    #[serde(deserialize_with = "Option::<i64>::deserialize")]
    pub inherited_cents: Option<i64>,
    #[serde(deserialize_with = "Option::<Rate>::deserialize")]
    next: Option<Rate>,
    override_count: i64,
    first_overrides: Vec<Rate>,
    #[serde(deserialize_with = "Option::<i64>::deserialize")]
    year_before_cents: Option<i64>,
    year_after_cents: i64,
}

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='budget_rates')",
        [],
        |r| r.get(0),
    )?)
}
pub fn active(c: &Connection, month: &str, mut add: impl FnMut(&str, bool, Rate)) -> Result<()> {
    if installed(c)? {
        let mut q = c.prepare(
            "SELECT category,income,start,amount FROM budget_rates a
            WHERE start=(SELECT max(start) FROM budget_rates b
               WHERE b.category=a.category AND b.income=a.income AND b.start<=?1)",
        )?;
        let mut rows = q.query([month])?;
        while let Some(r) = rows.next()? {
            add(
                &r.get::<_, String>(0)?,
                r.get(1)?,
                Rate {
                    month: r.get(2)?,
                    cents: r.get(3)?,
                },
            );
        }
    }
    Ok(())
}

// Store the raw start and what it would inherit separately. Undo removes an
// inserted start or restores a replaced start, never a reconstructed year.
pub fn current(
    c: &Connection,
    month: &str,
    cat: &str,
    income: bool,
    default: Option<i64>,
) -> Result<(Option<i64>, Option<i64>)> {
    if !installed(c)? {
        return Ok((None, default));
    }
    let exact = c
        .query_row(
            "SELECT amount FROM budget_rates WHERE category=?1 AND income=?2 AND start=?3",
            params![cat, income, month],
            |r| r.get(0),
        )
        .optional()?;
    let previous=c.query_row("SELECT amount FROM budget_rates WHERE category=?1 AND income=?2 AND start<?3 ORDER BY start DESC LIMIT 1",
        params![cat,income,month], |r|r.get(0)).optional()?;
    Ok((exact, previous.or(default)))
}

pub fn preview(c: &Connection, req: Request) -> Result<Review> {
    let Request {
        month,
        category,
        flow,
        amount,
    } = req;
    budget_plan::month_ok(&month)?;
    if !(1..=9998).contains(&month[..4].parse::<i32>()?) {
        return Err("Choose a calendar year from 1 to 9998.".into());
    }
    let category = category_key(&category)?.to_owned();
    let income = match flow.as_str() {
        "Income" => true,
        "Expense" => false,
        _ => return Err("Choose Income or Expense.".into()),
    };
    let amount = cents(&amount)?;
    if amount < 0 {
        return Err("Enter a nonnegative recurring target.".into());
    }
    // An open-ended rate must also fit a full year after the start year.
    amount.checked_mul(12).ok_or("Annual target overflow")?;
    let default = Settings::read(c, &month, 0, &[])?
        .lookup(Kind::Category, &category, &flow)
        .monthly_default;
    let (existing_cents, inherited_cents) = current(c, &month, &category, income, default)?;
    if existing_cents == Some(amount) {
        return Err("This recurring target already starts here.".into());
    }
    let next = if installed(c)? {
        c.query_row("SELECT start,amount FROM budget_rates WHERE category=?1 AND income=?2 AND start>?3 ORDER BY start LIMIT 1",
            params![category,income,month], |r|Ok(Rate{month:r.get(0)?,cents:r.get(1)?})).optional()?
    } else {
        None
    };
    let stop = next.as_ref().map(|r| r.month.as_str());
    let table = if income { "income_budgets" } else { "budgets" };
    let mut q = c.prepare(&format!(
        "SELECT month,planned,count(*) OVER() FROM {table}
        WHERE category=?1 AND month>=?2 AND (?3 IS NULL OR month<?3) ORDER BY month LIMIT 6"
    ))?;
    let mut rows = q.query(params![category, month, stop])?;
    let mut override_count = 0;
    let mut first_overrides = Vec::new();
    while let Some(row) = rows.next()? {
        override_count = row.get(2)?;
        first_overrides.push(Rate {
            month: row.get(0)?,
            cents: row.get(1)?,
        });
    }
    let start = Rate {
        month,
        cents: amount,
    };
    let mut before: Option<i64> = None;
    let mut after = 0_i64;
    // Preview only this category in the starting calendar year. Reuse the
    // monthly layer resolver, including explicit zero and missing targets.
    for m in 1..=12 {
        let key = format!("{}-{m:02}-01", &start.month[..4]);
        let mut layers = Settings::read(c, &key, 0, &[])?.lookup(Kind::Category, &category, &flow);
        if let Some(n) = layers.effective() {
            before = Some(
                before
                    .unwrap_or(0)
                    .checked_add(n)
                    .ok_or("Annual target overflow")?,
            );
        }
        if key >= start.month && stop.is_none_or(|end| key.as_str() < end) {
            layers.recurring = Some(start.clone());
        }
        after = after
            .checked_add(layers.effective().unwrap_or(0))
            .ok_or("Annual target overflow")?;
    }
    Ok(Review {
        start,
        category,
        flow,
        revision: budget_history::revision(c)?,
        existing_cents,
        inherited_cents,
        next,
        override_count,
        first_overrides,
        year_before_cents: before,
        year_after_cents: after,
    })
}

// Called only inside the approved edit / inverse transaction.
pub fn write(
    c: &Connection,
    month: &str,
    cat: &str,
    income: bool,
    amount: Option<i64>,
) -> Result<()> {
    if c.is_autocommit() {
        return Err("Recurring targets require a transaction.".into());
    }
    budget_plan::month_ok(month)?;
    let cat = category_key(cat)?;
    if let Some(n) = amount {
        c.execute_batch(
            "CREATE TABLE IF NOT EXISTS budget_rates(
            category TEXT NOT NULL COLLATE NOCASE, income INTEGER NOT NULL, start TEXT NOT NULL,
            amount INTEGER NOT NULL CHECK(amount>=0), PRIMARY KEY(category,income,start));",
        )?;
        c.execute(
            "INSERT INTO budget_rates(category,income,start,amount) VALUES(?1,?2,?3,?4)
            ON CONFLICT(category,income,start) DO UPDATE SET amount=excluded.amount",
            params![cat, income, month, n],
        )?;
    } else {
        let rows = c.execute(
            "DELETE FROM budget_rates WHERE category=?1 AND income=?2 AND start=?3",
            params![cat, income, month],
        )?;
        if rows != 1 {
            return Err("The original recurring target was not found.".into());
        }
    }
    Ok(())
}
