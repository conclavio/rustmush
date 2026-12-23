//! **Who may read what in the port feeds, at a real port** (doc 53a, B-557, B-559): the rules
//! that need a market, a berth and a ship. Those that need none are tested beside each feed.
//!
//! Every frame here is the engine's answer to a client's query. **Seeds**: the extra listings and
//! price records, loaded as the market loads its records at a boot; the seats aboard; a hold's fuel
//! and stores.

use std::collections::BTreeSet;
use std::path::Path;

use mush_core::{CanonicalId, GOD, ObjId};
use mush_economy::Amount;
use mush_market::{
    Listing, ListingId, LotCommodity, LotEndpoint, MarketId, MarketStore, MarketVisibility,
    PricePeriod, PriceSeries, SidePoint, Supply, Vendor,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::driving_rig::{
    Rig, board, cid, fire, land_quietly, load, prospector, run, station_room, stocked, teleport,
};

fn pull(rig: &mut Rig, who: ObjId, feed: &'static str, args: Value) -> Value {
    crate::support::pull_feed(&mut rig.tw, who, feed, args)
}

fn finance(rig: &mut Rig, who: ObjId) -> Value {
    pull(
        rig,
        who,
        tacsim::port_finance_feed::PORT_FINANCE_FEED,
        json!({ "sections": ["market_history", "order_depth"] }),
    )
}

/// The market as at a boot, from its own records with `more` beside them.
fn reload_market(rig: &mut Rig, listings: Vec<Listing>, more: Vec<(SmolStr, Value)>) {
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    let json = |record: Result<Value, serde_json::Error>| record.expect("a record");
    let mut kv = more;
    kv.extend(market.entries().map(|entry| {
        let key = mush_market::catalog_key(entry.pack.as_str(), entry.catalog.code.as_str());
        (key, json(serde_json::to_value(entry)))
    }));
    kv.extend(market.vendors().map(|vendor| {
        let key = mush_market::vendor_key(vendor.id);
        (key, json(serde_json::to_value(vendor)))
    }));
    kv.extend(market.live_listings().chain(&listings).map(|l| {
        let key = mush_market::listing_key(l.id);
        (key, json(serde_json::to_value(l)))
    }));
    *rig.tw
        .world_mut()
        .module_state_mut::<MarketStore>()
        .expect("the market") = mush_market::load(&kv);
}

/// A house's public listing at Ceres that `chosen` takes.
fn house_listing(rig: &Rig, chosen: impl Fn(&Listing) -> bool) -> Listing {
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    market
        .live_listings()
        .find(|l| {
            l.market.as_str() == "ceres"
                && l.quantity > 1
                && l.visibility == MarketVisibility::Public
                && chosen(l)
        })
        .cloned()
        .expect("a house's listing at Ceres")
}

/// The houses at Ceres.
fn houses(rig: &Rig) -> Vec<Vendor> {
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    let here = market.vendors().filter(|v| v.market.as_str() == "ceres");
    here.cloned().collect()
}

/// `l` as `house` would post it at `minor`.
fn posted_by(l: &Listing, id: u64, house: &Vendor, minor: i64) -> Listing {
    Listing {
        id: ListingId(id),
        vendor: house.id,
        seller: PrincipalId::Organization(house.org),
        price: Amount::from_minor(minor),
        ..l.clone()
    }
}

/// The order book's row for `good`.
fn book(frame: &Value, good: &str) -> Value {
    let rows = frame["order_depth"]["rows"].as_array().expect("the book");
    rows.iter()
        .find(|row| row["good"] == good)
        .cloned()
        .unwrap_or_default()
}

/// The asking prices shown for `good`, with how many there are.
fn asks(frame: &Value, good: &str) -> (Vec<i64>, u64) {
    let asks = &book(frame, good)["asks"];
    let prices = asks["rows"].as_array().map_or_else(Vec::new, |rows| {
        rows.iter()
            .filter_map(|row| row["unit_price_minor"].as_i64())
            .collect()
    });
    (prices, asks["total"].as_u64().unwrap_or(0))
}

/// **B-494**: the order book is the board that everybody in the port reads. A private offer is in
/// nobody's, neither its seller's nor that of the one it is made to nor staff's, and a lot that is
/// sold only whole stands apart from what can be bought in part. And the lists of the market have
/// their caps.
#[test]
fn the_order_book_is_the_public_board_and_the_same_for_everybody() {
    let mut rig = stocked();
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let [seller, buyer, other] = ["Seller", "Buyer", "Other"].map(|name| {
        let who = rig.tw.spawn_player(name);
        rig.tw.world_mut().move_to(who, exchange).expect("a room");
        who
    });
    let before = finance(&mut rig, other);
    let public = asks(&before, "metals");
    assert!(!public.0.is_empty(), "Ceres sells metals: {before}");

    let ceres = MarketId::new("ceres").expect("a market");
    let ask = house_listing(&rig, |l| l.catalog.code == "metals");
    let houses = houses(&rig);
    let mut private = ask.clone();
    private.id = ListingId(900_001);
    private.price = Amount::from_minor(777);
    private.visibility = MarketVisibility::Hidden;
    private.seller = PrincipalId::Object(seller);
    private.private_to = Some(PrincipalId::Object(buyer));
    let mut listings = vec![private];
    // A lot of forty and a lot of one, each cheaper than the house.
    for (id, price, quantity) in [(900_002, 700, 40), (900_003, 800, 1)] {
        let mut lot = ask.clone();
        lot.id = ListingId(id);
        lot.price = Amount::from_minor(price);
        lot.quantity = quantity;
        lot.source = Supply::Lot {
            endpoint: LotEndpoint(mush_inventory::EndpointRef(mush_economy::VaultId(id))),
            commodity: LotCommodity(CanonicalId::new("metals").expect("a good")),
            grade: 5,
            lot: Some(mush_inventory::LotId(id)),
        };
        lot.draw = Some(false);
        listings.push(lot);
    }
    let mut kv: Vec<(SmolStr, Value)> = Vec::new();
    for n in 0..70_u32 {
        // Twenty prices of one good, and as many goods as fill a frame.
        let house = &houses[n as usize % houses.len()];
        let (id, price) = (900_100 + u64::from(n), 1_000_000 + i64::from(n));
        let mut more = posted_by(&ask, id, house, price);
        if n >= 20 {
            let code = SmolStr::new(format!("test_good_{n}"));
            let market = rig.tw.world().module_state::<MarketStore>().expect("one");
            let mut entry = market.entry_of(&ask.catalog).expect("metals").clone();
            entry.catalog.code = code.clone();
            kv.push((
                mush_market::catalog_key(entry.pack.as_str(), code.as_str()),
                serde_json::to_value(&entry).expect("an entry"),
            ));
            more.catalog.code = code;
        }
        listings.push(more);
        let series = PriceSeries {
            venue: ceres.clone(),
            catalog: mush_economy::CatalogRef {
                ruleset: ask.catalog.ruleset.clone(),
                code: SmolStr::new(format!("test_good_{n}")),
            },
            instrument: None,
            periods: vec![PricePeriod {
                period: 1,
                ask: Some(SidePoint {
                    price: Amount::from_minor(1_000),
                    factor_permille: 1_000,
                }),
                bid: None,
            }],
        };
        kv.push((
            SmolStr::new(format!(
                "market:history:{}:{}:{}",
                ceres.as_str(),
                series.catalog.ruleset,
                series.catalog.code
            )),
            serde_json::to_value(&series).expect("a series"),
        ));
    }
    reload_market(&mut rig, listings, kv);

    let prices = public.0.len() as u64;
    let shown = finance(&mut rig, other);
    let (seen, total) = asks(&shown, "metals");
    assert_eq!(total, prices + 21, "the public asks alone are counted");
    assert_eq!(seen.len(), 12);
    let metals = book(&shown, "metals");
    assert_eq!(metals["asks"]["truncated"], true);
    // The lot of one can be bought by anybody who wants one; the lot of forty by nobody who wants
    // less, so it makes no best price.
    assert_eq!(metals["best_ask_minor"], 800, "{metals}");
    assert_eq!(metals["asks"]["rows"][0]["grade"], 5, "{metals}");
    assert_eq!(metals["asks"]["rows"][1]["grade"], Value::Null, "{metals}");
    assert_eq!(metals["asks"]["rows"][0]["cumulative_qty"], 1, "{metals}");
    let whole = &metals["whole_lots"]["rows"];
    assert_eq!(whole.as_array().map(Vec::len), Some(1), "{metals}");
    for (key, value) in [("unit_price_minor", 700), ("qty", 40), ("grade", 5)] {
        assert_eq!(whole[0][key], value, "{metals}");
    }
    for who in [seller, buyer, GOD] {
        rig.tw.world_mut().move_to(who, exchange).expect("a room");
        let theirs = finance(&mut rig, who);
        assert_eq!(theirs["order_depth"], shown["order_depth"], "#{}", who.0);
    }
    // Away from every port there is no board to read, and the bulletin is `port.trade`'s.
    let away = rig.tw.spawn_player("Away");
    let away = finance(&mut rig, away);
    for list in ["order_depth", "market_history"] {
        assert_eq!(away[list]["total"], 0, "{list}");
    }
    for list in ["order_depth", "market_history"] {
        let list = &shown[list];
        assert_eq!(list["rows"].as_array().map(Vec::len), Some(64));
        assert!(list["total"].as_u64() > Some(64), "{}", list["total"]);
        assert_eq!(list["truncated"], true);
    }
}

/// **B-492, B-493**: a bid counts for what its house can pay. One that cannot pay for a unit makes
/// no best price and stands last, and one that can pay for one of its many units buys one.
#[test]
fn a_bid_counts_for_what_its_house_can_pay() {
    let mut rig = stocked();
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let who = rig.tw.spawn_player("Seller");
    rig.tw.world_mut().move_to(who, exchange).expect("a room");
    let bid = house_listing(&rig, |l| l.source.is_wanted());
    let good = bid.catalog.code.as_str();
    let world = rig.tw.world();
    let economy = world.module_state::<mush_economy::EconomyStore>();
    let economy = economy.expect("the economy").snapshot();
    // The other houses, with all the money each has, the richest first.
    let mut houses: Vec<(i64, Vendor)> = houses(&rig)
        .into_iter()
        .filter(|house| house.id != bid.vendor)
        .filter_map(|house| {
            let available = economy.account(house.account)?.available()?;
            Some((available.minor(), house))
        })
        .collect();
    houses.sort_by_key(|(available, _)| std::cmp::Reverse(*available));
    let ((rich, first), (available, second)) = (&houses[0], &houses[1]);
    let (rich, available) = (*rich, *available);
    // The first is just short of the price of a unit, and the second can pay for one.
    let more = vec![
        posted_by(&bid, 900_001, first, rich + 1),
        posted_by(&bid, 900_002, second, available),
    ];
    assert!(available > bid.price.minor());
    reload_market(&mut rig, more, Vec::new());

    let list = run(&mut rig.tw, who, "+market/list market=ceres");
    for (id, buying) in [(900_001, false), (900_002, true)] {
        let line = list.lines().find(|line| line.contains(&format!("#{id} ")));
        let line = line.unwrap_or_else(|| panic!("#{id}: {list}"));
        assert_eq!(!line.contains("not buying"), buying, "{line}");
    }

    let traded = book(&finance(&mut rig, who), good);
    let wanted = i64::try_from(bid.quantity).expect("a count");

    let rows: Vec<[i64; 4]> = traded["bids"]["rows"]
        .as_array()
        .expect("the bids")
        .iter()
        .map(|row| {
            [
                "unit_price_minor",
                "funded_qty",
                "unfunded_qty",
                "cumulative_qty",
            ]
            .map(|key| row[key].as_i64().unwrap_or(-1))
        })
        .collect();
    assert_eq!(
        rows.first(),
        Some(&[available, 1, wanted - 1, 1]),
        "{traded}"
    );
    let unit = bid.price.minor();
    let house = rows.iter().find(|row| row[0] == unit);
    let paid = house.map_or(0, |row| row[1]);
    assert!(paid > 1, "{traded}");
    assert_eq!(house, Some(&[unit, paid, wanted - paid, 1 + paid]));
    let total = rows.iter().map(|row| row[1]).sum::<i64>();
    assert_eq!(rows.last(), Some(&[rich + 1, 0, wanted, total]), "{traded}");
    assert_eq!(traded["best_bid_minor"], available, "{traded}");
    let spread = traded["best_ask_minor"].as_i64().map(|ask| ask - available);
    assert_eq!(traded["spread_minor"], json!(spread), "{traded}");

    // The board that the clients trade from says the same of each bid.
    for (id, buys) in [(900_001, 0), (900_002, 1), (bid.id.0, paid)] {
        let page = pull(
            &mut rig,
            who,
            tacsim::client_sync::PORT_TRADE_FEED,
            json!({ "after": id + 1 }),
        );
        // The page starts at the newest listing before `after`.
        let row = &page["listings"][0];
        assert_eq!(row["id"], json!(id), "{row}");
        assert_eq!(row["available_qty"], json!(buys), "{row}");
        assert_eq!(row["wanted_qty"], json!(wanted), "{row}");
        assert_eq!(row["funded"], json!(buys > 0), "{row}");
    }

    // The daily bulletin, which the other ports read, counts them alike.
    let bulletin = tacsim::port::bulletin::build_snapshot(rig.tw.world());
    let row = bulletin
        .entries
        .iter()
        .find(|row| row.venue == "ceres" && row.good == good)
        .expect("the same good");
    let bids = (row.best_bid_minor, row.best_bid_qty, row.bid_qty);
    let total = u64::try_from(total).expect("a count");
    assert_eq!(bids, (Some(available), 1, total));
}

/// A passenger aboard a ship reads neither her row in `port.fleet` nor what the bays do to her in
/// `port.industry`, though they stand in her. One of her crew reads both.
#[test]
fn a_passenger_reads_neither_the_hull_nor_her_bay() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    board(&mut rig, captain);
    let hull = ObjId(row.hull);
    let cabin = rig.tw.world().get(captain).and_then(|o| o.location);
    let cabin = cabin.expect("the captain is aboard");
    let [mate, passenger] = ["Mate", "Passenger"].map(|name| {
        let who = rig.tw.spawn_player(name);
        rig.tw.world_mut().move_to(who, cabin).expect("aboard");
        who
    });
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        let station = mush_sim::StationId::new("mate").expect("a station id");
        let channels = [mush_core::ChannelId::new("comms").expect("a channel id")].into();
        mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
            .expect("the station");
        mush_sim::commands::assign_station(ctx, hull, &station, mate).expect("the seat");
    });
    for (who, reads) in [(captain, true), (mate, true), (passenger, false)] {
        let asked = json!({
            "sections": ["hulls", "passengers", "crew_status"],
            "hull_id": hull.to_string(),
        });
        let fleet = pull(
            &mut rig,
            who,
            tacsim::port_fleet_feed::PORT_FLEET_FEED,
            asked,
        );
        assert_eq!(fleet["hulls"]["total"], u64::from(reads), "{fleet}");
        let industry = pull(
            &mut rig,
            who,
            tacsim::port_industry_feed::PORT_INDUSTRY_FEED,
            json!({ "sections": ["facilities", "recipes", "orders", "bay"] }),
        );
        assert_eq!(industry["bay"]["total"], u64::from(reads), "{industry}");
        if !reads {
            for frame in [&fleet, &industry] {
                assert!(!frame.to_string().contains("Quiet Finch"), "{frame}");
            }
        }
    }
}

/// The keys of `frame`, by name.
fn keys(frame: &Value) -> Vec<&str> {
    let fields = frame.as_object().expect("a frame");
    fields.keys().map(String::as_str).collect()
}

/// A captain at the Exchange at Ceres, with a ship of their own docked there.
fn captain_at_the_exchange(rig: &mut Rig) -> ObjId {
    let (captain, _) = prospector(rig, "Captain", 301, "Quiet Finch");
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let world = rig.tw.world_mut();
    world.move_to(captain, exchange).expect("a room");
    captain
}

/// **A request that names no section gets the header alone** (doc 53c §3.1), from each of the five
/// feeds, for somebody who has a ship and a market to read of.
#[test]
fn an_empty_request_gets_the_header_alone() {
    let mut rig = stocked();
    let captain = captain_at_the_exchange(&mut rig);
    let header = [
        "aboard_docked_port_name",
        "enabled",
        "now_ic",
        "now_utc",
        "params",
        "port",
        "port_name",
        "schema",
        "venue",
    ];
    for (feed, more) in [
        (
            tacsim::port_industry_feed::PORT_INDUSTRY_FEED,
            &[
                "max_open_contracts",
                "open_contract_count",
                "storage_grace_ic_days",
            ][..],
        ),
        (
            tacsim::port_finance_feed::PORT_FINANCE_FEED,
            &["history_period_ic_secs", "history_window_periods"],
        ),
        (
            tacsim::port_fleet_feed::PORT_FLEET_FEED,
            &[
                "active_hull_id",
                "commanded_hull_id",
                "hull_refused_text",
                "no_ship_text",
            ],
        ),
        (tacsim::port_operations_feed::PORT_OPERATIONS_FEED, &[]),
        (tacsim::port_network_feed::PORT_NETWORK_FEED, &[]),
    ] {
        let mut all = [&header[..], more].concat();
        all.sort_unstable();
        let frame = pull(&mut rig, captain, feed, json!({}));
        assert_eq!(keys(&frame), all, "{feed}");
        assert_eq!(frame["params"], json!({}), "{feed}");
        assert_eq!(frame["port"], "ceres_port", "{feed}");
    }
}

/// **`port.trade` takes `sections` too** (doc 53c §3.1). Its clients are older than that, so a
/// request without the list gets every section and no other key than before. One that has it gets the
/// header and what it names, each just as the whole frame has it.
#[test]
fn port_trade_sends_the_named_sections_and_without_a_list_all_of_them() {
    let mut rig = stocked();
    let captain = captain_at_the_exchange(&mut rig);
    let feed = tacsim::client_sync::PORT_TRADE_FEED;
    let whole = pull(&mut rig, captain, feed, json!({}));
    assert_eq!(
        keys(&whole),
        [
            "aboard_docked_port",
            "balance_minor",
            "balance_text",
            "berth",
            "enabled",
            "listings",
            "locker",
            "market_bulletins",
            "next_after",
            "open_quotes",
            "port_name",
            "schema",
            "ship",
            "simulator",
            "venue",
        ]
    );
    assert!(whole["ship"].is_object(), "{whole}");
    assert!(!whole["listings"].as_array().expect("a page").is_empty());
    let unlisted = json!({ "sections": null });
    assert_eq!(pull(&mut rig, captain, feed, unlisted), whole);

    let header = [
        "aboard_docked_port",
        "balance_minor",
        "balance_text",
        "enabled",
        "params",
        "port_name",
        "schema",
        "venue",
    ];
    for (section, sent) in [
        ("", &[][..]),
        ("listings", &["listings", "next_after"]),
        ("open_quotes", &["open_quotes"]),
        ("market_bulletins", &["market_bulletins"]),
        ("ship", &["ship"]),
        ("locker", &["locker"]),
        ("berth", &["berth"]),
        ("simulator", &["simulator"]),
    ] {
        let named: Vec<&str> = section.split_whitespace().collect();
        let asked = json!({ "sections": named });
        let frame = pull(&mut rig, captain, feed, asked.clone());
        assert_eq!(frame["params"], asked);
        let mut all = [&header[..], sent].concat();
        all.sort_unstable();
        assert_eq!(keys(&frame), all, "{section}");
        for key in all.into_iter().filter(|key| *key != "params") {
            assert_eq!(frame[key], whole[key], "{section}: {key}");
        }
    }
    let unknown = json!({ "sections": ["no_such_section"] });
    assert_eq!(
        crate::support::query(&mut rig.tw, captain, feed, unknown),
        None
    );
}

/// How a gate is held to its command.
enum Held {
    /// The story below runs it: the command, and the words with which it is taken. In the command
    /// `{id}` is the step, and `{place}` the last place that it may move to.
    Here(&'static str, &'static str),
    /// Another test does: its file, from this crate, and its name.
    By(&'static str, &'static str),
}
use Held::{By, Here};

const PASSENGERS: &str = "tests/domain_world/passengers.rs";
const FLEET_FEED: &str = "src/port_fleet_feed/mod.rs";
const HULLS: &str = "src/port_fleet_feed/hulls.rs";
const WORKS: &str = "tests/domain_economy/in3_order_contract.rs";
const WHICH_SHIP: &str = "the_feed_says_which_ship_the_commands_take_and_why_not";
const MOTHBALLED: &str = "ex9_the_running_cost_follows_the_work_and_an_insolvent_house_mothballs";
const HOUSE_HULL: &str = "co9_a_house_is_seeded_a_hull_and_its_pilot_takes_her_out";
const FARES: &str = "the_feed_tells_a_fare_that_is_held_from_one_that_is_paid";
const A_CAPTIVE: &str = "a_captive_keeps_their_own_ships_and_is_told_when_they_may_leave";
const A_COLLEAGUE: &str = "b484_a_colleague_is_told_what_they_may_do_with_an_order";

/// **Every gate of the port feeds, and where it is held to its command** (doc 53c §3). A unit that
/// adds a `can_` or a `may_` to a feed adds its row. The name is the path in the frame, without
/// `rows`. The gates that are held here stand in the order in which the story can take them.
const GATES: [(&str, Held); 26] = [
    (
        "port.fleet/hulls/can_board",
        Here("+ship/board", "You cycle the lock into the"),
    ),
    (
        "port.fleet/hulls/may_set_posture",
        Here("+ship/posture guard", "now holds GUARD"),
    ),
    (
        "port.fleet/hulls/can_leave",
        Here("+ship/leave", "You cycle the lock out into"),
    ),
    (
        "port.fleet/hulls/orders_plan/can_pause",
        Here("+ship/order pause", "The sailing plan is paused"),
    ),
    (
        "port.fleet/hulls/orders_plan/can_resume",
        Here("+ship/order resume", "The sailing plan runs again"),
    ),
    (
        "port.fleet/hulls/orders_plan/steps/can_move",
        Here("+ship/order move {id}={place}", "moves to place"),
    ),
    (
        "port.fleet/hulls/orders_plan/steps/can_skip",
        Here("+ship/order skip {id}", "will be passed over"),
    ),
    (
        "port.fleet/hulls/orders_plan/steps/can_strike",
        Here("+ship/order del {id}", "is struck from the sailing plan"),
    ),
    ("port.fleet/hulls/can_order", By(PASSENGERS, WHICH_SHIP)),
    ("port.fleet/hulls/can_undock", By(PASSENGERS, WHICH_SHIP)),
    (
        "port.fleet/hulls/may_trade_hold",
        By("tests/domain_economy/co9_house_hulls.rs", HOUSE_HULL),
    ),
    (
        "port.fleet/hulls/berth_arrears/debts/can_pay",
        By(HULLS, "berth_arrears_are_the_debtors_at_every_port"),
    ),
    ("port.fleet/passengers/can_board", By(PASSENGERS, FARES)),
    ("port.fleet/passengers/can_cancel", By(PASSENGERS, FARES)),
    (
        "port.fleet/crew_status/can_extract",
        By(FLEET_FEED, A_CAPTIVE),
    ),
    (
        "port.passage/passage/can_depart",
        By(
            "tests/domain_world/voyage.rs",
            "the_passage_query_agrees_with_the_departure",
        ),
    ),
    ("port.industry/orders/can_deliver", By(WORKS, A_COLLEAGUE)),
    ("port.industry/orders/can_collect", By(WORKS, A_COLLEAGUE)),
    ("port.industry/orders/can_cancel", By(WORKS, A_COLLEAGUE)),
    (
        "port.industry/facilities/works/may_order",
        By(
            "tests/domain_economy/security_t1b_port.rs",
            "high51_works_book_prechecks_prevent_object_vault_leaks_and_cap_open_orders",
        ),
    ),
    (
        "port.industry/facilities/works/may_order_for_operator",
        By("tests/domain_economy/ex9_balance.rs", MOTHBALLED),
    ),
    (
        "port.industry/facilities/yard/may_order",
        By(
            "tests/domain_economy/yard_in9.rs",
            "g1_a_facility_owing_running_costs_is_not_sold_and_one_on_sale_takes_no_order",
        ),
    ),
    // One function answers for the works and for the yard.
    (
        "port.industry/facilities/yard/may_order_for_operator",
        By("tests/domain_economy/ex9_balance.rs", MOTHBALLED),
    ),
    (
        "port.finance/obligations/can_pay",
        By(
            "tests/domain_economy/coop.rs",
            "b495_the_debts_are_those_that_the_debts_command_lists_and_pays",
        ),
    ),
    (
        "port.network/relays/pairs/can_use",
        By(
            "../mush-server/tests/split_boundary/relay_registry.rs",
            "port_network_says_when_a_link_does_not_serve_the_reader",
        ),
    ),
    (
        "port.network/my_memberships/can_read_intel",
        By(
            "src/port_network_feed/mod.rs",
            "faction_lists_are_cut_at_their_caps_and_count_only_what_is_listed",
        ),
    ),
];

/// Every gate in `v`, by its name in [`GATES`], with the object that it stands in.
fn find_gates<'a>(v: &'a Value, at: &str, found: &mut Vec<(String, &'a Value)>) {
    match v {
        Value::Array(items) => {
            for item in items {
                find_gates(item, at, found);
            }
        }
        Value::Object(fields) => {
            for (key, inner) in fields {
                if key == "rows" {
                    find_gates(inner, at, found);
                    continue;
                }
                let path = format!("{at}/{key}");
                if key.starts_with("can_") || key.starts_with("may_") {
                    found.push((path, v));
                } else {
                    find_gates(inner, &path, found);
                }
            }
        }
        _ => {}
    }
}

fn gates(frame: &Value) -> Vec<(String, &Value)> {
    let mut found = Vec::new();
    let feed = frame["schema"]["id"].as_str().expect("a feed");
    find_gates(frame, feed, &mut found);
    found
}

/// The reason beside `gate` in `row`, none when it is open.
fn blocked<'a>(gate: &str, row: &'a Value) -> Option<&'a str> {
    let (_, key) = gate.rsplit_once('/').expect("a path");
    let (_, act) = key.split_once('_').expect("can_ or may_");
    let why = row[format!("{act}_blocked_text")].as_str();
    assert_eq!(row[key], json!(why.is_none()), "{gate}: {row}");
    why
}

/// What the player types for a gate of `row`.
fn typed(command: &str, row: &Value) -> String {
    // A step that may not move says no place. It is refused the one it has.
    let place = [&row["move_max"], &row["position"]];
    let place = place.into_iter().find(|place| !place.is_null());
    command
        .replace("{id}", &row["id"].to_string())
        .replace("{place}", &place.unwrap_or(&Value::Null).to_string())
}

/// The ships of `who`, with the finished steps of their plans.
fn ships(rig: &mut Rig, who: ObjId) -> Value {
    let asked = json!({ "sections": ["hulls"], "include_completed_orders": true });
    pull(rig, who, tacsim::port_fleet_feed::PORT_FLEET_FEED, asked)
}

/// **What the feed says no to, the command refuses with the same words**, and no refusal changes
/// what the feed says. **What it says yes to is taken**: each gate once in a story, in the order of
/// [`GATES`], since it changes the world. `held` has each gate that was seen shut and open.
fn hold_to_the_commands(rig: &mut Rig, who: ObjId, held: &mut BTreeSet<(&'static str, bool)>) {
    // The forecasts are worked out for so many questions at once, and one more in two seconds.
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 16);
    let shown = ships(rig, who);
    for (gate, how) in &GATES {
        let Here(command, _) = how else { continue };
        for (path, row) in gates(&shown) {
            let Some(why) = blocked(&path, row).filter(|_| path == *gate) else {
                continue;
            };
            let line = typed(command, row);
            assert_eq!(run(&mut rig.tw, who, &line).trim(), why, "{line}");
            held.insert((gate, false));
        }
    }
    assert_eq!(ships(rig, who), shown, "a refusal changed something");
    for (gate, how) in &GATES {
        let Here(command, taken) = how else { continue };
        let shown = ships(rig, who);
        let open = gates(&shown)
            .into_iter()
            .find(|(path, row)| path == gate && blocked(path, row).is_none());
        let Some((_, row)) = open.filter(|_| !held.contains(&(*gate, true))) else {
            continue;
        };
        let line = typed(command, row);
        let said = run(&mut rig.tw, who, &line);
        assert!(said.contains(taken), "{line}: {said}");
        held.insert((gate, true));
    }
}

/// **Every gate of the port feeds is the answer of its command** (doc 53c §3, rule 3). The gates of a
/// ship and of her plan are held here, at each turn of a captain's day: ashore in her port, out of
/// reach, at the gallery, aboard, cleared and under way. A gate in a sample file that is not in
/// [`GATES`] fails.
#[test]
fn port_feed_gates_match_the_commands() {
    let crate_dir = Path::new(env!("CARGO_MANIFEST_DIR"));
    let samples = crate_dir.join("../../web/src/lib/fixtures/port");
    let mut sampled = BTreeSet::new();
    for file in std::fs::read_dir(samples).expect("the samples") {
        let text = std::fs::read_to_string(file.expect("a sample").path()).expect("its text");
        let sample: Value = serde_json::from_str(&text).expect("a frame");
        sampled.extend(gates(&sample).into_iter().map(|(gate, _)| gate));
    }
    let listed: BTreeSet<String> = GATES.iter().map(|(gate, _)| (*gate).to_owned()).collect();
    assert_eq!(
        sampled, listed,
        "the gates in the samples, and those in GATES"
    );
    for (gate, how) in &GATES {
        if let By(file, test) = how {
            let text = std::fs::read_to_string(crate_dir.join(file)).expect("a test file");
            assert!(text.contains(&format!("fn {test}(")), "{gate}: {file}");
        }
    }

    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 60, 20, 98_600);
    let [exchange, bar, gallery] = [
        "room.c07_exchange",
        "room.c10_slack_line",
        "room.c01_berth_gallery",
    ]
    .map(|room| station_room(&rig.tw, "ceres_port", room));
    let order = |rig: &mut Rig, line: &str| {
        let said = run(&mut rig.tw, captain, &format!("+ship/order {line}"));
        assert!(!said.contains("Usage"), "{line}: {said}");
        said
    };
    let mut held = BTreeSet::new();
    let mut check = |rig: &mut Rig| hold_to_the_commands(rig, captain, &mut held);

    // Ashore in her port the plan is hers to amend, and the lock is elsewhere.
    teleport(&mut rig.tw, captain, exchange);
    for step in ["sell metals 1", "stop", "depart stickney at=+2h", "stop"] {
        let said = order(&mut rig, step);
        assert!(said.contains("filed"), "{said}");
    }
    // What her sale would do is the board's to tell, so it is told in that port alone (Q-53-10).
    for (room, told) in [(bar, false), (exchange, true)] {
        teleport(&mut rig.tw, captain, room);
        let shown = ships(&mut rig, captain);
        let sale = &shown["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][0];
        assert_eq!(sale["forecast"].is_object(), told, "{sale}");
    }
    check(&mut rig);
    // One step is passed over now, and not again.
    check(&mut rig);
    // The places that a step may move to are the only ones.
    let step =
        ships(&mut rig, captain)["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][0].clone();
    assert_eq!([&step["move_min"], &step["move_max"]], [1, 3], "{step}");
    let said = order(&mut rig, &format!("move {}=1", step["id"]));
    assert!(said.contains("moves to place 1"), "{said}");
    let said = run(
        &mut rig.tw,
        captain,
        &format!("+ship/order move {}=4", step["id"]),
    );
    assert!(said.contains("Usage"), "{said}");
    // Out of the port's reach nothing is taken.
    teleport(&mut rig.tw, captain, bar);
    check(&mut rig);
    // At the gallery she boards, sets the posture and leaves again.
    teleport(&mut rig.tw, captain, gallery);
    check(&mut rig);
    board(&mut rig, captain);
    check(&mut rig);

    // A guest with a ship of their own is aboard another's. The way out is hers, and not theirs.
    let (guest, own) = prospector(&mut rig, "Guest", 302, "Tally Moth");
    let airlock = row.rooms[&cid("airlock")];
    let said = [
        format!("@behavior/add #{}=sim.participant", guest.0),
        format!("@spatial/place/interior #{}=#{airlock},berths", guest.0),
    ]
    .map(|line| run(&mut rig.tw, GOD, &line));
    assert!(said[1].contains("Placed"), "{said:?}");
    let theirs = ships(&mut rig, guest);
    assert_eq!(theirs["hulls"]["total"], 1, "{theirs}");
    let theirs = &theirs["hulls"]["rows"][0];
    assert_eq!(theirs["hull_id"], ObjId(own.hull).to_string());
    assert_eq!(theirs["can_leave"], false);
    assert_eq!(
        theirs["leave_blocked_text"],
        "You are aboard the Quiet Finch."
    );
    let said = run(&mut rig.tw, guest, "+ship/leave");
    assert!(said.contains("You cycle the lock out into"), "{said}");

    // Her departure is at the counter: neither it nor what stands before it moves.
    let _ = order(&mut rig, "clear");
    let _ = (order(&mut rig, "stop"), order(&mut rig, "depart stickney"));
    let first =
        ships(&mut rig, captain)["hulls"]["rows"][0]["orders_plan"]["cursor_step_id"].clone();
    let _ = order(&mut rig, &format!("skip {first}"));
    let (_, burn) = fire(&mut rig);
    let shown = ships(&mut rig, captain);
    let plan = &shown["hulls"]["rows"][0]["orders_plan"];
    assert!(plan["inflight"].is_object(), "{plan}");
    let finished = &plan["steps"]["rows"][1];
    assert_eq!(finished["state"], "skipped", "{plan}");
    let why = finished["move_blocked_text"].as_str().expect("a reason");
    assert!(why.contains("cannot go ahead of order"), "{why}");
    check(&mut rig);
    // What she trades after it is another port's: neither the feed nor `+ship/plan` counts it here.
    let _ = order(&mut rig, "sell metals all");
    let shown = ships(&mut rig, captain);
    let sale = &shown["hulls"]["rows"][0]["orders_plan"]["steps"]["rows"][1];
    assert_eq!(sale["what"]["kind"], "sell", "{sale}");
    assert_eq!(sale["forecast"], Value::Null, "{sale}");
    assert_eq!([&sale["move_min"], &sale["move_max"]], [3, 3], "{sale}");
    let said = run(&mut rig.tw, captain, "+ship/plan");
    let there = format!(
        "Order {} runs at Stickney Yards; it is planned there.",
        sale["id"]
    );
    assert!(said.contains(&there), "{there}: {said}");

    // Under way nothing crosses the lock.
    land_quietly(&mut rig, &burn);
    let (_, queued) = fire(&mut rig);
    land_quietly(&mut rig, &queued);
    let shown = ships(&mut rig, captain);
    let her = &shown["hulls"]["rows"][0];
    assert_eq!(her["hull_id"], hull.to_string());
    assert_eq!(her["berth_state"], "under_way", "{her}");
    check(&mut rig);

    for (gate, how) in &GATES {
        if matches!(how, Here(..)) {
            for open in [false, true] {
                assert!(held.contains(&(*gate, open)), "{gate} was never {open}");
            }
        }
    }
}

/// `port.fleet` says why the list of ships is empty, in the words of `+ship`.
#[test]
fn who_has_no_ship_is_told_why() {
    let mut rig = stocked();
    let captain = captain_at_the_exchange(&mut rig);
    let stranger = rig.tw.spawn_player("Stranger");
    let shown = ships(&mut rig, stranger);
    assert_eq!(shown["hulls"]["total"], 0, "{shown}");
    let why = shown["no_ship_text"].as_str().expect("a reason").to_owned();
    assert_eq!(run(&mut rig.tw, stranger, "+ship").trim(), why);
    let shown = ships(&mut rig, captain);
    assert_eq!(shown["no_ship_text"], Value::Null, "{shown}");
}
