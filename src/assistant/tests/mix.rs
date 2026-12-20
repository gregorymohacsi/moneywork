use super::call;
use crate::{Entry, account, db, entry, post_transfer, schedule, splits};
use rusqlite::Connection;
use serde_json::{Value, json};

fn seed() -> Connection {
    let c = db(":memory:").unwrap();
    for name in ["Fictional everyday", "Savings"] {
        account(&c, name, "Everyday", "2026-12-01", 50000).unwrap();
    }
    c
}
fn add(c: &Connection, id: i64, day: &str, cents: i64, category: &str) -> i64 {
    entry(
        c,
        id,
        &Entry {
            date: day.into(),
            payee: "Fictional".into(),
            kind: "classified".into(),
            memo: String::new(),
            category: category.into(),
            cents,
            bank_type: None,
            source_id: None,
        },
    )
    .unwrap()
}
fn request(period: &str, day: &str) -> Value {
    json!({"type":"income_spending","period":period,"as_of":day})
}
#[test]
fn same_posted_scope_as_report_with_split_refund_and_transfers() {
    let mut c = seed();
    let purchase = add(&c, 1, "2027-01-18", -2234, "Uncategorised");
    splits::command(
        &mut c,
        &json!({"command":"save_split","id":1,"entry_id":purchase,"revision":0,"parts":[
        {"category":"School","amount":"12.34"},{"category":"Lunch","amount":"10"}]}),
    )
    .unwrap();
    let refund = add(&c, 1, "2027-01-19", 234, "school");
    add(&c, 2, "2027-01-19", 5000, "Salary");
    post_transfer(
        &c,
        &json!({"from":1,"to":2,"date":"2027-01-19","amount":"99"}),
    )
    .unwrap();
    add(&c, 1, "2027-01-20", 9999, "Future");
    add(&c, 2, "2026-12-31", 50000, "Prior");
    let q = request("year_to_date", "2027-01-19");
    for (id, net) in [(0, 3000), (1, -2000), (2, 5000)] {
        let result = call(&mut c, id, q.clone()).unwrap();
        let r = &result["mix"];
        let report = call(
            &mut c,
            id,
            json!({"type":"spending_report","from":"2027-01-01","through":"2027-01-19"}),
        )
        .unwrap();
        for k in ["received", "spent", "net"] {
            assert_eq!(r[k], report["report"][k]);
        }
        assert_eq!(r["net"], net);
        assert_eq!(r["coverage"], "partial");
        for (ring, total) in [("income", "received"), ("expenses", "spent")] {
            let mut sum = 0;
            for line in r[ring].as_array().unwrap() {
                let n = line["cents"].as_i64().unwrap();
                assert!(n > 0);
                sum += n;
                let mut allocations = 0;
                for p in line["postings"].as_array().unwrap() {
                    if id != 0 {
                        assert_eq!(p["account_id"], id);
                    }
                    allocations += p["cents"].as_i64().unwrap();
                }
                assert_eq!(allocations, if ring == "income" { n } else { -n });
            }
            assert_eq!(r[total], sum);
        }
        if id == 1 {
            assert_eq!(r["expenses"][0]["postings"][0]["entry_id"], purchase);
            assert_eq!(r["expenses"][0]["share"], "55.2%");
            assert_eq!(r["income"][0]["postings"][0]["entry_id"], refund);
            assert_eq!(r["income"][0]["share"], "100%");
        }
    }
    assert!(call(&mut c, 99, q).is_err());
}

#[test]
fn pay_cycle_uses_selected_effective_schedule_and_cutoff_only() {
    let mut c = seed();
    for (amount, name) in [("2000", "Pay"), ("-900", "Service")] {
        schedule::command(&c,&json!({"command":"save_schedule","id":1,"name":name,"amount":amount,"start":"2027-01-18","frequency":"monthly_previous_weekday"})).unwrap();
    }
    add(&c, 1, "2027-03-18", 8000, "Wages");
    add(&c, 1, "2027-04-15", -2400, "Repair");
    add(&c, 1, "2027-04-16", 10000, "Posted");
    add(&c, 1, "2027-04-17", -1000, "Food");
    let mut q = request("pay_cycle", "2027-04-15");
    assert!(call(&mut c, 0, q.clone()).is_err());
    q["schedule_id"] = json!(1);
    let a = call(&mut c, 0, q.clone()).unwrap();
    assert_eq!(a["mix"]["from"], "2027-03-18");
    assert_eq!(a["mix"]["next_payday"], "2027-04-16");
    assert_eq!(a["mix"]["net"], 5600);
    q["as_of"] = json!("2027-04-16");
    let b = call(&mut c, 1, q.clone()).unwrap();
    assert_eq!(b["mix"]["from"], "2027-04-16");
    assert_eq!(b["mix"]["net"], 10000);
    assert_eq!(b["mix"]["expenses"], json!([]));
    assert!(call(&mut c, 2, q.clone()).is_err());
    for (id, n) in [(0, 1), (1, 1), (2, 0)] {
        let list = call(&mut c, id, json!({"type":"income_schedules"})).unwrap();
        assert_eq!(list["schedules"].as_array().unwrap().len(), n);
    }
    q["schedule_id"] = json!(2);
    assert!(call(&mut c, 0, q.clone()).is_err());
    q["period"] = json!("month_to_date");
    assert!(call(&mut c, 0, q).is_err());
}
#[test]
fn reconciled_quiet_vs_missing_vs_zero_net_and_tiny_shares() {
    let mut c = seed();
    let q = request("month_to_date", "2027-02-28");
    c.execute_batch("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(1,'2027-02-01','2027-02-28',50000,50000)").unwrap();
    let quiet = call(&mut c, 1, q.clone()).unwrap();
    assert_eq!(quiet["mix"]["coverage"], "covered");
    assert_eq!(quiet["mix"]["net"], 0);
    let missing = call(&mut c, 2, q.clone()).unwrap();
    assert_eq!(missing["mix"]["coverage"], "missing");
    assert!(missing["mix"]["net"].is_null());
    assert_eq!(
        call(&mut c, 0, q.clone()).unwrap()["mix"]["coverage"],
        "partial"
    );
    add(&c, 2, "2027-02-14", -1, "Small");
    let debit = call(&mut c, 2, q.clone()).unwrap();
    assert_eq!(debit["mix"]["income"], json!([]));
    assert_eq!(debit["mix"]["net"], -1);
    add(&c, 2, "2027-02-16", -99999, "Main");
    add(&c, 2, "2027-02-17", 100000, "Income");
    let even = call(&mut c, 2, q).unwrap();
    assert_eq!(even["mix"]["net"], 0);
    assert_eq!(even["mix"]["expenses"][0]["share"], ">99.9%");
    assert_eq!(even["mix"]["expenses"][1]["share"], "<0.1%");
}
