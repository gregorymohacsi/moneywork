use super::*;
use crate::{account, dispatch, register};

const WEEK: &str = "Date,Unique Id,Payee,Amount,Memo,Type
2027-01-05,n1,Koru Payroll,2200.00,Salary,CREDIT
2027-01-06,n2,Kauri Dental,-28.90,POS,DEBIT
2027-01-06,n3,Transfer to rainy day,-125.00,,XFER
2027-01-07,n4,Visa repayment,-250.00,,DEBIT
2027-01-08,n5,EFTPOS NEW WORLD 15,-100.01,Riverside,POS
2027-01-09,n6,Example Power,-125.35,Autopay,DEBIT
2027-01-10,n7,Tui Cafe,-6.40,Flat white,POS
2027-01-10,n8,Tui Cafe,-6.40,Flat white,POS";

fn seed(c: &mut Connection) {
    for (name, kind, amount) in [
        ("Everyday", "Everyday", 100000),
        ("Rainy day", "Savings", 0),
        ("Visa", "Credit card", -25000),
    ] {
        account(c, name, kind, "2027-01-01", amount).unwrap();
    }
    for (id, payee, date, amount, category) in [
        (1, "Kauri Dental", "2027-01-05", "-28.90", "Health"),
        (2, "Transfer", "2027-01-07", "125", "Other"),
        (3, "Payment received", "2027-01-08", "250", "Other"),
    ] {
        dispatch(c,json!({"command":"add_entry","id":id,"date":date,"payee":payee,"amount":amount,"category":category,"memo":"Keep handwritten note"})).unwrap();
    }
    dispatch(c,json!({"command":"save_split","id":1,"entry_id":1,"revision":0,"parts":[{"category":"Health","amount":"25"},{"category":"Other","amount":"3.90"}]})).unwrap();
    for (name, due, value, category) in [
        ("Koru Payroll", "2027-01-06", "2200", "Salary"),
        ("Example Power", "2027-01-11", "-120", "Power"),
    ] {
        dispatch(c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":name,"start":due,"end":"","amount":value,"category":category,"frequency":"monthly"})).unwrap();
    }
}
fn rule() -> Value {
    json!({"name":"Food and supplies","priority":10,"enabled":true,"conditions":[
        {"group":1,"field":"Payee","op":"Regex","value":"^EFTPOS NEW WORLD [0-9]+"},
        {"group":1,"field":"Description","op":"Starts with","value":"rive"},
        {"group":1,"field":"Account","op":"Exact","value":"Everyday"},
        {"group":1,"field":"Type","op":"Exact","value":"Payment"},
        {"group":1,"field":"Amount","op":"Between","value":"50","upper":"300"},
        {"group":2,"field":"Payee","op":"Contains","value":"Paknsave"}],
        "actions":{"payee":"New World","tags":["family"],"split":[{"category":"Supplies","value":"10.00"},{"category":"Food","value":"75%"},{"category":"Other","value":"25%"}]}})
}
fn save(c: &mut Connection, rule: &Value) -> Value {
    let revision = call(c, 1, json!({"type":"transaction_rules"})).unwrap();
    call(c,1,json!({"type":"save_rule","rule":rule,"revision":revision["result"]["revision"],"approve":true})).unwrap()["result"].clone()
}
fn draft(c: &mut Connection, text: &str) -> Value {
    let mut q = json!({"type":"preview_import","format":"csv","text":text});
    let preview = call(c, 1, q.clone()).unwrap()["review"].clone();
    q["type"] = json!("draft_import");
    q["fingerprint"] = preview["fingerprint"].clone();
    call(c, 1, q).unwrap()
}
fn accept(d: &Value) -> Value {
    let mut decisions = vec![];
    for (i, r) in d["rows"].as_array().unwrap().iter().enumerate() {
        let choices = r["advice"]["choices"].as_array().unwrap();
        assert!(choices.len() <= 1, "{r}");
        decisions.push(
            json!({"decision":"accept","index":i,"target":(!choices.is_empty()).then_some(0)}),
        );
    }
    json!({"type":"commit","token":d["token"],"rows":(0..decisions.len()).collect::<Vec<_>>(),"decisions":decisions,"approve":true})
}
#[test]
fn nz_week_matches_once_balances_and_preserves_sources() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    save(&mut c, &rule());
    let d = draft(&mut c, WEEK);
    for (i, kind) in [
        (0, "Scheduled"),
        (1, "Manual"),
        (2, "Transfer"),
        (3, "Card repayment"),
        (5, "Scheduled"),
    ] {
        assert_eq!(d["rows"][i]["advice"]["choices"][0]["kind"], kind);
    }
    let post = accept(&d);
    let ids = call(&mut c, 1, post.clone()).unwrap()["entry_ids"].clone();
    assert_eq!(call(&mut c, 1, post).unwrap()["entry_ids"], ids);
    assert_eq!(ids[1], 1);
    let reg = register(&c, 1).unwrap();
    assert_eq!(reg["rows"].as_array().unwrap().len(), 9);
    assert_eq!(reg["rows"][1]["Memo"], "Salary");
    assert!(reg["rows"].as_array().unwrap().iter().any(|r| r["Id"] == 1
        && r["Memo"] == "Keep handwritten note"
        && r["SplitCategories"] == json!(["Health", "Other"])));
    assert_eq!(reg["balance"], 255794);
    assert_eq!(register(&c, 2).unwrap()["balance"], 12500);
    assert_eq!(register(&c, 3).unwrap()["balance"], 0);
    assert_eq!(
        reg["rows"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|v| v["Kind"] == "transfer")
            .count(),
        2
    );
    assert_eq!(
        reg["rows"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|v| v["Payee"] == "Tui Cafe")
            .count(),
        2
    );
    let batch =
        call(&mut c, 1, json!({"type":"statement_batch","batch_id":1})).unwrap()["batch"].clone();
    assert_eq!(batch["rows"][4]["original"]["payee"], "EFTPOS NEW WORLD 15");
    assert_eq!(
        batch["rows"][1]["evidence"]["previous"]["date"],
        "2027-01-05"
    );
    assert!(
        batch["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["reviewed"] == true)
    );
    let split = crate::splits::parts(&c, ids[4].as_i64().unwrap()).unwrap();
    assert_eq!(
        json!(split),
        json!([{"category":"Supplies","cents":-1000},{"category":"Food","cents":-6751},{"category":"Other","cents":-2250}])
    );
    let close = json!({"type":"draft_reconciliation","start":"2027-01-01","end":"2027-01-10","opening":"1000","closing":"2557.94","cleared":ids});
    let period = call(
        &mut c,
        1,
        json!({"type":"reconciliation_period","end":"2027-01-10"}),
    )
    .unwrap()["period"]
        .clone();
    let mark = json!({"type":"save_clearance","entry_ids":ids,"end":"2027-01-10","stamp":period["stamp"],"approve":true});
    let mut other_date = mark.clone();
    other_date["end"] = json!("2027-01-11");
    assert!(call(&mut c, 1, other_date).is_err());
    let blank = call(
        &mut c,
        1,
        json!({"type":"clearance","end":"2027-01-10","entry_ids":ids,"closing":""}),
    )
    .unwrap();
    assert!(blank["result"]["difference"].is_null());
    call(&mut c, 1, mark.clone()).unwrap();
    assert!(call(&mut c, 1, mark).is_err());
    assert_eq!(crate::reconcile::history(&c, 1).unwrap(), json!([]));
    let totals = call(
        &mut c,
        1,
        json!({"type":"clearance","end":"2027-01-10","entry_ids":ids,"closing":"2557.94"}),
    )
    .unwrap();
    assert_eq!(totals["result"]["difference"], 0);
    let op = call(&mut c, 1, close).unwrap();
    call(
        &mut c,
        1,
        json!({"type":"commit","token":op["token"],"rows":[0],"approve":true}),
    )
    .unwrap();
    let b = crate::budget::view(&c, 1, "2027-01-01", "2027-01-10", 0, 30000, true).unwrap();
    assert_eq!(b["baseline_summary"]["closing"], 255794);
    for (category, n) in [
        ("Food", 6751),
        ("Power", 12535),
        ("Salary", 220000),
        ("Health", 2500),
    ] {
        assert!(
            b["rows"]
                .as_array()
                .unwrap()
                .iter()
                .any(|r| r["category"] == category && r["actual"] == n),
            "{category}"
        );
    }
    // The existing payday guard withholds a number in an empty forecast.
    let quiet = crate::payday::estimate(&c, 1, "2027-01-10", "2027-01-25", "300", 0).unwrap();
    assert_eq!(quiet["margin_status"], "no_scheduled_activity");
    dispatch(&mut c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Insurance","start":"2027-01-14","end":"","amount":"-100","category":"Insurance","frequency":"monthly"})).unwrap();
    let room = crate::payday::estimate(&c, 1, "2027-01-10", "2027-01-25", "300", 0).unwrap();
    assert_eq!(room["reserved"], 10000);
    assert_eq!(room["available"], 215794, "{room}");
    let repeat = draft(&mut c, WEEK);
    assert!(
        repeat["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|v| v["status"] == "duplicate")
    );
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"commit","token":repeat["token"],"rows":[0],"approve":true})
        )
        .is_err()
    );
    let overlap = draft(
        &mut c,
        "Date,Payee,Amount,Unique Id\n2027-01-10,Tui Cafe,-6.40,n8\n2027-01-12,Dairy,-3.00,n9",
    );
    call(
        &mut c,
        1,
        json!({"type":"commit","token":overlap["token"],"rows":[1],"approve":true}),
    )
    .unwrap();
    assert_eq!(register(&c, 1).unwrap()["balance"], 255494);
}

#[test]
fn historical_preview_protects_edits_undo_checks_exact_state() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let r = rule();
    let id=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-22","payee":"Paknsave Central","category":"Uncategorised","amount":"-110.01","memo":"family list"})).unwrap()["id"].clone();
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-23","payee":"Paknsave","category":"Personal","amount":"-210.13"})).unwrap();
    let before = register(&c, 1).unwrap();
    let preview =
        call(&mut c, 1, json!({"type":"preview_rule","rule":r})).unwrap()["result"].clone();
    assert_eq!(
        preview["rows"][0]["protected"],
        "Conflict or existing category"
    );
    assert_eq!(preview["rows"][1]["protected"], "");
    assert_eq!(before, register(&c, 1).unwrap());
    let saved = save(&mut c, &r)["rules"][0].clone();
    let review =
        call(&mut c, 1, json!({"type":"preview_rule","rule":saved})).unwrap()["result"].clone();
    let mut apply = json!({"type":"apply_rule","stamp":review["stamp"],"rule_id":saved["id"],"entry_ids":[id,5],"approve":true});
    assert!(call(&mut c, 1, apply.clone()).is_err());
    assert!(
        crate::splits::parts(&c, id.as_i64().unwrap())
            .unwrap()
            .is_empty()
    );
    apply["entry_ids"] = json!([id]);
    call(&mut c, 1, apply.clone()).unwrap();
    assert!(call(&mut c, 1, apply.clone()).is_err());
    let row = register(&c, 1).unwrap()["rows"][2].clone();
    assert_eq!(row["Tags"], "family");
    assert_eq!(row["Memo"], "family list");
    assert_eq!(row["Payee"], "New World");
    let h = crate::rules::audit(&c, 1).unwrap();
    let undo = json!({"type":"undo_rule","history_ids":[h[0]["id"]],"approve":true});
    assert!(call(&mut c, 2, undo.clone()).is_err());
    call(&mut c, 1, undo.clone()).unwrap();
    assert!(call(&mut c, 1, undo).is_err());
    let restored = register(&c, 1).unwrap();
    assert_eq!(restored["balance"], before["balance"]);
    assert_eq!(restored["rows"][2]["Payee"], "Paknsave Central");
    assert_eq!(restored["rows"][2]["Tags"], "");
    assert_eq!(restored["rows"][2]["Category"], "Uncategorised");
    let changed = call(&mut c, 1, json!({"type":"preview_rule","rule":saved})).unwrap();
    apply["stamp"] = changed["result"]["stamp"].clone();
    call(&mut c, 1, apply).unwrap();
    dispatch(&mut c,json!({"command":"save_split","id":1,"entry_id":id,"revision":3,"parts":[{"category":"Books","amount":"10"},{"category":"Supplies","amount":"100.01"}]})).unwrap();
    let h = crate::rules::audit(&c, 1).unwrap();
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"undo_rule","history_ids":[h[0]["id"]],"approve":true})
        )
        .is_err()
    );
    assert_eq!(
        register(&c, 1).unwrap()["rows"][2]["SplitCategories"],
        json!(["Books", "Supplies"])
    );
}
#[test]
fn frequencies_date_ranges_priority_conflicts_flags_and_stale_rules() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let data =
        "Date,Unique Id,Payee,Amount\n2027-01-01,old,Local Gym,-33\n2027-01-08,now,Local Gym,-33";
    let r = json!({"name":"Weekly fitness","priority":20,"enabled":true,"conditions":[
        {"group":1,"field":"Frequency","op":"Exact","value":"weekly"},
        {"group":1,"field":"Weekday","op":"Exact","value":"Fri"},
        {"group":1,"field":"Day","op":"Exact","value":"8"},
        {"group":1,"field":"Date","op":"Between","value":"2027-01-01","upper":"2027-01-31"}],
        "actions":{"category":"Health","subcategory":"Fitness","flag":true}});
    let mut r2 = r.clone();
    r2["name"] = json!("Competing");
    r2["priority"] = json!(5);
    r2["actions"] = json!({"category":"Other"});
    let state = save(&mut c, &r);
    let first = draft(&mut c, data);
    assert_eq!(first["rows"][0]["advice"]["change"]["category"], "");
    assert_eq!(
        first["rows"][1]["advice"]["change"]["category"],
        "Health / Fitness"
    );
    let competing = save(&mut c, &r2);
    assert!(call(&mut c, 1, accept(&first)).is_err());
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"save_rule","revision":state["revision"],"rule":r,"approve":true})
        )
        .is_err()
    );
    let conflict = draft(&mut c, data);
    assert_eq!(conflict["rows"][1]["advice"]["change"]["category"], "Other");
    assert!(
        conflict["rows"][1]["advice"]["change"]["conflict"]
            .as_str()
            .unwrap()
            .contains("Weekly fitness")
    );
    assert_eq!(conflict["rows"][1]["advice"]["exception"], true);
    let mut disable = competing["rules"][0].clone();
    disable["enabled"] = json!(false);
    save(&mut c, &disable);
    let last = draft(&mut c, data);
    let ids = call(&mut c, 1, accept(&last)).unwrap()["entry_ids"].clone();
    assert_eq!(crate::inbox::list(&c, 1).unwrap()["pending"], 1);
    let rev = revision(&c, 1).unwrap();
    crate::inbox::acknowledge(&c, 1, 1, &[ids[1].as_i64().unwrap()], rev, true).unwrap();
    assert_eq!(crate::inbox::list(&c, 1).unwrap()["pending"], 0);
    assert!(
        register(&c, 1).unwrap()["rows"]
            .as_array()
            .unwrap()
            .iter()
            .any(|r| r["Id"] == ids[1]
                && r["Category"] == "Health / Fitness"
                && r["Flagged"] == false)
    );
    let mut invalid = rule();
    invalid["conditions"][0]["value"] = json!("[");
    assert!(call(&mut c, 1, json!({"type":"preview_rule","rule":invalid})).is_err());
}
#[test]
fn matching_tolerances_and_competing_occurrences_cannot_double_apply() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let text = "Date,Unique Id,Payee,Amount\n2027-01-09,b1,Example Power,-125.35\n2027-01-10,b2,Example Power,-125.37";
    let d = draft(&mut c, text);
    assert_eq!(d["rows"][0]["advice"]["exception"], true);
    let before = register(&c, 1).unwrap();
    assert!(call(&mut c, 1, accept(&d)).is_err());
    assert_eq!(register(&c, 1).unwrap(), before);
    let current = crate::rules::manager(&c, 1).unwrap();
    call(&mut c,1,json!({"type":"save_rule","settings":{"days":1,"amount":"5.37"},"revision":current["revision"],"approve":true})).unwrap();
    let fresh = draft(&mut c, text);
    assert_eq!(fresh["rows"][0]["advice"]["choices"], json!([]));
    assert_eq!(fresh["rows"][1]["advice"]["choices"][0]["variance"], -537);
    assert!(call(&mut c,1,json!({"type":"commit","rows":[0],"token":d["token"],"decisions":[{"decision":"accept","index":0,"target":0}],"approve":true})).is_err());
}
#[test]
fn discrepancies_suggest_only_and_unchanged_future_uses_the_plan() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let data = "Date,Unique Id,Payee,Amount\n2027-01-09,u1,Example Power,-125.35\n2027-02-12,u2,Example Power,-126.36";
    let d = draft(&mut c, data);
    call(&mut c, 1, accept(&d)).unwrap();
    let series = crate::bill_review::variances(&c, 1).unwrap();
    assert_eq!(series[0]["estimate"], -12586);
    assert_eq!(series[0]["days"], 1);
    assert_eq!(series[0]["variance"], -636);
    assert_eq!(
        crate::budget::bills_due(&c, 1, "2027-03-11", "2027-03-11").unwrap()[0]["cents"],
        -12000
    );
}

#[test]
fn one_manual_payment_can_retire_its_occurrence_without_duplicate_cash() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let original=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-11","amount":"-120","payee":"Example Power","memo":"Keep me","category":"Utilities"})).unwrap();
    let d = draft(
        &mut c,
        "Date,Unique Id,Payee,Amount\n2027-01-09,pow,Example Power,-122.01",
    );
    let n = d["rows"][0]["advice"]["choices"]
        .as_array()
        .unwrap()
        .iter()
        .position(|v| v["occurrence"]["payee"] == "Example Power")
        .unwrap();
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"commit","approve":true,"rows":[0],"token":d["token"]})
        )
        .is_err()
    );
    let ids = call(
        &mut c,
        1,
        json!({"type":"commit","approve":true,"rows":[0],"token":d["token"],
        "decisions":[{"decision":"accept","target":n,"index":0}]}),
    )
    .unwrap();
    assert_eq!(ids["entry_ids"][0], original["id"]);
    let reg = register(&c, 1).unwrap();
    assert_eq!(reg["balance"], 84909);
    assert_eq!(reg["rows"][2]["Memo"], "Keep me");
    assert_eq!(reg["rows"][2]["Category"], "Utilities");
    let events = crate::budget::bills_due(&c, 1, "2027-01-08", "2027-01-12").unwrap();
    assert_eq!(events.as_array().unwrap().len(), 1);
    assert_eq!(events[0]["cents"], -12201);
    assert_eq!(events[0]["date"], "2027-01-09");
}
#[test]
fn protect_both_provider_collisions_and_keep_identical_no_id_purchases() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let bad = draft(
        &mut c,
        "Date,Unique Id,Payee,Amount\n2027-01-28,dup,Tui Cafe,-6.40\n2027-01-28,dup,Tui Cafe,-6.41",
    );
    assert!(
        bad["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["status"] == "repeated ID in file")
    );
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"commit","approve":true,"rows":[0],"token":bad["token"]})
        )
        .is_err()
    );
    let input = "Date,Payee,Amount\n2027-01-28,Tui Cafe,-6.40\n2027-01-28,Tui Cafe,-6.40";
    let d = draft(&mut c, input);
    assert!(
        d["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["status"] == "possible_duplicate")
    );
    let result = call(
        &mut c,
        1,
        json!({"type":"commit","approve":true,"rows":[0,1],"token":d["token"],
        "decisions":[{"decision":"keep_new","index":0},{"decision":"keep_new","index":1}]}),
    )
    .unwrap();
    assert_ne!(result["entry_ids"][0], result["entry_ids"][1]);
    let replay = draft(&mut c, input);
    assert_eq!(
        replay["rows"][1]["comparison"]["candidates"]
            .as_array()
            .unwrap()
            .len(),
        2
    );
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"commit","approve":true,"rows":[1],"token":replay["token"]})
        )
        .is_err()
    );
    assert_eq!(register(&c, 1).unwrap()["balance"], 95830);
}
#[test]
fn history_flags_and_tags_are_shared_and_require_acknowledgement() {
    let mut c = db(":memory:").unwrap();
    seed(&mut c);
    let original=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-09","amount":"-12","payee":"Garage","category":"Other"})).unwrap();
    let rule=save(&mut c,&json!({"name":"Check garage receipt","priority":1,"enabled":true,"conditions":[
        {"group":1,"field":"Payee","op":"Contains","value":"Garage"}],"actions":{"tags":["vehicle"],"flag":true}}))["rules"][0].clone();
    let preview = call(&mut c, 1, json!({"type":"preview_rule","rule":rule})).unwrap();
    call(&mut c,1,json!({"type":"apply_rule","stamp":preview["result"]["stamp"],"rule_id":rule["id"],"entry_ids":[original["id"]],"approve":true})).unwrap();
    let ask = json!({"type":"query","status":"review","search":"vehicle","start":"2027-01-01","end":"2027-01-31"});
    let flagged = call(&mut c, 1, ask.clone()).unwrap();
    assert_eq!(flagged["rows"][0]["flagged"], true);
    let request = json!({"type":"resolve_flags","entry_ids":[original["id"]],"revision":flagged["revision"],"approve":true});
    assert!(call(&mut c, 2, request.clone()).is_err());
    call(&mut c, 1, request).unwrap();
    assert_eq!(call(&mut c, 1, ask).unwrap()["rows"], json!([]));
}
