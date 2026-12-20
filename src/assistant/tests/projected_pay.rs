use super::call;
use crate::{account, db, dispatch};
use rusqlite::Connection;
use serde_json::{Value, json};

const CUT: &str = "2026-12-18";
fn setup() -> Connection {
    let mut c = db(":memory:").unwrap();
    account(&c, "Checking", "Everyday", "2026-01-01", 200000).unwrap();
    account(&c, "Other", "Savings", "2026-01-01", 90000).unwrap();
    let check = call(&mut c, 1, json!({"type":"bill_check","as_of":CUT})).unwrap();
    call(&mut c,1,json!({"type":"update_bill_check","as_of":CUT,"stamp":check["check"]["stamp"],"approve":true,"decision":{"kind":"dates","start":"2026-12-17","next":"2027-01-15"}})).unwrap();
    c
}
fn history(c: &Connection) {
    c.execute_batch(
        "INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
 (1,'2026-10-16','Employer',400000,'Income / Salary','manual'),
 (1,'2026-11-17','Employer',400005,'Income / Salary','manual'),
 (1,'2026-12-17','Employer',400010,'Income / Salary','manual')",
    )
    .unwrap();
}
fn scope() -> Value {
    json!({"cut":CUT,"period":90,"work":0,"pay":0,"accounts":[1],"buffer":"0","left":0,"right":0})
}
fn cash(c: &mut Connection, s: &Value) -> Value {
    let mut q = s.clone();
    q["type"] = json!("cash_projection");
    call(c, 1, q).unwrap()["projection"].take()
}
fn import(c: &mut Connection) {
    let text = "Date,Unique Id,Payee,Amount\n2027-01-14,pay-014,Employer,4000.15";
    let draft = call(
        c,
        1,
        json!({"type":"draft_import","format":"csv","text":text}),
    )
    .unwrap();
    let commit = json!({"type":"commit","token":draft["token"],"rows":[0],"approve":true});
    let result = call(c, 1, commit.clone()).unwrap();
    assert_eq!(call(c, 1, commit).unwrap(), result);
    let repeat = call(
        c,
        1,
        json!({"type":"draft_import","format":"csv","text":text}),
    )
    .unwrap();
    assert_eq!(repeat["rows"][0]["status"], "duplicate");
}
#[test]
fn net_pay_and_checklist_are_shared_across_dates_and_accounts() {
    let mut c = setup();
    history(&c);
    c.execute_batch("INSERT INTO planned(account_id,name,date,cents,category) VALUES(1,'Insurance','2026-12-18',-30000,'Insurance')").unwrap();
    let before = c.total_changes();
    let s = scope();
    let p = cash(&mut c, &s);
    let cal=call(&mut c,1,json!({"type":"calendar_range","from":"2026-12-19","through":"2027-03-18","as_of":CUT,"include_ranges":true})).unwrap()["calendar"].take();
    let snap = call(
        &mut c,
        1,
        json!({"type":"forecast_preview","as_of":CUT,"through":"2027-03-18"}),
    )
    .unwrap()["snapshot"]
        .take();
    let programme = dispatch(
        &mut c,
        json!({"command":"programme_preview","id":1,"plan":{"scope":s,"through":CUT,"items":[]}}),
    )
    .unwrap();
    let w=call(&mut c,1,json!({"type":"budget_plan_view","month":"2027-01-01","as_of":CUT,"anchor_day":1,"buffer":"0"})).unwrap()["workspace"].take();
    assert_eq!(p["active"]["income"]["status"], "estimated");
    assert_eq!(p["active"]["room"]["reserved"], 30000);
    assert_eq!(cal["totals"]["baseline"]["inflow_cents"], 1200030);
    assert_eq!(cal["totals"]["baseline"]["outflow_cents"], 30000);
    assert!(cal["ranges"].is_null());
    assert_eq!(w["baseline"][14]["balance"], 1770025);
    let mut expected = 1370015;
    for i in 0..90 {
        if matches!(
            p["days"][i][0].as_str(),
            Some("2027-01-15" | "2027-02-17" | "2027-03-17")
        ) {
            expected += 400010;
        }
        assert_eq!(p["days"][i][2], expected);
        assert_eq!(cal["baseline"][i]["balance"], expected);
        assert_eq!(snap["days"][i]["close_cents"], expected);
        assert_eq!(programme["days"][i][2], expected);
    }
    let mut combined = s;
    combined["accounts"] = json!([1, 2]);
    let both = cash(&mut c, &combined);
    assert_eq!(both["active"]["close"], expected + 90000);
    assert_eq!(both["active"]["room"], p["active"]["room"]);
    assert_eq!(c.total_changes(), before);
}
#[test]
fn unlinked_early_import_supersedes_estimate_once_and_keeps_future_cycles() {
    let mut c = setup();
    history(&c);
    import(&mut c);
    let mut s = scope();
    let p = cash(&mut c, &s);
    assert_eq!(p["active"]["income"]["status"], "posted");
    assert_eq!(p["active"]["close"], 1400015 + 400015 + 800020);
    let cal = call(
        &mut c,
        1,
        json!({"type":"calendar_range","from":"2027-01-12","through":"2027-01-20","as_of":CUT}),
    )
    .unwrap();
    assert_eq!(
        cal["calendar"]["totals"]["baseline"]["inflow_cents"],
        400015
    );
    s["cut"] = json!("2027-01-15");
    let p = cash(&mut c, &s);
    assert_eq!(p["active"]["opening"], 1800030);
    assert_eq!(p["active"]["income"]["date"], "2027-02-17");
    assert_eq!(p["active"]["close"], 1800030 + 800030);
    assert_eq!(
        c.query_row("SELECT count(*) FROM bill_review", [], |r| r
            .get::<_, i64>(0))
            .unwrap(),
        0
    );
}
#[test]
fn unknown_amount_is_not_a_household_target_and_a_schedule_wins() {
    let mut c = setup();
    let s = scope();
    call(
        &mut c,
        0,
        json!({"type":"edit_budget_plan","month":"2027-01-01","approve":true,"edit":{
     "operation":"baseline","period":"monthly_default","kind":"category","flow":"Income",
     "category":"Income / Salary","expected_cents":null,"amount":"200000"}}),
    )
    .unwrap();
    let p = cash(&mut c, &s);
    assert_eq!(p["active"]["income"]["status"], "unknown");
    assert!(p["active"]["income"]["net_cents"].is_null());
    assert_eq!(p["active"]["close"], 200000);
    history(&c);
    c.execute_batch("UPDATE entries SET cents=600000 WHERE date='2026-11-17'")
        .unwrap();
    assert_eq!(cash(&mut c, &s)["active"]["income"]["status"], "unknown");
    c.execute_batch(
        "UPDATE entries SET cents=400005 WHERE date='2026-11-17';
 INSERT INTO schedules(account_id,name,start,cents,frequency,category,previous_weekday)
 VALUES(1,'Pay','2027-01-17',450000,'monthly','Income / Salary',1)",
    )
    .unwrap();
    let p = cash(&mut c, &s);
    assert_eq!(p["active"]["income"]["status"], "scheduled");
    assert_eq!(p["active"]["income"]["date"], "2027-01-15");
    assert_eq!(p["active"]["close"], 1400015 + 1350000);
    import(&mut c);
    assert_eq!(
        cash(&mut c, &s)["active"]["close"],
        1400015 + 400015 + 900000
    );
}
#[test]
fn conflicting_imports_keep_actuals_without_inventing_a_third_payday() {
    let mut c = setup();
    history(&c);
    c.execute_batch(
        "INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
 (1,'2027-01-14','Employer',400010,'Income / Salary','manual'),
 (1,'2027-01-15','Employer',400011,'Income / Salary','manual')",
    )
    .unwrap();
    let p = cash(&mut c, &scope());
    assert_eq!(p["active"]["income"]["status"], "review");
    assert_eq!(p["active"]["close"], 1400015 + 400010 + 400011 + 800020);
    let v = call(
        &mut c,
        1,
        json!({"type":"calendar_range","from":"2027-01-01","through":"2027-01-31","as_of":CUT}),
    )
    .unwrap();
    assert_eq!(v["calendar"]["totals"]["baseline"]["inflow_cents"], 800021);
}
#[test]
fn inferred_previous_workday_includes_national_holidays() {
    let mut c = setup();
    c.execute_batch(
        "INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
 (1,'2027-03-25','Payroll',300000,'Salary','manual'),
 (1,'2027-04-23','Payroll',300000,'Salary','manual'),
 (1,'2027-05-25','Payroll',300000,'Salary','manual')",
    )
    .unwrap();
    let mut s = scope();
    s["cut"] = json!("2027-05-26");
    let p = cash(&mut c, &s);
    assert_eq!(p["active"]["income"]["date"], "2027-06-24");
    assert_eq!(p["rows"][1][0], "2027-07-23");
}

#[test]
fn monthly_forecast_totals_follow_dated_household_rows_and_annual_sheet() {
    let mut c = setup();
    history(&c);
    c.execute_batch(
        "INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES
            (1,'2026-12-18','Grocer',-1250,'Food','manual');
         INSERT INTO planned(account_id,name,date,cents,category) VALUES
            (2,'Insurance','2026-12-20',-30000,'Insurance')",
    )
    .unwrap();
    let before = c.total_changes();
    for (month, anchor, expected) in [
        (
            "2026-12-01",
            18,
            [json!(400010), json!(31250), json!(368760)],
        ),
        ("2027-01-01", 1, [json!(400010), Value::Null, json!(400010)]),
    ] {
        let year = month[..4].parse::<i32>().unwrap();
        let sheet = call(
            &mut c,
            0,
            json!({
                "type":"budget_year","year":year,"anchor_day":anchor,"as_of":CUT
            }),
        )
        .unwrap()["sheet"]
            .take();
        let annual = sheet["months"]
            .as_array()
            .unwrap()
            .iter()
            .find(|m| m["month"] == month)
            .unwrap();
        for account in [1, 2] {
            let view = call(
                &mut c,
                account,
                json!({
                    "type":"budget_plan_view","month":month,"as_of":CUT,
                    "anchor_day":anchor,"buffer":"0"
                }),
            )
            .unwrap()["workspace"]
                .take();
            let totals = &view["totals"];
            for (key, amount) in ["income", "expenses", "surplus"].iter().zip(&expected) {
                assert_eq!(&totals[*key]["forecast"], amount, "{month} {key}");
            }
            assert_eq!(totals, &annual["totals"]);
            if anchor == 18 {
                assert_eq!(totals["expenses"]["actual"], 1250);
            } else {
                assert!(totals["income"]["actual"].is_null());
            }
        }
    }
    assert_eq!(c.total_changes(), before);
}
