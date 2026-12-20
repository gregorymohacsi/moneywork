//! Account-local daily closes and inclusive spans. Both the calendar and its
//! range index are derived within one read transaction, never from UI rows.
use crate::{Day, Result, budget, date};
use chrono::Datelike;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeMap;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Scope {
    from: String,
    through: String,
    as_of: Option<String>,
    manual: Option<Manual>,
    #[serde(default)]
    scenario_id: i64,
    #[serde(default)]
    include_ranges: bool,
}

#[derive(Deserialize, Serialize)]
#[serde(deny_unknown_fields)]
struct Manual {
    start: String,
    opening_cents: i64,
}

#[derive(Clone, Serialize)]
struct Totals {
    opening_cents: i64,
    inflow_cents: i64,
    outflow_cents: i64,
    net_cents: i64,
    closing_cents: i64,
    low_cents: i64,
    low_date: String,
    event_count: usize,
}

#[derive(Clone, Serialize)]
struct Span {
    // The posted prefix is already in each full path. Never sum these rows.
    posted: Option<Totals>,
    baseline: Totals,
    scenario: Option<Totals>,
    adjustment_in_cents: i64,
    adjustment_out_cents: i64,
}

#[derive(Serialize)]
pub struct Calendar {
    account_id: i64,
    currency: &'static str,
    from: String,
    through: String,
    as_of: Option<String>,
    manual: Option<Manual>,
    scenario_id: i64,
    coverage: Value,
    income: Value,
    // Null if any part of the requested interval predates the account.
    totals: Option<Span>,
    #[serde(skip_serializing_if = "BTreeMap::is_empty")]
    ranges: BTreeMap<String, Span>,
    baseline: Vec<Day>,
    scenario: Vec<Day>,
    postings: Vec<Value>,
    adjustments: Vec<Value>,
}

#[derive(Default, Clone, Copy)]
struct Flows {
    incoming: i128,
    outgoing: i128,
}
impl Flows {
    fn add(&mut self, n: i64) {
        if n >= 0 {
            self.incoming += i128::from(n);
        } else {
            self.outgoing -= i128::from(n);
        }
    }
}
impl Totals {
    fn extend(previous: Option<&Self>, day: &Day, flow: Flows) -> Result<Self> {
        let open = (i128::from(day.balance) - flow.incoming + flow.outgoing).try_into()?;
        let mut total = previous.cloned().unwrap_or_else(|| Self {
            opening_cents: open,
            closing_cents: open,
            net_cents: 0,
            inflow_cents: 0,
            outflow_cents: 0,
            low_cents: day.balance,
            low_date: day.date.clone(),
            event_count: 0,
        });
        if total.closing_cents != open {
            return Err("Inconsistent calendar balances.".into());
        }
        total.inflow_cents = (i128::from(total.inflow_cents) + flow.incoming).try_into()?;
        total.outflow_cents = (i128::from(total.outflow_cents) + flow.outgoing).try_into()?;
        total.net_cents = total.inflow_cents - total.outflow_cents;
        total.closing_cents = day.balance;
        total.event_count += day.events.len();
        if day.balance < total.low_cents {
            total.low_cents = day.balance;
            total.low_date = day.date.clone();
        }
        Ok(total)
    }
}

// Index short spans only. Longer ranges request exact totals on selection.
// Keyboard repeats and hover require no child processes or floating-point math.
fn summarize(cal: &mut Calendar, index: bool) -> Result<()> {
    let daily = |days: &[Day]| {
        days.iter()
            .map(|day| {
                let mut flow = Flows::default();
                for event in &day.events {
                    flow.add(event.cents);
                }
                flow
            })
            .collect::<Vec<_>>()
    };
    let base = daily(&cal.baseline);
    let alt = daily(&cal.scenario);
    let mut changes = BTreeMap::<&str, Flows>::new();
    for item in &cal.adjustments {
        changes
            .entry(item["date"].as_str().ok_or("Missing change date")?)
            .or_default()
            .add(item["cents"].as_i64().ok_or("Missing change amount")?);
    }
    for start in 0..if index { base.len() } else { base.len().min(1) } {
        let mut path = None;
        let mut alternative = None;
        let mut posted = None;
        let mut delta = Flows::default();
        for end in start..base.len() {
            let day = &cal.baseline[end];
            path = Some(Totals::extend(path.as_ref(), day, base[end])?);
            if cal.scenario_id != 0 {
                alternative = Some(Totals::extend(
                    alternative.as_ref(),
                    &cal.scenario[end],
                    alt[end],
                )?);
            }
            if cal.as_of.as_ref().is_some_and(|cut| &day.date <= cut) {
                posted = path.clone();
            }
            if let Some(flow) = changes.get(day.date.as_str()) {
                delta.incoming += flow.incoming;
                delta.outgoing += flow.outgoing;
            }
            let first = &cal.baseline[start].date;
            let whole = first == &cal.from && day.date == cal.through;
            if index || whole {
                let span = Span {
                    posted: posted.clone(),
                    baseline: path.clone().unwrap(),
                    scenario: alternative.clone(),
                    adjustment_in_cents: delta.incoming.try_into()?,
                    adjustment_out_cents: delta.outgoing.try_into()?,
                };
                if whole {
                    cal.totals = Some(span.clone());
                }
                if index {
                    cal.ranges.insert(format!("{first}/{}", day.date), span);
                }
            }
        }
    }
    Ok(())
}

pub fn read(c: &Connection, account: i64, scope: Scope) -> Result<Calendar> {
    let Scope {
        mut from,
        mut through,
        as_of,
        manual,
        scenario_id,
        include_ranges,
    } = scope;
    if date(&from)? > date(&through)? {
        std::mem::swap(&mut from, &mut through);
    }
    let first = date(&from)?.with_day(1).ok_or("Invalid month")?;
    let span=(date(&through)?-date(&from)?).num_days()+1;
    if span>3660 {
        return Err("Choose up to ten years of dates.".into());
    }
    if c.query_row("SELECT EXISTS(SELECT 1 FROM bill_review b LEFT JOIN entries e ON e.id=b.entry_id
        WHERE b.account_id=?1 AND b.entry_id IS NOT NULL AND (e.account_id IS NULL OR e.account_id<>b.account_id))",
        [account], |r| r.get::<_,bool>(0))? {return Err("Invalid account link in bill review.".into());}
    let mut data = match (&as_of, &manual) {
        (Some(cut), None) => budget::calendar(c,account,&from,&through,cut,scenario_id)?,
        (None, Some(model)) => {
            let start = date(&model.start)?;
            if start.day() != 1 || start > first || (date(&through)? - start).num_days() > 3660 {
                return Err(
                    "Manual forecast needs a valid first-of-month opening within ten years.".into(),
                );
            }
            crate::manual_forecast(
                c,
                &json!({"id":account,"start":model.start,"end":through,
                "opening":model.opening_cents,"scenario_id":scenario_id}),
            )?
        }
        _ => return Err("Choose a posted cutoff or a manual opening.".into()),
    };
    let filter = |raw: Value| -> Result<Vec<Day>> {
        let mut days: Vec<Day> = serde_json::from_value(raw)?;
        days.retain(|day| day.date >= from && day.date <= through);
        Ok(days)
    };
    let baseline = filter(data["baseline"].take())?;
    let scenario = filter(data["scenario"].take())?;
    if !baseline
        .iter()
        .map(|d| &d.date)
        .eq(scenario.iter().map(|d| &d.date))
    {
        return Err("Calendar paths do not cover identical days.".into());
    }
    let mut postings = Vec::new();
    let mut change_start = date(&from)?;
    if let Some(cut) = &as_of {
        let mut q=c.prepare("SELECT id,date,payee,cents FROM entries WHERE account_id=?1 AND date BETWEEN ?2 AND ?3 AND date<=?4 ORDER BY date,id")?;
        postings=q.query_map(params![account,from,through,cut],|r| Ok(json!({
            "entry_id":r.get::<_,i64>(0)?,"date":r.get::<_,String>(1)?,"name":r.get::<_,String>(2)?,"cents":r.get::<_,i64>(3)?
        })))?.collect::<rusqlite::Result<Vec<_>>>()?;
        change_start = change_start
            .max(date(cut)?.succ_opt().ok_or("Invalid cutoff")?)
            .max(date(
                data["coverage"]["opening_date"]
                    .as_str()
                    .ok_or("Missing opening date")?,
            )?);
    }
    let adjustments=crate::cashflow::pay::dated(c,account,as_of.as_deref().map(date).transpose()?.unwrap_or(first.pred_opt().ok_or("Invalid date")?),change_start,date(&through)?,scenario_id,None)?.overlay
        .into_iter().map(|(id,item)|json!({"change_id":id,"date":item.event.date,"name":item.event.name,"cents":item.event.cents})).collect();
    let mut cal = Calendar {
        account_id: account,
        currency: crate::currency::code(c)?,
        from,
        through,
        as_of,
        manual,
        scenario_id,
        coverage: data["coverage"].take(),
        income: data["income"].take(),
        totals: None,
        ranges: BTreeMap::new(),
        baseline,
        scenario,
        postings,
        adjustments,
    };
    summarize(&mut cal, include_ranges && span<=42)?;
    Ok(cal)
}
