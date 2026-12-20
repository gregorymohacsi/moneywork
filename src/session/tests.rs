use super::*;
use std::fs;
struct Fixture(String);
impl Fixture {
    fn create() -> Self {
        let file = std::env::temp_dir().join(format!(
            "Moneywork-worker-{}-{}.sqlite",
            std::process::id(),
            std::time::SystemTime::now()
                .duration_since(std::time::UNIX_EPOCH)
                .unwrap()
                .as_nanos()
        ));
        fs::OpenOptions::new()
            .write(true)
            .create_new(true)
            .open(&file)
            .unwrap();
        let item = Self(file.to_str().unwrap().into());
        let c = db(&item.0).unwrap();
        crate::account(&c, "Checking", "Everyday", "2027-01-01", 200000).unwrap();
        crate::account(&c, "Another", "Everyday", "2027-01-01", 50000).unwrap();
        item
    }
}
impl Drop for Fixture {
    fn drop(&mut self) {
        fs::remove_file(&self.0).unwrap();
    }
}
fn request(id: i64) -> String {
    json!({"version":1,"account_id":id,"action":{"type":"calendar_range","as_of":"2027-01-04","from":"2027-01-01","through":"2027-01-10"}}).to_string()
}
fn read(v: &mut Views, path: &str, line: &str) -> Value {
    let response = v.respond(path, false, line).unwrap();
    serde_json::from_slice::<Value>(&response).unwrap()["data"].take()
}
#[test]
fn database_commit_invalidates_every_scope_including_unrelated_external_connections() {
    let f = Fixture::create();
    let mut v = Views::default();
    let _guard = crate::daily::Session::start();
    let one = request(1);
    let two = request(2);
    let first = read(&mut v, &f.0, &one);
    assert_eq!(first, read(&mut v, &f.0, &one));
    assert_eq!(v.hits, 1);
    let other = read(&mut v, &f.0, &two);
    assert_eq!(other["calendar"]["scenario"][8]["balance"], 50000);
    let cmd = json!({"command":"add_entry","id":1,"date":"2027-01-04","amount":"-17.23","payee":"Sample","category":"Other"});
    dispatch(&mut db(&f.0).unwrap(), cmd.clone()).unwrap();
    let revised = read(&mut v, &f.0, &one);
    assert_eq!(v.hits, 1);
    assert_eq!(revised["calendar"]["baseline"][2]["balance"], 200000);
    assert_eq!(revised["calendar"]["baseline"][3]["balance"], 198277);
    assert_eq!(revised["calendar"]["baseline"][9]["balance"], 198277);
    assert_eq!(revised, assistant::request(&f.0, &one).unwrap());
    assert_eq!(other, read(&mut v, &f.0, &two));
    // A schedule-only edit does not advance the posting revision.
    let r = crate::assistant::revision(&db(&f.0).unwrap(), 1).unwrap();
    let bill = json!({"command":"save_bill","id":1,"name":"Food","start":"2027-01-09","end":"","source":"once","bill_id":0,"frequency":"once","category":"Groceries","amount":"-25"});
    v.respond(&f.0, true, &format!("D {bill}")).unwrap();
    assert_eq!(
        r,
        crate::assistant::revision(&db(&f.0).unwrap(), 1).unwrap()
    );
    let after = read(&mut v, &f.0, &one);
    assert_eq!(after["calendar"]["scenario"][9]["balance"], 195777);
    assert_eq!(after, assistant::request(&f.0, &one).unwrap());
    assert_eq!(v.hits, 1);
}
#[test]
fn session_keeps_agent_grants_strict_and_ignores_partial_writes() {
    let f = Fixture::create();
    let one = request(1);
    let cmd = json!({"command":"add_entry","id":1,"date":"2027-01-04","amount":"-17.23","payee":"Sample","category":"Other"});
    let text = format!("D {cmd}\n{{}}\n{one}\r\n{one}\n");
    let mut buffer = vec![];
    serve(f.0.clone(), false, text.as_bytes(), &mut buffer).unwrap();
    let parsed: Vec<Value> = String::from_utf8(buffer)
        .unwrap()
        .lines()
        .map(|s| serde_json::from_str(s).unwrap())
        .collect();
    assert_eq!(parsed.len(), 4);
    assert_eq!(parsed[0]["ok"], false);
    assert_eq!(parsed[1]["ok"], false);
    assert_eq!(parsed[2], parsed[3]);
    assert_eq!(parsed[2]["ok"], true);
    let mut partial = vec![];
    serve(
        f.0.clone(),
        true,
        format!("D {cmd}").as_bytes(),
        &mut partial,
    )
    .unwrap();
    assert_eq!(
        serde_json::from_slice::<Value>(&partial).unwrap()["ok"],
        false
    );
    assert_eq!(
        crate::payday::posted_cash(&db(&f.0).unwrap(), 1, "2027-01-04").unwrap(),
        200000
    );
}
#[test]
fn one_pipe_does_not_persist_results_to_the_next_file() {
    let a = Fixture::create();
    let b = Fixture::create();
    dispatch(&mut db(&b.0).unwrap(),json!({"command":"add_entry","id":1,"date":"2027-01-03","amount":"-2","payee":"Other","category":"Other"})).unwrap();
    for f in [&a, &b, &a] {
        let mut out = vec![];
        serve(
            f.0.clone(),
            false,
            format!("{}\n", request(1)).as_bytes(),
            &mut out,
        )
        .unwrap();
        assert_eq!(
            serde_json::from_slice::<Value>(&out).unwrap()["data"],
            assistant::request(&f.0, &request(1)).unwrap()
        );
    }
}
