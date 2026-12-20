//! A security is an effective-dated relationship, never another balance.
//! All updates run inside the normal assistant transaction, including lender
//! evidence and the existing allocation operation.
use crate::{
    Entry, Result, account, assistant, cents, date, entry, loans, position, property, valuation,
};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};

#[derive(Serialize, Deserialize, PartialEq, Debug, Clone)]
#[serde(tag = "operation", rename_all = "snake_case", deny_unknown_fields)]
pub enum Change {
    OpenInvestment {
        name: String,
        value: valuation::Input,
    },
    Open {
        name: String,
        kind: String,
        day: String,
        amount: Option<String>,
        source: String,
    },
    Secure {
        loan: i64,
        asset: Option<i64>,
        day: String,
    },
    Evidence(property::Observation),
    Value {
        asset: i64,
        day: String,
        amount: Option<String>,
        source: String,
    },
    Repayment(Payment),
}
#[derive(Serialize, Deserialize, PartialEq, Debug, Clone)]
#[serde(deny_unknown_fields)]
pub struct Payment {
    account: i64,
    entry_id: i64,
    interest_id: Option<i64>,
    principal: String,
    interest: String,
    category: String,
    credit: Credit,
}
#[derive(Serialize, Deserialize, PartialEq, Debug, Clone)]
#[serde(tag = "mode", rename_all = "snake_case", deny_unknown_fields)]
enum Credit {
    Posted {
        principal_id: i64,
    },
    Statement {
        loan: i64,
        day: String,
        closing: String,
        source: String,
    },
}
#[derive(Serialize, Deserialize, PartialEq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Review {
    change: Change,
    revision: i64,
    effect: Value,
}

fn label(s: &str) -> Result<()> {
    if s.trim().is_empty() || s.chars().count() > 80 || s.chars().any(char::is_control) {
        return Err("Give a name and source of 1–80 characters.".into());
    }
    Ok(())
}
fn register(c: &Connection, id: i64, day: &str, debt: bool) -> Result<String> {
    date(day)?;
    let (name, kind, opened): (String, String, String) = c.query_row(
        "SELECT name,kind,opening_date FROM accounts WHERE id=?1",
        [id],
        |r| Ok((r.get(0)?, r.get(1)?, r.get(2)?)),
    )?;
    if day < opened.as_str()
        || !(if debt {
            matches!(kind.as_str(), "Loan" | "Mortgage")
        } else {
            kind == "Property"
        })
    {
        return Err("Select a valid register and a date on or after opening.".into());
    }
    Ok(name)
}
pub fn asset(c: &Connection, id: i64, day: &str) -> Result<String> {
    register(c, id, day, false)
}

fn security(c: &Connection, loan: i64, day: &str) -> Result<Value> {
    if !c.table_exists(None, "asset_security")? {
        return Ok(Value::Null);
    }
    Ok(c.query_row("SELECT s.asset,s.day,a.name FROM asset_security s LEFT JOIN accounts a ON a.id=s.asset WHERE s.loan=?1 AND s.day<=?2 ORDER BY s.day DESC,s.id DESC LIMIT 1",params![loan,day],
        |r|Ok(json!({"asset":r.get::<_,Option<i64>>(0)?,"day":r.get::<_,String>(1)?,"name":r.get::<_,Option<String>>(2)?}))).optional()?.unwrap_or(Value::Null))
}

pub fn book(c: &Connection, through: &str) -> Result<Value> {
    let mut b = position::balances(c, through)?;
    let opened = c.table_exists(None, "asset_origin")?;
    let mut loans = vec![];
    let mut assets = vec![];
    for row in b["balances"].as_array().ok_or("Missing balances")? {
        let mut line = row.clone();
        let id = row["id"].as_i64().ok_or("Missing register")?;
        if opened {
            line["origin"] = json!(
                c.query_row(
                    "SELECT source FROM asset_origin WHERE account=?1",
                    [id],
                    |r| r.get::<_, String>(0)
                )
                .optional()?
            );
        }
        match row["kind"].as_str() {
            Some("Mortgage" | "Loan" | "Revolving credit" | "Credit card") => {
                line["security"] = security(c, id, through)?;
                loans.push(line)
            }
            Some("Property") => {
                line["indicators"] = property::read(c, id, through)?;
                line["history"] = json!(valuation::history(c, id, through.into())?);
                assets.push(line)
            }
            _ => {}
        }
    }
    for a in &mut assets {
        let mut owing = 0i64;
        let mut flags = vec![];
        for loan in loans.iter().filter(|l| l["security"]["asset"] == a["id"]) {
            let n = loan["worth_cents"].as_i64().ok_or("Missing liability")?;
            owing = owing.checked_sub(n.min(0)).ok_or("Liability overflow")?;
            let e = &loan["worth_evidence"];
            if !matches!(
                e["status"].as_str(),
                Some("reconciled_through_cutoff" | "dated")
            ) || e["mismatch"] == true
                || n > 0
            {
                flags.push(json!({"loan":loan["id"],"evidence":e,"credit_balance":n>0}));
            }
        }
        let equity = a["worth_cents"]
            .as_i64()
            .map(|n| n.checked_sub(owing).ok_or("Equity overflow"))
            .transpose()?;
        a["secured"] = json!(owing);
        a["equity"] = json!(equity);
        a["debt_warnings"] = json!(flags);
    }
    b["assets"] = json!(assets);
    b["liabilities"] = json!(loans);
    b.as_object_mut().unwrap().remove("balances");
    Ok(b)
}

fn payment(c: &Connection, p: &Payment, write: bool) -> Result<Value> {
    label(&p.category)?;
    if p.category.trim().eq_ignore_ascii_case("Transfer") {
        return Err("Use an expense category for interest.".into());
    }
    let mut args = json!({"command":"loan_candidates","id":p.account,"entry_id":p.entry_id,
        "interest_id":p.interest_id,"principal":p.principal,"interest":p.interest,"category":p.category});
    if p.interest_id.is_some_and(|id| id <= 0) {
        return Err("Use a posted interest ID or omit it.".into());
    }
    let matches = loans::apply(c, &args)?;
    let principal = cents(&p.principal)?;
    let cash_day: String =
        c.query_row("SELECT date FROM entries WHERE id=?1", [p.entry_id], |r| {
            r.get(0)
        })?;
    let mut effect = json!({"revision":assistant::revision(c,p.account)?,"cash_day":cash_day,
        "principal":principal,"interest":cents(&p.interest)?,"cash_change":0});
    let (loan, credit) = match &p.credit {
        Credit::Posted { principal_id } => {
            let m = matches
                .as_array()
                .unwrap()
                .iter()
                .find(|m| m["id"] == *principal_id)
                .ok_or("Select a matching unallocated principal credit.")?;
            let id: i64 = c.query_row(
                "SELECT account_id FROM entries WHERE id=?1",
                [principal_id],
                |r| r.get(0),
            )?;
            effect["posted"] = m.clone();
            (id, *principal_id)
        }
        Credit::Statement {
            loan,
            day,
            closing,
            source,
        } => {
            label(source)?;
            let name = register(c, *loan, day, true)?;
            if c.query_row(
                "SELECT EXISTS(SELECT 1 FROM statements WHERE account_id=?1 AND end>=?2)",
                params![loan, day],
                |r| r.get::<_, bool>(0),
            )? {
                return Err("This would change an already reconciled liability period.".into());
            }
            if (date(day)? - date(&cash_day)?).num_days().abs() > 31 {
                return Err("Credit must be within 31 days of the withdrawal.".into());
            }
            // Include locked, split and already allocated candidates in the duplicate guard.
            if c.query_row("SELECT EXISTS(SELECT 1 FROM entries WHERE account_id=?1 AND cents=?2 AND date BETWEEN date(?3,'-31 days') AND date(?3,'+31 days'))",params![loan,principal,cash_day],|r|r.get::<_,bool>(0))?{
                return Err("A lender credit for this amount already exists. Review it in the register.".into())
            }
            let prior:i64=c.query_row("SELECT opening_cents+COALESCE((SELECT SUM(cents) FROM entries WHERE account_id=?1 AND date<=?2),0) FROM accounts WHERE id=?1",params![loan,day],|r|r.get(0))?;
            let balance = cents(closing)?;
            if balance < 0 || prior.checked_add(principal) != Some(-balance) {
                return Err("Principal does not tie to the lender's closing balance. Check the opening and earlier entries.".into());
            }
            effect["statement"] = json!({"name":name,"before":prior,"after":-balance,"day":day});
            let id = if write {
                entry(
                    c,
                    *loan,
                    &Entry {
                        date: day.clone(),
                        payee: "Lender principal credit".into(),
                        category: "Uncategorised".into(),
                        kind: "unreviewed".into(),
                        source_id: None,
                        bank_type: None,
                        memo: source.clone(),
                        cents: principal,
                    },
                )?
            } else {
                0
            };
            (*loan, id)
        }
    };
    effect["loan"] = json!(loan);
    effect["lender_revision"] = json!(assistant::revision(c, loan)?);
    if write {
        args["command"] = json!("link_loan");
        args["principal_id"] = json!(credit);
        loans::apply(c, &args)?;
        effect["principal_id"] = json!(credit);
    }
    Ok(effect)
}

fn snapshot(
    c: &Connection,
    asset: i64,
    day: &str,
    amount: &str,
    source: &str,
) -> Result<valuation::Review> {
    valuation::preview(
        c,
        asset,
        serde_json::from_value(json!({"as_of":day,"source":source,"total":amount}))?,
    )
}
fn new_name(c: &Connection, name: &str) -> Result<()> {
    label(name)?;
    if c.query_row(
        "SELECT EXISTS(SELECT 1 FROM accounts WHERE trim(name)=?1 COLLATE NOCASE)",
        [name.trim()],
        |r| r.get::<_, bool>(0),
    )? {
        return Err("This register already exists. Link it instead.".into());
    }
    Ok(())
}

pub fn preview(c: &Connection, change: Change) -> Result<Review> {
    let revision = if c.table_exists(None, "asset_reviews")? {
        c.query_row("SELECT COALESCE(MAX(id),0) FROM asset_reviews", [], |r| {
            r.get(0)
        })?
    } else {
        0
    };
    let effect = match &change {
        Change::OpenInvestment { name, value } => {
            new_name(c, name)?;
            date(&value.as_of)?;
            let (total, wallet) = valuation::amounts("Investment", value)?;
            json!({
                "name":name.trim(),"kind":"Investment","opening":0,"currency":crate::currency::code(c)?,
                "day":value.as_of,"source":value.source.trim(),"total_cents":total,
                "wallet_elsewhere_cents":wallet,"value_cents":total-wallet
            })
        }
        Change::Open {
            name,
            kind,
            day,
            amount,
            source,
        } => {
            date(day)?;
            new_name(c, name)?;
            label(source)?;
            if !matches!(kind.as_str(), "Property" | "Loan" | "Mortgage") {
                return Err("Choose Property, Mortgage or Loan.".into());
            }
            let n = amount.as_deref().map(cents).transpose()?;
            if n.is_some_and(|a| a < 0) || (n.is_none() && kind != "Property") {
                return Err(
                    "Enter the documented amount owing as a positive amount or an explicit zero."
                        .into(),
                );
            }
            let signed = n.map(|x| if kind == "Property" { x } else { -x });
            json!({"opening":signed,"name":name.trim(),"kind":kind,"day":day,"source":source})
        }
        Change::Secure {
            loan,
            asset: id,
            day,
        } => {
            let name = register(c, *loan, day, true)?;
            let security = id.map(|i| asset(c, i, day)).transpose()?;
            let previous = security_for_change(c, *loan, day, *id)?;
            json!({"loan":name,"secured_by":security,"previous":previous,"day":day})
        }
        Change::Evidence(o) => property::check(c, o)?,
        Change::Value {
            asset: id,
            day,
            amount,
            source,
        } => {
            asset(c, *id, day)?;
            let indicators = property::read(c, *id, day)?;
            let (value, origin) = if let Some(n) = amount {
                (n.clone(), source.clone())
            } else {
                let n=indicators["median"].as_i64().ok_or("Two independent current estimates are needed. Or enter a documented manual value.")?;
                (
                    format!("{}.{:02}", n / 100, n % 100),
                    if indicators["sources"] == 2 {
                        "Two-model midpoint".into()
                    } else {
                        format!("Median of {} models", indicators["sources"])
                    },
                )
            };
            let refs = indicators["evidence"]
                .as_array()
                .unwrap()
                .iter()
                .filter(|v| amount.is_none() && v["use"] == "Included")
                .map(|v| v["id"].clone())
                .collect::<Vec<_>>();
            json!({"snapshot":snapshot(c,*id,day,&value,&origin)?,"included":refs,"spread":indicators["spread"],"divergent":indicators["divergent"]})
        }
        Change::Repayment(p) => payment(c, p, false)?,
    };
    Ok(Review {
        change,
        revision,
        effect,
    })
}
fn security_for_change(c: &Connection, loan: i64, day: &str, id: Option<i64>) -> Result<Value> {
    let old = security(c, loan, day)?;
    if old["asset"].as_i64() == id {
        return Err("This is already the effective link on that date.".into());
    }
    Ok(old)
}

pub fn save(c: &Connection, r: Review, approve: bool) -> Result<Value> {
    if !approve {
        return Err("Review and explicitly approve the change.".into());
    }
    let receipt = serde_json::to_string(&r)?;
    if c.table_exists(None, "asset_reviews")? {
        if let Some(prior) = c
            .query_row(
                "SELECT result FROM asset_reviews WHERE receipt=?1",
                [&receipt],
                |r| r.get::<_, String>(0),
            )
            .optional()?
        {
            let mut result: Value = serde_json::from_str(&prior)?;
            result["replayed"] = json!(true);
            return Ok(result);
        }
    }
    if preview(c, r.change.clone())? != r {
        return Err("The reviewed details have changed. Preview again.".into());
    }
    let mut result = match &r.change {
        Change::OpenInvestment { name, value } => {
            let id = account(c, name.trim(), "Investment", &value.as_of, 0)?;
            let initial = valuation::preview(c, id, value.clone())?;
            let value_id = valuation::save(c, id, initial, true)?;
            json!({"account":id,"value_id":value_id})
        }
        Change::Open {
            name,
            kind,
            day,
            source,
            amount,
        } => {
            let id = account(
                c,
                name.trim(),
                kind,
                day,
                r.effect["opening"].as_i64().unwrap_or(0),
            )?;
            c.execute_batch("CREATE TABLE IF NOT EXISTS asset_origin(account INTEGER PRIMARY KEY REFERENCES accounts(id),source TEXT NOT NULL);")?;
            c.execute(
                "INSERT INTO asset_origin VALUES(?1,?2)",
                params![id, source],
            )?;
            if kind == "Property" {
                if let Some(n) = amount {
                    valuation::save(c, id, snapshot(c, id, day, n, source)?, true)?;
                }
            }
            json!({"account":id})
        }
        Change::Secure { loan, asset, day } => {
            c.execute_batch("CREATE TABLE IF NOT EXISTS asset_security(id INTEGER PRIMARY KEY AUTOINCREMENT,loan INTEGER NOT NULL REFERENCES accounts(id),asset INTEGER REFERENCES accounts(id),day TEXT NOT NULL);CREATE INDEX IF NOT EXISTS security_date ON asset_security(loan,day,id);")?;
            c.execute(
                "INSERT INTO asset_security(loan,asset,day) VALUES(?1,?2,?3)",
                params![loan, asset, day],
            )?;
            json!({"loan":loan,"asset":asset})
        }
        Change::Evidence(o) => {
            property::insert(c, o.asset, &r.effect)?;
            json!({"evidence_id":c.last_insert_rowid()})
        }
        Change::Value { asset, .. } => {
            let review = serde_json::from_value(r.effect["snapshot"].clone())?;
            json!({"value_id":valuation::save(c,*asset,review,true)?})
        }
        Change::Repayment(p) => payment(c, p, true)?,
    };
    c.execute_batch("CREATE TABLE IF NOT EXISTS asset_reviews(id INTEGER PRIMARY KEY AUTOINCREMENT, receipt TEXT UNIQUE NOT NULL,result TEXT NOT NULL,saved_utc TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP);")?;
    c.execute(
        "INSERT INTO asset_reviews(receipt,result) VALUES(?1,?2)",
        params![receipt, result.to_string()],
    )?;
    result["replayed"] = json!(false);
    Ok(result)
}
