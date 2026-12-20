//! Approved target edits and their exact inverses. The journal records only
//! changes to the existing target layers. It is never read as a source of plans.
pub mod starter;
pub mod backfill;
pub mod category_year;
use crate::{
    Result,
    budget_plan::{self, Edit},
    budget_rates,
    budget_targets::{Kind, Period, Settings},
    cents,
};
use chrono::Datelike;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='budget_edits')",
        [],
        |r| r.get(0),
    )?)
}
pub fn revision(c: &Connection) -> Result<i64> {
    // A renamed path must also invalidate previously reviewed target drafts.
    let moves = crate::categories::move_count(c)?;
    if !installed(c)? {
        return Ok(moves);
    }
    Ok(
        moves + c.query_row("SELECT COALESCE(MAX(id),0) FROM budget_edits", [], |r| {
            r.get::<_, i64>(0)
        })?,
    )
}
#[derive(Serialize, Deserialize, Clone)]
#[serde(deny_unknown_fields)]
struct Change {
    month: String,
    plan_id: i64,
    category: String,
    flow: String,
    kind: Kind,
    period: Period,
    before: Option<i64>,
    after: Option<i64>,
    // Captured for review only. Never turn an inherited amount into an override.
    inherited: Option<i64>,
}
fn settings(c: &Connection, month: &str, plan: i64) -> Result<Settings> {
    let overrides = budget_plan::targets(c, month, plan)?;
    Settings::read(c, month, plan, &overrides)
}
pub(crate) fn decimal(n: i64) -> String {
    format!("{}.{:02}", n / 100, n % 100)
}
impl Change {
    fn from_edit(c: &Connection, month: &str, edit: &Edit) -> Result<Option<Self>> {
        let (plan_id, category, flow, kind, period, amount) = match edit {
            Edit::Baseline {
                category,
                flow,
                kind,
                period,
                amount,
                ..
            } => (0, category, flow.as_str(), *kind, *period, amount),
            Edit::GroupCap {
                id,
                category,
                amount,
                ..
            } => (
                *id,
                category,
                "Expense",
                Kind::GroupCap,
                Period::ThisMonth,
                amount,
            ),
            Edit::Target {
                id,
                category,
                flow,
                amount,
                ..
            } => (
                *id,
                category,
                flow.as_str(),
                Kind::Category,
                Period::ThisMonth,
                amount,
            ),
            _ => return Ok(None),
        };
        let mut change = Self {
            month: month.into(),
            plan_id,
            category: category.trim().into(),
            flow: flow.into(),
            kind,
            period,
            before: None,
            inherited: None,
            after: amount.as_deref().map(cents).transpose()?,
        };
        (change.before, change.inherited) = change.current(c)?;
        Ok(Some(change))
    }
    fn current(&self, c: &Connection) -> Result<(Option<i64>, Option<i64>)> {
        let layers =
            settings(c, &self.month, self.plan_id)?.lookup(self.kind, &self.category, &self.flow);
        Ok(if self.plan_id != 0 {
            (layers.scenario, layers.this_month.or(layers.inherited()))
        } else if self.period == Period::MonthlyDefault {
            (layers.monthly_default, None)
        } else {
            if self.period == Period::FromMonth {
                return budget_rates::current(
                    c,
                    &self.month,
                    &self.category,
                    self.flow == "Income",
                    layers.monthly_default,
                );
            }
            (layers.this_month, layers.inherited())
        })
    }
    fn apply(&self, c: &Connection) -> Result<()> {
        if self.current(c)? != (self.before, self.inherited) {
            return Err("The target changed. Review the current budget again.".into());
        }
        if self.period == Period::FromMonth {
            if self.plan_id != 0
                || self.kind != Kind::Category
                || !matches!(self.flow.as_str(), "Expense" | "Income")
            {
                return Err("Only baseline category targets can recur.".into());
            }
            return budget_rates::write(
                c,
                &self.month,
                &self.category,
                self.flow == "Income",
                self.after,
            );
        }
        let amount = self.after.map(decimal);
        let category = self.category.clone();
        let flow = self.flow.clone();
        let id = self.plan_id;
        let edit = if id == 0 {
            Edit::Baseline {
                category,
                flow,
                kind: self.kind,
                period: self.period,
                expected_cents: self.before,
                amount,
            }
        } else {
            let revision = c.query_row(
                "SELECT revision FROM budget_plans WHERE id=?1 AND month=?2",
                params![id, self.month],
                |r| r.get(0),
            )?;
            match self.kind {
                Kind::Category => Edit::Target {
                    id,
                    revision,
                    category,
                    flow,
                    amount,
                },
                Kind::GroupCap => Edit::GroupCap {
                    id,
                    revision,
                    category,
                    expected_cents: self.before,
                    amount,
                },
            }
        };
        budget_plan::apply(c, &self.month, edit)?;
        Ok(())
    }
}

// Optional extension to v4. Old files remain untouched on every read.
fn record(c: &Connection, action: &str, changes: &[Change], reverses: Option<i64>) -> Result<i64> {
    if changes.is_empty() {
        return revision(c);
    }
    c.execute_batch("CREATE TABLE IF NOT EXISTS budget_edits(
        id INTEGER PRIMARY KEY, created_utc TEXT NOT NULL DEFAULT(strftime('%Y-%m-%dT%H:%M:%fZ','now')),
        action TEXT NOT NULL, changes TEXT NOT NULL, reverses INTEGER UNIQUE REFERENCES budget_edits(id));")?;
    c.execute(
        "INSERT INTO budget_edits(action,changes,reverses) VALUES(?1,?2,?3)",
        params![action, serde_json::to_string(changes)?, reverses],
    )?;
    revision(c)
}
fn latest(c: &Connection) -> Result<Option<i64>> {
    if !installed(c)? {
        return Ok(None);
    }
    Ok(c.query_row(
        "SELECT MAX(e.id) FROM budget_edits e WHERE e.reverses IS NULL
        AND NOT EXISTS(SELECT 1 FROM budget_edits r WHERE r.reverses=e.id)",
        [],
        |r| r.get(0),
    )?)
}
pub fn list(c: &Connection, before: Option<i64>) -> Result<Value> {
    if before.is_some_and(|b| b <= 0) {
        return Err("Use a positive history cursor.".into());
    }
    let mut edits = Vec::new();
    let moves = crate::categories::moves(c)?;
    if installed(c)? {
        let mut q = c.prepare(
            "SELECT e.id,e.created_utc,e.action,e.changes,e.reverses,r.id
            FROM budget_edits e LEFT JOIN budget_edits r ON r.reverses=e.id
            WHERE ?1 IS NULL OR e.id<?1 ORDER BY e.id DESC LIMIT 51",
        )?;
        let mut rows = q.query([before])?;
        while let Some(r) = rows.next()? {
            let mut changes: Vec<Change> = serde_json::from_str(&r.get::<_, String>(3)?)?;
            for change in &mut changes {
                crate::categories::resolve(&mut change.category,r.get(0)?,&moves);
            }
            edits.push(json!({"id":r.get::<_,i64>(0)?,"created_utc":r.get::<_,String>(1)?,
                "action":r.get::<_,String>(2)?,"changes":changes,"reverses":r.get::<_,Option<i64>>(4)?,"undone_by":r.get::<_,Option<i64>>(5)?}));
        }
    }
    let next = if edits.len() > 50 {
        edits.pop();
        Some(edits[49]["id"].clone())
    } else {
        None
    };
    Ok(json!({"revision":revision(c)?,"undo_id":latest(c)?,"edits":edits,"next_before":next}))
}

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct MoveRequest {
    month: String,
    to_month: String,
    category: String,
    flow: String,
    amount: String,
}
#[derive(Serialize, Deserialize, PartialEq)]
#[serde(deny_unknown_fields)]
pub struct MoveReview {
    month: String,
    to_month: String,
    category: String,
    flow: String,
    amount_cents: i64,
    from_before: i64,
    from_after: i64,
    to_before: i64,
    to_after: i64,
    #[serde(deserialize_with = "Option::<i64>::deserialize")]
    from_override: Option<i64>,
    #[serde(deserialize_with = "Option::<i64>::deserialize")]
    to_override: Option<i64>,
    revision: i64,
}
fn capped(s: &Settings, cat: &str) -> bool {
    let path = cat.to_ascii_lowercase();
    s.caps.keys().any(|key| {
        key == &path
            || path
                .strip_prefix(key)
                .is_some_and(|rest| rest.starts_with(" / "))
    })
}
pub fn preview(c: &Connection, req: MoveRequest) -> Result<MoveReview> {
    let MoveRequest {
        month,
        to_month,
        category,
        flow,
        amount,
    } = req;
    budget_plan::month_ok(&month)?;
    budget_plan::month_ok(&to_month)?;
    if month == to_month || month[..4] != to_month[..4] {
        return Err("Choose a different month in the same calendar year.".into());
    }
    let category = category.trim().to_owned();
    if category.is_empty()
        || crate::transfer_review::transfer_label(&category)
        || !matches!(flow.as_str(), "Expense" | "Income")
    {
        return Err("Choose a budget category and flow.".into());
    }
    let amount_cents = cents(&amount)?;
    let source = settings(c, &month, 0)?;
    let dest = settings(c, &to_month, 0)?;
    // A cap absorbs changes to its children. Moving across a single cap
    // would keep the category total but change the household year total.
    if flow == "Expense" && capped(&source, &category) != capped(&dest, &category) {
        return Err("The two months have different cap coverage. Moving this target would change the annual spending plan.".into());
    }
    let read = |s: &Settings| -> Result<(i64, Option<i64>)> {
        let l = s.lookup(Kind::Category, &category, &flow);
        Ok((
            l.effective()
                .ok_or("Set baseline targets in both months before moving an amount.")?,
            l.this_month,
        ))
    };
    let (from_before, from_override) = read(&source)?;
    let (to_before, to_override) = read(&dest)?;
    if amount_cents <= 0 || amount_cents > from_before {
        return Err("Move a positive amount no greater than the source target.".into());
    }
    Ok(MoveReview {
        month,
        to_month,
        category,
        flow,
        amount_cents,
        from_before,
        from_after: from_before - amount_cents,
        to_before,
        to_after: to_before
            .checked_add(amount_cents)
            .ok_or("Target overflow")?,
        from_override,
        to_override,
        revision: revision(c)?,
    })
}

fn commit_move(c: &Connection, month: &str, r: MoveReview) -> Result<Value> {
    let check = preview(
        c,
        MoveRequest {
            month: month.into(),
            to_month: r.to_month.clone(),
            category: r.category.clone(),
            flow: r.flow.clone(),
            amount: decimal(r.amount_cents),
        },
    )?;
    if check != r {
        return Err("The reviewed move changed. Preview it again.".into());
    }
    let part = |m: &str, before, after| -> Result<Change> {
        let inherited = settings(c, m, 0)?
            .lookup(Kind::Category, &r.category, &r.flow)
            .inherited();
        Ok(Change {
            month: m.into(),
            plan_id: 0,
            category: r.category.clone(),
            flow: r.flow.clone(),
            kind: Kind::Category,
            period: Period::ThisMonth,
            before,
            inherited,
            after: Some(after),
        })
    };
    let changes = [
        part(month, r.from_override, r.from_after)?,
        part(&r.to_month, r.to_override, r.to_after)?,
    ];
    for change in &changes {
        change.apply(c)?;
    }
    let id = record(c, "move", &changes, None)?;
    Ok(json!({"id":0,"history_revision":id}))
}
fn commit_rate(c: &Connection, month: &str, r: budget_rates::Review) -> Result<Value> {
    let check = budget_rates::preview(
        c,
        budget_rates::Request {
            month: month.into(),
            category: r.category.clone(),
            flow: r.flow.clone(),
            amount: decimal(r.start.cents),
        },
    )?;
    if check != r {
        return Err("This recurring target or its exceptions changed. Preview it again.".into());
    }
    let change = Change {
        month: month.into(),
        plan_id: 0,
        category: r.category,
        flow: r.flow,
        kind: Kind::Category,
        period: Period::FromMonth,
        before: r.existing_cents,
        inherited: r.inherited_cents,
        after: Some(r.start.cents),
    };
    change.apply(c)?;
    let id = record(c, "recurring", &[change], None)?;
    Ok(json!({"id":0,"history_revision":id}))
}
fn undo(c: &Connection, month: &str, id: i64, expected: i64) -> Result<Value> {
    if expected != revision(c)? || latest(c)? != Some(id) {
        return Err(
            "Only the latest outstanding target edit can be undone. Refresh history.".into(),
        );
    }
    let raw: String = c.query_row("SELECT changes FROM budget_edits WHERE id=?1", [id], |r| {
        r.get(0)
    })?;
    let mut changes: Vec<Change> = serde_json::from_str(&raw)?;
    let first = changes.first().ok_or("Missing budget edit.")?;
    if first.month != month {
        return Err("Check the original edit month.".into());
    }
    let plan = first.plan_id;
    let moves = crate::categories::moves(c)?;
    for change in &mut changes {
        crate::categories::resolve(&mut change.category,id,&moves);
        std::mem::swap(&mut change.before, &mut change.after);
        change.apply(c)?;
    }
    let updated = record(c, "undo", &changes, Some(id))?;
    Ok(json!({"id":plan,"history_revision":updated,"reversed":id}))
}

// This boundary is shared by Monthly, Annual and the typed local assistant.
// A rejected second write or journal insert rolls back the entire request.
pub fn edit(
    c: &Connection,
    month: &str,
    change: Edit,
    approve: bool,
    expected: Option<i64>,
) -> Result<Value> {
    if !approve {
        return Err("Approve the reviewed budget plan change.".into());
    }
    if c.is_autocommit() {
        return Err("Budget edits require a transaction.".into());
    }
    if crate::date(month)?.day() != 1
        && !matches!(
            change,
            Edit::Undo { .. }
                | Edit::Baseline {
                    period: Period::ThisMonth | Period::MonthlyDefault,
                    ..
                }
        )
    {
        return Err("Choose calendar months for that operation.".into());
    }
    if let Some(version) = expected
        && revision(c)? != version
    {
        return Err("The household budget changed. Refresh and review the target again.".into());
    }
    match change {
        Edit::Recurring { review } => commit_rate(c, month, *review),
        Edit::Move { review } => commit_move(c, month, review),
        Edit::Undo { edit_id, revision } => undo(c, month, edit_id, revision),
        edit => {
            let delta = Change::from_edit(c, month, &edit)?;
            let mut result = budget_plan::apply(c, month, edit)?;
            if let Some(d) = delta.filter(|d| d.before != d.after) {
                let action = if d.after.is_some() { "set" } else { "reset" };
                result["history_revision"] = json!(record(c, action, &[d], None)?);
            }
            Ok(result)
        }
    }
}

// The legacy report form and the existing copy command also mutate dated
// baseline targets. Keep these edits visible and undoable in the same journal.
pub fn save_legacy(
    c: &Connection,
    month: &str,
    category: &str,
    flow: &str,
    amount: &str,
) -> Result<()> {
    budget_plan::month_ok(month)?;
    let tx = c.unchecked_transaction()?;
    let old = settings(&tx, month, 0)?
        .lookup(Kind::Category, category, flow)
        .this_month;
    edit(
        &tx,
        month,
        Edit::Baseline {
            category: category.into(),
            flow: flow.into(),
            kind: Kind::Category,
            period: Period::ThisMonth,
            expected_cents: old,
            amount: Some(amount.into()),
        },
        true,
        None,
    )?;
    tx.commit()?;
    Ok(())
}
pub fn copy_missing(c: &Connection, source: &str, dest: &str) -> Result<usize> {
    if c.is_autocommit() {
        return Err("Copying targets requires a transaction.".into());
    }
    let mut changes = Vec::new();
    let layers = settings(c, dest, 0)?;
    for (table, flow) in [("budgets", "Expense"), ("income_budgets", "Income")] {
        let mut q = c.prepare(&format!(
            "SELECT s.category,s.planned FROM {table} s WHERE s.month=?1
            AND NOT EXISTS(SELECT 1 FROM {table} d WHERE d.month=?2 AND d.category=s.category)
            ORDER BY s.category"
        ))?;
        let mut rows = q.query(params![source, dest])?;
        while let Some(row) = rows.next()? {
            changes.push(Change {
                month: dest.into(),
                plan_id: 0,
                inherited: layers
                    .lookup(Kind::Category, &row.get::<_, String>(0)?, flow)
                    .inherited(),
                category: row.get(0)?,
                flow: flow.into(),
                kind: Kind::Category,
                period: Period::ThisMonth,
                before: None,
                after: Some(row.get(1)?),
            });
        }
        drop(rows);
        c.execute(&format!("INSERT INTO {table}(month,category,planned) SELECT ?1,category,planned FROM {table} WHERE month=?2 ON CONFLICT(month,category) DO NOTHING"),params![dest,source])?;
    }
    record(c, "copy", &changes, None)?;
    Ok(changes.len())
}
