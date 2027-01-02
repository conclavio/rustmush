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

use crate::co9_house_hulls::{MARK, laid_up};
use crate::driving_rig::{
    Rig, board, cid, command, file_and_launch, land_all, load, open_site, pilot, port_map,
    prospector, run, seed_pool, station_room, stocked, sweep, teleport, to_ic,
};
use crate::hull_resale_ex2::{self, owner_of_her};
use crate::in5_production::{fire_landing, mint, storefront};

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

/// The row for `good` in `list`.
fn row_of(frame: &Value, list: &str, good: &str) -> Value {
    let rows = frame[list]["rows"].as_array().expect("a list");
    let row = rows.iter().find(|row| row["good"] == good);
    row.cloned().unwrap_or_default()
}

/// **B-500, B-534**: a good is asked for by its code or as the commands take it, and a word that is no
/// good's is refused. A good that no house has on the board has no latest price and no trend, though
/// its weeks are still in the history, this one too. What the houses' own weeks give is in
/// `ex8_prices`.
#[test]
fn a_good_is_asked_for_by_name_and_has_no_price_while_nobody_posts_it() {
    let mut rig = stocked();
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let who = rig.tw.spawn_player("Reader");
    rig.tw.world_mut().move_to(who, exchange).expect("a room");
    let ceres = MarketId::new("ceres").expect("a market");
    let week = mush_market::period_of(rig.tw.world().world_ic_now().at);
    // A good whose price no house at Ceres keeps.
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    let kept: Vec<_> = market
        .history_for_venue(&ceres)
        .map(|series| &series.catalog)
        .collect();
    let good = market
        .entries()
        .map(|entry| &entry.catalog)
        .find(|good| !kept.contains(good));
    let good = good.expect("a good without a price at Ceres").clone();
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        use mush_market::PriceSide::{Ask, Bid};
        for (weeks_ago, side, minor) in [(3, Ask, 900), (3, Bid, 700), (2, Bid, 750), (0, Ask, 950)]
        {
            let point = SidePoint {
                price: Amount::from_minor(minor),
                factor_permille: 1_000,
            };
            let at = (&ceres, &good);
            mush_market::record_price(ctx, at, None, week - weeks_ago, side, point).expect("kept");
        }
    });
    let feed = tacsim::port_finance_feed::PORT_FINANCE_FEED;
    let asked =
        |word: String| json!({ "sections": ["market_history", "order_depth"], "good": word });
    let shown = pull(&mut rig, who, feed, asked(good.code.to_string()));
    assert_eq!(shown["market_history"]["total"], 1, "{shown}");
    let row = row_of(&shown, "market_history", good.code.as_str());
    for (key, value) in [
        ("latest_ask_minor", Value::Null),
        ("latest_ask_factor_permille", Value::Null),
        ("ask_delta_minor", Value::Null),
        ("latest_bid_minor", Value::Null),
        ("latest_bid_factor_permille", Value::Null),
        ("bid_delta_minor", Value::Null),
        ("period_count", json!(3)),
    ] {
        assert_eq!(row[key], value, "{key}: {row}");
    }
    assert_eq!(row["periods"][1]["bid_minor"], 750, "{row}");
    assert_eq!(row["periods"][2]["ask_minor"], 950, "{row}");

    let long = asked(format!("{}:{}", good.ruleset, good.code));
    let long = pull(&mut rig, who, feed, long);
    assert_eq!(long["market_history"], shown["market_history"]);
    for word in ["metalz", "tacsim:metalz", "other:metals", "tacsim:"] {
        let answer = crate::support::query(&mut rig.tw, who, feed, asked(word.to_owned()));
        assert_eq!(answer, None, "{word}");
    }
}

/// **The order book has the public record of each good** (doc 53c §3.11): the last price it was sold
/// at and how much was, and the lowest and highest that it is offered at, as `+market/depth` prints
/// them. A good that nobody offers any more keeps its last price; a hidden seller's sale is not told.
#[test]
fn the_order_book_has_what_the_depth_command_prints() {
    let mut rig = stocked();
    let captain = captain_at_the_exchange(&mut rig);
    crate::in5_production::mint(&mut rig, captain);
    let before = book(&finance(&mut rig, captain), "metals");
    assert_eq!(before["last_trade_minor"], Value::Null, "{before}");
    assert_eq!(before["traded_minor"], 0);
    assert!(before["band_low_minor"].as_i64() > Some(0), "{before}");
    crate::in5_production::buy(
        &mut rig,
        captain,
        "ceres_port",
        "freeport_exchange",
        "metals",
        20,
    );

    let shown = finance(&mut rig, captain);
    let metals = book(&shown, "metals");
    let price = metals["last_trade_minor"].as_i64().expect("the last price");
    assert_eq!(metals["traded_minor"], price * 20, "{metals}");
    assert_eq!(shown["order_depth"]["window_utc_secs"], 7 * 86_400);
    let printed = run(&mut rig.tw, captain, "+market/depth tacsim:metals");
    let money = |key: &str| {
        let minor = metals[key]
            .as_i64()
            .unwrap_or_else(|| panic!("{key}: {metals}"));
        format!("{}.{:02}cr", minor / 100, minor % 100)
    };
    let [last, low, high, traded] = [
        "last_trade_minor",
        "band_low_minor",
        "band_high_minor",
        "traded_minor",
    ]
    .map(money);
    let line = format!("  last trade: {last}   band: {low}..{high}   volume (7 d): {traded}");
    assert!(
        printed.replace(',', "").contains(&line),
        "{line}: {printed}"
    );

    // With every offer of the good gone, its record stays.
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    let offers = market
        .live_listings()
        .filter(|l| l.market.as_str() == "ceres" && l.catalog.code == "metals");
    let offers: Vec<ListingId> = offers.map(|l| l.id).collect();
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        for id in offers {
            mush_market::withdraw_listing(ctx, id).expect("taken down");
        }
    });
    let sold = book(&finance(&mut rig, captain), "metals");
    assert_eq!(sold["last_trade_minor"], price, "{sold}");
    assert_eq!(sold["asks"]["total"], 0, "{sold}");
    for edge in ["band_low_minor", "band_high_minor", "best_ask_minor"] {
        assert_eq!(sold[edge], Value::Null, "{edge}: {sold}");
    }
    // Of a house that is hidden nobody is told a sale.
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    let sale = market.quotes_of_buyer(&PrincipalId::Object(captain)).next();
    let sale = sale.expect("the sale");
    let PrincipalId::Organization(house) = sale.seller else {
        panic!("a house sold it: {sale:?}");
    };
    let hide = format!("@org/status {}=active hidden=yes", house.0);
    let out = run(&mut rig.tw, GOD, &hide);
    let told = book(&finance(&mut rig, captain), "metals");
    assert_eq!(told, Value::Null, "{out}: {told}");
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

/// **The organizations that a reader may order for** are those they act for by right, each with the
/// answer that `+works/order <recipe>=org:<id>` gives and the fee that it holds. One who may only
/// spend from a division of one acts for nobody, and has an empty list. The works' own house holds no
/// fee, so its officer may order for it with an empty account.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn a_facility_says_for_which_organizations_the_reader_may_order() {
    use crate::pl5_escrow::{booked, buyer};
    const STICKNEY: &str = "stickney_port";

    let mut rig = stocked();
    crate::in10_pools::settle(&mut rig, 40);
    let [officer, purser] =
        [("Officer", 1), ("Purser", 2)].map(|(who, n)| buyer(&mut rig, who, n).0);
    let poor = pilot(&mut rig, "Poor", 3);
    let exchange = station_room(&rig.tw, STICKNEY, "room.p08_exchange");
    teleport(&mut rig.tw, poor, exchange);
    for line in [
        "@org/create Larkline".to_owned(),
        "@org/scope create Larkline=division".to_owned(),
        format!("@account/open #{}={}", poor.0, tacsim::CREDIT),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let (larkline, division) = {
        let orgs = rig.tw.world().module_state::<mush_org::OrgStore>();
        let orgs = orgs.expect("the organizations").state();
        let org = orgs.orgs().find(|org| org.name == "Larkline").expect("it");
        let mut scopes = orgs.scopes_in(org.id);
        let division = scopes.find(|s| s.name == "division").expect("one");
        (org.id, division.id)
    };
    let yards = port_map(&rig.tw, STICKNEY).orgs[&cid("stickney_yards")].org;
    let post = "economy.account.post";
    for line in [
        format!(
            "@account/open org:Larkline/{}={}",
            division.0,
            tacsim::CREDIT
        ),
        format!("@org/grant #{}=Larkline {post}", officer.0),
        format!("@org/grant #{}=Larkline {post}", poor.0),
        format!("@org/grant #{}=#{yards} {post}", poor.0),
        format!(
            "@org/grant #{}=Larkline {post} scope=#{}",
            purser.0, division.0
        ),
    ] {
        let out = run(&mut rig.tw, GOD, &line);
        assert!(!out.contains("Permission denied"), "{line}: {out}");
    }
    let account = {
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let mut accounts = economy.expect("the economy").snapshot().accounts();
        let of_it = accounts.find(|a| a.scope == Some(division));
        of_it.expect("the division's account").id
    };
    let may = |who| mush_economy::may_spend_from(rig.tw.world(), who, account);
    assert!(may(purser), "the purser spends from the division");

    let asked = |rig: &mut Rig, who: ObjId, section: &str| {
        let feed = tacsim::port_industry_feed::PORT_INDUSTRY_FEED;
        pull(rig, who, feed, json!({ "sections": [section] }))[section].clone()
    };
    let fee = |rig: &mut Rig, front: &str| {
        asked(rig, officer, "facilities")[front]["booking_fee_minor"].clone()
    };
    let recipes = [("works", "metals"), ("yard", "dray")];
    for (front, recipe) in recipes {
        let customer = fee(&mut rig, front);
        assert!(customer.as_i64() > Some(0), "{customer}");
        // Who reads, and each organization in their list: whether they may order for it, and the fee.
        for (who, listed) in [
            (purser, vec![]),
            (officer, vec![(larkline.0, Some(customer))]),
            (poor, vec![(yards, Some(json!(0))), (larkline.0, None)]),
        ] {
            let facility = asked(&mut rig, who, "facilities")[front].clone();
            let list = &facility["organizations"];
            assert_eq!(list["total"], listed.len(), "{front}: {facility}");
            let rows = list["rows"].as_array().expect("a list");
            assert_eq!(rows.len(), listed.len(), "{facility}");
            for (org, held) in listed {
                let row = rows.iter().find(|row| row["organization_id"] == org);
                let row = row.unwrap_or_else(|| panic!("no {org}: {facility}"));
                assert!(row["organization_name"].is_string(), "{row}");
                assert_eq!(row["may_order"], held.is_some(), "{row}");
                assert_eq!(row["booking_fee_minor"], held.clone().unwrap_or_default());
                assert_eq!(row["booking_fee_text"].is_null(), held.is_none(), "{row}");
                let line = format!("+{front}/order {recipe}=org:{org}");
                let said = run(&mut rig.tw, who, &line);
                let Some(held) = held else {
                    assert_eq!(row["order_blocked_text"], said.trim(), "{line}");
                    continue;
                };
                assert_eq!(row["order_blocked_text"], Value::Null, "{row}");
                let id = booked(&said);
                crate::in10_pools::settle(&mut rig, 2);
                let orders = asked(&mut rig, who, "orders");
                let order = orders["rows"].as_array().expect("the orders").iter();
                let order = order.clone().find(|order| order["id"] == id);
                let order = order.unwrap_or_else(|| panic!("no {id}: {orders}"));
                assert_eq!(order["booking_minor"], held, "{order}");
                assert_eq!(order["beneficiary"]["id"], org, "{order}");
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
        "ic_rate",
        "now_ic",
        "now_utc",
        "params",
        "port",
        "port_name",
        "revisions",
        "schema",
        "started_utc",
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
/// request without the list gets every section of then and no other key. One that has it gets the
/// header and what it names, each just as the whole frame has it.
#[test]
fn port_trade_sends_the_named_sections_and_without_a_list_all_the_old_ones() {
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
            "shops",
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
        "revisions",
        "schema",
        "started_utc",
        "venue",
    ];
    for (section, sent) in [
        ("", &[][..]),
        ("listings", &["listings", "next_after", "shops"]),
        ("open_quotes", &["open_quotes"]),
        ("market_bulletins", &["market_bulletins"]),
        ("ship", &["ship"]),
        ("locker", &["locker"]),
        ("berth", &["berth"]),
        ("simulator", &["simulator"]),
        // Younger than the list, so only who names it gets it.
        ("simulator_history", &["simulator_history"]),
    ] {
        let named: Vec<&str> = section.split_whitespace().collect();
        let asked = json!({ "sections": named });
        let frame = pull(&mut rig, captain, feed, asked.clone());
        assert_eq!(frame["params"], asked);
        let mut all = [&header[..], sent].concat();
        all.sort_unstable();
        assert_eq!(keys(&frame), all, "{section}");
        let asked_alone = ["params", "revisions", "started_utc"];
        for key in all.into_iter().filter(|key| !asked_alone.contains(key)) {
            assert_eq!(frame[key], whole[key], "{section}: {key}");
        }
    }
    let unknown = json!({ "sections": ["no_such_section"] });
    assert_eq!(
        crate::support::query(&mut rig.tw, captain, feed, unknown),
        None
    );
}

// ---- who is told that a section changed (doc 53, unit CL.19b) ---------------------

/// The sections that a voyage changes, and those that a purchase does.
const VOYAGE: [&str; 3] = ["port.fleet/hulls", "port.trade/ship", "port.trade/berth"];
const PURCHASE: [&str; 5] = [
    "port.trade/open_quotes",
    "port.trade/balance",
    "port.finance/credit",
    "port.trade/ship",
    "port.trade/locker",
];

/// The people of a story by name.
type People<'a> = &'a [(&'static str, ObjId)];
/// Of each section that changed for somebody, for whom.
type Told = Vec<(&'static str, Vec<&'static str>)>;

/// The number of `section` that the next `panel.changed` frame of `who` carries.
fn number(rig: &Rig, who: ObjId, section: &str) -> u64 {
    mush_core::panel_changes::revision(rig.tw.world(), who, section)
}

/// Who of `people` is told, while `act` runs, that one of `sections` changed.
fn told(
    rig: &mut Rig,
    people: People<'_>,
    sections: &[&'static str],
    act: impl FnOnce(&mut Rig),
) -> Told {
    let numbers = |rig: &Rig| -> Vec<Vec<u64>> {
        let of = |section: &str| {
            people
                .iter()
                .map(|(_, who)| number(rig, *who, section))
                .collect()
        };
        sections.iter().map(|section| of(section)).collect()
    };
    let before = numbers(rig);
    act(rig);
    let mut told = Vec::new();
    for ((section, before), after) in sections.iter().zip(before).zip(numbers(rig)) {
        let changed = people.iter().zip(before).zip(after);
        let names: Vec<&str> = changed
            .filter(|((_, before), after)| before != after)
            .map(|(((name, _), _), _)| *name)
            .collect();
        if !names.is_empty() {
            told.push((*section, names));
        }
    }
    told
}

/// A player of `name` in the room of `with`.
fn beside(rig: &mut Rig, name: &str, with: ObjId) -> ObjId {
    let room = rig.tw.world().get(with).and_then(|o| o.location);
    let who = rig.tw.spawn_player(name);
    rig.tw
        .world_mut()
        .move_to(who, room.expect("a room"))
        .expect("there");
    who
}

/// Give `who` the mate's station aboard `hull`.
fn seat(rig: &mut Rig, hull: ObjId, who: ObjId) {
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        let station = mush_sim::StationId::new("mate").expect("a station id");
        let channels = [mush_core::ChannelId::new("comms").expect("a channel id")].into();
        mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
            .expect("the station");
        mush_sim::commands::assign_station(ctx, hull, &station, who).expect("the seat");
    });
}

/// Who of `people` reads `hull` in `port.fleet` when they ask for her.
fn readers(rig: &mut Rig, people: People<'_>, hull: ObjId) -> Vec<&'static str> {
    let feed = tacsim::port_fleet_feed::PORT_FLEET_FEED;
    let asked = json!({ "sections": ["hulls"], "hull_id": hull.to_string() });
    let mut names = Vec::new();
    for (name, who) in people {
        if pull(rig, *who, feed, asked.clone())["hulls"]["total"] == 1 {
            names.push(*name);
        }
    }
    names
}

/// **A voyage is told to those who read it.** Her captain and her mate read her in `port.fleet`, and
/// they are told of each stage. A guest aboard reads her passage in `port.trade` alone. Who stands in
/// the gallery sees her go and come, but nobody there learns that she was cleared, and when she comes
/// home dark only the staff there are told of her. A captain elsewhere is told nothing, and a refused
/// command tells nobody.
#[test]
fn a_voyage_is_told_to_those_who_read_it() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let (stranger, _) = prospector(&mut rig, "Stranger", 302, "Grey Tern");
    let (bystander, _) = prospector(&mut rig, "Bystander", 303, "Slow Heron");
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 40, 40, 9_100);
    board(&mut rig, captain);
    let gallery = station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    teleport(&mut rig.tw, bystander, gallery);
    let (mate, guest) = (
        beside(&mut rig, "Mate", captain),
        beside(&mut rig, "Guest", captain),
    );
    seat(&mut rig, hull, mate);
    let clerk = beside(&mut rig, "Clerk", bystander);
    let staff = rig.tw.world_mut().get_mut(clerk).expect("a player");
    staff.powers.insert(mush_core::Powers::SIM_ADMIN);
    let _ = open_site(&mut rig, "ahuna_port");
    let people = [
        ("captain", captain),
        ("mate", mate),
        ("guest", guest),
        ("bystander", bystander),
        ("clerk", clerk),
        ("stranger", stranger),
    ];
    let read = readers(&mut rig, &people, hull);
    assert_eq!(read, ["captain", "mate", "clerk"]);
    rig.announces = true;
    let her_own = ("port.fleet/hulls", read);
    let aboard = ("port.trade/ship", vec!["captain", "mate", "guest"]);

    let refused = told(&mut rig, &people, &VOYAGE, |rig| {
        let out = run(&mut rig.tw, captain, "+ship/undock nowhere");
        assert!(!out.contains("Clearance filed"), "{out}");
    });
    assert_eq!(refused, []);

    let mut burn = Vec::new();
    let cleared = told(&mut rig, &people, &VOYAGE, |rig| {
        let (out, queued) = command(rig, captain, "+ship/undock ahuna");
        assert!(out.contains("Clearance filed for "), "{out}");
        burn = queued;
    });
    assert_eq!(cleared, [her_own.clone(), aboard.clone()]);
    // The burn takes her reaction mass, and a guest does not read what is in her tank.
    let burned = told(&mut rig, &people, &VOYAGE, |rig| land_all(rig, &burn));
    assert_eq!(burned, [("port.trade/ship", vec!["captain", "mate"])]);
    let left = told(&mut rig, &people, &VOYAGE, fire_landing);
    let gone = ("port.trade/berth", vec!["bystander", "clerk"]);
    assert_eq!(left, [her_own.clone(), aboard.clone(), gone]);
    // The next fire notes in her voyage record that the pilot was told. It has no news for the gallery,
    // and then all is quiet.
    let noted = told(&mut rig, &people, &VOYAGE, fire_landing);
    assert_eq!(noted, [her_own.clone(), aboard.clone()]);
    let at_sea = told(&mut rig, &people, &VOYAGE, fire_landing);
    assert_eq!(at_sea, []);
    let arrival = |rig: &Rig| {
        let book = rig.tw.world().module_state::<mush_sim::JourneyBook>();
        let journey = book.and_then(|book| book.get(hull)).expect("a journey");
        journey.arrival_at().expect("an arrival")
    };
    let settled = told(&mut rig, &people, &VOYAGE, |rig| {
        let at = arrival(rig);
        let _ = to_ic(rig, at);
    });
    assert_eq!(settled, [her_own.clone(), aboard.clone()]);

    let _ = file_and_launch(&mut rig, captain, hull, "+ship/lift ceres");
    fire_landing(&mut rig);
    let ship = rig.tw.world_mut().get_mut(hull).expect("the ship");
    ship.flags.insert(mush_core::Flags::DARK);
    let home = told(&mut rig, &people, &VOYAGE, |rig| {
        let at = arrival(rig);
        let _ = to_ic(rig, at);
    });
    let seen = ("port.trade/berth", vec!["clerk"]);
    assert_eq!(home, [her_own, aboard, seen]);
}

/// **A voyage that stops, and one that goes on again, is told to those who read it**, as each of its
/// stages is: when the clock stops it because nobody can place her at her port, when staff divert her,
/// and when staff place a stopped ship at a berth, move her to another and take her away. Each gallery
/// that she comes to or leaves sees that too. A captain elsewhere is told nothing.
#[test]
fn a_voyage_that_stops_or_goes_on_is_told_to_those_who_read_it() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let (stranger, _) = prospector(&mut rig, "Stranger", 302, "Grey Tern");
    let (bystander, _) = prospector(&mut rig, "Bystander", 303, "Slow Heron");
    let hull = ObjId(row.hull);
    load(&mut rig, &row, 40, 40, 9_100);
    board(&mut rig, captain);
    let gallery = station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    teleport(&mut rig.tw, bystander, gallery);
    let (mate, guest) = (
        beside(&mut rig, "Mate", captain),
        beside(&mut rig, "Guest", captain),
    );
    seat(&mut rig, hull, mate);
    let far = rig.tw.spawn_player("Far bystander");
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, far, gallery);
    let _ = open_site(&mut rig, "ahuna_port");
    let people = [
        ("captain", captain),
        ("mate", mate),
        ("guest", guest),
        ("bystander", bystander),
        ("far", far),
        ("stranger", stranger),
    ];
    let place = |rig: &Rig, entry: &str| {
        let store = rig.tw.world().module_state::<tacsim::TacsimStore>();
        let map = store.and_then(|store| store.port_maps().find(|map| map.entry.as_str() == entry));
        let map = map.expect("the port");
        (map.host.expect("a host"), map.domain.expect("a domain"))
    };
    let (ahuna, there) = place(&rig, "ahuna_port");
    let (_, ceres) = place(&rig, "ceres_port");
    let (_, stickney) = place(&rig, "stickney_port");
    let stopped = |rig: &mut Rig| {
        let asked = json!({ "sections": ["hulls"], "hull_id": hull.to_string() });
        let frame = pull(
            rig,
            captain,
            tacsim::port_fleet_feed::PORT_FLEET_FEED,
            asked,
        );
        frame["hulls"]["rows"][0]["voyage"]["stopped_text"].is_string()
    };
    let arrive = |rig: &mut Rig| {
        let book = rig.tw.world().module_state::<mush_sim::JourneyBook>();
        let journey = book.and_then(|book| book.get(hull)).expect("a journey");
        let at = journey.arrival_at().expect("an arrival");
        let _ = to_ic(rig, at);
    };
    let readers = [
        ("port.fleet/hulls", vec!["captain", "mate"]),
        ("port.trade/ship", vec!["captain", "mate", "guest"]),
    ];

    let _ = file_and_launch(&mut rig, captain, hull, "+ship/undock ahuna");
    fire_landing(&mut rig);
    let shut = |rig: &mut Rig, verb: &str| {
        let _ = run(&mut rig.tw, GOD, &format!("@domain/{verb} {there}"));
    };
    shut(&mut rig, "pause");
    let heard = told(&mut rig, &people, &VOYAGE, arrive);
    assert_eq!(heard, readers, "the clock stops her");
    assert!(stopped(&mut rig));

    shut(&mut rig, "resume");
    let on = told(&mut rig, &people, &VOYAGE, |rig| {
        let divert = format!("@journey/divert #{}=detour #{ahuna}:600", hull.0);
        let said = run(&mut rig.tw, GOD, &divert);
        assert!(said.contains("is diverted onto"), "{said}");
    });
    assert_eq!(on, readers, "staff send her on");
    assert!(!stopped(&mut rig));

    shut(&mut rig, "pause");
    let heard = told(&mut rig, &people, &VOYAGE, arrive);
    assert_eq!(heard, readers, "and the clock stops her again");
    let [hulls, ship] = readers;
    let seen = |galleries| {
        let berth = ("port.trade/berth", galleries);
        [hulls.clone(), ship.clone(), berth]
    };
    let berthed = told(&mut rig, &people, &VOYAGE, |rig| {
        staff_place(rig, hull, ceres)
    });
    assert_eq!(berthed, seen(vec!["bystander"]), "staff berth her");
    assert!(!stopped(&mut rig));
    let moved = told(&mut rig, &people, &VOYAGE, |rig| {
        staff_place(rig, hull, stickney);
    });
    assert_eq!(moved, seen(vec!["bystander", "far"]), "at another port");
    let taken = told(&mut rig, &people, &VOYAGE, |rig| staff_take(rig, hull));
    assert_eq!(taken, seen(vec!["far"]), "and take her away");
}

/// Staff place `hull` in `domain`.
fn staff_place(rig: &mut Rig, hull: ObjId, domain: u64) {
    let line = format!("@spatial/place/domain #{}={domain}", hull.0);
    let said = run(&mut rig.tw, GOD, &line);
    assert!(said.contains("Placed"), "{said}");
}

/// Staff take `hull` away from where she is.
fn staff_take(rig: &mut Rig, hull: ObjId) {
    let said = run(&mut rig.tw, GOD, &format!("@spatial/unplace #{}", hull.0));
    assert!(said.contains("Unplaced"), "{said}");
}

/// **When one officer of an organization takes its ship, the others are told that she is gone from
/// their list**: once each, for the sections where they had her. The roster of every port's gallery
/// shows whoever stands there which ship is theirs, so it changes for them too, wherever she is. When
/// she docks she is everybody's again. When staff then take her from the berth she is once more only
/// the officer's who flew her there, and the others are told of that too. Whoever does not act for
/// the organization is told nothing at any stage.
#[test]
fn an_officer_is_told_when_another_takes_the_ship_or_brings_her_back() {
    let mut rig = stocked();
    let house = "Meridiani";
    let _ = run(&mut rig.tw, GOD, &format!("@org/create {house}"));
    let seed = format!("@tacsim/port seed ceres_port dray {MARK}=org:{house}");
    let _ = run(&mut rig.tw, GOD, &seed);
    let record = laid_up(&mut rig);
    let hull = record.object().expect("the Dray");
    let hold = mush_economy::VaultId(record.hold.expect("her hold"));
    for (good, tonnes, lot) in [("propellant", 60, 9_900), ("provisions", 40, 9_901)] {
        seed_pool(&mut rig, hold, good, tonnes, mush_inventory::LotId(lot));
    }
    let gallery = station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    let away = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    let far = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    let mut people = Vec::new();
    for (n, (name, room, office)) in [
        ("flyer", gallery, true),
        ("officer", away, true),
        ("second", gallery, true),
        ("yard", far, true),
        ("stranger", gallery, false),
        ("far stranger", far, false),
    ]
    .into_iter()
    .enumerate()
    {
        let who = pilot(&mut rig, name, 11 + i64::try_from(n).expect("small"));
        teleport(&mut rig.tw, who, room);
        if office {
            let line = format!("@org/grant #{}={house} economy.account.post", who.0);
            let out = run(&mut rig.tw, GOD, &line);
            assert!(out.contains("Granted "), "{out}");
        }
        people.push((name, who));
    }
    let flyer = people[0].1;
    board(&mut rig, flyer);
    let all = vec!["flyer", "officer", "second", "yard"];
    assert_eq!(readers(&mut rig, &people, hull), all);
    rig.announces = true;

    let numbers = |rig: &Rig| VOYAGE.map(|section| number(rig, people[1].1, section));
    let before = numbers(&rig);
    let mut burn = Vec::new();
    let cleared = told(&mut rig, &people, &VOYAGE, |rig| {
        let (out, queued) = command(rig, flyer, "+ship/undock stickney");
        assert!(out.contains("Clearance filed for "), "{out}");
        burn = queued;
    });
    let hers = [
        ("port.fleet/hulls", all.clone()),
        ("port.trade/ship", all.clone()),
        ("port.trade/berth", vec!["second", "yard"]),
    ];
    assert_eq!(cleared, hers);
    assert_eq!(numbers(&rig), [before[0] + 1, before[1] + 1, before[2]]);
    assert_eq!(readers(&mut rig, &people, hull), ["flyer"]);

    let _ = told(&mut rig, &people, &VOYAGE, |rig| land_all(rig, &burn));
    let left = told(&mut rig, &people, &VOYAGE, fire_landing);
    let of_flyer = |section| (section, vec!["flyer"]);
    assert_eq!(
        left,
        [
            of_flyer("port.fleet/hulls"),
            of_flyer("port.trade/ship"),
            ("port.trade/berth", vec!["second", "stranger"]),
        ]
    );
    let arrival = rig
        .tw
        .world()
        .module_state::<mush_sim::JourneyBook>()
        .and_then(|book| book.get(hull)?.arrival_at())
        .expect("an arrival");
    let docked = told(&mut rig, &people, &VOYAGE, |rig| {
        let _ = to_ic(rig, arrival);
    });
    let [hulls, ship, _] = hers;
    let berth = ("port.trade/berth", vec!["second", "yard", "far stranger"]);
    assert_eq!(docked, [hulls.clone(), ship.clone(), berth.clone()]);
    assert_eq!(readers(&mut rig, &people, hull), all);

    let taken = told(&mut rig, &people, &VOYAGE, |rig| staff_take(rig, hull));
    assert_eq!(taken, [hulls, ship, berth]);
    assert_eq!(readers(&mut rig, &people, hull), ["flyer"]);
}

/// **A purchase is told to its buyer**, when it is agreed, when the goods land and when it is paid:
/// their open quotes, their money and their hold. Another captain at the same counter is told nothing.
/// Goods in a locker are told to its owner while they stand at its port.
#[test]
fn a_purchase_is_told_to_its_buyer() {
    let mut rig = stocked();
    let (buyer, _) = prospector(&mut rig, "Buyer", 301, "Quiet Finch");
    let (rival, _) = prospector(&mut rig, "Rival", 302, "Grey Tern");
    let walker = pilot(&mut rig, "Walker", 303);
    let opened = format!("@account/open #{}=tacsim.credit", walker.0);
    let _ = run(&mut rig.tw, GOD, &opened);
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    for who in [buyer, rival, walker] {
        teleport(&mut rig.tw, who, exchange);
    }
    let people = [("buyer", buyer), ("rival", rival), ("walker", walker)];
    // What the two paid for their refits settles before anybody is listened to.
    for _ in 0..4 {
        sweep(&mut rig.tw, 31);
    }
    rig.announces = true;
    let money = |who: &'static str| {
        [
            ("port.trade/balance", vec![who]),
            ("port.finance/credit", vec![who]),
        ]
    };
    for (name, who) in people {
        let paid = told(&mut rig, &people, &PURCHASE, |rig| {
            let _ = mint(rig, who);
        });
        assert_eq!(paid, money(name));
    }

    let listing = |rig: &Rig| {
        let house = storefront(rig, "ceres_port", "freeport_exchange");
        let market = rig.tw.world().module_state::<MarketStore>().expect("one");
        market
            .lot_listing_of(mush_inventory::EndpointRef(house), &cid("metals"))
            .expect("the exchange lists metals")
    };
    let accept = |rig: &mut Rig, who: ObjId, expected: Told| {
        let line = format!("+market/quote {}=2", listing(rig));
        let asked = told(rig, &people, &PURCHASE, |rig| {
            let quoted = run(&mut rig.tw, who, &line);
            assert!(quoted.contains("Quote #"), "{quoted}");
        });
        assert_eq!(
            asked,
            expected[..1],
            "a price that was asked for is an order"
        );
        let quote = {
            let market = rig.tw.world().module_state::<MarketStore>().expect("one");
            let who = PrincipalId::Object(who);
            let quotes = market.quotes_of_buyer(&who);
            quotes.map(|quote| quote.id).max().expect("a quote")
        };
        let mut draw = Vec::new();
        let agreed = told(rig, &people, &PURCHASE, |rig| {
            let (out, queued) = command(rig, who, &format!("+market/accept {quote}"));
            assert!(!queued.is_empty(), "{out}");
            draw = queued;
        });
        assert_eq!(agreed, expected);
        draw
    };
    let of_buyer = [
        vec![("port.trade/open_quotes", vec!["buyer"])],
        money("buyer").to_vec(),
    ];
    let draw = accept(&mut rig, buyer, of_buyer.concat());
    let landed = told(&mut rig, &people, &PURCHASE, |rig| land_all(rig, &draw));
    assert_eq!(landed, [("port.trade/ship", vec!["buyer"])]);
    // The sweep settles the contract, and the money that was held is paid.
    let settled = (0..12).find_map(|_| {
        let heard = told(&mut rig, &people, &PURCHASE, |rig| sweep(&mut rig.tw, 31));
        let quotes = |(section, _): &(&str, Vec<&str>)| *section == "port.trade/open_quotes";
        heard.iter().any(quotes).then_some(heard)
    });
    assert_eq!(settled, Some(of_buyer.concat()));

    // Without a ship the goods go into a locker. That there is one now is told too, and once.
    for expected in [vec![("port.trade/locker", vec!["walker"])], Vec::new()] {
        let heard = told(&mut rig, &people, &PURCHASE, |rig| {
            let _ = run(&mut rig.tw, walker, "+locker/open");
        });
        assert_eq!(heard, expected);
    }
    let of_walker = [
        vec![("port.trade/open_quotes", vec!["walker"])],
        money("walker").to_vec(),
    ];
    let draw = accept(&mut rig, walker, of_walker.concat());
    let landed = told(&mut rig, &people, &PURCHASE, |rig| land_all(rig, &draw));
    assert_eq!(landed, [("port.trade/locker", vec!["walker"])]);
    // At another port they read the locker there, and this one is no news.
    let draw = accept(&mut rig, walker, of_walker.concat());
    let abroad = station_room(&rig.tw, "stickney_port", "room.p08_exchange");
    teleport(&mut rig.tw, walker, abroad);
    let _ = run(&mut rig.tw, walker, "+locker/open");
    let landed = told(&mut rig, &people, &PURCHASE, |rig| land_all(rig, &draw));
    assert_eq!(landed, []);
}

/// **A purchase that falls through is told to its buyer too**, who gets the money back that was held.
/// The seller had no quote of their own.
#[test]
fn a_purchase_that_falls_through_is_told_to_its_buyer() {
    let mut rig = stocked();
    let (seller, row) = owner_of_her(&mut rig, "Seller", 301, "Quiet Finch");
    let (buyer, _) = prospector(&mut rig, "Buyer", 302, "Grey Tern");
    hull_resale_ex2::mint(&mut rig, buyer, 100_000_000);
    let listing = hull_resale_ex2::list(&mut rig, seller, ObjId(row.hull));
    let (said, quote) = hull_resale_ex2::quote(&mut rig, buyer, listing);
    let quote = quote.unwrap_or_else(|| panic!("a quote: {said}"));
    let (said, contract) = hull_resale_ex2::accept(&mut rig, buyer, quote);
    let contract = contract.unwrap_or_else(|| panic!("a contract: {said}"));
    let people = [("seller", seller), ("buyer", buyer)];
    let heard = told(&mut rig, &people, &PURCHASE, |rig| {
        let _ = run(&mut rig.tw, GOD, &format!("@contract/cancel #{contract}"));
    });
    let sections = [
        "port.trade/open_quotes",
        "port.trade/balance",
        "port.finance/credit",
    ];
    assert_eq!(heard, sections.map(|section| (section, vec!["buyer"])));
}

/// **A purchase that its buyer cannot pay is told to nobody**, and the seller reads no contract of it:
/// they must not learn that somebody tried.
#[test]
fn a_purchase_that_its_buyer_cannot_pay_is_told_to_nobody() {
    let mut rig = stocked();
    let (seller, row) = owner_of_her(&mut rig, "Seller", 301, "Quiet Finch");
    let (buyer, _) = prospector(&mut rig, "Buyer", 302, "Grey Tern");
    let listing = hull_resale_ex2::list(&mut rig, seller, ObjId(row.hull));
    let (said, quote) = hull_resale_ex2::quote(&mut rig, buyer, listing);
    let quote = quote.unwrap_or_else(|| panic!("a quote: {said}"));
    let feed = tacsim::port_finance_feed::PORT_FINANCE_FEED;
    let asked = json!({ "sections": ["contracts"], "include_terminal_contracts": true });
    let before = pull(&mut rig, seller, feed, asked.clone());
    let people = [("seller", seller), ("buyer", buyer)];
    let sections = [
        "port.trade/open_quotes",
        "port.finance/contracts",
        "port.finance/my_listings",
        "port.finance/my_orders",
    ];
    let heard = told(&mut rig, &people, &sections, |rig| {
        let (said, contract) = hull_resale_ex2::accept(rig, buyer, quote);
        assert!(said.contains(mush_market::CANNOT_COVER), "{said}");
        assert_eq!(contract, None);
    });
    assert_eq!(heard, []);
    let after = pull(&mut rig, seller, feed, asked);
    assert_eq!(after["contracts"], before["contracts"]);
}

/// **A sailing plan is told to its author**, who alone reads it. The hour at which she leaves is in
/// the ship's status line, so the mate is told of that, and a guest aboard of nothing. An order that is
/// refused tells nobody.
#[test]
fn a_sailing_plan_is_told_to_its_author() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    board(&mut rig, captain);
    let (mate, guest) = (
        beside(&mut rig, "Mate", captain),
        beside(&mut rig, "Guest", captain),
    );
    seat(&mut rig, ObjId(row.hull), mate);
    let people = [("captain", captain), ("mate", mate), ("guest", guest)];
    for (order, readers) in [
        ("sell no_such_good all", vec![]),
        ("depart stickney at=+2h", vec!["captain", "mate"]),
        ("buy structural_alloys 5 max=400", vec!["captain"]),
        ("pause", vec!["captain", "mate"]),
    ] {
        let heard = told(&mut rig, &people, &VOYAGE, |rig| {
            let _ = run(&mut rig.tw, captain, &format!("+ship/order {order}"));
        });
        let expected = if readers.is_empty() {
            vec![]
        } else {
            vec![("port.fleet/hulls", readers)]
        };
        assert_eq!(heard, expected, "{order}");
    }
}

/// **A posture is told to the one who commands the ship.** Nobody else reads it, not even a mate or a
/// member of staff who may see her. The word that she holds already is no news.
#[test]
fn a_posture_is_told_to_the_one_who_commands_her() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    board(&mut rig, captain);
    let hull = ObjId(row.hull);
    let [mate, guest, clerk] =
        ["Mate", "Guest", "Clerk"].map(|name| beside(&mut rig, name, captain));
    seat(&mut rig, hull, mate);
    let staff = rig.tw.world_mut().get_mut(clerk).expect("a player");
    staff.powers.insert(mush_core::Powers::SIM_ADMIN);
    let people = [
        ("captain", captain),
        ("mate", mate),
        ("guest", guest),
        ("clerk", clerk),
    ];
    let read = readers(&mut rig, &people, hull);
    assert_eq!(read, ["captain", "mate", "clerk"]);
    for (word, expected) in [
        ("guard", vec!["captain"]),
        ("guard", vec![]),
        ("return", vec!["captain"]),
    ] {
        let heard = told(&mut rig, &people, &["port.fleet/hulls"], |rig| {
            let _ = run(&mut rig.tw, captain, &format!("+ship/posture {word}"));
        });
        let heard: Vec<&str> = heard.into_iter().flat_map(|(_, names)| names).collect();
        assert_eq!(heard, expected, "{word}");
    }
}

/// **A refit is told to whoever reads her class**: her captain, her mate, who is elsewhere and has her in
/// `port.fleet` alone, and a guest aboard, who has her in `port.trade` alone. A captain elsewhere is told nothing, and a refused refit nobody.
/// The feeds' page says that the bay and the rigs are not told, and to ask for them by these two. It names
/// the rigs for the leased rig in her bay, which the refit waits for.
#[test]
fn a_refit_is_told_to_those_who_read_the_ship() {
    let mut rig = stocked();
    let (captain, row) = prospector(&mut rig, "Captain", 301, "Quiet Finch");
    let (stranger, _) = prospector(&mut rig, "Stranger", 302, "Grey Tern");
    let hull = ObjId(row.hull);
    let mate = beside(&mut rig, "Mate", stranger);
    seat(&mut rig, hull, mate);
    let guest = rig.tw.spawn_player("Guest");
    let airlock = ObjId(row.rooms[&crate::driving_rig::cid("airlock")]);
    teleport(&mut rig.tw, guest, airlock);
    let people = [
        ("captain", captain),
        ("mate", mate),
        ("guest", guest),
        ("stranger", stranger),
    ];
    let sections = [
        "port.fleet/hulls",
        "port.trade/ship",
        "port.industry/bay",
        "port.operations/rigs",
    ];
    let mut at = |room: &str, command: &str, said: &str| {
        let room = station_room(&rig.tw, "ceres_port", room);
        teleport(&mut rig.tw, captain, room);
        told(&mut rig, &people, &sections, |rig| {
            let out = run(&mut rig.tw, captain, command);
            assert!(out.contains(said), "{out}");
        })
    };
    let (desk, counter) = ("room.c05_registry", "room.c07_exchange");
    assert_eq!(at(desk, "+coop/refit prospector", "already"), []);
    let rigs = [("port.operations/rigs", vec!["captain"])];
    assert_eq!(at(counter, "+tv/lease go", "leases you"), rigs);
    assert_eq!(at(desk, "+coop/refit standard", "still in the"), []);
    assert_eq!(
        at(counter, "+tv/1 lease return go", "deposit is released"),
        rigs
    );
    let read = [
        ("port.fleet/hulls", vec!["captain", "mate"]),
        ("port.trade/ship", vec!["captain", "guest"]),
    ];
    assert_eq!(at(desk, "+coop/refit standard", "as a standard Dray"), read);
}

/// **A debt for a ship's berth is told to her owner**, when it is made and when it is paid. A mate who
/// may see her reads no debts, and is told nothing. That a debt grows by one more day is not told.
#[test]
fn a_debt_for_her_berth_is_told_to_her_owner() {
    use crate::ex4_charges::{broke_owner, day};

    let mut rig = stocked();
    let (owner, hull, _) = broke_owner(&mut rig);
    let mate = beside(&mut rig, "Mate", owner);
    seat(&mut rig, hull, mate);
    let people = [("owner", owner), ("mate", mate)];
    assert_eq!(readers(&mut rig, &people, hull), ["owner", "mate"]);
    let owed = |rig: &mut Rig, who: ObjId| {
        let asked = json!({ "sections": ["hulls"], "hull_id": hull.to_string() });
        let frame = pull(rig, who, tacsim::port_fleet_feed::PORT_FLEET_FEED, asked);
        frame["hulls"]["rows"][0]["berth_arrears"].clone()
    };
    let hers = [("port.fleet/hulls", vec!["owner"])];
    let hulls = ["port.fleet/hulls"];

    let mut days = 0;
    let made = told(&mut rig, &people, &hulls, |rig| {
        while owed(rig, owner)["total_minor"] == 0 && days < 5 {
            day(rig);
            days += 1;
        }
    });
    assert_eq!(made, hers, "{days} days");
    let first = owed(&mut rig, owner);
    assert_eq!(owed(&mut rig, mate), Value::Null);
    let grown = told(&mut rig, &people, &hulls, day);
    assert_eq!(grown, []);
    let debt = owed(&mut rig, owner);
    assert!(
        debt["total_minor"].as_i64() > first["total_minor"].as_i64(),
        "{debt}"
    );

    hull_resale_ex2::mint(&mut rig, owner, 100_000);
    let paid = told(&mut rig, &people, &hulls, |rig| {
        let said = run(
            &mut rig.tw,
            owner,
            &format!("+debts/pay {}", debt["debts"][0]["debt_id"]),
        );
        assert!(said.contains("paid: "), "{said}");
    });
    assert_eq!(paid, hers);
    assert_eq!(owed(&mut rig, owner)["total_minor"], 0);
    // The next day is paid from her account, and the charge that repeats is in good order again. It is
    // in no row of the ship's.
    let charged = told(&mut rig, &people, &hulls, day);
    assert_eq!(charged, []);
}

/// **A debt for the rent of a locker is told to its owner**, when it is made and when it is paid, since
/// the row of the locker says what is owed. Somebody else in the room is told nothing, and that the debt
/// grows by one more day is not told. Who pays from another port reads no locker of this one there, so it
/// is no news to them.
#[test]
fn a_debt_for_a_locker_is_told_to_its_owner() {
    use crate::ex4_charges::day;

    let of_walker = || vec![("port.trade/locker", vec!["walker"])];
    for (pays_abroad, heard) in [(false, of_walker()), (true, Vec::new())] {
        let mut rig = stocked();
        let walker = crate::ex1b_venue::with_account(&mut rig, "Walker", 41);
        let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
        teleport(&mut rig.tw, walker, exchange);
        let _ = run(&mut rig.tw, walker, "+locker/open");
        let vault = crate::ex1b_venue::locker_vault(&rig, walker).expect("the locker");
        let lot = mush_inventory::LotId(0x10c4);
        seed_pool(&mut rig, vault, "metals", 3, lot);
        crate::driving_rig::set_rate(&mut rig.tw, 24);
        sweep(&mut rig.tw, 60);
        let other = beside(&mut rig, "Other", walker);
        let people = [("walker", walker), ("other", other)];
        let lockers = ["port.trade/locker"];
        let owed = |rig: &mut Rig| {
            let frame = pull(rig, walker, "port.trade", json!({ "sections": ["locker"] }));
            frame["locker"]["arrears_minor"].as_i64().expect("a figure")
        };

        let mut days = 0;
        let made = told(&mut rig, &people, &lockers, |rig| {
            while owed(rig) == 0 && days < 5 {
                day(rig);
                days += 1;
            }
        });
        assert_eq!(made, of_walker(), "{days} days");
        let first = owed(&mut rig);
        assert_eq!(told(&mut rig, &people, &lockers, day), []);
        assert!(owed(&mut rig) > first, "one more day is owed");

        hull_resale_ex2::mint(&mut rig, walker, 100_000);
        if pays_abroad {
            let abroad = station_room(&rig.tw, "stickney_port", "room.p08_exchange");
            teleport(&mut rig.tw, walker, abroad);
        }
        let ns = tacsim::port::berth::locker_namespace("ceres", walker);
        let who = PrincipalId::Object(walker);
        let debts = mush_economy::debts_of(rig.tw.world(), &who, &[&ns]);
        let debt = debts.first().expect("the debt").id.0;
        let paid = told(&mut rig, &people, &lockers, |rig| {
            let said = run(&mut rig.tw, walker, &format!("+debts/pay {debt}"));
            assert!(said.contains("paid: "), "{said}");
        });
        assert_eq!(paid, heard);
        teleport(&mut rig.tw, walker, exchange);
        assert_eq!(owed(&mut rig), 0);
    }
}

/// **The header of an answer carries the numbers of the next `panel.changed` frame** for the sections
/// in it, with the second at which their count began. So does `port.trade` for one that has the list,
/// and the balance, which its header holds, is always among them.
#[test]
fn the_header_carries_the_numbers_of_its_sections() {
    let mut rig = stocked();
    let captain = captain_at_the_exchange(&mut rig);
    let _ = mint(&mut rig, captain);
    let began = mush_core::panel_changes::started_utc(rig.tw.world(), captain);
    assert!(began.is_some_and(|at| at > 0));
    let [fleet, finance, trade] = [
        tacsim::port_fleet_feed::PORT_FLEET_FEED,
        tacsim::port_finance_feed::PORT_FINANCE_FEED,
        tacsim::client_sync::PORT_TRADE_FEED,
    ];
    for (feed, asked, sent) in [
        (fleet, json!([]), &[][..]),
        (fleet, json!(["hulls"]), &["port.fleet/hulls"]),
        (
            finance,
            json!(["credit", "coop"]),
            &["port.finance/credit", "port.finance/coop"],
        ),
        (trade, json!([]), &["port.trade/balance"]),
        (
            trade,
            json!(["ship"]),
            &["port.trade/balance", "port.trade/ship"],
        ),
    ] {
        let frame = pull(&mut rig, captain, feed, json!({ "sections": asked }));
        let numbers = sent
            .iter()
            .map(|section| ((*section).to_owned(), json!(number(&rig, captain, section))));
        let expected: serde_json::Map<String, Value> = numbers.collect();
        assert_eq!(
            frame["revisions"],
            Value::Object(expected),
            "{feed} {asked}"
        );
        assert_eq!(frame["started_utc"], json!(began), "{feed}");
    }
    assert!(number(&rig, captain, "port.trade/balance") > 0);
}

/// The gates of no table: what they are, and the test that holds each to its command, or to who may do
/// it where no command answers.
const HELD_BY_A_TEST: [(&str, &str, &str); 58] = [
    ("port.finance/credit/may_spend", TREASURY, SPENDS),
    ("port.finance/accounts/may_spend", TREASURY, SPENDS),
    ("port.finance/coop/can_buy_out", COOP, DESK),
    ("port.finance/coop/can_release", COOP, DESK),
    ("port.finance/coop_offer/can_enroll", COOP, DESK),
    (
        "port.trade/simulator_history/matches/can_replay",
        "tacsim/tests/domain_arena/cockpit.rs",
        "cl49_the_last_matches_say_which_of_them_sim_replay_shows",
    ),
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
    (
        "port.industry/facilities/works/organizations/may_order",
        "tacsim/tests/domain_economy/port_feed_rules.rs",
        HOUSES,
    ),
    (
        "port.industry/facilities/yard/organizations/may_order",
        "tacsim/tests/domain_economy/port_feed_rules.rs",
        HOUSES,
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
        "port.fleet/hulls/refit/can_refit",
        "tacsim/tests/domain_world/vehicles.rs",
        "sm3a_refit_refuses_under_way_with_cargo_with_provisions_with_a_rig_and_away_from_the_desk",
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
        "port.fleet/unit_grants/can_revoke",
        "tacsim/tests/domain_economy/port_feed_gates_grants.rs",
        "port_feed_gates_match_the_commands",
    ),
    (
        "port.fleet/unit_grants/can_lend",
        "tacsim/tests/domain_economy/port_feed_gates_grants.rs",
        "port_feed_gates_match_the_commands",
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
    (
        "home/homes/can_admit_guest",
        "mush-housing/tests/e5b.rs",
        "every_gate_answers_as_its_command_does",
    ),
    ("atlas.travel/journey/can_cancel", TRAVEL, TRAVEL_GATES),
    (
        "atlas.travel/watch/checkpoints/can_watch",
        TRAVEL,
        TRAVEL_GATES,
    ),
    (
        "atlas.travel/watch/vehicle_here/can_hold",
        TRAVEL,
        TRAVEL_GATES,
    ),
    ("campaign/can_declare", OPERATIONS, OPERATION_GATES),
    ("campaign/operations/can_amend", OPERATIONS, OPERATION_GATES),
    (
        "campaign/operations/can_activate",
        OPERATIONS,
        OPERATION_GATES,
    ),
    ("campaign/operations/can_join", OPERATIONS, OPERATION_GATES),
    (
        "campaign/operations/can_withdraw",
        OPERATIONS,
        OPERATION_GATES,
    ),
    (
        "campaign/operations/can_concede",
        OPERATIONS,
        OPERATION_GATES,
    ),
    ("campaign/operations/can_drop", OPERATIONS, OPERATION_GATES),
    ("campaign/seats/can_accept", SEATS, SEAT_GATES),
    ("campaign/seats/can_activate", SEATS, SEAT_GATES),
    ("campaign/seats/can_leave", SEATS, SEAT_GATES),
    ("campaign/muster/can_lock", SEATS, SEAT_GATES),
    ("build/proposals/can_send_feedback", BUILDER, BUILD_GATES),
    ("build/proposals/can_build", BUILDER, BUILD_GATES),
    ("build/proposals/can_withdraw", BUILDER, BUILD_GATES),
    ("build/proposals/questions/can_answer", BUILDER, BUILD_GATES),
    ("build/places/can_place", BUILDER, BUILD_GATES),
    ("panel.offers/offers/can_accept", MARKS, OFFERS),
];
const HOUSES: &str = "a_facility_says_for_which_organizations_the_reader_may_order";
const MARKS: &str = "tacsim/tests/domain_world/marks.rs";
const OFFERS: &str = "what_is_offered_in_words_stands_as_data_until_it_is_taken";
const COOP: &str = "tacsim/tests/domain_economy/coop.rs";
const DESK: &str = "the_coops_desk_answers_as_its_gates_say";
const TREASURY: &str = "mush-economy/tests/e4b2.rs";
const SPENDS: &str = "cl28c_who_may_spend_from_an_account_is_who_may_pay_from_it";
const WORKS: &str = "tacsim/tests/domain_economy/security_t1b_port.rs";
const PRECHECKS: &str =
    "high51_works_book_prechecks_prevent_object_vault_leaks_and_cap_open_orders";
const BALANCE: &str = "tacsim/tests/domain_economy/ex9_balance.rs";
const MOTHBALLS: &str = "ex9_the_running_cost_follows_the_work_and_an_insolvent_house_mothballs";
const PASSENGERS: &str = "tacsim/tests/domain_world/passengers.rs";
const SHIP: &str = "the_feed_says_which_ship_the_commands_take_and_why_not";
const MINDS: &str = "tacsim/tests/domain_field/mw13_ship_mind.rs";
const SHIP_MIND: &str = "mw13_the_feed_says_what_the_ship_mind_command_does";
const PARTY: &str = "mush-party/tests/e6a_party.rs";
const PARTY_GATES: &str = "every_gate_answers_as_its_command_does";
const TRAVEL: &str = "mush-atlas/tests/travel.rs";
const TRAVEL_GATES: &str = "every_gate_answers_as_its_command_does";
const OPERATIONS: &str = "mush-campaign/tests/e7c9.rs";
const OPERATION_GATES: &str = "every_campaign_gate_answers_as_its_command_does";
const SEATS: &str = "mush-campaign/tests/e7c10.rs";
const SEAT_GATES: &str = "every_seat_gate_answers_as_its_command_does";
const BUILDER: &str = "mush-worldgen/tests/plan.rs";
const BUILD_GATES: &str = "every_build_gate_answers_as_its_command_does";

/// **Every `can_` and `may_` in the clients' samples is held to its command** (doc 53c §3, rule 3): it
/// has a row in exactly one of the tables, and no row is of a gate that no sample shows. A gate that
/// is asked by a test of its own names it, and that test is there.
#[test]
fn every_gate_of_a_sample_is_in_the_table() {
    use crate::gate_names::{name_of, names_in};
    use crate::gate_table::{CORE_SHOP, END_USER, ISIDIS, ORDER, RECIPE, RELAY};
    use std::collections::BTreeSet;

    let works = [
        ("port.industry/orders", ORDER.as_slice()),
        ("port.industry/recipes/yard", &RECIPE),
        ("port.industry/core_shop", &CORE_SHOP),
        ("port.operations/end_user", &END_USER),
        ("port.network", &RELAY),
        ("port.network/isidis_operation", &ISIDIS),
    ];
    let works = works.into_iter().flat_map(|(section, gates)| {
        let gates = gates.iter();
        gates.map(move |(path, act, _)| name_of(section, path, act))
    });

    let bay = crate::bay_gates::GATES.map(|(path, act, _)| name_of("port.industry/bay", path, act));
    let operations =
        crate::operations_gates::GATES.map(|(path, act, ..)| name_of("port.operations", path, act));
    let jobs = crate::port_feed_gates_jobs::GATES
        .map(|(section, _, path, act, _)| name_of("port.jobs", &format!("{section}/{path}"), act));
    let ship = crate::port_feed_gates_ship::GATES.map(|(gate, ..)| gate.to_owned());
    let finance = crate::port_feed_gates_finance::GATES
        .map(|(section, act, _)| name_of("port.finance", section, act));
    let people =
        crate::people_gates::GATES.map(|(section, act, ..)| name_of("port.fleet", section, act));
    let own = HELD_BY_A_TEST.map(|(gate, ..)| gate.to_owned());
    let tables: [(&str, BTreeSet<String>); 8] = [
        ("gate_table.rs", works.collect()),
        ("bay_gates.rs", bay.into()),
        ("operations_gates.rs", operations.into()),
        ("port_feed_gates_jobs.rs", jobs.into()),
        ("port_feed_gates_finance.rs", finance.into()),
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
        // The header names the feed. `port_operations_cab.json` and some others have none, and there the
        // first two words of the file's name do.
        let name = path.file_stem().and_then(|name| name.to_str());
        let words = name.expect("a name").split('_').take(2);
        let feed = match sample["schema"]["id"].as_str() {
            Some(id) => id.to_owned(),
            None => words.collect::<Vec<_>>().join("."),
        };
        names_in(&sample, &feed, &mut shown);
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
