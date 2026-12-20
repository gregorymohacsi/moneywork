//! National NZ observed holidays for a Monday–Friday working week.
//! https://www.employment.govt.nz/leave-and-holidays/public-holidays/public-holidays-and-anniversary-dates
//! Te Kāhui o Matariki Public Holiday Act 2022, schedule 1.
use crate::Result;
use chrono::{Datelike, Duration, NaiveDate};

fn holiday(day: NaiveDate) -> bool {
    const MATARIKI: [u32; 31] = [
        624, 714, 628, 620, 710, 625, 714, 706, 621, 711, 702, 624, 707, 629, 718, 710, 625, 715,
        706, 719, 711, 703, 624, 707, 629, 719, 703, 625, 715, 630, 621,
    ];
    let y = day.year();
    let wd = day.weekday().num_days_from_monday();
    if wd >= 5 {
        return true;
    }
    let md = day.month() * 100 + day.day();
    if MATARIKI[(y - 2022) as usize] == md {
        return true;
    }
    match md {
        101 | 102 | 1225 | 1226 | 206 | 425 => true,
        103 | 104 | 1227 | 1228 => wd <= 1,
        207 | 208 | 426 | 427 | 601..=607 | 1022..=1028 => wd == 0,
        320..=426 => {
            // Gregorian Easter (Meeus/Jones/Butcher).
            let a = y % 19;
            let b = y / 100;
            let c = y % 100;
            let h = (19 * a + b - b / 4 - (b - (b + 8) / 25 + 1) / 3 + 15) % 30;
            let l = (32 + 2 * (b % 4) + 2 * (c / 4) - h - c % 4) % 7;
            let n = h + l - 7 * ((a + 11 * h + 22 * l) / 451) + 114;
            let sunday = NaiveDate::from_ymd_opt(y, (n / 31) as u32, (n % 31 + 1) as u32).unwrap();
            matches!((day - sunday).num_days(), -2 | 1)
        }
        _ => false,
    }
}

pub fn adjust(mut day: NaiveDate, direction: i32) -> Result<NaiveDate> {
    if direction == 0 {
        return Ok(day);
    }
    loop {
        if !(2022..=2052).contains(&day.year()) {
            return Err(
                "NZ national dates cover 2022–2052. Choose Scheduled dates for other years.".into(),
            );
        }
        if !holiday(day) {
            return Ok(day);
        }
        day += Duration::days(direction.into());
    }
}

#[test]
fn observed_days() {
    for (due, previous, next) in [
        ("2026-04-03", "2026-04-02", "2026-04-07"),
        ("2027-02-06", "2027-02-05", "2027-02-09"),
        ("2027-04-25", "2027-04-23", "2027-04-27"),
        ("2027-06-25", "2027-06-24", "2027-06-28"),
        ("2027-12-25", "2027-12-24", "2027-12-29"),
        ("2028-01-02", "2027-12-31", "2028-01-05"),
        ("2031-10-27", "2031-10-24", "2031-10-28"),
    ] {
        for (dir, want) in [(-1, previous), (1, next), (0, due)] {
            assert_eq!(
                adjust(crate::date(due).unwrap(), dir).unwrap().to_string(),
                want
            );
        }
    }
}
