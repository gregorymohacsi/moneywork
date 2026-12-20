use super::call;
use crate::{account, db, dispatch};
use rusqlite::Connection;
use serde_json::{Value, json};

fn accounts(c: &mut Connection, day: &str) -> Value {
    call(c, 0, json!({"type":"accounts","through":day})).unwrap()["position"].clone()
}
fn projection(c: &mut Connection, day: &str) -> Value {
    call(c, 1, json!({"type":"budget_plan_view","month":"2027-04-01","as_of":day,"scenario_id":0,"buffer":"500","plan_id":0})).unwrap()["workspace"]["scenario_summary"].clone()
}

#[test]
fn evidence_is_cutoff_bound_and_a_reconciled_zero_is_known() {
    let mut c = db(":memory:").unwrap();
    account(&c, "Sample", "Everyday", "2027-01-01", 0).unwrap();
    let absent = accounts(&mut c, "2026-12-31");
    assert!(absent["posted_cash"].is_null());
    let opening = accounts(&mut c, "2027-01-01");
    assert_eq!(opening["cash_coverage"]["opening_only"], 1);
    dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-31","opening":"0","closing":"0","cleared":[]})).unwrap();
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-04-10","payee":"Example","category":"Refund","amount":"10"})).unwrap();
    let before = c.total_changes();
    let known = accounts(&mut c, "2027-01-31");
    assert_eq!(known["posted_cash"], 0);
    assert_eq!(known["cash_coverage"]["opening_only"], 0);
    assert_eq!(
        known["balances"][0]["worth_evidence"]["source"],
        "reconciliation"
    );
    assert_eq!(accounts(&mut c, "2027-03-03")["cash_coverage"]["stale"], 0);
    let prior = accounts(&mut c, "2027-03-04");
    assert_eq!(prior["cash_coverage"]["oldest_stale"], "2027-01-31");
    assert_eq!(prior["worth_coverage"], prior["cash_coverage"]);
    let now = accounts(&mut c, "2027-04-10");
    assert_eq!(now["cash_coverage"]["partial"], 1);
    assert_eq!(now["posted_cash"], 1000);
    assert_eq!(
        now["balances"][0]["register_evidence"]["as_of"],
        "2027-04-10"
    );
    assert_eq!(c.total_changes(), before);
}

#[test]
fn snapshots_do_not_refresh_register_cash() {
    let mut c = db(":memory:").unwrap();
    account(&c, "Sample saver", "Savings", "2027-01-01", 1000).unwrap();
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-03","payee":"Example","category":"Refund","amount":"10"})).unwrap();
    let p=call(&mut c,1,json!({"type":"preview_account_value","as_of":"2027-04-10","source":"Sample statement","total":"99"})).unwrap();
    call(
        &mut c,
        1,
        json!({"type":"save_account_value","reviewed":p["review"],"approve":true}),
    )
    .unwrap();
    let report = accounts(&mut c, "2027-04-10");
    assert_eq!(report["posted_cash"], 2000);
    assert_eq!(report["cash_coverage"]["oldest_stale"], "2027-01-03");
    assert_eq!(report["worth"], 9900);
    assert_eq!(report["worth_coverage"]["stale"], 0);
    assert_eq!(
        report["balances"][0]["worth_evidence"]["as_of"],
        "2027-04-10"
    );
    account(&c, "Portfolio", "Investment", "2027-01-01", 0).unwrap();
    let missing = accounts(&mut c, "2027-04-10");
    assert!(missing["worth"].is_null());
    assert_eq!(missing["worth_coverage"]["missing"], 1);
}

#[test]
fn lowest_projected_close_has_inclusive_dates_and_account_local_evidence() {
    let mut c = db(":memory:").unwrap();
    account(&c, "Sample", "Everyday", "2027-01-01", 10000).unwrap();
    account(&c, "Wallet", "Cash", "2027-01-01", 0).unwrap();
    dispatch(&mut c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Sample item","start":"2027-04-18","end":"","amount":"-100","category":"Other","frequency":"once"})).unwrap();
    assert_eq!(
        projection(&mut c, "2027-04-15")["projection_status"],
        "no_dated_activity"
    );
    dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-04-15","opening":"100","closing":"100","cleared":[]})).unwrap();
    let entry = |id| json!({"command":"add_entry","id":id,"date":"2027-04-19","payee":"Example","category":"Refund","amount":"10"});
    dispatch(&mut c, entry(2)).unwrap();
    let a = projection(&mut c, "2027-04-15");
    assert_eq!(a["projection_status"], "projected");
    assert_eq!(a["from"], "2027-04-16");
    assert_eq!(a["through"], "2027-04-30");
    assert_eq!(a["low_date"], "2027-04-18");
    assert_eq!(a["low"], 0);
    assert!(a["negative"].is_null());
    assert!(a["below_buffer"].is_string());
    dispatch(&mut c, entry(1)).unwrap();
    assert_eq!(
        projection(&mut c, "2027-04-15")["projection_status"],
        "review_later_postings"
    );
    let done = projection(&mut c, "2027-04-30");
    assert!(done["low"].is_null() && done["from"].is_null() && done["through"].is_null());
}
