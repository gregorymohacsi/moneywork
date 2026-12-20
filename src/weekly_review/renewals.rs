//! Read-only evidence, never a bill decision. A changed debit cannot be
//! matched by the exact-amount bill matcher. Keep that occurrence overdue.
use super::{Item, Report, Source, Status};
use crate::{Result, date, inbox};
use chrono::{Datelike, Months, NaiveDate};
use rusqlite::{Connection, params};
use serde::Serialize;
use std::collections::BTreeMap;

#[derive(Serialize)]
pub(super) struct Watch {
    pub(super) payee: String,
    pub(super) category: String,
    change_entry_id: i64,
    assumption: &'static str,
    previous_bill_id: Option<i64>,
    evidence: [Payment; 3],
    increase_cents: i64,
    calendar_year: i32,
    payments_in_year: u32,
    calendar_year_extra_cents: i64,
    annualized_extra_cents: i64,
}

#[derive(Serialize, Clone)]
struct Payment {
    entry_id: i64,
    date: String,
    cents: i64,
    evidence_type: String,
    matched_bill_id: Option<i64>,
}

struct Observation {
    payment: Payment,
    payee: String,
    category: String,
    day: NaiveDate,
    eligible: bool,
}

// A repeated meter charge isn't good evidence of a fixed price. This is a
// conservative exclusion, not an attempt to classify every merchant.
fn variable(text: &str) -> bool {
    text.to_lowercase()
        .split(|ch: char| !ch.is_alphanumeric())
        .any(|word| {
            matches!(
                word,
                "utility"
                    | "utilities"
                    | "electricity"
                    | "electric"
                    | "power"
                    | "energy"
                    | "gas"
                    | "water"
                    | "metered"
                    | "variable"
                    | "fuel"
                    | "groceries"
            )
        })
}

fn candidate(rows: &[Observation], start: NaiveDate) -> Option<Watch> {
    let [older, old, new] = rows.get(rows.len().checked_sub(3)?..)? else {
        return None;
    };
    if new.day < start
        || new.payment.cents >= old.payment.cents
        || variable(&new.category)
        || variable(&new.payee)
    {
        return None;
    }
    // Three consecutive calendar months, including short February. Reject
    // competing debits and refunds, rather than picking a convenient row.
    let month = |o: &Observation| o.day.year() * 12 + o.day.month0() as i32;
    if month(new) - month(old) != 1
        || month(old) - month(older) != 1
        || rows
            .iter()
            .rev()
            .nth(3)
            .is_some_and(|other| month(other) == month(older))
    {
        return None;
    }
    let days = [older.day.day(), old.day.day(), new.day.day()];
    if days.iter().max()? - days.iter().min()? > 3
        || rows
            .iter()
            .any(|r| !r.eligible || r.category != new.category)
        || rows[..rows.len() - 1]
            .iter()
            .any(|r| r.payment.cents != old.payment.cents)
    {
        return None;
    }
    let bill = old.payment.matched_bill_id;
    if older.payment.matched_bill_id != bill
        || new.payment.matched_bill_id.is_some_and(|b| Some(b) != bill)
    {
        return None;
    }
    let increase = old.payment.cents.checked_sub(new.payment.cents)?;
    let payments = 13 - new.day.month();
    Some(Watch {
        payee: new.payee.clone(),
        category: new.category.clone(),
        change_entry_id: new.payment.entry_id,
        assumption: "if_monthly_increase_repeats",
        previous_bill_id: bill,
        evidence: [
            older.payment.clone(),
            old.payment.clone(),
            new.payment.clone(),
        ],
        increase_cents: increase,
        calendar_year: new.day.year(),
        payments_in_year: payments,
        calendar_year_extra_cents: increase.checked_mul(i64::from(payments))?,
        annualized_extra_cents: increase.checked_mul(12)?,
    })
}

pub(super) fn add(c: &Connection, report: &mut Report, start: NaiveDate) -> Result<()> {
    // At most six prior months. Group AFTER account/date filtering. Do not
    // prefilter other prices or pending/ambiguous rows out of the evidence.
    let from = start
        .with_day(1)
        .and_then(|d| d.checked_sub_months(Months::new(6)))
        .unwrap_or(NaiveDate::MIN);
    let mut q = c.prepare(&format!(
        "
        SELECT p.id,p.date,p.cents,p.payee,p.category,
               CASE WHEN s.id IS NOT NULL THEN 'cleared'
                    WHEN p.statement_reviewed=1 THEN 'reviewed_import'
                    WHEN b.entry_id IS NOT NULL THEN 'matched'
                    ELSE '' END,
               b.bill_id,
               p.cents<0 AND p.kind IN ('manual','classified','receipt')
                 AND p.transfer_ref IS NULL AND NOT p.pending_review AND NOT p.unclassified
                 AND NOT EXISTS(SELECT 1 FROM entry_splits x WHERE x.entry_id=p.id)
                 AND (b.bill_id IS NULL OR (b.source='recurring' AND sc.frequency='monthly'
                      AND b.due<=?2 AND b.cents=p.cents))
        FROM ({}) p
        LEFT JOIN cleared cl ON cl.entry_id=p.id
        LEFT JOIN statements s ON s.id=cl.statement_id AND s.account_id=p.account_id AND s.end<=?2
        LEFT JOIN bill_review b ON b.entry_id=p.id AND b.account_id=p.account_id
        LEFT JOIN schedules sc ON sc.id=b.bill_id AND sc.account_id=b.account_id AND b.source='recurring'
        WHERE p.account_id=?1 AND p.date BETWEEN ?3 AND ?2
        ORDER BY p.date,p.id",
        inbox::REVIEW_POSTINGS
    ))?;
    let mut rows = q.query(params![report.account_id, report.as_of, from.to_string()])?;
    let mut groups = BTreeMap::<String, Vec<Observation>>::new();
    while let Some(row) = rows.next()? {
        let payment = Payment {
            entry_id: row.get(0)?,
            date: row.get(1)?,
            cents: row.get(2)?,
            evidence_type: row.get(5)?,
            matched_bill_id: row.get(6)?,
        };
        let payee: String = row.get(3)?;
        let key = payee.trim().to_lowercase();
        if key.is_empty() {
            continue;
        }
        let category: String = row.get(4)?;
        let eligible = !payment.evidence_type.is_empty()
            && !category.eq_ignore_ascii_case("Transfer")
            && !category.trim().is_empty()
            && row.get::<_, Option<bool>>(7)?.unwrap_or(false);
        let day = date(&payment.date)?;
        groups.entry(key).or_default().push(Observation {
            payment,
            payee,
            category,
            day,
            eligible,
        });
    }
    for watch in groups.values().filter_map(|rows| candidate(rows, start)) {
        let current = &watch.evidence[2];
        // Two explicit earlier matches let us show the observation alongside
        // the SAME overdue question. Neither the amount nor its status changes.
        if let Some(prior) = watch.previous_bill_id {
            let posted = date(&current.date)?;
            let mut due = report.open.iter_mut().filter(|i| {
                matches!(&i.source, Source::Bill { source, bill_id, .. }
                    if source == "recurring" && *bill_id == prior)
                    && i.status == Status::Overdue
                    && i.cents == watch.evidence[1].cents
                    && date(&i.date).is_ok_and(|d| (posted - d).num_days().abs() <= 3)
            });
            if let Some(item) = due.next()
                && due.next().is_none()
                && item.price_watch.is_none()
            {
                item.price_watch = Some(watch);
                continue;
            }
        }
        report.push(Item {
            date: current.date.clone(),
            label: watch.payee.clone(),
            cents: watch.increase_cents,
            status: Status::PossibleIncrease,
            source: Source::PriceChange {
                entry_id: current.entry_id,
            },
            price_watch: Some(watch),
        });
    }
    Ok(())
}
