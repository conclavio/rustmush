//! Doc 53 unit CL.8d (Q-53-1): the orders in `space.cockpit`. Each row is asked, and then its
//! command is run by the same person at the same moment.

use std::collections::{BTreeMap, BTreeSet};

use serde_json::Value;

use super::*;

/// What a player types for a row that leaves something to pick. Every other row is a whole line.
const PICKED: [(&str, &str); 16] = [
    ("+helm/station", "+helm/station engineering=Spare"),
    ("+helm/emcon", "+helm/emcon standard"),
    ("+helm/heading", "+helm/heading 90"),
    ("+helm/roll", "+helm/roll 10"),
    ("+helm/guidance", "+helm/guidance prograde"),
    ("+helm/thrust", "+helm/thrust 1"),
    ("+helm/burn", "+helm/burn 1,ahead 1"),
    ("+helm/autopilot", "+helm/autopilot stickney"),
    ("+helm/dock", "+helm/dock stickney"),
    ("+helm/approach", "+helm/approach A"),
    ("+helm/match", "+helm/match B"),
    ("+mine/stake", "+mine/stake C"),
    ("+mine/contest", "+mine/contest C"),
    ("+mine/laser", "+mine/laser A"),
    ("+mine/drones", "+mine/drones A 1"),
    ("+tac/pdc", "+tac/pdc auto"),
];

/// The rows of `frame`: each order, with the line that refuses it, or `None` when it may be given.
/// It leaves out a row that says neither.
fn rows(frame: &Value) -> BTreeMap<String, Option<String>> {
    let lines = frame["order_refusals"].as_array().expect("the lines");
    let rows = frame["orders"].as_array().expect("the orders");
    let used = rows.iter().filter_map(|row| row["refusal"].as_u64());
    let used: BTreeSet<u64> = used.collect();
    let distinct: BTreeSet<&str> = lines.iter().filter_map(Value::as_str).collect();
    assert_eq!(
        (used.len(), distinct.len()),
        (lines.len(), lines.len()),
        "each line is sent once: {frame}"
    );
    let known = rows.iter().filter(|row| !row["can_give"].is_null());
    known
        .map(|row| {
            let place = row["refusal"].as_u64();
            let line = place.map(|place| {
                let line = &lines[usize::try_from(place).expect("a place")];
                line.as_str().expect("a line").to_owned()
            });
            let order = row["order"].as_str().expect("an order");
            assert_eq!(row["can_give"], Value::Bool(line.is_none()), "{order}");
            (order.to_owned(), line)
        })
        .collect()
}

/// The frame of `who` now. `+helm/status` sends one to everybody aboard, and reads what a frame that
/// is only asked for cannot. It refuses a person with no station, who asks for theirs.
fn frame_of(rig: &mut Rig, who: ObjId) -> Value {
    let events = rig.tw.run(who, "+helm/status");
    last_cockpit_frame(&events, who)
        .unwrap_or_else(|| query_space_panel(&mut rig.tw, who, tacsim::space::SPACE_COCKPIT_FEED))
}

/// Ask `who`'s row of `order`, run its command as they would, and hold one against the other.
/// Answers the line that refused.
pub(super) fn hold(rig: &mut Rig, who: ObjId, order: &str) -> Option<String> {
    let frame = frame_of(rig, who);
    let refusal = rows(&frame)
        .remove(order)
        .unwrap_or_else(|| panic!("no answer for {order}: {frame}"));
    let picked = PICKED.iter().find(|(row, _)| *row == order);
    let mut typed = picked.map_or(order, |(_, line)| line).to_owned();
    if ["+tac/lock", "+tac/hail"].contains(&order) {
        let contacts = frame["contacts"].as_array().expect("the contacts");
        let ship = contacts.iter().find(|contact| contact["kind"] == "ship");
        let ship = ship.and_then(|ship| ship["id"].as_str());
        typed = format!("{order} {}", ship.unwrap_or("stickney"));
    }
    let events = rig.tw.run(who, &typed);
    let heard = said(&rig.tw, &events, who);
    let submits = drain_space_and_industry(&mut rig.tw);
    land_quietly(rig, &submits);
    let failed = events.iter().any(|(_, event)| match event {
        OutputEvent::Sys(line) => {
            let mut spans = line.spans().iter();
            spans.any(|span| span.tag.as_deref() == Some("error"))
        }
        _ => false,
    });
    // A mount that does not fire is no error: the crew reads why, and her frames follow.
    let held_fire = ["No laser", "No torpedo", "No round"];
    let held_fire = held_fire.iter().any(|line| heard.starts_with(line));
    if let Some(line) = &refusal {
        // The row names no rock when she is matched to none.
        let line = line.replace("<rock>", "A");
        let first = heard.lines().next().filter(|_| held_fire);
        assert_eq!(first.unwrap_or(heard.trim()), line, "{typed}");
    }
    assert_eq!(refusal.is_some(), failed || held_fire, "{typed}: {heard}");
    refusal
}

/// [`hold`] every row of `who`, but for the orders of `apart`, which would end the scene. Answers
/// the orders that they may not give.
fn hold_all(rig: &mut Rig, who: ObjId, apart: &[&str]) -> Vec<String> {
    let orders: Vec<String> = rows(&frame_of(rig, who)).into_keys().collect();
    let orders = orders
        .iter()
        .filter(|order| !apart.contains(&order.as_str()));
    orders
        .filter(|order| hold(rig, who, order).is_some())
        .cloned()
        .collect()
}

/// The person `name`, put in the airlock of `hull`.
pub(super) fn aboard(rig: &mut Rig, hull: ObjId, name: &str) -> ObjId {
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), hull)
        .and_then(|view| view.airlock())
        .expect("her airlock");
    let who = rig.tw.spawn_player(name);
    teleport(&mut rig.tw, who, airlock);
    who
}

/// The orders of `who` in the order of the frame, with a `!` before each that they may not give now
/// and a `?` before each that the frame does not know.
fn list(rig: &mut Rig, who: ObjId) -> String {
    let frame = frame_of(rig, who);
    let rows = frame["orders"].as_array().expect("the orders").iter();
    let rows = rows.map(|row| {
        let mark = match row["can_give"].as_bool() {
            Some(true) => "",
            Some(false) => "!",
            None => "?",
        };
        format!("{mark}{}", row["order"].as_str().expect("an order"))
    });
    rows.collect::<Vec<_>>().join(" ")
}

/// One wall second on, with what it submits landed.
fn second(rig: &mut Rig, who: ObjId) {
    let (_, submits) = one_second(rig, who);
    land_quietly(rig, &submits);
}

/// **On the lane and in a fight, each row is the answer of its command**: for a captain, a gunner, an
/// engineer, and a guest who holds no station. A mode has rows only for what can be ordered in it.
#[test]
fn cl8d_the_rows_of_a_passage_and_of_a_fight_are_the_answers_of_their_commands() {
    let mut rig = stocked_with(Roster {
        seed_lane: Some(lane_with_interdicted_kirkwood()),
        ..Roster::default()
    });
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 55, 60);
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let [gunner, guest, engineer] =
        ["Gunner", "Guest", "Spare"].map(|name| aboard(&mut rig, hull, name));
    let _ = run(&mut rig.tw, captain, "+helm/station tactical=Gunner");
    assert_eq!(list(&mut rig, captain), "+helm/station +helm/emcon");
    assert_eq!(list(&mut rig, gunner), "!+helm/station +helm/emcon");
    assert_eq!(list(&mut rig, guest), "!+helm/station");
    for who in [captain, gunner, guest] {
        let _ = hold_all(&mut rig, who, &[]);
    }

    let pending = undock_and_burn(&mut rig, captain, hull);
    let _ = fire_quietly(&mut rig);
    let lane = "+helm/station +helm/emcon +helm/decouple +helm/dock";
    assert_eq!(list(&mut rig, captain), lane);
    let seat = hold_all(&mut rig, gunner, &[]);
    assert_eq!(seat, ["+helm/decouple", "+helm/dock", "+helm/station"]);

    let boundary = pending.plan.depart_ic + i64::from(pending.plan.legs[0].secs);
    let _ = to_ic(&mut rig, boundary);
    second(&mut rig, captain);
    second(&mut rig, captain);
    assert_eq!(
        list(&mut rig, captain),
        "+helm/station +helm/emcon +helm/heading +helm/roll +helm/thrust +helm/thrust 0 \
         !+helm/repair !+helm/coolant +tac/scan +tac/lock +tac/hail !+tac/beam !+tac/torp \
         !+tac/railgun +tac/pdc +tac/decoy"
    );
    let line = hold(&mut rig, gunner, "+tac/beam").expect("no lock");
    assert!(line.contains("acquire a +tac/lock first"), "{line}");
    assert_eq!(hold(&mut rig, gunner, "+tac/lock"), None);
    assert_eq!(hold(&mut rig, gunner, "+tac/beam"), None);
    let line = hold(&mut rig, captain, "+tac/beam").expect("they cycle");
    assert_eq!(line, "No laser fired: cycling, ready in 5 s.");
    // Every row of every reader, and the lock let go last.
    for _ in 0..8 {
        second(&mut rig, captain);
    }
    let not_the_helm = hold_all(&mut rig, gunner, &["+tac/lock off"]);
    assert!(not_the_helm.contains(&"+helm/thrust 0".to_owned()));
    let _ = hold_all(&mut rig, captain, &["+tac/lock off"]);
    let not_the_guns = hold_all(&mut rig, engineer, &[]);
    assert!(not_the_guns.contains(&"+tac/lock off".to_owned()));
    assert_eq!(hold_all(&mut rig, guest, &[]), ["+helm/station"]);
    assert_eq!(hold(&mut rig, gunner, "+tac/lock off"), None);
    assert!(!list(&mut rig, gunner).contains("+tac/lock off"));
}

/// **Off the lane, and at the end of a leg, each row is the answer of its command.** Every way to
/// refuse the drive reads the same in the row: here a docking session holds it.
#[test]
fn cl8d_the_rows_of_free_flight_and_of_a_docking_are_the_answers_of_their_commands() {
    let mut rig = stocked_with(Roster {
        seed_lane: Some(lane_without_the_kirkwood_interdiction()),
        ..Roster::default()
    });
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 70, 50);
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let gunner = aboard(&mut rig, hull, "Gunner");
    let _ = aboard(&mut rig, hull, "Spare");
    let _ = run(&mut rig.tw, captain, "+helm/station tactical=Gunner");
    let pending = undock_and_burn(&mut rig, captain, hull);
    let _ = fire_quietly(&mut rig);
    let _ = to_ic(&mut rig, pending.plan.depart_ic + 21_600);

    assert_eq!(hold(&mut rig, captain, "+helm/decouple"), None);
    assert_eq!(
        list(&mut rig, captain),
        "+helm/station +helm/emcon +helm/heading +helm/roll +helm/guidance +helm/thrust +helm/burn \
         +helm/thrust 0 +helm/autopilot +tac/hail +helm/dock"
    );
    assert_eq!(
        list(&mut rig, gunner),
        "!+helm/station +helm/emcon !+helm/heading !+helm/roll !+helm/guidance !+helm/thrust \
         !+helm/burn !+helm/thrust 0 !+helm/autopilot +tac/hail !+helm/dock"
    );
    let _ = hold_all(&mut rig, gunner, &[]);
    let apart = ["+helm/autopilot", "+helm/dock"];
    let none: [&str; 0] = [];
    assert_eq!(hold_all(&mut rig, captain, &apart), none);
    // Those were two hails. Four may be on their way.
    for _ in 0..2 {
        assert_eq!(hold(&mut rig, captain, "+tac/hail"), None);
    }
    assert!(hold(&mut rig, captain, "+tac/hail").is_some());
    assert_eq!(hold(&mut rig, captain, "+helm/autopilot"), None);

    let arrival = journey(&rig.tw, hull)
        .and_then(|journey| journey.arrival_at())
        .expect("an arrival");
    let _ = to_ic(&mut rig, arrival - 7_200);
    set_rate(&mut rig.tw, 1);
    let _ = to_ic(&mut rig, arrival - 10);
    assert_eq!(hold(&mut rig, captain, "+helm/dock"), None);
    let docking = "+helm/station +helm/emcon +helm/decouple !+helm/dock +helm/dock abort";
    assert_eq!(list(&mut rig, captain), docking);
    assert!(hold(&mut rig, captain, "+helm/dock").is_some());
    assert_eq!(hold(&mut rig, captain, "+helm/dock abort"), None);
    assert!(!list(&mut rig, captain).contains("+helm/dock abort"));

    // A ship whose drive is gone goes nowhere.
    put_drive_down(&mut rig, hull);
    let grounded = hold_all(&mut rig, captain, &[]);
    assert_eq!(grounded, ["+helm/decouple", "+helm/dock"]);
}

/// **At a cluster each row is the answer of its command**, from the license to the full hold. A frame
/// that is only asked for cannot read the hold, and says that it does not know.
#[test]
fn cl8d_the_rows_of_a_cluster_are_the_answers_of_their_commands() {
    let mut rig = stocked_with(Roster::default());
    let (captain, row) = chartered(&mut rig, "Miner", 1);
    let rival = pilot(&mut rig, "Rival", 2);
    let _ = run(&mut rig.tw, rival, "+coop/enroll Rival Moth");
    let hull = ObjId(row.hull);
    let desk = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    teleport(&mut rig.tw, captain, desk);
    let _ = run(&mut rig.tw, captain, "+coop/refit prospector");
    let vault = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, vault, "propellant", 80, LotId(903));
    seed_pool(&mut rig, vault, "provisions", 160, LotId(904));
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let _ = aboard(&mut rig, hull, "Spare");
    let airlock = location(&rig.tw, captain).expect("her airlock");
    teleport(&mut rig.tw, rival, airlock);
    let _ = run(&mut rig.tw, captain, "+helm/station flight_ops=Rival");
    let filed = "+ship/undock pallas_inclined_belt throttle=500";
    assert!(run(&mut rig.tw, captain, filed).contains("Clearance filed"));
    let burn = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &burn);
    let _ = fire_quietly(&mut rig);
    arrive_at_cluster(&mut rig, hull);
    let later = |rig: &mut Rig| {
        let next = rig.tw.world().now().saturating_add(6);
        rig.tw.set_now(next);
        let _ = rig.tw.fire_due(next.saturating_mul(1_000));
        let submits = drain_space_and_industry(&mut rig.tw);
        land_quietly(rig, &submits);
    };
    later(&mut rig);

    assert_eq!(
        list(&mut rig, captain),
        "+helm/station +helm/emcon +helm/autopilot +tac/hail +helm/approach +helm/match +mine/ping \
         !+mine/stake !+mine/contest !+mine/laser !+mine/drones"
    );
    let _ = hold_all(&mut rig, rival, &[]);
    let _ = hold_all(&mut rig, captain, &["+helm/autopilot", "+helm/match"]);
    let _ = run(&mut rig.tw, captain, "+license/buy go");
    // Nobody holds the block that a contest would name, and the command judges what is named.
    let apart = ["+helm/autopilot", "+helm/match", "+mine/contest"];
    let unmatched = hold_all(&mut rig, captain, &apart);
    assert_eq!(unmatched, ["+mine/drones", "+mine/laser"]);
    let _ = run(&mut rig.tw, rival, "+license/buy go");
    later(&mut rig);
    assert_eq!(hold(&mut rig, rival, "+mine/contest"), None);

    later(&mut rig);
    later(&mut rig);
    let matched = run(&mut rig.tw, captain, "+helm/match A");
    assert!(matched.contains("velocity match locked"), "{matched}");
    assert_eq!(hold(&mut rig, captain, "+mine/laser"), None);
    let line = hold(&mut rig, captain, "+mine/laser").expect("one runs");
    assert!(line.contains("already running"), "{line}");
    for _ in 0..4 {
        assert_eq!(hold(&mut rig, rival, "+mine/drones"), None);
    }
    let line = hold(&mut rig, rival, "+mine/drones").expect("no bay is free");
    assert!(line.contains("already in flight"), "{line}");
    for order in ["+helm/approach", "+helm/match"] {
        let line = hold(&mut rig, captain, order).expect("the drones are out");
        assert!(line.contains("Collector drones are out"), "{line}");
    }
    let _ = fly_drones_home(&mut rig, hull, captain);

    seed_pool(&mut rig, vault, "metal_ore", 86, LotId(905));
    for order in ["+mine/laser", "+mine/drones"] {
        let line = hold(&mut rig, captain, order).expect("the hold is full");
        assert!(line.contains("hold is at capacity"), "{line}");
    }
    let asked = query_space_panel(&mut rig.tw, captain, tacsim::space::SPACE_COCKPIT_FEED);
    let mut asked = asked["orders"].as_array().expect("the orders").iter();
    let laser = asked.find(|row| row["order"] == "+mine/laser");
    let unknown = serde_json::json!({ "order": "+mine/laser", "can_give": null });
    assert_eq!(laser, Some(&unknown));
}

/// **At a derelict each row is the answer of its command**: the approach, the dock, the tow line, and
/// a second tug that comes too late.
#[test]
fn cl8d_the_rows_of_a_salvage_are_the_answers_of_their_commands() {
    let SalvageScene {
        mut rig,
        pilot_a,
        pilot_b,
        hull_a,
        ..
    } = salvage_scene();
    let of_her = |list: &str| {
        let orders = ["+helm/approach", "+helm/dock", "+helm/tow"];
        let list = list.replace("+helm/thrust 0", "");
        let rows = list.split(" +").flat_map(|row| row.split(" !"));
        rows.filter(|row| orders.iter().any(|order| row.contains(&order[1..])))
            .count()
    };
    assert_eq!(of_her(&list(&mut rig, pilot_a)), 3);
    let line = hold(&mut rig, pilot_a, "+helm/tow").expect("nothing in the collar");
    assert!(line.contains("hard-dock clamp"), "{line}");
    assert_eq!(hold(&mut rig, pilot_a, "+helm/approach derelict"), None);
    assert_eq!(hold(&mut rig, pilot_a, "+helm/dock derelict"), None);
    for order in ["+helm/dock derelict", "+helm/thrust"] {
        assert!(hold(&mut rig, pilot_a, order).is_some(), "{order}");
    }
    assert_eq!(hold(&mut rig, pilot_a, "+helm/dock abort"), None);

    let clamp = clamp_derelict(&mut rig, pilot_a, hull_a, "derelict");
    assert!(clamp.contains("Hard dock"), "{clamp}");
    let line = hold(&mut rig, pilot_b, "+helm/dock derelict").expect("she is taken");
    assert!(line.contains("by another ship"), "{line}");
    assert!(!list(&mut rig, pilot_b).contains("+helm/tow release"));
    // The line takes the one in the collar, by the id that the clients send, and no other.
    let clamped = frame_of(&mut rig, pilot_a)["clamp"].clone();
    let contact = clamped["contact_id"].as_str().expect("she is in sight");
    let refused = ["#1", "corvette", "nobody"].map(|other| {
        let line = format!("+helm/tow {other}");
        run(&mut rig.tw, pilot_a, &line)
    });
    for line in &refused {
        assert!(line.contains("the tow line takes no other"), "{line}");
        assert_eq!(line, &refused[0], "nothing is told of another");
    }
    assert!(list(&mut rig, pilot_a).contains("+helm/tow"));
    let events = rig.tw.run(pilot_a, &format!("+helm/tow {contact}"));
    let towed = said(&rig.tw, &events, pilot_a);
    assert!(!towed.contains("takes no other"), "{towed}");
    let submits = drain_space_and_industry(&mut rig.tw);
    land_quietly(&mut rig, &submits);
    let towing = list(&mut rig, pilot_a);
    assert_eq!(towing.matches("+helm/tow").count(), 1, "{towing}");
    assert_eq!(hold(&mut rig, pilot_a, "+helm/tow release"), None);
}

/// **Under the customs picket each row is the answer of its command**, and a ship that no picket
/// hails has neither row.
#[test]
fn cl8d_the_rows_of_a_picket_are_the_answers_of_their_commands() {
    let (mut rig, pilot, _, _) = hove_to_at_the_picket("Payer", 2);
    assert_eq!(hold(&mut rig, pilot, "+helm/submit"), None);
    for order in ["+helm/submit", "+helm/run"] {
        let line = hold(&mut rig, pilot, order).expect("the ruling is on its way");
        assert!(line.contains("still recording"), "{order}: {line}");
    }
    second(&mut rig, pilot);
    let cleared = list(&mut rig, pilot);
    assert!(!cleared.contains("+helm/submit"), "{cleared}");
    assert!(!cleared.contains("+helm/run"), "{cleared}");

    let (mut rig, pilot, _, _) = hove_to_at_the_picket("Bolter", 0);
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 200 1000 0 0");
    for _ in 0..8 {
        second(&mut rig, pilot);
    }
    let line = hold(&mut rig, pilot, "+helm/submit").expect("she moves");
    assert!(line.contains("Must heave-to"), "{line}");
    assert_eq!(hold(&mut rig, pilot, "+helm/run"), None);
}
