use super::call;
use crate::{account, db, dispatch, register};
use rusqlite::Connection;
use serde_json::{Value, json};

fn service() -> Value {
    json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"start":"2027-04-19","frequency":"monthly","name":"Service","amount":"-900","category":"Home / Service"})
}
fn file() -> Connection {
    let mut c = db(":memory:").unwrap();
    account(&c, "Fictional everyday", "Everyday", "2027-04-14", 70000).unwrap();
    account(&c, "Separate", "Savings", "2027-04-14", 210000).unwrap();
    dispatch(&mut c, service()).unwrap();
    dispatch(&mut c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"start":"2027-04-18","frequency":"monthly_previous_weekday","name":"Pay","amount":"2000","category":"Salary"})).unwrap();
    for name in ["Scheduled", "Early service"] {
        call(
            &mut c,
            1,
            json!({"type":"create_scenario","name":name,"approve":true}),
        )
        .unwrap();
    }
    c
}
fn read() -> Value {
    json!({"type":"compare_scenarios","as_of":"2027-04-14","through":"2027-05-21","left_id":1,"right_id":2})
}
fn proposal(c: &mut Connection, to: &str) -> Value {
    let mut req = read();
    let response = call(c, 1, req.clone()).unwrap();
    let choice = response["comparison"]["choices"]
        .as_array()
        .unwrap()
        .iter()
        .find(|i| i["due"] == "2027-04-19")
        .unwrap();
    req["proposal"] = json!({"item":choice,"to":to});
    req
}
fn save(c: &mut Connection, to: &str) -> Value {
    let q = proposal(c, to);
    let result = call(c, 1, q).unwrap();
    json!({"type":"save_scenario_move","approve":true,"reviewed":result["comparison"]})
}
#[test]
fn replacement_flows_to_every_consumer_without_a_reversal_or_new_payment() {
    let mut c = file();
    let ledger = register(&c, 1).unwrap();
    let bills = crate::bills::list(&c, 1).unwrap();
    let mut req = read();
    req["through"] = json!("2027-04-21");
    let before = call(&mut c, 1, req.clone()).unwrap();
    let action = save(&mut c, "2027-04-15");
    assert_eq!(call(&mut c, 1, req.clone()).unwrap(), before);
    call(&mut c, 1, action.clone()).unwrap();
    assert!(call(&mut c, 1, action).is_err());
    let after = call(&mut c, 1, req.clone()).unwrap();
    let diff = &after["comparison"];
    assert_eq!(diff["left"], before["comparison"]["left"]);
    assert_eq!(
        diff["differences"],
        json!([-90000, -90000, -90000, -90000, 0, 0, 0])
    );
    assert_eq!(diff["left"]["low_cents"], 70000);
    assert_eq!(diff["right"]["low_date"], "2027-04-15");
    assert_eq!(diff["right"]["low_cents"], -20000);
    assert_eq!(diff["right"]["shortfall_cents"], 20000);
    let calendar = call(
        &mut c,
        1,
        json!({"type":"calendar_range","as_of":"2027-04-14",
        "from":"2027-04-15","through":"2027-04-21","scenario_id":2}),
    )
    .unwrap();
    let totals = &calendar["calendar"]["totals"];
    assert_eq!(totals["adjustment_out_cents"], 0);
    for path in ["baseline", "scenario"] {
        assert_eq!(totals[path]["event_count"], 2);
        assert_eq!(totals[path]["inflow_cents"], 200000);
        assert_eq!(totals[path]["outflow_cents"], 90000);
        assert_eq!(totals[path]["closing_cents"], 180000);
    }
    assert_eq!(totals["scenario"]["low_cents"], -20000);
    assert_eq!(totals["scenario"]["low_date"], "2027-04-15");
    for side in ["left", "right"] {
        assert_eq!(diff[side]["closing_cents"], 180000);
    }
    let days = &diff["right"]["snapshot"]["days"];
    assert_eq!(days[0]["occurrences"][0]["original_date"], "2027-04-19");
    assert_eq!(
        days[0]["occurrences"][0]["occurrence_id"],
        diff["left"]["snapshot"]["days"][4]["occurrences"][0]["occurrence_id"]
    );
    assert_eq!(days[4]["occurrences"], json!([]));
    let outlook=call(&mut c,1,json!({"type":"outlook","month":"2027-04-01","as_of":"2027-04-14","buffer":"0","scenario_id":2})).unwrap();
    let projection = crate::budget::view(&c, 1, "2027-04-01", "2027-04-14", 2, 0, true).unwrap();
    assert_eq!(projection["scenario_summary"]["low"], -20000);
    assert_eq!(projection["baseline_summary"]["low"], 70000);
    assert_eq!(projection["adjustments"], json!([]));
    assert_eq!(outlook["outlook"]["scenario_summary"]["low"], -20000);
    assert_eq!(
        outlook["outlook"]["scenario_summary"]["low_date"],
        "2027-04-15"
    );
    assert_eq!(outlook["outlook"]["scenario_summary"]["closing"], 180000);
    let payday = crate::payday::estimate(&c, 1, "2027-04-14", "2027-04-16", "0", 2).unwrap();
    assert_eq!(payday["reserved"], 90000);
    assert_eq!(payday["events"][0]["original_date"], "2027-04-19");
    let all = call(&mut c, 1, read()).unwrap();
    assert_eq!(
        all["comparison"]["right"]["snapshot"]["days"][34]["occurrences"][0]["name"],
        "Service"
    );
    assert_eq!(register(&c, 1).unwrap(), ledger);
    assert_eq!(crate::bills::list(&c, 1).unwrap(), bills);
    let undo = save(&mut c, "2027-04-19");
    call(&mut c, 1, undo).unwrap();
    assert_eq!(
        call(&mut c, 1, req).unwrap()["comparison"]["right"]["low_cents"],
        70000
    );
}
#[test]
fn refuse_cross_account_collision_stale_recycled_rule_and_changed_preview() {
    let mut c = file();
    assert!(call(&mut c, 2, read()).is_err());
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"create_scenario","name":"scheduled","approve":true})
        )
        .is_err()
    );
    for to in ["2027-04-14", "2027-04-19", "2027-05-19", "2027-05-22"] {
        let q = proposal(&mut c, to);
        assert!(call(&mut c, 1, q).is_err());
    }
    let q = proposal(&mut c, "2027-04-15");
    let ok = save(&mut c, "2027-04-15");
    let mut denied = ok.clone();
    denied["approve"] = json!(false);
    assert!(call(&mut c, 1, denied).is_err());
    let mut wrong = ok.clone();
    wrong["reviewed"]["right"]["low_cents"] = json!(20000);
    assert!(call(&mut c, 1, wrong).is_err());
    assert!(call(&mut c, 2, ok.clone()).is_err());
    let mut bad = q.clone();
    bad["proposal"]["item"]["bill_id"] = json!(99);
    assert!(call(&mut c, 1, bad).is_err());
    // Retire both rows so a new, otherwise identical rule receives ID 1.
    for id in [2, 1] {
        dispatch(
            &mut c,
            json!({"command":"remove_bill","id":1,"source":"recurring","bill_id":id}),
        )
        .unwrap();
    }
    assert_eq!(dispatch(&mut c, service()).unwrap()["id"], 1);
    assert!(call(&mut c, 1, q).is_err());
    assert!(call(&mut c, 1, ok).is_err());
}
#[test]
fn moved_across_month_replaces_cash_and_expense_and_match_takes_precedence() {
    let mut c = file();
    let action = save(&mut c, "2027-05-02");
    call(&mut c, 1, action).unwrap();
    for (month, base, alt) in [("2027-04-01", 90000, 0), ("2027-05-01", 90000, 180000)] {
        let b = crate::budget::view(&c, 1, month, "2027-04-14", 2, 0, true).unwrap();
        let row = b["rows"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["category"] == "Home / Service")
            .unwrap();
        assert_eq!(row["baseline"], base);
        assert_eq!(row["projected"], alt);
    }
    let prior = save(&mut c, "2027-04-15");
    let entry=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-04-15","payee":"Service","amount":"-900","category":"Home / Service"})).unwrap();
    dispatch(&mut c,json!({"command":"match_bill","id":1,"entry_id":entry["id"],"date":"2027-04-19","source":"recurring","bill_id":1,"name":"Service","cents":-90000})).unwrap();
    assert!(call(&mut c, 1, prior).is_err());
    let mut r = read();
    r["as_of"] = json!("2027-04-15");
    r["through"] = json!("2027-05-03");
    let result = call(&mut c, 1, r).unwrap();
    assert_eq!(result["comparison"]["right"]["closing_cents"], 180000);
    assert_eq!(result["comparison"]["choices"].as_array().unwrap().len(), 1);
}

#[test]
fn one_time_move_restores_and_an_edited_source_retires_the_choice() {
    let mut c = file();
    let mut bill = json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"start":"2027-04-20",
        "frequency":"once","name":"Plumber","amount":"-40","category":"Home"});
    dispatch(&mut c, bill.clone()).unwrap();
    let q = call(&mut c, 1, read()).unwrap();
    let it = &q["comparison"]["choices"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["name"] == "Plumber")
        .unwrap();
    let mut req = read();
    req["proposal"] = json!({"item":it,"to":"2027-04-15"});
    let approved = call(&mut c, 1, req).unwrap();
    let act = json!({"type":"save_scenario_move","approve":true,"reviewed":approved["comparison"]});
    call(&mut c, 1, act).unwrap();
    let get = |c: &mut Connection| call(c, 1, read()).unwrap()["comparison"]["right"].clone();
    assert_eq!(get(&mut c)["low_cents"], 66000);
    bill["bill_id"] = json!(1);
    dispatch(&mut c, bill.clone()).unwrap();
    assert_eq!(get(&mut c)["low_cents"], 66000);
    bill["amount"] = json!("-42");
    dispatch(&mut c, bill).unwrap();
    let changed = get(&mut c);
    assert_eq!(changed["low_cents"], 70000);
    assert_eq!(changed["inactive_moves"], 1);
    assert_eq!(
        changed["snapshot"]["days"][5]["occurrences"][0]["cents"],
        -4200
    );
}
#[test]
fn proposed_move_cannot_be_saved_after_posting_or_scenario_edits() {
    let mut c = file();
    let approved = save(&mut c, "2027-04-15");
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-04-14","payee":"Coffee","amount":"-4.50","category":"Dining"})).unwrap();
    assert!(call(&mut c, 1, approved).is_err());
    let changed = save(&mut c, "2027-04-15");
    dispatch(&mut c,json!({"command":"save_scenario","id":1,"scenario_id":2,"name":"Changed","revision":1,"events":[]})).unwrap();
    assert!(call(&mut c, 1, changed).is_err());
    assert_eq!(
        call(&mut c, 1, read()).unwrap()["comparison"]["right"]["low_cents"],
        69550
    );
}

#[test]
fn saved_forecast_uses_original_due_for_posting_match_without_edits_to_history() {
    let mut c = file();
    let movement = save(&mut c, "2027-04-15");
    call(&mut c, 1, movement).unwrap();
    let forecast=call(&mut c,1,json!({"type":"forecast_preview","as_of":"2027-04-14","through":"2027-04-21","scenario_id":2})).unwrap();
    call(
        &mut c,
        1,
        json!({"type":"save_forecast","reviewed":forecast["snapshot"],"approve":true}),
    )
    .unwrap();
    let undo = save(&mut c, "2027-04-19");
    call(&mut c, 1, undo).unwrap();
    let entry=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-04-15","payee":"Service","amount":"-900","category":"Home / Service"})).unwrap();
    dispatch(&mut c,json!({"command":"match_bill","id":1,"entry_id":entry["id"],"date":"2027-04-19","source":"recurring","bill_id":1,"name":"Service","cents":-90000})).unwrap();
    let result = call(
        &mut c,
        1,
        json!({"type":"forecast_vs_actual","snapshot_id":1}),
    )
    .unwrap();
    let day = &result["report"]["days"][0];
    assert_eq!(day["saved_cents"], -20000);
    assert_eq!(day["variance_cents"], 0);
    assert_eq!(day["evidence"].as_array().unwrap().len(), 1);
    assert_eq!(day["evidence"][0]["posting"]["entry_id"], entry["id"]);
    assert_eq!(
        day["evidence"][0]["occurrence"]["original_date"],
        "2027-04-19"
    );
}
