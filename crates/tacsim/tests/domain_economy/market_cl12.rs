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
    land_quietly, port_map, run, seed_hold, seed_pool, station_room, stocked, sweep, teleport,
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
    let depth = run(
        &mut rig.tw,
        away,
        "+market/depth tacsim:metals market=ceres",
    );
    assert!(
        depth.contains(&told) && !depth.contains("last trade"),
        "{depth}"
    );
    assert_eq!(depth.lines().count(), 2, "that good alone: {depth}");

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
