//! The Cores tab of the Exchange desk (doc 53 unit CL.36): its words against the file that all three
//! clients read, and its keys against the recorded server.

#![cfg(test)]

use super::super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::super::works::tests::says_the_same;
use super::*;

/// The drawer on its Works tab, and from there the second of its rows.
const CORES: &[u8] = b"\x14\tj\r";

#[test]
fn the_desk_says_the_same_as_the_other_clients() {
    says_the_same("cores", |frame, _| {
        core_desk(&frame["core_shop"], frame["now_ic"].as_i64())
    });
    says_the_same("register", |frame, _| {
        vec![register_desk(&frame["end_user"])]
    });
}

fn open() -> RecordedServer {
    let mut server = RecordedServer::new();
    let mut give = |feed: &str, file: &str, section: &str| {
        let frame = server.frames.get_mut(feed).unwrap();
        frame[section] = sample(file)[section].take();
    };
    give(INDUSTRY_FEED, "port_industry_core_shop.json", "core_shop");
    give(OPERATIONS_FEED, "port_operations_end_user.json", "end_user");
    server
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

#[test]
fn a_core_names_its_price_before_it_is_ordered_and_an_offer_is_written_in_the_box() {
    let mut server = open();
    server.press(CORES);
    server.pass(ANSWERED);
    assert_eq!(server.commands, [""; 0]);
    // The first row is the register, and then the classes.
    server.press(b"jj\r");
    assert_eq!(server.commands, [""; 0]);
    let price = "Press Enter again to order a Class II core for 8000.00cr, made in 48 IC hours";
    shows(
        &mut server,
        &["You are not registered as a Class III end user", price],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+core/buy II go"]);
    while !server.screen().contains("Enter: Write the offer") {
        server.press(b"j");
    }
    server.press(b"\r");
    assert_eq!(server.app.input_text(), "+core/offer #902=");
}

/// The World Affairs desk has the same register, and opens it without a command.
#[test]
fn the_register_takes_two_presses_on_the_world_desk_too() {
    let mut server = open();
    server.press(b"\x1b[24~3");
    server.pass(ANSWERED);
    assert_eq!(server.commands, [""; 0]);
    while !server
        .screen()
        .contains("Enter: Register as a Class III end user")
    {
        server.press(b"j");
    }
    server.press(b"\r");
    shows(
        &mut server,
        &["Press Enter again to register as a Class III end user for 2500.00cr, once"],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+enduser/apply go"]);
}
