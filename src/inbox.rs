use crate::{Preview, Result, cents, date, ofx_tag};
use rusqlite::{Connection, OptionalExtension, params};
use serde::{Deserialize, Serialize};
use serde_json::{Value, json};
use std::collections::HashSet;

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS statement_sources(
        batch_id INTEGER PRIMARY KEY REFERENCES import_batches(id),source TEXT NOT NULL,format TEXT NOT NULL,
        bank_cents INTEGER,bank_date TEXT);
        CREATE TABLE IF NOT EXISTS statement_source_rows(batch_id INTEGER NOT NULL REFERENCES statement_sources(batch_id),
        ordinal INTEGER NOT NULL,status TEXT NOT NULL,original TEXT NOT NULL,
        entry_id INTEGER UNIQUE REFERENCES entries(id),reviewed INTEGER NOT NULL DEFAULT 0,
        PRIMARY KEY(batch_id,ordinal));
        CREATE TABLE IF NOT EXISTS statement_draft_sources(token TEXT PRIMARY KEY REFERENCES assistant_drafts(token),metadata TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS import_batch_account ON import_batches(account_id,id);")?;
    Ok(())
}
#[derive(Serialize, Deserialize)]
pub struct Source {
    name: String,
    format: String,
    pub(crate) bank_cents: Option<i64>,
    pub(crate) bank_date: Option<String>,
    #[serde(default)]
    pub(crate) coverage: Option<crate::export_windows::Span>,
}
impl Source {
    pub(crate) fn is_ofx(&self) -> bool {
        matches!(self.format.as_str(), "ofx" | "qfx")
    }
    pub fn new(name: &str, format: &str, raw: &str) -> Result<Self> {
        let name = name.rsplit(['/', '\\']).next().unwrap_or("").trim();
        let name: String = name.chars().filter(|c| !c.is_control()).take(160).collect();
        let name = if name.is_empty() {
            format!("{} import", format.to_uppercase())
        } else {
            name
        };
        let block = if matches!(format, "ofx" | "qfx") {
            raw.split_once("<LEDGERBAL>").map(|(_, s)| {
                let limit = s
                    .match_indices('<')
                    .find(|(i, _)| {
                        let tail = &s[*i..];
                        !["<BALAMT>", "</BALAMT>", "<DTASOF>", "</DTASOF>"]
                            .iter()
                            .any(|tag| tail.starts_with(tag))
                    })
                    .map_or(s.len(), |(i, _)| i);
                &s[..limit]
            })
        } else {
            None
        };
        let bank_cents = block
            .and_then(|b| ofx_tag(b, "BALAMT"))
            .map(|s| cents(&s))
            .transpose()?;
        let bank_date = block.and_then(|b| ofx_tag(b, "DTASOF")).and_then(|s| {
            let d = s.as_bytes().get(..8)?;
            if !d.iter().all(u8::is_ascii_digit) {
                return None;
            }
            let iso = format!("{}-{}-{}", &s[..4], &s[4..6], &s[6..8]);
            date(&iso).ok().map(|_| iso)
        });
        Ok(Self {
            name,
            format: format.to_owned(),
            bank_cents,
            bank_date,
            coverage: crate::export_windows::declared(format,raw),
        })
    }
}
pub fn record(
    c: &Connection,
    account: i64,
    src: &Source,
    rows: &[Preview],
    posted: &[(usize, i64)],
) -> Result<Option<i64>> {
    if posted.is_empty() {
        return Ok(None);
    }
    let first = rows
        .iter()
        .map(|r| &r.entry.date)
        .min()
        .ok_or("No statement rows")?;
    let last = rows.iter().map(|r| &r.entry.date).max().unwrap();
    c.execute("INSERT INTO import_batches(account_id,first_date,last_date,entry_count) VALUES(?1,?2,?3,?4)",params![account,first,last,posted.len() as i64])?;
    let batch = c.last_insert_rowid();
    c.execute(
        "INSERT INTO statement_sources VALUES(?1,?2,?3,?4,?5)",
        params![batch, src.name, src.format, src.bank_cents, src.bank_date],
    )?;
    let ids: std::collections::HashMap<_, _> = posted.iter().copied().collect();
    let mut put=c.prepare("INSERT INTO statement_source_rows(batch_id,ordinal,status,original,entry_id) VALUES(?1,?2,?3,?4,?5)")?;
    for (i, row) in rows.iter().enumerate() {
        put.execute(params![
            batch,
            i as i64,
            row.status,
            serde_json::to_string(&row.entry)?,
            ids.get(&i)
        ])?;
    }
    if let Some(span)=crate::export_windows::checked(src.coverage,rows) {
        let complete=rows.iter().enumerate().all(|(i,r)|ids.contains_key(&i) || (r.status=="duplicate" && r.entry.source_id.is_some()));
        crate::export_windows::record(c,account,Some(batch),&src.name,span,complete)?;
    }
    Ok(Some(batch))
}
// Both classifications belong to a *posting*, even for splits. Linked imports
// use the explicit inbox decision. Only legacy imports fall back to kind.
// Keep this as a query so existing read-only v4 files need no view migration.
pub(crate) const REVIEW_POSTINGS: &str = "
    SELECT e.*, r.reviewed AS statement_reviewed,
           COALESCE(r.reviewed=0, e.display_kind='unreviewed') AS pending_review,
           (e.display_category='Uncategorised' OR EXISTS(
               SELECT 1 FROM entry_splits x WHERE x.entry_id=e.id AND x.category='Uncategorised'
           )) AS unclassified
    FROM display_postings e LEFT JOIN statement_source_rows r ON r.entry_id=e.id";

// Both views compare the bank and register at the same business date.
pub(crate) const REGISTER_AT_BANK_DATE: &str = "CASE WHEN s.bank_date>=a.opening_date THEN a.opening_cents+coalesce((SELECT sum(cents) FROM entries WHERE account_id=a.id AND date<=s.bank_date),0) END";

pub(crate) fn bank_through(c: &Connection, account: i64, cutoff: &str) -> Result<Value> {
    let bank = c
        .query_row(
            &format!(
                "SELECT s.bank_date,s.bank_cents,{REGISTER_AT_BANK_DATE},s.batch_id
         FROM (SELECT x.bank_date,x.bank_cents,b.account_id,x.batch_id FROM statement_sources x
               JOIN import_batches b ON b.id=x.batch_id
               WHERE b.account_id=?1 AND x.bank_date<=?2 AND x.bank_cents IS NOT NULL
               ORDER BY x.bank_date DESC,b.id DESC LIMIT 1) s
         JOIN accounts a ON a.id=s.account_id"
            ),
            params![account, cutoff],
            |r| {
                Ok((
                    r.get::<_, String>(0)?,
                    r.get::<_, i64>(1)?,
                    r.get::<_, Option<i64>>(2)?,
                    r.get::<_, i64>(3)?,
                ))
            },
        )
        .optional()?;
    let Some((day, cents, register,batch)) = bank else {
        return Ok(Value::Null);
    };
    let gap = register
        .map(|v| v.checked_sub(cents).ok_or("Bank difference exceeds range"))
        .transpose()?;
    let mut result=json!({"date":day,"cents":cents,"register_cents":register,"difference_cents":gap});
    // A later posting can explain a difference without proving bank clearance.
    // Use the whole post-import set, never a subset chosen to match the gap.
    if let Some(diff)=gap.filter(|n| *n!=0) {
        let boundary:Option<i64>=c.query_row(
            "SELECT MAX(r.entry_id) FROM statement_source_rows r JOIN entries e ON e.id=r.entry_id
             WHERE r.batch_id=?1 AND e.account_id=?2 AND e.date=?3",params![batch,account,day],|r|r.get(0))?;
        if let Some(last)=boundary {
            let mut q=c.prepare("SELECT e.id,e.date,e.cents,e.payee,
                    e.kind IN ('manual','classified','receipt') AND e.source_id IS NULL
                    AND e.transfer_ref IS NULL AND e.date=?3
                    AND NOT EXISTS(SELECT 1 FROM statement_source_rows WHERE entry_id=e.id)
                    AND NOT EXISTS(SELECT 1 FROM cleared WHERE entry_id=e.id)
                FROM entries e WHERE e.account_id=?1 AND e.id>?2 AND e.date<=?3 ORDER BY e.id LIMIT 51")?;
            let mut rows=q.query(params![account,last,day])?;
            let mut items=vec![];
            let mut sum=0_i64;
            while let Some(r)=rows.next()? {
                if !r.get::<_,bool>(4)? || items.len()>=50 {return Ok(result)}
                let amount:i64=r.get(2)?;
                let Some(next)=sum.checked_add(amount) else{return Ok(result)};
                sum=next;
                items.push(json!({"entry_id":r.get::<_,i64>(0)?,"date":day,"cents":amount,"payee":r.get::<_,String>(3)?}));
            }
            if !items.is_empty() && sum==diff {
                result["after_export"]=json!({"batch_id":batch,"net_cents":sum,"entries":items});
            }
        }
    }
    Ok(result)
}

pub fn list(c: &Connection, account: i64) -> Result<Value> {
    let mut q=c.prepare(&format!("SELECT b.id,b.imported_utc,b.first_date,b.last_date,b.entry_count,s.source,s.format,s.bank_cents,s.bank_date,
        count(r.ordinal),sum(r.status='new'),sum(r.status='possible_duplicate'),sum(r.status='duplicate'),
        sum(r.entry_id IS NOT NULL AND r.reviewed=0),sum(e.transfer_ref IS NOT NULL),count(cl.entry_id),
        {REGISTER_AT_BANK_DATE}
        FROM import_batches b JOIN accounts a ON a.id=b.account_id LEFT JOIN statement_sources s ON s.batch_id=b.id
        LEFT JOIN statement_source_rows r ON r.batch_id=b.id LEFT JOIN entries e ON e.id=r.entry_id LEFT JOIN cleared cl ON cl.entry_id=e.id
        WHERE b.account_id=?1 GROUP BY b.id ORDER BY b.id DESC"))?;
    let batches=q.query_map([account],|r|{
        let known=r.get::<_,Option<String>>(5)?.is_some();
        Ok(json!({"id":r.get::<_,i64>(0)?,"imported_utc":r.get::<_,String>(1)?,"first":r.get::<_,String>(2)?,"last":r.get::<_,String>(3)?,
        "posted":r.get::<_,i64>(4)?,"source":r.get::<_,Option<String>>(5)?,"format":r.get::<_,Option<String>>(6)?,"bank_cents":r.get::<_,Option<i64>>(7)?,"bank_date":r.get::<_,Option<String>>(8)?,
        "source_rows":known.then_some(r.get::<_,i64>(9)?),"new":r.get::<_,Option<i64>>(10)?,"possible":r.get::<_,Option<i64>>(11)?,"exact":r.get::<_,Option<i64>>(12)?,
        "pending":known.then_some(r.get::<_,i64>(13)?),"matched":known.then_some(r.get::<_,i64>(14)?),"cleared":known.then_some(r.get::<_,i64>(15)?),"register_at_bank_date":r.get::<_,Option<i64>>(16)?}))
    })?.collect::<rusqlite::Result<Vec<_>>>()?;
    let bank = batches
        .iter()
        .filter(|b| b["bank_cents"].is_i64() && b["bank_date"].is_string())
        .max_by_key(|b| (b["bank_date"].as_str(), b["id"].as_i64()));
    let reconciled = c
        .query_row(
            "SELECT end,closing FROM statements WHERE account_id=?1 ORDER BY end DESC LIMIT 1",
            [account],
            |r| Ok(json!({"date":r.get::<_,String>(0)?,"cents":r.get::<_,i64>(1)?})),
        )
        .optional()?;
    let unlinked: i64 = c.query_row(
        "SELECT count(*) FROM entries e WHERE e.account_id=?1 AND e.kind='unreviewed'
        AND NOT EXISTS (SELECT 1 FROM statement_source_rows r WHERE r.entry_id=e.id)",
        [account],
        |r| r.get(0),
    )?;
    Ok(
        json!({"account_id":account,"coverage":crate::export_windows::status(c,account,None)?,"unlinked_unreviewed":unlinked,"pending":batches.iter().filter_map(|b|b["pending"].as_i64()).sum::<i64>(),"latest_import_utc":batches.first().map(|b|&b["imported_utc"]),
        "bank":bank.map(|b|json!({"date":b["bank_date"],"cents":b["bank_cents"],"register_cents":b["register_at_bank_date"]})),
        "last_reconciliation":reconciled,"batches":batches}),
    )
}
pub fn details(c: &Connection, account: i64, batch: i64) -> Result<Value> {
    c.query_row(
        "SELECT 1 FROM import_batches WHERE account_id=?1 AND id=?2",
        params![account, batch],
        |_| Ok(()),
    )?;
    let mut q=c.prepare("SELECT r.ordinal,r.status,r.original,r.entry_id,r.reviewed,e.display_category,e.transfer_ref,s.end FROM statement_source_rows r
        LEFT JOIN display_postings e ON e.id=r.entry_id LEFT JOIN cleared cl ON cl.entry_id=r.entry_id LEFT JOIN statements s ON s.id=cl.statement_id
        WHERE r.batch_id=?1 ORDER BY r.ordinal")?;
    let mut rows=q.query_map([batch],|r|Ok((r.get::<_,i64>(0)?,r.get::<_,String>(1)?,r.get::<_,String>(2)?,r.get::<_,Option<i64>>(3)?,r.get::<_,bool>(4)?,r.get::<_,Option<String>>(5)?,r.get::<_,Option<i64>>(6)?,r.get::<_,Option<String>>(7)?)))?
        .collect::<rusqlite::Result<Vec<_>>>()?.into_iter().map(|(i,status,raw,entry,reviewed,category,peer,cleared)|Ok(json!({"ordinal":i,"status":status,"original":serde_json::from_str::<Value>(&raw)?,
        "entry_id":entry,"reviewed":reviewed,"category":category,"transfer_peer":peer,"cleared_through":cleared}))).collect::<Result<Vec<_>>>()?;
    crate::import_review::explain(c,batch,&mut rows)?;
    if crate::rules::installed(c)?{
        let mut q=c.prepare("SELECT r.ordinal,m.kind,m.evidence,b.marked FROM statement_source_rows r
            LEFT JOIN statement_matches m ON m.entry_id=r.entry_id LEFT JOIN bank_clearance b ON b.entry_id=r.entry_id WHERE batch_id=?1")?;
        let mut result=q.query([batch])?;
        while let Some(r)=result.next()?{
            if let Some(row)=rows.get_mut(r.get::<_,i64>(0)? as usize){
                row["match_kind"]=json!(r.get::<_,Option<String>>(1)?);
                row["evidence"]=r.get::<_,Option<String>>(2)?.map(|s|serde_json::from_str(&s)).transpose()?.unwrap_or_default();
                row["bank_cleared"]=json!(r.get::<_,Option<String>>(3)?.is_some());
            }
        }
    }
    Ok(json!({"batch_id":batch,"revision":crate::assistant::revision(c,account)?,"rows":rows}))
}
pub fn acknowledge(
    c: &Connection,
    account: i64,
    batch: i64,
    ids: &[i64],
    revision: i64,
    approve: bool,
) -> Result<Value> {
    if !approve || ids.is_empty() || ids.iter().collect::<HashSet<_>>().len() != ids.len() {
        return Err("Select distinct posted rows and approve the review.".into());
    }
    let mut pending = Vec::new();
    for id in ids {
        let done:bool=c.query_row("SELECT r.reviewed FROM statement_source_rows r JOIN import_batches b ON b.id=r.batch_id WHERE b.account_id=?1 AND b.id=?2 AND r.entry_id=?3",params![account,batch,id],|r|r.get(0))?;
        if !done {
            pending.push(id);
        }
    }
    if !pending.is_empty() && revision != crate::assistant::revision(c, account)? {
        return Err("Register changed. Reopen the batch before reviewing.".into());
    }
    for id in pending {
        if crate::rules::installed(c)?{
            c.execute("UPDATE transaction_marks SET flag=0 WHERE entry_id=?1",[id])?;
            crate::rules::note(c,account,Some(*id),"Statement row reviewed")?;
        }
        c.execute(
            "UPDATE statement_source_rows SET reviewed=1 WHERE batch_id=?1 AND entry_id=?2",
            params![batch, id],
        )?;
    }
    Ok(json!({"batch_id":batch,"reviewed_ids":ids}))
}

#[cfg(test)]
mod tests {
    use super::*;
    #[test]
    fn budget_status_respects_cutoff_account_and_late_imports() {
        let c = crate::db(":memory:").unwrap();
        let one = crate::account(&c, "Fictional main", "Everyday", "2027-01-01", 10000).unwrap();
        let two = crate::account(&c, "Fictional reserve", "Savings", "2027-01-01", 500).unwrap();
        c.execute("INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES(?1,'2027-01-10','Sample',-1000,'Other','classified')",[one]).unwrap();
        for (day, bank) in [("2027-01-31", 9500), ("2027-01-05", 10000)] {
            crate::payday::record_import(&c, one, [day].into_iter()).unwrap();
            c.execute(
                "INSERT INTO statement_sources VALUES(?1,'Sample.ofx','ofx',?2,?3)",
                params![c.last_insert_rowid(), bank, day],
            )
            .unwrap();
        }
        assert!(bank_through(&c, two, "2027-01-31").unwrap().is_null());
        assert!(bank_through(&c, one, "2027-01-01").unwrap().is_null());
        assert_eq!(
            bank_through(&c, one, "2027-01-30").unwrap()["difference_cents"],
            0
        );
        let check = bank_through(&c, one, "2027-01-31").unwrap();
        assert_eq!(check["difference_cents"], -500);
        assert_eq!(check["register_cents"], 9000);
        assert_eq!(
            crate::payday::freshness(&c, one, "2027-02-10").unwrap()["status"],
            "partial_coverage"
        );
        assert_eq!(
            crate::payday::freshness(&c, one, "2027-02-11").unwrap()["status"],
            "stale"
        );
        assert_eq!(
            crate::payday::freshness(&c, two, "2027-02-11").unwrap()["status"],
            "no_dated_activity"
        );
    }
    #[test]
    fn reported_balance_needs_its_own_bank_date() {
        let ledger = Source::new(
            "test.ofx",
            "ofx",
            "<LEDGERBAL><BALAMT>12.37<AVAILBAL><DTASOF>20270131",
        )
        .unwrap();
        assert_eq!(ledger.bank_cents, Some(1237));
        assert!(ledger.bank_date.is_none());
        let invalid = Source::new(
            "test.ofx",
            "ofx",
            "<LEDGERBAL><DTASOF>20270231<BALAMT>0.00</LEDGERBAL>",
        )
        .unwrap();
        assert!(invalid.bank_date.is_none());
        assert_eq!(invalid.bank_cents, Some(0));
    }
    #[test]
    fn v3_migration_keeps_unlinked_history_unknown() {
        let p =
            std::env::temp_dir().join(format!("Moneywork-inbox-v3-{}.sqlite", std::process::id()));
        let path = p.to_str().unwrap();
        {
            let c = crate::db(path).unwrap();
            let id = crate::account(&c, "Legacy sample", "Everyday", "2027-01-01", 20000).unwrap();
            c.execute("INSERT INTO entries(account_id,date,payee,cents,category,kind) VALUES(?1,'2027-01-03','Legacy shop',-150,'Uncategorised','unreviewed')",[id]).unwrap();
            crate::payday::record_import(&c, id, ["2027-01-03"].into_iter()).unwrap();
            c.execute_batch("DROP TABLE statement_source_rows; DROP TABLE statement_sources; DROP TABLE statement_draft_sources; PRAGMA user_version=3").unwrap();
        }
        let c = crate::db(path).unwrap();
        let inbox = list(&c, 1).unwrap();
        let batch = &inbox["batches"][0];
        assert!(batch["pending"].is_null() && batch["source"].is_null() && inbox["bank"].is_null());
        assert_eq!(inbox["unlinked_unreviewed"], 1);
        assert_eq!(batch["posted"], 1);
        assert_eq!(crate::register(&c, 1).unwrap()["balance"], 19850);
        drop(c);
        std::fs::remove_file(p).unwrap();
    }
}
