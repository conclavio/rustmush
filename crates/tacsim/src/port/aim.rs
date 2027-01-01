//! **The arrival or the fuel that a captain names** (doc 54 unit DP.2): `arrive=` and `fuel=` of
//! `+ship/plan`, `+ship/undock` and a queued `depart`, and of the `port.passage` query. The planner's
//! part is [`choose_route_aimed`](crate::port::passage::choose_route_aimed).
//!
//! The server knows no player's time zone, so every hour here is UTC.

use mush_core::World;
use serde::{Deserialize, Serialize};

use crate::port::families::{AskedPassage, strict_decimal_u32};
use crate::port::passage::PlanError;
use crate::port::voyage::{STORES_SHORT, eta, real_span, real_until};
use crate::port::when::{MAX_WINDOW_SECS, NotBefore, ic_at_utc, parse_at, parse_until};

/// `arrive=` that does not read.
pub const BAD_ARRIVE: &str =
    "arrive= reads HH:MM in UTC, or a span such as +8h or +90m, up to 24 hours after she leaves.";
/// `fuel=` that does not read.
pub const BAD_FUEL: &str =
    "fuel= is a whole number of tonnes, 1 or more: the most she may burn on the way.";
/// An hour of arrival or a limit of fuel, and a route policy.
pub const NO_POLICY: &str = "Leave out policy= when you name arrive= or fuel=.";
/// An hour while the clock stands still.
pub const NO_CLOCK: &str = "The game's clock is stopped, so no hour of arrival can be named.";
/// A clock hour for a departure on every day.
pub const NO_DAILY: &str = "With at=daily, name the arrival as a span, such as arrive=+8h.";
/// A place in open space.
pub const NOT_IN_SPACE: &str = "arrive= and fuel= are for a passage to a port.";
/// No route is there by then: `{name}`, `{port}`, `{hour}`, `{soonest}`, `{burn}`.
pub const TOO_SOON: &str = "The {name} cannot be at {port} by {hour}. The soonest is {soonest}, on {burn} t. Nothing was burned.";
/// The hour takes more than `fuel=`: `{port}`, `{hour}`, `{burn}`, `{fuel}`.
pub const OVER_FUEL: &str = "To be at {port} by {hour} takes {burn} t of reaction mass, more than fuel={fuel}. Nothing was burned.";
/// What the refusals say of the fuel that is kept for maneuvers. The longer of two that end alike is first.
const KEPT: [&str; 4] = [
    " and keeps 1 t for maneuvers",
    ", and 1 t is kept for maneuvers",
    ", and 1 t kept for maneuvers",
    " and 1 t kept for maneuvers",
];

/// `line` for a departure that keeps `maneuver_t`: where that is none, it says nothing of it.
pub(crate) fn told_kept(line: &str, maneuver_t: u64) -> String {
    if maneuver_t > 0 {
        return line.to_owned();
    }
    let without = |line: String, kept: &&str| line.replace(*kept, "");
    KEPT.iter().fold(line.to_owned(), without)
}
/// The hour takes more than is aboard: `{port}`, `{hour}`, `{burn}`, `{tank}`.
pub const OVER_TANK: &str = "To be at {port} by {hour} takes {burn} t and 1 t kept for maneuvers; the tank holds {tank} t. Nothing was burned.";
/// No flight on so little: `{fuel}`, `{port}`, `{least}`.
pub const FUEL_TOO_LITTLE: &str = "{fuel} t is too little for {port}: within 24 hours she needs at least {least} t, and 1 t kept for maneuvers. Nothing was burned.";
/// A hop on one body: `{port}`, `{span}`.
pub const ONE_TIME: &str = "The hop to {port} has one time, {span}. Leave out arrive= and fuel=.";
/// A queued departure that is not there by its hour: `{hour}`, `{port}`, `{burn}`, `{at}`.
pub const HOUR_NOT_KEPT: &str =
    "{hour} UTC cannot be met. She sails for {port} on {burn} t and is there about {at}.";
/// Said when a departure is filed whose hour is past keeping: `{port}`, `{hour}`, `{soonest}`, `{burn}`.
pub const HOUR_OUT_OF_REACH: &str = "She cannot be at {port} by {hour}, even if she leaves on time: the soonest is {soonest}, on {burn} t. She sails all the same, as soon as she can.";
/// Said after it where no `fuel=` was filed.
pub const LIMIT_IT: &str = " Add fuel=<tonnes> to limit what she burns.";
/// Asked before a live departure for a clock hour that is far off: `{span}`, `{hour}`, `{burn}`, `{days}`,
/// `{command}`.
pub const FAR_HOUR: &str = "That is {span} from now: she is there about {hour}, on {burn} t and {days} crew-days. To leave, type: {command}";
/// A clock hour further off than this is asked about once more, real seconds.
pub const FAR_HOUR_SECS: i64 = 12 * 3_600;
/// Said when a departure with a clock hour and no `fuel=` is filed: `{hour}`.
pub const HOUR_MAY_COST: &str = "If she leaves too late for {hour} UTC, she sails as soon as she can and may burn all the fuel that she can spare. Add fuel=<tonnes> to limit it.";

/// **When she is to be there**: the wire of a queued depart's `arrive` (`{"utc": 1760000000}`,
/// `{"after": 28800}`).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(rename_all = "snake_case", deny_unknown_fields)]
pub enum ArriveBy {
    /// At this real second, fixed when it was filed.
    Utc(i64),
    /// So many real seconds after she leaves.
    After(u32),
}

impl ArriveBy {
    /// The real second of the arrival, when she leaves at `leaves_utc`.
    pub(crate) fn utc(self, leaves_utc: i64) -> i64 {
        match self {
            ArriveBy::Utc(at) => at,
            ArriveBy::After(span) => leaves_utc.saturating_add(i64::from(span)),
        }
    }

    /// Whether a sailing plan can hold it: a span of up to a day.
    pub(crate) fn is_sound(self) -> bool {
        match self {
            ArriveBy::Utc(_) => true,
            ArriveBy::After(span) => (1..=MAX_WINDOW_SECS).contains(&span),
        }
    }
}

/// What a captain asks of a passage besides the soonest arrival. Nothing, by default.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Aim {
    /// When to be there.
    pub arrive: Option<ArriveBy>,
    /// The most that she may burn, tonnes.
    pub fuel_t: Option<u64>,
}

impl Aim {
    /// The aim of `arrive=` and `fuel=`, as they were typed; a clock hour is the next one after
    /// `after_utc`.
    ///
    /// # Errors
    ///
    /// [`parse_arrive`]'s.
    pub(crate) fn parse(
        w: &World,
        arrive: Option<&str>,
        fuel_t: Option<u64>,
        after_utc: i64,
    ) -> Result<Aim, &'static str> {
        let arrive = arrive.map(|word| parse_arrive(w, word, after_utc));
        Ok(Aim {
            arrive: arrive.transpose()?,
            fuel_t,
        })
    }

    /// What the planner is asked, for a departure at `leaves_utc`; `None` for the soonest arrival.
    pub(crate) fn asked(self, w: &World, leaves_utc: i64) -> Option<AskedPassage> {
        (self != Aim::default()).then(|| AskedPassage {
            arrive_ic: self
                .arrive
                .map(|arrive| ic_at_utc(w, arrive.utc(leaves_utc))),
            fuel_t: self.fuel_t,
        })
    }
}

/// **`arrive=`'s value**: `HH:MM`, the next such minute after `after_utc`, or `+Nh` or `+Nm` after she
/// leaves.
///
/// # Errors
///
/// [`BAD_ARRIVE`], or [`NO_CLOCK`].
pub(crate) fn parse_arrive(
    w: &World,
    word: &str,
    after_utc: i64,
) -> Result<ArriveBy, &'static str> {
    if clock_is_stopped(w) {
        return Err(NO_CLOCK);
    }
    if word.starts_with('+') {
        return parse_until(word)
            .map(ArriveBy::After)
            .map_err(|_| BAD_ARRIVE);
    }
    match parse_at(word, None, after_utc.saturating_add(1)) {
        Ok((NotBefore::Utc(at), _)) => Ok(ArriveBy::Utc(at)),
        _ => Err(BAD_ARRIVE),
    }
}

/// **`fuel=`'s value**: whole tonnes, 1 or more.
///
/// # Errors
///
/// [`BAD_FUEL`].
pub(crate) fn parse_fuel(word: &str) -> Result<u64, &'static str> {
    strict_decimal_u32(word)
        .filter(|tonnes| *tonnes > 0)
        .map(u64::from)
        .ok_or(BAD_FUEL)
}

/// Whether the game's clock stands still, so that no hour has a place on it.
pub(crate) fn clock_is_stopped(w: &World) -> bool {
    let timeline = w.world_timeline();
    timeline.is_frozen() || timeline.current().rate == 0
}

/// An IC second as `07:10 UTC tomorrow`; how far off it is when the clock is stopped.
pub(crate) fn hour_text(w: &World, ic: i64) -> String {
    eta(w, ic).map_or_else(
        || {
            let left = ic.saturating_sub(w.world_ic_now().at);
            format!("{} IC days from now", crate::port::voyage::ic_days(left))
        },
        |(hhmm, day)| format!("{hhmm} UTC {day}"),
    )
}

/// The sentence for a passage to `port` that no fuel or no stores allow, and which of the two is short,
/// where the departure keeps `maneuver_t`.
pub(crate) fn short_line(port: &str, error: &PlanError, maneuver_t: u64) -> Option<String> {
    let line = match *error {
        PlanError::FuelTooLittle { fuel_t, least_t } => told_kept(FUEL_TOO_LITTLE, maneuver_t)
            .replace("{fuel}", &fuel_t.to_string())
            .replace("{least}", &least_t.to_string()),
        PlanError::StoresTooFew { crew_days, have } => STORES_SHORT
            .replace("{days}", &crew_days.to_string())
            .replace("{have}", &have.to_string()),
        _ => return None,
    };
    Some(line.replace("{port}", port))
}

/// **The sentence for a passage that cannot keep what was asked**, for the ship `name` and the
/// destination `port`; `None` for any other refusal of the planner.
pub(crate) fn refused_line(
    w: &World,
    name: &str,
    port: &str,
    error: &PlanError,
    maneuver_t: u64,
) -> Option<String> {
    let hour = |ic: i64| hour_text(w, ic);
    if let Some(line) = short_line(port, error, maneuver_t) {
        return Some(line);
    }
    let line = match *error {
        PlanError::TooSoon {
            arrive_ic,
            soonest_ic,
            burn_t,
        } => TOO_SOON
            .replace("{hour}", &hour(arrive_ic))
            .replace("{soonest}", &hour(soonest_ic))
            .replace("{burn}", &burn_t.to_string()),
        PlanError::OverFuel {
            arrive_ic,
            burn_t,
            fuel_t,
        } => OVER_FUEL
            .replace("{hour}", &hour(arrive_ic))
            .replace("{burn}", &burn_t.to_string())
            .replace("{fuel}", &fuel_t.to_string()),
        PlanError::OneTime { total_s } => {
            let real = real_until(w, w.world_ic_now().at.saturating_add(total_s));
            let span = real.map_or_else(
                || format!("{} IC days", crate::port::voyage::ic_days(total_s)),
                real_span,
            );
            ONE_TIME.replace("{span}", &span)
        }
        _ => return None,
    };
    Some(line.replace("{name}", name).replace("{port}", port))
}

#[cfg(test)]
mod tests {
    use crate::port::orders::{Orders, What};
    use mush_core::ObjId;

    /// A queued departure that names neither is written as before, and one written before is read. One
    /// that names both comes back whole, and the plan refuses a span that is over a day, no fuel, and a
    /// clock hour for every day.
    #[test]
    fn a_departure_writes_what_it_was_asked_and_nothing_else() {
        let wire = r#"{"depart":{"to":"stickney","not_before":"now","not_after_s":null,"on_fail":"hold","crew":[]}}"#;
        let old: What = serde_json::from_str(wire).expect("an old order reads");
        assert_eq!(serde_json::to_string(&old).expect("writes"), wire);
        let sound = |not_before: &str, arrive: &str, fuel: u64| {
            let wire = wire.replace("\"now\"", not_before).replace(
                "\"crew\":[]",
                &format!("\"crew\":[],\"arrive\":{arrive},\"fuel_t\":{fuel}"),
            );
            let what: What = serde_json::from_str(&wire).expect("reads");
            assert_eq!(serde_json::to_string(&what).expect("writes"), wire);
            let mut plan = Orders::fresh(ObjId(1), ObjId(2), 1);
            plan.orders.push(crate::port::orders::Order {
                id: 1,
                state: crate::port::orders::OrderState::Pending,
                attempt: 1,
                refusals: 0,
                retry_at: None,
                announced: false,
                reached: None,
                what,
                awaited: None,
            });
            plan.next_id = 2;
            plan.derive_cursor();
            plan.check().is_ok()
        };
        let daily = r#"{"utc_daily":"19:30"}"#;
        assert!(sound("\"now\"", r#"{"utc":1760000000}"#, 30));
        assert!(sound(daily, r#"{"after":28800}"#, 30));
        assert!(!sound(daily, r#"{"utc":1760000000}"#, 30));
        assert!(!sound("\"now\"", r#"{"after":86401}"#, 30));
        assert!(!sound("\"now\"", r#"{"after":28800}"#, 0));
    }
}
