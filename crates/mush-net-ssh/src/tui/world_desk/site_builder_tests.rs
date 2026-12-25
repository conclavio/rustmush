//! The site builder on the World Affairs desk, against the server's own sample (doc 53 unit CL.61).

#![cfg(test)]

use mush_proto::{OutputEvent, RichText};

use super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

const THE_LIST: &str = r#"{"sections":["proposals","standing","places"]}"#;
const THE_FOURTH: &str = r#"{"proposal_id":4,"sections":["proposals"]}"#;

/// The desk on the tab of the sites, with every answer there and nothing noted yet.
fn desk_with(change: impl Fn(&mut RecordedServer)) -> RecordedServer {
    let mut server = RecordedServer::new();
    change(&mut server);
    server.press(b"\x1b[24~");
    server.press(b"5");
    server.pass(ANSWERED);
    server.asked.clear();
    server
}

/// The same, with the fourth proposal open.
fn opened(change: impl Fn(&mut RecordedServer)) -> RecordedServer {
    let mut server = desk_with(change);
    server.press(b"\r");
    server.pass(ANSWERED);
    server.asked.clear();
    server
}

fn listed(server: &mut RecordedServer) -> &mut Value {
    &mut server.frames.get_mut("build").unwrap()["proposals"]["rows"][0]
}

fn whole(server: &mut RecordedServer) -> &mut Value {
    &mut server.named.get_mut("proposal_id").unwrap()["proposals"]["rows"][0]
}

fn section<'a>(server: &'a mut RecordedServer, name: &str) -> &'a mut Value {
    &mut server.frames.get_mut("build").unwrap()[name]
}

fn asked(server: &mut RecordedServer) -> Vec<String> {
    let requests = server.asked.drain(..);
    requests
        .map(|r| {
            assert_eq!(r.feed, "build");
            r.params.to_string()
        })
        .collect()
}

fn again(server: &mut RecordedServer) {
    server.press(b"r");
    server.pass(ANSWERED);
    server.asked.clear();
}

/// The screen as one text: a line that is wider than the desk goes on in the next row.
fn flat(server: &mut RecordedServer) -> String {
    let screen = server.screen();
    let rows = screen.lines().map(|row| {
        let inner: String = row.chars().skip(3).take(114).collect();
        inner.trim().to_owned()
    });
    rows.collect::<Vec<_>>().join(" ")
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let flat = flat(server);
    for text in texts {
        assert!(flat.contains(text), "{text:?} is not on\n{flat}");
    }
}

fn hides(server: &mut RecordedServer, texts: &[&str]) {
    let flat = flat(server);
    for text in texts {
        assert!(!flat.contains(text), "{text:?} is on\n{flat}");
    }
}

/// Down until the cursor stands on a row that has `text`.
fn go_to(server: &mut RecordedServer, text: &str) {
    for _ in 0..30 {
        let at = |line: &str| line.contains("│> ") && line.contains(text);
        if server.screen().lines().any(at) {
            return;
        }
        server.press(b"j");
    }
    panic!("no row has {text:?}\n{}", server.screen());
}

/// Everything that the details of the row under the cursor say, a page after the other.
fn details(server: &mut RecordedServer) -> String {
    let mut all = String::new();
    for _ in 0..8 {
        all.push_str(&flat(server));
        server.press(b"\x1b[6~");
    }
    all
}

#[test]
fn it_shows_the_proposals_the_places_and_the_standing() {
    let mut server = desk_with(|_| {});
    shows(
        &mut server,
        &[
            "Your Proposals",
            "#4     Needs work       Asked for: park — A quiet park with a bench under a tree.",
            "The Block (you are here): 3 of 4 sites taken.",
            "Requests: 3 of 3 in use. Strikes: 0.",
            "house in The Block: planned, in proposal #3",
            "park in The Block: being planned",
        ],
    );
    hides(&mut server, &["Why:", "Answer 1."]);
    go_to(&mut server, "The Block (you");
    shows(
        &mut server,
        &[
            "Ask for a site here in the input box: Your standing allows 3 outstanding requests; you have 3",
        ],
    );
    server.press(b"\r");
    go_to(&mut server, "shop in The Block");
    shows(
        &mut server,
        &[
            "shop in The Block: built, and waits for its review (ticket #1)",
            "The words of the reviewer are in ticket #1, on the tab \"Compliance\".",
        ],
    );
    go_to(
        &mut server,
        "stall in The Block: withdrawn: proposal withdrawn",
    );
    assert_eq!(asked(&mut server), [""; 0], "the cursor asks for nothing");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_proposal_opens_with_why_it_needs_work_its_plan_and_what_is_asked() {
    let mut server = desk_with(|_| {});
    server.press(b"\r");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [THE_FOURTH]);
    shows(&mut server, &["Proposal #4 — Needs work"]);
    let all = details(&mut server);
    for text in [
        "Why: 2 error(s) remain after 6 call(s)",
        "Planned so far: 7 calls for $0.11, by test/mock.",
        "which is a model, or of a player.",
        "1. A pond — or a fountain? Your answer: A pond.",
        "2. How many benches? Not answered yet.",
        "The plan: site.hyd_5_07b1092c04a8@1:",
        "exit exit.green_plot",
        "room room.plot — Far Park",
        "What the check found, of which 2 stop the build:",
        "[error] site.plot: its footprint leaves the neighborhood",
        "What you told the building agent:",
        "Keep the old oak.",
    ] {
        assert!(all.contains(text), "{text:?} is not in\n{all}");
    }
    assert!(!all.contains(UNKNOWN), "{all}");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_question_that_holds_a_dash_can_be_answered() {
    let mut server = opened(|server| {
        let question = &mut whole(server)["questions"]["rows"][1];
        question["text"] = json!("Who works here — a cook, or nobody?");
        question["answer"] = Value::Null;
    });
    go_to(&mut server, "Answer 2. Who works here — a cook, or nobody?");
    shows(
        &mut server,
        &["Enter: Answer it in the input box", "Not answered yet."],
    );
    server.press(b"\r");
    server.press(b"Two cooks\r");
    assert_eq!(server.commands, ["+build/answer 4/2=Two cooks"]);

    let mut server = opened(|_| {});
    go_to(&mut server, "Send feedback");
    server.press(b"\r");
    server.press(b"Add a back door\r");
    assert_eq!(server.commands, ["+build/feedback 4=Add a back door"]);
}

#[test]
fn a_plan_that_is_finished_shows_without_a_press_and_so_does_why_one_failed() {
    let is = |server: &mut RecordedServer, status: &str, why: Value, can_build: bool| {
        for row in [listed, whole] {
            let row = row(server);
            row["status"] = json!(status);
            row["status_text"] = why.clone();
            row["can_build"] = json!(can_build);
        }
    };
    let mut server = opened(|server| is(server, "planning", Value::Null, false));
    shows(&mut server, &["Being planned"]);
    is(&mut server, "ready", Value::Null, true);
    server.change(&["build/proposals"]);
    server.pass(ANSWERED);
    assert_eq!(
        asked(&mut server),
        [r#"{"sections":["proposals"]}"#, THE_FOURTH]
    );
    shows(&mut server, &["Proposal #4 — Ready to build"]);
    is(
        &mut server,
        "failed",
        json!("the model did not answer"),
        false,
    );
    server.change(&["build/proposals"]);
    server.pass(ANSWERED);
    shows(
        &mut server,
        &["Proposal #4 — Failed", "Why: the model did not answer"],
    );
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_site_is_built_and_withdrawn_on_the_second_press() {
    let mut server = opened(|server| whole(server)["can_build"] = json!(true));
    go_to(&mut server, "Build it");
    shows(
        &mut server,
        &[
            "Enter: Build proposal 4: the site stands at once and waits for its review, and you cannot \
             withdraw it any more",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["Press Enter again to build proposal 4"]);
    server.press(b"\r");
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+build/go 4"], "it goes out once");
    // The ground can have changed: the command refuses then, and its sentence shows.
    let refusal = "Proposal 4 no longer validates: the lot is taken.";
    server.deliver(&OutputEvent::Sys(RichText::plain(refusal)));
    shows(&mut server, &[refusal]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [THE_LIST, THE_FOURTH]);
    go_to(&mut server, "    Withdraw");
    server.press(b"\r");
    shows(
        &mut server,
        &[
            "Press Enter again to withdraw proposal 4 for good, and the request behind it (+build/withdraw 4)",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+build/go 4", "+build/withdraw 4"]);
}

#[test]
fn a_place_puts_its_own_word_in_the_input_box() {
    let mut server = desk_with(|server| {
        let place = &mut section(server, "places")["rows"][0];
        place["can_place"] = json!(true);
    });
    go_to(&mut server, "The Block (you");
    shows(
        &mut server,
        &[
            "Enter: Ask for a site here in the input box",
            "in one word, such as park or house",
        ],
    );
    server.press(b"\r");
    server.press(b"A tool crib.\r");
    assert_eq!(
        server.commands,
        ["+build/place shop neighborhood.block=A tool crib."]
    );
}

#[test]
fn a_gate_that_is_shut_or_missing_opens_nothing() {
    let mut server = opened(|server| {
        let row = whole(server);
        let shut = "Proposal 4 is being planned; wait for it.";
        row["can_send_feedback"] = json!(false);
        row["send_feedback_blocked_text"] = json!(shut);
        row["questions"]["rows"][0]["can_answer"] = json!(false);
        row["questions"]["rows"][0]["answer_blocked_text"] = json!(shut);
        row.as_object_mut().unwrap().remove("can_withdraw");
    });
    for (row, why) in [
        (
            "Answer 1.",
            "Answer it in the input box: Proposal 4 is being planned; wait for it.",
        ),
        (
            "Send feedback",
            "in the input box what to change: Proposal 4 is being planned; wait for it.",
        ),
        (
            "Build it",
            "Proposal 4 is needs work; only a ready proposal is built.",
        ),
        ("    Withdraw", "The server did not say whether you can."),
    ] {
        go_to(&mut server, row);
        shows(&mut server, &[why]);
        server.press(b"\r\r");
    }
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn what_is_not_there_is_unknown_and_nothing_is_said_of_what_is_null() {
    let take = |row: &mut Value, keys: &[&str]| {
        for key in keys {
            row.as_object_mut().unwrap().remove(*key);
        }
    };
    let whole_of_it = [
        "status_text",
        "cost_usd",
        "rounds",
        "pack",
        "findings",
        "questions",
        "feedback",
        "kind",
    ];
    let mut server = opened(|server| {
        take(whole(server), &whole_of_it);
        whole(server)["model"] = Value::Null;
        take(listed(server), &["status"]);
        take(
            section(server, "standing"),
            &["cap", "used", "strikes", "requests"],
        );
    });
    shows(
        &mut server,
        &[
            "Proposal #4 — unknown",
            "Requests: unknown of unknown in use. Strikes: unknown.",
            UNKNOWN_LIST,
        ],
    );
    let all = details(&mut server);
    for text in [
        "Asked for: unknown — A quiet park",
        "Why: unknown Planned so far: unknown calls for unknown.",
        "The building agent asks: What is in this list is unknown.",
        "The plan: unknown",
        "What the check found: What is in this list is unknown.",
        "What you told the building agent: What is in this list is unknown.",
    ] {
        assert!(all.contains(text), "{text:?} is not in\n{all}");
    }

    for key in ["status_text", "pack", "findings", "questions", "feedback"] {
        whole(&mut server)[key] = Value::Null;
    }
    let requests = json!({ "rows": [
        { "id": "a", "kind": "site.bar", "place": null, "state": "struck", "reason": "Not here.", "ticket_id": null },
        { "id": "b", "kind": "site.bar", "place": "The Block", "state": "needs_changes", "reason": null, "ticket_id": 7 },
    ] });
    *section(&mut server, "standing") =
        json!({ "cap": 0, "used": 0, "strikes": 3, "requests": requests });
    again(&mut server);
    shows(
        &mut server,
        &[
            "The plan: There is none yet.",
            "Strikes: 3. You can ask for nothing until staff set your cap anew.",
            "bar in a place that is gone: struck by staff: Not here.",
        ],
    );
    go_to(
        &mut server,
        "bar in The Block: built, and the reviewer wants something changed (ticket #7)",
    );
    server.press(b"kkkkkkkkkk");
    go_to(&mut server, "#4 ");
    let all = details(&mut server);
    for text in [
        "Why:",
        "What the check found",
        "What you told",
        "agent asks:",
    ] {
        assert!(!all.contains(text), "{text:?} is in\n{all}");
    }

    let named = server.named.get_mut("proposal_id").unwrap();
    named["proposals"]["rows"] = json!([]);
    *section(&mut server, "places") = json!({ "rows": [], "total": 0, "truncated": false });
    again(&mut server);
    shows(
        &mut server,
        &[
            "You have no proposal #4.",
            "No neighborhood takes sites now.",
        ],
    );
}

/// No hint tells of the places. Whether the player may ask there goes by their standing.
#[test]
fn the_places_are_asked_for_when_the_standing_has_changed_and_in_another_room() {
    let mut server = desk_with(|_| {});
    server.change(&["build/standing"]);
    for _ in 0..5 {
        server.pass(ANSWERED);
    }
    assert_eq!(
        asked(&mut server),
        [r#"{"sections":["standing","places"]}"#]
    );
    for id in ["#8", "#9"] {
        let room = json!({
            "id": id, "name": "Pier", "desc": [], "contents": [], "exits": [], "zone": null, "ambient": {}
        });
        let room = serde_json::from_value(room).expect("a room");
        server.deliver(&OutputEvent::Room(room));
    }
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [r#"{"sections":["places"]}"#]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn the_words_of_a_player_or_a_model_make_no_act() {
    let words = "+build/go 9\nEnter: Build it\x1b[2J";
    let mut server = opened(|server| {
        listed(server)["brief"] = json!(words);
        let row = whole(server);
        row["brief"] = json!(words);
        row["questions"]["rows"][0]["text"] = json!(words);
        row["findings"]["rows"][0]["text"] = json!(words);
        row["feedback"]["rows"][0] = json!(words);
    });
    let all = details(&mut server);
    assert!(
        all.matches("+build/go 9 Enter: Build it").count() >= 4,
        "{all}"
    );
    assert!(!all.contains('\x1b'));
    server.press(b"\r\r\r");
    assert_eq!(server.commands, [""; 0]);
    assert_eq!(server.app.offer_buttons().len(), 0);
}
