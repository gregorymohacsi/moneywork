use crate::{Result, cents};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::{BTreeMap, BTreeSet};

#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "snake_case")]
pub enum Kind {
    Category,
    GroupCap,
}
impl Kind {
    fn key(self) -> &'static str {
        if self == Self::Category {
            "category"
        } else {
            "group_cap"
        }
    }
}
#[derive(Clone, Copy, Debug, Deserialize, Serialize, PartialEq)]
#[serde(rename_all = "snake_case")]
pub enum Period {
    MonthlyDefault,
    ThisMonth,
    FromMonth,
}

#[derive(Default, Clone, Serialize)]
pub struct Layers {
    pub monthly_default: Option<i64>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub recurring: Option<crate::budget_rates::Rate>,
    pub this_month: Option<i64>,
    pub scenario: Option<i64>,
}
impl Layers {
    pub fn inherited(&self) -> Option<i64> {
        self.recurring
            .as_ref()
            .map(|r| r.cents)
            .or(self.monthly_default)
    }
    pub fn effective(&self) -> Option<i64> {
        self.scenario.or(self.this_month).or(self.inherited())
    }
    pub fn source(&self) -> &'static str {
        if self.scenario.is_some() {
            "scenario"
        } else if self.this_month.is_some() {
            "this_month"
        } else if self.recurring.is_some() {
            "recurring"
        } else if self.monthly_default.is_some() {
            "monthly_default"
        } else {
            "unset"
        }
    }
}

#[derive(Default)]
pub struct Settings {
    pub categories: BTreeMap<(String, bool), (String, Layers)>,
    pub caps: BTreeMap<String, (String, Layers)>,
}
fn has_rules(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE name='budget_rules' AND type='table')",
        [],
        |r| r.get(0),
    )?)
}
impl Settings {
    pub fn lookup(&self, kind: Kind, category: &str, flow: &str) -> Layers {
        let key = category.trim().to_ascii_lowercase();
        let row = match kind {
            Kind::Category => self.categories.get(&(key, flow == "Income")),
            Kind::GroupCap => self.caps.get(&key),
        };
        row.map(|(_, layers)| layers.clone()).unwrap_or_default()
    }
    fn layers(&mut self, category: &str, income: bool, cap: bool) -> &mut Layers {
        let key = category.to_ascii_lowercase();
        let make = || (category.to_owned(), Layers::default());
        if cap {
            &mut self.caps.entry(key).or_insert_with(make).1
        } else {
            &mut self.categories.entry((key, income)).or_insert_with(make).1
        }
    }
    pub fn read(
        c: &Connection,
        month: &str,
        plan: i64,
        overrides: &[(String, bool, i64)],
    ) -> Result<Self> {
        let mut result = Self::default();
        // Calendar rates and legacy one-month targets belong to calendar months.
        // Fixed periods use budget_rules keyed by the full ISO start, independently
        // of other anchors. Both inherit the undated household default.
        if month.ends_with("-01") {
            crate::budget_rates::active(c, month, |cat, income, rate| {
                result.layers(cat, income, false).recurring = Some(rate);
            })?;
            for (table, income) in [("budgets", false), ("income_budgets", true)] {
                let mut q = c.prepare(&format!(
                    "SELECT category,planned FROM {table} WHERE month=?1"
                ))?;
                let mut rows = q.query([month])?;
                while let Some(r) = rows.next()? {
                    result
                        .layers(&r.get::<_, String>(0)?, income, false)
                        .this_month = Some(r.get(1)?);
                }
            }
        }
        if has_rules(c)? {
            let mut q=c.prepare("SELECT category,income,kind,period,plan_id,amount FROM budget_rules WHERE (period='' AND plan_id=0) OR (period=?1 AND plan_id IN (0,?2))")?;
            let mut rows = q.query(params![month, plan])?;
            while let Some(r) = rows.next()? {
                let layers = result.layers(
                    &r.get::<_, String>(0)?,
                    r.get(1)?,
                    r.get::<_, String>(2)? == "group_cap",
                );
                let amount = Some(r.get(5)?);
                if r.get::<_, i64>(4)? != 0 {
                    layers.scenario = amount;
                } else if r.get::<_, String>(3)?.is_empty() {
                    layers.monthly_default = amount;
                } else {
                    layers.this_month = amount;
                }
            }
        }
        if crate::year_plans::member(c,plan)? {
            result.categories.clear();
            result.caps.retain(|_,(_,layer)|layer.scenario.is_some());
            for (_,layer) in result.caps.values_mut(){*layer=Layers{scenario:layer.scenario,..Default::default()};}
        }
        for (cat, income, n) in overrides {
            result.layers(cat, *income, false).scenario = Some(*n);
        }
        Ok(result)
    }
}

pub fn category_key(category: &str) -> Result<&str> {
    let cat = category.trim();
    if cat.is_empty()
        || crate::transfer_review::reserved(cat)
        || cat.eq_ignore_ascii_case("Transfer")
        || cat.split(" / ").any(|p| p.trim().is_empty())
    {
        return Err("Choose a budget category or group.".into());
    }
    Ok(cat)
}

pub fn edit(
    c: &Connection,
    month: &str,
    category: &str,
    flow: &str,
    kind: Kind,
    period: Period,
    plan: i64,
    expected: Option<i64>,
    amount: Option<String>,
) -> Result<()> {
    if period == Period::FromMonth {
        return Err("Preview the recurring target first.".into());
    }
    let cat = category_key(category)?;
    let income = match flow {
        "Income" => true,
        "Expense" => false,
        _ => return Err("Choose Income or Expense.".into()),
    };
    if kind == Kind::GroupCap && income {
        return Err("A spending cap applies to expenses.".into());
    }
    let amount = amount.as_deref().map(cents).transpose()?;
    if amount.is_some_and(|n| n < 0) {
        return Err("Enter a nonnegative amount.".into());
    }
    if kind == Kind::Category && period == Period::ThisMonth && plan == 0 && month.ends_with("-01")
    {
        let table = if income { "income_budgets" } else { "budgets" };
        let old: Option<i64> = c
            .query_row(
                &format!("SELECT planned FROM {table} WHERE month=?1 AND category=?2"),
                params![month, cat],
                |r| r.get(0),
            )
            .optional()?;
        if old != expected {
            return Err("This target changed. Reopen the budget editor.".into());
        }
        if let Some(n) = amount {
            c.execute(&format!("INSERT INTO {table}(month,category,planned) VALUES(?1,?2,?3) ON CONFLICT(month,category) DO UPDATE SET planned=excluded.planned"),params![month,cat,n])?;
        } else {
            c.execute(
                &format!("DELETE FROM {table} WHERE month=?1 AND category=?2"),
                params![month, cat],
            )?;
        }
        return Ok(());
    }
    c.execute_batch("CREATE TABLE IF NOT EXISTS budget_rules(period TEXT NOT NULL,plan_id INTEGER NOT NULL,kind TEXT NOT NULL,category TEXT NOT NULL COLLATE NOCASE,income INTEGER NOT NULL,amount INTEGER NOT NULL CHECK(amount>=0),PRIMARY KEY(period,plan_id,kind,category,income));")?;
    let key = if period == Period::MonthlyDefault {
        ""
    } else {
        month
    };
    let old:Option<i64>=c.query_row("SELECT amount FROM budget_rules WHERE period=?1 AND plan_id=?2 AND kind=?3 AND category=?4 AND income=?5",params![key,plan,kind.key(),cat,income],|r|r.get(0)).optional()?;
    if old != expected {
        return Err("This budget setting changed. Reopen the editor.".into());
    }
    if let Some(n) = amount {
        c.execute("INSERT INTO budget_rules VALUES(?1,?2,?3,?4,?5,?6) ON CONFLICT(period,plan_id,kind,category,income) DO UPDATE SET amount=excluded.amount",params![key,plan,kind.key(),cat,income,n])?;
    } else {
        c.execute("DELETE FROM budget_rules WHERE period=?1 AND plan_id=?2 AND kind=?3 AND category=?4 AND income=?5",params![key,plan,kind.key(),cat,income])?;
    }
    Ok(())
}

#[derive(Default)]
struct Group {
    name: String,
    allocated: i64,
    has_plan: bool,
    actual: i64,
    ids: BTreeSet<i64>,
    cap: Layers,
}

// All three views feed the same allocation rule. Borrow posted shares so a
// year of categories does not need to round-trip through monthly display JSON.
pub(crate) struct AllocationLine<'a> {
    pub category: &'a str,
    pub planned: Option<i64>,
    pub actual: i64,
    pub postings: &'a [crate::spending::Share],
}

#[derive(Serialize)]
pub(crate) struct Allocation {
    pub expense_plan: i64,
    pub expense_actual: i64,
    pub unallocated: i64,
    cap_count: usize,
    pub groups: Vec<GroupSummary>,
}

// Shared with the annual read. The monthly JSON fields stay unchanged.
#[derive(Serialize)]
pub(crate) struct GroupSummary {
    pub category: String,
    pub cap: Option<i64>,
    target_layers: Layers,
    target_source: &'static str,
    pub allocated: i64,
    unallocated: Option<i64>,
    pub actual: i64,
    pub posting_ids: BTreeSet<i64>,
    #[serde(skip)]
    pub has_plan: bool,
}

pub(crate) fn allocation(settings: &Settings, items: &[AllocationLine<'_>]) -> Result<Allocation> {
    let mut groups = BTreeMap::<String, Group>::new();
    let mut root = Group::default();
    for (name, _) in settings.caps.values() {
        add_path(&mut groups, name, true);
    }
    for row in items {
        add_path(&mut groups, row.category, false);
    }
    for (key, (_, layers)) in &settings.caps {
        groups.get_mut(key).unwrap().cap = layers.clone();
    }
    for row in items {
        let key = row.category.to_ascii_lowercase();
        let parent = if groups.contains_key(&key) {
            Some(key.as_str())
        } else {
            key.rsplit_once(" / ").map(|x| x.0)
        };
        let group = parent.and_then(|p| groups.get_mut(p)).unwrap_or(&mut root);
        group.has_plan |= row.planned.is_some();
        super::budget::plus(&mut group.allocated, row.planned.unwrap_or(0))?;
        super::budget::plus(&mut group.actual, row.actual)?;
        group.ids.extend(row.postings.iter().map(|p| p.entry_id));
    }
    // A nested cap reserves its full envelope in the parent. Each leaf target is counted once.
    let mut result = Vec::new();
    let mut unallocated = 0;
    while let Some((key, g)) = groups.pop_last() {
        let cap = g.cap.effective();
        let spare = cap.map(|n| n - g.allocated);
        if let Some(n) = spare {
            super::budget::plus(&mut unallocated, n)?;
        }
        let parent = key
            .rsplit_once(" / ")
            .and_then(|(p, _)| groups.get_mut(p))
            .unwrap_or(&mut root);
        let has_plan = cap.is_some() || g.has_plan;
        parent.has_plan |= has_plan;
        super::budget::plus(&mut parent.allocated, cap.unwrap_or(g.allocated))?;
        super::budget::plus(&mut parent.actual, g.actual)?;
        parent.ids.extend(g.ids.iter().copied());
        result.push(GroupSummary {
            category: g.name,
            cap,
            target_source: g.cap.source(),
            target_layers: g.cap,
            allocated: g.allocated,
            unallocated: spare,
            actual: g.actual,
            posting_ids: g.ids,
            has_plan,
        });
    }
    result.reverse();
    Ok(Allocation {
        groups: result,
        expense_plan: root.allocated,
        expense_actual: root.actual,
        unallocated,
        cap_count: settings.caps.len(),
    })
}
fn add_path(groups: &mut BTreeMap<String, Group>, name: &str, include_self: bool) {
    let mut path = if include_self {
        Some(name)
    } else {
        name.rsplit_once(" / ").map(|x| x.0)
    };
    while let Some(p) = path {
        groups
            .entry(p.to_ascii_lowercase())
            .or_insert_with(|| Group {
                name: p.into(),
                ..Group::default()
            });
        path = p.rsplit_once(" / ").map(|x| x.0);
    }
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Detail {
    category: String,
    flow: String,
    #[serde(default)]
    descendants: bool,
}
pub fn explain(mut workspace: Value, detail: Option<Detail>) -> Result<Value> {
    let mut selected = Vec::new();
    let mut total = 0;
    if let Some(d) = &detail {
        if d.category.trim().is_empty() || !matches!(d.flow.as_str(), "Expense" | "Income") {
            return Err("Choose a category and a valid flow.".into());
        }
    }
    for row in workspace["rows"].as_array_mut().unwrap() {
        let name = row["category"].as_str().unwrap().to_owned();
        let wanted = detail.as_ref().is_some_and(|d| {
            row["flow"] == d.flow
                && (name.eq_ignore_ascii_case(&d.category)
                    || d.descendants
                        && name
                            .to_ascii_lowercase()
                            .starts_with(&(d.category.to_ascii_lowercase() + " / ")))
        });
        let entries = row.as_object_mut().unwrap().remove("postings").unwrap();
        let entries = entries.as_array().unwrap();
        let ids: BTreeSet<i64> = entries
            .iter()
            .map(|p| p["entry_id"].as_i64().unwrap())
            .collect();
        row["posting_ids"] = json!(ids);
        if wanted {
            super::budget::plus(&mut total, row["actual"].as_i64().unwrap())?;
            for posting in entries {
                let mut p = posting.clone();
                p["category"] = json!(name);
                selected.push(p);
            }
        }
    }
    if let Some(d) = detail {
        selected.sort_by(|a, b| {
            a["date"]
                .as_str()
                .cmp(&b["date"].as_str())
                .then_with(|| a["entry_id"].as_i64().cmp(&b["entry_id"].as_i64()))
        });
        workspace["detail"] = json!({"category":d.category,"flow":d.flow,"descendants":d.descendants,"actual":total,"postings":selected});
    }
    Ok(workspace)
}
