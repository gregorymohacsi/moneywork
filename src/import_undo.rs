//! Remove only a reviewed, unchanged, insert-only file import. Never restore
//! a whole database on top of later work. Keep the account and payee rules.
use crate::{Result, get_i, get_str, matching::digest};
use rusqlite::{Connection, OptionalExtension, TransactionBehavior, params};
use serde_json::{Value, json};

fn exists(c: &Connection, name: &str) -> Result<bool> {
    Ok(
        c.prepare("SELECT 1 FROM sqlite_schema WHERE type='table' AND name=?")?
            .exists([name])?,
    )
}

fn entries(c: &Connection, account: i64, batch: i64) -> Result<Vec<Value>> {
    let mut q=c.prepare("SELECT e.id,e.date,e.payee,e.cents,e.category,e.kind,e.memo,e.source_id,e.transfer_ref,r.reviewed,r.original
        FROM statement_source_rows r JOIN entries e ON e.id=r.entry_id
        WHERE r.batch_id=?1 AND e.account_id=?2 ORDER BY r.ordinal")?;
    Ok(q.query_map(params![batch,account],|r|Ok(json!({
        "id":r.get::<_,i64>(0)?, "date":r.get::<_,String>(1)?, "payee":r.get::<_,String>(2)?,
        "cents":r.get::<_,i64>(3)?, "category":r.get::<_,String>(4)?, "kind":r.get::<_,String>(5)?,
        "memo":r.get::<_,String>(6)?, "source_id":r.get::<_,Option<String>>(7)?,
        "transfer":r.get::<_,Option<i64>>(8)?, "reviewed":r.get::<_,bool>(9)?,
        "original":r.get::<_,String>(10)?
    })))?.collect::<rusqlite::Result<_>>()?)
}

// Optional metadata, created on the first qualifying import only. Old backups
// remain valid and older versions still understand the underlying ledger.
pub fn remember(c: &Connection, account: i64, batch: i64) -> Result<()> {
    let stamp = digest(&entries(c, account, batch)?)?;
    c.execute_batch(
        "CREATE TABLE IF NOT EXISTS import_undo(
        batch_id INTEGER PRIMARY KEY REFERENCES import_batches(id), fingerprint TEXT NOT NULL,
        proof TEXT NOT NULL DEFAULT(lower(hex(randomblob(16)))) )",
    )?;
    c.execute(
        "INSERT INTO import_undo(batch_id,fingerprint) VALUES(?1,?2)",
        params![batch, stamp],
    )?;
    Ok(())
}

fn review(c: &Connection, account: i64) -> Result<(Value, Vec<i64>, Option<String>)> {
    let (batch, when, source, format, count, first, last): (
        i64,
        String,
        Option<String>,
        Option<String>,
        i64,
        String,
        String,
    ) = c
        .query_row(
            "SELECT b.id,b.imported_utc,s.source,s.format,b.entry_count,b.first_date,b.last_date
        FROM import_batches b LEFT JOIN statement_sources s ON b.id=s.batch_id
        WHERE b.account_id=?1 ORDER BY b.id DESC LIMIT 1",
            [account],
            |r| {
                Ok((
                    r.get(0)?,
                    r.get(1)?,
                    r.get(2)?,
                    r.get(3)?,
                    r.get(4)?,
                    r.get(5)?,
                    r.get(6)?,
                ))
            },
        )
        .optional()?
        .ok_or("No statements imported for this account.")?;
    if !matches!(format.as_deref(), Some("csv" | "ofx" | "qfx" | "qif")) {
        return Err("The latest batch is not a supported statement file.".into());
    }
    let rows = entries(c, account, batch)?;
    if rows.is_empty()
        || rows.len() as i64 != count
        || rows
            .iter()
            .any(|r| r["reviewed"] == true || !r["transfer"].is_null())
    {
        return Err(
            "This batch has missing, reviewed or transferred entries. Nothing removed.".into(),
        );
    }
    if exists(c, "statement_import_decisions")? {
        let record: Option<String> = c
            .query_row(
                "SELECT choices FROM statement_import_decisions WHERE batch_id=?",
                [batch],
                |r| r.get(0),
            )
            .optional()?;
        if let Some(raw) = record {
            let choices: Vec<crate::import_review::Decision> = serde_json::from_str(&raw)?;
            if choices
                .iter()
                .any(|d| matches!(d, crate::import_review::Decision::Accept { .. }))
            {
                return Err(
                    "This import matched existing entries. Review those entries individually."
                        .into(),
                );
            }
        }
    }
    let token: Option<String> = if exists(c, "statement_files")? {
        c.query_row(
            "SELECT token FROM statement_files WHERE batch_id=?",
            [batch],
            |r| r.get(0),
        )
        .optional()?
    } else {
        None
    };
    let saved: Option<(String, String)> = if exists(c, "import_undo")? {
        c.query_row(
            "SELECT fingerprint,proof FROM import_undo WHERE batch_id=?",
            [batch],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?
    } else {
        None
    };
    let fingerprint = digest(&rows)?;
    if let Some((expected, _)) = &saved {
        if expected != &fingerprint {
            return Err("An imported entry was edited. Nothing removed.".into());
        }
    } else {
        // Earlier versions have no commit fingerprint. Require the original
        // statement file and an exact, unmodified posting for every row.
        if token.is_none() {
            return Err("This older import has insufficient history to undo safely.".into());
        }
        for row in &rows {
            let original: Value =
                serde_json::from_str(row["original"].as_str().ok_or("Missing import record.")?)?;
            if [
                "date",
                "payee",
                "cents",
                "category",
                "kind",
                "source_id",
                "memo",
            ]
            .iter()
            .any(|&k| original[k] != row[k])
            {
                return Err("An older entry differs from its source. Nothing removed.".into());
            }
        }
    }
    // Cover all current and future entry references, including reconciliations,
    // split lines, bank links and rule history. Recheck inside the write transaction.
    let mut deps = c.prepare(
        "SELECT m.name,f.[from] FROM sqlite_schema m JOIN pragma_foreign_key_list(m.name) f
         WHERE m.type='table' AND f.[table]='entries' AND m.name<>'statement_source_rows'",
    )?;
    for dep in deps.query_map([], |r| Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?)))? {
        let (table, col) = dep?;
        let sql = format!(
            "SELECT 1 FROM \"{}\" WHERE \"{}\" IN (SELECT entry_id FROM statement_source_rows WHERE batch_id=?)",
            table.replace('"', "\"\""),
            col.replace('"', "\"\"")
        );
        if c.prepare(&sql)?.exists([batch])? {
            return Err(
                "An entry is reconciled, split or linked to other records. Nothing removed.".into(),
            );
        }
    }
    let sum = rows
        .iter()
        .try_fold(0i64, |a, r| a.checked_add(r["cents"].as_i64()?))
        .ok_or("Total out of range.")?;
    let effect = sum.checked_neg().ok_or("Total out of range.")?;
    let ids = rows
        .iter()
        .map(|r| r["id"].as_i64().unwrap())
        .collect::<Vec<_>>();
    let rev = crate::assistant::revision(c, account)?;
    let stamp = digest(&(fingerprint, saved, &token, rev))?;
    Ok((
        json!({"account":account,"batch":batch,"source":source,"count":count,"imported":when,
        "first":first,"last":last,"change":effect,"stamp":stamp}),
        ids,
        token,
    ))
}

pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    let save = get_str(v, "command")? == "undo_import";
    let tx = c.transaction_with_behavior(if save {
        TransactionBehavior::Immediate
    } else {
        TransactionBehavior::Deferred
    })?;
    let (current, ids, token) = review(&tx, account)?;
    if !save {
        return Ok(current);
    }
    if v["approve"] != true || v["review"] != current {
        return Err("Import changed or not confirmed. Preview again.".into());
    }
    let batch = get_i(&current, "batch")?;
    if let Some(key) = token {
        tx.execute(
            "DELETE FROM statement_files WHERE token=?1 AND batch_id=?2",
            params![key, batch],
        )?;
        if tx.execute(
            "DELETE FROM assistant_drafts WHERE token=?1 AND account_id=?2 AND result IS NOT NULL",
            params![key, account],
        )? != 1
        {
            return Err("Import draft no longer matches.".into());
        }
    }
    for table in [
        "statement_import_decisions",
        "import_undo",
        "export_windows",
        "statement_source_rows",
        "statement_sources",
    ] {
        if exists(&tx, table)? {
            tx.execute(&format!("DELETE FROM {table} WHERE batch_id=?"), [batch])?;
        }
    }
    tx.execute(
        "DELETE FROM import_batches WHERE id=?1 AND account_id=?2",
        params![batch, account],
    )?;
    let mut del =
        tx.prepare("DELETE FROM entries WHERE account_id=?1 AND id=?2 AND transfer_ref IS NULL")?;
    for id in ids {
        if del.execute(params![account, id])? != 1 {
            return Err("A posting changed. Nothing removed.".into());
        }
    }
    drop(del);
    if tx.prepare("PRAGMA foreign_key_check")?.exists([])? {
        return Err("Linked-record check failed.".into());
    }
    tx.commit()?;
    Ok(current)
}
