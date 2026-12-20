//! Dated account income. Only the projection changes: no schedules, links, or
//! budget targets are written. A chosen cycle boundary alone is never a credit.
use super::{Assumptions, at, first, nz};
use crate::{
    Event, Result,
    budget::{self, Item},
    date,
};
use chrono::{Datelike, Duration, Months, NaiveDate};
use rusqlite::{Connection, params};
use serde_json::{Value, json};
use std::collections::{BTreeMap, BTreeSet};

type Key = (String, i64, String);
pub(crate) struct Projection {
    pub items: Vec<Item>,
    pub moved: BTreeMap<Key, String>,
    pub overlay: Vec<(i64, Item)>,
    pub income: Value,
    pub bill_status: Option<String>,
    pub pay: BTreeSet<Key>,
}

fn salary(name: &str, category: &str) -> bool {
    [name, category].iter().any(|s| {
        s.to_ascii_lowercase()
            .split(|x: char| !x.is_alphanumeric())
            .any(|x| matches!(x, "salary" | "payday" | "payroll" | "wages"))
    }) || name.eq_ignore_ascii_case("pay")
        || category.eq_ignore_ascii_case("pay")
}

fn pay_date(nz_calendar: bool, day: NaiveDate) -> Result<NaiveDate> {
    if !nz_calendar { return Ok(day); }
    if (2022..=2052).contains(&day.year()) {
        nz::adjust(day, -1)
    } else {
        crate::schedule::effective_day(day, true)
    }
}

#[test]
fn non_nz_pay_ignores_nz_holidays() {
    let day = date("2027-06-25").unwrap();
    assert_eq!(pay_date(false, day).unwrap(), day);
    assert_eq!(pay_date(true, day).unwrap(), date("2027-06-24").unwrap());
}

struct Deposit {
    id: i64,
    day: NaiveDate,
    cents: i64,
    name: String,
    category: String,
    linked: bool,
}
fn deposits(c: &Connection, id: i64, cut: NaiveDate, end: NaiveDate) -> Result<Vec<Deposit>> {
    let mut q = c.prepare(
        "SELECT e.id,e.date,e.cents,e.payee,e.display_category,b.entry_id IS NOT NULL
        FROM display_postings e LEFT JOIN bill_review b ON b.entry_id=e.id
        WHERE e.account_id=?1 AND e.date BETWEEN ?2 AND ?3 AND e.cents>0
        AND e.kind NOT IN ('transfer','loan_payment') ORDER BY e.date DESC,e.id DESC",
    )?;
    let mut rows = q.query(params![
        id,
        (cut - Duration::days(115)).to_string(),
        (end + Duration::days(7)).to_string()
    ])?;
    let mut out = vec![];
    while let Some(r) = rows.next()? {
        out.push(Deposit {
            id: r.get(0)?,
            day: date(&r.get::<_, String>(1)?)?,
            cents: r.get(2)?,
            name: r.get(3)?,
            category: r.get(4)?,
            linked: r.get(5)?,
        });
    }
    Ok(out)
}

// Require one identifiable payroll stream, a stable take-home amount and a
// unique monthly rule. A missed cycle, variable amounts or multiple payers
// leave the amount unknown. Never annualise a credit or use a household target.
fn pattern(credits: &[Deposit], cut: NaiveDate, nz_calendar: bool) -> Result<Option<(&Deposit, u32)>> {
    let Some(known) = credits
        .iter()
        .find(|p| p.day <= cut && salary("", &p.category))
    else {
        return Ok(None);
    };
    // A fresh bank import may not have a category yet. Only extend an
    // established source with a same-payer credit of comparable size.
    let recent: Vec<_> = credits
        .iter()
        .filter(|p| {
            p.day <= cut
                && (salary("", &p.category)
                    || (p.name.eq_ignore_ascii_case(&known.name)
                        && p.cents.abs_diff(known.cents) <= known.cents as u64 / 20))
        })
        .collect();
    let [a, b, d, ..] = recent.as_slice() else {
        return Ok(None);
    };
    if a.name.trim().is_empty()
        || (cut - a.day).num_days() > 38
        || [b, d].iter().any(|p| {
            !p.name.eq_ignore_ascii_case(&a.name) || p.cents.abs_diff(a.cents) > a.cents as u64 / 20
        })
        || first(d.day) + Months::new(1) != first(b.day)
        || first(b.day) + Months::new(1) != first(a.day)
        || recent.get(3).is_some_and(|p| first(p.day) == first(d.day))
    {
        return Ok(None);
    }
    let mut fits = vec![];
    for n in 1..=31 {
        if pay_date(nz_calendar, at(first(a.day), n))? == a.day
            && pay_date(nz_calendar, at(first(b.day), n))? == b.day
            && pay_date(nz_calendar, at(first(d.day), n))? == d.day
        {
            fits.push(n);
        }
    }
    if fits.len() != 1
        && let [_, _, _, older, ..] = recent.as_slice()
    {
        // One early deposit may follow three regular months. It replaces
        // this cycle's estimate, without changing the rule for later cycles.
        if first(older.day) + Months::new(1) == first(d.day)
            && older.name.eq_ignore_ascii_case(&a.name)
            && older.cents.abs_diff(a.cents) <= a.cents as u64 / 20
            && salary("", &older.category)
        {
            fits.clear();
            for n in 1..=31 {
                if (pay_date(nz_calendar, at(first(a.day), n))? - a.day).num_days().abs() <= 5
                    && pay_date(nz_calendar, at(first(b.day), n))? == b.day
                    && pay_date(nz_calendar, at(first(d.day), n))? == d.day
                    && pay_date(nz_calendar, at(first(older.day), n))? == older.day
                {
                    fits.push(n);
                }
            }
        }
    }
    if recent
        .iter()
        .take(4)
        .filter(|p| salary("", &p.category))
        .count()
        < 3
    {
        return Ok(None);
    }
    Ok(if let [n] = fits.as_slice() {
        Some((*a, *n))
    } else {
        None
    })
}

pub(crate) fn rules(c: &Connection, id: i64) -> Result<Vec<crate::schedule::Schedule>> {
    let mut result = Vec::new();
    for s in crate::schedule::list(c, id)?
        .into_iter()
        .filter(|s| s.cents > 0)
    {
        let category: String =
            c.query_row("SELECT category FROM schedules WHERE id=?1", [s.id], |r| {
                r.get(0)
            })?;
        if salary(&s.name, &category) {
            result.push(s);
        }
    }
    Ok(result)
}

pub(crate) fn historical_cycle(
    c: &Connection,
    id: i64,
    cut: NaiveDate,
) -> Result<Option<(NaiveDate, NaiveDate)>> {
    let nz_calendar = crate::currency::code(c)? == "NZD";
    let credits = deposits(c, id, cut, cut)?;
    if let Some((p, n)) = pattern(&credits, cut, nz_calendar)? {
        let next = pay_date(nz_calendar, at(first(p.day) + Months::new(1), n))?;
        if next > cut {
            return Ok(Some((p.day, next)));
        }
    }
    Ok(None)
}

pub(crate) fn dated(
    c: &Connection,
    id: i64,
    cut: NaiveDate,
    from: NaiveDate,
    end: NaiveDate,
    variant: i64,
    draft: Option<&crate::what_if::Move>,
) -> Result<Projection> {
    let settings = Assumptions::load(c, id, variant)?;
    let model = settings.validate(c, id)?;
    resolve(
        c,
        id,
        cut,
        from,
        end,
        variant,
        draft,
        &settings,
        model.as_ref(),
        0,
        0,
    )
}

#[allow(clippy::too_many_arguments)]
pub(super) fn resolve(
    c: &Connection,
    id: i64,
    cut: NaiveDate,
    from: NaiveDate,
    end: NaiveDate,
    variant: i64,
    draft: Option<&crate::what_if::Move>,
    settings: &Assumptions,
    model: Option<&crate::year_pay::Model>,
    selected: i64,
    work: i32,
) -> Result<Projection> {
    let mut items = crate::bill_review::effective(c, id, from, end)?;
    let moved = crate::what_if::apply(
        c,
        id,
        variant,
        from.max(cut + Duration::days(1)),
        end,
        &mut items,
        draft,
    )?;
    let mut overlay =
        budget::scenario_items(c, id, variant, from.max(cut + Duration::days(1)), end)?;
    let mut pay = BTreeSet::new();
    let dates = crate::bill_check::saved_dates(c, id)?;
    let boundary = dates.filter(|(a, b)| *a <= cut && cut < *b).map(|(_, b)| b);
    let mut income = json!({"status":if boundary.is_some_and(|d|d<=end){"unknown"}else{"none"},"date":boundary,"net_cents":null});
    if end < from {
        return Ok(Projection {
            items,
            moved,
            overlay,
            income,
            pay,
            bill_status: None,
        });
    }
    let nz_calendar = crate::currency::code(c)? == "NZD";
    let credits = deposits(c, id, cut, end)?;
    let replace = settings.replace.as_ref().map(|s| s.id);
    let mut rules: BTreeSet<_> = rules(c, id)?.into_iter().map(|s| s.id).collect();
    if let Some(key) = replace {
        rules.insert(key);
    }
    if selected != 0 {
        rules.insert(selected);
    }
    let classified = |i: &Item| {
        i.event.cents > 0
            && (i.source == "estimated_pay"
                || salary(&i.event.name, &i.category)
                || (i.source == "recurring" && rules.contains(&i.bill_id)))
    };
    let history = if rules.is_empty() {
        pattern(&credits, cut, nz_calendar)?
    } else {
        None
    };
    if history.is_none()
        && rules.is_empty()
        && credits
            .iter()
            .any(|p| p.day <= cut && salary("", &p.category))
    {
        income["status"] = json!("unknown");
    }
    let mut used = BTreeSet::new();
    let mut next = None;
    let mut posted = vec![];
    let mut ambiguous = None;
    let actual_item = |p: &Deposit| Item {
        source: "posted_pay".into(),
        bill_id: p.id,
        account: id,
        entry_id: Some(p.id),
        category: p.category.clone(),
        flow: "Income".into(),
        event: Event {
            date: p.day.to_string(),
            name: p.name.clone(),
            cents: p.cents,
        },
    };
    // Scenario changes are signed deltas, never a second inferred salary.
    let mut explicit = BTreeSet::new();
    for i in items
        .iter()
        .chain(overlay.iter().map(|(_, i)| i))
        .filter(|i| classified(i))
    {
        explicit.insert(first(date(&i.event.date)?));
    }
    let mut month = first(from) - Months::new(1);
    while month <= first(end + Duration::days(7)) {
        let nominal = month;
        month = month + Months::new(1);
        let (day, amount, category, name, source, key) = if let Some(m) =
            model.filter(|_| nominal.year() == 2027)
        {
            if replace.is_some() {
                continue;
            }
            if items.iter().any(|i| {
                i.entry_id.is_none()
                    && i.event.cents > 0
                    && i.category.eq_ignore_ascii_case(&m.category)
                    && i.event.date.starts_with(&nominal.to_string()[..7])
            }) {
                return Err("Edit the scenario and select the salary rule to replace.".into());
            }
            // The user picked a day explicitly. Workday changes belong to schedules.
            let due = at(nominal, settings.pay_day);
            (
                due,
                m.salary[nominal.month0() as usize],
                m.category.clone(),
                "Estimated net pay".to_owned(),
                "model_pay",
                settings.salary,
            )
        } else if let Some((p, n)) = history {
            if nominal <= first(p.day) || explicit.contains(&nominal) {
                continue;
            }
            let due = pay_date(nz_calendar, at(nominal, n))?;
            let day = boundary.filter(|b| first(*b) == nominal).unwrap_or(due);
            if due <= cut && day <= cut && nominal == first(p.day) + Months::new(1) {
                income["status"] = json!("unknown");
                break;
            }
            let category = credits
                .iter()
                .find(|h| {
                    h.day <= cut && h.name.eq_ignore_ascii_case(&p.name) && salary("", &h.category)
                })
                .map(|h| h.category.clone())
                .unwrap_or_else(|| p.category.clone());
            (
                day,
                p.cents,
                category,
                "Estimated net pay · ".to_string() + &p.name,
                "estimated_pay",
                p.id,
            )
        } else {
            continue;
        };
        if day < from || day > end || amount <= 0 {
            continue;
        }
        items.push(Item {
            source: source.into(),
            bill_id: key,
            account: id,
            category,
            flow: "Income".into(),
            entry_id: None,
            event: Event {
                date: day.to_string(),
                name,
                cents: amount,
            },
        });
    }
    // Resolve actuals for both the raw calendar and the cash planner. An
    // already-posted salary belongs in opening cash, never in the forecast too.
    // Explicit bill review links (including skips) are handled by effective().
    let mut process = |i: &mut Item| -> Result<bool> {
        let key = (i.source.clone(), i.bill_id, i.event.date.clone());
        let original = moved.get(&key);
        let due = date(original.unwrap_or(&i.event.date))?;
        let mut basis = match i.source.as_str() {
            "estimated_pay" => "estimated",
            "model_pay" => "model",
            "scenario" => "scenario",
            "matched" => "posted",
            _ => "scheduled",
        };
        if due.year() == 2027
            && i.source == "recurring"
            && replace == Some(i.bill_id)
            && let Some(m) = model
        {
            i.event.cents = m.salary[due.month0() as usize];
            i.event.name = "Estimated net pay".into();
            i.category = m.category.clone();
            if i.event.cents == 0 {
                return Ok(false);
            }
            basis = "model";
        }
        if !classified(i) && basis != "model" {
            return Ok(true);
        }
        let day = if original.is_some() || matches!(basis, "posted" | "scenario") {
            date(&i.event.date)?
        } else {
            nz::adjust(due, work)?
        };
        if day <= cut {
            return Ok(true);
        }
        let mut amount = i.event.cents;
        let mut when = day;
        let mut keep = true;
        if i.entry_id.is_none() {
            let candidates: Vec<_> = credits
                .iter()
                .filter(|p| {
                    !p.linked
                        && !used.contains(&p.id)
                        && (p.day - day).num_days().abs() <= 5
                        && (p.name.eq_ignore_ascii_case(&i.event.name)
                            || credits.iter().any(|h| {
                                h.day <= cut
                                    && salary("", &h.category)
                                    && h.name.eq_ignore_ascii_case(&p.name)
                            })
                            || salary(&p.name, &p.category))
                        && p.cents.abs_diff(amount) <= amount as u64 / 5
                })
                .collect();
            if candidates.len() > 1 {
                // Keep both ledger entries. Never add a third credit or pick
                // one of two possible pay deposits as the replacement.
                ambiguous = Some(ambiguous.map_or(day, |d: NaiveDate| d.min(day)));
                for p in candidates {
                    used.insert(p.id);
                    if p.day > cut && p.day >= from && p.day <= end {
                        posted.push(actual_item(p));
                    }
                }
                return Ok(false);
            }
            if let [p] = candidates.as_slice() {
                used.insert(p.id);
                keep = false;
                if p.day <= cut || p.day < from || p.day > end {
                    return Ok(false);
                }
                amount = p.cents;
                when = p.day;
                basis = "posted";
                let actual = actual_item(p);
                pay.insert((
                    actual.source.clone(),
                    actual.bill_id,
                    actual.event.date.clone(),
                ));
                posted.push(actual);
            }
        }
        if keep && (selected == 0 || i.source != "recurring" || i.bill_id == selected) {
            pay.insert(key);
        }
        if next.is_none_or(|n| when < n) {
            next = Some(when);
            income = json!({"status":basis,"date":when,"net_cents":amount});
        }
        Ok(keep)
    };
    let mut kept = vec![];
    for mut i in items {
        if process(&mut i)? {
            kept.push(i);
        }
    }
    let mut changes = vec![];
    for (k, mut i) in overlay.drain(..) {
        if process(&mut i)? {
            changes.push((k, i));
        }
    }
    if let Some(day) = ambiguous {
        income = json!({"status":"review","date":day,"net_cents":null});
    }
    kept.extend(posted);
    let bill_status = crate::bill_check::align_projection(c, id, cut, from, end, &mut kept)?;
    kept.sort_by(|a, b| a.event.date.cmp(&b.event.date));
    Ok(Projection {
        items: kept,
        moved,
        overlay: changes,
        income,
        pay,
        bill_status,
    })
}

pub(crate) fn outlook(c: &Connection, id: i64, cut: NaiveDate, variant: i64) -> Result<Value> {
    Ok(dated(
        c,
        id,
        cut,
        cut + Duration::days(1),
        cut + Duration::days(90),
        variant,
        None,
    )?
    .income)
}
