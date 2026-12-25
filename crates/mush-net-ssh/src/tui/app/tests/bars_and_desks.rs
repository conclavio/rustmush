//! Tests of the screen that need its bars, its pictures and its desks at once.

#![cfg(test)]

use super::*;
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
fn milestone1_modal_suspends_and_restores_kitty_picture_and_chat_offers_work() {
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

    // PR #1347 + Wave A + Q-53-6: extract the signed chat offer; Ctrl+Y fills the box, Enter sends
    app.apply_event(&OutputEvent::Sys(RichText::with_offers(
        "system",
        "Mara Vance (#801): If those exact terms suit you, confirm:\n+passage/accept #801=30000.1730000000.abcdef1234567890",
        &["+passage/accept #801=30000.1730000000.abcdef1234567890"],
    )));
    assert_eq!(app.chat_offers().len(), 1);
    assert!(app.chat_offers()[0].has_signed_token);
    let _ = super::super::super::frame_text(&mut app, 120, 34);
    let mut r2 = InputResult::default();
    app.handle_key(Key::Ctrl('y'), &mut r2);
    assert!(r2.submit.is_empty(), "a chip never sends");
    assert_eq!(app.mode(), Mode::Input);
    assert_eq!(app.chat_offers().len(), 1);
    app.handle_key(Key::Enter, &mut r2);
    assert_eq!(
        r2.submit,
        vec!["+passage/accept #801=30000.1730000000.abcdef1234567890".to_string()]
    );
    assert!(app.chat_offers().is_empty());

    // Wave A + B-25: silent background UI query suppresses non-urgent Sys scrollback
    // ONLY while a desk is open to consume it, and still lets refusals/arrivals through.
    let mut r3 = InputResult::default();
    app.handle_key(Key::F(12), &mut r3); // open World Affairs Desk
    app.submit_ui_command("+claim/list".to_string(), &mut r3);
    let before = app.scrollback.len();
    app.apply_event(&OutputEvent::Sys(RichText::plain(
        "Statement: the Salt Moth (DR-01), First Captain program.",
    )));
    assert_eq!(
        app.scrollback.len(),
        before,
        "silent UI table must not flood scrollback while desk is open"
    );
    app.handle_key(Key::Esc, &mut r3);
    app.apply_event(&OutputEvent::Sys(RichText::plain(
        "Refused: insufficient funds.",
    )));
    assert!(
        app.scrollback.len() > before,
        "urgent refusal must appear in scrollback"
    );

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
    let payout_hint = app
        .port_walk
        .best_ore_payout_hint()
        .expect("ore payout hint");
    assert!(payout_hint.contains("Stickney Yards"));
    let transit = app.port_walk.living_bridge_transit_banner(Instant::now());
    assert!(transit.contains("Accel Burn 30%"));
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
