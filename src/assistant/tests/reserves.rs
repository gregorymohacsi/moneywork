use super::call;
use crate::{account, db, dispatch, register};
use rusqlite::Connection;
use serde_json::{Value, json};

fn fixture(amount: i64, cut: &str) -> Connection {
    let mut c = db(":memory:").unwrap();
    account(&c, "Everyday", "Everyday", "2027-01-01", amount * 100).unwrap();
    account(&c, "Other", "Savings", "2027-01-01", 90000).unwrap();
    if !cut.is_empty() {
        dispatch(
            &mut c,
            json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":cut,
            "opening":amount.to_string(),"closing":amount.to_string(),"cleared":[]}),
        )
        .unwrap();
    }
    c
}
fn bill(c: &mut Connection, day: &str, amount: &str, rule: &str) -> Value {
    dispatch(
        c,
        json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Sample",
        "start":day,"amount":amount,"category":"Other","frequency":rule}),
    )
    .unwrap()
}
fn book(c: &mut Connection) -> Value {
    call(
        c,
        1,
        json!({"type":"reserve_book","as_of":"2027-01-01","due":"2027-01-02"}),
    )
    .unwrap()["book"]
        .take()
}
fn request(held: &str) -> Value {
    json!({"type":"preview_reserve","goal":{"name":"Service","as_of":"2027-01-01","due":"2027-01-02",
        "target":"380","earmarked":held},"separate":true,"payday":"2027-01-18","buffer":"50"})
}
fn commit(c: &mut Connection, q: Value) -> Value {
    let reviewed = call(c, 1, q).unwrap()["review"].take();
    json!({"type":"save_reserve","reviewed":reviewed,"approve":true})
}
fn pay(c: &mut Connection) -> Value {
    call(
        c,
        1,
        json!({"type":"payday","as_of":"2027-01-01","payday":"2027-01-18","buffer":"50"}),
    )
    .unwrap()["estimate"]
        .take()
}

#[test]
fn saturday_remains_first_shortfall_and_monday_pay_is_exclusive() {
    let mut c = fixture(300, "2027-01-01");
    bill(&mut c, "2027-01-02", "-380", "monthly");
    bill(&mut c, "2027-01-18", "1000", "monthly_previous_weekday");
    let p = pay(&mut c);
    assert_eq!(p["events"].as_array().unwrap().len(), 1);
    assert_eq!(
        p["projected_low"],
        json!({"date":"2027-01-02","cents":-8000})
    );
    assert_eq!(p["gap"], 13000);
    let w=call(&mut c,1,json!({"type":"outlook","month":"2027-01-01","as_of":"2027-01-01","buffer":"0","scenario_id":0})).unwrap();
    let s = &w["outlook"]["baseline_summary"];
    assert_eq!(s["negative"], "2027-01-02");
    assert_eq!(s["low_date"], "2027-01-02");
    assert_eq!(s["low"], -8000);
    assert_eq!(s["closing"], 92000);
}

#[test]
fn payroll_moves_only_its_own_weekend_occurrence() {
    let mut c = fixture(700, "2027-04-14");
    bill(&mut c, "2027-04-18", "2000", "monthly_previous_weekday");
    bill(&mut c, "2027-04-18", "-900", "monthly");
    let p = call(
        &mut c,
        1,
        json!({"type":"payday","as_of":"2027-04-14","payday":"2027-04-19","buffer":"0"}),
    )
    .unwrap();
    let e = &p["estimate"]["events"];
    assert_eq!(
        (e[0]["date"].as_str(), e[0]["cents"].as_i64()),
        (Some("2027-04-16"), Some(200000))
    );
    assert_eq!(
        (e[1]["date"].as_str(), e[1]["cents"].as_i64()),
        (Some("2027-04-18"), Some(-90000))
    );
}

#[test]
fn exact_release_retries_scope_and_concurrent_review() {
    let mut c = fixture(800, "2027-01-01");
    bill(&mut c, "2027-01-02", "-380", "once");
    let original = register(&c, 1).unwrap();
    let before = pay(&mut c);
    let a = commit(&mut c, request("100.01"));
    let stale = commit(&mut c, request("50"));
    assert_eq!(pay(&mut c), before);
    assert_eq!(book(&mut c)["held_cents"], 0);
    assert!(call(&mut c, 2, a.clone()).is_err());
    let mut bad = a.clone();
    bad["approve"] = json!(false);
    assert!(call(&mut c, 1, bad).is_err());
    let mut bad = a.clone();
    bad["reviewed"]["change_cents"] = json!(0);
    assert!(call(&mut c, 1, bad).is_err());
    assert_eq!(call(&mut c, 1, a.clone()).unwrap()["revision"], 1);
    assert!(call(&mut c, 1, stale).is_err());
    assert_eq!(pay(&mut c)["available"], 26999);
    assert_eq!(pay(&mut c)["projected_low"], before["projected_low"]);
    assert_eq!(
        call(
            &mut c,
            2,
            json!({"type":"reserve_book","as_of":"2027-01-01"})
        )
        .unwrap()["book"]["goals"],
        json!([])
    );
    let mut q = request("0");
    q["previous"] = json!(1);
    let b = commit(&mut c, q);
    assert_eq!(b["reviewed"]["change_cents"], -10001);
    assert_eq!(call(&mut c, 1, b.clone()).unwrap()["revision"], 2);
    assert_eq!(call(&mut c, 1, a).unwrap()["revision"], 1);
    assert_eq!(call(&mut c, 1, b).unwrap()["revision"], 2);
    assert_eq!(pay(&mut c), before);
    assert_eq!(register(&c, 1).unwrap(), original);
}
#[test]
fn matched_replacement_and_review_of_broken_link() {
    let mut c = fixture(800, "2027-01-01");
    bill(&mut c, "2027-01-02", "-380", "once");
    let mut q = request("100.01");
    q["separate"] = json!(false);
    q["bill"] = book(&mut c)["bills"][0].take();
    let a = commit(&mut c, q.clone());
    call(&mut c, 1, a).unwrap();
    assert_eq!(pay(&mut c)["goal_overlap_cents"], 10001);
    assert_eq!(pay(&mut c)["available"], 37000);
    q["goal"]["name"] = json!("Second");
    assert!(call(&mut c, 1, q).is_err());
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-03","payee":"Sample payment","amount":"-380","category":"Other"})).unwrap();
    dispatch(&mut c,json!({"command":"match_bill","id":1,"entry_id":1,"source":"once","bill_id":1,"date":"2027-01-02","name":"Sample","cents":-38000})).unwrap();
    let p = pay(&mut c);
    assert_eq!(p["confirmed_bills"], 38000);
    assert_eq!(p["goal_overlap_cents"], 10001);
    assert_eq!(p["additional_goal_cents"], 0);
    assert_eq!(p["projected_low"]["date"], "2027-01-03");
    c.execute("DELETE FROM bill_review", []).unwrap();
    c.execute("DELETE FROM entries", []).unwrap();
    c.execute("UPDATE planned SET cents=-38100", []).unwrap();
    let p = pay(&mut c);
    assert_eq!(p["margin_status"], "review_goal_link");
    assert!(p["available"].is_null());
    assert_eq!(p["goal_holds_cents"], 10001);
}
#[test]
fn failed_evidence_does_not_unlock_or_create_holds() {
    let mut c = fixture(800, "");
    let a = commit(&mut c, request("50"));
    assert!(call(&mut c, 1, a).is_err());
    assert_eq!(book(&mut c)["held_cents"], 0);
    let mut c = fixture(800, "2027-01-01");
    let a = commit(&mut c, request("100"));
    call(&mut c, 1, a).unwrap();
    let mut q = request("0");
    q["goal"]["as_of"] = json!("2027-02-14");
    q["previous"] = json!(1);
    q["payday"] = json!("2027-02-18");
    let b = commit(&mut c, q);
    assert_eq!(b["reviewed"]["approved_if_unchanged"], false);
    assert!(call(&mut c, 1, b).is_err());
    let p = call(
        &mut c,
        1,
        json!({"type":"payday","as_of":"2027-02-14","payday":"2027-02-18","buffer":"0"}),
    )
    .unwrap();
    assert_eq!(p["estimate"]["goal_holds_cents"], 10000);
    assert_eq!(p["estimate"]["margin_status"], "stale_ledger");
    assert!(p["estimate"]["available"].is_null());
}

#[test]
fn scenario_timing_offset_and_retired_bill_identity() {
    let mut c = fixture(800, "2027-01-01");
    bill(&mut c, "2027-01-02", "-380", "once");
    bill(&mut c, "2027-01-10", "-25", "monthly");
    let mut q = request("100");
    q["separate"] = json!(false);
    q["bill"] = book(&mut c)["bills"][0].take();
    let a = commit(&mut c, q);
    call(&mut c, 1, a).unwrap();
    for name in ["Base", "Later"] {
        call(
            &mut c,
            1,
            json!({"type":"create_scenario","name":name,"approve":true}),
        )
        .unwrap();
    }
    let scope = json!({"type":"compare_scenarios","as_of":"2027-01-01","through":"2027-01-31","left_id":1,"right_id":2});
    for (day, offset, margin) in [("2027-01-04", 10000, 34500), ("2027-01-20", 0, 62500)] {
        let mut req = scope.clone();
        let list = call(&mut c, 1, scope.clone()).unwrap();
        let item = list["comparison"]["choices"]
            .as_array()
            .unwrap()
            .iter()
            .find(|i| i["due"] == "2027-01-02")
            .unwrap();
        req["proposal"] = json!({"item":item,"to":day});
        let change = call(&mut c, 1, req).unwrap();
        call(
            &mut c,
            1,
            json!({"type":"save_scenario_move","reviewed":change["comparison"],"approve":true}),
        )
        .unwrap();
        let p = crate::payday::estimate(&c, 1, "2027-01-01", "2027-01-18", "50", 2).unwrap();
        assert_eq!(p["goal_overlap_cents"], offset);
        assert_eq!(p["available"], margin);
        assert_eq!(pay(&mut c)["available"], 34500);
    }
    c.execute("DELETE FROM planned", []).unwrap();
    bill(&mut c, "2027-01-02", "-380", "once");
    assert_eq!(pay(&mut c)["margin_status"], "review_goal_link");
    assert!(pay(&mut c)["available"].is_null());
}

#[test]
fn later_revisions_do_not_rewrite_earlier_holds_or_accept_backdating() {
    let mut c = fixture(800, "2027-01-01");
    bill(&mut c, "2027-01-02", "-380", "once");
    let a = commit(&mut c, request("100"));
    call(&mut c, 1, a).unwrap();
    dispatch(
        &mut c,
        json!({"command":"finish_statement","id":1,"start":"2027-01-02","end":"2027-01-10",
        "opening":"800","closing":"800","cleared":[]}),
    )
    .unwrap();
    let mut q = request("0");
    q["previous"] = json!(1);
    let b = commit(&mut c, q.clone());
    q["goal"]["as_of"] = json!("2027-01-10");
    let newer = commit(&mut c, q);
    call(&mut c, 1, newer).unwrap();
    assert_eq!(book(&mut c)["held_cents"], 10000);
    let now = call(
        &mut c,
        1,
        json!({"type":"reserve_book","as_of":"2027-01-10"}),
    )
    .unwrap();
    assert_eq!(now["book"]["held_cents"], 0);
    assert!(call(&mut c, 1, b).is_err());
    let mut q = request("90");
    q["previous"] = json!(1);
    assert_eq!(
        commit(&mut c, q)["reviewed"]["approved_if_unchanged"],
        false
    );
}
#[test]
fn stale_cash_and_more_than_the_register_are_refused() {
    let mut c = fixture(300, "2027-01-01");
    let too_much = commit(&mut c, request("300.01"));
    assert!(call(&mut c, 1, too_much).is_err());
    let ready = commit(&mut c, request("60"));
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-03","payee":"Other","amount":"-1","category":"Other"})).unwrap();
    assert!(call(&mut c, 1, ready).is_err());
    assert_eq!(book(&mut c)["held_cents"], 0);
}
