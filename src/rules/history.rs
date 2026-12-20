use super::*;
use rusqlite::OptionalExtension;

pub fn note(c: &Connection, id: i64, entry: Option<i64>, reason: &str) -> Result<()> {
    c.execute(
        "INSERT INTO rule_history(account_id,entry_id,reason) VALUES(?1,?2,?3)",
        params![id, entry, reason],
    )?;
    Ok(())
}
pub fn audit(c: &Connection, id: i64) -> Result<Vec<Value>> {
    if !installed(c)? {
        return Ok(vec![]);
    }
    let mut q=c.prepare("SELECT h.id,h.created,h.entry_id,h.reason,h.prior,h.applied,h.reversed,cl.entry_id IS NOT NULL
        FROM rule_history h LEFT JOIN cleared cl ON cl.entry_id=h.entry_id WHERE h.account_id=?1 ORDER BY h.id DESC")?;
    let mut data = vec![];
    let mut rows = q.query([id])?;
    while let Some(r) = rows.next()? {
        let prior = r.get::<_, Option<String>>(4)?;
        let after = r.get::<_, Option<String>>(5)?;
        let reversed = r.get::<_, bool>(6)?;
        data.push(json!({"id":r.get::<_,i64>(0)?,"time":r.get::<_,String>(1)?,"entry":r.get::<_,Option<i64>>(2)?,
            "reason":r.get::<_,String>(3)?,"before":prior,"after":after,"can_undo":prior.is_some()&&!reversed&&!r.get::<_,bool>(7)?,"reversed":reversed}));
    }
    Ok(data)
}
pub fn annotations(c: &Connection, id: i64, rows: &mut [Value]) -> Result<()> {
    if !installed(c)? {
        return Ok(());
    }
    let mut q=c.prepare("SELECT e.id,t.tags,t.flag,s.kind,b.marked,json_extract(r.original,'$.payee') FROM entries e LEFT JOIN transaction_marks t ON t.entry_id=e.id
        LEFT JOIN statement_matches s ON s.entry_id=e.id LEFT JOIN bank_clearance b ON b.entry_id=e.id
        LEFT JOIN statement_source_rows r ON r.entry_id=e.id WHERE e.account_id=?1")?;
    let mut a = q.query([id])?;
    let mut by_id: BTreeMap<_, _> = rows
        .iter_mut()
        .map(|r| (r["Id"].as_i64().unwrap(), r))
        .collect();
    while let Some(r) = a.next()? {
        if let Some(row) = by_id.get_mut(&r.get::<_, i64>(0)?) {
            row["Tags"] = json!(r.get::<_, Option<String>>(1)?.unwrap_or_default());
            row["Flagged"] = json!(r.get::<_, Option<bool>>(2)?.unwrap_or(false));
            row["Matched"] = json!(r.get::<_, Option<String>>(3)?);
            row["BankPayee"] = json!(r.get::<_, Option<String>>(5)?);
            row["BankCleared"] = json!(r.get::<_, Option<String>>(4)?.is_some());
            if row["Flagged"] == true {
                row["NeedsReview"] = json!(true);
            }
        }
    }
    Ok(())
}
fn state(c: &Connection, id: i64, key: i64) -> Result<Value> {
    let mut data=c.query_row("SELECT e.payee,e.category,e.kind,e.date,e.cents,e.memo,e.transfer_ref,
        coalesce(v.revision,0),cl.entry_id FROM entries e LEFT JOIN split_versions v ON v.entry_id=e.id
        LEFT JOIN cleared cl ON cl.entry_id=e.id WHERE e.account_id=?1 AND e.id=?2",params![id,key],|r|
        Ok(json!({"payee":r.get::<_,String>(0)?,"category":r.get::<_,String>(1)?,"kind":r.get::<_,String>(2)?,
            "date":r.get::<_,String>(3)?,"cents":r.get::<_,i64>(4)?,"memo":r.get::<_,String>(5)?,
            "peer":r.get::<_,Option<i64>>(6)?,"revision":r.get::<_,i64>(7)?,"closed":r.get::<_,Option<i64>>(8)?})))?;
    data["parts"] = json!(crate::splits::parts(c, key)?);
    if installed(c)? {
        data["mark"] = c
            .query_row(
                "SELECT tags,flag FROM transaction_marks WHERE entry_id=?1",
                [key],
                |r| Ok(json!({"tags":r.get::<_,String>(0)?,"flag":r.get::<_,bool>(1)?})),
            )
            .optional()?
            .unwrap_or_default();
    }
    Ok(data)
}
pub(crate) fn annotate(c: &Connection, id: i64, key: i64, a: &Change) -> Result<()> {
    let prior = state(c, id, key)?;
    mark(c, id, key, a, &prior)?;
    let after = state(c, id, key)?;
    save_change(c, id, key, a, prior, after)
}
pub(crate) fn change(c: &Connection, id: i64, key: i64, a: &Change) -> Result<()> {
    let prior = state(c, id, key)?;
    if !prior["peer"].is_null()
        || !prior["closed"].is_null()
        || prior["kind"] == "loan_payment"
        || prior["parts"] != json!([])
    {
        return Err("Existing transfer, reconciliation or split is protected.".into());
    }
    if !a.payee.is_empty() {
        c.execute(
            "UPDATE entries SET payee=?1 WHERE id=?2",
            params![a.payee, key],
        )?;
    }
    if !a.category.is_empty() {
        crate::set_posting_category(c, id, key, &a.category)?;
    }
    if !a.parts.is_empty() {
        crate::splits::replace(c, id, key, &a.parts)?;
    }
    mark(c, id, key, a, &prior)?;
    let after = state(c, id, key)?;
    save_change(c, id, key, a, prior, after)
}
fn mark(c: &Connection, id: i64, key: i64, a: &Change, prior: &Value) -> Result<()> {
    if !a.tags.is_empty() || a.flag {
        let mut tags: BTreeSet<_> = prior["mark"]["tags"]
            .as_str()
            .unwrap_or("")
            .split(", ")
            .filter(|v| !v.is_empty())
            .map(str::to_owned)
            .collect();
        tags.extend(a.tags.iter().cloned());
        c.execute(
            "INSERT OR REPLACE INTO transaction_marks VALUES(?1,?2,?3)",
            params![
                key,
                tags.into_iter().collect::<Vec<_>>().join(", "),
                a.flag || prior["mark"]["flag"] == true
            ],
        )?;
        c.execute("INSERT INTO account_revisions VALUES(?1,1) ON CONFLICT(account_id) DO UPDATE SET rev=rev+1",[id])?;
    }
    Ok(())
}
fn save_change(
    c: &Connection,
    id: i64,
    key: i64,
    a: &Change,
    prior: Value,
    after: Value,
) -> Result<()> {
    if prior != after {
        c.execute("INSERT INTO rule_history(account_id,entry_id,reason,prior,applied) VALUES(?1,?2,?3,?4,?5)",
            params![id,key,if a.rule.is_empty(){"Merchant suggestion"}else{&a.rule},prior.to_string(),after.to_string()])?;
    }
    Ok(())
}

pub fn resolve(
    c: &Connection,
    id: i64,
    ids: &[i64],
    revision: i64,
    approve: bool,
) -> Result<Value> {
    if !approve || ids.is_empty() || crate::assistant::revision(c, id)? != revision {
        return Err("Review a current selection of flagged postings.".into());
    }
    for key in ids {
        if c.execute(
            "UPDATE transaction_marks SET flag=0 WHERE flag=1 AND entry_id=?1 AND
          EXISTS(SELECT 1 FROM entries e WHERE e.id=?1 AND e.account_id=?2)",
            params![key, id],
        )? != 1
        {
            return Err("Choose only current flagged postings in this account.".into());
        }
        note(c, id, Some(*key), "Rule flag resolved")?;
    }
    c.execute(
        "UPDATE account_revisions SET rev=rev+1 WHERE account_id=?1",
        [id],
    )?;
    Ok(json!({"resolved":ids.len()}))
}
pub fn preview(c: &Connection, id: i64, mut rule: Rule) -> Result<Value> {
    let rules = list(c)?;
    rule.enabled = true;
    let mut ordered = rules.clone();
    ordered.retain(|v| v.id != rule.id);
    ordered.push(rule.clone());
    ordered.sort_by_key(|v| (v.priority, if v.id == 0 { i64::MAX } else { v.id }));
    let book = Book::build(c, id, ordered, &[])?;
    let target = book
        .rules
        .iter()
        .find(|r| r.rule.id == rule.id)
        .ok_or("Missing rule.")?;
    let mut q=c.prepare("SELECT e.id,e.date,e.payee,e.cents,e.display_category,e.kind,e.memo,r.original,cl.entry_id FROM display_postings e
      LEFT JOIN statement_source_rows r ON r.entry_id=e.id LEFT JOIN cleared cl ON cl.entry_id=e.id
      WHERE e.account_id=?1 ORDER BY e.date DESC,e.id DESC")?;
    let mut rs = q.query([id])?;
    let mut data = vec![];
    while let Some(r) = rs.next()? {
        let key = r.get::<_, i64>(0)?;
        let mut e = Entry {
            date: r.get(1)?,
            payee: r.get(2)?,
            cents: r.get(3)?,
            category: r.get(4)?,
            kind: r.get(5)?,
            memo: r.get(6)?,
            bank_type: None,
            source_id: None,
        };
        let current = e.payee.clone();
        if let Some(original) = r.get::<_, Option<String>>(7)? {
            let bank: Entry = serde_json::from_str(&original)?;
            e.bank_type = bank.bank_type;
            e.memo = bank.memo;
            e.payee = bank.payee;
        }
        if !book.matches(target, &e)? {
            continue;
        }
        let a = book.evaluate(&e)?;
        let reason = if r.get::<_, Option<i64>>(8)?.is_some() {
            "Reconciled"
        } else if e.kind == "transfer"
            || e.kind == "loan_payment"
            || e.category.starts_with("Split:")
        {
            "Allocation protected"
        } else if a.rule != rule.name || !a.conflict.is_empty() {
            "Conflict or existing category"
        } else if a.transfer || !a.recurring.is_empty() {
            "Match in statement review"
        } else if !a.payee.is_empty() && current != e.payee {
            "Payee edited"
        } else if a.payee.is_empty()
            && a.category.is_empty()
            && a.parts.is_empty()
            && a.tags.is_empty()
            && !a.flag
        {
            "No change"
        } else {
            ""
        };
        data.push(json!({"id":key,"date":e.date,"cents":e.cents,"payee":current,"category":e.category,"change":a,"protected":reason}));
        if data.len() > 10000 {
            return Err("Narrow this rule to at most 10,000 postings.".into());
        }
    }
    let stamp =
        crate::matching::digest(&(id, crate::assistant::revision(c, id)?, &rule, &rules, &data))?;
    let conflicts: Vec<_> = rules
        .iter()
        .filter(|v| {
            v.id != rule.id
                && v.enabled
                && v.conditions == rule.conditions
                && v.actions != rule.actions
        })
        .map(|v| &v.name)
        .collect();
    Ok(json!({"rows":data,"stamp":stamp,"conflicts":conflicts}))
}
pub fn apply(
    c: &Connection,
    id: i64,
    rule_id: i64,
    stamp: &str,
    ids: &[i64],
    approve: bool,
) -> Result<Value> {
    let rule = list(c)?
        .into_iter()
        .find(|r| r.id == rule_id && r.enabled)
        .ok_or("Save and enable the rule first.")?;
    let review = preview(c, id, rule)?;
    if !approve || ids.is_empty() || review["stamp"] != stamp {
        return Err("Approve a current preview with selected records.".into());
    }
    let mut valid: BTreeMap<_, _> = review["rows"]
        .as_array()
        .unwrap()
        .iter()
        .filter(|v| v["protected"] == "")
        .map(|v| (v["id"].as_i64().unwrap(), &v["change"]))
        .collect();
    for &key in ids {
        let a = valid
            .remove(&key)
            .ok_or("Choose distinct, editable records in this preview.")?;
        change(c, id, key, &serde_json::from_value(a.clone())?)?;
    }
    Ok(json!({"count":ids.len()}))
}
pub fn undo(c: &Connection, id: i64, keys: &[i64], approve: bool) -> Result<Value> {
    if !approve || keys.is_empty() {
        return Err("Approve the selected reversals.".into());
    }
    for &history in keys {
        let (key,prior,after):(i64,String,String)=c.query_row("SELECT entry_id,prior,applied FROM rule_history WHERE id=?1 AND account_id=?2 AND reversed=0 AND prior IS NOT NULL",params![history,id],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?)))?;
        let old: Value = serde_json::from_str(&prior)?;
        let applied: Value = serde_json::from_str(&after)?;
        if state(c, id, key)? != applied {
            return Err("Posting was edited or reconciled. No changes were reversed.".into());
        }
        if applied["parts"] != old["parts"] {
            crate::splits::replace(c, id, key, &[])?;
        }
        c.execute(
            "UPDATE entries SET payee=?1,category=?2,kind=?3 WHERE id=?4",
            params![
                old["payee"].as_str(),
                old["category"].as_str(),
                old["kind"].as_str(),
                key
            ],
        )?;
        c.execute("DELETE FROM transaction_marks WHERE entry_id=?1", [key])?;
        if !old["mark"].is_null() {
            c.execute(
                "INSERT INTO transaction_marks VALUES(?1,?2,?3)",
                params![
                    key,
                    old["mark"]["tags"].as_str(),
                    old["mark"]["flag"].as_bool()
                ],
            )?;
        }
        c.execute("UPDATE rule_history SET reversed=1 WHERE id=?1", [history])?;
        note(c, id, Some(key), &format!("Reversed change #{history}"))?;
    }
    Ok(json!({"count":keys.len()}))
}
