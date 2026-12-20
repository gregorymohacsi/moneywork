//! Local category proposals. No changes to posting identity, selection or overlap decisions.
use crate::{Entry, Preview, Result, payees};
use rusqlite::Connection;
use serde::{Deserialize, Serialize};
use std::collections::{BTreeMap, BTreeSet};

#[derive(Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
enum Source {
    Saved,
    History,
    Merchant,
    Statement,
    Transfer,
    Cash,
    Processor,
    Unknown,
    Credit,
}
#[derive(Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct Proposal {
    source: Source,
    // Absent for rows that cannot safely be combined or remembered.
    key: Option<String>,
    pub(crate) merchant: Option<String>,
}
pub(crate) fn words(text: &str) -> String {
    text.to_lowercase()
        .replace('é', "e")
        .split(|c: char| !c.is_alphanumeric())
        .filter(|x| !x.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}
fn starts(s: &str, p: &str) -> bool {
    s == p || s.strip_prefix(p).is_some_and(|tail| tail.starts_with(' '))
}
fn brand(name: &str) -> Option<(&'static str, &'static str)> {
    const FOOD: &str = "Household / Groceries";
    const FUEL: &str = "Transport / Fuel";
    const CAFE: &str = "Dining / Cafes and restaurants";
    let n = [
        "eftpos purchase ",
        "visa purchase ",
        "eftpos ",
        "pos ",
        "visa debit ",
        "visa ",
        "debit card ",
    ]
    .into_iter()
    .find_map(|p| name.strip_prefix(p))
    .unwrap_or(name);
    let brands = [
        ("new world", "New World", FOOD),
        ("dermalogica", "Dermalogica", "Personal Care / Skin care"),
        ("sp dermalogica", "Dermalogica", "Personal Care / Skin care"),
        ("pak n save", "PAK’nSAVE", FOOD),
        ("paknsave", "PAK’nSAVE", FOOD),
        ("woolworths", "Woolworths", FOOD),
        ("countdown", "Countdown", FOOD),
        ("four square", "Four Square", FOOD),
        ("freshchoice", "FreshChoice", FOOD),
        ("fresh choice", "FreshChoice", FOOD),
        ("bp", "BP", FUEL),
        ("mobil", "Mobil", FUEL),
        ("caltex", "Caltex", FUEL),
        ("gull", "Gull", FUEL),
        ("z energy", "Z Energy", FUEL),
        ("waitomo fuel", "Waitomo", FUEL),
        ("coffee club", "Coffee Club", CAFE),
        ("the coffee club", "Coffee Club", CAFE),
        ("columbus coffee", "Columbus Coffee", CAFE),
        ("starbucks", "Starbucks", CAFE),
    ];
    let mut found = brands.iter().filter(|(p, _, _)| starts(n, p));
    let first = found.next();
    let cafe = n
        .split_whitespace()
        .any(|s| matches!(s, "cafe" | "espresso" | "coffee"));
    if let Some((_, label, cat)) = first {
        let conflict = n.split_whitespace().any(|w| {
            matches!(
                w,
                "pharmacy"
                    | "gift"
                    | "insurance"
                    | "liquor"
                    | "voucher"
                    | "refund"
                    | "reversal"
                    | "shares"
            )
        }) || (*cat != FUEL
            && n.split_whitespace()
                .any(|s| matches!(s, "fuel" | "petrol" | "gas")))
            || (cafe && *cat != CAFE)
            || brands
                .iter()
                .any(|(p, b, _)| b != label && format!(" {n} ").contains(&format!(" {p} ")));
        return (!conflict).then_some((*label, *cat));
    }
    None
}
// Built once per preview, from the current register. No separate learned rules
// to go stale after a correction. Two distinct earlier days must agree.
#[derive(Default)]
pub(crate) struct Prior(BTreeMap<String, Vec<(String, String)>>);
impl Prior {
    pub(crate) fn read(c: &Connection, id: i64) -> Result<Self> {
        let mut q = c.prepare(
            "SELECT e.payee,e.date,e.category FROM entries e
             LEFT JOIN statement_source_rows s ON s.entry_id=e.id
             WHERE e.account_id=?1 AND e.cents<0 AND e.transfer_ref IS NULL
             AND e.kind IN ('classified','manual') AND coalesce(s.reviewed,1)=1
             AND lower(e.category) NOT IN ('uncategorised','transfer','')
             AND NOT EXISTS(SELECT 1 FROM entry_splits x WHERE x.entry_id=e.id)")?;
        let mut rs=q.query([id])?;
        let mut prior=Self::default();
        while let Some(r)=rs.next()? {
            let key=r.get::<_,String>(0)?.trim().to_ascii_lowercase();
            prior.0.entry(key).or_default().push((r.get(1)?,r.get(2)?));
        }
        Ok(prior)
    }
}

pub(crate) fn classify(c: &Connection, id: i64, e: &Entry, prior: &Prior) -> Result<(Proposal, Option<String>)> {
    use Source::*;
    let isolated = |source| {
        Ok((
            Proposal {
                source,
                key: None,
                merchant: None,
            },
            None,
        ))
    };
    let n = words(&e.payee);
    let details = format!(
        "{} {} {}",
        n,
        words(&e.memo),
        words(e.bank_type.as_deref().unwrap_or(""))
    );
    let has = |terms: &[&str]| details.split_whitespace().any(|t| terms.contains(&t));
    if e.category.to_lowercase().starts_with("transfer")
        || has(&[
            "transfer",
            "transfers",
            "xfer",
            "trf",
            "tfr",
            "fundstransfer",
            "repayment",
            "repayments",
        ])
    {
        return isolated(Transfer);
    }
    if e.category != "Uncategorised" {
        return isolated(Statement);
    }
    if has(&["cash", "cashout", "cashback", "withdrawal", "atm"]) {
        return isolated(Cash);
    }
    if n.is_empty()
        || has(&[
            "paypal",
            "stripe",
            "paymark",
            "smartpay",
            "windcave",
            "afterpay",
            "laybuy",
            "eftposnz",
            "sumup",
            "paymentexpress",
            "sq",
            "processor",
        ])
        || [
            "square",
            "bill payment",
            "online payment",
            "card payment",
            "payment",
            "visa payment",
            "unspecified payee",
            "direct debit",
            "direct credit",
            "eftpos",
            "pos",
            "debit",
            "credit",
            "visa",
            "purchase",
            "card",
            "bank payment",
            "internet banking",
            "automatic payment",
            "paywave",
        ]
        .contains(&n.as_str())
        || starts(&n, "square")
        || starts(&n, "sq")
        || starts(&n, "pp")
        || (starts(&n, "sp") && !starts(&n, "sp dermalogica"))
        || starts(&n, "bill payment")
        || starts(&n, "online payment")
        || starts(&n, "internet banking")
        || starts(&n, "card payment")
        || starts(&n, "invoice")
        || starts(&n, "payment express")
    {
        return isolated(Processor);
    }
    let exact = format!(
        "payee:{}:{}",
        e.cents.signum(),
        e.payee.trim().to_ascii_lowercase()
    );
    if let Some(cat) = payees::suggest(c, id, e)? {
        return Ok((
            Proposal {
                source: Saved,
                key: Some(exact),
                merchant: None,
            },
            Some(cat),
        ));
    }
    if e.cents >= 0 {
        return isolated(Credit);
    }
    // Keep conflicting descriptions out of the brand group, including memo qualifiers.
    let memo = words(&e.memo);
    let conflicting = memo.split_whitespace().any(|w| {
        matches!(
            w,
            "gift" | "voucher" | "insurance" | "pharmacy" | "refund" | "reversal" | "liquor"
        )
    });
    if !conflicting && !has(&["refund","reversal","voucher","payment","pmt"]) && n.len()>=4
        && let Some(items)=prior.0.get(&e.payee.trim().to_ascii_lowercase())
    {
        let older=items.iter().filter(|(day,_)| day<&e.date);
        let categories=older.clone().map(|(_,category)|category).collect::<BTreeSet<_>>();
        if categories.len()>1 {
            return Ok((Proposal{source:Unknown,key:Some(exact),merchant:None},None));
        }
        if older.map(|(day,_)|day).collect::<BTreeSet<_>>().len()>=2
            && let Some(cat)=categories.first() {
            return Ok((Proposal{source:History,key:Some(exact),merchant:None},Some((*cat).clone())));
        }
    }
    if let Some((merchant, cat)) = brand(&n)
        && !conflicting
        && (cat == "Transport / Fuel" || !has(&["fuel", "gas", "petrol"]))
        && (cat == "Dining / Cafes and restaurants" || !has(&["cafe", "espresso", "coffee"]))
    {
        return Ok((
            Proposal {
                source: Merchant,
                key: Some(format!("brand:{merchant}")),
                merchant: Some(merchant.into()),
            },
            Some(cat.into()),
        ));
    }
    // An independent cafe has no safe branch identity. Only group an exact payee.
    let cafe = !conflicting
        && n.split_whitespace().count() > 1
        && n.split_whitespace().any(|s| s == "cafe")
        && !has(&[
            "payment",
            "gift",
            "market",
            "hotel",
            "fuel",
            "pharmacy",
            "refund",
            "reversal",
            "supermarket",
            "school",
            "insurance",
            "petrol",
        ])
        && ![
            "new world",
            "woolworths",
            "countdown",
            "pak n save",
            "paknsave",
            "bp",
            "mobil",
            "gull",
            "caltex",
        ]
        .iter()
        .any(|s| n.contains(s));
    Ok((
        Proposal {
            source: if cafe { Merchant } else { Unknown },
            key: Some(exact),
            merchant: None,
        },
        cafe.then(|| "Dining / Cafes and restaurants".into()),
    ))
}
pub fn propose(c: &Connection, id: i64, rows: &mut [Preview]) -> Result<()> {
    let mut prior=None;
    for row in rows.iter_mut().filter(|r|r.entry.kind=="unreviewed" && r.status=="new"){
        if prior.is_none(){prior=Some(Prior::read(c,id)?);}
        let (proposal, suggestion) = classify(c, id, &row.entry,prior.as_ref().unwrap())?;
        row.proposal = Some(proposal);
        row.suggestion = suggestion;
    }
    Ok(())
}
pub fn hold_if_blocked(row: &mut Preview) {
    if row.status != "new" {
        row.suggestion = None;
        row.proposal = None;
    }
}
#[derive(Default, Serialize)]
pub struct ReviewGroup {
    pub indices: Vec<usize>,
    pub outflow: i64,
    pub inflow: i64,
}
pub fn summary(rows: &[Preview]) -> Result<Vec<ReviewGroup>> {
    let mut groups = BTreeMap::<String, ReviewGroup>::new();
    for (i, row) in rows.iter().enumerate() {
        let Some(p) = &row.proposal else { continue };
        if p.source == Source::Statement {
            continue;
        }
        let group = groups
            .entry(p.key.clone().unwrap_or_else(|| format!("row:{i}")))
            .or_default();
        group.indices.push(i);
        let amount = row.entry.cents;
        let slot = if amount < 0 {
            &mut group.outflow
        } else {
            &mut group.inflow
        };
        *slot = slot
            .checked_add(amount.checked_abs().ok_or("Category amount overflow")?)
            .ok_or("Category total overflow")?;
    }
    let mut list: Vec<_> = groups.into_values().collect();
    list.sort_by_key(|g| (std::cmp::Reverse(g.outflow.max(g.inflow)), g.indices[0]));
    Ok(list)
}
pub fn remember(
    c: &Connection,
    id: i64,
    rows: &[Preview],
    indices: &[usize],
    categories: &BTreeMap<String, String>,
) -> Result<()> {
    let mut chosen = BTreeMap::new();
    let mut seen = BTreeSet::new();
    for i in indices {
        let row = rows.get(*i).ok_or("Unknown payee correction.")?;
        let cat = categories
            .get(&i.to_string())
            .ok_or("Choose a category explicitly before remembering it.")?;
        if !seen.insert(i)
            || row.status != "new"
            || row.proposal.as_ref().and_then(|p| p.key.as_ref()).is_none()
        {
            return Err("Remember only an eligible new payee.".into());
        }
        let key = row.entry.payee.trim().to_ascii_lowercase();
        if let Some(other) = chosen.insert(key, cat)
            && other != cat
        {
            return Err("Conflicting categories for one payee.".into());
        }
    }
    for i in indices {
        payees::save(c, id, &rows[*i].entry.payee, &categories[&i.to_string()])?;
    }
    Ok(())
}
