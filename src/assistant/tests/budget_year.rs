#[path = "budget_rates.rs"]
mod budget_rates;
#[path = "budget_cycles.rs"]
mod budget_cycles;
use super::call;
use crate::{account, db, dispatch, register};
use rusqlite::Connection;
use serde_json::{Value, json};

const NOV: &str = "2027-11-01";
const DEC: &str = "2027-12-01";
const CAT: &str = "Home / Services";
fn seed() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Fictional household", "Everyday", "2026-01-01", 100000).unwrap();
    account(&c, "Fictional reserve", "Savings", "2026-01-01", 10000).unwrap();
    c
}
fn query() -> Value {
    json!({"type":"budget_year","year":2027,"as_of":"2027-11-15"})
}
fn year(c: &mut Connection) -> Value {
    call(c, 0, query()).unwrap()["sheet"].clone()
}
fn month(c: &mut Connection, m: &str, id: i64) -> Value {
    call(c,1,json!({"type":"budget_plan_view","month":m,"as_of":"2027-11-15","plan_id":id,"buffer":"100"})).unwrap()["workspace"].clone()
}
fn row<'a>(s: &'a Value, cat: &str) -> &'a Value {
    s["rows"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["category"] == cat && r["flow"] == "Expense")
        .unwrap()
}
fn edit(m: &str, delta: Value) -> Value {
    json!({"type":"edit_budget_plan","month":m,"approve":true,"edit":delta})
}
fn baseline(category: &str, period: &str, old: Option<i64>, amount: Option<&str>) -> Value {
    json!({"operation":"baseline","period":period,"kind":"category","flow":"Expense","category":category,"expected_cents":old,"amount":amount})
}
fn default90(c: &mut Connection) {
    call(
        c,
        0,
        edit(NOV, baseline(CAT, "monthly_default", None, Some("90"))),
    )
    .unwrap();
}
fn preview() -> Value {
    json!({"type":"preview_budget_move","month":NOV,"to_month":DEC,"category":CAT,"flow":"Expense","amount":"45.00"})
}
fn history(c: &mut Connection) -> Value {
    call(c, 0, json!({"type":"budget_history"})).unwrap()["history"].clone()
}
fn undo(c: &mut Connection) -> Value {
    let h = history(c);
    let record = h["edits"]
        .as_array()
        .unwrap()
        .iter()
        .find(|r| r["id"] == h["undo_id"])
        .unwrap();
    edit(
        record["changes"][0]["month"].as_str().unwrap(),
        json!({"operation":"undo","edit_id":h["undo_id"],"revision":h["revision"]}),
    )
}

#[test]
fn future_override_zero_reset_undo_and_cash_independence() {
    let mut c = seed();
    c.execute("INSERT INTO planned(account_id,date,name,cents,category) VALUES(1,'2027-12-18','Fictional bill',-9000,?1)",[CAT]).unwrap();
    assert_eq!(history(&mut c)["revision"], 0);
    let before = month(&mut c, DEC, 0);
    assert_eq!(before["upcoming"][0]["date"], "2027-12-18");
    assert_eq!(before["actual_status"], "future");
    default90(&mut c);
    let y = year(&mut c);
    assert_eq!(y["period"], "calendar_year");
    assert_eq!(y["totals"]["expenses"]["planned"], 108000);
    assert!(y["totals"]["expenses"]["actual"].is_null());
    assert_eq!(row(&y, CAT)["cells"].as_array().unwrap().len(), 12);
    let mut override_dec = edit(DEC, baseline(CAT, "this_month", None, Some("102.37")));
    override_dec["expected_history"] = json!(1);
    call(&mut c, 0, override_dec.clone()).unwrap();
    assert!(call(&mut c, 0, override_dec.clone()).is_err());
    let annual = year(&mut c);
    assert_eq!(annual["totals"]["expenses"]["planned"], 109237);
    assert_eq!(row(&month(&mut c, DEC, 0), CAT)["planned"], 10237);
    assert_eq!(row(&month(&mut c, NOV, 0), CAT)["planned"], 9000);
    for i in 0..11 {
        assert_eq!(
            row(&annual, CAT)["cells"][i]["target_source"],
            "monthly_default"
        );
    }
    call(
        &mut c,
        0,
        edit(DEC, baseline(CAT, "this_month", Some(10237), Some("0"))),
    )
    .unwrap();
    assert_eq!(row(&year(&mut c), CAT)["totals"]["planned"], 99000);
    call(
        &mut c,
        0,
        edit(DEC, baseline(CAT, "this_month", Some(0), None)),
    )
    .unwrap();
    assert_eq!(row(&year(&mut c), CAT)["totals"]["planned"], 108000);
    assert!(call(&mut c, 0, override_dec).is_err()); // same raw layer, different history
    let reverse = undo(&mut c);
    call(&mut c, 0, reverse.clone()).unwrap();
    assert!(call(&mut c, 0, reverse).is_err());
    let after = month(&mut c, DEC, 0);
    assert_eq!(row(&after, CAT)["planned"], 0);
    assert_eq!(row(&after, CAT)["target_source"], "this_month");
    for key in ["baseline", "scenario", "upcoming", "coverage"] {
        assert_eq!(after[key], before[key]);
    }
    assert_eq!(register(&c, 1).unwrap()["balance"], 100000);
    assert_eq!(history(&mut c)["edits"][0]["reverses"], 4);
}
#[test]
fn move_is_approved_atomic_reviewed_once_and_undo_restores_raw_layers() {
    let mut c = seed();
    default90(&mut c);
    call(
        &mut c,
        0,
        edit(NOV, baseline(CAT, "this_month", None, Some("90"))),
    )
    .unwrap();
    let v = call(&mut c, 0, preview()).unwrap();
    assert_eq!(v["review"]["from_after"], 4500);
    assert_eq!(v["review"]["to_after"], 13500);
    let approved = edit(NOV, json!({"operation":"move","review":v["review"]}));
    let mut denied = approved.clone();
    denied["approve"] = json!(false);
    assert!(call(&mut c, 0, denied).is_err());
    let mut altered = approved.clone();
    altered["edit"]["review"]["from_after"] = json!(4501);
    assert!(call(&mut c, 0, altered).is_err());
    let mut wrong = approved.clone();
    wrong["month"] = json!(DEC);
    assert!(call(&mut c, 0, wrong).is_err());
    let before = year(&mut c);
    // Prove rollback after the first successful mutation, not just pre-validation.
    c.execute_batch("CREATE TEMP TRIGGER refuse_second BEFORE INSERT ON budgets WHEN NEW.month='2027-12-01' BEGIN SELECT RAISE(ABORT,'test only'); END;").unwrap();
    assert!(call(&mut c, 0, approved.clone()).is_err());
    c.execute_batch("DROP TRIGGER refuse_second;").unwrap();
    assert_eq!(year(&mut c), before);
    call(&mut c, 0, approved.clone()).unwrap();
    assert!(call(&mut c, 0, approved).is_err());
    let moved = year(&mut c);
    assert_eq!(moved["totals"], before["totals"]);
    let r = row(&moved, CAT);
    assert_eq!(r["cells"][10]["planned"], 4500);
    assert_eq!(r["cells"][11]["planned"], 13500);
    assert_eq!(r["totals"]["planned"], 108000);
    assert_eq!(
        history(&mut c)["edits"][0]["changes"]
            .as_array()
            .unwrap()
            .len(),
        2
    );
    let reverse = undo(&mut c);
    c.execute_batch("CREATE TEMP TRIGGER refuse_reset BEFORE DELETE ON budgets WHEN OLD.month='2027-12-01' BEGIN SELECT RAISE(ABORT,'test only'); END;").unwrap();
    assert!(call(&mut c, 0, reverse.clone()).is_err());
    c.execute_batch("DROP TRIGGER refuse_reset;").unwrap();
    assert_eq!(year(&mut c), moved);
    call(&mut c, 0, reverse).unwrap();
    let restored = year(&mut c);
    assert_eq!(restored["rows"], before["rows"]);
    assert_eq!(history(&mut c)["undo_id"], 2);
}
#[test]
fn no_scope_guessing_cross_year_move_overspend_or_stale_approval() {
    let mut c = seed();
    assert!(call(&mut c, 1, query()).is_err());
    assert!(call(&mut c, 0, preview()).is_err());
    default90(&mut c);
    for (field, value) in [
        ("month", "2027-11-02"),
        ("to_month", NOV),
        ("to_month", "2028-01-01"),
        ("amount", "0"),
        ("amount", "90.01"),
        ("amount", "-1"),
        ("amount", "1.111"),
        ("flow", "Income"),
    ] {
        let mut p = preview();
        p[field] = json!(value);
        assert!(call(&mut c, 0, p).is_err());
    }
    let v = call(&mut c, 0, preview()).unwrap();
    let mut cap = baseline("Home", "this_month", None, Some("200"));
    cap["kind"] = json!("group_cap");
    call(&mut c, 0, edit(NOV, cap)).unwrap();
    assert!(call(&mut c, 0, preview()).is_err());
    let reverse = undo(&mut c);
    call(&mut c, 0, reverse).unwrap();
    assert!(
        call(
            &mut c,
            0,
            edit(NOV, json!({"operation":"move","review":v["review"]}))
        )
        .is_err()
    );
    let mut q = query();
    q["period"] = json!("pay_cycle");
    assert!(call(&mut c, 0, q).is_err());
    let mut q = query();
    q["year"] = json!(9999);
    assert!(call(&mut c, 0, q).is_err());
    let mut q = query();
    q["as_of"] = json!("2027-02-29");
    assert!(call(&mut c, 0, q).is_err());
}

#[test]
fn monthly_scenarios_caps_and_same_name_in_two_months_stay_distinct() {
    let mut c = seed();
    default90(&mut c);
    let mut cap = baseline("Home", "monthly_default", None, Some("125"));
    cap["kind"] = json!("group_cap");
    call(&mut c, 0, edit(NOV, cap)).unwrap();
    let created = |m| edit(m, json!({"operation":"create","name":"Fictional break"}));
    let p = call(&mut c, 0, created(NOV)).unwrap()["plan"]["id"].clone();
    let d = call(&mut c, 0, created(DEC)).unwrap()["plan"]["id"].clone();
    for (m, id, n) in [(NOV, &p, "6.54"), (DEC, &d, "0")] {
        call(&mut c,0,edit(m,json!({"operation":"target","id":id,"revision":1,"category":CAT,"flow":"Expense","amount":n}))).unwrap();
    }
    call(&mut c,0,edit(DEC,json!({"operation":"group_cap","id":d,"revision":2,"category":"Home","expected_cents":null,"amount":"95.50"}))).unwrap();
    let mut q = query();
    q["plans"] = json!([{"month":NOV,"plan_id":p},{"month":DEC,"plan_id":d}]);
    let answer = call(&mut c, 0, q.clone()).unwrap();
    let sheet = &answer["sheet"];
    let r = row(sheet, CAT);
    assert_eq!(r["totals"]["planned"], 90654);
    assert_eq!(r["cells"][10]["planned"], 654);
    assert_eq!(r["cells"][11]["planned"], 0);
    assert_eq!(sheet["totals"]["expenses"]["planned"], 147050);
    assert_eq!(sheet["totals"]["unallocated"], 56396);
    assert_eq!(sheet["months"][11]["plan_revision"], 3);
    assert_eq!(
        row(&month(&mut c, DEC, d.as_i64().unwrap()), CAT)["planned"],
        0
    );
    assert_eq!(year(&mut c)["totals"]["expenses"]["planned"], 150000);
    assert_eq!(row(&year(&mut c), CAT)["totals"]["planned"], 108000);
    for bad in [
        json!([{"month":NOV,"plan_id":d}]),
        json!([{"month":NOV,"plan_id":p},{"month":NOV,"plan_id":p}]),
        json!([{"month":"2028-11-01","plan_id":p}]),
        json!([{"month":DEC,"plan_id":0}]),
    ] {
        let mut invalid = q.clone();
        invalid["plans"] = bad;
        assert!(call(&mut c, 0, invalid).is_err());
    }
    for _ in 0..2 {
        let reverse = undo(&mut c);
        call(&mut c, 0, reverse).unwrap();
    }
    let restored = call(&mut c, 0, q).unwrap();
    assert_eq!(restored["sheet"]["totals"]["expenses"]["planned"], 150000);
    assert_eq!(
        row(&restored["sheet"], CAT)["cells"][11]["target_source"],
        "monthly_default"
    );
    assert_eq!(restored["sheet"]["months"][11]["plan_revision"], 5);
}
#[test]
fn annual_actuals_use_posted_split_ids_cutoff_and_covered_quiet_months() {
    let mut c = seed();
    default90(&mut c);
    for id in 1..=2 {
        c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2026-01-01','2027-01-31',0,0)",[id]).unwrap();
    }
    let mut target_id = Value::Null;
    for (id, date, n) in [
        (1, "2026-12-31", "-19"),
        (1, "2027-02-01", "-2.01"),
        (2, "2027-11-15", "-22.34"),
        (1, "2027-11-15", "200.05"),
        (2, "2027-11-16", "-56"),
        (1, "2027-12-31", "-99"),
        (1, "2028-01-01", "-999"),
    ] {
        let e=dispatch(&mut c,json!({"command":"add_entry","id":id,"date":date,"payee":"Fictional","amount":n,"category":CAT})).unwrap();
        if n == "-22.34" {
            target_id = e["id"].clone();
        }
    }
    dispatch(
        &mut c,
        json!({"command":"save_split","id":2,"entry_id":target_id,"revision":0,
        "parts":[{"category":CAT,"amount":"12.34"},{"category":"Books","amount":"10"}]}),
    )
    .unwrap();
    dispatch(
        &mut c,
        json!({"command":"transfer","from":1,"to":2,"date":"2027-11-03","amount":"350"}),
    )
    .unwrap();
    let y = year(&mut c);
    let r = row(&y, CAT);
    assert_eq!(y["months"][0]["actual_status"], "covered");
    assert_eq!(r["cells"][0]["actual"], 0);
    assert_eq!(y["months"][1]["actual_status"], "partial");
    assert_eq!(r["cells"][1]["actual"], 201);
    assert_eq!(y["months"][2]["actual_status"], "missing");
    assert!(r["cells"][2]["actual"].is_null());
    assert_eq!(y["months"][11]["actual_status"], "future");
    assert!(r["cells"][11]["actual"].is_null() && y["months"][11]["through"].is_null());
    assert_eq!(r["cells"][10]["posting_ids"], json!([target_id]));
    assert_eq!(r["totals"]["actual"], 1435);
    assert_eq!(y["totals"]["expenses"]["actual"], 2435);
    assert_eq!(y["totals"]["income"]["actual"], 20005);
    assert_eq!(y["totals"]["surplus"]["actual"], 17570);
    let monthly = month(&mut c, NOV, 0);
    assert_eq!(row(&monthly, CAT)["actual"], 1234);
    assert_eq!(
        row(&monthly, CAT)["posting_ids"],
        r["cells"][10]["posting_ids"]
    );
    let mut q = query();
    q["as_of"] = json!("2028-01-01");
    let end = call(&mut c, 0, q).unwrap();
    assert_eq!(end["sheet"]["totals"]["expenses"]["actual"], 17935);
}
#[test]
fn legacy_copy_history_cursor_and_correction_without_losing_prior_targets() {
    let mut c = seed();
    for i in 0..51 {
        dispatch(
            &mut c,
            json!({"command":"save_budget","month":NOV,"category":CAT,"amount":format!("{}.01",i)}),
        )
        .unwrap();
    }
    let first = history(&mut c);
    assert_eq!(first["edits"].as_array().unwrap().len(), 50);
    let second = call(
        &mut c,
        0,
        json!({"type":"budget_history","before":first["next_before"]}),
    )
    .unwrap();
    assert_eq!(second["history"]["edits"][0]["id"], 1);
    let prior = undo(&mut c);
    let copy = json!({"command":"carry_targets","month":DEC});
    assert_eq!(dispatch(&mut c, copy.clone()).unwrap()["copied"], 1);
    assert_eq!(dispatch(&mut c, copy).unwrap()["copied"], 0);
    assert!(call(&mut c, 0, prior).is_err());
    assert_eq!(history(&mut c)["revision"], 52);
    let back = undo(&mut c);
    call(&mut c, 0, back).unwrap();
    let y = year(&mut c);
    let r = row(&y, CAT);
    assert_eq!(r["cells"][10]["planned"], 5001);
    assert!(r["cells"][11]["planned"].is_null());
}

#[test]
fn move_rejects_wrong_scope_and_undo_never_overwrites_changed_inheritance() {
    let mut c = seed();
    default90(&mut c);
    let move_preview = call(&mut c, 0, preview()).unwrap();
    let approved = edit(
        NOV,
        json!({"operation":"move","review":move_preview["review"]}),
    );
    assert!(call(&mut c, 1, approved.clone()).is_err());
    assert!(call(&mut c, 1, json!({"type":"budget_history"})).is_err());
    call(&mut c, 0, approved).unwrap();
    let h = history(&mut c);
    for part in h["edits"][0]["changes"].as_array().unwrap() {
        assert_eq!(part["inherited"], 9000);
        assert!(part["before"].is_null());
    }
    let reverse = undo(&mut c);
    assert!(call(&mut c, 1, reverse.clone()).is_err());
    // Simulate an older v4 client with no knowledge of the journal.
    c.execute(
        "UPDATE budget_rules SET amount=8000 WHERE period='' AND category=?1",
        [CAT],
    )
    .unwrap();
    assert!(call(&mut c, 0, reverse).is_err());
    let current = year(&mut c);
    assert_eq!(row(&current, CAT)["cells"][10]["planned"], 4500);
    assert_eq!(row(&current, CAT)["cells"][11]["planned"], 13500);
    assert_eq!(history(&mut c), h);
}
#[test]
fn leap_day_distinguishes_partial_cutoff_from_full_coverage() {
    let mut c = seed();
    for id in 1..=2 {
        c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2026-01-01','2028-02-15',0,0)",[id]).unwrap();
    }
    let read = |as_of| json!({"type":"budget_year","year":2028,"as_of":as_of});
    let y = call(&mut c, 0, read("2028-02-15")).unwrap();
    assert_eq!(y["sheet"]["months"][1]["actual_status"], "to_date");
    assert_eq!(y["sheet"]["totals"]["expenses"]["actual"], 0);
    let y = call(&mut c, 0, read("2028-02-29")).unwrap();
    assert_eq!(y["sheet"]["months"][1]["actual_status"], "partial");
    dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2028-02-29","payee":"Leap day","category":CAT,"amount":"-0.01"})).unwrap();
    let y = call(&mut c, 0, read("2028-12-31")).unwrap();
    let feb = &y["sheet"]["months"][1];
    assert_eq!(feb["through"], "2028-02-29");
    assert_eq!(feb["totals"]["expenses"]["actual"], 1);
    assert!(y["sheet"]["months"][2]["totals"]["expenses"]["actual"].is_null());
}
#[test]
fn coverage_requires_actual_intervals_and_respects_account_openings() {
    let mut c = seed();
    default90(&mut c);
    // Defensive fixture for an old file with a gap. A closing date alone
    // cannot cover January, or a missing day within February.
    c.execute_batch(
        "INSERT INTO statements(account_id,start,end,opening,closing) VALUES
         (1,'2027-02-01','2027-02-10',0,0),(1,'2027-02-12','2027-02-28',0,0),
         (2,'2027-02-01','2027-03-31',0,0),(1,'2027-03-01','2027-03-12',0,0),
         (1,'2027-03-13','2027-03-31',0,0);",
    )
    .unwrap();
    let sheet = year(&mut c);
    assert_eq!(sheet["months"][0]["actual_status"], "missing");
    assert!(row(&sheet, CAT)["cells"][0]["actual"].is_null());
    assert_eq!(sheet["months"][1]["actual_status"], "partial");
    assert_eq!(sheet["months"][2]["actual_status"], "covered");
    assert_eq!(row(&sheet, CAT)["cells"][2]["actual"], 0);
    let third = account(&c, "Fictional new account", "Savings", "2027-03-07", 0).unwrap();
    c.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2027-03-07','2027-03-31',0,0)",[third]).unwrap();
    assert_eq!(year(&mut c)["months"][2]["actual_status"], "partial");
}

#[test]
fn annual_read_is_safe_on_legacy_schema_and_rejects_overflow() {
    let mut c = seed();
    c.execute("INSERT INTO budgets VALUES('2027-11-01',?1,9000)", [CAT])
        .unwrap();
    c.execute_batch("PRAGMA query_only=ON;").unwrap();
    assert_eq!(row(&year(&mut c), CAT)["totals"]["planned"], 9000);
    assert_eq!(history(&mut c)["revision"], 0);
    assert!(
        !c.query_row(
            "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE name='budget_edits')",
            [],
            |r| r.get::<_, bool>(0)
        )
        .unwrap()
    );
    c.execute_batch("PRAGMA query_only=OFF;").unwrap();
    c.execute(
        "INSERT INTO budgets VALUES('2027-12-01',?1,?2)",
        rusqlite::params![CAT, i64::MAX],
    )
    .unwrap();
    assert!(call(&mut c, 0, query()).is_err());
    let mut p = preview();
    p["amount"] = json!("0.01");
    assert!(call(&mut c, 0, p).is_err());
}
#[test]
fn exact_cents_move_covers_income_and_expense_with_the_same_name() {
    let mut c = seed();
    default90(&mut c);
    let mut n = baseline(CAT, "monthly_default", None, Some("10.01"));
    n["flow"] = json!("Income");
    call(&mut c, 0, edit(NOV, n)).unwrap();
    let mut p = preview();
    p["flow"] = json!("Income");
    p["amount"] = json!("10.01");
    let v = call(&mut c, 0, p).unwrap();
    let move_action = edit(NOV, json!({"operation":"move","review":v["review"]}));
    call(&mut c, 0, move_action).unwrap();
    let y = year(&mut c);
    assert_eq!(y["months"][10]["totals"]["income"]["planned"], 0);
    assert_eq!(y["months"][11]["totals"]["income"]["planned"], 2002);
    assert_eq!(y["totals"]["income"]["planned"], 12012);
    assert_eq!(y["totals"]["expenses"]["planned"], 108000);
    assert_eq!(row(&y, CAT)["cells"][11]["planned"], 9000);
    assert_eq!(y["totals"]["surplus"]["planned"], -95988);
}

fn subtotal<'a>(sheet: &'a Value, category: &str, flow: &str) -> &'a Value {
    sheet["groups"]
        .as_array()
        .unwrap()
        .iter()
        .find(|g| g["category"] == category && g["flow"] == flow)
        .unwrap()
}

#[test]
fn annual_home_subtotal_follows_moves_and_undo_without_moving_cash() {
    let mut c = seed();
    c.execute("INSERT INTO planned(account_id,date,name,cents,category) VALUES(1,'2027-12-18','Sample services',-9000,?1)",[CAT]).unwrap();
    for (name, n) in [(CAT, "90"), ("Home / Power", "45"), ("Home / Fees", "10")] {
        call(
            &mut c,
            0,
            edit(NOV, baseline(name, "monthly_default", None, Some(n))),
        )
        .unwrap();
    }
    let before = year(&mut c);
    let scheduled = month(&mut c, DEC, 0)["upcoming"].clone();
    let home = subtotal(&before, "Home", "Expense");
    assert_eq!(home["totals"]["planned"], 174000);
    assert_eq!(home["cells"][10]["planned"], 14500);
    let p = call(&mut c, 0, preview()).unwrap();
    call(
        &mut c,
        0,
        edit(NOV, json!({"operation":"move","review":p["review"]})),
    )
    .unwrap();
    let moved = year(&mut c);
    let home = subtotal(&moved, "Home", "Expense");
    assert_eq!(home["cells"][10]["planned"], 10000);
    assert_eq!(home["cells"][11]["planned"], 19000);
    assert_eq!(home["totals"]["planned"], 174000);
    assert_eq!(moved["totals"]["expenses"]["planned"], 174000);
    assert_eq!(moved["rows"].as_array().unwrap().len(), 3);
    assert_eq!(month(&mut c, DEC, 0)["upcoming"], scheduled);
    let reverse = undo(&mut c);
    call(&mut c, 0, reverse).unwrap();
    assert_eq!(year(&mut c)["groups"], before["groups"]);
    assert_eq!(month(&mut c, DEC, 0)["upcoming"], scheduled);
}

#[test]
fn annual_groups_keep_same_name_flows_caps_coverage_and_direct_postings_separate() {
    let mut c = seed();
    call(
        &mut c,
        0,
        edit(NOV, baseline("Home", "monthly_default", None, Some("10"))),
    )
    .unwrap();
    let mut limit = baseline("Home / Power", "this_month", None, Some("80"));
    limit["kind"] = json!("group_cap");
    call(&mut c, 0, edit(NOV, limit)).unwrap();
    for (name, amount) in [
        ("Home / Power / Gas", "-1.23"),
        ("Home / Rent", "25"),
        ("Home", "-5"),
    ] {
        dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-11-02","category":name,"payee":"Sample","amount":amount})).unwrap();
    }
    let y = year(&mut c);
    let home = subtotal(&y, "Home", "Expense");
    assert_eq!(home["cells"][10]["posting_ids"], json!([1, 3]));
    assert_eq!(home["cells"][10]["actual"], 623);
    assert_eq!(home["cells"][10]["planned"], 9000);
    assert_eq!(home["cells"][11]["planned"], 1000);
    assert!(home["cells"][11]["actual"].is_null());
    assert_eq!(home["totals"]["planned"], 20000);
    assert_eq!(y["totals"]["expenses"]["planned"], 20000);
    let power = subtotal(&y, "Home / Power", "Expense");
    assert_eq!(power["cells"][10]["target_source"], "cap");
    assert!(power["cells"][11]["planned"].is_null());
    let income = subtotal(&y, "Home", "Income");
    assert_eq!(income["cells"][10]["actual"], 2500);
    assert!(income["totals"]["planned"].is_null());
}
