//! Local, ordered transaction rules. A rule is a disjunction of numbered
//! groups, each of which requires every condition in that group.
use crate::{Entry, Result, cents, date, merchant::words};
use chrono::{Datelike, NaiveDate};
use regex::{Regex, RegexBuilder};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::{BTreeMap, BTreeSet};

mod history;
pub use history::resolve;
pub(crate) use history::{annotate, change, note};
pub use history::{annotations, apply, audit, preview, undo};
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Condition {
    group: u8,
    field: String,
    op: String,
    value: String,
    #[serde(default)]
    upper: String,
}
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Allocation {
    category: String,
    value: String,
}
#[derive(Clone, Default, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(default, deny_unknown_fields)]
struct Actions {
    payee: String,
    category: String,
    subcategory: String,
    tags: Vec<String>,
    split: Vec<Allocation>,
    transfer: bool,
    recurring: String,
    flag: bool,
}
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Rule {
    #[serde(default)]
    id: i64,
    name: String,
    priority: u16,
    enabled: bool,
    conditions: Vec<Condition>,
    actions: Actions,
}
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct Change {
    pub rule: String,
    pub payee: String,
    pub category: String,
    pub tags: Vec<String>,
    pub parts: Vec<(String, i64)>,
    pub transfer: bool,
    pub recurring: String,
    pub flag: bool,
    pub conflict: String,
}
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Settings {
    pub days: u32,
    pub amount: String,
}
impl Default for Settings {
    fn default() -> Self {
        Self {
            days: 3,
            amount: "10.00".into(),
        }
    }
}

pub(crate) fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row("SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE name='transaction_rules' AND type='table')",[],|r|r.get(0))?)
}
// Additive v4 extensions are created together only on an approved write.
// Previews and opening a file never install or migrate these tables.
pub(crate) fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE INDEX IF NOT EXISTS review_dates ON entries(date,account_id,cents);
      CREATE TABLE IF NOT EXISTS transaction_rules(id INTEGER PRIMARY KEY AUTOINCREMENT,definition TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS match_settings(account_id INTEGER PRIMARY KEY REFERENCES accounts(id),days INTEGER NOT NULL,amount TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS transaction_marks(entry_id INTEGER PRIMARY KEY REFERENCES entries(id),tags TEXT NOT NULL,flag INTEGER NOT NULL);
      CREATE TABLE IF NOT EXISTS rule_history(id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL REFERENCES accounts(id),
        entry_id INTEGER REFERENCES entries(id),created TEXT DEFAULT CURRENT_TIMESTAMP,reason TEXT NOT NULL,
        prior TEXT,applied TEXT,reversed INTEGER DEFAULT 0);
      CREATE INDEX IF NOT EXISTS rule_log ON rule_history(account_id,id);
      CREATE TABLE IF NOT EXISTS bank_clearance(entry_id INTEGER PRIMARY KEY REFERENCES entries(id),marked TEXT DEFAULT CURRENT_TIMESTAMP);
      CREATE TABLE IF NOT EXISTS statement_matches(entry_id INTEGER PRIMARY KEY REFERENCES entries(id),kind TEXT NOT NULL,evidence TEXT NOT NULL);
      CREATE TABLE IF NOT EXISTS statement_files(token TEXT PRIMARY KEY REFERENCES assistant_drafts(token),body TEXT NOT NULL,
        batch_id INTEGER UNIQUE REFERENCES statement_sources(batch_id));")?;
    Ok(())
}
pub fn settings(c: &Connection, id: i64) -> Result<Settings> {
    use rusqlite::OptionalExtension;
    if !installed(c)? {
        return Ok(Settings::default());
    }
    Ok(c.query_row(
        "SELECT days,amount FROM match_settings WHERE account_id=?1",
        [id],
        |r| {
            Ok(Settings {
                days: r.get(0)?,
                amount: r.get(1)?,
            })
        },
    )
    .optional()?
    .unwrap_or_default())
}
fn list(c: &Connection) -> Result<Vec<Rule>> {
    if !installed(c)? {
        return Ok(vec![]);
    }
    let mut q = c.prepare("SELECT id,definition FROM transaction_rules ORDER BY id")?;
    let mut rules = Vec::new();
    for item in q.query_map([], |r| Ok((r.get::<_, i64>(0)?, r.get::<_, String>(1)?)))? {
        let (id, text) = item?;
        let mut rule: Rule = serde_json::from_str(&text)?;
        rule.id = id;
        rules.push(rule);
    }
    rules.sort_by_key(|r| (r.priority, r.id));
    Ok(rules)
}
pub fn manager(c: &Connection, id: i64) -> Result<Value> {
    let rules = list(c)?;
    let prefs = settings(c, id)?;
    let revision = crate::matching::digest(&(&rules, &prefs))?;
    Ok(
        json!({"rules":rules,"revision":revision,"settings":prefs,"history":audit(c,id)?,
        "variances":crate::bill_review::variances(c,id)?}),
    )
}
pub fn save(
    c: &Connection,
    id: i64,
    revision: &str,
    rule: Option<Rule>,
    prefs: Option<Settings>,
    approve: bool,
) -> Result<Value> {
    let rules = list(c)?;
    if !approve
        || revision != crate::matching::digest(&(&rules, settings(c, id)?))?
        || rule.is_some() == prefs.is_some()
    {
        return Err(
            "Approve one current rule or tolerance change. Reopen the manager after a change."
                .into(),
        );
    }
    install(c)?;
    if let Some(s) = prefs {
        if s.days > 31 || cents(&s.amount)? < 0 {
            return Err("Use 0–31 days and a nonnegative amount.".into());
        }
        c.execute("INSERT INTO match_settings VALUES(?1,?2,?3) ON CONFLICT(account_id) DO UPDATE SET days=excluded.days,amount=excluded.amount",params![id,s.days,s.amount])?;
        history::note(
            c,
            id,
            None,
            &format!(
                "Matching tolerance • {} days • {} {}",
                s.days, crate::currency::code(c)?, s.amount
            ),
        )?;
    }
    if let Some(rule) = rule {
        Compiled::new(rule.clone())?;
        if rules
            .iter()
            .any(|r| r.id != rule.id && r.name.trim().eq_ignore_ascii_case(rule.name.trim()))
        {
            return Err("Choose a distinct rule name.".into());
        }
        let text = serde_json::to_string(&rule)?;
        if rule.id == 0 {
            if rules.len() >= 250 {
                return Err("This file already has 250 rules.".into());
            }
            c.execute(
                "INSERT INTO transaction_rules(definition) VALUES(?1)",
                [text],
            )?;
        } else if c.execute(
            "UPDATE transaction_rules SET definition=?1 WHERE id=?2",
            params![text, rule.id],
        )? != 1
        {
            return Err("Rule no longer exists.".into());
        }
        history::note(
            c,
            id,
            None,
            &format!(
                "{} rule • {}",
                if rule.enabled { "Saved" } else { "Disabled" },
                rule.name
            ),
        )?;
    }
    manager(c, id)
}

pub struct Book {
    rules: Vec<Compiled>,
    dates: BTreeMap<(String, i64), BTreeSet<NaiveDate>>,
    account: String,
    id: i64,
}
struct Compiled {
    rule: Rule,
    regex: Vec<Option<Regex>>,
}
fn valid_text(s: &str) -> bool {
    !s.trim().is_empty() && s.len() <= 200 && !s.chars().any(char::is_control)
}
fn category(s: &str) -> bool {
    valid_text(s)
        && !crate::transfer_review::transfer_label(&s.trim())
        && !s.trim().eq_ignore_ascii_case("Uncategorised")
}
impl Compiled {
    fn new(rule: Rule) -> Result<Self> {
        if !valid_text(&rule.name)
            || !(1..=32).contains(&rule.conditions.len())
            || rule.actions == Actions::default()
        {
            return Err("Give the rule a name, 1–32 conditions and at least one action.".into());
        }
        let mut regex = vec![];
        for cond in &rule.conditions {
            let v = cond.value.trim();
            if cond.group == 0 || !valid_text(v) {
                return Err("Each condition needs a group and a value.".into());
            }
            let pattern = match cond.field.as_str() {
                "Payee" | "Description" | "Account" | "Type" => match cond.op.as_str() {
                    "Regex" => Some(
                        RegexBuilder::new(v)
                            .case_insensitive(true)
                            .size_limit(1 << 20)
                            .build()?,
                    ),
                    "Contains" | "Starts with" | "Exact" => None,
                    _ => return Err("Choose a text operator.".into()),
                },
                "Amount"
                    if cond.op == "Between"
                        && cents(v)? >= 0
                        && cents(v)? <= cents(&cond.upper)? =>
                {
                    None
                }
                "Date" if cond.op == "Between" && date(v)? <= date(&cond.upper)? => None,
                "Day" if cond.op == "Exact" && (1..=31).contains(&v.parse::<u32>()?) => None,
                "Weekday"
                    if cond.op == "Exact"
                        && ["mon", "tue", "wed", "thu", "fri", "sat", "sun"]
                            .contains(&v.to_lowercase().as_str()) =>
                {
                    None
                }
                "Frequency"
                    if cond.op == "Exact"
                        && ["weekly", "fortnightly", "monthly", "annual"]
                            .contains(&v.to_lowercase().as_str()) =>
                {
                    None
                }
                _ => return Err(format!("Check the operator and range for {}.", cond.field).into()),
            };
            regex.push(pattern);
        }
        let a = &rule.actions;
        if (!a.payee.is_empty() && !valid_text(&a.payee))
            || (!a.category.is_empty() && !category(&a.category))
            || (!a.subcategory.is_empty() && (a.category.is_empty() || !category(&a.subcategory)))
            || a.tags.len() > 20
            || a.tags.iter().any(|v| !valid_text(v))
            || (!a.recurring.is_empty() && !valid_text(&a.recurring))
            || (a.transfer
                && (!a.category.is_empty() || !a.split.is_empty() || !a.recurring.is_empty()))
            || (!a.split.is_empty() && !a.category.is_empty())
        {
            return Err("Check action names. Choose one of category, split or transfer.".into());
        }
        if !a.split.is_empty() {
            if !(2..=30).contains(&a.split.len()) {
                return Err("Use 2–30 split allocations.".into());
            }
            let mut percent = 0;
            let mut rest = 0;
            for s in &a.split {
                if !category(&s.category) {
                    return Err("Choose a category for every split.".into());
                }
                let v = s.value.trim();
                if v == "*" {
                    rest += 1
                } else if let Some(p) = v.strip_suffix('%') {
                    let b = cents(p)?;
                    if !(1..=10000).contains(&b) {
                        return Err("Percentage must be greater than 0 and at most 100.".into());
                    }
                    percent += b;
                } else if cents(v)? <= 0 {
                    return Err("Fixed amounts must be positive.".into());
                }
            }
            if rest > 1
                || percent > 10000
                || rest == 0 && percent != 0 && percent != 10000
                || rest == 1 && percent == 10000
            {
                return Err("Allocate 100% of the remainder, or use one * for the balance.".into());
            }
        }
        Ok(Self { rule, regex })
    }
}

// Apply fixed amounts first. Round cumulative percentage boundaries, so the
// last allocation absorbs only the fractional cent, never a missing dollar.
fn allocate(total: i64, items: &[Allocation]) -> Result<Vec<(String, i64)>> {
    if items.is_empty() {
        return Ok(vec![]);
    }
    let mut left = total.checked_abs().ok_or("Amount overflow")?;
    let mut output = vec![];
    let mut rest = None;
    for (i, s) in items.iter().enumerate() {
        let v = s.value.trim();
        let n = if v == "*" {
            rest = Some(i);
            0
        } else if v.ends_with('%') {
            0
        } else {
            cents(v)?
        };
        if n > left {
            return Err("Fixed allocations exceed this transaction.".into());
        }
        left -= n;
        output.push((s.category.trim().to_owned(), n));
    }
    let mut pct = 0i128;
    let mut assigned = 0;
    for (i, s) in items.iter().enumerate() {
        if let Some(p) = s.value.trim().strip_suffix('%') {
            pct += i128::from(cents(p)?);
            let boundary = i64::try_from((i128::from(left) * pct + 5000) / 10000)?;
            output[i].1 = boundary - assigned;
            assigned = boundary;
        }
    }
    if let Some(i) = rest {
        output[i].1 = left - assigned
    } else if assigned != left {
        return Err("Fixed allocations must match this amount or use *.".into());
    }
    for (_, n) in &mut output {
        if *n <= 0 {
            return Err("One allocation would be zero.".into());
        }
        *n *= total.signum();
    }
    Ok(output)
}
impl Book {
    pub fn load(c: &Connection, id: i64, incoming: &[Entry]) -> Result<Self> {
        Self::build(c, id, list(c)?, incoming)
    }
    fn build(c: &Connection, id: i64, rules: Vec<Rule>, incoming: &[Entry]) -> Result<Self> {
        let account = c.query_row("SELECT name FROM accounts WHERE id=?1", [id], |r| r.get(0))?;
        let mut dates = BTreeMap::<_, BTreeSet<_>>::new();
        if rules
            .iter()
            .any(|r| r.conditions.iter().any(|v| v.field == "Frequency"))
        {
            let mut q=c.prepare("SELECT coalesce(json_extract(r.original,'$.payee'),e.payee),e.cents,e.date FROM entries e LEFT JOIN statement_source_rows r ON r.entry_id=e.id WHERE e.account_id=?1")?;
            let mut rs = q.query([id])?;
            while let Some(r) = rs.next()? {
                dates
                    .entry((words(&r.get::<_, String>(0)?), r.get::<_, i64>(1)?.signum()))
                    .or_default()
                    .insert(date(&r.get::<_, String>(2)?)?);
            }
            for e in incoming {
                dates
                    .entry((words(&e.payee), e.cents.signum()))
                    .or_default()
                    .insert(date(&e.date)?);
            }
        }
        let rules = rules
            .into_iter()
            .filter(|r| r.enabled)
            .map(Compiled::new)
            .collect::<Result<_>>()?;
        Ok(Self {
            rules,
            dates,
            account,
            id,
        })
    }
    fn matches(&self, r: &Compiled, e: &Entry) -> Result<bool> {
        let now = date(&e.date)?;
        let mut groups = BTreeMap::new();
        for (i, k) in r.rule.conditions.iter().enumerate() {
            let v = k.value.trim().to_lowercase();
            let contains = |s: &str| match k.op.as_str() {
                "Contains" => s.to_lowercase().contains(&v),
                "Starts with" => s.trim().to_lowercase().starts_with(&v),
                "Regex" => r.regex[i].as_ref().unwrap().is_match(s),
                _ => s.trim().to_lowercase() == v,
            };
            let hit = match k.field.as_str() {
                "Payee" => contains(&e.payee),
                "Description" => contains(&e.memo),
                "Account" => contains(&self.account) || v == format!("#{}", self.id),
                "Type" => {
                    contains(if e.cents < 0 { "Payment" } else { "Deposit" })
                        || e.bank_type.as_deref().is_some_and(contains)
                }
                "Amount" => (cents(&v)?..=cents(&k.upper)?).contains(&e.cents.saturating_abs()),
                "Date" => (date(&v)?..=date(&k.upper)?).contains(&now),
                "Day" => now.day() == v.parse::<u32>()?,
                "Weekday" => now.format("%a").to_string().to_lowercase() == v,
                "Frequency" => self
                    .dates
                    .get(&(words(&e.payee), e.cents.signum()))
                    .and_then(|d| d.range(..now).next_back())
                    .is_some_and(|prior| {
                        let gap = (now - *prior).num_days();
                        match v.as_str() {
                            "weekly" => (6..=8).contains(&gap),
                            "fortnightly" => (13..=15).contains(&gap),
                            "monthly" => (26..=33).contains(&gap),
                            _ => (363..=367).contains(&gap),
                        }
                    }),
                _ => false,
            };
            *groups.entry(k.group).or_insert(true) &= hit;
        }
        Ok(groups.values().any(|b| *b))
    }
    pub fn evaluate(&self, e: &Entry) -> Result<Change> {
        let mut matches = Vec::new();
        for r in &self.rules {
            if self.matches(r, e)? {
                matches.push(&r.rule)
            }
        }
        let Some(first) = matches.first() else {
            return Ok(Change::default());
        };
        let a = &first.actions;
        let mut change = Change {
            rule: first.name.clone(),
            payee: a.payee.trim().into(),
            category: if a.subcategory.is_empty() {
                a.category.trim().into()
            } else {
                format!("{} / {}", a.category.trim(), a.subcategory.trim())
            },
            tags: a.tags.clone(),
            transfer: a.transfer,
            recurring: a.recurring.trim().into(),
            flag: matches.iter().any(|r| r.actions.flag),
            ..Change::default()
        };
        let others = matches
            .iter()
            .skip(1)
            .filter(|r| r.actions != *a)
            .map(|r| r.name.as_str())
            .collect::<Vec<_>>();
        if !others.is_empty() {
            change.conflict = format!(
                "{} has priority over {}. Review the competing actions.",
                first.name,
                others.join(", ")
            )
        }
        if (!change.category.is_empty() || !a.split.is_empty()) && e.category != "Uncategorised" {
            change.category.clear();
            change.conflict = "Existing category retained".into();
        } else {
            match allocate(e.cents, &a.split) {
                Ok(parts) => change.parts = parts,
                Err(reason) => {
                    change.flag = true;
                    change.conflict = reason.to_string();
                }
            }
        }
        Ok(change)
    }
}
