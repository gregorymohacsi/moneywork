//! A projection of current decisions, never a second task list or a historical snapshot.
//! Both callers supply one read transaction and one account.
mod renewals;

use crate::{Result, bill_review, date, get_i, get_str, inbox};
use chrono::{Days, NaiveDate};
use rusqlite::{Connection, params};
use serde::Serialize;

#[derive(Serialize)]
pub struct Report {
    account_id: i64,
    currency: String,
    week_start: String,
    as_of: String,
    opening_date: String,
    coverage: Coverage,
    open_count: usize,
    resolved_count: usize,
    open_truncated: bool,
    resolved_truncated: bool,
    open: Vec<Item>,
    resolved: Vec<Item>,
}

#[derive(Default, Serialize)]
struct Coverage {
    // An exact dated observation does not establish continuous bank coverage.
    latest_bank_date: Option<String>,
    latest_difference_cents: Option<i64>,
    imports_without_comparable_close: usize,
    latest_posting: Option<String>,
    reconciled_through: Option<String>,
}

#[derive(Serialize)]
struct Item {
    date: String,
    label: String,
    cents: i64,
    status: Status,
    #[serde(skip_serializing_if = "Option::is_none")]
    price_watch: Option<renewals::Watch>,
    #[serde(flatten)]
    source: Source,
}

#[derive(Serialize, PartialEq, Eq)]
#[serde(rename_all = "snake_case")]
enum Status {
    Difference,
    Balanced,
    Overdue,
    Matched,
    Skipped,
    Pending,
    Reviewed,
    PossibleIncrease,
}

#[derive(Serialize)]
#[serde(tag = "kind", rename_all = "snake_case")]
enum Source {
    Statement {
        batch_id: i64,
        bank_cents: i64,
        register_cents: i64,
    },
    Bill {
        source: String,
        bill_id: i64,
        matched_entry_id: Option<i64>,
    },
    PriceChange {
        entry_id: i64,
    },
    Posting {
        entry_id: i64,
        category: String,
        cleared_through: Option<String>,
    },
}

impl Report {
    // Preserve the bounded pilot's existing evidence and label limits. Full
    // lists remain available to the selected local file's desktop and CLI.
    pub(crate) fn limit_evidence(mut self, limit: usize, label: fn(&str) -> String) -> Self {
        self.open.truncate(limit);
        self.resolved.truncate(limit);
        self.open_truncated = self.open_count > self.open.len();
        self.resolved_truncated = self.resolved_count > self.resolved.len();
        for item in self.open.iter_mut().chain(&mut self.resolved) {
            item.label = label(&item.label);
            if let Some(watch) = &mut item.price_watch {
                watch.payee = label(&watch.payee);
                watch.category = label(&watch.category);
            }
            if let Source::Posting { category, .. } = &mut item.source {
                *category = label(category);
            }
        }
        self
    }

    fn push(&mut self, item: Item) {
        // Keep outstanding work across weeks. Restrict completed evidence by
        // source date, since review decisions have no recorded completion date.
        match item.status {
            Status::Difference | Status::Overdue | Status::Pending | Status::PossibleIncrease => {
                self.open.push(item)
            }
            _ if item.date >= self.week_start => self.resolved.push(item),
            _ => {}
        }
    }

    fn statements(&mut self, c: &Connection) -> Result<()> {
        // A close belongs to an account and bank date. Use inbox's tie-break
        // (last dated evidence wins), never one result per imported row.
        let mut q = c.prepare(&format!(
            "SELECT b.id,s.source,s.bank_date,s.bank_cents,{balance}
             FROM import_batches b JOIN accounts a ON a.id=b.account_id
             LEFT JOIN statement_sources s ON s.batch_id=b.id
             WHERE b.account_id=?1 AND coalesce(s.bank_date,b.last_date)<=?2
             ORDER BY s.bank_date DESC,b.id DESC",
            balance = inbox::REGISTER_AT_BANK_DATE
        ))?;
        let mut rows = q.query(params![self.account_id, self.as_of])?;
        let mut previous = None;
        while let Some(r) = rows.next()? {
            let (Some(day), Some(bank), Some(ledger)) = (
                r.get::<_, Option<String>>(2)?,
                r.get::<_, Option<i64>>(3)?,
                r.get::<_, Option<i64>>(4)?,
            ) else {
                self.coverage.imports_without_comparable_close += 1;
                continue;
            };
            if previous.as_ref() == Some(&day) {
                continue;
            }
            previous = Some(day.clone());
            let difference = ledger
                .checked_sub(bank)
                .ok_or("Bank difference exceeds range")?;
            if self.coverage.latest_bank_date.is_none() {
                self.coverage.latest_bank_date = Some(day.clone());
                self.coverage.latest_difference_cents = Some(difference);
            }
            self.push(Item {
                date: day,
                label: r.get(1)?,
                cents: difference,
                status: if difference == 0 {
                    Status::Balanced
                } else {
                    Status::Difference
                },
                price_watch: None,
                source: Source::Statement {
                    batch_id: r.get(0)?,
                    bank_cents: bank,
                    register_cents: ledger,
                },
            });
        }
        Ok(())
    }

    fn bills(&mut self, c: &Connection, mut first: NaiveDate, cutoff: NaiveDate) -> Result<()> {
        // Expand older carry-ins in disjoint spans within the schedule horizon.
        while first < cutoff {
            let last = first
                .checked_add_days(Days::new(3660))
                .unwrap_or(cutoff)
                .min(cutoff.pred_opt().ok_or("Invalid review date")?);
            for bill in bill_review::occurrences(c, self.account_id, first, last)? {
                let cents = get_i(&bill, "cents")?;
                if cents >= 0 {
                    continue;
                }
                let status = match get_str(&bill, "status")? {
                    "Matched" => Status::Matched,
                    "Skipped" => Status::Skipped,
                    "Unreviewed" => Status::Overdue,
                    _ => return Err("Unknown bill status".into()),
                };
                self.push(Item {
                    date: get_str(&bill, "date")?.into(),
                    label: get_str(&bill, "name")?.into(),
                    cents,
                    status,
                    price_watch: None,
                    source: Source::Bill {
                        source: get_str(&bill, "source")?.into(),
                        bill_id: get_i(&bill, "bill_id")?,
                        matched_entry_id: bill["entry_id"].as_i64(),
                    },
                });
            }
            first = last.succ_opt().ok_or("Invalid review date")?;
        }
        Ok(())
    }

    fn postings(&mut self, c: &Connection) -> Result<()> {
        // One register posting, even when it has several split allocations.
        let mut q = c.prepare(&format!(
            "SELECT p.id,p.date,p.payee,p.cents,p.display_category,p.pending_review,s.end
             FROM ({}) p LEFT JOIN cleared cl ON cl.entry_id=p.id
             LEFT JOIN statements s ON s.id=cl.statement_id AND s.account_id=p.account_id
             WHERE p.account_id=?1 AND p.date<=?2
               AND (p.pending_review OR (p.statement_reviewed=1 AND p.date>=?3))
             ORDER BY p.date,p.id",
            inbox::REVIEW_POSTINGS
        ))?;
        let mut rows = q.query(params![self.account_id, self.as_of, self.week_start])?;
        while let Some(r) = rows.next()? {
            self.push(Item {
                date: r.get(1)?,
                label: r.get(2)?,
                cents: r.get(3)?,
                status: if r.get(5)? {
                    Status::Pending
                } else {
                    Status::Reviewed
                },
                price_watch: None,
                source: Source::Posting {
                    entry_id: r.get(0)?,
                    category: r.get(4)?,
                    cleared_through: r.get(6)?,
                },
            });
        }
        Ok(())
    }
}

pub(crate) fn read(c: &Connection, account: i64, as_of: &str) -> Result<Report> {
    let cutoff = date(as_of)?;
    let week_start = cutoff
        .checked_sub_days(Days::new(6))
        .ok_or("Invalid review date")?;
    let (opening_date, currency): (String, String) = c.query_row(
        "SELECT opening_date,currency FROM accounts WHERE id=?1 AND id>0",
        [account],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    let (latest_posting, reconciled_through) = crate::payday::activity_through(c, account, as_of)?;
    let opened = date(&opening_date)?;
    if cutoff < opened {
        return Err(format!(
            "Choose a week ending on or after the account opened on {opening_date}."
        )
        .into());
    }
    let mut report = Report {
        account_id: account,
        currency,
        opening_date,
        week_start: week_start.to_string(),
        as_of: as_of.to_owned(),
        coverage: Coverage {
            latest_posting,
            reconciled_through,
            ..Default::default()
        },
        open_count: 0,
        resolved_count: 0,
        open_truncated: false,
        resolved_truncated: false,
        open: Vec::new(),
        resolved: Vec::new(),
    };
    report.statements(c)?;
    report.bills(c, opened, cutoff)?;
    renewals::add(c, &mut report, week_start)?;
    report.postings(c)?;
    report.open_count = report.open.len();
    report.resolved_count = report.resolved.len();
    Ok(report)
}
