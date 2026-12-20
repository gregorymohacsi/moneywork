use super::*;
use crate::{account, db, dispatch};
fn fixture() -> (Connection, Scope) {
    let mut c = db(":memory:").unwrap();
    account(&c, "Daily", "Everyday", "2027-01-01", 200000).unwrap();
    account(&c, "Reserve", "Savings", "2027-01-01", 500000).unwrap();
    dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-31","opening":"2000","closing":"2000","cleared":[]})).unwrap();
    c.execute_batch(
        "INSERT INTO schedules(account_id,name,start,cents,frequency,category) VALUES
      (1,'Pay','2027-02-15',300000,'monthly','Income / Salary'),
      (1,'Mortgage','2027-02-08',-120000,'monthly','Housing'),
      (1,'Internet','2027-02-20',-8500,'monthly','Services');
      INSERT INTO budgets VALUES ('2027-02-01','Housing',120000),('2027-02-01','Food',40001);",
    )
    .unwrap();
    (
        c,
        Scope {
            cut: date("2027-01-31").unwrap(),
            period: 30,
            accounts: vec![1],
            work: 0,
            pay: 1,
            buffer: "250".into(),
            left: 0,
            right: 0,
        },
    )
}
#[test]
fn reconciled_cash_reserves_weekly_budget_and_bill_once() {
    let (c, s) = fixture();
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["days"].as_array().unwrap().len(), 30);
    assert_eq!(r["active"]["room"]["safe"], 35000);
    assert_eq!(r["active"]["low"], 60000);
    assert_eq!(r["active"]["when"], "2027-02-08");
    assert_eq!(r["active"]["close"], 331499);
    assert_eq!(r["days"].as_array().unwrap().last().unwrap()[2], 331499);
}
#[test]
fn earlier_deposit_changes_spending_room_only_after_its_day(){
    let (c,s)=fixture();
    c.execute_batch("INSERT INTO schedules(account_id,name,start,cents,frequency,category) VALUES (1,'Other income','2027-02-07',60000,'monthly','Income / Other')").unwrap();
    let view=project(&c,1,&s).unwrap();
    let room=&view["active"]["room"];
    assert_eq!(room["safe"],95000);
    assert_eq!(room["limit_day"],"2027-02-08");
    assert_eq!(room["allowances"],20000);
}
#[test]
fn cash_overlays_are_isolated_and_transfers_cancel_only_for_both_accounts() {
    let (mut c, mut s) = fixture();
    let settings =
        json!({"percent":50,"salary":0,"pay_day":15,"peer":2,"transfer":"700","transfer_day":6});
    let mut v =
        json!({"command":"cash_assumptions","id":1,"name":"Save","variant":0,"settings":settings});
    command(&mut c, &v).unwrap();
    s.right = 1;
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["active"]["low"], 0);
    assert_eq!(r["active"]["room"]["safe"], 0);
    assert_eq!(r["active"]["close"], 281499);
    assert_eq!(r["reference"]["close"], 331499);
    s.accounts.push(2);
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["active"]["close"], 851499);
    assert_eq!(r["accounts"][5][1], 570000);
    v["variant"] = json!(1);
    v["revision"] = json!(1);
    v["settings"]["percent"] = json!(100);
    command(&mut c, &v).unwrap();
    assert!(command(&mut c, &v).is_err());
    s.accounts.pop();
    s.period = 5;
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["days"].as_array().unwrap().len(), 1826);
    assert_eq!(r["active"]["first"], "2027-02-08");
    assert_eq!(r["active"]["low"], -10000);
}
#[test]
fn signed_actuals_replace_reviewed_and_exact_copies_and_reduce_household_targets() {
    let (mut c, mut s) = fixture();
    c.execute_batch("INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
    (1,'2027-02-09','Bank housing',-115000,'Housing','manual'),
    (2,'2027-02-06','Grocer',-20001,'Food','manual'),
    (1,'2027-02-20','Internet',-8500,'Services','manual');
    INSERT INTO bill_review VALUES(1,'recurring',2,'2027-02-08','Mortgage',-120000,'Housing',1);
    INSERT INTO bill_review VALUES(1,'recurring',1,'2027-02-15','Pay',300000,'Income / Salary',NULL);").unwrap();
    dispatch(
        &mut c,
        json!({"command":"transfer","from":1,"to":2,"amount":"60","date":"2027-02-10"}),
    )
    .unwrap();
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["active"]["close"], 45500);
    assert_eq!(r["active"]["matches"], 1);
    assert!(r["active"]["room"]["safe"].is_null());
    s.cut = date("2027-02-10").unwrap();
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["active"]["opening"], 79000);
    assert_eq!(r["active"]["close"], -74500);
}
#[test]
fn captured_spending_survives_changed_budget_and_counts_new_actual_categories() {
    let (mut c, s) = fixture();
    let p = project(&c, 1, &s).unwrap();
    let capture = json!({"command":"cash_capture","id":1,"scope":s,"reviewed":p["rows"],"active":p["active"]});
    command(&mut c, &capture).unwrap();
    c.execute_batch("UPDATE budgets SET planned=0;
    INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES (1,'2027-02-02','Pharmacy',-2500,'Health','manual');").unwrap();
    assert!(command(&mut c, &capture).is_err());
    let r = command(
        &mut c,
        &json!({"id":1,"command":"cash_variance","snapshot":1,"through":"2027-02-06"}),
    )
    .unwrap();
    assert_eq!(r["planned"], 10000);
    assert_eq!(r["actual"], 2500);
    assert_eq!(r["delta"], -7500);
}
#[test]
fn nz_dates_cross_cutoff_and_preserve_nominal_schedule() {
    let (c, mut s) = fixture();
    s.work = 1;
    s.cut = date("2027-02-08").unwrap();
    let r = project(&c, 1, &s).unwrap();
    assert!(
        r["rows"]
            .as_array()
            .unwrap()
            .iter()
            .any(|r| r[0] == "2027-02-09" && r[8] == "2027-02-08")
    );
    s.work = -1;
    s.cut = date("2027-01-31").unwrap();
    let r = project(&c, 1, &s).unwrap();
    assert_eq!(r["active"]["when"], "2027-02-08");
    assert!(
        r["rows"]
            .as_array()
            .unwrap()
            .iter()
            .any(|r| r[0] == "2027-02-05" && r[8] == "2027-02-08")
    );
}
#[test]
fn saved_pay_versions_replace_only_selected_salary() {
    let (mut c, mut s) = fixture();
    c.execute("DELETE FROM budgets", []).unwrap();
    let terms = |n| json!({"base_dollars":n,"first_month":4,"uplift_bps":0,"uplift_start":4,"uplift_end":12});
    let input = json!({"source":{"year":2027,"source_year":2027,"text":"Income / Salary=3000\nFood=350"},"category":"Income / Salary",
    "options":[{"name":"ACCIONA A","terms":terms(220000)},{"name":"ACCIONA B","terms":terms(260000)}]});
    let tx = c.transaction().unwrap();
    let preview = crate::year_pay::preview(&tx, serde_json::from_value(input).unwrap()).unwrap();
    crate::year_pay::save(&tx, preview, true).unwrap();
    tx.commit().unwrap();
    let rule = crate::schedule::list(&c, 1)
        .unwrap()
        .into_iter()
        .find(|x| x.id == 1)
        .unwrap();
    for i in [1, 2] {
        command(&mut c,&json!({"command":"cash_assumptions","id":1,"variant":0,"name":format!("Option {i}"),"settings":Assumptions{salary:i,replace:Some(rule.clone()),..Default::default()}})).unwrap();
    }
    s.cut = date("2027-03-31").unwrap();
    s.left = 1;
    s.right = 2;
    let p = project(&c, 1, &s).unwrap();
    assert_eq!(p["days"][14][3], 1395750 - 1204084);
    assert_eq!(p["active"]["close"], 200000 + 1395750 - 128500);
    // A salary attached to a scenario must reach the other readers even
    // when their commands do not have a separate cash-planner settings field.
    let view = crate::budget::view(&c, 1, "2027-04-01", "2027-03-31", 2, 0, true).unwrap();
    assert_eq!(view["income"]["net_cents"], 1395750);
    assert_eq!(view["baseline"][29]["balance"], 200000 + 300000 - 128500);
    assert_eq!(view["scenario"][29]["balance"], p["active"]["close"]);
    let snapshot = serde_json::to_value(crate::forecast_history::preview(&c,1,"2027-03-31","2027-04-30",2).unwrap()).unwrap();
    assert_eq!(snapshot["days"][29]["close_cents"], p["active"]["close"]);
    let preview = command(&mut c,&json!({"command":"programme_preview","id":1,"plan":{"scope":s,"through":s.cut,"items":[]}})).unwrap();
    assert_eq!(preview["summary"]["close"],p["active"]["close"]);
    assert_eq!(preview["summary"]["income"]["status"], "model");
    command(&mut c,&json!({"command":"cash_assumptions","id":1,"variant":0,"name":"Named year","settings":Assumptions{annual:1,..Default::default()}})).unwrap();
    s.right = 3;
    let p = project(&c, 1, &s).unwrap();
    assert_eq!(p["active"]["close"], 200000 + 300000 - 128500 - 35000);
    c.execute("UPDATE schedules SET cents=400000 WHERE id=1", [])
        .unwrap();
    assert!(project(&c, 1, &s).is_err());
}

#[test]
fn prepayments_and_shifted_may_bill_consume_may_target_once() {
    let (c, mut s) = fixture();
    c.execute_batch("INSERT INTO budgets VALUES ('2027-05-01','Rates',42000);
        INSERT INTO planned(account_id,date,name,cents,category) VALUES(1,'2027-05-01','Council',-42000,'Rates');").unwrap();
    s.cut = date("2027-04-28").unwrap();
    s.work = -1;
    let p = project(&c, 1, &s).unwrap();
    let rates: Vec<_> = p["rows"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|x| x[4] == "Rates")
        .collect();
    assert_eq!(rates.len(), 1);
    assert_eq!(rates[0][0], "2027-04-30");
    c.execute_batch("INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES(1,'2027-04-30','Council',-42000,'Rates','manual');
        INSERT INTO bill_review VALUES(1,'once',1,'2027-05-01','Council',-42000,'Rates',1);").unwrap();
    s.cut = date("2027-04-30").unwrap();
    let p = project(&c, 1, &s).unwrap();
    assert_eq!(p["active"]["opening"], 158000);
    assert!(
        !p["rows"]
            .as_array()
            .unwrap()
            .iter()
            .any(|x| x[4] == "Rates")
    );
}
#[test]
fn split_shares_and_equal_payments_have_distinct_identities() {
    let (c, s) = fixture();
    c.execute_batch("INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
        (1,'2027-02-02','Market',-6000,'Other','manual'),
        (1,'2027-02-20','Internet',-8500,'Services','manual');
        INSERT INTO entry_splits VALUES (1,1,'Food',-4200),(1,2,'Household',-1800);
        INSERT INTO planned(account_id,date,name,cents,category) VALUES(1,'2027-02-20','Internet',-8500,'Services');").unwrap();
    let p = project(&c, 1, &s).unwrap();
    assert_eq!(p["active"]["close"], 331499 - 1800 - 8500);
    assert_eq!(p["active"]["matches"], 1);
    assert_eq!(
        p["rows"]
            .as_array()
            .unwrap()
            .iter()
            .filter(|x| x[3] == "Internet")
            .count(),
        2
    );
}
#[test]
fn scope_rejects_duplicates_negative_buffer_and_overflow() {
    let (c, mut s) = fixture();
    s.accounts.push(1);
    assert!(project(&c, 1, &s).is_err());
    s.accounts.pop();
    s.buffer = "-0.01".into();
    assert!(project(&c, 1, &s).is_err());
    s.buffer = "0".into();
    c.execute(
        "UPDATE accounts SET opening_cents=?1 WHERE id=1",
        [i64::MAX],
    )
    .unwrap();
    assert!(project(&c, 1, &s).is_err());
}
