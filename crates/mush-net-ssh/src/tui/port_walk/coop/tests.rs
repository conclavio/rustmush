//! The Co-op tab of the drawer against the recorded server (doc 53 unit CL.39).

#![cfg(test)]

use super::super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

/// The drawer on its Co-op tab, with every answer there. `can` opens the gate of the offer.
fn tab(can: bool) -> (RecordedServer, Value) {
    let mut server = RecordedServer::new();
    let offer = &mut server.frames.get_mut(FINANCE_FEED).unwrap()["coop_offer"];
    if can {
        offer["can_enroll"] = json!(true);
    }
    let offer = offer.clone();
    server.press(b"\x14\t\t\t");
    server.pass(ANSWERED);
    server.screen();
    (server, offer)
}

/// The screen in one line: the tab wraps what is long.
fn screen(server: &mut RecordedServer) -> String {
    let screen = server.screen();
    let words = screen.split(|c: char| c.is_whitespace() || "│║─┘┐".contains(c));
    words
        .filter(|w| !w.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}

#[test]
fn the_tab_draws_the_charter_and_the_offer_and_sends_no_command() {
    let (mut server, offer) = tab(false);
    let screen = screen(&mut server);
    let coop = &server.frames[FINANCE_FEED]["coop"];
    for text in [
        format!(
            "Your charter: {} ({}) — in force",
            word(coop, "hull_name"),
            word(coop, "mark")
        ),
        format!(
            "Free ships: {} of {}.",
            offer["free_ship_count"], offer["ship_count"]
        ),
        format!(
            "until you buy the ship out for {}.",
            word(&offer, "buyout_text")
        ),
        format!("Sign On: {}", word(&offer, "enroll_blocked_text")),
    ] {
        assert!(screen.contains(&text), "{text:?} is not on\n{screen}");
    }
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_captain_signs_on_with_the_servers_terms_on_the_second_press_and_once() {
    let (mut server, offer) = tab(true);
    // A name of the player's own.
    server.press(b"n");
    server.press(&[0x7f; 30]);
    server.press(b"Lark\r");
    assert_eq!(server.commands, [""; 0]);
    // The tab shows the terms whole.
    let (_, terms) = sign_on(&offer, "Lark").unwrap();
    let asks = format!("Press Enter again to send: {terms}.");
    let said = screen(&mut server);
    assert!(said.contains(&asks), "{said}");
    std::thread::sleep(std::time::Duration::from_millis(600));
    server.press(b"\r");
    assert_eq!(server.commands, ["+coop/enroll Lark"]);
    server.press(b"\r");
    assert!(screen(&mut server).contains("Sent, waiting for the game."));
    assert_eq!(server.commands.len(), 1);
}

#[test]
fn terms_that_the_server_did_not_give_sign_nobody_on() {
    let row = |without: &str| {
        let mut offer =
            super::super::super::recorded_server::sample("port_finance.json")["coop_offer"].clone();
        offer["can_enroll"] = json!(true);
        offer.as_object_mut().unwrap().remove(without);
        offer
    };
    assert!(sign_on(&row("params"), "Lark").is_ok());
    for key in [
        "share_words",
        "buyout_text",
        "dormancy_utc_secs",
        "can_enroll",
    ] {
        assert!(sign_on(&row(key), "Lark").is_err(), "{key}");
    }
    assert_eq!(
        sign_on(&row("params"), " ").unwrap_err(),
        "Give the ship a name first."
    );
}
