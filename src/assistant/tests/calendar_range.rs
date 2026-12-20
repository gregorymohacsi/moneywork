use super::call;
use crate::{account, db, dispatch};
use rusqlite::Connection;
use serde_json::{Value, json};

fn household() -> Connection {
    let mut c = db(":memory:").unwrap();
    account(&c, "Fictional everyday", "Everyday", "2027-01-14", 70000).unwrap();
    account(&c, "Fictional reserve", "Savings", "2027-01-01", 30000).unwrap();
    dispatch(&mut c,json!({"command":"add_entry","id":1,"payee":"Books","amount":"-250","category":"Other","date":"2027-01-16"})).unwrap();
    for (day, name, amount) in [
        ("18", "Salary", "5000"),
        ("19", "Mortgage", "-2400"),
        ("20", "Loan", "-350"),
    ] {
        dispatch(&mut c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":name,"start":format!("2027-01-{day}"),"amount":amount,"category":"Other","frequency":"once"})).unwrap();
    }
    c.execute_batch("INSERT INTO scenarios(id,account_id,name) VALUES(1,1,'Late salary');
        INSERT INTO scenario_events(scenario_id,date,name,cents) VALUES(1,'2027-01-18','Delay',-500000),(1,'2027-01-21','Late pay',500000);").unwrap();
    c
}
fn query(from: u32, to: u32) -> Value {
    json!({"type":"calendar_range","from":format!("2027-01-{from:02}"),"through":format!("2027-01-{to:02}"),"as_of":"2027-01-17","scenario_id":1})
}

#[test]
fn inclusive_spans_share_one_source_and_explain_signed_changes() {
    let mut c = household();
    let before = c.total_changes();
    let mut request = query(14, 31);
    request["include_ranges"] = json!(true);
    let full = call(&mut c, 1, request).unwrap();
    let spans = full["calendar"]["ranges"].as_object().unwrap();
    assert_eq!(spans.len(), 171);
    let read = call(&mut c, 1, query(20, 16)).unwrap();
    assert_eq!(read, call(&mut c, 1, query(16, 20)).unwrap());
    let range = &read["calendar"];
    let t = &range["totals"];
    assert_eq!(t, &spans["2027-01-16/2027-01-20"]);
    assert_eq!(range["postings"][0]["entry_id"], 1);
    assert_eq!(range["adjustments"].as_array().unwrap().len(), 1);
    assert_eq!(t["posted"]["closing_cents"], 45000);
    assert_eq!(t["baseline"]["closing_cents"], 270000);
    assert_eq!(t["baseline"]["low_date"], "2027-01-16");
    assert_eq!(
        t["scenario"],
        json!({"opening_cents":70000,"inflow_cents":500000,
        "outflow_cents":800000,"net_cents":-300000,"closing_cents":-230000,
        "low_cents":-230000,"low_date":"2027-01-20","event_count":5})
    );
    assert_eq!(t["adjustment_out_cents"], 500000);
    assert_eq!(c.total_changes(), before);
}
#[test]
fn missing_dates_are_distinct_from_zero_and_quiet_carry() {
    let mut c = household();
    let missing = call(&mut c, 1, query(1, 13)).unwrap();
    assert_eq!(missing["calendar"]["baseline"], json!([]));
    assert!(missing["calendar"]["totals"].is_null());
    assert!(call(&mut c, 1, query(1, 16)).unwrap()["calendar"]["totals"].is_null());
    let one = call(&mut c, 1, query(17, 17)).unwrap();
    let quiet = &one["calendar"]["totals"]["posted"];
    assert_eq!(quiet["net_cents"], 0);
    assert_eq!(quiet["opening_cents"], 45000);
    assert_eq!(quiet["low_date"], "2027-01-17");
    c.execute("UPDATE accounts SET opening_cents=25000 WHERE id=1", [])
        .unwrap();
    let zero = call(&mut c, 1, query(16, 17)).unwrap();
    assert_eq!(zero["calendar"]["totals"]["posted"]["low_cents"], 0);
    assert_eq!(
        zero["calendar"]["totals"]["posted"]["low_date"],
        "2027-01-16"
    );
}
#[test]
fn split_and_transfer_have_one_cash_effect_and_matched_salary_counts_once() {
    let mut c = household();
    dispatch(&mut c,json!({"command":"save_split","id":1,"entry_id":1,"revision":0,"parts":[{"category":"A","amount":"19.99"},{"category":"B","amount":"230.01"}]})).unwrap();
    dispatch(
        &mut c,
        json!({"command":"transfer","from":2,"to":1,"date":"2027-01-17","amount":"50.01"}),
    )
    .unwrap();
    let salary=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-18","payee":"Employer","amount":"5000","category":"Salary"})).unwrap();
    dispatch(&mut c,json!({"command":"match_bill","id":1,"entry_id":salary["id"],"source":"once","bill_id":1,"date":"2027-01-18","name":"Salary","cents":500000})).unwrap();
    for cut in ["2027-01-17", "2027-01-18"] {
        let mut q = query(16, 18);
        q["scenario_id"] = json!(0);
        q["as_of"] = json!(cut);
        let response = call(&mut c, 1, q).unwrap();
        let cash = &response["calendar"]["totals"]["baseline"];
        assert_eq!(cash["event_count"], 3);
        assert_eq!(cash["inflow_cents"], 505001);
        assert_eq!(cash["outflow_cents"], 25000);
        assert_eq!(cash["closing_cents"], 550001);
        assert!(response["calendar"]["totals"]["scenario"].is_null());
    }
}
#[test]
fn manual_opening_uses_original_forecast_anchor_and_no_posted_rows() {
    let mut c = household();
    let q = json!({"type":"calendar_range","from":"2027-01-19","through":"2027-01-20","manual":{"start":"2027-01-01","opening_cents":-50}});
    let answer = call(&mut c, 1, q).unwrap();
    let cal = &answer["calendar"];
    assert!(cal["totals"]["posted"].is_null());
    assert_eq!(cal["postings"], json!([]));
    assert!(cal["coverage"].is_null());
    assert_eq!(cal["totals"]["baseline"]["opening_cents"], 499950);
    assert_eq!(cal["totals"]["baseline"]["closing_cents"], 224950);
}
#[test]
fn rejects_foreign_scenario_bad_dates_conflicting_models_and_damaged_links() {
    let mut c = household();
    assert!(call(&mut c, 2, query(1, 31)).is_err());
    assert!(call(&mut c, 0, query(1, 31)).is_err());
    for (field, value) in [
        ("from", json!("2015-12-31")),
        ("through", json!("2027-01-32")),
        ("manual", json!({"start":"2027-01-01","opening_cents":999})),
        ("approve", json!(true)),
        ("as_of", Value::Null),
    ] {
        let mut q = query(1, 31);
        q[field] = value;
        assert!(call(&mut c, 1, q).is_err());
    }
    let mut q = query(1, 31);
    q["scenario_id"] = json!(0);
    assert_eq!(
        call(&mut c, 2, q.clone()).unwrap()["calendar"]["postings"],
        json!([])
    );
    c.execute(
        "INSERT INTO bill_review VALUES(2,'once',1,'2027-01-16','Invalid',-25000,'Other',1)",
        [],
    )
    .unwrap();
    assert!(call(&mut c, 2, q).is_err());
}
