use super::call;
use crate::{account, db, dispatch, register};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

fn data() -> Connection {
    let c = db(":memory:").unwrap();
    account(&c, "Fictional daily", "Everyday", "2027-01-01", 100000).unwrap();
    account(&c, "Fictional reserve", "Savings", "2027-01-01", 30000).unwrap();
    c
}

fn post(c: &Connection, account: i64, date: &str, payee: &str, memo: &str) -> i64 {
    c.execute("INSERT INTO entries(account_id,date,payee,cents,category,kind,memo) VALUES(?1,?2,?3,-101,'Other','manual',?4)",params![account,date,payee,memo]).unwrap();
    c.last_insert_rowid()
}

fn ids(answer: &Value) -> Vec<i64> {
    answer["rows"]
        .as_array()
        .unwrap()
        .iter()
        .map(|v| v["id"].as_i64().unwrap())
        .collect()
}

#[test]
fn exact_payee_is_account_scoped_and_intersects_other_filters() {
    let mut c = data();
    let a = post(&c, 1, "2027-01-03", "Kōwhai & Co", "lunch");
    let b = post(&c, 1, "2027-01-04", "Kōwhai & Co West", "lunch");
    let d = post(&c, 1, "2027-01-05", "Other", "Kōwhai & Co");
    let e = post(&c, 1, "2027-01-06", "KŌWHAI & CO", "Lunch order");
    let f = post(&c, 2, "2027-01-04", "Kōwhai & Co", "lunch");
    dispatch(
        &mut c,
        json!({"command":"save_split","id":1,"entry_id":e,"revision":0,
        "parts":[{"category":"Meals","amount":"0.99"},{"category":"Other","amount":"0.02"}]}),
    )
    .unwrap();
    let before = register(&c, 1).unwrap();
    assert_eq!(before["rows"][1]["PayeeKey"], "kōwhai & co");
    assert_eq!(before["rows"][1]["PayeeKey"], before["rows"][4]["PayeeKey"]);
    let mut q =
        json!({"type":"query","start":"2027-01-03","end":"2027-01-06","search":"KŌWHAI & CO"});
    assert_eq!(ids(&call(&mut c, 1, q.clone()).unwrap()), [a, b, d, e]);
    q["search"] = json!("");
    q["payee"] = json!("  kōwhai & co ");
    let matched = call(&mut c, 1, q.clone()).unwrap();
    assert_eq!(ids(&matched), [a, e]);
    assert_eq!(matched["closing_cents"], 99596);
    assert_eq!(ids(&call(&mut c, 2, q.clone()).unwrap()), [f]);
    q["category"] = json!("Meals");
    q["search"] = json!("ORDER");
    q["status"] = json!("outstanding");
    assert_eq!(ids(&call(&mut c, 1, q.clone()).unwrap()), [e]);
    q["end"] = json!("2027-01-05");
    assert!(ids(&call(&mut c, 1, q.clone()).unwrap()).is_empty());
    q["payee"] = json!("  ");
    assert!(call(&mut c, 1, q.clone()).is_err());
    q["payee"] = json!(101);
    assert!(call(&mut c, 1, q.clone()).is_err());
    q["payee"] = json!("Other");
    q["payee_pattern"] = json!("*");
    assert!(call(&mut c, 1, q).is_err());
    assert_eq!(before, register(&c, 1).unwrap());
}

#[test]
fn payee_filter_precedes_pagination_and_treats_wildcards_as_text() {
    let mut c = data();
    let mut expected = Vec::new();
    for _ in 0..201 {
        post(&c, 1, "2027-01-02", "Fictional 1000 Store", "");
        expected.push(post(&c, 1, "2027-01-02", "Fictional 100%_Store", ""));
    }
    let mut q = json!({"type":"query","start":"2027-01-02","end":"2027-01-02","payee":"Fictional 100%_store"});
    let first = call(&mut c, 1, q.clone()).unwrap();
    assert_eq!(ids(&first), expected[..200]);
    assert_eq!(first["next_after_id"], expected[199]);
    q["after_id"] = first["next_after_id"].clone();
    let last = call(&mut c, 1, q).unwrap();
    assert_eq!(ids(&last), expected[200..]);
    assert!(last["next_after_id"].is_null());
    assert_eq!(first["closing_cents"], last["closing_cents"]);
    assert_eq!(last["closing_cents"], 59398);
}
