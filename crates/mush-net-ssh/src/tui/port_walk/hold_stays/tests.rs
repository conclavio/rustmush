#![cfg(test)]

use super::super::super::port_feeds::PortSections;
use super::super::super::recorded_server::sample;
use super::*;

const NEED: &str = "60 t of metal concentrate, bought here once your ship is here.";

/// A row of the hold, with a bid of 100 for it when there is a `listing`.
fn lot(good: &str, unit: &str, category: &str, listing: i64) -> Value {
    let mut row = sample("port_trade.json")["ship"]["stowage"]["items"][0].clone();
    row["good"] = good.into();
    row["label"] = format!("{good}, crated").into();
    row["unit"] = unit.into();
    row["category"] = category.into();
    row["qty"] = 10.into();
    row["movable_qty"] = 10.into();
    let bid =
        json!({ "listing": listing, "qty": 90, "unit_price_minor": 100, "price_text": "1.00cr" });
    row["bid_here"] = if listing > 0 { bid } else { Value::Null };
    row
}

fn listing(id: i64, side: &str, good: &str, party: Option<&str>) -> Value {
    let mut row = json!({
        "id": id, "side": side, "good": good, "good_label": good, "available_qty": 200, "funded": true,
        "unit_price_minor": 100, "shop": "metals",
    });
    if let Some(party) = party {
        row["party"] = party.into();
    }
    row
}

fn frame(lots: Vec<Value>, listings: Vec<Value>) -> Value {
    let mut frame = sample("port_trade.json");
    frame["ship"]["stowage"]["items"] = lots.into();
    frame["listings"] = listings.into();
    frame["next_after"] = Value::Null;
    frame
}

/// Ashore at Ceres.
fn at_ceres(frame: &Value) -> PortWalkState {
    let mut st = PortWalkState::new();
    let _ = st.observe_port_trade(frame, Instant::now());
    st
}

/// The hold is not here: at Stickney, on her way, or there is none.
fn without_the_ship(frame: &Value, how: &str) -> Value {
    let mut frame = frame.clone();
    let ship = &mut frame["ship"];
    match how {
        "none" => *ship = Value::Null,
        "away" => {
            ship["berth_state"] = "under_way".into();
            ship["port_name"] = Value::Null;
        }
        _ => ship["port_name"] = "Stickney Yards".into(),
    }
    frame
}

/// The run of the seventh step, whose load is bought at Ceres.
fn run() -> QuestTradeNeed {
    QuestTradeNeed {
        quest_title: "Metals Down the Corridor".into(),
        commodity_slug: "metals".into(),
        target_quantity: 60,
        wants_buy: true,
        wants_sell: true,
        room_entry: "room.p07_receiving".into(),
        buy_port: "ceres".into(),
        into_hold: true,
        left_to_buy: Some(60),
        ..Default::default()
    }
}

fn wants(rows: &[(&str, Option<&str>)]) -> Vec<CargoWant> {
    let want = |(good, port): &(&str, Option<&str>)| CargoWant {
        good: (*good).to_owned(),
        sold_at: port.map(str::to_owned),
    };
    rows.iter().map(want).collect()
}

fn drawn(st: &PortWalkState) -> String {
    let backend = ratatui::backend::TestBackend::new(120, 40);
    let mut term = ratatui::Terminal::new(backend).expect("terminal");
    term.draw(|f| st.draw_modal_overlay(f, f.area(), true))
        .expect("draw");
    let buf = term.backend().buffer();
    let row = |y| -> String { (0..buf.area.width).map(|x| buf[(x, y)].symbol()).collect() };
    (0..buf.area.height).map(|y| row(y) + "\n").collect()
}

fn press(st: &mut PortWalkState, key: char) -> WalkKeyOutcome {
    st.let_go();
    st.handle_key(Key::Char(key), false, false, &[], Instant::now())
}

/// All of the drawer's log on one line.
fn log(st: &PortWalkState) -> String {
    let lines: Vec<_> = st.drawer_log.iter().map(|line| line.trim()).collect();
    lines.join(" ")
}

/// What `v` sells, and what it leaves. The twin of `TacSimHoldStays.Of` in Unity.
#[test]
fn the_sale_of_the_hold_leaves_aboard_what_sells_by_its_own_row() {
    let hold = frame(
        vec![
            lot("metals", "t", "metals", 1),
            lot("ice_ore", "t", "ore", 2),
            lot("metal_ore", "t", "ore", 3),
            lot("volatiles", "t", "volatiles", 4),
            lot("tacsim.part.plant.light_mk1", "each", "part", 5),
            lot("star_window", "t", "ore", 6),
            lot("tacsim.hull_kit.tv_tender", "each", "kit", 7),
            lot("ammo_ap_30", "round", "munitions", 8),
            lot("ammo_ball_762", "box", "munitions", 9),
            lot("missile_at", "canister", "munitions", 10),
            lot("carbon_ore", "t", "ore", 0),
        ],
        vec![],
    );
    let mut st = at_ceres(&hold);
    // One quest sells metals at Stickney and ice here, and the works need the ore for another.
    let quests = [
        ("metals", Some("stickney")),
        ("ice_ore", Some("ceres")),
        ("metal_ore", None),
    ];
    st.observe_quest_cargo(wants(&quests), Vec::new());
    st.open_trade_subtab(2, &[], &mut Vec::new());
    assert!(press(&mut st, 'v').commands.is_empty());
    let said = log(&st);
    for words in [
        "[SELL] 10 t of ice_ore, crated for 10.00 cr",
        "[SELL] 10 t of volatiles, crated for 10.00 cr",
        "[SELL] Stays aboard: metals, metal_ore (for the quest); tacsim.part.plant.light_mk1 (sold one at a time); \
         star_window (a find is sold by itself); tacsim.hull_kit.tv_tender (a kit is sold by itself); ammo_ap_30, \
         ammo_ball_762, missile_at (munitions are sold by themselves).",
        "[Confirm] It will sell the 2 lots that sell here for 20.00 cr, 8 stay aboard. Press the key again",
    ] {
        assert!(said.contains(words), "{words}\n{said}");
    }
    assert!(!st.hold_sale.is_on());
    // Another quest takes the ice by the second press, so it is a first press again.
    let more = [quests.as_slice(), &[("ice_ore", Some("luna"))]].concat();
    st.observe_quest_cargo(wants(&more), Vec::new());
    let _ = press(&mut st, 'v');
    assert!(!st.hold_sale.is_on());
    assert!(log(&st).contains("sell the 1 lot that sells here for 10.00 cr, 9 stay aboard"));
    let _ = press(&mut st, 'v');
    assert!(st.hold_sale.is_on());

    // Each still sells by its own row.
    let mut st = at_ceres(&hold);
    st.observe_quest_cargo(wants(&quests), Vec::new());
    st.open_trade_subtab(2, &[], &mut Vec::new());
    for (row, sends) in [
        (0, "+market/sell 1=all"),
        (4, "+market/sell 5=1"),
        (5, "+market/sell 6=all"),
        (7, "+market/sell 8=all"),
    ] {
        st.cursor_row = row;
        assert_eq!(press(&mut st, 's').commands, [sends]);
    }
}

#[test]
fn a_hold_with_only_such_lots_says_that_each_has_its_own_row() {
    let hold = frame(
        vec![
            lot("metals", "t", "metals", 1),
            lot("ammo_ap_30", "round", "munitions", 0),
        ],
        vec![],
    );
    let mut st = at_ceres(&hold);
    st.observe_quest_cargo(wants(&[("metals", Some("stickney"))]), Vec::new());
    st.open_trade_subtab(2, &[], &mut Vec::new());
    assert!(press(&mut st, 'v').commands.is_empty());
    assert_eq!(
        log(&st),
        "[SELL] What sells here is sold on its own row: metals (for the quest)."
    );
}

/// 20 t were bought into the locker and 40 t into the hold, and then the 20 t were loaded: all 60 t are aboard, and the
/// server has counted 40.
#[test]
fn a_run_buys_on_while_the_server_misses_some_of_its_load() {
    let board = |aboard: i64| {
        let mut metals = lot("metals", "t", "metals", 0);
        metals["qty"] = aboard.into();
        metals["movable_qty"] = aboard.into();
        frame(
            vec![metals],
            vec![listing(20, "ask", "metals", Some("house"))],
        )
    };
    let quest = |need: QuestTradeNeed, aboard: i64| {
        let mut st = at_ceres(&board(aboard));
        st.observe_quest_trade_needs(vec![need]);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        st
    };
    let some = || QuestTradeNeed {
        left_to_buy: Some(20),
        ..run()
    };
    for aboard in [40, 60, 75] {
        let st = quest(some(), aboard);
        let need = st.effective_quest_trade_need().expect("a need");
        assert!(need.wants_buy, "{aboard}");
        let has = st.quest_stowage_readiness().expect("a hold");
        assert_eq!((has.current_qty, has.ready), (40, false), "{aboard}");
        assert!(!st.is_quest_loaded(), "{aboard}");
        assert_eq!(st.quest_purchase().expect("a purchase").qty, 20);
        assert_eq!(st.purchase_unrecorded(), None, "the step says why");
        assert!(st.needs_origin_port_procurement(), "{aboard}");
        assert_eq!(st.quest_trade_ready_to_sail_dest(), None, "{aboard}");
        let shown = drawn(&st);
        assert!(shown.contains("[Q] #20"), "{shown}");
        assert!(
            shown.contains("40/60") && !shown.contains("[READY]"),
            "{shown}"
        );
    }
    // None of what was aboard before the quest counts, and less than what was bought can lie in the hold.
    let none = quest(run(), 60);
    let has = none.quest_stowage_readiness().expect("a hold");
    assert_eq!(
        (has.current_qty, none.quest_purchase().unwrap().qty),
        (0, 60)
    );
    let has = quest(some(), 15).quest_stowage_readiness();
    assert_eq!(has.expect("a hold").current_qty, 15);
    // A purchase of its own counts what went into the locker, and not what was aboard before.
    let own = QuestTradeNeed {
        wants_sell: false,
        into_hold: false,
        ..some()
    };
    for aboard in [0, 60] {
        let st = quest(own.clone(), aboard);
        assert_eq!(st.quest_purchase().expect("a purchase").qty, 20);
    }
    // An older server counts nothing, so the hold does.
    let older = QuestTradeNeed {
        left_to_buy: None,
        into_hold: false,
        ..run()
    };
    let st = quest(older, 60);
    assert!(!st.effective_quest_trade_need().expect("a need").wants_buy);
    assert_eq!(st.quest_purchase(), None);
}

/// What a quest sells here goes with the rest, but a sale to a person does not count for it.
#[test]
fn goods_of_a_quest_are_not_sold_with_the_rest_to_a_person() {
    for (party, stays) in [
        (None, false),
        (Some("house"), false),
        (Some("organization"), false),
        (Some("person"), true),
    ] {
        let mut metals = lot("metals", "t", "metals", 1);
        if let Some(party) = party {
            metals["bid_here"]["party"] = party.into();
        }
        let mut st = at_ceres(&frame(vec![metals], vec![]));
        assert_eq!(st.lots_that_stay().len(), 0, "no quest wants it");
        st.observe_quest_cargo(wants(&[("metals", Some("ceres"))]), Vec::new());
        let why = "for the quest, but the buyer here is a person, and that does not count";
        let said: Vec<_> = st.lots_that_stay().iter().map(|(_, why)| *why).collect();
        assert_eq!(said, if stays { vec![why] } else { vec![] }, "{party:?}");
        assert_eq!(st.sells_here().is_none(), stays, "{party:?}");
        // Its own key sells it, and the line above the hold says so before.
        st.open_trade_subtab(2, &[], &mut Vec::new());
        let note = "The buyer here is a person, and that does not count for the";
        assert_eq!(drawn(&st).contains(note), stays, "{party:?}");
        assert_eq!(press(&mut st, 's').commands, ["+market/sell 1=all"]);
    }
}

/// A row of a person is on the board, and no quest marks it, picks it or counts it.
#[test]
fn a_row_of_a_person_is_none_for_a_quest() {
    let asks = |party| {
        frame(
            vec![],
            vec![
                listing(20, "ask", "metals", party),
                listing(10, "ask", "volatiles", None),
            ],
        )
    };
    for party in [None, Some("house"), Some("organization"), Some("person")] {
        let mut st = at_ceres(&asks(party));
        st.observe_quest_trade_needs(vec![run()]);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        let counts = party != Some("person");
        let shown = drawn(&st);
        assert_eq!(shown.contains("[Q] #20"), counts, "{party:?}\n{shown}");
        assert!(shown.contains("#20"), "the row stays\n{shown}");
        assert_eq!(st.quest_shop().is_some(), counts, "{party:?}");
        let price = st.quest_purchase().expect("a purchase").price_minor;
        assert_eq!(price, counts.then_some(100), "{party:?}");
        // Among several rows the quest's key goes to the one that counts.
        let mut both = asks(party);
        let rows = both["listings"].as_array_mut().expect("rows");
        rows.push(listing(5, "ask", "metals", Some("house")));
        let mut st = at_ceres(&both);
        st.observe_quest_trade_needs(vec![run()]);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        let _ = press(&mut st, 'g');
        let picked = if counts { 20 } else { 5 };
        assert_eq!(st.picked_listing(), Some(picked), "{party:?}");
        // By hand it can still be bought.
        st.cursor_row = st.asks.iter().position(|ask| ask.listing_id == 20).unwrap();
        st.custom_trade_qty = Some(1);
        assert!(press(&mut st, 'b').commands.is_empty());
        assert_eq!(press(&mut st, 'b').commands, ["+market/quote 20=1"]);
    }
}

#[test]
fn a_bid_of_a_person_is_none_for_a_quest() {
    let sale = QuestTradeNeed {
        wants_buy: false,
        into_hold: false,
        buy_port: String::new(),
        room_entry: "room.c07_exchange".into(),
        ..run()
    };
    for (party, counts) in [(None, true), (Some("house"), true), (Some("person"), false)] {
        let board = frame(
            vec![lot("metals", "t", "metals", 0)],
            vec![
                listing(20, "bid", "volatiles", None),
                listing(10, "bid", "metals", party),
            ],
        );
        let mut st = at_ceres(&board);
        st.observe_quest_trade_needs(vec![sale.clone()]);
        assert_eq!(st.quest_shop().is_some(), counts, "{party:?}");
        st.open_trade_subtab(1, &[], &mut Vec::new());
        let shown = drawn(&st);
        assert_eq!(shown.contains("[Q] #10"), counts, "{party:?}\n{shown}");
        assert!(shown.contains("#10"), "{shown}");
        // The board opens on the bid of the quest.
        let mut st = at_ceres(&board);
        st.observe_quest_trade_needs(vec![sale.clone()]);
        st.drawer = Some(PortDrawerKind::Trade);
        st.show_board();
        let on_it = st.picked_listing() == Some(10) && st.cursor_row == 0 && st.trade_subtab == 1;
        assert!(on_it || !counts, "{party:?}");
        // `g` goes to it, or to nothing.
        st.cursor_row = 1;
        let _ = press(&mut st, 'g');
        assert_eq!(st.cursor_row, usize::from(!counts), "{party:?}");
    }
}

#[test]
fn a_run_waits_for_its_ship_and_offers_no_purchase_without_her() {
    let board = frame(vec![], vec![listing(20, "ask", "metals", Some("house"))]);
    let quest = |frame: &Value| {
        let mut st = at_ceres(frame);
        st.observe_quest_trade_needs(vec![run()]);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        st
    };
    let st = quest(&board);
    assert!(drawn(&st).contains("[Q] #20"));
    assert_eq!(st.quest_in_the_way(), None);
    for how in ["none", "away", "at another port"] {
        let mut st = quest(&without_the_ship(&board, how));
        assert_eq!(st.quest_in_the_way().as_deref(), Some(NEED), "{how}");
        assert_eq!(st.quest_purchase(), None, "{how}");
        assert_eq!(st.quest_shows().len(), 1, "it asks where she is");
        assert_eq!(st.quest_shop(), None, "{how}");
        assert!(!st.needs_origin_port_procurement(), "{how}");
        let shown = drawn(&st);
        assert!(!shown.contains("[Q] #20"), "{how}\n{shown}");
        assert!(
            shown.contains("bought here once your ship is"),
            "{how}\n{shown}"
        );
        st.custom_trade_qty = Some(3);
        let _ = press(&mut st, 'g');
        assert_eq!(st.active_trade_qty_setting(), 3, "{how}");
        assert_eq!(log(&st), format!("[QUEST] {NEED}"), "{how}");
    }

    // A purchase that is a step of its own counts into a locker too.
    let mut st = quest(&without_the_ship(&board, "away"));
    st.observe_quest_trade_needs(vec![QuestTradeNeed {
        wants_sell: false,
        into_hold: false,
        ..run()
    }]);
    assert_eq!(st.quest_in_the_way(), None);
    assert!(drawn(&st).contains("[Q] #20"));

    // While nobody has said where she is, the trade stands here.
    let mut silent = board.clone();
    silent.as_object_mut().expect("a frame").remove("ship");
    let st = quest(&silent);
    assert_eq!(st.ship_wait_words(), None);
    assert!(drawn(&st).contains("[Q] #20"));
}

/// The server takes nothing into a hold that is cleared to leave, for a purchase that is a step of its own neither.
#[test]
fn a_ship_that_is_cleared_to_leave_takes_no_goods_of_a_quest() {
    let board = frame(vec![], vec![listing(20, "ask", "metals", Some("house"))]);
    let mut cleared = board.clone();
    cleared["ship"]["voyage"] = json!({ "status": "departing", "destination": "Stickney Yards" });
    let purchase = QuestTradeNeed {
        wants_sell: false,
        into_hold: false,
        ..run()
    };
    // She has all of it, so there is nothing more to say.
    let bought = QuestTradeNeed {
        left_to_buy: Some(0),
        ..purchase.clone()
    };
    // The server counts the sales now, and names no purchase.
    let sells = QuestTradeNeed {
        into_hold: false,
        buy_port: String::new(),
        ..run()
    };
    let words =
        "60 t of metal concentrate, bought here, but your ship is cleared to leave.".to_owned();
    for (need, waits) in [
        (run(), true),
        (purchase, true),
        (bought, false),
        (sells, false),
    ] {
        for (board, waits) in [(&board, false), (&cleared, waits)] {
            let mut st = at_ceres(board);
            st.observe_quest_trade_needs(vec![need.clone()]);
            st.open_trade_subtab(0, &[], &mut Vec::new());
            assert_eq!(
                st.ship_wait_words(),
                waits.then(|| words.clone()),
                "{need:?}"
            );
            assert_eq!(drawn(&st).contains("[Q] #20"), !waits, "{need:?}");
            let telemetry = st.quest_stowage_telemetry().expect("a hold");
            assert!(!waits || telemetry.why_nothing_is_bought(&need).is_some());
        }
    }
}

/// The refit asks for an empty hold. A bid of a person is marked for no quest, and can be taken by hand.
#[test]
fn a_bid_of_a_person_is_not_marked_for_the_refit() {
    for (party, marks) in [(None, true), (Some("house"), true), (Some("person"), false)] {
        let board = frame(
            vec![lot("metals", "t", "metals", 10)],
            vec![listing(10, "bid", "metals", party)],
        );
        let mut st = at_ceres(&board);
        st.observe_quest_coop_action(Some(super::super::super::quests::QuestSuggestedAction {
            label: "Refit".into(),
            command: "+coop/refit prospector".into(),
        }));
        assert_eq!(st.is_refit_clear_bid(&st.bids[0]), marks, "{party:?}");
    }
}

#[test]
fn a_run_is_bought_where_it_begins() {
    let mut luna = frame(vec![], vec![listing(20, "ask", "metals", Some("house"))]);
    luna["venue"] = "luna".into();
    luna["port_name"] = "Aitken Basin".into();
    luna["ship"]["port_name"] = "Aitken Basin".into();
    let mut st = at_ceres(&luna);
    st.observe_quest_trade_needs(vec![run()]);
    st.open_trade_subtab(0, &[], &mut Vec::new());
    assert!(!drawn(&st).contains("[Q] #20"));
    let _ = press(&mut st, 'g');
    assert_eq!(
        log(&st),
        "[QUEST] 60 t of metal concentrate, bought at Ceres Freeport."
    );
}

/// The player may buy the goods of a run into a locker, and hears before the second press that it does not count.
#[test]
fn a_purchase_into_a_locker_says_that_the_run_does_not_count_it() {
    let mut board = frame(
        vec![],
        vec![
            listing(20, "ask", "metals", Some("house")),
            listing(10, "ask", "volatiles", Some("house")),
        ],
    );
    board["locker"]["open"] = true.into();
    let run = OpenRun {
        good: "metals".into(),
        quest_title: "Metals Down the Corridor".into(),
    };
    let warning = "[BUY] Your ship is not here. The goods go into your locker here and do not count for \
                   \"Metals Down the Corridor\", which wants them bought into the hold of your ship.";
    for (how, row, warns) in [
        ("away", 0, true),
        ("none", 0, true),
        ("away", 1, false),
        ("here", 0, false),
    ] {
        let shown = match how {
            "here" => board.clone(),
            how => without_the_ship(&board, how),
        };
        let mut st = at_ceres(&shown);
        st.observe_quest_cargo(Vec::new(), vec![run.clone()]);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        st.cursor_row = row;
        st.custom_trade_qty = Some(2);
        assert!(press(&mut st, 'b').commands.is_empty());
        let said = log(&st);
        assert_eq!(said.contains(warning), warns, "{how} {row}\n{said}");
        assert_eq!(press(&mut st, 'b').commands.len(), 1, "{how} {row}");
        assert_eq!(log(&st).matches("do not count").count(), usize::from(warns));
    }
    // Where no locker of the player's is open, there is nothing to buy without the ship.
    let mut closed = board.clone();
    closed["locker"]["open"] = false.into();
    let mut unread = board.clone();
    unread["locker"] = Value::Null;
    for (locker, how, buys) in [
        (&closed, "away", false),
        (&closed, "none", false),
        (&closed, "here", true),
        (&unread, "away", true),
    ] {
        let shown = match how {
            "here" => locker.clone(),
            how => without_the_ship(locker, how),
        };
        let mut st = at_ceres(&shown);
        st.observe_quest_cargo(Vec::new(), vec![run.clone()]);
        st.open_trade_subtab(0, &[], &mut Vec::new());
        st.custom_trade_qty = Some(2);
        let asks = st
            .drawer_shows()
            .contains(&PortSections::new(PORT_TRADE_FEED, &["locker"]));
        assert_eq!(
            asks,
            how != "here",
            "the board reads the locker without the ship"
        );
        let _ = press(&mut st, 'b');
        let sent = press(&mut st, 'b').commands.len();
        let said = log(&st);
        assert_eq!(sent, usize::from(buys), "{how}\n{said}");
        assert_eq!(said.contains("[BUY] No locker"), !buys, "{how}\n{said}");
        assert!(!said.contains("go into your locker"), "{how}\n{said}");
    }
    // The ship left after the first press, so the second one is a first press again.
    let mut st = at_ceres(&board);
    st.observe_quest_cargo(Vec::new(), vec![run]);
    st.open_trade_subtab(0, &[], &mut Vec::new());
    st.custom_trade_qty = Some(2);
    let _ = press(&mut st, 'b');
    let _ = st.observe_port_trade(&without_the_ship(&board, "away"), Instant::now());
    assert!(press(&mut st, 'b').commands.is_empty());
    assert!(log(&st).contains(warning));
}

/// The hold is full, and what another quest wants of it is not what the player is told to sell.
#[test]
fn nobody_is_told_to_sell_the_goods_of_another_quest_to_make_room() {
    let mut full = frame(
        vec![
            lot("metal_ore", "t", "ore", 1),
            lot("ice_ore", "t", "ore", 2),
        ],
        vec![listing(20, "ask", "metals", Some("house"))],
    );
    let hold = &mut full["ship"]["stowage"];
    hold["cargo_kg"] = 99_000.into();
    hold["items"][0]["total_mass_kg"] = 60_000.into();
    let mut st = at_ceres(&full);
    st.observe_quest_trade_needs(vec![run()]);
    let words = |st: &PortWalkState| st.quest_in_the_way().expect("it is full");
    assert!(
        words(&st).contains("of metal_ore here first"),
        "{}",
        words(&st)
    );
    st.observe_quest_cargo(wants(&[("metal_ore", Some("stickney"))]), Vec::new());
    assert!(
        words(&st).contains("of ice_ore here first"),
        "{}",
        words(&st)
    );
}
