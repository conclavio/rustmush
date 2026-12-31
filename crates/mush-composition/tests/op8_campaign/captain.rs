//! **A captain's own ship in an operation of theirs** (doc 53 Q-53-36, unit CL.45b). No player owns
//! a ship, so `@op/join` refused every one. The campaign asks the port who commands her now.

use mush_campaign::{CampaignStore, OperationId, UnitRef};
use mush_core::{GOD, ObjId};

use crate::driving_rig::{Rig, board, pilot, port_map, run};
use crate::rig::composed;

/// The units committed to the captain's operation, which is the first.
fn committed(rig: &Rig) -> Vec<ObjId> {
    let store = rig.tw.world().module_state::<CampaignStore>();
    let doc = store.and_then(|store| store.operation(OperationId(1)));
    let units = doc.expect("the operation").runtime.participants.iter();
    units.map(|p| p.unit).map(|UnitRef(unit)| unit).collect()
}

/// By charter and by title alike: the captain commits her and reads her stations in the muster, a
/// stranger can do neither, and whoever holds her title next reads the plan and takes her out.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_captain_commits_their_own_ship_and_the_next_one_withdraws_her() {
    let mut rig = composed();
    let [ann, sid] = [("Ann", 91), ("Sid", 92)].map(|(name, seed)| pilot(&mut rig, name, seed));
    let out = run(&mut rig.tw, ann, "+coop/enroll Brine Moth");
    assert!(out.contains("now the Brine Moth"), "{out}");
    let chartered = tacsim::port::live_charter(rig.tw.world(), ann).expect("a charter");
    let chartered = chartered.hull;
    // Another hull of the same pool is Ann's by title.
    let hulls = port_map(&rig.tw, "ceres_port").hulls;
    let mut idle = hulls.iter().map(|row| ObjId(row.hull));
    let titled = idle.rfind(|hull| *hull != chartered).expect("a hull");
    let give = |rig: &mut Rig, to: ObjId| {
        run(&mut rig.tw, GOD, &format!("@asset/transfer {titled}={to}"));
        assert_eq!(tacsim::port::helm_holder(rig.tw.world(), titled), Some(to));
    };

    let out = run(&mut rig.tw, ann, "@op/declare hold the lane");
    assert!(out.contains("Operation op1 declared"), "{out}");
    let refused = run(&mut rig.tw, ann, &format!("@op/join op1={titled}"));
    assert!(refused.contains("Permission denied."), "{refused}");
    give(&mut rig, ann);
    for hull in [chartered, titled] {
        // The clients offer her by this flag (doc 53 unit CL.58).
        let asked = serde_json::json!({ "sections": ["hulls"], "hull_id": hull.to_string() });
        let feed = tacsim::port_fleet_feed::PORT_FLEET_FEED;
        let fleet = crate::support::pull_feed(&mut rig.tw, ann, feed, asked);
        assert_eq!(fleet["hulls"]["rows"][0]["is_captain"], true, "{fleet}");
        run(&mut rig.tw, ann, &format!("@op/join op1={hull}"));
    }
    assert_eq!(committed(&rig), [chartered, titled]);
    // A ship has a station once her captain gives it to somebody.
    let muster = run(&mut rig.tw, ann, "+muster op1");
    assert!(
        muster.contains("(your units have no station yet)"),
        "{muster}"
    );
    board(&mut rig, ann);
    run(&mut rig.tw, ann, "+helm/station command");
    let muster = run(&mut rig.tw, ann, "+muster op1");
    let place = "  Brine Moth `command` — a player character";
    assert!(muster.contains(place), "{muster}");

    // Sid has no part in it, until the ship is theirs.
    let withdraw = format!("@op/withdraw op1={titled}");
    let hidden = run(&mut rig.tw, sid, &withdraw);
    assert!(hidden.contains("No such operation."), "{hidden}");
    give(&mut rig, sid);
    let plan = run(&mut rig.tw, sid, "@op/full op1");
    assert!(plan.contains("Objective: hold the lane."), "{plan}");
    let muster = run(&mut rig.tw, sid, "+muster op1");
    assert!(
        muster.contains("(your units have no station yet)"),
        "{muster}"
    );
    run(&mut rig.tw, sid, &withdraw);
    assert_eq!(committed(&rig), [chartered]);
    let hidden = run(&mut rig.tw, sid, "+muster op1");
    assert!(hidden.contains("No such operation."), "{hidden}");
}
