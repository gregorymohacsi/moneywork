//! Household planning estimates for full monthly salary from April–December 2027.
//! No payroll, benefits, cash movements or scheduled pay dates.
use crate::{
    Result,
    budget_history::{self, backfill},
    budget_plan::{self, Edit},
    year_plans,
};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Terms {
    base_dollars: i64,
    first_month: usize,
    uplift_bps: i64,
    uplift_start: usize,
    uplift_end: usize,
}
#[derive(Deserialize, Serialize, PartialEq, Clone, Debug)]
#[serde(deny_unknown_fields)]
struct Net {
    gross_cents: i64,
    tax: i64,
    acc: i64,
    kiwisaver: i64,
    monthly: i64,
}
// Annualised marginal estimate. Round each annual deduction to cents,
// then round monthly take-home once. 2027-28 ACC maximum per IRD.
fn net(gross: i64) -> Net {
    let mut tax = 0;
    let mut start = 0;
    for (end, rate) in [
        (1560000, 1050),
        (5350000, 1750),
        (7810000, 3000),
        (18000000, 3300),
        (i64::MAX, 3900),
    ] {
        tax += (gross.min(end) - start).max(0) * rate;
        start = end;
    }
    let tax = (tax + 5000) / 10000;
    let acc = ((gross.min(16024400) * 183 + 5000) / 10000).min(293247);
    let kiwisaver = (gross * 350 + 5000) / 10000;
    Net {
        gross_cents: gross,
        tax,
        acc,
        kiwisaver,
        monthly: (gross - tax - acc - kiwisaver + 6) / 12,
    }
}
#[derive(Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Model {
    terms: Terms,
    pub(crate) category: String,
    original: i64,
    base: Net,
    uplifted: Net,
    pub(crate) salary: Vec<i64>,
}
pub(crate) fn model(terms: Terms, category: String, original: i64) -> Result<Model> {
    if !(1..=2000000).contains(&terms.base_dollars)
        || !(4..=12).contains(&terms.first_month)
        || !(0..=10000).contains(&terms.uplift_bps)
        || terms.uplift_start < terms.first_month
        || terms.uplift_end < terms.uplift_start
        || terms.uplift_end > 12
    {
        return Err("Use a full monthly pay from April to December 2027. Keep the optional uplift inside those months.".into());
    }
    let base = net(terms.base_dollars * 100);
    let uplifted = net((terms.base_dollars * (10000 + terms.uplift_bps) + 50) / 100);
    let salary = (1..=12)
        .map(|month| {
            if month < terms.first_month {
                original
            } else if (terms.uplift_start..=terms.uplift_end).contains(&month) {
                uplifted.monthly
            } else {
                base.monthly
            }
        })
        .collect();
    Ok(Model {
        terms,
        category,
        original,
        base,
        uplifted,
        salary,
    })
}
/// In-memory variation of a saved salary. Preserve the pre-employment income.
pub(crate) fn reprice(base: Model, terms: Terms) -> Result<Model> {
    model(terms, base.category, base.original)
}
pub fn find(c: &Connection, id: i64) -> Result<Option<Model>> {
    if !c.table_exists(None, "year_salary_models")? {
        return Ok(None);
    }
    let stored: Option<String> = c
        .query_row(
            "SELECT model FROM year_salary_models WHERE owner=?1",
            [id],
            |r| r.get(0),
        )
        .optional()?;
    Ok(stored.map(|s| serde_json::from_str(&s)).transpose()?)
}
fn store(c: &Connection, id: i64, model: &Model) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS year_salary_models(owner INTEGER PRIMARY KEY REFERENCES year_plans(id),model TEXT NOT NULL);")?;
    c.execute("INSERT INTO year_salary_models VALUES(?1,?2) ON CONFLICT(owner) DO UPDATE SET model=excluded.model",params![id,serde_json::to_string(model)?])?;
    Ok(())
}
pub fn copy(c: &Connection, from: i64, to: i64) -> Result<()> {
    if let Some(m) = find(c, from)? {
        store(c, to, &m)?;
    }
    Ok(())
}
#[derive(Serialize, Deserialize, Clone, PartialEq)]
#[serde(deny_unknown_fields)]
struct OptionInput {
    name: String,
    terms: Terms,
}
#[derive(Serialize, Deserialize, Clone, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Start {
    source: backfill::Input,
    category: String,
    options: Vec<OptionInput>,
}
#[derive(Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Pair {
    input: Start,
    starter: backfill::Review,
    estimates: Vec<Model>,
}
pub fn preview(c: &Connection, input: Start) -> Result<Pair> {
    crate::currency::require_nz(c)?;
    if input.source.year != 2027 || input.source.source_year != 2027 || input.options.len() != 2 {
        return Err("Choose two versions from a 2027 calendar starter.".into());
    }
    let starter = backfill::preview(c, input.source.clone())?;
    let pay = starter
        .monthly
        .targets
        .iter()
        .find(|x| x.category == input.category && x.flow == "Income")
        .ok_or("Choose an existing income line.")?;
    let mut names = std::collections::BTreeSet::new();
    let mut estimates = vec![];
    for option in &input.options {
        let name = option.name.trim();
        if name.is_empty()
            || name != option.name
            || name.eq_ignore_ascii_case("Baseline")
            || name.chars().count() > 80
            || name.chars().any(char::is_control)
            || !names.insert(name.to_lowercase())
        {
            return Err("Name two distinct budget versions.".into());
        }
        estimates.push(model(
            option.terms.clone(),
            pay.category.clone(),
            pay.proposed,
        )?);
    }
    Ok(Pair {
        input,
        starter,
        estimates,
    })
}
pub fn save(c: &Connection, pair: Pair, approve: bool) -> Result<Value> {
    if c.is_autocommit() || !approve || preview(c, pair.input.clone())? != pair {
        return Err("Reopen and approve both current estimates.".into());
    }
    let mut ids = Vec::new();
    for (option, m) in pair.input.options.iter().zip(&pair.estimates) {
        let mut months = Vec::new();
        for i in 0..12 {
            let month = format!("2027-{:02}-01", i + 1);
            let created = budget_plan::apply(
                c,
                &month,
                Edit::Create {
                    name: option.name.clone(),
                },
            )?;
            let id = created["id"].as_i64().ok_or("Missing plan")?;
            for (n, t) in pair.starter.monthly.targets.iter().enumerate() {
                let amount = if t.category == m.category && t.flow == "Income" {
                    m.salary[i]
                } else {
                    t.proposed
                };
                budget_plan::apply(
                    c,
                    &month,
                    Edit::Target {
                        id,
                        revision: 1 + n as i64,
                        category: t.category.clone(),
                        flow: t.flow.clone(),
                        amount: Some(budget_history::decimal(amount)),
                    },
                )?;
            }
            months.push(id);
        }
        let version = year_plans::link(
            c,
            2027,
            &option.name,
            Some(2027),
            &months,
            &pair.input.source.notes,
        )?;
        store(c, version.id, m)?;
        ids.push(version.id);
    }
    Ok(json!({"ids":ids,"months":24,"targets":24*pair.starter.monthly.targets.len()}))
}
#[derive(Serialize, Deserialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Update {
    plan: i64,
    terms: Terms,
}
#[derive(Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct EditReview {
    input: Update,
    previous: Model,
    estimate: Model,
    revisions: Vec<i64>,
    ids: Vec<i64>,
}
pub fn preview_edit(c: &Connection, input: Update) -> Result<EditReview> {
    crate::currency::require_nz(c)?;
    let p = year_plans::list(c, 2027)?
        .into_iter()
        .find(|p| p.id == input.plan && !p.archived)
        .ok_or("Choose an editable 2027 salary plan.")?;
    let previous = p.salary.ok_or("No pay assumption.")?;
    for (i, id) in p.ids.iter().enumerate() {
        let month = format!("2027-{:02}-01", i + 1);
        if !budget_plan::targets(c, &month, *id)?
            .iter()
            .any(|(cat, income, value)| {
                *income && cat == &previous.category && *value == previous.salary[i]
            })
        {
            return Err("Salary differs from the previous estimate. No replacement made.".into());
        }
    }
    let estimate = model(
        input.terms.clone(),
        previous.category.clone(),
        previous.original,
    )?;
    Ok(EditReview {
        input,
        previous,
        estimate,
        revisions: p.revisions,
        ids: p.ids,
    })
}
pub fn save_edit(c: &Connection, r: EditReview, approve: bool) -> Result<Value> {
    if c.is_autocommit() || !approve || preview_edit(c, r.input.clone())? != r {
        return Err("Review the current monthly pay estimates again.".into());
    }
    for (i, id) in r.ids.iter().enumerate() {
        let month = format!("2027-{:02}-01", i + 1);
        budget_plan::apply(
            c,
            &month,
            Edit::Target {
                id: *id,
                revision: r.revisions[i],
                category: r.estimate.category.clone(),
                flow: "Income".into(),
                amount: Some(budget_history::decimal(r.estimate.salary[i])),
            },
        )?;
    }
    store(c, r.input.plan, &r.estimate)?;
    Ok(json!({"id":r.input.plan,"monthly":r.estimate.salary}))
}
#[cfg(test)]
#[test]
fn annualised_gross_is_not_monthly_cash() {
    assert_eq!(net(21500000).monthly, 1180125);
    assert_eq!(
        net(22000000),
        Net {
            gross_cents: 22000000,
            tax: 6487750,
            acc: 293247,
            kiwisaver: 770000,
            monthly: 1204084
        }
    );
    assert_eq!(net(26000000).monthly, 1395750);
    assert_eq!(net(1560000).tax, 163800);
    assert_eq!(net(5350000).tax, 827050);
    assert_eq!(net(7810000).tax, 1565050);
    assert_eq!(net(18000000).tax, 4927750);
}
