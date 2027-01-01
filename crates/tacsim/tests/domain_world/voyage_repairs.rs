//! The repairs of doc 55 §6: the fuel that a ship keeps for maneuvers (R1).

use super::coast::to_buy;
use super::*;

const DAY: i64 = 86_400;

/// Type `line`, which files a departure, land its burn and launch her. The plan that she flies.
fn away(rig: &mut Rig, pilot: ObjId, hull: ObjId, line: &str) -> tacsim::port::PendingVoyage {
    let (out, queued) = undock(rig, pilot, line);
    let filed = voyage(&rig.tw, hull).and_then(|v| v.pending).expect(&out);
    land_all(rig, &queued);
    let _ = fire_quietly(rig);
    filed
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
