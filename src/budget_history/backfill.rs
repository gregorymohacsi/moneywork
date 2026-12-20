//! A retrospective year's named calendar scenarios. Only ordinary income and
//! expense targets enter the plan. Review notes never enter a spending total.
use super::{Change, Kind, Period, decimal, record, revision, settings, starter};
use crate::{
    Result,
    budget_plan::{self, Edit},
};
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeSet;

#[derive(Serialize, Deserialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Note {
    pub label: String,
    pub cents: i64,
    pub kind: String,
}
#[derive(Serialize, Deserialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Input {
    pub(crate) year: i32,
    pub(crate) source_year: i32,
    text: String,
    #[serde(default)]
    pub(crate) notes: Vec<Note>,
}
#[derive(Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct Review {
    input: Input,
    name: String,
    pub(crate) monthly: starter::Review,
    revision: i64,
}
fn name(year: i32) -> String {
    format!("{year} · Spreadsheet backfill")
}
pub fn preview(c: &Connection, input: Input) -> Result<Review> {
    let y = input.year;
    if !(1900..=9998).contains(&y)
        || !(1900..=9998).contains(&input.source_year)
        || input.notes.len() > 100
    {
        return Err("Choose valid calendar years and up to 100 review notes.".into());
    }
    let mut labels = BTreeSet::new();
    for n in &input.notes {
        if !matches!(n.kind.as_str(), "Provision" | "Review")
            || n.cents < 0
            || n.cents.checked_mul(12).is_none()
            || n.label.trim().is_empty()
            || n.label.len() > 160
            || n.label.chars().any(char::is_control)
            || !labels.insert(n.label.trim().to_lowercase())
        {
            return Err("Use unique, non-negative provision or review lines.".into());
        }
    }
    let monthly = starter::preview(
        c,
        &starter::Input {
            month: format!("{y}-01-01"),
            anchor_day: 1,
            text: input.text.clone(),
        },
    )?;
    let mut totals = [0_i64; 2];
    for t in &monthly.targets {
        if !labels.insert(t.category.to_lowercase()) {
            return Err("Repeated plan line.".into());
        }
        let sum = &mut totals[usize::from(t.flow == "Income")];
        *sum = sum
            .checked_add(t.proposed)
            .and_then(|s| s.checked_mul(12).map(|_| s))
            .ok_or("Annual amount too large")?;
    }
    for m in 1..=12 {
        let key = format!("{y}-{m:02}-01");
        let layers = settings(c, &key, 0)?;
        if layers
            .categories
            .values()
            .chain(layers.caps.values())
            .any(|(_, l)| l.effective().is_some())
            || !budget_plan::list(c, &key)?
                .as_array()
                .is_some_and(Vec::is_empty)
        {
            return Err(
                format!("Existing target, cap or scenario in {key}. Nothing replaced.").into(),
            );
        }
    }
    Ok(Review {
        input,
        name: name(y),
        monthly,
        revision: revision(c)?,
    })
}
pub fn save(c: &Connection, review: Review, approve: bool) -> Result<Value> {
    if !approve || c.is_autocommit() {
        return Err("Review and approve the complete calendar plan.".into());
    }
    let serialized = serde_json::to_value(&review)?;
    let current = preview(c, review.input)?;
    if serde_json::to_value(&current)? != serialized {
        return Err("The year preview changed. Review again.".into());
    }
    let mut changes = vec![];
    let mut ids = vec![];
    for month in 1..=12 {
        let key = format!("{}-{month:02}-01", current.input.year);
        let created = budget_plan::apply(
            c,
            &key,
            Edit::Create {
                name: current.name.clone(),
            },
        )?;
        let id = created["id"].as_i64().ok_or("Missing plan ID")?;
        ids.push(id);
        for (i, t) in current.monthly.targets.iter().enumerate() {
            budget_plan::apply(
                c,
                &key,
                Edit::Target {
                    id,
                    revision: 1 + i as i64,
                    category: t.category.clone(),
                    flow: t.flow.clone(),
                    amount: Some(decimal(t.proposed)),
                },
            )?;
            changes.push(Change {
                month: key.clone(),
                plan_id: id,
                category: t.category.clone(),
                flow: t.flow.clone(),
                kind: Kind::Category,
                period: Period::ThisMonth,
                before: None,
                after: Some(t.proposed),
                inherited: None,
            });
        }
    }
    let edit = record(c, "spreadsheet_backfill", &changes, None)?;
    let plan = crate::year_plans::link(
        c,
        current.input.year,
        &current.name,
        Some(current.input.source_year),
        &ids,
        &current.input.notes,
    )?;
    Ok(json!({"plan":plan,"targets":changes.len(),"history_revision":edit}))
}
