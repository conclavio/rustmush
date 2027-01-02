//! **The `space.cockpit` frame** (doc 53 unit CL.8): one struct, whatever the ship is doing.
//!
//! Two builders fill it: [`super::LocalSpaceBubble::cockpit_feed`] in a bubble, and the Tier-1
//! builder of [`super::commands`] everywhere else. A field that one of them leaves out does not
//! compile. The keys are described for a client author in `docs/interface/08-panel-feeds.md`.

use mush_core::output::display_name;
use mush_core::{Ctx, ObjId, World};
use serde::Serialize;
use serde_json::Value;

use super::combat_rows::CombatRow;
use super::commands::{assigned_role, guidance_gate, seat_role_for_actor};
use super::orders::{OrderList, orders_for};
use super::tick::{FreeFlightGuidanceMode, SpaceBubbleBook};
use super::wreck_wait::{HoldFeed, InterdictorFeed};
use crate::port::voyage::{Passage, passage_of, venue_name};

/// What the ship is doing, and so which record steers her.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "snake_case")]
pub enum FlightMode {
    /// At a berth, or settled on a pad.
    Docked,
    /// On a corridor passage to a port.
    Passage,
    /// Decoupled from the corridor, where `+helm/guidance` takes every mode.
    FreeFlight,
    /// At an orbital mining cluster.
    Cluster,
    /// In a space bubble, on the wall clock, where `intercept` and `match` steer against the lock.
    Bubble,
    /// A wreck that drifts where her passage failed.
    Adrift,
}

/// Another hull.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct HullRef {
    /// Her id as `+helm/tow` takes it: `#42`.
    pub hull_id: String,
    /// Her name.
    pub name: String,
    /// Her `id` among the frame's `contacts`, which in a bubble is another word than `hull_id`.
    /// `None` when no contact there is hers.
    pub contact_id: Option<String>,
}

/// What the bridge tells its own crew: the reader's station, and the helm that `+helm/status`
/// prints for them.
#[derive(Clone, Debug, PartialEq, Eq, Serialize)]
pub struct BridgeFeed {
    /// The reader's own station, by the word that `+helm/station` takes.
    pub seat: &'static str,
    /// Whether they were assigned to it. A captain with no station has the command while nobody
    /// holds it, and `+helm/station off` has nothing to vacate.
    pub assigned: bool,
    /// The guidance mode, by the word that `+helm/guidance` takes: `manual` when only the crew
    /// steers her. `None` where no mode is taken.
    pub guidance: Option<&'static str>,
    /// Whether `+helm/guidance intercept` works for the reader now.
    pub can_intercept: bool,
    /// The line with which it would refuse.
    pub intercept_blocked_text: Option<String>,
    /// Whether `+helm/guidance match` works for the reader now.
    pub can_match: bool,
    /// The line with which it would refuse.
    pub match_blocked_text: Option<String>,
    /// The name of the place she flies to by herself. `None` when only the crew flies her.
    pub autopilot: Option<String>,
}

/// The bridge of `hull` for `reader`: `None` for a person with no station, whom `+helm/status`
/// refuses too.
pub(crate) fn bridge_feed(
    w: &World,
    hull: ObjId,
    reader: ObjId,
    mode: FlightMode,
) -> Option<BridgeFeed> {
    let seat = seat_role_for_actor(w, hull, reader)?.station_token();
    let book = w.module_state::<SpaceBubbleBook>();
    let flight = book
        .and_then(|book| book.free_flight_for_hull(hull))
        .filter(|_| mode == FlightMode::FreeFlight);
    let guidance = match mode {
        FlightMode::Bubble => book
            .and_then(|book| book.active_for_hull(hull))
            .map(|active| active.guidance_for(hull)),
        _ => flight.map(|flight| flight.guidance),
    };
    let refused = |mode| {
        guidance_gate(w, hull, reader, mode)
            .err()
            .map(|refusal| refusal.to_string())
    };
    let intercept_blocked = refused(FreeFlightGuidanceMode::Intercept);
    let match_blocked = refused(FreeFlightGuidanceMode::MatchVelocity);
    let autopilot = match mode {
        // `+helm/autopilot <port>` puts her on the same journey as `+ship/undock <port>` does.
        FlightMode::Passage => match passage_of(w, hull) {
            Some(Passage::UnderWay { port, .. }) => Some(port),
            Some(Passage::Departing { .. }) | None => None,
        },
        FlightMode::FreeFlight => flight
            .filter(|flight| flight.cluster_arrival_ic_s.is_some())
            .map(|flight| venue_name(w, &flight.target_place)),
        FlightMode::Docked | FlightMode::Cluster | FlightMode::Bubble | FlightMode::Adrift => None,
    };
    Some(BridgeFeed {
        seat,
        assigned: assigned_role(w, hull, reader).is_some(),
        guidance: guidance.map(FreeFlightGuidanceMode::token),
        can_intercept: intercept_blocked.is_none(),
        intercept_blocked_text: intercept_blocked,
        can_match: match_blocked.is_none(),
        match_blocked_text: match_blocked,
        autopilot,
    })
}

/// The derelict on `hull`'s tow line and the one in her collar, which are the same hull once the
/// line is on. Everybody aboard is told of both. `contacts` are the frame's own rows, so a
/// `contact_id` names nothing that the reader does not see there.
pub(crate) fn tow_and_clamp(
    w: &World,
    hull: ObjId,
    contacts: &[Value],
) -> (Option<HullRef>, Option<HullRef>) {
    let Some(book) = w.module_state::<SpaceBubbleBook>() else {
        return (None, None);
    };
    let active = book.active_for_hull(hull);
    let hull_ref = |derelict: ObjId| HullRef {
        hull_id: derelict.to_string(),
        name: display_name(w, derelict),
        contact_id: active.and_then(|active| {
            contacts
                .iter()
                .filter_map(|contact| contact["id"].as_str())
                .find(|id| active.hull_for_ship_id(id) == Some(derelict))
                .map(str::to_owned)
        }),
    };
    (
        book.active_tows
            .get(&hull)
            .map(|tow| hull_ref(tow.derelict_hull)),
        book.clamped_derelicts
            .get(&hull)
            .map(|derelict| hull_ref(*derelict)),
    )
}

/// The rows that only a hull at an orbital cluster has.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct ClusterFeed {
    /// The letter of the rock she holds station on.
    pub matched_rock: Option<String>,
    /// How many of her drones are out.
    pub active_drones: usize,
    /// The mining collar and its drones.
    pub mining: Value,
}

/// One `space.cockpit` keyframe.
#[derive(Clone, Debug, PartialEq, Serialize)]
pub struct CockpitFrame {
    /// The ship's name.
    pub callsign: String,
    /// The body she is near. Not sent in a bubble.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub site_id: Option<String>,
    /// What she is doing.
    pub mode: FlightMode,
    /// Whether `+helm/repair`, `+helm/coolant` and `+tac/decoy` work at all (B-215).
    pub bubble_active: bool,
    /// The reader's own bridge. `None` for a person with no station.
    pub bridge: Option<BridgeFeed>,
    /// What the reader may order now (Q-53-1).
    #[serde(flatten)]
    pub orders: OrderList,
    /// The derelict on her tow line.
    pub tow: Option<HullRef>,
    /// The derelict in her collar, which `+helm/tow` puts on the line.
    pub clamp: Option<HullRef>,
    /// The seconds until the voyage goes on, while it waits beside a disabled ship. `None` while
    /// nothing waits, and while `hold` stands.
    pub goes_on_in_s: Option<i64>,
    /// The approach or the collar that holds her beside a disabled ship.
    pub hold: Option<HoldFeed>,
    /// The interdictor's hail, where no customs picket is.
    pub interdictor: Option<InterdictorFeed>,
    /// Nose bearing, degrees.
    pub yaw_deg: i32,
    /// Nose pitch, degrees.
    pub pitch_deg: i32,
    /// Bank angle, degrees.
    pub roll_deg: i32,
    /// Speed, m/s.
    pub speed_mps: i64,
    /// Bearing of her course, degrees.
    pub prograde_bearing_deg: f64,
    /// Pitch of her course, degrees.
    pub prograde_pitch_deg: f64,
    /// The change of speed that her tank still allows, m/s.
    pub delta_v_mps: i64,
    /// Reaction mass in the tank, kg.
    pub propellant_kg: u32,
    /// Hull heat.
    pub heat_permille: u16,
    /// The main drive's throttle.
    pub thrust_permille: u32,
    /// Hull integrity.
    pub hull_pct: u32,
    /// Whether she is out of the fight.
    pub disabled: bool,
    /// The same in a word.
    pub hull_status: &'static str,
    /// Point defense: `AUTO` or `MAN`.
    pub pdc_mode: &'static str,
    /// Emission posture.
    pub emcon: &'static str,
    /// The customs picket's hail and order.
    pub picket: Value,
    /// The faults that `+helm/repair` takes, so none outside a bubble (B-220).
    pub crits: Vec<&'static str>,
    /// Every fault she carries, in a bubble or out of one (B-220).
    pub damaged_subsystems: Vec<&'static str>,
    /// The patches in hand, with the time each still takes.
    pub patches: Vec<Value>,
    /// Decoy canisters left.
    pub decoys_remaining: u8,
    /// How long the decoy out now still burns.
    pub active_decoy_ms: u32,
    /// The bodies in view.
    pub bodies: Vec<Value>,
    /// The ships and torpedoes that her sensors hold.
    pub contacts: Vec<Value>,
    /// The last rows of her fight, oldest first. Empty outside a bubble (Q-53-16).
    pub combat: Vec<CombatRow>,
    /// Her mounts and her lock (doc 49 unit CC.9). Only in a bubble.
    #[serde(skip_serializing_if = "Option::is_none")]
    pub fire: Option<Value>,
    /// Her mining. Only at a cluster.
    #[serde(flatten)]
    pub cluster: Option<ClusterFeed>,
}

impl CockpitFrame {
    /// Add what only `reader`, who is aboard `hull`, is told: their bridge, and their orders.
    pub(crate) fn make_readers_own(
        &mut self,
        w: &World,
        hull: ObjId,
        reader: ObjId,
        ctx: Option<&Ctx<'_>>,
    ) {
        self.bridge = bridge_feed(w, hull, reader, self.mode);
        self.orders = orders_for(w, hull, reader, self, ctx);
    }
}
