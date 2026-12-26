//! A ship on the pad of a landing site, as the screen has it. The rule itself is tested in `tui/pad/tests.rs`.

#![cfg(test)]

use serde_json::json;

use super::super::super::pad::tests::{FIT_OUT, MINING, SCANNED, STEPS, map, told};
use super::*;

fn hears(app: &mut TuiApp, feed: &str, data: Value) -> Vec<(String, Value)> {
    app.apply_event(&OutputEvent::Panel {
        feed: SmolStr::new(feed),
        kind: PanelFrameKind::Keyframe,
        data,
    })
}

fn enters(app: &mut TuiApp, ambient: Value) -> Vec<(String, Value)> {
    let ambient = ambient.as_object().expect("an ambient").clone();
    app.apply_event(&OutputEvent::Room(RoomView {
        id: "#41".into(),
        name: "A room".into(),
        desc: RichText::plain(""),
        exits: Vec::new(),
        contents: Vec::new(),
        zone: None,
        ambient: ambient
            .into_iter()
            .map(|(key, value)| (SmolStr::new(key), value))
            .collect(),
    }))
}

fn aboard(comp: &str, rigs: Value) -> Value {
    json!({ "tacsim": { "mode": "interior", "hull_name": "Salt Moth", "unit": "tacsim.unit.dray_p", "room": comp,
        "docked": true, "settled_pad": true, "port": "ahuna_port", "rigs": rigs } })
}

fn landed() -> TuiApp {
    let mut app = app();
    app.set_manifest(TuiManifest {
        panels: vec![
            QUESTS_FEED.into(),
            SITE_MAP_FEED.into(),
            TV_STATUS_FEED.into(),
        ],
        ..TuiManifest::default()
    });
    app
}

#[test]
fn the_ground_is_asked_for_by_the_ore_of_the_quest() {
    let mut app = landed();
    hears(&mut app, QUESTS_FEED, told(MINING, SCANNED));
    let ask = (
        SITE_MAP_FEED.to_owned(),
        json!({ "view": "drive", "family": "carbon" }),
    );
    let rigs = json!([{ "slot": 1, "state": "out" }]);
    assert!(enters(&mut app, aboard("bay", rigs.clone())).contains(&ask));
    hears(&mut app, SITE_MAP_FEED, map(&[("C-N", 0, "fair")], None));
    assert!(
        !enters(&mut app, aboard("bay", rigs)).contains(&ask),
        "it has come"
    );
    let moved = json!({ "rig": { "slot": 1, "state": "out" } });
    assert!(hears(&mut app, TV_STATUS_FEED, moved).contains(&ask));
    let label = app.port_walk.walk_quest_quick_action_label();
    assert_eq!(
        label.as_deref(),
        Some("[Q] f:Sound Pockets (+tv/1 sound go)")
    );
}

#[test]
fn the_lock_leads_to_the_bay_and_the_bridge() {
    let mut app = landed();
    hears(&mut app, QUESTS_FEED, told(MINING, &[]));
    enters(
        &mut app,
        aboard("airlock", json!([{ "slot": 1, "state": "bay" }])),
    );
    let (top, _) = app.port_walk.hud_lines("test");
    let line = "Outer lock sealed. You are on the pad at Ahuna Flank. The crew stays aboard. Work the rig from the vehicle bay.";
    assert!(top.contains(line), "{top}");
    let first = app.port_walk.focused_label().unwrap_or_default().to_owned();
    assert_eq!(first, "Outer lock sealed: Go to Vehicle Bay");
    let out = app
        .port_walk
        .handle_key(Key::Char('e'), false, false, &[], Instant::now());
    assert_eq!(
        out.commands,
        ["goto inner"],
        "the first step of the way to the bay"
    );
    let says = format!("{top} {first}").to_ascii_lowercase();
    for never in [
        "+ship/leave",
        "ashore",
        "disembark",
        "refuel",
        "restock",
        "ahuna_port",
    ] {
        assert!(!says.contains(never), "{never}: {says}");
    }
    let plain = super::super::super::pad::sealed_lock("Ahuna Flank", false).1;
    assert_eq!(
        plain,
        "You are on the pad at Ahuna Flank. The crew stays aboard."
    );
}

#[test]
fn f_opens_the_desk_of_the_license_and_puts_the_lease_in_the_line() {
    let hall =
        json!({ "atlas": { "pack": "neighborhood.ceres_freeport", "entry": "room.c07_exchange" } });
    for (done, label) in [
        (&STEPS[..0], "[Q] f:Buy License (+license/buy)"),
        (&STEPS[..1], "[Q] f:Lease Rig (+tv/lease)"),
    ] {
        let mut app = landed();
        hears(&mut app, QUESTS_FEED, told(FIT_OUT, done));
        enters(&mut app, hall.clone());
        assert_eq!(
            app.port_walk.walk_quest_quick_action_label().as_deref(),
            Some(label)
        );
        let out = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], Instant::now());
        if done.is_empty() {
            assert!(out.open_treasury && out.commands.is_empty());
        } else {
            assert_eq!(
                (out.commands, out.prefill_input),
                (
                    vec!["+tv/lease".to_owned()],
                    Some("+tv/lease go".to_owned())
                )
            );
        }
    }
}

#[test]
fn the_sailing_tab_warns_of_an_empty_bay() {
    let mut app = landed();
    hears(&mut app, QUESTS_FEED, told(MINING, &[]));
    let drawer = |app: &mut TuiApp, rigs: serde_json::Value| {
        let mut room = aboard("bridge", rigs);
        room["tacsim"]["settled_pad"] = json!(false);
        room["tacsim"]["port"] = json!("ceres_port");
        enters(app, room);
        app.port_walk.sailing_check(100)
    };
    let warning = "No rig in your bay.";
    let empty = drawer(&mut app, json!([]));
    assert!(
        empty.contains("Ahuna Flank") && empty.contains(warning),
        "{empty}"
    );
    let full = drawer(&mut app, json!([{ "slot": 1, "state": "bay" }]));
    assert!(!full.contains(warning), "{full}");
}
