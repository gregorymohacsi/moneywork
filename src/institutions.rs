//! A user-assigned display label only. Never consult imports, credentials,
//! provider IDs, or account names to infer a financial institution.
use crate::Result;
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

fn normalized(input: &str) -> Result<Option<String>> {
    let name = input.trim();
    if input.chars().any(char::is_control) || name.chars().count() > 80 {
        return Err("Use a single line of at most 80 characters for the institution.".into());
    }
    Ok((!name.is_empty()).then(|| name.to_owned()))
}

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.table_exists(None, "account_institutions")?)
}

// Only household queries may call this. Scoped requests read a single row below.
pub fn annotate(c: &Connection, rows: &mut serde_json::Value) -> Result<()> {
    let names = labels(c)?;
    for row in rows.as_array_mut().ok_or("Expected account rows")? {
        let id = row["id"].as_i64().ok_or("Expected account ID")?;
        row["institution"] = serde_json::json!(names.get(&id));
    }
    Ok(())
}

fn labels(c: &Connection) -> Result<BTreeMap<i64, String>> {
    if !installed(c)? {
        return Ok(BTreeMap::new());
    }
    let mut q =
        c.prepare("SELECT account_id,label FROM account_institutions WHERE label IS NOT NULL")?;
    Ok(q.query_map([], |r| Ok((r.get(0)?, r.get(1)?)))?
        .collect::<rusqlite::Result<_>>()?)
}

#[derive(Debug, Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Details {
    account_id: i64,
    name: String,
    kind: String,
    #[serde(deserialize_with = "Option::<String>::deserialize")]
    institution: Option<String>,
    revision: i64,
}

pub fn read(c: &Connection, id: i64) -> Result<Details> {
    let (name, kind) = c.query_row("SELECT name,kind FROM accounts WHERE id=?1", [id], |r| {
        Ok((r.get(0)?, r.get(1)?))
    })?;
    let (institution, revision) = if installed(c)? {
        c.query_row(
            "SELECT label,revision FROM account_institutions WHERE account_id=?1",
            [id],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?
        .unwrap_or((None, 0))
    } else {
        (None, 0)
    };
    Ok(Details {
        account_id: id,
        name,
        kind,
        institution,
        revision,
    })
}

#[derive(Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Review {
    current: Details,
    #[serde(deserialize_with = "Option::<String>::deserialize")]
    proposed: Option<String>,
}

pub fn preview(c: &Connection, id: i64, input: &str) -> Result<Review> {
    Ok(Review {
        current: read(c, id)?,
        proposed: normalized(input)?,
    })
}

pub fn save(c: &Connection, id: i64, reviewed: Review, approve: bool) -> Result<Details> {
    if !approve || c.is_autocommit() || reviewed.current.account_id != id {
        return Err("Approve the reviewed institution for this account.".into());
    }
    let current = read(c, id)?;
    if current != reviewed.current
        || normalized(reviewed.proposed.as_deref().unwrap_or(""))? != reviewed.proposed
    {
        return Err("Account details changed. Reopen and review the institution.".into());
    }
    if current.institution == reviewed.proposed {
        return Ok(current);
    }
    // Retain the revision after clearing so an older form cannot silently
    // overwrite an intervening assignment followed by a clear.
    c.execute_batch(
        "CREATE TABLE IF NOT EXISTS account_institutions(
        account_id INTEGER PRIMARY KEY REFERENCES accounts(id) ON DELETE CASCADE,
        label TEXT CHECK(label IS NULL OR length(label) BETWEEN 1 AND 80),
        revision INTEGER NOT NULL CHECK(revision>0))",
    )?;
    let next = current
        .revision
        .checked_add(1)
        .ok_or("Institution revision overflow")?;
    c.execute(
        "INSERT INTO account_institutions(account_id,label,revision) VALUES(?1,?2,?3)
        ON CONFLICT(account_id) DO UPDATE SET label=excluded.label,revision=excluded.revision",
        params![id, reviewed.proposed, next],
    )?;
    read(c, id)
}

// The existing account-creation transaction owns all writes, including
// opening balance, optional statement and this label.
pub fn initialize(c: &Connection, id: i64, input: &serde_json::Value) -> Result<()> {
    if input.is_null() {
        return Ok(());
    }
    let name = input
        .as_str()
        .ok_or("Enter an institution name or leave it blank.")?;
    let reviewed = preview(c, id, name)?;
    save(c, id, reviewed, true)?;
    Ok(())
}
