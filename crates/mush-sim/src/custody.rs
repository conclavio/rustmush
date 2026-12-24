//! The interior custody backend (E3c, doc 08b §5.1) — how an economy
//! [`Vault`](mush_economy::Vault) backed by a `sim.interior` space reaches the
//! placement graph.
//!
//! `mush-economy` owns the *policy* (who may deposit, what the vault is, the
//! journal entry that records it); this module owns the *physics* (a placed unit
//! moves only through a [`Transition`]). The seam is
//! [`mush_economy::CustodyProvider`], and the implementation lives here — with
//! the data it reads — exactly as E1c's faction-standing predicate lives in
//! `mush-faction`.
//!
//! ## The three rules this file exists to keep
//!
//! - **Sim owns the object's motion, so sim answers `claims`.** `claims` is the
//!   simulation's OWN movement veto — [`SpatialState::is_sim_bound`] (placed,
//!   quarantined, a domain/space/mount/station host). Since S2, the atlas owns
//!   the movement veto for its travelers. The simulation predicate makes the
//!   economy's `ContainerProvider` refuse to route a hull into a footlocker.
//! - **`None` means "sim is not wired", never "no".** [`SpatialState`] is
//!   installed at *registration*, so the slot exists from the moment
//!   [`SimulationModule`](crate::SimulationModule) is in the list; a definite
//!   `Some(false)` therefore requires the module's own boot to have run. The
//!   server wires `EconomyModule` **after** `SimulationModule` for exactly this
//!   reason (`mush-server/src/modules.rs`).
//! - **Validate, then mutate — never half-apply.** `mush_economy::post` runs a
//!   custody move BEFORE the store advances, and a handler `Err` discards
//!   deferred persists but not world writes. [`crate::transition::plan`] validates and
//!   [`crate::transition::apply`] mutates, so [`run`] is already all-or-nothing; the
//!   one thing that is not inside it — the destination of a withdrawal — is
//!   pre-validated here, before the first record changes.

use std::collections::BTreeSet;

use mush_core::output::display_name;
use mush_core::{Ctx, Flags, HookPoint, HookReadContext, MAX_CONTAINMENT_DEPTH, ObjId, World};
use mush_economy::{CustodyError, CustodyProvider, CustodyRef};

use crate::data::{MAX_SPATIAL_DEPTH, NS, SpaceAnchor, SpatialParent, SpatialState};
use crate::links::{commit_control_bumps_and_refresh, prepare_subtree_control_bumps};
use crate::transition::{Transition, run};

/// Hard cap on physical descendants inspected when validating a deposit subtree.
const MAX_DEPOSIT_SUBTREE_SCAN: usize = 1024;

/// The behavior [`Transition::Place`] requires. The provider **attaches
/// nothing**: making an object a simulation participant is an authoring act
/// (`@behavior/add`), not a side effect of a bank deposit.
const PARTICIPANT: &str = "sim.participant";

/// The `mush-sim` custody backend for [`CustodyRef::SpatialInterior`] backings:
/// a hangar, a bay, any room carrying `sim.interior` and holding placed units.
///
/// Wire it into the economy at boot:
/// `EconomyModule::with_custody(vec![Arc::new(InteriorCustodyProvider)])`.
#[derive(Debug, Default, Clone, Copy)]
pub struct InteriorCustodyProvider;

fn live(w: &World, o: ObjId) -> bool {
    w.get(o).is_some_and(|x| !x.flags.contains(Flags::GOING))
}

fn is_actor(w: &World, o: ObjId) -> bool {
    w.get(o).is_some_and(|x| x.kind.is_actor())
}

/// Whether `obj` is an independent custody or walkable boundary that an
/// enclosing interior vault must never transitively absorb: another vault's
/// backing (e.g. a ship stowage hold or rig hopper) or a multi-room interior.
fn is_nested_boundary(w: &World, st: &SpatialState, obj: ObjId) -> bool {
    crate::is_vault_backing(w, obj) || crate::is_multi_room(st, obj)
}

/// Refuse depositing any actor, space, vault backing, carrier with anchored
/// spaces/dependents, or container holding any of those in its physical subtree.
fn refuse_nested_deposit(w: &World, st: &SpatialState, obj: ObjId) -> Result<(), CustodyError> {
    if is_actor(w, obj) {
        return Err(CustodyError::Refused(format!(
            "{} is an actor and cannot be deposited into custody.",
            display_name(w, obj)
        )));
    }
    if st.spaces.contains_key(&obj) || is_nested_boundary(w, st, obj) {
        return Err(CustodyError::Refused(format!(
            "{} is a space or vault backing and cannot be deposited into another vault.",
            display_name(w, obj)
        )));
    }
    if !st.children_of(obj).is_empty() {
        return Err(CustodyError::Refused(format!(
            "{} carries spatial dependents and cannot be deposited into custody.",
            display_name(w, obj)
        )));
    }
    if st
        .derived
        .anchored_spaces
        .get(&obj)
        .is_some_and(|spaces| !spaces.is_empty())
    {
        return Err(CustodyError::Refused(format!(
            "{} carries anchored interior spaces and cannot be deposited into custody.",
            display_name(w, obj)
        )));
    }
    // Walk physical containment transitively, failing closed on depth/size/cycles.
    let mut visited = BTreeSet::from([obj]);
    let mut frontier: Vec<(ObjId, usize)> = vec![(obj, 0)];
    let mut scanned = 0usize;
    while let Some((cur, depth)) = frontier.pop() {
        for &child in w.contents_of(cur) {
            scanned = scanned.saturating_add(1);
            if scanned > MAX_DEPOSIT_SUBTREE_SCAN || depth >= MAX_CONTAINMENT_DEPTH {
                return Err(CustodyError::Refused(format!(
                    "{}'s contents are too deep or large to deposit into custody.",
                    display_name(w, obj)
                )));
            }
            if !visited.insert(child) {
                return Err(CustodyError::Refused(format!(
                    "{} has a containment cycle and cannot be deposited.",
                    display_name(w, obj)
                )));
            }
            if is_actor(w, child)
                || st.spaces.contains_key(&child)
                || is_nested_boundary(w, st, child)
                || !st.children_of(child).is_empty()
                || st
                    .derived
                    .anchored_spaces
                    .get(&child)
                    .is_some_and(|spaces| !spaces.is_empty())
                || st.is_sim_bound(child)
            {
                return Err(CustodyError::Refused(format!(
                    "{} contains {} and cannot be deposited into custody.",
                    display_name(w, obj),
                    display_name(w, child)
                )));
            }
            frontier.push((child, depth + 1));
        }
    }
    Ok(())
}

/// Why the simulation — not an ordinary container — owns `obj`'s motion, if it
/// does. The same predicate the `PlacementGate` movement veto is built from,
/// deliberately taken WHOLE: a space/mount/station host is not placed, yet may
/// not be picked up and dropped into a strongbox. (A traveler on `mush-atlas`'s
/// road is gated by the atlas's own `MoveAttempt` hook since S2.)
#[must_use]
fn claim_reason(w: &World, obj: ObjId) -> Option<String> {
    let st = w.module_state::<SpatialState>()?;
    if st.is_sim_bound(obj) {
        return Some(format!(
            "{} is bound into the simulation.",
            display_name(w, obj)
        ));
    }
    if let Some(book) = w.module_state::<crate::journey::JourneyBook>()
        && let Some(why) = crate::journey::journeying_reason(book, w, obj)
    {
        return Some(why);
    }
    if crate::deployed::is_custodied(w, obj) {
        return Some(format!(
            "{} is held under active simulation custody.",
            display_name(w, obj)
        ));
    }
    None
}

/// Everything `space` holds through INTERIOR placement, transitively through
/// nested non-boundary spaces, depth-capped at [`MAX_SPATIAL_DEPTH`].
///
/// Attached units, actors (`Player`/`Npc`), nested vault backings, and
/// multi-room walkable interiors are deliberately excluded: `holds` and
/// `contents` are exact mathematical duals (`P2-MOD-4`, `P2-MOD-83`), so an
/// enclosing vault can never absorb another vault's escrow/policy or abduct an
/// actor, and never disagrees between `contents` and `holds`.
fn interior_contents(w: &World, st: &SpatialState, space: ObjId) -> Vec<ObjId> {
    if !live(w, space) || !st.spaces.contains_key(&space) || crate::is_multi_room(st, space) {
        return Vec::new();
    }
    let mut out: Vec<ObjId> = Vec::new();
    let mut out_seen: BTreeSet<ObjId> = BTreeSet::new();
    let mut visited_spaces: BTreeSet<ObjId> = BTreeSet::from([space]);
    let mut frontier: Vec<ObjId> = vec![space];
    for _ in 0..MAX_SPATIAL_DEPTH {
        let mut next: Vec<ObjId> = Vec::new();
        for s in frontier.drain(..) {
            if s != space && is_nested_boundary(w, st, s) {
                continue;
            }
            for &c in st.children_of(s) {
                if !matches!(st.parent_of(c), SpatialParent::Interior { space: p, .. } if p == s) {
                    continue;
                }
                if is_actor(w, c) || is_nested_boundary(w, st, c) {
                    continue;
                }
                if out_seen.insert(c) {
                    out.push(c);
                }
                if let Some(riding) = st.derived.anchored_spaces.get(&c) {
                    for &nested in riding {
                        if nested != c
                            && !is_nested_boundary(w, st, nested)
                            && visited_spaces.insert(nested)
                        {
                            next.push(nested);
                        }
                    }
                }
                if st.spaces.contains_key(&c)
                    && !is_nested_boundary(w, st, c)
                    && visited_spaces.insert(c)
                {
                    next.push(c);
                }
            }
        }
        if next.is_empty() {
            break;
        }
        frontier = next;
    }
    out
}

/// The exact inverse walk of [`interior_contents`] (`P2-MOD-83`): whether
/// `obj`'s interior parent chain reaches `target`, stepping out of nested
/// non-boundary spaces via BOTH their `MovingObject` anchor AND any direct
/// `Interior` placement of the space record itself. Bounded by
/// [`MAX_SPATIAL_DEPTH`] and guarded against cycles.
fn interior_holder(w: &World, st: &SpatialState, obj: ObjId, target: ObjId) -> bool {
    if !live(w, target)
        || !st.spaces.contains_key(&target)
        || crate::is_multi_room(st, target)
        || is_actor(w, obj)
        || is_nested_boundary(w, st, obj)
    {
        return false;
    }
    let mut visited: BTreeSet<ObjId> = BTreeSet::from([obj]);
    let mut frontier: Vec<ObjId> = vec![obj];
    for _ in 0..MAX_SPATIAL_DEPTH {
        let mut next: Vec<ObjId> = Vec::new();
        for cur in frontier.drain(..) {
            let SpatialParent::Interior { space, .. } = st.parent_of(cur) else {
                continue;
            };
            if space == target {
                return true;
            }
            if is_nested_boundary(w, st, space) {
                continue;
            }
            if let Some(rec) = st.spaces.get(&space) {
                if let SpaceAnchor::MovingObject { host } = rec.anchor
                    && host != space
                    && !is_actor(w, host)
                    && !is_nested_boundary(w, st, host)
                    && visited.insert(host)
                {
                    next.push(host);
                }
                if !is_actor(w, space)
                    && matches!(st.parent_of(space), SpatialParent::Interior { .. })
                    && visited.insert(space)
                {
                    next.push(space);
                }
            }
        }
        if next.is_empty() {
            break;
        }
        frontier = next;
    }
    false
}

impl CustodyProvider for InteriorCustodyProvider {
    fn provider(&self) -> &str {
        NS
    }

    fn handles(&self, backing: &CustodyRef) -> bool {
        matches!(backing, CustodyRef::SpatialInterior(_))
    }

    fn claims(&self, w: &World, obj: ObjId) -> bool {
        claim_reason(w, obj).is_some()
    }

    /// `Some(true)` iff an [`InteriorSpaceRecord`](crate::InteriorSpaceRecord)
    /// exists for the space, its object is live (present, not `GOING`), and it
    /// is not quarantined. **`None` only when [`SpatialState`] is absent
    /// altogether** — i.e. `SimulationModule` is not registered at all. The slot
    /// exists (empty) from registration onward, so a `Some(false)` from a
    /// registered-but-unbooted module is a real risk: the server's module order
    /// (sim before economy) is what makes it impossible.
    ///
    /// **A multi-room space is never a backing** (cut IC4; doc 18 §4.2 (d)):
    /// its member rooms are walked by people, and the bay principle above
    /// (`interior_contents`: a space's custody is what is placed in it) would
    /// then count a walker as vault custody. A hull's hold is a separate
    /// single-room store space; only a record with at most one room answers
    /// `Some(true)`.
    fn backing_valid(&self, w: &World, backing: &CustodyRef) -> Option<bool> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return None;
        };
        let st = w.module_state::<SpatialState>()?;
        Some(
            st.spaces.get(space).is_some_and(|s| s.rooms.len() <= 1)
                && live(w, *space)
                && !st.is_quarantined(*space),
        )
    }

    fn contents(&self, w: &World, backing: &CustodyRef) -> Option<Vec<ObjId>> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return None;
        };
        let st = w.module_state::<SpatialState>()?;
        if !live(w, *space) || !st.spaces.contains_key(space) {
            return Some(Vec::new());
        }
        Some(interior_contents(w, st, *space))
    }

    fn holds(&self, w: &World, backing: &CustodyRef, obj: ObjId) -> Option<bool> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return None;
        };
        let st = w.module_state::<SpatialState>()?;
        Some(interior_holder(w, st, obj, *space))
    }

    /// All of [`Self::move_into`] that is known before it. That the simulation takes `obj` is found out by
    /// the move alone.
    fn check_move_into(
        &self,
        read: &HookReadContext<'_>,
        actor: ObjId,
        obj: ObjId,
        backing: &CustodyRef,
    ) -> Result<(), CustodyError> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return Err(CustodyError::NoProvider);
        };
        let w = read.world();
        if !live(w, obj) {
            return Err(CustodyError::Refused(format!(
                "#{} is not available to move.",
                obj.0
            )));
        }
        if !live(w, *space) {
            return Err(CustodyError::Refused(format!(
                "#{} cannot hold anything.",
                space.0
            )));
        }
        crate::deployed::refuse_if_custodied(w, obj)
            .map_err(|e| CustodyError::Refused(e.to_string()))?;
        {
            let st = w
                .module_state::<SpatialState>()
                .ok_or(CustodyError::NoProvider)?;
            if st.is_placed(obj) || st.is_quarantined(obj) || st.held_placement(obj).is_some() {
                return Err(CustodyError::Refused(format!(
                    "{} is already bound into the simulation; unplace or recover it before depositing.",
                    display_name(w, obj)
                )));
            }
            if w.module_state::<crate::journey::JourneyBook>()
                .is_some_and(|jb| jb.under_way(obj))
            {
                return Err(CustodyError::Refused(format!(
                    "{} is under way on a carrier journey and cannot be deposited.",
                    display_name(w, obj)
                )));
            }
            refuse_nested_deposit(w, st, obj)?;
        }
        let participant = mush_core::BehaviorId::new(PARTICIPANT).expect("static behavior id");
        if !w.has_behavior(obj, &participant) {
            return Err(CustodyError::Refused(format!(
                "{} does not carry `{PARTICIPANT}`; it cannot be placed inside {} (@behavior/add first).",
                display_name(w, obj),
                display_name(w, *space)
            )));
        }
        read.check_carry_attempt(actor, obj, *space)
            .map_err(|rt| CustodyError::Refused(rt.to_plain_text()))
    }

    /// Place `obj` inside the space, slot-less. The object must ALREADY carry
    /// `sim.participant` — [`transition::plan`](crate::transition::plan)
    /// requires it and this provider attaches no behaviors, because a deposit
    /// is a custody act and "is this thing a simulation entity?" is an
    /// authoring one.
    ///
    /// [`run`] plans (pure, total) before it applies, so every refusal
    /// leaves the world, the records, and the outbox untouched.
    fn move_into(
        &self,
        ctx: &mut Ctx<'_>,
        actor: ObjId,
        obj: ObjId,
        backing: &CustodyRef,
    ) -> Result<(), CustodyError> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return Err(CustodyError::NoProvider);
        };
        self.check_move_into(&ctx.hook_read_context(NS), actor, obj, backing)?;
        let bumps = {
            let st = ctx
                .w
                .module_state::<SpatialState>()
                .ok_or(CustodyError::NoProvider)?;
            prepare_subtree_control_bumps(ctx, st, obj)
                .map_err(|e| CustodyError::Refused(e.to_string()))?
        };
        run(
            ctx,
            &Transition::Place {
                obj,
                parent: SpatialParent::Interior {
                    space: *space,
                    slot: None,
                },
            },
        )
        .map_err(|e| CustodyError::Refused(e.to_string()))?;
        commit_control_bumps_and_refresh(ctx, obj, &bumps);
        crate::commands::invalidate_stale_foci_after_move(ctx, obj);
        Ok(())
    }

    /// Step 1 of [`Self::move_out`]. That the simulation lets go of `obj` is found out by the move alone.
    fn check_move_out(
        &self,
        read: &HookReadContext<'_>,
        actor: ObjId,
        obj: ObjId,
        backing: &CustodyRef,
        to: ObjId,
    ) -> Result<(), CustodyError> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return Err(CustodyError::NoProvider);
        };
        let (w, Some(reg)) = (read.world(), read.registry()) else {
            return Err(CustodyError::NoProvider);
        };
        if !live(w, obj) {
            return Err(CustodyError::Refused(format!(
                "#{} is not available to move.",
                obj.0
            )));
        }
        if is_actor(w, obj) {
            return Err(CustodyError::Refused(format!(
                "{} is an actor and cannot be withdrawn from custody.",
                display_name(w, obj)
            )));
        }
        if !live(w, to) {
            return Err(CustodyError::Refused(format!(
                "#{} cannot hold anything.",
                to.0
            )));
        }
        crate::deployed::refuse_if_custodied(w, obj)
            .map_err(|e| CustodyError::Refused(e.to_string()))?;
        {
            let st = w
                .module_state::<SpatialState>()
                .ok_or(CustodyError::NoProvider)?;
            let SpatialParent::Interior {
                space: direct_space,
                ..
            } = st.parent_of(obj)
            else {
                return Err(CustodyError::Refused(format!(
                    "{} is not placed inside an interior space.",
                    display_name(w, obj)
                )));
            };
            if direct_space != *space && is_nested_boundary(w, st, direct_space) {
                return Err(CustodyError::Refused(format!(
                    "{} is held inside nested space {} and cannot be withdrawn through {}.",
                    display_name(w, obj),
                    display_name(w, direct_space),
                    display_name(w, *space)
                )));
            }
            if !interior_holder(w, st, obj, *space) {
                return Err(CustodyError::Refused(format!(
                    "{} is not held by {}.",
                    display_name(w, obj),
                    display_name(w, *space)
                )));
            }
        }
        w.can_move_to(obj, to)
            .map_err(|e| CustodyError::Refused(e.to_string()))?;
        for h in reg.hooks(HookPoint::CarryAttempt) {
            if crate::is_placement_gate(&h.hook) {
                continue; // our own placement veto — see the doc comment.
            }
            let hook_ctx = read.for_owner(&h.module);
            h.hook
                .carry_attempt(&hook_ctx, actor, obj, to)
                .map_err(|rt| CustodyError::Refused(rt.to_plain_text()))?;
        }
        Ok(())
    }

    /// Take `obj` out of the space and hand it to `to`, in three steps that
    /// cannot half-apply:
    ///
    /// 1. **Pre-validate `to`** — live, world-legal (`can_move_to`), and past
    ///    every OTHER module's `CarryAttempt` gate. Nothing has mutated yet.
    /// 2. `Unplace { keep: true }` — the object stops being a simulation
    ///    citizen. `keep: true` skips the recovery-room projection, so
    ///    `Obj.location` stays exactly where the placement put it (where
    ///    `graph::project` resolves `Interior { space }`: the member room the
    ///    object stands in when the space lists it — doc 18 §4.2, cut IC4's
    ///    member-room projection — else the space object itself), and the
    ///    placement record becomes `Unplaced` **without** the
    ///    `quarantined` latch, i.e. a plain object again.
    /// 3. The single `World::move_to(obj, to)`.
    ///
    /// The `keep: false` form would be two moves — recovery room, then `to` —
    /// and `plan` validates only the first of them (`transition.rs`
    /// `Unplace`), appending the recovery-log line before the second move ever
    /// runs. A refusal on that second hop would strand the object in the
    /// recovery room with an audit entry claiming a withdrawal that never
    /// happened. Hence: pre-validate, `keep: true`, one move.
    ///
    /// **Deviation from plan §5.1 (deliberate):** the carry-hook chain is
    /// consulted **minus `PlacementGate` only**. `PlacementGate` is registered
    /// on `CarryAttempt` and vetoes *any* move of a placed object — it would
    /// refuse every withdrawal by construction, since being placed is the
    /// precondition of withdrawing. Running the chain after the `Unplace`
    /// instead would let a foreign gate refuse too late to be atomic. Skipping
    /// only `PlacementGate` preserves both `relay::InstalledGate` and every
    /// external `CarryAttempt` hook before the first mutation.
    fn move_out(
        &self,
        ctx: &mut Ctx<'_>,
        actor: ObjId,
        obj: ObjId,
        backing: &CustodyRef,
        to: ObjId,
    ) -> Result<(), CustodyError> {
        let CustodyRef::SpatialInterior(space) = backing else {
            return Err(CustodyError::NoProvider);
        };
        // ---- 1. pre-validate the destination (no mutation past this point fails) ----
        self.check_move_out(&ctx.hook_read_context(NS), actor, obj, backing, to)?;
        let bumps = {
            let st = ctx
                .w
                .module_state::<SpatialState>()
                .ok_or(CustodyError::NoProvider)?;
            prepare_subtree_control_bumps(ctx, st, obj)
                .map_err(|e| CustodyError::Refused(e.to_string()))?
        };
        // ---- 2. leave the simulation, keeping the projection where it is ----
        let reason = format!("withdrawn from {}", display_name(ctx.w, *space));
        run(
            ctx,
            &Transition::Unplace {
                obj,
                reason,
                by: Some(actor),
                keep: true,
            },
        )
        .map_err(|e| CustodyError::Refused(e.to_string()))?;
        // ---- 3. the ONE world move, then advance control epoch & revoke links ----
        ctx.w
            .move_to(obj, to)
            .map_err(|e| CustodyError::Refused(e.to_string()))?;
        commit_control_bumps_and_refresh(ctx, obj, &bumps);
        crate::commands::invalidate_stale_foci_after_move(ctx, obj);
        Ok(())
    }
}
