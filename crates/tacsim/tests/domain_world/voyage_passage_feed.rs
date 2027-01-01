//! Doc 53 unit CL.7: a passage before it is filed. `port.passage` and `+ship/undock` agree.

use super::*;

/// What `port.passage` answers `who`, two seconds after the last question.
pub(super) fn feed_passage(
    rig: &mut Rig,
    who: ObjId,
    asked: serde_json::Value,
) -> serde_json::Value {
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 2);
    let feed = tacsim::port_passage_feed::PORT_PASSAGE_FEED;
    support::pull_feed(&mut rig.tw, who, feed, asked)
}

/// B-575: `+ship/plan` and the refusal `why` have the same line of what would fit. Of a mining site it is
/// of a throttle, and when that is of what is aboard it is the one that `port.passage` has, or what is
/// missing when there is none. Of another port it is of the fuel aboard, and the frame has the arrival
/// that fits. A body in open space has no such line, since the server chooses the throttle.
fn hold_the_hint(
    rig: &mut Rig,
    who: ObjId,
    asked: &str,
    (passage, why): (&serde_json::Value, &str),
) {
    let plan = run(&mut rig.tw, who, &format!("+ship/plan {asked}"));
    let told = hint_lines(why);
    assert_eq!(told, hint_lines(&plan), "{why}\n{plan}");
    if !plan.starts_with("Plan for ") {
        assert!(told.is_empty(), "no line for a body in open space: {why}");
        return;
    }
    let [told] = told[..] else {
        panic!("one line of what would fit: {why}");
    };
    if told.starts_with("Arrival:") {
        let tank = passage["tank_t"].as_u64().expect("a figure");
        // But for the 1 t that she keeps for maneuvers.
        let burns = tank.saturating_sub(1);
        let rows = passage["arrivals"].as_array().expect("the arrivals");
        let fits = rows.iter().find(|row| row["fits"] == true);
        assert_eq!(
            told.contains(&format!("fuel={burns} fits")),
            fits.is_some(),
            "{told}"
        );
        assert!(fits.is_none_or(|row| row["tank_short_t"] == 0), "{fits:?}");
        return;
    }
    if told.contains("the tank and locker full") {
        return;
    }
    let fits = &passage["throttle_that_fits"];
    if fits.is_object() {
        let (throttle, burn) = (&fits["throttle_permille"], &fits["burn_t"]);
        let aboard = format!("as they stand, throttle={throttle} fits");
        assert!(told.contains(&aboard), "{told}: {fits}");
        assert!(told.contains(&format!("burn {burn} t")), "{told}: {fits}");
    } else {
        assert!(told.contains("Throttle: no throttle from "), "{told}");
        assert!(told.ends_with(" short."), "{told}");
    }
}

/// Each port of `frame` says what it is and why one goes there, as `content/places.json` has it.
/// `+ship/plan` names them all with the first, and one port that is asked for has all of it. The
/// heading stays the first line.
fn hold_the_texts(rig: &mut Rig, who: ObjId, frame: &serde_json::Value) {
    let ports = frame["destinations"].as_array().expect("the ports");
    assert_eq!(frame["from"]["about"], support::place_text("ceres_port"));
    let all = run(&mut rig.tw, who, "+ship/plan");
    let all: Vec<&str> = all.lines().collect();
    for port in ports {
        let text = support::place_text(port["port"].as_str().expect("an entry"));
        assert_eq!(port["about"], text, "{port}");
        let heading = format!("Plan for {}", port["port_name"].as_str().expect("a name"));
        let at = all.iter().position(|line| line.starts_with(&heading));
        let kind = format!("{}.", text["kind"].as_str().expect("words"));
        assert_eq!(all[at.expect("its plan") + 1], kind, "{all:?}");
        let venue = port["venue"].as_str().expect("a word");
        let one = run(&mut rig.tw, who, &format!("+ship/plan {venue}"));
        let one: Vec<&str> = one.lines().collect();
        assert!(one[0].starts_with(&heading), "{one:?}");
        assert_eq!([one[1], one[2]], [&text["about"], &text["why"]], "{one:?}");
    }
}

/// Hold the verdict of `port.passage` for `to` to what `+ship/undock` then does: it takes her for the
/// passage that the feed worked out, or refuses with the feed's line. Staff stand the clearance down
/// again. Whether she was taken.
fn hold_the_passage(
    rig: &mut Rig,
    who: ObjId,
    hull: ObjId,
    to: &str,
    throttle: Option<u64>,
) -> bool {
    let asked = serde_json::json!({ "to": to, "throttle": throttle });
    let frame = feed_passage(rig, who, asked);
    assert_eq!(
        frame["refused_text"],
        serde_json::Value::Null,
        "{to}: {frame}"
    );
    let passage = &frame["passage"];
    let why = passage["depart_blocked_text"].as_str();
    assert_eq!(passage["can_depart"], why.is_none(), "{passage}");
    let typed = throttle.map_or_else(String::new, |permille| format!(" throttle={permille}"));
    let (out, _) = undock(rig, who, &format!("+ship/undock {to}{typed}"));
    if let Some(why) = why {
        assert_eq!(out.trim(), why, "{to}");
        hold_the_hint(rig, who, &format!("{to}{typed}"), (passage, why));
        assert_eq!(voyage(&rig.tw, hull).and_then(|v| v.pending), None);
        return false;
    }
    let filed = voyage(&rig.tw, hull).and_then(|v| v.pending).expect(&out);
    let plan = &filed.plan;
    assert_eq!(passage["to"]["venue"], filed.to_venue.as_str(), "{to}");
    assert_eq!(passage["route"], plan.route.as_str(), "{to}");
    assert_eq!(passage["burn_t"], plan.burn_t, "{to}");
    assert_eq!(passage["crew_days"], plan.crew_days, "{to}");
    assert_eq!(passage["total_ic_secs"], plan.total_s, "{to}");
    assert_eq!(passage["throttle_permille"], plan.throttle_permille, "{to}");
    assert_eq!(passage["payload_kg"], filed.payload_kg, "{to}");
    let line = format!("@tacsim/port clear #{}", hull.0);
    let out = run(&mut rig.tw, GOD, &line);
    assert!(out.contains("stood down"), "{out}");
    true
}

/// **For every destination, `can_depart` of `port.passage` is what `+ship/undock` then does**, with a
/// full ship, an empty one and one that is short of fuel. The last leaves at the highest throttle that
/// fits what is aboard, and not at one more. The query writes nothing.
#[test]
fn the_passage_query_agrees_with_the_departure() {
    let mut rig = stocked();
    set_rate(&mut rig.tw, 24);
    let mut held = std::collections::BTreeSet::new();
    for (n, (who, ship, tank, locker)) in [
        ("Full", "Salt Moth", 80, 120),
        ("Empty", "Grey Tern", 0, 0),
        ("Short", "Tally Finch", 30, 90),
    ]
    .into_iter()
    .enumerate()
    {
        let n = u64::try_from(n).expect("a number");
        let seed = i64::try_from(n).expect("a number") + 1;
        let (pilot, row) = chartered_as(&mut rig, who, seed, ship);
        let (hull, vault) = (ObjId(row.hull), hold_vault(&rig.tw, &row));
        for (k, (good, qty)) in [("metals", 90), ("propellant", tank), ("provisions", locker)]
            .into_iter()
            .enumerate()
        {
            let lot = 900 + 10 * n + u64::try_from(k).expect("a number");
            if qty > 0 {
                seed_pool(&mut rig, vault, good, qty, LotId(lot));
            }
        }
        board_as(&mut rig, pilot, ship);
        let _ = rig.tw.take_module_ops();
        let frame = feed_passage(&mut rig, pilot, serde_json::json!({}));
        assert_eq!(frame["passage"], serde_json::Value::Null);
        assert_eq!(frame["from"]["venue"], "ceres", "{frame}");
        let listed = frame["destinations"].as_array().expect("the ports").clone();
        let venues: Vec<&str> = listed
            .iter()
            .map(|dest| dest["venue"].as_str().expect("a word"))
            .collect();
        let def = port_def("ceres_port");
        assert_eq!(
            venues,
            def.routes
                .keys()
                .map(CanonicalId::as_str)
                .collect::<Vec<_>>()
        );
        hold_the_texts(&mut rig, pilot, &frame);
        // An outer body is no port, and is taken all the same.
        for to in venues.into_iter().chain(["neptune"]) {
            held.insert((who, hold_the_passage(&mut rig, pilot, hull, to, None)));
        }
        assert!(drain(&mut rig.tw).is_empty(), "the query submits nothing");

        let ask = serde_json::json!({ "to": "stickney" });
        let passage = feed_passage(&mut rig, pilot, ask)["passage"].clone();
        let short = passage["tank_short_t"].as_u64().expect("a figure");
        let burn = passage["burn_t"].as_u64().expect("a figure");
        assert_eq!(short > 0, burn > tank, "{passage}");
        assert!(short >= burn.saturating_sub(tank), "{passage}");
        assert_eq!(passage["throttle_that_fits"], serde_json::Value::Null);
        if who == "Short" {
            // The highest throttle at which what is aboard is enough: a slower flight still is one.
            let burn_at = |rig: &mut Rig, throttle: u64| {
                let ask = serde_json::json!({ "to": "stickney", "throttle": throttle });
                let passage = &feed_passage(rig, pilot, ask)["passage"];
                passage["tank_short_t"].as_u64().expect("a figure")
            };
            let (mut fits, mut over) = (250, 1_000);
            while over - fits > 1 {
                let mid = (fits + over) / 2;
                if burn_at(&mut rig, mid) == 0 {
                    fits = mid;
                } else {
                    over = mid;
                }
            }
            assert!(hold_the_passage(
                &mut rig,
                pilot,
                hull,
                "stickney",
                Some(fits)
            ));
            assert!(!hold_the_passage(
                &mut rig,
                pilot,
                hull,
                "stickney",
                Some(fits + 1)
            ));
        }
    }
    for (who, taken) in [
        ("Full", true),
        ("Full", false),
        ("Empty", false),
        ("Short", false),
    ] {
        assert!(
            held.contains(&(who, taken)),
            "{who} was never {taken}: {held:?}"
        );
    }
}

/// **The fuel that she is short of is enough once it is aboard** (tour of 2026-12-27): it weighs too, and
/// the burn is that of the ship with it aboard. Less is refused. `+ship/plan` says the same.
#[test]
fn the_fuel_short_is_enough_when_it_is_bought() {
    for (seed, throttle) in [(1, None), (2, Some(500))] {
        let mut rig = stocked();
        let (pilot, row) = chartered(&mut rig, "Pilot", seed);
        let hold = hold_vault(&rig.tw, &row);
        for (lot, good, qty) in [
            (901, "industrial_parts", 20),
            (902, "propellant", 6),
            (903, "provisions", 111),
        ] {
            seed_pool(&mut rig, hold, good, qty, LotId(lot));
        }
        board(&mut rig, pilot);
        let ask = serde_json::json!({ "to": "stickney", "throttle": throttle });
        let typed = throttle.map_or_else(String::new, |t: u32| format!(" throttle={t}"));
        let passage = feed_passage(&mut rig, pilot, ask.clone())["passage"].clone();
        let figure = |key: &str| passage[key].as_u64().expect(key);
        let short = figure("tank_short_t");
        assert_eq!(figure("tank_needed_t"), 6 + short, "{passage}");
        assert_eq!(figure("maneuver_t"), 1, "{passage}");
        assert_eq!(short, figure("burn_t") + 1 - 6, "{passage}");
        let plan = run(&mut rig.tw, pilot, &format!("+ship/plan stickney{typed}"));
        let said = format!(
            "(tank 6 t; {short} t short with 1 t for maneuvers, the weight of that fuel counted)"
        );
        assert!(plan.contains(&said), "{said}: {plan}");

        seed_pool(&mut rig, hold, "propellant", short - 6, LotId(904));
        let nearly = feed_passage(&mut rig, pilot, ask.clone())["passage"].clone();
        assert_eq!(nearly["can_depart"], false, "{nearly}");
        assert_eq!(nearly["tank_short_t"], 6, "{nearly}");
        seed_pool(&mut rig, hold, "propellant", 6, LotId(905));
        let enough = feed_passage(&mut rig, pilot, ask)["passage"].clone();
        assert_eq!(enough["can_depart"], true, "{enough}");
        assert_eq!(enough["tank_short_t"], 0, "{enough}");
    }
}

/// The figures are those that `+ship/plan` prints for the ship as she is loaded, to her captain ashore
/// too, since fuel is bought there (B-574). A question that names no port that she clears for gets the
/// line of the command, and so does one whose ship is on her way.
#[test]
fn a_captain_ashore_reads_the_burn_of_the_ship_as_she_is_loaded() {
    let mut rig = stocked();
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    load(&mut rig, &row, 60, 60);
    let ask = serde_json::json!({ "to": "Stick", "via": "kirkwood", "throttle": 800 });
    let frame = feed_passage(&mut rig, pilot, ask.clone());
    let passage = &frame["passage"];
    let plan = run(
        &mut rig.tw,
        pilot,
        "+ship/plan stickney via=kirkwood throttle=800",
    );
    let burn = plan_numbers(&plan, "Burn ", "(tank ").expect(&plan);
    let stores = plan_numbers(&plan, "Stores ", "(locker ").expect(&plan);
    let figure = |key: &str| passage[key].as_u64().expect(key);
    assert_eq!((figure("burn_t"), figure("tank_t")), burn, "{passage}");
    assert_eq!((figure("crew_days"), figure("stores_crew_days")), stores);
    assert_eq!(
        passage["waypoints"][0]["via"], "kirkwood_depot",
        "{passage}"
    );
    let duty = passage["duty_estimate_text"].as_str();
    assert_eq!(plan.contains("Kirkwood duty"), duty.is_some(), "{plan}");
    if let Some(duty) = duty {
        assert!(
            plan.contains(&format!("Kirkwood duty ~{duty} on ")),
            "{plan}"
        );
    }
    assert_eq!(passage["can_depart"], false);
    assert_eq!(
        passage["depart_blocked_text"],
        "You undock from aboard the Salt Moth."
    );
    // The room for a good is the one that the plan prints for this port's board.
    let room = passage["room"].as_array().expect("the room");
    let told = room.iter().filter(|good| {
        let text = |key: &str| good[key].as_str().unwrap_or_default().to_owned();
        let (label, cut) = (text("good_label"), text("cut_by_text"));
        ["t", "crew-days"]
            .iter()
            .any(|unit| plan.contains(&format!("{label} {} {unit} ({cut})", good["units"])))
    });
    assert!(told.count() > 0, "{room:?}: {plan}");
    // No price of the other port is in it.
    let mut prices = passage.to_string();
    prices.retain(|c| !c.is_whitespace());
    assert!(!prices.contains("price"), "{prices}");

    board(&mut rig, pilot);
    let aboard = feed_passage(&mut rig, pilot, ask.clone());
    assert_eq!(aboard["passage"]["burn_t"], passage["burn_t"], "{aboard}");
    assert_eq!(aboard["passage"]["can_depart"], true, "{aboard}");

    let refused = |rig: &mut Rig, who: ObjId, asked: serde_json::Value| {
        let frame = feed_passage(rig, who, asked);
        assert_eq!(frame["passage"], serde_json::Value::Null, "{frame}");
        frame["refused_text"].as_str().expect("a line").to_owned()
    };
    for (to, more) in [
        ("nowhere", ""),
        ("stickney", " via=nowhere"),
        ("stickney", " throttle=1"),
    ] {
        let mut asked = serde_json::json!({ "to": to });
        if let Some((key, value)) = more.trim().split_once('=') {
            asked[key] = value.parse::<u32>().map_or(value.into(), Into::into);
        }
        let why = refused(&mut rig, pilot, asked);
        let said = run(&mut rig.tw, pilot, &format!("+ship/undock {to}{more}"));
        assert_eq!(said.trim(), why);
    }
    // Whoever has no ship reads of none, aboard hers or not.
    let guest = guest_aboard(&mut rig, &row);
    let frame = feed_passage(&mut rig, guest, serde_json::json!({ "to": "stickney" }));
    assert_eq!(frame["hull_id"], serde_json::Value::Null);
    assert_eq!(frame["destinations"], serde_json::json!([]));
    let why = frame["refused_text"].as_str().expect("a line").to_owned();
    assert_eq!(run(&mut rig.tw, guest, "+ship/plan stickney").trim(), why);

    let _ = undock_and_burn(&mut rig, pilot, ObjId(row.hull));
    let (_, queued) = fire(&mut rig);
    land_quietly(&mut rig, &queued);
    let why = refused(&mut rig, pilot, ask);
    let said = run(&mut rig.tw, pilot, "+ship/plan stickney");
    assert_eq!(said.trim(), why);
    assert!(why.contains("is under way"), "{why}");
}

/// A passage is planned for one reader 8 times at once, and then once in two seconds. A question past
/// that says when to ask again, and the list of ports is there all the same.
#[test]
fn the_passage_query_has_a_limit() {
    let (mut rig, pilot, _) = aboard_with_load(1, 60, 60);
    let mut ask = |to: serde_json::Value| {
        let feed = tacsim::port_passage_feed::PORT_PASSAGE_FEED;
        support::pull_feed(&mut rig.tw, pilot, feed, serde_json::json!({ "to": to }))
    };
    for n in 1..=8 {
        let frame = ask("stickney".into());
        assert!(frame["passage"].is_object(), "{n}: {frame}");
        assert_eq!(frame["ask_again_utc"], serde_json::Value::Null);
    }
    let frame = ask("stickney".into());
    assert_eq!(frame["passage"], serde_json::Value::Null, "{frame}");
    assert!(frame["refused_text"].is_string(), "{frame}");
    let now = frame["now_utc"].as_i64().expect("a moment");
    assert_eq!(frame["ask_again_utc"], now + 2);
    let listed = ask(serde_json::Value::Null);
    assert_eq!(listed["refused_text"], serde_json::Value::Null, "{listed}");
    assert_eq!(listed["destinations"], frame["destinations"]);
    rig.tw.set_now(now + 2);
    let feed = tacsim::port_passage_feed::PORT_PASSAGE_FEED;
    let asked = serde_json::json!({ "to": "stickney" });
    let frame = support::pull_feed(&mut rig.tw, pilot, feed, asked);
    assert!(frame["passage"].is_object(), "{frame}");
    let long = serde_json::json!({ "to": "stickney".repeat(40) });
    assert_eq!(support::query(&mut rig.tw, pilot, feed, long), None);
}
