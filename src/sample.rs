use crate::{Entry, Result, account, entry};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

/// Fictional household opened only by the explicit sample command.
pub fn create(c: &mut Connection) -> Result<Value> {
    crate::currency::require_nz(c)?;
    let tx = c.transaction()?;
    let count: i64 = tx.query_row("SELECT count(*) FROM accounts", [], |r| r.get(0))?;
    if count != 0 {
        return Err("A sample must start in an empty file.".into());
    }
    let current = account(&tx, "Sample everyday", "Everyday", "2027-01-01", 180000)?;
    let savings = account(&tx, "Sample savings", "Savings", "2027-01-01", 300000)?;
    let mut ledger: Vec<(String, String, i64, String)> = Vec::new();
    let mut add = |month: u32, day: u32, name: &str, n: i64, category: &str| {
        ledger.push((
            format!("2027-{month:02}-{day:02}"),
            name.into(),
            n,
            category.into(),
        ))
    };
    for (day, amount) in [(3, -5482), (10, -7139), (17, -6350), (24, -8124)] {
        add(
            1,
            day,
            "Market Lane Grocer",
            amount,
            "Household / Groceries",
        );
    }
    for (day, amount) in [(6, -6319), (20, -7240)] {
        add(1, day, "Harbour Fuel", amount, "Transport / Fuel");
    }
    for day in [8, 22] {
        add(1, day, "Sample employer", 130000, "Income / Salary");
    }
    for day in [10, 24] {
        add(
            1,
            day,
            "Home loan interest",
            -55000,
            "Housing / Mortgage interest",
        );
    }
    for day in [2, 4, 7, 9, 13, 16, 19, 21, 26, 29] {
        add(1, day, "Station Cafe", -450, "Dining / Coffee");
    }
    for day in [4, 5, 11, 12, 18, 25, 26] {
        add(1, day, "City bus", -375, "Transport / Bus");
    }
    add(1, 18, "School stationery", -3000, "Education / Supplies");
    add(1, 20, "Sample Power", -9527, "Household / Power");
    add(1, 27, "Sample Broadband", -5990, "Household / Internet");
    for (day, amount) in [(2, -7892), (6, -6907)] {
        add(
            2,
            day,
            "Market Lane Grocer",
            amount,
            "Household / Groceries",
        );
    }
    add(2, 4, "Harbour Fuel", -6132, "Transport / Fuel");
    add(2, 5, "Sample employer", 130000, "Income / Salary");
    add(
        2,
        7,
        "Home loan interest",
        -55000,
        "Housing / Mortgage interest",
    );
    for day in [2, 4, 8] {
        add(2, day, "Station Cafe", -450, "Dining / Coffee");
        add(2, day, "City bus", -375, "Transport / Bus");
    }
    add(2, 8, "Harbour Books", -1850, "Uncategorised");
    ledger.sort_by(|a, b| a.0.cmp(&b.0));
    for (i, (day, name, n, category)) in ledger.iter().enumerate() {
        entry(
            &tx,
            current,
            &Entry {
                date: day.clone(),
                payee: name.clone(),
                cents: *n,
                category: category.clone(),
                kind: if category == "Uncategorised" {
                    "unreviewed"
                } else {
                    "classified"
                }
                .into(),
                memo: String::new(),
                bank_type: None,
                source_id: Some(format!("fictional-{i}")),
            },
        )?;
    }
    for month in ["2027-01", "2027-02"] {
        crate::payday::record_import(
            &tx,
            current,
            ledger
                .iter()
                .map(|e| e.0.as_str())
                .filter(|s| s.starts_with(month)),
        )?;
    }
    let movement = |id, n| {
        entry(
            &tx,
            id,
            &Entry {
                date: "2027-01-29".into(),
                payee: "Savings transfer".into(),
                category: "Transfer".into(),
                kind: "transfer".into(),
                memo: String::new(),
                bank_type: None,
                source_id: None,
                cents: n,
            },
        )
    };
    let debit = movement(current, -25000)?;
    let credit = movement(savings, 25000)?;
    tx.execute(
        "UPDATE entries SET transfer_ref=?2 WHERE id=?1",
        params![debit, credit],
    )?;
    tx.execute(
        "UPDATE entries SET transfer_ref=?2 WHERE id=?1",
        params![credit, debit],
    )?;
    tx.execute("INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,'2027-01-01','2027-01-31',180000,238704)",[current])?;
    let statement = tx.last_insert_rowid();
    tx.execute("INSERT INTO cleared(entry_id,statement_id) SELECT id,?1 FROM entries WHERE account_id=?2 AND date<='2027-01-31'",params![statement,current])?;
    for month in ["2027-01-01", "2027-02-01"] {
        for (cat, n) in [
            ("Housing / Mortgage interest", 110000),
            ("Household / Groceries", 30000),
            ("Transport / Fuel", 13500),
            ("Dining / Coffee", 4000),
            ("Transport / Bus", 3000),
            ("Education / Supplies", 3000),
            ("Household / Power", 10000),
            ("Household / Internet", 6000),
        ] {
            tx.execute(
                "INSERT INTO budgets(month,category,planned) VALUES(?1,?2,?3)",
                params![month, cat, n],
            )?;
        }
        tx.execute("INSERT INTO income_budgets(month,category,planned) VALUES(?1,'Income / Salary',260000)",[month])?;
    }
    for (name, day, freq, n, category) in [
        (
            "Weekly groceries",
            "2027-02-13",
            "weekly",
            -8200,
            "Household / Groceries",
        ),
        (
            "Home loan interest",
            "2027-02-21",
            "fortnightly",
            -55000,
            "Housing / Mortgage interest",
        ),
        (
            "Sample employer payday",
            "2027-02-19",
            "fortnightly",
            130000,
            "Income / Salary",
        ),
        (
            "Electricity",
            "2027-02-17",
            "monthly",
            -10500,
            "Household / Power",
        ),
        (
            "Broadband",
            "2027-02-27",
            "monthly",
            -5990,
            "Household / Internet",
        ),
    ] {
        tx.execute("INSERT INTO schedules(account_id,name,start,frequency,cents,category) VALUES(?1,?2,?3,?4,?5,?6)",params![current,name,day,freq,n,category])?;
    }
    tx.execute(
        "INSERT INTO scenarios(account_id,name) VALUES(?1,'Car repairs before payday')",
        [current],
    )?;
    let variant = tx.last_insert_rowid();
    tx.execute("INSERT INTO scenario_events(scenario_id,date,name,cents,category,flow) VALUES(?1,'2027-02-15','Workshop estimate',-48000,'Transport / Repairs','Expense')",[variant])?;
    tx.execute("INSERT INTO scenario_events(scenario_id,date,name,cents,category,flow) VALUES(?1,'2027-02-24','Parts refund',6500,'Transport / Repairs','Expense')",[variant])?;
    tx.execute("INSERT INTO budget_view(singleton,account_id,month,as_of,buffer,scenario_id) VALUES(1,?1,'2027-02-01','2027-02-08',230000,NULL)",[current])?;
    tx.commit()?;
    Ok(json!({"id":current}))
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn fictional_register_and_reconciliation_agree() {
        let mut c = crate::db(":memory:").unwrap();
        create(&mut c).unwrap();
        assert!(create(&mut c).is_err());
        let register = crate::register(&c, 1).unwrap();
        assert_eq!(register["balance"], 288448);
        assert_eq!(register["rows"].as_array().unwrap().len() - 1, 43);
        let feb = crate::budget::view(&c, 1, "2027-02-01", "2027-02-08", 0, 230000, true).unwrap();
        assert_eq!(feb["statement_end"], "2027-01-31");
        assert_eq!(feb["unreviewed"], 1);
        assert_eq!(feb["baseline_summary"]["low"], 269748);
        let bills = crate::bill_check::read(&c, 1, "2027-02-08").unwrap();
        assert_eq!(bills["basis"], "scheduled");
        assert_eq!(bills["next_payday"], "2027-02-19");
        assert_eq!(bills["reserved"], 18700);
        assert_eq!(bills["cash_after_bills"], 269748);
        let jan = crate::budget::view(&c, 1, "2027-01-01", "2027-01-31", 0, 0, true).unwrap();
        assert_eq!(jan["baseline_summary"]["closing"], 238704);
    }
}
