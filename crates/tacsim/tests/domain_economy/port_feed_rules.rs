//! **Who may read what in the port feeds, at a real port** (doc 53a, B-557, B-559): the rules
//! that need a market, a berth and a ship. Those that need none are tested beside each feed.
//!
//! Every frame here is the engine's answer to a client's query. **Seeds**: the extra listings and
//! price records, loaded as the market loads its records at a boot; the seats aboard.

use mush_core::{CanonicalId, GOD, ObjId};
use mush_economy::Amount;
use mush_market::{
    Listing, ListingId, LotCommodity, LotEndpoint, MarketId, MarketStore, MarketVisibility,
    PricePeriod, PriceSeries, SidePoint, Supply, Vendor,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::driving_rig::{Rig, board, prospector, run, station_room, stocked};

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

/// **A request that names no section gets the header alone** (doc 53c §3.1), from each of the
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
        (tacsim::port_jobs_feed::PORT_JOBS_FEED, &[]),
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

/// The gates of no table: what they are, and the test that holds each to its command, or to who may do
/// it where no command answers.
const HELD_BY_A_TEST: [(&str, &str, &str); 30] = [
    ("port.industry/facilities/works/may_order", WORKS, PRECHECKS),
    (
        "port.industry/facilities/yard/may_order",
        "tacsim/tests/domain_economy/yard_in9.rs",
        "g1_a_facility_owing_running_costs_is_not_sold_and_one_on_sale_takes_no_order",
    ),
    (
        "port.industry/facilities/works/may_order_for_operator",
        BALANCE,
        MOTHBALLS,
    ),
    (
        "port.industry/facilities/yard/may_order_for_operator",
        BALANCE,
        MOTHBALLS,
    ),
    ("port.industry/orders/can_deliver", ORDERS, COLLEAGUE),
    ("port.industry/orders/can_collect", ORDERS, COLLEAGUE),
    ("port.industry/orders/can_cancel", ORDERS, COLLEAGUE),
    (
        "port.finance/obligations/can_pay",
        "tacsim/tests/domain_economy/coop.rs",
        "b495_the_debts_are_those_that_the_debts_command_lists_and_pays",
    ),
    ("port.fleet/hulls/can_order", PASSENGERS, SHIP),
    ("port.fleet/hulls/can_undock", PASSENGERS, SHIP),
    ("port.fleet/hulls/can_seal", MINDS, SHIP_MIND),
    (
        "port.fleet/hulls/can_unseal",
        MINDS,
        "mw13_a_filed_mind_sealed_aboard_flies_an_absent_pilots_ship_and_its_claim_closes_once",
    ),
    (
        "port.fleet/hulls/may_trade_hold",
        "tacsim/tests/domain_economy/co9_house_hulls.rs",
        "co9_a_house_is_seeded_a_hull_and_its_pilot_takes_her_out",
    ),
    (
        "port.fleet/hulls/berth_arrears/debts/can_pay",
        "tacsim/src/port_fleet_feed/hulls.rs",
        "berth_arrears_are_the_debtors_at_every_port",
    ),
    (
        "port.passage/passage/can_depart",
        "tacsim/tests/domain_world/voyage_passage_feed.rs",
        "the_passage_query_agrees_with_the_departure",
    ),
    (
        "port.network/relays/pairs/can_use",
        "mush-server/tests/split_boundary/relay_registry.rs",
        "port_network_says_when_a_link_does_not_serve_the_reader",
    ),
    (
        "port.network/envelopes/can_acknowledge",
        "tacsim/src/port_network_feed/envelopes.rs",
        "what_a_reader_can_acknowledge_is_what_the_command_takes",
    ),
    (
        "port.network/law_receipts/can_report",
        "tacsim/tests/domain_economy/port_feed_gates_law.rs",
        "port_feed_gates_match_the_commands",
    ),
    (
        "port.operations/notes/can_edit",
        "mush-jobs/tests/jobs.rs",
        "own_notes_are_those_of_the_character_and_say_what_the_note_command_would",
    ),
    (
        "port.operations/notes/can_delete",
        "mush-jobs/tests/jobs.rs",
        "own_notes_are_those_of_the_character_and_say_what_the_note_command_would",
    ),
    (
        "port.network/my_memberships/can_read_intel",
        "tacsim/src/port_network_feed/mod.rs",
        "faction_lists_are_cut_at_their_caps_and_count_only_what_is_listed",
    ),
    ("party/can_create", PARTY, PARTY_GATES),
    ("party/parties/can_invite", PARTY, PARTY_GATES),
    ("party/parties/can_uninvite", PARTY, PARTY_GATES),
    ("party/parties/can_set_role", PARTY, PARTY_GATES),
    ("party/parties/can_leave", PARTY, PARTY_GATES),
    ("party/parties/can_disband", PARTY, PARTY_GATES),
    ("party/parties/members/can_kick", PARTY, PARTY_GATES),
    ("party/invitations/can_accept", PARTY, PARTY_GATES),
    ("party/invitations/can_decline", PARTY, PARTY_GATES),
];
const WORKS: &str = "tacsim/tests/domain_economy/security_t1b_port.rs";
const PRECHECKS: &str =
    "high51_works_book_prechecks_prevent_object_vault_leaks_and_cap_open_orders";
const BALANCE: &str = "tacsim/tests/domain_economy/ex9_balance.rs";
const MOTHBALLS: &str = "ex9_the_running_cost_follows_the_work_and_an_insolvent_house_mothballs";
const ORDERS: &str = "tacsim/tests/domain_economy/in3_order_contract.rs";
const COLLEAGUE: &str = "b484_a_colleague_is_told_what_they_may_do_with_an_order";
const PASSENGERS: &str = "tacsim/tests/domain_world/passengers.rs";
const SHIP: &str = "the_feed_says_which_ship_the_commands_take_and_why_not";
const MINDS: &str = "tacsim/tests/domain_field/mw13_ship_mind.rs";
const SHIP_MIND: &str = "mw13_the_feed_says_what_the_ship_mind_command_does";
const PARTY: &str = "mush-party/tests/e6a_party.rs";
const PARTY_GATES: &str = "every_gate_answers_as_its_command_does";

/// **Every `can_` and `may_` in the clients' samples is held to its command** (doc 53c §3, rule 3): it
/// has a row in exactly one of the tables, and no row is of a gate that no sample shows. A gate that
/// is asked by a test of its own names it, and that test is there.
#[test]
fn every_gate_of_a_sample_is_in_the_table() {
    use crate::gate_names::{name_of, names_in};
    use std::collections::BTreeSet;

    let bay = crate::bay_gates::GATES.map(|(path, act, _)| name_of("port.industry/bay", path, act));
    let operations =
        crate::operations_gates::GATES.map(|(path, act, ..)| name_of("port.operations", path, act));
    let jobs = crate::port_feed_gates_jobs::GATES
        .map(|(section, _, path, act, _)| name_of("port.jobs", &format!("{section}/{path}"), act));
    let ship = crate::port_feed_gates_ship::GATES.map(|(gate, ..)| gate.to_owned());
    let people =
        crate::people_gates::GATES.map(|(section, act, ..)| name_of("port.fleet", section, act));
    let own = HELD_BY_A_TEST.map(|(gate, ..)| gate.to_owned());
    let tables: [(&str, BTreeSet<String>); 6] = [
        ("bay_gates.rs", bay.into()),
        ("operations_gates.rs", operations.into()),
        ("port_feed_gates_jobs.rs", jobs.into()),
        ("people_gates.rs", people.into()),
        ("port_feed_gates_ship.rs", ship.into()),
        ("HELD_BY_A_TEST", own.into()),
    ];

    let crates = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
    let samples = crates.join("../web/src/lib/fixtures/port");
    let mut shown = Vec::new();
    for file in std::fs::read_dir(samples).expect("the samples") {
        let path = file.expect("a sample").path();
        let text = std::fs::read_to_string(&path).expect("the sample");
        let sample: Value = serde_json::from_str(&text).expect("json");
        // `port_industry_bay.json` is of `port.industry`. One of them has no header to say so.
        let name = path.file_stem().and_then(|name| name.to_str());
        let words = name.expect("a name").split('_').take(2);
        names_in(&sample, &words.collect::<Vec<_>>().join("."), &mut shown);
    }
    let shown: BTreeSet<String> = shown.into_iter().collect();
    for gate in &shown {
        let of = tables.iter().filter(|(_, gates)| gates.contains(gate));
        let of: Vec<&str> = of.map(|(table, _)| *table).collect();
        assert_eq!(of.len(), 1, "{gate} is in {of:?}");
    }
    let rows: BTreeSet<String> = tables.into_iter().flat_map(|(_, gates)| gates).collect();
    assert_eq!(rows, shown, "a row is of a gate that no sample shows");
    for (gate, file, test) in HELD_BY_A_TEST {
        let text = std::fs::read_to_string(crates.join(file)).expect("the test's file");
        assert!(text.contains(&format!("fn {test}(")), "{gate}: {test}");
    }
}
