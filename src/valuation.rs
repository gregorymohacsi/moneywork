//! Manual closing values. These are observations, never postings or returns.
use crate::{Result, assistant, cents, date};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug, Clone)]
#[serde(deny_unknown_fields)]
pub struct Input {
    pub(crate) as_of: String,
    pub(crate) source: String,
    total: String,
    wallet_elsewhere: Option<String>,
}

#[derive(Serialize, Deserialize, PartialEq, Eq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Review {
    input: Input,
    account_id: i64,
    account_name: String,
    kind: String,
    currency: String,
    as_of: String,
    source: String,
    total_cents: i64,
    wallet_elsewhere_cents: i64,
    value_cents: i64,
    register_cents: i64,
    previous_worth_cents: Option<i64>,
    supersedes: Option<i64>,
    latest_revision: i64,
    register_revision: i64,
}

#[derive(Serialize)]
pub struct Snapshot {
    id: i64,
    as_of: String,
    source: String,
    total_cents: i64,
    wallet_elsewhere_cents: i64,
    value_cents: i64,
    saved_utc: String,
    supersedes: Option<i64>,
    superseded: bool,
}

#[derive(Serialize)]
pub struct Basis {
    pub state: &'static str,
    pub worth_cents: Option<i64>,
    pub age_days: Option<i64>,
    pub later_postings_cents: Option<i64>,
    pub snapshot: Option<Snapshot>,
}

#[derive(Serialize)]
pub struct History {
    account_id: i64,
    account_name: String,
    kind: String,
    currency: &'static str,
    through: String,
    register_cents: i64,
    basis: Basis,
    history: Vec<Snapshot>,
    truncated: bool,
}

pub fn eligible(kind: &str) -> bool {
    matches!(kind, "Investment" | "Savings" | "Property")
}

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='account_values')",
        [],
        |r| r.get(0),
    )?)
}

fn register(c: &Connection, id: i64, through: &str) -> Result<(String, String, i64)> {
    date(through)?;
    let (name,kind,opening,movement):(String,String,i64,i64)=c.query_row(
        "SELECT name,kind,opening_cents,(SELECT coalesce(sum(cents),0) FROM entries WHERE account_id=?1 AND date<=?2)
        FROM accounts WHERE id=?1 AND opening_date<=?2",params![id,through],
        |r| Ok((r.get(0)?,r.get(1)?,r.get(2)?,r.get(3)?))).optional()?
        .ok_or("Choose a date on or after the account opened.")?;
    if id <= 0 || !eligible(&kind) {
        return Err("Choose an Investment, Property or Savings register.".into());
    }
    Ok((
        name,
        kind,
        opening.checked_add(movement).ok_or("Register overflow.")?,
    ))
}

fn snapshots(c: &Connection, id: i64, through: &str, limit: i64) -> Result<Vec<Snapshot>> {
    if !installed(c)? {
        return Ok(Vec::new());
    }
    let mut q=c.prepare(
        "SELECT v.id,v.as_of,v.source,v.total,v.wallet_elsewhere,v.saved_utc,v.supersedes,
         EXISTS(SELECT 1 FROM account_values n WHERE n.account_id=v.account_id AND n.as_of=v.as_of AND n.id>v.id)
         FROM account_values v WHERE v.account_id=?1 AND v.as_of<=?2 ORDER BY v.as_of DESC,v.id DESC LIMIT ?3")?;
    let rows = q.query_map(params![id, through, limit], |r| {
        let total: i64 = r.get(3)?;
        let wallet: i64 = r.get(4)?;
        Ok(Snapshot {
            id: r.get(0)?,
            as_of: r.get(1)?,
            source: r.get(2)?,
            total_cents: total,
            wallet_elsewhere_cents: wallet,
            value_cents: total - wallet,
            saved_utc: r.get(5)?,
            supersedes: r.get(6)?,
            superseded: r.get(7)?,
        })
    })?;
    Ok(rows.collect::<rusqlite::Result<Vec<_>>>()?)
}

// The closing observation covers all entries on its date. Only movements
// strictly after that date carry into a later household position.
pub fn basis(c: &Connection, id: i64, kind: &str, through: &str, posted: i64) -> Result<Basis> {
    let snapshot = snapshots(c, id, through, 1)?.pop();
    let Some(ref s) = snapshot else {
        let missing = kind == "Investment" || (kind == "Property" && posted == 0);
        return Ok(Basis {
            state: if missing { "missing" } else { "register" },
            worth_cents: (!missing).then_some(posted),
            age_days: None,
            later_postings_cents: None,
            snapshot: None,
        });
    };
    let age = (date(through)? - date(&s.as_of)?).num_days();
    let movement: i64 = c.query_row(
        "SELECT COALESCE(SUM(cents),0) FROM entries WHERE account_id=?1 AND date>?2 AND date<=?3",
        params![id, s.as_of, through],
        |r| r.get(0),
    )?;
    let worth = s
        .value_cents
        .checked_add(movement)
        .ok_or("Carried value overflow.")?;
    let state = if worth < 0 {
        "check"
    } else if age > 31 {
        "stale"
    } else if age > 0 {
        "carried"
    } else {
        "dated"
    };
    Ok(Basis {
        state,
        worth_cents: Some(worth),
        age_days: Some(age),
        later_postings_cents: Some(movement),
        snapshot,
    })
}

pub fn history(c: &Connection, id: i64, through: String) -> Result<History> {
    let (account_name, kind, register_cents) = register(c, id, &through)?;
    let basis = basis(c, id, &kind, &through, register_cents)?;
    let mut history = snapshots(c, id, &through, 121)?;
    let truncated = history.len() > 120;
    history.truncate(120);
    Ok(History {
        account_id: id,
        account_name,
        kind,
        currency: crate::currency::code(c)?,
        through,
        register_cents,
        basis,
        history,
        truncated,
    })
}

pub(crate) fn amounts(kind: &str, input: &Input) -> Result<(i64, i64)> {
    let source = input.source.trim();
    if source.is_empty() || source.chars().count() > 80 || source.chars().any(char::is_control) {
        return Err("Give the source a short label of 1 to 80 characters.".into());
    }
    let total = cents(&input.total).map_err(|_| "Enter the full closing value in the file currency.")?;
    let wallet=match (kind,input.wallet_elsewhere.as_deref()){
        ("Investment",Some(value))=>cents(value).map_err(|_|"Enter the wallet amount counted elsewhere, or zero.")?,
        ("Savings"|"Property",None)=>0,
        _=>return Err("Only an investment requires the wallet amount already counted in another account. Enter zero for none.".into()),
    };
    if total < 0 || !(0..=total).contains(&wallet) {
        return Err(
            "Enter a nonnegative closing value. Wallet cash elsewhere cannot exceed it.".into(),
        );
    }
    Ok((total, wallet))
}

pub fn preview(c: &Connection, id: i64, input: Input) -> Result<Review> {
    let (account_name, kind, register_cents) = register(c, id, &input.as_of)?;
    let (total, wallet) = amounts(&kind, &input)?;
    let source = input.source.trim().to_owned();
    let prior = basis(c, id, &kind, &input.as_of, register_cents)?;
    let supersedes = prior
        .snapshot
        .as_ref()
        .filter(|s| s.as_of == input.as_of)
        .map(|s| s.id);
    if let Some(s) = &prior.snapshot {
        if supersedes.is_some()
            && s.total_cents == total
            && s.wallet_elsewhere_cents == wallet
            && s.source == source
        {
            return Err("That value and source are already recorded for this date.".into());
        }
    }
    let latest_revision = if installed(c)? {
        c.query_row(
            "SELECT COALESCE(MAX(id),0) FROM account_values WHERE account_id=?1",
            [id],
            |r| r.get(0),
        )?
    } else {
        0
    };
    Ok(Review {
        account_id: id,
        account_name,
        kind,
        currency: crate::currency::code(c)?.into(),
        as_of: input.as_of.clone(),
        source,
        total_cents: total,
        wallet_elsewhere_cents: wallet,
        value_cents: total - wallet,
        register_cents,
        previous_worth_cents: prior.worth_cents,
        supersedes,
        latest_revision,
        register_revision: assistant::revision(c, id)?,
        input,
    })
}

// Called only under the assistant transaction. An exact retry returns the
// original row even after another correction, without changing the latest row.
pub fn save(c: &Connection, id: i64, reviewed: Review, approve: bool) -> Result<i64> {
    if !approve || id != reviewed.account_id {
        return Err("Approve the reviewed value for this account.".into());
    }
    let receipt = serde_json::to_string(&reviewed)?;
    if installed(c)? {
        if let Some(prior) = c
            .query_row(
                "SELECT id FROM account_values WHERE account_id=?1 AND receipt=?2",
                params![id, receipt],
                |r| r.get(0),
            )
            .optional()?
        {
            return Ok(prior);
        }
    }
    let now = preview(c, id, reviewed.input.clone())?;
    if reviewed != now {
        return Err("The register or valuation changed. Preview again.".into());
    }
    c.execute_batch("CREATE TABLE IF NOT EXISTS account_values(
        id INTEGER PRIMARY KEY AUTOINCREMENT,account_id INTEGER NOT NULL REFERENCES accounts(id),
        as_of TEXT NOT NULL, source TEXT NOT NULL, total INTEGER NOT NULL CHECK(total>=0),
        wallet_elsewhere INTEGER NOT NULL CHECK(wallet_elsewhere BETWEEN 0 AND total),
        saved_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,supersedes INTEGER UNIQUE REFERENCES account_values(id),
        receipt TEXT NOT NULL UNIQUE);
        CREATE INDEX IF NOT EXISTS account_value_dates ON account_values(account_id,as_of,id);")?;
    c.execute("INSERT INTO account_values(account_id,as_of,source,total,wallet_elsewhere,supersedes,receipt)
        VALUES(?1,?2,?3,?4,?5,?6,?7)",params![id,now.as_of,now.source,now.total_cents,now.wallet_elsewhere_cents,now.supersedes,receipt])?;
    Ok(c.last_insert_rowid())
}
