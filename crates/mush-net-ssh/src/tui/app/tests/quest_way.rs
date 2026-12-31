//! What the rail says and where it leads by the server's own count: a payment that settles, a sale that every counter
//! takes, an order at the works, and a quest that only waits to be handed in (plan PT9). The web has the same in
//! `QuestNextStep.test.ts`.

#![cfg(test)]

use super::*;
use crate::tui::exchange_desk::ExchangeTab;
use crate::tui::frame_text;
use crate::tui::quests::GUIDED_TOUR_KEYS;
use crate::tui::recorded_server::{ANSWERED, RecordedServer};
use serde_json::json;

const EXCHANGE: &str = "room.c07_exchange";
const CHANDLERY: &str = "room.c08_chandlery";
const REGISTRY: &str = "room.c05_registry";

fn stand(app: &mut TuiApp, entry: &str) {
    let id = match entry {
        EXCHANGE => "#87",
        CHANDLERY => "#88",
        _ => "#85",
    };
    let atlas = json!({ "pack": "neighborhood.ceres_freeport", "entry": entry });
    app.apply_event(&OutputEvent::Room(RoomView {
        name: entry.into(),
        id: id.into(),
        desc: RichText::plain("A room."),
        contents: vec![],
        exits: vec![],
        zone: None,
        // The hour of the sample of the works feed.
        ambient: [
            (SmolStr::new_static("atlas"), atlas),
            (SmolStr::new_static("ic_time"), json!({ "unix": 292_535 })),
        ]
        .into(),
    }));
}

fn hold(app: &mut TuiApp, good: &str, qty: i64) {
    let items = match qty {
        0 => json!([]),
        _ => json!([{ "good": good, "label": good, "qty": qty }]),
    };
    let ship = json!({
        "hull_id": "#411", "docked": true, "port": "ceres",
        "stowage": {
            "cargo_kg": qty * 1_000, "cargo_limit_kg": 100_000, "tank_kg": 6_000, "tank_limit_kg": 80_000,
            "stores_days": 111, "stores_limit_days": 180, "items": items,
        },
    });
    app.apply_event(&panel(
        PORT_TRADE_FEED,
        json!({ "enabled": true, "venue": "ceres", "listings": [], "ship": ship }),
    ));
}

fn quests(app: &mut TuiApp, active: &[Value], available: &[Value]) {
    let completed: Vec<_> = GUIDED_TOUR_KEYS[..7]
        .iter()
        .map(|key| json!({ "key": key, "title": key }))
        .collect();
    app.apply_event(&panel(
        QUESTS_FEED,
        json!({ "schema": 1, "active": active, "available": available, "completed": completed }),
    ));
}

/// Step 8, whose sale the server leads to the Chandlery.
fn return_load(progress: Value, also_rooms: Value) -> Value {
    json!({
        "key": GUIDED_TOUR_KEYS[7], "title": "A Return Load for Ceres", "category": "guided",
        "turn_in_name": "Ilse Oduya-Brandt", "next_step": "Haul 20 tonnes", "next_room_entry": CHANDLERY,
        "checkpoints": [{
            "id": "return_industrial_parts", "title": "Haul 20 tonnes", "instructions": "+ship/plan ceres",
            "room_entry": CHANDLERY, "also_rooms": also_rooms, "progress": progress,
            "objective": { "kind": "trade", "commodity": "industrial_parts", "quantity": 20 },
        }],
    })
}

fn side(key: &str) -> Value {
    json!({
        "key": key, "title": key, "category": "optional", "next_step": "Look around",
        "checkpoints": [{ "id": "look", "title": "Look around" }],
    })
}

fn rail(app: &TuiApp) -> String {
    let lines = app.quest_rail_lines();
    let lines: Vec<_> = lines.iter().map(ToString::to_string).collect();
    lines.join("\n")
}

#[test]
fn a_sale_whose_payment_settles_is_no_sale_to_do_again() {
    let mut app = app();
    stand(&mut app, EXCHANGE);
    hold(&mut app, "industrial_parts", 0);
    let progress = |have: i64, pending: i64| json!({ "have": have, "need": 20, "pending": pending, "stage": "sell" });
    quests(&mut app, &[return_load(progress(0, 20), json!([]))], &[]);
    let text = rail(&app);
    assert!(text.contains("Next: Sold, payment settling..."), "{text}");
    for wrong in ["0/20", "Route:", "+market/", "+ship/", "Buy", "[HOLD"] {
        assert!(!text.contains(wrong), "{wrong}: {text}");
    }
    assert_eq!(app.port_walk.next_quest_hop(), None);
    let deck = app
        .quests_snap
        .active_ship_target_compartment_for_port(None, Some("ceres"));
    assert_eq!(deck, None);

    // Nor does the deck of her ship, with a part of the goods aboard, or a voyage.
    hold(&mut app, "industrial_parts", 5);
    quests(&mut app, &[return_load(progress(0, 15), json!([]))], &[]);
    let aboard = app.port_walk.quest_stowage_telemetry();
    let deck = app
        .quests_snap
        .active_ship_target_compartment_for_location_with_stowage(
            None,
            Some("ceres"),
            false,
            aboard.as_ref(),
        );
    assert_eq!(deck, None);
    assert_eq!(app.quests_snap.active_destination_port(None), None);

    // A part of it is counted, and the rest is aboard.
    hold(&mut app, "industrial_parts", 8);
    quests(&mut app, &[return_load(progress(12, 0), json!([]))], &[]);
    let text = rail(&app);
    assert!(text.contains("[12/20 sold] [SELL HERE]"), "{text}");
    assert!(text.contains("INDUSTRIAL PARTS: 8/8 u"), "{text}");
    assert!(app.port_walk.next_quest_hop().is_some(), "{text}");
}

#[test]
fn a_purchase_whose_payment_settles_is_not_to_be_made_again() {
    let mut app = app();
    stand(&mut app, EXCHANGE);
    let mut show = |have: i64, pending: i64| {
        hold(&mut app, "metals", have);
        let progress = json!({ "have": have, "need": 20, "pending": pending, "stage": "buy" });
        let quest = json!({
            "key": "side.metals", "title": "Metals", "next_step": "Buy 20 tonnes of metals",
            "checkpoints": [
                {
                    "id": "buy_metals", "title": "Buy 20 tonnes of metals", "room_entry": EXCHANGE,
                    "objective": { "kind": "market_purchase", "commodity": "metals", "quantity": 20 },
                    "progress": progress,
                },
                {
                    "id": "deliver_metals", "title": "Deliver 20 tonnes", "room_entry": "room.p07_receiving",
                    "objective": { "kind": "trade", "commodity": "metals", "quantity": 20 }, "progress": progress,
                },
            ],
        });
        app.quests_overlay.tracked_key = Some("side.metals".to_owned());
        quests(&mut app, &[quest], &[]);
        let needs = app.quests_snap.active_trade_needs(Some("side.metals"));
        let wants: Vec<_> = needs.iter().map(|need| need.target_quantity).collect();
        (rail(&app), wants)
    };
    let (text, wants) = show(0, 0);
    assert!(text.contains("METALS: 0/20"), "{text}");
    assert_eq!(wants, [20, 20]);
    // All of it is agreed, also when a part of it is aboard.
    for (have, pending) in [(0, 20), (15, 5)] {
        let (text, wants) = show(have, pending);
        assert!(text.contains("Next: Bought, payment settling..."), "{text}");
        assert!(!text.contains("METALS:"), "{text}");
        assert!(wants.is_empty(), "{wants:?}");
    }
    // Ten are aboard and five on their way: five are left to buy.
    assert_eq!(show(10, 5).1, [15, 15]);
}

#[test]
fn every_counter_of_the_port_that_takes_the_goods_is_the_right_one() {
    let progress = json!({ "have": 0, "need": 20, "pending": 0, "stage": "sell" });
    // An older server names no other room.
    for (progress, also, right) in [
        (progress, json!(["#87"]), true),
        (Value::Null, Value::Null, false),
    ] {
        let mut app = app();
        hold(&mut app, "industrial_parts", 20);
        quests(&mut app, &[return_load(progress, also)], &[]);
        for (room, leads) in [
            (EXCHANGE, !right),
            (CHANDLERY, false),
            (REGISTRY, true),
            (EXCHANGE, !right),
        ] {
            stand(&mut app, room);
            let text = rail(&app);
            assert!(text.contains("[SELL HERE]"), "{room}: {text}");
            // Only the room of the step is told as the place to be.
            let told = frame_text(&mut app, 200, 60);
            let arrived = told.contains(&format!("Arrived at objective: {room}"));
            assert_eq!(arrived, room == CHANDLERY, "{room}: {told}");
            assert_eq!(
                app.port_walk.next_quest_hop().is_some(),
                leads,
                "{room}: {text}"
            );
        }
    }
}

fn works(stage: &str, pending: i64) -> Value {
    json!({
        "key": "quest.dov_milling", "title": "Make your ore worth more", "category": "optional",
        "next_step": "Have 50 t of ore milled", "next_room_entry": REGISTRY,
        "checkpoints": [
            {
                "id": "mill", "title": "Have 50 t of ore milled", "room_entry": REGISTRY,
                "instructions": "Mine at +ship/plan ahuna, then +works/order metals 5",
                "objective": { "kind": "works_order", "market": "ceres", "recipe": "metals", "runs": 5 },
                "progress": { "have": 0, "need": 5, "pending": pending, "stage": stage },
            },
            {
                "id": "sell_alloy", "title": "Sell 16 t", "room_entry": EXCHANGE,
                "objective": { "kind": "market_sale", "market": "ceres", "commodity": "structural_alloys", "quantity": 16 },
            },
        ],
    })
}

/// The quest is the only one, and no tour is begun.
fn milling(app: &mut TuiApp, stage: &str, pending: i64) {
    app.apply_event(&panel(
        QUESTS_FEED,
        json!({ "schema": 1, "active": [works(stage, pending)] }),
    ));
}

#[test]
fn an_order_at_the_works_says_what_to_do_now_and_its_key_opens_the_works_desk() {
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 1_000);
    // Alloy that is aboard already is not yet the business of the quest.
    hold(&mut server.app, "structural_alloys", 16);
    stand(&mut server.app, REGISTRY);
    let mut show = |stage: &str, pending: i64, order: Option<Value>| {
        let rows: Vec<_> = order
            .into_iter()
            .map(|mut order| {
                order["recipe"] = json!("metals");
                order["quantity"] = json!(5);
                order
            })
            .collect();
        server.frames.get_mut("port.industry").unwrap()["orders"] = json!({ "rows": rows });
        server.change(&["port.industry/orders"]);
        milling(&mut server.app, stage, pending);
        server.pass(ANSWERED * 2);
        rail(&server.app)
    };
    let text = show("order", 0, None);
    assert!(
        text.contains("Next: Order 5 runs of metal ore milling"),
        "{text}"
    );
    for wrong in ["STRUCTURAL ALLOYS", "Ahuna", "ahuna", "Route:"] {
        assert!(!text.contains(wrong), "{wrong}: {text}");
    }
    assert!(text.contains("F11 -> p: +works"), "{text}");
    let bill = json!([{ "good": "metal_ore", "shortfall": 18 }]);
    let text = show(
        "supply",
        5,
        Some(json!({ "phase": "booked", "bill": bill })),
    );
    assert!(
        text.contains("Next: Bring 18 t of metal ore to the works"),
        "{text}"
    );
    let running = json!({ "phase": "running", "progress_units": 9, "total_units": 10 });
    let text = show("working", 5, Some(running));
    assert!(
        text.contains("Next: The works is busy: ready in 2:30"),
        "{text}"
    );
    let text = show("collect", 5, Some(json!({ "phase": "delivered" })));
    assert!(text.contains("Next: Collect 20 t of metals"), "{text}");

    show("order", 0, None);
    server.press(b"\x1b[23~");
    server.press(b"p");
    server.pass(ANSWERED);
    assert!(server.app.exchange_desk.open);
    assert_eq!(server.app.exchange_desk.tab, ExchangeTab::Works);
    let asked = server.asked.iter().any(|it| {
        it.feed == "port.industry" && it.params["recipe"] == "metals" && it.params["quantity"] == 5
    });
    assert!(asked, "what an order of five runs takes");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
}

#[test]
fn a_long_side_quest_leaves_what_waits_to_be_handed_in_on_the_screen() {
    let mut app = app();
    stand(&mut app, EXCHANGE);
    let mut milling = works("order", 0);
    let steps = milling["checkpoints"].as_array_mut().expect("steps");
    steps.insert(1, steps[1].clone());
    for (at, title) in [
        "Have 50 t of metal ore milled at the Freeport Works",
        "Have 20 t of metals made into structural alloy there",
        "Sell 16 t of structural alloy at any counter of Ceres",
    ]
    .into_iter()
    .enumerate()
    {
        milling["checkpoints"][at]["id"] = json!(format!("step_{at}"));
        milling["checkpoints"][at]["title"] = json!(title);
    }
    milling["next_step"] = milling["checkpoints"][0]["title"].clone();
    let mut ready = return_load(Value::Null, Value::Null);
    ready["checkpoints"][0]["live_ready"] = json!(true);
    let people = ["Wren", "Dov"].map(|name| WhoEntry {
        name: name.into(),
        alias: None,
        idle_s: 1,
        conn_s: 1,
        location: None,
        here: true,
        doing: None,
    });
    app.apply_event(&OutputEvent::Who(people.to_vec()));
    // It can be handed in at another counter, and then right here.
    for (here, says) in [
        (false, "Ready to hand in: A Return Load for Ceres"),
        (true, "Ready here: A Return Load for Ceres"),
    ] {
        ready["can_finish_now"] = json!(here);
        quests(&mut app, &[milling.clone(), ready.clone()], &[]);
        app.quests_overlay.tracked_key = Some("quest.dov_milling".to_owned());
        let drawn = frame_text(&mut app, 120, 40);
        // The words of the rail, which is the right column.
        let column = drawn.lines().map(|row| row.chars().skip(97).take(22));
        let column: Vec<String> = column.map(Iterator::collect).collect();
        let words: Vec<_> = column
            .iter()
            .flat_map(|row| row.split_whitespace())
            .collect();
        let words = words.join(" ");
        assert!(words.contains(says), "{drawn}");
        assert!(
            words.contains("Next: Order 5 runs of metal ore milling"),
            "{drawn}"
        );
        assert!(words.contains("[*] Make your ore"), "{drawn}");
    }
}

#[test]
fn the_time_that_the_works_need_runs_on() {
    static NOW: AtomicI64 = AtomicI64::new(1_000);
    let mut server = RecordedServer::new();
    server.app.set_clock(|| NOW.load(Ordering::Relaxed));
    stand(&mut server.app, REGISTRY);
    server.frames.get_mut("port.industry").unwrap()["orders"] = json!({ "rows": [
        { "recipe": "metals", "quantity": 5, "phase": "running", "progress_units": 9, "total_units": 10 },
    ] });
    milling(&mut server.app, "working", 5);
    server.pass(ANSWERED * 2);
    let (_, paints) = server.app.port_feeds_tick(Instant::now());
    assert!(!paints, "nothing has changed in this second");
    NOW.store(1_108, Ordering::Relaxed);
    let (_, paints) = server.app.port_feeds_tick(Instant::now());
    assert!(paints);
    let text = rail(&server.app);
    assert!(text.contains("The works is busy: ready in 0:42"), "{text}");
}

#[test]
fn the_works_of_another_room_are_a_walk_away_and_the_one_key_waits_for_them() {
    let mut app = app();
    stand(&mut app, EXCHANGE);
    milling(&mut app, "order", 0);
    let label = |app: &TuiApp| app.port_walk.walk_quest_quick_action_label();
    assert!(app.port_walk.next_quest_hop().is_some());
    assert_eq!(label(&app), None);
    stand(&mut app, REGISTRY);
    assert_eq!(
        label(&app).as_deref(),
        Some("[Q] f:Open the Works (+works)")
    );
}

#[test]
fn a_side_quest_does_not_take_the_tracker_from_the_tour_nor_hide_what_waits_to_be_handed_in() {
    let mut app = app();
    let (tour, errand) = (GUIDED_TOUR_KEYS[7], "side.errand");
    let load = return_load(Value::Null, Value::Null);
    stand(&mut app, EXCHANGE);
    quests(&mut app, std::slice::from_ref(&load), &[side(errand)]);
    quests(&mut app, &[load.clone(), side(errand)], &[]);
    assert_eq!(app.quests_overlay.tracked_key.as_deref(), Some(tour));

    // The player follows it all the same.
    app.quests_overlay.cycle_tracked(&app.quests_snap);
    let mut ready = load;
    ready["checkpoints"][0]["live_ready"] = json!(true);
    ready["can_check_now"] = json!(true);
    ready["next_room_entry"] = json!(REGISTRY);
    quests(&mut app, &[ready.clone(), side(errand)], &[]);
    let line = "[?] Ready to hand in: A Return Load for Ceres (Ilse Oduya-Brandt) (F11 -> t)";
    for room in [EXCHANGE, CHANDLERY] {
        stand(&mut app, room);
        let text = rail(&app);
        assert!(text.contains(line), "{room}: {text}");
        assert_eq!(app.port_walk.next_quest_hop(), None, "{text}");
    }
    // The keys that the line names show its way.
    app.feed_input(b"\x1b[23~");
    app.feed_input(b"t");
    app.feed_input(b"\x1b");
    assert_eq!(app.quests_overlay.tracked_key.as_deref(), Some(tour));
    let hop = app.port_walk.next_quest_hop().expect("the way");
    assert!(hop.target_room_name.contains("Registry"), "{hop:?}");
    assert!(!rail(&app).contains("Ready to hand in"));

    // An offer that is accepted beside another side quest is followed as before.
    app.quests_overlay.tracked_key = Some(errand.to_owned());
    quests(
        &mut app,
        &[ready.clone(), side(errand)],
        &[side("side.second")],
    );
    quests(&mut app, &[ready, side(errand), side("side.second")], &[]);
    assert_eq!(
        app.quests_overlay.tracked_key.as_deref(),
        Some("side.second")
    );
}

/// The seventh step, with none of its load bought.
fn metals_run(have: i64, stage: &str) -> Value {
    json!({
        "key": GUIDED_TOUR_KEYS[6], "title": "Metals Down the Corridor", "category": "guided",
        "next_step": "Haul 60 tonnes of metals", "next_room_entry": EXCHANGE,
        "checkpoints": [{
            "id": "deliver_metals", "title": "Haul 60 tonnes of metals", "instructions": "+ship/plan stickney",
            "room_entry": "room.p07_receiving",
            "progress": { "have": have, "need": 60, "pending": 0, "stage": stage },
            "objective": {
                "kind": "trade", "commodity": "metals", "quantity": 60, "origin": "ceres", "destination": "stickney",
            },
        }],
    })
}

/// The player stands at Ceres, and the ship lies at `port`, with 60 t of ore.
fn ship_at(app: &mut TuiApp, port: &str) {
    let mut frame = crate::tui::recorded_server::sample("port_trade.json");
    let ship = &mut frame["ship"];
    ship["port_name"] = port.into();
    let row = &mut ship["stowage"]["items"][0];
    row["bid_here"] =
        json!({ "listing": 1, "qty": 90, "unit_price_minor": 100, "price_text": "1.00cr" });
    app.apply_event(&panel(PORT_TRADE_FEED, frame));
}

/// What goes to a locker is no load of a run, so nothing tells the player to buy it before the ship is here.
#[test]
fn a_run_without_its_ship_says_to_wait_for_her() {
    for (port, waits) in [("Ceres Freeport", false), ("Stickney Yards", true)] {
        let mut app = app();
        stand(&mut app, EXCHANGE);
        ship_at(&mut app, port);
        quests(&mut app, &[metals_run(0, "buy")], &[]);
        let said = "60 t of metal concentrate, bought here once your ship is here.";
        assert_eq!(rail(&app).contains(said), waits, "{}", rail(&app));
        assert_eq!(
            rail(&app).contains("+market/list"),
            !waits,
            "{}",
            rail(&app)
        );
        app.feed_input(b"\x1bc");
        let sky = frame_text(&mut app, 260, 40);
        let bar = "Buy cargo once your ship is here";
        assert_eq!(sky.contains(bar), waits, "{port}\n{sky}");
    }
}

/// The hold holds the load of the run, and Ceres buys it too. It stays aboard for Stickney.
#[test]
fn the_sale_of_the_hold_leaves_the_load_of_a_run() {
    for (have, stays) in [(3, true), (0, false)] {
        let mut app = app();
        stand(&mut app, EXCHANGE);
        ship_at(&mut app, "Ceres Freeport");
        quests(&mut app, &[metals_run(have, "buy")], &[]);
        app.feed_input(b"\x14i");
        app.feed_input(b"v");
        let screen = frame_text(&mut app, 120, 40);
        let row = "sold on its own row: metal concentrate";
        assert_eq!(screen.contains(row), stays, "{have}\n{screen}");
        let sells = "sell the 1 lot that sells here";
        assert_eq!(screen.contains(sells), !stays, "{have}\n{screen}");
    }
}
