//! Posted money through an inclusive bank date. Every projection starts here.
//! Holds, targets, schedules, scenario changes and future entries are excluded.
use crate::Result;
use rusqlite::{Connection, params};

pub(crate) fn balance(c: &Connection, id: i64, through: &str) -> Result<i64> {
    let (initial, movements): (i64, i64) = c.query_row(
        "SELECT opening_cents, (SELECT coalesce(sum(cents),0) FROM entries
          WHERE account_id=?1 AND date<=?2) FROM accounts WHERE id=?1",
        params![id, through],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    Ok(initial.checked_add(movements).ok_or("Balance overflow")?)
}
