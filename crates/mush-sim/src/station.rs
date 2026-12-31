//! E7 cut 5 B5/B6 — the `@station` control-lease ingress and the declared
//! fallback controller (10b §3.5).
//!
//! **B5 — the K6 station-control policy ingress.** `@station/handoff` and
//! `/cancel` ride cut 2's [`Ctx::submit_authoritative`](mush_core::Ctx::submit_authoritative)
//! seam onto the migrated `control_handoff_request`/`control_handoff_cancel`
//! actions (`crate::handoff`), whose `project_offer` declares
//! **`required_channels = []`** and pins the requester's control-generation as a
//! FIXED parameter (candidate (iii); §3.5 as-built). Cut 5 is the **first
//! production `ControlLeaseState` creator**: a focused billet-holder establishes
//! their vacant station's lease. The authority split lives in the action's guard
//! (`crate::handoff::HandoffProvider::project_station_offer`), and the epoch
//! binding is re-checked at apply by `HandoffScheduleAdapter::plan` — so a focus
//! change between request and apply invalidates the in-flight request. The lease
//! state machine is K6's `ControlLeaseState::checked_*`; this module never
//! re-implements it. `/show` is read-only.
//!
//! **B6 — `@station/fallback` and the immediate deterministic controller.** The
//! command declares one bounded whole-document `sim.station_fallback` record (a
//! legacy-post-image exempt write) and mirrors it into a RAM slot the controller
//! reads. On a clean focus switch the released station's declared fallback fires
//! **immediately** on the H-series K7.0 template (`crate::handoff` request via
//! `submit_authoritative`, a deterministic key, **no `PendingDecision`**). Cut 5
//! registers no decision source and no LLM path, so the "a fallback competing
//! with an existing LLM decision reuses that decision's record/idempotency key"
//! clause is a `#[ignore]` K7 pin (§4.0c C).

use std::collections::{BTreeMap, BTreeSet};

use mush_core::matchit::match_object_visible;
use mush_core::{
    ChannelId, CmdError, Ctx, Flags, IdempotencyKeyText, ModuleOp, ModuleWrite, ObjId,
    PerceivedRef, match_object,
};
use serde::{Deserialize, Serialize};
use serde_json::json;
use smol_str::SmolStr;

use crate::NS;
use crate::commands::{focused_station, holds_billet, info, is_admin, rhs_required, st};
use crate::data::{
    HostStations, MAX_GRANTED_CHANNELS, MAX_SEATS_PER_UNIT, SpatialState, StationId, StationSpec,
};

// ---------------------------------------------------------------------------
// 16b cut K.2: the station-topology seam
// ---------------------------------------------------------------------------

/// Why [`declare_station`] refused. Rendered by the caller, so a refusal a
/// viewer may not distinguish stays byte-identical there.
#[derive(Clone, Debug, Eq, PartialEq, thiserror::Error)]
pub enum StationTopologyError {
    /// No such live host.
    #[error("no such unit")]
    NoSuchUnit,
    /// The set is empty, or over [`MAX_GRANTED_CHANNELS`].
    #[error("a station grants 1 to {MAX_GRANTED_CHANNELS} channels")]
    Channels,
    /// The host already carries [`MAX_SEATS_PER_UNIT`] stations.
    #[error("that unit already carries as many stations as it may")]
    Full,
    /// The role label is empty.
    #[error("a station needs a role")]
    NoRole,
    /// The host's control-generation counter is exhausted (E5a S2: arithmetic
    /// overflow **pages**, never stalls).
    #[error("control generation exhausted")]
    CounterExhausted,
    /// The simulation is not composed.
    #[error("the simulation is not available")]
    Unavailable,
}

/// **Declare one control station on a unit** (16b cut K.2, K2; doc 16 §3.3
/// "Stations are on the tank").
///
/// One of the three mechanical seams 16b cut K.2 added to this crate
/// ([`vacate_station`] and [`crate::place_interior`] are the others; the seat
/// seam's own "exactly two `pub fn`s" fence is `seat.rs`'s and is untouched),
/// and the *why* is doc 16's own sentence: a
/// simulator pod's station record lives on the **tank**, so the `helm`,
/// `sensors` and `fire` grants have the tank as their subject and the pod is
/// only where the body sits. The game crate owns that pairing — which pod flies
/// which tank is the centre's content, not the simulation's — and everything
/// mechanical about the station is this crate's: the `stations:<host>` document,
/// the control-generation bump that makes a redefinition visible to every queued
/// intent, and the crew grant re-derived from it. `@spatial/station` is the same
/// write behind a staff verb with an argument parser; this is that write without
/// the parser, so no caller outside this crate has to spell a `HostStations`
/// record or find the persistence.
///
/// **Idempotent**: a station that already carries exactly this role, channel set,
/// priority and console space is left alone and answers `Ok(false)` — no
/// document, no epoch bump, so a pilot boarding the same pod twice does not
/// invalidate their own grant.
///
/// Every fallible check runs before the first mutation.
///
/// # Errors
///
/// [`StationTopologyError`], naming the subject and nothing about who may see
/// it.
pub fn declare_station(
    ctx: &mut Ctx<'_>,
    unit: ObjId,
    station: &StationId,
    role: &str,
    channels: &BTreeSet<ChannelId>,
    space: Option<ObjId>,
    priority: u16,
) -> Result<bool, StationTopologyError> {
    if role.trim().is_empty() {
        return Err(StationTopologyError::NoRole);
    }
    if channels.is_empty() || channels.len() > MAX_GRANTED_CHANNELS {
        return Err(StationTopologyError::Channels);
    }
    if ctx
        .w
        .get(unit)
        .is_none_or(|object| object.flags.contains(Flags::GOING))
    {
        return Err(StationTopologyError::NoSuchUnit);
    }
    let policy = crate::data::passive_rules_value(serde_json::json!({}))
        .map_err(|_| StationTopologyError::Unavailable)?;
    let spec = StationSpec {
        role: SmolStr::new(role),
        channels: channels.clone(),
        priority,
        space,
        policy,
    };
    {
        let held = st(ctx).stations.get(&unit);
        if held.and_then(|hs| hs.stations.get(station)) == Some(&spec) {
            return Ok(false);
        }
        if held.is_some_and(|hs| {
            !hs.stations.contains_key(station) && hs.stations.len() >= MAX_SEATS_PER_UNIT
        }) {
            return Err(StationTopologyError::Full);
        }
    }
    let generation = st(ctx)
        .next_control_generation(unit)
        .map_err(|_| StationTopologyError::CounterExhausted)?;
    // ---- apply: no fallible work past here ----
    let record = {
        let Some(state) = ctx.w.module_state_mut::<SpatialState>() else {
            return Err(StationTopologyError::Unavailable);
        };
        let host = state.stations.entry(unit).or_insert_with(|| HostStations {
            host: unit,
            stations: BTreeMap::new(),
        });
        host.stations.insert(station.clone(), spec);
        let record = host.clone();
        state.apply_control_generation(unit, generation);
        record
    };
    crate::data::persist_stations(ctx.out, &record);
    crate::data::persist_control_gen(ctx.out, unit, generation);
    // A redefined station changes what its holder may do, so whoever crews it
    // gets their grant re-derived — the same republish `@spatial/station` does.
    crate::links::refresh_unit_actors(ctx.w, unit);
    Ok(true)
}

/// **Give one station's billet back** (16b cut K.2, K2; doc 16 §3.8: *seats,
/// leases, focus and pods released atomically*).
///
/// `request_seat_activation(Release | Revoke)` stands a **driver** down and
/// deliberately leaves the billet where it is: in cut 10's story the seat is an
/// NPC's own station and standing down is what returns it to AI control. A
/// simulator cockpit is the other story — the pod is lent for one match, the
/// billet is the loan, and a billet left behind is the next pilot's
/// [`crate::SeatError::StationHeld`]. So this is the give-back, and it is
/// `@spatial/unassign`'s exact write without the staff verb around it: the seat
/// removed, the `assignment:<unit>` document rewritten, the control generation
/// bumped (so every intent queued under the old grant fails
/// `World::channel_grant_is_current`) and the former holder's links re-derived.
///
/// Answers whether anything was held. Idempotent, so a second `EXIT` or a
/// check-in after one costs nothing.
///
/// # Errors
///
/// [`StationTopologyError::CounterExhausted`] or
/// [`StationTopologyError::Unavailable`]; a station nobody holds is `Ok(false)`,
/// not an error.
pub fn vacate_station(
    ctx: &mut Ctx<'_>,
    unit: ObjId,
    station: &StationId,
    actor: ObjId,
) -> Result<bool, StationTopologyError> {
    let held = st(ctx)
        .assignments
        .get(&unit)
        .and_then(|host| host.seats.get(station))
        .is_some_and(|seat| seat.actor == actor);
    if !held {
        return Ok(false);
    }
    let generation = st(ctx)
        .next_control_generation(unit)
        .map_err(|_| StationTopologyError::CounterExhausted)?;
    // ---- apply: no fallible work past here ----
    let record = {
        let Some(state) = ctx.w.module_state_mut::<SpatialState>() else {
            return Err(StationTopologyError::Unavailable);
        };
        let Some(host) = state.assignments.get_mut(&unit) else {
            return Err(StationTopologyError::Unavailable);
        };
        host.seats.remove(station);
        let record = host.clone();
        if record.seats.is_empty() {
            state.assignments.remove(&unit);
        }
        state.derived = crate::graph::rebuild(state);
        state.apply_control_generation(unit, generation);
        record
    };
    crate::data::persist_assignments(ctx.out, &record);
    crate::data::persist_control_gen(ctx.out, unit, generation);
    crate::links::refresh_actor_links(ctx.w, actor);
    crate::journey::helm_changed(ctx, unit);
    Ok(true)
}

/// Byte-identical for an unknown/unviewable unit AND for a station the actor
/// does not hold a billet on (B1): a refusal must reveal nothing about which
/// units or stations exist to an actor with no authority over them.
/// `resolve_visible_unit` collapses the unit level; `station_handoff`'s
/// `holds_billet` gate collapses the station level (an existing-but-not-held
/// station and a non-existent one both refuse with this line to a non-holder).
pub(crate) const NO_SUCH_STATION: &str = "No such station.";

/// One declared station fallback — a bounded whole-document workflow record
/// (family `sim.station_fallback`, a legacy-post-image exempt write). The
/// declared `holder` is the controller the released station hands to.
#[derive(Clone, Debug, Deserialize, Eq, PartialEq, Serialize)]
#[serde(deny_unknown_fields)]
pub struct StationFallback {
    /// The controlled unit.
    pub unit: ObjId,
    /// The unit's station.
    pub station: StationId,
    /// The declared fallback controller the released station hands control to.
    pub holder: ObjId,
}

/// Census bound on the declared-fallback family (B2, folded into D2): a K-style
/// count cap on the RAM mirror and, by construction, the durable
/// `sim.station_fallback` doc set the boot hydration reads back. The count is
/// otherwise only naturally bounded by station topology and the `is_admin` gate;
/// this makes the ceiling explicit so a declared-policy family cannot grow
/// unbounded. Station-name length is bounded by the existing
/// station-must-exist-on-the-unit gate on the declare path.
pub const MAX_STATION_FALLBACKS: usize = 4096;

/// The world-owned RAM mirror of the declared fallbacks (keyed by unit+station),
/// the data the immediate controller reads on a clean switch. Persisted as
/// `sim.station_fallback` docs and re-hydrated at boot from a `station_fallback:`
/// branch in `load_boot` (D2), bounded by [`MAX_STATION_FALLBACKS`].
///
/// Also carries ephemeral RAM `pending_reliefs` mapping `(departed_actor, unit)`
/// to `(released_station, post_bump_epoch)` so multi-billet switches (even on
/// the same unit) and cross-alt releases always project the exact released
/// station's fallback relief (`P2-MOD-65`).
#[derive(Clone, Debug, Default)]
pub struct StationFallbacks {
    fallbacks: BTreeMap<(ObjId, StationId), ObjId>,
    pending_reliefs: BTreeMap<(ObjId, ObjId), (StationId, u64)>,
}

impl StationFallbacks {
    /// The declared fallback controller for one station, if any.
    #[must_use]
    pub fn holder(&self, unit: ObjId, station: &StationId) -> Option<ObjId> {
        self.fallbacks.get(&(unit, station.clone())).copied()
    }

    /// Declare (or replace) one station's fallback controller. Returns `false`
    /// without inserting when a NEW key would exceed [`MAX_STATION_FALLBACKS`]
    /// (re-declaring an existing station never grows the map, so it always
    /// succeeds).
    #[must_use]
    pub fn declare(&mut self, unit: ObjId, station: StationId, holder: ObjId) -> bool {
        let key = (unit, station);
        if !self.fallbacks.contains_key(&key) && self.fallbacks.len() >= MAX_STATION_FALLBACKS {
            return false;
        }
        self.fallbacks.insert(key, holder);
        true
    }

    /// Record the exact released `(station, epoch)` for a pending fallback
    /// relief staged as `actor` on `unit` (`P2-MOD-65`). Bounded by
    /// [`MAX_STATION_FALLBACKS`].
    pub(crate) fn record_pending_relief(
        &mut self,
        actor: ObjId,
        unit: ObjId,
        station: StationId,
        epoch: u64,
    ) {
        let key = (actor, unit);
        if !self.pending_reliefs.contains_key(&key)
            && self.pending_reliefs.len() >= MAX_STATION_FALLBACKS
            && let Some(oldest) = self.pending_reliefs.keys().next().copied()
        {
            self.pending_reliefs.remove(&oldest);
        }
        self.pending_reliefs.insert(key, (station, epoch));
    }

    /// The exact released `(station, epoch)` staged by `fire_station_fallback_as`
    /// for `(actor, unit)`, if any (`P2-MOD-65`).
    #[must_use]
    pub(crate) fn pending_relief(&self, actor: ObjId, unit: ObjId) -> Option<(&StationId, u64)> {
        self.pending_reliefs
            .get(&(actor, unit))
            .map(|(station, epoch)| (station, *epoch))
    }

    /// Clear any recorded pending relief for `(actor, unit)`.
    pub(crate) fn clear_pending_relief(&mut self, actor: ObjId, unit: ObjId) {
        self.pending_reliefs.remove(&(actor, unit));
    }

    /// How many fallbacks are declared.
    #[must_use]
    pub fn len(&self) -> usize {
        self.fallbacks.len()
    }

    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.fallbacks.is_empty()
    }
}

/// The `sim.station_fallback` document key.
pub(crate) fn fallback_key(unit: ObjId, station: &StationId) -> SmolStr {
    SmolStr::new(format!("station_fallback:{}:{}", unit.0, station.as_str()))
}

fn fallbacks<'a>(ctx: &'a Ctx<'_>) -> Option<&'a StationFallbacks> {
    ctx.w.module_state::<StationFallbacks>()
}

/// Resolve a `<unit>` reference with existence hiding (`P2-MOD-61`): an
/// unknown, distant `#dbref`/`*name`, `DARK`, deployed, or transit-concealed
/// unit is refused with the SAME line for non-staff, so the refusal reveals
/// nothing.
fn resolve_visible_unit(
    ctx: &Ctx<'_>,
    unit_ref: &str,
    station: &StationId,
) -> Result<ObjId, CmdError> {
    if is_admin(ctx.w, ctx.actor) {
        return match match_object(ctx.w, ctx.actor, unit_ref) {
            Ok(unit) if ctx.can_perceive(ctx.actor, unit) => Ok(unit),
            _ => Err(CmdError::msg(NO_SUCH_STATION)),
        };
    }
    match_object_visible(ctx.w, ctx.actor, unit_ref, |id| {
        crate::commands::can_see_station_unit(
            ctx.w,
            &|observer, subject| ctx.can_perceive(observer, subject),
            ctx.actor,
            id,
            station,
        )
    })
    .map_err(|_| CmdError::msg(NO_SUCH_STATION))
}

/// Parse `<unit>/<station>` from the lhs. Validates `<station>` syntax BEFORE
/// resolving `<unit>` so an invalid/empty station never acts as a unit
/// existence oracle (`P2-MOD-61`).
fn parse_unit_station(ctx: &Ctx<'_>, lhs: &str) -> Result<(ObjId, StationId), CmdError> {
    let (unit_ref, station_ref) = lhs
        .split_once('/')
        .ok_or_else(|| CmdError::msg("Usage: @station/<verb> <unit>/<station>[=<holder>]"))?;
    let station = StationId::new(station_ref.trim())
        .ok_or_else(|| CmdError::msg("Usage: @station/<verb> <unit>/<station>[=<holder>]"))?;
    let unit = resolve_visible_unit(ctx, unit_ref.trim(), &station)?;
    Ok((unit, station))
}

/// The requester's current control-generation on `unit`'s station — the exact
/// grant epoch the subject query and the apply-time witness compare.
fn requester_grant_epoch(ctx: &Ctx<'_>, unit: ObjId, station: &str) -> Option<u64> {
    actor_grant_epoch(ctx.w, ctx.actor, unit, station)
}

/// The same read for an arbitrary actor (E7c10 B4: the relief is staged as the
/// departing actor, who is not always `ctx.actor`).
pub(crate) fn actor_grant_epoch(
    w: &mush_core::World,
    actor: ObjId,
    unit: ObjId,
    station: &str,
) -> Option<u64> {
    w.command_subjects_of(actor)
        .iter()
        .find(|grant| grant.subject == unit && grant.station.as_str() == station)
        .map(|grant| grant.epoch)
}

/// The primary `@station` verbs. `handoff`/`release`/`cancel` are the authoritative
/// ingress; `show` is read-only; `fallback` writes the exempt record.
pub(crate) fn cmd_station(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    enum StationVerb {
        Release,
        Handoff,
        Cancel,
        Fallback,
        Show,
    }
    let mut selected = None;
    for (name, verb) in [
        ("release", StationVerb::Release),
        ("handoff", StationVerb::Handoff),
        ("cancel", StationVerb::Cancel),
        ("fallback", StationVerb::Fallback),
        ("show", StationVerb::Show),
    ] {
        if ctx.switches.has(name) {
            if selected.is_some() {
                return Err(CmdError::msg(
                    "Use only one @station switch at a time (/handoff, /release, /cancel, /fallback, or /show).",
                ));
            }
            selected = Some(verb);
        }
    }
    let verb = match selected {
        Some(verb) => verb,
        None if ctx.args.raw().trim().is_empty() => StationVerb::Show,
        None => {
            return Err(CmdError::msg(
                "Usage: @station/handoff <unit>/<station>   @station/release <unit>/<station>   @station/cancel <unit>/<station>\n\
                 @station/fallback <unit>/<station>=<who>   @station/show [<unit>/<station>]",
            ));
        }
    };
    // Doc 42 cut CR.0 (Q-42-2, P2-MOD-22): a held person takes, gives and arranges no lease;
    // only a pure read (`/show` with no mutating switch) bypasses operator restraint.
    if !matches!(verb, StationVerb::Show)
        && let Some(why) = crate::journey::operator_restraint(ctx.w, ctx.actor)
    {
        return Err(CmdError::msg(why));
    }
    match verb {
        StationVerb::Release => {
            if ctx.args.rhs().is_some() {
                return Err(CmdError::msg(NO_SUCH_STATION));
            }
            let (unit, station) = parse_unit_station(ctx, ctx.args.lhs())?;
            request_control_release(ctx, unit, &station, ctx.actor)
        }
        StationVerb::Handoff => station_handoff(ctx, false),
        StationVerb::Cancel => station_handoff(ctx, true),
        StationVerb::Fallback => station_fallback(ctx),
        StationVerb::Show => station_show(ctx),
    }
}

/// Whether `actor` is at `station` of `unit`: they drive it, or are an NPC seated at its console.
fn is_driving(w: &mush_core::World, actor: ObjId, unit: ObjId, station: &StationId) -> bool {
    crate::commands::focused_station_of(w, actor).as_ref() == Some(&(unit, station.clone()))
        || crate::handoff::physical_npc_station(w, actor, unit).as_ref() == Some(station)
}

/// Whether `actor` drives something by `+focus` whose console they have left.
fn has_left_focus(w: &mush_core::World, actor: ObjId) -> bool {
    w.module_state::<crate::focus::FocusState>()
        .and_then(|state| state.focus_of_actor(actor))
        .is_some_and(|focus| !focus.proxy && !focus.reach_is_current(w))
}

/// **Whether `@station/handoff` asks for `station` of `unit` for `actor` now**: with the epoch
/// of their grant on it.
///
/// Existence hiding (B1): a station is refused with the SAME `NO_SUCH_STATION`
/// line to any actor who does not hold that billet — whether the station is
/// absent OR merely not this actor's seat. `holds_billet` is false in both
/// cases, so a co-located non-holder can never distinguish an existing station
/// from a missing one, and cannot enumerate a unit's station complement. Only a
/// billet-holder (who already knows the seat exists) sees the "+focus" hint.
pub(crate) fn may_hand_off(
    w: &mush_core::World,
    actor: ObjId,
    unit: ObjId,
    station: &StationId,
) -> Result<u64, CmdError> {
    if !holds_billet(w, actor, unit, station) {
        return Err(CmdError::msg(NO_SUCH_STATION));
    }
    // Focus-gated for new handoffs: the offer is projected only for the actor's
    // focused station (the billet that proves authority and fixes the one
    // channel), with console reach revalidated (`P2-MOD-62`).
    if has_left_focus(w, actor) {
        return Err(CmdError::msg(format!(
            "You are no longer at `{station}`'s console; move back and +focus it again."
        )));
    }
    if !is_driving(w, actor, unit, station) {
        return Err(CmdError::msg(format!(
            "You are not driving `{station}` there; +focus it first."
        )));
    }
    actor_grant_epoch(w, actor, unit, station.as_str())
        .ok_or_else(|| CmdError::msg(NO_SUCH_STATION))
}

/// **Whether `@station/release` asks for the end of `actor`'s control of `station` now**: with
/// the epoch of their grant on it.
pub(crate) fn may_release(
    w: &mush_core::World,
    actor: ObjId,
    unit: ObjId,
    station: &StationId,
) -> Result<u64, CmdError> {
    if has_left_focus(w, actor)
        || !holds_billet(w, actor, unit, station)
        || !is_driving(w, actor, unit, station)
    {
        return Err(CmdError::msg(NO_SUCH_STATION));
    }
    actor_grant_epoch(w, actor, unit, station.as_str())
        .ok_or_else(|| CmdError::msg(NO_SUCH_STATION))
}

/// `@station/handoff <unit>/<station>` (and `/cancel`) — select the migrated K6
/// control-handoff action for the actor's focused station and submit it on cut
/// 2's authoritative seam. A thin selector: no world/module mutation and no
/// success line — the mechanic and the confirmation are the provider's and the
/// durable receipt's. Authority and every coordinate are the offer's
/// (`project_station_offer`); this handler only proves reach/focus for an
/// immediate refusal and passes the exact subject revision. The existence-hiding
/// guarantee holds at BOTH the unit level (`resolve_visible_unit`) and the
/// station level (the `holds_billet` gate below — B1): a co-located non-holder
/// cannot tell an existing station from a missing one.
fn station_handoff(ctx: &mut Ctx<'_>, cancel: bool) -> Result<(), CmdError> {
    let (unit, station) = parse_unit_station(ctx, ctx.args.lhs())?;
    let staff_cancel = cancel && is_admin(ctx.w, ctx.actor);
    if staff_cancel {
        if st(ctx)
            .stations
            .get(&unit)
            .is_none_or(|hs| !hs.stations.contains_key(&station))
        {
            return Err(CmdError::msg(NO_SUCH_STATION));
        }
    } else if cancel {
        // Cancel allows an unfocused billet-holder to withdraw their own
        // stale/pending handoff (P2-MOD-25), and hides a station as
        // [`may_hand_off`] does.
        if !holds_billet(ctx.w, ctx.actor, unit, &station) {
            return Err(CmdError::msg(NO_SUCH_STATION));
        }
    } else {
        let refused = may_hand_off(ctx.w, ctx.actor, unit, &station);
        // A focus that was left behind ends here, whatever the answer.
        if holds_billet(ctx.w, ctx.actor, unit, &station) {
            let _ = crate::commands::invalidate_stale_focus_for_actor(ctx, ctx.actor);
        }
        refused?;
    }
    let action = if cancel {
        crate::handoff::cancel_action_ref(ctx.reg)
    } else {
        crate::handoff::request_action_ref(ctx.reg)
    }
    .ok_or_else(|| CmdError::msg("Station control is not available on this server."))?;
    let revision = if let Some(epoch) = requester_grant_epoch(ctx, unit, station.as_str()) {
        epoch
    } else if staff_cancel && mush_core::perm::has_role(ctx.w, ctx.actor, mush_core::Role::Royalty)
    {
        // Kernel bootstrap staff projection generation for Royalty+ without a billet grant.
        1
    } else {
        return Err(CmdError::msg(NO_SUCH_STATION));
    };
    if !cancel && let Some(slot) = ctx.w.module_state_mut::<StationFallbacks>() {
        slot.clear_pending_relief(ctx.actor, unit);
    }
    submit_station_action(ctx, action, unit, revision, cancel);
    Ok(())
}

/// Submit the request/cancel action through the one authoritative ingress. The
/// offer pins every parameter (`required_channels = []`), so the command
/// supplies none.
fn submit_station_action(
    ctx: &mut Ctx<'_>,
    action: mush_core::DefinitionRef,
    unit: ObjId,
    revision: u64,
    cancel: bool,
) {
    let at = ctx.w.world_ic_now().at;
    let verb = if cancel { "cancel" } else { "handoff" };
    let discriminator = format!("station.{verb}.{}.{at:x}", unit.0);
    let Ok(key) = IdempotencyKeyText::parse_canonical(&discriminator) else {
        info(ctx, "Station control is not available on this server.");
        return;
    };
    ctx.submit_authoritative(
        action,
        PerceivedRef::KnownObject { id: unit, revision },
        Vec::new(),
        json!({}),
        key,
    );
}

/// Voluntarily release the actual holder's K6 lease through its existing
/// request/apply state machine. Leave the person and billet in place until ACK.
/// The source provider proves the real holder and rechecks the station epoch.
pub fn request_control_release(
    ctx: &mut Ctx<'_>,
    unit: ObjId,
    station: &StationId,
    actor: ObjId,
) -> Result<(), CmdError> {
    if let Some(why) = crate::journey::operator_restraint(ctx.w, actor) {
        return Err(CmdError::msg(why));
    }
    if ctx.authoritative_pending(actor)
        || ctx.authoritative_commit_pending()
        || ctx.authoritative_queue_full()
    {
        return Err(CmdError::msg("A control request is already pending."));
    }
    let revision = may_release(ctx.w, actor, unit, station);
    // A focus that was left behind ends here, whatever the answer.
    let _ = crate::commands::invalidate_stale_focus_for_actor(ctx, actor);
    let revision = revision?;
    let action = crate::handoff::release_action_ref(ctx.reg)
        .ok_or_else(|| CmdError::msg("Station control unavailable."))?;
    let key = IdempotencyKeyText::parse_canonical(format!(
        "station.release.{}.{}.{}.{}",
        unit.0,
        actor.0,
        revision,
        ctx.w.world_ic_now().at
    ))
    .map_err(|_| CmdError::msg("Station control unavailable."))?;
    ctx.out
        .defer(mush_core::Deferred::AuthoritativeSubmit(Box::new(
            mush_core::AuthoritativeSubmit {
                actor,
                action,
                subject: PerceivedRef::KnownObject { id: unit, revision },
                targets: Vec::new(),
                parameters: json!({}),
                key,
            },
        )));
    Ok(())
}

/// Request the existing K6 handoff as a physically seated NPC. The campaign
/// caller admits employment and unit permissions before arranging this request.
/// The offer and scheduled apply independently recheck the real console/billet.
///
/// **Doc 47 unit CO.5** (R-47-6): at a console of several channels the one request leases
/// every channel the NPC's billet grants. Answers `Ok(false)` when the NPC already holds all of
/// them.
pub fn request_npc_control(
    ctx: &mut Ctx<'_>,
    unit: ObjId,
    station: &StationId,
    npc: ObjId,
) -> Result<bool, CmdError> {
    if crate::handoff::physical_npc_station(ctx.w, npc, unit).as_ref() != Some(station) {
        return Err(CmdError::msg(
            "NPC is not at its assigned physical console.",
        ));
    }
    // Doc 47 unit CO.5 (R-47-6): every channel the NPC's billet grants, one lease each; a
    // console of one channel is that one channel, as before.
    let channels = ctx
        .w
        .module_state::<SpatialState>()
        .and_then(|state| crate::handoff::npc_channels(state, unit, station, npc))
        .ok_or_else(|| CmdError::msg(NO_SUCH_STATION))?;
    // Advisory duplicate suppression only. The campaign context cannot read
    // Sim's typed family. Actual admission and launch use the real provider.
    let seated = mush_core::PrincipalId::Object { id: npc };
    if channels.iter().all(|channel| {
        crate::seat::channel_lease_holder(ctx.w, unit, channel).as_ref() == Some(&seated)
    }) {
        return Ok(false);
    }
    if ctx.authoritative_pending(npc)
        || ctx.authoritative_commit_pending()
        || ctx.authoritative_queue_full()
    {
        return Err(CmdError::msg("A control request is already pending."));
    }
    let revision = actor_grant_epoch(ctx.w, npc, unit, station.as_str())
        .ok_or_else(|| CmdError::msg(NO_SUCH_STATION))?;
    let action = crate::handoff::request_action_ref(ctx.reg)
        .ok_or_else(|| CmdError::msg("Station control unavailable."))?;
    let key = IdempotencyKeyText::parse_canonical(format!(
        "npc.station.{}.{}.{}.{}",
        unit.0,
        npc.0,
        revision,
        ctx.w.world_ic_now().at
    ))
    .map_err(|_| CmdError::msg("Station request unavailable."))?;
    ctx.out
        .defer(mush_core::Deferred::AuthoritativeSubmit(Box::new(
            mush_core::AuthoritativeSubmit {
                actor: npc,
                action,
                subject: PerceivedRef::KnownObject { id: unit, revision },
                targets: Vec::new(),
                parameters: json!({}),
                key,
            },
        )));
    Ok(true)
}

/// `@station/show [<unit>/<station>]` — the actor's foreground station and its
/// lease disposition (read-only). Names no unit location.
fn station_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // P2-MOD-62: invalidate any broken ordinary console focus before reading.
    let _ = crate::commands::invalidate_stale_focus_for_actor(ctx, ctx.actor);
    // ---- E7c11 independent verify fold, D8 ----
    // Resolve through the ingress. `focused_station` is `FocusState`'s
    // ACTOR-keyed read and a proxy focus is keyed on the NPC, so cut 11 answered
    // "You are driving no station." to somebody who was in fact steering — the
    // first surface a confused driver checks, and the one that made D1's
    // stranding hard to diagnose. The represented NPC is named (T12).
    let drive = crate::focus::proxy_drive_of(ctx.w, ctx.actor);
    let who = drive.as_ref().map_or(ctx.actor, |drive| drive.npc);
    let Some((unit, station)) = focused_station(ctx, who) else {
        info(ctx, "You are driving no station.");
        return Ok(());
    };
    let line = match &drive {
        Some(drive) => format!(
            "You are directing {} at `{station}` on {}.",
            mush_core::output::display_name(ctx.w, drive.npc),
            mush_core::output::display_name(ctx.w, unit)
        ),
        // The number is what `@station/release` takes from inside the unit (53a B-080).
        None => format!(
            "You are driving `{station}` on {} (#{}).",
            mush_core::output::display_name(ctx.w, unit),
            unit.0
        ),
    };
    info(ctx, line);
    Ok(())
}

/// `@station/fallback <unit>/<station>=<who>` (staff) — declare the deterministic
/// fallback controller for a station: one bounded `sim.station_fallback` record
/// plus its RAM mirror. The declared data is what the immediate controller reads
/// on a clean switch.
fn station_fallback(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // ---- E7c11: B0 (T11's guardrail, call site 4 of 4) ----
    // **A fallback change.** The staff gate below is an account power, and a
    // staff account can hold a proxy seat like anyone else; T11 forbids the act
    // *from the seat*, not from the person. Re-declaring the fallback while
    // driving would let the driver choose who the station returns to when they
    // stand down — the give-back T11 exists to keep deterministic.
    //
    // It runs **before** the staff gate deliberately: the refusal is about the
    // actor's own seat, which they already know they hold, so it discloses
    // nothing, and it names the blocker a driver can actually act on
    // (`+seat/leave`) instead of the one they cannot ("Permission denied.").
    crate::focus::seat_restriction(ctx.w, ctx.actor, crate::focus::ProxyAct::FallbackChange)
        .map_err(CmdError::msg)?;
    if !is_admin(ctx.w, ctx.actor) {
        return Err(CmdError::msg("Permission denied."));
    }
    let (unit, station) = parse_unit_station(ctx, ctx.args.lhs())?;
    let holder = match_object(
        ctx.w,
        ctx.actor,
        &rhs_required(ctx, "@station/fallback <unit>/<station>=<who>")?,
    )?;
    // The station must exist on the unit.
    if st(ctx)
        .stations
        .get(&unit)
        .is_none_or(|hs| !hs.stations.contains_key(&station))
    {
        return Err(CmdError::msg(NO_SUCH_STATION));
    }
    let record = StationFallback {
        unit,
        station: station.clone(),
        holder,
    };
    // The RAM mirror the immediate controller reads. Bounded by the census
    // (B2/D2): refuse past the cap BEFORE writing the durable doc, so the RAM
    // mirror and the persisted set never disagree.
    if let Some(slot) = ctx.w.module_state_mut::<StationFallbacks>()
        && !slot.declare(unit, station.clone(), holder)
    {
        return Err(CmdError::msg(
            "Too many station fallbacks are declared; remove one first.",
        ));
    }
    // ...and the durable exempt record.
    ctx.persist(ModuleOp {
        ns: SmolStr::new_static(NS),
        op: ModuleWrite::JsonSet {
            key: fallback_key(unit, &station),
            value: serde_json::to_value(&record).expect("station fallback serializes"),
        },
    });
    info(
        ctx,
        format!(
            "Declared {} as the fallback controller for `{station}` on {}.",
            mush_core::output::display_name(ctx.w, holder),
            mush_core::output::display_name(ctx.w, unit)
        ),
    );
    Ok(())
}

/// The immediate deterministic controller (B6 / invariant 6; K7.0 template),
/// staged **as `actor`** rather than as `ctx.actor`.
///
/// **E7c10 B4/B6 & P2-MOD-65.** On a clean release, focus switch (including
/// cross-alt or same-unit multi-billet switches), proxy stand-down, or stale
/// console invalidation, if a fallback is declared for `(unit, station)`, hand
/// the released station to it **immediately** — a direct `AuthoritativeSubmit`
/// with a deterministic key and **no `PendingDecision`**, staged under the
/// departing `actor` and recording `(actor, unit) -> (station, post-bump
/// epoch)` in [`StationFallbacks`] (for non-self fallbacks) so
/// `project_station_offer` relieves that exact station. Returns whether a
/// submit was staged.
pub(crate) fn fire_station_fallback_as(
    ctx: &mut Ctx<'_>,
    actor: ObjId,
    unit: ObjId,
    station: &StationId,
) -> bool {
    let Some(holder) = fallbacks(ctx).and_then(|f| f.holder(unit, station)) else {
        return false;
    };
    let Some(action) = crate::handoff::request_action_ref(ctx.reg) else {
        return false;
    };
    let Some(revision) = actor_grant_epoch(ctx.w, actor, unit, station.as_str()) else {
        return false;
    };
    // Deterministic over (unit, station, holder): the model's role would only be
    // to select; the mapping here is fixed, so it enters as this actor's own
    // authoritative submission with no captured decision.
    let discriminator = format!(
        "station.fallback.{}.{}.{}",
        unit.0,
        station.as_str(),
        holder.0
    );
    let Ok(key) = IdempotencyKeyText::parse_canonical(&discriminator) else {
        return false;
    };
    // P2-MOD-65: record the exact released station and post-bump epoch for a
    // non-self fallback so `project_station_offer` relieves this exact billet
    // even when the actor holds multiple billets on `unit` or switched to
    // another billet on `unit`.
    if holder != actor
        && let Some(slot) = ctx.w.module_state_mut::<StationFallbacks>()
    {
        slot.record_pending_relief(actor, unit, station.clone(), revision);
    }
    ctx.out
        .defer(mush_core::Deferred::AuthoritativeSubmit(Box::new(
            mush_core::AuthoritativeSubmit {
                actor,
                action,
                subject: PerceivedRef::KnownObject { id: unit, revision },
                targets: Vec::new(),
                parameters: json!({}),
                key,
            },
        )));
    true
}
