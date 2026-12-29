//! Tests of the screen that need its bars, its pictures and its desks at once.

#![cfg(test)]

use super::*;
use crate::tui::frame_text;
use crate::tui::recorded_server::{ANSWERED, RecordedServer};

#[test]
fn wave191_unified_context_action_bar_swaps_stances_and_triggers_shift_digits() {
    let mut app = app();
    app.set_manifest(TuiManifest {
        panels: vec![
            PORT_TRADE_FEED.into(),
            TACSIM_CONTENT_FEED.into(),
            SITE_MAP_FEED.into(),
            BODY_GROUND_FEED.into(),
            TV_STATUS_FEED.into(),
        ],
        ..TuiManifest::default()
    });
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#10".into(),
        name: "Concourse".into(),
        desc: RichText::plain("Ceres Freeport concourse."),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: std::collections::BTreeMap::from([(
            "atlas".into(),
            serde_json::json!({
                "entry": "room.c04_concourse",
                "pack": "neighborhood.ceres_freeport",
                "venue": "ceres"
            }),
        )]),
    }));
    app.switch_screen(1, &mut InputResult::default());
    let walk_bar = app.context_action_bar().expect("station walk action bar");
    assert_eq!(walk_bar.context, ActionBarContext::StationWalk);
    assert_eq!(walk_bar.slots.len(), 8);

    // Shift+5 ('%') on Station Walk prefills `+ship/board` into input box (D-I-18 safe)
    let mut r = InputResult::default();
    app.handle_key(Key::Char('%'), &mut r);
    assert_eq!(app.mode, Mode::Input);
    assert_eq!(app.shown_input(), "+ship/board");
    app.handle_key(Key::Esc, &mut r);
    assert_eq!(app.mode, Mode::Nav);

    // Switching to Quarry (`Alt+q`) swaps bottom action bar cleanly to Surface Rig
    app.handle_key(Key::Alt('q'), &mut r);
    assert_eq!(app.active_screen(), QUARRY_SCREEN);
    let rig_bar = app.context_action_bar().expect("surface rig action bar");
    assert_eq!(rig_bar.context, ActionBarContext::SurfaceRig);
    app.handle_key(Key::Char('!'), &mut r); // Shift+1 -> Scan
    assert_eq!(app.mode, Mode::Input);
    assert_eq!(app.shown_input(), "+tv/1 scan go");
}

#[test]
fn wave194_focus_telemetry_stance_swap_notice_and_active_slot_pulse() {
    let mut app = app();
    app.set_manifest(TuiManifest {
        panels: vec![
            PORT_TRADE_FEED.into(),
            TACSIM_CONTENT_FEED.into(),
            SITE_MAP_FEED.into(),
            BODY_GROUND_FEED.into(),
            TV_STATUS_FEED.into(),
        ],
        ..TuiManifest::default()
    });
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#10".into(),
        name: "Concourse".into(),
        desc: RichText::plain("Ceres Freeport concourse."),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: std::collections::BTreeMap::from([(
            "atlas".into(),
            serde_json::json!({
                "entry": "room.c04_concourse",
                "pack": "neighborhood.ceres_freeport",
                "venue": "ceres"
            }),
        )]),
    }));
    app.switch_screen(1, &mut InputResult::default());
    let walk_bar = app.context_action_bar().expect("station walk action bar");
    assert!(
        walk_bar
            .focus_summary
            .as_deref()
            .is_some_and(|s| s.contains("Concourse") || s.contains("Focus:")),
        "Station Walk bar must include live focus/room summary: {:?}",
        walk_bar.focus_summary
    );
    assert!(app.observe_action_bar_stance().is_none());

    // Switching to Quarry swaps stance to Surface Rig, surfaces stance-swap notice, and Shift+1 records active_slot
    let mut r = InputResult::default();
    app.handle_key(Key::Alt('q'), &mut r);
    let notice = app.observe_action_bar_stance().expect("stance swap notice");
    assert!(notice.contains("Stance -> Surface Rig"));
    app.handle_key(Key::Char('!'), &mut r);
    let rig_bar = app.context_action_bar().expect("surface rig action bar");
    assert_eq!(rig_bar.active_slot, Some(1));
    assert!(
        rig_bar
            .focus_summary
            .as_deref()
            .is_some_and(|s| s.contains("Rig #")),
        "Surface Rig bar must surface active rig focus summary: {:?}",
        rig_bar.focus_summary
    );
}

#[test]
fn milestone1_modal_suspends_and_restores_kitty_picture() {
    let mut app = app();
    app.set_manifest(TuiManifest {
        panels: vec![PORT_TRADE_FEED.into(), QUESTS_FEED.into()],
        ..TuiManifest::default()
    });
    app.pixel.probe_sent(Instant::now());
    app.pixel.graphics_reply(true);
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#10".into(),
        name: "Concourse".into(),
        desc: RichText::plain("Ceres Freeport concourse."),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: std::collections::BTreeMap::from([(
            "atlas".into(),
            serde_json::json!({
                "entry": "room.c04_concourse",
                "pack": "neighborhood.ceres_freeport",
                "venue": "ceres"
            }),
        )]),
    }));
    // Open StationWalk via Ctrl+G
    let mut r = InputResult::default();
    app.handle_key(Key::Ctrl('g'), &mut r);
    assert!(app.pixel_active());
    assert_eq!(app.pixel_kind(), PictureKind::StationWalk);

    // Opening Quest Overlay (F11) must suspend StationWalk so the overlay is visible
    app.handle_key(Key::F(11), &mut r);
    assert!(app.quests_overlay.open);
    assert!(
        !app.pixel_active(),
        "Kitty graphic must suspend while modal is open"
    );

    // Closing Quest Overlay (Esc) restores StationWalk seamlessly
    app.handle_key(Key::Esc, &mut r);
    assert!(!app.quests_overlay.open);
    assert!(
        app.pixel_active(),
        "Kitty graphic must restore after modal closes"
    );
    assert_eq!(app.pixel_kind(), PictureKind::StationWalk);

    // Each line of the server is in the log, also while a desk is open that shows it.
    let mut r3 = InputResult::default();
    app.handle_key(Key::F(12), &mut r3); // open World Affairs Desk
    app.submit_ui_command("+avatar".to_string(), &mut r3);
    let before = app.scrollback.len();
    app.apply_event(&OutputEvent::Sys(RichText::plain(
        "Statement: the Salt Moth (DR-01), First Captain program.",
    )));
    assert!(app.scrollback.len() > before);
    app.handle_key(Key::Esc, &mut r3);

    // The voyage of the ship puts the bar of actions under way.
    assert!(!app.port_walk.has_voyage());
    app.apply_event(&OutputEvent::Panel {
        feed: PORT_TRADE_FEED.into(),
        kind: PanelFrameKind::Keyframe,
        data: serde_json::json!({
            "ship": {
                "voyage": { "status": "under_way", "destination": "Stickney Yards" }
            }
        }),
    });
    assert!(app.port_walk.has_voyage());
}

#[test]
fn milestone1_ground_action_bar_reads_weapons_free_and_mouse_zooms_pixel() {
    let mut app = app();
    app.pixel.probe_sent(Instant::now());
    app.pixel.graphics_reply(true);
    app.apply_event(&OutputEvent::Panel {
        feed: COCKPIT_FEED.into(),
        kind: PanelFrameKind::Keyframe,
        data: serde_json::json!({
            "match": 7,
            "unit": 1,
            "seated": true,
            "weapons_free": false,
            "weapons": [{ "id": "main", "ready": true }]
        }),
    });
    let bar = app.context_action_bar().expect("ground action bar");
    assert_eq!(bar.context, ActionBarContext::GroundCombat);
    let hold_slot = bar.slots.iter().find(|s| {
        matches!(&s.command, ActionSlotCommand::Prefill(cmd) if cmd.eq_ignore_ascii_case("FIRE FREE"))
    });
    assert!(
        hold_slot.is_some(),
        "weapons_free=false must surface FIRE FREE slot"
    );

    // OSC 52 copy queues escape bytes
    app.queue_osc52_copy("hello", "Copied.");
    let osc = app.take_osc52_bytes();
    assert!(osc.starts_with(b"\x1b]52;c;"));
}

#[test]
fn milestone5_desks_avatar_sync_and_port_trade_v2_work_end_to_end() {
    let mut caps = caps();
    caps.width = 120;
    caps.height = 40;
    let mut app = TuiApp::new(caps);
    app.set_manifest(TuiManifest {
        panels: vec![
            PORT_TRADE_FEED.to_string(),
            crate::tui::avatar_modal::AVATAR_FEED.to_string(),
        ],
        ..TuiManifest::default()
    });
    app.pixel.probe_sent(Instant::now());
    app.pixel.graphics_reply(true);
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#10".into(),
        name: "Concourse".into(),
        desc: RichText::plain("Ceres Freeport concourse."),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: std::collections::BTreeMap::from([(
            "atlas".into(),
            serde_json::json!({
                "entry": "room.c04_concourse",
                "pack": "neighborhood.ceres_freeport",
                "venue": "ceres"
            }),
        )]),
    }));
    app.switch_screen(1, &mut InputResult::default());

    // Open StationWalk Kitty graphic on screen 1
    let mut r = InputResult::default();
    app.handle_key(Key::Ctrl('g'), &mut r);
    assert!(app.pixel_active());
    assert_eq!(app.pixel_kind(), PictureKind::StationWalk);

    // F12 opens World Affairs Desk and suspends the Kitty picture, and it sends no command
    let mut r_world = InputResult::default();
    app.handle_key(Key::F(12), &mut r_world);
    assert!(app.world_desk.open);
    assert!(
        !app.pixel_active(),
        "World Affairs Desk must suspend Kitty graphic"
    );
    assert_eq!(r_world.submit, [""; 0]);
    app.handle_key(Key::Esc, &mut r_world);
    assert!(!app.world_desk.open);
    assert!(
        app.pixel_active(),
        "Closing World Affairs Desk restores Kitty graphic"
    );

    // Ctrl+B opens Squad & Operations Desk
    let mut r_squad = InputResult::default();
    app.handle_key(Key::Ctrl('b'), &mut r_squad);
    assert!(app.squad_desk.open);
    assert!(!app.pixel_active());
    assert_eq!(r_squad.submit, [""; 0]);
    app.handle_key(Key::Esc, &mut r_squad);
    assert!(!app.squad_desk.open);
    assert!(app.pixel_active());

    // Wave N: tacsim.avatar Keyframe populates avatar customizer + StationWalk sprite tints
    app.apply_event(&OutputEvent::Panel {
        feed: crate::tui::avatar_modal::AVATAR_FEED.into(),
        kind: PanelFrameKind::Keyframe,
        data: serde_json::json!({
            "schema_version": 1,
            "self_id": "#42",
            "self_avatar": "v1:a=astra;f=0;h=1;b=0;hc=2;ht=0;e=1;o=5;g=16;p=a8323c;x=f0b83c",
            "avatars": {
                "#42": "v1:a=astra;f=0;h=1;b=0;hc=2;ht=0;e=1;o=5;g=16;p=a8323c;x=f0b83c"
            }
        }),
    });
    let walk_feed = app.port_walk.to_feed_value();
    assert_eq!(
        walk_feed
            .pointer("/you/primary_hex")
            .and_then(Value::as_str),
        Some("a8323c")
    );
    assert_eq!(
        walk_feed.pointer("/you/accent_hex").and_then(Value::as_str),
        Some("f0b83c")
    );

    // Ctrl+F opens Avatar Customizer and Enter saves via +avatar/set
    let mut r_av = InputResult::default();
    app.handle_key(Key::Ctrl('f'), &mut r_av);
    assert!(app.avatar_modal.open);
    assert!(!app.pixel_active());
    let mut r_save = InputResult::default();
    app.handle_key(Key::Enter, &mut r_save);
    assert!(!app.avatar_modal.open);
    assert!(
        r_save
            .submit
            .iter()
            .any(|c| c.starts_with("+avatar/set v1:a=astra;"))
    );

    // Waves B–LV: port.trade v2 decodes locker, bulletins, voyage, cost basis, ore payout hint
    app.apply_event(&OutputEvent::Panel {
        feed: PORT_TRADE_FEED.into(),
        kind: PanelFrameKind::Keyframe,
        data: serde_json::json!({
            "venue": "ceres",
            "balance_minor": 200000,
            "ship": {
                "hull_id": "#9",
                "hull_name": "Copperfinch",
                "berth_state": "under_way",
                "stowage": {
                    "vault_id": 100,
                    "charter_locked": false,
                    "cargo_kg": 10000,
                    "cargo_limit_kg": 40000,
                    "cargo_l": 10000,
                    "cargo_limit_l": 40000,
                    "tank_kg": 5000,
                    "tank_limit_kg": 10000,
                    "stores_days": 10,
                    "stores_limit_days": 30,
                    "items": [
                        {
                            "good": "metal_ore",
                            "label": "Metal Ore",
                            "stowage": "stow.ore",
                            "qty": 10,
                            "unit": "t",
                            "total_mass_kg": 10000,
                            "cost_source": "mined"
                        }
                    ],
                    "supplies": []
                },
                "voyage": {
                    "status": "under_way",
                    "destination": "Stickney Yards",
                    "leg": 1,
                    "legs": 1,
                    "eta_real_seconds": 90,
                    "progress_permille": 300,
                    "summary": "-> Stickney Yards"
                }
            },
            "locker": {
                "open": true,
                "venue": "ceres",
                "vault_id": 200,
                "mass_kg": 0,
                "mass_limit_kg": 20000,
                "volume_l": 0,
                "volume_limit_l": 40000,
                "rate_minor": 0,
                "rate_text": "0cr",
                "arrears_minor": 0,
                "arrears_text": "0cr",
                "items": []
            },
            "market_bulletins": {
                "published_ic_day": 5,
                "age_ic_hours": 1,
                "by_good": {
                    "metal_ore": [
                        { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport", "best_bid_minor": 4000, "best_bid_qty": 30, "is_current_port": true },
                        { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney Yards", "best_bid_minor": 6000, "best_bid_qty": 30, "is_current_port": false }
                    ]
                }
            }
        }),
    });
    // Each port that buys it, and none of them is marked.
    let ports = [
        "Ceres Freeport: 400cr, time unknown",
        "Stickney Yards: 600cr, time unknown",
    ];
    assert_eq!(app.port_walk.ore_payout_lines(), ports);
    // The quarry, which shows them, asks for the chart with the times.
    let screens = crate::tui::screen::builtin_screens();
    let quarry = screens.iter().find(|screen| screen.name == "quarry");
    let asks = &quarry.expect("the quarry").on_enter;
    assert!(asks.iter().any(|(feed, _)| *feed == CHART_FEED));
    let transit = app.port_walk.living_bridge_transit_banner(Instant::now());
    assert!(transit.contains("Accel Burn 30%"));
    // With a plan of her own she says what comes next.
    let ship = serde_json::json!({ "ship": { "berth_state": "under_way", "voyage": {
        "status": "under_way", "destination": "Stickney Yards", "progress_permille": 500,
        "phases": [{ "kind": "burn", "until_ic_secs": 1_440 }, { "kind": "coast", "until_ic_secs": 14_400 },
            { "kind": "brake", "until_ic_secs": 15_840 }],
    } } });
    app.port_walk.observe_port_trade(&ship, Instant::now());
    let coasts = app.port_walk.living_bridge_transit_banner(Instant::now());
    assert!(coasts.contains("Coast, brakes in 4m 50%"), "{coasts}");
    assert!(transit.contains("Est Payout 600cr"));
}

/// The keys of a desk act on rows that the player sees, so there is no desk without room for one.
#[test]
fn no_desk_is_open_in_a_window_that_cannot_show_it() {
    let sized = |server: &RecordedServer, width, height| ClientCaps {
        width,
        height,
        ..server.app.caps()
    };
    for key in [&b"\x1b[24~"[..], b"\x02"] {
        let mut server = RecordedServer::new();
        let whole = server.app.caps();
        for (width, height) in [(119, 34), (120, 15)] {
            server.app.set_caps(whole);
            server.press(key);
            assert!(server.app.desk_open());
            let small = sized(&server, width, height);
            server.app.set_caps(small);
            assert!(!server.app.desk_open(), "{width} by {height} closes it");
            server.press(key);
            assert!(!server.app.desk_open(), "{width} by {height} opens none");
            let screen = crate::tui::frame_text(&mut server.app, width, height);
            let line = if width < 120 {
                "The TUI needs at least 120 columns"
            } else {
                "A desk needs 120 columns and 16 rows."
            };
            assert!(screen.contains(line), "{screen}");
        }
        let least = sized(&server, 120, 16);
        server.app.set_caps(least);
        server.press(key);
        assert!(server.app.desk_open());
    }
    // The drawer is open on 12 rows, and its keys open no desk there.
    let mut server = RecordedServer::new();
    let low = sized(&server, 120, 15);
    server.app.set_caps(low);
    server.press(b"\x14\x1b[Ze");
    assert!(server.app.port_walk.drawer_open() && !server.app.desk_open());
}

/// Nothing that one character read on a desk or saw on the bridge is there for the next one.
#[test]
fn the_desks_and_the_space_log_are_the_characters_own() {
    for (open, desk) in [
        (&b"\x1b[24~"[..], "world"),
        (b"\x02", "squad"),
        (b"", "exchange"),
        (b"", "treasury"),
        (b"", "jobs"),
    ] {
        let mut server = RecordedServer::new();
        server.log_in("#7", "Ann");
        let show = |server: &mut RecordedServer| {
            server.press(open);
            if desk == "exchange" {
                let _ = server.app.exchange_desk.open_on(ExchangeTab::default());
            }
            if desk == "treasury" {
                let _ = server.app.treasury_desk.open_on(TreasuryTab::default());
            }
            if desk == "jobs" {
                let _ = server.app.jobs_desk.open_on(JobsTab::default());
            }
            server.pass(ANSWERED);
        };
        show(&mut server);
        server.deliver(&OutputEvent::Sys(RichText::plain("Only Ann reads this.")));
        assert!(server.screen().contains("Only Ann reads this."), "{desk}");
        aboard(&mut server.app);
        for hailed in [false, true] {
            server.deliver(&cockpit_frame(serde_json::json!({
                "callsign": "Lark", "picket": { "hailed": hailed, "pending": null }
            })));
        }
        assert_eq!(server.app.space_log.entries().len(), 1);

        server.log_in("#8", "Ben");
        assert!(server.app.space_log.entries().is_empty());
        let app = &server.app;
        assert!(!app.world_desk.open && !app.squad_desk.open && !app.exchange_desk.open);
        assert!(!app.treasury_desk.open && !app.jobs_desk.open);
        server.app.cleared = server.app.scrollback_len();
        show(&mut server);
        assert!(!server.screen().contains("Only Ann reads this."), "{desk}");
    }
}

/// A place with the longest text there is, as a frame has it.
fn aitken() -> serde_json::Value {
    let places = include_str!("../../../../../../web/src/lib/fixtures/places.json");
    let mut places: serde_json::Value = serde_json::from_str(places).expect("the places");
    places["luna"].take()
}

/// The text of a port has no room in the drawer under the picture of the walk. The edge says which key shows it, and
/// that key does.
#[test]
fn the_drawer_under_the_walk_says_which_key_shows_what_the_port_is() {
    let mut server = RecordedServer::new();
    let passage = server.frames.get_mut("port.passage").expect("a frame");
    let has_text = |server: &mut RecordedServer| {
        let text = frame_text(&mut server.app, 120, 40);
        let words = text.split(|c: char| c.is_whitespace() || c == '║');
        let words: Vec<_> = words.filter(|word| !word.is_empty()).collect();
        let place = aitken();
        let said = ["about", "why"].map(|key| place[key].as_str().expect(key).to_owned());
        (words.join(" ").contains(&said.join(" ")), text)
    };
    for port in passage["destinations"].as_array_mut().expect("the ports") {
        port["about"] = aitken();
    }
    server.app.apply_event(&room_with_exits());
    server.app.pixel.probe_sent(Instant::now());
    server.app.pixel.graphics_reply(true);
    server.press(b"\x07k");
    server.pass(ANSWERED);
    let _ = has_text(&mut server);
    server.pass(ANSWERED);
    assert_eq!(server.app.pixel_kind(), PictureKind::StationWalk);
    assert!(server.app.pixel_active());
    let (whole, text) = has_text(&mut server);
    assert!(!whole && text.contains("> Ceres Freeport "), "{text}");
    assert!(text.contains("Ctrl+G: about this port "), "{text}");
    server.press(b"\x07");
    let (whole, text) = has_text(&mut server);
    assert!(whole && !text.contains("about this port"), "{text}");
}

/// The panel under the picture of the solar chart has no room for the texts. It has the kind of each place, and says
/// which keys show the rest, also at the helm. An older server sends no text, and then it says nothing.
#[test]
fn the_panel_under_the_solar_chart_has_the_kind_of_each_place_and_the_key_for_the_rest() {
    let chart = include_str!("../../../../../../web/src/lib/fixtures/chart/sky_chart.json");
    for has_texts in [true, false] {
        let mut data: serde_json::Value = serde_json::from_str(chart).expect("a chart");
        for route in data["chart"]["routes"].as_array_mut().expect("the routes") {
            route["about"] = if has_texts {
                aitken()
            } else {
                serde_json::Value::Null
            };
        }
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![CHART_FEED.into()],
            ..TuiManifest::default()
        });
        app.apply_event(&OutputEvent::Panel {
            feed: CHART_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data,
        });
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        // At the helm Ctrl+G goes back to the room, which has no texts.
        app.apply_event(&room_with_exits());
        app.port_walk.set_seated_at_helm(true);
        app.feed_input(b"\x07vv");
        assert_eq!(app.active_screen(), ScreenId(1));
        assert!(app.pixel_active());
        assert_eq!(app.pixel_kind(), PictureKind::Chart);
        let text = frame_text(&mut app, 120, 40);
        let words = "the window, hold full (Ctrl+G, then Alt+c: what each place is)";
        assert_eq!(text.contains(words), has_texts, "{text}");
        app.feed_input(b"\x07");
        assert!(!frame_text(&mut app, 120, 40).contains("The Concord's port"));
        app.feed_input(b"\x1bc");
        let text = frame_text(&mut app, 120, 40);
        assert_eq!(text.contains("The Concord's port"), has_texts, "{text}");
        app.feed_input(b"\x07");
        assert!(app.pixel_active());
        assert_eq!(app.pixel_kind(), PictureKind::Chart);
        let text = frame_text(&mut app, 120, 40);
        assert!(text.contains("The window for Ahuna Flank"), "{text}");
        for words in [
            "Ahuna Flank: Orbital port over the Moon",
            "the window, hold full (Ctrl+G: what each place is)",
        ] {
            assert_eq!(text.contains(words), has_texts, "{words}\n{text}");
        }
        app.feed_input(b"\x07");
        let text = frame_text(&mut app, 120, 40);
        assert_eq!(text.contains("The Concord's port"), has_texts, "{text}");
        assert!(!text.contains("(Ctrl+G"), "{text}");
    }
}
