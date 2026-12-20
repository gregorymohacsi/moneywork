use super::*;

fn scope() -> Value {
    json!({"type":"category_year","month":"2027-05-01","anchor_day":1,"plan_id":0,
        "flow":"Income","category":"Income / Salary"})
}
fn save(review: &Value) -> Value {
    let edits: Vec<_> = review["periods"]
        .as_array()
        .unwrap()
        .iter()
        .enumerate()
        .map(|(i, p)| json!({"start":p["start"],"amount":if i==4{"12600.01"}else{"12500"}}))
        .collect();
    json!({"type":"save_category_year","review":review,"edits":edits,"approve":true})
}

#[test]
fn year_amounts_are_exact_reviewed_and_undo_together() {
    let mut c = db(":memory:").unwrap();
    let count = c.total_changes();
    let before = call(&mut c, 0, scope()).unwrap();
    assert!(call(&mut c, 1, scope()).is_err());
    assert_eq!(c.total_changes(), count);
    let request = save(&before["review"]);
    for (i, v) in [(0, json!("-1")), (11, json!("12.125"))] {
        let mut invalid = request.clone();
        invalid["edits"][i]["amount"] = v;
        assert!(call(&mut c, 0, invalid).is_err());
    }
    let mut invalid = request.clone();
    invalid["edits"][11]["start"] = json!("2027-01-01");
    assert!(call(&mut c, 0, invalid).is_err());
    let mut invalid = request.clone();
    invalid["approve"] = json!(false);
    assert!(call(&mut c, 0, invalid).is_err());
    let mut invalid = request.clone();
    invalid["review"]["periods"][0]["id"] = json!(23);
    assert!(call(&mut c, 0, invalid).is_err());
    assert_eq!(call(&mut c, 0, scope()).unwrap(), before);
    let mut missing = request.clone();
    missing["edits"][0]
        .as_object_mut()
        .unwrap()
        .remove("amount");
    assert!(call(&mut c, 0, missing).is_err());
    assert!(call(&mut c, 1, request.clone()).is_err());
    // Force a failure after eleven writes and prove none escape.
    c.execute_batch("CREATE TEMP TRIGGER reject_dec BEFORE INSERT ON income_budgets WHEN NEW.month='2027-12-01' BEGIN SELECT RAISE(ABORT,'fixture rollback'); END;").unwrap();
    let failed = call(&mut c, 0, request.clone()).unwrap_err();
    assert!(failed.to_string().contains("fixture rollback"));
    assert_eq!(call(&mut c, 0, scope()).unwrap(), before);
    c.execute_batch("DROP TRIGGER reject_dec;").unwrap();
    let saved = call(&mut c, 0, request.clone()).unwrap();
    assert_eq!(saved["result"]["changed"], 12);
    assert_eq!(saved["result"]["planned_cents"], 15010001);
    assert!(call(&mut c, 0, request).is_err());
    let a = call(&mut c, 0, scope()).unwrap();
    assert_eq!(a["review"]["periods"][4]["target"], 1260001);
    assert_eq!(a["review"]["periods"][5]["target"], 1250000);
    let id = &saved["result"]["history_revision"];
    call(&mut c,0,json!({"type":"edit_budget_plan","month":"2027-01-01","approve":true,"edit":{"operation":"undo","edit_id":id,"revision":id}})).unwrap();
    assert_eq!(
        call(&mut c, 0, scope()).unwrap()["review"]["periods"],
        before["review"]["periods"]
    );
}

#[test]
fn periods_never_jump_to_another_basis_or_another_plan() {
    let mut c = db(":memory:").unwrap();
    let original = call(&mut c, 0, scope()).unwrap();
    call(
        &mut c,
        0,
        json!({"type":"set_budget_basis","anchor_day":18,"expected_day":1,"approve":true}),
    )
    .unwrap();
    assert!(call(&mut c, 0, save(&original["review"])).is_err());
    let mut fixed = scope();
    fixed["anchor_day"] = json!(18);
    let cycle = call(&mut c, 0, fixed.clone()).unwrap();
    assert_eq!(cycle["review"]["periods"][11]["end"], "2028-01-17");
    let mut change = save(&cycle["review"]);
    change["edits"] = json!([{"start":"2027-01-18","amount":"0"}]);
    call(&mut c, 0, change).unwrap();
    let zero = call(&mut c, 0, fixed.clone()).unwrap();
    assert_eq!(zero["review"]["periods"][0]["target"], 0);
    assert!(zero["review"]["periods"][1]["target"].is_null());
    let mut reset = save(&zero["review"]);
    reset["edits"] = json!([{"start":"2027-01-18","amount":null}]);
    call(&mut c, 0, reset).unwrap();
    let after = call(&mut c, 0, fixed).unwrap();
    assert_eq!(after["review"]["periods"], cycle["review"]["periods"]);
    let create = json!({"type":"change_year_plan","year":2027,"plan":0,"revisions":[],"history_revision":after["review"]["revision"],"approve":true,"archive":false,"name":"Fictional raise"});
    call(&mut c, 0, create).unwrap();
    let saved = crate::year_plans::list(&c, 2027).unwrap().remove(0);
    let mut named = scope();
    named["plan_id"] = json!(saved.ids[3]);
    assert!(call(&mut c, 0, named.clone()).is_err());
    named["plan_id"] = json!(saved.ids[4]);
    let read = call(&mut c, 0, named.clone()).unwrap();
    call(&mut c, 0, save(&read["review"])).unwrap();
    assert_eq!(
        call(&mut c, 0, named.clone()).unwrap()["review"]["periods"][4]["target"],
        1260001
    );
    assert_eq!(crate::budget_period::saved(&c).unwrap(), 18);
    call(
        &mut c,
        0,
        json!({"type":"set_budget_basis","anchor_day":1,"expected_day":18,"approve":true}),
    )
    .unwrap();
    assert_eq!(
        call(&mut c, 0, scope()).unwrap()["review"]["periods"],
        original["review"]["periods"]
    );
    let latest = crate::year_plans::list(&c, 2027).unwrap().remove(0);
    let history = crate::budget_history::revision(&c).unwrap();
    call(&mut c,0,json!({"type":"change_year_plan","year":2027,"plan":latest.id,"revisions":latest.revisions,"history_revision":history,"approve":true,"archive":true})).unwrap();
    assert!(call(&mut c, 0, named).is_err());
}
