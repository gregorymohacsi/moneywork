use crate::{Result, cents, get_i, get_str};
use rusqlite::{Connection, OptionalExtension, params};
use serde_json::{Value, json};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS loan_payments(cash_entry INTEGER PRIMARY KEY REFERENCES entries(id),principal_entry INTEGER UNIQUE NOT NULL REFERENCES entries(id),principal INTEGER NOT NULL,interest INTEGER NOT NULL,cash_category TEXT NOT NULL,cash_kind TEXT NOT NULL,loan_category TEXT NOT NULL,loan_kind TEXT NOT NULL);")?;
    Ok(())
}
fn unlocked(c: &Connection, id: i64) -> Result<()> {
    if c.query_row(
        "SELECT EXISTS(SELECT 1 FROM cleared WHERE entry_id=?1)",
        [id],
        |r| r.get::<_, bool>(0),
    )? {
        return Err(
            "Reconciled loan entries are protected. Review statement history first.".into(),
        );
    }
    Ok(())
}
fn separate(c: &Connection, id: i64) -> Result<Option<i64>> {
    if !c.table_exists(None, "loan_interest_links")? {
        return Ok(None);
    }
    Ok(c.query_row(
        "SELECT interest_entry FROM loan_interest_links WHERE cash_entry=?1",
        [id],
        |r| r.get(0),
    )
    .optional()?)
}
pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let tx = c.transaction()?;
    let answer = apply(&tx, v)?;
    tx.commit()?;
    Ok(answer)
}

// Also used inside the reviewed household transaction.
pub(crate) fn apply(tx: &Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    let id = get_i(v, "entry_id")?;
    let command = get_str(v, "command")?;
    let (total,date,kind,peer,account_type):(i64,String,String,Option<i64>,String)=tx.query_row("SELECT e.cents,e.date,e.kind,e.transfer_ref,a.kind FROM entries e JOIN accounts a ON a.id=e.account_id WHERE e.account_id=?1 AND e.id=?2",params![account,id],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?,r.get(3)?,r.get(4)?)))?;
    if command == "loan_detail" || command == "undo_loan" {
        let (p,n,interest,cc,ck,lc,lk):(i64,i64,i64,String,String,String,String)=tx.query_row("SELECT principal_entry,principal,interest,cash_category,cash_kind,loan_category,loan_kind FROM loan_payments WHERE cash_entry=?1",[id],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?,r.get(3)?,r.get(4)?,r.get(5)?,r.get(6)?)))?;
        let component = separate(&tx, id)?;
        if command == "loan_detail" {
            let (loan,credited,balance):(i64,String,i64)=tx.query_row("SELECT a.id,e.date,a.opening_cents+(SELECT sum(cents) FROM entries WHERE account_id=a.id AND date<=e.date) FROM entries e JOIN accounts a ON e.account_id=a.id WHERE e.id=?1",[p],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?)))?;
            let posting = |entry: i64| -> Result<Value> {
                Ok(tx.query_row(
                    "SELECT e.date, r.reviewed, c.entry_id IS NOT NULL
                     FROM entries e LEFT JOIN statement_source_rows r ON r.entry_id=e.id
                     LEFT JOIN cleared c ON c.entry_id=e.id WHERE e.id=?1",
                    [entry],
                    |r| Ok(json!({"date":r.get::<_,String>(0)?, "reviewed":r.get::<_,Option<bool>>(1)?,
                        "closed":r.get::<_,bool>(2)?})),
                )?)
            };
            return Ok(
                json!({"principal_id":p,"principal":n,"interest":interest,"interest_id":component,
                "cash_evidence":posting(id)?, "credit_evidence":posting(p)?,
                "interest_evidence":posting(component.unwrap_or(id))?,
                "account":loan,"date":credited,"balance":balance}),
            );
        }
        if get_i(v, "principal_id")? != p || peer != Some(p) {
            return Err("Loan allocation changed. Reopen it.".into());
        }
        unlocked(&tx, id)?;
        unlocked(&tx, p)?;
        if let Some(other) = component {
            unlocked(&tx, other)?;
            tx.execute("DELETE FROM entry_splits WHERE entry_id=?1", [other])?;
            tx.execute("DELETE FROM loan_interest_links WHERE cash_entry=?1", [id])?;
        }
        tx.execute("DELETE FROM entry_splits WHERE entry_id=?1", [id])?;
        tx.execute(
            "UPDATE entries SET category=?1,kind=?2,transfer_ref=NULL WHERE id=?3",
            params![cc, ck, id],
        )?;
        tx.execute(
            "UPDATE entries SET category=?1,kind=?2,transfer_ref=NULL WHERE id=?3",
            params![lc, lk, p],
        )?;
        tx.execute("DELETE FROM loan_payments WHERE cash_entry=?1", [id])?;
        return Ok(json!({"restored":true}));
    }
    let principal = cents(get_str(v, "principal")?)?;
    let interest = cents(get_str(v, "interest")?)?;
    let extra = v["interest_id"].as_i64().filter(|n| *n != 0);
    unlocked(&tx, id)?;
    if let Some(other) = extra {
        unlocked(&tx, other)?;
        if other==id || interest<=0 || !tx.query_row("SELECT EXISTS(SELECT 1 FROM entries e WHERE id=?1 AND account_id=?2 AND cents=?3
            AND e.date BETWEEN date(?4,'-7 days') AND date(?4,'+7 days') AND transfer_ref IS NULL
            AND kind NOT IN ('transfer','loan_payment') AND NOT EXISTS(SELECT 1 FROM entry_splits WHERE entry_id=e.id))",
            params![other,account,-interest,date],|r|r.get::<_,bool>(0))?{
            return Err("Select a separate, unallocated interest debit in this account within seven days.".into());
        }
    }
    if total >= 0
        || principal <= 0
        || interest < 0
        || principal.checked_add(if extra.is_some() { 0 } else { interest }) != total.checked_neg()
        || !matches!(account_type.as_str(), "Everyday" | "Cash" | "Savings")
        || kind == "transfer"
        || peer.is_some()
    {
        return Err(
            "Enter statement principal and interest that add to the selected cash withdrawal."
                .into(),
        );
    }
    if !crate::splits::parts(&tx, id)?.is_empty() {
        return Err("Restore the existing allocation before reviewing this payment.".into());
    }
    let mut q=tx.prepare("SELECT e.id,e.date,e.payee,a.name FROM entries e JOIN accounts a ON a.id=e.account_id WHERE a.kind IN ('Loan','Mortgage') AND e.cents=?1 AND e.date BETWEEN date(?2,'-31 days') AND date(?2,'+31 days') AND e.transfer_ref IS NULL AND NOT EXISTS(SELECT 1 FROM cleared WHERE entry_id=e.id) AND e.kind!='transfer' AND NOT EXISTS(SELECT 1 FROM entry_splits s WHERE s.entry_id=e.id) ORDER BY abs(julianday(e.date)-julianday(?2)),e.id")?;
    let matches=q.query_map(params![principal,date],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"date":r.get::<_,String>(1)?,"payee":r.get::<_,String>(2)?,"account":r.get::<_,String>(3)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    drop(q);
    if command == "loan_candidates" {
        return Ok(json!(matches));
    }
    let p = get_i(v, "principal_id")?;
    if !matches.iter().any(|r| r["id"] == p) {
        return Err("Select a matching principal credit from the loan register.".into());
    }
    let category = get_str(v, "category")?.trim();
    if category.is_empty() || crate::transfer_review::transfer_label(&category) {
        return Err("Choose the interest expense category.".into());
    }
    tx.execute("INSERT INTO loan_payments SELECT c.id,p.id,?1,?2,c.category,c.kind,p.category,p.kind FROM entries c,entries p WHERE c.id=?3 AND p.id=?4",params![principal,interest,id,p])?;
    tx.execute(
        "INSERT INTO entry_splits VALUES(?1,0,'Transfer',?2)",
        params![id, -principal],
    )?;
    if let Some(other) = extra {
        tx.execute_batch("CREATE TABLE IF NOT EXISTS loan_interest_links(cash_entry INTEGER PRIMARY KEY REFERENCES loan_payments(cash_entry),interest_entry INTEGER UNIQUE NOT NULL REFERENCES entries(id));")?;
        tx.execute(
            "INSERT INTO loan_interest_links VALUES(?1,?2)",
            params![id, other],
        )?;
        // One expense allocation on the original debit. The principal-only
        // posting has no additional cash or interest split.
        tx.execute(
            "INSERT INTO entry_splits VALUES(?1,0,?2,?3)",
            params![other, category, -interest],
        )?;
    } else if interest != 0 {
        tx.execute(
            "INSERT INTO entry_splits VALUES(?1,1,?2,?3)",
            params![id, category, -interest],
        )?;
    }
    tx.execute("UPDATE entries SET kind='loan_payment',category='Loan payment',transfer_ref=?1 WHERE id=?2",params![p,id])?;
    tx.execute(
        "UPDATE entries SET kind='transfer',category='Transfer',transfer_ref=?1 WHERE id=?2",
        params![id, p],
    )?;
    Ok(json!({"linked":true}))
}
#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, db, dispatch, register};
    #[test]
    fn principal_reduces_debt_interest_is_expense_and_undo_is_exact() {
        let mut c = db(":memory:").unwrap();
        account(&c, "Cash", "Everyday", "2027-01-01", 200000).unwrap();
        account(&c, "Loan", "Mortgage", "2027-01-01", -5000000).unwrap();
        let cash=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-10","payee":"Mortgage debit","category":"Other","amount":"-1000"})).unwrap();
        let debt=dispatch(&mut c,json!({"command":"add_entry","id":2,"date":"2027-01-11","payee":"Principal paid","category":"Other","amount":"800"})).unwrap();
        let mut v = json!({"command":"link_loan","id":1,"entry_id":cash["id"],"principal_id":debt["id"],"principal":"800.00","interest":"199.99","category":"Housing / Mortgage interest"});
        assert!(command(&mut c, &v).is_err());
        v["interest"] = json!("200.00");
        let before = register(&c, 1).unwrap();
        command(&mut c, &v).unwrap();
        assert!(command(&mut c, &v).is_err());
        let r = crate::report::command(
            &c,
            &json!({"command":"monthly_report","month":"2027-01-01"}),
        )
        .unwrap();
        assert_eq!(r["spent"], 20000);
        assert_eq!(r["received"], 0);
        assert_eq!(r["worth"], -4820000);
        assert_eq!(register(&c, 1).unwrap()["balance"], 100000);
        assert_eq!(register(&c, 2).unwrap()["balance"], -4920000);
        v["command"] = json!("undo_loan");
        command(&mut c, &v).unwrap();
        assert_eq!(register(&c, 1).unwrap(), before);
    }
}

#[cfg(test)]
#[test]
fn synthetic_148_22_repayment_import_order_and_replay() {
    use crate::{account, db, dispatch, register};
    for separate in [false, true] {
        for lender_first in [false, true] {
            let mut c = db(":memory:").unwrap();
            account(&c, "Everyday", "Everyday", "2027-01-01", 200000).unwrap();
            account(&c, "Loan", "Loan", "2027-01-01", -500000).unwrap();
            let mut import = |account: i64, cents: i64, key: &str| {
                let row = json!({"date":"2027-01-10","payee":"Fictional lender","cents":cents,"category":"Uncategorised","source_id":key,"kind":"unreviewed"});
                dispatch(
                    &mut c,
                    json!({"command":"commit","id":account,"entries":[row]}),
                )
                .unwrap();
                c.last_insert_rowid()
            };
            if lender_first {
                import(2, 10000, "common");
            }
            import(1, if separate { -10000 } else { -14822 }, "common");
            if separate {
                import(1, -4822, "interest");
            }
            if !lender_first {
                import(2, 10000, "common");
            }
            let id = |account, key| {
                c.query_row(
                    "SELECT id FROM entries WHERE account_id=?1 AND source_id=?2",
                    params![account, key],
                    |r| r.get::<_, i64>(0),
                )
                .unwrap()
            };
            let cash = id(1, "common");
            let credit = id(2, "common");
            let interest = separate.then(|| id(1, "interest"));
            let mut v = json!({"command":"link_loan","id":1,"entry_id":cash,"principal_id":credit,"principal":"100","interest":"48.22","interest_id":interest,"category":"Finance / Interest"});
            dispatch(&mut c, v.clone()).unwrap();
            assert!(dispatch(&mut c, v.clone()).is_err());
            for (a, n) in [(1, if separate { -10000 } else { -14822 }), (2, 10000)] {
                let row = crate::Entry {
                    date: "2027-01-10".into(),
                    payee: "Fictional lender".into(),
                    cents: n,
                    category: "Uncategorised".into(),
                    source_id: Some("common".into()),
                    kind: "unreviewed".into(),
                    memo: String::new(),
                    bank_type: None,
                };
                assert_eq!(
                    crate::import_review::rows(&c, a, &[row]).unwrap()[0].status,
                    "duplicate"
                );
            }
            let r = dispatch(
                &mut c,
                json!({"command":"monthly_report","month":"2027-01-01"}),
            )
            .unwrap();
            assert_eq!(register(&c, 1).unwrap()["balance"], 185178);
            assert_eq!(register(&c, 2).unwrap()["balance"], -490000);
            assert_eq!(r["spent"], 4822);
            assert_eq!(r["received"], 0);
            assert_eq!(r["worth"], -304822);
            v["command"] = json!("loan_detail");
            assert_eq!(dispatch(&mut c, v.clone()).unwrap()["interest"], 4822);
            let report = |first: &str, end: &str| {
                crate::ledger_review::bridge(
                    &c,
                    crate::date(first).unwrap(),
                    crate::date(end).unwrap(),
                    end,
                    &[],
                )
                .unwrap()
            };
            let all = report("2027-01-01", "2027-01-31");
            assert_eq!(all["principal"], 10000);
            assert_eq!(all["interest"], 4822);
            if let Some(component) = interest {
                c.execute("UPDATE entries SET date='2027-12-31' WHERE id=?1", [cash])
                    .unwrap();
                c.execute(
                    "UPDATE entries SET date='2028-01-01' WHERE id=?1",
                    [component],
                )
                .unwrap();
                c.execute("UPDATE entries SET date='2028-01-02' WHERE id=?1", [credit])
                    .unwrap();
                let dec = report("2027-01-01", "2027-12-31");
                let jan = report("2028-01-01", "2028-01-01");
                assert_eq!(dec["cash"], -10000);
                assert_eq!(dec["principal"], 0);
                assert_eq!(dec["interest"], 0);
                assert_eq!(jan["cash"], -4822);
                assert_eq!(jan["interest"], 4822);
                assert_eq!(jan["principal"], 0);
                assert_eq!(report("2028-01-01", "2028-01-02")["principal"], 10000);
            }
            v["command"] = json!("undo_loan");
            dispatch(&mut c, v).unwrap();
            assert_eq!(register(&c, 1).unwrap()["balance"], 185178);
        }
    }
}
