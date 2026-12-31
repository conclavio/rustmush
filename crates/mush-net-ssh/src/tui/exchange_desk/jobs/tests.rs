//! The Jobs desk (doc 53 unit CL.37): its words against the file that all three clients read, and its keys
//! against the recorded server.

#![cfg(test)]

use serde_json::json;

use super::super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::super::works::tests::says_the_same_in;
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, and Enter the desk on the board.
const BOARD: &[u8] = b"\x14\r";

#[test]
fn the_desk_says_the_same_as_the_other_clients() {
    let same = |desk: &str, desk_of: fn(&Value, &Value) -> Vec<Group>| {
        says_the_same_in("jobs_desk_words.json", desk, desk_of);
    };
    same("board", |frame, case| {
        let route = case["route"].as_str().unwrap_or("");
        board_desk(&frame["board"], frame["now_ic"].as_i64(), route)
    });
    same("work", |frame, _| {
        work_desk(&frame["work"], frame["now_ic"].as_i64())
    });
    same("for_hire", |frame, _| {
        vec![for_hire_desk(&frame["crew_for_hire"])]
    });
    same("crew", |frame, _| crew_desk(&frame["crew"]));
    same("passengers", |frame, _| {
        passengers_desk(&frame["passengers"])
    });
    same("salvage", |frame, _| {
        salvage_desk(&frame["salvage"], frame["now_utc"].as_i64())
    });
    same("used_hulls", |frame, _| {
        vec![used_hulls_desk(&frame["used_hulls"])]
    });
}

fn jobs(server: &mut RecordedServer) -> &mut Value {
    server.frames.get_mut(JOBS_FEED).unwrap()
}

/// The desk on tab `number`, with every answer there.
fn open(change: impl FnOnce(&mut RecordedServer), number: &[u8]) -> RecordedServer {
    let mut server = RecordedServer::new();
    change(&mut server);
    server.press(BOARD);
    server.press(number);
    server.pass(ANSWERED);
    server
}

/// Goes down to the row whose Enter does this.
fn go_to(server: &mut RecordedServer, act: &str) {
    for _ in 0..60 {
        if server.screen().contains(act) {
            return;
        }
        server.press(b"j");
    }
    panic!("{act:?} is on no row\n{}", server.screen());
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

/// The done test of the move: no tab sends a command when it opens.
#[test]
fn each_tab_asks_for_its_sections_and_sends_no_command() {
    let mut server = open(|_| {}, b"1");
    let asked = |server: &mut RecordedServer| {
        let requests = server.asked.drain(..);
        let requests = requests.filter(|r| r.feed != "port.trade" && r.feed != "party");
        requests
            .map(|r| (r.feed.to_owned(), r.params["sections"].clone()))
            .collect::<Vec<_>>()
    };
    let one = |feed: &str, sections: Value| vec![(feed.to_owned(), sections)];
    assert_eq!(asked(&mut server), one(JOBS_FEED, json!(["board"])));
    for (key, feed, sections) in [
        (b"2", JOBS_FEED, json!(["work"])),
        (b"3", JOBS_FEED, json!(["crew_for_hire", "crew"])),
        (b"4", FLEET_FEED, json!(["passengers"])),
        (b"5", OPERATIONS_FEED, json!(["salvage", "used_hulls"])),
    ] {
        server.press(key);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), one(feed, sections));
    }
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_haul_names_its_pay_and_its_bond_and_is_taken_once() {
    let mut server = open(|_| {}, b"1");
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    let price = "Press Enter again to take haul 19 for 200.00cr, and leave a bond of 150.00cr";
    shows(&mut server, &[price]);
    server.press(b"\r\r\r");
    assert_eq!(server.commands, ["+haul/accept 19 go"]);
}

#[test]
fn a_first_press_leaves_the_screen_after_eight_seconds() {
    let mut server = open(|_| {}, b"1");
    let asks = "Press Enter again to take haul 19";
    server.app.set_clock(|| 292_865);
    server.press(b"\r");
    shows(&mut server, &[asks]);
    // No key is pressed.
    server.app.set_clock(|| 292_873);
    server.pass(ANSWERED);
    assert!(!server.screen().contains(asks));
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn the_board_shows_one_kind_alone_and_the_drawer_opens_it_so() {
    let mut server = open(|_| {}, b"1");
    // Up from the first row goes around to the last.
    server.press(b"kkkkk\r");
    server.pass(ANSWERED);
    let last = server.asked.last().unwrap().params.clone();
    assert_eq!(last, json!({ "kind": "escort", "sections": ["board"] }));
    // The second row of the drawer is the haulage.
    let mut server = RecordedServer::new();
    server.press(b"\x14j\r");
    server.pass(ANSWERED);
    let last = server.asked.iter().rfind(|r| r.feed == JOBS_FEED).unwrap();
    assert_eq!(
        last.params,
        json!({ "kind": "haul", "sections": ["board"] })
    );
    assert_eq!(server.commands, [""; 0]);
}

/// Done when: a player who offers to crew shows on the board.
#[test]
fn a_player_who_offers_to_work_gets_a_page_that_the_player_writes() {
    let mut server = open(|_| {}, b"1");
    go_to(&mut server, "Enter: Write the page");
    shows(&mut server, &["Hand, a rating for mining, technician"]);
    server.press(b"\r");
    assert_eq!(server.app.input_text(), "page Hand=");
    assert_eq!(server.commands, [""; 0]);
}

/// Done when: a shipper sees no way to deliver (B-251).
#[test]
fn the_pilot_delivers_and_the_shipper_does_not() {
    for (role, commands) in [("taker", vec!["+haul/deliver 18 go"]), ("poster", vec![])] {
        let mut server = open(
            |server| {
                let work = &mut jobs(server)["work"];
                let mut haul = work["rows"][0].take();
                haul["roles"] = json!([role]);
                haul["can_deliver"] = json!(role == "taker");
                *work = json!({ "rows": [haul], "total": 1, "truncated": false });
            },
            b"2",
        );
        server.press(b"\r\r");
        assert_eq!(server.commands, commands, "{role}");
    }
}

/// Done when: the crew has a person who was hired, for the first time.
#[test]
fn a_hired_person_is_listed_and_a_hire_names_its_wage() {
    let mut server = open(
        |server| {
            let mut frame = sample("port_jobs_crew.json");
            for section in ["crew", "crew_for_hire"] {
                jobs(server)[section] = frame[section].take();
            }
        },
        b"3",
    );
    server.press(b"\r");
    let hire = "Press Enter again to hire Rook Adeyemi for 10.00cr an IC day";
    shows(&mut server, &[hire, "Ilya Mendes (#802)"]);
    server.press(b"\r");
    let terms = "ca1d3a514ffcbf9b60b954405a84b87e504f20dda472d976a2689440acee7f23";
    assert_eq!(server.commands, [format!("+sortie/hire #803={terms}")]);
    server.pass(ANSWERED);
    go_to(&mut server, "Enter: End the hire of Ilya Mendes");
    server.press(b"\r\r");
    assert_eq!(server.commands.last().unwrap(), "+sortie/discharge #802");
}

#[test]
fn a_claim_that_cannot_be_filed_says_why() {
    let mut server = open(|_| {}, b"5");
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &["The registry's books for Occator Rim wait while a field is open there."],
    );
}
