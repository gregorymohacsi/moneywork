use crate::{Result, budget, cents, date};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

/// Default household pay date. Use the nominal month for each iteration,
/// so moving a Sunday to Friday cannot shift the following month's payday.
pub fn next_payday(cut: &str) -> Result<Value> {
    use chrono::{Datelike, Months};
    let after = date(cut)?;
    let mut nominal = after.with_day(18).ok_or("Invalid payday")?;
    let mut day = crate::schedule::effective_day(nominal, true)?;
    if day <= after {
        nominal = nominal
            .checked_add_months(Months::new(1))
            .ok_or("Date overflow")?;
        day = crate::schedule::effective_day(nominal, true)?;
    }
    Ok(json!(day))
}

pub(crate) fn spendable(low: i64, floor: i64, holds: i64) -> Result<i64> {
    low.checked_sub(holds)
        .and_then(|n| n.checked_sub(floor))
        .ok_or_else(|| "Daily headroom overflow".into())
}

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS import_batches(id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL REFERENCES accounts(id),imported_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,first_date TEXT NOT NULL,last_date TEXT NOT NULL,entry_count INTEGER NOT NULL);")?;
    Ok(())
}
pub(crate) fn posted_cash(c: &Connection, account: i64, as_of: &str) -> Result<i64> {
    let cut = date(as_of)?;
    let (kind, opened): (String, String) = c.query_row(
        "SELECT kind,opening_date FROM accounts WHERE id=?1",
        [account],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    if !matches!(kind.as_str(), "Cash" | "Everyday" | "Savings") || date(&opened)? > cut {
        return Err("Select a cash account open on the cutoff date.".into());
    }
    crate::ledger::balance(c, account, as_of)
}

pub fn record_import<'a>(
    c: &Connection,
    account: i64,
    dates: impl Iterator<Item = &'a str>,
) -> Result<()> {
    let mut dates = dates.peekable();
    let Some(&first) = dates.peek() else {
        return Ok(());
    };
    let mut min = first;
    let mut max = first;
    let mut count = 0i64;
    for day in dates {
        min = min.min(day);
        max = max.max(day);
        count += 1;
    }
    c.execute("INSERT INTO import_batches(account_id,first_date,last_date,entry_count) VALUES(?1,?2,?3,?4)",params![account,min,max,count])?;
    Ok(())
}
pub(crate) fn activity_through(
    c: &Connection,
    account: i64,
    as_of: &str,
) -> Result<(Option<String>, Option<String>)> {
    Ok(c.query_row(
        "SELECT (SELECT max(date) FROM entries WHERE account_id=?1 AND date<=?2),
                (SELECT max(end) FROM statements WHERE account_id=?1 AND end<=?2)",
        params![account, as_of],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?)
}

pub fn freshness(c: &Connection, account: i64, as_of: &str) -> Result<Value> {
    use rusqlite::OptionalExtension;
    const FRESHNESS_DAYS: i64 = 31;
    let cutoff = date(as_of)?;
    let (last, statement) = activity_through(c, account, as_of)?;
    let batch=c.query_row("SELECT imported_utc,first_date,last_date,entry_count FROM import_batches WHERE account_id=?1 ORDER BY id DESC LIMIT 1",[account],|r|Ok(json!({"utc":r.get::<_,String>(0)?,"first_date":r.get::<_,String>(1)?,"last_date":r.get::<_,String>(2)?,"count":r.get::<_,i64>(3)?}))).optional()?;
    let seen = last.as_deref().max(statement.as_deref());
    let age = seen
        .map(|v| date(v).map(|d| cutoff.signed_duration_since(d).num_days()))
        .transpose()?;
    let fresh = match age {
        None => "no_dated_activity",
        Some(n) if n > FRESHNESS_DAYS => "stale",
        _ if statement.as_deref() == Some(as_of) => "reconciled_through_cutoff",
        _ => "partial_coverage",
    };
    Ok(
        json!({"latest_posting":last,"reconciled_through":statement,"last_import":batch,
        "evidence_date":seen,"bank":crate::inbox::bank_through(c,account,as_of)?,
        "status":fresh,"stale_after_days":FRESHNESS_DAYS,"age_days":age}),
    )
}
// The monthly card and payday interval share the same evidence gates. A
// projection is a daily close, distinct from a spendable margin.
pub(crate) fn projection_status(
    fresh: &Value,
    later: i64,
    has_days: bool,
    active: bool,
) -> &'static str {
    match () {
        _ if fresh["status"] == "stale" => "stale_ledger",
        _ if fresh["status"] == "no_dated_activity" => "no_dated_activity",
        _ if fresh["bank"]["after_export"].is_object() => "awaiting_statement",
        _ if !fresh["bank"].is_null() && fresh["bank"]["difference_cents"] != 0 => "bank_mismatch",
        _ if later > 0 => "review_later_postings",
        _ if !has_days => "no_intervening_day",
        _ if !active => "no_scheduled_activity",
        _ => "projected",
    }
}
pub fn estimate(
    c: &Connection,
    account: i64,
    as_of: &str,
    payday: &str,
    buffer: &str,
    variant: i64,
) -> Result<Value> {
    assess(c, account, as_of, payday, Some(buffer), variant)
}

pub(crate) fn assess(
    c: &Connection,
    account: i64,
    as_of: &str,
    payday: &str,
    buffer: Option<&str>,
    variant: i64,
) -> Result<Value> {
    with_holds(c, account, as_of, payday, buffer, variant, None)
}

pub(crate) fn with_holds(
    c: &Connection,
    account: i64,
    as_of: &str,
    payday: &str,
    buffer: Option<&str>,
    variant: i64,
    draft: Option<&[crate::reserves::Hold]>,
) -> Result<Value> {
    if account <= 0 {
        return Err("Choose a cash account.".into());
    }
    let cut = date(as_of)?;
    let pay = date(payday)?;
    let buffer = buffer.map(cents).transpose()?;
    if pay <= cut
        || pay.signed_duration_since(cut).num_days() > 3660
        || buffer.is_some_and(|n| n < 0)
    {
        return Err(
            "Choose a later payday within the forecast horizon and a nonnegative buffer.".into(),
        );
    }
    let balance = posted_cash(c, account, as_of)?;
    let later: i64 = c.query_row(
        "SELECT count(*) FROM entries WHERE account_id=?1 AND date>?2 AND date<?3 AND id NOT IN (SELECT entry_id FROM bill_review WHERE account_id=?1 AND entry_id IS NOT NULL)",
        params![account, as_of, payday],
        |r| r.get(0),
    )?;
    let from = cut.succ_opt().ok_or("Invalid date")?;
    let end = pay.pred_opt().ok_or("Invalid date")?;
    let resolved=crate::cashflow::pay::dated(c,account,cut,from,end,variant,None)?;
    let rows=resolved.items;
    let originals=resolved.moved;
    // Keep the same identities, effective dates and replacement rules as Calendar.
    // A matched transfer contributes just this account's single cash movement.
    let mut evidence = Vec::new();
    let mut scheduled = 0_i64;
    let mut matched = 0_i64;
    let mut transfers = 0_i64;
    let mut matched_bills = 0;
    let mut lookup = c.prepare_cached(
        "SELECT transfer_ref IS NOT NULL FROM entries WHERE account_id=?1 AND id=?2",
    )?;
    for row in &rows {
        let transfer = match row.entry_id {
            Some(id) => lookup.query_row(params![account, id], |r| r.get::<_, bool>(0))?,
            None => false,
        };
        if row.event.cents < 0 {
            let total = if transfer {
                &mut transfers
            } else if row.entry_id.is_some() {
                matched_bills += 1;
                &mut matched
            } else {
                &mut scheduled
            };
            *total = total
                .checked_sub(row.event.cents)
                .ok_or("Outflow overflow")?;
        }
        let mut item = json!(row);
        item["linked_transfer"] = json!(transfer);
        if let Some(due) = originals.get(&(row.source.clone(), row.bill_id, row.event.date.clone()))
        {
            item["original_date"] = json!(due);
        }
        evidence.push(item);
    }
    let changes = resolved.overlay;
    let mut extra = 0_i64;
    let mut ambiguous_change = false;
    for (id, row) in &changes {
        let mut item = json!(row);
        item["scenario"] = json!(true);
        item["scenario_event_id"] = json!(id);
        evidence.push(item);
        // A timing delta can reverse an expected credit. It is not another bill.
        // Only explicitly classified expense increases can extend the outflow budget.
        if row.event.cents < 0 {
            if row.flow == "Expense" {
                extra = extra
                    .checked_sub(row.event.cents)
                    .ok_or("Scenario overflow")?;
            } else {
                ambiguous_change = true;
            }
        }
    }
    evidence.sort_by(|a, b| a["date"].as_str().cmp(&b["date"].as_str()));
    let reserved = scheduled
        .checked_add(matched)
        .and_then(|v| v.checked_add(transfers))
        .and_then(|v| v.checked_add(extra))
        .ok_or("Outflow overflow")?;
    let fresh = freshness(c, account, as_of)?;
    let unchecked = crate::bill_review::recent_count(c, account, cut)?;
    let (pending, outstanding, register_only): (i64, i64, i64) = c.query_row(
        &format!(
            "WITH p AS ({}) SELECT count(*) FILTER (WHERE pending_review),
         count(*) FILTER (WHERE p.date<=?2 AND cleared.entry_id IS NULL),
         count(*) FILTER (WHERE pending_review AND statement_reviewed IS NULL)
         FROM p LEFT JOIN cleared ON cleared.entry_id=p.id
         WHERE p.account_id=?1 AND p.date<?3",
            crate::inbox::REVIEW_POSTINGS
        ),
        params![account, as_of, payday],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )?;
    // Model only dated movements. A quiet interval with no schedule evidence
    // cannot establish that nothing is due. Never floor a daily close at zero.
    let model_low = if evidence.is_empty() {
        Value::Null
    } else {
        let dated: Vec<_> = rows.iter().map(|i| i.event.clone()).collect();
        let overlay: Vec<_> = changes.iter().map(|(_, i)| i.event.clone()).collect();
        let days = crate::forecast(
            balance,
            &from.to_string(),
            &end.to_string(),
            &dated,
            &overlay,
        )?;
        let result = budget::low(&days, as_of, buffer.unwrap_or(0));
        json!({"date":result["low_date"],"cents":result["low"]})
    };
    let status = projection_status(&fresh, later, from <= end, !evidence.is_empty());
    let goals = crate::reserves::impact(c, account, as_of, &evidence, draft)?;
    let extra_held = goals.held - goals.offset;
    let bank=crate::bill_check::bank_holds(c,account,as_of,balance,&fresh,&evidence)?;
    let holds=extra_held.checked_add(bank.held).ok_or("Hold overflow")?;
    let margin_status = match () {
        _ if status != "projected" => status,
        _ if goals.needs_review => "review_goal_link",
        _ if bank.review => "review_bank_holds",
        _ if resolved.bill_status.as_deref()==Some("review") || resolved.income["status"]=="review" => "review_imports",
        _ if unchecked > 0 => "review_due",
        _ if pending > 0 => "review_imports",
        _ if fresh["status"] != "reconciled_through_cutoff" => "partial_coverage",
        _ if outstanding > 0 => "outstanding_postings",
        _ if rows.is_empty() => "no_scheduled_activity",
        _ if ambiguous_change => "scenario_projection_only",
        _ if reserved == 0 => "no_outflows_recorded",
        _ if buffer.is_none() => "buffer_required",
        _ => "estimate_only",
    };
    let margin = match buffer {
        Some(n) if margin_status == "estimate_only" => Some(
            balance
                .checked_sub(reserved)
                .and_then(|v| v.checked_sub(holds))
                .and_then(|v| v.checked_sub(n))
                .ok_or("Estimate overflow")?,
        ),
        _ => None,
    };
    // The older no-deposits figure is retained for saved assistant consumers.
    // Only confirmed coverage may support spendable cash. Today's cash also
    // limits an immediate withdrawal, even if tomorrow has a large receipt.
    let headroom = if let (Some(low), Some(floor)) = (model_low["cents"].as_i64(), buffer) {
        Some(spendable(low.min(balance), floor, holds)?)
    } else {
        None
    };
    let safe = headroom.filter(|_| margin_status == "estimate_only");
    let gap = margin
        .map(|n| n.min(0).checked_neg().ok_or("Gap overflow"))
        .transpose()?;
    Ok(json!({
        "account_id":account, "currency":"NZD", "scenario_id":variant, "income":resolved.income,
        "as_of":as_of, "payday":payday, "from":(from<=end).then_some(from.to_string()),
        "through":(from<=end).then_some(end.to_string()), "cash":balance, "buffer":buffer,
        "freshness":fresh, "status":status, "margin_status":margin_status,
        "unchecked_due":unchecked, "pending_review":pending, "register_review":register_only, "outstanding":outstanding, "later_entries":later,
        "scheduled_outflows":scheduled, "confirmed_bills":matched, "confirmed_bill_count":matched_bills,
        "matched_transfers":transfers, "scenario_expenses":extra, "reserved":reserved,
        "reserves_included":goals.held>0, "goal_holds_cents":goals.held, "goal_overlap_cents":goals.offset,
        "additional_goal_cents":extra_held,"bank_holds_cents":bank.held,"review_bank_holds":bank.review,"goal_holds":goals.details, "available":margin.map(|v|v.max(0)), "gap":gap,
        "projected_low":(status=="projected").then_some(&model_low),
        "unverified_negative_low":(status!="projected" && model_low["cents"].as_i64().is_some_and(|v|v<0)).then_some(&model_low),
        "daily_headroom":safe,"limit_day":if model_low["cents"].as_i64().is_some_and(|n|n>balance){json!(as_of)}else{model_low["date"].clone()},
        "events":evidence
    }))
}
#[cfg(test)]
#[path = "payday_tests.rs"]
mod tests;
