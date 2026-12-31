//! [`Register`](crate::port::register::Register) — the yard-built ships and rigs, with the rooms of each ship (doc 53c §3.2).

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{ObjId, read_count};

use crate::port::owned::{Held, OwnedHull};

/// **The register rows by craft.** A craft keeps her row when she is lost or broken up, so the
/// register grows with the age of the world. [`insert`](Self::insert) is its one writer and keeps
/// the indexes beside it; they are derived, so a boot builds them as it reads the documents.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(crate) struct Register {
    rows: BTreeMap<ObjId, Held<OwnedHull>>,
    /// Each room of a ship, with the ship.
    rooms: BTreeSet<(u32, ObjId)>,
    /// Those that are rigs. A world has far fewer of them than of ships.
    rigs: BTreeSet<ObjId>,
    /// Those whose document does not read.
    dark: BTreeSet<ObjId>,
}

/// The rooms of `held`, when it is a ship that reads.
fn rooms(held: &Held<OwnedHull>) -> impl Iterator<Item = u32> + '_ {
    let ship = held.present().and_then(OwnedHull::ship);
    ship.into_iter().flat_map(|row| row.rooms.values().copied())
}

impl Register {
    /// Write the row of `craft`.
    pub(crate) fn insert(&mut self, craft: ObjId, held: Held<OwnedHull>) {
        if let Some(old) = self.rows.get(&craft) {
            for room in rooms(old) {
                self.rooms.remove(&(room, craft));
            }
        }
        self.rooms.extend(rooms(&held).map(|room| (room, craft)));
        if held.present().is_some_and(|row| row.rig().is_some()) {
            self.rigs.insert(craft);
        } else {
            self.rigs.remove(&craft);
        }
        if held.present().is_some() {
            self.dark.remove(&craft);
        } else {
            self.dark.insert(craft);
        }
        self.rows.insert(craft, held);
    }

    /// The row of `craft`, as it stands.
    pub(crate) fn get(&self, craft: ObjId) -> Option<&Held<OwnedHull>> {
        self.rows.get(&craft).inspect(|_| read_count::note())
    }

    /// Every row there ever was, by craft.
    pub(crate) fn iter(&self) -> impl Iterator<Item = (ObjId, &Held<OwnedHull>)> {
        let count = |_: &(ObjId, &Held<OwnedHull>)| read_count::note();
        self.rows
            .iter()
            .map(|(craft, held)| (*craft, held))
            .inspect(count)
    }

    /// The ship that `room` is in.
    pub(crate) fn ship_of_room(&self, room: ObjId) -> Option<ObjId> {
        self.rooms
            .range((room.0, ObjId(0))..=(room.0, ObjId(u32::MAX)))
            .map(|(_, ship)| *ship)
            .next()
    }

    /// The rigs, in order, those that are gone too.
    pub(crate) fn rigs(&self) -> impl Iterator<Item = ObjId> + '_ {
        self.rigs.iter().copied()
    }

    /// The craft whose document does not read, in order.
    pub(crate) fn dark(&self) -> impl Iterator<Item = ObjId> + '_ {
        self.dark.iter().copied()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_core::CanonicalId;
    use serde_json::json;

    fn ship(craft: u32, rooms: &[u32]) -> Held<OwnedHull> {
        let rooms: BTreeMap<CanonicalId, u32> = rooms
            .iter()
            .map(|room| (CanonicalId::new(format!("r{room}")).expect("an id"), *room))
            .collect();
        row(
            craft,
            json!({ "ship": {
                "n": 1, "mark": "SYN-01", "hull": craft, "rooms": rooms, "exits": [],
            }}),
        )
    }

    fn rig(craft: u32, cab: u32) -> Held<OwnedHull> {
        row(
            craft,
            json!({ "rig": {
                "n": 1, "tv": craft, "mark": "SYN-01", "rooms": { "cab": cab }, "vault": null,
            }}),
        )
    }

    fn row(craft: u32, body: serde_json::Value) -> Held<OwnedHull> {
        let row = json!({
            "hull": craft, "design": "tacsim.dray", "mark": "SYN-01", "home": "ceres_port",
            "provenance": 1, "body": body,
        });
        Held::Present(Box::new(serde_json::from_value(row).expect("a row")))
    }

    /// What each index gives is what a walk of every row finds, and what a boot would build.
    fn check(register: &Register, when: &str) {
        for room in (0..=60).map(ObjId) {
            let walked = register
                .iter()
                .find_map(|(craft, held)| rooms(held).any(|own| own == room.0).then_some(craft));
            assert_eq!(register.ship_of_room(room), walked, "{when}: {room}");
        }
        let walked = register.iter().filter(|(_, held)| held.present().is_none());
        let walked: Vec<ObjId> = walked.map(|(craft, _)| craft).collect();
        assert_eq!(register.dark().collect::<Vec<_>>(), walked, "{when}");
        let is_rig = |held: &Held<OwnedHull>| held.present().is_some_and(|row| row.rig().is_some());
        let walked = register.iter().filter(|(_, held)| is_rig(held));
        let walked: Vec<ObjId> = walked.map(|(craft, _)| craft).collect();
        assert_eq!(register.rigs().collect::<Vec<_>>(), walked, "{when}: rigs");
        let mut again = Register::default();
        for (craft, held) in register.iter() {
            again.insert(craft, held.clone());
        }
        assert_eq!(&again, register, "{when}: after a restart");
    }

    #[test]
    fn the_rooms_of_the_register_are_those_a_walk_finds_after_any_write() {
        let mut register = Register::default();
        for (when, craft, held) in [
            ("a ship", 5, ship(5, &[50, 51])),
            ("a rig, whose cab is no ship's room", 6, rig(6, 40)),
            ("a rig that does not read", 6, Held::Unreadable),
            ("a rig again", 6, rig(6, 40)),
            ("another ship", 4, ship(4, &[41])),
            ("a new bay", 5, ship(5, &[50, 51, 52])),
            ("a room gone", 5, ship(5, &[50, 52])),
            ("unreadable", 5, Held::Unreadable),
            ("repaired", 5, ship(5, &[50])),
            ("never read", 7, Held::Unreadable),
        ] {
            register.insert(ObjId(craft), held);
            check(&register, when);
        }
        assert_eq!(register.ship_of_room(ObjId(50)), Some(ObjId(5)));
        assert_eq!(register.dark().collect::<Vec<_>>(), [ObjId(7)]);
    }
}
