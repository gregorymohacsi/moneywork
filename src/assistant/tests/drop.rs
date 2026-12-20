use super::*;
fn db2() -> Connection {
    let c = db(":memory:").unwrap();
    for name in ["Everyday", "Savings"] {
        crate::account(&c, name, "Everyday", "2026-11-01", 100000).unwrap();
    }
    c
}
fn input(start: &str, end: &str, day: &str) -> Value {
    let row = if day.is_empty() {
        String::new()
    } else {
        format!("<STMTTRN><DTPOSTED>{day}<FITID>{day}<NAME>Sample Power<TRNAMT>-102.00</STMTTRN>")
    };
    let raw = format!(
        "<OFX><STMTRS><CURDEF>NZD<BANKTRANLIST><DTSTART>{start}<DTEND>{end}{row}</BANKTRANLIST><LEDGERBAL><DTASOF>20261217<BALAMT>1000.00</LEDGERBAL></STMTRS></OFX>"
    );
    json!({"format":"ofx","text":raw,"source_name":"Fictional.ofx"})
}
fn preview(c: &mut Connection, mut x: Value) -> Value {
    x["type"] = json!("preview_import");
    call(c, 1, x).unwrap()["review"].clone()
}
fn post(c: &mut Connection, mut x: Value) -> Value {
    x["type"] = json!("draft_import");
    let draft = call(c, 1, x).unwrap();
    let approve = json!({"type":"commit","approve":true,"token":draft["token"],"rows":[0],"categories":{"0":"Household / Power"}});
    let posted = call(c, 1, approve.clone()).unwrap();
    assert_eq!(call(c, 1, approve).unwrap(), posted);
    posted["entry_ids"][0].clone()
}
fn inbox(c: &mut Connection) -> Value {
    call(c, 1, json!({"type":"statement_inbox"})).unwrap()["inbox"].clone()
}
#[test]
fn declared_dates_do_not_infer_activity_or_balance_coverage() {
    let mut c = db2();
    let first = input("20261201", "20261214", "20261210");
    post(&mut c, first);
    assert_eq!(
        inbox(&mut c)["coverage"]["ranges"],
        json!([{"start":"2026-12-01","end":"2026-12-13"}])
    );
    for start in ["20261213", "20261214"] {
        let review = preview(&mut c, input(start, "20261217235959", "20261216"));
        assert_eq!(review["coverage"]["incoming"]["end"], "2026-12-17");
        assert_eq!(review["coverage"]["gaps"], json!([]));
    }
    let next = input("20261215000000", "20261218000000.000", "20261216");
    let gap = json!({"start":"2026-12-14","end":"2026-12-14"});
    let ack = json!({"type":"acknowledge_gap","approve":true,"gap":gap});
    assert_eq!(
        preview(&mut c, next.clone())["coverage"]["gaps"],
        json!([{"start":"2026-12-14","end":"2026-12-14","acknowledged":false}])
    );
    assert!(call(&mut c, 1, ack.clone()).is_err());
    post(&mut c, next.clone());
    assert!(call(&mut c, 2, ack.clone()).is_err());
    let mut no = ack.clone();
    no["approve"] = json!(false);
    assert!(call(&mut c, 1, no).is_err());
    let a = call(&mut c, 1, ack.clone()).unwrap();
    assert_eq!(a, call(&mut c, 1, ack.clone()).unwrap());
    assert_eq!(
        preview(&mut c, next)["coverage"]["gaps"][0]["acknowledged"],
        true
    );
    let before = inbox(&mut c);
    assert_eq!(before["coverage"]["ranges"].as_array().unwrap().len(), 2);
    assert_ne!(before["bank"]["register_cents"], before["bank"]["cents"]);
    assert!(before["last_reconciliation"].is_null());
    let back = input("20261214", "20261215", "");
    let r = preview(&mut c, back.clone());
    let save = json!({"type":"save_statement_coverage","approve":true,"input":back,"span":gap,"revision":r["revision"]});
    let mut bad = save.clone();
    bad["input"] = input("20261214", "20261215", "20261214");
    assert!(call(&mut c, 1, bad).is_err());
    let result = call(&mut c, 1, save.clone()).unwrap();
    assert_eq!(result, call(&mut c, 1, save).unwrap());
    assert_eq!(result["coverage"]["gaps"], json!([]));
    assert!(call(&mut c, 1, ack).is_err());
    let after = inbox(&mut c);
    for field in ["bank", "pending", "batches", "last_reconciliation"] {
        assert_eq!(before[field], after[field]);
    }
    assert!(
        crate::export_windows::covers(
            &c,
            1,
            crate::date("2026-12-01").unwrap(),
            crate::date("2026-12-17").unwrap()
        )
        .unwrap()
    );
}
#[test]
fn unknown_metadata_and_qfx_boundaries() {
    let mut c = db2();
    for (start, end) in [
        ("", "20261218"),
        ("20261215", "20261215120000"),
        ("20261216", "20261217"),
        ("20261210", "20261215"),
        ("20261210", "2026121x"),
        ("20261210120000", "20261218"),
    ] {
        assert!(preview(&mut c, input(start, end, "20261215"))["coverage"]["incoming"].is_null());
    }
    let mut x = input("20261201", "20261214235959.999", "20261213");
    x["format"] = json!("qfx");
    x["text"] = json!(
        x["text"]
            .as_str()
            .unwrap()
            .replace("<DTEND>", "</DTSTART><DTEND>")
            .replace("<STMTTRN>", "</DTEND><STMTTRN>")
    );
    post(&mut c, x);
    post(&mut c, input("20261217", "20261219", "20261218"));
    assert_eq!(inbox(&mut c)["coverage"]["gaps"][0]["start"], "2026-12-15");
    post(&mut c, input("20261215", "20261217", "20261216"));
    assert_eq!(inbox(&mut c)["coverage"]["gaps"], json!([]));
}
#[test]
fn changed_charge_requires_individual_approval_and_replaces_only_one_due_date() {
    let mut c = db2();
    let saved=crate::dispatch(&mut c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Sample Power","start":"2027-01-18","end":"","amount":"-90","category":"Household / Power","frequency":"monthly"})).unwrap();
    let entry = post(&mut c, input("20270118", "20270121", "20270119"));
    let ask = json!({"type":"bill_posting_review","source":"recurring","bill_id":saved["id"],"date":"2027-01-18"});
    let review = call(&mut c, 1, ask.clone()).unwrap()["review"].clone();
    assert_eq!(review["choices"][0]["id"], entry);
    assert!(call(&mut c, 2, ask.clone()).is_err());
    let mut write = json!({"type":"confirm_bill_posting","approve":true,"entry_id":entry,"review":review,"accept_change":false});
    assert!(call(&mut c, 1, write.clone()).is_err());
    write["accept_change"] = json!(true);
    post(&mut c, input("20270101", "20270110", "20270108"));
    assert!(call(&mut c, 1, write.clone()).is_err());
    let mut other = input("20270118", "20270123", "20270122");
    other["text"] = json!(
        other["text"]
            .as_str()
            .unwrap()
            .replace("Sample Power", "Another merchant")
    );
    post(&mut c, other);
    write["review"] = call(&mut c, 1, ask).unwrap()["review"].clone();
    assert_eq!(write["review"]["choices"].as_array().unwrap().len(), 1);
    assert!(call(&mut c, 2, write.clone()).is_err());
    let before = crate::register(&c, 1).unwrap();
    let result = call(&mut c, 1, write.clone()).unwrap();
    assert_eq!(result["result"]["posted_cents"], -10200);
    assert_eq!(result["result"]["scheduled_cents"], -9000);
    assert!(call(&mut c, 1, write).is_err());
    assert_eq!(crate::register(&c, 1).unwrap(), before);
    let events = crate::budget::bills_due(&c, 1, "2027-01-18", "2027-02-18").unwrap();
    assert_eq!(events[0]["date"], "2027-01-19");
    assert_eq!(events[0]["cents"], -10200);
    assert_eq!(events[1]["cents"], -9000);
    assert_eq!(events.as_array().unwrap().len(), 2);
}
