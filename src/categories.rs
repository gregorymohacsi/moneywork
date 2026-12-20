//! File-local category catalogue. Existing files require no migration on open.
//! Historical statements and forecast snapshots remain as captured.
use crate::{Result, get_i, get_str};
use rusqlite::{Connection, TransactionBehavior, params};
use serde::Serialize;
use serde_json::{Value, json};
use std::collections::BTreeMap;
#[cfg(test)]
mod tests;

const SEP: &str = " / ";
const START: &[&str] = &[
    "Uncategorised",
    "Income / Salary",
    "Housing / Mortgage interest",
    "Household / Groceries",
    "Household / Power",
    "Education / School fees",
    "Transport",
    "Insurance",
    "Travel",
    "Healthcare",
    "Subscriptions",
    "Other",
];
// Only live category references. Keep recovery data consistent when undoing a loan or transfer.
const REFS: &[(&str, &str, &str)] = &[
    ("entries", "category", "cents>0"),
    ("entry_splits", "category", "cents>0"),
    ("planned", "category", "cents>0"),
    ("schedules", "category", "cents>0"),
    ("scenario_events", "category", "cents>0"),
    ("bill_review", "category", "cents>0"),
    ("payee_rules", "category", "0"),
    ("transfer_review_original", "old_category", "0"),
    ("loan_payments", "cash_category", "0"),
    ("loan_payments", "loan_category", "0"),
    ("budgets", "category", "0"),
    ("income_budgets", "category", "1"),
    ("budget_rules", "category", "income"),
    ("budget_plan_targets", "category", "income"),
    ("budget_rates", "category", "income"),
];
fn has(c: &Connection, table: &str) -> Result<bool> {
    Ok(c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_schema WHERE type='table' AND name=?)",
        [table],
        |r| r.get(0),
    )?)
}
fn protected(path: &str) -> bool {
    crate::transfer_review::reserved(path) || ["Transfer", "Uncategorised", "Loan payment"]
        .iter()
        .any(|s| path.eq_ignore_ascii_case(s))
}
fn under(path: &str, root: &str) -> bool {
    path.eq_ignore_ascii_case(root)
        || path
            .get(..root.len())
            .is_some_and(|s| s.eq_ignore_ascii_case(root))
            && path[root.len()..].starts_with(SEP)
}
#[derive(Serialize, Clone)]
struct Node {
    path: String,
    flow: String,
    group: String,
    uses: i64,
    targets: i64,
}
type Tree = BTreeMap<String, Node>;
fn add(tree: &mut Tree, path: &str, income: bool, n: i64, target: bool) {
    if path.trim().is_empty()
        || crate::transfer_review::reserved(path)
        || path.eq_ignore_ascii_case("Transfer")
        || path.eq_ignore_ascii_case("Loan payment")
    {
        return;
    }
    let mut part = path;
    loop {
        let row = tree
            .entry(part.to_ascii_lowercase())
            .or_insert_with(|| Node {
                path: part.into(),
                flow: if income { "Income" } else { "Expense" }.into(),
                group: String::new(),
                uses: 0,
                targets: 0,
            });
        row.uses += n;
        if target {
            row.targets += n;
        }
        if let Some((parent, _)) = part.rsplit_once(SEP) {
            part = parent;
        } else {
            break;
        }
    }
}
fn tree(c: &Connection) -> Result<Tree> {
    let mut tree = Tree::new();
    if has(c, "category_list")? {
        let mut q =
            c.prepare("SELECT path,flow,report_group FROM category_list ORDER BY length(path)")?;
        let mut rows = q.query([])?;
        while let Some(r) = rows.next()? {
            let path: String = r.get(0)?;
            add(
                &mut tree,
                &path,
                r.get::<_, String>(1)? == "Income",
                0,
                false,
            );
            if let Some(n) = tree.get_mut(&path.to_ascii_lowercase()) {
                n.group = r.get(2)?;
            }
        }
    } else {
        for path in START {
            add(&mut tree, path, path.starts_with("Income / "), 0, false);
        }
    }
    for &(table, col, inc) in REFS.iter().rev() {
        if !has(c, table)? {
            continue;
        }
        let mut q = c.prepare(&format!(
            "SELECT {col},min({inc}),count(*) FROM {table} GROUP BY {col} COLLATE NOCASE"
        ))?;
        let mut rows = q.query([])?;
        while let Some(r) = rows.next()? {
            add(
                &mut tree,
                &r.get::<_, String>(0)?,
                r.get(1)?,
                r.get(2)?,
                table.contains("budget"),
            );
        }
    }
    if has(c, "year_salary_models")? {
        let mut q = c.prepare("SELECT json_extract(model,'$.category') FROM year_salary_models")?;
        for name in q.query_map([], |r| r.get::<_, String>(0))? {
            add(&mut tree, &name?, true, 1, true);
        }
    }
    Ok(tree)
}

pub(crate) fn moves(c: &Connection) -> Result<Vec<(i64, String, String)>> {
    if !has(c, "category_moves")? {
        return Ok(vec![]);
    }
    let mut q =
        c.prepare("SELECT through_id,source,destination FROM category_moves ORDER BY id")?;
    Ok(q.query_map([], |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)))?
        .collect::<rusqlite::Result<_>>()?)
}
pub(crate) fn move_count(c: &Connection) -> Result<i64> {
    if !has(c, "category_moves")? {
        return Ok(0);
    }
    Ok(c.query_row("SELECT count(*) FROM category_moves", [], |r| r.get(0))?)
}
pub(crate) fn resolve(path: &mut String, edit: i64, moves: &[(i64, String, String)]) {
    for (through, from, to) in moves {
        if edit <= *through && under(path, from) {
            path.replace_range(..from.len(), to);
        }
    }
}
fn relocate(c: &Connection, source: &str, dest: &str) -> Result<()> {
    // Match an exact path segment, including literal % and _ in names.
    let condition = |col: &str| {
        format!(
            "({col}=?1 COLLATE NOCASE OR substr({col},1,length(?1)+3)=(?1||' / ') COLLATE NOCASE)"
        )
    };
    let replace = |col: &str| format!("?2||substr({col},length(?1)+1)");
    for &(table, col, _) in REFS {
        if !has(c, table)? {
            continue;
        }
        let test = condition(col);
        if table == "entry_splits" {
            c.execute(&format!("INSERT INTO split_versions(entry_id,revision) SELECT DISTINCT entry_id,1 FROM entry_splits WHERE {test} ON CONFLICT(entry_id) DO UPDATE SET revision=revision+1"),[source])?;
            c.execute(&format!("UPDATE account_revisions SET rev=rev+1 WHERE account_id IN (SELECT account_id FROM entries WHERE id IN (SELECT entry_id FROM entry_splits WHERE {test}))"),[source])?;
        }
        if table == "scenario_events" {
            c.execute(&format!("UPDATE scenarios SET revision=revision+1 WHERE id IN (SELECT scenario_id FROM scenario_events WHERE {test})"),[source])?;
        }
        if (table == "budget_rules" || table == "budget_plan_targets") && has(c, "budget_plans")? {
            c.execute(&format!("UPDATE budget_plans SET revision=revision+1 WHERE id IN (SELECT plan_id FROM {table} WHERE {test})"),[source])?;
        }
        // The schedule triggers retire timing assumptions on a source edit.
        // Carry only currently active timing moves to the new epoch for a label-only change.
        let timed = matches!(table, "planned" | "schedules") && has(c, "scenario_moves")?;
        let kind = if table == "planned" {
            "once"
        } else {
            "recurring"
        };
        if timed {
            let active=format!("m.source=?3 AND EXISTS(
                SELECT 1 FROM {table} b JOIN scenarios s ON s.id=m.scenario_id AND s.account_id=b.account_id
                WHERE b.id=m.bill_id AND {} AND b.category COLLATE BINARY != {}
                AND m.epoch=coalesce((SELECT epoch FROM timing_epochs t
                  WHERE t.account_id=b.account_id AND t.source=m.source AND t.bill_id=b.id),0))",
                condition("b.category"),replace("b.category"));
            c.execute(
                &format!(
                    "UPDATE scenarios SET revision=revision+1 WHERE id IN
                (SELECT m.scenario_id FROM scenario_moves m WHERE {active})"
                ),
                params![source, dest, kind],
            )?;
            c.execute(
                &format!("UPDATE scenario_moves AS m SET epoch=epoch+1 WHERE {active}"),
                params![source, dest, kind],
            )?;
        }
        c.execute(
            &format!("UPDATE {table} SET {col}={} WHERE {test}", replace(col)),
            params![source, dest],
        )?;
    }
    if has(c, "year_salary_models")? {
        let expr = "json_extract(model,'$.category')";
        c.execute(
            &format!(
                "UPDATE year_salary_models SET model=json_set(model,'$.category',{}) WHERE {}",
                replace(expr),
                condition(expr)
            ),
            params![source, dest],
        )?;
    }
    let through: i64 = if has(c, "budget_edits")? {
        c.query_row("SELECT coalesce(max(id),0) FROM budget_edits", [], |r| {
            r.get(0)
        })?
    } else {
        0
    };
    c.execute_batch("CREATE TABLE IF NOT EXISTS category_moves(id INTEGER PRIMARY KEY,through_id INTEGER NOT NULL,source TEXT NOT NULL,destination TEXT NOT NULL)")?;
    c.execute(
        "INSERT INTO category_moves(through_id,source,destination) VALUES(?,?,?)",
        params![through, source, dest],
    )?;
    Ok(())
}
fn snapshot(c: &Connection, tree: &Tree) -> Result<Value> {
    let version: i64 = if has(c, "category_version")? {
        c.query_row("SELECT revision FROM category_version", [], |r| r.get(0))?
    } else {
        0
    };
    Ok(json!({"revision":version,"rows":tree.values().collect::<Vec<_>>(),"moves":moves(c)?}))
}
pub(crate) fn catalog(c: &Connection) -> Result<Value> {
    snapshot(c, &tree(c)?)
}

pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let write = v["command"] == "change_category";
    let tx = c.transaction_with_behavior(if write {
        TransactionBehavior::Immediate
    } else {
        TransactionBehavior::Deferred
    })?;
    if !write {
        return catalog(&tx);
    }
    let mut tree = tree(&tx)?;
    let current = snapshot(&tx, &tree)?;
    if v["expected"] != current {
        return Err("Categories or their use changed. Reopen Categories and review again.".into());
    }
    let op = get_str(v, "operation")?;
    let source = get_str(v, "source")?;
    let parent = get_str(v, "parent")?;
    let name = get_str(v, "name")?.trim();
    let flow = get_str(v, "flow")?;
    let group = get_str(v, "group")?.trim();
    if !matches!(op, "new" | "edit" | "delete" | "merge") || !matches!(flow, "Income" | "Expense") {
        return Err("Invalid category operation or flow.".into());
    }
    if op != "new" && protected(source) {
        return Err("This system category cannot be changed.".into());
    }
    let old = if op == "new" {
        None
    } else {
        Some(
            tree.get(&source.to_ascii_lowercase())
                .ok_or("Choose an existing category.")?
                .clone(),
        )
    };
    let children = tree
        .values()
        .any(|n| under(&n.path, source) && !n.path.eq_ignore_ascii_case(source));
    if op == "delete" {
        if children || old.unwrap().uses != 0 {
            return Err(
                "Only unused categories without children can be deleted. Move them first.".into(),
            );
        }
        tree.remove(&source.to_ascii_lowercase());
    } else {
        if !parent.is_empty() {
            let p = tree
                .get(&parent.to_ascii_lowercase())
                .ok_or("Choose a parent from the list.")?;
            if (op != "new" && under(parent, source)) || protected(parent) || p.flow != flow {
                return Err("Choose a parent of the same type outside this branch.".into());
            }
        }
        if name.is_empty()
            || name.contains('/')
            || name.chars().any(char::is_control)
            || name.chars().count() > 100
            || group.chars().count() > 100
            || group.chars().any(char::is_control)
        {
            return Err("Use a name up to 100 characters and choose the parent separately.".into());
        }
        let dest = if parent.is_empty() {
            name.to_owned()
        } else {
            format!("{parent}{SEP}{name}")
        };
        if protected(&dest) {
            return Err("This category name is reserved.".into());
        }
        let exists = tree.get(&dest.to_ascii_lowercase());
        if let Some(ref old) = old {
            if old.flow != flow && (children || old.uses > 0) {
                return Err("A category in use must keep its income or expense type.".into());
            }
        }
        if op == "merge" {
            let target = exists.ok_or("Choose an existing destination.")?;
            if children
                || old.as_ref().unwrap().targets != 0
                || target.flow != flow
                || source.eq_ignore_ascii_case(&dest)
            {
                return Err("Merge requires a different category of the same type. Move children and budget targets first.".into());
            }
        } else if exists.is_some() && (op == "new" || !dest.eq_ignore_ascii_case(source)) {
            return Err("That category already exists. Choose another name or use Merge.".into());
        }
        if op != "new" && dest != source {
            relocate(&tx, source, &dest)?;
            let branch: Vec<_> = tree
                .values()
                .filter(|n| under(&n.path, source))
                .cloned()
                .collect();
            for mut row in branch {
                tree.remove(&row.path.to_ascii_lowercase());
                if op != "merge" {
                    row.path.replace_range(..source.len(), &dest);
                    tree.insert(row.path.to_ascii_lowercase(), row);
                }
            }
        }
        if op != "merge" {
            tree.insert(
                dest.to_ascii_lowercase(),
                Node {
                    path: dest,
                    flow: flow.into(),
                    group: group.into(),
                    uses: 0,
                    targets: 0,
                },
            );
        }
    }
    tx.execute_batch("CREATE TABLE IF NOT EXISTS category_list(path TEXT PRIMARY KEY COLLATE NOCASE,flow TEXT NOT NULL,report_group TEXT NOT NULL);
 CREATE TABLE IF NOT EXISTS category_version(id INTEGER PRIMARY KEY,revision INTEGER NOT NULL);
 INSERT INTO category_version VALUES(1,1) ON CONFLICT(id) DO UPDATE SET revision=revision+1;
 DELETE FROM category_list;")?;
    for row in tree.values() {
        tx.execute(
            "INSERT INTO category_list VALUES(?,?,?)",
            params![row.path, row.flow, row.group],
        )?;
    }
    tx.commit()?;
    Ok(json!(true))
}
pub fn activity_report(c: &Connection, v: &Value) -> Result<Value> {
    let from = get_str(v, "from")?;
    let through = get_str(v, "through")?;
    if crate::date(from)? > crate::date(through)? {
        return Err("Check report dates.".into());
    }
    let id = get_i(v, "id")?;
    Ok(serde_json::to_value(crate::spending::activity(
        c,
        (id != 0).then_some(id),
        from,
        through,
        None,
    )?)?)
}
