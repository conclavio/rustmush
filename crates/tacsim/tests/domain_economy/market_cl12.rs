//! **Doc 53 cut CL.12, the server's half: prices, quantities and costs that say what they are.**
//!
//! - B-041 (Q-53-10): a bulletin row says how much its best price buys, and the bulletin is the only
//!   view of another port's board.
//! - B-040 (Q-53-11): what goods cost is a person's own figure, true after a delivery, a move to a
//!   locker, a burn and a new captain.
//! - B-223: a stowage row says how much of it `@inv/move` can take.

use mush_core::ObjId;
use mush_economy::VaultId;
use mush_inventory::LotId;
use serde_json::{Value, json};

use crate::driving_rig::{
    HullRow, Rig, cid, drain, file_and_launch, fire, hold_pool, hold_vault_of, land_all,
    land_quietly, port_map, reboot_editing, run, seed_hold, seed_pool, station_room, stocked,
    sweep, teleport,
};
use crate::hull_resale_ex2::{captain, exchange, mint, owner_of_her};

const METALS: &str = "metals";

fn trade(rig: &mut Rig, who: ObjId) -> Value {
    crate::support::pull_feed(
        &mut rig.tw,
        who,
        tacsim::client_sync::PORT_TRADE_FEED,
        json!({}),
    )
}

/// The row for `good` in `rows`.
fn row_of<'a>(rows: &'a Value, good: &str) -> Option<&'a Value> {
    rows.as_array()?.iter().find(|row| row["good"] == good)
}

/// Buy `qty` of `good` at Ceres into the buyer's docked hold and let the deal settle; the unit
/// price paid, minor units.
fn buy(rig: &mut Rig, who: ObjId, good: &str, qty: u64) -> i64 {
    let price = order(rig, who, good, qty);
    settle(rig);
    price
}

/// [`buy`], the deal struck and nothing landed.
fn order(rig: &mut Rig, who: ObjId, good: &str, qty: u64) -> i64 {
    let frame = trade(rig, who);
    let ask = frame["listings"]
        .as_array()
        .and_then(|rows| {
            rows.iter().find(|row| {
                row["side"] == "ask"
                    && row["good"] == good
                    && row["available_qty"].as_u64() >= Some(qty)
            })
        })
        .unwrap_or_else(|| panic!("an ask for {qty} {good}: {frame}"));
    let (id, price) = (
        ask["id"].as_u64().expect("its id"),
        ask["unit_price_minor"].as_i64().expect("its price"),
    );
    let max = price * i64::try_from(qty).expect("a small order");
    let out = run(
        &mut rig.tw,
        who,
        &format!("+market/buy #{id}={qty} go max={max}"),
    );
    assert!(
        out.contains("Agreed") || out.contains("Contract #"),
        "{out}"
    );
    price
}

/// Land what is queued and let the port, the market and the economy tick.
fn settle(rig: &mut Rig) {
    for _ in 0..6 {
        let queued = drain(&mut rig.tw);
        land_quietly(rig, &queued);
        sweep(&mut rig.tw, 65);
    }
}

/// `@inv/move` as `who`, landed, and one port tick after it.
fn move_goods(rig: &mut Rig, who: ObjId, from: VaultId, to: VaultId, good: &str, n: u64) {
    let out = run(
        &mut rig.tw,
        who,
        &format!("@inv/move {}/{good}:{n}={}", from.0, to.0),
    );
    let queued = drain(&mut rig.tw);
    assert_eq!(queued.len(), 1, "{out}");
    land_all(rig, &queued);
    let (_, queued) = fire(rig);
    land_quietly(rig, &queued);
}

/// What `row` says its goods cost: the source, the average and the total.
fn cost(row: Option<&Value>) -> (String, Option<i64>, Option<i64>) {
    let row = row.expect("the good's row");
    (
        row["cost_source"].as_str().expect("a source").to_owned(),
        row["avg_cost_minor"].as_i64(),
        row["total_cost_minor"].as_i64(),
    )
}

fn known(rig: &Rig, who: ObjId, vault: VaultId, good: &str) -> Option<u64> {
    crate::driving_rig::store(&rig.tw)
        .cost_basis()
        .get(who, vault.0, good)
        .map(|row| row.qty)
}

/// An owner with money, at the Ceres exchange with a locker open.
fn owner_with_a_locker(
    rig: &mut Rig,
    name: &str,
    seed: i64,
    hull: &str,
) -> (ObjId, HullRow, VaultId) {
    let (owner, row) = owner_of_her(rig, name, seed, hull);
    mint(rig, owner, 10_000_000);
    exchange(rig, owner);
    let out = run(&mut rig.tw, owner, "+locker/open");
    let venue = mush_market::MarketId::new("ceres").expect("Ceres");
    let locker = tacsim::port::locker::locker_of(rig.tw.world(), owner, &venue)
        .map(|l| VaultId(l.vault))
        .unwrap_or_else(|| panic!("a locker: {out}"));
    (owner, row, locker)
}

/// **B-040: the cost goes with the goods to the locker, and leaves with a delivery.** Four tonnes
/// bought; three moved to the owner's locker keep their price there. The last goes into a house's
/// stores by another hand: goods put aboard afterwards cost nobody anything, and the next purchase
/// is counted alone.
#[test]
fn b040_a_cost_follows_a_locker_move_and_leaves_with_a_delivery() {
    let mut rig = stocked();
    let (owner, row, locker) = owner_with_a_locker(&mut rig, "Thrift", 91, "Penny Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    let price = buy(&mut rig, owner, METALS, 4);
    let frame = trade(&mut rig, owner);
    assert_eq!(
        cost(row_of(&frame["ship"]["stowage"]["items"], METALS)),
        ("purchased".into(), Some(price), Some(price * 4))
    );

    move_goods(&mut rig, owner, hold, locker, METALS, 3);
    let frame = trade(&mut rig, owner);
    assert_eq!(
        cost(row_of(&frame["locker"]["items"], METALS)),
        ("purchased".into(), Some(price), Some(price * 3)),
        "the locker's three keep their price"
    );
    assert_eq!(
        cost(row_of(&frame["ship"]["stowage"]["items"], METALS)),
        ("purchased".into(), Some(price), Some(price))
    );

    let stores = VaultId(port_map(&rig.tw, "ceres_port").vendors[&cid("freeport_exchange")].vault);
    move_goods(&mut rig, mush_core::GOD, hold, stores, METALS, 1);
    assert_eq!(known(&rig, owner, hold, METALS), None, "delivered");
    seed_hold(&mut rig, &row, METALS, 5, 0xc112);
    let frame = trade(&mut rig, owner);
    assert_eq!(
        cost(row_of(&frame["ship"]["stowage"]["items"], METALS)),
        ("unknown".into(), None, None),
        "nobody paid for these"
    );
    let price = buy(&mut rig, owner, METALS, 2);
    assert_eq!(known(&rig, owner, hold, METALS), Some(2), "at {price}");
}

/// **B-040: a move made before a purchase settles carries its cost.** Two tonnes are aboard and
/// paid for; two more are bought and land, and two go to the locker at once. The deal settles a
/// minute or more later: all four still have their price.
#[test]
fn b040_a_move_before_the_deal_settles_keeps_both_costs() {
    let mut rig = stocked();
    let (owner, row, locker) = owner_with_a_locker(&mut rig, "Swift", 98, "Quick Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    let first = buy(&mut rig, owner, METALS, 2);
    let second = order(&mut rig, owner, METALS, 2);
    let queued = drain(&mut rig.tw);
    land_all(&mut rig, &queued);
    assert_eq!(hold_pool(&mut rig.tw, hold, METALS), 4, "landed");
    let frame = trade(&mut rig, owner);
    assert_eq!(
        cost(row_of(&frame["ship"]["stowage"]["items"], METALS)),
        ("unknown".into(), None, None),
        "the price of two is not the price of four"
    );
    move_goods(&mut rig, owner, hold, locker, METALS, 2);
    assert_eq!(known(&rig, owner, hold, METALS), Some(2), "not settled yet");
    assert_eq!(known(&rig, owner, locker, METALS), None);
    settle(&mut rig);
    let frame = trade(&mut rig, owner);
    assert_eq!(
        cost(row_of(&frame["locker"]["items"], METALS)),
        ("purchased".into(), Some(first), Some(first * 2))
    );
    assert_eq!(
        cost(row_of(&frame["ship"]["stowage"]["items"], METALS)),
        ("purchased".into(), Some(second), Some(second * 2))
    );
}

/// **B-040: a burn takes its cost with it.** Reaction mass is bought, a passage burns most of it,
/// and what is left is all that still has a price.
#[test]
fn b040_a_burn_takes_its_cost_with_it() {
    let mut rig = stocked();
    let (pilot, row) = captain(&mut rig, "Burner", 92, "Hot Tern");
    mint(&mut rig, pilot, 10_000_000);
    exchange(&mut rig, pilot);
    let hold = hold_vault_of(&rig.tw, &row);
    let price = buy(&mut rig, pilot, "propellant", 55);
    seed_hold(&mut rig, &row, "provisions", 60, 0xc113);
    assert_eq!(known(&rig, pilot, hold, "propellant"), Some(55));

    crate::driving_rig::board(&mut rig, pilot);
    let _ = file_and_launch(&mut rig, pilot, ObjId(row.hull), "+ship/undock stickney");
    let (_, queued) = fire(&mut rig);
    land_quietly(&mut rig, &queued);
    let left = hold_pool(&mut rig.tw, hold, "propellant");
    assert!(left < 55, "the departure burned some: {left}");
    let basis = crate::driving_rig::store(&rig.tw)
        .cost_basis()
        .get(pilot, hold.0, "propellant")
        .cloned();
    match basis {
        Some(basis) => assert_eq!((basis.qty, basis.avg_unit_minor()), (left, price)),
        None => assert_eq!(left, 0),
    }
}

/// **B-040: a cost is its payer's own.** The hull changes hands with the cargo aboard; the new
/// captain is told the cost is unknown, not what the last one paid. Ore is told the same way: nobody
/// is known to have mined what lies in this locker.
#[test]
fn b040_a_new_captain_never_reads_the_last_ones_prices() {
    let mut rig = stocked();
    let (first, row, locker) = owner_with_a_locker(&mut rig, "First", 93, "Handover");
    let _ = buy(&mut rig, first, METALS, 2);
    seed_pool(&mut rig, locker, "strategic_ore", 3, LotId(0xc117));
    let frame = trade(&mut rig, first);
    let ore = row_of(&frame["locker"]["items"], "strategic_ore");
    assert_eq!(cost(ore), ("unknown".into(), None, None), "nobody mined it");
    let second = crate::driving_rig::pilot(&mut rig, "Second", 94);
    let hull = ObjId(row.hull);
    let out = run(
        &mut rig.tw,
        mush_core::GOD,
        &format!("@asset/transfer #{}=#{}", hull.0, second.0),
    );
    assert_eq!(
        crate::hull_resale_ex2::title(&rig, hull),
        Some(mush_org::PrincipalId::Object(second)),
        "{out}"
    );
    let gallery = station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    teleport(&mut rig.tw, second, gallery);
    let frame = trade(&mut rig, second);
    let metals = row_of(&frame["ship"]["stowage"]["items"], METALS);
    assert_eq!(metals.expect("the cargo")["qty"], 2);
    assert_eq!(cost(metals), ("unknown".into(), None, None));
}

/// **B-223: a row says how much of it one `@inv/move` can take.** Five loose tonnes and a sealed
/// lot of two make seven aboard; five can be moved, and asking for all seven moves nothing.
#[test]
fn b223_a_stowage_row_says_how_much_can_be_moved() {
    let mut rig = stocked();
    let (owner, row, locker) = owner_with_a_locker(&mut rig, "Stower", 95, "Loose Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    seed_hold(&mut rig, &row, METALS, 5, 0xc114);
    crate::driving_rig::seed_lot(&mut rig, hold, METALS, 2, LotId(0xc115));
    let frame = trade(&mut rig, owner);
    let metals = row_of(&frame["ship"]["stowage"]["items"], METALS).expect("the metals");
    assert_eq!(
        (&metals["qty"], &metals["movable_qty"]),
        (&json!(7), &json!(5))
    );

    let out = run(
        &mut rig.tw,
        owner,
        &format!("@inv/move {}/{METALS}:7={}", hold.0, locker.0),
    );
    let queued = drain(&mut rig.tw);
    land_quietly(&mut rig, &queued);
    assert_eq!(hold_pool(&mut rig.tw, locker, METALS), 0, "{out}");
    move_goods(&mut rig, owner, hold, locker, METALS, 5);
    let frame = trade(&mut rig, owner);
    let left = row_of(&frame["ship"]["stowage"]["items"], METALS).expect("the lot");
    assert_eq!((&left["qty"], &left["movable_qty"]), (&json!(2), &json!(0)));
    let stored = row_of(&frame["locker"]["items"], METALS).expect("the locker's metals");
    assert_eq!(
        (&stored["qty"], &stored["movable_qty"]),
        (&json!(5), &json!(5))
    );
}

/// **A hold row says what this port pays for it, on whatever page of the board that bid is** (playtest of
/// 2026-12-27: the bid for metal ore is the oldest listing of Ceres). It is the best bid that the reader
/// may sell into: not their own, not one offered to somebody else, not one that the law of the port
/// refuses them. A change of it is told to those who read it. What stays aboard says why.
#[test]
fn a_hold_row_has_the_best_bid_of_the_port_for_its_reader() {
    let mut rig = stocked();
    let (miner, charter) = crate::driving_rig::prospector(&mut rig, "Miner", 121, "Full Hold");
    let (other, theirs, stores) = owner_with_a_locker(&mut rig, "Bidder", 122, "Own Tern");
    mint(&mut rig, miner, 10_000_000);
    exchange(&mut rig, miner);
    for (good, tonnes, lot) in [
        ("metal_ore", 51, 0xc121),
        (METALS, 3, 0xc122),
        ("strategic_ore", 2, 0xc123),
    ] {
        seed_hold(&mut rig, &charter, good, tonnes, lot);
    }
    seed_hold(&mut rig, &theirs, METALS, 2, 0xc124);
    let bid_here = |rig: &mut Rig, who: ObjId, good: &str| {
        let frame = trade(rig, who);
        let row = row_of(&frame["ship"]["stowage"]["items"], good);
        let row = row.unwrap_or_else(|| panic!("no {good}: {}", frame["ship"]));
        row["bid_here"].clone()
    };
    let house = bid_here(&mut rig, miner, "metal_ore");
    let listing = house["listing"].clone();
    assert_eq!(
        house,
        json!({
            "can_sell": true,
            "sell_blocked_text": null,
            "sell_waits": false,
            "listing": listing,
            "party": "house",
            "unit_price_minor": 7_000,
            "price_text": "70.00cr",
            "qty": 240,
            "net_unit_minor": 7_000,
        })
    );
    let frame = trade(&mut rig, miner);
    assert!(frame["next_after"].is_u64(), "the board has a second page");
    let page = frame["listings"].as_array().expect("a page");
    assert!(
        page.iter().all(|row| row["id"] != listing),
        "the bid is on it"
    );
    assert_eq!(
        bid_here(&mut rig, miner, METALS),
        Value::Null,
        "none buys it"
    );
    let restricted = bid_here(&mut rig, miner, "strategic_ore");
    assert_eq!(restricted, Value::Null, "the law refuses the sale");
    let stowage = &frame["ship"]["stowage"];
    assert_eq!(
        stowage["stays_aboard"],
        tacsim::port::market::MOVE_CHARTER_CARGO
    );
    let owned = trade(&mut rig, other);
    assert_eq!(owned["ship"]["stowage"]["stays_aboard"], Value::Null);

    // ---- bids of a person: who may sell into one has it, and hears of it ----
    let told = |rig: &mut Rig, who: ObjId, line: &str| {
        let number = |rig: &Rig| {
            let w = rig.tw.world();
            mush_core::panel_changes::revision(w, miner, "port.trade/ship")
        };
        let before = number(rig);
        let out = run(&mut rig.tw, who, line);
        let queued = drain(&mut rig.tw);
        land_quietly(rig, &queued);
        (number(rig) > before, out)
    };
    let bid = |price: u64, more: &str| {
        let into = stores.0;
        format!("+market/bid tacsim:metal_ore qty=5 price={price} into={into}{more}")
    };
    let third = crate::driving_rig::pilot(&mut rig, "Third", 123);
    let secret = told(&mut rig, other, &bid(50_000, &format!(" to=#{}", third.0)));
    assert!(
        secret.1.contains("is held from your account"),
        "{}",
        secret.1
    );
    assert!(!secret.0, "a private bid is not told to others");
    assert_eq!(bid_here(&mut rig, miner, "metal_ore"), house);
    let id = secret.1.split_once('#').and_then(|(_, rest)| {
        let end = rest.find(|c: char| !c.is_ascii_digit())?;
        rest.get(..end)
    });
    let withdraw = format!("+market/withdraw {}", id.expect("its number"));
    let gone = told(&mut rig, other, &withdraw);
    assert!(gone.1.contains("Withdrew bid"), "{}", gone.1);
    assert!(!gone.0, "nor that it is gone");
    let open = told(&mut rig, other, &bid(9_000, ""));
    assert!(open.0, "{}", open.1);
    let best = bid_here(&mut rig, miner, "metal_ore");
    assert_eq!(
        (
            &best["unit_price_minor"],
            &best["net_unit_minor"],
            &best["qty"],
            &best["party"]
        ),
        (&json!(9_000), &json!(8_640), &json!(5), &json!("person")),
        "after the cut and the levy of the port"
    );
    let into = stores.0;
    let metals = format!("+market/bid tacsim:{METALS} qty=5 price=9000 into={into}");
    let (_, out) = told(&mut rig, other, &metals);
    assert!(out.contains("is held from your account"), "{out}");
    assert_eq!(bid_here(&mut rig, miner, METALS)["qty"], 5);
    let own = bid_here(&mut rig, other, METALS);
    assert_eq!(own, Value::Null, "never a bid of their own");

    let sold = told(
        &mut rig,
        miner,
        &format!("+market/sell {}=all", best["listing"]),
    );
    assert!(sold.0, "{}", sold.1);
    assert_eq!(
        bid_here(&mut rig, miner, "metal_ore"),
        house,
        "that one is full"
    );
    crate::driving_rig::board(&mut rig, miner);
    let aboard = bid_here(&mut rig, miner, "metal_ore");
    assert_eq!(aboard, Value::Null, "nobody trades from aboard");
}

/// **A locker row says how much of it is sold and still lies there**, as a hold row does. All 4 t go out of
/// the locker into a person's bid, beside a docked hold with 3 t of the same good, which keeps its own.
/// Until the hand-over the row has `qty` 4 and `handing_over_qty` 4, and a second sale is refused.
#[test]
fn a_locker_row_says_what_is_sold_and_still_lies_there() {
    let mut rig = stocked();
    let (seller, row, locker) = owner_with_a_locker(&mut rig, "Seller", 128, "Own Gull");
    let (buyer, _, stores) = owner_with_a_locker(&mut rig, "Bidder", 129, "Other Gull");
    seed_pool(&mut rig, locker, METALS, 4, LotId(0xc281));
    seed_hold(&mut rig, &row, METALS, 3, 0xc282);
    let row_in = |rig: &mut Rig, hold: bool| {
        let frame = trade(rig, seller);
        let items = if hold {
            &frame["ship"]["stowage"]["items"]
        } else {
            &frame["locker"]["items"]
        };
        row_of(items, METALS).cloned()
    };
    let before = row_in(&mut rig, false).expect("the locker's metals");
    assert_eq!(before["handing_over_qty"], 0, "{before}");

    let bid = format!(
        "+market/bid tacsim:{METALS} qty=9 price=9000 into={}",
        stores.0
    );
    let out = run(&mut rig.tw, buyer, &bid);
    assert!(out.contains("is held from your account"), "{out}");
    let queued = drain(&mut rig.tw);
    land_all(&mut rig, &queued);
    let market = rig.tw.world().module_state::<mush_market::MarketStore>();
    let bid = market
        .and_then(|m| {
            m.personal_listings_of(&mush_org::PrincipalId::Object(buyer))
                .find(|l| l.source.is_wanted())
                .map(|l| l.id)
        })
        .expect("the bid");
    let line = format!("+market/sell {}=all from={}", bid.0, locker.0);
    let out = run(&mut rig.tw, seller, &line);
    assert!(out.contains("Sold "), "{out}");
    let sold = row_in(&mut rig, false).expect("they still lie there");
    assert_eq!(
        (&sold["qty"], &sold["handing_over_qty"]),
        (&json!(4), &json!(4))
    );
    let aboard = row_in(&mut rig, true).expect("the hold's metals");
    assert_eq!(aboard["handing_over_qty"], 0, "the hold sold nothing");
    let again = run(&mut rig.tw, seller, &line);
    assert!(!again.contains("Sold "), "{again}");

    settle(&mut rig);
    assert_eq!(row_in(&mut rig, false), None, "and then they are gone");
}

/// **`accepts` of the hold says which goods have a place aboard at all.** The hold of a Dray takes no ore: the
/// server moves none out of the locker into it, and takes the metals beside it. A Dray-P takes both.
#[test]
fn the_hold_says_which_goods_have_a_place_aboard() {
    let mut rig = stocked();
    let (owner, row, locker) = owner_with_a_locker(&mut rig, "Stower", 133, "Dry Gull");
    let hold = hold_vault_of(&rig.tw, &row);
    seed_pool(&mut rig, locker, "metal_ore", 4, LotId(0xc331));
    seed_pool(&mut rig, locker, METALS, 3, LotId(0xc332));
    let frame = trade(&mut rig, owner);
    assert_eq!(
        frame["ship"]["stowage"]["accepts"],
        json!(["stow.bulk", "stow.propellant", "stow.provisions"])
    );
    let ore = row_of(&frame["locker"]["items"], "metal_ore").expect("the ore");
    assert_eq!(ore["stowage"], "stow.ore");
    for (good, arrives) in [("metal_ore", 0), (METALS, 3)] {
        let line = format!("@inv/move {}/{good}:3={}", locker.0, hold.0);
        let out = run(&mut rig.tw, owner, &line);
        let queued = drain(&mut rig.tw);
        land_quietly(&mut rig, &queued);
        assert_eq!(hold_pool(&mut rig.tw, hold, good), arrives, "{good}: {out}");
    }
    let (miner, _) = crate::driving_rig::prospector(&mut rig, "Miner", 134, "Ore Gull");
    assert_eq!(
        trade(&mut rig, miner)["ship"]["stowage"]["accepts"],
        json!([
            "stow.bulk",
            "stow.ore",
            "stow.propellant",
            "stow.provisions"
        ])
    );
}

/// **A part in the hold has only a bid that takes it.** A port's house takes no worn part, a person's bid
/// takes every one. Of two sound ones a sale takes one, and `=all` sells that one.
#[test]
fn a_part_in_the_hold_has_only_a_bid_that_takes_it() {
    use mush_tactics::field_ops::{ComponentCondition, ProvenanceLegalityStatus};
    use tacsim::port::bay_work::{INTACT_GRADE, WORN_GRADE};
    const WORN: &str = "tacsim.part.sensor.thermal_mk1";
    const SOUND: &str = "tacsim.part.sensor.visual_mk1";

    let mut rig = stocked();
    let (seller, row, _) = owner_with_a_locker(&mut rig, "Seller", 124, "Parts Tern");
    let (other, _, stores) = owner_with_a_locker(&mut rig, "Bidder", 125, "Spare Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    let intact = (ComponentCondition::Intact, INTACT_GRADE);
    for (good, lot, state) in [
        (WORN, 0xc131, (ComponentCondition::Damaged, WORN_GRADE)),
        (SOUND, 0xc132, intact),
        (SOUND, 0xc133, intact),
    ] {
        let clean = ProvenanceLegalityStatus::CleanTitle;
        crate::driving_rig::seed_part_at(&mut rig, hold, good, LotId(lot), state, clean);
    }
    let bid_here = |rig: &mut Rig, good: &str| {
        let frame = trade(rig, seller);
        let row = row_of(&frame["ship"]["stowage"]["items"], good);
        row.map(|row| row["bid_here"].clone())
    };
    let house = |rig: &Rig, good: &str| {
        let occator = &port_map(&rig.tw, "ceres_port").vendors[&cid("occator")];
        occator.bids[&cid(good)].listing
    };
    assert_eq!(bid_here(&mut rig, WORN), Some(Value::Null), "a worn part");
    let into = stores.0;
    let bid = format!("+market/bid tacsim:{WORN} qty=1 price=100 into={into}");
    let out = run(&mut rig.tw, other, &bid);
    settle(&mut rig);
    let theirs = bid_here(&mut rig, WORN).expect("the worn part");
    assert_eq!(theirs["unit_price_minor"], 100, "{out}");
    assert_ne!(theirs["listing"], house(&rig, WORN));

    let sound = bid_here(&mut rig, SOUND).expect("the sound parts");
    let listing = house(&rig, SOUND);
    assert_eq!(
        (&sound["listing"], &sound["qty"]),
        (&json!(listing), &json!(1))
    );
    let out = run(&mut rig.tw, seller, &format!("+market/sell {listing}=all"));
    assert!(out.contains("Sold 1 "), "{out}");
    settle(&mut rig);
    let frame = trade(&mut rig, seller);
    let left = row_of(&frame["ship"]["stowage"]["items"], SOUND);
    assert_eq!(left.map(|row| &row["qty"]), Some(&json!(1)));
}

/// One tonne of metals is posted at Ceres far under the house's price, and a new bulletin comes
/// out. Its seller, a captain at Stickney, and Ceres' metals row as that captain's feed has it.
fn undercut(rig: &mut Rig) -> (ObjId, ObjId, Value) {
    let (seller, row, _) = owner_with_a_locker(rig, "Undercut", 96, "Cheap Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    crate::driving_rig::seed_lot(rig, hold, METALS, 1, LotId(0xc116));
    let said = run(
        &mut rig.tw,
        seller,
        &format!("+market/post {} price=700", LotId(0xc116)),
    );
    assert!(said.contains("Listed for sale as #"), "{said}");
    settle(rig);
    sweep(&mut rig.tw, 86_400 + 65);

    let away = crate::driving_rig::pilot(rig, "Away", 97);
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, away, gallery);
    let frame = trade(rig, away);
    let ceres = frame["market_bulletins"]["by_good"][METALS]
        .as_array()
        .and_then(|rows| rows.iter().find(|row| row["venue"] == "ceres"))
        .unwrap_or_else(|| panic!("Ceres metals: {frame}"))
        .clone();
    (seller, away, ceres)
}

/// **B-041: one cheap unit does not price a port.** The row says its best price buys one, and how
/// much is on offer in all.
#[test]
fn b041_a_bulletin_row_says_how_much_its_best_price_buys() {
    let mut rig = stocked();
    let (_, _, ceres) = undercut(&mut rig);
    assert_eq!(ceres["best_ask_minor"], 700);
    assert_eq!(ceres["best_ask_qty"], 1, "one unit at that price");
    let in_all = ceres["ask_qty"].as_u64().expect("the total");
    assert!(
        in_all > 1,
        "the house's stock counts in the total: {in_all}"
    );
}

/// **B-429: a day has one bulletin.** A day opens with a house good sold out. The house is restocked
/// within the day, and the bulletin says so on the next one. So also in a world whose saved bulletin
/// says that the first stocking still runs, as an older server saved it at such a sell-out.
#[test]
fn b429_a_restock_within_the_day_leaves_the_bulletin_alone() {
    const MISSILE: &str = "ammo_missile";
    let mut rig = stocked();
    settle(&mut rig);
    let board = |rig: &Rig| crate::driving_rig::store(&rig.tw).market_bulletin().clone();
    let priced = |rig: &Rig| {
        let board = board(rig);
        let mut rows = board.entries.iter();
        rows.any(|row| row.venue == "ceres" && row.good == MISSILE && row.best_ask_minor.is_some())
    };
    assert!(board(&rig).bootstrap_complete && priced(&rig));

    let (buyer, _) = captain(&mut rig, "Broker", 98, "Last Round");
    mint(&mut rig, buyer, 20_000_000);
    exchange(&mut rig, buyer);
    let shelves = port_map(&rig.tw, "ceres_port").vendors.into_values();
    let shelf = shelves
        .map(|vendor| VaultId(vendor.vault))
        .find(|vault| hold_pool(&mut rig.tw, *vault, MISSILE) > 0)
        .expect("the house's shelf");
    let all = hold_pool(&mut rig.tw, shelf, MISSILE);
    buy(&mut rig, buyer, MISSILE, all);
    let saved = tacsim::port::bulletin::BULLETIN_KEY;
    let mut rig = reboot_editing(rig, saved, &[buyer], |board| {
        board["bootstrap_complete"] = false.into();
    });
    sweep(&mut rig.tw, 86_400);
    let opened = board(&rig);
    assert_eq!(opened.published_ic_day, 1);
    assert!(!priced(&rig), "sold out: {opened:?}");

    seed_pool(&mut rig, shelf, MISSILE, 20, LotId(0xb429));
    settle(&mut rig);
    let frame = trade(&mut rig, buyer);
    let mut listings = frame["listings"].as_array().expect("the board").iter();
    assert!(
        listings.any(|row| row["side"] == "ask" && row["good"] == MISSILE),
        "the house offers them again: {frame}"
    );
    assert_eq!(board(&rig), opened);
    sweep(&mut rig.tw, 86_400);
    assert!(priced(&rig), "the next day's bulletin has them");
}

/// **B-041: the bulletin is the only remote view of a board** (Q-53-10). From another port
/// `+market/list` and `+market/depth` give its row and its age, and no live listing; at Ceres
/// they read the live board.
#[test]
fn b041_another_ports_board_is_read_through_the_bulletin() {
    let mut rig = stocked();
    let (seller, away, ceres) = undercut(&mut rig);
    let gallery = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    let in_all = ceres["ask_qty"].as_u64().expect("the total");
    let told = format!("for sale at 7.00cr, 1 at that price, {in_all} in all");
    let list = run(&mut rig.tw, away, "+market/list market=ceres");
    assert!(
        list.contains("Ceres Freeport, from the daily bulletin, "),
        "{list}"
    );
    assert!(list.contains(" IC hours old."), "{list}");
    assert!(list.contains(&told), "{list}");
    assert!(!list.contains('#'), "no live listing: {list}");
    assert!(!list.contains("(more:"), "nothing is left out: {list}");
    let ask = "+market/depth tacsim:metals market=ceres";
    let staff = run(&mut rig.tw, mush_core::GOD, ask);
    assert!(staff.contains("last trade"), "staff read it live: {staff}");
    let depth = run(&mut rig.tw, away, ask);
    assert!(
        depth.contains(&told) && !depth.contains("last trade"),
        "{depth}"
    );
    assert_eq!(depth.lines().count(), 3, "that good alone: {depth}");
    // The clients drop the last venue's book at this line.
    assert_eq!(depth.lines().next(), Some("tacsim:metals in ceres"));

    // The seller still sees their own listing from afar, and the live board at the port.
    teleport(&mut rig.tw, seller, gallery);
    let list = run(&mut rig.tw, seller, "+market/list market=ceres");
    assert!(list.contains(&told) && list.contains('#'), "{list}");
    exchange(&mut rig, seller);
    let live = run(&mut rig.tw, seller, "+market/list market=ceres");
    assert!(live.contains('#') && !live.contains("bulletin"), "{live}");
    // Between ports nothing is live.
    teleport(&mut rig.tw, away, mush_core::LIMBO);
    let list = run(&mut rig.tw, away, "+market/list");
    assert!(
        list.contains("Read another port's daily bulletin") && !list.contains('#'),
        "{list}"
    );
}

/// **B-041: past prices are read at their own port** (Q-53-10, doc 53c §1.3). From another port and
/// from none, `+market/history` gives the bulletin's row of the good, as `+market/depth` does, and no
/// week's price; at Ceres, and to staff, it gives the weeks.
#[test]
fn b041_another_ports_past_prices_are_not_told() {
    let mut rig = stocked();
    let (seller, away, _) = undercut(&mut rig);
    let week = mush_market::period_of(rig.tw.world().world_ic_now().at);
    let metals = mush_economy::CatalogRef {
        ruleset: "tacsim".into(),
        code: METALS.into(),
    };
    let ceres = mush_market::MarketId::new("ceres").expect("a market");
    crate::support::with_ctx(&mut rig.tw, |ctx| {
        let point = mush_market::SidePoint {
            price: mush_economy::Amount::from_minor(12_345),
            factor_permille: 1_000,
        };
        let ask = mush_market::PriceSide::Ask;
        mush_market::record_price(ctx, (&ceres, &metals), None, week, ask, point)
            .expect("a week's price");
    });
    let ask = "+market/history tacsim:metals market=ceres";
    let is_told = |said: &str| said.contains("House prices of") && said.contains("123.45");
    for who in [seller, mush_core::GOD] {
        if who == seller {
            exchange(&mut rig, who);
        }
        let said = run(&mut rig.tw, who, ask);
        assert!(is_told(&said), "#{}: {said}", who.0);
    }
    let bulletin = "+market/depth tacsim:metals market=ceres";
    for _ in 0..2 {
        let said = run(&mut rig.tw, away, ask);
        assert!(
            !said.contains("123.45") && !said.contains("IC week"),
            "{said}"
        );
        let depth = run(&mut rig.tw, away, bulletin);
        assert!(said.contains("for sale at 7.00cr"), "{said}");
        assert!(depth.ends_with(&said), "{said} is not in {depth}");
        teleport(&mut rig.tw, away, mush_core::LIMBO);
    }
}

/// **B-041: `+market/buy` tells no live price from outside the port** (Q-53-10). Aboard a docked
/// ship, which is no port's room, it finds nothing by name or by number, whatever the amount; in
/// the port it answers each.
#[test]
fn b041_buy_aboard_ship_tells_no_live_price() {
    let mut rig = stocked();
    let (pilot, _) = captain(&mut rig, "Asker", 100, "Curious Tern");
    mint(&mut rig, pilot, 10_000_000);
    let ask = listed_at(&rig, "ceres")
        .into_iter()
        .find(|l| l.catalog.code == METALS && !l.source.is_wanted())
        .expect("an ask for metals");
    let asks = [
        "+market/buy metals".to_owned(),
        "+market/buy metals 99999999".to_owned(),
        format!("+market/buy #{}=1 go max=1", ask.id.0),
    ];
    let told = ["How much?", "the most one has is", "Price moved"];

    exchange(&mut rig, pilot);
    for (typed, told) in asks.iter().zip(told) {
        let said = run(&mut rig.tw, pilot, typed);
        assert!(said.contains(told), "{typed}: {said}");
    }

    crate::driving_rig::board(&mut rig, pilot);
    for typed in &asks {
        let said = run(&mut rig.tw, pilot, typed);
        assert!(!said.contains("cr"), "{typed}: {said}");
        for told in told {
            assert!(!said.contains(told), "{typed}: {said}");
        }
    }
    let said = run(&mut rig.tw, pilot, &asks[0]);
    assert!(said.contains("Nothing is for sale here."), "{said}");
}

/// The live public listings at `venue`, oldest first.
fn listed_at(rig: &Rig, venue: &str) -> Vec<mush_market::Listing> {
    let store = rig.tw.world().module_state::<mush_market::MarketStore>();
    let store = store.expect("the market");
    let mut out: Vec<mush_market::Listing> = store
        .live_listings()
        .filter(|l| l.market.as_str() == venue && l.private_to.is_none())
        .cloned()
        .collect();
    out.sort_by_key(|l| l.id);
    out
}

/// **B-041: a filter never hides a port's own goods behind another port's.** Every good is legal,
/// and more than a page of newer legal listings stand at other ports.
#[test]
fn b041_a_filter_reads_the_port_it_is_typed_in() {
    let mut rig = stocked();
    let who = crate::driving_rig::pilot(&mut rig, "Sifter", 99);
    let ports = [
        ("stickney", "stickney_port", "room.p01_berth_gallery"),
        ("luna", "luna_port", "room.l01_berth_gallery"),
        ("deimos", "deimos_port", "room.d01_berth_gallery"),
        ("isidis", "isidis_port", "room.i01_landing_field"),
        ("titan", "titan_port", "room.t01_berth_gallery"),
    ];
    let ceres = listed_at(&rig, "ceres");
    let mut all: Vec<mush_market::ListingId> = ceres.iter().map(|l| l.id).collect();
    all.extend(
        ports
            .iter()
            .flat_map(|p| listed_at(&rig, p.0))
            .map(|l| l.id),
    );
    let mut buried = 0;
    for (venue, port, gallery) in ports {
        let Some(newest) = listed_at(&rig, venue).last().map(|l| l.id) else {
            continue;
        };
        if all.iter().filter(|id| **id > newest).count() < mush_market::MARKET_PAGE {
            continue;
        }
        buried += 1;
        let gallery = station_room(&rig.tw, port, gallery);
        teleport(&mut rig.tw, who, gallery);
        let list = run(&mut rig.tw, who, "+market/list legal=legal");
        assert!(list.contains(&format!("#{newest} ")), "{venue}: {list}");
    }
    assert!(buried > 0, "no port has a page of newer listings elsewhere");

    // Ceres' board is longer than a page, and its cursor keeps the filter.
    let oldest = ceres.first().expect("a row").id;
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, who, exchange);
    let list = run(&mut rig.tw, who, "+market/list legal=legal");
    let more_of = |list: &str| {
        list.lines()
            .find_map(|line| line.trim().strip_prefix("(more: "))
            .map(|more| more.trim_end_matches(')').to_owned())
    };
    let mut more = more_of(&list).unwrap_or_else(|| panic!("a second page: {list}"));
    let last = loop {
        assert!(more.ends_with(" legal=legal"), "{more}");
        let rest = run(&mut rig.tw, who, &more);
        assert!(!rest.contains("[stickney]"), "{rest}");
        match more_of(&rest) {
            Some(next) => more = next,
            None => break rest,
        }
    };
    assert!(last.contains(&format!("#{oldest} ")), "{last}");
}

/// **B-041: every verb reads another port's board the same way** (Q-53-10). `+market/show` and the
/// economist's `market.list` give the bulletin too, and an organization's officer keeps the live
/// view of its own listings.
#[test]
fn b041_show_and_the_economist_read_the_bulletin_and_an_officer_their_own() {
    let mut rig = stocked();
    let (_, away, _) = undercut(&mut rig);
    let house = listed_at(&rig, "ceres")
        .into_iter()
        .find(|l| {
            l.catalog.code == METALS
                && !l.source.is_wanted()
                && matches!(l.seller, mush_org::PrincipalId::Organization(_))
        })
        .expect("a house sells metals");
    let show = format!("+market/show {}", house.id);
    let said = run(&mut rig.tw, away, &show);
    assert!(
        said.contains("from the daily bulletin") && !said.contains('#'),
        "{said}"
    );
    let ask = |rig: &mut Rig, input: Value| {
        let engine = rig.tw.engine_mut();
        let provider = engine.registry.interface_provider("market");
        let provider = provider.expect("the economist's interface");
        let mut out = mush_core::Outbox::new();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: away,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some("npc".into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        let call = mush_core::AbilityCall {
            npc: mush_core::GOD,
            asker: away,
        };
        let reply = provider.invoke(&mut ctx, call, "market.list", &input);
        reply.expect("a list").text
    };
    let here = ask(&mut rig, json!({}));
    assert!(here.contains("[stickney]"), "{here}");
    assert!(!here.contains("[ceres]"), "{here}");
    let there = ask(&mut rig, json!({ "filter": "market=ceres" }));
    assert!(
        there.contains("from the daily bulletin") && !there.contains('#'),
        "{there}"
    );

    let mush_org::PrincipalId::Organization(org) = house.seller else {
        unreachable!("chosen above");
    };
    let out = run(
        &mut rig.tw,
        mush_core::GOD,
        &format!("@org/grant #{}=#{} economy.account.post", away.0, org.0),
    );
    let said = run(&mut rig.tw, away, &show);
    assert!(said.contains(&format!("#{} ", house.id)), "{out} {said}");
    let list = run(&mut rig.tw, away, "+market/list market=ceres");
    assert!(
        list.contains("from the daily bulletin") && list.contains(&format!("#{} ", house.id)),
        "{list}"
    );
}

/// The goods of a mixed hold after a day at Ahuna: 14, for four houses of Ceres.
const MIXED: [(&str, u64); 14] = [
    ("metal_ore", 13),
    ("star_iron_ore", 6),
    ("rust_cake_ore", 14),
    ("penny_copper_ore", 2),
    ("carbon_ore", 7),
    ("ice_ore", 5),
    ("soda_streak_ore", 9),
    ("smelling_salt_ore", 5),
    ("bluewater_ice_ore", 2),
    ("boot_clay_ore", 8),
    ("lamp_shale_ore", 5),
    ("amber_tar_ore", 6),
    ("bone_phosphate_ore", 3),
    ("industrial_parts", 1),
];

/// The run of Sell All, as the three clients do it: the next good goes out when the last one is taken, by
/// `qty` less `handing_over_qty`. It waits while the game says that waiting is enough. After each sale
/// `after` says whether its hand-over lands. How many sales went out, and how often it waited.
fn sell_the_hold(
    mut rig: Rig,
    who: ObjId,
    mut after: impl FnMut(Rig, usize) -> (Rig, bool),
) -> (Rig, usize, usize) {
    let items = |rig: &mut Rig| trade(rig, who)["ship"]["stowage"]["items"].clone();
    let free = |row: &Value| {
        row["qty"].as_u64().expect("an amount") - row["handing_over_qty"].as_u64().expect("one")
    };
    let (mut sales, mut waits) = (0, 0);
    loop {
        let rows = items(&mut rig);
        let next = rows
            .as_array()
            .expect("the hold")
            .iter()
            .find(|row| row["bid_here"].is_object());
        let Some(row) = next else {
            return (rig, sales, waits);
        };
        let bid = &row["bid_here"];
        if bid["can_sell"] == false {
            assert_eq!(bid["sell_waits"], true, "{bid}");
            assert_eq!(bid["sell_blocked_text"], mush_market::SALES_SETTLING);
            waits += 1;
            assert!(waits < 20, "it waits for ever: {bid}");
            sweep(&mut rig.tw, 10);
            let queued = drain(&mut rig.tw);
            land_quietly(&mut rig, &queued);
            continue;
        }
        let line = format!("+market/sell {}=all", bid["listing"]);
        let out = run(&mut rig.tw, who, &line);
        assert!(out.contains("Sold "), "{line}: {out}");
        sales += 1;
        let (moved, lands) = after(rig, sales);
        rig = moved;
        let queued = drain(&mut rig.tw);
        if lands {
            assert_eq!(queued.len(), 1, "{out}");
            land_all(&mut rig, &queued);
        }
        let good = row["good"].as_str().expect("a good");
        let left = items(&mut rig);
        let left = row_of(&left, good).map_or(0, free);
        assert_eq!(left, 0, "{good} is sold");
    }
}

/// **A mixed hold sells in one press** (the play of the Ahuna test, finding 1): 14 goods go to four
/// houses one after another, though none has settled yet. The game stops in the middle and three
/// hand-overs are lost, and the sweep asks for them again within a minute each. Every sale is paid once,
/// no money and no matter comes or goes, and the ship leaves.
#[test]
fn a_mixed_hold_sells_in_one_press() {
    for restarts in [false, true] {
        let mut rig = stocked();
        let (pilot, row) = crate::driving_rig::prospector(&mut rig, "Seller", 131, "Mixed Hold");
        crate::driving_rig::load(&mut rig, &row, 90, 40, 0xc200);
        for (n, (good, units)) in (0..).zip(MIXED) {
            seed_hold(&mut rig, &row, good, units, 0xc210 + n);
        }
        exchange(&mut rig, pilot);
        let account = crate::hull_resale_ex2::account_of(&rig, pilot);
        let money = |rig: &Rig| -> i128 {
            let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
            let accounts = economy.expect("the economy").snapshot().accounts();
            accounts.map(|a| i128::from(a.posted_balance.minor())).sum()
        };
        let matter = |rig: &mut Rig| {
            let out = run(&mut rig.tw, mush_core::GOD, "@industry/census");
            let words = out.split_whitespace();
            let mut balance = words.filter_map(|word| word.strip_prefix("balance="));
            balance.next_back().expect("a balance").to_owned()
        };
        let before = (money(&rig), matter(&mut rig));

        let (moved, sales, waits) = sell_the_hold(rig, pilot, |mut rig, sale| {
            if !restarts || ![4, 8, 14].contains(&sale) {
                return (rig, true);
            }
            assert_eq!(drain(&mut rig.tw).len(), 1, "the hand-over that is lost");
            (crate::driving_rig::reboot(rig, &[pilot]), false)
        });
        rig = moved;
        assert_eq!((sales, waits), (MIXED.len(), 0));
        let goods_left = |rig: &mut Rig| {
            let hold = hold_vault_of(&rig.tw, &row);
            let left = MIXED.map(|(good, _)| hold_pool(&mut rig.tw, hold, good));
            left.iter().filter(|left| **left > 0).count()
        };
        assert_eq!(goods_left(&mut rig), if restarts { 3 } else { 0 });
        // One a minute, for one player has one act under way at a time.
        for minute in 0..3 {
            let left = if restarts { 3 - minute } else { 0 };
            assert_eq!(goods_left(&mut rig), left);
            for _ in 0..2 {
                sweep(&mut rig.tw, 30);
                let queued = drain(&mut rig.tw);
                land_quietly(&mut rig, &queued);
            }
        }
        assert_eq!(goods_left(&mut rig), 0);
        settle(&mut rig);

        let told = trade(&mut rig, pilot)["ship"]["stowage"]["sales"].clone();
        let seller = mush_org::PrincipalId::Object(pilot);
        let sold: Vec<_> = rig
            .tw
            .world()
            .module_state::<mush_market::MarketStore>()
            .expect("the market")
            .quotes_of_seller(&seller)
            .cloned()
            .collect();
        assert_eq!(sold.len(), MIXED.len());
        assert!(sold.iter().all(|q| q.settled.is_some()), "all are paid");
        let houses: std::collections::BTreeSet<_> = sold
            .iter()
            .map(|q| mush_economy::principal_token(&q.buyer))
            .collect();
        assert_eq!(houses.len(), 4);
        // Every payment that names one of these sales, by the journal: one each, of the whole price.
        let economy = rig.tw.world().module_state::<mush_economy::EconomyStore>();
        let economy = economy.expect("the economy");
        let mut payments = std::collections::BTreeSet::new();
        let mut paid = Vec::new();
        for q in &sold {
            let contract = economy.snapshot().contract(q.contract.expect("a contract"));
            let state = contract.map(|contract| contract.state);
            let Some(mush_economy::ContractState::Settled { transaction }) = state else {
                panic!("{state:?}");
            };
            let cuts: i64 = q.cuts.iter().map(|cut| cut.amount.minor()).sum();
            let lines = &economy.transaction(transaction).expect("a payment").lines;
            let mine = lines.iter().filter(|line| line.account == account);
            let mine = mine.map(|line| line.delta.minor()).sum::<i64>();
            assert_eq!(mine, q.total().minor() - cuts);
            paid.push(json!({ "id": q.id.0, "net_minor": mine }));
            payments.insert(transaction);
        }
        assert_eq!(payments.len(), MIXED.len());
        // The hold says what each sale brings, after the Co-op's share.
        assert_eq!(told, Value::Array(paid));
        assert_eq!((money(&rig), matter(&mut rig)), before);
        let hull = ObjId(row.hull);
        crate::driving_rig::board(&mut rig, pilot);
        let _ = file_and_launch(&mut rig, pilot, hull, "+ship/undock stickney");
        crate::driving_rig::no_refused_writes(&rig.tw);
    }
}

/// **A hold with more goods than sales that may be open sells too**: the run waits where the game says so,
/// and the first sales settle meanwhile.
#[test]
fn a_hold_of_every_ore_waits_and_sells() {
    let mut rig = stocked();
    let (pilot, row) = crate::driving_rig::prospector(&mut rig, "Seller", 132, "Every Ore");
    let table = crate::driving_rig::store(&rig.tw).goods().expect("goods");
    let ores: Vec<String> = table
        .goods
        .iter()
        .filter(|good| good.stowage.as_str() == "stow.ore" && good.id.as_str() != "strategic_ore")
        .map(|good| good.id.to_string())
        .collect();
    assert!(ores.len() > mush_economy::MAX_OPEN_CONTRACTS_PER_ISSUER);
    for (n, good) in (0..).zip(&ores) {
        seed_hold(&mut rig, &row, good, 1, 0xc300 + n);
    }
    exchange(&mut rig, pilot);
    let (_, sales, waits) = sell_the_hold(rig, pilot, |rig, _| (rig, true));
    assert_eq!(sales, ores.len());
    assert!((1..20).contains(&waits), "{waits}");
}
