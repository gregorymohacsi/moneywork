//! One optional, explicitly mapped NZD account. The native adapter supplies
//! settled data only. No credential or raw provider response belongs here.
use crate::{
    Entry, Preview, Result, assistant, cents, date, entry, inbox, parse_statement, payees, preview,
};
use chrono::DateTime;
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};

#[derive(Deserialize)]
#[serde(tag = "source", rename_all = "snake_case", deny_unknown_fields)]
pub enum Statement {
    Akahu {
        account: String,
        connection: String,
        provider: String,
        currency: String,
        from: String,
        through: String,
        checked_at: String,
        balance_at: String,
        transactions_at: String,
        balance: String,
        items: Vec<Settled>,
    },
    Ofx {
        format: String,
        source_name: String,
        text: String,
    },
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Settled {
    transaction_id: String,
    date: String,
    amount: String,
    description: String,
}
#[derive(Deserialize)]
#[serde(tag = "decision", rename_all = "snake_case", deny_unknown_fields)]
pub enum Decision {
    Post {
        index: usize,
        category: Option<String>,
        #[serde(default)]
        confirm_separate: bool,
    },
    Link {
        index: usize,
        entry_id: i64,
    },
}
#[derive(Serialize)]
struct Candidate {
    entry_id: i64,
    date: String,
    payee: String,
    cents: i64,
    category: String,
    available: bool,
}
#[derive(Serialize)]
pub struct Review {
    account_id: i64,
    revision: i64,
    generation: i64,
    source: &'static str,
    evidence: Value,
    rows: Vec<Preview>,
    candidates: Vec<Vec<Candidate>>,
    net: i64,
    closing: Option<i64>,
    inferred_opening: Option<i64>,
    date_order: Option<String>,
}

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='asb_mapping')",
        [],
        |r| r.get(0),
    )?)
}
pub fn mapped(c: &Connection, id: i64) -> Result<bool> {
    Ok(installed(c)?
        && c.query_row(
            "SELECT EXISTS(SELECT 1 FROM asb_mapping WHERE account_id=?1)",
            [id],
            |r| r.get(0),
        )?)
}
pub fn status(c: &Connection, id: i64) -> Result<Value> {
    let eligible: bool = c.query_row(
        "SELECT currency='NZD' AND kind IN ('Everyday','Savings') FROM accounts WHERE id=?1",
        [id],
        |r| r.get(0),
    )?;
    if mapped(c, id)? {
        let (raw, version): (String, i64) = c.query_row(
            "SELECT evidence,generation FROM asb_mapping WHERE account_id=?1",
            [id],
            |r| Ok((r.get(0)?, r.get(1)?)),
        )?;
        return Ok(
            json!({"eligible":eligible,"mapping":serde_json::from_str::<Value>(&raw)?,"generation":version}),
        );
    }
    Ok(json!({"eligible":eligible&&!installed(c)?,"mapping":null,"generation":0}))
}
fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS asb_mapping(
        singleton INTEGER PRIMARY KEY CHECK(singleton=1),account_id INTEGER NOT NULL UNIQUE REFERENCES accounts(id),
        remote TEXT NOT NULL UNIQUE,evidence TEXT NOT NULL,generation INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS bank_links(
        account_id INTEGER NOT NULL REFERENCES asb_mapping(account_id),source TEXT NOT NULL,remote TEXT NOT NULL,
        external_id TEXT NOT NULL,entry_id INTEGER NOT NULL REFERENCES entries(id),
        original TEXT NOT NULL, PRIMARY KEY(account_id,source,remote,external_id),
        UNIQUE(account_id,source,entry_id));")?;
    Ok(())
}
fn valid_id(s: &str, prefix: &str) -> bool {
    s.len() <= 100
        && s.strip_prefix(prefix).is_some_and(|id| {
            !id.is_empty()
                && id
                    .bytes()
                    .all(|b| b.is_ascii_alphanumeric() || b == b'-' || b == b'_')
        })
}
fn statement_rows(s: &Statement, state: &Value) -> Result<(Vec<Entry>, inbox::Source, Value)> {
    let mapped = &state["mapping"];
    match s {
        Statement::Ofx {
            format,
            text,
            source_name,
        } => {
            if mapped.is_null() || !matches!(format.as_str(), "ofx" | "qfx") {
                return Err("Use regular statement import before mapping an ASB account.".into());
            }
            // Leave room for the exact reviewed rows and decisions on the 4 MiB stdin contract.
            if serde_json::to_vec(text)?.len() > 2_000_000 || source_name.len() > 512 {
                return Err("Shorten this OFX/QFX export for reviewed import.".into());
            }
            let src = inbox::Source::new(source_name, format, text)?;
            let evidence = serde_json::to_value(&src)?;
            Ok((parse_statement("NZD", format, text, "auto")?, src, evidence))
        }
        Statement::Akahu {
            account,
            connection,
            provider,
            currency,
            from,
            through,
            checked_at,
            balance_at,
            transactions_at,
            balance,
            items,
        } => {
            if !valid_id(account, "acc_")
                || !valid_id(connection, "conn_")
                || !matches!(provider.as_str(), "ASB" | "ASB Bank" | "ASB (Official)")
                || currency != "NZD"
                || (!mapped.is_null()
                    && (mapped["account"] != *account || mapped["connection"] != *connection))
            {
                return Err(
                    "Check the selected ASB account and NZD connection. Remapping is disabled."
                        .into(),
                );
            }
            let days = (date(through)? - date(from)?).num_days();
            if !(0..31).contains(&days) {
                return Err("Choose one to 31 NZ calendar dates.".into());
            }
            // Preserve the same UTC-only representation the native review can reopen.
            let checked = DateTime::parse_from_rfc3339(checked_at)?;
            if [checked_at, balance_at, transactions_at]
                .iter()
                .any(|t| !t.ends_with('Z'))
                || mapped["checked_at"].as_str().is_some_and(|old| {
                    DateTime::parse_from_rfc3339(old).is_ok_and(|prior| checked < prior)
                })
            {
                return Err("Check the UTC timestamps and retrieval order.".into());
            }
            for name in ["balance_at", "transactions_at"] {
                let stamp = DateTime::parse_from_rfc3339(if name == "balance_at" {
                    balance_at
                } else {
                    transactions_at
                })?;
                if stamp > checked
                    || mapped[name].as_str().is_some_and(|old| {
                        DateTime::parse_from_rfc3339(old).is_ok_and(|t| t > stamp)
                    })
                {
                    return Err(
                        "ASB data timestamps are inconsistent or older than the prior import."
                            .into(),
                    );
                }
            }
            let mut entries = Vec::new();
            for e in items {
                date(&e.date)?;
                if !valid_id(&e.transaction_id, "trans_")
                    || e.date < *from
                    || e.date > *through
                    || e.description.trim().is_empty()
                    || e.description.len() > 512
                {
                    return Err(
                        "Invalid settled transaction or date outside the requested window.".into(),
                    );
                }
                entries.push(Entry {
                    date: e.date.clone(),
                    payee: e.description.trim().into(),
                    cents: cents(&e.amount)?,
                    bank_type: None,
                    source_id: Some(e.transaction_id.clone()),
                    category: "Uncategorised".into(),
                    memo: String::new(),
                    kind: "unreviewed".into(),
                });
            }
            // A cached current balance may be intraday. Never promote it to a
            // statement closing, overwrite cash or infer a reconciled period.
            let evidence = json!({"account":account,"connection":connection,"provider":provider,"currency":currency,
                "from":from,"through":through,"checked_at":checked_at,"balance_at":balance_at,
                "transactions_at":transactions_at,"balance_cents":cents(balance)?});
            Ok((
                entries,
                inbox::Source::new("ASB via Akahu", "akahu", "")?,
                evidence,
            ))
        }
    }
}

fn review(c: &Connection, id: i64, s: &Statement) -> Result<(Review, inbox::Source)> {
    let state = status(c, id)?;
    if state["eligible"] != true {
        return Err("Use one explicitly selected NZD everyday or savings account.".into());
    }
    let (entries, src, evidence) = statement_rows(s, &state)?;
    if entries.len() > 1000 {
        return Err("Review at most 1,000 entries at a time.".into());
    }
    let akahu = matches!(s, Statement::Akahu { .. });
    let source = if akahu { "akahu" } else { "ofx" };
    let remote = if akahu {
        evidence["account"].as_str().unwrap()
    } else {
        ""
    };
    let mut seen = HashSet::new();
    let mut counts = HashMap::new();
    let mut net = 0_i64;
    for e in &entries {
        let key = e
            .source_id
            .as_deref()
            .ok_or("This mapped account needs OFX/QFX with stable FITIDs.")?;
        if key.trim().is_empty() || key.len() > 256 || !seen.insert(key) {
            return Err(
                "Missing or repeated source ID. Check the file or retry the entire refresh.".into(),
            );
        }
        *counts.entry((&e.date, e.cents)).or_insert(0) += 1;
        net = net.checked_add(e.cents).ok_or("Statement overflow")?;
    }
    // Legacy entries.source_id holds file IDs. Akahu IDs live in their own
    // namespace even if their text is identical to an existing FITID.
    let mut pending = entries.clone();
    if akahu {
        for e in &mut pending {
            e.source_id = None;
        }
    }
    let mut rows = preview(c, id, &pending)?;
    let linked = installed(c)?;
    let mut candidates = Vec::new();
    let claim = if linked {
        "EXISTS(SELECT 1 FROM bank_links l WHERE l.account_id=e.account_id AND l.source=?4 AND l.entry_id=e.id)"
    } else {
        "0"
    };
    let mut possible=c.prepare(&format!("SELECT id,date,payee,cents,category,NOT ({claim} OR (?4='ofx' AND source_id IS NOT NULL))
        FROM entries e WHERE account_id=?1 AND cents=?2 AND date BETWEEN date(?3,'-7 days') AND date(?3,'+7 days')
        ORDER BY date,id LIMIT 101"))?;
    for (row, e) in rows.iter_mut().zip(&entries) {
        row.entry.source_id = e.source_id.clone();
        let prior: Option<String> = if linked {
            c.query_row("SELECT original FROM bank_links WHERE account_id=?1 AND source=?2 AND remote=?3 AND external_id=?4",
            params![id,source,remote,e.source_id],|r|r.get(0)).optional()?
        } else {
            None
        };
        let mut options = Vec::new();
        if let Some(prior) = prior {
            let mut original: Entry = serde_json::from_str(&prior)?;
            // Bank identity predates the optional OFX transaction-type hint.
            original.bank_type = e.bank_type.clone();
            row.status = if original == *e {
                "duplicate"
            } else {
                "conflicting ID"
            }
            .into();
        } else if matches!(row.status.as_str(), "new" | "possible_duplicate") {
            options = possible
                .query_map(params![id, e.cents, e.date, source], |r| {
                    Ok(Candidate {
                        entry_id: r.get(0)?,
                        date: r.get(1)?,
                        payee: r.get(2)?,
                        cents: r.get(3)?,
                        category: r.get(4)?,
                        available: r.get(5)?,
                    })
                })?
                .collect::<rusqlite::Result<Vec<_>>>()?;
            if options.len() > 100 {
                return Err("Too many matching amounts. Review this account manually.".into());
            }
            if !options.is_empty() || counts[&(&e.date, e.cents)] > 1 {
                row.status = "possible_duplicate".into();
            }
        }
        crate::merchant::hold_if_blocked(row);
        candidates.push(options);
    }
    let closing = src.bank_cents;
    let inferred_opening = closing
        .map(|n| n.checked_sub(net).ok_or("Balance overflow"))
        .transpose()?;
    let result = Review {
        account_id: id,
        revision: assistant::revision(c, id)?,
        generation: state["generation"].as_i64().unwrap(),
        source,
        evidence,
        rows,
        candidates,
        net,
        closing,
        inferred_opening,
        date_order: None,
    };
    if serde_json::to_vec(&result)?.len() > 1_500_000 {
        return Err("Review too large. Shorten the period.".into());
    }
    Ok((result, src))
}
pub fn inspect(c: &Connection, id: i64, s: &Statement) -> Result<Review> {
    Ok(review(c, id, s)?.0)
}

pub fn commit(
    c: &Connection,
    id: i64,
    s: &Statement,
    expected: Value,
    choices: Vec<Decision>,
    approve: bool,
) -> Result<Value> {
    if !approve || choices.is_empty() || c.is_autocommit() {
        return Err("Choose rows and explicitly approve the reviewed import.".into());
    }
    let (r, src) = review(c, id, s)?;
    if serde_json::to_value(&r)? != expected {
        return Err("Review changed or already applied. Preview again.".into());
    }
    install(c)?;
    let remote = if r.source == "akahu" {
        let account = r.evidence["account"].as_str().unwrap();
        c.execute(
            "INSERT INTO asb_mapping VALUES(1,?1,?2,?3,1) ON CONFLICT(singleton) DO UPDATE SET
            evidence=excluded.evidence,generation=generation+1",
            params![id, account, serde_json::to_string(&r.evidence)?],
        )?;
        account
    } else {
        c.execute(
            "UPDATE asb_mapping SET generation=generation+1 WHERE account_id=?1",
            [id],
        )?;
        ""
    };
    let mut indices = HashSet::new();
    let mut used = HashSet::new();
    let mut posted = Vec::new();
    let mut links = Vec::new();
    for choice in choices {
        let index = match &choice {
            Decision::Link { index, .. } | Decision::Post { index, .. } => *index,
        };
        let row = r.rows.get(index).ok_or("Unknown selected row.")?;
        if !indices.insert(index) || !matches!(row.status.as_str(), "new" | "possible_duplicate") {
            return Err("Repeated, conflicting or unavailable import row.".into());
        }
        let target = match choice {
            Decision::Link { entry_id, .. } => {
                if !used.insert(entry_id)
                    || !r.candidates[index]
                        .iter()
                        .any(|p| p.entry_id == entry_id && p.available)
                {
                    return Err("Use each available posting once. Check the selected match.".into());
                }
                links.push(entry_id);
                entry_id
            }
            Decision::Post {
                category,
                confirm_separate,
                ..
            } => {
                if row.status == "possible_duplicate" && !confirm_separate {
                    return Err("Explicitly confirm a separate transaction.".into());
                }
                let mut posting = payees::reviewed(&row.entry, category.as_deref())?;
                if r.source == "akahu" {
                    posting.source_id = None;
                }
                let saved = entry(c, id, &posting)?;
                posted.push((index, saved));
                saved
            }
        };
        c.execute(
            "INSERT INTO bank_links VALUES(?1,?2,?3,?4,?5,?6)",
            params![
                id,
                r.source,
                remote,
                row.entry.source_id,
                target,
                serde_json::to_string(&row.entry)?
            ],
        )?;
    }
    inbox::record(c, id, &src, &r.rows, &posted)?;
    Ok(json!({"entry_ids":posted.iter().map(|p|p.1).collect::<Vec<_>>(),"linked_ids":links}))
}
