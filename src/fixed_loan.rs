use crate::{Result, date};
use chrono::Months;
use serde::{Deserialize, Serialize};

// Interest accrues for a full month before each payment. The due date anchors the schedule.
#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Terms {
    principal_cents: i64,
    annual_rate_bps: u32,
    term_months: u32,
    first_due: String,
    monthly_payment_cents: Option<i64>,
}

#[derive(Serialize, Debug)]
pub struct Payment {
    date: String,
    opening_cents: i64,
    interest_cents: i64,
    principal_cents: i64,
    payment_cents: i64,
    closing_cents: i64,
}

#[derive(Serialize, Debug)]
pub struct Projection {
    regular_payment_cents: i64,
    total_interest_cents: i64,
    total_paid_cents: i64,
    payments: Vec<Payment>,
}

fn interest(opening: i64, annual_bps: u32) -> Result<i64> {
    // Basis points / 10,000 / 12. Round positive interest half up each month.
    let numerator = i128::from(opening) * i128::from(annual_bps);
    Ok(i64::try_from((numerator + 60_000) / 120_000)?)
}

struct Split {
    interest: i64,
    principal: i64,
    payment: i64,
    closing: i64,
}

fn installment(opening: i64, rate: u32, regular: i64) -> Result<Option<Split>> {
    let interest = interest(opening, rate)?;
    if interest >= regular {
        return Ok(None);
    }
    let principal = opening.min(regular - interest);
    Ok(Some(Split {
        interest,
        principal,
        payment: principal
            .checked_add(interest)
            .ok_or("Payment exceeds the cents range")?,
        closing: opening - principal,
    }))
}

fn pays_off(terms: &Terms, regular: i64) -> Result<bool> {
    let mut opening = terms.principal_cents;
    for _ in 0..terms.term_months {
        let Some(row) = installment(opening, terms.annual_rate_bps, regular)? else {
            return Ok(false);
        };
        if row.closing == 0 {
            return Ok(true);
        }
        opening = row.closing;
    }
    Ok(false)
}

fn level_payment(terms: &Terms) -> Result<i64> {
    // Search cent amounts against the same rounded installments used by the table.
    let mut lower = 1;
    let mut upper = terms
        .principal_cents
        .checked_add(interest(terms.principal_cents, terms.annual_rate_bps)?)
        .ok_or("Balance plus interest exceeds the cents range")?;
    while lower < upper {
        let middle = lower + (upper - lower) / 2;
        if pays_off(terms, middle)? {
            upper = middle;
        } else {
            lower = middle + 1;
        }
    }
    Ok(lower)
}

pub fn calculate(terms: Terms) -> Result<Projection> {
    if terms.principal_cents <= 0 || !(1..=1200).contains(&terms.term_months) {
        return Err("Enter a positive principal and a term of 1 to 1200 months.".into());
    }
    let first = date(&terms.first_due)?;
    let regular = match terms.monthly_payment_cents {
        Some(n) if n > 0 => n,
        Some(_) => return Err("The specified monthly payment must be positive.".into()),
        None => level_payment(&terms)?,
    };
    let mut result = Projection {
        regular_payment_cents: regular,
        total_interest_cents: 0,
        total_paid_cents: 0,
        payments: Vec::new(),
    };
    let mut opening = terms.principal_cents;
    for month in 0..terms.term_months {
        let row = installment(opening, terms.annual_rate_bps, regular)?
            .ok_or("This payment does not reduce principal after monthly interest.")?;
        let due = first
            .checked_add_months(Months::new(month))
            .ok_or("Due date outside the supported range")?;
        result.total_interest_cents = result
            .total_interest_cents
            .checked_add(row.interest)
            .ok_or("Interest total exceeds the cents range")?;
        result.total_paid_cents = result
            .total_paid_cents
            .checked_add(row.payment)
            .ok_or("Payment total exceeds the cents range")?;
        result.payments.push(Payment {
            date: due.to_string(),
            opening_cents: opening,
            interest_cents: row.interest,
            principal_cents: row.principal,
            payment_cents: row.payment,
            closing_cents: row.closing,
        });
        opening = row.closing;
        if opening == 0 {
            return Ok(result);
        }
    }
    Err("The specified payment leaves a balance at the end of the term.".into())
}

#[cfg(test)]
mod tests {
    use super::*;

    fn terms(p: i64, bps: u32, months: u32, payment: Option<i64>) -> Terms {
        Terms {
            principal_cents: p,
            annual_rate_bps: bps,
            term_months: months,
            first_due: "2028-01-31".into(),
            monthly_payment_cents: payment,
        }
    }
    #[test]
    fn stated_payment_splits_and_reduces_final_debit() {
        // NZD 1000 at 1% monthly: 10 interest, 500 principal; then 5 interest, 500 principal.
        let r = calculate(terms(100000, 1200, 2, Some(51000))).unwrap();
        assert_eq!((r.total_paid_cents, r.total_interest_cents), (101500, 1500));
        let rows: Vec<_> = r
            .payments
            .iter()
            .map(|p| {
                (
                    p.interest_cents,
                    p.principal_cents,
                    p.payment_cents,
                    p.closing_cents,
                )
            })
            .collect();
        assert_eq!(
            rows,
            vec![(1000, 50000, 51000, 50000), (500, 50000, 50500, 0)]
        );
    }
    #[test]
    fn zero_rate_cent_remainder_and_dates() {
        let r = calculate(terms(10000, 0, 3, None)).unwrap();
        assert_eq!(
            (
                r.regular_payment_cents,
                r.total_interest_cents,
                r.total_paid_cents
            ),
            (3334, 0, 10000)
        );
        assert_eq!(
            r.payments
                .iter()
                .map(|p| (p.date.as_str(), p.payment_cents))
                .collect::<Vec<_>>(),
            vec![
                ("2028-01-31", 3334),
                ("2028-02-29", 3334),
                ("2028-03-31", 3332)
            ]
        );
    }
    #[test]
    fn rounded_level_payment_and_half_cent() {
        let r = calculate(terms(100000, 1200, 2, None)).unwrap();
        assert_eq!(r.regular_payment_cents, 50751);
        assert_eq!(r.payments[1].opening_cents, 50249);
        assert_eq!(r.payments[1].interest_cents, 502);
        assert_eq!(
            calculate(terms(50, 1200, 1, None))
                .unwrap()
                .regular_payment_cents,
            51
        );
    }
    #[test]
    fn rejects_interest_only_short_term_and_invalid_inputs() {
        for v in [
            terms(100000, 1200, 2, Some(1000)),
            terms(100000, 1200, 2, Some(2500)),
            terms(0, 0, 2, None),
            terms(1, 0, 0, None),
            terms(1, 0, 1201, None),
            terms(100, 0, 2, Some(0)),
            terms(i64::MAX, 1200, 2, None),
        ] {
            assert!(calculate(v).is_err());
        }
    }
}
