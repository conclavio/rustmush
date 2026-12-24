//! **Doc 39 cut IN.3 — the order contract**, over the composed world (`driving`'s keyed rig),
//! through the production command paths.
//!
//! The story (doc 39 §6, the IN.3 row): a captain sails a Dray-P to Stickney Yards with two
//! plants' bills in the hold. At the Stickney works (a two-slot works on §4.4's row, Public):
//!
//! 1. `+works/quote hauler_plant` prints the bill, twenty IC days, the fee and the booking fee.
//! 2. `+works/order` twice books orders A and B: an escrow each, the booking fee held for each.
//! 3. `+works/deliver` moves each bill from the docked hold into its escrow; on the next fire the
//!    arm submits both, one slot each, and the fee is held at `fee(order)`.
//! 4. A stranger with an account (no tie to the Yards) orders a fittings batch and supplies it:
//!    no slot is free, so it queues. The Yards' own officer cannot cancel it.
//! 5. Day 3: the captain cancels B. The whole bill comes back to the hold; the booking fee and
//!    the three days of work are forfeit to the Yards; the freed slot runs the stranger's order.
//! 6. The world clock passes day 7: A's materials stay reserved (the deadline is the order's
//!    duration plus the TTL).
//! 7. Day 11: cancelling A is refused (past half its work).
//! 8. Day 20: the arm delivers A; `+works/collect` puts the hauler plant in the hold, the booking
//!    fee is released and the fee is paid to the Yards.
//! 9. The stranger never collects: 28 IC days after the delivery, storage is charged a slot-day
//!    a day.
//!
//! **Seeds** (doc 43 rule 2.3 #4): the works is the lane's since doc 39 cut IN.5 (Stickney
//! Yards', Public, on §4.4's works row; the cut seeded its own at the Service Counter until
//! then); its two recipes (a test pack: the shipped `fittings` is IN.5's and the plant
//! recipes IN.7's); the holds' goods (`seed_hold`); the
//! officer's grant over the Yards. Every claim — the quote, the bookings, the deliveries, the
//! queue, the refusals, the cancel's arithmetic, the deadline, the delivery, the collection and
//! the storage — is reached by the players' commands and the port tick.
//!
//! **No site**: the order contract is port-side, so it has no 256/512 pair (IN.2's and IN.4's
//! precedent; doc 39 §6 runs a story at both sizes "where the ground is in it").

use mush_core::{GOD, ObjId};
use mush_economy::{AccountId, EconomyStore};
use mush_industry::{IndustryHandles, WorkOrder, WorkOrderId, WorkOrderState};
use mush_inventory::InventoryFamilies;
use mush_inventory::record::EndpointRef;
use tacsim::port::HullRow;
use tacsim::port::families::PortHandles;
use tacsim::port::works::{
    Close, ORDER_DARK, SLOTS_DARK, STATE_DARK, WorksContract, WorksHandles, WorksState,
};

use crate::driving_rig::{
    Rig, board, cid, file_and_launch, hold_pool, hold_vault_of, ic_now, load, port_map, prospector,
    reboot_editing, run, seed_hold, station_room, stocked_tuned, store, to_ic, typed,
};

const STICKNEY: &str = "stickney_port";
const PLANT: &str = "tacsim.part.plant.hauler_mk1";
const ALLOYS: &str = "structural_alloys";
const FITTINGS: &str = "industrial_parts";
const DAY: i64 = 86_400;

/// The test pack: a 20-day hauler plant (480 work units) and a one-day fittings batch, both at
/// a works. Signed at load (the content layer's digest over the authored bytes).
pub(crate) fn recipes() -> String {
    let body = r#"{
  "manifest": { "id": "tacsim.test.works", "version": 1, "kind": "rules_definition",
                "digest": "DIGEST", "requires": [] },
  "entries": {
    "hauler_plant": { "kind": "recipe", "def": {
      "label": "Hauler power plant",
      "inputs": [ { "commodity": "structural_alloys", "units": 24 },
                  { "commodity": "industrial_parts", "units": 6 } ],
      "outputs": [ { "commodity": "tacsim.part.plant.hauler_mk1", "units": 1 } ],
      "requires": ["tacsim.works"], "work_units": 480, "output_lots": "each" } },
    "fittings_batch": { "kind": "recipe", "def": {
      "label": "Fittings batch",
      "inputs": [ { "commodity": "structural_alloys", "units": 5 } ],
      "outputs": [ { "commodity": "industrial_parts", "units": 5 } ],
      "requires": ["tacsim.works"], "work_units": 6 } }
  }
}"#;
    let text = body.replace("DIGEST", &"0".repeat(64));
    let parsed = mush_content::parse_pack(&text).expect("the pack parses");
    let digest = parsed.computed_digest().expect("digests").to_hex();
    body.replace("DIGEST", &digest)
}

pub(crate) fn mint(rig: &mut Rig, pilot: ObjId) -> AccountId {
    let treasury = port_map(&rig.tw, "ceres_port")
        .treasury
        .expect("a treasury");
    let account = tacsim::port::credit::own_account(rig.tw.world(), pilot)
        .map(|a| a.id)
        .expect("the pilot's account");
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/mint {treasury}={} 10000000", account.0),
    );
    account
}

/// An account's posted balance and held amount, minor units.
pub(crate) fn money(rig: &Rig, account: AccountId) -> (i64, i64) {
    let a = rig
        .tw
        .world()
        .module_state::<EconomyStore>()
        .and_then(|s| s.snapshot().account(account).cloned())
        .expect("the account");
    (a.posted_balance.minor(), a.held_amount.minor())
}

pub(crate) fn contracts(rig: &Rig) -> Vec<WorksContract> {
    store(&rig.tw).works_contracts()
}

pub(crate) fn contract(rig: &Rig, id: u64) -> WorksContract {
    match store(&rig.tw).works_contract(id) {
        Some(WorksState::Present(c)) => (**c).clone(),
        other => panic!("contract {id}: {other:?}"),
    }
}

pub(crate) fn order_of(rig: &mut Rig, id: u64) -> WorkOrder {
    let order = contract(rig, id).order.expect("bound to its work order");
    let families = rig
        .tw
        .world()
        .module_state::<IndustryHandles>()
        .expect("industry")
        .0
        .clone();
    typed(&mut rig.tw, &families.work_orders, &WorkOrderId(order)).expect("the work order")
}

/// A command, its submissions landed, then `n` port fires landed.
pub(crate) fn typed_in(rig: &mut Rig, who: ObjId, line: &str, fires: usize) -> String {
    let out = run(&mut rig.tw, who, line);
    let refused = pump(rig);
    assert!(
        refused.is_empty(),
        "{line}: {refused:?}
{out}"
    );
    settle(rig, fires);
    out
}

/// Every submission staged, the industry's included (the rig's `drain` keeps tacsim's,
/// inventory's and the market's only), landed in order; refusals are the story's to read.
pub(crate) fn pump(rig: &mut Rig) -> Vec<String> {
    let mut queued = Vec::new();
    while let Some(submit) = rig.tw.engine_mut().take_authoritative_submit() {
        queued.push(*submit);
    }
    queued
        .iter()
        .filter_map(|submit| {
            crate::driving_rig::land(rig, submit)
                .err()
                .map(|e| format!("{}: {e}", submit.action.key().id))
        })
        .collect()
}

/// **Every due production occurrence**, landed as the server's schedule driver lands it (the
/// test world drives no schedule source of its own; `m8_world`'s and `ic_slice_loop`'s idiom).
pub(crate) fn produce(rig: &mut Rig) {
    for _ in 0..4_096 {
        let page = rig
            .tw
            .engine()
            .discover_scheduled_actions(mush_core::ScheduleDriveCause::Live, None, 64)
            .expect("the due schedules");
        let Some(candidate) = page
            .candidates()
            .iter()
            .find(|c| c.action().key().owner.as_str() == "industry")
            .cloned()
        else {
            return;
        };
        let ingress =
            mush_core::scheduled_action_ingress(candidate.action(), candidate.advance(), 1)
                .expect("the schedule's ingress");
        let plan = rig
            .tw
            .engine()
            .plan_scheduled_action(&candidate, &ingress)
            .expect("the schedule's plan");
        let (_, invocation, _) = plan.into_parts();
        let token = crate::driving_rig::next_token();
        let (prepared, _) = rig
            .tw
            .engine_mut()
            .prepare_registered_scheduled_authoritative_action(
                &candidate,
                &invocation,
                mush_core::CommitToken::from_bytes(token),
            )
            .expect("the occurrence prepares");
        let (ops, install) = prepared.into_parts();
        rig.tw
            .engine_mut()
            .install_prepared_action(install)
            .expect("the occurrence installs");
        crate::driving_rig::keep(rig, ops);
    }
}

/// One port fire (6 s on), everything it staged landed.
pub(crate) fn fire_all(rig: &mut Rig) -> Vec<String> {
    let t = rig.tw.world().now().saturating_add(6);
    rig.tw.set_now(t);
    let _ = rig.tw.fire_due(t.saturating_mul(1_000));
    produce(rig);
    pump(rig)
}

/// The IC clock to `target`, everything staged on the way landed.
pub(crate) fn ic_to(rig: &mut Rig, target: i64) {
    let rate = i64::from(crate::driving_rig::world_rate(&rig.tw).max(1));
    let ahead = target.saturating_sub(ic_now(&rig.tw)).max(0);
    let real = ((ahead + rate - 1) / rate).max(1);
    let t = rig.tw.world().now().saturating_add(real);
    rig.tw.set_now(t);
    let _ = rig.tw.fire_due(t.saturating_mul(1_000));
    let _ = pump(rig);
    produce(rig);
}

/// Two of the industry sweep's 60-second rotations, every submission landed: a cancelled or
/// completed order's budget settles there.
fn swept(rig: &mut Rig) {
    for _ in 0..2 {
        let t = rig.tw.world().now().saturating_add(61);
        rig.tw.set_now(t);
        let _ = rig.tw.fire_due(t.saturating_mul(1_000));
        let _ = pump(rig);
    }
}

pub(crate) fn settle(rig: &mut Rig, fires: usize) {
    for _ in 0..fires {
        let _ = fire_all(rig);
    }
}

/// Step the IC clock to `target` in jumps the production catch-up can take, firing between.
fn to_day(rig: &mut Rig, start: i64, day: f64) {
    #[allow(clippy::cast_possible_truncation)]
    let target = start + (day * DAY as f64) as i64;
    while ic_now(&rig.tw) < target {
        let next = (ic_now(&rig.tw) + 8 * DAY).min(target);
        ic_to(rig, next);
        settle(rig, 2);
    }
}

fn new_id(rig: &Rig, before: &[u64]) -> u64 {
    contracts(rig)
        .into_iter()
        .map(|c| c.id)
        .find(|id| !before.contains(id))
        .expect("a new order")
}

pub(crate) fn booked(rig: &mut Rig, who: ObjId, line: &str) -> u64 {
    let before: Vec<u64> = contracts(rig).into_iter().map(|c| c.id).collect();
    let out = typed_in(rig, who, line, 1);
    assert!(out.contains("booked at the works"), "{out}");
    let id = new_id(rig, &before);
    assert!(
        contract(rig, id).order.is_some(),
        "the draft landed and bound"
    );
    id
}

pub(crate) fn sail_to_stickney(rig: &mut Rig, crews: &[(ObjId, &HullRow, u64)]) {
    let mut arrive = 0;
    for (pilot, row, seed) in crews {
        load(rig, row, 60, 40, *seed);
        board(rig, *pilot);
        let t = file_and_launch(rig, *pilot, ObjId(row.hull), "+ship/undock stickney");
        arrive = arrive.max(t.plan.depart_ic + t.plan.total_s);
    }
    let _ = to_ic(rig, arrive);
    let _ = to_ic(rig, arrive + 3_600);
    for (_, row, _) in crews {
        assert!(
            matches!(
                tacsim::port::ship::berth_of(rig.tw.world(), ObjId(row.hull)),
                tacsim::port::ship::Berth::Docked { map, .. } if map.entry.as_str() == STICKNEY
            ),
            "docked at Stickney Yards"
        );
    }
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn in3_a_twenty_day_plant_order_at_stickney_runs_to_collection() {
    let mut rig = stocked_tuned(|cfg| {
        cfg.packs.push(tacsim::PackSource {
            name: "<test tacsim.test.works>".into(),
            bytes: recipes(),
        });
    });

    // ---- The captain and the stranger, both to Stickney with their bills ----
    let (captain, captain_row) = prospector(&mut rig, "Hauler", 1, "Long Ox");
    let captain_account = mint(&mut rig, captain);
    let (stranger, stranger_row) = prospector(&mut rig, "Stranger", 2, "Grey Wren");
    let stranger_account = mint(&mut rig, stranger);
    seed_hold(&mut rig, &captain_row, ALLOYS, 48, 9_600);
    seed_hold(&mut rig, &captain_row, FITTINGS, 12, 9_601);
    seed_hold(&mut rig, &stranger_row, ALLOYS, 5, 9_602);
    sail_to_stickney(
        &mut rig,
        &[
            (captain, &captain_row, 9_500),
            (stranger, &stranger_row, 9_510),
        ],
    );
    let captain_hold = hold_vault_of(&rig.tw, &captain_row);
    let stranger_hold = hold_vault_of(&rig.tw, &stranger_row);

    // ---- The Stickney works: the lane's row since doc 39 cut IN.5 (the Yards', Public, on
    // §4.4's works row, the spine room the facility) ----
    let counter = station_room(&rig.tw, STICKNEY, "room.p11_service");
    let works = station_room(&rig.tw, STICKNEY, "room.p15_maintenance");
    let vendor = port_map(&rig.tw, STICKNEY).vendors[&cid("stickney_yards")]
        .vendor
        .expect("the yard's vendor");
    let yards = rig
        .tw
        .world()
        .module_state::<mush_market::MarketStore>()
        .and_then(|m| m.vendor(mush_market::VendorId(vendor)).map(|v| v.org))
        .expect("the yard's org");
    let officer = rig.tw.spawn_player("Officer");
    let granted = run(
        &mut rig.tw,
        GOD,
        &format!(
            "@org/grant #{}=#{} economy.account.post",
            officer.0, yards.0
        ),
    );
    assert!(!granted.contains("Permission denied"), "{granted}");
    let yards_account = port_map(&rig.tw, STICKNEY).orgs[&cid("stickney_yards")]
        .account
        .map(AccountId)
        .expect("the Yards' account");
    for who in [captain, stranger, officer] {
        rig.tw
            .world_mut()
            .move_to(who, counter)
            .expect("to the counter");
    }

    // (1) The quote.
    let quote = run(&mut rig.tw, captain, "+works/quote hauler_plant");
    assert!(
        quote.contains("bill 24 structural_alloys, 6 industrial_parts")
            && quote.contains("20 IC days (480 work units)"),
        "{quote}"
    );
    let menu = run(&mut rig.tw, captain, "+works");
    assert!(
        menu.contains("2 slots, 2 free") && menu.contains("hauler_plant"),
        "{menu}"
    );

    // (2) Two bookings: an escrow each and the booking fee held for each.
    let (_, held_before) = money(&rig, captain_account);
    let a = booked(&mut rig, captain, "+works/order hauler_plant");
    let b = booked(&mut rig, captain, "+works/order hauler_plant");
    let booking = i64::try_from(contract(&rig, a).booking_minor).expect("fits");
    assert_eq!(
        booking, 84_700,
        "one slot-day of the works row: 846.58 cr, billed 847"
    );
    assert_eq!(
        money(&rig, captain_account).1 - held_before,
        2 * booking,
        "both booking fees held"
    );
    let c = contract(&rig, a);
    assert_eq!(c.payer, mush_org::PrincipalId::Object(captain));
    assert_eq!(c.beneficiary, mush_org::PrincipalId::Object(captain));
    assert_eq!(c.requester, captain);

    // A client is told what each may do with an order, by the same rules as the verbs, and nothing
    // of an order that is not its reader's.
    assert_eq!(may_do(&mut rig, captain, a), Some([true, false, true]));
    assert_eq!(may_do(&mut rig, stranger, a), None);
    let visitor = rig.tw.spawn_player("Visitor");
    rig.tw
        .world_mut()
        .move_to(visitor, counter)
        .expect("to the counter");
    for (who, may_order) in [(captain, true), (visitor, false)] {
        let frame = industry_feed(&mut rig, who);
        assert_eq!(
            frame["facilities"]["works"]["may_order"], may_order,
            "an order needs an account of one's own"
        );
        assert_eq!(
            frame["open_contract_count"],
            if may_order { 2 } else { 0 },
            "{frame}"
        );
    }

    // (3) The bills, delivered from the docked hold.
    for id in [a, b] {
        for (good, units) in [(ALLOYS, 24), (FITTINGS, 6)] {
            let out = typed_in(
                &mut rig,
                captain,
                &format!("+works/deliver {id}={good} {units}"),
                1,
            );
            assert!(out.contains("moves into order"), "{out}");
            assert_eq!(
                hold_pool(&mut rig.tw, mush_economy::VaultId(id), good),
                units,
                "order {id}'s escrow holds the {good}"
            );
        }
    }
    assert_eq!(hold_pool(&mut rig.tw, captain_hold, ALLOYS), 0);
    settle(&mut rig, 2);
    let start = ic_now(&rig.tw);
    for id in [a, b] {
        let order = order_of(&mut rig, id);
        assert_eq!(*order.state(), WorkOrderState::Running, "order {id} runs");
        assert_eq!(may_do(&mut rig, captain, id), Some([false, false, true]));
    }

    // (4) The stranger orders and supplies; no slot is free, so it queues.
    let s = booked(&mut rig, stranger, "+works/order fittings_batch");
    let out = typed_in(
        &mut rig,
        stranger,
        &format!("+works/deliver {s}={ALLOYS} 5"),
        2,
    );
    assert!(out.contains("moves into order"), "{out}");
    assert_eq!(*order_of(&mut rig, s).state(), WorkOrderState::Draft);
    let shown = run(&mut rig.tw, stranger, "+works");
    assert!(shown.contains("supplied, waiting for a slot"), "{shown}");
    // The Yards' officer cannot cancel the stranger's order.
    let refused = run(&mut rig.tw, officer, &format!("+works/cancel {s}"));
    assert!(refused.contains("Only the one who booked"), "{refused}");
    assert!(pump(&mut rig).is_empty(), "the refusal stages nothing");

    // (5) Day 3: B is cancelled; the bill comes back whole.
    to_day(&mut rig, start, 3.0);
    // A client shows what the cancel forfeits before the press (doc 53 unit CL.23), and of a fee that
    // is settled it says no more whether it rose (B-525).
    let agreed = crate::port_feed_gates_works::order_agrees;
    let row = agreed(&mut rig, captain, b);
    assert_eq!(row["phase"], "running", "{row}");
    let fees = ["live_fee_minor", "live_fee_text", "fee_risen"];
    for settled in fees {
        assert!(row[settled].is_null(), "{settled}: {row}");
    }
    let queued = agreed(&mut rig, stranger, s);
    assert_eq!(queued["phase"], "supplied", "{queued}");
    assert_eq!(queued["fee_risen"], false, "{queued}");
    assert_eq!(queued["live_fee_minor"], queued["pinned_fee_minor"]);
    let loses = row["cancel_forfeit_text"].as_str().expect("a forfeit");
    let (posted_before, _) = money(&rig, captain_account);
    // Doc 48 cut EX.4: the berth her hull owes while the story waits is paid from this wallet.
    let posted_before_berth =
        crate::driving_rig::berth_paid(rig.tw.world(), &mush_org::PrincipalId::Object(captain));
    let (yards_before, _) = money(&rig, yards_account);
    let ran = order_of(&mut rig, b)
        .schedule()
        .map(mush_industry::ProductionSchedule::progress_units)
        .expect("a schedule");
    assert!((70..=72).contains(&ran), "three days of work: {ran}");
    let out = typed_in(&mut rig, captain, &format!("+works/cancel {b}"), 3);
    assert!(out.contains("canceled"), "{out}");
    assert!(
        out.contains(&format!("the work done, {loses}, are forfeit")),
        "{loses}: {out}"
    );
    settle(&mut rig, 2);
    swept(&mut rig);
    assert_eq!(*order_of(&mut rig, b).state(), WorkOrderState::Cancelled);
    assert_eq!(
        contract(&rig, b).closed,
        Some(Close::Cancelled),
        "{:?}",
        contract(&rig, b)
    );
    // B-526: it did three days of its work, and no more.
    let row = agreed(&mut rig, captain, b);
    assert_eq!(row["phase"], "canceled", "{row}");
    assert_eq!([&row["progress_units"], &row["total_units"]], [ran, 480]);
    assert!(row["cancel_forfeit_minor"].is_null(), "{row}");
    assert_eq!(
        hold_pool(&mut rig.tw, captain_hold, ALLOYS),
        24,
        "the alloys back"
    );
    assert_eq!(
        hold_pool(&mut rig.tw, captain_hold, FITTINGS),
        6,
        "the fittings back"
    );
    let worked = rig
        .tw
        .world()
        .module_state::<mush_industry::IndustryStore>()
        .and_then(|s| s.facility(works))
        .and_then(|f| f.fee_minor(ran))
        .expect("priced");
    let forfeit = booking + i64::try_from(worked).expect("fits");
    assert_eq!(
        posted_before - money(&rig, captain_account).0,
        forfeit,
        "the booking fee and {ran} work units' fee forfeit"
    );
    assert_eq!(
        money(&rig, yards_account).0 - yards_before,
        forfeit,
        "paid to the Yards"
    );
    // The freed slot ran the stranger's order.
    let queued = *order_of(&mut rig, s).state();
    assert!(
        matches!(
            queued,
            WorkOrderState::Running
                | WorkOrderState::AwaitingDelivery
                | WorkOrderState::Completed { .. }
        ),
        "the queued order took the slot: {queued:?}"
    );

    // (6) Past day 7: A's materials are still reserved, to its duration plus the TTL.
    to_day(&mut rig, start, 8.0);
    let a_order = order_of(&mut rig, a);
    assert_eq!(*a_order.state(), WorkOrderState::Running);
    let inventory = rig
        .tw
        .world()
        .module_state::<IndustryHandles>()
        .expect("industry")
        .0
        .inventory
        .clone();
    let key = mush_inventory::pool_key(EndpointRef(mush_economy::VaultId(a)), &cid(ALLOYS))
        .expect("a key");
    let book = typed(&mut rig.tw, &inventory.books, &key).expect("the escrow's book");
    let held = book
        .records()
        .iter()
        .find(|r| r.state() == mush_core::ReservationState::Held)
        .expect("the alloys are held");
    assert!(
        held.expires().at >= start + 20 * DAY + mush_inventory::RESERVATION_TTL_SECS - DAY,
        "the deadline is the work plus the TTL"
    );

    // (7) Day 11: past half its work, A cannot be cancelled.
    to_day(&mut rig, start, 11.0);
    let refused = run(&mut rig.tw, captain, &format!("+works/cancel {a}"));
    assert!(refused.contains("past half its work"), "{refused}");
    assert!(pump(&mut rig).is_empty(), "the refusal stages nothing");

    assert_eq!(may_do(&mut rig, captain, a), Some([false, false, false]));

    // (8) Day 20: delivered by the arm, collected into the hold.
    to_day(&mut rig, start, 20.5);
    settle(&mut rig, 3);
    assert!(
        matches!(
            order_of(&mut rig, a).state(),
            WorkOrderState::Completed { .. }
        ),
        "the arm delivered A"
    );
    assert!(contract(&rig, a).delivered_ic.is_some());
    assert_eq!(may_do(&mut rig, captain, a), Some([false, true, false]));
    // Only at the works itself.
    let away = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    for (room, may) in [(away, false), (counter, true)] {
        rig.tw.world_mut().move_to(captain, room).expect("a room");
        assert_eq!(may_do(&mut rig, captain, a), Some([false, may, false]));
    }
    // B-552: the contract itself holds that it was delivered, so the phase stands when the other
    // records do not read. What the escrow holds is not known, and nothing can be collected.
    let lit = families(&rig);
    let dark = families(&crate::driving_rig::stocked());
    read_through(&mut rig, &dark.0, &dark.1);
    assert_eq!(may_do(&mut rig, captain, a), Some([false, false, false]));
    let frame = industry_feed(&mut rig, captain);
    let row = &frame["orders"]["rows"][0];
    assert_eq!(row["id"], a);
    assert_eq!(row["phase"], "delivered");
    assert_eq!(row["collect_blocked_text"], ORDER_DARK, "{row}");
    let out = run(&mut rig.tw, captain, &format!("+works/collect {a}"));
    assert!(out.contains(ORDER_DARK), "{out}");
    // Collecting takes the lots too, so they alone are enough to stop it.
    let mut lots_dark = lit.0.clone();
    lots_dark.0.inventory.lots = dark.0.0.inventory.lots.clone();
    read_through(&mut rig, &lots_dark, &lit.1);
    let frame = industry_feed(&mut rig, captain);
    let row = &frame["orders"]["rows"][0];
    assert_eq!(row["record_unreadable"], true, "{row}");
    assert_eq!(row["can_collect"], false);
    assert_eq!(row["collect_blocked_text"], ORDER_DARK, "{row}");
    let out = run(&mut rig.tw, captain, &format!("+works/collect {a}"));
    assert!(out.contains(ORDER_DARK), "{out}");
    read_through(&mut rig, &lit.0, &lit.1);
    // However many lots the game holds, the order's own are found among them.
    crowd_the_lots(&mut rig, stranger_hold);
    let out = typed_in(&mut rig, captain, &format!("+works/collect {a}"), 2);
    swept(&mut rig);
    assert!(out.contains("move into your hold"), "{out}");
    assert_eq!(contract(&rig, a).closed, Some(Close::Collected));
    assert_eq!(
        hold_pool(&mut rig.tw, captain_hold, PLANT)
            + typed(
                &mut rig.tw,
                &inventory.lot_tally,
                &mush_inventory::pool_key(EndpointRef(captain_hold), &cid(PLANT)).expect("key"),
            )
            .unwrap_or(0),
        1,
        "the hauler plant is in the hold"
    );
    let fee = rig
        .tw
        .world()
        .module_state::<mush_industry::IndustryStore>()
        .and_then(|s| s.facility(works))
        .and_then(|f| f.fee_minor(480))
        .map(|f| i64::try_from(f).expect("fits"))
        .expect("priced");
    assert_eq!(
        money(&rig, captain_account),
        (
            posted_before
                - forfeit
                - fee
                - (crate::driving_rig::berth_paid(
                    rig.tw.world(),
                    &mush_org::PrincipalId::Object(captain)
                ) - posted_before_berth),
            0
        ),
        "A's fee paid, its booking fee released, nothing left held"
    );

    // (9) The stranger never collects: storage after 28 days.
    let delivered = contract(&rig, s).delivered_ic.expect("delivered");
    let (stranger_before, _) = money(&rig, stranger_account);
    // Doc 48 cut EX.4: the stranger's hull berths at Stickney across the 30 days waited.
    let stranger = mush_org::PrincipalId::Object(stranger);
    let stranger_berth = crate::driving_rig::berth_paid(rig.tw.world(), &stranger);
    let target = delivered + 28 * DAY + 2 * DAY + 3_600;
    while ic_now(&rig.tw) < target {
        let next = (ic_now(&rig.tw) + 8 * DAY).min(target);
        ic_to(&mut rig, next);
        settle(&mut rig, 2);
    }
    assert_eq!(contract(&rig, s).storage_days, 2, "two days charged");
    assert_eq!(
        stranger_before - money(&rig, stranger_account).0,
        2 * booking + (crate::driving_rig::berth_paid(rig.tw.world(), &stranger) - stranger_berth),
        "a slot-day a day"
    );
    assert_eq!(hold_pool(&mut rig.tw, stranger_hold, FITTINGS), 0);
}

/// **Doc 48 §4.3 (the second review, doc 48b): a works re-termed after a booking cancels the
/// order at the arm's submit, rather than charge it terms it was never quoted.** A captain books
/// a fittings batch at the Stickney works and staff then raise the works' margin
/// (`@facility/terms`, a policy revision). When the bill is covered, the arm finds the order's
/// pinned policy revision stale, as `@wo/submit` would, and the facility cancels it: no fee is
/// held at the new terms, the booking fee is released rather than forfeit, nothing is paid to the
/// Yards, and the bill comes back to the docked hold.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn in3_a_works_re_termed_after_a_booking_cancels_it_and_returns_the_booking_fee() {
    let mut rig = stocked_tuned(|cfg| {
        cfg.packs.push(tacsim::PackSource {
            name: "<test tacsim.test.works>".into(),
            bytes: recipes(),
        });
    });
    let (captain, row) = prospector(&mut rig, "Hauler", 1, "Long Ox");
    let account = mint(&mut rig, captain);
    seed_hold(&mut rig, &row, ALLOYS, 5, 9_600);
    sail_to_stickney(&mut rig, &[(captain, &row, 9_500)]);
    let hold = hold_vault_of(&rig.tw, &row);
    let counter = station_room(&rig.tw, STICKNEY, "room.p11_service");
    let works = station_room(&rig.tw, STICKNEY, "room.p15_maintenance");
    rig.tw
        .world_mut()
        .move_to(captain, counter)
        .expect("to the counter");
    let yards_account = port_map(&rig.tw, STICKNEY).orgs[&cid("stickney_yards")]
        .account
        .map(AccountId)
        .expect("the Yards' account");
    let before = money(&rig, account);
    let (yards_before, _) = money(&rig, yards_account);

    // Booked: the escrow and the booking fee, held.
    let id = booked(&mut rig, captain, "+works/order fittings_batch");
    let booking = i64::try_from(contract(&rig, id).booking_minor).expect("fits");
    assert!(booking > 0, "a player's order holds a booking fee");
    assert_eq!(money(&rig, account), (before.0, before.1 + booking));

    // Staff re-term the works after the quote: its margin up 100 per mille.
    let cost = rig
        .tw
        .world()
        .module_state::<mush_industry::IndustryStore>()
        .and_then(|s| s.facility(works))
        .and_then(|f| f.cost().copied())
        .expect("a priced works");
    let out = run(
        &mut rig.tw,
        GOD,
        &format!(
            "@facility/terms #{}=public {}/{}/{}/{}/{}/{}",
            works.0,
            cost.capital_major,
            cost.lifetime_years,
            cost.upkeep_permille,
            cost.staff,
            cost.wage_major,
            cost.margin_permille + 100
        ),
    );
    assert!(out.contains("policy revision"), "{out}");

    // A client warns of the higher fee while the order still waits for its bill (B-525).
    let row = crate::port_feed_gates_works::order_agrees(&mut rig, captain, id);
    assert_eq!(row["fee_risen"], true, "{row}");
    assert!(
        row["live_fee_minor"].as_u64() > row["pinned_fee_minor"].as_u64(),
        "{row}"
    );
    let (brings, wants) = (&row["bill"][0]["deliverable_units"], 5);
    assert_eq!(brings, wants, "{row}");

    // The bill delivered: on the next fire the arm finds the order stale and cancels it.
    let out = typed_in(
        &mut rig,
        captain,
        &format!("+works/deliver {id}={ALLOYS} 5"),
        1,
    );
    assert!(out.contains("moves into order"), "{out}");
    settle(&mut rig, 3);
    swept(&mut rig);
    assert_eq!(
        *order_of(&mut rig, id).state(),
        WorkOrderState::Cancelled,
        "the facility canceled the stale order rather than submit it"
    );
    let c = contract(&rig, id);
    assert!(c.stale, "{c:?}");
    assert_eq!(c.closed, Some(Close::Cancelled), "{c:?}");
    assert_eq!(hold_pool(&mut rig.tw, hold, ALLOYS), 5, "the bill is back");
    assert_eq!(
        money(&rig, account),
        before,
        "the booking fee is released, not forfeit, and no fee was held at the new terms"
    );
    assert_eq!(
        money(&rig, yards_account).0,
        yards_before,
        "nothing is paid to the Yards"
    );
}

/// **Review B-153**: `+works/deliver <order>=all` and comma-separated multi-item
/// `+works/deliver <order>=<good> <qty>, <good2> <qty2>` move multiple bill lines into
/// escrow in a single atomic authoritative action without hitting the `c.owed` settling lock.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn b153_works_deliver_all_and_multi_item_move_in_one_action() {
    let mut rig = stocked_tuned(|cfg| {
        cfg.packs.push(tacsim::PackSource {
            name: "<test tacsim.test.works>".into(),
            bytes: recipes(),
        });
    });
    let (captain, captain_row) = prospector(&mut rig, "BatchDeliver", 1, "Red Finch");
    let _account = mint(&mut rig, captain);
    seed_hold(&mut rig, &captain_row, ALLOYS, 48, 9_750);
    seed_hold(&mut rig, &captain_row, FITTINGS, 12, 9_751);
    sail_to_stickney(&mut rig, &[(captain, &captain_row, 9_752)]);
    let hold = hold_vault_of(&rig.tw, &captain_row);
    let counter = station_room(&rig.tw, STICKNEY, "room.p11_service");
    rig.tw
        .world_mut()
        .move_to(captain, counter)
        .expect("to the counter");

    // (1) Explicit comma-separated multi-item delivery moves both goods in one action.
    let order_a = booked(&mut rig, captain, "+works/order hauler_plant");
    let dup = run(
        &mut rig.tw,
        captain,
        &format!("+works/deliver {order_a}={ALLOYS} 4, {ALLOYS} 2"),
    );
    assert!(dup.contains("once in a single delivery"), "{dup}");

    let out_a = typed_in(
        &mut rig,
        captain,
        &format!("+works/deliver {order_a}={ALLOYS} 24, {FITTINGS} 6"),
        1,
    );
    assert!(
        out_a.contains("24 structural_alloys, 6 industrial_parts move into order")
            && out_a.contains("'s escrow."),
        "{out_a}"
    );
    assert_eq!(
        hold_pool(&mut rig.tw, mush_economy::VaultId(order_a), ALLOYS),
        24
    );
    assert_eq!(
        hold_pool(&mut rig.tw, mush_economy::VaultId(order_a), FITTINGS),
        6
    );

    // (2) `=all` moves every held shortfall in one atomic action and starts the order.
    let order_b = booked(&mut rig, captain, "+works/order hauler_plant");
    let out_b = typed_in(
        &mut rig,
        captain,
        &format!("+works/deliver {order_b}=all"),
        1,
    );
    assert!(
        out_b.contains("24 structural_alloys, 6 industrial_parts move into order")
            && out_b.contains("'s escrow."),
        "{out_b}"
    );
    assert_eq!(hold_pool(&mut rig.tw, hold, ALLOYS), 0);
    assert_eq!(hold_pool(&mut rig.tw, hold, FITTINGS), 0);
    assert_eq!(
        hold_pool(&mut rig.tw, mush_economy::VaultId(order_b), ALLOYS),
        24
    );
    assert_eq!(
        hold_pool(&mut rig.tw, mush_economy::VaultId(order_b), FITTINGS),
        6
    );
    settle(&mut rig, 2);
    assert_eq!(
        *order_of(&mut rig, order_a).state(),
        WorkOrderState::Running
    );
    assert_eq!(
        *order_of(&mut rig, order_b).state(),
        WorkOrderState::Running
    );

    // (3) `=all` on an empty hold refuses cleanly without staging an owed move.
    let order_c = booked(&mut rig, captain, "+works/order hauler_plant");
    let empty = run(
        &mut rig.tw,
        captain,
        &format!("+works/deliver {order_c}=all"),
    );
    assert!(empty.contains("carries none of order"), "{empty}");
    assert!(contract(&rig, order_c).owed.is_none());
}

/// `port.industry` as `who`'s client pulls it.
fn industry_feed(rig: &mut Rig, who: ObjId) -> serde_json::Value {
    crate::support::pull_feed(
        &mut rig.tw,
        who,
        tacsim::port_industry_feed::PORT_INDUSTRY_FEED,
        serde_json::json!({ "sections": ["facilities", "orders"] }),
    )
}

/// Whether `who`'s client is told that they may deliver to order `id`, collect it and cancel it;
/// none when they are shown no such order.
fn may_do(rig: &mut Rig, who: ObjId, id: u64) -> Option<[bool; 3]> {
    let frame = industry_feed(rig, who);
    let rows = frame["orders"]["rows"].as_array().expect("the orders");
    let row = rows.iter().find(|row| row["id"] == id)?;
    Some(
        ["can_deliver", "can_collect", "can_cancel"]
            .map(|flag| row[flag].as_bool().expect("a flag")),
    )
}

/// Order `id`'s row in `who`'s feed, closed or not.
fn row_of(
    rig: &mut Rig,
    who: ObjId,
    id: u64,
    mut args: serde_json::Value,
) -> Option<serde_json::Value> {
    let feed = tacsim::port_industry_feed::PORT_INDUSTRY_FEED;
    args["sections"] = serde_json::json!(["orders"]);
    let frame = crate::support::pull_feed(&mut rig.tw, who, feed, args);
    let rows = frame["orders"]["rows"].as_array().expect("the orders");
    rows.iter().find(|row| row["id"] == id).cloned()
}

/// `who`'s client is told that `act` is refused, in the words of the refusal that `line` meets.
fn refused_alike(rig: &mut Rig, who: ObjId, id: u64, act: &str, line: &str) -> String {
    let row = row_of(rig, who, id, serde_json::json!({})).expect("the order");
    assert_eq!(row[format!("can_{act}")], false, "{row}");
    let why = row[format!("{act}_blocked_text")]
        .as_str()
        .expect("a reason");
    let said = run(&mut rig.tw, who, line);
    assert!(said.contains(why), "{line}: {said}\nthe feed says: {why}");
    assert!(pump(rig).is_empty(), "the refusal stages nothing");
    why.to_owned()
}

/// **B-484, B-485, B-487, B-490, B-501: what `port.industry` says of an order is what the verbs do
/// with it.** A captain books for the Co-op. A mate who acts for it too may bring goods and collect,
/// and may not cancel; a clerk who does, with no ship here, is told that; staff see the order when
/// they ask for every organization's. The bill is not short again once the work has used it up.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn b484_a_colleague_is_told_what_they_may_do_with_an_order() {
    let mut rig = with_the_test_recipes();
    let (captain, captain_row) = prospector(&mut rig, "Captain", 1, "Pale Rook");
    let (mate, mate_row) = prospector(&mut rig, "Mate", 2, "Grey Wren");
    let _ = (mint(&mut rig, captain), mint(&mut rig, mate));
    seed_hold(&mut rig, &mate_row, ALLOYS, 24, 9_770);
    seed_hold(&mut rig, &mate_row, FITTINGS, 6, 9_771);
    sail_to_stickney(
        &mut rig,
        &[(captain, &captain_row, 9_772), (mate, &mate_row, 9_776)],
    );
    let cabin = rig.tw.world().get(mate).and_then(|o| o.location);
    let cabin = cabin.expect("the mate is aboard");
    let clerk = rig.tw.spawn_player("Clerk");
    let coop = port_map(&rig.tw, "ceres_port").orgs[&cid("coop")].org;
    let counter = station_room(&rig.tw, STICKNEY, "room.p11_service");
    for who in [captain, mate, clerk, GOD] {
        rig.tw.world_mut().move_to(who, counter).expect("a room");
    }
    for who in [captain, mate, clerk] {
        let line = format!("@org/grant #{}=#{coop} economy.account.post", who.0);
        let granted = run(&mut rig.tw, GOD, &line);
        assert!(!granted.contains("Permission denied"), "{granted}");
    }
    let line = format!("+works/order hauler_plant=org:{coop}");
    let id = booked(&mut rig, captain, &line);
    let deliver = format!("+works/deliver {id}=all");
    let collect = format!("+works/collect {id}");
    let cancel = format!("+works/cancel {id}");
    let plain = || serde_json::json!({});

    // (1) Hers to cancel, theirs to supply. The mate is not told who booked it, as no verb tells.
    let row = row_of(&mut rig, mate, id, plain()).expect("the Co-op's order");
    assert_eq!(row["is_requester"], false);
    assert!(row["requester"].is_null(), "{row}");
    assert_eq!(row["beneficiary"]["id"], coop);
    assert_eq!(may_do(&mut rig, mate, id), Some([true, false, false]));
    let why = refused_alike(&mut rig, mate, id, "cancel", &cancel);
    assert!(why.contains("Only the one who booked"), "{why}");
    let _ = refused_alike(&mut rig, mate, id, "collect", &collect);
    // The captain's own hold is empty, and the clerk has none.
    let why = refused_alike(&mut rig, captain, id, "deliver", &deliver);
    assert!(why.contains("carries none"), "{why}");
    let why = refused_alike(&mut rig, clerk, id, "deliver", &deliver);
    assert!(why.contains("no ship's hold"), "{why}");
    // The limit is of what each has booked.
    for (who, open) in [(captain, 1), (mate, 0), (clerk, 0)] {
        let frame = industry_feed(&mut rig, who);
        assert_eq!(frame["open_contract_count"], open);
        assert_eq!(frame["orders"]["total"], 1);
    }

    // (2) Staff read their own business, and every organization's when they ask. Nobody else may.
    let every = || serde_json::json!({ "include_every_organization": true });
    assert_eq!(row_of(&mut rig, GOD, id, plain()), None);
    let row = row_of(&mut rig, GOD, id, every()).expect("every organization's");
    assert_eq!(row["requester"]["id"], captain.to_string());
    let refused = crate::support::query(
        &mut rig.tw,
        mate,
        tacsim::port_industry_feed::PORT_INDUSTRY_FEED,
        every(),
    );
    assert!(refused.is_none(), "{refused:?}");

    // (3) The mate brings the bill, and it runs. What the work took is not missing.
    let out = typed_in(&mut rig, mate, &deliver, 0);
    assert!(out.contains("move into order"), "{out}");
    let filled = |row: &serde_json::Value| {
        let bill = row["bill"].as_array().expect("the bill");
        assert!(!bill.is_empty());
        bill.iter()
            .all(|line| line["delivered"] == line["required"] && line["shortfall"] == 0)
    };
    settle(&mut rig, 3);
    let start = ic_now(&rig.tw);
    assert_eq!(*order_of(&mut rig, id).state(), WorkOrderState::Running);
    let row = row_of(&mut rig, mate, id, plain()).expect("it runs");
    assert!(filled(&row), "{row}");
    let _ = refused_alike(&mut rig, mate, id, "deliver", &deliver);
    to_day(&mut rig, start, 20.5);
    settle(&mut rig, 4);
    assert_eq!(hold_pool(&mut rig.tw, mush_economy::VaultId(id), ALLOYS), 0);
    let row = row_of(&mut rig, mate, id, plain()).expect("it is done");
    assert_eq!(row["phase"], "delivered");
    assert!(filled(&row), "{row}");

    // (4) Either may collect, with a hold docked here that is not cleared to sail.
    assert_eq!(may_do(&mut rig, captain, id), Some([false, true, false]));
    assert_eq!(may_do(&mut rig, mate, id), Some([false, true, false]));
    let _ = refused_alike(&mut rig, clerk, id, "collect", &collect);
    load(&mut rig, &mate_row, 60, 40, 9_780);
    rig.tw.world_mut().move_to(mate, cabin).expect("aboard");
    let filed = run(&mut rig.tw, mate, "+ship/undock ceres");
    assert!(filed.contains("Clearance filed"), "{filed}");
    let _ = pump(&mut rig);
    rig.tw.world_mut().move_to(mate, counter).expect("a room");
    let _ = refused_alike(&mut rig, mate, id, "collect", &collect);
    let out = typed_in(&mut rig, captain, &collect, 2);
    assert!(out.contains("move into your hold"), "{out}");
    let closed = serde_json::json!({ "include_closed": true });
    let row = row_of(&mut rig, captain, id, closed).expect("it is closed");
    assert_eq!(row["closed"], "collected");
    assert!(row["bill"][0]["delivered"].is_null(), "{row}");
    assert!(row["bill"][0]["shortfall"].is_null(), "{row}");
}

/// Put these industry and inventory families in place of the world's. Through another
/// composition's the engine refuses every read, as it does of a damaged record, and with the
/// world's own back it reads the records again.
pub(crate) fn read_through(
    rig: &mut Rig,
    industry: &IndustryHandles,
    inventory: &InventoryFamilies,
) {
    let w = rig.tw.world_mut();
    *w.module_state_mut::<IndustryHandles>().expect("industry") = industry.clone();
    w.module_state_mut::<PortHandles>()
        .expect("port handles")
        .inventory = Some(inventory.clone());
}

pub(crate) fn families(rig: &Rig) -> (IndustryHandles, InventoryFamilies) {
    let w = rig.tw.world();
    let industry = w.module_state::<IndustryHandles>().expect("industry");
    let inventory = w
        .module_state::<PortHandles>()
        .and_then(|handles| handles.inventory.clone())
        .expect("the inventory cell");
    (industry.clone(), inventory)
}

/// Put more lots in `hold` than one listing reads, all of them ahead of any the game made.
fn crowd_the_lots(rig: &mut Rig, hold: mush_economy::VaultId) {
    use mush_inventory::{Grade, Lineage, Lot, LotId};
    let lots = families(rig).0.0.inventory.lots;
    for n in 1..=4_200 {
        let lot = Lot::new(
            LotId(n),
            EndpointRef(hold),
            cid(FITTINGS),
            1,
            Grade::new(1).expect("a grade"),
            Lineage::Origin {
                source: mush_economy::ExternalRef {
                    provider: "test".into(),
                    kind: "crowd".into(),
                    id: n.to_string().into(),
                    revision: None,
                },
            },
            0,
        )
        .expect("a lot");
        let engine = rig.tw.engine_mut();
        let mut txn = engine.action_transaction(&lots).expect("a transaction");
        txn.insert(&lots, &LotId(n), lot).expect("the lot");
        let (_, install) = txn.prepare().expect("prepares").into_parts();
        engine.install_prepared_action(install).expect("installs");
    }
}

/// A captain docked at Stickney with a plant's bill in the hold, at the works' counter.
pub(crate) fn captain_with_a_bill() -> (Rig, ObjId, mush_economy::VaultId) {
    let mut rig = with_the_test_recipes();
    let (captain, row) = prospector(&mut rig, "DarkOrder", 1, "Pale Rook");
    let _account = mint(&mut rig, captain);
    seed_hold(&mut rig, &row, ALLOYS, 24, 9_760);
    seed_hold(&mut rig, &row, FITTINGS, 6, 9_761);
    sail_to_stickney(&mut rig, &[(captain, &row, 9_762)]);
    let hold = hold_vault_of(&rig.tw, &row);
    let counter = station_room(&rig.tw, STICKNEY, "room.p11_service");
    rig.tw
        .world_mut()
        .move_to(captain, counter)
        .expect("to the counter");
    (rig, captain, hold)
}

fn with_the_test_recipes() -> Rig {
    stocked_tuned(|cfg| {
        cfg.packs.push(tacsim::PackSource {
            name: "<test tacsim.test.works>".into(),
            bytes: recipes(),
        });
    })
}

/// Put this world's works ledgers in place, or another composition's, through which no ledger
/// reads.
fn ledgers_through(rig: &mut Rig, ledgers: &WorksHandles) {
    let w = rig.tw.world_mut();
    *w.module_state_mut::<WorksHandles>().expect("works") = ledgers.clone();
}

fn ledgers_of(rig: &Rig) -> WorksHandles {
    let handles = rig.tw.world().module_state::<WorksHandles>();
    handles.expect("works handles").clone()
}

/// **B-552: the arm does not give up on what it cannot read.** A draft that landed while the work
/// orders do not read is not a draft that never came, and goods that moved while the move's ledger
/// does not read are not goods that stayed. A contract that itself does not read is told to the one
/// who booked it, and to nobody else.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn b552_the_arm_waits_for_a_draft_and_a_move_it_cannot_read() {
    let other = with_the_test_recipes();
    let (dark_industry, _) = families(&other);
    let dark_ledgers = ledgers_of(&other);
    let (mut rig, captain, hold) = captain_with_a_bill();
    let (industry, inventory) = families(&rig);
    let ledgers = ledgers_of(&rig);
    let account = tacsim::port::credit::own_account(rig.tw.world(), captain)
        .map(|a| a.id)
        .expect("the captain's account");

    // (1) The draft lands, and more pulses than the arm waits for a lost one pass in the dark.
    let _ = typed_in(&mut rig, captain, "+works/order hauler_plant", 0);
    let id = new_id(&rig, &[]);
    let booked = contract(&rig, id);
    let held = money(&rig, account).1;
    assert_eq!((booked.order, booked.unbound), (None, 0));
    assert!(held > 0, "the booking fee is held");
    read_through(&mut rig, &dark_industry, &inventory);
    settle(&mut rig, 12);
    assert_eq!(contract(&rig, id), booked);
    assert_eq!(money(&rig, account).1, held);
    read_through(&mut rig, &industry, &inventory);
    settle(&mut rig, 1);
    assert!(contract(&rig, id).order.is_some(), "the draft binds");

    // (2) The alloys move, and the ledger that says so does not read.
    let deliver = format!("+works/deliver {id}={ALLOYS} 24");
    let _ = typed_in(&mut rig, captain, &deliver, 0);
    assert_eq!(hold_pool(&mut rig.tw, hold, ALLOYS), 0, "the goods moved");
    let moving = contract(&rig, id);
    assert!(moving.owed.is_some());
    ledgers_through(&mut rig, &dark_ledgers);
    settle(&mut rig, 8);
    assert_eq!(contract(&rig, id), moving, "still owed, and no try spent");
    ledgers_through(&mut rig, &ledgers);
    settle(&mut rig, 1);
    let settled = contract(&rig, id);
    assert_eq!((settled.acts, settled.owed), (1, None));

    // (3) The next restart cannot read the contract.
    let visitor = rig.tw.spawn_player("Visitor");
    let counter = station_room(&rig.tw, STICKNEY, "room.p11_service");
    let key = tacsim::port::works::works_key(id);
    let mut rig = reboot_editing(rig, &key, &[captain, visitor], |doc| {
        doc["quantity"] = serde_json::json!("many");
    });
    for who in [captain, visitor] {
        let at = rig.tw.world_mut().move_to(who, counter);
        at.expect("to the counter");
    }
    let said = run(&mut rig.tw, captain, "+works");
    assert!(
        said.contains(&format!("Order {id}: {STATE_DARK}")),
        "{said}"
    );
    let frame = industry_feed(&mut rig, captain);
    assert_eq!(
        frame["orders"],
        serde_json::json!({
            "rows": [], "total": null, "truncated": false, "record_unreadable": true,
        })
    );
    assert!(frame["open_contract_count"].is_null(), "{frame}");
    for verb in ["cancel", "collect", "buy"] {
        let said = run(&mut rig.tw, captain, &format!("+works/{verb} {id}"));
        assert!(said.contains(ORDER_DARK), "{verb}: {said}");
    }
    let said = run(&mut rig.tw, visitor, "+works");
    assert!(!said.contains(STATE_DARK), "{said}");
    let said = run(&mut rig.tw, visitor, &format!("+works/collect {id}"));
    assert!(said.contains("You have no such order here."), "{said}");
    let frame = industry_feed(&mut rig, visitor);
    assert_eq!(frame["orders"]["record_unreadable"], false);
    assert_eq!(frame["orders"]["total"], 0);
    assert_eq!(frame["open_contract_count"], 0);
}

/// **B-552: an order whose records do not read is never taken for an empty one.** `+works` says
/// it cannot tell, `port.industry` sends null and offers nothing, every verb refuses, and the arm
/// waits; when the records read again the order goes on where it was.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
#[allow(clippy::too_many_lines)]
async fn b552_an_order_that_does_not_read_is_neither_short_nor_closed() {
    let (dark_industry, dark_inventory) = families(&with_the_test_recipes());
    let (mut rig, captain, hold) = captain_with_a_bill();
    let (industry, inventory) = families(&rig);
    let id = booked(&mut rig, captain, "+works/order hauler_plant");
    let out = typed_in(
        &mut rig,
        captain,
        &format!("+works/deliver {id}={ALLOYS} 24"),
        1,
    );
    assert!(out.contains("into order"), "{out}");

    let feed = |rig: &mut Rig| industry_feed(rig, captain);
    let null = serde_json::Value::Null;
    let before = feed(&mut rig);
    let order = &before["orders"]["rows"][0];
    assert_eq!(order["record_unreadable"], false, "{order}");
    assert_eq!(order["phase"], "booked");
    assert_eq!(order["bill"][0]["delivered"], 24);
    assert_eq!(order["bill"][1]["shortfall"], 6);
    assert_eq!(order["can_deliver"], true);
    assert_eq!(order["can_cancel"], true);
    assert_eq!(order["deliver_blocked_text"], null);
    assert_eq!(order["cancel_blocked_text"], null);
    assert_eq!(before["facilities"]["works"]["free_slots"], 2);

    // (1) The escrow does not read. What is delivered is not 0, and nothing more is taken.
    read_through(&mut rig, &industry, &dark_inventory);
    let said = run(&mut rig.tw, captain, "+works");
    assert!(
        said.contains("2 slots, 2 free") && said.contains(STATE_DARK),
        "{said}"
    );
    let seen = feed(&mut rig);
    let order = &seen["orders"]["rows"][0];
    assert_eq!(order["record_unreadable"], true, "{order}");
    for unknown in ["phase", "phase_text", "progress_units", "total_units"] {
        assert_eq!(order[unknown], null, "{unknown}");
    }
    for line in order["bill"].as_array().expect("the bill") {
        assert_eq!(line["delivered"], null, "{line}");
        assert_eq!(line["shortfall"], null, "{line}");
    }
    for flag in ["can_deliver", "can_collect", "can_cancel"] {
        assert_eq!(order[flag], false, "{flag}");
    }
    for act in ["deliver", "collect", "cancel"] {
        assert_eq!(order[format!("{act}_blocked_text")], ORDER_DARK, "{act}");
    }
    for verb in [
        format!("+works/deliver {id}={FITTINGS} 6"),
        format!("+works/deliver {id}=all"),
        format!("+works/buy {id}"),
    ] {
        let said = run(&mut rig.tw, captain, &verb);
        assert!(said.contains(ORDER_DARK), "{verb}: {said}");
        assert!(contract(&rig, id).owed.is_none(), "{verb} moved something");
    }

    // (2) The work order and the slot book do not read. The order may be running or done.
    read_through(&mut rig, &dark_industry, &inventory);
    let said = run(&mut rig.tw, captain, "+works");
    let slots = SLOTS_DARK
        .replace("{front}", "works")
        .replace("{slots}", "2");
    assert!(said.contains(&slots) && said.contains(STATE_DARK), "{said}");
    let seen = feed(&mut rig);
    let works = &seen["facilities"]["works"];
    assert_eq!(works["record_unreadable"], true, "{works}");
    assert_eq!(works["free_slots"], null);
    assert_eq!(works["max_slots"], 2);
    let order = &seen["orders"]["rows"][0];
    assert_eq!(order["record_unreadable"], true, "{order}");
    assert_eq!(order["phase"], null);
    assert_eq!(
        order["bill"][0]["delivered"], null,
        "the work may have used them up"
    );
    assert_eq!(order["can_cancel"], false);
    for verb in ["deliver", "buy", "cancel", "collect"] {
        let line = match verb {
            "deliver" => format!("+works/deliver {id}={FITTINGS} 6"),
            _ => format!("+works/{verb} {id}"),
        };
        let said = run(&mut rig.tw, captain, &line);
        assert!(said.contains(ORDER_DARK), "{line}: {said}");
    }

    // (3) The records read again: the bill is whole and she runs.
    read_through(&mut rig, &industry, &inventory);
    let _ = typed_in(&mut rig, captain, &format!("+works/deliver {id}=all"), 3);
    assert_eq!(*order_of(&mut rig, id).state(), WorkOrderState::Running);
    assert_eq!(hold_pool(&mut rig.tw, hold, ALLOYS), 0);

    // (4) Canceled, with 24 alloys and 6 fittings to come back. While the escrow does not read
    // the arm neither returns nothing nor closes the order over them.
    let said = run(&mut rig.tw, captain, &format!("+works/cancel {id}"));
    let refused = pump(&mut rig);
    assert!(refused.is_empty(), "{refused:?}\n{said}");
    read_through(&mut rig, &industry, &dark_inventory);
    settle(&mut rig, 3);
    let waiting = contract(&rig, id);
    assert_eq!((waiting.closed, waiting.owed.is_none()), (None, true));

    // (5) The bill is on its way back and the work order does not read: how the order closes is
    // not known, so it does not close yet.
    read_through(&mut rig, &industry, &inventory);
    let mut fires = 0;
    while contract(&rig, id).owed.is_none() && contract(&rig, id).closed.is_none() {
        fires += 1;
        assert!(fires < 10, "the arm returns the bill");
        let t = rig.tw.world().now().saturating_add(6);
        rig.tw.set_now(t);
        let _ = rig.tw.fire_due(t.saturating_mul(1_000));
    }
    let refused = pump(&mut rig);
    assert!(refused.is_empty(), "{refused:?}");
    read_through(&mut rig, &dark_industry, &inventory);
    settle(&mut rig, 2);
    assert_eq!(contract(&rig, id).closed, None);
    read_through(&mut rig, &industry, &inventory);
    settle(&mut rig, 2);
    assert_eq!(contract(&rig, id).closed, Some(Close::Cancelled));
    assert_eq!(hold_pool(&mut rig.tw, hold, ALLOYS), 24);
    assert_eq!(hold_pool(&mut rig.tw, hold, FITTINGS), 6);

    // (6) Another is canceled with nothing in its escrow. While the count of its lots does not
    // read, there may be some: it stays open, and the client is offered no collection.
    let id = booked(&mut rig, captain, "+works/order hauler_plant");
    let mut no_count = industry.clone();
    no_count.0.inventory.lot_census = dark_industry.0.inventory.lot_census.clone();
    let said = run(&mut rig.tw, captain, &format!("+works/cancel {id}"));
    let refused = pump(&mut rig);
    assert!(refused.is_empty(), "{refused:?}\n{said}");
    read_through(&mut rig, &no_count, &inventory);
    settle(&mut rig, 3);
    assert_eq!(contract(&rig, id).closed, None);
    let seen = feed(&mut rig);
    let order = &seen["orders"]["rows"][0];
    assert_eq!(order["phase"], "canceled", "{order}");
    assert_eq!(order["record_unreadable"], true, "{order}");
    let said = run(&mut rig.tw, captain, &format!("+works/collect {id}"));
    assert!(said.contains(ORDER_DARK), "{said}");

    // (7) The count says that it holds no lot, so nobody walks the lots of the whole game for it,
    // and that they do not read is nothing to it.
    let mut no_lots = industry.clone();
    no_lots.0.inventory.lots = dark_industry.0.inventory.lots.clone();
    read_through(&mut rig, &no_lots, &inventory);
    assert_eq!(
        feed(&mut rig)["orders"]["rows"][0]["record_unreadable"],
        false
    );
    settle(&mut rig, 2);
    assert_eq!(contract(&rig, id).closed, Some(Close::Cancelled));
}
