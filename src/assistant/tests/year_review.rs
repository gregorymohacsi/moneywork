use super::*;
fn book() -> Connection {
    let c = db(":memory:").unwrap();
    for name in ["Example", "Savings"] {
        crate::account(&c, name, "Everyday", "2026-01-01", 100000).unwrap();
    }
    c
}
fn ask() -> Value {
    json!({"type":"year_review","year":2026,"anchor_day":18,"as_of":"2026-05-31"})
}
fn read(c: &mut Connection) -> Value {
    call(c, 0, ask()).unwrap()["review"].clone()
}
fn add(c: &mut Connection, day: &str, category: &str, n: &str) -> Value {
    crate::dispatch(c,json!({"command":"add_entry","id":1,"payee":"Example shop","category":category,"amount":n,"date":day})).unwrap()["id"].clone()
}
#[test]
fn review_has_partial_edges_evidenced_median_and_reviewed_repeatable_correction() {
    let mut c = book();
    let mut ids = Vec::new();
    for i in 1..=4 {
        add(
            &mut c,
            &format!("2026-0{i}-18"),
            "Lunch",
            &format!("-{}", 20 + i * 10),
        );
        ids.push(add(
            &mut c,
            &format!("2026-0{i}-19"),
            "Uncategorised",
            "-10",
        ));
    }
    let other = add(&mut c, "2026-01-17", "Lunch", "-75");
    add(&mut c, "2026-05-18", "Lunch", "-500");
    add(&mut c, "2026-03-17", "Repair", "-350");
    crate::dispatch(
        &mut c,
        json!({"command":"transfer","from":1,"to":2,"date":"2026-03-18","amount":"200"}),
    )
    .unwrap();
    assert!(call(&mut c, 1, ask()).is_err());
    assert_eq!(read(&mut c)["typical"], Value::Null);
    for id in [1, 2] {
        c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2026-01-01','2026-05-31',0,0)",[id]).unwrap();
    }
    let initial = c.total_changes();
    let r = read(&mut c);
    assert_eq!(r, read(&mut c));
    assert_eq!(initial, c.total_changes());
    assert_eq!(r["typical"], 4500);
    assert_eq!(r["plan_source"], "none");
    assert_eq!(r["comparable"], 4);
    assert_eq!(r["periods"][0]["end"], "2026-01-17");
    assert_eq!(r["periods"][5]["start"], "2026-05-18");
    assert_eq!(r["observed"]["classified_out"], 110500);
    assert_eq!(r["comparable_totals"]["classified_out"], 53000);
    assert_eq!(r["observed"]["unknown_out"], 4000);
    let apply = json!({"type":"correct_review_group","expected_revision":r["accounts"][0]["revision"],"approve":true,"entry_ids":ids,"category":"Lunch","payee":"Example shop","previous":"Uncategorised","income":false});
    for (field, value) in [
        ("approve", json!(false)),
        ("income", json!(true)),
        ("entry_ids", json!([ids[0], other])),
        ("entry_ids", json!([ids[0], ids[0]])),
        ("category", json!("Transfer")),
    ] {
        let mut bad = apply.clone();
        bad[field] = value;
        assert!(call(&mut c, 1, bad).is_err());
    }
    assert!(call(&mut c, 2, apply.clone()).is_err());
    assert_eq!(read(&mut c), r);
    let before = crate::register(&c, 1).unwrap();
    call(&mut c, 1, apply.clone()).unwrap();
    assert!(call(&mut c, 1, apply).is_err());
    let updated = read(&mut c);
    assert_eq!(updated, read(&mut c));
    assert_eq!(updated["typical"], 5500);
    assert_eq!(updated["observed"]["unknown_out"], 0);
    assert_eq!(updated["observed"]["classified_out"], 114500);
    assert_eq!(
        crate::register(&c, 1).unwrap()["balance"],
        before["balance"]
    );
    let calendar = call(
        &mut c,
        0,
        json!({"type":"year_review","year":2026,"anchor_day":1,"as_of":"2026-05-31"}),
    )
    .unwrap();
    assert_eq!(calendar["review"]["comparable"], 5);
    assert_eq!(calendar["review"]["observed"], updated["observed"]);
}
#[test]
fn optional_export_proof_is_read_only_exact_and_does_not_assign_missing_dates() {
    let mut c = book();
    let mut files = Vec::new();
    for id in 1..=2 {
        let raw = format!(
            "<OFX><STMTRS><CURDEF>NZD<BANKTRANLIST><DTSTART>20260101<DTEND>20260601<STMTTRN><DTPOSTED>20260311<FITID>unique{id}<NAME>Fictional<TRNAMT>-35</STMTTRN></BANKTRANLIST><LEDGERBAL><BALAMT>965<DTASOF>20260531</LEDGERBAL></STMTRS></OFX>"
        );
        let draft = call(
            &mut c,
            id,
            json!({"type":"draft_import","format":"ofx","text":raw}),
        )
        .unwrap();
        call(&mut c,id,json!({"type":"commit","approve":true,"token":draft["token"],"rows":[0],"categories":{"0":"Grocery"}})).unwrap();
        files.push(raw);
    }
    c.execute_batch("DROP TABLE export_windows; DROP TABLE acknowledged_gaps;")
        .unwrap();
    let before = c.total_changes();
    assert_eq!(read(&mut c)["comparable"], 0);
    let mut q = ask();
    q["exports"] = json!([files[0]]);
    assert_eq!(
        call(&mut c, 0, q.clone()).unwrap()["review"]["comparable"],
        0
    );
    q["exports"] = json!(files);
    let r = call(&mut c, 0, q.clone()).unwrap();
    assert_eq!(r["review"]["comparable"], 4);
    assert_eq!(r["review"]["periods"][1]["source"], "export");
    assert_eq!(r["review"]["rows"][0]["state"], "single_period");
    for change in ["unique1", "20260311", "-35", "965"] {
        q["exports"] = json!([files[0].replace(change, "77"), files[1]]);
        assert!(call(&mut c, 0, q.clone()).is_err());
    }
    assert_eq!(before, c.total_changes());
    assert!(!c.table_exists(None, "export_windows").unwrap());
}

#[test]
fn missing_is_not_zero_and_explicit_proof_joins_only_adjacent_intervals() {
    let mut c = book();
    let unknown = read(&mut c);
    assert_eq!(unknown["incomplete"], true);
    assert!(unknown["observed"].is_null() && unknown["comparable_totals"].is_null());
    assert!(unknown["periods"][1]["figures"].is_null());
    let d = |day| crate::date(day).unwrap();
    let span = |a, b| crate::export_windows::Span {
        start: d(a),
        end: d(b),
    };
    let tx = c.transaction().unwrap();
    for account in [1, 2] {
        crate::export_windows::record(
            &tx,
            account,
            None,
            "ofx",
            span("2026-01-01", "2026-02-01"),
            true,
        )
        .unwrap();
    }
    tx.commit().unwrap();
    let range = crate::budget_period::bounds("2026-01-01", 18).unwrap();
    let fill = |begin| {
        crate::budget_check::evidence_with(
            &c,
            &range,
            "2026-05-31",
            &[
                (1, span(begin, "2026-05-31")),
                (2, span(begin, "2026-05-31")),
            ],
        )
        .unwrap()
    };
    assert_eq!(fill("2026-02-02"), "export");
    assert_ne!(fill("2026-02-03"), "export");
    let a = read(&mut c);
    assert_eq!(a["periods"][0]["figures"]["classified_out"], 0);
    assert!(a["periods"][1]["figures"].is_null());
}

#[test]
fn named_calendar_backfill_is_reviewed_atomic_and_separate() {
    let mut c = book();
    add(&mut c, "2026-01-17", "Food", "-12.34");
    let request = json!({"type":"preview_year_backfill","year":2026,"source_year":2027,
       "text":"Food=40\nCinema=0\nIncome / Pay=500","notes":[{"label":"Example provision","kind":"Provision","cents":2200}]});
    let before = read(&mut c);
    let register = crate::register(&c, 1).unwrap();
    assert!(call(&mut c, 1, request.clone()).is_err());
    let review = call(&mut c, 0, request.clone()).unwrap()["review"].clone();
    let mut save = json!({"type":"save_year_backfill","approve":true,"review":review});
    for key in ["amount", "permission", "revision"] {
        let mut bad = save.clone();
        match key {
            "amount" => bad["review"]["monthly"]["targets"][0]["proposed"] = json!(5000),
            "permission" => bad["approve"] = json!(false),
            _ => bad["review"]["revision"] = json!(111),
        }
        assert!(call(&mut c, 0, bad).is_err());
    }
    assert_eq!(read(&mut c), before);
    assert!(call(&mut c, 1, save.clone()).is_err());
    let result = call(&mut c, 0, save.clone()).unwrap();
    assert_eq!(result["result"]["targets"], 36);
    let ids = &result["result"]["plan"]["ids"];
    let plans = (0..12)
        .map(|i| json!({"month":format!("2026-{:02}-01",i+1),"plan_id":ids[i]}))
        .collect::<Vec<_>>();
    assert!(call(&mut c, 0, save.take()).is_err());
    assert!(call(&mut c, 0, request).is_err());
    let named = json!({"type":"year_review","year":2026,"as_of":"2026-12-12","anchor_day":1,"year_plan":result["result"]["plan"]["id"]});
    let first = call(&mut c, 0, named.clone()).unwrap();
    let year = &first["review"];
    assert_eq!(first, call(&mut c, 0, named.clone()).unwrap());
    assert_eq!(year["plan_source"], "spreadsheet_backfill");
    assert_eq!(year["periods"][11]["whole"], false);
    let food = year["rows"]
        .as_array()
        .unwrap()
        .iter()
        .find(|x| x["category"] == "Food")
        .unwrap();
    assert_eq!(food["planned"], 48000);
    assert_eq!(food["actual"], 1234);
    assert_eq!(food["cells"][11]["target"], 4000);
    assert_eq!(food["cells"][11]["actual"], Value::Null);
    let sheet = call(
        &mut c,
        0,
        json!({"type":"budget_year","year":2026,"as_of":"2026-12-12","anchor_day":1,"plans":plans}),
    )
    .unwrap();
    assert_eq!(sheet["sheet"]["totals"]["expenses"]["planned"], 48000);
    assert_eq!(sheet["sheet"]["totals"]["income"]["planned"], 600000);
    assert_eq!(
        sheet["sheet"]["rows"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["category"] == "Cinema")
            .unwrap()["cells"][0]["planned"],
        0
    );
    let mut fixed = named;
    fixed["anchor_day"] = json!(18);
    assert!(call(&mut c, 0, fixed).is_err());
    assert_eq!(read(&mut c)["rows"], before["rows"]);
    assert_eq!(register, crate::register(&c, 1).unwrap());
    assert_eq!(
        crate::budget_plan::list(&c, "2027-01-01").unwrap(),
        json!([])
    );
}

#[test]
fn december_conflict_including_zero_refuses_entire_year() {
    let mut c = book();
    let input =
        json!({"type":"preview_year_backfill","year":2026,"source_year":2027,"text":"Food=40"});
    let review = call(&mut c, 0, input.clone()).unwrap()["review"].clone();
    c.execute(
        "INSERT INTO budgets(month,category,planned) VALUES('2026-12-01','Food',0)",
        [],
    )
    .unwrap();
    assert!(call(&mut c, 0, input).is_err());
    assert!(
        call(
            &mut c,
            0,
            json!({"type":"save_year_backfill","review":review,"approve":true})
        )
        .is_err()
    );
    assert_eq!(
        crate::budget_plan::list(&c, "2026-01-01").unwrap(),
        json!([])
    );
    assert!(!c.table_exists(None, "year_plans").unwrap());
}

#[test]
fn annual_versions_do_not_change_calendar_or_pay_cycle_truth() {
    let mut c = book();
    call(
        &mut c,
        0,
        json!({"type":"set_budget_basis","anchor_day":18,"expected_day":1,"approve":true}),
    )
    .unwrap();
    add(&mut c, "2026-01-05", "Fuel", "-50");
    add(&mut c, "2026-01-20", "Fuel", "-80");
    add(&mut c, "2026-12-31", "Fuel", "-13");
    add(&mut c, "2027-01-01", "Fuel", "-11");
    let original = crate::register(&c, 1).unwrap();
    let request =
        json!({"type":"preview_year_backfill","year":2026,"source_year":2027,"text":"Fuel=300"});
    let review = call(&mut c, 0, request).unwrap()["review"].clone();
    let saved = call(
        &mut c,
        0,
        json!({"type":"save_year_backfill","approve":true,"review":review}),
    )
    .unwrap()["result"]["plan"]
        .clone();
    let see = |c: &mut Connection, y: i32, d: u32, id: i64| {
        call(c,0,json!({"type":"year_review","year":y,"anchor_day":d,"as_of":"2027-02-01","year_plan":id})).unwrap()["review"].clone()
    };
    let jan = see(&mut c, 2026, 1, 1);
    assert_eq!(jan["rows"][0]["cells"][0]["target"], 30000);
    assert_eq!(jan["rows"][0]["cells"][0]["actual"], 13000);
    assert_eq!(jan["rows"][0]["actual"], 14300);
    assert_eq!(see(&mut c, 2027, 1, 0)["rows"][0]["actual"], 1100);
    let fixed = see(&mut c, 2026, 18, 0);
    assert_eq!(fixed["rows"][0]["cells"][0]["actual"], 5000);
    assert_eq!(fixed["rows"][0]["cells"][1]["actual"], 8000);
    assert_eq!(fixed["periods"][0]["whole"], false);
    assert_eq!(fixed["periods"][1]["end"], "2026-02-17");
    assert!(fixed["rows"][0]["planned"].is_null());
    let copy = json!({"type":"change_year_plan","year":2026,"plan":1,"history_revision":jan["history_revision"],"revisions":saved["revisions"],"approve":true,"archive":false,"name":"Second"});
    let mut second = call(&mut c, 0, copy.clone()).unwrap()["result"]["plan"].clone();
    assert!(call(&mut c, 0, copy).is_err());
    let change = json!({"type":"edit_budget_plan","month":"2026-01-01","anchor_day":1,"approve":true,"expected_history":jan["history_revision"],
        "edit":{"operation":"target","id":second["ids"][0],"revision":second["revisions"][0],"category":"Fuel","flow":"Expense","amount":"250.99"}});
    call(&mut c, 0, change.clone()).unwrap();
    let edited = see(&mut c, 2026, 1, 2);
    assert_eq!(edited["rows"][0]["cells"][0]["target"], 25099);
    assert_eq!(edited["rows"][0]["cells"][1]["target"], 30000);
    assert_eq!(see(&mut c, 2026, 1, 1)["rows"], jan["rows"]);
    second = edited["plans"]
        .as_array()
        .unwrap()
        .iter()
        .find(|p| p["id"] == 2)
        .unwrap()
        .clone();
    let mut control = json!({"type":"change_year_plan","year":2026,"plan":2,"history_revision":edited["history_revision"],"revisions":second["revisions"],"approve":true,"archive":false,"rename":true,"name":"Test B"});
    call(&mut c, 0, control.clone()).unwrap();
    let renamed = see(&mut c, 2026, 1, 2);
    let version = renamed["plans"]
        .as_array()
        .unwrap()
        .iter()
        .find(|p| p["name"] == "Test B")
        .unwrap();
    control["archive"] = json!(true);
    control["rename"] = json!(false);
    control["name"] = Value::Null;
    control["revisions"] = version["revisions"].clone();
    call(&mut c, 0, control).unwrap();
    let mut locked = change;
    locked["edit"]["revision"] = version["revisions"][0].clone();
    locked["expected_history"] = edited["history_revision"].clone();
    locked["edit"]["amount"] = json!("15");
    assert!(call(&mut c, 0, locked).is_err());
    assert_eq!(see(&mut c, 2026, 1, 2)["rows"], edited["rows"]);
    assert_eq!(crate::budget_period::saved(&c).unwrap(), 18);
    assert_eq!(see(&mut c, 2026, 18, 0)["rows"], fixed["rows"]);
    assert_eq!(crate::register(&c, 1).unwrap(), original);
}

#[test]
fn approved_pay_versions_keep_first_quarter_and_edit_only_the_named_salary() {
    let mut c = book();
    let before = crate::register(&c, 1).unwrap();
    let terms = |n| json!({"base_dollars":n,"first_month":4,"uplift_bps":0,"uplift_start":4,"uplift_end":12});
    let ask = json!({"type":"preview_salary_versions","source":{"year":2027,"source_year":2027,"text":"Income / Salary=3000\nIncome / Other=150\nFood=350\nCinema=0"},"category":"Income / Salary",
      "options":[{"name":"Fictional A","terms":terms(220000)},{"name":"Fictional B","terms":terms(260000)}]});
    let preview = call(&mut c, 0, ask.clone()).unwrap()["review"].clone();
    let req = json!({"type":"save_salary_versions","approve":true,"review":preview});
    assert!(call(&mut c, 1, req.clone()).is_err());
    let mut tampered = req.clone();
    tampered["review"]["estimates"][0]["salary"][3] = json!(9);
    assert!(call(&mut c, 0, tampered).is_err());
    assert!(crate::year_plans::list(&c, 2027).unwrap().is_empty());
    let saved = call(&mut c, 0, req.clone()).unwrap();
    assert_eq!(saved["result"]["targets"], 96);
    let member = crate::year_plans::list(&c,2027).unwrap()[0].ids[4];
    let locked = json!({"type":"category_year","month":"2027-05-01","anchor_day":1,"plan_id":member,
        "category":"Income / Salary","flow":"Income"});
    assert!(call(&mut c,0,locked).err().unwrap().to_string().contains("Pay assumptions"));
    assert!(call(&mut c, 0, req).is_err());
    let see = |c: &mut Connection, id| {
        call(c,0,json!({"type":"year_review","year":2027,"anchor_day":1,"year_plan":id,"as_of":"2026-12-13"})).unwrap()["review"].clone()
    };
    let salary = |r: &Value| {
        r["rows"]
            .as_array()
            .unwrap()
            .iter()
            .find(|x| x["category"] == "Income / Salary")
            .unwrap()["cells"]
            .as_array()
            .unwrap()
            .iter()
            .map(|x| x["target"].as_i64().unwrap())
            .collect::<Vec<_>>()
    };
    let low = see(&mut c, 1);
    let high = see(&mut c, 2);
    assert_eq!(low["future"], true);
    assert!(low["observed"].is_null());
    assert_eq!(&salary(&low)[..3], &[300000; 3]);
    assert_eq!(&salary(&high)[..3], &[300000; 3]);
    assert_eq!(&salary(&low)[3..], &[1204084; 9]);
    assert_eq!(&salary(&high)[3..], &[1395750; 9]);
    let mut update = json!({"type":"preview_salary_edit","plan":1,"terms":terms(220000)});
    update["terms"]["uplift_bps"] = json!(1000);
    update["terms"]["uplift_end"] = json!(5);
    let review = call(&mut c, 0, update).unwrap()["review"].clone();
    let save = json!({"type":"save_salary_edit","review":review,"approve":true});
    call(&mut c, 0, save.clone()).unwrap();
    assert!(call(&mut c, 0, save).is_err());
    let revised = see(&mut c, 1);
    assert_eq!(&salary(&revised)[3..5], &[1309500; 2]);
    assert_eq!(&salary(&revised)[5..], &[1204084; 7]);
    assert_eq!(see(&mut c, 2)["rows"], high["rows"]);
    assert!(see(&mut c, 0)["rows"].as_array().unwrap().is_empty());
    assert_eq!(before, crate::register(&c, 1).unwrap());
}


#[test]
fn register_preview_is_read_only_and_corrections_cannot_cross_a_close() {
    let mut c = book();
    let action = json!({"type":"preview_transaction","date":"2026-02-12","payee":"Example shop","amount":"-11.20","category":"Other"});
    let changes = c.total_changes();
    let preview = call(&mut c,1,action.clone()).unwrap();
    assert_eq!(call(&mut c,1,action.clone()).unwrap(), preview);
    assert_eq!(changes, c.total_changes());
    let mut draft = action;
    draft["type"] = json!("draft_transaction");
    draft["expected_revision"] = preview["revision"].clone();
    let first = call(&mut c,1,draft.clone()).unwrap();
    assert_eq!(preview["rows"], first["rows"]);
    let id = add(&mut c,"2026-02-12","Other","-11.20");
    assert!(call(&mut c,1,draft).is_err());
    let rows = crate::dispatch(&mut c,json!({"command":"register","id":1,"with_revision":true})).unwrap();
    let q = call(&mut c,1,json!({"type":"query","start":"2026-02-12","end":"2026-02-12"})).unwrap();
    assert_eq!(q["revision"], rows["revision"]);
    let mut edit = json!({"type":"correct_review_group","expected_revision":q["revision"],"approve":true,"entry_ids":[id],"previous":"Other","category":"Food","payee":"Example shop","income":false,"uncleared_only":true});
    call(&mut c,1,edit.clone()).unwrap();
    assert!(call(&mut c,1,edit.clone()).is_err());
    let after = crate::dispatch(&mut c,json!({"command":"register","id":1,"with_revision":true})).unwrap();
    assert_eq!(rows["balance"], after["balance"]);
    assert_eq!(after["rows"][1]["Category"],"Food");
    edit["expected_revision"] = after["revision"].clone();
    edit["previous"] = json!("Food");
    edit["category"] = json!("Fuel");
    c.execute_batch("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(1,'2026-01-01','2026-02-28',100000,98880); INSERT INTO cleared(entry_id,statement_id) VALUES(1,1);").unwrap();
    let before = c.total_changes();
    assert!(call(&mut c,1,edit).is_err());
    assert_eq!(before,c.total_changes());
}

// A debit has its own statement and cash effect even while the credit is unavailable.
fn bank_row(c:&Connection,amount:i64)->(i64,i64){
    c.execute("INSERT INTO entries(account_id,date,payee,cents,category,kind,memo) VALUES(1,'2026-01-10','Destination',?1,'Uncategorised','unreviewed','Reserve')",[amount]).unwrap();
    let e=c.last_insert_rowid();
    crate::payday::record_import(c,1,["2026-01-10"].into_iter()).unwrap();
    let batch=c.last_insert_rowid();
    c.execute("INSERT INTO statement_sources VALUES(?1,'sample.ofx','ofx',?2,'2026-01-10')",rusqlite::params![batch,100000+amount]).unwrap();
    c.execute("INSERT INTO statement_source_rows(batch_id,ordinal,status,original,entry_id) VALUES(?1,0,'new','{}',?2)",rusqlite::params![batch,e]).unwrap();
    (e,batch)
}
fn transfer_request(c:&Connection,id:i64,purpose:&str)->Value{
    json!({"type":"classify_transfer","entry_ids":[id],"purpose":purpose,
        "expected_revision":crate::assistant::revision(c,1).unwrap(),"payee":"Destination","memo":"Reserve","approve":true})
}
#[test]
fn unpaired_debit_preserves_cash_and_allows_later_link_and_undo(){
    let mut c=book();
    let (e,_)=bank_row(&c,-25000);
    let report=|c:&mut Connection|call(c,0,json!({"type":"spending_report","from":"2026-01-01","through":"2026-01-31"})).unwrap()["report"].clone();
    assert_eq!(report(&mut c)["spent"],25000);
    let req=transfer_request(&c,e,"savings");
    for (key,val) in [("entry_ids",json!([e,e])),("entry_ids",json!([e,9999])),("approve",json!(false)),("memo",json!("Other")),("purpose",json!("expense"))]{
        let mut bad=req.clone();bad[key]=val;
        assert!(call(&mut c,1,bad).is_err());
    }
    call(&mut c,1,req.clone()).unwrap();
    assert!(call(&mut c,1,req).is_err());
    let reg=call(&mut c,1,json!({"type":"query","start":"2026-01-01","end":"2026-01-31","status":"transfer"})).unwrap();
    assert_eq!(reg["rows"][0]["category"],"Transfer / Savings");
    assert_eq!(reg["closing_cents"],75000);
    assert_eq!(report(&mut c)["spent"],0);
    let credit=crate::dispatch(&mut c,json!({"command":"add_entry","id":2,"date":"2026-01-12","payee":"Deposit","category":"Income","amount":"250.00"})).unwrap()["id"].as_i64().unwrap();
    crate::dispatch(&mut c,json!({"command":"link_transfer","id":1,"entry_id":e,"peer_id":credit})).unwrap();
    assert_eq!(report(&mut c)["received"],0);
    let linked=call(&mut c,1,json!({"type":"query","start":"2026-01-01","end":"2026-01-31","status":"transfer"})).unwrap();
    assert_eq!(linked["rows"][0]["category"],"Transfer / Savings");
    assert_eq!(linked["rows"][0]["transfer_peer_id"],credit);
    assert_eq!(crate::transfer_review::history(&c,1).unwrap().len(),1);
    assert!(crate::transfer_review::history(&c,2).unwrap().is_empty());
    let undo=transfer_request(&c,e,"restore");
    assert!(call(&mut c,1,undo).is_err());
    crate::dispatch(&mut c,json!({"command":"unlink_transfer","id":1,"entry_id":e,"peer_id":credit})).unwrap();
    assert_eq!(report(&mut c)["spent"],0);
    let undo=transfer_request(&c,e,"restore");
    call(&mut c,1,undo).unwrap();
    assert_eq!(report(&mut c)["spent"],25000);
    assert!(crate::transfer_review::history(&c,1).unwrap().is_empty());
    let card=transfer_request(&c,e,"card_payment");
    call(&mut c,1,card).unwrap();
    assert!(crate::dispatch(&mut c,json!({"command":"link_transfer","id":1,"entry_id":e,"peer_id":credit})).is_err());
    assert_eq!(report(&mut c)["spent"],0);
}
#[test]
fn repeat_transfers_only_suggest_the_same_account_and_reference() {
    let mut c=book();
    let (e,_)=bank_row(&c,-25000);
    let req=transfer_request(&c,e,"savings");
    call(&mut c,1,req).unwrap();
    let advice=|c:&Connection,id:i64,memo:&str,amount:i64| {
        let mut rows:Vec<crate::Preview>=serde_json::from_value(json!([{"status":"new","entry":{
            "date":"2026-02-10","payee":"Destination","cents":amount,"kind":"unreviewed",
            "category":"Uncategorised","memo":memo}}])).unwrap();
        crate::matching::advise(c,id,&mut rows).unwrap();
        assert_eq!(rows[0].entry.kind,"unreviewed");
        json!(rows)[0]["advice"].clone()
    };
    let hint=advice(&c,1,"Reserve",-18000);
    assert!(hint["reason"].as_str().unwrap().contains("Transfer / Savings"));
    assert_eq!(hint["exception"],true);
    assert_eq!(hint["auto_category"],false);
    for other in [advice(&c,1,"Repairs",-18000),advice(&c,2,"Reserve",-18000),advice(&c,1,"Reserve",18000)] {
        assert!(!other["reason"].as_str().unwrap().contains("Transfer / Savings"));
    }
    let mut wrong=transfer_request(&c,e,"card_payment");
    wrong["entry_ids"]=json!([e]);
    assert!(call(&mut c,1,wrong).is_err());
    assert!(crate::payees::save(&c,1,"Destination","Transfer / Savings").is_err());
    assert!(crate::budget_targets::category_key("Transfer / Credit card payment").is_err());
}
#[test]
fn after_export_requires_the_complete_difference_and_keeps_the_gate(){
    let mut c=book();
    let (_,batch)=bank_row(&c,-10000);
    let read=|c:&Connection|crate::inbox::bank_through(c,1,"2026-01-10").unwrap();
    assert!(read(&c)["after_export"].is_null());
    add(&mut c,"2026-01-10","Other","-20.00");
    add(&mut c,"2026-01-10","Other","-30.00");
    let bank=read(&c);
    assert_eq!(bank["difference_cents"],-5000);
    assert_eq!(bank["after_export"]["entries"].as_array().unwrap().len(),2);
    let fresh=crate::payday::freshness(&c,1,"2026-01-10").unwrap();
    assert_eq!(crate::payday::projection_status(&fresh,0,true,true),"awaiting_statement");
    add(&mut c,"2026-01-11","Other","-20.00");
    assert_eq!(read(&c)["after_export"]["net_cents"],-5000);
    c.execute("UPDATE statement_sources SET bank_cents=87000 WHERE batch_id=?1",[batch]).unwrap();
    assert!(read(&c)["after_export"].is_null());
    c.execute("UPDATE statement_sources SET bank_cents=90000 WHERE batch_id=?1",[batch]).unwrap();
    add(&mut c,"2026-01-09","Other","-1.00");
    assert!(read(&c)["after_export"].is_null());
}
