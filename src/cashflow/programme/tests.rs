use super::*;
use crate::{account, db, dispatch, register};

fn house() -> (Connection, Value) {
    let c = db(":memory:").unwrap();
    account(&c, "Daily", "Everyday", "2027-03-01", 100000).unwrap();
    let p = json!({"scope":{"cut":"2027-03-31","period":30,"buffer":"250","accounts":[1],
        "pay":0,"work":0,"left":0,"right":0},"through":"2027-03-31",
        "items":[{"id":1,"kind":"Project","name":"Kitchen","category":"Building",
          "amount":"700","start":"2027-04-01","duration":3,"payments":[
            {"offset":0,"label":"Deposit","share":"25%"},
            {"offset":-1,"label":"Finish","share":"75%"}]}]});
    (c, p)
}
fn preview(c: &mut Connection, p: &Value) -> Value {
    dispatch(c, json!({"command":"programme_preview","id":1,"plan":p})).unwrap()
}
fn solve(c: &mut Connection, p: &Value) -> Value {
    dispatch(
        c,
        json!({"command":"programme_solve","id":1,"plan":p,"item":1}),
    )
    .unwrap()["solution"]
        .take()
}
#[test]
fn later_bill_blocks_apparently_affordable_start_and_equality_is_feasible() {
    let (mut c, mut p) = house();
    c.execute_batch(
        "INSERT INTO planned(account_id,date,name,cents,category) VALUES
      (1,'2027-04-06','Rates',-40000,'Council'),(1,'2027-04-10','Pay',35000,'Salary');",
    )
    .unwrap();
    let r = preview(&mut c, &p);
    assert_eq!(r["summary"]["first"], "2027-04-06");
    assert_eq!(r["summary"]["low"], -10000);
    let s = solve(&mut c, &p);
    assert_eq!(s["start"], "2027-04-08");
    assert_eq!(s["finish"], "2027-04-10");
    assert_eq!(s["low"], 25000);
    assert_eq!(s["tested"], 8);
    p["items"][0]["scheduled"] = json!("2027-04-17");
    assert_eq!(preview(&mut c, &p)["spans"][0]["start"], "2027-04-17");
    assert_eq!(solve(&mut c, &p)["start"], "2027-04-08");
    p["items"][0]["scheduled"] = Value::Null;
    p["items"][0]["start"] = json!("2027-04-08");
    assert_eq!(preview(&mut c, &p)["summary"]["below"], 0);
    p["scope"]["buffer"] = json!("250.01");
    let s = solve(&mut c, &p);
    assert!(s["start"].is_null());
    assert_eq!(s["shortfall"], 1);
    assert_eq!(s["tested"], 21);
}
#[test]
fn baseline_breach_before_start_cannot_be_hidden_or_truncated() {
    let (mut c, mut p) = house();
    c.execute_batch(
        "INSERT INTO planned(account_id,date,name,cents,category) VALUES
      (1,'2027-04-01','Rent',-90000,'Rent'),(1,'2027-04-02','Pay',180000,'Salary');",
    )
    .unwrap();
    p["items"][0]["start"] = json!("2027-04-04");
    let result = solve(&mut c, &p);
    assert!(result["start"].is_null());
    assert_eq!(result["when"], "2027-04-01");
    assert_eq!(result["shortfall"], 15000);
    p["items"][0]["duration"] = json!(28);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_solve","id":1,"item":1,"plan":p})
        )
        .is_err()
    );
}
#[test]
fn network_cascades_recurring_costs_and_rejects_cycles_and_locks() {
    let (mut c, mut p) = house();
    p["items"].as_array_mut().unwrap().push(json!({"id":2,"name":"Inspection","kind":"Milestone","category":"","start":"2027-04-01","duration":1,"amount":"0","depends":[{"from":1,"relation":"FS","lag":1}]}));
    p["items"].as_array_mut().unwrap().push(json!({"id":3,"name":"Storage","kind":"Expense","category":"Rent","start":"2027-04-01","duration":15,"amount":"20","frequency":"weekly","depends":[{"from":2,"relation":"SS","lag":0}]}));
    let view = preview(&mut c, &p);
    assert_eq!(view["spans"][1]["start"], "2027-04-05");
    assert_eq!(view["spans"][2]["total"], -6000);
    let r = solve(&mut c, &p);
    // The manual layout cascades, but solving cannot delay storage payments.
    assert_eq!(r["tested"], 1);
    assert!(r["limit"].as_str().unwrap().contains("Storage"));
    p["items"][0]["cascade"] = json!(true);
    let r = solve(&mut c, &p);
    assert_eq!(r["tested"], 12);
    assert_eq!(r["shortfall"], 1000);
    p["items"][1]["fixed"] = json!(true);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_preview","id":1,"plan":p})
        )
        .is_err()
    );
    p["items"][0]["depends"] = json!([{"from":3,"relation":"FF","lag":0}]);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_preview","id":1,"plan":p})
        )
        .unwrap_err()
        .to_string()
        .contains("Circular")
    );
}
#[test]
fn uneven_cent_payments_are_conserved_and_bad_totals_rejected() {
    let (mut c, mut p) = house();
    p["items"][0]["amount"] = json!("0.03");
    assert_eq!(preview(&mut c, &p)["spans"][0]["total"], -3);
    p["items"][0]["payments"][1]["share"] = json!("74.99%");
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_preview","id":1,"plan":p})
        )
        .is_err()
    );
    p["items"][0]["payments"][0]["share"] = json!("0.01");
    p["items"][0]["payments"][1]["share"] = json!("0.02");
    assert_eq!(preview(&mut c, &p)["summary"]["close"], 99997);
    p["items"][0]["payments"][1]["offset"] = json!(3);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_preview","id":1,"plan":p})
        )
        .is_err()
    );
}
#[test]
fn occurrence_move_is_isolated_retired_by_reconciliation_and_pinned_cash_is_frozen() {
    let (mut c, mut p) = house();
    c.execute_batch(
        "INSERT INTO schedules(account_id,name,start,cents,frequency,category) VALUES
      (1,'Power','2027-04-02',-10000,'weekly','Power');
      INSERT INTO budgets VALUES('2027-04-01','Power',40000);",
    )
    .unwrap();
    let old = preview(&mut c, &p);
    let pin =
        json!({"command":"programme_pin","plan":p,"stamp":old["stamp"],"name":"Original","id":1});
    dispatch(&mut c, pin.clone()).unwrap();
    assert!(dispatch(&mut c, pin).is_err());
    p["pin"] = json!(1);
    let k = &old["lines"][0]["key"];
    p["shifts"] = json!([{"key":k,"to":"2027-04-04"}]);
    let r = preview(&mut c, &p);
    assert_eq!(r["days"][1][4], 10000);
    let save = json!({"command":"programme_save","plan":p,"id":1,"key":0,"stamp":r["stamp"],"name":"Option B"});
    let id = dispatch(&mut c, save.clone()).unwrap()["key"]
        .as_i64()
        .unwrap();
    let read = dispatch(&mut c, json!({"command":"programme_load","id":1,"key":id})).unwrap();
    let p2 = read["plan"].clone();
    assert_eq!(preview(&mut c, &p2), r);
    let mut update = save;
    update["key"] = json!(id);
    update["revision"] = json!(1);
    dispatch(&mut c, update.clone()).unwrap();
    assert!(dispatch(&mut c, update.clone()).is_err());
    c.execute_batch(
        "INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
     (1,'2027-04-03','Utility',-10200,'Power','manual');
     INSERT INTO bill_review VALUES(1,'recurring',1,'2027-04-02','Power',-10000,'Power',1);",
    )
    .unwrap();
    update["revision"] = json!(2);
    assert!(dispatch(&mut c, update).is_err());
    let ledger = register(&c, 1).unwrap();
    p["through"] = json!("2027-04-03");
    let r = preview(&mut c, &p);
    assert_eq!(r["days"][2][3], 89800);
    assert_eq!(r["days"][2][1], old["days"][2][2]);
    assert_eq!(r["days"][3][3], Value::Null);
    assert_eq!(r["stale"], 1);
    assert_eq!(r["lines"][0]["key"], Value::Null);
    assert_eq!(r["summary"]["close"], 49800);
    assert_eq!(register(&c, 1).unwrap(), ledger);
    assert_eq!(
        c.query_row("SELECT planned FROM budgets", [], |r| r.get::<_, i64>(0))
            .unwrap(),
        40000
    );
}
#[test]
fn saved_annual_pay_variation_replaces_one_rule_and_leaves_source_untouched() {
    let (mut c, mut p) = house();
    c.execute_batch("INSERT INTO schedules(account_id,name,start,cents,frequency,category) VALUES (1,'Pay','2027-04-15',100000,'monthly','Income / Salary')").unwrap();
    let terms = json!({"base_dollars":220000,"first_month":4,"uplift_bps":0,"uplift_start":4,"uplift_end":12});
    let input = json!({"source":{"year":2027,"source_year":2027,"text":"Income / Salary=1000\nFood=350"},"category":"Income / Salary",
    "options":[{"name":"Employment","terms":terms},{"name":"Increase","terms":terms}]});
    let tx = c.transaction().unwrap();
    let review = crate::year_pay::preview(&tx, serde_json::from_value(input).unwrap()).unwrap();
    crate::year_pay::save(&tx, review, true).unwrap();
    tx.commit().unwrap();
    let rule = crate::schedule::list(&c, 1).unwrap().remove(0);
    let before = serde_json::to_value(crate::year_plans::list(&c, 2027).unwrap()).unwrap();
    p["employment"] = json!({"version":1,"day":20,"replace":rule,"terms":terms});
    let view = preview(&mut c, &p);
    assert_eq!(view["days"][14][4], 1204084 - 100000 - 70000);
    p["employment"]["terms"]["uplift_bps"] = json!(500);
    let more = preview(&mut c, &p);
    assert!(more["days"][14][2].as_i64() > view["days"][14][2].as_i64());
    assert_eq!(
        serde_json::to_value(crate::year_plans::list(&c, 2027).unwrap()).unwrap(),
        before
    );
}

#[test]
fn links_follow_their_own_endpoints_and_deadlines_shorten_the_search() {
    let (mut c, mut p) = house();
    p["items"][0]["start"] = json!("2027-04-08");
    for (id, relation, lag) in [(2, "SS", 2), (3, "FF", -1), (4, "SF", 0), (5, "FS", 0)] {
        p["items"]
            .as_array_mut()
            .unwrap()
            .push(json!({"id":id,"kind":"Expense","name":relation,
            "category":"Build","start":"2027-04-01","duration":2,"amount":"5.00",
            "depends":[{"from":1,"relation":relation,"lag":lag}]}));
    }
    let r = preview(&mut c, &p);
    assert_eq!(r["spans"][1]["start"], "2027-04-10");
    assert_eq!(r["spans"][2]["finish"], "2027-04-09");
    assert_eq!(r["spans"][3]["finish"], "2027-04-08");
    assert_eq!(r["spans"][4]["start"], "2027-04-11");
    p["items"][0]["cascade"] = json!(true);
    p["items"][4]["deadline"] = json!("2027-04-14");
    p["scope"]["buffer"] = json!("280.01");
    let result = solve(&mut c, &p);
    assert_eq!(result["tested"], 3);
    assert_eq!(result["shortfall"], 1);
}
#[test]
fn exact_cash_forecast_matches_blank_plan_and_duplicate_dates_cannot_move() {
    let (mut c, mut p) = house();
    c.execute_batch(
        "INSERT INTO schedules(account_id,name,start,cents,frequency,category) VALUES
      (1,'Lease','2027-04-02',-10000,'weekly','Office');
      INSERT INTO budgets VALUES('2027-04-01','Office',50000);",
    )
    .unwrap();
    p["items"] = json!([]);
    let view = preview(&mut c, &p);
    let cash = dispatch(
        &mut c,
        json!({"command":"cash_project","id":1,"scope":p["scope"]}),
    )
    .unwrap();
    assert_eq!(cash["rows"], view["rows"]);
    for (a, b) in cash["days"]
        .as_array()
        .unwrap()
        .iter()
        .zip(view["days"].as_array().unwrap())
    {
        assert_eq!((&a[0], &a[1], &a[2]), (&b[0], &b[1], &b[2]));
    }
    let lease = view["lines"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["name"] == "Lease")
        .unwrap();
    p["shifts"] = json!([{"key":lease["key"],"to":"2027-04-09"}]);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_preview","id":1,"plan":p})
        )
        .is_err()
    );
}
#[test]
fn monthly_commitment_uses_the_existing_calendar_and_carries_no_phantom_income() {
    let (mut c, mut p) = house();
    p["scope"]["cut"] = json!("2028-01-30");
    p["through"] = p["scope"]["cut"].clone();
    p["scope"]["period"] = json!(90);
    p["items"] = json!([{"id":1,"kind":"Expense","name":"Lease","category":"Rent",
      "frequency":"monthly","start":"2028-01-31","duration":61,"amount":"55.50"}]);
    let result = preview(&mut c, &p);
    assert_eq!(result["spans"][0]["points"][1]["day"], "2028-02-29");
    assert_eq!(result["spans"][0]["points"][2]["day"], "2028-03-31");
    assert_eq!(result["summary"]["close"], 83350);
    p["items"][0]["excluded"] = json!(true);
    assert_eq!(preview(&mut c, &p)["summary"]["close"], 100000);
}
#[test]
fn unsaved_employment_and_later_increase_are_estimates_only() {
    let (mut c, mut p) = house();
    p["scope"]["period"] = json!(90);
    p["items"] = json!([]);
    p["employment"] = json!({"version":0,"replace":null,"day":20,"terms":{
        "base_dollars":220000,"first_month":5,"uplift_bps":500,"uplift_start":6,"uplift_end":12}});
    let r = preview(&mut c, &p);
    assert_eq!(r["days"][48][2], 100000);
    assert_eq!(r["days"][49][2], 1304084);
    assert!(r["days"][80][2].as_i64().unwrap() > 2508168);
    assert!(!c.table_exists(None, "year_salary_models").unwrap());
    assert_eq!(crate::schedule::list(&c, 1).unwrap().len(), 0);
}
#[test]
fn no_inference_or_writes_for_partial_coverage_and_pinned_account_mismatch() {
    let (mut c, mut p) = house();
    account(&c, "Savings", "Savings", "2027-03-30", 35000).unwrap();
    let v = preview(&mut c, &p);
    assert!(v["coverage"][0]["through"].is_null());
    assert!(!c.table_exists(None, "programme_pins").unwrap());
    dispatch(
        &mut c,
        json!({"command":"programme_pin","id":1,"stamp":v["stamp"],"name":"Original","plan":p}),
    )
    .unwrap();
    p["pin"] = json!(1);
    p["scope"]["accounts"] = json!([1, 2]);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"programme_preview","id":1,"plan":p})
        )
        .is_err()
    );
    p["pin"] = json!(0);
    assert_eq!(preview(&mut c, &p)["summary"]["close"], 65000);
}

#[test]
fn companion_programme_five_cases_all_candidates_and_closes() {
    let fixture: Value =
        serde_json::from_str(include_str!("../../../fixtures/programme/cases.json")).unwrap();
    let candidates = include_str!("../../../fixtures/programme/candidate-starts.csv");
    let balances = include_str!("../../../fixtures/programme/daily-balances.csv");
    let mut checked = (0, 0, 0);
    for case in fixture["cases"].as_array().unwrap() {
        let mut c = db(":memory:").unwrap();
        let name = case["case"].as_str().unwrap();
        let first = date(case["from_date"].as_str().unwrap()).unwrap();
        let cut = first.pred_opt().unwrap();
        let period = (date(case["to_date_inclusive"].as_str().unwrap()).unwrap() - cut).num_days();
        account(
            &c,
            "Funding",
            "Everyday",
            &cut.to_string(),
            case["opening_NZD"].as_i64().unwrap() * 100,
        )
        .unwrap();
        for e in case["other_cash_events"].as_array().unwrap() {
            c.execute("INSERT INTO planned(account_id,date,name,cents,category) VALUES (1,?1,?2,?3,'Household')",
                params![e["date"].as_str(),e["name"].as_str(),100*e["amount_NZD"].as_i64().unwrap()]).unwrap();
        }
        let mut total = 0;
        let payments = case["project_payments"]
            .as_array()
            .unwrap()
            .iter()
            .map(|e| {
                let n = -e["amount_NZD"].as_i64().unwrap();
                total += n;
                json!({"label":"Stage","offset":e["offset_in_calendar_days"],"share":n.to_string()})
            })
            .collect::<Vec<_>>();
        let duration = payments.last().unwrap()["offset"].as_i64().unwrap() + 1;
        assert_eq!(case["allowed_start_weekdays"], json!(["Monday"]));
        let mut plan = json!({"scope":{"cut":cut,"period":period,"buffer":case["floor_NZD"].to_string(),"accounts":[1],"pay":0,"work":0,"left":0,"right":0},
            "through":cut,"items":[{"id":1,"kind":"Project","name":name,"category":"Projects","amount":total.to_string(),
            "weekday":1,"start":first,"duration":duration,"payments":payments}]});
        let result = solve(&mut c, &plan);
        assert_eq!(
            result["start"], case["earliest_feasible_start"],
            "{name}: {result}"
        );
        if result["start"].is_null() {
            assert_eq!(
                result["shortfall"],
                100 * case["smallest_shortfall_NZD"].as_i64().unwrap()
            );
        }
        if name == "bathroom" {
            assert_eq!(result["prior"]["closest"], "2027-05-17");
            assert_eq!(result["prior"]["when"], "2027-06-15");
        }
        checked.0 += 1;
        let dollars = |s: &str| s.parse::<i64>().unwrap() * 100;
        for r in candidates
            .lines()
            .skip(1)
            .map(|s| s.split(',').collect::<Vec<_>>())
            .filter(|r| r[0] == name)
        {
            plan["items"][0]["scheduled"] = json!(r[1]);
            let view = preview(&mut c, &plan);
            assert_eq!(view["spans"][0]["finish"], r[2]);
            assert_eq!(view["summary"]["when"], r[3]);
            assert_eq!(view["summary"]["low"], dollars(r[4]));
            assert_eq!(
                dollars(r[4]) - view["reserve"].as_i64().unwrap(),
                dollars(r[5])
            );
            assert_eq!(view["summary"]["close"], dollars(r[6]));
            assert_eq!(dollars(r[5]) >= 0, r[7] == "true");
            assert_eq!(result["start"] == r[1], r[8] == "true");
            checked.1 += 1;
            for d in balances
                .lines()
                .skip(1)
                .map(|s| s.split(',').collect::<Vec<_>>())
                .filter(|d| d[0] == name && d[1] == r[1])
            {
                let i = (date(d[2]).unwrap() - first).num_days() as usize;
                assert_eq!(view["days"][i][0], d[2]);
                assert_eq!(view["days"][i][2], dollars(d[5]));
                checked.2 += 1;
            }
        }
    }
    assert_eq!(checked, (5, 53, 814));
}

#[test]
fn funding_floor_blocks_combined_surplus_and_missing_days_fail() {
    let (mut c, mut p) = house();
    account(&c, "Reserve", "Savings", "2027-03-01", 200000).unwrap();
    p["scope"]["accounts"] = json!([1, 2]);
    p["floors"] = json!({"1":"300.01"});
    let r = solve(&mut c, &p);
    assert_eq!(r["limiting_account"], 1);
    assert_eq!(r["shortfall"], 1);
    p["floors"] = json!({"1":"300"});
    assert_eq!(solve(&mut c, &p)["headroom"], 0);
    let plan: Plan = serde_json::from_value(p).unwrap();
    let net = Network::new(&plan.items, plan.through, plan.through + Duration::days(30)).unwrap();
    assert!(net.solve(1, plan.through, &[100000; 29], 0, &[]).is_err());
}
