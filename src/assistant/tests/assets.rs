use super::{call, db};
use crate::{account, dispatch};
use rusqlite::Connection;
use serde_json::{Value, json};
fn preview(c: &mut Connection, ch: Value) -> crate::Result<Value> {
    Ok(call(c, 0, json!({"type":"preview_asset_change","change":ch}))?["review"].clone())
}
fn save(c: &mut Connection, review: &Value) -> crate::Result<Value> {
    Ok(call(
        c,
        0,
        json!({"type":"save_asset_change","reviewed":review,"approve":true}),
    )?["result"]
        .clone())
}
fn run(c: &mut Connection, ch: Value) -> Value {
    let r = preview(c, ch).unwrap();
    let s = save(c, &r).unwrap();
    assert_eq!(save(c, &r).unwrap()["replayed"], true);
    s
}
fn book(c: &mut Connection, day: &str) -> Value {
    call(c, 0, json!({"type":"asset_book","through":day})).unwrap()["book"].clone()
}
fn open(c: &mut Connection, s: &str, t: &str, v: Option<&str>) -> i64 {
    run(c,json!({"operation":"open","name":s,"kind":t,"amount":v,"day":"2027-01-01","source":"Fictional statement"}))["account"].as_i64().unwrap()
}
fn secure(c: &mut Connection, l: i64, a: Option<i64>, day: &str) {
    run(
        c,
        json!({"operation":"secure","asset":a,"loan":l,"day":day}),
    );
}
#[test]
fn investment_starts_with_one_reviewed_value_and_no_cash_movement() {
    let mut c = db(":memory:").unwrap();
    account(&c, "Checking", "Everyday", "2026-01-01", 100000).unwrap();
    let change = json!({
        "operation":"open_investment","name":"Broker",
        "value":{"as_of":"2026-02-01","source":"Sample portfolio",
            "total":"125.50","wallet_elsewhere":"5.50"}
    });
    for (field, bad) in [
        ("wallet_elsewhere", Value::Null),
        ("wallet_elsewhere", json!("126")),
        ("total", json!("-1")),
        ("source", json!("  ")),
        ("as_of", json!("2026-02-30")),
    ] {
        let mut invalid = change.clone();
        invalid["value"][field] = bad;
        assert!(preview(&mut c, invalid).is_err());
    }
    let review = preview(&mut c, change.clone()).unwrap();
    assert_eq!(review["effect"]["value_cents"], 12000);
    assert!(
        call(
            &mut c,
            0,
            json!({"type":"save_asset_change","reviewed":review,"approve":false})
        )
        .is_err()
    );
    let mut tampered = review.clone();
    tampered["change"]["value"]["total"] = json!("250");
    assert!(save(&mut c, &tampered).is_err());
    let result = save(&mut c, &review).unwrap();
    let id = result["account"].as_i64().unwrap();
    assert_eq!(save(&mut c, &review).unwrap()["replayed"], true);
    let mut duplicate = change;
    duplicate["name"] = json!(" broker ");
    assert!(preview(&mut c, duplicate).is_err());
    for (day, worth) in [
        ("2026-01-31", 100000),
        ("2026-02-01", 112000),
        ("2026-03-01", 112000),
    ] {
        let balances = call(&mut c, 0, json!({"type":"accounts","through":day})).unwrap();
        assert_eq!(balances["position"]["posted_cash"], 100000);
        assert_eq!(balances["position"]["worth"], worth);
    }
    let values = call(
        &mut c,
        id,
        json!({"type":"account_values","through":"2026-02-01"}),
    )
    .unwrap();
    assert_eq!(values["values"]["basis"]["worth_cents"], 12000);
    assert_eq!(
        values["values"]["basis"]["snapshot"]["id"],
        result["value_id"]
    );
}
#[test]
fn effective_security_is_not_another_balance() {
    let mut c = db(":memory:").unwrap();
    let home = open(&mut c, "House", "Property", Some("620000"));
    let loan = open(&mut c, "Primary", "Mortgage", Some("310000"));
    let second = open(&mut c, "Addition", "Loan", Some("15000"));
    let other = open(&mut c, "Cabin", "Property", Some("80000"));
    for id in [loan, second] {
        secure(&mut c, id, Some(home), "2027-01-02");
    }
    secure(&mut c, second, Some(other), "2027-01-08");
    secure(&mut c, second, Some(home), "2027-01-10");
    secure(&mut c, second, None, "2027-01-12");
    for (d, n) in [
        ("01", 0),
        ("02", 32500000),
        ("08", 31000000),
        ("10", 32500000),
        ("12", 31000000),
    ] {
        let b = book(&mut c, &format!("2027-01-{d}"));
        assert_eq!(b["worth"], 37500000);
        assert_eq!(b["assets"][1]["equity"], 62000000 - n);
        assert_eq!(b["assets"][1]["secured"], n);
        assert!(b["posted_cash"].is_null());
    }
    assert_eq!(
        book(&mut c, "2027-03-10")["liabilities"][0]["worth_evidence"]["status"],
        "stale"
    );
    assert!(
        preview(
            &mut c,
            json!({"operation":"secure","loan":home,"asset":loan,"day":"2027-01-02"})
        )
        .is_err()
    );
    assert!(preview(&mut c,json!({"operation":"open","kind":"Mortgage","name":"Other","source":"statement","day":"2027-01-02"})).is_err());
    assert!(
        call(
            &mut c,
            home,
            json!({"type":"asset_book","through":"2027-01-02"})
        )
        .is_err()
    );
    assert_eq!(
        c.query_row("SELECT COUNT(*) FROM entries", [], |r| r.get::<_, i64>(0))
            .unwrap(),
        0
    );
}
#[test]
fn dated_model_evidence_override_and_stale_preview() {
    let mut c = db(":memory:").unwrap();
    let a = open(&mut c, "House", "Property", None);
    let d = "2027-01-04";
    let estimate = |provider: &str, low: &str, high: &str| json!({"operation":"evidence","asset":a,"as_of":d,"kind":"Estimate","source":provider,"model":provider,"low":low,"high":high});
    let value = json!({"operation":"value","asset":a,"day":d,"source":"Median"});
    assert!(book(&mut c, d)["worth"].is_null());
    run(&mut c, estimate("Homes.co.nz", "300000", "320000"));
    run(&mut c, estimate("Trade Me", "350000", "370000"));
    assert!(preview(&mut c, value.clone()).is_err());
    run(&mut c, estimate("Model B", "480000", "520000"));
    let review = preview(&mut c, value.clone()).unwrap();
    assert_eq!(review["effect"]["snapshot"]["value_cents"], 43000000);
    assert_eq!(review["effect"]["spread"], 14000000);
    assert_eq!(review["effect"]["divergent"], true);
    assert!(
        call(
            &mut c,
            0,
            json!({"type":"save_asset_change","reviewed":review,"approve":false})
        )
        .is_err()
    );
    for t in ["Settled sale", "Rating valuation", "Market trend"] {
        let mut o = json!({"operation":"evidence","asset":a,"as_of":d,"kind":t,"source":"Local report","note":"Area A, Q1"});
        if t != "Market trend" {
            o["low"] = json!("10000")
        }
        run(&mut c, o);
    }
    assert!(save(&mut c, &review).is_err());
    assert!(book(&mut c, d)["worth"].is_null());
    run(&mut c, value);
    assert_eq!(book(&mut c, d)["worth"], 43000000);
    assert!(book(&mut c, "2027-01-03")["worth"].is_null());
    run(
        &mut c,
        json!({"operation":"value","asset":a,"day":"2027-01-05","amount":"420000.95","source":"Appraisal"}),
    );
    assert_eq!(book(&mut c, "2027-01-05")["worth"], 42000095);
    let late = book(&mut c, "2027-06-01");
    assert_eq!(late["assets"][0]["indicators"]["sources"], 0);
    assert_eq!(late["assets"][0]["indicators"]["stale"], 2);
    assert_eq!(late["assets"][0]["worth_evidence"]["status"], "stale");
    assert!(preview(&mut c, estimate("Z", "2", "1")).is_err());
    let mut bad = estimate("Z", "1", "1");
    bad["url"] = json!("https://site.invalid/value?key=test");
    assert!(preview(&mut c, bad).is_err());
}
fn post(c: &mut Connection, id: i64, n: &str) -> Value {
    dispatch(c,json!({"command":"add_entry","id":id,"date":"2027-01-11","payee":"Example lender","category":"Other","amount":n})).unwrap()["id"].clone()
}
#[test]
fn lender_evidence_adopts_debits_once_or_uses_posted_credit() {
    for posted in [true, false] {
        let mut c = db(":memory:").unwrap();
        let cash = account(&c, "Current", "Everyday", "2027-01-01", 100000).unwrap();
        let loan = open(&mut c, "Debt", "Loan", Some("5000"));
        let p = post(&mut c, cash, "-108.77");
        let i = post(&mut c, cash, "-41.23");
        let mut ch = json!({"operation":"repayment","account":cash,"entry_id":p,"interest_id":i,"category":"Interest","principal":"108.77","interest":"41.23",
    "credit":{"mode":"statement","loan":loan,"day":"2027-01-11","closing":"4891.22","source":"Fictional lender"}});
        assert!(preview(&mut c, ch.clone()).is_err());
        ch["credit"]["closing"] = json!("4891.23");
        if posted {
            let credit = post(&mut c, loan, "108.77");
            assert!(preview(&mut c, ch.clone()).is_err());
            ch["credit"] = json!({"mode":"posted","principal_id":credit});
        }
        let before = book(&mut c, "2027-01-11");
        let r = preview(&mut c, ch.clone()).unwrap();
        assert_eq!(book(&mut c, "2027-01-11"), before);
        let answer = save(&mut c, &r).unwrap();
        assert_eq!(save(&mut c, &r).unwrap()["replayed"], true);
        assert!(preview(&mut c, ch).is_err());
        let after = book(&mut c, "2027-01-11");
        assert_eq!(before["posted_cash"], 85000);
        assert_eq!(after["posted_cash"], 85000);
        assert_eq!(after["worth"], -404123);
        assert_eq!(
            c.query_row("SELECT COUNT(*) FROM entries", [], |r| r.get::<_, i64>(0))
                .unwrap(),
            3
        );
        assert_eq!(
            c.query_row(
                "SELECT SUM(cents) FROM entry_splits WHERE category!='Transfer'",
                [],
                |r| r.get::<_, i64>(0)
            )
            .unwrap(),
            -4123
        );
        dispatch(&mut c,json!({"command":"undo_loan","id":cash,"entry_id":p,"principal_id":answer["principal_id"]})).unwrap();
        assert_eq!(book(&mut c, "2027-01-11")["posted_cash"], 85000);
    }
}

#[test]
fn homes_insights_and_valocity_are_two_models_not_four_votes() {
    let mut c = db(":memory:").unwrap();
    let a = open(&mut c, "Fictional cottage", "Property", None);
    let observed = "2027-03-14";
    let d = "2027-02-01";
    for (label, url, amount) in [
        ("Trade Me", "https://www.trademe.co.nz/", "850000"),
        ("Homes", "https://homes.co.nz/", "850000"),
        ("OneRoof", "https://www.oneroof.co.nz/", "910000"),
    ] {
        run(
            &mut c,
            json!({"operation":"evidence","asset":a,"as_of":d,"observed":observed,"kind":"Estimate","source":label,"url":url,"low":amount}),
        );
    }
    run(
        &mut c,
        json!({"operation":"evidence","asset":a,"as_of":d,"observed":observed,"kind":"Rating valuation","source":"Hamilton council CV","low":"760000"}),
    );
    run(
        &mut c,
        json!({"operation":"evidence","asset":a,"as_of":d,"observed":observed,"kind":"Market trend","source":"Regional HPI","note":"Fictional Q4, flat"}),
    );
    assert_eq!(
        book(&mut c, "2027-03-13")["assets"][0]["indicators"]["sources"],
        0
    );
    let report = book(&mut c, observed);
    let x = &report["assets"][0]["indicators"];
    assert_eq!(x["sources"], 2);
    assert_eq!(x["median"], 88000000);
    assert_eq!(x["min"], 85000000);
    assert_eq!(x["max"], 91000000);
    assert_eq!(x["spread"], 6000000);
    assert_eq!(
        x["evidence"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|e| e["use"] == "Context only")
            .count(),
        2
    );
    assert!(report["worth"].is_null());
    // Effective age governs inclusion even though the observation is newer.
    assert_eq!(
        book(&mut c, "2027-05-02")["assets"][0]["indicators"]["sources"],
        2
    );
    assert_eq!(
        book(&mut c, "2027-05-03")["assets"][0]["indicators"]["sources"],
        0
    );
    assert!(preview(&mut c,json!({"operation":"evidence","asset":a,"as_of":observed,"observed":d,"kind":"Estimate","source":"OneRoof","low":"1"})).is_err());
    run(
        &mut c,
        json!({"operation":"evidence","asset":a,"as_of":"2027-03-15","kind":"Estimate","source":"Valocity","low":"920000"}),
    );
    let b = book(&mut c, "2027-03-15");
    assert_eq!(b["assets"][0]["indicators"]["sources"], 2);
    assert_eq!(b["assets"][0]["indicators"]["median"], 88500000);
}
#[test]
fn stale_approval_and_failed_allocation_leave_no_lender_credit() {
    let mut c = db(":memory:").unwrap();
    let cash = account(&c, "Current", "Everyday", "2027-01-01", 100000).unwrap();
    let loan = open(&mut c, "Debt", "Loan", Some("5000"));
    let p = post(&mut c, cash, "-120");
    let change = json!({"operation":"repayment","account":cash,"entry_id":p,"category":"Interest","principal":"100","interest":"20",
    "credit":{"mode":"statement","loan":loan,"day":"2027-01-11","closing":"4900","source":"Example statement"}});
    let first = preview(&mut c, change.clone()).unwrap();
    post(&mut c, cash, "-1");
    assert!(save(&mut c, &first).is_err());
    let next = preview(&mut c, change.clone()).unwrap();
    c.execute_batch("CREATE TEMP TRIGGER simulate_failure BEFORE INSERT ON loan_payments BEGIN SELECT RAISE(ABORT,'fixture fault'); END;").unwrap();
    assert!(save(&mut c, &next).is_err());
    assert_eq!(
        c.query_row(
            "SELECT COUNT(*) FROM entries WHERE account_id=?1",
            [loan],
            |r| r.get::<_, i64>(0)
        )
        .unwrap(),
        0
    );
    c.execute_batch("DROP TRIGGER simulate_failure").unwrap();
    assert_eq!(preview(&mut c, change).unwrap(), next);
    save(&mut c, &next).unwrap();
    assert_eq!(book(&mut c, "2027-01-11")["worth"], -402100);
}
