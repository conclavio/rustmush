//! **Doc 48 cut EX.8 — the NPC price rule and the price history** (Q-48-18, -34, -35, -39), over
//! the composed world (`driving`'s rig) at Ceres Freeport, on the Co-op's anti-armour missiles
//! (120 in stock at 1,500 cr; no mill feeds them, so only a purchase moves the pool).
//!
//! - **The step.** A captain buys 40 of the 120. The ask's target is then 1,333‰ (a third short),
//!   and once an IC week the price steps toward it by at most 5% of itself: 1,575, 1,653, ... to
//!   1,999 cr, where it stays. The Co-op's bid, still wanting its whole intake, stays at par.
//! - **The history.** `+market/history` shows a row an IC week, newest first, and keeps 24.
//! - **The throttle.** A house gone delinquent on a debt raises its asks 10% an IC week whatever
//!   its stock, the one exception to the 5% step, and posts and steps no bids.
//!
//! The clock runs at 3,600:1 so an IC week passes in under three real minutes of sweeps.

use mush_economy::{AccountId, Amount};
use mush_market::{MarketId, PriceSide};

use crate::driving_rig::{
    Rig, cid, ic_now, port_map, prospector, run, seed_pool, set_rate, staff_hand, station_room,
    stocked, stocked_tuned, teleport, to_ic,
};
use crate::in5_production::{buy, market, mint, storefront};

const CERES: &str = "ceres_port";
const CERES_EXCHANGE: (&str, &str) = (CERES, "room.c07_exchange");
const STICKNEY_EXCHANGE: (&str, &str) = ("stickney_port", "room.p08_exchange");
const WEEK: i64 = mush_market::PERIOD_IC_SECS;
const MISSILE: &str = "ammo_missile";

fn venue() -> MarketId {
    MarketId::new("ceres").expect("Ceres's venue")
}

fn catalog(good: &str) -> mush_economy::CatalogRef {
    tacsim::port::price::catalog_of_good(&cid(good))
}

/// The Co-op's standing missile ask's price, minor units.
fn missile_ask(rig: &Rig) -> i64 {
    let endpoint = mush_inventory::EndpointRef(storefront(rig, CERES, "coop"));
    let m = market(rig);
    m.lot_listing_of(endpoint, &cid(MISSILE))
        .and_then(|id| m.listing(id))
        .map(|l| l.price.minor())
        .expect("the missile ask")
}

/// The price of `org`'s standing bid for `good`, minor units.
fn standing_bid(rig: &Rig, entry: &str, org: &str, good: &str) -> i64 {
    let row = &port_map(&rig.tw, entry).vendors[&cid(org)].bids[&cid(good)];
    let bid = market(rig).listing(mush_market::ListingId(row.listing));
    bid.expect("the bid").price.minor()
}

/// To a little past the start of the IC week `weeks` after `from`'s.
fn to_week(rig: &mut Rig, from: i64, weeks: i64) {
    let target = (mush_market::period_of(from) + weeks) * WEEK + 3_600;
    let _ = to_ic(rig, target);
}

fn factor(rig: &Rig, good: &str, side: PriceSide) -> Option<(i64, u16)> {
    mush_market::latest_point(rig.tw.world(), &venue(), &catalog(good), side)
        .map(|(p, point)| (p, point.factor_permille))
}

/// The row of `good` in the past prices that `port.finance` gives a reader in `exchange`.
fn past_prices(rig: &mut Rig, (entry, exchange): (&str, &str), good: &str) -> serde_json::Value {
    let exchange = station_room(&rig.tw, entry, exchange);
    let reader = rig.tw.spawn_player(&format!("Reader {good}"));
    teleport(&mut rig.tw, reader, exchange);
    let feed = tacsim::port_finance_feed::PORT_FINANCE_FEED;
    let asked = serde_json::json!({ "sections": ["market_history"], "good": good });
    let shown = crate::support::pull_feed(&mut rig.tw, reader, feed, asked);
    shown["market_history"]["rows"][0].clone()
}

/// The authority `org` of the port `entry` has ten of `good` on the board that it seized, as a customs
/// ruling leaves them (`seized::offer`): what it asks for one.
fn seize(rig: &mut Rig, (entry, org): (&str, &str), good: &str) -> i64 {
    let row = port_map(&rig.tw, entry).orgs[&cid(org)].clone();
    let authority = tacsim::port::seized::SeizingAuthority {
        org: mush_org::OrgId(row.org),
        entry: cid(entry),
        venue: MarketId::new(entry.trim_end_matches("_port")).expect("the venue"),
        account: row.account.map(AccountId),
    };
    let made = staff_hand(rig, |ctx| {
        tacsim::port::seized::ensure_vault(ctx, &authority)
    });
    let vault = made.expect("the authority's vault");
    seed_pool(
        rig,
        vault,
        good,
        10,
        mush_inventory::LotId(0x5e12_0000 + vault.0),
    );
    let price = tacsim::port::seized::price_minor(rig.tw.world(), &cid(good)).expect("a price");
    let vendor = market(rig).vendor_of_org(authority.org).expect("a vendor");
    let line = format!(
        "@market/vendor stock #{}=tacsim:{good} price={price} qty=10 days=7",
        vendor.id
    );
    let said = run(&mut rig.tw, mush_core::GOD, &line);
    let m = market(rig);
    let ask = m.lot_listing_of(mush_inventory::EndpointRef(vault), &cid(good));
    let ask = ask.and_then(|id| m.listing(id)).expect(&said);
    assert!(
        mush_market::is_public_listing(rig.tw.world(), ask),
        "{said}"
    );
    assert_eq!(ask.price.minor(), price, "{said}");
    price
}

/// **An NPC ask moves with stock by at most 5% an IC week, within the band, and the history keeps
/// 24 IC weeks**; a bid still wanting its intake stays at par.
#[test]
fn ex8_a_house_ask_steps_with_its_stock_five_percent_an_ic_week() {
    let mut rig = stocked();
    let (captain, _) = prospector(&mut rig, "Trader", 91, "Price Moth");
    mint(&mut rig, captain);
    set_rate(&mut rig.tw, 3_600);
    assert_eq!(missile_ask(&rig), 150_000, "the authored price at boot");
    buy(&mut rig, captain, CERES, "coop", MISSILE, 40);
    let start = ic_now(&rig.tw);
    let mut last = missile_ask(&rig);
    assert_eq!(last, 150_000, "a purchase moves no price by itself");
    let mut prices = Vec::new();
    for week in 1..=8 {
        to_week(&mut rig, start, week);
        let now = missile_ask(&rig);
        assert!(now >= last, "a scarce ask never falls: {last} then {now}");
        assert!(
            now * 1_000 <= last * 1_050,
            "at most 5% an IC week: {last} then {now}"
        );
        prices.push(now);
        last = now;
    }
    assert_eq!(
        &prices[..2],
        &[157_500, 165_300],
        "5% of itself, an IC week"
    );
    // A third short of its 120, the ask's target is 1,333‰: 1,999 cr, where it stays.
    assert_eq!(*prices.last().expect("prices"), 199_900);
    assert_eq!(
        factor(&rig, MISSILE, PriceSide::Ask).map(|(_, f)| f),
        Some(1_333)
    );
    // The Co-op's parts bid still wants its whole intake: par.
    assert_eq!(
        factor(&rig, "industrial_parts", PriceSide::Bid).map(|(_, f)| f),
        Some(1_000)
    );
    // `+market/history` shows a row an IC week, newest first, within 120 columns.
    let shown = run(
        &mut rig.tw,
        captain,
        "+market/history tacsim:ammo_missile market=ceres",
    );
    assert!(shown.contains("this IC week: ask 1999.00cr"), "{shown}");
    assert!(shown.contains("last IC week: ask"), "{shown}");
    for line in shown.lines() {
        assert!(line.chars().count() <= 120, "over 120 columns: {line}");
    }
    // The window keeps 24 IC weeks.
    for week in 9..=30 {
        to_week(&mut rig, start, week);
    }
    let series =
        mush_market::price_series(rig.tw.world(), &venue(), &catalog(MISSILE)).expect("the series");
    assert_eq!(series.periods.len(), mush_market::HISTORY_PERIODS);
    let now = mush_market::period_of(ic_now(&rig.tw));
    assert_eq!(series.periods.last().map(|p| p.period), Some(now));
    // **B-500**: the feed's latest ask is what the house asks now. Sold out, it has none, though its
    // weeks are recorded as before.
    let shown = past_prices(&mut rig, CERES_EXCHANGE, MISSILE);
    assert_eq!(shown["latest_ask_minor"], 199_900, "{shown}");
    for _ in 0..2 {
        mint(&mut rig, captain);
    }
    buy(&mut rig, captain, CERES, "coop", MISSILE, 80);
    // What the port's authority seized is no house's: the board has it, the past prices have none.
    seize(&mut rig, (CERES, "freeport_registry"), MISSILE);
    to_week(&mut rig, start, 31);
    assert_eq!(
        factor(&rig, MISSILE, PriceSide::Ask).map(|(period, _)| period),
        Some(now + 1)
    );
    let shown = past_prices(&mut rig, CERES_EXCHANGE, &format!("tacsim:{MISSILE}"));
    for key in [
        "latest_ask_minor",
        "latest_ask_factor_permille",
        "ask_delta_minor",
    ] {
        assert!(shown[key].is_null(), "{key}: {shown}");
    }
    // Nor is what the customs at Stickney seized, though the port has them as a vendor: the Kasei mill's
    // ask is the latest, not the lower one beside it.
    let customs = ("stickney_port", "republic_customs");
    let seized = seize(&mut rig, customs, "strategic_ore");
    let shown = past_prices(&mut rig, STICKNEY_EXCHANGE, "strategic_ore");
    assert_eq!(shown["latest_ask_minor"], 85_000, "{shown}");
    assert!(seized < 85_000, "{seized}");
}

/// **B-500**: the feed has the best bid on the board, and neither the factor nor the trend of a week that
/// has another price. Under the live server's moving sky the weeks at Aitken Highport have two: a bid at a
/// steady factor stays as it was posted while its supplier gets farther away, and of two houses that bid
/// for metals the last one is recorded.
#[test]
fn ex8_the_feed_has_the_bid_on_the_board_and_not_the_weeks() {
    let mut rig = stocked_tuned(|cfg| cfg.time.ephemeris.rate = 1_000);
    set_rate(&mut rig.tw, 3_600);
    let start = ic_now(&rig.tw);
    to_week(&mut rig, start, 14);
    let luna = "luna_port";
    for (org, good, bid) in [
        ("habitat_board", "carbon_feedstock", 38_000),
        ("cabeus_works", "metals", 27_000),
    ] {
        assert_eq!(standing_bid(&rig, luna, org, good), bid, "{good}");
        let shown = past_prices(&mut rig, (luna, "room.l07_exchange"), good);
        let week = shown["periods"].as_array().and_then(|weeks| weeks.last());
        let week = week.expect("a week");
        assert_eq!(week["bid_factor_permille"], 1_000, "{shown}");
        assert_ne!(week["bid_minor"], bid, "{shown}");
        assert_eq!(shown["latest_bid_minor"], bid, "{shown}");
        for key in ["latest_bid_factor_permille", "bid_delta_minor"] {
            assert!(shown[key].is_null(), "{key}: {shown}");
        }
    }
}

/// **The throttle is the one exception** (Q-48-39): a house delinquent on a debt raises its asks
/// 10% an IC week whatever its stock, and posts and steps no bids.
#[test]
fn ex8_a_throttled_house_raises_its_asks_ten_percent_an_ic_week() {
    let mut rig = stocked();
    set_rate(&mut rig.tw, 3_600);
    let map = port_map(&rig.tw, CERES);
    let coop = AccountId(map.orgs[&cid("coop")].account.expect("the Co-op's account"));
    let treasury = AccountId(map.treasury.expect("a treasury"));
    // A debt far past the Co-op's capital: unpaid, it goes delinquent at the next sweep.
    staff_hand(&mut rig, |ctx| {
        mush_economy::create_debt(
            ctx,
            coop,
            treasury,
            Amount::from_minor(i64::MAX / 4),
            "tacsim.test.ex8",
        )
        .expect("the debt")
    });
    let start = ic_now(&rig.tw);
    to_week(&mut rig, start, 1);
    // Delinquent from here: what the bid stood at once the throttle bit.
    let bid_before = factor(&rig, "industrial_parts", PriceSide::Bid);
    assert!(
        tacsim::port::price::throttled(rig.tw.world(), mush_org::OrgId(map.orgs[&cid("coop")].org)),
        "the Co-op is delinquent"
    );
    let mut last = missile_ask(&rig);
    for week in 2..=4 {
        to_week(&mut rig, start, week);
        let now = missile_ask(&rig);
        assert!(
            now * 1_000 >= last * 1_095 && now * 1_000 <= last * 1_101,
            "10% an IC week, though its stock is whole: {last} then {now}"
        );
        last = now;
    }
    assert_eq!(
        factor(&rig, "industrial_parts", PriceSide::Bid).map(|(p, _)| p),
        bid_before.map(|(p, _)| p),
        "a throttled house steps no bid"
    );
    // **B-500**: its bid still stands, so the feed has its price, from the week it was last stepped.
    let bid = standing_bid(&rig, CERES, "coop", "industrial_parts");
    let shown = past_prices(&mut rig, CERES_EXCHANGE, "industrial_parts");
    assert_eq!(shown["latest_bid_minor"], bid, "{shown}");
}
