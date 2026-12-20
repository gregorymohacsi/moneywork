//! Map a bank's original CSV directly to entries. Preview, setup and draft
//! replay the same indices. No lossy intermediate CSV or ledger write here.
use crate::{Entry, Result, currency, regional::Formats};
use chrono::NaiveDate;
use csv::StringRecord;
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use sha2::{Digest, Sha256};
use std::collections::HashSet;

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Layout {
    delimiter: char,
    #[serde(default)]
    skip: usize,
    header: bool,
    #[serde(default)]
    footer: usize,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Mapping {
    layout: Layout,
    date: Option<usize>,
    payee: Option<usize>,
    amount: Option<usize>,
    debit: Option<usize>,
    credit: Option<usize>,
    direction: Option<usize>,
    memo: Option<usize>,
    id: Option<usize>,
    currency: Option<usize>,
    bank_type: Option<usize>,
    dates: String,
    numbers: String,
    #[serde(default)]
    reverse: bool,
}

fn normalized(label: &str) -> String {
    label
        .trim_start_matches('\u{feff}')
        .to_lowercase()
        .chars()
        .filter(|ch| ch.is_alphanumeric())
        .collect()
}
fn unit_col(label: &str) -> bool {
    matches!(
        label,
        "currency"
            | "currencycode"
            | "ccy"
            | "accountcurrency"
            | "isocurrency"
            | "transactioncurrency"
            | "curr"
    )
}
fn role(label: &str) -> &'static str {
    match label {
        "date" | "transactiondate" | "posteddate" | "dateposted" | "postingdate"
        | "bookingdate" | "bookdate" | "valuedate" | "effectivedate" | "processdate"
        | "txndate" | "dateoftransaction" | "datetime" | "buchungstag" | "fecha" | "data"
        | "datum" => "date",
        "payee"
        | "description"
        | "details"
        | "particulars"
        | "name"
        | "merchant"
        | "merchantname"
        | "narrative"
        | "narration"
        | "transaction"
        | "transactiondescription"
        | "transactiondetails"
        | "counterparty"
        | "beneficiary"
        | "recipient"
        | "libellé"
        | "concepto"
        | "omschrijving"
        | "beschreibung" => "payee",
        "amount" | "transactionamount" | "transactionvalue" | "amt" | "value" | "signedamount"
        | "netamount" | "montant" | "betrag" | "importe" | "importo" | "bedrag" => "amount",
        "withdrawal" | "withdrawals" | "debit" | "debits" | "debitamount" | "withdrawalamount"
        | "payment" | "payments" | "moneyout" | "paidout" | "outflow" | "out" | "charge"
        | "charges" | "débit" | "soll" => "debit",
        "deposit" | "deposits" | "credit" | "credits" | "creditamount" | "depositamount"
        | "moneyin" | "paidin" | "receipt" | "receipts" | "inflow" | "in" | "crédit" | "haben" => {
            "credit"
        }
        "debitcredit"
        | "creditdebit"
        | "drcr"
        | "crdr"
        | "dc"
        | "debitcreditindicator"
        | "direction" => "direction",
        "memo"
        | "reference"
        | "notes"
        | "note"
        | "comments"
        | "additionalinformation"
        | "paymentreference" => "memo",
        "transactionid" | "uniqueid" | "fitid" | "txnid" | "transactionnumber" => "id",
        "type" | "transactiontype" => "bank_type",
        name if unit_col(name) => "currency",
        _ => "",
    }
}
fn detect(text: &str) -> Layout {
    let mut best = Layout {
        delimiter: ',',
        skip: 0,
        header: true,
        footer: 0,
    };
    let mut score = 0;
    let mut previous = std::collections::HashMap::new();
    // Probe physical lines independently. Bank preambles need not be CSV records.
    for (skip, line) in text.split('\n').take(64).enumerate() {
        if line.len() > 32768 {
            continue;
        }
        let mut seen_data = false;
        for delimiter in [',', ';', '\t', '|'] {
            if !line.contains(delimiter) {
                continue;
            }
            let mut reader = csv::ReaderBuilder::new()
                .has_headers(false)
                .delimiter(delimiter as u8)
                .from_reader(line.as_bytes());
            let Some(Ok(row)) = reader.records().next() else {
                continue;
            };
            if !(2..=256).contains(&row.len()) {
                continue;
            }
            let names: Vec<_> = row.iter().map(normalized).collect();
            let roles: HashSet<_> = names
                .iter()
                .map(|s| role(s))
                .filter(|r| !r.is_empty())
                .collect();
            let has_date = row
                .iter()
                .any(|v| day(v, "dmy").is_ok() || day(v, "mdy").is_ok());
            let header = !has_date || roles.len() >= 2 && roles.contains("date");
            // Stop at the first dated record. The next transaction might
            // contain recognisable field names or more unquoted delimiters.
            seen_data |= !header;
            if !header && previous.get(&delimiter) == Some(&(skip.saturating_sub(1), row.len())) {
                if score < 100 {
                    best = Layout {
                        delimiter,
                        skip: skip - 1,
                        header: true,
                        footer: 0,
                    };
                    score = 100;
                }
                continue;
            }
            if header && row.iter().all(|s| s.trim().parse::<f64>().is_err()) {
                previous.insert(delimiter, (skip, row.len()));
            }
            let rank = if header {
                100 * roles.len() + row.len().min(12) + if roles.contains("date") { 100 } else { 0 }
            } else {
                5 + row.len().min(10)
            };
            if rank > score {
                score = rank;
                best = Layout {
                    delimiter,
                    skip,
                    header,
                    footer: 0,
                };
            }
            if score >= 400 {
                return best;
            }
        }
        if score >= 200 || seen_data {
            break;
        }
        if skip >= 5 && score >= 8 {
            break;
        }
    }
    best
}

fn body<'a>(text: &'a str, layout: &Layout) -> Result<&'a str> {
    if !matches!(layout.delimiter, ',' | ';' | '\t' | '|') {
        return Err("Choose comma, semicolon, tab or pipe.".into());
    }
    if layout.skip > 10000 || layout.footer > 10000 {
        return Err("Skip up to 10,000 lines at either end.".into());
    }
    let mut content = text
        .trim_start_matches('\u{feff}')
        .trim_end_matches(['\r', '\n']);
    for _ in 0..layout.skip {
        content = content
            .split_once('\n')
            .ok_or("No data after skipped lines.")?
            .1;
    }
    for _ in 0..layout.footer {
        content = content
            .rsplit_once('\n')
            .ok_or("No rows before the footer.")?
            .0;
    }
    if content.trim().is_empty() {
        return Err("No CSV rows left. Check the skipped lines.".into());
    }
    Ok(content)
}
// csv accepts unterminated quotes at EOF. A broken memo must not absorb
// the rest of a statement and silently hide later transactions.
fn check_quotes(body: &str, layout: &Layout) -> Result<()> {
    let mut line = layout.skip + 1;
    let mut start = true;
    let mut opened = None;
    let mut bytes = body.bytes().peekable();
    while let Some(byte) = bytes.next() {
        if opened.is_some() {
            if byte == b'"' {
                if bytes.peek() == Some(&b'"') {
                    bytes.next();
                    continue;
                }
                if let Some(&next) = bytes.peek()
                    && !matches!(next, b'\r' | b'\n')
                    && next != layout.delimiter as u8
                {
                    return Err(
                        format!("Line {line} · Check the text after the closing quote.").into(),
                    );
                }
                opened = None;
            }
        } else {
            if byte == b'"' && start {
                opened = Some(line);
            }
            start = byte == layout.delimiter as u8 || matches!(byte, b'\r' | b'\n');
        }
        if byte == b'\n' {
            line += 1;
        }
    }
    if let Some(line) = opened {
        return Err(
            format!("Line {line} · Missing closing quote. Check the export or footer.").into(),
        );
    }
    Ok(())
}

fn reader<'a>(text: &'a str, layout: &Layout) -> Result<csv::Reader<&'a [u8]>> {
    Ok(csv::ReaderBuilder::new()
        .delimiter(layout.delimiter as u8)
        .has_headers(layout.header)
        .trim(csv::Trim::All)
        .flexible(true)
        .from_reader(body(text, layout)?.as_bytes()))
}
fn headings(reader: &mut csv::Reader<&[u8]>, layout: &Layout) -> Result<Vec<String>> {
    let first = reader.headers()?;
    if first.is_empty() || first.len() > 256 {
        return Err("Choose a layout with 1 to 256 columns.".into());
    }
    Ok(first
        .iter()
        .map(|v| {
            if layout.header {
                v.to_string()
            } else {
                String::new()
            }
        })
        .collect())
}

pub fn inspect(c: &Connection, text: &str, layout: Option<Layout>) -> Result<Value> {
    let layout = layout.unwrap_or_else(|| detect(text));
    let mut rdr = reader(text, &layout)?;
    let headers = headings(&mut rdr, &layout)?;
    let names: Vec<_> = headers.iter().map(|h| normalized(h)).collect();
    let fields: Vec<_> = names.iter().map(|v| role(v)).collect();
    let col = |key: &str| fields.iter().position(|v| *v == key);
    let prefer = |label: &str| names.iter().position(|v| v == label);
    let date = prefer("date").or_else(|| col("date"));
    let amount = prefer("amount").or_else(|| col("amount"));
    let payee = prefer("payee")
        .or_else(|| prefer("description"))
        .or_else(|| col("payee"))
        .or_else(|| col("memo"));
    let mut samples = Vec::new();
    let formats = Formats::read(c)?;
    let mut dates = if formats.dates == "mdy" { "mdy" } else { "dmy" };
    let mut dmy = false;
    let mut mdy = false;
    let mut iso = false;
    let mut dot = false;
    let mut comma = false;
    let unit = currency::code(c)?;
    for record in rdr.records().take(32) {
        let row = record?;
        if let Some(v) = date.and_then(|n| row.get(n)) {
            let d = day(v, "dmy").is_ok();
            let m = day(v, "mdy").is_ok();
            dmy |= d && !m;
            mdy |= m && !d;
            iso |= day(v, "ymd").is_ok();
        }
        for index in [amount, col("debit"), col("credit")].into_iter().flatten() {
            if let Some(v) = row.get(index).filter(|v| !v.is_empty()) {
                let point = money(v, unit, false).is_ok();
                let decimal = money(v, unit, true).is_ok();
                dot |= point && !decimal;
                comma |= decimal && !point;
            }
        }
        if samples.len() < 4 {
            samples.push(
                row.iter()
                    .take(headers.len())
                    .map(|v| v.chars().take(100).collect::<String>())
                    .collect::<Vec<_>>(),
            );
        }
    }
    if mdy && !dmy {
        dates = "mdy";
    }
    if dmy && !mdy {
        dates = "dmy";
    }
    if iso && !dmy && !mdy {
        dates = "ymd";
    }
    let mapping = Mapping {
        layout: layout.clone(),
        date,
        payee,
        amount,
        debit: col("debit").filter(|_| amount.is_none()),
        credit: col("credit").filter(|_| amount.is_none()),
        direction: col("direction").filter(|_| amount.is_some()),
        memo: col("memo").filter(|m| Some(*m) != payee),
        id: col("id"),
        currency: col("currency"),
        bank_type: col("bank_type"),
        dates: dates.into(),
        numbers: match (dot, comma) {
            (true, false) => "dot".into(),
            (false, true) => "comma".into(),
            _ => formats.numbers,
        },
        reverse: false,
    };
    let key = if layout.header && headers.iter().any(|h| !h.is_empty()) {
        Some(format!(
            "{:x}",
            Sha256::digest(serde_json::to_vec(&(
                currency::code(c)?,
                layout.delimiter,
                &headers
            ))?)
        ))
    } else {
        None
    };
    Ok(
        json!({"headers":headers.iter().map(|v|v.chars().take(100).collect::<String>()).collect::<Vec<_>>(),
        "samples":samples,"suggestion":mapping,"key":key}),
    )
}

fn day(raw: &str, order: &str) -> Result<String> {
    let raw = raw.trim();
    let date = raw
        .split_once(['T', ' '])
        .filter(|(_, time)| {
            time.contains(':') && time.as_bytes().first().is_some_and(u8::is_ascii_digit)
        })
        .map_or(raw, |(d, _)| d);
    let value = date.replace(['.', '/', ' ', ','], "-").replace("--", "-");
    let year_first = value.split('-').next().is_some_and(|s| s.len() == 4);
    let formats: &[&str] = if year_first {
        &["%Y-%m-%d"]
    } else if value.len() == 8 && value.bytes().all(|v| v.is_ascii_digit()) {
        match order {
            "mdy" => &["%Y%m%d", "%m%d%Y"],
            "dmy" => &["%Y%m%d", "%d%m%Y"],
            _ => &["%Y%m%d"],
        }
    } else {
        match order {
            "dmy" => &["%d-%m-%Y", "%d-%b-%Y", "%d-%B-%Y"],
            "mdy" => &["%m-%d-%Y", "%b-%d-%Y", "%B-%d-%Y"],
            _ => &[],
        }
    };
    for fmt in formats {
        if let Ok(d) = NaiveDate::parse_from_str(&value, fmt) {
            if (1000..=9999).contains(&chrono::Datelike::year(&d)) {
                return Ok(d.to_string());
            }
        }
    }
    if value.rsplit('-').next().is_some_and(|s| s.len() == 2) && !year_first {
        let fmt = if order == "dmy" {
            "%d-%m-%y"
        } else if order == "mdy" {
            "%m-%d-%y"
        } else {
            return Err("Check the date order.".into());
        };
        if let Ok(d) = NaiveDate::parse_from_str(&value, fmt) {
            return Ok(d.to_string());
        }
    }
    Err("Check the date column and day/month order.".into())
}

fn direction(value: &str) -> Result<i64> {
    match value.trim().to_ascii_lowercase().as_str() {
        "d" | "dr" | "debit" | "withdrawal" | "out" | "payment" | "-" => Ok(-1),
        "c" | "cr" | "credit" | "deposit" | "in" | "receipt" | "+" => Ok(1),
        _ => Err("Expected Debit/Credit, DR/CR, D/C, Out/In or −/+.".into()),
    }
}
fn money(value: &str, unit: &str, comma: bool) -> Result<i64> {
    let upper = value.trim().to_uppercase().replace('−', "-");
    let mut s = upper.as_str();
    let mut minus = false;
    let mut plus = false;
    if s.starts_with('(') && s.ends_with(')') {
        minus = true;
        s = s[1..s.len() - 1].trim();
    }
    if let Some(t) = s.strip_suffix("DR").or_else(|| s.strip_suffix('-')) {
        minus = true;
        s = t.trim();
    }
    if let Some(t) = s.strip_suffix("CR").or_else(|| s.strip_suffix('+')) {
        plus = true;
        s = t.trim();
    }
    let strip_sign = |s: &str| match s.as_bytes().first() {
        Some(b'-') => -1,
        Some(b'+') => 1,
        _ => 0,
    };
    let sign = strip_sign(s);
    if sign != 0 {
        minus |= sign < 0;
        plus |= sign > 0;
        s = s[1..].trim();
    }
    let symbol = match unit {
        "EUR" => "€",
        "GBP" => "£",
        _ => "$",
    };
    if let Some(t) = s.strip_prefix(unit).or_else(|| s.strip_suffix(unit)) {
        s = t.trim();
    }
    if let Some(t) = s.strip_prefix(symbol).or_else(|| s.strip_suffix(symbol)) {
        s = t.trim();
    }
    if sign == 0 {
        let sign = strip_sign(s);
        if sign != 0 {
            minus |= sign < 0;
            plus |= sign > 0;
            s = s[1..].trim();
        }
    }
    if minus && plus {
        return Err("Conflicting amount signs.".into());
    }
    let decimal = if comma { ',' } else { '.' };
    let group = if comma { '.' } else { ',' };
    let (whole, part) = s.split_once(decimal).unwrap_or((s, ""));
    let err = "Check the number format and use up to two decimal places.";
    if part.len() > 2 || !part.bytes().all(|b| b.is_ascii_digit()) {
        return Err(err.into());
    }
    let normalized = whole.replace(['\u{a0}', '\u{202f}'], " ");
    let mut digits = String::new();
    let separator = normalized.chars().find(|ch| !ch.is_ascii_digit());
    if let Some(sep) = separator {
        if ![group, ' ', '\''].contains(&sep) {
            return Err("Check the amount and its currency symbol.".into());
        }
        for (index, chunk) in normalized.split(sep).enumerate() {
            if !chunk.bytes().all(|b| b.is_ascii_digit())
                || chunk.is_empty()
                || chunk.len() > 3
                || index > 0 && chunk.len() != 3
            {
                return Err(err.into());
            }
            digits.push_str(chunk);
        }
    } else {
        digits.push_str(&normalized);
    }
    if digits.is_empty() && part.is_empty() {
        return Err("Missing amount.".into());
    }
    let n = crate::cents(&format!("{digits}.{part}"))
        .map_err(|_| "Amount exceeds the supported range.")?;
    Ok(if minus { -n } else { n })
}

impl Mapping {
    fn validate(&self, width: usize) -> Result<()> {
        if self.date.is_none() || self.payee.is_none() {
            return Err("Choose a date and a payee or description.".into());
        }
        if !matches!(
            (self.amount, self.debit, self.credit, self.direction),
            (Some(_), None, None, _) | (None, Some(_), Some(_), None)
        ) {
            return Err("Choose one amount, or both money out and money in.".into());
        }
        let mut used = HashSet::new();
        for n in [
            self.date,
            self.payee,
            self.amount,
            self.debit,
            self.credit,
            self.direction,
            self.memo,
            self.id,
            self.currency,
            self.bank_type,
        ]
        .into_iter()
        .flatten()
        {
            if n >= width {
                return Err("A mapped column is missing. Check the separator.".into());
            }
            if !used.insert(n) {
                return Err("Use a different source column for each field.".into());
            }
        }
        if !matches!(self.dates.as_str(), "dmy" | "mdy" | "ymd")
            || !matches!(self.numbers.as_str(), "dot" | "comma")
        {
            return Err("Choose valid date and number formats.".into());
        }
        Ok(())
    }

    fn parse_row(&self, r: &StringRecord, unit: &str, units: &[usize]) -> Result<Entry> {
        let get = |idx: Option<usize>| idx.and_then(|i| r.get(i)).unwrap_or("").trim();
        for &i in units {
            let declared = get(Some(i));
            if !declared.is_empty() {
                currency::check_statement(unit, declared)?;
            }
        }
        let parse = |s: &str| money(s, unit, self.numbers == "comma");
        let amount = if self.amount.is_some() {
            let n = parse(get(self.amount))?;
            if self.direction.is_some() {
                let sign = direction(get(self.direction))?;
                if sign > 0 && n < 0 {
                    return Err("A credit has a negative amount. Check the direction.".into());
                }
                n.abs() * sign
            } else {
                n
            }
        } else {
            let optional = |s: &str| if s.is_empty() { Ok(0) } else { parse(s) };
            let out = get(self.debit);
            let incoming = get(self.credit);
            if out.is_empty() && incoming.is_empty() {
                return Err("Both amount fields are empty.".into());
            }
            let debit = optional(out)?;
            let credit = optional(incoming)?;
            if debit != 0 && credit != 0 {
                return Err("Both money out and money in contain amounts.".into());
            }
            if credit < 0 {
                return Err("Money in is negative. Check the selected columns.".into());
            }
            if debit != 0 { -debit.abs() } else { credit }
        };
        let present = |n| Some(get(n)).filter(|s| !s.is_empty()).map(str::to_owned);
        Ok(Entry {
            date: day(get(self.date), &self.dates)?,
            payee: present(self.payee).unwrap_or_else(|| "Unspecified payee".into()),
            cents: if self.reverse { -amount } else { amount },
            memo: get(self.memo).to_owned(),
            source_id: present(self.id),
            bank_type: present(self.bank_type),
            category: "Uncategorised".into(),
            kind: "unreviewed".into(),
        })
    }

    pub fn parse(&self, unit: &str, text: &str) -> Result<Vec<Entry>> {
        check_quotes(body(text, &self.layout)?, &self.layout)?;
        let mut rdr = reader(text, &self.layout)?;
        let headers = headings(&mut rdr, &self.layout)?;
        self.validate(headers.len())?;
        // Recognised currency declarations remain authoritative even if a
        // different column is selected or the optional selector is empty.
        let units: Vec<_> = headers
            .iter()
            .enumerate()
            .filter_map(|(i, h)| {
                (unit_col(&normalized(h)) || Some(i) == self.currency).then_some(i)
            })
            .collect();
        let mut out = Vec::new();
        for record in rdr.records() {
            let r = record?;
            if r.iter().all(|s| s.trim().is_empty()) {
                continue;
            }
            let line = self.layout.skip + r.position().map_or(out.len() + 1, |p| p.line() as usize);
            if r.len() != headers.len() {
                return Err(format!("Line {line} has {} columns. Expected {}. Check the separator, quotes or footer.",r.len(),headers.len()).into());
            }
            out.push(
                self.parse_row(&r, unit, &units)
                    .map_err(|e| format!("Line {line} · {e}"))?,
            );
        }
        if out.is_empty() {
            return Err("No transaction rows. Check the header and skipped lines.".into());
        }
        Ok(out)
    }
    pub fn preview(&self, c: &Connection, text: &str) -> Result<Value> {
        let rows = self.parse(currency::code(c)?, text)?;
        let mut incoming = 0i64;
        let mut outgoing = 0i64;
        for r in &rows {
            let total = if r.cents < 0 {
                &mut outgoing
            } else {
                &mut incoming
            };
            *total = total
                .checked_add(r.cents)
                .ok_or("Statement total overflow.")?;
        }
        Ok(
            json!({"count":rows.len(),"incoming":incoming,"outgoing":outgoing,"net":incoming+outgoing,
            "rows":rows.iter().take(6).collect::<Vec<_>>() }),
        )
    }
}

#[cfg(test)]
mod tests;
