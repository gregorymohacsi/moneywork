use rusqlite::OptionalExtension;
mod assistant;
mod bill_review;
mod bill_check;
mod bill_posting;
mod export_windows;
mod budget_check;
mod year_review;
mod year_plans;
mod compare_budgets;
mod year_pay;
mod bills;
mod bank;
mod budget;
mod budget_history;
mod budget_period;
mod budget_plan;
mod budget_rates;
mod budget_targets;
mod budget_year;
mod calendar_range;
mod categories;
mod card_paydown;
mod fixed_loan;
mod forecast_history;
mod cashflow;
mod inbox;
mod institutions;
mod import_review;
mod import_undo;
mod loans;
mod ledger;
mod ledger_review;
mod mix;
mod savings_goal;
#[cfg(windows)]
mod snapshot;
mod reserves;
mod payday;
mod payees;
mod merchant;
mod pilot;
mod position;
mod worth_history;
mod assets;
mod property;
mod receipt;
mod reconcile;
mod rules;
mod matching;
mod reminders;
mod report;
mod sample;
mod scenario;
mod schedule;
mod setup;
mod spending;
mod splits;
mod transfer_review;
mod valuation;
mod weekly_review;
mod what_if;
use chrono::NaiveDate;
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::{
    error::Error,
    io::{self, Read},
};
type Result<T> = std::result::Result<T, Box<dyn Error>>;
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
struct Entry {
    date: String,
    payee: String,
    cents: i64,
    category: String,
    #[serde(default)]
    memo: String,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    bank_type: Option<String>,
    source_id: Option<String>,
    kind: String,
}
#[derive(Debug, Serialize, Deserialize, PartialEq, Eq)]
struct Preview {
    #[serde(default, skip_serializing_if = "Option::is_none")]
    advice: Option<matching::Advice>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    comparison: Option<import_review::Comparison>,
    #[serde(default)]
    suggestion: Option<String>,
    #[serde(default, skip_serializing_if = "Option::is_none")]
    proposal: Option<merchant::Proposal>,
    entry: Entry,
    status: String,
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
struct Event {
    date: String,
    name: String,
    cents: i64,
}
#[derive(Debug, Clone, Serialize, Deserialize, PartialEq, Eq)]
struct Day {
    date: String,
    balance: i64,
    events: Vec<Event>,
}
fn date(s: &str) -> Result<NaiveDate> {
    if s.len() != 10 || s.as_bytes()[4] != b'-' || s.as_bytes()[7] != b'-' {
        return Err("date must be YYYY-MM-DD".into());
    }
    Ok(NaiveDate::parse_from_str(s, "%Y-%m-%d")?)
}
fn cents(raw: &str) -> Result<i64> {
    let s = raw.trim();
    if s.is_empty() {
        return Err("empty monetary amount".into());
    }
    let neg = s.starts_with('-');
    let s = s.strip_prefix(['-', '+']).unwrap_or(s);
    let (whole, part) = s.split_once('.').unwrap_or((s, ""));
    if (whole.is_empty() && part.is_empty())
        || !whole.bytes().all(|c| c.is_ascii_digit())
        || part.len() > 2
        || !part.bytes().all(|c| c.is_ascii_digit())
    {
        return Err(format!("invalid exact cents: {raw}").into());
    }
    let w: i64 = if whole.is_empty() { 0 } else { whole.parse()? };
    let p: i64 = match part.len() {
        0 => 0,
        1 => part.parse::<i64>()? * 10,
        _ => part.parse()?,
    };
    let n = w
        .checked_mul(100)
        .and_then(|x| x.checked_add(p))
        .ok_or("amount overflow")?;
    Ok(if neg { -n } else { n })
}
mod currency;
mod csv_mapping;
mod regional;
fn db(path: &str) -> Result<Connection> {
    open_file(path, None)
}

fn open_file(path: &str, create: Option<&str>) -> Result<Connection> {
    open_file_with_formats(path, create, None)
}

fn open_file_with_formats(path: &str, create: Option<&str>, formats: Option<regional::Formats>) -> Result<Connection> {
    if let Some(ref value) = formats { value.validate()?; }
    let unit = currency::supported(create.unwrap_or(currency::DEFAULT))?;
    let target = if unit == currency::DEFAULT { currency::LEGACY } else { currency::CURRENT };
    let mut c = Connection::open(path)?;
    c.execute_batch("PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;")?;
    let version: i32 = c.query_row("PRAGMA user_version", [], |r| r.get(0))?;
    if version > currency::CURRENT {
        return Err("This Moneywork file requires a newer version of the application.".into());
    }
    let app: i32 = c.query_row("PRAGMA application_id", [], |r| r.get(0))?;
    if create.is_some() && (app != 0 || version != 0) {
        return Err("Choose a new, empty money file.".into());
    }
    if version >= currency::LEGACY && app == 0x4D574B31 {
        currency::validate(&c)?;
        return Ok(c);
    }
    let tx = c.transaction_with_behavior(rusqlite::TransactionBehavior::Immediate)?;
    let version: i32 = tx.query_row("PRAGMA user_version", [], |r| r.get(0))?;
    let app: i32 = tx.query_row("PRAGMA application_id", [], |r| r.get(0))?;
    if version > currency::CURRENT {
        return Err("This Moneywork file requires a newer application.".into());
    }
    if create.is_some() && (app != 0 || version != 0) {
        return Err("Choose a new, empty money file.".into());
    }
    if version >= currency::LEGACY && app == 0x4D574B31 {
        currency::validate(&tx)?;
        tx.commit()?;
        return Ok(c);
    }
    let tables: i64 = tx.query_row(
        "SELECT count(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'",
        [],
        |r| r.get(0),
    )?;
    if app != 0x4D574B31 && (app != 0 || tables != 0) {
        return Err("not a Moneywork database".into());
    }
    currency::create_accounts(&tx, unit)?;
    if let Some(value) = formats { value.store(&tx)?; }
    tx.execute_batch("PRAGMA application_id=1297566513;
 CREATE TABLE IF NOT EXISTS entries(id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL REFERENCES accounts(id),date TEXT NOT NULL,payee TEXT NOT NULL,cents INTEGER NOT NULL,category TEXT NOT NULL,kind TEXT NOT NULL,source_id TEXT,transfer_ref INTEGER);
 CREATE UNIQUE INDEX IF NOT EXISTS unique_source ON entries(account_id,source_id) WHERE source_id IS NOT NULL;
 CREATE TABLE IF NOT EXISTS planned(id INTEGER PRIMARY KEY,account_id INTEGER NOT NULL REFERENCES accounts(id),date TEXT NOT NULL,name TEXT NOT NULL,cents INTEGER NOT NULL);
 ")?;
    if !tx.query_row(
        "SELECT EXISTS(SELECT 1 FROM pragma_table_info('entries') WHERE name='memo')",
        [],
        |r| r.get::<_, bool>(0),
    )? {
        tx.execute_batch("ALTER TABLE entries ADD COLUMN memo TEXT NOT NULL DEFAULT ''")?;
    }
    if (1..=3).contains(&version) && app == 0x4D574B31 {
        if version < 3 {
            schedule::install(&tx)?;
        }
        inbox::install(&tx)?;
        tx.pragma_update(None, "user_version", target)?;
        tx.commit()?;
        return Ok(c);
    }
    schedule::install(&tx)?;
    scenario::install(&tx)?;
    report::install(&tx)?;
    assistant::install(&tx)?;
    receipt::install(&tx)?;
    budget::install(&tx)?;
    bill_review::install(&tx)?;
    splits::install(&tx)?;
    payday::install(&tx)?;
    inbox::install(&tx)?;
    payees::install(&tx)?;
    transfer_review::install(&tx)?;
    reconcile::install(&tx)?;
    loans::install(&tx)?;
    tx.pragma_update(None, "user_version", target)?;
    tx.commit()?;
    Ok(c)
}
fn account(
    c: &Connection,
    name: &str,
    kind: &str,
    opening_date: &str,
    opening: i64,
) -> Result<i64> {
    date(opening_date)?;
    if name.trim().is_empty() {
        return Err("account name required".into());
    }
    if ![
        "Everyday",
        "Savings",
        "Credit card",
        "Mortgage",
        "Loan",
        "Cash",
        "Investment",
        "Property",
        "Revolving credit",
    ]
    .contains(&kind)
    {
        return Err("unsupported account type".into());
    }
    c.execute("INSERT INTO accounts(name,kind,currency,opening_date,opening_cents) VALUES(?1,?2,?3,?4,?5)",params![name,kind,currency::code(c)?,opening_date,opening])?;
    Ok(c.last_insert_rowid())
}
fn entry(c: &Connection, id: i64, e: &Entry) -> Result<i64> {
    date(&e.date)?;
    let opening: String =
        c.query_row("SELECT opening_date FROM accounts WHERE id=?1", [id], |r| {
            r.get(0)
        })?;
    if e.date < opening {
        return Err("transaction predates account opening".into());
    }
    if e.payee.trim().is_empty() {
        return Err("payee required".into());
    }
    if e.kind!="transfer" && transfer_review::reserved(&e.category) {
        return Err("Use transfer review for an own-account payment.".into());
    }
    c.execute("INSERT INTO entries(account_id,date,payee,cents,category,kind,source_id,memo) VALUES(?1,?2,?3,?4,?5,?6,?7,?8)",params![id,e.date,e.payee,e.cents,e.category,e.kind,e.source_id,e.memo])?;
    Ok(c.last_insert_rowid())
}
fn register(c: &Connection, id: i64) -> Result<Value> {
    let (opening_date, opening): (String, i64) = c.query_row(
        "SELECT opening_date,opening_cents FROM accounts WHERE id=?1",
        [id],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    let mut rows = vec![
        json!({"Id":0,"NeedsReview":false,"StatementReviewed":null,"Memo":"","Date":opening_date,"Payee":"Opening balance","PayeeKey":"","Category":"","Payment":if opening<0 { -opening } else {0},"Deposit":opening.max(0),"Balance":opening,"Kind":"opening","Cleared":null,"Peer":null,"PeerName":null,"ReviewLink":false,"SplitCategories":[]}),
    ];
    let mut bal = opening;
    let mut q = c.prepare(
        &format!("WITH postings AS ({})
          SELECT e.date,e.payee,e.cents,e.display_category,e.display_kind,e.id,s.end,e.transfer_ref,
                 a.name,t.entry_id IS NOT NULL,
                 (SELECT json_group_array(category) FROM entry_splits sp WHERE sp.entry_id=e.id),
                 e.memo,e.statement_reviewed,e.pending_review OR e.unclassified
          FROM postings e LEFT JOIN cleared cl ON cl.entry_id=e.id
          LEFT JOIN statements s ON s.id=cl.statement_id LEFT JOIN entries peer ON peer.id=e.transfer_ref
          LEFT JOIN accounts a ON a.id=peer.account_id LEFT JOIN transfer_review_original t ON t.entry_id=e.id
          WHERE e.account_id=?1 ORDER BY e.date,e.id", inbox::REVIEW_POSTINGS),
    )?;
    for row in q.query_map([id], |r| {
        Ok((
            r.get::<_, String>(0)?,
            r.get::<_, String>(1)?,
            r.get::<_, i64>(2)?,
            r.get::<_, String>(3)?,
            r.get::<_, String>(4)?,
            r.get::<_, i64>(5)?,
            r.get::<_, Option<String>>(6)?,
            r.get::<_, Option<i64>>(7)?,
            r.get::<_, Option<String>>(8)?,
            r.get::<_, bool>(9)?,
            r.get::<_, String>(10)?,
            r.get::<_, String>(11)?,
            r.get::<_, Option<bool>>(12)?,
            r.get::<_, bool>(13)?,
        ))
    })? {
        let (
            d,
            p,
            n,
            cat,
            k,
            entry_id,
            cleared,
            peer,
            peer_name,
            review_link,
            split_json,
            memo,
            statement_reviewed,
            needs_review,
        ) = row?;
        let split_categories: Vec<String> = serde_json::from_str(&split_json)?;
        bal = bal.checked_add(n).ok_or("balance overflow")?;
        rows.push(json!({"Id":entry_id,"NeedsReview":needs_review,"StatementReviewed":statement_reviewed,"Memo":memo,"Date":d,"Payee":p,"PayeeKey":assistant::payee_key(&p),"Category":cat,"Payment":n.checked_neg().ok_or("amount overflow")?.max(0),"Deposit":n.max(0),"Balance":bal,"Kind":k,"Cleared":cleared,"Peer":peer,"PeerName":peer_name,"ReviewLink":review_link,"SplitCategories":split_categories}));
    }
    rules::annotations(c,id,&mut rows)?;
    Ok(json!({"rows":rows,"balance":bal}))
}
fn transfer_effects(
    c: &Connection,
    from: i64,
    to: i64,
    n: i64,
    sent: &str,
    received: &str,
) -> Result<Value> {
    if from == to || n <= 0 {
        return Err("Choose two different accounts and a positive amount.".into());
    }
    let leg = |id: i64, day: &str, delta: i64| -> Result<Value> {
        date(day)?;
        let (name,opening,before):(String,String,i64)=c.query_row("SELECT name,opening_date,opening_cents+(SELECT COALESCE(SUM(cents),0) FROM entries WHERE account_id=a.id) FROM accounts a WHERE id=?1",[id],|r|Ok((r.get(0)?,r.get(1)?,r.get(2)?)))?;
        if day < opening.as_str() {
            return Err("Transfer date precedes account opening.".into());
        }
        Ok(
            json!({"id":id,"name":name,"date":day,"before":before,"delta":delta,"after":before.checked_add(delta).ok_or("Transfer balance overflow")?}),
        )
    };
    Ok(
        json!({"source":leg(from,sent,-n)?,"destination":leg(to,received,n)?,"household_spending":0}),
    )
}
fn post_transfer(c: &Connection, v: &Value) -> Result<(i64, i64)> {
    let a = get_i(&v, "from")?;
    let b = get_i(&v, "to")?;
    let n = cents(get_str(&v, "amount")?)?;
    if a == b || n <= 0 {
        return Err("positive transfer between distinct accounts required".into());
    }
    let d = get_str(&v, "date")?.to_owned();
    transfer_effects(
        c,
        a,
        b,
        n,
        &d,
        v.get("to_date")
            .map(|_| get_str(v, "to_date"))
            .transpose()?
            .unwrap_or(&d),
    )?;
    if v.get("expected_from").is_some() || v.get("expected_to").is_some() {
        let snapshot = accounts(c)?;
        for (account, key, delta) in [(a, "expected_from", -n), (b, "expected_to", n)] {
            let expected = get_i(&v, key)?;
            let actual = snapshot
                .as_array()
                .unwrap()
                .iter()
                .find(|row| row["id"].as_i64() == Some(account))
                .and_then(|row| row["Balance"].as_i64());
            if actual != Some(expected) {
                return Err(
                    "Balances changed. Cancel and reopen the transfer to review them.".into(),
                );
            }
            expected
                .checked_add(delta)
                .ok_or("Transfer balance overflow")?;
        }
    }
    let p = Entry {
        date: d,
        payee: "Account transfer".into(),
        cents: -n,
        category: "Transfer".into(),
        memo: String::new(),
        bank_type: None,
        source_id: None,
        kind: "transfer".into(),
    };
    let id = entry(c, a, &p)?;
    let mut q = p;
    if v.get("to_date").is_some() {
        q.date = get_str(&v, "to_date")?.to_owned();
    }
    q.cents = n;
    let id2 = entry(c, b, &q)?;
    c.execute(
        "UPDATE entries SET transfer_ref=?1 WHERE id=?2",
        params![id2, id],
    )?;
    c.execute(
        "UPDATE entries SET transfer_ref=?1 WHERE id=?2",
        params![id, id2],
    )?;
    Ok((id, id2))
}
fn accounts(c: &Connection) -> Result<Value> {
    let mut q=c.prepare("SELECT a.id,a.name,a.kind,a.opening_cents+COALESCE(SUM(e.cents),0),(SELECT count(*) FROM statement_source_rows r JOIN import_batches b ON b.id=r.batch_id WHERE b.account_id=a.id AND r.entry_id IS NOT NULL AND r.reviewed=0) FROM accounts a LEFT JOIN entries e ON e.account_id=a.id GROUP BY a.id ORDER BY a.id")?;
    let rows=q.query_map([],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"Name":r.get::<_,String>(1)?,"Type":r.get::<_,String>(2)?,"Balance":r.get::<_,i64>(3)?,"ToReview":r.get::<_,i64>(4)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(json!(rows))
}
fn parse_date(s: &str, mdy: bool) -> Result<String> {
    let s = s.trim();
    if s.contains('-') {
        return Ok(date(s)?.to_string());
    }
    let parts: Vec<_> = s.split('/').collect();
    if parts.len() != 3 {
        return Err("invalid date".into());
    }
    let fmt = if parts[0].len() == 4 {
        "%Y/%m/%d"
    } else if parts[2].len() == 4 {
        if mdy { "%m/%d/%Y" } else { "%d/%m/%Y" }
    } else {
        return Err("CSV year must have four digits".into());
    };
    Ok(NaiveDate::parse_from_str(s, fmt)?.to_string())
}
fn csv_header_offset(text: &str) -> Result<(usize, u8)> {
    let mut offset = 0;
    for line in text.split_inclusive('\n').take(32) {
        let h = line
            .trim()
            .trim_start_matches('\u{feff}')
            .to_ascii_lowercase();
        for delimiter in [',', ';'] {
            let cols: Vec<_> = h.split(delimiter).map(|x| x.trim().trim_matches('"')).collect();
            if cols
                .iter()
                .any(|x| ["date", "transaction date", "transactiondate"].contains(x))
                && cols
                    .iter()
                    .any(|x| ["amount", "transaction amount", "value"].contains(x))
            {
                return Ok((offset, delimiter as u8));
            }
        }
        offset += line.len();
    }
    Err("could not find CSV header in first 32 lines".into())
}
fn parse_csv(unit: &str, text: &str) -> Result<Vec<Entry>> {
    regional_csv(unit, text, &regional::Formats::default())
}

fn regional_csv(unit: &str, text: &str, formats: &regional::Formats) -> Result<Vec<Entry>> {
    let (offset, delimiter) = csv_header_offset(text)?;
    let mut rdr = csv::ReaderBuilder::new()
        .trim(csv::Trim::All)
        .delimiter(delimiter)
        .from_reader(text[offset..].as_bytes());
    let h = rdr.headers()?.clone();
    let norm: Vec<_> = h
        .iter()
        .map(|x| x.trim_start_matches('\u{feff}').to_ascii_lowercase())
        .collect();
    let col = |aliases: &[&str]| norm.iter().position(|x| aliases.contains(&x.as_str()));
    let d = col(&["date", "transaction date", "transactiondate"]).ok_or("missing date column")?;
    let p = [
        "payee",
        "description",
        "details",
        "particulars",
        "name",
        "memo",
    ]
    .iter()
    .find_map(|name| col(&[*name]))
    .ok_or("missing description column")?;
    let a =
        col(&["amount", "transaction amount", "value"]).ok_or("missing signed amount column")?;
    let units: Vec<_> = norm.iter().enumerate().filter_map(|(i, h)|
        matches!(h.as_str(), "currency" | "currency code" | "currencycode" | "currency_code" | "ccy" | "account currency").then_some(i)).collect();
    let src = col(&["fitid", "transaction id", "transactionid", "unique id"]);
    let mut out = Vec::new();
    for row in rdr.records() {
        let row = row?;
        let get = |i: usize| row.get(i).unwrap_or("");
        for &i in &units {
            if !get(i).is_empty() { currency::check_statement(unit, get(i))?; }
        }
        out.push(Entry {
            date: parse_date(get(d), formats.dates == "mdy")?,
            payee: if get(p).trim().is_empty() {
                "Unspecified payee".into()
            } else {
                get(p).to_string()
            },
            cents: if formats.numbers == "comma" { cents(&get(a).replace(',', "."))? } else { cents(get(a))? },
            category: "Uncategorised".into(),
            kind: "unreviewed".into(),
            memo: col(&["memo"])
                .filter(|i| *i != p)
                .map(|i| get(i))
                .unwrap_or("")
                .into(),
            bank_type: col(&["transaction type", "type"]).map(|i| get(i).to_owned()),
            source_id: src
                .map(|i| get(i).trim().to_owned())
                .filter(|s| !s.is_empty()),
        });
    }
    Ok(out)
}
fn ofx_tag(block: &str, tag: &str) -> Option<String> {
    let start = format!("<{tag}>");
    let offset = block.find(&start)? + start.len();
    let rest = &block[offset..];
    let end = rest.find(['<', '\r', '\n']).unwrap_or(rest.len());
    let s = rest[..end].trim();
    if s.is_empty() {
        None
    } else {
        Some(
            s.replace("&lt;", "<")
                .replace("&gt;", ">")
                .replace("&quot;", "\"")
                .replace("&apos;", "'")
                .replace("&amp;", "&"),
        )
    }
}
fn parse_ofx(unit: &str, text: &str) -> Result<Vec<Entry>> {
    if text.matches("<STMTRS>").count() + text.matches("<CCSTMTRS>").count() > 1 {
        return Err("multiple OFX accounts in one file require account mapping".into());
    }
    for part in text.to_ascii_uppercase().split("<CURDEF>").skip(1) {
        let declared = part.trim_start().split(['<', '\r', '\n']).next().unwrap_or("");
        currency::check_statement(unit, declared)?;
    }
    let mut out = Vec::new();
    for b in text.split("<STMTTRN>").skip(1) {
        let b = b.split("</STMTTRN>").next().unwrap_or(b);
        let raw = ofx_tag(b, "DTPOSTED").ok_or("missing OFX date")?;
        let d = raw.get(..8).ok_or("invalid OFX date")?;
        let d = NaiveDate::parse_from_str(d, "%Y%m%d")?.to_string();
        let amt = ofx_tag(b, "TRNAMT").ok_or("missing OFX amount")?;
        let p = ofx_tag(b, "NAME")
            .or_else(|| ofx_tag(b, "MEMO"))
            .ok_or("missing OFX payee")?;
        out.push(Entry {
            date: d,
            payee: p,
            cents: cents(&amt)?,
            category: "Uncategorised".into(),
            kind: "unreviewed".into(),
            memo: ofx_tag(b, "MEMO")
                .filter(|m| ofx_tag(b, "NAME").is_some() && !m.is_empty())
                .unwrap_or_default(),
            bank_type: ofx_tag(b, "TRNTYPE"),
            source_id: ofx_tag(b, "FITID"),
        });
    }
    if out.is_empty() {
        return Err("no bank statement transactions found".into());
    }
    Ok(out)
}
fn qif_date_order(text: &str, requested: &str) -> Result<&'static str> {
    if requested == "dmy" {
        return Ok("dmy");
    }
    if requested == "mdy" {
        return Ok("mdy");
    }
    if requested != "auto" {
        return Err("unsupported QIF date order".into());
    }
    let mut dmy = false;
    let mut mdy = false;
    let mut slash = false;
    for l in text
        .lines()
        .filter_map(|x| x.trim_start_matches('\u{feff}').strip_prefix('D'))
    {
        if l.contains('/') {
            let values: Vec<_> = l.trim().split('/').collect();
            if values.len() != 3 {
                return Err("unsupported QIF date".into());
            }
            if values[0].len() == 4 {
                continue;
            }
            slash = true;
            let a: u32 = values[0].parse()?;
            let b: u32 = values[1].parse()?;
            dmy |= a > 12;
            mdy |= b > 12;
        }
    }
    match (dmy, mdy, slash) {
        (true, false, _) => Ok("dmy"),
        (false, true, _) => Ok("mdy"),
        (false, false, false) => Ok("dmy"),
        (false, false, true) => {
            Err("ambiguous QIF dates; choose Day/Month/Year or Month/Day/Year".into())
        }
        _ => Err("mixed QIF date orders".into()),
    }
}
fn qif_date(s: &str, order: &str) -> Result<String> {
    let s = s.trim();
    if s.contains('-') {
        return Ok(date(s)?.to_string());
    }
    let parts: Vec<_> = s.split('/').collect();
    if parts.len() != 3 {
        return Err("invalid QIF date".into());
    }
    if parts[0].len() == 4 {
        return Ok(NaiveDate::parse_from_str(s, "%Y/%m/%d")?.to_string());
    }
    let formats = if order == "mdy" {
        ["%m/%d/%Y", "%m/%d/%y"]
    } else {
        ["%d/%m/%Y", "%d/%m/%y"]
    };
    let format = match parts[2].len() {
        2 => formats[1],
        4 => formats[0],
        _ => return Err("unsupported QIF year format".into()),
    };
    Ok(NaiveDate::parse_from_str(s, format)?.to_string())
}
fn parse_qif(text: &str, requested: &str) -> Result<Vec<Entry>> {
    let order = qif_date_order(text, requested)?;
    // NZ day/month/year or ISO, no guesses about ambiguous US date formats.
    let mut out = Vec::new();
    for block in text.split('^') {
        let mut d = None;
        let mut a = None;
        let mut p = None;
        let mut cat = None;
        let mut memo = "";
        for l in block.lines() {
            let l = l.trim_end();
            if let Some(v) = l.strip_prefix('D') {
                d = Some(v)
            } else if let Some(v) = l.strip_prefix('T') {
                a = Some(v)
            } else if let Some(v) = l.strip_prefix('P') {
                p = Some(v)
            } else if let Some(v) = l.strip_prefix('M') {
                memo = v;
            } else if let Some(v) = l.strip_prefix('L') {
                cat = Some(v)
            } else if l.starts_with('S') || l.starts_with('$') {
                return Err("QIF split transactions require split import support".into());
            }
        }
        if d.is_none() && a.is_none() {
            continue;
        }
        let mut c = cat.unwrap_or("Uncategorised").to_owned();
        if c.starts_with('[') {
            c = "Transfer candidate — review".into()
        }
        out.push(Entry {
            date: qif_date(d.ok_or("missing QIF date")?, order)?,
            payee: p.unwrap_or("Unspecified payee").into(),
            cents: cents(a.ok_or("missing QIF amount")?)?,
            category: c,
            kind: "unreviewed".into(),
            memo: memo.into(),
            bank_type: None,
            source_id: None,
        });
    }
    if out.is_empty() {
        return Err("no QIF transactions".into());
    }
    Ok(out)
}
fn mapped_statement(c: &Connection, format: &str, text: &str, order: &str, mapping: Option<&csv_mapping::Mapping>) -> Result<Vec<Entry>> {
    match (format, mapping) {
        ("csv", Some(map)) => map.parse(currency::code(c)?, text),
        (_, None) => file_statement(c, format, text, order),
        _ => Err("Column mapping applies only to CSV.".into()),
    }
}

fn file_statement(c: &Connection, format: &str, text: &str, order: &str) -> Result<Vec<Entry>> {
    let unit = currency::code(c)?;
    if format == "csv" {
        return regional_csv(unit, text, &regional::Formats::read(c)?);
    }
    parse_statement(unit, format, text, order)
}

fn parse_statement(unit: &str, format: &str, text: &str, order: &str) -> Result<Vec<Entry>> {
    match format {
        "csv" => parse_csv(unit, text),
        "ofx" | "qfx" => parse_ofx(unit, text),
        "qif" => parse_qif(text, order),
        _ => Err("Unsupported statement format.".into()),
    }
}
fn preview(c: &Connection, id: i64, entries: &[Entry]) -> Result<Vec<Preview>> {
    let opening: Option<String> = c
        .query_row("SELECT opening_date FROM accounts WHERE id=?1", [id], |r| {
            r.get(0)
        })
        .optional()?;
    let mut provider_counts=std::collections::HashMap::new();
    for key in entries.iter().filter_map(|e|e.source_id.as_ref()){*provider_counts.entry(key).or_insert(0usize)+=1;}
    let mut seen_without_id = std::collections::HashSet::new();
    let mut out = Vec::new();
    for e in entries {
        let receipt_match = e.kind=="unreviewed" && c.query_row("SELECT EXISTS(SELECT 1 FROM entries p JOIN receipt_postings r ON r.entry_id=p.id WHERE p.account_id=?1 AND p.cents=?2 AND p.date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days'))",params![id,e.cents,e.date],|r|r.get::<_,bool>(0))?;
        let status = if let Some(s) = &e.source_id {
            let mut q = c.prepare(
                "SELECT e.date,coalesce(json_extract(r.original,'$.payee'),e.payee),e.cents FROM entries e LEFT JOIN statement_source_rows r ON r.entry_id=e.id WHERE e.account_id=?1 AND e.source_id=?2",
            )?;
            let hit = q
                .query_map(params![id, s], |r| {
                    Ok((
                        r.get::<_, String>(0)?,
                        r.get::<_, String>(1)?,
                        r.get::<_, i64>(2)?,
                    ))
                })?
                .next()
                .transpose()?;
            if let Some((d, p, n)) = hit {
                if d == e.date && p == e.payee && n == e.cents {
                    "duplicate"
                } else {
                    "conflicting ID"
                }
            } else if provider_counts[s]>1 {
                "repeated ID in file" } else if c.query_row("SELECT EXISTS(SELECT 1 FROM entries WHERE account_id=?1 AND date=?2 AND cents=?3 AND payee=?4)",params![id,e.date,e.cents,e.payee],|r|r.get::<_,bool>(0))? { "possible_duplicate" } else { "new"
            }
        } else {
            let exists:bool=c.query_row("SELECT EXISTS(SELECT 1 FROM entries WHERE account_id=?1 AND date=?2 AND cents=?3 AND payee=?4)",params![id,e.date,e.cents,e.payee],|r|r.get(0))?;
            if exists || !seen_without_id.insert((e.date.clone(), e.payee.clone(), e.cents)) {
                "possible_duplicate"
            } else {
                "new"
            }
        };
        out.push(Preview {
            advice: None,
            comparison: None,
            proposal: None,
            suggestion: None,
            entry: e.clone(),
            status: if e.kind == "unreviewed" && opening.as_ref().is_some_and(|d| e.date < *d) {
                "before account opening"
            } else if receipt_match && status == "new" {
                "possible_duplicate"
            } else {
                status
            }
            .into(),
        });
    }
    merchant::propose(c, id, &mut out)?;
    Ok(out)
}
fn forecast(
    opening: i64,
    start: &str,
    end: &str,
    events: &[Event],
    overlay: &[Event],
) -> Result<Vec<Day>> {
    daily::project(opening,start,end,events,overlay)
}
mod daily;
fn plan(c: &Connection, id: i64) -> Result<Vec<Event>> {
    let mut q =
        c.prepare("SELECT date,name,cents FROM planned WHERE account_id=?1 ORDER BY date,id")?;
    let rows = q
        .query_map([id], |r| {
            Ok(Event {
                date: r.get(0)?,
                name: r.get(1)?,
                cents: r.get(2)?,
            })
        })?
        .collect::<rusqlite::Result<Vec<_>>>()?;
    Ok(rows)
}
fn demo(c: &mut Connection) -> Result<Value> {
    let count: i64 = c.query_row("SELECT COUNT(*) FROM accounts", [], |r| r.get(0))?;
    if count != 0 {
        return Err("demo only seeds an empty money file".into());
    }
    let tx = c.transaction()?;
    let id = account(&tx, "Everyday account", "Everyday", "2027-01-01", 200000)?;
    account(&tx, "Savings", "Savings", "2027-01-01", 500000)?;
    account(&tx, "Visa", "Credit card", "2027-01-01", -100000)?;
    for (d, n, a) in [
        ("2027-01-02", "Holiday booking", -100000),
        ("2027-01-05", "Visa payment", -30000),
        ("2027-01-10", "Savings transfer", -40000),
        ("2027-01-18", "Salary", 300000),
        ("2027-01-25", "School fees", -95000),
    ] {
        tx.execute(
            "INSERT INTO planned(account_id,date,name,cents) VALUES(?1,?2,?3,?4)",
            params![id, d, n, a],
        )?;
    }
    tx.commit()?;
    Ok(json!({"id":id}))
}
fn get_str<'a>(v: &'a Value, key: &str) -> Result<&'a str> {
    v[key]
        .as_str()
        .ok_or_else(|| format!("missing {key}").into())
}
fn get_i(v: &Value, key: &str) -> Result<i64> {
    v[key]
        .as_i64()
        .ok_or_else(|| format!("missing {key}").into())
}
fn set_posting_category(tx:&Connection,id:i64,entry:i64,category:&str)->Result<()> {
    if tx.execute("UPDATE entries SET category=?1,kind='classified' WHERE account_id=?2 AND id=?3 AND kind!='transfer' AND id NOT IN (SELECT entry_id FROM entry_splits)",params![category,id,entry])?!=1{return Err("Selection includes an unavailable or transfer posting.".into());}
    Ok(())
}
fn dispatch(c: &mut Connection, v: Value) -> Result<Value> {
    let command = get_str(&v, "command")?;
    match command {
        "preview_undo_import" | "undo_import" => import_undo::command(c,&v),
        "file_currency" => Ok(json!(currency::code(c)?)),
        "regional_settings" => Ok(json!(regional::Formats::read(c)?)),
        "save_regional_settings" => {
            let formats: regional::Formats = serde_json::from_value(v["formats"].clone())?;
            let tx = c.transaction()?;
            formats.store(&tx)?;
            tx.commit()?;
            Ok(json!(formats))
        },
        "correct_manual" => ledger_review::correct(c,&v),
        "next_payday" => payday::next_payday(c, get_str(&v,"cut")?),
        "income_outlook" => cashflow::pay::outlook(c,get_i(&v,"id")?,date(get_str(&v,"cut")?)?,v["scenario_id"].as_i64().unwrap_or(0)),
        "categories" | "change_category" => categories::command(c, &v),
        "activity_report" => categories::activity_report(c, &v),
        "cash_options" | "cash_project" | "cash_assumptions" | "cash_capture" | "cash_variance"
        | "programme_options" | "programme_preview" | "programme_solve" | "programme_save"
        | "programme_load" | "programme_pin" => cashflow::command(c, &v),
        "worth_history" => worth_history::report(c, &v),
        "scenarios" | "save_scenario" | "delete_scenario" | "scenario_events" => {
            scenario::command(c, &v)
        }
        "statement_history" | "statement_period" | "statement_items" | "finish_statement"
        | "undo_statement" => reconcile::command(c, &v),
        "setup_account" => setup::create(c, &v),
        "bills" | "save_bill" | "remove_bill" => bills::command(c, &v),
        "save_budget" | "monthly_report" => report::command(c, &v),
        "budget_workspace" => {
            let tx = c.transaction()?;
            budget::household_plan(
                &tx,
                1,
                get_i(&v, "id")?,
                get_str(&v, "month")?,
                get_str(&v, "as_of")?,
                get_i(&v, "scenario_id")?,
                get_i(&v, "buffer")?,
                v.get("plan_id")
                    .map(|_| get_i(&v, "plan_id"))
                    .transpose()?
                    .unwrap_or(0),
            )
        }
        "budget_view" => budget::saved_view(c),
        "remember_budget" => budget::remember(c, &v),
        "transfer_candidates" | "link_transfer" | "unlink_transfer" => {
            transfer_review::command(c, &v)
        }
        "bill_occurrences" | "bill_matches" | "match_bill" | "skip_bill" | "undo_bill_review" => {
            bill_review::command(c, &v)
        }
        "carry_targets" => report::carry(c, get_str(&v, "month")?),
        "read_split" | "save_split" | "clear_split" => splits::command(c, &v),
        "payee_rules" | "save_payee_rule" | "remove_payee_rule" => payees::command(c, &v),
        "loan_candidates" | "link_loan" | "loan_detail" | "undo_loan" => loans::command(c, &v),
        "accounts" => {
            let tx = c.transaction()?;
            let mut rows = accounts(&tx)?;
            institutions::annotate(&tx, &mut rows)?;
            tx.commit()?;
            Ok(rows)
        }
        "spending_summary" => {
            let start = get_str(&v, "start")?;
            let end = get_str(&v, "end")?;
            date(start)?;
            date(end)?;
            let mut q=c.prepare("SELECT category, -SUM(cents) FROM budget_postings WHERE kind IN ('manual','classified','receipt') AND cents<0 AND date BETWEEN ?1 AND ?2 GROUP BY category ORDER BY -SUM(cents) DESC")?;
            let categories = q
                .query_map(params![start, end], |r| {
                    Ok(json!({"category":r.get::<_,String>(0)?,"cents":r.get::<_,i64>(1)?}))
                })?
                .collect::<rusqlite::Result<Vec<_>>>()?;
            let unclassified:i64=c.query_row("SELECT COALESCE(-SUM(cents),0) FROM budget_postings WHERE kind='unreviewed' AND cents<0 AND date BETWEEN ?1 AND ?2",params![start,end],|r|r.get(0))?;
            Ok(json!({"categories":categories,"unreviewed_outflow":unclassified}))
        }
        "demo" => demo(c),
        "sample_household" => sample::create(c),
        "new_account" => setup::quick(c, &v),
        "register" if v.get("with_revision").and_then(Value::as_bool)==Some(true) => {
            let id = get_i(&v, "id")?;
            // Read a consistent version for an optional later correction.
            let tx = c.unchecked_transaction()?;
            let mut result = register(&tx, id)?;
            result["revision"] = json!(assistant::revision(&tx, id)?);
            tx.commit()?;
            Ok(result)
        }
        "register" => register(c, get_i(&v, "id")?),
        "categorize_selected" => {
            let id = get_i(&v, "id")?;
            let category = get_str(&v, "category")?.trim();
            let entries: Vec<i64> = serde_json::from_value(v["entry_ids"].clone())?;
            if entries.is_empty()
                || category.is_empty()
                || transfer_review::transfer_label(category)
            {
                return Err("Select ordinary postings and a spending or income category.".into());
            }
            let tx = c.transaction()?;
            for entry in entries {
                if v["remember"] == true {
                    let name: String = tx.query_row(
                        "SELECT payee FROM entries WHERE id=?1 AND account_id=?2",
                        params![entry, id],
                        |r| r.get(0),
                    )?;
                    payees::save(&tx, id, &name, category)?;
                }
                set_posting_category(&tx,id,entry,category)?;
            }
            tx.commit()?;
            Ok(json!({"ok":true}))
        }
        "categorize" => {
            let category = get_str(&v, "category")?.trim();
            if category.is_empty() || transfer_review::transfer_label(category) {
                return Err("choose a non-transfer category".into());
            }
            let count=c.execute("UPDATE entries SET category=?1,kind='classified' WHERE id=?2 AND account_id=?3 AND kind != 'transfer' AND id NOT IN (SELECT entry_id FROM entry_splits)",params![category,get_i(&v,"entry_id")?,get_i(&v,"id")?])?;
            if count != 1 {
                return Err("transaction cannot be categorised".into());
            }
            Ok(json!({"ok":true}))
        }
        "schedules" | "save_schedule" | "remove_schedule" => schedule::command(c, &v),
        "planned_events" => Ok(json!(plan(c, get_i(&v, "id")?)?)),
        "add_entry" => {
            let e = Entry {
                date: get_str(&v, "date")?.into(),
                payee: get_str(&v, "payee")?.into(),
                cents: cents(get_str(&v, "amount")?)?,
                category: get_str(&v, "category")?.into(),
                kind: "manual".into(),
                memo: v["memo"].as_str().unwrap_or("").into(),
                bank_type: None,
                source_id: None,
            };
            Ok(json!({"id":entry(c,get_i(&v,"id")?,&e)?}))
        }
        "set_credit_limit" => position::set_limit(c, &v),
        "transfer" => {
            let tx = c.transaction()?;
            let (id, peer) = post_transfer(&tx, &v)?;
            tx.commit()?;
            Ok(json!({"id":id,"peer":peer}))
        }
        "preview" | "statement_preview" => {
            let snapshot = c.unchecked_transaction()?;
            let c = &snapshot;
            let text = get_str(&v, "text")?;
            let mapping: Option<csv_mapping::Mapping> = serde_json::from_value(v["csv_mapping"].clone())?;
            let es = mapped_statement(
                c,
                get_str(&v, "format")?,
                text,
                v["date_order"].as_str().unwrap_or("auto"),
                mapping.as_ref(),
            )?;
            let rows = import_review::rows(c, get_i(&v, "id")?, &es)?;
            if command == "preview" {
                return Ok(json!(rows));
            }
            let net = es.iter().try_fold(0i64, |a, e| {
                a.checked_add(e.cents).ok_or("statement total overflow")
            })?;
            let closing = inbox::Source::new("", get_str(&v, "format")?, text)?.bank_cents;
            let inferred = closing
                .map(|n| n.checked_sub(net).ok_or("balance overflow"))
                .transpose()?;
            Ok(
                json!({"revision":assistant::revision(c,get_i(&v,"id")?)?,"category_review":merchant::summary(&rows)?,"rows":rows,"net":net,"closing":closing,"inferred_opening":inferred,"date_order":if get_str(&v,"format")?=="qif"{Some(qif_date_order(text,v["date_order"].as_str().unwrap_or("auto"))?)}else{None}}),
            )
        }
        "commit" => {
            let es: Vec<Entry> = serde_json::from_value(v["entries"].clone())?;
            let id = get_i(&v, "id")?;
            let tx = c.transaction()?;
            if bank::mapped(&tx, id)? {
                return Err("Use the mapped account import preview.".into());
            }
            let p = import_review::rows(&tx, id, &es)?;
            let categories: Vec<Option<String>> = match v.get("reviewed_categories") {
                Some(val) => serde_json::from_value(val.clone())?,
                None => vec![None; p.len()],
            };
            if categories.len() != p.len() {
                return Err("Category selection does not match imported rows.".into());
            }
            let mut count = 0;
            for (x, cat) in p.into_iter().zip(categories) {
                if x.entry.kind != "unreviewed" {
                    return Err("invalid import entry type".into());
                }
                if x.status != "new" {
                    return Err(format!("entry requires review: {}", x.status).into());
                }
                entry(&tx, id, &payees::reviewed(&x.entry, cat.as_deref())?)?;
                count += 1;
            }
            payday::record_import(&tx, id, es.iter().map(|e| e.date.as_str()))?;
            tx.commit()?;
            Ok(json!({"imported":count}))
        }
        "add_plan" => {
            let d = get_str(&v, "date")?;
            date(d)?;
            c.execute(
                "INSERT INTO planned(account_id,date,name,cents) VALUES(?1,?2,?3,?4)",
                params![
                    get_i(&v, "id")?,
                    d,
                    get_str(&v, "name")?,
                    cents(get_str(&v, "amount")?)?
                ],
            )?;
            Ok(json!({"ok":true}))
        }
        "forecast" => manual_forecast(c, &v),
        _ => Err("unknown command".into()),
    }
}
fn manual_forecast(c: &Connection, v: &Value) -> Result<Value> {
    let id = get_i(v, "id")?;
    let start = get_str(v, "start")?;
    let end = get_str(v, "end")?;
    let from=date(start)?;
    let cut=from.pred_opt().ok_or("Invalid start")?;
    let variant=v["scenario_id"].as_i64().unwrap_or(0);
    let base=cashflow::pay::dated(c,id,cut,from,date(end)?,0,None)?;
    let active=cashflow::pay::dated(c,id,cut,from,date(end)?,variant,None)?;
    let e:Vec<_>=base.items.into_iter().map(|i|i.event).collect();
    let adjusted:Vec<_>=active.items.into_iter().map(|i|i.event).collect();
    let overlay:Vec<Event>=if variant==0 {
        serde_json::from_value(v.get("overlay").cloned().unwrap_or_else(|| json!([])))?
    }else{
        active.overlay.into_iter().map(|(_,i)|i.event).collect()
    };
    for x in e.iter().chain(&overlay) {
        date(&x.date)?;
    }
    let b = get_i(v, "opening")?;

    Ok(
        json!({"income":active.income,"baseline":forecast(b,start,end,&e,&[])?, "scenario":forecast(b,start,end,&adjusted,&overlay)?}),
    )
}
mod session;
fn main() {
    let mut args=std::env::args().skip(1);
    let first=args.next();
    let desktop=first.as_deref()==Some("--desktop-session");
    if desktop || (first.as_deref()==Some("--assistant") && args.next().as_deref()==Some("--session")){
        let Some(path)=args.next() else{return};
        if args.next().is_none(){let _=session::serve(path,desktop,io::stdin().lock(),io::stdout().lock());}
        return;
    }
    // Whole-file grants stay separate from account actions. Both spellings
    // share the same path validation, review, approval and no-overwrite rules.
    let agent_snapshot = std::env::args_os().nth(1).as_deref() == Some("--assistant".as_ref())
        && std::env::args_os().nth(2).as_deref() == Some("--snapshot".as_ref());
    if agent_snapshot || std::env::args_os().nth(1).as_deref() == Some("--snapshot".as_ref()) {
        #[cfg(windows)]
        let result = snapshot::run(if agent_snapshot { 3 } else { 2 });
        #[cfg(not(windows))]
        let result: Result<Value> = Err("Snapshots require Windows.".into());
        match result {
            Ok(data) => println!("{}", json!({"version":1,"ok":true,"data":data})),
            Err(error) => println!("{}", json!({"version":1,"ok":false,"error":error.to_string()})),
        }
        return;
    }
    if std::env::args().nth(1).as_deref() == Some("--pilot") {
        match pilot::run(std::env::args().skip(2), io::stdin().lock()) {
            Ok(answer) => println!("{}", json!({"version":1,"ok":true,"data":answer})),
            Err(error) => {
                println!(
                    "{}",
                    json!({"version":1,"ok":false,"error":error.to_string()})
                );
                std::process::exit(1);
            }
        }
        return;
    }
    if std::env::args().nth(1).as_deref() == Some("--assistant") {
        match assistant::run(std::env::args().nth(2)) {
            Ok(data) => println!("{}", json!({"version":1,"ok":true,"data":data})),
            Err(error) => println!(
                "{}",
                json!({"version":1,"ok":false,"error":error.to_string()})
            ),
        }
        return;
    }
    let r = (|| -> Result<Value> {
        let path = std::env::args().nth(1).ok_or("database path required")?;
        let mut s = String::new();
        io::stdin().read_to_string(&mut s)?;
        if path == "--card-paydown" {
            return Ok(serde_json::to_value(card_paydown::calculate(serde_json::from_str(&s)?)?)?);
        }
        if path == "--loan-projection" {
            return Ok(serde_json::to_value(fixed_loan::calculate(
                serde_json::from_str(&s)?,
            )?)?);
        }
        let mut c = db(&path)?;
        dispatch(&mut c, serde_json::from_str(&s)?)
    })();
    match r {
        Ok(v) => println!("{}", json!({"ok":true,"data":v})),
        Err(e) => println!("{}", json!({"ok":false,"error":e.to_string()})),
    }
}
#[cfg(test)]
mod tests;
