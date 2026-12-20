use super::*;

const MAR: &str = "2027-03-01";
fn request(m: &str, n: &str) -> Value {
    json!({"type":"preview_budget_rate","month":m,"category":CAT,"flow":"Expense","amount":n})
}
fn approved(c: &mut Connection, m: &str, n: &str) -> Value {
    let review = call(c, 0, request(m, n)).unwrap()["review"].clone();
    edit(m, json!({"operation":"recurring","review":review}))
}
fn rate(c: &mut Connection, m: &str, n: &str) {
    let cmd = approved(c, m, n);
    call(c, 0, cmd).unwrap();
}
fn reverse(c: &mut Connection) {
    let cmd = undo(c);
    call(c, 0, cmd).unwrap();
}
fn months(c: &mut Connection) -> Value {
    row(&year(c), CAT).clone()
}

#[test]
fn exceptions_end_boundary_cross_year_and_exact_inverse() {
    let mut c = seed();
    default90(&mut c);
    for (m, n) in [("2027-06-01", "45"), ("2027-08-01", "0")] {
        call(
            &mut c,
            0,
            edit(m, baseline(CAT, "this_month", None, Some(n))),
        )
        .unwrap();
    }
    rate(&mut c, NOV, "120");
    let before = months(&mut c);
    let cmd = approved(&mut c, MAR, "102");
    let r = &cmd["edit"]["review"];
    assert_eq!(r["year_before_cents"], 100500);
    assert_eq!(r["year_after_cents"], 107700);
    assert_eq!(r["next"], json!({"month":NOV,"cents":12000}));
    assert_eq!(r["override_count"], 2);
    assert_eq!(r["first_overrides"][1]["cents"], 0);
    call(&mut c, 0, cmd.clone()).unwrap();
    assert!(call(&mut c, 0, cmd).is_err());
    let after = months(&mut c);
    assert_eq!(after["totals"]["planned"], 107700);
    for (i, n) in [
        9000, 9000, 10200, 10200, 10200, 4500, 10200, 0, 10200, 10200, 12000, 12000,
    ]
    .iter()
    .enumerate()
    {
        assert_eq!(after["cells"][i]["planned"], *n);
    }
    assert_eq!(row(&month(&mut c, "2028-02-01", 0), CAT)["planned"], 12000);
    rate(&mut c, MAR, "102.01");
    assert_eq!(months(&mut c)["totals"]["planned"], 107706);
    reverse(&mut c);
    assert_eq!(months(&mut c), after);
    reverse(&mut c);
    assert_eq!(months(&mut c), before);
}

#[test]
fn preview_guard_and_legacy_rollback() {
    let mut c = seed();
    default90(&mut c);
    let absent = |c: &Connection| {
        assert_eq!(
            c.query_row(
                "SELECT COUNT(*) FROM sqlite_master WHERE name='budget_rates'",
                [],
                |r| r.get::<_, i64>(0)
            )
            .unwrap(),
            0
        )
    };
    let before = year(&mut c);
    let cmd = approved(&mut c, MAR, "102");
    assert_eq!(cmd["edit"]["review"]["year_after_cents"], 120000);
    assert!(call(&mut c, 1, request(MAR, "102")).is_err());
    assert!(call(&mut c, 1, cmd.clone()).is_err());
    for (m, n) in [
        ("2027-03-03", "102"),
        ("0000-01-01", "90"),
        (DEC, "92233720368547758.07"),
        (MAR, "-1"),
        (MAR, "0.001"),
        (MAR, "92233720368547758.07"),
    ] {
        assert!(call(&mut c, 0, request(m, n)).is_err());
    }
    for (path, n) in [
        ("/approve", json!(false)),
        ("/month", json!(DEC)),
        ("/edit/review/start/cents", json!(10100)),
        ("/edit/review/year_after_cents", json!(0)),
    ] {
        let mut bad = cmd.clone();
        *bad.pointer_mut(path).unwrap() = n;
        assert!(call(&mut c, 0, bad).is_err());
    }
    assert!(
        call(
            &mut c,
            0,
            edit(MAR, baseline(CAT, "from_month", None, Some("102")))
        )
        .is_err()
    );
    absent(&c);
    c.execute_batch("CREATE TEMP TRIGGER refuse_history BEFORE INSERT ON budget_edits BEGIN SELECT RAISE(ABORT,'test only'); END;").unwrap();
    assert!(call(&mut c, 0, cmd.clone()).is_err());
    c.execute_batch("DROP TRIGGER refuse_history;").unwrap();
    absent(&c);
    assert_eq!(year(&mut c), before);
    rate(&mut c, "2028-02-01", "120");
    assert!(call(&mut c, 0, cmd).is_err());
    assert_eq!(months(&mut c)["totals"]["planned"], 108000);
}

#[test]
fn moves_and_reset_cross_two_different_rates() {
    let mut c = seed();
    default90(&mut c);
    rate(&mut c, DEC, "102");
    let before = months(&mut c);
    let r = call(&mut c, 0, preview()).unwrap();
    call(
        &mut c,
        0,
        edit(NOV, json!({"operation":"move","review":r["review"]})),
    )
    .unwrap();
    let y = months(&mut c);
    assert_eq!(y["cells"][10]["planned"], 4500);
    assert_eq!(y["cells"][11]["planned"], 14700);
    assert_eq!(y["totals"], before["totals"]);
    reverse(&mut c);
    assert_eq!(months(&mut c), before);
    call(
        &mut c,
        0,
        edit(DEC, baseline(CAT, "this_month", None, Some("0"))),
    )
    .unwrap();
    rate(&mut c, DEC, "112");
    assert_eq!(months(&mut c)["cells"][11]["planned"], 0);
    call(
        &mut c,
        0,
        edit(DEC, baseline(CAT, "this_month", Some(0), None)),
    )
    .unwrap();
    assert_eq!(months(&mut c)["cells"][11]["planned"], 11200);
}

#[test]
fn flow_isolation_new_category_and_scenario_priority() {
    let mut c = seed();
    let mut req = request(MAR, "59.97");
    req["flow"] = json!("Income");
    let r = call(&mut c, 0, req).unwrap();
    assert!(r["review"]["year_before_cents"].is_null());
    call(
        &mut c,
        0,
        edit(MAR, json!({"operation":"recurring","review":r["review"]})),
    )
    .unwrap();
    let id = call(
        &mut c,
        0,
        edit(MAR, json!({"operation":"create","name":"Fictional"})),
    )
    .unwrap()["plan"]["id"]
        .as_i64()
        .unwrap();
    let rev=call(&mut c,0,json!({"type":"budget_plans","month":MAR})).unwrap()["plans"][0]["revision"].clone();
    call(&mut c,0,edit(MAR,json!({"operation":"target","id":id,"revision":rev,"category":CAT,"flow":"Expense","amount":"1"}))).unwrap();
    rate(&mut c, MAR, "0");
    assert_eq!(row(&month(&mut c, MAR, id), CAT)["planned"], 100);
    assert_eq!(row(&month(&mut c, MAR, 0), CAT)["planned"], 0);
    let y = year(&mut c);
    assert_eq!(y["totals"]["income"]["planned"], 59970);
    assert_eq!(row(&y, CAT)["cells"][2]["target_source"], "recurring");
    assert!(row(&y, CAT)["cells"][1]["planned"].is_null());
}
