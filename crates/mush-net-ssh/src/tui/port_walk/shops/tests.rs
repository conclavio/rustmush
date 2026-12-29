//! The shops of the recorded port, Ceres, and those of every port in the reference data (plan PT12).

#![cfg(test)]

use super::super::super::recorded_server::sample;
use super::super::purchase::BOARD_READS;
use super::*;

const EXCHANGE: &str = "room.c07_exchange";
const CHANDLERY: &str = "room.c08_chandlery";
const DOCKMASTER: &str = "room.c14_dockmaster";

/// The people of the sample: Margit and Rosalind stand in the Exchange Hall.
const KEEPERS: [(&str, &str); 2] = [
    ("#327", "Margit Søndergaard-Achebe"),
    ("#326", "Rosalind Qureshi-Mbeki"),
];

fn row(id: i64, side: &str, good: &str, shop: Option<&str>) -> Value {
    json!({
        "id": id, "side": side, "good": good, "good_label": good, "vendor_name": "A house",
        "available_qty": 9, "funded": true, "unit_price_minor": 100, "shop": shop,
    })
}

/// The recorded frame with this board on it, which is its only page.
fn frame(rows: &[Value]) -> Value {
    let mut frame = sample("port_trade.json");
    frame["listings"] = rows.into();
    frame["next_after"] = Value::Null;
    frame
}

/// Two shops that sell and buy, one that only sells, and a good that no shop deals in.
fn board() -> Value {
    frame(&[
        row(9, "ask", "relic", None),
        row(8, "ask", "ammo_he_105", Some("arms")),
        row(7, "bid", "ice_ore", Some("ice")),
        row(6, "ask", "propellant", Some("ice")),
        row(5, "bid", "metal_ore", Some("metals")),
        row(4, "ask", "metals", Some("metals")),
        row(3, "ask", "provisions", Some("stores")),
    ])
}

fn enter(st: &mut PortWalkState, room: &str) {
    let people = if room == EXCHANGE { &KEEPERS[..] } else { &[] };
    let ids: Vec<_> = people.iter().map(|(id, _)| id).collect();
    let atlas = json!({ "pack": "neighborhood.ceres_freeport", "entry": room });
    st.observe_room(
        &RoomView {
            id: "#1".into(),
            name: "A room".to_owned(),
            zone: None,
            desc: String::new().into(),
            contents: people
                .iter()
                .map(|(id, name)| ObjRef::new(*id, *name))
                .collect(),
            exits: Vec::new(),
            ambient: [
                ("atlas".into(), atlas),
                ("occupants".into(), json!({ "npcs": ids })),
            ]
            .into(),
        },
        None,
    );
}

fn at(room: &str, frame: &Value) -> PortWalkState {
    let mut st = PortWalkState::new();
    enter(&mut st, room);
    let _ = st.observe_port_trade(frame, Instant::now());
    st
}

fn open(st: &mut PortWalkState) {
    st.open_drawer(PortDrawerKind::Trade, &[], &mut Vec::new());
}

fn press(st: &mut PortWalkState, key: Key) -> WalkKeyOutcome {
    st.handle_key(key, false, false, &[], Instant::now())
}

fn ids(st: &PortWalkState) -> (Vec<i64>, Vec<i64>) {
    let asks = st.shown_asks().iter().map(|ask| ask.listing_id).collect();
    let bids = st.shown_bids().iter().map(|bid| bid.listing_id).collect();
    (asks, bids)
}

fn need(good: &str, sells: bool, room: &str) -> QuestTradeNeed {
    QuestTradeNeed {
        quest_title: "A quest".into(),
        checkpoint_title: String::new(),
        commodity_slug: good.into(),
        target_quantity: 60,
        wants_buy: !sells,
        wants_sell: sells,
        buy_step_missing: false,
        room_entry: room.into(),
        room_name: String::new(),
    }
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

#[track_caller]
fn says(st: &PortWalkState, texts: &[&str]) {
    let shown = drawn(st);
    for text in texts {
        assert!(shown.contains(text), "{text:?} is not on\n{shown}");
    }
}

#[test]
fn a_shop_has_its_own_rows_and_the_whole_port_says_where_each_row_is() {
    let mut st = at(EXCHANGE, &board());
    open(&mut st);
    st.open_shop("ice".into());
    assert_eq!(ids(&st), (vec![6], vec![7]));
    says(
        &st,
        &[
            "ICE AND FUEL (ROSALIND QURESHI-MBEKI)  (o: whole port)",
            "[1/1]",
        ],
    );
    assert!(!drawn(&st).contains("provisions"));
    // Another shop of the key's: the one of the row under the cursor, which stays where it was.
    let _ = press(&mut st, Key::Char('o'));
    assert_eq!(ids(&st), (vec![9, 8, 6, 4, 3], vec![7, 5]));
    assert_eq!(st.picked_listing(), Some(6));
    says(
        &st,
        &[
            "WHOLE PORT  (o: Ice and fuel)",
            "[3/5]",
            "Arms and parts, Dockmaster's Office",
            "Ship's stores, Co-op Chandlery",
        ],
    );
    let _ = press(&mut st, Key::Char('o'));
    assert_eq!(st.shop.as_deref(), Some("ice"));
    // The arbitrage list is about the goods of every shop.
    let _ = press(&mut st, Key::Char('a'));
    assert_eq!((st.trade_subtab, &st.shop), (3, &None));
}

/// The rows of the other shops stay in the list behind those of this one, and no key may reach them.
#[test]
fn no_key_trades_a_row_that_the_open_shop_does_not_show() {
    let mut st = at(
        EXCHANGE,
        &frame(&[
            row(6, "ask", "propellant", Some("ice")),
            row(5, "bid", "metal_ore", Some("metals")),
        ]),
    );
    open(&mut st);
    st.open_shop("metals".into());
    assert_eq!(st.trade_subtab, 1, "it opens where it has rows");
    let _ = press(&mut st, Key::Left);
    says(&st, &["Metals and ore sells nothing here now."]);
    for _ in 0..2 {
        let _ = press(&mut st, Key::Down);
        assert!(press(&mut st, Key::Enter).commands.is_empty());
        assert_eq!(st.armed_drawer_action.waiting(), None);
    }
}

/// **The whole port stays short**: of the shop whose list stands apart it has the bids for what lies in the hold, and one
/// row for the others, which opens the shop. There every bid stands, those for the hold first.
#[test]
fn the_bids_of_a_list_apart_are_one_row_of_the_whole_port() {
    let mut frame = frame(&[
        row(9, "bid", "metal_ore", Some("metals")),
        row(8, "bid", "rust_cake_ore", Some("assay")),
        row(7, "bid", "star_iron_ore", Some("assay")),
        row(6, "bid", "smelling_salt_ore", Some("assay")),
        row(5, "bid", "ice_ore", Some("ice")),
    ]);
    let hold = |frame: &mut Value, good: &str| {
        frame["ship"]["stowage"]["items"][0]["good"] = good.into();
    };
    hold(&mut frame, "metals");
    let mut st = at(EXCHANGE, &frame);
    open(&mut st);
    let _ = press(&mut st, Key::Right);
    assert_eq!(ids(&st).1, [9, 5]);
    let line = "Minerals and finds: 3 bids at the Registry & Co-op Desk  (Enter: open)";
    says(&st, &["[1/2]", line]);
    // Neither key of the row sells anything.
    for key in [Key::Enter, Key::Char('o')] {
        for _ in 0..4 {
            let _ = press(&mut st, Key::Down);
        }
        says(&st, &[&format!("> {line}"), "(o: Minerals and finds)"]);
        assert!(press(&mut st, key).commands.is_empty());
        assert_eq!(st.shop.as_deref(), Some("assay"));
        assert_eq!(ids(&st).1, [8, 7, 6]);
        assert!(!drawn(&st).contains("3 bids at"));
        st.set_shop(None);
    }

    hold(&mut frame, "smelling_salt_ore");
    let _ = st.observe_port_trade(&frame, Instant::now());
    assert_eq!(ids(&st).1, [6, 9, 5]);
    says(
        &st,
        &[
            "/3]",
            "Minerals and finds: 2 more bids at the Registry & Co-op Desk",
        ],
    );
    st.set_shop(Some("assay".into()));
    assert_eq!(ids(&st).1, [6, 8, 7], "what is aboard stands first");

    // Without a ship there is no hold, and nothing of it stays on the board.
    st.set_shop(None);
    st.reset_stowage();
    assert_eq!(ids(&st).1, [9, 5]);
}

#[test]
fn a_general_opener_goes_by_the_quest_and_then_by_the_room() {
    let shop = |room: &str, needs: Vec<QuestTradeNeed>| {
        let mut st = at(room, &board());
        st.observe_quest_trade_needs(needs);
        open(&mut st);
        st.shop.clone().unwrap_or_default()
    };
    assert_eq!(
        shop(EXCHANGE, vec![]),
        "",
        "two shops have their own room here"
    );
    assert_eq!(shop(CHANDLERY, vec![]), "stores", "the ice shop only calls");
    assert_eq!(shop(DOCKMASTER, vec![]), "arms");
    assert_eq!(shop("room.c05_coop", vec![]), "");
    let buys = need("propellant", false, EXCHANGE);
    assert_eq!(shop(DOCKMASTER, vec![buys]), "ice");
    let sells = need("metal_ore", true, EXCHANGE);
    assert_eq!(shop(DOCKMASTER, vec![sells]), "metals");
    let is_not_here = need("torpedo", false, EXCHANGE);
    assert_eq!(shop(DOCKMASTER, vec![is_not_here]), "arms");
    // The quest sells at another port, so the bid of this one is not what it means.
    let elsewhere = need("metal_ore", true, "room.p07_receiving");
    assert_eq!(shop(DOCKMASTER, vec![elsewhere]), "arms");
}

/// The tab can open before the board is there, and the quest's good can stand on a later page.
#[test]
fn the_opener_waits_for_the_board_until_the_player_presses_a_key() {
    for presses in [false, true] {
        let mut st = PortWalkState::new();
        enter(&mut st, DOCKMASTER);
        st.observe_quest_trade_needs(vec![need("metals", false, EXCHANGE)]);
        open(&mut st);
        let mut first = board();
        let mut second = board();
        let rows = first["listings"].as_array_mut().expect("rows");
        second["listings"] = rows.split_off(3).into();
        first["next_after"] = 7.into();
        second["params"]["after"] = 7.into();
        let _ = st.observe_port_trade(&first, Instant::now());
        assert_eq!(st.shop.as_deref(), Some("arms"));
        if presses {
            let _ = press(&mut st, Key::Down);
        }
        let _ = st.observe_port_trade(&second, Instant::now());
        let shop = if presses { "arms" } else { "metals" };
        assert_eq!(st.shop.as_deref(), Some(shop));
    }
}

#[test]
fn a_quest_of_another_shop_is_named_and_its_key_goes_there() {
    let mut st = at(EXCHANGE, &board());
    st.observe_quest_trade_needs(vec![need("propellant", false, EXCHANGE)]);
    open(&mut st);
    assert!(!drawn(&st).contains("Your quest's"), "its own shop is open");
    st.open_shop("arms".into());
    says(
        &st,
        &["Your quest's propellant is at Ice and fuel, Exchange Hall. (g: go there)"],
    );
    let _ = press(&mut st, Key::Char('g'));
    assert_eq!(st.shop.as_deref(), Some("ice"));
    assert_eq!(st.picked_listing(), Some(6));
}

#[test]
fn each_shop_of_a_room_has_a_desk_and_its_keeper_opens_it() {
    let labels = |st: &PortWalkState| -> Vec<String> {
        let shops = st.interactables.iter();
        shops
            .filter(|it| matches!(it.action, InteractAction::OpenShop(_)))
            .map(|it| it.label.clone())
            .collect()
    };
    let mut st = at(EXCHANGE, &board());
    assert_eq!(labels(&st), ["Shop: Metals and ore", "Shop: Ice and fuel"]);
    let is_board = |it: &InteractableTarget| it.label == "Port Commodity Exchange Board";
    assert!(!st.interactables.iter().any(is_board));
    // The desk of the quest's good comes first.
    st.observe_quest_trade_needs(vec![need("ice_ore", true, EXCHANGE)]);
    st.refresh_npc_quest_labels();
    assert_eq!(
        labels(&st),
        ["[Q] Shop: Ice and fuel", "Shop: Metals and ore"]
    );
    let ice = InteractAction::OpenShop("ice".into());
    st.execute_interact_action(ice, &[], &mut WalkKeyOutcome::default());
    assert_eq!(st.shop.as_deref(), Some("ice"));
    assert_eq!(st.picked_listing(), Some(7), "the quest's bid");
    // The Dockmaster has the sailing desk and the shop.
    enter(&mut st, DOCKMASTER);
    assert_eq!(labels(&st), ["Shop: Arms and parts"]);
    assert_eq!(
        st.interactables[0].action,
        InteractAction::OpenDrawer(PortDrawerKind::Sailing)
    );

    for ((_, keeper), shop) in KEEPERS.iter().zip(["metals", "ice"]) {
        let mut st = at(EXCHANGE, &board());
        (*keeper).clone_into(&mut st.selected_npc_name);
        st.open_drawer(PortDrawerKind::Npc, &[], &mut Vec::new());
        says(&st, &["> Open shop: "]);
        let _ = press(&mut st, Key::Enter);
        assert_eq!(st.shop.as_deref(), Some(shop), "{keeper}");
        assert!(st.trade_row_count() > 0);
    }
}

#[test]
fn an_older_server_has_no_shops_and_the_board_is_that_of_the_port() {
    let mut old = board();
    old.as_object_mut().expect("a frame").remove("shops");
    for listing in old["listings"].as_array_mut().expect("rows") {
        listing.as_object_mut().expect("a row").remove("shop");
    }
    let mut st = at(EXCHANGE, &old);
    let is_board = |it: &InteractableTarget| it.label == "Port Commodity Exchange Board";
    assert!(st.interactables.iter().any(is_board));
    open(&mut st);
    assert_eq!(ids(&st), (vec![9, 8, 6, 4, 3], vec![7, 5]));
    assert!(!drawn(&st).contains("WHOLE PORT"));
    let _ = press(&mut st, Key::Char('o'));
    assert_eq!(st.shop, None);
}

/// Only the rows of the open shop count toward the reading limit, and until the last page the tab does not say that a
/// shop has nothing.
#[test]
fn the_rows_of_other_shops_do_not_end_the_reading() {
    let count = i64::try_from(BOARD_READS).expect("a small number");
    let mut first = frame(
        &(200..200 + count)
            .map(|id| row(id, "ask", "ammo_he_105", Some("arms")))
            .collect::<Vec<_>>(),
    );
    first["next_after"] = 200.into();
    let mut st = at(EXCHANGE, &first);
    open(&mut st);
    let _ = st.observe_port_trade(&first, Instant::now());
    assert_eq!(st.trade_page, None, "the whole port has its hundred");
    st.open_shop("stores".into());
    assert_eq!(st.trade_page, Some(200));
    says(&st, &["Reading the board..."]);
    let mut second = frame(&[row(3, "ask", "provisions", Some("stores"))]);
    second["params"]["after"] = 200.into();
    let _ = st.observe_port_trade(&second, Instant::now());
    assert_eq!(ids(&st), (vec![3], vec![]));
}

/// The shops and the goods of every port, as the reference data has them.
#[test]
fn every_shop_of_every_port_opens_on_a_row() {
    let reference: Value = serde_json::from_str(include_str!(
        "../../../../../../web/src/lib/tacsim/reference.json"
    ))
    .expect("the reference data");
    let mut opened = 0;
    for (venue, port) in reference["ports"].as_object().expect("ports") {
        let shops = port["shops"].as_array().expect("shops");
        let of = |good: &str| {
            let deals = |shop: &&Value| {
                let goods = shop["goods"].as_array().expect("goods");
                goods.iter().any(|it| it == good)
                    || (shop["parts"] == true && good.starts_with("tacsim.part."))
            };
            shops
                .iter()
                .find(deals)
                .and_then(|shop| shop["id"].as_str())
        };
        let asks = port["asks"].as_object().expect("asks").keys();
        let bids = port["bids"].as_array().expect("bids").iter();
        let goods = asks
            .map(|good| ("ask", good.as_str()))
            .chain(bids.map(|bid| ("bid", bid["good"].as_str().expect("a good"))));
        let rows: Vec<_> = (1..)
            .zip(goods)
            .map(|(id, (side, good))| row(id, side, good, of(good)))
            .collect();
        let mut frame = frame(&rows);
        frame["venue"] = venue.as_str().into();
        frame["shops"] = shops
            .iter()
            .map(|shop| json!({ "id": shop["id"], "name": shop["name"], "rooms": [] }))
            .collect();
        for shop in shops {
            let id = shop["id"].as_str().expect("an id");
            let mut st = at(EXCHANGE, &frame);
            open(&mut st);
            st.open_shop(id.to_owned());
            assert!(st.trade_row_count() > 0, "{venue} {id}");
            opened += 1;
        }
    }
    assert_eq!(opened, 19);
}

#[test]
fn one_key_sells_every_lot_that_a_funded_bid_takes() {
    let mut full = board();
    let plant = "tacsim.part.plant.light_mk1";
    let rows = full["listings"].as_array_mut().expect("rows");
    rows.push(row(12, "bid", plant, Some("arms")));
    let sample = full["ship"]["stowage"]["items"][0].clone();
    let lot = |good: &str, qty: i64, loose: i64, bid: Value| {
        let mut lot = sample.clone();
        lot["good"] = good.into();
        lot["label"] = good.into();
        lot["qty"] = qty.into();
        lot["movable_qty"] = loose.into();
        lot["bid_here"] = bid;
        lot
    };
    let bid = |listing: i64, qty: i64, price: i64| json!({ "listing": listing, "qty": qty, "unit_price_minor": price, "price_text": "x" });
    let items = json!([
        lot("metal_ore", 51, 45, bid(5, 40, 7_000)),
        lot("strategic_ore", 3, 3, Value::Null),
        lot(plant, 2, 0, bid(12, 1, 300_000)),
        lot("ice_ore", 50, 10, bid(7, 99, 3_500)),
        lot("carbon_ore", 8, 0, bid(4, 99, 3_500)),
    ]);
    full["ship"]["stowage"]["items"] = items;
    let mut st = at(DOCKMASTER, &full);
    open(&mut st);
    assert_eq!(st.shop.as_deref(), Some("arms"));
    // 40 at 70 cr, 2 at 3,000 cr and 10 at 35 cr, in whatever shop. The bid of the hold counts one part, and what is
    // sealed or held does not sell.
    let sale = "sell the 3 lots that sell here for up to 9150.00 cr";
    says(&st, &[&format!(" i, v: {sale} | e: prices")]);
    let _ = press(&mut st, Key::Char('i'));
    says(&st, &[&format!(" v: {sale} ")]);
    assert!(press(&mut st, Key::Char('v')).commands.is_empty());
    says(
        &st,
        &[
            "[SELL] 40 t of metal_ore for 2800.00 cr",
            "[SELL] 10 t of ice_ore for 350.00 cr",
            &format!("[Confirm] It will {sale}. Press the key again"),
        ],
    );
    // Another key cancels, and so does another price.
    let _ = press(&mut st, Key::Down);
    assert!(press(&mut st, Key::Char('v')).commands.is_empty());
    full["ship"]["stowage"]["items"][0]["bid_here"]["unit_price_minor"] = 6_000.into();
    let _ = st.observe_port_trade(&full, Instant::now());
    assert!(press(&mut st, Key::Char('v')).commands.is_empty());
    assert!(!st.hold_sale.is_on());
    let _ = press(&mut st, Key::Char('v'));
    assert!(st.hold_sale.is_on());

    // While the board has not said how many of a part the bid takes, one is sold.
    full["listings"].as_array_mut().expect("rows").pop();
    let mut st = at(DOCKMASTER, &full);
    st.open_trade_subtab(2, &[], &mut Vec::new());
    says(&st, &["sell the 3 lots that sell here for 5750.00 cr"]);

    // A find is in no row, count or total of it, and sells by its own row.
    let find = lot("star_window", 1, 1, bid(13, 1, 250_000));
    let ore = lot("star_iron_ore", 10, 10, bid(14, 400, 400));
    full["ship"]["stowage"]["items"] = json!([find, ore]);
    let mut st = at(DOCKMASTER, &full);
    st.open_trade_subtab(2, &[], &mut Vec::new());
    says(
        &st,
        &["sell the 1 lot that sells here, but no find, for 40.00 cr"],
    );
    full["ship"]["stowage"]["items"]
        .as_array_mut()
        .expect("the hold")
        .pop();
    let mut st = at(DOCKMASTER, &full);
    st.open_trade_subtab(2, &[], &mut Vec::new());
    let _ = press(&mut st, Key::Char('v'));
    says(
        &st,
        &["[SELL] Only a find sells here. Sell it on its own row."],
    );
    assert!(!st.hold_sale.is_on());

    let mut empty = at(DOCKMASTER, &board());
    empty.open_trade_subtab(2, &[], &mut Vec::new());
    let _ = press(&mut empty, Key::Char('v'));
    says(&empty, &["[SELL] Nothing in the hold sells here."]);
}
