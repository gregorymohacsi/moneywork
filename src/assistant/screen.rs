//! Reviewed bank screens are dated evidence, never provider statements.
//! Only explicit posted rows can become manual entries. Holds stay off-ledger.
use super::{Connection, Entry, Response, Result, date, params};
use crate::{bill_check, matching, merchant, payday};
use rusqlite::OptionalExtension;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Deserialize, Serialize)]
#[serde(deny_unknown_fields)]
pub(super) struct Screen {
    as_of: String,
    balance_cents: i64,
    rows: Vec<Line>,
}
#[derive(Deserialize, Serialize, Clone)]
#[serde(deny_unknown_fields)]
struct Line {
    payee: String,
    cents: i64,
    #[serde(default)]
    category: String,
    #[serde(default)]
    pending: bool,
    #[serde(default)]
    skip: bool,
}

fn key(name: &str) -> String {
    let words = merchant::words(name);
    words
        .strip_prefix("tfr to ")
        .unwrap_or(&words)
        .replace(' ', "")
}
fn agrees(a: &str, b: &str) -> bool {
    let (a, b) = (key(a), key(b));
    !a.is_empty()
        && (a == b || a.len().min(b.len()) >= 9 && (a.starts_with(&b) || b.starts_with(&a)))
}
fn installed(c: &Connection) -> Result<bool> {
    Ok(
        c.prepare("SELECT 1 FROM sqlite_schema WHERE type='table' AND name='bank_screens'")?
            .exists([])?,
    )
}
fn last_batch(c: &Connection, id: i64) -> Result<i64> {
    Ok(c.query_row(
        "SELECT coalesce(max(id),0) FROM import_batches WHERE account_id=?1",
        [id],
        |r| r.get(0),
    )?)
}
fn latest(c: &Connection, id: i64) -> Result<i64> {
    if !installed(c)? {
        return Ok(0);
    }
    Ok(c.query_row(
        "SELECT coalesce(max(id),0) FROM bank_screens WHERE account_id=?1",
        [id],
        |r| r.get(0),
    )?)
}
fn row_entry(input: &Line, day: &str) -> Entry {
    Entry {
        date: day.to_owned(),
        payee: input.payee.trim().into(),
        cents: input.cents,
        category: if input.category.trim().is_empty() {
            "Uncategorised".into()
        } else {
            input.category.trim().into()
        },
        kind: "manual".into(),
        source_id: None,
        memo: format!("Bank screenshot · {day}"),
        bank_type: None,
    }
}

pub(super) fn preview(c: &Connection, id: i64, input: &Screen) -> Result<Value> {
    let day = &input.as_of;
    let cut = date(day)?;
    let start = payday::posted_cash(c, id, day)?;
    if input.rows.iter().all(|r| r.skip) {
        return Err("Review at least one posted or pending bank row.".into());
    }
    if input.rows.len() > 200 {
        return Err("Review up to 200 rows at a time.".into());
    }
    let bills = bill_check::read(c, id, day)?;
    let prior = merchant::Prior::read(c, id)?;
    let mut posted = start;
    let mut pending = 0i64;
    let mut rows = vec![];
    let mut blocked = false;
    let mut seen = std::collections::HashSet::new();
    let mut lookup = c.prepare(
        "SELECT id,payee FROM entries WHERE account_id=?1 AND date=?2 AND cents=?3 ORDER BY id",
    )?;
    for line in &input.rows {
        if line.skip {
            rows.push(json!({"status":"skip"}));
            continue;
        }
        let e = row_entry(line, day);
        if e.payee.is_empty()
            || e.payee.len() > 320
            || e.category.len() > 256
            || e.cents == 0
            || e.cents == i64::MIN
            || (line.pending && e.cents > 0)
        {
            return Err(
                "Check the merchant, category and signed amount. Pending rows must be debits."
                    .into(),
            );
        }
        let candidates = lookup
            .query_map(params![id, day, e.cents], |r| {
                Ok((r.get::<_, i64>(0)?, r.get::<_, String>(1)?))
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        if !seen.insert((key(&e.payee), e.cents, line.pending)) {
            if line.pending {
                blocked = true;
                rows.push(json!({"status":"check_overlap"}));
            } else {
                rows.push(json!({"status":"overlap"}));
            }
            continue;
        }
        let mut item = json!({"entry":e,"status":"new"});
        let mut candidate = e.clone();
        candidate.kind = "unreviewed".into();
        let (proposal, suggestion) = merchant::classify(c, id, &candidate, &prior)?;
        item["suggestion"] = json!(suggestion);
        item["proposal"] = json!(proposal);
        if line.pending {
            pending = pending
                .checked_sub(e.cents)
                .ok_or("Pending total overflow")?;
            let same_post = input.rows.iter().any(|r| {
                !r.skip && !r.pending && r.cents == line.cents && agrees(&r.payee, &line.payee)
            });
            if same_post || candidates.iter().any(|(_, name)| agrees(name, &e.payee)) {
                blocked = true;
                item["status"] = json!("check_overlap");
            } else {
                item["status"] = json!("pending");
            }
        } else if !candidates.is_empty() {
            item["candidates"] = json!(candidates);
            if candidates.len() == 1 && agrees(&candidates[0].1, &e.payee) {
                item["status"] = json!("recorded");
            } else {
                item["status"] = json!("check_overlap");
                blocked = true;
            }
        } else if crate::transfer_review::transfer_label(&e.category)
            || item["proposal"]["source"] == "transfer"
            || key(&e.payee).contains("transfer")
        {
            item["status"] = json!("transfer");
            blocked = true;
        } else {
            super::reviewed_rows(c, id, std::slice::from_ref(&e))?;
            posted = posted.checked_add(e.cents).ok_or("Balance overflow")?;
            let same = input
                .rows
                .iter()
                .filter(|r| !r.skip && !r.pending && r.cents == e.cents)
                .map(|r| key(&r.payee))
                .collect::<std::collections::HashSet<_>>()
                .len();
            let matches = bills["open"]
                .as_array()
                .unwrap()
                .iter()
                .filter(|b| {
                    b["planned"] == -e.cents
                        && b["choices"].as_array().is_some_and(Vec::is_empty)
                        && b["dismissed"] != true
                        && b["due"]
                            .as_str()
                            .and_then(|d| date(d).ok())
                            .is_some_and(|d| (d - cut).num_days().abs() <= 3)
                })
                .collect::<Vec<_>>();
            if same == 1
                && !input.rows.iter().any(|r| {
                    !r.skip && r.cents != e.cents && r.cents < 0 && agrees(&r.payee, &e.payee)
                })
                && matches.len() == 1
                && agrees(matches[0]["name"].as_str().unwrap_or_default(), &e.payee)
            {
                let m = matches[0];
                item["bill"] = m["key"].clone();
                item["bill_name"] = m["name"].clone();
                if item["suggestion"].is_null() && e.category == "Uncategorised" {
                    item["suggestion"] = m["category"].clone();
                }
            }
        }
        rows.push(item)
    }
    let previous = latest(c, id)?;
    if previous != 0
        && c.prepare("SELECT 1 FROM bank_screens WHERE id=?1 AND day>?2")?
            .exists(params![previous, day])?
    {
        return Err("A newer bank screen is already recorded.".into());
    }
    let mut review = json!({"account_id":id,"as_of":day,"register_cents":start,"balance_cents":input.balance_cents,
        "calculated_cents":posted,"pending_cents":pending,"previous_holds":holds(c,id,day)?,
        "difference_cents":input.balance_cents.checked_sub(posted).ok_or("Balance overflow")?,
        "ready":!blocked&&posted==input.balance_cents,"rows":rows});
    review["stamp"] = json!(matching::digest(&(
        input,
        &review,
        &bills["stamp"],
        previous,
        last_batch(c, id)?
    ))?);
    Ok(review)
}

pub(super) fn save(
    c: &Connection,
    id: i64,
    input: Screen,
    stamp: String,
    confirm: bool,
    approve: bool,
) -> Result<Value> {
    if !approve || c.is_autocommit() {
        return Err("Approve the reviewed bank screen first.".into());
    }
    let identity = matching::digest(&(id, &input, confirm))?;
    c.execute_batch("CREATE TABLE IF NOT EXISTS bank_screens(
        id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL REFERENCES accounts(id),day TEXT NOT NULL,
        balance INTEGER NOT NULL,holds TEXT NOT NULL,last_entry INTEGER NOT NULL,batch INTEGER NOT NULL,
        stamp TEXT UNIQUE NOT NULL,request TEXT NOT NULL,receipt TEXT NOT NULL)")?;
    if let Some((original, receipt)) = c
        .query_row(
            "SELECT request,receipt FROM bank_screens WHERE stamp=?1",
            [&stamp],
            |r| Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?)),
        )
        .optional()?
    {
        if original != identity {
            return Err("This approval was used with different decisions.".into());
        }
        return Ok(serde_json::from_str(&receipt)?);
    }
    let review = preview(c, id, &input)?;
    if review["stamp"] != stamp || review["ready"] != true {
        return Err(
            "Check the balance and overlaps, then preview the current register again.".into(),
        );
    }
    let day = &input.as_of;
    let mut entries = vec![];
    let mut links = vec![];
    let mut pending = vec![];
    for (line, detail) in input.rows.iter().zip(review["rows"].as_array().unwrap()) {
        if detail["status"] == "pending" {
            pending.push(line);
            continue;
        }
        if detail["status"] != "new" {
            continue;
        }
        let e = row_entry(line, day);
        let Response::Draft { token, rows } = super::draft(c, id, vec![e])? else {
            unreachable!()
        };
        if rows[0].status != "new" {
            return Err("Review a possible duplicate.".into());
        }
        let Response::Committed { entry_ids } = super::commit(
            c,
            id,
            &token,
            vec![0],
            true,
            false,
            vec![],
            false,
            Default::default(),
            vec![],
        )?
        else {
            unreachable!()
        };
        let entry = entry_ids[0];
        entries.push(entry);
        if confirm && !detail["bill"].is_null() {
            links.push((entry, detail["bill"].clone()))
        }
    }
    for (entry, key) in &links {
        let current = bill_check::read(c, id, day)?;
        let row = current["open"]
            .as_array()
            .unwrap()
            .iter()
            .find(|b| b["key"] == *key)
            .ok_or("Bill changed.")?;
        if !row["choices"]
            .as_array()
            .is_some_and(|v| v.len() == 1 && v[0]["id"] == *entry && v[0]["changed"] == false)
        {
            return Err("Ambiguous debit. Review it in Overview.".into());
        }
        bill_check::update(
            c,
            id,
            serde_json::from_value(json!({"as_of":day,"stamp":current["stamp"],"approve":true,
            "decision":{"kind":"confirm","key":key,"entry_id":entry,"accept_change":false}}))?,
        )?;
    }
    if payday::posted_cash(c, id, day)? != input.balance_cents {
        return Err("Register close changed.".into());
    }
    let last: i64 = c.query_row(
        "SELECT coalesce(max(id),0) FROM entries WHERE account_id=?1",
        [id],
        |r| r.get(0),
    )?;
    let result = json!({"entry_ids":entries,"confirmed":links,"pending_cents":review["pending_cents"],"balance_cents":input.balance_cents});
    c.execute("INSERT INTO bank_screens(account_id,day,balance,holds,last_entry,batch,stamp,request,receipt)
        VALUES(?1,?2,?3,?4,?5,?6,?7,?8,?9)",params![id,day,input.balance_cents,serde_json::to_string(&pending)?,last,
        last_batch(c,id)?,stamp,identity,serde_json::to_string(&result)?])?;
    Ok(result)
}

pub(crate) fn holds(c: &Connection, id: i64, cut: &str) -> Result<Value> {
    let end = date(cut)?;
    if !installed(c)? {
        return Ok(Value::Null);
    }
    let source=c.query_row("SELECT day,balance,holds,last_entry,batch FROM bank_screens WHERE account_id=?1 AND day<=?2
        ORDER BY day DESC,id DESC LIMIT 1",params![id,cut],|r|Ok((r.get::<_,String>(0)?,r.get::<_,i64>(1)?,r.get::<_,String>(2)?,r.get::<_,i64>(3)?,r.get::<_,i64>(4)?))).optional()?;
    let Some((day, balance, raw, last, batch)) = source else {
        return Ok(Value::Null);
    };
    let pending: Vec<Line> = serde_json::from_str(&raw)?;
    let mut active = vec![];
    let mut settled = vec![];
    let mut review = false;
    let mut total = 0i64;
    let mut lookup=c.prepare("SELECT id,payee,cents FROM entries WHERE account_id=?1 AND id>?2 AND cents<0 AND date BETWEEN ?3 AND ?4 AND date<=date(?3,'+7 days')")?;
    for hold in &pending {
        let hit = lookup
            .query_map(params![id, last, day, cut], |r| {
                Ok((
                    r.get::<_, i64>(0)?,
                    r.get::<_, String>(1)?,
                    r.get::<_, i64>(2)?,
                ))
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?
            .into_iter()
            .filter(|(_, name, n)| *n == hold.cents || agrees(name, &hold.payee))
            .collect::<Vec<_>>();
        if hit.len() == 1
            && hit[0].2 == hold.cents
            && key(&hit[0].1) == key(&hold.payee)
            && pending.iter().filter(|h| h.cents == hold.cents).count() == 1
        {
            settled.push(hit[0].0);
            continue;
        }
        review |= !hit.is_empty() || (end - date(&day)?).num_days() > 7;
        total = total.checked_sub(hold.cents).ok_or("Hold overflow")?;
        active.push(hold)
    }
    Ok(
        json!({"as_of":day,"balance_cents":balance,"pending_cents":total,"active":active,"settled_entry_ids":settled,
        "review":review,"current":day==cut && last_batch(c,id)?==batch && payday::posted_cash(c,id,cut)?==balance}),
    )
}
