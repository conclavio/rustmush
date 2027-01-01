//! Doc 55 repair R4 (owner, 2026-12-31): a ship whose crew is gone flies on to a belt or a body and waits
//! there, or stays at the one where she lies. At a body she is held without fuel with her crew aboard too.

use super::*;

const DAY: i64 = 86_400;

/// How a crew goes.
#[derive(Clone, Copy, Debug)]
enum Gone {
    /// The link is lost for longer than the grace.
    LinkLost,
    Quit,
}

const WAYS: [Gone; 2] = [Gone::LinkLost, Gone::Quit];
const PLACES: [&str; 2] = ["pallas_inclined_belt", "europa"];

fn book(rig: &Rig) -> &tacsim::space::SpaceBubbleBook {
    rig.tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>()
        .expect("SpaceBubbleBook")
}

fn arrival_of(rig: &Rig, hull: ObjId) -> Option<i64> {
    book(rig).free_flight_for_hull(hull)?.cluster_arrival_ic_s
}

/// A ship on her way to `to`, in a world whose bodies move, on the clock of the live game.
fn bound_for(to: &str) -> (Rig, ObjId, ObjId) {
    let rig = stocked_with(Roster {
        sky_rate: 1_000,
        ..Roster::default()
    });
    let (mut rig, pilot, hull) = prospector_bound_for_in(rig, to, "Waiter", 78, 0);
    set_rate(&mut rig.tw, 24);
    assert!(arrival_of(&rig, hull).is_some(), "under way to {to}");
    (rig, pilot, hull)
}

/// The crew of one goes, and the grace is over.
fn leaves(rig: &mut Rig, who: ObjId, how: Gone) {
    let reason = match how {
        Gone::LinkLost => mush_core::DisconnectKind::Lost,
        Gone::Quit => mush_core::DisconnectKind::Quit,
    };
    let conns: Vec<u64> = (1..=64)
        .filter(|conn| rig.tw.engine().actor_of(*conn) == Some(who))
        .collect();
    assert!(!conns.is_empty(), "{who} holds a connection");
    for conn in conns {
        let mut out = mush_core::Outbox::new();
        let mut fx = mush_core::Effects::new();
        let down = mush_core::Inbound::ConnDown {
            conn,
            actor: who,
            reason,
        };
        rig.tw.engine_mut().step(down, &mut out, &mut fx);
    }
    if matches!(how, Gone::LinkLost) {
        let over = rig.tw.world().now() + tacsim::space::SPACE_LINKDEAD_GRACE_WALL_S + 1;
        fire_at(rig, over);
        end_session(rig, who);
    }
    for _ in 0..4 {
        let next = rig.tw.world().now() + 1;
        fire_at(rig, next);
    }
    assert!(
        linkdead_of(&rig.tw, hull_of(rig, who)).is_some_and(|gone| gone.backup_has_helm()),
        "{how:?}: nobody of her crew has a link"
    );
}

fn hull_of(rig: &Rig, who: ObjId) -> ObjId {
    tacsim::port::live_charter(rig.tw.world(), who)
        .expect("her charter")
        .hull
}

/// Go on to the IC second `to`, in steps of half a real day at most.
fn pass_to(rig: &mut Rig, to: i64) {
    while ic_now(&rig.tw) < to {
        let next = (ic_now(&rig.tw) + 12 * 3_600 * 24).min(to);
        let _ = to_ic(rig, next);
    }
}

/// What is in the tank and the locker.
fn stock(rig: &mut Rig, hull: ObjId) -> (u64, u64) {
    let row = port_map(&rig.tw, "ceres_port")
        .hulls
        .into_iter()
        .find(|row| row.hull == hull.0)
        .expect("her row");
    let hold = hold_vault(&rig.tw, &row);
    (
        pool(&mut rig.tw, hold, "propellant"),
        pool(&mut rig.tw, hold, "provisions"),
    )
}

/// How far she is from `place`, km: none for a belt whose visit is open.
fn strays_km(rig: &Rig, hull: ObjId, place: &str) -> Option<i64> {
    if book(rig).cluster_sessions.contains_key(&hull) {
        return Some(0);
    }
    let flight = book(rig).free_flight_for_hull(hull)?;
    let pack = load_pack(LANE_JSON).expect("the lane");
    let config = tacsim::EphemerisConfig {
        rate: 1_000,
        ..tacsim::EphemerisConfig::default()
    };
    let sky = Sky::from_pack(&pack, &config);
    let at = sky.position_km(&cid(place), flight.last_ic_s)?;
    let at = [at.x, at.y, at.z].into_iter();
    at.zip(flight.pos_km).map(|(a, b)| (a - b).abs()).max()
}

/// **On her way**: with nobody linked she flies on, is there at the hour that she was to be there, and is still
/// there three real days later. Nothing leaves her tank or her locker.
#[test]
fn a_ship_whose_crew_goes_on_the_way_flies_on_and_waits_there() {
    for to in PLACES {
        for how in WAYS {
            let (mut rig, pilot, hull) = bound_for(to);
            let arrives = arrival_of(&rig, hull).expect("an arrival");
            let had = stock(&mut rig, hull);
            leaves(&mut rig, pilot, how);
            assert_eq!(arrival_of(&rig, hull), Some(arrives), "{to}, {how:?}");
            pass_to(&mut rig, arrives - DAY);
            assert_eq!(arrival_of(&rig, hull), Some(arrives), "{to}, {how:?}");
            pass_to(&mut rig, arrives + 240);
            assert_eq!(arrival_of(&rig, hull), None, "{to}, {how:?}: she is there");
            assert_eq!(strays_km(&rig, hull, to), Some(0), "{to}, {how:?}");
            pass_to(&mut rig, arrives + 72 * 3_600 * 24);
            assert_eq!(strays_km(&rig, hull, to), Some(0), "{to}, {how:?}");
            assert_eq!(stock(&mut rig, hull), had, "{to}, {how:?}");
        }
    }
}

/// **Already there**: she stays, and is held. A restart of the server changes nothing.
#[test]
fn a_ship_whose_crew_goes_at_the_place_stays_there_through_a_restart() {
    for to in PLACES {
        for how in WAYS {
            let (mut rig, pilot, hull) = bound_for(to);
            let arrives = arrival_of(&rig, hull).expect("an arrival");
            pass_to(&mut rig, arrives + 240);
            let had = stock(&mut rig, hull);
            leaves(&mut rig, pilot, how);
            let there = strays_km(&rig, hull, to);
            assert!(there.is_some(), "{to}, {how:?}: she is on no way home");
            pass_to(&mut rig, arrives + 30 * 3_600 * 24);
            let roster = Roster {
                sky_rate: 1_000,
                ..Roster::default()
            };
            let mut rig = reboot_with(rig, roster);
            pass_to(&mut rig, arrives + 72 * 3_600 * 24);
            assert_eq!(strays_km(&rig, hull, to), there, "{to}, {how:?}");
            assert_eq!(stock(&mut rig, hull), had, "{to}, {how:?}");
        }
    }
}

/// **Somebody is back.** On the way the same flight goes on, with nothing paid again. At a belt the seven days
/// begin anew at that moment, and then the visit closes as for any ship. At a body she stays.
#[test]
fn with_somebody_back_the_rules_of_a_crewed_ship_apply() {
    for to in PLACES {
        for how in WAYS {
            let (mut rig, pilot, hull) = bound_for(to);
            let arrives = arrival_of(&rig, hull).expect("an arrival");
            let had = stock(&mut rig, hull);
            leaves(&mut rig, pilot, how);
            let on_the_way = ic_now(&rig.tw) + 2 * 3_600 * 24;
            pass_to(&mut rig, on_the_way);
            let _ = rig.tw.connect(pilot);
            assert!(linkdead_of(&rig.tw, hull).is_none(), "{to}, {how:?}");
            assert_eq!(arrival_of(&rig, hull), Some(arrives), "{to}, {how:?}");
            let frame = query_space_panel(&mut rig.tw, pilot, tacsim::space::SPACE_COCKPIT_FEED);
            assert_ne!(frame["bridge"]["autopilot"], serde_json::Value::Null);

            leaves(&mut rig, pilot, how);
            pass_to(&mut rig, arrives + 24 * 3_600 * 24);
            let _ = rig.tw.connect(pilot);
            let back = ic_now(&rig.tw);
            pass_to(&mut rig, back + 2_400);
            assert_eq!(strays_km(&rig, hull, to), Some(0), "{to}, {how:?}");
            if to == "europa" {
                pass_to(&mut rig, back + 9 * DAY);
                assert_eq!(strays_km(&rig, hull, to), Some(0), "{to}, {how:?}");
            } else {
                pass_to(&mut rig, back + 7 * DAY - 3_600);
                assert!(book(&rig).cluster_sessions.contains_key(&hull));
                pass_to(&mut rig, back + 7 * DAY + 3_600);
                assert!(!book(&rig).cluster_sessions.contains_key(&hull));
            }
            assert_eq!(stock(&mut rig, hull), had, "{to}, {how:?}");
        }
    }
}

/// **A restart with her crew linked** leaves no record of a lost link. She is held all the same until they are back.
#[test]
fn a_restart_that_drops_her_crew_holds_her_too() {
    for to in PLACES {
        let (mut rig, pilot, hull) = bound_for(to);
        let arrives = arrival_of(&rig, hull).expect("an arrival");
        pass_to(&mut rig, arrives + 240);
        let there = strays_km(&rig, hull, to);
        let roster = Roster {
            sky_rate: 1_000,
            ..Roster::default()
        };
        let mut rig = reboot_with(rig, roster);
        assert!(!rig.tw.world().is_connected(pilot), "nobody is back yet");
        pass_to(&mut rig, arrives + 24 * 3_600 * 24);
        assert_eq!(strays_km(&rig, hull, to), there, "{to}");
        let _ = rig.tw.connect(pilot);
        let back = ic_now(&rig.tw);
        pass_to(&mut rig, back + 2_400);
        assert_eq!(strays_km(&rig, hull, to), Some(0), "{to}");
    }
}

/// **What stays as it was.** A burn by hand takes her away from a body, and then the backup mind flies her. A
/// flight whose debit never lands is cut, and then it does too.
#[test]
fn a_ship_flown_by_hand_or_cut_short_is_the_backup_minds() {
    use tacsim::space::BackupAct;
    let (mut rig, pilot, hull) = bound_for("europa");
    let arrives = arrival_of(&rig, hull).expect("an arrival");
    pass_to(&mut rig, arrives + 240);
    let burned = run(&mut rig.tw, pilot, "+helm/burn 5,ahead 60 force");
    assert!(burned.contains("Timed burn engaged"), "{burned}");
    let burn = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &burn);
    leaves(&mut rig, pilot, Gone::LinkLost);
    let act = linkdead_of(&rig.tw, hull).map(|gone| gone.backup_act);
    assert!(
        matches!(
            act,
            Some(BackupAct::MakingForPort | BackupAct::HoldingForRetrieval)
        ),
        "{act:?}"
    );

    let (mut rig, pilot, hull) = bound_for("pallas_inclined_belt");
    let arrives = arrival_of(&rig, hull).expect("an arrival");
    pass_to(&mut rig, arrives + 240);
    let _ = run(&mut rig.tw, pilot, "+helm/autopilot ceres_halo");
    assert!(arrival_of(&rig, hull).is_some());
    // The debit is lost, and every time that the server asks for it again.
    let _ = drain(&mut rig.tw);
    for _ in 0..40 {
        let next = rig.tw.world().now() + 1;
        rig.tw.set_now(next);
        let _ = rig.tw.fire_due(next * 1_000);
        let _ = drain(&mut rig.tw);
    }
    assert_eq!(arrival_of(&rig, hull), None, "the flight is cut");
    leaves(&mut rig, pilot, Gone::LinkLost);
    let act = linkdead_of(&rig.tw, hull).map(|gone| gone.backup_act);
    assert!(
        !matches!(act, Some(BackupAct::FlyingOn | BackupAct::Waiting)),
        "{act:?}"
    );
}

/// **With her crew aboard she keeps her place at a body as well**, so a crew that goes and comes back changes
/// neither her place nor her velocity.
#[test]
fn a_crewed_ship_at_a_body_does_not_drift() {
    let (mut rig, pilot, hull) = bound_for("europa");
    let arrives = arrival_of(&rig, hull).expect("an arrival");
    pass_to(&mut rig, arrives + 240);
    let had = stock(&mut rig, hull);
    pass_to(&mut rig, arrives + 9 * DAY);
    assert!(rig.tw.world().is_connected(pilot), "she is aboard");
    assert_eq!(strays_km(&rig, hull, "europa"), Some(0));
    let moves = book(&rig).free_flights[&hull].vel_mps;
    leaves(&mut rig, pilot, Gone::Quit);
    let changed = |rig: &Rig| {
        let now = book(rig).free_flights[&hull].vel_mps.into_iter();
        now.zip(moves).map(|(a, b)| (a - b).abs()).max()
    };
    // Europa herself goes round Jupiter: a few seconds change little.
    assert!(changed(&rig) < Some(50), "{:?}", changed(&rig));
    assert_eq!(strays_km(&rig, hull, "europa"), Some(0));
    assert_eq!(stock(&mut rig, hull), had);
}

/// **A visit that closed**: her crew idled at the belt for seven days and then goes. She waits at the body that
/// the belt goes with, and no mind takes her home.
#[test]
fn a_ship_whose_visit_to_a_belt_has_closed_waits_too() {
    for how in WAYS {
        let (mut rig, pilot, hull) = bound_for("pallas_inclined_belt");
        let arrives = arrival_of(&rig, hull).expect("an arrival");
        pass_to(&mut rig, arrives + 240);
        pass_to(&mut rig, arrives + 7 * DAY + 3_600);
        assert!(!book(&rig).cluster_sessions.contains_key(&hull), "{how:?}");
        let near = book(&rig).free_flights[&hull].target_place.to_string();
        let had = stock(&mut rig, hull);
        leaves(&mut rig, pilot, how);
        let act = linkdead_of(&rig.tw, hull).map(|gone| gone.backup_act);
        assert_eq!(act, Some(tacsim::space::BackupAct::Waiting), "{how:?}");
        pass_to(&mut rig, arrives + 72 * 3_600 * 24);
        assert_eq!(strays_km(&rig, hull, &near), Some(0), "{how:?}");
        assert_eq!(stock(&mut rig, hull), had, "{how:?}");
    }
}

/// **The way to a body is paid for once, and so is the way back.** What she paid to get there is flown when she
/// arrives: the flight home takes its whole burn from her tank, however long she waited.
#[test]
fn the_way_back_from_a_body_is_paid_in_full() {
    for waits in [0, 3 * DAY] {
        let (mut rig, pilot, hull) = bound_for("europa");
        let arrives = arrival_of(&rig, hull).expect("an arrival");
        assert!(book(&rig).free_flights[&hull].prepaid_unflown_t > 0);
        pass_to(&mut rig, arrives + 240 + waits);
        let (tank, _) = stock(&mut rig, hull);
        let row = port_map(&rig.tw, "ceres_port").hulls.into_iter();
        let row = row
            .into_iter()
            .find(|row| row.hull == hull.0)
            .expect("her row");
        let hold = hold_vault(&rig.tw, &row);
        seed_pool(&mut rig, hold, "propellant", 80 - tank, LotId(981));
        let said = run(&mut rig.tw, pilot, "+helm/autopilot ceres");
        assert!(said.contains("Autopilot engaged for"), "{said}");
        let burn = drain_space_and_industry(&mut rig.tw);
        land_quietly(&mut rig, &burn);
        let flown = voyage(&rig.tw, hull).and_then(|voyage| voyage.departed);
        let takes = flown.and_then(|flown| flown.plan).expect("a plan").burn_t;
        assert_eq!(stock(&mut rig, hull).0, 80 - takes, "{said}");
    }
}
