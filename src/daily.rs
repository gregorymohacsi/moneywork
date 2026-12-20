//! Index the already-resolved movements once. There is no ledger-derived
//! shortcut here: opening balance, ordered events and dates must agree.
use crate::{Day, Event, Result, date};
use chrono::Days;
#[cfg(test)]
mod tests;
use std::{
    cell::RefCell,
    collections::{BTreeMap, VecDeque},
};

struct Path {
    start: String,
    end: String,
    adjusted: bool,
    opening: i64,
    days: Vec<Day>,
}
#[derive(Default)]
struct Recent {
    paths: VecDeque<Path>,
    #[cfg(test)]
    reused: usize,
}
thread_local! {static RECENT:RefCell<Option<Recent>>=const{RefCell::new(None)};}

// Scope the memo to one pipe and file. One-shot invocations don't retain data.
pub(crate) struct Session;
impl Session {
    pub fn start() -> Self {
        RECENT.with(|store| *store.borrow_mut() = Some(Recent::default()));
        Self
    }
}
impl Drop for Session {
    fn drop(&mut self) {
        RECENT.with(|store| *store.borrow_mut() = None);
    }
}

pub(crate) fn project(
    opening: i64,
    start: &str,
    end: &str,
    events: &[Event],
    overlay: &[Event],
) -> Result<Vec<Day>> {
    let mut day = date(start)?;
    let last = date(end)?;
    let count = last.signed_duration_since(day).num_days();
    if !(0..=3660).contains(&count) {
        return Err("forecast range must be 0–3660 days".into());
    }
    let first_iso = day.to_string();
    let last_iso = last.to_string();
    let mut batches = BTreeMap::<&str, Vec<Event>>::new();
    let mut cost = 0usize;
    for event in events.iter().chain(overlay) {
        if event.date >= first_iso && event.date <= last_iso {
            cost += 128 + event.name.len();
            batches.entry(&event.date).or_default().push(event.clone());
        }
    }
    let adjusted = !overlay.is_empty();
    RECENT.with(|cell| {
        let mut slot = cell.borrow_mut();
        let prior = slot.as_mut().and_then(|s| {
            let i = s
                .paths
                .iter()
                .position(|p| p.start == start && p.end == end && p.adjusted == adjusted)?;
            s.paths.remove(i)
        });
        let mut old = prior.as_ref().map(|p| p.opening);
        let mut balance = opening;
        let mut out = Vec::with_capacity(count as usize + 1);
        for i in 0..=count as usize {
            let previous = prior.as_ref().map(|p| &p.days[i]);
            let label = match previous.as_ref() {
                Some(d) => d.date.clone(),
                None => day.to_string(),
            };
            let matched = batches.remove(label.as_str()).unwrap_or_default();
            // A changed closing balance propagates forward. Reuse resumes
            // only after the incoming balance and all events agree again.
            if let Some(d) = previous.as_ref()
                && old == Some(balance)
                && d.events == matched
            {
                balance = d.balance;
                #[cfg(test)]
                {
                    slot.as_mut().unwrap().reused += 1;
                }
            } else {
                for entry in &matched {
                    balance = balance
                        .checked_add(entry.cents)
                        .ok_or("forecast overflow")?;
                }
            }
            old = previous.map(|p| p.balance);
            out.push(Day {
                date: label,
                balance,
                events: matched,
            });
            if i < count as usize {
                day = day.checked_add_days(Days::new(1)).ok_or("date overflow")?;
            }
        }
        if let Some(recent) = slot.as_mut()
            && cost + out.len() * 96 <= 768 * 1024
        {
            recent.paths.push_front(Path {
                start: start.into(),
                end: end.into(),
                adjusted,
                opening,
                days: out.clone(),
            });
            recent.paths.truncate(8);
        }
        Ok(out)
    })
}
