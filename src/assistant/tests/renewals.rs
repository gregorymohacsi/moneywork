use super::*;
use crate::{account, dispatch};

fn ask(c: &mut Connection, account: i64, as_of: &str) -> Value {
    call(c, account, json!({"type":"weekly_review","as_of":as_of})).unwrap()["review"].take()
}

fn ledger() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Sample cash", "Everyday", "2026-01-01", 500000).unwrap();
    account(&c, "Elsewhere", "Savings", "2026-01-01", 500000).unwrap();
    c
}

fn post(
    c: &mut Connection,
    account: i64,
    day: &str,
    amount: &str,
    payee: &str,
    category: &str,
) -> i64 {
    dispatch(
        c,
        json!({"command":"add_entry","id":account,"date":day,"payee":payee,
       "amount":amount,"category":category}),
    )
    .unwrap()["id"]
        .as_i64()
        .unwrap()
}

fn clear(c: &mut Connection, through: &str, ids: &[i64]) {
    let balance: i64 = c
        .query_row(
            "SELECT 500000+sum(cents) FROM entries WHERE account_id=1",
            [],
            |r| r.get(0),
        )
        .unwrap();
    dispatch(c,json!({"command":"finish_statement","id":1,"start":"2026-01-01","end":through,"opening":"5000",
        "closing":format!("{}.{:02}",balance/100,balance%100),"cleared":ids})).unwrap();
}

const DAYS: [&str; 3] = ["2027-01-15", "2027-02-15", "2027-03-15"];
fn trio(c: &mut Connection, category: &str, days: [&str; 3], amounts: [&str; 3]) -> Vec<i64> {
    (0..3)
        .map(|i| post(c, 1, days[i], amounts[i], "Example cover", category))
        .collect()
}

#[test]
fn renewal_is_one_conditional_estimate_with_exact_account_evidence() {
    let mut c = ledger();
    let ids = trio(&mut c, "Insurance", DAYS, ["-90", "-90", "-102"]);
    post(&mut c, 2, DAYS[2], "-444", "Example cover", "Insurance");
    assert_eq!(ask(&mut c, 1, "2027-03-16")["open_count"], 0);
    clear(&mut c, "2027-03-16", &ids);
    post(
        &mut c,
        1,
        "2027-04-15",
        "-102",
        "Example cover",
        "Insurance",
    );
    c.execute_batch("PRAGMA query_only=ON").unwrap();
    assert_eq!(ask(&mut c, 1, "2027-03-15")["open_count"], 0);
    assert_eq!(ask(&mut c, 2, "2027-03-16")["open_count"], 0);
    let r = ask(&mut c, 1, "2027-03-16");
    assert_eq!(r, ask(&mut c, 1, "2027-03-16"));
    assert_eq!(r["open_count"], 1);
    let item = &r["open"][0];
    assert_eq!(item["status"], "possible_increase");
    assert_eq!(item["entry_id"], ids[2]);
    assert_eq!(item["cents"], 1200);
    let watch = &item["price_watch"];
    assert_eq!(watch["increase_cents"], 1200);
    assert_eq!(watch["payments_in_year"], 10);
    assert_eq!(watch["calendar_year_extra_cents"], 12000);
    assert_eq!(watch["annualized_extra_cents"], 14400);
    for (i, id) in ids.iter().enumerate() {
        assert_eq!(watch["evidence"][i]["entry_id"], *id);
        assert_eq!(watch["evidence"][i]["evidence_type"], "cleared");
    }
    assert_eq!(ask(&mut c, 1, "2027-03-22")["open_count"], 0);
    assert_eq!(ask(&mut c, 1, "2027-04-16")["open_count"], 0);
}

#[test]
fn renewal_attaches_to_overdue_without_changing_matched_or_skipped_occurrences() {
    let mut c = ledger();
    let bill=dispatch(&mut c,json!({"command":"save_bill","source":"once","bill_id":0,"id":1,"name":"Policy","start":DAYS[0],
        "end":"","amount":"-90","category":"Insurance","frequency":"monthly"})).unwrap()["id"].clone();
    let ids = trio(&mut c, "Insurance", DAYS, ["-90", "-90", "-102"]);
    for i in 0..2 {
        dispatch(&mut c,json!({"command":"match_bill","id":1,"bill_id":bill,"date":DAYS[i],"source":"recurring","name":"Policy","cents":-9000,"entry_id":ids[i]})).unwrap();
    }
    clear(&mut c, "2027-03-15", &ids);
    let day = ask(&mut c, 1, DAYS[2]);
    assert_eq!(day["open_count"], 1);
    assert_eq!(day["open"][0]["kind"], "price_change");
    let r = ask(&mut c, 1, "2027-03-16");
    assert_eq!(r["open_count"], 1);
    let item = &r["open"][0];
    assert_eq!(item["kind"], "bill");
    assert_eq!(item["bill_id"], bill);
    assert_eq!(item["cents"], -9000);
    assert_eq!(item["status"], "overdue");
    assert!(item["matched_entry_id"].is_null());
    assert_eq!(item["price_watch"]["previous_bill_id"], bill);
    assert_eq!(item["price_watch"]["evidence"][2]["entry_id"], ids[2]);
    assert_eq!(
        ask(&mut c, 1, "2027-02-16")["resolved"][0]["status"],
        "matched"
    );
    dispatch(&mut c,json!({"command":"skip_bill","id":1,"bill_id":bill,"date":DAYS[2],"source":"recurring","name":"Policy","cents":-9000})).unwrap();
    let skipped = ask(&mut c, 1, "2027-03-16");
    assert_eq!(skipped["resolved"][0]["status"], "skipped");
    assert_eq!(skipped["open_count"], 1);
    assert_eq!(skipped["open"][0]["kind"], "price_change");
}

#[test]
fn renewal_rejects_variable_ambiguous_or_unconfirmed_patterns() {
    for (cat, days, amounts, extra) in [
        ("Utilities / Power", DAYS, ["-90", "-90", "-102"], ""),
        ("Insurance", DAYS, ["-90", "-89", "-102"], ""),
        ("Insurance", DAYS, ["-90", "-90", "-90"], ""),
        ("Insurance", DAYS, ["-90", "-90", "-87"], ""),
        ("Insurance", DAYS, ["-90", "-90", "-102"], "duplicate"),
        ("Insurance", DAYS, ["-90", "-90", "-102"], "refund"),
        ("Insurance", DAYS, ["-90", "-90", "-102"], "older variation"),
        ("Insurance", DAYS, ["-90", "-90", "-102"], "split"),
        (
            "Insurance",
            ["2026-12-15", DAYS[1], DAYS[2]],
            ["-90", "-90", "-102"],
            "",
        ),
        (
            "Insurance",
            [DAYS[0], "2027-02-04", DAYS[2]],
            ["-90", "-90", "-102"],
            "",
        ),
    ] {
        let mut c = ledger();
        let mut ids = trio(&mut c, cat, days, amounts);
        match extra {
            "duplicate" => ids.push(post(&mut c, 1, DAYS[2], "-102", "Example cover", cat)),
            "refund" => ids.push(post(&mut c, 1, DAYS[2], "12", "Example cover", cat)),
            "older variation" => {
                ids.push(post(&mut c, 1, "2026-12-15", "-77", "Example cover", cat))
            }
            "split" => {
                dispatch(&mut c,json!({"command":"save_split","id":1,"entry_id":ids[2],"revision":0,
                 "parts":[{"category":"Insurance","amount":"90"},{"category":"Other","amount":"12"}]})).unwrap();
            }
            _ => {}
        }
        clear(&mut c, "2027-03-15", &ids);
        assert_eq!(
            ask(&mut c, 1, "2027-03-16")["open_count"],
            0,
            "{cat} {days:?} {amounts:?} {extra}"
        );
    }
}

#[test]
fn renewal_calendar_limits_and_cents_survive_month_ends() {
    for (days, year_cost) in [
        (["2027-01-31", "2027-02-28", "2027-03-31"], 10),
        (["2026-11-30", "2026-12-31", "2027-01-31"], 12),
        (["2027-10-31", "2027-11-30", "2027-12-31"], 1),
    ] {
        let mut c = ledger();
        let ids = trio(&mut c, "Insurance", days, ["-90.99", "-90.99", "-91"]);
        clear(&mut c, days[2], &ids);
        let review = ask(&mut c, 1, days[2]);
        let w = &review["open"][0]["price_watch"];
        assert_eq!(w["calendar_year_extra_cents"], year_cost);
        assert_eq!(w["annualized_extra_cents"], 12);
    }
}

#[test]
fn renewal_reviewed_import_needs_explicit_review_and_preserves_the_posting_status() {
    let mut c = ledger();
    let draft=call(&mut c,1,json!({"type":"draft_import","source_name":"Fiction.csv","format":"csv",
       "text":"Date,Unique Id,Payee,Amount\n2027-03-15,m,Sample cover,-102\n2027-02-15,f,Sample cover,-90\n2027-01-15,j,Sample cover,-90"})).unwrap();
    let ids = call(
        &mut c,
        1,
        json!({"type":"commit","token":draft["token"],"rows":[0,1,2],"approve":true}),
    )
    .unwrap()["entry_ids"]
        .clone();
    for id in ids.as_array().unwrap() {
        dispatch(
            &mut c,
            json!({"command":"categorize","id":1,"entry_id":id,"category":"Insurance"}),
        )
        .unwrap();
    }
    let before = ask(&mut c, 1, "2027-03-17");
    assert_eq!(before["open_count"], 3);
    assert!(
        before["open"]
            .as_array()
            .unwrap()
            .iter()
            .all(|item| item["status"] == "pending" && item.get("price_watch").is_none())
    );
    let batch = call(&mut c, 1, json!({"type":"statement_batch","batch_id":1})).unwrap();
    call(&mut c,1,json!({"type":"review_statement_rows","batch_id":1,"entry_ids":ids,"revision":batch["batch"]["revision"],"approve":true})).unwrap();
    let after = ask(&mut c, 1, "2027-03-17");
    assert_eq!(after["open_count"], 1);
    let watch = &after["open"][0]["price_watch"];
    assert_eq!(watch["annualized_extra_cents"], 14400);
    assert_eq!(watch["evidence"][2]["evidence_type"], "reviewed_import");
    assert_eq!(after["resolved"][0]["status"], "reviewed");
    assert_eq!(after["resolved"][0]["entry_id"], watch["change_entry_id"]);
    assert!(after["resolved"][0].get("price_watch").is_none());
}

#[test]
fn renewal_nested_labels_obey_pilot_cap_and_transfers_are_excluded() {
    let mut c = ledger();
    let name = "Example club ".repeat(12);
    let category = "Membership".repeat(15);
    let mut ids = Vec::new();
    for (i, day) in DAYS.iter().enumerate() {
        let amount = if i == 2 { "-102" } else { "-90" };
        ids.push(post(&mut c, 1, day, amount, &name, &category));
        dispatch(
            &mut c,
            json!({"command":"transfer","from":1,"to":2,"date":day,"amount":&amount[1..]}),
        )
        .unwrap();
        ids.push(
            c.query_row("SELECT max(id) FROM entries WHERE account_id=1", [], |r| {
                r.get(0)
            })
            .unwrap(),
        );
    }
    clear(&mut c, "2027-03-17", &ids);
    let limited = crate::weekly_review::read(&c, 1, "2027-03-17")
        .unwrap()
        .limit_evidence(20, |s| s.chars().take(120).collect());
    let r = json!(limited);
    assert_eq!(r["open_count"], 1);
    for label in ["payee", "category"] {
        assert_eq!(
            r["open"][0]["price_watch"][label]
                .as_str()
                .unwrap()
                .chars()
                .count(),
            120
        );
    }
}
