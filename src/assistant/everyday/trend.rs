//! Forecast only frequent everyday expenses, separately from contractual
//! payments. Weekly buckets end on the cutoff, never on the machine clock.
use crate::{Result, date, get_i, merchant};
use chrono::Days;
use rusqlite::{Connection, params};
use serde_json::{Value, json};
use std::collections::BTreeMap;

fn family(label: &str) -> Option<&'static str> {
    let n = merchant::words(label);
    if n.starts_with("transfer ") || n.starts_with("income ") {
        return None;
    }
    for word in n.split_whitespace() {
        match word {
            "groceries" | "grocery" | "supermarket" | "supermarkets" => return Some("Groceries"),
            "fuel" | "petrol" | "diesel" => return Some("Fuel"),
            "dining" | "takeaways" | "cafe" | "cafes" | "restaurants" | "takeaway" => {
                return Some("Eating out");
            }
            "pharmacy" | "chemist" => return Some("Pharmacy"),
            "entertainment" => return Some("Entertainment"),
            "clothes" | "clothing" => return Some("Clothing"),
            "food" if n == "food" => return Some("Groceries"),
            "personal" if n.starts_with("personal care") => return Some("Personal care"),
            _ => {}
        }
    }
    None
}
fn add(n: &mut i64, value: i64) -> Result<()> {
    *n = n.checked_add(value).ok_or("Spending overflow")?;
    Ok(())
}
pub(super) fn estimate(c: &Connection, id: i64, day: &str, p: &Value) -> Result<Value> {
    let cut = date(day)?;
    let start = cut
        .checked_sub_days(Days::new(55))
        .ok_or("Invalid history window")?;
    let count = (date(crate::get_str(p, "payday")?)? - cut).num_days() - 1;
    let mut totals = BTreeMap::<&str, [i64; 8]>::new();
    let mut scheduled = BTreeMap::<&str, i64>::new();
    let mut q=c.prepare("SELECT b.date,b.category,b.cents FROM budget_postings b JOIN entries e ON e.id=b.id
        WHERE b.account_id=?1 AND b.date BETWEEN ?2 AND ?3 AND b.cents<0
        AND b.kind IN ('manual','classified','receipt') AND e.transfer_ref IS NULL AND e.kind!='loan_payment'")?;
    let mut history = q.query(params![id, start.to_string(), day])?;
    while let Some(r) = history.next()? {
        let Some(group) = family(&r.get::<_, String>(1)?) else {
            continue;
        };
        let i = (cut - date(&r.get::<_, String>(0)?)?).num_days() as usize / 7;
        add(
            &mut totals.entry(group).or_default()[i],
            r.get::<_, i64>(2)?
                .checked_neg()
                .ok_or("Expense overflow")?,
        )?;
    }
    let events = p["events"].as_array().ok_or("No dated forecast")?;
    let mut flows = BTreeMap::<&str, i64>::new();
    for row in events {
        let n = get_i(row, "cents")?;
        if n >= 0 || row["scenario"] == true && row["flow"] != "Expense" {
            continue;
        }
        let charge = n.checked_neg().ok_or("Forecast overflow")?;
        add(
            flows.entry(crate::get_str(row, "date")?).or_default(),
            charge,
        )?;
        if row["linked_transfer"] != true
            && let Some(group) = row["category"].as_str().and_then(family)
        {
            add(scheduled.entry(group).or_default(), charge)?;
        }
    }
    let mut groups = vec![];
    let mut sparse = vec![];
    let mut extra = 0;
    for (group, weekly) in totals {
        let active = weekly.iter().filter(|&&v| v > 0).count();
        if active < 5 || weekly[..2] == [0, 0] || weekly[6..] == [0, 0] {
            sparse.push(group);
            continue;
        }
        let mut sorted = weekly;
        sorted.sort_unstable();
        let mid = i128::from(sorted[3]) + i128::from(sorted[4]);
        let usual = i64::try_from((mid * i128::from(count) + 7) / 14)?;
        let included = scheduled.get(group).copied().unwrap_or(0);
        let amount = (usual - included).max(0);
        add(&mut extra, amount)?;
        groups.push(
            json!({"group":group,"weeks":active,"median_week_cents":i64::try_from((mid+1)/2)?,
            "expected_cents":usual,"scheduled_cents":included,"additional_cents":amount}),
        );
    }
    // Days sum to the exact additional cents, including a short final week.
    let supported = count == 0 || (!groups.is_empty() && count <= 56);
    let mut daily = vec![];
    if supported {
        let mut cash = get_i(p, "cash")?;
        let mut prior = 0;
        for i in 1..=count {
            let date = cut
                .checked_add_days(Days::new(i as u64))
                .ok_or("Invalid date")?
                .to_string();
            let cumulative = i64::try_from(
                (i128::from(i) * i128::from(extra) + i128::from(count) / 2) / i128::from(count),
            )?;
            let due = flows.get(date.as_str()).copied().unwrap_or(0);
            let spending = cumulative - prior;
            cash = cash
                .checked_sub(due)
                .and_then(|v| v.checked_sub(spending))
                .ok_or("Cash forecast overflow")?;
            daily.push(json!({"date":date,"scheduled_cents":due,"everyday_cents":spending,"cash_without_income_cents":cash}));
            prior = cumulative;
        }
    }
    Ok(
        json!({"history_from":start,"history_through":day,"days":count,
        "status":if count>56{"long_horizon"}else if supported{"estimated"}else{"insufficient_history"},
        "groups":groups,"sparse":sparse,"additional_cents":supported.then_some(extra),"daily":daily}),
    )
}
