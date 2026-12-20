use super::*;
mod audit;
mod everyday;
mod bank;
mod bill_check;
mod intelligent;
mod import_review;
mod merchant;
mod drop;
mod budget_check;
mod year_review;
mod compare_budgets;
mod starter;
mod institutions;
mod overview;
mod budget_year;
mod category_year;
mod calendar_range;
mod projected_pay;
mod forecast_history;
mod mix;
mod savings_goal;
mod reserves;
mod register_filters;
mod renewals;
mod valuation;
mod assets;
mod weekly_review;
mod what_if;
use crate::{db, demo};
use serde_json::{Value, json};
fn call(c: &mut Connection, id: i64, action: Value) -> Result<Value> {
    Ok(serde_json::to_value(execute(
        c,
        serde_json::from_value(json!({"version":1,"account_id":id,"action":action}))?,
    )?)?)
}
#[test]
fn receipt_first_and_bank_first_preserve_review_and_provenance() {
    let mut c = db(":memory:").unwrap();
    demo(&mut c).unwrap();
    let mut prepare = json!({"type":"draft_receipt","reviewed":{"date":"2027-01-08","payee":"Fictional market","total":"4.60","currency":"USD","category":"Food","paid":true}});
    assert!(call(&mut c, 1, prepare.clone()).is_err());
    prepare["reviewed"]["currency"] = json!("NZD");
    prepare["reviewed"]["paid"] = json!(false);
    assert!(call(&mut c, 1, prepare.clone()).is_err());
    prepare["reviewed"]["paid"] = json!(true);
    let token = call(&mut c, 1, prepare.clone()).unwrap()["token"].clone();
    let approve = json!({"type":"commit","token":token,"approve":true,"rows":[0]});
    let id = call(&mut c, 1, approve.clone()).unwrap()["entry_ids"][0].clone();
    call(&mut c, 1, approve).unwrap();
    assert!(call(&mut c, 1, prepare).is_err());
    let bank=call(&mut c,1,json!({"type":"draft_import","format":"csv","text":"Date,Unique Id,Payee,Amount\n2027-01-10,ref1,Other bank description,-4.60"})).unwrap();
    assert_eq!(bank["rows"][0]["status"], "possible_duplicate");
    let attach = json!({"type":"attach_evidence","entry_id":id,"text":"Fictional invoice 105","approve":true});
    assert!(call(&mut c, 2, attach.clone()).is_err());
    let once = call(&mut c, 1, attach.clone()).unwrap();
    assert_eq!(once, call(&mut c, 1, attach).unwrap());
    let docs = call(&mut c, 1, json!({"type":"read_evidence","entry_id":id})).unwrap();
    assert_eq!(docs["documents"].as_array().unwrap().len(), 1);
    assert_eq!(crate::register(&c, 1).unwrap()["balance"], 199540);
}
#[test]
fn household_plan_overrides_are_month_scoped_versioned_and_do_not_move_cash() {
    let mut c = db(":memory:").unwrap();
    let a = crate::account(&c, "Everyday", "Everyday", "2027-01-01", 100000).unwrap();
    let b = crate::account(&c, "Cash", "Cash", "2027-01-01", 30000).unwrap();
    let month = "2027-01-01";
    let save = |category: &str, amount: &str| json!({"command":"save_budget","month":month,"flow":"Expense","category":category,"amount":amount});
    crate::dispatch(&mut c, save("Food", "250")).unwrap();
    crate::dispatch(&mut c,json!({"command":"add_entry","id":b,"date":"2027-01-03","payee":"Fictional shop","amount":"-45","category":"Food"})).unwrap();
    let read = |id: i64| json!({"type":"budget_plan_view","plan_id":id,"month":month,"as_of":"2027-01-05","buffer":"100"});
    let edit =
        |op: Value| json!({"type":"edit_budget_plan","month":month,"approve":true,"edit":op});
    let row = |v: &Value| {
        v["workspace"]["rows"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["category"] == "Food")
            .unwrap()
            .clone()
    };
    let create = edit(json!({"operation":"create","name":"School holidays"}));
    let mut denied = create.clone();
    denied["approve"] = json!(false);
    assert!(call(&mut c, 0, denied).is_err());
    let id = call(&mut c, 0, create.clone()).unwrap()["plan"]["id"]
        .as_i64()
        .unwrap();
    assert!(call(&mut c, 0, create.clone()).is_err());
    let baseline = call(&mut c, a, read(0)).unwrap();
    let target = edit(
        json!({"operation":"target","id":id,"revision":1,"category":"Food","flow":"Expense","amount":"325.01"}),
    );
    let mut other_month = target.clone();
    other_month["month"] = json!("2027-02-01");
    assert!(call(&mut c, 0, other_month).is_err());
    call(&mut c, 0, target.clone()).unwrap();
    assert!(call(&mut c, 0, target).is_err());
    let effective = call(&mut c, a, read(id)).unwrap();
    assert_eq!(row(&effective)["planned"], 32501);
    assert_eq!(row(&effective)["actual"], 4500);
    assert_eq!(row(&effective)["remaining"], 28001);
    assert_eq!(row(&baseline)["planned"], 25000);
    assert_eq!(
        effective["workspace"]["baseline"],
        baseline["workspace"]["baseline"]
    );
    assert_eq!(row(&call(&mut c, b, read(id)).unwrap()), row(&effective));
    let mut feb = read(id);
    feb["month"] = json!("2027-02-01");
    assert!(call(&mut c, a, feb).is_err());
    crate::dispatch(&mut c, save("Food", "275")).unwrap();
    assert_eq!(row(&call(&mut c, a, read(id)).unwrap())["planned"], 32501);
    let missing =
        edit(json!({"operation":"target","id":id,"revision":2,"category":"Food","flow":"Expense"}));
    assert!(call(&mut c, 0, missing).is_err());
    call(&mut c,0,edit(json!({"operation":"target","id":id,"revision":2,"category":"Food","flow":"Expense","amount":null}))).unwrap();
    assert_eq!(row(&call(&mut c, a, read(id)).unwrap())["planned"], 27500);
    assert_eq!(crate::register(&c, b).unwrap()["balance"], 25500);
}
#[test]
fn spending_report_follows_scoped_splits_and_effective_baseline() {
    let mut c = db(":memory:").unwrap();
    let a = crate::account(&c, "Example cash", "Cash", "2026-12-01", 50000).unwrap();
    let b = crate::account(&c, "Example card", "Credit card", "2026-12-01", 0).unwrap();
    let book = "Leisure / Books";
    let mut id = Value::Null;
    for (acct, day, amount) in [
        (b, "2026-12-31", "-7"),
        (b, "2027-01-31", "-22.34"),
        (a, "2027-01-01", "-1"),
        (a, "2027-01-31", "80"),
        (b, "2027-02-01", "-6"),
    ] {
        let e=crate::dispatch(&mut c,json!({"command":"add_entry","id":acct,"date":day,"payee":"Fictional counter","category":book,"amount":amount})).unwrap();
        if amount == "-22.34" {
            id = e["id"].clone();
        }
    }
    crate::dispatch(&mut c,json!({"command":"save_split","id":b,"entry_id":id,"revision":0,"parts":[{"category":book,"amount":"12.34"},{"category":"Household / Supplies","amount":"10"}]})).unwrap();
    crate::dispatch(
        &mut c,
        json!({"command":"transfer","date":"2027-01-31","from":a,"to":b,"amount":"14"}),
    )
    .unwrap();
    let edit = |kind: &str, cat: &str, n: &str| json!({"type":"edit_budget_plan","month":"2027-01-01","approve":true,"edit":{"operation":"baseline","kind":kind,"category":cat,"flow":"Expense","period":"monthly_default","expected_cents":null,"amount":n}});
    call(&mut c, 0, edit("category", book, "40")).unwrap();
    call(&mut c, 0, edit("group_cap", "Leisure", "60")).unwrap();
    let query = |from: &str, through: &str, cat: Value| json!({"type":"spending_report","from":from,"through":through,"category":cat});
    let jan = query("2027-01-01", "2027-01-31", Value::Null);
    let r = &call(&mut c, 0, jan.clone()).unwrap()["report"];
    assert_eq!(r["spent"], 2334);
    assert_eq!(r["received"], 8000);
    assert_eq!(r["net"], 5666);
    assert_eq!(r["planned"], 6000);
    assert_eq!(r["unallocated"], 2000);
    assert_eq!(r["categories"][0]["category"], book);
    assert_eq!(r["categories"][0]["remaining"], 2666);
    assert_eq!(r["categories"][0]["postings"].as_array().unwrap().len(), 2);
    let filter = query("2027-01-31", "2027-01-31", json!("leisure / books"));
    let scoped = &call(&mut c, b, filter.clone()).unwrap()["report"];
    assert_eq!(scoped["spent"], 1234);
    assert_eq!(scoped["received"], 0);
    assert_eq!(scoped["net"], -1234);
    assert!(scoped["planned"].is_null());
    assert_eq!(scoped["account_id"], b);
    let p = &scoped["categories"][0]["postings"][0];
    assert_eq!(p["entry_id"], id);
    assert_eq!(p["cents"], -1234);
    assert_eq!(p["account_id"], b);
    assert_eq!(call(&mut c, a, filter).unwrap()["report"]["spent"], 0);
    let cross = call(&mut c, b, query("2027-01-31", "2027-02-01", json!(book))).unwrap();
    assert_eq!(cross["report"]["spent"], 1834);
    assert!(cross["report"]["baseline_month"].is_null());
    assert!(call(&mut c, 999, jan.clone()).is_err());
    assert!(call(&mut c, 0, query("2027-02-01", "2027-01-31", Value::Null)).is_err());
    let legacy = call(
        &mut c,
        0,
        json!({"type":"household_report","month":"2027-01-01","through":"2027-01-31"}),
    )
    .unwrap();
    assert_eq!(legacy["report"]["expense_plan"], r["planned"]);
    assert_eq!(legacy["report"]["received"], 8000);
    assert_eq!(legacy["report"]["net"], r["net"]);
    assert_eq!(legacy["report"]["spent"], r["spent"]);
    crate::dispatch(
        &mut c,
        json!({"command":"save_budget","month":"2027-01-01","category":book,"amount":"0"}),
    )
    .unwrap();
    let zero = &call(&mut c, 0, query("2027-01-01", "2027-01-31", json!(book))).unwrap()["report"];
    assert_eq!(zero["planned"], 0);
    assert_eq!(zero["categories"][0]["target_source"], "this_month");
}
#[test]
fn budget_caps_defaults_posting_evidence_and_month_boundaries() {
    let mut c = db(":memory:").unwrap();
    let a = crate::account(&c, "Fictional main", "Everyday", "2026-12-01", 100000).unwrap();
    let b = crate::account(&c, "Fictional cash", "Cash", "2026-12-01", 50000).unwrap();
    let jan = "2027-01-01";
    let cat = "Home / Food";
    for (day, n) in [
        ("2026-12-31", "-8"),
        ("2027-01-31", "-12.34"),
        ("2027-02-01", "-7"),
    ] {
        crate::dispatch(&mut c,json!({"command":"add_entry","id":b,"date":day,"amount":n,"category":cat,"payee":"Fictional grocer"})).unwrap();
    }
    crate::dispatch(
        &mut c,
        json!({"command":"transfer","from":a,"to":b,"date":"2027-01-31","amount":"15"}),
    )
    .unwrap();
    let actual_id: i64 = c
        .query_row("SELECT id FROM entries WHERE cents=-1234", [], |r| r.get(0))
        .unwrap();
    let base = |category: &str, kind: &str, period: &str, expected: Value, amount: Value| json!({"operation":"baseline","category":category,"kind":kind,"flow":"Expense","period":period,"expected_cents":expected,"amount":amount});
    let edit = |op: Value| json!({"type":"edit_budget_plan","approve":true,"month":jan,"edit":op});
    let query = |month: &str, cut: &str, plan: i64| json!({"type":"budget_plan_view","month":month,"as_of":cut,"buffer":"10","plan_id":plan,"detail":{"category":cat,"flow":"Expense"}});
    let row = |w: &Value| {
        w["workspace"]["rows"]
            .as_array()
            .unwrap()
            .iter()
            .find(|r| r["category"] == cat)
            .unwrap()
            .clone()
    };
    let setting = edit(base(
        cat,
        "category",
        "monthly_default",
        Value::Null,
        json!("40"),
    ));
    let mut refused = setting.clone();
    refused["approve"] = json!(false);
    assert!(call(&mut c, 0, refused).is_err());
    assert_eq!(
        row(&call(&mut c, a, query(jan, "2027-01-31", 0)).unwrap())["target_source"],
        "unset"
    );
    call(&mut c, 0, setting.clone()).unwrap();
    assert!(call(&mut c, 0, setting).is_err());
    for (name, kind, amount) in [
        ("Home / Services / Laundry", "category", "10"),
        ("Home / Services", "group_cap", "20"),
        ("Home", "group_cap", "75"),
    ] {
        call(
            &mut c,
            0,
            edit(base(
                name,
                kind,
                "monthly_default",
                Value::Null,
                json!(amount),
            )),
        )
        .unwrap();
    }
    let baseline = call(&mut c, a, query(jan, "2027-01-31", 0)).unwrap();
    let w = &baseline["workspace"];
    let r = row(&baseline);
    assert_eq!(
        (
            r["planned"].as_i64(),
            r["actual"].as_i64(),
            r["remaining"].as_i64()
        ),
        (Some(4000), Some(1234), Some(2766))
    );
    assert_eq!(r["posting_ids"], json!([actual_id]));
    assert_eq!(w["detail"]["postings"][0]["account_id"], b);
    assert_eq!(w["detail"]["postings"][0]["cents"], -1234);
    assert_eq!(w["provenance"]["scope"], "household");
    assert_eq!(w["allocation"]["unallocated"], 2500);
    assert_eq!(w["allocation"]["expense_plan"], 7500);
    let home = &w["allocation"]["groups"][0];
    assert_eq!(home["allocated"], 6000);
    assert_eq!(home["unallocated"], 1500);
    assert_eq!(home["actual"], 1234);
    assert_eq!(
        row(&call(&mut c, a, query(jan, "2027-01-30", 0)).unwrap())["posting_ids"],
        json!([])
    );
    let feb = row(&call(&mut c, a, query("2027-02-01", "2027-02-28", 0)).unwrap());
    assert_eq!(feb["planned"], 4000);
    assert_eq!(feb["actual"], 700);
    let plan = call(
        &mut c,
        0,
        edit(json!({"operation":"create","name":"Workshop"})),
    )
    .unwrap()["plan"]["id"]
        .as_i64()
        .unwrap();
    call(&mut c,0,edit(json!({"operation":"group_cap","id":plan,"revision":1,"category":"Home","expected_cents":null,"amount":"90"}))).unwrap();
    call(&mut c,0,edit(json!({"operation":"target","id":plan,"revision":2,"category":cat,"flow":"Expense","amount":"0"}))).unwrap();
    let alt = call(&mut c, b, query(jan, "2027-01-31", plan)).unwrap();
    assert_eq!(row(&alt)["target_source"], "scenario");
    assert_eq!(row(&alt)["remaining"], -1234);
    assert_eq!(alt["workspace"]["allocation"]["expense_plan"], 9000);
    assert_eq!(alt["workspace"]["detail"], w["detail"]);
    assert_eq!(
        call(&mut c, a, query(jan, "2027-01-31", 0)).unwrap(),
        baseline
    );
    call(
        &mut c,
        0,
        edit(base(cat, "category", "this_month", Value::Null, json!("0"))),
    )
    .unwrap();
    let zero = row(&call(&mut c, a, query(jan, "2027-01-31", 0)).unwrap());
    assert_eq!(zero["planned"], 0);
    assert_eq!(zero["target_source"], "this_month");
    call(
        &mut c,
        0,
        edit(base(cat, "category", "this_month", json!(0), Value::Null)),
    )
    .unwrap();
    assert_eq!(
        row(&call(&mut c, a, query(jan, "2027-01-31", 0)).unwrap()),
        r
    );
    let mut missing = base(cat, "category", "monthly_default", json!(4000), Value::Null);
    missing.as_object_mut().unwrap().remove("amount");
    assert!(call(&mut c, 0, edit(missing)).is_err());
    call(
        &mut c,
        0,
        edit(base(
            cat,
            "category",
            "monthly_default",
            json!(4000),
            Value::Null,
        )),
    )
    .unwrap();
    assert_eq!(
        row(&call(&mut c, a, query(jan, "2027-01-31", 0)).unwrap())["target_source"],
        "unset"
    );
}
#[test]
fn statement_batches_keep_review_and_dated_reconciliation_independent() {
    let mut c = db(":memory:").unwrap();
    let account = crate::account(&c, "Example cash", "Everyday", "2027-01-01", 10000).unwrap();
    let other = crate::account(&c, "Example reserve", "Savings", "2027-01-01", 0).unwrap();
    let preview = json!({"type":"draft_import","source_name":"C:\\Fiction\\January.csv","format":"csv","text":"Date,Unique Id,Payee,Amount\n2027-01-02,a,Shop,-5\n2027-01-03,b,Rebate,2"});
    let draft = call(&mut c, account, preview.clone()).unwrap();
    let mut save = json!({"type":"commit","token":draft["token"],"rows":[0,1],"approve":true,"categories":{"1":"Transfer"}});
    assert!(call(&mut c, account, save.clone()).is_err());
    let inbox = json!({"type":"statement_inbox"});
    assert_eq!(
        call(&mut c, account, inbox.clone()).unwrap()["inbox"]["batches"],
        json!([])
    );
    save["categories"] = json!({"0":"Groceries"});
    let result = call(&mut c, account, save.clone()).unwrap();
    assert_eq!(call(&mut c, account, save.clone()).unwrap(), result);
    save["categories"] = json!({"0":"Other"});
    assert!(call(&mut c, account, save).is_err());
    let data = call(&mut c, account, inbox.clone()).unwrap();
    let batches = data["inbox"]["batches"].as_array().unwrap();
    assert_eq!(batches.len(), 1);
    let batch = &batches[0];
    assert_eq!(batch["source"], "January.csv");
    assert_eq!(batch["pending"], 2);
    assert!(data["inbox"]["bank"].is_null());
    let detail = json!({"type":"statement_batch","batch_id":batch["id"]});
    assert!(call(&mut c, other, detail.clone()).is_err());
    let details = call(&mut c, account, detail.clone()).unwrap();
    let row = &details["batch"]["rows"][0];
    assert_eq!(row["original"]["category"], "Uncategorised");
    assert_eq!(row["category"], "Groceries");
    let ids = &result["entry_ids"];
    let mut close = json!({"type":"draft_reconciliation","start":"2027-01-01","end":"2027-01-31","opening":"100","closing":"98","cleared":ids});
    assert!(call(&mut c, account, close.clone()).is_err());
    close["closing"] = json!("97");
    assert!(call(&mut c, account, close.clone()).unwrap_err().to_string().contains("Review selected"));
    let after = call(&mut c, account, inbox.clone()).unwrap();
    let b = &after["inbox"]["batches"][0];
    assert_eq!(b["pending"], 2);
    assert_eq!(b["cleared"], 0);
    assert!(after["inbox"]["last_reconciliation"].is_null());
    let review = json!({"type":"query","start":"2027-01-01","end":"2027-01-31","status":"review"});
    let outlook = json!({"type":"outlook","month":"2027-01-01","as_of":"2027-01-31","buffer":"0"});
    let flagged = call(&mut c, account, review.clone()).unwrap();
    assert_eq!(flagged["rows"].as_array().unwrap().len(), 2);
    assert_eq!(flagged["rows"][0]["status"], "review");
    assert_eq!(flagged["rows"][0]["needs_review"], true);
    assert_eq!(
        crate::register(&c, account).unwrap()["rows"][1]["NeedsReview"],
        true
    );
    let before = call(&mut c, account, outlook.clone()).unwrap();
    assert_eq!(before["outlook"]["unreviewed"], 2);
    assert_eq!(before["outlook"]["unclassified"], 1);
    assert_eq!(
        call(&mut c, other, outlook.clone()).unwrap()["outlook"]["unreviewed"],
        0
    );
    let mut accept = json!({"type":"review_statement_rows","batch_id":batch["id"],"entry_ids":[ids[0]],"revision":details["batch"]["revision"],"approve":false});
    assert!(call(&mut c, account, accept.clone()).is_err());
    accept["approve"] = json!(true);
    assert!(call(&mut c, other, accept.clone()).is_err());
    call(&mut c, account, accept.clone()).unwrap();
    call(&mut c, account, accept).unwrap();
    let remaining = call(&mut c, account, review).unwrap();
    assert_eq!(remaining["rows"].as_array().unwrap().len(), 1);
    assert_eq!(remaining["rows"][0]["id"], ids[1]);
    assert_eq!(
        call(&mut c, account, outlook).unwrap()["outlook"]["unreviewed"],
        1
    );
    assert_eq!(
        crate::register(&c, account).unwrap()["rows"][1]["NeedsReview"],
        false
    );
    let again = call(&mut c, account, preview).unwrap();
    assert_eq!(again["rows"][0]["status"], "duplicate");
    assert!(call(&mut c,account,json!({"type":"commit","token":again["token"],"rows":[0],"approve":true,"confirm_duplicates":true})).is_err());
    let end = call(&mut c, account, inbox).unwrap();
    assert_eq!(end["inbox"]["pending"], 1);
    assert!(call(&mut c,account,close.clone()).is_err());
    call(&mut c,account,json!({"type":"review_statement_rows","batch_id":batch["id"],"entry_ids":[ids[1]],"revision":details["batch"]["revision"],"approve":true})).unwrap();
    let prepared=call(&mut c,account,close).unwrap();
    let finish=json!({"type":"commit","token":prepared["token"],"rows":[0],"approve":true});
    call(&mut c,account,finish.clone()).unwrap();
    call(&mut c,account,finish).unwrap();
    let final_state=call(&mut c,account,json!({"type":"statement_inbox"})).unwrap();
    assert_eq!(final_state["inbox"]["last_reconciliation"]["cents"],9700);
    assert_eq!(final_state["inbox"]["batches"][0]["cleared"],2);
    assert_eq!(end["inbox"]["batches"].as_array().unwrap().len(), 1);
}

#[test]
fn assistant_drafts_are_bound_to_selection_revision_and_account() {
    let mut c = db(":memory:").unwrap();
    demo(&mut c).unwrap();
    let action = json!({"type":"draft_transaction","date":"2027-01-04","payee":"Synthetic","amount":"-12.34","category":"Other"});
    let mut invalid = action.clone();
    invalid["amount"] = json!("0.00");
    assert!(call(&mut c, 1, invalid).is_err());
    let draft = call(&mut c, 1, action.clone()).unwrap();
    let other = call(&mut c, 1, action).unwrap();
    let mut approve = json!({"type":"commit","approve":false,"token":draft["token"],"rows":[0]});
    assert!(call(&mut c, 1, approve.clone()).is_err());
    approve["approve"] = json!(true);
    assert!(call(&mut c, 2, approve.clone()).is_err());
    let posted = call(&mut c, 1, approve.clone()).unwrap();
    assert_eq!(call(&mut c, 1, approve.clone()).unwrap(), posted);
    approve["token"] = other["token"].clone();
    assert!(call(&mut c, 1, approve).is_err());
    let q = call(
        &mut c,
        1,
        json!({"type":"query","start":"2027-01-01","end":"2027-01-31"}),
    )
    .unwrap();
    assert_eq!(q["rows"].as_array().unwrap().len(), 1);
    assert_eq!(q["closing_cents"], 198766);
}
