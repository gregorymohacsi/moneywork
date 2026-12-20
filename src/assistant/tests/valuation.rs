use super::call;
use crate::{account, db, dispatch, position, register};
use rusqlite::Connection;
use serde_json::{Value, json};

fn seed() -> Connection {
    let mut c = db(":memory:").unwrap();
    for (name, kind, opening) in [
        ("Fictional Bridge Bank", "Everyday", 300000),
        ("Sample Summit Funds", "Investment", 0),
        ("Sample Leaf Savings", "Savings", 50000),
        ("Separate wallet", "Cash", 5000),
    ] {
        account(&c, name, kind, "2027-01-12", opening).unwrap();
    }
    for (to, date, amount) in [(2, "2027-01-13", "500"), (3, "2027-01-14", "200")] {
        dispatch(
            &mut c,
            json!({"command":"transfer","from":1,"to":to,"date":date,"amount":amount}),
        )
        .unwrap();
    }
    c
}
fn input(day: &str, amount: &str) -> Value {
    json!({"type":"preview_account_value","as_of":day,"source":"Sample closing statement","total":amount,"wallet_elsewhere":"50"})
}
fn save(review: &Value) -> Value {
    json!({"type":"save_account_value","reviewed":review,"approve":true})
}
fn history(day: &str) -> Value {
    json!({"type":"account_values","through":day})
}
fn record(c: &mut Connection, id: i64, req: Value) -> Value {
    let p = call(c, id, req).unwrap();
    call(c, id, save(&p["review"])).unwrap()
}
fn physical(c: &Connection) -> Vec<Value> {
    (1..=4).map(|id| register(c, id).unwrap()).collect()
}
#[test]
fn manual_values_replace_one_position_and_leave_postings_and_payday_unchanged() {
    let mut c = seed();
    let before = physical(&c);
    let payday = crate::payday::estimate(&c, 1, "2027-01-15", "2027-02-18", "100", 0).unwrap();
    let absent = position::balances(&c, "2027-01-15").unwrap();
    assert_eq!(absent["recorded"], 355000);
    assert!(absent["worth"].is_null());
    record(&mut c, 2, input("2027-01-13", "550"));
    record(&mut c, 2, input("2027-01-15", "587.65"));
    record(
        &mut c,
        3,
        json!({"type":"preview_account_value","as_of":"2027-01-15","total":"702.03","source":"Sample balance"}),
    );
    for (day, total) in [
        ("2027-01-13", 355000),
        ("2027-01-14", 355000),
        ("2027-01-15", 358968),
    ] {
        let a = call(
            &mut c,
            0,
            json!({"type":"household_report","month":"2027-01-01","through":day}),
        )
        .unwrap();
        assert_eq!(a["report"]["worth"], total);
        assert_eq!(a["report"]["recorded"], 355000);
        assert_eq!(a["report"]["received"], 0);
        assert_eq!(a["report"]["spent"], 0);
    }
    let a = call(&mut c, 2, history("2027-01-14")).unwrap();
    assert_eq!(a["values"]["history"].as_array().unwrap().len(), 1);
    assert_eq!(a["values"]["basis"]["worth_cents"], 50000);
    assert_eq!(a["values"]["basis"]["later_postings_cents"], 0);
    assert_eq!(before, physical(&c));
    assert_eq!(
        payday,
        crate::payday::estimate(&c, 1, "2027-01-15", "2027-02-18", "100", 0).unwrap()
    );
    assert!(crate::payday::estimate(&c, 2, "2027-01-15", "2027-02-18", "100", 0).is_err());
}

#[test]
fn later_transfer_bridges_only_once_and_earlier_date_never_sees_future_values() {
    let mut c = seed();
    record(&mut c, 2, input("2027-01-15", "587.65"));
    dispatch(&mut c,json!({"command":"transfer","from":1,"to":2,"date":"2027-01-16","to_date":"2027-01-17","amount":"100"})).unwrap();
    assert!(position::balances(&c, "2027-01-14").unwrap()["worth"].is_null());
    for (day, bridge, change) in [
        ("2027-01-15", 0, 0),
        ("2027-01-16", 10000, 0),
        ("2027-01-17", 0, 10000),
    ] {
        let a = position::balances(&c, day).unwrap();
        assert_eq!(a["transit"], bridge);
        assert_eq!(a["worth"], 358765);
        let values = call(&mut c, 2, history(day)).unwrap();
        assert_eq!(values["values"]["basis"]["later_postings_cents"], change);
    }
    record(&mut c, 2, input("2027-01-17", "687.65"));
    assert_eq!(
        position::balances(&c, "2027-01-17").unwrap()["worth"],
        358765
    );
}

#[test]
fn missing_zero_stale_and_negative_carry_have_distinct_evidence() {
    let mut c = seed();
    assert_eq!(
        call(&mut c, 2, history("2027-01-12")).unwrap()["values"]["basis"]["state"],
        "missing"
    );
    assert_eq!(
        call(&mut c, 3, history("2027-01-12")).unwrap()["values"]["basis"]["state"],
        "register"
    );
    record(&mut c, 2, input("2027-01-13", "50"));
    let zero = call(&mut c, 2, history("2027-01-13")).unwrap();
    assert_eq!(zero["values"]["basis"]["worth_cents"], 0);
    assert_eq!(zero["values"]["basis"]["state"], "dated");
    record(&mut c, 2, input("2027-01-14", "525.15"));
    let old = call(&mut c, 2, history("2027-03-01")).unwrap();
    assert_eq!(old["values"]["basis"]["state"], "stale");
    assert_eq!(old["values"]["basis"]["age_days"], 46);
    assert_eq!(old["values"]["basis"]["worth_cents"], 47515);
    dispatch(
        &mut c,
        json!({"command":"transfer","from":2,"to":1,"date":"2027-03-02","amount":"500"}),
    )
    .unwrap();
    let negative = call(&mut c, 2, history("2027-03-02")).unwrap();
    assert_eq!(negative["values"]["basis"]["state"], "check");
    assert_eq!(negative["values"]["basis"]["worth_cents"], -2485);
}

#[test]
fn reviewed_commit_is_account_scoped_replayable_and_corrections_are_append_only() {
    let mut c = seed();
    let first = call(&mut c, 2, input("2027-01-13", "550")).unwrap();
    let old = call(&mut c, 2, input("2027-01-16", "600")).unwrap();
    let approved = save(&first["review"]);
    let mut refused = approved.clone();
    refused["approve"] = json!(false);
    assert!(call(&mut c, 2, refused).is_err());
    assert!(call(&mut c, 3, approved.clone()).is_err());
    for (key, value) in [
        ("value_cents", json!(999)),
        ("source", json!("Changed")),
        ("account_name", json!("Altered")),
    ] {
        let mut edited = approved.clone();
        edited["reviewed"][key] = value;
        assert!(call(&mut c, 2, edited).is_err());
    }
    assert_eq!(
        c.query_row(
            "SELECT count(*) FROM sqlite_master WHERE name='account_values'",
            [],
            |r| r.get::<_, i64>(0)
        )
        .unwrap(),
        0
    );
    let saved = call(&mut c, 2, approved.clone()).unwrap();
    assert_eq!(saved, call(&mut c, 2, approved.clone()).unwrap());
    assert!(call(&mut c, 2, save(&old["review"])).is_err());
    assert!(call(&mut c, 2, input("2027-01-13", "550")).is_err());
    let second = call(&mut c, 2, input("2027-01-13", "555.02")).unwrap();
    assert_eq!(second["review"]["supersedes"], saved["value_id"]);
    call(&mut c, 2, save(&second["review"])).unwrap();
    assert_eq!(saved, call(&mut c, 2, approved).unwrap());
    let list = call(&mut c, 2, history("2027-01-13")).unwrap();
    assert_eq!(list["values"]["history"].as_array().unwrap().len(), 2);
    assert_eq!(list["values"]["history"][1]["superseded"], true);
    assert_eq!(list["values"]["basis"]["worth_cents"], 50502);
}

#[test]
fn no_scope_leak_and_invalid_sources_amounts_dates_and_wallet_are_refused() {
    let mut c = seed();
    c.execute_batch("PRAGMA query_only=ON;").unwrap();
    for id in [0, 1, 4, 999] {
        assert!(call(&mut c, id, history("2027-01-18")).is_err());
    }
    assert!(call(&mut c, 2, json!({"type":"accounts","through":"2027-01-18"})).is_err());
    assert!(
        call(
            &mut c,
            2,
            json!({"type":"household_report","month":"2027-01-01","through":"2027-01-18"})
        )
        .is_err()
    );
    let list = call(&mut c, 2, history("2027-01-18")).unwrap().to_string();
    assert!(!list.contains("Leaf Savings") && !list.contains("Bridge Bank"));
    for (field, bad) in [
        ("as_of", json!("2027-01-11")),
        ("total", json!("-5")),
        ("total", json!("1.234")),
        ("source", json!(" ")),
        ("wallet_elsewhere", Value::Null),
        ("wallet_elsewhere", json!("600")),
        ("wallet_elsewhere", json!("-10")),
    ] {
        let mut q = input("2027-01-13", "550");
        q[field] = bad;
        assert!(call(&mut c, 2, q).is_err());
    }
    assert!(call(&mut c, 3, input("2027-01-13", "550")).is_err());
    assert!(call(&mut c, 2, input("2027-01-13", "550")).is_ok());
}

#[test]
fn preview_invalidated_by_new_register_posting_before_save() {
    let mut c = seed();
    let review = call(&mut c, 2, input("2027-01-15", "550")).unwrap();
    dispatch(
        &mut c,
        json!({"command":"transfer","from":1,"to":2,"date":"2027-01-16","amount":"1"}),
    )
    .unwrap();
    assert!(call(&mut c, 2, save(&review["review"])).is_err());
}
