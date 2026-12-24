//! The Exchange desk against the recorded server (doc 53 unit CL.31).

#![cfg(test)]

use mush_proto::{OutputEvent, RichText};
use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, where a player begins, and Shift-Tab goes to Trade.
const TRADE: &[u8] = b"\x14\x1b[Z";

/// The desk on tab `number`, with every answer there and nothing noted yet.
fn desk(server: &mut RecordedServer, number: &[u8]) {
    server.press(TRADE);
    server.press(b"e");
    server.press(number);
    server.pass(ANSWERED);
    server.commands.clear();
    server.asked.clear();
}

/// The sections of `port.finance` that were asked for since the last call.
fn asked(server: &mut RecordedServer) -> Vec<Value> {
    let requests = server.asked.drain(..).filter(|r| r.feed == FINANCE_FEED);
    requests.map(|r| r.params["sections"].clone()).collect()
}

fn finance(server: &mut RecordedServer) -> &mut Value {
    server.frames.get_mut(FINANCE_FEED).unwrap()
}

/// The row of a good in the frame that the server answers with.
fn good<'a>(server: &'a mut RecordedServer, section: &str, code: &str) -> &'a mut Value {
    let rows = finance(server)[section]["rows"].as_array_mut().unwrap();
    rows.iter_mut().find(|row| row["good"] == code).unwrap()
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

fn hides(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(!screen.contains(text), "{text:?} is on\n{screen}");
    }
}

// ---- opening ----

/// The done test of CL.31: a tab that has moved sends no command.
#[test]
fn opening_a_tab_sends_no_command_and_asks_for_its_sections_once() {
    let mut server = RecordedServer::new();
    server.press(TRADE);
    server.press(b"e");
    for (key, sections) in [
        (b"1", json!(["market_history"])),
        (b"2", json!(["order_depth"])),
        (b"3", json!(["my_listings"])),
        (b"4", json!(["my_orders"])),
        (b"5", json!(["credit", "obligations"])),
    ] {
        server.press(key);
        server.pass(ANSWERED);
        server.press(b"jjkk");
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [sections]);
    }
    assert_eq!(server.commands, [""; 0]);
    server.press(b"r");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server).len(), 1, "the refresh key");

    // Esc goes back to the drawer, and nothing is asked for behind it.
    server.press(b"\x1b");
    server.pass(ANSWERED);
    shows(&mut server, &["Port:"]);
    server.change(&["port.finance/credit"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0]);
}

#[test]
fn a_change_asks_again_only_for_what_the_tab_shows() {
    let mut server = RecordedServer::new();
    server.change(&[]);
    desk(&mut server, b"3");
    server.change(&["port.finance/my_orders", "port.finance/obligations"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0]);
    finance(&mut server)["my_listings"]["rows"][0]["quantity"] = json!(7);
    server.change(&["port.finance/my_listings"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!(["my_listings"])]);
    shows(&mut server, &["7 × structural alloy stock"]);
}

#[test]
fn a_lost_answer_is_no_empty_list() {
    let empty = [
        "No price history is kept here yet.",
        "Nobody offers or wants anything here now.",
        "You have nothing listed.",
        "You have no orders.",
        "You owe nothing.",
    ];
    for (number, empty) in [b"1", b"2", b"3", b"4", b"5"].into_iter().zip(empty) {
        let mut server = RecordedServer::new();
        server.refusal = Some("You're doing that too fast.");
        desk(&mut server, number);
        shows(&mut server, &["too fast. Press r to ask again."]);
        hides(&mut server, &[empty]);
        server.refusal = None;
        for list in ["market_history", "order_depth", "my_listings", "my_orders"] {
            finance(&mut server)[list]["rows"] = json!([]);
        }
        finance(&mut server)["obligations"]["rows"] = json!([]);
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &[empty]);
    }
}

/// Away from every port the two lists of the port are empty, and that is no quiet market.
#[test]
fn away_from_a_port_the_lists_of_the_port_say_so() {
    for number in [b"1", b"2"] {
        let mut server = RecordedServer::new();
        let frame = finance(&mut server);
        for key in ["port", "venue", "port_name"] {
            frame[key] = Value::Null;
        }
        for list in ["market_history", "order_depth"] {
            frame[list]["rows"] = json!([]);
        }
        desk(&mut server, number);
        shows(&mut server, &["You are not at a market here."]);
    }
}

/// The order book is that of the port where one stands, and what is the player's own is not.
#[test]
fn another_room_asks_again_for_the_lists_of_the_port() {
    let room = |id: &str| {
        OutputEvent::Room(mush_proto::RoomView {
            id: id.into(),
            name: "Exchange Hall".to_owned(),
            zone: None,
            desc: "The trading floor.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::new(),
        })
    };
    for (number, asks) in [(b"1", 1), (b"2", 1), (b"3", 0)] {
        let mut server = RecordedServer::new();
        desk(&mut server, number);
        server.deliver(&room("#1"));
        server.deliver(&room("#2"));
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server).len(), asks);
    }
}

// ---- the port's prices ----

/// B-500: a good whose bids stopped shows none, and not the price of a past week.
#[test]
fn the_latest_price_is_the_one_on_the_board() {
    let mut server = RecordedServer::new();
    finance(&mut server)["now_ic"] = json!(3 * 604_800 + 5);
    let week = |n: i64, ask: Value, bid: Value| json!({ "start_ic": n * 604_800, "ask_minor": ask, "bid_minor": bid });
    let metals = good(&mut server, "market_history", "metals");
    metals["periods"] = json!([
        week(0, json!(18_000), json!(16_000)),
        week(2, json!(20_000), json!(19_500)),
        week(3, json!(24_000), Value::Null),
    ]);
    metals["latest_ask_minor"] = json!(24_000);
    metals["latest_bid_minor"] = Value::Null;
    desk(&mut server, b"1");
    for _ in 0..7 {
        server.press(b"j");
    }
    shows(
        &mut server,
        &[
            "metal concentrate",
            "Ask 240cr       ▁▃█",
            "Bid none        ▁█",
            "On the board now: ask 240cr, bid none",
            "this IC week: ask 240cr, bid none",
            "last IC week: ask 200cr, bid 195cr",
            "3 IC weeks ago: ask 180cr, bid 160cr",
        ],
    );

    let metals = good(&mut server, "market_history", "metals");
    metals.as_object_mut().unwrap().remove("latest_bid_minor");
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["ask 240cr, bid unknown"]);
}

#[test]
fn a_terminal_without_utf8_gets_plain_bars() {
    let mut server = RecordedServer::new();
    let metals = good(&mut server, "market_history", "metals");
    metals["periods"] = json!([{ "ask_minor": 1 }, { "ask_minor": 2 }]);
    let mut caps = server.app.caps();
    caps.utf8 = false;
    server.app.set_caps(caps);
    desk(&mut server, b"1");
    shows(&mut server, &[".@"]);
    hides(&mut server, &["▁", "█"]);
}

/// The rows of the Works tab and its quest key open the prices on their own good.
#[test]
fn the_desk_opens_on_a_good() {
    let mut server = RecordedServer::new();
    server.press(b"\x14\t");
    server.press(b"jjj\r");
    server.pass(ANSWERED);
    shows(&mut server, &["1:Price History", "> metal concentrate"]);
    server.press(b"\x1b");
    server.press(b"m");
    server.pass(ANSWERED);
    shows(
        &mut server,
        &["You hold 1 of the 32 listings a seller may."],
    );
    server.press(b"\x1b\x1b[Z");
    server.press(b"jjjjjjjj\r");
    server.pass(ANSWERED);
    shows(&mut server, &["Credit Line", "Arrears & Debts"]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn the_order_book_shows_each_side_what_is_sold_whole_and_what_the_seller_gets() {
    let mut server = RecordedServer::new();
    let alloys = good(&mut server, "order_depth", "structural_alloys");
    alloys["bids"]["rows"][0]["unfunded_qty"] = json!(5);
    alloys["bids"]["rows"][0]["net_unit_minor"] = json!(44_000);
    alloys["bids"]["total"] = json!(3);
    alloys["bids"]["truncated"] = json!(true);
    let rows = finance(&mut server)["order_depth"]["rows"].clone();
    let rows = rows.as_array().unwrap();
    let at = rows
        .iter()
        .position(|row| row["good"] == "structural_alloys");
    desk(&mut server, b"2");
    for _ in 0..at.unwrap() {
        server.press(b"j");
    }
    shows(
        &mut server,
        &[
            "Ask 450cr          Bid 449cr          Last trade 450cr",
            "Last trade: 450cr   Band: 300cr..450cr   Volume (7d): 4500cr",
            "450.00cr × 6989 (cumulative 6989)",
            "300.00cr × 20, grade 4",
            "449.00cr × 10 (cumulative 10), 5 more unfunded, 440cr to the seller",
            "2 more not shown.",
        ],
    );
    let alloys = good(&mut server, "order_depth", "structural_alloys");
    let row = alloys.as_object_mut().unwrap();
    row.remove("asks");
    row.remove("traded_minor");
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["Volume (7d): unknown"]);
}

// ---- the player's own ----

/// Wherever the player stands: the sample is read at Stickney, and this listing is at another port.
#[test]
fn a_listing_is_withdrawn_from_its_gate_on_the_second_press() {
    let mut server = RecordedServer::new();
    finance(&mut server)["my_listings"]["rows"][0]["port_name"] = json!("Ceres Freeport");
    server.app.set_clock(|| 1_502_177 - 7_200);
    desk(&mut server, b"3");
    shows(
        &mut server,
        &[
            "for sale 20 × structural alloy stock, grade 4",
            "300.00cr       Ceres Freeport     ends in 2h",
            "Withdrawing ends the listing and forfeits its fee.",
            "You hold 1 of the 32 listings a seller may.",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &["Press Enter again to withdraw (+market/withdraw 87)"],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+market/withdraw 87"]);
    let answer = "Listing #87 is withdrawn.";
    server.deliver(&OutputEvent::Sys(RichText::plain(answer)));
    shows(&mut server, &[answer]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!(["my_listings"])]);
}

#[test]
fn a_listing_with_a_shut_gate_says_why_and_whose_it_is() {
    let mut server = RecordedServer::new();
    let row = &mut finance(&mut server)["my_listings"]["rows"][0];
    row["can_withdraw"] = json!(false);
    row["withdraw_blocked_text"] = json!("Its goods are on their way to a buyer.");
    row["is_open"] = json!(false);
    row["organization_name"] = json!("Dock Union");
    row["private_to"] = json!({ "kind": "object", "id": "#7", "name": "Ann" });
    row["object_name"] = json!("Salt Moth");
    desk(&mut server, b"3");
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "Withdraw: Its goods are on their way to a buyer.",
            "Salt Moth",
            "closed, as Dock Union",
            "Offered only to: Ann",
        ],
    );
    hides(&mut server, &["forfeits"]);

    let row = &mut finance(&mut server)["my_listings"]["rows"][0];
    for key in ["can_withdraw", "is_open"] {
        row.as_object_mut().unwrap().remove(key);
    }
    server.press(b"r");
    server.pass(ANSWERED);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "The server did not say whether you can.",
            "unknown, as Dock",
        ],
    );
}

/// An order that is paid stays until its goods are in.
#[test]
fn an_open_order_is_taken_up_and_stays_until_its_goods_are_in() {
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 296_141 - 60);
    desk(&mut server, b"4");
    shows(
        &mut server,
        &[
            "#6       1 × structural alloy stock",
            "open, ends in 1m",
            "1 × structural alloy stock at 450.00cr each: 450.00cr",
            "settled",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    let ask = "Press Enter again to accept for 450.00cr (+market/accept 6)";
    shows(&mut server, &[ask]);
    server.press(b"\r");
    assert_eq!(server.commands, ["+market/accept 6"]);

    let row = &mut finance(&mut server)["my_orders"]["rows"][0];
    row["state"] = json!("paid");
    row["contract_id"] = json!(16);
    row["expires_utc"] = Value::Null;
    server.change(&["port.finance/my_orders"]);
    server.pass(ANSWERED);
    shows(
        &mut server,
        &["paid, the goods are on their way", "Contract #16"],
    );
    server.commands.clear();
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0], "it is paid once");
}

/// Q-53-7: nobody pays what they were not told.
#[test]
fn an_order_without_its_total_is_not_taken_up() {
    let mut server = RecordedServer::new();
    let row = &mut finance(&mut server)["my_orders"]["rows"][0];
    row.as_object_mut().unwrap().remove("total_text");
    desk(&mut server, b"4");
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["The server did not say how much it is."]);
}

#[test]
fn the_debts_stand_under_the_credit_line_and_are_paid_from_their_gate() {
    let mut server = RecordedServer::new();
    finance(&mut server)["obligations"]["rows"][0]["can_pay"] = json!(true);
    desk(&mut server, b"5");
    shows(
        &mut server,
        &[
            "Captain (#41): 23643.00cr to spend, 847.00cr held, 24490.00cr in all — active",
            "to Stickney Yards",
        ],
    );
    hides(&mut server, &["Tickets"]);
    server.press(b"\r");
    shows(
        &mut server,
        &["Press Enter again to pay 5.00cr (+debts/pay 51)"],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+debts/pay 51"]);

    let credit = finance(&mut server)["credit"].as_object_mut().unwrap();
    credit.remove("held_text");
    server.change(&["port.finance/credit"]);
    server.pass(ANSWERED);
    shows(&mut server, &["unknown held"]);
}

/// The samples' own rows, so that a renamed field fails here and not on a player's screen.
#[test]
fn every_row_of_the_samples_is_drawn_with_no_unknown_field() {
    let frame = sample("port_finance.json");
    for (number, list) in [
        (b"1", "market_history"),
        (b"2", "order_depth"),
        (b"3", "my_listings"),
        (b"4", "my_orders"),
        (b"5", "obligations"),
    ] {
        let mut server = RecordedServer::new();
        desk(&mut server, number);
        let rows = frame[list]["rows"].as_array().unwrap();
        assert!(!rows.is_empty(), "{list}");
        for _ in rows {
            hides(&mut server, &["unknown"]);
            server.press(b"j");
        }
    }
}
