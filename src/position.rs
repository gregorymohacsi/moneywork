use crate::{Result, cents, date, get_i, get_str};
use rusqlite::{Connection, params};
use serde_json::{Value, json};
use std::collections::HashMap;

pub fn set_limit(c: &mut Connection, v: &Value) -> Result<Value> {
    let id = get_i(v, "id")?;
    let effective = get_str(v, "date")?;
    date(effective)?;
    let amount = cents(get_str(v, "amount")?)?;
    let tx = c.transaction()?;
    limit_review(&tx, id, effective, amount)?;
    save_limit(&tx, id, effective, amount)?;
    tx.commit()?;
    Ok(json!({"saved":true}))
}
pub fn limit_review(c: &Connection, id: i64, effective: &str, amount: i64) -> Result<Value> {
    date(effective)?;
    let (kind, opening): (String, String) = c.query_row(
        "SELECT kind,opening_date FROM accounts WHERE id=?1",
        [id],
        |r| Ok((r.get(0)?, r.get(1)?)),
    )?;
    if !matches!(kind.as_str(), "Revolving credit" | "Credit card")
        || amount < 0
        || effective < opening.as_str()
    {
        return Err(
            "Choose a credit account, a date on or after opening, and a nonnegative credit limit."
                .into(),
        );
    }
    let has: bool = c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE name='credit_limits' AND type='table')",
        [],
        |r| r.get(0),
    )?;
    let mut history = Vec::new();
    if has {
        let mut q = c.prepare(
            "SELECT effective,amount FROM credit_limits WHERE account_id=?1 ORDER BY effective",
        )?;
        for row in q.query_map([id], |r| Ok((r.get::<_, String>(0)?, r.get::<_, i64>(1)?)))? {
            history.push(row?);
        }
    }
    Ok(json!({"date":effective,"amount_cents":amount,"existing_limits":history}))
}
pub fn save_limit(tx: &Connection, id: i64, effective: &str, amount: i64) -> Result<()> {
    // Optional metadata. An existing money file can be browsed without creating a limits table.
    tx.execute_batch("CREATE TABLE IF NOT EXISTS credit_limits(account_id INTEGER NOT NULL REFERENCES accounts(id),effective TEXT NOT NULL,amount INTEGER NOT NULL CHECK(amount>=0),PRIMARY KEY(account_id,effective))")?;
    tx.execute("INSERT INTO credit_limits VALUES(?1,?2,?3) ON CONFLICT(account_id,effective) DO UPDATE SET amount=excluded.amount",params![id,effective,amount])?;
    Ok(())
}

// Book cash and net worth can have different sources for the same account.
// Keep incomplete evidence visible even when the signed amounts happen to sum to zero.
#[derive(Default, serde::Serialize)]
struct Coverage {
    accounts: usize,
    opening_only: usize,
    missing: usize,
    stale: usize,
    partial: usize,
    mismatch: usize,
    awaiting_statement: usize,
    oldest_evidence: Option<String>,
    oldest_stale: Option<String>,
}
impl Coverage {
    fn include(&mut self, evidence: &Value) {
        self.accounts += 1;
        self.mismatch += usize::from(evidence["mismatch"] == true);
        self.awaiting_statement += usize::from(evidence["awaiting_statement"] == true);
        let stale = evidence["status"] == "stale";
        match evidence["status"].as_str() {
            Some("no_dated_activity") => self.opening_only += 1,
            Some("missing") => self.missing += 1,
            Some("stale") => self.stale += 1,
            Some("partial_coverage" | "carried" | "check") => self.partial += 1,
            _ => {}
        }
        if let Some(day) = evidence["as_of"].as_str() {
            if self.oldest_evidence.as_deref().is_none_or(|d| day < d) {
                self.oldest_evidence = Some(day.into());
            }
            if stale && self.oldest_stale.as_deref().is_none_or(|d| day < d) {
                self.oldest_stale = Some(day.into());
            }
        }
    }
}

pub fn balances(c: &Connection, through: &str) -> Result<Value> {
    scoped_balances(c, through, None)
}

pub(crate) fn scoped_balances(
    c: &Connection,
    through: &str,
    scope: Option<&std::collections::BTreeSet<i64>>,
) -> Result<Value> {
    date(through)?;
    let mut limits = HashMap::<i64, i64>::new();
    if c.query_row(
        "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='credit_limits')",
        [],
        |r| r.get::<_, bool>(0),
    )? {
        let mut q=c.prepare("SELECT l.account_id,l.amount FROM credit_limits l WHERE l.effective=(SELECT MAX(effective) FROM credit_limits WHERE account_id=l.account_id AND effective<=?1)")?;
        for row in q.query_map([through], |r| Ok((r.get(0)?, r.get(1)?)))? {
            let (id, amount) = row?;
            limits.insert(id, amount);
        }
    }
    let mut balances = Vec::new();
    let mut recorded = 0i64;
    let mut valued = 0i64;
    let mut cash = 0i64;
    let mut cash_coverage = Coverage::default();
    let mut worth_coverage = Coverage::default();
    let (mut missing, mut carried, mut stale, mut check) = (0, 0, 0, 0);
    let mut q=c.prepare("SELECT a.id,a.name,a.kind,a.opening_cents,COALESCE(SUM(e.cents),0),a.opening_date FROM accounts a LEFT JOIN entries e ON e.account_id=a.id AND e.date<=?1 WHERE a.opening_date<=?1 GROUP BY a.id ORDER BY a.name")?;
    for row in q.query_map([through], |r| {
        Ok((
            r.get::<_, i64>(0)?,
            r.get::<_, String>(1)?,
            r.get::<_, String>(2)?,
            r.get::<_, i64>(3)?,
            r.get::<_, i64>(4)?,
            r.get::<_, String>(5)?,
        ))
    })? {
        let (id, name, kind, opening, movement, opened) = row?;
        if scope.is_some_and(|ids| !ids.contains(&id)) {
            continue;
        }
        let balance = opening
            .checked_add(movement)
            .ok_or("Account balance overflow")?;
        recorded = recorded.checked_add(balance).ok_or("Net worth overflow")?;
        let limit = limits.get(&id);
        let undrawn = limit.map(|n| (n + balance.min(0)).max(0));
        let mut line = json!({"id":id,"name":name,"kind":kind,"balance":balance,"limit":limit,"undrawn":undrawn});
        let fresh = crate::payday::freshness(c, id, through)?;
        let source = if fresh["evidence_date"].is_null() {
            "opening"
        } else if fresh["evidence_date"] == fresh["reconciled_through"] {
            "reconciliation"
        } else {
            "posting"
        };
        let mut register = json!({"status":fresh["status"],"source":source,"as_of":fresh["evidence_date"],
            "awaiting_statement":fresh["bank"]["after_export"].is_object(),
            "mismatch":!fresh["bank"].is_null() && !fresh["bank"]["after_export"].is_object() && fresh["bank"]["difference_cents"]!=0});
        if source == "opening" && matches!(kind.as_str(), "Property" | "Mortgage" | "Loan") {
            register["as_of"] = json!(opened);
            if (date(through)? - date(&opened)?).num_days() > 31 {
                register["status"] = json!("stale");
            }
        }
        if matches!(kind.as_str(), "Cash" | "Savings" | "Everyday") {
            cash = cash.checked_add(balance).ok_or("Cash balance overflow")?;
            cash_coverage.include(&register);
        }
        line["opening_date"] = json!(opened);
        line["register_evidence"] = register.clone();
        let mut evidence = register;
        let worth = if crate::valuation::eligible(&kind) {
            let basis = crate::valuation::basis(c, id, &kind, through, balance)?;
            match basis.state {
                "missing" => missing += 1,
                "stale" => stale += 1,
                "carried" => carried += 1,
                "check" => check += 1,
                _ => {}
            }
            line["valuation"] = json!(basis);
            if basis.state != "register" {
                evidence = json!({"source":"valuation","status":basis.state,
                    "as_of":line["valuation"]["snapshot"]["as_of"]});
            }
            basis.worth_cents
        } else {
            Some(balance)
        };
        if let Some(amount) = worth {
            valued = valued.checked_add(amount).ok_or("Valued balance overflow")?;
        }
        line["worth_cents"] = json!(worth);
        worth_coverage.include(&evidence);
        line["worth_evidence"] = evidence;
        balances.push(line);
    }
    // A linked principal credit is the transferred portion of a combined lender payment.
    // Only bridge the interval between dated legs; the adjustment never enters a register.
    // Only transfers internal to the selected accounts are neutral in a scoped report.
    let ids = scope.map(serde_json::to_string).transpose()?;
    let transit:i64=c.query_row("SELECT COALESCE(SUM(CASE WHEN src.date<=?1 THEN dest.cents ELSE -dest.cents END),0)
        FROM entries src JOIN entries dest ON dest.id=src.transfer_ref AND dest.transfer_ref=src.id
        WHERE src.cents<0 AND dest.cents>0 AND ((src.date<=?1 AND dest.date>?1) OR (dest.date<=?1 AND src.date>?1))
        AND (?2 IS NULL OR (src.account_id IN (SELECT value FROM json_each(?2))
                       AND dest.account_id IN (SELECT value FROM json_each(?2))))",params![through,ids],|r|r.get(0))?;
    let worth = if missing > 0 {
        None
    } else {
        Some(valued.checked_add(transit).ok_or("Net worth overflow")?)
    };
    Ok(json!({"balances":balances,"through":through,"currency":crate::currency::code(c)?,
        "recorded":recorded,"transit":transit,"worth":worth,
        "posted_cash":(cash_coverage.accounts>0).then_some(cash),
        "cash_coverage":cash_coverage,"worth_coverage":worth_coverage,
        "value_status":{"missing":missing,"carried":carried,"stale":stale,"check":check}}))
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{account, db, dispatch, register};

    #[test]
    fn transfer_legs_cross_month_end_in_either_order() {
        for (sent, received, bridge) in [
            ("2027-01-31", "2027-02-01", 8000),
            ("2027-02-01", "2027-01-31", -8000),
        ] {
            let mut c = db(":memory:").unwrap();
            let a = account(&c, "Everyday", "Everyday", "2027-01-12", 130000).unwrap();
            let b = account(&c, "Savings", "Savings", "2027-01-12", 60000).unwrap();
            dispatch(&mut c,json!({"command":"transfer","from":a,"to":b,"amount":"80","date":sent,"to_date":received})).unwrap();
            assert_eq!(register(&c, a).unwrap()["rows"][1]["Date"], sent);
            assert_eq!(register(&c, b).unwrap()["rows"][1]["Date"], received);
            let jan = dispatch(
                &mut c,
                json!({"command":"monthly_report","month":"2027-01-01"}),
            )
            .unwrap();
            assert_eq!(jan["transit"], bridge);
            assert_eq!(jan["worth"], 190000);
            assert_eq!(jan["spent"], 0);
            assert_eq!(balances(&c, "2027-02-01").unwrap()["transit"], 0);
            assert!(dispatch(&mut c,json!({"command":"transfer","from":a,"to":b,"amount":"80","date":sent,"to_date":"bad"})).is_err());
            assert_eq!(
                register(&c, a).unwrap()["rows"].as_array().unwrap().len(),
                2
            );
        }
    }
    #[test]
    fn undrawn_credit_follows_the_limit_in_effect_and_never_adds_to_worth() {
        let mut c = db(":memory:").unwrap();
        let a = account(&c, "Facility", "Revolving credit", "2027-01-12", -25000).unwrap();
        let ordinary = account(&c, "Everyday", "Everyday", "2027-01-12", 0).unwrap();
        let request = |id, date, amount| json!({"command":"set_credit_limit","id":id,"date":date,"amount":amount});
        assert!(dispatch(&mut c, request(ordinary, "2027-01-12", "1000")).is_err());
        assert!(dispatch(&mut c, request(a, "2027-01-11", "1000")).is_err());
        dispatch(&mut c, request(a, "2027-01-14", "1000")).unwrap();
        dispatch(&mut c, request(a, "2027-01-18", "200")).unwrap();
        for (day, undrawn) in [
            ("2027-01-12", Value::Null),
            ("2027-01-17", json!(75000)),
            ("2027-01-18", json!(0)),
        ] {
            let p = balances(&c, day).unwrap();
            let r = p["balances"]
                .as_array()
                .unwrap()
                .iter()
                .find(|b| b["id"] == a)
                .unwrap();
            assert_eq!(r["undrawn"], undrawn);
            assert_eq!(p["worth"], -25000);
        }
    }
}
