//! **The strip that says where the ship is that the player is aboard**, from `port.trade` `ship` (doc 53
//! unit CL.32). Its twins are the web's `voyageStrip.ts` and Unity's `TacSimVoyageStrip.cs`, and
//! `web/src/lib/fixtures/voyage_strip.json` has the same words for all three.

use std::time::{Duration, Instant};

use serde_json::Value;

use super::trade_desk::VoyageTransitState;

/// Where a ship is, in the feed's own words.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum BerthState {
    Docked,
    /// On the pad of a mining site.
    Settled,
    UnderWay,
    FreeFlight,
    Elsewhere,
    /// Nobody has said, or in a word that this client does not know.
    #[default]
    Unknown,
}

impl BerthState {
    fn read(word: Option<&str>) -> Self {
        match word {
            Some("docked") => Self::Docked,
            Some("settled") => Self::Settled,
            Some("under_way") => Self::UnderWay,
            Some("free_flight") => Self::FreeFlight,
            Some("elsewhere") => Self::Elsewhere,
            _ => Self::Unknown,
        }
    }
}

/// The place and the voyage of one ship, and when the answer with them came.
#[derive(Clone, Debug, Default, PartialEq)]
pub struct ShipPlace {
    /// The ship that the answer is of, as `#42`. `None` when a room said it.
    pub hull_id: Option<String>,
    pub berth: BerthState,
    pub port_name: Option<String>,
    /// Off the lanes the feed still names the passage that she left: see [`Self::passage`].
    pub voyage: Option<VoyageTransitState>,
    /// The server's times count from here.
    read_at: Option<Instant>,
    /// The seconds that the strip had last, and whether she was asked for since her time has passed.
    counted: Option<u64>,
    asked: bool,
}

impl ShipPlace {
    #[must_use]
    pub fn read(ship: &Value, now: Instant) -> Self {
        let name = |key: &str| {
            let text = ship[key].as_str()?;
            let clean = super::backend::sanitize_control_sequences(text);
            (!clean.is_empty()).then_some(clean)
        };
        Self {
            hull_id: name("hull_id"),
            berth: BerthState::read(ship["berth_state"].as_str()),
            port_name: name("port_name"),
            voyage: VoyageTransitState::decode(&ship["voyage"]),
            read_at: Some(now),
            ..Self::default()
        }
    }

    /// What the room of a ship says of her. Of one that is at no berth it says no more.
    #[must_use]
    pub fn in_room(docked: bool, settled: bool, port_name: Option<String>) -> Self {
        let berth = match (docked, settled) {
            (_, true) => BerthState::Settled,
            (true, false) => BerthState::Docked,
            (false, false) => BerthState::Unknown,
        };
        Self {
            berth,
            port_name: port_name.filter(|_| docked || settled),
            ..Self::default()
        }
    }

    /// Whether she lies at a port or on a pad.
    #[must_use]
    pub fn at_berth(&self) -> bool {
        matches!(self.berth, BerthState::Docked | BerthState::Settled)
    }

    /// The passage that she is cleared for or on.
    #[must_use]
    pub fn passage(&self) -> Option<&VoyageTransitState> {
        self.voyage
            .as_ref()
            .filter(|_| self.berth != BerthState::FreeFlight)
    }

    /// Her voyage while she is on her passage.
    #[must_use]
    pub fn on_passage(&self) -> Option<&VoyageTransitState> {
        self.passage()
            .filter(|_| self.berth == BerthState::UnderWay)
    }

    /// Whether the strip tells of more than the berth where she lies.
    #[must_use]
    pub fn away_or_cleared(&self) -> bool {
        use BerthState::{Elsewhere, FreeFlight, UnderWay};
        self.passage().is_some() || matches!(self.berth, UnderWay | FreeFlight | Elsewhere)
    }

    fn elapsed(&self, now: Instant) -> Duration {
        self.read_at
            .map_or(Duration::ZERO, |read| now.saturating_duration_since(read))
    }

    /// The real seconds until she arrives, or `None` when the server did not say.
    #[must_use]
    pub fn secs_to_arrival(&self, now: Instant) -> Option<u64> {
        let left = self.voyage.as_ref()?.eta_real_seconds?;
        Some(left.saturating_sub(self.elapsed(now).as_secs()))
    }

    /// Whether the time of her arrival has passed since the answer came, once, and whether another
    /// second of it has gone.
    pub fn tick(&mut self, now: Instant) -> (bool, bool) {
        let whole = self.on_passage().and_then(|it| it.eta_real_seconds);
        let Some(whole) = whole.filter(|left| *left > 0) else {
            return (false, false);
        };
        let overdue = !self.asked && self.elapsed(now).as_secs() > whole;
        self.asked |= overdue;
        let left = self.secs_to_arrival(now);
        (overdue, std::mem::replace(&mut self.counted, left) != left)
    }

    /// How much of the passage is behind her now, in thousandths. The answer may be hours old.
    #[must_use]
    pub fn progress_permille(&self, now: Instant) -> u32 {
        let Some(voyage) = self.on_passage() else {
            return 0;
        };
        let told = voyage.progress_permille.min(1_000);
        let Some(whole) = voyage.eta_real_seconds.filter(|left| *left > 0) else {
            return told;
        };
        let left = u128::from(self.secs_to_arrival(now).unwrap_or(0));
        let ahead =
            (u128::from(1_000 - told) * left * 2 + u128::from(whole)) / u128::from(whole) / 2;
        1_000 - u32::try_from(ahead).unwrap_or(1_000).min(1_000)
    }

    /// Where she is, and apart from it when she arrives. It never takes a ship that has stopped for
    /// one that arrived, and says so when the place is unknown.
    #[must_use]
    pub fn words(&self, now: Instant) -> (String, Option<String>) {
        let voyage = self.voyage.as_ref();
        let bound = voyage
            .filter(|it| !it.destination.is_empty())
            .map(|it| format!(" for {}", it.destination))
            .unwrap_or_default();
        let at = |words: &str| match &self.port_name {
            Some(port) => format!("{words} at {port}"),
            None => words.to_owned(),
        };
        let place = match self.berth {
            BerthState::Docked | BerthState::Settled => {
                match voyage.filter(|it| it.status == "departing") {
                    Some(it) if it.is_held == Some(true) => {
                        format!("{}, cleared{bound}", at("Held"))
                    }
                    Some(_) => format!("Cleared{bound}"),
                    None if self.berth == BerthState::Docked => at("Docked"),
                    None => at("Settled on the pad"),
                }
            }
            BerthState::UnderWay => {
                let leg = voyage
                    .filter(|it| it.leg > 0 && it.legs > 0)
                    .map(|it| format!(" · leg {} of {}", it.leg, it.legs))
                    .unwrap_or_default();
                return (
                    format!("Under way{bound}{leg}"),
                    voyage.map(|it| self.arrives(it, now)),
                );
            }
            BerthState::FreeFlight => "In free flight".to_owned(),
            BerthState::Elsewhere => "Stopped, at no port and on no passage".to_owned(),
            BerthState::Unknown => "Where she is: unknown".to_owned(),
        };
        (place, None)
    }

    /// The whole strip on one line.
    #[must_use]
    pub fn line(&self, now: Instant) -> String {
        match self.words(now) {
            (place, Some(arrival)) => format!("{place} · {arrival}"),
            (place, None) => place,
        }
    }

    fn arrives(&self, voyage: &VoyageTransitState, now: Instant) -> String {
        match self.secs_to_arrival(now) {
            None if !voyage.eta_ic_days.is_empty() => {
                format!("arrives in {} IC days", voyage.eta_ic_days)
            }
            left => arrives_in(left),
        }
    }
}

/// Real seconds in words, or that nobody knows. A time that has passed is never one that is ahead.
#[must_use]
pub fn arrives_in(left: Option<u64>) -> String {
    match left {
        None => "arrival time unknown".to_owned(),
        Some(0) => "due now".to_owned(),
        Some(left) => format!("arrives in {}", countdown(left)),
    }
}

/// Real seconds as `01:02:05`, or `02:05` under an hour.
#[must_use]
pub fn countdown(secs: u64) -> String {
    let (hours, minutes, seconds) = (secs / 3_600, secs % 3_600 / 60, secs % 60);
    if hours > 0 {
        format!("{hours:02}:{minutes:02}:{seconds:02}")
    } else {
        format!("{minutes:02}:{seconds:02}")
    }
}

/// The last frame of `space.cockpit` for a ship that has come to a berth, where nothing flies her. The
/// server says the same, but a frame can be lost with the connection.
#[must_use]
pub fn cockpit_at_berth(frame: &Value) -> Value {
    let mut frame = frame.clone();
    if let Some(cockpit) = frame.as_object_mut() {
        cockpit.insert("mode".to_owned(), "docked".into());
        cockpit.insert("clamp".to_owned(), Value::Null);
    }
    if let Some(bridge) = frame.get_mut("bridge").and_then(Value::as_object_mut) {
        for key in ["guidance", "autopilot"] {
            bridge.insert(key.to_owned(), Value::Null);
        }
        for key in ["can_intercept", "can_match"] {
            bridge.insert(key.to_owned(), false.into());
        }
    }
    frame
}

#[cfg(test)]
pub(super) mod tests {
    use serde_json::json;

    use super::*;

    /// Frames as the server sent them, with the words that the web and Unity have for them too.
    const CASES: &str = include_str!("../../../../web/src/lib/fixtures/voyage_strip.json");

    fn cases() -> Vec<Value> {
        let file: Value = serde_json::from_str(CASES).expect("the file of all three clients");
        file["cases"].as_array().expect("the cases").clone()
    }

    /// `ship` of the case with this name.
    pub fn recorded(name: &str) -> Value {
        let cases = cases();
        let found = cases.iter().find(|case| case["name"] == name);
        found.expect("a case of that name")["ship"].clone()
    }

    #[test]
    fn every_recorded_ship_has_the_words_of_all_three_clients() {
        let read = Instant::now();
        let cases = cases();
        assert!(cases.len() > 15);
        for case in &cases {
            let later = case["elapsed_secs"].as_u64().expect("the seconds since");
            let now = read + Duration::from_secs(later);
            let place = ShipPlace::read(&case["ship"], read);
            assert_eq!(place.line(now), case["line"], "{}", case["name"]);
            if let Some(progress) = case["progress_permille"].as_u64() {
                let told = u64::from(place.progress_permille(now));
                assert_eq!(told, progress, "{}", case["name"]);
            }
        }
    }

    #[test]
    fn a_ship_at_a_berth_flies_nowhere_by_herself() {
        let flown = json!({
            "mode": "free_flight", "hull_pct": 90, "clamp": { "hull_id": "#42" },
            "bridge": { "seat": "helm", "guidance": "prograde", "autopilot": "Ceres Halo", "can_match": true }
        });
        let berthed = cockpit_at_berth(&flown);
        assert_eq!(
            berthed,
            json!({
                "mode": "docked", "hull_pct": 90, "clamp": null,
                "bridge": {
                    "seat": "helm", "guidance": null, "autopilot": null,
                    "can_intercept": false, "can_match": false
                }
            })
        );
    }
}
