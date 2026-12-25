//! **The legs of a passage** (doc 53 unit CL.53), from `hulls` of `port.fleet`: where each ends and when she
//! gets there, for every ship on the player's list that is on her passage or has stopped on the way. A
//! captain needs no seat on the bridge for it. The twins are the web's `voyageLegs.ts` and Unity's
//! `TacSimVoyageLegs`, and `web/src/lib/fixtures/voyage_legs_words.json` holds the three to the same words.
//! The strip of the ship that the player is aboard is [`voyage_strip`](super::voyage_strip).

use serde_json::Value;

use super::desk::{Clock, UNKNOWN, rows_of, word};
use super::port_feeds::SectionView;
use super::render::clean;
use super::voyage_strip::arrives_in;

/// No hint says that something on the way holds her, so she is asked for again this long after the end of a
/// leg was due.
const MOVED_ON_SECS: i64 = 60;

/// A line, and whether it warns.
pub type LegLine = (String, bool);

/// A title for each ship with something to tell, and her lines below it. None for one at a berth.
#[must_use]
pub fn lines(view: &SectionView, now: i64) -> Vec<LegLine> {
    let SectionView::Data(section) = view else {
        return Vec::new();
    };
    let clock = Clock::of(section, now);
    let of_ship = |row: &Value| {
        let mut lines = passage(&row["voyage"], &clock);
        if !lines.is_empty() {
            let (name, id) = (word(row, "hull_name"), word(row, "hull_id"));
            lines.insert(0, (format!("The passage of the {name} ({id})"), false));
        }
        lines
    };
    rows_of(section.data()).flat_map(of_ship).collect()
}

fn passage(voyage: &Value, clock: &Clock) -> Vec<LegLine> {
    let why = voyage["stopped_text"].as_str();
    let mut lines = Vec::new();
    if let Some(why) = why {
        lines.push((format!("Her passage stopped: {}", clean(why)), true));
        let until = "She goes no further until she is towed in or staff place her.";
        lines.push((until.to_owned(), false));
    }
    let Some(legs) = voyage["legs"].as_array() else {
        lines.push(("The legs of her passage are unknown.".to_owned(), false));
        return lines;
    };
    let ends = |leg: &Value| match leg["is_done"].as_bool() {
        None => format!("whether she has passed it is {UNKNOWN}"),
        Some(true) => "passed".to_owned(),
        Some(false) if why.is_some() => "not reached".to_owned(),
        Some(false) => {
            let left = clock.to_ic(&leg["due_ic"]);
            arrives_in(left.map(|left| u64::try_from(left).unwrap_or(0)))
        }
    };
    lines.extend(legs.iter().zip(1..).map(|(leg, at)| {
        let to = word(leg, "to_name");
        (format!("Leg {at} to {to}: {}", ends(leg)), false)
    }));
    lines
}

/// The last moment, by the real clock, at which the end of a leg had passed and the ships are to be asked for
/// again: `None` while there is none since the answer.
#[must_use]
pub fn ran_out(view: &SectionView, now: i64) -> Option<i64> {
    let SectionView::Data(section) = view else {
        return None;
    };
    let read = section.frame()["now_utc"].as_i64()?;
    let clock = Clock::of(section, read);
    let legs = rows_of(section.data())
        .filter_map(|row| row["voyage"]["legs"].as_array())
        .flatten();
    let ends = legs.filter_map(|leg| clock.to_ic(&leg["due_ic"]));
    ends.filter(|left| *left > 0)
        .map(|left| read.saturating_add(left).saturating_add(MOVED_ON_SECS))
        .filter(|at| *at <= now)
        .max()
}

#[cfg(test)]
mod tests;
