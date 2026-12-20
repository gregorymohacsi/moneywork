//! One-off occurrence decisions. Never alter the scheduled amount or posted transaction.
use crate::{Result, assistant, bill_review, date};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Key {
    source: String,
    bill_id: i64,
    date: String,
}
#[derive(Debug, Deserialize, Serialize, PartialEq)]
#[serde(deny_unknown_fields)]
struct Candidate {
    id: i64,
    date: String,
    payee: String,
    category: String,
    cents: i64,
    changed: bool,
}
#[derive(Debug, Deserialize, Serialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Review {
    key: Key,
    account_id: i64,
    revision: i64,
    name: String,
    category: String,
    cents: i64,
    choices: Vec<Candidate>,
}

pub fn inspect(c: &Connection, account: i64, key: Key) -> Result<Review> {
    let due = date(&key.date)?;
    let item = bill_review::occurrences(c, account, due, due)?
        .into_iter()
        .find(|r| {
            r["source"] == key.source && r["bill_id"] == key.bill_id && r["status"] == "Unreviewed"
        })
        .ok_or("The bill has changed or was reviewed. Reload the list.")?;
    let name = crate::get_str(&item, "name")?;
    let category = crate::get_str(&item, "category")?;
    let cents = crate::get_i(&item, "cents")?;
    // Preserve exact-amount choices. A variable debit requires the original
    // statement, same payee and category and a much narrower date window.
    let mut q = c.prepare(
        "SELECT e.id,e.date,e.payee,e.category,e.cents
       FROM entries e
       WHERE e.account_id=?1
         AND e.date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days')
         AND NOT EXISTS(SELECT 1 FROM bill_review b WHERE b.entry_id=e.id)
         AND (e.cents=?2 OR (?2<0 AND e.cents<0 AND e.kind='classified' AND e.transfer_ref IS NULL
          AND ABS(julianday(e.date)-julianday(?3))<=7
          AND TRIM(e.payee)=TRIM(?4) COLLATE NOCASE AND e.category=?5 COLLATE NOCASE
          AND TRIM(?4)<>'' AND ?5 NOT IN ('Uncategorised','Transfer','')
          AND NOT EXISTS(SELECT 1 FROM entry_splits s WHERE s.entry_id=e.id)
          AND EXISTS(SELECT 1 FROM statement_source_rows r WHERE r.entry_id=e.id)))
       ORDER BY ABS(julianday(e.date)-julianday(?3)),e.id",
    )?;
    let choices = q
        .query_map(params![account, cents, key.date, name, category], |r| {
            let amount: i64 = r.get(4)?;
            Ok(Candidate {
                id: r.get(0)?,
                date: r.get(1)?,
                payee: r.get(2)?,
                category: r.get(3)?,
                cents: amount,
                changed: amount != cents,
            })
        })?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(Review {
        key,
        account_id: account,
        revision: assistant::revision(c, account)?,
        name: name.into(),
        category: category.into(),
        cents,
        choices,
    })
}
pub fn confirm(
    c: &Connection,
    account: i64,
    review: Review,
    entry: i64,
    approve: bool,
    accept_change: bool,
) -> Result<Value> {
    if !approve
        || c.is_autocommit()
        || account != review.account_id
        || inspect(c, account, review.key.clone())? != review
    {
        return Err("Review the current bill and register posting before approving.".into());
    }
    let chosen = review
        .choices
        .iter()
        .find(|p| p.id == entry)
        .ok_or("Choose an available register posting.")?;
    if chosen.changed != accept_change {
        return Err("Confirm the changed amount explicitly.".into());
    }
    bill_review::record(
        c,
        account,
        &review.key.source,
        review.key.bill_id,
        &review.key.date,
        &review.name,
        review.cents,
        &review.category,
        Some(entry),
    )?;
    Ok(
        json!({"entry_id":entry,"due":review.key.date,"posted":chosen.date,"scheduled_cents":review.cents,"posted_cents":chosen.cents}),
    )
}
