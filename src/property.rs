//! Local evidence only. No addresses are sent, and recording an observation
//! never changes the account value. Each model gets at most one current vote.
use crate::{Result, cents, date};
use rusqlite::{Connection, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::BTreeSet;

#[derive(Serialize, Deserialize, Clone, PartialEq, Debug)]
#[serde(deny_unknown_fields)]
pub struct Observation {
    pub asset: i64,
    pub as_of: String,
    observed: Option<String>,
    source: String,
    pub kind: String,
    model: Option<String>,
    low: Option<String>,
    high: Option<String>,
    url: Option<String>,
    note: Option<String>,
}
fn bounded(s: &str, n: usize) -> bool {
    !s.trim().is_empty() && s.chars().count() <= n && !s.chars().any(char::is_control)
}
fn model(s: &str) -> String {
    let key = s
        .to_lowercase()
        .chars()
        .filter(|c| c.is_alphanumeric())
        .collect::<String>();
    if key.contains("trademe")
        || key.contains("homesconz")
        || key.contains("homesestimate")
        || key == "homes"
    {
        "homes-trademe".into()
    } else if key.contains("oneroof") || key.contains("valocity") {
        "valocity".into()
    } else {
        key
    }
}
pub fn check(c: &Connection, o: &Observation) -> Result<Value> {
    let observed = o.observed.as_deref().unwrap_or(&o.as_of);
    crate::assets::asset(c, o.asset, observed)?;
    if date(&o.as_of)? > date(observed)? {
        return Err("The effective date cannot be after the observation.".into());
    }
    let refurl = o.url.as_deref().unwrap_or("").trim();
    if !refurl.is_empty()
        && (!bounded(refurl, 400)
            || !refurl.starts_with("https://")
            || refurl.contains(['@', '?', '#', '\\'])
            || refurl.chars().any(char::is_whitespace)
            || !refurl[8..].split('/').next().is_some_and(|host| {
                host.contains('.')
                    && host.split('.').all(|p| {
                        !p.is_empty() && p.chars().all(|c| c.is_ascii_alphanumeric() || c == '-')
                    })
            }))
    {
        return Err(
            "Use a public https link without credentials, query or fragment, or leave it blank."
                .into(),
        );
    }
    if !bounded(&o.source, 80) || o.note.as_ref().is_some_and(|n| !bounded(n, 160)) {
        return Err("Give a short source and at most 160 characters of context.".into());
    }
    let mut origin = String::new();
    let mut low = None;
    let mut high = None;
    match o.kind.as_str(){
        "Estimate"|"Rating valuation"|"Settled sale"=>{
            let n=cents(o.low.as_deref().ok_or("Enter a value.")?)?;
            let h=if let Some(s)=&o.high{cents(s)?}else{n};
            if n<=0||n>h||h>i64::MAX/4{return Err("Enter a positive price or an ordered range.".into())}
            if o.kind=="Estimate" {
                let known=|s:&str|match model(s).as_str(){
                    "homes-trademe"=>Some("homes-trademe"),
                    "valocity"=>Some("valocity"),
                    _=>None
                };
                let mut providers=BTreeSet::new();
                // Provider association comes from a source name or host, never
                // from arbitrary words in the URL path.
                for label in [o.source.as_str(),refurl.split('/').nth(2).unwrap_or(""),o.model.as_deref().unwrap_or("")]{
                    if let Some(provider)=known(label){providers.insert(provider);}
                }
                if providers.len()>1{return Err("The source and model names conflict. Check the original provider.".into())}
                if o.model.as_ref().is_some_and(|s|!bounded(s,60)){return Err("Enter a short provider name.".into())}
                origin=if let Some(provider)=providers.first(){(*provider).to_string()}else{model(o.model.as_deref().unwrap_or(""))};
                if origin.is_empty(){return Err("Name the model provider. Use the same provider name for mirrored results.".into())}

            } else if n!=h||o.model.is_some(){return Err("Enter one figure for a rating valuation or settled sale.".into());}
            low=Some(n);high=Some(h);
        },
        "Market trend" if o.note.is_some()&&o.low.is_none()&&o.high.is_none()&&o.model.is_none()=>{},
        _=>return Err("Choose an evidence type. A trend requires a dated description, without a property value.".into())
    }
    if matches!(o.kind.as_str(), "Settled sale" | "Market trend") && o.note.is_none() {
        return Err("Identify the comparable sale or area and period.".into());
    }
    let item = json!({"kind":o.kind,"source":o.source.trim(),"as_of":o.as_of,"observed":observed,"provider":origin,"model":o.model,"low":low,"high":high,"url":refurl,"note":o.note});
    if c.table_exists(None, "property_evidence")?
        && c.query_row(
            "SELECT EXISTS(SELECT 1 FROM property_evidence WHERE asset=?1 AND observation=?2)",
            params![o.asset, item.to_string()],
            |r| r.get::<_, bool>(0),
        )?
    {
        return Err("This evidence has already been recorded.".into());
    }
    Ok(item)
}
pub fn insert(c: &Connection, id: i64, e: &Value) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS property_evidence(id INTEGER PRIMARY KEY AUTOINCREMENT,asset INTEGER NOT NULL REFERENCES accounts(id),day TEXT NOT NULL,observation TEXT NOT NULL,UNIQUE(asset,observation));CREATE INDEX IF NOT EXISTS property_observation_day ON property_evidence(asset,day,id);")?;
    c.execute(
        "INSERT INTO property_evidence(asset,day,observation) VALUES(?1,?2,?3)",
        params![id, e["as_of"].as_str(), e.to_string()],
    )?;
    Ok(())
}

pub fn read(c: &Connection, asset: i64, through: &str) -> Result<Value> {
    let day = date(through)?;
    let mut items = vec![];
    let mut seen = BTreeSet::new();
    let mut mids = vec![];
    let mut stale = 0;
    if c.table_exists(None, "property_evidence")? {
        let mut q=c.prepare("SELECT id,observation FROM property_evidence WHERE asset=?1 AND day<=?2 AND COALESCE(json_extract(observation,'$.observed'),day)<=?2 ORDER BY day DESC,COALESCE(json_extract(observation,'$.observed'),day) DESC,id DESC")?;
        let mut cursor = q.query(params![asset, through])?;
        while let Some(row) = cursor.next()? {
            let mut e: Value = serde_json::from_str(&row.get::<_, String>(1)?)?;
            let age = (day - date(e["as_of"].as_str().ok_or("Missing evidence date")?)?).num_days();
            e["id"] = json!(row.get::<_, i64>(0)?);
            e["use"] = json!(if e["kind"] != "Estimate" {
                "Context only"
            } else if !seen.insert(e["provider"].clone().to_string()) {
                "Same provider"
            } else if age > 90 {
                stale += 1;
                "Stale"
            } else {
                let l = e["low"].as_i64().ok_or("Missing low")?;
                let h = e["high"].as_i64().ok_or("Missing high")?;
                // Twice the midpoint in cents. Round once after the median.
                mids.push(i128::from(l) + i128::from(h));
                "Included"
            });
            items.push(e);
        }
    }
    mids.sort_unstable();
    let n = mids.len();
    let mut result = json!({"evidence":items,"sources":n,"stale":stale,"divergent":false,
        "median":null,"spread":null,"min":null,"max":null,"window_days":90});
    if n >= 2 {
        let first = mids[0];
        let last = mids[n - 1];
        let mid = mids[(n - 1) / 2] + mids[n / 2];
        result["median"] = json!(i64::try_from((mid + 2) / 4)?);
        result["min"] = json!(i64::try_from((first + 1) / 2)?);
        result["max"] = json!(i64::try_from((last + 1) / 2)?);
        result["spread"] = json!(i64::try_from((last - first + 1) / 2)?);
        result["divergent"] = json!((last - first) * 10 > mid);
    }
    Ok(result)
}
