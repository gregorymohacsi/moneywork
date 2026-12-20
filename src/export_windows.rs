//! Export search windows, never inferred from postings or bank balances.
//! OFX 2.3 §3.2.7: DTSTART inclusive, DTEND exclusive. Convert a declared
//! boundary at midnight to inclusive business dates. Never round a partial day.
use crate::{Preview, Result, ofx_tag};
use chrono::NaiveDate;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Debug, Clone, Copy, Eq, PartialEq, Ord, PartialOrd, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Span {
    pub start: NaiveDate,
    pub end: NaiveDate,
}

fn boundary(input: &str, end: bool) -> Option<NaiveDate> {
    let digits = input.get(..8)?;
    if !digits.bytes().all(|b| b.is_ascii_digit()) {
        return None;
    }
    let d = NaiveDate::parse_from_str(digits, "%Y%m%d").ok()?;
    match (&input[8..], end) {
        ("" | "000000" | "000000.000", true) => d.pred_opt(),
        ("" | "000000" | "000000.000", false) => Some(d),
        // Common end-of-business-day exports explicitly include that date.
        ("235959" | "235959.999" | "235959.000", true) => Some(d),
        _ => None,
    }
}

pub fn declared(format: &str, raw: &str) -> Option<Span> {
    if !matches!(format, "ofx" | "qfx") || raw.matches("<BANKTRANLIST>").count() != 1 {
        return None;
    }
    let block = raw
        .split_once("<BANKTRANLIST>")?
        .1
        .split_once("</BANKTRANLIST>")?
        .0;
    if block.matches("<DTSTART>").count() != 1 || block.matches("<DTEND>").count() != 1 {
        return None;
    }
    let header = block.split("<STMTTRN>").next()?;
    let start = boundary(&ofx_tag(header, "DTSTART")?, false)?;
    let end = boundary(&ofx_tag(header, "DTEND")?, true)?;
    (start <= end).then_some(Span { start, end })
}
pub fn checked(span: Option<Span>, rows: &[Preview]) -> Option<Span> {
    let s = span?;
    for row in rows {
        let d = crate::date(&row.entry.date).ok()?;
        // Nonconforming inclusive-midnight files and backdated activity
        // need review. Do not guess the bank's convention from postings.
        if d < s.start || d > s.end {
            return None;
        }
    }
    Some(s)
}

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='export_windows')",
        [],
        |r| r.get(0),
    )?)
}
fn install(c: &Connection) -> Result<()> {
    c.execute_batch(
        "CREATE TABLE IF NOT EXISTS export_windows(
      account_id INTEGER NOT NULL REFERENCES accounts(id),start TEXT NOT NULL,end TEXT NOT NULL,
      batch_id INTEGER UNIQUE REFERENCES import_batches(id),complete INTEGER NOT NULL,
      source TEXT NOT NULL, PRIMARY KEY(account_id,start,end,batch_id));
      CREATE TABLE IF NOT EXISTS acknowledged_gaps(
      account_id INTEGER NOT NULL REFERENCES accounts(id),start TEXT NOT NULL,end TEXT NOT NULL,
      acknowledged_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,PRIMARY KEY(account_id,start,end));",
    )?;
    Ok(())
}
pub fn record(
    c: &Connection,
    id: i64,
    batch: Option<i64>,
    source: &str,
    s: Span,
    complete: bool,
) -> Result<()> {
    if c.is_autocommit() {
        return Err("Coverage requires an approved import.".into());
    }
    install(c)?;
    c.execute(
        "INSERT INTO export_windows VALUES(?1,?2,?3,?4,?5,?6)",
        params![
            id,
            s.start.to_string(),
            s.end.to_string(),
            batch,
            complete,
            source
        ],
    )?;
    Ok(())
}
fn union(mut v: Vec<Span>) -> Vec<Span> {
    v.sort_unstable();
    let mut a: Vec<Span> = Vec::new();
    for s in v {
        if let Some(last) = a.last_mut().filter(|r| (s.start - r.end).num_days() <= 1) {
            last.end = last.end.max(s.end);
        } else {
            a.push(s);
        }
    }
    a
}
fn spans(c: &Connection, id: i64, sql: &str) -> Result<Vec<Span>> {
    let mut stmt = c.prepare(sql)?;
    let mut v = Vec::new();
    for r in stmt.query_map([id], |r| {
        Ok((r.get::<_, String>(0)?, r.get::<_, String>(1)?))
    })? {
        let (start, end) = r?;
        v.push(Span {
            start: crate::date(&start)?,
            end: crate::date(&end)?,
        });
    }
    Ok(v)
}
pub fn stored(c: &Connection, id: i64, full: bool) -> Result<Vec<Span>> {
    if !installed(c)? {
        return Ok(Vec::new());
    }
    spans(
        c,
        id,
        if full {
            "SELECT start,end FROM export_windows WHERE account_id=?1 AND complete=1"
        } else {
            "SELECT start,end FROM export_windows WHERE account_id=?1"
        },
    )
}
pub fn covers(c: &Connection, id: i64, start: NaiveDate, end: NaiveDate) -> Result<bool> {
    covers_with(c, id, start, end, &[])
}

pub(crate) fn covers_with(
    c: &Connection,
    id: i64,
    start: NaiveDate,
    end: NaiveDate,
    proof: &[(i64, Span)],
) -> Result<bool> {
    let mut spans = stored(c, id, true)?;
    spans.extend(
        proof
            .iter()
            .filter_map(|(account, span)| (*account == id).then_some(*span)),
    );
    Ok(union(spans)
        .iter()
        .any(|s| s.start <= start && end <= s.end))
}
pub fn status(c: &Connection, id: i64, incoming: Option<Span>) -> Result<Value> {
    let mut ranges = stored(c, id, false)?;
    let present = installed(c)?;
    let unknown:i64=c.query_row(if present{
        "SELECT count(*) FROM import_batches b LEFT JOIN export_windows w ON w.batch_id=b.id WHERE b.account_id=?1 AND w.batch_id IS NULL"
    }else{"SELECT count(*) FROM import_batches WHERE account_id=?1"},[id],|r|r.get(0))?;
    let adds = incoming.is_some_and(|s| {
        !union(ranges.clone())
            .iter()
            .any(|r| r.start <= s.start && r.end >= s.end)
    });
    if let Some(s) = incoming {
        ranges.push(s);
    }
    let ranges = union(ranges);
    let ack = if present {
        spans(
            c,
            id,
            "SELECT start,end FROM acknowledged_gaps WHERE account_id=?1",
        )?
    } else {
        vec![]
    };
    let mut gaps = Vec::new();
    if unknown == 0 {
        for pair in ranges.windows(2) {
            let s = Span {
                start: pair[0].end.succ_opt().unwrap(),
                end: pair[1].start.pred_opt().unwrap(),
            };
            gaps.push(json!({"start":s.start,"end":s.end,"acknowledged":ack.contains(&s)}));
        }
    }
    Ok(
        json!({"incoming":incoming,"unknown_batches":unknown,"ranges":ranges,"gaps":gaps,"adds_coverage":adds}),
    )
}
pub fn acknowledge(c: &Connection, id: i64, s: Span, approve: bool) -> Result<Value> {
    if !approve
        || c.is_autocommit()
        || !status(c, id, None)?["gaps"]
            .as_array()
            .unwrap()
            .iter()
            .any(|v| v["start"] == json!(s.start) && v["end"] == json!(s.end))
    {
        return Err("Review this account's current gap before acknowledging.".into());
    }
    c.execute(
        "INSERT OR IGNORE INTO acknowledged_gaps(account_id,start,end) VALUES(?1,?2,?3)",
        params![id, s.start.to_string(), s.end.to_string()],
    )?;
    status(c, id, None)
}

pub fn save_only(
    c: &Connection,
    id: i64,
    input: crate::import_review::FileInput,
    span: Span,
    revision: i64,
    approve: bool,
) -> Result<Value> {
    if !approve || c.is_autocommit() || revision != crate::assistant::revision(c, id)? {
        return Err("Review this account and statement again.".into());
    }
    let r = crate::import_review::inspect(c, id, input)?;
    if r["coverage"]["incoming"] != json!(span)
        || !r["rows"]
            .as_array()
            .unwrap()
            .iter()
            .all(|v| v["status"] == "duplicate" && v["entry"]["source_id"].is_string())
    {
        return Err("Coverage only requires a valid empty or fully repeated statement.".into());
    }
    if r["coverage"]["adds_coverage"] == true {
        record(
            c,
            id,
            None,
            r["source"]["name"].as_str().unwrap(),
            span,
            true,
        )?;
    }
    status(c, id, None)
}
