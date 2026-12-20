//! A programme is a named overlay on a cash forecast. Reads and scheduling
//! never write the ledger. Only explicit saves and immutable pins create data.
use super::*;
use crate::{matching::digest, schedule::Schedule, year_pay::Terms};
use engine::{Activity, Network, Span};
use std::collections::BTreeSet;
mod engine;
#[cfg(test)]
mod tests;

#[derive(Deserialize, Serialize, Clone)]
#[serde(deny_unknown_fields)]
pub(super) struct Employment {
    version: i64,
    replace: Option<Schedule>,
    day: u32,
    terms: Option<Terms>,
}
impl Employment {
    pub(super) fn apply(
        &self,
        c: &Connection,
        id: i64,
        settings: &mut Assumptions,
    ) -> Result<crate::year_pay::Model> {
        crate::currency::require_nz(c)?;
        settings.salary = self.version;
        settings.pay_day = self.day;
        if self.version == 0 {
            settings.replace = None;
            settings.validate(c, id)?;
            let original = if let Some(rule) = &self.replace {
                if rule.cents <= 0
                    || !rule.frequency.starts_with("monthly")
                    || !crate::schedule::list(c, id)?.contains(rule)
                {
                    return Err("Select an existing monthly income rule.".into());
                }
                rule.cents
            } else {
                0
            };
            settings.replace = self.replace.clone();
            return crate::year_pay::model(
                self.terms.clone().ok_or("Enter salary terms.")?,
                "Income / Salary".into(),
                original,
            );
        }
        settings.replace = self.replace.clone();
        let model = settings
            .validate(c, id)?
            .ok_or("Select a saved employment version first.")?;
        match self.terms.clone() {
            Some(terms) => crate::year_pay::reprice(model, terms),
            None => Ok(model),
        }
    }
}
#[derive(Deserialize, Serialize, Clone)]
#[serde(deny_unknown_fields)]
struct Shift {
    key: String,
    to: NaiveDate,
}
#[derive(Deserialize, Serialize, Clone)]
#[serde(deny_unknown_fields)]
struct Plan {
    #[serde(default)]
    floors: BTreeMap<String, String>,
    scope: Scope,
    through: NaiveDate,
    items: Vec<Activity>,
    #[serde(default)]
    shifts: Vec<Shift>,
    #[serde(default)]
    employment: Option<Employment>,
    #[serde(default)]
    pin: i64,
    #[serde(default)]
    compare: i64,
}

#[derive(Serialize, Deserialize)]
struct Frozen {
    cut: NaiveDate,
    accounts: Vec<i64>,
    days: Vec<i64>,
    spans: Vec<Span>,
}
fn list(c: &Connection, id: i64, table: &str) -> Result<Vec<Value>> {
    if !c.table_exists(None, table)? {
        return Ok(vec![]);
    }
    let mut q = c.prepare(&format!(
        "SELECT id,name,revision FROM {table} WHERE account=?1 ORDER BY id DESC"
    ))?;
    Ok(q.query_map([id],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"name":r.get::<_,String>(1)?,"revision":r.get::<_,i64>(2)?})))?
        .collect::<rusqlite::Result<Vec<_>>>()?)
}
fn load<T: serde::de::DeserializeOwned>(
    c: &Connection,
    id: i64,
    table: &str,
    key: i64,
) -> Result<(String, i64, T)> {
    let (name, version, raw): (String, i64, String) = c
        .query_row(
            &format!("SELECT name,revision,data FROM {table} WHERE account=?1 AND id=?2"),
            params![id, key],
            |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
        )
        .optional()?
        .ok_or("This programme or reference is unavailable for the selected account.")?;
    Ok((name, version, serde_json::from_str(&raw)?))
}

fn store(c: &Connection, id: i64, v: &Value, plan: &Plan, view: &View, pin: bool) -> Result<Value> {
    let name = get_str(v, "name")?.trim();
    if name.is_empty() || name.chars().count() > 80 || name.chars().any(char::is_control) {
        return Err("Use a programme name of 1 to 80 characters.".into());
    }
    let table = if pin {
        "programme_pins"
    } else {
        "cash_programmes"
    };
    let (key, data) = if pin {
        (
            0,
            serde_json::to_string(&Frozen {
                cut: plan.scope.cut,
                accounts: plan.scope.accounts.clone(),
                days: view.days.clone(),
                spans: view.spans.clone(),
            })?,
        )
    } else {
        (get_i(v, "key")?, serde_json::to_string(plan)?)
    };
    c.execute_batch(&format!("CREATE TABLE IF NOT EXISTS {table}(
        id INTEGER PRIMARY KEY AUTOINCREMENT,account INTEGER NOT NULL REFERENCES accounts(id),
        name TEXT NOT NULL COLLATE NOCASE,revision INTEGER NOT NULL DEFAULT 1,data TEXT NOT NULL, UNIQUE(account,name))"))?;
    if key == 0 {
        if c.execute(
            &format!("INSERT OR IGNORE INTO {table}(account,name,data) VALUES(?1,?2,?3)"),
            params![id, name, data],
        )? != 1
        {
            return Err("That name is already in use. Choose another name.".into());
        }
        Ok(json!({"key":c.last_insert_rowid(),"revision":1}))
    } else {
        let rev = get_i(v, "revision")?;
        if c.execute("UPDATE cash_programmes SET data=?1,name=?2,revision=revision+1 WHERE id=?3 AND account=?4 AND revision=?5",params![data,name,key,id,rev])?!=1 {
            return Err("The programme changed. Reopen it or save a copy.".into());
        }
        Ok(json!({"key":key,"revision":rev+1}))
    }
}

fn posted(r: &Movement) -> bool {
    r.evidence
        .as_ref()
        .is_some_and(|v| v["source"] == "matched")
}

// An occurrence is identified by its original due date and source, never by
// amount alone. A subsequent match, skip or rule edit retires the draft move.
fn timing(rows: &mut [Movement], p: &Plan, end: NaiveDate) -> Result<(Vec<Value>, usize)> {
    let mut moves = BTreeMap::new();
    for shift in &p.shifts {
        if moves.insert(shift.key.clone(), shift.to).is_some()
            || shift.to <= p.scope.cut
            || shift.to > end
        {
            return Err("Move each payment once, within the forecast.".into());
        }
    }
    let mut lines = vec![];
    let mut assigned = BTreeSet::new();
    for r in rows {
        let (mut key, mut group) = (None, None);
        let initial = r.day;
        if let Some(ev) = &r.evidence
            && !posted(r)
            && r.day > p.through
            && matches!(ev["source"].as_str(), Some("once" | "recurring"))
        {
            let token = digest(&(r.account, ev, r.due, r.amount))?;
            let rule = format!("{}:{}:{}", r.account, ev["source"], ev["bill_id"]);
            if let Some(&to) = moves.get(&token)
                && to > p.through
            {
                r.day = to;
                moves.remove(&token);
            }
            if !assigned.insert((rule.clone(), r.day)) && (initial != r.day || !p.shifts.is_empty())
            {
                return Err("Two payments from that rule would share a date.".into());
            }
            key = Some(token);
            group = Some(rule);
        }
        lines.push(json!({"day":r.day,"due":r.due,"original":initial,"name":r.name,"kind":r.kind,
            "amount":r.amount,"category":r.category,"posted":posted(r),"account":r.account,"key":key,"group":group}));
    }
    Ok((lines, moves.len()))
}

struct View {
    days: Vec<i64>,
    spans: Vec<Span>,
    summary: Value,
    lines: Vec<Value>,
    stale: usize,
    register: Vec<Value>,
    accounts: Vec<Value>,
    solution: Option<Value>,
}

fn projection(c: &Connection, id: i64, p: &Plan, solve: Option<i64>) -> Result<View> {
    let s = &p.scope;
    let (end, buffer, opening) = bounds(c, id, s)?;
    if p.through < s.cut || p.through >= end {
        return Err(
            "Actuals must end on or after the opening date and before the forecast end.".into(),
        );
    }
    let mut floors = BTreeMap::new();
    for (key, text) in &p.floors {
        let account = key.parse::<i64>()?;
        let amount = cents(text)?;
        if amount < 0 || !opening.contains_key(&account) || floors.insert(account, amount).is_some()
        {
            return Err("Use one nonnegative floor per included account.".into());
        }
    }
    let network = Network::new(&p.items, s.cut, end)?;
    let spans = network.layout()?;
    let mut future = s.clone();
    future.cut = p.through;
    let (mut rows,income) = movements_with(c, id, &future, s.right, end, p.employment.as_ref())?;
    if p.through > s.cut {
        // No assumption is replayed in the actual interval. The register uses
        // the posting date and the cash engine budgets only the balance left.
        let mut history = movements(c, id, s, 0, p.through)?;
        history.retain(posted);
        history.append(&mut rows);
        rows = history;
    }
    let (lines, stale) = timing(&mut rows, p, end)?;
    rows.sort_by_key(|m| m.day);
    let solution = if let Some(item) = solve {
        if stale > 0 {
            return Err("Review inactive bill moves before scheduling.".into());
        }
        let source = daily(s, end, buffer, &opening, rows.clone())?;
        let from = (p.through - s.cut).num_days() as usize;
        let mut limits = Vec::new();
        for (index, &account) in s.accounts.iter().enumerate() {
            if s.accounts.len() == 1 && !floors.contains_key(&account) {
                continue;
            }
            let floor = floors.get(&account).copied().unwrap_or(0);
            let closes = source.accounts[from..]
                .iter()
                .map(|r| r[index].as_i64().ok_or("Missing account close"))
                .collect::<std::result::Result<Vec<_>, _>>()?;
            limits.push(engine::Limit {
                account,
                floor,
                closes,
                funding: account == id,
            });
        }
        Some(network.solve(item, p.through, &source.days[from..], buffer, &limits)?)
    } else {
        None
    };
    for (a, span) in p.items.iter().zip(&spans) {
        for point in &span.points {
            if point.day <= p.through || point.amount == 0 {
                continue;
            }
            rows.push(Movement {
                day: point.day,
                due: point.day,
                account: id,
                kind: a.kind.clone(),
                category: a.category.clone(),
                amount: point.amount,
                pay: false,
                evidence: None,
                name: if a.kind == "Project" {
                    format!("{} · {}", a.name, point.label)
                } else {
                    a.name.clone()
                },
            });
        }
    }
    rows.sort_by_key(|m| m.day);
    let mut result = daily(s, end, buffer, &opening, rows)?;
    result.summary["income"]=income;
    Ok(View {
        days: result.days,
        summary: result.summary,
        register: result.rows,
        accounts: result.accounts,
        spans,
        lines,
        stale,
        solution,
    })
}

fn reference(c: &Connection, id: i64, p: &Plan, view: &View) -> Result<Frozen> {
    let s = &p.scope;
    let frozen = if p.pin != 0 {
        load::<Frozen>(c, id, "programme_pins", p.pin)?.2
    } else if p.compare != 0 {
        let (_, _, mut alt) = load::<Plan>(c, id, "cash_programmes", p.compare)?;
        alt.through = p.through;
        let other = projection(c, id, &alt, None)?;
        Frozen {
            cut: alt.scope.cut,
            accounts: alt.scope.accounts,
            days: other.days,
            spans: other.spans,
        }
    } else {
        let (end, buffer, opening) = bounds(c, id, s)?;
        let rows = movements(c, id, s, s.left, end)?;
        let series = daily(s, end, buffer, &opening, rows)?;
        Frozen {
            cut: s.cut,
            accounts: s.accounts.clone(),
            days: series.days,
            spans: vec![],
        }
    };
    if frozen.cut != s.cut || frozen.accounts != s.accounts || frozen.days.len() != view.days.len()
    {
        return Err("Compare the same start, period and accounts, or choose Baseline.".into());
    }
    Ok(frozen)
}

pub(super) fn command(c: &Connection, id: i64, v: &Value, cmd: &str) -> Result<Value> {
    match cmd {
        "programme_options" => {
            let salaries: Vec<_> = crate::year_plans::list(c, 2027)?
                .into_iter()
                .filter_map(|x| x.salary.map(|m| json!({"id":x.id,"name":x.name,"model":m})))
                .collect();
            return Ok(
                json!({"saved":list(c,id,"cash_programmes")?,"pins":list(c,id,"programme_pins")?,"salaries":salaries,"opened":cash(c,id)?.1}),
            );
        }
        "programme_load" => {
            let (name, revision, plan) = load::<Plan>(c, id, "cash_programmes", get_i(v, "key")?)?;
            return Ok(json!({"name":name,"revision":revision,"plan":plan}));
        }
        _ => {}
    }
    let p: Plan = serde_json::from_value(v["plan"].clone())?;
    let s = &p.scope;
    let solve = if cmd == "programme_solve" {
        Some(get_i(v, "item")?)
    } else {
        None
    };
    let view = projection(c, id, &p, solve)?;
    let other = reference(c, id, &p, &view)?;
    let mut coverage = vec![];
    for &a in &s.accounts {
        let statements = crate::reconcile::history(c, a)?;
        coverage.push(json!({"account":a,"through":statements[0]["end"],"name":cash(c,a)?.0}));
    }
    let stamp = digest(&(
        &p,
        &view.days,
        &view.register,
        &view.lines,
        &other,
        &coverage,
    ))?;
    if matches!(cmd, "programme_save" | "programme_pin") {
        if get_str(v, "stamp")? != stamp {
            return Err("The cash forecast changed. Refresh before saving.".into());
        }
        if p.compare != 0 && p.compare == v["key"].as_i64().unwrap_or(0) && cmd == "programme_save"
        {
            return Err("Choose another reference before saving over the comparison.".into());
        }
        return store(c, id, v, &p, &view, cmd == "programme_pin");
    }
    if let Some(solution) = view.solution {
        return Ok(json!({"solution":solution,"stamp":stamp}));
    }
    let mut days = Vec::new();
    let reserve = cents(&s.buffer)?;
    let mut worst = None;
    for (i, (&n, &a)) in view.days.iter().zip(&other.days).enumerate() {
        let day = s.cut + Duration::days(i as i64 + 1);
        let actual = (day <= p.through).then_some(n);
        let gap = n.checked_sub(a).ok_or("Comparison overflow")?;
        let margin = n.checked_sub(reserve).ok_or("Reserve overflow")?;
        days.push(json!([day, a, n, actual, gap, margin]));
        if day > p.through && worst.is_none_or(|(low, _)| n < low) {
            worst = Some((n, day));
        }
    }
    Ok(
        json!({"days":days,"reference":other.spans,"spans":view.spans,"lines":view.lines,
        "summary":view.summary,"coverage":coverage,"stamp":stamp,"rows":view.register,"accounts":view.accounts,
        "stale":view.stale,"reserve":reserve,"future_low":worst}),
    )
}
