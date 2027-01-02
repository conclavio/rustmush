//! **The wait beside a disabled ship, and the order that ends it** (owner, 2026-12-31; cut notes
//! in `docs/design/35-cut-notes.md`).
//!
//! After an encounter in which another ship was disabled, the voyage waits
//! [`WRECK_WAIT_WALL_S`] real seconds before it goes on, so that `+helm/approach` is a choice.
//! `+helm/resume` ends the wait, and an approach with its hold.
//!
//! **Nothing here tells of a ship that the sensors do not hold.** The wait begins by what the
//! crew can know: no hostile ship and no ordnance that their sensors hold, no customs hail, and a
//! disabled ship in sight. When somebody is there in the dark, the ship waits the same seconds,
//! the frame and the row are the same, and the encounter then stays open, as it always did.
//!
//! **Only the player's own order shortens it.** It counts the seconds in which the server ran and
//! the world was not frozen. A restart in the middle of it takes at most [`WRECK_WAIT_TICK_MAX_S`]
//! seconds off, however long the server was down.

use std::collections::BTreeSet;

use mush_core::{CmdError, Ctx, ObjId, World};
use serde::{Deserialize, Serialize};
use serde_json::Value;

use super::bubble::{HullStatus, SpaceShipState};
use super::commands::{Judged, fight_at, is_bubble_ship_detected};
use super::picket::{HEAVE_TO_REL_VEL_MMPS, distance_3d_m};
use super::tick::{ActiveInterdictionBubble, SpaceBubbleBook};
use super::view::Stop;
use crate::arena::party::Relation;

/// How long a voyage waits beside a disabled ship, real seconds (owner, 2026-12-31).
pub const WRECK_WAIT_WALL_S: i64 = 30;

/// The most that one space tick takes off a wait, seconds. A tick comes each second; a longer gap
/// is a server that stood still, in which nobody could choose.
pub const WRECK_WAIT_TICK_MAX_S: i64 = 2;

/// A wait that runs.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct WreckWait {
    /// The seconds left.
    pub left_s: i64,
    /// When (`World::now()`) the seconds were last counted.
    pub counted_wall_s: i64,
}

/// What a carrier has to do with the disabled ships around her.
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub struct WreckStay {
    /// The wait that runs now.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub wait: Option<WreckWait>,
    /// The wait after this fight is over, by its time or by the pilot's order.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub waited: bool,
    /// The ship id of the wreck that `+helm/approach` named, for as long as its hold runs. A hold
    /// without one is that of a collar.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub approach_ship_id: Option<String>,
}

impl WreckStay {
    /// Nothing to write: a stored carrier without it reads the same.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        *self == Self::default()
    }

    /// Forget the wait, so that the next tick can begin one anew.
    pub(super) fn forget_wait(&mut self) {
        self.wait = None;
        self.waited = false;
    }

    /// The voyage waits no longer after this fight.
    pub(super) fn end_wait(&mut self) {
        self.wait = None;
        self.waited = true;
    }
}

/// The ship that a word means to `+helm/approach`, `+helm/dock` and their rows.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(super) struct Meant {
    pub(super) ship_id: String,
    pub(super) callsign: String,
    pub(super) hull: ObjId,
    /// Whether it is disabled. A word that fits no disabled ship can mean one that still works,
    /// which both orders refuse by name.
    pub(super) disabled: bool,
}

/// **The ship that `word` means to `hull`**, of those that her sensors hold. `derelict` is the
/// lock when that is a disabled ship, else the nearest one. An id or a number is that ship alone,
/// and a part of a callsign is the nearest disabled ship that it fits.
pub(super) fn meant_derelict(
    active: &ActiveInterdictionBubble,
    hull: ObjId,
    word: &str,
) -> Option<Meant> {
    let own_ship_id = active.carrier_ship_id_for(hull);
    let own = active.bubble.ships.get(own_ship_id)?;
    let any = word.eq_ignore_ascii_case("derelict");
    let lower = word.to_ascii_lowercase();
    let number = word
        .strip_prefix('#')
        .or_else(|| word.strip_prefix("ship."))
        .and_then(|number| number.parse::<u32>().ok())
        .map(ObjId);
    let held = active.bubble.ships.iter().filter(|(ship_id, ship)| {
        ship_id.as_str() != own_ship_id
            && is_bubble_ship_detected(own, ship, active.bubble.ic_timestamp_s)
    });
    held.filter_map(|(ship_id, ship)| {
        let hull = active
            .hull_for_ship_id(ship_id)
            .unwrap_or(active.interdictor_hull);
        let disabled = is_wreck(ship);
        let named = if any {
            disabled && own.locked_target_id.as_ref() == Some(ship_id)
        } else {
            ship_id.eq_ignore_ascii_case(word) || number == Some(hull)
        };
        (named || any || ship.callsign.to_ascii_lowercase().contains(&lower)).then(|| {
            let order = (!named, !disabled, distance_3d_m(own.pos_m, ship.pos_m));
            let meant = Meant {
                ship_id: ship_id.clone(),
                callsign: ship.callsign.clone(),
                hull,
                disabled,
            };
            (order, meant)
        })
    })
    .min_by_key(|(order, _)| *order)
    .map(|(_, meant)| meant)
}

fn is_wreck(ship: &SpaceShipState) -> bool {
    matches!(ship.status, HullStatus::DisabledDerelict { .. })
}

impl ActiveInterdictionBubble {
    /// Whether the fight is over as far as `hull`'s crew can know. It is so whenever the
    /// encounter would let her go, and also while only ships in the dark keep her.
    fn seems_over_to(&self, hull: ObjId) -> bool {
        let own_ship_id = self.carrier_ship_id_for(hull);
        let Some(own) = self.bubble.ships.get(own_ship_id) else {
            return false;
        };
        if own.status != HullStatus::Operational {
            return false;
        }
        if self.cleared {
            return true;
        }
        let at_ic = self.bubble.ic_timestamp_s;
        let held = Judged::Held;
        let mut torpedoes = self.bubble.torpedoes.iter();
        let mut slugs = self.bubble.railgun_slugs.iter();
        if torpedoes.any(|torp| held.torpedo(Some(own), torp, at_ic))
            || slugs.any(|slug| held.slug(own_ship_id, slug))
        {
            return false;
        }
        // Customs: a hail is heard whether or not the corvette is in sight.
        if let Some(picket) = &self.picket
            && !picket.is_carrier_customs_cleared(hull)
            && self
                .bubble
                .ships
                .get(&picket.corvette_ship_id)
                .is_some_and(|corvette| {
                    corvette.status == HullStatus::Operational
                        && (self.situation(0).stop_of(own_ship_id).holds()
                            || held.ship(Some(own), corvette, at_ic))
                })
        {
            return false;
        }
        let party = self.carrier_party_for(hull);
        let left_behind = self.broken_off_foe_ships(hull);
        !self.bubble.ships.iter().any(|(ship_id, ship)| {
            ship.status == HullStatus::Operational
                && self.bubble.party_relation(party, ship.party) == Relation::Hostile
                && !left_behind.contains(ship_id.as_str())
                && held.ship(Some(own), ship, at_ic)
        })
    }

    /// Whether `hull`'s crew can see the fight that stops an approach of theirs. One in the dark
    /// stops it too ([`super::tick::step_derelict_approach_in_bubble`]), and is not told of here.
    fn approach_is_barred(&self, hull: ObjId) -> bool {
        fight_at(self, hull, Judged::Held).is_some()
    }

    /// End each approach that a fight in sight stops, and answer whose. Its hold runs on, and the
    /// throttle is the pilot's again.
    pub(super) fn end_barred_approaches(&mut self) -> Vec<ObjId> {
        let barred = self
            .carriers
            .values()
            .filter(|entry| entry.approaching_derelict && self.approach_is_barred(entry.hull));
        let barred: Vec<ObjId> = barred.map(|entry| entry.hull).collect();
        for &hull in &barred {
            self.end_approach_flight(hull);
        }
        barred
    }

    /// Whether `hull`'s sensors hold a disabled ship.
    fn sees_a_wreck(&self, hull: ObjId) -> bool {
        let own_ship_id = self.carrier_ship_id_for(hull);
        self.bubble.ships.get(own_ship_id).is_some_and(|own| {
            self.bubble.ships.iter().any(|(ship_id, ship)| {
                ship_id != own_ship_id
                    && is_wreck(ship)
                    && is_bubble_ship_detected(own, ship, self.bubble.ic_timestamp_s)
            })
        })
    }

    /// End each hold whose time is up, with its approach, and answer whose.
    pub(super) fn lapse_holds(&mut self, wall_now_s: i64) -> Vec<ObjId> {
        let over = self.carriers.values().filter(|entry| {
            let until = entry.holding_for_salvage_until_wall_s;
            entry.holding_for_salvage && until.is_some_and(|until| wall_now_s >= until)
        });
        let over: Vec<ObjId> = over.map(|entry| entry.hull).collect();
        for &hull in &over {
            self.set_approaching_derelict_for(hull, false);
            self.set_holding_for_salvage_for(hull, false);
        }
        if !self.carriers.is_empty() {
            self.holding_for_salvage = self.carriers.values().any(|c| c.holding_for_salvage);
            self.approaching_derelict = self.carriers.values().any(|c| c.approaching_derelict);
        }
        over
    }

    /// **Count the waits of this bubble** on one space tick, before it asks who may go on. Answers
    /// the carriers whose wait begins now. `busy` are those with a docking session open or a
    /// disabled ship in the collar and no line on it: they have no wait, so one begins anew when
    /// that ends. In a `frozen` world no second is counted.
    pub fn track_wreck_waits(
        &mut self,
        wall_now_s: i64,
        frozen: bool,
        busy: &BTreeSet<ObjId>,
    ) -> Vec<ObjId> {
        let crews: Vec<(ObjId, bool, bool)> = self
            .carriers
            .keys()
            .map(|&hull| {
                let over = !busy.contains(&hull) && self.seems_over_to(hull);
                (hull, over, over && self.sees_a_wreck(hull))
            })
            .collect();
        let mut begun = Vec::new();
        for (hull, over, wreck) in crews {
            let Some(stay) = self.carriers.get_mut(&hull).map(|entry| &mut entry.wreck) else {
                continue;
            };
            if !over {
                stay.forget_wait();
            } else if let Some(wait) = &mut stay.wait {
                let gone_s = wall_now_s.saturating_sub(wait.counted_wall_s);
                if !frozen {
                    wait.left_s -= gone_s.clamp(0, WRECK_WAIT_TICK_MAX_S);
                }
                wait.counted_wall_s = wall_now_s;
                if wait.left_s <= 0 {
                    stay.end_wait();
                }
            } else if wreck && !stay.waited {
                stay.wait = Some(WreckWait {
                    left_s: WRECK_WAIT_WALL_S,
                    counted_wall_s: wall_now_s,
                });
                begun.push(hull);
            }
        }
        begun
    }

    /// Whether any carrier here waits beside a disabled ship, or is held by an approach or a
    /// collar: there is a pilot at the controls then, as in a fight.
    #[must_use]
    pub fn anybody_stays(&self) -> bool {
        self.holding_for_salvage
            || self.carriers.values().any(|entry| {
                entry.wreck.wait.is_some()
                    || entry.holding_for_salvage
                    || entry.approaching_derelict
            })
    }

    /// Send `hull` to the wreck `ship_id`, and hold her here until `until_wall_s`.
    pub(super) fn begin_approach(&mut self, hull: ObjId, ship_id: String, until_wall_s: i64) {
        self.set_approaching_derelict_for(hull, true);
        self.set_holding_for_salvage_for_with_deadline(hull, true, Some(until_wall_s));
        if let Some(entry) = self.carriers.get_mut(&hull) {
            entry.wreck.approach_ship_id = Some(ship_id);
        }
    }

    /// Hold `hull` here until `until_wall_s` for the wreck in her collar. That ends an approach.
    pub(super) fn hold_by_collar(&mut self, hull: ObjId, until_wall_s: i64) {
        self.set_approaching_derelict_for(hull, false);
        self.set_holding_for_salvage_for_with_deadline(hull, true, Some(until_wall_s));
        if let Some(entry) = self.carriers.get_mut(&hull) {
            entry.wreck.approach_ship_id = None;
        }
    }

    /// The crew has let the wreck in the collar go, with no line on it: the collar's hold ends, and
    /// the next tick begins a wait. An approach that was ordered since holds on.
    pub(super) fn collar_let_go(&mut self, hull: ObjId) {
        let Some(entry) = self.carriers.get_mut(&hull) else {
            return;
        };
        entry.wreck.forget_wait();
        if entry.wreck.approach_ship_id.is_none() {
            self.set_holding_for_salvage_for(hull, false);
        }
    }

    /// The seconds from `wall_now_s` in which `hull` stays by her wait and her hold, whichever is
    /// longer.
    pub(super) fn stays_for_s(&self, hull: ObjId, wall_now_s: i64) -> i64 {
        let Some(entry) = self.carriers.get(&hull) else {
            return 0;
        };
        let wait = entry.wreck.wait.map_or(0, |wait| wait.left_s);
        let until = entry.holding_for_salvage_until_wall_s;
        wait.max(until.map_or(0, |until| until.saturating_sub(wall_now_s)))
    }

    /// End the flight of an approach, and answer whether there was one. The hold runs on.
    fn end_approach_flight(&mut self, hull: ObjId) -> bool {
        let flies = self
            .carriers
            .get(&hull)
            .is_some_and(|entry| entry.approaching_derelict);
        if flies {
            self.set_approaching_derelict_for(hull, false);
        }
        flies
    }

    /// End everything that keeps `hull` beside a disabled ship.
    pub(super) fn end_stay(&mut self, hull: ObjId) {
        self.set_approaching_derelict_for(hull, false);
        self.set_holding_for_salvage_for(hull, false);
        if let Some(entry) = self.carriers.get_mut(&hull) {
            entry.wreck.end_wait();
        }
    }
}

/// The pilot has given a burn of their own, which ends the flight of an approach. Its hold runs on.
pub(super) fn pilot_ends_approach(ctx: &mut Ctx<'_>, hull: ObjId) {
    let ended = ctx
        .w
        .module_state_mut::<SpaceBubbleBook>()
        .and_then(|book| book.active_for_hull_mut(hull))
        .is_some_and(|active| active.end_approach_flight(hull));
    if ended {
        let line = "[HELM] The approach has ended: the pilot has the helm.";
        super::guidance::tell_bridge(ctx, hull, line);
    }
}

/// Tell the bridge of `hull` that a fight in sight has ended the approach.
pub(super) fn tell_approach_is_barred(ctx: &mut Ctx<'_>, hull: ObjId) {
    let line = "[HELM] The approach has ended: a hostile ship or its fire is in sight. The pilot has the helm.";
    super::guidance::tell_bridge(ctx, hull, line);
}

/// The line that a crew reads when their voyage waits, and for how long. An approach that was
/// ordered before can hold the ship for longer than the wait. It says nothing of the fight:
/// somebody whom the sensors do not hold may still be there.
pub(super) fn begun_line(stays_s: i64) -> String {
    format!(
        "[SPACE] A disabled ship is in sight, so the voyage waits {stays_s} seconds: `+helm/approach derelict` holds the ship here for {} seconds from the order, `+helm/resume` goes on now.",
        super::tick::SALVAGE_HOLD_TIMEOUT_WALL_S
    )
}

/// The wreck in `hull`'s collar that no line holds yet.
fn in_collar(book: &SpaceBubbleBook, hull: ObjId) -> Option<ObjId> {
    let clamped = book.clamped_derelicts.get(&hull).copied()?;
    (!book.active_tows.contains_key(&hull)).then_some(clamped)
}

/// Whether a wait, an approach or a collar holds `hull` in her encounter.
pub(super) fn stays(w: &World, hull: ObjId) -> bool {
    w.module_state::<SpaceBubbleBook>()
        .and_then(|book| book.active_for_hull(hull))
        .and_then(|active| active.carriers.get(&hull))
        .is_some_and(|entry| {
            entry.wreck.wait.is_some() || entry.holding_for_salvage || entry.approaching_derelict
        })
}

/// **Why `+helm/resume` is refused to `hull`**, by what is her own alone. It never says that a
/// fight goes on, for her crew may not know of it.
pub(super) fn resume_gate(w: &World, hull: ObjId) -> Result<(), CmdError> {
    let book = w.module_state::<SpaceBubbleBook>();
    if let Some(book) = book.filter(|book| book.active_for_hull(hull).is_some()) {
        if book.docking_sessions.contains_key(&hull) {
            return Err(CmdError::msg(
                "A docking session is open for this ship; finish it or run `+helm/dock abort` first.",
            ));
        }
        if let Some(wreck) = in_collar(book, hull) {
            return Err(CmdError::msg(format!(
                "{} is in the collar. Tow it or let it go first.",
                mush_core::output::display_name(w, wreck)
            )));
        }
        if stays(w, hull) {
            return Ok(());
        }
    }
    Err(CmdError::msg(
        "Nothing waits here. The voyage goes on by itself once the encounter is over.",
    ))
}

/// The answer of `+helm/resume`, the same whoever else is there.
const RESUMED: &str = "The ship no longer waits. The voyage goes on once the encounter is over.";

/// `+helm/resume`: end the wait, and an approach with its hold.
pub(super) fn resume(ctx: &mut Ctx<'_>, hull: ObjId) -> Result<(), CmdError> {
    resume_gate(ctx.w, hull)?;
    if let Some(active) = ctx
        .w
        .module_state_mut::<SpaceBubbleBook>()
        .and_then(|book| book.active_for_hull_mut(hull))
    {
        active.end_stay(hull);
    }
    ctx.out.sys_to_actor(ctx.actor, "tacsim.space", RESUMED);
    super::commands::push_space_panels(ctx, hull);
    Ok(())
}

/// What holds the ship beside a disabled one, in `space.cockpit`: an approach or a collar.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct HoldFeed {
    /// The disabled ship, by its `id` among the frame's `contacts`. `None` when the sensors do
    /// not hold it.
    pub id: Option<String>,
    /// Whether the approach still flies the ship, as far as the crew can know. A burn of the pilot
    /// ends that, and so does a fight in sight.
    pub flies: bool,
    /// The seconds until the hold ends by itself.
    pub left_s: Option<i64>,
}

/// The interdictor's hail, in `space.cockpit`.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct InterdictorFeed {
    /// The ship that hails, by its `id` among the frame's `contacts`.
    pub id: String,
    /// `hails`, `let_go`, or `again` when it has let the ship go once and no longer does.
    pub state: &'static str,
    /// The speed against it under which it lets the ship go, m/s.
    pub under_mps: i64,
}

/// `ship_id` as a frame may name it: only when it is among the frame's own `contacts`.
pub(super) fn among_contacts(contacts: &[Value], ship_id: &str) -> Option<String> {
    let mut contacts = contacts.iter();
    contacts
        .any(|contact| contact["id"] == ship_id)
        .then(|| ship_id.to_owned())
}

/// The frame's `goes_on_in_s` and `hold` for `hull`. The seconds of the wait are not sent while a
/// hold runs, which outlasts them or not: the voyage goes on when both are over.
pub(super) fn stay_feed(
    w: &World,
    hull: ObjId,
    contacts: &[Value],
) -> (Option<i64>, Option<HoldFeed>) {
    let Some(book) = w.module_state::<SpaceBubbleBook>() else {
        return (None, None);
    };
    let Some(active) = book.active_for_hull(hull) else {
        return (None, None);
    };
    let Some(entry) = active.carriers.get(&hull) else {
        return (None, None);
    };
    if !entry.holding_for_salvage && !entry.approaching_derelict {
        return (entry.wreck.wait.map(|wait| wait.left_s), None);
    }
    let in_collar = in_collar(book, hull).and_then(|wreck| {
        let mut ids = active.bubble.ships.keys();
        ids.find(|id| active.hull_for_ship_id(id) == Some(wreck))
    });
    let wreck = in_collar.or(entry.wreck.approach_ship_id.as_ref());
    let hold = HoldFeed {
        id: wreck.and_then(|id| among_contacts(contacts, id)),
        flies: entry.approaching_derelict && !active.approach_is_barred(hull),
        left_s: entry
            .holding_for_salvage_until_wall_s
            .map(|until| until.saturating_sub(w.now()).max(0)),
    };
    (None, Some(hold))
}

/// The frame's `interdictor` for `hull`: only where no customs picket is, and only while her
/// sensors hold an interdictor that still works.
pub(super) fn interdictor_feed(
    w: &World,
    hull: ObjId,
    contacts: &[Value],
) -> Option<InterdictorFeed> {
    let active = w
        .module_state::<SpaceBubbleBook>()?
        .active_for_hull(hull)
        .filter(|active| active.picket.is_none())?;
    active
        .bubble
        .ships
        .get(&active.interdictor_ship_id)
        .filter(|ship| ship.status == HullStatus::Operational)?;
    let id = among_contacts(contacts, &active.interdictor_ship_id)?;
    let state = match active
        .situation(0)
        .stop_of(active.carrier_ship_id_for(hull))
    {
        Stop::Hailed | Stop::HoveTo => "hails",
        Stop::Cleared => "let_go",
        Stop::Ran => "again",
        Stop::None => return None,
    };
    Some(InterdictorFeed {
        id,
        state,
        under_mps: HEAVE_TO_REL_VEL_MMPS / 1_000,
    })
}

#[cfg(test)]
#[path = "wreck_wait_tests.rs"]
mod tests;
