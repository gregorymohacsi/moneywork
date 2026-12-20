use super::*;
fn book() -> Connection {
    let mut c = db(":memory:").unwrap();
    for name in ["Day", "Rain"] {
        crate::account(&c, name, "Everyday", "2026-10-18", 100000).unwrap();
    }
    let req = json!({"type":"preview_budget_setup","month":"2027-01-01","anchor_day":18,"text":"Cinema=0\nPower=90"});
    let review = call(&mut c, 0, req).unwrap()["review"].clone();
    call(
        &mut c,
        0,
        json!({"type":"save_budget_setup","review":review,"rows":[0,1],"approve":true}),
    )
    .unwrap();
    c
}
fn record(c: &mut Connection, id: i64, d: &str, name: &str, n: &str) -> Value {
    crate::dispatch(c,json!({"command":"add_entry","id":id,"date":d,"payee":"Sample shop","amount":n,"category":name})).unwrap()["id"].clone()
}
fn query() -> Value {
    json!({"type":"budget_check","forecast_account_id":1,"month":"2027-01-01","as_of":"2027-01-20"})
}
fn check(c: &mut Connection) -> Value {
    call(c, 0, query()).unwrap()["check"].clone()
}
fn row<'a>(v: &'a Value, name: &str) -> &'a Value {
    v["rows"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["category"] == name)
        .unwrap()
}
fn seed(c: &mut Connection) {
    for day in ["2026-11-18", "2027-01-17"] {
        for cat in ["Lunch", "Cinema", "Home / Tools"] {
            record(
                c,
                1,
                day,
                cat,
                if day == "2027-01-17" {
                    "-11.02"
                } else {
                    "-10.01"
                },
            );
        }
    }
    record(c, 1, "2026-12-24", "One time", "-400");
    let id = record(c, 2, "2027-01-18", "Mixed", "-22.34");
    crate::dispatch(c,json!({"command":"save_split","id":2,"entry_id":id,"revision":0,"parts":[{"category":"Lunch","amount":"12.34"},{"category":"Books","amount":"10"}]})).unwrap();
    record(c, 2, "2027-01-20", "Cinema", "-12");
    record(c, 1, "2027-01-21", "Lunch", "-12");
    crate::dispatch(
        c,
        json!({"command":"transfer","from":1,"to":2,"date":"2027-01-18","amount":"350"}),
    )
    .unwrap();
    crate::dispatch(c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Sample Power","start":"2027-01-25","end":"","amount":"-95","category":"Power","frequency":"monthly"})).unwrap();
}
#[test]
fn evidence_scope_cutoff_split_and_recurring_only() {
    let mut c = book();
    seed(&mut c);
    for id in 1..=2 {
        c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2026-11-18','2027-01-17',0,0)",[id]).unwrap();
    }
    call(&mut c,0,json!({"type":"edit_budget_plan","month":"2027-01-01","approve":true,"anchor_day":18,"expected_history":1,"edit":{"operation":"baseline","period":"this_month","kind":"group_cap","flow":"Expense","category":"Home","expected_cents":null,"amount":"80"}})).unwrap();
    let before = c.total_changes();
    assert!(call(&mut c, 1, query()).is_err());
    let mut bad = query();
    bad["forecast_account_id"] = json!(99);
    assert!(call(&mut c, 0, bad).is_err());
    let r = check(&mut c);
    assert_eq!(r["period"]["start"], "2027-01-18");
    assert_eq!(r["actual_status"], "partial");
    assert_eq!(r["comparable"], 2);
    let lunch = row(&r, "Lunch");
    assert_eq!(lunch["actual"], 1234);
    assert_eq!(lunch["suggestion"], 1052);
    assert_eq!(lunch["postings"].as_array().unwrap().len(), 3);
    assert_eq!(lunch["postings"][0]["account_id"], 2);
    assert_eq!(row(&r, "Home / Tools")["state"], "group_cap");
    assert_eq!(row(&r, "Cinema")["target"], 0);
    assert!(row(&r, "Cinema")["suggestion"].is_null());
    assert_eq!(row(&r, "Power")["projected"], 9500);
    assert_eq!(row(&r, "Power")["state"], "over_forecast");
    assert_eq!(row(&r, "Books")["state"], "no_target");
    assert!(
        r["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|x| x["category"] != "Transfer" && x["category"] != "One time")
    );
    assert_eq!(check(&mut c), r);
    assert_eq!(before, c.total_changes());
}
#[test]
fn an_incomplete_account_or_unproven_month_is_never_a_free_zero() {
    let mut c = book();
    seed(&mut c);
    c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(1,'2026-10-18','2027-01-17',0,0)",[]).unwrap();
    let r = check(&mut c);
    assert_eq!(r["comparable"], 0);
    assert!(row(&r, "Lunch")["suggestion"].is_null());
    assert!(row(&r, "Power")["actual"].is_null());
    c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(2,'2026-10-18','2027-01-17',0,0)",[]).unwrap();
    let r = check(&mut c);
    assert_eq!(r["comparable"], 3);
    assert_eq!(row(&r, "Lunch")["suggestion"], 701);
    let mut future = query();
    future["as_of"] = json!("2027-01-17");
    let v = call(&mut c, 0, future).unwrap();
    assert_eq!(v["check"]["actual_status"], "future");
    assert!(
        v["check"]["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["actual"].is_null())
    );
}

#[test]
fn acknowledged_gap_and_partial_file_selection_do_not_qualify_as_history() {
    let mut c = book();
    seed(&mut c);
    let tx = c.transaction().unwrap();
    for (id, start, end, complete) in [
        (1, "2026-11-18", "2027-01-17", true),
        (2, "2026-11-18", "2026-12-13", true),
        (2, "2026-12-15", "2027-01-17", true),
        (2, "2026-12-14", "2026-12-14", false),
    ] {
        let span = crate::export_windows::Span {
            start: crate::date(start).unwrap(),
            end: crate::date(end).unwrap(),
        };
        crate::export_windows::record(&tx, id, None, "Fictional.ofx", span, complete).unwrap();
    }
    tx.commit().unwrap();
    let r = check(&mut c);
    assert_eq!(r["comparable"], 1);
    assert!(row(&r, "Lunch")["suggestion"].is_null());
    let next = call(&mut c, 2, json!({"type":"statement_inbox"})).unwrap();
    assert_eq!(next["inbox"]["coverage"]["gaps"], json!([]));
    let tx = c.transaction().unwrap();
    tx.execute("DELETE FROM export_windows WHERE complete=0", [])
        .unwrap();
    tx.commit().unwrap();
    let ack = json!({"type":"acknowledge_gap","approve":true,"gap":{"start":"2026-12-14","end":"2026-12-14"}});
    call(&mut c, 2, ack).unwrap();
    assert_eq!(check(&mut c)["comparable"], 1);
}
