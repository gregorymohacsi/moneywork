//! Household report and correction safeguards. All movements are signed NZ cents.
use crate::{Result, assistant, budget_year, cents, date, get_i, get_str, position};
use chrono::{Months, NaiveDate};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

pub fn correct(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    let entry = get_i(v, "entry_id")?;
    let tx = c.transaction()?;
    let when = get_str(v, "date")?;
    date(when)?;
    let value = cents(get_str(v, "amount")?)?;
    let payee = get_str(v, "payee")?.trim();
    let memo = get_str(v, "memo")?.trim();
    let cat = crate::budget_targets::category_key(get_str(v, "category")?.trim())?;
    if v["approve"] != true
        || assistant::revision(&tx, account)? != get_i(v, "revision")?
        || payee.is_empty()
        || payee.len() > 512
        || memo.len() > 8192
        || value == 0
        || crate::transfer_review::transfer_label(&cat)
    {
        return Err("Check the posting and reload the register before saving.".into());
    }
    let n=tx.execute("UPDATE entries SET date=?3,payee=?4,cents=?5,category=?6,memo=?7
        WHERE id=?1 AND account_id=?2 AND kind IN ('manual','classified')
        AND source_id IS NULL AND transfer_ref IS NULL
        AND ?3>=(SELECT opening_date FROM accounts WHERE id=?2)
        AND NOT EXISTS(SELECT 1 FROM cleared WHERE entry_id=?1)
        AND NOT EXISTS(SELECT 1 FROM statements WHERE account_id=?2 AND (end>=?3 OR end>=entries.date))
        AND NOT EXISTS(SELECT 1 FROM statement_source_rows WHERE entry_id=?1)
        AND NOT EXISTS(SELECT 1 FROM entry_splits WHERE entry_id=?1)
        AND NOT EXISTS(SELECT 1 FROM bill_review WHERE entry_id=?1)",
        params![entry,account,when,payee,value,cat,memo])?;
    if n != 1 {
        return Err(
            "Only unmatched manual entries outside closed statements can change dates or amounts."
                .into(),
        );
    }
    tx.commit()?;
    Ok(json!({"updated":entry}))
}

pub fn bridge(
    c: &Connection,
    first: NaiveDate,
    cut: NaiveDate,
    as_of: &str,
    periods: &[Value],
) -> Result<Value> {
    let mut coverage = vec![];
    let mut q = c.prepare("SELECT id,name,opening_date FROM accounts ORDER BY id")?;
    let last = cut.to_string();
    let start = first.to_string();
    for r in q.query_map([], |r| {
        Ok((
            r.get::<_, i64>(0)?,
            r.get::<_, String>(1)?,
            r.get::<_, String>(2)?,
        ))
    })? {
        let (id, name, opened) = r?;
        let mut months = vec![];
        for i in 0..12 {
            let from = first + Months::new(i);
            let end = (from + Months::new(1)).pred_opt().unwrap();
            let status = if from > cut {
                "future"
            } else if end.min(cut) < date(&opened)? {
                "not open"
            } else {
                let proof = budget_year::period_status(
                    c,
                    &from.to_string(),
                    &end.min(cut).to_string(),
                    as_of,
                    Some(id),
                )?;
                if proof == "covered" && cut < end {
                    "to date"
                } else {
                    proof
                }
            };
            months.push(status);
        }
        let through: Option<String> = c.query_row(
            "SELECT max(end) FROM statements WHERE account_id=?1 AND end<=?2",
            params![id, as_of],
            |r| r.get(0),
        )?;
        coverage.push(json!({"id":id,"name":name,"months":months,"last":through}));
    }
    let mut variance = 0i64;
    let mut compared = 0;
    for p in periods.iter().filter(|p| p["comparable"] == true) {
        if let (Some(plan), Some(actual)) =
            (p["expense_plan"].as_i64(), p["expense_actual"].as_i64())
        {
            crate::budget::plus(
                &mut variance,
                plan.checked_sub(actual).ok_or("Variance overflow")?,
            )?;
            compared += 1;
        }
    }
    // Use the dated lender credit for debt reduction and the dated expense for interest.
    // Existing files acquire the optional component table on their first separate allocation.
    let principal: i64 = c.query_row(
        "SELECT coalesce(sum(l.principal),0)
        FROM loan_payments l JOIN entries e ON e.id=l.principal_entry WHERE e.date BETWEEN ?1 AND ?2",
        params![start, last],
        |r| r.get(0),
    )?;
    let interest_sql = if c.table_exists(None, "loan_interest_links")? {
        "SELECT coalesce(sum(l.interest),0) FROM loan_payments l
        LEFT JOIN loan_interest_links i ON i.cash_entry=l.cash_entry
        JOIN entries e ON e.id=coalesce(i.interest_entry,l.cash_entry)
        WHERE e.date BETWEEN ?1 AND ?2"
    } else {
        "SELECT coalesce(sum(l.interest),0) FROM loan_payments l
        JOIN entries e ON e.id=l.cash_entry WHERE e.date BETWEEN ?1 AND ?2"
    };
    let interest: i64 = c.query_row(interest_sql, params![start, last], |r| r.get(0))?;
    let cash: i64 = c.query_row(
        "SELECT coalesce(sum(e.cents),0) FROM entries e JOIN accounts a ON a.id=e.account_id
        WHERE e.date BETWEEN ?1 AND ?2 AND a.kind IN ('Cash','Everyday','Savings')",
        params![start, last],
        |r| r.get(0),
    )?;
    let before = position::balances(c, &first.pred_opt().unwrap().to_string())?;
    let after = position::balances(c, &last)?;
    let change = match (before["worth"].as_i64(), after["worth"].as_i64()) {
        (Some(a), Some(b))
            if !before["balances"].as_array().unwrap().is_empty() && cut >= first =>
        {
            b.checked_sub(a)
        }
        _ => None,
    };
    let evidence = periods
        .iter()
        .rev()
        .find(|p| matches!(p["source"].as_str(), Some("reconciled" | "export")))
        .map(|p| &p["end"]);
    Ok(
        json!({"coverage":coverage,"covered_through":evidence,"principal":principal,"interest":interest,"cash":cash,"worth_change":change,
        "variance":(compared>0).then_some(variance),"compared":compared,"valuation":after["value_status"]}),
    )
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn correction_is_atomic_and_requires_open_unmatched_manual_history() {
        let mut c = crate::db(":memory:").unwrap();
        crate::account(&c, "Daily", "Everyday", "2027-01-01", 10000).unwrap();
        let id=crate::dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-04","payee":"Fiction","category":"Other","amount":"-2"})).unwrap()["id"].clone();
        let mut v = json!({"id":1,"entry_id":id,"date":"2027-01-03","amount":"-3.45","payee":"Edited","memo":"test","category":"Food","revision":assistant::revision(&c,1).unwrap(),"approve":true});
        correct(&mut c, &v).unwrap();
        assert_eq!(crate::register(&c, 1).unwrap()["balance"], 9655);
        assert!(correct(&mut c, &v).is_err());
        v["revision"] = json!(assistant::revision(&c, 1).unwrap());
        crate::dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-05","opening":"100","closing":"96.55","cleared":[id]})).unwrap();
        assert!(correct(&mut c, &v).is_err());
    }
}
