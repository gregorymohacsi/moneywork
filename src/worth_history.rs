use crate::{Result, date, get_str, position};
use chrono::{Datelike, Days, Months, NaiveDate};
use rusqlite::Connection;
use serde_json::{Value, json};
use std::collections::BTreeSet;

fn period_end(start: NaiveDate, interval: &str) -> Result<NaiveDate> {
    let months = match interval {
        "Weekly" => {
            return start
                .checked_add_days(Days::new(6 - start.weekday().num_days_from_monday() as u64))
                .ok_or_else(|| "Invalid week.".into());
        }
        "Monthly" => 1,
        "Quarterly" => 3 - start.month0() % 3,
        "Yearly" => 12 - start.month0(),
        _ => return Err("Choose a reporting interval.".into()),
    };
    start
        .with_day(1)
        .and_then(|d| d.checked_add_months(Months::new(months)))
        .and_then(|d| d.pred_opt())
        .ok_or_else(|| "Invalid date range.".into())
}

pub fn report(c: &mut Connection, v: &Value) -> Result<Value> {
    let from = date(get_str(v, "from")?)?;
    let end = date(get_str(v, "through")?)?;
    let interval = get_str(v, "interval")?;
    if from > end || from.year() < 1 || from == NaiveDate::from_ymd_opt(1, 1, 1).unwrap() {
        return Err("Choose a start date on or before the end date.".into());
    }
    let tx = c.transaction()?;
    let scope = if v["accounts"].is_null() {
        None
    } else {
        let ids: BTreeSet<i64> = serde_json::from_value(v["accounts"].clone())?;
        if ids.is_empty() {
            return Err("Select at least one account.".into());
        }
        let found: i64 = tx.query_row(
            "SELECT COUNT(*) FROM accounts WHERE id IN (SELECT value FROM json_each(?1))",
            [serde_json::to_string(&ids)?],
            |r| r.get(0),
        )?;
        if found != ids.len() as i64 {
            return Err("An account is unavailable. Update the report selection.".into());
        }
        Some(ids)
    };
    let mut dates = vec![from.pred_opt().ok_or("Invalid opening date.")?];
    let mut start = from;
    loop {
        if dates.len() > 240 {
            return Err("Choose a wider interval or a shorter range (up to 240 periods).".into());
        }
        let day = period_end(start, interval)?.min(end);
        dates.push(day);
        if day == end {
            break;
        }
        start = day.succ_opt().ok_or("Invalid date range.")?;
    }
    // The first observation is the comparison baseline, never a plotted period.
    // Use one consistent read and share the single-date report's valuation and transfer rules.
    let mut points = Vec::new();
    for day in dates {
        let data = position::scoped_balances(&tx, &day.to_string(), scope.as_ref())?;
        let rows = data["balances"]
            .as_array()
            .unwrap()
            .iter()
            .map(|row| {
                json!({"id":row["id"],"name":row["name"],"kind":row["kind"],
                   "value":row["worth_cents"],"evidence":row["worth_evidence"]})
            })
            .collect::<Vec<_>>();
        let total = if rows.is_empty() {
            Value::Null
        } else {
            data["worth"].clone()
        };
        points.push(json!({"through":day,"total":total,"transit":data["transit"],"rows":rows}));
    }
    Ok(json!(points))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, db, dispatch};

    #[test]
    fn calendar_boundaries_and_partial_periods() {
        let mut c = db(":memory:").unwrap();
        let mut v = json!({"from":"2024-02-27","through":"2024-04-03","interval":"Monthly"});
        let points = report(&mut c, &v).unwrap();
        assert_eq!(points[0]["through"], "2024-02-26");
        assert_eq!(points[1]["through"], "2024-02-29");
        assert_eq!(points[3]["through"], "2024-04-03");
        assert!(points[3]["total"].is_null());
        v["interval"] = json!("Quarterly");
        assert_eq!(report(&mut c, &v).unwrap()[1]["through"], "2024-03-31");
        v["interval"] = json!("Weekly");
        assert_eq!(report(&mut c, &v).unwrap()[1]["through"], "2024-03-03");
        v["through"] = json!("2030-03-01");
        assert!(report(&mut c, &v).is_err());
        v["interval"] = json!("Yearly");
        assert_eq!(report(&mut c, &v).unwrap()[1]["through"], "2024-12-31");
        v["through"] = json!("2024-01-01");
        assert!(report(&mut c, &v).is_err());
    }
    #[test]
    fn scoped_transfers_and_missing_values() {
        let mut c = db(":memory:").unwrap();
        let a = account(&c, "Bank", "Everyday", "2027-01-02", 10000).unwrap();
        let b = account(&c, "Reserve", "Savings", "2027-01-02", 5000).unwrap();
        account(&c, "Card", "Credit card", "2027-01-02", -20000).unwrap();
        account(&c, "Fund", "Investment", "2027-02-01", 500).unwrap();
        dispatch(&mut c,json!({"command":"transfer","from":a,"to":b,"amount":"10","date":"2027-01-31","to_date":"2027-02-01"})).unwrap();
        let mut v = json!({"command":"worth_history","from":"2027-01-01","through":"2027-02-10","interval":"Monthly"});
        let p = dispatch(&mut c, v.clone()).unwrap();
        assert!(p[0]["total"].is_null());
        assert_eq!(p[1]["total"], -5000);
        assert_eq!(
            p[1]["total"],
            position::balances(&c, "2027-01-31").unwrap()["worth"]
        );
        assert!(p[2]["total"].is_null());
        v["accounts"] = json!([a, b]);
        let p = report(&mut c, &v).unwrap();
        assert_eq!(p[1]["transit"], 1000);
        assert_eq!(p[1]["total"], 15000);
        assert_eq!(p[2]["total"], 15000);
        v["accounts"] = json!([a]);
        let p = report(&mut c, &v).unwrap();
        assert_eq!(p[1]["transit"], 0);
        assert_eq!(p[1]["total"], 9000);
        for ids in [json!([]), json!([a, 9999])] {
            v["accounts"] = ids;
            assert!(report(&mut c, &v).is_err());
        }
    }
}
