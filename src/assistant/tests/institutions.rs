use super::*;
use crate::{account, dispatch, position};

fn seed() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Bridge Bank Everyday", "Everyday", "2027-01-01", 120000).unwrap();
    account(&c, "Fictional joint", "Savings", "2027-01-01", 50000).unwrap();
    c
}
fn proposal(c: &mut Connection, id: i64, label: &str) -> Value {
    let p = call(
        c,
        id,
        json!({"type":"preview_institution","institution":label}),
    )
    .unwrap();
    json!({"type":"save_institution","reviewed":p["review"],"approve":true})
}
fn details(c: &mut Connection, id: i64) -> Value {
    call(c, id, json!({"type":"account_institution"})).unwrap()["details"].clone()
}

#[test]
fn intentional_label_only_scope_approval_and_stale_clear() {
    let mut c = seed();
    let first = details(&mut c, 1);
    assert!(first["institution"].is_null());
    assert_eq!(first["revision"], 0);
    assert!(call(&mut c, 0, json!({"type":"account_institution"})).is_err());
    assert!(call(&mut c, 1, json!({"type":"accounts","through":"2027-02-01"})).is_err());
    let request = proposal(&mut c, 1, "  Bridge Bank ");
    assert_eq!(request["reviewed"]["proposed"], "Bridge Bank");
    let mut reject = request.clone();
    reject["approve"] = json!(false);
    assert!(call(&mut c, 1, reject).is_err());
    assert!(call(&mut c, 2, request.clone()).is_err());
    let mut absent = request.clone();
    absent["reviewed"]
        .as_object_mut()
        .unwrap()
        .remove("proposed");
    assert!(call(&mut c, 1, absent).is_err());
    assert!(!c.table_exists(None, "account_institutions").unwrap());
    call(&mut c, 1, request.clone()).unwrap();
    assert!(call(&mut c, 1, request.clone()).is_err());
    assert_eq!(details(&mut c, 1)["institution"], "Bridge Bank");
    let other = details(&mut c, 2);
    assert!(other["institution"].is_null());
    assert!(!other.to_string().contains("Bridge Bank"));
    let move_it = proposal(&mut c, 1, "Leaf Savings");
    let clear = proposal(&mut c, 1, " ");
    call(&mut c, 1, clear).unwrap();
    assert!(call(&mut c, 1, move_it).is_err());
    assert!(call(&mut c, 1, request).is_err());
    assert_eq!(details(&mut c, 1)["revision"], 2);
    assert!(details(&mut c, 1)["institution"].is_null());
}

#[test]
fn atomic_setup_validation_and_no_implicit_assignment() {
    let mut c = seed();
    let mut setup = json!({"command":"setup_account","name":"Fictional portfolio","kind":"Investment","amount":"120.45","date":"2027-03-01","entries":[],"institution":"Summit Funds","closing":"120.46"});
    assert!(dispatch(&mut c, setup.clone()).is_err());
    assert!(!c.table_exists(None, "account_institutions").unwrap());
    setup["closing"] = json!("120.45");
    let id = dispatch(&mut c, setup).unwrap()["id"].as_i64().unwrap();
    assert_eq!(details(&mut c, id)["institution"], "Summit Funds");
    for bad in [json!(false), json!("two\nlines"), json!("e".repeat(81))] {
        assert!(dispatch(&mut c,json!({"command":"new_account","name":"Test","kind":"Cash","date":"2027-03-01","amount":"15","institution":bad})).is_err());
    }
    assert_eq!(crate::accounts(&c).unwrap().as_array().unwrap().len(), 3);
    let id=dispatch(&mut c,json!({"command":"new_account","name":"Test","kind":"Cash","date":"2027-03-01","amount":"15","institution":""})).unwrap()["id"].as_i64().unwrap();
    assert!(details(&mut c, id)["institution"].is_null());
}

#[test]
fn grouping_is_metadata_only_in_both_local_views() {
    let mut c = seed();
    dispatch(
        &mut c,
        json!({"command":"transfer","from":1,"to":2,"date":"2027-01-03","amount":"20.53"}),
    )
    .unwrap();
    let pos = position::balances(&c, "2027-01-31").unwrap();
    let reg = crate::register(&c, 1).unwrap();
    let old_revision = revision(&c, 1).unwrap();
    for id in [1, 2] {
        let req = proposal(&mut c, id, "Bridge Bank");
        call(&mut c, id, req).unwrap();
    }
    let snapshot = call(&mut c, 0, json!({"type":"accounts","through":"2027-01-31"})).unwrap();
    let rows = dispatch(&mut c, json!({"command":"accounts"})).unwrap();
    assert_eq!(rows[0]["Balance"], 117947);
    assert_eq!(rows[1]["Balance"], 52053);
    for item in snapshot["position"]["balances"].as_array().unwrap() {
        assert_eq!(item["institution"], "Bridge Bank");
        let row = &rows[item["id"].as_u64().unwrap() as usize - 1];
        assert_eq!(row["institution"], item["institution"]);
        assert_eq!(row["Balance"], item["balance"]);
    }
    assert_eq!(pos, position::balances(&c, "2027-01-31").unwrap());
    assert_eq!(reg, crate::register(&c, 1).unwrap());
    assert_eq!(old_revision, revision(&c, 1).unwrap());
}
