//! Steps 7 and 8 of the guided tour, a haul to Stickney Yards and one back: what a pilot is shown and led
//! to (plan PT8). The web has the same in `TourHaul.test.ts`.

#![cfg(test)]

use super::*;
use crate::tui::action_bar::ActionSlotCommand;
use crate::tui::frame_text;
use crate::tui::quests::{GUIDED_TOUR_KEYS, render_quest_sheet_lines_full};
use serde_json::json;

const FIRST_READINGS: &str = "quest.qureshi_first_readings";

fn first_readings() -> Value {
    json!({
        "key": FIRST_READINGS, "title": "Wide first, then close", "category": "optional",
        "next_step": "Complete an ordinary surface scan",
        "checkpoints": [{ "id": "scan", "title": "Scan", "instructions": "+tv/1 scan go" }],
    })
}

/// Step 7. The purchase is not recorded: the server names its room, at Ceres.
fn metals() -> Value {
    let objective =
        |kind: &str| json!({ "kind": kind, "mode": "", "commodity": "metals", "quantity": 60 });
    json!({
        "key": GUIDED_TOUR_KEYS[6], "title": "Metals Down the Corridor", "category": "guided",
        "next_step": "Buy 60 tonnes of metals", "next_room_entry": "room.c07_exchange",
        "checkpoints": [
            {
                "id": "buy_metals", "title": "Buy 60 tonnes of metals", "instructions": "+market/buy metals 60 go",
                "room_entry": "room.c07_exchange", "objective": objective("market_purchase"),
            },
            {
                "id": "deliver_metals", "title": "Deliver 60 tonnes of metals", "instructions": "+ship/plan stickney",
                "room_entry": "room.p07_receiving", "objective": objective("trade"),
            },
        ],
    })
}

fn return_load() -> Value {
    json!({
        "key": GUIDED_TOUR_KEYS[7], "title": "A Return Load for Ceres", "category": "guided",
        "giver_name": "Jonas", "accept_cmd": "+quest/accept #331=tok",
        "next_step": "Haul 20 tonnes of industrial parts", "checkpoints": [],
    })
}

fn quests(app: &mut TuiApp, active: &[Value], available: &[Value], done: usize) {
    let completed: Vec<_> = GUIDED_TOUR_KEYS[..done]
        .iter()
        .map(|key| json!({ "key": key, "title": key }))
        .collect();
    app.apply_event(&panel(
        QUESTS_FEED,
        json!({ "schema": 1, "active": active, "available": available, "completed": completed }),
    ));
}

fn rail(app: &TuiApp) -> String {
    let lines = app.quest_rail_lines();
    let lines: Vec<_> = lines.iter().map(ToString::to_string).collect();
    lines.join("\n")
}

/// The room of the ship at the berth of Stickney Yards, or under way.
fn deck(app: &mut TuiApp, id: &str, room: &str, port: Option<&str>) {
    let ambient = json!({
        "mode": "interior", "unit": "dray", "room": room, "hull_id": "#411", "hull_name": "Salt Moth",
        "docked": port.is_some(), "port": port,
    });
    app.apply_event(&OutputEvent::Room(RoomView {
        name: format!("Salt Moth - {room}"),
        id: id.into(),
        desc: RichText::plain("A room."),
        contents: vec![],
        exits: vec![],
        zone: None,
        ambient: [(SmolStr::new_static("tacsim"), ambient)].into(),
    }));
}

fn docked_with_metals(qty: i64) -> TuiApp {
    let mut app = app();
    deck(&mut app, "#201", "bridge", Some("stickney_port"));
    let ship = json!({
        "hull_id": "#411", "docked": true, "port": "stickney",
        "stowage": {
            "cargo_kg": qty * 1_000, "cargo_limit_kg": 100_000, "tank_kg": 6_000, "tank_limit_kg": 80_000,
            "stores_days": 111, "stores_limit_days": 180,
            "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": qty }],
        },
    });
    app.apply_event(&panel(
        PORT_TRADE_FEED,
        json!({ "enabled": true, "venue": "stickney", "listings": [], "ship": ship }),
    ));
    quests(&mut app, &[metals()], &[], 6);
    app
}

#[test]
fn the_next_step_of_the_tour_comes_before_an_optional_quest() {
    let mut app = app();
    quests(&mut app, &[first_readings(), metals()], &[], 6);
    assert!(rail(&app).contains("Metals Down the Corridor"));

    // Jonas took the goods, and offers the way back.
    quests(&mut app, &[first_readings()], &[return_load()], 7);
    let text = rail(&app);
    assert!(
        text.contains("A Return Load for Ceres [Step 8/8]"),
        "{text}"
    );
    assert!(!text.contains("ordinary surface scan"), "{text}");
    // In another room the way leads back to him, also past somebody else who offers something.
    let errand = json!({ "key": "side.errand", "title": "An Errand", "giver_name": "Wren" });
    for available in [vec![], vec![errand]] {
        quests(&mut app, &[first_readings()], &available, 7);
        let text = rail(&app);
        assert!(text.contains("Next (8/8): Return Load"), "{text}");
        let offers = !available.is_empty();
        assert_eq!(text.contains("1 offer here"), offers, "{text}");
    }

    // The other quest is a press away, and stays until the tour moves on.
    app.quests_overlay.cycle_tracked(&app.quests_snap);
    quests(&mut app, &[first_readings()], &[return_load()], 7);
    let text = rail(&app);
    assert!(text.contains("ordinary surface scan"), "{text}");
    assert!(text.starts_with("[!] 1 offer here"), "it is seen: {text}");
    quests(&mut app, &[first_readings(), return_load()], &[], 7);
    assert!(rail(&app).contains("A Return Load for Ceres"));
    app.quests_overlay.cycle_tracked(&app.quests_snap);
    app.quests_overlay.cycle_tracked(&app.quests_snap);
    // With the tour done the other quest is all that is left, and so it is before the tour.
    for done in [8, 0] {
        quests(&mut app, &[first_readings()], &[], done);
        assert!(rail(&app).contains("ordinary surface scan"), "{done}");
    }
}

/// F11 opens the window with what the rail names, so that the key that it names works.
#[test]
fn the_keys_of_the_rail_accept_the_next_step_beside_an_optional_quest() {
    let mut app = app();
    quests(&mut app, &[first_readings()], &[return_load()], 7);
    let text = rail(&app);
    assert!(text.contains("F11 -> a: Accept Quest"), "{text}");
    app.feed_input(b"\x1b[23~");
    assert_eq!(app.feed_input(b"a").submit, ["+quest/accept #331=tok"]);
    app.feed_input(b"\x1b");

    // Whoever follows the other quest finds that one.
    app.quests_overlay.cycle_tracked(&app.quests_snap);
    app.quests_overlay.open_for(&app.quests_snap);
    assert_eq!(app.quests_overlay.tab, QuestTab::Active);
}

/// What can be turned in here goes first, as the badge and the first line of the rail say.
#[test]
fn a_quest_that_can_be_turned_in_comes_before_an_offer() {
    let mut ready = first_readings();
    ready["can_finish_now"] = json!(true);
    ready["finish_cmd"] = json!("+quest/finish #330=tok");
    let errand = json!({
        "key": "side.errand", "title": "An Errand", "giver_name": "Wren", "accept_cmd": "+quest/accept #332=tok",
    });
    for (offered, says, accept) in [
        (
            vec![errand.clone(), return_load()],
            "F11 -> Tab -> a: Accept Quest",
            "+quest/accept #331=tok",
        ),
        (
            vec![errand],
            "[!] 1 offer here (F11 -> Tab -> a)",
            "+quest/accept #332=tok",
        ),
    ] {
        let mut app = app();
        quests(&mut app, &[ready.clone()], &offered, 7);
        let text = rail(&app);
        let first = "[?] Ready here: Wide first, then close (F11)";
        assert!(text.starts_with(first), "{text}");
        assert!(text.contains(says), "{text}");
        app.feed_input(b"\x1b[23~");
        assert_eq!(app.feed_input(b"\r").submit, ["+quest/finish #330=tok"]);
        app.feed_input(b"\x1b");
        app.feed_input(b"\x1b[23~");
        app.feed_input(b"\t");
        assert_eq!(app.feed_input(b"a").submit, [accept]);
    }
}

/// The sheet names the key only where the window has no other quest for it.
#[test]
fn the_sheet_gives_no_key_that_does_something_else() {
    let mut app = app();
    let sheet = |app: &TuiApp| {
        let lines = render_quest_sheet_lines_full(&app.quests_snap, None, None, Some("ceres"));
        let lines: Vec<_> = lines.iter().map(ToString::to_string).collect();
        lines.join("\n")
    };
    let errand = json!({ "key": "side.errand", "title": "An Errand", "giver_name": "Wren" });
    for (active, offered, named) in [
        (vec![], vec![], true),
        (vec![first_readings()], vec![], false),
        (vec![], vec![errand], false),
    ] {
        quests(&mut app, &active, &offered, 7);
        let text = sheet(&app);
        assert!(text.contains("Sail: +ship/plan stickney"), "{text}");
        assert_eq!(text.contains("[F11 -> p]"), named, "{text}");
    }
}

#[test]
fn the_palette_goes_from_the_other_quest_back_to_the_tour() {
    let mut app = app();
    quests(&mut app, &[first_readings()], &[], 7);
    for (says, place, tracked) in [
        ("Wide first, then close", "2/2", Some(FIRST_READINGS)),
        ("the next step of the tour", "1/2", None),
    ] {
        app.feed_input(b"\x0bcycle");
        let text = frame_text(&mut app, 160, 40);
        assert!(text.contains(&format!("Quest ({place})")), "{text}");
        assert!(
            text.contains(&format!("Switch tracker to {says}")),
            "{text}"
        );
        app.feed_input(b"\r");
        assert_eq!(app.quests_overlay.tracked_key.as_deref(), tracked);
        let text = frame_text(&mut app, 160, 40);
        assert!(text.contains(&format!("Now tracking: {says}")), "{text}");
    }
    // With nothing else to follow there is no such entry.
    quests(&mut app, &[first_readings()], &[], 8);
    app.feed_input(b"\x0bcycle");
    let text = frame_text(&mut app, 160, 40);
    assert!(!text.contains("Cycle Tracked"), "{text}");
}

#[test]
fn a_quest_that_is_accepted_from_any_window_is_the_one_that_the_player_picked() {
    let mut app = app();
    quests(&mut app, &[], &[first_readings()], 7);
    // The next frame can be about something else.
    quests(&mut app, &[], &[first_readings()], 7);
    quests(&mut app, &[first_readings()], &[], 7);
    let text = rail(&app);
    assert!(text.contains("ordinary surface scan"), "{text}");
}

#[test]
fn at_the_port_of_sale_the_badge_says_to_sell_and_the_way_leads_there() {
    let app = docked_with_metals(76);
    let text = rail(&app);
    assert!(
        text.contains("Deliver 60 tonnes of metals [SELL HERE]"),
        "{text}"
    );
    assert!(!text.contains("[LOADED -> SAIL]"), "{text}");
    let snap = &app.quests_snap;
    let hold = app.port_walk.quest_stowage_telemetry();
    let room = |port| snap.active_objective_room_with_stowage(None, hold.as_ref(), Some(port));
    assert_eq!(room("stickney").unwrap().0, "room.p07_receiving");
    assert_eq!(room("ceres").unwrap().0, "room.c07_exchange");
    let deck = snap.active_ship_target_compartment_for_location_with_stowage(
        None,
        Some("stickney"),
        false,
        hold.as_ref(),
    );
    assert_eq!(deck, Some("airlock"), "and not the bridge");
    // With nothing aboard there is nothing to sell.
    let empty = docked_with_metals(0);
    let hold = empty.port_walk.quest_stowage_telemetry();
    let room = snap.active_objective_room_with_stowage(None, hold.as_ref(), Some("stickney"));
    assert_eq!(room.unwrap().0, "room.c07_exchange");
}

#[test]
fn from_the_helm_the_way_leads_out_and_walks_to_the_airlock() {
    let mut app = docked_with_metals(76);
    app.port_walk.set_seated_at_helm(true);
    let hop = app.port_walk.next_quest_hop().expect("the way out");
    assert_eq!(hop.next_exit_command, "goto passage");
    assert!(hop.target_room_name.contains("Cycle Ashore"), "{hop:?}");
    let bar = app.context_action_bar().expect("the bar of the helm");
    assert_eq!(bar.slot(1).unwrap().label, "Step Ashore");
    let leave = ActionSlotCommand::Prefill("+ship/leave".to_owned());
    assert_eq!(bar.slot(3).unwrap().command, leave, "she lies at a berth");

    let mut r = InputResult::default();
    assert!(app.trigger_context_action_slot(1, &mut r));
    assert_eq!(r.submit, ["+helm/station off", "goto passage"]);
    assert!(!app.port_walk.seated_at_helm());
    deck(&mut app, "#202", "passage", Some("stickney_port"));
    assert_eq!(app.pixel_take_orders(), ["goto airlock"]);
    deck(&mut app, "#203", "airlock", Some("stickney_port"));
    assert_eq!(app.pixel_take_orders(), ["+ship/leave"]);
}

#[test]
fn the_key_that_ends_her_passage_asks_first() {
    let mut app = TuiApp::new(ClientCaps {
        width: 160,
        height: 40,
        ..caps()
    });
    deck(&mut app, "#201", "bridge", None);
    app.pixel.probe_sent(Instant::now());
    app.pixel.graphics_reply(true);
    app.feed_input(b"\x07");
    app.port_walk.set_seated_at_helm(true);
    app.pixel.switch_kind_live(PictureKind::SpaceCockpit);
    app.apply_event(&cockpit_frame(with_orders(json!({ "contacts": [] }), &[])));
    assert_eq!(app.feed_input(b"u").submit, [""; 0]);
    let text = frame_text(&mut app, 160, 40);
    assert!(text.contains("takes her off her passage"), "{text}");
    app.asks_key.let_go();
    assert_eq!(app.feed_input(b"u").submit, ["+helm/decouple"]);
    // What does not end anything goes at once.
    assert_eq!(app.feed_input(b"x").submit, ["+helm/thrust 0"]);
}
