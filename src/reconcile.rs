use super::{Result, cents, date, get_i, get_str};
use chrono::Days;
use rusqlite::{Connection, OptionalExtension, params};
use serde_json::{Value, json};
use std::collections::HashSet;

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch(
        "CREATE TABLE IF NOT EXISTS statements(
        id INTEGER PRIMARY KEY AUTOINCREMENT,account_id INTEGER NOT NULL REFERENCES accounts(id),
        start TEXT NOT NULL,end TEXT NOT NULL,opening INTEGER NOT NULL,closing INTEGER NOT NULL,
        UNIQUE(account_id,end));
        CREATE TABLE IF NOT EXISTS cleared(entry_id INTEGER PRIMARY KEY REFERENCES entries(id),
        statement_id INTEGER NOT NULL REFERENCES statements(id) ON DELETE CASCADE);",
    )?;
    Ok(())
}
fn previous(c: &Connection, account: i64) -> Result<(String, i64)> {
    let last: Option<(String, i64)> = c
        .query_row(
            "SELECT end,closing FROM statements WHERE account_id=?1 ORDER BY end DESC LIMIT 1",
            [account],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?;
    match last {
        Some((end, closing)) => Ok((
            date(&end)?
                .checked_add_days(Days::new(1))
                .ok_or("Date overflow")?
                .to_string(),
            closing,
        )),
        None => Ok(c.query_row(
            "SELECT opening_date,opening_cents FROM accounts WHERE id=?1",
            [account],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )?),
    }
}
fn candidates(c: &Connection, account: i64, start: &str, end: &str) -> Result<Vec<Value>> {
    if date(end)? < date(start)? {
        return Err("Ending date precedes the next statement period.".into());
    }
    let extra = if crate::rules::installed(c)? {
        "EXISTS(SELECT 1 FROM bank_clearance b WHERE b.entry_id=e.id),EXISTS(SELECT 1 FROM transaction_marks t WHERE t.entry_id=e.id AND flag=1)"
    } else {
        "0,0"
    };
    let mut q = c.prepare(&format!(
        "WITH review AS ({}) SELECT e.id,e.date,e.payee,e.cents,e.kind,e.pending_review,{extra}
        FROM review e LEFT JOIN cleared x ON x.entry_id=e.id
        WHERE e.account_id=?1 AND e.date<=?2 AND x.entry_id IS NULL ORDER BY e.date,e.id",
        crate::inbox::REVIEW_POSTINGS
    ))?;
    Ok(q.query_map(params![account,end],|r|{
        let day:String=r.get(1)?;
        Ok(json!({"id":r.get::<_,i64>(0)?,"outstanding":day.as_str()<start,"date":day,"payee":r.get::<_,String>(2)?,"cents":r.get::<_,i64>(3)?,"kind":r.get::<_,String>(4)?,"pending":r.get::<_,bool>(5)?||r.get::<_,bool>(7)?,"marked":r.get::<_,bool>(6)?}))
    })?.collect::<rusqlite::Result<Vec<_>>>()?)
}
pub fn history(c: &Connection, account: i64) -> Result<Value> {
    let mut q=c.prepare("SELECT s.id,s.start,s.end,s.opening,s.closing,count(x.entry_id) FROM statements s LEFT JOIN cleared x ON x.statement_id=s.id WHERE s.account_id=?1 GROUP BY s.id ORDER BY s.end DESC")?;
    Ok(json!(q.query_map([account],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"start":r.get::<_,String>(1)?,"end":r.get::<_,String>(2)?,"opening":r.get::<_,i64>(3)?,"closing":r.get::<_,i64>(4)?,"count":r.get::<_,i64>(5)?})))?.collect::<rusqlite::Result<Vec<_>>>()?))
}
pub fn period(c: &Connection, account: i64, end: Option<&str>) -> Result<Value> {
    let (start, opening) = previous(c, account)?;
    let rows = end
        .map(|day| candidates(c, account, &start, day))
        .transpose()?;
    let stamp = crate::matching::digest(&(account, &start, end, opening, &rows))?;
    Ok(json!({"start":start,"opening":opening,"rows":rows,"stamp":stamp}))
}
#[derive(serde::Serialize, serde::Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Closing {
    start: String,
    end: String,
    opening: String,
    closing: String,
    cleared: Vec<i64>,
}
impl Closing {
    pub fn review(&self, c: &Connection, account: i64) -> Result<Value> {
        let (start, opening) = previous(c, account)?;
        if self.start != start {
            return Err("Statement history changed. Reopen reconciliation.".into());
        }
        if cents(&self.opening)? != opening {
            return Err(
                "Statement opening does not agree with the previous reconciled balance.".into(),
            );
        }
        let rows = candidates(c, account, &start, &self.end)?;
        let ids: HashSet<_> = self.cleared.iter().copied().collect();
        let mut calculated = opening;
        let mut found = 0;
        for row in rows {
            if ids.contains(&get_i(&row, "id")?) {
                if row["pending"] == true {
                    return Err(
                        "Review selected imports in the statement inbox before reconciling.".into(),
                    );
                }
                found += 1;
                calculated = calculated
                    .checked_add(get_i(&row, "cents")?)
                    .ok_or("Balance overflow")?;
            }
        }
        if found != self.cleared.len() {
            return Err("Invalid, duplicate or previously cleared selection.".into());
        }
        let closing = cents(&self.closing)?;
        if calculated != closing {
            return Err(format!(
                "Cleared balance differs from statement closing by {} cents.",
                i128::from(calculated) - i128::from(closing)
            )
            .into());
        }
        Ok(
            json!({"start":start,"end":self.end,"opening":opening,"closing":closing,"cleared":self.cleared}),
        )
    }
    pub fn finish(&self, c: &Connection, account: i64) -> Result<Value> {
        let review = self.review(c, account)?;
        let closing = get_i(&review, "closing")?;
        c.execute(
            "INSERT INTO statements(account_id,start,end,opening,closing) VALUES(?1,?2,?3,?4,?5)",
            params![
                account,
                self.start,
                self.end,
                get_i(&review, "opening")?,
                closing
            ],
        )?;
        let id = c.last_insert_rowid();
        for entry in &self.cleared {
            c.execute(
                "INSERT INTO cleared(entry_id,statement_id) VALUES(?1,?2)",
                params![entry, id],
            )?;
        }
        crate::rules::install(c)?;
        crate::rules::note(
            c,
            account,
            None,
            &format!(
                "Reconciled through {} • {} entries • difference $0.00",
                self.end,
                self.cleared.len()
            ),
        )?;
        Ok(json!({"id":id,"closing":closing,"difference":0}))
    }
}
pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    match get_str(v, "command")? {
        "statement_history" => history(c, account),
        "undo_statement" => {
            let tx = c.transaction()?;
            let changed=tx.execute("DELETE FROM statements WHERE id=?1 AND id=(SELECT id FROM statements WHERE account_id=?2 ORDER BY end DESC LIMIT 1)",params![get_i(v,"statement_id")?,account])?;
            if changed != 1 {
                return Err("Only the latest statement for this account can be undone.".into());
            }
            crate::rules::install(&tx)?;
            crate::rules::note(
                &tx,
                account,
                None,
                &format!("Reopened statement #{}", get_i(v, "statement_id")?),
            )?;
            tx.commit()?;
            Ok(json!({"undone":true}))
        }
        "statement_period" => period(c, account, None),
        "statement_items" => {
            let (start, _) = previous(c, account)?;
            if get_str(v, "start")? != start {
                return Err("Statement history changed. Reopen reconciliation.".into());
            }
            Ok(json!(candidates(c, account, &start, get_str(v, "end")?)?))
        }
        _ => {
            let closing = Closing {
                start: get_str(v, "start")?.into(),
                end: get_str(v, "end")?.into(),
                opening: get_str(v, "opening")?.into(),
                closing: get_str(v, "closing")?.into(),
                cleared: serde_json::from_value(v["cleared"].clone())?,
            };
            let tx = c.transaction()?;
            let result = closing.finish(&tx, account)?;
            tx.commit()?;
            Ok(result)
        }
    }
}

pub fn totals(c: &Connection, id: i64, end: &str, ids: &[i64], closing: &str) -> Result<Value> {
    let (start, opening) = previous(c, id)?;
    let rows = candidates(c, id, &start, end)?;
    let mut selected: HashSet<_> = ids.iter().copied().collect();
    if selected.len() != ids.len() {
        return Err("Repeated posting.".into());
    }
    let mut balance = opening;
    let mut pending = 0;
    for row in rows {
        if selected.remove(&get_i(&row, "id")?) {
            balance = balance
                .checked_add(get_i(&row, "cents")?)
                .ok_or("Balance overflow.")?;
            if row["pending"] == true {
                pending += 1;
            }
        }
    }
    if !selected.is_empty() {
        return Err("Reload the statement before selecting postings.".into());
    }
    let difference = cents(closing).ok().and_then(|v| balance.checked_sub(v));
    Ok(json!({"balance":balance,"difference":difference,"pending":pending}))
}
pub fn mark(
    c: &Connection,
    id: i64,
    end: &str,
    ids: &[i64],
    stamp: &str,
    approve: bool,
) -> Result<Value> {
    let current = period(c, id, Some(end))?;
    if !approve || current["stamp"] != stamp {
        return Err("Reload the current statement and confirm the selection.".into());
    }
    let sum = totals(c, id, end, ids, "")?;
    if sum["pending"] != 0 {
        return Err("Review the selected imports before clearing them.".into());
    }
    crate::rules::install(c)?;
    c.execute("DELETE FROM bank_clearance WHERE entry_id IN(SELECT id FROM entries WHERE account_id=?1 AND date<=?2)
        AND entry_id NOT IN(SELECT entry_id FROM cleared)",params![id,end])?;
    for key in ids {
        c.execute("INSERT INTO bank_clearance(entry_id) VALUES(?1)", [key])?;
    }
    crate::rules::note(
        c,
        id,
        None,
        &format!("Cleared through {end} • postings {ids:?}"),
    )?;
    period(c, id, Some(end))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, db, dispatch};
    #[test]
    fn statement_validates_scope_rolls_forward_and_reverses() {
        let mut c = db(":memory:").unwrap();
        account(&c, "Card", "Credit card", "2027-01-01", -20000).unwrap();
        account(&c, "Cash", "Everyday", "2027-01-01", 35000).unwrap();
        let transfer = dispatch(
            &mut c,
            json!({"command":"transfer","from":2,"to":1,"amount":"20.00","date":"2027-01-31"}),
        )
        .unwrap()["id"]
            .as_i64()
            .unwrap();
        for day in ["2027-01-20", "2027-02-01"] {
            dispatch(&mut c,json!({"command":"add_entry","id":1,"date":day,"payee":"Synthetic","amount":"-5.25","category":"Other"})).unwrap();
        }
        let mut req = json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-31","opening":"-200.00","closing":"-180.00","cleared":[transfer+1]});
        for bad in [
            json!([transfer]),
            json!([transfer + 1, transfer + 1]),
            json!([transfer + 3]),
            json!([]),
        ] {
            let mut v = req.clone();
            v["cleared"] = bad;
            assert!(command(&mut c, &v).is_err());
        }
        let first = command(&mut c, &req).unwrap()["id"].as_i64().unwrap();
        assert!(command(&mut c, &req).is_err());
        req["start"] = json!("2027-02-01");
        req["end"] = json!("2027-02-28");
        req["opening"] = json!("-180.00");
        req["closing"] = json!("-190.50");
        req["cleared"] = json!([transfer + 2, transfer + 3]);
        let rows = candidates(&c, 1, "2027-02-01", "2027-02-28").unwrap();
        assert_eq!(rows[0]["outstanding"], true);
        let second = command(&mut c, &req).unwrap()["id"].as_i64().unwrap();
        let mut undo = json!({"command":"undo_statement","id":1,"statement_id":first});
        assert!(command(&mut c, &undo).is_err());
        undo["statement_id"] = json!(second);
        command(&mut c, &undo).unwrap();
        assert_eq!(previous(&c, 1).unwrap(), ("2027-02-01".to_owned(), -18000));
        assert_eq!(
            candidates(&c, 1, "2027-02-01", "2027-02-28").unwrap().len(),
            2
        );
        assert_eq!(
            candidates(&c, 2, "2027-01-01", "2027-01-31").unwrap().len(),
            1
        );
    }
}
