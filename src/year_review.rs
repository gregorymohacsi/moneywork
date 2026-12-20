//! Bounded household retrospective. A supplied export is in-memory proof
//! for this read only. Never attach a file, import rows or infer plan history.
use crate::{
    Result,
    budget::{self, plus},
    budget_check, budget_period,
    budget_targets::Settings,
    date,
    export_windows::Span,
};
use chrono::{Months, NaiveDate};
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::{BTreeMap, BTreeSet};

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Request {
    year: i32,
    as_of: String,
    anchor_day: Option<u32>,
    #[serde(default)]
    exports: Vec<String>,
    #[serde(default)]
    year_plan: i64,
}

// Previously imported files may predate persisted export dates. Require an
// exact, unique historical batch and all original bank IDs, dates and cents.
fn verify(c: &Connection, raw: &str) -> Result<(i64, Span)> {
    let fail =
        "Choose an original OFX with one complete, matching import and a dated bank balance.";
    let src = crate::inbox::Source::new("", "ofx", raw).map_err(|_| fail)?;
    let span = src.coverage.ok_or(fail)?;
    let entries = crate::parse_ofx(crate::currency::code(c)?, raw).map_err(|_| fail)?;
    let mut keys = BTreeSet::new();
    let mut ids = BTreeSet::new();
    for e in &entries {
        let day = date(&e.date)?;
        let key = e
            .source_id
            .as_deref()
            .filter(|s| !s.trim().is_empty())
            .ok_or(fail)?;
        if day < span.start
            || day > span.end
            || !ids.insert(key)
            || !keys.insert((key.to_owned(), e.date.clone(), e.cents))
        {
            return Err(fail.into());
        }
    }
    let mut batches=c.prepare("SELECT b.account_id,b.id FROM import_batches b JOIN statement_sources s ON s.batch_id=b.id
        WHERE s.format IN ('ofx','qfx') AND b.entry_count=?1 AND s.bank_cents=?2 AND s.bank_date=?3")?;
    let mut rows = c.prepare(
        "SELECT e.source_id,e.date,e.cents,r.original FROM statement_source_rows r
        JOIN entries e ON e.id=r.entry_id JOIN import_batches b ON b.id=r.batch_id
        WHERE r.batch_id=?1 AND e.account_id=b.account_id",
    )?;
    let mut result = None;
    for pair in batches.query_map(
        rusqlite::params![entries.len() as i64, src.bank_cents, src.bank_date],
        |r| Ok((r.get::<_, i64>(0)?, r.get::<_, i64>(1)?)),
    )? {
        let (account, batch) = pair?;
        let mut remaining = keys.clone();
        let mut cursor = rows.query([batch])?;
        let mut same = true;
        while let Some(row) = cursor.next()? {
            let id: Option<String> = row.get(0)?;
            let d: String = row.get(1)?;
            let cents: i64 = row.get(2)?;
            let original: crate::Entry = serde_json::from_str(&row.get::<_, String>(3)?)?;
            if original.source_id != id
                || original.date != d
                || original.cents != cents
                || !remaining.remove(&(id.unwrap_or_default(), d, cents))
            {
                same = false;
                break;
            }
        }
        if same && remaining.is_empty() {
            if result.is_some() {
                return Err(fail.into());
            }
            result = Some((account, span));
        }
    }
    result.ok_or_else(|| fail.into())
}

#[derive(Default, Serialize)]
struct Figures {
    classified_in: i64,
    classified_out: i64,
    unknown_in: i64,
    unknown_out: i64,
    unresolved: usize,
}
impl Figures {
    fn add(&mut self, known: bool, income: bool, n: i64, rows: usize) -> Result<()> {
        if !known {
            self.unresolved += rows;
        }
        plus(
            match (known, income) {
                (true, true) => &mut self.classified_in,
                (true, false) => &mut self.classified_out,
                (false, true) => &mut self.unknown_in,
                (false, false) => &mut self.unknown_out,
            },
            n,
        )
    }
}
#[derive(Serialize, Default)]
struct Cell {
    actual: Option<i64>,
    target: Option<i64>,
    target_source: Option<&'static str>,
    postings: Vec<crate::spending::Share>,
}
#[derive(Serialize, Default)]
struct Line {
    category: String,
    flow: String,
    classified: bool,
    actual: i64,
    planned: Option<i64>,
    plan_periods: usize,
    typical: Option<i64>,
    active: usize,
    comparison_total: i64,
    comparison_plan: Option<i64>,
    comparison_plan_periods: usize,
    state: &'static str,
    cells: Vec<Cell>,
    #[serde(skip)]
    capped: bool,
}
fn median(mut ns: Vec<i64>) -> Option<i64> {
    if ns.is_empty() {
        return None;
    }
    ns.sort_unstable();
    Some(((ns[(ns.len() - 1) / 2] as i128 + ns[ns.len() / 2] as i128 + 1) / 2) as i64)
}
pub fn read(c: &Connection, req: Request) -> Result<Value> {
    if !(2..=9998).contains(&req.year) || req.exports.len() > 40 {
        return Err("Choose a year and up to 40 exports.".into());
    }
    let anchor = req.anchor_day.unwrap_or(budget_period::saved(c)?);
    let plans = crate::year_plans::list(c, req.year)?;
    let plan = if req.year_plan != 0 {
        if anchor != 1 {
            return Err("Named years use calendar months.".into());
        }
        Some(
            plans
                .iter()
                .find(|p| p.id == req.year_plan)
                .ok_or("Choose a saved budget for this calendar year.")?,
        )
    } else {
        None
    };
    let first = NaiveDate::from_ymd_opt(req.year, 1, 1).unwrap();
    let last = NaiveDate::from_ymd_opt(req.year, 12, 31).unwrap();
    let cutoff = last.min(date(&req.as_of)?);
    let include_future = plan.is_some() || cutoff < first;
    let verified = req
        .exports
        .iter()
        .map(|s| verify(c, s))
        .collect::<Result<Vec<_>>>()?;
    let mut periods = Vec::new();
    let mut lines: BTreeMap<(bool, String), Line> = BTreeMap::new();
    let mut comparable = Vec::new();
    let mut totals = Figures::default();
    let mut covered = Figures::default();
    let mut targets = 0;
    let mut caps = BTreeSet::new();
    let mut month = if anchor == 1 {
        first
    } else {
        first.checked_sub_months(Months::new(1)).unwrap()
    };
    while month <= if include_future { last } else { cutoff } {
        let range = budget_period::bounds(&month.to_string(), anchor)?;
        let start = first.max(date(&range.start)?);
        let future = start > cutoff;
        let end = if future { last } else { cutoff }.min(date(&range.end)?);
        if start > end {
            break;
        }
        let whole = start.to_string() == range.start && end.to_string() == range.end;
        let slice = budget_period::Range {
            anchor_day: anchor,
            start: start.to_string(),
            end: end.to_string(),
        };
        let proof = if future {
            "future"
        } else {
            budget_check::evidence_with(c, &slice, &req.as_of, &verified)?
        };
        let sourced = matches!(proof, "reconciled" | "export");
        let full = whole && sourced;
        let index = periods.len();
        if full {
            comparable.push(index);
        }
        let settings = if let Some(saved) = plan {
            let id = saved.ids[index];
            Settings::read(
                c,
                &range.start,
                id,
                &crate::budget_plan::targets(c, &range.start, id)?,
            )?
        } else {
            Settings::read(c, &range.start, 0, &[])?
        };
        for (k, (_, layer)) in &settings.caps {
            if layer.effective().is_some() {
                caps.insert(k.clone());
            }
        }
        let actuals = budget::posted_lines(
            c,
            &slice.start,
            &end.min(cutoff).to_string(),
            None,
            &settings,
        )?;
        let spent = budget::flow_allocation("Expense", &settings, &actuals)?;
        let activity = actuals.values().any(|x| !x.postings.is_empty());
        let mut figures = Figures::default();
        for ((key, income), row) in actuals {
            let known = budget_check::recognised(&row.category);
            figures.add(known, income, row.actual, row.postings.len())?;
            totals.add(known, income, row.actual, row.postings.len())?;
            if full {
                covered.add(known, income, row.actual, row.postings.len())?;
            }
            let line = lines.entry((income, key.clone())).or_default();
            line.category = row.category;
            line.flow = row.flow;
            line.classified = known;
            plus(&mut line.actual, row.actual)?;
            let target = if whole || plan.is_some() {
                row.layers.effective()
            } else {
                None
            };
            if row.layers.effective().is_some() {
                line.capped = true;
            }
            if let Some(n) = target {
                targets += 1;
                line.plan_periods += 1;
                plus(line.planned.get_or_insert(0), n)?;
            }
            line.cells.resize_with(index + 1, Cell::default);
            line.cells[index] = Cell {
                actual: (row.actual > 0 || sourced).then_some(row.actual),
                target,
                target_source: target.map(|_| row.layers.source()),
                postings: row.postings,
            };
        }
        periods.push(json!({"start":slice.start,"end":slice.end,"source":proof,"whole":whole,"comparable":full,
            "expense_plan":settings.categories.iter().any(|((_,income),(_,layers))|!*income&&layers.effective().is_some()).then_some(spent.expense_plan),
            "expense_actual":(sourced||activity).then_some(spent.expense_actual),"has_activity":activity,"figures":(sourced||activity).then_some(figures)}));
        month = month.checked_add_months(Months::new(1)).unwrap();
    }
    let mut regular = vec![0_i64; comparable.len()];
    let mut count = 0;
    for ((income, key), line) in &mut lines {
        line.cells.resize_with(periods.len(), Cell::default);
        let mut ns = Vec::new();
        for &i in &comparable {
            let n = *line.cells[i].actual.get_or_insert(0);
            if n > 0 {
                line.active += 1;
            }
            if let Some(plan) = line.cells[i].target {
                line.comparison_plan_periods += 1;
                plus(line.comparison_plan.get_or_insert(0), plan)?;
            }
            plus(&mut line.comparison_total, n)?;
            ns.push(n);
        }
        line.state = if !line.classified {
            "unresolved"
        } else if *income {
            "inflow"
        } else if key == "finance" || key.starts_with("finance / ") {
            "finance"
        } else if line.active == 1 {
            "single_period"
        } else if comparable.len() < 3 {
            "limited"
        } else if line.active * 3 < comparable.len() * 2 {
            "irregular"
        } else {
            count += 1;
            for (v, n) in regular.iter_mut().zip(&ns) {
                plus(v, *n)?;
            }
            line.typical = median(ns);
            "regular"
        };
        if !*income
            && caps
                .iter()
                .any(|name| key == name || key.starts_with(&(name.clone() + " / ")))
        {
            line.capped = true;
        }
    }
    let mut rows = Vec::new();
    for line in lines.into_values() {
        let mut v = serde_json::to_value(&line)?;
        if line.actual == 0 && comparable.is_empty() {
            v["actual"] = Value::Null;
        }
        v["suggestion"] = json!(line.typical.filter(|_| plan.is_none()
            && line.planned.is_none()
            && !line.capped
            && !line.category.chars().any(char::is_control)));
        rows.push(v);
    }
    if let Some(p) = plan {
        for note in &p.notes {
            let cells=periods.iter().map(|_|json!({"actual":null,"target":note.cents,"target_source":"note","postings":[]})).collect::<Vec<_>>();
            let candidates:i64=c.query_row("SELECT count(*) FROM entries e JOIN accounts a ON e.account_id=a.id
                WHERE e.cents=?1 AND e.date BETWEEN ?2 AND ?3 AND a.kind IN ('Everyday','Cash','Savings')",
                rusqlite::params![note.cents.checked_neg(), first.to_string(), cutoff.to_string()],|r|r.get(0))?;
            rows.push(json!({"candidate_debits":candidates,"category":note.label,"flow":note.kind,"classified":false,"actual":null,
                "planned":note.cents*12,"plan_periods":12,"typical":null,"active":0,"state":"note",
                "comparison_plan":note.cents*(comparable.len() as i64),"comparison_plan_periods":comparable.len(),
                "comparison_total":null,"suggestion":null,"cells":cells}));
        }
    }
    rows.sort_by_key(|v| {
        (
            plan.is_some() && v["planned"].is_null(),
            v["state"] == "note",
            !matches!(v["state"].as_str(), Some("unresolved")),
            v["flow"] == "Income",
            std::cmp::Reverse(v["actual"].as_i64().unwrap_or(0)),
        )
    });
    let mut accounts = Vec::new();
    let mut stmt = c.prepare("SELECT id FROM accounts ORDER BY id")?;
    for a in stmt.query_map([], |r| r.get::<_, i64>(0))? {
        let id = a?;
        accounts.push(json!({"account_id":id,"revision":crate::assistant::revision(c,id)?,"bank":crate::inbox::bank_through(c,id,&cutoff.to_string())?}));
    }
    let mut bridge = crate::ledger_review::bridge(c, first, cutoff, &req.as_of, &periods)?;
    let surplus = totals
        .classified_in
        .checked_sub(totals.classified_out)
        .ok_or("Surplus overflow")?;
    bridge["surplus"] = json!(surplus);
    bridge["savings_rate"] = json!(
        (totals.classified_in > 0).then(|| 100.0 * surplus as f64 / totals.classified_in as f64)
    );
    bridge["other_cash"] = json!(
        bridge["cash"]
            .as_i64()
            .and_then(|cash| cash.checked_sub(surplus))
            .and_then(|n| n.checked_add(bridge["principal"].as_i64()?))
    );
    bridge["other_worth"] = json!(
        bridge["worth_change"]
            .as_i64()
            .and_then(|worth| worth.checked_sub(surplus))
    );
    let has_activity = periods.iter().any(|p| p["has_activity"] == true);
    let incomplete = periods.iter().any(|p| {
        !matches!(
            p["source"].as_str(),
            Some("export" | "reconciled" | "future")
        )
    });
    Ok(
        json!({"bridge":bridge,"scope":"household","currency":crate::currency::code(c)?,"year":req.year,"anchor_day":anchor,"start":first,"through":cutoff,"future":cutoff<first,
        "accounts":accounts,"verified_exports":verified,"periods":periods,"comparable":comparable.len(),"incomplete":incomplete,"observed":(cutoff>=first && (has_activity || !incomplete || !comparable.is_empty())).then_some(totals),
        "comparable_totals":(!comparable.is_empty()).then_some(covered),"plans":plans,"year_plan":req.year_plan,"history_revision":crate::budget_history::revision(c)?,"plan_source":if plan.is_some_and(|p|p.salary.is_some()){"salary_estimate"}else if plan.is_some_and(|p|p.source_year.is_some()){"spreadsheet_backfill"}else if plan.is_some(){"named_year"}else if targets==0{"none"}else{"saved_baseline"},"rows":rows,
        "typical":if count==0{None}else{median(regular)},"regular_categories":count}),
    )
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Correction {
    expected_revision: i64,
    entry_ids: Vec<i64>,
    category: String,
    approve: bool,
    payee: String,
    previous: String,
    income: bool,
    #[serde(default)]
    uncleared_only: bool,
}
// Only the explicitly reviewed group, not all future occurrences of the payee.
pub fn correct(c: &Connection, id: i64, change: Correction) -> Result<Value> {
    let category = crate::budget_targets::category_key(change.category.trim())?;
    if c.is_autocommit()
        || !change.approve
        || !budget_check::recognised(&category)
        || category.len() > 160
        || category.chars().any(char::is_control)
        || crate::assistant::revision(c, id)? != change.expected_revision
        || change.entry_ids.is_empty()
        || change.entry_ids.len() > 2000
        || change.payee.trim().is_empty()
    {
        return Err(
            "Check the category and refresh the selected transactions before saving.".into(),
        );
    }
    // Clearing does not increment the posting revision. Check it again in
    // this transaction before accepting a register correction.
    if change.uncleared_only
        && (change.entry_ids.len() != 1
            || c.query_row(
                "SELECT EXISTS(SELECT 1 FROM cleared WHERE entry_id=?1)",
                [change.entry_ids[0]],
                |r| r.get::<_, bool>(0),
            )?)
    {
        return Err("Choose one unreconciled transaction.".into());
    }
    let mut seen = BTreeSet::new();
    let mut lookup=c.prepare("SELECT payee,category,cents FROM entries e WHERE account_id=?1 AND id=?2 AND kind!='transfer' AND transfer_ref IS NULL
        AND NOT EXISTS (SELECT 1 FROM entry_splits WHERE entry_id=e.id)")?;
    for &entry in &change.entry_ids {
        let (payee, prior, n): (String, String, i64) =
            lookup.query_row([id, entry], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)))?;
        if !seen.insert(entry)
            || crate::assistant::payee_key(&payee) != crate::assistant::payee_key(&change.payee)
            || !prior.eq_ignore_ascii_case(&change.previous)
            || (n > 0) != change.income
            || prior.eq_ignore_ascii_case(&category)
        {
            return Err(
                "Choose one payee, category and direction. Review splits separately.".into(),
            );
        }
    }
    for &entry in &change.entry_ids {
        crate::set_posting_category(c, id, entry, &category)?;
    }
    Ok(json!({"corrected":change.entry_ids.len(),"revision":crate::assistant::revision(c,id)?}))
}
