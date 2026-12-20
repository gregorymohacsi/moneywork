use super::*;
fn save(c: &mut Connection, year: i32, text: &str) -> Value {
    let ask = json!({"type":"preview_year_backfill","year":year,"source_year":2027,"text":text,"notes":[{"kind":"Provision","label":"Reserve","cents":9999}]});
    let review = call(c, 0, ask).unwrap()["review"].clone();
    call(
        c,
        0,
        json!({"type":"save_year_backfill","approve":true,"review":review}),
    )
    .unwrap()["result"]["plan"]
        .clone()
}
fn copy(c: &mut Connection, p: &Value, name: &str) -> Value {
    let rev = crate::budget_history::revision(c).unwrap();
    call(c,0,json!({"type":"change_year_plan","year":2028,"plan":p["id"],"name":name,"revisions":p["revisions"],"history_revision":rev,"archive":false,"approve":true})).unwrap()["result"]["plan"].clone()
}
fn compare(c: &mut Connection, plans: Value) -> Value {
    call(
        c,
        0,
        json!({"type":"compare_budgets","plans":plans,"year":2028,"anchor_day":1}),
    )
    .unwrap()["comparison"]
        .clone()
}
#[test]
fn overlapping_saved_plans_use_the_same_months_and_cap_allocation_as_annual() {
    let mut c = db(":memory:").unwrap();
    let a = save(
        &mut c,
        2028,
        "Income / Salary=100\nHome / Power=85.25\nMovies=0",
    );
    let b = copy(&mut c, &a, "Alternate");
    let d = copy(&mut c, &a, "Same");
    let rev = crate::budget_history::revision(&c).unwrap();
    call(&mut c,0,json!({"type":"edit_budget_plan","anchor_day":1,"expected_history":rev,"month":"2028-02-01","approve":true,
        "edit":{"operation":"group_cap","id":b["ids"][1],"revision":b["revisions"][1],"category":"Home","expected_cents":null,"amount":"125.55"}})).unwrap();
    let ids = json!([a["id"], b["id"], d["id"]]);
    let report = compare(&mut c, ids.clone());
    assert_eq!(report, compare(&mut c, ids));
    assert_eq!(report["periods"][1]["end"], "2028-02-29");
    let s = &report["series"];
    assert_eq!(s[0]["excluded_notes"], 1);
    assert_eq!(s[0]["points"][11]["cumulative"], 17700);
    assert_eq!(s[2]["points"][11]["cumulative"], 17700);
    let p = &s[1]["points"][1];
    assert_eq!(p["net"], -2555);
    assert_eq!(p["cumulative"], -1080);
    assert_eq!(p["net_change"], -4030);
    assert_eq!(p["lines"][0]["flow"], "Cap remainder");
    assert!(p["lines"][0]["reference"].is_null());
    assert_eq!(p["lines"][0]["impact"], -4030);
    assert!(
        p["lines"]
            .as_array()
            .unwrap()
            .iter()
            .any(|l| l["category"] == "Movies" && l["amount"] == 0)
    );
    let sheet=call(&mut c,0,json!({"type":"budget_year","year":2028,"as_of":"2026-01-01","anchor_day":1,"plans":[{"month":"2028-02-01","plan_id":b["ids"][1]}]})).unwrap();
    assert_eq!(
        sheet["sheet"]["months"][1]["totals"]["surplus"]["planned"],
        p["net"]
    );
    assert_eq!(
        compare(&mut c, json!([b["id"], a["id"]]))["series"][1]["points"][1]["net_change"],
        4030
    );
}
#[test]
fn no_targets_or_missing_direction_prevents_fabricated_cumulative_results() {
    let mut c = db(":memory:").unwrap();
    assert_eq!(compare(&mut c, json!([]))["series"], json!([]));
    let a = save(&mut c, 2028, "Income / Salary=100\nSpending=100");
    let rev = crate::budget_history::revision(&c).unwrap();
    call(&mut c,0,json!({"type":"edit_budget_plan","anchor_day":1,"expected_history":rev,"month":"2028-02-01","approve":true,
        "edit":{"operation":"target","id":a["ids"][1],"revision":a["revisions"][1],"flow":"Expense","category":"Spending","amount":null}})).unwrap();
    let report = compare(&mut c, json!([]));
    let points = &report["series"][0]["points"];
    assert_eq!(points[0]["net"], 0);
    assert_eq!(points[1]["status"], "missing_expenses");
    assert!(points[1]["net"].is_null());
    assert_eq!(points[2]["net"], 0);
    assert!(points[2]["cumulative"].is_null());
}
#[test]
fn mismatched_basis_year_duplicate_or_account_scope_is_rejected() {
    let mut c = db(":memory:").unwrap();
    let a = save(&mut c, 2028, "Income / Salary=10\nFood=9");
    let b = save(&mut c, 2027, "Income / Salary=10\nFood=9");
    for ids in [
        json!([a["id"], a["id"]]),
        json!([a["id"], b["id"]]),
        json!([0]),
        json!([9999]),
    ] {
        assert!(
            call(
                &mut c,
                0,
                json!({"type":"compare_budgets","year":2028,"plans":ids})
            )
            .is_err()
        );
    }
    assert!(call(&mut c, 1, json!({"type":"compare_budgets","year":2028})).is_err());
    assert!(
        call(
            &mut c,
            0,
            json!({"type":"compare_budgets","year":2028,"anchor_day":18})
        )
        .is_err()
    );
    assert!(
        call(
            &mut c,
            0,
            json!({"type":"compare_budgets","year":2028,"as_of":"2028-04-14"})
        )
        .is_err()
    );
}
