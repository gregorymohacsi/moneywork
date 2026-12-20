use crate::{Result, assistant, date, inbox, payday, spending};
use chrono::Datelike;
use rusqlite::{Connection, OpenFlags, OptionalExtension};
use serde::Deserialize;
use serde_json::{Value, json};
use std::io::Read;

const INPUT_LIMIT: u64 = 4096;
const EVIDENCE_LIMIT: usize = 20;
const HORIZON_DAYS: i64 = 62;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Request {
    version: u32,
    account_id: i64,
    action: Question,
}

#[derive(Deserialize)]
#[serde(tag = "type", rename_all = "snake_case", deny_unknown_fields)]
enum Question {
    WeeklyReview {
        as_of: String,
    },
    Brief {
        as_of: String,
        payday: Option<String>,
        buffer: Option<String>,
        #[serde(default)]
        scenario_id: i64,
        category: String,
    },
}

fn label(value: &str) -> String {
    value.chars().take(120).collect()
}

// The trusted launcher chooses the file and scope. Nothing in stdin selects a file or grants a permission.
pub fn run(mut args: impl Iterator<Item = String>, input: impl Read) -> Result<Value> {
    let usage = "Use --pilot FILE POSITIVE_ACCOUNT_ID [--household-category EXACT_CATEGORY].";
    let path = args.next().ok_or(usage)?;
    let allowed: i64 = args.next().ok_or(usage)?.parse().map_err(|_| usage)?;
    let grant = match args.next().as_deref() {
        None => None,
        Some("--household-category") => Some(args.next().ok_or(usage)?),
        _ => return Err(usage.into()),
    };
    if allowed <= 0 || args.next().is_some() {
        return Err(usage.into());
    }
    let mut bytes = Vec::new();
    input.take(INPUT_LIMIT + 1).read_to_end(&mut bytes)?;
    if bytes.len() as u64 > INPUT_LIMIT {
        return Err("Pilot request exceeds 4096 bytes.".into());
    }
    let req: Request = serde_json::from_slice(&bytes)?;
    if req.version != 1 {
        return Err("Unsupported pilot version.".into());
    }
    if req.account_id != allowed {
        return Err("Requested account is outside the pilot scope.".into());
    }
    let (as_of, payday, buffer, scenario_id, category) = match req.action {
        Question::WeeklyReview { as_of } => {
            let mut c = open_local(&path)?;
            let tx = c.transaction()?;
            let review = crate::weekly_review::read(&tx, allowed, &as_of)?
                .limit_evidence(EVIDENCE_LIMIT, label);
            return Ok(json!({"type":"weekly_review","review":review}));
        }
        Question::Brief {
            as_of,
            payday,
            buffer,
            scenario_id,
            category,
        } => (as_of, payday, buffer, scenario_id, category),
    };
    let category = category.trim();
    if category.is_empty() || category.chars().count() > 120 {
        return Err("Choose one exact category of 1–120 characters.".into());
    }
    if grant
        .as_ref()
        .is_some_and(|g| !g.eq_ignore_ascii_case(category))
    {
        return Err("Requested category is outside the grant.".into());
    }
    let cutoff = date(&as_of)?;
    if let Some(p) = &payday {
        let days = date(p)?.signed_duration_since(cutoff).num_days();
        if !(1..=HORIZON_DAYS).contains(&days) {
            return Err("Payday must be 1–62 days after the cutoff.".into());
        }
    }
    let mut c = open_local(&path)?;
    let tx = c.transaction()?;
    let (name, kind, opened): (String, String, String) = tx
        .query_row(
            "SELECT name,kind,opening_date FROM accounts WHERE id=?1",
            [allowed],
            |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
        )
        .optional()?
        .ok_or("Selected pilot account is unavailable.")?;
    let cash_account =
        matches!(kind.as_str(), "Cash" | "Everyday" | "Savings") && date(&opened)? <= cutoff;
    let (cash, dates) = match (cash_account, payday.as_deref()) {
        (true, Some(end)) => {
            let mut estimate =
                payday::assess(&tx, allowed, &as_of, end, buffer.as_deref(), scenario_id)?;
            (cash_before_payday(&estimate)?, estimate["freshness"].take())
        }
        _ => {
            let reason = if cash_account {
                "payday_required"
            } else {
                "requires_cash_account_open_at_cutoff"
            };
            (
                json!({"status":reason,"margin_status":reason,"projected_low":null,
               "estimated_margin_cents":null,"gap_cents":null,"reserves_included":false}),
                payday::freshness(&tx, allowed, &as_of)?,
            )
        }
    };
    let fresh = dates["status"].as_str().ok_or("Missing activity status")?;
    let month = cutoff.with_day(1).unwrap().to_string();
    let spend = category_answer(&tx, allowed, &month, &as_of, category, grant.is_some())?;
    let review = inbox::list(&tx, allowed)?;
    Ok(
        json!({"currency":crate::currency::code(&tx)?,"money_unit":"integer_cents","account_id":allowed,"account_name":label(&name),"as_of":as_of,
        "freshness":{"evidence_date":dates["evidence_date"],"status":fresh,"stale_after_days":dates["stale_after_days"],"age_days":dates["age_days"],"opening_date":opened,
            "last_posting_through_cutoff":dates["latest_posting"],"reconciled_through_cutoff":dates["reconciled_through"],"bank_through_cutoff":dates["bank"],"current_file_latest_import":dates["last_import"]},
        "cash_before_payday":cash,"category_spending":spend,
        "statement_review":{"basis":"current_file","latest_reconciliation":review["last_reconciliation"],"pending_statement_rows":review["pending"],"batches_without_row_history":review["batches"].as_array().map(|b|b.iter().filter(|row|row["source_rows"].is_null()).count()),
            "unlinked_unreviewed_entries":review["unlinked_unreviewed"]}}),
    )
}

fn open_local(path: &str) -> Result<Connection> {
    if path.starts_with(r"\\")
        || path.starts_with("//")
        || path.to_ascii_lowercase().starts_with("file:")
    {
        return Err("Select a local money file.".into());
    }
    let c = assistant::open_existing(path, OpenFlags::SQLITE_OPEN_READ_ONLY)?;
    c.execute_batch("PRAGMA query_only=ON")?;
    Ok(c)
}

fn cash_before_payday(estimate: &Value) -> Result<Value> {
    let scenario_id = crate::get_i(estimate, "scenario_id")?;
    let events = estimate["events"]
        .as_array()
        .ok_or("Invalid payday evidence.")?;
    let evidence: Vec<_> = events
        .iter()
        .take(EVIDENCE_LIMIT)
        .map(|p| {
            json!({"date":p["date"],"name":label(p["name"].as_str().unwrap_or("")),
        "cents":p["cents"],"source":p["source"],"bill_id":p["bill_id"],"entry_id":p["entry_id"],
        "linked_transfer":p["linked_transfer"],"scenario_event_id":p["scenario_event_id"]})
        })
        .collect();
    Ok(
        json!({"status":estimate["status"],"posted_close_cents":estimate["cash"],"from":estimate["from"],"through":estimate["through"],"payday_exclusive":estimate["payday"],
        "payday_source":"caller_supplied","model":if scenario_id==0{"baseline_daily_closing"}else{"scenario_daily_closing"},"scenario_id":scenario_id,
        "projected_low":estimate["projected_low"], "unverified_negative_low":estimate["unverified_negative_low"],
        "margin_status":estimate["margin_status"],"estimated_margin_cents":estimate["available"],"gap_cents":estimate["gap"],
        "buffer_cents":estimate["buffer"],"reserves_included":estimate["reserves_included"],
        "goal_holds_cents":estimate["goal_holds_cents"],"goal_overlap_cents":estimate["goal_overlap_cents"],
        "additional_goal_cents":estimate["additional_goal_cents"],
        "scheduled_outflows_cents":estimate["scheduled_outflows"],"confirmed_bills_cents":estimate["confirmed_bills"],"confirmed_bill_count":estimate["confirmed_bill_count"],
        "matched_transfers_cents":estimate["matched_transfers"],"scenario_expenses_cents":estimate["scenario_expenses"],
        "pending_before_payday":estimate["pending_review"],"outstanding_at_cutoff":estimate["outstanding"],
        "unmatched_later_postings":estimate["later_entries"],
        "unchecked_past_outflows":estimate["unchecked_due"],"event_count":events.len(),"events_truncated":events.len()>evidence.len(),"events":evidence}),
    )
}

fn category_answer(
    c: &Connection,
    account: i64,
    month: &str,
    through: &str,
    category: &str,
    household: bool,
) -> Result<Value> {
    let scope = || spending::Scope {
        from: month.into(),
        through: through.into(),
        category: Some(category.into()),
    };
    let account_report = spending::read(c, Some(account), scope(), spending::View::Spending)?;
    let postings: Vec<_> = account_report
        .categories
        .iter()
        .flat_map(|r| &r.postings)
        .collect();
    let evidence:Vec<_>=postings.iter().take(EVIDENCE_LIMIT).map(|p|json!({"entry_id":p.entry_id,"date":p.date,"payee":label(&p.payee),"signed_cents":p.cents})).collect();
    let comparison = if household {
        let report = spending::read(c, None, scope(), spending::View::HouseholdSummary)?;
        json!({"scope":"household_exact_category_aggregate","plan":"baseline","full_month_target_cents":report.planned,
            "posted_spent_cents":report.spent,"remaining_cents":report.planned.map(|n|n-report.spent)})
    } else {
        Value::Null
    };
    Ok(
        json!({"category":category,"from":month,"through":through,"account_posted_spent_cents":account_report.spent,
        "posting_share_count":postings.len(),"postings_truncated":postings.len()>evidence.len(),"account_postings":evidence,
        "household_budget_status":if !household {"scope_not_granted"} else if comparison["full_month_target_cents"].is_null() {"target_unset"} else {"available"}, "household_budget":comparison}),
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn low_uses_daily_closes_and_withholds_conflicting_future_postings() {
        let mut c = crate::db(":memory:").unwrap();
        let id =
            crate::account(&c, "Fictional checking", "Everyday", "2027-01-01", 100000).unwrap();
        for (day, name, amount) in [
            ("2027-01-31", "Fictional rent", "-600"),
            ("2027-01-31", "Fictional refund", "550"),
            ("2027-02-01", "Fictional school", "-200"),
            ("2027-02-02", "Fictional salary", "2000"),
        ] {
            crate::dispatch(
                &mut c,
                json!({"command":"add_plan","id":id,"date":day,"name":name,"amount":amount}),
            )
            .unwrap();
        }
        crate::dispatch(&mut c,json!({"command":"finish_statement","id":id,"start":"2027-01-01","end":"2027-01-29","opening":"1000","closing":"1000","cleared":[]})).unwrap();
        let run = |c: &Connection| {
            cash_before_payday(&payday::assess(c, id, "2027-01-30", "2027-02-02", None, 0).unwrap())
                .unwrap()
        };
        let answer = run(&c);
        assert_eq!(answer["margin_status"], "partial_coverage");
        assert!(answer["estimated_margin_cents"].is_null());
        assert_eq!(answer["event_count"], 3);
        assert_eq!(
            answer["projected_low"],
            json!({"date":"2027-02-01","cents":75000})
        );
        crate::dispatch(&mut c,json!({"command":"add_entry","id":id,"date":"2027-01-31","payee":"Fictional unreviewed","category":"Other","amount":"-4"})).unwrap();
        let blocked = run(&c);
        assert_eq!(blocked["status"], "review_later_postings");
        assert!(blocked["projected_low"].is_null());
    }
    #[test]
    fn evidence_limit_does_not_truncate_spending_and_missing_target_stays_unset() {
        let mut c = crate::db(":memory:").unwrap();
        let id = crate::account(&c, "Fictional wallet", "Cash", "2027-01-01", 20000).unwrap();
        for i in 0..23 {
            crate::dispatch(&mut c,json!({"command":"add_entry","id":id,"date":"2027-01-02","payee":format!("Fictional {i}"),"category":"Books","amount":"-1.01"})).unwrap();
        }
        let result = category_answer(&c, id, "2027-01-01", "2027-01-05", "Books", true).unwrap();
        assert_eq!(result["posting_share_count"], 23);
        assert_eq!(result["account_postings"].as_array().unwrap().len(), 20);
        assert_eq!(result["postings_truncated"], true);
        assert_eq!(result["account_posted_spent_cents"], 2323);
        assert_eq!(result["household_budget_status"], "target_unset");
        assert!(result["household_budget"]["remaining_cents"].is_null());
    }
}
