use super::{call, db};
use crate::dispatch;
use rusqlite::Connection;
use serde_json::{Value, json};
const DAY: &str = "2026-12-18";
fn cycle(c: &mut Connection) {
    let old = call(c, 1, json!({"type":"bill_check","as_of":DAY})).unwrap();
    call(
        c,
        1,
        json!({"type":"update_bill_check","as_of":DAY,"stamp":old["check"]["stamp"],"approve":true,
        "decision":{"kind":"dates","start":"2026-12-17","next":"2027-01-02"}}),
    )
    .unwrap();
}
#[test]
fn weekly_estimates_count_a_planned_shop_once_exclude_pay_and_gate_the_margin() {
    let mut c = fixture();
    cycle(&mut c);
    assert!(outlook(&mut c)["margin"]["room_cents"].is_null());
    for i in 0..8 {
        let d = crate::date(DAY).unwrap() - chrono::Days::new(7 * i);
        expense(
            &mut c,
            &d.to_string(),
            "Town market",
            "Household / Groceries",
            "-70",
        );
    }
    dispatch(&mut c,json!({"command":"save_bill","id":1,"name":"Weekly food","start":"2026-12-26","end":"","source":"once","bill_id":0,"frequency":"once","category":"Groceries","amount":"-25"})).unwrap();
    dispatch(&mut c,json!({"command":"save_bill","id":1,"name":"Rebate","start":"2026-12-28","end":"","source":"once","bill_id":0,"frequency":"once","category":"Other","amount":"500"})).unwrap();
    let v = outlook(&mut c);
    assert_eq!(v["margin"]["everyday_cents"], 11500);
    assert_eq!(v["margin"]["room_cents"], 50000, "{}", v["findings"]);
    assert!(v["margin"]["safe_to_spend_cents"].is_null());
    dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2026-09-01","end":DAY,"opening":"2000","closing":"1440","cleared":[1,2,3,4,5,6,7,8]})).unwrap();
    let v = outlook(&mut c);
    assert_eq!(
        v["margin"]["safe_to_spend_cents"], 50000,
        "{}",
        v["forecast"]["margin_status"]
    );
    assert_eq!(
        v["spending"]["daily"][13]["cash_without_income_cents"],
        100000
    );
    assert_eq!(v["spending"]["daily"][13]["date"], "2027-01-01");
    let mut hold = json!({"as_of":DAY,"balance_cents":144000,"rows":[{"payee":"Fictional Pharmacy","pending":true,"cents":-1999}]});
    let r = preview(&mut c, &hold);
    call(&mut c, 1, approval(&hold, &r)).unwrap();
    let held = outlook(&mut c);
    assert_eq!(held["margin"]["safe_to_spend_cents"], 48001);
    assert_eq!(held["forecast"]["available"], 59501);
    assert_eq!(held["forecast"]["bank_holds_cents"], 1999);
    hold["rows"][0]["cents"] = json!(-30000);
    let r = preview(&mut c, &hold);
    call(&mut c, 1, approval(&hold, &r)).unwrap();
    assert!(outlook(&mut c)["margin"]["room_cents"].is_null());
}
#[test]
fn outlier_and_other_accounts_do_not_inflate_the_trend_and_negative_room_is_visible() {
    let mut c = fixture();
    cycle(&mut c);
    crate::account(&c, "Elsewhere", "Everyday", "2026-09-01", 1000000).unwrap();
    for i in 0..8 {
        let d = crate::date(DAY).unwrap() - chrono::Days::new(7 * i);
        expense(
            &mut c,
            &d.to_string(),
            "Gas station",
            "Fuel",
            if i == 3 { "-700" } else { "-70" },
        );
        dispatch(&mut c,json!({"command":"add_entry","id":2,"date":d,"payee":"Other","category":"Fuel","amount":"-200"})).unwrap();
    }
    let v = outlook(&mut c);
    assert_eq!(v["margin"]["everyday_cents"], 14000);
    assert_eq!(v["margin"]["room_cents"], -13000);
    assert_eq!(v["margin"]["shortfall_cents"], 13000);
}
fn outlook(c: &mut Connection) -> Value {
    call(
        c,
        1,
        json!({"type":"spending_outlook","as_of":DAY,"buffer":"500.00"}),
    )
    .unwrap()["outlook"]
        .clone()
}
#[test]
fn read_only_snapshot_uses_the_household_budget_and_account_bills_separately() {
    let mut c = fixture();
    let req = json!({"type":"preview_budget_setup","month":"2026-12-01","anchor_day":1,"text":"Insurance=90\nGroceries=200"});
    let review = call(&mut c, 0, req).unwrap()["review"].clone();
    call(
        &mut c,
        0,
        json!({"type":"save_budget_setup","review":review,"rows":[0,1],"approve":true}),
    )
    .unwrap();
    let old = c.total_changes();
    let v = outlook(&mut c);
    assert_eq!(old, c.total_changes());
    assert_eq!(v["check"]["reserved"], 30000);
    assert_eq!(v["forecast"]["reserved"], v["check"]["reserved"]);
    assert_eq!(v["budget"]["alerts"][0]["category"], "Insurance");
    assert_eq!(v["budget"]["alerts"][0]["reason"], "over_forecast");
    assert!(
        v["findings"]
            .as_array()
            .unwrap()
            .iter()
            .any(|f| f["code"] == "older_balance")
    );
}
fn expense(c: &mut Connection, day: &str, name: &str, category: &str, amount: &str) {
    dispatch(c,json!({"command":"add_entry","id":1,"date":day,"payee":name,"category":category,"amount":amount})).unwrap();
}
#[test]
fn history_needs_agreement_and_yields_to_explicit_rules() {
    let mut c = fixture();
    let merchant = "Sample Shop";
    let ask = |c: &mut Connection| {
        call(c,1,json!({"type":"preview_import","format":"csv","text":"Date,Unique Id,Payee,Amount\n2026-12-18,x1,Sample Shop,-34.00"})).unwrap()["review"]["rows"][0].clone()
    };
    expense(&mut c, "2026-10-01", merchant, "Supplies", "-10");
    assert!(ask(&mut c)["suggestion"].is_null());
    expense(&mut c, "2026-11-01", merchant, "Supplies", "-10");
    expense(&mut c, "2026-12-25", merchant, "Gifts", "-10");
    assert_eq!(ask(&mut c)["proposal"]["source"], "history");
    assert_eq!(ask(&mut c)["suggestion"], "Supplies");
    expense(&mut c, "2026-12-01", merchant, "Food", "-20");
    assert!(ask(&mut c)["suggestion"].is_null());
    crate::payees::save(&c, 1, merchant, "Flowers").unwrap();
    assert_eq!(ask(&mut c)["suggestion"], "Flowers");
    let screen = json!({"as_of":DAY,"balance_cents":0,"rows":[{"payee":merchant,"cents":-3400}]});
    assert_eq!(preview(&mut c, &screen)["rows"][0]["suggestion"], "Flowers");
}
fn fixture() -> Connection {
    let mut c = db(":memory:").unwrap();
    dispatch(&mut c,json!({"command":"new_account","name":"Checking","kind":"Everyday","date":"2026-09-01","amount":"2000"})).unwrap();
    dispatch(&mut c,json!({"command":"save_bill","id":1,"name":"Insurance","start":"2026-12-19","end":"","source":"once","bill_id":0,"frequency":"monthly","category":"Insurance","amount":"-300"})).unwrap();
    c
}
fn input() -> Value {
    json!({"as_of":DAY,"balance_cents":170000,"rows":[{"payee":"Insurance","cents":-30000,"category":"Insurance"},{"payee":"Corner Shop","pending":true,"cents":-1999},{"payee":"Insurance","cents":-30000}]})
}
fn preview(c: &mut Connection, v: &Value) -> Value {
    call(c, 1, json!({"type":"preview_bank_screen","screen":v})).unwrap()["review"].clone()
}
fn approval(v: &Value, r: &Value) -> Value {
    json!({"type":"save_bank_screen","screen":v,"stamp":r["stamp"],"approve":true,"confirm_links":true})
}
fn post(c: &mut Connection, text: &str) {
    let d=call(c,1,json!({"type":"draft_import","format":"csv","text":format!("Date,Unique Id,Payee,Amount\n{text}")})).unwrap();
    call(
        c,
        1,
        json!({"type":"commit","token":d["token"],"rows":[0],"approve":true}),
    )
    .unwrap();
}
#[test]
fn screen_is_balanced_once_and_pending_is_not_a_posting() {
    let mut c = fixture();
    let v = input();
    let r = preview(&mut c, &v);
    assert_eq!(r["ready"], true);
    assert_eq!(r["rows"][2]["status"], "overlap");
    let a = approval(&v, &r);
    let saved = call(&mut c, 1, a.clone()).unwrap();
    assert_eq!(saved["result"]["entry_ids"], json!([1]));
    assert_eq!(saved, call(&mut c, 1, a).unwrap());
    let next = preview(&mut c, &v);
    assert_eq!(next["rows"][0]["status"], "recorded");
    let bill = call(&mut c, 1, json!({"type":"bill_check","as_of":DAY})).unwrap();
    assert_eq!(bill["check"]["cash_after_bills"], 170000);
    assert_eq!(bill["check"]["after_pending"], 168001);
    assert_eq!(bill["check"]["paid_total"], 30000);
    let duplicate=call(&mut c,1,json!({"type":"preview_import","format":"csv","text":"Date,Unique Id,Payee,Amount\n2026-12-18,real,Insurance,-300.00"})).unwrap();
    assert_eq!(
        duplicate["review"]["rows"][0]["status"],
        "possible_duplicate"
    );
    post(&mut c, "2026-12-19,real2,Corner Shop,-19.99");
    let h = call(&mut c, 1, json!({"type":"bank_holds","as_of":"2026-12-19"})).unwrap();
    assert_eq!(h["holds"]["pending_cents"], 0);
    assert_eq!(h["holds"]["settled_entry_ids"], json!([2]));
    assert_eq!(
        crate::payday::posted_cash(&c, 1, "2026-12-19").unwrap(),
        168001
    );
}
#[test]
fn screen_rejects_mismatch_changes_and_ambiguous_holds() {
    let mut c = fixture();
    let mut v = input();
    v["balance_cents"] = json!(169999);
    let r = preview(&mut c, &v);
    assert_eq!(r["ready"], false);
    assert!(call(&mut c, 1, approval(&v, &r)).is_err());
    let mut v = input();
    let r = preview(&mut c, &v);
    v["rows"][1]["payee"] = json!("Other");
    assert!(call(&mut c, 1, approval(&v, &r)).is_err());
    assert_eq!(crate::payday::posted_cash(&c, 1, DAY).unwrap(), 200000);
    call(&mut c, 1, approval(&input(), &r)).unwrap();
    post(&mut c, "2026-12-19,real2,Corner Shop,-20.00");
    let h = call(&mut c, 1, json!({"type":"bank_holds","as_of":"2026-12-19"})).unwrap();
    assert_eq!(h["holds"]["review"], true);
    assert_eq!(h["holds"]["pending_cents"], 1999);
}
