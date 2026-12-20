use crate::{Result, cents, get_i, get_str};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS split_versions(entry_id INTEGER PRIMARY KEY REFERENCES entries(id),revision INTEGER NOT NULL);
    CREATE TABLE IF NOT EXISTS entry_splits(entry_id INTEGER NOT NULL REFERENCES entries(id),position INTEGER NOT NULL,category TEXT NOT NULL,cents INTEGER NOT NULL,PRIMARY KEY(entry_id,position));
    DROP VIEW IF EXISTS budget_postings;
    CREATE VIEW budget_postings AS
      SELECT id,account_id,date,payee,cents,category,kind FROM entries e WHERE NOT EXISTS(SELECT 1 FROM entry_splits s WHERE s.entry_id=e.id)
      UNION ALL SELECT e.id,e.account_id,e.date,e.payee,s.cents,s.category,CASE WHEN s.category='Transfer' THEN 'transfer' ELSE 'classified' END FROM entries e JOIN entry_splits s ON s.entry_id=e.id;
    DROP VIEW IF EXISTS display_postings;
    CREATE VIEW display_postings AS
      SELECT e.*,COALESCE('Split: '||(SELECT group_concat(category,'; ') FROM (SELECT category FROM entry_splits s WHERE s.entry_id=e.id ORDER BY position)),e.category) AS display_category,
      CASE WHEN e.kind='loan_payment' THEN e.kind WHEN EXISTS(SELECT 1 FROM entry_splits s WHERE s.entry_id=e.id) THEN 'classified' ELSE e.kind END AS display_kind FROM entries e;")?;
    Ok(())
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Allocation {
    category: String,
    amount: String,
}
#[derive(Serialize)]
pub struct Part {
    category: String,
    cents: i64,
}
pub fn parts(c: &Connection, id: i64) -> Result<Vec<Part>> {
    let mut q =
        c.prepare("SELECT category,cents FROM entry_splits WHERE entry_id=?1 ORDER BY position")?;
    Ok(q.query_map([id], |r| {
        Ok(Part {
            category: r.get(0)?,
            cents: r.get(1)?,
        })
    })?
    .collect::<rusqlite::Result<Vec<_>>>()?)
}
// Both the register and the rules engine commit through the same exact-sum
// check. The caller owns the database transaction and protects existing edits.
pub(crate) fn replace(tx:&Connection,account:i64,id:i64,parts:&[(String,i64)]) -> Result<()> {
    let total:i64=tx.query_row("SELECT cents FROM entries WHERE id=?1 AND account_id=?2 AND kind NOT IN ('transfer','loan_payment')",params![id,account],|r|r.get(0))?;
    if parts.len()==1 || total==0 {return Err("A split needs at least two allocation lines.".into())}
    tx.execute("DELETE FROM entry_splits WHERE entry_id=?1", [id])?;
    let mut sum=0i64;
    for (index,(cat,signed)) in parts.iter().enumerate(){
        let cat=cat.trim();
        if signed.signum()!=total.signum()||cat.is_empty()||crate::transfer_review::transfer_label(&cat){
            return Err("Use a positive allocation and a non-transfer category on each line.".into());
        }
        sum=sum.checked_add(*signed).ok_or("Split total overflow")?;
        tx.execute("INSERT INTO entry_splits VALUES(?1,?2,?3,?4)",params![id,index as i64,cat,signed])?;
    }
    if !parts.is_empty() && sum!=total{return Err("The allocation total must equal the register posting exactly.".into())}
    tx.execute("INSERT INTO split_versions VALUES(?1,1) ON CONFLICT(entry_id) DO UPDATE SET revision=revision+1",[id])?;
    tx.execute("INSERT INTO account_revisions VALUES(?1,1) ON CONFLICT(account_id) DO UPDATE SET rev=rev+1",[account])?;
    Ok(())
}
pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    let id = get_i(v, "entry_id")?;
    let cmd = get_str(v, "command")?;
    let tx = c.transaction()?;
    let (total,kind,category,rev):(i64,String,String,i64)=tx.query_row("SELECT e.cents,e.kind,e.category,COALESCE(s.revision,0) FROM entries e LEFT JOIN split_versions s ON s.entry_id=e.id WHERE e.account_id=?1 AND e.id=?2",params![account,id],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?,r.get(3)?)))?;
    if kind == "transfer" || kind == "loan_payment" || total == 0 {
        return Err("Select an ordinary nonzero posting.".into());
    }
    if cmd == "read_split" {
        return Ok(
            json!({"total":total,"category":category,"revision":rev,"parts":parts(&tx,id)?}),
        );
    }
    if tx.table_exists(None,"loan_interest_links")? && tx.query_row("SELECT EXISTS(SELECT 1 FROM loan_interest_links WHERE interest_entry=?1)",[id],|r|r.get::<_,bool>(0))?{
        return Err("Restore this loan allocation in Loan payment details before editing the interest.".into());
    }
    if get_i(v, "revision")? != rev {
        return Err("The split has changed. Reopen it before saving.".into());
    }
    if cmd == "clear_split" && parts(&tx, id)?.is_empty() {
        return Err("This posting has no saved split.".into());
    }
    let mut parts=Vec::new();
    if cmd == "save_split" {
        let requested: Vec<Allocation> = serde_json::from_value(v["parts"].clone())?;
        if requested.len() < 2 {
            return Err("A split needs at least two allocation lines.".into());
        }
        for item in requested {
            let n = cents(&item.amount)?;
            let cat = item.category.trim();
            if n <= 0 || cat.is_empty() || crate::transfer_review::transfer_label(&cat) {
                return Err(
                    "Use a positive allocation and a non-transfer category on each line.".into(),
                );
            }
            let signed = if total < 0 { -n } else { n };
            parts.push((cat.to_owned(),signed));
        }
    }
    replace(&tx,account,id,&parts)?;
    tx.commit()?;
    Ok(json!({"saved":true}))
}
#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, demo, dispatch};
    #[test]
    fn splits_preserve_cash_reconciliation_and_original_classification() {
        let mut c = db(":memory:").unwrap();
        demo(&mut c).unwrap();
        let e=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-05","payee":"Fictional shop","amount":"-19.95","category":"Other"})).unwrap();
        let id = e["id"].as_i64().unwrap();
        dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-31","opening":"2000","closing":"1980.05","cleared":[id]})).unwrap();
        let mut split = json!({"command":"save_split","id":1,"entry_id":id,"revision":0,"parts":[{"category":"Food","amount":"10.00"},{"category":"Supplies","amount":"9.94"}]});
        assert!(command(&mut c, &split).is_err());
        split["parts"][1]["amount"] = json!("9.95");
        command(&mut c, &split).unwrap();
        assert!(command(&mut c, &split).is_err());
        let reg = crate::register(&c, 1).unwrap();
        assert_eq!(reg["rows"].as_array().unwrap().len(), 2);
        assert_eq!(reg["balance"], 198005);
        assert_eq!(reg["rows"][1]["Cleared"], "2027-01-31");
        let report = crate::report::command(
            &c,
            &json!({"command":"monthly_report","month":"2027-01-01"}),
        )
        .unwrap();
        assert_eq!(report["spent"], 1995);
        assert_eq!(report["categories"][1]["spent"], 995);
        split["revision"] = json!(1);
        split["parts"][0]["amount"] = json!("11.00");
        assert!(command(&mut c, &split).is_err());
        assert_eq!(parts(&c, id).unwrap()[0].cents, -1000);
        let mut clear = json!({"command":"clear_split","id":2,"entry_id":id,"revision":1});
        assert!(command(&mut c, &clear).is_err());
        clear["id"] = json!(1);
        command(&mut c, &clear).unwrap();
        assert_eq!(
            crate::register(&c, 1).unwrap()["rows"][1]["Category"],
            "Other"
        );
    }
}
