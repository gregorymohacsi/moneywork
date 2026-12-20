//! A caller's dated plan, never a reservation, balance or instruction to post.
use crate::{Result, bill_review, cents, date, mix, schedule};
use chrono::Datelike;
use rusqlite::Connection;
use serde::{Deserialize, Serialize};

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    pub(crate) name: String,
    pub(crate) target: String,
    pub(crate) earmarked: String,
    pub(crate) as_of: String,
    pub(crate) due: String,
    pub(crate) schedule_id: Option<i64>,
}

#[derive(Serialize)]
struct Instalment {
    date: String,
    proposed_cents: i64,
    remaining_if_saved_cents: i64,
}

#[derive(Serialize)]
struct Excluded {
    date: String,
    reason: String,
}

#[derive(Serialize)]
pub struct Preview {
    account_id: i64,
    account_name: String,
    currency: &'static str,
    name: String,
    as_of: String,
    due: String,
    target_cents: i64,
    reported_earmarked_cents: i64,
    still_needed_cents: i64,
    schedule: Option<schedule::Schedule>,
    status: &'static str,
    paydays: Vec<Instalment>,
    excluded: Vec<Excluded>,
    exceeds_pay: bool,
    planner_only: bool,
    affects_spending_room: bool,
}

pub fn read(c: &Connection, account_id: i64, request: Request) -> Result<Preview> {
    let name = request.name.trim();
    if name.is_empty() || name.chars().count() > 80 || name.chars().any(char::is_control) {
        return Err("Enter a goal name of 1 to 80 characters.".into());
    }
    let target = cents(&request.target).map_err(|_| "Enter a target with up to two decimal places.")?;
    let earmarked =
        cents(&request.earmarked).map_err(|_| "Enter the earmark with up to two decimal places.")?;
    if target <= 0 || !(0..=target).contains(&earmarked) {
        return Err("Enter a positive target and an earmark from zero to that target.".into());
    }
    let as_of = date(&request.as_of).map_err(|_| "Enter the as-of date as YYYY-MM-DD.")?;
    let due = date(&request.due).map_err(|_| "Enter the due date as YYYY-MM-DD.")?;
    if !(1..=9999).contains(&as_of.year())
        || !(1..=9999).contains(&due.year())
        || (due - as_of).num_days() > 3660
    {
        return Err("Use a valid due date within the 3,660 day forecast horizon.".into());
    }
    let (account_name, kind, opened): (String, String, String) = c.query_row(
        "SELECT name,kind,opening_date FROM accounts WHERE id=?1",
        [account_id],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )?;
    if account_id <= 0
        || !matches!(kind.as_str(), "Cash" | "Everyday" | "Savings")
        || date(&opened)? > as_of
    {
        return Err("Choose a cash account open on the as-of date.".into());
    }
    let schedule = request
        .schedule_id
        .map(|id| -> Result<_> {
            mix::sources(c, Some(account_id))?
                .into_iter()
                .find(|s| s.id == id)
                .ok_or_else(|| "Choose recurring income in this account.".into())
        })
        .transpose()?;
    let needed = target - earmarked;
    let mut dates = Vec::new();
    let mut excluded = Vec::new();
    if let Some(source) = &schedule {
        if due > as_of && needed > 0 {
            // Reuse the calendar's effective weekend rule and reviewed occurrence keys.
            // A posted or skipped payday is never a second opportunity to save.
            for row in bill_review::occurrences(
                c,
                account_id,
                as_of.succ_opt().ok_or("Invalid cutoff")?,
                due,
            )? {
                if row["source"] != "recurring" || row["bill_id"] != source.id {
                    continue;
                }
                let day = row["date"]
                    .as_str()
                    .ok_or("Payday date missing.")?
                    .to_owned();
                match row["status"].as_str() {
                    Some("Unreviewed") => dates.push(day),
                    Some(reason @ ("Matched" | "Skipped")) => excluded.push(Excluded {
                        date: day,
                        reason: reason.to_owned(),
                    }),
                    _ => return Err("Unknown payday review status.".into()),
                }
            }
        }
    }
    let count = dates.len() as i64;
    let status = if needed == 0 {
        "earmarked"
    } else if due < as_of {
        "overdue"
    } else if due == as_of {
        "due_today"
    } else if schedule.is_none() {
        "no_schedule"
    } else if count == 0 {
        "no_paydays"
    } else {
        "underfunded"
    };
    let mut paydays = Vec::new();
    let mut remaining = needed;
    // Keep the total exact. Place any spare cents on the earliest dates.
    for (i, day) in dates.into_iter().enumerate() {
        let amount = needed / count + i64::from((i as i64) < needed % count);
        remaining -= amount;
        paydays.push(Instalment {
            date: day,
            proposed_cents: amount,
            remaining_if_saved_cents: remaining,
        });
    }
    let exceeds_pay = schedule
        .as_ref()
        .is_some_and(|s| paydays.iter().any(|p| p.proposed_cents > s.cents));
    Ok(Preview {
        account_id,
        account_name,
        currency: crate::currency::code(c)?,
        name: name.into(),
        as_of: request.as_of,
        due: request.due,
        target_cents: target,
        reported_earmarked_cents: earmarked,
        still_needed_cents: needed,
        schedule,
        status,
        paydays,
        excluded,
        exceeds_pay,
        planner_only: true,
        affects_spending_room: false,
    })
}
