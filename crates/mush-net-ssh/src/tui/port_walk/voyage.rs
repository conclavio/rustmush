//! **Where the ship is that the player is aboard** (doc 53 unit CL.32). Her room says whether she lies at
//! a berth, and `port.trade` says the rest. No line of text moves her.

use serde_json::Map;

use super::super::pad::ShipAt;
use super::super::port_feeds::PortSections;
use super::super::voyage_strip::{BerthState, ShipPlace};
use super::*;

impl PortWalkState {
    /// Where the ship is that the player is aboard, and `None` ashore.
    #[must_use]
    pub fn ship_place(&self) -> Option<&ShipPlace> {
        self.aboard_ship.then_some(&self.place)
    }

    /// Whether she is cleared for a passage, or away on one or off its lane.
    #[must_use]
    pub fn has_voyage(&self) -> bool {
        self.place.voyage.is_some()
    }

    /// Whether the player is aboard a ship that lies at no berth.
    #[must_use]
    pub fn is_flying(&self) -> bool {
        self.aboard_ship && !self.docked
    }

    /// Where the ship lies that the player is aboard, and `None` ashore.
    #[must_use]
    pub fn ship_at(&self) -> Option<ShipAt> {
        let at = match (self.docked, self.settled_pad) {
            (_, true) => ShipAt::Pad,
            (true, false) => ShipAt::Station,
            (false, false) => ShipAt::Way,
        };
        self.aboard_ship.then_some(at)
    }

    /// Aboard, the ship is asked for on each hint, whatever is on the screen.
    #[must_use]
    pub fn voyage_shows(&self) -> Vec<PortSections> {
        let aboard = self.aboard_ship.then_some(PORT_TRADE_FEED);
        aboard
            .map(|feed| PortSections::new(feed, &["ship"]))
            .into_iter()
            .collect()
    }

    /// Whether to ask for her again, once when the time of her arrival has passed, and whether the
    /// strip reads anew.
    pub fn voyage_tick(&mut self, now: Instant) -> (bool, bool) {
        if !self.aboard_ship {
            return (false, false);
        }
        self.place.tick(now)
    }

    /// The strip aboard, with the burn and what the hold would bring at the destination.
    #[must_use]
    pub fn living_bridge_transit_banner(&self, now: Instant) -> String {
        let mut strip = self.place.line(now);
        if let Some(voyage) = self.place.on_passage() {
            let permille = self.place.progress_permille(now);
            let phase =
                super::super::trade_desk::flight_words(&voyage.phases, permille, self.ic_rate);
            let phase = phase
                .unwrap_or_else(|| super::super::trade_desk::burn_phase_label(permille).to_owned());
            strip.push_str(&format!(" · {phase} {}%", permille / 10));
            let payout = self.bulletins.as_ref().and_then(|bulletins| {
                super::super::trade_desk::estimate_hold_payout_at_port(
                    &self.stowage_details,
                    bulletins,
                    &voyage.destination,
                )
            });
            if let Some(minor) = payout.filter(|minor| *minor > 0) {
                let text = super::super::trade_desk::format_minor_credits(minor);
                strip.push_str(&format!(" · Est Payout {text}"));
            }
        }
        strip
    }

    /// Her room was looked at: `docked` and `settled_pad` are its own words. `was_docked` is what was
    /// held before, for a player who was aboard.
    pub(super) fn follow_room(
        &mut self,
        room: Option<&Map<String, Value>>,
        was_docked: Option<bool>,
    ) {
        let word = |key: &str| room.and_then(|it| it.get(key)).and_then(Value::as_str);
        self.aboard_hull_id = word("hull_id").map(sanitize).filter(|id| !id.is_empty());
        let at_berth = self.docked || self.settled_pad;
        let other = self.is_of_other_ship(&self.place);
        let known = !other && self.place.berth != BerthState::Unknown;
        if known && at_berth == self.place.at_berth() {
            return;
        }
        let voyage = self.place.voyage.take();
        self.place = self.place_in_room(word("port").or_else(|| word("port_entry")));
        if !other {
            self.place.voyage = voyage.filter(|it| !(at_berth && it.is_under_way()));
            self.note_arrival(was_docked);
        }
    }

    /// `ship` of an answer. One that was asked for ashore is of the ship that the player commands.
    pub(super) fn follow_feed(&mut self, ship: &Value, now: Instant) {
        let told = ShipPlace::read(ship, now);
        if self.is_of_other_ship(&told) {
            return;
        }
        self.place = told;
        if !self.aboard_ship || self.place.berth == BerthState::Unknown {
            return;
        }
        let was_docked = std::mem::replace(&mut self.docked, self.place.at_berth());
        self.settled_pad = self.place.berth == BerthState::Settled;
        if !self.docked || self.settled_pad {
            self.docked_port = None;
        }
        self.note_arrival(Some(was_docked));
    }

    fn is_of_other_ship(&self, place: &ShipPlace) -> bool {
        let ids = self.aboard_hull_id.as_ref().zip(place.hull_id.as_ref());
        self.aboard_ship && ids.is_some_and(|(aboard, told)| aboard != told)
    }

    fn place_in_room(&self, port: Option<&str>) -> ShipPlace {
        let named = port.map(sanitize).map(|port| {
            let known = super::super::quests::KNOWN_DESTINATIONS
                .iter()
                .find(|(venue, ..)| port.to_ascii_lowercase().contains(venue));
            known.map_or(port, |(_, name, _)| (*name).to_owned())
        });
        ShipPlace::in_room(self.docked, self.settled_pad, named)
    }

    /// A pad is no port to trade in, and a ship that stopped on the way has not arrived.
    fn note_arrival(&mut self, was_docked: Option<bool>) {
        if was_docked == Some(false) && self.docked && !self.settled_pad {
            let place = self.place.words(Instant::now()).0;
            self.trade_delta_toasts
                .push(format!("{place} (+ship/leave to step ashore)"));
        }
    }
}

#[cfg(test)]
mod tests;
