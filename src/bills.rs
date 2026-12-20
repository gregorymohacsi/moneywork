use super::{Result, cents, date, get_i, get_str, schedule};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

pub(crate) fn list(c: &Connection, account: i64) -> Result<Vec<Value>> {
    let mut bills = Vec::new();
    for s in schedule::list(c, account)? {
        let mut row = json!(s);
        row["source"] = json!("recurring");
        bills.push(row);
    }
    let mut q =
        c.prepare("SELECT id,name,date,cents FROM planned WHERE account_id=?1 ORDER BY date,id")?;
    for item in q.query_map([account],|r| Ok(json!({"id":r.get::<_,i64>(0)?,"source":"once","name":r.get::<_,String>(1)?,"start":r.get::<_,String>(2)?,"end":null,"frequency":"once","cents":r.get::<_,i64>(3)?})))?{bills.push(item?);}
    for row in &mut bills {
        let table = if row["source"] == "once" {
            "planned"
        } else {
            "schedules"
        };
        row["category"] = json!(c.query_row(
            &format!("SELECT category FROM {table} WHERE id=?1"),
            [get_i(row, "id")?],
            |r| r.get::<_, String>(0)
        )?);
    }
    bills.sort_by(|a, b| a["start"].as_str().cmp(&b["start"].as_str()));
    Ok(bills)
}
pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    if v["command"] == "bills" {
        return Ok(json!(list(c, account)?));
    }
    let id = get_i(v, "bill_id")?;
    let source = get_str(v, "source")?;
    if !matches!(source, "once" | "recurring") {
        return Err("Invalid bill source.".into());
    }
    let tx = c.transaction()?;
    if id != 0 {
        crate::what_if::install(&tx)?;
    }
    let removing = v["command"] == "remove_bill";
    let target = if removing {
        source
    } else if v["frequency"] == "once" {
        "once"
    } else {
        "recurring"
    };
    if removing || (id != 0 && source != target) {
        let sql = if source == "once" {
            "DELETE FROM planned WHERE id=?1 AND account_id=?2"
        } else {
            "DELETE FROM schedules WHERE id=?1 AND account_id=?2"
        };
        if tx.execute(sql, params![id, account])? != 1 {
            return Err("Bill no longer exists in this account.".into());
        }
    }
    let mut result = json!({"removed":true});
    if !removing {
        let edit_id = if source == target { id } else { 0 };
        if target == "once" {
            let day = get_str(v, "start")?;
            date(day)?;
            let name = get_str(v, "name")?.trim();
            let n = cents(get_str(v, "amount")?)?;
            if name.is_empty() || n == 0 {
                return Err("Enter a description and nonzero amount.".into());
            }
            if v["end"].as_str().is_some_and(|s| !s.trim().is_empty()) {
                return Err("Leave the final date empty for a one-time event.".into());
            }
            let saved = if edit_id == 0 {
                tx.execute(
                    "INSERT INTO planned(account_id,name,date,cents) VALUES(?1,?2,?3,?4)",
                    params![account, name, day, n],
                )?;
                tx.last_insert_rowid()
            } else {
                if tx.execute(
                    "UPDATE planned SET name=?1,date=?2,cents=?3 WHERE id=?4 AND account_id=?5",
                    params![name, day, n, edit_id, account],
                )? != 1
                {
                    return Err("One-time event not found.".into());
                }
                edit_id
            };
            result = json!({"id":saved,"source":target});
        } else {
            let mut request = v.clone();
            request["command"] = json!("save_schedule");
            request["schedule_id"] = json!(edit_id);
            result = schedule::command(&tx, &request)?;
            result["source"] = json!(target);
        }
    }
    if !removing {
        let table = if target == "once" {
            "planned"
        } else {
            "schedules"
        };
        if let Some(category) = v["category"].as_str() {
            if category.trim().is_empty() {
                return Err("Enter a bill category.".into());
            }
            tx.execute(
                &format!("UPDATE {table} SET category=?1 WHERE id=?2"),
                params![category.trim(), get_i(&result, "id")?],
            )?;
        }
    }
    tx.commit()?;
    Ok(result)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, demo, dispatch};
    #[test]
    fn existing_one_time_events_convert_atomically() {
        let mut c = db(":memory:").unwrap();
        demo(&mut c).unwrap();
        let mut v = json!({"command":"save_bill","id":1,"source":"once","bill_id":1,"frequency":"monthly","name":"Trip","start":"invalid","end":"","amount":"-50.25"});
        assert!(command(&mut c, &v).is_err());
        assert_eq!(
            command(&mut c, &json!({"command":"bills","id":1}))
                .unwrap()
                .as_array()
                .unwrap()
                .len(),
            5
        );
        v["start"] = json!("2027-01-31");
        let saved = command(&mut c, &v).unwrap();
        v["source"] = saved["source"].clone();
        v["bill_id"] = saved["id"].clone();
        v["frequency"] = json!("once");
        let once = command(&mut c, &v).unwrap();
        let f=dispatch(&mut c,json!({"command":"forecast","id":1,"opening":200000,"start":"2027-01-01","end":"2027-02-28"})).unwrap();
        assert_eq!(f["baseline"][58]["balance"], 329975);
        v["command"] = json!("remove_bill");
        v["source"] = once["source"].clone();
        v["bill_id"] = once["id"].clone();
        v["id"] = json!(2);
        assert!(command(&mut c, &v).is_err());
        v["id"] = json!(1);
        command(&mut c, &v).unwrap();
    }
}
