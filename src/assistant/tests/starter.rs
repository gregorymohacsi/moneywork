use super::*;
fn sample() -> Connection {
    let c = db(":memory:").unwrap();
    crate::account(&c, "Demo", "Everyday", "2026-01-01", 200000).unwrap();
    c
}
fn preview(text: &str) -> Value {
    json!({"type":"preview_budget_setup","month":"2026-12-01","anchor_day":18,"text":text})
}
fn save(review: &Value, rows: Value) -> Value {
    json!({"type":"save_budget_setup","approve":true,"rows":rows,"review":review})
}
fn view(c: &mut Connection, anchor: u32) -> Value {
    call(c,1,json!({"type":"budget_plan_view","month":"2026-12-01","anchor_day":anchor,"buffer":"0","as_of":"2026-12-22"})).unwrap()["workspace"]["rows"].clone()
}
#[test]
fn reviewed_setup_uses_one_cycle_and_one_undo() {
    let mut c = sample();
    let data =
        preview("Income / Salary\tNZ$1,230.04\nExpense\tSample / Fuel\t35.69\nBooks=0\nOmit=9");
    let before = crate::register(&c, 1).unwrap();
    assert!(call(&mut c, 1, data.clone()).is_err());
    let review = call(&mut c, 0, data.clone()).unwrap()["review"].clone();
    assert_eq!(review["start"], "2026-12-18");
    assert_eq!(review["end"], "2027-01-17");
    assert_eq!(review["targets"][0]["proposed"], 123004);
    let ok = save(&review, json!([0, 1, 2]));
    for (key, v) in [
        ("rows", json!([0, 4])),
        ("rows", json!([1, 1])),
        ("approve", json!(false)),
    ] {
        let mut bad = ok.clone();
        bad[key] = v;
        assert!(call(&mut c, 0, bad).is_err());
    }
    let mut changed = ok.clone();
    changed["review"]["targets"][0]["proposed"] = json!(50);
    assert!(call(&mut c, 0, changed).is_err());
    assert_eq!(crate::budget_period::saved(&c).unwrap(), 1);
    assert_eq!(crate::budget_history::revision(&c).unwrap(), 0);
    let result = call(&mut c, 0, ok.clone()).unwrap();
    assert_eq!(result["result"]["added"], 3);
    assert!(call(&mut c, 0, ok).is_err());
    assert_eq!(crate::budget_period::saved(&c).unwrap(), 18);
    let rows = view(&mut c, 18);
    let rows = rows.as_array().unwrap();
    assert_eq!(rows.len(), 3);
    assert!(
        rows.iter()
            .any(|r| r["flow"] == "Income" && r["planned"] == 123004)
    );
    assert!(
        rows.iter()
            .any(|r| r["category"] == "Sample / Fuel" && r["planned"] == 3569)
    );
    assert!(view(&mut c, 1).as_array().unwrap().is_empty());
    let again = call(&mut c, 0, data).unwrap();
    assert_eq!(again["review"]["targets"][2]["current"], 0);
    assert!(call(&mut c, 0, save(&again["review"], json!([3, 2]))).is_err());
    assert_eq!(crate::budget_history::revision(&c).unwrap(), 1);
    call(&mut c,0,json!({"type":"edit_budget_plan","month":"2026-12-18","approve":true,"edit":{"operation":"undo","edit_id":1,"revision":1}})).unwrap();
    assert!(view(&mut c, 18).as_array().unwrap().is_empty());
    assert_eq!(before, crate::register(&c, 1).unwrap());
}
#[test]
fn starter_rejects_partial_input_transfers_and_malformed_amounts() {
    let mut c = sample();
    for text in [
        "",
        " \n",
        "School\t",
        "A=4.111",
        "B=-2",
        "C=$3,24",
        "Transfer=100",
        "Savings / Bike=80",
        "A=20\na=20",
        "A\tB\t123\t56",
        "=SUM()",
        "Total=10",
    ] {
        assert!(call(&mut c, 0, preview(text)).is_err(), "{text}");
    }
    crate::budget_targets::edit(
        &c,
        "2026-12-01",
        "Protected",
        "Expense",
        crate::budget_targets::Kind::Category,
        crate::budget_targets::Period::MonthlyDefault,
        0,
        None,
        Some("42.01".into()),
    )
    .unwrap();
    let data = preview("Food=15.00\nCoffee=0\nProtected=55");
    let r = call(&mut c, 0, data.clone()).unwrap();
    c.execute_batch("CREATE TRIGGER reject_starter BEFORE INSERT ON budget_rules WHEN NEW.category='Coffee' BEGIN SELECT RAISE(ABORT,'stop'); END;").unwrap();
    assert_eq!(r["review"]["targets"][2]["current"], 4201);
    assert!(call(&mut c, 0, save(&r["review"], json!([2]))).is_err());
    let draft = save(&r["review"], json!([0, 1]));
    {
        assert!(call(&mut c, 0, draft.clone()).is_err());
        assert_eq!(crate::budget_period::saved(&c).unwrap(), 1);
        assert_eq!(crate::budget_history::revision(&c).unwrap(), 0);
        assert_eq!(
            c.query_row("SELECT count(*) from budget_rules", [], |r| r
                .get::<_, i64>(0))
                .unwrap(),
            1
        );
    }
    call(
        &mut c,
        0,
        json!({"type":"set_budget_basis","anchor_day":5,"expected_day":1,"approve":true}),
    )
    .unwrap();
    assert!(call(&mut c, 0, draft).is_err());
    assert_eq!(crate::budget_period::saved(&c).unwrap(), 5);
}
