//! The keys that spend money, against the recorded server (Q-53-7).

#![cfg(test)]

use super::super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

/// The drawer on its Trade tab, with every answer there. The first ask is #72, at 800 cr.
fn trade_tab() -> RecordedServer {
    let mut server = RecordedServer::new();
    server.press(b"\x14\x1b[Z");
    server.pass(ANSWERED);
    server.commands.clear();
    server
}

fn frame(server: &mut RecordedServer) -> &mut Value {
    server.frames.get_mut(PORT_TRADE_FEED).unwrap()
}

/// The server has a price for 5 of #72.
fn quotes(server: &mut RecordedServer, id: i64, unit_price_minor: i64) {
    frame(server)["open_quotes"] = json!([{
        "quote_id": id, "listing_id": 72, "quantity": 5, "unit_price_minor": unit_price_minor,
        "total_minor": 5 * unit_price_minor
    }]);
}

/// The answers come, and the player looks at them.
fn answered(server: &mut RecordedServer) {
    server.pass(ANSWERED);
    server.pass(ANSWERED);
    let _ = server.screen();
}

/// The time passes in which a key that is held down comes again.
fn lets_go(server: &mut RecordedServer) {
    let pressed = &mut server.app.port_walk.spending.pressed;
    *pressed = pressed.and_then(|at| at.checked_sub(LET_GO));
}

fn says(server: &mut RecordedServer, text: &str) {
    let screen = server.screen();
    assert!(screen.contains(text), "{text:?} is not on\n{screen}");
}

fn sent(server: &mut RecordedServer) -> Vec<String> {
    std::mem::take(&mut server.commands)
}

const NOTHING: [&str; 0] = [];
const ON_ITS_WAY: &str = "A purchase is on its way.";

#[test]
fn a_purchase_from_the_board_says_what_it_costs_and_waits_for_the_second_press() {
    for key in [b"b", b"\r"] {
        let mut server = trade_tab();
        server.press(key);
        assert_eq!(sent(&mut server), NOTHING);
        says(
            &mut server,
            "5 x strategic ore, run-of-mine for 4000.00 cr. Press the key again to send it",
        );
        // Another key cancels, also one that comes back to the same row.
        server.press(b"jk");
        server.press(key);
        assert_eq!(sent(&mut server), NOTHING);
        // Another row, and another quantity, is another purchase.
        server.press(b"j");
        server.press(key);
        server.press(b"]");
        server.press(key);
        assert_eq!(sent(&mut server), NOTHING);
        server.press(key);
        assert_eq!(sent(&mut server).len(), 1);
    }
}

/// The keys that spend, and those of the Sailing tab that make the ship leave or end her orders.
#[test]
fn a_first_press_runs_out_after_eight_seconds() {
    for (kind, key) in [
        (PortDrawerKind::Trade, b'b'),
        (PortDrawerKind::Sailing, b'u'),
        (PortDrawerKind::Sailing, b'x'),
    ] {
        let mut server = trade_tab();
        server.app.port_walk.drawer = Some(kind);
        // The passage waits for the list of ports.
        answered(&mut server);
        answered(&mut server);
        let waits = |server: &mut RecordedServer, time: Duration| {
            let (_, at) = server.app.port_walk.armed_drawer_action.as_mut().unwrap();
            *at = at.checked_sub(time).unwrap();
        };
        server.press(&[key]);
        waits(&mut server, SECOND_PRESS);
        server.press(&[key]);
        assert_eq!(sent(&mut server), NOTHING, "{}", char::from(key));
        waits(&mut server, SECOND_PRESS - Duration::from_secs(1));
        server.press(&[key]);
        assert_eq!(sent(&mut server).len(), 1, "{}", char::from(key));
    }
}

/// The board can change under the cursor between the two presses.
#[test]
fn a_new_price_or_another_lot_under_the_cursor_is_asked_for_anew() {
    let changes: [fn(&mut Value); 2] = [
        |row| row["unit_price_minor"] = json!(90_000),
        |row| row["id"] = json!(99),
    ];
    for change in changes {
        let mut server = trade_tab();
        server.press(b"b");
        change(&mut frame(&mut server)["listings"][0]);
        let all: &[&str] = &["listings"];
        server.app.port_feeds.refresh(PORT_TRADE_FEED, all);
        answered(&mut server);
        server.press(b"b");
        assert_eq!(sent(&mut server), NOTHING);
        server.press(b"b");
        assert_eq!(sent(&mut server).len(), 1);
    }
}

#[test]
fn a_key_that_is_held_down_buys_once() {
    let mut server = trade_tab();
    server.press(&[b'\r'; 30]);
    assert_eq!(sent(&mut server), ["+market/quote 72=5"]);
    quotes(&mut server, 9, 80_000);
    for _ in 0..10 {
        server.pass(ANSWERED);
        let _ = server.screen();
        server.press(&[b'\r'; 5]);
    }
    assert_eq!(sent(&mut server), ["+market/accept 9"]);
}

#[test]
fn nothing_more_is_bought_until_the_board_was_read_again() {
    let mut server = trade_tab();
    server.press(b"bb");
    lets_go(&mut server);
    server.press(b"b");
    says(&mut server, ON_ITS_WAY);
    lets_go(&mut server);
    server.press(b"b");
    assert_eq!(sent(&mut server), ["+market/quote 72=5"], "it has no price");

    quotes(&mut server, 9, 80_000);
    server.pass(ANSWERED);
    assert_eq!(sent(&mut server), ["+market/accept 9"]);
    server.silent = true;
    let _ = server.screen();
    // An answer that is lost is no board, however long it takes.
    for _ in 0..3 {
        lets_go(&mut server);
        server.press(b"bb");
        server.pass(Duration::from_secs(11));
        let _ = server.screen();
    }
    assert_eq!(sent(&mut server), NOTHING);

    server.silent = false;
    server.press(b"r");
    answered(&mut server);
    server.press(b"b");
    assert_eq!(sent(&mut server), NOTHING, "it asks again");
    server.press(b"b");
    assert_eq!(sent(&mut server), ["+market/quote 72=5"]);
}

/// The total that the player confirmed is the most that is paid.
#[test]
fn a_price_that_has_gone_up_is_not_taken_up() {
    let mut server = trade_tab();
    server.press(b"bb");
    quotes(&mut server, 9, 80_001);
    frame(&mut server)["listings"][0]["unit_price_minor"] = json!(80_001);
    answered(&mut server);
    assert_eq!(sent(&mut server), ["+market/quote 72=5"]);
    says(&mut server, "Nothing was bought. It costs 4000.05 cr now");
    lets_go(&mut server);
    server.press(b"b");
    says(&mut server, "for 4000.05 cr");
    assert_eq!(sent(&mut server), NOTHING);
}

#[test]
fn a_sale_takes_one_press() {
    let mut server = trade_tab();
    let mut bid = frame(&mut server)["listings"][0].clone();
    bid["side"] = json!("bid");
    bid["good"] = json!("metals");
    bid["wanted_qty"] = json!(20);
    frame(&mut server)["listings"] = json!([bid]);
    server.press(b"r");
    answered(&mut server);
    server.press(b"ls");
    assert_eq!(sent(&mut server), ["+market/sell 72=3"]);
}

/// `u` on the Trade tab and `w` on the Sailing tab, two tabs on.
#[test]
fn filling_the_tank_and_the_stores_asks_first_and_goes_out_once() {
    let fill = [
        "+ship/order buy propellant fill short=partial",
        "+ship/order buy provisions fill short=partial",
    ];
    let terms = "Reaction mass and provisions for the next departure, at the port's price";
    for (kind, key) in [
        (PortDrawerKind::Trade, b'u'),
        (PortDrawerKind::Sailing, b'w'),
    ] {
        let mut server = trade_tab();
        server.app.port_walk.drawer = Some(kind);
        answered(&mut server);
        server.press(&[key]);
        assert_eq!(sent(&mut server), NOTHING);
        says(&mut server, terms);
        server.press(&[key; 20]);
        assert_eq!(sent(&mut server), fill);
        lets_go(&mut server);
        server.press(&[key]);
        says(&mut server, ON_ITS_WAY);
        answered(&mut server);
        server.press(&[key; 20]);
        assert_eq!(sent(&mut server), NOTHING, "it is still held down");
        lets_go(&mut server);
        server.press(&[key]);
        assert_eq!(sent(&mut server), NOTHING);
        server.press(&[key]);
        assert_eq!(sent(&mut server), fill);
    }
}

/// The bulletin is up to a day old, so the order names the most that it may pay.
#[test]
fn an_order_from_the_bulletin_costs_no_more_than_it_said_and_goes_out_once() {
    let bulletin = |ask: i64| {
        json!({ "metals": [
            { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport",
              "best_ask_minor": ask, "best_ask_qty": 25, "is_current_port": true },
            { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney Yards",
              "best_bid_minor": 26_000, "best_bid_qty": 20, "is_current_port": false }
        ] })
    };
    let mut server = trade_tab();
    frame(&mut server)["market_bulletins"]["by_good"] = bulletin(18_000);
    server.press(b"a");
    answered(&mut server);
    server.press(b"\r");
    says(
        &mut server,
        "5 x metals for 900.00 cr at most, to sell at Stickney Yards",
    );
    // A new bulletin came before the second press.
    frame(&mut server)["market_bulletins"]["by_good"] = bulletin(18_060);
    let all: &[&str] = &["market_bulletins"];
    server.app.port_feeds.refresh(PORT_TRADE_FEED, all);
    answered(&mut server);
    server.press(b"\r");
    assert_eq!(sent(&mut server), NOTHING);
    says(&mut server, "5 x metals for 905.00 cr at most");
    server.press(&[b'\r'; 20]);
    answered(&mut server);
    server.press(&[b'\r'; 20]);
    let order = "+ship/order buy metals 5 max=181 short=hold";
    assert_eq!(sent(&mut server), [order]);
}
