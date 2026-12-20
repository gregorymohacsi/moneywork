//! A ledger has one immutable unit. No rate table, rounding or currency conversion.
//! Keep v4 for NZD so older programs can still read it. A v5 file requires
//! currency-aware software, even before the first account has been created.
use crate::Result;
use rusqlite::Connection;

pub const LEGACY: i32 = 4;
pub const CURRENT: i32 = 5;
pub const DEFAULT: &str = "NZD";
pub const CODES: [&str; 6] = [DEFAULT, "AUD", "CAD", "EUR", "GBP", "USD"];

pub fn supported(value: &str) -> Result<&'static str> {
    CODES
        .into_iter()
        .find(|code| *code == value)
        .ok_or_else(|| "Unsupported money file currency.".into())
}

pub fn version(c: &Connection) -> Result<i32> {
    Ok(c.query_row("PRAGMA user_version", [], |r| r.get(0))?)
}

pub fn code(c: &Connection) -> Result<&'static str> {
    match version(c)? {
        LEGACY => Ok(DEFAULT),
        CURRENT => {
            let value: String = c.query_row(
                "SELECT code FROM file_currency WHERE singleton=1",
                [],
                |r| r.get(0),
            )?;
            supported(&value)
        }
        _ => Err("Open this file with the matching Moneywork version.".into()),
    }
}

pub fn validate(c: &Connection) -> Result<()> {
    let unit = code(c)?;
    if c.query_row(
        "SELECT EXISTS(SELECT 1 FROM accounts WHERE currency<>?1)",
        [unit],
        |r| r.get::<_, bool>(0),
    )? {
        return Err("Account currency does not match this money file.".into());
    }
    Ok(())
}

pub fn create_accounts(c: &Connection, unit: &str) -> Result<()> {
    if unit == DEFAULT {
        c.execute_batch("CREATE TABLE IF NOT EXISTS accounts(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, kind TEXT NOT NULL,
            currency TEXT NOT NULL CHECK(currency='NZD'), opening_date TEXT NOT NULL, opening_cents INTEGER NOT NULL);")?;
    } else {
        c.execute_batch("CREATE TABLE file_currency(
            singleton INTEGER PRIMARY KEY CHECK(singleton=1), code TEXT NOT NULL UNIQUE);
            CREATE TABLE accounts(
            id INTEGER PRIMARY KEY, name TEXT NOT NULL UNIQUE, kind TEXT NOT NULL,
            currency TEXT NOT NULL REFERENCES file_currency(code), opening_date TEXT NOT NULL, opening_cents INTEGER NOT NULL);")?;
        c.execute(
            "INSERT INTO file_currency VALUES(1, ?1)",
            [supported(unit)?],
        )?;
        c.execute_batch(
            "CREATE TRIGGER fixed_unit_update BEFORE UPDATE ON file_currency
            BEGIN SELECT RAISE(ABORT, 'Currency is fixed for this file'); END;
            CREATE TRIGGER fixed_unit_delete BEFORE DELETE ON file_currency
            BEGIN SELECT RAISE(ABORT, 'Currency is fixed for this file'); END;
            CREATE TRIGGER fixed_unit_insert BEFORE INSERT ON file_currency
            BEGIN SELECT RAISE(ABORT, 'Currency is fixed for this file'); END;",
        )?;
    }
    Ok(())
}

pub fn require_nz(c: &Connection) -> Result<()> {
    if code(c)? != DEFAULT {
        return Err("NZ pay estimates and working days are only available in NZD files. Use scheduled amounts and dates.".into());
    }
    Ok(())
}

pub fn check_statement(expected: &str, declared: &str) -> Result<()> {
    if !declared.trim().eq_ignore_ascii_case(expected) {
        return Err(format!("Statement currency must match this {expected} file. Moneywork does not convert amounts.").into());
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, dispatch, open_file, parse_csv, parse_ofx};
    use serde_json::json;

    #[test]
    fn immutable_file_currency_for_all_accounts_and_reports() {
        for unit in CODES {
            let mut c = open_file(":memory:", Some(unit)).unwrap();
            assert_eq!(code(&c).unwrap(), unit);
            assert_eq!(version(&c).unwrap(), if unit == DEFAULT { 4 } else { 5 });
            if unit != DEFAULT {
                assert!(
                    c.execute("UPDATE file_currency SET code='USD'", [])
                        .is_err()
                );
                assert!(c.execute("DELETE FROM file_currency", []).is_err());
                assert!(
                    c.execute("REPLACE INTO file_currency VALUES(1,'NZD')", [])
                        .is_err()
                );
                assert!(crate::sample::create(&mut c).is_err());
                assert!(require_nz(&c).is_err());
            }
            let day = "2027-01-01";
            account(&c, "Daily", "Everyday", day, 100_00).unwrap();
            account(&c, "Savings", "Savings", day, 200_00).unwrap();
            let other = if unit == DEFAULT { "USD" } else { DEFAULT };
            assert!(
                c.execute("UPDATE accounts SET currency=?1 WHERE id=1", [other])
                    .is_err()
            );
            assert_eq!(
                c.query_row(
                    "SELECT count(*) FROM accounts WHERE currency=?1",
                    [unit],
                    |r| r.get::<_, i64>(0)
                )
                .unwrap(),
                2
            );
            dispatch(
                &mut c,
                json!({"command":"transfer","from":1,"to":2,"date":day,"amount":"10.25"}),
            )
            .unwrap();
            assert_eq!(crate::register(&c, 1).unwrap()["balance"], 8975);
            assert_eq!(crate::register(&c, 2).unwrap()["balance"], 21025);
            assert_eq!(
                crate::position::balances(&c, day).unwrap()["currency"],
                unit
            );
            let values = crate::valuation::history(&c, 2, day.into()).unwrap();
            assert_eq!(serde_json::to_value(values).unwrap()["currency"], unit);
        }
        for invalid in ["", "JPY", "usd", "anything"] {
            assert!(open_file(":memory:", Some(invalid)).is_err());
        }
    }

    #[test]
    fn statement_units_must_agree_before_preview() {
        let csv = "Date,Payee,Amount,Currency\n2027-01-02,Example,-12.30,USD";
        let ofx = "<CURDEF>USD<STMTTRN><DTPOSTED>20270102<TRNAMT>-12.30<NAME>Example</STMTTRN>";
        assert_eq!(parse_csv("USD", csv).unwrap()[0].cents, -1230);
        assert_eq!(parse_ofx("USD", ofx).unwrap()[0].cents, -1230);
        assert!(parse_csv("NZD", csv).is_err());
        assert!(parse_csv("USD", &format!("{csv}\n2027-01-04,Other,9.20,CAD")).is_err());
        assert!(parse_ofx("AUD", ofx).is_err());
        assert!(parse_ofx("USD", &format!("{ofx}<CURDEF>CAD")).is_err());
        let mut c = open_file(":memory:", Some("GBP")).unwrap();
        for (format, text) in [("csv", csv), ("ofx", ofx), ("qfx", ofx)] {
            assert!(
                dispatch(
                    &mut c,
                    json!({"command":"statement_preview","format":format,"text":text,"id":0})
                )
                .is_err()
            );
        }
        assert_eq!(
            c.query_row("SELECT COUNT(*) FROM entries", [], |r| r.get::<_, i64>(0))
                .unwrap(),
            0
        );
    }
}
