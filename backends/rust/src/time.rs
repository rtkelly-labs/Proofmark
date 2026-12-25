//! RFC 3339 times, which the protocol writes and `std` does not.

use std::time::{Duration, SystemTime, UNIX_EPOCH};

const DAY: i64 = 86_400;

/// A time as `2024-01-31T10:00:00.5Z`; `None` outside the years 1 to 9999, which a claim's timestamps span.
pub(crate) fn write(time: SystemTime) -> Option<String> {
    let (seconds, nanos) = match time.duration_since(UNIX_EPOCH) {
        Ok(after) => (i64::try_from(after.as_secs()).ok()?, after.subsec_nanos()),
        Err(before) => {
            let before = before.duration();
            let whole = -i64::try_from(before.as_secs()).ok()?;
            if before.subsec_nanos() == 0 {
                (whole, 0)
            } else {
                (whole - 1, 1_000_000_000 - before.subsec_nanos())
            }
        }
    };
    let (year, month, day) = civil(seconds.div_euclid(DAY));
    let clock = seconds.rem_euclid(DAY);
    (1..=9999).contains(&year).then(|| format!("{year:04}-{month:02}-{day:02}T{:02}:{:02}:{:02}.{nanos:09}Z", clock / 3600, clock / 60 % 60, clock % 60))
}

/// Reads a time in UTC, as the engine writes it, or with an offset.
pub(crate) fn read(text: &str) -> Option<SystemTime> {
    let number = |from: usize, to: usize| text.get(from..to)?.parse::<i64>().ok();
    let days = days(number(0, 4)?, number(5, 7)?, number(8, 10)?);
    let mut seconds = days * DAY + number(11, 13)? * 3600 + number(14, 16)? * 60 + number(17, 19)?;
    let rest = text.get(19..)?;
    let zone = rest.find(['Z', '+', '-'])?;
    let nanos: u32 = if zone > 1 { format!("{:0<9.9}", &rest[1..zone]).parse().ok()? } else { 0 };
    if !rest.ends_with('Z') {
        let offset = rest.get(zone + 1..zone + 3)?.parse::<i64>().ok()? * 3600 + rest.get(zone + 4..zone + 6)?.parse::<i64>().ok()? * 60;
        seconds -= if rest.as_bytes()[zone] == b'-' { -offset } else { offset };
    }
    let whole = Duration::from_secs(seconds.unsigned_abs());
    let start = if seconds < 0 { UNIX_EPOCH.checked_sub(whole)? } else { UNIX_EPOCH.checked_add(whole)? };
    start.checked_add(Duration::from_nanos(u64::from(nanos)))
}

/// Days since 1970-01-01, counting years from March so a leap day is a year's last.
fn days(year: i64, month: i64, day: i64) -> i64 {
    let year = if month <= 2 { year - 1 } else { year };
    let of_year = (153 * ((month + 9) % 12) + 2) / 5 + day - 1;
    365 * year + year.div_euclid(4) - year.div_euclid(100) + year.div_euclid(400) + of_year - 719_468
}

fn civil(day: i64) -> (i64, i64, i64) {
    let day = day + 719_468;
    let era = day.div_euclid(146_097);
    let of_era = day.rem_euclid(146_097);
    let year = (of_era - of_era / 1460 + of_era / 36_524 - of_era / 146_096) / 365;
    let of_year = of_era - (365 * year + year / 4 - year / 100);
    let month = (5 * of_year + 2) / 153;
    let (date, month) = (of_year - (153 * month + 2) / 5 + 1, if month < 10 { month + 3 } else { month - 9 });
    (year + era * 400 + i64::from(month <= 2), month, date)
}

#[cfg(test)]
mod tests {
    use super::{read, write};

    #[test]
    fn writes_what_it_reads() {
        for text in [
            "1970-01-01T00:00:00.000000000Z",
            "2024-02-29T23:59:59.500000000Z",
            "1969-12-31T23:59:59.250000000Z",
            "0001-01-01T00:00:00.000000000Z",
            "2000-03-01T00:00:00.000000001Z",
            "9999-12-31T23:59:59.999999999Z",
        ] {
            assert_eq!(write(read(text).unwrap()).unwrap(), text);
        }
    }

    #[test]
    fn reads_offsets_and_short_fractions() {
        assert_eq!(write(read("2024-01-01T01:30:00.5+01:30").unwrap()).unwrap(), "2024-01-01T00:00:00.500000000Z");
        assert_eq!(write(read("2023-12-31T23:00:00-01:00").unwrap()).unwrap(), "2024-01-01T00:00:00.000000000Z");
        assert_eq!(read("soon"), None);
    }
}
