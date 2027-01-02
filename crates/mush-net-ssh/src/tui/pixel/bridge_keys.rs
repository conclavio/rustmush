//! The keys of the bridge, by the table that the web client (`bridgeKeys.test.ts`) and Unity
//! (`TacSimBridgeKeyTests.cs`) read too.

#![cfg(test)]

use std::time::Instant;

use serde_json::{Value, json};

use super::super::space_orders::testing::{space_sample, with_orders};
use super::*;

/// The key of a name in the table: a letter without Shift and with it, any other key once.
fn presses(name: &str) -> Vec<Key> {
    match named(name) {
        Key::Char(c) if c.is_ascii_alphabetic() => {
            vec![Key::Char(c), Key::Char(c.to_ascii_uppercase())]
        }
        key => vec![key],
    }
}

fn named(name: &str) -> Key {
    match name {
        "Space" => Key::Char(' '),
        "Tab" => Key::Tab,
        "Shift+Tab" => Key::BackTab,
        "Backspace" => Key::Backspace,
        "Left" => Key::Left,
        "Right" => Key::Right,
        "Up" => Key::Up,
        "Down" => Key::Down,
        _ => match name.strip_prefix('F').and_then(|n| n.parse().ok()) {
            Some(n) => Key::F(n),
            None => Key::Char(name.chars().next().unwrap().to_ascii_lowercase()),
        },
    }
}

fn list<'a>(row: &'a Value, key: &str) -> Vec<&'a str> {
    let list = row[key].as_array().unwrap().iter();
    list.map(|one| one.as_str().unwrap()).collect()
}

fn view(kind: PictureKind) -> PixelView {
    let now = Instant::now();
    let mut view = PixelView::new();
    view.probe_sent(now);
    view.graphics_reply(true);
    assert!(view.toggle_for(kind, now));
    view
}

fn on(frame: &Value, kind: PictureKind) -> PixelView {
    let mut view = view(kind);
    let cockpit = with_orders(frame["cockpit"].clone(), &[]);
    view.observe_space(Some(&cockpit), Some(&frame["holotank"]));
    view
}

const BRIDGE: [PictureKind; 2] = [PictureKind::SpaceCockpit, PictureKind::Holotank];

#[test]
fn every_order_key_gives_the_lines_of_the_table() {
    let table = space_sample("bridge_keys.json");
    for row in table["orders"].as_array().unwrap() {
        for case in row["cases"].as_array().unwrap() {
            let frame = &table["frames"][case["frame"].as_str().unwrap()];
            for key in list(row, "keys").into_iter().flat_map(presses) {
                for kind in BRIDGE {
                    let mut view = on(frame, kind);
                    assert_eq!(view.key(key, Instant::now()), KeyUse::Used);
                    assert_eq!(view.take_orders(), list(case, "gives"), "{key:?}: {case}");
                    if let Some(says) = case["says"].as_str() {
                        assert_eq!(view.take_notices(), [says], "{key:?}");
                    }
                    assert!(view.is_active(), "{key:?}");
                }
            }
        }
    }
}

/// `h` in a hail sends two lines, or none: a lock alone would match no speed.
#[test]
fn h_in_a_hail_sends_neither_line_when_one_is_refused() {
    let table = space_sample("bridge_keys.json");
    for order in ["+tac/lock", "+helm/thrust"] {
        for kind in BRIDGE {
            let mut view = view(kind);
            let why = "Not from your station.";
            let frame = table["frames"]["hailed"]["cockpit"].clone();
            view.observe_space(Some(&with_orders(frame, &[(order, why)])), None);
            let _ = view.key(Key::Char('h'), Instant::now());
            assert_eq!(view.take_orders(), [""; 0], "{order}");
            assert_eq!(view.take_notices(), [why], "{order}");
        }
    }
}

#[test]
fn a_key_that_gives_no_order_leaves_the_view_open() {
    let table = space_sample("bridge_keys.json");
    for key in list(&table, "no_order").into_iter().flat_map(presses) {
        for kind in BRIDGE {
            let mut view = on(&table["frames"]["fight"], kind);
            let _ = view.key(key, Instant::now());
            assert_eq!(view.take_orders(), [""; 0], "{key:?}");
            assert!(view.is_active() && view.look_mdeg() == 0, "{key:?}");
        }
    }
}

#[test]
fn the_view_keys_move_the_holotank() {
    let table = space_sample("bridge_keys.json");
    for row in table["view"].as_array().unwrap() {
        for key in list(row, "keys").into_iter().flat_map(presses) {
            let mut view = on(&table["frames"]["fight"], PictureKind::Holotank);
            let _ = view.key(key, Instant::now());
            let seen = (view.kind(), view.zoom_permille(), view.look_mdeg());
            let tank = PictureKind::Holotank;
            let wants = match row["view"].as_str().unwrap() {
                "next" => (PictureKind::SpaceCockpit, 1000, 0),
                "zoom_cycle" => (tank, 1500, 0),
                "zoom_in" => (tank, 1250, 0),
                "zoom_out" => (tank, 750, 0),
                "turn_left" => (tank, 1000, -15_000),
                _ => (tank, 1000, 15_000),
            };
            assert_eq!(seen, wants, "{key:?}");
        }
    }
    let mut view = on(&table["frames"]["fight"], PictureKind::Holotank);
    let zooms = [1500, 2000, 1000].map(|_| {
        let _ = view.key(Key::Char('z'), Instant::now());
        view.zoom_permille()
    });
    assert_eq!(zooms, [1500, 2000, 1000]);
    // The canopy looks to the side with the same two keys.
    let mut view = on(&table["frames"]["fight"], PictureKind::SpaceCockpit);
    let _ = view.key(Key::Char('.'), Instant::now());
    assert_eq!(view.look_mdeg(), 15_000);
}

#[test]
fn the_docking_keys_thrust_as_the_table_says() {
    let table = space_sample("bridge_keys.json");
    for row in table["docking"].as_array().unwrap() {
        for key in list(row, "keys").into_iter().flat_map(presses) {
            let thrust = &row["thrust"];
            if thrust["abort"] == 1 {
                let mut view = view(PictureKind::Docking);
                view.observe_space(Some(&with_orders(json!({}), &[])), None);
                view.observe_docking(&json!({ "session_id": "dock-1", "dz_mm": 2400 }));
                let _ = view.key(key, Instant::now());
                assert_eq!(view.take_orders(), ["+helm/dock abort"]);
                continue;
            }
            let input = docking_input(key, 0).unwrap();
            let axes = [
                ("trans_x", input.trans_x),
                ("trans_y", input.trans_y),
                ("closure", input.closure_pulse),
                ("pitch", input.pitch_trim),
                ("yaw", input.yaw_trim),
                ("roll", input.roll_trim),
                ("dampeners", i8::from(input.toggle_dampeners)),
            ];
            for (axis, value) in axes {
                let wants = thrust[axis].as_i64().unwrap_or(0);
                assert_eq!(i64::from(value), wants, "{key:?}: {axis}");
            }
        }
    }
    // The next view is one key on every camera, so it goes all the way round.
    for key in presses("V") {
        let mut view = view(PictureKind::Holotank);
        let round = [(); 4].map(|()| {
            let _ = view.key(key, Instant::now());
            view.kind()
        });
        let wants = [
            PictureKind::SpaceCockpit,
            PictureKind::Docking,
            PictureKind::Chart,
            PictureKind::Holotank,
        ];
        assert_eq!(round, wants, "{key:?}");
    }
    for name in list(&table, "no_thrust") {
        assert_eq!(docking_input(named(name), 0), None, "{name}");
    }
}

/// The help prints the table: the keys, and then what they do.
#[test]
fn the_help_of_space_says_what_the_table_says() {
    let help = include_str!("../../../../../docs/help/space.md");
    let words = |text: &str| text.split_whitespace().collect::<Vec<_>>().join(" ");
    let help = words(help);
    let table = space_sample("bridge_keys.json");
    for part in ["orders", "view", "docking"] {
        for row in table[part].as_array().unwrap() {
            let keys = list(row, "keys").join(" or ");
            let line = format!("{keys} {}", row["does"].as_str().unwrap());
            assert!(help.contains(&line), "docs/help/space.md has no `{line}`");
        }
    }
}
