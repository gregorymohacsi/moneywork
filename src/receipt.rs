use crate::{Entry, Result, cents, date};
use chrono::NaiveDate;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS receipt_evidence(
        id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL REFERENCES accounts(id),
        entry_id INTEGER NOT NULL REFERENCES entries(id),text TEXT NOT NULL,UNIQUE(account_id,text));
        CREATE TABLE IF NOT EXISTS receipt_postings(entry_id INTEGER PRIMARY KEY REFERENCES entries(id));")?;
    Ok(())
}

#[derive(Serialize, Default)]
pub struct Extracted {
    pub merchant: String,
    pub date: Option<String>,
    pub total_cents: Option<i64>,
    pub gst_cents: Option<i64>,
    pub currency: Option<String>,
    pub category: String,
    pub warnings: Vec<String>,
}
fn one<T: Ord>(mut values: Vec<T>) -> Option<T> {
    values.sort();
    values.dedup();
    if values.len() == 1 {
        values.pop()
    } else {
        None
    }
}
fn line_amount(line: &str) -> Option<i64> {
    let values = line
        .split_whitespace()
        .filter_map(|word| {
            let token = word
                .trim_matches(|c: char| matches!(c, ':' | '$' | '£' | '€' | '=' | '(' | ')'))
                .trim_start_matches("NZ$");
            let (whole, fraction) = token.split_once('.')?;
            if whole.is_empty() || fraction.len() != 2 {
                return None;
            }
            let groups: Vec<_> = whole.split(',').collect();
            if groups.len() > 1
                && (groups[0].len() > 3 || groups.iter().skip(1).any(|g| g.len() != 3))
            {
                return None;
            }
            cents(&token.replace(',', "")).ok().filter(|n| *n >= 0)
        })
        .collect();
    one(values)
}
pub fn extract(unit: &str, text: &str) -> Result<Extracted> {
    validate_text(text)?;
    let mut r = Extracted::default();
    let mut dates = Vec::new();
    let mut totals = Vec::new();
    let mut taxes = Vec::new();
    let mut currencies = Vec::new();
    let mut ambiguous_total = false;
    let mut gst_seen = false;
    let mut unclear_gst = false;
    for line in text.lines().map(str::trim).filter(|l| !l.is_empty()) {
        let upper = line.to_ascii_uppercase();
        let words: Vec<_> = upper
            .split(|c: char| !c.is_ascii_alphabetic())
            .filter(|s| !s.is_empty())
            .collect();
        if r.merchant.is_empty() && !["RECEIPT", "INVOICE", "TAX INVOICE"].contains(&upper.as_str())
        {
            r.merchant = line.to_string();
        }
        for word in line.split_whitespace() {
            let s = word.trim_matches(|c: char| !c.is_ascii_digit());
            if let Ok(d) = date(s).or_else(|_| {
                Ok::<_, Box<dyn std::error::Error>>(NaiveDate::parse_from_str(s, "%d/%m/%Y")?)
            }) {
                dates.push(d.to_string());
            }
        }
        for code in ["NZD", "AUD", "USD", "EUR", "GBP", "CAD", "JPY"] {
            if words.contains(&code) {
                currencies.push(code.to_owned());
            }
        }
        for (symbol, code) in [("NZ$", "NZD"), ("€", "EUR"), ("£", "GBP")] {
            if upper.contains(symbol) {
                currencies.push(code.to_owned());
            }
        }
        let amount = line_amount(&upper);
        if words.contains(&"GST") {
            gst_seen = true;
            if let Some(n) = amount {
                taxes.push(n);
            } else {
                unclear_gst = true;
            }
        }
        let total_line = (words.contains(&"TOTAL")
            && !words
                .iter()
                .any(|s| ["SUB", "SUBTOTAL", "SAVINGS", "TAX", "GST", "DISCOUNT"].contains(s)))
            || upper.starts_with("AMOUNT DUE");
        if total_line {
            if let Some(n) = amount {
                totals.push(n);
            } else {
                ambiguous_total = true;
            }
        }
    }
    r.date = one(dates);
    r.total_cents = if ambiguous_total { None } else { one(totals) };
    r.gst_cents = if unclear_gst { None } else { one(taxes) };
    if gst_seen && r.gst_cents.is_none() {
        r.warnings
            .push("GST is unclear. Check the tax lines on the original document.".into());
    }
    r.currency = one(currencies);
    let merchant = r.merchant.to_ascii_lowercase();
    r.category = if merchant.contains("grocer") || merchant.contains("supermarket") {
        "Household / Groceries"
    } else if merchant.contains("pharmacy") {
        "Healthcare"
    } else {
        "Uncategorised"
    }
    .into();
    if r.merchant.is_empty() {
        r.warnings.push("Enter the merchant.".into());
    }
    if r.date.is_none() {
        r.warnings
            .push("Date missing or ambiguous. Check the original.".into());
    }
    if r.total_cents.is_none() {
        r.warnings
            .push("Total missing or ambiguous. Check the amount paid.".into());
    }
    if r.currency.as_deref() != Some(unit) {
        r.warnings.push(
            format!("Verify currency. Enter an independently confirmed {unit} amount for this account."),
        );
    }
    if let (Some(gst), Some(total)) = (r.gst_cents, r.total_cents) {
        if gst > total {
            r.warnings
                .push("GST exceeds the total. Check both fields.".into());
        }
    }
    if text.to_ascii_uppercase().contains("INVOICE") {
        r.warnings
            .push("An invoice may be unpaid. Verify payment before recording an outflow.".into());
    }
    Ok(r)
}
fn validate_text(text: &str) -> Result<()> {
    if text.trim().is_empty() || text.len() > 65536 {
        return Err("Enter 1 to 65536 bytes of document text.".into());
    }
    Ok(())
}
#[derive(Serialize)]
pub struct Match {
    pub id: i64,
    pub date: String,
    pub payee: String,
    pub cents: i64,
}
pub fn matches(c: &Connection, id: i64, day: &str, amount: i64) -> Result<Vec<Match>> {
    date(day)?;
    let mut q=c.prepare("SELECT id,date,payee,cents FROM entries WHERE account_id=?1 AND cents=?2 AND date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days') AND kind!='transfer' ORDER BY abs(julianday(date)-julianday(?3)),id")?;
    Ok(q.query_map(params![id, amount, day], |r| {
        Ok(Match {
            id: r.get(0)?,
            date: r.get(1)?,
            payee: r.get(2)?,
            cents: r.get(3)?,
        })
    })?
    .collect::<rusqlite::Result<Vec<_>>>()?)
}
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Reviewed {
    pub date: String,
    pub payee: String,
    pub total: String,
    pub currency: String,
    pub category: String,
    pub paid: bool,
}
impl Reviewed {
    pub fn posting(self, unit: &str) -> Result<Entry> {
        let n = cents(&self.total)?;
        if self.currency != unit
            || !self.paid
            || n <= 0
            || self.category.trim().eq_ignore_ascii_case("transfer")
        {
            return Err(format!("Confirm a paid {unit} expense, positive total and spending category.").into());
        }
        Ok(Entry {
            date: self.date,
            payee: self.payee.trim().to_string(),
            category: self.category.trim().to_string(),
            memo: String::new(),
            bank_type: None,
            source_id: None,
            cents: -n,
            kind: "receipt".into(),
        })
    }
}
pub fn attach(c: &Connection, id: i64, posting: i64, text: &str, approve: bool) -> Result<i64> {
    validate_text(text)?;
    if !approve {
        return Err("Explicit evidence attachment approval required.".into());
    }
    c.query_row(
        "SELECT id FROM entries WHERE id=?1 AND account_id=?2",
        params![posting, id],
        |_| Ok(()),
    )?;
    let text = text.trim();
    c.execute("INSERT INTO receipt_evidence(account_id,entry_id,text) VALUES(?1,?2,?3) ON CONFLICT(account_id,text) DO NOTHING",params![id,posting,text])?;
    let (saved, linked): (i64, i64) = c.query_row(
        "SELECT id,entry_id FROM receipt_evidence WHERE account_id=?1 AND text=?2",
        params![id, text],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    if linked != posting {
        return Err("This document is already attached to another entry.".into());
    }
    Ok(saved)
}
#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn receipt_symbol_is_checked_against_file_currency() {
        let text = "Example Shop\n2027-04-02\nTOTAL €17.50";
        let receipt = extract("EUR", text).unwrap();
        assert_eq!(receipt.currency.as_deref(), Some("EUR"));
        assert_eq!(receipt.total_cents, Some(1750));
        assert!(receipt.warnings.is_empty());
        assert!(!extract("GBP", text).unwrap().warnings.is_empty());
        assert!(extract("USD", "TOTAL $8.50").unwrap().currency.is_none());
    }
    #[test]
    fn nz_totals_dates_and_ambiguity() {
        let r = extract("NZD", "Fictional Grocer\n05/02/2027\nSubtotal 10.00\nGST 1.50\nTOTAL NZD 11.50")
            .unwrap();
        assert_eq!(r.total_cents, Some(1150));
        assert_eq!(r.date.as_deref(), Some("2027-02-05"));
        assert_eq!(r.gst_cents, Some(150));
        assert!(r.warnings.is_empty());
        let bad =
            extract("NZD", "Fictional Grocer\n05/02/2027\nTotal 11.05\nTOTAL 11.50\nGST 1.50").unwrap();
        assert!(bad.total_cents.is_none() && bad.currency.is_none());
        assert!(extract("NZD", "").is_err());
        let blurry = extract("NZD", "Fictional\nT0TAL NZD I1.S0").unwrap();
        assert!(blurry.date.is_none() && blurry.total_cents.is_none());
    }
}
