//! **The gates of a ship and of her sailing plan in `port.fleet`, held to `+ship`** (doc 53 unit
//! CL.21).
//!
//! **Seeds**: a hold's cargo, fuel and stores.

use std::collections::BTreeSet;

use mush_core::{GOD, ObjId};
use serde_json::{Value, json};

use crate::driving_rig::{
    Rig, board, cid, fire, land_quietly, load, prospector, run, station_room, stocked, teleport,
};
use crate::gate_names::is_gate;

/// Every gate: its name, which is its path in the frame without `rows`, the command behind it, and the
/// words with which that is taken. In the command `{id}` is the step, and `{place}` the last place that
/// it may move to. They stand in the order in which the story can take them.
pub(crate) const GATES: [(&str, &str, &str); 8] = [
    (
        "port.fleet/hulls/can_board",
        "+ship/board",
        "You cycle the lock into the",
    ),
    (
        "port.fleet/hulls/may_set_posture",
        "+ship/posture guard",
        "now holds GUARD",
    ),
    (
        "port.fleet/hulls/can_leave",
        "+ship/leave",
        "You cycle the lock out into",
    ),
    (
        "port.fleet/hulls/orders_plan/can_pause",
        "+ship/order pause",
        "The sailing plan is paused",
    ),
    (
        "port.fleet/hulls/orders_plan/can_resume",
        "+ship/order resume",
        "The sailing plan runs again",
    ),
    (
        "port.fleet/hulls/orders_plan/steps/can_move",
        "+ship/order move {id}={place}",
        "moves to place",
    ),
    (
        "port.fleet/hulls/orders_plan/steps/can_skip",
        "+ship/order skip {id}",
        "will be passed over",
    ),
    (
        "port.fleet/hulls/orders_plan/steps/can_strike",
        "+ship/order del {id}",
        "is struck from the sailing plan",
    ),
];

/// Every gate in `v`, by its name in [`GATES`], with the object that it stands in.
fn find_gates<'a>(v: &'a Value, at: &str, found: &mut Vec<(String, &'a Value)>) {
    match v {
        Value::Array(items) => {
            for item in items {
                find_gates(item, at, found);
            }
        }
        Value::Object(fields) => {
            for (key, inner) in fields {
                if key == "rows" {
                    find_gates(inner, at, found);
                    continue;
                }
                let path = format!("{at}/{key}");
                if is_gate(key) {
                    found.push((path, v));
                } else {
                    find_gates(inner, &path, found);
                }
            }
        }
        _ => {}
    }
}

fn gates(frame: &Value) -> Vec<(String, &Value)> {
    let mut found = Vec::new();
    let feed = frame["schema"]["id"].as_str().expect("a feed");
    find_gates(frame, feed, &mut found);
    found
}

/// The reason beside `gate` in `row`, none when it is open.
fn blocked<'a>(gate: &str, row: &'a Value) -> Option<&'a str> {
    let (_, key) = gate.rsplit_once('/').expect("a path");
    let (_, act) = key.split_once('_').expect("can_ or may_");
    let why = row[format!("{act}_blocked_text")].as_str();
    assert_eq!(row[key], json!(why.is_none()), "{gate}: {row}");
    why
}

/// What the player types for a gate of `row`.
fn typed(command: &str, row: &Value) -> String {
    // A step that may not move says no place. It is refused the one it has.
    let place = [&row["move_max"], &row["position"]];
    let place = place.into_iter().find(|place| !place.is_null());
    command
        .replace("{id}", &row["id"].to_string())
        .replace("{place}", &place.unwrap_or(&Value::Null).to_string())
}

/// The ships of `who`, with the finished steps of their plans.
fn ships(rig: &mut Rig, who: ObjId) -> Value {
    let asked = json!({ "sections": ["hulls"], "include_completed_orders": true });
    crate::support::pull_feed(
        &mut rig.tw,
        who,
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        asked,
    )
}

/// **What the feed says no to, the command refuses with the same words**, and no refusal changes
/// what the feed says. **What it says yes to is taken**: each gate once in a story, in the order of
/// [`GATES`], since it changes the world. `held` has each gate that was seen shut and open.
fn hold_to_the_commands(rig: &mut Rig, who: ObjId, held: &mut BTreeSet<(&'static str, bool)>) {
    // The forecasts are worked out for so many questions at once, and one more in two seconds.
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 16);
    let shown = ships(rig, who);
    for (gate, command, _) in &GATES {
        for (path, row) in gates(&shown) {
            let Some(why) = blocked(&path, row).filter(|_| path == *gate) else {
                continue;
            };
            let line = typed(command, row);
            assert_eq!(run(&mut rig.tw, who, &line).trim(), why, "{line}");
            held.insert((gate, false));
        }
    }
    assert_eq!(ships(rig, who), shown, "a refusal changed something");
    for (gate, command, taken) in &GATES {
        let shown = ships(rig, who);
        let open = gates(&shown)
            .into_iter()
            .find(|(path, row)| path == gate && blocked(path, row).is_none());
        let Some((_, row)) = open.filter(|_| !held.contains(&(*gate, true))) else {
            continue;
        };
        let line = typed(command, row);
        let said = run(&mut rig.tw, who, &line);
        assert!(said.contains(taken), "{line}: {said}");
        held.insert((gate, true));
    }
}

/// **Every gate of a ship and of her plan is the answer of its command** (doc 53c §3, rule 3), at each
/// turn of a captain's day: ashore in her port, out of reach, at the gallery, aboard, cleared and under
/// way.
#[test]
fn port_feed_gates_match_the_commands() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 60, 20, 98_600);
    let [exchange, bar, gallery] = [
        "room.c07_exchange",
        "room.c10_slack_line",
        "room.c01_berth_gallery",
    ]
    .map(|room| station_room(&rig.tw, "ceres_port", room));
    let order = |rig: &mut Rig, line: &str| {
        let said = run(&mut rig.tw, captain, &format!("+ship/order {line}"));
        assert!(!said.contains("Usage"), "{line}: {said}");
        said
    };
    let mut held = BTreeSet::new();
    let mut check = |rig: &mut Rig| hold_to_the_commands(rig, captain, &mut held);

    // Ashore in her port the plan is hers to amend, and the lock is elsewhere.
    teleport(&mut rig.tw, captain, exchange);
    for step in ["sell metals 1", "stop", "depart stickney at=+2h", "stop"] {
        let said = order(&mut rig, step);
        assert!(said.contains("filed"), "{said}");
    }
    // What her sale would do is the board's to tell, so it is told in that port alone (Q-53-10).
    for (room, told) in [(bar, false), (exchange, true)] {
        teleport(&mut rig.tw, captain, room);
        let shown = ships(&mut rig, captain);
        let sale = &shown["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][0];
        assert_eq!(sale["forecast"].is_object(), told, "{sale}");
    }
    check(&mut rig);
    // One step is passed over now, and not again.
    check(&mut rig);
    // The places that a step may move to are the only ones.
    let step =
        ships(&mut rig, captain)["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][0].clone();
    assert_eq!([&step["move_min"], &step["move_max"]], [1, 3], "{step}");
    let said = order(&mut rig, &format!("move {}=1", step["id"]));
    assert!(said.contains("moves to place 1"), "{said}");
    let said = run(
        &mut rig.tw,
        captain,
        &format!("+ship/order move {}=4", step["id"]),
    );
    assert!(said.contains("Usage"), "{said}");
    // Out of the port's reach nothing is taken.
    teleport(&mut rig.tw, captain, bar);
    check(&mut rig);
    // At the gallery she boards, sets the posture and leaves again.
    teleport(&mut rig.tw, captain, gallery);
    check(&mut rig);
    board(&mut rig, captain);
    check(&mut rig);

    // A guest with a ship of their own is aboard another's. The way out is hers, and not theirs.
    let (guest, own) = prospector(&mut rig, "Guest", 302, "Tally Moth");
    let airlock = row.rooms[&cid("airlock")];
    let said = [
        format!("@behavior/add #{}=sim.participant", guest.0),
        format!("@spatial/place/interior #{}=#{airlock},berths", guest.0),
    ]
    .map(|line| run(&mut rig.tw, GOD, &line));
    assert!(said[1].contains("Placed"), "{said:?}");
    let theirs = ships(&mut rig, guest);
    assert_eq!(theirs["hulls"]["total"], 1, "{theirs}");
    let theirs = &theirs["hulls"]["rows"][0];
    assert_eq!(theirs["hull_id"], ObjId(own.hull).to_string());
    assert_eq!(theirs["can_leave"], false);
    assert_eq!(
        theirs["leave_blocked_text"],
        "You are aboard the Quiet Finch."
    );
    let said = run(&mut rig.tw, guest, "+ship/leave");
    assert!(said.contains("You cycle the lock out into"), "{said}");

    // Her departure is at the counter: neither it nor what stands before it moves.
    let _ = order(&mut rig, "clear");
    let _ = (order(&mut rig, "stop"), order(&mut rig, "depart stickney"));
    let first =
        ships(&mut rig, captain)["hulls"]["rows"][0]["orders_plan"]["cursor_step_id"].clone();
    let _ = order(&mut rig, &format!("skip {first}"));
    let (_, burn) = fire(&mut rig);
    let shown = ships(&mut rig, captain);
    let plan = &shown["hulls"]["rows"][0]["orders_plan"];
    assert!(plan["inflight"].is_object(), "{plan}");
    let finished = &plan["steps"]["rows"][1];
    assert_eq!(finished["state"], "skipped", "{plan}");
    let why = finished["move_blocked_text"].as_str().expect("a reason");
    assert!(why.contains("cannot go ahead of order"), "{why}");
    check(&mut rig);
    // What she trades after it is another port's: neither the feed nor `+ship/plan` counts it here.
    let _ = order(&mut rig, "sell metals all");
    let shown = ships(&mut rig, captain);
    let sale = &shown["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][1];
    assert_eq!(sale["what"]["kind"], "sell", "{sale}");
    assert_eq!(sale["forecast"], Value::Null, "{sale}");
    assert_eq!([&sale["move_min"], &sale["move_max"]], [3, 3], "{sale}");
    let said = run(&mut rig.tw, captain, "+ship/plan");
    let there = format!(
        "Order {} runs at Stickney Yards; it is planned there.",
        sale["id"]
    );
    assert!(said.contains(&there), "{there}: {said}");

    // Under way nothing crosses the lock.
    land_quietly(&mut rig, &burn);
    let (_, queued) = fire(&mut rig);
    land_quietly(&mut rig, &queued);
    let shown = ships(&mut rig, captain);
    let her = &shown["hulls"]["rows"][0];
    assert_eq!(her["hull_id"], hull.to_string());
    assert_eq!(her["berth_state"], "under_way", "{her}");
    check(&mut rig);

    for (gate, ..) in &GATES {
        for open in [false, true] {
            assert!(held.contains(&(*gate, open)), "{gate} was never {open}");
        }
    }
}

/// `port.fleet` says why the list of ships is empty, in the words of `+ship`.
#[test]
fn who_has_no_ship_is_told_why() {
    let mut rig = stocked();
    let (captain, _) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let stranger = rig.tw.spawn_player("Stranger");
    let shown = ships(&mut rig, stranger);
    assert_eq!(shown["hulls"]["total"], 0, "{shown}");
    let why = shown["no_ship_text"].as_str().expect("a reason").to_owned();
    assert_eq!(run(&mut rig.tw, stranger, "+ship").trim(), why);
    let shown = ships(&mut rig, captain);
    assert_eq!(shown["no_ship_text"], Value::Null, "{shown}");
}
