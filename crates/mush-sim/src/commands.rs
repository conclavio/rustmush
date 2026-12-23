//! Staff commands: `@domain` and `@spatial` (design §12.2). Royalty+ or the
//! `SIM_ADMIN` power, checked in-handler (the faction idiom).

use std::sync::Arc;

use mush_core::output::display_name;
use std::collections::BTreeSet;

use crate::data::{
    CapacitySpec, DomainId, DomainStatus, HostAssignments, HostMounts, HostStations, MountId,
    MountSpec, PASSIVE_DRIVER, Pose, RECOVERY_LOG, RulesValue, SlotId, SpaceAnchor,
    SpatialCounterError, SpatialParent, SpatialState, StationAssignment, StationId, StationSpec,
    checked_domain_revision, checked_placement_revision, passive_rules_value, persist_assignments,
    persist_control_gen, persist_del, persist_domain, persist_mounts, persist_stations, space_key,
};
use crate::domain::{
    self, ActivationBook, DomainSummary, MAX_ACTIVE_DOMAINS, PromotionTrigger, QUIET_BOUNDARY,
};
use crate::focus::{AccountOracle, ActiveFocus, FocusState, MAX_BILLETS_LISTED, ReachProof};
use crate::graph::{effective_domain, presence, project, verify_indexes, verify_projections};
use crate::journey::{self, CarrierJourney, JourneyBook, JourneyId, JourneyState};
use crate::links::{
    commit_control_bumps_and_refresh, prepare_subtree_control_bumps,
    prepare_subtree_control_bumps_for_staff_place, refresh_actor_links, refresh_unit_actors,
};
use crate::route::{self, LegDef, MAX_LEGS, RouteDef};
use crate::transition::{Transition, move_carrier_subtree, run};
use mush_core::matchit::{is_nearby, match_object_visible};
use mush_core::{
    ArgShape, CanonicalId, ChannelId, ClockRef, ClockStamp, CmdError, CommandCompatibility,
    CommandSpec, Ctx, Flags, ModError, ObjId, ObjKind, Powers, Registrar, Role, match_object, perm,
};
use smol_str::SmolStr;

/// Whether `who` is simulation staff: the `SIM_ADMIN` power or Royalty+. Public so
/// that a panel feed asks the test `@relay` asks and keeps no second copy.
#[must_use]
pub fn is_admin(w: &mush_core::World, who: ObjId) -> bool {
    perm::has_power(w, who, Powers::SIM_ADMIN) || perm::has_role(w, who, Role::Royalty)
}

/// The one refusal every authority gate in this file answers with, so a gate that
/// widens who may act can never also widen what the refusal discloses (E7r1 R6).
fn denied() -> CmdError {
    CmdError::msg("Permission denied.")
}

fn require_admin(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    if is_admin(ctx.w, ctx.actor) {
        Ok(())
    } else {
        Err(denied())
    }
}

pub(crate) fn info(ctx: &mut Ctx<'_>, msg: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "sim", msg.into());
}

pub(crate) fn st<'a>(ctx: &'a Ctx<'_>) -> &'a SpatialState {
    ctx.w
        .module_state::<SpatialState>()
        .expect("sim state slot installed at registration")
}

fn st_mut<'a>(ctx: &'a mut Ctx<'_>) -> &'a mut SpatialState {
    ctx.w
        .module_state_mut::<SpatialState>()
        .expect("sim state slot installed at registration")
}

/// The @spatial/station authoring default priority for a role (the demoted
/// former engine `role_priority` — now an overridable convenience, not engine
/// logic). Staff may pass `priority:<n>` to override.
fn default_station_priority(role: &str) -> u16 {
    match role {
        "pilot" => 2,
        "gunner" => 1,
        _ => 0,
    }
}

fn counter_err(error: SpatialCounterError) -> CmdError {
    CmdError::msg(error.to_string())
}

pub(crate) fn rhs_required(ctx: &Ctx<'_>, usage: &str) -> Result<String, CmdError> {
    ctx.args
        .rhs()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(str::to_string)
        .ok_or_else(|| CmdError::msg(format!("Usage: {usage}")))
}

/// Split a rhs on commas, but stop splitting at the first `{` so a trailing
/// JSON object survives intact. The JSON result is `Err` when a `{` is present
/// but does not parse (so a typo'd pose is reported, never silently dropped).
fn split_rhs(rhs: &str) -> (Vec<String>, Result<Option<serde_json::Value>, String>) {
    let (plain, json_str) = match rhs.find('{') {
        Some(i) => (&rhs[..i], Some(&rhs[i..])),
        None => (rhs, None),
    };
    let parts: Vec<String> = plain
        .split(',')
        .map(|s| s.trim().to_string())
        .filter(|s| !s.is_empty())
        .collect();
    let json = match json_str {
        None => Ok(None),
        Some(j) => serde_json::from_str(j)
            .map(Some)
            .map_err(|e| format!("bad JSON pose: {e}")),
    };
    (parts, json)
}

/// The passive rules value a JSON names: the mount-local pose, a station policy.
fn passive_from(json: Option<serde_json::Value>) -> Result<RulesValue, CmdError> {
    passive_rules_value(json.unwrap_or(serde_json::Value::Null))
        .map_err(|e| CmdError::msg(format!("Invalid passive rules value: {e}")))
}

/// The pose a `@spatial/place` JSON names: `{ x_cm, y_cm[, z_cm, heading_mdeg,
/// posture] }`, whole region centimetres and a heading in millidegrees, is a
/// metric pose (S4) whose posture is the passive rules value over `posture`;
/// anything else is the passive rules value itself, at the origin.
fn pose_from(json: Option<serde_json::Value>) -> Result<Pose, CmdError> {
    let json = json.unwrap_or(serde_json::Value::Null);
    let passive = |data: serde_json::Value| {
        passive_rules_value(data)
            .map_err(|e| CmdError::msg(format!("Invalid passive rules value: {e}")))
    };
    let metric = json.as_object().and_then(|o| {
        Some((
            o.get("x_cm")?.as_i64()?,
            o.get("y_cm")?.as_i64()?,
            o.get("z_cm")
                .and_then(serde_json::Value::as_i64)
                .and_then(|n| i32::try_from(n).ok())
                .unwrap_or(0),
            o.get("heading_mdeg")
                .and_then(serde_json::Value::as_u64)
                .and_then(|n| u32::try_from(n).ok())
                .unwrap_or(0),
            o.get("posture")
                .cloned()
                .unwrap_or_else(|| serde_json::json!({})),
        ))
    });
    match metric {
        Some((x_cm, y_cm, z_cm, heading_mdeg, posture)) => {
            let pose = Pose {
                x_cm,
                y_cm,
                z_cm,
                heading_mdeg,
                posture: passive(posture)?,
            };
            pose.validate().map_err(CmdError::msg)?;
            Ok(pose)
        }
        None => Ok(Pose::passive(passive(json)?)),
    }
}

/// Resolve `<id>` or a host object reference to a domain — which domain
/// `@domain/<switch> <lhs>` names.
///
/// **16b cut S.2** (doc 16 §3.6 "World-side exclusion"): a domain a simulation
/// authority holds does not resolve, for any viewer including staff — the whole
/// `@domain` surface answers as though it were not there, with the two sentences a
/// domain that really is not there already gets. It is the one chokepoint every
/// `@domain` switch takes its subject through, so the exclusion covers the
/// listings *and*, as a consequence, keeps `@domain/retire`, `@domain/present` and
/// `@domain/promote` off an arena's muster while the match runs.
fn resolve_domain(ctx: &Ctx<'_>, s: &str) -> Result<DomainId, CmdError> {
    let s = s.trim();
    let hidden =
        |id: DomainId| crate::deployed::excluded(ctx.w, crate::deployed::Shown::Domain(id));
    let state = st(ctx);
    // A bare number is a domain id; anything else (a name, a #dbref) is a host.
    if let Ok(n) = s.parse::<u64>() {
        return if state.domains.contains_key(&DomainId(n)) && !hidden(DomainId(n)) {
            Ok(DomainId(n))
        } else {
            Err(CmdError::msg(format!("No domain #{n}.")))
        };
    }
    let host = match_object(ctx.w, ctx.actor, s)?;
    state
        .domain_of_host(host)
        .map(|d| d.id)
        .filter(|id| !hidden(*id))
        .ok_or_else(|| CmdError::msg("No such domain (give its id, or its host)."))
}

/// **The one sentence `@spatial <obj>` answers about an object it has nothing to
/// say about** — never placed, and (16b cut S.2) held by a simulation authority.
/// Rendered after the object's display name.
const NOT_SPATIAL: &str = ": not a spatial entity.";

fn sim_err(e: crate::transition::SpatialError) -> CmdError {
    CmdError::msg(e.to_string())
}

// ----------------------------------------------------------------------
// @domain
// ----------------------------------------------------------------------

fn cmd_domain(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_admin(ctx)?;
    if ctx.switches.has("create") {
        domain_create(ctx)
    } else if ctx.switches.has("status") {
        domain_status(ctx)
    } else if ctx.switches.has("pause") {
        domain_set_status(ctx, DomainStatus::Paused)
    } else if ctx.switches.has("resume") {
        domain_set_status(ctx, DomainStatus::Active)
    } else if ctx.switches.has("retire") {
        domain_retire(ctx)
    } else if ctx.switches.has("present") {
        domain_present(ctx)
    } else if ctx.switches.has("promote") {
        domain_promote(ctx)
    } else if ctx.switches.has("demote") {
        domain_demote(ctx)
    } else if ctx.switches.has("summary") {
        domain_summary(ctx)
    } else if ctx.switches.has("tick") {
        domain_tick(ctx)
    } else if ctx.switches.has("replay") {
        domain_replay(ctx)
    } else {
        domain_list(ctx)
    }
}

/// `@domain` bare — every domain, **except one an arena holds** (16b cut S.2; doc
/// 16 §3.6 "World-side exclusion"), for every viewer including staff.
///
/// A domain a match is running on is simply not in the listing: no row, no count,
/// no placeholder. `@arena/status` is where a staffer reads a live match, and it is
/// the only place.
fn domain_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let hidden: Vec<DomainId> = st(ctx)
        .domains
        .keys()
        .copied()
        .filter(|id| crate::deployed::excluded(ctx.w, crate::deployed::Shown::Domain(*id)))
        .collect();
    let lines: Vec<String> = st(ctx)
        .domains
        .values()
        .filter(|d| !hidden.contains(&d.id))
        .map(|d| {
            format!(
                "  #{} {:?} host {} presents in {} ({} local, {} projected)",
                d.id,
                d.status,
                display_name(ctx.w, d.host),
                display_name(ctx.w, d.presentation_location),
                st(ctx)
                    .derived
                    .local_objects
                    .get(&d.id)
                    .map_or(0, |s| s.len()),
                st(ctx).derived.projected.get(&d.id).map_or(0, |s| s.len()),
            )
        })
        .collect();
    if lines.is_empty() {
        info(ctx, "No domains.");
    } else {
        info(ctx, "Domains:");
        for l in lines {
            info(ctx, l);
        }
    }
    Ok(())
}

fn domain_create(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let rhs = rhs_required(ctx, "@domain/create <host>=<driver>[,<presentation room>]")?;
    let (parts, _) = split_rhs(&rhs);
    let driver = parts
        .first()
        .cloned()
        .unwrap_or_default()
        .trim()
        .to_ascii_lowercase();
    // S7: the passive driver is the simulation's own; any other is a module's,
    // registered at its boot (the TacSim ground driver is `tactics.ground`).
    let registered = if driver == PASSIVE_DRIVER {
        None
    } else {
        Some(crate::driver::driver_named(ctx.w, &driver).ok_or_else(|| {
            let names = crate::driver::driver_names(ctx.w);
            CmdError::msg(format!(
                "Unknown driver `{driver}`: `{PASSIVE_DRIVER}`{}.",
                if names.is_empty() {
                    String::new()
                } else {
                    format!(" or one of {}", names.join(", "))
                }
            ))
        })?)
    };
    let host_obj = ctx
        .w
        .get(host)
        .ok_or_else(|| CmdError::msg("No such host."))?;
    if host_obj.flags.contains(Flags::GOING) {
        return Err(CmdError::msg("That host is being destroyed."));
    }
    if !ctx
        .w
        .has_behavior(host, &mush_core::BehaviorId::new("sim.domain").unwrap())
    {
        return Err(CmdError::msg(
            "The host must carry `sim.domain` first (@behavior/add).",
        ));
    }
    if st(ctx).domain_of_host(host).is_some() {
        return Err(CmdError::msg("That host already has a domain."));
    }
    let presentation = match parts.get(1) {
        Some(p) => match_object(ctx.w, ctx.actor, p)?,
        None if host_obj.kind == ObjKind::Room => host,
        None => {
            return Err(CmdError::msg(
                "A non-room host needs an explicit presentation room.",
            ));
        }
    };
    if ctx
        .w
        .get(presentation)
        .is_none_or(|o| o.kind != ObjKind::Room || o.flags.contains(Flags::GOING))
    {
        return Err(CmdError::msg(
            "The presentation location must be a live room.",
        ));
    }
    // S7: a registered driver creates its own domain — a window, for the
    // ground driver — and names it; the passive path below is the simulation's.
    if let Some(driver) = registered {
        let id = driver
            .create(ctx, host, presentation)
            .map_err(|error| CmdError::msg(format!("Driver {}: {error}", driver.name())))?;
        info(
            ctx,
            format!(
                "Created domain #{id} on {} under {} (presents in {}).",
                display_name(ctx.w, host),
                driver.name(),
                display_name(ctx.w, presentation)
            ),
        );
        return Ok(());
    }
    // 16b cut C.2: one implementation of "a passive domain exists on this host",
    // in the library beside `open_window`, so the proving-ground applier and this
    // verb cannot disagree about what a passive domain record is. The staff-facing
    // refusals above are the verb's; the record is the library's.
    let id = crate::window::open_passive_domain(ctx, host, presentation)
        .map_err(|error| CmdError::msg(format!("Cannot create the domain: {error}.")))?;
    info(
        ctx,
        format!(
            "Created domain #{} on {} (presents in {}).",
            id,
            display_name(ctx.w, host),
            display_name(ctx.w, presentation)
        ),
    );
    Ok(())
}

fn domain_status(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    let lines: Vec<String> = {
        let s = st(ctx);
        let d = s
            .domains
            .get(&id)
            .ok_or_else(|| CmdError::msg("No such domain."))?;
        let mut v = vec![format!(
            "Domain #{} — {:?}, driver {}, host {}, presents in {}, revision {}.",
            d.id,
            d.status,
            PASSIVE_DRIVER,
            display_name(ctx.w, d.host),
            display_name(ctx.w, d.presentation_location),
            d.revision
        )];
        let direct = s.derived.domain_direct.get(&id).map_or(0, |x| x.len());
        let local = s.derived.local_objects.get(&id).map_or(0, |x| x.len());
        let proj = s.derived.projected.get(&id).map_or(0, |x| x.len());
        let spaces = s.derived.spaces_in_domain.get(&id).map_or(0, |x| x.len());
        v.push(format!(
            "  {direct} direct, {local} local, {proj} projected, {spaces} fixed space(s)."
        ));
        v
    };
    for l in lines {
        info(ctx, l);
    }
    Ok(())
}

/// Close a domain's standing activation because the domain is leaving
/// `Active` (E7 cut 6 fold, B3): write the summary FIRST — the same order
/// `@domain/demote` uses, so a reader can never see a stood-down domain with no
/// summary — then delete the activation and re-evaluate the queue.
///
/// Before the fold nothing but `@domain/demote` removed an activation, so a
/// retired or paused domain kept one of the eight tactical slots forever and
/// could not even be re-promoted to clear it (`domain_promote` refuses a
/// non-Active domain).
fn release_activation(ctx: &mut Ctx<'_>, id: DomainId, why: &str) {
    match domain::release_activation(ctx, id) {
        Ok((true, dequeued)) => {
            info(
                ctx,
                format!("Domain #{id} stood down ({why}); its summary is written first."),
            );
            for other in dequeued {
                info(ctx, format!("Domain #{other} came off the queue."));
            }
        }
        Ok((false, _)) => {}
        Err(error) => tracing::error!(
            domain = %id,
            %error,
            "sim: a standing activation could not be closed; it keeps its tactical slot. \
             Recommended: @domain/demote the domain by hand"
        ),
    }
}

fn domain_set_status(ctx: &mut Ctx<'_>, status: DomainStatus) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    let rec = {
        let s = st_mut(ctx);
        let d = s
            .domains
            .get_mut(&id)
            .ok_or_else(|| CmdError::msg("No such domain."))?;
        if d.status == DomainStatus::Retired {
            return Err(CmdError::msg("That domain is retired."));
        }
        let revision = checked_domain_revision(id, d.revision).map_err(counter_err)?;
        d.status = status;
        d.revision = revision;
        d.clone()
    };
    persist_domain(ctx.out, &rec);
    info(ctx, format!("Domain #{} is now {:?}.", rec.id, rec.status));
    if rec.status != DomainStatus::Active {
        release_activation(ctx, id, "it is no longer active");
    }
    Ok(())
}

fn domain_retire(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    if st(ctx)
        .domains
        .get(&id)
        .is_some_and(|d| d.status == DomainStatus::Retired)
    {
        return Err(CmdError::msg(format!("Domain #{id} is already retired.")));
    }
    // S7: a driver's domain is the driver's to retire — closing the ground
    // driver's window retires its domain — else the transition is run here.
    let driver = st(ctx)
        .domains
        .get(&id)
        .map(|d| d.driver.clone())
        .and_then(|d| crate::driver::driver_of(ctx.w, &d));
    let retired_by_driver = driver.as_ref().is_some_and(|d| d.closed(ctx, id));
    if !retired_by_driver {
        run(ctx, &Transition::Retire { domain: id }).map_err(sim_err)?;
    }
    info(
        ctx,
        format!("Domain #{id} retired; its host may now drop `sim.domain`."),
    );
    release_activation(ctx, id, "it was retired");
    Ok(())
}

fn domain_present(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    let room_s = rhs_required(ctx, "@domain/present <domain>=<room>")?;
    let room = match_object(ctx.w, ctx.actor, &room_s)?;
    if ctx
        .w
        .get(room)
        .is_none_or(|o| o.kind != ObjKind::Room || o.flags.contains(Flags::GOING))
    {
        return Err(CmdError::msg(
            "The presentation location must be a live room.",
        ));
    }
    let next_revision = {
        let d = st(ctx)
            .domains
            .get(&id)
            .ok_or_else(|| CmdError::msg("No such domain."))?;
        checked_domain_revision(id, d.revision).map_err(counter_err)?
    };
    // Plan: compute every re-projection under the NEW presentation room, and
    // validate them all BEFORE mutating — a refused move leaves the record and
    // the projections untouched (validate-then-apply, like the transitions).
    let moves: Vec<(ObjId, ObjId)> = {
        let s = st(ctx);
        let mut post = s.clone();
        if let Some(d) = post.domains.get_mut(&id) {
            d.presentation_location = room;
        }
        post.derived = crate::graph::rebuild(&post);
        let directs: Vec<ObjId> = post
            .derived
            .domain_direct
            .get(&id)
            .map(|x| x.iter().copied().collect())
            .unwrap_or_default();
        directs
            .iter()
            .flat_map(|root| post.subtree(*root))
            .filter_map(|o| project(&post, ctx.w, o).map(|dest| (o, dest)))
            .collect()
    };
    for (obj, dest) in &moves {
        if ctx.w.get(*obj).and_then(|o| o.location) != Some(*dest) {
            ctx.w.can_move_to(*obj, *dest).map_err(|e| {
                CmdError::msg(format!(
                    "Cannot re-project {}: {e}",
                    display_name(ctx.w, *obj)
                ))
            })?;
        }
    }
    // Apply: re-point the record, then perform the pre-validated moves.
    let rec = {
        let s = st_mut(ctx);
        let d = s
            .domains
            .get_mut(&id)
            .ok_or_else(|| CmdError::msg("No such domain."))?;
        d.presentation_location = room;
        d.revision = next_revision;
        let rec = d.clone();
        s.derived = crate::graph::rebuild(s);
        rec
    };
    persist_domain(ctx.out, &rec);
    for (obj, dest) in moves {
        if ctx.w.get(obj).and_then(|o| o.location) != Some(dest) {
            let _ = ctx.w.move_to(obj, dest);
        }
    }
    info(
        ctx,
        format!(
            "Domain #{} now presents in {}.",
            id,
            display_name(ctx.w, room)
        ),
    );
    Ok(())
}

// ----------------------------------------------------------------------
// @spatial
// ----------------------------------------------------------------------

fn cmd_spatial(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    require_admin(ctx)?;
    let sw = &ctx.switches;
    if sw.has("place") {
        spatial_place(ctx)
    } else if sw.has("unplace") {
        spatial_unplace(ctx)
    } else if sw.has("space") {
        spatial_space(ctx)
    } else if sw.has("unspace") {
        spatial_unspace(ctx)
    } else if sw.has("slot") {
        spatial_slot(ctx)
    } else if sw.has("mount") {
        spatial_mount(ctx)
    } else if sw.has("unmount") {
        spatial_unmount(ctx)
    } else if sw.has("station") {
        spatial_station(ctx)
    } else if sw.has("unstation") {
        spatial_unstation(ctx)
    } else if sw.has("assign") {
        spatial_assign(ctx)
    } else if sw.has("unassign") {
        spatial_unassign(ctx)
    } else if sw.has("authority") {
        spatial_authority(ctx)
    } else if sw.has("egress") {
        spatial_egress(ctx)
    } else if sw.has("detach") {
        spatial_detach(ctx)
    } else if sw.has("quarantine") {
        spatial_quarantine_list(ctx)
    } else if sw.has("recover") {
        spatial_recover(ctx)
    } else if sw.has("validate") {
        spatial_validate(ctx)
    } else if sw.has("tree") {
        spatial_tree(ctx)
    } else if sw.has("log") {
        spatial_log(ctx)
    } else {
        spatial_show(ctx)
    }
}

fn describe_parent(ctx: &Ctx<'_>, p: &SpatialParent) -> String {
    match p {
        SpatialParent::Direct { domain, .. } => format!("direct in domain #{domain}"),
        SpatialParent::Interior { space, slot } => format!(
            "inside {}{}",
            display_name(ctx.w, *space),
            slot.as_ref().map_or(String::new(), |s| format!(" [{s}]"))
        ),
        SpatialParent::Attached { host, mount, .. } => {
            format!("attached to {} at {mount}", display_name(ctx.w, *host))
        }
        SpatialParent::Unplaced => "unplaced".to_string(),
    }
}

/// `@spatial <obj>` — everything the placement graph holds about one object.
///
/// **16b cut S.2** (doc 16 §3.6 "World-side exclusion"): a unit a simulation
/// authority holds answers [`NOT_SPATIAL`] and nothing else, for every viewer
/// including staff. Its placement is frozen and its pose is the arena's, so every
/// line below it would be a stale fact about a unit in a match — and the sentence is
/// the one an object that was never placed at all gets, so the answer hides the
/// custody rather than announcing it.
fn spatial_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let obj = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    if crate::deployed::excluded(ctx.w, crate::deployed::Shown::Unit(obj)) {
        info(ctx, format!("{}{NOT_SPATIAL}", display_name(ctx.w, obj)));
        return Ok(());
    }
    let lines: Vec<String> = {
        let s = st(ctx);
        let mut v = Vec::new();
        let name = display_name(ctx.w, obj);
        if let Some(held) = s.held_placement(obj) {
            v.push(format!(
                "{name}: HELD — unreadable authoritative {} ({})",
                held.key, held.reason
            ));
        } else {
            match s.placements.get(&obj) {
                None => v.push(format!("{name}{NOT_SPATIAL}")),
                Some(p) => {
                    v.push(format!(
                        "{name}: {} (revision {}).",
                        describe_parent(ctx, &p.parent),
                        p.revision
                    ));
                    if let Some(u) = &p.unplaced {
                        v.push(format!(
                            "  {} — {} (previously {}).",
                            if u.quarantined {
                                "QUARANTINED"
                            } else {
                                "unplaced"
                            },
                            u.reason,
                            u.previous
                                .as_ref()
                                .map_or("nothing".to_string(), |pp| describe_parent(ctx, pp))
                        ));
                    }
                    if let Some(d) = effective_domain(s, obj) {
                        v.push(format!(
                            "  effective domain #{d}; presence {:?}.",
                            presence(s, obj)
                        ));
                    }
                }
            }
        }
        if let Some(d) = s.domain_of_host(obj) {
            v.push(format!("  hosts domain #{} ({:?}).", d.id, d.status));
        }
        if let Some(sp) = s.spaces.get(&obj) {
            v.push(format!(
                "  interior space, anchor {}; compartments: {}.",
                match &sp.anchor {
                    SpaceAnchor::FixedDomain { domain, .. } => format!("fixed in #{domain}"),
                    SpaceAnchor::MovingObject { host } =>
                        format!("rides {}", display_name(ctx.w, *host)),
                    SpaceAnchor::Unanchored => "none".into(),
                },
                if sp.compartments.is_empty() {
                    "none".to_string()
                } else {
                    sp.compartments
                        .keys()
                        .map(ToString::to_string)
                        .collect::<Vec<_>>()
                        .join(", ")
                }
            ));
        }
        if let Some(m) = s.mounts.get(&obj) {
            v.push(format!(
                "  mounts: {}.",
                m.mounts
                    .iter()
                    .map(|(k, v)| format!("{k}{}", if v.exposed { " (exposed)" } else { "" }))
                    .collect::<Vec<_>>()
                    .join(", ")
            ));
        }
        let kids = s.children_of(obj);
        if !kids.is_empty() {
            v.push(format!(
                "  dependents: {}.",
                kids.iter()
                    .map(|&k| display_name(ctx.w, k))
                    .collect::<Vec<_>>()
                    .join(", ")
            ));
        }
        v
    };
    for l in lines {
        info(ctx, l);
    }
    Ok(())
}

/// `@spatial/tree <root>` — the placement subtree under one object.
///
/// **16b cut S.2**: a unit a simulation authority holds is not a node of it, and
/// neither are its dependents — the walk does not descend into what is not there.
/// `hidden` is the same predicate [`spatial_show`] uses, resolved once per node.
fn spatial_tree(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let root = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let lines: Vec<String> = {
        let s = st(ctx);
        let mut v = Vec::new();
        fn walk(ctx: &Ctx<'_>, s: &SpatialState, obj: ObjId, depth: usize, v: &mut Vec<String>) {
            if depth > crate::data::MAX_SPATIAL_DEPTH {
                return;
            }
            if crate::deployed::excluded(ctx.w, crate::deployed::Shown::Unit(obj)) {
                return;
            }
            v.push(format!(
                "{}{} — {}",
                "  ".repeat(depth),
                display_name(ctx.w, obj),
                describe_parent(ctx, &s.parent_of(obj))
            ));
            let mut kids: Vec<ObjId> = s.children_of(obj).iter().copied().collect();
            // A domain host also parents its directly placed participants.
            if let Some(d) = s.domain_of_host(obj)
                && let Some(direct) = s.derived.domain_direct.get(&d.id)
            {
                kids.extend(direct.iter().copied());
            }
            for c in kids {
                walk(ctx, s, c, depth + 1, v);
            }
        }
        walk(ctx, s, root, 0, &mut v);
        v
    };
    for l in lines {
        info(ctx, l);
    }
    Ok(())
}

/// 16b cut T.3 (doc 16 §3.1 "Custody"): the `@spatial` admission sites, through
/// the one shared helper and the one named error. A unit an arena holds has its
/// world placement frozen by the check-out; these are the two verbs that would
/// otherwise move it out from under the arena's own integrator.
fn refuse_deployed(ctx: &Ctx<'_>, obj: ObjId) -> Result<(), CmdError> {
    crate::deployed::refuse_if_custodied(ctx.w, obj)
        .map_err(|error| CmdError::msg(error.to_string()))
}

fn spatial_place(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let obj = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    refuse_deployed(ctx, obj)?;
    let rhs = rhs_required(
        ctx,
        "@spatial/place/domain <obj>=<domain>[,{pose}] | /place/interior <obj>=<space>[,<slot>] | /place/attached <obj>=<host>,<mount>[,{pose}]",
    )?;
    let (parts, json) = split_rhs(&rhs);
    let json = json.map_err(CmdError::msg)?;
    let parent = if ctx.switches.has("domain") {
        let d = resolve_domain(ctx, parts.first().map(String::as_str).unwrap_or(""))?;
        SpatialParent::Direct {
            domain: d,
            pose: pose_from(json)?,
        }
    } else if ctx.switches.has("interior") {
        let space = match_object(
            ctx.w,
            ctx.actor,
            parts.first().map(String::as_str).unwrap_or(""),
        )?;
        let slot = parts.get(1).and_then(|s| SlotId::new(s));
        SpatialParent::Interior { space, slot }
    } else if ctx.switches.has("attached") {
        let host = match_object(
            ctx.w,
            ctx.actor,
            parts.first().map(String::as_str).unwrap_or(""),
        )?;
        let mount = parts.get(1).and_then(|m| MountId::new(m)).ok_or_else(|| {
            CmdError::msg("Which mount? @spatial/place/attached <obj>=<host>,<mount>")
        })?;
        SpatialParent::Attached {
            host,
            mount,
            local_pose: json.map(|j| passive_from(Some(j))).transpose()?,
        }
    } else {
        return Err(CmdError::msg(
            "Say how: @spatial/place/domain, /place/interior, or /place/attached.",
        ));
    };
    let desc = describe_parent(ctx, &parent);
    let bumps =
        prepare_subtree_control_bumps_for_staff_place(ctx, st(ctx), obj).map_err(counter_err)?;
    run(ctx, &Transition::Place { obj, parent }).map_err(sim_err)?;
    // Bump control generation FIRST, then republish crew links (P2-MOD-63).
    commit_control_bumps_and_refresh(ctx, obj, &bumps);
    invalidate_stale_foci_after_move(ctx, obj);
    info(ctx, format!("Placed {} {desc}.", display_name(ctx.w, obj)));
    Ok(())
}

fn spatial_unplace(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let obj = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    refuse_deployed(ctx, obj)?;
    let reason = ctx
        .args
        .rhs()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .unwrap_or("staff unplace")
        .to_string();
    let keep = ctx.switches.has("keep");
    let bumps =
        prepare_subtree_control_bumps_for_staff_place(ctx, st(ctx), obj).map_err(counter_err)?;
    run(
        ctx,
        &Transition::Unplace {
            obj,
            reason,
            by: Some(ctx.actor),
            keep,
        },
    )
    .map_err(sim_err)?;
    // Bump control generation FIRST, then retract crew links (P2-MOD-63).
    commit_control_bumps_and_refresh(ctx, obj, &bumps);
    invalidate_stale_foci_after_move(ctx, obj);
    info(ctx, format!("Unplaced {}.", display_name(ctx.w, obj)));
    Ok(())
}

fn parse_anchor(ctx: &Ctx<'_>, s: &str) -> Result<SpaceAnchor, CmdError> {
    let s = s.trim();
    if s.eq_ignore_ascii_case("unanchored") {
        return Ok(SpaceAnchor::Unanchored);
    }
    // The keyword is case-insensitive; the id/name after the colon is not.
    for (pfx, fixed) in [("fixed:", true), ("moving:", false)] {
        // Byte-length-safe and char-boundary-safe: the prefix is all ASCII, so
        // matching it means `pfx.len()` is a valid boundary for the tail slice.
        if s.as_bytes()
            .get(..pfx.len())
            .is_some_and(|h| h.eq_ignore_ascii_case(pfx.as_bytes()))
        {
            let rest = s[pfx.len()..].trim();
            return if fixed {
                Ok(SpaceAnchor::FixedDomain {
                    domain: resolve_domain(ctx, rest)?,
                    anchor_pose: None,
                })
            } else {
                Ok(SpaceAnchor::MovingObject {
                    host: match_object(ctx.w, ctx.actor, rest)?,
                })
            };
        }
    }
    Err(CmdError::msg(
        "Anchor: fixed:<domain>, moving:<host>, or unanchored.",
    ))
}

fn spatial_space(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let space = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let anchor = parse_anchor(
        ctx,
        &rhs_required(
            ctx,
            "@spatial/space <room>=fixed:<domain>|moving:<host>|unanchored",
        )?,
    )?;
    if ctx
        .w
        .get(space)
        .is_none_or(|o| o.kind != ObjKind::Room || o.flags.contains(Flags::GOING))
    {
        return Err(CmdError::msg(
            "An interior space must be a live room (cut 1).",
        ));
    }
    if !ctx
        .w
        .has_behavior(space, &mush_core::BehaviorId::new("sim.interior").unwrap())
    {
        return Err(CmdError::msg(
            "The room must carry `sim.interior` first (@behavior/add).",
        ));
    }
    crate::transition::check_space_membership(st(ctx), space).map_err(sim_err)?;
    // The physical owner rechecks the complete transition and prepares its
    // topology, object projections and personnel capture in one commit. Only
    // the acknowledged provider receipt reports success.
    crate::physical::submit(ctx, Transition::Space { space, anchor }).map_err(CmdError::msg)
}

fn spatial_unspace(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let space = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    {
        let s = st(ctx);
        if !s.spaces.contains_key(&space) {
            return Err(CmdError::msg("That is not an interior space."));
        }
        let n = s.children_of(space).len();
        if n > 0 {
            return Err(CmdError::msg(format!(
                "It still holds {n} occupant(s); move them first."
            )));
        }
        if s.is_placed(space) {
            return Err(CmdError::msg("Unplace the space itself first."));
        }
    }
    {
        let s = st_mut(ctx);
        s.spaces.remove(&space);
        s.derived = crate::graph::rebuild(s);
    }
    persist_del(ctx.out, space_key(space));
    info(
        ctx,
        format!(
            "{} is no longer an interior space.",
            display_name(ctx.w, space)
        ),
    );
    Ok(())
}

fn spatial_slot(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let space = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let rhs = rhs_required(ctx, "@spatial/slot <space>=<slot>[,<max>]")?;
    let (parts, _) = split_rhs(&rhs);
    let slot = parts
        .first()
        .and_then(|s| SlotId::new(s))
        .ok_or_else(|| CmdError::msg("Which slot?"))?;
    let max = parts
        .get(1)
        .map(|m| {
            m.parse::<u32>()
                .map_err(|_| CmdError::msg("Max must be a number."))
        })
        .transpose()?;
    // The one compartment writer (cut IC4, lead ruling L1): the parser stays
    // here, the write is `window::declare_compartment`.
    crate::window::declare_compartment(ctx, space, slot.clone(), max).map_err(CmdError::msg)?;
    info(
        ctx,
        format!(
            "Compartment `{slot}` set on {}.",
            display_name(ctx.w, space)
        ),
    );
    Ok(())
}

fn spatial_mount(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let rhs = rhs_required(ctx, "@spatial/mount <host>=<mount>[,<max>][,exposed]")?;
    let (parts, _) = split_rhs(&rhs);
    let mount = parts
        .first()
        .and_then(|m| MountId::new(m))
        .ok_or_else(|| CmdError::msg("Which mount?"))?;
    let mut max: Option<u32> = Some(1);
    let mut exposed = false;
    for p in parts.iter().skip(1) {
        if p.eq_ignore_ascii_case("exposed") {
            exposed = true;
        } else if let Ok(n) = p.parse::<u32>() {
            max = Some(n);
        } else {
            return Err(CmdError::msg(format!("Unknown mount option `{p}`.")));
        }
    }
    if ctx
        .w
        .get(host)
        .is_none_or(|o| o.flags.contains(Flags::GOING))
    {
        return Err(CmdError::msg("No such host."));
    }
    // A redefinition must not strand already-attached units above the new cap.
    if let Some(max) = max {
        let attached = st(ctx).attachments(host, &mount);
        if attached as u32 > max {
            return Err(CmdError::msg(format!(
                "{attached} unit(s) are mounted there; detach some before lowering the cap to {max}."
            )));
        }
    }
    let rec = {
        let s = st_mut(ctx);
        let m = s.mounts.entry(host).or_insert_with(|| HostMounts {
            host,
            mounts: Default::default(),
        });
        m.mounts.insert(
            mount.clone(),
            MountSpec {
                capacity: CapacitySpec {
                    maximum_items: max,
                    ..Default::default()
                },
                exposed,
            },
        );
        let rec = m.clone();
        // Exposure feeds the projected index and the units' projections.
        s.derived = crate::graph::rebuild(s);
        rec
    };
    persist_mounts(ctx.out, &rec);
    // Re-project whatever is already attached here (exposure may have flipped).
    let moves: Vec<(ObjId, ObjId)> = {
        let s = st(ctx);
        s.children_of(host)
            .iter()
            .copied()
            .filter(|&o| matches!(s.parent_of(o), SpatialParent::Attached { mount: ref m, .. } if *m == mount))
            .flat_map(|o| s.subtree(o))
            .filter_map(|o| project(s, ctx.w, o).map(|dest| (o, dest)))
            .collect()
    };
    for (obj, dest) in moves {
        if ctx.w.get(obj).and_then(|o| o.location) != Some(dest) {
            let _ = ctx.w.move_to(obj, dest);
        }
    }
    info(
        ctx,
        format!("Mount `{mount}` set on {}.", display_name(ctx.w, host)),
    );
    Ok(())
}

fn spatial_unmount(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let mount = MountId::new(&rhs_required(ctx, "@spatial/unmount <host>=<mount>")?)
        .ok_or_else(|| CmdError::msg("Which mount?"))?;
    if st(ctx).attachments(host, &mount) > 0 {
        return Err(CmdError::msg("Detach what is mounted there first."));
    }
    let rec = {
        let s = st_mut(ctx);
        let m = s
            .mounts
            .get_mut(&host)
            .ok_or_else(|| CmdError::msg("No such mount."))?;
        if m.mounts.remove(&mount).is_none() {
            return Err(CmdError::msg("No such mount."));
        }
        let rec = m.clone();
        if rec.mounts.is_empty() {
            s.mounts.remove(&host);
        }
        rec
    };
    persist_mounts(ctx.out, &rec);
    info(
        ctx,
        format!(
            "Mount `{mount}` removed from {}.",
            display_name(ctx.w, host)
        ),
    );
    Ok(())
}

fn spatial_quarantine_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let mut lines: Vec<String> = st(ctx)
        .placements
        .values()
        .filter(|p| p.unplaced.as_ref().is_some_and(|u| u.quarantined))
        .map(|p| {
            format!(
                "  {} — {}",
                display_name(ctx.w, p.object),
                p.unplaced.as_ref().map_or("", |u| u.reason.as_str())
            )
        })
        .collect();
    lines.extend(st(ctx).held_placements.iter().map(|(object, held)| {
        format!(
            "  {} — HELD unreadable {} ({})",
            display_name(ctx.w, *object),
            held.key,
            held.reason
        )
    }));
    lines.extend(
        st(ctx)
            .unbound_placement_docs
            .iter()
            .map(|(key, reason)| format!("  {key} — HELD unbound ({reason})")),
    );
    if lines.is_empty() {
        info(ctx, "Nothing is quarantined.");
    } else {
        info(ctx, "Quarantined:");
        for l in lines {
            info(ctx, l);
        }
    }
    Ok(())
}

fn spatial_recover(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let obj = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    if let Some(held) = st(ctx).held_placement(obj) {
        return Err(CmdError::msg(format!(
            "{} is held because {} is unreadable; repair or migrate the authoritative record before recovery.",
            display_name(ctx.w, obj),
            held.key
        )));
    }
    let rec = {
        let s = st_mut(ctx);
        let p = s
            .placements
            .get_mut(&obj)
            .filter(|p| p.unplaced.as_ref().is_some_and(|u| u.quarantined))
            .ok_or_else(|| CmdError::msg("That is not quarantined."))?;
        let revision = checked_placement_revision(obj, p.revision).map_err(counter_err)?;
        if let Some(u) = p.unplaced.as_mut() {
            u.quarantined = false;
            u.reason = format!("recovered by staff (was: {})", u.reason);
        }
        p.revision = revision;
        p.clone()
    };
    crate::data::persist_placement(ctx.out, &rec);
    info(
        ctx,
        format!(
            "{} recovered; it is unplaced and may be re-placed.",
            display_name(ctx.w, obj)
        ),
    );
    Ok(())
}

fn spatial_validate(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (idx, bad) = {
        let s = st(ctx);
        (verify_indexes(s), verify_projections(s, ctx.w))
    };
    match idx {
        Ok(()) => info(ctx, "Indexes: consistent."),
        Err(e) => info(ctx, format!("Indexes: DRIFT — {e}")),
    }
    if bad.is_empty() {
        info(ctx, "Projections: consistent.");
    } else {
        for (obj, expected, actual) in bad {
            info(
                ctx,
                format!(
                    "Projection drift: {} should be in {} but is in {}.",
                    display_name(ctx.w, obj),
                    display_name(ctx.w, expected),
                    actual.map_or("nowhere".to_string(), |a| display_name(ctx.w, a))
                ),
            );
        }
    }
    let s = st(ctx);
    let q = s
        .placements
        .values()
        .filter(|p| p.unplaced.as_ref().is_some_and(|u| u.quarantined))
        .count()
        + s.held_placements.len()
        + s.unbound_placement_docs.len();
    info(ctx, format!("{q} quarantined."));
    Ok(())
}

fn spatial_log(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lines: Vec<String> = st(ctx)
        .recovery
        .open_entries(RECOVERY_LOG)
        .iter()
        .rev()
        .take(20)
        .map(|e| format!("  {}", e.value))
        .collect();
    if lines.is_empty() {
        info(ctx, "No recovery log entries in the open chunk.");
    } else {
        info(ctx, "Recovery log (newest first):");
        for l in lines {
            info(ctx, l);
        }
    }
    Ok(())
}

// ----------------------------------------------------------------------
// Stations, assignments (cut 2)
// ----------------------------------------------------------------------

fn spatial_station(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let rhs = rhs_required(
        ctx,
        "@spatial/station <host>=<station>,<role>[,space:<room>]",
    )?;
    let (parts, _) = split_rhs(&rhs);
    let station = parts
        .first()
        .and_then(|s| StationId::new(s))
        .ok_or_else(|| CmdError::msg("Which station?"))?;
    let role = parts
        .get(1)
        .cloned()
        .filter(|r| !r.is_empty())
        .ok_or_else(|| CmdError::msg("Give a role (pilot, gunner, ...)."))?;
    let mut space: Option<ObjId> = None;
    let mut channels: BTreeSet<ChannelId> = BTreeSet::new();
    let mut priority: Option<u16> = None;
    for part in parts.iter().skip(2) {
        if let Some(room) = part.strip_prefix("space:") {
            space = Some(match_object(ctx.w, ctx.actor, room.trim())?);
        } else if let Some(pr) = part.strip_prefix("priority:") {
            priority = Some(
                pr.trim()
                    .parse()
                    .map_err(|_| CmdError::msg("priority: must be a number 0-65535."))?,
            );
        } else if let Some(cs) = part.strip_prefix("channels:") {
            for c in cs
                .split(['+', ','])
                .map(str::trim)
                .filter(|s| !s.is_empty())
            {
                channels.insert(
                    ChannelId::new(c)
                        .ok_or_else(|| CmdError::msg(format!("Bad channel `{c}`.")))?,
                );
            }
        } else {
            return Err(CmdError::msg(format!("Unknown station option `{part}`.")));
        }
    }
    let priority = priority.unwrap_or_else(|| default_station_priority(&role));
    let policy = passive_from(None)?;
    if ctx
        .w
        .get(host)
        .is_none_or(|o| o.flags.contains(Flags::GOING))
    {
        return Err(CmdError::msg("No such host."));
    }
    let control_generation = st(ctx).next_control_generation(host).map_err(counter_err)?;
    let rec = {
        let s = st_mut(ctx);
        let hs = s.stations.entry(host).or_insert_with(|| HostStations {
            host,
            stations: Default::default(),
        });
        hs.stations.insert(
            station.clone(),
            StationSpec {
                role: SmolStr::new(&role),
                channels: channels.clone(),
                priority,
                space,
                policy,
            },
        );
        let rec = hs.clone();
        s.apply_control_generation(host, control_generation);
        rec
    };
    persist_stations(ctx.out, &rec);
    persist_control_gen(ctx.out, host, control_generation);
    // A redefined station changes priority/channels; refresh any assigned crew.
    refresh_unit_actors(ctx.w, host);
    // Non-fatal authoring lint: a granted channel no command requires is likely a
    // typo — but stay quiet until channelled commands exist.
    let required = ctx.reg.required_channels();
    if !required.is_empty() {
        let unknown: Vec<String> = channels
            .iter()
            .filter(|c| !required.contains(*c))
            .map(ToString::to_string)
            .collect();
        if !unknown.is_empty() {
            info(
                ctx,
                format!(
                    "Note: no registered command requires channel(s): {}.",
                    unknown.join(", ")
                ),
            );
        }
    }
    info(
        ctx,
        format!(
            "Station `{station}` ({role}, priority {priority}) set on {}.",
            display_name(ctx.w, host)
        ),
    );
    Ok(())
}

fn spatial_unstation(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let station = StationId::new(&rhs_required(ctx, "@spatial/unstation <host>=<station>")?)
        .ok_or_else(|| CmdError::msg("Which station?"))?;
    if st(ctx)
        .assignments
        .get(&host)
        .is_some_and(|a| a.seats.contains_key(&station))
    {
        return Err(CmdError::msg(
            "Someone holds that station; @spatial/unassign first.",
        ));
    }
    let rec = {
        let s = st_mut(ctx);
        let hs = s
            .stations
            .get_mut(&host)
            .ok_or_else(|| CmdError::msg("No such station."))?;
        if hs.stations.remove(&station).is_none() {
            return Err(CmdError::msg("No such station."));
        }
        let rec = hs.clone();
        if rec.stations.is_empty() {
            s.stations.remove(&host);
        }
        rec
    };
    persist_stations(ctx.out, &rec);
    info(
        ctx,
        format!(
            "Station `{station}` removed from {}.",
            display_name(ctx.w, host)
        ),
    );
    Ok(())
}

fn spatial_assign(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let rhs = rhs_required(ctx, "@spatial/assign <host>=<station>,<actor>")?;
    let (parts, _) = split_rhs(&rhs);
    let station = parts
        .first()
        .and_then(|s| StationId::new(s))
        .ok_or_else(|| CmdError::msg("Which station?"))?;
    let actor = match_object(
        ctx.w,
        ctx.actor,
        parts.get(1).map(String::as_str).unwrap_or(""),
    )?;
    assign_station(ctx, host, &station, actor)
}

/// Assign an existing billet through Sim's ordinary assignment writer.
/// Campaign callers must admit the person's employment and unit-use authority.
/// This grants station channels; it neither creates a console nor a control lease.
pub fn assign_station(
    ctx: &mut Ctx<'_>,
    host: ObjId,
    station: &StationId,
    actor: ObjId,
) -> Result<(), CmdError> {
    if ctx
        .w
        .get(actor)
        .is_none_or(|o| o.flags.contains(Flags::GOING))
    {
        return Err(CmdError::msg("No such actor."));
    }
    if !st(ctx)
        .stations
        .get(&host)
        .is_some_and(|hs| hs.stations.contains_key(station))
    {
        return Err(CmdError::msg(
            "That host has no such station (@spatial/station first).",
        ));
    }
    // **B4: the write path can never store what the load refuses.**
    // `MAX_SEATS_PER_UNIT` was enforced only in `boot.rs`'s decode, and neither
    // production writer counted seats — so 65 `@spatial/station`+`@spatial/assign`
    // pairs stored a document the next boot refused WHOLE, dropping all 65 billets
    // and every `ChannelGrant` they published.
    if st(ctx).held_assignment(host).is_some() {
        return Err(CmdError::msg(
            "That host's seat document was refused on load and is held for repair; staff must \
             repair it before its stations can be re-crewed.",
        ));
    }
    if st(ctx).assignments.get(&host).is_some_and(|ha| {
        !ha.seats.contains_key(station) && ha.seats.len() >= crate::data::MAX_SEATS_PER_UNIT
    }) {
        return Err(CmdError::msg(format!(
            "That host already carries {} seats, the most one unit may hold.",
            crate::data::MAX_SEATS_PER_UNIT
        )));
    }
    if let Some(a) = st(ctx).assignments.get(&host)
        && a.seats.get(station).is_some_and(|seat| seat.actor != actor)
    {
        return Err(CmdError::msg(
            "That station is already held; @spatial/unassign first.",
        ));
    }
    let control_generation = st(ctx).next_control_generation(host).map_err(counter_err)?;
    let now = ctx.w.now();
    {
        let s = st_mut(ctx);
        let ha = s
            .assignments
            .entry(host)
            .or_insert_with(|| HostAssignments {
                host,
                seats: Default::default(),
            });
        ha.seats.insert(
            station.clone(),
            StationAssignment {
                actor,
                assigned_at: now,
                // E7c10 B1: staff surgery seats the WHOLE station (`None` = the
                // station's own channel set). Only a proxy seat narrows, and
                // only through `seat::request_seat_activation`.
                granted: None,
            },
        );
        let rec = ha.clone();
        s.derived = crate::graph::rebuild(s);
        s.apply_control_generation(host, control_generation);
        persist_assignments(ctx.out, &rec);
        persist_control_gen(ctx.out, host, control_generation);
    }
    refresh_actor_links(ctx.w, actor);
    info(
        ctx,
        format!(
            "{} now holds `{station}` on {}.",
            display_name(ctx.w, actor),
            display_name(ctx.w, host)
        ),
    );
    Ok(())
}

fn spatial_unassign(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let host = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let station = StationId::new(&rhs_required(ctx, "@spatial/unassign <host>=<station>")?)
        .ok_or_else(|| CmdError::msg("Which station?"))?;
    let former = st(ctx)
        .assignments
        .get(&host)
        .ok_or_else(|| CmdError::msg("No assignments on that host."))?
        .seats
        .get(&station)
        .ok_or_else(|| CmdError::msg("No one holds that station."))?
        .actor;
    let control_generation = st(ctx).next_control_generation(host).map_err(counter_err)?;
    let former = {
        let s = st_mut(ctx);
        let ha = s
            .assignments
            .get_mut(&host)
            .expect("assignment existed during preflight");
        let asg = ha
            .seats
            .remove(&station)
            .expect("station assignment existed during preflight");
        debug_assert_eq!(asg.actor, former);
        let rec = ha.clone();
        if rec.seats.is_empty() {
            s.assignments.remove(&host);
        }
        s.derived = crate::graph::rebuild(s);
        s.apply_control_generation(host, control_generation);
        persist_assignments(ctx.out, &rec);
        persist_control_gen(ctx.out, host, control_generation);
        asg.actor
    };
    refresh_actor_links(ctx.w, former);
    info(
        ctx,
        format!(
            "{} no longer holds `{station}` on {}.",
            display_name(ctx.w, former),
            display_name(ctx.w, host)
        ),
    );
    Ok(())
}

/// `@spatial/authority <actor>` — the read-only inspector: what the actor's
/// derived station grants (subject, station, relation, priority, channels,
/// epoch). Diagnoses fail-safe-open channel typos and stale queued intents.
fn spatial_authority(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let lines: Vec<String> = {
        ctx.w
            .command_subjects_of(actor)
            .iter()
            .map(|l| {
                let ch: Vec<&str> = l
                    .channels
                    .iter()
                    .map(mush_core::ChannelId::as_str)
                    .collect();
                let chans = if ch.is_empty() {
                    "none".to_string()
                } else {
                    ch.join("+")
                };
                format!(
                    "  {} — {}:{} (priority {}, channels: {}, epoch {})",
                    display_name(ctx.w, l.subject),
                    l.station,
                    l.relation,
                    l.priority,
                    chans,
                    l.epoch,
                )
            })
            .collect()
    };
    if lines.is_empty() {
        info(
            ctx,
            format!("{} operates nothing.", display_name(ctx.w, actor)),
        );
    } else {
        info(ctx, format!("{} operates:", display_name(ctx.w, actor)));
        for l in lines {
            info(ctx, l);
        }
    }
    Ok(())
}

// ----------------------------------------------------------------------
// E7c5: focus, billets, identity (cut 5)
// ----------------------------------------------------------------------

fn focus_state<'a>(ctx: &'a Ctx<'_>) -> &'a FocusState {
    ctx.w
        .module_state::<FocusState>()
        .expect("focus state slot installed at registration")
}

fn account_oracle<'a>(ctx: &'a Ctx<'_>) -> &'a AccountOracle {
    ctx.w
        .module_state::<AccountOracle>()
        .expect("account oracle slot installed at registration")
}

/// The `(unit, station)` an actor currently drives in the foreground, if any —
/// the single predicate the command path consults (B3). A billet **is**
/// `assignments.seats[station].actor == actor` plus `stations.stations[station]`;
/// this reports which one is focused.
#[must_use]
pub(crate) fn focused_station(ctx: &Ctx<'_>, actor: ObjId) -> Option<(ObjId, StationId)> {
    focused_station_of(ctx.w, actor)
}

/// The same predicate, over a bare `&World`, for a caller that holds an
/// `&Engine` or a `&World` and no `Ctx`. There is still exactly ONE focus
/// predicate; `focused_station` delegates to it. Enforces continuous reach
/// revalidation (`P2-MOD-62`).
#[must_use]
pub(crate) fn focused_station_of(
    world: &mush_core::World,
    actor: ObjId,
) -> Option<(ObjId, StationId)> {
    world
        .module_state::<FocusState>()?
        .focus_of_actor(actor)
        .filter(|f| f.reach_is_current(world))
        .map(|f| (f.unit, f.station.clone()))
}

/// Whether `actor` holds the seat `station` on `unit` (a billet), and the unit
/// actually defines that station. No focus implied — billet is eligibility.
pub(crate) fn holds_billet(
    w: &mush_core::World,
    actor: ObjId,
    unit: ObjId,
    station: &StationId,
) -> bool {
    let Some(s) = w.module_state::<SpatialState>() else {
        return false;
    };
    s.stations
        .get(&unit)
        .is_some_and(|hs| hs.stations.contains_key(station))
        && s.assignments
            .get(&unit)
            .and_then(|ha| ha.seats.get(station))
            .is_some_and(|seat| seat.actor == actor)
}

/// Non-staff visibility & existence-hiding predicate for `+focus` and `@station`
/// (`P2-MOD-61`). Blocks global `#dbref` / `*name` lookups of distant objects,
/// `GOING` husks, `Flags::DARK` objects and occupants of `DARK` rooms, deployed
/// units (unless the actor is physically aboard that unit or holds `station`'s
/// billet at its live console), `HookPoint::Perceive` concealment (including
/// `mush-atlas` transit concealment), and out-of-band carrier transit units.
///
/// `perceives` answers whether the first may perceive the second, by the live hooks.
pub(crate) fn can_see_station_unit(
    w: &mush_core::World,
    perceives: &dyn Fn(ObjId, ObjId) -> bool,
    actor: ObjId,
    unit: ObjId,
    station: &StationId,
) -> bool {
    let (Some(obj), Some(s)) = (w.get(unit), w.module_state::<SpatialState>()) else {
        return false;
    };
    if obj.flags.contains(Flags::GOING) {
        return false;
    }
    let aboard = matches!(
        s.parent_of(actor),
        SpatialParent::Interior { space, .. } if crate::aboard_host(s, space) == unit
    );
    let holds_this_billet = holds_billet(w, actor, unit, station);
    let at_station_console = holds_this_billet
        && console_room_of(w, unit, station)
            .is_some_and(|room| ReachProof::Console { room }.is_reachable(w, actor));
    let deployed = crate::deployed::excluded(w, crate::deployed::Shown::Unit(unit));
    if deployed && !aboard && !at_station_console {
        return false;
    }
    // When `unit` is deployed, `PlacementGate::perceives` conceals `unit` from
    // room `look` for everyone not spatially aboard it — including a billeted
    // pilot sitting at its remote cab or simulator pod console. Allow that
    // billeted pilot at the live console to reclaim `+focus` / `@station`
    // while keeping `can_perceive` (including `mush-atlas` transit concealment)
    // enforced on all non-deployed targets and non-console callers.
    if unit != actor && !(deployed && at_station_console) && !perceives(actor, unit) {
        return false;
    }
    if let Some(book) = w.module_state::<JourneyBook>() {
        let unit_root = crate::journey::under_way_root_of(s, book, unit);
        if unit_root.is_some() && crate::journey::under_way_root_of(s, book, actor) != unit_root {
            return false;
        }
    }
    let see_hidden = perm::has_power(w, actor, Powers::SEE_HIDDEN);
    if !see_hidden && !perm::controls(w, actor, unit) && !holds_this_billet {
        if obj.flags.contains(Flags::DARK) {
            return false;
        }
        let carried = w.contents_of(actor).contains(&unit);
        let in_dark_room = !carried
            && unit != actor
            && w.get(actor).and_then(|a| a.location).is_some_and(|loc| {
                loc != unit
                    && w.get(loc).is_some_and(|r| r.flags.contains(Flags::DARK))
                    && !perm::controls(w, actor, loc)
            });
        if in_dark_room {
            return false;
        }
    }
    is_nearby(w, actor, unit) || aboard || holds_this_billet
}

/// The live, valid console room a station is operated from (`P2-MOD-62`):
/// its backing cockpit `space` if authored (must be live, unquarantined, and —
/// when an interior space or member room of one — a live stationary unanchored
/// interior, anchored to a non-retired domain, or anchored to a live
/// unquarantined host), else the unit's own live location (when unquarantined).
/// `None` when broken or unplaced (reach fails closed).
#[must_use]
pub(crate) fn console_room_of(
    w: &mush_core::World,
    unit: ObjId,
    station: &StationId,
) -> Option<ObjId> {
    let unit_obj = w.get(unit)?;
    if unit_obj.flags.contains(Flags::GOING) {
        return None;
    }
    let s = w.module_state::<SpatialState>()?;
    let spec = s.stations.get(&unit)?.stations.get(station)?;
    if let Some(space) = spec.space {
        if w.get(space).is_none_or(|o| o.flags.contains(Flags::GOING))
            || s.is_quarantined(space)
            || s.held_placement(space).is_some()
        {
            return None;
        }
        let space_rec = s.spaces.get(&space).or_else(|| {
            s.derived
                .member_of
                .get(&space)
                .and_then(|root| s.spaces.get(root))
        });
        if let Some(rec) = space_rec {
            if w.get(rec.object)
                .is_none_or(|o| o.flags.contains(Flags::GOING))
                || s.is_quarantined(rec.object)
                || s.held_placement(rec.object).is_some()
            {
                return None;
            }
            match &rec.anchor {
                // Stationary interior spaces (e.g. simulator pods, unanchored
                // ground sheds) are valid live console rooms as long as they
                // are neither `GOING`, quarantined, nor held above.
                SpaceAnchor::Unanchored => {}
                SpaceAnchor::FixedDomain { domain, .. } => {
                    if s.domains
                        .get(domain)
                        .is_none_or(|d| d.status == DomainStatus::Retired)
                    {
                        return None;
                    }
                }
                SpaceAnchor::MovingObject { host } => {
                    if w.get(*host).is_none_or(|o| o.flags.contains(Flags::GOING))
                        || s.is_quarantined(*host)
                        || s.held_placement(*host).is_some()
                    {
                        return None;
                    }
                }
            }
        }
        Some(space)
    } else {
        if s.is_quarantined(unit) || s.held_placement(unit).is_some() {
            return None;
        }
        let loc = unit_obj.location?;
        w.get(loc)
            .filter(|o| !o.flags.contains(Flags::GOING))
            .map(|_| loc)
    }
}

/// Relinquish an ordinary (non-proxy) focus whose console reach proof broke,
/// advance its unit's control generation, republish grants, and fire its
/// station's declared fallback (`P2-MOD-62`).
fn relinquish_broken_ordinary_focus(ctx: &mut Ctx<'_>, focus: ActiveFocus) {
    if let Some(state) = ctx.w.module_state_mut::<FocusState>() {
        state.relinquish(focus.account);
    }
    if let Ok(next) = st(ctx).next_control_generation(focus.unit) {
        apply_focus_bump_and_refresh(ctx, focus.unit, next, focus.actor);
    } else {
        refresh_actor_links(ctx.w, focus.actor);
    }
    crate::station::fire_station_fallback_as(ctx, focus.actor, focus.unit, &focus.station);
}

/// If `actor` holds an ordinary (non-proxy) focus whose reach proof is no
/// longer current, relinquish it, bump its unit's epoch, refresh grants, and
/// fire its declared fallback (`P2-MOD-62`). Returns `true` if invalidated.
pub(crate) fn invalidate_stale_focus_for_actor(ctx: &mut Ctx<'_>, actor: ObjId) -> bool {
    let broken = ctx
        .w
        .module_state::<FocusState>()
        .and_then(|state| state.focus_of_actor(actor))
        .filter(|focus| !focus.proxy && !focus.reach_is_current(ctx.w))
        .cloned();
    if let Some(focus) = broken {
        relinquish_broken_ordinary_focus(ctx, focus);
        true
    } else {
        false
    }
}

/// After `moved` changes location or placement, invalidate any ordinary
/// (non-proxy) focus held by `moved` or focused on `moved` (or any unit in its
/// spatial subtree) whose console reach proof broke (`P2-MOD-62`).
pub(crate) fn invalidate_stale_foci_after_move(ctx: &mut Ctx<'_>, moved: ObjId) {
    let _ = invalidate_stale_focus_for_actor(ctx, moved);
    let broken: Vec<ActiveFocus> = {
        let Some(focus_state) = ctx.w.module_state::<FocusState>() else {
            return;
        };
        let units: Vec<ObjId> = ctx
            .w
            .module_state::<SpatialState>()
            .map(|st| st.subtree(moved))
            .unwrap_or_else(|| vec![moved]);
        let mut accounts = BTreeSet::new();
        for unit in units {
            accounts.extend(focus_state.accounts_on_unit(unit));
        }
        accounts
            .into_iter()
            .filter_map(|account| focus_state.focus_of_account(account))
            .filter(|focus| !focus.proxy && !focus.reach_is_current(ctx.w))
            .cloned()
            .collect()
    };
    for focus in broken {
        relinquish_broken_ordinary_focus(ctx, focus);
    }
}

/// Preflight one control-epoch bump for a unit (fails closed on exhaustion,
/// **before** any mutation — invariant: a claim whose bump fails leaves no
/// focus).
pub(crate) fn prepare_focus_bump(ctx: &Ctx<'_>, unit: ObjId) -> Result<u64, CmdError> {
    st(ctx).next_control_generation(unit).map_err(counter_err)
}

/// Commit a preflighted bump and republish the actor's links — **bump then
/// republish**, in that order (contradiction (v)), so the republished grant
/// carries the new epoch and every stale intent fails `channel_grant_is_current`.
pub(crate) fn apply_focus_bump_and_refresh(
    ctx: &mut Ctx<'_>,
    unit: ObjId,
    next: u64,
    actor: ObjId,
) {
    st_mut(ctx).apply_control_generation(unit, next);
    persist_control_gen(ctx.out, unit, next);
    refresh_actor_links(ctx.w, actor);
}

fn cmd_focus(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // Doc 42 cut CR.0 (Q-42-2): a held person takes and gives no focus; the bare form reads.
    let reads = !ctx.switches.has("release") && ctx.args.raw().trim().is_empty();
    if !reads && let Some(why) = crate::journey::operator_restraint(ctx.w, ctx.actor) {
        return Err(CmdError::msg(why));
    }
    if ctx.switches.has("release") {
        focus_release(ctx)
    } else if ctx.args.raw().trim().is_empty() {
        focus_show(ctx)
    } else {
        focus_acquire(ctx)
    }
}

/// **Whether `actor` may take foreground control of any billet**: the account whose one focus it is.
pub(crate) fn may_focus(
    w: &mush_core::World,
    actor: ObjId,
) -> Result<mush_core::AccountId, CmdError> {
    // ---- E7c11: B0 (T11's guardrail, call site 1 of 4) ----
    // **Assumption of another station.** A proxy driver's `+focus` would
    // otherwise `claim` over the account's one foreground focus and silently
    // drop the seat it is driving — the seat's give-back never runs, the NPC's
    // station stays narrowed and the grant stays `Active`. T11 names this act
    // outright; the exit is `+seat/leave`.
    crate::focus::seat_restriction(w, actor, crate::focus::ProxyAct::StationAssumption)
        .map_err(CmdError::msg)?;
    // **Fold F4/B4, the account's one focus slot.** `seat_restriction` above is
    // DRIVER-scoped, so an alt of the driver's account is not narrowed by it —
    // but `FocusState` is ACCOUNT-keyed, and this `claim` would drop the seat
    // with none of a stand-down's work (D1's harm through a second door). The
    // refusal names no T11 act, because the reason is the occupied slot rather
    // than a discretion the alt was granted.
    if let Some(seat) = crate::focus::account_proxy_seat(w, actor)
        && seat.driver != actor
    {
        return Err(CmdError::msg(format!(
            "Another character on your account is driving a seat at `{}`; they must +seat/leave              before this account can take foreground control.",
            seat.station
        )));
    }
    // The immutable account. `None` = unknown = refuse (never a default).
    // **16b cut F.4 made this sentence true.** It used to say "focus is
    // unavailable until you reconnect (staff: relink the character)", and both
    // halves were wrong: the map was built once at boot, so reconnecting re-read
    // nothing, and no staff verb relinks. The map learns of a character in the
    // world-task turn that creates it now, so reaching this means the character
    // genuinely belongs to no account and there is nothing to type.
    w.module_state::<AccountOracle>()
        .and_then(|oracle| oracle.account_of(actor))
        .ok_or_else(|| {
            CmdError::msg("This character has no account on record, so focus is unavailable.")
        })
}

/// **The console of `actor`'s billet `station` on `unit`, when they stand at it.**
pub(crate) fn console_in_reach(
    w: &mush_core::World,
    actor: ObjId,
    unit: ObjId,
    station: &StationId,
) -> Result<ObjId, CmdError> {
    // Ownership alone never satisfies control (invariant 5): a billet is required.
    if !holds_billet(w, actor, unit, station) {
        return Err(CmdError::msg(format!(
            "You hold no billet `{station}` on {}.",
            display_name(w, unit)
        )));
    }
    // Reach: a console must be co-located (cut 5's stub; cut 7 tightens it).
    let room = console_room_of(w, unit, station).ok_or_else(|| {
        CmdError::msg("That station has no console you can reach (it is nowhere placed).")
    })?;
    if !(ReachProof::Console { room }).is_reachable(w, actor) {
        return Err(CmdError::msg(format!(
            "You are not at {}'s console; move there first.",
            display_name(w, unit)
        )));
    }
    Ok(room)
}

/// `+focus <unit>/<station>` — take foreground control of one billet, atomically
/// relinquishing the account's prior focus (invariant 1).
fn focus_acquire(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let raw = ctx.args.raw().trim().to_string();
    let (unit_ref, station_ref) = raw
        .split_once('/')
        .ok_or_else(|| CmdError::msg("Usage: +focus <unit>/<station>"))?;
    // P2-MOD-61: validate `<station>` syntax BEFORE resolving `<unit>` so an
    // invalid/empty station never acts as a unit existence oracle.
    let station = StationId::new(station_ref)
        .ok_or_else(|| CmdError::msg("Usage: +focus <unit>/<station>"))?;
    let account = may_focus(ctx.w, ctx.actor)?;
    // P2-MOD-61: non-staff unit resolution enforces perception, !DARK,
    // !deployed, non-transit, and locality BEFORE revealing any object name.
    let unit = if is_admin(ctx.w, ctx.actor) {
        match_object(ctx.w, ctx.actor, unit_ref.trim())?
    } else {
        match_object_visible(ctx.w, ctx.actor, unit_ref.trim(), |id| {
            can_see_station_unit(
                ctx.w,
                &|observer, subject| ctx.can_perceive(observer, subject),
                ctx.actor,
                id,
                &station,
            )
        })?
    };
    let room = console_in_reach(ctx.w, ctx.actor, unit, &station)?;
    let reach = ReachProof::Console { room };
    // Preflight every bump BEFORE touching focus. The prior focus (if any, on a
    // different unit) is released; both witness bumps are checked here so an
    // exhausted epoch refuses with zero mutation and no focus is left behind.
    let prior_unit = focus_state(ctx).focus_of_account(account).map(|f| f.unit);
    let new_gen = prepare_focus_bump(ctx, unit)?;
    let prior_gen = match prior_unit {
        Some(prior) if prior != unit => Some((prior, prepare_focus_bump(ctx, prior)?)),
        _ => None,
    };
    let acquired_at = ctx.w.world_ic_now();
    // Apply — no fallible work past here. Bump the acquired unit, install the
    // focus (relinquishing the prior atomically), then refresh witnesses; a
    // grant on the released unit is republished under its new epoch too.
    apply_focus_bump_and_refresh(ctx, unit, new_gen, ctx.actor);
    let focus = ActiveFocus {
        account,
        actor: ctx.actor,
        // An ordinary focus is claimed by the character that holds it.
        driver: ctx.actor,
        unit,
        station: station.clone(),
        acquired_at,
        epoch: new_gen,
        reach,
        // `+focus` is always the actor's OWN billet: never a proxy seat.
        proxy: false,
    };
    let released = ctx
        .w
        .module_state_mut::<FocusState>()
        .expect("focus state slot installed at registration")
        .claim(focus);
    if let Some((prior, prior_generation)) = prior_gen {
        apply_focus_bump_and_refresh(ctx, prior, prior_generation, ctx.actor);
    }
    for prior in &released {
        // A different actor of the same account that was displaced: re-derive
        // its links so its (now non-foreground) grants carry the fresh epoch.
        if prior.actor != ctx.actor {
            refresh_actor_links(ctx.w, prior.actor);
        }
    }
    if let Some(slot) = ctx.w.module_state_mut::<crate::station::StationFallbacks>() {
        slot.clear_pending_relief(ctx.actor, unit);
    }
    // C2 / invariant 6 / P2-MOD-65: a focus SWITCH releases the prior station
    // just as `+focus/release` does — including cross-alt displacement and
    // same-unit multi-billet switches — so fire the displaced station's
    // declared fallback AS `prior.actor` (skipping a no-op re-focus on the
    // identical `(actor, unit, station)`).
    for prior in &released {
        if !(prior.actor == ctx.actor && prior.unit == unit && prior.station == station) {
            crate::station::fire_station_fallback_as(ctx, prior.actor, prior.unit, &prior.station);
        }
    }
    info(
        ctx,
        format!(
            "You take foreground control of `{station}` on {}.",
            display_name(ctx.w, unit)
        ),
    );
    Ok(())
}

/// `+focus/release` — relinquish the account's foreground focus.
fn focus_release(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // ---- E7c11 independent verify fold, D1 (T11's guardrail, call site 2 of 4) ----
    // **The sibling switch of the verb that carries call site 1.** A proxy
    // driver's account has exactly one foreground focus and it *is* the seat, so
    // `+focus/release` dropped it while doing none of a stand-down's work:
    // `StationAssignment.granted` was never cleared (the NPC's station stayed
    // narrowed with nobody driving it), no `sim.station.served` marker was
    // written for the interval, `+seat/leave` then answered "You are driving no
    // seat.", and the `prepare_focus_bump` below made an `Active` grant stale to
    // `+seat/activate` too — leaving staff `@seat/revoke` as the only exit. It
    // also fires the seat's own station fallback at a moment of the driver's
    // choosing, which is exactly the determinism `ProxyAct::FallbackChange`'s
    // guard site exists to protect. A proxy driver has no ordinary focus to
    // release, so the refusal is total and costs them nothing; it names
    // `+seat/leave`, the correct exit.
    crate::focus::seat_restriction(ctx.w, ctx.actor, crate::focus::ProxyAct::StationAssumption)
        .map_err(CmdError::msg)?;
    // **Fold F4/B4, the account's one focus slot.** `seat_restriction` above is
    // DRIVER-scoped, so an alt of the driver's account is not narrowed by it —
    // but `FocusState` is ACCOUNT-keyed, and this `claim` would drop the seat
    // with none of a stand-down's work (D1's harm through a second door). The
    // refusal names no T11 act, because the reason is the occupied slot rather
    // than a discretion the alt was granted.
    if let Some(seat) = crate::focus::account_proxy_seat(ctx.w, ctx.actor)
        && seat.driver != ctx.actor
    {
        return Err(CmdError::msg(format!(
            "Another character on your account is driving a seat at `{}`; they must +seat/leave              before this account can take foreground control.",
            seat.station
        )));
    }
    let account = account_oracle(ctx)
        .account_of(ctx.actor)
        .ok_or_else(|| CmdError::msg("Your account is not mapped; there is nothing to release."))?;
    let Some((released_actor, unit, station)) = focus_state(ctx)
        .focus_of_account(account)
        .map(|f| (f.actor, f.unit, f.station.clone()))
    else {
        return Err(CmdError::msg("You hold no foreground focus."));
    };
    let generation = prepare_focus_bump(ctx, unit)?;
    let released = ctx
        .w
        .module_state_mut::<FocusState>()
        .expect("focus state slot installed at registration")
        .relinquish(account);
    // Bump then republish: the released billet still projects its grant (a
    // delayed intent is revalidated and refused), now under the new epoch.
    apply_focus_bump_and_refresh(ctx, unit, generation, ctx.actor);
    if let Some(focus) = &released
        && focus.actor != ctx.actor
    {
        refresh_actor_links(ctx.w, focus.actor);
    }
    // B6 / invariant 6 (C1) / P2-MOD-65: a clean release fires the released
    // station's declared fallback immediately AS `released_actor` (so a
    // cross-alt `+focus/release` revokes the actual holding alt's K6 lease
    // rather than misfiring under `ctx.actor`) — AFTER the epoch bump and
    // republish, pinning the exact released station and post-bump epoch.
    crate::station::fire_station_fallback_as(ctx, released_actor, unit, &station);
    info(ctx, "You relinquish foreground control.");
    Ok(())
}

/// `+focus` (no arg) — show the account's current focus.
fn focus_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let Some(account) = account_oracle(ctx).account_of(ctx.actor) else {
        info(ctx, "Your account is not mapped; you hold no focus.");
        return Ok(());
    };
    // P2-MOD-62: invalidate a broken ordinary console focus before reporting.
    if let Some(stale_actor) = focus_state(ctx)
        .focus_of_account(account)
        .filter(|f| !f.proxy && !f.reach_is_current(ctx.w))
        .map(|f| f.actor)
    {
        let _ = invalidate_stale_focus_for_actor(ctx, stale_actor);
    }
    let line = focus_state(ctx).focus_of_account(account).map(|f| {
        format!(
            "You control `{}` on {} (epoch {}).",
            f.station,
            display_name(ctx.w, f.unit),
            f.epoch
        )
    });
    match line {
        Some(l) => info(ctx, l),
        None => info(ctx, "You hold no foreground focus."),
    }
    Ok(())
}

/// `+stations` — the actor's own billets, with reach and focusability, bounded
/// on records **visited** (D-LBK-5) and disclosing nothing about a unit's
/// location the viewer may not perceive.
fn cmd_stations(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let focused = focused_station(ctx, actor);
    let mut lines: Vec<String> = Vec::new();
    let mut truncated = false;
    {
        let s = st(ctx);
        // B3: iterate the actor's OWN seats via `seats_by_actor`, so the scan cost
        // is bounded by their own billet count and the `MAX_BILLETS_LISTED` cap —
        // never a walk of every unit's whole (uncapped) `seats` map to skip other
        // actors' seats.
        let own: Vec<(ObjId, StationId)> = s
            .derived
            .seats_by_actor
            .get(&actor)
            .map(|seats| seats.iter().cloned().collect())
            .unwrap_or_default();
        for (unit, station) in own {
            if lines.len() >= MAX_BILLETS_LISTED {
                truncated = true;
                break;
            }
            let role = s
                .stations
                .get(&unit)
                .and_then(|hs| hs.stations.get(&station))
                .map_or_else(|| "?".to_string(), |spec| spec.role.to_string());
            let mark = if focused.as_ref() == Some(&(unit, station.clone())) {
                " [FOCUSED]"
            } else {
                ""
            };
            // Name the unit (the crew member knows their own billet) but never its
            // location. The number goes with it: from inside a cab or a bridge the
            // unit's name matches nothing in the room, so `+focus` and `@station`
            // find it by number alone (53a B-080).
            lines.push(format!(
                "  {} (#{}) — `{station}` ({role}){mark}",
                display_name(ctx.w, unit),
                unit.0
            ));
        }
    }
    // ---- E7c11 independent verify fold, D8 ----
    // A live proxy seat is not one of the driver's OWN billets — it is keyed on
    // the NPC — so cut 11 rendered the driver's own list with `[FOCUSED]` on
    // nothing and the thing they were actually steering nowhere on it, while
    // `+focus` reported the seat and `@station/show` denied it. The seat is
    // named here, with the represented NPC identified (T12). An actor with no
    // proxy drive gets byte-identical output.
    let seat_line = crate::focus::proxy_drive_of(ctx.w, ctx.actor).map(|drive| {
        format!(
            "  {} — `{}` (seat: you are directing {}) [FOCUSED]",
            display_name(ctx.w, drive.unit),
            drive.station,
            display_name(ctx.w, drive.npc)
        )
    });
    if lines.is_empty() && seat_line.is_none() {
        info(ctx, "You hold no billets.");
    } else {
        info(ctx, "Your billets:");
        for l in lines {
            info(ctx, l);
        }
        if let Some(l) = seat_line {
            info(ctx, l);
        }
        if truncated {
            info(
                ctx,
                format!("(only the first {MAX_BILLETS_LISTED} billets are shown.)"),
            );
        }
    }
    Ok(())
}

/// `@identity/audit <a>=<b>` — staff: do two characters share an account?
/// Answers same/different and **never an id** (R7); refuses on the unknown.
fn cmd_identity(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if !ctx.switches.has("audit") {
        return Err(CmdError::msg("Usage: @identity/audit <a>=<b>"));
    }
    require_admin(ctx)?;
    let a = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    let b = match_object(
        ctx.w,
        ctx.actor,
        &rhs_required(ctx, "@identity/audit <a>=<b>")?,
    )?;
    let verdict = account_oracle(ctx).same_account(a, b);
    let msg = match verdict {
        Some(true) => format!(
            "{} and {} are the SAME account.",
            display_name(ctx.w, a),
            display_name(ctx.w, b)
        ),
        Some(false) => format!(
            "{} and {} are DIFFERENT accounts.",
            display_name(ctx.w, a),
            display_name(ctx.w, b)
        ),
        None => format!(
            "Cannot determine: {} or {} is not mapped to an account.",
            display_name(ctx.w, a),
            display_name(ctx.w, b)
        ),
    };
    info(ctx, msg);
    Ok(())
}

// ----------------------------------------------------------------------
// egress / detach (cut 2) -- Place with a computed parent
// ----------------------------------------------------------------------

/// The Direct parent an occupant egresses to: the space's effective domain
/// (read from the OCCUPANT while still inside) plus the chosen egress pose.
fn egress_parent(
    ctx: &Ctx<'_>,
    unit: ObjId,
    egress_id: Option<&str>,
) -> Result<SpatialParent, CmdError> {
    let s = st(ctx);
    let SpatialParent::Interior { space, .. } = s.parent_of(unit) else {
        return Err(CmdError::msg(format!(
            "{} is not inside anything.",
            display_name(ctx.w, unit)
        )));
    };
    let domain = effective_domain(s, unit).ok_or_else(|| {
        CmdError::msg("That space has no domain to egress onto (it is unanchored).")
    })?;
    let rec = s.spaces.get(&space);
    let pose = match egress_id {
        Some(id) => Some(
            rec.and_then(|r| r.egresses.get(id))
                .ok_or_else(|| CmdError::msg(format!("No egress `{id}` on that space.")))?
                .to_pose
                .clone(),
        ),
        None => match rec.map(|r| &r.egresses) {
            Some(e) if e.len() == 1 => Some(e.values().next().unwrap().to_pose.clone()),
            Some(e) if e.len() > 1 => {
                return Err(CmdError::msg("Which egress? Several are defined."));
            }
            _ => None,
        },
    };
    let pose = match pose.flatten() {
        Some(pose) => pose,
        None => passive_from(None)?,
    };
    Ok(SpatialParent::Direct {
        domain,
        pose: Pose::passive(pose),
    })
}

fn spatial_egress(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let unit = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    refuse_deployed(ctx, unit)?;
    let egress_id = ctx
        .args
        .rhs()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(str::to_string);
    let parent = egress_parent(ctx, unit, egress_id.as_deref())?;
    let bumps = prepare_subtree_control_bumps(ctx, st(ctx), unit).map_err(counter_err)?;
    run(ctx, &Transition::Place { obj: unit, parent }).map_err(sim_err)?;
    commit_control_bumps_and_refresh(ctx, unit, &bumps);
    invalidate_stale_foci_after_move(ctx, unit);
    info(ctx, format!("{} egressed.", display_name(ctx.w, unit)));
    Ok(())
}

/// The parent a detached child takes: the host's OWN parent (become its sibling).
fn detach_parent(ctx: &Ctx<'_>, host: ObjId) -> Result<SpatialParent, CmdError> {
    match st(ctx).parent_of(host) {
        SpatialParent::Interior { space, .. } => Ok(SpatialParent::Interior { space, slot: None }),
        p @ (SpatialParent::Direct { .. } | SpatialParent::Attached { .. }) => Ok(p),
        SpatialParent::Unplaced => Err(CmdError::msg("The host is not placed; move it first.")),
    }
}

fn spatial_detach(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let child = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    refuse_deployed(ctx, child)?;
    let SpatialParent::Attached { host, .. } = st(ctx).parent_of(child) else {
        return Err(CmdError::msg(format!(
            "{} is not attached to anything.",
            display_name(ctx.w, child)
        )));
    };
    let parent = detach_parent(ctx, host)?;
    let bumps = prepare_subtree_control_bumps(ctx, st(ctx), child).map_err(counter_err)?;
    run(ctx, &Transition::Place { obj: child, parent }).map_err(sim_err)?;
    commit_control_bumps_and_refresh(ctx, child, &bumps);
    invalidate_stale_foci_after_move(ctx, child);
    info(ctx, format!("Detached {}.", display_name(ctx.w, child)));
    Ok(())
}

/// Player-facing `egress` / `disembark`: leave the interior you are in.
pub(crate) fn egress_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let SpatialParent::Interior { space, .. } = st(ctx).parent_of(actor) else {
        return Err(CmdError::msg("You are not inside anything."));
    };
    if let Some(why) = crate::journey::operator_restraint(ctx.w, actor) {
        return Err(CmdError::msg(why));
    }
    // Cut IC4 (doc 18 §4.2 (d)): egress from a multi-room interior would
    // strand the actor on the carrier's passive domain; the ship's own verb
    // puts them out through the lock. Staff `@spatial/egress` is recovery
    // and stays.
    if crate::is_multi_room(st(ctx), space) {
        let host = display_name(ctx.w, crate::aboard_host(st(ctx), space));
        return Err(CmdError::msg(format!(
            "You cannot egress from {host}; use +ship/leave in the {}.",
            display_name(ctx.w, space)
        )));
    }
    refuse_deployed(ctx, actor)?;
    refuse_deployed(ctx, space)?;
    let host = crate::aboard_host(st(ctx), space);
    if host != space {
        refuse_deployed(ctx, host)?;
    }
    let anc = crate::graph::ancestors(st(ctx), space).map_err(sim_err)?;
    for ancestor in anc {
        refuse_deployed(ctx, ancestor)?;
    }
    let restricted_interior = {
        let s = st(ctx);
        let has_compartments = s
            .spaces
            .get(&space)
            .is_some_and(|rec| !rec.compartments.is_empty());
        let has_console = host != space
            && s.stations
                .get(&host)
                .is_some_and(|hs| hs.stations.values().any(|spec| spec.space == Some(space)));
        let holds_host_billet = host != space
            && s.assignments
                .get(&host)
                .is_some_and(|ha| ha.seats.values().any(|seat| seat.actor == actor));
        let focused_on_host = host != space
            && ctx
                .w
                .module_state::<FocusState>()
                .and_then(|focus| focus.focus_of_actor(actor))
                .is_some_and(|focus| focus.unit == host);
        let nested_host =
            host != space && matches!(s.parent_of(host), SpatialParent::Interior { .. });
        crate::is_vault_backing(ctx.w, space)
            || has_compartments
            || has_console
            || holds_host_billet
            || focused_on_host
            || nested_host
    };
    if restricted_interior {
        let host_name = display_name(ctx.w, host);
        return Err(CmdError::msg(format!(
            "You cannot egress directly from {host_name}; leave through its boarding verb."
        )));
    }
    if let Some(hooks) = journey::carrier_hooks(ctx.w)
        && let Some(why) = hooks.refuse_egress(ctx.w, actor, space)
    {
        return Err(CmdError::msg(why));
    }
    let parent = egress_parent(ctx, actor, None)?;
    let dest = match &parent {
        SpatialParent::Direct { domain, .. } => st(ctx)
            .domains
            .get(domain)
            .map(|d| d.presentation_location)
            .ok_or_else(|| CmdError::msg("That space's domain no longer exists."))?,
        _ => return Err(CmdError::msg("That space has no domain to egress onto.")),
    };
    for h in ctx.reg.hooks(mush_core::HookPoint::MoveAttempt).to_vec() {
        if crate::is_placement_gate(&h.hook) {
            continue;
        }
        let hook_ctx = ctx.hook_read_context(&h.module);
        h.hook
            .move_attempt(&hook_ctx, actor, None, dest)
            .map_err(|rt| CmdError::msg(rt.to_plain_text()))?;
    }
    let bumps = prepare_subtree_control_bumps(ctx, st(ctx), actor).map_err(counter_err)?;
    run(ctx, &Transition::Place { obj: actor, parent }).map_err(sim_err)?;
    commit_control_bumps_and_refresh(ctx, actor, &bumps);
    invalidate_stale_foci_after_move(ctx, actor);
    info(ctx, "You egress.");
    Ok(())
}

// ----------------------------------------------------------------------
// ---- E7c6: B3/B6 — @journey ----
// ----------------------------------------------------------------------

/// Default seconds for a leg the staff author gives no explicit time.
const DEFAULT_LEG_S: u32 = route::DEFAULT_TRAVEL_S;
/// The drive class a staff-authored corridor is flown by. Cut 6's journeys take
/// their leg boundaries straight from each `LegDef::base_s` — which is exactly
/// what `route_duration` yields at nominal thrust with no payload — because cut
/// 6 has no pack lookup for a `DriveProfile` and inventing one would be a second
/// source of truth for a duration T1 froze.
const STAFF_DRIVE_CLASS: &str = "manual";

/// The one rule-4 line every refused journey read answers with, so a carrier
/// with no journey, a carrier the viewer does not crew and an object that never
/// existed are byte-identical.
const JOURNEY_NONE: &str = "No journey.";

fn jb<'a>(ctx: &'a Ctx<'_>) -> &'a JourneyBook {
    ctx.w
        .module_state::<JourneyBook>()
        .expect("journey book slot installed at registration")
}

/// The object a carrier's current placement hangs on — the route's origin
/// endpoint. A carrier that is nowhere has no journey to plan.
fn origin_anchor(ctx: &Ctx<'_>, carrier: ObjId) -> Result<ObjId, CmdError> {
    let s = st(ctx);
    match s.parent_of(carrier) {
        SpatialParent::Direct { domain, .. } => s
            .domains
            .get(&domain)
            .map(|d| d.host)
            .ok_or_else(|| CmdError::msg("That carrier's domain no longer exists.")),
        SpatialParent::Interior { space, .. } => Ok(space),
        SpatialParent::Attached { host, .. } => Ok(host),
        SpatialParent::Unplaced => Err(CmdError::msg(
            "That carrier is not placed anywhere; place it first (@spatial/place/*).",
        )),
    }
}

/// The placement a carrier comes to rest at when it reaches `place`: a live
/// domain's direct placement, or an interior space.
fn arrival_parent(ctx: &Ctx<'_>, place: ObjId) -> Result<SpatialParent, CmdError> {
    let s = st(ctx);
    if let Some(d) = s.domain_of_host(place) {
        if d.status != DomainStatus::Active {
            return Err(CmdError::msg(format!(
                "Domain #{} is {:?} and accepts no arrivals.",
                d.id, d.status
            )));
        }
        let id = d.id;
        return Ok(SpatialParent::Direct {
            domain: id,
            pose: pose_from(None)?,
        });
    }
    if s.spaces.contains_key(&place) {
        // **A journey may not dock into a custody backing** (E7 cut 6 fold,
        // C7). `InteriorCustodyProvider::contents` derives a vault's stock
        // purely from the placement graph, so an arrival inside a vault-backed
        // interior would silently make a ship, its bays and everyone aboard
        // vault stock — with no economy act, no journal entry and no owner
        // assent — and the departure would remove them just as silently.
        //
        // The read is direct: `mush-sim -> mush-economy` is a pre-existing,
        // unconditional edge (E3c's `CustodyProvider`), so this needs no oracle
        // and no composition parameter. `None` (the economy is not composed)
        // means "not wired", never "no", like every other optional-module read
        // in the crate. Docking into a vault wants a real deposit act, which is
        // a write across that edge and therefore a later cut's.
        if ctx
            .w
            .module_state::<mush_economy::EconomyStore>()
            .is_some_and(|store| store.snapshot().is_vault_backing(place))
        {
            return Err(CmdError::msg(format!(
                "{} backs a custody vault; a journey cannot dock into one (a deposit is an \
                 economy act, not a placement).",
                display_name(ctx.w, place)
            )));
        }
        return Ok(SpatialParent::Interior {
            space: place,
            slot: None,
        });
    }
    Err(CmdError::msg(
        "A journey's destination must host a live domain (@domain/create) or be an interior space \
         (@spatial/space).",
    ))
}

/// Parse `<route id> <place>[:secs] <place>[:secs] …` into the definition the
/// journey is flown from, plus the placement its last leg arrives at.
///
/// **E7c7 (cut 6 fold, B6).** The id is first offered to the
/// composition-installed [`crate::RouteCatalogState`] — an authored `RouteDef` carries
/// its own legs, drive class, declared propellant and alignment band, so those
/// three accessors finally have a caller. A hand-typed id that names no authored
/// route, or a line that also lists places, still builds the **manual fixture
/// route** exactly as cut 6 did — **for staff**: the catalog is a resolution, never
/// a gate, and the manual arm is a staff act.
///
/// **Doc 18 cut IC0: the manual arm is closed to everyone else.** E7r1 R6 let a
/// crew member depart the hull they drive, and the manual arm then built them any
/// `#dbref` legs at [`DEFAULT_LEG_S`] each, on [`STAFF_DRIVE_CLASS`], with no
/// propellant and no alignment band — a teleport anywhere a domain or an interior
/// stood, for the price of typing a place list. A non-staff actor now gets
/// [`MANUAL_ROUTE_STAFF_ONLY`] for any line that lists places, **before** the catalog
/// is consulted, so the line reads the same whether the id is authored, from
/// elsewhere or nonsense (§4 rule 4, fold O12 kept). An authored route by its bare id
/// is still theirs to fly.
fn build_route(
    ctx: &Ctx<'_>,
    origin: ObjId,
    spec: &str,
) -> Result<(RouteDef, SpatialParent), CmdError> {
    let mut tokens = spec.split_whitespace();
    let id_token = tokens
        .next()
        .ok_or_else(|| CmdError::msg("Usage: @journey/depart <carrier>=<route id> <place>…"))?;
    if id_token.len() > mush_sim_max_route_id_bytes() {
        return Err(CmdError::msg(format!(
            "A route id is at most {} bytes.",
            mush_sim_max_route_id_bytes()
        )));
    }
    let id = CanonicalId::new(id_token)
        .map_err(|e| CmdError::msg(format!("`{id_token}` is not a usable route id: {e}")))?;
    let mut tokens = tokens.peekable();
    if tokens.peek().is_some() && !is_admin(ctx.w, ctx.actor) {
        return Err(CmdError::msg(MANUAL_ROUTE_STAFF_ONLY));
    }
    // **The catalog is consulted on the ID FIRST** (E7 cut 7 independent verify
    // fold, O5). Before the fold the authored arm was gated on
    // `tokens.peek().is_none()`, so ONE extra place token skipped it entirely —
    // including its `from != origin` refusal — and fell into the manual parser,
    // which minted `RouteDef::new(id, …, STAFF_DRIVE_CLASS, 0)` **carrying the
    // authored id** from wherever the carrier happened to be, with none of the
    // authored propellant, alignment band or drive class. The persisted journey
    // then recorded an authored route it had not flown.
    if let Some(authored) = ctx
        .w
        .module_state::<crate::route::RouteCatalogState>()
        .and_then(|catalog| catalog.resolve(ctx.w, &id))
    {
        if tokens.peek().is_some() {
            return Err(CmdError::msg(format!(
                "Route `{id_token}` is authored; drop the place list."
            )));
        }
        let (from, to) = authored.endpoints();
        if from != origin {
            // §4 rule 4 (fold O12): a crew member may read a journey, so the
            // informative form is staff-only — otherwise `/plan` is an oracle
            // over which route ids exist and where each begins.
            return Err(CmdError::msg(if is_admin(ctx.w, ctx.actor) {
                format!(
                    "Route `{id_token}` sets out from {}; {} is at {}.",
                    display_name(ctx.w, from),
                    display_name(ctx.w, origin),
                    display_name(ctx.w, origin)
                )
            } else {
                ROUTE_NOT_FROM_HERE.to_owned()
            }));
        }
        let parent = arrival_parent(ctx, to)?;
        return Ok((authored, parent));
    }
    // A bare id the catalog cannot answer for. For staff that is a usage error;
    // for anyone else it is the SAME line an authored route from elsewhere
    // yields, so the two are indistinguishable (fold O12).
    if tokens.peek().is_none() && !is_admin(ctx.w, ctx.actor) {
        return Err(CmdError::msg(ROUTE_NOT_FROM_HERE));
    }
    let mut legs: Vec<LegDef> = Vec::new();
    let mut last: Option<ObjId> = None;
    for token in tokens {
        // A route past MAX_LEGS is refused by `RouteDef::new` below; refuse the
        // parse early too so a thousand-token line never builds a thousand legs.
        if legs.len() >= MAX_LEGS {
            return Err(CmdError::msg(format!(
                "A route declares at most {MAX_LEGS} legs."
            )));
        }
        let (place_ref, secs) = match token.rsplit_once(':') {
            Some((p, n)) => match n.parse::<u32>() {
                Ok(n) => (p, n),
                Err(_) => (token, DEFAULT_LEG_S),
            },
            None => (token, DEFAULT_LEG_S),
        };
        let place = match_object(ctx.w, ctx.actor, place_ref)?;
        if ctx
            .w
            .get(place)
            .is_none_or(|o| o.flags.contains(Flags::GOING))
        {
            return Err(CmdError::msg(format!("`{place_ref}` is not a live place.")));
        }
        legs.push(
            LegDef::new(place, secs)
                .map_err(|e| CmdError::msg(format!("leg `{place_ref}`: {e}")))?,
        );
        last = Some(place);
    }
    let destination = last.ok_or_else(|| CmdError::msg("A journey needs at least one leg."))?;
    let parent = arrival_parent(ctx, destination)?;
    let drive_class = CanonicalId::new(STAFF_DRIVE_CLASS)
        .map_err(|e| CmdError::msg(format!("bad drive class: {e}")))?;
    let route = RouteDef::new(id, (origin, destination), legs, drive_class, 0)
        .map_err(|e| CmdError::msg(e.to_string()))?;
    Ok((route, parent))
}

const fn mush_sim_max_route_id_bytes() -> usize {
    crate::route::MAX_ROUTE_ID_BYTES
}

/// The one line a non-staff actor gets for an authored route that does not set
/// out from here — byte-identical to what an unknown id yields, so a crew route
/// probe learns nothing (§4 rule 4, fold O12).
pub const ROUTE_NOT_FROM_HERE: &str = "That route does not set out from here.";

/// The one line a non-staff actor gets for any `@journey/depart` or `/plan` line
/// that lists places (doc 18 cut IC0): the hand-built route is a staff act, and the
/// line is answered before the catalog is consulted so it names nothing about the id.
pub const MANUAL_ROUTE_STAFF_ONLY: &str =
    "A route is flown by its authored id; a hand-built place list is a staff act.";

/// **The carrier-root invariant and the seal, surfaced early.**
/// `move_carrier_subtree` refuses a root that would come to rest inside its own
/// subtree or inside ANOTHER carrier that is under way, but refusing either at
/// arrival would strand a carrier that had already flown the whole passage. The
/// same two checks run here, at `/plan`, `/depart` and `/divert`, so an
/// unreachable destination never departs (E7 cut 6 fold, C1(b)).
fn refuse_unreachable_destination(
    ctx: &Ctx<'_>,
    carrier: ObjId,
    destination: &SpatialParent,
) -> Result<(), CmdError> {
    let anchor = match destination {
        SpatialParent::Direct { domain, .. } => st(ctx).domains.get(domain).map(|d| d.host),
        SpatialParent::Interior { space, .. } => Some(*space),
        SpatialParent::Attached { host, .. } => Some(*host),
        SpatialParent::Unplaced => None,
    };
    let Some(anchor) = anchor else { return Ok(()) };
    if anchor == carrier || st(ctx).subtree(carrier).contains(&anchor) {
        return Err(CmdError::msg(format!(
            "{} carries {} — a carrier cannot come to rest inside its own hold, at any depth.",
            display_name(ctx.w, carrier),
            display_name(ctx.w, anchor)
        )));
    }
    if let Some(root) = mush_sim_under_way_root_of(ctx, anchor) {
        return Err(CmdError::msg(format!(
            "{} is aboard {}, which is under way; nothing crosses a carrier's boundary \
             mid-journey, so a journey cannot end there.",
            display_name(ctx.w, anchor),
            display_name(ctx.w, root)
        )));
    }
    Ok(())
}

/// The under-way carrier root `obj` rides, if any — the one predicate the seal
/// uses, read from the command path.
fn mush_sim_under_way_root_of(ctx: &Ctx<'_>, obj: ObjId) -> Option<ObjId> {
    crate::journey::under_way_root_of(st(ctx), jb(ctx), obj)
}

/// Why a carrier may not set out. One predicate, shared by `/plan`, `/depart`
/// and `/divert`, so the dry run and the commit can never disagree.
fn journey_ineligible(ctx: &Ctx<'_>, carrier: ObjId) -> Option<String> {
    journey_ineligible_inner(ctx, carrier, false)
}

fn journey_ineligible_inner(
    ctx: &Ctx<'_>,
    carrier: ObjId,
    allow_root_field_mark: bool,
) -> Option<String> {
    let name = display_name(ctx.w, carrier);
    match ctx.w.get(carrier) {
        None => return Some("No such object.".into()),
        Some(o) if o.flags.contains(Flags::GOING) => {
            return Some(format!("{name} is being destroyed."));
        }
        // P2-MOD-84: only `ObjKind::Thing` carrier objects may fly a route
        // (reject actors `Player`/`Npc` as well as `Room`/`Exit`).
        Some(o) if o.kind != ObjKind::Thing => {
            return Some(format!("{name} cannot fly a route."));
        }
        _ => {}
    }
    if mush_core::BehaviorId::new("sim.participant")
        .ok()
        .is_none_or(|participant| !ctx.w.has_behavior(carrier, &participant))
    {
        return Some(format!("{name} cannot fly a route."));
    }
    {
        let s = st(ctx);
        if s.spaces.contains_key(&carrier) || s.domain_of_host(carrier).is_some() {
            return Some(format!("{name} cannot fly a route."));
        }
        if matches!(
            s.parent_of(carrier),
            SpatialParent::Interior { space, .. } if crate::is_vault_backing(ctx.w, space)
        ) {
            return Some(format!("{name} cannot depart from inside a vault."));
        }
    }
    if jb(ctx).under_way(carrier) {
        return Some(format!(
            "{name} is already under way (@journey/divert to re-plan it)."
        ));
    }
    // **The seal, read as a command refusal** (E7 cut 6 fold, C1(a)). Without
    // this, any `sim.participant` inside a cruising carrier's subtree could be
    // given a journey of its own and leave the sealed subtree mid-leg — the
    // exact act `@spatial/place` refuses with `CarrierSealed`.
    if let Some(root) = mush_sim_under_way_root_of(ctx, carrier)
        && root != carrier
    {
        return Some(format!(
            "{name} is aboard {}, which is under way; nothing crosses a carrier's boundary \
             mid-journey.",
            display_name(ctx.w, root)
        ));
    }
    // The census (E7 cut 6 fold, B8): the `cjourney:` key space is bounded, and
    // the bound is checked before the record exists, not after.
    if jb(ctx).journeys.len() >= crate::journey::MAX_CARRIER_JOURNEYS
        && !jb(ctx).journeys.contains_key(&carrier)
    {
        return Some(format!(
            "This world already holds {} carrier journeys ({name} would be one too many); close \
             one before opening another.",
            crate::journey::MAX_CARRIER_JOURNEYS
        ));
    }
    let s = st(ctx);
    if s.held_placement(carrier).is_some() {
        return Some(format!(
            "{name} has a held unreadable placement; staff must repair it first."
        ));
    }
    if s.is_quarantined(carrier) {
        return Some(format!("{name} is quarantined; @spatial/recover it first."));
    }
    // Dry-running a confirmed IC-field breakoff (`depart_ineligible_after_field_exit`)
    // excuses ONLY the carrier root's own IC-field deployment mark (never an OOC
    // arena match mark, never an IC exclusion hold, and never a deployed subtree
    // descendant). Actual departure (`depart`) always runs with
    // `allow_root_field_mark = false` once the field host has checked the carrier in.
    let root_excused = allow_root_field_mark
        && crate::deployed::mark_of(ctx.w, carrier).is_some_and(|mark| mark.field.is_some());
    if !root_excused && let Err(deployed) = crate::deployed::refuse_if_deployed(ctx.w, carrier) {
        return Some(deployed.to_string());
    }
    if let Some(why) = crate::ic_exclusion::forbids_journey(ctx.w, carrier) {
        return Some(why);
    }
    for node in s.subtree(carrier) {
        if node == carrier && root_excused {
            continue;
        }
        if let Err(deployed) = crate::deployed::refuse_if_deployed(ctx.w, node) {
            return Some(deployed.to_string());
        }
    }
    None
}

/// Whether `actor` crews `unit` at ANY of its authored stations — the read
/// gate for `@journey/show|list|plan` (E7 cut 6 fold, D5(b)). Reuses cut 5's
/// `holds_billet` exactly, so "who may read this ship's journey" and "who may
/// drive it" have one answer.
fn crews(ctx: &Ctx<'_>, actor: ObjId, unit: ObjId) -> bool {
    st(ctx).stations.get(&unit).is_some_and(|hs| {
        hs.stations
            .keys()
            .any(|s| holds_billet(ctx.w, actor, unit, s))
    })
}

/// The read gate: staff, or an actor who holds a billet on that carrier.
fn may_read_journey(ctx: &Ctx<'_>, carrier: ObjId) -> bool {
    is_admin(ctx.w, ctx.actor) || crews(ctx, ctx.actor, carrier)
}

fn check_journey_switches(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    let modes = ["depart", "divert", "plan", "show"]
        .into_iter()
        .filter(|sw| ctx.switches.has(sw))
        .count();
    if modes > 1 {
        return Err(CmdError::msg(
            "Use only one @journey switch at a time (/depart, /divert, /plan, or /show).",
        ));
    }
    Ok(())
}

fn check_operator_restraint(ctx: &Ctx<'_>) -> Result<(), CmdError> {
    if let Some(why) = crate::journey::operator_restraint(ctx.w, ctx.actor) {
        return Err(CmdError::msg(why));
    }
    Ok(())
}

fn cmd_journey(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // **`/depart` is crew-driven since E7 residue pass 1 (R6; 10b §15.1 item 10).**
    // Cut 6 D5(b) made the whole write half staff-only because crew authority —
    // seats, proxies, musters, consent — was cut 10's, and cut 11 B0 landed the
    // *refusing* half (`seat_restriction`). The *permitting* half is here, and it
    // lives inside `journey_depart` because the carrier is resolved there:
    // `may_command_departure` answers staff, an owner/controller, or a billet
    // holder, and everybody else gets the byte-identical `denied()`.
    //
    // **`/divert` stays staff-only, deliberately.** A divert re-writes a route
    // that is already under way with everyone aboard committed to it; doc 10 §11's
    // proving loop needs *departure* without a staff step and asks nothing about
    // diversion, and cut 6's `fail` path names `@journey/divert` as the staff
    // recovery route for a stopped hull (§15.1 item 4's "the interim is not a
    // stall"). Widening it would remove the only recovery a staffer has.
    //
    // The READS are open to an actor who crews the carrier, because cut 5's whole
    // premise is that the focused station is the live control surface; a
    // bystander gets the byte-identical rule-4 `"No journey."`, so the read
    // leaks nothing.
    // ---- E7c11: B0 (T11's guardrail, call site 3 of 3) ----
    // **Departure from the authorized operation.** `/depart` and `/divert` put
    // the hull and everyone inside it under way; T11 names both. As with
    // `@station/fallback` the staff gate is an account power and this narrows
    // the *seat*, so a staff member driving a proxy stands down first and
    // departs as themselves — and it runs before that gate so the refusal names
    // the blocker a driver can act on.
    check_journey_switches(ctx)?;
    if ctx.switches.has("depart") {
        check_operator_restraint(ctx)?;
        crate::focus::seat_restriction(
            ctx.w,
            ctx.actor,
            crate::focus::ProxyAct::OperationDeparture,
        )
        .map_err(CmdError::msg)?;
        // The authority gate is inside `journey_depart`, where the carrier the
        // billet is *over* has been resolved. The proxy guard above stays in front
        // of it, so widening who may depart never widens what a proxy seat may do.
        journey_depart(ctx)
    } else if ctx.switches.has("divert") {
        check_operator_restraint(ctx)?;
        crate::focus::seat_restriction(
            ctx.w,
            ctx.actor,
            crate::focus::ProxyAct::OperationDeparture,
        )
        .map_err(CmdError::msg)?;
        require_admin(ctx)?;
        journey_divert(ctx)
    } else if ctx.switches.has("plan") {
        journey_plan(ctx)
    } else if ctx.switches.has("show") || !ctx.args.lhs().trim().is_empty() {
        journey_show(ctx)
    } else {
        journey_list(ctx)
    }
}

/// The dry run. 10b §3.6 drafts `/plan` as a durable step before `/depart`, but
/// RESOLUTION A's `JourneyState` has no `Planned` variant and inventing one
/// would put a second "is it moving?" answer beside `is_under_way`. So `/plan`
/// takes exactly `/depart`'s arguments, runs exactly its validation, prints the
/// legs with their IC boundaries, and **writes nothing** (recorded as a
/// deviation in §3.6 As built).
fn journey_plan(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let Ok(carrier) = match_object(ctx.w, ctx.actor, ctx.args.lhs()) else {
        info(ctx, JOURNEY_NONE);
        return Ok(());
    };
    if !may_read_journey(ctx, carrier) {
        info(ctx, JOURNEY_NONE);
        return Ok(());
    }
    if let Some(why) = journey_ineligible(ctx, carrier) {
        return Err(CmdError::msg(why));
    }
    let spec = rhs_required(ctx, "@journey/plan <carrier>=<route id> <place>[:secs] …")?;
    let origin = origin_anchor(ctx, carrier)?;
    let (route, destination) = build_route(ctx, origin, &spec)?;
    refuse_unreachable_destination(ctx, carrier, &destination)?;
    let now = ctx.w.world_ic_now();
    let probe = CarrierJourney::new(
        JourneyId(0),
        carrier,
        route,
        destination,
        now.clone(),
        now,
        0,
        JourneyState::Cruising,
        None,
    )
    .map_err(|e| CmdError::msg(e.to_string()))?;
    let lines = describe_journey(ctx, &probe, "Planned");
    for l in lines {
        info(ctx, l);
    }
    info(
        ctx,
        format!(
            "Nothing was written. @journey/depart #{}={spec} commits it.",
            carrier.0
        ),
    );
    Ok(())
}

/// **Who may put this hull under way** (E7r1 R6; 10b §15.1 item 10, cut 6 D5).
///
/// Staff, an owner or controller of the carrier, or an actor who holds a billet on
/// it — `crews`, which is cut 5's `holds_billet` rolled up over the unit's authored
/// stations, so "who may read this ship's journey" and "who may depart it" have one
/// answer and one implementation. Nothing here reads an org capability or a campaign
/// formation: `mush-sim`'s edges are `{core, economy, scenes, proto}` and a command
/// relation that needed `mush_org::authorize_in_world` would be a new edge, which
/// this pass does not add (§4.1's "no new crate and no new edge").
pub(crate) fn may_command_departure(ctx: &Ctx<'_>, carrier: ObjId) -> bool {
    if is_admin(ctx.w, ctx.actor) {
        return true;
    }
    // P2-MOD-84: non-staff may never command departure of themselves, any actor
    // (`Player`/`Npc`), or any non-carrier / non-participant object.
    if carrier == ctx.actor {
        return false;
    }
    if ctx
        .w
        .get(carrier)
        .is_none_or(|o| o.kind != ObjKind::Thing || o.flags.contains(Flags::GOING))
    {
        return false;
    }
    if mush_core::BehaviorId::new("sim.participant")
        .ok()
        .is_none_or(|participant| !ctx.w.has_behavior(carrier, &participant))
    {
        return false;
    }
    let s = st(ctx);
    if s.spaces.contains_key(&carrier) || s.domain_of_host(carrier).is_some() {
        return false;
    }
    perm::controls(ctx.w, ctx.actor, carrier) || drives(ctx, ctx.actor, carrier)
}

/// **The DRIVE gate** — a billet at a station whose granted channels contain the
/// movement channel (independent verify fold, C8; owner decision F7(a)).
///
/// [`crews`] stays the **read** gate, and this splits the write arm off it. R6 used
/// `crews` for both and its own comment presented the reuse as a virtue — *"the same
/// predicate the read gate uses, so 'who may read this ship's journey' and 'who may
/// depart it' have one answer"* — and that is the defect, not the virtue: `crews` is
/// *"holds a billet at **any** authored station"*, so a gunner holding
/// `channels:fire` and nothing else put the hull, and everyone aboard it, under way.
///
/// The discriminator was already recorded and simply unused: `@spatial/station <host>
/// =<station>,<role>[,channels:…]`, [`crate::data::StationSpec::channels`],
/// [`crate::data::StationAssignment::granted_channels`], and the shipped fixture's
/// own pilot holding `channels:movement`. The narrowed seat set is honoured, because
/// `granted_channels` is what is asked — a proxy seat narrowed to `fire` does not
/// drive a station that grants movement.
///
/// The refusal stays the shared [`denied()`], so no disclosure changes and a billeted
/// pilot still departs with no staff step.
pub(crate) fn drives(ctx: &Ctx<'_>, actor: ObjId, unit: ObjId) -> bool {
    let Some(movement) = ChannelId::new(MOVEMENT_CHANNEL) else {
        return false;
    };
    let s = st(ctx);
    let Some(stations) = s.stations.get(&unit) else {
        return false;
    };
    stations.stations.iter().any(|(id, spec)| {
        s.assignments
            .get(&unit)
            .and_then(|ha| ha.seats.get(id))
            .is_some_and(|seat| {
                seat.actor == actor && seat.granted_channels(spec).contains(&movement)
            })
    })
}

/// The channel a station must grant before its holder may put the hull under way.
/// One name, in one place, so the gate and the intent lane cannot drift: it is the
/// same word `crate::tick`'s `IntentKind::Eject` arm answers.
pub(crate) const MOVEMENT_CHANNEL: &str = "movement";

fn journey_depart(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    // ---- B4 (independent verify fold): not an existence oracle ----
    //
    // Before R6 this arm ran `require_admin` **before** `journey_depart`, so every
    // non-staff argument answered `Permission denied.` R6 moved the gate inside, and
    // `match_object` resolves a `#N` against the whole world with no visibility test —
    // so an existing object answered `Permission denied.` and a free dbref answered
    // `I don't see that here.`, which made `@journey/depart` a world-wide dbref
    // existence oracle for any unprivileged actor and falsified R6's own
    // byte-identical claim. The resolution failure now wears the same refusal the
    // authority failure does.
    let carrier = match_object(ctx.w, ctx.actor, ctx.args.lhs()).map_err(|_| denied())?;
    // ---- E7r1: R6 — the PERMITTING half of crew-driven `@journey/depart` ----
    // It runs **after** `cmd_journey`'s `seat_restriction` and **before** anything
    // is read or written, and its refusal is `require_admin`'s own `denied()`, so a
    // bystander cannot tell a carrier they may not depart from one that refused for
    // any other reason.
    if !may_command_departure(ctx, carrier) {
        return Err(denied());
    }
    if let Some(why) = journey_ineligible(ctx, carrier) {
        return Err(CmdError::msg(why));
    }
    let spec = rhs_required(ctx, "@journey/depart <carrier>=<route id> <place>[:secs] …")?;
    let origin = origin_anchor(ctx, carrier)?;
    let (route, destination) = build_route(ctx, origin, &spec)?;
    // Doc 18 cut IC9 (lead ruling L32): the composition's carrier hooks see the
    // RESOLVED route, for every actor, staff included — a game layer refuses a
    // route it flies only from a filed plan, and a hull it flies only that way.
    // Authority (`denied()`) and the non-staff place-list line (inside
    // `build_route`) still answer first.
    if let Some(hooks) = journey::carrier_hooks(ctx.w)
        && let Some(why) = hooks.refuse_manual_departure(ctx.w, carrier, &route)
    {
        return Err(CmdError::msg(why));
    }
    refuse_unreachable_destination(ctx, carrier, &destination)?;
    let now = ctx.w.world_ic_now();
    let legs = route.legs().len();
    let departure = depart(ctx, carrier, route, None, now.at)?;
    info(
        ctx,
        format!(
            "{} departs on journey #{}: {} leg(s), {} record(s) aboard, due at IC {}.",
            display_name(ctx.w, carrier),
            departure.journey,
            legs,
            departure.aboard,
            departure
                .arrival_at
                .map_or("(overflow — the journey will page)".to_string(), |d| d
                    .to_string()),
        ),
    );
    Ok(())
}

/// What [`depart`] put under way (doc 18 cut IC9).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Departure {
    /// The new journey's id.
    pub journey: JourneyId,
    /// How many placement records rode the carrier move (the root's subtree).
    pub aboard: usize,
    /// The absolute WorldIc arrival instant (`None` when it overflowed; the
    /// journey pages on its first tick).
    pub arrival_at: Option<i64>,
}

/// **Doc 18 cut IC9 (reviewer F2; §4.2 "A refused departure consumes nothing")
/// — why `carrier` could not depart on `route` now: the exact checks [`depart`]
/// runs first**, public so a caller can dry-run every refusal `depart` would give
/// before it spends anything.
///
/// In order: `journey_ineligible` (gone, kind, already under way, the seal, the
/// census, a held placement, quarantine); the carrier's origin anchor and its
/// equality with the route's origin endpoint ([`ROUTE_NOT_FROM_HERE`]); the
/// arrival placement at the route's destination endpoint (a domain that is not
/// `Active`, a vault backing, a non-host); and the reachability of that placement
/// (a carrier never comes to rest inside its own subtree or aboard another
/// carrier under way). `None` means `depart` will not refuse on any of them.
#[must_use]
pub fn depart_ineligible(ctx: &Ctx<'_>, carrier: ObjId, route: &RouteDef) -> Option<String> {
    depart_ineligible_inner(ctx, carrier, route, false)
}

/// Pre-exit dry run for a carrier whose live departure will first ask its
/// running IC field host to remove it from the field (doc 32 F-6 × P2-MOD-23).
///
/// Runs every check of [`depart_ineligible`] except the carrier root's own
/// IC-field [`crate::DeployedMark`] (`mark.field.is_some()`). An OOC arena
/// match mark on the carrier, an IC custody hold forbidding departure, or any
/// deployed descendant in the carrier's subtree still refuses. Actual departure
/// ([`depart`]) always enforces strict [`depart_ineligible`] after check-in.
#[must_use]
pub fn depart_ineligible_after_field_exit(
    ctx: &Ctx<'_>,
    carrier: ObjId,
    route: &RouteDef,
) -> Option<String> {
    depart_ineligible_inner(ctx, carrier, route, true)
}

fn depart_ineligible_inner(
    ctx: &Ctx<'_>,
    carrier: ObjId,
    route: &RouteDef,
    allow_root_field_mark: bool,
) -> Option<String> {
    if let Some(why) = journey_ineligible_inner(ctx, carrier, allow_root_field_mark) {
        return Some(why);
    }
    let (from, to) = route.endpoints();
    match origin_anchor(ctx, carrier) {
        Ok(origin) if origin == from => {}
        Ok(_) => return Some(ROUTE_NOT_FROM_HERE.to_owned()),
        Err(e) => return Some(e.to_string()),
    }
    let parent = match arrival_parent(ctx, to) {
        Ok(parent) => parent,
        Err(e) => return Some(e.to_string()),
    };
    refuse_unreachable_destination(ctx, carrier, &parent)
        .err()
        .map(|e| e.to_string())
}

/// **Doc 18 cut IC9 — put `carrier` under way on `route`**, dated from
/// `departed_at` and, when `leg_s` is given, flown on those frozen leg times
/// (§4.4, D-18-46; lead ruling L3: a planned launch passes its plan's
/// `depart_ic`, so `leg_due_at(k)` is the plan's `t1` exactly and neither a
/// restart nor the one-tick launch latency lengthens a passage).
///
/// The body `@journey/depart` ran after it resolved the route, extracted whole:
/// [`depart_ineligible`] first (its sentence is the refusal), the arrival
/// placement re-derived, a `departed_at` in the future refused, a fresh journey
/// id, the record in the book **before** the move (the projection reads it, D2),
/// the one checked carrier move with its rollback, the journey and allocator
/// documents, the links, the `Moved` world event and `" sets out."` to the room
/// it left. It never consults [`crate::CarrierHooks::refuse_manual_departure`]:
/// that hook guards only the manual arm, and a game layer's planned path calls
/// this directly. It performs no authority check either — the caller is either
/// `@journey/depart` (which checked) or a game layer's own tick acting on a
/// passage its rules already admitted.
///
/// # Errors
///
/// Every refusal as a [`CmdError`] sentence; on any refusal nothing is written.
pub fn depart(
    ctx: &mut Ctx<'_>,
    carrier: ObjId,
    route: RouteDef,
    leg_s: Option<Vec<u32>>,
    departed_at: i64,
) -> Result<Departure, CmdError> {
    if let Some(why) = depart_ineligible(ctx, carrier, &route) {
        return Err(CmdError::msg(why));
    }
    let destination = arrival_parent(ctx, route.endpoints().1)?;
    let now = ctx.w.world_ic_now();
    if departed_at > now.at {
        return Err(CmdError::msg("A journey cannot depart in the future."));
    }
    // Validate the record (and its leg times) BEFORE the allocator moves, so a
    // refused record spends no id.
    let probe = CarrierJourney::new(
        JourneyId(0),
        carrier,
        route.clone(),
        destination.clone(),
        mush_core::ClockStamp {
            clock: now.clock.clone(),
            at: departed_at,
        },
        now.clone(),
        0,
        JourneyState::Cruising,
        None,
    )
    .map_err(|e| CmdError::msg(e.to_string()))?;
    if let Some(times) = leg_s.clone() {
        probe
            .with_leg_times(times)
            .map_err(|e| CmdError::msg(e.to_string()))?;
    }
    let id = ctx
        .w
        .module_state_mut::<JourneyBook>()
        .and_then(JourneyBook::alloc_id)
        .ok_or_else(|| CmdError::msg("The journey id allocator is exhausted."))?;
    let record = CarrierJourney::new(
        id,
        carrier,
        route,
        destination,
        mush_core::ClockStamp {
            clock: now.clock.clone(),
            at: departed_at,
        },
        now,
        0,
        JourneyState::Cruising,
        None,
    )
    .map_err(|e| CmdError::msg(e.to_string()))?;
    let record = match leg_s {
        Some(times) => record
            .with_leg_times(times)
            .map_err(|e| CmdError::msg(e.to_string()))?,
        None => record,
    };
    let from = ctx.w.get(carrier).and_then(|o| o.location);
    let due = record.arrival_at();
    // **The record goes into the book BEFORE the move** (E7 cut 6 fold, D2).
    // `graph::project` answers `in_transit_room` for a root the book says is
    // under way, and the projection is computed inside the move's plan — so
    // without this the ship, its exposed mounts and the " sets out." narrative
    // all stayed in the room it departed from for the whole passage. A refused
    // move rolls the entry back, so a refusal still mutates nothing.
    //
    // The room itself is made here, the first time any carrier sets out
    // (`HoldingRooms`): a refused move after it leaves an empty room behind,
    // which the next departure uses.
    crate::boot::want_holding_rooms(ctx, true, false);
    if let Some(book) = ctx.w.module_state_mut::<JourneyBook>() {
        book.journeys.insert(carrier, record.clone());
    }
    // The ONE checked carrier move: the root leaves its live-domain direct
    // placement and its whole subtree rides with it. A refusal mutates nothing,
    // and the allocator bump above is only a RAM cursor until the record below
    // persists it.
    let moved = match move_carrier_subtree(ctx, carrier, None) {
        Ok(moved) => moved,
        Err(error) => {
            if let Some(book) = ctx.w.module_state_mut::<JourneyBook>() {
                book.journeys.remove(&carrier);
            }
            return Err(sim_err(error));
        }
    };
    journey::persist_journey(ctx.out, &record);
    let (next_id, cursor) = {
        let book = jb(ctx);
        (book.next_id, book.cursor)
    };
    journey::persist_journey_meta(ctx.out, next_id, cursor);
    // Bump then refresh: the crew keeps the helm while the ship is under way.
    journey::refresh_carrier_links(ctx, carrier);
    if let Some(from) = from {
        // The departure half of the arrival's `Moved` (E7 cut 6 fold, R9(3)):
        // `move_carrier_subtree` mutates the world directly and only the `Ctx`
        // dispatch layer emits, so before the fold a ship's arrival had no
        // matching departure anywhere. Cut 6 adds no `WorldEvent` variant —
        // this is the one the tree already has.
        if let Some(to) = ctx.w.get(carrier).and_then(|o| o.location)
            && to != from
        {
            ctx.emit_world_event(&mush_core::WorldEvent::Moved {
                who: carrier,
                from: Some(from),
                to,
            });
        }
        let text = mush_proto::RichText::new()
            .span(mush_core::output::name_span(ctx.w, carrier))
            .text(" sets out.");
        ctx.out.to_room_from(
            from,
            vec![carrier],
            carrier,
            mush_proto::OutputEvent::Narrative {
                kind: mush_proto::NarrativeKind::Emit,
                actor: None,
                text,
            },
        );
    }
    Ok(Departure {
        journey: id,
        aboard: moved.len(),
        arrival_at: due,
    })
}

fn journey_divert(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let carrier = match_object(ctx.w, ctx.actor, ctx.args.lhs())?;
    // **A stopped journey diverts** (E7 cut 6 fold, R7). `journey::fail` writes
    // an anomaly whose recommended command is exactly this one, and before the
    // fold the `is_under_way` filter refused it — the page named the only
    // command the same code path would not run. An `Arrived` journey is done
    // and still refuses: that is a fresh `@journey/depart`.
    let current = jb(ctx)
        .get(carrier)
        .filter(|j| *j.state() != JourneyState::Arrived)
        .cloned()
        .ok_or_else(|| CmdError::msg("That carrier is not under way."))?;
    let spec = rhs_required(ctx, "@journey/divert <carrier>=<route id> <place>[:secs] …")?;
    // A carrier under way is not placed anywhere, so the re-plan keeps the
    // original origin endpoint: it has not landed, it has only changed its mind.
    let origin = current.route().endpoints().0;
    let (route, destination) = build_route(ctx, origin, &spec)?;
    refuse_unreachable_destination(ctx, carrier, &destination)?;
    let to = route.id().clone();
    let now = ctx.w.world_ic_now();
    let record = CarrierJourney::new(
        current.id(),
        carrier,
        route,
        destination,
        now.clone(),
        now,
        0,
        JourneyState::Diverted { to: to.clone() },
        None,
    )
    .map_err(|e| CmdError::msg(e.to_string()))?;
    journey::persist_journey(ctx.out, &record);
    let legs = record.route().legs().len();
    if let Some(book) = ctx.w.module_state_mut::<JourneyBook>() {
        book.journeys.insert(carrier, record);
    }
    // A carrier held after a stopped journey (D1) is under way again, so the
    // hold is released and it projects into the in-transit room rather than
    // sitting in the recovery room beside the wrecks.
    if st(ctx).is_quarantined(carrier)
        && let Err(error) = crate::transition::set_carrier_root_quarantine(
            ctx,
            carrier,
            false,
            "under way on a carrier journey",
        )
    {
        return Err(sim_err(error));
    }
    journey::refresh_carrier_links(ctx, carrier);
    info(
        ctx,
        format!(
            "{} is diverted onto `{to}`: {legs} leg(s) from here.",
            display_name(ctx.w, carrier)
        ),
    );
    Ok(())
}

/// Render a journey state for a viewer. Deliberately not `{:?}`: the derived
/// form prints `Captured { by: ObjId(n) }`, i.e. the captor's raw object id, to
/// anyone who can read the journey at all (E7 cut 6 fold, deviation (f)'s
/// residual). Cut 9 owns capture and will decide what a viewer may perceive
/// about a captor; until then the arm names the state and nothing else.
fn render_state(state: &JourneyState) -> String {
    match state {
        JourneyState::Cruising => "Cruising".to_string(),
        JourneyState::Promoted { domain } => format!("Promoted (domain #{domain})"),
        JourneyState::Diverted { to } => format!("Diverted (`{to}`)"),
        JourneyState::Arrived => "Arrived".to_string(),
        JourneyState::Captured { .. } => "Captured".to_string(),
        JourneyState::Failed => "Failed".to_string(),
    }
}

fn describe_journey(ctx: &Ctx<'_>, j: &CarrierJourney, lead: &str) -> Vec<String> {
    let mut lines = vec![format!(
        "{lead} journey #{} for {} on route `{}` — {}, leg {}/{}.",
        j.id(),
        display_name(ctx.w, j.root()),
        j.route().id(),
        render_state(j.state()),
        j.cursor(),
        j.route().legs().len(),
    )];
    for (k, leg) in j.route().legs().iter().enumerate() {
        let due = j
            .leg_due_at(k)
            .map_or("(overflow)".to_string(), |d| d.to_string());
        let mark = if u32::try_from(k).unwrap_or(u32::MAX) < j.cursor() {
            "*"
        } else {
            " "
        };
        lines.push(format!(
            "  {mark} leg {} → {} ({}s, IC {due})",
            k + 1,
            display_name(ctx.w, leg.to()),
            // Doc 18 cut IC9: the seconds the leg is flown in — its frozen
            // time when the journey carries leg times, else `base_s`.
            j.leg_secs(k).unwrap_or_else(|| leg.base_s()),
        ));
    }
    lines.push(format!(
        "  destination: {}",
        describe_parent(ctx, j.destination())
    ));
    if let Some(anomaly) = j.anomaly() {
        lines.push(format!("  ANOMALY: {anomaly}"));
    }
    lines
}

/// A read. **Byte-identical** for a subject the viewer cannot see, a carrier
/// with no journey, and an object that never existed (rule 4): all three are
/// the one line below, so a probe learns nothing from the difference.
fn journey_show(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const NONE: &str = JOURNEY_NONE;
    let lhs = ctx.args.lhs().trim().to_string();
    let Ok(carrier) = match_object(ctx.w, ctx.actor, &lhs) else {
        info(ctx, NONE);
        return Ok(());
    };
    if !may_read_journey(ctx, carrier) {
        info(ctx, NONE);
        return Ok(());
    }
    let Some(journey) = jb(ctx).get(carrier).cloned() else {
        info(ctx, NONE);
        return Ok(());
    };
    for l in describe_journey(ctx, &journey, "Carrier") {
        info(ctx, l);
    }
    Ok(())
}

fn journey_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let staff = is_admin(ctx.w, ctx.actor);
    let roots: Vec<ObjId> = jb(ctx).journeys.keys().copied().collect();
    let visible: std::collections::BTreeSet<ObjId> = roots
        .into_iter()
        .filter(|root| staff || crews(ctx, ctx.actor, *root))
        .collect();
    let lines: Vec<String> = jb(ctx)
        .journeys
        .values()
        .filter(|j| visible.contains(&j.root()))
        .map(|j| {
            format!(
                "  #{} {} on `{}` — {}, leg {}/{}",
                j.id(),
                display_name(ctx.w, j.root()),
                j.route().id(),
                render_state(j.state()),
                j.cursor(),
                j.route().legs().len()
            )
        })
        .collect();
    if lines.is_empty() {
        info(ctx, "No carrier journeys.");
    } else {
        info(ctx, "Carrier journeys:");
        for l in lines {
            info(ctx, l);
        }
    }
    Ok(())
}

// ----------------------------------------------------------------------
// ---- E7c6: B5 — @domain/promote|demote|summary ----
// ----------------------------------------------------------------------

fn ab<'a>(ctx: &'a Ctx<'_>) -> &'a ActivationBook {
    ctx.w
        .module_state::<ActivationBook>()
        .expect("activation book slot installed at registration")
}

/// A lenient domain resolver for the READS, so a nonexistent domain and one the
/// viewer has never observed answer identically (rule 4).
fn resolve_domain_opt(ctx: &Ctx<'_>, s: &str) -> Option<DomainId> {
    let s = s.trim();
    // 16b cut S.2: `resolve_domain`'s exclusion, on the arm that answers `None`
    // rather than a sentence.
    let hidden =
        |id: DomainId| crate::deployed::excluded(ctx.w, crate::deployed::Shown::Domain(id));
    if let Ok(n) = s.parse::<u64>() {
        return st(ctx)
            .domains
            .contains_key(&DomainId(n))
            .then_some(DomainId(n))
            .filter(|id| !hidden(*id));
    }
    let host = match_object(ctx.w, ctx.actor, s).ok()?;
    st(ctx)
        .domain_of_host(host)
        .map(|d| d.id)
        .filter(|id| !hidden(*id))
}

/// How many objects the domain currently holds — the one observable count cut 6
/// can put in a request or a summary.
fn domain_units(ctx: &Ctx<'_>, id: DomainId) -> u32 {
    // E7r1 R2: one implementation, in `domain.rs`, so the journey tick's request
    // and a staffer's request count the same thing.
    domain::units_in(ctx, id)
}

fn domain_promote(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    let token = ctx.args.rhs().map(str::trim).filter(|s| !s.is_empty());
    let trigger = match token {
        None => PromotionTrigger::PlayerPresent,
        Some(t) => PromotionTrigger::parse(t).ok_or_else(|| {
            CmdError::msg(
                "Unknown trigger. One of: player, contact, interception, operation.".to_string(),
            )
        })?,
    };
    // ---- E7r1: R2 — through the ONE request seam ----
    // Every step this used to perform inline — the `Active` gate, the
    // already-promoted short-circuit, the queue decision, the record, the persist,
    // the insert and the queue drain — is now `domain::raise`, which the journey
    // tick's leg boundary calls as well. A second copy of those steps would be a
    // second seam: two places deciding what "already promoted" means. The command
    // owns only what a command owns — the argument, the trigger word, and what a
    // staffer is told.
    let units = domain::units_in(ctx, id);
    let at = ctx.w.world_ic_now();
    let raised = domain::raise(ctx, id, trigger, at).map_err(|e| CmdError::msg(e.to_string()))?;
    match raised.outcome {
        domain::RaiseOutcome::NotActive => {
            return Err(CmdError::msg(format!(
                "Domain #{id} is not active; only an active domain promotes."
            )));
        }
        domain::RaiseOutcome::AlreadyPromoted => {
            info(
                ctx,
                format!("Domain #{id} is already promoted; the standing request is unchanged."),
            );
            return Ok(());
        }
        domain::RaiseOutcome::Queued => info(
            ctx,
            format!(
                "Domain #{id} is QUEUED behind the {MAX_ACTIVE_DOMAINS} active-domain limit \
                 (trigger `{}`); it re-evaluates when a slot frees.",
                trigger.token()
            ),
        ),
        domain::RaiseOutcome::Requested => info(
            ctx,
            format!(
                "Domain #{id} requested promotion (trigger `{}`, {units} local). The \
                 activation is a REQUEST: cut 8's authority applies it and adds the pulse; \
                 nothing about the clock registry changed.",
                trigger.token()
            ),
        ),
    }
    for other in raised.dequeued.into_iter().filter(|d| *d != id) {
        info(ctx, format!("Domain #{other} came off the queue."));
    }
    Ok(())
}

fn domain_demote(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    let request = ab(ctx)
        .activations
        .get(&id)
        .filter(|a| !a.is_queued())
        .cloned()
        .ok_or_else(|| CmdError::msg(format!("Domain #{id} is not promoted.")))?;
    // The quiet boundary. Cut 6 owns no contacts, orders or damage — those
    // arrive with cuts 7-9 — but it DOES own the one pending thing that must
    // not be demoted out from under: a carrier still under way whose journey
    // ends in this domain.
    let inbound: Vec<ObjId> = jb(ctx)
        .journeys
        .values()
        .filter(|j| {
            j.state().is_under_way()
                && matches!(j.destination(), SpatialParent::Direct { domain, .. } if *domain == id)
        })
        .map(CarrierJourney::root)
        .collect();
    if let Some(first) = inbound.first() {
        return Err(CmdError::msg(format!(
            "Domain #{id} still has {} carrier(s) inbound (e.g. {}); it demotes only after a \
             quiet boundary ({QUIET_BOUNDARY}s with nothing pending).",
            inbound.len(),
            display_name(ctx.w, *first)
        )));
    }
    let to = ctx.w.world_ic_now();
    let units = domain_units(ctx, id);
    // **A world-IC rate change must not wedge a promoted domain** (E7 cut 6
    // fold, R4). The IC axis is CONTINUOUS across a generation
    // (`WorldTimeline::next_rate_epoch` sets `ic_anchor = current.ic_at(..)`),
    // so the window's two ends are directly comparable and only the generation
    // LABEL differs. Before the fold `DomainSummary::new`'s `ClockMismatch` arm
    // refused every demotion taken after any rate change — forever, across every
    // reboot, with the page recommending a generation that never comes back —
    // and the wedged domains accumulated against `MAX_ACTIVE_DOMAINS`.
    //
    // So the opening stamp is normalised onto the closing generation at this
    // ONE construction site: the elapsed IC window stays exact to the second,
    // and the record documents a cross-generation window rather than refusing
    // to exist. (`min` keeps `WindowBackwards` unreachable; a backwards window
    // would mean the IC axis itself ran backwards.)
    let opened_generation = match request.at().clock {
        ClockRef::WorldIc { generation } => Some(generation),
        _ => None,
    };
    let from = ClockStamp {
        clock: to.clock.clone(),
        at: request.at().at.min(to.at),
    };
    if from.clock != request.at().clock {
        tracing::info!(
            domain = %id,
            opened_generation = ?opened_generation,
            "sim: a domain summary window spans a world-IC rate generation; the opening stamp \
             is normalized onto the closing generation (the IC axis is continuous)"
        );
    }
    // The summary is written BEFORE the cadence changes, and a summary that
    // will not construct leaves the domain PROMOTED and pages — never
    // demoted-without-summary.
    let summary = match DomainSummary::new(id, from, to, 0, units) {
        Ok(summary) => summary,
        Err(error) => {
            tracing::error!(
                domain = %id,
                %error,
                "sim: a domain summary would not construct; the domain STAYS PROMOTED. \
                 Recommended: @domain/status to read its window, then @domain/demote again"
            );
            return Err(CmdError::msg(format!(
                "Domain #{id} could not write its summary ({error}); it stays promoted and staff \
                 have been paged."
            )));
        }
    };
    if !domain::persist_summary(ctx.out, &summary) {
        return Err(CmdError::msg(format!(
            "Domain #{id} could not write its summary; it stays promoted and staff have been \
             paged."
        )));
    }
    domain::persist_activation_del(ctx.out, id);
    let elapsed = summary.elapsed();
    if let Some(book) = ctx.w.module_state_mut::<ActivationBook>() {
        book.summaries.insert(id, summary);
        book.activations.remove(&id);
    }
    let promoted = domain::flush_dequeued(ctx);
    info(
        ctx,
        format!(
            "Domain #{id} demoted; its summary is written first ({elapsed}s of IC window, \
             {units} local). Demotion changes cadence, never state."
        ),
    );
    for other in promoted {
        info(ctx, format!("Domain #{other} came off the queue."));
    }
    Ok(())
}

/// A read. **Byte-identical** for a domain nobody has observed and one that
/// never existed (rule 4).
fn domain_summary(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const NONE: &str = "No summary for that domain.";
    let lines = match resolve_domain_opt(ctx, ctx.args.lhs())
        .and_then(|id| ab(ctx).summaries.get(&id).cloned())
    {
        None => vec![NONE.to_string()],
        Some(s) => vec![
            format!(
                "Domain #{} — tactical window IC {} → {} ({}s).",
                s.domain(),
                s.from().at,
                s.to().at,
                s.elapsed()
            ),
            format!(
                "  {} contact(s), {} local at close.",
                s.contacts(),
                s.units()
            ),
        ],
    };
    for l in lines {
        info(ctx, l);
    }
    Ok(())
}

// ----------------------------------------------------------------------
// ---- E7c8: B6 — @domain/tick|replay (switches on cut 6's baseline @domain) ----
// ----------------------------------------------------------------------

/// `@domain/tick <id|host>` (staff) — single-step the applying authority.
///
/// It runs exactly the maintenance pass the `sim.domain_pulse` Coarse tick runs
/// — applying a live `DomainActivation` request, arming the durable cursor, or
/// standing a no-longer-eligible domain down — for **one** domain, and reports
/// what it decided. It writes one `sim` domain document and, at most once,
/// submits this module's own `domain_pulse_arm` action; it **never touches the
/// composition-frozen `ClockProviderRegistry`**.
///
/// `@domain/tick` on a `Passive` domain with no live activation request
/// **refuses**: promotion is `@domain/promote`'s, and this is its apply half.
fn domain_tick(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let id = resolve_domain(ctx, ctx.args.lhs())?;
    let pulsing = st(ctx)
        .domains
        .get(&id)
        .is_some_and(|record| record.clock.is_pulsing());
    if !pulsing && !ab(ctx).is_promoted(id) {
        return Err(CmdError::msg(format!(
            "Domain #{id} is passive and has no live activation request; @domain/promote it first."
        )));
    }
    let plan = crate::tick::run_maintenance(ctx, Some(id));
    for refusal in &plan.refused {
        info(ctx, refusal.clone());
    }
    if plan.applied.contains(&id) {
        info(
            ctx,
            format!(
                "Domain #{id} now pulses; its durable tick cursor is being armed. The clock \
                 provider registry is unchanged — it was frozen at composition."
            ),
        );
    } else if plan.armed.contains(&id) {
        info(
            ctx,
            format!(
                "Domain #{id} already pulses; its tick cursor is armed (a duplicate arm is a HIT)."
            ),
        );
    } else if plan.stood_down.contains(&id) {
        info(
            ctx,
            format!(
                "Domain #{id} is no longer eligible and was stood down to Passive; its state is untouched."
            ),
        );
    } else if plan.refused.is_empty() {
        info(ctx, format!("Domain #{id}: nothing to do this pass."));
    }
    Ok(())
}

/// `@domain/replay <id|host>=<from>-<to>` (staff) — read back the retained
/// deterministic commits.
///
/// A **read**: it prints each retained tick's state hash, accepted count and
/// recorded draw count out of the `domain_tick_commits` family, which is how a
/// person checks that a replay reproduced the stored hash. It resolves nothing
/// and writes nothing.
fn domain_replay(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const NONE: &str = "No retained ticks in that range.";
    let Some(id) = resolve_domain_opt(ctx, ctx.args.lhs()) else {
        info(ctx, NONE);
        return Ok(());
    };
    let (from, to) = parse_tick_range(ctx.args.rhs().unwrap_or_default()).ok_or_else(|| {
        CmdError::msg("Usage: @domain/replay <id|host>=<from>-<to> (tick numbers).")
    })?;
    let Some(handles) = ctx.w.module_state::<crate::tick::TickHandles>().cloned() else {
        info(ctx, NONE);
        return Ok(());
    };
    // The commit key carries the clock generation since the E7c8 fold (D5(a)),
    // so the replay reads the domain's CURRENT generation — a re-promoted
    // domain's tick 5 is a different record from the previous generation's.
    let generation = st(ctx)
        .domains
        .get(&id)
        .and_then(|record| record.clock.generation())
        .unwrap_or(0);
    let mut lines = Vec::new();
    let mut refusals = 0_usize;
    // Bounded on records **visited** (D-LBK-5): the retention ring is
    // `MAX_RETAINED_TICK_COMMITS`, so the walk can never exceed it.
    for step in 0..crate::tick::MAX_RETAINED_TICK_COMMITS {
        let Some(want) = from.checked_add(step as i64) else {
            break;
        };
        if want > to {
            break;
        }
        let key = crate::tick::TickCommitKey {
            domain: id,
            generation,
            tick: want,
        };
        if let Ok(Some(commit)) = ctx.action_state(&handles.commits, &key) {
            let refused = commit
                .deltas()
                .iter()
                .filter(|delta| matches!(delta.outcome, crate::tick::DeltaOutcome::Refused { .. }))
                .count();
            refusals = refusals.saturating_add(refused);
            lines.push(format!(
                "  tick {:>6}  state {}  {} accepted, {} delta(s) ({} refused), {} draw(s), {} \
                 fact(s)",
                commit.tick(),
                commit.state_hash().to_hex(),
                commit.accepted().len(),
                commit.deltas().len(),
                refused,
                commit.draws().len(),
                commit.facts().len()
            ));
        }
    }
    if refusals > 0 {
        // **T12/A4:** a refusal is surfaced to the operator, not buried in the
        // record. A boundary-fact budget exhaustion reads here as a refusal
        // with its count rather than as a silent truncation.
        lines.push(format!(
            "  {refusals} intent(s) in that range were REFUSED with a recorded reason; they were \
             never accepted."
        ));
    }
    if lines.is_empty() {
        info(ctx, NONE);
        return Ok(());
    }
    info(ctx, format!("Domain #{id} — retained ticks {from}..={to}:"));
    for line in lines {
        info(ctx, line);
    }
    Ok(())
}

fn parse_tick_range(raw: &str) -> Option<(i64, i64)> {
    let raw = raw.trim();
    let (from, to) = raw.split_once('-')?;
    let from: i64 = from.trim().parse().ok()?;
    let to: i64 = to.trim().parse().ok()?;
    (from <= to).then_some((from, to))
}

/// Register `@domain`, `@spatial`, `@journey` and cut 5's focus surface.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    // **E7 cut 8 independent verify fold B1.** `@domain` is one `CommandSpec`,
    // so it takes the CEILING class of its switches — and `/tick` reaches an
    // `ActionTxn`: `cmd_domain` → `domain_tick` → `tick::run_maintenance` →
    // `ctx.submit_authoritative(domain_pulse_arm, ..)`. Cut 8's own acceptance
    // test proved it by calling `ok("@domain/tick")` and then draining the
    // submission the command had just queued, while `modules.rs` pinned it
    // `LegacyPostImage` with the note "the durable cursor is armed by the
    // `sim.domain_pulse` Coarse tick, **never by the command**". That is the
    // identical misdeclaration the tripwire caught for `@station` at cut 5 and
    // `@prop` at cut 7. The following `@spatial` registration shares this ceiling;
    // `LegacyPostImage` is restored before the later registrations.
    reg.classify_commands(CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: "@domain".into(),
            shape: ArgShape::EqPair,
            switches: [
                "create", "status", "pause", "resume", "retire", "present", "promote", "demote",
                "summary", "tick", "replay",
            ]
            .iter()
            .copied()
            .map(SmolStr::new)
            .collect(),
            help: "@domain  --  (staff) Simulation domains. No switch: list.\n\
                   @domain/create <host>=<driver>[,<presentation room>]   (drivers: sim.passive, or a registered one such as tactics.ground)\n\
                   @domain/status <id|host>   @domain/pause|/resume <id|host>\n\
                   @domain/retire <id|host>   (must be unreferenced; then @behavior/remove sim.domain)\n\
                   @domain/present <id|host>=<room>   (re-point the presentation room)\n\
                   @domain/promote <id|host>[=<trigger>]   Request tactical cadence (trigger: \
                   player|contact|interception|operation). Writes a REQUEST; the pulse itself is \
                   a later cut's, and the clock registry is never touched.\n\
                   @domain/demote <id|host>   Write the durable summary, then stand down.\n\
                   @domain/summary <id|host>   Read the last tactical window.\n\
                   @domain/tick <id|host>   Single-step the applying authority: apply a live \
                   activation request, arm the durable tick cursor, or stand a no-longer-eligible \
                   domain down. Never touches the frozen clock provider registry.\n\
                   @domain/replay <id|host>=<from>-<to>   Read back the retained deterministic \
                   tick commits and their state hashes."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_domain),
    )?;
    // `@spatial/space` is an authoritative ingress even though other switches
    // retain their existing read-only or legacy post-image implementations.
    // One CommandSpec publishes the highest authority any switch may use.
    reg.command(
        CommandSpec {
            name: "@spatial".into(),
            shape: ArgShape::EqPair,
            switches: [
                "place", "domain", "interior", "attached", "unplace", "keep", "space", "unspace", "slot",
                "mount", "unmount", "station", "unstation", "assign", "unassign", "authority", "egress",
                "detach", "quarantine", "recover", "validate", "tree", "log",
            ]
            .iter()
            .copied()
            .map(SmolStr::new)
            .collect(),
            help: "@spatial <obj>  --  (staff) Placement graph. Shows an object's placement.\n\
                   @spatial/tree <obj>\n\
                   @spatial/place/domain <obj>=<domain>[,{\"x_cm\":<n>,\"y_cm\":<n>[,\"z_cm\":<n>,\"heading_mdeg\":<n>]}]\n\
                   @spatial/place/interior <obj>=<space>[,<slot>]\n\
                   @spatial/place/attached <obj>=<host>,<mount>[,{json}]\n\
                   @spatial/unplace[/keep] <obj>[=<reason>]\n\
                   @spatial/space <room>=fixed:<domain>|moving:<host>|unanchored   @spatial/unspace <room>\n\
                   @spatial/slot <space>=<slot>[,<max>]   @spatial/mount <host>=<mount>[,<max>][,exposed]   @spatial/unmount <host>=<mount>\n\
                   @spatial/station <host>=<station>,<role>[,space:<room>]   @spatial/unstation <host>=<station>\n\
                   @spatial/assign <host>=<station>,<actor>   @spatial/unassign <host>=<station>\n\
                   @spatial/egress <unit>[=<egress>]   @spatial/detach <child>   (embark/attach/transfer = @spatial/place/*)\n\
                   @spatial/quarantine   @spatial/recover <obj>   @spatial/validate   @spatial/log"
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_spatial),
    )?;
    reg.classify_commands(CommandCompatibility::LegacyPostImage);
    reg.command(
        CommandSpec {
            name: "egress".into(),
            aliases: vec!["disembark".into()],
            shape: ArgShape::Raw,
            help:
                "egress  --  Leave the interior space you are placed inside, onto the surrounding \
                   simulation domain (a mech egressing a dropship bay, a trooper leaving an APC)."
                    .into(),
            ..CommandSpec::default()
        },
        Arc::new(egress_cmd),
    )?;
    // E7c6 (B6): `@journey` is one `CommandSpec`, so it is ONE registration and
    // takes the CEILING class of its switches. `/show` is read-only and `/plan`
    // is a dry run that writes nothing, but `/depart` and `/divert` write the
    // exempt `sim.journey` record (`cjourney:<root>`) — a bounded whole-document
    // post-image with a strict `TryFrom` wire and a deterministic key — so the
    // command publishes `LegacyPostImage`. It takes no part in authority or
    // prepared mechanics: the placement it moves is the pre-existing synchronous
    // `SpatialState` lane through the one checked `move_carrier_subtree`, and
    // the typed placement family is E7k's (08h Q5). K8.5 requires the class
    // before the registration; `LegacyPostImage` is restored afterwards so any
    // later mush-sim registration keeps the module default.
    reg.classify_commands(CommandCompatibility::LegacyPostImage);
    reg.command(
        CommandSpec {
            name: "@journey".into(),
            shape: ArgShape::EqPair,
            switches: ["plan", "depart", "show", "divert"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: "@journey  --  Carrier journeys: a ship and everything aboard it move \
                   together along a route. No switch, no argument: list. Staff may use every \
                   switch; a carrier's crew may /plan and /show it; its owner or controller, or \
                   a crew member at a station that drives it, may /depart it; /divert is staff \
                   only. A lane route and a Co-op hull are flown only by +ship/undock or the \
                   sailing plan; this refuses them.\n\
                   @journey/plan <carrier>=<route id> <place>[:secs] …    Dry run — validates \
                   and prints the legs, writes nothing.\n\
                   @journey/depart <carrier>=<route id> <place>[:secs] …  Set out. The carrier \
                   leaves its domain placement; its interiors, occupants, mounts and crew ride \
                   with it and its crew keep the helm.\n\
                   @journey/divert <carrier>=<route id> <place>[:secs] …  Re-plan a carrier that \
                   is under way.\n\
                   @journey/show <carrier>                                Show one journey."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_journey),
    )?;

    // E7c5 (B8): focus / billets / identity. K8.5 requires a classification
    // before each `reg.command`; every command stores the class captured at its
    // own registration. `+stations` and `@identity/audit` are ReadOnly; `+focus`
    // is LegacyPostImage (it persists only `cgen`). `LegacyPostImage` is restored
    // afterwards so any later mush-sim registration keeps the module default.
    reg.classify_commands(CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: "+stations".into(),
            shape: ArgShape::Raw,
            help: "+stations  --  Your control billets, with reach and which one you drive.".into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_stations),
    )?;
    reg.command(
        CommandSpec {
            name: "@identity".into(),
            shape: ArgShape::EqPair,
            switches: ["audit"].iter().copied().map(SmolStr::new).collect(),
            help: "@identity/audit <a>=<b>  --  (staff) Do two characters share one account? \
                   Answers same/different and never an identity."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_identity),
    )?;
    reg.classify_commands(CommandCompatibility::LegacyPostImage);
    reg.command(
        CommandSpec {
            name: "+focus".into(),
            shape: ArgShape::Raw,
            switches: ["release"].iter().copied().map(SmolStr::new).collect(),
            help: "+focus <unit>/<station>  --  Take foreground control of one of your billets \
                   (atomically releasing your previous focus).\n\
                   +focus/release  --  Give up foreground control.   +focus (no arg): show it."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_focus),
    )?;
    // E7c5 (B5/B6/B8): `@station` is one CommandSpec, so it takes the CEILING
    // class of its switches — `/handoff` and `/cancel` ride cut 2's authoritative
    // ingress, so the command publishes `Authoritative` (as `@inv`/`@wo` do).
    // `/show` is read-only and `/fallback` writes the exempt `sim.station_fallback`
    // record; both live under the one authoritative lane. `LegacyPostImage` is
    // restored afterwards so any later mush-sim registration keeps the default.
    reg.classify_commands(CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: "@station".into(),
            shape: ArgShape::EqPair,
            switches: ["handoff", "release", "cancel", "show", "fallback"]
                .iter()
                .copied()
                .map(SmolStr::new)
                .collect(),
            help: "@station  --  Station control leases (K6).\n\
                   @station/handoff <unit>/<station>   Take the control lease for the station \
                   you are driving (the first request establishes a vacant lease).\n\
                   @station/release <unit>/<station>   Give up your own lease at its safe boundary.\n\
                   @station/cancel <unit>/<station>    Withdraw your still-pending handoff.\n\
                   @station/show [<unit>/<station>]    Show the station you are driving.\n\
                   @station/fallback <unit>/<station>=<who>   (staff) Declare its fallback \
                   controller."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(crate::station::cmd_station),
    )?;
    reg.classify_commands(CommandCompatibility::LegacyPostImage);
    Ok(())
}
