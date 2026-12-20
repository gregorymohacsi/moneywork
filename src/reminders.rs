//! Account-scoped bill reminders. The platform owns local time zone conversion,
//! device consent and delivery. These functions only read and save the rule.
use crate::{Result, bill_review, bills, date};
use chrono::{Days, NaiveDate, NaiveTime};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

const LOOKBACK: u64 = 7;
const WINDOW: u64 = 90;
const MAX_LEAD: u64 = 30;

// Created only on the first approved opt-in. Older v4 files remain readable
// without write access, including byte-for-byte read-only inspection.
fn install(c: &Connection) -> Result<()> {
    c.execute_batch(
        "
        CREATE TABLE IF NOT EXISTS reminder_identity (
            singleton INTEGER PRIMARY KEY CHECK(singleton=1), ledger TEXT NOT NULL
        );
        INSERT OR IGNORE INTO reminder_identity VALUES(1,lower(hex(randomblob(16))));
        CREATE TABLE IF NOT EXISTS bill_reminders(
            account_id INTEGER NOT NULL REFERENCES accounts(id),
            source TEXT NOT NULL CHECK(source IN ('once','recurring')),
            bill_id INTEGER NOT NULL, lead_days INTEGER NOT NULL CHECK(lead_days BETWEEN 0 AND 30),
            local_time TEXT NOT NULL, rule_id TEXT NOT NULL, revision INTEGER NOT NULL,
            PRIMARY KEY(account_id,source,bill_id)
        );",
    )?;
    // A deleted ID may be reused by SQLite. Never let its successor inherit consent.
    for (table, source) in [("planned", "once"), ("schedules", "recurring")] {
        for (name, op) in [
            ("delete", "AFTER DELETE"),
            ("income", "AFTER UPDATE OF cents"),
        ] {
            let guard = if name == "income" {
                "WHEN new.cents>=0"
            } else {
                ""
            };
            c.execute_batch(&format!(
                "CREATE TRIGGER IF NOT EXISTS reminder_{name}_{source}
                {op} ON {table} {guard} BEGIN DELETE FROM bill_reminders WHERE
                account_id=old.account_id AND source='{source}' AND bill_id=old.id; END;"
            ))?;
        }
    }
    Ok(())
}

#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
pub struct Bill {
    source: String,
    id: i64,
    name: String,
    start: String,
    end: Option<String>,
    frequency: String,
    cents: i64,
    category: String,
}
#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Rule {
    pub rule_id: String,
    revision: i64,
    lead_days: u64,
    local_time: String,
}
#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Change {
    today: String,
    source: String,
    bill_id: i64,
    enabled: bool,
    lead_days: u64,
    local_time: String,
}
#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
struct Notice {
    window: String,
    date: String,
    local_time: String,
    key: String,
}
#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
pub struct Preview {
    account_id: i64,
    ledger_id: Option<String>,
    change: Change,
    bill: Bill,
    prior: Option<Rule>,
    occurrences: Vec<Occurrence>,
}
#[derive(Debug, Deserialize, Serialize, PartialEq, Clone)]
#[serde(deny_unknown_fields)]
struct Occurrence {
    source: String,
    bill_id: i64,
    name: String,
    cents: i64,
    due: String,
    reminder: Option<Notice>,
}
#[derive(Debug, Serialize)]
pub struct Setting {
    bill: Bill,
    rule: Option<Rule>,
}
#[derive(Debug, Serialize)]
pub struct Plan {
    account_id: i64,
    ledger_id: Option<String>,
    today: String,
    from: String,
    through: String,
    schedule_through: String,
    settings: Vec<Setting>,
    events: Vec<Occurrence>,
}

type Settings = BTreeMap<(String, i64), Rule>;
fn load(c: &Connection, account: i64) -> Result<(Option<String>, Settings)> {
    let mut rules = Settings::new();
    if !c.query_row("SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='reminder_identity')",[],|r|r.get::<_,bool>(0))? {
        return Ok((None,rules))
    }
    let ledger = c.query_row(
        "SELECT ledger FROM reminder_identity WHERE singleton=1",
        [],
        |r| r.get(0),
    )?;
    let mut q=c.prepare("SELECT source,bill_id,rule_id,revision,lead_days,local_time FROM bill_reminders WHERE account_id=?1")?;
    for item in q.query_map([account], |r| {
        Ok((
            (r.get(0)?, r.get(1)?),
            Rule {
                rule_id: r.get(2)?,
                revision: r.get(3)?,
                lead_days: u64::from(r.get::<_, u16>(4)?),
                local_time: r.get(5)?,
            },
        ))
    })? {
        let (key, value) = item?;
        rules.insert(key, value);
    }
    Ok((Some(ledger), rules))
}

fn notice(
    today: NaiveDate,
    due: NaiveDate,
    source: &str,
    bill_id: i64,
    lead: u64,
    time: &str,
) -> Result<Notice> {
    if lead > MAX_LEAD
        || NaiveTime::parse_from_str(time, "%H:%M").is_err()
        || time.len() != 5
        || !time.bytes().enumerate().all(|(i, b)| {
            if i == 2 {
                b == b':'
            } else {
                b.is_ascii_digit()
            }
        })
    {
        return Err("Enter 0 to 30 days and a 24-hour local time (HH:mm).".into());
    }
    let day = due
        .checked_sub_days(Days::new(lead))
        .ok_or("Reminder date out of range")?;
    let offset = (day - today).num_days();
    let window = match offset {
        n if n < 0 => "elapsed",
        0 => "check_local_time",
        n if n > WINDOW as i64 => "outside_window",
        _ => "upcoming",
    };
    Ok(Notice {
        window: window.into(),
        date: day.to_string(),
        local_time: time.to_string(),
        key: format!("{source}/{bill_id}/{due}/bill-reminder"),
    })
}

pub fn upcoming(c: &Connection, account: i64, today: &str) -> Result<Plan> {
    if account <= 0 {
        return Err("Choose a bill account.".into());
    }
    let opening: String = c.query_row(
        "SELECT opening_date FROM accounts WHERE id=?1",
        [account],
        |r| r.get(0),
    )?;
    let now = date(today)?;
    let from = now
        .checked_sub_days(Days::new(LOOKBACK))
        .ok_or("Invalid date")?;
    let through = now
        .checked_add_days(Days::new(WINDOW + MAX_LEAD))
        .ok_or("Invalid date")?;
    let schedule_through = now
        .checked_add_days(Days::new(WINDOW))
        .ok_or("Invalid date")?;
    let (ledger_id, rules) = load(c, account)?;
    let mut settings = Vec::new();
    for v in bills::list(c, account)? {
        let bill: Bill = serde_json::from_value(v)?;
        if bill.cents >= 0 {
            continue;
        }
        let rule = rules.get(&(bill.source.clone(), bill.id)).cloned();
        settings.push(Setting { bill, rule });
    }
    let mut events = Vec::new();
    // This is the same effective occurrence set as Calendar. Matched entries
    // replace the scheduled cash movement there and never need a reminder.
    for item in bill_review::effective(c, account, from.max(date(&opening)?), through)? {
        if item.event.cents >= 0 || item.entry_id.is_some() {
            continue;
        }
        let reminder = rules
            .get(&(item.source.clone(), item.bill_id))
            .map(|rule| {
                notice(
                    now,
                    date(&item.event.date)?,
                    &item.source,
                    item.bill_id,
                    rule.lead_days,
                    &rule.local_time,
                )
            })
            .transpose()?;
        events.push(Occurrence {
            source: item.source,
            bill_id: item.bill_id,
            name: item.event.name,
            cents: item.event.cents,
            due: item.event.date,
            reminder,
        });
    }
    events.sort_by(|a, b| (&a.due, &a.source, a.bill_id).cmp(&(&b.due, &b.source, b.bill_id)));
    Ok(Plan {
        account_id: account,
        ledger_id,
        today: today.into(),
        from: from.to_string(),
        through: through.to_string(),
        schedule_through: schedule_through.to_string(),
        settings,
        events,
    })
}
pub fn preview(c: &Connection, account: i64, change: Change) -> Result<Preview> {
    let plan = upcoming(c, account, &change.today)?;
    let selected = plan
        .settings
        .into_iter()
        .find(|r| r.bill.source == change.source && r.bill.id == change.bill_id)
        .ok_or("Choose an existing outgoing bill in this account.")?;
    let today = date(&change.today)?;
    notice(
        today,
        date(&selected.bill.start)?,
        &change.source,
        change.bill_id,
        change.lead_days,
        &change.local_time,
    )?;
    let mut occurrences = Vec::new();
    for mut e in plan
        .events
        .into_iter()
        .filter(|e| e.source == change.source && e.bill_id == change.bill_id)
    {
        e.reminder = if change.enabled {
            Some(notice(
                today,
                date(&e.due)?,
                &e.source,
                e.bill_id,
                change.lead_days,
                &change.local_time,
            )?)
        } else {
            None
        };
        occurrences.push(e);
    }
    Ok(Preview {
        account_id: account,
        ledger_id: plan.ledger_id,
        change,
        bill: selected.bill,
        prior: selected.rule,
        occurrences,
    })
}

// Caller holds the existing assistant transaction. Re-read every displayed
// occurrence so an edit, match or a now-stale revision cannot silently pass.
pub fn save(c: &Connection, account: i64, reviewed: Preview, approve: bool) -> Result<Plan> {
    if !approve {
        return Err("Review and approve this bill reminder first.".into());
    }
    let change = &reviewed.change;
    if reviewed.account_id != account || preview(c, account, change.clone())? != reviewed {
        return Err("This bill or reminder changed. Preview it again.".into());
    }
    if change.enabled {
        if !reviewed
            .prior
            .as_ref()
            .is_some_and(|r| r.lead_days == change.lead_days && r.local_time == change.local_time)
        {
            install(c)?;
            c.execute(
                "INSERT INTO bill_reminders
                VALUES(?1,?2,?3,?4,?5,lower(hex(randomblob(16))),1)
                ON CONFLICT(account_id,source,bill_id) DO UPDATE SET lead_days=excluded.lead_days,
                    local_time=excluded.local_time,revision=revision+1",
                params![
                    account,
                    change.source,
                    change.bill_id,
                    i64::try_from(change.lead_days)?,
                    change.local_time
                ],
            )?;
        }
    } else if reviewed.prior.is_some() {
        c.execute(
            "DELETE FROM bill_reminders WHERE account_id=?1 AND source=?2 AND bill_id=?3",
            params![account, change.source, change.bill_id],
        )?;
    }
    upcoming(c, account, &change.today)
}
#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, db, dispatch};
    use serde_json::json;
    fn setup() -> Connection {
        let mut c = db(":memory:").unwrap();
        for id in 1..=2 {
            account(&c, &format!("Fictional {id}"), "Cash", "2026-12-01", 130000).unwrap();
        }
        for (id, amount, day, frequency) in [
            (1, "-90", "2027-01-03", "once"),
            (1, "-100", "2027-01-18", "monthly"),
            (1, "2000", "2027-01-18", "monthly_previous_weekday"),
            (2, "-250", "2027-01-02", "once"),
        ] {
            dispatch(&mut c,json!({"command":"save_bill","id":id,"bill_id":0,"source":"once","frequency":frequency,"amount":amount,"name":"Fictional item","category":"Home","start":day})).unwrap();
        }
        c
    }
    fn change() -> Change {
        Change {
            today: "2026-12-28".into(),
            source: "once".into(),
            bill_id: 1,
            enabled: true,
            lead_days: 4,
            local_time: "08:30".into(),
        }
    }
    #[test]
    fn reminder_window_includes_day_ninety_and_uses_effective_occurrences() {
        let mut c = setup();
        let mut req = change();
        req.source = "recurring".into();
        req.lead_days = 0;
        req.today = "2027-01-18".into();
        let plan = preview(&c, 1, req.clone()).unwrap();
        assert_eq!(
            plan.occurrences[0].reminder.as_ref().unwrap().window,
            "check_local_time"
        );
        assert_eq!(
            plan.occurrences[3].reminder.as_ref().unwrap().window,
            "upcoming"
        );
        assert_eq!(
            plan.occurrences[4].reminder.as_ref().unwrap().window,
            "outside_window"
        );
        req.today = "2027-01-19".into();
        let elapsed = preview(&c, 1, req.clone()).unwrap();
        assert_eq!(
            elapsed.occurrences[0].reminder.as_ref().unwrap().window,
            "elapsed"
        );
        dispatch(&mut c,json!({"command":"skip_bill","id":1,"source":"recurring","bill_id":1,"date":"2027-02-18","name":"Fictional item","cents":-10000})).unwrap();
        assert!(save(&c, 1, elapsed, true).is_err());
        let enabled = save(&c, 1, preview(&c, 1, req.clone()).unwrap(), true).unwrap();
        assert!(enabled.events.iter().all(|row| row.due != "2027-02-18"));
        let prior = load(&c, 1).unwrap().1;
        req.local_time = "19:12".into();
        save(&c, 1, preview(&c, 1, req).unwrap(), true).unwrap();
        let current = load(&c, 1).unwrap().1;
        let key = ("recurring".to_string(), 1);
        assert_eq!(prior[&key].rule_id, current[&key].rule_id);
        assert_eq!(current[&key].revision, 2);
    }
    #[test]
    fn old_file_read_is_inert_and_consent_is_per_bill_and_account() {
        let c = setup();
        let before = c.total_changes();
        let p = upcoming(&c, 1, &change().today).unwrap();
        assert_eq!(p.settings.len(), 2);
        assert!(p.events.iter().all(|r| r.reminder.is_none() && r.cents < 0));
        let first = preview(&c, 1, change()).unwrap();
        assert_eq!(
            first.occurrences[0].reminder.as_ref().unwrap().date,
            "2026-12-30"
        );
        assert!(save(&c, 1, first.clone(), false).is_err());
        assert!(save(&c, 2, first.clone(), true).is_err());
        assert!(preview(&c, 2, change()).is_err());
        assert_eq!(c.total_changes(), before);
        assert!(load(&c, 1).unwrap().0.is_none());
        let p = save(&c, 1, first.clone(), true).unwrap();
        assert_eq!(p.events.iter().filter(|e| e.reminder.is_some()).count(), 1);
        assert!(
            upcoming(&c, 2, &change().today)
                .unwrap()
                .events
                .iter()
                .all(|e| e.reminder.is_none())
        );
        assert!(save(&c, 1, first, true).is_err());
        let after = c.total_changes();
        save(&c, 1, preview(&c, 1, change()).unwrap(), true).unwrap();
        assert_eq!(after, c.total_changes());
        assert_eq!(
            c.query_row("SELECT count(*) FROM entries", [], |r| r.get::<_, i64>(0))
                .unwrap(),
            0
        );
    }
    #[test]
    fn settled_moved_deleted_and_reused_ids_cannot_queue_old_occurrence() {
        let mut c = setup();
        let first = preview(&c, 1, change()).unwrap();
        save(&c, 1, first, true).unwrap();
        let previous = preview(&c, 1, change()).unwrap();
        let key = previous.occurrences[0]
            .reminder
            .as_ref()
            .unwrap()
            .key
            .clone();
        let id=dispatch(&mut c,json!({"command":"add_entry","id":1,"date":"2027-01-02","payee":"Example","category":"Home","amount":"-90"})).unwrap()["id"].clone();
        let mut command = json!({"command":"match_bill","id":1,"source":"once","bill_id":1,"date":"2027-01-03","name":"Fictional item","cents":-9000,"entry_id":id});
        dispatch(&mut c, command.clone()).unwrap();
        assert!(preview(&c, 1, change()).unwrap().occurrences.is_empty());
        assert!(save(&c, 1, previous, true).is_err());
        command["command"] = json!("undo_bill_review");
        dispatch(&mut c, command.clone()).unwrap();
        command["command"] = json!("skip_bill");
        command["entry_id"] = json!(null);
        dispatch(&mut c, command).unwrap();
        assert!(preview(&c, 1, change()).unwrap().occurrences.is_empty());
        let mut v = json!({"command":"save_bill","id":1,"bill_id":1,"source":"once","name":"Fictional item","amount":"-90","frequency":"once","start":"2027-01-05"});
        dispatch(&mut c, v.clone()).unwrap();
        let changed = preview(&c, 1, change()).unwrap();
        assert_ne!(key, changed.occurrences[0].reminder.as_ref().unwrap().key);
        v["command"] = json!("remove_bill");
        dispatch(&mut c, v).unwrap();
        assert!(load(&c, 1).unwrap().1.is_empty());
        c.execute("INSERT INTO planned(id,account_id,date,name,cents) VALUES(1,1,'2027-01-03','Different',-9000)",[]).unwrap();
        assert!(preview(&c, 1, change()).unwrap().prior.is_none());
    }
    #[test]
    fn calendar_lead_is_independent_of_income_adjustment_and_utc() {
        let mut c = setup();
        let mut req = change();
        req.source = "recurring".into();
        req.today = "2027-04-01".into();
        req.lead_days = 2;
        let plan = preview(&c, 1, req.clone()).unwrap();
        assert_eq!(plan.occurrences[0].due, "2027-04-18");
        assert_eq!(
            plan.occurrences[0].reminder.as_ref().unwrap().date,
            "2027-04-16"
        );
        req.bill_id = 2;
        assert!(preview(&c, 1, req).is_err());
        let mut leap = change();
        leap.today = "2028-02-01".into();
        leap.lead_days = 1;
        c.execute("UPDATE planned SET date='2028-03-01' WHERE id=1", [])
            .unwrap();
        assert_eq!(
            preview(&c, 1, leap).unwrap().occurrences[0]
                .reminder
                .as_ref()
                .unwrap()
                .date,
            "2028-02-29"
        );
        for time in ["9:00", "24:00", "00:60", "9:30pm", "٠٨:٣٠", " 1:23"] {
            let mut req = change();
            req.local_time = time.into();
            assert!(preview(&c, 1, req).is_err());
        }
        let mut bad = change();
        bad.lead_days = 31;
        assert!(preview(&c, 1, bad).is_err());
        let mut modified = preview(&c, 1, change()).unwrap();
        modified.bill.cents = -1;
        assert!(save(&c, 1, modified, true).is_err());
        let activation = preview(&c, 1, change()).unwrap();
        save(&c, 1, activation, true).unwrap();
        dispatch(&mut c,json!({"command":"save_bill","id":1,"bill_id":1,"source":"once","frequency":"once","start":"2027-01-05","amount":"50","name":"Deposit"})).unwrap();
        assert!(load(&c, 1).unwrap().1.is_empty());
    }
}
