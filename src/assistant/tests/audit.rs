use super::{call, db};
use crate::dispatch;
use rusqlite::{Connection, OpenFlags};
use serde_json::{Value, json};

fn fixture() -> Connection {
    let mut c = db(":memory:").unwrap();
    for name in ["Checking", "Savings"] {
        dispatch(
            &mut c,
            json!({"command":"new_account","name":name,"kind":"Everyday",
            "date":"2026-12-01","amount":"2000"}),
        )
        .unwrap();
    }
    dispatch(&mut c,json!({"command":"save_bill","id":1,"name":"Insurance","start":"2026-12-19",
        "end":"","source":"once","bill_id":0,"frequency":"monthly","category":"Insurance","amount":"-300"})).unwrap();
    c
}

fn checkpoint(c: &mut Connection) -> Value {
    let v = call(c, 0, json!({"type":"ledger_check"})).unwrap();
    assert_eq!(v["check"]["integrity"], "ok");
    assert_eq!(v["check"]["foreign_keys"], "ok");
    v["check"]["checkpoint"].clone()
}

fn add(c: &mut Connection, account: i64, name: &str) -> Value {
    let draft = call(
        c,
        account,
        json!({"type":"draft_transaction","date":"2026-12-19",
        "payee":name,"amount":"-300","category":"Insurance","memo":"Manual test"}),
    )
    .unwrap();
    let commit = json!({"type":"commit","rows":[0],"approve":true,"token":draft["token"]});
    let result = call(c, account, commit.clone()).unwrap();
    assert_eq!(result, call(c, account, commit).unwrap());
    json!({"id":result["entry_ids"][0],"date":"2026-12-19","cents":-30000,"payee":name,
        "category":"Insurance","memo":"Manual test"})
}

#[test]
fn audits_and_catalog_are_read_only_and_household_scoped() {
    let mut c = fixture();
    let count = c.total_changes();
    for kind in ["ledger_check", "categories"] {
        let req = json!({"type":kind});
        assert!(call(&mut c, 1, req.clone()).is_err());
        assert!(call(&mut c, 0, json!({"type":kind,"sql":"SELECT 1"})).is_err());
        let a: super::Action = serde_json::from_value(req).unwrap();
        assert_eq!(a.access_mode(), OpenFlags::SQLITE_OPEN_READ_ONLY);
    }
    let cap = call(&mut c, 0, json!({"type":"capabilities"})).unwrap();
    let reads = cap["actions"]["file_reads"].as_array().unwrap();
    for kind in ["ledger_check", "categories", "verify_register_update"] {
        assert!(reads.contains(&json!(kind)));
    }
    let before = checkpoint(&mut c);
    let catalog = call(&mut c, 0, json!({"type":"categories"})).unwrap();
    assert_eq!(catalog["catalog"], crate::categories::catalog(&c).unwrap());
    assert_eq!(before, checkpoint(&mut c));
    assert_eq!(count, c.total_changes());
    assert!(!before.to_string().contains("Insurance"));
}

#[test]
fn exact_update_and_occurrence_can_be_proved_without_draft_tokens() {
    let mut c = fixture();
    add(&mut c, 2, "Old posting");
    let before = checkpoint(&mut c);
    let mut addition = add(&mut c, 1, "Insurance");
    let view = call(&mut c, 1, json!({"type":"bill_check","as_of":"2026-12-19"})).unwrap();
    let key = &view["check"]["open"][0]["key"];
    let check=call(&mut c,1,json!({"type":"update_bill_check","as_of":"2026-12-19","stamp":view["check"]["stamp"],
        "approve":true,"decision":{"kind":"confirm","entry_id":addition["id"],"key":key,"accept_change":false}})).unwrap();
    assert_eq!(check["check"]["cash_after_bills"], 170000);
    let verification = |entry: &Value| json!({"type":"verify_register_update","before":before,"target_account":1,"additions":[entry]});
    assert!(call(&mut c, 0, verification(&addition)).is_err());
    addition["bill"] = key.clone();
    let request = verification(&addition);
    assert!(call(&mut c, 1, request.clone()).is_err());
    assert_eq!(
        serde_json::from_value::<super::Action>(request.clone())
            .unwrap()
            .access_mode(),
        OpenFlags::SQLITE_OPEN_READ_ONLY
    );
    let after = checkpoint(&mut c);
    let response = call(&mut c, 0, request.clone()).unwrap();
    assert_eq!(response["verification"]["confirmed_bills"], 1);
    assert_eq!(response["verification"]["verified"], true);
    assert_eq!(after, checkpoint(&mut c));
    for (field, value) in [
        ("id", json!(1)),
        ("cents", json!(-29999)),
        ("memo", json!("unexpected")),
        ("category", json!("Other")),
    ] {
        let mut bad = addition.clone();
        bad[field] = value;
        assert!(call(&mut c, 0, verification(&bad)).is_err());
    }
    addition["bill"]["date"] = json!("2027-01-19");
    assert!(call(&mut c, 0, verification(&addition)).is_err());
    c.execute(
        "UPDATE entries SET memo='old posting changed' WHERE account_id=2",
        [],
    )
    .unwrap();
    assert!(call(&mut c, 0, request).is_err());
}

#[test]
fn checks_whole_file_and_rejects_extra_changes_even_at_same_balance() {
    let mut c = fixture();
    c.execute_batch("CREATE TABLE extension(a,b); INSERT INTO extension VALUES(NULL, x'00');")
        .unwrap();
    let before = checkpoint(&mut c);
    let a = add(&mut c, 1, "Insurance");
    let verification =
        json!({"type":"verify_register_update","before":before,"target_account":1,"additions":[a]});
    assert!(call(&mut c, 0, verification.clone()).is_ok());
    let mut dup = verification.clone();
    dup["additions"] = json!([a, a]);
    assert!(call(&mut c, 0, dup).is_err());
    c.execute("UPDATE extension SET a=''", []).unwrap();
    assert!(call(&mut c, 0, verification.clone()).is_err());
    c.execute("UPDATE extension SET a=NULL", []).unwrap();
    assert!(call(&mut c, 0, verification.clone()).is_ok());
    c.execute("UPDATE schedules SET cents=-30100", []).unwrap();
    assert!(call(&mut c, 0, verification.clone()).is_err());
    c.execute("UPDATE schedules SET cents=-30000", []).unwrap();
    assert!(call(&mut c, 0, verification.clone()).is_ok());
    add(&mut c, 2, "Other");
    assert!(call(&mut c, 0, verification).is_err());
}

#[test]
fn missing_schema_and_dangling_links_fail_closed() {
    let mut c = fixture();
    c.execute_batch("PRAGMA foreign_keys=OFF; INSERT INTO account_revisions VALUES(999,1);")
        .unwrap();
    assert!(call(&mut c, 0, json!({"type":"ledger_check"})).is_err());
    c.execute_batch(
        "DELETE FROM account_revisions WHERE account_id=999; DROP TRIGGER posting_update;",
    )
    .unwrap();
    assert!(call(&mut c, 0, json!({"type":"ledger_check"})).is_err());
}
