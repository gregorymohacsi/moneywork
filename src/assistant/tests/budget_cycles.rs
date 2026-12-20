use super::*;
fn set(day: u32, expected: u32) -> Value {
    json!({"type":"set_budget_basis","anchor_day":day,"expected_day":expected,"approve":true})
}
fn target(revision: i64, before: Option<i64>, new: Option<&str>) -> Value {
    let mut request = edit(DEC, baseline(CAT, "this_month", before, new));
    request["expected_history"] = json!(revision);
    request["anchor_day"] = json!(18);
    request
}

#[test]
fn fixed_basis_is_explicit_approved_and_stable_across_leap_day() {
    let mut c = seed();
    let q = json!({"type":"budget_basis","date":"2028-02-29"});
    let b = call(&mut c, 0, q.clone()).unwrap();
    assert_eq!(b["basis"]["saved_day"], 1);
    assert!(call(&mut c, 1, q.clone()).is_err());
    let mut denied = set(18, 1);
    denied["approve"] = json!(false);
    for bad in [set(0, 1), set(29, 1), set(18, 2), denied] {
        assert!(call(&mut c, 0, bad).is_err());
    }
    assert!(!c.table_exists(None, "budget_basis").unwrap());
    call(&mut c, 0, set(18, 1)).unwrap();
    assert!(call(&mut c, 0, set(7, 1)).is_err());
    let b = call(&mut c, 0, q).unwrap();
    assert_eq!(b["basis"]["start"], "2028-02-18");
    assert_eq!(b["basis"]["end"], "2028-03-17");
    let b = call(
        &mut c,
        0,
        json!({"type":"budget_basis","date":"2028-01-17"}),
    )
    .unwrap();
    assert_eq!(b["basis"]["month"], DEC);
    let mut bad = query();
    bad["plans"] = json!([{"month":DEC,"plan_id":1}]);
    assert!(call(&mut c, 0, bad).is_err());
}

#[test]
fn separate_overrides_undo_zero_and_stale_edits() {
    let mut c = seed();
    default90(&mut c);
    call(
        &mut c,
        0,
        edit(DEC, baseline(CAT, "this_month", None, Some("50"))),
    )
    .unwrap();
    call(&mut c, 0, set(18, 1)).unwrap();
    assert_eq!(year(&mut c)["totals"]["expenses"]["planned"], 108000);
    assert!(call(&mut c, 1, target(2, None, Some("0"))).is_err());
    call(&mut c, 0, target(2, None, Some("0"))).unwrap();
    assert!(call(&mut c, 0, target(2, None, Some("0"))).is_err());
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 0);
    assert_eq!(year(&mut c)["totals"]["expenses"]["planned"], 99000);
    call(&mut c, 0, target(3, Some(0), None)).unwrap();
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 9000);
    let reverse = undo(&mut c);
    call(&mut c, 0, reverse).unwrap();
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 0);
    call(&mut c, 0, set(19, 18)).unwrap();
    assert!(call(&mut c, 0, target(5, Some(0), Some("80"))).is_err());
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 9000);
    call(&mut c, 0, set(1, 19)).unwrap();
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 5000);
    assert_eq!(year(&mut c)["totals"]["expenses"]["planned"], 104000);
}

#[test]
fn crossing_year_uses_posted_dates_once_including_early_pay_and_saturday_debit() {
    let mut c = seed();
    default90(&mut c);
    call(&mut c, 0, set(18, 1)).unwrap();
    for (id, date, n) in [
        (1, "2027-12-17", "5000"),
        (1, "2027-12-18", "-90"),
        (2, "2028-01-17", "-12.34"),
        (2, "2028-01-18", "-25"),
    ] {
        dispatch(&mut c,json!({"command":"add_entry","id":id,"date":date,"payee":"Fictional","amount":n,"category":if n=="5000"{"Pay"}else{CAT}})).unwrap();
    }
    dispatch(
        &mut c,
        json!({"command":"transfer","from":1,"to":2,"date":"2027-12-19","amount":"350"}),
    )
    .unwrap();
    let y = year(&mut c);
    for (i, state) in [(0, "missing"), (11, "future")] {
        assert_eq!(y["months"][i]["actual_status"], state);
        assert!(row(&y, CAT)["cells"][i]["actual"].is_null());
    }
    assert!(row(&month(&mut c, DEC, 0), CAT)["actual"].is_null());
    let yearly = |c: &mut Connection, y| {
        call(
            c,
            0,
            json!({"type":"budget_year","year":y,"as_of":"2028-02-01"}),
        )
        .unwrap()["sheet"]
            .clone()
    };
    let y = yearly(&mut c, 2027);
    let d = &y["months"][11];
    assert_eq!(d["start"], "2027-12-18");
    assert_eq!(d["end"], "2028-01-17");
    assert_eq!(d["actual_status"], "partial");
    assert_eq!(y["months"][10]["totals"]["income"]["actual"], 500000);
    assert_eq!(d["totals"]["income"]["actual"], 0);
    assert_eq!(y["totals"]["expenses"]["actual"], 10234);
    assert_eq!(yearly(&mut c, 2028)["totals"]["expenses"]["actual"], 2500);
    let m=call(&mut c,1,json!({"type":"budget_plan_view","month":DEC,"as_of":"2028-02-01","buffer":"0","detail":{"category":CAT,"flow":"Expense"}})).unwrap()["workspace"].clone();
    assert_eq!(m["totals"], d["totals"]);
    assert_eq!(m["detail"]["actual"], 10234);
    assert_eq!(
        row(&m, CAT)["posting_ids"],
        row(&y, CAT)["cells"][11]["posting_ids"]
    );
    assert_eq!(row(&m, CAT)["posting_ids"].as_array().unwrap().len(), 2);
}

#[test]
fn isolated_recurring_rates_bill_dates_and_covered_quiet_cycle() {
    let mut c = seed();
    default90(&mut c);
    c.execute("INSERT INTO planned(account_id,date,name,cents,category) VALUES(1,'2027-12-18','Fictional bill',-9000,?1)",[CAT]).unwrap();
    let preview=call(&mut c,0,json!({"type":"preview_budget_rate","month":NOV,"category":CAT,"flow":"Expense","amount":"120"})).unwrap();
    call(
        &mut c,
        0,
        edit(
            NOV,
            json!({"operation":"recurring","review":preview["review"]}),
        ),
    )
    .unwrap();
    let original = month(&mut c, DEC, 0);
    assert_eq!(row(&original, CAT)["planned"], 12000);
    call(&mut c, 0, set(18, 1)).unwrap();
    call(&mut c, 0, target(2, None, Some("145.60"))).unwrap();
    let fixed = month(&mut c, DEC, 0);
    assert_eq!(row(&fixed, CAT)["planned"], 14560);
    assert_eq!(row(&month(&mut c, NOV, 0), CAT)["planned"], 9000);
    assert_eq!(fixed["upcoming"][0]["date"], "2027-12-18");
    assert_eq!(fixed["upcoming"], original["upcoming"]);
    let calendar=call(&mut c,1,json!({"type":"budget_plan_view","month":DEC,"anchor_day":1,"buffer":"100","as_of":"2027-11-15"})).unwrap();
    assert_eq!(calendar["workspace"], original);
    for id in [1, 2] {
        c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2027-12-18','2028-01-17',0,0)",[id]).unwrap();
    }
    let y = call(
        &mut c,
        0,
        json!({"type":"budget_year","year":2027,"as_of":"2028-01-17"}),
    )
    .unwrap();
    assert_eq!(y["sheet"]["months"][11]["actual_status"], "covered");
    assert_eq!(y["sheet"]["months"][11]["totals"]["expenses"]["actual"], 0);
    assert!(y["sheet"]["months"][10]["totals"]["expenses"]["actual"].is_null());
    call(&mut c, 0, set(1, 18)).unwrap();
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 12000);
}
