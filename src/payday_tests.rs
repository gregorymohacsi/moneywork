use super::*;
use crate::{account, db, dispatch};

fn cash(open: i64) -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Fictional everyday", "Everyday", "2027-01-01", open).unwrap();
    account(&c, "Fictional savings", "Savings", "2027-01-01", 3000000).unwrap();
    account(&c, "Fictional card", "Credit card", "2027-01-01", 0).unwrap();
    c
}
fn close(c: &mut Connection, end: &str, amount: &str) {
    dispatch(c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":end,"opening":amount,"closing":amount,"cleared":[]})).unwrap();
}
fn once(c: &mut Connection, day: &str, amount: &str) -> Value {
    dispatch(c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Fictional item","start":day,"end":"","amount":amount,"category":"Other","frequency":"once"})).unwrap()
}
fn planned(c: &mut Connection, frequency: &str, day: &str, amount: &str) {
    dispatch(c,json!({"command":"save_schedule","id":1,"name":"Fictional schedule","start":day,"frequency":frequency,"amount":amount})).unwrap();
}
#[test]
fn estimate_excludes_payday_and_deposits_and_flags_later_postings() {
    let mut c = cash(200000);
    for (day, amount) in [
        ("2027-01-10", "-400"),
        ("2027-01-18", "3000"),
        ("2027-01-25", "-950"),
    ] {
        once(&mut c, day, amount);
    }
    let check = |c: &Connection| estimate(c, 1, "2027-01-09", "2027-01-18", "500", 0).unwrap();
    assert_eq!(check(&c)["status"], "no_dated_activity");
    assert!(check(&c)["available"].is_null());
    close(&mut c, "2027-01-09", "2000");
    let r = check(&c);
    assert_eq!(r["cash"], 200000);
    assert_eq!(r["reserved"], 40000);
    assert_eq!(r["available"], 110000);
    assert_eq!(r["margin_status"], "estimate_only");
    assert_eq!(r["reserves_included"], false);
    assert_eq!(r["events"].as_array().unwrap().len(), 1);
    assert_eq!(
        assess(&c, 1, "2027-01-09", "2027-01-18", None, 0).unwrap()["margin_status"],
        "buffer_required"
    );
    let r = estimate(&c, 1, "2027-01-09", "2027-01-26", "1000.00", 0).unwrap();
    assert_eq!(r["available"], 0);
    assert_eq!(r["gap"], 35000); // Conservative outflow-only API for older callers.
    assert_eq!(r["daily_headroom"], 60000);
    assert_eq!(r["limit_day"], "2027-01-10");
    assert_eq!(r["projected_low"]["cents"], 160000);
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-10","payee":"Fictional purchase","amount":"-10.00","category":"Other"})).unwrap();
    let r = check(&c);
    assert_eq!(r["margin_status"], "review_later_postings");
    assert!(r["available"].is_null() && r["projected_low"].is_null());
    for id in [0, 3, 999] {
        assert!(estimate(&c, id, "2027-01-09", "2027-01-18", "500.00", 0).is_err());
    }
}
#[test]
fn partial_stale_unobserved_or_conflicting_evidence_never_authorizes_a_margin() {
    let mut c = cash(45000);
    close(&mut c, "2027-01-01", "450");
    let check = |c: &Connection, cut: &str| estimate(c, 1, cut, "2027-03-21", "100", 0).unwrap();
    assert_eq!(
        check(&c, "2027-01-01")["margin_status"],
        "no_scheduled_activity"
    );
    let stale = check(&c, "2027-03-18");
    assert_eq!(stale["freshness"]["age_days"], 76);
    assert_eq!(stale["status"], "stale_ledger");
    assert!(stale["available"].is_null() && stale["gap"].is_null());
    once(&mut c, "2027-03-19", "-500");
    let partial = check(&c, "2027-02-01");
    assert_eq!(partial["margin_status"], "partial_coverage");
    assert_eq!(partial["projected_low"]["cents"], -5000);
    assert!(partial["available"].is_null());
    let stale = check(&c, "2027-02-02");
    assert!(stale["projected_low"].is_null());
    assert_eq!(stale["unverified_negative_low"]["cents"], -5000);
    record_import(&c, 1, ["2027-01-01"].into_iter()).unwrap();
    c.execute(
        "INSERT INTO statement_sources VALUES(1,'Fictional','ofx',50000,'2027-01-01')",
        [],
    )
    .unwrap();
    assert_eq!(check(&c, "2027-01-01")["margin_status"], "bank_mismatch");
    c.execute("UPDATE statement_sources SET bank_date='2027-03-22'", [])
        .unwrap();
    assert_eq!(check(&c, "2027-01-01")["margin_status"], "estimate_only");
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-01","payee":"After close","amount":"25","category":"Other"})).unwrap();
    assert_eq!(
        check(&c, "2027-01-01")["margin_status"],
        "outstanding_postings"
    );
}
#[test]
fn two_sided_transfer_and_matched_bill_replace_schedules_once() {
    let mut c = cash(100000);
    close(&mut c, "2027-01-09", "1000");
    let transfer = once(&mut c, "2027-01-12", "-80");
    let bill = once(&mut c, "2027-01-12", "-19.95");
    dispatch(&mut c,json!({"command":"transfer","from":1,"to":2,"date":"2027-01-10","to_date":"2027-01-11","amount":"80"})).unwrap();
    let sender: i64 = c
        .query_row("SELECT id FROM entries WHERE account_id=1", [], |r| {
            r.get(0)
        })
        .unwrap();
    let posted=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-11","payee":"Utility","amount":"-19.95","category":"Other"})).unwrap();
    for (item, id, cents) in [
        (transfer, json!(sender), -8000),
        (bill, posted["id"].clone(), -1995),
    ] {
        dispatch(&mut c,json!({"command":"match_bill","id":1,"entry_id":id,"source":"once","bill_id":item["id"],"date":"2027-01-12","name":"Fictional item","cents":cents})).unwrap();
    }
    let r = estimate(&c, 1, "2027-01-09", "2027-01-18", "100", 0).unwrap();
    assert_eq!(r["matched_transfers"], 8000);
    assert_eq!(r["confirmed_bills"], 1995);
    assert_eq!(r["scheduled_outflows"], 0);
    assert_eq!(r["events"].as_array().unwrap().len(), 2);
    assert_eq!(
        r["projected_low"],
        json!({"date":"2027-01-11","cents":90005})
    );
    assert_eq!(r["available"], 80005);
    let later = estimate(&c, 1, "2027-01-11", "2027-01-18", "100", 0).unwrap();
    assert_eq!(later["cash"], 90005);
    assert_eq!(later["reserved"], 0);
    assert_eq!(later["events"], json!([]));
}
#[test]
fn weekend_salary_stays_separate_from_sunday_bill_and_delay() {
    let mut c = cash(70000);
    close(&mut c, "2027-04-15", "700");
    planned(&mut c, "monthly_previous_weekday", "2027-04-18", "2000");
    planned(&mut c, "monthly", "2027-04-18", "-900");
    let run = |c: &Connection, v| estimate(c, 1, "2027-04-15", "2027-04-19", "0", v).unwrap();
    let before = run(&c, 0);
    assert_eq!(before["events"][0]["date"], "2027-04-16");
    assert_eq!(before["events"][1]["date"], "2027-04-18");
    assert_eq!(
        before["projected_low"],
        json!({"date":"2027-04-18","cents":180000})
    );
    assert_eq!(before["gap"], 20000); // Headroom excludes future income.
    let scenario=dispatch(&mut c,json!({"command":"save_scenario","id":1,"scenario_id":0,"revision":0,"name":"Delay","events":[
        {"date":"2027-04-16","cents":-200000,"name":"Pay delayed","flow":"Income"},
        {"date":"2027-04-19","cents":200000,"name":"Monday pay","flow":"Income"}]})).unwrap();
    let id = scenario["id"].as_i64().unwrap();
    let delayed = run(&c, id);
    assert_eq!(
        delayed["projected_low"],
        json!({"date":"2027-04-18","cents":-20000})
    );
    assert_eq!(delayed["margin_status"], "scenario_projection_only");
    assert_eq!(delayed["reserved"], 90000);
    assert_eq!(delayed["confirmed_bills"], 0);
    assert!(delayed["available"].is_null());
    assert!(estimate(&c, 2, "2027-04-15", "2027-04-19", "0", id).is_err());
    assert_eq!(before, run(&c, 0));
    let may = budget::bills_due(&c, 1, "2027-05-15", "2027-05-20").unwrap();
    assert_eq!(may[0]["date"], "2027-05-18");
    assert_eq!(may[1]["date"], "2027-05-18");
    let sat = budget::bills_due(&c, 1, "2027-09-16", "2027-09-19").unwrap();
    assert_eq!(sat[0]["date"], "2027-09-17");
    assert_eq!(sat[1]["date"], "2027-09-18");
}
#[test]
fn fortnightly_dates_are_anchored_in_days_including_year_end() {
    let mut c = cash(70000);
    planned(&mut c, "fortnightly", "2027-01-01", "1450");
    let due = budget::bills_due(&c, 1, "2027-01-01", "2027-12-31").unwrap();
    let rows = due.as_array().unwrap();
    assert_eq!(rows.len(), 27);
    assert_eq!(rows[26]["date"], "2027-12-31");
    assert_eq!(
        rows.iter()
            .map(|v| v["cents"].as_i64().unwrap())
            .sum::<i64>(),
        3915000
    );
}
#[test]
fn unchecked_past_outflows_block_spending() {
    let mut c = cash(70000);
    once(&mut c, "2027-01-01", "-60");
    once(&mut c, "2027-01-10", "-90");
    close(&mut c, "2027-01-09", "700");
    let r = estimate(&c, 1, "2027-01-09", "2027-01-18", "100", 0).unwrap();
    assert_eq!(r["margin_status"], "review_due");
    assert_eq!(r["unchecked_due"], 1);
    assert!(r["available"].is_null());
}
#[test]
fn incoming_payments_alone_do_not_prove_there_are_no_bills() {
    let mut c = cash(70000);
    close(&mut c, "2027-01-09", "700");
    once(&mut c, "2027-01-11", "90");
    let r = estimate(&c, 1, "2027-01-09", "2027-01-18", "100", 0).unwrap();
    assert_eq!(r["margin_status"], "no_outflows_recorded");
    assert_eq!(r["projected_low"]["cents"], 70000);
    assert!(r["available"].is_null());
}
