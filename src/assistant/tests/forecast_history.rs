use super::call;
use crate::{account, db, dispatch, register};
use rusqlite::Connection;
use serde_json::{Value, json};

fn household() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Fictional everyday", "Everyday", "2027-01-01", 60000).unwrap();
    account(&c, "Fictional savings", "Savings", "2027-01-01", 14000).unwrap();
    c
}
fn bill(c: &mut Connection, name: &str, day: &str, amount: &str) -> Value {
    dispatch(
        c,
        json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":name,
        "start":day,"amount":amount,"category":"Other","frequency":"once"}),
    )
    .unwrap()["id"]
        .clone()
}
fn post(c: &mut Connection, name: &str, day: &str, amount: &str) -> Value {
    dispatch(c,json!({"command":"add_entry","id":1,"payee":name,"date":day,"amount":amount,"category":"Other"})).unwrap()["id"].clone()
}
fn link(c: &mut Connection, bill: Value, entry: Value, day: &str, name: &str, cents: i64) {
    dispatch(
        c,
        json!({"command":"match_bill","id":1,"entry_id":entry,"source":"once","bill_id":bill,
        "date":day,"name":name,"cents":cents}),
    )
    .unwrap();
}
fn preview(c: &mut Connection, scenario: i64) -> Value {
    call(c,1,json!({"type":"forecast_preview","as_of":"2027-01-17","through":"2027-01-22","scenario_id":scenario})).unwrap()["snapshot"].clone()
}
fn save(s: &Value) -> Value {
    json!({"type":"save_forecast","reviewed":s,"approve":true})
}
fn read(id: i64) -> Value {
    json!({"type":"forecast_vs_actual","snapshot_id":id})
}

#[test]
fn matched_timing_explains_the_gap_and_clears_without_counting_splits_or_transfer_peer() {
    let mut c = household();
    let a = bill(&mut c, "Market", "2027-01-18", "-50");
    let b = bill(&mut c, "School", "2027-01-19", "-100");
    let d = bill(&mut c, "From savings", "2027-01-19", "50");
    let e = bill(&mut c, "Refund", "2027-01-20", "60");
    let before = register(&c, 1).unwrap();
    let s = preview(&mut c, 0);
    let saved = call(&mut c, 1, save(&s)).unwrap();
    assert_eq!(register(&c, 1).unwrap(), before);
    let empty = call(&mut c, 1, read(1)).unwrap();
    assert_eq!(empty["report"]["observed_days"], 0);
    assert!(empty["report"]["lows"].is_null());
    assert_eq!(empty["report"]["drivers"], json!([]));
    let due = &empty["report"]["days"][0]["evidence"][0];
    assert_eq!(due["occurrence"]["cents"], -5000);
    assert!(due.get("change_cents").unwrap().is_null());
    let market = post(&mut c, "Market", "2027-01-18", "-50");
    let school = post(&mut c, "School", "2027-01-18", "-100");
    let extra = post(&mut c, "Extra cost", "2027-01-18", "-30");
    dispatch(
        &mut c,
        json!({"command":"save_split","id":1,"entry_id":extra,"revision":0,
        "parts":[{"category":"Parts","amount":"19.99"},{"category":"Labour","amount":"10.01"}]}),
    )
    .unwrap();
    let transfer = dispatch(
        &mut c,
        json!({"command":"transfer","from":2,"to":1,"date":"2027-01-19","amount":"50"}),
    )
    .unwrap();
    let refund = post(&mut c, "Refund", "2027-01-20", "60");
    link(&mut c, a, market.clone(), "2027-01-18", "Market", -5000);
    link(&mut c, b, school.clone(), "2027-01-19", "School", -10000);
    link(
        &mut c,
        d,
        transfer["peer"].clone(),
        "2027-01-19",
        "From savings",
        5000,
    );
    link(&mut c, e, refund.clone(), "2027-01-20", "Refund", 6000);
    let report = &call(&mut c, 1, read(1)).unwrap()["report"];
    let days = &report["days"];
    assert_eq!(report["observed_days"], 3);
    assert_eq!(
        report["lows"],
        json!({"saved_date":"2027-01-19","saved_cents":50000,"posted_date":"2027-01-18","posted_cents":42000,"difference_cents":-8000,"days_moved":-1})
    );
    for (i, (saved, posted, delta, timing)) in [
        (55000, 42000, -13000, -10000),
        (50000, 47000, -3000, 0),
        (56000, 53000, -3000, 0),
    ]
    .iter()
    .enumerate()
    {
        assert_eq!(days[i]["saved_cents"], *saved);
        assert_eq!(days[i]["posted_cents"], *posted);
        assert_eq!(days[i]["variance_cents"], *delta);
        assert_eq!(days[i]["timing_cents"], *timing);
        assert_eq!(days[i]["unlinked_cents"], -3000);
        assert_eq!(days[i]["coverage"], "posted_only");
    }
    assert_eq!(days[0]["evidence"].as_array().unwrap().len(), 3);
    assert_eq!(
        days[0]["evidence"][1]["occurrence"]["occurrence_id"],
        days[1]["evidence"][0]["occurrence"]["occurrence_id"]
    );
    assert_eq!(days[1]["evidence"][0]["posting"]["entry_id"], school);
    assert_eq!(
        days[1]["evidence"][1]["posting"]["entry_id"],
        transfer["peer"]
    );
    assert_eq!(days[1]["evidence"][1]["posting"]["kind"], "transfer");
    assert_eq!(days[0]["evidence"][2]["posting"]["cents"], -3000);
    assert!(days[3]["posted_cents"].is_null());
    assert_eq!(call(&mut c, 1, save(&s)).unwrap(), saved);
    dispatch(
        &mut c,
        json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-21",
        "opening":"600","closing":"530","cleared":[market,school,extra,transfer["peer"],refund]}),
    )
    .unwrap();
    let after = call(&mut c, 1, read(1)).unwrap();
    let days = &after["report"]["days"];
    assert_eq!(days[3]["coverage"], "statement_period");
    assert_eq!(days[3]["posted_cents"], 53000);
    assert!(days[3]["evidence"].as_array().unwrap().is_empty());
    assert_eq!(days[4]["coverage"], "unobserved");
    assert!(days[4]["posted_cents"].is_null() && days[4]["variance_cents"].is_null());
    assert_eq!(register(&c, 1).unwrap()["balance"], 53000);
    assert_eq!(register(&c, 2).unwrap()["balance"], 9000);
}

#[test]
fn preview_is_scoped_stale_safe_and_history_never_replays_live_schedules() {
    let mut c = household();
    let list = json!({"type":"forecast_snapshots"});
    assert_eq!(
        call(&mut c, 1, list.clone()).unwrap()["snapshots"],
        json!([])
    );
    let mut rule = json!({"command":"save_schedule","id":1,"start":"2027-01-18","frequency":"monthly",
        "name":"Fictional insurance","amount":"-29.95"});
    let id = dispatch(&mut c, rule.clone()).unwrap()["id"].clone();
    let mut variant = json!({"command":"save_scenario","id":1,"scenario_id":0,"revision":0,"name":"Repair",
        "events":[{"date":"2027-01-19","name":"Parts","cents":-1051}]});
    dispatch(&mut c, variant.clone()).unwrap();
    let old = preview(&mut c, 1);
    assert_eq!(old["days"][1]["close_cents"], 55954);
    let mut refused = save(&old);
    refused["approve"] = json!(false);
    assert!(call(&mut c, 1, refused).is_err());
    assert!(call(&mut c, 2, save(&old)).is_err());
    assert!(call(&mut c,2,json!({"type":"forecast_preview","as_of":"2027-01-17","through":"2027-01-22","scenario_id":1})).is_err());
    let mut forged = old.clone();
    forged["days"][0]["close_cents"] = json!(1);
    assert!(call(&mut c, 1, save(&forged)).is_err());
    assert_eq!(
        c.query_row(
            "SELECT count(*) FROM sqlite_master WHERE name='forecast_snapshots'",
            [],
            |r| r.get::<_, i64>(0)
        )
        .unwrap(),
        0
    );
    call(&mut c, 1, save(&old)).unwrap();
    let before = call(&mut c, 1, read(1)).unwrap();
    let baseline = preview(&mut c, 0);
    rule["schedule_id"] = id;
    rule["amount"] = json!("-35");
    dispatch(&mut c, rule).unwrap();
    assert!(call(&mut c, 1, save(&baseline)).is_err());
    let stale = preview(&mut c, 1);
    variant["scenario_id"] = json!(1);
    variant["revision"] = json!(1);
    variant["events"][0]["cents"] = json!(-2500);
    dispatch(&mut c, variant).unwrap();
    assert!(call(&mut c, 1, save(&stale)).is_err());
    let new = preview(&mut c, 1);
    assert_eq!(new["days"][1]["close_cents"], 54000);
    assert_eq!(new["context"]["scenario_revision"], 2);
    assert_eq!(call(&mut c, 1, save(&new)).unwrap()["snapshot_id"], 2);
    assert_eq!(call(&mut c, 1, read(1)).unwrap(), before);
    assert_eq!(
        call(&mut c, 1, list.clone()).unwrap()["snapshots"]
            .as_array()
            .unwrap()
            .len(),
        2
    );
    assert!(call(&mut c, 2, read(1)).is_err());
    assert_eq!(call(&mut c, 2, list).unwrap()["snapshots"], json!([]));
    assert!(c.execute("DELETE FROM forecast_snapshots", []).is_err());
    assert!(
        c.execute("UPDATE forecast_snapshots SET payload='{}'", [])
            .is_err()
    );
    let stale = preview(&mut c, 0);
    post(&mut c, "Earlier adjustment", "2027-01-17", "-1.25");
    assert!(call(&mut c, 1, save(&stale)).is_err());
    post(&mut c, "Other", "2027-01-20", "-10");
    let report = call(&mut c, 1, read(1)).unwrap();
    assert_eq!(report["report"]["opening_difference_cents"], -125);
    assert_eq!(report["report"]["days"][2]["variance_cents"], 2921);
    assert_eq!(report["report"]["observed_days"], 1);
    assert_eq!(report["report"]["lows"]["saved_date"], "2027-01-20");
    for (as_of, through) in [
        ("2027-01-17", "2027-01-21"),
        ("2027-01-20", "2027-01-20"),
        ("2027-01-20", "2028-02-15"),
        ("2027-01-20", "2027-02-30"),
    ] {
        assert!(
            call(
                &mut c,
                1,
                json!({"type":"forecast_preview","as_of":as_of,"through":through})
            )
            .is_err()
        );
    }
}

#[test]
fn compare_zoom_keeps_opening_links_and_missing_dates_without_guessing() {
    let mut c = household();
    let first = bill(&mut c, "Workshop", "2027-01-20", "-45.60");
    let s = preview(&mut c, 0);
    call(&mut c, 1, save(&s)).unwrap();
    let early = post(&mut c, "Workshop", "2027-01-18", "-45.60");
    link(&mut c, first, early, "2027-01-20", "Workshop", -4560);
    post(&mut c, "Coffee", "2027-01-20", "-0.01");
    let window = |a: &str, b: &str| json!({"type":"forecast_vs_actual","snapshot_id":1,"from":a,"through":b});
    let r = &call(&mut c, 1, window("2027-01-19", "2027-01-20")).unwrap()["report"];
    assert_eq!(r["observed_days"], 1);
    assert_eq!(r["days"].as_array().unwrap().len(), 2);
    assert!(r["days"][0]["posted_cents"].is_null());
    assert_eq!(r["days"][1]["posted_cents"], 55439);
    assert_eq!(r["days"][1]["variance_cents"], -1);
    assert_eq!(r["days"][1]["timing_cents"], 0);
    assert_eq!(r["days"][1]["evidence"][0]["posting"]["date"], "2027-01-18");
    assert_eq!(r["lows"]["difference_cents"], -1);
    assert_eq!(
        call(&mut c, 1, window("2027-01-19", "2027-01-19")).unwrap()["report"]["lows"],
        Value::Null
    );
    for (from, to) in [
        ("2027-01-17", "2027-01-21"),
        ("2027-01-18", "2027-01-23"),
        ("2027-01-20", "2027-01-19"),
    ] {
        assert!(call(&mut c, 1, window(from, to)).is_err());
    }
}

#[test]
fn reused_source_key_cannot_link_a_new_bill_to_an_old_snapshot() {
    let mut c = household();
    let id = bill(&mut c, "Same name", "2027-01-20", "-5");
    let s = preview(&mut c, 0);
    call(&mut c, 1, save(&s)).unwrap();
    dispatch(
        &mut c,
        json!({"command":"remove_bill","id":1,"source":"once","bill_id":id}),
    )
    .unwrap();
    let new = bill(&mut c, "Same name", "2027-01-20", "-5");
    assert_eq!(new, id);
    let s2 = preview(&mut c, 0);
    assert_ne!(
        s["days"][2]["occurrences"][0]["occurrence_id"],
        s2["days"][2]["occurrences"][0]["occurrence_id"]
    );
    call(&mut c, 1, save(&s2)).unwrap();
    let paid = post(&mut c, "Same name", "2027-01-18", "-5");
    link(&mut c, new, paid, "2027-01-20", "Same name", -500);
    let old_report = call(&mut c, 1, read(1)).unwrap();
    assert_eq!(old_report["report"]["days"][0]["timing_cents"], 0);
    assert_eq!(old_report["report"]["days"][0]["unlinked_cents"], -500);
    assert_eq!(
        old_report["report"]["days"][2]["evidence"][0]["posting"],
        Value::Null
    );
    assert_eq!(
        call(&mut c, 1, read(2)).unwrap()["report"]["days"][0]["timing_cents"],
        -500
    );
}

#[test]
fn late_bill_outside_period_explains_due_date_without_advancing_cash() {
    let mut c = household();
    let bill = bill(&mut c, "Utilities", "2027-01-22", "-12.34");
    let reviewed = preview(&mut c, 0);
    call(&mut c, 1, save(&reviewed)).unwrap();
    let e = post(&mut c, "Utilities", "2027-01-23", "-12.34");
    link(&mut c, bill, e.clone(), "2027-01-22", "Utilities", -1234);
    dispatch(
        &mut c,
        json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-22",
        "opening":"600","closing":"600","cleared":[]}),
    )
    .unwrap();
    let r = call(&mut c, 1, read(1)).unwrap();
    let last = &r["report"]["days"][4];
    assert_eq!(last["saved_cents"], 58766);
    assert_eq!(last["posted_cents"], 60000);
    assert_eq!(last["timing_cents"], 1234);
    assert_eq!(last["evidence"][0]["posting"]["entry_id"], e);
    assert!(r["report"]["context"]["coverage"]["last_entry_id"].is_null());
    assert_eq!(r["report"]["current_coverage"]["last_entry_id"], e);
    assert_eq!(
        r["report"]["current_coverage"]["statement_id"],
        last["statement_id"]
    );
}

#[test]
fn weekday_rollover_and_scenario_agree_with_the_existing_calendar() {
    let mut c = household();
    dispatch(&mut c,json!({"command":"save_schedule","id":1,"start":"2027-01-18","frequency":"monthly_previous_weekday",
        "name":"Payday","amount":"1200.01"})).unwrap();
    dispatch(
        &mut c,
        json!({"command":"save_scenario","id":1,"scenario_id":0,"revision":0,"name":"Weekend",
        "events":[{"date":"2027-04-17","name":"Trip","cents":-1599}]}),
    )
    .unwrap();
    let preview=call(&mut c,1,json!({"type":"forecast_preview","as_of":"2027-04-14","through":"2027-04-30","scenario_id":1})).unwrap();
    let calendar=call(&mut c,1,json!({"type":"outlook","month":"2027-04-01","as_of":"2027-04-14","buffer":"0","scenario_id":1})).unwrap();
    let days = preview["snapshot"]["days"].as_array().unwrap();
    for (i, day) in days.iter().enumerate() {
        let calendar_day = &calendar["outlook"]["scenario"][i + 14];
        assert_eq!(day["date"], calendar_day["date"]);
        assert_eq!(day["close_cents"], calendar_day["balance"]);
    }
    assert_eq!(days[1]["date"], "2027-04-16");
    assert_eq!(days[1]["close_cents"], 180001);
    assert_eq!(days[2]["close_cents"], 178402);
    assert_eq!(days[3]["occurrences"], json!([]));
    let full = call(
        &mut c,
        1,
        json!({"type":"forecast_preview","as_of":"2027-12-31","through":"2028-12-31"}),
    )
    .unwrap();
    assert_eq!(full["snapshot"]["days"].as_array().unwrap().len(), 366);
    assert!(
        call(
            &mut c,
            1,
            json!({"type":"forecast_preview","as_of":"2027-12-31","through":"2029-01-01"})
        )
        .is_err()
    );
}

#[test]
fn difference_drill_shows_only_live_drivers_including_prior_day_and_prior_window() {
    let mut c = household();
    let income = bill(&mut c, "Income", "2027-01-18", "750");
    let rent = bill(&mut c, "Rates", "2027-01-19", "-580");
    let s = preview(&mut c, 0);
    call(&mut c, 1, save(&s)).unwrap();
    let expense = post(&mut c, "Cafe", "2027-01-18", "-7.31");
    let on_time = post(&mut c, "Rates", "2027-01-19", "-580");
    let late = post(&mut c, "Income", "2027-01-20", "750");
    link(&mut c, income, late.clone(), "2027-01-18", "Income", 75000);
    link(&mut c, rent, on_time, "2027-01-19", "Rates", -58000);
    let r=call(&mut c,1,json!({"type":"forecast_vs_actual","snapshot_id":1,"from":"2027-01-19","through":"2027-01-21"})).unwrap();
    let report = &r["report"];
    let drivers = report["drivers"].as_array().unwrap();
    assert_eq!(drivers.len(), 2);
    let shift = drivers.iter().find(|d| d["reason"] == "timing").unwrap();
    assert_eq!(shift["from"], "2027-01-19");
    assert_eq!(shift["through"], "2027-01-19");
    assert_eq!(shift["evidence"]["posting"]["entry_id"], late);
    assert_eq!(shift["evidence"]["change_cents"], -75000);
    let extra = drivers
        .iter()
        .find(|d| d["reason"] == "unlinked_posting")
        .unwrap();
    assert_eq!(extra["evidence"]["posting"]["entry_id"], expense);
    for day in report["days"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|d| !d["variance_cents"].is_null())
    {
        let total: i64 = drivers
            .iter()
            .filter(|v| {
                v["from"].as_str() <= day["date"].as_str()
                    && v["through"].as_str() >= day["date"].as_str()
            })
            .map(|d| d["evidence"]["change_cents"].as_i64().unwrap())
            .sum();
        assert_eq!(total, day["variance_cents"]);
    }
}
