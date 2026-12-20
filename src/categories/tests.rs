use super::*;
use crate::{budget_history, db, dispatch};

fn change(c: &mut Connection, op: &str, s: &str, parent: &str, name: &str) -> Result<Value> {
    let expected = command(c, &json!({"command":"categories"}))?;
    dispatch(
        c,
        json!({"command":"change_category","operation":op,"expected":expected,
        "name":name,"parent":parent,"source":s,"flow":"Expense","group":"Everyday"}),
    )
}
#[test]
fn independent_categories_and_guards() -> Result<()> {
    let mut c = db(":memory:")?;
    let first = command(&mut c, &json!({"command":"categories"}))?;
    assert!(!has(&c, "category_list")?);
    change(&mut c, "new", "", "Housing", "Repairs")?;
    assert_eq!(tree(&c)?["housing / repairs"].uses, 0);
    assert!(!has(&c, "budget_edits")?);
    assert!(
        dispatch(
            &mut c,
            json!({"command":"change_category","expected":first})
        )
        .is_err()
    );
    assert!(change(&mut c, "new", "", "Housing", "repairs").is_err());
    assert!(change(&mut c, "delete", "Housing", "", "").is_err());
    assert!(change(&mut c, "edit", "Housing", "Housing / Repairs", "Loop").is_err());
    assert!(change(&mut c, "edit", "Uncategorised", "", "Custom").is_err());
    assert!(change(&mut c, "edit", "Housing", "Income", "Wrong").is_err());
    change(&mut c, "delete", "Housing / Repairs", "", "")?;
    assert!(!tree(&c)?.contains_key("housing / repairs"));
    Ok(())
}
#[test]
fn move_branch_keeps_shares_targets_undo_and_timing() -> Result<()> {
    let mut c = db(":memory:")?;
    crate::sample::create(&mut c)?;
    crate::what_if::install(&c)?;
    c.execute_batch("INSERT INTO entries(id,account_id,date,payee,cents,category,kind) VALUES(991,1,'2027-01-03','Fixture',-500,'Other','manual');
 INSERT INTO entry_splits VALUES(991,0,'Household / Groceries',-400),(991,1,'Household extras',-100);
 INSERT INTO planned(id,account_id,date,name,cents,category) VALUES(992,1,'2027-01-10','Food',-1100,'Household / Groceries');
 INSERT INTO scenarios(id,account_id,name) VALUES(993,1,'Timing test');
 INSERT INTO scenario_moves VALUES(993,'once',992,'2027-01-10','2027-01-11',0);
 INSERT INTO payee_rules VALUES(1,'Fixture','Household / Groceries');")?;
    budget_history::save_legacy(
        &c,
        "2027-01-01",
        "Household / Groceries",
        "Expense",
        "81.76",
    )?;
    let rev = budget_history::revision(&c)?;
    let old = crate::spending::activity(&c, None, "2027-01-01", "2027-01-31", None)?;
    assert!(change(&mut c, "delete", "Household / Groceries", "", "").is_err());
    assert!(change(&mut c, "merge", "Household / Groceries", "", "Transport").is_err());
    change(&mut c, "edit", "Household", "Housing", "Home")?;
    assert!(budget_history::revision(&c)? > rev);
    let new = crate::spending::activity(&c, None, "2027-01-01", "2027-01-31", None)?;
    assert_eq!(
        old.iter().map(|p| p.cents).sum::<i64>(),
        new.iter().map(|p| p.cents).sum::<i64>()
    );
    let food = "Housing / Home / Groceries";
    assert_eq!(
        c.query_row("SELECT revision FROM scenarios WHERE id=993", [], |r| r
            .get::<_, i64>(0))?,
        2
    );
    assert!(
        new.iter()
            .any(|p| p.entry_id == 991 && p.category == food && p.cents == -400)
    );
    assert!(
        new.iter()
            .any(|p| p.entry_id == 991 && p.category == "Household extras")
    );
    assert_eq!(
        c.query_row(
            "SELECT category FROM payee_rules WHERE payee='Fixture'",
            [],
            |r| r.get::<_, String>(0)
        )?,
        food
    );
    assert_eq!(
        c.query_row(
            "SELECT epoch FROM scenario_moves WHERE scenario_id=993",
            [],
            |r| r.get::<_, i64>(0)
        )?,
        1
    );
    assert_eq!(
        c.query_row(
            "SELECT planned FROM budgets WHERE category=? AND month='2027-01-01'",
            [food],
            |r| r.get::<_, i64>(0)
        )?,
        8176
    );
    let list = budget_history::list(&c, None)?;
    assert_eq!(list["edits"][0]["changes"][0]["category"], food);
    let tx = c.transaction()?;
    budget_history::edit(
        &tx,
        "2027-01-01",
        crate::budget_plan::Edit::Undo {
            edit_id: list["undo_id"].as_i64().unwrap(),
            revision: list["revision"].as_i64().unwrap(),
        },
        true,
        None,
    )?;
    tx.commit()?;
    assert!(!tree(&c)?.contains_key("household / groceries"));
    Ok(())
}
#[test]
fn rollback_and_merge() -> Result<()> {
    let mut c = db(":memory:")?;
    crate::sample::create(&mut c)?;
    c.execute_batch("INSERT INTO payee_rules VALUES(1,'Shop','New shop');")?;
    change(&mut c, "edit", "Travel", "", "Trips")?;
    c.execute_batch("CREATE TRIGGER fail_after_update BEFORE INSERT ON category_moves BEGIN SELECT RAISE(ABORT,'fixture'); END;")?;
    assert!(change(&mut c, "merge", "New shop", "Household", "Power").is_err());
    assert!(tree(&c)?.contains_key("new shop"));
    c.execute_batch("DROP TRIGGER fail_after_update")?;
    change(&mut c, "merge", "New shop", "Household", "Power")?;
    assert!(!tree(&c)?.contains_key("new shop"));
    Ok(())
}
