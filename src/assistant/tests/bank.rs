use super::call;
use crate::{account, db, register};
use rusqlite::Connection;
use serde_json::{Value, json};

fn seed() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Fictional everyday", "Everyday", "2026-01-01", 100000).unwrap();
    account(&c, "Fictional savings", "Savings", "2026-01-01", 0).unwrap();
    c
}
fn akahu() -> Value {
    json!({"source":"akahu","account":"acc_test","connection":"conn_synthetic","provider":"ASB","currency":"NZD",
        "from":"2026-01-01","through":"2026-01-31","checked_at":"2026-02-01T01:00:00Z","balance_at":"2026-01-31T10:00:00Z",
        "transactions_at":"2026-01-31T11:00:00Z","balance":"1472.27","items":[
        {"transaction_id":"trans_same","description":"Example coffee","date":"2026-01-17","amount":"-12.34"},
        {"transaction_id":"trans_other","description":"Example transit","date":"2026-01-17","amount":"-12.34"},
        {"transaction_id":"trans_pay","description":"Example salary","date":"2026-01-18","amount":"500.00"},
        {"transaction_id":"trans_fee","description":"Example fee","date":"2026-01-20","amount":"-3.05"}]})
}
fn ofx() -> Value {
    json!({"source":"ofx","source_name":"Fictional.ofx","format":"ofx","text":
        "<OFX><STMTRS><CURDEF>NZD<STMTTRN><DTPOSTED>20260117<FITID>trans_same<TRNAMT>-12.34<NAME>Example espresso</STMTTRN><STMTTRN><DTPOSTED>20260117<FITID>pay<TRNAMT>500<NAME>Payroll</STMTTRN></STMTRS></OFX>"})
}
fn regular(c: &mut Connection) {
    let v = ofx();
    let t = call(
        c,
        1,
        json!({"type":"draft_import","format":"ofx","text":v["text"]}),
    )
    .unwrap();
    call(
        c,
        1,
        json!({"type":"commit","token":t["token"],"approve":true,"rows":[0,1]}),
    )
    .unwrap();
}
fn read(c: &mut Connection, s: &Value) -> Value {
    call(c, 1, json!({"type":"preview_bank_import","statement":s})).unwrap()["review"].clone()
}
fn apply(s: &Value, r: &Value, decisions: Value) -> Value {
    json!({"type":"commit_bank_import","statement":s,"review":r,"decisions":decisions,"approve":true})
}
fn post(i: usize) -> Value {
    json!({"index":i,"decision":"post","confirm_separate":true})
}
fn link(i: usize, id: i64) -> Value {
    json!({"index":i,"decision":"link","entry_id":id})
}
fn count(c: &Connection, sql: &str) -> i64 {
    c.query_row(sql, [], |r| r.get(0)).unwrap()
}
#[test]
fn institution_is_independent_of_bank_identity_and_duplicate_provenance() {
    let mut c = seed();
    let statement = akahu();
    let initial = read(&mut c, &statement);
    call(&mut c, 1, apply(&statement, &initial, json!([post(0), post(1), post(2), post(3)]))).unwrap();
    let status = call(&mut c, 1, json!({"type":"asb_status"})).unwrap();
    assert!(!status["status"]["mapping"].is_null());
    let details = call(&mut c, 1, json!({"type":"account_institution"})).unwrap();
    assert!(details["details"]["institution"].is_null());
    let before = read(&mut c, &statement);
    let change = call(&mut c, 1, json!({"type":"preview_institution","institution":"Sample mutual"})).unwrap();
    call(&mut c, 1, json!({"type":"save_institution","reviewed":change["review"],"approve":true})).unwrap();
    assert_eq!(status, call(&mut c, 1, json!({"type":"asb_status"})).unwrap());
    assert_eq!(before, read(&mut c, &statement));
}

#[test]
fn ofx_first_aliases_are_one_to_one_and_exact_cents() {
    let mut c = seed();
    regular(&mut c);
    let s = akahu();
    let r = read(&mut c, &s);
    assert_eq!(r["rows"][0]["status"], "possible_duplicate");
    assert_eq!(r["rows"][1]["status"], "possible_duplicate");
    assert_eq!(r["candidates"][0][0]["payee"], "Example espresso");
    assert_eq!(r["candidates"][2][0]["date"], "2026-01-17");
    for actions in [
        json!([link(0, 1), link(1, 1)]),
        json!([post(1), post(1)]),
        json!([link(0, 2)]),
        json!([{"index":1,"decision":"post"}]),
    ] {
        assert!(call(&mut c, 1, apply(&s, &r, actions)).is_err());
        assert_eq!(
            count(
                &c,
                "SELECT count(*) FROM sqlite_master WHERE name='asb_mapping'"
            ),
            0
        );
        assert_eq!(register(&c, 1).unwrap()["balance"], 148766);
    }
    let a = apply(&s, &r, json!([link(0, 1), post(1), link(2, 2), post(3)]));
    assert!(call(&mut c, 2, a.clone()).is_err());
    let receipt = call(&mut c, 1, a.clone()).unwrap();
    assert_eq!(receipt["result"]["linked_ids"], json!([1, 2]));
    assert!(call(&mut c, 1, a).is_err());
    assert_eq!(register(&c, 1).unwrap()["balance"], 147227);
    assert_eq!(
        count(&c, "SELECT count(*) FROM entries WHERE cents=-1234"),
        2
    );
    assert_eq!(count(&c, "SELECT count(*) FROM import_batches"), 2);
    for f in [&s, &ofx()] {
        assert!(
            read(&mut c, f)["rows"]
                .as_array()
                .unwrap()
                .iter()
                .all(|v| v["status"] == "duplicate")
        );
    }
    let other = call(&mut c, 2, json!({"type":"asb_status"})).unwrap();
    assert!(other["status"]["mapping"].is_null());
    assert!(!other.to_string().contains("acc_test"));
    assert!(
        call(
            &mut c,
            2,
            json!({"type":"preview_bank_import","statement":s})
        )
        .is_err()
    );
}
#[test]
fn akahu_first_preserves_both_charges_and_conflicting_source_ids() {
    let mut c = seed();
    let mut s = akahu();
    let r = read(&mut c, &s);
    assert_eq!(r["rows"][1]["status"], "possible_duplicate");
    call(
        &mut c,
        1,
        apply(&s, &r, json!([post(0), post(1), post(2), post(3)])),
    )
    .unwrap();
    let mut f = ofx();
    let r = read(&mut c, &f);
    assert_eq!(r["candidates"][0].as_array().unwrap().len(), 2);
    assert_eq!(r["rows"][0]["status"], "possible_duplicate");
    let cmd = apply(&f, &r, json!([link(0, 1), link(1, 3)]));
    call(&mut c, 1, cmd.clone()).unwrap();
    assert!(call(&mut c, 1, cmd).is_err());
    assert_eq!(read(&mut c, &f)["rows"][0]["status"], "duplicate");
    f["text"] = json!(f["text"].as_str().unwrap().replace("espresso", "changed"));
    assert_eq!(read(&mut c, &f)["rows"][0]["status"], "conflicting ID");
    s["items"][0]["amount"] = json!("-12.35");
    assert_eq!(read(&mut c, &s)["rows"][0]["status"], "conflicting ID");
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"draft_import","format":"ofx","text":f["text"]})
        )
        .is_err()
    );
    s["account"] = json!("acc_different");
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"preview_bank_import","statement":s})
        )
        .is_err()
    );
    assert_eq!(count(&c, "SELECT count(*) FROM import_batches"), 1);
    assert_eq!(register(&c, 1).unwrap()["balance"], 147227);
}
#[test]
fn malformed_unapproved_stale_and_interrupted_bank_reads() {
    let mut c = seed();
    let s = akahu();
    let r = read(&mut c, &s);
    for (k, v) in [
        ("/items/0/amount", "12.345"),
        ("/items/1/transaction_id", "trans_same"),
        ("/currency", "AUD"),
        ("/provider", "Other"),
        ("/account", "other"),
        ("/through", "2026-02-01"),
        ("/items/0/date", "2025-12-31"),
        ("/balance_at", "2026-02-02T00:00:00Z"),
        ("/balance_at", "2026-01-30T00:00:00+13:00"),
    ] {
        let mut bad = s.clone();
        *bad.pointer_mut(k).unwrap() = json!(v);
        assert!(
            call(
                &mut c,
                1,
                json!({"type":"preview_bank_import","statement":bad})
            )
            .is_err()
        );
    }
    let approved = apply(&s, &r, json!([post(3)]));
    let mut denied = approved.clone();
    denied["approve"] = json!(false);
    assert!(call(&mut c, 1, denied).is_err());
    let mut changed = approved.clone();
    changed["review"]["net"] = json!(0);
    assert!(call(&mut c, 1, changed).is_err());
    c.execute_batch("CREATE TEMP TRIGGER fail_import BEFORE INSERT ON import_batches BEGIN SELECT RAISE(ABORT,'fictional');END;").unwrap();
    assert!(call(&mut c, 1, approved.clone()).is_err());
    assert_eq!(register(&c, 1).unwrap()["balance"], 100000);
    assert_eq!(
        count(
            &c,
            "SELECT count(*) FROM sqlite_master WHERE name='bank_links'"
        ),
        0
    );
    c.execute_batch("DROP TRIGGER fail_import").unwrap();
    regular(&mut c);
    assert!(call(&mut c, 1, approved).is_err());
    assert_eq!(count(&c, "SELECT count(*) FROM entries"), 2);
}

#[test]
fn mapped_scope_stale_source_and_old_file_draft_cannot_bypass_review() {
    let mut c = seed();
    regular(&mut c);
    let text = ofx()["text"]
        .as_str()
        .unwrap()
        .replace("trans_same", "new_file_id");
    let draft = call(
        &mut c,
        1,
        json!({"type":"draft_import","format":"ofx","text":text}),
    )
    .unwrap();
    let s = akahu();
    let reviewed = read(&mut c, &s);
    // A link-only approval changes no ledger posting revision.
    call(&mut c, 1, apply(&s, &reviewed, json!([link(0, 1)]))).unwrap();
    assert!(call(&mut c,1,json!({"type":"commit","token":draft["token"],"rows":[0],"approve":true,"confirm_duplicates":true})).is_err());
    let other = call(&mut c, 2, json!({"type":"asb_status"})).unwrap();
    assert_eq!(
        other["status"],
        json!({"mapping":null,"eligible":false,"generation":0})
    );
    assert!(
        call(
            &mut c,
            2,
            json!({"type":"preview_bank_import","statement":s})
        )
        .is_err()
    );
    for (field, value) in [
        ("account", "acc_different"),
        ("connection", "conn_other"),
        ("checked_at", "2026-02-01T00:00:00Z"),
        ("balance_at", "2026-01-30T10:00:00Z"),
        ("transactions_at", "2026-01-30T11:00:00Z"),
    ] {
        let mut changed = s.clone();
        changed[field] = json!(value);
        assert!(
            call(
                &mut c,
                1,
                json!({"type":"preview_bank_import","statement":changed})
            )
            .is_err()
        );
    }
    assert_eq!(register(&c, 1).unwrap()["balance"], 148766);
    assert_eq!(count(&c, "SELECT count(*) FROM import_batches"), 1);
    assert_eq!(count(&c, "SELECT count(*) FROM bank_links"), 1);
}
