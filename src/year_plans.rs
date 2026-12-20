//! A named calendar year owns twelve normal, independent monthly target sets.
//! Archiving locks the plan. Actuals still come from the current register.
use crate::{
    Result,
    budget_history::{backfill::Note, revision},
    budget_plan::{self, Edit},
    budget_targets::Settings,
};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Serialize)]
pub struct Saved {
    pub id: i64,
    pub name: String,
    pub source_year: Option<i32>,
    pub archived: bool,
    pub ids: Vec<i64>,
    pub revisions: Vec<i64>,
    pub notes: Vec<Note>,
    pub salary: Option<crate::year_pay::Model>,
}
pub fn list(c: &Connection, year: i32) -> Result<Vec<Saved>> {
    let mut plans = vec![];
    if !c.table_exists(None, "year_plans")? {
        return Ok(plans);
    }
    let mut q=c.prepare("SELECT id,name,source_year,archived,notes FROM year_plans WHERE year=?1 ORDER BY archived,name COLLATE NOCASE,id")?;
    let mut m=c.prepare("SELECT p.id,p.revision,p.month FROM year_members y JOIN budget_plans p ON p.id=y.plan WHERE y.owner=?1 ORDER BY p.month")?;
    let mut s = q.query([year])?;
    while let Some(r) = s.next()? {
        let id = r.get(0)?;
        let mut ids = vec![];
        let mut revisions = vec![];
        let mut rows = m.query([id])?;
        while let Some(p) = rows.next()? {
            if p.get::<_, String>(2)? != format!("{year}-{:02}-01", ids.len() + 1) {
                return Err("Invalid calendar membership.".into());
            }
            ids.push(p.get(0)?);
            revisions.push(p.get(1)?);
        }
        if ids.len() != 12 {
            return Err("Incomplete saved year.".into());
        }
        plans.push(Saved {
            id,
            name: r.get(1)?,
            source_year: r.get(2)?,
            archived: r.get(3)?,
            ids,
            revisions,
            notes: serde_json::from_str(&r.get::<_, String>(4)?)?,
            salary: crate::year_pay::find(c, id)?,
        });
    }
    Ok(plans)
}
pub fn member(c: &Connection, id: i64) -> Result<bool> {
    Ok(id > 0
        && c.table_exists(None, "year_members")?
        && c.query_row(
            "SELECT EXISTS(SELECT 1 FROM year_members WHERE plan=?1)",
            [id],
            |r| r.get(0),
        )?)
}
pub fn check_edit(c: &Connection, id: i64, rename: bool) -> Result<()> {
    if member(c,id)? && (rename||c.query_row("SELECT archived FROM year_plans p JOIN year_members m ON p.id=m.owner WHERE m.plan=?1",[id],|r|r.get::<_,bool>(0))?){
        return Err("Archived budgets are read-only. Use Save as for an editable year. A year member cannot be renamed individually.".into())
    }
    Ok(())
}
pub fn link(
    c: &Connection,
    year: i32,
    name: &str,
    source: Option<i32>,
    ids: &[i64],
    notes: &[Note],
) -> Result<Saved> {
    if c.is_autocommit() || ids.len() != 12 {
        return Err("Expected twelve calendar plans in one transaction.".into());
    }
    c.execute_batch("CREATE TABLE IF NOT EXISTS year_plans(id INTEGER PRIMARY KEY,year INTEGER NOT NULL,name TEXT COLLATE NOCASE NOT NULL,source_year INTEGER,notes TEXT NOT NULL,archived INTEGER NOT NULL DEFAULT 0,UNIQUE(year,name));
    CREATE TABLE IF NOT EXISTS year_members(owner INTEGER NOT NULL REFERENCES year_plans(id),plan INTEGER PRIMARY KEY REFERENCES budget_plans(id));")?;
    c.execute(
        "INSERT INTO year_plans(year,name,source_year,notes) VALUES(?1,?2,?3,?4)",
        params![year, name, source, serde_json::to_string(notes)?],
    )?;
    let id = c.last_insert_rowid();
    for plan in ids {
        c.execute("INSERT INTO year_members VALUES(?1,?2)", [id, *plan])?;
    }
    Ok(list(c, year)?
        .into_iter()
        .find(|p| p.id == id)
        .ok_or("Missing year.")?)
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Change {
    year: i32,
    plan: i64,
    revisions: Vec<i64>,
    history_revision: i64,
    approve: bool,
    archive: bool,
    name: Option<String>,
    #[serde(default)]
    rename: bool,
}
pub fn change(c: &Connection, req: Change) -> Result<Value> {
    if c.is_autocommit()
        || !req.approve
        || revision(c)? != req.history_revision
        || !(1900..=9998).contains(&req.year)
    {
        return Err("Approve a current year preview.".into());
    }
    let plans = list(c, req.year)?;
    let chosen = if req.plan == 0 && req.revisions.is_empty() && !req.archive {
        None
    } else {
        Some(
            plans
                .iter()
                .find(|p| p.id == req.plan && p.revisions == req.revisions)
                .ok_or("Reopen the saved budget.")?,
        )
    };
    if req.archive {
        if req.rename
            || req.name.is_some()
            || c.execute(
                "UPDATE year_plans SET archived=1 WHERE id=?1 AND archived=0",
                [req.plan],
            )? != 1
        {
            return Err("Already archived.".into());
        }
        return Ok(json!({"id":req.plan,"archived":true}));
    }
    let name = req.name.as_deref().unwrap_or("").trim();
    if name.is_empty()
        || name.chars().any(char::is_control)
        || name.to_lowercase().contains("spreadsheet backfill")
    {
        return Err("Choose a new budget name.".into());
    }
    if req.rename {
        let p = chosen.ok_or("Choose a named year.")?;
        if p.archived || name.chars().count() > 80 || name.eq_ignore_ascii_case("Baseline") {
            return Err("Choose an editable year and a distinct name.".into());
        }
        c.execute(
            "UPDATE year_plans SET name=?2 WHERE id=?1",
            params![p.id, name],
        )?;
        for id in &p.ids {
            c.execute(
                "UPDATE budget_plans SET revision=revision+1,name=?2 WHERE id=?1",
                params![id, name],
            )?;
        }
        return Ok(json!({"id":p.id,"name":name}));
    }
    let mut ids = vec![];
    for i in 0..12 {
        let month = format!("{}-{:02}-01", req.year, i + 1);
        let plan = chosen.map_or(0, |p| p.ids[i]);
        let targets = budget_plan::targets(c, &month, plan)?;
        let data = Settings::read(c, &month, plan, &targets)?;
        let new = budget_plan::apply(
            c,
            &month,
            Edit::Create {
                name: name.to_string(),
            },
        )?;
        let id = new["id"].as_i64().ok_or("Missing month")?;
        let mut revision = 1;
        let amount = |n: i64| Some(format!("{}.{:02}", n / 100, n % 100));
        for ((_, income), (cat, layer)) in data.categories {
            if let Some(n) = layer.effective() {
                budget_plan::apply(
                    c,
                    &month,
                    Edit::Target {
                        id,
                        revision,
                        category: cat,
                        flow: if income { "Income" } else { "Expense" }.into(),
                        amount: amount(n),
                    },
                )?;
                revision += 1;
            }
        }
        for (_, (cat, layer)) in data.caps {
            if let Some(n) = layer.effective() {
                budget_plan::apply(
                    c,
                    &month,
                    Edit::GroupCap {
                        id,
                        revision,
                        category: cat,
                        expected_cents: None,
                        amount: amount(n),
                    },
                )?;
                revision += 1;
            }
        }
        ids.push(id);
    }
    let copy = link(
        c,
        req.year,
        name,
        None,
        &ids,
        chosen.map_or(&[], |p| p.notes.as_slice()),
    )?;
    if req.plan > 0 {
        crate::year_pay::copy(c, req.plan, copy.id)?;
    }
    Ok(json!({"id":copy.id,"plan":list(c,req.year)?.into_iter().find(|p|p.id==copy.id)}))
}
