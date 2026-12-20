//! Frozen expenditure by date and category, independent of subsequent edits.
use super::*;
#[derive(Serialize, Deserialize)]
struct Record {
    accounts: Vec<i64>,
    items: Vec<(NaiveDate, String, i64)>,
}

pub(super) fn list(c: &Connection, id: i64) -> Result<Vec<Value>> {
    if !c.table_exists(None, "cash_history")? {
        return Ok(vec![]);
    }
    let mut q = c.prepare("SELECT id,title FROM cash_history WHERE account=?1 ORDER BY id DESC")?;
    Ok(q.query_map([id], |r| {
        Ok(json!({"id":r.get::<_,i64>(0)?,"name":r.get::<_,String>(1)?}))
    })?
    .collect::<rusqlite::Result<Vec<_>>>()?)
}
pub(super) fn capture(
    c: &Connection,
    id: i64,
    v: &Value,
    s: &Scope,
    forecast: &Value,
) -> Result<Value> {
    if v["reviewed"] != forecast["rows"] || v["active"] != forecast["active"] {
        return Err("Forecast changed. Recalculate before saving.".into());
    }
    let until = forecast["days"].as_array().unwrap().last().unwrap()[0]
        .as_str()
        .unwrap();
    let name: String = if s.right == 0 {
        "Baseline".into()
    } else {
        c.query_row("SELECT name FROM scenarios WHERE id=?1", [s.right], |r| {
            r.get(0)
        })?
    };
    let title = format!("{} – {}  ·  {}", s.cut.succ_opt().unwrap(), until, name);
    let mut items = Vec::new();
    for r in forecast["rows"].as_array().unwrap() {
        let n = r[5].as_i64().unwrap();
        let cat = r[4].as_str().unwrap();
        if n < 0 && !cat.eq_ignore_ascii_case("Transfer") && r[9] == false {
            items.push((
                date(r[0].as_str().unwrap())?,
                cat.into(),
                n.checked_neg().ok_or("Amount overflow")?,
            ));
        }
    }
    // Already entered future commitments use the same split basis as actuals.
    for p in
        crate::spending::activity(c, None, &s.cut.succ_opt().unwrap().to_string(), until, None)?
    {
        if p.cents < 0 && s.accounts.contains(&p.account_id) {
            items.push((
                date(&p.date)?,
                p.category,
                p.cents.checked_neg().ok_or("Posting overflow")?,
            ));
        }
    }
    let data = Record {
        accounts: s.accounts.clone(),
        items,
    };
    c.execute_batch("CREATE TABLE IF NOT EXISTS cash_history(id INTEGER PRIMARY KEY,account INTEGER NOT NULL REFERENCES accounts(id),title TEXT NOT NULL,cut TEXT NOT NULL,until TEXT NOT NULL,data TEXT NOT NULL)")?;
    c.execute(
        "INSERT INTO cash_history(account,title,cut,until,data) VALUES(?1,?2,?3,?4,?5)",
        params![
            id,
            title,
            s.cut.to_string(),
            until,
            serde_json::to_string(&data)?
        ],
    )?;
    Ok(json!({"id":c.last_insert_rowid()}))
}

pub(super) fn compare(c: &Connection, id: i64, v: &Value) -> Result<Value> {
    let (cut, until, data): (String, String, String) = c.query_row(
        "SELECT cut,until,data FROM cash_history WHERE id=?1 AND account=?2",
        params![get_i(v, "snapshot")?, id],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )?;
    let start = date(&cut)?.succ_opt().unwrap();
    let end = date(get_str(v, "through")?)?.min(date(&until)?);
    if end < start {
        return Err(format!("Set As of to {start} or later to compare posted spending.").into());
    }
    let record: Record = serde_json::from_str(&data)?;
    let mut categories = BTreeMap::<String, (String, i64, i64)>::new();
    for (day, cat, n) in record.items {
        if day <= end {
            plus(
                &mut categories
                    .entry(cat.to_ascii_lowercase())
                    .or_insert((cat, 0, 0))
                    .1,
                n,
            )?;
        }
    }
    for p in crate::spending::activity(c, None, &start.to_string(), &end.to_string(), None)? {
        if record.accounts.contains(&p.account_id) && p.cents < 0 {
            plus(
                &mut categories
                    .entry(p.category.to_ascii_lowercase())
                    .or_insert((p.category, 0, 0))
                    .2,
                p.cents.checked_neg().ok_or("Actual overflow")?,
            )?;
        }
    }
    let mut names = vec![];
    let mut complete = true;
    for account in record.accounts {
        names.push(cash(c, account)?.0);
        complete &= c.query_row(
            "SELECT EXISTS(SELECT 1 FROM statements WHERE account_id=?1 AND start<=?2 AND end>=?3)",
            params![account, start.to_string(), end.to_string()],
            |r| r.get::<_, bool>(0),
        )?;
    }
    let mut rows = vec![];
    let (mut planned, mut actual) = (0, 0);
    for (category, a, b) in categories.into_values() {
        plus(&mut planned, a)?;
        plus(&mut actual, b)?;
        rows.push(json!([category, a, b, b - a]));
    }
    Ok(
        json!({"rows":rows,"start":start,"end":end,"accounts":names,"complete":complete,"planned":planned,"actual":actual,"delta":actual-planned}),
    )
}
