//! Optional file preferences. Old ledgers retain the original display defaults
//! without a schema write on open. Amounts and ledger dates stay canonical.
use crate::Result;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};

#[derive(Serialize, Deserialize, Debug, PartialEq, Eq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Formats {
    pub dates: String,
    pub numbers: String,
    pub week: String,
}

impl Default for Formats {
    fn default() -> Self {
        Self {
            dates: "iso".into(),
            numbers: "dot".into(),
            week: "mon".into(),
        }
    }
}

impl Formats {
    pub fn validate(&self) -> Result<()> {
        if !matches!(self.dates.as_str(), "iso" | "dmy" | "mdy")
            || !matches!(self.numbers.as_str(), "dot" | "comma")
            || !matches!(self.week.as_str(), "sun" | "mon")
        {
            return Err("Choose valid date, number and week formats.".into());
        }
        Ok(())
    }

    pub fn store(&self, tx: &rusqlite::Transaction<'_>) -> Result<()> {
        self.validate()?;
        tx.execute_batch(
            "CREATE TABLE IF NOT EXISTS regional_settings (
            singleton INTEGER PRIMARY KEY CHECK(singleton=1),
            dates TEXT NOT NULL, numbers TEXT NOT NULL, week TEXT NOT NULL);",
        )?;
        tx.execute(
            "INSERT INTO regional_settings VALUES(1,?1,?2,?3)
            ON CONFLICT(singleton) DO UPDATE SET dates=excluded.dates,
            numbers=excluded.numbers, week=excluded.week",
            params![self.dates, self.numbers, self.week],
        )?;
        Ok(())
    }

    pub fn read(c: &Connection) -> Result<Self> {
        if !c.query_row("SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type='table' AND name='regional_settings')", [], |row| row.get::<_, bool>(0))? {
            return Ok(Self::default());
        }
        let result = c.query_row(
            "SELECT dates,numbers,week FROM regional_settings WHERE singleton=1",
            [],
            |row| {
                Ok(Self {
                    dates: row.get(0)?,
                    numbers: row.get(1)?,
                    week: row.get(2)?,
                })
            },
        )?;
        result.validate()?;
        Ok(result)
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{dispatch, open_file};
    use serde_json::json;

    #[test]
    fn old_files_are_unchanged_and_invalid_updates_are_atomic() {
        let mut c = open_file(":memory:", Some("NZD")).unwrap();
        let before = c.total_changes();
        assert_eq!(Formats::read(&c).unwrap(), Formats::default());
        assert_eq!(before, c.total_changes());
        let f = json!({"dates":"mdy","numbers":"comma","week":"sun"});
        dispatch(
            &mut c,
            json!({"command":"save_regional_settings","formats":f}),
        )
        .unwrap();
        for key in ["dates", "numbers", "week", "currency"] {
            let mut bad = f.clone();
            bad[key] = json!("unknown");
            assert!(
                dispatch(
                    &mut c,
                    json!({"command":"save_regional_settings","formats":bad})
                )
                .is_err()
            );
        }
        assert_eq!(
            dispatch(&mut c, json!({"command":"regional_settings"})).unwrap(),
            f
        );
        assert_eq!(crate::currency::code(&c).unwrap(), "NZD");
    }

    #[test]
    fn no_pay_history_uses_the_files_own_budget_boundary() {
        for code in ["NZD", "USD"] {
            let mut c = open_file(":memory:", Some(code)).unwrap();
            crate::account(&c, "Everyday", "Everyday", "2027-01-01", 10000).unwrap();
            let cut = "2027-01-07";
            assert_eq!(crate::payday::next_payday(&c, cut).unwrap(), "2027-02-01");
            let tx = c.transaction().unwrap();
            crate::budget_period::save(&tx, 12, 1, true).unwrap();
            tx.commit().unwrap();
            assert_eq!(crate::payday::next_payday(&c, cut).unwrap(), "2027-01-12");
            assert_eq!(
                crate::payday::next_payday(&c, "2027-01-12").unwrap(),
                "2027-02-12"
            );
        }
    }

    #[test]
    fn file_formats_drive_csv_only_and_keep_exact_cents() {
        let mut c = open_file(":memory:", Some("EUR")).unwrap();
        let f = json!({"dates":"mdy","numbers":"comma","week":"sun"});
        dispatch(
            &mut c,
            json!({"command":"save_regional_settings","formats":f}),
        )
        .unwrap();
        let parse = |body: &str| {
            crate::file_statement(
                &c,
                "csv",
                &format!("Date;Payee;Amount;Currency\n{body}"),
                "auto",
            )
        };
        let row = &parse("03/04/2027;Cafe;-12,34;EUR").unwrap()[0];
        assert_eq!(row.date, "2027-03-04");
        assert_eq!(row.cents, -1234);
        assert!(parse("03/04/2027;Cafe;2,345;EUR").is_err());
        assert!(parse("03/04/2027;Cafe;2,30;GBP").is_err());
        assert!(parse("03/04/2027;Cafe;12.3,4;EUR").is_err());
        assert_eq!(parse("2027-04-03;Cafe;12.34;EUR").unwrap()[0].cents, 1234);
    }
}
