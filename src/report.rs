use super::{Result, date, get_str};
use chrono::{Datelike, Months};
use rusqlite::Connection;
use serde_json::{Value, json};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS budgets(month TEXT NOT NULL,category TEXT NOT NULL COLLATE NOCASE,planned INTEGER NOT NULL CHECK(planned>=0),PRIMARY KEY(month,category));")?;
    Ok(())
}
pub fn carry(c: &mut Connection, month: &str) -> Result<Value> {
    let dest = date(month)?;
    if dest.day() != 1 {
        return Err("Use the first date of the target month.".into());
    }
    let source = dest
        .checked_sub_months(Months::new(1))
        .ok_or("No preceding month.")?
        .to_string();
    let tx = c.transaction()?;
    let copied = crate::budget_history::copy_missing(&tx, &source, month)?;
    tx.commit()?;
    Ok(json!({"copied":copied,"source":source}))
}
pub fn command(c: &Connection, v: &Value) -> Result<Value> {
    let month = get_str(v, "month")?;
    let from = date(month)?;
    if from.day() != 1 {
        return Err("Use the first date of a calendar month.".into());
    }
    let next = from
        .checked_add_months(Months::new(1))
        .ok_or("Date overflow")?
        .to_string();
    if v["command"] == "save_budget" {
        let category = get_str(v, "category")?.trim();
        if category.is_empty() || category.eq_ignore_ascii_case("transfer") {
            return Err("Choose a spending category.".into());
        }
        let flow = if v["flow"] == "Income" {
            "Income"
        } else {
            "Expense"
        };
        crate::budget_history::save_legacy(c, month, category, flow, get_str(v, "amount")?)?;
        return Ok(json!({"saved":true}));
    }
    let month_end = date(&next)?.pred_opt().ok_or("Date overflow")?.to_string();
    let through = if v.get("through").is_some() {
        get_str(v, "through")?
    } else {
        &month_end
    };
    date(through)?;
    if through < month || through > month_end.as_str() {
        return Err("Choose a report date in the selected month.".into());
    }
    let spending = crate::spending::read(
        c,
        None,
        crate::spending::Scope {
            from: month.to_owned(),
            through: through.to_owned(),
            category: None,
        },
        crate::spending::View::HouseholdSummary,
    )?;
    let mut report = crate::position::balances(c, through)?;
    let categories=spending.categories.iter().map(|row|{
        // Keep the original numeric fields for monthly_report consumers.
        let planned=row.planned.unwrap_or(0);
        json!({"category":row.category,"planned":planned,"target_source":row.target_source,"spent":row.spent,"received":row.received,"remaining":planned-row.spent})
    }).collect::<Vec<_>>();
    report["through"] = json!(through);
    report["categories"] = json!(categories);
    report["expense_plan"] = json!(spending.planned);
    report["unallocated"] = json!(spending.unallocated);
    report["received"] = json!(spending.received);
    report["spent"] = json!(spending.spent);
    report["net"] = json!(spending.net);
    Ok(report)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, db, dispatch};
    #[test]
    fn report_period_transfers_and_month_end_liabilities() {
        let mut c = db(":memory:").unwrap();
        for (n, k, d, b) in [
            ("Cash", "Cash", "2027-01-01", 10000),
            ("Card", "Credit card", "2027-01-01", -3000),
            ("Later", "Cash", "2027-02-01", 44444),
        ] {
            account(&c, n, k, d, b).unwrap();
        }
        dispatch(
            &mut c,
            json!({"command":"transfer","date":"2027-01-10","from":1,"to":2,"amount":"5.00"}),
        )
        .unwrap();
        for (d, n) in [
            ("2027-01-31", "-12.34"),
            ("2027-01-31", "2.00"),
            ("2027-02-01", "50.00"),
        ] {
            dispatch(&mut c,json!({"command":"add_entry","id":1,"date":d,"payee":"Example","category":"Food","amount":n})).unwrap();
        }
        command(&c,&json!({"command":"save_budget","category":"food","amount":"15.00","month":"2027-01-01"})).unwrap();
        let r = command(
            &c,
            &json!({"command":"monthly_report","month":"2027-01-01"}),
        )
        .unwrap();
        assert_eq!(r["categories"][0]["remaining"], 266);
        assert_eq!(r["net"], -1034);
        assert_eq!(r["worth"], 5966);
        assert_eq!(r["balances"].as_array().unwrap().len(), 2);
        assert_eq!(r["received"], 200);
    }
}
