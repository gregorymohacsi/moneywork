use super::{Entry, Result, account, cents, entry, get_str, preview};
use rusqlite::Connection;
use serde_json::{Value, json};

fn open(tx: &Connection, v: &Value, opening: i64) -> Result<i64> {
    let id = account(
        tx,
        get_str(v, "name")?.trim(),
        get_str(v, "kind")?,
        get_str(v, "date")?,
        opening,
    )?;
    crate::institutions::initialize(tx, id, &v["institution"])?;
    Ok(id)
}

pub fn quick(c: &mut Connection, v: &Value) -> Result<Value> {
    let tx = c.transaction()?;
    let id = open(&tx, v, cents(get_str(v, "amount")?)?)?;
    tx.commit()?;
    Ok(json!({"id":id}))
}

pub fn create(c: &mut Connection, v: &Value) -> Result<Value> {
    let opening = cents(get_str(v, "amount")?)?;
    let entries: Vec<Entry> = serde_json::from_value(v["entries"].clone())?;
    // Check the reviewed selection, not every row in the original export.
    // Pre-opening rows otherwise reach the generic repeat-provenance guard.
    let opening_day = crate::date(get_str(v, "date")?)?;
    let mut earliest = opening_day;
    for selected in &entries {
        earliest = earliest.min(crate::date(&selected.date)?);
    }
    if earliest < opening_day {
        return Err(format!(
            "First selected entry is {earliest}. Set the opening date to {earliest} or earlier, or exclude earlier entries."
        )
        .into());
    }
    let tx = c.transaction()?;
    let id = open(&tx, v, opening)?;
    let mut balance = opening;
    let mut saved = Vec::new();
    for reviewed in preview(&tx, id, &entries)? {
        let mut e = reviewed.entry;
        if reviewed.status != "new"
            && !(reviewed.status == "possible_duplicate" && v["confirm_ambiguous"] == true)
        {
            return Err("Duplicate import requires review.".into());
        }
        if e.kind != "unreviewed"
            || e.category.trim().is_empty()
            || crate::transfer_review::transfer_label(&e.category)
        {
            return Err("Invalid reviewed import category.".into());
        }
        if e.category != "Uncategorised" {
            e.kind = "classified".into();
        }
        saved.push(entry(&tx, id, &e)?);
        balance = balance
            .checked_add(e.cents)
            .ok_or("Closing balance overflow")?;
    }
    if let Some(expected) = v["closing"].as_str().filter(|s| !s.trim().is_empty()) {
        if balance != cents(expected)? {
            return Err(
                "Selected entries and opening balance differ from statement closing.".into(),
            );
        }
    }
    let remember: Vec<usize> = v
        .get("remember_payees")
        .cloned()
        .map(serde_json::from_value)
        .transpose()?
        .unwrap_or_default();
    if let Some(raw) = v["source_text"].as_str() {
        let format = get_str(v, "source_format")?;
        let source = crate::inbox::Source::new(get_str(v, "source_name")?, format, raw)?;
        let mapping: Option<crate::csv_mapping::Mapping> = serde_json::from_value(v["csv_mapping"].clone())?;
        let originals = crate::mapped_statement(&tx, format, raw,
            v["date_order"].as_str().unwrap_or("auto"), mapping.as_ref())?;
        // A new setup account has no pre-existing postings. Compare all file rows against an empty account.
        let rows = preview(&tx, 0, &originals)?;
        let indices: Vec<usize> = serde_json::from_value(v["selected_indices"].clone())?;
        if indices.len() != saved.len()
            || indices
                .iter()
                .collect::<std::collections::HashSet<_>>()
                .len()
                != indices.len()
        {
            return Err("Invalid setup row selection.".into());
        }
        for (index, posted) in indices.iter().zip(&entries) {
            let row = rows.get(*index).ok_or("Invalid setup row")?;
            let mut original = row.entry.clone();
            original.category = posted.category.clone();
            if original != *posted
                || !(row.status == "new"
                    || (row.status == "possible_duplicate" && v["confirm_ambiguous"] == true))
            {
                return Err("Setup entries differ from the reviewed file.".into());
            }
        }
        if !remember.is_empty() {
            let categories = indices
                .iter()
                .zip(&entries)
                .map(|(i, e)| (i.to_string(), e.category.clone()))
                .collect();
            crate::merchant::remember(&tx, id, &rows, &remember, &categories)?;
        }
        if let Some(batch) = crate::inbox::record(
            &tx,
            id,
            &source,
            &rows,
            &indices.into_iter().zip(saved).collect::<Vec<_>>(),
        )? {
            crate::import_undo::remember(&tx,id,batch)?;
        }
    } else {
        if !remember.is_empty() {
            return Err("Remember a payee only from a reviewed statement.".into());
        }
        crate::payday::record_import(&tx, id, entries.iter().map(|e| e.date.as_str()))?;
    }
    tx.commit()?;
    Ok(json!({"id":id,"balance":balance}))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, register};
    #[test]
    fn setup_reports_earliest_selected_day_and_keeps_duplicate_guard() {
        let mut c = db(":memory:").unwrap();
        let mut v = json!({"name":"Date demo","kind":"Everyday","institution":"Example",
            "date":"2027-01-06","amount":"100.00","entries":[
            {"date":"2027-01-05","payee":"Return","cents":1000,"category":"Food","kind":"unreviewed","source_id":"a"},
            {"date":"2026-12-31","payee":"Books","cents":-2500,"category":"Books","kind":"unreviewed","source_id":"b"}]});
        let err = create(&mut c, &v).unwrap_err().to_string();
        assert!(err.contains("2026-12-31") && !err.contains("Duplicate"));
        v["date"] = json!("2026-12-31");
        v["entries"][1]["source_id"] = json!("a");
        assert!(create(&mut c, &v).is_err());
        let count: i64 = c
            .query_row("SELECT COUNT(*) FROM accounts", [], |r| r.get(0))
            .unwrap();
        assert_eq!(count, 0);
        v["entries"][1]["source_id"] = json!("b");
        let made = create(&mut c, &v).unwrap();
        let reg = register(&c, made["id"].as_i64().unwrap()).unwrap();
        assert_eq!(reg["balance"], 8500);
    }

    #[test]
    fn setup_is_all_or_nothing() {
        let mut c = db(":memory:").unwrap();
        let mut v = json!({"name":"Fictional","kind":"Everyday","date":"2027-01-01","amount":"100.00","closing":"98.01","entries":[
         {"date":"2027-01-02","payee":"Test shop","cents":-200,"category":"Food","kind":"unreviewed","source_id":"fixture-1"}]});
        assert!(create(&mut c, &v).is_err());
        v["closing"] = json!("98.00");
        let made = create(&mut c, &v).unwrap();
        let reg = register(&c, made["id"].as_i64().unwrap()).unwrap();
        assert_eq!(reg["balance"], 9800);
        assert_eq!(reg["rows"][1]["Kind"], "classified");
    }
}
