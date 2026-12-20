//! One account, one snapshot. Household plan warnings are not account debits.
use crate::{Result, bill_check, budget_check, budget_period, get_i, get_str, payday};
use rusqlite::Connection;
use serde::Deserialize;
use serde_json::{Value, json};
mod trend;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub(super) struct Scope {
    as_of: String,
    buffer: String,
    #[serde(default)]
    scenario_id: i64,
    #[serde(default)]
    plan_id: i64,
    month: Option<String>,
    anchor_day: Option<u32>,
}

fn budget_flags(c: &Connection, id: i64, s: &Scope) -> Result<Value> {
    let basis = budget_period::inspect(c, &s.as_of, s.anchor_day)?;
    let month = s.month.as_ref().unwrap_or(&basis.month);
    let request = serde_json::from_value(
        json!({"month":month,"anchor_day":basis.range.anchor_day,
        "as_of":s.as_of,"forecast_account_id":id,"plan_id":s.plan_id,"scenario_id":s.scenario_id}),
    )?;
    let report = serde_json::to_value(budget_check::read(c, request)?)?;
    let mut alerts = Vec::new();
    let mut targets = 0;
    for r in report["rows"].as_array().ok_or("Missing household rows")? {
        let target = r["target"].as_i64();
        if target.is_some() {
            targets += 1;
        }
        if let Some(t) = target {
            let over = if r["actual"].as_i64().is_some_and(|n| n > t) {
                Some("over_target")
            } else if r["projected"].as_i64().is_some_and(|n| n > t) {
                Some("over_forecast")
            } else {
                None
            };
            if let Some(reason) = over {
                alerts.push(json!({"category":r["category"],"reason":reason,"target":t,"actual":r["actual"],"projected":r["projected"]}));
            }
        } else if r["state"] == "recurring_gap" {
            alerts.push(json!({"category":r["category"],"reason":"recurring_gap"}));
        }
    }
    Ok(
        json!({"period":report["period"],"scope":"household","plan_id":s.plan_id,"targets":targets,
        "actual_status":report["actual_status"],"unclassified":report["unclassified"],"alerts":alerts}),
    )
}

fn flag(findings: &mut Vec<Value>, code: &str, note: &str, blocks: bool) {
    findings.push(json!({"code":code,"message":note,"blocks":blocks}));
}

pub(super) fn read(c: &Connection, id: i64, s: Scope) -> Result<Value> {
    let v = bill_check::read(c, id, &s.as_of)?;
    let next = get_str(&v, "next_payday")?;
    let base = payday::estimate(c, id, &s.as_of, next, &s.buffer, 0)?;
    let scenario = if s.scenario_id == 0 {
        None
    } else {
        Some(payday::estimate(
            c,
            id,
            &s.as_of,
            next,
            &s.buffer,
            s.scenario_id,
        )?)
    };
    let p = scenario.as_ref().unwrap_or(&base);
    let mut findings = vec![];
    let f = &v["freshness"];
    let screen = &v["screen"];
    if v["balance"] != p["cash"]
        || f["bank"]["difference_cents"]
            .as_i64()
            .is_some_and(|n| n != 0)
        || screen["as_of"] == s.as_of && screen["balance_cents"] != v["balance"]
    {
        let explained = v["balance"]==p["cash"] && f["bank"]["after_export"].is_object()
            && (screen["as_of"]!=s.as_of || screen["balance_cents"]==v["balance"]);
        if explained {
            flag(&mut findings, "after_export", "Later register entries explain the difference. Awaiting statement confirmation.", true);
        } else {
            flag(&mut findings, "bank_mismatch", "The bank and register disagree on the same date. Check the statement.", true);
        }
    }
    if v["status"] != "calculated" {
        flag(
            &mut findings,
            "bill_decision",
            "Confirm or dismiss possible bill payments before relying on this amount.",
            true,
        );
    } else if v["reserved"] != base["reserved"] {
        flag(
            &mut findings,
            "bill_difference",
            "Calendar and the bill list reserve different amounts. Check overdue bills and transfers.",
            true,
        );
    }
    if p["review_bank_holds"] == true
        || v["pending_review"] == true
        || !v["available_balance"].is_null() && v["available_after_bills"].is_null()
    {
        flag(
            &mut findings,
            "hold_overlap",
            "Check pending charges against the bank and open bills. A debit may already be counted.",
            true,
        );
    }
    if p["later_entries"] != 0 {
        flag(
            &mut findings,
            "later_entries",
            "The register has later entries before payday. Move the cutoff forward.",
            true,
        );
    }
    if f["status"] == "stale"
        || (v["balance_date"] != s.as_of && screen["current"] != true)
        || f["status"] == "no_dated_activity"
    {
        flag(
            &mut findings,
            "older_balance",
            "Check the dated balance or import an up-to-date statement.",
            true,
        );
    }
    if p["unchecked_due"] != 0 {
        flag(
            &mut findings,
            "unchecked",
            "Review past scheduled payments that have no confirmed posting.",
            true,
        );
    }
    if p["pending_review"] != 0 {
        flag(
            &mut findings,
            "pending_review",
            "Some register items still need review.",
            false,
        );
    }
    if f["status"] == "partial_coverage" {
        flag(
            &mut findings,
            "partial_coverage",
            "The account has not been reconciled through this date.",
            false,
        );
    }
    if matches!(
        p["margin_status"].as_str(),
        Some("review_goal_link" | "scenario_projection_only")
    ) || p["income"]["status"] == "review"
    {
        flag(
            &mut findings,
            "projection_review",
            "Check forecast changes, income matches and linked savings.",
            true,
        );
    }
    if p["reserved"] != base["reserved"] {
        flag(
            &mut findings,
            "scenario",
            "The scenario changes scheduled outflows. The bill list stays on the baseline.",
            false,
        );
    }
    let budget = budget_flags(c, id, &s)?;
    if budget["targets"] == 0 {
        flag(
            &mut findings,
            "no_targets",
            "No household targets in the selected budget period.",
            false,
        );
    }
    if budget["alerts"].as_array().is_some_and(|a| !a.is_empty()) {
        flag(
            &mut findings,
            "budget",
            "Check household categories over plan or missing a recurring target.",
            false,
        );
    }
    let spending = trend::estimate(c, id, &s.as_of, p)?;
    if spending["status"] == "insufficient_history" {
        flag(
            &mut findings,
            "history",
            "Need regular spending in at least five of the last eight weeks, including early and recent weeks.",
            true,
        );
    } else if spending["status"] == "long_horizon" {
        flag(
            &mut findings,
            "horizon",
            "Check the payday date. The spending estimate covers up to eight weeks.",
            true,
        );
    }
    if spending["sparse"].as_array().is_some_and(|a| !a.is_empty()) {
        flag(
            &mut findings,
            "irregular",
            "Infrequent spending is excluded. Check the categories below.",
            false,
        );
    }
    // No incoming payment funds spending before it lands. The available-balance
    // difference and a screen hold can describe the very same debit.
    let cash = get_i(p, "cash")?;
    let held = get_i(p, "bank_holds_cents")?;
    let goals = get_i(p, "additional_goal_cents")?;
    let floor = get_i(p, "buffer")?;
    let bills = get_i(p, "reserved")?;
    let scheduled = cash.checked_sub(bills).ok_or("Reserve overflow")?;
    let mut room = None;
    if let Some(extra) = spending["additional_cents"].as_i64() {
        let closing = scheduled.checked_sub(extra).ok_or("Forecast overflow")?;
        if let Some(last) = spending["daily"].as_array().and_then(|d| d.last())
            && last["cash_without_income_cents"] != closing
        {
            flag(
                &mut findings,
                "dated_difference",
                "Daily cash and reserved amounts disagree. Check the forecast.",
                true,
            );
        }
        if !findings.iter().any(|f| f["blocks"] == true) {
            room = Some(payday::spendable(
                closing.checked_sub(held).ok_or("Bank hold overflow")?,
                floor,
                goals,
            )?);
        }
    }
    let verified = p["margin_status"] == "estimate_only"
        && spending["sparse"].as_array().is_some_and(Vec::is_empty)
        && v["basis"] != "estimate"
        && p["income"]["status"] != "review";
    let margin = json!({"status":if room.is_none(){"review"}else if verified{"estimated"}else{"provisional"},
        "posted_cents":cash,"reserved_cents":bills,"pending_cents":held,"goals_cents":goals,
        "buffer_cents":floor,"everyday_cents":spending["additional_cents"],"room_cents":room,
        "safe_to_spend_cents":room.filter(|_|verified).map(|n|n.max(0)),
        "shortfall_cents":room.map(|n|n.min(0).checked_neg().ok_or("Shortfall overflow")).transpose()?});
    Ok(
        json!({"account_id":id,"as_of":s.as_of,"currency":crate::currency::code(c)?,"scenario_id":s.scenario_id,
        "spending":spending,"margin":margin,
        "check":v,"budget":budget,"forecast":p,"baseline_reserved":base["reserved"],"findings":findings}),
    )
}
