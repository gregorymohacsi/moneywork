use super::*;

const OFX: &str = "<OFX><CURDEF>NZD<STMTTRN><DTPOSTED>20270417<TRNAMT>-35.25<NAME>Tui Market<FITID>stable-1<MEMO>Card purchase</STMTTRN></OFX>";
const QIF: &str = "!Type:Bank\nD17/04/2027\nT-35.25\nPTUI MKT CITY\nMWeekend\n^\n";
fn ledger() -> Connection {
    let c = db(":memory:").unwrap();
    for n in ["Sample everyday", "Sample savings"] {
        crate::account(&c, n, "Everyday", "2027-04-01", 20000).unwrap();
    }
    c
}
fn file(kind: &str, text: &str) -> Value {
    let format = if text.starts_with("<OFX>") {
        "ofx"
    } else {
        "qif"
    };
    json!({"type":kind,"source_name":format!("Sample.{format}"),"format":format,"text":text})
}
fn post(token: &Value, indices: Value, decisions: Value) -> Value {
    json!({"type":"commit","token":token,"rows":indices,"decisions":decisions,"approve":true})
}
fn seed(c: &mut Connection, text: &str) -> i64 {
    let d = call(c, 1, file("draft_import", text)).unwrap();
    call(c, 1, post(&d["token"], json!([0]), json!([]))).unwrap()["entry_ids"][0]
        .as_i64()
        .unwrap()
}
fn state(c: &Connection) -> (i64, i64, i64) {
    c.query_row(
        "SELECT count(*),coalesce(sum(cents),0),(SELECT count(*) FROM import_batches) FROM entries",
        [],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )
    .unwrap()
}

#[test]
fn both_orders_with_different_names_are_unselected_and_account_bound() {
    for (first, next) in [(OFX, QIF), (QIF, OFX)] {
        let mut c = ledger();
        let id = seed(&mut c, first);
        let q = file("preview_import", next);
        let before = c.total_changes();
        let v = call(&mut c, 1, q.clone()).unwrap();
        assert_eq!(v["review"]["rows"][0]["status"], "possible_duplicate");
        let e = &v["review"]["rows"][0]["comparison"]["candidates"][0];
        assert_eq!(e["entry_id"], id);
        assert_eq!(e["cents"], -3525);
        assert_eq!(
            e["memo"],
            if first == OFX {
                "Card purchase"
            } else {
                "Weekend"
            }
        );
        assert_eq!(
            call(&mut c, 2, q.clone()).unwrap()["review"]["rows"][0]["status"],
            "new"
        );
        assert!(call(&mut c, 0, q.clone()).is_err());
        assert_eq!(c.total_changes(), before);
        let d = call(&mut c, 1, file("draft_import", next)).unwrap();
        assert_eq!(d["rows"], v["review"]["rows"]);
        for flag in [true, false] {
            assert!(call(&mut c,1,json!({"type":"commit","token":d["token"],"rows":[0],"approve":true,"confirm_duplicates":flag})).is_err());
        }
        assert_eq!(state(&c), (1, -3525, 1));
    }
}
#[test]
fn collision_review_audit_rollback_and_idempotency() {
    let mut c = ledger();
    let id = seed(&mut c, OFX);
    let text = format!(
        "{QIF}D17/04/2027\nT-35.25\nPDifferent shop\n^\nD18/04/2027\nT25\nPSample deposit\n^\n"
    );
    let d = call(&mut c, 1, file("draft_import", &text)).unwrap();
    let token = &d["token"];
    let exclusion = json!({"index":0,"decision":"exclude","existing_id":id});
    let keep = json!({"index":1,"decision":"keep_new"});
    for bad in [
        post(
            token,
            json!([2]),
            json!([exclusion,{"index":1,"decision":"exclude","existing_id":id}]),
        ),
        post(
            token,
            json!([2]),
            json!([{"index":0,"decision":"exclude","existing_id":933}]),
        ),
        post(token, json!([2]), json!([exclusion, exclusion])),
        post(token, json!([0, 1, 2]), json!([exclusion, keep])),
        post(token, json!([1, 2]), json!([exclusion])),
        post(token, json!([2]), json!([keep])),
        post(token, json!([2]), json!([{"index":0,"decision":"exclude"}])),
    ] {
        assert!(call(&mut c, 1, bad).is_err());
        assert_eq!(state(&c), (1, -3525, 1));
    }
    let action = post(token, json!([1, 2]), json!([exclusion, keep]));
    c.execute_batch("CREATE TEMP TRIGGER refuse BEFORE INSERT ON statement_sources BEGIN SELECT raise(abort,'test rollback'); END;").unwrap();
    assert!(call(&mut c, 1, action.clone()).is_err());
    assert_eq!(state(&c), (1, -3525, 1));
    c.execute_batch("DROP TRIGGER refuse").unwrap();
    let receipt = call(&mut c, 1, action.clone()).unwrap();
    assert_eq!(receipt, call(&mut c, 1, action).unwrap());
    assert!(call(&mut c, 1, post(token, json!([1, 2]), json!([keep]))).is_err());
    assert_eq!(state(&c), (3, -4550, 2));
    let proof = call(&mut c, 1, json!({"type":"statement_batch","batch_id":2})).unwrap();
    let r = &proof["batch"]["rows"];
    assert_eq!(r[0]["comparison_decision"], exclusion);
    assert_eq!(r[1]["comparison_decision"], keep);
    assert!(r[0]["entry_id"].is_null());
    assert_eq!(r[0]["original"]["payee"], "TUI MKT CITY");
    assert!(call(&mut c, 2, json!({"type":"statement_batch","batch_id":2})).is_err());
}
#[test]
fn stale_edits_repeats_and_wrong_sign() {
    let mut c = ledger();
    seed(&mut c, OFX);
    let q = call(&mut c, 1, file("preview_import", QIF)).unwrap();
    let mut stale = file("draft_import", QIF);
    stale["expected_revision"] = q["review"]["revision"].clone();
    let d = call(&mut c, 1, stale.clone()).unwrap();
    let repeat = call(&mut c, 1, file("draft_import", OFX)).unwrap();
    assert_eq!(repeat["rows"][0]["status"], "duplicate");
    assert!(
        call(
            &mut c,
            1,
            post(
                &repeat["token"],
                json!([0]),
                json!([{"index":0,"decision":"keep_new"}])
            )
        )
        .is_err()
    );
    let other = OFX
        .replace("stable-1", "stable-2")
        .replace("-35.25", "35.25");
    seed(&mut c, &other);
    assert!(call(&mut c, 1, stale).is_err());
    assert!(
        call(
            &mut c,
            1,
            post(
                &d["token"],
                json!([0]),
                json!([{"index":0,"decision":"keep_new"}])
            )
        )
        .is_err()
    );
    assert_eq!(state(&c), (2, 0, 2));
}
#[test]
fn exact_ids_reserved_and_ambiguous_file_groups_held() {
    let mut c = ledger();
    let doubled = format!("{QIF}{QIF}");
    let q = call(&mut c, 1, file("preview_import", &doubled)).unwrap();
    assert!(
        q["review"]["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["status"] == "possible_duplicate")
    );
    seed(&mut c, OFX);
    let extra = format!("{}{}", OFX, OFX.replace("stable-1", "stable-2"));
    let d = call(&mut c, 1, file("draft_import", &extra)).unwrap();
    assert_eq!(d["rows"][0]["status"], "duplicate");
    assert_eq!(
        d["rows"][1]["comparison"]["candidates"][0]["available"],
        false
    );
    let old = call(
        &mut c,
        1,
        file("preview_import", &OFX.replace("-35.25", "-10.00")),
    )
    .unwrap();
    assert_eq!(old["review"]["rows"][0]["status"], "conflicting ID");
}
#[test]
fn custom_csv_preview_draft_commit_and_reimport_stay_bound_to_original() {
    let mut c=ledger();
    let raw="When;Shop;Change;Record\n22.04.2027;Bookshop;-12,25;book-1";
    let before=state(&mut c);
    let cols=call(&mut c,0,json!({"type":"inspect_csv","text":raw})).unwrap();
    let mut map=cols["columns"]["suggestion"].clone();
    for (key,n) in [("date",0),("payee",1),("amount",2),("id",3)] {map[key]=json!(n);}
    map["numbers"]=json!("comma");
    map["dates"]=json!("dmy");
    map["layout"]=json!({"delimiter":";","skip":0,"header":true});
    let sample=call(&mut c,0,json!({"type":"preview_csv","text":raw,"csv_mapping":map})).unwrap();
    assert_eq!(sample["preview"]["net"],-1225);
    let req=json!({"type":"preview_import","format":"csv","source_name":"Example.csv","text":raw,"csv_mapping":map});
    let review=call(&mut c,1,req.clone()).unwrap()["review"].clone();
    assert_eq!(state(&mut c),before);
    let mut draft=req.clone();
    draft["type"]=json!("draft_import");
    draft["fingerprint"]=review["fingerprint"].clone();
    draft["expected_revision"]=review["revision"].clone();
    draft["csv_mapping"]["reverse"]=json!(true);
    assert!(call(&mut c,1,draft.clone()).is_err());
    assert_eq!(state(&mut c),before);
    draft["csv_mapping"]["reverse"]=json!(false);
    let token=call(&mut c,1,draft).unwrap()["token"].clone();
    assert_eq!(c.query_row("SELECT body FROM statement_files WHERE token=?1",[token.as_str().unwrap()],|r|r.get::<_,String>(0)).unwrap(),raw);
    call(&mut c,1,post(&token,json!([0]),json!([]))).unwrap();
    assert_eq!(crate::register(&c,1).unwrap()["balance"],18775);
    assert_eq!(call(&mut c,1,req).unwrap()["review"]["rows"][0]["status"],"duplicate");
}


#[test]
fn undo_only_the_reviewed_statement_and_allow_reimport(){
    let mut c=ledger();
    let request=file("draft_import", OFX);
    let token=call(&mut c,1,request).unwrap()["token"].clone();
    call(&mut c,1,post(&token,json!([0]),json!([]))).unwrap();
    let preview=json!({"command":"preview_undo_import","id":1});
    let mut review=crate::dispatch(&mut c,preview.clone()).unwrap();
    assert_eq!(review["change"],3525);
    let undo=|id,review:&Value,approve|json!({"command":"undo_import","id":id,"review":review,"approve":approve});
    assert!(crate::dispatch(&mut c,undo(1,&review,false)).is_err());
    assert!(crate::dispatch(&mut c,undo(2,&review,true)).is_err());
    c.execute("INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES(1,'2027-04-18','Other',100,'Other','classified')",[]).unwrap();
    assert!(crate::dispatch(&mut c,undo(1,&review,true)).is_err());
    assert_eq!(state(&c),(2,-3425,1));
    review=crate::dispatch(&mut c,preview).unwrap();
    crate::dispatch(&mut c,undo(1,&review,true)).unwrap();
    assert_eq!(state(&c),(1,100,0));
    assert!(call(&mut c,1,post(&token,json!([0]),json!([]))).is_err());
    assert!(crate::dispatch(&mut c,undo(1,&review,true)).is_err());
    seed(&mut c,OFX);
    assert_eq!(state(&c),(2,-3425,1));
    crate::assistant::audit::validate(&c).unwrap();
}
#[test]
fn undo_blocks_edited_reviewed_linked_and_newer_imports(){
    let mut c=ledger();
    let id=seed(&mut c,OFX);
    let preview=json!({"command":"preview_undo_import","id":1});
    let review=crate::dispatch(&mut c,preview.clone()).unwrap();
    for sql in ["UPDATE entries SET memo='Changed' WHERE id=?","UPDATE statement_source_rows SET reviewed=1 WHERE entry_id=?",
        "INSERT INTO bank_clearance(entry_id) VALUES(?)"]{
        let mut c=ledger();
        assert_eq!(seed(&mut c,OFX),id);
        c.execute(sql,[id]).unwrap();
        assert!(crate::dispatch(&mut c,preview.clone()).is_err());
        assert_eq!(state(&c),(1,-3525,1));
    }
    seed(&mut c,&OFX.replace("Tui Market","Sample cafe").replace("-35.25","-19.34").replace("stable-1","stable-2"));
    assert!(crate::dispatch(&mut c,json!({"command":"undo_import","id":1,"review":review,"approve":true})).is_err());
    assert_eq!(state(&c),(2,-5459,2));
}
