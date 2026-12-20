use super::{call, db};
use crate::dispatch;
use rusqlite::Connection;
use serde_json::{Value, json};

fn fixture() -> Connection {
    let mut c = db(":memory:").unwrap();
    dispatch(&mut c,json!({"command":"new_account","name":"Example checking","institution":"Bridge Bank","kind":"Everyday","date":"2026-12-10","amount":"2000"})).unwrap();
    bill(&mut c, "Insurance", "2026-12-19");
    c
}
fn bill(c: &mut Connection, name: &str, start: &str) {
    dispatch(c,json!({"command":"save_bill","id":1,"name":name,"start":start,"end":"","source":"once","bill_id":0,
        "frequency":"monthly","category":"Insurance","amount":"-300"})).unwrap();
}
fn view(c: &mut Connection, as_of: &str) -> Value {
    call(c, 1, json!({"type":"bill_check","as_of":as_of})).unwrap()["check"].clone()
}
fn request(v: &Value, decision: Value) -> Value {
    json!({"type":"update_bill_check","as_of":v["as_of"],"stamp":v["stamp"],"approve":true,"decision":decision})
}
fn import(c: &mut Connection, entries: &str) -> Vec<i64> {
    let text = format!("Date,Unique Id,Payee,Amount\n{entries}");
    let draft = call(
        c,
        1,
        json!({"type":"draft_import","format":"csv","text":text}),
    )
    .unwrap();
    let indices: Vec<usize> = draft["rows"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .filter(|(_, r)| r["status"] != "duplicate")
        .map(|(i, _)| i)
        .collect();
    if indices.is_empty() {
        return vec![];
    }
    let commit = json!({"type":"commit","token":draft["token"],"rows":indices,"approve":true});
    let result = call(c, 1, commit.clone()).unwrap();
    assert_eq!(result, call(c, 1, commit).unwrap());
    serde_json::from_value(result["entry_ids"].clone()).unwrap()
}
const DAY: &str = "2026-12-18";
const PAY: &str = "2026-12-18,safe-01,Insurance,-300.00";

fn statement(c: &mut Connection, bank: &str, available: &str) {
    let text = format!(
        "<OFX><STMTRS><CURDEF>NZD<BANKTRANLIST><STMTTRN><DTPOSTED>20261218<FITID>debit-1<TRNAMT>-5.00<NAME>Coffee</STMTTRN></BANKTRANLIST>+         <LEDGERBAL><BALAMT>{bank}<DTASOF>20261218</LEDGERBAL>{available}</STMTRS></OFX>"
    );
    let draft = call(
        c,
        1,
        json!({"type":"draft_import","format":"ofx","text":text}),
    )
    .unwrap();
    call(
        c,
        1,
        json!({"type":"commit","token":draft["token"],"rows":[0],"approve":true}),
    )
    .unwrap();
}

#[test]
fn available_cash_is_separate_and_only_for_a_current_matching_bank_close() {
    let mut c = fixture();
    statement(
        &mut c,
        "1995.00",
        "<AVAILBAL><BALAMT>1975.01<DTASOF>20261218</AVAILBAL>",
    );
    let v = view(&mut c, DAY);
    assert_eq!(v["balance"], 199500);
    assert_eq!(v["cash_after_bills"], 169500);
    assert_eq!(v["available_balance"], 197501);
    assert_eq!(v["available_after_bills"], 167501);
    assert!(view(&mut c, "2026-12-19")["available_after_bills"].is_null());
    let change = request(&v, json!({"kind":"seen","key":v["open"][0]["key"]}));
    let marked = call(&mut c, 1, change).unwrap();
    assert_eq!(marked["check"]["reserved"], 30000);
    assert_eq!(marked["check"]["cash_after_bills"], 169500);
    assert!(marked["check"]["available_after_bills"].is_null());
}

#[test]
fn exclude_stale_ambiguous_credit_or_overlapping_available_figures() {
    for (ledger, extra) in [
        ("1995", "<AVAILBAL><BALAMT>1800<DTASOF>20261217</AVAILBAL>"),
        ("1995", "<AVAILBAL><BALAMT>2400<DTASOF>20261218</AVAILBAL>"),
        ("1995", "<AVAILBAL><BALAMT>1695<DTASOF>20261218</AVAILBAL>"),
        ("1995", "<AVAILBAL><BALAMT>1710</AVAILBAL>"),
        ("1995", "<AVAILBAL><BALAMT>error<DTASOF>20261218</AVAILBAL>"),
        (
            "1995",
            "<AVAILBAL><BALAMT>1800<BALAMT>1810<DTASOF>20261218</AVAILBAL>",
        ),
        ("1994", "<AVAILBAL><BALAMT>1800<DTASOF>20261218</AVAILBAL>"),
    ] {
        let mut c = fixture();
        statement(&mut c, ledger, extra);
        let v = view(&mut c, DAY);
        assert_eq!(v["cash_after_bills"], 169500);
        assert!(v["available_after_bills"].is_null(), "{extra}");
    }
}

#[test]
fn seen_then_bank_then_confirm_exactly_once() {
    let mut c = fixture();
    let start = view(&mut c, DAY);
    assert_eq!(start["balance_date"], "2026-12-10");
    assert_eq!(start["cash_after_bills"], 170000);
    let key = &start["open"][0]["key"];
    let seen = request(&start, json!({"kind":"seen","key":key}));
    let mut rejected = seen.clone();
    rejected["approve"] = json!(false);
    assert!(call(&mut c, 1, rejected).is_err());
    let marked = call(&mut c, 1, seen.clone()).unwrap()["check"].clone();
    assert_eq!(marked["balance"], 200000);
    assert_eq!(marked["reserved"], 30000);
    assert_eq!(marked["cash_after_bills"], 170000);
    assert_eq!(marked["open"][0]["status"], "seen");
    assert!(call(&mut c, 1, seen).is_err());
    for table in ["entries", "bill_review", "statements", "cleared"] {
        assert_eq!(
            c.query_row(&format!("SELECT count(*) FROM {table}"), [], |r| r
                .get::<_, i64>(0))
                .unwrap(),
            0
        )
    }
    let entry = import(&mut c, PAY)[0];
    let v = view(&mut c, DAY);
    assert_eq!(v["status"], "provisional");
    assert_eq!(v["balance"], 170000);
    assert_eq!(v["cash_after_bills"], 170000);
    assert_eq!(v["paid"], json!([]));
    let confirm = request(
        &v,
        json!({"kind":"confirm","key":key,"entry_id":entry,"accept_change":false}),
    );
    assert_eq!(
        call(&mut c, 1, confirm.clone()).unwrap()["check"]["paid"][0]["actual"],
        30000
    );
    assert!(call(&mut c, 1, confirm).is_err());
    assert!(import(&mut c, PAY).is_empty());
    let after = view(&mut c, DAY);
    assert_eq!(after["open"], json!([]));
    assert_eq!(after["paid"].as_array().unwrap().len(), 1);
    assert_eq!(after["cash_after_bills"], 170000);
    let next = view(&mut c, "2027-01-18");
    assert_eq!(next["open"][0]["due"], "2027-01-19");
    assert_eq!(next["reserved"], 30000);
    assert_eq!(next["paid"], json!([]));
    let forecast = call(
        &mut c,
        1,
        json!({"type":"payday","as_of":DAY,"payday":"2027-01-18","buffer":"0"}),
    )
    .unwrap();
    assert_eq!(forecast["estimate"]["reserved"], 0);
    let undo = request(&after, json!({"kind":"undo","key":key}));
    assert_eq!(
        call(&mut c, 1, undo).unwrap()["check"]["status"],
        "provisional"
    );
    assert_eq!(view(&mut c, DAY)["balance"], 170000);
}

#[test]
fn a_debit_paid_before_the_next_payday_belongs_to_the_posted_cycle_only() {
    let mut c = fixture();
    let entry = import(&mut c, PAY)[0];
    let v = view(&mut c, DAY);
    let link = request(
        &v,
        json!({"kind":"confirm","key":v["open"][0]["key"],"entry_id":entry,"accept_change":false}),
    );
    let linked = call(&mut c, 1, link).unwrap();
    let dates = request(
        &linked["check"],
        json!({"kind":"dates","start":"2026-12-15","next":"2026-12-19"}),
    );
    let current = call(&mut c, 1, dates).unwrap();
    assert_eq!(current["check"]["paid_total"], 30000);
    assert_eq!(current["check"]["cash_after_bills"], 170000);
    let next = view(&mut c, "2026-12-19");
    assert_eq!(next["paid"], json!([]));
    assert_eq!(next["open"], json!([]));
    assert_eq!(next["cash_after_bills"], 170000);
}

#[test]
fn ambiguous_or_changed_amount_withholds_total_and_rejects_stale_choice() {
    let mut c = fixture();
    let first = import(&mut c, PAY)[0];
    let v = view(&mut c, DAY);
    let confirm =
        json!({"kind":"confirm","key":v["open"][0]["key"],"entry_id":first,"accept_change":false});
    import(&mut c, "2026-12-17,safe-02,Insurance,-300.00");
    assert!(call(&mut c, 1, request(&v, confirm.clone())).is_err());
    let ambiguous = view(&mut c, DAY);
    assert_eq!(ambiguous["open"][0]["choices"].as_array().unwrap().len(), 2);
    assert!(ambiguous["cash_after_bills"].is_null());
    let confirmed = call(&mut c, 1, request(&ambiguous, confirm)).unwrap();
    assert_eq!(confirmed["check"]["cash_after_bills"], 140000);
    assert_eq!(confirmed["check"]["paid"][0]["entry_id"], first);
    let mut c = fixture();
    let entry = import(&mut c, "2026-12-18,variable-1,Insurance,-243.67")[0];
    let v = view(&mut c, DAY);
    assert!(v["cash_after_bills"].is_null());
    assert_eq!(v["open"][0]["status"], "review");
    dispatch(&mut c,json!({"command":"categorize_selected","id":1,"entry_ids":[entry],"category":"Insurance","remember":false})).unwrap();
    let v = view(&mut c, DAY);
    let mut req = request(
        &v,
        json!({"kind":"confirm","key":v["open"][0]["key"],"entry_id":entry,"accept_change":false}),
    );
    assert!(call(&mut c, 1, req.clone()).is_err());
    req["decision"]["accept_change"] = json!(true);
    let paid = call(&mut c, 1, req).unwrap();
    assert_eq!(paid["check"]["cash_after_bills"], 175633);
    assert_eq!(paid["check"]["paid_total"], 24367);
    assert_eq!(view(&mut c, "2027-01-18")["reserved"], 30000);
}

#[test]
fn chosen_dates_overdue_undo_and_shared_candidate() {
    let mut c = fixture();
    let v = view(&mut c, DAY);
    let dates = request(
        &v,
        json!({"kind":"dates","start":"2026-12-15","next":"2026-12-19"}),
    );
    assert_eq!(call(&mut c, 1, dates).unwrap()["check"]["reserved"], 0);
    let due = view(&mut c, "2026-12-19");
    assert_eq!(due["start"], "2026-12-19");
    let mark = request(&due, json!({"kind":"seen","key":due["open"][0]["key"]}));
    call(&mut c, 1, mark).unwrap();
    let later = view(&mut c, "2027-01-18");
    assert_eq!(later["open"][0]["carried"], true);
    assert_eq!(later["open"][0]["status"], "seen");
    assert_eq!(later["reserved"], 60000);
    let undo = request(&later, json!({"kind":"undo","key":later["open"][0]["key"]}));
    assert_eq!(
        call(&mut c, 1, undo).unwrap()["check"]["open"][0]["status"],
        "due"
    );
    let mut c = fixture();
    bill(&mut c, "Insurance", "2026-12-20");
    import(&mut c, PAY);
    let disputed = view(&mut c, DAY);
    assert_eq!(disputed["open"][0]["status"], "review");
    assert_eq!(disputed["open"][1]["status"], "review");
    assert!(disputed["cash_after_bills"].is_null());
}
