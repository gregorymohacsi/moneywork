//! Deterministic statement proposals. No writes until the existing import
//! token, bank identity, selection and complete candidate set are rechecked.
use crate::{
    Entry, Preview, Result, bill_review, date,
    merchant::words,
    rules::{self, Change},
};
use chrono::Days;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::{BTreeMap, HashMap};

#[derive(Clone, Debug, Serialize, Deserialize, PartialEq, Eq)]
pub struct Choice {
    #[serde(default, skip_serializing_if = "Option::is_none")]
    occurrence: Option<Box<Choice>>,
    pub kind: String,
    pub key: i64,
    source: String,
    date: String,
    payee: String,
    cents: i64,
    category: String,
    memo: String,
    confidence: u8,
    reason: String,
    variance: i64,
}
#[derive(Debug, Serialize, Deserialize, PartialEq, Eq)]
pub struct Advice {
    pub choices: Vec<Choice>,
    change: Change,
    group: String,
    confidence: u8,
    reason: String,
    exception: bool,
    duplicate: bool,
    auto_category: bool,
    days: u32,
    limit: i64,
}
pub fn digest<T: Serialize + ?Sized>(value: &T) -> Result<String> {
    use sha2::{Digest, Sha256};
    Ok(format!("{:x}", Sha256::digest(serde_json::to_vec(value)?)))
}
fn similar(a: &str, b: &str) -> bool {
    let a = words(a);
    let b = words(b);
    if a.is_empty() || b.is_empty() {
        return false;
    }
    a == b
        || a.len().min(b.len()) >= 4
            && (format!(" {a} ").contains(&format!(" {b} "))
                || format!(" {b} ").contains(&format!(" {a} ")))
}
fn transfer_hint(e: &Entry) -> bool {
    let s = words(&format!(
        "{} {} {} {}",
        e.payee,
        e.memo,
        e.category,
        e.bank_type.as_deref().unwrap_or("")
    ));
    s.split_whitespace().any(|w| {
        matches!(
            w,
            "transfer" | "repayment" | "xfer" | "trf" | "tfr" | "fundstransfer"
        )
    }) || [
        "card payment",
        "visa payment",
        "mastercard payment",
        "payment received",
    ]
    .iter()
    .any(|p| s.contains(p))
}
fn evidence(amount: i64, other: i64, gap: i64, name: bool) -> Result<(i64, u8, String)> {
    let diff = amount.checked_sub(other).ok_or("Variance exceeds range.")?;
    let score = if name {
        if diff == 0 && gap == 0 {
            99
        } else if diff == 0 {
            95
        } else {
            87
        }
    } else if diff == 0 && gap == 0 {
        72
    } else {
        58
    };
    let detail = if diff == 0 {
        "exact amount".into()
    } else {
        format!(
            "variance {}NZ\u{24}{}.{:02}",
            if diff > 0 { "+" } else { "-" },
            diff.unsigned_abs() / 100,
            diff.unsigned_abs() % 100
        )
    };
    Ok((
        diff,
        score,
        format!(
            "{} · {} · {} day(s) apart",
            if name { "Payee agrees" } else { "Check payee" },
            detail,
            gap.abs()
        ),
    ))
}
impl Choice {
    fn identity(&self) -> (String, i64, String) {
        if self.kind == "Scheduled" {
            (self.source.clone(), self.key, self.date.clone())
        } else {
            ("entry".into(), self.key, String::new())
        }
    }
}
pub fn advise(c: &Connection, id: i64, rows: &mut [Preview]) -> Result<()> {
    let settings = rules::settings(c, id)?;
    let limit = crate::cents(&settings.amount)?;
    let days = Days::new(u64::from(settings.days));
    let entries: Vec<_> = rows.iter().map(|r| r.entry.clone()).collect();
    let book = rules::Book::load(c, id, &entries)?;
    let prior_transfers = crate::transfer_review::history(c,id)?;
    let mut months = BTreeMap::new();
    let protected = if rules::installed(c)? {
        "AND NOT EXISTS(SELECT 1 FROM bank_clearance WHERE entry_id=e.id)"
    } else {
        ""
    };
    let mut candidates=c.prepare(&format!("SELECT e.id,e.account_id,e.date,e.payee,e.cents,e.display_category,e.memo,a.name,a.kind,e.kind,
        e.transfer_ref IS NOT NULL,EXISTS(SELECT 1 FROM entry_splits s WHERE s.entry_id=e.id),
        EXISTS(SELECT 1 FROM bill_review b WHERE b.entry_id=e.id)
        FROM display_postings e JOIN accounts a ON a.id=e.account_id
        WHERE e.date BETWEEN ?2 AND ?3 AND e.kind!='loan_payment' AND (
        (e.account_id=?1 AND e.cents BETWEEN ?4 AND ?5 AND e.source_id IS NULL AND e.kind!='unreviewed'
          AND NOT EXISTS(SELECT 1 FROM statement_source_rows r WHERE r.entry_id=e.id)
          AND NOT EXISTS(SELECT 1 FROM cleared cl WHERE cl.entry_id=e.id) {protected})
        OR (e.account_id<>?1 AND e.cents=?6 AND e.transfer_ref IS NULL AND (e.kind!='transfer'
            OR (e.category='Transfer / Credit card payment' AND (SELECT kind FROM accounts WHERE id=?1)='Credit card')
            OR (e.category='Transfer / Savings' AND (SELECT kind FROM accounts WHERE id=?1) IN ('Savings','Everyday','Cash')))
          AND a.kind IN ('Everyday','Savings','Credit card','Revolving credit','Cash')))
        ORDER BY e.date,e.id"))?;
    let own_kind: String =
        c.query_row("SELECT kind FROM accounts WHERE id=?1", [id], |r| r.get(0))?;
    let mut uses = HashMap::new();
    let mut count = 0;
    for row in rows.iter_mut() {
        if !matches!(row.status.as_str(), "new" | "possible_duplicate") {
            continue;
        }
        let e = &row.entry;
        let day = date(&e.date)?;
        let low = day.checked_sub_days(days).ok_or("Invalid window.")?;
        let high = day.checked_add_days(days).ok_or("Invalid window.")?;
        let mut change = book.evaluate(e)?;
        if change.rule.is_empty() {
            change.category = row.suggestion.clone().unwrap_or_default();
            change.payee = row
                .proposal
                .as_ref()
                .and_then(|v| v.merchant.clone())
                .unwrap_or_default();
        } else if let Some(old) = crate::payees::suggest(c, id, e)?
            && (!change.parts.is_empty() || !change.category.is_empty() && *old != change.category)
        {
            change.conflict =
                format!("Saved payee suggests {old}. Confirm the higher priority rule.");
        }
        let mut choices = Vec::new();
        let mut ordinary = Vec::new();
        let prior = prior_transfers.get(&(e.payee.clone(),e.memo.clone()))
            .filter(|(_,day)| e.cents<0 && e.date>*day && e.category=="Uncategorised" &&
                change.rule.is_empty() && change.category.is_empty() && change.parts.is_empty());
        let hinted = transfer_hint(e) || change.transfer || prior.is_some();
        let mut rs = candidates.query(params![
            id,
            low.to_string(),
            high.to_string(),
            e.cents.saturating_sub(limit),
            e.cents.saturating_add(limit),
            e.cents.checked_neg()
        ])?;
        while let Some(r) = rs.next()? {
            let key = r.get(0)?;
            let own = r.get::<_, i64>(1)? == id;
            let posting: String = r.get(2)?;
            let payee: String = r.get(3)?;
            let n: i64 = r.get(4)?;
            let account: String = r.get(7)?;
            let kind: String = r.get(8)?;
            let paired: bool = r.get(10)?;
            let split: bool = r.get(11)?;
            let linked: bool = r.get(12)?;
            let gap = (date(&posting)? - day).num_days();
            let (kind, variance, confidence, reason) = if own {
                let name = similar(&e.payee, &payee) || similar(&change.payee, &payee);
                if n.signum() != e.cents.signum()
                    || (!name && n != e.cents)
                    || (paired || split || linked) && n != e.cents
                    || (gap != 0 && !name && !paired)
                {
                    continue;
                }
                if !linked && !paired && name {
                    ordinary.push(key);
                }
                let (diff, score, why) = evidence(e.cents, n, gap, name)?;
                (
                    "Manual",
                    diff,
                    score,
                    format!("{why}. Use bank date and amount. Keep register details."),
                )
            } else {
                if split || linked || e.cents == 0 {
                    continue;
                }
                let card =
                    (own_kind == "Credit card" && e.cents > 0) || (kind == "Credit card" && n > 0);
                let hint = hinted || r.get::<_,String>(9)?=="transfer"
                    || words(&payee).contains("transfer")
                    || words(&payee).contains("repayment");
                if !hint && !card {
                    continue;
                }
                if matches!(
                    r.get::<_, String>(9)?.as_str(),
                    "loan_principal" | "loan_payment"
                ) {
                    continue;
                }
                (
                    if card { "Card repayment" } else { "Transfer" },
                    0,
                    if hint { 96 } else { 62 },
                    format!(
                        "Equal and opposite in {account} · {} day(s) apart. Exclude both from spending.",
                        gap.abs()
                    ),
                )
            };
            choices.push(Choice {
                occurrence: None,
                kind: kind.into(),
                key,
                source: account,
                date: posting,
                payee,
                cents: n,
                category: r.get(5)?,
                memo: r.get(6)?,
                confidence,
                reason,
                variance,
            });
        }
        // Cache occurrences per calendar month. No expansion across gaps in long exports.
        let month = &e.date[..7];
        if !months.contains_key(month) {
            let from = date(&format!("{month}-01"))?
                .checked_sub_days(days)
                .ok_or("Window underflow")?;
            let to = from
                .checked_add_days(Days::new(31 + 2 * u64::from(settings.days)))
                .ok_or("Window overflow")?;
            months.insert(
                month.to_string(),
                bill_review::occurrences(c, id, from, to)?,
            );
        }
        for item in &months[month] {
            if item["status"] != "Unreviewed" {
                continue;
            }
            let due = item["date"].as_str().ok_or("Missing occurrence date.")?;
            let n = item["cents"].as_i64().ok_or("Missing amount.")?;
            let payee = item["name"].as_str().ok_or("Missing bill name.")?;
            let gap = (date(due)? - day).num_days();
            if n.signum() != e.cents.signum()
                || gap.unsigned_abs() > u64::from(settings.days)
                || n.abs_diff(e.cents) > limit as u64
            {
                continue;
            }
            let named = !change.recurring.is_empty();
            if named && (!similar(&change.recurring, payee) || item["source"] != "recurring") {
                continue;
            }
            let name = named
                || similar(payee, &e.payee)
                || similar(payee, &change.payee)
                || similar(payee, &e.memo);
            if !name && (n != e.cents || hinted) {
                continue;
            }
            let (variance, confidence, reason) = evidence(e.cents, n, gap, name)?;
            choices.push(Choice {
                occurrence: None,
                kind: "Scheduled".into(),
                key: item["bill_id"].as_i64().unwrap(),
                source: item["source"].as_str().unwrap().into(),
                date: due.into(),
                payee: payee.into(),
                cents: n,
                category: item["category"].as_str().unwrap().into(),
                memo: String::new(),
                confidence,
                reason,
                variance,
            });
        }
        // A manually recorded bill can be evidence for both a statement line
        // and a forecast. Never create a second payment to retire the forecast.
        if let [key] = ordinary.as_slice() {
            let due: Vec<_> = choices
                .iter()
                .filter(|v| v.kind == "Scheduled" && v.confidence >= 80)
                .cloned()
                .collect();
            if let [bill] = due.as_slice()
                && let Some(manual) = choices
                    .iter_mut()
                    .find(|v| v.kind == "Manual" && v.key == *key)
            {
                manual.reason = format!(
                    "Use register #{} and replace {} due {}. Retain notes and allocations.",
                    key, bill.payee, bill.date
                );
                manual.occurrence = Some(Box::new(bill.clone()));
            }
        }
        choices.sort_by_key(|v| (std::cmp::Reverse(v.confidence), v.identity()));
        count += choices.len();
        if choices.len() > 100 || count > 10000 {
            return Err("Too many suggestions. Narrow the period or tolerances.".into());
        }
        for v in &choices {
            *uses.entry(v.identity()).or_insert(0usize) += 1;
        }
        let duplicate = row.status == "possible_duplicate";
        let auto_category = !change.category.is_empty() || !change.parts.is_empty();
        let (group, confidence, mut reason) = if let Some(t) = choices.first() {
            (
                match t.kind.as_str() {
                    "Transfer" | "Card repayment" => "Transfers",
                    _ => "Matched",
                },
                t.confidence,
                t.reason.clone(),
            )
        } else if duplicate {
            (
                "Duplicates",
                0,
                "Compare the original rows before keeping or excluding.".into(),
            )
        } else if prior.is_some() {
            ("Transfers", 0, String::new())
        } else if auto_category || !change.rule.is_empty() {
            (
                "Categorised",
                if change.rule.is_empty() { 85 } else { 96 },
                if change.rule.is_empty() {
                    "Local merchant or saved payee suggestion.".into()
                } else {
                    format!("Rule • {}", change.rule)
                },
            )
        } else {
            (
                "Unmatched",
                0,
                "No reliable match. Check the payee and category.".into(),
            )
        };
        let missing = (hinted
            && !choices
                .iter()
                .any(|v| v.kind == "Transfer" || v.kind == "Card repayment" || v.kind == "Manual"))
            || (!change.recurring.is_empty() && !choices.iter().any(|v| v.kind == "Scheduled"));
        if missing {
            reason = "No eligible opposite posting or named occurrence in range.".into();
        }
        if !duplicate && choices.is_empty() && let Some((purpose,_))=prior {
            reason=format!("Previously {purpose}. No linked credit. Review with Match transfer after import.");
        }
        if change.flag {
            reason = format!("Flagged for review. {reason}")
        }
        if !change.conflict.is_empty() {
            reason = change.conflict.clone();
        }
        let exception = duplicate
            || change.flag
            || !change.conflict.is_empty()
            || missing
            || choices.len() > 1
            || confidence < 80;
        row.advice = Some(Advice {
            choices,
            change,
            group: group.into(),
            confidence,
            reason,
            exception,
            duplicate,
            auto_category,
            days: settings.days,
            limit,
        });
    }
    for row in rows {
        if let Some(a) = &mut row.advice
            && a.choices.iter().any(|v| uses[&v.identity()] > 1)
        {
            a.exception = true;
            a.reason = "Another row also fits this match. Choose one posting only.".into();
        }
    }
    Ok(())
}

pub fn summary(rows: &[Preview]) -> Value {
    let mut summary = BTreeMap::new();
    for r in rows {
        let a = r.advice.as_ref();
        for (group, include) in [
            (
                "Matched",
                a.is_some_and(|v| {
                    v.choices
                        .iter()
                        .any(|m| m.kind == "Manual" || m.kind == "Scheduled")
                }),
            ),
            (
                "Transfers",
                a.is_some_and(|v| {
                    v.group=="Transfers" || v.choices
                        .iter()
                        .any(|m| m.kind == "Transfer" || m.kind == "Card repayment")
                }),
            ),
            ("Categorised", a.is_some_and(|v| v.auto_category)),
            (
                "Duplicates",
                r.status == "duplicate"
                    || r.status.contains("ID")
                    || r.status == "possible_duplicate",
            ),
            ("Unmatched", a.is_some_and(|v| v.group == "Unmatched")),
            (
                "Exceptions",
                a.map_or(r.status != "duplicate", |v| v.exception),
            ),
        ] {
            if include {
                *summary.entry(group).or_insert(0) += 1;
            }
        }
    }
    json!(summary)
}
pub fn accept(
    c: &Connection,
    id: i64,
    row: &Preview,
    target: Option<usize>,
    category: Option<&str>,
) -> Result<i64> {
    let a = row.advice.as_ref().ok_or("No current proposal.")?;
    let e = &row.entry;
    let choice = target
        .map(|i| a.choices.get(i).ok_or("Select a current suggestion."))
        .transpose()?;
    let mut change = a.change.clone();
    let mut prior = Value::Null;
    let label = choice
        .map(|v| v.kind.as_str())
        .unwrap_or(if change.rule.is_empty() {
            "Reviewed"
        } else {
            "Rule"
        });
    let key = if let Some(m) = choice.filter(|v| v.kind == "Manual") {
        if category.is_some() {
            return Err("A manual match retains the register category and splits.".into());
        }
        prior = json!({"date":m.date,"payee":m.payee,"cents":m.cents,"category":m.category,"memo":m.memo});
        if c.execute("UPDATE entries SET source_id=?1,date=?2,cents=?3 WHERE id=?4 AND account_id=?5
            AND source_id IS NULL AND date=?6 AND cents=?7 AND NOT EXISTS(SELECT 1 FROM statement_source_rows WHERE entry_id=?4)
            AND NOT EXISTS(SELECT 1 FROM cleared WHERE entry_id=?4)",params![e.source_id,e.date,e.cents,m.key,id,m.date,m.cents])?!=1{
            return Err("Register match is no longer available.".into())
        }
        if let Some(bill) = &m.occurrence {
            bill_review::record(
                c,
                id,
                &bill.source,
                bill.key,
                &bill.date,
                &bill.payee,
                bill.cents,
                &bill.category,
                Some(m.key),
            )?;
        }
        m.key
    } else {
        let transfer = matches!(label, "Transfer" | "Card repayment");
        if transfer && category.is_some() {
            return Err("Transfers retain their original categories for undo.".into());
        }
        let key = crate::entry(c, id, &crate::payees::reviewed(e, category)?)?;
        if category.is_some() || transfer {
            change.parts.clear();
            change.category.clear();
        }
        if let Some(m) = choice.filter(|v| v.kind == "Scheduled") {
            if change.category.is_empty()
                && category.is_none()
                && change.parts.is_empty()
                && e.category == "Uncategorised"
                && !matches!(m.category.as_str(), "Transfer" | "Uncategorised" | "")
            {
                change.category = m.category.clone();
            }
            bill_review::record(
                c,
                id,
                &m.source,
                m.key,
                &m.date,
                &m.payee,
                m.cents,
                &m.category,
                Some(key),
            )?;
        }
        if change != Change::default() {
            rules::change(c, id, key, &change)?;
        }
        if let Some(m) = choice.filter(|_| transfer) {
            crate::transfer_review::link(c, id, key, m.key, a.days)?;
            rules::note(
                c,
                c.query_row("SELECT account_id FROM entries WHERE id=?1", [m.key], |r| {
                    r.get(0)
                })?,
                Some(m.key),
                &format!("{label} with posting #{key}"),
            )?;
        }
        key
    };
    if label == "Manual" && (change.flag || !change.tags.is_empty()) {
        // Preserve all financial and descriptive edits on manual matches.
        rules::annotate(c, id, key, &change)?;
    }
    let evidence = json!({"match":choice,"previous":prior,"rule":change.rule,"reason":a.reason,"confidence":choice.map_or(a.confidence,|v|v.confidence),"days":a.days,"tolerance":a.limit});
    c.execute(
        "INSERT INTO statement_matches VALUES(?1,?2,?3)",
        params![key, label, evidence.to_string()],
    )?;
    rules::note(
        c,
        id,
        Some(key),
        &format!(
            "Accepted • {label} • {}",
            choice.map_or(&a.reason, |v| &v.reason)
        ),
    )?;
    Ok(key)
}

pub fn finish(
    c: &Connection,
    id: i64,
    batch: i64,
    token: &str,
    rows: &[Preview],
    decisions: &[crate::import_review::Decision],
) -> Result<()> {
    if !rules::installed(c)? {
        return Ok(());
    }
    c.execute(
        "UPDATE statement_files SET batch_id=?1 WHERE token=?2",
        params![batch, token],
    )?;
    for d in decisions {
        let i = d.index();
        if let crate::import_review::Decision::Accept { .. } = d {
            if !rows[i].advice.as_ref().is_some_and(|a| a.change.flag) {
                c.execute(
                    "UPDATE statement_source_rows SET reviewed=1 WHERE batch_id=?1 AND ordinal=?2",
                    params![batch, i as i64],
                )?;
            }
        } else {
            rules::note(
                c,
                id,
                None,
                &format!(
                    "Statement #{batch} • row {} • {}",
                    i + 1,
                    if matches!(d, crate::import_review::Decision::KeepNew { .. }) {
                        "Kept separately"
                    } else {
                        "Excluded"
                    }
                ),
            )?;
        }
    }
    Ok(())
}
