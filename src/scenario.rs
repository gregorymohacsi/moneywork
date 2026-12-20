use super::{Event, Result, date, get_i, get_str};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS scenarios(
        id INTEGER PRIMARY KEY AUTOINCREMENT, account_id INTEGER NOT NULL REFERENCES accounts(id),
        name TEXT NOT NULL COLLATE NOCASE, revision INTEGER NOT NULL DEFAULT 1,
        UNIQUE(account_id,name));
        CREATE TABLE IF NOT EXISTS scenario_events(
        id INTEGER PRIMARY KEY, scenario_id INTEGER NOT NULL REFERENCES scenarios(id) ON DELETE CASCADE,
        date TEXT NOT NULL, name TEXT NOT NULL, cents INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS scenario_event_order ON scenario_events(scenario_id,date,id);")?;
    Ok(())
}

pub fn events(c: &Connection, account: i64, id: i64) -> Result<Vec<Event>> {
    c.query_row(
        "SELECT id FROM scenarios WHERE account_id=?1 AND id=?2",
        params![account, id],
        |_| Ok(()),
    )?;
    let mut q = c.prepare(
        "SELECT date,name,cents FROM scenario_events WHERE scenario_id=?1 ORDER BY date,id",
    )?;
    Ok(q.query_map([id], |r| {
        Ok(Event {
            date: r.get(0)?,
            name: r.get(1)?,
            cents: r.get(2)?,
        })
    })?
    .collect::<rusqlite::Result<Vec<_>>>()?)
}

pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    if get_str(v, "command")? == "scenarios" {
        let mut q = c.prepare(
            "SELECT id,name,revision FROM scenarios WHERE account_id=?1 ORDER BY name,id",
        )?;
        let rows=q.query_map([account], |r| Ok(json!({"id":r.get::<_,i64>(0)?,"name":r.get::<_,String>(1)?,"revision":r.get::<_,i64>(2)?})))?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        return Ok(json!(rows));
    }
    let id = get_i(v, "scenario_id")?;
    if get_str(v, "command")? == "scenario_events" {
        let items = events(c, account, id)?;
        let mut q = c.prepare(
            "SELECT category,flow FROM scenario_events WHERE scenario_id=?1 ORDER BY date,id",
        )?;
        let metadata = q
            .query_map([id], |r| {
                Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?))
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        let mut result = Vec::new();
        for (e, (category, flow)) in items.into_iter().zip(metadata) {
            let mut row = json!(e);
            row["category"] = json!(category);
            row["flow"] = json!(flow);
            result.push(row);
        }
        return Ok(json!(result));
    }
    let revision = get_i(v, "revision")?;
    if get_str(v, "command")? == "delete_scenario" {
        if c.execute(
            "DELETE FROM scenarios WHERE account_id=?1 AND id=?2 AND revision=?3",
            params![account, id, revision],
        )? != 1
        {
            return Err("Scenario has changed. Reopen it before deleting.".into());
        }
        return Ok(json!({"removed":true}));
    }
    let name = get_str(v, "name")?.trim();
    if name.is_empty() || name.eq_ignore_ascii_case("Baseline") {
        return Err("Choose a distinct scenario name.".into());
    }
    let items: Vec<Event> = serde_json::from_value(v["events"].clone())?;
    for e in &items {
        date(&e.date)?;
        if e.name.trim().is_empty() || e.cents == 0 {
            return Err("Each change needs a description and a nonzero amount.".into());
        }
    }
    let tx = c.transaction()?;
    let saved = if id == 0 {
        tx.execute(
            "INSERT INTO scenarios(account_id,name) VALUES(?1,?2)",
            params![account, name],
        )?;
        tx.last_insert_rowid()
    } else {
        if tx.execute("UPDATE scenarios SET name=?1,revision=revision+1 WHERE account_id=?2 AND id=?3 AND revision=?4",params![name,account,id,revision])? != 1 {
            return Err("Scenario has changed. Reopen it before saving.".into());
        }
        tx.execute("DELETE FROM scenario_events WHERE scenario_id=?1", [id])?;
        id
    };
    for (e, requested) in items.into_iter().zip(v["events"].as_array().unwrap()) {
        let category = requested["category"]
            .as_str()
            .unwrap_or("Uncategorised")
            .trim();
        let flow = requested["flow"].as_str().unwrap_or("Auto");
        if category.is_empty() || !matches!(flow, "Auto" | "Income" | "Expense") {
            return Err("Invalid scenario category or direction.".into());
        }
        tx.execute(
            "INSERT INTO scenario_events(scenario_id,date,name,cents,category,flow) VALUES(?1,?2,?3,?4,?5,?6)",
            params![saved, e.date, e.name.trim(), e.cents,category,flow],
        )?;
    }
    tx.commit()?;
    Ok(json!({"id":saved}))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, demo, dispatch, register};

    #[test]
    fn variant_is_atomic_scoped_and_independent() {
        let mut c = db(":memory:").unwrap();
        demo(&mut c).unwrap();
        let register_before = register(&c, 1).unwrap();
        let mut save = json!({"command":"save_scenario","id":1,"scenario_id":0,"revision":0,"name":"Winter","events":[
            {"date":"2027-02-01","name":"Fuel","cents":-19999},{"date":"2027-03-01","name":"Refund","cents":999}]});
        let id = command(&mut c, &save).unwrap()["id"].as_i64().unwrap();
        let req = json!({"command":"forecast","id":1,"opening":200000,"start":"2027-01-01","end":"2027-12-31","scenario_id":id});
        let f = dispatch(&mut c, req).unwrap();
        assert_eq!(f["baseline"][364]["balance"], 235000);
        assert_eq!(f["scenario"][364]["balance"], 216000);
        assert_eq!(register(&c, 1).unwrap(), register_before);
        assert!(events(&c, 2, id).is_err());
        save["scenario_id"] = json!(id);
        save["revision"] = json!(1);
        save["events"][1]["date"] = json!("2027-02-30");
        assert!(command(&mut c, &save).is_err());
        assert_eq!(events(&c, 1, id).unwrap().len(), 2);
        save["events"] = json!([]);
        command(&mut c, &save).unwrap();
        assert!(command(&mut c, &save).is_err());
        assert!(events(&c, 1, id).unwrap().is_empty());
    }
}
