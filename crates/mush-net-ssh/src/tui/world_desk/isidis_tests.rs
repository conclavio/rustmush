//! The Isidis operation on the World Affairs desk, against the server's own sample (doc 53 unit CL.60).

#![cfg(test)]

use mush_proto::OutputEvent;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// When the sample was made, by both clocks.
fn made() -> i64 {
    sample("port_network_isidis.json")["now_utc"]
        .as_i64()
        .unwrap()
}

/// The desk on the tab of the operation, with every answer there and nothing noted yet.
fn desk() -> RecordedServer {
    desk_with(|_| {})
}

fn desk_with(change: impl Fn(&mut Value)) -> RecordedServer {
    let mut server = RecordedServer::new();
    server.app.set_clock(made);
    let held = sample("port_network_isidis.json");
    for key in [isidis::SECTION, "now_ic", "now_utc"] {
        frame(&mut server)[key] = held[key].clone();
    }
    change(&mut frame(&mut server)[isidis::SECTION]);
    server.press(b"\x1b[24~");
    server.press(b"2");
    server.pass(ANSWERED);
    server.commands.clear();
    server.asked.clear();
    server
}

fn frame(server: &mut RecordedServer) -> &mut Value {
    server.frames.get_mut(NETWORK).unwrap()
}

fn again(server: &mut RecordedServer, change: impl Fn(&mut Value)) {
    change(&mut frame(server)[isidis::SECTION]);
    server.press(b"r");
    server.pass(ANSWERED);
    server.asked.clear();
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    // A line that is wider than the desk goes on in the next row.
    let rows = screen
        .lines()
        .map(|row| row.trim_matches('│').trim().to_owned());
    let flat = rows.collect::<Vec<_>>().join(" ");
    for text in texts {
        assert!(flat.contains(text), "{text:?} is not on\n{screen}");
    }
}

fn hides(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(!screen.contains(text), "{text:?} is on\n{screen}");
    }
}

/// Down until the cursor stands on a row that has `text`.
fn go_to(server: &mut RecordedServer, text: &str) {
    for _ in 0..30 {
        let screen = server.screen();
        let at = |line: &str| line.contains("│> ") && line.contains(text);
        if screen.lines().any(at) {
            return;
        }
        server.press(b"j");
    }
    panic!("no row has {text:?}\n{}", server.screen());
}

#[test]
fn it_shows_the_operation_the_concession_and_the_past() {
    let mut server = desk();
    shows(
        &mut server,
        &[
            "Isidis Concession Operation",
            "Operation #11 — Notice",
            "Declared 31s ago (IC). The window opens in 27d (IC), about 27 real hours, and closes in 55d (IC), \
             about 55 real hours.",
            "Republic Customs Office, for the Republic, against Occator Water & Propellant and Meridiani \
             Security Group, for the Freeport, defending.",
            "The stake: If the Republic wins, it administers the Isidis Concession",
            "Occator Tank Farm (reaction mass) 2998 / 2905 t",
        ],
    );
    server.press(b"j");
    shows(
        &mut server,
        &[
            "Isidis now: the Freeport administers the Concession, for 2d (IC). Cargo sold at Isidis pays no \
             import duty.",
            "has at least 2905 t of reaction mass when the window closes. The last reading is 2998 t, first \
             read today (IC).",
            "The Concession Review (the Republic): 6 of 6, filled.",
            "Hold the Concession (the Freeport): 3 of 6.",
        ],
    );
    for _ in 0..5 {
        hides(&mut server, &[UNKNOWN]);
        server.press(b"j");
    }
    go_to(&mut server, "Past Operations");
    shows(
        &mut server,
        &[
            "Operation #7, declared 1d ago (IC): it ended with no change at Isidis.",
            "Operation #3, declared 2d ago (IC): the Freeport held the Concession.",
        ],
    );
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn only_a_notice_and_an_open_window_have_work() {
    let mut server = desk_with(|held| held["operation"]["phase"] = json!("open"));
    shows(
        &mut server,
        &[
            "Operation #11 — Open",
            "The window is open. It closes in 55d (IC), about 55 real hours.",
            "Work for It",
        ],
    );
    again(&mut server, |held| {
        held["operation"]["phase"] = json!("settling")
    });
    shows(
        &mut server,
        &[
            "Operation #11 — Settling",
            "The window is closed, and the result is not settled yet.",
        ],
    );
    hides(&mut server, &["Work for It", "Haul #7"]);
    again(&mut server, |held| {
        held["operation"]["phase"] = json!("decided");
        held["operation"]["outcome"] = json!("republic");
    });
    shows(
        &mut server,
        &[
            "Operation #11 — Decided",
            "Decided: the Republic won, and assumed the Concession's administration.",
        ],
    );
    hides(&mut server, &["Work for It"]);

    // `port_network.json` has none.
    again(&mut server, |held| {
        *held = sample("port_network.json")[isidis::SECTION].clone();
    });
    shows(
        &mut server,
        &[
            "No operation is declared at Isidis",
            "When the Concession Review fills, the Republic declares one.",
        ],
    );
    hides(&mut server, &["Work for It", "Past Operations", "unknown"]);
}

/// A job that waits at another port says so.
#[test]
fn a_job_says_its_terms_and_where_to_take_it() {
    let mut server = desk();
    go_to(&mut server, "Haul #7");
    shows(
        &mut server,
        &[
            "600.00cr",
            "The goods wait at Ceres Freeport, and your hull is not docked there.",
            "Carry 30 t of reaction mass from Ceres Freeport to Isidis Concession, with a bond of 300.00cr, \
             within 28d (IC) of taking it. Take it at Ceres Freeport.",
        ],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0], "the gate is shut");
    go_to(&mut server, "Escort #8");
    shows(
        &mut server,
        &["Guard whoever takes the haul on the passage from Ceres Freeport to Isidis Concession"],
    );
}

/// The first Enter names the figures and asks for the game's own preview, and the second takes the job, once.
#[test]
fn a_job_and_the_bid_go_out_on_the_second_press() {
    let mut server = desk();
    go_to(&mut server, "Escort #8 with Salt Moth");
    server.press(b"\r");
    assert_eq!(server.commands, ["+escort/accept 8 with=#411"]);
    shows(
        &mut server,
        &["Press Enter again to take escort #8 with Salt Moth for 400.00cr"],
    );
    server.commands.clear();
    server.press(b"\r");
    assert_eq!(server.commands, ["+escort/accept 8 with=#411 go"]);
    server.press(b"\r\r");
    assert_eq!(server.commands.len(), 1, "it goes out once");
    server.pass(ANSWERED);
    let asked = server.asked.iter().map(|r| r.params["sections"].clone());
    assert!(
        asked
            .into_iter()
            .any(|sections| sections == json!([isidis::SECTION, "regions"]))
    );

    server.commands.clear();
    let bid = frame(&mut server)[isidis::SECTION]["bid"]["listing_id"].clone();
    go_to(&mut server, &format!("The Republic's bid #{bid}"));
    shows(
        &mut server,
        &[
            "Republic Customs Office buys up to 200 t of reaction mass. Sell into it at Stickney Yards.",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "Press Enter again to sell all the reaction mass that you hold there into the bid, 200 t at most",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [format!("+market/sell {bid}=all")]);
}

#[test]
fn what_is_not_there_is_unknown_and_opens_nothing() {
    let mut server = desk_with(|held| {
        let haul = held["work"]["rows"][1].as_object_mut().unwrap();
        haul.insert("can_take".to_owned(), json!(true));
        haul.remove("pay_text");
        let bid = held["bid"].as_object_mut().unwrap();
        bid.remove("can_sell");
    });
    for (row, why) in [
        ("Haul #7", "The server did not say all of its terms."),
        (
            "The Republic's bid #",
            "The server did not say whether you can.",
        ),
    ] {
        go_to(&mut server, row);
        shows(&mut server, &[why]);
        server.press(b"\r\r");
    }
    assert_eq!(server.commands, [""; 0]);

    again(&mut server, |held| *held = json!({}));
    shows(
        &mut server,
        &[
            "Operation unknown",
            "Occator Tank Farm (unknown) unknown / unknown t",
            "What is in this list is unknown.",
            "The Republic's bid: unknown",
        ],
    );
    hides(&mut server, &["No job is posted", " 0 "]);
    server.press(b"kkkk");
    go_to(&mut server, "The Concession");
    shows(
        &mut server,
        &[
            "Isidis now: unknown",
            "The last reading is unknown t, first read on an unknown day.",
            "The clocks: unknown",
        ],
    );
}

#[test]
fn it_asks_once_when_the_window_has_opened_and_in_another_place() {
    let mut server = desk_with(|held| held["operation"]["opens_ic"] = json!(made() + 240));
    // Ten seconds, and the minute in which the server moves it on.
    server.app.set_clock(|| made() + 69);
    server.pass(ANSWERED);
    assert_eq!(server.asked.len(), 0);
    server.app.set_clock(|| made() + 70);
    frame(&mut server)["now_ic"] = json!(made() + 240);
    frame(&mut server)["now_utc"] = json!(made() + 70);
    for _ in 0..5 {
        server.pass(ANSWERED);
    }
    assert_eq!(server.asked.len(), 1);

    server.asked.clear();
    for id in ["#8", "#9"] {
        let room = json!({
            "id": id, "name": "Pier", "desc": [], "contents": [], "exits": [], "zone": null, "ambient": {}
        });
        let room = serde_json::from_value(room).expect("a room");
        server.deliver(&OutputEvent::Room(room));
    }
    server.pass(ANSWERED);
    let asked = std::mem::take(&mut server.asked);
    assert_eq!(asked.len(), 1);
    assert_eq!(asked[0].params["sections"], json!([isidis::SECTION]));
    assert_eq!(server.commands, [""; 0]);
}

/// The pilot stays in the same room aboard. The number of the ship is not in the header of an answer of
/// `port.network`.
#[test]
fn it_asks_when_the_players_ship_docks_or_leaves() {
    for in_header in [true, false] {
        let mut server = desk();
        server.numbers_in_header = in_header;
        let of_operation = |server: &mut RecordedServer| {
            let asked = std::mem::take(&mut server.asked).into_iter();
            asked
                .filter(|r| r.params["sections"] == json!([isidis::SECTION]))
                .count()
        };
        for can_take in [true, false] {
            frame(&mut server)[isidis::SECTION]["work"]["rows"][1]["can_take"] = json!(can_take);
            server.change(&["port.trade/ship"]);
            server.pass(ANSWERED);
            assert_eq!(of_operation(&mut server), 1);
            go_to(&mut server, "Haul #7");
            let reason = "your hull is not docked there";
            if can_take {
                hides(&mut server, &[reason]);
            } else {
                shows(&mut server, &[reason]);
            }
        }
        server.change(&["port.finance/credit"]);
        server.pass(ANSWERED);
        assert_eq!(of_operation(&mut server), 0);
        // Off the screen nobody asks.
        server.press(b"1");
        server.pass(ANSWERED);
        server.asked.clear();
        server.change(&["port.trade/ship"]);
        server.pass(ANSWERED);
        assert_eq!(of_operation(&mut server), 0);
        assert_eq!(server.commands, [""; 0]);
    }
}

#[test]
fn it_goes_by_the_rate_that_the_server_says() {
    let mut server = desk();
    frame(&mut server)["ic_rate"] = json!(48);
    again(&mut server, |held| {
        held["operation"]["opens_ic"] = json!(made() + 48 * 7_300);
        held["operation"]["declared_ic"] = json!(made() - 1);
    });
    shows(&mut server, &["about 2 real hours, and closes in"]);
    // The clock of the game goes on by it too.
    server.app.set_clock(|| made() + 1);
    shows(&mut server, &["Declared 49s ago (IC)."]);

    server.asked.clear();
    again(&mut server, |held| {
        held["operation"]["opens_ic"] = json!(made() + 480)
    });
    server.app.set_clock(|| made() + 69);
    server.pass(ANSWERED);
    assert_eq!(server.asked.len(), 0);
    server.app.set_clock(|| made() + 70);
    server.pass(ANSWERED * 3);
    assert_eq!(server.asked.len(), 1);
}
