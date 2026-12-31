//! The bars of the rigs that do something, from the frames of the server to the screen, and the keys that are off meanwhile.

#![cfg(test)]

use serde_json::json;

use super::super::super::pad::tests::{MINING, SCANNED, map, told};
use super::pad::{enters, hears, landed, room};
use super::*;

const IC: i64 = 900_000;

fn scan() -> Value {
    json!({ "kind": "scan", "started_ic": IC, "due_ic": IC + 600 })
}

fn mine() -> Value {
    json!({ "kind": "mine", "started_ic": IC, "due_ic": IC + 24 * 70, "k": 2, "cycles": 4, "ore": "carbon ore" })
}

/// A room of the ship with this number, with `rigs` out.
fn ship(hull: u64, rigs: &[u8]) -> Value {
    let rigs: Vec<_> = rigs
        .iter()
        .map(|slot| json!({ "slot": slot, "state": "out" }))
        .collect();
    json!({ "ic_time": { "unix": IC }, "tacsim": { "mode": "interior", "hull_id": format!("#{hull}"), "hull_name": "Salt Moth",
        "unit": "tacsim.unit.dray_p", "room": "bay", "docked": true, "settled_pad": true, "port": "ahuna_port", "rigs": rigs } })
}

fn says(app: &mut TuiApp, hull: u64, slot: u8, doing: Value) {
    let rig = json!({ "slot": slot, "hull": hull, "state": "out", "doing": doing });
    hears(app, TV_STATUS_FEED, json!({ "rig": rig }));
}

/// The rows of the screen, with their numbers, that have the bar of a rig.
fn bars(app: &mut TuiApp, width: u16) -> Vec<(u16, String)> {
    let buf = painted(app, width, 40);
    (0..40)
        .map(|y| {
            let row: String = (0..width).map(|x| buf[(x, y)].symbol()).collect();
            (y, row)
        })
        .filter(|(_, row)| row.starts_with(" Rig ") && !row.contains("Rig Status"))
        .map(|(y, row)| (y, row.split_whitespace().collect::<Vec<_>>().join(" ")))
        .collect()
}

fn words(app: &mut TuiApp) -> Vec<String> {
    bars(app, 120).into_iter().map(|(_, row)| row).collect()
}

/// How many cells of the first bar are done.
fn done(app: &mut TuiApp) -> usize {
    let y = bars(app, 120)[0].0;
    let buf = painted(app, 120, 40);
    (0..120).filter(|x| buf[(*x, y)].bg == Color::Blue).count()
}

#[test]
fn a_bar_runs_from_the_begin_to_the_end_without_a_word_from_the_server() {
    static NOW: AtomicI64 = AtomicI64::new(1_000);
    let mut app = landed();
    app.set_clock(|| NOW.load(Ordering::Relaxed));
    enters(&mut app, ship(411, &[1]));
    assert_eq!(words(&mut app), Vec::<String>::new());
    let tick = |app: &mut TuiApp| app.port_feeds_tick(Instant::now()).1;
    let _ = tick(&mut app);
    assert!(!tick(&mut app), "nothing to draw anew");

    says(&mut app, 411, 1, scan());
    for (passed, left, cells) in [
        (0, "0:25 left", 0),
        (10, "0:15 left", 48),
        (24, "0:01 left", 115),
        (25, "finishing", 120),
        (60, "finishing", 120),
    ] {
        NOW.store(1_000 + passed, Ordering::Relaxed);
        assert!(tick(&mut app), "{passed}: drawn anew");
        assert!(!tick(&mut app), "{passed}: once in a second");
        assert_eq!(words(&mut app), [format!("Rig 1: Scanning {left}")]);
        assert_eq!(done(&mut app), cells, "{passed}");
    }
    says(&mut app, 411, 1, Value::Null);
    assert_eq!(words(&mut app), Vec::<String>::new());
}

#[test]
fn each_rig_of_the_ship_where_the_player_is_has_a_bar() {
    let mut app = landed();
    // The frames can come before the room.
    says(&mut app, 411, 2, mine());
    says(&mut app, 411, 1, scan());
    says(
        &mut app,
        500,
        1,
        json!({ "kind": "drive", "started_ic": IC, "due_ic": IC + 600 }),
    );
    assert_eq!(words(&mut app), Vec::<String>::new());
    enters(&mut app, ship(411, &[1, 2]));
    let both = "Rig 1: Scanning 0:25 left Rig 2: Mining carbon ore, cycle 2 of 4 1:10 left";
    assert_eq!(words(&mut app), [both]);
    // A crew member is not told which rigs she has.
    let mut room = ship(411, &[]);
    room["tacsim"]["rigs"] = Value::Null;
    enters(&mut app, room);
    assert_eq!(words(&mut app), [both]);
    enters(
        &mut app,
        json!({ "atlas": { "pack": "neighborhood.ceres_freeport", "entry": "room.c07_exchange" } }),
    );
    assert_eq!(words(&mut app), Vec::<String>::new());
    // Nor from the map of the site, which names no ship.
    hears(&mut app, SITE_MAP_FEED, map(&[], Some("scan")));
    assert_eq!(words(&mut app), Vec::<String>::new());
    enters(&mut app, ship(500, &[1]));
    assert_eq!(words(&mut app), ["Rig 1: Driving 0:25 left"]);
    // It went back to the lessor.
    enters(&mut app, ship(500, &[]));
    assert_eq!(words(&mut app), Vec::<String>::new());
    // Another character of the player hears of rigs of their own.
    enters(&mut app, ship(500, &[1]));
    app.set_manifest(TuiManifest {
        character: Some("Another".into()),
        ..app.manifest.clone()
    });
    enters(&mut app, ship(500, &[1]));
    assert_eq!(words(&mut app), Vec::<String>::new());
}

#[test]
fn a_terminal_that_opens_while_a_rig_works_has_its_bar() {
    let mut app = app();
    let rig = json!({ "slot": 1, "hull": 411, "state": "out", "doing": scan() });
    app.set_manifest(TuiManifest {
        room: Some(room(&ship(411, &[1]))),
        ..TuiManifest::default()
    });
    app.observe_rig_work(&json!({ "rig": rig }));
    // The room can be an old one, so what it says of the time counts for nothing.
    assert_eq!(words(&mut app), ["Rig 1: Scanning"]);
    hears(&mut app, PORT_TRADE_FEED, json!({ "now_ic": IC + 240 }));
    assert_eq!(words(&mut app), ["Rig 1: Scanning 0:15 left"]);
}

#[test]
fn the_time_that_is_left_goes_by_the_rate_that_the_server_says() {
    let mut app = landed();
    enters(&mut app, ship(411, &[1]));
    says(&mut app, 411, 1, scan());
    let header = json!({ "now_ic": IC + 120, "ic_rate": 48 });
    hears(&mut app, PORT_TRADE_FEED, header);
    assert_eq!(words(&mut app), ["Rig 1: Scanning 0:10 left"]);
    let busy = app.rig_busy("+tv/1 scan go");
    assert_eq!(busy.as_deref(), Some("Rig 1: Scanning, 0:10."));
}

/// The server says what the rigs do, then who plays, and then the room.
#[test]
fn a_terminal_that_comes_back_keeps_what_it_was_just_told() {
    let plays = |app: &mut TuiApp, name: &str| {
        app.apply_event(&OutputEvent::SessionInfo {
            character: mush_proto::ObjRef::new("#8", name),
            account: "ann".into(),
            connections: 1,
        });
        enters(app, ship(411, &[1]));
    };
    let mut app = landed();
    says(&mut app, 411, 1, scan());
    plays(&mut app, "Ben");
    assert_eq!(words(&mut app), ["Rig 1: Scanning 0:25 left"]);
    says(&mut app, 411, 1, mine());
    plays(&mut app, "Ben");
    assert_eq!(words(&mut app).len(), 1);
    plays(&mut app, "Another");
    assert_eq!(words(&mut app), Vec::<String>::new());
}

#[test]
fn the_quest_dialog_does_not_offer_what_the_server_would_refuse() {
    let mut app = landed();
    let done = &[
        "scan_landing_site",
        "sound_mineral_pocket",
        "mine_carbon_ore",
    ];
    hears(&mut app, QUESTS_FEED, told(MINING, done));
    enters(&mut app, ship(411, &[1]));
    let hold = json!({ "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] });
    let trade = json!({ "enabled": true, "venue": "ahuna_port", "ship": { "hull_id": "#411", "stowage": hold } });
    hears(&mut app, PORT_TRADE_FEED, trade);
    let press = |app: &mut TuiApp, key: Key| {
        app.leave_input(false);
        app.quests_overlay.open_for(&app.quests_snap);
        let shown = painted_text(app);
        app.handle_key(key, &mut InputResult::default());
        (shown, app.input_text())
    };
    let (shown, line) = press(&mut app, Key::Enter);
    assert!(shown.contains("Enter/p: recover rig (+tv/1 recover go)"));
    assert_eq!(line, "+tv/1 recover go");
    says(&mut app, 411, 1, mine());
    for key in [Key::Enter, Key::Char('p')] {
        let (shown, line) = press(&mut app, key);
        assert!(shown.contains("Rig 1: Mining carbon ore, cycle 2 of 4  |  t: track"));
        assert!(!shown.contains("recover rig ("));
        assert_eq!(line, "");
        assert_eq!(app.mode, Mode::Nav);
    }
    assert!(painted_text(&mut app).contains("Rig 1: Mining, 1:10."));
}

#[test]
fn a_bar_stays_in_its_place_on_each_screen_and_over_the_picture() {
    let mut app = landed();
    enters(&mut app, ship(411, &[1, 2]));
    says(&mut app, 411, 1, scan());
    says(&mut app, 411, 2, mine());
    let first = bars(&mut app, 120);
    assert_eq!(first.len(), 1);
    app.enter_input(None);
    assert_eq!(bars(&mut app, 120), first, "while the player types");
    app.mode = Mode::Nav;
    for screen in [ScreenId(2), QUARRY_SCREEN] {
        app.active = screen;
        assert_eq!(bars(&mut app, 120), first, "{screen:?}");
    }
    app.active = ScreenId(1);
    app.pixel.probe_sent(Instant::now());
    app.pixel.graphics_reply(true);
    app.feed_input(b"\x07");
    assert!(app.pixel.is_active());
    assert_eq!(bars(&mut app, 120).len(), 1);
    assert_eq!(bars(&mut app, 120)[0].1, first[0].1);
}

#[test]
fn what_the_server_would_refuse_is_not_sent() {
    let mut app = landed();
    let mut room = ship(411, &[1]);
    room["tacsim"]["room"] = json!("bay");
    enters(&mut app, room);
    app.switch_screen(b'q', &mut InputResult::default());
    assert_eq!(app.active, QUARRY_SCREEN);
    let pick = |app: &mut TuiApp| {
        let mut view = app.panels.quarry().clone();
        view.rig = Some(1);
        app.panels.set_quarry(view);
    };
    pick(&mut app);
    let off = |app: &TuiApp| {
        let bar = app.context_action_bar().expect("the bar of the rig");
        let off = bar.slots.iter().filter(|slot| slot.cooling);
        off.map(|slot| slot.label.clone()).collect::<Vec<_>>()
    };
    let key = |app: &mut TuiApp, key: char| {
        app.mode = Mode::Nav;
        app.line.clear();
        app.handle_key(Key::Char(key), &mut InputResult::default());
        app.input_text()
    };
    assert!(off(&app).is_empty());
    says(&mut app, 411, 1, mine());
    assert_eq!(off(&app), ["Drill", "Unload", "Recover"]);
    assert_eq!(key(&mut app, 's'), "+tv/1 scan");
    assert_eq!(key(&mut app, 'd'), "+tv/1 drive ");
    assert_eq!(key(&mut app, 'm'), "+tv/1 mine stop");
    says(&mut app, 411, 1, scan());
    assert_eq!(off(&app), ["Scan", "Sound", "Drill", "Unload", "Recover"]);
    assert_eq!(key(&mut app, 's'), "");
    assert_eq!(key(&mut app, 'm'), "");
    assert!(painted_text(&mut app).contains("Rig 1: Scanning, 0:25."));
    // The keys of the bar and of the windows go the same way.
    let mut sent = InputResult::default();
    assert!(app.trigger_context_action_slot(6, &mut sent));
    app.submit_ui_command("+tv/1 recover go".to_owned(), &mut sent);
    assert!(sent.submit.is_empty() && app.input_text().is_empty());
    app.submit_ui_command("+tv/2 recover go".to_owned(), &mut sent);
    app.submit_ui_command("+tv/1 mine stop".to_owned(), &mut sent);
    assert_eq!(sent.submit, ["+tv/2 recover go", "+tv/1 mine stop"]);
}

/// The scene screen as text, where the lines of the terminal stand.
fn painted_text(app: &mut TuiApp) -> String {
    let was = std::mem::replace(&mut app.active, ScreenId(1));
    let buf = painted(app, 120, 40);
    app.active = was;
    buf.content().iter().map(|cell| cell.symbol()).collect()
}

#[test]
fn the_begin_of_an_act_asks_for_no_map_and_its_end_does() {
    let mut app = landed();
    hears(&mut app, QUESTS_FEED, told(MINING, SCANNED));
    enters(&mut app, ship(411, &[1]));
    let asks = |app: &mut TuiApp, doing: Value| {
        let rig = json!({ "slot": 1, "hull": 411, "state": "out", "doing": doing });
        hears(app, TV_STATUS_FEED, json!({ "rig": rig })).len()
    };
    assert_eq!(asks(&mut app, scan()), 0);
    let pad = |app: &TuiApp| app.quests_snap.pad_step(None).expect("a step");
    assert_eq!(
        (pad(&app).command, pad(&app).line),
        (None, "Rig 1: Scanning.".to_owned())
    );
    assert_eq!(asks(&mut app, Value::Null), 1);
    assert_eq!(pad(&app).label, "Sound Pockets");
}
