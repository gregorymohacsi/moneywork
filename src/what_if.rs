//! A saved timing choice changes a forecast occurrence, never its source.
use crate::{
    Result,
    budget::Item,
    date,
    forecast_history::{self, Snapshot},
};
use chrono::NaiveDate;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};

// Optional v4 extension. Record retired generations before SQLite can recycle
// a one-time or repeating row ID. No DDL on reads, including old money files.
pub(crate) fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS timing_epochs(
        account_id INTEGER NOT NULL,source TEXT NOT NULL,bill_id INTEGER NOT NULL,epoch INTEGER NOT NULL,
        PRIMARY KEY(account_id,source,bill_id));
        CREATE TABLE IF NOT EXISTS scenario_moves(
        scenario_id INTEGER NOT NULL REFERENCES scenarios(id) ON DELETE CASCADE,
        source TEXT NOT NULL,bill_id INTEGER NOT NULL,due TEXT NOT NULL,target TEXT NOT NULL,
        epoch INTEGER NOT NULL,
        PRIMARY KEY(scenario_id,source,bill_id,due,epoch),UNIQUE(scenario_id,source,bill_id,target,epoch));")?;
    for (table, source) in [("planned", "once"), ("schedules", "recurring")] {
        for operation in ["UPDATE", "DELETE"] {
            let guard = match (operation, table) {
                ("DELETE", _) => "",
                (_, "planned") => {
                    "WHEN old.date IS NOT new.date OR old.cents IS NOT new.cents OR old.name IS NOT new.name OR old.category IS NOT new.category"
                }
                _ => {
                    "WHEN old.start IS NOT new.start OR old.end IS NOT new.end OR old.frequency IS NOT new.frequency OR old.previous_weekday IS NOT new.previous_weekday OR old.cents IS NOT new.cents OR old.name IS NOT new.name OR old.category IS NOT new.category"
                }
            };
            // A source edit invalidates assumptions about that rule, including
            // timing moves prepared before a delete and an identical reinsert.
            c.execute_batch(&format!(
                "CREATE TRIGGER IF NOT EXISTS timing_{table}_{operation}
             AFTER {operation} ON {table} {guard} BEGIN
             INSERT INTO timing_epochs VALUES(old.account_id,'{source}',old.id,1)
             ON CONFLICT(account_id,source,bill_id) DO UPDATE SET epoch=epoch+1;
             UPDATE scenarios SET revision=revision+1 WHERE account_id=old.account_id AND id IN
               (SELECT scenario_id FROM scenario_moves WHERE source='{source}' AND bill_id=old.id
                AND epoch=(SELECT epoch-1 FROM timing_epochs WHERE account_id=old.account_id AND source='{source}' AND bill_id=old.id));
             END;"
            ))?;
        }
    }
    Ok(())
}
fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='scenario_moves')",
        [],
        |r| r.get(0),
    )?)
}
fn require_cash(c: &Connection, account: i64) -> Result<()> {
    if !c.query_row("SELECT EXISTS(SELECT 1 FROM accounts WHERE id=?1 AND kind IN ('Cash','Everyday','Savings'))",[account],|r|r.get::<_,bool>(0))?{
        return Err("Choose a cash account for comparison.".into())
    }
    Ok(())
}
// Keep invalidated assumptions for attribution. A replacement or reviewed
// occurrence must never inherit a move from the old schedule.
const MOVES:&str=" FROM scenario_moves m JOIN scenarios s ON s.id=m.scenario_id
 LEFT JOIN timing_epochs t ON t.account_id=s.account_id AND t.source=m.source AND t.bill_id=m.bill_id
 WHERE s.account_id=?1 AND s.id=?2 ";
fn inactive(c: &Connection, account: i64, id: i64, scope: &Scope) -> Result<i64> {
    if id == 0 || !installed(c)? {
        return Ok(0);
    }
    Ok(c.query_row(&format!("SELECT count(*) {MOVES} AND
     (m.target BETWEEN date(?3,'+1 day') AND ?4 OR m.due BETWEEN date(?3,'+1 day') AND ?4)
     AND (m.epoch!=coalesce(t.epoch,0) OR m.due<=?3 OR m.target<=?3 OR EXISTS(
      SELECT 1 FROM bill_review r WHERE r.account_id=?1 AND r.source=m.source AND r.bill_id=m.bill_id AND r.due=m.due))"),
      params![account,id,scope.as_of,scope.through],|row|row.get(0))?)
}
type Key = (String, i64, String);
type Dates = BTreeMap<Key, String>;

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Choice {
    account_id: i64,
    scenario_id: i64,
    revision: i64,
    epoch: i64,
    source: String,
    bill_id: i64,
    due: String,
    from: String,
    name: String,
    category: String,
    cents: i64,
}
#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Move {
    item: Choice,
    to: String,
}

/// Retain original occurrence identity for evidence and future statement matches.
/// Only future, unreviewed occurrences can move. A new cutoff supersedes a
/// what-if which crossed it. Fetch an out-of-window source when moved into view.
pub(crate) fn apply(
    c: &Connection,
    account: i64,
    variant: i64,
    from: NaiveDate,
    end: NaiveDate,
    items: &mut Vec<Item>,
    draft: Option<&Move>,
) -> Result<Dates> {
    let mut moves = Dates::new();
    if variant == 0 || end < from {
        return Ok(moves);
    }
    if installed(c)? {
        let mut q=c.prepare(&format!("SELECT m.source,m.bill_id,m.due,m.target {MOVES}
            AND m.epoch=coalesce(t.epoch,0) AND m.due>=?3 AND m.target>=?3 AND (m.due<=?4 OR m.target<=?4)"))?;
        for row in q.query_map(
            params![account, variant, from.to_string(), end.to_string()],
            |r| Ok(((r.get(0)?, r.get(1)?, r.get(2)?), r.get(3)?)),
        )? {
            let (k, v) = row?;
            moves.insert(k, v);
        }
    }
    if let Some(m) = draft {
        let it = &m.item;
        let k = (it.source.clone(), it.bill_id, it.due.clone());
        if m.to == it.due {
            moves.remove(&k);
        } else {
            moves.insert(k, m.to.clone());
        }
    }
    let mut originals = Dates::new();
    if moves.is_empty() {
        return Ok(originals);
    }
    for (source, bill_id, due) in moves.keys() {
        let day = date(due)?;
        if day > end {
            items.extend(
                crate::bill_review::effective(c, account, day, day)?
                    .into_iter()
                    .filter(|i| i.source == *source && i.bill_id == *bill_id),
            );
        }
    }
    let mut seen = BTreeSet::new();
    for row in items
        .iter_mut()
        .filter(|i| i.account == account && matches!(i.source.as_str(), "once" | "recurring"))
    {
        let mut key = (row.source.clone(), row.bill_id, row.event.date.clone());
        if let Some(target) = moves.get(&key) {
            key.2 = target.clone();
            originals.insert(
                key.clone(),
                std::mem::replace(&mut row.event.date, target.clone()),
            );
        }
        if !seen.insert(key) {
            return Err("That rule already has an occurrence on this date.".into());
        }
    }
    let last = end.to_string();
    items.retain(|r| r.event.date <= last);
    items.sort_by(|a, b| a.event.date.cmp(&b.event.date));
    Ok(originals)
}

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Scope {
    as_of: String,
    through: String,
    left_id: i64,
    right_id: i64,
    proposal: Option<Move>,
}
#[derive(Serialize, Deserialize, Debug, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Side {
    inactive_moves: i64,
    low_date: String,
    low_cents: i64,
    shortfall_cents: i64,
    closing_cents: i64,
    snapshot: Snapshot,
}
impl Side {
    fn new(snapshot: Snapshot, inactive_moves: i64) -> Result<Self> {
        let low = snapshot
            .days
            .iter()
            .min_by_key(|d| d.close_cents)
            .ok_or("Empty comparison period.")?;
        Ok(Self {
            inactive_moves,
            low_date: low.date.clone(),
            low_cents: low.close_cents,
            shortfall_cents: low
                .close_cents
                .min(0)
                .checked_neg()
                .ok_or("Shortfall overflow")?,
            closing_cents: snapshot.days.last().unwrap().close_cents,
            snapshot,
        })
    }
}
#[derive(Serialize, Deserialize, Debug, PartialEq, Eq)]
#[serde(deny_unknown_fields)]
pub struct Comparison {
    scope: Scope,
    left: Side,
    right: Side,
    choices: Vec<Choice>,
    differences: Vec<i64>,
}
fn choices(c: &Connection, account: i64, variant: i64, snapshot: &Snapshot) -> Result<Vec<Choice>> {
    if variant == 0 {
        return Ok(Vec::new());
    }
    let mut epochs = BTreeMap::new();
    if installed(c)? {
        let mut q =
            c.prepare("SELECT source,bill_id,epoch FROM timing_epochs WHERE account_id=?1")?;
        for entry in q.query_map([account], |r| {
            Ok((
                (r.get::<_, String>(0)?, r.get::<_, i64>(1)?),
                r.get::<_, i64>(2)?,
            ))
        })? {
            let (key, n) = entry?;
            epochs.insert(key, n);
        }
    }
    let mut out = Vec::new();
    for item in snapshot.days.iter().flat_map(|d| &d.occurrences) {
        if !matches!(item.source.as_str(), "once" | "recurring") {
            continue;
        }
        out.push(Choice {
            account_id: account,
            scenario_id: variant,
            revision: snapshot.context.scenario_revision,
            epoch: *epochs
                .get(&(item.source.clone(), item.source_id))
                .unwrap_or(&0),
            source: item.source.clone(),
            bill_id: item.source_id,
            due: item
                .original_date
                .clone()
                .unwrap_or_else(|| item.date.clone()),
            from: item.date.clone(),
            name: item.name.clone(),
            category: item.category.clone(),
            cents: item.cents,
        });
    }
    Ok(out)
}

// Called inside a single assistant transaction, with the same cutoff and
// account on both sides. A proposal is evaluated entirely in memory.
pub fn compare(c: &Connection, account: i64, scope: Scope) -> Result<Comparison> {
    require_cash(c, account)?;
    if scope.left_id == scope.right_id {
        return Err("Choose two different scenarios.".into());
    }
    let left = forecast_history::preview(c, account, &scope.as_of, &scope.through, scope.left_id)?;
    let mut right =
        forecast_history::preview(c, account, &scope.as_of, &scope.through, scope.right_id)?;
    let options = choices(c, account, scope.right_id, &right)?;
    if let Some(m) = &scope.proposal {
        if !options.contains(&m.item) {
            return Err("The occurrence or scenario changed. Reload the comparison.".into());
        }
        let target = date(&m.to)?;
        if target <= date(&scope.as_of)?
            || target > date(&scope.through)?
            || target == date(&m.item.from)?
        {
            return Err(
                "Choose a different date after the cutoff and within this forecast.".into(),
            );
        }
        // Reject merging two real occurrences even when one would be hidden
        // by a skip, another move or a shorter horizon.
        if m.to != m.item.due
            && crate::budget::raw_items(c, account, target, target)?
                .iter()
                .any(|i| i.bill_id == m.item.bill_id && i.source == m.item.source)
        {
            return Err("That rule already falls on this date.".into());
        }
        right = forecast_history::with_move(
            c,
            account,
            &scope.as_of,
            &scope.through,
            scope.right_id,
            Some(m),
        )?;
    }
    let differences = right
        .days
        .iter()
        .zip(&left.days)
        .map(|(r, l)| {
            r.close_cents
                .checked_sub(l.close_cents)
                .ok_or("Difference overflow")
        })
        .collect::<std::result::Result<_, _>>()?;
    let result = Comparison {
        left: Side::new(left, inactive(c, account, scope.left_id, &scope)?)?,
        right: Side::new(right, inactive(c, account, scope.right_id, &scope)?)?,
        scope,
        choices: options,
        differences,
    };
    if serde_json::to_vec(&result)?.len() > 3 * 1024 * 1024 {
        return Err("Choose a shorter comparison period.".into());
    }
    Ok(result)
}
pub fn save(c: &Connection, account: i64, reviewed: Comparison, approve: bool) -> Result<i64> {
    if !approve {
        return Err("Review and approve the scenario move.".into());
    }
    let change = reviewed
        .scope
        .proposal
        .as_ref()
        .ok_or("No move was reviewed.")?;
    if compare(c, account, reviewed.scope.clone())? != reviewed {
        return Err("Forecast changed. Preview again.".into());
    }
    let it = &change.item;
    install(c)?;
    if c.execute(
        "UPDATE scenarios SET revision=revision+1 WHERE account_id=?1 AND id=?2 AND revision=?3",
        params![account, it.scenario_id, it.revision],
    )? != 1
    {
        return Err("Reopen the changed scenario.".into());
    }
    if change.to == it.due {
        c.execute("DELETE FROM scenario_moves WHERE scenario_id=?1 AND source=?2 AND bill_id=?3 AND due=?4 AND epoch=?5",
            params![it.scenario_id,it.source,it.bill_id,it.due,it.epoch])?;
    } else {
        c.execute(
            "INSERT INTO scenario_moves VALUES(?1,?2,?3,?4,?5,?6)
            ON CONFLICT(scenario_id,source,bill_id,due,epoch) DO UPDATE SET target=excluded.target",
            params![
                it.scenario_id,
                it.source,
                it.bill_id,
                it.due,
                change.to,
                it.epoch
            ],
        )?;
    }
    Ok(it.scenario_id)
}
pub fn create(c: &Connection, account: i64, name: &str, approve: bool) -> Result<i64> {
    require_cash(c, account)?;
    let name = name.trim();
    if !approve
        || name.is_empty()
        || name.eq_ignore_ascii_case("Baseline")
        || name.chars().count() > 80
    {
        return Err("Approve a distinct scenario name of 1 to 80 characters.".into());
    }
    if c.execute(
        "INSERT OR IGNORE INTO scenarios(account_id,name) VALUES(?1,?2)",
        params![account, name],
    )? != 1
    {
        return Err("This account already has a scenario with that name.".into());
    }
    Ok(c.last_insert_rowid())
}
