use super::{Day, Event, Result, date, forecast, schedule};
use chrono::{Datelike, Days, Months, NaiveDate};
use rusqlite::{Connection, params};
use serde::Serialize;
use serde_json::{Value, json};
use std::collections::BTreeMap;

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS income_budgets(month TEXT NOT NULL,category TEXT NOT NULL COLLATE NOCASE,planned INTEGER NOT NULL CHECK(planned>=0),PRIMARY KEY(month,category));")?;
    c.execute_batch("CREATE TABLE IF NOT EXISTS budget_view(singleton INTEGER PRIMARY KEY CHECK(singleton=1),account_id INTEGER NOT NULL REFERENCES accounts(id),month TEXT NOT NULL,as_of TEXT NOT NULL,buffer INTEGER NOT NULL,scenario_id INTEGER REFERENCES scenarios(id) ON DELETE SET NULL);")?;
    for table in ["planned", "schedules", "scenario_events"] {
        let has: bool = c.query_row(
            "SELECT EXISTS(SELECT 1 FROM pragma_table_info(?1) WHERE name='category')",
            [table],
            |r| r.get(0),
        )?;
        if !has {
            c.execute_batch(&format!(
                "ALTER TABLE {table} ADD COLUMN category TEXT NOT NULL DEFAULT 'Uncategorised'"
            ))?;
        }
    }
    let has: bool = c.query_row(
        "SELECT EXISTS(SELECT 1 FROM pragma_table_info('scenario_events') WHERE name='flow')",
        [],
        |r| r.get(0),
    )?;
    if !has {
        c.execute_batch(
            "ALTER TABLE scenario_events ADD COLUMN flow TEXT NOT NULL DEFAULT 'Auto'",
        )?;
    }
    Ok(())
}
#[derive(Default)]
pub(crate) struct Line {
    pub category: String,
    pub flow: String,
    pub planned: i64,
    pub actual: i64,
    pub(crate) scheduled: i64,
    adjustment: i64,
    pub layers: crate::budget_targets::Layers,
    pub postings: Vec<crate::spending::Share>,
}
#[derive(Clone, Serialize)]
pub(crate) struct Item {
    pub(crate) source: String,
    pub(crate) bill_id: i64,
    pub(crate) account: i64,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub(crate) entry_id: Option<i64>,
    pub(crate) category: String,
    pub(crate) flow: String,
    #[serde(flatten)]
    pub(crate) event: Event,
}
pub(crate) fn plus(target: &mut i64, n: i64) -> Result<()> {
    *target = target.checked_add(n).ok_or("Budget overflow")?;
    Ok(())
}
fn line<'a>(
    lines: &'a mut BTreeMap<(String, bool), Line>,
    category: &str,
    income: bool,
) -> &'a mut Line {
    lines
        .entry((category.to_ascii_lowercase(), income))
        .or_insert_with(|| Line {
            category: category.to_owned(),
            flow: if income { "Income" } else { "Expense" }.into(),
            ..Default::default()
        })
}
pub(crate) fn raw_items(
    c: &Connection,
    account: i64,
    from: NaiveDate,
    end: NaiveDate,
) -> Result<Vec<Item>> {
    if from > end {
        return Ok(Vec::new());
    }
    let mut q=c.prepare("SELECT date,name,cents,category,id FROM planned WHERE account_id=?1 AND date BETWEEN ?2 AND ?3 ORDER BY date,id")?;
    let mut result = q
        .query_map(params![account, from.to_string(), end.to_string()], |r| {
            Ok(Item {
                source: "once".into(),
                entry_id: None,
                bill_id: r.get(4)?,
                account,
                category: r.get(3)?,
                flow: "Auto".into(),
                event: Event {
                    date: r.get(0)?,
                    name: r.get(1)?,
                    cents: r.get(2)?,
                },
            })
        })?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    for s in schedule::list(c, account)? {
        let cat: String =
            c.query_row("SELECT category FROM schedules WHERE id=?1", [s.id], |r| {
                r.get(0)
            })?;
        result.extend(
            schedule::expand(&s, from, end)?
                .into_iter()
                .map(|event| Item {
                    source: "recurring".into(),
                    entry_id: None,
                    bill_id: s.id,
                    account,
                    category: cat.clone(),
                    flow: "Auto".into(),
                    event,
                }),
        );
    }
    Ok(result)
}
pub fn saved_view(c: &Connection) -> Result<Value> {
    use rusqlite::OptionalExtension;
    Ok(c.query_row("SELECT account_id,month,as_of,buffer,COALESCE(scenario_id,0) FROM budget_view WHERE singleton=1",[],|r|Ok(json!({"account":r.get::<_,i64>(0)?,"month":r.get::<_,String>(1)?,"as_of":r.get::<_,String>(2)?,"buffer":r.get::<_,i64>(3)?,"scenario_id":r.get::<_,i64>(4)?}))).optional()?.unwrap_or(Value::Null))
}
pub fn remember(c: &Connection, v: &Value) -> Result<Value> {
    let account = super::get_i(v, "id")?;
    let month = super::get_str(v, "month")?;
    let as_of = super::get_str(v, "as_of")?;
    let buffer = super::get_i(v, "buffer")?;
    let variant = super::get_i(v, "scenario_id")?;
    if date(month)?.day() != 1 || buffer < 0 {
        return Err("Invalid budget view.".into());
    }
    date(as_of)?;
    if variant != 0 {
        c.query_row(
            "SELECT id FROM scenarios WHERE id=?1 AND account_id=?2",
            params![variant, account],
            |_| Ok(()),
        )?;
    }
    c.execute("INSERT INTO budget_view VALUES(1,?1,?2,?3,?4,NULLIF(?5,0)) ON CONFLICT(singleton) DO UPDATE SET account_id=excluded.account_id,month=excluded.month,as_of=excluded.as_of,buffer=excluded.buffer,scenario_id=excluded.scenario_id",params![account,month,as_of,buffer,variant])?;
    Ok(json!({"saved":true}))
}
pub fn bills_due(c: &Connection, id: i64, from: &str, through: &str) -> Result<Value> {
    let from = date(from)?;
    let end = date(through)?;
    if end < from || end.signed_duration_since(from).num_days() > 3660 {
        return Err("Invalid bill date range.".into());
    }
    let mut rows = crate::bill_review::effective(c, id, from, end)?;
    rows.sort_by(|a, b| a.event.date.cmp(&b.event.date));
    Ok(json!(rows))
}
pub(crate) fn low(days: &[Day], cut: &str, buffer: i64) -> Value {
    let future = days.iter().filter(|d| d.date.as_str() > cut);
    let low = future.clone().min_by_key(|d| d.balance);
    json!({"low":low.map(|d|d.balance),"low_date":low.map(|d|&d.date),"below_buffer":future.clone().find(|d|d.balance<buffer).map(|d|&d.date),"negative":future.clone().find(|d|d.balance<0).map(|d|&d.date),"closing":days.last().map(|d|d.balance)})
}
#[derive(serde::Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Adjustment {
    date: String,
    name: String,
    amount: String,
    category: String,
    flow: String,
}

#[cfg(test)]
pub fn view(
    c: &Connection,
    account: i64,
    month: &str,
    as_of: &str,
    variant: i64,
    buffer: i64,
    household: bool,
) -> Result<Value> {
    projection(c, account, month, as_of, variant, buffer, household, &[])
}
pub fn projection(
    c: &Connection,
    account: i64,
    month: &str,
    as_of: &str,
    variant: i64,
    buffer: i64,
    household: bool,
    changes: &[Adjustment],
) -> Result<Value> {
    projection_with_plan(
        c, account, month, as_of, variant, buffer, household, changes, 0, 1, None,
    )
}
/// Same projection as Budget, with explicit inclusive display boundaries.
/// Never restart a forecast or reapply its opening balance at a month edge.
pub(crate) fn calendar(c:&Connection, account:i64, from:&str, through:&str, cut:&str, variant:i64)->Result<Value>{
    let month=date(from)?.with_day(1).ok_or("Invalid month")?.to_string();
    projection_with_plan(c,account,&month,cut,variant,0,false,&[],0,1,Some((from,through)))
}

pub fn household_plan(
    c: &Connection,
    anchor_day: u32,
    account: i64,
    month: &str,
    as_of: &str,
    variant: i64,
    buffer: i64,
    plan: i64,
) -> Result<Value> {
    projection_with_plan(
        c,
        account,
        month,
        as_of,
        variant,
        buffer,
        true,
        &[],
        plan,
        anchor_day,
        None,
    )
}
// Keep the event ID alongside the existing Budget row. A scenario event
// is a delta, never a bill that can be marked as paid.
pub(crate) fn scenario_items(
    c: &Connection,
    account: i64,
    variant: i64,
    from: NaiveDate,
    end: NaiveDate,
) -> Result<Vec<(i64, Item)>> {
    if variant == 0 {
        return Ok(Vec::new());
    }
    c.query_row(
        "SELECT id FROM scenarios WHERE id=?1 AND account_id=?2",
        params![variant, account],
        |_| Ok(()),
    )?;
    let mut q=c.prepare("SELECT date,name,cents,category,flow,id FROM scenario_events WHERE scenario_id=?1 AND date BETWEEN ?2 AND ?3 ORDER BY date,id")?;
    Ok(
        q.query_map(params![variant, from.to_string(), end.to_string()], |r| {
            Ok((
                r.get(5)?,
                Item {
                    source: "scenario".into(),
                    entry_id: None,
                    bill_id: 0,
                    account,
                    category: r.get(3)?,
                    flow: r.get(4)?,
                    event: Event {
                        date: r.get(0)?,
                        name: r.get(1)?,
                        cents: r.get(2)?,
                    },
                },
            ))
        })?
        .collect::<rusqlite::Result<Vec<_>>>()?,
    )
}

// Both sheets resolve target layers and posted allocations here. Annual has no
// cash horizon, so it must not expand future schedules or forecast scenarios.
pub(crate) fn posted_lines(
    c: &Connection,
    month: &str,
    cutoff: &str,
    scope: Option<i64>,
    settings: &crate::budget_targets::Settings,
) -> Result<BTreeMap<(String, bool), Line>> {
    let mut lines = BTreeMap::new();
    for ((_, income), (cat, layers)) in &settings.categories {
        let r = line(&mut lines, cat, *income);
        r.planned = layers.effective().unwrap_or(0);
        r.layers = layers.clone();
    }
    for p in crate::spending::activity(c, scope, month, cutoff, None)? {
        let row = line(&mut lines, &p.category, p.cents > 0);
        plus(
            &mut row.actual,
            p.cents.checked_abs().ok_or("Amount overflow")?,
        )?;
        if scope.is_none() {
            row.postings.push(p);
        }
    }
    Ok(lines)
}

pub(crate) fn flow_allocation(
    flow: &str,
    settings: &crate::budget_targets::Settings,
    lines: &BTreeMap<(String, bool), Line>,
) -> Result<crate::budget_targets::Allocation> {
    let items: Vec<_> = lines
        .values()
        .filter(|row| row.flow == flow)
        .map(|row| crate::budget_targets::AllocationLine {
            category: &row.category,
            actual: row.actual,
            planned: row.layers.effective(),
            postings: &row.postings,
        })
        .collect();
    crate::budget_targets::allocation(settings, &items)
}

// Both planners recognise the same matched occurrences, split components and transfers.
pub(crate) fn apply_dated(
    c: &Connection,
    lines: &mut BTreeMap<(String, bool), Line>,
    month: &str,
    items: &[Item],
    is_delta: bool,
) -> Result<()> {
    for item in items.iter().filter(|x| x.event.date.as_str() >= month) {
        let mut allocate = |category: &str, amount: i64| -> Result<()> {
            if crate::transfer_review::transfer_label(&category) {
                return Ok(());
            }
            let income = match item.flow.as_str() {
                "Income" => true,
                "Expense" => false,
                _ => amount > 0,
            };
            let value = if income {
                amount
            } else {
                amount.checked_neg().ok_or("Amount overflow")?
            };
            let row = line(lines, category, income);
            plus(
                if is_delta {
                    &mut row.adjustment
                } else {
                    &mut row.scheduled
                },
                value,
            )
        };
        if let Some(id) = item.entry_id {
            let mut q = c.prepare_cached(
                "SELECT category,cents FROM budget_postings WHERE id=?1 AND kind!='transfer'",
            )?;
            for part in q.query_map([id], |r| Ok((r.get::<_, String>(0)?, r.get::<_, i64>(1)?)))? {
                let (category, cents) = part?;
                allocate(&category, cents)?;
            }
        } else {
            allocate(&item.category, item.event.cents)?;
        }
    }
    Ok(())
}

fn projection_with_plan(
    c: &Connection,
    account: i64,
    month: &str,
    as_of: &str,
    variant: i64,
    buffer: i64,
    household: bool,
    changes: &[Adjustment],
    plan: i64,
    anchor_day: u32,
    dates: Option<(&str,&str)>,
) -> Result<Value> {
    if buffer < 0 || (anchor_day != 1 && plan != 0) {
        return Err("Choose a nonnegative buffer. Named plans require calendar months.".into());
    }
    let key = month;
    let mut range = crate::budget_period::bounds(key, anchor_day)?;
    if let Some((first,last))=dates {
        range.start=first.to_owned();
        range.end=last.to_owned();
    }
    let month = range.start.as_str();
    let first = date(month)?;
    let end = date(&range.end)?;
    let cut = date(as_of)?.min(end);
    let next = cut.checked_add_days(Days::new(1)).ok_or("Date overflow")?;
    if end.signed_duration_since(cut).num_days() > 3660 {
        return Err("Forecast horizon exceeds ten years.".into());
    }
    let cutoff = cut.to_string();
    let overrides = crate::budget_plan::targets(c, key, plan)?;
    let settings = if household {
        crate::budget_targets::Settings::read(c, month, plan, &overrides)?
    } else {
        Default::default()
    };
    let scope = if household { None } else { Some(account) };
    let mut lines = posted_lines(c, month, &cutoff, scope, &settings)?;
    let opening_day:String=c.query_row("SELECT opening_date FROM accounts WHERE id=?1",[account],|r|r.get(0))?;
    let mut q = c.prepare("SELECT id,opening_date FROM accounts WHERE ?1 IS NULL OR id=?1")?;
    let mut scheduled = Vec::new();
    let mut adjusted=Vec::new();
    let mut overlay=Vec::new();
    let mut income=Value::Null;
    for row in q.query_map([scope], |r| {
        Ok((r.get::<_, i64>(0)?, r.get::<_, String>(1)?))
    })? {
        let (id, day) = row?;
        let from=next.max(date(&day)?);
        let base=crate::cashflow::pay::dated(c,id,cut,from,end,0,None)?;
        let active=if id==account && variant!=0 {
            Some(crate::cashflow::pay::dated(c,id,cut,from,end,variant,None)?)
        }else{None};
        if id==account {
            income=active.as_ref().unwrap_or(&base).income.clone();
        }
        if let Some(a)=active{
            adjusted.extend(a.items);
            overlay.extend(a.overlay.into_iter().map(|(_,item)|item));
        }else{
            adjusted.extend(base.items.iter().cloned());
        }
        scheduled.extend(base.items);
    }
    scheduled.sort_by(|a,b|a.event.date.cmp(&b.event.date));
    adjusted.sort_by(|a,b|a.event.date.cmp(&b.event.date));
    for change in changes {
        let day = date(&change.date)?;
        let n = super::cents(&change.amount)?;
        if day < next
            || day > end
            || day < date(&opening_day)?
            || n == 0
            || change.name.trim().is_empty()
            || change.category.trim().is_empty()
            || !matches!(change.flow.as_str(), "Income" | "Expense" | "Auto")
        {
            return Err("Use a nonzero dated change after the cutoff and within the projection, with a name, category and valid flow.".into());
        }
        overlay.push(Item {
            source: "temporary".into(),
            entry_id: None,
            bill_id: 0,
            account,
            category: change.category.trim().into(),
            flow: change.flow.clone(),
            event: Event {
                date: day.to_string(),
                name: change.name.trim().into(),
                cents: n,
            },
        });
    }
    apply_dated(c,&mut lines,month,&scheduled,false)?;
    if variant!=0 {
        // Difference the two complete sets by category. This includes moves
        // across periods, replaced net salary, and actual deposit substitution.
        apply_dated(c,&mut lines,month,&adjusted,true)?;
        for row in lines.values_mut(){
            row.adjustment=row.adjustment.checked_sub(row.scheduled).ok_or("Adjustment overflow")?;
        }
    }
    apply_dated(c,&mut lines,month,&overlay,true)?;
    let anchor = first.min(next).max(date(&opening_day)?);
    let mut baseline = Vec::new();
    let mut compared = Vec::new();
    if anchor <= end {
        let balance=crate::ledger::balance(c,account,&anchor.pred_opt().ok_or("Invalid anchor")?.to_string())?;
        let anchor = anchor.to_string();
        let mut q=c.prepare("SELECT date,payee,cents FROM entries WHERE account_id=?1 AND date BETWEEN ?2 AND ?3 ORDER BY date,id")?;
        let mut cash = q
            .query_map(params![account, anchor, cutoff], |r| {
                Ok(Event {
                    date: r.get(0)?,
                    name: r.get(1)?,
                    cents: r.get(2)?,
                })
            })?
            .collect::<rusqlite::Result<Vec<_>>>()?;
        let mut alternative = cash.clone();
        alternative.extend(
            adjusted
                .iter()
                .filter(|x| x.account == account)
                .map(|x| x.event.clone()),
        );
        cash.extend(
            scheduled
                .iter()
                .filter(|x| x.account == account)
                .map(|x| x.event.clone()),
        );
        let delta: Vec<_> = overlay.iter().map(|x| x.event.clone()).collect();
        baseline = forecast(balance, &anchor, &end.to_string(), &cash, &[])?;
        compared = forecast(balance, &anchor, &end.to_string(), &alternative, &delta)?;
        baseline.retain(|d| d.date.as_str() >= month);
        compared.retain(|d| d.date.as_str() >= month);
    }
    let (review, unclassified): (i64, i64) = c.query_row(
        &format!(
            "WITH postings AS ({}) SELECT count(*) FILTER (WHERE pending_review),
             count(*) FILTER (WHERE unclassified AND display_kind!='transfer')
             FROM postings WHERE (?1 IS NULL OR account_id=?1) AND date BETWEEN ?2 AND ?3",
            crate::inbox::REVIEW_POSTINGS
        ),
        params![scope, month, cutoff],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    let freshness = crate::payday::freshness(c, account, &cutoff)?;
    let latest = &freshness["latest_posting"];
    let reconciled = &freshness["reconciled_through"];
    let later: i64 = c.query_row(
        "SELECT count(*) FROM entries WHERE (?1 IS NULL OR account_id=?1) AND date>?2 AND date<=?3 AND id NOT IN (SELECT entry_id FROM bill_review WHERE entry_id IS NOT NULL)",
        params![scope, cutoff, end.to_string()],
        |r| r.get(0),
    )?;
    let prior = first
        .checked_sub_months(Months::new(1))
        .ok_or("Date overflow")?;
    let prior_end = if cut >= end {
        first.pred_opt().ok_or("Date overflow")?
    } else {
        prior
            .checked_add_days(Days::new(
                cut.signed_duration_since(first).num_days().max(0) as u64,
            ))
            .ok_or("Date overflow")?
            .min(first.pred_opt().ok_or("Date overflow")?)
    };
    let mut prior_totals = BTreeMap::new();
    if cut >= first {
        let mut q=c.prepare("SELECT category,cents FROM budget_postings WHERE (?1 IS NULL OR account_id=?1) AND kind!='transfer' AND date BETWEEN ?2 AND ?3")?;
        for row in q.query_map(
            params![scope, prior.to_string(), prior_end.to_string()],
            |r| Ok((r.get::<_, String>(0)?, r.get::<_, i64>(1)?)),
        )? {
            let (cat, n) = row?;
            line(&mut lines, &cat, n > 0);
            plus(
                prior_totals
                    .entry((cat.to_ascii_lowercase(), n > 0))
                    .or_insert(0),
                n.checked_abs().ok_or("Amount overflow")?,
            )?;
        }
    }
    let posted_count = baseline
        .iter()
        .filter(|d| d.date <= cutoff)
        .map(|d| d.events.len())
        .sum::<usize>();
    let projected_count = baseline
        .iter()
        .filter(|d| d.date > cutoff)
        .map(|d| d.events.len())
        .sum::<usize>();
    let later_postings: i64 = c.query_row(
        "SELECT COUNT(*) FROM entries WHERE account_id=?1 AND date>=?2 AND date>?3 AND date<=?4",
        params![account, month, cutoff, end.to_string()],
        |r| r.get(0),
    )?;
    let cutoff_close = if cutoff >= opening_day {
        Some(crate::ledger::balance(c,account,&cutoff)?)
    } else {
        None
    };
    // Household "later" includes other registers. Only this cash account can
    // invalidate its own projection, and a matched bill is already modelled.
    let unmatched_later: i64 = c.query_row(
        "SELECT count(*) FROM entries e WHERE e.account_id=?1 AND e.date>?2 AND e.date<=?3
         AND NOT EXISTS (SELECT 1 FROM bill_review b WHERE b.account_id=e.account_id AND b.entry_id=e.id)",
        params![account, cutoff, end.to_string()],
        |r| r.get(0),
    )?;
    let summarize = |days: &[Day]| {
        let mut summary = low(days, &cutoff, buffer);
        let future = days.iter().filter(|d| d.date > cutoff);
        let first = future.clone().next();
        let count: usize = future.clone().map(|d| d.events.len()).sum();
        summary["from"] = json!(first.map(|d| &d.date));
        summary["through"] = json!(future.last().map(|d| &d.date));
        summary["event_count"] = json!(count);
        summary["unmatched_later"] = json!(unmatched_later);
        summary["projection_status"] = json!(crate::payday::projection_status(
            &freshness,
            unmatched_later,
            first.is_some(),
            count > 0,
        ));
        summary
    };
    let coverage = json!({"posted_events":posted_count,"forecast_events":projected_count,"later_postings":later_postings,
        "last_posting":latest,"statement_end":reconciled,"opening_date":opening_day,"cutoff_close":cutoff_close});
    let allocation = flow_allocation("Expense", &settings, &lines)?;
    let summary = if household {
        let status = crate::budget_year::status_for(c, &range, as_of)?;
        let totals = crate::budget_year::Totals::for_period(
            &lines,
            &allocation,
            &settings,
            !matches!(status, "future" | "missing"),
        )?;
        Some((status, totals))
    } else {
        None
    };
    let rows:Vec<_>=lines.into_values().map(|r|{let mut expected=r.actual;plus(&mut expected,r.scheduled)?;let base=expected;plus(&mut expected,r.adjustment)?;Ok(json!({"target_layers":r.layers,"target_source":r.layers.source(),"postings":r.postings,"change":r.actual-prior_totals.get(&(r.category.to_ascii_lowercase(),r.flow=="Income")).unwrap_or(&0),"category":r.category,"flow":r.flow,"planned":r.planned,"actual":r.actual,"remaining":r.planned-r.actual,"baseline":base,"projected":expected}))}).collect::<Result<_>>()?;
    let mut workspace = json!({"allocation":allocation,"provenance":{"month":key,"through":cutoff,"scope":if household {"household"} else {"account"},"forecast_account_id":account,"plan_id":plan},"coverage":coverage,"plan_id":plan,"target_overrides":overrides,"freshness":freshness,"unchecked_due":crate::bill_review::recent_count(c,account,cut)?,"rows":rows,"as_of":cutoff,"statement_end":reconciled,"latest_posting":latest,"unreviewed":review,"unclassified":unclassified,"later_entries":later,
        "baseline_summary":summarize(&baseline),"scenario_summary":summarize(&compared),"baseline":baseline,"scenario":compared,"upcoming":adjusted.iter().filter(|x|x.account==account&&x.event.date.as_str()>=month).collect::<Vec<_>>(),"adjustments":overlay});
    workspace["income"]=income;
    if let Some((status, totals)) = summary {
        workspace["totals"] = json!(totals);
        workspace["actual_status"] = json!(status);
        workspace["period"] = json!(range);
        workspace["provenance"]["from"] = json!(range.start);
        workspace["provenance"]["end"] = json!(range.end);
        workspace["provenance"]["anchor_day"] = json!(anchor_day);
    }
    Ok(workspace)
}
