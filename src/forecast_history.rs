//! A forecast is evidence captured on approval, never a replay of today's rules.
//! Everything in the report is in the selected account's currency and integer cents.
use crate::{Result, assistant, budget, date, forecast};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Coverage {
    opening_date: String,
    last_posting: Option<String>,
    last_entry_id: Option<i64>,
    reconciled_through: Option<String>,
    statement_id: Option<i64>,
    bank_date: Option<String>,
    bank_batch_id: Option<i64>,
    ledger_revision: i64,
}

impl Coverage {
    fn latest_date(&self) -> &str {
        [
            &self.last_posting,
            &self.reconciled_through,
            &self.bank_date,
        ]
        .into_iter()
        .flatten()
        .map(String::as_str)
        .fold(self.opening_date.as_str(), std::cmp::max)
    }
}

pub fn earliest_as_of(c: &Connection, id: i64) -> Result<String> {
    Ok(coverage(c, id)?.latest_date().to_owned())
}

fn coverage(c: &Connection, id: i64) -> Result<Coverage> {
    let rev = assistant::revision(c, id)?;
    Ok(c.query_row(
        "SELECT a.opening_date,e.date,e.id,t.end,t.id,s.bank_date,s.batch_id
         FROM accounts a
         LEFT JOIN entries e ON e.id=(SELECT id FROM entries WHERE account_id=a.id
            ORDER BY date DESC,id DESC LIMIT 1)
         LEFT JOIN statements t ON t.id=(SELECT id FROM statements WHERE account_id=a.id
            ORDER BY end DESC LIMIT 1)
         LEFT JOIN statement_sources s ON s.batch_id=(SELECT b.id FROM import_batches b
            JOIN statement_sources x ON x.batch_id=b.id WHERE b.account_id=a.id AND x.bank_date IS NOT NULL
            ORDER BY x.bank_date DESC,b.id DESC LIMIT 1)
         WHERE a.id=?1",
        [id],
        |r| {
            Ok(Coverage {
                opening_date: r.get(0)?,
                last_posting: r.get(1)?,
                last_entry_id: r.get(2)?,
                reconciled_through: r.get(3)?,
                statement_id: r.get(4)?,
                bank_date: r.get(5)?,
                bank_batch_id: r.get(6)?,
                ledger_revision: rev,
            })
        },
    )?)
}

use crate::ledger::balance as opening;

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug, Clone)]
#[serde(deny_unknown_fields)]
pub struct Occurrence {
    occurrence_id: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub(crate) original_date: Option<String>,
    pub(crate) source: String,
    pub(crate) source_id: i64,
    pub(crate) date: String,
    pub(crate) name: String,
    pub(crate) category: String,
    pub(crate) cents: i64,
}

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug)]
#[serde(deny_unknown_fields)]
pub(crate) struct SavedDay {
    pub(crate) date: String,
    pub(crate) close_cents: i64,
    pub(crate) occurrences: Vec<Occurrence>,
}

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Snapshot {
    pub(crate) context: Context,
    pub(crate) days: Vec<SavedDay>,
}

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Context {
    format_version: u32,
    account_id: i64,
    account_name: String,
    currency: String,
    as_of: String,
    from: String,
    through: String,
    opening_cents: i64,
    coverage: Coverage,
    scenario_id: i64,
    scenario_name: String,
    pub(crate) scenario_revision: i64,
    #[serde(default,skip_serializing_if="serde_json::Value::is_null")]
    income: serde_json::Value,
}

// Reuse the Calendar's effective bills, scenario deltas and daily-close engine.
// The cutoff is a ledger date. The independent UTC capture time is assigned by SQLite.
pub fn preview(
    c: &Connection,
    account_id: i64,
    as_of: &str,
    through: &str,
    scenario_id: i64,
) -> Result<Snapshot> {
    with_move(c, account_id, as_of, through, scenario_id, None)
}

pub(crate) fn with_move(
    c: &Connection,
    account_id: i64,
    as_of: &str,
    through: &str,
    scenario_id: i64,
    draft: Option<&crate::what_if::Move>,
) -> Result<Snapshot> {
    let cut = date(as_of)?;
    let first = cut.succ_opt().ok_or("Invalid start")?;
    let end = date(through)?;
    if !(1..=366).contains(&(end - cut).num_days()) {
        return Err("Choose an end date 1 to 366 days after the forecast cutoff.".into());
    }
    let coverage = coverage(c, account_id)?;
    if as_of < coverage.latest_date() {
        return Err(format!("Choose a cutoff on or after {} to include the opening and all available account evidence.",coverage.latest_date()).into());
    }
    let (account_name,currency) = c.query_row(
        "SELECT name,currency FROM accounts WHERE id=?1 AND kind NOT IN ('Property','Investment')",
        [account_id],|r|Ok((r.get(0)?,r.get(1)?))).optional()?.ok_or("Choose a cash or debt account.")?;
    let opening_cents = opening(c, account_id, as_of)?;
    let (scenario_name, scenario_revision) = if scenario_id == 0 {
        ("Baseline".to_owned(), 0)
    } else {
        c.query_row(
            "SELECT name,revision FROM scenarios WHERE account_id=?1 AND id=?2",
            params![account_id, scenario_id],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?
        .ok_or("This scenario is not in the selected account.")?
    };
    let resolved=crate::cashflow::pay::dated(c,account_id,cut,first,end,scenario_id,draft)?;
    let originals=resolved.moved;
    let scheduled=resolved.items;
    let overlay=resolved.overlay;
    // SQLite may reuse a once/recurring row ID after deletion. Namespace the
    // replacement by the last snapshot that could have seen the retired row.
    let mut retired = BTreeMap::new();
    if installed(c)? {
        let mut q = c.prepare("SELECT source,source_id,last_snapshot FROM forecast_retired_sources WHERE account_id=?1")?;
        for row in q.query_map([account_id], |r| {
            Ok((
                (r.get::<_, String>(0)?, r.get::<_, i64>(1)?),
                r.get::<_, i64>(2)?,
            ))
        })? {
            let (key, epoch) = row?;
            retired.insert(key, epoch);
        }
    }
    let mut events = Vec::new();
    let mut by_day: BTreeMap<String, Vec<Occurrence>> = BTreeMap::new();
    for (source_id, item) in scheduled
        .into_iter()
        .map(|item| (item.bill_id, item))
        .chain(overlay)
    {
        let e = &item.event;
        let source_key = if item.source == "scenario" {
            format!("scenario:{scenario_id}:{scenario_revision}")
        } else {
            let epoch = retired
                .get(&(item.source.clone(), source_id))
                .copied()
                .unwrap_or(0);
            format!("{}:{epoch}", item.source)
        };
        let original_date = originals
            .get(&(item.source.clone(), source_id, e.date.clone()))
            .cloned();
        by_day.entry(e.date.clone()).or_default().push(Occurrence {
            occurrence_id: format!(
                "{account_id}:{source_key}:{source_id}:{}",
                original_date.as_ref().unwrap_or(&e.date)
            ),
            original_date,
            source: item.source,
            source_id,
            date: e.date.clone(),
            name: e.name.clone(),
            category: item.category,
            cents: e.cents,
        });
        events.push(item.event);
    }
    let from = first.to_string();
    let days = forecast(opening_cents, &from, through, &events, &[])?
        .into_iter()
        .map(|d| SavedDay {
            occurrences: by_day.remove(&d.date).unwrap_or_default(),
            date: d.date,
            close_cents: d.balance,
        })
        .collect();
    let snap = Snapshot {
        context: Context {
            format_version: 1,
            account_id,
            account_name,
            currency,
            as_of: as_of.into(),
            from,
            through: through.into(),
            opening_cents,
            coverage,
            scenario_id,
            scenario_name,
            scenario_revision,
            income:resolved.income,
        },
        days,
    };
    if serde_json::to_vec(&snap)?.len() > 2 * 1024 * 1024 {
        return Err("Forecast is too large for review. Choose fewer dates.".into());
    }
    Ok(snap)
}

// Optional v4 extension. Opening a pre-feature file or reading an empty history
// never runs DDL. The assistant transaction rolls back the entire save on error.
fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row("SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='forecast_snapshots')",[],|r|r.get(0))?)
}
fn install(c: &Connection) -> Result<()> {
    c.execute_batch(
        "CREATE TABLE forecast_snapshots(
            id INTEGER PRIMARY KEY AUTOINCREMENT,account_id INTEGER NOT NULL REFERENCES accounts(id),
            saved_at TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')),
            payload TEXT NOT NULL, UNIQUE(account_id,payload));
        CREATE INDEX forecast_history_order ON forecast_snapshots(account_id,id);
        CREATE TRIGGER forecast_no_edit BEFORE UPDATE ON forecast_snapshots
            BEGIN SELECT RAISE(ABORT,'Saved forecasts cannot be changed'); END;
        CREATE TRIGGER forecast_no_delete BEFORE DELETE ON forecast_snapshots
            BEGIN SELECT RAISE(ABORT,'Saved forecasts cannot be deleted'); END;
        CREATE TABLE forecast_retired_sources(
            account_id INTEGER NOT NULL,source TEXT NOT NULL,source_id INTEGER NOT NULL,
            last_snapshot INTEGER NOT NULL, PRIMARY KEY(account_id,source,source_id));
        CREATE TRIGGER forecast_forget_once AFTER DELETE ON planned BEGIN
            INSERT OR REPLACE INTO forecast_retired_sources VALUES(old.account_id,'once',old.id,
                (SELECT coalesce(max(id),0) FROM forecast_snapshots WHERE account_id=old.account_id)); END;
        CREATE TRIGGER forecast_forget_recurring AFTER DELETE ON schedules BEGIN
            INSERT OR REPLACE INTO forecast_retired_sources VALUES(old.account_id,'recurring',old.id,
                (SELECT coalesce(max(id),0) FROM forecast_snapshots WHERE account_id=old.account_id)); END;"
    )?;
    Ok(())
}

#[derive(Serialize)]
pub struct Summary {
    snapshot_id: i64,
    saved_at: String,
    as_of: String,
    through: String,
    scenario_name: String,
    scenario_revision: i64,
}
pub fn list(c: &Connection, account: i64) -> Result<Vec<Summary>> {
    if !installed(c)? {
        return Ok(vec![]);
    }
    let mut q=c.prepare("SELECT id,saved_at,json_extract(payload,'$.context.as_of'),json_extract(payload,'$.context.through'),
        json_extract(payload,'$.context.scenario_name'),json_extract(payload,'$.context.scenario_revision')
        FROM forecast_snapshots WHERE account_id=?1 ORDER BY id DESC")?;
    Ok(q.query_map([account], |r| {
        Ok(Summary {
            snapshot_id: r.get(0)?,
            saved_at: r.get(1)?,
            as_of: r.get(2)?,
            through: r.get(3)?,
            scenario_name: r.get(4)?,
            scenario_revision: r.get(5)?,
        })
    })?
    .collect::<rusqlite::Result<Vec<_>>>()?)
}

pub fn save(c: &Connection, account: i64, reviewed: Snapshot, approve: bool) -> Result<i64> {
    if !approve || account != reviewed.context.account_id {
        return Err("Review and approve this account's forecast before saving.".into());
    }
    let payload = serde_json::to_string(&reviewed)?;
    let exists = installed(c)?;
    if exists
        && let Some(id) = c
            .query_row(
                "SELECT id FROM forecast_snapshots WHERE account_id=?1 AND payload=?2",
                params![account, payload],
                |r| r.get(0),
            )
            .optional()?
    {
        return Ok(id); // Safe retry, even after a later posting.
    }
    if preview(
        c,
        account,
        &reviewed.context.as_of,
        &reviewed.context.through,
        reviewed.context.scenario_id,
    )? != reviewed
    {
        return Err("Forecast inputs changed. Review the updated forecast before saving.".into());
    }
    if !exists {
        install(c)?;
    }
    c.execute(
        "INSERT INTO forecast_snapshots(account_id,payload) VALUES(?1,?2)",
        params![account, payload],
    )?;
    Ok(c.last_insert_rowid())
}

#[derive(Clone, Serialize)]
struct Posting {
    entry_id: i64,
    date: String,
    payee: String,
    cents: i64,
    kind: String,
    category: String,
}

#[derive(Serialize, Clone)]
struct Evidence {
    occurrence: Option<Occurrence>,
    posting: Option<Posting>,
    // Daily evidence has no realized effect on an unobserved date. A driver
    // instead describes the effect on covered dates in its active interval.
    change_cents: Option<i64>,
}

// One half-open timing link or an unmatched item can affect many closes.
// Store each contribution once as an inclusive interval, never copy a growing
// list of prior postings into every subsequent day.
#[derive(Serialize)]
struct Driver {
    from: String,
    through: String,
    reason: &'static str,
    evidence: Evidence,
}

#[derive(Serialize)]
struct ComparedDay {
    date: String,
    saved_cents: i64,
    posted_cents: Option<i64>,
    variance_cents: Option<i64>,
    timing_cents: Option<i64>,
    unlinked_cents: Option<i64>,
    coverage: &'static str,
    statement_id: Option<i64>,
    evidence: Vec<Evidence>,
}

#[derive(Serialize)]
struct Lows {
    saved_date: String,
    saved_cents: i64,
    posted_date: String,
    posted_cents: i64,
    difference_cents: i64,
    days_moved: i64,
}
#[derive(Serialize)]
pub struct Report {
    snapshot_id: i64,
    saved_at: String,
    context: Context,
    current_coverage: Coverage,
    posted_opening_cents: i64,
    opening_difference_cents: i64,
    window_from: String,
    window_through: String,
    observed_days: usize,
    lows: Option<Lows>,
    drivers: Vec<Driver>,
    days: Vec<ComparedDay>,
}

fn drivers(days: &[ComparedDay], from: &str, through: &str) -> Result<Vec<Driver>> {
    let mut result = Vec::new();
    let observed: std::collections::BTreeSet<&str> = days
        .iter()
        .filter(|d| d.posted_cents.is_some())
        .map(|d| d.date.as_str())
        .collect();
    for day in days {
        let first = day.date.as_str().max(from);
        if first > through {
            break;
        }
        for e in &day.evidence {
            if e.change_cents == Some(0) {
                continue;
            }
            let (reason, last) = match (&e.occurrence, &e.posting) {
                (Some(o), Some(p)) => {
                    let resolution = std::cmp::max(&o.date, &p.date);
                    if resolution == &day.date {
                        continue;
                    }
                    let until = date(resolution)?
                        .pred_opt()
                        .ok_or("Invalid timing interval")?
                        .to_string();
                    ("timing", until.min(through.to_owned()))
                }
                (Some(_), None) => ("unlinked_forecast", through.to_owned()),
                (None, Some(_)) => ("unlinked_posting", through.to_owned()),
                _ => return Err("Forecast source missing.".into()),
            };
            if first <= last.as_str() && observed.range(first..=last.as_str()).next().is_some() {
                result.push(Driver {
                    from: first.into(),
                    through: last,
                    reason,
                    evidence: e.clone(),
                });
            }
        }
    }
    Ok(result)
}

fn difference(a: i64, b: i64) -> Result<i64> {
    a.checked_sub(b)
        .ok_or_else(|| "Forecast variance overflow".into())
}

fn lows(days: &[ComparedDay]) -> Result<Option<Lows>> {
    let comparable = days.iter().filter(|day| day.posted_cents.is_some());
    let Some(saved) = comparable.clone().min_by_key(|d| d.saved_cents) else {
        return Ok(None);
    };
    let Some((posted_date, posted_cents)) = comparable
        .filter_map(|d| Some((&d.date, d.posted_cents?)))
        .min_by_key(|p| p.1)
    else {
        return Ok(None);
    };
    Ok(Some(Lows {
        saved_date: saved.date.clone(),
        saved_cents: saved.saved_cents,
        posted_date: posted_date.clone(),
        posted_cents,
        difference_cents: difference(posted_cents, saved.saved_cents)?,
        days_moved: (date(posted_date)? - date(&saved.date)?).num_days(),
    }))
}

// Use only explicit reviewed links to occurrences in this snapshot. Never match
// on a similar name/amount, or join split allocations to a whole cash posting.
fn evidence(
    c: &Connection,
    snapshot_id: i64,
    snapshot: &Snapshot,
) -> Result<BTreeMap<String, Vec<Evidence>>> {
    let ctx = &snapshot.context;
    let mut occurrences = BTreeMap::new();
    for day in &snapshot.days {
        for o in &day.occurrences {
            occurrences.insert(
                (
                    o.source.clone(),
                    o.source_id,
                    o.original_date.clone().unwrap_or_else(|| o.date.clone()),
                ),
                o,
            );
        }
    }
    let mut by_day: BTreeMap<String, Vec<Evidence>> = BTreeMap::new();
    let mut q = c.prepare(
        "SELECT e.id,e.date,e.payee,e.cents,e.display_kind,e.display_category,
          b.source,b.bill_id,b.due,b.name,b.cents
        FROM display_postings e
        LEFT JOIN bill_review b ON b.account_id=e.account_id AND b.entry_id=e.id
          AND NOT EXISTS(SELECT 1 FROM forecast_retired_sources t WHERE t.account_id=b.account_id
            AND t.source=b.source AND t.source_id=b.bill_id AND t.last_snapshot>=?4)
        WHERE e.account_id=?1 AND (e.date BETWEEN ?2 AND ?3
           OR (e.date>?3 AND b.due BETWEEN ?2 AND ?3)) ORDER BY e.date,e.id",
    )?;
    let mut rows = q.query(params![ctx.account_id, ctx.from, ctx.through, snapshot_id])?;
    while let Some(row) = rows.next()? {
        let p = Posting {
            entry_id: row.get(0)?,
            date: row.get(1)?,
            payee: row.get(2)?,
            cents: row.get(3)?,
            kind: row.get(4)?,
            category: row.get(5)?,
        };
        let mut linked = None;
        if let Some(source) = row.get::<_, Option<String>>(6)? {
            let key = (source, row.get(7)?, row.get(8)?);
            let name: String = row.get(9)?;
            let amount: i64 = row.get(10)?;
            if let Some(o) = occurrences.get(&key)
                && o.name == name
                && o.cents == amount
                && p.cents == amount
            {
                linked = occurrences.remove(&key).cloned();
            }
        }
        // An early/late pair contributes on each of its two dates, with opposite
        // signs. Both records remain inspectable from either end of the link.
        let mut change = p.cents;
        if let Some(o) = &linked {
            if o.date == p.date {
                change = 0;
            } else {
                by_day.entry(o.date.clone()).or_default().push(Evidence {
                    occurrence: linked.clone(),
                    posting: Some(p.clone()),
                    change_cents: Some(difference(0, o.cents)?),
                });
            }
        }
        // A delayed posting beyond the end can explain a due item inside
        // the period. Only the due-side effect belongs to these closes.
        if p.date <= ctx.through {
            by_day.entry(p.date.clone()).or_default().push(Evidence {
                occurrence: linked,
                posting: Some(p),
                change_cents: Some(change),
            });
        }
    }
    for o in occurrences.into_values() {
        by_day.entry(o.date.clone()).or_default().push(Evidence {
            occurrence: Some(o.clone()),
            posting: None,
            change_cents: Some(difference(0, o.cents)?),
        });
    }
    Ok(by_day)
}

pub fn compare(
    c: &Connection,
    account: i64,
    snapshot_id: i64,
    from: Option<&str>,
    through: Option<&str>,
) -> Result<Report> {
    if !installed(c)? {
        return Err("No saved forecasts for this account.".into());
    }
    let (saved_at, payload): (String, String) = c
        .query_row(
            "SELECT saved_at,payload FROM forecast_snapshots WHERE account_id=?1 AND id=?2",
            params![account, snapshot_id],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )
        .optional()?
        .ok_or("No such forecast for this account.")?;
    let snapshot: Snapshot = serde_json::from_str(&payload)?;
    if snapshot.context.account_id != account || snapshot.context.format_version != 1 {
        return Err("Unsupported or inconsistent saved forecast.".into());
    }
    let window_from = from.unwrap_or(&snapshot.context.from).to_owned();
    let window_through = through.unwrap_or(&snapshot.context.through).to_owned();
    if date(&window_from)? > date(&window_through)?
        || window_from < snapshot.context.from
        || window_through > snapshot.context.through
    {
        return Err(format!(
            "Choose dates in order, within {} to {}.",
            snapshot.context.from, snapshot.context.through
        )
        .into());
    }
    let mut events = evidence(c, snapshot_id, &snapshot)?;
    let context = snapshot.context;
    let current_coverage = coverage(c, account)?;
    let posted_opening_cents = opening(c, account, &context.as_of)?;
    let opening_difference_cents = difference(posted_opening_cents, context.opening_cents)?;
    let mut q=c.prepare("SELECT id,start,end FROM statements WHERE account_id=?1 AND start<=?3 AND end>=?2 ORDER BY end")?;
    let periods = q
        .query_map(params![account, context.from, context.through], |r| {
            Ok((
                r.get::<_, i64>(0)?,
                r.get::<_, String>(1)?,
                r.get::<_, String>(2)?,
            ))
        })?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    let mut posted = posted_opening_cents;
    let (mut timing, mut unlinked) = (0, 0);
    let mut days = Vec::new();
    for saved in snapshot.days {
        let day = saved.date;
        let evidence = events.remove(&day).unwrap_or_default();
        let mut has_posting = false;
        for e in &evidence {
            if let Some(p) = &e.posting
                && p.date == day
            {
                budget::plus(&mut posted, p.cents)?;
                has_posting = true;
            }
            let component = if e.posting.is_some() && e.occurrence.is_some() {
                &mut timing
            } else {
                &mut unlinked
            };
            budget::plus(
                component,
                e.change_cents.ok_or("Missing forecast movement")?,
            )?;
        }
        let statement_id = periods
            .iter()
            .find(|(_, from, to)| from <= &day && &day <= to)
            .map(|p| p.0);
        let observed = statement_id.is_some() || has_posting;
        // A register close is not a bank balance. Never interpolate dates
        // with no posted row and no completed statement covering the day.
        let variance = if observed {
            Some(difference(posted, saved.close_cents)?)
        } else {
            None
        };
        if let Some(v) = variance
            && i128::from(v)
                != i128::from(opening_difference_cents) + i128::from(timing) + i128::from(unlinked)
        {
            return Err("The saved series and its evidence disagree.".into());
        }
        days.push(ComparedDay {
            date: day,
            saved_cents: saved.close_cents,
            posted_cents: observed.then_some(posted),
            variance_cents: variance,
            timing_cents: observed.then_some(timing),
            unlinked_cents: observed.then_some(unlinked),
            coverage: if statement_id.is_some() {
                "statement_period"
            } else if has_posting {
                "posted_only"
            } else {
                "unobserved"
            },
            statement_id,
            evidence,
        });
    }
    // Keep the original opening and cross-boundary links when zooming.
    // Only the visible dates participate in the two comparable lows.
    let drivers = drivers(&days, &window_from, &window_through)?;
    days.retain(|d| d.date >= window_from && d.date <= window_through);
    // A scheduled item can explain a later known close while its own day
    // has no evidence. Only expose its realized effect where observed.
    for day in days.iter_mut().filter(|d| d.posted_cents.is_none()) {
        for source in &mut day.evidence {
            source.change_cents = None;
        }
    }
    Ok(Report {
        snapshot_id,
        drivers,
        window_from,
        window_through,
        saved_at,
        context,
        current_coverage,
        posted_opening_cents,
        opening_difference_cents,
        observed_days: days.iter().filter(|d| d.posted_cents.is_some()).count(),
        lows: lows(&days)?,
        days,
    })
}
