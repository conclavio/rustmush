#![cfg(test)]

use std::time::Duration;

use mush_proto::RoomView;
use serde_json::json;

use super::super::super::voyage_strip::tests::recorded;
use super::*;

/// A room of the ship `hull`, as a look at it says.
fn aboard(hull: &str, docked: bool, port: Option<&str>) -> RoomView {
    let tacsim = json!({
        "mode": "interior", "hull_id": hull, "hull_name": "Salt Moth", "unit": "tacsim.unit.dray",
        "room": "bridge", "docked": docked, "settled_pad": false, "port": port
    });
    RoomView {
        id: "#201".into(),
        name: "Salt Moth - Bridge".to_owned(),
        zone: None,
        desc: "The bridge.".into(),
        contents: Vec::new(),
        exits: Vec::new(),
        ambient: [("tacsim".into(), tacsim)].into(),
    }
}

fn says(walk: &mut PortWalkState, ship: &Value) {
    walk.observe_port_trade(&json!({ "ship": ship }), Instant::now());
}

fn place(walk: &PortWalkState) -> String {
    walk.ship_place().expect("aboard").words(Instant::now()).0
}

#[test]
fn a_recorded_voyage_reads_so_with_no_line_of_text() {
    let mut walk = PortWalkState::new();
    assert!(walk.ship_place().is_none(), "ashore");
    walk.observe_room(&aboard("#411", true, Some("ceres_port")), None);
    // Until the answer comes the room says where she lies.
    assert_eq!(place(&walk), "Docked at Ceres Freeport");
    for (name, words) in [
        ("cleared", "Cleared for Stickney Yards"),
        ("held", "Held at Ceres Freeport, cleared for Stickney Yards"),
        (
            "on the first leg",
            "Under way for Stickney Yards · leg 1 of 2",
        ),
        (
            "on the second leg",
            "Under way for Stickney Yards · leg 2 of 2",
        ),
    ] {
        says(&mut walk, &recorded(name));
        assert_eq!(place(&walk), words, "{name}");
        assert_eq!(walk.is_flying(), name.ends_with("leg"), "{name}");
    }
    assert_eq!(walk.drain_trade_deltas(), [""; 0]);
    says(&mut walk, &recorded("docked"));
    assert_eq!(
        walk.drain_trade_deltas(),
        ["Docked at Stickney Yards (+ship/leave to step ashore)"]
    );
    // A look at the same berth is no second arrival.
    walk.observe_room(&aboard("#411", true, Some("stickney_port")), None);
    assert_eq!(walk.drain_trade_deltas(), [""; 0]);

    // A pad is no port to trade in.
    says(&mut walk, &recorded("on the first leg"));
    says(&mut walk, &recorded("on a pad"));
    assert_eq!(place(&walk), "Settled on the pad at Ahuna Flank");
    assert!(walk.settled_pad());
    assert_eq!(walk.drain_trade_deltas(), [""; 0]);
}

#[test]
fn a_ship_that_stopped_has_not_arrived_until_she_is_towed_in() {
    let mut walk = PortWalkState::new();
    walk.observe_room(&aboard("#411", false, None), None);
    assert_eq!(place(&walk), "Where she is: unknown");
    says(&mut walk, &recorded("on the first leg"));
    let mut stopped = recorded("stopped on the way");
    stopped["hull_id"] = json!("#411");
    says(&mut walk, &stopped);
    assert_eq!(place(&walk), "Stopped, at no port and on no passage");
    assert!(walk.is_flying());
    assert_eq!(walk.drain_trade_deltas(), [""; 0]);
    says(&mut walk, &recorded("docked"));
    assert_eq!(walk.drain_trade_deltas().len(), 1);
}

#[test]
fn the_strip_is_of_the_ship_that_the_player_is_aboard() {
    let mut walk = PortWalkState::new();
    let mut own = recorded("docked");
    own["hull_id"] = json!("#99");
    says(&mut walk, &own);
    walk.observe_room(&aboard("#411", false, None), None);
    assert_eq!(place(&walk), "Where she is: unknown");
    // An answer that was asked for ashore still has their own ship.
    says(&mut walk, &own);
    assert_eq!(place(&walk), "Where she is: unknown");
    assert!(walk.is_flying());
    assert_eq!(walk.drain_trade_deltas(), [""; 0]);
    says(&mut walk, &recorded("on the first leg"));
    assert_eq!(place(&walk), "Under way for Stickney Yards · leg 1 of 2");

    // From there they step over to a third one, which lies at another port than their own.
    let mut walk = PortWalkState::new();
    walk.observe_room(&aboard("#99", true, Some("stickney_port")), None);
    says(&mut walk, &own);
    walk.observe_room(&aboard("#411", true, Some("ceres_port")), None);
    assert_eq!(place(&walk), "Docked at Ceres Freeport");
    // Out of a ship in flight that is no arrival either.
    walk.observe_room(&aboard("#411", false, None), None);
    says(&mut walk, &recorded("on the first leg"));
    walk.observe_room(&aboard("#99", true, Some("stickney_port")), None);
    assert_eq!(place(&walk), "Docked at Stickney Yards");
    assert_eq!(walk.drain_trade_deltas(), [""; 0]);
}

#[test]
fn her_time_counts_down_and_she_is_asked_for_once_when_it_has_passed() {
    let mut walk = PortWalkState::new();
    walk.observe_room(&aboard("#411", false, None), None);
    let read = Instant::now();
    let ship = json!({ "ship": recorded("on the first leg") });
    walk.observe_port_trade(&ship, read);
    let after = |secs| read + Duration::from_secs(secs);
    assert_eq!(walk.voyage_tick(after(0)), (false, true));
    assert_eq!(walk.voyage_tick(after(0)), (false, false));
    assert_eq!(walk.voyage_tick(after(1)), (false, true));
    assert_eq!(walk.voyage_tick(after(82)), (false, true));
    assert_eq!(walk.voyage_tick(after(83)), (true, false));
    assert_eq!(walk.voyage_tick(after(900)), (false, false));
}
