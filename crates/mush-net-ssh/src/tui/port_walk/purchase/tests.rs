//! A pilot with a full hold of ore, on a charter, whose quest asks for sixty tonnes of metals (plan PT7).

#![cfg(test)]

use serde_json::{Value, json};

use super::super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

const STAYS: &str = "Cargo on a Co-op charter is sold from the ship, so the Co-op gets its share. It cannot go into a locker.";
const IN_THE_WAY: &str =
    "No room: 25 t more to buy, 14 t free. Sell 51 t of metal ore here first (70.00cr/t).";

fn need(sells: bool, room_entry: &str) -> QuestTradeNeed {
    QuestTradeNeed {
        quest_title: "Metals Down the Corridor".into(),
        checkpoint_title: String::new(),
        commodity_slug: "metals".into(),
        target_quantity: 60,
        wants_buy: true,
        wants_sell: sells,
        buy_step_missing: false,
        room_entry: room_entry.into(),
        room_name: String::new(),
        ..Default::default()
    }
}

/// The real frame, with the hold of the plan: 35 t of metals and 51 t of ore.
fn frame() -> Value {
    let mut frame = sample("port_trade.json");
    let hold = &mut frame["ship"]["stowage"];
    let row = |good: &str, label: &str, qty: i64, bid: Value| {
        let mut row = hold["items"][0].clone();
        row["good"] = good.into();
        row["label"] = label.into();
        row["qty"] = qty.into();
        row["movable_qty"] = qty.into();
        row["total_mass_kg"] = (qty * 1_000).into();
        row["bid_here"] = bid;
        row
    };
    let bid = json!({ "listing": 1, "qty": 240, "unit_price_minor": 7_000, "net_unit_minor": 7_000, "price_text": "70.00cr" });
    let items = json!([
        row("metals", "metal concentrate", 35, Value::Null),
        row("metal_ore", "metal ore, run-of-mine", 51, bid),
    ]);
    hold["items"] = items;
    hold["cargo_kg"] = 86_000.into();
    hold["cargo_l"] = 34_400.into();
    hold["stays_aboard"] = STAYS.into();
    frame
}

fn at_ceres(frame: &Value) -> PortWalkState {
    let mut st = PortWalkState::new();
    let _ = st.observe_port_trade(frame, Instant::now());
    st.observe_quest_trade_needs(vec![need(false, "room.c07_exchange")]);
    st
}

fn press(st: &mut PortWalkState, key: char) -> WalkKeyOutcome {
    st.handle_key(Key::Char(key), false, false, &[], Instant::now())
}

fn drawn(st: &PortWalkState) -> String {
    let backend = ratatui::backend::TestBackend::new(120, 34);
    let mut term = ratatui::Terminal::new(backend).expect("terminal");
    term.draw(|f| st.draw_modal_overlay(f, f.area(), true))
        .expect("draw");
    let buf = term.backend().buffer();
    let row = |y| -> String { (0..buf.area.width).map(|x| buf[(x, y)].symbol()).collect() };
    (0..buf.area.height).map(|y| row(y) + "\n").collect()
}

/// A page of listings: the ids that are a multiple of ten are bids for the ore, and the rest sell carbon ore.
fn page(after: Option<i64>, ids: impl IntoIterator<Item = i64>, next: Option<i64>) -> Value {
    let mut page =
        json!({ "params": { "sections": ["listings"] }, "venue": "ceres", "next_after": next });
    if let Some(after) = after {
        page["params"]["after"] = after.into();
    }
    let row = |id: i64| {
        let (side, good) = if id % 10 == 0 {
            ("bid", "metal_ore")
        } else {
            ("ask", "carbon_ore")
        };
        json!({ "id": id, "side": side, "good": good, "good_label": good, "available_qty": 9, "funded": true, "unit_price_minor": 100 })
    };
    page["listings"] = ids.into_iter().map(row).collect();
    page
}

fn ids(st: &PortWalkState) -> Vec<i64> {
    let asks = st.asks.iter().map(|ask| ask.listing_id);
    let mut ids: Vec<_> = asks
        .chain(st.bids.iter().map(|bid| bid.listing_id))
        .collect();
    ids.sort_by_key(|id| std::cmp::Reverse(*id));
    ids
}

#[test]
fn the_open_board_reads_page_after_page_and_keeps_the_old_rows_until_then() {
    let now = Instant::now();
    let mut st = at_ceres(&frame());
    let _ = st.observe_port_trade(&page(None, 180..=199, Some(180)), now);
    assert_eq!(st.trade_page, None, "nobody looks at the board");
    st.open_trade_subtab(0, &[], &mut Vec::new());
    let mut see = |frame: Value| {
        let _ = st.observe_port_trade(&frame, now);
        (ids(&st), st.trade_page)
    };
    assert_eq!(see(page(None, 180..=199, Some(180))).1, Some(180));
    assert_eq!(see(page(Some(180), 160..=179, Some(160))).1, Some(160));
    let (whole, next) = see(page(Some(160), 150..=159, None));
    assert_eq!((whole.len(), next), (50, None));

    // A new first page: what is behind it is read again, one page after another, and 170 is sold.
    let (ids, next) = see(page(None, 181..=200, Some(181)));
    assert_eq!((ids.len(), next), (51, Some(181)));
    let (ids, next) = see(page(
        Some(181),
        (161..=180).filter(|id| *id != 170),
        Some(161),
    ));
    assert_eq!((ids.len(), next), (50, Some(161)));
    assert!(!ids.contains(&170) && ids.contains(&150));
}

#[test]
fn the_board_reads_a_hundred_by_itself_and_says_that_there_are_more() {
    let now = Instant::now();
    let mut st = at_ceres(&frame());
    let _ = st.observe_port_trade(&page(None, [], None), now);
    st.open_trade_subtab(0, &[], &mut Vec::new());
    let _ = st.observe_port_trade(&page(None, 901..=999, Some(901)), now);
    assert_eq!(st.trade_page, Some(901));
    assert!(drawn(&st).contains("/90+]"), "{}", drawn(&st));
    assert!(!drawn(&st).contains(">:more"), "it reads on");
    let _ = st.observe_port_trade(&page(Some(901), 881..=900, Some(881)), now);
    assert_eq!(st.trade_page, None);
    assert!(drawn(&st).contains(">:more"));
    let _ = press(&mut st, '>');
    assert_eq!(st.trade_page, Some(881));
    // No row stays old behind the hundred.
    let _ = st.observe_port_trade(&page(None, 900..=999, Some(900)), now);
    assert_eq!(ids(&st).len(), BOARD_READS);
}

#[test]
fn bids_for_what_is_aboard_stand_first_and_the_cursor_stays_on_its_listing() {
    let now = Instant::now();
    let mut st = at_ceres(&frame());
    st.open_trade_subtab(1, &[], &mut Vec::new());
    let mut first = page(None, [40, 30, 20], Some(20));
    for (row, good) in [(0, "volatiles"), (1, "propellant"), (2, "metal_ore")] {
        first["listings"][row]["good"] = good.into();
    }
    let _ = st.observe_port_trade(&first, now);
    assert_eq!(st.bids[0].listing_id, 20);
    st.cursor_row = 1;
    assert_eq!(st.bids[1].listing_id, 40);
    let _ = st.observe_port_trade(&page(Some(20), [10], None), now);
    let order: Vec<_> = st.bids.iter().map(|bid| bid.listing_id).collect();
    assert_eq!(order, [20, 10, 40, 30]);
    assert_eq!(st.cursor_row, 2, "still on 40");
}

#[test]
fn a_purchase_that_cannot_work_is_not_sent_and_says_why() {
    let mut st = at_ceres(&frame());
    st.open_trade_subtab(0, &[], &mut Vec::new());
    assert_eq!(st.asks[0].good_id, "metals", "the quest's row");
    // The quest's key sets what fits.
    let _ = press(&mut st, 'g');
    assert_eq!(st.active_trade_qty_setting(), 14);
    assert!(drawn(&st).contains(IN_THE_WAY), "{}", drawn(&st));
    st.custom_trade_qty = Some(15);
    assert!(drawn(&st).contains("Room for 14 t"), "{}", drawn(&st));
    let _ = press(&mut st, 'b');
    assert!(press(&mut st, 'b').commands.is_empty());
    assert_eq!(
        st.drawer_log.back().map(String::as_str),
        Some("[BUY] Room for 14 t.")
    );

    // Fourteen fit, and the money pays for ten.
    let mut poor = frame();
    poor["balance_minor"] = 200_000.into();
    let _ = st.observe_port_trade(&poor, Instant::now());
    let _ = press(&mut st, 'g');
    assert_eq!(st.active_trade_qty_setting(), 10);
    st.custom_trade_qty = Some(14);
    let _ = press(&mut st, 'b');
    assert_eq!(
        st.drawer_log.back().map(String::as_str),
        Some("[BUY] Short 800 cr.")
    );

    // Fuel goes into the tank, however full the hold is.
    let fuel = st.asks.iter().find(|ask| ask.good_id == "propellant");
    let fuel = fuel.expect("the board sells fuel").clone();
    assert_eq!(st.max_fit_for_ask(&fuel), Some(50));
    assert_eq!(st.purchase_of(&fuel, 50).block(), None);
}

#[test]
fn a_board_that_was_left_on_the_bids_opens_on_the_asks_with_no_filter() {
    let mut st = at_ceres(&frame());
    let left_on_the_bids = |st: &mut PortWalkState| {
        st.open_trade_subtab(1, &[], &mut Vec::new());
        let _ = press(st, 'v');
        assert!(drawn(st).contains("Flt:In Hold"), "{}", drawn(st));
    };
    left_on_the_bids(&mut st);
    let _ = st.handle_key(Key::Esc, false, false, &[], Instant::now());
    assert_eq!(st.drawer, None);
    let _ = press(&mut st, 'm');
    assert_eq!(st.trade_subtab, 0);
    assert!(!drawn(&st).contains("Flt:"), "{}", drawn(&st));
    // The keys of the other tabs lead to the same board.
    for (from, key) in [
        (PortDrawerKind::Sailing, Key::Char('b')),
        (PortDrawerKind::Npc, Key::Tab),
        (PortDrawerKind::Jobs, Key::BackTab),
    ] {
        left_on_the_bids(&mut st);
        st.open_drawer(from, &[], &mut Vec::new());
        st.cursor_row = 2;
        let _ = st.handle_key(key, false, false, &[], Instant::now());
        assert_eq!(st.drawer, Some(PortDrawerKind::Trade));
        assert_eq!((st.trade_subtab, st.cursor_row), (0, 0), "{from:?}");
        assert!(!drawn(&st).contains("Flt:"), "{}", drawn(&st));
    }
    // Where only the sale at this port is left, they lead to its bid.
    let mut bids = page(None, [40, 30], None);
    bids["listings"][1]["good"] = "metals".into();
    let _ = st.observe_port_trade(&bids, Instant::now());
    let mut sale = need(true, "room.c07_exchange");
    sale.wants_buy = false;
    st.observe_quest_trade_needs(vec![sale]);
    for (from, key) in [
        (PortDrawerKind::Sailing, Key::Char('b')),
        (PortDrawerKind::Npc, Key::Tab),
    ] {
        st.open_drawer(from, &[], &mut Vec::new());
        let _ = st.handle_key(key, false, false, &[], Instant::now());
        assert_eq!(st.trade_subtab, 1, "{from:?}");
        assert_eq!(st.picked_listing(), Some(30), "{from:?}");
    }
    // The locker's row of the Works tab forgets the filter too.
    left_on_the_bids(&mut st);
    st.press_row(RowDoes::Locker, &mut WalkKeyOutcome::default());
    assert_eq!((st.trade_subtab, st.locker_pane_right), (2, true));
    let _ = press(&mut st, 'i');
    assert!(!drawn(&st).contains("Flt:"), "{}", drawn(&st));
}

/// Only metals are aboard.
fn holds_metals(metals: i64) -> Value {
    let mut frame = frame();
    let hold = &mut frame["ship"]["stowage"];
    hold["cargo_kg"] = (metals * 1_000).into();
    hold["cargo_l"] = (metals * 400).into();
    let items = hold["items"].as_array_mut().expect("items");
    items.truncate(1);
    items[0]["qty"] = metals.into();
    frame
}

#[test]
fn the_quests_key_sets_what_is_missing_and_never_the_whole_again() {
    let mut st = at_ceres(&holds_metals(35));
    st.open_trade_subtab(0, &[], &mut Vec::new());
    let _ = press(&mut st, 'g');
    assert_eq!(st.active_trade_qty_setting(), 25);
    let _ = st.observe_port_trade(&holds_metals(76), Instant::now());
    st.custom_trade_qty = Some(1);
    let _ = press(&mut st, 'g');
    assert_eq!(st.active_trade_qty_setting(), 1);

    // The same for the fuel and the stores of the voyage: with both short, the first ask of the two says how much.
    let sale = need(true, "room.p07_receiving");
    st.observe_quest_trade_needs(vec![sale]);
    st.hops = false;
    st.stowage.reaction_kg = 42_000;
    st.stowage.stores_days = 4;
    st.quest_dest_port = Some(QuestDestinationHint {
        port_id: "stickney".into(),
        port_label: "Stickney Yards".into(),
        quest_title: String::new(),
    });
    st.passages = Passages::needing(59, 12, 42_000, 4);
    let mut supplies = page(None, [42, 41], None);
    for (goods, missing) in [
        (["propellant", "provisions"], 18),
        (["provisions", "propellant"], 8),
    ] {
        for (row, good) in goods.iter().enumerate() {
            supplies["listings"][row]["good"] = (*good).into();
        }
        let _ = st.observe_port_trade(&supplies, Instant::now());
        let _ = press(&mut st, 'g');
        assert_eq!(st.asks[st.cursor_row].good_id, goods[0]);
        assert_eq!(st.active_trade_qty_setting(), missing, "{goods:?}");
    }
}

#[test]
fn the_board_opens_on_the_asks_where_the_quest_sells_at_another_port() {
    // The metals are aboard, and Ceres buys ore. The voyage still needs fuel, which stands among the asks.
    let mut st = at_ceres(&holds_metals(60));
    let board = page(None, [41, 40, 30], None);
    let stickney = QuestDestinationHint {
        port_id: "stickney".into(),
        port_label: "Stickney Yards".into(),
        quest_title: String::new(),
    };
    // The room of the step says where it sells, or else the port that the quest leads to.
    for (is_loaded, room, leads_to) in [
        (true, "room.p07_receiving", None),
        (false, "room.p07_receiving", None),
        (true, "", Some(stickney)),
    ] {
        st.observe_quest_trade_needs(vec![need(true, room)]);
        st.quest_dest_port = leads_to;
        for (from, key) in [
            (PortDrawerKind::Sailing, Key::Char('b')),
            (PortDrawerKind::Npc, Key::Tab),
            (PortDrawerKind::Jobs, Key::BackTab),
        ] {
            st.open_drawer(from, &[], &mut Vec::new());
            if !is_loaded {
                (st.asks, st.bids) = (Vec::new(), Vec::new());
            }
            let _ = st.handle_key(key, false, false, &[], Instant::now());
            let _ = st.observe_port_trade(&board, Instant::now());
            assert_eq!(st.bids.len(), 2);
            assert_eq!(
                st.picked_listing(),
                Some(41),
                "{from:?}, {is_loaded}, {room}"
            );
        }
    }
    st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
    assert_eq!(st.picked_listing(), Some(41));
}

#[test]
fn goods_aboard_are_not_settled_while_the_server_has_not_recorded_the_purchase() {
    let mut st = at_ceres(&holds_metals(76));
    st.quest_dest_port = Some(QuestDestinationHint {
        port_id: "stickney".into(),
        port_label: "Stickney Yards".into(),
        quest_title: String::new(),
    });
    // What the key `g` says, what stands above the haul, and which of the two lines are ready.
    let mut asked = |needs: Vec<QuestTradeNeed>| {
        st.observe_quest_trade_needs(needs);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        st.drawer_log.clear();
        let shown = drawn(&st);
        let banner = shown.split_once("[QUEST] ").expect("the quest").1;
        let banner = banner
            .split_once("[HAUL]")
            .map_or(banner, |(above, _)| above);
        let is_warned = banner.contains("before you accepted the quest");
        assert!(st.apply_quest_trade_jump());
        let log: Vec<_> = st.drawer_log.iter().map(|line| line.trim()).collect();
        let gauges = st.stowage_gauge_lines(true);
        let gauge = gauges
            .iter()
            .find(|line| line.to_string().contains("76/60"));
        let gauge = gauge.expect("the line of the quest");
        let is_green = gauge.spans[0].style.fg == Some(Color::Green);
        assert_eq!(is_green, gauge.to_string().starts_with("[READY]"));
        let ready = [shown.contains("76/60 [READY]"), is_green];
        (log.join(" "), is_warned, ready)
    };
    let mut trade = need(true, "room.p07_receiving");
    let said = asked(vec![need(false, "room.c07_exchange"), trade.clone()]);
    let unrecorded = format!("[QUEST] {NOT_RECORDED}");
    assert_eq!(said, (unrecorded, true, [false, false]));
    // The purchase is recorded, and only the delivery is left.
    let settled = "[QUEST] All that it asks for is aboard.".to_owned();
    assert_eq!(asked(vec![trade.clone()]), (settled, false, [true, true]));
    // A quest that has no step for the purchase never hears that it is recorded.
    trade.buy_step_missing = true;
    let unsure = format!("[QUEST] {BOUGHT_BEFORE}");
    assert_eq!(asked(vec![trade]), (unsure, true, [false, false]));
}

#[test]
fn the_ore_sells_from_the_hold_and_the_locker_is_out_of_the_way() {
    let mut st = at_ceres(&frame());
    st.open_trade_subtab(2, &[], &mut Vec::new());
    let text = drawn(&st);
    assert!(text.contains("Sells here: 70.00cr/t"), "{text}");
    assert!(
        text.contains("Cargo on a Co-op charter is sold from the ship"),
        "{text}"
    );
    assert!(!text.contains("+locker/open"), "{text}");
    // The metals have no bid here, so nothing is sent, and the server's words say why they stay.
    let _ = st.handle_key(Key::Enter, false, false, &[], Instant::now());
    let said = st.drawer_log.back().cloned().unwrap_or_default();
    assert_eq!(said, format!("[Locker] {STAYS}"));
    st.cursor_row = 1;
    assert_eq!(press(&mut st, 's').commands, ["+market/sell 1=all"]);
    let entered = st.handle_key(Key::Enter, false, false, &[], Instant::now());
    assert_eq!(entered.commands, ["+market/sell 1=all"]);

    // An older server says neither.
    let mut old = frame();
    let hold = old["ship"]["stowage"].as_object_mut().expect("the hold");
    hold.remove("stays_aboard");
    for item in hold["items"].as_array_mut().expect("items") {
        item.as_object_mut().expect("a row").remove("bid_here");
    }
    let mut st = at_ceres(&old);
    st.open_trade_subtab(2, &[], &mut Vec::new());
    let text = drawn(&st);
    assert!(
        text.contains("[Charter Locked]") && text.contains("Enter:move"),
        "{text}"
    );
    assert!(press(&mut st, 's').commands.is_empty());
    assert_eq!(st.trade_subtab, 1, "the key leads to the bids");
}

#[test]
fn the_quest_tells_what_is_in_the_way_only_where_it_buys() {
    let mut st = at_ceres(&frame());
    let words = PortWalkState::quest_in_the_way;
    assert_eq!(words(&st).as_deref(), Some(IN_THE_WAY));
    let sections = &["listings", "market_bulletins", "ship"];
    assert_eq!(
        st.quest_shows(),
        [PortSections::new(PORT_TRADE_FEED, sections)]
    );
    // The delivery alone is left, and a part of it is sold.
    let sold = |venue: &str, name: &str| {
        let mut frame = frame();
        frame["venue"] = venue.into();
        frame["port_name"] = name.into();
        frame["ship"]["port_name"] = name.into();
        frame["ship"]["stowage"]["items"][0]["qty"] = 20.into();
        frame["ship"]["stowage"]["cargo_kg"] = 99_000.into();
        frame
    };
    st.observe_quest_trade_needs(vec![need(true, "room.p07_receiving")]);
    let _ = st.observe_port_trade(&sold("ceres", "Ceres Freeport"), Instant::now());
    assert!(
        words(&st).is_some_and(|words| words.starts_with("No room: 40 t more to buy, 1 t free."))
    );
    let _ = st.observe_port_trade(&sold("stickney", "Stickney Yards"), Instant::now());
    assert_eq!(words(&st), None);
    assert_eq!(st.quest_shows().len(), 0);
}

#[test]
fn the_quest_never_says_to_sell_what_it_has_the_player_buy() {
    let mut full = frame();
    let items = &mut full["ship"]["stowage"]["items"];
    for (row, qty) in [(0, 45), (1, 41)] {
        items[row]["qty"] = qty.into();
        items[row]["total_mass_kg"] = (qty * 1_000).into();
    }
    items[0]["bid_here"] = items[1]["bid_here"].clone();
    let words =
        "No room: 15 t more to buy, 14 t free. Sell 41 t of metal ore here first (70.00cr/t).";
    assert_eq!(at_ceres(&full).quest_in_the_way().as_deref(), Some(words));
}

#[test]
fn the_money_is_short_also_when_the_ask_is_not_on_the_first_page() {
    let mut poor = frame();
    let rows = poor["listings"].as_array_mut().expect("listings");
    rows.retain(|row| row["good"] != "metals");
    poor["balance_minor"] = 200_000.into();
    let hold = &mut poor["ship"]["stowage"];
    hold["cargo_kg"] = 35_000.into();
    hold["items"].as_array_mut().expect("items").truncate(1);
    let words = |frame: &Value| at_ceres(frame).quest_in_the_way();
    assert_eq!(words(&poor).as_deref(), Some("Short 3,000 cr."));
    // Where the whole board has been read, only the board says what is for sale.
    poor["next_after"] = Value::Null;
    assert_eq!(words(&poor), None);
}

/// The tracker asks for the hold and the board by itself, and says what is in the way behind the next step.
#[test]
fn the_quest_rail_says_what_is_in_the_way() {
    let mut server = RecordedServer::new();
    server.frames.insert(PORT_TRADE_FEED.to_owned(), {
        let mut full = frame();
        full["params"] = server.frames[PORT_TRADE_FEED]["params"].clone();
        full
    });
    let step = json!({
        "id": "buy_metals", "title": "Buy 60 tonnes of metals", "instructions": "", "room_entry": "room.c07_exchange",
        "room_name": "Exchange Hall", "checked": false, "live_ready": false,
        "objective": { "kind": "market_purchase", "mode": "", "commodity": "metals", "quantity": 60 },
    });
    let quest = json!({
        "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "Metals Down the Corridor",
        "next_step": "Buy metals", "checkpoints": [step],
    });
    let atlas = json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c07_exchange" });
    server.deliver(&mush_proto::OutputEvent::Room(RoomView {
        id: "#1".into(),
        name: "Exchange Hall".to_owned(),
        zone: None,
        desc: "The trading floor.".into(),
        contents: Vec::new(),
        exits: Vec::new(),
        ambient: [("atlas".into(), atlas)].into(),
    }));
    server.deliver(&mush_proto::OutputEvent::Panel {
        feed: "tacsim.quests".into(),
        kind: mush_proto::PanelFrameKind::Keyframe,
        data: json!({ "schema": 1, "active": [quest], "available": [], "completed": [] }),
    });
    server.pass(ANSWERED);
    server.pass(ANSWERED);
    let screen = server.screen();
    let (next, blocked) = (
        screen.find("Next: Buy metals"),
        screen.find("No room: 25 t"),
    );
    assert!(next.is_some() && next < blocked, "{screen}");
    assert_eq!(
        server
            .asked
            .iter()
            .filter(|it| it.feed == PORT_TRADE_FEED)
            .count(),
        1
    );
}
