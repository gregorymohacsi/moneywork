use super::*;
use crate::{account, dispatch, payday};

fn question(day: &str) -> Value {
    json!({"type":"weekly_review","as_of":day})
}

#[test]
fn weekly_review_dated_closings_are_distinct_from_missing_or_resolved() {
    let mut c = db(":memory:").unwrap();
    let a = account(&c, "Fictional", "Everyday", "2027-01-01", 10000).unwrap();
    let b = account(&c, "Other", "Savings", "2027-01-01", 20000).unwrap();
    for (id, day, bank) in [
        (a, "2027-01-17", 9999),
        (a, "2027-01-17", 10500),
        (b, "2027-01-17", 10501),
        (a, "2027-01-18", 0),
    ] {
        payday::record_import(&c, id, [day].into_iter()).unwrap();
        c.execute(
            "INSERT INTO statement_sources VALUES(?1,'Fictional.ofx','ofx',?2,?3)",
            params![c.last_insert_rowid(), bank, day],
        )
        .unwrap();
    }
    payday::record_import(&c, a, ["2027-01-03"].into_iter()).unwrap();
    let read = |c: &mut Connection, day: &str| call(c, a, question(day)).unwrap()["review"].clone();
    let unknown = read(&mut c, "2027-01-16");
    assert_eq!(unknown["open"], json!([]));
    assert_eq!(unknown["coverage"]["imports_without_comparable_close"], 1);
    assert!(unknown["coverage"]["latest_difference_cents"].is_null());
    let gap = read(&mut c, "2027-01-17");
    assert_eq!(gap["open"].as_array().unwrap().len(), 1);
    let item = &gap["open"][0];
    assert_eq!(item["status"], "difference");
    assert_eq!(item["cents"], -500);
    assert_eq!(item["batch_id"], 2);
    assert_eq!(item["bank_cents"], 10500);
    assert_eq!(item["register_cents"], 10000);
    assert_eq!(gap["coverage"]["latest_bank_date"], "2027-01-17");
    dispatch(&mut c,json!({"command":"add_entry","id":a,"date":"2027-01-17","payee":"Correction","category":"Other","amount":"5"})).unwrap();
    let fixed = read(&mut c, "2027-01-17");
    assert_eq!(fixed["coverage"]["latest_difference_cents"], 0);
    assert_eq!(fixed["open"], json!([]));
    assert_eq!(fixed["resolved"][0]["status"], "balanced");
    assert_eq!(fixed["resolved"][0]["batch_id"], 2);
    assert!(fixed["coverage"]["reconciled_through"].is_null());
    assert!(
        read(&mut c, "2027-01-24")["resolved"]
            .as_array()
            .unwrap()
            .is_empty()
    );
}

#[test]
fn weekly_review_carries_open_items_and_keeps_split_review_separate_from_clearing() {
    let mut c = db(":memory:").unwrap();
    let a = account(&c, "Fictional", "Everyday", "2027-01-01", 10000).unwrap();
    let import = json!({"type":"draft_import","source_name":"Fiction.csv","format":"csv","text":"Date,Unique Id,Payee,Amount\n2027-01-04,s,Shop,-10\n2027-01-16,b,Shop,-10\n2027-01-18,c,Later,-10"});
    let draft = call(&mut c, a, import).unwrap();
    let ids = call(
        &mut c,
        a,
        json!({"type":"commit","token":draft["token"],"rows":[0,1,2],"approve":true}),
    )
    .unwrap()["entry_ids"]
        .clone();
    c.execute(
        "INSERT INTO entry_splits VALUES(?1,1,'Home',-400),(?1,2,'Food',-600)",
        [ids[1].as_i64().unwrap()],
    )
    .unwrap();
    // Version 4 history can contain a closed statement with inbox work outstanding.
    // Retain read compatibility without permitting the old write through the API.
    assert!(call(&mut c,a,json!({"type":"draft_reconciliation","start":"2027-01-01","end":"2027-01-17","opening":"100","closing":"80","cleared":[ids[0],ids[1]]})).is_err());
    c.execute("INSERT INTO statements VALUES(1,?1,'2027-01-01','2027-01-17',10000,8000)",[a]).unwrap();
    for key in &ids.as_array().unwrap()[..2]{c.execute("INSERT INTO cleared VALUES(?1,1)",[key.as_i64().unwrap()]).unwrap();}
    let q = question("2027-01-17");
    let data = call(&mut c, a, q.clone()).unwrap();
    let r = &data["review"];
    assert_eq!(r["week_start"], "2027-01-11");
    assert_eq!(r["open"].as_array().unwrap().len(), 2);
    assert_eq!(r["open"][0]["entry_id"], ids[0]);
    assert_eq!(r["open"][1]["entry_id"], ids[1]);
    assert_eq!(r["open"][1]["cents"], -1000);
    assert_eq!(r["open"][1]["cleared_through"], "2027-01-17");
    assert_eq!(r["coverage"]["reconciled_through"], "2027-01-17");
    assert!(r["coverage"]["latest_bank_date"].is_null());
    let batch = call(&mut c, a, json!({"type":"statement_batch","batch_id":1})).unwrap();
    call(&mut c,a,json!({"type":"review_statement_rows","batch_id":1,"entry_ids":[ids[1]],"revision":batch["batch"]["revision"],"approve":true})).unwrap();
    let after = call(&mut c, a, q).unwrap();
    assert_eq!(after["review"]["open"].as_array().unwrap().len(), 1);
    assert_eq!(after["review"]["resolved"][0]["entry_id"], ids[1]);
    assert_eq!(after["review"]["resolved"][0]["status"], "reviewed");
}

#[test]
fn weekly_review_keys_occurrences_by_account_series_and_due_day() {
    let mut c = db(":memory:").unwrap();
    let a = account(&c, "Fictional", "Everyday", "2026-12-01", 10000).unwrap();
    let b = account(&c, "Other", "Cash", "2026-12-01", 20000).unwrap();
    let add = |c: &mut Connection, id, day: &str, name: &str, amount: &str, freq: &str| {
        dispatch(c,json!({"command":"save_bill","id":id,"source":"once","bill_id":0,"name":name,"start":day,"end":"","amount":amount,"category":"Food","frequency":freq})).unwrap()["id"].as_i64().unwrap()
    };
    let bill = add(&mut c, a, "2026-12-15", "Delivery", "-10", "monthly");
    add(&mut c, a, "2027-01-17", "Today", "-10", "monthly");
    add(&mut c, a, "2027-01-10", "Income", "25", "monthly");
    add(&mut c, b, "2027-01-10", "Private", "-10", "monthly");
    let q = question("2027-01-17");
    let before = call(&mut c, a, q.clone()).unwrap();
    let rows = &before["review"]["open"];
    assert_eq!(rows.as_array().unwrap().len(), 2);
    assert_eq!(rows[0]["date"], "2026-12-15");
    assert_eq!(rows[1]["date"], "2027-01-15");
    let mut req = json!({"command":"skip_bill","id":a,"source":"recurring","bill_id":bill,"date":"2027-01-15","name":"Delivery","cents":-1000});
    dispatch(&mut c, req.clone()).unwrap();
    let skipped = call(&mut c, a, q.clone()).unwrap();
    assert_eq!(skipped["review"]["open"].as_array().unwrap().len(), 1);
    assert_eq!(skipped["review"]["resolved"][0]["status"], "skipped");
    req["command"] = json!("undo_bill_review");
    dispatch(&mut c, req.clone()).unwrap();
    assert_eq!(call(&mut c, a, q.clone()).unwrap(), before);
    let paid=dispatch(&mut c,json!({"command":"add_entry","id":a,"date":"2027-01-16","payee":"Example","category":"Food","amount":"-10"})).unwrap();
    req["command"] = json!("match_bill");
    req["entry_id"] = paid["id"].clone();
    dispatch(&mut c, req).unwrap();
    let matched = call(&mut c, a, q).unwrap();
    assert_eq!(matched["review"]["resolved"][0]["status"], "matched");
    assert_eq!(
        matched["review"]["resolved"][0]["matched_entry_id"],
        paid["id"]
    );
    assert_eq!(matched["review"]["open"].as_array().unwrap().len(), 1);
}

#[test]
fn weekly_review_is_read_only_with_explicit_scope_and_cutoff() {
    let mut c = db(":memory:").unwrap();
    let a = account(&c, "Fictional", "Everyday", "2027-01-01", 0).unwrap();
    c.execute_batch("PRAGMA query_only=ON").unwrap();
    let q = question("2027-01-07");
    assert_eq!(
        serde_json::from_value::<Action>(q.clone())
            .unwrap()
            .access_mode(),
        OpenFlags::SQLITE_OPEN_READ_ONLY
    );
    assert!(call(&mut c, 0, q.clone()).is_err());
    assert!(call(&mut c, 999, q.clone()).is_err());
    for day in ["2026-12-31", "2027-02-29", ""] {
        assert!(call(&mut c, a, question(day)).is_err());
    }
    let mut extra = q.clone();
    extra["approve"] = json!(true);
    assert!(call(&mut c, a, extra).is_err());
    let before = c.total_changes();
    let data = call(&mut c, a, q).unwrap();
    assert_eq!(data["review"]["open"], json!([]));
    assert_eq!(data["review"]["resolved"], json!([]));
    assert_eq!(c.total_changes(), before);
}

#[test]
fn weekly_review_pilot_caps_labels_and_preserves_full_counts() {
    let c = db(":memory:").unwrap();
    let account = account(&c, "Fictional", "Everyday", "2027-01-01", 0).unwrap();
    for _ in 0..23 {
        c.execute(
            "INSERT INTO entries(account_id,date,payee,cents,category,kind)
            VALUES(?1,'2027-01-16',?2,-100,?2,'unreviewed')",
            params![account, "ā".repeat(140)],
        )
        .unwrap();
    }
    let report = crate::weekly_review::read(&c, account, "2027-01-17").unwrap();
    let limited =
        serde_json::to_value(report.limit_evidence(20, |s| s.chars().take(120).collect())).unwrap();
    assert_eq!(limited["open_count"], 23);
    assert_eq!(limited["open_truncated"], true);
    assert_eq!(limited["resolved_truncated"], false);
    assert_eq!(limited["open"].as_array().unwrap().len(), 20);
    assert_eq!(limited["open"][0]["label"], "ā".repeat(120));
    assert_eq!(limited["open"][0]["category"], "ā".repeat(120));
    assert_eq!(limited["open"][19]["entry_id"], 20);
}

#[test]
fn weekly_review_rejects_a_corrupt_cross_account_bill_link() {
    let c = db(":memory:").unwrap();
    let a = account(&c, "Fictional", "Everyday", "2027-01-01", 0).unwrap();
    let b = account(&c, "Reserve", "Cash", "2027-01-01", 0).unwrap();
    c.execute(
        "INSERT INTO entries(account_id,date,payee,cents,category,kind)
        VALUES(?1,'2027-01-16','Private',-100,'Other','classified')",
        [b],
    )
    .unwrap();
    c.execute(
        "INSERT INTO bill_review VALUES(?1,'once',1,'2027-01-15','Example',-100,'Other',?2)",
        params![a, c.last_insert_rowid()],
    )
    .unwrap();
    assert!(crate::weekly_review::read(&c, a, "2027-01-17").is_err());
}
