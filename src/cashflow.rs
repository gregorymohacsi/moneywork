//! Desktop cash planner. All projections are read-only. Explicit writes attach
//! assumptions to existing cash scenarios or freeze a dated spending forecast.
use crate::{
    Result,
    budget::plus,
    cents, date, get_i, get_str,
};
use chrono::{Datelike, Duration, Months, NaiveDate};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeMap;
mod history;
pub(crate) mod nz;
pub(crate) mod pay;
mod programme;
#[cfg(test)]
mod tests;

#[derive(Deserialize, Serialize, Clone)]
#[serde(deny_unknown_fields)]
struct Assumptions {
    #[serde(default)]
    annual: i64,
    #[serde(default)]
    replace: Option<crate::schedule::Schedule>,
    percent: i64,
    salary: i64,
    pay_day: u32,
    peer: i64,
    transfer: String,
    transfer_day: u32,
}
impl Default for Assumptions {
    fn default() -> Self {
        Self {
            annual: 0,
            replace: None,
            percent: 100,
            salary: 0,
            pay_day: 1,
            peer: 0,
            transfer: "0".into(),
            transfer_day: 1,
        }
    }
}
fn cash(c: &Connection, id: i64) -> Result<(String, String)> {
    Ok(c.query_row("SELECT name,opening_date FROM accounts WHERE id=?1 AND kind IN ('Everyday','Cash','Savings')",[id],|r|Ok((r.get(0)?,r.get(1)?))).optional()?.ok_or("Choose a cash account.")?)
}
impl Assumptions {
    fn load(c: &Connection, id: i64, variant: i64) -> Result<Self> {
        if variant == 0 {
            return Ok(Self::default());
        }
        c.query_row(
            "SELECT 1 FROM scenarios WHERE account_id=?1 AND id=?2",
            params![id, variant],
            |_| Ok(()),
        )?;
        if c.table_exists(None, "cash_assumptions")?
            && let Some(raw) = c
                .query_row(
                    "SELECT settings FROM cash_assumptions WHERE scenario=?1",
                    [variant],
                    |r| r.get::<_, String>(0),
                )
                .optional()?
        {
            return Ok(serde_json::from_str(&raw)?);
        }
        Ok(Self::default())
    }
    fn budget(&self, c: &Connection) -> Result<Option<(i32, Vec<i64>)>> {
        if self.annual == 0 {
            return Ok(None);
        }
        let year: i32 = c.query_row(
            "SELECT year FROM year_plans WHERE id=?1",
            [self.annual],
            |r| r.get(0),
        )?;
        let plan = crate::year_plans::list(c, year)?
            .into_iter()
            .find(|p| p.id == self.annual)
            .ok_or("Choose an existing annual budget.")?;
        Ok(Some((year, plan.ids)))
    }
    fn validate(&self, c: &Connection, id: i64) -> Result<Option<crate::year_pay::Model>> {
        if self.salary != 0 { crate::currency::require_nz(c)?; }
        if !(0..=500).contains(&self.percent)
            || !(1..=31).contains(&self.pay_day)
            || !(1..=31).contains(&self.transfer_day)
        {
            return Err("Use 0–500% of the remaining budget and day numbers from 1 to 31.".into());
        }
        let amount = cents(&self.transfer)?;
        if amount < 0 || (amount == 0) != (self.peer == 0) || self.peer == id {
            return Err(
                "Enter a positive monthly transfer to another account, or choose None with zero."
                    .into(),
            );
        }
        if self.peer != 0 {
            cash(c, self.peer)?;
        }
        if let Some(rule) = &self.replace
            && (self.salary == 0
                || rule.cents <= 0
                || !rule.frequency.starts_with("monthly")
                || !crate::schedule::list(c, id)?.contains(rule))
        {
            return Err("The linked monthly pay rule changed. Edit the scenario and choose the salary rule again.".into());
        }
        if self.salary == 0 {
            return Ok(None);
        }
        let model = crate::year_plans::list(c, 2027)?
            .into_iter()
            .find(|x| x.id == self.salary)
            .and_then(|x| x.salary)
            .ok_or("Choose an existing 2027 salary version.")?;
        if model.salary.len() != 12 || model.salary.iter().any(|n| *n < 0) {
            return Err("Review the saved salary model.".into());
        }
        Ok(Some(model))
    }
}
fn save(c: &Connection, id: i64, v: &Value) -> Result<Value> {
    let a: Assumptions = serde_json::from_value(v["settings"].clone())?;
    a.validate(c, id)?;
    a.budget(c)?;
    let name = get_str(v, "name")?.trim();
    if name.is_empty() || name.eq_ignore_ascii_case("Baseline") {
        return Err("Give the scenario a distinct name.".into());
    }
    let mut variant = get_i(v, "variant")?;
    if variant == 0 {
        c.execute("INSERT INTO scenarios(account_id,name) VALUES(?1,?2)", params![id,name])?;
        variant = c.last_insert_rowid();
    } else if c.execute(
        "UPDATE scenarios SET name=?1,revision=revision+1 WHERE id=?2 AND account_id=?3 AND revision=?4",
        params![name,variant,id,get_i(v,"revision")?],
    )? != 1 {
        return Err("Scenario changed. Reopen the forecast.".into());
    }
    c.execute_batch("CREATE TABLE IF NOT EXISTS cash_assumptions(scenario INTEGER PRIMARY KEY REFERENCES scenarios(id) ON DELETE CASCADE, settings TEXT NOT NULL)")?;
    c.execute("INSERT INTO cash_assumptions VALUES(?1,?2) ON CONFLICT(scenario) DO UPDATE SET settings=excluded.settings",params![variant,serde_json::to_string(&a)?])?;
    Ok(json!({"id":variant}))
}
pub fn command(db: &mut Connection, v: &Value) -> Result<Value> {
    let id = get_i(v, "id")?;
    let tx = db.transaction()?;
    let c = &*tx;
    cash(c, id)?;
    let answer = match get_str(v, "command")? {
        name if name.starts_with("programme_") => programme::command(c, id, v, name)?,
        "cash_options" => {
            let mut options = vec![
                json!({"name":"Baseline","id":0,"revision":0,"settings":Assumptions::default()}),
            ];
            let mut q = c.prepare(
                "SELECT id,name,revision FROM scenarios WHERE account_id=?1 ORDER BY name",
            )?;
            let mut rows = q.query([id])?;
            while let Some(r) = rows.next()? {
                let s: i64 = r.get(0)?;
                options.push(json!({"id":s,"name":r.get::<_,String>(1)?,"revision":r.get::<_,i64>(2)?,"settings":Assumptions::load(c,id,s)?}));
            }
            let mut plans = vec![];
            if c.table_exists(None, "year_plans")? {
                let mut q =
                    c.prepare("SELECT id,year,name FROM year_plans ORDER BY year DESC,name")?;
                let mut rows = q.query([])?;
                while let Some(r) = rows.next()? {
                    plans.push(json!({"id":r.get::<_,i64>(0)?,"name":format!("{} · {}",r.get::<_,i32>(1)?,r.get::<_,String>(2)?)}));
                }
            }
            let salaries: Vec<_> = crate::year_plans::list(c, 2027)?
                .into_iter()
                .filter(|p| p.salary.is_some())
                .map(|p| json!({"id":p.id,"name":p.name}))
                .collect();
            let rules: Vec<_> = crate::schedule::list(c, id)?
                .into_iter()
                .filter(|s| s.cents > 0)
                .collect();
            let payroll = pay::rules(c, id)?;
            let default_pay = if let [rule] = payroll.as_slice() { rule.id } else { 0 };
            json!({"options":options,"plans":plans,"salaries":salaries,"pay":rules,"default_pay":default_pay,"history":history::list(c,id)?})
        }
        "cash_assumptions" => save(c, id, v)?,
        "cash_variance" => history::compare(c, id, v)?,
        cmd => {
            let scope: Scope = serde_json::from_value(v["scope"].clone())?;
            let forecast = project(c, id, &scope)?;
            if cmd == "cash_capture" {
                history::capture(c, id, v, &scope, &forecast)?
            } else {
                forecast
            }
        }
    };
    tx.commit()?;
    Ok(answer)
}

#[derive(Deserialize, Serialize, Clone)]
#[serde(deny_unknown_fields)]
pub(crate) struct Scope {
    cut: NaiveDate,
    period: u32,
    buffer: String,
    accounts: Vec<i64>,
    pay: i64,
    work: i32,
    left: i64,
    right: i64,
}
#[derive(Serialize, Clone)]
struct Movement {
    day: NaiveDate,
    account: i64,
    kind: String,
    name: String,
    category: String,
    amount: i64,
    due: NaiveDate,
    #[serde(skip)]
    pay: bool,
    #[serde(skip)]
    evidence: Option<Value>,
}
impl Movement {
    fn transfer(&self) -> bool {
        self.category.eq_ignore_ascii_case("Transfer")
    }
}
fn first(day: NaiveDate) -> NaiveDate {
    day.with_day(1).unwrap()
}
fn last(day: NaiveDate) -> NaiveDate {
    first(day) + Months::new(1) - Duration::days(1)
}
fn at(month: NaiveDate, d: u32) -> NaiveDate {
    month.with_day(d).unwrap_or_else(|| last(month))
}
fn bounds(c: &Connection, id: i64, s: &Scope) -> Result<(NaiveDate, i64, BTreeMap<i64, i64>)> {
    let buffer = cents(&s.buffer)?;
    if s.work != 0 { crate::currency::require_nz(c)?; }
    if !(1900..=9993).contains(&s.cut.year()) || buffer < 0 || !(-1..=1).contains(&s.work) {
        return Err("Check cutoff, working day and nonnegative buffer.".into());
    }
    let end = match s.period {
        30 | 60 | 90 | 92 | 180 => s.cut + Duration::days(s.period.into()),
        1..=5 => s.cut + Months::new(s.period * 12),
        _ => return Err("Choose 30 days to five years.".into()),
    };
    let mut opening = BTreeMap::new();
    for &a in &s.accounts {
        if date(&cash(c, a)?.1)? > s.cut
            || opening
                .insert(
                    a,
                    crate::ledger::balance(c, a, &s.cut.to_string())?,
                )
                .is_some()
        {
            return Err("Select each account once and choose a cutoff after opening.".into());
        }
    }
    if !opening.contains_key(&id) {
        return Err("Include the funding account.".into());
    }
    if s.pay != 0
        && !crate::schedule::list(c, id)?
            .iter()
            .any(|x| x.id == s.pay && x.cents > 0)
    {
        return Err("Choose a current payday rule.".into());
    }
    Ok((end, buffer, opening))
}
pub(crate) fn project(c: &Connection, id: i64, s: &Scope) -> Result<Value> {
    let (end, buffer, opening) = bounds(c, id, s)?;
    let run = |variant| -> Result<Series> {
        // Include the next monthly payday even when the chart ends a few days earlier.
        let (rows, income) = movements_with(c, id, s, variant, end.max(s.cut + Duration::days(40)),None)?;
        let mut series=calculate(c, id, s, variant, end, buffer, &opening, rows)?;
        series.summary["income"]=income;
        Ok(series)
    };
    let b = run(s.right)?;
    let a = if s.left == s.right {
        None
    } else {
        Some(run(s.left)?)
    };
    let reference = a.as_ref().unwrap_or(&b);
    let mut days = vec![];
    for (i, (x, y)) in reference.days.iter().zip(&b.days).enumerate() {
        days.push(json!([
            s.cut + Duration::days(i as i64 + 1),
            x,
            y,
            y.checked_sub(*x).ok_or("Variance overflow")?
        ]));
    }
    Ok(
        json!({"days":days,"reference":reference.summary,"active":b.summary,"rows":b.rows,"accounts":b.accounts,"buffer":buffer}),
    )
}

// Use complete calendar months for budget coverage, even for a 30-day chart
// ending before a large bill. Keep existing occurrence keys before adjusting.
fn movements(
    c: &Connection,
    id: i64,
    s: &Scope,
    variant: i64,
    end: NaiveDate,
) -> Result<Vec<Movement>> {
    Ok(movements_with(c, id, s, variant, end, None)?.0)
}

fn movements_with(
    c: &Connection,
    id: i64,
    s: &Scope,
    variant: i64,
    end: NaiveDate,
    employment: Option<&programme::Employment>,
) -> Result<(Vec<Movement>,Value)> {
    let mut settings = Assumptions::load(c, id, variant)?;
    let salary = match employment {
        Some(job) => Some(job.apply(c, id, &mut settings)?),
        None => settings.validate(c, id)?,
    };
    let plan = settings.budget(c)?;
    let mut income=Value::Null;
    let mut overlay=vec![];
    let mut scenario_pay=std::collections::BTreeSet::new();
    let start = s.cut.succ_opt().unwrap();
    let until = last(end);
    let pad = Duration::days(7);
    let mut rows = Vec::new();
    let mut actual = BTreeMap::<_, Vec<usize>>::new();
    // A prepayment or deferral consumes the original month's target once.
    // The cash register and spending history still use the posted date.
    let mut due_month = BTreeMap::new();
    let mut links = c.prepare(
        "SELECT entry_id,due FROM bill_review WHERE entry_id IS NOT NULL
        AND due BETWEEN ?1 AND ?2",
    )?;
    let mut matched = links.query(params![
        (first(start) - Duration::days(31)).to_string(),
        (until + Duration::days(31)).to_string()
    ])?;
    while let Some(row) = matched.next()? {
        due_month.insert(
            row.get::<_, i64>(0)?,
            first(date(&row.get::<_, String>(1)?)?),
        );
    }
    let mut q=c.prepare("SELECT e.account_id,e.date,e.payee,e.cents,e.display_category,e.kind,e.id,b.entry_id,b.source,b.bill_id,b.due FROM display_postings e LEFT JOIN bill_review b ON b.entry_id=e.id WHERE e.date BETWEEN ?1 AND ?2 ORDER BY e.date,e.id")?;
    let mut posted = q.query(params![(start - pad).to_string(), until.to_string()])?;
    while let Some(r) = posted.next()? {
        let account = r.get(0)?;
        let day = date(&r.get::<_, String>(1)?)?;
        let name: String = r.get(2)?;
        let amount: i64 = r.get(3)?;
        let kind: String = r.get(5)?;
        let matched = r.get::<_, Option<i64>>(7)?.is_some();
        let pay = account == id
            && s.pay != 0
            && r.get::<_, Option<String>>(8)?.as_deref() == Some("recurring")
            && r.get::<_, Option<i64>>(9)? == Some(s.pay);
        if !matched {
            actual
                .entry((account, day, amount, name.trim().to_ascii_lowercase()))
                .or_default()
                .push(rows.len());
        }
        rows.push(Movement {
            account,
            day,
            name,
            category: if kind == "transfer" {
                "Transfer".into()
            } else {
                r.get(4)?
            },
            amount,
            kind: match kind.as_str() {
                "transfer" => "Transfer",
                "loan_payment" => "Loan",
                _ if matched => "Matched",
                _ => "Posted",
            }
            .into(),
            due: if matched {
                date(&r.get::<_, String>(10)?)?
            } else {
                day
            },
            pay,
            evidence: Some(
                json!({"source":"matched","entry_id":r.get::<_,i64>(6)?,"cents":amount}),
            ),
        });
    }
    let mut q = c.prepare("SELECT id,opening_date FROM accounts ORDER BY id")?;
    let mut accounts = q.query([])?;
    while let Some(r) = accounts.next()? {
        let account: i64 = r.get(0)?;
        let open = date(&r.get::<_, String>(1)?)?;
        let from = (if s.work > 0 { start - pad } else { start }).max(open);
        let to = if s.work < 0 { until + pad } else { until };
        if from > to {
            continue;
        }
        let default=Assumptions::default();
        let primary=account==id;
        let resolved=pay::resolve(c,account,s.cut,from,to,if primary{variant}else{0},None,
            if primary{&settings}else{&default},if primary{salary.as_ref()}else{None},
            if primary{s.pay}else{0},s.work)?;
        let moved=resolved.moved;
        if primary {
            income=resolved.income;
            overlay=resolved.overlay;
            scenario_pay=resolved.pay.clone();
            for item in &resolved.items {
                if let Some(entry)=item.entry_id
                    && resolved.pay.contains(&(item.source.clone(),item.bill_id,item.event.date.clone()))
                    && let Some(row)=rows.iter_mut().find(|row|row.account==id && row.evidence.as_ref().is_some_and(|e|e["entry_id"]==entry)) {
                        row.pay=true;
                    }
            }
        }
        for i in resolved.items.into_iter().filter(|i|i.entry_id.is_none()) {
            let original = moved.get(&(i.source.clone(), i.bill_id, i.event.date.clone()));
            let due = date(original.unwrap_or(&i.event.date))?;
            let day = if original.is_some() || i.source.starts_with("reserve_") {
                date(&i.event.date)?
            } else {
                nz::adjust(due, s.work)?
            };
            if day < start || (day > until && due > until) || day < open {
                continue;
            }
            let pay = primary && resolved.pay.contains(&(i.source.clone(),i.bill_id,i.event.date.clone()));
            let amount = i.event.cents;
            let mut evidence = json!(i);
            evidence["original_date"] = json!(due);
            let kind = if i.source.starts_with("reserve_") {
                "Reserved"
            } else if i.source=="estimated_pay" {
                "Est. net pay"
            } else if i.source=="model_pay" || (i.source=="recurring" && primary && settings.replace.as_ref().is_some_and(|s|s.id==i.bill_id) && due.year()==2027){
                "Salary"
            } else if original.is_some() {
                "Moved"
            } else if day != due {
                "NZ adjusted"
            } else if i.source == "once" {
                "One-off"
            } else {
                "Recurring"
            };
            let row = Movement {
                account,
                day,
                due,
                amount,
                pay,
                kind: kind.into(),
                category: i.category,
                name: i.event.name,
                evidence: Some(evidence),
            };
            // Never infer a match from price alone. Pair exact unlinked copies
            // one for one, without writing a decision into the bill review.
            let mut found = false;
            for (key_day, expected) in [
                (day, row.amount),
                (due, row.amount),
                (day, amount),
                (due, amount),
            ] {
                let key = (
                    account,
                    key_day,
                    expected,
                    row.name.trim().to_ascii_lowercase(),
                );
                if let Some(index) = actual.get_mut(&key).and_then(Vec::pop) {
                    rows[index].pay |= pay;
                    rows[index].due = due;
                    if let Some(entry) = rows[index]
                        .evidence
                        .as_ref()
                        .and_then(|v| v["entry_id"].as_i64())
                    {
                        due_month.insert(entry, first(due));
                    }
                    rows[index].kind = "Posted ≈ bill".into();
                    found = true;
                    break;
                }
            }
            if found {
                continue;
            }
            rows.push(row);
        }
    }
    for (_, item) in overlay {
        let is_pay=scenario_pay.contains(&(item.source.clone(),item.bill_id,item.event.date.clone()));
        let day = date(&item.event.date)?;
        rows.push(Movement {
            day,
            due: day,
            account: id,
            kind: "Adjustment".into(),
            amount: item.event.cents,
            category: item.category,
            name: item.event.name,
            pay: is_pay,
            evidence: None,
        });
    }
    let mut month = first(start - pad);
    while month <= until + pad {
        if settings.peer != 0 {
            let due = at(month, settings.transfer_day);
            let day = nz::adjust(due, s.work)?;
            if day >= start && day <= until {
                let amount = cents(&settings.transfer)?;
                let (target, opened) = cash(c, settings.peer)?;
                if date(&opened)? > day {
                    return Err("Transfer precedes account opening.".into());
                }
                let paired:bool=c.query_row("SELECT EXISTS(SELECT 1 FROM entries a JOIN entries b ON a.transfer_ref=b.id WHERE a.kind='transfer' AND a.account_id=?1 AND b.account_id=?2 AND a.date=?3 AND a.cents=?4)",params![id,settings.peer,day.to_string(),-amount],|r|r.get(0))?;
                if !paired {
                    for (account, n, name) in [
                        (id, -amount, format!("To {target}")),
                        (settings.peer, amount, format!("From {}", cash(c, id)?.0)),
                    ] {
                        rows.push(Movement {
                            day,
                            due,
                            account,
                            amount: n,
                            name,
                            category: "Transfer".into(),
                            kind: "Transfer".into(),
                            pay: false,
                            evidence: None,
                        });
                    }
                }
            }
        }
        month = month + Months::new(1);
    }
    rows.retain(|r| r.day >= start && r.amount != 0);
    // Budget allocations include every account and every split share. Posted
    // cash appears once above. Transfers and loan principal use no expense room.
    let mut covered = BTreeMap::new();
    for p in crate::spending::activity(
        c,
        None,
        &(first(start) - Duration::days(31)).to_string(),
        &(until + Duration::days(31)).to_string(),
        None,
    )? {
        if p.cents < 0 {
            plus(
                covered
                    .entry((
                        due_month
                            .get(&p.entry_id)
                            .copied()
                            .unwrap_or(first(date(&p.date)?)),
                        p.category.to_ascii_lowercase(),
                    ))
                    .or_default(),
                p.cents.checked_neg().ok_or("Spending overflow")?,
            )?;
        }
    }
    for row in &rows {
        if row.amount < 0
            && !row.transfer()
            && row
                .evidence
                .as_ref()
                .is_none_or(|v| v["source"] != "matched")
        {
            plus(
                covered
                    .entry((first(row.due), row.category.to_ascii_lowercase()))
                    .or_default(),
                row.amount.checked_neg().ok_or("Outflow overflow")?,
            )?;
        }
    }
    month = first(start);
    while month <= until {
        let member = plan
            .as_ref()
            .filter(|(year, _)| *year == month.year())
            .map_or(0, |(_, ids)| ids[month.month0() as usize]);
        let overrides = crate::budget_plan::targets(c, &month.to_string(), member)?;
        let targets =
            crate::budget_targets::Settings::read(c, &month.to_string(), member, &overrides)?;
        let beginning = month.max(start);
        let count = (last(month) - beginning).num_days() + 1;
        for ((key, income), (category, layers)) in targets.categories {
            if income {
                continue;
            }
            let rest = layers
                .effective()
                .unwrap_or(0)
                .saturating_sub(*covered.get(&(month, key)).unwrap_or(&0))
                .max(0);
            let total =
                i64::try_from((i128::from(rest) * i128::from(settings.percent) + 50) / 100)?;
            // Reserve in seven-day portions in advance. Cumulative division
            // carries residual cents to the final partial week.
            let mut previous = 0;
            for offset in (0..count).step_by(7) {
                let so_far = (i128::from(total) * i128::from((offset + 7).min(count))
                    / i128::from(count)) as i64;
                let day = beginning + Duration::days(offset);
                if so_far != previous {
                    rows.push(Movement {
                        day,
                        due: day,
                        account: id,
                        amount: previous - so_far,
                        name: format!("Allowance · {} days", (count - offset).min(7)),
                        category: category.clone(),
                        kind: "Budget".into(),
                        pay: false,
                        evidence: None,
                    });
                }
                previous = so_far;
            }
        }
        month = month + Months::new(1);
    }
    rows.retain(|r| r.day <= end && s.accounts.contains(&r.account));
    rows.sort_by_key(|r| (r.day, r.account));
    Ok((rows,income))
}

struct Series {
    days: Vec<i64>,
    summary: Value,
    rows: Vec<Value>,
    accounts: Vec<Value>,
}

fn spending_room(
    c: &Connection,
    id: i64,
    s: &Scope,
    variant: i64,
    balance: i64,
    buffer: i64,
    rows: &[Movement],
) -> Result<Value> {
    let Some(payday) = rows.iter().find(|r| r.pay).map(|r| r.day) else {
        return Ok(json!({"reason":if s.pay==0{"Choose a payday"}else{"No payday in period"}}));
    };
    let mut evidence = vec![];
    let mut reserved = 0;
    for row in rows
        .iter()
        .take_while(|r| r.day < payday)
        .filter(|r| r.account == id && r.amount < 0)
    {
        plus(
            &mut reserved,
            row.amount.checked_neg().ok_or("Outflow overflow")?,
        )?;
        if let Some(item) = &row.evidence {
            evidence.push(item.clone());
        }
    }
    let cut = s.cut.to_string();
    let status = crate::payday::estimate(c, id, &cut, &payday.to_string(), &s.buffer, variant)?;
    let goals = crate::reserves::impact(c, id, &cut, &evidence, None)?;
    let holds = (goals.held - goals.offset).checked_add(crate::get_i(&status,"bank_holds_cents")?).ok_or("Hold overflow")?;
    // Use the same closing-balance series as the graph, including receipts
    // and any explicitly modelled budget allowances. Only the funding
    // account can supply this spending room.
    let (mut close,mut low,mut limiting)=(balance,balance,s.cut);
    let mut budget_reserve=0;
    let mut daily_changes=BTreeMap::new();
    for movement in rows.iter().filter(|m|m.account==id && m.day<payday){
        plus(daily_changes.entry(movement.day).or_insert(0),movement.amount)?;
        if movement.kind=="Budget" {
            plus(&mut budget_reserve,movement.amount.checked_neg().ok_or("Allowance overflow")?)?;
        }
    }
    for (day,change) in daily_changes{
        plus(&mut close,change)?;
        if close<low{ low=close;limiting=day; }
    }
    let margin=crate::payday::spendable(low,buffer,holds)?;
    let reason = if goals.needs_review {
        "review_goal_link"
    } else {
        status["margin_status"].as_str().unwrap_or("unknown")
    };
    let available = (reason == "estimate_only").then_some(margin.max(0));
    Ok(
        json!({"date":payday,"safe":available,"limit_day":limiting,"allowances":budget_reserve,"margin":margin,"reserved":reserved,"holds":holds,"reason":reason.replace('_'," ")}),
    )
}

#[allow(clippy::too_many_arguments)]
fn calculate(
    c: &Connection,
    id: i64,
    s: &Scope,
    variant: i64,
    end: NaiveDate,
    buffer: i64,
    opening: &BTreeMap<i64, i64>,
    rows: Vec<Movement>,
) -> Result<Series> {
    let room = spending_room(c, id, s, variant, opening[&id], buffer, &rows)?;
    let mut series = daily(s, end, buffer, opening, rows)?;
    series.summary["room"] = room;
    Ok(series)
}

// The programme shares closing balances and posting order without needing
// the separate, payday-specific spending-room estimate.
fn daily(
    s: &Scope,
    end: NaiveDate,
    buffer: i64,
    opening: &BTreeMap<i64, i64>,
    rows: Vec<Movement>,
) -> Result<Series> {
    let mut balances = opening.clone();
    let mut total = 0;
    for &n in opening.values() {
        plus(&mut total, n)?;
    }
    let initial = total;
    let mut days = vec![];
    let mut register = vec![];
    let mut accounts = vec![];
    let mut rows = rows.into_iter().peekable();
    let mut below = 0;
    let mut negative = 0;
    let mut low = None;
    let mut breach = None;
    let mut estimated_matches = 0;
    let mut account_low = None;
    for day in s
        .cut
        .succ_opt()
        .unwrap()
        .iter_days()
        .take_while(|d| *d <= end)
    {
        while rows.peek().is_some_and(|r| r.day == day) {
            let r = rows.next().unwrap();
            if r.kind == "Posted ≈ bill" {
                estimated_matches += 1;
            }
            let account = balances.get_mut(&r.account).ok_or("Missing account")?;
            plus(account, r.amount)?;
            plus(&mut total, r.amount)?;
            register.push(json!([
                r.day,
                r.account,
                r.kind,
                r.name,
                r.category,
                r.amount,
                account,
                total,
                r.due,
                r.evidence
                    .as_ref()
                    .is_some_and(|v| v["source"] == "matched")
            ]));
        }
        if total < buffer {
            below += 1;
            breach.get_or_insert(day);
        }
        if total < 0 {
            negative += 1;
        }
        if low.is_none_or(|(n, _)| total < n) {
            low = Some((total, day));
        }
        for (&a, &n) in &balances {
            if n < 0 && account_low.is_none_or(|(_, low, _)| n < low) {
                account_low = Some((a, n, day));
            }
        }
        days.push(total);
        accounts.push(json!(
            s.accounts.iter().map(|a| balances[a]).collect::<Vec<_>>()
        ));
    }
    let (minimum, when) = low.ok_or("Missing dates")?;
    let summary = json!({"opening":initial,"low":minimum,"when":when,"close":total,"below":below,"negative":negative,"first":breach,"matches":estimated_matches,"account_low":account_low});
    Ok(Series {
        days,
        summary,
        rows: register,
        accounts,
    })
}
