//! **Undock and fly: the sailing plan, the launch and the passage renders** (doc 18
//! cut IC9; doc 18 §4.4 "Passage: the planner over the sky at departure", "Failure
//! handling", §4.2 "The helm", §2 steps 9, 11, 12; D-18-11, D-18-18, D-18-23,
//! D-18-30, D-18-44 … D-18-47, D-18-50; lead rulings L3, L4, L7, L8, L13, L14, L21,
//! L24, L26, L28, L29, L31 of the IC9 brief).
//!
//! - **The filed sailing plan** ([`Voyage`], one `tacsim:voyage:{hull}` document
//!   per programme hull, lead ruling L4): the passage `+ship/undock` planned and
//!   filed — the *departing* phase of §4.4's lifecycle — and the per-hull burn
//!   sequence (`last_seq`; IC11 reuses it as the order queue's minter). The burn's
//!   offer reads the pending passage from here, so the plan reaches the prepare
//!   only from the server's own document ([`crate::port::burn`]).
//! - **`+ship/plan [<port>]`** (`plan_cmd`): a write-nothing dry run — both hold
//!   slacks with the binding measure, the room per good on this port's board, the
//!   payload, the burn, the stores and the passage in IC and real time.
//! - **`+ship/undock <port>`** (`undock_cmd`): every refusal before any write
//!   (the launch included, dry-run through `mush_sim::depart_ineligible`, lead
//!   ruling L28), then the voyage document and ONE authoritative
//!   `tacsim_port_burn` as the pilot.
//! - **The launch arm** (`launch_step`, `launch_verify`) on the `tacsim.port`
//!   tick: it finds the burned ticket and calls `mush_sim::depart` with the plan's
//!   frozen leg times from the plan's own `depart_ic` (lead ruling L3) — a direct
//!   placement write, no submission and no swap (L7) — atomically with clearing
//!   the pending; a launch held by a later change pages staff once and retries
//!   after its backoff (`launch_hold`, L29); a burn that never lands lapses
//!   after [`LAUNCH_GRACE_FIRES`] (L26).
//! - **The goods-not-yet-aboard rule** (`goods_pending_aboard`, lead ruling L13):
//!   promised matter holds the hull, read over mush-market's public reads only —
//!   and, since doc 18 cut IC10, a sale's goods still leaving the hold
//!   ([`GOODS_LEAVING`]).
//! - **The passage renders** (`passage_of`): `+ship`'s first line and the hull
//!   rooms' status line, departing and under way (the leg, the ETA in IC and real
//!   time), and the carrier hooks' narration texts.
//!
//! - **Doc 23 cut S.2** — the launch records the passage it departs under
//!   ([`Voyage::departed`]) in the outbox that departs the hull; the `tacsim.port` tick's epoch
//!   arm reads it for the ship's seal epoch, which is its own typed record
//!   ([`crate::port::epoch`]), never this document.
//!
//! Real time appears only on §4.4's OOC surfaces (lead ruling L25): `+ship`,
//! `+ship/plan`, [`CLEARANCE_FILED`], the status line and the notices' UTC prefix.

use std::collections::BTreeMap;

use mush_core::{
    CanonicalId, CmdError, Ctx, DefinitionDigest, IdempotencyKeyText, ObjId, PerceivedRef, World,
};
use mush_economy::{EconomyStore, VaultId};
use mush_inventory::record::EndpointRef;
use mush_market::{ListingId, LotMatter, MarketStore, PaidKind, QuoteId};
use mush_sim::JourneyState;
use mush_sim::data::{SpatialParent, SpatialState};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::definitions::content::LANE_PACK;
use crate::definitions::goods::Consumable;
use crate::definitions::logistics::{MASS_KG, VOLUME_L};
use crate::port::aim::{self, Aim, ArriveBy};
use crate::port::burn::{BURN_KEY_PREFIX, HullSpec, consumable_good, hull_spec_of};
use crate::port::capacity::{self, Compartment, format_m3, format_tonnes};
use crate::port::chart::PLAN_WINDOW_DAYS;
use crate::port::coop::{helm_of, name_of, port_name};
use crate::port::def::PortDef;
use crate::port::executor::{
    FILL_ITERATIONS, FillError, FillTargets, fuel_to_be_soonest, limit_of, needed_targets,
};
use crate::port::families::{
    AskedPassage, MAX_TICKET_OCCUPANTS, PassagePlan, PortHandles, Ticket, TicketId,
};
use crate::port::gauges;
use crate::port::map::PortMap;
use crate::port::passage::{
    DEFAULT_THROTTLE_PERMILLE, MANEUVER_T, MAX_THROTTLE_PERMILLE, MIN_THROTTLE_PERMILLE,
    PassageMotion, PlanError, RoutePolicy, Spend, choose_route, choose_route_aimed, flip_profile,
    motion_at, payload_kg, phase_at, phases, route_landing_floor,
};
use crate::port::price::{CachedSky, cached_sky};
use crate::port::readiness::report_ports;
use crate::port::ship::{
    self, Berth, HullView, SHIP_CLEARED, SHIP_UNDER_WAY, STATUS_CLEARED, STATUS_UNDER_WAY,
    berth_of, hold_vault, hull_view,
};
use crate::port::site_map::SurfaceReads;
use crate::port_tick::{PortTickState, Reads, Step, gone, notify, queue_notice};
use crate::sky::Sky;
use crate::store::{TacsimStore, put_voyage};

// ---- the document --------------------------------------------------------------

/// The sailing-plan document prefix (`tacsim:voyage:{hull.0}`).
pub const VOYAGE_PREFIX: &str = "tacsim:voyage:";
/// The sailing plan's schema.
pub const VOYAGE_SCHEMA: u16 = 1;

/// Fires a pending passage with no ticket waits before it lapses (about two
/// minutes at the 5 s cadence; lead ruling L26), and the backoff a held launch
/// waits before it retries (L29).
pub const LAUNCH_GRACE_FIRES: u64 = 24;
/// Fires a staged launch is watched for its pull verification before it is
/// dropped (about two minutes).
pub const LAUNCH_WATCH_FIRES: u64 = 24;

/// `tacsim:voyage:{hull.0}` — the numeric id, never `ObjId`'s `#`-prefixed Display.
#[must_use]
pub fn voyage_key(hull: ObjId) -> SmolStr {
    SmolStr::new(format!("{VOYAGE_PREFIX}{}", hull.0))
}

/// The strict inverse of [`voyage_key`]: the tail as a strict decimal `u32`.
#[must_use]
pub fn voyage_key_owner(key: &str) -> Option<ObjId> {
    key.strip_prefix(VOYAGE_PREFIX)
        .and_then(crate::port::families::strict_decimal_u32)
        .map(ObjId)
}

/// **One hull's filed sailing plan** (doc 18 cut IC9; lead ruling L4): the whole
/// `tacsim:voyage:{hull}` document.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Voyage {
    /// [`VOYAGE_SCHEMA`].
    pub schema: u16,
    /// The hull (the identity rule: its key's).
    pub hull: ObjId,
    /// The last burn sequence this hull minted (0 before the first); never reused.
    pub last_seq: u32,
    /// Doc 18 cut IC14 row 21 (lead rulings L8b, L20): the highest `seq` whose launch
    /// the pilot was told of (`CLEARANCE_GRANTED`), so the grant is told once across
    /// any number of reboots. Required on the wire (no default: voyage documents are
    /// slice-only and pre-launch; a defaulted 0 would re-tell every old grant once);
    /// never above `last_seq`.
    pub told: u32,
    /// The passage filed and not yet launched, lapsed or stood down.
    pub pending: Option<PendingVoyage>,
    /// **Doc 20 cut SM.2 (Q-20-7)** — the launched passage's site arrival, carried from
    /// the pending passage when the launch lands (`launch_step`) and read world-only by
    /// the arrival lines (the carrier hook cannot read the pools); `None` for a passage
    /// to a station, and cleared by the next filing. Skipped when absent.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub arrival: Option<SiteArrival>,
    /// **Doc 23 cut S.2 (the lead's V5)** — the passage the hull last left under: written by the
    /// launch in the outbox that departs it (`clear_pending_with`), cleared by a lapse or a
    /// stand-down, kept by a new filing. The `tacsim.port` tick's epoch arm reads it for the
    /// ship's epoch's warrant principal (D-23-5). Skipped when absent.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub departed: Option<Departed>,
}

/// **The passage a hull last left under** (doc 23 cut S.2, the lead's V5): the filing's actor
/// (a live `+ship/undock`, a `+ship/lift`, or the queued departure's author), carried durable
/// from the launch so the epoch arm can name the warrant principal (D-23-5).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct Departed {
    /// The burn sequence the passage flew under.
    pub seq: u32,
    /// The pilot who filed it.
    pub pilot: ObjId,
    /// The plan's departure instant: the journey's `departed().at`.
    pub depart_ic: i64,
    /// The destination port's venue word.
    pub to_venue: CanonicalId,
    /// The port entry the hull left.
    pub from: CanonicalId,
    /// **Doc 50 cut KC.2 (Q-50-10)**: the picket's terms pinned when the passage was filed (or
    /// engaged from free flight): the picket reads these, not the live ones. Skipped when absent.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub terms: Option<crate::polity::PlaceTerms>,
    /// **Actual propellant burned for the current passage, tonnes** (`P2-TSW-11`): recorded from
    /// `ticket.plan.burn_t` at launch (and updated on recouple from free flight), so
    /// `+helm/decouple` prorates strictly against what was actually paid rather than recomputing
    /// at 1000‰ throttle.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub burn_t: Option<u64>,
    /// **Actual provisions burned for the current passage, crew-days** (`P2-TSW-11`): recorded
    /// from `ticket.plan.crew_days` at launch (and updated on recouple), so celestial-body
    /// autopilot only credits crew-days actually paid for the unflown passage.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub crew_days: Option<u32>,
    /// **The plan of the current passage**, frozen at launch and on recouple, from which
    /// [`motion_at`] reads her speed: the time of arrival is its last leg's end.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub plan: Option<PassagePlan>,
    /// **Where that plan begins**, heliocentric km, when it began in free flight or at a cluster.
    /// `None` when it began at the port of departure.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub from_km: Option<[i64; 3]>,
    /// **The lane that she left the port on** (doc 55 repair R2). [`Self::plan`] changes when she goes back
    /// onto her route, and this does not. `None` for a departure to a place in open space.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub lane: Option<CanonicalId>,
    /// The stores that are paid for the passage and not yet lived on ([`PaidStores`]).
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub stores: Option<PaidStores>,
}

/// **Stores that have left the locker and are not yet lived on** (doc 55 repair R3). A departure and each
/// autopilot pay for a whole flight at once, so one that is broken off leaves some over, and the next pays
/// only for what that does not cover.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PaidStores {
    /// What was left at `from_ic`, in seconds for one person.
    pub person_s: u64,
    /// The IC second from which the people aboard live on it.
    pub from_ic: i64,
    /// How many they are.
    pub people: u32,
}

impl PaidStores {
    /// `crew_days` from the locker, for `people` who live on them from `from_ic`.
    pub(crate) fn of(crew_days: u32, from_ic: i64, people: u32) -> Self {
        PaidStores {
            person_s: days_s(crew_days),
            from_ic,
            people,
        }
    }

    /// What is left at `now_ic`, in seconds for one person.
    pub(crate) fn left_at(&self, now_ic: i64) -> u64 {
        let lived_s = u64::try_from(now_ic.saturating_sub(self.from_ic)).unwrap_or(0);
        self.person_s
            .saturating_sub(lived_s.saturating_mul(u64::from(self.people)))
    }
}

/// So many crew-days, in seconds for one person.
pub(crate) fn days_s(crew_days: u32) -> u64 {
    u64::from(crew_days).saturating_mul(u64::from(crate::port::passage::DAY_SECS))
}

/// **The crew-days that a flight of `total_s` still takes from the locker** when `left_s` of paid stores are
/// not yet lived on ([`PaidStores::left_at`]). `whole` is what it takes with none left, by the rule of every
/// passage: whole days for each of `people`.
pub(crate) fn crew_days_due(whole: u32, total_s: i64, people: u32, left_s: u64) -> u32 {
    let people = people.max(1);
    let each_s = left_s / u64::from(people);
    if each_s == 0 {
        return whole;
    }
    let short_s = u64::try_from(total_s).unwrap_or(0).saturating_sub(each_s);
    let days = short_s.div_ceil(u64::from(crate::port::passage::DAY_SECS));
    u32::try_from(days.saturating_mul(u64::from(people))).map_or(whole, |due| due.min(whole))
}

/// **What a hull bound for a site will arrive with** (doc 20 cut SM.2; Q-20-7): the
/// locker after the passage's own crew-days, the crew-days the filing held back for the
/// leg home, and the souls aboard — what the arrival's stores line is computed from.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct SiteArrival {
    /// The locker at arrival, crew-days.
    pub locker: u64,
    /// The leg home's reserve, crew-days.
    pub home_crew_days: u32,
    /// The souls aboard.
    pub souls: u32,
}

/// **A filed passage** (doc 18 §4.4 "departing"): everything the burn's prepare
/// re-checks and the ticket freezes, written by `+ship/undock` from the server's
/// own planner.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct PendingVoyage {
    /// The burn sequence this passage burns under: `last_seq + 1`.
    pub seq: u32,
    /// The pilot who filed it (the burn's only submitter).
    pub pilot: ObjId,
    /// The destination port's venue word.
    pub to_venue: CanonicalId,
    /// The hold vault, `VaultId.0`.
    pub vault: u64,
    /// Souls aboard at filing, `1..=MAX_TICKET_OCCUPANTS`.
    pub occupants: u32,
    /// The payload at filing, kilograms.
    pub payload_kg: u64,
    /// The route pack the plan was made from (the lane).
    pub route_pack: CanonicalId,
    /// That pack's version (the latched one; lead ruling L23).
    pub route_version: u32,
    /// The hull's unit definition digest (lead ruling L34).
    pub unit_definition: DefinitionDigest,
    /// The plan (§4.8).
    pub plan: PassagePlan,
    /// The queue's order id; `None` for a live `+ship/undock` (IC11).
    pub order: Option<u32>,
    /// The attempt, `>= 1`.
    pub attempt: u32,
    /// The IC second it was filed.
    pub filed_ic: i64,
    /// The real second it was filed (`World::now`).
    pub filed_at: i64,
    /// **Doc 20 cut SM.2 (Q-20-7)** — for a passage to a site, what the hull will arrive
    /// with ([`SiteArrival`]); `None` otherwise. Skipped when absent.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub arrival: Option<SiteArrival>,
    /// **Doc 20 cut SM.3a (§4.3, D-20-7)** — the rigs in the hull's bay at filing,
    /// each its dry mass, hopper vault and hopper goods: `payload_kg` counts them,
    /// and the burn's prepare re-reads their hoppers through its own transaction
    /// (a placement is a legacy slot it cannot read, so the list is frozen here).
    /// It cannot go stale: `+tv/lease` refuses while a clearance is filed. Skipped
    /// when empty, so no pending filed before the cut re-encodes differently.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub carried: Vec<crate::port::passage::CarriedRig>,
    /// **Doc 32 cut CF.5 (doc 27 Q-H10)** — the units the pilot confirmed leaving behind at
    /// filing (`leave=`), the decision's record: departure does not recall, delete, release or
    /// close any of them. Skipped when empty.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub left_behind: Vec<ObjId>,
    /// **Doc 50 cut KC.2 (Q-50-10)**: the picket's terms pinned when the passage was filed (or
    /// engaged from free flight): the picket reads these, not the live ones. Skipped when absent.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub terms: Option<crate::polity::PlaceTerms>,
}

impl Voyage {
    /// Schema 1; a pending passage's `seq` is `last_seq + 1`, its plan checks,
    /// names a route, carries `1..=MAX_TICKET_OCCUPANTS` occupants and an
    /// attempt of at least 1.
    ///
    /// # Errors
    ///
    /// A message naming the first invariant the document breaks.
    pub fn check(&self) -> Result<(), String> {
        if self.schema != VOYAGE_SCHEMA {
            return Err(format!("a sailing plan is schema {VOYAGE_SCHEMA}"));
        }
        if self.told > self.last_seq {
            return Err("a sailing plan tells no launch it has not burned".to_owned());
        }
        // Doc 23 cut S.2 (V5): the departure is one this hull burned.
        if let Some(departed) = &self.departed
            && (departed.seq == 0 || departed.seq > self.last_seq)
        {
            return Err("a sailing plan's departure is one it burned".to_owned());
        }
        let Some(pending) = &self.pending else {
            return Ok(());
        };
        if self.last_seq.checked_add(1) != Some(pending.seq) {
            return Err("a filed passage burns under the next sequence".to_owned());
        }
        pending.plan.check()?;
        if pending.plan.route.as_str().is_empty() {
            return Err("a filed passage names its route".to_owned());
        }
        if pending.occupants == 0 || pending.occupants > MAX_TICKET_OCCUPANTS {
            return Err(format!(
                "a filed passage carries 1 to {MAX_TICKET_OCCUPANTS} occupants"
            ));
        }
        if pending.attempt == 0 {
            return Err("a filed passage's attempt counts from 1".to_owned());
        }
        Ok(())
    }
}

/// **One hull's sailing plan, as the store holds it.**
#[derive(Clone, Copy, Debug)]
pub enum VoyageState<'a> {
    /// No document: the hull has never filed.
    Absent,
    /// The readable document.
    Present(&'a Voyage),
    /// A claimed key whose body did not read: fail closed.
    Unreadable,
}

/// **Whether a hull's sailing plan blocks a hold-, crew- or pool-changing act** (doc
/// 18 cut IC14 row 11; lead ruling L17): a pending passage is filed, or the document
/// does not read — an unreadable plan is treated as filed at every gate (fail closed),
/// in each gate's own words.
#[must_use]
pub fn voyage_blocks(w: &World, hull: ObjId) -> bool {
    voyage_dark(w, hull) || pending_of(w, hull).is_some()
}

/// Whether the hull's sailing plan is a claimed key whose body did not read (doc 18
/// cut IC14 row 11).
#[must_use]
pub fn voyage_dark(w: &World, hull: ObjId) -> bool {
    w.module_state::<TacsimStore>()
        .is_some_and(|store| matches!(store.voyage_state(hull), VoyageState::Unreadable))
}

/// The hull's pending passage, when its plan reads and one is filed.
#[must_use]
pub fn pending_of(w: &World, hull: ObjId) -> Option<&PendingVoyage> {
    match w.module_state::<TacsimStore>()?.voyage_state(hull) {
        VoyageState::Present(voyage) => voyage.pending.as_ref(),
        VoyageState::Absent | VoyageState::Unreadable => None,
    }
}

/// **Where `hull` is bound by a clearance that no step of a plan filed** (`+ship/undock`). The port runs
/// no step of her plan until she has docked there, though she still lies at her berth.
pub(crate) fn cleared_for(w: &World, hull: ObjId) -> Option<&CanonicalId> {
    pending_of(w, hull)
        .filter(|pending| pending.order.is_none())
        .map(|pending| &pending.to_venue)
}

// ---- the texts ---------------------------------------------------------------------

/// The crew hear the launch (doc 18 §2 step 11): `{name}`.
pub const LOCK_SEALS: &str = "The {name}'s lock seals. Berth clamps release; the drive lights.";
/// An intermediate boundary (§2 "Day 1/2"): `{waypoint}`, `{detail}`, `{n}`, `{m}`.
pub const BOUNDARY: &str = "{waypoint} slides past{detail}. Leg {n} of {m}.";
/// The arrival, aboard (§6): `{name}`, `{port}`.
pub const DOCKS: &str = "{name} docks at {port}.";
/// The arrival, for an absent tenant (§2 step 12): `{hhmm}`, `{name}`, `{port}`, `{gallery}`.
pub const ARRIVAL_NOTICE: &str = "{hhmm} UTC {name} docked at {port}, {gallery}.";
/// The launch verified (§6's line completed): `{burn}`, `{days}`, `{name}`, `{port}`, `{icdays}`.
pub const CLEARANCE_GRANTED: &str = "Clearance granted. {burn} t reaction mass and {days} crew-days committed; the {name} is under way for {port}, arrival in {icdays} IC days.";
/// A burn that never landed: `{port}`.
pub const CLEARANCE_LAPSED: &str =
    "The clearance for {port} lapsed before the burn; nothing was burned.";
/// The manual arm refusing a programme hull: `{name}`.
pub const MANUAL_DEPARTURE: &str =
    "The {name} flies only a passage its pilot files with +ship/undock.";
/// The manual arm refusing a lane route: `{route}`.
pub const LANE_UNPLANNED: &str =
    "Route {route} is a lane passage; it is flown only from a plan filed with +ship/undock.";
/// A held launch, told to the pilot once: `{name}`, `{port}`.
pub const LAUNCH_HELD: &str = "The {name}'s clearance for {port} is held: the passage cannot begin yet. Staff have been told.";
/// A clearance staff stood down: `{name}`, `{port}`.
pub const CLEARANCE_STOOD_DOWN: &str =
    "The {name}'s clearance for {port} was stood down by the port. Nothing burned is returned.";
/// `+ship/undock`'s reply: `{port}`, `{burn}`, `{days}`, `{icdays}`, `{hhmm}`, `{day}`.
pub const CLEARANCE_FILED: &str = "Clearance filed for {port}: the plan burns {burn} t of reaction mass and {days} crew-days; arrival in {icdays} IC days, about {hhmm} UTC {day}.";
/// Under way already: `{name}`.
pub const UNDOCK_UNDER_WAY: &str = "The {name} is already under way.";
/// Departing already: `{name}`, `{port}`.
pub const UNDOCK_CLEARED: &str =
    "The {name} already has clearance for {port}; the lock is sealing.";
/// Not aboard: `{name}`.
pub const NOT_ABOARD: &str = "You undock from aboard the {name}.";
/// Not at a berth: `{name}`.
pub const NOT_DOCKED: &str = "The {name} is not at a berth.";
/// No such destination: `{here}`, `{list}`.
pub const NO_ROUTE: &str = "No passage leaves {here} for that port; {here} clears for {list}.";
/// `via=` named no lane place (doc 19 cut A.2): `{via}`, `{list}`.
pub const VIA_UNKNOWN: &str = "No lane place is called {via}; the waypoints are {list}.";
/// `throttle=` outside its band (doc 19 cut A.2): `{min}`, `{max}`.
pub const THROTTLE_USAGE: &str =
    "throttle= is {min} to {max} permille of thrust (1000 is full thrust).";
/// `policy=` other than the two words (doc 19 cut A.2).
pub const POLICY_USAGE: &str = "policy= is fastest or cheapest.";
/// `at=` other than `now` (doc 18 cut IC11, lead ruling L8: a later hour is a queued
/// depart).
pub const AT_NOT_YET: &str =
    "+ship/undock leaves now; to leave at a later hour, queue +ship/order depart <port> at=<time>.";
/// The launch dry run refused: `{name}`, `{port}`.
pub const PORT_CLOSED: &str =
    "The {name} cannot be cleared for {port} right now. Nothing was burned.";
/// Promised goods not yet aboard: `{quote}`, `{name}`.
pub const GOODS_COMING: &str =
    "Quote #{quote}'s goods have not come aboard yet; the {name} waits for them.";
/// A sale's goods not yet out of the hold (doc 18 cut IC10, decision 14): `{quote}`,
/// `{name}`. The remedy it names is `restage_deliver`, behind `+market/accept`.
pub const GOODS_LEAVING: &str = "Quote #{quote}'s goods have not left the hold yet; the {name} waits for the hand-over (+market/accept {quote} asks for it again).";
/// A listing holds goods in the hold: `{listing}`, `{name}`.
pub const LISTING_HOLDS: &str = "Your listing #{listing} holds goods in the {name}'s hold; withdraw it, or let it lapse and be released, before you undock.";
/// **Doc 48e (48d H-09)**: a hull listed for sale, or under a live sale of her title, stays at the
/// berth she is sold from: `{name}`.
pub const HULL_ON_SALE: &str =
    "The {name} is for sale here; withdraw her listing before she undocks.";
/// Over the rail: `{name}`, `{payload}`, `{ceiling}`.
pub const OVERLOADED: &str = "The {name} carries {payload} t against a rated {ceiling} t; lighten the hold before you undock. Nothing was burned.";
/// The tank below the burn and [`MANEUVER_T`]: `{port}`, `{burn}`, `{tank}`.
pub const TANK_SHORT: &str = "The plan for {port} burns {burn} t of reaction mass and keeps 1 t for maneuvers; the tank holds {tank} t. Nothing was burned.";
/// The locker below the crew-days: `{port}`, `{days}`, `{have}`.
pub const STORES_SHORT: &str = "The passage to {port} needs {days} crew-days of stores; the locker holds {have}. Nothing was burned.";
/// **`+ship/plan`'s `Arrival:` line** (doc 54 unit DP.2), when the soonest flight takes more than is
/// aboard: the soonest that does not. `{fuel}`, `{passage}` (IC days), `{eta}`, `{burn}`, `{days}`.
pub const FUEL_FITS_ABOARD: &str = "Arrival: fuel={fuel} fits what is aboard: there in {passage} IC days{eta}, on {burn} t and {days} crew-days.";
/// **`+ship/plan`'s later arrivals**, which burn less: `{list}` of [`LATER_ROW`].
pub const LATER: &str = "Later: {list}.";
/// One of them: `{h}` real hours, `{burn}`.
pub const LATER_ROW: &str = "arrive=+{h}h burns {burn} t";
/// **The `Throttle:` line for what is aboard** (B-575), when no throttle from the landing floor fits: at
/// the throttle that comes nearest, `{throttle}`, what is `{missing}` (tonnes, crew-days, or both).
pub const THROTTLE_NONE_ABOARD: &str = "Throttle: no throttle from {min} permille fits the passage and the leg home with the tank and locker as they stand; at throttle={throttle} she is {missing} short.";
/// **The `Throttle:` line for a site destination** (doc 20 cut SM.2, the lead's
/// pre-commit item 2): the departure holds back the leg home (`SITE_HOME`), so the line
/// names the highest throttle from the destination's landing floor at which the passage
/// out and the leg home together fit: `{pools}` (`full`, or `as they stand`),
/// `{throttle}`, `{burn}` and `{home}` (tonnes out and held back), `{days}` and
/// `{home_days}` (crew-days out and held back), `{passage}` (IC days).
pub const THROTTLE_FITS_SITE: &str = "Throttle: with the tank and locker {pools}, throttle={throttle} fits the passage and the leg home: burn {burn} t and {home} t held back, {days} and {home_days} crew-days, {passage} IC days.";
/// The same when no throttle fits today but the landing floor does on a later day of
/// `+chart`'s window (the IC year `+chart <port>` scans, `chart::WINDOW_DAYS`): `{min}`
/// (the floor), `{pools}`, `{date}`, `{offset}` (IC days from now).
pub const THROTTLE_LATER_SITE: &str = "Throttle: no throttle from {min} permille fits the passage and the leg home today with the tank and locker {pools}; throttle={min} does on {date} (in {offset} IC days).";
/// The same when no day of that window fits: `{min}`, `{pools}`, `{window}` (365).
pub const THROTTLE_NONE_SITE: &str = "Throttle: no throttle from {min} permille fits the passage and the leg home with the tank and locker {pools}, today or in the next {window} IC days.";
/// The planner could not answer: `{name}` (`+ship/plan` without the last sentence).
pub const PLAN_DARK: &str = "The {name}'s passage cannot be planned right now. Nothing was burned.";
/// `+ship/plan` under way: `{name}`.
pub const PLAN_UNDER_WAY: &str = "The {name} is under way; a passage is planned at a berth.";
/// An unreadable sailing plan: `{name}`.
pub const VOYAGE_DARK: &str =
    "The {name}'s sailing papers cannot be read right now. Ask staff to look at them.";
/// The burn action is not registered on this roster.
pub const UNDOCK_UNWIRED: &str = "Clearance cannot be filed on this server.";
/// `+ship/leave` and `+ship/board` while a clearance is filed: `{name}`.
pub const LEAVE_CLEARED: &str = "The {name} has clearance; the lock is sealed.";
/// `+ship/undock` with no destination.
pub const UNDOCK_USAGE: &str = "Usage: +ship/undock <port>";
/// The last sentence `+ship/plan` drops from [`PLAN_DARK`] and ends with.
pub const NOTHING_BURNED: &str = " Nothing was burned.";
/// `+ship/plan`'s closing line.
pub const NOTHING_WRITTEN: &str = "Nothing was written.";
/// **Doc 20 cut SM.2**: the arrival at a site, aboard (§1 beat 3): `{name}`, `{port}`.
pub const SETTLES: &str = "{name} settles onto the pad at {port}.";
/// After it, to the one who commands her, with a rig in the bay that can scan: `{n}`, its slot.
pub const SETTLES_RIG: &str = "Rig {n} is in the bay: +tv/{n} scan go sends it to work.";
/// After it, to the one who commands her, with none of their rigs in the bay.
pub const SETTLES_NO_RIG: &str = "No rig of yours is in the bay, so there is nothing to work here.";
/// The arrival at a site for an absent tenant: `{hhmm}`, `{name}`, `{port}`. With the
/// stores line it is the once-per-stay short-rations notice (decision 8).
pub const SETTLED_NOTICE: &str = "{hhmm} UTC {name} settled on the pad at {port}.";
/// **The landing law refused** (D-20-3): `{port}` the site, `{body}` its body's display
/// name, `{name}` the hull, `{twr}` the thrust-to-weight in hundredths, floored.
pub const LANDING_REFUSED: &str = "{port} is on {body}: at this load and throttle the {name} lifts {twr} times her weight there, under the 1.20 a landing needs. Nothing was burned.";
/// A departure for a site whose tank cannot hold the leg home back too: `{port}`,
/// `{burn}`, `{tank}`.
pub const SITE_TANK_SHORT: &str = "The passage to {port} and the leg home burn {burn} t of reaction mass, and 1 t is kept for maneuvers; the tank holds {tank} t. Nothing was burned.";
/// A departure for a site whose locker cannot hold the leg home back too: `{port}`,
/// `{days}`, `{have}`.
pub const SITE_STORES_SHORT: &str = "The passage to {port} and the leg home need {days} crew-days of stores; the locker holds {have}. Nothing was burned.";
/// `+ship/plan`'s leg-home line for a site destination: `{port}`, `{burn}`, `{days}`,
/// `{throttle}`.
pub const SITE_HOME: &str = "Leg home from {port}: burn {burn} t, {days} crew-days at throttle={throttle}, the most in the next 30 IC days; the filing holds both back.";
/// `+ship/plan`'s leg home for a site destination with the hold full of ore (doc 20b RK-1;
/// SM.8's owed planner cargo mass): `{port}`, `{cargo}` (whole tonnes of the hold's ore room),
/// `{burn}`, `{days}`, `{throttle}`. Advice: the filing holds back [`SITE_HOME`]'s figures.
pub const SITE_HOME_LADEN: &str = "Leg home from {port} with a full hold ({cargo} t of ore): burn {burn} t, {days} crew-days at throttle={throttle}, the most in the next 30 IC days; bunker for this to come home full.";
/// The same when a full hold could not lift from the site for home: `{cargo}`, `{name}`,
/// `{port}`.
pub const SITE_HOME_LADEN_GROUNDED: &str = "With a full hold ({cargo} t of ore) the {name} could not lift from {port} for home; come home lighter.";
/// The crew hear a lift from a pad: `{name}`.
pub const LIFT_SEALS: &str = "The {name}'s lock seals. The pad drops away under the drive.";
/// `+ship/lift` with no destination.
pub const LIFT_USAGE: &str = "Usage: +ship/lift <port>";
/// **Doc 20 cut SM.2 (lead override 3)**: a departure to a site whose readiness lines are
/// not all ready: `{site}`.
pub const SITE_CLOSED: &str = "{site} is closed: its pad is not ready.";
/// **Doc 20 cut SM.3b (§4.3, D-20-7)**: a rig out on a site: `{n}`, `{site}`, `{name}`.
pub const TV_OUT: &str = "Rig {n} is out on {site}; the {name} lifts only with every rig in her bay: +tv/{n} recover brings it in.";
/// **Doc 20 cut SM.3b (D-20-7; decision 21: the refusal names a remedy that works)**: a rig
/// logged out while its hull is **not** on a site's pad — at a port, or anywhere a recover
/// cannot reach (only a staff move gets it there): `{n}`, `{where}` (`on {site}`, or `away
/// from her bay` when no site can be named), `{name}`. Under the same `DepartRefusalKind::TvOut`.
pub const TV_AWAY: &str = "Rig {n} is logged out {where}; the {name} lifts only with every rig in her bay: staff must bring it in.";
/// **Doc 32 cut CF.5 (doc 27 Q-H10)**: a detachment unit out in the field: `{unit}`, `{site}`, `{name}`.
pub const UNIT_OUT: &str = "Unit #{unit} is out on {site}; the {name} lifts only with every unit aboard: +sortie/recover brings it in.";
/// **Doc 32 cut CF.5**: a detachment unit on the ramp, going or coming: `{unit}`, `{name}`.
pub const UNIT_BUSY: &str =
    "Unit #{unit} is on the {name}'s ramp; she lifts once it is aboard or away.";
/// **Doc 32 cut CF.5 (Q-H10)**: appended to a live departure's refusal for units out: `{list}`.
pub const LEAVE_HINT: &str = " To lift without them, add leave={list}: a unit left behind stays where it stands, still yours, its log open, and nothing recalls it.";
/// **Doc 32 cut CF.5**: `leave=`'s usage.
pub const LEAVE_USAGE: &str =
    "leave= names the units to leave behind: bay slots and #units, comma-separated (leave=1,#345).";
/// **Doc 32 cut CF.5 (Q-H10)**: the filing's note when it leaves units behind: `{list}`.
pub const LEFT_BEHIND: &str =
    "Left behind by your order: {list}. They stay where they stand, still yours.";
/// **Doc 20 cut SM.3b**: a rig mid-act: `{n}`, `{doing}`, `{name}`. A rig mid-run (doc 20 cut
/// SM.7) uses it too, `{doing}` from `crate::surface::act::drilling_words` and
/// `crate::port::tv::RUN_STOP_REMEDY` appended; and (doc 20 cut SM.11) a rig working a plan,
/// `{doing}` `crate::port::tv::PLAN_DOING` with `crate::port::tv::PLAN_REMEDY` appended.
pub const TV_BUSY: &str = "Rig {n} is {doing}; the {name} lifts once it is done.";
/// **Doc 20 cut SM.3b (§4.3)**: a hopper with ore in it, the hull settled on a site's pad — where
/// both remedies work (doc 20 cut SM.8 names the unload first): `{n}`, `{t}` whole tonnes,
/// `{name}`.
pub const HOPPER_LOADED: &str = "Rig {n}'s hopper holds {t} t of ore; the {name} lifts with every hopper empty: +tv/{n} unload moves it into the hold, or +tv/{n} dump empties it onto the spoil.";
/// **A hopper with ore in it, the hull anywhere but a site's pad** (doc 20 cut SM.8; the brief's
/// reviewer finding F6 and decision R5 — SM.3b's decision 21, "the refusal names a remedy that
/// works", the reason [`TV_AWAY`] exists): at a port neither `+tv/{n} unload` (`UNLOAD_NOT_SITE`)
/// nor the dump (`DUMP_NOT_SITE`) works, and only staff make that state (an honest hull never
/// leaves a pad with a loaded hopper): `{n}`, `{t}`, `{name}`. Under the same
/// `DepartRefusalKind::HopperLoaded`.
pub const HOPPER_LOADED_AWAY: &str = "Rig {n}'s hopper holds {t} t of ore; the {name} lifts with every hopper empty: staff must empty it.";

/// **The waypoint details** (lead ruling L9: code data keyed by the lane place id,
/// so no pack version moves): the clause [`BOUNDARY`]'s `{detail}` takes.
pub const WAYPOINT_DETAILS: [(&str, &str); 1] = [(
    "kirkwood_depot",
    ": the Co-op's tank farm, a Republic picket's transponder asking for your manifest",
)];
/// **The waypoints' short words** (lead ruling L35; 18a §3's "Kirkwood astern"),
/// keyed like [`WAYPOINT_DETAILS`]; any other waypoint reads as its display name.
pub const WAYPOINT_SHORT: [(&str, &str); 1] = [("kirkwood_depot", "Kirkwood")];

// ---- the time renders (pure) ------------------------------------------------------

/// IC seconds as IC days to one decimal, truncated (`1_694_961` → `19.6`).
#[must_use]
pub(crate) fn ic_days(secs: i64) -> String {
    let tenths = secs.max(0).saturating_mul(10) / 86_400;
    format!("{}.{}", tenths / 10, tenths % 10)
}

/// Real seconds as `{h} h {m} min`, `{m} min` or `under a minute` — **the one spelling of a
/// real wall-clock span** (doc 20 cut SM.3b, the lead's ruling in its fixer round: minutes are
/// `min`, so a real span never reads as the metres doc 20's texts print as `m`). The arena's
/// match durations (`match_::record::duration_words`) and the chart's light lag
/// (`chart::lag_text`) are other quantities with their own renders.
#[must_use]
pub(crate) fn real_span(secs: i64) -> String {
    let secs = secs.max(0);
    let (hours, minutes) = (secs / 3_600, (secs % 3_600) / 60);
    if hours > 0 {
        format!("{hours} h {minutes} min")
    } else if minutes > 0 {
        format!("{minutes} min")
    } else {
        "under a minute".to_owned()
    }
}

/// The civil date of a day count since 1970-01-01 (Howard Hinnant's
/// `civil_from_days`, integer arithmetic throughout).
#[must_use]
pub(crate) fn civil_from_days(days: i64) -> (i64, i64, i64) {
    let z = days.saturating_add(719_468);
    let era = z.div_euclid(146_097);
    let doe = z.rem_euclid(146_097);
    let yoe = (doe - doe / 1_460 + doe / 36_524 - doe / 146_096) / 365;
    let doy = doe - (365 * yoe + yoe / 4 - yoe / 100);
    let mp = (5 * doy + 2) / 153;
    let day = doy - (153 * mp + 2) / 5 + 1;
    let month = if mp < 10 { mp + 3 } else { mp - 9 };
    let year = yoe
        .saturating_add(era.saturating_mul(400))
        .saturating_add(i64::from(month <= 2));
    (year, month, day)
}

/// A unix second's UTC wall time, `HH:MM`.
#[must_use]
pub(crate) fn utc_hhmm(unix: i64) -> String {
    let of_day = unix.rem_euclid(86_400);
    format!("{:02}:{:02}", of_day / 3_600, (of_day % 3_600) / 60)
}

/// The day word for `at` seen from `now` (both unix seconds, UTC): `today`,
/// `tomorrow`, or `on {YYYY-MM-DD}`.
#[must_use]
pub(crate) fn utc_day_word(now: i64, at: i64) -> String {
    let (today, then) = (now.div_euclid(86_400), at.div_euclid(86_400));
    match then.saturating_sub(today) {
        0 => "today".to_owned(),
        1 => "tomorrow".to_owned(),
        _ => {
            let (year, month, day) = civil_from_days(then);
            format!("on {year:04}-{month:02}-{day:02}")
        }
    }
}

/// The real seconds until IC instant `target`, at the world's live rate
/// (`ceil((target − now) / rate)`); `None` while the clock is stopped.
#[must_use]
pub(crate) fn real_until(w: &World, target_ic: i64) -> Option<i64> {
    let rate = i64::from(w.world_timeline().current().rate);
    if rate == 0 {
        return None;
    }
    let ic = target_ic.saturating_sub(w.world_ic_now().at).max(0);
    Some(ic.saturating_add(rate - 1) / rate)
}

/// `(hh:mm, day word)` of the real instant IC instant `target` falls at; `None`
/// while the clock is stopped.
pub(crate) fn eta(w: &World, target_ic: i64) -> Option<(String, String)> {
    let real = real_until(w, target_ic)?;
    let at = w.now().saturating_add(real);
    Some((utc_hhmm(at), utc_day_word(w.now(), at)))
}

/// A mass in kilograms as tonnes to one decimal, half up (`142_184` → `142.2`).
#[must_use]
pub(crate) fn tonnes_one_decimal(kg: u64) -> String {
    let tenths = kg.saturating_add(50) / 100;
    format!("{}.{}", tenths / 10, tenths % 10)
}

/// **A payload over its rail, in tonnes to one decimal** (doc 18 cut IC14 row 22; lead
/// ruling L18): when `kg` exceeds `ceiling_kg` the tenths round **up**, so a payload
/// over the rating never reads equal to it (181,001 kg against 181,000 reads `181.1`,
/// not `181.0`); otherwise [`tonnes_one_decimal`].
#[must_use]
pub(crate) fn tonnes_over(kg: u64, ceiling_kg: u64) -> String {
    if kg > ceiling_kg {
        let tenths = kg.div_ceil(100);
        format!("{}.{}", tenths / 10, tenths % 10)
    } else {
        tonnes_one_decimal(kg)
    }
}

// ---- lane geography ----------------------------------------------------------------

/// The lane pack's place id of world object `obj` (a reverse lookup over the
/// latched lane's placed map).
pub(crate) fn place_id_of(w: &World, obj: ObjId) -> Option<CanonicalId> {
    let store = w.module_state::<TacsimStore>()?;
    let lane = CanonicalId::new(LANE_PACK).ok()?;
    let version = store.applied_in(w, &lane)?;
    store
        .placed_in(w, &lane, version)?
        .into_iter()
        .find(|(_, placed)| *placed == obj)
        .map(|(id, _)| id)
}

/// A waypoint's [`WAYPOINT_DETAILS`] clause, or nothing.
fn waypoint_detail(w: &World, obj: ObjId) -> &'static str {
    let Some(id) = place_id_of(w, obj) else {
        return "";
    };
    WAYPOINT_DETAILS
        .iter()
        .find(|(place, _)| *place == id.as_str())
        .map_or("", |(_, detail)| detail)
}

/// A waypoint's [`WAYPOINT_SHORT`] word, else its display name.
fn waypoint_short(w: &World, obj: ObjId) -> String {
    place_id_of(w, obj)
        .and_then(|id| {
            WAYPOINT_SHORT
                .iter()
                .find(|(place, _)| *place == id.as_str())
                .map(|(_, short)| (*short).to_owned())
        })
        .unwrap_or_else(|| name_of(w, obj))
}

/// The lane's port entries with their maps.
pub(crate) fn lane_ports(w: &World) -> Vec<(&PortDef, Option<&PortMap>)> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    let Ok(lane) = CanonicalId::new(LANE_PACK) else {
        return Vec::new();
    };
    let (_, ports) = report_ports(store, w);
    ports
        .into_iter()
        .map(|(entry, def)| {
            let map = match store.port_map(&lane, &entry) {
                crate::port::PortMapState::Present(map) => Some(map),
                crate::port::PortMapState::Absent | crate::port::PortMapState::Unreadable => None,
            };
            (def, map)
        })
        .collect()
}

/// The port whose venue is `venue`: its name and its map.
pub(crate) fn port_of_venue<'a>(
    w: &'a World,
    venue: &CanonicalId,
) -> Option<(String, Option<&'a PortMap>)> {
    lane_ports(w)
        .into_iter()
        .find(|(def, _)| def.venue == *venue)
        .map(|(def, map)| (port_name(def), map))
}

/// The port whose map's domain host is `host`: its entry and map.
fn port_at_host(w: &World, host: ObjId) -> Option<(&PortDef, &PortMap)> {
    lane_ports(w).into_iter().find_map(|(def, map)| {
        let map = map?;
        (map.host == Some(host.0)).then_some((def, map))
    })
}

/// [`port_at_host`], by its name.
fn port_of_host(w: &World, host: ObjId) -> Option<(String, &PortMap)> {
    port_at_host(w, host).map(|(def, map)| (port_name(def), map))
}

/// How a passage names the `host` that it starts from or ends at: by the port there, else by its own
/// name.
fn endpoint_name(w: &World, host: ObjId) -> String {
    port_of_host(w, host).map_or_else(|| name_of(w, host), |(name, _)| name)
}

/// How the line of a passage names the end of each leg of `journey`: the port at the last, else
/// [`waypoint_short`].
pub(crate) fn leg_names(w: &World, journey: &mush_sim::CarrierJourney) -> Vec<String> {
    let destination = journey.route().endpoints().1;
    let legs = journey.route().legs().iter();
    legs.map(|leg| {
        if leg.to() == destination {
            endpoint_name(w, destination)
        } else {
            waypoint_short(w, leg.to())
        }
    })
    .collect()
}

/// The venue of the lane port `hull`'s journey ends at. [`passage_of`] has the port's name.
pub(crate) fn journey_venue(w: &World, hull: ObjId) -> Option<CanonicalId> {
    let journey = w.module_state::<mush_sim::JourneyBook>()?.get(hull)?;
    let (def, _) = port_at_host(w, journey.route().endpoints().1)?;
    Some(def.venue.clone())
}

/// A venue's player-facing port name, else the venue word.
pub(crate) fn venue_name(w: &World, venue: &CanonicalId) -> String {
    if let Some((name, _)) = port_of_venue(w, venue) {
        return name;
    }
    if let Some(cluster) = crate::space::cluster_by_id(w, venue)
        .or_else(|| crate::space::lookup_orbital_cluster(w, venue.as_str()))
    {
        return format!("{} ({})", cluster.display_name(), cluster.as_str());
    }
    venue.to_string()
}

// ---- the passage renders -----------------------------------------------------------

/// **Where a hull's passage stands** — the renders' one read (doc 18 §4.4's
/// lifecycle: departing, then under way).
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) enum Passage {
    /// A clearance is filed and the lock is sealing.
    Departing {
        /// The destination port's name.
        port: String,
    },
    /// On a journey.
    UnderWay {
        /// The destination port's name.
        port: String,
        /// The leg being flown, `min(cursor + 1, m)`.
        n: usize,
        /// The route's legs.
        m: usize,
        /// The journey's arrival instant (IC).
        arrival_at: Option<i64>,
        /// The last passed waypoint's short word, once a boundary is passed.
        astern: Option<String>,
    },
}

/// **The hull's passage**: under way when its journey is, else departing when a
/// clearance is filed, else `None`.
#[must_use]
pub(crate) fn passage_of(w: &World, hull: ObjId) -> Option<Passage> {
    if let Some(journey) = w
        .module_state::<mush_sim::JourneyBook>()
        .and_then(|book| book.get(hull))
        .filter(|journey| journey.state().is_under_way())
    {
        let legs = journey.route().legs();
        let m = legs.len();
        let cursor = usize::try_from(journey.cursor()).unwrap_or(usize::MAX);
        let n = cursor.saturating_add(1).min(m);
        let port = endpoint_name(w, journey.route().endpoints().1);
        let astern = cursor
            .checked_sub(1)
            .and_then(|last| legs.get(last))
            .map(|leg| waypoint_short(w, leg.to()));
        return Some(Passage::UnderWay {
            port,
            n,
            m,
            arrival_at: journey.arrival_at(),
            astern,
        });
    }
    pending_of(w, hull).map(|pending| Passage::Departing {
        port: venue_name(w, &pending.to_venue),
    })
}

/// The departure whose plan `journey` of `hull` flies. `None` when she flies no plan: staff sent her, or
/// diverted her.
fn flown_departure<'w>(
    w: &'w World,
    hull: ObjId,
    journey: &mush_sim::CarrierJourney,
) -> Option<&'w Departed> {
    let VoyageState::Present(voyage) = w.module_state::<TacsimStore>()?.voyage_state(hull) else {
        return None;
    };
    let departure = voyage.departed.as_ref()?;
    let span = journey.arrival_at()?.checked_sub(journey.departed().at)?;
    (span == departure.plan.as_ref()?.total_s).then_some(departure)
}

/// **The burns and the coasts of the whole voyage** that `journey` of `hull` flies: each with the IC
/// second after the departure at which it is over. `None` when she flies no plan.
fn phases_json(
    w: &World,
    hull: ObjId,
    journey: &mush_sim::CarrierJourney,
) -> Option<serde_json::Value> {
    let plan = flown_departure(w, hull, journey)?.plan.as_ref()?;
    let rows = phases(plan).into_iter();
    Some(
        rows.map(|(kind, until)| serde_json::json!({ "kind": kind, "until_ic_secs": until }))
            .collect(),
    )
}

/// How `journey` of `hull` moves by the plan that it flies ([`motion_at`]), with the departure that
/// holds the plan. A pause holds her where she is. `None` when she flies no plan: staff sent her, or diverted her.
pub(crate) fn passage_motion<'w>(
    w: &'w World,
    hull: ObjId,
    journey: &mush_sim::CarrierJourney,
) -> Option<(&'w Departed, PassageMotion)> {
    let departure = flown_departure(w, hull, journey)?;
    let plan = departure.plan.as_ref()?;
    let departed = journey.departed().at;
    // A journey that stopped, or is paused, got no further than its last advance.
    let at = match journey.state() {
        JourneyState::Cruising | JourneyState::Diverted { .. } => w.world_ic_now().at,
        JourneyState::Promoted { .. }
        | JourneyState::Arrived
        | JourneyState::Captured { .. }
        | JourneyState::Failed => journey.advanced_at().at,
    };
    let motion = motion_at(plan, at.saturating_sub(departed))?;
    Some((departure, motion))
}

/// **What `hull` does now on the plan that she flies** (doc 54 unit DP.2), in a sentence, from the phases of
/// that plan. `None` when she flies no plan, or has left the lanes.
pub(crate) fn phase_text(w: &World, hull: ObjId) -> Option<String> {
    let journey = w
        .module_state::<mush_sim::JourneyBook>()?
        .get(hull)
        .filter(|journey| journey.state().is_under_way())?;
    if ship::off_the_lanes(w, hull) {
        return None;
    }
    let plan = flown_departure(w, hull, journey)?.plan.as_ref()?;
    let departed = journey.departed().at;
    let elapsed_s = w.world_ic_now().at.saturating_sub(departed).max(0);
    let (kind, until, next) = phase_at(plan, elapsed_s)?;
    let span = real_until(w, departed.saturating_add(until)).map(real_span);
    let then = |what: &str| {
        span.as_ref()
            .map_or_else(String::new, |span| format!("{what} in {span}"))
    };
    Some(match (kind, next) {
        ("burn", Some("coast")) => format!("Burning{}.", then("; the drive goes off")),
        ("burn", _) => format!("Burning{}.", then("; she turns to brake")),
        ("coast", Some("brake")) => format!("Coasting, drive off{}.", then("; brakes")),
        ("coast", _) => "Coasting, drive off.".to_owned(),
        _ => "Braking.".to_owned(),
    })
}

/// `+ship`'s first line for a hull on passage (`{name}`, `{class}` left for the caller).
#[must_use]
pub(crate) fn ship_passage_line(w: &World, passage: &Passage) -> String {
    match passage {
        Passage::Departing { port } => SHIP_CLEARED.replace("{port}", port),
        Passage::UnderWay {
            port,
            n,
            m,
            arrival_at,
            ..
        } => {
            let remaining = arrival_at.map_or(0, |at| at.saturating_sub(w.world_ic_now().at));
            let base = SHIP_UNDER_WAY
                .replace("{port}", port)
                .replace("{n}", &n.to_string())
                .replace("{m}", &m.to_string())
                .replace("{icdays}", &ic_days(remaining));
            match arrival_at.and_then(|at| eta(w, at)) {
                Some((hhmm, day)) => base.replace("{hhmm}", &hhmm).replace("{day}", &day),
                None => base.replace(", about {hhmm} UTC {day}", ""),
            }
        }
    }
}

/// Structured passage/ETA summary for `port.trade` `ship.voyage` so HUD surfaces can
/// show destination, leg progress, live real-time countdown, and IC/UTC arrival ETA.
#[must_use]
pub(crate) fn passage_summary_json(w: &World, hull: ObjId) -> Option<serde_json::Value> {
    match passage_of(w, hull)? {
        Passage::Departing { port } => Some(serde_json::json!({
            "status": "departing",
            "destination": port,
            "progress_permille": 0,
            "arrival_ic": serde_json::Value::Null,
            "is_held": launch_held(w, hull),
            "phases": serde_json::Value::Null,
            "summary": format!("Cleared for {port} — departing"),
        })),
        Passage::UnderWay {
            port,
            n,
            m,
            arrival_at,
            astern,
        } => {
            let ic_now = w.world_ic_now().at;
            let remaining = arrival_at.map_or(0, |at| at.saturating_sub(ic_now));
            let ic_days_text = ic_days(remaining);
            let eta_real_seconds = arrival_at
                .and_then(|at| real_until(w, at))
                .and_then(|secs| u64::try_from(secs.max(0)).ok());
            let eta_utc = arrival_at
                .and_then(|at| eta(w, at))
                .map(|(hhmm, day)| format!("{hhmm} UTC {day}"));
            let journey = w
                .module_state::<mush_sim::JourneyBook>()
                .and_then(|book| book.get(hull))
                .filter(|j| j.state().is_under_way());
            let phases = journey.and_then(|journey| phases_json(w, hull, journey));
            let (origin, progress_permille) = journey.map_or((None, 0_u32), |journey| {
                let origin_name = endpoint_name(w, journey.route().endpoints().0);
                let depart_ic = journey.departed().at;
                let prog = match arrival_at {
                    Some(arr) if arr > depart_ic => {
                        let elapsed = ic_now.saturating_sub(depart_ic).max(0);
                        let total = arr.saturating_sub(depart_ic).max(1);
                        let scaled = i128::from(elapsed).saturating_mul(1_000) / i128::from(total);
                        u32::try_from(scaled.clamp(0, 1_000)).unwrap_or(0)
                    }
                    _ => 0,
                };
                (Some(origin_name), prog)
            });
            let summary = match &eta_utc {
                Some(utc) => format!("→ {port} (leg {n}/{m}) · ETA {ic_days_text}d (~{utc})"),
                None => format!("→ {port} (leg {n}/{m}) · ETA {ic_days_text}d"),
            };
            Some(serde_json::json!({
                "status": "under_way",
                "origin": origin,
                "destination": port,
                "leg": n,
                "legs": m,
                "eta_ic_days": ic_days_text,
                "eta_real_seconds": eta_real_seconds,
                "eta_utc": eta_utc,
                // Off the lanes her journey is paused, and its arrival moves back with the clock.
                "arrival_ic": arrival_at.filter(|_| !ship::off_the_lanes(w, hull)),
                "is_held": false,
                "progress_permille": progress_permille,
                "phases": phases,
                "astern": astern,
                "summary": summary,
            }))
        }
    }
}

/// The hull room's status line for a hull on passage (`{name}`, `{mark}` left
/// for the caller).
#[must_use]
pub(crate) fn status_passage_line(w: &World, passage: &Passage) -> String {
    match passage {
        Passage::Departing { port } => STATUS_CLEARED.replace("{port}", port),
        Passage::UnderWay {
            n,
            m,
            arrival_at,
            astern,
            ..
        } => {
            let astern = astern
                .as_ref()
                .map_or_else(String::new, |short| format!(", {short} astern"));
            let base = STATUS_UNDER_WAY
                .replace("{n}", &n.to_string())
                .replace("{m}", &m.to_string())
                .replace("{astern}", &astern);
            match arrival_at.and_then(|at| eta(w, at)) {
                Some((hhmm, _)) => base.replace("{hhmm}", &hhmm),
                None => base.replace("{hhmm} UTC", "unknown"),
            }
        }
    }
}

// ---- the narration (the carrier hooks and the launch) ------------------------------

/// Every walkable room of a programme hull: its template rooms but the store,
/// which no exit reaches.
pub(crate) fn walkable_rooms(view: &HullView<'_>) -> Vec<ObjId> {
    let store = view.stowage();
    view.row
        .rooms
        .values()
        .map(|obj| ObjId(*obj))
        .filter(|room| Some(*room) != store)
        .collect()
}

/// Send one unattributed line to every walkable room of `hull` (a programme
/// hull; nothing otherwise).
pub(crate) fn narrate_hull(ctx: &mut Ctx<'_>, hull: ObjId, text: &str) {
    let rooms = match hull_view(ctx.w, hull) {
        Some(view) => walkable_rooms(&view),
        None => return,
    };
    for room in rooms {
        ctx.out.to_room_from(
            room,
            Vec::new(),
            hull,
            mush_proto::OutputEvent::Narrative {
                kind: mush_proto::NarrativeKind::Emit,
                actor: None,
                text: mush_proto::RichText::new().text(text.to_owned()),
            },
        );
    }
}

/// [`BOUNDARY`] for a live boundary: the place just reached (`legs[reached − 1]`),
/// its detail, and the leg now flown (`reached + 1` of `m`). `None` past the route.
#[must_use]
pub(crate) fn boundary_line(
    w: &World,
    journey: &mush_sim::CarrierJourney,
    reached: u32,
) -> Option<String> {
    let legs = journey.route().legs();
    let index = usize::try_from(reached).ok()?.checked_sub(1)?;
    let place = legs.get(index)?.to();
    Some(
        BOUNDARY
            .replace("{waypoint}", &name_of(w, place))
            .replace("{detail}", waypoint_detail(w, place))
            .replace("{n}", &reached.saturating_add(1).to_string())
            .replace("{m}", &legs.len().to_string()),
    )
}

/// Tell the one who commands `hull`, when they are aboard, what they have to work with at the site
/// where she landed: their first rig, or an empty bay. Nobody else hears of their rigs. Nothing for a
/// ship without a bay, and for vehicles without a scanner.
pub(crate) fn tell_landed_rig(ctx: &mut Ctx<'_>, hull: ObjId) {
    let w = &*ctx.w;
    // A docked ship of an organization has no holder of her helm: the one who flew her here has it.
    let flown_by = || match w.module_state::<TacsimStore>()?.voyage_state(hull) {
        VoyageState::Present(voyage) => voyage.departed.as_ref().map(|passage| passage.pilot),
        VoyageState::Absent | VoyageState::Unreadable => None,
    };
    // `+tv/<n>` acts on the ship of the reader's own helm.
    let Some(pilot) = crate::port::coop::helm_holder(w, hull)
        .or_else(flown_by)
        .filter(|pilot| {
            aboard(w, hull, *pilot)
                && crate::port::coop::helm_of(w, *pilot).is_some_and(|helm| helm.hull == hull)
        })
    else {
        return;
    };
    let Some(view) = hull_view(w, hull).filter(|view| view.bay().is_some()) else {
        return;
    };
    let mut rigs = crate::surface::act::operator_rigs(w, pilot);
    rigs.retain(|rig| crate::port::tv::in_bay_of(w, &view, rig.tv));
    let line = if rigs.is_empty() {
        SETTLES_NO_RIG.to_owned()
    } else if let Some(rig) = rigs
        .iter()
        .find(|rig| crate::surface::act::rig_scanner_id(w, rig.tv).is_some())
    {
        SETTLES_RIG.replace("{n}", &rig.slot.to_string())
    } else {
        return;
    };
    ctx.out.sys_to_actor(pilot, "tacsim", line);
}

/// [`DOCKS`] and [`ARRIVAL_NOTICE`] (without its time) for a hull's arrival: the
/// destination port's name and its gallery.
#[must_use]
pub(crate) fn arrival_lines(w: &World, journey: &mush_sim::CarrierJourney) -> (String, String) {
    let hull = journey.root();
    let name = name_of(w, hull);
    let destination = journey.route().endpoints().1;
    // Doc 20 cut SM.2 (§1 beat 3): a site's pad — the hull settles, and the stores line
    // (computed world-only from the filing's arrival row; at arrival the effective
    // stores equal the row's locker) follows. The notice is the once-per-stay
    // short-rations notice (decision 8).
    let site = lane_ports(w).into_iter().find_map(|(def, map)| {
        let map = map?;
        (def.site.is_some() && map.host == Some(destination.0)).then(|| port_name(def))
    });
    if let Some(port) = site {
        let stores = match w
            .module_state::<TacsimStore>()
            .map_or(VoyageState::Absent, |store| store.voyage_state(hull))
        {
            // Read at the landing instant itself: the hook may run a tick past it, and
            // nothing of the stay is owed yet (⌈0⌉ days), so the figure is the row's locker.
            VoyageState::Present(voyage) => voyage.arrival.as_ref().and_then(|row| {
                let since = journey.arrival_at()?;
                crate::port::site::stores_line(
                    w,
                    row.locker,
                    row.souls,
                    row.home_crew_days,
                    since,
                    since,
                )
            }),
            VoyageState::Absent | VoyageState::Unreadable => None,
        };
        let tail = stores.map_or_else(String::new, |line| format!(" {line}"));
        let settles = format!(
            "{}{tail}",
            SETTLES.replace("{name}", &name).replace("{port}", &port)
        );
        let notice = format!(
            "{}{tail}",
            SETTLED_NOTICE
                .replace("{name}", &name)
                .replace("{port}", &port)
        );
        return (settles, notice);
    }
    let (port, gallery) = match port_of_host(w, destination) {
        Some((port, map)) => (
            port,
            map.presentation
                .map_or_else(String::new, |g| name_of(w, ObjId(g))),
        ),
        None => (name_of(w, destination), String::new()),
    };
    let docks = DOCKS.replace("{name}", &name).replace("{port}", &port);
    let notice = ARRIVAL_NOTICE
        .replace("{name}", &name)
        .replace("{port}", &port)
        .replace("{gallery}", &gallery);
    (docks, notice)
}

/// `{HH:MM} UTC ` for a notice queued now.
#[must_use]
pub(crate) fn utc_prefix(w: &World) -> String {
    format!("{} UTC ", utc_hhmm(w.now()))
}

/// Queue `line` for the hull's tenant when they are not connected (lead ruling
/// L24: a connected pilot is aboard and hears the narration). Cut IC13: the tenant
/// is whoever commands her, a graduate title holder included (`helm_holder`).
pub(crate) fn tell_absent_tenant(ctx: &mut Ctx<'_>, hull: ObjId, line: &str) {
    let Some(tenant) = crate::port::coop::helm_holder(ctx.w, hull) else {
        return;
    };
    if !ctx.w.is_connected(tenant) || !ctx.w.has_live_conns(tenant) {
        queue_notice(ctx, tenant, line);
    }
}

// ---- the goods-not-yet-aboard rule (lead ruling L13) ------------------------------

/// What promised matter holds a hull at its berth.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Pending {
    /// An accepted quote whose goods are owed into the hold.
    Quote(QuoteId),
    /// A hold-backed listing whose stock sits in the hold, live or lapsed.
    Listing(ListingId),
    /// Doc 18 cut IC10: a sale into a bid whose goods have not yet left the hold.
    Sale(QuoteId),
}

/// **Goods not yet aboard** (lead ruling L13; mush-market unchanged, reviewer F9),
/// the lowest id first: (1) a quote whose paid lot is bound for `hold`, not
/// settled, whose contract stands non-terminal in the economy's book and whose
/// matter has not landed (a Draw not yet drawn, or a hold-backed consume, which
/// lands with its settlement); then (2) a hold-backed listing whose matter sits in
/// `hold`, live or lapsed. Both `+ship/undock` and IC11's depart ask this one
/// function.
///
/// **Doc 18 cut IC10 (decision 14)** adds the mirror of the first rule: (0) a sale
/// into a bid out of `hold` — activated, unsettled, its contract non-terminal, inside
/// its cutoff `draw_by` (past it the leg is never offered, so nothing can leave and
/// the hull is not held), and whose `inventory.transferred` marker inventory's mirror
/// has not seen — holds the hull too ([`Pending::Sale`]): the burn's payload and the
/// hold must not change under a filed passage. After a landing the hull waits at most
/// one inventory sweep for the mirror.
#[must_use]
pub(crate) fn goods_pending_aboard(w: &World, hold: EndpointRef) -> Option<Pending> {
    let market = w.module_state::<MarketStore>()?;
    let economy = w.module_state::<EconomyStore>();
    let mirror = w.module_state::<mush_inventory::InventoryStore>();
    let marker_seen = |marker: Option<&smol_str::SmolStr>| {
        marker.is_some_and(|m| mirror.is_some_and(|s| s.marker(m).is_some()))
    };
    for quote in market.quotes() {
        let Some(lot) = &quote.lot else {
            continue;
        };
        // ---- (0) doc 18 cut IC10: a sale's goods still leaving this hold ----
        if lot.kind == PaidKind::Deliver
            && lot.source.vault() == hold.vault()
            && quote.activated
            && quote.settled.is_none()
            && lot.draw_by.is_some_and(|by| w.now() <= by)
            && !marker_seen(lot.marker.as_ref())
            && quote.contract.is_some_and(|contract| {
                economy
                    .and_then(|e| {
                        e.snapshot()
                            .contract(contract)
                            .map(|c| !c.state.is_terminal())
                    })
                    .unwrap_or(false)
            })
        {
            return Some(Pending::Sale(quote.id));
        }
        if lot.destination.vault() != hold.vault() || quote.settled.is_some() {
            continue;
        }
        let Some(contract) = quote.contract else {
            continue;
        };
        let standing = economy
            .and_then(|e| {
                e.snapshot()
                    .contract(contract)
                    .map(|c| !c.state.is_terminal())
            })
            .unwrap_or(false);
        if !standing {
            continue;
        }
        let landed = match lot.kind {
            PaidKind::Draw => quote.drawn_at.is_some(),
            PaidKind::Hold => false,
            // A sale's destination is the house's ungoverned storefront, so it never
            // matches a hold in practice; read the same mirror all the same.
            PaidKind::Deliver => marker_seen(lot.marker.as_ref()),
        };
        if !landed {
            return Some(Pending::Quote(quote.id));
        }
    }
    market
        .lot_listings()
        .find_map(|listing| match market.lot_matter(listing) {
            Some(LotMatter::Hold { endpoint, .. }) if endpoint.vault() == hold.vault() => {
                Some(Pending::Listing(listing.id))
            }
            Some(LotMatter::Hold { .. } | LotMatter::Draw { .. }) | None => None,
        })
}

// ---- planning --------------------------------------------------------------------

/// **How a passage is to be flown** (doc 19 cut A.2, D-19-9, D-19-13): the
/// throttle, the route policy and a waypoint the route must call at. The
/// defaults are full thrust, the fastest listed route and no waypoint — the
/// slice's passage exactly.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PassageOptions {
    /// Permille of the hull's thrust (`MIN_THROTTLE_PERMILLE..=MAX_THROTTLE_PERMILLE`).
    pub throttle_permille: u32,
    /// Which listed route to keep.
    pub policy: RoutePolicy,
    /// The lane place the route must call at before its destination.
    pub via: Option<CanonicalId>,
    /// **Doc 32 cut CF.5 (Q-H10)**: the units a live departure confirms leaving behind.
    pub leave: LeaveBehind,
    /// The arrival or the fuel that was named (doc 54 unit DP.2); the soonest arrival without one.
    pub aim: Aim,
}

impl Default for PassageOptions {
    fn default() -> PassageOptions {
        PassageOptions {
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
            policy: RoutePolicy::default(),
            via: None,
            leave: LeaveBehind::default(),
            aim: Aim::default(),
        }
    }
}

impl PassageOptions {
    /// A queued depart's options: its throttle when it names one, its waypoint, its aim, and
    /// the fastest route (the queue's policy).
    #[must_use]
    pub fn for_order(
        throttle_permille: Option<u32>,
        via: Option<CanonicalId>,
        aim: Aim,
    ) -> PassageOptions {
        PassageOptions {
            throttle_permille: throttle_permille.unwrap_or(DEFAULT_THROTTLE_PERMILLE),
            policy: RoutePolicy::default(),
            via,
            leave: LeaveBehind::default(),
            aim,
        }
    }
}

/// [`THROTTLE_USAGE`] with the band filled in.
pub(crate) fn throttle_usage() -> String {
    THROTTLE_USAGE
        .replace("{min}", &MIN_THROTTLE_PERMILLE.to_string())
        .replace("{max}", &MAX_THROTTLE_PERMILLE.to_string())
}

/// `throttle=`'s value: a whole permille in the band.
///
/// # Errors
///
/// [`throttle_usage`].
pub(crate) fn parse_throttle(text: &str) -> Result<u32, String> {
    let permille: u32 = text.trim().parse().map_err(|_| throttle_usage())?;
    if !(MIN_THROTTLE_PERMILLE..=MAX_THROTTLE_PERMILLE).contains(&permille) {
        return Err(throttle_usage());
    }
    Ok(permille)
}

/// **A lane place by its id or a prefix of its label** (doc 19 cut A.2's `via=`),
/// over the latched lane's `location` entries.
///
/// # Errors
///
/// [`VIA_UNKNOWN`] naming the places, or the layer's own absence.
pub(crate) fn match_waypoint(w: &World, text: &str) -> Result<CanonicalId, String> {
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| "the layer's state is absent".to_owned())?;
    let (pack, _) = report_ports(store, w);
    let pack = pack.ok_or_else(|| "no lane pack is loaded".to_owned())?;
    let places: Vec<(&CanonicalId, &crate::pack::LocationDef)> = pack
        .entries()
        .iter()
        .filter_map(|(id, entry)| match entry {
            crate::pack::PackEntry::Location(def) => Some((id, def)),
            _ => None,
        })
        .collect();
    let lower = text.trim().to_lowercase();
    let found = (!lower.is_empty())
        .then(|| {
            places
                .iter()
                .find(|(id, _)| id.as_str().eq_ignore_ascii_case(&lower))
                .or_else(|| {
                    places
                        .iter()
                        .find(|(_, def)| def.label.to_lowercase().starts_with(&lower))
                })
        })
        .flatten();
    match found {
        Some((id, _)) => Ok((*id).clone()),
        None => {
            let list: Vec<String> = places.iter().map(|(_, def)| def.label.clone()).collect();
            Err(VIA_UNKNOWN
                .replace("{via}", text.trim())
                .replace("{list}", &list.join(", ")))
        }
    }
}

/// A lane place's label, for a line that names a waypoint; the id when the
/// lane does not know it.
pub(crate) fn waypoint_label(w: &World, place: &CanonicalId) -> String {
    let label = w
        .module_state::<TacsimStore>()
        .and_then(|store| report_ports(store, w).0)
        .and_then(|pack| match pack.entry(place) {
            Some(crate::pack::PackEntry::Location(def)) => Some(def.label.clone()),
            _ => None,
        });
    label.unwrap_or_else(|| place.to_string())
}

/// The parsed arguments of `+ship/plan` and `+ship/undock`.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
struct PlanArgs {
    /// The destination word (a routes key, or a prefix of the port's name).
    word: Option<String>,
    /// `throttle=<permille>`.
    throttle: Option<u32>,
    /// `policy=fastest|cheapest`.
    policy: Option<RoutePolicy>,
    /// `via=<place>`, unresolved.
    via: Option<String>,
    /// `leave=<units>` (doc 32 cut CF.5).
    leave: Option<LeaveBehind>,
    /// `arrive=` (doc 54 unit DP.2), unresolved.
    arrive: Option<String>,
    /// `fuel=`.
    fuel_t: Option<u64>,
}

/// The arguments `+ship/plan` and `+ship/undock` take: a destination word (a
/// routes key, or a prefix of the destination port's name), `at=now`, and since
/// doc 19 cut A.2 `throttle=<permille>`, `policy=fastest|cheapest` and
/// `via=<place>`; since doc 54 unit DP.2 `arrive=` and `fuel=`, never with a policy.
fn parse_args(raw: &str) -> Result<PlanArgs, CmdError> {
    let mut args = PlanArgs::default();
    let mut words: Vec<&str> = Vec::new();
    for token in raw.split_whitespace() {
        let lower = token.to_ascii_lowercase();
        if let Some(via) = token.get(4..).filter(|_| lower.starts_with("via=")) {
            if args.via.is_some() || via.is_empty() {
                return Err(CmdError::msg(
                    VIA_UNKNOWN
                        .replace("{via}", via)
                        .replace("{list}", "the lane's places"),
                ));
            }
            args.via = Some(via.to_owned());
            continue;
        }
        if let Some(value) = lower.strip_prefix("throttle=") {
            if args.throttle.is_some() {
                return Err(CmdError::msg(throttle_usage()));
            }
            args.throttle = Some(parse_throttle(value).map_err(CmdError::msg)?);
            continue;
        }
        if let Some(value) = lower.strip_prefix("policy=") {
            let policy = RoutePolicy::parse(value).ok_or_else(|| CmdError::msg(POLICY_USAGE))?;
            if args.policy.is_some() {
                return Err(CmdError::msg(POLICY_USAGE));
            }
            args.policy = Some(policy);
            continue;
        }
        if let Some(value) = lower.strip_prefix("arrive=") {
            if args.arrive.replace(value.to_owned()).is_some() {
                return Err(CmdError::msg(aim::BAD_ARRIVE));
            }
            continue;
        }
        if let Some(value) = lower.strip_prefix("fuel=") {
            let fuel = aim::parse_fuel(value).map_err(CmdError::msg)?;
            if args.fuel_t.replace(fuel).is_some() {
                return Err(CmdError::msg(aim::BAD_FUEL));
            }
            continue;
        }
        if let Some(value) = lower.strip_prefix("leave=") {
            if args.leave.is_some() {
                return Err(CmdError::msg(LEAVE_USAGE));
            }
            args.leave = Some(LeaveBehind::parse(value).map_err(CmdError::msg)?);
            continue;
        }
        if let Some(at) = lower.strip_prefix("at=") {
            if at != "now" {
                return Err(CmdError::msg(AT_NOT_YET));
            }
            continue;
        }
        words.push(token);
    }
    if args.policy.is_some() && (args.arrive.is_some() || args.fuel_t.is_some()) {
        return Err(CmdError::msg(aim::NO_POLICY));
    }
    args.word = (!words.is_empty()).then(|| words.join(" "));
    Ok(args)
}

/// The options the parsed arguments ask for, the waypoint resolved against the
/// lane.
fn options_of(w: &World, args: &PlanArgs) -> Result<PassageOptions, CmdError> {
    let via = match &args.via {
        Some(text) => Some(match_waypoint(w, text).map_err(CmdError::msg)?),
        None => None,
    };
    Ok(PassageOptions {
        throttle_permille: args.throttle.unwrap_or(DEFAULT_THROTTLE_PERMILLE),
        policy: args.policy.unwrap_or_default(),
        via,
        leave: args.leave.clone().unwrap_or_default(),
        aim: Aim::parse(w, args.arrive.as_deref(), args.fuel_t, w.now()).map_err(CmdError::msg)?,
    })
}

/// The basis flown under `options`: now, where an hour or a limit that cannot be kept is refused, or as
/// a queued departure at real second `queued_utc`, where it gives way to what is aboard.
pub(crate) fn apply_options(
    w: &World,
    mut basis: Basis,
    options: &PassageOptions,
    queued_utc: Option<i64>,
) -> Basis {
    basis.spec.drive.throttle_permille = options.throttle_permille;
    basis.policy = options.policy;
    basis.via = options.via.clone();
    basis.asked = options.aim.asked(w, queued_utc.unwrap_or(w.now()));
    basis.is_queued = queued_utc.is_some();
    basis
}

/// One destination a berth clears for: its venue word, its port name and its
/// route list (D-18-47).
#[derive(Clone, Debug)]
pub(crate) struct Destination {
    pub(crate) venue: CanonicalId,
    pub(crate) port: String,
    pub(crate) routes: Vec<CanonicalId>,
}

/// The destinations `def` clears for, in its `routes` map order.
pub(crate) fn destinations(w: &World, def: &PortDef) -> Vec<Destination> {
    def.routes
        .iter()
        .map(|(venue, routes)| Destination {
            venue: venue.clone(),
            port: venue_name(w, venue),
            routes: routes.clone(),
        })
        .collect()
}

/// The destination `word` names: a routes key, case-insensitively, or a
/// case-insensitive prefix of its port's name.
pub(crate) fn match_destination<'d>(
    dests: &'d [Destination],
    word: &str,
) -> Option<&'d Destination> {
    let word = word.trim().to_lowercase();
    if word.is_empty() {
        return None;
    }
    dests
        .iter()
        .find(|d| d.venue.as_str().eq_ignore_ascii_case(&word))
        .or_else(|| {
            dests
                .iter()
                .find(|d| d.port.to_lowercase().starts_with(&word))
        })
}

/// **What a passage from the berth to `word` takes** (doc 39 cut IN.10, the house ferry's dry
/// run): the fuel that must be aboard, tonnes, the burn with what is kept for maneuvers, and the crew-days for
/// `souls`, planned on the hull as she stands — `+ship/plan`'s planner, nothing written.
///
/// # Errors
///
/// The hull is not docked, the port does not clear for `word`, or the planner refuses.
pub(crate) fn passage_needs(
    ctx: &Ctx<'_>,
    hull: ObjId,
    word: &str,
    souls: u32,
) -> Result<(u64, u32), String> {
    let w: &World = ctx.w;
    let view = hull_view(w, hull).ok_or("the hull has no view")?;
    let Berth::Docked { def, .. } = berth_of(w, hull) else {
        return Err("the hull is not docked".to_owned());
    };
    let dests = destinations(w, def);
    let dest = match_destination(&dests, word).ok_or("the port does not clear for there")?;
    let basis = basis(ctx, &view, souls)?;
    let plan = plan_on(w, &basis, &dest.routes).map_err(|e| e.to_string())?;
    Ok((plan.burn_t.saturating_add(basis.maneuver_t), plan.crew_days))
}

/// **[`passage_needs`] with `extra_kg` more payload aboard** (doc 48 unit EX.10): a hauling
/// house's dry run of a lot it has not bought yet.
///
/// # Errors
///
/// As [`passage_needs`].
pub(crate) fn passage_needs_laden(
    ctx: &Ctx<'_>,
    hull: ObjId,
    word: &str,
    souls: u32,
    extra_kg: u64,
    via: Option<&CanonicalId>,
) -> Result<(u64, u32), String> {
    let w: &World = ctx.w;
    let view = hull_view(w, hull).ok_or("the hull has no view")?;
    let Berth::Docked { def, .. } = berth_of(w, hull) else {
        return Err("the hull is not docked".to_owned());
    };
    let dests = destinations(w, def);
    let dest = match_destination(&dests, word).ok_or("the port does not clear for there")?;
    let mut basis = basis(ctx, &view, souls)?;
    basis.payload = basis.payload.saturating_add(extra_kg);
    basis.via = via.cloned();
    let plan = plan_on(w, &basis, &dest.routes).map_err(|e| e.to_string())?;
    Ok((plan.burn_t.saturating_add(basis.maneuver_t), plan.crew_days))
}

/// **The destination a queued depart names, exactly** (doc 18 cut IC14 row 25): the
/// routes key equal to the stored canonical venue word, case-sensitively — never the
/// live verb's prefix fallback, so a stored word that is only a prefix of a port's name
/// (a plan written before a port was renamed, or a hand-edited one) resolves to
/// nothing and holds `NO_ROUTE` rather than flying somewhere else.
fn match_destination_exact<'d>(dests: &'d [Destination], word: &str) -> Option<&'d Destination> {
    dests.iter().find(|d| d.venue.as_str() == word)
}

/// [`NO_ROUTE`] for a berth.
fn no_route(here: &str, dests: &[Destination]) -> String {
    let list: Vec<&str> = dests.iter().map(|d| d.port.as_str()).collect();
    NO_ROUTE
        .replace("{here}", here)
        .replace("{list}", &list.join(", "))
}

/// Everybody aboard, and `captain`, who counts as aboard while they plan ashore. Seated operators are
/// counted by the same current containment.
pub(crate) fn souls_with(w: &World, view: &HullView<'_>, captain: ObjId) -> u32 {
    view.airlock()
        .map_or(0, |airlock| occupants(w, airlock))
        .saturating_add(u32::from(!aboard(w, view.hull(), captain)))
}

/// The persons `Interior`-placed in `airlock` (lead ruling L12).
pub(crate) fn occupants(w: &World, airlock: ObjId) -> u32 {
    u32::try_from(souls_aboard(w, airlock).len()).unwrap_or(u32::MAX)
}

/// Current people in this carrier's bounded subtree, including operators in
/// rigs in its bay. Employment and boarding history do not supply presence.
pub(crate) fn souls_aboard(w: &World, airlock: ObjId) -> Vec<ObjId> {
    let Some(st) = w.module_state::<SpatialState>() else {
        return Vec::new();
    };
    let root = match st.spaces.get(&airlock).map(|s| &s.anchor) {
        Some(mush_sim::SpaceAnchor::MovingObject { host }) => *host,
        _ => airlock,
    };
    let mut people = std::collections::BTreeSet::new();
    for node in st.subtree_truncated(root, mush_sim::journey::MAX_CARRIER_SUBTREE) {
        if w.get(node).is_some_and(|o| o.kind.is_actor()) {
            people.insert(node);
        }
        // Ordinary walkers need no placement record. Their current room
        // contents count just as a seated operator's placement does.
        if let Some(space) = st.spaces.get(&node) {
            for room in std::iter::once(&space.object).chain(space.rooms.iter()) {
                if let Some(room) = w.get(*room) {
                    people.extend(
                        room.contents
                            .iter()
                            .copied()
                            .filter(|o| w.get(*o).is_some_and(|o| o.kind.is_actor())),
                    );
                }
            }
        }
    }
    people
        .into_iter()
        .filter(|obj| {
            if root == airlock {
                matches!(st.parent_of(*obj),SpatialParent::Interior{space,..} if space==airlock)
            } else {
                crate::detachment::planning::projection::physically_aboard(w, *obj, root)
            }
        })
        .collect()
}

/// Current physical containment, including nested unit consoles. Yard dispatchers
/// retain their existing special case; callers still establish the actual helm.
pub(crate) fn aboard(w: &World, hull: ObjId, person: ObjId) -> bool {
    if crate::port::yard::is_dispatcher_of(w, hull, person) {
        return true;
    }
    // Doc 41 cut RS.6b: and a recovery house's dispatcher, aboard its house's own hulls.
    if crate::port::house::is_dispatcher_of(w, hull, person) {
        return true;
    }
    // Doc 39 cut IN.10 (Q-39-34): a house's DARK helm is aboard the hull its ferry sails,
    // wherever it stands (the dispatcher's precedent).
    if crate::port::pools::ferry_hull(w, person) == Some(hull) {
        return true;
    }
    // Doc 48 unit EX.10: and a hauling house's helm, aboard the hull it sails.
    if crate::port::hauler::hauler_hull(w, person) == Some(hull) {
        return true;
    }
    if hull_view(w, hull).and_then(|view| view.airlock()).is_none() {
        return false;
    }
    crate::detachment::planning::projection::physically_aboard(w, person, hull)
}

/// What a passage is planned on: everything read from the world at the berth.
#[derive(Clone, Debug)]
pub(crate) struct Basis {
    /// The latched lane version.
    pub(crate) version: u32,
    /// The hull's unit definition digest (L34).
    pub(crate) digest: DefinitionDigest,
    /// The hull spec (drive, dry mass, allowance, accepted goods).
    pub(crate) spec: HullSpec,
    /// The hold vault.
    pub(crate) vault: VaultId,
    /// Souls aboard.
    pub(crate) occupants: u32,
    /// The payload, kilograms: the hold's and, since doc 20 cut SM.3a, the bay's
    /// rigs ([`Basis::carried`]).
    pub(crate) payload: u64,
    /// **Doc 20 cut SM.3a**: the rigs in the hull's bay, as the payload counts them.
    pub(crate) carried: Vec<crate::port::passage::CarriedRig>,
    /// The propellant pool, tonnes.
    pub(crate) tank: u64,
    /// What of it is held for a haul aboard (doc 50b item 7).
    pub(crate) held: u64,
    /// What of it stays aboard for maneuvers ([`PortDef::maneuver_t`]).
    pub(crate) maneuver_t: u64,
    /// The provisions pool, crew-days.
    pub(crate) locker: u64,
    /// The IC second the plan departs at.
    pub(crate) depart_ic: i64,
    /// Which listed route to keep (doc 19 cut A.2, D-19-13).
    pub(crate) policy: RoutePolicy,
    /// A waypoint the route must call at, when the captain named one.
    pub(crate) via: Option<CanonicalId>,
    /// The arrival or the fuel that the captain named. A reader that moves the plan to another day, or
    /// flies it home, takes it off.
    pub(crate) asked: Option<AskedPassage>,
    /// Whether what is `asked` gives way to the tank and the locker, as in a queued departure.
    pub(crate) is_queued: bool,
}

impl Basis {
    /// The reaction mass that a burn may take, tonnes: what is held for a haul stays aboard, and so does
    /// what is kept for maneuvers.
    pub(crate) fn free_tank(&self) -> u64 {
        self.tank.saturating_sub(self.kept())
    }

    /// The reaction mass aboard that no burn may take, tonnes.
    pub(crate) fn kept(&self) -> u64 {
        self.held.saturating_add(self.maneuver_t)
    }

    /// The reaction mass aboard that no haul claims, tonnes.
    fn own_tank(&self) -> u64 {
        self.tank.saturating_sub(self.held)
    }

    /// The same passage with the soonest arrival.
    fn unasked(&self) -> Basis {
        Basis {
            asked: None,
            ..self.clone()
        }
    }

    /// A `line` that says what the tank holds.
    fn told_tank(&self, line: &str) -> String {
        let own = self.own_tank();
        if self.held == 0 {
            return line.replace("{tank}", &own.to_string());
        }
        line.replace("{tank} t", &format!("{own} t that no haul claims"))
    }
}

/// **What the rigs in `view`'s bay weigh** (doc 20 cut SM.3a; §4.3, D-20-7): the
/// rows [`crate::port::vehicle::carried_rigs`] lists and their weight through
/// [`crate::port::passage::carried_kg`], each hopper read through
/// [`crate::port_tick::read_held`]. A hull with no bay carries nothing.
///
/// # Errors
///
/// A rig that cannot be described, or a hopper that will not read.
pub(crate) fn carried_of(
    ctx: &impl Reads,
    view: &HullView<'_>,
) -> Result<(Vec<crate::port::passage::CarriedRig>, u64), String> {
    carried_of_with(ctx.world(), view, &|endpoint, good| {
        // Doc 48e (48c #6): the planner weighs what the hold holds, lots and all.
        crate::port_tick::read_held(ctx, endpoint, good)
    })
}

/// **[`carried_of`] over any pool reader** (doc 20 cut SM.9; the brief's 3.5.0, decision D5):
/// the same body with `read` in place of the command's `read_pool`, every error text identical,
/// so a feed query (a `HookReadContext`, whose pool reads are `read_pool_in`) weighs the rigs as
/// a command does.
///
/// # Errors
///
/// [`carried_of`]'s.
pub(crate) fn carried_of_with(
    w: &World,
    view: &HullView<'_>,
    read: &dyn Fn(EndpointRef, &CanonicalId) -> Result<u64, crate::port_tick::PoolReadError>,
) -> Result<(Vec<crate::port::passage::CarriedRig>, u64), String> {
    let goods = w
        .module_state::<TacsimStore>()
        .and_then(TacsimStore::goods)
        .ok_or_else(|| "the goods table is not loaded".to_owned())?;
    let rigs = crate::port::vehicle::carried_rigs(w, view, goods)?;
    let kg = crate::port::passage::carried_kg(goods, &rigs, |hopper, good| {
        read(EndpointRef(VaultId(hopper)), good).map_err(|error| PlanError::Unreadable {
            what: format!("a hopper's {good} ({error:?})"),
        })
    })
    .map_err(|e| e.to_string())?;
    Ok((rigs, kg))
}

/// **The basis of a passage of a `unit` with nothing aboard but `hold_kg` of cargo and one soul** (doc 54
/// unit DP.1): no ship is read. `None` for a unit that flies nowhere.
pub(crate) fn basis_of_unit(w: &World, unit: &CanonicalId, hold_kg: u64) -> Option<Basis> {
    let store = w.module_state::<TacsimStore>()?;
    let (digest, spec) = hull_spec_of(store.definitions(), store.goods()?, unit).ok()?;
    let (pack, _) = report_ports(store, w);
    Some(Basis {
        version: pack?.manifest().version(),
        digest,
        payload: hold_kg.checked_add(u64::from(spec.allowance_kg))?,
        spec,
        vault: VaultId(0),
        occupants: 1,
        carried: Vec::new(),
        tank: 0,
        held: 0,
        maneuver_t: MANEUVER_T,
        locker: 0,
        depart_ic: w.world_ic_now().at,
        policy: RoutePolicy::default(),
        via: None,
        asked: None,
        is_queued: false,
    })
}

/// Read the basis of a passage for `view`'s hull, `occupants` souls aboard.
///
/// Doc 20 cut SM.3a: the hull's **own** unit (`HullView::unit`, the Dray-P on a
/// refitted hull) is planned, and the payload adds the rigs in its bay
/// ([`carried_of`]). A hull whose unit record boot held plans nothing
/// (`PlanError::Unreadable`; reviewer F6).
pub(crate) fn basis(
    ctx: &impl Reads,
    view: &HullView<'_>,
    occupants: u32,
) -> Result<Basis, String> {
    basis_with(ctx.world(), view, occupants, &|endpoint, good| {
        // Doc 48e (48c #6): the planner weighs what the hold holds, lots and all.
        crate::port_tick::read_held(ctx, endpoint, good)
    })
}

/// **[`basis`] over any pool reader** (doc 20 cut SM.9; the brief's 3.5.0, decision D5): the
/// same body with `read` in place of the command's `read_pool` and `w` in place of `ctx.w`,
/// every error text identical — so `+chart/ground` (a command) and the `body.ground` feed (a
/// `HookReadContext`) plan the hull at its load through one function.
///
/// # Errors
///
/// [`basis`]'s.
pub(crate) fn basis_with(
    w: &World,
    view: &HullView<'_>,
    occupants: u32,
    read_pool_of: &dyn Fn(
        EndpointRef,
        &CanonicalId,
    ) -> Result<u64, crate::port_tick::PoolReadError>,
) -> Result<Basis, String> {
    if view.unit_held {
        return Err(PlanError::Unreadable {
            what: format!("hull #{}'s unit record (held at boot)", view.hull().0),
        }
        .to_string());
    }
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| "the layer's state is absent".to_owned())?;
    let goods = store
        .goods()
        .ok_or_else(|| "the goods table is not loaded".to_owned())?;
    let lane = CanonicalId::new(LANE_PACK).map_err(|e| e.to_string())?;
    let version = store
        .applied_in(w, &lane)
        .ok_or_else(|| "the lane is not latched".to_owned())?;
    let (digest, spec) = hull_spec_of(store.definitions(), goods, &view.unit)?;
    let vault = hold_vault(w, view).ok_or_else(|| "the hull has no hold vault".to_owned())?;
    let read = |good: &CanonicalId| {
        read_pool_of(EndpointRef(vault), good).map_err(|error| PlanError::Unreadable {
            what: format!("the hold's {good} ({error:?})"),
        })
    };
    let (carried, carried_weight) = carried_of_with(w, view, read_pool_of)?;
    let payload = payload_kg(goods, &spec.accepted, read, occupants, spec.allowance_kg)
        .map_err(|e| e.to_string())?
        .checked_add(carried_weight)
        .ok_or_else(|| PlanError::Overflow.to_string())?;
    let pool_of = |kind: Consumable| -> Result<u64, String> {
        match consumable_good(goods, kind) {
            Some(good) => read(&good).map_err(|e| e.to_string()),
            None => Err(format!("the goods table names no {kind:?}")),
        }
    };
    Ok(Basis {
        version,
        digest,
        spec,
        vault,
        occupants,
        payload,
        carried,
        tank: pool_of(Consumable::Propellant)?,
        held: consumable_good(goods, Consumable::Propellant).map_or(0, |good| {
            crate::port::executor::held_for_hauls(w, view.hull(), &good)
        }),
        maneuver_t: match berth_of(w, view.hull()) {
            Berth::Docked { def, .. } => def.maneuver_t(goods),
            _ => MANEUVER_T,
        },
        locker: pool_of(Consumable::Provisions)?,
        depart_ic: w.world_ic_now().at,
        policy: RoutePolicy::default(),
        via: None,
        asked: None,
        is_queued: false,
    })
}

/// Plan the fastest listed route on `basis` over the latched lane's sky (§4.4:
/// one planner over the sky at departure; lead ruling L23: the lane addressed by
/// its latched `(pack, version)`).
pub(crate) fn plan_on(
    w: &World,
    basis: &Basis,
    routes: &[CanonicalId],
) -> Result<PassagePlan, PlanError> {
    let pack = lane_pack(w, basis.version)?;
    let sky = lane_sky(w, pack)?;
    plan_on_sky((&sky, pack), basis, routes)
}

/// [`plan_on`] over a sky and lane the caller built once (doc 20 cut SM.2's fixer, the
/// reviewer's SM2-FX-2): a caller that plans many readings — the throttle hint's bisection
/// and its window scan, `+ship/plan`'s Window line — builds the lane's [`Sky`] once
/// ([`lane_sky_of`]) instead of once a reading. `lane` is `(sky, pack)` for the basis's
/// latched version; the answer is [`plan_on`]'s.
///
/// # Errors
///
/// Any planner refusal.
pub(crate) fn plan_on_sky(
    lane: (&Sky, &crate::pack::RulesPack),
    basis: &Basis,
    routes: &[CanonicalId],
) -> Result<PassagePlan, PlanError> {
    let (sky, pack) = lane;
    if let Some(asked) = basis.asked {
        return choose_route_aimed(
            sky,
            &sky.revision().map_err(|_| PlanError::SkyUnavailable)?,
            pack,
            routes,
            &basis.spec.drive,
            basis.spec.dry_kg,
            basis.payload,
            basis.occupants,
            basis.depart_ic,
            basis.via.as_ref(),
            asked,
            basis.is_queued.then(|| {
                let free = basis.free_tank();
                Spend {
                    burn_t: asked.fuel_t.map_or(free, |fuel| fuel.min(free)),
                    crew_days: basis.locker,
                }
            }),
        );
    }
    choose_route(
        sky,
        pack,
        routes,
        &basis.spec.drive,
        basis.spec.dry_kg,
        basis.payload,
        basis.occupants,
        basis.depart_ic,
        basis.policy,
        basis.via.as_ref(),
    )
}

/// Resolve an orbital cluster or celestial body named on `+ship/undock <cluster|body>` (`SF.R17`).
pub(crate) fn resolve_space_undock_destination(
    w: &World,
    dest_word: &str,
) -> Option<(CanonicalId, String, CanonicalId)> {
    if let Some(cluster) = crate::space::commands::resolve_cluster_by_query(w, dest_word) {
        let port_label = format!("{} (`{}`)", cluster.display_name, cluster.id);
        return Some((cluster.id, port_label, cluster.anchor_body));
    }
    if let Some(body_cid) = crate::space::commands::resolve_sky_body_by_query(w, dest_word) {
        let port_label = body_cid.to_string();
        return Some((body_cid.clone(), port_label, body_cid));
    }
    None
}

/// Plan a passage from `from_location` (`PortDef::location`) to an orbital cluster or celestial
/// body (`anchor_body`) for `+ship/undock <cluster|body>` (`SF.R17`; M7).
pub(crate) fn plan_space_undock_on(
    w: &World,
    basis: &Basis,
    from_location: &CanonicalId,
    anchor_body: &CanonicalId,
    corridor_routes: &[CanonicalId],
    explicit_throttle: bool,
) -> Result<PassagePlan, PlanError> {
    let (sky, pack) = lane_sky_of(w, basis.version)?;
    let corridor_route = corridor_routes
        .iter()
        .find(|r| {
            matches!(
                pack.entry(r),
                Some(crate::pack::PackEntry::Route(entry)) if entry.legs.len() == 1
            )
        })
        .or_else(|| corridor_routes.first())
        .cloned()
        .ok_or_else(|| PlanError::UnknownRoute {
            route: "(none listed)".to_owned(),
        })?;
    let from_body = crate::port::passage::body_or_place_of(&sky, pack, from_location)?;
    let from_pos = sky
        .position_km(&from_body, basis.depart_ic)
        .ok_or_else(|| PlanError::UnknownBody {
            place: from_location.to_string(),
        })?;
    let from_vel = sky
        .velocity_mps(&from_body, basis.depart_ic)
        .unwrap_or([0, 0, 0]);
    let mut plan = crate::port::passage::plan_passage_from_place(
        &sky,
        pack,
        Some(from_location),
        from_pos,
        from_vel,
        anchor_body,
        &basis.spec.drive,
        basis.spec.dry_kg,
        basis.payload,
        basis.occupants,
        basis.depart_ic,
    )?;
    if !explicit_throttle
        && plan.burn_t > basis.free_tank()
        && basis.spec.drive.throttle_permille
            > crate::port::passage::MIN_EXPEDITION_THROTTLE_PERMILLE
    {
        let mut candidates: Vec<u32> = Vec::with_capacity(3);
        if let Some((_, surface_mg, _)) = crate::port::passage::site_end(pack, from_location)
            && let Some(least) = crate::port::passage::least_landing_throttle(
                &basis.spec.drive,
                basis.spec.dry_kg,
                basis.payload,
                surface_mg,
            )
            && least > MIN_THROTTLE_PERMILLE
        {
            candidates.push(least);
        }
        candidates.push(MIN_THROTTLE_PERMILLE);
        candidates.push(crate::port::passage::MIN_EXPEDITION_THROTTLE_PERMILLE);
        for permille in candidates {
            if basis.spec.drive.throttle_permille <= permille {
                continue;
            }
            let economy_drive = basis.spec.drive.clone().at_throttle(permille);
            if let Ok(econ_plan) = crate::port::passage::plan_passage_from_place(
                &sky,
                pack,
                Some(from_location),
                from_pos,
                from_vel,
                anchor_body,
                &economy_drive,
                basis.spec.dry_kg,
                basis.payload,
                basis.occupants,
                basis.depart_ic,
            ) {
                plan = econ_plan;
                if plan.burn_t <= basis.free_tank() {
                    break;
                }
            }
        }
    }
    plan.route = corridor_route;
    Ok(plan)
}

/// **The lane pack at `version`** (factored out of [`plan_on`] by doc 20 cut SM.2, for the
/// throttle hint's landing floor and the site reserve), as [`TacsimStore::read_version`] reads it.
///
/// # Errors
///
/// [`PlanError::Unreadable`] when the layer or that version is not loaded.
pub(crate) fn lane_pack(w: &World, version: u32) -> Result<&crate::pack::RulesPack, PlanError> {
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| PlanError::Unreadable {
            what: "the layer's state".to_owned(),
        })?;
    let lane = CanonicalId::new(LANE_PACK).map_err(|_| PlanError::Overflow)?;
    store
        .pack(&lane, store.read_version(&lane, version))
        .map(|loaded| &loaded.pack)
        .ok_or_else(|| PlanError::Unreadable {
            what: format!("the lane at version {version}"),
        })
}

/// **The latched lane at `version` and its sky** (the SM.2 fixer, SM2-FX-2): built once for
/// a caller that plans many readings ([`plan_on_sky`], [`site_reserve_on`]).
///
/// # Errors
///
/// [`PlanError::Unreadable`] when the layer or that version is not loaded.
pub(crate) fn lane_sky_of(
    w: &World,
    version: u32,
) -> Result<(LaneSky, &crate::pack::RulesPack), PlanError> {
    let pack = lane_pack(w, version)?;
    Ok((lane_sky(w, pack)?, pack))
}

/// The lane's sky, which every reader shares ([`cached_sky`]).
pub(crate) struct LaneSky(CachedSky);

impl std::ops::Deref for LaneSky {
    type Target = Sky;

    fn deref(&self) -> &Sky {
        &self.0.0
    }
}

/// The sky over `pack` under this world's ephemeris.
fn lane_sky(w: &World, pack: &crate::pack::RulesPack) -> Result<LaneSky, PlanError> {
    let store = w
        .module_state::<TacsimStore>()
        .ok_or_else(|| PlanError::Unreadable {
            what: "the layer's state".to_owned(),
        })?;
    Ok(LaneSky(cached_sky(pack, &store.config().time.ephemeris)))
}

// ---- doc 20 cut SM.2: sites --------------------------------------------------------

/// The lane's port entry whose venue is `venue`, with its entry id, when it is a site.
pub(crate) fn site_port<'a>(
    w: &'a World,
    venue: &CanonicalId,
) -> Option<(CanonicalId, &'a PortDef)> {
    let store = w.module_state::<TacsimStore>()?;
    let (_, ports) = report_ports(store, w);
    ports
        .into_iter()
        .find(|(_, def)| def.venue == *venue && def.site.is_some())
}

/// The kilograms one unit of a consumable weighs (the goods table's mass measure).
fn consumable_kg(goods: &crate::definitions::GoodsTable, kind: Consumable) -> Option<u64> {
    let mass = CanonicalId::new(MASS_KG).ok()?;
    let row = goods.good(&consumable_good(goods, kind)?)?;
    row.measures.get(&mass).copied()
}

/// **The leg home a departure for a site holds back** (doc 20 cut SM.2, decision 7): the
/// pure [`HomeReserve`](crate::port::passage::HomeReserve), named for this module's readers.
pub(crate) type Reserve = crate::port::passage::HomeReserve;

/// **The site reserve** (decision 7; §3.3's "the hop home is always plannable"): the
/// site's routes for the departure berth's venue (`from_venue`) if it lists it, else its
/// first listed routes key; the home payload is the basis's with the tank and the locker
/// at what the outbound burn and crew-days leave of them (none when short); the rest is
/// [`home_reserve`](crate::port::passage::home_reserve) over the latched lane's sky from
/// the passage's arrival, over `window_days` (every departure's is [`PLAN_WINDOW_DAYS`];
/// the throttle hint's `0` reads the arrival day alone, a lower bound of the reserve that
/// spares the window's plans for a throttle or a day that overruns on it already).
///
/// # Errors
///
/// [`PlanError::Landing`] when no home route lifts at the home payload, and any other
/// planner refusal.
pub(crate) fn site_reserve(
    w: &World,
    basis: &Basis,
    out: &PassagePlan,
    site: &PortDef,
    from_venue: &CanonicalId,
    window_days: i64,
) -> Result<Reserve, PlanError> {
    let (sky, pack) = lane_sky_of(w, basis.version)?;
    site_reserve_on(
        w,
        (&sky, pack),
        basis,
        out,
        site,
        from_venue,
        window_days,
        0,
    )
}

/// The site's routes for `from_venue` if it lists it, else its first listed routes key.
fn home_routes<'s>(
    site: &'s PortDef,
    from_venue: &CanonicalId,
) -> Result<&'s [CanonicalId], PlanError> {
    site.routes
        .get(from_venue)
        .or_else(|| site.routes.values().next())
        .map(Vec::as_slice)
        .ok_or_else(|| PlanError::UnknownRoute {
            route: "(none listed)".to_owned(),
        })
}

/// **The tank that a passage takes when more fuel is to be bought for it**, and with `site` the leg home
/// that is held back: what is bought weighs as well, so the figure is that of an order's `fill`
/// ([`leaving`]). It can be more than the tank takes.
/// `needs` is the burn and the crew-days for the ship as she is loaded: `None` when she has both, and
/// when no `fill` can be worked out.
pub(crate) fn tank_to_fill(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: impl Fn((&Sky, &crate::pack::RulesPack), &Basis) -> Result<PassagePlan, PlanError>,
    site: Option<(&PortDef, &CanonicalId)>,
    needs: (u64, u64),
) -> Option<u64> {
    if needs.0 <= basis.free_tank() && needs.1 <= basis.locker {
        return None;
    }
    let tank = leaving(w, basis, readings, plan, site).ok()??.tank;
    Some(tank).filter(|tank| *tank > basis.tank)
}

/// **The passage at the weight that she leaves with**: what is aboard, or what the passage takes where
/// that is more, by the rule of an order's `fill` ([`needed_targets`]). `Ok(None)` when what she weighs
/// does not read.
///
/// # Errors
///
/// [`needed_targets`]'s.
pub(crate) fn leaving(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: impl Fn((&Sky, &crate::pack::RulesPack), &Basis) -> Result<PassagePlan, PlanError>,
    site: Option<(&PortDef, &CanonicalId)>,
) -> Result<Option<FillTargets>, FillError> {
    let Some(rest_kg) = load_but_pools_kg(w, basis) else {
        return Ok(None);
    };
    let Some(goods) = w.module_state::<TacsimStore>().and_then(TacsimStore::goods) else {
        return Ok(None);
    };
    let (sky, pack) = lane_sky_of(w, basis.version).map_err(FillError::Plan)?;
    let plan = |payload| {
        let mut loaded = basis.clone();
        loaded.payload = payload;
        plan((&sky, pack), &loaded)
    };
    let home = |out: &PassagePlan, left_kg: u64| {
        let (site, from) = site.ok_or(PlanError::Overflow)?;
        crate::port::passage::home_reserve(
            &sky,
            pack,
            home_routes(site, from)?,
            &basis.spec.drive,
            basis.spec.dry_kg,
            left_kg,
            basis.occupants,
            basis.depart_ic.saturating_add(out.total_s),
            PLAN_WINDOW_DAYS,
        )
    };
    needed_targets(
        goods,
        readings,
        (&BTreeMap::new(), rest_kg),
        ((0, 0), basis.held, basis.maneuver_t),
        (0, 0),
        plan,
        site.is_some().then_some(&home),
    )
    .map(Some)
}

/// The cargo, the rigs and the souls: all of her load but the two pools, in kilograms.
fn load_but_pools_kg(w: &World, basis: &Basis) -> Option<u64> {
    let goods = w.module_state::<TacsimStore>()?.goods()?;
    let pools_kg = basis
        .tank
        .checked_mul(consumable_kg(goods, Consumable::Propellant)?)?
        .checked_add(
            basis
                .locker
                .checked_mul(consumable_kg(goods, Consumable::Provisions)?)?,
        )?;
    basis.payload.checked_sub(pools_kg)
}

/// [`site_reserve`] over a sky and lane the caller built once ([`lane_sky_of`]; the SM.2
/// fixer, SM2-FX-2): `lane` is `(sky, pack)` for the basis's latched version. `cargo_kg` is
/// ore the leg home carries beyond what is aboard at the departure: 0 for the reserve the
/// filing holds back, the hold's ore room for [`SITE_HOME_LADEN`] (doc 20b RK-1).
///
/// # Errors
///
/// [`site_reserve`]'s.
#[allow(clippy::too_many_arguments)]
pub(crate) fn site_reserve_on(
    w: &World,
    lane: (&Sky, &crate::pack::RulesPack),
    basis: &Basis,
    out: &PassagePlan,
    site: &PortDef,
    from_venue: &CanonicalId,
    window_days: i64,
    cargo_kg: u64,
) -> Result<Reserve, PlanError> {
    let (sky, pack) = lane;
    let routes = home_routes(site, from_venue)?;
    let goods = w
        .module_state::<TacsimStore>()
        .and_then(TacsimStore::goods)
        .ok_or_else(|| PlanError::Unreadable {
            what: "the goods table".to_owned(),
        })?;
    let unreadable = |what: &str| PlanError::Unreadable {
        what: what.to_owned(),
    };
    let tank_kg =
        consumable_kg(goods, Consumable::Propellant).ok_or_else(|| unreadable("propellant"))?;
    let locker_kg =
        consumable_kg(goods, Consumable::Provisions).ok_or_else(|| unreadable("provisions"))?;
    // The home payload: the basis with the tank and the locker swapped for what is left of
    // each after the passage out — none when the passage out is short of either, since
    // the departure refuses then anyway (`SITE_TANK_SHORT`, `SITE_STORES_SHORT`) and the
    // reserve is still read for its line. Never "out × mass" off the payload: the
    // passage out can burn more than the tank aboard holds, and that subtraction would
    // underflow into a dark plan.
    let tank_left = basis.tank.saturating_sub(out.burn_t);
    let locker_left = basis.locker.saturating_sub(u64::from(out.crew_days));
    let home_payload = basis
        .tank
        .checked_mul(tank_kg)
        .and_then(|tank| basis.payload.checked_sub(tank))
        .and_then(|p| p.checked_sub(basis.locker.checked_mul(locker_kg)?))
        .and_then(|p| p.checked_add(tank_left.checked_mul(tank_kg)?))
        .and_then(|p| p.checked_add(locker_left.checked_mul(locker_kg)?))
        .and_then(|p| p.checked_add(cargo_kg))
        .ok_or(PlanError::Overflow)?;
    let arrive = basis
        .depart_ic
        .checked_add(out.total_s)
        .ok_or(PlanError::Overflow)?;
    crate::port::passage::home_reserve(
        sky,
        pack,
        routes,
        &basis.spec.drive,
        basis.spec.dry_kg,
        home_payload,
        basis.occupants,
        arrive,
        window_days,
    )
}

/// **The leg home with the hold full of ore** (doc 20b RK-1; SM.8's owed "the planner's
/// cargo mass"): the tonnes of ore she can still take, and [`site_reserve_on`] over the plan's window
/// with them aboard ([`ship::hold_unreserved_kg`], by mass: volume binds first for bulky ore, so this is
/// the most any fill weighs). The stores need no such figure (a pad stay's charge stops at the leg
/// home's crew-days, `crate::port::site::landed_charge`), but the propellant does: from
/// Rheasilvia a Dray-P's full hold (86 t) burns 49 t home against the 37 t the filing holds
/// back. Advice only: the filing still holds back [`SITE_HOME`]'s reserve (SM.2's decision 7).
/// `None` for a hold that takes no ore or under a tonne of room, or when a read fails.
pub(crate) fn laden_home(
    ctx: &(impl Reads + SurfaceReads),
    view: &HullView<'_>,
    basis: &Basis,
    out: &PassagePlan,
    site: &PortDef,
    from_venue: &CanonicalId,
) -> Option<(u64, Result<Reserve, PlanError>)> {
    let w = ctx.world();
    let read = |endpoint: EndpointRef, good: &CanonicalId| {
        crate::port_tick::read_held(ctx, endpoint, good)
    };
    let read_rig = |tv: ObjId| ctx.rig(tv);
    let rigs: Vec<ObjId> = crate::port::tv::live_on_hull(w, view.hull())
        .iter()
        .map(|lease| lease.tv)
        .collect();
    let cargo_kg = ship::hold_unreserved_kg(w, view, &rigs, &read, &read_rig)?;
    if cargo_kg < 1_000 {
        return None;
    }
    let (sky, pack) = lane_sky_of(w, basis.version).ok()?;
    let reserve = site_reserve_on(
        w,
        (&sky, pack),
        basis,
        out,
        site,
        from_venue,
        PLAN_WINDOW_DAYS,
        cargo_kg,
    );
    Some((cargo_kg / 1_000, reserve))
}

/// [`laden_home`] as [`SITE_HOME_LADEN`], or [`SITE_HOME_LADEN_GROUNDED`] when no route lifts that load.
/// `None` when the plan fails too (logged).
fn laden_home_line(
    ctx: &Ctx<'_>,
    view: &HullView<'_>,
    basis: &Basis,
    out: &PassagePlan,
    site: &PortDef,
    from_venue: &CanonicalId,
    port: &str,
) -> Option<String> {
    let (cargo_t, reserve) = laden_home(ctx, view, basis, out, site, from_venue)?;
    let cargo = cargo_t.to_string();
    match reserve {
        Ok(reserve) => Some(
            SITE_HOME_LADEN
                .replace("{port}", port)
                .replace("{cargo}", &cargo)
                .replace("{burn}", &reserve.burn_t.to_string())
                .replace("{days}", &reserve.crew_days.to_string())
                .replace("{throttle}", &reserve.throttle.to_string()),
        ),
        Err(PlanError::Landing { .. }) => Some(
            SITE_HOME_LADEN_GROUNDED
                .replace("{cargo}", &cargo)
                .replace("{name}", &name_of(ctx.w, view.hull()))
                .replace("{port}", port),
        ),
        Err(error) => {
            tracing::warn!(hull = view.hull().0, %error, "tacsim: +ship/plan could not plan a site's laden leg home");
            None
        }
    }
}

/// **The stay's charge on a plan from a site berth** (Q-20-7; lead ruling 5): at a site
/// whose landing instant reads, `landed_charge(souls, since, depart, locker, the plan's
/// own crew-days)` is added to the plan's crew-days and frozen as its
/// `landed_crew_days`. The one helper `+ship/plan` and the filing share, so the plan
/// read is the plan filed.
///
/// # Errors
///
/// [`PlanError::Overflow`] when the crew-days leave `u32`.
pub(crate) fn charge_stay(
    w: &World,
    hull: ObjId,
    berth: (&PortDef, &PortMap),
    basis: &Basis,
    plan: &mut PassagePlan,
) -> Result<(), PlanError> {
    let (def, map) = berth;
    if def.site.is_none() {
        return Ok(());
    }
    let Some(since) = crate::port::site::landed_since(w, hull, map) else {
        return Ok(());
    };
    let landed = crate::port::site::landed_charge(
        basis.occupants,
        since,
        basis.depart_ic,
        basis.locker,
        plan.crew_days,
    );
    plan.crew_days = plan
        .crew_days
        .checked_add(landed)
        .ok_or(PlanError::Overflow)?;
    plan.landed_crew_days = landed;
    Ok(())
}

/// [`LANDING_REFUSED`] for a refused landing: the site's label, its body's display
/// name, the hull and the TWR in hundredths, floored.
fn landing_line(w: &World, name: &str, place: &str, body: &str, twr_permille: u64) -> String {
    let port = CanonicalId::new(place)
        .map_or_else(|_| place.to_owned(), |place| waypoint_label(w, &place));
    let body = CanonicalId::new(body).map_or_else(
        |_| body.to_owned(),
        |body| crate::port::site::body_name(&body),
    );
    let hundredths = twr_permille / 10;
    LANDING_REFUSED
        .replace("{port}", &port)
        .replace("{body}", &body)
        .replace("{name}", name)
        .replace(
            "{twr}",
            &format!("{}.{:02}", hundredths / 100, hundredths % 100),
        )
}

/// **`+ship`'s stores line on a pad** (§1 beat 3; the SM.2 brief's item 11): the
/// effective stores from the live pools, the leg home being the plan `+ship/plan <home>`
/// would make now with no throttle word (the site's first listed routes key), the
/// landing instant from the hull's durable journey. `None` off a pad or when any read
/// fails.
pub(crate) fn settled_stores_line(ctx: &Ctx<'_>, view: &HullView<'_>) -> Option<String> {
    let w: &World = ctx.w;
    let Berth::Docked { def, map } = berth_of(w, view.hull()) else {
        return None;
    };
    // Only on a site's pad.
    def.site.as_ref()?;
    let since = crate::port::site::landed_since(w, view.hull(), map)?;
    let souls = view
        .airlock()
        .map_or(0, |airlock| occupants(w, airlock))
        .max(1);
    let basis = basis(ctx, view, souls).ok()?;
    let routes = def.routes.values().next()?;
    let home = plan_on(w, &basis, routes).ok()?;
    crate::port::site::stores_line(
        w,
        basis.locker,
        basis.occupants,
        home.crew_days,
        since,
        basis.depart_ic,
    )
}

/// **The places that `via=` takes for `routes`**: those that a listed route calls at before its end.
pub(crate) fn via_options(w: &World, routes: &[CanonicalId]) -> Vec<CanonicalId> {
    let pack = w
        .module_state::<TacsimStore>()
        .and_then(|store| report_ports(store, w).0);
    let mut places: Vec<CanonicalId> = pack
        .into_iter()
        .flat_map(|pack| {
            routes
                .iter()
                .flat_map(|route| crate::port::passage::waypoints_of(pack, route))
        })
        .cloned()
        .collect();
    places.sort();
    places.dedup();
    places
}

/// The display names of a plan's intermediate places (the lane's location
/// labels), joined `, `.
fn waypoints(w: &World, plan: &PassagePlan) -> Option<String> {
    let store = w.module_state::<TacsimStore>()?;
    let lane = CanonicalId::new(LANE_PACK).ok()?;
    let version = store.applied_in(w, &lane)?;
    let pack = &store.pack(&lane, version)?.pack;
    let count = plan.legs.len().checked_sub(1)?;
    let names: Vec<String> = plan
        .legs
        .iter()
        .take(count)
        .map(|leg| match pack.entry(&leg.to) {
            Some(crate::pack::PackEntry::Location(location)) => location.label.clone(),
            _ => leg.to.to_string(),
        })
        .collect();
    (!names.is_empty()).then(|| names.join(", "))
}

/// `{n} t`, `{x} m³`, else `{n} {unit}` for a free amount in `measure`.
fn free_text(goods: &crate::definitions::GoodsTable, measure: &CanonicalId, value: u64) -> String {
    match measure.as_str() {
        MASS_KG => format!("{} t free", format_tonnes(value)),
        VOLUME_L => format!("{} m³ free", format_m3(value)),
        _ => format!("{value} {} free", gauges::measure_unit(goods, measure)),
    }
}

/// `+ship/plan`'s line 2 for one compartment: [`gauges::measures_line`] and, when a
/// limited measure is not full, the free amounts from [`capacity::load`].
fn slack_line(
    goods: &crate::definitions::GoodsTable,
    comp: &Compartment,
    contents: &BTreeMap<CanonicalId, u64>,
) -> Result<String, capacity::CapacityError> {
    let measures = gauges::measures_line(goods, comp, contents, true)?;
    let loaded = capacity::load(goods, comp, contents)?;
    let free: Vec<String> = comp
        .limits
        .iter()
        .filter_map(|(measure, limit)| {
            let used = loaded.get(measure).copied().unwrap_or(0);
            (used < *limit).then(|| free_text(goods, measure, limit.saturating_sub(used)))
        })
        .collect();
    let label = gauges::compartment_words(&comp.id).0;
    let mut chars = label.chars();
    let label = chars.next().map_or_else(String::new, |first| {
        first.to_uppercase().chain(chars).collect()
    });
    let tail = if free.is_empty() {
        String::new()
    } else {
        format!(" — {}", free.join(" and "))
    };
    Ok(format!("{label}: {measures}{tail}."))
}

/// **The units of `good` that still fit in the hull, and the measures that stop more**, by the market
/// gate's own functions (`capacity::compartment_for` + `max_more`). `None` for a good she does not carry.
pub(crate) fn room_for(
    goods: &crate::definitions::GoodsTable,
    readings: &[gauges::Reading],
    good: &CanonicalId,
) -> Result<Option<(u64, Vec<CanonicalId>)>, capacity::CapacityError> {
    let comps: Vec<Compartment> = readings.iter().map(|(_, comp, _)| comp.clone()).collect();
    let Some(comp) = capacity::compartment_for(goods, &comps, good) else {
        return Ok(None);
    };
    let contents = readings
        .iter()
        .find(|(id, _, _)| *id == comp.id)
        .map(|(_, _, contents)| contents.clone())
        .unwrap_or_default();
    capacity::max_more(goods, &comp, &contents, good).map(Some)
}

/// The words of the measures that stop a load.
pub(crate) fn measure_words(
    goods: &crate::definitions::GoodsTable,
    measures: &[CanonicalId],
) -> String {
    let words: Vec<String> = measures
        .iter()
        .map(|measure| gauges::measure_word(goods, measure))
        .collect();
    words.join(" and ")
}

/// `+ship/plan`'s line 3: every good this port's vendors ask, authored order,
/// that the hull accepts, with [`room_for`] it. `None` when the board asks nothing the hull carries.
fn room_line(
    goods: &crate::definitions::GoodsTable,
    def: &PortDef,
    readings: &[gauges::Reading],
) -> Result<Option<String>, capacity::CapacityError> {
    let mut asked: Vec<&CanonicalId> = Vec::new();
    for ask in def.vendors.iter().flat_map(|vendor| vendor.asks.iter()) {
        if !asked.contains(&&ask.good) {
            asked.push(&ask.good);
        }
    }
    let mut parts: Vec<String> = Vec::new();
    for good in asked {
        let (Some(def), Some((more, bound))) = (goods.good(good), room_for(goods, readings, good)?)
        else {
            continue;
        };
        parts.push(format!(
            "{} {more} {} ({})",
            def.label,
            gauges::unit_word(def),
            measure_words(goods, &bound)
        ));
    }
    Ok((!parts.is_empty()).then(|| format!("Room on this board: {}.", parts.join(", "))))
}

/// The refusal for an actor with no live charter (`+ship`'s).
fn no_charter(w: &World, actor: ObjId) -> CmdError {
    ship::no_charter(w, actor)
}

// ---- +ship/plan ------------------------------------------------------------------

/// **`+ship/plan [<port>]`** (doc 18 §4.4; the IC9 brief's item 10): a dry run
/// that writes nothing — readable anywhere the pilot holds a live charter, the
/// hull docked.
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line.
pub(crate) fn plan_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let args = parse_args(ctx.args.raw())?;
    let word = args.word.clone();
    let options = options_of(ctx.w, &args)?;
    let Some(charter) = helm_of(ctx.w, actor) else {
        return Err(no_charter(ctx.w, actor));
    };
    let lines = {
        let w: &World = ctx.w;
        let Some(view) = hull_view(w, charter.hull) else {
            return Err(no_charter(w, actor));
        };
        let name = name_of(w, charter.hull);
        let def = match berth_of(w, charter.hull) {
            Berth::UnderWay => {
                return Err(CmdError::msg(PLAN_UNDER_WAY.replace("{name}", &name)));
            }
            Berth::Elsewhere => return Err(CmdError::msg(NOT_DOCKED.replace("{name}", &name))),
            Berth::Docked { def, .. } => def,
        };
        let here = port_name(def);
        let dests = destinations(w, def);
        let chosen: Vec<&Destination> = match &word {
            Some(word) => {
                vec![
                    match_destination(&dests, word)
                        .ok_or_else(|| CmdError::msg(no_route(&here, &dests)))?,
                ]
            }
            None => dests.iter().collect(),
        };
        let souls = souls_with(w, &view, actor);
        let basis = match basis(ctx, &view, souls) {
            Ok(basis) => apply_options(w, basis, &options, None),
            Err(error) => {
                tracing::warn!(hull = charter.hull.0, %error, "tacsim: +ship/plan could not read the passage's basis");
                return Err(CmdError::msg(plan_dark(&name)));
            }
        };
        let mut lines: Vec<String> = Vec::new();
        for dest in chosen {
            let block = plan_block(ctx, &view, def, &basis, dest).unwrap_or_else(|error| {
                tracing::warn!(hull = charter.hull.0, %error, "tacsim: +ship/plan could not plan a passage");
                vec![format!("Plan for {}:", dest.port), plan_dark(&name)]
            });
            // What the place is goes under the heading, which a reader of this print finds first.
            let mut block = block.into_iter();
            lines.extend(block.next());
            if let Some(text) = crate::port::places::text_of_venue(w, dest.venue.as_str()) {
                match &word {
                    Some(_) => lines.extend([text.about.clone(), text.why.clone()]),
                    None => lines.push(format!("{}.", text.kind)),
                }
            }
            lines.extend(block);
        }
        // Doc 18 cut IC11 (§4.4 "+ship/plan … a dry run of the queue"): the sailing
        // plan from its cursor, through the executor's own planning core.
        if let Berth::Docked { map, .. } = berth_of(w, charter.hull) {
            match crate::port::orders::orders_state(w, charter.hull) {
                crate::port::orders::OrdersState::Present(orders)
                    if orders.author == actor && orders.cursor.is_some() =>
                {
                    lines.extend(crate::port::executor::plan_queue(
                        ctx, &view, def, map, orders,
                    ));
                }
                crate::port::orders::OrdersState::Unreadable => {
                    lines.push(crate::port::orders::ORDERS_DARK.replace("{name}", &name));
                }
                crate::port::orders::OrdersState::Present(_)
                | crate::port::orders::OrdersState::Absent => {}
            }
        }
        lines.push(NOTHING_WRITTEN.to_owned());
        lines
    };
    for line in lines {
        let actor = ctx.actor;
        ctx.out.sys_to_actor(actor, "tacsim", line);
    }
    Ok(())
}

/// [`PLAN_DARK`] without its last sentence (`+ship/plan`'s form).
fn plan_dark(name: &str) -> String {
    PLAN_DARK
        .replace("{name}", name)
        .replace(NOTHING_BURNED, "")
}

/// **Whether `+ship/plan` works out a passage to `dest` at all**, and the site that `dest` is, if it
/// is one: a site whose pad is not ready plans nothing (doc 20 cut SM.2, lead override 3), nor does a
/// ship with a rig out or a loaded hopper (doc 20 cut SM.3b, lead ruling 7), nor one that the filing
/// refuses by the carrier's loss table (doc 36 cut GC.3) or for the bay's mass and volume (GC.4; doc
/// 36a lane 3, P2-6). `port.passage` asks it too.
///
/// # Errors
///
/// The line that says why not.
pub(crate) fn plan_gate<'w>(
    ctx: &'w impl Reads,
    view: &HullView<'_>,
    dest: &Destination,
) -> Result<Option<(CanonicalId, &'w PortDef)>, String> {
    let w = ctx.world();
    let name = name_of(w, view.hull());
    let site_dest = site_gate(w, dest).map_err(|closed| closed.line)?;
    bay_gate(ctx, view, &name).map_err(|refused| refused.line)?;
    crate::carrier_damage::lift_refusal(w, view.hull())
        .or_else(|| crate::surface::tow::bay_over_line(w, view.hull(), &name))
        .map_or(Ok(site_dest), Err)
}

/// The flip law's sentence for a passage that coasts (doc 54 unit DP.2): the times of all her legs, and
/// her speed on the fastest.
fn coast_line(
    plan: &PassagePlan,
    profile: &crate::port::passage::FlipProfile,
    throttle: u32,
) -> String {
    let coast_s: i64 = plan.legs.iter().map(|leg| i64::from(leg.coast_s)).sum();
    let way = plan.legs.iter().filter(|leg| leg.dist_km > 0);
    let way_s: i64 = way.map(|leg| i64::from(leg.secs)).sum();
    let burn_s = way_s.saturating_sub(coast_s) / 2;
    format!(
        "She burns {burn} IC days at {:.2} m/s² (throttle {throttle}‰), coasts {} IC days at {} km/s \
         with the drive off and brakes {burn} IC days: Δv {} km/s.",
        profile.accel_mps2,
        ic_days(coast_s),
        (profile.peak_mps / 1_000.0).round(),
        (profile.dv_mps / 1_000.0).round(),
        burn = ic_days(burn_s),
    )
}

/// [`LATER`] over the later ones of `rows` ([`arrivals`]), but for one that burns no less than the one
/// before it.
fn later_line(rows: &[(Option<u32>, Leaving)]) -> Option<String> {
    let mut least = rows.first()?.1.plan.burn_t;
    let mut list: Vec<String> = Vec::new();
    for (after, row) in rows {
        let burn_t = row.plan.burn_t;
        if let Some(after) = after
            && burn_t < least
        {
            least = burn_t;
            list.push(
                LATER_ROW
                    .replace("{h}", &(after / 3_600).to_string())
                    .replace("{burn}", &burn_t.to_string()),
            );
        }
    }
    (!list.is_empty()).then(|| LATER.replace("{list}", &list.join(", ")))
}

/// One destination's block of `+ship/plan` (lines 1–7).
fn plan_block(
    ctx: &Ctx<'_>,
    view: &HullView<'_>,
    def: &PortDef,
    basis: &Basis,
    dest: &Destination,
) -> Result<Vec<String>, String> {
    let w: &World = ctx.w;
    let goods = w
        .module_state::<TacsimStore>()
        .and_then(TacsimStore::goods)
        .ok_or_else(|| "the goods table is not loaded".to_owned())?;
    let site_dest = match plan_gate(ctx, view, dest) {
        Ok(site_dest) => site_dest,
        Err(line) => return Ok(vec![format!("Plan for {}:", dest.port), line]),
    };
    // 2–3: the slacks and the room, from the same reading the gauges use.
    let readings = ship::readings_of(ctx, view)?;
    // The site that she is bound for, with the berth that she leaves from. Its leg home is held back.
    let site = site_dest.as_ref().map(|(_, site)| *site);
    let bound = Bound {
        dest: dest.clone(),
        body: None,
    };
    let leaving = bound_leaving(w, view.hull(), basis, &readings, def, &bound, site);
    let site = site.map(|site| (site, &def.venue));
    let mut lines: Vec<String> = Vec::new();
    let via = leaving
        .as_ref()
        .ok()
        .and_then(|leaving| waypoints(w, &leaving.plan));
    let heading = match &via {
        Some(via) => format!("Plan for {}, by way of {via}:", dest.port),
        None => format!("Plan for {}:", dest.port),
    };
    lines.push(heading);
    for (_, comp, contents) in &readings {
        let carries_trade = goods
            .goods
            .iter()
            .any(|good| good.consumable.is_none() && comp.accepts.contains(&good.stowage));
        if carries_trade {
            lines.push(slack_line(goods, comp, contents).map_err(|e| e.to_string())?);
        }
    }
    if let Some(room) = room_line(goods, def, &readings).map_err(|e| e.to_string())? {
        lines.push(room);
    }
    let ceiling = basis.spec.drive.payload_ceiling_kg;
    let leaving = match leaving {
        Ok(leaving) => leaving,
        Err(PlanError::Overloaded { payload_kg, .. }) => {
            lines.push(format!(
                "Payload {} t is over the rated {} t; no passage can be planned until the hold is \
                 lightened.",
                tonnes_over(payload_kg, ceiling),
                ceiling / 1_000
            ));
            return Ok(lines);
        }
        // The filing's own sentence, without its last: the landing law (doc 20 cut SM.2), and an hour
        // or a limit of fuel that cannot be kept.
        Err(error) => {
            let name = name_of(w, view.hull());
            let refused = plan_refusal(w, &name, &dest.port, error, basis.maneuver_t)
                .map_err(|error| error.to_string())?;
            lines.push(refused.line.replace(NOTHING_BURNED, ""));
            return Ok(lines);
        }
    };
    let plan = &leaving.plan;
    // She is planned with what she still has to buy.
    let laden = leaving.loaded(basis);
    // 4–7.
    lines.push(format!(
        "Payload {} t of {} t.",
        tonnes_one_decimal(basis.payload),
        ceiling / 1_000
    ));
    // Doc 19 cut A.2 (D-19-8): the law's own sentence — the coast law's doctrine
    // fraction, or the flip law's acceleration, Δv and peak at this load.
    let law_line = match basis.spec.drive.law {
        crate::definitions::logistics::DriveLaw::Coast { burn_permille, .. } => {
            format!("Every tonne aboard, reserve included, costs {burn_permille} kg of burn.")
        }
        crate::definitions::logistics::DriveLaw::Flip {
            accel_mg,
            exhaust_kms,
            ..
        } => match flip_profile(
            &basis.spec.drive,
            basis.spec.dry_kg,
            laden.payload,
            &plan.legs,
        ) {
            Some(profile) if plan.legs.iter().any(|leg| leg.coast_s > 0) => {
                coast_line(plan, &profile, basis.spec.drive.throttle_permille)
            }
            Some(profile) => format!(
                "Flip and burn at {:.2} m/s² ({accel_mg} milli-g rated, throttle {}‰): Δv {} km/s, \
                 peak {} km/s, exhaust {exhaust_kms} km/s; a farther port costs more.",
                profile.accel_mps2,
                basis.spec.drive.throttle_permille,
                (profile.dv_mps / 1_000.0).round(),
                (profile.peak_mps / 1_000.0).round()
            ),
            None => "Flip and burn.".to_owned(),
        },
    };
    let legs = plan.legs.iter().filter(|leg| leg.dist_km > 0).count();
    let stops = match &via {
        Some(via) if legs == 2 => format!(" She flies it in two legs, with a stop at {via}."),
        Some(via) if legs > 2 => format!(" She flies it in {legs} legs, with stops at {via}."),
        _ => String::new(),
    };
    let reserve =
        site.map(|(site, from)| site_reserve(w, &laden, plan, site, from, PLAN_WINDOW_DAYS));
    let planned = |lane: (&Sky, &crate::pack::RulesPack), basis: &Basis| {
        plan_on_sky(lane, basis, &dest.routes)
    };
    let maneuver_t = basis.maneuver_t;
    let tank = if leaving.tank <= basis.tank {
        let kept = match maneuver_t {
            0 => String::new(),
            _ => format!(", {maneuver_t} t of it kept for maneuvers"),
        };
        format!(
            "{} t left{kept}",
            basis.own_tank().saturating_sub(plan.burn_t)
        )
    } else {
        let home = match (&reserve, maneuver_t) {
            (Some(Ok(_)), 0) => " with the leg home".to_owned(),
            (Some(Ok(_)), _) => format!(" with the leg home and {maneuver_t} t for maneuvers"),
            (_, 0) => String::new(),
            _ => format!(" with {maneuver_t} t for maneuvers"),
        };
        format!(
            "{} t short{home}, the weight of that fuel counted",
            leaving.tank - basis.tank
        )
    };
    lines.push(format!(
        "Burn {} t (tank {} t; {tank}). {law_line}{stops}",
        plan.burn_t, basis.tank
    ));
    let crew = u64::from(plan.crew_days);
    let locker = if basis.locker >= crew {
        format!("{} left", basis.locker - crew)
    } else {
        format!("{} short", crew - basis.locker)
    };
    lines.push(format!(
        "Stores {} crew-days (locker {}; {locker}).",
        plan.crew_days, basis.locker
    ));
    // Doc 54 unit DP.2, B-575: what would fit, when this passage does not.
    if basis.asked.is_none() || !leaving.is_aboard(basis) {
        let port = &dest.port;
        lines.extend(fit_hint(
            w,
            goods,
            basis,
            &readings,
            &dest.routes,
            port,
            site,
        ));
    }
    // Doc 20 cut SM.2 (§1 beat 3): on a pad, the effective stores — the leg's own
    // crew-days kept back.
    if let Berth::Docked { def, map } = berth_of(w, view.hull())
        && def.site.is_some()
        && let Some(since) = crate::port::site::landed_since(w, view.hull(), map)
        && let Some(line) = crate::port::site::stores_line(
            w,
            basis.locker,
            basis.occupants,
            plan.crew_days.saturating_sub(plan.landed_crew_days),
            since,
            basis.depart_ic,
        )
    {
        lines.push(line);
    }
    // Doc 20 cut SM.2 (decision 7): for a site destination, the leg home the filing
    // holds back. A reserve that cannot be read costs this block its one line, never the
    // block: the Burn and Stores lines above stand (a refused lift reads as the filing
    // would refuse it).
    if let Some(((site, from), reserve)) = site.zip(reserve) {
        match reserve {
            Ok(reserve) => {
                lines.push(
                    SITE_HOME
                        .replace("{port}", &dest.port)
                        .replace("{burn}", &reserve.burn_t.to_string())
                        .replace("{days}", &reserve.crew_days.to_string())
                        .replace("{throttle}", &reserve.throttle.to_string()),
                );
                if let Some(line) = laden_home_line(ctx, view, &laden, plan, site, from, &dest.port)
                {
                    lines.push(line);
                }
            }
            Err(PlanError::Landing {
                place,
                body,
                twr_permille,
            }) => {
                let name = name_of(w, view.hull());
                lines.push(
                    landing_line(w, &name, &place, &body, twr_permille).replace(NOTHING_BURNED, ""),
                );
            }
            Err(error) => {
                tracing::warn!(hull = view.hull().0, %error, "tacsim: +ship/plan could not plan a site's leg home");
            }
        }
    }
    let icdays = ic_days(plan.total_s);
    let arrival = plan.depart_ic.saturating_add(plan.total_s);
    lines.push(match (real_until(w, arrival), eta(w, arrival)) {
        (Some(real), Some((hhmm, day))) => format!(
            "Passage {icdays} IC days ≈ {} real; arrives about {hhmm} UTC {day}.",
            real_span(real)
        ),
        _ => format!("Passage {icdays} IC days; the clock is stopped."),
    });
    if basis.asked.is_none() {
        lines.extend(later_line(&arrivals(w, basis, &readings, &planned, site)));
    }
    // Doc 50 cut KC.3 (Q-50-8, Q-50-9): the duty the picket will assess on what is aboard now,
    // under the terms live now, with who holds the approach and since when.
    if let Some(line) = crate::space::duty::live_terms(w).and_then(|terms| {
        crate::space::duty::estimate_line(ctx, view.hull(), &plan.route, &terms, false)
    }) {
        lines.push(line);
    }
    // Doc 19 cut A.3 (§5): the window — the best departure in the next thirty IC
    // days against today's, when the sky moves.
    if basis.asked.is_none()
        && let Some(window) =
            crate::port::chart::plan_window_line(w, &laden, &dest.routes, plan, |depart_ic| {
                let later = Basis {
                    depart_ic,
                    ..basis.clone()
                };
                let leaving = soonest_flyable(w, &later, &readings, &planned, site);
                leaving.ok().map(|leaving| leaving.plan)
            })
    {
        lines.push(window);
    }
    Ok(lines)
}

/// **What a captain is told whose tank or locker is short** (B-575; doc 54 unit DP.2), under
/// `+ship/plan` and under a live departure that is refused: the arrival that fits, or, for a mining
/// `site` with the berth's venue, whose leg home is held back at a throttle, the throttle that does.
/// `None` when she has enough, for a hop that has one time, and when nothing can be read.
pub(crate) fn fit_hint(
    w: &World,
    goods: &crate::definitions::GoodsTable,
    basis: &Basis,
    readings: &[gauges::Reading],
    routes: &[CanonicalId],
    port: &str,
    site: Option<(&PortDef, &CanonicalId)>,
) -> Option<String> {
    if let Some(site) = site {
        return throttle_hint(w, goods, &basis.unasked(), readings, routes, site);
    }
    let (fuel_t, plan) = arrival_that_fits(w, basis, readings, routes)?;
    let plan = match plan {
        Ok(plan) => plan,
        Err(error) => {
            let planned =
                |lane: (&Sky, &crate::pack::RulesPack), b: &Basis| plan_on_sky(lane, b, routes);
            let error = honest(w, basis, readings, &planned, None, error);
            let line = aim::refused_line(w, "", port, &error, basis.maneuver_t)?;
            return Some(format!("Arrival: {}", line.replace(NOTHING_BURNED, "")));
        }
    };
    let there = eta(w, plan.depart_ic.saturating_add(plan.total_s));
    Some(
        FUEL_FITS_ABOARD
            .replace("{fuel}", &fuel_t.to_string())
            .replace("{passage}", &ic_days(plan.total_s))
            .replace(
                "{eta}",
                &there.map_or_else(String::new, |(hhmm, day)| {
                    format!(", about {hhmm} UTC {day}")
                }),
            )
            .replace("{burn}", &plan.burn_t.to_string())
            .replace("{days}", &plan.crew_days.to_string()),
    )
}

/// **The arrival that fits what is aboard** when the soonest flight takes more fuel or stores (doc 54 unit
/// DP.2): the fuel that she may burn, tonnes, and the soonest passage on it, or why there is none. `None`
/// when the soonest flight fits, and for a hop that has one time.
pub(crate) fn arrival_that_fits(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    routes: &[CanonicalId],
) -> Option<(u64, Result<PassagePlan, PlanError>)> {
    let bare = Basis {
        is_queued: false,
        ..basis.unasked()
    };
    let planned = |lane: (&Sky, &crate::pack::RulesPack), b: &Basis| plan_on_sky(lane, b, routes);
    let soonest = soonest_flyable(w, &bare, readings, &planned, None).ok()?;
    if soonest.is_aboard(basis) || soonest.plan.legs.iter().all(|leg| leg.dist_km == 0) {
        return None;
    }
    let (sky, pack) = lane_sky_of(w, basis.version).ok()?;
    let fuel_t = basis.free_tank();
    let limited = Basis {
        is_queued: true,
        ..on_fuel(&bare, fuel_t)
    };
    let plan = plan_on_sky((&sky, pack), &limited, routes);
    Some((fuel_t, plan))
}

/// Whether [`leaving`] found nothing because she cannot carry the fuel for it.
fn is_too_heavy(error: &FillError) -> bool {
    matches!(
        error,
        FillError::Plan(PlanError::Overloaded { .. }) | FillError::NoFixedPoint
    )
}

/// The soonest arrival that burns `fuel_t` at most, for the rest as `bare`.
fn on_fuel(bare: &Basis, fuel_t: u64) -> Basis {
    Basis {
        asked: Some(AskedPassage {
            arrive_ic: None,
            fuel_t: Some(fuel_t),
        }),
        is_queued: false,
        ..bare.clone()
    }
}

/// The soonest way to a mining site without the leg home from it: under thrust all the way, as
/// [`soonest_flyable`] has it for a ship, or on a full tank where that takes more.
///
/// # Errors
///
/// The planner's.
pub(crate) fn way_to_site(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
) -> Result<Leaving, PlanError> {
    match passage_leaving(w, basis, readings, plan, None) {
        Ok(leaving) if leaving.tank <= most_of(w, readings, Consumable::Propellant) => Ok(leaving),
        _ => soonest_flyable(w, basis, readings, plan, None),
    }
}

/// What these compartments hold of `kind` from empty: tonnes of fuel, or crew-days of stores.
fn most_of(w: &World, readings: &[gauges::Reading], kind: Consumable) -> u64 {
    let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
    goods.map_or(0, |goods| {
        consumable_good(goods, kind).map_or(0, |good| limit_of(goods, readings, &good))
    })
}

/// **The soonest flight** (doc 54 units DP.1 and DP.2), which a bare departure flies and every reader is
/// told. With the fuel for it aboard it is under thrust all the way ([`passage_leaving`]). Where fuel is
/// still to be bought it is the soonest over what she could take aboard ([`fuel_to_be_soonest`]): fuel that
/// makes her no sooner is only weight. The plan has that fuel in `asked` only where thrust all the way takes
/// more than a full tank. For a mining `site`, whose leg home is held back, and for the
/// cheapest route it is [`passage_leaving`]'s in any case.
///
/// # Errors
///
/// The planner's.
pub(crate) fn soonest_flyable(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
    site: Option<(&PortDef, &CanonicalId)>,
) -> Result<Leaving, PlanError> {
    let at_once = passage_leaving(w, basis, readings, plan, site);
    let has_enough = |leaving: &Leaving| leaving.tank <= basis.tank;
    if site.is_some()
        || basis.policy != RoutePolicy::default()
        || at_once.as_ref().is_ok_and(has_enough)
    {
        return at_once;
    }
    let on_less = || {
        let goods = w.module_state::<TacsimStore>()?.goods()?;
        let (sky, pack) = lane_sky_of(w, basis.version).ok()?;
        let fuel_t = fuel_to_be_soonest(
            goods,
            readings,
            (basis.payload, basis.spec.drive.payload_ceiling_kg),
            (basis.tank, basis.kept()),
            at_once.as_ref().ok().map(|leaving| leaving.plan.burn_t),
            |payload, fuel_t| {
                let laden = Basis {
                    payload,
                    ..on_fuel(basis, fuel_t)
                };
                Some(plan((&sky, pack), &laden).ok()?.total_s)
            },
        )?;
        let mut leaving = passage_leaving(w, &on_fuel(basis, fuel_t), readings, plan, None).ok()?;
        // The planner of a place in open space takes no limit.
        let limit = leaving.plan.asked.take()?;
        let holds = most_of(w, readings, Consumable::Propellant);
        if at_once.as_ref().is_ok_and(|leaving| leaving.tank > holds) {
            leaving.plan.asked = Some(limit);
        }
        Some(leaving)
    };
    on_less().map_or(at_once, Ok)
}

/// **The passage of a captain at the weight that she leaves with**: [`soonest_flyable`], or the one with the
/// hour or the fuel that was named. `port.passage`, `+ship/plan` and every refusal of a departure take their
/// figures here.
///
/// # Errors
///
/// The planner's, with the figures of the weight that she leaves with ([`honest`]).
pub(crate) fn departing(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
    site: Option<(&PortDef, &CanonicalId)>,
) -> Result<Leaving, PlanError> {
    if basis.asked.is_none() {
        return soonest_flyable(w, basis, readings, plan, site);
    }
    passage_leaving(w, basis, readings, plan, site)
        .map_err(|error| honest(w, basis, readings, plan, site, error))
}

/// `error` with the figures of a ship that has the fuel for them aboard, where it says when she could be
/// there, what the hour takes or what she needs at least.
fn honest(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
    site: Option<(&PortDef, &CanonicalId)>,
    error: PlanError,
) -> PlanError {
    match error {
        PlanError::TooSoon { arrive_ic, .. } => {
            match soonest_flyable(w, &basis.unasked(), readings, plan, site) {
                Ok(soonest) => PlanError::TooSoon {
                    arrive_ic,
                    soonest_ic: soonest.plan.depart_ic.saturating_add(soonest.plan.total_s),
                    burn_t: soonest.plan.burn_t,
                },
                Err(_) => error,
            }
        }
        PlanError::OverFuel {
            arrive_ic, fuel_t, ..
        } => {
            let hour = Basis {
                asked: Some(AskedPassage {
                    arrive_ic: Some(arrive_ic),
                    fuel_t: None,
                }),
                ..basis.clone()
            };
            match passage_leaving(w, &hour, readings, plan, site) {
                Ok(leaving) => PlanError::OverFuel {
                    arrive_ic,
                    burn_t: leaving.plan.burn_t,
                    fuel_t,
                },
                Err(late @ PlanError::TooSoon { .. }) => {
                    honest(w, basis, readings, plan, site, late)
                }
                Err(_) => error,
            }
        }
        PlanError::FuelTooLittle {
            fuel_t,
            mut least_t,
        } => {
            // The least fuel weighs too, so it can take more than itself.
            for _ in 0..FILL_ITERATIONS {
                let enough = on_fuel(basis, least_t);
                match passage_leaving(w, &enough, readings, plan, site) {
                    Err(PlanError::FuelTooLittle { least_t: more, .. }) => {
                        least_t = more.max(least_t.saturating_add(1));
                    }
                    Ok(_) | Err(_) => break,
                }
            }
            PlanError::FuelTooLittle { fuel_t, least_t }
        }
        other => other,
    }
}

/// The arrivals that a captain is offered besides the soonest, in real hours after she leaves.
const LATER_HOURS: [u32; 4] = [4, 6, 8, 10];

/// The planner of one destination, over a sky and lane that the caller built.
pub(crate) type Planned<'a> =
    dyn Fn((&Sky, &crate::pack::RulesPack), &Basis) -> Result<PassagePlan, PlanError> + 'a;

/// A passage at the weight that she leaves with, and what must be aboard for it.
#[derive(Clone)]
pub(crate) struct Leaving {
    pub(crate) plan: PassagePlan,
    /// The fuel for it, a site's leg home, what is kept for maneuvers and what is held for a haul, tonnes,
    /// or what is aboard where that is more.
    pub(crate) tank: u64,
    /// The stores for it, the same, crew-days.
    pub(crate) locker: u64,
    /// All that she carries then, kilograms.
    pub(crate) payload_kg: u64,
}

impl Leaving {
    /// Whether all that must be aboard is.
    pub(crate) fn is_aboard(&self, basis: &Basis) -> bool {
        self.tank <= basis.tank && self.locker <= basis.locker
    }

    /// `basis` with what she still has to buy aboard.
    pub(crate) fn loaded(&self, basis: &Basis) -> Basis {
        if self.payload_kg == basis.payload {
            return basis.clone();
        }
        Basis {
            payload: self.payload_kg,
            tank: self.tank,
            locker: self.locker,
            ..basis.clone()
        }
    }
}

impl From<FillTargets> for Leaving {
    fn from(needs: FillTargets) -> Self {
        Leaving {
            tank: needs.tank,
            locker: needs.locker,
            payload_kg: needs.payload_kg,
            plan: needs.plan,
        }
    }
}

/// [`leaving`], or, where she cannot carry the fuel for the leg home from a `site` too, the way out at the
/// weight of its own fuel. Where she cannot carry that either, the passage as she is loaded.
///
/// # Errors
///
/// The planner's.
pub(crate) fn passage_leaving(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
    site: Option<(&PortDef, &CanonicalId)>,
) -> Result<Leaving, PlanError> {
    let way_out = match leaving(w, basis, readings, plan, site) {
        Ok(Some(needs)) => return Ok(needs.into()),
        Err(FillError::Plan(error)) if error.is_of_what_was_asked() => return Err(error),
        Err(error) if site.is_some() && is_too_heavy(&error) => {
            match leaving(w, basis, readings, plan, None) {
                Err(FillError::Plan(error)) if error.is_of_what_was_asked() => return Err(error),
                way_out => way_out.ok().flatten(),
            }
        }
        Ok(None) | Err(_) => None,
    };
    let (plan, payload_kg) = match way_out {
        Some(needs) => (needs.plan, needs.payload_kg),
        None => {
            let (sky, pack) = lane_sky_of(w, basis.version)?;
            (plan((&sky, pack), basis)?, basis.payload)
        }
    };
    let home = match site {
        Some((site, from)) => {
            let reserve = site_reserve(w, basis, &plan, site, from, PLAN_WINDOW_DAYS)?;
            (reserve.burn_t, u64::from(reserve.crew_days))
        }
        None => (0, 0),
    };
    let burn = plan.burn_t.saturating_add(home.0);
    Ok(Leaving {
        tank: basis.tank.max(burn.saturating_add(basis.kept())),
        locker: basis
            .locker
            .max(u64::from(plan.crew_days).saturating_add(home.1)),
        payload_kg,
        plan,
    })
}

/// **What each arrival takes** (doc 54 unit DP.2): the soonest, and each of [`LATER_HOURS`] that is
/// later, with its real seconds after the departure. Every one is for the weight that she leaves with.
/// The soonest alone for a hop that has one time, for a place in open space, and while the clock
/// stands still.
pub(crate) fn arrivals(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
    site: Option<(&PortDef, &CanonicalId)>,
) -> Vec<(Option<u32>, Leaving)> {
    let bare = basis.unasked();
    let Ok(soonest) = soonest_flyable(w, &bare, readings, plan, site) else {
        return Vec::new();
    };
    let has_way = soonest.plan.legs.iter().any(|leg| leg.dist_km > 0);
    let soonest_s = soonest.plan.total_s;
    let mut rows = vec![(None, soonest)];
    if !has_way || aim::clock_is_stopped(w) {
        return rows;
    }
    for hours in LATER_HOURS {
        let after = hours.saturating_mul(3_600);
        match arrival_after(w, &bare, readings, plan, site, after) {
            // The planner of a place in open space takes no hour.
            Ok(row) if row.plan.asked.is_none() => break,
            Ok(row) if row.plan.total_s > soonest_s => rows.push((Some(after), row)),
            Ok(_) | Err(_) => {}
        }
    }
    rows
}

/// The passage that is there `after` real seconds from now.
///
/// # Errors
///
/// The planner's.
pub(crate) fn arrival_after(
    w: &World,
    bare: &Basis,
    readings: &[gauges::Reading],
    plan: &Planned<'_>,
    site: Option<(&PortDef, &CanonicalId)>,
    after: u32,
) -> Result<Leaving, PlanError> {
    let aim = Aim {
        arrive: Some(ArriveBy::After(after)),
        fuel_t: None,
    };
    let later = Basis {
        asked: aim.asked(w, w.now()),
        ..bare.clone()
    };
    passage_leaving(w, &later, readings, plan, site)
}

/// **The `Throttle:` line for a mining site** (doc 20 cut SM.2, the lead's pre-commit item 2): the
/// filing holds the leg home back ([`site_reserve`], [`SITE_TANK_SHORT`]), so a throttle fits when the
/// passage out and the leg home together fit the tank (and, at the throttle found, the locker). With
/// the tank and the locker full, when the plan at the asked throttle still takes more, the highest
/// throttle from the landing floor that fits is found by bisection ([`highest_fitting`]) and named
/// ([`THROTTLE_FITS_SITE`]); when none fits today, the floor is tried on each later IC day of `+chart`'s
/// window (`chart::first_day` over [`WINDOW_DAYS`](crate::port::chart::WINDOW_DAYS); skipped under a
/// constant sky) and the first that fits is named ([`THROTTLE_LATER_SITE`]), else none is
/// ([`THROTTLE_NONE_SITE`]). The scan is bounded: at most 365 days, each costing the passage out and the
/// arrival day's leg home (two plans) unless both fit, when the reserve's 30-day window is read too;
/// every reading shares one [`Sky`] (SM2-FX-2). `None` when nothing can be read, or she has enough.
///
/// **B-575**: when full ones would do as asked and what is aboard does not, the line is of what is
/// aboard, or of what is missing ([`THROTTLE_NONE_ABOARD`]), for a captain with no money for fuel. No
/// later day is looked for then: at a port she can bunker.
fn throttle_hint(
    w: &World,
    goods: &crate::definitions::GoodsTable,
    basis: &Basis,
    readings: &[gauges::Reading],
    routes: &[CanonicalId],
    site: (&PortDef, &CanonicalId),
) -> Option<String> {
    use crate::port::chart::WINDOW_DAYS;
    let fit = |aboard: bool, later: bool| {
        throttle_fit(w, goods, basis, readings, routes, aboard, site, later)
    };
    let full = fit(false, true);
    let aboard = full.is_none();
    let fit = match full {
        Some(fit) => fit,
        None => fit(true, false)?,
    };
    let pools = if aboard { "as they stand" } else { "full" };
    let line = match fit {
        ThrottleFit::Today(throttle, (plan, reserve)) => {
            let (home_t, home_days) = reserve.map_or((0, 0), |r| (r.burn_t, r.crew_days));
            THROTTLE_FITS_SITE
                .replace("{pools}", pools)
                .replace("{throttle}", &throttle.to_string())
                .replace("{burn}", &plan.burn_t.to_string())
                .replace("{home}", &home_t.to_string())
                .replace("{days}", &plan.crew_days.to_string())
                .replace("{home_days}", &home_days.to_string())
                .replace("{passage}", &ic_days(plan.total_s))
        }
        ThrottleFit::Later(least, offset, day) => THROTTLE_LATER_SITE
            .replace("{min}", &least.to_string())
            .replace("{pools}", pools)
            .replace("{date}", &crate::sky::epoch_date(day))
            .replace("{offset}", &offset.to_string()),
        ThrottleFit::Never(least, nearest) => if aboard {
            none_aboard(w, basis, readings, routes, site, &nearest)
        } else {
            THROTTLE_NONE_SITE.to_owned()
        }
        .replace("{min}", &least.to_string())
        .replace("{pools}", pools)
        .replace("{window}", &WINDOW_DAYS.to_string()),
    };
    Some(line)
}

/// [`THROTTLE_NONE_ABOARD`] but for its `{min}`: what the `nearest` reading needs and `basis` lacks.
fn none_aboard(
    w: &World,
    basis: &Basis,
    readings: &[gauges::Reading],
    routes: &[CanonicalId],
    site: (&PortDef, &CanonicalId),
    (throttle, reading): &(u32, HintReading),
) -> String {
    let needs = reading_needs(reading);
    let mut at_it = basis.clone();
    at_it.spec.drive.throttle_permille = *throttle;
    let planned =
        |lane: (&Sky, &crate::pack::RulesPack), basis: &Basis| plan_on_sky(lane, basis, routes);
    let as_loaded = needs.0.saturating_add(basis.kept());
    let tank = tank_to_fill(w, &at_it, readings, planned, Some(site), needs).unwrap_or(as_loaded);
    let short = [
        (tank.saturating_sub(basis.tank), "t of reaction mass"),
        (needs.1.saturating_sub(basis.locker), "crew-days of stores"),
    ];
    let missing: Vec<String> = short
        .iter()
        .filter(|(n, _)| *n > 0)
        .map(|(n, unit)| format!("{n} {unit}"))
        .collect();
    THROTTLE_NONE_ABOARD
        .replace("{throttle}", &throttle.to_string())
        .replace("{missing}", &missing.join(" and "))
}

/// What [`throttle_fit`] found for a passage that does not fit as asked.
#[derive(Clone, Debug)]
pub(crate) enum ThrottleFit {
    /// This throttle fits now: the passage at it, with the leg home.
    Today(u32, HintReading),
    /// None fits now. This one does so many IC days from now, at that IC moment.
    Later(u32, i64, i64),
    /// None fits, from this one up. The one that comes nearest, with the passage at it: the
    /// fastest that the tank is enough for, or else the slowest, which burns least.
    Never(u32, (u32, HintReading)),
}

/// **What [`throttle_hint`] says, as values**, by its rule. `port.passage` asks for the tank and the
/// locker `aboard`, and not for full ones. A later day is looked for only with `later`: it is up to a year of plans.
#[allow(clippy::too_many_arguments)] // the hint's whole context
pub(crate) fn throttle_fit(
    w: &World,
    goods: &crate::definitions::GoodsTable,
    basis: &Basis,
    readings: &[gauges::Reading],
    routes: &[CanonicalId],
    aboard: bool,
    (site, from): (&PortDef, &CanonicalId),
    later: bool,
) -> Option<ThrottleFit> {
    use crate::port::chart::{WINDOW_DAYS, first_day};
    use crate::port::passage::{DAY_SECS, MAX_THROTTLE_PERMILLE};
    let mass = CanonicalId::new(MASS_KG).ok()?;
    let tank_row = goods.good(&consumable_good(goods, Consumable::Propellant)?)?;
    let locker_row = goods.good(&consumable_good(goods, Consumable::Provisions)?)?;
    let compartment = |stowage: &CanonicalId| -> Option<&Compartment> {
        readings
            .iter()
            .find(|(_, comp, _)| comp.accepts.contains(stowage))
            .map(|(_, comp, _)| comp)
    };
    // A compartment's capacity in units of its good: the tightest limit.
    let capacity = |comp: &Compartment, row: &crate::definitions::GoodDef| -> Option<u64> {
        comp.limits
            .iter()
            .filter_map(|(measure, limit)| {
                let per_unit = *row.measures.get(measure)?;
                (per_unit > 0).then(|| limit / per_unit)
            })
            .min()
    };
    let (tank_cap, locker_cap, payload) = if aboard {
        // The pools as they stand, the payload as it is.
        (basis.free_tank(), basis.locker, basis.payload)
    } else {
        let tank_cap = capacity(compartment(&tank_row.stowage)?, tank_row)?;
        let locker_cap = capacity(compartment(&locker_row.stowage)?, locker_row)?;
        let tank_kg = *tank_row.measures.get(&mass)?;
        let locker_kg = *locker_row.measures.get(&mass)?;
        // The payload with both full: today's pools swapped for the capacities.
        let payload = basis
            .payload
            .checked_sub(basis.tank.checked_mul(tank_kg)?)?
            .checked_sub(basis.locker.checked_mul(locker_kg)?)?
            .checked_add(tank_cap.checked_mul(tank_kg)?)?
            .checked_add(locker_cap.checked_mul(locker_kg)?)?;
        (tank_cap.saturating_sub(basis.kept()), locker_cap, payload)
    };
    // The basis the hint plans on: the pools at what the line assumes (the site reserve
    // reads them for the home payload).
    let mut full = basis.clone();
    full.payload = payload;
    full.tank = tank_cap;
    full.locker = locker_cap;
    // The latched lane and its sky, built once for every reading below (SM2-FX-2: a
    // reading used to rebuild the sky twice, once for the passage and once for the reserve).
    let (sky, pack) = lane_sky_of(w, basis.version).ok()?;
    let lane: (&Sky, &crate::pack::RulesPack) = (&sky, pack);
    // One reading at `throttle`, `offset` IC days on: the passage out and the leg home it holds back — none when the passage out alone overruns the tank (the sum
    // does then too, and the reserve's plans are spared). `whole` spares nothing, for a reading
    // whose figures are printed though it does not fit.
    let read = |throttle: u32, offset: i64, whole: bool| -> Option<HintReading> {
        let mut b = full.clone();
        b.spec.drive.throttle_permille = throttle;
        b.depart_ic = offset
            .checked_mul(i64::from(DAY_SECS))
            .and_then(|secs| basis.depart_ic.checked_add(secs))?;
        let plan = plan_on_sky(lane, &b, routes).ok()?;
        let reserve = if whole || plan.burn_t <= tank_cap {
            // The arrival day's leg home first: the window's worst is at least it, so
            // a reading that overruns on it is refused without the window's plans.
            let first = site_reserve_on(w, lane, &b, &plan, site, from, 0, 0).ok()?;
            if !whole && plan.burn_t.saturating_add(first.burn_t) > tank_cap {
                Some(first)
            } else {
                Some(site_reserve_on(w, lane, &b, &plan, site, from, PLAN_WINDOW_DAYS, 0).ok()?)
            }
        } else {
            None
        };
        Some((plan, reserve))
    };
    let at = |throttle: u32, offset: i64| read(throttle, offset, false);
    let burn_fits = |reading: &HintReading| reading_needs(reading).0 <= tank_cap;
    let fits = |reading: &HintReading| {
        let (burn, days) = reading_needs(reading);
        burn <= tank_cap && days <= locker_cap
    };
    let asked = at(basis.spec.drive.throttle_permille, 0)?;
    if fits(&asked) {
        return None;
    }
    // Doc 20 cut SM.2 (decision 21): the bisection starts at the landing floor — the least
    // throttle that lands at this payload over the listed routes that can land at all —
    // since the landing law refuses below it (A.8's bound assumed every throttle from the
    // band's floor plans). A non-site route's floor is the band's own, so A.8's figures
    // stand; no listed route lands at all: no hint.
    let lo = hint_floor(pack, routes, &basis.spec.drive, basis.spec.dry_kg, payload)?;
    let found = highest_fitting(lo, MAX_THROTTLE_PERMILLE, |t| {
        at(t, 0).is_some_and(|reading| burn_fits(&reading))
    })
    .and_then(|throttle| Some((throttle, at(throttle, 0)?)));
    let nearest = match found {
        Some((throttle, reading)) if fits(&reading) => {
            return Some(ThrottleFit::Today(throttle, reading));
        }
        Some(tank_fits) => tank_fits,
        None => (lo, read(lo, 0, true)?),
    };
    // Nothing fits today: the floor on each later day of `+chart`'s window (the IC
    // year), when the sky moves (under a constant sky every day reads as today).
    let moving = w
        .module_state::<TacsimStore>()
        .is_some_and(|store| store.config().time.ephemeris.rate != 0);
    let day = (later && moving)
        .then(|| {
            first_day(WINDOW_DAYS, |offset| {
                at(lo, offset).is_some_and(|reading| fits(&reading))
            })
        })
        .flatten();
    let Some(offset) = day else {
        return Some(ThrottleFit::Never(lo, nearest));
    };
    let day = offset
        .checked_mul(i64::from(DAY_SECS))
        .and_then(|secs| basis.depart_ic.checked_add(secs))?;
    Some(ThrottleFit::Later(lo, offset, day))
}

/// One reading of [`throttle_hint`]: the passage out and the leg home it holds back.
pub(crate) type HintReading = (PassagePlan, Option<Reserve>);

/// The tonnes and crew-days a [`HintReading`] needs: the passage's, plus the leg home's (a site
/// reading with no reserve overran the tank on the passage out alone, so its sum overruns
/// too).
pub(crate) fn reading_needs((plan, reserve): &HintReading) -> (u64, u64) {
    let (home_t, home_days) = reserve.map_or((0, 0), |r| (r.burn_t, r.crew_days));
    (
        plan.burn_t.saturating_add(home_t),
        u64::from(plan.crew_days).saturating_add(u64::from(home_days)),
    )
}

/// **The throttle hint's lower bound** (doc 20 cut SM.2, decision 21): the least
/// [`route_landing_floor`] over the listed `routes` that answer at all, floored at the
/// band's [`MIN_THROTTLE_PERMILLE`] — the
/// least throttle any of them lands at, at `payload_kg`. A route with no site end
/// answers the band's floor, so a station's hint starts where A.8's did. `None` when no
/// listed route lands at all (then no hint is given).
pub(crate) fn hint_floor(
    pack: &crate::pack::RulesPack,
    routes: &[CanonicalId],
    drive: &crate::port::passage::HullDrive,
    dry_kg: u64,
    payload_kg: u64,
) -> Option<u32> {
    routes
        .iter()
        .filter_map(|route| route_landing_floor(pack, route, drive, dry_kg, payload_kg).ok())
        .min()
        .map(|lo| lo.max(crate::port::passage::MIN_THROTTLE_PERMILLE))
}

/// The highest value in `lo..=hi` that `fits`, by bisection over a predicate
/// that is true up to some value and false past it; `None` when `lo` itself
/// does not fit.
fn highest_fitting(lo: u32, hi: u32, mut fits: impl FnMut(u32) -> bool) -> Option<u32> {
    if !fits(lo) {
        return None;
    }
    if fits(hi) {
        return Some(hi);
    }
    let (mut lo, mut hi) = (lo, hi);
    while hi - lo > 1 {
        let mid = lo + (hi - lo) / 2;
        if fits(mid) {
            lo = mid;
        } else {
            hi = mid;
        }
    }
    Some(lo)
}

// ---- +ship/undock ------------------------------------------------------------------

/// **A departure ready to file** (doc 18 cut IC11, lead note 2j(i)): the sailing plan
/// with its pending passage, the destination's name, the burn's key and sequence and
/// the registered burn action — what `+ship/undock` and the order arm's depart step
/// both write and submit.
#[derive(Clone, Debug)]
pub(crate) struct DepartFiling {
    /// The sailing plan, its pending passage filed.
    pub voyage: Voyage,
    /// The destination port's name.
    pub port: String,
    /// The burn's idempotency key.
    pub key: IdempotencyKeyText,
    /// The burn sequence (`pending.seq`).
    pub seq: u32,
    /// The registered `tacsim_port_burn` action.
    pub burn: mush_core::DefinitionRef,
}

/// **Who files the departure** (doc 18 cut IC11): a live `+ship/undock`, or a queued
/// depart order at its attempt.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Queued {
    /// `+ship/undock`: `order: None, attempt: 1`, keyed `…/{hull}/undock/{seq}`.
    Live,
    /// A queued depart: keyed `…/{hull}/{order}/{attempt}` (doc 18 §4.4).
    Order {
        /// The order id.
        order: u32,
        /// The order's attempt.
        attempt: u32,
    },
}

/// **Why a departure cannot be filed, typed** (reviewer F7): the order arm matches on
/// the kind, never on the text.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum DepartRefusalKind {
    /// The burn action is not registered.
    Unwired,
    /// The sailing plan does not read.
    VoyageDark,
    /// A clearance is filed already.
    Cleared,
    /// The hull is under way.
    UnderWay,
    /// The pilot is not aboard.
    NotAboard,
    /// The hull is at no berth.
    NotDocked,
    /// No route of this berth serves the destination.
    NoRoute,
    /// Bought goods are not aboard yet.
    GoodsComing,
    /// A listing holds goods in the hold.
    ListingHolds,
    /// A sale's goods have not left the hold yet.
    GoodsLeaving,
    /// The planner, the lane or the filing could not answer.
    PlanDark,
    /// Over the payload rail.
    Overloaded,
    /// The tank below the burn.
    TankShort,
    /// The hour or the limit of fuel that was named cannot be kept (doc 54 unit DP.2).
    Unkept,
    /// The locker below the crew-days.
    StoresShort,
    /// The launch dry run refused.
    PortClosed,
    /// **Doc 20 cut SM.2 (D-20-3)**: the landing law refused the passage.
    Landing,
    /// **Doc 20 cut SM.2 (lead override 3)**: the destination site's pad is not ready.
    SiteClosed,
    /// **Doc 20 cut SM.3b (§4.3, D-20-7)**: a rig is out of the bay or mid-act
    /// ([`TV_OUT`], [`TV_BUSY`]).
    TvOut,
    /// **Doc 20 cut SM.3b (§4.3)**: a rig's hopper holds ore ([`HOPPER_LOADED`]).
    HopperLoaded,
    /// **Doc 32 cut CF.3 (Q-H10)**: the hull is held by a running field
    /// ([`crate::field::carrier::DEPART_IN_FIELD`]).
    InField,
    /// **Doc 36 cut GC.3 (Q-36-8)**: a destroyed drive or a wrecked hull refuses lift
    /// ([`crate::carrier_damage::lift_refusal`]).
    Damaged,
    /// **Doc 36 cut GC.4 (Q-36-15)**: the bay holds more mass or volume of hulls than its
    /// limits ([`crate::surface::tow::bay_over_line`]).
    BayOver,
    /// **Doc 41 cut RS.7 (Q-41-25), doc 50 unit LW.2 (Q-50-38)**: a port-security fine of the
    /// port's holder stands past its grace against the hull's answerer
    /// ([`crate::surface::security::QUARANTINED`]).
    Quarantined,
}

/// A typed refusal: its kind and the line `+ship/undock` answers with.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct DepartRefusal {
    /// The kind.
    pub kind: DepartRefusalKind,
    /// The line.
    pub line: String,
    /// The command in the line that puts it right, marked for the clients.
    pub offer: Option<String>,
}

impl From<DepartRefusal> for CmdError {
    fn from(refusal: DepartRefusal) -> Self {
        match refusal.offer {
            Some(command) => CmdError::offer(refusal.line, command),
            None => CmdError::msg(refusal.line),
        }
    }
}

/// A refusal of `kind` with `line`.
fn refusal(kind: DepartRefusalKind, line: String) -> DepartRefusal {
    DepartRefusal {
        kind,
        line,
        offer: None,
    }
}

/// **The site gate** (doc 20 cut SM.2, lead override 3): the destination's site port, when
/// it is one — refused with [`SITE_CLOSED`] when its readiness lines are not all ready.
/// The one check `+ship/plan`, the filing and the queue's dry run (`executor::plan_queue`)
/// share. Since doc 20 cut SM.6 (D2) that includes a keyed site still opening its deposits
/// (warming, "opening, N of M", or failed): its pad admits no hull until its clerk is done.
///
/// # Errors
///
/// [`DepartRefusalKind::SiteClosed`].
pub(crate) fn site_gate<'w>(
    w: &'w World,
    dest: &Destination,
) -> Result<Option<(CanonicalId, &'w PortDef)>, DepartRefusal> {
    let site_dest = site_port(w, &dest.venue);
    if let Some((entry, _)) = &site_dest
        && !crate::port::readiness::port_ready(w, entry)
    {
        return Err(refusal(
            DepartRefusalKind::SiteClosed,
            SITE_CLOSED.replace("{site}", &dest.port),
        ));
    }
    Ok(site_dest)
}

/// **The bay gate** (doc 20 cut SM.3b; §4.3's two typed departure refusals, D-20-7; lead
/// ruling 7, decision 7): beside [`site_gate`], called right after it by
/// [`prepare_departure`] (so `+ship/undock`, `+ship/lift` and the order fire refuse),
/// `+ship/plan`'s block and the queue's dry run (`executor::plan_queue`). The hull's rigs are
/// the placements in its bay and the live lease records naming it, by slot. Each rig not
/// `Interior` in this hull's bay, or whose `tacsim.excursion` record holds an act, a run or an
/// open excursion, refuses — [`TV_BUSY`] with an act in flight; else, with a mining run in
/// flight (`RigFlight::Drilling`, doc 20 cut SM.7), [`TV_BUSY`] with `drilling {addr}` and
/// `crate::port::tv::RUN_STOP_REMEDY` appended, before any `TV_OUT` (a recover would refuse a
/// drilling rig, so the remedy is the stop); else, with the hull on a site's pad, [`TV_OUT`]
/// (`{site}` where it stands, or the open excursion's site: a rig a staff move left in the bay
/// with its excursion open reads `TV_OUT`, and its remedy, `+tv/{n} recover`, closes it —
/// decision 21); else (the hull at a port or anywhere a recover cannot reach, which only a
/// staff move makes) [`TV_AWAY`], whose remedy is staff's (the fixer round's item 2). The
/// record is read through `crate::port::tv::rig_flight`, the reader the lease return and the
/// repossession share. Then each rig in the bay whose hopper holds anything refuses
/// [`HOPPER_LOADED`] on a site's pad, else (doc 20 cut SM.8) [`HOPPER_LOADED_AWAY`]; a queued
/// unload is not busy (the rig is in the bay) — its loaded hopper is what holds the hull. A record
/// or a pool that will not read is `PlanDark`, logged. A standard Dray (no bay, no records)
/// answers `Ok(())` at once.
///
/// # Errors
///
/// [`DepartRefusalKind::TvOut`], [`DepartRefusalKind::HopperLoaded`] or
/// [`DepartRefusalKind::PlanDark`].
pub(crate) fn bay_gate(
    ctx: &impl Reads,
    view: &HullView<'_>,
    name: &str,
) -> Result<(), DepartRefusal> {
    bay_gate_with(ctx, view, name, RigSkip::None)
}

/// **Which rigs the bay gate's rig half passes over** (doc 20 cut SM.11; the brief's 3.10, the
/// reviewer's F4): the queue's dry run reads a depart behind an `await tv` over the rigs the await
/// does not wait for — none behind `await tv all`, every rig but slot `n` behind `await tv n`.
/// The hoppers' half always reads every rig.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum RigSkip {
    /// Every rig is read (every caller but the dry run).
    None,
    /// The rigs' half is skipped.
    All,
    /// The rig of this slot is skipped.
    Slot(u8),
}

/// [`bay_gate`] with its rig half narrowed by `skip` (doc 20 cut SM.11). **A rig working a plan**
/// (`RigFlight::Planning`) refuses [`TV_BUSY`] with `working its plan` and
/// `crate::port::tv::PLAN_REMEDY`, ahead of [`TV_OUT`]: a hull never lifts while a rig is out or
/// working a plan, by hand or from the queue (the queued depart waits on `TvOut`).
///
/// # Errors
///
/// As [`bay_gate`].
pub(crate) fn bay_gate_with(
    ctx: &impl Reads,
    view: &HullView<'_>,
    name: &str,
    skip: RigSkip,
) -> Result<(), DepartRefusal> {
    bay_gate_leaving(ctx, view, name, skip, None).map(|_| ())
}

/// **The units a live departure confirms leaving behind** (doc 32 cut CF.5; doc 27 Q-H10): the
/// rigs by bay slot, the detachment's units by number — `leave=1,2,#345` on `+ship/undock` or
/// `+ship/lift`.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct LeaveBehind {
    /// Rigs, by bay slot.
    pub slots: std::collections::BTreeSet<u8>,
    /// Detachment units, by number.
    pub units: std::collections::BTreeSet<ObjId>,
}

impl LeaveBehind {
    /// Whether it names nothing.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.slots.is_empty() && self.units.is_empty()
    }

    /// `leave=`'s value: bay slots and `#`-numbered units, comma-separated.
    ///
    /// # Errors
    ///
    /// [`LEAVE_USAGE`].
    pub fn parse(value: &str) -> Result<LeaveBehind, String> {
        let mut leave = LeaveBehind::default();
        for word in value.split(',').map(str::trim) {
            if let Some(number) = word.strip_prefix('#') {
                let unit = crate::port::families::strict_decimal_u32(number)
                    .filter(|n| *n != 0)
                    .ok_or_else(|| LEAVE_USAGE.to_owned())?;
                leave.units.insert(ObjId(unit));
            } else {
                let slot = word
                    .parse::<u8>()
                    .ok()
                    .filter(|n| *n != 0)
                    .ok_or_else(|| LEAVE_USAGE.to_owned())?;
                leave.slots.insert(slot);
            }
        }
        if leave.is_empty() {
            return Err(LEAVE_USAGE.to_owned());
        }
        Ok(leave)
    }
}

/// **The detachment's units out from `hull`** (doc 32 cut CF.5; Q-H10): every open DT flight the
/// hull launched that is not one of its rigs, with its phase.
fn detachment_out(
    ctx: &impl Reads,
    hull: ObjId,
    rigs: &[(u8, ObjId)],
) -> Result<Vec<(ObjId, crate::detachment::sortie::Phase, CanonicalId)>, ()> {
    let Some(h) = ctx
        .world()
        .module_state::<crate::detachment::sortie::SortieHandles>()
    else {
        return Ok(Vec::new());
    };
    let Some(index) = ctx.record(&h.index, &()).map_err(|_| ())? else {
        return Ok(Vec::new());
    };
    let mut out = Vec::new();
    for unit in &index.units {
        if rigs.iter().any(|(_, tv)| tv == unit) {
            continue;
        }
        let Some(head) = ctx.record(&h.heads, unit).map_err(|_| ())? else {
            continue;
        };
        let Some(flight) = ctx.record(&h.flights, &head.flight).map_err(|_| ())? else {
            continue;
        };
        if flight.carrier == hull && flight.phase.open() && flight.key.unit == *unit {
            out.push((*unit, flight.phase, flight.site.clone()));
        }
    }
    Ok(out)
}

/// [`bay_gate_with`] for a live departure (doc 32 cut CF.5; doc 27 Q-H10), answering the units
/// it leaves behind. With `leave` `None` (the plan, the queue) every unit out refuses as it
/// always has; with `Some` (`+ship/undock`, `+ship/lift`) a unit out — a rig out on the ground or
/// logged out elsewhere, or a detachment unit in the field — passes when `leave` names it, and
/// the refusal for any it does not name carries [`LEAVE_HINT`] listing every one. A unit mid-act
/// or on the ramp never passes. A rig left behind is not read for its hopper.
///
/// # Errors
///
/// As [`bay_gate`].
#[allow(clippy::too_many_lines)] // one ordered walk of the rigs, then the hoppers
pub(crate) fn bay_gate_leaving(
    ctx: &impl Reads,
    view: &HullView<'_>,
    name: &str,
    skip: RigSkip,
    leave: Option<&LeaveBehind>,
) -> Result<Vec<ObjId>, DepartRefusal> {
    use crate::port::tv::RigFlight;
    use crate::surface::act::{
        Where, doing_words, drilling_words, ramp_label, site_name, site_of_domain, where_is,
    };
    use DepartRefusalKind as K;
    let w = ctx.world();
    let hull = view.hull();
    let dark = || refusal(K::PlanDark, PLAN_DARK.replace("{name}", name));
    let mut left: Vec<ObjId> = Vec::new();
    // Each unit out the departure does not name: its label and its own refusal line.
    let mut unnamed: Vec<(String, String)> = Vec::new();
    // Doc 36a lane 3 (P0-5): a combat hull a tow loaded is cargo here too — and (doc 41 cuts
    // RS.9a/b, stories (d) and (e)) a carrier a tow loaded (a ship's hull in the bay is no rig),
    // and any hull aboard that is none of this carrier's live rigs and has no hopper vault at all
    // (a raid's bare hull, swept). A rig whose hopper exists but will not read is no cargo: the
    // departure plans dark on it (fails closed).
    let own: std::collections::BTreeSet<ObjId> = crate::port::tv::live_on_hull(w, hull)
        .into_iter()
        .map(|record| record.tv)
        .collect();
    let inert: std::collections::BTreeSet<_> = crate::port::vehicle::rigs_in_bay(w, view)
        .into_iter()
        .filter(|r| {
            crate::relay_foundry::cargo(w, r.tv)
                || crate::port::vehicle::combat_hull(w, r.tv)
                || crate::port::ship::hull_view(w, r.tv).is_some()
                || (!own.contains(&r.tv) && crate::port::vehicle::hopper_of(w, r.tv).is_none())
        })
        .map(|r| r.tv)
        .collect();
    // The rigs: the bay's placements and the live records naming the hull, by slot.
    let mut rigs: Vec<(u8, ObjId)> = crate::port::vehicle::rigs_in_bay(w, view)
        .iter()
        .map(|rig| (rig.slot, rig.tv))
        .collect();
    for record in crate::port::tv::live_on_hull(w, hull) {
        if !rigs.iter().any(|(_, tv)| *tv == record.tv) {
            rigs.push((record.slot, record.tv));
        }
    }
    // Doc 32 cut CF.5 (doc 27 Q-H10): the detachment's units out from this hull hold it as a rig
    // does, and a live departure may leave them as it may leave a rig.
    for (unit, phase, site) in detachment_out(ctx, hull, &rigs).map_err(|()| dark())? {
        if phase != crate::detachment::sortie::Phase::Field {
            return Err(refusal(
                K::TvOut,
                UNIT_BUSY
                    .replace("{unit}", &unit.0.to_string())
                    .replace("{name}", name),
            ));
        }
        if leave.is_some_and(|leave| leave.units.contains(&unit)) {
            left.push(unit);
            continue;
        }
        let line = UNIT_OUT
            .replace("{unit}", &unit.0.to_string())
            .replace("{site}", &site_name(w, &site))
            .replace("{name}", name);
        if leave.is_none() {
            return Err(refusal(K::TvOut, line));
        }
        unnamed.push((format!("#{}", unit.0), line));
    }
    if rigs.is_empty() {
        return left_or_refused(left, &unnamed);
    }
    rigs.sort_by_key(|(slot, tv)| (*slot == 0, *slot, *tv));
    if w.module_state::<PortHandles>().is_none() {
        return Err(dark());
    }
    let n_of = |slot: u8| {
        if slot == 0 {
            "?".to_owned()
        } else {
            slot.to_string()
        }
    };
    let ramp = ramp_label(w, hull);
    // The pad the hull is settled on, when it is a site's: there `+tv/{n} recover` works, so
    // `TV_OUT` names it; anywhere else only staff can bring a rig in (`TV_AWAY`; decision 21,
    // the fixer round's item 2).
    let pad = match berth_of(w, hull) {
        Berth::Docked { def, .. } if def.site.is_some() => Some(port_name(def)),
        Berth::Docked { .. } | Berth::UnderWay | Berth::Elsewhere => None,
    };
    for (slot, tv) in &rigs {
        if inert.contains(tv) {
            continue;
        }
        // Doc 20 cut SM.11 (the reviewer's F4): the dry run behind an await reads only the rigs
        // the await does not wait for.
        match skip {
            RigSkip::All => continue,
            RigSkip::Slot(n) if n == *slot => continue,
            RigSkip::Slot(_) | RigSkip::None => {}
        }
        // The one reader the lease return and the repossession share (the fixer round's
        // item 1), so the three cannot drift.
        let flight = match crate::port::tv::rig_flight(ctx, *tv) {
            Ok(flight) => flight,
            Err(error) => {
                tracing::warn!(tv = tv.0, %error, "tacsim: a departure could not read a rig's excursion record");
                return Err(dark());
            }
        };
        let place = where_is(w, *tv);
        let in_bay = place == (Where::Bay { hull });
        if let RigFlight::Busy { kind, params, .. } = &flight {
            return Err(refusal(
                K::TvOut,
                TV_BUSY
                    .replace("{n}", &n_of(*slot))
                    .replace("{doing}", &doing_words(*kind, params, &ramp))
                    .replace("{name}", name),
            ));
        }
        // A run in flight (doc 20 cut SM.7; the SM.7 lead's pre-commit round, item 2): busy
        // until it ends, and the remedy is the stop — a recover would refuse a drilling rig.
        if let RigFlight::Drilling { pocket, .. } = &flight {
            return Err(refusal(
                K::TvOut,
                format!(
                    "{}{}",
                    TV_BUSY
                        .replace("{n}", &n_of(*slot))
                        .replace("{doing}", &drilling_words(pocket))
                        .replace("{name}", name),
                    crate::port::tv::RUN_STOP_REMEDY.replace("{n}", &n_of(*slot))
                ),
            ));
        }
        // Doc 20 cut SM.11 (the brief's 3.9): a rig working a plan holds the hull too — busy,
        // with the clear as its remedy — ahead of `TV_OUT`.
        if let RigFlight::Planning { .. } = &flight {
            return Err(refusal(
                K::TvOut,
                format!(
                    "{}{}",
                    TV_BUSY
                        .replace("{n}", &n_of(*slot))
                        .replace("{doing}", crate::port::tv::PLAN_DOING)
                        .replace("{name}", name),
                    crate::port::tv::PLAN_REMEDY.replace("{n}", &n_of(*slot))
                ),
            ));
        }
        let open = match &flight {
            RigFlight::Out { site } => Some(site),
            RigFlight::Idle
            | RigFlight::Busy { .. }
            | RigFlight::Drilling { .. }
            | RigFlight::Planning { .. } => None,
        };
        if !in_bay || open.is_some() {
            let named = match (open, place) {
                (Some(site), _) => Some(site_name(w, site)),
                (None, Where::Ground { domain, .. }) => {
                    site_of_domain(w, domain).map(|entry| site_name(w, &entry))
                }
                (None, Where::Bay { .. } | Where::Elsewhere) => None,
            };
            let line = match &pad {
                Some(pad) => {
                    let site = named.unwrap_or_else(|| match place {
                        Where::Ground { .. } => "the ground".to_owned(),
                        Where::Bay { .. } | Where::Elsewhere => pad.clone(),
                    });
                    TV_OUT
                        .replace("{n}", &n_of(*slot))
                        .replace("{site}", &site)
                        .replace("{name}", name)
                }
                None => TV_AWAY
                    .replace("{n}", &n_of(*slot))
                    .replace(
                        "{where}",
                        &named.map_or_else(
                            || "away from her bay".to_owned(),
                            |site| format!("on {site}"),
                        ),
                    )
                    .replace("{name}", name),
            };
            // Doc 32 cut CF.5 (Q-H10): a live departure may leave it behind, by name.
            match leave {
                Some(leave) if leave.slots.contains(slot) => left.push(*tv),
                Some(_) => unnamed.push((n_of(*slot), line)),
                None => return Err(refusal(K::TvOut, line)),
            }
        }
    }
    if !unnamed.is_empty() {
        return left_or_refused(left, &unnamed);
    }
    for (slot, tv) in &rigs {
        if inert.contains(tv) || left.contains(tv) {
            continue;
        }
        let (kg, _) = crate::port::tv::hopper_load_of(ctx, *tv).map_err(|error| {
            tracing::warn!(tv = tv.0, %error, "tacsim: a departure could not read a rig's hopper");
            dark()
        })?;
        if kg > 0 {
            // Doc 20 cut SM.8 (reviewer F6, decision R5): on a site's pad the unload and the dump
            // both work; anywhere else neither does, so the line names staff. A rig in the bay
            // with a queued unload (`RigRecord::queued`) is not busy (`rig_flight` reads it Idle):
            // its loaded hopper holds the hull here until the unload lands.
            let template = if pad.is_some() {
                HOPPER_LOADED
            } else {
                HOPPER_LOADED_AWAY
            };
            return Err(refusal(
                K::HopperLoaded,
                template
                    .replace("{n}", &n_of(*slot))
                    .replace("{t}", &(kg / 1_000).to_string())
                    .replace("{name}", name),
            ));
        }
    }
    Ok(left)
}

/// **The bay gate's answer for the units out** (doc 32 cut CF.5): the units left behind, or the
/// first unnamed unit's own line with [`LEAVE_HINT`] listing every one.
fn left_or_refused(
    left: Vec<ObjId>,
    unnamed: &[(String, String)],
) -> Result<Vec<ObjId>, DepartRefusal> {
    let Some((_, line)) = unnamed.first() else {
        return Ok(left);
    };
    let list: Vec<&str> = unnamed.iter().map(|(label, _)| label.as_str()).collect();
    Err(refusal(
        DepartRefusalKind::TvOut,
        format!("{line}{}", LEAVE_HINT.replace("{list}", &list.join(","))),
    ))
}

/// **A planner refusal the departure names** (doc 20 cut SM.2, D-20-3; doc 18 cut IC9):
/// the landing law ([`LANDING_REFUSED`]), the payload rail ([`OVERLOADED`]) and an hour or a limit of
/// fuel that cannot be kept, for the hull `name` and the destination `port`, where the departure keeps
/// `maneuver_t`; any other refusal is handed back for the caller to log as a dark plan.
///
/// # Errors
///
/// The planner's own refusal when the departure has no sentence for it.
pub(crate) fn plan_refusal(
    w: &World,
    name: &str,
    port: &str,
    error: PlanError,
    maneuver_t: u64,
) -> Result<DepartRefusal, PlanError> {
    use DepartRefusalKind as K;
    if let Some(line) = aim::refused_line(w, name, port, &error, maneuver_t) {
        let kind = match error {
            PlanError::FuelTooLittle { .. } => K::TankShort,
            PlanError::StoresTooFew { .. } => K::StoresShort,
            _ => K::Unkept,
        };
        return Ok(refusal(kind, line));
    }
    match error {
        PlanError::Landing {
            place,
            body,
            twr_permille,
        } => Ok(refusal(
            K::Landing,
            landing_line(w, name, &place, &body, twr_permille),
        )),
        PlanError::Overloaded {
            payload_kg,
            ceiling_kg,
        } => Ok(refusal(
            K::Overloaded,
            OVERLOADED
                .replace("{name}", name)
                .replace("{payload}", &tonnes_over(payload_kg, ceiling_kg))
                .replace("{ceiling}", &(ceiling_kg / 1_000).to_string()),
        )),
        other => Err(other),
    }
}

/// **What a planned departure holds back, checked** (doc 20 cut SM.2, Q-20-7, decision 7;
/// doc 18 cut IC9's tank and locker; factored by the SM.2 fixer so the queue's dry run
/// reads the filing's own checks): at a site berth the stay's charge is added to `plan`
/// ([`charge_stay`], so the crew-days printed are the ones filed); for a `site`
/// destination the leg home ([`site_reserve`]) must fit beside the passage
/// ([`SITE_TANK_SHORT`], [`SITE_STORES_SHORT`]); then the passage alone ([`TANK_SHORT`],
/// [`STORES_SHORT`]). `here` is the departure berth, `port` the destination's name, `name`
/// the hull's. Answers the arrival row a site destination files.
///
/// # Errors
///
/// [`DepartRefusal`], typed: `Landing` when the leg home cannot lift, `TankShort` /
/// `StoresShort`, and `PlanDark` (logged) when the charge or the reserve cannot be read.
#[allow(clippy::too_many_arguments)] // the filing's whole context
fn hold_back(
    w: &World,
    hull: ObjId,
    name: &str,
    basis: &Basis,
    readings: &[gauges::Reading],
    port: &str,
    here: &PortDef,
    site: Option<&PortDef>,
    plan: &mut PassagePlan,
) -> Result<Option<SiteArrival>, DepartRefusal> {
    use DepartRefusalKind as K;
    let dark = || refusal(K::PlanDark, PLAN_DARK.replace("{name}", name));
    // Doc 20 cut SM.2 (Q-20-7; lead ruling 5): lifting from a site charges the stay, inside
    // this burn — capped so the locker still covers this leg.
    if let Berth::Docked { def, map } = berth_of(w, hull) {
        charge_stay(w, hull, (def, map), basis, plan).map_err(|error| {
            tracing::warn!(hull = hull.0, %error, "tacsim: a departure could not charge the stay");
            dark()
        })?;
    }
    // Doc 20 cut SM.2 (decision 7): a departure for a site holds back the leg home.
    let mut arrival: Option<SiteArrival> = None;
    if let Some(site) = site {
        let reserve = match site_reserve(w, basis, plan, site, &here.venue, PLAN_WINDOW_DAYS) {
            Ok(reserve) => reserve,
            Err(PlanError::Landing {
                place,
                body,
                twr_permille,
            }) => {
                return Err(refusal(
                    K::Landing,
                    landing_line(w, name, &place, &body, twr_permille),
                ));
            }
            Err(error) => {
                tracing::warn!(hull = hull.0, %error, "tacsim: a departure could not plan the leg home");
                return Err(dark());
            }
        };
        let needs = (
            plan.burn_t.saturating_add(reserve.burn_t),
            u64::from(plan.crew_days).saturating_add(u64::from(reserve.crew_days)),
        );
        if let Some(short) = short_of(w, basis, port, here, None, true, needs, readings) {
            return Err(short);
        }
        arrival = Some(SiteArrival {
            locker: basis.locker.saturating_sub(u64::from(plan.crew_days)),
            home_crew_days: reserve.crew_days,
            souls: basis.occupants,
        });
    }
    let hour = plan.asked.and_then(|asked| asked.arrive_ic);
    let needs = (plan.burn_t, u64::from(plan.crew_days));
    if let Some(short) = short_of(w, basis, port, here, hour, false, needs, readings) {
        return Err(short);
    }
    Ok(arrival)
}

/// **The refusal of a departure whose tank or locker is short** of what she `needs`, tonnes to burn and
/// crew-days, with what is kept for maneuvers beside the burn, and what to buy, where it is sold here and she can hold it; `None` when both are enough. For the passage
/// to `port` from `here`, by the `hour` that was named, or with the leg home from a mining site
/// (`with_home`).
#[allow(clippy::too_many_arguments)] // the refusal's whole context
fn short_of(
    w: &World,
    basis: &Basis,
    port: &str,
    here: &PortDef,
    hour: Option<i64>,
    with_home: bool,
    needs: (u64, u64),
    readings: &[gauges::Reading],
) -> Option<DepartRefusal> {
    use DepartRefusalKind as K;
    let aboard = needs.0.saturating_add(basis.maneuver_t);
    let short = (
        aboard.saturating_sub(basis.own_tank()),
        needs.1.saturating_sub(basis.locker),
    );
    let (kind, line) = match (short, with_home) {
        ((0, 0), _) => return None,
        ((0, _), true) => (K::StoresShort, SITE_STORES_SHORT.to_owned()),
        ((0, _), false) => (K::StoresShort, STORES_SHORT.to_owned()),
        (_, true) => (K::TankShort, SITE_TANK_SHORT.to_owned()),
        (_, false) => {
            let line = hour.map_or_else(
                || TANK_SHORT.to_owned(),
                |ic| aim::OVER_TANK.replace("{hour}", &aim::hour_text(w, ic)),
            );
            (K::TankShort, line)
        }
    };
    let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
    let sold = |kind| {
        goods
            .and_then(|goods| consumable_good(goods, kind))
            .is_some_and(|good| here.authors_ask(&good))
    };
    let lacks = [
        (short.0, "t of reaction mass", Consumable::Propellant),
        (short.1, "crew-days of stores", Consumable::Provisions),
    ];
    let lacks = lacks.iter().filter(|(n, ..)| *n > 0);
    let all_sold = lacks.clone().all(|(_, _, kind)| sold(*kind));
    let list: Vec<String> = lacks.map(|(n, unit, _)| format!("{n} {unit}")).collect();
    let list = list.join(" and ");
    let tank = most_of(w, readings, Consumable::Propellant);
    let locker = most_of(w, readings, Consumable::Provisions);
    let mut most = String::new();
    if aboard.saturating_add(basis.held) > tank {
        most.push_str(&format!(" Her tank takes {tank} t at most."));
    }
    if needs.1 > locker {
        most.push_str(&format!(" Her locker takes {locker} crew-days at most."));
    }
    let to_buy = if all_sold && most.is_empty() {
        format!(" Buy {list}.")
    } else {
        format!(" She is {list} short.{most}")
    };
    let line = basis
        .told_tank(&aim::told_kept(&line, basis.maneuver_t))
        .replace("{port}", port)
        .replace("{burn}", &needs.0.to_string())
        .replace("{days}", &needs.1.to_string())
        .replace("{have}", &basis.locker.to_string())
        .replace(NOTHING_BURNED, &format!("{to_buy}{NOTHING_BURNED}"));
    Some(refusal(kind, line))
}

/// **The passage from `def` at the weight that she leaves with** ([`departing`]), with what a stay on a pad
/// has cost.
///
/// # Errors
///
/// The planner's.
pub(crate) fn bound_leaving(
    w: &World,
    hull: ObjId,
    basis: &Basis,
    readings: &[gauges::Reading],
    def: &PortDef,
    bound: &Bound,
    site: Option<&PortDef>,
) -> Result<Leaving, PlanError> {
    let plan = with_stay(w, hull, def, bound);
    departing(
        w,
        basis,
        readings,
        &plan,
        site.map(|site| (site, &def.venue)),
    )
}

/// The planner of the passage of `hull` from `def` to `bound`, with what a stay on a pad has cost.
pub(crate) fn with_stay<'a>(
    w: &'a World,
    hull: ObjId,
    def: &'a PortDef,
    bound: &'a Bound,
) -> impl Fn((&Sky, &crate::pack::RulesPack), &Basis) -> Result<PassagePlan, PlanError> + 'a {
    move |lane, basis| {
        let mut plan = plan_bound_on_sky(w, lane, basis, def, bound)?;
        if let Berth::Docked { def, map } = berth_of(w, hull) {
            charge_stay(w, hull, (def, map), basis, &mut plan)?;
        }
        Ok(plan)
    }
}

/// Why a departure is not cleared, with the passage that it is about where there is one.
pub(crate) type NotCleared = (DepartRefusal, Option<Box<PassagePlan>>);

/// **The passage of a departure, checked** against what is aboard ([`plan_bound`], [`hold_back`]), and what a
/// site destination files. With the fuel aboard for thrust all the way it is that flight. Where more
/// would still have to be bought, a bare departure flies the soonest flight when what is aboard is enough
/// for that ([`soonest_flyable`]). A refusal has the figures of the weight that she leaves with, so what it
/// tells her to buy is enough.
///
/// # Errors
///
/// [`NotCleared`].
pub(crate) fn cleared_plan(
    w: &World,
    hull: ObjId,
    basis: &Basis,
    readings: &[gauges::Reading],
    def: &PortDef,
    bound: &Bound,
    site: Option<&PortDef>,
) -> Result<(PassagePlan, Option<SiteArrival>), NotCleared> {
    use DepartRefusalKind as K;
    let name = name_of(w, hull);
    let port = &bound.dest.port;
    let checked = |mut plan: PassagePlan| match hold_back(
        w, hull, &name, basis, readings, port, def, site, &mut plan,
    ) {
        Ok(arrival) => Ok((plan, arrival)),
        Err(refused) => Err((refused, Some(Box::new(plan)))),
    };
    let planned = plan_bound(w, hull, basis, def, bound).map_err(|refused| (refused, None));
    let (refused, plan) = match planned.and_then(checked) {
        Err((refused, plan))
            if matches!(refused.kind, K::TankShort | K::StoresShort | K::Unkept) =>
        {
            (refused, plan)
        }
        done => return done,
    };
    let leaving = match bound_leaving(w, hull, basis, readings, def, bound, site) {
        Ok(leaving) => leaving,
        Err(error) => {
            let told = plan_refusal(w, &name, port, error, basis.maneuver_t);
            return Err((told.unwrap_or(refused), plan));
        }
    };
    if basis.asked.is_none() && leaving.is_aboard(basis) {
        // [`hold_back`] charges the stay itself.
        let mut plan = leaving.plan;
        plan.crew_days = plan.crew_days.saturating_sub(plan.landed_crew_days);
        plan.landed_crew_days = 0;
        plan.asked = None;
        return checked(plan);
    }
    let hour = basis.asked.and_then(|asked| asked.arrive_ic);
    let needs = if site.is_some() || leaving.tank > basis.tank {
        (leaving.tank.saturating_sub(basis.kept()), leaving.locker)
    } else {
        (leaving.plan.burn_t, leaving.locker)
    };
    let refused =
        short_of(w, basis, port, def, hour, site.is_some(), needs, readings).unwrap_or(refused);
    Err((refused, Some(Box::new(leaving.plan))))
}

/// **A ship that may ask for clearance**: what [`clearance_open`] read of her and her berth.
pub(crate) struct Berthed<'w> {
    burn: mush_core::DefinitionRef,
    last_seq: u32,
    told: u32,
    departed: Option<Departed>,
    view: HullView<'w>,
    airlock: ObjId,
    def: &'w PortDef,
}

/// **What the market has promised holds her**: goods not yet aboard or not yet gone, or the ship
/// herself on sale.
fn promised(w: &World, hull: ObjId, view: &HullView<'_>, name: &str) -> Result<(), DepartRefusal> {
    use DepartRefusalKind as K;
    // Lead ruling L13: promised goods hold the hull.
    if let Some(vault) = hold_vault(w, view) {
        match goods_pending_aboard(w, EndpointRef(vault)) {
            Some(Pending::Quote(quote)) => {
                return Err(refusal(
                    K::GoodsComing,
                    GOODS_COMING
                        .replace("{quote}", &quote.to_string())
                        .replace("{name}", name),
                ));
            }
            Some(Pending::Listing(listing)) => {
                return Err(refusal(
                    K::ListingHolds,
                    LISTING_HOLDS
                        .replace("{listing}", &listing.to_string())
                        .replace("{name}", name),
                ));
            }
            Some(Pending::Sale(quote)) => {
                let line = GOODS_LEAVING
                    .replace("{quote}", &quote.to_string())
                    .replace("{name}", name);
                return Err(DepartRefusal {
                    offer: Some(format!("+market/accept {quote}")),
                    ..refusal(K::GoodsLeaving, line)
                });
            }
            None => {}
        }
    }
    // Doc 48e (48d H-09): a hull on sale is sold where she lies (Q-48-6), so she does not leave.
    if mush_market::asset_on_sale(w, hull) {
        return Err(refusal(
            K::ListingHolds,
            HULL_ON_SALE.replace("{name}", name),
        ));
    }
    Ok(())
}

/// **Whether `pilot` may ask for `hull`'s clearance now**: the first checks of
/// [`prepare_departure`], which need no destination. `port.fleet` asks it too. `book` reads the
/// passenger book.
///
/// # Errors
///
/// [`DepartRefusal`], typed.
pub(crate) fn clearance_open<'w>(
    w: &'w World,
    pilot: ObjId,
    hull: ObjId,
    book: impl FnOnce() -> Result<Vec<crate::port::passenger::store::Booking>, String>,
) -> Result<Berthed<'w>, DepartRefusal> {
    use DepartRefusalKind as K;
    let Some(burn) = w
        .module_state::<PortHandles>()
        .and_then(|handles| handles.burn.clone())
    else {
        return Err(refusal(K::Unwired, UNDOCK_UNWIRED.to_owned()));
    };
    let name = name_of(w, hull);
    // Doc 23 cut S.2 (V5): a filing keeps the last departure.
    let (last_seq, told, departed) = match w
        .module_state::<TacsimStore>()
        .map_or(VoyageState::Absent, |store| store.voyage_state(hull))
    {
        VoyageState::Unreadable => {
            return Err(refusal(K::VoyageDark, VOYAGE_DARK.replace("{name}", &name)));
        }
        VoyageState::Present(voyage) => {
            if let Some(pending) = &voyage.pending {
                return Err(refusal(
                    K::Cleared,
                    UNDOCK_CLEARED
                        .replace("{name}", &name)
                        .replace("{port}", &venue_name(w, &pending.to_venue)),
                ));
            }
            (voyage.last_seq, voyage.told, voyage.departed.clone())
        }
        VoyageState::Absent => (0, 0, None),
    };
    let Some(view) = hull_view(w, hull) else {
        let line = no_charter(w, pilot).to_string();
        return Err(refusal(K::PlanDark, line));
    };
    if matches!(berth_of(w, hull), Berth::UnderWay) {
        return Err(refusal(
            K::UnderWay,
            UNDOCK_UNDER_WAY.replace("{name}", &name),
        ));
    }
    let Some(airlock) = view.airlock() else {
        return Err(refusal(K::NotAboard, NOT_ABOARD.replace("{name}", &name)));
    };
    if !aboard(w, hull, pilot) {
        return Err(refusal(K::NotAboard, NOT_ABOARD.replace("{name}", &name)));
    }
    let Berth::Docked { def, map } = berth_of(w, hull) else {
        return Err(refusal(K::NotDocked, NOT_DOCKED.replace("{name}", &name)));
    };
    if let Some(line) = crate::port::passenger::departure_refusal(w, hull, book()) {
        return Err(refusal(K::PlanDark, line.to_owned()));
    }
    // Doc 36 cut GC.3 (Q-36-8): the carrier's loss table — a destroyed drive refuses lift, a
    // wrecked hull never lifts again.
    if let Some(line) = crate::carrier_damage::lift_refusal(w, hull) {
        return Err(refusal(K::Damaged, line));
    }
    // Doc 36 cut GC.4 (Q-36-15): the bay gate counts mass and volume as well as rigs.
    if let Some(line) = crate::surface::tow::bay_over_line(w, hull, &name) {
        return Err(refusal(K::BayOver, line));
    }
    // Doc 41 cut RS.7 (Q-41-25), doc 50 unit LW.2 (Q-50-38, Q-50-68): a fine of this port's
    // holder past its grace against her answerer holds her here, and only at that polity's ports.
    if let Some(line) =
        crate::surface::security::quarantine_line(w, hull, &map.entry, (&name, &port_name(def)))
    {
        return Err(refusal(K::Quarantined, line));
    }
    promised(w, hull, &view, &name)?;
    Ok(Berthed {
        burn,
        last_seq,
        told,
        departed,
        view,
        airlock,
        def,
    })
}

/// **Where a departure is bound.**
#[derive(Clone, Debug)]
pub(crate) struct Bound {
    /// The port, or the orbital cluster or body in open space.
    pub(crate) dest: Destination,
    /// In open space: the body that she is flown to.
    pub(crate) body: Option<CanonicalId>,
}

/// **Where `word` takes a live departure from `def`**: a port that `def` clears for, else an orbital
/// cluster or a body. `+ship/undock` and `port.passage` ask it.
///
/// # Errors
///
/// [`DepartRefusalKind::NoRoute`].
pub(crate) fn bound_for(w: &World, def: &PortDef, word: &str) -> Result<Bound, DepartRefusal> {
    let dests = destinations(w, def);
    if let Some(dest) = match_destination(&dests, word) {
        return Ok(Bound {
            dest: dest.clone(),
            body: None,
        });
    }
    let Some((venue, port, body)) = resolve_space_undock_destination(w, word) else {
        let line = no_route(&port_name(def), &dests);
        return Err(refusal(DepartRefusalKind::NoRoute, line));
    };
    let routes = def.routes.values().next().cloned().unwrap_or_default();
    Ok(Bound {
        dest: Destination {
            venue,
            port,
            routes,
        },
        body: Some(body),
    })
}

/// [`plan_bound`] over a sky and lane the caller built once ([`lane_sky_of`]).
///
/// # Errors
///
/// Any planner refusal.
pub(crate) fn plan_bound_on_sky(
    w: &World,
    lane: (&Sky, &crate::pack::RulesPack),
    basis: &Basis,
    def: &PortDef,
    bound: &Bound,
) -> Result<PassagePlan, PlanError> {
    let routes = &bound.dest.routes;
    match &bound.body {
        Some(body) => {
            let asked = basis.spec.drive.throttle_permille != DEFAULT_THROTTLE_PERMILLE;
            plan_space_undock_on(w, basis, &def.location, body, routes, asked)
        }
        None => plan_on_sky(lane, basis, routes),
    }
}

/// **The passage to `bound` from `def`**, on `basis` with the captain's options applied.
///
/// # Errors
///
/// [`plan_refusal`]'s, or [`DepartRefusalKind::PlanDark`] (logged).
pub(crate) fn plan_bound(
    w: &World,
    hull: ObjId,
    basis: &Basis,
    def: &PortDef,
    bound: &Bound,
) -> Result<PassagePlan, DepartRefusal> {
    let lane = lane_sky_of(w, basis.version);
    let plan = lane.and_then(|(sky, pack)| plan_bound_on_sky(w, (&sky, pack), basis, def, bound));
    plan.map_err(|error| {
        let name = name_of(w, hull);
        plan_refusal(w, &name, &bound.dest.port, error, basis.maneuver_t).unwrap_or_else(|error| {
            tracing::warn!(hull = hull.0, %error, "tacsim: a departure could not plan the passage");
            refusal(
                DepartRefusalKind::PlanDark,
                PLAN_DARK.replace("{name}", &name),
            )
        })
    })
}

/// **Every check before a departure is filed, then the filing** (doc 18 cut IC9's
/// `+ship/undock` body, factored for IC11's depart step; lead rulings L4, L13, L14,
/// L21, L28 of IC9, L8 of IC11): exactly the undock's refusals in its order — the
/// burn wired, the sailing papers, the berth, the pilot aboard, the goods not yet
/// aboard, the route, the plan, the tank and the locker, the launch dry run, the
/// sequence, the check and the key — each typed. The plan is made **now**: the burn's
/// prepare refuses a future `depart_ic`, so a queued `at=` is the order arm's due gate,
/// never a future-dated plan (L8). Writes nothing.
///
/// # Errors
///
/// [`DepartRefusal`], typed.
#[allow(clippy::too_many_lines)] // one ordered refusal list
pub(crate) fn prepare_departure(
    ctx: &impl Reads,
    pilot: ObjId,
    hull: ObjId,
    dest_word: &str,
    options: &PassageOptions,
    queued: Queued,
) -> Result<DepartFiling, DepartRefusal> {
    use DepartRefusalKind as K;
    let w = ctx.world();
    let Berthed {
        burn,
        last_seq,
        told,
        departed,
        view,
        airlock,
        def,
    } = clearance_open(w, pilot, hull, || crate::port::passenger::store::list(ctx))?;
    let name = name_of(w, hull);
    let dark = || refusal(K::PlanDark, PLAN_DARK.replace("{name}", &name));
    // Doc 18 cut IC14 row 25: a queued depart resolves its stored venue word exactly;
    // the live `+ship/undock` keeps the prefix matcher.
    let bound = match queued {
        Queued::Live => bound_for(w, def, dest_word)?,
        Queued::Order { .. } => {
            let dests = destinations(w, def);
            let found = match_destination_exact(&dests, dest_word);
            let dest =
                found.ok_or_else(|| refusal(K::NoRoute, no_route(&port_name(def), &dests)))?;
            Bound {
                dest: dest.clone(),
                body: None,
            }
        }
    };
    // Doc 20 cut SM.2 (lead override 3): a site whose pad is not ready takes no
    // departure (its lines never gate the desk, so they gate the passage here).
    let site_dest = match bound.body {
        None => site_gate(w, &bound.dest)?,
        Some(_) => None,
    };
    let port = bound.dest.port.clone();
    // Doc 32 cut CF.3 (Q-H10): a carrier in a field is the field's until it settles. Doc 32 F-6
    // (cut CF.7): a live departure may take it out of the field, on the bay gate's confirmation
    // below; a queued one never presumes it.
    if queued != Queued::Live
        && let Some(line) = crate::field::carrier::departure_refusal(w, hull)
    {
        return Err(refusal(K::InField, line));
    }
    // Doc 20 cut SM.3b (lead ruling 7): every rig in the bay, every hopper empty. Doc 32 cut CF.5
    // (doc 27 Q-H10): or, live, every unit out named by the pilot's `leave=`.
    let left_behind = bay_gate_leaving(
        ctx,
        &view,
        &name,
        RigSkip::None,
        matches!(queued, Queued::Live).then_some(&options.leave),
    )?;
    // Doc 39 cut IN.10 (Q-39-34): a house ferry sails with the house's hands, one soul, under its
    // DARK helm (a Thing, never counted aboard); doc 41 cut RS.6b: as does a recovery house's
    // hull under its dispatcher.
    let souls = occupants(w, airlock).max(u32::from(
        crate::port::pools::ferry_hull(w, pilot) == Some(hull)
            || crate::port::house::is_dispatcher_of(w, hull, pilot)
            // Doc 48 unit EX.10: a hauling house's hull under its helm.
            || crate::port::hauler::hauler_hull(w, pilot) == Some(hull),
    ));
    let basis = basis(ctx, &view, souls).map_err(|error| {
        tracing::warn!(hull = hull.0, %error, "tacsim: a departure could not read the passage's basis");
        dark()
    })?;
    if bound.body.is_some() && options.aim != Aim::default() {
        return Err(refusal(K::Unkept, aim::NOT_IN_SPACE.to_owned()));
    }
    let leaves = (queued != Queued::Live).then_some(w.now());
    let basis = apply_options(w, basis, options, leaves);
    // Doc 20 cut SM.2: the stay's charge, the leg home a site holds back, the tank and the
    // locker — the checks the queue's dry run reads through the same function.
    let site = site_dest.as_ref().map(|(_, site)| *site);
    let readings = ship::readings_of(ctx, &view).unwrap_or_default();
    let (plan, arrival) = match cleared_plan(w, hull, &basis, &readings, def, &bound, site) {
        Ok(cleared) => cleared,
        Err((mut refused, _)) => {
            // B-575: a live departure whose tank or locker is short names what would do, as
            // `+ship/plan` does; none for a body in open space, where the server chooses it. A
            // queued depart's waiting note keeps the bare sentence: the hint moves with the sky,
            // and a note is re-told whenever its text changes.
            if queued == Queued::Live
                && matches!(refused.kind, K::TankShort | K::StoresShort)
                && bound.body.is_none()
                && let Some(goods) = w.module_state::<TacsimStore>().and_then(TacsimStore::goods)
                && let Some(hint) = fit_hint(
                    w,
                    goods,
                    &basis,
                    &readings,
                    &bound.dest.routes,
                    &port,
                    site.map(|site| (site, &def.venue)),
                )
            {
                refused.line = format!("{}\n{hint}", refused.line);
            }
            return Err(refused);
        }
    };
    // Lead ruling L28 (reviewer F2): the launch, dry-run before anything is
    // burned — the route materializes at the version the plan was made at, and
    // mush-sim would depart it now.
    let store = w.module_state::<TacsimStore>().ok_or_else(dark)?;
    let Some(def_route) = store.route_in_world(w, &plan.route) else {
        tracing::warn!(hull = hull.0, route = %plan.route, "tacsim: a departure: the planned route does not materialize");
        return Err(dark());
    };
    let same_version = store.route_source(w, &def_route).is_some_and(|(pack, _)| {
        pack.manifest().id().as_str() == LANE_PACK && pack.manifest().version() == basis.version
    });
    if !same_version {
        tracing::warn!(hull = hull.0, route = %plan.route, version = basis.version, "tacsim: a departure: the route does not materialize at the plan's lane version");
        return Err(dark());
    }
    // Doc 32 F-6 (cut CF.7) × P2-MOD-23: a live departure of a carrier currently held by
    // a running IC field is only a pre-exit dry run here (`undock_as` requests the field
    // host to break the carrier off first and re-runs `prepare_departure` once it is out).
    // Excuse only the carrier root's own IC-field deployment mark during that pre-exit dry
    // run; queued orders, non-field deployments, IC custody holds, deployed subtree nodes,
    // and the post-exit filing/launch itself all run strict `mush_sim::depart_ineligible`.
    let live_field_exit = queued == Queued::Live && crate::field::field_of_unit(w, hull).is_some();
    let launch_refusal = if live_field_exit {
        mush_sim::depart_ineligible_after_field_exit(w, hull, &def_route)
    } else {
        mush_sim::depart_ineligible(w, hull, &def_route)
    };
    if let Some(why) = launch_refusal {
        tracing::info!(hull = hull.0, %why, "tacsim: a departure: the launch dry run refused");
        return Err(refusal(
            K::PortClosed,
            PORT_CLOSED
                .replace("{name}", &name)
                .replace("{port}", &port),
        ));
    }
    let Some(seq) = last_seq.checked_add(1) else {
        tracing::error!(
            hull = hull.0,
            "tacsim: a departure: the burn sequence is exhausted"
        );
        return Err(dark());
    };
    let lane = CanonicalId::new(LANE_PACK).map_err(|_| dark())?;
    let (order, attempt) = match queued {
        Queued::Live => (None, 1),
        Queued::Order { order, attempt } => (Some(order), attempt),
    };
    let pending = PendingVoyage {
        seq,
        pilot,
        to_venue: bound.dest.venue,
        vault: basis.vault.0,
        occupants: basis.occupants,
        payload_kg: basis.payload,
        route_pack: lane,
        route_version: basis.version,
        unit_definition: basis.digest,
        plan,
        order,
        attempt,
        filed_ic: basis.depart_ic,
        filed_at: w.now(),
        arrival,
        carried: basis.carried.clone(),
        left_behind,
        terms: crate::space::duty::live_terms(w),
    };
    let voyage = Voyage {
        schema: VOYAGE_SCHEMA,
        hull,
        last_seq,
        told,
        pending: Some(pending),
        arrival: None,
        departed,
    };
    if voyage.check().is_err() {
        tracing::error!(
            hull = hull.0,
            "tacsim: a departure: the filed passage does not check"
        );
        return Err(dark());
    }
    let key_text = match queued {
        Queued::Live => format!("{BURN_KEY_PREFIX}{}/undock/{seq}", hull.0),
        Queued::Order { order, attempt } => {
            format!("{BURN_KEY_PREFIX}{}/{order}/{attempt}", hull.0)
        }
    };
    let Ok(key) = IdempotencyKeyText::parse_canonical(key_text) else {
        tracing::error!(
            hull = hull.0,
            "tacsim: a departure: the burn's key did not form"
        );
        return Err(dark());
    };
    Ok(DepartFiling {
        voyage,
        port,
        key,
        seq,
        burn,
    })
}

/// **`+ship/undock <port>`** (doc 18 §4.4 "`+ship/undock <port>` (live, at=now
/// only)"; lead rulings L4, L13, L14, L21, L28): the usage, the charter, then every
/// check of [`prepare_departure`] before any write, then the voyage document and ONE
/// `tacsim_port_burn` submission as the actor.
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line, and on every refusal nothing is written.
pub(crate) fn undock_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().to_owned();
    let lift = ctx.switches.has("lift");
    undock_as(ctx, &raw, lift)
}

/// **`+ship/undock` (or, `lift`, `+ship/lift`) with `raw` as its arguments**, as `ctx.actor`:
/// the command's body, which the field host also runs as the pilot once a departing carrier is
/// out of a running field (doc 32 F-6; `crate::field::exit`).
///
/// # Errors
///
/// The command's refusals.
pub(crate) fn undock_as(ctx: &mut Ctx<'_>, raw: &str, lift: bool) -> Result<(), CmdError> {
    let actor = ctx.actor;
    // Doc 20 cut SM.2: `+ship/lift` is this verb, worded for a pad.
    let usage = if lift { LIFT_USAGE } else { UNDOCK_USAGE };
    // An hour that is far off is asked about once more.
    let (typed, go) = crate::surface::retrieval::split_go(raw);
    let typed = typed.as_str();
    if typed.split_whitespace().all(|token| token.contains('=')) {
        return Err(CmdError::msg(usage));
    }
    let args = parse_args(typed)?;
    let Some(word) = args.word.clone() else {
        return Err(CmdError::msg(usage));
    };
    let options = options_of(ctx.w, &args)?;
    let Some(charter) = helm_of(ctx.w, actor) else {
        return Err(no_charter(ctx.w, actor));
    };
    let filing = prepare_departure(ctx, actor, charter.hull, &word, &options, Queued::Live)?;
    let far = far_hour(ctx.w, &options.aim);
    if let (Some(span), false, Some(pending)) = (&far, go, &filing.voyage.pending) {
        let plan = &pending.plan;
        let command = format!("+ship/{} {typed} go", if lift { "lift" } else { "undock" });
        let hour = aim::hour_text(ctx.w, plan.depart_ic.saturating_add(plan.total_s));
        let line = aim::FAR_HOUR
            .replace("{span}", span)
            .replace("{hour}", &hour)
            .replace("{burn}", &plan.burn_t.to_string())
            .replace("{days}", &plan.crew_days.to_string())
            .replace("{command}", &command);
        return Err(CmdError::offer(line, command));
    }
    // Doc 32 F-6 (ruled 2026-10-31; cut CF.7): every check passed, the units out confirmed left;
    // a carrier a running field holds is removed from it outright first, and this command runs
    // again as the pilot once the record names its exit. Nothing is filed until then.
    if crate::field::field_of_unit(ctx.w, charter.hull).is_some() {
        return crate::field::exit::request(
            ctx,
            charter.hull,
            None,
            crate::field::exit::Then::Lift {
                raw: raw.to_owned(),
                lift,
            },
        );
    }
    let Some(pending) = filing.voyage.pending.clone() else {
        return Err(CmdError::msg(
            PLAN_DARK.replace("{name}", &name_of(ctx.w, charter.hull)),
        ));
    };
    put_voyage(ctx, &filing.voyage);
    ctx.submit_authoritative(
        filing.burn,
        PerceivedRef::SelfActor,
        Vec::new(),
        serde_json::json!({ "seq": filing.seq.to_string() }),
        filing.key,
    );
    let plan = &pending.plan;
    let arrival = plan.depart_ic.saturating_add(plan.total_s);
    let base = CLEARANCE_FILED
        .replace("{port}", &filing.port)
        .replace("{burn}", &plan.burn_t.to_string())
        .replace("{days}", &plan.crew_days.to_string())
        .replace("{icdays}", &ic_days(plan.total_s));
    let reply = match eta(ctx.w, arrival) {
        Some((hhmm, day)) => base.replace("{hhmm}", &hhmm).replace("{day}", &day),
        None => base.replace(", about {hhmm} UTC {day}", ""),
    };
    let reply = match far {
        Some(span) => format!("{reply} That is {span} from now."),
        None => reply,
    };
    ctx.out.sys_to_actor(actor, "tacsim", reply);
    // Doc 50 cut KC.3 (Q-50-8, Q-50-10): the duty under the terms this filing pinned.
    if let Some(line) = pending.terms.as_ref().and_then(|terms| {
        crate::space::duty::estimate_line(ctx, charter.hull, &plan.route, terms, true)
    }) {
        ctx.out.sys_to_actor(actor, "tacsim", line);
    }
    // Doc 32 cut CF.5 (doc 27 Q-H10): the decision is on the filed voyage; the pilot and every
    // left unit's operator hear it.
    if !pending.left_behind.is_empty() {
        let list: Vec<String> = pending
            .left_behind
            .iter()
            .map(|unit| format!("#{}", unit.0))
            .collect();
        let line = LEFT_BEHIND.replace("{list}", &list.join(", "));
        ctx.out.sys_to_actor(actor, "tacsim", line.clone());
        let mut told = std::collections::BTreeSet::from([actor]);
        for unit in &pending.left_behind {
            let operator = crate::port::yard::rig_lease(ctx.w, *unit)
                .map(|lease| lease.pilot)
                .or_else(|| crate::field::parties::seated(ctx.w, *unit).map(|(pilot, _)| pilot));
            if let Some(operator) = operator
                && told.insert(operator)
            {
                ctx.out.sys_to_actor(operator, "tacsim", line.clone());
            }
        }
        tracing::info!(
            hull = charter.hull.0,
            units = ?pending.left_behind,
            "tacsim: a departure left units behind on the pilot's confirmation"
        );
    }
    Ok(())
}

/// How far off the clock hour of `aim` is, when that is more than [`aim::FAR_HOUR_SECS`]: an hour just past
/// is read as tomorrow's.
fn far_hour(w: &World, aim: &Aim) -> Option<String> {
    let Some(ArriveBy::Utc(at)) = aim.arrive else {
        return None;
    };
    let left = at.saturating_sub(w.now());
    (left > aim::FAR_HOUR_SECS).then(|| real_span(left))
}

// ---- the launch arm (the `tacsim.port` tick) --------------------------------------

/// One launch awaiting its pull verification (RAM only).
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct Launching {
    /// The pilot, told `CLEARANCE_GRANTED` once the journey reads.
    pub pilot: ObjId,
    /// The burn sequence.
    pub seq: u32,
    /// `PortTickState.fires` when it launched.
    pub staged_fire: u64,
    /// The plan's departure instant: the journey's `departed.at`.
    pub depart_ic: i64,
    /// The destination port's venue.
    pub to_venue: CanonicalId,
    /// The burn, tonnes.
    pub burn_t: u64,
    /// The crew-days.
    pub crew_days: u32,
    /// The passage's seconds.
    pub total_s: i64,
}

/// The hull's journey departed on `route` at `depart_ic` — the launched-ness the
/// ticket no longer carries (lead ruling L5), pulled.
pub(crate) fn launched(w: &World, hull: ObjId, route: &CanonicalId, depart_ic: i64) -> bool {
    w.module_state::<mush_sim::JourneyBook>()
        .and_then(|book| book.get(hull))
        .is_some_and(|journey| journey.route().id() == route && journey.departed().at == depart_ic)
}

/// **The passage `voyage`'s hull is out on**: the one she last left under, while she is not docked.
/// Arrival does not clear the record (only a lapse, a stand-down or the next launch does), so a
/// reader that asks who is flying her, or where to, asks this and not [`Voyage::departed`].
pub(crate) fn departed_now<'a>(w: &World, voyage: &'a Voyage) -> Option<&'a Departed> {
    let docked = matches!(
        crate::port::ship::berth_of(w, voyage.hull),
        crate::port::ship::Berth::Docked { .. }
    );
    voyage.departed.as_ref().filter(|_| !docked)
}

/// Clear a hull's pending passage, keeping its sequence (never reused) and what the
/// pilot was told (doc 18 cut IC14 row 21). A lapse or a stand-down: nothing departed, so
/// the document's `departed` is cleared (doc 23 cut S.2, V5).
fn clear_pending(ctx: &mut Ctx<'_>, hull: ObjId, seq: u32) {
    clear_pending_with(ctx, hull, seq, None, None);
}

/// [`clear_pending`] keeping a launched passage's site arrival (doc 20 cut SM.2): the
/// launch writes the pending's `arrival` into the voyage it leaves, for the arrival lines.
/// **Doc 23 cut S.2 (V5)**: the launch also writes `departed` — the filing's pilot, the
/// departure instant, the destination and the port entry left — in this same outbox as the
/// depart, so the epoch arm reads the principal durably.
fn clear_pending_with(
    ctx: &mut Ctx<'_>,
    hull: ObjId,
    seq: u32,
    arrival: Option<SiteArrival>,
    departed: Option<Departed>,
) {
    let told = told_of(ctx.w, hull).min(seq);
    put_voyage(
        ctx,
        &Voyage {
            schema: VOYAGE_SCHEMA,
            hull,
            last_seq: seq,
            told,
            pending: None,
            arrival,
            departed,
        },
    );
}

/// **The departure a launch records** (doc 23 cut S.2, V5): the pending's pilot, sequence and
/// destination, the plan's departure instant, and the port entry the hull leaves (`from`, read
/// before the depart moves it); `None`, logged, when that entry does not resolve.
fn departed_of(
    pending: &PendingVoyage,
    depart_ic: i64,
    from: Option<CanonicalId>,
    to_port: bool,
) -> Option<Departed> {
    let Some(from) = from else {
        tracing::warn!(
            seq = pending.seq,
            "tacsim: a launch's port of departure did not resolve; its departure is not recorded \
             (the epoch arm names the hull's helm and the journey's origin instead)"
        );
        return None;
    };
    Some(Departed {
        seq: pending.seq,
        pilot: pending.pilot,
        depart_ic,
        to_venue: pending.to_venue.clone(),
        from,
        terms: pending.terms.clone(),
        burn_t: Some(pending.plan.burn_t),
        crew_days: Some(pending.plan.crew_days),
        plan: Some(pending.plan.clone()),
        from_km: None,
        // The route of a passage to open space only stands in for its plan.
        lane: to_port.then(|| pending.plan.route.clone()),
        // The crew lived on the days of a stay on a pad before she left.
        stores: Some(PaidStores::of(
            pending
                .plan
                .crew_days
                .saturating_sub(pending.plan.landed_crew_days),
            depart_ic,
            pending.occupants,
        )),
    })
}

/// **The port entry whose map's domain host is `host`** (doc 23 cut S.2): a journey's origin or
/// destination endpoint read back as the lane port it is.
pub(crate) fn entry_of_host(w: &World, host: ObjId) -> Option<(&PortMap, &PortDef)> {
    lane_ports(w).into_iter().find_map(|(def, map)| {
        let map = map?;
        (map.host == Some(host.0)).then_some((map, def))
    })
}

/// The hull's `Voyage.told` (0 with no readable document).
fn told_of(w: &World, hull: ObjId) -> u32 {
    match w
        .module_state::<TacsimStore>()
        .map_or(VoyageState::Absent, |store| store.voyage_state(hull))
    {
        VoyageState::Present(voyage) => voyage.told,
        VoyageState::Absent | VoyageState::Unreadable => 0,
    }
}

/// Record that the pilot was told of `seq`'s launch (doc 18 cut IC14 row 21): the
/// document re-written with `told = seq`, nothing else changed. A document that does
/// not read is left alone.
fn mark_told(ctx: &mut Ctx<'_>, hull: ObjId, seq: u32) {
    let voyage = match ctx
        .w
        .module_state::<TacsimStore>()
        .map_or(VoyageState::Absent, |store| store.voyage_state(hull))
    {
        VoyageState::Present(voyage) if voyage.told < seq && seq <= voyage.last_seq => Voyage {
            told: seq,
            ..voyage.clone()
        },
        VoyageState::Present(_) | VoyageState::Absent | VoyageState::Unreadable => return,
    };
    put_voyage(ctx, &voyage);
}

/// **The launch agents** this fire: one per hull whose sailing plan reads with a
/// pending passage (agent = the hull, principal = the filing pilot), skipping
/// hulls whose held launch is in its backoff.
pub(crate) fn launch_agents(w: &World, state: &PortTickState) -> Vec<(ObjId, ObjId)> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return Vec::new();
    };
    store
        .voyages()
        .filter_map(|voyage| {
            let pending = voyage.pending.as_ref()?;
            let hull = voyage.hull;
            let backing_off = state
                .launch_backoff
                .get(&hull.0)
                .is_some_and(|at| state.fires.saturating_sub(*at) < LAUNCH_GRACE_FIRES);
            (!backing_off).then_some((hull, pending.pilot))
        })
        .collect()
}

/// Drop the launch arm's RAM for every hull whose sailing plan has no pending
/// passage (a launch, a lapse or a staff clear ended it) — one pass over three
/// small maps, at the top of every fire.
pub(crate) fn launch_prune(w: &World, state: &mut PortTickState) {
    let has_pending = |hull: u32| pending_of(w, ObjId(hull)).is_some();
    state.launch_backoff.retain(|hull, _| has_pending(*hull));
    state.launch_warned.retain(|hull| has_pending(*hull));
    state.filed_seen.retain(|hull, _| has_pending(*hull));
}

/// Read one ticket through this module's own typed-state lens, the key
/// re-checked (`ticket.ticket_id() == key`; the IC8 rule). `Err` when the lens
/// refuses or the ticket names another key — never "absent".
pub(crate) fn ticket_at(ctx: &Ctx<'_>, id: TicketId) -> Result<Option<Ticket>, ()> {
    let handles = ctx.w.module_state::<PortHandles>().ok_or(())?;
    let found = ctx
        .action_state(&handles.families.tickets, &id)
        .map_err(|_| ())?;
    match found {
        None => Ok(None),
        Some(ticket) if ticket.ticket_id() == id => Ok(Some(ticket.clone())),
        Some(_) => Err(()),
    }
}

/// **The launch step for one hull** (lead rulings L7, L14, L26, L29, L31): no
/// submission and no swap — the launch is a direct `mush_sim::depart` write.
pub(crate) fn launch_step(ctx: &mut Ctx<'_>, state: &mut PortTickState, hull: u32) -> Step {
    let hull = ObjId(hull);
    if gone(ctx.w, hull) {
        return Step::Refused;
    }
    let Some(pending) = pending_of(ctx.w, hull).cloned() else {
        return Step::Idle;
    };
    let id = TicketId {
        hull,
        seq: pending.seq,
    };
    let ticket = match ticket_at(ctx, id) {
        Ok(ticket) => ticket,
        Err(()) => {
            // Fail closed: an unreadable ticket (or one stored under another key)
            // holds the launch — paged once, the pilot told once, backed off.
            return launch_hold(
                ctx,
                state,
                hull,
                &pending,
                "the departure ticket does not read (or names another key)",
            );
        }
    };
    let Some(ticket) = ticket else {
        // No ticket: the burn may still be in flight (IC8's seam), else it lapses
        // after its grace, and the sequence is burned so a late landing is
        // impossible (the offer needs the pending).
        // Doc 18 cut IC14 row 10 (lead ruling L15): a burn passes queue → synchronous
        // prepare and stage → the writer's custody → install, and the ticket appears
        // only at the install, so `ticket_at` alone cannot see the middle. The lapse
        // waits while the pilot's burn is queued (`authoritative_pending`) **and**
        // while any prepared action owns the typed store
        // (`authoritative_commit_pending`: one at a time, so a burn in custody is
        // seen) — delayed a fire by another actor's commit at worst, never clearing a
        // pending a landing burn still needs.
        if ctx.authoritative_pending(pending.pilot) || ctx.authoritative_commit_pending() {
            return Step::Deferred;
        }
        let first_seen = *state.filed_seen.entry(hull.0).or_insert(state.fires);
        if state.fires.saturating_sub(first_seen) < LAUNCH_GRACE_FIRES {
            return Step::Idle;
        }
        clear_pending(ctx, hull, pending.seq);
        state.filed_seen.remove(&hull.0);
        if pending.order.is_none() {
            let port = venue_name(ctx.w, &pending.to_venue);
            notify(
                ctx,
                pending.pilot,
                &CLEARANCE_LAPSED.replace("{port}", &port),
            );
        } else {
            // Doc 18 cut IC11 (reviewer F1, lead rulings L7, L12): a queued depart's
            // lapse IS its "not admitted" — the order arm reads it by pull (Dropped)
            // and files again under the next attempt; retries are never notified.
            tracing::info!(
                hull = hull.0,
                seq = pending.seq,
                order = pending.order,
                attempt = pending.attempt,
                "tacsim: a queued departure's burn was not taken up; the order arm files it again"
            );
        }
        return Step::Worked;
    };
    // Doc 18 cut IC11 (IC9 residual F2, lead ruling L19): the ticket must be the
    // filing's — the plan and every filing field — or the launch holds, flying nothing.
    if ticket.plan != pending.plan
        || ticket.order != pending.order
        || ticket.attempt != pending.attempt
        || ticket.route_pack != pending.route_pack
        || ticket.route_version != pending.route_version
        || ticket.unit_definition != pending.unit_definition
    {
        return launch_hold(
            ctx,
            state,
            hull,
            &pending,
            "the departure ticket does not match the filed passage",
        );
    }
    let plan = &ticket.plan;
    if launched(ctx.w, hull, &ticket.route, plan.depart_ic) {
        // Already under way (the pull verification): the port left is the journey's origin.
        let from = ctx
            .w
            .module_state::<mush_sim::JourneyBook>()
            .and_then(|book| book.get(hull))
            .and_then(|journey| entry_of_host(ctx.w, journey.route().endpoints().0))
            .map(|(map, _)| map.entry.clone());
        let to_port = port_of_venue(ctx.w, &pending.to_venue).is_some();
        let departed = departed_of(&pending, plan.depart_ic, from, to_port);
        clear_pending_with(ctx, hull, pending.seq, pending.arrival.clone(), departed);
        return Step::Worked;
    }
    // D-18-23 "at every executed step" (L31): a lease ended since the burn holds
    // the launch; it never flies. Cut IC13: the title counts as the charter does.
    if helm_of(ctx.w, pending.pilot).is_none_or(|helm| helm.hull != hull) {
        return launch_hold(
            ctx,
            state,
            hull,
            &pending,
            "the pilot neither holds this hull's title nor a charter of it",
        );
    }
    // L14 at the executed step: `+ship/leave`/`+ship/board` refuse while filed, but
    // a staff placement can still move the pilot off a docked hull; a burned
    // launch never flies with its pilot ashore — it holds until staff put them
    // back aboard or stand the clearance down.
    if !aboard(ctx.w, hull, pending.pilot) {
        return launch_hold(ctx, state, hull, &pending, "the pilot is no longer aboard");
    }
    let route = ctx.w.module_state::<TacsimStore>().and_then(|store| {
        let def = store.route_in_world(ctx.w, &ticket.route)?;
        let (pack, entry) = store.route_source(ctx.w, &def)?;
        let version = pack.manifest().version();
        // A passage filed under a studio trial of the lane launches on the build's text after a
        // restart, if that route still calls at the plan's places. A passage to a body in space
        // calls at none: its route is only the corridor out.
        let same_route = version == ticket.route_version
            || plan.legs.iter().all(|leg| leg.to == leg.body)
            || crate::port::passage::follows(pack, entry, plan);
        (pack.manifest().id() == &ticket.route_pack
            && version == store.read_version(&ticket.route_pack, ticket.route_version)
            && same_route)
            .then_some(def)
    });
    let Some(route) = route else {
        return launch_hold(
            ctx,
            state,
            hull,
            &pending,
            "the route no longer materializes at the ticket's lane version",
        );
    };
    let mut leg_s: Vec<u32> = plan.legs.iter().map(|leg| leg.secs).collect();
    if leg_s.len() != route.legs().len() && !leg_s.is_empty() {
        leg_s.resize(route.legs().len(), 1);
    }
    // Doc 20 cut SM.2: a hull lifting from a pad hears the pad drop away.
    let from_pad = matches!(berth_of(ctx.w, hull), Berth::Docked { def, .. } if def.site.is_some());
    // Doc 23 cut S.2 (V5): the port entry the hull leaves, read before the depart moves it.
    let from = match berth_of(ctx.w, hull) {
        Berth::Docked { map, .. } => Some(map.entry.clone()),
        Berth::UnderWay | Berth::Elsewhere => None,
    };
    let from_for_space = from.clone();
    match mush_sim::depart(ctx, hull, route, Some(leg_s), plan.depart_ic) {
        Ok(_) => {}
        Err(error) => {
            let why = error.to_string();
            return launch_hold(ctx, state, hull, &pending, &why);
        }
    }
    if let Some(book) = ctx.w.module_state_mut::<crate::space::SpaceBubbleBook>() {
        book.cleared_interdiction_legs.retain(|&(h, _)| h != hull);
        // Doc 50b: a new passage's crossings are its own.
        book.picket_crossings.retain(|&(h, _)| h != hull);
        book.duty_crossings.retain(|&(h, _)| h != hull);
    }
    // In the same outbox as the journey: a restart sees both or neither — and, since doc 23
    // cut S.2, the departure the epoch arm reads its principal from (V5).
    let to_port = port_of_venue(ctx.w, &pending.to_venue).is_some();
    let departed = departed_of(&pending, plan.depart_ic, from, to_port);
    clear_pending_with(ctx, hull, pending.seq, pending.arrival.clone(), departed);
    if !to_port {
        crate::space::commands::promote_departed_hull_to_space_free_flight(
            ctx,
            hull,
            from_for_space.as_ref(),
            &pending.to_venue,
            plan,
        );
    } else {
        // Doc 53 unit CL.8: her crew's last `space.cockpit` frame is one of the berth.
        crate::space::commands::push_space_panels(ctx, hull);
    }
    state.filed_seen.remove(&hull.0);
    let name = name_of(ctx.w, hull);
    let seals = if from_pad { LIFT_SEALS } else { LOCK_SEALS };
    narrate_hull(ctx, hull, &seals.replace("{name}", &name));
    state.launching.insert(
        hull.0,
        Launching {
            pilot: pending.pilot,
            seq: pending.seq,
            staged_fire: state.fires,
            depart_ic: plan.depart_ic,
            to_venue: pending.to_venue.clone(),
            burn_t: plan.burn_t,
            crew_days: plan.crew_days,
            total_s: plan.total_s,
        },
    );
    Step::Worked
}

/// **A held launch** (lead ruling L29): page staff ONCE per hull per boot, tell
/// the pilot once, back off [`LAUNCH_GRACE_FIRES`]. The pending stays (the fuel is
/// spent and the ticket is the record); every backoff expiry retries, so a cause
/// staff fix launches the frozen plan at its own `depart_ic`.
pub(crate) fn launch_hold(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    hull: ObjId,
    pending: &PendingVoyage,
    why: &str,
) -> Step {
    if state.launch_warned.insert(hull.0) {
        tracing::error!(
            hull = hull.0,
            seq = pending.seq,
            why,
            runbook = "fix the cause and the arm retries after its backoff (@domain/resume, \
                       @journey/show #<hull>); or @tacsim/port clear #<hull> to stand the \
                       clearance down",
            "tacsim: a burned launch is held"
        );
        let line = held_line(ctx.w, hull, pending);
        notify(ctx, pending.pilot, &line);
        // No record says it. What ends the hold is written in her voyage.
        crate::panel_marks::voyage_changed(ctx.w, hull);
    }
    state.launch_backoff.insert(hull.0, state.fires);
    // Doc 18 cut IC14 row 20 (lead ruling L16): already paged, so a held step — never
    // the walk's generic refusal warning, which re-fired every backoff cycle.
    Step::Held
}

/// [`LAUNCH_HELD`] for `hull`'s `pending` passage.
pub(crate) fn held_line(w: &World, hull: ObjId, pending: &PendingVoyage) -> String {
    LAUNCH_HELD
        .replace("{name}", &name_of(w, hull))
        .replace("{port}", &venue_name(w, &pending.to_venue))
}

/// **Whether `hull`'s clearance is held** ([`launch_hold`]): from the page until she launches or the
/// clearance is stood down. A restart forgets it, and the first fire that holds her again says so.
pub(crate) fn launch_held(w: &World, hull: ObjId) -> bool {
    pending_of(w, hull).is_some()
        && w.module_state::<PortTickState>()
            .is_some_and(|state| state.launch_warned.contains(&hull.0))
}

/// **The launch's pull verification** (top of every fire; no swap): a launch
/// whose journey reads at its `depart_ic` tells the pilot [`CLEARANCE_GRANTED`]
/// and is forgotten; one not seen within [`LAUNCH_WATCH_FIRES`] is logged and
/// forgotten.
pub(crate) fn launch_verify(ctx: &mut Ctx<'_>, state: &mut PortTickState) {
    let staged: Vec<(u32, Launching)> = state
        .launching
        .iter()
        .map(|(hull, launching)| (*hull, launching.clone()))
        .collect();
    for (hull_id, launching) in staged {
        let hull = ObjId(hull_id);
        let journey = ctx
            .w
            .module_state::<mush_sim::JourneyBook>()
            .and_then(|book| book.get(hull))
            .filter(|journey| {
                journey.departed().at == launching.depart_ic
                    || matches!(journey.state(), mush_sim::JourneyState::Promoted { .. })
            })
            .cloned();
        if let Some(journey) = journey {
            let remaining = journey.arrival_at().map_or(launching.total_s, |at| {
                at.saturating_sub(ctx.w.world_ic_now().at)
            });
            let line = CLEARANCE_GRANTED
                .replace("{burn}", &launching.burn_t.to_string())
                .replace("{days}", &launching.crew_days.to_string())
                .replace("{name}", &name_of(ctx.w, hull))
                .replace("{port}", &venue_name(ctx.w, &launching.to_venue))
                .replace("{icdays}", &ic_days(remaining));
            notify(ctx, launching.pilot, &line);
            // Doc 18 cut IC14 row 21: durable, so a reboot never tells it again.
            mark_told(ctx, hull, launching.seq);
            state.launching.remove(&hull_id);
        } else if state.fires.saturating_sub(launching.staged_fire) >= LAUNCH_WATCH_FIRES {
            tracing::warn!(
                hull = hull_id,
                seq = launching.seq,
                "tacsim: a launch's journey was not seen; its verification is dropped"
            );
            state.launching.remove(&hull_id);
        }
    }
}

/// **The grants a reboot lost** (doc 18 cut IC14 row 21; lead ruling L20): on the
/// first fire after a boot, every readable sailing plan with no pending passage and a
/// burned sequence the pilot was not told of (`last_seq > told`) is verified by pull —
/// its ticket `(hull, last_seq)` read, the hull's journey departed at the ticket's
/// `depart_ic` — and its `CLEARANCE_GRANTED` told once (the render and the notice rule
/// [`launch_verify`] applies), `told` written. A launch the RAM map is still verifying
/// is left to it, so nothing is told twice.
pub(crate) fn launch_retell(ctx: &mut Ctx<'_>, state: &PortTickState) {
    let untold: Vec<(ObjId, u32)> = ctx
        .w
        .module_state::<TacsimStore>()
        .map(|store| {
            store
                .voyages()
                .filter(|v| v.pending.is_none() && v.last_seq > v.told)
                .filter(|v| !state.launching.contains_key(&v.hull.0))
                .map(|v| (v.hull, v.last_seq))
                .collect()
        })
        .unwrap_or_default();
    for (hull, seq) in untold {
        let Ok(Some(ticket)) = ticket_at(ctx, TicketId { hull, seq }) else {
            continue;
        };
        let journey = ctx
            .w
            .module_state::<mush_sim::JourneyBook>()
            .and_then(|book| book.get(hull))
            .filter(|journey| journey.departed().at == ticket.plan.depart_ic)
            .cloned();
        let Some(journey) = journey else {
            continue;
        };
        // The ticket names neither the filer nor the destination's venue: the helm
        // (the charter's tenant or the title holder) is told, and the destination is
        // the journey's own far end, as `+ship` names it.
        let Some(pilot) = crate::port::coop::helm_holder(ctx.w, hull) else {
            continue;
        };
        let destination = journey.route().endpoints().1;
        let port = port_of_host(ctx.w, destination)
            .map_or_else(|| name_of(ctx.w, destination), |(name, _)| name);
        let remaining = journey.arrival_at().map_or(ticket.plan.total_s, |at| {
            at.saturating_sub(ctx.w.world_ic_now().at)
        });
        let line = CLEARANCE_GRANTED
            .replace("{burn}", &ticket.plan.burn_t.to_string())
            .replace("{days}", &ticket.plan.crew_days.to_string())
            .replace("{name}", &name_of(ctx.w, hull))
            .replace("{port}", &port)
            .replace("{icdays}", &ic_days(remaining));
        notify(ctx, pilot, &line);
        mark_told(ctx, hull, seq);
    }
}

// ---- @tacsim/port clear (the staff terminal, lead ruling L29) ----------------------

/// **Stand a hull's clearance down** (staff): the pending passage cleared with its
/// sequence kept, the pilot told [`CLEARANCE_STOOD_DOWN`]; a burned ticket is
/// kept as the record and nothing is refunded (lead ruling L30).
///
/// # Errors
///
/// The staff-facing refusals.
pub(crate) fn clear_cmd(ctx: &mut Ctx<'_>, hull: ObjId) -> Result<String, CmdError> {
    let no_clearance = || CmdError::msg(format!("#{} has no clearance on file.", hull.0));
    let Some(pending) = pending_of(ctx.w, hull).cloned() else {
        return Err(no_clearance());
    };
    if ctx
        .w
        .module_state::<mush_sim::JourneyBook>()
        .is_some_and(|book| book.under_way(hull))
    {
        return Err(CmdError::msg(format!(
            "#{} is under way; its clearance has flown.",
            hull.0
        )));
    }
    clear_pending(ctx, hull, pending.seq);
    // That this one was held says nothing of the next, which the pilot may file before the next fire.
    if let Some(state) = ctx.w.module_state_mut::<PortTickState>() {
        state.launch_warned.remove(&hull.0);
        state.launch_backoff.remove(&hull.0);
    }
    let port = venue_name(ctx.w, &pending.to_venue);
    let line = CLEARANCE_STOOD_DOWN
        .replace("{name}", &name_of(ctx.w, hull))
        .replace("{port}", &port);
    notify(ctx, pending.pilot, &line);
    // Doc 18 cut IC11 (reviewer F4, lead ruling L28): a queued depart stood down is
    // recorded on its sailing plan in the same command — a stopped hold, the attempt
    // consumed — so the order arm never mistakes it for a drop and re-files it.
    let held = pending.order.is_some_and(|order| {
        crate::port::executor::stand_down(ctx, hull, order, pending.attempt, &port)
    });
    let tail = match (pending.order, held) {
        (Some(order), true) => format!(" The sailing plan holds at order {order}."),
        _ => String::new(),
    };
    Ok(format!(
        "Clearance {} for #{} stood down; the ticket, if burned, is kept as the record and \
         nothing is refunded.{tail}",
        pending.seq, hull.0
    ))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ic9_time_renders() {
        assert_eq!(ic_days(1_694_961), "19.6");
        assert_eq!(ic_days(86_399), "0.9");
        assert_eq!(ic_days(-5), "0.0");
        assert_eq!(real_span(0), "under a minute");
        assert_eq!(real_span(59), "under a minute");
        assert_eq!(real_span(267), "4 min");
        assert_eq!(real_span(3_600 + 120), "1 h 2 min");
        assert_eq!(utc_hhmm(0), "00:00");
        assert_eq!(utc_hhmm(54_360), "15:06");
        assert_eq!(utc_hhmm(-60), "23:59");
        assert_eq!(civil_from_days(0), (1970, 1, 1));
        assert_eq!(civil_from_days(20_743), (2026, 10, 17));
        assert_eq!(civil_from_days(-1), (1969, 12, 31));
        assert_eq!(civil_from_days(11_016), (2000, 2, 29));
        let now = 20_743 * 86_400 + 60;
        assert_eq!(utc_day_word(now, now + 100), "today");
        assert_eq!(utc_day_word(now, now + 86_400), "tomorrow");
        assert_eq!(utc_day_word(now, now + 2 * 86_400), "on 2026-10-19");
        assert_eq!(tonnes_one_decimal(142_184), "142.2");
        assert_eq!(tonnes_one_decimal(142_149), "142.1");
        assert_eq!(tonnes_one_decimal(142_150), "142.2");
    }

    #[test]
    fn ic9_voyage_keys_are_strict_and_the_document_checks() {
        assert_eq!(voyage_key(ObjId(5011)), "tacsim:voyage:5011");
        assert_eq!(voyage_key_owner("tacsim:voyage:5011"), Some(ObjId(5011)));
        for bad in [
            "tacsim:voyage:05011",
            "tacsim:voyage:#5011",
            "tacsim:voyage:",
            "x:5011",
        ] {
            assert_eq!(voyage_key_owner(bad), None, "{bad}");
        }
        let empty = Voyage {
            schema: VOYAGE_SCHEMA,
            hull: ObjId(5011),
            last_seq: 3,
            told: 3,
            pending: None,
            arrival: None,
            departed: None,
        };
        assert!(empty.check().is_ok());
        assert!(
            Voyage {
                schema: 2,
                ..empty.clone()
            }
            .check()
            .is_err()
        );
        let wire = serde_json::to_value(&empty).unwrap();
        assert_eq!(
            serde_json::from_value::<Voyage>(wire.clone()).unwrap(),
            empty
        );
        let mut extra = wire;
        extra
            .as_object_mut()
            .unwrap()
            .insert("extra".into(), serde_json::json!(1));
        assert!(serde_json::from_value::<Voyage>(extra).is_err());
    }

    /// A filed passage that checks (`families.rs`'s ticket fixture's plan).
    fn filed(seq: u32) -> PendingVoyage {
        let id = |word: &str| CanonicalId::new(word).unwrap();
        let depart = 1_000_000;
        let a = crate::port::families::LegPlan {
            to: id("kirkwood_depot"),
            body: id("kirkwood"),
            dist_km: 1_000,
            secs: 110_305,
            t0: depart,
            t1: depart + 110_305,
            ascent_mps: 0,
            coast_s: 0,
        };
        let b = crate::port::families::LegPlan {
            to: id("stickney_yards"),
            body: id("mars"),
            dist_km: 1_000,
            secs: 1_683_834,
            t0: a.t1,
            t1: a.t1 + 1_683_834,
            ascent_mps: 0,
            coast_s: 0,
        };
        let total = b.t1 - depart;
        PendingVoyage {
            seq,
            pilot: ObjId(42),
            to_venue: id("stickney"),
            vault: 7,
            occupants: 1,
            payload_kg: 142_184,
            route_pack: id(LANE_PACK),
            route_version: 3,
            unit_definition: DefinitionDigest::from_bytes([7; 32]),
            plan: PassagePlan {
                route: id("ceres_stickney"),
                law: id("coast"),
                depart_ic: depart,
                sky_rev: DefinitionDigest::from_bytes([9; 32]),
                legs: vec![a, b],
                total_s: total,
                burn_t: 41,
                crew_days: 21,
                throttle_permille: 1_000,
                landed_crew_days: 0,
                asked: None,
            },
            order: None,
            attempt: 1,
            filed_ic: depart,
            filed_at: 1_700_000_000,
            arrival: None,
            carried: Vec::new(),
            left_behind: Vec::new(),
            terms: None,
        }
    }

    /// Reviewer T4: the pending rules `Voyage::check` holds (the load arm skips a
    /// document that breaks one, keeping its key claimed).
    #[test]
    fn ic9_a_pending_passage_checks_its_sequence_occupants_and_attempt() {
        let good = Voyage {
            schema: VOYAGE_SCHEMA,
            hull: ObjId(5011),
            last_seq: 3,
            told: 3,
            pending: Some(filed(4)),
            arrival: None,
            departed: None,
        };
        good.check().unwrap();
        let wire = serde_json::to_value(&good).unwrap();
        assert_eq!(serde_json::from_value::<Voyage>(wire).unwrap(), good);
        let with = |edit: &dyn Fn(&mut PendingVoyage)| {
            let mut voyage = good.clone();
            if let Some(pending) = voyage.pending.as_mut() {
                edit(pending);
            }
            voyage
        };
        for (why, bad) in [
            ("a reused sequence", with(&|p| p.seq = 3)),
            ("a skipped sequence", with(&|p| p.seq = 5)),
            ("no occupants", with(&|p| p.occupants = 0)),
            (
                "too many occupants",
                with(&|p| p.occupants = MAX_TICKET_OCCUPANTS + 1),
            ),
            ("attempt 0", with(&|p| p.attempt = 0)),
            (
                "a plan that does not add up",
                with(&|p| p.plan.total_s += 1),
            ),
        ] {
            assert!(bad.check().is_err(), "{why} is refused");
        }
        assert_eq!(MAX_TICKET_OCCUPANTS, 16, "occupants 1 to 16");
        assert!(with(&|p| p.occupants = 16).check().is_ok());
        // `last_seq` at the top of its range cannot file another passage.
        assert!(
            Voyage {
                last_seq: u32::MAX,
                pending: Some(filed(0)),
                ..good.clone()
            }
            .check()
            .is_err()
        );
    }

    #[test]
    fn ic9_args_take_a_word_at_now_and_refuse_later() {
        assert_eq!(
            parse_args("stickney").unwrap().word,
            Some("stickney".to_owned())
        );
        assert_eq!(
            parse_args("Stickney Yards").unwrap().word,
            Some("Stickney Yards".to_owned())
        );
        assert_eq!(
            parse_args("stickney at=now").unwrap().word,
            Some("stickney".to_owned())
        );
        assert_eq!(parse_args("").unwrap().word, None);
        assert!(parse_args("stickney at=+2h").is_err());
    }

    /// Doc 19 cut A.2: `via=`, `throttle=` and `policy=` are read, bounded and
    /// taken once each.
    #[test]
    fn a2_args_take_a_waypoint_a_throttle_and_a_policy() {
        let args = parse_args("stickney via=kirkwood_depot throttle=500 policy=cheapest").unwrap();
        assert_eq!(args.word, Some("stickney".to_owned()));
        assert_eq!(args.via, Some("kirkwood_depot".to_owned()));
        assert_eq!(args.throttle, Some(500));
        assert_eq!(args.policy, Some(RoutePolicy::Cheapest));
        assert!(
            parse_args("stickney throttle=100").is_err(),
            "below the band"
        );
        assert!(
            parse_args("stickney throttle=1001").is_err(),
            "above the band"
        );
        assert!(
            parse_args("stickney throttle=full").is_err(),
            "not a number"
        );
        assert!(parse_args("stickney policy=slow").is_err());
        assert!(parse_args("stickney via=").is_err());
        assert_eq!(parse_throttle("250"), Ok(250));
        assert_eq!(parse_throttle("1000"), Ok(1_000));
        assert!(parse_throttle("249").is_err());
    }

    /// Doc 18 cut IC14 row 21 (lead ruling L8b): `told` is required on the wire and
    /// never above `last_seq`.
    #[test]
    fn ic14_told_is_required_and_bounded() {
        let voyage = Voyage {
            schema: VOYAGE_SCHEMA,
            hull: ObjId(5011),
            last_seq: 3,
            told: 2,
            pending: None,
            arrival: None,
            departed: None,
        };
        assert!(voyage.check().is_ok());
        assert!(
            Voyage {
                told: 4,
                ..voyage.clone()
            }
            .check()
            .is_err(),
            "told past last_seq"
        );
        let mut wire = serde_json::to_value(&voyage).expect("serializes");
        wire.as_object_mut().map(|m| m.remove("told"));
        assert!(
            serde_json::from_value::<Voyage>(wire).is_err(),
            "no default: a document without `told` does not read"
        );
    }

    /// Doc 18 cut IC14 row 22 (lead ruling L18): over the rail the tenths round up, so
    /// 181,001–181,049 kg never read "181.0" against a rated 181 t.
    #[test]
    fn ic14_an_over_rail_payload_never_reads_equal_to_its_rating() {
        for kg in [181_001_u64, 181_049, 181_050] {
            assert_eq!(tonnes_over(kg, 181_000), "181.1", "{kg}");
        }
        assert_eq!(tonnes_over(181_000, 181_000), "181.0");
        assert_eq!(tonnes_over(142_184, 181_000), tonnes_one_decimal(142_184));
        assert_eq!(tonnes_over(181_101, 181_000), "181.2");
    }

    /// Doc 19 cut A.8 (D-19-22): the bisection finds the last throttle that fits.
    #[test]
    fn a8_the_highest_fitting_throttle_is_found_by_bisection() {
        assert_eq!(highest_fitting(250, 1_000, |t| t <= 450), Some(450));
        assert_eq!(highest_fitting(250, 1_000, |t| t <= 999), Some(999));
        assert_eq!(highest_fitting(250, 1_000, |t| t <= 251), Some(251));
        assert_eq!(highest_fitting(250, 1_000, |t| t <= 250), Some(250));
        assert_eq!(highest_fitting(250, 1_000, |_| true), Some(1_000));
        assert_eq!(highest_fitting(250, 1_000, |_| false), None);
        let mut calls = 0;
        assert_eq!(
            highest_fitting(250, 1_000, |t| {
                calls += 1;
                t <= 466
            }),
            Some(466)
        );
        assert!(calls <= 12, "{calls} plans");
    }

    /// **Doc 20 cut SM.2 (decision 21)**: A.8's bisection assumed every throttle from the
    /// band's floor plans; the landing law refuses below a body's floor (Vesta at the rail
    /// under 600), so with a predicate false under 600 (the landing floor) and over 800
    /// (the tank) the band's floor finds nothing — the defect — and the landing floor
    /// finds 800.
    #[test]
    fn sm2_the_hint_bisects_from_the_landing_floor() {
        let fits = |t: u32| (600..=800).contains(&t);
        assert_eq!(highest_fitting(250, 1_000, fits), None, "A.8's bound");
        assert_eq!(highest_fitting(600, 1_000, fits), Some(800));
    }

    /// **The hint's lower bound is the landing floor** (decision 21; reviewer T3):
    /// [`hint_floor`] over the shipped lane — a site route at the rail starts at its
    /// landing floor (Ceres 672, Vesta 600), a station route at the band's 250, a listing
    /// of both at the lesser, and a drive that lands nowhere gives no bound.
    #[test]
    fn sm2_the_hint_starts_at_the_least_landing_floor() {
        use crate::definitions::logistics::DriveLaw;
        let Ok(pack) = crate::pack::load_pack(crate::definitions::content::LANE_JSON) else {
            panic!("the shipped lane loads");
        };
        let id = |s: &str| CanonicalId::new(s).expect("a canonical id");
        let flip = crate::port::passage::HullDrive {
            class: id("coast_hauler"),
            law: DriveLaw::Flip {
                accel_mg: 50,
                exhaust_kms: 6_000,
                landing_accel_mg: None,
            },
            payload_ceiling_kg: 181_000,
            throttle_permille: DEFAULT_THROTTLE_PERMILLE,
        };
        let floor = |routes: &[&str]| {
            hint_floor(
                &pack,
                &routes.iter().map(|r| id(r)).collect::<Vec<_>>(),
                &flip,
                240_000,
                181_000,
            )
        };
        assert_eq!(floor(&["ceres_ahuna"]), Some(672));
        assert_eq!(floor(&["ceres_rheasilvia"]), Some(600));
        assert_eq!(floor(&["ceres_stickney"]), Some(MIN_THROTTLE_PERMILLE));
        assert_eq!(
            floor(&["ceres_ahuna", "ceres_rheasilvia"]),
            Some(600),
            "the lesser"
        );
        assert_eq!(
            floor(&["nowhere", "ceres_ahuna"]),
            Some(672),
            "a route that answers"
        );
        assert_eq!(floor(&["nowhere"]), None);
        let coast = crate::port::passage::HullDrive {
            law: DriveLaw::Coast {
                kms: 226,
                burn_permille: 105,
            },
            ..flip.clone()
        };
        assert_eq!(
            hint_floor(&pack, &[id("ceres_ahuna")], &coast, 240_000, 181_000),
            None,
            "a coast drive lands nowhere: no hint"
        );
    }

    /// **No sequence of flights that are broken off gives a day for nothing** (doc 55 repair R3): each takes
    /// from the locker what the paid stores do not cover, and together they have paid for every second that
    /// is flown.
    #[test]
    fn broken_off_flights_pay_for_every_second_once() {
        const DAY: i64 = 86_400;
        let whole = |total_s: i64, people: u32| {
            people * u32::try_from((total_s + DAY - 1) / DAY).expect("days")
        };
        assert_eq!(crew_days_due(4, 3 * DAY + 1, 1, 0), 4, "nothing is paid");
        assert_eq!(crew_days_due(4, 4 * DAY, 1, 4 * 86_400), 0);
        assert_eq!(crew_days_due(4, 4 * DAY, 1, 4 * 86_400 - 1), 1);
        assert_eq!(crew_days_due(6, 3 * DAY, 2, 3 * 86_400), 4, "two share it");
        for people in [1, 2, 5] {
            for step in [1, 3_600, 23 * 3_600, DAY + 1, 3 * DAY] {
                // She breaks off after `step` each time and turns to another port, now near and now far.
                let mut paid = PaidStores::of(whole(8 * DAY, people), 0, people);
                let (mut taken, mut now) = (u64::from(whole(8 * DAY, people)), 0);
                for (n, total_s) in [8 * DAY, 2 * DAY, 9 * DAY, 5_000, 30 * DAY]
                    .into_iter()
                    .cycle()
                    .take(40)
                    .enumerate()
                {
                    now += step;
                    let left_s = paid.left_at(now);
                    let due = crew_days_due(whole(total_s, people), total_s, people, left_s);
                    taken += u64::from(due);
                    paid = PaidStores {
                        person_s: left_s + days_s(due),
                        from_ic: now,
                        people,
                    };
                    let flown = u64::try_from(now + total_s).expect("a span") * u64::from(people);
                    assert!(
                        taken * 86_400 >= flown,
                        "{people} people, {step} s, flight {n}: {taken} crew-days for {flown} s"
                    );
                }
            }
        }
    }

    /// The refusals name the tonnes that [`MANEUVER_T`] is.
    #[test]
    fn the_refusals_name_the_fuel_that_she_keeps() {
        let named = format!("{MANEUVER_T} t ");
        for line in [
            TANK_SHORT,
            SITE_TANK_SHORT,
            aim::OVER_TANK,
            aim::FUEL_TOO_LITTLE,
        ] {
            assert!(
                line.contains(&named) && line.contains("maneuvers"),
                "{line}"
            );
            assert_eq!(aim::told_kept(line, MANEUVER_T), line);
            let nothing = aim::told_kept(line, 0);
            assert!(
                !nothing.contains(&named) && !nothing.contains("maneuvers"),
                "{nothing}"
            );
        }
    }

    /// **The departure on the sailing plan** (doc 23 cut S.2, V5): skipped when absent (an
    /// S.1-era document decodes as before) and checked — a departure the hull burned.
    #[test]
    fn s2_the_sailing_plan_records_its_departure() {
        let flown = Voyage {
            schema: VOYAGE_SCHEMA,
            hull: ObjId(5011),
            last_seq: 2,
            told: 2,
            pending: None,
            arrival: None,
            departed: Some(Departed {
                seq: 2,
                pilot: ObjId(10),
                depart_ic: 900,
                to_venue: CanonicalId::new("stickney").unwrap(),
                from: CanonicalId::new("ceres_port").unwrap(),
                terms: None,
                burn_t: None,
                crew_days: None,
                plan: None,
                from_km: None,
                lane: Some(CanonicalId::new("ceres_stickney_direct").unwrap()),
                stores: Some(PaidStores::of(5, 900, 1)),
            }),
        };
        flown.check().unwrap();
        let wire = serde_json::to_value(&flown).unwrap();
        assert_eq!(serde_json::from_value::<Voyage>(wire).unwrap(), flown);
        let quiet = Voyage {
            departed: None,
            ..flown.clone()
        };
        assert!(
            serde_json::to_value(&quiet)
                .unwrap()
                .get("departed")
                .is_none()
        );
        assert!(
            Voyage {
                last_seq: 1,
                told: 1,
                ..flown.clone()
            }
            .check()
            .is_err(),
            "a departure the hull never burned"
        );
        let mut zero = flown.clone();
        if let Some(departed) = zero.departed.as_mut() {
            departed.seq = 0;
        }
        assert!(zero.check().is_err());
    }
}
