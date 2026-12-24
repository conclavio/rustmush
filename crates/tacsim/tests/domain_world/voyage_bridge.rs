//! Doc 53 unit CL.8a: the bridge in `space.cockpit`, and who gets a frame when it changes.

use super::*;

/// **Doc 53 unit CL.8a: `space.cockpit` carries the bridge, and every change of it sends a frame
/// to everybody aboard.**
///
/// The captain, a mate and a guest stand in one airlock. The mode is told to all three. The
/// station is each reader's own, and only a person with one is told of the guidance mode and of
/// the autopilot, as `+helm/status` tells only them. No step here asks for a frame but the first.
#[test]
fn cl8a_the_cockpit_frame_carries_the_bridge_to_each_reader() {
    use serde_json::{Value, json};
    let mut rig = stocked_with(Roster::default());
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    let vault = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, vault, "propellant", 54, LotId(903));
    seed_pool(&mut rig, vault, "provisions", 60, LotId(904));
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), hull)
        .and_then(|view| view.airlock())
        .expect("her airlock");
    let mate = rig.tw.spawn_player("Mate");
    let guest = rig.tw.spawn_player("Guest");
    teleport(&mut rig.tw, mate, airlock);
    teleport(&mut rig.tw, guest, airlock);
    let bridge = |seat: &str, assigned: bool, guidance: Option<&str>, autopilot: Option<&str>| {
        json!({
            "seat": seat, "assigned": assigned, "guidance": guidance, "autopilot": autopilot
        })
    };
    let told = |events: &[(Audience, OutputEvent)], who: ObjId, mode: &str, bridge: &Value| {
        let frame = last_cockpit_frame(events, who).expect("a frame without asking");
        assert_eq!((&frame["mode"], &frame["bridge"]), (&json!(mode), bridge));
    };

    // At the berth a captain with no station has the command, and nothing to vacate.
    let by_right = bridge("command", false, None, None);
    for (who, seat) in [(captain, &by_right), (mate, &Value::Null)] {
        let frame = query_space_panel(&mut rig.tw, who, tacsim::space::SPACE_COCKPIT_FEED);
        assert_eq!(frame["mode"], json!("docked"));
        assert_eq!(frame["bridge"], *seat);
        assert_eq!(
            (&frame["tow"], &frame["clamp"]),
            (&Value::Null, &Value::Null)
        );
    }

    // Each reader hears of their own station and of nobody else's.
    let events = rig.tw.run(captain, "+helm/station helm=Mate");
    told(&events, mate, "docked", &bridge("helm", true, None, None));
    told(&events, captain, "docked", &by_right);
    told(&events, guest, "docked", &Value::Null);
    // A captain has the command only while nobody else holds it. Staff's own order tells them too.
    let events = rig.tw.run(captain, "+helm/station command=Guest");
    told(
        &events,
        guest,
        "docked",
        &bridge("command", true, None, None),
    );
    told(&events, captain, "docked", &Value::Null);
    let unassign = format!("@spatial/unassign #{}=command", hull.0);
    let events = rig.tw.run(GOD, &unassign);
    told(&events, guest, "docked", &Value::Null);
    told(&events, captain, "docked", &by_right);
    let events = rig.tw.run(mate, "+helm/station off");
    told(&events, mate, "docked", &Value::Null);

    // The launch, the decouple, a guidance mode, the autopilot and the docking.
    let pending = undock_and_burn(&mut rig, captain, hull);
    let events = fire_quietly(&mut rig);
    let bound = bridge("command", false, None, Some("Stickney Yards"));
    told(&events, captain, "passage", &bound);
    told(&events, guest, "passage", &Value::Null);
    let _ = to_ic(&mut rig, pending.plan.depart_ic + 21_600);
    let events = rig.tw.run(captain, "+helm/decouple");
    let adrift = bridge("command", false, Some("manual"), None);
    told(&events, captain, "free_flight", &adrift);
    let events = rig.tw.run(captain, "+helm/guidance match_velocity");
    let matching = bridge("command", false, Some("match"), None);
    told(&events, captain, "free_flight", &matching);
    told(&events, guest, "free_flight", &Value::Null);
    let events = rig.tw.run(captain, "+helm/autopilot stickney");
    told(&events, captain, "passage", &bound);
    for submit in drain(&mut rig.tw) {
        land(&mut rig, &submit).expect("the passage's burn lands");
    }
    // Staff send her to the Moon: the autopilot's port is the new one at once.
    let luna = port_map(&rig.tw, "luna_port").host.expect("its host");
    let divert = format!("@journey/divert #{}=to_luna #{luna}:600", hull.0);
    let events = rig.tw.run(GOD, &divert);
    let diverted = bridge("command", false, None, Some("Aitken Highport"));
    told(&events, captain, "passage", &diverted);
    told(&events, guest, "passage", &Value::Null);
    let arrival = journey(&rig.tw, hull)
        .and_then(|journey| journey.arrival_at())
        .expect("an arrival");
    let events = to_ic(&mut rig, arrival);
    told(&events, captain, "docked", &by_right);
    told(&events, guest, "docked", &Value::Null);

    // Staff take her out of the port, where she has no frame, and put her back.
    let events = rig.tw.run(GOD, &format!("@spatial/unplace #{}", hull.0));
    for feed in ["space.cockpit", "space.holotank"] {
        let frame = last_space_frame(&events, captain, feed).expect("a frame without asking");
        assert_eq!(frame, json!({ "active": false }), "{feed}");
    }
    let berth = domain_of(&rig.tw, "ceres_port");
    let events = rig
        .tw
        .run(GOD, &format!("@spatial/place/domain #{}={berth}", hull.0));
    told(&events, captain, "docked", &by_right);

    // A client that kept its link through a restart asks for nothing, and is told all the same.
    disconnect(&mut rig.tw, captain);
    let mut out = mush_core::Outbox::new();
    rig.tw.engine_mut().reattach(9_001, captain, true, &mut out);
    told(&out.take(), captain, "docked", &by_right);

    // A dispute stops the charter, and the command with it. Then the charter ends.
    let lease = tacsim::port::live_charter(rig.tw.world(), captain)
        .expect("a live charter")
        .contract;
    for order in ["dispute", "cancel"] {
        let events = rig.tw.run(GOD, &format!("@contract/{order} #{}", lease.0));
        told(&events, captain, "docked", &Value::Null);
    }
    // Her title gives it back.
    let title = format!("@asset/transfer #{}=#{}", hull.0, captain.0);
    let events = rig.tw.run(GOD, &title);
    told(&events, captain, "docked", &by_right);
}

/// **Doc 53 unit CL.8a: a person commands one ship of all that they may fly, so a change of one
/// tells the people aboard another.**
///
/// An owner has a charter and stands aboard a ship of their own. The charter has their command
/// until it stops. Then the title of the chartered ship comes to them and goes again.
#[test]
fn cl8a_a_charter_or_a_title_tells_the_crew_of_the_owners_other_ship() {
    let mut rig = stocked_with(Roster::default());
    let (owner, row) = chartered(&mut rig, "Owner", 1);
    let buyer = rig.tw.spawn_player("Buyer");
    let (chartered, own) = (
        ObjId(row.hull),
        port_map(&rig.tw, "ceres_port")
            .hulls
            .iter()
            .map(|other| ObjId(other.hull))
            .find(|other| other.0 > row.hull)
            .expect("a later hull of the port"),
    );
    let title = |rig: &mut Rig, hull: ObjId, to: ObjId| {
        rig.tw
            .run(GOD, &format!("@asset/transfer #{}=#{}", hull.0, to.0))
    };
    let _ = title(&mut rig, own, owner);
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), own)
        .and_then(|view| view.airlock())
        .expect("her airlock");
    teleport(&mut rig.tw, owner, airlock);
    let seat = |frame: &serde_json::Value| frame["bridge"]["seat"].clone();
    let told = |events: &[(Audience, OutputEvent)]| {
        last_cockpit_frame(events, owner).map(|frame| seat(&frame))
    };
    let (command, none) = (
        Some(serde_json::json!("command")),
        Some(serde_json::Value::Null),
    );
    let frame = query_space_panel(&mut rig.tw, owner, tacsim::space::SPACE_COCKPIT_FEED);
    assert_eq!(Some(seat(&frame)), none, "the charter comes first");

    let lease = tacsim::port::live_charter(rig.tw.world(), owner)
        .expect("a live charter")
        .contract;
    let events = rig.tw.run(GOD, &format!("@contract/dispute #{}", lease.0));
    assert_eq!(told(&events), command, "the charter stopped");
    let _ = rig.tw.run(GOD, &format!("@contract/cancel #{}", lease.0));
    assert_eq!(told(&title(&mut rig, chartered, owner)), none, "two titles");
    assert_eq!(told(&title(&mut rig, chartered, buyer)), command, "one");
}

/// **Doc 53 unit CL.8a: a passage of one ship of a House tells the people aboard her sister.**
///
/// An officer who may take both ships out stands aboard the later one, so they command the first
/// while she is free. A member takes the first out, and the officer has the command where they
/// stand until she is in port again, by the clock or by her pilot's hand.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn cl8a_a_passage_of_a_house_ship_tells_the_crew_of_her_sister() {
    use crate::driving_rig as lane;
    use tacsim::port::commission::Step;
    let mut rig = lane::stocked();
    let _ = lane::run(&mut rig.tw, GOD, "@org/create Meridiani");
    for mark in ["MER-01", "MER-02"] {
        let seed = format!("@tacsim/port seed ceres_port dray {mark}=org:Meridiani");
        let out = lane::run(&mut rig.tw, GOD, &seed);
        assert!(out.contains("Seeded order "), "{out}");
    }
    let built = |rig: &lane::Rig| {
        tacsim::port::commission::commissions(rig.tw.world())
            .into_iter()
            .filter(|order| order.mark.starts_with("MER-") && order.step == Step::Done)
            .collect::<Vec<_>>()
    };
    for _ in 0..60 {
        if built(&rig).len() == 2 {
            break;
        }
        let (_, queued) = lane::fire(&mut rig);
        lane::land_quietly(&mut rig, &queued);
    }
    let mut ships = built(&rig);
    ships.sort_by_key(|order| order.object());
    let [first, sister] = ships.as_slice() else {
        panic!("two ships within 60 fires: {ships:?}");
    };
    let (ship, sister) = (first.object().expect("a hull"), sister.object());
    let hold = VaultId(first.hold.expect("her hold"));
    let fuel = |rig: &mut lane::Rig, lot: u64| {
        lane::seed_pool(rig, hold, "propellant", 60, LotId(lot));
        lane::seed_pool(rig, hold, "provisions", 40, LotId(lot + 1));
    };
    fuel(&mut rig, 9_900);

    let flyer = lane::pilot(&mut rig, "Housepilot", 2);
    let officer = lane::pilot(&mut rig, "Houseofficer", 3);
    for who in [flyer, officer] {
        let grant = format!("@org/grant #{}=Meridiani unit.deploy", who.0);
        assert!(lane::run(&mut rig.tw, GOD, &grant).contains("Granted "));
    }
    let gallery = lane::station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    lane::teleport(&mut rig.tw, flyer, gallery);
    let out = lane::run(&mut rig.tw, flyer, "+ship/board");
    assert!(out.contains("You cycle the lock into the "), "{out}");
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), sister.expect("a hull"))
        .and_then(|view| view.airlock())
        .expect("her airlock");
    lane::teleport(&mut rig.tw, officer, airlock);

    let told = |events: &[(Audience, OutputEvent)]| {
        last_cockpit_frame(events, officer).map(|frame| frame["bridge"]["seat"].clone())
    };
    let (command, none) = (
        Some(serde_json::json!("command")),
        Some(serde_json::Value::Null),
    );
    let events = rig.tw.run(flyer, "+ship/undock stickney");
    let _ = lane::drain(&mut rig.tw);
    assert_eq!(told(&events), command, "filed");
    let events = rig.tw.run(GOD, &format!("@tacsim/port clear #{}", ship.0));
    assert_eq!(told(&events), none, "stood down");

    // The clock brings her in.
    let arrival = |rig: &lane::Rig| {
        rig.tw
            .world()
            .module_state::<JourneyBook>()
            .and_then(|book| book.get(ship)?.arrival_at())
            .expect("an arrival")
    };
    let _ = lane::file_and_launch(&mut rig, flyer, ship, "+ship/undock stickney");
    let due = arrival(&rig);
    let events = lane::to_ic(&mut rig, due);
    assert_eq!(told(&events), none, "docked by the clock");

    // Home again: her pilot flies free at the end of the passage and docks her by hand.
    fuel(&mut rig, 9_910);
    let _ = lane::file_and_launch(&mut rig, flyer, ship, "+ship/undock ceres");
    let near = arrival(&rig) - 10;
    let _ = lane::to_ic(&mut rig, near);
    for order in ["+helm/decouple", "+helm/dock ceres"] {
        let _ = lane::run(&mut rig.tw, flyer, order);
    }
    let (id, challenge) = rig
        .tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>()
        .and_then(|book| book.docking_sessions.get(&ship))
        .map(|session| {
            (
                session.challenge.session_id.clone(),
                session.challenge.clone(),
            )
        })
        .expect("a docking session");
    let tape = client_solve_docking_rle(&challenge);
    let events = rig.tw.run(flyer, &format!("+helm/dock tape {id} {tape}"));
    assert_eq!(told(&events), none, "docked by hand");

    // Staff take her out of the port, where the plan still names her last pilot, and put her back.
    let berth = domain_of(&rig.tw, "ceres_port");
    let events = rig.tw.run(GOD, &format!("@spatial/unplace #{}", ship.0));
    assert_eq!(told(&events), command, "taken out");
    let place = format!("@spatial/place/domain #{}={berth}", ship.0);
    assert_eq!(told(&rig.tw.run(GOD, &place)), none, "put back");
}
