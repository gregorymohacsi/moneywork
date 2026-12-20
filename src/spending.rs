use crate::{Result, budget::plus, budget_targets, date};
use chrono::Datelike;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Scope {
    pub from: String,
    pub through: String,
    pub category: Option<String>,
}

#[derive(Serialize)]
pub struct Share {
    pub entry_id: i64,
    pub account_id: i64,
    pub account_name: String,
    pub date: String,
    pub payee: String,
    pub category: String,
    pub cents: i64,
}

// Both Budget and Reports consume ledger allocations in posting order.
pub fn activity(
    c: &Connection,
    account: Option<i64>,
    from: &str,
    through: &str,
    category: Option<&str>,
) -> Result<Vec<Share>> {
    let mut q=c.prepare("SELECT p.id,p.account_id,a.name,p.date,p.payee,p.category,p.cents FROM budget_postings p JOIN accounts a ON p.account_id=a.id
        WHERE p.date BETWEEN ?1 AND ?2 AND p.kind!='transfer' AND (?3 IS NULL OR p.account_id=?3) AND (?4 IS NULL OR p.category=?4 COLLATE NOCASE)
        ORDER BY p.date,p.id,p.category,p.cents")?;
    Ok(q.query_map(params![from, through, account, category], |r| {
        Ok(Share {
            entry_id: r.get(0)?,
            account_id: r.get(1)?,
            account_name: r.get(2)?,
            date: r.get(3)?,
            payee: r.get(4)?,
            category: r.get(5)?,
            cents: r.get(6)?,
        })
    })?
    .collect::<rusqlite::Result<_>>()?)
}

#[derive(Default, Serialize)]
pub struct Line {
    pub category: String,
    pub spent: i64,
    #[serde(skip)]
    pub received: i64,
    pub planned: Option<i64>,
    pub remaining: Option<i64>,
    pub target_source: Option<&'static str>,
    pub postings: Vec<Share>,
}
#[derive(Serialize)]
pub struct Report {
    pub from: String,
    pub through: String,
    pub account_id: Option<i64>,
    pub account_name: Option<String>,
    pub category: Option<String>,
    pub spent: i64,
    pub received: i64,
    pub net: i64,
    pub baseline_month: Option<String>,
    pub planned: Option<i64>,
    pub unallocated: Option<i64>,
    pub categories: Vec<Line>,
}
#[derive(PartialEq)]
pub enum View {
    Spending,
    HouseholdSummary,
    IncomeSpending,
}

pub fn read(c: &Connection, account: Option<i64>, scope: Scope, view: View) -> Result<Report> {
    let from = date(&scope.from)?;
    let through = date(&scope.through)?;
    if from > through {
        return Err("The through date precedes the start date.".into());
    }
    let category = scope.category.map(|s| s.trim().to_owned());
    if category.as_deref() == Some("") {
        return Err("Choose a category or omit the filter.".into());
    }
    let comparable = view != View::IncomeSpending
        && account.is_none()
        && from.day() == 1
        && from.year() == through.year()
        && from.month() == through.month();
    let from = from.to_string();
    let through = through.to_string();
    let account_name = account
        .map(|id| {
            c.query_row("SELECT name FROM accounts WHERE id=?1", [id], |r| {
                r.get::<_, String>(0)
            })
        })
        .transpose()?;
    let mut map = BTreeMap::<String, Line>::new();
    let mut planned = None;
    let mut unallocated = None;
    if comparable {
        let settings = budget_targets::Settings::read(c, &from, 0, &[])?;
        let mut allocation_rows = Vec::new();
        for ((key, income), (name, layers)) in &settings.categories {
            if *income {
                continue;
            }
            let n = layers.effective();
            if category
                .as_ref()
                .is_some_and(|cat| !cat.eq_ignore_ascii_case(name))
            {
                continue;
            }
            map.insert(
                key.clone(),
                Line {
                    category: name.clone(),
                    planned: n,
                    target_source: Some(layers.source()),
                    ..Default::default()
                },
            );
            if category.is_none() {
                allocation_rows.push(budget_targets::AllocationLine {
                    category: name,
                    planned: n,
                    actual: 0,
                    postings: &[],
                });
            } else {
                planned = n;
            }
        }
        if category.is_none() {
            let limits = budget_targets::allocation(&settings, &allocation_rows)?;
            planned = Some(limits.expense_plan);
            unallocated = Some(limits.unallocated);
        }
    }
    let mut spent = 0;
    let mut received = 0;
    for p in activity(c, account, &from, &through, category.as_deref())? {
        if p.cents >= 0 {
            plus(&mut received, p.cents)?;
            if view == View::Spending {
                continue;
            }
        }
        let row = map
            .entry(p.category.to_ascii_lowercase())
            .or_insert_with(|| Line {
                category: p.category.clone(),
                ..Default::default()
            });
        if p.cents < 0 {
            let amount = p.cents.checked_neg().ok_or("Spending overflow")?;
            plus(&mut spent, amount)?;
            plus(&mut row.spent, amount)?;
            if view != View::HouseholdSummary {
                row.postings.push(p);
            }
        } else {
            plus(&mut row.received, p.cents)?;
            if view == View::IncomeSpending && p.cents > 0 {
                row.postings.push(p);
            }
        }
    }
    let mut categories: Vec<_> = map.into_values().collect();
    for row in &mut categories {
        row.remaining = row.planned.map(|n| n - row.spent);
    }
    if view == View::Spending {
        categories.sort_by_key(|row| std::cmp::Reverse(row.spent));
    }
    Ok(Report {
        baseline_month: comparable.then(|| from.clone()),
        from,
        through,
        account_id: account,
        account_name,
        category,
        spent,
        received,
        net: received - spent,
        planned,
        unallocated,
        categories,
    })
}
