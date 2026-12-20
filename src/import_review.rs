//! File comparison evidence is read-only. Commit rechecks every proposal before the first write.
use crate::{Entry, Preview, Result, assistant, inbox, preview};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::{HashMap, HashSet};

#[derive(Debug, Deserialize, Serialize, PartialEq, Eq)]
pub struct Candidate {
    pub(crate) entry_id: i64,
    date: String,
    cents: i64,
    payee: String,
    memo: String,
    category: String,
    source: String,
    format: String,
    pub(crate) available: bool,
}
#[derive(Debug, Deserialize, Serialize, PartialEq, Eq)]
pub struct Comparison {
    reason: String,
    pub(crate) candidates: Vec<Candidate>,
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct FileInput {
    pub format: String,
    pub text: String,
    #[serde(default)]
    pub source_name: String,
    #[serde(default)]
    pub date_order: Option<String>,
    pub csv_mapping: Option<crate::csv_mapping::Mapping>,
}

pub fn inspect(c: &Connection, id: i64, input: FileInput) -> Result<Value> {
    if id <= 0 || crate::bank::mapped(c, id)? && matches!(input.format.as_str(), "ofx" | "qfx") {
        return Err("Choose an account, or use mapped bank review for a connected account.".into());
    }
    let account: String =
        c.query_row("SELECT name FROM accounts WHERE id=?1", [id], |r| r.get(0))?;
    let order = input.date_order.as_deref().unwrap_or("auto");
    let mut source = inbox::Source::new(&input.source_name, &input.format, &input.text)?;
    let entries = match crate::mapped_statement(c, &input.format, &input.text, order, input.csv_mapping.as_ref()) {
        Ok(entries) => entries,
        Err(e)
            if e.to_string() == "no bank statement transactions found"
                && source.coverage.is_some()
                && !input.text.contains("<STMTTRN")
                && (input.text.contains("<STMTRS>") || input.text.contains("<CCSTMTRS>"))
                && input.text.contains("</OFX>") =>
        {
            Vec::new()
        }
        Err(e) => return Err(e),
    };
    let rows = rows(c, id, &entries)?;
    source.coverage = crate::export_windows::checked(source.coverage, &rows);
    let coverage = crate::export_windows::status(c, id, source.coverage)?;
    let net = entries.iter().try_fold(0i64, |a, e| {
        a.checked_add(e.cents).ok_or("Statement overflow")
    })?;
    let closing = source.bank_cents;
    let opening = closing
        .map(|n| n.checked_sub(net).ok_or("Balance overflow"))
        .transpose()?;
    let convention = if input.format == "qif" {
        Some(crate::qif_date_order(&input.text, order)?)
    } else {
        None
    };
    Ok(
        json!({"account_id":id,"account":account,"currency":crate::currency::code(c)?,"source":source,"coverage":coverage,"revision":assistant::revision(c,id)?,
        "fingerprint":crate::matching::digest(&rows)?, "summary":crate::matching::summary(&rows),
        "category_review":crate::merchant::summary(&rows)?,"rows":rows,"net":net,"closing":closing,"inferred_opening":opening,"date_order":convention}),
    )
}

pub fn rows(c: &Connection, id: i64, entries: &[Entry]) -> Result<Vec<Preview>> {
    let mut rows = preview(c, id, entries)?;
    if !entries.iter().any(|e| e.kind == "unreviewed") {
        return Ok(rows);
    }
    let mut no_id = HashMap::new();
    let mut reserved = HashSet::new();
    for row in &rows {
        let e = &row.entry;
        if let Some(key) = &e.source_id {
            if matches!(row.status.as_str(), "duplicate" | "conflicting ID") {
                reserved.insert(key.clone());
            }
        } else {
            *no_id
                .entry((e.date.clone(), e.cents, e.payee.clone()))
                .or_insert(0usize) += 1;
        }
    }
    // Match on the book date and signed amount. Keep the pre-existing wider
    // receipt window, including when the receipt and bank names differ.
    let mut stmt = c.prepare(
        "SELECT e.id,e.date,e.cents,e.payee,e.memo,e.display_category,
        coalesce(s.source,'Register'),coalesce(s.format,'manual'),e.source_id
        FROM display_postings e
        LEFT JOIN statement_source_rows r ON r.entry_id=e.id
        LEFT JOIN statement_sources s ON s.batch_id=r.batch_id
        WHERE e.account_id=?1 AND e.cents=?2 AND (e.date=?3 OR
          (e.date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days')
            AND EXISTS(SELECT 1 FROM receipt_postings rp WHERE rp.entry_id=e.id)))
        ORDER BY e.date,e.id LIMIT 101",
    )?;
    let mut total = 0;
    for row in &mut rows {
        let e = &row.entry;
        if e.kind != "unreviewed" || !matches!(row.status.as_str(), "new" | "possible_duplicate") {
            continue;
        }
        let candidates = stmt
            .query_map(params![id, e.cents, e.date], |r| {
                let key: Option<String> = r.get(8)?;
                Ok(Candidate {
                    entry_id: r.get(0)?,
                    date: r.get(1)?,
                    cents: r.get(2)?,
                    payee: r.get(3)?,
                    memo: r.get(4)?,
                    category: r.get(5)?,
                    source: r.get(6)?,
                    format: r.get(7)?,
                    available: !key.is_some_and(|k| reserved.contains(&k)),
                })
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        total += candidates.len();
        if candidates.len() > 100 || total > 10000 {
            return Err("Too many candidates. Preview a shorter statement.".into());
        }
        let repeated =
            e.source_id.is_none() && no_id[&(e.date.clone(), e.cents, e.payee.clone())] > 1;
        if candidates.is_empty() && !repeated && row.status == "new" {
            continue;
        }
        let reason = if candidates.is_empty() {
            "Repeated in this file without a bank ID"
        } else if candidates.iter().any(|p| p.date != e.date) {
            "Same signed amount, including a receipt within 31 days"
        } else if candidates.iter().all(|p| p.payee != e.payee) {
            "Same date and signed amount, different payee"
        } else {
            "Same date and signed amount"
        };
        row.status = "possible_duplicate".into();
        crate::merchant::hold_if_blocked(row);
        row.comparison = Some(Comparison {
            reason: reason.into(),
            candidates,
        });
    }
    // Account setup previews are unbound until the user creates the account.
    if id > 0 {
        crate::matching::advise(c, id, &mut rows)?;
    }
    if serde_json::to_vec(&rows)?.len() > 7_000_000 {
        return Err("Preview too large. Choose a shorter statement.".into());
    }
    Ok(rows)
}

#[derive(Debug, Deserialize, Serialize)]
#[serde(tag = "decision", rename_all = "snake_case", deny_unknown_fields)]
pub enum Decision {
    Accept {
        index: usize,
        #[serde(default)]
        target: Option<usize>,
    },
    KeepNew {
        index: usize,
    },
    Exclude {
        index: usize,
        #[serde(default)]
        existing_id: Option<i64>,
    },
}
impl Decision {
    pub fn index(&self) -> usize {
        match *self {
            Self::Accept { index, .. } | Self::KeepNew { index } | Self::Exclude { index, .. } => {
                index
            }
        }
    }
}

pub fn validate(
    c: &Connection,
    id: i64,
    draft: &[Preview],
    selected: &[usize],
    decisions: &[Decision],
) -> Result<()> {
    let entries = draft.iter().map(|r| r.entry.clone()).collect::<Vec<_>>();
    if rows(c, id, &entries)? != draft {
        return Err("Register evidence changed. Reopen the statement.".into());
    }
    let mut addressed = HashSet::new();
    let mut used = HashSet::new();
    for d in decisions {
        let i = d.index();
        if !addressed.insert(i) {
            return Err("Choose only one decision per row.".into());
        }
        if let Decision::Accept { target, .. } = d {
            let row = draft.get(i).ok_or("Unknown review row.")?;
            if selected.binary_search(&i).is_err()
                || !matches!(row.status.as_str(), "new" | "possible_duplicate")
            {
                return Err("Accept a selected available item.".into());
            }
            if let Some(n) = target {
                let item = row
                    .advice
                    .as_ref()
                    .and_then(|a| a.choices.get(*n))
                    .ok_or("Use a current match.")?;
                if item.kind == "Manual" && !used.insert(item.key) {
                    return Err("Posting already used.".into());
                }
            } else if row.status != "new"
                || row.advice.as_ref().is_none_or(|a| !a.choices.is_empty())
            {
                return Err("Explicitly keep a separate posting or select a match.".into());
            }
            continue;
        }
        if draft.get(i).is_some_and(|r| r.status == "new") {
            match d {
                Decision::Exclude {
                    existing_id: None, ..
                } if selected.binary_search(&i).is_err() => continue,
                Decision::KeepNew { .. }
                    if selected.binary_search(&i).is_ok()
                        && draft[i]
                            .advice
                            .as_ref()
                            .is_some_and(|a| !a.choices.is_empty()) =>
                {
                    continue;
                }
                _ => return Err("Invalid decision for a new entry.".into()),
            }
        }
        let review = draft
            .get(i)
            .and_then(|r| r.comparison.as_ref())
            .ok_or("Choose a row awaiting comparison.")?;
        let post = selected.binary_search(&i).is_ok();
        match d {
            Decision::KeepNew { .. } if post => (),
            Decision::Exclude {
                existing_id: None, ..
            } if !post && review.candidates.is_empty() => (),
            Decision::Exclude {
                existing_id: Some(key),
                ..
            } if !post => {
                if !review
                    .candidates
                    .iter()
                    .any(|p| p.entry_id == *key && p.available)
                    || !used.insert(*key)
                {
                    return Err(
                        "Select a matching register entry that has not already been used.".into(),
                    );
                }
            }
            _ => return Err("The selection does not agree with the reviewed decisions.".into()),
        }
    }
    if selected.iter().any(|i| {
        draft.get(*i).is_some_and(|r| {
            r.status == "possible_duplicate"
                || r.advice
                    .as_ref()
                    .is_some_and(|a| a.choices.iter().any(|v| v.kind == "Manual"))
        }) && !addressed.contains(i)
    }) {
        return Err("Decide Keep as new for each selected possible duplicate.".into());
    }
    Ok(())
}

// Append only when an approved import actually posts. Historical v4 files
// and preview-only sessions need no schema change and no fabricated batch.
pub fn audit(c: &Connection, batch: i64, decisions: &[Decision]) -> Result<()> {
    if !decisions.is_empty() {
        c.execute_batch("CREATE TABLE IF NOT EXISTS statement_import_decisions(
            batch_id INTEGER PRIMARY KEY REFERENCES statement_sources(batch_id), choices TEXT NOT NULL)")?;
        c.execute(
            "INSERT INTO statement_import_decisions VALUES(?1,?2)",
            params![batch, serde_json::to_string(decisions)?],
        )?;
    }
    Ok(())
}
pub fn explain(c: &Connection, batch: i64, rows: &mut [Value]) -> Result<()> {
    use rusqlite::OptionalExtension;
    let installed:bool=c.query_row("SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='statement_import_decisions')",[],|r|r.get(0))?;
    if installed {
        let raw: Option<String> = c
            .query_row(
                "SELECT choices FROM statement_import_decisions WHERE batch_id=?1",
                [batch],
                |r| r.get(0),
            )
            .optional()?;
        if let Some(raw) = raw {
            for choice in serde_json::from_str::<Vec<Decision>>(&raw)? {
                let i = choice.index();
                if let Some(row) = rows.get_mut(i).filter(|r| r["ordinal"] == i) {
                    row["comparison_decision"] = json!(choice);
                }
            }
        }
    }
    Ok(())
}
