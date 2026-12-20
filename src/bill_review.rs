use crate::{
    Event, Result,
    budget::{Item, raw_items},
    date, get_i, get_str,
};
use chrono::{Days, NaiveDate};
use rusqlite::{Connection, params};
use serde_json::{Value, json};
use std::collections::{BTreeMap, HashSet};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS bill_review(account_id INTEGER NOT NULL REFERENCES accounts(id),source TEXT NOT NULL,bill_id INTEGER NOT NULL,due TEXT NOT NULL,name TEXT NOT NULL,cents INTEGER NOT NULL,category TEXT NOT NULL,entry_id INTEGER UNIQUE REFERENCES entries(id),PRIMARY KEY(account_id,source,bill_id,due));
    CREATE TRIGGER IF NOT EXISTS forget_once_decisions AFTER DELETE ON planned BEGIN DELETE FROM bill_review WHERE account_id=old.account_id AND source='once' AND bill_id=old.id; END;
    CREATE TRIGGER IF NOT EXISTS forget_recurring_decisions AFTER DELETE ON schedules BEGIN DELETE FROM bill_review WHERE account_id=old.account_id AND source='recurring' AND bill_id=old.id; END;")?;
    Ok(())
}
fn range(start: &str, end: &str) -> Result<(NaiveDate, NaiveDate)> {
    let from = date(start)?;
    let to = date(end)?;
    if to < from || (to - from).num_days() > 3660 {
        return Err("Invalid review period.".into());
    }
    Ok((from, to))
}
pub(crate) fn effective(
    c: &Connection,
    account: i64,
    from: NaiveDate,
    to: NaiveDate,
) -> Result<Vec<Item>> {
    if to < from {
        return Ok(Vec::new());
    }
    let mut items = raw_items(c, account, from, to)?;
    let mut q = c.prepare(
        "SELECT source,bill_id,due FROM bill_review WHERE account_id=?1 AND due BETWEEN ?2 AND ?3",
    )?;
    let keys = q
        .query_map(params![account, from.to_string(), to.to_string()], |r| {
            Ok((
                r.get::<_, String>(0)?,
                r.get::<_, i64>(1)?,
                r.get::<_, String>(2)?,
            ))
        })?
        .collect::<rusqlite::Result<HashSet<_>>>()?;
    items.retain(|i| !keys.contains(&(i.source.clone(), i.bill_id, i.event.date.clone())));
    let mut q=c.prepare("SELECT b.bill_id,e.date,e.payee,e.cents,e.display_category,e.id FROM bill_review b JOIN display_postings e ON e.id=b.entry_id WHERE b.account_id=?1 AND e.date BETWEEN ?2 AND ?3")?;
    for row in q.query_map(params![account, from.to_string(), to.to_string()], |r| {
        Ok(Item {
            source: "matched".into(),
            entry_id: Some(r.get(5)?),
            bill_id: r.get(0)?,
            account,
            category: r.get(4)?,
            flow: "Auto".into(),
            event: Event {
                date: r.get(1)?,
                name: r.get(2)?,
                cents: r.get(3)?,
            },
        })
    })? {
        items.push(row?);
    }
    Ok(items)
}
pub(crate) fn occurrences(
    c: &Connection,
    account: i64,
    from: NaiveDate,
    to: NaiveDate,
) -> Result<Vec<Value>> {
    let mut table = BTreeMap::new();
    for item in raw_items(c, account, from, to)? {
        let key = (item.event.date.clone(), item.source.clone(), item.bill_id);
        let mut val = json!(item);
        val["status"] = json!("Unreviewed");
        table.insert(key, val);
    }
    let mut q=c.prepare("SELECT b.due,b.source,b.bill_id,b.name,b.cents,b.category,b.entry_id,e.date,e.payee FROM bill_review b LEFT JOIN entries e ON e.id=b.entry_id AND e.account_id=b.account_id WHERE b.account_id=?1 AND b.due BETWEEN ?2 AND ?3")?;
    for row in q.query_map(params![account,from.to_string(),to.to_string()],|r|{
        let day:String=r.get(0)?;let source:String=r.get(1)?;let id:i64=r.get(2)?;let posting:Option<i64>=r.get(6)?;
        Ok(((day.clone(),source.clone(),id),json!({"date":day,"source":source,"bill_id":id,"name":r.get::<_,String>(3)?,"cents":r.get::<_,i64>(4)?,"category":r.get::<_,String>(5)?,"status":if posting.is_some(){"Matched"}else{"Skipped"},"entry_id":posting,"posted":r.get::<_,Option<String>>(7)?,"payee":r.get::<_,Option<String>>(8)?})))
    })? {
        let (key, val) = row?;
        if val["entry_id"].is_i64() && val["posted"].is_null() {
            return Err("Bill match is unavailable in the selected account.".into());
        }
        table.insert(key, val);
    }
    Ok(table.into_values().collect())
}
pub fn recent_count(c: &Connection, account: i64, through: NaiveDate) -> Result<usize> {
    let from = through
        .checked_sub_days(Days::new(30))
        .ok_or("Invalid date")?;
    Ok(occurrences(c, account, from, through)?
        .iter()
        .filter(|r| r["status"] == "Unreviewed" && r["cents"].as_i64().is_some_and(|n| n < 0))
        .count())
}
#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, demo, dispatch};
    #[test]
    fn early_payment_replaces_one_occurrence_in_budget_calendar_and_payday() {
        let mut c = db(":memory:").unwrap();
        demo(&mut c).unwrap();
        let saved=dispatch(&mut c,json!({"command":"save_bill","id":1,"source":"once","bill_id":0,"name":"Example bill","start":"2027-01-31","end":"","amount":"-19.95","category":"Food","frequency":"monthly"})).unwrap();
        let posted=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-28","payee":"Fictional shop","amount":"-19.95","category":"Food"})).unwrap();
        let mut req = json!({"command":"match_bill","id":1,"entry_id":posted["id"],"source":"recurring","bill_id":saved["id"],"date":"2027-01-31","name":"Example bill","cents":-1995});
        let before = crate::register(&c, 1).unwrap();
        command(&mut c, &req).unwrap();
        assert!(command(&mut c, &req).is_err());
        let jan = crate::budget::view(&c, 1, "2027-01-01", "2027-01-29", 0, 0, true).unwrap();
        assert_eq!(jan["baseline_summary"]["closing"], 198005);
        let earlier = crate::payday::estimate(&c, 1, "2027-01-27", "2027-02-01", "0", 0).unwrap();
        assert_eq!(earlier["reserved"], 1995);
        assert_eq!(earlier["cash"].as_i64().unwrap()-earlier["reserved"].as_i64().unwrap(),198005);
        assert_eq!(earlier["confirmed_bills"],1995);
        assert_eq!(earlier["events"][0]["entry_id"],posted["id"]);
        assert_eq!(earlier["margin_status"],"no_dated_activity");
        assert!(earlier["available"].is_null());
        assert_eq!(
            crate::budget::bills_due(&c, 1, "2027-02-01", "2027-02-28").unwrap()[0]["date"],
            "2027-02-28"
        );
        req["command"] = json!("undo_bill_review");
        command(&mut c, &req).unwrap();
        req["command"] = json!("skip_bill");
        command(&mut c, &req).unwrap();
        assert_eq!(crate::register(&c, 1).unwrap(), before);
        assert_eq!(
            crate::budget::bills_due(&c, 1, "2027-01-31", "2027-01-31").unwrap(),
            json!([])
        );
    }
}
pub(crate) fn record(c:&Connection,account:i64,source:&str,id:i64,due:&str,name:&str,cents:i64,category:&str,posting:Option<i64>)->Result<()> {
    c.execute("INSERT INTO bill_review(account_id,source,bill_id,due,name,cents,category,entry_id) VALUES(?1,?2,?3,?4,?5,?6,?7,?8)",params![account,source,id,due,name,cents,category,posting])?;
    Ok(())
}
pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    let cmd = get_str(v, "command")?;
    let tx = c.transaction()?;
    if cmd == "bill_occurrences" {
        let (from, to) = range(get_str(v, "from")?, get_str(v, "through")?)?;
        return Ok(json!(occurrences(&tx, account, from, to)?));
    }
    let id = get_i(v, "bill_id")?;
    let source = get_str(v, "source")?;
    let due = get_str(v, "date")?;
    let day = date(due)?;
    if cmd == "undo_bill_review" {
        if tx.execute("DELETE FROM bill_review WHERE account_id=?1 AND source=?2 AND bill_id=?3 AND due=?4 AND entry_id IS ?5",params![account,source,id,due,v["entry_id"].as_i64()])?!=1{return Err("Review decision changed. Reload the list.".into());}
        tx.commit()?;
        return Ok(json!({"undone":true}));
    }
    let item = raw_items(&tx, account, day, day)?
        .into_iter()
        .find(|x| x.source == source && x.bill_id == id)
        .ok_or("This bill no longer falls on the selected date.")?;
    if get_i(v, "cents")? != item.event.cents || get_str(v, "name")? != item.event.name {
        return Err("Bill details changed. Reload before reviewing.".into());
    }
    let mut q=tx.prepare("SELECT id,date,payee,category FROM entries WHERE account_id=?1 AND cents=?2 AND date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days') AND id NOT IN (SELECT entry_id FROM bill_review WHERE entry_id IS NOT NULL) ORDER BY abs(julianday(date)-julianday(?3)),id")?;
    let choices=q.query_map(params![account,item.event.cents,due],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"date":r.get::<_,String>(1)?,"payee":r.get::<_,String>(2)?,"category":r.get::<_,String>(3)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    drop(q);
    if cmd == "bill_matches" {
        return Ok(json!(choices));
    }
    let posting = if cmd == "match_bill" {
        let posting = get_i(v, "entry_id")?;
        if !choices.iter().any(|r| r["id"] == posting) {
            return Err("Select an available exact-amount posting in this account.".into());
        }
        Some(posting)
    } else {
        None
    };
    record(&tx,account,source,id,due,&item.event.name,item.event.cents,&item.category,posting)?;
    tx.commit()?;
    Ok(json!({"reviewed":true}))
}

// Preserve the original signed plan. A suggestion needs at least two consecutive
// same-direction discrepancies and is never written to a schedule or budget.
pub fn variances(c:&Connection,account:i64)->Result<Vec<Value>>{
    let mut q=c.prepare("SELECT b.source,b.bill_id,b.name,b.due,b.cents,e.id,e.date,e.cents
        FROM bill_review b JOIN entries e ON e.id=b.entry_id WHERE b.account_id=?1 ORDER BY b.due DESC,b.source,b.bill_id")?;
    let mut rows=q.query([account])?;
    let mut output=vec![];
    let mut recent=BTreeMap::<i64,Vec<(i64,i64)>>::new();
    while let Some(r)=rows.next()?{
        let name:String=r.get(2)?;let due:String=r.get(3)?;let planned:i64=r.get(4)?;let posted:String=r.get(6)?;let actual:i64=r.get(7)?;
        let delta=actual.checked_sub(planned).ok_or("Variance exceeds range.")?;
        let key=r.get::<_,i64>(1)?;
        if r.get::<_,String>(0)?=="recurring"{recent.entry(key).or_default().push((actual,delta));}
        output.push(json!({"id":key,"source":r.get::<_,String>(0)?,"name":name,"due":due,"planned":planned,"posted":posted,"actual":actual,"entry":r.get::<_,i64>(5)?,"variance":delta,"days":(date(&posted)?-date(&due)?).num_days(),"estimate":null}));
    }
    for item in &mut output{
        if item["source"]!="recurring"{continue}
        let Some(data)=recent.remove(&item["id"].as_i64().unwrap())else{continue};
        let mut amounts:Vec<_>=data.iter().take(3).take_while(|(_,diff)|*diff!=0&&diff.signum()==data[0].1.signum()).map(|(v,_)|*v).collect();
        if amounts.len()>=2{
            amounts.sort();
            item["estimate"]=json!(if amounts.len()==3{amounts[1]}else{i64::try_from((i128::from(amounts[0])+i128::from(amounts[1])+i128::from(amounts[0].signum()))/2)?});
        }
    }
    Ok(output)
}
