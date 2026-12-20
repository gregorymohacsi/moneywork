use super::*;

fn ledger() -> Connection {
    let c = db(":memory:").unwrap();
    for name in ["Everyday", "Other"] {
        crate::account(&c, name, "Everyday", "2027-01-01", 100_000).unwrap();
    }
    c
}
fn ask(kind: &str, text: &str) -> Value {
    let format = if text.starts_with('!') {
        "qif"
    } else if text.starts_with('<') {
        "ofx"
    } else {
        "csv"
    };
    json!({"type":kind,"format":format,"source_name":format!("Fictional.{format}"),"text":text})
}
#[test]
fn source_category_wins_and_processor_or_transfer_is_not_a_merchant() {
    let mut c = ledger();
    let qif = "!Type:Bank\nD2027-01-01\nT-9.01\nPNew World North\n^\nD2027-01-02\nT-8.02\nPNEW WORLD South\n^\nD2027-01-03\nT-7.03\nPNew World East\nLEducation / Supplies\n^\nD2027-01-04\nT-6.04\nPStripe\nMNew World\n^\nD2027-01-05\nT-5.05\nPStripe\nMCafe\n^\nD2027-01-06\nT-240.00\nPNew World\nL[Savings]\n^\n";
    let a = call(&mut c, 1, ask("preview_import", qif)).unwrap();
    let view = &a["review"];
    assert_eq!(view["net"], -27515);
    let r = &view["rows"];
    assert_eq!(r[0]["proposal"]["merchant"], "New World");
    assert_eq!(r[0]["suggestion"], "Household / Groceries");
    assert_eq!(r[2]["entry"]["category"], "Education / Supplies");
    assert_eq!(r[2]["proposal"]["source"], "statement");
    for i in [2, 3, 4, 5] {
        assert!(r[i]["suggestion"].is_null());
    }
    for i in [3, 4] {
        assert_eq!(r[i]["proposal"]["source"], "processor");
        assert!(r[i]["proposal"]["key"].is_null());
    }
    assert_eq!(r[5]["proposal"]["source"], "transfer");
    let groups = &view["category_review"];
    assert_eq!(groups.as_array().unwrap().len(), 4);
    assert_eq!(groups[0]["outflow"], 24000);
    assert_eq!(groups[1]["indices"], json!([0, 1]));
    assert_eq!(groups[1]["outflow"], 1703);
    let draft = call(&mut c, 1, ask("draft_import", qif)).unwrap();
    assert_eq!(draft["rows"], *r);
    let approve = json!({"type":"commit","approve":true,"rows":[0,1,2,3,4,5],"token":draft["token"],"apply_suggestions":true});
    call(&mut c, 1, approve).unwrap();
    let reg = crate::register(&c, 1).unwrap();
    assert_eq!(reg["balance"], 72485);
    assert_eq!(reg["rows"][3]["Category"], "Education / Supplies");
    assert_eq!(reg["rows"][4]["Kind"], "unreviewed");
    assert_eq!(reg["rows"][6]["Kind"], "unreviewed");
    assert_eq!(reg["rows"][6]["Peer"], Value::Null);
}
#[test]
fn no_suggestion_for_atm_credit_ambiguous_type_and_holds() {
    let mut c = ledger();
    let ofx = "<OFX><CURDEF>NZD<STMTTRN><TRNTYPE>XFER<DTPOSTED>20270101<TRNAMT>-15.00<NAME>New World North<FITID>test</STMTTRN></OFX>";
    let v = call(&mut c, 1, ask("preview_import", ofx)).unwrap();
    assert_eq!(v["review"]["rows"][0]["proposal"]["source"], "transfer");
    let csv = "Date,Payee,Amount,Memo\n2027-01-01,BP North,-1.00,ATM\n2027-01-02,Mobil,5.55,return\n2027-01-03,New World Fuel,-1.23,\n2027-01-04,BPM Media,-8.88,\n2027-01-05,BP Road,-6.54,\n2027-01-06,Fern Café,-9.99,\n2027-01-07,New World,-3.33,\n2027-01-07,New World,-3.33,\n";
    let v = call(&mut c, 1, ask("preview_import", csv)).unwrap();
    let r = &v["review"]["rows"];
    for i in [0, 1, 2, 3, 6, 7] {
        assert!(r[i]["suggestion"].is_null());
    }
    assert_eq!(r[4]["suggestion"], "Transport / Fuel");
    assert_eq!(r[5]["suggestion"], "Dining / Cafes and restaurants");
    assert_eq!(r[6]["status"], "possible_duplicate");
}
#[test]
fn merchant_conflicts_and_generic_payment_references_stay_separate() {
    let mut c = ledger();
    let csv = "Date,Unique Id,Payee,Amount,Memo,Type\n2027-01-01,e1,New World River,-1.00,Fuel,POS\n2027-01-02,e2,New World Hill,-2.00,Gift Voucher,POS\n2027-01-03,e3,New World,-3.00,EFTPOS,XFER\n2027-01-04,e4,Online Payment,-4.00,Sample tickets,PAYMENT\n2027-01-05,e5,Online Payment,-5.00,Sample tools,PAYMENT";
    let view = call(&mut c, 1, ask("preview_import", csv)).unwrap();
    let r = &view["review"]["rows"];
    assert!(
        r.as_array()
            .unwrap()
            .iter()
            .all(|row| row["suggestion"].is_null())
    );
    assert_eq!(r[2]["proposal"]["source"], "transfer");
    assert_eq!(
        view["review"]["category_review"].as_array().unwrap().len(),
        5
    );
    assert_eq!(view["review"]["net"], -1500);
}

#[test]
fn reviewed_rules_are_scoped_atomic_stale_checked_and_replayable() {
    let mut c = ledger();
    let text = "Date,Unique Id,Payee,Amount\n2027-01-04,a,New World South,-4.50\n2027-01-05,b,Stripe,-1.00\n2027-01-06,c,New World South,-8.50";
    let stale = call(&mut c, 1, ask("draft_import", text)).unwrap();
    crate::payees::save(&c, 1, "New World South", "Supplies").unwrap();
    let draft = call(&mut c, 1, ask("draft_import", text)).unwrap();
    assert_eq!(draft["rows"][0]["suggestion"], "Supplies");
    assert_eq!(draft["rows"][0]["proposal"]["source"], "saved");
    assert_eq!(
        call(&mut c, 2, ask("preview_import", text)).unwrap()["review"]["rows"][0]["suggestion"],
        "Household / Groceries"
    );
    let ok = json!({"type":"commit","approve":true,"rows":[0,1,2],"token":draft["token"],"categories":{"0":"Books","2":"Supplies"},"remember_payees":[0]});
    for (key, bad) in [
        ("token", stale["token"].clone()),
        ("approve", json!(false)),
        ("remember_payees", json!([0, 2])),
        ("remember_payees", json!([1])),
        ("remember_payees", json!([9])),
        ("remember_payees", json!([0, 0])),
    ] {
        let mut attempt = ok.clone();
        attempt[key] = bad;
        assert!(call(&mut c, 1, attempt).is_err());
    }
    assert_eq!(crate::register(&c, 1).unwrap()["balance"], 100000);
    assert_eq!(
        call(&mut c, 1, ask("preview_import", text)).unwrap()["review"]["rows"][0]["suggestion"],
        "Supplies"
    );
    let result = call(&mut c, 1, ok.clone()).unwrap();
    assert_eq!(result, call(&mut c, 1, ok.clone()).unwrap());
    let mut changed = ok;
    changed["remember_payees"] = json!([]);
    assert!(call(&mut c, 1, changed).is_err());
    let repeat = call(&mut c, 1, ask("preview_import", text)).unwrap();
    assert!(
        repeat["review"]["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|r| r["status"] == "duplicate" && r["suggestion"].is_null())
    );
    let next = text.replace("04,a", "08,d");
    assert_eq!(
        call(&mut c, 1, ask("preview_import", &next)).unwrap()["review"]["rows"][0]["suggestion"],
        "Books"
    );
    let original: String = c
        .query_row(
            "SELECT original FROM statement_source_rows WHERE ordinal=0",
            [],
            |r| r.get(0),
        )
        .unwrap();
    assert_eq!(
        serde_json::from_str::<Value>(&original).unwrap()["category"],
        "Uncategorised"
    );
    assert_eq!(crate::register(&c, 1).unwrap()["balance"], 98600);
}
