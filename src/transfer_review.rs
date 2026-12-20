use crate::{Result, get_i, get_str};
use rusqlite::{Connection, params};
use serde_json::{Value, json};

pub fn install(c: &Connection) -> Result<()> {
    c.execute_batch("CREATE TABLE IF NOT EXISTS transfer_review_original(entry_id INTEGER PRIMARY KEY REFERENCES entries(id),old_kind TEXT NOT NULL,old_category TEXT NOT NULL);")?;
    Ok(())
}

// A verified outgoing transfer can precede (or never have) a receiving statement.
// Keep the real debit in the register. A reciprocal reference always means two real legs.
const SAVINGS: &str = "Transfer / Savings";
const CARD: &str = "Transfer / Credit card payment";
pub(crate) fn reserved(s: &str) -> bool {
    [SAVINGS, CARD]
        .iter()
        .any(|name| s.trim().eq_ignore_ascii_case(name))
}
pub(crate) fn transfer_label(s: &str) -> bool {
    s.trim().eq_ignore_ascii_case("Transfer") || reserved(s)
}

// Suggestions are read from confirmed debits, never a saved rule on a generic bank payee.
// A conflicting purpose or an ordinary classified payment suppresses the suggestion.
pub(crate) fn history(
    c: &Connection,
    account: i64,
) -> Result<std::collections::BTreeMap<(String, String), (String, String)>> {
    let mut q = c.prepare(
        "SELECT payee,memo,MIN(category),MIN(date)
        FROM entries WHERE account_id=?1 AND cents<0 AND kind!='unreviewed'
        AND trim(memo)!='' AND trim(payee)!=''
        GROUP BY payee,memo HAVING MIN(kind)='transfer' AND MAX(kind)='transfer'
        AND MIN(category)=MAX(category) AND MIN(category) IN (?2,?3)",
    )?;
    Ok(q.query_map(params![account, SAVINGS, CARD], |r| {
        Ok(((r.get(0)?, r.get(1)?), (r.get(2)?, r.get(3)?)))
    })?
    .collect::<rusqlite::Result<_>>()?)
}
#[derive(serde::Deserialize)]
#[serde(rename_all = "snake_case")]
enum Purpose {
    Savings,
    CardPayment,
    Restore,
}
#[derive(serde::Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Classification {
    expected_revision: i64,
    entry_ids: Vec<i64>,
    payee: String,
    memo: String,
    purpose: Purpose,
    approve: bool,
}
pub fn classify(c: &Connection, id: i64, change: Classification) -> Result<Value> {
    if c.is_autocommit()
        || !change.approve
        || change.entry_ids.is_empty()
        || change.entry_ids.len() > 200
        || change.payee.trim().is_empty()
        || crate::assistant::revision(c, id)? != change.expected_revision
    {
        return Err(
            "Refresh the selected payments and approve this transfer classification.".into(),
        );
    }
    let (kind, cat) = match change.purpose {
        Purpose::Savings => ("transfer", SAVINGS),
        Purpose::CardPayment => ("transfer", CARD),
        Purpose::Restore => ("unreviewed", "Uncategorised"),
    };
    let mut ids = std::collections::BTreeSet::new();
    let mut total = 0_i64;
    for &key in &change.entry_ids {
        let (old, prior, cents): (String,String,i64) = c.query_row(
            "SELECT kind,category,cents FROM entries e WHERE account_id=?1 AND id=?2 AND payee=?3 AND memo=?4
             AND cents<0 AND transfer_ref IS NULL
             AND EXISTS(SELECT 1 FROM statement_source_rows WHERE entry_id=e.id)
             AND NOT EXISTS(SELECT 1 FROM entry_splits WHERE entry_id=e.id)
             AND NOT EXISTS(SELECT 1 FROM bill_review WHERE entry_id=e.id)
             AND NOT EXISTS(SELECT 1 FROM transfer_review_original WHERE entry_id=e.id)",
            params![id,key,change.payee,change.memo],
            |r|Ok((r.get(0)?,r.get(1)?,r.get(2)?))
        ).map_err(|_|"Select the same imported debit without a split, bill or transfer link.")?;
        let restore = matches!(change.purpose, Purpose::Restore);
        let eligible = if restore {
            old == "transfer" && reserved(&prior)
        } else {
            old == "unreviewed" && prior == "Uncategorised"
        };
        if !ids.insert(key) || !eligible {
            return Err("Choose unclassified payments or restore an unpaired transfer.".into());
        }
        total = total.checked_add(cents).ok_or("Transfer total overflow")?;
    }
    for key in ids {
        c.execute(
            "UPDATE entries SET category=?1,kind=?2 WHERE id=?3 AND account_id=?4",
            params![cat, kind, key, id],
        )?;
    }
    Ok(
        json!({"corrected":change.entry_ids.len(),"category":cat,"cents":total,
        "revision":crate::assistant::revision(c,id)?}),
    )
}

struct Leg {
    account: i64,
    day: String,
    amount: i64,
    kind: String,
    peer: Option<i64>,
    category: String,
}
fn leg(c: &Connection, id: i64) -> Result<Leg> {
    Ok(c.query_row(
        "SELECT account_id,date,cents,kind,transfer_ref,category FROM entries WHERE id=?1 AND id NOT IN (SELECT entry_id FROM entry_splits)",
        [id],
        |r| {
            Ok(Leg {
                account: r.get(0)?,
                day: r.get(1)?,
                amount: r.get(2)?,
                kind: r.get(3)?,
                peer: r.get(4)?,
                category: r.get(5)?,
            })
        },
    )?)
}
fn set_pair(c: &Connection, id: i64, peer: i64) -> Result<()> {
    c.execute(
        "INSERT INTO transfer_review_original SELECT id,kind,category FROM entries WHERE id=?1",
        [id],
    )?;
    c.execute(
        "UPDATE entries SET category=CASE WHEN kind='transfer' THEN category ELSE 'Transfer' END,kind='transfer',transfer_ref=?1 WHERE id=?2",
        params![peer, id],
    )?;
    Ok(())
}
pub fn command(c: &mut Connection, v: &Value) -> Result<Value> {
    let account = get_i(v, "id")?;
    let id = get_i(v, "entry_id")?;
    let tx = c.transaction()?;
    let left = leg(&tx, id)?;
    if left.account != account {
        return Err("Select a posting from the current account.".into());
    }
    let cmd = get_str(v, "command")?;
    if cmd == "unlink_transfer" {
        let peer = left.peer.ok_or("No linked transfer.")?;
        if get_i(v, "peer_id")? != peer || leg(&tx, peer)?.peer != Some(id) {
            return Err("Transfer link changed. Reload the register.".into());
        }
        for posting in [id, peer] {
            let (kind, category): (String, String) = tx
                .query_row(
                    "SELECT old_kind,old_category FROM transfer_review_original WHERE entry_id=?1",
                    [posting],
                    |r| Ok((r.get(0)?, r.get(1)?)),
                )
                .map_err(|_| "Only two existing postings linked during review can be unlinked.")?;
            tx.execute(
                "UPDATE entries SET kind=?1,category=?2,transfer_ref=NULL WHERE id=?3",
                params![kind, category, posting],
            )?;
            tx.execute(
                "DELETE FROM transfer_review_original WHERE entry_id=?1",
                [posting],
            )?;
        }
        tx.commit()?;
        return Ok(json!({"unlinked":true}));
    }
    if left.peer.is_some()
        || (left.kind == "transfer" && !reserved(&left.category))
        || left.amount == 0
    {
        return Err("Select an ordinary nonzero posting.".into());
    }
    let opposite = left.amount.checked_neg().ok_or("Amount overflow")?;
    if cmd == "transfer_candidates" {
        let mut q=tx.prepare("SELECT e.id,e.date,a.name,e.payee,e.cents,e.category FROM entries e JOIN accounts a ON a.id=e.account_id
         WHERE e.id NOT IN (SELECT entry_id FROM entry_splits) AND e.account_id!=?1 AND e.cents=?2 AND (e.kind!='transfer' OR e.category IN ('Transfer / Savings','Transfer / Credit card payment')) AND e.transfer_ref IS NULL
         AND (?4!=?5 OR a.kind='Credit card') AND (?4!=?6 OR a.kind IN ('Savings','Everyday','Cash'))
         AND (e.category!=?5 OR (SELECT kind FROM accounts WHERE id=?1)='Credit card')
         AND (e.category!=?6 OR (SELECT kind FROM accounts WHERE id=?1) IN ('Savings','Everyday','Cash'))
         AND e.date BETWEEN date(?3,'-7 days') AND date(?3,'+7 days') ORDER BY abs(julianday(e.date)-julianday(?3)),e.id")?;
        let rows=q.query_map(params![account,opposite,left.day,left.category,CARD,SAVINGS],|r|Ok(json!({"id":r.get::<_,i64>(0)?,"date":r.get::<_,String>(1)?,"account":r.get::<_,String>(2)?,"payee":r.get::<_,String>(3)?,"cents":r.get::<_,i64>(4)?,"category":r.get::<_,String>(5)?})))?.collect::<rusqlite::Result<Vec<_>>>()?;
        return Ok(json!(rows));
    }
    let peer = get_i(v, "peer_id")?;
    link(&tx, account, id, peer, 7)?;
    tx.commit()?;
    Ok(json!({"linked":true}))
}
pub(crate) fn link(tx: &Connection, account: i64, id: i64, peer: i64, days: u32) -> Result<()> {
    let left = leg(tx, id)?;
    if left.account != account
        || (left.kind == "transfer" && !reserved(&left.category))
        || left.peer.is_some()
        || left.amount == 0
    {
        return Err("Choose an available posting.".into());
    }
    let opposite = left.amount.checked_neg().ok_or("Amount overflow")?;
    let right = leg(tx, peer)?;
    if right.account == account
        || right.amount != opposite
        || (right.kind == "transfer" && !reserved(&right.category))
        || right.peer.is_some()
        || (crate::date(&right.day)? - crate::date(&left.day)?)
            .num_days()
            .abs()
            > i64::from(days)
    {
        return Err("The selected postings are no longer a matching transfer pair.".into());
    }
    for (source, dest) in [(&left, &right), (&right, &left)] {
        if source.kind == "transfer" && reserved(&source.category) {
            let kind: String = tx.query_row(
                "SELECT kind FROM accounts WHERE id=?1",
                [dest.account],
                |r| r.get(0),
            )?;
            if source.amount >= 0
                || (source.category == CARD && kind != "Credit card")
                || (source.category == SAVINGS
                    && !matches!(kind.as_str(), "Savings" | "Everyday" | "Cash"))
            {
                return Err(
                    "The receiving account does not match the confirmed transfer purpose.".into(),
                );
            }
        }
    }
    set_pair(tx, id, peer)?;
    set_pair(tx, peer, id)?;
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{db, demo, dispatch, register};
    #[test]
    fn link_and_undo_preserve_amounts_original_categories_and_statement() {
        let mut c = db(":memory:").unwrap();
        demo(&mut c).unwrap();
        let post = |c: &mut Connection, id, n, day| {
            dispatch(c,json!({"command":"add_entry","id":id,"payee":"Fictional transfer","category":"Misc","amount":n,"date":day})).unwrap()["id"].as_i64().unwrap()
        };
        let a = post(&mut c, 1, "-35.00", "2027-01-30");
        let wrong = post(&mut c, 2, "35.00", "2027-02-15");
        let b = post(&mut c, 2, "35.00", "2027-02-02");
        dispatch(&mut c,json!({"command":"finish_statement","id":1,"start":"2027-01-01","end":"2027-01-31","opening":"2000","closing":"1965","cleared":[a]})).unwrap();
        let mut req = json!({"command":"link_transfer","id":1,"entry_id":a,"peer_id":wrong});
        assert!(command(&mut c, &req).is_err());
        req["peer_id"] = json!(b);
        command(&mut c, &req).unwrap();
        assert!(command(&mut c, &req).is_err());
        assert_eq!(register(&c, 1).unwrap()["balance"], 196500);
        assert_eq!(register(&c, 2).unwrap()["balance"], 507000);
        let budget = crate::report::command(
            &c,
            &json!({"command":"monthly_report","month":"2027-01-01"}),
        )
        .unwrap();
        assert_eq!(budget["spent"], 0);
        req["command"] = json!("unlink_transfer");
        command(&mut c, &req).unwrap();
        let row = &register(&c, 1).unwrap()["rows"][1];
        assert_eq!(row["Category"], "Misc");
        assert_eq!(row["Cleared"], "2027-01-31");
    }
}
