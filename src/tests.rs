use super::*;
#[test]
fn asb_csv_preamble_and_unique_id() {
    let input = "Created date / time : sample\nAccount : masked\nDate,Unique Id,Tran Type,Cheque Number,Payee,Memo,Amount\n\n2026/04/25,id-1,DEBIT,,\"Example, shop\",\"\",-12.34\n";
    let e = parse_csv("NZD", input).unwrap();
    assert_eq!(e.len(), 1);
    assert_eq!(e[0].date, "2026-04-25");
    assert_eq!(e[0].source_id.as_deref(), Some("id-1"));
    assert_eq!(e[0].cents, -1234);
}
#[test]
fn qif_date_order_is_file_wide() {
    let a = "!Type:Bank\nD25/01/25\nT-1.00\nPExample\n^\nD02/03/25\nT-2.00\nPExample\n^";
    let b = "!Type:Bank\nD01/25/2025\nT-1.00\nPExample\n^\nD03/02/2025\nT-2.00\nPExample\n^";
    assert_eq!(parse_qif(a, "auto").unwrap(), parse_qif(b, "auto").unwrap());
    assert!(parse_qif("!Type:Bank\nD02/03/25\nT-2.00\nPExample\n^", "auto").is_err());
}
#[test]
fn reported_ofx_closing_and_fraction() {
    let mut c = db(":memory:").unwrap();
    let id = account(&c, "Sample", "Everyday", "2027-01-01", 0).unwrap();
    let v=dispatch(&mut c,json!({"command":"statement_preview","format":"ofx","id":id,"text":"<CURDEF>NZD<STMTTRN><DTPOSTED>20270102<TRNAMT>-.45<NAME>Example &amp; Shop<FITID>a</STMTTRN><LEDGERBAL><BALAMT>99.55</LEDGERBAL>"})).unwrap();
    assert_eq!(v["net"], -45);
    assert_eq!(v["closing"], 9955);
    assert_eq!(v["inferred_opening"], 10000);
}
#[test]
fn exact_cents() {
    assert_eq!(cents("-14.28").unwrap(), -1428);
    assert_eq!(cents("1.2").unwrap(), 120);
    assert_eq!(cents("-.12").unwrap(), -12);
    assert!(cents(".").is_err());
    assert!(cents("0.001").is_err());
    assert!(cents("1e3").is_err());
}
#[test]
fn forecast_fixture() {
    let e = [
        Event {
            date: "2027-01-02".into(),
            name: "Trip".into(),
            cents: -100000,
        },
        Event {
            date: "2027-01-05".into(),
            name: "Card".into(),
            cents: -30000,
        },
        Event {
            date: "2027-01-10".into(),
            name: "Savings".into(),
            cents: -40000,
        },
        Event {
            date: "2027-01-18".into(),
            name: "Salary".into(),
            cents: 300000,
        },
        Event {
            date: "2027-01-25".into(),
            name: "School".into(),
            cents: -95000,
        },
    ];
    let o = [Event {
        date: "2027-01-02".into(),
        name: "Extra".into(),
        cents: -50000,
    }];
    let b = forecast(200000, "2027-01-01", "2027-01-31", &e, &[]).unwrap();
    let a = forecast(200000, "2027-01-01", "2027-01-31", &e, &o).unwrap();
    assert_eq!(b.iter().map(|d| d.balance).min(), Some(30000));
    assert_eq!(b.last().unwrap().balance, 235000);
    assert_eq!(a.iter().map(|d| d.balance).min(), Some(-20000));
    assert_eq!(a.last().unwrap().balance, 185000);
    assert_eq!(a.iter().filter(|d| d.balance < 0).count(), 8);
}
#[test]
fn import_duplicates() {
    let mut c = db(":memory:").unwrap();
    let id = account(&c, "Test", "Everyday", "2027-01-01", 200000).unwrap();
    let e = parse_ofx("NZD",
        "<CURDEF>NZD<STMTTRN><DTPOSTED>20270102<TRNAMT>-100.00<FITID>A<NAME>Test</STMTTRN>",
    )
    .unwrap();
    assert_eq!(preview(&c, id, &e).unwrap()[0].status, "new");
    dispatch(&mut c, json!({"command":"commit","id":id,"entries":e})).unwrap();
    assert_eq!(preview(&c, id, &e).unwrap()[0].status, "duplicate");
    assert!(dispatch(&mut c, json!({"command":"commit","id":id,"entries":e})).is_err());
    assert_eq!(register(&c, id).unwrap()["balance"], 190000);
}
#[test]
fn reject_future_schema_without_modifying_file() {
    let p = std::env::temp_dir().join(format!(
        "Moneywork-FutureSchema-{}.sqlite",
        std::process::id()
    ));
    {
        let c = db(p.to_str().unwrap()).unwrap();
        c.pragma_update(None, "user_version", 99).unwrap();
    }
    let before = std::fs::read(&p).unwrap();
    assert!(db(p.to_str().unwrap()).is_err());
    assert_eq!(std::fs::read(&p).unwrap(), before);
    std::fs::remove_file(p).unwrap();
}
#[test]
fn memo_import_formats_and_legacy_schema_preserve_postings() {
    let reordered =
        parse_csv("NZD", "Date,Memo,Payee,Amount\n2027-01-02,blue frame,Fictional,-1.00").unwrap();
    assert_eq!(
        (&reordered[0].payee, &reordered[0].memo),
        (&String::from("Fictional"), &String::from("blue frame"))
    );
    assert_eq!(
        parse_csv("NZD", "Date,Payee,Memo,Amount\n2027-01-02,Fictional,blue frame,-1.00").unwrap()[0].memo,
        "blue frame"
    );
    assert_eq!(
        parse_qif(
            "!Type:Bank\nD2027-01-02\nPFictional\nMblue frame\nT-1.00\n^",
            "auto"
        )
        .unwrap()[0]
            .memo,
        "blue frame"
    );
    assert_eq!(parse_ofx("NZD", "<CURDEF>NZD<STMTTRN><DTPOSTED>20270102<TRNAMT>-1.00<NAME>Fictional<MEMO>blue frame</STMTTRN>").unwrap()[0].memo,"blue frame");
    let p = std::env::temp_dir().join(format!("moneywork-memo-v1-{}.sqlite", std::process::id()));
    let path = p.to_str().unwrap();
    let id;
    {
        let mut c = db(path).unwrap();
        id = account(&c, "Fictional", "Cash", "2027-01-01", 1000).unwrap();
        dispatch(&mut c,json!({"command":"add_entry","id":id,"date":"2027-01-02","payee":"Example","category":"Other","amount":"-1.23"})).unwrap();
        c.execute_batch("ALTER TABLE entries DROP COLUMN memo; PRAGMA user_version=1")
            .unwrap();
    }
    {
        let mut c = db(path).unwrap();
        let old = dispatch(&mut c, json!({"command":"accounts"})).unwrap();
        assert_eq!(old[0]["id"], id);
        assert!(old[0]["institution"].is_null());
        assert!(!c.table_exists(None, "account_institutions").unwrap());
        let r = register(&c, id).unwrap();
        assert_eq!(r["balance"], 877);
        assert_eq!(r["rows"][1]["Memo"], "");
    }
    std::fs::remove_file(p).unwrap();
}
#[test]
fn non_moneywork_database_rejected() {
    let p = std::env::temp_dir().join(format!("moneywork-unrelated-{}.sqlite", std::process::id()));
    {
        let c = Connection::open(&p).unwrap();
        c.execute("CREATE TABLE unrelated(id INTEGER)", []).unwrap();
    }
    assert!(db(p.to_str().unwrap()).is_err());
    std::fs::remove_file(p).unwrap();
}
#[test]
fn ambiguous_csv_blocks_commit() {
    let mut c = db(":memory:").unwrap();
    let id = account(&c, "Test", "Everyday", "2027-01-01", 0).unwrap();
    let e =
        parse_csv("NZD", "Date,Description,Amount\n2027-01-02,Food,-5.00\n2027-01-02,Food,-5.00").unwrap();
    assert_eq!(preview(&c, id, &e).unwrap()[1].status, "possible_duplicate");
    assert!(dispatch(&mut c, json!({"command":"commit","id":id,"entries":e})).is_err());
    assert_eq!(register(&c, id).unwrap()["balance"], 0);
}
#[test]
fn transfer_and_formats() {
    let mut c = db(":memory:").unwrap();
    let a = account(&c, "A", "Everyday", "2027-01-01", 200000).unwrap();
    let b = account(&c, "B", "Savings", "2027-01-01", 0).unwrap();
    dispatch(
        &mut c,
        json!({"command":"transfer","from":a,"to":b,"date":"2027-01-02","amount":"400.00"}),
    )
    .unwrap();
    // Another submission based on the original balances must leave both accounts untouched.
    let stale = json!({"command":"transfer","from":a,"to":b,"date":"2027-01-02","amount":"1.00","expected_from":200000,"expected_to":0});
    assert!(dispatch(&mut c, stale).is_err());
    assert_eq!(register(&c, a).unwrap()["balance"], 160000);
    assert_eq!(register(&c, b).unwrap()["balance"], 40000);
    assert_eq!(
        parse_csv("NZD", "Date,Description,Amount\n02/01/2027,Food,-12.34").unwrap()[0].cents,
        -1234
    );
    assert_eq!(
        parse_qif("!Type:Bank\nD02/01/2027\nT-12.34\nPFood\n^", "dmy").unwrap()[0].date,
        "2027-01-02"
    );
}
