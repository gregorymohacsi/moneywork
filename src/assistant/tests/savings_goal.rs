use super::call;
use crate::{account, db, dispatch, schedule};
use rusqlite::Connection;
use serde_json::{Value, json};

fn base() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Fictional everyday", "Everyday", "2026-12-01", 80000).unwrap();
    account(&c, "Second wallet", "Savings", "2026-12-01", 1000).unwrap();
    account(&c, "Card", "Credit card", "2026-12-01", 0).unwrap();
    for (id, name, amount) in [
        (1, "Pay", "2000"),
        (1, "Service", "-300"),
        (2, "Other pay", "710"),
    ] {
        schedule::command(
            &c,
            &json!({"command":"save_schedule","id":id,"name":name,"start":"2027-01-18",
            "amount":amount,"frequency":"monthly_previous_weekday"}),
        )
        .unwrap();
    }
    c
}
fn goal() -> Value {
    json!({"type":"savings_goal","name":"WOF and service","as_of":"2027-01-17","due":"2027-04-16",
        "target":"300.00","earmarked":"0","schedule_id":1})
}
fn preview(c: &mut Connection, q: Value) -> Value {
    call(c, 1, q).unwrap()["goal"].take()
}

#[test]
fn dated_split_uses_four_effective_dates_and_never_changes_spending_room() {
    let mut c = base();
    let before = crate::payday::estimate(&c, 1, "2027-01-17", "2027-02-10", "50", 0).unwrap();
    assert_eq!(before["reserved"], 30000);
    c.execute_batch("PRAGMA query_only=ON;").unwrap();
    let a = preview(&mut c, goal());
    assert_eq!(a, preview(&mut c, goal()));
    let days = a["paydays"].as_array().unwrap();
    assert_eq!(days.len(), 4);
    for (p, day) in days
        .iter()
        .zip(["2027-01-18", "2027-02-18", "2027-03-18", "2027-04-16"])
    {
        assert_eq!(p["date"], day);
        assert_eq!(p["proposed_cents"], 7500);
    }
    assert_eq!(a["paydays"][3]["remaining_if_saved_cents"], 0);
    assert_eq!(a["still_needed_cents"], 30000);
    assert_eq!(a["status"], "underfunded");
    assert_eq!(a["planner_only"], true);
    assert_eq!(a["affects_spending_room"], false);
    assert_eq!(a["schedule"]["frequency"], "monthly_previous_weekday");
    assert_eq!(
        before,
        crate::payday::estimate(&c, 1, "2027-01-17", "2027-02-10", "50", 0).unwrap()
    );
}

#[test]
fn pennies_are_exact_and_reported_money_is_never_inferred_from_account_cash() {
    let mut c = base();
    let mut q = goal();
    for need in 1..=103 {
        q["target"] = json!("2.00");
        q["earmarked"] = json!(format!("{}.{:02}", (200 - need) / 100, (200 - need) % 100));
        let a = preview(&mut c, q.clone());
        let parts = a["paydays"].as_array().unwrap();
        let mut remaining = need;
        for (i, p) in parts.iter().enumerate() {
            let amount = p["proposed_cents"].as_i64().unwrap();
            assert_eq!(amount, need / 4 + i64::from((i as i64) < need % 4));
            remaining -= amount;
            assert_eq!(p["remaining_if_saved_cents"], remaining);
        }
        assert_eq!(remaining, 0);
    }
    q["target"] = json!("9000");
    q["earmarked"] = json!("0");
    assert_eq!(preview(&mut c, q)["exceeds_pay"], true);
}

#[test]
fn skipped_and_matched_dates_stay_out_of_the_plan() {
    let mut c = base();
    let e=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-16","payee":"Early pay","category":"Salary","amount":"2000"})).unwrap();
    for (cmd, day) in [("match_bill", "2027-01-18"), ("skip_bill", "2027-02-18")] {
        dispatch(
            &mut c,
            json!({"command":cmd,"source":"recurring","id":1,"bill_id":1,"date":day,
            "entry_id":e["id"],"name":"Pay","cents":200000}),
        )
        .unwrap();
    }
    let a = preview(&mut c, goal());
    assert_eq!(
        a["excluded"],
        json!([{"date":"2027-01-18","reason":"Matched"},{"date":"2027-02-18","reason":"Skipped"}])
    );
    assert_eq!(a["paydays"].as_array().unwrap().len(), 2);
    assert_eq!(a["paydays"][0]["date"], "2027-03-18");
    assert_eq!(a["paydays"][0]["proposed_cents"], 15000);
}

#[test]
fn cutoff_is_exclusive_and_due_inclusive_with_explicit_no_date_states() {
    let mut c = base();
    let mut q = goal();
    q["as_of"] = json!("2027-03-18");
    for (day, state) in [
        ("2027-03-17", "overdue"),
        ("2027-03-18", "due_today"),
        ("2027-04-15", "no_paydays"),
    ] {
        q["due"] = json!(day);
        let a = preview(&mut c, q.clone());
        assert_eq!(a["status"], state);
        assert_eq!(a["paydays"], json!([]));
        assert_eq!(a["still_needed_cents"], 30000);
    }
    q["due"] = json!("2027-04-16");
    assert_eq!(
        preview(&mut c, q.clone())["paydays"][0]["proposed_cents"],
        30000
    );
    q.as_object_mut().unwrap().remove("schedule_id");
    assert_eq!(preview(&mut c, q.clone())["status"], "no_schedule");
    q["earmarked"] = json!("300.00");
    let a = preview(&mut c, q);
    assert_eq!(a["status"], "earmarked");
    assert_eq!(a["paydays"], json!([]));
}

#[test]
fn rejects_cross_account_nonincome_and_malformed_or_write_requests() {
    let mut c = base();
    for id in [0, 2, 3, 99] {
        assert!(call(&mut c, id, goal()).is_err());
    }
    for (key, value) in [
        ("target", json!("0")),
        ("target", json!("300.001")),
        ("earmarked", json!("-0.01")),
        ("earmarked", json!("301")),
        ("schedule_id", json!(2)),
        ("schedule_id", json!(3)),
        ("schedule_id", json!(50)),
        ("name", json!("  ")),
        ("as_of", json!("2025-01-01")),
        ("due", json!("2027-02-29")),
        ("due", json!("2039-01-01")),
        ("approve", json!(true)),
        ("post", json!(true)),
    ] {
        let mut q = goal();
        q[key] = value;
        assert!(call(&mut c, 1, q).is_err(), "{key}");
    }
    let mut q = goal();
    q["schedule_id"] = Value::Null;
    assert!(call(&mut c, 3, q).is_err());
    assert!(call(&mut c, 1, json!({"type":"commit_savings_goal"})).is_err());
}

#[test]
fn end_date_and_year_crossing_use_real_fortnightly_anchor() {
    let mut c = base();
    schedule::command(
        &c,
        &json!({"command":"save_schedule","id":1,"name":"Fortnightly","amount":"600",
        "start":"2026-12-25","end":"2027-01-08","frequency":"fortnightly"}),
    )
    .unwrap();
    let mut q = goal();
    q["as_of"] = json!("2026-12-24");
    q["schedule_id"] = json!(4);
    let a = preview(&mut c, q);
    assert_eq!(a["paydays"].as_array().unwrap().len(), 2);
    assert_eq!(a["paydays"][1]["date"], "2027-01-08");
}
