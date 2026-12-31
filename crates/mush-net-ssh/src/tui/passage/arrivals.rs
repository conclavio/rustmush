//! **When a ship is to be there** (doc 54 unit DP.2): the choices of `port.passage`, and what a later arrival saves.
//! The twins are the web's `arrivals.ts` and Unity's, and `fixtures/passage.json` has the same words for all three.
//! The terminal says every hour in UTC, for nobody here knows the player's own time.

use serde_json::Value;

use super::there_words;

/// The arrivals that can be named for a voyage whose load nobody knows yet, after the soonest.
pub const LATER_ARRIVALS: [&str; 4] = ["+4h", "+6h", "+8h", "+10h"];

/// One arrival that a captain can choose, for the weight that she leaves with.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Arrival {
    /// What `arrive=` takes, or nothing for the soonest.
    pub arrive: String,
    /// The soonest one on what is aboard, or on a full tank where the soonest of all takes more than that.
    fits: bool,
    ic_secs: i64,
    /// The same by the player's own clock.
    real_secs: i64,
    burn_t: i64,
    crew_days: i64,
    tank_short_t: i64,
    stores_short_days: i64,
}

impl Arrival {
    /// `arrivals` of a passage.
    pub fn list(passage: &Value, rate: i64) -> Vec<Arrival> {
        let rows = passage["arrivals"].as_array().into_iter().flatten();
        let read = |row: &Value| {
            let number = |key: &str| row[key].as_i64();
            let ic_secs = number("total_ic_secs")?;
            Some(Arrival {
                arrive: row["arrive"].as_str().unwrap_or_default().to_owned(),
                fits: row["fits"] == true,
                ic_secs,
                real_secs: ic_secs / rate,
                burn_t: number("burn_t")?,
                crew_days: number("crew_days")?,
                tank_short_t: number("tank_short_t").unwrap_or(0),
                stores_short_days: number("stores_short_crew_days").unwrap_or(0),
            })
        };
        rows.filter_map(read).collect()
    }

    /// What the row that fits is on.
    fn on_what(&self) -> &'static str {
        if self.tank_short_t > 0 {
            "On a full tank"
        } else {
            "On the fuel aboard"
        }
    }

    /// `8 h: 31 t, 8 d, there 07:10 UTC`, and what is short for it.
    #[must_use]
    pub fn words(&self, now_utc: i64) -> String {
        let name = if self.fits {
            self.on_what().to_owned()
        } else {
            arrival_name(&self.arrive)
        };
        let (there, day) = there_words(now_utc, now_utc.saturating_add(self.real_secs));
        let day = if day == "today" {
            String::new()
        } else {
            format!(" {day}")
        };
        let short = [(self.tank_short_t, "t"), (self.stores_short_days, "d")];
        let short = short.iter().filter(|(count, _)| *count > 0);
        let short: Vec<_> = short
            .map(|(count, unit)| format!("{count} {unit}"))
            .collect();
        let short = if short.is_empty() {
            String::new()
        } else {
            format!(", {} short", short.join(" and "))
        };
        format!(
            "{name}: {} t, {} d, there {there}{day}{short}",
            self.burn_t, self.crew_days
        )
    }

    /// What is enough for her when she is short of something, of the row that fits.
    pub fn fits_words(rows: &[Arrival], now_utc: i64) -> Option<String> {
        let it = rows.iter().find(|row| row.fits)?;
        let (there, day) = there_words(now_utc, now_utc.saturating_add(it.real_secs));
        Some(format!(
            "{} she is there about {there} {day}: {} t of fuel and {} d of provisions.",
            it.on_what(),
            it.burn_t,
            it.crew_days
        ))
    }
}

/// `8 h` for `+8h`, `1 h 30 min` for `+90m`, `Soonest` for nothing, and an hour as it stands.
#[must_use]
pub fn arrival_name(arrive: &str) -> String {
    if arrive.is_empty() {
        return "Soonest".to_owned();
    }
    let span = arrive.strip_prefix('+').and_then(|span| {
        let hours = span.strip_suffix('h').map(|count| (count, 60));
        let (count, unit) = hours.or_else(|| Some((span.strip_suffix('m')?, 1)))?;
        Some(count.parse::<i64>().ok()?.saturating_mul(unit))
    });
    match span.map(|minutes| (minutes / 60, minutes % 60)) {
        None => format!("There at {arrive} UTC"),
        Some((0, rest)) => format!("{rest} min"),
        Some((hours, 0)) => format!("{hours} h"),
        Some((hours, rest)) => format!("{hours} h {rest} min"),
    }
}

/// `Two hours more saves 42 t of fuel.`: the first choice an hour or more after this passage, or nothing when it saves
/// nothing.
#[must_use]
pub fn saves_words(
    rows: &[Arrival],
    ic_secs: Option<i64>,
    burn_t: Option<i64>,
    rate: i64,
) -> String {
    let saves = || {
        let (secs, burn) = (ic_secs?, burn_t?);
        let minutes = |row: &Arrival| (row.ic_secs - secs + 30 * rate).div_euclid(60 * rate);
        let later = rows.iter().find(|row| !row.fits && minutes(row) >= 60)?;
        let saved = Some(burn - later.burn_t).filter(|saved| *saved > 0)?;
        let more = minutes(later);
        let hours = (more + 30) / 60;
        let words = match hours {
            1 => "one hour".to_owned(),
            2 => "two hours".to_owned(),
            3 => "three hours".to_owned(),
            4 => "four hours".to_owned(),
            hours => format!("{hours} hours"),
        };
        let line = if more == hours * 60 {
            words
        } else {
            format!("about {words}")
        };
        let (first, rest) = line.split_at(1);
        let first = first.to_uppercase();
        Some(format!("{first}{rest} more saves {saved} t of fuel."))
    };
    saves().unwrap_or_default()
}
