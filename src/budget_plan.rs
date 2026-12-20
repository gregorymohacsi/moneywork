use crate::{Result, cents, date};
use chrono::Datelike;
use rusqlite::{Connection, params};
use serde::Deserialize;
use serde_json::{Value, json};

#[derive(Deserialize)]
#[serde(tag = "operation", rename_all = "snake_case", deny_unknown_fields)]
pub enum Edit {
    Recurring {
        review: Box<crate::budget_rates::Review>,
    },
    Move {
        review: crate::budget_history::MoveReview,
    },
    Undo {
        edit_id: i64,
        revision: i64,
    },
    Create {
        name: String,
    },
    Rename {
        id: i64,
        revision: i64,
        name: String,
    },
    Baseline {
        category: String,
        flow: String,
        kind: crate::budget_targets::Kind,
        period: crate::budget_targets::Period,
        #[serde(deserialize_with = "Option::<i64>::deserialize")]
        expected_cents: Option<i64>,
        #[serde(deserialize_with = "Option::<String>::deserialize")]
        amount: Option<String>,
    },
    GroupCap {
        id: i64,
        revision: i64,
        category: String,
        #[serde(deserialize_with = "Option::<i64>::deserialize")]
        expected_cents: Option<i64>,
        #[serde(deserialize_with = "Option::<String>::deserialize")]
        amount: Option<String>,
    },
    Target {
        id: i64,
        revision: i64,
        category: String,
        flow: String,
        #[serde(deserialize_with = "Option::<String>::deserialize")]
        amount: Option<String>,
    },
}
pub(crate) fn month_ok(month: &str) -> Result<()> {
    if date(month)?.day() != 1 {
        return Err("Use the first date of the budget month.".into());
    }
    Ok(())
}
fn exists(c: &Connection) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='budget_plans')",
        [],
        |r| r.get(0),
    )?)
}
fn plan_name(name: &str) -> Result<&str> {
    let n = name.trim();
    if n.is_empty() || n.chars().count() > 80 || n.eq_ignore_ascii_case("Baseline") {
        return Err("Choose a distinct plan name of 1–80 characters.".into());
    }
    Ok(n)
}
pub fn list(c: &Connection, month: &str) -> Result<Value> {
    month_ok(month)?;
    if !exists(c)? {
        return Ok(json!([]));
    }
    let mut q = c.prepare(
        "SELECT id,name,revision FROM budget_plans WHERE month=?1 ORDER BY name COLLATE NOCASE,id",
    )?;
    let mut plans = vec![];
    let mut rows = q.query([month])?;
    while let Some(r) = rows.next()? {
        let id = r.get::<_, i64>(0)?;
        let mut plan=json!({"id":id,"name":r.get::<_,String>(1)?,"revision":r.get::<_,i64>(2)?});
        if crate::year_plans::member(c, id)? {
            plan["year_member"] = json!(true);
        }
        plans.push(plan);
    }
    Ok(json!(plans))
}
pub fn targets(c: &Connection, month: &str, id: i64) -> Result<Vec<(String, bool, i64)>> {
    if id == 0 {
        return Ok(Vec::new());
    }
    if !exists(c)?
        || !c.query_row(
            "SELECT EXISTS(SELECT 1 FROM budget_plans WHERE month=?1 AND id=?2)",
            params![month, id],
            |r| r.get::<_, bool>(0),
        )?
    {
        return Err("Choose a budget plan for this month.".into());
    }
    let mut q=c.prepare("SELECT category,income,amount FROM budget_plan_targets WHERE plan_id=?1 ORDER BY category,income")?;
    Ok(
        q.query_map([id], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)))?
            .collect::<rusqlite::Result<Vec<_>>>()?,
    )
}
// Only the history coordinator calls this primitive, inside the same transaction.
pub(crate) fn apply(c: &Connection, month: &str, change: Edit) -> Result<Value> {
    // Non-first keys are fixed-period overrides in the baseline only.
    if date(month)?.day() != 1
        && (!matches!(
            change,
            Edit::Baseline {
                period: crate::budget_targets::Period::ThisMonth
                    | crate::budget_targets::Period::MonthlyDefault,
                ..
            }
        ) || date(month)?.day() > 28)
    {
        return Err("Invalid fixed-period edit.".into());
    }
    let id = match change {
        Edit::Recurring { .. } | Edit::Move { .. } | Edit::Undo { .. } => {
            return Err("Expected a single target or plan change.".into());
        }
        Edit::Baseline {
            category,
            flow,
            kind,
            period,
            expected_cents,
            amount,
        } => {
            crate::budget_targets::edit(
                c,
                month,
                &category,
                &flow,
                kind,
                period,
                0,
                expected_cents,
                amount,
            )?;
            return Ok(json!({"id":0}));
        }
        Edit::Create { name } => {
            let name = plan_name(&name)?;
            c.execute_batch("CREATE TABLE IF NOT EXISTS budget_plans(id INTEGER PRIMARY KEY,month TEXT NOT NULL,name TEXT NOT NULL COLLATE NOCASE,revision INTEGER NOT NULL DEFAULT 1,UNIQUE(month,name));
            CREATE TABLE IF NOT EXISTS budget_plan_targets(plan_id INTEGER NOT NULL REFERENCES budget_plans(id) ON DELETE CASCADE,category TEXT COLLATE NOCASE NOT NULL,income INTEGER NOT NULL,amount INTEGER NOT NULL CHECK(amount>=0),PRIMARY KEY(plan_id,category,income));")?;
            c.execute(
                "INSERT INTO budget_plans(month,name) VALUES(?1,?2)",
                params![month, name],
            )?;
            c.last_insert_rowid()
        }
        edit => {
            let (id, version) = match &edit {
                Edit::Rename { id, revision, .. }
                | Edit::Target { id, revision, .. }
                | Edit::GroupCap { id, revision, .. } => (*id, *revision),
                _ => unreachable!(),
            };
            crate::year_plans::check_edit(c,id,matches!(edit,Edit::Rename{..}))?;
            if !exists(c)?||c.execute("UPDATE budget_plans SET revision=revision+1 WHERE id=?1 AND month=?2 AND revision=?3",params![id,month,version])?!=1{return Err("The budget plan changed or belongs to another month. Reopen it.".into());}
            match edit {
                Edit::GroupCap {
                    category,
                    expected_cents,
                    amount,
                    ..
                } => {
                    crate::budget_targets::edit(
                        c,
                        month,
                        &category,
                        "Expense",
                        crate::budget_targets::Kind::GroupCap,
                        crate::budget_targets::Period::ThisMonth,
                        id,
                        expected_cents,
                        amount,
                    )?;
                }
                Edit::Rename { name, .. } => {
                    c.execute(
                        "UPDATE budget_plans SET name=?2 WHERE id=?1",
                        params![id, plan_name(&name)?],
                    )?;
                }
                Edit::Target {
                    category,
                    flow,
                    amount,
                    ..
                } => {
                    let cat = category.trim();
                    if cat.is_empty() || crate::transfer_review::transfer_label(&cat) {
                        return Err("Choose a budget category.".into());
                    }
                    let income = match flow.as_str() {
                        "Income" => true,
                        "Expense" => false,
                        _ => return Err("Choose Income or Expense.".into()),
                    };
                    if let Some(amount) = amount {
                        let n = cents(&amount)?;
                        if n < 0 {
                            return Err("Enter a nonnegative target.".into());
                        }
                        c.execute("INSERT INTO budget_plan_targets VALUES(?1,?2,?3,?4) ON CONFLICT(plan_id,category,income) DO UPDATE SET amount=excluded.amount",params![id,cat,income,n])?;
                    } else {
                        c.execute("DELETE FROM budget_plan_targets WHERE plan_id=?1 AND category=?2 AND income=?3",params![id,cat,income])?;
                    }
                }
                _ => unreachable!(),
            };
            id
        }
    };
    let revision: i64 =
        c.query_row("SELECT revision FROM budget_plans WHERE id=?1", [id], |r| {
            r.get(0)
        })?;
    Ok(json!({"id":id,"revision":revision}))
}
