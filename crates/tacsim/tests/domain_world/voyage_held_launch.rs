//! The held launch and its terminal: what holds a cleared ship at her berth, who is told, and how it ends.

use super::*;

/// **A held launch pages and recovers** (reviewer F2/F10; L29, L31): a paused
/// destination holds the burned launch (told once, no journey, the pending kept),
/// a resumed one launches the frozen plan at its own `depart_ic`; a revoked lease
/// holds it too, and staff stand it down with `@tacsim/port clear`.
#[test]
#[allow(clippy::too_many_lines)]
fn ic9_a_held_launch_pages_and_recovers() {
    let (mut rig, pilot, row) = aboard_with_load(1, 53, 19);
    let hull = ObjId(row.hull);
    let vault = hold_vault(&rig.tw, &row);
    let pending = undock_and_burn(&mut rig, pilot, hull);
    // What the feeds say of the clearance: the status, whether it is held, and why.
    let guest = guest_aboard(&mut rig, &row);
    let clearance = |rig: &mut Rig| {
        assert_the_guest_reads_the_voyage(rig, guest, pilot);
        let feed = tacsim::port_fleet_feed::PORT_FLEET_FEED;
        let asked = serde_json::json!({ "sections": ["hulls"] });
        let frame = support::pull_feed(&mut rig.tw, pilot, feed, asked);
        let voyage = &frame["hulls"]["rows"][0]["voyage"];
        let passage = trade_ship(rig, guest)["voyage"].clone();
        assert_eq!(passage["is_held"], voyage["passage"]["is_held"]);
        serde_json::json!([
            passage["status"],
            passage["is_held"],
            voyage["pending"]["held_text"]
        ])
    };
    assert_eq!(
        clearance(&mut rig),
        serde_json::json!(["departing", false, null])
    );
    let stickney = domain_of(&rig.tw, "stickney_port");
    let _ = run(&mut rig.tw, GOD, &format!("@domain/pause {stickney}"));
    let held = LAUNCH_HELD
        .replace("{name}", "Salt Moth")
        .replace("{port}", "Stickney Yards");
    // Each is told once to ask again: the guest for the passage, and only the pilot for her row.
    let numbers = |rig: &Rig| {
        [
            (pilot, "port.fleet/hulls"),
            (guest, "port.trade/ship"),
            (guest, "port.fleet/hulls"),
        ]
        .map(|(who, section)| mush_core::panel_changes::revision(rig.tw.world(), who, section))
    };
    let [row_before, ship_before, _] = numbers(&rig);
    let mut told = 0;
    for _ in 0..30 {
        let events = fire_quietly(&mut rig);
        told += said(&rig.tw, &events, pilot).matches(&held).count();
    }
    assert_eq!(told, 1, "the pilot is told once");
    assert_eq!(numbers(&rig), [row_before + 1, ship_before + 1, 0]);
    assert_eq!(
        clearance(&mut rig),
        serde_json::json!(["departing", true, held])
    );
    // The guest reads that she is held, and not the line that the pilot was told.
    let ship = trade_ship(&mut rig, guest).to_string();
    assert!(!ship.contains("Staff have been told"), "{ship}");
    assert!(journey(&rig.tw, hull).is_none(), "no journey while held");
    assert_eq!(
        voyage(&rig.tw, hull).and_then(|v| v.pending),
        Some(pending.clone()),
        "the pending is kept"
    );
    assert_eq!(pool(&mut rig.tw, vault, "propellant"), 1, "debited once");
    let _ = run(&mut rig.tw, GOD, &format!("@domain/resume {stickney}"));
    let mut granted = 0;
    for _ in 0..(LAUNCH_GRACE_FIRES + 4) {
        let events = fire_quietly(&mut rig);
        granted += said(&rig.tw, &events, pilot)
            .matches("Clearance granted.")
            .count();
    }
    let let_go = numbers(&rig);
    assert!(let_go[0] > row_before + 1 && let_go[1] > ship_before + 1);
    let j = journey(&rig.tw, hull).expect("launched after the resume");
    assert_eq!(
        j.departed().at,
        pending.plan.depart_ic,
        "the frozen plan's own instant"
    );
    assert_eq!(granted, 1, "CLEARANCE_GRANTED is told once");
    assert_eq!(
        clearance(&mut rig),
        serde_json::json!(["under_way", false, null])
    );
    let arrival = trade_ship(&mut rig, guest)["voyage"]["arrival_ic"].as_i64();
    assert_eq!(arrival, j.arrival_at());
    assert_eq!(
        pool(&mut rig.tw, vault, "propellant"),
        1,
        "still debited once"
    );

    // A revoked lease holds the launch; staff stand it down.
    let (mut rig, pilot, row) = aboard_with_load(1, 53, 19);
    let hull = ObjId(row.hull);
    let pending = undock_and_burn(&mut rig, pilot, hull);
    let lease = tacsim::port::live_charter(rig.tw.world(), pilot)
        .expect("a live charter")
        .contract;
    let _ = run(&mut rig.tw, GOD, &format!("@contract/cancel #{}", lease.0));
    assert!(tacsim::port::live_charter(rig.tw.world(), pilot).is_none());
    let events = fire_quietly(&mut rig);
    assert!(
        said(&rig.tw, &events, pilot).contains(&held),
        "the pilot is told"
    );
    assert!(
        journey(&rig.tw, hull).is_none(),
        "a revoked lease never flies"
    );
    // A non-staff clear is refused; a clear stands the clearance down.
    let refused = run(
        &mut rig.tw,
        pilot,
        &format!("@tacsim/port clear #{}", hull.0),
    );
    assert!(
        voyage(&rig.tw, hull).and_then(|v| v.pending).is_some(),
        "{refused}"
    );
    let events = rig.tw.run(GOD, &format!("@tacsim/port clear #{}", hull.0));
    let staff = said(&rig.tw, &events, GOD);
    assert!(
        staff.contains(&format!(
            "Clearance {} for #{} stood down; the ticket, if burned, is kept as the record and \
             nothing is refunded.",
            pending.seq, hull.0
        )),
        "{staff}"
    );
    assert!(
        said(&rig.tw, &events, pilot).contains(
            "The Salt Moth's clearance for Stickney Yards was stood down by the port. Nothing \
             burned is returned."
        ),
        "the pilot is told"
    );
    let v = voyage(&rig.tw, hull).expect("the voyage");
    assert!(v.pending.is_none());
    assert_eq!(v.last_seq, pending.seq, "the sequence is kept");
    assert!(
        ticket(&mut rig.tw, hull, pending.seq).is_some(),
        "the ticket is the record"
    );
    let out = run(&mut rig.tw, GOD, &format!("@tacsim/port clear #{}", hull.0));
    assert!(
        out.contains(&format!("#{} has no clearance on file.", hull.0)),
        "{out}"
    );
    let out = run(&mut rig.tw, pilot, "+ship/leave");
    assert!(!out.contains("has clearance"), "{out}");
}

/// **A clearance that is filed after a held one was stood down is not held** (doc 53, unit CL.21), though no
/// fire of the port came between the two. Whether its own launch is held, that launch says.
#[test]
fn cl21_a_clearance_after_a_held_one_is_not_held() {
    let (mut rig, pilot, row) = aboard_with_load(1, 53, 19);
    let hull = ObjId(row.hull);
    let is_held = |rig: &mut Rig| trade_ship(rig, pilot)["voyage"]["is_held"].clone();
    let first = undock_and_burn(&mut rig, pilot, hull);
    let stickney = domain_of(&rig.tw, "stickney_port");
    let _ = run(&mut rig.tw, GOD, &format!("@domain/pause {stickney}"));
    let _ = fire_quietly(&mut rig);
    assert_eq!(is_held(&mut rig), true);

    let _ = run(&mut rig.tw, GOD, &format!("@domain/resume {stickney}"));
    let _ = run(&mut rig.tw, GOD, &format!("@tacsim/port clear #{}", hull.0));
    let hold = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, hold, "propellant", 53, LotId(9_951));
    seed_pool(&mut rig, hold, "provisions", 19, LotId(9_952));
    let second = undock_and_burn(&mut rig, pilot, hull);
    assert!(second.seq > first.seq);
    assert_eq!(is_held(&mut rig), false);
    let frame = feed_voyage(&mut rig, pilot);
    assert_eq!(frame["pending"]["held_text"], serde_json::Value::Null);
    // And the next fire launches her: the wait after the held one is over with it.
    let _ = fire_quietly(&mut rig);
    assert!(journey(&rig.tw, hull).is_some());
}

/// **A burned launch never flies with its pilot ashore** (L14 at the executed
/// step; reviewer F1): staff take the pilot off the docked hull after the burn
/// lands; the launch holds (told once, no journey, the pending kept) until the
/// pilot is placed back aboard, then flies the frozen plan at its own `depart_ic`.
#[test]
fn ic9_a_pilot_moved_ashore_holds_the_launch() {
    let (mut rig, pilot, row) = aboard_with_load(1, 53, 19);
    let hull = ObjId(row.hull);
    let pending = undock_and_burn(&mut rig, pilot, hull);
    support::with_ctx(&mut rig.tw, |ctx| {
        mush_sim::unplace(ctx, pilot, "staff took the pilot ashore").expect("unplaces")
    });
    let gallery = c01(&rig.tw);
    teleport(&mut rig.tw, pilot, gallery);
    let held = LAUNCH_HELD
        .replace("{name}", "Salt Moth")
        .replace("{port}", "Stickney Yards");
    let mut told = 0;
    for _ in 0..(LAUNCH_GRACE_FIRES + 4) {
        let events = fire_quietly(&mut rig);
        told += said(&rig.tw, &events, pilot).matches(&held).count();
    }
    assert_eq!(told, 1, "the pilot is told once");
    assert!(
        journey(&rig.tw, hull).is_none(),
        "the hull never flies without its pilot"
    );
    assert_eq!(
        voyage(&rig.tw, hull).and_then(|v| v.pending),
        Some(pending.clone()),
        "the pending is kept"
    );
    // Staff put the pilot back aboard: the next backoff expiry launches.
    let out = run(
        &mut rig.tw,
        GOD,
        &format!(
            "@spatial/place/interior #{}=#{},berths",
            pilot.0,
            room_of(&row, "airlock").0
        ),
    );
    assert!(out.contains("Placed"), "{out}");
    for _ in 0..(LAUNCH_GRACE_FIRES + 2) {
        let _ = fire_quietly(&mut rig);
    }
    let j = journey(&rig.tw, hull).expect("launched once the pilot is aboard");
    assert_eq!(j.departed().at, pending.plan.depart_ic);
    assert!(voyage(&rig.tw, hull).and_then(|v| v.pending).is_none());
}
