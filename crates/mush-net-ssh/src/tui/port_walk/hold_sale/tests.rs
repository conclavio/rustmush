//! The sale of the whole hold against the recorded server, with the drawer over a text screen.

#![cfg(test)]

use mush_proto::OutputEvent;

use super::super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

const PLANT: &str = "tacsim.part.plant.light_mk1";

/// The hold, by good, amount and the bid that takes it. A bid of the hold counts one part, and
/// listing 0 is no bid.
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
        if listing == 0 {
            row["bid_here"] = json!(null);
        }
        row
    });
    *items = rows.collect();
}

/// Changes the row of a good in the hold: the bid of a good refuses, or its goods are sold and still there.
fn row<'a>(server: &'a mut RecordedServer, good: &str) -> &'a mut Value {
    let frame = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
    let items = frame["ship"]["stowage"]["items"].as_array_mut().unwrap();
    items.iter_mut().find(|row| row["good"] == good).unwrap()
}

fn refuses(server: &mut RecordedServer, good: &str, why: &str, waits: bool) {
    let bid = &mut row(server, good)["bid_here"];
    bid["can_sell"] = false.into();
    bid["sell_blocked_text"] = why.into();
    bid["sell_waits"] = waits.into();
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
    says(&mut server, "lots are sold.");
}

/// Two of the three parts are worn, so the bid is gone once the sound one is sold.
#[test]
fn a_part_that_the_bid_does_not_take_is_left_out() {
    let mut server = sells(&[(PLANT, 3, 14), ICE, ORE]);
    says(
        &mut server,
        "[SELL] up to 3 t of tacsim.part.plant.light_mk1 for up to ",
    );
    assert_eq!(sent(&mut server), ["+market/sell 14=1"]);
    changes(&mut server, &[(PLANT, 2, 0), ICE, ORE]);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[(PLANT, 2, 0), ORE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    changes(&mut server, &[(PLANT, 2, 0)]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(
        &mut server,
        "The sale of the hold is over. 3 of 5 sales went out.",
    );
    says(
        &mut server,
        "Not sold: tacsim.part.plant.light_mk1. Its bid takes",
    );

    // Another bid than the one agreed to gets nothing.
    let mut server = sells(&[ICE, ORE]);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[("metal_ore", 40, 6)]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(&mut server, "Not sold: metal_ore. Its bid takes");
    says(&mut server, "The sale of the hold is over.");
}

/// A house may pay for only a part of a lot. The run sells to it as long as it takes more, and says what stays.
#[test]
fn a_sale_that_took_only_a_part_is_sold_again() {
    let mut server = sells(&[ORE, ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    changes(&mut server, &[("metal_ore", 25, 5), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    changes(&mut server, &[("metal_ore", 15, 0), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[("metal_ore", 15, 0)]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(
        &mut server,
        "The sale of the hold is over. 3 of 4 sales went out.",
    );
    says(
        &mut server,
        "Not sold: the rest of metal_ore. Its bid takes",
    );
}

/// The board does not show this bid, so the player agreed to one part. The others stay.
#[test]
fn no_more_parts_are_sold_than_the_player_agreed_to() {
    let mut server = sells(&[(PLANT, 4, 999), ICE]);
    says(
        &mut server,
        "[SELL] 1 t of tacsim.part.plant.light_mk1 for ",
    );
    assert_eq!(sent(&mut server), ["+market/sell 999=1"]);
    changes(&mut server, &[(PLANT, 3, 999), ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[(PLANT, 3, 999)]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(&mut server, "1 of 2 lots are sold whole. Still aboard,");
    says(&mut server, "3 × tacsim.part.plant.light_mk1.");

    let mut server = sells(&[(PLANT, 2, 999)]);
    changes(&mut server, &[(PLANT, 1, 999)]);
    says(&mut server, "Only some of the lot is sold. Still aboard,");

    // The parts that stay are not counted as sold while the run waits either.
    let mut server = sells(&[(PLANT, 4, 999), ICE]);
    holds(&mut server, &[(PLANT, 3, 999), ICE]);
    refuses(&mut server, "ice_ore", "Too many sales.", true);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED * 2);
    says(&mut server, "0 of 2 lots are sold so far.");
}

/// The server may have been busy, so the sale goes out once more. Then the others go on without it.
#[test]
fn a_sale_that_does_not_show_does_not_stop_the_rest() {
    let mut server = sells(&[ORE, ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    server.pass(SALE_WAIT);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    server.pass(SALE_WAIT);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[ORE]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(&mut server, "Not sold: metal_ore. The game does not show");
    // It stands among the lines of the game too, for the drawer may be closed.
    server.press(b"\x1b");
    says(&mut server, "[Trade] The sale of the hold is over. 2 of 2");
}

/// The next sale does not wait for goods that are sold and stay, for the game asks for those again.
#[test]
fn a_sale_whose_goods_stay_in_the_hold_is_sold() {
    let mut server = sells(&[ORE, ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    holds(&mut server, &[("metal_ore", 40, 0), ICE]);
    row(&mut server, "metal_ore")["handing_over_qty"] = 40.into();
    server.change(&["port.trade/ship"]);
    server.pass(HAND_OVER_WAIT - ANSWERED);
    assert_eq!(sent(&mut server), [""; 0], "they may leave at any moment");
    server.pass(ANSWERED * 2);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    changes(&mut server, &[("metal_ore", 40, 0)]);
    row(&mut server, "metal_ore")["handing_over_qty"] = 40.into();
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED * 2);
    says(&mut server, "All 2 lots are sold.");
    says(&mut server, "Sold, but still in the hold: metal_ore.");
}

/// A house that takes no more for a while is sold to last, and the run waits for it. A refusal that does not end
/// by itself is told at the end.
#[test]
fn a_sale_that_has_to_wait_goes_out_later() {
    const CARBON: (&str, i64, i64) = ("carbon_ore", 5, 8);
    let mut server = sells(&[CARBON, ORE, ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 8=all"]);
    holds(&mut server, &[ORE, ICE]);
    refuses(
        &mut server,
        "metal_ore",
        "Too many sales, so nothing was sold.",
        true,
    );
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED * 2);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"], "the other first");
    holds(&mut server, &[ORE]);
    refuses(
        &mut server,
        "metal_ore",
        "Too many sales, so nothing was sold.",
        true,
    );
    server.change(&["port.trade/ship"]);
    server.pass(ASK_EVERY * 4);
    assert_eq!(sent(&mut server), [""; 0]);
    says(
        &mut server,
        "2 of 3 lots are sold so far. The buyers are still settling",
    );
    // Nothing tells that it takes more again, so the run asks.
    holds(&mut server, &[ORE]);
    server.pass(ASK_EVERY + ANSWERED * 2);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);

    let mut server = sells(&[CARBON, ORE, ICE]);
    holds(&mut server, &[ORE, ICE]);
    refuses(&mut server, "metal_ore", "That house has no money.", false);
    refuses(
        &mut server,
        "ice_ore",
        "Too many sales, so nothing was sold.",
        true,
    );
    server.change(&["port.trade/ship"]);
    server.pass(ROOM_WAIT + ANSWERED * 2);
    assert_eq!(sent(&mut server), ["+market/sell 8=all"]);
    says(
        &mut server,
        "The buyers did not settle the last sales in time. 1 of 3 sales",
    );
    says(&mut server, "Not sold: metal_ore. That house has no money.");
    says(&mut server, "Not sold: ice_ore. It did not go out.");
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
/// The hold keeps a find, which sells by its own row.
#[test]
fn a_find_is_not_sold_with_the_rest() {
    const FIND: (&str, i64, i64) = ("star_window", 1, 13);
    let mut server = sells(&[FIND, ORE, ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    changes(&mut server, &[FIND, ICE]);
    assert_eq!(sent(&mut server), ["+market/sell 7=all"]);
    let frame = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
    frame["ship"]["stowage"]["sales"] = json!([
        { "id": 41, "net_minor": 280_000 }, { "id": 42, "net_minor": 50_039 },
    ]);
    changes(&mut server, &[FIND]);
    assert_eq!(sent(&mut server), [""; 0]);
    says(
        &mut server,
        "All 2 lots are sold. They bring you 3300.39 cr.",
    );
    says(&mut server, "a find is sold by itself: star_window.");
}

#[test]
fn the_key_sells_again_when_the_sale_is_over() {
    let mut server = sells(&[ORE]);
    let brings = |server: &mut RecordedServer, sales: Value| {
        let frame = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
        frame["ship"]["stowage"]["sales"] = sales;
    };
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    brings(&mut server, json!([{ "id": 41, "net_minor": 280_000 }]));
    changes(&mut server, &[]);
    says(&mut server, "The lot is sold. It brings you 2800.00 cr.");
    changes(&mut server, &[ORE]);
    twice(&mut server);
    assert_eq!(sent(&mut server), ["+market/sell 5=all"]);
    // The first sale is not counted again.
    brings(
        &mut server,
        json!([{ "id": 41, "net_minor": 280_000 }, { "id": 42, "net_minor": 100 }]),
    );
    changes(&mut server, &[]);
    says(&mut server, "It brings you 1.00 cr.");
}
