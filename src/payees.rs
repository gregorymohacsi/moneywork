use crate::{Entry, Result, get_i, get_str};
use rusqlite::{Connection, OptionalExtension, params};
use serde_json::{Value, json};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS payee_rules(account_id INTEGER NOT NULL REFERENCES accounts(id),payee TEXT NOT NULL COLLATE NOCASE,category TEXT NOT NULL,PRIMARY KEY(account_id,payee));")?;
    Ok(())
}
pub fn suggest(c: &Connection, account: i64, e: &Entry) -> Result<Option<String>> {
    if e.kind != "unreviewed" || e.category != "Uncategorised" {
        return Ok(None);
    }
    Ok(c.query_row(
        "SELECT category FROM payee_rules WHERE account_id=?1 AND payee=?2",
        params![account, e.payee.trim()],
        |r| r.get(0),
    )
    .optional()?)
}
pub fn save(c: &Connection, account: i64, payee: &str, category: &str) -> Result<()> {
    let payee = payee.trim();
    let category = category.trim();
    if payee.is_empty()
        || category.is_empty()
        || crate::transfer_review::transfer_label(&category)
        || category.eq_ignore_ascii_case("Uncategorised")
    {
        return Err("Choose a named payee and an income or expense category.".into());
    }
    c.execute("INSERT INTO payee_rules VALUES(?1,?2,?3) ON CONFLICT(account_id,payee) DO UPDATE SET category=excluded.category",params![account,payee,category])?;
    Ok(())
}
pub fn reviewed(e: &Entry, category: Option<&str>) -> Result<Entry> {
    let mut posting = e.clone();
    if let Some(cat) = category {
        let cat = cat.trim();
        if cat.is_empty() || crate::transfer_review::transfer_label(&cat) || e.kind != "unreviewed" {
            return Err("Choose a valid category for an imported transaction.".into());
        }
        posting.category = cat.into();
        if cat != "Uncategorised" {
            posting.kind = "classified".into();
        }
    }
    Ok(posting)
}
pub fn command(c: &Connection, v: &Value) -> Result<Value> {
    let id = get_i(v, "id")?;
    match get_str(v, "command")? {
        "payee_rules" => {
            let mut q = c.prepare(
                "SELECT payee,category FROM payee_rules WHERE account_id=?1 ORDER BY payee",
            )?;
            Ok(json!(
                q.query_map([id], |r| Ok(
                    json!({"payee":r.get::<_,String>(0)?,"category":r.get::<_,String>(1)?})
                ))?
                .collect::<rusqlite::Result<Vec<_>>>()?
            ))
        }
        "save_payee_rule" => {
            save(c, id, get_str(v, "payee")?, get_str(v, "category")?)?;
            Ok(json!({"saved":true}))
        }
        _ => {
            if c.execute(
                "DELETE FROM payee_rules WHERE account_id=?1 AND payee=?2 AND category=?3",
                params![id, get_str(v, "payee")?, get_str(v, "category")?],
            )? != 1
            {
                return Err("Rule changed. Reopen the list.".into());
            }
            Ok(json!({"removed":true}))
        }
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, demo, dispatch};
    #[test]
    fn exact_payee_suggestions_are_account_scoped_and_need_review() {
        let mut c = db(":memory:").unwrap();
        demo(&mut c).unwrap();
        save(&c, 1, "Sample % Shop", "Food").unwrap();
        let preview = |c: &mut Connection, id, payee: &str| {
            dispatch(c,json!({"command":"preview","id":id,"format":"csv","text":format!("Date,Description,Amount\n2027-01-08,{payee},-8.00")})).unwrap()
        };
        let row = preview(&mut c, 1, "sample % shop");
        assert_eq!(row[0]["suggestion"], "Food");
        assert_eq!(row[0]["entry"]["category"], "Uncategorised");
        assert!(preview(&mut c, 2, "Sample % Shop")[0]["suggestion"].is_null());
        assert!(preview(&mut c, 1, "Sample Big Shop")[0]["suggestion"].is_null());
        dispatch(&mut c,json!({"command":"commit","id":1,"entries":[row[0]["entry"]],"reviewed_categories":["Food"]})).unwrap();
        assert_eq!(
            crate::register(&c, 1).unwrap()["rows"][1]["Category"],
            "Food"
        );
    }
}
