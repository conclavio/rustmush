//! Doc 53 units CL.8a and CL.8b: the bridge in `space.cockpit`, and who gets a frame when it changes.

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
    // Unit CL.8b: free flight takes both orders against a target, and no other mode here does.
    let without_gates = |frame: &Value| {
        let mut bridge = frame["bridge"].clone();
        if let Some(keys) = bridge.as_object_mut() {
            for act in ["intercept", "match"] {
                let can = keys.remove(&format!("can_{act}"));
                let why = keys.remove(&format!("{act}_blocked_text"));
                assert_eq!(can, Some(json!(frame["mode"] == "free_flight")), "{act}");
                assert_eq!(
                    why.is_some_and(|why| why.is_null()),
                    can == Some(json!(true))
                );
            }
        }
        bridge
    };
    let told = |events: &[(Audience, OutputEvent)], who: ObjId, mode: &str, bridge: &Value| {
        let frame = last_cockpit_frame(events, who).expect("a frame without asking");
        assert_eq!(frame["mode"], json!(mode));
        assert_eq!(without_gates(&frame), *bridge);
    };

    // At the berth a captain with no station has the command, and nothing to vacate.
    let by_right = bridge("command", false, None, None);
    for (who, seat) in [(captain, &by_right), (mate, &Value::Null)] {
        let frame = query_space_panel(&mut rig.tw, who, tacsim::space::SPACE_COCKPIT_FEED);
        assert_eq!(frame["mode"], json!("docked"));
        assert_eq!(without_gates(&frame), *seat);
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
    let adrift_frame = last_cockpit_frame(&events, captain).expect("a frame");
    let events = rig.tw.run(captain, "+helm/autopilot stickney");
    told(&events, captain, "passage", &bound);
    // She flies the new plan from where she is, and her drive burns at its throttle.
    let frame = last_cockpit_frame(&events, captain).expect("a frame");
    let (before, after) = (km_from(&adrift_frame, "ceres"), km_from(&frame, "ceres"));
    assert!(before > 1_000.0, "she has left Ceres: {before}");
    assert!((after - before).abs() < 2.0, "{before} became {after}");
    assert!(frame["thrust_permille"].as_u64() > Some(0), "{frame}");
    for submit in drain(&mut rig.tw) {
        land(&mut rig, &submit).expect("the passage's burn lands");
    }
    // A second decouple leaves her where the cockpit drew her, and not back near Ceres.
    let later = ic_now(&rig.tw) + 21_600;
    let _ = to_ic(&mut rig, later);
    let frame = query_space_panel(&mut rig.tw, captain, tacsim::space::SPACE_COCKPIT_FEED);
    let drawn = km_from(&frame, "ceres");
    assert!(drawn > 1_000_000.0, "she is far from Ceres: {drawn}");
    let events = rig.tw.run(captain, "+helm/decouple");
    told(&events, captain, "free_flight", &adrift);
    let frame = last_cockpit_frame(&events, captain).expect("a frame");
    let left = km_from(&frame, "ceres");
    assert!((left - drawn).abs() < 2.0, "{drawn} became {left}");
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

/// How far `body` is from the ship in `frame`, km.
fn km_from(frame: &serde_json::Value, body: &str) -> f64 {
    let bodies = frame["bodies"].as_array().expect("the sky");
    let row = bodies.iter().find(|row| row["id"] == body);
    row.expect("the body")["distance_km"].as_f64().expect("km")
}

/// **A hop between Ceres and one of her sites stays at Ceres**: the site has a name of its own, which
/// is not the name of its body.
#[test]
fn a_hop_from_a_site_of_ceres_is_drawn_at_ceres() {
    let mut rig = stocked_with(Roster::default());
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    let vault = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, vault, "propellant", 54, LotId(903));
    seed_pool(&mut rig, vault, "provisions", 60, LotId(904));
    set_rate(&mut rig.tw, 24);
    board(&mut rig, captain);
    for port in ["kerwan", "ceres"] {
        let (out, queued) = undock(&mut rig, captain, &format!("+ship/undock {port}"));
        assert!(out.contains("Clearance filed for "), "{out}");
        land_all(&mut rig, &queued);
        let events = fire_quietly(&mut rig);
        let frame = last_cockpit_frame(&events, captain).expect("a frame at the launch");
        assert_eq!(frame["mode"], serde_json::json!("passage"));
        // At Ceres herself the feed tells this fixed distance.
        assert_eq!(km_from(&frame, "ceres"), 4_500.0, "to {port}");
        let arrival = journey(&rig.tw, hull)
            .and_then(|journey| journey.arrival_at())
            .expect("an arrival");
        let _ = to_ic(&mut rig, arrival);
    }
}

/// **The bridge shows the speed that the time of arrival is made of**, and the crew is told of it all
/// the way, without asking. A ship that staff diverted flies no plan, and nobody knows her speed.
#[test]
fn a_passage_tells_the_crew_her_real_speed_and_throttle() {
    let mut rig = stocked_with(Roster {
        // No picket stops her at the depot.
        seed_lane: Some(lane_without_the_kirkwood_interdiction()),
        ..Roster::default()
    });
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    let vault = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, vault, "propellant", 54, LotId(903));
    seed_pool(&mut rig, vault, "provisions", 60, LotId(904));
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let plan = undock_and_burn(&mut rig, captain, hull).plan;
    let events = fire_quietly(&mut rig);
    let frame = last_cockpit_frame(&events, captain).expect("a frame at the launch");
    assert_eq!(frame["mode"], serde_json::json!("passage"));
    set_rate(&mut rig.tw, 24);

    // What she gains each second, from the length of the leg and the time it takes.
    let leg = &plan.legs[0];
    let gain = 4_000.0 * leg.dist_km as f64 / f64::from(leg.secs).powi(2);
    let speed_at = |ic: i64| gain * ((ic - leg.t0).min(leg.t1 - ic)) as f64;
    let mut speeds = Vec::new();
    let mut from_ceres = Vec::new();
    for part in [4, 2] {
        let _ = to_ic(&mut rig, leg.t0 + i64::from(leg.secs) / part);
        let mut told = 0;
        for _ in 0..10 {
            let next = ic_now(&rig.tw) + 24;
            let events = to_ic(&mut rig, next);
            let Some(frame) = last_cockpit_frame(&events, captain) else {
                continue;
            };
            told += 1;
            let speed = frame["speed_mps"].as_f64().expect("a speed");
            let want = speed_at(ic_now(&rig.tw));
            assert!((speed - want).abs() < 2.0, "{speed} is not {want}");
            assert_eq!(frame["thrust_permille"], plan.throttle_permille);
            speeds.push(speed);
            from_ceres.push(km_from(&frame, "ceres"));
        }
        assert_eq!(told, 2, "one frame every five seconds");
    }
    assert!(speeds[0] > 100_000.0, "{speeds:?}");
    // The way she has made grows with the square of her speed until the turn.
    let way = from_ceres[1] / from_ceres[0];
    let want = (speeds[1] / speeds[0]).powi(2);
    assert!(
        (way / want - 1.0).abs() < 0.001,
        "{from_ceres:?} {speeds:?}"
    );
    assert!(speeds[1] > speeds[0], "she gains: {speeds:?}");
    assert!(
        speeds[3] < speeds[2],
        "she brakes past the turn: {speeds:?}"
    );

    // The first leg is the short one: she ends it at the depot, a small part of the way to Mars.
    assert_eq!(leg.body.as_str(), "kirkwood");
    let _ = to_ic(&mut rig, leg.t1);
    let frame = (1..=5)
        .find_map(|step| {
            let events = to_ic(&mut rig, leg.t1 + 24 * step);
            last_cockpit_frame(&events, captain)
        })
        .expect("a frame past the depot");
    assert_eq!(frame["mode"], serde_json::json!("passage"));
    let way = km_from(&frame, "ceres") / leg.dist_km as f64;
    assert!((way - 1.0).abs() < 0.05, "{way} of the leg's length");

    let luna = port_map(&rig.tw, "luna_port").host.expect("its host");
    let divert = format!("@journey/divert #{}=to_luna #{luna}:600", hull.0);
    let events = rig.tw.run(GOD, &divert);
    let frame = last_cockpit_frame(&events, captain).expect("a frame");
    assert_eq!(
        (&frame["speed_mps"], &frame["thrust_permille"]),
        (&serde_json::json!(0), &serde_json::json!(0))
    );
}

/// **Doc 53 unit CL.8b (Q-53-15): in an encounter the server steers against the lock.**
///
/// A captain, a gunner and a guest meet an interdictor. The frame says to each reader whether they
/// may order `intercept` and `match`, in the words with which the command refuses. An intercept
/// survives a restart. It ends with one line when the gunner lets the lock go, and when the captain
/// burns by hand. `match` then heaves her to, and the interdictor lets her go.
#[test]
#[allow(clippy::too_many_lines)]
fn cl8b_guidance_steers_against_the_lock_until_it_ends() {
    use serde_json::{Value, json};
    let roster = Roster {
        seed_lane: Some(lane_with_interdicted_kirkwood()),
        ..Roster::default()
    };
    let mut rig = stocked_with(roster);
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 53, 19);
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), hull)
        .and_then(|view| view.airlock())
        .expect("her airlock");
    let gunner = rig.tw.spawn_player("Gunner");
    let guest = rig.tw.spawn_player("Guest");
    teleport(&mut rig.tw, gunner, airlock);
    teleport(&mut rig.tw, guest, airlock);
    let _ = run(&mut rig.tw, captain, "+helm/station tactical=Gunner");
    let gates = |frame: &Value| {
        ["intercept", "match"].map(|act| {
            let bridge = &frame["bridge"];
            let why = bridge[format!("{act}_blocked_text")]
                .as_str()
                .map(str::to_owned);
            assert_eq!(bridge[format!("can_{act}")], json!(why.is_none()), "{act}");
            why
        })
    };
    // What the frame says, and what the command answers to the same person at the same moment.
    let refused = |rig: &mut Rig, who: ObjId, why: &str| {
        let frame = query_space_panel(&mut rig.tw, who, tacsim::space::SPACE_COCKPIT_FEED);
        for (act, told) in ["intercept", "match"].into_iter().zip(gates(&frame)) {
            let told = told.expect("a reason");
            assert!(told.contains(why), "{told}");
            assert_eq!(
                run(&mut rig.tw, who, &format!("+helm/guidance {act}")).trim(),
                told
            );
        }
    };
    let second = |rig: &mut Rig| {
        let now = rig.tw.world().now().saturating_add(1);
        rig.tw.set_now(now);
        let events = rig.tw.fire_due(now.saturating_mul(1_000));
        let submits = drain_space_and_industry(&mut rig.tw);
        land_quietly(rig, &submits);
        events
    };
    let guidance = |events: &[(Audience, OutputEvent)], who: ObjId| {
        last_cockpit_frame(events, who).expect("a frame without asking")["bridge"]["guidance"]
            .clone()
    };
    let thrust = |rig: &Rig| {
        at_the_interdictor(&rig.tw, hull)
            .expect("her bubble")
            .thrust
    };

    refused(&mut rig, captain, "or a lock in an encounter");
    let pending = undock_and_burn(&mut rig, captain, hull);
    let _ = fire_quietly(&mut rig);
    refused(&mut rig, captain, "require decoupled free flight");
    let boundary = pending.plan.depart_ic + i64::from(pending.plan.legs[0].secs);
    let _ = to_ic(&mut rig, boundary);
    let _ = second(&mut rig);
    let _ = second(&mut rig);

    // No lock, no guidance. A gunner has no helm, with a lock or without.
    refused(&mut rig, captain, "a locked contact that your sensors hold");
    let other = run(&mut rig.tw, captain, "+helm/guidance prograde");
    assert!(
        other.contains("takes `intercept`, `match` and `manual`"),
        "{other}"
    );
    let lock = "+tac/lock Interdictor Picket";
    let events = rig.tw.run(gunner, lock);
    let frame = last_cockpit_frame(&events, captain).expect("a frame at the lock");
    assert_eq!(gates(&frame), [None, None], "{frame}");
    assert_eq!(frame["bridge"]["guidance"], json!("manual"));
    refused(&mut rig, gunner, "does not control the movement channel");

    // She steers from the next second on, and a restart changes nothing of it.
    let events = rig.tw.run(captain, "+helm/guidance intercept");
    assert_eq!(guidance(&events, captain), json!("intercept"));
    assert_eq!(thrust(&rig), [0, 0, 0]);
    let events = second(&mut rig);
    assert_eq!(guidance(&events, captain), json!("intercept"));
    assert_ne!(thrust(&rig), [0, 0, 0], "the server burns for her pilot");
    let status = run(&mut rig.tw, captain, "+helm/status");
    assert!(status.contains("guidance=INTERCEPT"), "{status}");
    rig = reboot_with(rig, roster);
    let drift = |rig: &Rig| at_the_interdictor(&rig.tw, hull).expect("her bubble").drift;
    let before = drift(&rig);
    let _ = second(&mut rig);
    let frame = query_space_panel(&mut rig.tw, captain, tacsim::space::SPACE_COCKPIT_FEED);
    assert_eq!(frame["bridge"]["guidance"], json!("intercept"), "{frame}");
    assert_ne!(thrust(&rig), [0, 0, 0]);
    assert_ne!(drift(&rig), before, "she is steered on after the restart");

    // With no link of the crew she coasts. The first of them to come back hears that the order goes on.
    for who in [captain, gunner] {
        let _ = rig.tw.connect(who);
    }
    let (away, _) = (drop_link(&mut rig, captain), drop_link(&mut rig, gunner));
    let _ = second(&mut rig);
    assert_eq!(thrust(&rig), [0, 0, 0]);
    let events = raise_link(&mut rig, captain, away[0]);
    let heard = said(&rig.tw, &events, captain);
    let line = "[HELM] Guidance `intercept` goes on; `+helm/guidance manual` ends it.";
    assert_eq!(heard.matches(line).count(), 1, "{heard}");
    assert!(!said(&rig.tw, &events, guest).contains("[HELM]"));
    let _ = second(&mut rig);
    assert_ne!(thrust(&rig), [0, 0, 0]);
    let _ = rig.tw.connect(gunner);

    // The gunner lets the lock go. The bridge hears one line of it, and the guest none.
    let _ = run(&mut rig.tw, gunner, "+tac/lock off");
    let events = second(&mut rig);
    let line = "[HELM] Guidance `intercept` has ended: the lock is lost. The drive is cut.";
    for (who, times) in [(captain, 1), (gunner, 1), (guest, 0)] {
        assert_eq!(said(&rig.tw, &events, who).matches(line).count(), times);
    }
    assert_eq!(guidance(&events, captain), json!("manual"));
    assert_eq!(thrust(&rig), [0, 0, 0]);

    // The pilot's own burn ends it too, and stands. So do the nose and `manual`, with no burn.
    for (order, burns) in [
        ("+helm/thrust 300 astern", true),
        ("+helm/heading 90", false),
        ("+helm/guidance manual", false),
    ] {
        let _ = run(&mut rig.tw, gunner, lock);
        let _ = run(&mut rig.tw, captain, "+helm/guidance intercept");
        let _ = second(&mut rig);
        assert_ne!(thrust(&rig), [0, 0, 0]);
        let events = rig.tw.run(captain, order);
        let line = "[HELM] Guidance `intercept` has ended: the pilot has the helm.";
        for who in [captain, gunner] {
            let heard = said(&rig.tw, &events, who);
            assert_eq!(heard.matches(line).count(), 1, "{order}: {heard}");
        }
        assert_eq!(guidance(&events, captain), json!("manual"), "{order}");
        assert_eq!(thrust(&rig) != [0, 0, 0], burns, "{order}");
    }

    // The same burn as a mind that heaves her to: the interdictor lets her go.
    let _ = run(&mut rig.tw, captain, "+helm/guidance match");
    let gone = (0..180).any(|_| {
        let _ = second(&mut rig);
        at_the_interdictor(&rig.tw, hull).is_none_or(|there| there.stood_down)
    });
    assert!(
        gone,
        "`match` never brought her to rest against the interdictor"
    );
}

/// **Doc 53 unit CL.8b (Q-53-15): the helm is told ways relative to the ship**, in free flight and
/// in an encounter, for a burn and for the throttle. In free flight a guidance mode that names a
/// course points her nose, and the newest order wins. A word that is no way moves nothing.
#[test]
fn cl8b_the_helm_is_told_ways_relative_to_the_ship() {
    let mut rig = stocked_with(Roster {
        seed_lane: Some(lane_with_interdicted_kirkwood()),
        ..Roster::default()
    });
    let (captain, row) = chartered(&mut rig, "Captain", 1);
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 54, 60);
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, captain);
    let pending = undock_and_burn(&mut rig, captain, hull);
    let _ = fire_quietly(&mut rig);
    let _ = to_ic(&mut rig, pending.plan.depart_ic + 21_600);
    let _ = run(&mut rig.tw, captain, "+helm/decouple");
    let say = |rig: &mut Rig, order: &str| {
        let out = run(&mut rig.tw, captain, order);
        let submits = drain_space_and_industry(&mut rig.tw);
        land_quietly(rig, &submits);
        out
    };
    for (heading, way, sign) in [
        ("90", "port", ""),
        ("90", "starboard", "-"),
        ("180", "ahead", "-"),
    ] {
        let _ = say(&mut rig, &format!("+helm/heading {heading}"));
        let burn = say(&mut rig, &format!("+helm/burn 1,{way} 10 force"));
        assert!(
            burn.contains(&format!("engaged: ({sign}1.000, 0.000, 0.000) m/s²")),
            "{burn}"
        );
        let thrust = say(&mut rig, &format!("+helm/thrust 100,{way} force"));
        assert!(
            thrust.contains(&format!("burn=({sign}1000, 0, 0)")),
            "{thrust}"
        );
    }
    // Turned over, her sides change places.
    let _ = say(&mut rig, "+helm/guidance 90");
    let _ = say(&mut rig, "+helm/roll 180");
    let burn = say(&mut rig, "+helm/burn 1,starboard 10 force");
    assert!(burn.contains("engaged: (1.000, 0.000, 0.000)"), "{burn}");
    let frame = query_space_panel(&mut rig.tw, captain, tacsim::space::SPACE_COCKPIT_FEED);
    assert_eq!(frame["roll_deg"], serde_json::json!(180), "{frame}");
    let _ = say(&mut rig, "+helm/roll 0");
    // Retrograde she burns ahead against her course, until the pilot points her nose.
    let flight = |rig: &Rig| {
        let book = rig
            .tw
            .world()
            .module_state::<tacsim::space::SpaceBubbleBook>();
        let flight = book.and_then(|book| book.free_flight_for_hull(hull));
        flight.expect("free flight").clone()
    };
    let along = |rig: &Rig| {
        let flight = flight(rig);
        let length = |v: [i64; 3]| {
            v.map(|part| (part as f64).powi(2))
                .iter()
                .sum::<f64>()
                .sqrt()
        };
        let (v, a) = (flight.vel_mps, flight.thrust_mmps2);
        let dot: f64 = [0, 1, 2].iter().map(|&i| v[i] as f64 * a[i] as f64).sum();
        dot / (length(v) * length(a))
    };
    for (mode, way) in [("retrograde", -1.0), ("prograde", 1.0)] {
        let _ = say(&mut rig, &format!("+helm/guidance {mode}"));
        for order in ["+helm/burn 1,ahead 10 force", "+helm/thrust 100 force"] {
            let _ = say(&mut rig, order);
            assert!((along(&rig) - way).abs() < 0.001, "{mode}: {}", along(&rig));
        }
    }
    // The frame gives her true nose and course, and the clients build the two slews of its course.
    let bearing = |v: [i64; 3]| {
        let (x, y, z) = (v[0] as f64, v[1] as f64, v[2] as f64);
        let pitch = z.atan2(x.hypot(y)).to_degrees();
        (y.atan2(x).to_degrees().rem_euclid(360.0), pitch)
    };
    let attitude = |rig: &mut Rig| {
        let frame = query_space_panel(&mut rig.tw, captain, tacsim::space::SPACE_COCKPIT_FEED);
        [
            "yaw_deg",
            "pitch_deg",
            "prograde_bearing_deg",
            "prograde_pitch_deg",
        ]
        .map(|key| frame[key].as_f64().expect("a number"))
    };
    let near = |a: f64, b: f64| (a - b + 180.0).rem_euclid(360.0) - 180.0;
    for (mode, turn, tilt) in [("prograde", 0.0, 1.0), ("retrograde", 180.0, -1.0)] {
        let _ = say(&mut rig, &format!("+helm/guidance {mode}"));
        let (course, climb) = bearing(flight(&rig).vel_mps);
        let [yaw, pitch, frame_course, frame_climb] = attitude(&mut rig);
        for (got, want) in [
            (frame_course, course),
            (frame_climb, climb),
            (yaw, course + turn),
            (pitch, climb * tilt),
        ] {
            assert!(near(got, want).abs() < 0.6, "{mode}: {got} and {want}");
        }
    }
    // `Flip Retro` then keeps her against her course.
    let [_, _, course, climb] = attitude(&mut rig).map(|deg| deg.round() as i32);
    let slew = format!("+helm/heading {},{}", (course + 180) % 360, -climb);
    let _ = say(&mut rig, &slew);
    let _ = say(&mut rig, "+helm/burn 1,ahead 10 force");
    assert!(along(&rig) < -0.999, "{slew}: {}", along(&rig));
    let _ = say(&mut rig, "+helm/heading 180");
    assert!(flight(&rig).guidance.is_manual());
    let burn = say(&mut rig, "+helm/burn 1,ahead 10 force");
    assert!(burn.contains("engaged: (-1.000, 0.000, 0.000)"), "{burn}");
    // Each order of the push buttons of the web and of Unity is one that the server takes.
    let rows: Vec<serde_json::Value> = serde_json::from_str(include_str!(
        "../../../../web/src/lib/fixtures/space/maneuver_orders.json"
    ))
    .expect("the table of the push buttons");
    let push = |rig: &mut Rig, free: bool| {
        let told = if free {
            "Timed burn engaged"
        } else {
            "Helm thrust set"
        };
        for row in rows
            .iter()
            .filter(|row| (row["free_flight"] == true) == free)
        {
            if let Some(mode) = row["guidance"].as_str() {
                let _ = say(rig, &format!("+helm/guidance {mode}"));
            }
            let order = row["order"].as_str().expect("an order");
            let out = say(rig, &format!("{order} force"));
            assert!(out.contains(told), "{row}: {out}");
            // Brake is against her course in every mode.
            if free && row["button"] == "brake" {
                assert!(along(rig) < -0.999, "{row}: {}", along(rig));
            }
        }
    };
    push(&mut rig, true);
    let before = say(&mut rig, "+helm/status");
    for order in [
        "+helm/thrust 100,sideways",
        "+helm/thrust 100,1,0",
        "+helm/burn 1,sideways 10",
    ] {
        let refused = say(&mut rig, order);
        assert!(
            refused.contains("ahead, astern") || refused.contains("ahead|astern"),
            "{refused}"
        );
    }
    assert_eq!(say(&mut rig, "+helm/status"), before);

    // Back on her passage and into the encounter: her own attitude there turns the words.
    let auto = say(&mut rig, "+helm/autopilot stickney");
    assert!(auto.contains("Autopilot engaged"), "{auto}");
    for _ in 0..40 {
        if at_the_interdictor(&rig.tw, hull).is_some() {
            break;
        }
        let on = ic_now(&rig.tw) + 21_600;
        let _ = to_ic(&mut rig, on);
    }
    let _ = say(&mut rig, "+helm/heading 90");
    let _ = say(&mut rig, "+helm/roll 180");
    let thrust = say(&mut rig, "+helm/thrust 100,starboard force");
    assert!(thrust.contains("burn=(1000, 0, 0)"), "{thrust}");
    let there = at_the_interdictor(&rig.tw, hull).expect("the encounter");
    assert!(
        there.thrust[0] > 0 && there.thrust[1..] == [0, 0],
        "{:?}",
        there.thrust
    );
    push(&mut rig, false);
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

/// **A covert theft report reaches nobody aboard.** Her crew get no frame when staff file it on
/// their ship and none when they lift it: a frame at that moment would say that something happened.
#[test]
fn sf1_a_covert_theft_report_sends_the_crew_no_frame() {
    let mut rig = stocked_with(Roster::default());
    let owner = rig.tw.spawn_player("Owner");
    let mate = rig.tw.spawn_player("Mate");
    let hull = ObjId(port_map(&rig.tw, "ceres_port").hulls[0].hull);
    let title = format!("@asset/transfer #{}=#{}", hull.0, owner.0);
    let _ = rig.tw.run(GOD, &title);
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), hull)
        .and_then(|view| view.airlock())
        .expect("her airlock");
    teleport(&mut rig.tw, mate, airlock);
    let stolen = |rig: &Rig| {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let economy = economy.expect("the economy");
        let asset = economy.snapshot().asset(hull).expect("a title");
        asset.stolen.is_some()
    };
    for (line, stands) in [("stolen #{}=covert gone", true), ("release #{}=1", false)] {
        let line = format!("@asset/{}", line.replace("{}", &hull.0.to_string()));
        let events = rig.tw.run(GOD, &line);
        assert_eq!(stolen(&rig), stands, "{line}: {events:?}");
        let heard = events.iter().filter(|(to, _)| *to == Audience::Actor(mate));
        let heard = heard.map(|(_, event)| event).collect::<Vec<_>>();
        assert!(heard.is_empty(), "{line}: {heard:?}");
    }
}

/// **A theft report on the fleet ship takes her from her commander, so they alone are told.** Her
/// command comes by assignment and stops while a report stands; the release gives it back. A mate
/// aboard hears of neither, and nobody hears of a lien, which leaves the command where it was.
#[test]
fn sf1_a_theft_report_on_the_fleet_ship_tells_her_commander() {
    let mut rig = stocked_with(Roster::default());
    let officer = rig.tw.spawn_player("Officer");
    let mate = rig.tw.spawn_player("Mate");
    let hull = tacsim::relay_mobile::fleet_hull(rig.tw.world()).expect("the fleet ship");
    let airlock = tacsim::port::ship::hull_view(rig.tw.world(), hull)
        .and_then(|view| view.airlock())
        .expect("her airlock");
    teleport(&mut rig.tw, officer, airlock);
    teleport(&mut rig.tw, mate, airlock);
    let assign = format!("@asset/assign #{}=#{} Command", hull.0, officer.0);
    let _ = rig.tw.run(GOD, &assign);
    let (command, none) = (serde_json::json!("command"), serde_json::Value::Null);
    for (line, claims, seat) in [
        ("stolen #{}=covert gone", 1, Some(&none)),
        ("release #{}=1", 0, Some(&command)),
        ("lien #{}=#1 100 tacsim.credit", 1, None),
        ("release #{}=1", 0, None),
    ] {
        let line = format!("@asset/{}", line.replace("{}", &hull.0.to_string()));
        let events = rig.tw.run(GOD, &line);
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let asset = economy.and_then(|economy| economy.snapshot().asset(hull));
        let asset = asset.expect("a title");
        assert_eq!(asset.encumbrances.len(), claims, "{line}: {events:?}");
        let frame = last_cockpit_frame(&events, officer);
        let told = frame.map(|frame| frame["bridge"]["seat"].clone());
        assert_eq!(told.as_ref(), seat, "{line}: {events:?}");
        let heard = events.iter().any(|(to, _)| *to == Audience::Actor(mate));
        assert!(!heard, "{line}: {events:?}");
    }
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
