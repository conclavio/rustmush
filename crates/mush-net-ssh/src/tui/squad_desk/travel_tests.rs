//! The journey, the checkpoints and what is held, of the Squad desk against the recorded server (doc 53 unit
//! CL.57a).

#![cfg(test)]

use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::unit_tests::{asked, frame, go_to, hides, shows, without};
use super::*;

/// The desk on the tab of the travels, at the time of the samples.
fn desk(server: &mut RecordedServer) {
    super::unit_tests::desk(server, b"4");
    server.app.set_clock(|| 1_218);
}

fn list(server: &RecordedServer) -> String {
    super::unit_tests::list(server, SquadDeskTab::TravelCommand)
}

fn watch(server: &mut RecordedServer) -> &mut Value {
    &mut frame(server, TRAVEL)["watch"]
}

/// Somebody on their own feet, before the first checkpoint.
fn walk(server: &mut RecordedServer) -> &mut Value {
    let journey = &mut frame(server, TRAVEL)["journey"];
    *journey = json!({
        "kind": "road", "vehicle": null, "way": "North Ridge Road", "at": "Depot",
        "next": { "name": "Gate Seven", "due_ic": 1_218 + 24 * 125 }, "arrival_ic": 1_218 + 24 * 600,
        "held": null, "destination": "Rim Camp", "can_cancel": true, "cancel_blocked_text": null,
        "turns_back": true,
    });
    journey
}

#[test]
fn a_watch_an_order_to_wait_and_a_hold_are_there_and_each_can_be_ended() {
    let mut server = RecordedServer::new();
    desk(&mut server);
    let text = list(&server);
    for line in [
        "Your Journey\nYou are not traveling.\nCheckpoint Watch & Interception\nYou watch Water Tower\n",
        "    Watch Security Gate\n    Watch Water Tower\n",
        "Studio Tour Bus stands here\nYou wait for Ann\nYou hold Studio Tour Bus at Water Tower\n",
    ] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    for (row, says) in [
        (
            "Watch Security Gate",
            "You are already staking a checkpoint out (+stakeout/end first).",
        ),
        (
            "Studio Tour Bus stands here",
            "The Studio Tour Bus is already stopped here.",
        ),
    ] {
        go_to(&mut server, row);
        shows(&mut server, &[says]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0], "{row}");
    }
    for (row, detail, asks, sends) in [
        (
            "You watch Water Tower",
            "Whatever comes along stops in front of you.",
            "end the watch",
            "+stakeout/end",
        ),
        (
            "You wait for Ann",
            "If they come to where you are, you stop them.",
            "stop waiting for Ann",
            "+intercept/release #92",
        ),
        (
            "You hold Studio",
            "It lasts as long as somebody stays at the checkpoint.",
            "let Studio Tour Bus go",
            "+intercept/release #2",
        ),
    ] {
        go_to(&mut server, row);
        shows(&mut server, &[detail]);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0], "{row}");
        shows(
            &mut server,
            &[&format!("Press Enter again to {asks} ({sends})")],
        );
        server.press(b"\r");
        assert_eq!(server.commands, [sends]);
        server.pass(ANSWERED);
        server.commands.clear();
    }
    asked(&mut server);
    server.change(&["atlas.travel/watch"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [(TRAVEL, json!(["watch"]))]);
}

#[test]
fn a_passenger_cannot_turn_back() {
    let mut server = RecordedServer::new();
    server
        .frames
        .insert(TRAVEL.to_owned(), sample("atlas_travel_passenger.json"));
    desk(&mut server);
    go_to(
        &mut server,
        "Aboard the Studio Tour Bus, on the Studio Tour",
    );
    shows(
        &mut server,
        &[
            "Stopped at Water Tower by Watcher, 0s ago.",
            "Next is Forecourt & Bus Stop.",
        ],
    );
    hides(
        &mut server,
        &["│Enter: ", "You are not traveling.", "Arrives"],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    // The time goes on without another answer.
    server.app.set_clock(|| 1_218 + 61);
    shows(&mut server, &["Stopped at Water Tower by Watcher, 1m ago."]);
}

#[test]
fn a_walker_reads_real_times_and_what_a_stop_does_before_the_press() {
    let mut server = RecordedServer::new();
    walk(&mut server);
    desk(&mut server);
    go_to(&mut server, "On the North Ridge Road");
    shows(
        &mut server,
        &[
            "Enter: Turn back to the room you left",
            "Past Depot.",
            "Next is Gate Seven, in about 2m.",
            "Arrives in about 10m.",
            "You go to Rim Camp.",
        ],
    );
    server.app.set_clock(|| 1_218 + 100);
    shows(
        &mut server,
        &["Next is Gate Seven, in about 25s.", "Arrives in about 8m."],
    );
    server.app.set_clock(|| 1_218 + 200);
    shows(&mut server, &["Next is Gate Seven, now."]);

    walk(&mut server)["turns_back"] = json!(false);
    server.change(&["atlas.travel/journey"]);
    server.pass(ANSWERED);
    shows(
        &mut server,
        &[
            "Enter: Stop here, on the road",
            "Stopping here leaves you on the road, where you are.",
        ],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+travel/cancel"]);

    let mut server = RecordedServer::new();
    without(walk(&mut server), "turns_back");
    desk(&mut server);
    go_to(&mut server, "On the North Ridge Road");
    shows(
        &mut server,
        &["The server did not say whether it takes you back or leaves you on the road."],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_ship_and_a_road_that_somebody_is_stranded_on_have_no_act() {
    for (values, title, says) in [
        (
            json!({ "kind": "ship", "vehicle": "Phoenix" }),
            "Aboard the Phoenix, under way",
            &[
                "+travel/status says where she is bound and when she arrives.",
                "She may have docked since. r: refresh looks again.",
            ][..],
        ),
        (
            json!({ "kind": "stranded" }),
            "Stopped on the North Ridge Road",
            &["At Depot."],
        ),
        // A restart forgets where they were.
        (
            json!({ "kind": "stranded", "at": null }),
            "Stopped on the North Ridge Road",
            &["Where on the road is not known any more."],
        ),
        (json!({ "way": null }), "On the way", &["Past Depot."]),
    ] {
        let mut server = RecordedServer::new();
        let journey = walk(&mut server);
        journey["can_cancel"] = json!(false);
        journey["cancel_blocked_text"] = json!("You are not traveling.");
        for (key, value) in values.as_object().unwrap() {
            journey[key] = value.clone();
        }
        desk(&mut server);
        go_to(&mut server, title);
        shows(&mut server, says);
        hides(&mut server, &["│Enter: ", "You are not traveling."]);
    }
}

#[test]
fn a_hold_counts_down_and_a_vehicle_and_a_checkpoint_are_taken_from_their_gates() {
    let mut server = RecordedServer::new();
    let held = watch(&mut server);
    held["watching"] = json!(null);
    held["waiting_for"] = json!(null);
    held["holding"]["rows"] =
        json!([{ "id": "#7", "name": "Gil", "at": "Depot", "by": "intercept", "ends_utc": 1_818 }]);
    held["checkpoints"]["rows"] =
        json!([{ "name": "Gate", "ways": ["Ridge Road", "Rim Way"], "can_watch": true }]);
    held["vehicle_here"] = json!({ "id": "#2", "name": "Studio Tour Bus", "can_hold": true });
    desk(&mut server);
    let text = list(&server);
    for line in ["You watch no checkpoint\n", "You wait for nobody\n"] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    go_to(&mut server, "You hold Gil at Depot");
    shows(&mut server, &["It ends by itself in about 10m."]);
    server.app.set_clock(|| 1_518);
    shows(&mut server, &["It ends by itself in about 5m."]);
    server.app.set_clock(|| 1_900);
    shows(&mut server, &["It ends by itself now."]);
    for (row, detail, sends) in [
        (
            "Watch Gate",
            &["On the Ridge Road, the Rim Way."][..],
            "+stakeout Gate",
        ),
        (
            "Studio Tour Bus stands here",
            &[
                "Board it and it will take you.",
                "It may have left since. r: refresh looks again.",
            ],
            "+intercept #2",
        ),
    ] {
        go_to(&mut server, row);
        shows(&mut server, detail);
        server.press(b"\r\r");
        assert_eq!(server.commands, [sends]);
        server.pass(ANSWERED);
        server.commands.clear();
    }
}

/// 53c §3.15: that the other is under way is not to be learned here.
#[test]
fn whom_somebody_waits_for_reads_the_same_whatever_they_do() {
    let screen = |other: Value| {
        let mut server = RecordedServer::new();
        watch(&mut server)["waiting_for"] = other;
        desk(&mut server);
        go_to(&mut server, "You wait for Ann");
        server.screen()
    };
    let still = screen(json!({ "id": "#92", "name": "Ann" }));
    let goes = json!({ "id": "#92", "name": "Ann", "at": "Gate", "is_under_way": true, "next": { "name": "Gate" } });
    assert_eq!(screen(goes), still);
}

#[test]
fn what_is_not_said_of_a_journey_or_a_watch_is_unknown() {
    let mut server = RecordedServer::new();
    frame(&mut server, TRAVEL)["journey"] = json!({ "kind": "road" });
    *watch(&mut server) = json!({ "holding": { "rows": [{}] } });
    desk(&mut server);
    let text = list(&server);
    for line in [
        "On the unknown\n",
        "What you watch: unknown\nWhat is in this list is unknown.\nA vehicle here: unknown\nWhom you wait for: \
         unknown\nYou hold unknown at unknown\n",
    ] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    go_to(&mut server, "On the unknown");
    shows(
        &mut server,
        &[
            "The server did not say whether you can.",
            "Past unknown. Whether somebody stopped it: unknown",
            "Next: unknown",
            "Arrives at an unknown time.",
            "Where you go: unknown",
        ],
    );
    go_to(&mut server, "You hold unknown at unknown");
    shows(
        &mut server,
        &[
            "The server did not say which one it is.",
            "It ends by itself at an unknown time.",
        ],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}
