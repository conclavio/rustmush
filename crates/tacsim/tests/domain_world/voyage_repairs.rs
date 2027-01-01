//! The repairs of doc 55 §6: the fuel that a ship keeps for maneuvers (R1), and the stop at Kirkwood that a
//! direct trip does not owe (R2).

use super::coast::to_buy;
use super::*;

const DAY: i64 = 86_400;

fn book(rig: &Rig) -> &tacsim::space::SpaceBubbleBook {
    rig.tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>()
        .expect("SpaceBubbleBook")
}

/// Type `line`, which files a departure, land its burn and launch her. The plan that she flies.
fn away(rig: &mut Rig, pilot: ObjId, hull: ObjId, line: &str) -> tacsim::port::PendingVoyage {
    let (out, queued) = undock(rig, pilot, line);
    let filed = voyage(&rig.tw, hull).and_then(|v| v.pending).expect(&out);
    land_all(rig, &queued);
    let _ = fire_quietly(rig);
    filed
}

fn leave_the_route(rig: &mut Rig, pilot: ObjId) {
    let said = run(&mut rig.tw, pilot, "+helm/decouple");
    assert!(said.contains("Decoupled from corridor leg"), "{said}");
}

/// Type `+helm/autopilot <to>` and land what it takes from her hold.
fn go_on_to(rig: &mut Rig, pilot: ObjId, to: &str) -> String {
    let said = run(&mut rig.tw, pilot, &format!("+helm/autopilot {to}"));
    assert!(said.contains("Autopilot engaged for"), "{to}: {said}");
    let burn = drain_space_and_industry(&mut rig.tw);
    land_quietly(rig, &burn);
    said
}

/// Whether customs wait for `hull` on the way that she flies.
fn owes_the_stop(rig: &Rig, hull: ObjId) -> bool {
    let flown = journey(&rig.tw, hull).expect("her journey");
    flown.route().legs().iter().any(|leg| leg.is_interdicted())
}

/// **R1: a captain who buys what the refusal says can slow down for customs at Kirkwood.**
#[test]
fn a_ship_that_buys_what_she_is_told_can_stop_for_customs() {
    use tacsim::space::PicketInspectionStatus;
    let (mut rig, pilot, row) = aboard_with_load(3_600, 0, 60);
    let hull = ObjId(row.hull);
    let hold = hold_vault(&rig.tw, &row);
    let line = "+ship/undock stickney via=kirkwood";
    let (out, _) = undock(&mut rig, pilot, line);
    let fuel = to_buy(&out, "t of reaction mass").expect(&out);
    seed_pool(&mut rig, hold, "propellant", fuel, LotId(980));
    let filed = away(&mut rig, pilot, hull, line);
    assert_eq!(filed.plan.burn_t + 1, fuel, "{out}");
    assert_eq!(pool(&mut rig.tw, hold, "propellant"), 1, "for maneuvers");
    let due = filed.plan.depart_ic + i64::from(filed.plan.legs[0].secs);
    let _ = to_ic(&mut rig, due);
    assert_eq!(
        picket_status(&rig.tw, hull),
        Some(PicketInspectionStatus::AwaitingHeaveTo)
    );
    let brake = run(&mut rig.tw, pilot, "+helm/thrust 200 -1000 0 0");
    assert!(brake.contains("Helm thrust set"), "{brake}");
    let burn = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &burn);
    for _ in 0..6 {
        let (_, submits) = one_second(&mut rig, pilot);
        land_quietly(&mut rig, &submits);
    }
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 0");
    let burn = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &burn);
    let ruled = customs_ruling(&mut rig, pilot, "+helm/submit");
    assert_eq!(
        picket_status(&rig.tw, hull),
        Some(PicketInspectionStatus::Cleared),
        "{ruled}"
    );
}

/// **R1: what nobody used is still aboard when she arrives**, and it counts for the next departure: the port
/// asks for the burn alone on top of it.
#[test]
fn the_tonne_that_she_kept_is_aboard_when_she_arrives() {
    let (mut rig, pilot, row) = aboard_with_load(3_600, 0, 60);
    let hull = ObjId(row.hull);
    let hold = hold_vault(&rig.tw, &row);
    let (out, _) = undock(&mut rig, pilot, "+ship/undock stickney");
    let fuel = to_buy(&out, "t of reaction mass").expect(&out);
    seed_pool(&mut rig, hold, "propellant", fuel, LotId(980));
    let filed = away(&mut rig, pilot, hull, "+ship/undock stickney");
    let _ = to_ic(&mut rig, filed.plan.depart_ic + filed.plan.total_s + DAY);
    let berth = tacsim::port::ship::berth_of(rig.tw.world(), hull);
    assert!(
        matches!(berth, tacsim::port::ship::Berth::Docked { .. }),
        "{berth:?}"
    );
    assert_eq!(pool(&mut rig.tw, hold, "propellant"), 1);
    let ask = serde_json::json!({ "to": "ceres" });
    let home = super::passage_feed::feed_passage(&mut rig, pilot, ask)["passage"].clone();
    assert_eq!(home["tank_t"], 1, "{home}");
    assert_eq!(home["tank_short_t"], home["burn_t"], "{home}");
}

/// **R2: a trip that left on the direct lane owes no stop at Kirkwood when it goes back onto it.** One that left
/// for Kirkwood still does, by way of a mining cluster too, and stops there.
#[test]
fn only_a_trip_that_left_for_kirkwood_owes_its_stop() {
    let out_on = |line: &str| {
        let (mut rig, pilot, row) = aboard_with_load(3_600, 80, 60);
        let hull = ObjId(row.hull);
        let filed = away(&mut rig, pilot, hull, line);
        let _ = to_ic(&mut rig, filed.plan.depart_ic + 6 * 3_600);
        leave_the_route(&mut rig, pilot);
        (rig, pilot, hull)
    };
    let (mut rig, pilot, hull) = out_on("+ship/undock stickney");
    let _ = go_on_to(&mut rig, pilot, "stickney");
    assert!(!owes_the_stop(&rig, hull), "she left on the direct lane");

    let (mut rig, pilot, hull) = out_on("+ship/undock stickney via=kirkwood");
    let _ = go_on_to(&mut rig, pilot, "stickney");
    assert!(owes_the_stop(&rig, hull), "she left for Kirkwood");
    leave_the_route(&mut rig, pilot);
    let _ = go_on_to(&mut rig, pilot, "ceres_halo");
    let arrives = book(&rig).free_flights[&hull]
        .cluster_arrival_ic_s
        .expect("an arrival");
    let _ = to_ic(&mut rig, arrives + 3_600);
    let opened = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &opened);
    assert!(book(&rig).cluster_sessions.contains_key(&hull));
    let _ = go_on_to(&mut rig, pilot, "stickney");
    assert!(owes_the_stop(&rig, hull), "a cluster is no way around it");
    let due = journey(&rig.tw, hull).and_then(|j| j.leg_due_at(0));
    let _ = to_ic(&mut rig, due.expect("the end of her first leg"));
    assert!(picket_status(&rig.tw, hull).is_some(), "customs stop her");
}
