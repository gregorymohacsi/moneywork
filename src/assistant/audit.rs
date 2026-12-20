//! Read-only household audits. A checkpoint contains counts and logical content
//! digests, never receipt text, provider IDs, draft tokens or a copy of the file.
use crate::{Result, date};
use rusqlite::{Connection, params, types::ValueRef};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::collections::BTreeMap;

// Shared by snapshot validation and the local Agent API. The caller pins
// one read transaction or supplies an isolated in-memory backup image.
pub(crate) fn validate(c: &Connection) -> Result<()> {
    if c.query_row("PRAGMA integrity_check", [], |r| r.get::<_, String>(0))? != "ok"
        || c.prepare("PRAGMA foreign_key_check")?.exists([])?
    {
        return Err("Integrity or linked-record checks failed.".into());
    }
    crate::currency::validate(c)?;
    let model = crate::open_file(":memory:", Some(crate::currency::code(c)?))?;
    let mut objects = model.prepare(
        "SELECT type,name FROM sqlite_schema
         WHERE type IN ('table','view','trigger','index') AND name NOT LIKE 'sqlite_%'",
    )?;
    let mut check = c.prepare("SELECT 1 FROM sqlite_schema WHERE type=?1 AND name=?2")?;
    let mut columns = model.prepare("SELECT name FROM pragma_table_info(?1)")?;
    let mut has = c.prepare("SELECT 1 FROM pragma_table_info(?1) WHERE name=?2")?;
    let mut rows = objects.query([])?;
    while let Some(row) = rows.next()? {
        let kind: String = row.get(0)?;
        let table: String = row.get(1)?;
        if !check.exists([&kind, &table])? {
            return Err("Incomplete Moneywork schema.".into());
        }
        if kind == "table" || kind == "view" {
            for name in columns.query_map([&table], |r| r.get::<_, String>(0))? {
                if !has.exists([&table, &name?])? {
                    return Err("Missing ledger fields.".into());
                }
            }
        }
    }
    Ok(())
}

#[derive(Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
struct Section {
    rows: u64,
    sha256: String,
}

#[derive(Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Checkpoint {
    version: u32,
    schema: i32,
    last_entry_id: i64,
    revisions: Vec<(i64, i64)>,
    sections: BTreeMap<String, Section>,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub(super) struct Verification {
    before: Checkpoint,
    target_account: i64,
    additions: Vec<Addition>,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
struct Addition {
    id: i64,
    date: String,
    payee: String,
    cents: i64,
    category: String,
    #[serde(default)]
    memo: String,
    bill: Option<crate::bill_posting::Key>,
}

fn section(name: &str) -> &'static str {
    match name {
        "accounts" | "account_institutions" | "account_values" => "accounts",
        "entries" => "postings",
        "bill_review" | "bill_check_notes" | "bill_check_dates" => "bill_checks",
        "planned" | "schedules" => "schedules",
        "statements" | "cleared" | "bank_clearance" => "reconciliations",
        "assistant_drafts" => "drafts",
        "income_budgets" | "year_plans" | "year_members" | "year_salary_models" => "budgets",
        s if s.starts_with("budget") => "budgets",
        "import_batches" | "export_windows" | "acknowledged_gaps" => "imports",
        s if s.starts_with("statement_") => "imports",
        "scenarios" | "scenario_events" => "scenarios",
        // Cover optional features and newly introduced tables by default.
        _ => "other",
    }
}

fn bytes(hash: &mut Sha256, data: &[u8]) {
    hash.update((data.len() as u64).to_be_bytes());
    hash.update(data);
}

// Sort row hashes, not rowids or locale-sensitive text. A restored file or
// VACUUM can change physical order. Retain multiplicity and SQLite value types.
fn hash_rows(c: &Connection, sql: &str, excluded: &[i64], hash: &mut Sha256) -> Result<u64> {
    let mut statement = c.prepare(sql)?;
    let width = statement.column_count();
    let mut rows = statement.query(rusqlite::params_from_iter(excluded))?;
    let mut digests = Vec::new();
    while let Some(row) = rows.next()? {
        let mut h = Sha256::new();
        for i in 0..width {
            match row.get_ref(i)? {
                ValueRef::Null => h.update([0]),
                ValueRef::Integer(v) => {
                    h.update([1]);
                    h.update(v.to_be_bytes());
                }
                ValueRef::Real(v) => {
                    h.update([2]);
                    h.update(v.to_bits().to_be_bytes());
                }
                ValueRef::Text(v) => {
                    h.update([3]);
                    bytes(&mut h, v);
                }
                ValueRef::Blob(v) => {
                    h.update([4]);
                    bytes(&mut h, v);
                }
            }
        }
        digests.push(h.finalize());
    }
    digests.sort_unstable();
    let count = digests.len() as u64;
    hash.update(count.to_be_bytes());
    for digest in digests {
        hash.update(digest);
    }
    Ok(count)
}

#[derive(Default)]
struct AddedRows {
    entries: Vec<i64>,
    drafts: Vec<i64>,
    links: Vec<i64>,
}

fn sections(c: &Connection, added: &AddedRows) -> Result<BTreeMap<String, Section>> {
    let mut groups = BTreeMap::<&str, (u64, Sha256)>::new();
    let mut schema = Sha256::new();
    let count = hash_rows(
        c,
        "SELECT type,name,tbl_name,sql FROM main.sqlite_schema WHERE name NOT GLOB 'sqlite_*'",
        &[],
        &mut schema,
    )?;
    groups.insert("schema", (count, schema));
    let mut tables = c.prepare(
        "SELECT name FROM main.sqlite_schema WHERE type='table'
        AND (name NOT GLOB 'sqlite_*' OR name='sqlite_sequence') ORDER BY name",
    )?;
    for table in tables.query_map([], |r| r.get::<_, String>(0))? {
        let name = table?;
        // Revisions are compared separately, account by account.
        let exclude: &[i64] = match name.as_str() {
            "account_revisions" => continue,
            "entries" => &added.entries,
            "assistant_drafts" => &added.drafts,
            "bill_review" => &added.links,
            _ => &[],
        };
        // Identifiers are from the pinned database schema, never the request.
        let mut sql = format!("SELECT * FROM main.\"{}\"", name.replace('"', "\"\""));
        if !exclude.is_empty() {
            let slots = vec!["?"; exclude.len()].join(",");
            sql.push_str(&format!(" WHERE rowid NOT IN ({slots})"));
        }
        let (n, h) = groups.entry(section(&name)).or_default();
        bytes(h, name.as_bytes());
        *n += hash_rows(c, &sql, exclude, h)?;
    }
    Ok(groups
        .into_iter()
        .map(|(name, (rows, h))| {
            (
                name.to_owned(),
                Section {
                    rows,
                    sha256: format!("{:x}", h.finalize()),
                },
            )
        })
        .collect())
}

fn revisions(c: &Connection) -> Result<Vec<(i64, i64)>> {
    Ok(
        c.prepare("SELECT account_id,rev FROM account_revisions ORDER BY account_id")?
            .query_map([], |r| Ok((r.get(0)?, r.get(1)?)))?
            .collect::<rusqlite::Result<_>>()?,
    )
}

pub(super) fn check(c: &Connection) -> Result<Value> {
    validate(c)?;
    let before = Checkpoint {
        version: 1,
        schema: crate::currency::version(c)?,
        last_entry_id: c.query_row("SELECT coalesce(max(id),0) FROM entries", [], |r| r.get(0))?,
        revisions: revisions(c)?,
        sections: sections(c, &AddedRows::default())?,
    };
    Ok(json!({"integrity":"ok","foreign_keys":"ok","schema":"ok","checkpoint":before}))
}

// Only disregard a row after matching the exact posting, its completed
// single-row draft and, when requested, the individual scheduled occurrence.
fn verify_one(
    c: &Connection,
    account: i64,
    prior: i64,
    a: &Addition,
    added: &mut AddedRows,
) -> Result<()> {
    if !c
        .prepare(
            "SELECT 1 FROM entries WHERE id=?1 AND account_id=?2 AND date=?3
        AND payee=?4 AND cents=?5 AND category=?6 AND memo=?7 AND kind='manual'
        AND source_id IS NULL AND transfer_ref IS NULL",
        )?
        .exists(params![
            a.id, account, a.date, a.payee, a.cents, a.category, a.memo
        ])?
    {
        return Err("A new entry differs from the expected manual posting.".into());
    }
    added.entries.push(a.id);
    let result = serde_json::to_string(&[a.id])?;
    let mut drafts = c.prepare(
        "SELECT rowid FROM assistant_drafts WHERE account_id=?1 AND rev=?2
        AND result=?3 AND selection='[0]' AND payload='[]'",
    )?;
    let ids = drafts
        .query_map(params![account, prior, result], |r| r.get::<_, i64>(0))?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    if ids.len() != 1 {
        return Err("Expected one completed manual draft for each posting.".into());
    }
    added.drafts.push(ids[0]);
    if let Some(bill) = &a.bill {
        let key = serde_json::to_value(bill)?;
        let day = date(crate::get_str(&key, "date")?)?;
        let scheduled = crate::budget::raw_items(c, account, day, day)?
            .into_iter()
            .find(|i| key["source"] == i.source && key["bill_id"] == i.bill_id)
            .ok_or("The expected scheduled occurrence is missing.")?;
        if scheduled.event.cents != a.cents || a.cents >= 0 {
            return Err("Expected an exact scheduled debit.".into());
        }
        let row = c
            .query_row(
                "SELECT rowid FROM bill_review WHERE account_id=?1 AND entry_id=?2
            AND source=?3 AND bill_id=?4 AND due=?5 AND name=?6 AND cents=?7 AND category=?8",
                params![
                    account,
                    a.id,
                    scheduled.source,
                    scheduled.bill_id,
                    scheduled.event.date,
                    scheduled.event.name,
                    scheduled.event.cents,
                    scheduled.category
                ],
                |r| r.get(0),
            )
            .map_err(|_| "Missing or different bill link.")?;
        added.links.push(row);
    }
    Ok(())
}

pub(super) fn verify(c: &Connection, mut input: Verification) -> Result<Value> {
    let before = input.before;
    let id = input.target_account;
    if before.version != 1
        || before.schema != crate::currency::version(c)?
        || id <= 0
        || !(1..=200).contains(&input.additions.len())
    {
        return Err("Supply a current checkpoint, one account and 1–200 additions.".into());
    }
    validate(c)?;
    let mut expected: BTreeMap<_, _> = before.revisions.iter().copied().collect();
    if expected.len() != before.revisions.len() {
        return Err("Duplicate account revision.".into());
    }
    let rev = expected.entry(id).or_default();
    let mut previous = before.last_entry_id;
    let mut added = AddedRows::default();
    input.additions.sort_by_key(|a| a.id);
    for a in &input.additions {
        if a.id <= previous {
            return Err("Expected distinct new posting IDs after the checkpoint.".into());
        }
        verify_one(c, id, *rev, a, &mut added)?;
        previous = a.id;
        *rev = rev.checked_add(1).ok_or("Invalid account revision.")?;
    }
    if expected.into_iter().collect::<Vec<_>>() != revisions(c)? {
        return Err("Unexpected account revision change.".into());
    }
    let current = sections(c, &added)?;
    if current != before.sections {
        return Err(
            "Other ledger records changed. Compare fresh ledger_check sections before proceeding."
                .into(),
        );
    }
    Ok(
        json!({"verified":true,"integrity":"ok","foreign_keys":"ok","account_id":id,
        "entry_ids":added.entries,"confirmed_bills":added.links.len(),"existing_postings_unchanged":true,
        "verified_sections":current.keys().collect::<Vec<_>>() }),
    )
}
