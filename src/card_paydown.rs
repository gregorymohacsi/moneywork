//! Side-effect free estimates. The first payment date anchors all later dates.
//! No fees, further purchases, grace period, cash rates or trailing interest.
use crate::{Result, date};
use chrono::{Months, NaiveDate};
use serde::{Deserialize, Serialize};

const MAX_CENTS: i64 = 99_999_999_999;
const LIMIT: u32 = 600;

#[derive(Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Terms {
    balance_cents: i64,
    annual_rate_bps: u32,
    as_of: String,
    first_due: String,
    payment: Payment,
    extra_cents: i64,
    upfront_cents: i64,
}

#[derive(Deserialize)]
#[serde(tag = "mode", rename_all = "snake_case", deny_unknown_fields)]
enum Payment {
    Fixed { monthly_cents: i64 },
    Minimum { percent_bps: u32, floor_cents: i64 },
}

#[derive(Serialize, Debug)]
struct Row {
    date: NaiveDate,
    opening: i64,
    interest: i64,
    paid: i64,
    closing: i64,
}

#[derive(Serialize, Debug)]
struct Plan {
    upfront: i64,
    rows: Vec<Row>,
    // Do not present a partial sum as interest to payoff.
    total_interest: Option<i64>,
    total_paid: Option<i64>,
    payoff: Option<NaiveDate>,
}

#[derive(Serialize, Debug)]
struct Alternative {
    extra: i64,
    first: i64,
    payoff: Option<NaiveDate>,
    interest: Option<i64>,
    saved: Option<i64>,
}

#[derive(Serialize, Debug)]
pub struct Comparison {
    regular: Plan,
    accelerated: Plan,
    interest_saved: Option<i64>,
    payments_saved: Option<usize>,
    options: Vec<Alternative>,
}

// Products such as balance * basis points * days are wider than cents.
fn portion(balance: i64, rate: u32, days: i64, denominator: i128) -> i64 {
    let n = i128::from(balance) * i128::from(rate) * i128::from(days);
    ((n + denominator / 2) / denominator) as i64
}

fn project(t: &Terms, start: NaiveDate, due: NaiveDate, upfront: i64, extra: i64) -> Result<Plan> {
    let mut rows = Vec::new();
    let mut opening = t.balance_cents - upfront;
    let mut last = start;
    let mut sum = 0;
    for i in 0..LIMIT {
        if opening == 0 {
            break;
        }
        let day = due
            .checked_add_months(Months::new(i))
            .ok_or("Payment date out of range.")?;
        let interest = portion(
            opening,
            t.annual_rate_bps,
            (day - last).num_days(),
            365 * 10_000,
        );
        let owing = opening + interest;
        let ordinary = match t.payment {
            Payment::Fixed { monthly_cents } => monthly_cents,
            // Use the pre-interest opening balance as the statement proxy.
            Payment::Minimum {
                percent_bps,
                floor_cents,
            } => floor_cents.max(portion(opening, percent_bps, 1, 10_000)),
        };
        let paid = owing.min(ordinary + extra);
        let closing = owing - paid;
        rows.push(Row {
            date: day,
            opening,
            interest,
            paid,
            closing,
        });
        last = day;
        sum += interest;
        opening = closing;
        // Bound runaway negative amortisation. A single long month alone
        // isn't evidence that a payment can never clear the debt.
        if opening > MAX_CENTS * 100 {
            break;
        }
    }
    let done = opening == 0;
    Ok(Plan {
        upfront,
        rows,
        total_interest: done.then_some(sum),
        total_paid: done.then_some(t.balance_cents + sum),
        payoff: done.then_some(last),
    })
}

pub fn calculate(t: Terms) -> Result<Comparison> {
    let start = date(&t.as_of)?;
    let due = date(&t.first_due)?;
    if !(1..=62).contains(&(due - start).num_days())
        || due
            .checked_add_months(Months::new(LIMIT - 1))
            .is_none_or(|d| d.to_string().len() != 10)
    {
        return Err("Choose a first payment 1 to 62 days after the balance date.".into());
    }
    if !(1..=MAX_CENTS).contains(&t.balance_cents)
        || t.annual_rate_bps > 10_000
        || !(0..=MAX_CENTS).contains(&t.extra_cents)
        || !(0..=t.balance_cents).contains(&t.upfront_cents)
    {
        return Err("Check the balance, annual rate (0–100%) and extra payments. The upfront amount cannot exceed the balance.".into());
    }
    match t.payment {
        Payment::Fixed { monthly_cents } if (1..=MAX_CENTS).contains(&monthly_cents) => (),
        Payment::Minimum {
            percent_bps,
            floor_cents,
        } if (1..=10_000).contains(&percent_bps) && (1..=MAX_CENTS).contains(&floor_cents) => (),
        _ => {
            return Err(
                "Enter a positive monthly payment or a minimum percentage and fixed floor.".into(),
            );
        }
    }
    let regular = project(&t, start, due, 0, 0)?;
    let accelerated = project(&t, start, due, t.upfront_cents, t.extra_cents)?;
    let interest_saved = regular
        .total_interest
        .zip(accelerated.total_interest)
        .map(|(a, b)| a - b);
    let payments_saved = interest_saved.map(|_| regular.rows.len() - accelerated.rows.len());
    // Offer round amounts scaled to the balance. All include the same upfront payment.
    let step = match t.balance_cents {
        0..=99_999 => 1_000,
        100_000..=999_999 => 5_000,
        1_000_000..=4_999_999 => 10_000,
        _ => 50_000,
    };
    let mut amounts = vec![0, step, step * 2, step * 4, step * 8, t.extra_cents];
    amounts.sort_unstable();
    amounts.dedup();
    let mut options = Vec::new();
    for extra in amounts {
        let plan = project(&t, start, due, t.upfront_cents, extra)?;
        options.push(Alternative {
            extra,
            first: plan.rows.first().map_or(0, |r| r.paid),
            payoff: plan.payoff,
            interest: plan.total_interest,
            saved: regular
                .total_interest
                .zip(plan.total_interest)
                .map(|(a, b)| a - b),
        });
    }
    Ok(Comparison {
        options,
        regular,
        accelerated,
        interest_saved,
        payments_saved,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    fn example() -> Terms {
        Terms {
            balance_cents: 100_000,
            annual_rate_bps: 1200,
            as_of: "2027-01-01".into(),
            first_due: "2027-02-01".into(),
            payment: Payment::Fixed {
                monthly_cents: 25_000,
            },
            extra_cents: 5_000,
            upfront_cents: 0,
        }
    }
    #[test]
    fn payments_reconcile_and_last_is_capped() {
        let c = calculate(example()).unwrap();
        assert_eq!(c.regular.rows[0].interest, 1019);
        assert_eq!(c.regular.rows[0].closing, 76_019);
        assert_eq!(c.payments_saved, Some(1));
        let selected = c.options.iter().find(|x| x.extra == 5000).unwrap();
        assert_eq!(selected.saved, c.interest_saved);
        assert_eq!(selected.payoff, c.accelerated.payoff);
        assert_eq!(selected.first, 30000);
        for p in [&c.regular, &c.accelerated] {
            assert_eq!(p.rows.last().unwrap().closing, 0);
            assert_eq!(
                p.total_paid.unwrap(),
                p.upfront + p.rows.iter().map(|r| r.paid).sum::<i64>()
            );
            assert_eq!(
                p.total_interest.unwrap(),
                p.rows.iter().map(|r| r.interest).sum::<i64>()
            );
        }
        assert_eq!(
            c.interest_saved,
            Some(c.regular.total_paid.unwrap() - c.accelerated.total_paid.unwrap())
        );
    }
    #[test]
    fn january_anchor_survives_leap_day_and_zero_interest() {
        let mut t = example();
        t.as_of = "2028-01-01".into();
        t.first_due = "2028-01-31".into();
        t.annual_rate_bps = 0;
        t.upfront_cents = 10_000;
        let c = calculate(t).unwrap();
        assert_eq!(c.accelerated.rows[1].date.to_string(), "2028-02-29");
        assert_eq!(c.accelerated.payoff.unwrap().to_string(), "2028-03-31");
        assert_eq!(c.accelerated.total_paid, Some(100_000));
        assert_eq!(c.interest_saved, Some(0));
    }
    #[test]
    fn immediate_payoff_and_small_payment_are_distinct() {
        let mut t = example();
        t.upfront_cents = t.balance_cents;
        let c = calculate(t).unwrap();
        assert!(c.accelerated.rows.is_empty());
        assert_eq!(c.accelerated.payoff.unwrap().to_string(), "2027-01-01");
        assert_eq!(c.interest_saved, c.regular.total_interest);
        let mut t = example();
        t.payment = Payment::Fixed { monthly_cents: 1 };
        let c = calculate(t).unwrap();
        assert!(
            c.regular.total_paid.is_none()
                && c.interest_saved.is_none()
                && c.payments_saved.is_none()
        );
        assert!(c.accelerated.payoff.is_some());
    }
    #[test]
    fn minimum_declines_to_floor_and_never_overpays() {
        let mut t = example();
        t.payment = Payment::Minimum {
            percent_bps: 300,
            floor_cents: 1000,
        };
        let c = calculate(t).unwrap();
        assert_eq!(c.regular.rows[0].paid, 3000);
        assert_eq!(c.regular.rows[1].paid, 2941);
        assert!(c.regular.rows.iter().any(|r| r.paid == 1000));
        assert!(c.regular.rows.last().unwrap().paid <= 1000);
        assert!(c.interest_saved.unwrap() > 0);
    }
    #[test]
    fn negative_overpayment_invalid_rate_dates_and_missing_floor_rejected() {
        let mut t = example();
        t.extra_cents = -1;
        assert!(calculate(t).is_err());
        let mut t = example();
        t.upfront_cents = 100_001;
        assert!(calculate(t).is_err());
        let mut t = example();
        t.annual_rate_bps = 10001;
        assert!(calculate(t).is_err());
        let mut t = example();
        t.first_due = t.as_of.clone();
        assert!(calculate(t).is_err());
        let mut t = example();
        t.payment = Payment::Minimum {
            percent_bps: 100,
            floor_cents: 0,
        };
        assert!(calculate(t).is_err());
    }
    #[test]
    fn identical_scenarios_and_half_cent_rounding() {
        assert_eq!(portion(50, 100, 1, 10_000), 1);
        let mut t = example();
        t.extra_cents = 0;
        let c = calculate(t).unwrap();
        assert_eq!(c.interest_saved, Some(0));
        assert_eq!(c.payments_saved, Some(0));
    }
}
