//! The Exchange desk against the recorded server (doc 53 unit CL.31).

#![cfg(test)]

use mush_proto::{OutputEvent, RichText};
use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, where a player begins, and Shift-Tab goes to Trade.
const TRADE: &[u8] = b"\x14\x1b[Z";

/// The server at the time of its sample, when nothing has run out.
fn at_the_sample() -> RecordedServer {
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 292_607);
    server
}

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

fn room(id: &str) -> OutputEvent {
    OutputEvent::Room(mush_proto::RoomView {
        id: id.into(),
        name: "Exchange Hall".to_owned(),
        zone: None,
        desc: "The trading floor.".into(),
        contents: Vec::new(),
        exits: Vec::new(),
        ambient: std::collections::BTreeMap::new(),
    })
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
    let mut server = at_the_sample();
    server.press(TRADE);
    server.press(b"e");
    for (key, sections) in [
        (b"1", json!(["market_history"])),
        (b"2", json!(["order_depth"])),
        (b"3", json!(["my_listings"])),
        (b"4", json!(["my_orders", "my_sales"])),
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
    let mut server = at_the_sample();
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
        let mut server = at_the_sample();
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
        let mut server = at_the_sample();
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
    for (number, asks) in [(b"1", 1), (b"2", 1), (b"3", 0)] {
        let mut server = at_the_sample();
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
    let mut server = at_the_sample();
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
    for _ in 0..8 {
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
    let mut server = at_the_sample();
    let metals = good(&mut server, "market_history", "metals");
    metals["periods"] = json!([{ "ask_minor": 1 }, { "ask_minor": 2 }]);
    let mut caps = server.app.caps();
    caps.utf8 = false;
    server.app.set_caps(caps);
    desk(&mut server, b"1");
    shows(&mut server, &[".@"]);
    hides(&mut server, &["▁", "█"]);
}

/// The desk is not wider than its frame, so what does not fit there is cut off.
#[test]
fn the_title_names_every_tab() {
    let mut server = at_the_sample();
    desk(&mut server, b"1");
    let tabs = ExchangeTab::ALL.iter().enumerate();
    let named: Vec<String> = tabs
        .map(|(i, tab)| format!("{}:{} ", i + 1, tab.label()))
        .collect();
    shows(&mut server, &[named.concat().as_str()]);
}

/// The rows of the Works tab and its quest key open the prices on their own good.
#[test]
fn the_desk_opens_on_a_good() {
    let mut server = at_the_sample();
    server.press(b"\x14\t");
    server.press(b"jjj\r");
    server.pass(ANSWERED);
    shows(&mut server, &["1:Prices", "> metal concentrate"]);
    server.press(b"\x1b");
    server.press(b"m");
    server.pass(ANSWERED);
    shows(
        &mut server,
        &["You hold 1 of the 32 listings a seller may."],
    );
    server.press(b"\x1b\x1b[Z");
    server.press(b"jjjjjjjjjj\r");
    server.pass(ANSWERED);
    shows(&mut server, &["Credit Line", "Arrears & Debts"]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn the_order_book_shows_each_side_what_is_sold_whole_and_what_the_seller_gets() {
    let mut server = at_the_sample();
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
    let mut server = at_the_sample();
    finance(&mut server)["my_listings"]["rows"][0]["port_name"] = json!("Ceres Freeport");
    server.app.set_clock(|| 1_502_195 - 7_200);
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
        &["Press Enter again to withdraw (+market/withdraw 88)"],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+market/withdraw 88"]);
    let answer = "Listing #88 is withdrawn.";
    server.deliver(&OutputEvent::Sys(RichText::plain(answer)));
    shows(&mut server, &[answer]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!(["my_listings"])]);
}

#[test]
fn a_listing_with_a_shut_gate_says_why_and_whose_it_is() {
    let mut server = at_the_sample();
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
    let mut server = at_the_sample();
    server.app.set_clock(|| 296_159 - 60);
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

/// Unit OE: the goods of a sale can be asked for again, while the server says so.
#[test]
fn the_goods_of_a_sale_are_asked_for_again() {
    let mut server = at_the_sample();
    finance(&mut server)["my_orders"] = json!({ "rows": [], "total": 0, "truncated": false });
    desk(&mut server, b"4");
    shows(
        &mut server,
        &[
            "Sales that wait for their goods",
            "#7       1 × metal concentrate",
            "Ask again for the hand-over of sale #7. It pays nothing",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    server.press(b"\r");
    assert_eq!(server.commands, ["+market/accept 7"]);

    server.commands.clear();
    let row = &mut finance(&mut server)["my_sales"]["rows"][0];
    row["can_ask_again"] = json!(false);
    row["ask_again_blocked_text"] = json!("Those goods are already in.");
    server.change(&["port.finance/my_sales"]);
    server.pass(ANSWERED);
    shows(&mut server, &["Those goods are already in."]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

/// The time that an offer has left passes with no hint, so the desk asks once when it is over. Until the
/// answer is there, and when it is lost, nothing is taken up at a price that has run out.
#[test]
fn an_order_that_runs_out_on_the_screen_is_asked_for_once_and_not_taken_up() {
    let mut server = at_the_sample();
    server.app.set_clock(|| 296_158);
    desk(&mut server, b"4");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0], "a second is left");
    shows(&mut server, &["open, ends in 1s", "Accept for 450.00cr"]);

    server.app.set_clock(|| 296_159);
    server.silent = true;
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!(["my_orders", "my_sales"])]);
    let over = "Accept for 450.00cr: This price has run out. Ask for a new one.";
    shows(&mut server, &["run out", over]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);

    // A server whose clock is behind still sends it as open: that is no reason to ask for ever.
    server.silent = false;
    server.press(b"r");
    server.pass(ANSWERED);
    server.asked.clear();
    for _ in 0..20 {
        server.pass(ANSWERED);
    }
    assert_eq!(asked(&mut server), [Value::Null; 0]);
}

#[test]
fn a_listing_that_runs_out_on_the_screen_is_closed_and_asked_for_once() {
    let mut server = at_the_sample();
    server.app.set_clock(|| 1_502_194);
    desk(&mut server, b"3");
    shows(&mut server, &["ends in 1s"]);
    server.app.set_clock(|| 1_502_195);
    shows(&mut server, &["closed"]);
    for _ in 0..20 {
        server.pass(ANSWERED);
    }
    assert_eq!(asked(&mut server), [json!(["my_listings"])]);
    // It has no end when it does not run out by the clock of the wall.
    finance(&mut server)["my_listings"]["rows"][0]["expires_utc"] = Value::Null;
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["ends none"]);
}

/// Each tab asks for the rows of its own that ran out, whatever ran out on the tab before.
#[test]
fn a_change_of_tab_asks_for_what_ran_out_there() {
    let mut server = at_the_sample();
    server.app.set_clock(|| 1_502_195);
    desk(&mut server, b"3");
    server.press(b"4");
    for _ in 0..20 {
        server.pass(ANSWERED);
    }
    // The first is for the tab. By the server's clock the order is open still, so it is asked for once more.
    assert_eq!(
        asked(&mut server),
        [
            json!(["my_orders", "my_sales"]),
            json!(["my_orders", "my_sales"])
        ]
    );
}

/// The drawer stays open behind the desk, and no hint names its board.
#[test]
fn an_act_in_the_desk_asks_for_the_board_behind_it_too() {
    let mut server = at_the_sample();
    desk(&mut server, b"3");
    let board = |server: &mut RecordedServer| {
        let trade = server.asked.drain(..).filter(|r| r.feed == "port.trade");
        let sections: Vec<Value> = trade.map(|r| r.params["sections"].clone()).collect();
        sections
    };
    // The board behind it has a second page.
    server.pass(ANSWERED);
    board(&mut server);
    server.press(b"\r");
    server.pass(ANSWERED);
    assert_eq!(board(&mut server), [Value::Null; 0], "it is only armed");
    server.press(b"\r");
    let trade = server.frames.get_mut("port.trade").unwrap();
    trade["listings"] = json!([]);
    trade["next_after"] = Value::Null;
    server.pass(ANSWERED);
    let shown = json!(["listings", "ship", "open_quotes"]);
    assert_eq!(board(&mut server), [shown]);
    server.press(b"\x1b");
    shows(&mut server, &["No asks loaded"]);
}

/// The column of the state has no room for a long name.
#[test]
fn an_open_listing_says_for_whom_it_is_in_full() {
    let mut server = at_the_sample();
    let row = &mut finance(&mut server)["my_listings"]["rows"][0];
    row["organization_name"] = json!("Ceres Pilots' Mutual Cooperative");
    desk(&mut server, b"3");
    shows(
        &mut server,
        &["Listed for: Ceres Pilots' Mutual Cooperative"],
    );
}

/// No house at Deimos or Titan trades metals.
#[test]
fn a_good_that_no_house_here_trades_is_said_to_be_missing() {
    let open = |keys: &[u8]| {
        let mut server = at_the_sample();
        let rows = finance(&mut server)["market_history"]["rows"].as_array_mut();
        rows.unwrap().retain(|row| row["good"] != "metals");
        server.press(b"\x14\t");
        server.press(b"jjj\r");
        server.press(keys);
        server.pass(ANSWERED);
        server
    };
    let missing = "No house here has a price for metals.";
    // A key while the list is on its way changes nothing.
    for keys in [b"".as_slice(), b"\r", b"j"] {
        let mut server = open(keys);
        shows(&mut server, &[missing, "Select an action and press Enter"]);
        hides(&mut server, &["> ", "On the board now"]);
        server.press(b"\r");
        shows(&mut server, &[missing]);
    }
    for (key, row) in [(b"j", "> 30 mm AP"), (b"k", "> water ice")] {
        let mut server = open(b"");
        server.press(key);
        hides(&mut server, &[missing]);
        shows(&mut server, &[row, "On the board now"]);
    }
}

/// Q-53-7: nobody pays what they were not told.
#[test]
fn an_order_without_its_total_is_not_taken_up() {
    let mut server = at_the_sample();
    let row = &mut finance(&mut server)["my_orders"]["rows"][0];
    row.as_object_mut().unwrap().remove("total_text");
    desk(&mut server, b"4");
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["The server did not say how much it is."]);
}

#[test]
fn the_debts_stand_under_the_credit_line_and_are_paid_from_their_gate() {
    let mut server = at_the_sample();
    let frame = finance(&mut server);
    frame["obligations"]["rows"][0]["can_pay"] = json!(true);
    let sum = |name: &str| frame["credit"][name].as_str().unwrap().to_owned();
    let (free, held, all) = (sum("available_text"), sum("held_text"), sum("posted_text"));
    let account = frame["credit"]["id"].clone();
    let pay = format!("+debts/pay {}", frame["obligations"]["rows"][0]["id"]);
    desk(&mut server, b"5");
    shows(
        &mut server,
        &[
            &format!("Captain (#{account}): {free} to spend, {held} held, {all} in all — active"),
            "to Stickney Yards",
        ],
    );
    hides(&mut server, &["Tickets"]);
    server.press(b"\r");
    shows(
        &mut server,
        &[&format!("Press Enter again to pay 5.00cr ({pay})")],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [pay]);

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
        let mut server = at_the_sample();
        desk(&mut server, number);
        let rows = frame[list]["rows"].as_array().unwrap();
        assert!(!rows.is_empty(), "{list}");
        for _ in rows {
            hides(&mut server, &["unknown"]);
            server.press(b"j");
        }
    }
}

/// The prices of the last port stay on the screen until those of this one come, under their own port.
#[test]
fn the_prices_of_another_port_stand_under_its_name() {
    for (number, what) in [(b"1", "House prices by IC week"), (b"2", "Public depth")] {
        let mut server = at_the_sample();
        desk(&mut server, number);
        server.deliver(&room("#1"));
        let at_stickney = format!("{what} at Stickney Yards");
        shows(&mut server, &[&at_stickney]);
        server.press(b"\x1b");
        server.deliver(&room("#2"));
        let frame = finance(&mut server);
        for (key, name) in [("port", "ceres"), ("venue", "ceres")] {
            frame[key] = json!(name);
        }
        frame["port_name"] = json!("Ceres Freeport");
        server.press(b"e");
        server.press(number);
        shows(&mut server, &[&at_stickney]);
        server.pass(ANSWERED);
        shows(&mut server, &[&format!("{what} at Ceres Freeport")]);
        hides(&mut server, &[&at_stickney]);
    }
}

/// No hint tells that a charge which repeats was taken or missed once more, so the desk asks once, a
/// minute after it fell due. This one falls due at 378,803 by the IC clock, and was read at 292,589 by
/// both clocks: 3,592 real seconds later.
#[test]
fn a_charge_that_falls_due_on_the_screen_is_asked_for_once() {
    let debt = [json!(["credit", "obligations"])];
    let mut server = at_the_sample();
    let frame = finance(&mut server);
    frame["now_utc"] = json!(292_589);
    frame["now_ic"] = json!(292_589);
    frame["obligations"]["rows"][0]["due"]["at"] = json!(378_803);
    desk(&mut server, b"5");
    server.app.set_clock(|| 292_589 + 3_592 + 59);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0]);

    // The server has taken it by then, and says when it falls due next.
    let frame = finance(&mut server);
    frame["now_utc"] = json!(292_589 + 3_592 + 60);
    frame["now_ic"] = json!(378_803 + 24 * 60);
    let due = &mut frame["obligations"]["rows"][0]["due"];
    due["at"] = json!(378_803 + 86_400);
    server.app.set_clock(|| 292_589 + 3_592 + 60);
    for _ in 0..20 {
        server.pass(ANSWERED);
    }
    assert_eq!(asked(&mut server), debt);

    // One by the clock of the wall.
    let due = &mut finance(&mut server)["obligations"]["rows"][0]["due"];
    *due = json!({ "clock": "utc", "at": 296_300 });
    server.press(b"r");
    server.pass(ANSWERED);
    asked(&mut server);
    server.app.set_clock(|| 296_360);
    for _ in 0..20 {
        server.pass(ANSWERED);
    }
    assert_eq!(asked(&mut server), debt);
}

/// The answer is newer than a charge that fell due before it.
#[test]
fn a_charge_from_before_the_answer_is_not_asked_for_again() {
    let mut server = at_the_sample();
    let due = &mut finance(&mut server)["obligations"]["rows"][0]["due"];
    *due = json!({ "clock": "utc", "at": 292_000 });
    desk(&mut server, b"5");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0]);
}

#[test]
fn a_charge_falls_due_by_the_rate_that_the_server_says() {
    let mut server = at_the_sample();
    let frame = finance(&mut server);
    frame["now_utc"] = json!(292_589);
    frame["now_ic"] = json!(292_589);
    frame["ic_rate"] = json!(48);
    frame["obligations"]["rows"][0]["due"]["at"] = json!(292_589 + 100 * 48);
    desk(&mut server, b"5");
    server.app.set_clock(|| 292_589 + 159);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0]);
    server.app.set_clock(|| 292_589 + 160);
    server.pass(ANSWERED * 3);
    assert_eq!(asked(&mut server), [json!(["credit", "obligations"])]);
}
