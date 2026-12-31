#![cfg(test)]

use std::time::Duration;

use mush_pixel::space_cockpit::SPACE_COCKPIT_FEED;
use mush_proto::{OutputEvent, RichText, RoomView};
use serde_json::{Value, json};

use crate::tui::port_walk::PORT_TRADE_FEED;
use crate::tui::recorded_server::{ANSWERED, RecordedServer, panel};
use crate::tui::voyage_strip::tests::recorded;

fn bridge(docked: bool) -> OutputEvent {
    let tacsim = json!({
        "mode": "interior", "hull_id": "#411", "hull_name": "Salt Moth", "unit": "tacsim.unit.dray",
        "room": "bridge", "docked": docked, "settled_pad": false, "port": null
    });
    OutputEvent::Room(RoomView {
        id: "#201".into(),
        name: "Salt Moth - Bridge".to_owned(),
        zone: None,
        desc: "The bridge.".into(),
        contents: Vec::new(),
        exits: Vec::new(),
        ambient: [("tacsim".into(), tacsim)].into(),
    })
}

fn now_shows(server: &mut RecordedServer, name: &str) {
    server.frames.get_mut(PORT_TRADE_FEED).unwrap()["ship"] = recorded(name);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
}

fn asked(server: &mut RecordedServer) -> Vec<Value> {
    server.asked.drain(..).map(|it| it.params).collect()
}

/// Whatever is on the screen: the chart and the bar of actions go by it too.
#[test]
fn aboard_the_ship_alone_is_asked_for_on_a_hint_and_once_when_her_time_has_passed() {
    let mut server = RecordedServer::new();
    server.numbers_in_header = true;
    server.change(&[]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0], "ashore");
    server.deliver(&bridge(false));
    now_shows(&mut server, "on the first leg");
    let ship = || json!({ "sections": ["ship"] });
    assert_eq!(asked(&mut server), [ship()]);
    let line = |server: &RecordedServer| {
        let place = server.app.port_walk.ship_place().expect("aboard");
        place.line(std::time::Instant::now())
    };
    assert!(line(&server).starts_with("Under way for Stickney Yards · leg 1 of 2"));

    // She has 82 seconds to go. Something on the way holds her, and nothing tells of that.
    server.frames.get_mut(PORT_TRADE_FEED).unwrap()["ship"]["voyage"]["eta_real_seconds"] =
        json!(0);
    server.pass(Duration::from_secs(80));
    assert_eq!(asked(&mut server), [Value::Null; 0]);
    server.pass(Duration::from_secs(5));
    assert_eq!(asked(&mut server), [ship()]);
    server.pass(Duration::from_secs(60));
    assert_eq!(asked(&mut server), [Value::Null; 0]);
    assert!(line(&server).ends_with("due now"));

    // No line of text moves her.
    let news = "Salt Moth docks at Stickney Yards.";
    server.deliver(&OutputEvent::Sys(RichText::plain(news)));
    assert!(line(&server).ends_with("due now"));
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_ship_that_docks_with_her_autopilot_on_shows_none() {
    for end in ["docked", "on a pad"] {
        let mut server = RecordedServer::new();
        server.deliver(&bridge(false));
        now_shows(&mut server, "off the lanes");
        let flown = json!({
            "mode": "free_flight", "clamp": { "contact_id": "D-1", "hull_id": "#42" },
            "bridge": { "seat": "helm", "guidance": "prograde", "autopilot": "Ceres Halo" }
        });
        server.deliver(&panel(SPACE_COCKPIT_FEED, flown));
        let held = |server: &RecordedServer| {
            let frame = server.app.panels.get(SPACE_COCKPIT_FEED).expect("a frame");
            let of = |path: &str| frame.pointer(path).cloned().unwrap_or_default();
            [
                of("/mode"),
                of("/bridge/guidance"),
                of("/bridge/autopilot"),
                of("/clamp"),
            ]
        };
        assert_eq!(held(&server)[2], "Ceres Halo");
        now_shows(&mut server, end);
        let none = Value::Null;
        assert_eq!(
            held(&server),
            [json!("docked"), none.clone(), none.clone(), none],
            "{end}"
        );
    }
}
