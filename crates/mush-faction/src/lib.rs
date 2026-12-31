//! # mush-faction
//!
//! The faction **registry** (design: `docs/design/scenes-factions-knowledge.md` §3,
//! registry half): first-class organizations for every game line — WoD sects
//! and coteries, Shadowrun crews/corps/gangs, TacSim houses and merc
//! units — as engine data, not roster decoration.
//!
//! What the registry holds:
//!
//! - **Factions** with typed resource pools, NPC principals, and an opaque
//!   `ruleset_ext` document for ruleset-flavored mechanics.
//! - **Structural edges** (`ChapterOf` / `SubordinateTo` / `ContractedTo` /
//!   `FrontFor`) — a typed DAG per kind, never tiers, never auto-transitive.
//! - **Membership as ground truth** with a per-record [`Visibility`] policy:
//!   the engine's registry drives *authorization* (intel clearance, channel
//!   eligibility); every display surface projects it (a covert membership is
//!   invisible; a hidden faction indistinguishable from a missing one).
//! - **Territory**: abstract [`Region`]s (zones, or nothing — non-spatial
//!   influence regions) with per-kind [`ControlRecord`]s (de jure / de facto
//!   / covert / economic). Registry phase: staff-set; the faction
//!   *simulation* (fronts/clocks) later moves changes behind typed causes.
//! - **A backing [`OrgId`](mush_org::OrgId)** (E3d): a faction is a registry
//!   entry, never a principal, so anything it *owns* is owned by an organization
//!   it names ([`Faction::org`], bound by staff through `@faction/org`, resolved
//!   live by [`backing_org`]). The same cut makes the rating/money boundary
//!   explicit: `@faction/migrate` moves one `resources` key into a real journaled
//!   account, once, and records it in [`Faction::migrated`] so `@faction/resource`
//!   can never touch it again.
//! - **[`Principal`]** — the generalized M12 intel principal (`Character` or
//!   `Faction`), consumed by `mush-npc`'s informant loop: a faction's intel
//!   pool is a clearance-gated shared store, read via `+intel` by members
//!   whose level passes the faction's `intel_level`.
//!
//! ## How it hangs off the module API
//!
//! - **State** lives in one [`FactionState`] module state slot; every
//!   mutation mirrors to `mod:faction:*` module ops (docs per faction /
//!   membership / region, one control doc per region, a `meta` doc for the
//!   id allocators) — write-through with command atomicity.
//! - **Boot**: [`GameModule::on_world_loaded`] rebuilds the whole state from
//!   kv docs. Faction and region docs are containers: a corrupt one FAILS
//!   the boot (proceeding would orphan-purge live data). Membership and
//!   control docs are leaves: a corrupt one is skipped loudly.
//! - **Cleanup**: an `ObjDestroyed` observer drops a destroyed character's
//!   memberships, removes it from principal lists, and prunes region zone
//!   references.
//! - **Channels**: a faction may bind a comsys channel; **Public** members
//!   are auto-joined through `mush_comsys::api` (the owning module's public
//!   API — never by touching comsys state directly). No quieter visibility
//!   is ever auto-joined — a comsys roster is world-readable via
//!   `@channel/who` under the default open see lock, so it must not carry
//!   what the registry hides — and the module never removes a channel
//!   membership it did not create. Binding warns when the channel's see/join
//!   locks are wide open.

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(
    clippy::unwrap_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

mod commands;
mod control;
mod data;
mod econ;
mod lifecycle;
mod reputation;
mod sim;
mod sim_commands;
mod stance;
mod stance_commands;
mod standing;

use std::collections::BTreeMap;

use mush_core::module::{
    GameModule, ModError, ModuleBootData, ModuleCtx, Registrar, WorldEvent, WorldEventKind,
};
use mush_core::{Ctx, Flags, ObjId};
use smol_str::SmolStr;

pub use commands::{Dossier, Footprint, KnownMember, dossier, is_admin, region_footprint};
pub use control::{
    ControlChange, ControlWrite, contest_control, ensure_faction, ensure_region, write_control,
};
pub use data::{
    ControlKind, ControlRecord, EdgeKind, Faction, FactionEdge, FactionId, FactionMembership,
    FactionState, MAX_NAME_LEN, META_KEY, NS, Principal, Region, RegionId, ResourceChange, Stance,
    StanceRow, StanceSide, Visibility, control_key, fac_key, member_key, region_key, stance_key,
};
pub use econ::{LinkError, backing_org};
pub use lifecycle::{ClockAdvance, MAX_CAUSE_LEN, advance_clock_by_cause, reopen_front, set_clock};
pub use reputation::{
    AttackIncident, MAX_GRANTS_PER_SUBJECT, MAX_STANDING_HISTORY, PUBLIC_ATTACK_PENALTY,
    StandingChange, StandingEffect, StandingReceipt, StandingView, VoidWindow,
    ensure_organization_faction, open_factions, public_standing, publish_attack_incident,
    record_standing, record_voidable_standing, report_attack_incident, standing_causes,
    standing_history, standing_receipt, void_standing, voidable_causes,
};
pub use sim::{Clock, ClockId, Front, FrontId, MAX_CLOCK_CAUSES, SimState};
pub use stance_commands::{side_listed, side_name};
pub use standing::FactionStandingProvider;

use data::{persist_control, persist_del, persist_faction, persist_region};

/// The faction registry game module. Hand one to `Engine::with_modules`.
pub struct FactionModule;

impl FactionModule {
    /// A fresh module instance.
    #[must_use]
    pub fn new() -> FactionModule {
        FactionModule
    }
}

impl Default for FactionModule {
    fn default() -> Self {
        FactionModule::new()
    }
}

impl GameModule for FactionModule {
    fn name(&self) -> &'static str {
        "faction"
    }

    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
        reg.state(FactionState::default());
        reg.state(sim::SimState::default());
        reg.state(reputation::StandingStore::default());
        reg.subscribe(
            WorldEventKind::ObjDestroyed,
            std::sync::Arc::new(on_obj_destroyed),
        );
        // Consequence-driven simulation: a canon event advances matching
        // faction clocks (the scene-outcome → clock loop).
        reg.subscribe(
            WorldEventKind::CanonRecorded,
            std::sync::Arc::new(on_canon_recorded),
        );
        commands::register(reg)?;
        sim_commands::register(reg)?;
        Ok(())
    }

    fn on_world_loaded(
        &mut self,
        ctx: &mut ModuleCtx<'_>,
        data: ModuleBootData,
    ) -> Result<(), ModError> {
        // Split the simulation docs (fronts/clocks) from the registry docs so
        // each boot loader sees only its own keys.
        let (standing_kv, registry_kv): (Vec<_>, Vec<_>) = data
            .kv
            .into_iter()
            .partition(|(k, _)| reputation::is_key(k));
        let (sim_kv, fac_kv): (Vec<_>, Vec<_>) =
            registry_kv.into_iter().partition(|(k, _)| is_sim_key(k));
        load_boot(
            ctx,
            ModuleBootData {
                kv: fac_kv,
                streams: data.streams,
                ..Default::default()
            },
        )?;
        // The server loads `OrgModule` before this module (post-E3 owner decision),
        // so every `Faction.org` backing link can be checked against loaded org
        // state here. Findings are reported, never repaired: `backing_org` stays
        // the at-use enforcement and fails closed on a MISSING or CONFLICT link.
        econ::validate_links_at_boot(ctx.w);
        sim::load_boot(ctx, sim_kv)?;
        reputation::load(ctx, standing_kv)
    }
}

/// Whether a namespace key belongs to the simulation (fronts/clocks), not the
/// registry.
fn is_sim_key(key: &str) -> bool {
    key == sim::SIM_META_KEY || key.starts_with("front:") || key.starts_with("clock:")
}

// ----------------------------------------------------------------------
// Simulation: consequence-driven clock advancement
// ----------------------------------------------------------------------

use mush_canon::CanonScope;

/// The canon kind a completed clock records. **Reserved**: a clock may not
/// watch this kind (`@clock/set on:` rejects it), which is what actually bounds
/// the canon→clock→canon chain to a single non-advancing follow-up — the
/// per-clock `completed` flag then guarantees termination overall.
pub(crate) const CONSEQUENCE_KIND: &str = "front.progress";

/// Map a registry [`Visibility`] to a canon [`CanonScope`] for consequence
/// events: members-or-officers-known becomes Restricted; covert becomes Secret.
fn scope_for(vis: Visibility) -> CanonScope {
    match vis {
        Visibility::Public => CanonScope::Public,
        Visibility::MembersKnow | Visibility::OfficersKnow => CanonScope::Restricted,
        Visibility::Covert => CanonScope::Secret,
    }
}

/// `CanonRecorded` observer: advance every non-completed clock that watches this
/// canon `kind` **and** whose faction has a member among the event's entities
/// (the relevance gate — a Camarilla clock advances on a scene its members were
/// in, not on every scene anywhere). A world kind ([`WORLD_KINDS`], doc 17h cut M8d D7)
/// skips the gate: its line names nobody, and its board counts every one.
///
/// Termination: this runs synchronously inside `emit_world_event`, and a
/// completing clock records a fresh `CanonRecorded` that re-enters here. Two
/// facts bound it. (1) Depth: the consequence uses [`CONSEQUENCE_KIND`], which
/// `@clock/set on:` refuses, so no clock can watch it — the re-entry finds zero
/// watchers and returns, capping the stack at one nested call regardless of how
/// many clocks fire. (2) Overall: `clocks_watching` filters out completed
/// clocks and `Clock::advance` early-returns once completed, so each clock fires
/// at most once even if staff deliberately chain clocks by some other kind.
fn on_canon_recorded(ctx: &mut Ctx<'_>, ev: &WorldEvent) {
    let WorldEvent::CanonRecorded { kind, entities, .. } = ev else {
        return;
    };
    // R7's owner API advances these once alongside its durable cause receipt.
    if kind == "relay.node_destroyed" {
        return;
    }
    let to_advance: Vec<ClockId> = {
        let (Some(sim), Some(fac)) = (
            ctx.w.module_state::<SimState>(),
            ctx.w.module_state::<FactionState>(),
        ) else {
            return;
        };
        sim.clocks_watching(kind)
            .into_iter()
            .filter(|&cid| {
                WORLD_KINDS.contains(&kind.as_str())
                    || sim
                        .clocks
                        .get(&cid)
                        .is_some_and(|c| entities.iter().any(|&e| fac.is_member(e, c.faction)))
            })
            .collect()
    };
    for cid in to_advance {
        advance_clock(ctx, cid, 1);
    }
}

/// Advance clock `id` by `n` segments; if it completes, fire its consequence.
/// The single path staff `@clock/advance`, the canon observer and the typed owner call
/// ([`advance_clock_by_cause`]) all use, so completion is handled identically. Persists the
/// clock; when this fills the front's last clock, the front is marked resolved (doc 50 cut
/// KC.0a, Q-50-51: one completion path).
pub(crate) fn advance_clock(ctx: &mut Ctx<'_>, id: ClockId, n: u8) -> bool {
    let outcome = {
        let Some(sim) = ctx.w.module_state_mut::<SimState>() else {
            return false;
        };
        let Some(clock) = sim.clocks.get_mut(&id) else {
            return false;
        };
        let completed = clock.advance(n);
        (clock.clone(), completed)
    };
    let (clock, completed) = outcome;
    sim::persist_clock(ctx.out, &clock);
    if completed {
        fire_consequence(ctx, &clock);
        resolve_if_complete(ctx, clock.front);
    }
    completed
}

/// Mark `front` resolved when every clock on it has completed (doc 50 cut KC.0a, Q-50-51).
fn resolve_if_complete(ctx: &mut Ctx<'_>, front: FrontId) {
    let resolved = {
        let Some(sim) = ctx.w.module_state_mut::<SimState>() else {
            return;
        };
        let done = sim
            .clocks
            .values()
            .filter(|c| c.front == front)
            .all(|c| c.completed);
        let Some(f) = sim.fronts.get_mut(&front) else {
            return;
        };
        if !done || f.resolved {
            return;
        }
        f.resolved = true;
        f.clone()
    };
    sim::persist_front(ctx.out, &resolved);
}

/// Fire a completed clock's consequence: optionally flip a territory
/// [`ControlRecord`] to the faction, then record a durable canon event so the
/// world (and the chronicle) learns of it.
fn fire_consequence(ctx: &mut Ctx<'_>, clock: &Clock) {
    let ic = ctx.w.game_now_unix();

    // Optional territory flip: the faction takes the region, through the one control write
    // (doc 50 cut KC.0a, Q-50-50): a de facto flip moves the prior holder out, and the hold is
    // dated in IC time. A region or faction gone since the clock was set flips nothing.
    if let Some((region, kind)) = clock.on_complete_control {
        // Inherit the clock's visibility: a covert operation that seizes a region produces a
        // covert hold, not a world-visible one. Hardcoding Public here would announce a secret
        // op's result on `+territory` to everyone — the exact leak this whole model exists to
        // prevent.
        let _ = control::write_control(
            ctx,
            ControlWrite {
                region,
                faction: clock.faction,
                kind,
                strength: Some(3),
                visibility: Some(clock.visibility),
            },
        );
    }

    // The canon consequence — a distinct, reserved kind ([`CONSEQUENCE_KIND`])
    // that no clock may watch, so it cannot re-advance a scene-outcome clock.
    // Entities are exactly the members who could see the clock: officers only
    // for an OfficersKnow/Covert clock, all members otherwise. This keeps a
    // Restricted-scoped consequence from surfacing in a rank-and-file member's
    // chronicle when the operation itself was officers-only.
    let (summary, entities, scope) = {
        let Some(fac) = ctx.w.module_state::<FactionState>() else {
            return;
        };
        let fname = fac
            .factions
            .get(&clock.faction)
            .map_or_else(|| format!("#{}", clock.faction), |f| f.name.to_string());
        let summary = if clock.consequence.trim().is_empty() {
            format!("{fname}: {} — complete.", clock.title)
        } else {
            clock.consequence.clone()
        };
        let officers_only = matches!(
            clock.visibility,
            Visibility::OfficersKnow | Visibility::Covert
        );
        let entities: Vec<ObjId> = fac
            .members_of(clock.faction)
            .filter(|m| !officers_only || fac.is_officer(m.character, clock.faction))
            .map(|m| m.character)
            .collect();
        (summary, entities, scope_for(clock.visibility))
    };
    let _ = mush_canon::commit(
        ctx,
        mush_canon::CanonDraft {
            kind: SmolStr::new_static(CONSEQUENCE_KIND),
            summary,
            entities,
            scope,
            ic_time: ic,
            source: format!("clock:{}", clock.id),
            detail: serde_json::json!({ "clock": clock.id.0, "faction": clock.faction.0 }),
        },
    );
}

/// `ObjDestroyed` observer: drop the husk's memberships (and their docs),
/// remove it from principal lists, and prune region zone references.
fn on_obj_destroyed(ctx: &mut Ctx<'_>, ev: &WorldEvent) {
    let WorldEvent::ObjDestroyed { obj } = ev else {
        return;
    };
    let obj = *obj;
    let (member_keys, changed_factions, changed_regions) = {
        let Some(st) = ctx.w.module_state_mut::<FactionState>() else {
            return;
        };
        let member_keys: Vec<(ObjId, data::FactionId)> = st
            .memberships_of(obj)
            .map(|m| (m.character, m.faction))
            .collect();
        for k in &member_keys {
            st.members.remove(k);
        }
        let mut changed_factions: Vec<Faction> = Vec::new();
        for f in st.factions.values_mut() {
            if f.principals.contains(&obj) {
                f.principals.retain(|p| *p != obj);
                changed_factions.push(f.clone());
            }
        }
        let mut changed_regions: Vec<Region> = Vec::new();
        for r in st.regions.values_mut() {
            if r.zones.contains(&obj) {
                r.zones.retain(|z| *z != obj);
                changed_regions.push(r.clone());
            }
        }
        (member_keys, changed_factions, changed_regions)
    };
    for (p, f) in member_keys {
        persist_del(ctx.out, data::member_key(p, f));
    }
    for f in &changed_factions {
        persist_faction(ctx.out, f);
    }
    for r in &changed_regions {
        persist_region(ctx.out, r);
    }
}

/// Rebuild [`FactionState`] from persisted boot data.
///
/// Faction and region documents are containers — a corrupt one FAILS THE
/// BOOT (proceeding would classify that faction's memberships and control
/// records as orphans and permanently delete them; corrupt data is an
/// operational problem to fix, never a license for destructive "recovery").
/// Membership and control documents are individually skippable leaves.
/// Orphans (memberships of destroyed players or missing factions, control
/// records naming missing regions/factions, zone refs to destroyed objects)
/// are dropped and their persisted docs corrected.
fn load_boot(ctx: &mut ModuleCtx<'_>, data: ModuleBootData) -> Result<(), ModError> {
    let mut factions: BTreeMap<data::FactionId, Faction> = BTreeMap::new();
    let mut regions: BTreeMap<data::RegionId, Region> = BTreeMap::new();
    let mut raw_members: Vec<FactionMembership> = Vec::new();
    let mut raw_control: Vec<(data::RegionId, Vec<ControlRecord>)> = Vec::new();
    let mut raw_stances: Vec<StanceRow> = Vec::new();
    let mut meta_faction: Option<u64> = None;
    let mut meta_region: Option<u64> = None;

    for (key, value) in data.kv {
        if key == META_KEY {
            meta_faction = value
                .get("next_faction_id")
                .and_then(serde_json::Value::as_u64);
            meta_region = value
                .get("next_region_id")
                .and_then(serde_json::Value::as_u64);
        } else if let Some(id) = key.strip_prefix("fac:") {
            let id = id
                .parse::<u64>()
                .map_err(|_| ModError::msg(format!("faction: bad faction key {key:?}")))?;
            let f = serde_json::from_value::<Faction>(value)
                .map_err(|e| ModError::msg(format!("faction: bad faction doc {key:?}: {e}")))?;
            if f.id != data::FactionId(id) {
                return Err(ModError::msg(format!(
                    "faction: doc {key:?} claims id {}",
                    f.id
                )));
            }
            if f.relay_condemnations.len() > data::MAX_RELAY_CONDEMNATIONS
                || f.relay_condemnations.iter().any(|r| r.source.len() > 96)
                || f.relay_condemnations
                    .iter()
                    .map(|r| r.object)
                    .collect::<std::collections::BTreeSet<_>>()
                    .len()
                    != f.relay_condemnations.len()
                || f.resources
                    .get("attention")
                    .is_some_and(|n| !(0..=data::MAX_ATTENTION).contains(n))
            {
                return Err(ModError::msg(format!(
                    "faction: invalid bounded relay/attention data in {key}"
                )));
            }
            factions.insert(f.id, f);
        } else if let Some(id) = key.strip_prefix("region:") {
            let id = id
                .parse::<u64>()
                .map_err(|_| ModError::msg(format!("faction: bad region key {key:?}")))?;
            let r = serde_json::from_value::<Region>(value)
                .map_err(|e| ModError::msg(format!("faction: bad region doc {key:?}: {e}")))?;
            if r.id != data::RegionId(id) {
                return Err(ModError::msg(format!(
                    "faction: region doc {key:?} claims id {}",
                    r.id
                )));
            }
            regions.insert(r.id, r);
        } else if key.starts_with("member:") {
            match serde_json::from_value::<FactionMembership>(value) {
                Ok(m) => raw_members.push(m),
                Err(e) => {
                    tracing::error!(%key, error = %e, "faction: bad membership doc skipped");
                }
            }
        } else if let Some(id) = key.strip_prefix("control:") {
            match (
                id.parse::<u64>(),
                serde_json::from_value::<Vec<ControlRecord>>(value),
            ) {
                (Ok(region), Ok(recs)) => raw_control.push((data::RegionId(region), recs)),
                (Err(e), _) => {
                    tracing::error!(%key, error = %e, "faction: bad control key skipped");
                }
                (_, Err(e)) => {
                    tracing::error!(%key, error = %e, "faction: unparseable control doc skipped");
                }
            }
        } else if key.starts_with("stance:") {
            // Doc 40 cut FR.1: a stance row is a leaf, skippable like a membership; one whose
            // document disagrees with its key is refused as corrupt.
            match (
                stance::parse_stance_key(&key),
                serde_json::from_value::<StanceRow>(value),
            ) {
                (Some(pair), Ok(row))
                    if pair == (row.from, row.to)
                        && row.from != row.to
                        && row.stance != Stance::Neutral =>
                {
                    raw_stances.push(row);
                }
                (_, Err(e)) => {
                    tracing::error!(%key, error = %e, "faction: bad stance doc skipped");
                }
                _ => {
                    tracing::error!(%key, "faction: stance doc disagrees with its key, skipped");
                }
            }
        } else {
            tracing::warn!(%key, "faction: unknown persisted key ignored");
        }
    }

    // Stance orphan pass: a faction side must exist (an organization's id is never reused, so an
    // org side stays).
    let mut stances: BTreeMap<(StanceSide, StanceSide), StanceRow> = BTreeMap::new();
    let mut orphan_stances: Vec<smol_str::SmolStr> = Vec::new();
    for row in raw_stances {
        let live = [row.from, row.to].iter().all(|side| match side {
            StanceSide::Faction(id) => factions.contains_key(id),
            StanceSide::Org(_) => true,
        });
        if live {
            stances.insert((row.from, row.to), row);
        } else {
            orphan_stances.push(stance_key(row.from, row.to));
        }
    }

    // Membership orphan pass: the player must exist (not GOING) and the
    // faction must exist.
    let mut members: BTreeMap<(ObjId, data::FactionId), FactionMembership> = BTreeMap::new();
    let mut orphan_keys: Vec<smol_str::SmolStr> = Vec::new();
    for m in raw_members {
        let live = ctx
            .w
            .get(m.character)
            .is_some_and(|o| !o.flags.contains(Flags::GOING));
        if live && factions.contains_key(&m.faction) {
            members.insert((m.character, m.faction), m);
        } else {
            orphan_keys.push(data::member_key(m.character, m.faction));
        }
    }

    // Control orphan pass: region + holder faction must exist; contested_by
    // prunes to live factions. Changed vecs are re-persisted.
    let mut control: BTreeMap<data::RegionId, Vec<ControlRecord>> = BTreeMap::new();
    let mut fix_control: Vec<data::RegionId> = Vec::new();
    for (region, recs) in raw_control {
        if !regions.contains_key(&region) {
            orphan_keys.push(data::control_key(region));
            continue;
        }
        let before = recs.len();
        let mut kept: Vec<ControlRecord> = recs
            .into_iter()
            .filter(|r| factions.contains_key(&r.faction) && r.region == region)
            .collect();
        let mut pruned_contest = false;
        for r in &mut kept {
            let b = r.contested_by.len();
            r.contested_by.retain(|c| factions.contains_key(c));
            pruned_contest |= r.contested_by.len() != b;
        }
        if kept.is_empty() {
            orphan_keys.push(data::control_key(region));
            continue;
        }
        if kept.len() != before || pruned_contest {
            fix_control.push(region);
        }
        control.insert(region, kept);
    }

    // Region zone refs to destroyed objects prune (and re-persist).
    let mut fix_regions: Vec<data::RegionId> = Vec::new();
    for r in regions.values_mut() {
        let before = r.zones.len();
        r.zones.retain(|z| {
            ctx.w
                .get(*z)
                .is_some_and(|o| !o.flags.contains(Flags::GOING))
        });
        if r.zones.len() != before {
            fix_regions.push(r.id);
        }
    }
    // Principal refs to destroyed NPCs prune likewise.
    let mut fix_factions: Vec<data::FactionId> = Vec::new();
    for f in factions.values_mut() {
        let before = f.principals.len();
        f.principals.retain(|p| {
            ctx.w
                .get(*p)
                .is_some_and(|o| !o.flags.contains(Flags::GOING))
        });
        if f.principals.len() != before {
            fix_factions.push(f.id);
        }
    }

    // Allocator resume points: the meta doc's value, but never below the ids
    // actually loaded — an older/partially restored meta doc must not make
    // alloc hand out an id that is live (silently overwriting a faction whose
    // memberships and control records would then authorize the impostor).
    let loaded_next_faction = factions.keys().last().map_or(0, |id| id.0 + 1);
    let loaded_next_region = regions.keys().last().map_or(0, |id| id.0 + 1);
    let next_faction_id = meta_faction.unwrap_or(0).max(loaded_next_faction);
    let next_region_id = meta_region.unwrap_or(0).max(loaded_next_region);

    let st = FactionState {
        factions,
        members,
        regions,
        control,
        next_faction_id,
        next_region_id,
        stances,
    };
    for key in orphan_keys.into_iter().chain(orphan_stances) {
        persist_del(ctx.out, key);
    }
    for id in fix_control {
        let recs = st.control.get(&id).cloned().unwrap_or_default();
        persist_control(ctx.out, id, &recs);
    }
    for id in fix_regions {
        if let Some(r) = st.regions.get(&id) {
            persist_region(ctx.out, r);
        }
    }
    for id in fix_factions {
        if let Some(f) = st.factions.get(&id) {
            persist_faction(ctx.out, f);
        }
    }
    *ctx.w
        .module_state_mut::<FactionState>()
        .expect("faction state slot installed at registration") = st;
    Ok(())
}

/// Open a content-authored front after a permissioned publication. The producer
/// supplies an authorized canon draft; all fallible planning precedes that append.
/// The title is the stable content identity within this operator's faction.
pub fn publish_front(
    ctx: &mut Ctx<'_>,
    operator: mush_org::OrgId,
    title: &str,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    publish_front_clock(
        ctx,
        operator,
        title,
        "Public accounting demanded",
        4,
        1,
        Some("scene.concluded"),
        "The Exchange must account publicly for its declared congestion.",
        draft,
    )
}

/// Whose board a front goes on: an Org operator's faction (made on first use), or an
/// existing faction named directly (doc 17h cut M8d D7: the Republic, a faction with no Org).
#[derive(Clone, Copy)]
enum Board {
    Operator(mush_org::OrgId),
    Faction(FactionId),
}

/// Content-authored front clock. Planning precedes its canon append.
#[allow(clippy::too_many_arguments)]
fn publish_front_clock(
    ctx: &mut Ctx<'_>,
    operator: mush_org::OrgId,
    title: &str,
    clock_title: &str,
    segments: u8,
    initial: u8,
    advance_on: Option<&str>,
    consequence: &str,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    publish_board_clock(
        ctx,
        Board::Operator(operator),
        title,
        clock_title,
        segments,
        initial,
        advance_on,
        consequence,
        draft,
    )
}

#[allow(clippy::too_many_arguments)]
fn publish_board_clock(
    ctx: &mut Ctx<'_>,
    board: Board,
    title: &str,
    clock_title: &str,
    segments: u8,
    initial: u8,
    advance_on: Option<&str>,
    consequence: &str,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    if title.is_empty()
        || title.len() > 128
        || clock_title.len() > 128
        || segments == 0
        || initial >= segments
    {
        return Err("Invalid front title/clock.".into());
    }
    let mut factions = ctx
        .w
        .module_state::<FactionState>()
        .cloned()
        .ok_or("Factions unavailable.")?;
    let simulation = ctx
        .w
        .module_state::<SimState>()
        .cloned()
        .ok_or("Fronts unavailable.")?;
    let operator = match board {
        Board::Operator(operator) => operator,
        Board::Faction(id) => {
            let faction = factions
                .factions
                .get(&id)
                .cloned()
                .ok_or("Faction unavailable.")?;
            return open_front_clock(
                ctx,
                factions,
                simulation,
                faction,
                title,
                clock_title,
                segments,
                initial,
                advance_on,
                consequence,
                draft,
                ClockExtra::default(),
            );
        }
    };
    let (org_name, org_hidden) = ctx
        .w
        .module_state::<mush_org::OrgStore>()
        .and_then(|s| s.state().org(operator))
        .map(|o| (o.name.clone(), o.hidden))
        .ok_or("Operator unavailable.")?;
    let faction = if let Some(f) = factions.factions.values().find(|f| f.org == Some(operator)) {
        f.clone()
    } else {
        if factions.faction_by_name(&org_name).is_some() || factions.factions.len() >= 4096 {
            return Err("Operator faction conflicts or is full.".into());
        }
        let id = FactionId(factions.next_faction_id);
        factions.next_faction_id = factions
            .next_faction_id
            .checked_add(1)
            .ok_or("Faction ids exhausted.")?;
        let mut f = Faction::new(id, &org_name);
        f.org = Some(operator);
        f.hidden = org_hidden;
        factions.factions.insert(id, f.clone());
        f
    };
    open_front_clock(
        ctx,
        factions,
        simulation,
        faction,
        title,
        clock_title,
        segments,
        initial,
        advance_on,
        consequence,
        draft,
        ClockExtra::default(),
    )
}

/// What a compiled owner's front sets on its clock beyond the shared defaults (doc 50 cut KC.1).
#[derive(Clone, Copy, Default)]
struct ClockExtra {
    control: Option<(RegionId, ControlKind)>,
    visibility: Visibility,
}

/// **A front and its one clock, as a compiled owner authors it** (doc 50 cut KC.1; Q-50-51,
/// Q-50-13). The clock watches no canon kind: it moves only by [`advance_clock_by_cause`], and it
/// completes through the engine's one path, which flips `control` when it names one and resolves
/// the front.
#[derive(Clone, Copy, Debug)]
pub struct FrontSpec<'a> {
    /// The front's title: its identity on the board.
    pub title: &'a str,
    /// The clock's title.
    pub clock_title: &'a str,
    /// The clock's segments, 1 or more.
    pub segments: u8,
    /// The count it opens at, below `segments`.
    pub initial: u8,
    /// The canon line recorded when the clock fills.
    pub consequence: &'a str,
    /// The control the board's faction takes when it fills, if any.
    pub control: Option<(RegionId, ControlKind)>,
    /// Who may see the clock (and the hold it flips).
    pub visibility: Visibility,
}

/// **Open a front whose clock may flip control, on a faction's board** (doc 50 cut KC.1): the
/// public opener KC.1 seeds Customs Assertion with and OP.2 the Concession Review and Hold the
/// Concession. Idempotent by title on the board: a second call answers the front the first
/// made, unchanged. One canon append (`draft`, the opening line), then the post-images.
///
/// # Errors
///
/// The modules are not loaded; the faction or the control region does not exist; the title or
/// counts are out of bounds; the ledger is full; or the canon append fails.
pub fn open_faction_front(
    ctx: &mut Ctx<'_>,
    board: FactionId,
    spec: &FrontSpec<'_>,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    if spec.title.is_empty()
        || spec.title.len() > 128
        || spec.clock_title.len() > 128
        || spec.consequence.len() > 512
        || spec.segments == 0
        || spec.initial >= spec.segments
    {
        return Err("Invalid front title/clock.".into());
    }
    let factions = ctx
        .w
        .module_state::<FactionState>()
        .cloned()
        .ok_or("Factions unavailable.")?;
    let simulation = ctx
        .w
        .module_state::<SimState>()
        .cloned()
        .ok_or("Fronts unavailable.")?;
    let faction = factions
        .factions
        .get(&board)
        .cloned()
        .ok_or("Faction unavailable.")?;
    if spec
        .control
        .is_some_and(|(region, _)| !factions.regions.contains_key(&region))
    {
        return Err("Control region unavailable.".into());
    }
    open_front_clock(
        ctx,
        factions,
        simulation,
        faction,
        spec.title,
        spec.clock_title,
        spec.segments,
        spec.initial,
        None,
        spec.consequence,
        draft,
        ClockExtra {
            control: spec.control,
            visibility: spec.visibility,
        },
    )
}

/// The front and its one clock on `faction`'s board: idempotent by title within the
/// faction, then one canon append, then the exact post-images.
#[allow(clippy::too_many_arguments)]
fn open_front_clock(
    ctx: &mut Ctx<'_>,
    factions: FactionState,
    mut simulation: SimState,
    faction: Faction,
    title: &str,
    clock_title: &str,
    segments: u8,
    initial: u8,
    advance_on: Option<&str>,
    consequence: &str,
    draft: mush_canon::CanonDraft,
    extra: ClockExtra,
) -> Result<FrontId, String> {
    if let Some(f) = simulation
        .fronts
        .values()
        .find(|f| f.faction == faction.id && f.title == title)
    {
        return Ok(f.id);
    }
    if simulation.fronts.len() >= 4096 || simulation.clocks.len() >= 4096 {
        return Err("Front ledger full.".into());
    }
    let id = FrontId(simulation.next_front_id);
    simulation.next_front_id = simulation
        .next_front_id
        .checked_add(1)
        .ok_or("Front ids exhausted.")?;
    let clock_id = ClockId(simulation.next_clock_id);
    simulation.next_clock_id = simulation
        .next_clock_id
        .checked_add(1)
        .ok_or("Clock ids exhausted.")?;
    let front = Front {
        id,
        faction: faction.id,
        title: title.into(),
        resolved: false,
    };
    let clock = Clock {
        id: clock_id,
        front: id,
        faction: faction.id,
        title: clock_title.into(),
        segments,
        filled: initial,
        visibility: extra.visibility,
        advance_on: advance_on.map(Into::into),
        consequence: consequence.into(),
        on_complete_control: extra.control,
        completed: false,
        causes: Vec::new(),
    };
    simulation.fronts.insert(id, front.clone());
    simulation.clocks.insert(clock_id, clock.clone());
    if mush_canon::commit(ctx, draft).is_none() {
        return Err("Canon publication unavailable.".into());
    }
    // No fallible operation follows the canon boundary. The composed owner slots
    // were checked above; the synchronous canon observers cannot remove them.
    if let Some(state) = ctx.w.module_state_mut::<FactionState>() {
        state
            .factions
            .entry(faction.id)
            .or_insert_with(|| faction.clone());
        state.next_faction_id = factions.next_faction_id;
    }
    // Preserve any clocks advanced synchronously by the canon observer.
    if let Some(state) = ctx.w.module_state_mut::<SimState>() {
        state.next_front_id = simulation.next_front_id;
        state.next_clock_id = simulation.next_clock_id;
        state.fronts.insert(id, front.clone());
        state.clocks.insert(clock_id, clock.clone());
    }
    data::persist_faction(ctx.out, &faction);
    data::persist_meta(ctx.out, factions.next_faction_id, factions.next_region_id);
    sim::persist_front(ctx.out, &front);
    sim::persist_clock(ctx.out, &clock);
    sim::persist_sim_meta(ctx.out, &simulation);
    ctx.out.pin_deferred();
    Ok(id)
}

/// R7's institutional response, through the faction owner. The receipt makes a
/// retry harmless; attention is opt-in and ratings never create money pools.
pub fn condemn_relay_loss(
    ctx: &mut Ctx<'_>,
    object: ObjId,
    responsible: Option<ObjId>,
    source: &str,
) -> Result<(), String> {
    let state = ctx
        .w
        .module_state::<FactionState>()
        .ok_or("Factions unavailable")?;
    let sim = ctx
        .w
        .module_state::<SimState>()
        .ok_or("Fronts unavailable")?;
    if state.factions.len() > 4096 || sim.clocks.len() > 4096 || source.len() > 96 {
        return Err("Relay political response exceeds bounded census".into());
    }
    let mut updates = Vec::new();
    for f in state.factions.values() {
        if f.relay_condemnations.iter().any(|r| r.object == object) {
            continue;
        }
        if f.relay_condemnations.len() >= data::MAX_RELAY_CONDEMNATIONS {
            return Err("Relay condemnation ledger full".into());
        }
        let mut f = f.clone();
        let affiliated =
            responsible.is_some_and(|a| state.is_member(a, f.id) || f.principals.contains(&a));
        f.relay_condemnations.push(data::RelayCondemnation {
            object,
            responsible,
            source: source.into(),
        });
        if affiliated {
            if f.resources.contains_key("legitimacy") && !f.migrated.contains("legitimacy") {
                f.apply_resource("legitimacy", -1, source, ctx.actor, ctx.w.now());
            }
            if f.resources.contains_key("attention") && !f.migrated.contains("attention") {
                f.apply_resource("attention", 1, source, ctx.actor, ctx.w.now());
            }
        }
        updates.push(f);
    }
    let fresh: std::collections::BTreeSet<_> = updates.iter().map(|f| f.id).collect();
    let clocks: Vec<_> = sim
        .clocks_watching("relay.node_destroyed")
        .into_iter()
        .filter(|id| {
            sim.clocks
                .get(id)
                .is_some_and(|c| fresh.contains(&c.faction))
        })
        .collect();
    for f in updates {
        data::persist_faction(ctx.out, &f);
        if let Some(state) = ctx.w.module_state_mut::<FactionState>() {
            state.factions.insert(f.id, f);
        }
    }
    for id in clocks {
        advance_clock(ctx, id, 1);
    }
    ctx.out.pin_deferred();
    Ok(())
}

/// Consume an authenticated private-pair discovery into the Concord front.
/// The producer's durable pair receipt is the once-only gate, in the same batch.
pub fn record_relay_discovery(
    ctx: &mut Ctx<'_>,
    concord: mush_org::OrgId,
    mut draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    const TITLE: &str = "The Concord's anti-proliferation campaign";
    let faction = ctx
        .w
        .module_state::<FactionState>()
        .and_then(|s| s.factions.values().find(|f| f.org == Some(concord)))
        .map(|f| f.id);
    let front = ctx
        .w
        .module_state::<SimState>()
        .and_then(|s| {
            s.fronts
                .values()
                .find(|f| Some(f.faction) == faction && f.title == TITLE)
        })
        .cloned();
    let Some(front) = front else {
        return publish_front_clock(
            ctx,
            concord,
            TITLE,
            "Private entanglement networks discovered",
            8,
            1,
            None,
            "The Concord orders a general interdiction of unauthorized entanglement foundries.",
            draft,
        );
    };
    let mut clock = ctx
        .w
        .module_state::<SimState>()
        .and_then(|s| s.clocks.values().find(|c| c.front == front.id))
        .cloned()
        .ok_or("Anti-proliferation clock missing")?;
    let completed = clock.advance(1);
    if completed {
        draft.summary.push_str(&format!(" {}", clock.consequence));
    }
    if mush_canon::commit(ctx, draft).is_none() {
        return Err("Discovery canon unavailable".into());
    }
    if let Some(s) = ctx.w.module_state_mut::<SimState>() {
        s.clocks.insert(clock.id, clock.clone());
    }
    sim::persist_clock(ctx.out, &clock);
    if completed {
        let mut resolved = front.clone();
        resolved.resolved = true;
        if let Some(s) = ctx.w.module_state_mut::<SimState>() {
            s.fronts.insert(resolved.id, resolved.clone());
        }
        sim::persist_front(ctx.out, &resolved);
    }
    ctx.out.pin_deferred();
    Ok(front.id)
}

/// Canonical campaign front title for Kirkwood customs picket contraband fines,
/// seizures, and picket-running incidents (`D-35-11`, `SF.R6`).
pub const CUSTOMS_ASSERTION_TITLE: &str = "Customs Assertion";

/// The Customs Assertion clock's length and opening count (Q-50-12, provisional).
pub const CUSTOMS_ASSERTION_SEGMENTS: u8 = 6;
/// The count Customs Assertion opens at (Q-50-12).
pub const CUSTOMS_ASSERTION_OPENS_AT: u8 = 1;
/// The canon line Customs Assertion records when it fills (doc 50 cut KC.1).
pub const CUSTOMS_ASSERTION_CONSEQUENCE: &str =
    "Republic Customs holds the Kirkwood approach: the picket now answers to the Republic.";

/// **Seed Customs Assertion on the Republic's board** (doc 50 cut KC.1; Q-50-12, Q-50-13): six
/// segments opening at one, moved only by [`record_customs_assertion`]'s typed causes, and on
/// its fill the Republic takes `approach` de facto through the engine's one completion path.
/// Made at world start, so `+clocks` shows it from the first day. Idempotent by title.
///
/// # Errors
///
/// As [`open_faction_front`].
pub fn seed_customs_assertion_front(
    ctx: &mut Ctx<'_>,
    republic: FactionId,
    approach: RegionId,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    open_faction_front(
        ctx,
        republic,
        &FrontSpec {
            title: CUSTOMS_ASSERTION_TITLE,
            clock_title: "Unlicensed strategic ore & picket incidents",
            segments: CUSTOMS_ASSERTION_SEGMENTS,
            initial: CUSTOMS_ASSERTION_OPENS_AT,
            consequence: CUSTOMS_ASSERTION_CONSEQUENCE,
            control: Some((approach, ControlKind::DeFacto)),
            visibility: Visibility::Public,
        },
        draft,
    )
}

/// **Record a Kirkwood picket incident against Customs Assertion** (`D-35-11`, `SF.R6`; doc 50
/// cut KC.1, Q-50-12): a fine, a seizure or a run, on `board`'s front (the Republic's). The
/// draft is the incident's canon line, and its `source` is the cause id: the clock moves one
/// segment through [`advance_clock_by_cause`], so a retried incident moves it no further, and
/// the fill flips the approach and resolves the front on the engine's one path. Once the front
/// has resolved, an incident still commits its line and moves nothing.
///
/// # Errors
///
/// The front is not seeded on `board`, or the canon append or the clock refuses.
pub fn record_customs_assertion(
    ctx: &mut Ctx<'_>,
    board: FactionId,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    let (front, clock) = {
        let sim = ctx
            .w
            .module_state::<SimState>()
            .ok_or("Fronts unavailable")?;
        let front = sim
            .fronts
            .values()
            .find(|f| f.faction == board && f.title == CUSTOMS_ASSERTION_TITLE)
            .cloned()
            .ok_or("Customs Assertion is not seeded on that board")?;
        let clock = sim
            .clocks
            .values()
            .find(|c| c.front == front.id)
            .cloned()
            .ok_or("Customs Assertion clock missing")?;
        (front, clock)
    };
    if front.resolved || clock.completed {
        if mush_canon::commit(ctx, draft).is_none() {
            return Err("Customs Assertion canon unavailable".into());
        }
        ctx.out.pin_deferred();
        return Ok(front.id);
    }
    advance_clock_by_cause(ctx, clock.id, 1, draft)?;
    Ok(front.id)
}

/// R9b's dormant authored clock. Treasury, consent and refit producers own their
/// durable receipts; only this module writes the corresponding front clock.
pub fn seed_mobile_relay_front(
    ctx: &mut Ctx<'_>,
    fleet: mush_org::OrgId,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    publish_front_clock(
        ctx,
        fleet,
        "A Half Afloat",
        "Fleet relief relay program",
        8,
        0,
        None,
        "The Concord relief relay is commissioned; its cruiser is ready to sail.",
        draft,
    )
}

/// An attributed programme fact advances one segment after its caller's checks.
/// The expected count refuses drift instead of overwriting staff/story changes.
pub fn advance_mobile_relay_front(
    ctx: &mut Ctx<'_>,
    front: FrontId,
    expected: u8,
) -> Result<(), String> {
    let clock = ctx
        .w
        .module_state::<SimState>()
        .and_then(|s| s.clocks.values().find(|c| c.front == front))
        .cloned()
        .ok_or("Fleet front missing")?;
    if clock.segments != 8 || clock.filled != expected || clock.completed {
        return Err("Fleet front differs from its producer receipts".into());
    }
    advance_clock(ctx, clock.id, 1);
    ctx.out.pin_deferred();
    Ok(())
}

/// Register a content-authored NPC as the voice of an already established faction.
pub fn register_programme_principal(
    ctx: &mut Ctx<'_>,
    org: mush_org::OrgId,
    npc: ObjId,
) -> Result<(), String> {
    if ctx
        .w
        .get(npc)
        .is_none_or(|o| o.kind != mush_core::ObjKind::Npc)
    {
        return Err("Principal must be an NPC".into());
    }
    let name = ctx
        .w
        .module_state::<mush_org::OrgStore>()
        .and_then(|s| s.state().org(org))
        .map(|o| o.name.clone())
        .ok_or("Principal organization absent")?;
    let s = ctx
        .w
        .module_state_mut::<FactionState>()
        .ok_or("Factions unavailable")?;
    if !s.factions.values().any(|f| f.org == Some(org)) {
        if s.factions.len() >= 4096 || s.faction_by_name(&name).is_some() {
            return Err("Principal faction conflicts or is full".into());
        }
        let id = FactionId(s.next_faction_id);
        s.next_faction_id = s
            .next_faction_id
            .checked_add(1)
            .ok_or("Faction ids exhausted")?;
        let mut f = Faction::new(id, &name);
        f.org = Some(org);
        s.factions.insert(id, f);
        data::persist_meta(ctx.out, s.next_faction_id, s.next_region_id);
    }
    let f = s
        .factions
        .values_mut()
        .find(|f| f.org == Some(org))
        .ok_or("Principal faction unavailable")?;
    if !f.principals.contains(&npc) {
        f.principals.push(npc);
        data::persist_faction(ctx.out, f);
    }
    Ok(())
}

/// **Register a content-authored organization and its NPC principal** (doc 36 cut GC.11,
/// Q-36-55: a raider group's organization, so standing written for its fire and for fire at it
/// has a principal to name). Idempotent by name: the faction is made once, with no backing
/// organization (staff may bind one later through `@faction/org`), and `npc` joins its principals
/// once. Answers the faction's id.
///
/// # Errors
///
/// The faction module is not loaded, `npc` is no NPC, the name is out of bounds, or the registry
/// is full.
pub fn register_content_faction(
    ctx: &mut Ctx<'_>,
    name: &str,
    npc: ObjId,
) -> Result<FactionId, String> {
    if ctx
        .w
        .get(npc)
        .is_none_or(|o| o.kind != mush_core::ObjKind::Npc)
    {
        return Err("Principal must be an NPC".into());
    }
    if name.trim().is_empty() || name.len() > MAX_NAME_LEN || name.chars().any(char::is_control) {
        return Err("Faction name exceeds its bounds".into());
    }
    let s = ctx
        .w
        .module_state_mut::<FactionState>()
        .ok_or("Factions unavailable")?;
    let id = match s.faction_by_name(name).map(|f| f.id) {
        Some(id) => id,
        None => {
            if s.factions.len() >= 4096 {
                return Err("Faction registry is full".into());
            }
            let id = FactionId(s.next_faction_id);
            s.next_faction_id = s
                .next_faction_id
                .checked_add(1)
                .ok_or("Faction ids exhausted")?;
            s.factions.insert(id, Faction::new(id, name.trim()));
            data::persist_meta(ctx.out, s.next_faction_id, s.next_region_id);
            id
        }
    };
    let f = s.factions.get_mut(&id).ok_or("Faction unavailable")?;
    if !f.principals.contains(&npc) {
        f.principals.push(npc);
        data::persist_faction(ctx.out, f);
    }
    Ok(f.id)
}

/// **The Red Dies** (doc 17h cut M8d D7, Q-M8-5): the front's title, owner-named in doc 17h §3.
pub const RED_DIES_TITLE: &str = "The Red Dies";
/// The canon kind the Red Dies clock advances on: `minds.unwarranted`, committed once per
/// Registry inspection that finds an ungoverned core (doc 17h cut M8d D6).
pub const RED_DIES_KIND: &str = "minds.unwarranted";
/// The Red Dies clock's length (Q-M8-5's default).
pub const RED_DIES_SEGMENTS: u8 = 6;

/// Canon kinds whose watching clocks advance **without** the member gate of
/// [`on_canon_recorded`]: a world-scale finding that names no member by design (the
/// unwarranted line names nobody, D-UM-42's evidence-only rule), watched by a board that
/// counts every such finding anywhere.
const WORLD_KINDS: [&str; 1] = [RED_DIES_KIND];

/// Doc 17h cut M8d D7: the Red Dies front on `board`'s faction (the Republic's, Q-M8-5), made
/// in code at world build as the relay fronts are; its one clock of six advances on
/// [`RED_DIES_KIND`], and its end is the consequence canon line and nothing else, until the
/// owner names a consequence. Idempotent by title on the board.
pub fn seed_red_dies_front(
    ctx: &mut Ctx<'_>,
    board: FactionId,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    publish_board_clock(
        ctx,
        Board::Faction(board),
        RED_DIES_TITLE,
        "Ungoverned cores found",
        RED_DIES_SEGMENTS,
        0,
        Some(RED_DIES_KIND),
        "The Red Dies: the Registry has found ungoverned cores enough to move the Republic.",
        draft,
    )
}

/// R10's original four-segment case, driven only by typed service decisions.
pub fn seed_relay_terms_front(
    ctx: &mut Ctx<'_>,
    operator: mush_org::OrgId,
    draft: mush_canon::CanonDraft,
) -> Result<FrontId, String> {
    publish_front_clock(
        ctx,
        operator,
        "Terms of Service",
        "Named service case",
        4,
        0,
        None,
        "The named service case has a confirmed suspension; cure and independent sanctions remain with their service owners.",
        draft,
    )
}
/// The caller owns bounded attributed facts; this owner changes only its clock.
/// One preflighted canon append and the exact clock post-image share the commit.
pub fn advance_relay_terms_front(
    ctx: &mut Ctx<'_>,
    front: FrontId,
    expected: u8,
    next: u8,
    draft: mush_canon::CanonDraft,
) -> Result<u64, String> {
    let sim = ctx
        .w
        .module_state::<SimState>()
        .ok_or("Fronts unavailable")?;
    if !sim
        .fronts
        .get(&front)
        .is_some_and(|f| f.title == "Terms of Service")
    {
        return Err("Terms front identity differs".into());
    }
    let mut clocks = sim.clocks.values().filter(|c| c.front == front);
    let mut clock = clocks.next().cloned().ok_or("Terms clock missing")?;
    if clocks.next().is_some()
        || clock.segments != 4
        || clock.filled != expected
        || clock.completed
        || clock.advance_on.is_some()
        || !matches!((expected, next), (0, 2) | (0, 4) | (2, 4))
    {
        return Err("Terms front differs from its producer receipts".into());
    }
    let canon = mush_canon::commit(ctx, draft).ok_or("Canon unavailable")?;
    clock.filled = next;
    clock.completed = next == 4;
    if let Some(s) = ctx.w.module_state_mut::<SimState>() {
        s.clocks.insert(clock.id, clock.clone());
    }
    sim::persist_clock(ctx.out, &clock);
    ctx.out.pin_deferred();
    Ok(canon.0)
}
