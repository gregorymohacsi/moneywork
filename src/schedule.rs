use super::{Event, Result, cents, date, get_i, get_str};
use chrono::{Datelike, Days, NaiveDate};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct Schedule {
    pub id: i64,
    pub account_id: i64,
    pub name: String,
    pub start: String,
    pub end: Option<String>,
    pub cents: i64,
    pub frequency: String,
}

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch(
        "CREATE TABLE IF NOT EXISTS schedules(
      id INTEGER PRIMARY KEY, account_id INTEGER NOT NULL REFERENCES accounts(id),
      name TEXT NOT NULL, start TEXT NOT NULL, end TEXT, cents INTEGER NOT NULL,
      frequency TEXT NOT NULL CHECK(frequency IN ('weekly','fortnightly','monthly','annual'))
    );",
    )?;
    if !c.query_row("SELECT EXISTS(SELECT 1 FROM pragma_table_info(\'schedules\') WHERE name=\'previous_weekday\')",[],|r|r.get::<_,bool>(0))? { c.execute_batch("ALTER TABLE schedules ADD COLUMN previous_weekday INTEGER NOT NULL DEFAULT 0 CHECK(previous_weekday IN(0,1))")?; }
    Ok(())
}
fn validate(s: &Schedule) -> Result<()> {
    let start = date(&s.start)?;
    if let Some(ref end) = s.end {
        if date(end)? < start {
            return Err("Schedule end predates start".into());
        }
    }
    if s.name.trim().is_empty() || s.cents == 0 {
        return Err("Schedule needs a description and nonzero amount".into());
    }
    if !matches!(
        s.frequency.as_str(),
        "weekly" | "fortnightly" | "monthly" | "monthly_previous_weekday" | "annual"
    ) {
        return Err("Unknown schedule frequency".into());
    }
    Ok(())
}
fn month_day(y: i32, m: u32, d: u32) -> Option<NaiveDate> {
    (1..=d)
        .rev()
        .find_map(|day| NaiveDate::from_ymd_opt(y, m, day))
}
fn occurs(s: &Schedule, anchor: NaiveDate, d: NaiveDate) -> bool {
    let elapsed = d.signed_duration_since(anchor).num_days();
    if elapsed < 0 {
        return false;
    }
    match s.frequency.as_str() {
        "weekly" => elapsed % 7 == 0,
        "fortnightly" => elapsed % 14 == 0,
        "monthly" | "monthly_previous_weekday" => {
            month_day(d.year(), d.month(), anchor.day()) == Some(d)
        }
        "annual" => month_day(d.year(), anchor.month(), anchor.day()) == Some(d),
        _ => false,
    }
}
pub(crate) fn effective_day(nominal: NaiveDate, adjust: bool) -> Result<NaiveDate> {
    let back = if adjust {
        match nominal.weekday() {
            chrono::Weekday::Sat => 1,
            chrono::Weekday::Sun => 2,
            _ => 0,
        }
    } else {
        0
    };
    nominal
        .checked_sub_days(Days::new(back))
        .ok_or_else(|| "Date overflow".into())
}
pub fn expand(s: &Schedule, from: NaiveDate, to: NaiveDate) -> Result<Vec<Event>> {
    validate(s)?;
    let anchor = date(&s.start)?;
    let adjust = s.frequency == "monthly_previous_weekday";
    let nominal_end = if adjust {
        to.checked_add_days(Days::new(2)).unwrap_or(NaiveDate::MAX)
    } else {
        to
    };
    let last = match &s.end {
        Some(e) => date(e)?.min(nominal_end),
        None => nominal_end,
    };
    if to < from || to.signed_duration_since(from).num_days() > 3660 {
        return Err("Invalid schedule horizon".into());
    }
    let mut d = from.max(anchor);
    let mut result = Vec::new();
    while d <= last {
        let effective = effective_day(d, adjust)?;
        if occurs(s, anchor, d) && effective >= from && effective <= to {
            result.push(Event {
                date: effective.to_string(),
                name: s.name.clone(),
                cents: s.cents,
            });
        }
        if d == last {
            break;
        }
        d = d.checked_add_days(Days::new(1)).ok_or("Date overflow")?;
    }
    Ok(result)
}
pub fn list(c: &Connection, account_id: i64) -> Result<Vec<Schedule>> {
    let mut q=c.prepare("SELECT id,account_id,name,start,end,cents,CASE WHEN previous_weekday=1 THEN \'monthly_previous_weekday\' ELSE frequency END FROM schedules WHERE account_id=?1 ORDER BY start,id")?;
    let rows = q
        .query_map([account_id], |r| {
            Ok(Schedule {
                id: r.get(0)?,
                account_id: r.get(1)?,
                name: r.get(2)?,
                start: r.get(3)?,
                end: r.get(4)?,
                cents: r.get(5)?,
                frequency: r.get(6)?,
            })
        })?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(rows)
}

pub fn command(c: &Connection, v: &Value) -> Result<Value> {
    let account_id = get_i(v, "id")?;
    match get_str(v, "command")? {
        "schedules" => Ok(json!(list(c, account_id)?)),
        "save_schedule" => {
            let s = Schedule {
                id: v["schedule_id"].as_i64().unwrap_or(0),
                account_id,
                name: get_str(v, "name")?.trim().to_owned(),
                start: get_str(v, "start")?.to_owned(),
                end: v["end"]
                    .as_str()
                    .filter(|x| !x.trim().is_empty())
                    .map(|x| x.to_owned()),
                cents: cents(get_str(v, "amount")?)?,
                frequency: get_str(v, "frequency")?.to_owned(),
            };
            validate(&s)?;
            let adjust = s.frequency == "monthly_previous_weekday";
            let stored = if adjust { "monthly" } else { &s.frequency };
            if adjust {
                let opening: String = c.query_row(
                    "SELECT opening_date FROM accounts WHERE id=?1",
                    [account_id],
                    |r| r.get(0),
                )?;
                if effective_day(date(&s.start)?, true)? < date(&opening)? {
                    return Err("Adjusted first payment predates the account.".into());
                }
            }
            if s.id == 0 {
                c.execute("INSERT INTO schedules(account_id,name,start,end,cents,frequency,previous_weekday) VALUES(?1,?2,?3,?4,?5,?6,?7)",params![s.account_id,s.name,s.start,s.end,s.cents,stored,adjust])?;
                Ok(json!({"id":c.last_insert_rowid()}))
            } else {
                crate::what_if::install(c)?;
                let updated = c.execute(
                    "UPDATE schedules SET name=?1,start=?2,end=?3,cents=?4,frequency=?5,previous_weekday=?8
                     WHERE id=?6 AND account_id=?7 AND (previous_weekday=?8 OR NOT EXISTS (
                         SELECT 1 FROM bill_review WHERE account_id=?7 AND source='recurring' AND bill_id=?6
                     ))",
                    params![s.name,s.start,s.end,s.cents,stored,s.id,s.account_id,adjust],
                )?;
                if updated != 1 {
                    return Err("Schedule unavailable or its weekday policy has reviewed occurrences. End the existing rule and create a new one for future dates.".into());
                }
                Ok(json!({"id":s.id}))
            }
        }
        "remove_schedule" => {
            crate::what_if::install(c)?;
            if c.execute(
                "DELETE FROM schedules WHERE id=?1 AND account_id=?2",
                params![get_i(v, "schedule_id")?, account_id],
            )? != 1
            {
                return Err("Schedule not found".into());
            }
            Ok(json!({"removed":true}))
        }
        _ => Err("Unknown schedule command".into()),
    }
}
#[cfg(test)]
mod tests {
    use super::*;
    fn rule(start: &str, freq: &str, end: Option<&str>) -> Schedule {
        Schedule {
            id: 0,
            account_id: 1,
            name: "Sample bill".into(),
            start: start.into(),
            end: end.map(str::to_owned),
            cents: -500,
            frequency: freq.into(),
        }
    }
    fn dates(s: &Schedule, from: &str, to: &str) -> Vec<String> {
        expand(s, date(from).unwrap(), date(to).unwrap())
            .unwrap()
            .into_iter()
            .map(|e| e.date)
            .collect()
    }
    #[test]
    fn monthly_weekend_payday_moves_without_drifting_or_leaking_across_ranges() {
        let s = rule("2027-01-18", "monthly_previous_weekday", None);
        assert_eq!(dates(&s, "2027-01-17", "2027-01-18"), ["2027-01-18"]);
        assert_eq!(dates(&s, "2027-04-01", "2027-04-16"), ["2027-04-16"]);
        assert!(dates(&s, "2027-04-17", "2027-04-20").is_empty());
        assert_eq!(dates(&s, "2027-05-01", "2027-05-31"), ["2027-05-18"]);
        let crossing = rule("2027-05-01", "monthly_previous_weekday", Some("2027-05-01"));
        assert_eq!(dates(&crossing, "2027-04-30", "2027-04-30"), ["2027-04-30"]);
    }
    #[test]
    fn monthly_clamps_without_drift() {
        assert_eq!(
            dates(
                &rule("2028-01-31", "monthly", None),
                "2028-01-01",
                "2028-04-30"
            ),
            ["2028-01-31", "2028-02-29", "2028-03-31", "2028-04-30"]
        );
    }
    #[test]
    fn annual_and_inclusive_end() {
        assert_eq!(
            dates(
                &rule("2028-02-29", "annual", Some("2030-02-28")),
                "2028-02-28",
                "2031-03-01"
            ),
            ["2028-02-29", "2029-02-28", "2030-02-28"]
        );
    }
    #[test]
    fn fortnightly_range_preserves_anchor() {
        assert_eq!(
            dates(
                &rule("2027-01-01", "fortnightly", Some("2027-02-12")),
                "2027-01-20",
                "2027-02-28"
            ),
            ["2027-01-29", "2027-02-12"]
        );
    }
    #[test]
    fn changing_weekday_policy_preserves_reviewed_occurrence_keys() {
        let c = crate::db(":memory:").unwrap();
        let id = crate::account(&c, "Example", "Everyday", "2027-04-01", 0).unwrap();
        let mut request = json!({"command":"save_schedule","id":id,"name":"Salary","start":"2027-04-18","amount":"5000","frequency":"monthly_previous_weekday"});
        let bill = command(&c, &request).unwrap()["id"].clone();
        request["schedule_id"] = bill.clone();
        c.execute("INSERT INTO bill_review(account_id,source,bill_id,due,name,cents,category) VALUES(?1,'recurring',?2,'2027-04-16','Salary',500000,'Income')", params![id,bill.as_i64().unwrap()]).unwrap();
        request["frequency"] = json!("monthly");
        assert!(command(&c, &request).is_err());
        assert_eq!(
            list(&c, id).unwrap()[0].frequency,
            "monthly_previous_weekday"
        );
        request["frequency"] = json!("monthly_previous_weekday");
        request["end"] = json!("2027-04-30");
        command(&c, &request).unwrap();
    }
    #[test]
    fn schedules_persist_and_forecast_never_posts() {
        let mut c = super::super::db(":memory:").unwrap();
        let id = super::super::account(&c, "Sample", "Everyday", "2027-01-01", 100000).unwrap();
        let v = json!({"command":"save_schedule","id":id,"name":"Mortgage","start":"2027-01-31","end":"","amount":"-100.00","frequency":"monthly"});
        let saved = command(&c, &v).unwrap()["id"].as_i64().unwrap();
        let f=super::super::dispatch(&mut c,json!({"command":"forecast","id":id,"opening":100000,"start":"2027-01-01","end":"2027-03-31"})).unwrap();
        assert_eq!(
            f["baseline"].as_array().unwrap().last().unwrap()["balance"],
            70000
        );
        assert_eq!(super::super::register(&c, id).unwrap()["balance"], 100000);
        command(
            &c,
            &json!({"command":"remove_schedule","id":id,"schedule_id":saved}),
        )
        .unwrap();
        assert!(list(&c, id).unwrap().is_empty());
    }
}
