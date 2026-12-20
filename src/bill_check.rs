//! A ledger-based bill checklist. Only a bill_review link can settle an occurrence.
//! Notes are optional, per occurrence, and have no effect on the posting or schedule.
use crate::{Result, assistant, bill_posting, bill_review, date, get_i, get_str, payday};
use chrono::{Datelike, Days, Months, NaiveDate};
use rusqlite::{Connection, OptionalExtension, params};
use serde::Deserialize;
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::collections::HashMap;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Update {
    as_of: String,
    stamp: String,
    approve: bool,
    decision: Decision,
}

#[derive(Deserialize)]
#[serde(tag = "kind", rename_all = "snake_case", deny_unknown_fields)]
enum Decision {
    Dates {
        start: String,
        next: String,
    },
    Automatic,
    Seen {
        key: bill_posting::Key,
    },
    Dismiss {
        key: bill_posting::Key,
    },
    Undo {
        key: bill_posting::Key,
    },
    Confirm {
        key: bill_posting::Key,
        entry_id: i64,
        accept_change: bool,
    },
}

fn exists(c: &Connection, name: &str) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type='table' AND name=?1)",
        [name],
        |r| r.get(0),
    )?)
}

// Keep current v4 files readable without a migration on open. Create metadata only
// as part of an approved decision. An import made elsewhere can also settle a bill.
fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS bill_check_dates(
        account_id INTEGER PRIMARY KEY REFERENCES accounts(id), start TEXT NOT NULL, next TEXT NOT NULL);
    CREATE TABLE IF NOT EXISTS bill_check_notes(
        account_id INTEGER NOT NULL REFERENCES accounts(id),source TEXT NOT NULL,bill_id INTEGER NOT NULL,
        due TEXT NOT NULL, name TEXT NOT NULL, cents INTEGER NOT NULL,seen TEXT,ignored TEXT NOT NULL,
        PRIMARY KEY(account_id,source,bill_id,due));
    CREATE TRIGGER IF NOT EXISTS clear_bill_note AFTER INSERT ON bill_review BEGIN
        DELETE FROM bill_check_notes WHERE account_id=new.account_id AND source=new.source AND bill_id=new.bill_id AND due=new.due;
    END;
    CREATE TRIGGER IF NOT EXISTS clear_planned_notes AFTER DELETE ON planned BEGIN
        DELETE FROM bill_check_notes WHERE account_id=old.account_id AND source='once' AND bill_id=old.id;
    END;
    CREATE TRIGGER IF NOT EXISTS clear_schedule_notes AFTER DELETE ON schedules BEGIN
        DELETE FROM bill_check_notes WHERE account_id=old.account_id AND source='recurring' AND bill_id=old.id;
    END;")?;
    Ok(())
}

pub(crate) fn saved_dates(c:&Connection,id:i64)->Result<Option<(NaiveDate,NaiveDate)>> {
    if !exists(c,"bill_check_dates")? {return Ok(None)}
    let row:Option<(String,String)>=c.query_row("SELECT start,next FROM bill_check_dates WHERE account_id=?1",[id],
        |r|Ok((r.get(0)?,r.get(1)?))).optional()?;
    row.map(|(a,b)|Ok((date(&a)?,date(&b)?))).transpose()
}

fn period(c: &Connection, id: i64, cut: NaiveDate) -> Result<(NaiveDate, NaiveDate, &'static str)> {
    let mut previous = None;
    if let Some((a,b))=saved_dates(c,id)? {
        if a<=cut && cut<b {return Ok((a,b,"chosen"));}
        if b<=cut {previous=Some(b);}
    }
    let rules=crate::cashflow::pay::rules(c,id)?;
    if rules.is_empty() && let Some((start,next))=crate::cashflow::pay::historical_cycle(c,id,cut)? {
        return Ok((start,next,"estimate"));
    }
    let mut pay=rules.into_iter();
    let (mut start, mut next, mut basis) = (None, None, "estimate");
    if let (Some(rule), None) = (pay.next(), pay.next()) {
        let days = crate::schedule::expand(&rule, cut - Days::new(62), cut + Days::new(62))?;
        for event in days {
            let day = date(&event.date)?;
            if day <= cut {
                start = Some(day)
            } else {
                next = Some(day);
                break;
            }
        }
        if start.is_some() && next.is_some() {
            basis = "scheduled";
        }
    }
    let anchor = crate::budget_period::saved(c)?;
    if start.is_none() || next.is_none() {
        if anchor != 1 && anchor != 18 {
            let limits = crate::budget_period::inspect(c, &cut.to_string(), None)?.range;
            start = Some(date(&limits.start)?);
            next = date(&limits.end)?.succ_opt();
        } else {
            let day = cut.with_day(18).ok_or("Invalid month")?;
            let current = crate::schedule::effective_day(day, true)?;
            let last = if current > cut {
                crate::schedule::effective_day(
                    day.checked_sub_months(Months::new(1))
                        .ok_or("Invalid month")?,
                    true,
                )?
            } else {
                current
            };
            start = Some(last);
            next = Some(date(
                payday::next_payday(&cut.to_string())?
                    .as_str()
                    .ok_or("Invalid payday")?,
            )?);
        }
    }
    let mut start = start.ok_or("Choose a cycle start")?;
    let next = next.ok_or("Choose a next payday")?;
    if let Some(boundary) = previous.filter(|d| *d > start) {
        start = boundary;
        basis = "estimate";
    }
    Ok((start, next, basis))
}

fn name_key(s: &str) -> String {
    s.split(|c: char| !c.is_alphanumeric())
        .filter(|v| !v.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
        .to_lowercase()
}
fn add(total: &mut i64, amount: i64) -> Result<()> {
    *total = total.checked_add(amount).ok_or("Bill check overflow")?;
    Ok(())
}
fn amount(row: &Value) -> Result<i64> {
    Ok(get_i(row, "cents")?.checked_neg().ok_or("Invalid debit")?)
}

// An OFX available balance can include a pending hold. Keep the posted
// calculation intact and show a second figure only for the same bank snapshot.
fn available_balance(
    c: &Connection,
    id: i64,
    as_of: &str,
    cash: i64,
    bank: &Value,
) -> Result<Option<i64>> {
    if bank["date"] != as_of
        || bank["cents"] != cash
        || bank["difference_cents"] != 0
        || !exists(c, "statement_files")?
    {
        return Ok(None);
    }
    // Select the latest dated batch before checking for a retained file.
    // Never fall back to an older same-day statement with different holds.
    let body: Option<String> = c
        .query_row(
            "SELECT f.body FROM statement_files f WHERE f.batch_id=(
                SELECT s.batch_id FROM statement_sources s JOIN import_batches b ON s.batch_id=b.id
                WHERE b.account_id=?1 AND s.bank_date=?2 AND s.bank_cents IS NOT NULL
                ORDER BY b.id DESC LIMIT 1)",
            params![id, as_of],
            |r| r.get(0),
        )
        .optional()?;
    Ok(body.as_deref().and_then(|raw| {
        if raw.matches("<AVAILBAL>").count() != 1 || raw.matches("<LEDGERBAL>").count() != 1 {
            return None;
        }
        let (_, tail) = raw.split_once("<AVAILBAL>")?;
        let (block, _) = tail.split_once("</AVAILBAL>")?;
        if block.matches("<BALAMT>").count() != 1 || block.matches("<DTASOF>").count() != 1 {
            return None;
        }
        let stamp = crate::ofx_tag(block, "DTASOF")?;
        if stamp.get(..8)? != as_of.replace('-', "") {
            return None;
        }
        // A larger figure may include an overdraft or an uncleared credit.
        let available = crate::cents(&crate::ofx_tag(block, "BALAMT")?).ok()?;
        (available < cash).then_some(available)
    }))
}

/// One hold can appear in an available balance, a screenshot and a bill.
/// Reserve it only once. Withhold a margin when we cannot tell what overlaps.
pub(crate) struct BankHolds {
    pub available: Option<i64>,
    pub screen: Value,
    pub held: i64,
    pub review: bool,
}
pub(crate) fn bank_holds(c:&Connection,id:i64,day:&str,cash:i64,fresh:&Value,bills:&[Value])->Result<BankHolds>{
    let available=available_balance(c,id,day,cash,&fresh["bank"])?;
    let gap=cash.checked_sub(available.unwrap_or(cash)).ok_or("Hold overflow")?;
    let screen=crate::assistant::screen::holds(c,id,day)?;
    let pending=screen["pending_cents"].as_i64().unwrap_or(0);
    let mut review=screen["review"]==true || (gap>0 && pending>0 && gap!=pending);
    if gap>0 || pending>0 {
        for row in bills {
            let Some(amount)=row["planned"].as_i64().or_else(||row["cents"].as_i64().and_then(i64::checked_neg)) else{continue};
            if amount<=0 {continue;}
            let name=name_key(row["name"].as_str().unwrap_or(""));
            review|=gap==amount || screen["active"].as_array().is_some_and(|items|items.iter().any(|h|
                h["cents"].as_i64().and_then(i64::checked_neg)==Some(amount)
                || !name.is_empty()&&name==name_key(h["payee"].as_str().unwrap_or(""))));
        }
    }
    Ok(BankHolds{available,screen,held:gap.max(pending),review})
}

// Unsettled bills in a tracked cycle still need funding when their due
// date is at or behind the cutoff. Carry the reserve to the first forecast
// day, never post it. A suggested debit has already reduced the opening.
pub(crate) fn align_projection(
    c: &Connection, id: i64, cut: NaiveDate, from: NaiveDate, end: NaiveDate,
    items: &mut Vec<crate::budget::Item>,
) -> Result<Option<String>> {
    let tomorrow = cut.succ_opt().ok_or("Invalid cutoff")?;
    if end < tomorrow || !c.query_row(
        "SELECT EXISTS(SELECT 1 FROM accounts WHERE id=?1 AND kind IN ('Cash','Everyday','Savings')
          AND opening_date<=?2 AND (EXISTS(SELECT 1 FROM planned WHERE account_id=?1 AND cents<0)
          OR EXISTS(SELECT 1 FROM schedules WHERE account_id=?1 AND cents<0)))",
        params![id,cut.to_string()],|r|r.get::<_,bool>(0))? {
        return Ok(None);
    }
    let tracked = saved_dates(c,id)?.filter(|(a,_)|*a<=cut).map(|(a,_)|a);
    let view = read(c,id,&cut.to_string())?;
    for row in view["open"].as_array().ok_or("Missing open bills")? {
        let due = get_str(row,"due")?;
        let day = date(due)?;
        let source = get_str(&row["key"],"source")?;
        let key = get_i(&row["key"],"bill_id")?;
        let status = get_str(row,"status")?;
        // When cash planner applies "next workday", a nominal past date
        // can already be in the projection under its original identity.
        let shifted=from<tomorrow && day>=from && day<=cut && crate::cashflow::nz::adjust(day,1)?>cut;
        let carry = !shifted && from<=tomorrow && day<=cut && (status=="seen"
            || tracked.is_some_and(|a|day>=a) || day==cut) && matches!(status,"due"|"seen");
        if carry || status=="suggested" {
            items.retain(|i|!(i.source==source && i.bill_id==key && i.event.date==due));
        }
        if carry {
            items.push(crate::budget::Item {
                source:format!("reserve_{source}"), account:id, bill_id:key, entry_id:None,
                category:get_str(row,"category")?.to_string(), flow:"Expense".into(),
                event:crate::Event{date:tomorrow.to_string(),
                    name:format!("Reserved · {} (due {due})",get_str(row,"name")?),
                    cents:-get_i(row,"reserve")?},
            });
        }
    }
    Ok(Some(get_str(&view,"status")?.to_owned()))
}

pub fn read(c: &Connection, id: i64, as_of: &str) -> Result<Value> {
    let cut = date(as_of)?;
    let cash = payday::posted_cash(c, id, as_of)?;
    let (account, opened): (String, String) = c.query_row(
        "SELECT name,opening_date FROM accounts WHERE id=?1",
        [id],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    let fresh = payday::freshness(c, id, as_of)?;
    let evidence = fresh["evidence_date"].as_str().unwrap_or(&opened);
    let (start, next, basis) = period(c, id, cut)?;
    let end = next.pred_opt().ok_or("Invalid next payday")?;
    let notes = exists(c, "bill_check_notes")?;
    let mut open = Vec::new();
    let mut paid = Vec::new();
    let mut uses = HashMap::<i64, usize>::new();
    let mut paid_total = 0;
    let mut cursor = date(&opened)?;
    // Open bills follow due dates, paid bills follow posting dates. A confirmed
    // early debit can belong to this cycle even if it was due after payday.
    let last_early_due: Option<String> = c.query_row(
        "SELECT MAX(b.due) FROM bill_review b JOIN entries e ON b.entry_id=e.id
         WHERE b.account_id=?1 AND e.account_id=?1 AND b.due>=?2 AND e.date BETWEEN ?3 AND ?4",
        params![id, next.to_string(), start.to_string(), as_of],
        |r| r.get(0),
    )?;
    let through = last_early_due
        .as_deref()
        .map(date)
        .transpose()?
        .unwrap_or(end);
    // Include unresolved arrears even if the previous payday has passed.
    let mut bills = Vec::new();
    while cursor <= through {
        let last = through.min(cursor.checked_add_days(Days::new(3659)).unwrap_or(through));
        bills.extend(bill_review::occurrences(c, id, cursor, last)?);
        cursor = last.succ_opt().ok_or("Date overflow")?;
    }
    let mut candidates = c.prepare(
        "SELECT e.id,e.date,e.payee,e.cents,e.category,
        EXISTS(SELECT 1 FROM statement_source_rows s WHERE s.entry_id=e.id),e.kind,
        e.transfer_ref IS NULL AND NOT EXISTS(SELECT 1 FROM entry_splits s WHERE s.entry_id=e.id)
        FROM entries e WHERE e.account_id=?1 AND e.cents<0 AND e.date<=?2
        AND e.date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days')
        AND NOT EXISTS(SELECT 1 FROM bill_review b WHERE b.entry_id=e.id)
        ORDER BY ABS(julianday(e.date)-julianday(?3)),e.id",
    )?;
    for bill in bills {
        if bill["status"] == "Skipped" || get_i(&bill, "cents")? >= 0 {
            continue;
        }
        let due = get_str(&bill, "date")?;
        let day = date(due)?;
        if day > end && bill["posted"].as_str().is_none_or(|d| d > as_of) {
            continue;
        }
        let key = json!({"date":due,"source":bill["source"],"bill_id":bill["bill_id"]});
        let mut row = json!({"key":key,"name":bill["name"],"due":due,"planned":amount(&bill)?,
            "category":bill["category"],"overdue":day<cut,"carried":day<start,"entry_id":null,"seen_on":null,"dismissed":false,
            "choices":[],"reserve":amount(&bill)?,"status":"due"});
        if let Some(entry) = bill["entry_id"].as_i64() {
            let posted = date(get_str(&bill, "posted")?)?;
            let actual: i64 = c.query_row(
                "SELECT cents FROM entries WHERE id=?1 AND account_id=?2",
                params![entry, id],
                |r| r.get(0),
            )?;
            let actual = actual
                .checked_neg()
                .filter(|n| *n > 0)
                .ok_or("Check the linked debit")?;
            row["actual"] = json!(actual);
            row["entry_id"] = json!(entry);
            row["posted"] = bill["posted"].clone();
            row["payee"] = bill["payee"].clone();
            if posted <= cut {
                if posted >= start {
                    row["status"] = json!("paid");
                    row["reserve"] = json!(0);
                    add(&mut paid_total, actual)?;
                    paid.push(row);
                }
            } else {
                row["status"] = json!("later_posting");
                row["reserve"] = json!(actual);
                open.push(row);
            }
            continue;
        }
        let mut ignored: Vec<i64> = vec![];
        if notes {
            let note:Option<(Option<String>,String)>=c.query_row(
                "SELECT seen,ignored FROM bill_check_notes WHERE account_id=?1 AND source=?2 AND bill_id=?3 AND due=?4 AND name=?5 AND cents=?6",
                params![id,get_str(&bill,"source")?,get_i(&bill,"bill_id")?,due,get_str(&bill,"name")?,get_i(&bill,"cents")?],
                |r|Ok((r.get(0)?,r.get(1)?))).optional()?;
            if let Some((seen, skip)) = note {
                ignored = serde_json::from_str(&skip)?;
                row["dismissed"] = json!(!ignored.is_empty());
                if let Some(seen) = seen.filter(|s| s.as_str() <= as_of) {
                    row["seen_on"] = json!(seen);
                    row["status"] = json!("seen");
                }
            }
        }
        let name = name_key(get_str(&bill, "name")?);
        let mut query = candidates.query(params![id, as_of, due])?;
        let mut choices = Vec::new();
        while let Some(r) = query.next()? {
            let entry: i64 = r.get(0)?;
            if ignored.contains(&entry) {
                continue;
            }
            let when: String = r.get(1)?;
            let gap = (day - date(&when)?).num_days().abs();
            let payee: String = r.get(2)?;
            let bank_name = name_key(&payee);
            let value: i64 = r.get(3)?;
            let category: String = r.get(4)?;
            let imported = r.get::<_, bool>(5)?;
            let changed = value != get_i(&bill, "cents")?;
            let exact = !name.is_empty() && name == bank_name;
            let similar = exact
                || (!name.is_empty()
                    && !bank_name.is_empty()
                    && (name.contains(&bank_name) || bank_name.contains(&name)));
            if !(similar && gap <= 7 || !changed && (gap <= 3 || exact && gap <= 14)) {
                continue;
            }
            // Never broaden the existing variable-amount approval rules.
            let allowed = !changed
                || (imported
                    && gap <= 7
                    && r.get::<_, String>(6)? == "classified"
                    && r.get::<_, bool>(7)?
                    && payee
                        .trim()
                        .eq_ignore_ascii_case(get_str(&bill, "name")?.trim())
                    && category.eq_ignore_ascii_case(get_str(&bill, "category")?)
                    && !matches!(category.as_str(), "Uncategorised" | "Transfer" | ""));
            *uses.entry(entry).or_default() += 1;
            choices.push(json!({"id":entry,"date":when,"payee":payee,"amount":value.checked_neg().ok_or("Invalid amount")?,
                "changed":changed,"imported":imported,"allowed":allowed,"clear":exact&&gap<=7&&imported&&!changed}));
        }
        row["choices"] = json!(choices);
        open.push(row);
    }
    let mut reserved = 0;
    let mut provisional = false;
    let mut unresolved = false;
    for row in &mut open {
        let choices = row["choices"].as_array().ok_or("Missing bill choices")?;
        if let [item] = choices.as_slice()
            && item["clear"] == true
            && uses[&get_i(item, "id")?] == 1
        {
            // This debit already reduces posted cash. No link until explicit confirmation.
            provisional = true;
            row["status"] = json!("suggested");
            row["reserve"] = json!(0);
        } else if !choices.is_empty() {
            unresolved = true;
            row["status"] = json!("review");
            row["reserve"] = Value::Null;
        }
        if let Some(n) = row["reserve"].as_i64() {
            add(&mut reserved, n)?;
        }
    }
    let after = cash.checked_sub(reserved).ok_or("Bill total overflow")?;
    let mut result = json!({"account_id":id,"account":account,"as_of":as_of,"balance_date":evidence,"freshness":fresh,
        "start":start,"next_payday":next,"basis":basis,"balance":cash,"reserved":(!unresolved).then_some(reserved),
        "cash_after_bills":(!unresolved).then_some(after),"status":if unresolved{"review"}else if provisional{"provisional"}else{"calculated"},
        "paid_total":paid_total,"paid":paid,"open":open,"revision":assistant::revision(c,id)?});
    let holds=bank_holds(c,id,as_of,cash,&fresh,&open)?;
    if let Some(available)=holds.available {
        result["available_balance"]=json!(available);
        if !holds.review && open.iter().all(|row|row["status"]=="due"){
            result["available_after_bills"]=json!(available.checked_sub(reserved).ok_or("Available balance overflow")?);
        }
    }
    if !holds.screen.is_null(){
        let uncertain=holds.review || (holds.held>0 && unresolved);
        if holds.screen["current"]==true{
            result["balance_date"]=holds.screen["as_of"].clone();
        }
        if holds.held>0 {
            result["after_pending"]=if uncertain{Value::Null}else{json!(after.checked_sub(holds.held).ok_or("Pending balance overflow")?)};
        }
        result["pending_review"]=json!(uncertain);
        result["screen"]=holds.screen;
    }
    result["stamp"] = json!(format!(
        "{:x}",
        Sha256::digest(serde_json::to_vec(&result)?)
    ));
    Ok(result)
}

pub fn update(c: &Connection, id: i64, change: Update) -> Result<Value> {
    if !change.approve || c.is_autocommit() {
        return Err("Explicit approval is required.".into());
    }
    let view = read(c, id, &change.as_of)?;
    if view["stamp"] != change.stamp {
        return Err("The bill check changed. Refresh Home before trying again.".into());
    }
    // A direct confirmation only writes the existing occurrence link.
    // Do not create empty date/note tables for a file that has never used
    // either. Existing notes still need the normal clearing trigger.
    if !matches!(change.decision, Decision::Confirm { .. }) || exists(c, "bill_check_notes")? {
        install(c)?;
    }
    match change.decision {
        Decision::Dates { start, next } => {
            let (a, b, cut) = (date(&start)?, date(&next)?, date(&change.as_of)?);
            if a > cut || b <= cut || (b - a).num_days() > 366 {
                return Err(
                    "The cycle must include today and end on a later payday within one year."
                        .into(),
                );
            }
            c.execute(
                "INSERT OR REPLACE INTO bill_check_dates VALUES(?1,?2,?3)",
                params![id, start, next],
            )?;
        }
        Decision::Automatic => {
            c.execute("DELETE FROM bill_check_dates WHERE account_id=?1", [id])?;
        }
        decision => {
            let k = match &decision {
                Decision::Seen { key }
                | Decision::Dismiss { key }
                | Decision::Undo { key }
                | Decision::Confirm { key, .. } => key,
                _ => unreachable!(),
            };
            let key = json!(k);
            let row = ["open", "paid"]
                .iter()
                .flat_map(|s| view[*s].as_array().into_iter().flatten())
                .find(|r| r["key"] == key)
                .ok_or("This bill is no longer in the cycle.")?;
            let source = get_str(&key, "source")?;
            let bill_id = get_i(&key, "bill_id")?;
            let due = get_str(&key, "date")?;
            match decision {
                Decision::Undo { .. } => {
                    let n = if let Some(entry) = row["entry_id"].as_i64() {
                        c.execute("DELETE FROM bill_review WHERE account_id=?1 AND source=?2 AND bill_id=?3 AND due=?4 AND entry_id=?5",params![id,source,bill_id,due,entry])?
                    } else {
                        c.execute("DELETE FROM bill_check_notes WHERE account_id=?1 AND source=?2 AND bill_id=?3 AND due=?4",params![id,source,bill_id,due])?
                    };
                    if n != 1 {
                        return Err("No current decision to undo.".into());
                    }
                }
                Decision::Confirm {
                    key,
                    entry_id,
                    accept_change,
                } => {
                    if !row["choices"]
                        .as_array()
                        .unwrap()
                        .iter()
                        .any(|r| r["id"] == entry_id && r["allowed"] == true)
                    {
                        return Err("Choose a current debit for this bill.".into());
                    }
                    let review = bill_posting::inspect(c, id, key)?;
                    bill_posting::confirm(c, id, review, entry_id, true, accept_change)?;
                }
                Decision::Seen { .. } | Decision::Dismiss { .. } => {
                    let seen = matches!(decision, Decision::Seen { .. });
                    if (seen && row["status"] != "due")
                        || (!seen && row["choices"].as_array().unwrap().is_empty())
                    {
                        return Err("Review the existing posting first.".into());
                    }
                    let ignored:Option<String>=c.query_row("SELECT ignored FROM bill_check_notes WHERE account_id=?1 AND source=?2 AND bill_id=?3 AND due=?4 AND name=?5 AND cents=?6",
                        params![id,source,bill_id,due,get_str(row,"name")?,-get_i(row,"planned")?],|r|r.get(0)).optional()?;
                    let mut ids: Vec<i64> =
                        serde_json::from_str(ignored.as_deref().unwrap_or("[]"))?;
                    for candidate in row["choices"].as_array().unwrap() {
                        ids.push(get_i(candidate, "id")?);
                    }
                    let marked = if seen {
                        Some(change.as_of.as_str())
                    } else {
                        row["seen_on"].as_str()
                    };
                    c.execute(
                        "INSERT OR REPLACE INTO bill_check_notes VALUES(?1,?2,?3,?4,?5,?6,?7,?8)",
                        params![
                            id,
                            source,
                            bill_id,
                            due,
                            get_str(row, "name")?,
                            -get_i(row, "planned")?,
                            marked,
                            serde_json::to_string(&ids)?
                        ],
                    )?;
                }
                _ => unreachable!(),
            }
        }
    }
    read(c, id, &change.as_of)
}
