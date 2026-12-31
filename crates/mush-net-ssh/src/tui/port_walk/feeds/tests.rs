//! The port drawer and the walk view against the recorded server (doc 53 unit CL.31).

#![cfg(test)]

use super::super::super::recorded_server::{ANSWERED, RecordedServer};
use super::*;

const CTRL_T: &[u8] = b"\x14";
const SHIFT_TAB: &[u8] = b"\x1b[Z";

/// The drawer on its Trade tab, with every answer there and nothing noted yet. It opens on Jobs, where
/// a player begins.
fn trade_tab(server: &mut RecordedServer) {
    server.press(CTRL_T);
    server.press(SHIFT_TAB);
    server.pass(ANSWERED);
    // The board has a second page.
    server.pass(ANSWERED);
    server.commands.clear();
    server.asked.clear();
}

/// The parameters of every request since the last call, all of them of `port.trade`.
fn asked(server: &mut RecordedServer) -> Vec<Value> {
    let requests = server.asked.drain(..);
    requests
        .map(|request| {
            assert_eq!(request.feed, PORT_TRADE_FEED);
            request.params
        })
        .collect()
}

fn frame(server: &mut RecordedServer) -> &mut Value {
    server.frames.get_mut(PORT_TRADE_FEED).unwrap()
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

// ---- asking ----

/// The done test of CL.31 for the drawer: no tab sends a command when it opens, and each asks only for
/// what it shows.
#[test]
fn a_tab_sends_no_command_and_asks_only_for_what_it_shows() {
    let of = |sections: Value| vec![json!({ "sections": sections })];
    let mut server = RecordedServer::new();
    server.press(CTRL_T);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), of(json!(["ship"])), "Jobs");
    server.press(SHIFT_TAB);
    server.pass(ANSWERED);
    let board = of(json!(["listings", "open_quotes"]));
    assert_eq!(asked(&mut server), board, "Trade, with the ship there");
    server.press(b"i");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), of(json!(["locker"])));
    server.press(b"a");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), of(json!(["market_bulletins"])));
    server.press(b"\t\t\t\t\t");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), of(json!(["simulator"])), "Sim");
    for _ in 0..20 {
        server.pass(ANSWERED);
    }
    assert_eq!(asked(&mut server), [Value::Null; 0], "no timer asks");
    server.press(CTRL_T);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [Value::Null; 0], "it is closed");
    assert_eq!(server.commands, [""; 0]);
}

/// The done test of the first half: goods that come in a later tick fill the gauge with no press.
#[test]
fn goods_that_come_later_fill_the_gauge_with_no_press() {
    let mut server = RecordedServer::new();
    server.change(&[]);
    trade_tab(&mut server);
    shows(&mut server, &["Wallet: 25000.00cr", "0.0/100.0 t"]);
    let trade = frame(&mut server);
    trade["ship"]["stowage"]["cargo_kg"] = json!(12_000);
    trade["balance_text"] = json!("24000.00cr");
    server.change(&["port.trade/ship", "port.trade/balance", "port.trade/locker"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!({ "sections": ["ship"] })]);
    shows(&mut server, &["Wallet: 24000.00cr", "12.0/100.0 t"]);
    assert_eq!(server.commands, [""; 0]);
}

/// The balance has a number of its own and is no section: it comes with whatever is asked for.
#[test]
fn a_change_of_the_balance_alone_asks_again() {
    let mut server = RecordedServer::new();
    server.numbers_in_header = true;
    server.change(&[]);
    trade_tab(&mut server);
    frame(&mut server)["balance_text"] = json!("1.00cr");
    server.change(&["port.trade/balance"]);
    server.pass(ANSWERED);
    shows(&mut server, &["Wallet: 1.00cr"]);
}

/// The client takes the price up when it comes. The player may have left the tab by then.
#[test]
fn a_price_is_taken_up_when_it_comes_also_behind_another_tab() {
    for leave in [b"".as_slice(), b"\t", CTRL_T] {
        let mut server = RecordedServer::new();
        trade_tab(&mut server);
        server.press(b"bb");
        assert_eq!(server.commands, ["+market/quote 72=5"]);
        server.press(leave);
        frame(&mut server)["open_quotes"] = json!([{
            "quote_id": 9, "listing_id": 72, "quantity": 5, "unit_price_minor": 80_000,
            "total_minor": 400_000
        }]);
        server.pass(ANSWERED);
        server.pass(ANSWERED);
        assert_eq!(server.commands[1..], ["+market/accept 9"], "{leave:?}");
    }
}

#[test]
fn the_next_page_goes_under_the_first_and_a_refresh_begins_anew() {
    let mut server = RecordedServer::new();
    let mut row = frame(&mut server)["listings"][0].clone();
    row["id"] = json!(3);
    row["good_label"] = json!("tungsten");
    server.behind.push(row);
    server.press(CTRL_T);
    server.press(SHIFT_TAB);
    server.pass(ANSWERED);
    // The next page is on its way, and the rows stay where they are.
    shows(&mut server, &["strategic ore", "/10+]"]);
    hides(&mut server, &["(loading...)"]);
    server.pass(ANSWERED);
    server.asked.clear();
    server.press(b"kjjjjjjjjjj");
    shows(&mut server, &["tungsten", "[11/11]"]);
    hides(&mut server, &[">:more"]);

    server.behind.clear();
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["tungsten"]);
    server.pass(ANSWERED);
    let every = json!({ "sections": ["listings", "ship", "open_quotes"] });
    let next = json!({ "sections": ["listings"], "after": 9 });
    assert_eq!(asked(&mut server), [every, next]);
    hides(&mut server, &["tungsten"]);
    shows(&mut server, &["/10]"]);
}

/// The board is that of the port where one stands.
#[test]
fn another_room_asks_again_for_what_is_on_the_screen() {
    let mut server = RecordedServer::new();
    let room = |id: &str| {
        mush_proto::OutputEvent::Room(RoomView {
            id: id.into(),
            name: "Exchange Hall".to_owned(),
            zone: None,
            desc: "The trading floor.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::new(),
        })
    };
    server.deliver(&room("#1"));
    server.press(CTRL_T);
    server.pass(ANSWERED);
    shows(&mut server, &["strategic ore"]);
    asked(&mut server);
    let trade = frame(&mut server);
    trade["venue"] = json!("stickney");
    trade["listings"] = json!([]);
    trade["next_after"] = Value::Null;
    server.deliver(&room("#2"));
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server).len(), 1);
    hides(&mut server, &["strategic ore"]);
    shows(&mut server, &["No asks loaded"]);
}

/// The quarry names the port that pays the most for the ore in the hold.
#[test]
fn the_quarry_asks_for_the_hold_and_the_bulletins() {
    let mut server = RecordedServer::new();
    server.press(b"\x1bq");
    server.pass(ANSWERED);
    let hold = json!({ "sections": ["ship", "market_bulletins"] });
    assert_eq!(asked(&mut server), [hold]);
}

// ---- where the drawer opens ----

/// A room of this port with somebody in it.
fn hall(port: &str, key: &str) -> mush_proto::OutputEvent {
    let somebody = mush_proto::ObjRef::new("#12", "Rosalind Qureshi-Mbeki");
    let ambient = [
        (
            "atlas",
            json!({ "pack": format!("neighborhood.{port}"), "entry": key }),
        ),
        ("occupants", json!({ "npcs": ["#12"] })),
    ];
    mush_proto::OutputEvent::Room(RoomView {
        id: "#1".into(),
        name: "Hall".to_owned(),
        zone: None,
        desc: "A hall.".into(),
        contents: vec![somebody],
        exits: Vec::new(),
        ambient: ambient.map(|(key, value)| (key.into(), value)).into(),
    })
}

/// The board is asked for only when it is shown, so where the drawer opens cannot depend on it.
#[test]
fn in_a_market_the_drawer_opens_on_the_market_also_with_somebody_there() {
    let (trade, talk) = (PortDrawerKind::Trade, PortDrawerKind::Npc);
    for (port, key, tab) in [
        ("ceres_freeport", "room.c07_exchange", trade),
        ("ceres_freeport", "room.c08_chandlery", trade),
        ("stickney_yards", "room.p09_commissary", trade),
        ("isidis_concession", "room.i03_market", trade),
        ("aitken_highport", "room.l10_cold_trap", talk),
    ] {
        let mut server = RecordedServer::new();
        server.deliver(&hall(port, key));
        server.press(CTRL_T);
        assert_eq!(server.app.port_walk.drawer, Some(tab), "{key}");
    }
    // The header of any answer says that there is a market at the port.
    let mut walk = PortWalkState::new();
    if let mush_proto::OutputEvent::Room(room) = hall("aitken_highport", "room.l10_cold_trap") {
        walk.observe_room(&room, None);
    }
    walk.observe_port_trade(&json!({ "venue": "luna" }), Instant::now());
    walk.toggle_contextual_drawer(&[], &mut Vec::new());
    assert_eq!(walk.drawer, Some(PortDrawerKind::Trade));
}

/// In the exchange hall of a port whose board has two bids, the second one for metals.
fn seller() -> RecordedServer {
    let mut server = RecordedServer::new();
    server.deliver(&hall("ceres_freeport", "room.c07_exchange"));
    let trade = frame(&mut server);
    let mut bid = trade["listings"][0].clone();
    for (key, value) in [
        ("side", json!("bid")),
        ("good", json!("volatiles")),
        ("good_label", json!("volatiles")),
        ("id", json!(500)),
    ] {
        bid[key] = value;
    }
    let mut metals = bid.clone();
    metals["id"] = json!(501);
    metals["good"] = json!("metals");
    metals["good_label"] = json!("metal concentrate");
    let rows = trade["listings"].as_array_mut().unwrap();
    rows.extend([bid, metals]);
    server
}

fn sells_metals(server: &mut RecordedServer) {
    let need = QuestTradeNeed {
        commodity_slug: "metals".into(),
        target_quantity: 5,
        wants_sell: true,
        ..QuestTradeNeed::default()
    };
    server.app.port_walk.observe_quest_trade_needs(vec![need]);
}

#[test]
fn a_quest_that_wants_a_sale_gets_the_bid_for_it_when_the_board_comes() {
    // The tab was left on the board, or on the hold.
    for left_on in [0, 2] {
        let mut server = seller();
        server.app.port_walk.trade_subtab = left_on;
        sells_metals(&mut server);
        server.press(CTRL_T);
        sells_metals(&mut server);
        server.pass(ANSWERED);
        let walk = &server.app.port_walk;
        assert_eq!(walk.trade_subtab, 1, "left on {left_on}");
        assert_eq!(walk.bids[walk.cursor_row].listing_id, 501);
        // Once: the next answer leaves the player where they are.
        server.press(b"h");
        sells_metals(&mut server);
        server.press(b"r");
        server.pass(ANSWERED);
        assert_eq!(server.app.port_walk.trade_subtab, 0);
    }
}

#[test]
fn the_bid_for_a_quest_is_found_on_a_later_page_until_the_player_presses_a_key() {
    for pressed in [false, true] {
        let mut server = seller();
        let trade = frame(&mut server);
        let mut metals = trade["listings"].as_array_mut().unwrap().pop().unwrap();
        metals["id"] = json!(8);
        server.behind.push(metals);
        sells_metals(&mut server);
        server.press(CTRL_T);
        sells_metals(&mut server);
        server.pass(ANSWERED);
        let picked = |server: &RecordedServer| {
            let walk = &server.app.port_walk;
            assert_eq!(walk.trade_subtab, 1);
            walk.bids[walk.cursor_row].listing_id
        };
        assert_eq!(picked(&server), 18, "the quest's bid has yet to come");
        if pressed {
            server.press(b"k");
        }
        sells_metals(&mut server);
        server.pass(ANSWERED);
        assert_eq!(picked(&server), if pressed { 18 } else { 8 });
    }
}

#[test]
fn a_player_who_has_pressed_a_key_stays_where_they_are_when_the_board_comes() {
    let mut server = seller();
    sells_metals(&mut server);
    server.press(CTRL_T);
    server.press(b"j");
    sells_metals(&mut server);
    server.pass(ANSWERED);
    assert_eq!(server.app.port_walk.trade_subtab, 0);
}

// ---- what is not known ----

#[test]
fn a_lost_answer_is_no_empty_board() {
    let mut server = RecordedServer::new();
    server.silent = true;
    trade_tab(&mut server);
    shows(&mut server, &["(loading...)", "Wallet: --"]);
    hides(&mut server, &["No asks loaded", "0.00"]);
    server.pass(Duration::from_secs(11));
    let lost = "No answer from the game. Press r to ask again.";
    shows(&mut server, &[lost]);
    hides(&mut server, &["No asks loaded"]);
    server.press(b"i");
    hides(&mut server, &["No matching", "cannot be read"]);
    server.press(b"a");
    hides(&mut server, &["No profitable"]);
    server.silent = false;
    server.press(b"b");
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["strategic ore"]);
    hides(&mut server, &[lost]);
}

/// The locker is asked for when its pane opens. Until it is there it is neither closed nor unreadable.
#[test]
fn a_locker_on_its_way_is_not_said_to_be_unreadable() {
    let mut server = RecordedServer::new();
    trade_tab(&mut server);
    server.press(b"il");
    shows(&mut server, &["Locker --", "(loading...)"]);
    hides(&mut server, &["cannot be read", "empty or closed"]);
    server.pass(ANSWERED);
    shows(&mut server, &["Locker Closed"]);
    frame(&mut server)["locker"] = Value::Null;
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["cannot be read"]);
}

/// A number that did not come is no zero, and nothing is bought at a price that nobody named.
#[test]
fn a_number_that_is_missing_reads_as_unknown() {
    let mut server = RecordedServer::new();
    let trade = frame(&mut server);
    for key in ["unit_price_minor", "available_qty"] {
        let row = trade["listings"][0].as_object_mut().unwrap();
        row.remove(key);
    }
    for key in ["balance_minor", "balance_text"] {
        trade.as_object_mut().unwrap().remove(key);
    }
    let hold = trade["ship"]["stowage"].as_object_mut().unwrap();
    hold.remove("cargo_kg");
    trade_tab(&mut server);
    let screen = server.screen();
    let line = |word: &str| screen.lines().find(|line| line.contains(word)).unwrap();
    assert!(
        line("strategic ore").contains("--         -- fit:--"),
        "{screen}"
    );
    assert!(line("Hold Mass").contains(" --"), "{screen}");
    assert!(line("Wallet").contains("Wallet: --"), "{screen}");
    assert!(!screen.contains("Short"), "{screen}");
    server.press(b"b");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["did not say the price or the stock of #72"]);
}

/// The next character of a connection reads nothing of the last one.
#[test]
fn another_character_sees_no_wallet_and_no_hold_of_the_last_one() {
    let mut server = RecordedServer::new();
    server.log_in("#7", "Ann");
    trade_tab(&mut server);
    shows(&mut server, &["25000.00cr", "0.0/100.0 t"]);
    server.silent = true;
    server.log_in("#8", "Ben");
    shows(&mut server, &["Wallet: --", "(loading...)"]);
    hides(&mut server, &["25000.00cr", "100.0 t", "strategic ore"]);
}

// ---- the rows that open a list ----

/// No row of the drawer sends a command.
#[test]
fn a_row_with_a_list_opens_it_and_sends_nothing() {
    let mut server = RecordedServer::new();
    server.press(CTRL_T);
    server.press(b"jjjjjjjjj\r");
    server.pass(ANSWERED);
    shows(&mut server, &["Pane: Port Locker -> Hold"]);
    assert_eq!(server.commands, [""; 0]);
}
