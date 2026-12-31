//! The filed sailing plan against the server's own sample files (doc 53 unit CL.33). The web and Unity
//! read the same file of cases and words.

#![cfg(test)]

use std::time::Duration;

use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, and two tabs on is Sailing.
const SAILING: &[u8] = b"\x14\t\t";

fn cases() -> Vec<Value> {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/fixtures/sailing_plan.json"
    );
    let text = std::fs::read_to_string(path).expect("the cases");
    let file: Value = serde_json::from_str(&text).expect("the cases");
    file["cases"].as_array().expect("a list").clone()
}

/// The sample of `case` with its changes: a frame that answers a request for `hulls`.
pub fn frame(case: &Value) -> Value {
    let mut frame = sample(&format!(
        "{}.json",
        case["sample"].as_str().expect("a file")
    ));
    for (pointer, value) in case["set"].as_object().into_iter().flatten() {
        let (of, key) = pointer.rsplit_once('/').expect("a pointer");
        frame.pointer_mut(of).expect(pointer)[key] = value.clone();
    }
    for pointer in case["drop"].as_array().into_iter().flatten() {
        let pointer = pointer.as_str().expect("a pointer");
        let (of, key) = pointer.rsplit_once('/').expect("a pointer");
        let of = frame.pointer_mut(of).expect(pointer).as_object_mut();
        of.expect(pointer).remove(key);
    }
    frame["params"] = json!({ "sections": ["hulls"] });
    frame
}

/// The client with this plan, and the Sailing tab open.
fn tab(case: &Value) -> RecordedServer {
    let mut server = RecordedServer::new();
    server.frames.insert(FLEET_FEED.to_owned(), frame(case));
    server.press(SAILING);
    server.pass(ANSWERED);
    let _ = server.screen();
    server.commands.clear();
    server.asked.clear();
    server
}

/// A plan that runs, for the tests of the drawer's keys.
pub fn a_plan_that_runs() -> SailingPlan {
    let frame = frame(&running());
    SailingPlan::of(&frame["hulls"], &frame)
}

fn plan_of(server: &RecordedServer) -> SailingPlan {
    let whole = super::super::port_feeds::Params::new();
    SailingPlan::read(server.app.port_feeds.view(FLEET_FEED, "hulls", &whole))
}

fn open(acts: &[PlanAct]) -> Vec<String> {
    let open = acts.iter().filter_map(|act| Some((act.label, act.open()?)));
    open.map(|(label, command)| format!("{label}: {command}"))
        .collect()
}

#[test]
fn every_case_has_the_words_of_all_three_clients() {
    let cases = cases();
    assert!(cases.len() > 15);
    for case in cases {
        let plan = plan_of(&tab(&case));
        let steps: Vec<Vec<String>> = plan
            .steps
            .iter()
            .map(|it| {
                let words = [&it.head, &it.state, &it.place, &it.why, &it.forecast];
                let words = words.into_iter().cloned();
                words.chain(open(&it.acts)).collect()
            })
            .collect();
        let says = json!({
            "title": plan.title,
            "next_due": plan.next_due,
            "acts": open(&plan.acts),
            "off": plan.why_off(),
            "not_filed": [plan.why_not_filed(1), plan.why_not_filed(14)],
            "steps": steps,
        });
        assert_eq!(says, case["says"], "{}", case["name"]);
    }
}

/// The other two clients take it from the server's file of figures.
#[test]
fn a_plan_that_is_not_there_yet_has_room_for_as_many_steps_as_the_server_says() {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/tacsim/reference.json"
    );
    let text = std::fs::read_to_string(path).expect("the figures");
    let figures: Value = serde_json::from_str(&text).expect("the figures");
    assert_eq!(figures["constants"]["max_sailing_orders"], MAX_STEPS);
}

fn running() -> Value {
    json!({ "sample": "port_fleet_plan" })
}

/// The list of the Exchange desk on the plan, with nothing noted yet.
fn list(case: &Value) -> RecordedServer {
    let mut server = tab(case);
    server.press(b"o");
    server.pass(ANSWERED);
    server.commands.clear();
    server.asked.clear();
    server
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text}\n{screen}");
    }
}

#[test]
fn the_sailing_tab_and_the_list_show_the_plan_and_send_no_command() {
    let mut server = RecordedServer::new();
    server
        .frames
        .insert(FLEET_FEED.to_owned(), frame(&running()));
    server.press(SAILING);
    shows(&mut server, &["(loading...)"]);
    server.pass(ANSWERED);
    shows(
        &mut server,
        &[
            "Sailing plan of the Passenger Moth, revision 3: running.",
            "Next due: order 1 on the next tick.",
        ],
    );
    server.press(b"o");
    server.pass(ANSWERED);
    shows(
        &mut server,
        &[
            "Sailing plan of the Passenger Moth, revision 3: running. 3 of 16 steps.",
            "1. buy structural alloy stock, 2 t, not over 500.00cr/t [next] at Stickney Yards",
            "runs on the next tick",
            "As things stand, it would buy 2 at 450.00cr each from Kasei Metals.",
        ],
    );
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_step_is_moved_skipped_and_struck_from_the_list_on_the_second_press() {
    // Enter opens the first step, and what can be done with it stands below it.
    for (down, does, command) in [
        (1, "move down order 1", "+ship/order move 1=2"),
        (2, "skip order 1", "+ship/order skip 1"),
        (3, "strike order 1", "+ship/order del 1"),
    ] {
        let mut server = list(&running());
        server.press(b"\r");
        server.press(&vec![b'j'; down]);
        server.press(b"\r");
        shows(&mut server, &[does, command]);
        assert_eq!(server.commands, [""; 0]);
        server.press(b"\r");
        assert_eq!(server.commands, [command]);
        server.pass(ANSWERED);
        assert!(server.asked.iter().any(|ask| ask.feed == FLEET_FEED));
    }
}

#[test]
fn a_plan_out_of_reach_gives_the_servers_reason_and_no_key_acts() {
    let held = json!({ "sample": "port_fleet_held" });
    let reason =
        "You file the Salt Moth's sailing plan aboard her, or in the port where she is docked.";
    let mut server = list(&held);
    shows(
        &mut server,
        &["Up, Down, Skip, Strike:", "held: The hold is full."],
    );
    server.press(b"\rjj\r\r");
    assert_eq!(server.commands, [""; 0]);
    let mut server = tab(&held);
    // Resume, Clear, the tank and the stores, and a departure for the plan.
    server.press(b"P");
    server.press(b"xx");
    server.press(b"ww");
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    let log = server.app.port_walk.drawer_log.iter();
    let told = log.filter(|line| line.contains(reason)).count();
    assert_eq!(told, 5, "one for each key that would act");
}

#[test]
fn the_keys_of_the_tab_act_by_the_gates_and_read_the_plan_again() {
    let mut server = tab(&running());
    // A plan that runs has nothing to resume.
    server.press(b"P");
    assert_eq!(server.commands, [""; 0]);
    server.press(b"p");
    server.press(b"xx");
    server.press(b"\r\r");
    let sent = std::mem::take(&mut server.commands);
    assert_eq!(sent[..2], ["+ship/order pause", "+ship/order clear"]);
    assert!(sent[2].starts_with("+ship/order depart "), "{sent:?}");
    server.pass(ANSWERED);
    let asked = server.asked.iter().filter(|ask| ask.feed == FLEET_FEED);
    assert_eq!(asked.count(), 1);
}

#[test]
fn a_plan_is_resumed_on_the_second_press() {
    let mut held = running();
    held["set"] = json!({
        "/hulls/rows/0/orders_plan/state": "paused",
        "/hulls/rows/0/orders_plan/can_resume": true,
        "/hulls/rows/0/orders_plan/resume_blocked_text": null,
    });
    let mut server = tab(&held);
    server.press(b"P");
    server.press(b"jP");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["Press P again to run +ship/order resume"]);
    server.hold(b"PPPP");
    assert_eq!(server.commands, [""; 0], "it is held down");
    server.press(b"P");
    assert_eq!(server.commands, ["+ship/order resume"]);
}

#[test]
fn nothing_is_filed_before_the_plan_was_read() {
    let mut server = RecordedServer::new();
    server.silent = true;
    server.press(SAILING);
    server.pass(ANSWERED);
    let _ = server.screen();
    server.press(b"\r");
    server.press(b"ww");
    assert_eq!(server.commands, [""; 0]);
    server.pass(Duration::from_secs(12));
    shows(&mut server, &["No answer from the game."]);
}

#[test]
fn the_list_asks_once_for_the_forecasts_when_the_server_says_from_when() {
    let mut late = running();
    late["set"] = json!({ "/hulls/rows/0/orders_plan/forecasts_from_utc": 292_735 });
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 292_734);
    server.frames.insert(FLEET_FEED.to_owned(), frame(&late));
    server.press(SAILING);
    server.press(b"o");
    server.pass(ANSWERED);
    server.asked.clear();
    server.pass(ANSWERED);
    assert!(server.asked.is_empty());
    server.app.set_clock(|| 292_735);
    server.pass(ANSWERED);
    server.pass(ANSWERED);
    let asked = server.asked.iter().filter(|ask| ask.feed == FLEET_FEED);
    assert_eq!(asked.count(), 1);
}
