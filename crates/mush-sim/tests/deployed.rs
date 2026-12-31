//! **T0: a deployed unit is never a participant of a world-side pulse**
//! (16b cut T.3; doc 16 §3.1 "Custody", §3.6 "World-side exclusion").
//!
//! While an arena holds a unit, *it* is the single writer for that unit's pose
//! (D-16-1). The unit's world placement stays where it was and is deliberately
//! left frozen — the pilot's channel grants require a placed unit and would be
//! revoked by an unplace — so the placement graph goes on holding a row for it,
//! and every world-side reader of that row would go on reading a pose the arena
//! has moved on from.
//!
//! [`mush_sim::participants`] is that reader: it is the roster the domain pulse,
//! the atlas `+map` frame and every world unit listing take. So the exclusion
//! lives **in** it, and this file is what says so. The frozen placement does not
//! imply the exclusion on its own — a frozen placement is still a placement —
//! which is exactly why it had to be written.
//!
//! [`mush_sim::raw_participants`] is the unfiltered read, and it is here to prove
//! the difference is the marker and nothing else: the unit is still placed, still
//! in the domain, still at its frozen pose.

use mush_core::{GOD, LIMBO, ObjId, ObjKind};
use mush_proto::OutputEvent;
use mush_sim::deployed::{DeployedMark, DeployedUnits};
use mush_sim::{DomainId, SimulationModule, SpatialParent, SpatialState};
use mush_testkit::{TestWorld, text_of};

fn boot() -> TestWorld {
    TestWorld::with_modules(vec![Box::new(SimulationModule::new())])
}

fn texts(events: &[(mush_core::Audience, OutputEvent)]) -> String {
    events
        .iter()
        .map(|(_, event)| text_of(event))
        .collect::<Vec<_>>()
        .join("\n")
}

fn ok(tw: &mut TestWorld, line: &str) -> String {
    let events = tw.run(GOD, line);
    let out = texts(&events);
    assert!(
        !out.contains("Huh?") && !out.to_lowercase().contains("usage:"),
        "`{line}` refused: {out}"
    );
    out
}

/// A domain with two things placed in it.
fn fixture(tw: &mut TestWorld) -> (DomainId, ObjId, ObjId) {
    let field = tw
        .world_mut()
        .create(ObjKind::Room, "Field", GOD, None)
        .expect("a room");
    let left = tw
        .world_mut()
        .create(ObjKind::Thing, "Left Tank", GOD, Some(LIMBO))
        .expect("a thing");
    let right = tw
        .world_mut()
        .create(ObjKind::Thing, "Right Tank", GOD, Some(LIMBO))
        .expect("a thing");
    for obj in [left, right] {
        tw.world_mut()
            .attach_behavior(
                obj,
                mush_core::BehaviorId::new("sim.participant").expect("a canonical behavior"),
                mush_core::BehaviorBinding {
                    schema_version: 1,
                    attached_by: GOD,
                    attached_at: 0,
                },
            )
            .expect("a thing may be a participant");
    }
    ok(tw, &format!("@behavior/add #{}=sim.domain", field.0));
    let created = ok(tw, &format!("@domain/create #{}=sim.passive", field.0));
    let domain = tw
        .world()
        .module_state::<SpatialState>()
        .and_then(|state| state.domains.keys().next().copied())
        .unwrap_or_else(|| panic!("the domain exists: {created}"));
    ok(
        tw,
        &format!("@spatial/place/domain #{}={}", left.0, domain.0),
    );
    ok(
        tw,
        &format!("@spatial/place/domain #{}={}", right.0, domain.0),
    );
    (domain, left, right)
}

#[test]
fn a_deployed_unit_leaves_the_world_side_roster_and_keeps_its_frozen_placement() {
    let mut tw = boot();
    let (domain, left, right) = fixture(&mut tw);

    let before: Vec<ObjId> = mush_sim::participants(tw.world(), domain)
        .into_iter()
        .map(|(obj, _)| obj)
        .collect();
    assert_eq!(
        before,
        vec![left, right],
        "both tanks are on the roster before either is deployed"
    );
    let frozen = mush_sim::pose_of(tw.world(), left).expect("the left tank is placed");

    mush_sim::deployed::mark(
        tw.world_mut(),
        left,
        DeployedMark::new(7, "tacsim.arena.proving_ground"),
    );

    // (1) The roster every world-side pulse, map frame and listing reads.
    let during: Vec<ObjId> = mush_sim::participants(tw.world(), domain)
        .into_iter()
        .map(|(obj, _)| obj)
        .collect();
    assert_eq!(
        during,
        vec![right],
        "a deployed unit is never a participant of a world-side pulse (doc 16 §3.1, §3.6)"
    );

    // (2) …and the difference is the marker, not the placement: the unit is
    // still placed, still in the domain, still exactly where it was.
    let raw: Vec<ObjId> = mush_sim::raw_participants(tw.world(), domain)
        .into_iter()
        .map(|(obj, _)| obj)
        .collect();
    assert_eq!(raw, vec![left, right], "the placement graph still holds it");
    let held = mush_sim::pose_of(tw.world(), left).expect("its placement is frozen, not removed");
    assert_eq!(held.0, frozen.0);
    assert_eq!(
        (held.1.x_cm, held.1.y_cm, held.1.heading_mdeg),
        (frozen.1.x_cm, frozen.1.y_cm, frozen.1.heading_mdeg),
        "the world never moved it"
    );
    assert!(matches!(
        tw.world()
            .module_state::<SpatialState>()
            .map(|state| state.parent_of(left)),
        Some(SpatialParent::Direct { .. })
    ));

    // (3) And clearing the marker puts it back, with nothing else changed.
    mush_sim::deployed::clear(tw.world_mut(), left);
    let after: Vec<ObjId> = mush_sim::participants(tw.world(), domain)
        .into_iter()
        .map(|(obj, _)| obj)
        .collect();
    assert_eq!(after, before, "check-in restores the roster exactly");
}

#[test]
fn the_spatial_moves_refuse_a_deployed_unit_by_name() {
    let mut tw = boot();
    let (domain, left, _right) = fixture(&mut tw);
    mush_sim::deployed::mark(
        tw.world_mut(),
        left,
        DeployedMark::new(9, "tacsim.arena.proving_ground"),
    );

    for line in [
        format!("@spatial/place/domain #{}={}", left.0, domain.0),
        format!("@spatial/unplace #{}", left.0),
    ] {
        let out = texts(&tw.run(GOD, &line));
        assert!(
            out.contains("deployed in arena match 9"),
            "`{line}` must refuse with the one named error: {out}"
        );
    }

    // Closing the window over it is refused for the same reason: retiring the
    // domain under a running match would leave the arena integrating a unit
    // whose world placement no longer exists.
    //
    // **16b cut M.1** (`T-42`): asserted by the sentence that refuses it, not by
    // the verb merely existing. A domain an arena holds a unit of is excluded
    // from every world-side reader (doc 16 §3.6; `deployed::excluded`), the
    // verb's own resolver among them, so `@domain/retire` cannot name it at all.
    // Behind that, the retire transition refuses any domain that still holds a
    // placement, and a deployed unit's placement cannot be taken away
    // (`@spatial/unplace` refuses it above, and a ground driver's window close
    // refuses it by name before it unplaces anything).
    let out = texts(&tw.run(GOD, &format!("@domain/retire {}", domain.0)));
    assert!(
        out.contains(&format!("No domain #{}.", domain.0)),
        "retiring the domain under a deployed unit is refused: {out}"
    );
    assert!(
        !out.contains("retired;"),
        "and the domain was not retired: {out}"
    );

    mush_sim::deployed::clear(tw.world_mut(), left);
    let out = texts(&tw.run(GOD, &format!("@spatial/unplace #{}", left.0)));
    assert!(
        !out.contains("deployed in arena match"),
        "and a checked-in unit moves again: {out}"
    );
}

#[test]
fn the_index_is_composed_even_with_no_game_layer_above_it() {
    let tw = boot();
    let index = tw
        .world()
        .module_state::<DeployedUnits>()
        .expect("the sim composes the custody index unconditionally");
    assert!(
        index.is_empty(),
        "an admission site that reads a missing slot is an admission site that admits"
    );
}

/// **16b cut S.2: the `look` surface** (doc 16 §3.6 "World-side exclusion": *for
/// every viewer including staff*).
///
/// The room render is `mush-core`'s and cannot ask `mush-sim` anything, so the
/// exclusion arrives on the one seam built for a per-observer projection —
/// `HookPoint::Perceive`, which the contents loop consults and which is not waived
/// for staff. This is that hook, end to end through `look`.
#[test]
fn a_deployed_unit_is_not_in_the_room_a_looker_is_shown() {
    let mut tw = boot();
    let tank = tw
        .world_mut()
        .create(ObjKind::Thing, "Red Tank 1", GOD, Some(LIMBO))
        .expect("a tank");
    let seen = texts(&tw.run(GOD, "look"));
    assert!(
        seen.contains("Red Tank 1"),
        "the control: an ordinary thing is in the room:\n{seen}"
    );

    mush_sim::deployed::mark(
        tw.world_mut(),
        tank,
        DeployedMark::new(1, "tacsim.arena.proving_ground"),
    );
    let seen = texts(&tw.run(GOD, "look"));
    assert!(
        !seen.contains("Red Tank 1"),
        "a unit an arena holds is in nobody's room, staff included:\n{seen}"
    );

    mush_sim::deployed::clear(tw.world_mut(), tank);
    let seen = texts(&tw.run(GOD, "look"));
    assert!(
        seen.contains("Red Tank 1"),
        "and the check-in gives it back:\n{seen}"
    );
}

/// **16b cut U.4 (16c `T-67`): `@find`** (doc 16 §3.6: *every world unit
/// listing, for every viewer including staff*).
///
/// `@find` is `mush-core`'s and cannot name `mush-sim`, so the exclusion reaches
/// it the way it reaches `look`: the listing asks the kernel's `Perceive` seam,
/// and the placement gate answers `Conceal` for a unit an arena holds. The
/// listing omits it and counts it out — the answer for a held unit is the one a
/// name nobody holds gets — for the unit's own owner and for God alike, and the
/// check-in gives it back.
#[test]
fn find_omits_a_deployed_unit_for_its_owner_and_for_god_and_counts_it_out() {
    let mut tw = boot();
    let owner = tw.spawn_player("Owner");
    let tank = tw
        .world_mut()
        .create(ObjKind::Thing, "Red Tank 1", owner, Some(owner))
        .expect("a tank of the owner's own");
    let listed = format!("({tank})");

    for who in [owner, GOD] {
        let seen = texts(&tw.run(who, "@find Red Tank"));
        assert!(
            seen.contains(&listed) && seen.contains("(1 found)"),
            "the control: {who}'s @find lists the tank before it deploys:\n{seen}"
        );
    }

    mush_sim::deployed::mark(
        tw.world_mut(),
        tank,
        DeployedMark::new(3, "tacsim.arena.proving_ground"),
    );
    for who in [owner, GOD] {
        let seen = texts(&tw.run(who, "@find Red Tank"));
        assert!(
            seen.contains("(0 found)"),
            "{who}'s @find counts a held unit out:\n{seen}"
        );
        assert!(
            !seen.contains("Red Tank 1") && !seen.contains(&listed),
            "{who}'s @find names nothing of a unit an arena holds:\n{seen}"
        );
    }

    mush_sim::deployed::clear(tw.world_mut(), tank);
    for who in [owner, GOD] {
        let seen = texts(&tw.run(who, "@find Red Tank"));
        assert!(
            seen.contains(&listed) && seen.contains("(1 found)"),
            "and the check-in gives it back to {who}'s @find:\n{seen}"
        );
    }
}

/// **P2-MOD-23**: `transition::plan`/`apply`, `@spatial/egress`, `@spatial/detach`,
/// and `@journey/plan`/`@journey/depart` all enforce `refuse_if_deployed`.
#[test]
fn p2_mod_23_transitions_and_commands_refuse_deployed_units() {
    let mut tw = mush_testkit::authoritative::AcknowledgedWorld::with_modules(vec![Box::new(
        SimulationModule::new(),
    )]);
    let (domain, left, right) = fixture(&mut tw);

    // Prepare a bay anchored to `right` and a mount on `right` for egress/detach tests.
    let bay = tw
        .world_mut()
        .create(ObjKind::Room, "Bay", GOD, None)
        .expect("room");
    ok(&mut tw, &format!("@behavior/add #{}=sim.interior", bay.0));
    let space_out = texts(&tw.run_and_commit_one(
        GOD,
        &format!("@spatial/space #{}=moving:#{}", bay.0, right.0),
        "sim",
        mush_core::physical_transition::ACTION,
    ));
    assert!(
        !space_out.contains("Huh?") && !space_out.to_lowercase().contains("usage:"),
        "@spatial/space refused: {space_out}"
    );
    ok(&mut tw, &format!("@spatial/mount #{}=rack,2", right.0));

    // 1. Direct `transition::plan` and retained-plan `transition::apply` refuse deployed units.
    let retained_unplace = {
        let st = tw.world().module_state::<SpatialState>().unwrap();
        mush_sim::plan(
            st,
            tw.world(),
            &mush_sim::Transition::Unplace {
                obj: left,
                reason: "retained".into(),
                by: Some(GOD),
                keep: true,
            },
        )
        .expect("plan before deploy succeeds")
    };
    mush_sim::deployed::mark(
        tw.world_mut(),
        left,
        DeployedMark::new(55, "tacsim.arena.proving_ground"),
    );
    {
        let st = tw.world().module_state::<SpatialState>().unwrap();
        let err = mush_sim::plan(
            st,
            tw.world(),
            &mush_sim::Transition::Place {
                obj: left,
                parent: SpatialParent::Interior {
                    space: bay,
                    slot: None,
                },
            },
        )
        .expect_err("Transition::Place must refuse deployed unit");
        assert!(matches!(err, mush_sim::SpatialError::Deployed(_)));

        let err = mush_sim::plan(
            st,
            tw.world(),
            &mush_sim::Transition::Unplace {
                obj: left,
                reason: "test".into(),
                by: Some(GOD),
                keep: true,
            },
        )
        .expect_err("Transition::Unplace must refuse deployed unit");
        assert!(matches!(err, mush_sim::SpatialError::Deployed(_)));
    }
    // Retained plan applied after mark must also refuse.
    {
        let mut st = tw.world().module_state::<SpatialState>().unwrap().clone();
        let mut out = mush_core::Outbox::new();
        let err = mush_sim::apply(&mut st, tw.world_mut(), &mut out, retained_unplace)
            .expect_err("retained Unplace plan must refuse after deploy");
        assert!(matches!(err, mush_sim::SpatialError::Deployed(_)));
    }

    // 2. `@journey/plan` and `@journey/depart` refuse deployed carriers.
    let dest = tw
        .world_mut()
        .create(ObjKind::Room, "Dest", GOD, None)
        .expect("dest room");
    ok(&mut tw, &format!("@behavior/add #{}=sim.domain", dest.0));
    ok(&mut tw, &format!("@domain/create #{}=sim.passive", dest.0));
    for verb in ["@journey/plan", "@journey/depart"] {
        let out = texts(&tw.run(
            GOD,
            &format!("{verb} #{}=test_route #{}:60", left.0, dest.0),
        ));
        assert!(
            out.contains("deployed in arena match 55"),
            "{verb} must refuse deployed carrier: {out}"
        );
    }

    // 3. `@spatial/egress` refuses a deployed interior occupant.
    mush_sim::deployed::clear(tw.world_mut(), left);
    ok(
        &mut tw,
        &format!("@spatial/place/interior #{}=#{}", left.0, bay.0),
    );
    mush_sim::deployed::mark(tw.world_mut(), left, DeployedMark::field("site.beta", 3));
    let out = texts(&tw.run(GOD, &format!("@spatial/egress #{}", left.0)));
    assert!(
        out.contains("in field 3 on site.beta"),
        "@spatial/egress must refuse deployed unit: {out}"
    );
    assert!(matches!(
        tw.world()
            .module_state::<SpatialState>()
            .unwrap()
            .parent_of(left),
        SpatialParent::Interior { space, .. } if space == bay
    ));

    // 4. `@spatial/detach` refuses a deployed attached unit.
    mush_sim::deployed::clear(tw.world_mut(), left);
    ok(
        &mut tw,
        &format!("@spatial/place/attached #{}=#{},rack", left.0, right.0),
    );
    mush_sim::deployed::mark(
        tw.world_mut(),
        left,
        DeployedMark::new(56, "tacsim.arena.proving_ground"),
    );
    let out = texts(&tw.run(GOD, &format!("@spatial/detach #{}", left.0)));
    assert!(
        out.contains("deployed in arena match 56"),
        "@spatial/detach must refuse deployed unit: {out}"
    );
    assert!(matches!(
        tw.world()
            .module_state::<SpatialState>()
            .unwrap()
            .parent_of(left),
        SpatialParent::Attached { host, .. } if host == right
    ));

    // 5. `depart_ineligible_after_field_exit` excuses ONLY the carrier root's
    //    own IC-field mark during a pre-exit dry run; OOC arena match marks,
    //    deployed subtree children, and strict `depart_ineligible` all refuse.
    mush_sim::deployed::clear(tw.world_mut(), left);
    ok(
        &mut tw,
        &format!("@spatial/place/interior #{}=#{}", left.0, bay.0),
    );
    let origin = tw
        .world()
        .module_state::<SpatialState>()
        .unwrap()
        .domains
        .get(&domain)
        .unwrap()
        .presentation_location;
    let route = mush_sim::RouteDef::new(
        mush_core::CanonicalId::new("test_route").expect("route id"),
        (origin, dest),
        vec![mush_sim::LegDef::new(dest, 60).expect("valid leg")],
        mush_core::CanonicalId::new("drive.test").expect("drive class"),
        0,
    )
    .expect("valid route");
    // Root has OOC match mark: both strict and pre-exit dry run refuse.
    mush_sim::deployed::mark(
        tw.world_mut(),
        right,
        DeployedMark::new(57, "tacsim.arena.proving_ground"),
    );
    {
        let mut sink = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut sink,
            reg: &engine.registry,
            module: Some(smol_str::SmolStr::new(mush_sim::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        assert!(
            mush_sim::depart_ineligible(ctx.w, right, &route).is_some(),
            "strict depart_ineligible must refuse OOC match mark"
        );
        assert!(
            mush_sim::depart_ineligible_after_field_exit(ctx.w, right, &route).is_some(),
            "pre-exit dry run must still refuse OOC match mark"
        );
    }
    // Root has IC-field mark, no deployed children: strict refuses, pre-exit allows.
    mush_sim::deployed::mark(tw.world_mut(), right, DeployedMark::field("site.alpha", 1));
    {
        let mut sink = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut sink,
            reg: &engine.registry,
            module: Some(smol_str::SmolStr::new(mush_sim::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        assert!(
            mush_sim::depart_ineligible(ctx.w, right, &route).is_some(),
            "strict depart_ineligible must still refuse IC-field mark on root"
        );
        assert_eq!(
            mush_sim::depart_ineligible_after_field_exit(ctx.w, right, &route),
            None,
            "pre-exit dry run must excuse only the root carrier's own IC-field mark"
        );
    }
    // Subtree child inside bay also deployed (even with a field mark): pre-exit still refuses.
    mush_sim::deployed::mark(tw.world_mut(), left, DeployedMark::field("site.alpha", 1));
    {
        let mut sink = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut sink,
            reg: &engine.registry,
            module: Some(smol_str::SmolStr::new(mush_sim::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        assert!(
            mush_sim::depart_ineligible_after_field_exit(ctx.w, right, &route).is_some(),
            "pre-exit dry run must still refuse when a subtree child is deployed"
        );
    }
}
