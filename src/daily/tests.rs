use super::*;
use crate::forecast;

fn event(day: u32, cents: i64) -> Event {
    Event {
        name: format!("Charge {day}"),
        date: format!("2028-02-{day:02}"),
        cents,
    }
}
// Independent reference, retaining the original ordered day-by-day scan.
fn original(opening: i64, events: &[Event], overlay: &[Event]) -> Vec<Day> {
    let mut balance = opening;
    (1..=29)
        .map(|i| {
            let date = format!("2028-02-{i:02}");
            let values: Vec<_> = events
                .iter()
                .chain(overlay)
                .filter(|e| e.date == date)
                .cloned()
                .collect();
            for e in &values {
                balance = balance.checked_add(e.cents).unwrap();
            }
            Day {
                date,
                balance,
                events: values,
            }
        })
        .collect()
}

#[test]
fn same_balance_does_not_mask_a_changed_payee_or_order() {
    let _session = Session::start();
    let mut events = vec![
        event(6, -125),
        event(9, 700),
        event(9, -250),
        event(15, -2281),
    ];
    let project =
        |entries: &[Event]| forecast(50000, "2028-02-01", "2028-02-29", entries, &[]).unwrap();
    let _ = project(&events);
    events.swap(1, 2);
    events[0].name = "Reclassified".into();
    assert_eq!(project(&events), original(50000, &events, &[]));
    RECENT.with(|v| assert_eq!(v.borrow().as_ref().unwrap().reused, 27));
    events[1].cents += 100;
    events[3].cents -= 100;
    assert_eq!(project(&events), original(50000, &events, &[]));
    RECENT.with(|v| assert_eq!(v.borrow().as_ref().unwrap().reused, 27 + 22));
}

#[test]
fn incremental_equals_full_after_repeated_edits_and_new_openings() {
    let _session = Session::start();
    let mut events: Vec<_> = (0..120)
        .map(|i| event(1 + i * 13 % 29, (i as i64 * 397) % 7000 - 3333))
        .collect();
    for i in 0..160 {
        let opening = 170000 + i / 9;
        let overlay = vec![event(29, i), event(4, -121), event(15, 12345)];
        let idx = i as usize * 37 % events.len();
        match i % 4 {
            0 => events[idx].cents += 65,
            1 => events[idx].date = event(1 + i as u32 % 29, 0).date,
            2 => events.push(event(1 + i as u32 % 29, -i)),
            _ => {
                events.remove(idx);
            }
        }
        assert_eq!(
            forecast(opening, "2028-02-01", "2028-02-29", &events, &overlay).unwrap(),
            original(opening, &events, &overlay)
        );
    }
}
#[test]
fn overflow_is_checked_in_original_order_even_if_the_net_is_zero() {
    let _session = Session::start();
    let mut rows = [event(1, -1), event(1, 1)];
    assert!(forecast(i64::MAX, "2028-02-01", "2028-02-02", &rows, &[]).is_ok());
    rows.reverse();
    assert!(forecast(i64::MAX, "2028-02-01", "2028-02-02", &rows, &[]).is_err());
    assert!(forecast(i64::MIN, "2028-02-01", "2028-02-02", &[], &[event(1, -1)]).is_err());
}
