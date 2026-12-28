//! The sale of the whole hold against the recorded server, with the drawer over a text screen.

#![cfg(test)]

use mush_proto::OutputEvent;

use super::super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

const PLANT: &str = "tacsim.part.plant.light_mk1";

/// The hold, by good, amount and the bid that takes it. A bid of the hold counts one part.
fn holds(server: &mut RecordedServer, lots: &[(&str, i64, i64)]) {
    let frame = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
    let items = &mut frame["ship"]["stowage"]["items"];
    let sample = items[0].clone();
    let rows = lots.iter().map(|&(good, qty, listing)| {
        let is_part = good == PLANT;
        let mut row = sample.clone();
        row["good"] = good.into();
        row["label"] = good.into();
        row["qty"] = qty.into();
        row["movable_qty"] = if is_part { 0 } else { qty }.into();
        row["bid_here"] = json!({
            "listing": listing, "qty": if is_part { 1 } else { 90 }, "unit_price_minor": 100, "price_text": "x",
        });
        row
    });
    *items = rows.collect();
}

/// The hold tab, where the player has pressed the key twice.
fn sells(lots: &[(&str, i64, i64)]) -> RecordedServer {
    let mut server = RecordedServer::new();
    holds(&mut server, lots);
    server.press(b"\x14\x1b[Z");
    server.pass(ANSWERED);
    server.press(b"i");
    server.pass(ANSWERED);
    server.commands.clear();
    twice(&mut server);
    server
}

fn twice(server: &mut RecordedServer) {
    server.app.port_walk.spending.let_go();
    server.press(b"v");
    assert_eq!(sent(server), [""; 0]);
    server.press(b"v");
    server.pass(ANSWERED);
}

fn sent(server: &mut RecordedServer) -> Vec<String> {
    std::mem::take(&mut server.commands)
}

/// The game says that the hold has changed, and the board with it.
fn changes(server: &mut RecordedServer, lots: &[(&str, i64, i64)]) {
    holds(server, lots);
    server.change(&["port.trade/ship", "port.trade/listings"]);
    server.pass(ANSWERED * 2);
    let _ = server.screen();
}

fn says(server: &mut RecordedServer, text: &str) {
    let screen = server.screen();
    assert!(screen.contains(text), "{text:?} is not on\n{screen}");
}

const ORE: (&str, i64, i64) = ("metal_ore", 40, 5);
const ICE: (&str, i64, i64) = ("ice_ore", 10, 7);

#[test]
fn the_next_sale_goes_out_when_the_last_one_shows_in_the_hold() {
    let mut server = sells(&[ORE, (PLANT, 2, 14), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    // An answer that shows no sale sends nothing, nor does a change of another good.
    changes(&mut server, &[ORE, (PLANT, 2, 14), ("ice_ore", 9, 7)]);
    assert_eq!(sent(&mut server), [""; 0]);
    // Nor does any other key that trades.
    server.app.port_walk.spending.let_go();
    server.press(b"v");
    says(&mut server, "The hold is being sold.");
    assert_eq!(sent(&mut server), [""; 0]);

    changes(&mut server, &[(PLANT, 2, 14), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 14=1"]);
    changes(&mut server, &[(PLANT, 1, 14), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 14=1"]);
    changes(&mut server, &[ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(&mut server, "The sale of the hold is over.");
}

#[test]
fn a_sale_that_does_not_show_stops_the_rest() {
    let mut server = sells(&[ORE, (PLANT, 2, 14), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    server.pass(SALE_WAIT);
    says(&mut server, "1 of 4 sales went out.");
    says(&mut server, "Not sold: tacsim.part.plant.light_mk1 ");
    says(&mut server, "Not sold: ice_ore ");
    // It stands among the lines of the game too, for the drawer may be closed.
    server.press(b"\x1b");
    says(&mut server, "[Trade] The game does not show");
    changes(&mut server, &[(PLANT, 2, 14), ICE]);
    assert_eq!(sent(&mut server), [""; 0]);
}

#[test]
fn the_rest_is_not_sold_at_another_port_or_after_a_new_login() {
    let mut server = sells(&[ORE, ICE]);
    server.frames.get_mut(PORT_TRADE_FEED).unwrap()["venue"] = "luna".into();
    sent(&mut server);
    changes(&mut server, &[ICE]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(&mut server, "You are no longer at the port.");

    let mut server = sells(&[ORE, ICE]);
    sent(&mut server);
    server.deliver(&OutputEvent::Hello {
        proto: 1,
        server: "s".into(),
        panels: vec![PORT_TRADE_FEED.into()],
        features: Vec::new(),
        asset_pack: None,
    });
    changes(&mut server, &[ICE]);
    assert_eq!(sent(&mut server), [""; 0]);
}

/// The board is not on the screen over a text screen, so the key does not wait for it.
#[test]
fn the_key_sells_again_when_the_sale_is_over() {
    let mut server = sells(&[ORE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    changes(&mut server, &[("metal_ore", 20, 5)]);
    twice(&mut server);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
}
