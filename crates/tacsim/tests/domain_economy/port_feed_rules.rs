//! **Who may read what in the port feeds, at a real port** (doc 53a, B-557, B-559): the rules
//! that need a market, a berth and a ship. Those that need none are tested beside each feed.
//!
//! Every frame here is the engine's answer to a client's query. **Seeds**: the extra listings and
//! price records, loaded as the market loads its records at a boot; the seats aboard.

use mush_core::{GOD, ObjId};
use mush_economy::Amount;
use mush_market::{
    ListingId, MarketId, MarketStore, MarketVisibility, PricePeriod, PriceSeries, SidePoint,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::driving_rig::{Rig, board, prospector, station_room, stocked};

fn pull(rig: &mut Rig, who: ObjId, feed: &'static str, args: Value) -> Value {
    crate::support::pull_feed(&mut rig.tw, who, feed, args)
}

fn finance(rig: &mut Rig, who: ObjId) -> Value {
    pull(
        rig,
        who,
        tacsim::port_finance_feed::PORT_FINANCE_FEED,
        json!({}),
    )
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

/// A private offer is in the order book of its seller, of the one it is made to and of staff. For
/// anybody else no price, depth or count tells of it. And the lists of the market have their caps.
#[test]
fn a_private_listing_is_in_nobody_elses_order_book() {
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

    // The market's own records and some more, loaded as at a boot.
    let market = rig.tw.world().module_state::<MarketStore>().expect("one");
    let ceres = MarketId::new("ceres").expect("a market");
    let ask = market
        .live_listings()
        .find(|l| {
            l.market == ceres
                && l.catalog.code == "metals"
                && !l.source.is_wanted()
                && l.visibility == MarketVisibility::Public
        })
        .cloned()
        .expect("the public ask");
    let mut listings: Vec<_> = market.live_listings().cloned().collect();
    let mut kv: Vec<(SmolStr, Value)> = market
        .entries()
        .map(|entry| {
            (
                mush_market::catalog_key(entry.pack.as_str(), entry.catalog.code.as_str()),
                serde_json::to_value(entry).expect("an entry"),
            )
        })
        .collect();
    let mut private = ask.clone();
    private.id = ListingId(900_001);
    private.price = Amount::from_minor(777);
    private.visibility = MarketVisibility::Hidden;
    private.seller = PrincipalId::Object(seller);
    private.private_to = Some(PrincipalId::Object(buyer));
    listings.push(private);
    for n in 0..70_u32 {
        // Twenty prices of one good, and fifty goods more than a frame carries.
        let mut more = ask.clone();
        more.id = ListingId(900_100 + u64::from(n));
        more.price = Amount::from_minor(1_000_000 + i64::from(n));
        if n >= 20 {
            more.catalog.code = SmolStr::new(format!("test_good_{n}"));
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
    kv.extend(listings.iter().map(|l| {
        (
            mush_market::listing_key(l.id),
            serde_json::to_value(l).expect("a listing"),
        )
    }));
    let loaded = mush_market::load(&kv);
    *rig.tw
        .world_mut()
        .module_state_mut::<MarketStore>()
        .expect("the market") = loaded;

    let prices = public.0.len() as u64;
    let shown = finance(&mut rig, other);
    let (seen, total) = asks(&shown, "metals");
    assert_eq!(total, prices + 20, "the public asks alone are counted");
    assert_eq!(seen.len(), 12);
    assert_eq!(book(&shown, "metals")["asks"]["truncated"], true);
    assert!(!seen.contains(&777), "{seen:?}");
    for who in [seller, buyer, GOD] {
        rig.tw.world_mut().move_to(who, exchange).expect("a room");
        let (seen, total) = asks(&finance(&mut rig, who), "metals");
        assert_eq!(seen.first(), Some(&777), "to #{}", who.0);
        assert_eq!(total, prices + 21);
    }
    for list in ["order_depth", "market_history"] {
        let list = &shown[list];
        assert_eq!(list["rows"].as_array().map(Vec::len), Some(64));
        assert!(list["total"].as_u64() > Some(64), "{}", list["total"]);
        assert_eq!(list["truncated"], true);
    }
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
        let asked = json!({ "hull_id": hull.to_string() });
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
            json!({}),
        );
        assert_eq!(industry["bay"]["total"], u64::from(reads), "{industry}");
        if !reads {
            for frame in [&fleet, &industry] {
                assert!(!frame.to_string().contains("Quiet Finch"), "{frame}");
            }
        }
    }
}
