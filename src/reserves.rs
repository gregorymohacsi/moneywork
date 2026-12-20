//! Dated holds live in the local file, separate from postings and forecasts.
//! Only an approved change appends a revision. A due date never releases cash.
use crate::{Result, assistant, bill_review, cents, date, payday, savings_goal};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Link {
    source: String,
    bill_id: i64,
    epoch: i64,
    date: String,
    name: String,
    cents: i64,
}

#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Input {
    goal: savings_goal::Request,
    // Revision of the goal the user opened. None always means create.
    previous: Option<i64>,
    bill: Option<Link>,
    separate: bool,
    buffer: String,
    payday: Option<String>,
}

#[derive(Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Review {
    account_id: i64,
    account_name: String,
    input: Input,
    latest_revision: i64,
    register_revision: i64,
    previous_cents: i64,
    held_cents: i64,
    change_cents: i64,
    total_held_cents: i64,
    cash_cents: i64,
    approved_if_unchanged: bool,
    reason: String,
    impact: Option<Value>,
    plan: Value,
}

#[derive(Clone, Serialize)]
pub(crate) struct Hold {
    revision: i64,
    goal: savings_goal::Request,
    held_cents: i64,
    bill: Option<Link>,
}

fn installed(c: &Connection) -> Result<bool> {
    Ok(c.query_row("SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='goal_reservations')", [], |r| r.get(0))?)
}

fn current(c: &Connection, id: i64, cut: &str) -> Result<Vec<Hold>> {
    if !installed(c)? {
        return Ok(Vec::new());
    }
    let mut q=c.prepare("SELECT revision,request FROM goal_reservations WHERE account_id=?1 AND revision IN
        (SELECT max(revision) FROM goal_reservations WHERE account_id=?1 AND as_of<=?2 GROUP BY goal_key)
        ORDER BY goal_key")?;
    let mut rows = q.query(params![id, cut])?;
    let mut result = Vec::new();
    while let Some(row) = rows.next()? {
        let input: Input = serde_json::from_str(&row.get::<_, String>(1)?)?;
        result.push(Hold {
            revision: row.get(0)?,
            held_cents: cents(&input.goal.earmarked)?,
            goal: input.goal,
            bill: input.bill,
        });
    }
    Ok(result)
}

fn key(name: &str) -> String {
    name.trim().to_lowercase()
}

fn total(holds: &[Hold]) -> Result<i64> {
    Ok(holds
        .iter()
        .try_fold(0_i64, |sum, h| sum.checked_add(h.held_cents))
        .ok_or("Goal total overflow.")?)
}

fn links(c: &Connection, id: i64, due: &str) -> Result<Vec<(Link, Value)>> {
    let d = date(due)?;
    let mut items = Vec::new();
    let epochs: bool = c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='timing_epochs')",
        [],
        |r| r.get(0),
    )?;
    for item in bill_review::occurrences(c, id, d, d)? {
        if item["cents"].as_i64().is_some_and(|n| n < 0) && item["status"] != "Skipped" {
            let epoch = if epochs {
                c.query_row("SELECT epoch FROM timing_epochs WHERE account_id=?1 AND source=?2 AND bill_id=?3",
                    params![id,crate::get_str(&item,"source")?,crate::get_i(&item,"bill_id")?],
                    |r|r.get(0)).optional()?.unwrap_or(0)
            } else {
                0
            };
            let link = Link {
                epoch,
                source: crate::get_str(&item, "source")?.into(),
                bill_id: crate::get_i(&item, "bill_id")?,
                date: due.into(),
                name: crate::get_str(&item, "name")?.into(),
                cents: crate::get_i(&item, "cents")?,
            };
            items.push((link, item));
        }
    }
    Ok(items)
}

pub fn book(c: &Connection, id: i64, cut: &str, due: Option<&str>) -> Result<Value> {
    date(cut)?;
    if id<=0 || !c.query_row("SELECT EXISTS(SELECT 1 FROM accounts WHERE id=?1 AND opening_date<=?2 AND kind IN ('Cash','Everyday','Savings'))",
        params![id,cut],|r|r.get::<_,bool>(0))? {return Err("Select a cash account open on that date.".into());}
    let holds = current(c, id, cut)?;
    let choices = match due {
        Some(day) if day > cut => links(c, id, day)?
            .into_iter()
            .filter(|(_, item)| item["status"] == "Unreviewed")
            .map(|(link, _)| link)
            .collect(),
        _ => Vec::new(),
    };
    Ok(
        json!({"account_id":id,"currency":crate::currency::code(c)?,"as_of":cut,"goals":holds,
        "held_cents":total(&holds)?,"bills":choices}),
    )
}

pub(crate) struct Impact {
    pub held: i64,
    pub offset: i64,
    pub needs_review: bool,
    pub details: Vec<Value>,
}

// The only offset is an explicitly identified debit already present in this
// particular interval. Match replacements by entry ID, scenario moves by origin.
// A missing/changed/settled link blocks the margin until manually reviewed.
pub(crate) fn impact(
    c: &Connection,
    id: i64,
    cut: &str,
    events: &[Value],
    draft: Option<&[Hold]>,
) -> Result<Impact> {
    let stored;
    let holds = match draft {
        Some(h) => h,
        None => {
            stored = current(c, id, cut)?;
            &stored
        }
    };
    let mut out = Impact {
        held: total(holds)?,
        offset: 0,
        needs_review: false,
        details: Vec::new(),
    };
    for h in holds.iter().filter(|h| h.held_cents > 0) {
        let mut status = "held";
        let mut offset = 0;
        if let Some(link) = &h.bill {
            let occurrence = links(c, id, &link.date)?
                .into_iter()
                .find(|(l, _)| l == link);
            if let Some((_, item)) = occurrence {
                let matched = item["status"] == "Matched";
                let in_window = events.iter().any(|e| {
                    e["cents"] == link.cents
                        && if matched {
                            e["source"] == "matched" && e["entry_id"] == item["entry_id"]
                        } else {
                            e["source"] == link.source
                                && e["bill_id"] == link.bill_id
                                && e["original_date"].as_str().or(e["date"].as_str())
                                    == Some(link.date.as_str())
                        }
                });
                if in_window {
                    status = "already_in_outflows";
                    offset = h.held_cents;
                } else if item["posted"].as_str().unwrap_or(&link.date) <= cut {
                    status = "review_link";
                }
            } else {
                status = "review_link";
            }
        }
        out.needs_review |= status == "review_link";
        out.offset += offset;
        out.details.push(json!({"revision":h.revision,"name":h.goal.name,"due":h.goal.due,"as_of":h.goal.as_of,
            "held_cents":h.held_cents,"in_outflows_cents":offset,"additional_cents":h.held_cents-offset,
            "bill":h.bill,"status":status}));
    }
    Ok(out)
}

pub fn preview(c: &Connection, id: i64, input: Input) -> Result<Review> {
    let g = &input.goal;
    let plan = serde_json::to_value(savings_goal::read(c, id, g.clone())?)?;
    let cut = &g.as_of;
    let held = cents(&g.earmarked)?;
    let (latest, newer): (i64, bool) = if installed(c)? {
        c.query_row("SELECT coalesce(max(revision) FILTER (WHERE as_of<=?2),0),count(*) FILTER (WHERE as_of>?2)>0
            FROM goal_reservations WHERE account_id=?1",params![id,cut],|r|Ok((r.get(0)?,r.get(1)?)))?
    } else {
        (0, false)
    };
    let mut holds = current(c, id, cut)?;
    let prior = holds.iter().find(|h| key(&h.goal.name) == key(&g.name));
    if prior.map(|h| h.revision) != input.previous {
        return Err("Choose the saved goal again or use a new name.".into());
    }
    let previous = prior.map_or(0, |h| h.held_cents);
    if input.separate == input.bill.is_some() {
        return Err("Choose a bill or confirm this goal is separate.".into());
    }
    if let Some(link) = &input.bill {
        if held == 0
            || link.date != g.due
            || g.due <= *cut
            || link.cents != -cents(&g.target)?
            || !links(c, id, &g.due)?
                .iter()
                .any(|(l, item)| l == link && item["status"] == "Unreviewed")
        {
            return Err("Choose a pending bill for the exact target and due date.".into());
        }
        if holds
            .iter()
            .any(|h| Some(h.revision) != input.previous && h.bill.as_ref() == Some(link))
        {
            return Err("This occurrence already has a reservation.".into());
        }
    }
    let change = held - previous;
    if prior.is_some_and(|h| h.goal == *g && h.bill == input.bill) {
        return Err("This goal is already saved unchanged.".into());
    }
    holds.retain(|h| Some(h.revision) != input.previous);
    holds.push(Hold {
        revision: 0,
        goal: g.clone(),
        held_cents: held,
        bill: input.bill.clone(),
    });
    let total_held_cents = total(&holds)?;
    // Even with no next payday supplied, enforce today's evidence and custody.
    let tomorrow = date(cut)?.succ_opt().ok_or("Invalid cutoff.")?.to_string();
    let end = input.payday.as_deref().unwrap_or(&tomorrow);
    let after = payday::with_holds(c, id, cut, end, Some(&input.buffer), 0, Some(&holds))?;
    let cash_cents = crate::get_i(&after, "cash")?;
    let reason = match () {
        _ if newer => "Choose an as-of date at or after the latest reservation.",
        _ if after["freshness"]["status"] != "reconciled_through_cutoff" => {
            "Reconcile this account through the as-of date first."
        }
        _ if after["status"] == "awaiting_statement" => "Confirm the later entries on your next statement.",
        _ if after["status"] == "bank_mismatch" => "Resolve the bank discrepancy first.",
        _ if after["outstanding"] != 0 || after["pending_review"] != 0 => {
            "Check unreviewed or outstanding postings first."
        }
        _ if total_held_cents > cash_cents.max(0) && change >= 0 => {
            "The combined holds exceed posted cash."
        }
        _ => "",
    };
    let impact = if input.payday.is_some() {
        let before = payday::estimate(c, id, cut, end, &input.buffer, 0)?;
        Some(json!({"before_headroom":before["daily_headroom"],"before_cents":before["available"],"before_gap":before["gap"],"after":after}))
    } else {
        None
    };
    Ok(Review {
        account_id: id,
        account_name: crate::get_str(&plan, "account_name")?.into(),
        input,
        latest_revision: latest,
        register_revision: assistant::revision(c, id)?,
        previous_cents: previous,
        held_cents: held,
        change_cents: change,
        total_held_cents,
        cash_cents,
        approved_if_unchanged: reason.is_empty(),
        reason: reason.into(),
        impact,
        plan,
    })
}

pub fn save(c: &Connection, id: i64, review: Review, approve: bool) -> Result<i64> {
    if !approve || review.account_id != id || !review.approved_if_unchanged {
        return Err("Review and approve this account's reservation first.".into());
    }
    let payload = serde_json::to_string(&review)?;
    if installed(c)? {
        let existing=c.query_row("SELECT revision FROM goal_reservations WHERE account_id=?1 AND parent=?2 AND receipt=?3",
            params![id,review.latest_revision,payload],|r|r.get::<_,i64>(0)).optional()?;
        if let Some(n) = existing {
            return Ok(n);
        }
        let last: i64 = c.query_row(
            "SELECT coalesce(max(revision),0) FROM goal_reservations WHERE account_id=?1",
            [id],
            |r| r.get(0),
        )?;
        if last != review.latest_revision {
            return Err(
                "A newer reservation exists. Refresh the as-of date and review again.".into(),
            );
        }
    }
    if preview(c, id, review.input.clone())? != review {
        return Err("The goal or account changed. Preview it again.".into());
    }
    // Called inside the same transaction as validation. Old v4 files stay
    // byte-for-byte untouched by reads, abandoned previews and rejected saves.
    if review.input.bill.is_some() {
        // Reuse the scenario rule generation so that SQLite ID recycling or
        // changing a schedule cannot silently relink an already approved hold.
        crate::what_if::install(c)?;
    }
    c.execute_batch("CREATE TABLE IF NOT EXISTS goal_reservations(
        revision INTEGER PRIMARY KEY, account_id INTEGER NOT NULL REFERENCES accounts(id),
        parent INTEGER NOT NULL, goal_key TEXT NOT NULL, as_of TEXT NOT NULL,
        request TEXT NOT NULL, receipt TEXT NOT NULL, saved_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
        UNIQUE(account_id,parent));")?;
    c.execute("INSERT INTO goal_reservations(account_id,parent,goal_key,as_of,request,receipt) VALUES(?1,?2,?3,?4,?5,?6)",
        params![id,review.latest_revision,key(&review.input.goal.name),review.input.goal.as_of,serde_json::to_string(&review.input)?,payload])?;
    Ok(c.last_insert_rowid())
}
