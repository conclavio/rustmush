//! **World Tick Consumer, Interdiction Promotion & Unit Custody Seam (`SF.R1`, `SF.R2`)**
//! (`docs/design/35-ship-free-flight-combat-and-mining.md` §6.1, `D-35-1`, `D-35-3`, `D-35-5`,
//! `D-35-12`, `Q-35-4(1)`, `docs/design/35a-space-flight-review.md` §8.3).
//!
//! Connects [`LocalSpaceBubble`] to `mush-sim`'s [`CarrierJourney`] and [`ActivationBook`]
//! and `mush-tactics`'s [`mush_tactics::custody`] on the coarse world tick ([`Registrar::tick`]):
//! 1. When an under-way carrier crosses an interdicted leg boundary (`LegDef::interdiction > 0`)
//!    and `mush-sim` raises [`PromotionTrigger::Interception`] on the waypoint domain,
//!    [`space_tick`] promotes the [`CarrierJourney`] to [`JourneyState::Promoted`]
//!    (which pauses the carrier's leg timer while keeping its remaining leg duration intact),
//!    checks out the carrier's [`mush_tactics::TacticalUnit`] via [`check_out_space_unit`],
//!    and opens a [`LocalSpaceBubble`] populated from canonical `UnitSpec` hulls.
//! 2. On each subsequent tick fire while the bubble is open, [`space_tick`] steps the
//!    bubble on **1:1 wall time** ([`LocalSpaceBubble::step_wall_ms_at`]) using the
//!    adaptive step cadence (`5,000 ms` cruise / `1,000 ms` combat / `500 ms` ordnance in flight),
//!    stamps the live W-clock `now.at` without scaling physics by the world IC rate, and appends
//!    combat hits and disablement events to [`SalvageClaimBook`]'s tamper-evident black box.
//! 3. When the encounter clears (all hostile contacts disabled/derelict or explicitly
//!    cleared, and no ordnance in flight), [`space_tick`] checks the carrier's [`mush_tactics::TacticalUnit`]
//!    back in via [`check_in_space_unit`] (persisting all section/facet/component/heat mutations
//!    to `UnitStore`), opens a 48 real-hour (`172,800 s`) salvage contest window in
//!    [`SalvageClaimBook`] for any disabled derelict hull (`D-35-12`), closes the bubble into
//!    [`SpaceBubbleBook::completed`], resumes the [`CarrierJourney`] to
//!    [`JourneyState::Cruising`], and stands down the domain activation.
//! 4. If the carrier hull itself is disabled into an open-epoch derelict (`D-35-12`),
//!    [`space_tick`] checks its [`mush_tactics::TacticalUnit`] back in (`Immobile` / `Disabled` /
//!    `Wreck`, `FieldEpochDisposition::RemainOpen`), records its [`SpaceDerelictRecord`],
//!    opens its 48 real-hour [`CustodyTitleStatus::PendingSalvageClaim`] in [`SalvageClaimBook`],
//!    and leaves the carrier paused at the waypoint domain with its epoch open.

use std::collections::BTreeMap;
use std::sync::Arc;
use std::time::Duration;

use mush_core::module::{ModError, Registrar, TickCadence};
use mush_core::{ClockStamp, Ctx, ModuleWrite, ObjId, SceneId, World};
use mush_sim::tick::{OrderChannel, OrderValue};
use mush_sim::{
    ActivationBook, CarrierJourney, DomainId, JourneyBook, JourneyState, PromotionTrigger,
    SpatialState, promote_carrier_journey, resume_carrier_journey, stand_down_domain,
};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use super::bubble::{
    BubbleId, BubbleInputCommand, BubbleInputTape, BubbleSnapshot, DERELICT_LIFE_SUPPORT_S,
    EmconPosture, HullStatus, LocalSpaceBubble, SpaceShipState, admitted_party,
};
use super::combat_rows::Tracks;
use super::custody::{
    check_in_space_unit, check_out_space_unit, instantiate_stock_space_unit,
    record_space_combat_to_black_box, space_ship_from_tactical_unit,
};
use super::thinks::{Answer, Ask, Due, Owed, Owner, ThinkHost, Thinker};
use crate::arena::party::{Mark, PartyId, Relation};
use crate::field_ops::{
    CustodyTitleStatus, FieldUnitAssessment, OperationalState, RecoveryOpId, SalvageClaimBook,
};
use crate::store::TacsimStore;

/// Coarse tick tag registered by [`register`].
pub const SPACE_TICK: &str = "tacsim.space";

/// Coarse tick period (`1 s` real wall cadence).
pub const SPACE_TICK_PERIOD: Duration = Duration::from_secs(1);

/// Adaptive 1:1 wall-time step when no hostile contact is operational and no ordnance is in flight (`5,000 ms`).
pub const CRUISE_STEP_WALL_MS: u32 = 5_000;

/// Adaptive 1:1 wall-time step when an operational hostile contact is in the bubble (`1,000 ms`).
pub const COMBAT_STEP_WALL_MS: u32 = 1_000;

/// Adaptive 1:1 wall-time step when a torpedo or slug is in flight (`500 ms`).
pub const ORDNANCE_STEP_WALL_MS: u32 = 500;

/// Party identifier for the promoted carrier's side inside an interdiction bubble.
pub const CARRIER_PARTY: PartyId = admitted_party(0);

/// Party identifier for the interdicting hostile picket inside an interdiction bubble.
pub const INTERDICTOR_PARTY: PartyId = admitted_party(1);

/// Default standoff distance (`18,000 m`) at which an interdicting picket opens the bubble.
pub const INTERDICTION_STANDOFF_M: i64 = 18_000;

/// Maximum number of snapshots retained per active bubble (`SF.R10`, `35b` §5 #9).
pub const MAX_BUBBLE_SNAPSHOTS: usize = 6;

/// Maximum number of input tape entries retained per active bubble before rolling the checkpoint (`SF.R10`, `35b` §5 #9).
pub const MAX_BUBBLE_TAPE_ENTRIES: usize = 64;

/// Maximum number of completed bubble summary records retained in [`SpaceBubbleBook::completed`] (`SF.R10`, `35b` §5 #9).
pub const MAX_COMPLETED_BUBBLES: usize = 8;

/// Maximum 1:1 wall-clock catch-up step (`30,000 ms`, `30 s`) applied on a single late tick fire (`SF.R17`).
pub const MAX_BUBBLE_TICK_STEP_MS: u32 = 30_000;

/// **Breaking off** (doc 50 cut OP.6, Q-50-62): a carrier holding at least this far from every
/// operational operation foe in its bubble (`25,000 m`, provisional) for [`BREAK_OFF_WALL_S`] is
/// released to resume its passage. It loses the engagement and nothing else.
pub const BREAK_OFF_M: i64 = 25_000;

/// How long a carrier must hold outside [`BREAK_OFF_M`] of every operation foe to break off
/// (`60 s` of wall time, provisional; doc 50 cut OP.6, Q-50-62).
pub const BREAK_OFF_WALL_S: i64 = 60;

/// Maximum wall-clock duration (`60 s`) a carrier may hold a resolved bubble open for derelict salvage (`SF.R17`).
pub const SALVAGE_HOLD_TIMEOUT_WALL_S: i64 = 60;

const fn default_carrier_party() -> PartyId {
    CARRIER_PARTY
}

/// Per-carrier entry inside a domain-keyed [`ActiveInterdictionBubble`] (`SF.R12`, `SF.R18`, `D-35-5`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct BubbleCarrierEntry {
    /// Carrier hull root object id.
    pub hull: ObjId,
    /// Carrier ship id inside [`ActiveInterdictionBubble::bubble`].
    pub ship_id: String,
    /// Arena party identifier for this carrier (`SF.R18`, `Q-36-48`).
    #[serde(default = "default_carrier_party", with = "super::bubble::party_wire")]
    pub party: PartyId,
    /// 1-based leg cursor at which this carrier was promoted.
    pub leg_cursor: u32,
    /// Departure IC timestamp of the [`CarrierJourney`] when promoted.
    pub departed_at_ic_s: i64,
    /// Last `propellant_kg` synced into [`HullPropellantLedger`] (`SF.R11`).
    pub last_synced_propellant_kg: u32,
    /// Whether this carrier is actively executing a `+helm/approach` burn toward a derelict (`SF.R9`).
    #[serde(default)]
    pub approaching_derelict: bool,
    /// Whether this carrier is holding the bubble open while docking with / towing a derelict (`SF.R9`).
    #[serde(default)]
    pub holding_for_salvage: bool,
    /// Wall-clock deadline (`World::now()`) after which `holding_for_salvage` expires (`SF.R17`).
    #[serde(default)]
    pub holding_for_salvage_until_wall_s: Option<i64>,
    /// **Its operation foes** (doc 50 cut OP.6, Q-50-26): the carriers of the bubble that fly for
    /// the other side of the operation, hull `ObjId.0`s, fixed when either joined.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub op_foes: Vec<u32>,
    /// Since when (`World::now()`) it has held outside [`BREAK_OFF_M`] of every operational foe.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub apart_since_wall_s: Option<i64>,
    /// **It has broken off** (Q-50-62): held apart for [`BREAK_OFF_WALL_S`]. Its foes no longer
    /// hold it in the bubble.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub broken_off: bool,
    /// **The guidance order that steers it against its lock** (doc 53 Q-53-15,
    /// [`super::guidance`]): `Intercept`, `MatchVelocity`, or `Manual` for none.
    #[serde(default, skip_serializing_if = "FreeFlightGuidanceMode::is_manual")]
    pub guidance: FreeFlightGuidanceMode,
    /// The wait beside a disabled ship, and the one that an approach flies to
    /// ([`super::wreck_wait`]).
    #[serde(
        default,
        skip_serializing_if = "super::wreck_wait::WreckStay::is_empty"
    )]
    pub wreck: super::wreck_wait::WreckStay,
}

/// **The thinks a bubble owes its next step** (doc 44 unit MW.11, Q-44-28;
/// [`super::thinks`]): which step collected them, and the step length their views were
/// told. With these a bubble read back after a restart collects the same thinks again.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ThinksOwed {
    /// The bubble's step count once the collecting step is counted.
    pub step: u32,
    /// The step length, milliseconds, the collected views read as their step.
    pub step_ms: u32,
}

/// Active interdiction bubble bound to a promoted waypoint [`DomainId`] (`SF.R12`, `D-35-5`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct ActiveInterdictionBubble {
    /// Primary carrier hull root object id.
    pub hull: ObjId,
    /// Hostile interdictor hull object id.
    pub interdictor_hull: ObjId,
    /// Promoted waypoint domain id.
    pub domain: DomainId,
    /// Primary carrier ship id inside [`Self::bubble`].
    pub carrier_ship_id: String,
    /// Hostile interdictor ship id inside [`Self::bubble`].
    pub interdictor_ship_id: String,
    /// 1-based leg cursor at which the primary carrier was promoted.
    pub leg_cursor: u32,
    /// W-clock IC timestamp (seconds) when the bubble was opened.
    pub opened_ic_s: i64,
    /// Number of 1:1 wall-clock steps executed since promotion.
    pub steps: u32,
    /// Whether the encounter has been explicitly marked cleared (e.g. picket waved off).
    pub cleared: bool,
    /// Live deterministic space bubble.
    pub bubble: LocalSpaceBubble,
    /// Recorded input tape for deterministic replay (`§6.3`).
    pub tape: BubbleInputTape,
    /// Periodic snapshots captured at bubble creation and after each tick step (`§6.3`).
    /// Saved apart from the record, each in a document of its own (doc 47 unit CO.12,
    /// [`super::save`]).
    #[serde(skip_serializing_if = "super::save::kept_apart")]
    pub snapshots: Vec<BubbleSnapshot>,
    /// Multi-party Kirkwood Customs Picket state when this bubble is a Kirkwood picket encounter (`SF.R6`, `D-35-11`).
    pub picket: Option<super::picket::KirkwoodPicketState>,
    /// Whether the carrier is actively executing a `+helm/approach` burn toward a disabled derelict inside this bubble (`SF.R9`).
    #[serde(default)]
    pub approaching_derelict: bool,
    /// Whether the bubble is held open while the carrier docks with / attaches a tow line to a disabled derelict (`SF.R9`).
    #[serde(default)]
    pub holding_for_salvage: bool,
    /// Engine wall-clock timestamp (seconds, `World::now()`) of the last tick fire (`SF.R10`, `D-35-3`).
    #[serde(default)]
    pub last_stepped_wall_s: i64,
    /// Last carrier `propellant_kg` synced into [`HullPropellantLedger`] (`SF.R11`, `D-35-6`).
    #[serde(default)]
    pub last_synced_propellant_kg: u32,
    /// All promoted carrier hulls participating in this domain bubble (`SF.R12`, `D-35-5`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub carriers: BTreeMap<ObjId, BubbleCarrierEntry>,
    /// Mapping from ship id in [`LocalSpaceBubble::ships`] to real world [`ObjId`] (`SF.R12`).
    #[serde(default)]
    pub ship_hulls: BTreeMap<String, ObjId>,
    /// Persistent Rhai memory bytes for a non-picket interdictor (`INTERDICTOR_PATROL_RHAI`, `SF.R12`).
    #[serde(default)]
    pub interdictor_memory: Vec<u8>,
    /// Think sequence counter for a non-picket interdictor (`SF.R12`).
    #[serde(default)]
    pub interdictor_think_seq: u64,
    /// Sealed mind attached to the non-picket interdictor (`SF.R14`, `D-35-17`).
    #[serde(default, with = "super::picket::compact_mind_seal")]
    pub interdictor_seal: Option<crate::arena::mind::MindSeal>,
    /// The non-picket interdictor's own contact numbers (doc 44 unit MW.9).
    #[serde(default, skip_serializing_if = "super::view::ContactBook::is_empty")]
    pub interdictor_contacts: super::view::ContactBook,
    /// The carrier hulls the interdictor has stood down (doc 44 unit MW.9; Q-44-24): each
    /// hull once, on its own state.
    #[serde(default, skip_serializing_if = "std::collections::BTreeSet::is_empty")]
    pub stood_down: std::collections::BTreeSet<ObjId>,
    /// What each carrier's crew was told of the shots (Q-53-16).
    #[serde(
        default,
        with = "super::bubble::vec_tuple_map",
        skip_serializing_if = "BTreeMap::is_empty"
    )]
    pub combat: BTreeMap<ObjId, super::combat_rows::CombatLog>,
    /// **The thinks this bubble owes its next step** (doc 44 unit MW.11): set when a step
    /// collects its minds' thinks, cleared when their answers land at the head of the next.
    /// The batch itself is in RAM ([`super::thinks::ThinkHost`]); a bubble read back with
    /// this set and no batch in flight collects the thinks again from the state it kept.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub thinks_owed: Option<ThinksOwed>,
}

impl ActiveInterdictionBubble {
    /// Who owes this bubble's thinks, and the mark of the batch `owed` names.
    fn think_owner(&self, owed: ThinksOwed) -> (Owner, super::thinks::Mark) {
        (Owner::Bubble(self.domain), (self.opened_ic_s, owed.step))
    }

    /// Return whether `hull` is a promoted carrier participating in this domain bubble (`SF.R12`).
    #[must_use]
    pub fn contains_carrier(&self, hull: ObjId) -> bool {
        self.hull == hull || self.carriers.contains_key(&hull)
    }

    /// Return the ship id in [`Self::bubble`] for carrier `hull` (`SF.R12`).
    #[must_use]
    pub fn carrier_ship_id_for(&self, hull: ObjId) -> &str {
        if let Some(entry) = self.carriers.get(&hull) {
            entry.ship_id.as_str()
        } else {
            self.carrier_ship_id.as_str()
        }
    }

    /// Return the promoted leg cursor for carrier `hull` (`SF.R12`).
    #[must_use]
    pub fn carrier_leg_cursor_for(&self, hull: ObjId) -> u32 {
        self.carriers
            .get(&hull)
            .map_or(self.leg_cursor, |e| e.leg_cursor)
    }

    /// Return the arena [`PartyId`] for carrier `hull` (`SF.R18`).
    #[must_use]
    pub fn carrier_party_for(&self, hull: ObjId) -> PartyId {
        if let Some(entry) = self.carriers.get(&hull) {
            return entry.party;
        }
        self.bubble
            .ships
            .get(self.carrier_ship_id_for(hull))
            .map_or(CARRIER_PARTY, |s| s.party)
    }

    /// Allocate the next available arena [`PartyId`] for a secondary carrier joining this bubble (`SF.R18`).
    #[must_use]
    pub fn next_available_carrier_party(&self) -> PartyId {
        let used: std::collections::BTreeSet<PartyId> =
            self.bubble.ships.values().map(|s| s.party).collect();
        for idx in 3..=25usize {
            if let Some(p) = PartyId::nth(idx)
                && !used.contains(&p)
            {
                return p;
            }
        }
        admitted_party(3)
    }

    /// **What the host knows of the stops in this bubble** (doc 44 unit MW.9): the customs
    /// picket's per-carrier state where there is one, else the interdictor's. An interdictor
    /// that has lit up holds a stop on every carrier its party still holds hostile (one that
    /// runs dark has hailed nobody); a hull it has stood down reads cleared, and one that took
    /// up the fight again reads as having run.
    #[must_use]
    pub fn situation(&self, step_ms: u32) -> super::view::Situation {
        use super::view::Stop;
        let carriers = self.carrier_picket_entries();
        if let Some(picket) = &self.picket {
            return super::picket::picket_situation(&self.bubble, picket, &carriers, step_ms);
        }
        let mut situation = super::view::Situation::open(step_ms);
        situation.stopper = Some(self.interdictor_ship_id.clone());
        let stands = self
            .bubble
            .ships
            .get(&self.interdictor_ship_id)
            .is_some_and(|ship| {
                ship.status == HullStatus::Operational && ship.emcon != EmconPosture::Ghost
            });
        for (hull, ship_id, party) in carriers {
            let hostile = self.bubble.party_relation(INTERDICTOR_PARTY, party) == Relation::Hostile;
            let stop = match (self.stood_down.contains(&hull), hostile) {
                (true, true) => Stop::Ran,
                (true, false) => Stop::Cleared,
                (false, true) if stands => Stop::Hailed,
                (false, _) => Stop::None,
            };
            if stop != Stop::None {
                situation.stops.insert(ship_id, stop);
            }
        }
        situation
    }

    /// Return all carrier `(hull, ship_id, party)` tuples for picket stepping (`SF.R18`).
    #[must_use]
    pub fn carrier_picket_entries(&self) -> Vec<(ObjId, String, PartyId)> {
        if self.carriers.is_empty() {
            vec![(
                self.hull,
                self.carrier_ship_id.clone(),
                self.carrier_party_for(self.hull),
            )]
        } else {
            self.carriers
                .values()
                .map(|c| (c.hull, c.ship_id.clone(), c.party))
                .collect()
        }
    }

    /// Resolve the real world [`ObjId`] for `ship_id` inside this bubble (`SF.R12`).
    #[must_use]
    pub fn hull_for_ship_id(&self, ship_id: &str) -> Option<ObjId> {
        if let Some(&h) = self.ship_hulls.get(ship_id) {
            return Some(h);
        }
        if ship_id == self.carrier_ship_id {
            return Some(self.hull);
        }
        if ship_id == self.interdictor_ship_id {
            return Some(self.interdictor_hull);
        }
        if let Some(picket) = &self.picket {
            if ship_id == picket.corvette_ship_id {
                return Some(picket.corvette_hull);
            }
            if ship_id == picket.raider_ship_id {
                return Some(picket.raider_hull);
            }
        }
        for entry in self.carriers.values() {
            if entry.ship_id == ship_id {
                return Some(entry.hull);
            }
        }
        ship_id
            .strip_prefix("hull.")
            .or_else(|| ship_id.strip_prefix("ship."))
            .and_then(|s| s.parse::<u32>().ok())
            .map(ObjId)
    }

    /// Return all carrier `(hull, ship_id, leg_cursor, departed_at_ic_s)` entries in this bubble (`SF.R12`).
    #[must_use]
    pub fn all_carrier_hulls(&self) -> Vec<(ObjId, String, u32, i64)> {
        if self.carriers.is_empty() {
            vec![(
                self.hull,
                self.carrier_ship_id.clone(),
                self.leg_cursor,
                self.opened_ic_s,
            )]
        } else {
            self.carriers
                .values()
                .map(|c| (c.hull, c.ship_id.clone(), c.leg_cursor, c.departed_at_ic_s))
                .collect()
        }
    }

    /// Set `approaching_derelict` for `hull` (`SF.R12`).
    pub fn set_approaching_derelict_for(&mut self, hull: ObjId, val: bool) {
        if let Some(c) = self.carriers.get_mut(&hull) {
            c.approaching_derelict = val;
        }
        if hull == self.hull || self.carriers.is_empty() {
            self.approaching_derelict = val;
        } else {
            self.approaching_derelict = self.carriers.values().any(|c| c.approaching_derelict);
        }
    }

    /// The guidance order that steers `hull` against its lock; `Manual` for none.
    #[must_use]
    pub fn guidance_for(&self, hull: ObjId) -> FreeFlightGuidanceMode {
        self.carriers
            .get(&hull)
            .map_or(FreeFlightGuidanceMode::Manual, |entry| entry.guidance)
    }

    /// Put `hull` under a guidance order against its lock, or end it with `Manual`. She flies no
    /// `+helm/approach` beside it.
    pub(super) fn set_guidance_for(&mut self, hull: ObjId, mode: FreeFlightGuidanceMode) {
        if !mode.is_manual() {
            self.set_approaching_derelict_for(hull, false);
        }
        if let Some(entry) = self.carriers.get_mut(&hull) {
            entry.guidance = mode;
        }
    }

    /// Set `holding_for_salvage` for `hull` (`SF.R12`).
    pub fn set_holding_for_salvage_for(&mut self, hull: ObjId, val: bool) {
        self.set_holding_for_salvage_for_with_deadline(hull, val, None);
    }

    /// Set `holding_for_salvage` and its optional wall-clock expiry deadline for `hull` (`SF.R17`).
    pub fn set_holding_for_salvage_for_with_deadline(
        &mut self,
        hull: ObjId,
        val: bool,
        until_wall_s: Option<i64>,
    ) {
        if let Some(c) = self.carriers.get_mut(&hull) {
            c.holding_for_salvage = val;
            c.holding_for_salvage_until_wall_s = if val { until_wall_s } else { None };
            if !val {
                c.wreck.approach_ship_id = None;
            }
        }
        if hull == self.hull || self.carriers.is_empty() {
            self.holding_for_salvage = val;
        } else {
            self.holding_for_salvage = self.carriers.values().any(|c| c.holding_for_salvage);
        }
    }

    /// Return whether combat and customs in this bubble have cleared, independent of per-carrier
    /// derelict salvage holds (`SF.R17`, `SF.R18`).
    #[must_use]
    pub fn is_combat_clear(&self) -> bool {
        if self.cleared {
            return true;
        }
        if !self.bubble.torpedoes.is_empty() || !self.bubble.railgun_slugs.is_empty() {
            return false;
        }
        if let Some(picket) = &self.picket {
            let corvette_operational = self
                .bubble
                .ships
                .get(&picket.corvette_ship_id)
                .is_some_and(|s| s.status == HullStatus::Operational);
            if corvette_operational && !picket.is_customs_cleared() {
                return false;
            }
        }
        let carrier_parties: Vec<PartyId> = if self.carriers.is_empty() {
            vec![CARRIER_PARTY]
        } else {
            self.carriers.values().map(|c| c.party).collect()
        };
        !self.bubble.ships.values().any(|ship| {
            ship.status == HullStatus::Operational
                && carrier_parties
                    .iter()
                    .any(|&cp| self.bubble.party_relation(cp, ship.party) == Relation::Hostile)
        })
    }

    /// Compute the adaptive 1:1 wall-clock cadence period (`500 ms`, `1,000 ms`, or `5,000 ms`)
    /// from the bubble's live ordnance and hostile posture (`Q-35-4(1)`, `SF.R10`, `SF.R18`).
    #[must_use]
    pub fn adaptive_step_wall_ms(&self) -> u32 {
        if !self.bubble.torpedoes.is_empty() || !self.bubble.railgun_slugs.is_empty() {
            return ORDNANCE_STEP_WALL_MS;
        }
        let carrier_parties: Vec<PartyId> = if self.carriers.is_empty() {
            vec![CARRIER_PARTY]
        } else {
            self.carriers.values().map(|c| c.party).collect()
        };
        let has_operational_hostile = self.bubble.ships.values().any(|ship| {
            ship.status == HullStatus::Operational
                && carrier_parties
                    .iter()
                    .any(|&cp| self.bubble.party_relation(cp, ship.party) == Relation::Hostile)
        });
        let steers = self.carriers.values().any(|c| !c.guidance.is_manual());
        if has_operational_hostile
            || self.picket.is_some()
            || self.approaching_derelict
            || steers
            || self.anybody_stays()
        {
            COMBAT_STEP_WALL_MS
        } else {
            CRUISE_STEP_WALL_MS
        }
    }

    /// Push a snapshot while capping [`Self::snapshots`] at [`MAX_BUBBLE_SNAPSHOTS`] (`SF.R10`, `35b` §5 #9).
    pub fn push_bounded_snapshot(&mut self) {
        if self.snapshots.len() >= MAX_BUBBLE_SNAPSHOTS {
            let remove_idx = if self.snapshots.len() > 1 { 1 } else { 0 };
            self.snapshots.remove(remove_idx);
        }
        self.snapshots.push(self.bubble.snapshot());
    }

    /// Bound [`Self::tape`] so a long heave-to or `+helm/roll` loop cannot grow the persisted
    /// document without bound (`SF.R10`, `35b` §5 #9).
    pub fn compact_tape_if_needed(&mut self) {
        if self.tape.entries.len() > MAX_BUBBLE_TAPE_ENTRIES {
            self.tape = BubbleInputTape::new(&self.bubble);
        }
    }

    /// Return whether the encounter is clear for carrier `hull` to resume its [`CarrierJourney`] (`SF.R18`).
    #[must_use]
    pub fn is_carrier_clear_to_resume(&self, hull: ObjId) -> bool {
        let ship_id = self.carrier_ship_id_for(hull);
        let carrier_party = self.carrier_party_for(hull);
        let carrier_operational = self
            .bubble
            .ships
            .get(ship_id)
            .is_some_and(|ship| ship.status == HullStatus::Operational);
        if !carrier_operational {
            return false;
        }
        if let Some(entry) = self.carriers.get(&hull) {
            if entry.approaching_derelict || entry.holding_for_salvage || entry.wreck.wait.is_some()
            {
                return false;
            }
        } else if self.approaching_derelict || self.holding_for_salvage {
            return false;
        }
        if self.cleared {
            return true;
        }
        if !self.bubble.torpedoes.is_empty() || !self.bubble.railgun_slugs.is_empty() {
            return false;
        }
        if let Some(picket) = &self.picket {
            let corvette_operational = self
                .bubble
                .ships
                .get(&picket.corvette_ship_id)
                .is_some_and(|s| s.status == HullStatus::Operational);
            if corvette_operational && !picket.is_carrier_customs_cleared(hull) {
                return false;
            }
        }
        // Doc 50 cut OP.6 (Q-50-62): a carrier that broke off is no longer held by its operation
        // foes. Every other hostile holds it as before.
        let left_behind = self.broken_off_foe_ships(hull);
        !self.bubble.ships.iter().any(|(id, ship)| {
            ship.status == HullStatus::Operational
                && self.bubble.party_relation(carrier_party, ship.party) == Relation::Hostile
                && !left_behind.contains(id.as_str())
        })
    }

    /// **A carrier joins: her relations to the carriers already here** (doc 50 cut OP.6, Q-50-26):
    /// hostile both ways to each of `foes` (they fly for the other side of the operation, inside
    /// its window), and each names her among its foes; friendly to every other, as before.
    pub fn relate_joining_carrier(&mut self, hull: ObjId, party: PartyId, foes: &[ObjId]) {
        for existing in self.carriers.values_mut() {
            if foes.contains(&existing.hull) {
                self.bubble
                    .set_party_relation(party, existing.party, Some(Mark::Hostile));
                self.bubble
                    .set_party_relation(existing.party, party, Some(Mark::Hostile));
                if !existing.op_foes.contains(&hull.0) {
                    existing.op_foes.push(hull.0);
                }
            } else {
                self.bubble
                    .set_party_relation(party, existing.party, Some(Mark::Friendly));
            }
        }
    }

    /// **Reconcile the operation's foes each step** (doc 50b; Q-50-26): `want` is every pair of
    /// this bubble's carriers that fly for opposite sides now (`super::op_sides::foes`), lower
    /// hull first. A pair newly qualified (the window opened, a job began) turns hostile both ways
    /// and names each other as foes; a pair no longer qualified (the window closed, a job ended)
    /// turns friendly again and drops them. Only carrier-to-carrier relations move, so an NPC
    /// hostile's stands. A carrier left with no foes is no longer timed or broken off.
    pub fn reconcile_op_foes(&mut self, want: &std::collections::BTreeSet<(ObjId, ObjId)>) {
        let hulls: Vec<ObjId> = self.carriers.keys().copied().collect();
        for (i, &a) in hulls.iter().enumerate() {
            for &b in &hulls[i + 1..] {
                let (Some(ea), Some(eb)) = (self.carriers.get(&a), self.carriers.get(&b)) else {
                    continue;
                };
                let (pa, pb) = (ea.party, eb.party);
                let has = ea.op_foes.contains(&b.0) || eb.op_foes.contains(&a.0);
                let wanted = want.contains(&(a, b)) || want.contains(&(b, a));
                if wanted == has {
                    continue;
                }
                let mark = if wanted {
                    Mark::Hostile
                } else {
                    Mark::Friendly
                };
                self.bubble.set_party_relation(pa, pb, Some(mark));
                self.bubble.set_party_relation(pb, pa, Some(mark));
                for (me, other) in [(a, b), (b, a)] {
                    if let Some(entry) = self.carriers.get_mut(&me) {
                        entry.op_foes.retain(|f| *f != other.0);
                        if wanted {
                            entry.op_foes.push(other.0);
                        }
                    }
                }
            }
        }
        for entry in self.carriers.values_mut() {
            if entry.op_foes.is_empty() {
                entry.apart_since_wall_s = None;
                entry.broken_off = false;
            }
        }
    }

    /// The ship ids of `hull`'s operation foes, when it has broken off from them (doc 50 cut OP.6).
    pub(super) fn broken_off_foe_ships(&self, hull: ObjId) -> std::collections::BTreeSet<&str> {
        let Some(entry) = self.carriers.get(&hull).filter(|e| e.broken_off) else {
            return std::collections::BTreeSet::new();
        };
        entry
            .op_foes
            .iter()
            .filter_map(|foe| self.carriers.get(&ObjId(*foe)))
            .map(|foe| foe.ship_id.as_str())
            .collect()
    }

    /// **Track breaking off** (doc 50 cut OP.6, Q-50-62): each carrier with operation foes that
    /// holds outside [`BREAK_OFF_M`] of every operational one is timed from when it first did, and
    /// breaks off once it has held there for [`BREAK_OFF_WALL_S`]. Coming back inside starts the
    /// time again; a carrier that broke off stays broken off.
    pub fn track_break_off(&mut self, wall_now_s: i64) {
        let reach = i128::from(BREAK_OFF_M) * i128::from(BREAK_OFF_M);
        let apart: Vec<(ObjId, bool)> = self
            .carriers
            .values()
            .filter(|entry| !entry.op_foes.is_empty() && !entry.broken_off)
            .map(|entry| {
                let own = self.bubble.ships.get(&entry.ship_id).map(|s| s.pos_m);
                let clear = own.is_some_and(|own| {
                    entry
                        .op_foes
                        .iter()
                        .filter_map(|foe| self.carriers.get(&ObjId(*foe)))
                        .filter_map(|foe| self.bubble.ships.get(&foe.ship_id))
                        .filter(|foe| foe.status == HullStatus::Operational)
                        .all(|foe| {
                            let d: i128 = (0..3)
                                .map(|i| {
                                    let x = i128::from(own[i]) - i128::from(foe.pos_m[i]);
                                    x * x
                                })
                                .sum();
                            d >= reach
                        })
                });
                (entry.hull, clear)
            })
            .collect();
        for (hull, clear) in apart {
            let Some(entry) = self.carriers.get_mut(&hull) else {
                continue;
            };
            if !clear {
                entry.apart_since_wall_s = None;
                continue;
            }
            let since = *entry.apart_since_wall_s.get_or_insert(wall_now_s);
            if wall_now_s.saturating_sub(since) >= BREAK_OFF_WALL_S {
                entry.broken_off = true;
            }
        }
    }

    /// Return whether the encounter is clear for all carriers in the bubble to resume their [`CarrierJourney`] (`SF.R18`).
    #[must_use]
    pub fn is_clear_to_resume(&self) -> bool {
        if self.carriers.is_empty() {
            self.is_carrier_clear_to_resume(self.hull)
        } else {
            self.carriers
                .keys()
                .all(|&ch| self.is_carrier_clear_to_resume(ch))
        }
    }

    /// Return whether any carrier in this bubble has been disabled into an open-epoch derelict
    /// (`D-35-12`, `SF.R18`) and all in-flight ordnance has resolved.
    #[must_use]
    pub fn is_carrier_disabled_and_settled(&self) -> bool {
        if !self.bubble.torpedoes.is_empty() || !self.bubble.railgun_slugs.is_empty() {
            return false;
        }
        if self.carriers.is_empty() {
            self.bubble
                .ships
                .get(&self.carrier_ship_id)
                .is_some_and(|ship| matches!(ship.status, HullStatus::DisabledDerelict { .. }))
        } else {
            self.carriers.values().any(|c| {
                self.bubble
                    .ships
                    .get(&c.ship_id)
                    .is_some_and(|ship| matches!(ship.status, HullStatus::DisabledDerelict { .. }))
            })
        }
    }
}

/// Summary record retained in [`SpaceBubbleBook::completed`] when an interdiction bubble closes.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct CompletedInterdictionBubble {
    /// Carrier hull root object id.
    pub hull: ObjId,
    /// Promoted waypoint domain id.
    pub domain: DomainId,
    /// Bubble identifier.
    pub bubble_id: BubbleId,
    /// W-clock IC timestamp (seconds) when the bubble was opened.
    pub opened_ic_s: i64,
    /// W-clock IC timestamp (seconds) when the bubble closed.
    pub closed_ic_s: i64,
    /// Total 1:1 wall-clock milliseconds simulated inside the bubble.
    pub wall_elapsed_ms: u64,
    /// Number of 1:1 wall-clock tick steps executed while the bubble was active.
    pub steps: u32,
    /// Complete input tape recorded across the bubble's lifetime.
    pub tape: BubbleInputTape,
    /// Snapshots captured across the bubble's lifetime.
    pub snapshots: Vec<BubbleSnapshot>,
    /// Final Kirkwood Customs Picket state when the bubble closed (`SF.R6`, `D-35-11`).
    pub picket: Option<super::picket::KirkwoodPicketState>,
    /// The doctrines the bubble's NPC actors were sealed with when it opened (doc 44 unit
    /// MW.10): what flew it, by digest, whatever the cast names since. The record keeps no
    /// tape of inputs and no seal, so this is the one place a closed bubble says it.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub flown: Vec<FlownDoctrine>,
}

/// One NPC actor's doctrine as a closed bubble records it (doc 44 unit MW.10).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct FlownDoctrine {
    /// The doctrine's name: the seal's `mind`.
    pub mind: SmolStr,
    /// The digest of the source that thought, 64 lowercase base-16 characters.
    #[serde(with = "crate::arena::snapshot::digest_serde")]
    pub source_sha256: [u8; 32],
}

impl FlownDoctrine {
    fn of(seal: Option<&crate::arena::mind::MindSeal>) -> Option<Self> {
        seal.map(|seal| Self {
            mind: seal.mind.clone(),
            source_sha256: seal.source_sha256,
        })
    }
}

impl CompletedInterdictionBubble {
    /// Construct a bounded summary record when `active` closes, pruning historical snapshots and
    /// tape entries so closed bubbles do not bloat `tacsim:space:state` (`SF.R10`, `35b` §5 #9).
    #[must_use]
    pub fn from_closed(active: &ActiveInterdictionBubble, closed_ic_s: i64) -> Self {
        Self {
            hull: active.hull,
            domain: active.domain,
            bubble_id: active.bubble.id.clone(),
            opened_ic_s: active.opened_ic_s,
            closed_ic_s,
            wall_elapsed_ms: active.bubble.wall_elapsed_ms,
            steps: active.steps,
            tape: BubbleInputTape::new(&active.bubble),
            snapshots: Vec::new(),
            picket: None,
            flown: match active.picket.as_ref() {
                Some(picket) => [
                    FlownDoctrine::of(picket.corvette_seal.as_ref()),
                    FlownDoctrine::of(picket.raider_seal.as_ref()),
                ]
                .into_iter()
                .flatten()
                .collect(),
                None => FlownDoctrine::of(active.interdictor_seal.as_ref())
                    .into_iter()
                    .collect(),
            },
        }
    }
}

/// How often a derelict record's life-support window is stepped, in wall seconds (`SF.R27`).
pub const DERELICT_WINDOW_STEP_WALL_S: i64 = 60;

/// How long a `+mine/stake` or `+mine/contest` order stays on file waiting for its claim action,
/// in IC seconds (`SF.R27`): one IC day.
pub const CLUSTER_TENURE_ORDER_TTL_IC_S: i64 = 86_400;

/// The most propellant ledgers the book keeps for hulls that owe nothing and are not flying
/// (`SF.R10`; the cap never takes a ledger with a debit outstanding since `SF.R27`).
pub const MAX_PROPELLANT_LEDGERS: usize = 64;

/// Open-epoch derelict hull record persisted when a ship's drive or hull is disabled
/// in a space bubble (`SF.R2`, `D-35-12`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SpaceDerelictRecord {
    /// Disabled hull object id.
    pub hull: ObjId,
    /// Waypoint domain id where the hull was disabled.
    pub domain: DomainId,
    /// W-clock IC timestamp (seconds) when the hull was disabled.
    pub disabled_at_ic_s: i64,
    /// Whether the hull's doc 23 epoch remains open (`D-35-12`, `FO-12`).
    pub epoch_open: bool,
    /// Remaining life-support window in real seconds (`172,800 s` at disablement). The salvage
    /// contest has no clock here: it runs on the claim's one window (doc 41 RS.8, Q-36-46).
    pub life_support_remaining_s: u32,
    /// The wall second `life_support_remaining_s` was last stepped at; `0` before its first step
    /// (`SF.R27`, doc 35d §6.1). The window is stepped a whole
    /// [`DERELICT_WINDOW_STEP_WALL_S`] at a time from real elapsed seconds, so the record is
    /// written once a step, not once a tick, and a restart or a stalled tick loses nothing.
    #[serde(default)]
    pub life_support_checked_wall_s: i64,
    /// Post-combat `TacticalUnit` assessment (`Immobile`, `Disabled`, `Wreck`), if bound.
    pub assessment: Option<FieldUnitAssessment>,
    /// Active 48 real-hour Registry salvage claim status in [`SalvageClaimBook`].
    pub salvage_title_status: Option<CustodyTitleStatus>,
}

/// Guidance attitude mode for a ship in Tier-1 free flight (`SF.R4`, `35a` §5 #5). In an encounter
/// `Intercept` and `MatchVelocity` steer her against her lock ([`super::guidance`]).
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
pub enum FreeFlightGuidanceMode {
    /// Manual attitude (`+helm/heading`).
    #[default]
    Manual,
    /// Nose aligned with heliocentric velocity vector ($+\vec{v}$).
    Prograde,
    /// Nose aligned opposite heliocentric velocity vector ($-\vec{v}$).
    Retrograde,
    /// Nose aligned toward the Sun ($-\vec{r}$).
    RadialIn,
    /// Nose aligned away from the Sun ($+\vec{r}$).
    RadialOut,
    /// Nose aligned along orbital angular momentum ($+\vec{r} \times \vec{v}$).
    Normal,
    /// Nose aligned opposite orbital angular momentum ($-\vec{r} \times \vec{v}$).
    AntiNormal,
    /// Intercept target body; flip/brake test uses target-relative velocity ($\vec{v}_{\text{rel}}$) (`35a` §5 #5).
    Intercept,
    /// Match velocity with target body using target-relative velocity ($\vec{v}_{\text{rel}}$) (`35a` §5 #5).
    MatchVelocity,
}

/// The speed against her target that a ship under `intercept` or `match` leaves alone, m/s: in
/// free flight (`35a` §5 #5), and against her lock in an encounter.
pub const GUIDANCE_DRIFT_MPS: i64 = 5;

/// How near a ship is brought to what she approaches, metres: where `+helm/approach` has arrived
/// at a derelict, and where `+helm/guidance intercept` stops beside her lock.
pub const APPROACH_ARRIVED_M: i64 = 250;

impl FreeFlightGuidanceMode {
    /// Whether nothing but the crew steers her.
    #[must_use]
    #[allow(clippy::trivially_copy_pass_by_ref)]
    pub const fn is_manual(&self) -> bool {
        matches!(self, Self::Manual)
    }

    /// Parse a guidance mode token (`manual`, `prograde`, `retrograde`, `radial_in`, `radial_out`,
    /// `normal`, `anti_normal`, `intercept`, `match_velocity` / `match`).
    #[must_use]
    pub fn parse(token: &str) -> Option<Self> {
        match token.trim().to_ascii_lowercase().as_str() {
            "manual" | "off" => Some(Self::Manual),
            "prograde" | "pro" => Some(Self::Prograde),
            "retrograde" | "retro" => Some(Self::Retrograde),
            "radial_in" | "radialin" => Some(Self::RadialIn),
            "radial_out" | "radialout" => Some(Self::RadialOut),
            "normal" | "norm" => Some(Self::Normal),
            "anti_normal" | "antinormal" => Some(Self::AntiNormal),
            "intercept" | "target_prograde" => Some(Self::Intercept),
            "match_velocity" | "match" | "target_retrograde" => Some(Self::MatchVelocity),
            _ => None,
        }
    }

    /// The word that `+helm/guidance` takes for this mode.
    #[must_use]
    pub const fn token(self) -> &'static str {
        match self {
            Self::Manual => "manual",
            Self::Prograde => "prograde",
            Self::Retrograde => "retrograde",
            Self::RadialIn => "radial_in",
            Self::RadialOut => "radial_out",
            Self::Normal => "normal",
            Self::AntiNormal => "anti_normal",
            Self::Intercept => "intercept",
            Self::MatchVelocity => "match",
        }
    }

    /// Canonical code string for status display.
    #[must_use]
    pub const fn code_str(self) -> &'static str {
        match self {
            Self::Manual => "MANUAL",
            Self::Prograde => "PROGRADE",
            Self::Retrograde => "RETROGRADE",
            Self::RadialIn => "RADIAL_IN",
            Self::RadialOut => "RADIAL_OUT",
            Self::Normal => "NORMAL",
            Self::AntiNormal => "ANTI_NORMAL",
            Self::Intercept => "INTERCEPT",
            Self::MatchVelocity => "MATCH_VEL",
        }
    }
}

/// Solar gravitational parameter $\mu_{\odot} = 132{,}712{,}440{,}018\text{ km}^3/\text{s}^2$.
pub const SOLAR_MU_KM3_S2: f64 = 132_712_440_018.0;

/// The throttle of a ship in free flight, which holds until it is changed (owner, 2026-12-29), as
/// it does in an encounter. It is paid for burn by burn: `step_free_flight_records` has the next
/// one paid as the last one runs out, and never one that goes into her return reserve.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct HeldThrottle {
    /// What her drive is asked for, `1..=1000`.
    pub permille: u16,
    /// The way of the burn along the axes of the map, of any length.
    pub way: [i32; 3],
}

/// Tier-1 interplanetary free-flight state for a carrier hull that has decoupled from its
/// corridor route (`+helm/decouple`, `SF.R4`, `D-35-5`, `D-35-6`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SpaceFreeFlightRecord {
    /// Carrier hull root [`ObjId`].
    pub hull: ObjId,
    /// Origin place id of the leg the hull decoupled from.
    pub origin_place: mush_core::CanonicalId,
    /// Target place id of the leg (or autopilot target) the hull is flying toward.
    pub target_place: mush_core::CanonicalId,
    /// Heliocentric position in kilometres (`[x_km, y_km, z_km]`).
    pub pos_km: [i64; 3],
    /// Heliocentric velocity in metres per second (`[vx_mps, vy_mps, vz_mps]`).
    pub vel_mps: [i64; 3],
    /// Commanded acceleration vector in millimetres per second squared (`[ax_mmps2, ay_mmps2, az_mmps2]`).
    pub thrust_mmps2: [i64; 3],
    /// Remaining timed-burn duration in IC seconds; when this reaches `0`, thrust resets to `[0, 0, 0]`
    /// so a timed burn never latches (`35a` §5 #4).
    pub burn_remaining_ic_s: Option<u32>,
    /// The throttle her pilot has set. `None` while she coasts and under a timed burn.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub held_throttle: Option<HeldThrottle>,
    /// Fuel that she has paid for and not used, grams. The next burn takes it first.
    #[serde(default)]
    pub fuel_credit_g: u64,
    /// Active guidance mode (`35a` §5 #5).
    pub guidance: FreeFlightGuidanceMode,
    /// Whether `Intercept` / `MatchVelocity` has flipped to braking against the target-relative velocity.
    pub braking_flipped: bool,
    /// Her bank angle, whole degrees (`+helm/roll`).
    #[serde(default)]
    pub roll_deg: i32,
    /// W-clock IC timestamp (seconds) when the hull decoupled.
    pub decoupled_at_ic_s: i64,
    /// W-clock IC timestamp (seconds) of the last integration step.
    pub last_ic_s: i64,
    /// Optional orbital cluster arrival deadline (IC seconds) when flying to a cluster via `+helm/autopilot <cluster_id>` (`SF.R9`, `D-35-5`).
    #[serde(default)]
    pub cluster_arrival_ic_s: Option<i64>,
    /// Prepaid reaction mass (tonnes) for the unflown portion of the corridor passage the hull decoupled from (`SF.R11`, `D-35-6`).
    #[serde(default)]
    pub prepaid_unflown_t: u64,
    /// Whether she is at the body `target_place` and has not burned since she came (doc 55 repair R4). She
    /// is held there without fuel, with her crew aboard or not.
    #[serde(default, skip_serializing_if = "std::ops::Not::not")]
    pub is_at_body: bool,
}

impl SpaceFreeFlightRecord {
    /// Where her guidance mode points her nose, as each mode of [`FreeFlightGuidanceMode`] says.
    /// `None` for a mode that points it nowhere, which leaves it to `+helm/heading`.
    #[must_use]
    pub(super) fn guided_nose(&self) -> Option<[i64; 3]> {
        let (r, v) = (self.pos_km, self.vel_mps);
        let normal = || {
            [(1, 2), (2, 0), (0, 1)].map(|(a, b)| {
                // Only the direction is read, so a thousandth of it keeps the product in range.
                let part =
                    i128::from(r[a]) * i128::from(v[b]) - i128::from(r[b]) * i128::from(v[a]);
                i64::try_from(part / 1_000).unwrap_or(0)
            })
        };
        let back = |way: [i64; 3]| way.map(i64::saturating_neg);
        match self.guidance {
            FreeFlightGuidanceMode::Prograde => Some(v),
            FreeFlightGuidanceMode::Retrograde => Some(back(v)),
            FreeFlightGuidanceMode::RadialOut => Some(r),
            FreeFlightGuidanceMode::RadialIn => Some(back(r)),
            FreeFlightGuidanceMode::Normal => Some(normal()),
            FreeFlightGuidanceMode::AntiNormal => Some(back(normal())),
            FreeFlightGuidanceMode::Manual
            | FreeFlightGuidanceMode::Intercept
            | FreeFlightGuidanceMode::MatchVelocity => None,
        }
    }

    /// Advance her by `dt_ic_s` IC seconds at the body that she is at, which is at `body_km` now and has the
    /// velocity `body_vel_mps`.
    fn keep_station(
        &mut self,
        dt_ic_s: i64,
        body_km: Option<[i64; 3]>,
        body_vel_mps: Option<[i64; 3]>,
    ) {
        self.pos_km = body_km.unwrap_or(self.pos_km);
        self.vel_mps = body_vel_mps.unwrap_or(self.vel_mps);
        self.last_ic_s = self.last_ic_s.saturating_add(dt_ic_s);
    }

    /// The prepaid reaction mass (tonnes) still unflown at `now_ic_s` (`SF.R25`, doc 35d §2 #5).
    ///
    /// A flight with an arrival deadline (`+ship/undock <cluster|body>`) burns its prepaid
    /// passage as it flies, so the credit falls in proportion to the time left and is zero at
    /// arrival, and at the body. A hull that decoupled from a corridor coasts, and keeps the share
    /// `+helm/decouple` prorated for it.
    #[must_use]
    pub fn prepaid_credit_t(&self, now_ic_s: i64) -> u64 {
        if self.is_at_body {
            return 0;
        }
        let Some(arrival) = self.cluster_arrival_ic_s else {
            return self.prepaid_unflown_t;
        };
        let total_s = arrival.saturating_sub(self.decoupled_at_ic_s);
        if total_s <= 0 {
            return 0;
        }
        let remaining_s = arrival.saturating_sub(now_ic_s).clamp(0, total_s);
        let credit = u128::from(self.prepaid_unflown_t)
            .saturating_mul(u128::from(remaining_s.unsigned_abs()))
            / u128::from(total_s.unsigned_abs());
        u64::try_from(credit)
            .unwrap_or(self.prepaid_unflown_t)
            .min(self.prepaid_unflown_t)
    }

    /// Advance the free-flight state by `dt_ic_s` IC seconds under solar gravity
    /// ($\vec{a}_{\odot} = -\mu_{\odot} \vec{r} / |\vec{r}|^3$) and any active timed burn
    /// (`35a` §5 #4, #5).
    ///
    /// - Timed burns (`burn_remaining_ic_s = Some(rem)`) apply thrust for `min(dt_ic_s, rem)`
    ///   seconds and cut off (`thrust_mmps2 = [0, 0, 0]`, `burn_remaining_ic_s = None`) once
    ///   `rem` expires so thrust never latches. Without an active timed burn (`None`), no
    ///   unpaid thrust is integrated.
    /// - `Intercept` and `MatchVelocity` evaluate their flip/braking condition against
    ///   `target_vel_mps` ($\vec{v}_{\text{rel}} = \vec{v}_{\text{ship}} - \vec{v}_{\text{target}}$)
    ///   rather than heliocentric speed, so a ship co-moving with its target body at zero
    ///   relative speed does not flip (`35a` §5 #5).
    pub fn step_ic_s(&mut self, dt_ic_s: i64, target_vel_mps: Option<[i64; 3]>) {
        if dt_ic_s <= 0 {
            return;
        }
        // Target-relative flip check (`35a` §5 #5): only flip when relative speed to the target
        // exceeds [`GUIDANCE_DRIFT_MPS`].
        if matches!(
            self.guidance,
            FreeFlightGuidanceMode::Intercept | FreeFlightGuidanceMode::MatchVelocity
        ) {
            let tv = target_vel_mps.unwrap_or([0, 0, 0]);
            let rvx = i128::from(self.vel_mps[0]) - i128::from(tv[0]);
            let rvy = i128::from(self.vel_mps[1]) - i128::from(tv[1]);
            let rvz = i128::from(self.vel_mps[2]) - i128::from(tv[2]);
            let v_rel_sq = rvx * rvx + rvy * rvy + rvz * rvz;
            self.braking_flipped = v_rel_sq > i128::from(GUIDANCE_DRIFT_MPS).pow(2);
        } else {
            self.braking_flipped = false;
        }

        // Timed burn cutoff (`35a` §5 #4, `35b` §3 #3): apply thrust only for the remaining
        // paid burn duration, and clear thrust whenever no timed burn remains (including when
        // `burn_s == dt_ic_s` or `burn_remaining_ic_s` is `None`).
        let burn_s = match self.burn_remaining_ic_s {
            Some(rem) if rem > 0 => {
                let rem_i64 = i64::from(rem);
                if dt_ic_s >= rem_i64 {
                    self.burn_remaining_ic_s = None;
                    rem_i64
                } else {
                    self.burn_remaining_ic_s = u32::try_from(rem_i64 - dt_ic_s).ok();
                    dt_ic_s
                }
            }
            Some(_) => {
                self.burn_remaining_ic_s = None;
                0
            }
            None => 0,
        };

        // Solar gravity acceleration in mm/s² (`a_sun = -mu_sun * r / |r|^3`).
        let rx = self.pos_km[0] as f64;
        let ry = self.pos_km[1] as f64;
        let rz = self.pos_km[2] as f64;
        let r_sq_km2 = rx * rx + ry * ry + rz * rz;
        let (gx_mmps2, gy_mmps2, gz_mmps2) = if r_sq_km2 > 1.0e6 {
            let r_km = libm::sqrt(r_sq_km2);
            let r_cubed = r_sq_km2 * r_km;
            // `SOLAR_MU_KM3_S2 / r_cubed` has units km/s² = 10^6 mm/s².
            let scale_mmps2_per_km = -SOLAR_MU_KM3_S2 * 1.0e6 / r_cubed;
            (
                (rx * scale_mmps2_per_km).round() as i64,
                (ry * scale_mmps2_per_km).round() as i64,
                (rz * scale_mmps2_per_km).round() as i64,
            )
        } else {
            (0, 0, 0)
        };

        for axis in 0..3 {
            let v0_mps = i128::from(self.vel_mps[axis]);
            let dv_burn_mps = (i128::from(self.thrust_mmps2[axis]) * i128::from(burn_s)) / 1_000;
            let dv_grav_mps =
                (i128::from([gx_mmps2, gy_mmps2, gz_mmps2][axis]) * i128::from(dt_ic_s)) / 1_000;
            let v1_mps = v0_mps + dv_burn_mps + dv_grav_mps;
            let avg_v_mps = (v0_mps + v1_mps) / 2;
            let dpos_km = (avg_v_mps * i128::from(dt_ic_s)) / 1_000;
            self.pos_km[axis] = (i128::from(self.pos_km[axis]) + dpos_km)
                .clamp(i128::from(i64::MIN / 2), i128::from(i64::MAX / 2))
                as i64;
            self.vel_mps[axis] =
                v1_mps.clamp(i128::from(i64::MIN / 2), i128::from(i64::MAX / 2)) as i64;
        }

        if self.burn_remaining_ic_s.is_none() {
            self.thrust_mmps2 = [0, 0, 0];
        }
        self.last_ic_s = self.last_ic_s.saturating_add(dt_ic_s);
    }
}

/// Live reaction-mass ledger for a hull in free flight or an interdiction bubble (`SF.R4`, `D-35-6`).
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct HullPropellantLedger {
    /// Sub-tonne kilograms burned across maneuvers (`0..999`); every 1,000 kg crosses into a
    /// whole-tonne `tacsim_port_burn` debit against `stow.propellant`.
    pub fractional_burned_kg: u64,
    /// Cumulative kilograms burned in free-flight and tactical maneuvers.
    pub total_burned_kg: u64,
    /// Last observed vault `stow.propellant` pool quantity (tonnes) when `unlanded_burn_t` was updated.
    pub last_vault_tank_t: u64,
    /// Whole tonnes queued for `tacsim_port_burn` that have not yet been reflected in `last_vault_tank_t`.
    pub unlanded_burn_t: u64,
}

impl HullPropellantLedger {
    /// Compute effective live propellant in kilograms given the hull vault's current
    /// `stow.propellant` quantity in tonnes (`vault_tank_t`).
    #[must_use]
    pub fn effective_live_kg(&self, vault_tank_t: u64) -> u64 {
        let landed_t = self.last_vault_tank_t.saturating_sub(vault_tank_t);
        let unlanded_t = self.unlanded_burn_t.saturating_sub(landed_t);
        let whole_t_after_debits = vault_tank_t.saturating_sub(unlanded_t);
        if self.fractional_burned_kg == 0 {
            whole_t_after_debits.saturating_mul(1_000)
        } else {
            whole_t_after_debits
                .saturating_mul(1_000)
                .saturating_add(1_000_u64.saturating_sub(self.fractional_burned_kg))
        }
    }

    /// Record `burn_kg` of reaction mass spent against a hull whose vault currently holds
    /// `vault_tank_t` tonnes of `stow.propellant`. Returns the number of whole tonnes that
    /// must be debited from the integer-tonne vault via `tacsim_port_burn` so `vault_tank_t`
    /// always equals `floor(live_kg / 1_000)`.
    pub fn record_burn_kg(&mut self, vault_tank_t: u64, burn_kg: u64) -> u64 {
        if self.last_vault_tank_t > vault_tank_t {
            let landed_t = self.last_vault_tank_t - vault_tank_t;
            self.unlanded_burn_t = self.unlanded_burn_t.saturating_sub(landed_t);
        }
        self.last_vault_tank_t = vault_tank_t;
        if burn_kg == 0 {
            return 0;
        }
        self.total_burned_kg = self.total_burned_kg.saturating_add(burn_kg);
        let prev_ceil = self.fractional_burned_kg.div_ceil(1_000);
        let combined = self.fractional_burned_kg.saturating_add(burn_kg);
        let new_ceil = combined.div_ceil(1_000);
        let whole_tonnes = new_ceil.saturating_sub(prev_ceil);
        self.fractional_burned_kg = combined % 1_000;
        self.unlanded_burn_t = self.unlanded_burn_t.saturating_add(whole_tonnes);
        whole_tonnes
    }

    /// Record a whole-tonne passage burn (`burn_t` tonnes) queued for `tacsim_port_burn`.
    pub fn record_passage_burn_t(&mut self, vault_tank_t: u64, burn_t: u64) {
        if self.last_vault_tank_t > vault_tank_t {
            let landed_t = self.last_vault_tank_t - vault_tank_t;
            self.unlanded_burn_t = self.unlanded_burn_t.saturating_sub(landed_t);
        }
        self.last_vault_tank_t = vault_tank_t;
        self.total_burned_kg = self
            .total_burned_kg
            .saturating_add(burn_t.saturating_mul(1_000));
        self.unlanded_burn_t = self.unlanded_burn_t.saturating_add(burn_t);
    }
}

/// Linkdead grace window in real wall seconds before the queued return plan runs (`SF.R13`,
/// `D-35-7`). Five minutes, as in the field (Q-35d-2, ruled 2026-11-11): a crew whose machine
/// restarted is back inside it. The server's own `[game].linkdead_grace_s` (300 by default)
/// ends the window as well, by disconnecting the character.
pub const SPACE_LINKDEAD_GRACE_WALL_S: i64 = 300;

/// Linkdead grace-window and queued return-plan state for a carrier hull (`SF.R13`, `D-35-7`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct SpaceLinkdeadState {
    /// Carrier hull root [`ObjId`].
    pub hull: ObjId,
    /// Real wall epoch seconds (`w.now()`) when the crew went linkdead.
    pub grace_started_wall_s: i64,
    /// World IC epoch seconds when the crew went linkdead.
    pub grace_started_ic_s: i64,
    /// Whether active point-defense (`pdc_auto`) is held armed during the grace window (`D-35-7`).
    pub pdc_held: bool,
    /// Whether the linkdead grace window has expired into full disconnect (`D-35-7`).
    pub grace_expired: bool,
    /// The port queued for the return plan (`D-35-7`): the one she filed for, since Q-35d-2.
    pub queued_return_port: Option<String>,
    /// The backup mind's Rhai memory (doc 35 §11 `B-3`), rewritten when a think changes it.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub mind_memory: Vec<u8>,
    /// The last word the backup mind traced (doc 35 §11).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub mind_last_trace: Option<String>,
    /// The backup mind's own contact numbers inside a bubble (doc 44 unit MW.9).
    #[serde(default, skip_serializing_if = "super::view::ContactBook::is_empty")]
    pub mind_contacts: super::view::ContactBook,
    /// How many thinks of the backup mind have landed (doc 44 unit MW.11): the next
    /// think's sequence number. It was the wall second, which a late step would change.
    #[serde(default, skip_serializing_if = "is_zero_u64")]
    pub mind_think_seq: u64,
    /// What the backup seat last did for her (doc 35 §11); the crew hear each change once.
    #[serde(default)]
    pub backup_act: super::backup::BackupAct,
    /// Real wall epoch second before which the seat does not ask the planner for a passage
    /// again, after every open port was refused (doc 35 §11 `B-6`).
    #[serde(default)]
    pub return_retry_at_wall_s: i64,
    /// Real wall epoch second before which the seat does not think again for a hull that
    /// holds outside a bubble (doc 35 §11 `B-2`): a hull that waits weeks for a tow is thought
    /// for a few times a minute, not every second.
    #[serde(default)]
    pub next_think_at_wall_s: i64,
}

/// Whether `n` is nought: a counter that has not moved is not written.
#[allow(clippy::trivially_copy_pass_by_ref)]
const fn is_zero_u64(n: &u64) -> bool {
    *n == 0
}

impl SpaceLinkdeadState {
    /// Whether the backup mind has the helm: the grace has run out and no crew member has
    /// come back (doc 35 §11 `B-1`).
    #[must_use]
    pub const fn backup_has_helm(&self) -> bool {
        self.grace_expired
    }
}

/// Pending bubble input queued by a `+tac/*` or `+helm/*` switch for `BubbleInputProvider` (`SF.R21`, `35b` §3b).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PendingBubbleInput {
    /// Monotonic sequence number.
    pub seq: u64,
    /// Submitting actor [`ObjId`].
    pub actor: ObjId,
    /// Carrier hull [`ObjId`].
    pub hull: ObjId,
    /// Switch name (`"beam"`, `"lock"`, `"torp"`, `"railgun"`, `"pdc"`, `"heading"`, `"thrust"`, etc.).
    pub switch: String,
    /// World IC timestamp.
    pub at_ic: i64,
    /// Optional [`BubbleInputCommand`] staged by the command.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub cmd: Option<BubbleInputCommand>,
    /// Optional collector drone sortie excursions `(drone_obj, slot, site)` staged by `+mine/drones` (`SF.R22`, `D-35-13`).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub drone_excursions: Vec<(ObjId, u8, mush_core::CanonicalId)>,
    /// The collector drone sorties that are over, whose records leave `tacsim.excursion`
    /// (doc 44 unit MW.12; Q-44-27): filed by the drone itself when it is back aboard.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub drone_landings: Vec<crate::surface::excursion::ExcursionId>,
}

/// World-state registry of active and completed space interdiction bubbles,
/// open-epoch derelicts, Tier-1 free-flight records, live propellant ledgers,
/// orbital cluster mining sessions, and 6-DOF docking sessions (`SF.R1`–`SF.R21`).
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SpaceBubbleBook {
    /// Active interdiction bubbles keyed by waypoint [`DomainId`] (`SF.R12`, `D-35-5`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub by_domain: BTreeMap<DomainId, ActiveInterdictionBubble>,
    /// Carrier legs `(hull, leg_cursor)` that have already cleared an interdiction bubble (`SF.R12`, `SF.R18`).
    #[serde(default)]
    pub cleared_interdiction_legs: std::collections::BTreeSet<(ObjId, u32)>,
    /// Completed interdiction bubbles keyed by carrier hull root [`ObjId`].
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub completed: BTreeMap<ObjId, CompletedInterdictionBubble>,
    /// Open-epoch derelict hulls keyed by hull [`ObjId`] (`D-35-12`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub derelicts: BTreeMap<ObjId, SpaceDerelictRecord>,
    /// Tier-1 interplanetary free-flight records keyed by carrier hull root [`ObjId`] (`SF.R4`, `D-35-5`, `D-35-6`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub free_flights: BTreeMap<ObjId, SpaceFreeFlightRecord>,
    /// Live reaction-mass ledgers keyed by carrier hull root [`ObjId`] (`SF.R4`, `D-35-6`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub propellant_ledgers: BTreeMap<ObjId, HullPropellantLedger>,
    /// Server-authenticated in-flight reaction-mass burns queued for `tacsim_port_burn` (`SF.R4`, `D-35-6`).
    #[serde(default)]
    pub pending_space_burns: Vec<crate::port::burn::PendingSpaceBurn>,
    /// Monotonic sequence allocator for [`Self::pending_space_burns`].
    #[serde(default)]
    pub next_space_burn_seq: u32,
    /// Customs rulings filed by `+helm/submit` and `+helm/run` and not yet applied (doc 35
    /// cut SF.R26c): each is one submitted `tacsim_space_customs`, settled by
    /// `reconcile_customs_rulings` in [`super::customs`].
    #[serde(default)]
    pub pending_customs_rulings: Vec<super::customs::PendingCustomsRuling>,
    /// Monotonic sequence allocator for [`Self::pending_customs_rulings`].
    #[serde(default)]
    pub next_customs_ruling_seq: u32,
    /// Laid-up orbital cluster sites keyed by authored cluster [`mush_core::CanonicalId`] (`SF.R5`, `SF.R22`, `D-35-13`, `D-35-17`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub cluster_sites: BTreeMap<mush_core::CanonicalId, super::mining::ClusterSiteState>,
    /// Active orbital cluster mining sessions keyed by carrier hull [`ObjId`] (`SF.R5`, `D-35-13`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub cluster_sessions: BTreeMap<ObjId, super::mining::ActiveClusterMiningSession>,
    /// Pending licensed player claim stake/contest orders in orbital clusters (`SF.R5`, `D-35-13`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub cluster_tenure_orders: BTreeMap<ObjId, super::mining::ClusterTenureOrder>,
    /// Server-authenticated space mining ore draws queued for `tacsim_site_work` (`SF.R5`, `D-35-13`).
    #[serde(default)]
    pub pending_space_mine_draws: Vec<super::mining::PendingSpaceMineDraw>,
    /// Completed space mining ore draws (`SF.R5`, `D-35-13`).
    #[serde(default)]
    pub completed_space_mine_draws: Vec<super::mining::PendingSpaceMineDraw>,
    /// Monotonic sequence allocator for [`Self::pending_space_mine_draws`].
    #[serde(default)]
    pub next_space_mine_draw_seq: u64,
    /// Waypoint domains explicitly configured as 3-party Kirkwood Customs Pickets (`SF.R6`, `D-35-11`).
    #[serde(default)]
    pub kirkwood_picket_domains: std::collections::BTreeSet<DomainId>,
    /// **Doc 50 cut KC.2 (Q-50-54)**: crossings of the Kirkwood picket's leg made with nobody
    /// aboard, `(hull, cursor)`, awaiting the space tick's assessment (the manifest and the
    /// transit duty). Skipped when empty.
    #[serde(default, skip_serializing_if = "std::collections::BTreeSet::is_empty")]
    pub absent_duty: std::collections::BTreeSet<(ObjId, u32)>,
    /// **Doc 50b**: the Kirkwood crossings, `(hull, cursor)`, whose boundary the live hook saw. A
    /// crossing a journey's cursor holds and this does not was caught up at boot, where the hook
    /// never runs, and is assessed as an absent one. Skipped when empty.
    #[serde(default, skip_serializing_if = "std::collections::BTreeSet::is_empty")]
    pub picket_crossings: std::collections::BTreeSet<(ObjId, u32)>,
    /// **Doc 50b**: the Kirkwood crossings, `(hull, cursor)`, whose transit duty has been
    /// levied, so a resubmission on the same crossing is never charged again. Skipped when empty.
    #[serde(default, skip_serializing_if = "std::collections::BTreeSet::is_empty")]
    pub duty_crossings: std::collections::BTreeSet<(ObjId, u32)>,
    /// Active 6-DOF docking sessions keyed by carrier hull [`ObjId`] (`SF.R7`, `Q-35-5`, `D-35-14`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub docking_sessions: BTreeMap<ObjId, super::docking::DockingSession>,
    /// Hard-docked derelict hulls keyed by tug carrier hull [`ObjId`] (`SF.R7`, `D-35-12`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub clamped_derelicts: BTreeMap<ObjId, ObjId>,
    /// Active salvage tow-line records keyed by tug carrier hull [`ObjId`] (`SF.R7`, `D-35-12`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub active_tows: BTreeMap<ObjId, super::docking::SalvageTowRecord>,
    /// Monotonic sequence allocator for [`Self::docking_sessions`].
    #[serde(default)]
    pub next_docking_session_seq: u64,
    /// Monotonic allocator for space salvage [`RecoveryOpId`]s.
    #[serde(default)]
    pub next_recovery_op_id: u64,
    /// Linkdead grace-window and queued return-plan state keyed by carrier hull [`ObjId`] (`SF.R13`, `D-35-7`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub linkdead_hulls: BTreeMap<ObjId, SpaceLinkdeadState>,
    /// Pinned tenure, title holder, and witnesses recorded at 6-DOF derelict collar clamp, keyed by derelict hull [`ObjId`] (`SF.R19`, `Q-36-46`).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub derelict_pins: BTreeMap<ObjId, crate::surface::claim::TenurePin>,
    /// Salvage custody of towed space derelicts, by recovery domain (doc 41 cut RS.8, Q-36-46):
    /// persisted as one `tacsim:space:custody:{domain}` document a domain, never in the
    /// auxiliary `tacsim:space:state`.
    #[serde(default, skip)]
    pub space_custody: super::custody::SpaceCustodyBook,
    /// Origin blocks `(cluster_id, letter)` from which a carrier hull extracted `strategic_ore` (`SF.R23`, `35b` §5 #15).
    #[serde(default, with = "super::bubble::vec_tuple_map")]
    pub mined_strategic_blocks:
        BTreeMap<ObjId, std::collections::BTreeSet<(mush_core::CanonicalId, char)>>,
    /// Queued radio hails awaiting one-way light-lag (`d / c`) delivery (`SF.R23`, `D-35-10`).
    #[serde(default)]
    pub pending_light_lag_hails: Vec<super::picket::PendingLightLagHail>,
    /// **The collector drone sorties that are over and whose records the excursion book
    /// still holds** (doc 44 unit MW.12; Q-44-27): each is closed by the mining tick and
    /// dropped from here once the book no longer holds it.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub sorties_to_close: Vec<super::sortie::SortieClose>,
    /// Bubble domains quarantined at boot due to an unreadable `tacsim:space:bubble:{domain}` document (`SF.R21`, `35c` §6.3).
    #[serde(default, skip)]
    pub quarantined_bubbles: std::collections::BTreeSet<DomainId>,
    /// Hulls quarantined at boot due to an unreadable per-hull space document (`SF.R21`, `35c` §6.3).
    #[serde(default, skip)]
    pub quarantined_hulls: std::collections::BTreeSet<ObjId>,
}

impl SpaceBubbleBook {
    /// Return a copy of `self` with the per-entity maps (`by_domain`, `free_flights`,
    /// `cluster_sessions`, `derelicts`, `docking_sessions`, `propellant_ledgers`) cleared, for
    /// auxiliary store diffing (`SF.R21`; `cluster_sessions` since `SF.R27`).
    #[must_use]
    pub fn without_per_entity_maps(&self) -> Self {
        let mut aux = self.clone();
        aux.by_domain.clear();
        aux.free_flights.clear();
        aux.cluster_sessions.clear();
        aux.derelicts.clear();
        aux.docking_sessions.clear();
        aux.propellant_ledgers.clear();
        aux.space_custody = super::custody::SpaceCustodyBook::default();
        aux.quarantined_bubbles.clear();
        aux.quarantined_hulls.clear();
        aux
    }

    /// **End `hull`'s cluster session** (doc 44 unit MW.12): she has flown on, or the session
    /// has lapsed. Every drone she left out is left behind: its sortie is over, it brings
    /// nothing, and its record is queued to leave the excursion book
    /// ([`Self::sorties_to_close`]).
    pub fn end_cluster_session(&mut self, hull: ObjId) {
        if let Some(session) = self.cluster_sessions.remove(&hull) {
            self.sorties_to_close.extend(
                session
                    .active_drones
                    .iter()
                    .map(|drone| super::sortie::SortieClose::of(drone.excursion_id)),
            );
        }
    }

    /// Borrow the linkdead state for `hull`, if any (`SF.R13`, `D-35-7`).
    #[must_use]
    pub fn linkdead_state(&self, hull: ObjId) -> Option<&SpaceLinkdeadState> {
        self.linkdead_hulls.get(&hull)
    }

    /// Borrow the active interdiction bubble for `hull`, if any (`SF.R12`).
    #[must_use]
    pub fn active_for_hull(&self, hull: ObjId) -> Option<&ActiveInterdictionBubble> {
        self.by_domain
            .values()
            .find(|active| active.contains_carrier(hull))
    }

    /// Mutably borrow the active interdiction bubble for `hull`, if any (`SF.R12`).
    pub fn active_for_hull_mut(&mut self, hull: ObjId) -> Option<&mut ActiveInterdictionBubble> {
        self.by_domain
            .values_mut()
            .find(|active| active.contains_carrier(hull))
    }

    /// Borrow the active interdiction bubble for `domain`, if any (`SF.R12`).
    #[must_use]
    pub fn active_for_domain(&self, domain: DomainId) -> Option<&ActiveInterdictionBubble> {
        self.by_domain.get(&domain)
    }

    /// Mutably borrow the active interdiction bubble for `domain`, if any (`SF.R12`).
    pub fn active_for_domain_mut(
        &mut self,
        domain: DomainId,
    ) -> Option<&mut ActiveInterdictionBubble> {
        self.by_domain.get_mut(&domain)
    }

    /// Remove and return the active interdiction bubble containing `hull`, or detach `hull` from
    /// a multi-carrier domain bubble (`SF.R12`, `SF.R18`).
    pub fn remove_carrier_from_active(&mut self, hull: ObjId) -> Option<ActiveInterdictionBubble> {
        let domain = self
            .by_domain
            .iter()
            .find_map(|(&dom, a)| a.contains_carrier(hull).then_some(dom))?;
        let mut active = self.by_domain.remove(&domain)?;
        if active.carriers.len() > 1 {
            let mut snapshot = active.clone();
            if let Some(removed) = active.carriers.remove(&hull) {
                snapshot.hull = hull;
                snapshot.carrier_ship_id = removed.ship_id.clone();
                snapshot.leg_cursor = removed.leg_cursor;
                active.bubble.ships.remove(&removed.ship_id);
                active.ship_hulls.remove(&removed.ship_id);
            }
            if let Some(picket) = active.picket.as_mut() {
                picket.carrier_inspection_status.remove(&hull);
                picket.carrier_inspection_outcome.remove(&hull);
            }
            if active.hull == hull
                && let Some(first) = active.carriers.values().next().cloned()
            {
                active.hull = first.hull;
                active.carrier_ship_id = first.ship_id;
                active.leg_cursor = first.leg_cursor;
            }
            self.by_domain.insert(domain, active);
            Some(snapshot)
        } else {
            Some(active)
        }
    }

    /// Borrow the most recent completed interdiction bubble for `hull`, if any.
    #[must_use]
    pub fn completed_for_hull(&self, hull: ObjId) -> Option<&CompletedInterdictionBubble> {
        self.completed.get(&hull)
    }

    /// Borrow the open-epoch derelict record for `hull`, if any (`D-35-12`).
    #[must_use]
    pub fn derelict_for_hull(&self, hull: ObjId) -> Option<&SpaceDerelictRecord> {
        self.derelicts.get(&hull)
    }

    /// Borrow the active Tier-1 free-flight record for `hull`, if any (`SF.R4`, `D-35-5`).
    #[must_use]
    pub fn free_flight_for_hull(&self, hull: ObjId) -> Option<&SpaceFreeFlightRecord> {
        self.free_flights.get(&hull)
    }

    /// Mutably borrow the active Tier-1 free-flight record for `hull`, if any (`SF.R4`, `D-35-5`).
    pub fn free_flight_for_hull_mut(&mut self, hull: ObjId) -> Option<&mut SpaceFreeFlightRecord> {
        self.free_flights.get_mut(&hull)
    }

    /// Borrow the live propellant ledger for `hull` (`SF.R4`, `D-35-6`).
    #[must_use]
    pub fn propellant_ledger(&self, hull: ObjId) -> Option<&HullPropellantLedger> {
        self.propellant_ledgers.get(&hull)
    }

    /// Mutably borrow or insert the live propellant ledger for `hull` (`SF.R4`, `D-35-6`).
    pub fn propellant_ledger_mut(&mut self, hull: ObjId) -> &mut HullPropellantLedger {
        self.propellant_ledgers.entry(hull).or_default()
    }

    /// Allocate the next monotonic sequence number for a [`crate::port::burn::PendingSpaceBurn`].
    pub fn alloc_space_burn_seq(&mut self) -> u32 {
        self.alloc_space_burn_seq_above(0)
    }

    /// [`Self::alloc_space_burn_seq`], never at or below `landed_high`, the highest sequence
    /// the hull's receipt row holds (doc 35 cut SF.R26b). The allocator is written with the
    /// book; a store that lost its last write must not hand out a sequence that has landed.
    pub fn alloc_space_burn_seq_above(&mut self, landed_high: u32) -> u32 {
        let floor = landed_high.saturating_sub(1_000_000);
        self.next_space_burn_seq = self.next_space_burn_seq.max(floor).saturating_add(1);
        1_000_000_u32.saturating_add(self.next_space_burn_seq)
    }

    /// Return whether `hull` is currently stepped out of the live world tick for a 6-DOF
    /// [`super::docking::DockingSession`] (`Q-35-5`, `D-35-14`).
    #[must_use]
    pub fn is_hull_paused_for_docking(&self, hull: ObjId) -> bool {
        self.docking_sessions
            .get(&hull)
            .is_some_and(|s| s.paused_from_world_tick)
    }

    /// Allocate a unique docking session ID (`"dock.<hull>.<seq>"`).
    pub fn alloc_docking_session_id(&mut self, hull: ObjId) -> String {
        self.next_docking_session_seq = self.next_docking_session_seq.saturating_add(1);
        format!("dock.{}.{}", hull.0, self.next_docking_session_seq)
    }

    pub(crate) fn alloc_recovery_op_id(&mut self) -> Option<RecoveryOpId> {
        self.next_recovery_op_id = self.next_recovery_op_id.saturating_add(1);
        RecoveryOpId::new(self.next_recovery_op_id).ok()
    }
}

/// **Put `hull` in free flight, or end it with `None`**: the one writer of a flight that begins or
/// ends, so whoever reads her voyage in a port feed is told each time.
pub(crate) fn set_free_flight(w: &mut World, hull: ObjId, flight: Option<SpaceFreeFlightRecord>) {
    let Some(book) = w.module_state_mut::<SpaceBubbleBook>() else {
        return;
    };
    match flight {
        Some(record) => book.free_flights.insert(hull, record),
        None => book.free_flights.remove(&hull),
    };
    crate::panel_marks::voyage_changed(w, hull);
}

/// Apply an authoritative [`BubbleInputCommand`] to the active interdiction bubble for `hull`,
/// recording the command on its deterministic [`BubbleInputTape`], appending a snapshot, filing
/// what each crew is told of it ([`super::combat_rows`]), and logging any resulting combat impacts to both hulls' black-box flight recorders in
/// [`SalvageClaimBook`] (`SF.R2`, `SF.R3`, `D-35-1`, `D-35-12`).
pub fn apply_bubble_command(
    w: &mut World,
    hull: ObjId,
    cmd: BubbleInputCommand,
) -> Vec<crate::space::bubble::SpaceCombatEvent> {
    let at_ic = w.world_ic_now().at;
    let Some(book) = w.module_state_mut::<SpaceBubbleBook>() else {
        return Vec::new();
    };
    let Some(active) = book.active_for_hull_mut(hull) else {
        return Vec::new();
    };
    let held = Tracks::of(active);
    let events = active.tape.record_and_apply(&mut active.bubble, cmd);
    super::combat_rows::file(active, &held, &events);
    active.compact_tape_if_needed();
    if events.is_empty() {
        return events;
    }
    let carrier_ship_id = active.carrier_ship_id_for(hull).to_owned();
    let carrier_state = active
        .bubble
        .ships
        .get(&carrier_ship_id)
        .map(|s| match s.status {
            HullStatus::Operational => OperationalState::Operational,
            HullStatus::DisabledDerelict { .. } => OperationalState::Disabled,
        })
        .unwrap_or(OperationalState::Operational);
    let interdictor_state = active
        .bubble
        .ships
        .get(&active.interdictor_ship_id)
        .map(|s| match s.status {
            HullStatus::Operational => OperationalState::Operational,
            HullStatus::DisabledDerelict { .. } => OperationalState::Disabled,
        })
        .unwrap_or(OperationalState::Operational);
    let interdictor_hull = active.interdictor_hull;
    let interdictor_ship_id = active.interdictor_ship_id.clone();

    if let Some(salvage_book) = w.module_state_mut::<SalvageClaimBook>() {
        let _ = record_space_combat_to_black_box(
            salvage_book,
            hull,
            &carrier_ship_id,
            Some(interdictor_hull),
            &events,
            carrier_state,
            at_ic,
        );
        let _ = record_space_combat_to_black_box(
            salvage_book,
            interdictor_hull,
            &interdictor_ship_id,
            Some(hull),
            &events,
            interdictor_state,
            at_ic,
        );
    }
    events
}

/// Mark the active interdiction bubble for `hull` as cleared (disabling any remaining
/// hostile interdictors and clearing in-flight ordnance) so the next [`SPACE_TICK`] fire
/// closes the bubble and resumes the carrier's [`CarrierJourney`].
pub fn clear_interdiction_bubble(w: &mut World, hull: ObjId) -> bool {
    let Some(book) = w.module_state_mut::<SpaceBubbleBook>() else {
        return false;
    };
    let Some(active) = book.active_for_hull_mut(hull) else {
        return false;
    };
    active.cleared = true;
    active.bubble.torpedoes.clear();
    active.bubble.railgun_slugs.clear();
    let carrier_parties: std::collections::BTreeSet<PartyId> = if active.carriers.is_empty() {
        std::collections::BTreeSet::from([CARRIER_PARTY])
    } else {
        active.carriers.values().map(|c| c.party).collect()
    };
    for ship in active.bubble.ships.values_mut() {
        if !carrier_parties.contains(&ship.party) && ship.status == HullStatus::Operational {
            ship.status = HullStatus::DisabledDerelict {
                epoch_open: true,
                life_support_remaining_s: DERELICT_LIFE_SUPPORT_S,
            };
            ship.thrust_mps2 = [0, 0, 0];
            ship.thrust_mmps2 = [0, 0, 0];
        }
    }
    true
}

/// Store document key under which auxiliary [`SpacePersistedState`] is persisted in the `"tacsim"` namespace (`SF.R8`, `SF.R21`, `D-35-12`).
pub const SPACE_STATE_KEY: &str = "tacsim:space:state";

/// Prefix shared by all space persistence keys (`tacsim:space:*`).
pub const SPACE_KEY_PREFIX: &str = "tacsim:space:";

/// Per-domain active bubble store key prefix (`tacsim:space:bubble:{domain}`, `SF.R21`, `35c` §6.2).
pub const SPACE_BUBBLE_PREFIX: &str = "tacsim:space:bubble:";

/// Per-hull free-flight store key prefix (`tacsim:space:flight:{hull}`, `SF.R21`, `35c` §6.2).
pub const SPACE_FLIGHT_PREFIX: &str = "tacsim:space:flight:";

/// Per-hull orbital cluster session store key prefix (`tacsim:space:cluster:{hull}`, `SF.R27`,
/// doc 35d §6.1): a hull at a cluster drifts every tick, and writes her own small document for
/// it, not the shared one.
pub const SPACE_CLUSTER_PREFIX: &str = "tacsim:space:cluster:";

/// Per-hull derelict store key prefix (`tacsim:space:derelict:{hull}`, `SF.R21`, `35c` §6.2).
pub const SPACE_DERELICT_PREFIX: &str = "tacsim:space:derelict:";

/// Per-hull docking session store key prefix (`tacsim:space:docking:{hull}`, `SF.R21`, `35c` §6.2).
pub const SPACE_DOCKING_PREFIX: &str = "tacsim:space:docking:";

/// Per-hull propellant ledger store key prefix (`tacsim:space:ledger:{hull}`, `SF.R21`, `35c` §6.2).
pub const SPACE_LEDGER_PREFIX: &str = "tacsim:space:ledger:";

/// Per-domain salvage custody store key prefix (`tacsim:space:custody:{domain}`, doc 41 cut RS.8).
pub const SPACE_CUSTODY_PREFIX: &str = "tacsim:space:custody:";

/// Schema format version for [`SpacePersistedState`] and per-entity space documents.
pub const SPACE_STATE_FORMAT: u16 = 1;

/// Format the per-domain store key for an active bubble (`tacsim:space:bubble:{domain}`).
#[must_use]
pub fn space_bubble_key(domain: DomainId) -> String {
    format!("{SPACE_BUBBLE_PREFIX}{}", domain.0)
}

/// Format the per-hull store key for a free-flight record (`tacsim:space:flight:{hull}`).
#[must_use]
pub fn space_flight_key(hull: ObjId) -> String {
    format!("{SPACE_FLIGHT_PREFIX}{}", hull.0)
}

/// Format the per-hull store key for an orbital cluster session (`tacsim:space:cluster:{hull}`).
#[must_use]
pub fn space_cluster_key(hull: ObjId) -> String {
    format!("{SPACE_CLUSTER_PREFIX}{}", hull.0)
}

/// Format the per-hull store key for a derelict record (`tacsim:space:derelict:{hull}`).
#[must_use]
pub fn space_derelict_key(hull: ObjId) -> String {
    format!("{SPACE_DERELICT_PREFIX}{}", hull.0)
}

/// Format the per-hull store key for a docking session (`tacsim:space:docking:{hull}`).
#[must_use]
pub fn space_docking_key(hull: ObjId) -> String {
    format!("{SPACE_DOCKING_PREFIX}{}", hull.0)
}

/// Format the per-hull store key for a propellant ledger (`tacsim:space:ledger:{hull}`).
#[must_use]
pub fn space_ledger_key(hull: ObjId) -> String {
    format!("{SPACE_LEDGER_PREFIX}{}", hull.0)
}

/// Format the per-domain store key for a salvage custody document (`tacsim:space:custody:{domain}`).
#[must_use]
pub fn space_custody_key(domain: DomainId) -> String {
    format!("{SPACE_CUSTODY_PREFIX}{}", domain.0)
}

/// Per-domain salvage custody store document (`tacsim:space:custody:{domain}`, doc 41 cut RS.8,
/// Q-36-46): the custody rows of the derelicts recovered in one domain, as a ground site's
/// record holds its own.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedCustodyDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Domain identity matching the key suffix.
    pub domain: DomainId,
    /// The rows, at most [`super::custody::MAX_SPACE_CUSTODY`].
    pub rows: Vec<crate::surface::salvage::SalvageCustody>,
}

/// Per-domain active bubble store document (`tacsim:space:bubble:{domain}`, `SF.R21`, `35c` §6.2).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedBubbleDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Domain identity matching the key suffix.
    pub domain: DomainId,
    /// Persisted [`ActiveInterdictionBubble`]. In a document that names its `parts`, the
    /// record's `snapshots` and its tape's `initial_snapshot` are not here but in their own
    /// documents (doc 47 unit CO.12, [`super::save`]).
    pub bubble: ActiveInterdictionBubble,
    /// The slots of the record's snapshots (doc 47 unit CO.12). Absent from a record written
    /// whole, as every record was before it.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub parts: Option<super::save::BubbleParts>,
}

/// Per-hull free-flight store document (`tacsim:space:flight:{hull}`, `SF.R21`, `35c` §6.2).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedFlightDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Hull identity matching the key suffix.
    pub hull: ObjId,
    /// Persisted [`SpaceFreeFlightRecord`].
    pub flight: SpaceFreeFlightRecord,
}

/// Per-hull orbital cluster session store document (`tacsim:space:cluster:{hull}`, `SF.R27`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedClusterDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Hull identity matching the key suffix.
    pub hull: ObjId,
    /// Persisted [`super::mining::ActiveClusterMiningSession`].
    pub session: super::mining::ActiveClusterMiningSession,
}

/// Per-hull derelict store document (`tacsim:space:derelict:{hull}`, `SF.R21`, `35c` §6.2).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedDerelictDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Hull identity matching the key suffix.
    pub hull: ObjId,
    /// Persisted [`SpaceDerelictRecord`].
    pub derelict: SpaceDerelictRecord,
}

/// Per-hull docking session store document (`tacsim:space:docking:{hull}`, `SF.R21`, `35c` §6.2).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedDockingDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Hull identity matching the key suffix.
    pub hull: ObjId,
    /// Persisted [`super::docking::DockingSession`].
    pub session: super::docking::DockingSession,
}

/// Per-hull propellant ledger store document (`tacsim:space:ledger:{hull}`, `SF.R21`, `35c` §6.2).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PersistedLedgerDoc {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Hull identity matching the key suffix.
    pub hull: ObjId,
    /// Persisted [`HullPropellantLedger`].
    pub ledger: HullPropellantLedger,
}

/// Durable store snapshot of [`SpaceBubbleBook`], [`SalvageClaimBook`], and `mush-sim`
/// [`mush_sim::tick::StandingOrderBook`] (`SF.R8`, `SF.R21`, `D-35-12`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SpacePersistedState {
    /// Schema format version ([`SPACE_STATE_FORMAT`]).
    pub format: u16,
    /// Persisted [`SpaceBubbleBook`] state.
    pub book: SpaceBubbleBook,
    /// Persisted [`SalvageClaimBook`] state (48-hour salvage claims, recovery records, black-box tapes).
    pub salvage: SalvageClaimBook,
    /// Persisted `mush-sim` [`mush_sim::tick::StandingOrderBook`] (`SF.R21`, `D-35-9`).
    #[serde(default)]
    pub standing_orders: mush_sim::tick::StandingOrderBook,
}

impl SpacePersistedState {
    /// Construct an empty state at [`SPACE_STATE_FORMAT`].
    #[must_use]
    pub fn empty() -> Self {
        Self {
            format: SPACE_STATE_FORMAT,
            book: SpaceBubbleBook::default(),
            salvage: SalvageClaimBook::new(),
            standing_orders: mush_sim::tick::StandingOrderBook::default(),
        }
    }
}

/// Decode and validate one `tacsim:space:*` KV entry into `store` (`SF.R8`, `SF.R10`, `SF.R21`, `35c` §6.2).
///
/// Any malformed, format-mismatched, or key-vs-inner-identity-mismatched document quarantines
/// space state (`store.space_state = None; store.space_state_held = true`) so it fails closed
/// and is never overwritten.
pub fn load_space_kv_entry(store: &mut TacsimStore, key: &str, value: &serde_json::Value) {
    if store.space_state_held && store.space_state.is_none() {
        return;
    }
    store.space_state_held = true;
    let mut state = store
        .space_state
        .take()
        .unwrap_or_else(SpacePersistedState::empty);

    let ok = if key == SPACE_STATE_KEY {
        match serde_json::from_value::<SpacePersistedState>(value.clone()) {
            Ok(aux) if aux.format == SPACE_STATE_FORMAT => {
                let mut merged_book = aux.book;
                for (dom, b) in state.book.by_domain {
                    merged_book.by_domain.insert(dom, b);
                }
                for (h, f) in state.book.free_flights {
                    merged_book.free_flights.insert(h, f);
                }
                for (h, c) in state.book.cluster_sessions {
                    merged_book.cluster_sessions.insert(h, c);
                }
                for (h, d) in state.book.derelicts {
                    merged_book.derelicts.insert(h, d);
                }
                for (h, s) in state.book.docking_sessions {
                    merged_book.docking_sessions.insert(h, s);
                }
                for (h, l) in state.book.propellant_ledgers {
                    merged_book.propellant_ledgers.insert(h, l);
                }
                merged_book.space_custody = state.book.space_custody;
                merged_book.quarantined_bubbles = state.book.quarantined_bubbles;
                merged_book.quarantined_hulls = state.book.quarantined_hulls;
                state.book = merged_book;
                state.salvage = aux.salvage;
                state.standing_orders = aux.standing_orders;
                true
            }
            _ => false,
        }
    } else if key.starts_with(super::save::SPACE_BUBBLE_SNAPSHOT_PREFIX) {
        // Doc 47 unit CO.12: one of an open bubble's snapshots, put back into its record
        // once every key is read (`super::save::finish_space_kv_load`).
        super::save::stash_bubble_snapshot(store, key, value)
    } else if let Some((dom, true)) = key
        .strip_prefix(SPACE_BUBBLE_PREFIX)
        .and_then(|d| d.parse::<u64>().ok())
        .map(|d| (DomainId(d), super::save::names_its_parts(value)))
    {
        // Doc 47 unit CO.12: a record saved without its snapshots waits for them.
        super::save::stash_bubble_core(store, dom, key, value);
        true
    } else if let Some(dom_str) = key.strip_prefix(SPACE_BUBBLE_PREFIX) {
        match (
            dom_str.parse::<u64>().ok().map(DomainId),
            serde_json::from_value::<PersistedBubbleDoc>(value.clone()),
        ) {
            (Some(dom), Ok(doc))
                if doc.format == SPACE_STATE_FORMAT
                    && doc.domain == dom
                    && doc.bubble.domain == dom =>
            {
                state.book.by_domain.insert(dom, doc.bubble);
                true
            }
            (Some(dom), _) => {
                state.book.quarantined_bubbles.insert(dom);
                tracing::warn!(%key, domain = dom.0, "tacsim: space bubble document is unreadable; domain quarantined");
                true
            }
            _ => false,
        }
    } else if let Some(dom_str) = key.strip_prefix(SPACE_CUSTODY_PREFIX) {
        // Doc 41 cut RS.8: a custody document that does not read holds the whole space state
        // for staff repair: a claim is never dropped silently.
        match (
            dom_str.parse::<u64>().ok().map(DomainId),
            serde_json::from_value::<PersistedCustodyDoc>(value.clone()),
        ) {
            (Some(dom), Ok(doc))
                if doc.format == SPACE_STATE_FORMAT
                    && doc.domain == dom
                    && doc.rows.len() <= super::custody::MAX_SPACE_CUSTODY =>
            {
                state.book.space_custody.restore(dom, doc.rows);
                true
            }
            _ => false,
        }
    } else if let Some(hull_str) = key.strip_prefix(SPACE_CLUSTER_PREFIX) {
        match (
            hull_str.parse::<u32>().ok().map(ObjId),
            serde_json::from_value::<PersistedClusterDoc>(value.clone()),
        ) {
            (Some(hull), Ok(doc))
                if doc.format == SPACE_STATE_FORMAT
                    && doc.hull == hull
                    && doc.session.hull == hull =>
            {
                state.book.cluster_sessions.insert(hull, doc.session);
                true
            }
            (Some(hull), _) => {
                state.book.quarantined_hulls.insert(hull);
                tracing::warn!(%key, hull = hull.0, "tacsim: space cluster session document is unreadable; hull quarantined");
                true
            }
            _ => false,
        }
    } else if let Some(hull_str) = key.strip_prefix(SPACE_FLIGHT_PREFIX) {
        match (
            hull_str.parse::<u32>().ok().map(ObjId),
            serde_json::from_value::<PersistedFlightDoc>(value.clone()),
        ) {
            (Some(hull), Ok(doc))
                if doc.format == SPACE_STATE_FORMAT
                    && doc.hull == hull
                    && doc.flight.hull == hull =>
            {
                state.book.free_flights.insert(hull, doc.flight);
                true
            }
            (Some(hull), _) => {
                state.book.quarantined_hulls.insert(hull);
                tracing::warn!(%key, hull = hull.0, "tacsim: space flight document is unreadable; hull quarantined");
                true
            }
            _ => false,
        }
    } else if let Some(hull_str) = key.strip_prefix(SPACE_DERELICT_PREFIX) {
        match (
            hull_str.parse::<u32>().ok().map(ObjId),
            serde_json::from_value::<PersistedDerelictDoc>(value.clone()),
        ) {
            (Some(hull), Ok(doc))
                if doc.format == SPACE_STATE_FORMAT
                    && doc.hull == hull
                    && doc.derelict.hull == hull =>
            {
                state.book.derelicts.insert(hull, doc.derelict);
                true
            }
            (Some(hull), _) => {
                state.book.quarantined_hulls.insert(hull);
                tracing::warn!(%key, hull = hull.0, "tacsim: space derelict document is unreadable; hull quarantined");
                true
            }
            _ => false,
        }
    } else if let Some(hull_str) = key.strip_prefix(SPACE_DOCKING_PREFIX) {
        match (
            hull_str.parse::<u32>().ok().map(ObjId),
            serde_json::from_value::<PersistedDockingDoc>(value.clone()),
        ) {
            (Some(hull), Ok(doc))
                if doc.format == SPACE_STATE_FORMAT
                    && doc.hull == hull
                    && doc.session.hull_id == hull =>
            {
                state.book.docking_sessions.insert(hull, doc.session);
                true
            }
            (Some(hull), _) => {
                state.book.quarantined_hulls.insert(hull);
                tracing::warn!(%key, hull = hull.0, "tacsim: space docking document is unreadable; hull quarantined");
                true
            }
            _ => false,
        }
    } else if let Some(hull_str) = key.strip_prefix(SPACE_LEDGER_PREFIX) {
        match (
            hull_str.parse::<u32>().ok().map(ObjId),
            serde_json::from_value::<PersistedLedgerDoc>(value.clone()),
        ) {
            (Some(hull), Ok(doc)) if doc.format == SPACE_STATE_FORMAT && doc.hull == hull => {
                state.book.propellant_ledgers.insert(hull, doc.ledger);
                true
            }
            (Some(hull), _) => {
                state.book.quarantined_hulls.insert(hull);
                tracing::warn!(%key, hull = hull.0, "tacsim: space ledger document is unreadable; hull quarantined");
                true
            }
            _ => false,
        }
    } else {
        false
    };

    if ok {
        store.space_state = Some(state);
    } else {
        store.space_state = None;
        tracing::warn!(%key, "tacsim: space document is unreadable; held for staff repair");
    }
}

/// Persist the current [`SpaceBubbleBook`], [`SalvageClaimBook`], and `mush-sim`
/// [`mush_sim::tick::StandingOrderBook`] into [`TacsimStore`], emitting dirty-only per-entity
/// [`ModuleWrite::JsonSet`] / [`ModuleWrite::Del`] operations (`tacsim:space:bubble:{domain}`,
/// `tacsim:space:flight:{hull}`, `tacsim:space:derelict:{hull}`, `tacsim:space:docking:{hull}`,
/// `tacsim:space:ledger:{hull}`, `tacsim:space:custody:{domain}`, and auxiliary `tacsim:space:state`) (`SF.R8`, `SF.R21`, `35c` §6.2).
pub fn persist_space_state(ctx: &mut Ctx<'_>) {
    if ctx
        .w
        .module_state::<TacsimStore>()
        .is_some_and(TacsimStore::is_space_state_held)
    {
        return;
    }
    // Fast zero-clone unchanged check: avoid cloning `SpaceBubbleBook`,
    // `SalvageClaimBook`, and `StandingOrderBook` and avoid touching
    // `module_state_mut::<TacsimStore>()` (which bumps `tacsim_rev` and busts
    // `ClientContentQuery`'s L1 cache every 1 s) when nothing mutated.
    {
        let Some(book) = ctx.w.module_state::<SpaceBubbleBook>() else {
            return;
        };
        let salvage = ctx.w.module_state::<SalvageClaimBook>();
        let standing = mush_sim::tick::standing_orders(ctx.w);
        let unchanged = match ctx.w.module_state::<TacsimStore>() {
            Some(store) => match store.space_state.as_ref() {
                Some(prev) => {
                    // Legacy pre-CO.12 bubbles loaded with no `space_bubble_parts`
                    // still fall through once so their snapshots split apart.
                    let all_bubbles_parted = book
                        .by_domain
                        .keys()
                        .all(|d| store.space_bubble_parts.contains_key(d));
                    all_bubbles_parted
                        && prev.book == *book
                        && salvage.map_or_else(
                            || prev.salvage == SalvageClaimBook::new(),
                            |s| prev.salvage == *s,
                        )
                        && standing.map_or_else(
                            || prev.standing_orders == mush_sim::tick::StandingOrderBook::default(),
                            |s| prev.standing_orders == *s,
                        )
                }
                None => {
                    *book == SpaceBubbleBook::default()
                        && salvage.is_none_or(|s| *s == SalvageClaimBook::new())
                        && standing
                            .is_none_or(|s| *s == mush_sim::tick::StandingOrderBook::default())
                }
            },
            None => false,
        };
        if unchanged {
            return;
        }
    }
    // Doc 47 unit CO.12: the open bubbles are most of the book and most of every bubble is
    // its snapshots, so the bubbles are neither copied nor compared whole here. The book is
    // copied with its bubbles lifted out, and the bubbles are diffed against the last save's
    // copies in place (`super::save`).
    let Some(rest) = ctx.w.module_state_mut::<SpaceBubbleBook>().map(|book| {
        let bubbles = std::mem::take(&mut book.by_domain);
        let rest = book.clone();
        book.by_domain = bubbles;
        rest
    }) else {
        return;
    };

    let salvage = ctx
        .w
        .module_state::<SalvageClaimBook>()
        .cloned()
        .unwrap_or_else(SalvageClaimBook::new);
    let standing_orders = mush_sim::tick::standing_orders_snapshot(ctx.w);
    let snapshot = SpacePersistedState {
        format: SPACE_STATE_FORMAT,
        book: rest,
        salvage,
        standing_orders,
    };
    let (mut prev, mut parts) = ctx
        .w
        .module_state_mut::<TacsimStore>()
        .map(|store| (store.space_state.take(), super::save::take_parts(store)))
        .unwrap_or_default();
    let had_prev = prev.is_some();
    // The last save's bubbles, kept whole: the cache is the record as the store holds it.
    let mut saved_bubbles = prev
        .as_mut()
        .map(|p| std::mem::take(&mut p.book.by_domain))
        .unwrap_or_default();

    // 1. Per-domain active bubbles (`tacsim:space:bubble:{domain}` and their snapshots,
    //    `tacsim:space:bubble_snapshot:{domain}:{slot}`).
    if let Some(book) = ctx.w.module_state::<SpaceBubbleBook>() {
        super::save::save_bubbles(&book.by_domain, &mut saved_bubbles, &mut parts, ctx.out);
    }

    // 2. Per-hull free-flight records (`tacsim:space:flight:{hull}`).
    for (&hull, flight) in &snapshot.book.free_flights {
        if prev.as_ref().and_then(|p| p.book.free_flights.get(&hull)) != Some(flight) {
            let doc = PersistedFlightDoc {
                format: SPACE_STATE_FORMAT,
                hull,
                flight: flight.clone(),
            };
            if let Ok(value) = serde_json::to_value(&doc) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new(space_flight_key(hull)),
                        value,
                    },
                );
            }
        }
    }
    if let Some(p) = &prev {
        for &hull in p.book.free_flights.keys() {
            if !snapshot.book.free_flights.contains_key(&hull) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::Del {
                        key: SmolStr::new(space_flight_key(hull)),
                    },
                );
            }
        }
    }

    // 2b. Per-hull orbital cluster sessions (`tacsim:space:cluster:{hull}`, `SF.R27`).
    for (&hull, session) in &snapshot.book.cluster_sessions {
        if prev
            .as_ref()
            .and_then(|p| p.book.cluster_sessions.get(&hull))
            != Some(session)
        {
            let doc = PersistedClusterDoc {
                format: SPACE_STATE_FORMAT,
                hull,
                session: session.clone(),
            };
            if let Ok(value) = serde_json::to_value(&doc) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new(space_cluster_key(hull)),
                        value,
                    },
                );
            }
        }
    }
    if let Some(p) = &prev {
        for &hull in p.book.cluster_sessions.keys() {
            if !snapshot.book.cluster_sessions.contains_key(&hull) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::Del {
                        key: SmolStr::new(space_cluster_key(hull)),
                    },
                );
            }
        }
    }

    // 3. Per-hull derelict records (`tacsim:space:derelict:{hull}`).
    for (&hull, derelict) in &snapshot.book.derelicts {
        if prev.as_ref().and_then(|p| p.book.derelicts.get(&hull)) != Some(derelict) {
            let doc = PersistedDerelictDoc {
                format: SPACE_STATE_FORMAT,
                hull,
                derelict: derelict.clone(),
            };
            if let Ok(value) = serde_json::to_value(&doc) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new(space_derelict_key(hull)),
                        value,
                    },
                );
            }
        }
    }
    if let Some(p) = &prev {
        for &hull in p.book.derelicts.keys() {
            if !snapshot.book.derelicts.contains_key(&hull) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::Del {
                        key: SmolStr::new(space_derelict_key(hull)),
                    },
                );
            }
        }
    }

    // 4. Per-hull docking sessions (`tacsim:space:docking:{hull}`).
    for (&hull, session) in &snapshot.book.docking_sessions {
        if prev
            .as_ref()
            .and_then(|p| p.book.docking_sessions.get(&hull))
            != Some(session)
        {
            let doc = PersistedDockingDoc {
                format: SPACE_STATE_FORMAT,
                hull,
                session: session.clone(),
            };
            if let Ok(value) = serde_json::to_value(&doc) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new(space_docking_key(hull)),
                        value,
                    },
                );
            }
        }
    }
    if let Some(p) = &prev {
        for &hull in p.book.docking_sessions.keys() {
            if !snapshot.book.docking_sessions.contains_key(&hull) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::Del {
                        key: SmolStr::new(space_docking_key(hull)),
                    },
                );
            }
        }
    }

    // 5. Per-hull propellant ledgers (`tacsim:space:ledger:{hull}`).
    for (&hull, ledger) in &snapshot.book.propellant_ledgers {
        if prev
            .as_ref()
            .and_then(|p| p.book.propellant_ledgers.get(&hull))
            != Some(ledger)
        {
            let doc = PersistedLedgerDoc {
                format: SPACE_STATE_FORMAT,
                hull,
                ledger: ledger.clone(),
            };
            if let Ok(value) = serde_json::to_value(&doc) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new(space_ledger_key(hull)),
                        value,
                    },
                );
            }
        }
    }
    if let Some(p) = &prev {
        for &hull in p.book.propellant_ledgers.keys() {
            if !snapshot.book.propellant_ledgers.contains_key(&hull) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::Del {
                        key: SmolStr::new(space_ledger_key(hull)),
                    },
                );
            }
        }
    }

    // 6. Per-domain salvage custody (`tacsim:space:custody:{domain}`, doc 41 cut RS.8).
    for (&domain, rows) in snapshot.book.space_custody.documents() {
        if prev
            .as_ref()
            .and_then(|p| p.book.space_custody.documents().get(&domain))
            != Some(rows)
        {
            let doc = PersistedCustodyDoc {
                format: SPACE_STATE_FORMAT,
                domain,
                rows: rows.clone(),
            };
            if let Ok(value) = serde_json::to_value(&doc) {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new(space_custody_key(domain)),
                        value,
                    },
                );
            }
        }
    }
    if let Some(p) = &prev {
        for &domain in p.book.space_custody.documents().keys() {
            if !snapshot
                .book
                .space_custody
                .documents()
                .contains_key(&domain)
            {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::Del {
                        key: SmolStr::new(space_custody_key(domain)),
                    },
                );
            }
        }
    }

    // 7. Auxiliary space state (`tacsim:space:state`), written only when auxiliary fields change.
    let aux_now = SpacePersistedState {
        format: SPACE_STATE_FORMAT,
        book: snapshot.book.without_per_entity_maps(),
        salvage: snapshot.salvage.clone(),
        standing_orders: snapshot.standing_orders.clone(),
    };
    let aux_changed = match &prev {
        Some(p) => {
            let aux_prev = SpacePersistedState {
                format: p.format,
                book: p.book.without_per_entity_maps(),
                salvage: p.salvage.clone(),
                standing_orders: p.standing_orders.clone(),
            };
            aux_prev != aux_now
        }
        None => {
            aux_now.book != SpaceBubbleBook::default()
                || aux_now.salvage != SalvageClaimBook::new()
                || aux_now.standing_orders != mush_sim::tick::StandingOrderBook::default()
        }
    };
    let aux_written = !aux_changed
        || match serde_json::to_value(&aux_now) {
            Ok(value) => {
                crate::store::push_op(
                    ctx.out,
                    ModuleWrite::JsonSet {
                        key: SmolStr::new_static(SPACE_STATE_KEY),
                        value,
                    },
                );
                true
            }
            Err(error) => {
                tracing::error!(%error, "tacsim: space state did not encode");
                false
            }
        };

    // The bubbles were written above whatever else did, so the cache keeps them; the rest
    // of the state is the last save's when the auxiliary document did not encode, and is
    // written again next tick.
    let unchanged_empty = !had_prev
        && saved_bubbles.is_empty()
        && snapshot.book == SpaceBubbleBook::default()
        && snapshot.salvage == SalvageClaimBook::new()
        && snapshot.standing_orders == mush_sim::tick::StandingOrderBook::default();
    let mut kept = match prev {
        Some(prev) if !aux_written => prev,
        _ => snapshot,
    };
    kept.book.by_domain = saved_bubbles;
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        store.space_bubble_parts = parts;
        if !unchanged_empty {
            store.space_state = Some(kept);
            store.space_state_held = true;
        }
    }
    crate::port_operations_feed::space_saved(ctx);
}

/// Hydrate [`SpaceBubbleBook`], [`SalvageClaimBook`], `mush-sim` [`mush_sim::tick::StandingOrderBook`],
/// and [`TacsimStore::space_state`] from the `"tacsim"` boot key-value documents during
/// `TacsimRuleset::on_world_loaded` (`SF.R8`, `SF.R21`, `D-35-12`).
pub fn boot_read(ctx: &mut Ctx<'_>, kv: &[(SmolStr, serde_json::Value)]) {
    let mut has_space_keys = false;
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        store.space_state = None;
        store.space_state_held = false;
        super::save::forget(store);
        for (key, value) in kv {
            if key.as_str() == SPACE_STATE_KEY || key.as_str().starts_with(SPACE_KEY_PREFIX) {
                has_space_keys = true;
                load_space_kv_entry(store, key.as_str(), value);
            }
        }
        super::save::finish_space_kv_load(store);
    }
    if !has_space_keys {
        return;
    }
    let loaded = ctx
        .w
        .module_state::<TacsimStore>()
        .and_then(|s| s.space_state.clone());
    let Some(mut state) = loaded else {
        return;
    };
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        crate::minds::content::ensure_space_mind_sources_installed(store);
    }
    // Doc 44 unit MW.10: an open bubble comes back with the seals it took when it opened.
    // The bubble's record holds each seal's digest (`compact_mind_seal`), and the reload has
    // already rebuilt a seal from it; the hull's attribute is the whole seal, and is taken
    // when it is the same one (`reloaded_seal`). Neither is replaced by what the cast names
    // today: a selection made since changes the next bubble, never this one. A record and a
    // hull that hold no seal leave the actor without a mind.
    for active in state.book.by_domain.values_mut() {
        use super::picket::{reloaded_seal, space_mind_seal_of};
        if let Some(picket) = active.picket.as_mut() {
            picket.corvette_seal = reloaded_seal(
                picket.corvette_seal.take(),
                space_mind_seal_of(ctx.w, picket.corvette_hull),
            );
            picket.raider_seal = reloaded_seal(
                picket.raider_seal.take(),
                space_mind_seal_of(ctx.w, picket.raider_hull),
            );
        } else {
            active.interdictor_seal = reloaded_seal(
                active.interdictor_seal.take(),
                space_mind_seal_of(ctx.w, active.interdictor_hull),
            );
        }
    }
    // Doc 44 units MW.10 and MW.12: a drone that is out comes back with the seal its record
    // names. The drone's object is reused by its bay slot, so the attribute is taken only
    // when it is that same seal; a record with no seal is left with none and does not think.
    for sess in state.book.cluster_sessions.values_mut() {
        for d in &mut sess.active_drones {
            d.mind_seal = super::picket::reloaded_seal(
                d.mind_seal.take(),
                super::picket::space_mind_seal_of(ctx.w, d.excursion_id.tv),
            );
        }
    }
    mush_sim::tick::restore_standing_orders(ctx.w, state.standing_orders.clone());
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        *book = state.book.clone();
    }
    if let Some(salvage) = ctx.w.module_state_mut::<SalvageClaimBook>() {
        *salvage = state.salvage.clone();
    }
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        store.space_state = Some(state);
    }
}

/// Authoritative action id for bubble input tape staging (`SF.R21`, `35b` §3b).
pub const BUBBLE_INPUT_ACTION: &str = "tacsim_space_bubble_input";

/// Authoritative outcome id for [`BUBBLE_INPUT_ACTION`] (`SF.R21`, `35b` §3b).
pub const BUBBLE_INPUT_OUTCOME: &str = "tacsim_space_bubble_input_outcome";

/// Typed state family id for staged bubble input tapes (`SF.R21`, `35b` §3b).
///
/// Doc 35 cut SF.R26c (doc 35d §9a, Q-35d-6 as ruled): this family is an **audit trail**. An
/// in-bubble input is an order on the bubble's own tape, applied by the handler through
/// [`apply_bubble_command`]; the row here records that it was typed, by whom and when, and
/// nothing reads it back into the bubble. `+helm/submit` and `+helm/run` no longer write it:
/// each is one `tacsim_space_customs`, whose own row is its record ([`super::customs`]).
pub const BUBBLE_TAPE_FAMILY: &str = "tacsim.space_bubble_tape";

/// Maximum uncommitted [`PendingBubbleInput`] rows retained per hull (HIGH-44).
pub const MAX_PENDING_BUBBLE_INPUTS_PER_HULL: usize = 8;
/// Global ceiling on uncommitted [`PendingBubbleInput`] rows across all hulls (HIGH-44).
pub const MAX_PENDING_BUBBLE_INPUTS_GLOBAL: usize = 256;
/// Maximum in-flight [`crate::port::burn::PendingSpaceBurn`] rows per hull (HIGH-46).
pub const MAX_PENDING_SPACE_BURNS_PER_HULL: usize = 8;
/// Global ceiling on in-flight [`crate::port::burn::PendingSpaceBurn`] rows across all hulls
/// (HIGH-46).
pub const MAX_PENDING_SPACE_BURNS_GLOBAL: usize = 256;

/// Staged authoritative bubble-input ledger for a hull in `tacsim.space_bubble_tape` (`SF.R21`, `35b` §3b).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct StagedBubbleTapeLedger {
    /// Carrier hull [`ObjId`].
    pub hull: ObjId,
    /// Last staged sequence number (`> 0`).
    pub last_seq: u64,
    /// Bounded tail of staged bubble commands (`<= MAX_BUBBLE_TAPE_ENTRIES`).
    #[serde(default)]
    pub recent: Vec<StagedBubbleTapeEntry>,
}

impl StagedBubbleTapeLedger {
    /// Validate record invariants for the `tacsim.space_bubble_tape` state family.
    pub fn check(&self) -> Result<(), String> {
        if self.hull.0 == 0 || self.last_seq == 0 {
            return Err(
                "a staged bubble tape ledger names a hull and a positive sequence".to_owned(),
            );
        }
        if self.recent.len() > MAX_BUBBLE_TAPE_ENTRIES {
            return Err("a staged bubble tape ledger exceeds MAX_BUBBLE_TAPE_ENTRIES".to_owned());
        }
        Ok(())
    }
}

/// One authoritative bubble input staged through `BubbleInputProvider` (`SF.R21`, `35b` §3b).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct StagedBubbleTapeEntry {
    /// Monotonic sequence number on the hull's bubble input ledger.
    pub seq: u64,
    /// Submitting actor [`ObjId`].
    pub actor: ObjId,
    /// Carrier hull [`ObjId`].
    pub hull: ObjId,
    /// Switch name (`"beam"`, `"lock"`, `"torp"`, `"railgun"`, `"pdc"`, `"heading"`, `"thrust"`, etc.).
    pub switch: String,
    /// World IC timestamp when staged.
    pub at_ic: i64,
    /// Optional [`BubbleInputCommand`] staged by the command.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub cmd: Option<BubbleInputCommand>,
}

/// World-state handles for [`BUBBLE_INPUT_ACTION`] and [`BUBBLE_TAPE_FAMILY`] (`SF.R21`, `35b` §3b).
#[derive(Clone)]
pub struct BubbleInputHandles {
    /// Registered `tacsim_space_bubble_input` action reference.
    pub action: Option<mush_core::DefinitionRef>,
    /// Typed state family handle (`tacsim.space_bubble_tape`).
    pub tapes: mush_core::StateFamilyHandle<ObjId, StagedBubbleTapeLedger>,
    /// Server-authenticated bubble inputs queued by `+tac/*` and `+helm/*` for `BubbleInputProvider` (`SF.R21`, `35b` §3b).
    pub pending_bubble_inputs: Vec<PendingBubbleInput>,
    /// Monotonic sequence allocator for [`Self::pending_bubble_inputs`] (`SF.R21`, `35b` §3b).
    pub next_bubble_input_seq: u64,
    /// Transient tracking of actors with an un-drained `tacsim_port_burn` submission.
    pub pending_burn_submit_actors: std::collections::BTreeSet<ObjId>,
}

/// Outcome descriptor for [`BUBBLE_INPUT_OUTCOME`] (`SF.R21`, `35b` §3b).
pub(crate) fn outcome_descriptor() -> Result<mush_core::DefinitionDescriptor, ModError> {
    crate::port_tick::descriptor(
        "outcome",
        BUBBLE_INPUT_OUTCOME,
        serde_json::json!({"format":1,"fields":["actor","hull","seq","switch"]}),
    )
}

/// Action descriptor for [`BUBBLE_INPUT_ACTION`] (`SF.R21`, `35b` §3b).
pub(crate) fn action_descriptor(
    outcomes: &BTreeMap<String, mush_core::DefinitionRef>,
) -> Result<mush_core::DefinitionDescriptor, ModError> {
    let outcome = outcomes
        .get(BUBBLE_INPUT_OUTCOME)
        .cloned()
        .ok_or_else(|| ModError::msg("the space bubble input outcome did not register"))?;
    crate::port_tick::descriptor(
        "action",
        BUBBLE_INPUT_ACTION,
        serde_json::json!({"format":1,"subject":"self_actor","targets":0,"family":BUBBLE_TAPE_FAMILY}),
    )
    .map(|d| d.with_references(vec![outcome]))
}

/// Register the [`BUBBLE_TAPE_FAMILY`] state family, [`BubbleInputProvider`], and [`BubbleInputHandles`] (`SF.R21`, `SF.R22`).
pub(crate) fn register_bubble_input(
    reg: &mut Registrar<'_>,
    actions: &BTreeMap<String, mush_core::DefinitionRef>,
    outcomes: &BTreeMap<String, mush_core::DefinitionRef>,
    port_families: &crate::port::families::PortFamilies,
) -> Result<(), ModError> {
    use crate::port::families::family_descriptor;
    let tapes = reg.state_family::<ObjId, StagedBubbleTapeLedger, _, _, _, _>(
        family_descriptor(
            BUBBLE_TAPE_FAMILY,
            "tacsim.space_bubble_tape_key.v1",
            "tacsim.space_bubble_tape",
        )?,
        |key: &ObjId| Ok(key.0.to_string()),
        |value: &serde_json::Value| {
            serde_json::from_value(value.clone()).map_err(|e| e.to_string())
        },
        |value: &StagedBubbleTapeLedger| value.check(),
        |value: &StagedBubbleTapeLedger| serde_json::to_value(value).map_err(|e| e.to_string()),
    )?;
    let action = if let Some(action) = actions.get(BUBBLE_INPUT_ACTION).cloned() {
        let outcome = outcomes
            .get(BUBBLE_INPUT_OUTCOME)
            .cloned()
            .ok_or_else(|| ModError::msg("the space bubble input outcome did not register"))?;
        reg.action_provider(
            action.clone(),
            BubbleInputProvider {
                action: action.clone(),
                outcome,
                tapes: tapes.clone(),
                excursions: port_families.excursions.clone(),
            },
        )?;
        Some(action)
    } else {
        None
    };
    reg.state(BubbleInputHandles {
        action,
        tapes,
        pending_bubble_inputs: Vec::new(),
        next_bubble_input_seq: 0,
        pending_burn_submit_actors: std::collections::BTreeSet::new(),
    });
    Ok(())
}

/// Queue a [`PendingBubbleInput`] and submit [`BUBBLE_INPUT_ACTION`] via `Ctx::submit_authoritative` (`SF.R21`, `35b` §3b).
///
/// The submission is the input's audit row ([`BUBBLE_TAPE_FAMILY`]); the input itself has
/// already been applied. It is skipped when the actor already has an action pending. A queued
/// audit row still holds the actor's one slot until it is driven, so a submission that moves
/// goods or money has its own retry (the burn's receipt, the customs ruling's row).
pub fn submit_bubble_input(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    switch: &str,
    cmd: Option<BubbleInputCommand>,
) -> Option<u64> {
    if !ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .is_some_and(|b| b.active_for_hull(hull).is_some())
    {
        return None;
    }
    submit_bubble_input_with_drones(ctx, hull, switch, cmd, Vec::new(), Vec::new())
}

/// **File the close of a collector drone's sortie** (doc 44 unit MW.12; Q-44-27): the
/// acting object, the drone itself, submits [`BUBBLE_INPUT_ACTION`] with the switch
/// `drones_land`, and the provider's prepare takes the sortie's record out of
/// `tacsim.excursion` if the book still holds it.
pub fn submit_drone_landing(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    sortie: crate::surface::excursion::ExcursionId,
) -> Option<u64> {
    submit_bubble_input_with_drones(ctx, hull, "drones_land", None, Vec::new(), vec![sortie])
}

/// Submit collector drone sortie [`crate::surface::excursion::RigRecord`]s into `tacsim.excursion`
/// via [`BUBBLE_INPUT_ACTION`]'s `prepare_authoritative` (`SF.R22`, `D-35-13`).
pub fn submit_drone_excursions(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    drone_excursions: Vec<(ObjId, u8, mush_core::CanonicalId)>,
) -> Option<u64> {
    if drone_excursions.is_empty() {
        return None;
    }
    submit_bubble_input_with_drones(
        ctx,
        hull,
        "drones_launch",
        None,
        drone_excursions,
        Vec::new(),
    )
}

/// Prune any [`PendingBubbleInput`] entries whose `seq` has already been committed onto
/// `tacsim.space_bubble_tape` (HIGH-44).
fn prune_committed_bubble_inputs(ctx: &mut Ctx<'_>) {
    let Some((tapes, pending_keys)) = ctx.w.module_state::<BubbleInputHandles>().map(|handles| {
        let keys: Vec<(ObjId, u64)> = handles
            .pending_bubble_inputs
            .iter()
            .map(|e| (e.hull, e.seq))
            .collect();
        (handles.tapes.clone(), keys)
    }) else {
        return;
    };
    if pending_keys.is_empty() {
        return;
    }
    let mut committed_by_hull: BTreeMap<ObjId, u64> = BTreeMap::new();
    for (hull, _) in &pending_keys {
        if let std::collections::btree_map::Entry::Vacant(slot) = committed_by_hull.entry(*hull) {
            let last_seq = ctx
                .action_state(&tapes, hull)
                .ok()
                .flatten()
                .map_or(0, |ledger| ledger.last_seq);
            slot.insert(last_seq);
        }
    }
    if let Some(handles) = ctx.w.module_state_mut::<BubbleInputHandles>() {
        handles.pending_bubble_inputs.retain(|entry| {
            let last_seq = committed_by_hull.get(&entry.hull).copied().unwrap_or(0);
            entry.seq > last_seq
        });
    }
}

fn submit_bubble_input_with_drones(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    switch: &str,
    cmd: Option<BubbleInputCommand>,
    drone_excursions: Vec<(ObjId, u8, mush_core::CanonicalId)>,
    drone_landings: Vec<crate::surface::excursion::ExcursionId>,
) -> Option<u64> {
    let at_ic = ctx.w.world_ic_now().at;
    let actor = ctx.actor;
    // HIGH-44: skip enqueue entirely when this actor cannot submit or the action is unwired so we
    // never strand unsubmitted entries in RAM that another call could later replay.
    let (action, tapes) = {
        let handles = ctx.w.module_state::<BubbleInputHandles>()?;
        let can_submit = !ctx.out.authoritative_pending(actor)
            && !handles.pending_burn_submit_actors.contains(&actor);
        if !can_submit {
            return None;
        }
        (handles.action.clone()?, handles.tapes.clone())
    };
    prune_committed_bubble_inputs(ctx);
    let committed_last_seq = ctx
        .action_state(&tapes, &hull)
        .ok()
        .flatten()
        .map_or(0, |ledger| ledger.last_seq);
    let seq_floor = u64::try_from(ctx.w.now())
        .unwrap_or(0)
        .saturating_mul(1_000)
        .max(committed_last_seq);
    let (seq, key) = {
        let handles = ctx.w.module_state_mut::<BubbleInputHandles>()?;
        let hull_pending = handles
            .pending_bubble_inputs
            .iter()
            .filter(|e| e.hull == hull)
            .count();
        if hull_pending >= MAX_PENDING_BUBBLE_INPUTS_PER_HULL
            || handles.pending_bubble_inputs.len() >= MAX_PENDING_BUBBLE_INPUTS_GLOBAL
        {
            return None;
        }
        // `SF.R26` (doc 35d §4): the allocator is RAM, so it restarts with the server. Flooring
        // it on the wall clock and the committed ledger keeps a sequence, and the idempotency key
        // built from it, from repeating one issued before a restart.
        let candidate_seq = handles
            .next_bubble_input_seq
            .max(seq_floor)
            .saturating_add(1);
        let key = mush_core::IdempotencyKeyText::parse_canonical(format!(
            "tacsim.space.input/{}/{}/{}",
            hull.0, candidate_seq, switch
        ))
        .ok()?;
        handles.next_bubble_input_seq = candidate_seq;
        handles.pending_bubble_inputs.push(PendingBubbleInput {
            seq: candidate_seq,
            actor,
            hull,
            switch: switch.to_owned(),
            at_ic,
            cmd,
            drone_excursions,
            drone_landings,
        });
        (candidate_seq, key)
    };
    ctx.submit_authoritative(
        action,
        mush_core::PerceivedRef::SelfActor,
        Vec::new(),
        serde_json::json!({
            "hull": hull.0,
            "seq": seq,
            "switch": switch,
        }),
        key,
    );
    Some(seq)
}

/// Authoritative action provider for [`BUBBLE_INPUT_ACTION`] (`SF.R21`, `SF.R22`, `35b` §3b).
pub(crate) struct BubbleInputProvider {
    pub action: mush_core::DefinitionRef,
    pub outcome: mush_core::DefinitionRef,
    pub tapes: mush_core::StateFamilyHandle<ObjId, StagedBubbleTapeLedger>,
    pub excursions: mush_core::StateFamilyHandle<
        crate::surface::excursion::RigKey,
        crate::surface::excursion::RigRecord,
    >,
}

impl mush_core::ActionProvider for BubbleInputProvider {
    fn validate_invocation(
        &self,
        invocation: &mush_core::ActionInvocation,
    ) -> Result<(), mush_core::ActionError> {
        let invalid = || {
            crate::port_tick::port_error(
                mush_core::ActionErrorCode::InvalidRequest,
                "a space bubble input is self-scoped and names hull, seq, and switch",
            )
        };
        if invocation.subject() != &mush_core::PerceivedRef::SelfActor
            || !invocation.targets().is_empty()
        {
            return Err(invalid());
        }
        let params = invocation.parameters().as_object().ok_or_else(invalid)?;
        let _hull = params
            .get("hull")
            .and_then(serde_json::Value::as_u64)
            .and_then(|h| u32::try_from(h).ok())
            .filter(|&h| h > 0)
            .ok_or_else(invalid)?;
        let _seq = params
            .get("seq")
            .and_then(serde_json::Value::as_u64)
            .filter(|&s| s > 0)
            .ok_or_else(invalid)?;
        let _switch = params
            .get("switch")
            .and_then(serde_json::Value::as_str)
            .filter(|s| !s.is_empty())
            .ok_or_else(invalid)?;
        Ok(())
    }

    fn project_offer(
        &self,
        action: &mush_core::DefinitionRef,
        query: &mush_core::LegalActionQuery,
        engine: &mush_core::Engine,
    ) -> Result<Option<mush_core::ProviderOfferDraft>, mush_core::ActionError> {
        if !crate::surface::act::self_query(action, &self.action, query) {
            return Ok(None);
        }
        let w = &engine.world;
        let Some(handles) = w.module_state::<BubbleInputHandles>() else {
            return Ok(None);
        };
        let mut pending_map = serde_json::Map::new();
        for entry in handles
            .pending_bubble_inputs
            .iter()
            .filter(|e| e.actor == query.actor())
        {
            let committed_last_seq = engine
                .action_state()
                .get(&self.tapes, &entry.hull)
                .ok()
                .flatten()
                .map_or(0, |ledger| ledger.last_seq);
            if entry.seq <= committed_last_seq {
                continue;
            }
            if let Ok(val) = serde_json::to_value(entry) {
                pending_map.insert(entry.seq.to_string(), val);
            }
        }
        if pending_map.is_empty() {
            return Ok(None);
        }
        let parameters = vec![
            crate::surface::act::parameter(
                "hull",
                true,
                mush_core::ProjectedParameterKind::Integer {
                    minimum: 1,
                    maximum: i64::from(u32::MAX),
                },
            )?,
            crate::surface::act::parameter(
                "seq",
                true,
                mush_core::ProjectedParameterKind::Integer {
                    minimum: 1,
                    maximum: i64::MAX,
                },
            )?,
            crate::surface::act::parameter(
                "switch",
                true,
                mush_core::ProjectedParameterKind::Text { maximum_bytes: 32 },
            )?,
        ];
        crate::surface::act::offer_draft(
            action,
            engine,
            serde_json::json!({ "pending": pending_map }),
            parameters,
            (
                "tacsim-space-bubble-input",
                "Stage space bubble input",
                "Stage an authenticated +helm or +tac bubble command onto tacsim.space_bubble_tape.",
            ),
        )
        .map(Some)
    }

    fn prepare_authoritative(
        &self,
        invocation: &mush_core::ActionInvocation,
        txn: &mut mush_core::ActionTxn<'_>,
    ) -> Result<mush_core::AuthoritativeActionOutput, mush_core::ActionError> {
        self.validate_invocation(invocation)?;
        let invalid = || {
            crate::port_tick::port_error(
                mush_core::ActionErrorCode::InvalidRequest,
                "that space bubble input is not on file",
            )
        };
        let params = invocation.parameters().as_object().ok_or_else(invalid)?;
        let hull = ObjId(
            params
                .get("hull")
                .and_then(serde_json::Value::as_u64)
                .and_then(|h| u32::try_from(h).ok())
                .ok_or_else(invalid)?,
        );
        let seq = params
            .get("seq")
            .and_then(serde_json::Value::as_u64)
            .ok_or_else(invalid)?;
        let switch = params
            .get("switch")
            .and_then(serde_json::Value::as_str)
            .ok_or_else(invalid)?;
        let pending_val = params
            .get("pending")
            .and_then(serde_json::Value::as_object)
            .and_then(|m| m.get(&seq.to_string()))
            .ok_or_else(invalid)?;
        let pending: PendingBubbleInput =
            serde_json::from_value(pending_val.clone()).map_err(|_| invalid())?;
        if pending.actor != invocation.actor()
            || pending.hull != hull
            || pending.seq != seq
            || pending.switch != switch
        {
            return Err(crate::port_tick::port_error(
                mush_core::ActionErrorCode::Unauthorized,
                "that space bubble input belongs to another actor or hull",
            ));
        }
        let prior = txn
            .get(&self.tapes, &hull)
            .map_err(|_| {
                crate::port_tick::port_error(
                    mush_core::ActionErrorCode::Integrity,
                    "the staged bubble tape family cannot be read",
                )
            })?
            .cloned();
        // HIGH-44: reject non-monotonic / replayed sequence numbers atomically inside txn.
        if prior.as_ref().is_some_and(|ledger| seq <= ledger.last_seq) {
            return Err(crate::port_tick::port_error(
                mush_core::ActionErrorCode::Conflict,
                "that space bubble input has already been staged",
            ));
        }
        let mut recent = prior.as_ref().map(|l| l.recent.clone()).unwrap_or_default();
        recent.push(StagedBubbleTapeEntry {
            seq,
            actor: pending.actor,
            hull,
            switch: pending.switch.clone(),
            at_ic: pending.at_ic,
            cmd: pending.cmd,
        });
        if recent.len() > MAX_BUBBLE_TAPE_ENTRIES {
            let excess = recent.len() - MAX_BUBBLE_TAPE_ENTRIES;
            recent.drain(0..excess);
        }
        let ledger = StagedBubbleTapeLedger {
            hull,
            last_seq: seq,
            recent,
        };
        let staged = if prior.is_some() {
            txn.replace(&self.tapes, &hull, ledger)
        } else {
            txn.insert(&self.tapes, &hull, ledger)
        };
        staged.map_err(|_| {
            crate::port_tick::port_error(
                mush_core::ActionErrorCode::Integrity,
                "the staged bubble tape ledger did not stage",
            )
        })?;
        for (drone_obj, slot, site) in &pending.drone_excursions {
            let key = crate::surface::excursion::RigKey(*drone_obj);
            let prior_rig = txn
                .get(&self.excursions, &key)
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the excursion family cannot be read",
                    )
                })?
                .cloned();
            let ordinal = prior_rig
                .as_ref()
                .map_or(1, |r| r.ordinal.saturating_add(1));
            let rig_record = crate::surface::excursion::RigRecord {
                field_crew: None,
                field_work: None,
                schema: crate::surface::excursion::EXCURSION_SCHEMA,
                tv: *drone_obj,
                ordinal,
                charge: crate::surface::excursion::Charge {
                    value_cu: 1_000,
                    at_ic: pending.at_ic,
                    in_bay: false,
                },
                act: None,
                excursion: Some(crate::surface::excursion::Excursion {
                    id: crate::surface::excursion::ExcursionId {
                        tv: *drone_obj,
                        launch_ic: pending.at_ic,
                    },
                    operator: pending.actor,
                    hull,
                    slot: (*slot).clamp(1, 16),
                    site: site.clone(),
                }),
                last: None,
                run: None,
                queued: None,
                plan: None,
                plans: 0,
                recovery: None,
                sortie: None,
                claim: None,
                bale: None,
            };
            let rig_staged = if prior_rig.is_some() {
                txn.replace(&self.excursions, &key, rig_record)
            } else {
                txn.insert(&self.excursions, &key, rig_record)
            };
            rig_staged.map_err(|_| {
                crate::port_tick::port_error(
                    mush_core::ActionErrorCode::Integrity,
                    "the collector drone excursion record did not stage",
                )
            })?;
        }
        // Doc 44 unit MW.12 (Q-44-27): a sortie that is over leaves the book. The record is
        // removed only while it still names that sortie, so a close that lands twice, or
        // after the slot's drone was launched again, removes nothing.
        for sortie in &pending.drone_landings {
            let key = crate::surface::excursion::RigKey(sortie.tv);
            let open = txn
                .get(&self.excursions, &key)
                .map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the excursion family cannot be read",
                    )
                })?
                .is_some_and(|record| {
                    record
                        .excursion
                        .as_ref()
                        .is_some_and(|open| open.id == *sortie)
                });
            if open {
                txn.remove(&self.excursions, &key).map_err(|_| {
                    crate::port_tick::port_error(
                        mush_core::ActionErrorCode::Integrity,
                        "the collector drone excursion record did not close",
                    )
                })?;
            }
        }
        let outcome = mush_core::RulesValue::new(
            self.outcome.clone(),
            serde_json::json!({
                "actor": pending.actor.0,
                "hull": hull.0,
                "seq": seq,
                "switch": pending.switch,
            }),
        )
        .map_err(|_| {
            crate::port_tick::port_error(
                mush_core::ActionErrorCode::BoundsExceeded,
                "the space bubble input outcome exceeds canonical bounds",
            )
        })?;
        Ok(mush_core::AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}

/// Re-acquire `DeployedMark::field` custody for any active space bubbles after `field::boot::phase`
/// runs during engine startup (`SF.R10`, `35b` §5 #6).
pub fn reacquire_custody_after_boot(ctx: &mut Ctx<'_>) {
    let active_hulls: Vec<(ObjId, DomainId, u32)> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let mut out = Vec::new();
            for (&domain, active) in &b.by_domain {
                for (chull, _, cleg, _) in active.all_carrier_hulls() {
                    out.push((chull, domain, cleg));
                }
                out.push((active.interdictor_hull, domain, active.leg_cursor));
                if let Some(picket) = &active.picket {
                    out.push((picket.corvette_hull, domain, active.leg_cursor));
                    if picket.raider_hull != active.interdictor_hull {
                        out.push((picket.raider_hull, domain, active.leg_cursor));
                    }
                }
            }
            out
        })
        .unwrap_or_default();
    for (hull, domain, leg_cursor) in active_hulls {
        if mush_tactics::module::unit_of(ctx.w, hull).is_some()
            && !mush_sim::deployed::is_deployed(ctx.w, hull)
        {
            let mark =
                mush_sim::DeployedMark::field(format!("domain.{}", domain.0), leg_cursor.max(1));
            let _ = mush_tactics::custody::check_out(ctx, hull, mark);
        }
    }
}

struct SpacePresenceHook;

impl mush_core::EventHook for SpacePresenceHook {
    fn connected(&self, ctx: &mut Ctx<'_>, player: ObjId) {
        if let Some(hull) = hull_crewed_by(ctx.w, player) {
            super::throttle::end_throttle_of_an_empty_bridge(ctx, hull, player);
        }
        handle_crew_revived_or_connected(ctx, player);
    }

    fn revived(&self, ctx: &mut Ctx<'_>, player: ObjId) {
        handle_crew_revived_or_connected(ctx, player);
    }

    /// A passage that fell due while the server was down ended at boot, where no hook runs.
    fn reattached(&self, ctx: &mut Ctx<'_>, player: ObjId) {
        if let Some(hull) = super::commands::hull_aboard_for_actor(ctx.w, player) {
            super::mining::begin_visit_anew(ctx, hull, player);
            super::commands::push_space_panels(ctx, hull);
        }
    }

    fn linkdead(&self, ctx: &mut Ctx<'_>, player: ObjId) {
        handle_crew_linkdead(ctx, player);
    }

    fn disconnected(&self, ctx: &mut Ctx<'_>, player: ObjId) {
        handle_crew_disconnected(ctx, player);
    }
}

/// Whether any of `hull`'s helm crew (doc 44 Q-44-35) but `excluding` has a live link.
fn any_other_live_crew_aboard(w: &World, hull: ObjId, excluding: ObjId) -> bool {
    super::commands::helm_crew_aboard(w, hull)
        .into_iter()
        .any(|c| c != excluding && w.is_connected(c) && w.has_live_conns(c))
}

/// Whether anybody of `hull`'s helm crew has a live link.
pub(super) fn has_live_crew(w: &World, hull: ObjId) -> bool {
    super::commands::helm_crew_aboard(w, hull)
        .into_iter()
        .any(|c| w.is_connected(c) && w.has_live_conns(c))
}

/// Whether any of `hull`'s helm crew but `excluding` is inside their own linkdead grace: the
/// link is lost and the server has not yet disconnected them.
fn any_other_crew_linkdead_aboard(w: &World, hull: ObjId, excluding: ObjId) -> bool {
    super::commands::helm_crew_aboard(w, hull)
        .into_iter()
        .any(|c| c != excluding && w.is_connected(c) && !w.has_live_conns(c))
}

/// The hull `player` helps to crew, if any (doc 44 Q-44-35): a passenger crews none.
fn hull_crewed_by(w: &World, player: ObjId) -> Option<ObjId> {
    let hull = super::commands::hull_aboard_for_actor(w, player)?;
    super::commands::helm_crew_aboard(w, hull)
        .contains(&player)
        .then_some(hull)
}

fn handle_crew_linkdead(ctx: &mut Ctx<'_>, player: ObjId) {
    let Some(hull) = hull_crewed_by(ctx.w, player) else {
        return;
    };
    if any_other_live_crew_aboard(ctx.w, hull, player) {
        return;
    }
    begin_linkdead_for_hull(ctx, hull, true);
}

/// **Doc 48 unit EX.10: a house's crewless hull under way, the house's mind at her helm.** Her
/// link-loss record opens with the grace already spent, so the backup mind holds her helm from
/// the start (doc 35 §11): on a corridor she flies her filed passage, at an interdicted leg the
/// picket's bubble opens on her as on a crewed hull and the seat answers the hail, and the record
/// ends when she docks. A hull with a record already, or not on a journey, is left as she is.
pub(crate) fn cover_house_hull(ctx: &mut Ctx<'_>, hull: ObjId) {
    let on_journey = ctx
        .w
        .module_state::<JourneyBook>()
        .is_some_and(|jb| jb.get(hull).is_some());
    if !on_journey
        || ctx
            .w
            .module_state::<SpaceBubbleBook>()
            .is_none_or(|book| book.linkdead_hulls.contains_key(&hull))
    {
        return;
    }
    let ic_now_s = ctx.w.world_ic_now().at;
    let wall_now_s = ctx.w.now();
    let queued_return_port = super::commands::return_port_for_hull(ctx.w, hull);
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        book.linkdead_hulls.insert(
            hull,
            SpaceLinkdeadState {
                hull,
                grace_started_wall_s: wall_now_s,
                grace_started_ic_s: ic_now_s,
                pdc_held: true,
                grace_expired: true,
                queued_return_port,
                mind_memory: Vec::new(),
                mind_last_trace: None,
                mind_contacts: super::view::ContactBook::default(),
                mind_think_seq: 0,
                backup_act: super::backup::BackupAct::MakingForPort,
                return_retry_at_wall_s: 0,
                next_think_at_wall_s: 0,
            },
        );
    }
    persist_space_state(ctx);
}

/// Cut `hull`'s drive and open her linkdead record (`D-35-7`): the grace starts now, and the
/// crew are told so when `announce_grace`. A hull that has a record already is left as she is.
fn begin_linkdead_for_hull(ctx: &mut Ctx<'_>, hull: ObjId, announce_grace: bool) {
    if ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .is_some_and(|book| book.linkdead_hulls.contains_key(&hull))
    {
        return;
    }
    let ic_now_s = ctx.w.world_ic_now().at;
    let wall_now_s = ctx.w.now();
    let queued_return_port = super::commands::return_port_for_hull(ctx.w, hull)
        .or_else(|| Some("ceres_freeport".to_owned()));
    let has_journey = ctx
        .w
        .module_state::<JourneyBook>()
        .is_some_and(|jb| jb.get(hull).is_some());

    let mut affected = false;
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        if let Some(active) = book.active_for_hull_mut(hull) {
            let ship_id = active.carrier_ship_id_for(hull).to_owned();
            if let Some(ship) = active.bubble.ships.get_mut(&ship_id) {
                ship.crew_linkdead = true;
                ship.thrust_mps2 = [0, 0, 0];
                ship.thrust_mmps2 = [0, 0, 0];
                ship.pdc_auto = true;
                affected = true;
            }
        }
        if let Some(ff) = book.free_flights.get_mut(&hull) {
            ff.thrust_mmps2 = [0, 0, 0];
            ff.burn_remaining_ic_s = None;
            ff.held_throttle = None;
            affected = true;
        }
        if let Some(cs) = book.cluster_sessions.get_mut(&hull) {
            cs.approaching_rock = None;
            cs.ship_vel_mmps = [0, 0, 0];
            affected = true;
        }
        if affected || has_journey {
            book.linkdead_hulls.insert(
                hull,
                SpaceLinkdeadState {
                    hull,
                    grace_started_wall_s: wall_now_s,
                    grace_started_ic_s: ic_now_s,
                    pdc_held: true,
                    grace_expired: false,
                    queued_return_port: queued_return_port.clone(),
                    mind_memory: Vec::new(),
                    mind_last_trace: None,
                    mind_contacts: super::view::ContactBook::default(),
                    mind_think_seq: 0,
                    backup_act: super::backup::BackupAct::Standby,
                    return_retry_at_wall_s: 0,
                    next_think_at_wall_s: 0,
                },
            );
            affected = true;
        }
    }
    if affected && announce_grace {
        let line = if let Some(stays) = super::backup::stays_line(ctx.w, hull) {
            format!("[SPACE] Bridge crew linkdead; point-defense held AUTO. {stays}")
        } else {
            let port_label = queued_return_port.as_deref().unwrap_or("nearest port");
            format!(
                "[SPACE] Bridge crew linkdead; main drive cut to ballistic drift, point-defense held AUTO. In {SPACE_LINKDEAD_GRACE_WALL_S}s the backup mind takes the helm, bound for {port_label}."
            )
        };
        crate::port::voyage::narrate_hull(ctx, hull, &line);
    }
}

fn handle_crew_disconnected(ctx: &mut Ctx<'_>, player: ObjId) {
    let Some(hull) = hull_crewed_by(ctx.w, player) else {
        return;
    };
    if any_other_live_crew_aboard(ctx.w, hull, player) {
        return;
    }
    // Doc 44 Q-44-36: the five minutes run from the last crew member's loss, and an earlier
    // one's own disconnect does not shorten them. A hull with a record is left to its window
    // (the space tick ends it); so is one whose other crew are still inside their own grace,
    // for whom a window opens here.
    if ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .is_some_and(|book| book.linkdead_hulls.contains_key(&hull))
    {
        return;
    }
    if any_other_crew_linkdead_aboard(ctx.w, hull, player) {
        begin_linkdead_for_hull(ctx, hull, true);
        return;
    }
    // A crew that leaves without a lost link (doc 35 §11 `B-1`) hands her over at once.
    begin_linkdead_for_hull(ctx, hull, false);
    expire_linkdead_grace_for_hull(ctx, hull);
}

/// End `hull`'s grace: the backup mind has the helm from here until a crew member comes back
/// or she docks (doc 35 §11 `B-1`). The seat flies her from the next space tick
/// ([`super::backup::step_backup_minds`] outside a bubble, [`super::backup::land_in_bubble`]
/// inside one); nothing is engaged here, so the return is no longer one passage decided once.
fn expire_linkdead_grace_for_hull(ctx: &mut Ctx<'_>, hull: ObjId) {
    let mut handed_over = false;
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        let Some(state) = book.linkdead_hulls.get_mut(&hull) else {
            return;
        };
        if state.grace_expired {
            return;
        }
        state.grace_expired = true;
        handed_over = true;
        if let Some(ff) = book.free_flights.get_mut(&hull) {
            ff.thrust_mmps2 = [0, 0, 0];
            ff.burn_remaining_ic_s = None;
            ff.held_throttle = None;
            // The autopilot flies on, and at a body she keeps her place (doc 55 repair R4).
            if ff.cluster_arrival_ic_s.is_none() && !ff.is_at_body {
                ff.guidance = FreeFlightGuidanceMode::Retrograde;
            }
        }
        // Q-53-15: the mind has the helm, so her crew's guidance order is over with it.
        if let Some(active) = book.active_for_hull_mut(hull) {
            active.set_guidance_for(hull, FreeFlightGuidanceMode::Manual);
        }
        if let Some(cs) = book.cluster_sessions.get_mut(&hull) {
            cs.approaching_rock = None;
            cs.ship_vel_mmps = [0, 0, 0];
        }
    }
    if handed_over {
        crate::port::voyage::narrate_hull(ctx, hull, super::backup::BACKUP_TAKES_HELM);
    }
}

fn handle_crew_revived_or_connected(ctx: &mut Ctx<'_>, player: ObjId) {
    let Some(hull) = super::commands::hull_aboard_for_actor(ctx.w, player) else {
        return;
    };
    // Doc 44 Q-44-35: a passenger's link takes no helm back; they get their panels.
    if hull_crewed_by(ctx.w, player).is_none() {
        super::commands::push_space_panels(ctx, hull);
        return;
    }
    super::mining::begin_visit_anew(ctx, hull, player);
    let mut restored = false;
    // Doc 44 Q-44-37, unit MW.11: a think the backup mind has out for her is discarded with
    // the seat. Outside a bubble it is her own batch; inside one it is one answer of the
    // bubble's batch, struck where it stands so the other actors' answers still land.
    let host = super::thinks::host_of(ctx.w);
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        if book.linkdead_hulls.remove(&hull).is_some() {
            restored = true;
        }
        if let Some(host) = &host {
            host.discard(Owner::Adrift(hull));
            if let Some(active) = book.active_for_hull(hull) {
                host.forget(Owner::Bubble(active.domain), Thinker::Backup, hull);
            }
        }
        if let Some(active) = book.active_for_hull_mut(hull) {
            let ship_id = active.carrier_ship_id_for(hull).to_owned();
            if let Some(ship) = active.bubble.ships.get_mut(&ship_id) {
                if ship.crew_linkdead {
                    ship.crew_linkdead = false;
                    restored = true;
                }
                // Doc 35 §11 `B-7`: the backup mind stands down on the instant, and whatever
                // burn it had ordered is cut with it; the helm is the crew's.
                if restored {
                    ship.thrust_mps2 = [0, 0, 0];
                    ship.thrust_mmps2 = [0, 0, 0];
                }
            }
        }
    }
    super::commands::push_space_panels(ctx, hull);
    if restored {
        crate::port::voyage::narrate_hull(
            ctx,
            hull,
            "[SPACE] Bridge link restored; the backup mind stands down; helm and tactical authority resumed.",
        );
        super::guidance::tell_it_goes_on(ctx, hull);
    }
}

fn step_linkdead_grace_windows(ctx: &mut Ctx<'_>) {
    if ctx.w.world_timeline().is_frozen() {
        return;
    }
    let wall_now_s = ctx.w.now();
    let due_hulls: Vec<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            b.linkdead_hulls
                .values()
                .filter(|s| {
                    !s.grace_expired
                        && s.grace_started_wall_s > 0
                        && wall_now_s - s.grace_started_wall_s >= SPACE_LINKDEAD_GRACE_WALL_S
                })
                .map(|s| s.hull)
                .collect()
        })
        .unwrap_or_default();
    for hull in due_hulls {
        expire_linkdead_grace_for_hull(ctx, hull);
    }
}

/// Register [`SpaceBubbleBook`], [`SalvageClaimBook`], `SpacePresenceHook`, and the [`SPACE_TICK`] consumer on `reg`.
///
/// # Errors
///
/// Propagates any duplicate-registration error from [`Registrar::tick`].
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.state(SpaceBubbleBook::default());
    reg.state(SalvageClaimBook::new());
    reg.hook(mush_core::HookPoint::Connected, Arc::new(SpacePresenceHook));
    reg.hook(mush_core::HookPoint::Linkdead, Arc::new(SpacePresenceHook));
    reg.hook(
        mush_core::HookPoint::Disconnected,
        Arc::new(SpacePresenceHook),
    );
    reg.tick(
        SPACE_TICK,
        TickCadence::Coarse(SPACE_TICK_PERIOD),
        Arc::new(space_tick),
    )?;
    Ok(())
}

/// Coarse tick callback for [`SPACE_TICK`].
pub fn space_tick(ctx: &mut Ctx<'_>, _tag: &str, _scene: Option<SceneId>) {
    if !ctx
        .w
        .module_state::<TacsimStore>()
        .is_some_and(|s| s.enabled() && !s.is_space_state_held())
    {
        return;
    }
    let now = ctx.w.world_ic_now();
    step_linkdead_grace_windows(ctx);
    super::backup::step_backup_minds(ctx);
    super::picket::step_pending_light_lag_hails(ctx);
    expire_stale_docking_sessions(ctx, &now);
    step_derelict_records(ctx);
    clear_resolved_bubbles(ctx, &now);
    settle_disabled_carrier_bubbles(ctx, &now);
    step_active_bubbles(ctx, &now);
    step_free_flight_records(ctx, &now);
    super::mining::step_clusters_on_tick(ctx, now.clone());
    // Doc 50b: a Kirkwood crossing a restart caught up is queued, and its leg marked cleared,
    // before any interdiction is promoted.
    super::duty::catch_up_crossings(ctx);
    promote_due_interdictions(ctx, &now);
    tell_crews_on_passage(ctx);
    step_delivered_tows_at_port(ctx, &now);
    crate::surface::claim::tick(ctx);
    reconcile_space_burns(ctx);
    super::customs::reconcile_customs_rulings(ctx);
    super::duty::settle_absent(ctx);
    prune_space_book_collections(ctx);
    persist_space_state(ctx);
}

/// Ticks a queued burn may sit with no receipt and nothing in flight before the tick submits
/// it again (doc 35 cut SF.R26b).
pub const SPACE_BURN_RETRY_AFTER_TICKS: u8 = 3;

/// Times the tick submits a queued burn again before it gives the burn up.
pub const SPACE_BURN_MAX_ATTEMPTS: u8 = 3;

/// The hull's line when a passage is cut for a burn that could not be drawn.
pub const PASSAGE_CUT_UNPAID: &str = "[SPACE] The passage's reaction mass could not be drawn from the tank; the drive is cut and she drifts.";

/// The hull's line when a burn that pays for no passage is given up; `{burn_t}` is its tonnes.
pub const SPACE_BURN_LAPSED: &str =
    "[SPACE] A burn of {burn_t} t could not be drawn from the tank; the debit is withdrawn.";

/// The hull's line when a customs seizure's draw is given up; `{seized_t}` is its tonnes.
pub const SPACE_SEIZURE_LAPSED: &str =
    "[SPACE] The seizure of {seized_t} t could not be drawn from the hold; it is withdrawn.";

/// Settle the in-flight burn queue against the receipts (doc 35 cut SF.R26b, doc 35d §9a).
///
/// A burn with a receipt has landed and leaves the queue. A burn with no receipt whose actor
/// has nothing in flight was turned away (the engine holds one submission an actor, and a
/// restart empties its queue): after [`SPACE_BURN_RETRY_AFTER_TICKS`] the tick submits it
/// again, one burn an actor a tick, oldest first. After [`SPACE_BURN_MAX_ATTEMPTS`] the burn
/// is given up: the ledger stops counting it against the tank, and the passage it paid for is
/// cut ([`super::commands::cut_unpaid_passage`]).
fn reconcile_space_burns(ctx: &mut Ctx<'_>) {
    use crate::port::burn::PendingSpaceBurn;
    let queued: Vec<PendingSpaceBurn> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|book| {
            book.pending_space_burns
                .iter()
                .filter(|burn| burn.tracked)
                .cloned()
                .collect()
        })
        .unwrap_or_default();
    if queued.is_empty() {
        return;
    }
    let commit_pending = ctx.authoritative_commit_pending();
    let mut landed = std::collections::BTreeSet::new();
    let mut waited = std::collections::BTreeSet::new();
    let mut retried: Vec<PendingSpaceBurn> = Vec::new();
    let mut lapsed: Vec<PendingSpaceBurn> = Vec::new();
    let mut visited = std::collections::BTreeSet::new();
    for burn in &queued {
        // An unreadable row holds the burn where it is.
        let Ok(row) = super::commands::space_burn_receipts_of(ctx, burn.hull) else {
            continue;
        };
        if row.is_some_and(|row| row.has_landed(burn.seq)) {
            landed.insert((burn.hull, burn.seq));
            continue;
        }
        if commit_pending || ctx.authoritative_pending(burn.actor) || !visited.insert(burn.actor) {
            continue;
        }
        if burn.idle_ticks.saturating_add(1) < SPACE_BURN_RETRY_AFTER_TICKS {
            waited.insert((burn.hull, burn.seq));
        } else if burn.attempts >= SPACE_BURN_MAX_ATTEMPTS {
            lapsed.push(burn.clone());
        } else {
            retried.push(burn.clone());
        }
    }
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        book.pending_space_burns.retain(|burn| {
            !landed.contains(&(burn.hull, burn.seq))
                && !lapsed
                    .iter()
                    .any(|gone| gone.hull == burn.hull && gone.seq == burn.seq)
        });
        for burn in &mut book.pending_space_burns {
            if waited.contains(&(burn.hull, burn.seq)) {
                burn.idle_ticks = burn.idle_ticks.saturating_add(1);
            } else if retried
                .iter()
                .any(|again| again.hull == burn.hull && again.seq == burn.seq)
            {
                burn.attempts = burn.attempts.saturating_add(1);
                burn.idle_ticks = 0;
            }
        }
    }
    for burn in retried {
        let _ = super::commands::submit_queued_space_burn(
            ctx,
            burn.hull,
            burn.seq,
            burn.attempts.saturating_add(1),
            burn.actor,
        );
    }
    lapse_space_burns(ctx, lapsed);
}

/// Roll back and narrate space burns that could not land or were cleanly lapsed (HIGH-46):
/// always decrements `unlanded_burn_t` and `total_burned_kg`, cuts any unpaid passage so eviction
/// never forgives unpaid passages, and narrates the lapse to the hull.
pub(crate) fn lapse_space_burns(
    ctx: &mut Ctx<'_>,
    lapsed: Vec<crate::port::burn::PendingSpaceBurn>,
) {
    if lapsed.is_empty() {
        return;
    }
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        for gone in &lapsed {
            let ledger = book.propellant_ledger_mut(gone.hull);
            ledger.unlanded_burn_t = ledger.unlanded_burn_t.saturating_sub(gone.burn_t);
            ledger.total_burned_kg = ledger
                .total_burned_kg
                .saturating_sub(gone.burn_t.saturating_mul(1_000));
        }
    }
    for burn in lapsed {
        tracing::warn!(
            hull = burn.hull.0,
            seq = burn.seq,
            burn_t = burn.burn_t,
            crew_days = burn.crew_days,
            seized_t = burn.seized_strategic_ore_t,
            passage = burn.passage,
            "tacsim: a queued space burn never landed and is given up"
        );
        if burn.passage && burn.crew_days > 0 {
            super::commands::withdraw_stores(ctx, burn.hull, burn.crew_days);
        }
        let line = if burn.passage && super::commands::cut_unpaid_passage(ctx, burn.hull) {
            PASSAGE_CUT_UNPAID.to_owned()
        } else if burn.seized_strategic_ore_t > 0 {
            SPACE_SEIZURE_LAPSED.replace("{seized_t}", &burn.seized_strategic_ore_t.to_string())
        } else {
            SPACE_BURN_LAPSED.replace("{burn_t}", &burn.burn_t.to_string())
        };
        crate::port::voyage::narrate_hull(ctx, burn.hull, &line);
    }
}

fn prune_space_book_collections(ctx: &mut Ctx<'_>) {
    prune_committed_bubble_inputs(ctx);
    let ic_now_s = ctx.w.world_ic_now().at;
    let active_journey_hulls: std::collections::BTreeSet<ObjId> = ctx
        .w
        .module_state::<JourneyBook>()
        .map(|jb| jb.journeys.keys().copied().collect())
        .unwrap_or_default();
    let existing_hulls: std::collections::BTreeSet<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            b.propellant_ledgers
                .keys()
                .copied()
                .filter(|&h| ctx.w.get(h).is_some())
                .collect()
        })
        .unwrap_or_default();
    let burn_hulls: Vec<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let mut hs: Vec<ObjId> = b.pending_space_burns.iter().map(|p| p.hull).collect();
            hs.sort_unstable();
            hs.dedup();
            hs
        })
        .unwrap_or_default();
    let mut tank_by_hull: BTreeMap<ObjId, u64> = BTreeMap::new();
    for h in burn_hulls {
        if let Some(view) = crate::port::ship::hull_view(ctx.w, h)
            && let Ok(basis) = crate::port::voyage::basis(ctx, &view, 1)
        {
            tank_by_hull.insert(h, basis.tank);
        }
    }

    // `SF.R25` (doc 35d §6.2): a tug that no longer exists holds no line, and a derelict that no
    // longer exists has no record.
    let (gone_tugs, gone_derelicts): (Vec<(ObjId, ObjId)>, std::collections::BTreeSet<ObjId>) = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let tugs = b
                .active_tows
                .iter()
                .map(|(&tug, tow)| (tug, tow.derelict_hull))
                .chain(b.clamped_derelicts.iter().map(|(&tug, &d)| (tug, d)))
                .filter(|(tug, _)| ctx.w.get(*tug).is_none())
                .collect();
            let derelicts = b
                .derelicts
                .keys()
                .copied()
                .filter(|&h| ctx.w.get(h).is_none())
                .collect();
            (tugs, derelicts)
        })
        .unwrap_or_default();
    for (tug, derelict) in gone_tugs {
        let _ = super::commands::withdraw_undelivered_custody(ctx, tug, derelict);
        if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
            book.active_tows.remove(&tug);
            book.clamped_derelicts.remove(&tug);
        }
    }

    let mut lapsed_derelicts: Vec<ObjId> = Vec::new();
    let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() else {
        return;
    };
    let mut landed_hulls = std::collections::BTreeSet::new();
    for (&hull, &vault_tank_t) in &tank_by_hull {
        if let Some(ledger) = book.propellant_ledgers.get_mut(&hull) {
            if ledger.last_vault_tank_t > vault_tank_t {
                let landed_t = ledger.last_vault_tank_t - vault_tank_t;
                ledger.unlanded_burn_t = ledger.unlanded_burn_t.saturating_sub(landed_t);
                ledger.last_vault_tank_t = vault_tank_t;
            }
            if ledger.unlanded_burn_t == 0 {
                landed_hulls.insert(hull);
            }
        }
    }
    if !landed_hulls.is_empty() {
        // `SF.R26b`: a burn queued under the receipt rule leaves on its receipt
        // (`reconcile_space_burns`); this older inference speaks only for one that was not.
        book.pending_space_burns.retain(|b| {
            b.tracked
                || !(landed_hulls.contains(&b.hull)
                    && b.seized_strategic_ore_t == 0
                    && b.crew_days == 0)
        });
    }
    // HIGH-46: never silently drain `pending_space_burns` globally (which forgives unpaid passages
    // and strands `unlanded_burn_t`). If any hull exceeds its per-hull cap (e.g. from legacy
    // persisted state), collect only its oldest excess and roll it back via `lapse_space_burns`.
    let mut overflow_lapsed: Vec<crate::port::burn::PendingSpaceBurn> = Vec::new();
    {
        let mut counts: BTreeMap<ObjId, usize> = BTreeMap::new();
        for burn in &book.pending_space_burns {
            *counts.entry(burn.hull).or_insert(0) += 1;
        }
        let mut drop_budget: BTreeMap<ObjId, usize> = counts
            .into_iter()
            .filter_map(|(hull, n)| {
                n.checked_sub(MAX_PENDING_SPACE_BURNS_PER_HULL)
                    .filter(|&excess| excess > 0)
                    .map(|excess| (hull, excess))
            })
            .collect();
        if !drop_budget.is_empty() {
            let mut kept = Vec::with_capacity(book.pending_space_burns.len());
            for burn in book.pending_space_burns.drain(..) {
                if let Some(rem) = drop_budget.get_mut(&burn.hull)
                    && *rem > 0
                {
                    *rem -= 1;
                    overflow_lapsed.push(burn);
                } else {
                    kept.push(burn);
                }
            }
            book.pending_space_burns = kept;
        }
    }

    let clamped_set: std::collections::BTreeSet<ObjId> =
        book.clamped_derelicts.values().copied().collect();
    let towed_set: std::collections::BTreeSet<ObjId> =
        book.active_tows.values().map(|t| t.derelict_hull).collect();
    book.derelicts.retain(|&hull, d| {
        let kept = !gone_derelicts.contains(&hull)
            && (clamped_set.contains(&hull)
                || towed_set.contains(&hull)
                || book.space_custody.contains_key(&hull)
                || (d.epoch_open && d.life_support_remaining_s > 0));
        if !kept {
            lapsed_derelicts.push(hull);
        }
        kept
    });
    // The title pinned at a clamp is copied onto the custody row; with neither a derelict record
    // nor custody left it names nothing.
    book.derelict_pins.retain(|hull, _| {
        book.derelicts.contains_key(hull) || book.space_custody.contains_key(hull)
    });

    let active_bubble_hulls: std::collections::BTreeSet<ObjId> = book
        .by_domain
        .values()
        .flat_map(|a| a.all_carrier_hulls().into_iter().map(|(ch, _, _, _)| ch))
        .collect();
    book.cleared_interdiction_legs.retain(|&(hull, _)| {
        active_journey_hulls.contains(&hull) || active_bubble_hulls.contains(&hull)
    });
    // Doc 50b: a crossing's records go with its journey.
    for crossings in [&mut book.picket_crossings, &mut book.duty_crossings] {
        crossings.retain(|&(hull, _)| {
            active_journey_hulls.contains(&hull) || active_bubble_hulls.contains(&hull)
        });
    }

    book.propellant_ledgers
        .retain(|hull, _| existing_hulls.contains(hull));
    // `SF.R27` (doc 35d §6.1): the cap takes only a ledger that owes nothing and whose hull is
    // not flying. A ledger with an unlanded or a part-tonne debit is the hull's tank; dropping
    // it would hand the propellant back.
    while book.propellant_ledgers.len() > MAX_PROPELLANT_LEDGERS {
        let settled = book
            .propellant_ledgers
            .iter()
            .find(|(hull, ledger)| {
                ledger.unlanded_burn_t == 0
                    && ledger.fractional_burned_kg == 0
                    && !active_bubble_hulls.contains(*hull)
                    && !book.free_flights.contains_key(*hull)
                    && !book.cluster_sessions.contains_key(*hull)
            })
            .map(|(&hull, _)| hull);
        let Some(settled) = settled else {
            break;
        };
        book.propellant_ledgers.remove(&settled);
    }
    // A tenure order is on file only until its claim action lands or is refused.
    book.cluster_tenure_orders
        .retain(|_, order| ic_now_s.saturating_sub(order.made_ic) <= CLUSTER_TENURE_ORDER_TTL_IC_S);
    while book.completed.len() > MAX_COMPLETED_BUBBLES {
        let Some(&oldest) = book.completed.keys().next() else {
            break;
        };
        book.completed.remove(&oldest);
    }
    let remaining_burn_actors: std::collections::BTreeSet<ObjId> =
        book.pending_space_burns.iter().map(|b| b.actor).collect();
    if let Some(handles) = ctx.w.module_state_mut::<BubbleInputHandles>() {
        handles
            .pending_burn_submit_actors
            .retain(|a| remaining_burn_actors.contains(a));
    }
    lapse_space_burns(ctx, overflow_lapsed);
    // An NPC hull whose derelict record has lapsed and that nothing holds is gone with it.
    for hull in lapsed_derelicts {
        destroy_unclaimed_npc_hull(ctx, hull);
    }
}

/// **Check a towed derelict in at the port with what the bubble did to her** (48e review
/// rounds:G10, Q-CF-35). A derelict still holding a marker (towed out of a bubble that stays
/// open, its tug one of several carriers) is checked in with her bubble ship's plan, so the
/// damage and the rounds spent there stay; with no bubble ship, with an empty IC plan. Never
/// with `None`, which restores her as she was at check-out. A derelict with no marker was
/// checked in when her bubble closed: nothing to do.
fn check_in_towed_derelict(ctx: &mut Ctx<'_>, derelict_hull: ObjId, at_ic: i64) {
    if mush_tactics::custody::marker_of(ctx.w, derelict_hull).is_none() {
        return;
    }
    let ship = ctx.w.module_state::<SpaceBubbleBook>().and_then(|book| {
        book.by_domain.values().find_map(|active| {
            active
                .bubble
                .ships
                .iter()
                .find(|(id, _)| active.hull_for_ship_id(id) == Some(derelict_hull))
                .map(|(_, ship)| ship.clone())
        })
    });
    let checked = match ship {
        Some(ship) => check_in_space_unit(ctx, derelict_hull, &ship, at_ic).map(|_| ()),
        None => mush_tactics::module::unit_of(ctx.w, derelict_hull)
            .map(mush_tactics::TacticalUnit::revision)
            .ok_or_else(|| "no unit".to_owned())
            .and_then(|revision| {
                mush_tactics::UnitMutationPlan::new(
                    Vec::new(),
                    Some(revision),
                    Some(SmolStr::new_static("space:tow-delivery")),
                )
                .map_err(|e| e.to_string())
            })
            .and_then(|plan| {
                mush_tactics::custody::check_in(ctx, derelict_hull, Some(&plan))
                    .map(|_| ())
                    .map_err(|e| e.to_string())
            }),
    };
    if let Err(error) = checked {
        tracing::warn!(
            hull = derelict_hull.0, %error,
            "tacsim: a towed derelict's check-in at the port failed"
        );
    }
}

/// Complete port delivery for any active tow on `tug_hull` once `tug_hull` is berthed at a port
/// (`SF.R19`, `Q-36-46`, `D-35-12`; doc 41 cut RS.8).
///
/// Docks `derelict_hull` at the tug's port domain so `berth_of(w, derelict_hull)` resolves to
/// `Berth::Docked` for bay repair (`+workshop`) and claim inspection (`+salvage/inspect`,
/// `+salvage/contest`, `+salvage/report`), and logs `BlackBoxFlightEntry::EpochClosedInBay`.
/// No bounty: the derelict is the salvor's when the claim stands (RS.8 retired the 1,200 cr
/// payout). A retrieval the tug's helm holds on the derelict with this port its destination is
/// delivered here (doc 41 §4.7: a space tow truck's handover, `tacsim.retrieval.delivered`).
pub fn deliver_active_tow_at_port(ctx: &mut Ctx<'_>, tug_hull: ObjId, now: &ClockStamp) {
    let Some(tow) = ctx.w.module_state_mut::<SpaceBubbleBook>().and_then(|b| {
        let tow = b.active_tows.remove(&tug_hull)?;
        b.clamped_derelicts.remove(&tug_hull);
        Some(tow)
    }) else {
        return;
    };
    let derelict_hull = tow.derelict_hull;
    check_in_towed_derelict(ctx, derelict_hull, now.at);
    if let Some((port_domain, port_pose)) = mush_sim::pose_of(ctx.w, tug_hull) {
        let _ = mush_sim::dock_carrier_at_destination(
            ctx,
            derelict_hull,
            mush_sim::SpatialParent::Direct {
                domain: port_domain,
                pose: port_pose.clone(),
            },
            now,
        );
        let _ = mush_sim::place(ctx, derelict_hull, port_domain, port_pose);
        // The lane tells of an arrival only for a ship with a journey.
        crate::panel_marks::docked(ctx.w, derelict_hull);
        crate::port_finance_feed::ship_lost_or_found(ctx.w, derelict_hull);
        crate::services::haul::on_docked(ctx.w, derelict_hull);
        let op_id = ctx.w.module_state::<SpaceBubbleBook>().and_then(|b| {
            b.space_custody
                .get(&derelict_hull)
                .and_then(|c| c.operation)
        });
        if let Some(base_obj) = resolve_nearest_port_base_obj(ctx.w, port_domain, tug_hull)
            && let Some(salvage_book) = ctx.w.module_state_mut::<SalvageClaimBook>()
        {
            let _ = salvage_book.append_black_box_entry(
                derelict_hull,
                crate::field_ops::BlackBoxFlightEntry::EpochClosedInBay {
                    operation_id: op_id,
                    base: base_obj,
                    at_ic: now.at,
                },
            );
        }
    }
    if let crate::port::ship::Berth::Docked { map, .. } =
        crate::port::ship::berth_of(ctx.w, tug_hull)
        && let Some(helm) = crate::port::coop::helm_holder(ctx.w, tug_hull).or_else(|| {
            super::commands::all_aboard_crew_for_hull(ctx.w, tug_hull)
                .into_iter()
                .next()
        })
    {
        let port = map.entry.clone();
        let _ = crate::surface::retrieval::deliver(ctx, derelict_hull, &port, helm);
    }
}

/// **A hull docked at a port under her own power by a `+helm/dock` clamp** (doc 41 cut RS.8,
/// §4.7): a retrieval her helm holds on her with this port its destination is delivered, as a
/// lane arrival's docking delivers it (`crate::composition::sim_routes`).
pub fn deliver_own_retrieval_at_port(ctx: &mut Ctx<'_>, hull: ObjId) {
    if let crate::port::ship::Berth::Docked { map, .. } = crate::port::ship::berth_of(ctx.w, hull)
        && let Some(helm) = crate::port::coop::helm_holder(ctx.w, hull)
    {
        let port = map.entry.clone();
        let _ = crate::surface::retrieval::deliver(ctx, hull, &port, helm);
    }
}

fn step_delivered_tows_at_port(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    let docked_tugs: Vec<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            b.active_tows
                .keys()
                .copied()
                .filter(|&tug_hull| {
                    matches!(
                        crate::port::ship::berth_of(ctx.w, tug_hull),
                        crate::port::ship::Berth::Docked { .. }
                    )
                })
                .collect()
        })
        .unwrap_or_default();
    for tug_hull in docked_tugs {
        deliver_active_tow_at_port(ctx, tug_hull, now);
        super::commands::push_space_panels(ctx, tug_hull);
    }
}

fn expire_stale_docking_sessions(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    if ctx.w.world_timeline().is_frozen() {
        return;
    }
    let wall_now_s = ctx.w.now();
    let expired: Vec<(ObjId, String)> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            b.docking_sessions
                .iter()
                .filter(|(_, s)| {
                    if s.started_wall_s > 0 && wall_now_s >= s.started_wall_s {
                        wall_now_s - s.started_wall_s
                            >= super::docking::DOCKING_SESSION_TIMEOUT_WALL_S
                    } else {
                        now.at.saturating_sub(s.started_ic_s)
                            >= super::docking::DOCKING_SESSION_TIMEOUT_WALL_S * 3_600
                    }
                })
                .map(|(&hull, s)| (hull, s.challenge.session_id.clone()))
                .collect()
        })
        .unwrap_or_default();
    if expired.is_empty() {
        return;
    }
    for (hull, session_id) in expired {
        if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
            book.docking_sessions.remove(&hull);
        }
        let _ = super::commands::debit_hull_propellant_kg(ctx, hull, 15);
        crate::port::voyage::narrate_hull(
            ctx,
            hull,
            "[DOCKING] Session wall deadline (60s) expired; collar approach aborted with 15 kg RCS spent and hull unpaused.",
        );
        super::commands::push_docking_closed_panel(ctx, hull, &session_id, "expired");
        super::commands::push_space_panels(ctx, hull);
    }
}

fn step_derelict_records(ctx: &mut Ctx<'_>) {
    let wall_now_s = ctx.w.now();
    if ctx.w.world_timeline().is_frozen() {
        // Frozen time is not counted against the window: the next step starts from the thaw.
        if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
            for derelict in book.derelicts.values_mut() {
                if derelict.life_support_checked_wall_s > 0 {
                    derelict.life_support_checked_wall_s = wall_now_s;
                }
            }
        }
        return;
    }
    let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() else {
        return;
    };
    // `SF.R27` (doc 35d §6.1): the window falls by real elapsed seconds, a whole step at a time.
    for derelict in book.derelicts.values_mut() {
        if !derelict.epoch_open {
            continue;
        }
        if derelict.life_support_checked_wall_s <= 0 {
            derelict.life_support_checked_wall_s = wall_now_s;
            continue;
        }
        let elapsed_s = wall_now_s.saturating_sub(derelict.life_support_checked_wall_s);
        if elapsed_s < DERELICT_WINDOW_STEP_WALL_S {
            continue;
        }
        derelict.life_support_remaining_s = derelict
            .life_support_remaining_s
            .saturating_sub(u32::try_from(elapsed_s).unwrap_or(u32::MAX));
        derelict.life_support_checked_wall_s = wall_now_s;
    }
}

/// **Who really held `hull`** when she has no title in the economy (doc 41 cut RS.8; doc 35b
/// §3, doc 35c §6.3): her title's character, her helm, her raider leader, her last pilot, her
/// owner — never the recovering tug, never the god object. `None` when nobody held her.
#[must_use]
pub(crate) fn resolve_hull_prior_owner(
    w: &World,
    hull: ObjId,
    recoverer_hull: ObjId,
) -> Option<ObjId> {
    let real = |who: ObjId| who != hull && who != recoverer_hull && who != mush_core::GOD;
    if let Some(mush_org::PrincipalId::Object(holder)) = w
        .module_state::<mush_economy::EconomyStore>()
        .and_then(|s| s.snapshot().asset(hull))
        .map(|a| a.title_owner.clone())
        && real(holder)
    {
        return Some(holder);
    }
    if let Some(pilot) = crate::port::coop::helm_holder(w, hull).filter(|p| real(*p)) {
        return Some(pilot);
    }
    if let Some(leader) = crate::field::raiders::leader_of(w, hull).filter(|l| real(*l)) {
        return Some(leader);
    }
    if let Some(pilot) = w
        .module_state::<crate::store::TacsimStore>()
        .and_then(|s| match s.voyage_state(hull) {
            crate::port::voyage::VoyageState::Present(v) => v.departed.as_ref().map(|d| d.pilot),
            crate::port::voyage::VoyageState::Absent
            | crate::port::voyage::VoyageState::Unreadable => None,
        })
        .filter(|p| real(*p))
    {
        return Some(pilot);
    }
    w.get(hull).map(|o| o.owner).filter(|o| real(*o))
}

/// **The port base a delivery closes the black box at** (`SF.R19`; doc 41 cut RS.8): the host of
/// the port the recovering hull is docked at (`SF.R28`, doc 35d §6.3), else the host of the first
/// lane port, else the domain's host; `None` when none is a real object.
#[must_use]
pub(crate) fn resolve_nearest_port_base_obj(
    w: &World,
    domain: DomainId,
    recoverer_hull: ObjId,
) -> Option<ObjId> {
    if let crate::port::ship::Berth::Docked { map, .. } =
        crate::port::ship::berth_of(w, recoverer_hull)
        && let Some(host) = map.host.map(ObjId)
        && w.get(host).is_some()
        && host != recoverer_hull
    {
        return Some(host);
    }
    for (_, map) in crate::port::voyage::lane_ports(w) {
        if let Some(host_raw) = map.and_then(|m| m.host) {
            let host = ObjId(host_raw);
            if w.get(host).is_some() && host != recoverer_hull {
                return Some(host);
            }
        }
    }
    w.module_state::<SpatialState>()
        .and_then(|s| s.domains.get(&domain))
        .map(|d| d.host)
        .filter(|host| w.get(*host).is_some() && *host != recoverer_hull)
}

/// Whether a carrier that is, or may yet be, in `domain`'s bubble still has its journey promoted
/// there (`SF.R25`, doc 35d §6.2). A hull in free flight or at a cluster keeps a journey parked
/// in `Promoted` and is in no bubble, so it never holds the domain's activation open.
fn any_bubble_journey_promoted_in(w: &World, domain: DomainId) -> bool {
    let book = w.module_state::<SpaceBubbleBook>();
    w.module_state::<JourneyBook>().is_some_and(|jb| {
        jb.journeys.iter().any(|(hull, j)| {
            matches!(j.state(), JourneyState::Promoted { domain: d } if *d == domain)
                && !book.is_some_and(|b| {
                    b.free_flights.contains_key(hull) || b.cluster_sessions.contains_key(hull)
                })
        })
    })
}

pub(super) fn clear_resolved_bubbles(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    let wall_now_s = ctx.w.now();
    let frozen = ctx.w.world_timeline().is_frozen();
    // Doc 50b (Q-50-26): the operation's foes, read fresh each step, per bubble.
    let op_foes: BTreeMap<mush_sim::DomainId, std::collections::BTreeSet<(ObjId, ObjId)>> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|book| {
            book.by_domain
                .iter()
                .map(|(domain, active)| {
                    let hulls: Vec<ObjId> = active.carriers.keys().copied().collect();
                    let mut pairs = std::collections::BTreeSet::new();
                    for (i, &a) in hulls.iter().enumerate() {
                        for &b in &hulls[i + 1..] {
                            if super::op_sides::foes(ctx.w, a, b) {
                                pairs.insert((a, b));
                            }
                        }
                    }
                    (*domain, pairs)
                })
                .collect()
        })
        .unwrap_or_default();
    let mut detached_carriers: Vec<(ObjId, Option<SpaceShipState>)> = Vec::new();
    let mut lapsed_clamps: Vec<ObjId> = Vec::new();
    let mut waits_begun: Vec<(ObjId, i64)> = Vec::new();
    let mut barred: Vec<ObjId> = Vec::new();
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        let paused_hulls: std::collections::BTreeSet<ObjId> = book
            .docking_sessions
            .iter()
            .filter(|(_, s)| s.paused_from_world_tick)
            .map(|(&h, _)| h)
            .collect();
        let clamped_hulls: std::collections::BTreeSet<ObjId> = book
            .clamped_derelicts
            .keys()
            .copied()
            .filter(|tug| !book.active_tows.contains_key(tug))
            .collect();
        let docking_hulls: Vec<ObjId> = book.docking_sessions.keys().copied().collect();
        for (domain, active) in &mut book.by_domain {
            // Doc 50b (Q-50-26): the operation's foes as they stand now, then (doc 50 cut OP.6,
            // Q-50-62) who has held apart from them long enough.
            if let Some(want) = op_foes.get(domain) {
                active.reconcile_op_foes(want);
            }
            active.track_break_off(wall_now_s);
            // `SF.R25` (doc 35d §3 #8): a collar clamped and never followed by a tow lets go when
            // the hold runs out, so it cannot keep the bubble open.
            let lapsed = active.lapse_holds(wall_now_s);
            lapsed_clamps.extend(lapsed.into_iter().filter(|tug| clamped_hulls.contains(tug)));
            // The wait beside a disabled ship. A collar that lets go on this tick is free again.
            let busy = docking_hulls
                .iter()
                .chain(
                    clamped_hulls
                        .iter()
                        .filter(|tug| !lapsed_clamps.contains(tug)),
                )
                .copied()
                .collect();
            barred.extend(active.end_barred_approaches());
            let begun = active.track_wreck_waits(wall_now_s, frozen, &busy);
            let begun = begun.into_iter();
            waits_begun.extend(begun.map(|hull| (hull, active.stays_for_s(hull, wall_now_s))));
            // Per-carrier clearance and salvage hold (`SF.R17`, `SF.R18`): when multiple carriers
            // share the bubble, any carrier that is clear to resume and not paused for docking
            // detaches and resumes while remaining carriers continue in the bubble.
            if active.carriers.len() > 1 {
                let ready_hulls: Vec<ObjId> = active
                    .carriers
                    .keys()
                    .copied()
                    .filter(|&ch| {
                        !paused_hulls.contains(&ch) && active.is_carrier_clear_to_resume(ch)
                    })
                    .collect();
                let all_ready = ready_hulls.len() == active.carriers.len();
                if !all_ready && !ready_hulls.is_empty() {
                    for ch in ready_hulls {
                        if active.carriers.len() <= 1 {
                            break;
                        }
                        if let Some(entry) = active.carriers.remove(&ch) {
                            book.cleared_interdiction_legs
                                .insert((ch, entry.leg_cursor));
                            let cship = active.bubble.ships.remove(&entry.ship_id);
                            active.ship_hulls.remove(&entry.ship_id);
                            if let Some(picket) = active.picket.as_mut() {
                                picket.carrier_inspection_status.remove(&ch);
                                picket.carrier_inspection_outcome.remove(&ch);
                            }
                            if active.hull == ch
                                && let Some(next_entry) = active.carriers.values().next()
                            {
                                active.hull = next_entry.hull;
                                active.carrier_ship_id = next_entry.ship_id.clone();
                                active.leg_cursor = next_entry.leg_cursor;
                                active.approaching_derelict = next_entry.approaching_derelict;
                                active.holding_for_salvage = next_entry.holding_for_salvage;
                            }
                            let mut completed =
                                CompletedInterdictionBubble::from_closed(active, now.at);
                            completed.hull = ch;
                            book.completed.insert(ch, completed);
                            detached_carriers.push((ch, cship));
                        }
                    }
                }
            }
        }
    }
    for tug in lapsed_clamps {
        let let_go = ctx
            .w
            .module_state_mut::<SpaceBubbleBook>()
            .and_then(|book| book.clamped_derelicts.remove(&tug));
        if let Some(derelict) = let_go {
            let line = format!(
                "[SALVAGE] No tow line followed the clamp; the collar lets go of derelict #{}.",
                derelict.0
            );
            crate::port::voyage::narrate_hull(ctx, tug, &line);
        }
    }
    for hull in barred {
        super::wreck_wait::tell_approach_is_barred(ctx, hull);
    }
    for (hull, stays_s) in waits_begun {
        let line = super::wreck_wait::begun_line(stays_s);
        crate::port::voyage::narrate_hull(ctx, hull, &line);
    }
    for (ch, cship) in detached_carriers {
        mush_sim::tick::clear_unit_standing_orders(ctx.w, ch);
        if let Some(ship) = cship {
            let _ = check_in_space_unit(ctx, ch, &ship, now.at);
        }
        let _ = resume_carrier_journey(ctx, ch, now);
        crate::panel_marks::voyage_changed(ctx.w, ch);
        if let Some(new_cursor) = ctx
            .w
            .module_state::<JourneyBook>()
            .and_then(|jb| jb.get(ch))
            .map(CarrierJourney::cursor)
            && let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
        {
            book.cleared_interdiction_legs.insert((ch, new_cursor));
        }
        let line =
            "[SPACE] Interdiction contact cleared; local bubble closed and transit burn resumed.";
        crate::port::voyage::narrate_hull(ctx, ch, line);
        super::commands::push_space_panels(ctx, ch);
    }

    let Some(book) = ctx.w.module_state::<SpaceBubbleBook>() else {
        return;
    };
    let cleared_domains: Vec<DomainId> = book
        .by_domain
        .iter()
        .filter(|(_, active)| {
            let any_paused = active
                .all_carrier_hulls()
                .iter()
                .any(|(ch, _, _, _)| book.is_hull_paused_for_docking(*ch));
            !any_paused && active.is_clear_to_resume()
        })
        .map(|(&domain, _)| domain)
        .collect();
    if cleared_domains.is_empty() {
        return;
    }

    let mut to_finalize = Vec::new();
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        for domain in cleared_domains {
            let Some(active) = book.by_domain.remove(&domain) else {
                continue;
            };
            let carrier_entries: Vec<(ObjId, Option<SpaceShipState>, u32, i64)> = active
                .all_carrier_hulls()
                .into_iter()
                .map(|(ch, sid, cleg, dep_ic)| {
                    book.cleared_interdiction_legs.insert((ch, cleg));
                    (ch, active.bubble.ships.get(&sid).cloned(), cleg, dep_ic)
                })
                .collect();
            let mut npc_contacts: Vec<(ObjId, SpaceShipState)> = Vec::new();
            if let Some(iship) = active.bubble.ships.get(&active.interdictor_ship_id) {
                npc_contacts.push((active.interdictor_hull, iship.clone()));
            }
            if let Some(picket) = &active.picket {
                if picket.corvette_hull != active.interdictor_hull
                    && let Some(cship) = active.bubble.ships.get(&picket.corvette_ship_id)
                {
                    npc_contacts.push((picket.corvette_hull, cship.clone()));
                }
                if picket.raider_hull != active.interdictor_hull
                    && let Some(rship) = active.bubble.ships.get(&picket.raider_ship_id)
                {
                    npc_contacts.push((picket.raider_hull, rship.clone()));
                }
            }
            for &(ch, _, _, _) in &carrier_entries {
                let mut completed = CompletedInterdictionBubble::from_closed(&active, now.at);
                completed.hull = ch;
                if book.completed.len() >= MAX_COMPLETED_BUBBLES
                    && !book.completed.contains_key(&ch)
                    && let Some(&oldest_hull) = book.completed.keys().next()
                {
                    book.completed.remove(&oldest_hull);
                }
                book.completed.insert(ch, completed);
            }
            to_finalize.push((active.hull, domain, carrier_entries, npc_contacts));
        }
    }

    for (_primary_hull, domain, carrier_entries, npc_contacts) in to_finalize {
        for (ch, cship, _, _) in &carrier_entries {
            mush_sim::tick::clear_unit_standing_orders(ctx.w, *ch);
            if let Some(ship) = cship {
                let _ = check_in_space_unit(ctx, *ch, ship, now.at);
            }
        }

        for (contact_hull, iship) in npc_contacts {
            let assessment = check_in_space_unit(ctx, contact_hull, &iship, now.at).ok();
            if let HullStatus::DisabledDerelict {
                epoch_open,
                life_support_remaining_s,
            } = iship.status
                && let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
            {
                let existing_status = book
                    .derelicts
                    .get(&contact_hull)
                    .and_then(|d| d.salvage_title_status.clone());
                book.derelicts.insert(
                    contact_hull,
                    SpaceDerelictRecord {
                        hull: contact_hull,
                        domain,
                        disabled_at_ic_s: now.at,
                        epoch_open,
                        life_support_remaining_s,
                        life_support_checked_wall_s: 0,
                        assessment,
                        salvage_title_status: existing_status,
                    },
                );
            }
            destroy_unclaimed_npc_hull(ctx, contact_hull);
        }

        for (ch, _, _, _) in &carrier_entries {
            let _ = resume_carrier_journey(ctx, *ch, now);
            crate::panel_marks::voyage_changed(ctx.w, *ch);
            if let Some(new_cursor) = ctx
                .w
                .module_state::<JourneyBook>()
                .and_then(|jb| jb.get(*ch))
                .map(CarrierJourney::cursor)
                && let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
            {
                book.cleared_interdiction_legs.insert((*ch, new_cursor));
            }
            let line = "[SPACE] Interdiction contact cleared; local bubble closed and transit burn resumed.";
            crate::port::voyage::narrate_hull(ctx, *ch, line);
            // The last frame of the bubble says that she is in one (review 53a B-116, B-215).
            super::commands::push_space_panels(ctx, *ch);
        }
        let any_other_promoted = any_bubble_journey_promoted_in(ctx.w, domain);
        if !any_other_promoted {
            let _ = stand_down_domain(ctx, domain, now.clone());
        }
    }
}

fn settle_disabled_carrier_bubbles(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    // 1. Per-carrier disabled settlement in multi-carrier bubbles (`SF.R18`): if some (not all)
    //    carriers in a bubble are disabled into `DisabledDerelict` and ordnance has resolved,
    //    detach and settle each disabled carrier while leaving operational carriers in the bubble.
    let mut partial_settled: Vec<(ObjId, ObjId, DomainId, Option<SpaceShipState>)> = Vec::new();
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        for (&domain, active) in &mut book.by_domain {
            if !active.bubble.torpedoes.is_empty() || !active.bubble.railgun_slugs.is_empty() {
                continue;
            }
            if active.carriers.len() <= 1 {
                continue;
            }
            let disabled_hulls: Vec<ObjId> =
                active
                    .carriers
                    .values()
                    .filter(|c| {
                        active.bubble.ships.get(&c.ship_id).is_some_and(|s| {
                            matches!(s.status, HullStatus::DisabledDerelict { .. })
                        })
                    })
                    .map(|c| c.hull)
                    .collect();
            if disabled_hulls.is_empty() || disabled_hulls.len() == active.carriers.len() {
                continue;
            }
            for ch in disabled_hulls {
                if active.carriers.len() <= 1 {
                    break;
                }
                if let Some(entry) = active.carriers.remove(&ch) {
                    let cship = active.bubble.ships.get(&entry.ship_id).cloned();
                    if let Some(picket) = active.picket.as_mut() {
                        picket.carrier_inspection_status.remove(&ch);
                        picket.carrier_inspection_outcome.remove(&ch);
                    }
                    if active.hull == ch
                        && let Some(next_entry) = active.carriers.values().next()
                    {
                        active.hull = next_entry.hull;
                        active.carrier_ship_id = next_entry.ship_id.clone();
                        active.leg_cursor = next_entry.leg_cursor;
                        active.approaching_derelict = next_entry.approaching_derelict;
                        active.holding_for_salvage = next_entry.holding_for_salvage;
                    }
                    let mut completed = CompletedInterdictionBubble::from_closed(active, now.at);
                    completed.hull = ch;
                    book.completed.insert(ch, completed);
                    partial_settled.push((ch, active.interdictor_hull, domain, cship));
                }
            }
        }
    }

    for (hull, _interdictor_hull, domain, carrier_ship) in partial_settled {
        mush_sim::tick::clear_unit_standing_orders(ctx.w, hull);
        if let Some(ship) = carrier_ship {
            let assessment = check_in_space_unit(ctx, hull, &ship, now.at).ok();
            let (epoch_open, life_support_remaining_s) = match ship.status {
                HullStatus::DisabledDerelict {
                    epoch_open,
                    life_support_remaining_s,
                } => (epoch_open, life_support_remaining_s),
                HullStatus::Operational => (true, DERELICT_LIFE_SUPPORT_S),
            };
            if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
                let existing_status = book
                    .derelicts
                    .get(&hull)
                    .and_then(|d| d.salvage_title_status.clone());
                book.derelicts.insert(
                    hull,
                    SpaceDerelictRecord {
                        hull,
                        domain,
                        disabled_at_ic_s: now.at,
                        epoch_open,
                        life_support_remaining_s,
                        life_support_checked_wall_s: 0,
                        assessment,
                        salvage_title_status: existing_status,
                    },
                );
            }
        }
        let _ = mush_sim::fail_carrier_journey(
            ctx,
            hull,
            "carrier hull disabled into an open-epoch derelict",
        );
        crate::panel_marks::voyage_changed(ctx.w, hull);
        crate::port_finance_feed::ship_lost_or_found(ctx.w, hull);
        let line = "[SPACE] Drive offline; hull adrift as an open-epoch derelict with 48 hours of life support.";
        crate::port::voyage::narrate_hull(ctx, hull, line);
        // Her crew's last frame is one of a fight that is over (review 53a B-215).
        super::commands::push_space_panels(ctx, hull);
    }

    let Some(book) = ctx.w.module_state::<SpaceBubbleBook>() else {
        return;
    };
    let disabled_domains: Vec<DomainId> = book
        .by_domain
        .iter()
        .filter(|(_, active)| active.is_carrier_disabled_and_settled())
        .map(|(&domain, _)| domain)
        .collect();
    if disabled_domains.is_empty() {
        return;
    }

    let mut settled = Vec::new();
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        for domain in disabled_domains {
            let Some(active) = book.by_domain.remove(&domain) else {
                continue;
            };
            let interdictor_hull = active.interdictor_hull;
            let carrier_ships: Vec<(ObjId, Option<SpaceShipState>)> = active
                .all_carrier_hulls()
                .into_iter()
                .map(|(ch, sid, _, _)| (ch, active.bubble.ships.get(&sid).cloned()))
                .collect();
            let mut npc_contacts: Vec<(ObjId, SpaceShipState)> = Vec::new();
            if let Some(iship) = active.bubble.ships.get(&active.interdictor_ship_id) {
                npc_contacts.push((active.interdictor_hull, iship.clone()));
            }
            if let Some(picket) = &active.picket {
                if picket.corvette_hull != active.interdictor_hull
                    && let Some(cship) = active.bubble.ships.get(&picket.corvette_ship_id)
                {
                    npc_contacts.push((picket.corvette_hull, cship.clone()));
                }
                if picket.raider_hull != active.interdictor_hull
                    && let Some(rship) = active.bubble.ships.get(&picket.raider_ship_id)
                {
                    npc_contacts.push((picket.raider_hull, rship.clone()));
                }
            }
            for &(ch, _) in &carrier_ships {
                let mut completed = CompletedInterdictionBubble::from_closed(&active, now.at);
                completed.hull = ch;
                if book.completed.len() >= MAX_COMPLETED_BUBBLES
                    && !book.completed.contains_key(&ch)
                    && let Some(&oldest_hull) = book.completed.keys().next()
                {
                    book.completed.remove(&oldest_hull);
                }
                book.completed.insert(ch, completed);
            }
            settled.push((interdictor_hull, domain, carrier_ships, npc_contacts));
        }
    }

    for (_interdictor_hull, domain, carrier_ships, npc_contacts) in settled {
        for (npc_hull, npc_ship) in npc_contacts {
            let assessment = check_in_space_unit(ctx, npc_hull, &npc_ship, now.at).ok();
            if let HullStatus::DisabledDerelict {
                epoch_open,
                life_support_remaining_s,
            } = npc_ship.status
                && let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
            {
                let existing_status = book
                    .derelicts
                    .get(&npc_hull)
                    .and_then(|d| d.salvage_title_status.clone());
                book.derelicts.insert(
                    npc_hull,
                    SpaceDerelictRecord {
                        hull: npc_hull,
                        domain,
                        disabled_at_ic_s: now.at,
                        epoch_open,
                        life_support_remaining_s,
                        life_support_checked_wall_s: 0,
                        assessment,
                        salvage_title_status: existing_status,
                    },
                );
            }
            destroy_unclaimed_npc_hull(ctx, npc_hull);
        }
        for (hull, carrier_ship) in carrier_ships {
            mush_sim::tick::clear_unit_standing_orders(ctx.w, hull);
            let Some(ship) = carrier_ship else {
                continue;
            };
            let assessment = check_in_space_unit(ctx, hull, &ship, now.at).ok();
            let (epoch_open, life_support_remaining_s) = match ship.status {
                HullStatus::DisabledDerelict {
                    epoch_open,
                    life_support_remaining_s,
                } => (epoch_open, life_support_remaining_s),
                HullStatus::Operational => (true, DERELICT_LIFE_SUPPORT_S),
            };
            if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
                let existing_status = book
                    .derelicts
                    .get(&hull)
                    .and_then(|d| d.salvage_title_status.clone());
                book.derelicts.insert(
                    hull,
                    SpaceDerelictRecord {
                        hull,
                        domain,
                        disabled_at_ic_s: now.at,
                        epoch_open,
                        life_support_remaining_s,
                        life_support_checked_wall_s: 0,
                        assessment,
                        salvage_title_status: existing_status,
                    },
                );
            }
            let _ = mush_sim::fail_carrier_journey(
                ctx,
                hull,
                "carrier hull disabled into an open-epoch derelict",
            );
            crate::panel_marks::voyage_changed(ctx.w, hull);
            crate::port_finance_feed::ship_lost_or_found(ctx.w, hull);
            let line = "[SPACE] Drive offline; hull adrift as an open-epoch derelict with 48 hours of life support.";
            crate::port::voyage::narrate_hull(ctx, hull, line);
            // Her crew's last frame is one of a fight that is over (review 53a B-215).
            super::commands::push_space_panels(ctx, hull);
        }
        let any_other_promoted = any_bubble_journey_promoted_in(ctx.w, domain);
        if !any_other_promoted {
            let _ = stand_down_domain(ctx, domain, now.clone());
        }
    }
}

/// **What one tick's pass over the bubbles reads of the world**, read once before the
/// pass (doc 44 unit MW.11): the clocks, the hulls a docking session holds, the crews'
/// standing orders, the think host and the store.
struct BubbleTick<'a> {
    /// Whether the world's timeline is frozen.
    frozen: bool,
    /// The world's wall second.
    wall_now_s: i64,
    /// The world's IC second.
    ic_now_s: i64,
    /// The hulls a docking session holds.
    paused_hulls: &'a std::collections::BTreeSet<ObjId>,
    /// The crews' standing orders.
    standing_orders: &'a mush_sim::tick::StandingOrderBook,
    /// Where the bubbles' minds think.
    host: &'a ThinkHost,
    /// Where a seal's source is looked up.
    store: Option<&'a TacsimStore>,
    /// The world, for what a backup mind reads of its hull.
    w: &'a World,
}

/// One combat report a stepped bubble leaves for the black boxes: the carrier and the
/// interdictor, by hull and by ship id, the events, and how each stands.
type CombatReport = (
    ObjId,
    ObjId,
    String,
    String,
    Vec<super::bubble::SpaceCombatEvent>,
    OperationalState,
    OperationalState,
);

/// What one tick's pass over the bubbles leaves for the world to finish.
#[derive(Default)]
struct BubbleTickOut {
    /// What each backup seat left to settle with the world in hand.
    backup_flown: Vec<(ObjId, super::backup::BubbleBackup)>,
    /// The carriers that ran a picket and have no outcome recorded yet.
    ran_picket_hulls: Vec<ObjId>,
    /// The steps that had combat events.
    combat_reports: Vec<CombatReport>,
    /// What damage control tells each carrier's crew (Q-53-12).
    patch_lines: Vec<(ObjId, String)>,
    /// The guidance orders that ended, for each carrier's bridge (Q-53-15).
    guidance_lines: Vec<(ObjId, String)>,
}

/// **One bubble's step on one tick** (`SF.R10`, `SF.R29`; doc 44 unit MW.11, Q-44-28).
/// Answers whether the bubble stepped: `false` when no step is due yet, when the world is
/// frozen, or when the thinks its last step collected have not answered and the host
/// holds late steps. A step, in order: the answers of the last step's thinks land through
/// the one applier; the crews' standing orders are applied; the bubble flies; the host's
/// own rules are settled on that state; and the minds' next thinks are collected on it and
/// handed to the pool.
fn step_bubble(
    active: &mut ActiveInterdictionBubble,
    tick: &BubbleTick<'_>,
    linkdead_hulls: &mut BTreeMap<ObjId, SpaceLinkdeadState>,
    out: &mut BubbleTickOut,
) -> bool {
    let hull = active.hull;
    let wall_now_s = tick.wall_now_s;
    active.bubble.outage_frozen = tick.frozen;
    if tick.frozen {
        // Frozen time is not owed back as one long step when the clock resumes (doc 35d §6.5).
        if active.last_stepped_wall_s > 0 {
            active.last_stepped_wall_s = wall_now_s;
        }
        return false;
    }
    // `SF.R25` (doc 35d §2 #4, Q-35d-3's default): a docking session holds the docking hull
    // alone, her drive cut; every other ship in the bubble keeps its clock.
    for (chull, cship_id, _, _) in active.all_carrier_hulls() {
        let hold = tick.paused_hulls.contains(&chull);
        if let Some(ship) = active.bubble.ships.get_mut(&cship_id)
            && ship.docking_hold != hold
        {
            ship.docking_hold = hold;
        }
    }
    // Doc 44 unit MW.11: a step that was held for its thinks is due at every tick until
    // it is taken, and is taken as it first fell due.
    let held = active.thinks_owed.and_then(|owed| {
        let (owner, mark) = active.think_owner(owed);
        tick.host.held_step(owner, mark)
    });
    let due = if let Some(held) = held {
        held
    } else {
        let cadence_ms = active.adaptive_step_wall_ms();
        // One fire steps the wall time since the last, up to `MAX_BUBBLE_TICK_STEP_MS`. Time
        // past that is a stall and is not simulated (`SF.R29`, doc 35d §6.5: carrying it over
        // would fast-forward a fight the crews could not answer). A clock that steps back
        // re-anchors the bubble; it used to hold it still until the clock caught up.
        let dt_wall_ms = if active.last_stepped_wall_s > 0 {
            if wall_now_s < active.last_stepped_wall_s {
                active.last_stepped_wall_s = wall_now_s;
                return false;
            }
            let elapsed_wall_s = wall_now_s - active.last_stepped_wall_s;
            if elapsed_wall_s == 0
                || (cadence_ms == CRUISE_STEP_WALL_MS
                    && elapsed_wall_s * 1_000 < i64::from(CRUISE_STEP_WALL_MS))
            {
                return false;
            }
            u32::try_from(elapsed_wall_s.saturating_mul(1_000))
                .unwrap_or(MAX_BUBBLE_TICK_STEP_MS)
                .min(MAX_BUBBLE_TICK_STEP_MS)
        } else {
            1_000
        };
        Due {
            dt_wall_ms,
            ic_now_s: tick.ic_now_s,
        }
    };
    // Doc 44 unit MW.11 (Q-44-28): the step is taken only when the thinks the last one
    // collected have answered. On the server a batch that is late holds this bubble where
    // it stands and the tick goes on; the world thread never waits for a worker.
    let Some((answers, due)) =
        thinks_for_step(active, tick.host, tick.store, tick.w, linkdead_hulls, due)
    else {
        return false;
    };
    let Due {
        dt_wall_ms,
        ic_now_s,
    } = due;
    active.last_stepped_wall_s = wall_now_s;
    // The seat's upkeep of each hull a backup mind flies, before her answer lands.
    for (chull, cship_id, _, _) in active.all_carrier_hulls() {
        if linkdead_hulls
            .get(&chull)
            .is_some_and(SpaceLinkdeadState::backup_has_helm)
        {
            super::backup::seat_in_bubble(active, &cship_id);
        }
    }
    // The answers land, in the order they were collected, through the one applier.
    let held = Tracks::of(active);
    let mut events = Vec::new();
    for mut answer in answers {
        // A ship that has left the bubble since the think was collected names nothing now:
        // an intent on its contact is dropped by the applier, as one on an unknown contact.
        answer
            .contacts
            .retain(|_, ship_id| active.bubble.ships.contains_key(ship_id));
        land_bubble_think(
            tick.w,
            active,
            answer,
            linkdead_hulls,
            &mut out.backup_flown,
            &mut events,
            dt_wall_ms,
        );
    }
    super::combat_rows::file(active, &held, &events);
    for (chull, cship_id, _, _) in active.all_carrier_hulls() {
        if linkdead_hulls
            .get(&chull)
            .is_some_and(SpaceLinkdeadState::backup_has_helm)
        {
            continue;
        }
        let is_linkdead = active
            .bubble
            .ships
            .get(&cship_id)
            .is_some_and(|s| s.crew_linkdead);
        if is_linkdead {
            continue;
        }
        if let Some(order) = tick.standing_orders.get(chull, OrderChannel::Posture)
            && let OrderValue::Emcon { level } = order.value()
        {
            let posture = match level {
                0 => EmconPosture::Ghost,
                1 => EmconPosture::Passive,
                2 => EmconPosture::Standard,
                _ => EmconPosture::ActiveCombat,
            };
            if active
                .bubble
                .ships
                .get(&cship_id)
                .is_some_and(|s| s.emcon != posture)
            {
                let _ = active.tape.record_and_apply(
                    &mut active.bubble,
                    BubbleInputCommand::SetEmcon {
                        ship_id: cship_id.clone(),
                        posture,
                    },
                );
            }
        }
        // Q-53-15: guidance steers her, so the throttle order from before it waits.
        if !active.guidance_for(chull).is_manual() {
            if let Some(line) = super::guidance::steer(active, chull, dt_wall_ms, &mut events) {
                out.guidance_lines.push((chull, line));
            }
            continue;
        }
        if let Some(order) = tick.standing_orders.get(chull, OrderChannel::Thrust)
            && let OrderValue::Scalar { value } = order.value()
            && *value <= 0
            && active
                .bubble
                .ships
                .get(&cship_id)
                .is_some_and(|s| s.thrust_mmps2 != [0, 0, 0])
        {
            let _ = active.tape.record_and_apply(
                &mut active.bubble,
                BubbleInputCommand::CommandBurnMmps2 {
                    ship_id: cship_id.clone(),
                    thrust_mmps2: [0, 0, 0],
                    force_into_reserve: false,
                },
            );
        }
    }
    let held = Tracks::of(active);
    let flown = active.tape.record_and_apply(
        &mut active.bubble,
        BubbleInputCommand::StepWall {
            dt_wall_ms,
            ic_now_s,
        },
    );
    super::combat_rows::file(active, &held, &flown);
    events.extend(flown);
    if active.approaching_derelict || active.carriers.values().any(|c| c.approaching_derelict) {
        step_derelict_approach_in_bubble(active, dt_wall_ms);
    }
    // The host's rules are settled on the step just taken, and the minds' next thinks
    // are collected on the state it leaves and handed to the pool. Nothing moves the
    // bubble after this but a crew's command, so a bubble read back after a restart
    // collects on the same state. Their intents land at the head of its next step.
    let owed = ThinksOwed {
        step: active.steps.saturating_add(1),
        step_ms: dt_wall_ms,
    };
    let asks = collect_bubble_thinks(active, tick.host, tick.store, tick.w, linkdead_hulls, owed);
    let (owner, mark) = active.think_owner(owed);
    active.thinks_owed = tick.host.submit(owner, mark, asks).then_some(owed);
    if let Some(picket) = active.picket.as_ref() {
        for (chull, _, _) in active.carrier_picket_entries() {
            if picket.inspection_status_for(chull)
                == super::picket::PicketInspectionStatus::RanThePicket
                && picket.inspection_outcome_for(chull).is_none()
            {
                out.ran_picket_hulls.push(chull);
            }
        }
    }
    active.push_bounded_snapshot();
    active.compact_tape_if_needed();
    active.steps = active.steps.saturating_add(1);
    let crews = active.all_carrier_hulls();
    out.patch_lines.extend(events.iter().filter_map(|event| {
        let (ship_id, line) = super::commands::patch_news(event)?;
        let (chull, ..) = crews.iter().find(|(_, id, _, _)| id == ship_id)?;
        Some((*chull, line))
    }));
    if !events.is_empty() {
        let carrier_state = active
            .bubble
            .ships
            .get(&active.carrier_ship_id)
            .map(|s| match s.status {
                HullStatus::Operational => OperationalState::Operational,
                HullStatus::DisabledDerelict { .. } => OperationalState::Disabled,
            })
            .unwrap_or(OperationalState::Operational);
        let interdictor_state = active
            .bubble
            .ships
            .get(&active.interdictor_ship_id)
            .map(|s| match s.status {
                HullStatus::Operational => OperationalState::Operational,
                HullStatus::DisabledDerelict { .. } => OperationalState::Disabled,
            })
            .unwrap_or(OperationalState::Operational);
        out.combat_reports.push((
            hull,
            active.interdictor_hull,
            active.carrier_ship_id.clone(),
            active.interdictor_ship_id.clone(),
            events,
            carrier_state,
            interdictor_state,
        ));
    }
    true
}

fn step_active_bubbles(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    let frozen = ctx.w.world_timeline().is_frozen();
    let wall_now_s = ctx.w.now();
    let standing_orders = mush_sim::tick::standing_orders_snapshot(ctx.w);
    // Doc 44 unit MW.11: every think of a bubble goes through the store's host, onto the
    // server's pool. The space tick does not run for a world with no store.
    let Some(host) = super::thinks::host_of(ctx.w) else {
        return;
    };

    let Some(slot) = ctx.w.module_state_mut::<SpaceBubbleBook>() else {
        return;
    };
    if slot.by_domain.is_empty() {
        // The last bubble has closed: nothing of its thinks is kept.
        host.keep_bubbles(&std::collections::BTreeSet::new());
        return;
    }
    // `SF.R29` (doc 35d §6.6, `D-35-17`): the book is lifted out of the world for the step so
    // the store can be read beside it. The doctrines then resolve a mind's source from the
    // store first, as every other sealed mind does; they were handed no store, so only the
    // compiled-in sources ever ran. Nothing in the loop returns early; the book goes back below.
    let mut lifted = std::mem::take(slot);
    let store = ctx.w.module_state::<TacsimStore>();
    let book = &mut lifted;
    // Doc 35 §11: the hulls a backup mind has. Their records leave the book for the loop, so
    // the seat can write its memory while the bubbles are borrowed.
    let mut linkdead_hulls = std::mem::take(&mut book.linkdead_hulls);

    let paused_hulls: std::collections::BTreeSet<ObjId> = book
        .docking_sessions
        .iter()
        .filter(|(_, s)| s.paused_from_world_tick)
        .map(|(&h, _)| h)
        .collect();

    let tick = BubbleTick {
        frozen,
        wall_now_s,
        ic_now_s: now.at,
        paused_hulls: &paused_hulls,
        standing_orders: &standing_orders,
        host: &host,
        store,
        w: ctx.w,
    };
    let mut out = BubbleTickOut::default();
    for active in book.by_domain.values_mut() {
        let _ = step_bubble(active, &tick, &mut linkdead_hulls, &mut out);
    }
    let BubbleTickOut {
        backup_flown,
        ran_picket_hulls,
        combat_reports,
        patch_lines,
        guidance_lines,
    } = out;
    // A bubble that has closed leaves no batch behind.
    host.keep_bubbles(&book.by_domain.keys().copied().collect());
    lifted.linkdead_hulls = linkdead_hulls;
    if let Some(slot) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        *slot = lifted;
    }
    for (hull, flown) in backup_flown {
        super::backup::settle_bubble_backup(ctx, hull, flown);
    }
    // Every carrier is sent her frame at the end of this step.
    let _ = super::combat_rows::tell(ctx);
    for (hull, line) in patch_lines {
        crate::port::voyage::narrate_hull(ctx, hull, &line);
    }
    for (hull, line) in guidance_lines {
        super::guidance::tell_bridge(ctx, hull, &line);
    }

    let burned_hulls: Vec<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let mut out = Vec::new();
            for active in b.by_domain.values() {
                if active.carriers.is_empty() {
                    let cur_kg = active
                        .bubble
                        .ships
                        .get(&active.carrier_ship_id)
                        .map_or(0, |s| s.propellant_kg);
                    if active.last_synced_propellant_kg > cur_kg {
                        out.push(active.hull);
                    }
                } else {
                    for entry in active.carriers.values() {
                        let cur_kg = active
                            .bubble
                            .ships
                            .get(&entry.ship_id)
                            .map_or(0, |s| s.propellant_kg);
                        if entry.last_synced_propellant_kg > cur_kg {
                            out.push(entry.hull);
                        }
                    }
                }
            }
            out
        })
        .unwrap_or_default();
    for hull in burned_hulls {
        super::commands::sync_bubble_propellant_to_ledger(ctx, hull);
    }

    // Doc 50 unit CR (doc 50a A-10e): a hull past the boundary is ruled as `+helm/run` is,
    // with her pilot as the officer, and the incident follows the landed ruling.
    for hull in ran_picket_hulls {
        super::customs::file_breach(ctx, hull);
    }

    if !combat_reports.is_empty()
        && let Some(salvage_book) = ctx.w.module_state_mut::<SalvageClaimBook>()
    {
        for (
            hull,
            interdictor_hull,
            carrier_ship_id,
            interdictor_ship_id,
            events,
            carrier_state,
            interdictor_state,
        ) in combat_reports
        {
            let _ = record_space_combat_to_black_box(
                salvage_book,
                hull,
                &carrier_ship_id,
                Some(interdictor_hull),
                &events,
                carrier_state,
                now.at,
            );
            let _ = record_space_combat_to_black_box(
                salvage_book,
                interdictor_hull,
                &interdictor_ship_id,
                Some(hull),
                &events,
                interdictor_state,
                now.at,
            );
        }
    }

    let stepped_carrier_hulls: Vec<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let mut out = Vec::new();
            for active in b.by_domain.values() {
                for (chull, _, _, _) in active.all_carrier_hulls() {
                    if !out.contains(&chull) {
                        out.push(chull);
                    }
                }
            }
            out
        })
        .unwrap_or_default();
    for chull in stepped_carrier_hulls {
        super::commands::push_space_panels(ctx, chull);
    }
}

/// How often the crew of a ship on a passage gets a frame, real seconds.
const PASSAGE_FRAME_SECS: i64 = 5;

/// Send the crew of each ship on a passage her frames, because her speed changes all the way.
fn tell_crews_on_passage(ctx: &mut Ctx<'_>) {
    if ctx.w.now() % PASSAGE_FRAME_SECS != 0 || ctx.w.world_timeline().is_frozen() {
        return;
    }
    let hulls: std::collections::BTreeSet<ObjId> = ctx
        .w
        .connected()
        .filter_map(|person| super::commands::hull_aboard_for_actor(ctx.w, person))
        .filter(|hull| {
            let journey = ctx
                .w
                .module_state::<JourneyBook>()
                .and_then(|book| book.get(*hull));
            journey.is_some_and(|journey| {
                use mush_sim::JourneyState::{Cruising, Diverted};
                matches!(journey.state(), Cruising | Diverted { .. })
            })
        })
        .collect();
    for hull in hulls {
        super::commands::push_space_panels(ctx, hull);
    }
}

fn step_free_flight_records(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    if ctx.w.world_timeline().is_frozen() {
        return;
    }
    let held: Vec<ObjId> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|book| {
            book.free_flights
                .iter()
                .filter(|(_, flight)| flight.held_throttle.is_some())
                .map(|(&hull, _)| hull)
                .collect()
        })
        .unwrap_or_default();
    for hull in held {
        super::throttle::pay_for_held_throttle(ctx, hull, now.at);
    }
    let (hulls, paused_hulls): (
        Vec<(ObjId, mush_core::CanonicalId)>,
        std::collections::BTreeSet<ObjId>,
    ) = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let paused: std::collections::BTreeSet<ObjId> = b
                .docking_sessions
                .iter()
                .filter(|(_, s)| s.paused_from_world_tick)
                .map(|(&h, _)| h)
                .collect();
            let active = b
                .free_flights
                .iter()
                .filter(|(hull, _)| !paused.contains(hull))
                .map(|(&hull, rec)| (hull, rec.target_place.clone()))
                .collect();
            (active, paused)
        })
        .unwrap_or_default();
    if !paused_hulls.is_empty()
        && let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
    {
        for hull in paused_hulls {
            if let Some(rec) = book.free_flights.get_mut(&hull) {
                let dt_paused = now.at.saturating_sub(rec.last_ic_s).max(0);
                rec.last_ic_s = rec.last_ic_s.max(now.at);
                if let Some(arr_ic) = &mut rec.cluster_arrival_ic_s {
                    *arr_ic = arr_ic.saturating_add(dt_paused);
                }
            }
        }
    }
    if hulls.is_empty() {
        return;
    }

    let mut target_vels: BTreeMap<ObjId, Option<[i64; 3]>> = BTreeMap::new();
    let mut target_positions: BTreeMap<ObjId, Option<[i64; 3]>> = BTreeMap::new();
    let mut prev_target_positions: BTreeMap<ObjId, Option<[i64; 3]>> = BTreeMap::new();
    let prev_ic_by_hull: BTreeMap<ObjId, i64> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            b.free_flights
                .iter()
                .map(|(&h, r)| (h, r.last_ic_s))
                .collect()
        })
        .unwrap_or_default();
    if let Some(store) = ctx.w.module_state::<TacsimStore>()
        && let Ok(lane) = mush_core::CanonicalId::new(crate::definitions::content::LANE_PACK)
        && let Some(version) = store.applied_in(ctx.w, &lane)
        && let Ok((sky, pack)) = crate::port::voyage::lane_sky_of(ctx.w, version)
    {
        for (hull, target_place) in &hulls {
            if let Ok(body) = crate::port::passage::body_or_place_of(&sky, pack, target_place) {
                let vel = sky
                    .velocity_mps(&body, now.at)
                    .map(|[vx, vy, vz]| [i64::from(vx), i64::from(vy), i64::from(vz)]);
                target_vels.insert(*hull, vel);
                let pos = sky.position_km(&body, now.at).map(|p| [p.x, p.y, p.z]);
                target_positions.insert(*hull, pos);
                let prev_ic = prev_ic_by_hull.get(hull).copied().unwrap_or(now.at);
                let prev_pos = sky.position_km(&body, prev_ic).map(|p| [p.x, p.y, p.z]);
                prev_target_positions.insert(*hull, prev_pos);
            }
        }
    }

    let is_cluster_by_hull: BTreeMap<ObjId, bool> = hulls
        .iter()
        .map(|(h, tp)| {
            (
                *h,
                super::mining::lookup_orbital_cluster(ctx.w, tp.as_str()).is_some(),
            )
        })
        .collect();
    let mut arrived_bodies: Vec<(ObjId, String)> = Vec::new();
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        for (hull, _) in &hulls {
            let tvel = target_vels.get(hull).copied().flatten();
            let tpos = target_positions.get(hull).copied().flatten();
            let prev_tpos = prev_target_positions.get(hull).copied().flatten();
            if let Some(rec) = book.free_flights.get_mut(hull) {
                let dt_ic_s = now.at.saturating_sub(rec.last_ic_s);
                let prev_ic = rec.last_ic_s;
                let was_co_located = prev_tpos.is_some_and(|p| rec.pos_km == p);
                if dt_ic_s > 0 && rec.is_at_body {
                    // Doc 55 repair R4: until she burns she keeps her place there, without fuel.
                    rec.keep_station(dt_ic_s, tpos, tvel);
                } else if dt_ic_s > 0 {
                    rec.step_ic_s(dt_ic_s, tvel);
                    if let (Some(arr_ic), Some(pos)) = (rec.cluster_arrival_ic_s, tpos)
                        && now.at < arr_ic
                        && arr_ic > prev_ic
                    {
                        let rem_ic = arr_ic - prev_ic;
                        for (rec_p, &target_p) in rec.pos_km.iter_mut().zip(pos.iter()) {
                            let d = i128::from(target_p) - i128::from(*rec_p);
                            let step = (d * i128::from(dt_ic_s)) / i128::from(rem_ic);
                            *rec_p = (i128::from(*rec_p) + step)
                                .clamp(i128::from(i64::MIN / 2), i128::from(i64::MAX / 2))
                                as i64;
                        }
                    } else if was_co_located
                        && let (Some(pos), Some(vel)) = (tpos, tvel)
                        && super::picket::relative_speed_3d_mmps(rec.vel_mps, vel)
                            .saturating_mul(dt_ic_s.max(0))
                            < 500
                    {
                        rec.pos_km = pos;
                    }
                }
                if !is_cluster_by_hull.get(hull).copied().unwrap_or(false)
                    && rec
                        .cluster_arrival_ic_s
                        .is_some_and(|arr_ic| now.at >= arr_ic)
                {
                    if let Some(pos) = tpos {
                        rec.pos_km = pos;
                    }
                    if let Some(vel) = tvel {
                        rec.vel_mps = vel;
                    }
                    rec.cluster_arrival_ic_s = None;
                    rec.is_at_body = true;
                    // All that was paid for the way is flown.
                    rec.prepaid_unflown_t = 0;
                    arrived_bodies.push((*hull, rec.target_place.as_str().to_owned()));
                }
            }
        }
    }
    for (hull, body_name) in arrived_bodies {
        let line = format!(
            "[SPACE] Arrived in orbit at `{body_name}`; bridge canopy tracking local system."
        );
        crate::port::voyage::narrate_hull(ctx, hull, &line);
    }

    // Promote any free-flight hulls that have reached their destination orbital cluster (`SF.R9`, `SF.R22`, `D-35-5`, `D-35-17`):
    let arrived_clusters: Vec<(ObjId, super::mining::ResolvedOrbitalCluster)> = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            b.free_flights
                .iter()
                .filter_map(|(&hull, rec)| {
                    let cluster =
                        super::mining::lookup_orbital_cluster(ctx.w, rec.target_place.as_str())?;
                    let arrived = rec
                        .cluster_arrival_ic_s
                        .is_some_and(|arr_ic| now.at >= arr_ic);
                    arrived.then_some((hull, cluster))
                })
                .collect()
        })
        .unwrap_or_default();
    for (hull, cluster) in arrived_clusters {
        let _ = super::mining::ensure_cluster_laid_up(ctx, &cluster, hull);
        set_free_flight(ctx.w, hull, None);
        if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
            let existing_drones = book
                .cluster_sessions
                .get(&hull)
                .map(|s| s.drone_things.clone())
                .unwrap_or_default();
            // Doc 44 unit MW.12: a session this arrival replaces leaves its drones behind.
            book.end_cluster_session(hull);
            let mut session =
                super::mining::ActiveClusterMiningSession::new(hull, cluster.id.clone(), now.at);
            session.drone_things = existing_drones;
            book.cluster_sessions.insert(hull, session);
        }
        let line = format!(
            "[SPACE] Arrived at {} ({}); orbital cluster site promoted.",
            cluster.display_name(),
            cluster.as_str(),
        );
        crate::port::voyage::narrate_hull(ctx, hull, &line);
    }
    for (hull, _) in hulls {
        super::commands::push_space_panels(ctx, hull);
    }
}

/// **The interdictor's stand-down, hull by hull, on state** (doc 44 unit MW.9; Q-44-24).
///
/// A carrier that is under the heave-to speed against an interdictor that still stands has
/// complied: the interdictor's party and hers end their fight, both ways, whoever fired
/// first ([`LocalSpaceBubble::stand_down_parties`]), and no other party is touched. Each
/// hull is stood down once; one that takes up the fight again afterwards is hostile like any
/// other and is not offered a second.
///
/// This is the host's rule, as a customs clearance is. A doctrine cannot refuse it: no
/// intent names it.
fn settle_interdictor_stand_down(active: &mut ActiveInterdictionBubble) {
    let Some(interdictor_vel) = active
        .bubble
        .ships
        .get(&active.interdictor_ship_id)
        .filter(|ship| ship.status == HullStatus::Operational)
        .map(|ship| ship.vel_mmps)
    else {
        return;
    };
    for (hull, ship_id, party) in active.carrier_picket_entries() {
        if active.stood_down.contains(&hull)
            || active.bubble.party_relation(INTERDICTOR_PARTY, party) != Relation::Hostile
        {
            continue;
        }
        let hove_to = active.bubble.ships.get(&ship_id).is_some_and(|ship| {
            ship.status == HullStatus::Operational
                && super::picket::relative_speed_3d_mmps(ship.vel_mmps, interdictor_vel)
                    < super::picket::HEAVE_TO_REL_VEL_MMPS
        });
        if hove_to {
            active.bubble.stand_down_parties(INTERDICTOR_PARTY, party);
            active.stood_down.insert(hull);
        }
    }
}

/// **Collect the interdictor's think** on the step its bubble has just taken (doc 44 units
/// MW.9 and MW.11), after the host has settled who is stood down. `step_ms` is what the
/// bubble steps by.
fn collect_interdictor_think(
    active: &mut ActiveInterdictionBubble,
    host: &ThinkHost,
    store: Option<&TacsimStore>,
    step_ms: u32,
) -> Option<Ask> {
    settle_interdictor_stand_down(active);
    if active
        .bubble
        .ships
        .get(&active.interdictor_ship_id)
        .is_none_or(|ship| ship.status != HullStatus::Operational)
    {
        return None;
    }
    let situation = active.situation(step_ms);
    // Doc 44 unit MW.10: it thinks with the mind it was sealed with when the bubble opened,
    // and with no other. With no seal it does not think.
    let sealed = active
        .interdictor_seal
        .as_ref()
        .map(|seal| seal.source_sha256)?;
    super::picket::collect_bubble_think(
        host,
        store,
        &active.bubble,
        Thinker::Interdictor,
        &active.interdictor_ship_id,
        active.interdictor_hull,
        &[sealed],
        active.interdictor_think_seq,
        &active.interdictor_memory,
        &mut active.interdictor_contacts,
        &situation,
    )
}

/// **Land the interdictor's answer** at the head of its bubble's next step, through the one
/// applier ([`super::applier::apply_intents`]). An answer for a think its record has moved
/// past, or for a hull that no longer flies, is dropped; one with no clean result changes
/// nothing.
fn land_interdictor_think(
    active: &mut ActiveInterdictionBubble,
    answer: Answer,
    emitted: &mut Vec<super::bubble::SpaceCombatEvent>,
) {
    if answer.unit != active.interdictor_hull
        || answer.think_seq != active.interdictor_think_seq
        || active
            .bubble
            .ships
            .get(&active.interdictor_ship_id)
            .is_none_or(|ship| ship.status != HullStatus::Operational)
    {
        return;
    }
    let Some(res) = answer.result else {
        return;
    };
    active.interdictor_think_seq = active.interdictor_think_seq.saturating_add(1);
    active.interdictor_memory = res.memory;
    let _ = super::applier::apply_intents(
        &mut active.bubble,
        &mut active.tape,
        &active.interdictor_ship_id,
        super::applier::Seat::PATROL,
        &answer.contacts,
        &res.intents,
        emitted,
    );
}

/// **Collect every think of a bubble on the step it has just taken** (doc 44 unit MW.11):
/// the customs corvette's and the raider's, or the interdictor's, after the host's own
/// rules are settled on that state; then the backup mind of each carrier whose crew has no
/// link. Every one thinks on the same snapshot, and the order of the asks is the order
/// their answers are applied in ([`land_bubble_think`]). `owed.step_ms` is the step the
/// views are told the bubble flies before they think again.
fn collect_bubble_thinks(
    active: &mut ActiveInterdictionBubble,
    host: &ThinkHost,
    store: Option<&TacsimStore>,
    w: &World,
    linkdead_hulls: &mut BTreeMap<ObjId, SpaceLinkdeadState>,
    owed: ThinksOwed,
) -> Vec<Ask> {
    let carrier_picket_entries = active.carrier_picket_entries();
    let mut asks = if let Some(picket) = active.picket.as_mut() {
        super::picket::collect_picket_thinks(
            &mut active.bubble,
            picket,
            &carrier_picket_entries,
            host,
            store,
            owed.step_ms,
        )
    } else {
        collect_interdictor_think(active, host, store, owed.step_ms)
            .into_iter()
            .collect()
    };
    for (chull, cship_id, _, _) in active.all_carrier_hulls() {
        if let Some(state) = linkdead_hulls
            .get_mut(&chull)
            .filter(|state| state.backup_has_helm())
        {
            asks.extend(super::backup::collect_in_bubble(
                w,
                host,
                active,
                chull,
                &cship_id,
                state,
                owed.step_ms,
            ));
        }
    }
    asks
}

/// **A bubble's minds first think on the snapshot it opens with** (doc 44 unit MW.11): the
/// opening is step nought, and what is collected on it lands at the head of the bubble's
/// first step, as every later think lands at the head of the step after its own. Without
/// this nobody in a new bubble would decide anything until its second step.
fn collect_thinks_at_open(ctx: &mut Ctx<'_>, domain: DomainId) {
    let Some(host) = super::thinks::host_of(ctx.w) else {
        return;
    };
    let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() else {
        return;
    };
    // The bubble and the link-loss records leave the book while the store is read.
    let Some(mut active) = book.by_domain.remove(&domain) else {
        return;
    };
    let mut linkdead_hulls = std::mem::take(&mut book.linkdead_hulls);
    let owed = ThinksOwed {
        step: 0,
        step_ms: COMBAT_STEP_WALL_MS,
    };
    let asks = collect_bubble_thinks(
        &mut active,
        &host,
        ctx.w.module_state::<TacsimStore>(),
        ctx.w,
        &mut linkdead_hulls,
        owed,
    );
    let (owner, mark) = active.think_owner(owed);
    active.thinks_owed = host.submit(owner, mark, asks).then_some(owed);
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        book.linkdead_hulls = linkdead_hulls;
        book.by_domain.insert(domain, active);
    }
}

/// **The thinks `active`'s due step owes, answered** (doc 44 unit MW.11, Q-44-28): `None`
/// holds the step, because the batch is still on the pool and this host does not wait.
/// Otherwise the answers to land, in collection order, and the step to take: `due`, or the
/// step as it first fell due if it was held. A bubble that owes thinks and has no batch in
/// flight was read back after a restart: it collects them again from the state it kept,
/// which is the snapshot they were first collected on unless a crew has commanded since.
fn thinks_for_step(
    active: &mut ActiveInterdictionBubble,
    host: &ThinkHost,
    store: Option<&TacsimStore>,
    w: &World,
    linkdead_hulls: &mut BTreeMap<ObjId, SpaceLinkdeadState>,
    due: Due,
) -> Option<(Vec<Answer>, Due)> {
    let Some(owed) = active.thinks_owed else {
        return Some((Vec::new(), due));
    };
    let (owner, mark) = active.think_owner(owed);
    if !host.in_flight(owner, mark) {
        let asks = collect_bubble_thinks(active, host, store, w, linkdead_hulls, owed);
        if !host.submit(owner, mark, asks) {
            active.thinks_owed = None;
            return Some((Vec::new(), due));
        }
    }
    match host.settle(owner, mark, due) {
        Owed::Held => None,
        Owed::Nothing => {
            active.thinks_owed = None;
            Some((Vec::new(), due))
        }
        Owed::Ready { answers, due } => {
            active.thinks_owed = None;
            Some((answers, due))
        }
    }
}

/// **Land one answer at the head of `active`'s step** (doc 44 unit MW.11): to the seat it
/// was collected for. A backup mind's answer is dropped when the seat no longer has that
/// hull (her crew is back).
fn land_bubble_think(
    w: &World,
    active: &mut ActiveInterdictionBubble,
    answer: Answer,
    linkdead_hulls: &mut BTreeMap<ObjId, SpaceLinkdeadState>,
    backup_flown: &mut Vec<(ObjId, super::backup::BubbleBackup)>,
    events: &mut Vec<super::bubble::SpaceCombatEvent>,
    dt_wall_ms: u32,
) {
    match answer.who {
        Thinker::Corvette | Thinker::Raider => {
            if let Some(picket) = active.picket.as_mut() {
                super::picket::deliver_picket_think(
                    &mut active.bubble,
                    &mut active.tape,
                    picket,
                    answer,
                    events,
                );
            }
        }
        Thinker::Interdictor => {
            if active.picket.is_none() {
                land_interdictor_think(active, answer, events);
            }
        }
        Thinker::Backup => {
            let hull = answer.unit;
            if !active.contains_carrier(hull) {
                return;
            }
            let ship_id = active.carrier_ship_id_for(hull).to_owned();
            if let Some(state) = linkdead_hulls
                .get_mut(&hull)
                .filter(|state| state.backup_has_helm())
            {
                let mut flown =
                    super::backup::land_in_bubble(w, active, &ship_id, state, answer, dt_wall_ms);
                // Doc 45 unit AP.9: her own shots are part of the step's fight.
                events.append(&mut flown.events);
                backup_flown.push((hull, flown));
            }
        }
        Thinker::Drone => {}
    }
}

/// **A rig with no world steps the interdictor's mind once**: its think is collected on the
/// bubble as it stands, run where it is submitted, and landed at once. That is the
/// sequence the space tick gives a bubble nobody else commands: what is collected at the
/// end of one step lands at the head of the next, and nothing moves in between.
#[cfg(test)]
fn step_interdictor_picket(
    active: &mut ActiveInterdictionBubble,
    store: Option<&TacsimStore>,
    step_ms: u32,
) -> Vec<super::bubble::SpaceCombatEvent> {
    let host = ThinkHost::inline();
    let mut emitted = Vec::new();
    let asks: Vec<Ask> = collect_interdictor_think(active, &host, store, step_ms)
        .into_iter()
        .collect();
    let owner = Owner::Bubble(active.domain);
    if host.submit(owner, (0, 0), asks)
        && let Owed::Ready { answers, .. } = host.settle(owner, (0, 0), Due::default())
    {
        for answer in answers {
            land_interdictor_think(active, answer, &mut emitted);
        }
    }
    emitted
}

pub(super) fn step_derelict_approach_in_bubble(
    active: &mut ActiveInterdictionBubble,
    dt_wall_ms: u32,
) {
    // Pause derelict approach closing while any ordnance is still in flight in the bubble.
    if !active.bubble.torpedoes.is_empty() || !active.bubble.railgun_slugs.is_empty() {
        return;
    }

    let targets: Vec<(Option<ObjId>, String, PartyId, Option<String>)> =
        if active.carriers.is_empty() {
            if active.approaching_derelict {
                vec![(None, active.carrier_ship_id.clone(), CARRIER_PARTY, None)]
            } else {
                Vec::new()
            }
        } else {
            active
                .carriers
                .values()
                .filter(|c| c.approaching_derelict)
                .map(|c| {
                    let named = c.wreck.approach_ship_id.clone();
                    (Some(c.hull), c.ship_id.clone(), c.party, named)
                })
                .collect()
        };

    let step_ms = i64::from(dt_wall_ms.max(1));
    let mut single_done = false;
    let mut finished_hulls: Vec<ObjId> = Vec::new();

    for (carrier_hull, ship_id, party, named) in targets {
        let has_hostile = active.bubble.ships.iter().any(|(sid, s)| {
            sid != &ship_id
                && s.status == HullStatus::Operational
                && active.bubble.party_relation(s.party, party) == Relation::Hostile
        });
        if has_hostile {
            // Pause derelict approach closing while any operational hostile is in the bubble
            // without teleporting or clobbering manual helm thrust.
            continue;
        }

        let Some(carrier_pos) = active.bubble.ships.get(&ship_id).map(|s| s.pos_m) else {
            if let Some(chull) = carrier_hull {
                finished_hulls.push(chull);
            } else {
                single_done = true;
            }
            continue;
        };

        // The wreck that the pilot named, else the nearest disabled derelict to this carrier.
        let derelict_pos_vel = active
            .bubble
            .ships
            .values()
            .filter(|s| s.id != ship_id && matches!(s.status, HullStatus::DisabledDerelict { .. }))
            .min_by_key(|s| {
                let other = named.as_ref() != Some(&s.id);
                (other, super::picket::distance_3d_m(carrier_pos, s.pos_m))
            })
            .map(|s| (s.pos_m, s.vel_mmps));

        let Some((d_pos, d_vel)) = derelict_pos_vel else {
            if let Some(chull) = carrier_hull {
                finished_hulls.push(chull);
            } else {
                single_done = true;
            }
            continue;
        };

        let Some(carrier) = active.bubble.ships.get_mut(&ship_id) else {
            if let Some(chull) = carrier_hull {
                finished_hulls.push(chull);
            } else {
                single_done = true;
            }
            continue;
        };

        carrier.thrust_mps2 = [0, 0, 0];
        carrier.thrust_mmps2 = [0, 0, 0];

        if carrier.status != HullStatus::Operational
            || carrier.docking_hold
            || carrier.crew_linkdead
            || carrier.propellant_kg == 0
            || carrier.delta_v_mps <= 0
        {
            if let Some(chull) = carrier_hull {
                finished_hulls.push(chull);
            } else {
                single_done = true;
            }
            continue;
        }

        let base_max_mmps2 = if carrier.max_accel_mmps2 > 0 {
            carrier.max_accel_mmps2
        } else {
            carrier.max_accel_mps2.saturating_mul(1_000).max(1)
        };
        let eff_accel_mmps2 = if carrier
            .crits
            .contains(&super::bubble::SubsystemCrit::DriveDegraded)
        {
            (base_max_mmps2 / 2).max(1)
        } else {
            base_max_mmps2
        };

        // Integrate velocity convergence toward the derelict's rendezvous velocity,
        // bounded by effective drive acceleration and available delta-v.
        let target_vel = [d_vel[0].saturating_add(2_000), d_vel[1], d_vel[2]];
        let dv_vec = [
            target_vel[0].saturating_sub(carrier.vel_mmps[0]),
            target_vel[1].saturating_sub(carrier.vel_mmps[1]),
            target_vel[2].saturating_sub(carrier.vel_mmps[2]),
        ];
        let dv_mag_mmps = super::weapons::isqrt_i128(
            i128::from(dv_vec[0]).pow(2)
                + i128::from(dv_vec[1]).pow(2)
                + i128::from(dv_vec[2]).pow(2),
        ) as i64;
        let avail_dv_mmps = carrier.delta_v_mps.saturating_mul(1_000);
        let max_dv_step_mmps =
            ((i128::from(eff_accel_mmps2) * 15 * i128::from(step_ms)) / 1_000).max(500) as i64;
        let dv_applied_mmps = dv_mag_mmps.min(max_dv_step_mmps).min(avail_dv_mmps);
        if dv_applied_mmps > 0 && dv_mag_mmps > 0 {
            if dv_applied_mmps >= dv_mag_mmps {
                carrier.vel_mmps = target_vel;
            } else {
                let num = i128::from(dv_applied_mmps);
                let den = i128::from(dv_mag_mmps);
                carrier.vel_mmps = [
                    carrier.vel_mmps[0]
                        .saturating_add(((i128::from(dv_vec[0]) * num) / den) as i64),
                    carrier.vel_mmps[1]
                        .saturating_add(((i128::from(dv_vec[1]) * num) / den) as i64),
                    carrier.vel_mmps[2]
                        .saturating_add(((i128::from(dv_vec[2]) * num) / den) as i64),
                ];
            }
        }

        // Integrate range closure scaled by drive authority (DriveDegraded halves closure rate).
        let dist_m = super::picket::distance_3d_m(carrier.pos_m, d_pos);
        let step_m = ((i128::from(eff_accel_mmps2) * 6_000 * i128::from(step_ms))
            / (12_902 * 1_000))
            .clamp(500, 12_000) as i64;
        let (new_dist, closing_dv_mmps) = if dist_m <= APPROACH_ARRIVED_M {
            if dist_m > 120 {
                carrier.pos_m = [d_pos[0].saturating_sub(120), d_pos[1], d_pos[2]];
            }
            (super::picket::distance_3d_m(carrier.pos_m, d_pos), 0_i64)
        } else {
            let next_d = (dist_m - step_m).max(120);
            let dx = i128::from(carrier.pos_m[0]) - i128::from(d_pos[0]);
            let dy = i128::from(carrier.pos_m[1]) - i128::from(d_pos[1]);
            let dz = i128::from(carrier.pos_m[2]) - i128::from(d_pos[2]);
            let d = i128::from(dist_m.max(1));
            carrier.pos_m = [
                d_pos[0].saturating_add(((dx * i128::from(next_d)) / d) as i64),
                d_pos[1].saturating_add(((dy * i128::from(next_d)) / d) as i64),
                d_pos[2].saturating_add(((dz * i128::from(next_d)) / d) as i64),
            ];
            (next_d, 1_000_i64)
        };

        // Debit propellant for all velocity-matching and closing delta-v spent this tick.
        let total_dv_mmps = carrier
            .dv_rem_mmps
            .saturating_add(dv_applied_mmps)
            .saturating_add(closing_dv_mmps);
        let dv_spent_mps = (total_dv_mmps / 1_000).max(0);
        carrier.dv_rem_mmps = total_dv_mmps % 1_000;
        if dv_spent_mps > 0 {
            carrier.delta_v_mps = (carrier.delta_v_mps - dv_spent_mps).max(0);
            let law = crate::definitions::logistics::DriveLaw::Flip {
                accel_mg: carrier.rated_accel_mg,
                exhaust_kms: carrier.exhaust_kms.max(1),
                landing_accel_mg: None,
            };
            let dry_kg = u64::from(carrier.dry_mass_t).saturating_mul(1_000);
            let payload_kg = carrier
                .non_prop_payload_kg
                .saturating_add(u64::from(carrier.propellant_kg));
            let dv_u32 = u32::try_from(dv_spent_mps).unwrap_or(1).max(1);
            let fuel_burned =
                crate::port::passage::burn_kg_for_law_dv(&law, dry_kg, payload_kg, dv_u32)
                    .unwrap_or(1)
                    .max(1);
            carrier.propellant_kg = carrier
                .propellant_kg
                .saturating_sub(u32::try_from(fuel_burned).unwrap_or(u32::MAX));
        }

        let rel_speed_after = super::picket::relative_speed_3d_mmps(carrier.vel_mmps, d_vel);
        let arrived = new_dist <= APPROACH_ARRIVED_M
            && rel_speed_after <= super::docking::MAX_DOCKING_INIT_REL_SPEED_MMPS;
        let out_of_fuel = carrier.propellant_kg == 0 || carrier.delta_v_mps <= 0;
        if arrived || out_of_fuel {
            if let Some(chull) = carrier_hull {
                finished_hulls.push(chull);
            } else {
                single_done = true;
            }
        }
    }

    if active.carriers.is_empty() {
        if single_done {
            active.approaching_derelict = false;
        }
    } else {
        for chull in finished_hulls {
            if let Some(entry) = active.carriers.get_mut(&chull) {
                entry.approaching_derelict = false;
            }
        }
        active.approaching_derelict = active.carriers.values().any(|c| c.approaching_derelict);
    }
}

fn promote_due_interdictions(ctx: &mut Ctx<'_>, now: &ClockStamp) {
    let Some(journey_book) = ctx.w.module_state::<JourneyBook>().cloned() else {
        return;
    };
    let (already_open, already_derelict, in_free_flight, cleared_legs) = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .map(|b| {
            let mut open = Vec::new();
            for active in b.by_domain.values() {
                for (ch, _, _, _) in active.all_carrier_hulls() {
                    open.push(ch);
                }
            }
            (
                open,
                b.derelicts.keys().copied().collect::<Vec<ObjId>>(),
                b.free_flights.keys().copied().collect::<Vec<ObjId>>(),
                b.cleared_interdiction_legs.clone(),
            )
        })
        .unwrap_or_default();

    let mut to_promote: Vec<(ObjId, DomainId, u32, i64)> = Vec::new();
    for (&hull, journey) in &journey_book.journeys {
        let cursor = journey.cursor();
        let dep_at = journey.departed().at;
        if already_open.contains(&hull)
            || already_derelict.contains(&hull)
            || in_free_flight.contains(&hull)
            || cleared_legs.contains(&(hull, cursor))
        {
            continue;
        }
        if let Some(domain) = interdicted_domain_for_journey(ctx.w, journey) {
            to_promote.push((hull, domain, cursor, dep_at));
        }
    }

    if to_promote.is_empty() {
        return;
    }
    to_promote.sort_by_key(|(hull, domain, _, _)| {
        (
            !super::picket::should_open_kirkwood_picket(ctx.w, *hull, *domain),
            hull.0,
        )
    });

    for (hull, domain, cursor, dep_at) in to_promote {
        // `SF.R27` (doc 35d §6.1): a domain whose bubble document is quarantined takes no new
        // bubble, so nothing is written over the document staff have yet to read. The carrier
        // flies on.
        if ctx
            .w
            .module_state::<SpaceBubbleBook>()
            .is_some_and(|b| b.quarantined_bubbles.contains(&domain))
        {
            tracing::warn!(
                hull = hull.0,
                domain = domain.0,
                "tacsim: an interdiction was not opened; the domain's bubble document is quarantined"
            );
            continue;
        }
        if !promote_carrier_journey(ctx, hull, domain, now) {
            continue;
        }
        let domain_has_active = ctx
            .w
            .module_state::<SpaceBubbleBook>()
            .is_some_and(|b| b.by_domain.contains_key(&domain));
        if domain_has_active {
            let carrier_ship_id = format!("hull.{}", hull.0);
            let site_id = format!("domain.{}", domain.0);
            let carrier_party = ctx
                .w
                .module_state::<SpaceBubbleBook>()
                .and_then(|b| b.by_domain.get(&domain))
                .map_or(
                    CARRIER_PARTY,
                    ActiveInterdictionBubble::next_available_carrier_party,
                );
            let Some(mut carrier_ship) = build_carrier_ship_state(
                ctx,
                hull,
                &site_id,
                cursor,
                &carrier_ship_id,
                carrier_party,
            ) else {
                release_uninterdicted_carrier(ctx, hull, cursor, now);
                continue;
            };
            let initial_prop_kg = carrier_ship.propellant_kg;
            // Doc 50 cut OP.6 (Q-50-26): inside the operation's window, the carriers already here
            // that fly for the other side are her foes, and she theirs.
            let foes: Vec<ObjId> = ctx
                .w
                .module_state::<SpaceBubbleBook>()
                .and_then(|b| b.by_domain.get(&domain))
                .map(|active| active.carriers.keys().copied().collect::<Vec<_>>())
                .unwrap_or_default()
                .into_iter()
                .filter(|existing| super::op_sides::foes(ctx.w, hull, *existing))
                .collect();
            let mut is_kirkwood_picket = false;
            if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>()
                && let Some(active) = book.by_domain.get_mut(&domain)
            {
                let offset_idx = i64::try_from(active.carriers.len().max(1)).unwrap_or(1);
                carrier_ship.pos_m = [0, 200 * offset_idx, 0];
                is_kirkwood_picket = active.picket.is_some();
                active.relate_joining_carrier(hull, carrier_party, &foes);
                if let Some(ref mut picket) = active.picket {
                    active.bubble.set_party_relation(
                        carrier_party,
                        super::picket::BELT_RAIDER_PARTY,
                        Some(Mark::Hostile),
                    );
                    active.bubble.set_party_relation(
                        carrier_party,
                        super::picket::CUSTOMS_CORVETTE_PARTY,
                        None,
                    );
                    picket
                        .carrier_inspection_status
                        .insert(hull, super::picket::PicketInspectionStatus::AwaitingHeaveTo);
                } else {
                    active.bubble.set_party_relation(
                        carrier_party,
                        INTERDICTOR_PARTY,
                        Some(Mark::Hostile),
                    );
                }
                active.carriers.insert(
                    hull,
                    BubbleCarrierEntry {
                        hull,
                        ship_id: carrier_ship_id.clone(),
                        party: carrier_party,
                        leg_cursor: cursor,
                        departed_at_ic_s: dep_at,
                        last_synced_propellant_kg: initial_prop_kg,
                        approaching_derelict: false,
                        holding_for_salvage: false,
                        holding_for_salvage_until_wall_s: None,
                        op_foes: foes.iter().map(|f| f.0).collect(),
                        apart_since_wall_s: None,
                        broken_off: false,
                        guidance: FreeFlightGuidanceMode::Manual,
                        wreck: crate::space::wreck_wait::WreckStay::default(),
                    },
                );
                active.ship_hulls.insert(carrier_ship_id, hull);
                active.bubble.insert_ship(carrier_ship);
                super::combat_rows::join(active, hull, now.at);
            }
            let line = "[SPACE] Interdiction contact detected at waypoint boundary; joined active domain space bubble on 1:1 wall clock.";
            crate::port::voyage::narrate_hull(ctx, hull, line);
            super::commands::push_space_panels(ctx, hull);
            if is_kirkwood_picket {
                let _ = super::picket::emit_light_lagged_picket_hail(
                    ctx,
                    hull,
                    super::picket::CORVETTE_STANDOFF_M,
                );
            }
            continue;
        }

        let Some(active) = build_interdiction_bubble(ctx, hull, domain, cursor, dep_at, now.at)
        else {
            release_uninterdicted_carrier(ctx, hull, cursor, now);
            continue;
        };
        let is_kirkwood_picket = active.picket.is_some();
        if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
            book.by_domain.insert(domain, active);
        }
        collect_thinks_at_open(ctx, domain);
        let line = "[SPACE] Interdiction contact detected at waypoint boundary; local space bubble opened on 1:1 wall clock.";
        crate::port::voyage::narrate_hull(ctx, hull, line);
        super::commands::push_space_panels(ctx, hull);
        if is_kirkwood_picket {
            let _ = super::picket::emit_light_lagged_picket_hail(
                ctx,
                hull,
                super::picket::CORVETTE_STANDOFF_M,
            );
        }
    }
}

fn interdicted_domain_for_journey(w: &World, journey: &CarrierJourney) -> Option<DomainId> {
    if let JourneyState::Promoted { domain } = *journey.state() {
        return Some(domain);
    }
    let cursor = journey.cursor();
    let leg_count = u32::try_from(journey.route().legs().len()).ok()?;
    if cursor == 0 || cursor >= leg_count {
        return None;
    }
    let crossed_leg = journey
        .route()
        .legs()
        .get(usize::try_from(cursor.saturating_sub(1)).ok()?)?;
    if !crossed_leg.is_interdicted() {
        return None;
    }
    let waypoint = crossed_leg.to();
    let domain = w
        .module_state::<SpatialState>()
        .and_then(|s| s.domain_of_host(waypoint))
        .map(|rec| rec.id)?;
    let active_interception = w
        .module_state::<ActivationBook>()
        .and_then(|ab| ab.activations.get(&domain))
        .is_some_and(|act| {
            !act.is_queued() && matches!(act.trigger(), PromotionTrigger::Interception)
        });
    active_interception.then_some(domain)
}

/// Roll back a failed space check-out cleanly so `hull` never leaks an orphaned `DeployedMark`
/// (HIGH-47).
fn rollback_space_checkout(ctx: &mut Ctx<'_>, hull: ObjId) {
    let _ = mush_tactics::custody::check_in(ctx, hull, None);
    let _ = mush_sim::deployed::clear(ctx.w, hull);
}

/// Let a carrier whose bubble could not be built fly on (`SF.R28`, doc 35d §6.3): her journey,
/// promoted for the bubble, is resumed and the leg marked cleared, so she is neither left parked
/// in `Promoted` nor promoted again on the next tick. Any orphaned check-out from a failed build
/// is cleanly rolled back (HIGH-47).
fn release_uninterdicted_carrier(ctx: &mut Ctx<'_>, hull: ObjId, cursor: u32, now: &ClockStamp) {
    let in_active_bubble = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .is_some_and(|b| b.active_for_hull(hull).is_some());
    if !in_active_bubble
        && (mush_tactics::custody::marker_of(ctx.w, hull).is_some()
            || mush_sim::deployed::is_deployed(ctx.w, hull))
    {
        rollback_space_checkout(ctx, hull);
    }
    let _ = resume_carrier_journey(ctx, hull, now);
    let cursor_now = ctx
        .w
        .module_state::<JourneyBook>()
        .and_then(|jb| jb.get(hull))
        .map_or(cursor, CarrierJourney::cursor);
    if let Some(book) = ctx.w.module_state_mut::<SpaceBubbleBook>() {
        book.cleared_interdiction_legs.insert((hull, cursor));
        book.cleared_interdiction_legs.insert((hull, cursor_now));
    }
}

/// The doctrines of the NPC actors one bubble needs (doc 44 unit MW.10), resolved before
/// anything of the bubble is built.
enum CastOf {
    /// A customs picket: the corvette's and the raider's.
    Picket(
        crate::minds::content::cast::CastDoctrine,
        crate::minds::content::cast::CastDoctrine,
    ),
    /// A waypoint interdiction: the interdictor's.
    Interdictor(crate::minds::content::cast::CastDoctrine),
}

fn build_interdiction_bubble(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    domain: DomainId,
    leg_cursor: u32,
    departed_at_ic_s: i64,
    ic_now_s: i64,
) -> Option<ActiveInterdictionBubble> {
    let carrier_ship_id = format!("hull.{}", hull.0);
    let site_id = format!("domain.{}", domain.0);

    let open_kirkwood = super::picket::should_open_kirkwood_picket(ctx.w, hull, domain);
    // Doc 44 unit MW.10: the doctrines of the actors this bubble needs are resolved from the
    // store first, before the carrier is checked out and before a hull is made. If one is not
    // held nothing has been touched: no bubble opens and the caller lets the carrier fly on.
    let cast_of = {
        use crate::minds::content::cast::CastActor;
        if open_kirkwood {
            CastOf::Picket(
                super::picket::cast_doctrine_in_world(ctx, CastActor::Corvette)?,
                super::picket::cast_doctrine_in_world(ctx, CastActor::Raider)?,
            )
        } else {
            CastOf::Interdictor(super::picket::cast_doctrine_in_world(
                ctx,
                CastActor::Interdictor,
            )?)
        }
    };
    let mut carrier_ship = build_carrier_ship_state(
        ctx,
        hull,
        &site_id,
        leg_cursor,
        &carrier_ship_id,
        CARRIER_PARTY,
    )?;
    if !open_kirkwood {
        // Flip-and-burn braking attitude as the carrier decelerates into the waypoint (`D-35-1`).
        carrier_ship.attitude_deg = (180, 0, 0);
    }

    let bubble_id = format!("bubble.interdiction.{}.{}", domain.0, leg_cursor);
    let mut bubble = LocalSpaceBubble::new(
        bubble_id,
        site_id.clone(),
        if open_kirkwood {
            "Kirkwood Customs Picket Bubble"
        } else {
            "Waypoint Interdiction Bubble"
        },
        ic_now_s,
    );
    bubble.insert_ship(carrier_ship);

    let mut ship_hulls = BTreeMap::new();
    ship_hulls.insert(carrier_ship_id.clone(), hull);

    let (interdictor_hull, interdictor_ship_id, mut picket, interdictor_seal) = match cast_of {
        CastOf::Picket(corvette_doctrine, raider_doctrine) => {
            let Some(picket_state) = super::picket::spawn_kirkwood_picket_ships_in_world(
                ctx,
                &mut bubble,
                domain,
                leg_cursor,
                &corvette_doctrine,
                &raider_doctrine,
            ) else {
                // HIGH-47: roll back carrier checkout if picket ship creation fails.
                rollback_space_checkout(ctx, hull);
                return None;
            };
            ship_hulls.insert(
                picket_state.corvette_ship_id.clone(),
                picket_state.corvette_hull,
            );
            ship_hulls.insert(
                picket_state.raider_ship_id.clone(),
                picket_state.raider_hull,
            );
            let raider_hull = picket_state.raider_hull;
            let raider_ship_id = picket_state.raider_ship_id.clone();
            (raider_hull, raider_ship_id, Some(picket_state), None)
        }
        CastOf::Interdictor(doctrine) => {
            let Some(cast) = super::picket::picket_cast_book() else {
                rollback_space_checkout(ctx, hull);
                return None;
            };
            let interdictor_ship_id = format!("picket.{}.{}", domain.0, leg_cursor);
            let Some(interdictor_commander) = reuse_or_create_npc_commander(
                ctx,
                &cast.interdictor.commander,
                cast.interdictor.organization.as_deref(),
            ) else {
                rollback_space_checkout(ctx, hull);
                return None;
            };
            let Some(interdictor_hull) =
                reuse_or_create_npc_hull(ctx, &cast.interdictor.hull_name, interdictor_commander)
            else {
                rollback_space_checkout(ctx, hull);
                return None;
            };
            if super::custody::create_stock_space_unit_in_world(
                ctx,
                interdictor_hull,
                &cast.interdictor.unit,
            )
            .is_err()
            {
                rollback_space_checkout(ctx, hull);
                return None;
            }
            super::custody::ensure_space_hull_titled(ctx, interdictor_hull, interdictor_commander);
            let interdictor_seal = super::picket::seal_space_unit_in_world(
                ctx,
                interdictor_hull,
                crate::arena::mind::SortieId::ic(interdictor_hull, ic_now_s.max(1)),
                doctrine.name.as_str(),
                doctrine.digest,
            );
            let Ok(mut interdictor_ship) = check_out_space_unit(
                ctx,
                interdictor_hull,
                &site_id,
                leg_cursor,
                &interdictor_ship_id,
                &cast.interdictor.hull_name,
                INTERDICTOR_PARTY,
                cast.interdictor.pos_m,
                cast.interdictor.vel_mmps,
            ) else {
                rollback_space_checkout(ctx, hull);
                return None;
            };
            super::custody::apply_space_unit_overlay(
                &mut interdictor_ship,
                &super::custody::space_unit_overlay_for_id(&cast.interdictor.overlay),
            );
            interdictor_ship.attitude_deg = (0, 0, 0);
            interdictor_ship.emcon = super::bubble::EmconPosture::Ghost;
            interdictor_ship.heat_permille = 0;
            interdictor_ship.thrust_mps2 = [0, 0, 0];
            bubble.set_party_relation(CARRIER_PARTY, INTERDICTOR_PARTY, Some(Mark::Hostile));
            bubble.insert_ship(interdictor_ship);
            ship_hulls.insert(interdictor_ship_id.clone(), interdictor_hull);
            (
                interdictor_hull,
                interdictor_ship_id,
                None,
                interdictor_seal,
            )
        }
    };
    if let Some(ref mut p) = picket {
        p.carrier_inspection_status
            .insert(hull, super::picket::PicketInspectionStatus::AwaitingHeaveTo);
    }

    let initial_prop_kg = bubble
        .ships
        .get(&carrier_ship_id)
        .map_or(0, |s| s.propellant_kg);
    let initial_snapshot = bubble.snapshot();
    let tape = BubbleInputTape::new(&bubble);

    let mut carriers = BTreeMap::new();
    carriers.insert(
        hull,
        BubbleCarrierEntry {
            hull,
            ship_id: carrier_ship_id.clone(),
            party: CARRIER_PARTY,
            leg_cursor,
            departed_at_ic_s,
            last_synced_propellant_kg: initial_prop_kg,
            approaching_derelict: false,
            holding_for_salvage: false,
            holding_for_salvage_until_wall_s: None,
            op_foes: Vec::new(),
            apart_since_wall_s: None,
            broken_off: false,
            guidance: FreeFlightGuidanceMode::Manual,
            wreck: crate::space::wreck_wait::WreckStay::default(),
        },
    );

    Some(ActiveInterdictionBubble {
        hull,
        interdictor_hull,
        domain,
        carrier_ship_id,
        interdictor_ship_id,
        leg_cursor,
        opened_ic_s: ic_now_s,
        steps: 0,
        cleared: false,
        bubble,
        tape,
        snapshots: vec![initial_snapshot],
        picket,
        approaching_derelict: false,
        holding_for_salvage: false,
        last_stepped_wall_s: ctx.w.now(),
        last_synced_propellant_kg: initial_prop_kg,
        carriers,
        ship_hulls,
        interdictor_memory: Vec::new(),
        interdictor_think_seq: 0,
        interdictor_seal,
        interdictor_contacts: super::view::ContactBook::default(),
        stood_down: std::collections::BTreeSet::new(),
        combat: BTreeMap::new(),
        thinks_owed: None,
    })
}

fn build_carrier_ship_state(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    site_id: &str,
    leg_cursor: u32,
    carrier_ship_id: &str,
    party: PartyId,
) -> Option<SpaceShipState> {
    let callsign = crate::port::coop::name_of(ctx.w, hull);
    let mut ship = if mush_tactics::module::unit_of(ctx.w, hull).is_some() {
        if let Ok(ship) = check_out_space_unit(
            ctx,
            hull,
            site_id,
            leg_cursor,
            carrier_ship_id,
            &callsign,
            party,
            [0, 0, 0],
            [25_000, 0, 0],
        ) {
            Some(ship)
        } else {
            // `SF.R28` (doc 35d §6.3): a unit that will not check out is deployed somewhere
            // else. She gets no bubble; a copy flown without custody could take damage that is
            // never written back. The caller lets the carrier fly on.
            tracing::warn!(
                hull = hull.0,
                site = site_id,
                "tacsim: a carrier's unit would not check out into the bubble; no bubble opened for her"
            );
            None
        }
    } else {
        let (unit, _) = instantiate_stock_space_unit(hull, "tacsim.unit.dray").ok()?;
        space_ship_from_tactical_unit(
            &unit,
            carrier_ship_id,
            callsign,
            party,
            [0, 0, 0],
            [25_000, 0, 0],
        )
        .ok()
    }?;

    // Hydrate `propellant_kg`, `max_accel_mps2`, `delta_v_mps`, and `return_reserve_dv_mps`
    // from the hull's live `stow.propellant` pool and `HullPropellantLedger` (`SF.R11`, `D-35-6`).
    if let Some(view) = crate::port::ship::hull_view(ctx.w, hull) {
        let souls = view
            .airlock()
            .map_or(1, |a| crate::port::voyage::occupants(ctx.w, a).max(1));
        if let Ok(basis) = crate::port::voyage::basis(ctx, &view, souls) {
            let live_kg = ctx
                .w
                .module_state::<SpaceBubbleBook>()
                .and_then(|b| b.propellant_ledger(hull))
                .map_or_else(
                    || basis.tank.saturating_mul(1_000),
                    |l| l.effective_live_kg(basis.tank),
                );
            // `SF.R28` (doc 35d §2, §6.3): a derelict on the tow line is mass the drive pushes.
            let non_prop_payload = basis
                .payload
                .saturating_sub(basis.tank.saturating_mul(1_000))
                .saturating_add(super::commands::towed_mass_kg(ctx.w, hull));
            let effective_payload = non_prop_payload.saturating_add(live_kg);
            ship.non_prop_payload_kg = non_prop_payload;
            ship.propellant_kg =
                u32::try_from(live_kg.min(u64::from(u32::MAX))).unwrap_or(u32::MAX);
            ship.recompute_drive_kinematics();
            if let Some(accel) = crate::port::passage::flip_accel_mps2(
                &basis.spec.drive,
                basis.spec.dry_kg,
                effective_payload,
            ) {
                ship.max_accel_mmps2 = ((accel * 1_000.0).round() as i64).max(1);
                // `SF.R28` (doc 35d §6.4): `slow_pct` is the surviving share. This line read it
                // as the share lost, so a hull at Slow 75 entered her next bubble at 25 %.
                ship.max_accel_mmps2 =
                    SpaceShipState::slowed_accel_mmps2(ship.max_accel_mmps2, ship.slow_pct);
                ship.max_accel_mps2 = ship
                    .max_accel_mmps2
                    .saturating_add(999)
                    .div_euclid(1_000)
                    .max(1);
            }
            ship.delta_v_mps = i64::from(
                crate::port::passage::remaining_dv_mps_for_propellant(
                    &basis.spec.drive,
                    basis.spec.dry_kg,
                    effective_payload,
                    live_kg,
                )
                .unwrap_or(0),
            );
            if let Some(reserve_dv) = super::commands::compute_carrier_bubble_return_reserve_dv(
                ctx.w,
                hull,
                &basis,
                live_kg,
                ctx.w.world_ic_now().at,
            ) {
                ship.return_reserve_dv_mps = i64::from(reserve_dv);
            }
        }
    }
    let is_linkdead = ctx
        .w
        .module_state::<SpaceBubbleBook>()
        .is_some_and(|b| b.linkdead_hulls.contains_key(&hull))
        || (!super::commands::helm_crew_aboard(ctx.w, hull).is_empty()
            && !any_other_live_crew_aboard(ctx.w, hull, ObjId(0)));
    if is_linkdead {
        ship.crew_linkdead = true;
        ship.thrust_mps2 = [0, 0, 0];
        ship.thrust_mmps2 = [0, 0, 0];
        ship.pdc_auto = true;
    }
    Some(ship)
}

/// Resolve an existing NPC commander by `name` (owned by `GOD`) or create one, optionally
/// registering `faction` in `mush-faction` (`SF.R20`).
pub(crate) fn reuse_or_create_npc_commander(
    ctx: &mut Ctx<'_>,
    name: &str,
    faction: Option<&str>,
) -> Option<ObjId> {
    if let Some(existing) = ctx
        .w
        .iter()
        .find(|o| {
            o.kind == mush_core::ObjKind::Npc
                && !o.flags.contains(mush_core::Flags::GOING)
                && o.owner == mush_core::GOD
                && o.name.as_str() == name
        })
        .map(|o| o.id)
    {
        return Some(existing);
    }
    let npc = ctx
        .w
        .create(mush_core::ObjKind::Npc, name, mush_core::GOD, None)
        .ok()?;
    if let Some(org) = faction
        && ctx.w.module_state::<mush_faction::FactionState>().is_some()
    {
        let _ = mush_faction::register_content_faction(ctx, org, npc);
    }
    Some(npc)
}

/// Whether an existing `Thing` is truly idle and eligible to be reused as a fresh NPC hull
/// without clobbering any player/org title, berth, tactical unit record, or salvage state
/// (HIGH-47).
fn npc_hull_reusable(w: &World, hull: ObjId, name: &str, owner: ObjId) -> bool {
    let Some(o) = w.get(hull) else {
        return false;
    };
    if o.kind != mush_core::ObjKind::Thing
        || o.flags.contains(mush_core::Flags::GOING)
        || o.owner != owner
        || o.name.as_str() != name
        || mush_tactics::custody::marker_of(w, hull).is_some()
        || mush_sim::deployed::is_deployed(w, hull)
    {
        return false;
    }
    // `create_stock_space_unit_in_world` calls `create_unit`, which refuses any object already
    // bound in `UnitStore` (`units`, `deployed`, or `records`).
    let unit_claimed = w
        .module_state::<mush_tactics::UnitStore>()
        .is_some_and(|store| {
            store.units.contains_key(&hull)
                || store.deployed.contains_key(&hull)
                || store
                    .records
                    .iter()
                    .any(|r| r.key_object == Some(hull) || r.object == Some(hull))
        });
    if unit_claimed {
        return false;
    }
    // Never reuse a hull titled to another owner (e.g. salvaged by a player/org) or encumbered.
    if let Some(asset) = w
        .module_state::<mush_economy::EconomyStore>()
        .and_then(|econ| econ.snapshot().asset(hull))
        && (asset.title_owner != mush_org::PrincipalId::Object(owner)
            || !asset.encumbrances.is_empty()
            || asset.scope.is_some())
    {
        return false;
    }
    // Never reuse a hull berthed at a port, in a journey, owned, or crewed.
    if !matches!(
        crate::port::ship::berth_of(w, hull),
        crate::port::ship::Berth::Elsewhere
    ) || w
        .module_state::<JourneyBook>()
        .is_some_and(|jb| jb.journeys.contains_key(&hull))
        || crate::port::owned::owned(w, hull).is_some()
        || crate::port::coop::helm_holder(w, hull).is_some()
        || crate::field::crew::seated_in(w, hull).is_some()
    {
        return false;
    }
    let in_space_book = w.module_state::<SpaceBubbleBook>().is_some_and(|b| {
        b.by_domain.values().any(|a| {
            a.interdictor_hull == hull
                || a.picket
                    .as_ref()
                    .is_some_and(|p| p.corvette_hull == hull || p.raider_hull == hull)
                || a.ship_hulls.values().any(|&h| h == hull)
                || a.carriers.contains_key(&hull)
        }) || b.clamped_derelicts.values().any(|&dh| dh == hull)
            || b.active_tows.values().any(|t| t.derelict_hull == hull)
            || b.space_custody.contains_key(&hull)
            || b.derelict_pins.contains_key(&hull)
            || b.derelicts.contains_key(&hull)
            || b.free_flights.contains_key(&hull)
            || b.cluster_sessions.contains_key(&hull)
            || b.docking_sessions.contains_key(&hull)
    });
    !in_space_book
}

/// Reuse an idle NPC space hull (`ObjKind::Thing` owned by `owner` with `name`) or create a fresh
/// one (`SF.R20`, `35b` §5 #11; HIGH-47). Checks title, berth, salvage/derelict records, and
/// `UnitStore` eligibility strictly BEFORE returning or touching any book state.
pub(crate) fn reuse_or_create_npc_hull(
    ctx: &mut Ctx<'_>,
    name: &str,
    owner: ObjId,
) -> Option<ObjId> {
    let existing = ctx
        .w
        .iter()
        .find(|o| npc_hull_reusable(ctx.w, o.id, name, owner))
        .map(|o| o.id);
    if let Some(hull) = existing {
        return Some(hull);
    }
    ctx.w
        .create(mush_core::ObjKind::Thing, name, owner, None)
        .ok()
}

/// Destroy an unclaimed NPC picket/raider hull (`Thing` + `TacticalUnit` + `EconomyStore` asset)
/// when its bubble closes without a clamp, tow, or salvage claim (`SF.R20`, `35b` §5 #11; HIGH-47).
pub(crate) fn destroy_unclaimed_npc_hull(ctx: &mut Ctx<'_>, npc_hull: ObjId) {
    let Some(owner_id) = ctx.w.get(npc_hull).and_then(|o| {
        (o.kind == mush_core::ObjKind::Thing
            && !o.flags.contains(mush_core::Flags::GOING)
            && ctx
                .w
                .get(o.owner)
                .is_some_and(|owner| owner.kind == mush_core::ObjKind::Npc))
        .then_some(o.owner)
    }) else {
        return;
    };
    if let Some(asset) = ctx
        .w
        .module_state::<mush_economy::EconomyStore>()
        .and_then(|econ| econ.snapshot().asset(npc_hull))
        && (asset.title_owner != mush_org::PrincipalId::Object(owner_id)
            || !asset.encumbrances.is_empty()
            || asset.scope.is_some())
    {
        return;
    }
    if !matches!(
        crate::port::ship::berth_of(ctx.w, npc_hull),
        crate::port::ship::Berth::Elsewhere
    ) || crate::port::owned::owned(ctx.w, npc_hull).is_some()
    {
        return;
    }
    let retained = ctx.w.module_state::<SpaceBubbleBook>().is_some_and(|b| {
        b.by_domain.values().any(|a| {
            a.interdictor_hull == npc_hull
                || a.picket
                    .as_ref()
                    .is_some_and(|p| p.corvette_hull == npc_hull || p.raider_hull == npc_hull)
                || a.ship_hulls.values().any(|&h| h == npc_hull)
                || a.carriers.contains_key(&npc_hull)
        }) || b.clamped_derelicts.values().any(|&dh| dh == npc_hull)
            || b.active_tows.values().any(|t| t.derelict_hull == npc_hull)
            || b.space_custody.contains_key(&npc_hull)
            || b.derelict_pins.contains_key(&npc_hull)
            || b.derelicts
                .get(&npc_hull)
                .is_some_and(|d| d.salvage_title_status.is_some())
    });
    if retained {
        return;
    }
    let _ = mush_tactics::custody::check_in(ctx, npc_hull, None);
    let _ = mush_sim::deployed::clear(ctx.w, npc_hull);
    if ctx.w.destroy(npc_hull).is_ok() {
        ctx.emit_world_event(&mush_core::WorldEvent::ObjDestroyed { obj: npc_hull });
    }
}

/// Doc 44 unit MW.11: the same encounter whatever the workers' timing, and a held step.
#[cfg(test)]
#[path = "tick_thinks_tests.rs"]
mod thinks_tests;

/// Doc 44 unit MW.9: the interdictor on the one applier, and its stand-down hull by hull.
#[cfg(test)]
pub(super) mod interdictor_tests {
    use super::*;
    use crate::space::view::Stop;

    pub(in crate::space) const INTERDICTOR: &str = "interdictor.5.1";
    const ESCORT: ObjId = ObjId(20);
    const RUNNER: ObjId = ObjId(21);

    fn carrier_entry(hull: ObjId, party: PartyId) -> BubbleCarrierEntry {
        BubbleCarrierEntry {
            hull,
            ship_id: format!("hull.{}", hull.0),
            party,
            leg_cursor: 1,
            departed_at_ic_s: 1_000,
            last_synced_propellant_kg: 0,
            approaching_derelict: false,
            holding_for_salvage: false,
            holding_for_salvage_until_wall_s: None,
            op_foes: Vec::new(),
            apart_since_wall_s: None,
            broken_off: false,
            guidance: FreeFlightGuidanceMode::Manual,
            wreck: crate::space::wreck_wait::WreckStay::default(),
        }
    }

    /// An interdiction bubble with no customs picket: the interdictor, lurking dark at rest,
    /// and `carriers` as `(hull, party, position, velocity)`, each hostile to it both ways and
    /// friends of one another.
    pub(in crate::space) fn interdiction(
        carriers: &[(ObjId, PartyId, [i64; 3], [i64; 3])],
    ) -> ActiveInterdictionBubble {
        let mut bubble = LocalSpaceBubble::new("bubble.test.int", "domain.5", "Test", 1_000);
        let mut interdictor = SpaceShipState::new_corvette(
            INTERDICTOR,
            "Interdictor Picket",
            INTERDICTOR_PARTY,
            [0, 0, 0],
            [0, 0, 0],
        );
        super::super::custody::apply_space_unit_overlay(
            &mut interdictor,
            &super::super::custody::space_unit_overlay_for_id("tacsim.unit.corvette_interdictor"),
        );
        interdictor.emcon = EmconPosture::Ghost;
        bubble.insert_ship(interdictor);
        let mut entries = BTreeMap::new();
        for (hull, party, pos, vel) in carriers {
            let entry = carrier_entry(*hull, *party);
            bubble.insert_ship(SpaceShipState::new_dray(
                &entry.ship_id,
                "Carrier",
                *party,
                *pos,
                *vel,
            ));
            bubble.set_party_relation(*party, INTERDICTOR_PARTY, Some(Mark::Hostile));
            for other in entries.values().map(|e: &BubbleCarrierEntry| e.party) {
                bubble.set_party_relation(*party, other, Some(Mark::Friendly));
            }
            entries.insert(*hull, entry);
        }
        let tape = BubbleInputTape::new(&bubble);
        let first = carriers.first().map_or(ObjId(0), |c| c.0);
        ActiveInterdictionBubble {
            hull: first,
            interdictor_hull: ObjId(900),
            domain: DomainId(5),
            carrier_ship_id: format!("hull.{}", first.0),
            interdictor_ship_id: INTERDICTOR.to_owned(),
            leg_cursor: 1,
            opened_ic_s: 1_000,
            steps: 0,
            cleared: false,
            snapshots: vec![bubble.snapshot()],
            bubble,
            tape,
            picket: None,
            approaching_derelict: false,
            holding_for_salvage: false,
            last_stepped_wall_s: 0,
            last_synced_propellant_kg: 0,
            carriers: entries,
            ship_hulls: BTreeMap::new(),
            interdictor_memory: Vec::new(),
            interdictor_think_seq: 0,
            // As a bubble opened by a world: sealed with what the cast names.
            interdictor_seal: super::super::picket::pack_cast_seal(
                crate::minds::content::cast::CastActor::Interdictor,
                ObjId(900),
            ),
            interdictor_contacts: super::super::view::ContactBook::default(),
            stood_down: std::collections::BTreeSet::new(),
            combat: BTreeMap::new(),
            thinks_owed: None,
        }
    }

    fn interdictor_of(active: &ActiveInterdictionBubble) -> &SpaceShipState {
        active
            .bubble
            .ships
            .get(INTERDICTOR)
            .expect("the interdictor")
    }

    /// Two carriers, `ESCORT` and `RUNNER`, joined as operation foes (doc 50 cut OP.6), the
    /// interdictor no longer hostile to either; `RUNNER` at `runner_at`.
    fn foes_at(runner_at: [i64; 3]) -> ActiveInterdictionBubble {
        let runner_party = admitted_party(3);
        let mut active = interdiction(&[(ESCORT, CARRIER_PARTY, [0, 0, 0], [0, 0, 0])]);
        for party in [CARRIER_PARTY, runner_party] {
            active
                .bubble
                .set_party_relation(party, INTERDICTOR_PARTY, None);
            active
                .bubble
                .set_party_relation(INTERDICTOR_PARTY, party, None);
        }
        let entry = carrier_entry(RUNNER, runner_party);
        active.bubble.insert_ship(SpaceShipState::new_dray(
            &entry.ship_id,
            "Runner",
            runner_party,
            runner_at,
            [0, 0, 0],
        ));
        active.relate_joining_carrier(RUNNER, runner_party, &[ESCORT]);
        let mut entry = entry;
        entry.op_foes = vec![ESCORT.0];
        active.carriers.insert(RUNNER, entry);
        active
    }

    /// **Doc 50b (Q-50-26): the operation's foes are reconciled each step.** The window closing
    /// turns two foes friendly again and frees them; the window opening on carriers already here
    /// makes them foes; an NPC's hostility is left as it stood.
    #[test]
    fn op50b_operation_foes_are_reconciled_each_step() {
        let mut active = foes_at([0, 1_000, 0]);
        let runner_party = active.carrier_party_for(RUNNER);
        active
            .bubble
            .set_party_relation(INTERDICTOR_PARTY, CARRIER_PARTY, Some(Mark::Hostile));
        // The window closes: no pair qualifies.
        active.reconcile_op_foes(&std::collections::BTreeSet::new());
        for (a, b) in [(CARRIER_PARTY, runner_party), (runner_party, CARRIER_PARTY)] {
            assert_eq!(active.bubble.party_relation(a, b), Relation::Friend);
        }
        assert!(active.carriers[&ESCORT].op_foes.is_empty());
        assert!(active.carriers[&RUNNER].op_foes.is_empty());
        assert_eq!(
            active
                .bubble
                .party_relation(INTERDICTOR_PARTY, CARRIER_PARTY),
            Relation::Hostile,
            "an NPC's hostility stands"
        );
        // The window opens on carriers already sharing the bubble.
        let want: std::collections::BTreeSet<(ObjId, ObjId)> = [(ESCORT, RUNNER)].into();
        active.reconcile_op_foes(&want);
        for (a, b) in [(CARRIER_PARTY, runner_party), (runner_party, CARRIER_PARTY)] {
            assert_eq!(active.bubble.party_relation(a, b), Relation::Hostile);
        }
        assert_eq!(active.carriers[&ESCORT].op_foes, vec![RUNNER.0]);
        assert_eq!(active.carriers[&RUNNER].op_foes, vec![ESCORT.0]);
        // Reconciling again changes nothing.
        active.reconcile_op_foes(&want);
        assert_eq!(active.carriers[&ESCORT].op_foes, vec![RUNNER.0]);
    }

    /// **Doc 50 cut OP.6 (Q-50-26): a carrier joining her foes is hostile to them both ways**,
    /// and to a carrier who is no foe she is friendly.
    #[test]
    fn op6_a_carrier_joining_her_operation_foes_is_hostile_to_them_both_ways() {
        let active = foes_at([0, 1_000, 0]);
        let runner_party = active.carrier_party_for(RUNNER);
        assert_eq!(
            active.bubble.party_relation(CARRIER_PARTY, runner_party),
            Relation::Hostile
        );
        assert_eq!(
            active.bubble.party_relation(runner_party, CARRIER_PARTY),
            Relation::Hostile
        );
        assert_eq!(
            active.carriers[&ESCORT].op_foes,
            vec![RUNNER.0],
            "the one already here names her among its foes"
        );
        assert!(
            !active.is_carrier_clear_to_resume(ESCORT),
            "foes hold each other"
        );
        assert!(!active.is_carrier_clear_to_resume(RUNNER));

        let mut friends = interdiction(&[(ESCORT, CARRIER_PARTY, [0, 0, 0], [0, 0, 0])]);
        friends.relate_joining_carrier(RUNNER, admitted_party(3), &[]);
        assert_eq!(
            friends
                .bubble
                .party_relation(admitted_party(3), CARRIER_PARTY),
            Relation::Friend,
            "outside the operation every carrier is friendly to every other"
        );
    }

    /// **Doc 50 cut OP.6 (Q-50-62): holding apart from every foe for the time breaks off**; coming
    /// back inside starts the time again, and a carrier that broke off resumes.
    #[test]
    fn op6_holding_apart_from_every_foe_for_the_time_breaks_off() {
        let mut active = foes_at([0, 1_000, 0]);
        active.track_break_off(100);
        assert_eq!(
            active.carriers[&RUNNER].apart_since_wall_s, None,
            "inside the reach"
        );
        // She holds outside the reach…
        if let Some(ship) = active
            .bubble
            .ships
            .get_mut(&carrier_entry(RUNNER, CARRIER_PARTY).ship_id)
        {
            ship.pos_m = [0, BREAK_OFF_M + 1, 0];
        }
        active.track_break_off(200);
        assert_eq!(active.carriers[&RUNNER].apart_since_wall_s, Some(200));
        active.track_break_off(200 + BREAK_OFF_WALL_S - 1);
        assert!(
            !active.carriers[&RUNNER].broken_off,
            "not yet held long enough"
        );
        // …comes back inside, which starts the time again…
        if let Some(ship) = active
            .bubble
            .ships
            .get_mut(&carrier_entry(RUNNER, CARRIER_PARTY).ship_id)
        {
            ship.pos_m = [0, 1_000, 0];
        }
        active.track_break_off(300);
        assert_eq!(active.carriers[&RUNNER].apart_since_wall_s, None);
        // …and holds outside it for the whole time: she breaks off, and so does her foe.
        if let Some(ship) = active
            .bubble
            .ships
            .get_mut(&carrier_entry(RUNNER, CARRIER_PARTY).ship_id)
        {
            ship.pos_m = [0, BREAK_OFF_M + 1, 0];
        }
        active.track_break_off(400);
        active.track_break_off(400 + BREAK_OFF_WALL_S);
        assert!(active.carriers[&RUNNER].broken_off);
        assert!(
            active.is_carrier_clear_to_resume(RUNNER),
            "she resumes her passage"
        );
        assert!(active.is_carrier_clear_to_resume(ESCORT));
    }

    /// **Doc 50 cut OP.6: breaking off leaves every other hostile holding her** (Q-50-62 frees her
    /// from her operation foes only): the interdictor still holds a carrier that broke off.
    #[test]
    fn op6_breaking_off_leaves_every_other_hostile_holding_her() {
        let mut active = foes_at([0, BREAK_OFF_M + 1, 0]);
        let runner_party = active.carrier_party_for(RUNNER);
        active
            .bubble
            .set_party_relation(runner_party, INTERDICTOR_PARTY, Some(Mark::Hostile));
        active.track_break_off(0);
        active.track_break_off(BREAK_OFF_WALL_S);
        assert!(active.carriers[&RUNNER].broken_off);
        assert!(
            !active.is_carrier_clear_to_resume(RUNNER),
            "the interdictor holds her as before"
        );
    }

    /// An escort that heaves to does not clear the runner beside her, and after the
    /// stand-down a party that had fired is no longer hostile.
    #[test]
    fn an_escort_that_heaves_to_is_stood_down_alone_though_she_had_fired() {
        let escort_party = CARRIER_PARTY;
        let runner_party = admitted_party(3);
        let mut active = interdiction(&[
            // Three metres a second against the interdictor: hove to.
            (ESCORT, escort_party, [-12_000, 2_000, 0], [3_000, 0, 0]),
            // Twenty-five: still running.
            (
                RUNNER,
                runner_party,
                [-14_000, -3_000, 1_000],
                [25_000, 0, 0],
            ),
        ]);
        // The escort fired on the interdictor before she hove to, and it on her.
        assert!(
            active
                .bubble
                .party_relations
                .note_fire(escort_party, INTERDICTOR_PARTY)
        );
        assert!(
            active
                .bubble
                .party_relations
                .note_fire(INTERDICTOR_PARTY, escort_party)
        );

        let _ = step_interdictor_picket(&mut active, None, 1_000);

        assert!(
            !active.cleared,
            "one hull's stand-down does not clear the bubble"
        );
        assert_eq!(
            active.stood_down,
            std::collections::BTreeSet::from([ESCORT])
        );
        for (viewer, other) in [
            (INTERDICTOR_PARTY, escort_party),
            (escort_party, INTERDICTOR_PARTY),
        ] {
            assert_eq!(
                active.bubble.party_relation(viewer, other),
                Relation::Neutral,
                "the fight between the two is over, whoever fired"
            );
            assert!(
                active
                    .bubble
                    .party_relations
                    .book(viewer)
                    .is_some_and(|book| !book.fired.contains(&other)),
                "and neither holds that the other fired"
            );
        }
        assert_eq!(
            active
                .bubble
                .party_relation(INTERDICTOR_PARTY, runner_party),
            Relation::Hostile
        );
        assert_eq!(
            active
                .bubble
                .party_relation(runner_party, INTERDICTOR_PARTY),
            Relation::Hostile
        );
        assert!(active.is_carrier_clear_to_resume(ESCORT));
        assert!(!active.is_carrier_clear_to_resume(RUNNER));
        let situation = active.situation(1_000);
        assert_eq!(situation.stop_of("hull.20"), Stop::Cleared);
        assert_eq!(situation.stop_of("hull.21"), Stop::Hailed);
        // Its mind, on the same step, took the runner: the one hull still hostile to it.
        assert_eq!(
            interdictor_of(&active).locked_target_id.as_deref(),
            Some("hull.21")
        );

        // A hull is stood down once. If she takes up the fight again she is hostile like any
        // other, and heaving to does not clear her a second time.
        assert!(
            active
                .bubble
                .party_relations
                .note_fire(escort_party, INTERDICTOR_PARTY)
        );
        let _ = step_interdictor_picket(&mut active, None, 1_000);
        assert_eq!(
            active
                .bubble
                .party_relation(INTERDICTOR_PARTY, escort_party),
            Relation::Hostile
        );
        assert_eq!(active.situation(1_000).stop_of("hull.20"), Stop::Ran);
    }

    /// Changing the mind changes play: the compiled doctrine closes on its target along the
    /// line to it, and a revision that holds where that one closes leaves the same hull at
    /// rest. The seal names the revision by digest and the store holds its source.
    #[test]
    fn a_doctrine_changed_to_hold_where_it_closed_makes_the_interdictor_hold() {
        // The carrier is abeam of the interdictor, up the y axis and a little above it.
        let carriers = [(ESCORT, CARRIER_PARTY, [0, 16_000, 12_000], [15_000, 0, 0])];

        // The first think hails, and the second waits for the hail to be answered (doc 44
        // unit MW.11: the hull could not have heard it sooner). The carrier holds her course,
        // so the third engages.
        let mut closing = interdiction(&carriers);
        let _ = step_interdictor_picket(&mut closing, None, 1_000);
        assert_eq!(interdictor_of(&closing).thrust_mmps2, [0, 0, 0]);
        let _ = step_interdictor_picket(&mut closing, None, 1_000);
        assert_eq!(interdictor_of(&closing).thrust_mmps2, [0, 0, 0]);
        let _ = step_interdictor_picket(&mut closing, None, 1_000);
        let thrust = interdictor_of(&closing).thrust_mmps2;
        assert_eq!(
            thrust[0], 0,
            "nothing along x: the target is abeam ({thrust:?})"
        );
        assert!(
            thrust[1] > 0 && thrust[2] > 0,
            "toward the target: {thrust:?}"
        );
        // Four parts along y to three up, as the line to the target runs.
        assert_eq!(thrust[1] * 3, thrust[2] * 4, "{thrust:?}");
        assert_eq!(
            interdictor_of(&closing).locked_target_id.as_deref(),
            Some("hull.20")
        );

        // What the tape holds of the closing bubble is what its mind asked. A replay reads
        // the tape and nothing else, so it comes out as the bubble did whatever the store
        // or the cast say by then (doc 44 unit MW.10).
        let (replayed, _) = closing.tape.replay();
        assert_eq!(
            replayed.ships[INTERDICTOR].thrust_mmps2, thrust,
            "the replay closes as the bubble did"
        );
        assert_eq!(
            replayed.ships[INTERDICTOR].locked_target_id.as_deref(),
            Some("hull.20")
        );
        // And the record a closed bubble leaves names the doctrine that flew it.
        let shipped = crate::minds::content::interdictor_patrol_digest().0;
        let closed = CompletedInterdictionBubble::from_closed(&closing, 2_000);
        assert_eq!(
            closed.flown,
            vec![FlownDoctrine {
                mind: SmolStr::new("interdictor_patrol"),
                source_sha256: shipped,
            }]
        );

        // A bubble whose record holds no seal has no mind: nothing thinks for it, and no
        // doctrine is put in its place.
        let mut unsealed = interdiction(&carriers);
        unsealed.interdictor_seal = None;
        let _ = step_interdictor_picket(&mut unsealed, None, 1_000);
        let _ = step_interdictor_picket(&mut unsealed, None, 1_000);
        assert_eq!(unsealed.interdictor_think_seq, 0);
        assert_eq!(interdictor_of(&unsealed).locked_target_id, None);

        let compiled = crate::minds::content::interdictor_patrol_source();
        assert!(compiled.contains("        speed(1000);\n"));
        let holding = compiled.replace("        speed(1000);\n", "        hold();\n");
        let mut store = TacsimStore::default();
        let digest = crate::store::install_mind_source(&mut store, &holding)
            .expect("the store takes the revision");
        assert_ne!(digest, crate::minds::content::interdictor_patrol_digest().0);
        let mut held = interdiction(&carriers);
        held.interdictor_seal = super::super::picket::build_space_mind_seal(
            held.interdictor_hull,
            crate::arena::mind::SortieId::ic(held.interdictor_hull, 1),
            "interdictor_patrol",
            digest,
        );
        assert!(held.interdictor_seal.is_some());
        let _ = step_interdictor_picket(&mut held, Some(&store), 1_000);
        let _ = step_interdictor_picket(&mut held, Some(&store), 1_000);
        assert_eq!(held.interdictor_think_seq, 2, "the revision thought");
        let closed = CompletedInterdictionBubble::from_closed(&held, 2_000);
        assert_eq!(closed.flown.len(), 1);
        assert_eq!(closed.flown[0].source_sha256, digest);
        assert_eq!(interdictor_of(&held).thrust_mmps2, [0, 0, 0]);
        assert_eq!(
            interdictor_of(&held).locked_target_id.as_deref(),
            Some("hull.20"),
            "it still took its target: only the helm changed"
        );
    }

    /// After a restart an actor comes back with the seal its bubble's record names. The
    /// hull's attribute is taken only when it is that seal; one left by another bubble, or
    /// naming another digest, does not replace the record.
    #[test]
    fn a_reload_keeps_the_seal_the_bubbles_record_names() {
        use super::super::picket::{build_space_mind_seal, reloaded_seal};
        let hull = ObjId(900);
        let seal = |sortie: i64, digest: [u8; 32]| {
            build_space_mind_seal(
                hull,
                crate::arena::mind::SortieId::ic(hull, sortie),
                "interdictor_patrol",
                digest,
            )
            .expect("a seal")
        };
        let a = crate::minds::content::interdictor_patrol_digest().0;
        let b = [0x42; 32];
        let record = seal(7, a);

        // The same seal on the hull: taken.
        let same = reloaded_seal(Some(record.clone()), Some(seal(7, a))).expect("a seal");
        assert_eq!((same.sortie, same.source_sha256), (record.sortie, a));
        // Another digest on the hull, or another bubble's sortie: the record stands.
        for other in [seal(7, b), seal(8, a), seal(8, b)] {
            let kept = reloaded_seal(Some(record.clone()), Some(other)).expect("a seal");
            assert_eq!((kept.sortie, kept.source_sha256), (record.sortie, a));
        }
        // No attribute: the record. No record: the attribute. Neither: no mind.
        assert_eq!(
            reloaded_seal(Some(record.clone()), None).map(|s| s.source_sha256),
            Some(a)
        );
        assert_eq!(
            reloaded_seal(None, Some(seal(8, b))).map(|s| s.source_sha256),
            Some(b)
        );
        assert!(reloaded_seal(None, None).is_none());
    }

    /// Q-53-15: each guidance mode that names a course gives a ship in free flight her nose.
    #[test]
    fn cl8b_a_course_points_the_nose_in_free_flight() {
        use FreeFlightGuidanceMode as Mode;
        let place = mush_core::CanonicalId::new("ceres").expect("cid");
        for (guidance, nose) in [
            (Mode::Prograde, Some([0, 18_000, 0])),
            (Mode::Retrograde, Some([0, -18_000, 0])),
            (Mode::RadialOut, Some([414_000_000, 0, 0])),
            (Mode::RadialIn, Some([-414_000_000, 0, 0])),
            (Mode::Normal, Some([0, 0, 7_452_000_000])),
            (Mode::AntiNormal, Some([0, 0, -7_452_000_000])),
            (Mode::Manual, None),
            (Mode::Intercept, None),
            (Mode::MatchVelocity, None),
        ] {
            let ff = SpaceFreeFlightRecord {
                hull: ObjId(42),
                origin_place: place.clone(),
                target_place: place.clone(),
                pos_km: [414_000_000, 0, 0],
                vel_mps: [0, 18_000, 0],
                thrust_mmps2: [0, 0, 0],
                burn_remaining_ic_s: None,
                held_throttle: None,
                fuel_credit_g: 0,
                guidance,
                braking_flipped: false,
                roll_deg: 0,
                decoupled_at_ic_s: 0,
                last_ic_s: 0,
                cluster_arrival_ic_s: None,
                prepaid_unflown_t: 0,
                is_at_body: false,
            };
            assert_eq!(ff.guided_nose(), nose, "{guidance:?}");
        }
    }

    #[test]
    fn high15_free_flight_does_not_integrate_unpaid_thrust_without_timed_burn() {
        let place = mush_core::CanonicalId::new("ceres").expect("cid");
        let mut ff = SpaceFreeFlightRecord {
            hull: ObjId(42),
            origin_place: place.clone(),
            target_place: place,
            pos_km: [0, 0, 0], // r_sq <= 1e6 -> zero solar gravity for exact thrust isolation
            vel_mps: [100, 0, 0],
            thrust_mmps2: [5_000, 0, 0],
            burn_remaining_ic_s: None,
            held_throttle: None,
            fuel_credit_g: 0,
            guidance: FreeFlightGuidanceMode::Manual,
            braking_flipped: false,
            roll_deg: 0,
            decoupled_at_ic_s: 1_000,
            last_ic_s: 1_000,
            cluster_arrival_ic_s: None,
            prepaid_unflown_t: 10,
            is_at_body: false,
        };
        ff.step_ic_s(60, None);
        assert_eq!(
            ff.vel_mps,
            [100, 0, 0],
            "unpaid free-flight record (burn_remaining_ic_s = None) must not accelerate"
        );
        assert_eq!(ff.thrust_mmps2, [0, 0, 0]);
        assert_eq!(ff.prepaid_credit_t(2_000), 10);
    }

    fn test_ctx<'a>(
        w: &'a mut World,
        reg: &'a mush_core::Registry,
        out: &'a mut mush_core::Outbox,
        actor: ObjId,
    ) -> Ctx<'a> {
        Ctx {
            w,
            reg,
            out,
            actor,
            args: Default::default(),
            switches: Default::default(),
            module: Some(crate::NS.into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        }
    }

    #[test]
    fn high44_bubble_input_skips_when_busy_caps_per_hull_and_rejects_replay() {
        use mush_core::ActionProvider;
        let excursions_cell: std::sync::Arc<
            std::sync::Mutex<
                Option<
                    mush_core::StateFamilyHandle<
                        crate::surface::excursion::RigKey,
                        crate::surface::excursion::RigRecord,
                    >,
                >,
            >,
        > = std::sync::Arc::new(std::sync::Mutex::new(None));
        let outcome_cell: std::sync::Arc<std::sync::Mutex<Option<mush_core::DefinitionRef>>> =
            std::sync::Arc::new(std::sync::Mutex::new(None));
        struct TestMod {
            excursions: std::sync::Arc<
                std::sync::Mutex<
                    Option<
                        mush_core::StateFamilyHandle<
                            crate::surface::excursion::RigKey,
                            crate::surface::excursion::RigRecord,
                        >,
                    >,
                >,
            >,
            outcome: std::sync::Arc<std::sync::Mutex<Option<mush_core::DefinitionRef>>>,
        }
        impl mush_core::module::GameModule for TestMod {
            fn name(&self) -> &'static str {
                "tacsim"
            }
            fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
                let port_families = crate::port::families::register(reg)?;
                if let Ok(mut guard) = self.excursions.lock() {
                    *guard = Some(port_families.excursions.clone());
                }
                let out_desc = outcome_descriptor()?;
                reg.definition_validator(
                    mush_core::DefinitionKind::new("outcome")
                        .map_err(|e| ModError::msg(e.to_string()))?,
                    crate::definitions::exact_validator(vec![out_desc.clone()]),
                )?;
                let out_ref = reg.definition(out_desc)?;
                if let Ok(mut guard) = self.outcome.lock() {
                    *guard = Some(out_ref.clone());
                }
                let mut outcomes = BTreeMap::new();
                outcomes.insert(BUBBLE_INPUT_OUTCOME.to_owned(), out_ref);
                let act_desc = action_descriptor(&outcomes)?;
                reg.definition_validator(
                    mush_core::DefinitionKind::new("action")
                        .map_err(|e| ModError::msg(e.to_string()))?,
                    crate::definitions::exact_validator(vec![act_desc.clone()]),
                )?;
                let act_ref = reg.definition(act_desc)?;
                let mut actions = BTreeMap::new();
                actions.insert(BUBBLE_INPUT_ACTION.to_owned(), act_ref);
                register_bubble_input(reg, &actions, &outcomes, &port_families)?;
                Ok(())
            }
        }
        let mut tw = mush_testkit::TestWorld::with_modules(vec![Box::new(TestMod {
            excursions: std::sync::Arc::clone(&excursions_cell),
            outcome: std::sync::Arc::clone(&outcome_cell),
        })]);
        let engine = tw.engine_mut();

        let actor_a = engine
            .world
            .create(mush_core::ObjKind::Player, "PilotA", mush_core::GOD, None)
            .expect("pilot a");
        let actor_b = engine
            .world
            .create(mush_core::ObjKind::Player, "PilotB", mush_core::GOD, None)
            .expect("pilot b");
        let hull_a = engine
            .world
            .create(mush_core::ObjKind::Thing, "HullA", actor_a, None)
            .expect("hull a");
        let hull_b = engine
            .world
            .create(mush_core::ObjKind::Thing, "HullB", actor_b, None)
            .expect("hull b");

        // 1. When actor_a already has a pending burn submit, submit_bubble_input_with_drones must
        //    skip enqueue completely (no stranded pending entry in RAM).
        engine
            .world
            .module_state_mut::<BubbleInputHandles>()
            .expect("handles")
            .pending_burn_submit_actors
            .insert(actor_a);
        {
            let mut out = mush_core::Outbox::default();
            let mut ctx = test_ctx(&mut engine.world, &engine.registry, &mut out, actor_a);
            let res = submit_bubble_input_with_drones(
                &mut ctx,
                hull_a,
                "heading",
                None,
                Vec::new(),
                Vec::new(),
            );
            assert!(res.is_none(), "must skip enqueue when burn submit pending");
        }
        assert!(
            engine
                .world
                .module_state::<BubbleInputHandles>()
                .expect("handles")
                .pending_bubble_inputs
                .is_empty()
        );
        engine
            .world
            .module_state_mut::<BubbleInputHandles>()
            .expect("handles")
            .pending_burn_submit_actors
            .clear();

        // 2. Seed hull_b with 1 pending entry and hull_a with MAX_PENDING_BUBBLE_INPUTS_PER_HULL:
        //    another enqueue for hull_a is refused without evicting hull_b.
        {
            let handles = engine
                .world
                .module_state_mut::<BubbleInputHandles>()
                .expect("handles");
            handles.pending_bubble_inputs.push(PendingBubbleInput {
                seq: 1,
                actor: actor_b,
                hull: hull_b,
                switch: "heading".to_owned(),
                at_ic: 100,
                cmd: None,
                drone_excursions: Vec::new(),
                drone_landings: Vec::new(),
            });
            for i in 0..MAX_PENDING_BUBBLE_INPUTS_PER_HULL {
                handles.pending_bubble_inputs.push(PendingBubbleInput {
                    seq: 10 + u64::try_from(i).unwrap_or(0),
                    actor: actor_a,
                    hull: hull_a,
                    switch: "thrust".to_owned(),
                    at_ic: 100,
                    cmd: None,
                    drone_excursions: Vec::new(),
                    drone_landings: Vec::new(),
                });
            }
        }
        {
            let mut out = mush_core::Outbox::default();
            let mut ctx = test_ctx(&mut engine.world, &engine.registry, &mut out, actor_a);
            let res = submit_bubble_input_with_drones(
                &mut ctx,
                hull_a,
                "thrust",
                None,
                Vec::new(),
                Vec::new(),
            );
            assert!(res.is_none(), "per-hull cap must refuse overflow");
        }
        let handles = engine
            .world
            .module_state::<BubbleInputHandles>()
            .expect("handles")
            .clone();
        assert!(
            handles
                .pending_bubble_inputs
                .iter()
                .any(|e| e.hull == hull_b),
            "hull_b entry must never be evicted by hull_a saturation"
        );

        // 3. Commit last_seq = 10 on tapes, verify project_offer hides seq=10, and verify
        //    BubbleInputProvider::prepare_authoritative rejects replaying seq=10 with Conflict.
        let action_ref = handles.action.clone().expect("action ref");
        let outcome_ref = outcome_cell
            .lock()
            .expect("outcome lock")
            .clone()
            .expect("outcome ref");
        let excursions_handle = excursions_cell
            .lock()
            .expect("excursions lock")
            .clone()
            .expect("excursions handle");
        {
            let prepared = {
                let mut txn = engine
                    .action_transaction(&handles.tapes)
                    .expect("tapes txn");
                txn.insert(
                    &handles.tapes,
                    &hull_a,
                    StagedBubbleTapeLedger {
                        hull: hull_a,
                        last_seq: 10,
                        recent: Vec::new(),
                    },
                )
                .expect("insert ledger");
                txn.prepare().expect("prepares")
            };
            let (_, install) = prepared.into_parts();
            engine.install_prepared_action(install).expect("installs");
        }
        let provider = BubbleInputProvider {
            action: action_ref.clone(),
            outcome: outcome_ref,
            tapes: handles.tapes.clone(),
            excursions: excursions_handle,
        };
        let query = mush_core::LegalActionQuery::new(
            mush_core::PrincipalId::Object { id: actor_a },
            actor_a,
            mush_core::SubjectKey::Object { id: actor_a },
            mush_core::PerceivedRef::SelfActor,
            0,
            None,
        )
        .expect("query");
        let draft = provider
            .project_offer(&action_ref, &query, engine)
            .expect("project_offer succeeds")
            .expect("offer for remaining uncommitted seqs 11..17");
        let pending_map = draft
            .fixed_parameters
            .get("pending")
            .and_then(serde_json::Value::as_object)
            .expect("pending map");
        assert!(
            !pending_map.contains_key("10"),
            "committed seq=10 must be filtered out of project_offer"
        );
        assert!(
            pending_map.contains_key("11"),
            "uncommitted seq=11 remains offered"
        );

        let replay_entry = PendingBubbleInput {
            seq: 10,
            actor: actor_a,
            hull: hull_a,
            switch: "thrust".to_owned(),
            at_ic: 100,
            cmd: None,
            drone_excursions: Vec::new(),
            drone_landings: Vec::new(),
        };
        let req_id = mush_core::RequestUid::from_bytes(10_u128.to_be_bytes());
        let principal = mush_core::PrincipalId::Object { id: actor_a };
        let replay_inv = mush_core::ActionInvocation::new(mush_core::ActionInvocationDraft {
            request: req_id,
            principal: principal.clone(),
            actor: actor_a,
            offered_action: mush_core::ActionOfferId(mush_core::CanonicalHash::from_bytes([7; 32])),
            subject: mush_core::PerceivedRef::SelfActor,
            targets: Vec::new(),
            parameters: serde_json::json!({
                "hull": hull_a.0,
                "seq": 10,
                "switch": "thrust",
                "pending": { "10": replay_entry },
            }),
            idempotency: mush_core::ScopedIdempotencyKey::new(
                mush_core::IdempotencyScope {
                    principal,
                    owner: mush_core::OwnerId::new("tacsim").expect("owner"),
                    namespace: mush_core::CanonicalId::new("tacsim.space.input").expect("ns"),
                },
                1,
                mush_core::IdempotencyKey::Request(req_id),
            ),
        })
        .expect("invocation");
        let mut txn = engine
            .action_transaction(&handles.tapes)
            .expect("tapes txn");
        let err = provider
            .prepare_authoritative(&replay_inv, &mut txn)
            .expect_err("replayed seq=10 must be rejected");
        assert_eq!(err.code(), mush_core::ActionErrorCode::Conflict);
    }

    #[test]
    fn high46_per_hull_burn_cap_and_lapsed_rollback() {
        struct BookMod;
        impl mush_core::module::GameModule for BookMod {
            fn name(&self) -> &'static str {
                "tacsim"
            }
            fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
                reg.state(SpaceBubbleBook::default());
                Ok(())
            }
        }
        let mut tw = mush_testkit::TestWorld::with_modules(vec![Box::new(BookMod)]);
        let engine = tw.engine_mut();
        let hull_a = engine
            .world
            .create(mush_core::ObjKind::Thing, "HullA", mush_core::GOD, None)
            .expect("hull a");
        let hull_b = engine
            .world
            .create(mush_core::ObjKind::Thing, "HullB", mush_core::GOD, None)
            .expect("hull b");
        {
            let book = engine
                .world
                .module_state_mut::<SpaceBubbleBook>()
                .expect("book");
            for seq in 1..=u32::try_from(MAX_PENDING_SPACE_BURNS_PER_HULL).unwrap_or(8) {
                book.pending_space_burns
                    .push(crate::port::burn::PendingSpaceBurn {
                        seq,
                        hull: hull_a,
                        actor: mush_core::GOD,
                        vault: 1,
                        burn_t: 5,
                        crew_days: 0,
                        seized_strategic_ore_t: 0,
                        passage: true,
                        attempts: 0,
                        idle_ticks: 0,
                        tracked: true,
                    });
            }
            book.propellant_ledger_mut(hull_a).unlanded_burn_t = 40;
            book.propellant_ledger_mut(hull_a).total_burned_kg = 40_000;
            let place = mush_core::CanonicalId::new("ceres").expect("cid");
            book.free_flights.insert(
                hull_a,
                SpaceFreeFlightRecord {
                    hull: hull_a,
                    origin_place: place.clone(),
                    target_place: place,
                    pos_km: [0, 0, 0],
                    vel_mps: [10, 0, 0],
                    thrust_mmps2: [1_000, 0, 0],
                    burn_remaining_ic_s: Some(300),
                    held_throttle: None,
                    fuel_credit_g: 0,
                    guidance: FreeFlightGuidanceMode::Intercept,
                    braking_flipped: false,
                    roll_deg: 0,
                    decoupled_at_ic_s: 100,
                    last_ic_s: 100,
                    cluster_arrival_ic_s: Some(500),
                    prepaid_unflown_t: 10,
                    is_at_body: false,
                },
            );
        }

        // Hull A is at per-hull cap -> rejected; Hull B still has capacity -> admitted.
        assert!(crate::space::commands::ensure_space_burn_capacity(&engine.world, hull_a).is_err());
        assert!(crate::space::commands::ensure_space_burn_capacity(&engine.world, hull_b).is_ok());

        // Lapsing an unpaid passage burn rolls back ledger tonnes and cuts the unpaid passage.
        let lapsed_burn = crate::port::burn::PendingSpaceBurn {
            seq: 1,
            hull: hull_a,
            actor: mush_core::GOD,
            vault: 1,
            burn_t: 5,
            crew_days: 0,
            seized_strategic_ore_t: 0,
            passage: true,
            attempts: SPACE_BURN_MAX_ATTEMPTS,
            idle_ticks: 0,
            tracked: true,
        };
        let mut out = mush_core::Outbox::default();
        let mut ctx = test_ctx(
            &mut engine.world,
            &engine.registry,
            &mut out,
            mush_core::GOD,
        );
        lapse_space_burns(&mut ctx, vec![lapsed_burn]);
        let book = engine
            .world
            .module_state::<SpaceBubbleBook>()
            .expect("book");
        assert_eq!(book.propellant_ledgers[&hull_a].unlanded_burn_t, 35);
        assert_eq!(book.propellant_ledgers[&hull_a].total_burned_kg, 35_000);
        let ff = book.free_flights.get(&hull_a).expect("free flight");
        assert!(
            ff.cluster_arrival_ic_s.is_none(),
            "lapsed passage burn must cut unpaid autopilot arrival"
        );
        assert!(matches!(ff.guidance, FreeFlightGuidanceMode::Manual));
    }

    #[test]
    fn high47_npc_hull_reuse_skips_derelicts_and_unit_records_without_mutating_derelicts() {
        let mut tw = mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_tactics::TacticsModule::new()),
            Box::new(crate::TacsimRuleset::default()),
        ]);
        let engine = tw.engine_mut();
        let npc = engine
            .world
            .create(mush_core::ObjKind::Npc, "PicketCmd", mush_core::GOD, None)
            .expect("npc");
        let derelict_hull = engine
            .world
            .create(mush_core::ObjKind::Thing, "Ceres Corvette", npc, None)
            .expect("derelict hull");
        let unit_bound_hull = engine
            .world
            .create(mush_core::ObjKind::Thing, "Ceres Corvette", npc, None)
            .expect("unit bound hull");

        engine
            .world
            .module_state_mut::<SpaceBubbleBook>()
            .expect("book")
            .derelicts
            .insert(
                derelict_hull,
                SpaceDerelictRecord {
                    hull: derelict_hull,
                    domain: DomainId(1),
                    disabled_at_ic_s: 100,
                    epoch_open: true,
                    life_support_remaining_s: 3600,
                    life_support_checked_wall_s: 0,
                    assessment: None,
                    salvage_title_status: None,
                },
            );
        {
            let cast = crate::space::picket::picket_cast_book().expect("picket cast book");
            let mut out = mush_core::Outbox::default();
            let mut ctx = test_ctx(
                &mut engine.world,
                &engine.registry,
                &mut out,
                mush_core::GOD,
            );
            crate::space::custody::create_stock_space_unit_in_world(
                &mut ctx,
                unit_bound_hull,
                &cast.corvette.unit,
            )
            .expect("bind stock tactical unit");
        }

        assert!(!npc_hull_reusable(
            &engine.world,
            derelict_hull,
            "Ceres Corvette",
            npc
        ));
        assert!(!npc_hull_reusable(
            &engine.world,
            unit_bound_hull,
            "Ceres Corvette",
            npc
        ));

        let mut out = mush_core::Outbox::default();
        let mut ctx = test_ctx(
            &mut engine.world,
            &engine.registry,
            &mut out,
            mush_core::GOD,
        );
        let chosen = reuse_or_create_npc_hull(&mut ctx, "Ceres Corvette", npc)
            .expect("creates fresh hull when existing ones are ineligible");
        assert_ne!(chosen, derelict_hull);
        assert_ne!(chosen, unit_bound_hull);
        assert!(
            engine
                .world
                .module_state::<SpaceBubbleBook>()
                .expect("book")
                .derelicts
                .contains_key(&derelict_hull),
            "existing derelict record must not be wiped when checking reuse"
        );
    }

    #[test]
    fn derelict_approach_gates_hostiles_and_ordnance_debits_fuel_and_steps_carriers_independently()
    {
        use crate::space::{BELT_RAIDER_PARTY, SubsystemCrit, bubble, view, weapons};

        let mut bubble = LocalSpaceBubble::new("b.m8", "d.8", "M8 Derelict", 1_000);
        let mut c1 = SpaceShipState::new_dray(
            "hull.10",
            "Salt Moth",
            CARRIER_PARTY,
            [0, 0, 0],
            [500_000, 0, 0],
        );
        c1.propellant_kg = 40_000;
        c1.delta_v_mps = 4_000;
        c1.thrust_mmps2 = [500, 0, 0];
        let mut c2 = SpaceShipState::new_dray(
            "hull.20",
            "Escort Hawk",
            bubble::admitted_party(5),
            [-12_000, 0, 0],
            [0, 0, 0],
        );
        c2.propellant_kg = 40_000;
        c2.delta_v_mps = 4_000;
        c2.crits.push(SubsystemCrit::DriveDegraded);
        let mut derelict = SpaceShipState::new_corvette(
            "raider",
            "Disabled Raider",
            BELT_RAIDER_PARTY,
            [12_000, 0, 0],
            [0, 0, 0],
        );
        derelict.status = HullStatus::DisabledDerelict {
            epoch_open: true,
            life_support_remaining_s: 3_600,
        };
        bubble.insert_ship(c1);
        bubble.insert_ship(c2);
        bubble.insert_ship(derelict);

        let mut carriers = BTreeMap::new();
        carriers.insert(
            ObjId(10),
            BubbleCarrierEntry {
                hull: ObjId(10),
                ship_id: "hull.10".to_owned(),
                party: CARRIER_PARTY,
                leg_cursor: 1,
                departed_at_ic_s: 1_000,
                approaching_derelict: true,
                holding_for_salvage: true,
                holding_for_salvage_until_wall_s: None,
                last_synced_propellant_kg: 40_000,
                op_foes: Vec::new(),
                apart_since_wall_s: None,
                broken_off: false,
                guidance: FreeFlightGuidanceMode::Manual,
                wreck: crate::space::wreck_wait::WreckStay::default(),
            },
        );
        carriers.insert(
            ObjId(20),
            BubbleCarrierEntry {
                hull: ObjId(20),
                ship_id: "hull.20".to_owned(),
                party: bubble::admitted_party(5),
                leg_cursor: 1,
                departed_at_ic_s: 1_000,
                approaching_derelict: true,
                holding_for_salvage: true,
                holding_for_salvage_until_wall_s: None,
                last_synced_propellant_kg: 40_000,
                op_foes: Vec::new(),
                apart_since_wall_s: None,
                broken_off: false,
                guidance: FreeFlightGuidanceMode::Manual,
                wreck: crate::space::wreck_wait::WreckStay::default(),
            },
        );
        let mut active = ActiveInterdictionBubble {
            domain: mush_sim::DomainId(8),
            hull: ObjId(10),
            carrier_ship_id: "hull.10".to_owned(),
            interdictor_hull: ObjId(99),
            interdictor_ship_id: "raider".to_owned(),
            leg_cursor: 1,
            opened_ic_s: 1_000,
            last_stepped_wall_s: 1,
            steps: 0,
            approaching_derelict: true,
            holding_for_salvage: true,
            last_synced_propellant_kg: 40_000,
            cleared: false,
            bubble: bubble.clone(),
            tape: BubbleInputTape::new(&bubble),
            snapshots: Vec::new(),
            picket: None,
            interdictor_seal: None,
            interdictor_memory: Vec::new(),
            interdictor_think_seq: 0,
            interdictor_contacts: view::ContactBook::default(),
            thinks_owed: None,
            carriers,
            ship_hulls: BTreeMap::new(),
            stood_down: std::collections::BTreeSet::new(),
            combat: BTreeMap::new(),
        };

        // 1. Ordnance in flight pauses approach stepping (no teleport while missiles fly).
        active.bubble.torpedoes.push(weapons::InFlightTorpedo {
            id: 1,
            shooter_id: "raider".to_owned(),
            target_id: "hull.10".to_owned(),
            pos_m: [6_000, 0, 0],
            pos_rem_um: [0, 0, 0],
            vel_mmps: [-1_000, 0, 0],
            accel_mps2: 20,
            remaining_dv_mmps: 5_000,
            warhead_damage: 10,
            integrity: 100,
            tti_s: 5,
            flight_elapsed_ms: 0,
            max_flight_ms: weapons::DEFAULT_TORPEDO_MAX_FLIGHT_MS,
            dv_exhausted_emitted: false,
        });
        step_derelict_approach_in_bubble(&mut active, 1_000);
        assert_eq!(active.bubble.ships["hull.10"].pos_m, [0, 0, 0]);
        assert_eq!(active.bubble.ships["hull.20"].pos_m, [-12_000, 0, 0]);
        active.bubble.torpedoes.clear();

        // 2. Single tick steps BOTH carriers independently; DriveDegraded carrier closes half as fast;
        //    high-speed carrier does NOT instantaneously match velocity and spends real propellant.
        let prop1_before = active.bubble.ships["hull.10"].propellant_kg;
        let dv1_before = active.bubble.ships["hull.10"].delta_v_mps;
        step_derelict_approach_in_bubble(&mut active, 1_000);
        let c1_after = &active.bubble.ships["hull.10"];
        let c2_after = &active.bubble.ships["hull.20"];
        assert_eq!(c1_after.thrust_mmps2, [0, 0, 0]);
        assert!(c1_after.pos_m[0] > 0 && c1_after.pos_m[0] <= 6_000);
        assert!(
            c2_after.pos_m[0] > -12_000 && c2_after.pos_m[0] <= -9_000,
            "second carrier must also step independently at DriveDegraded half-rate: {:?}",
            c2_after.pos_m
        );
        assert!(
            c1_after.vel_mmps[0] > 250_000 && c1_after.vel_mmps[0] < 500_000,
            "velocity match must integrate gradually rather than instant teleport: {:?}",
            c1_after.vel_mmps
        );
        assert!(c1_after.propellant_kg < prop1_before);
        assert!(c1_after.delta_v_mps < dv1_before);

        // 3. When carrier 1 arrives, carrier 2 stays approaching until it reaches the derelict too.
        for _ in 0..5 {
            step_derelict_approach_in_bubble(&mut active, 1_000);
        }
        assert!(!active.carriers[&ObjId(10)].approaching_derelict);
        assert!(
            active.carriers[&ObjId(20)].approaching_derelict,
            "carrier 1 arriving must not clear carrier 2's approach"
        );
        assert!(active.approaching_derelict);

        // 4. An operational hostile entering pauses remaining approach with zero position/velocity
        //    change until neutralized, then resumes cleanly once the hostile is disabled.
        let hostile = SpaceShipState::new_corvette(
            "hostile",
            "Ambush Corvette",
            BELT_RAIDER_PARTY,
            [20_000, 0, 0],
            [0, 0, 0],
        );
        active.bubble.insert_ship(hostile);
        active.bubble.set_party_relation(
            bubble::admitted_party(5),
            BELT_RAIDER_PARTY,
            Some(crate::arena::party::Mark::Hostile),
        );
        let pos2_before = active.bubble.ships["hull.20"].pos_m;
        let vel2_before = active.bubble.ships["hull.20"].vel_mmps;
        step_derelict_approach_in_bubble(&mut active, 1_000);
        assert_eq!(active.bubble.ships["hull.20"].pos_m, pos2_before);
        assert_eq!(active.bubble.ships["hull.20"].vel_mmps, vel2_before);
        assert!(active.carriers[&ObjId(20)].approaching_derelict);
        if let Some(h) = active.bubble.ships.get_mut("hostile") {
            h.status = HullStatus::DisabledDerelict {
                epoch_open: true,
                life_support_remaining_s: 3_600,
            };
        }
        step_derelict_approach_in_bubble(&mut active, 1_000);
        assert!(
            active.bubble.ships["hull.20"].pos_m[0] > pos2_before[0],
            "approach should resume cleanly once hostile is disabled"
        );
    }

    #[test]
    fn idle_persist_space_state_preserves_tacsim_store_rev() {
        let mut tw = crate::port_feed_wire::test_rig::wired_world();
        let mut out = mush_core::Outbox::new();
        // Run once to normalize any initial boot state, then verify an idle follow-up pass is a no-op.
        {
            let engine = tw.engine_mut();
            let mut ctx = mush_core::Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(SmolStr::new_static(crate::NS)),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            persist_space_state(&mut ctx);
        }
        let mut out = mush_core::Outbox::new();
        let rev_before = tw.world().module_state_rev::<TacsimStore>();
        {
            let engine = tw.engine_mut();
            let mut ctx = mush_core::Ctx {
                w: &mut engine.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &engine.registry,
                module: Some(SmolStr::new_static(crate::NS)),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            persist_space_state(&mut ctx);
        }
        assert_eq!(
            tw.world().module_state_rev::<TacsimStore>(),
            rev_before,
            "idle persist_space_state must not bump tacsim_rev or bust ClientContentQuery L1 cache"
        );
        assert!(out.deferred().is_empty());
    }
}
