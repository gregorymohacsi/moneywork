use super::*;

fn ledger() -> Connection {
    crate::open_file(":memory:", Some("EUR")).unwrap()
}
fn guess(text: &str) -> Mapping {
    let c = ledger();
    serde_json::from_value(inspect(&c, text, None).unwrap()["suggestion"].clone()).unwrap()
}
#[test]
fn preamble_split_columns_quoted_fields_and_regional_numbers() {
    let raw = "\u{feff}Example account statement\r\nGenerated for practice\r\nBooking date;Merchant;Paid out;Paid in;Reference;Transaction ID;Currency\r\n24.03.2027;\"North; Market\";1.234,56;;\"Lunch\nand bread\";abc;EUR\r\n25.03.2027;Refund;0,00;12,05;;def;EUR\r\n";
    let m = guess(raw);
    assert_eq!(m.layout.skip, 2);
    assert_eq!(m.dates, "dmy");
    assert_eq!(m.numbers, "comma");
    let rows = m.parse("EUR", raw).unwrap();
    assert_eq!(rows.len(), 2);
    assert_eq!(rows[0].date, "2027-03-24");
    assert_eq!(rows[0].cents, -123456);
    assert_eq!(rows[0].memo, "Lunch\nand bread");
    assert_eq!(rows[0].payee, "North; Market");
    assert_eq!(rows[1].source_id.as_deref(), Some("def"));
    assert_eq!(rows[1].cents, 1205);
    assert_eq!(m.preview(&ledger(), raw).unwrap()["net"], -122251);
}
#[test]
fn no_header_duplicate_labels_and_explicit_overrides() {
    let raw = "03/04/2027|Store|50.22|25.00|D\n03/05/2027|Refund|70.22|20.00|C\nEnd of statement";
    let mut m = guess(raw);
    assert!(!m.layout.header);
    m.layout.footer = 1;
    m.date = Some(0);
    m.payee = Some(1);
    m.amount = Some(3);
    m.direction = Some(4);
    m.dates = "mdy".into();
    let r = m.parse("USD", raw).unwrap();
    assert_eq!(r[0].date, "2027-03-04");
    assert_eq!(r[0].cents, -2500);
    assert_eq!(r[1].cents, 2000);
    m.reverse = true;
    m.layout.header = true;
    m.layout.footer = 0;
    let r = m
        .parse(
            "USD",
            "When|Name|Value|Value|Flow\n03/04/2027|Shop|50.22|25.00|D",
        )
        .unwrap();
    assert_eq!(r[0].cents, 2500);
}
#[test]
fn format_checks_and_signs() {
    for (raw, cents) in [
        ("($1,000.05)", -100005),
        ("USD 1,234.5", 123450),
        ("1 100.65 DR", -110065),
        ("100.12CR", 10012),
        ("−7.23", -723),
        ("76.00-", -7600),
    ] {
        assert_eq!(money(raw, "USD", false).unwrap(), cents);
    }
    assert_eq!(money("1\u{a0}222,12 €", "EUR", true).unwrap(), 122212);
    for bad in [
        "12,34",
        "1,000,1.10",
        "-5 CR",
        "1.234",
        "£5",
        "1 2",
        "12.30.40",
        "--12",
        "",
        "1e3",
        "5.501",
        "92233720368547759.00",
    ] {
        assert!(money(bad, "USD", false).is_err(), "{bad}");
    }
    for (raw, fmt, expected) in [
        ("03/24/27", "mdy", "2027-03-24"),
        ("24 Mar 2027", "dmy", "2027-03-24"),
        ("20270324", "ymd", "2027-03-24"),
        ("2027-03-24T18:45:10", "mdy", "2027-03-24"),
        ("2027/03/24", "ymd", "2027-03-24"),
    ] {
        assert_eq!(day(raw, fmt).unwrap(), expected);
    }
    assert!(day("31/02/2027", "dmy").is_err());
}
#[test]
fn fail_closed_on_conflicts_missing_fields_or_bad_rows() {
    let raw = "Date\tDetails\tDebit\tCredit\tCurrency\n2027-03-05\tTest\t12.23\t\tEUR";
    let mut m = guess(raw);
    m.currency = None;
    assert!(m.parse("USD", raw).is_err());
    for end in [
        "10\t10\tEUR",
        "\t\tEUR",
        "10\t0",
        "\t-1\tEUR",
        "12.234\t\tEUR",
    ] {
        let error = m
            .parse("EUR", &format!("{raw}\n2027-03-06\tOther\t{end}"))
            .unwrap_err();
        assert!(error.to_string().contains("Line 3"), "{error}");
    }
    m.credit = m.debit;
    assert!(m.parse("EUR", raw).is_err());
    m.credit = Some(6);
    assert!(m.parse("EUR", raw).is_err());
    m.credit = None;
    assert!(m.parse("EUR", raw).is_err());
    assert!(crate::mapped_statement(&ledger(), "ofx", raw, "auto", Some(&m)).is_err());
}
#[test]
fn suggestions_do_not_store_values_in_keys() {
    let c = ledger();
    let file = "Date,Description,Amount\n2027-01-01,Cafe,4.50";
    let a = inspect(&c, file, None).unwrap();
    let b = inspect(&c, &file.replace("Cafe", "Books"), None).unwrap();
    let d = inspect(
        &c,
        &file.replace("Description,Amount", "Amount,Description"),
        None,
    )
    .unwrap();
    assert!(a["key"].is_string());
    assert_eq!(a["key"], b["key"]);
    assert_ne!(a["key"], d["key"]);
    assert_eq!(
        guess(file).parse("EUR", file).unwrap(),
        crate::parse_csv("EUR", file).unwrap()
    );
}
#[test]
fn setup_replays_exact_source_and_rolls_back_a_changed_mapping() {
    let raw = "Date|Details|Credit|Debit\n2027-01-04|Books||9.25";
    let mut c = ledger();
    let m = guess(raw);
    let rows = m.parse("EUR", raw).unwrap();
    let mut q = json!({"command":"setup_account","institution":"","name":"Practice","kind":"Everyday","date":"2027-01-01","amount":"30.00","closing":"20.75","source_format":"csv","source_name":"File.csv","source_text":raw,"csv_mapping":m,"entries":rows,"selected_indices":[0]});
    q["csv_mapping"]["reverse"] = json!(true);
    assert!(crate::dispatch(&mut c, q.clone()).is_err());
    assert_eq!(
        c.query_row("SELECT COUNT(*) FROM accounts", [], |r| r.get::<_, i64>(0))
            .unwrap(),
        0
    );
    q["csv_mapping"]["reverse"] = json!(false);
    crate::dispatch(&mut c, q).unwrap();
    assert_eq!(crate::register(&c, 1).unwrap()["balance"], 2075);
}
#[test]
fn custom_headings_remain_visible_and_date_rows_are_never_guessed_as_preamble() {
    let raw = "When;Store;Movement;Number\n22.04.2027;Shop;12,25;ref-1";
    let result = inspect(&ledger(), raw, None).unwrap();
    assert_eq!(result["headers"][0], "When");
    assert_eq!(result["suggestion"]["layout"]["skip"], 0);
    let raw = "03/04/2027,Market,-2.02\n03/05/2027,Description,13.50";
    let m = guess(raw);
    assert!(!m.layout.header);
    assert_eq!(m.layout.skip, 0);
}
#[test]
fn a_truncated_quoted_memo_cannot_hide_a_posting() {
    let text = "Date,Description,Amount,Memo\n2027-02-05,Cafe,5.00,\"missing\n2027-02-06,Refund,8.00,credit";
    assert!(
        guess(text)
            .parse("USD", text)
            .unwrap_err()
            .to_string()
            .contains("Line 2")
    );
    let valid = text.replace("\"missing", "\"sample \"\"note\"\"\"");
    assert_eq!(guess(&valid).parse("USD", &valid).unwrap().len(), 2);
}
