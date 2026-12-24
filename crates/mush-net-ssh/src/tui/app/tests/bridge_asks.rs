//! Whoever is aboard has the orders of the bridge without the picture of Ctrl+G: the terminal asks for
//! `space.cockpit` when it opens, when they come aboard or to the bridge, and at a hello.

#![cfg(test)]

use super::*;
use mush_pixel::holotank::SPACE_HOLOTANK_FEED;
use mush_pixel::space_cockpit::SPACE_COCKPIT_FEED;

fn manifest(room: Option<RoomView>) -> TuiManifest {
    TuiManifest {
        panels: vec![SPACE_COCKPIT_FEED.into(), SPACE_HOLOTANK_FEED.into()],
        room,
        ..TuiManifest::default()
    }
}

/// A room of a ship, or with `None` one of a port.
fn room(id: &str, compartment: Option<&str>) -> RoomView {
    let at = match compartment {
        Some(room) => serde_json::json!({ "mode": "interior", "room": room }),
        None => serde_json::json!({ "mode": "station" }),
    };
    RoomView {
        name: "Lark".into(),
        id: id.into(),
        desc: RichText::plain("A room."),
        contents: vec![],
        exits: vec![],
        zone: None,
        ambient: [(SmolStr::new_static("tacsim"), at)].into(),
    }
}

fn asks(queries: &[(String, Value)]) -> bool {
    let names: Vec<_> = queries.iter().map(|(name, _)| name.as_str()).collect();
    let asked = names.contains(&SPACE_COCKPIT_FEED);
    assert_eq!(asked, names.contains(&SPACE_HOLOTANK_FEED), "{names:?}");
    asked
}

#[test]
fn the_docking_order_goes_out_in_a_window_that_opened_in_a_passage() {
    let mut app = app();
    app.set_manifest(manifest(Some(room("#2", Some("bridge")))));
    let dock = |app: &mut TuiApp| {
        let mut r = InputResult::default();
        app.submit_ui_command("+helm/dock stickney".to_owned(), &mut r);
        r.submit
    };
    assert!(dock(&mut app).is_empty(), "nobody knows the orders yet");
    assert!(asks(&app.entry_queries()));
    assert!(
        asks(&app.current_state_queries()),
        "a session taken up again"
    );
    let passage = with_orders(serde_json::json!({ "mode": "corridor" }), &[]);
    app.apply_event(&cockpit_frame(passage));
    assert_eq!(dock(&mut app), ["+helm/dock stickney"]);
}

#[test]
fn whoever_comes_aboard_or_to_the_bridge_asks_and_nobody_in_a_port_does() {
    let mut app = app();
    app.set_manifest(manifest(Some(room("#1", None))));
    assert!(!asks(&app.entry_queries()));
    for (id, compartment, asked) in [
        ("#1", None, false),
        ("#2", Some("airlock"), true),
        ("#3", Some("bay"), false),
        ("#4", Some("bridge"), true),
        // Somebody else came in or left.
        ("#4", Some("bridge"), false),
        ("#5", None, false),
        // The bridge of another ship, whose orders are others.
        ("#6", Some("bridge"), true),
    ] {
        let queries = app.apply_event(&OutputEvent::Room(room(id, compartment)));
        assert_eq!(asks(&queries), asked, "{id}");
    }
}

#[test]
fn a_hello_asks_again_aboard_and_a_server_without_the_feeds_is_not_asked() {
    let mut app = app();
    let hello = |panels: Vec<String>| OutputEvent::Hello {
        proto: 1,
        server: "rustmush test".into(),
        features: vec![],
        panels,
        asset_pack: None,
    };
    let feeds = manifest(None).panels;
    assert!(!asks(&app.apply_event(&hello(feeds.clone()))));
    app.apply_event(&OutputEvent::Room(room("#2", Some("bridge"))));
    assert!(asks(&app.apply_event(&hello(feeds))));
    assert!(!asks(&app.apply_event(&hello(vec!["who".into()]))));
    assert!(!asks(&app.current_state_queries()));
}
