//! **Doc 53c, Q-53-37: where the cargo of a lost ship may come in.**
//!
//! `@salvage/recover` took a lot out of a lost ship into any vault that the player may use, at any
//! port. Now it comes in only into a hold or a locker at the port where they stand, wherever the ship
//! drifts, and the cargo of a ship under a charter of the Co-op does not come in at all: its share is
//! taken when the cargo is sold. Staff are not asked.
//!
//! **Seeds** (doc 43 rule 2.3 #4): the lots aboard, and the loss itself, which is the end of a voyage
//! that a fight ends in play (`mush_sim::fail_carrier_journey`). The rest is commands.

use mush_core::{GOD, LIMBO, ObjId};
use mush_economy::VaultId;
use mush_inventory::LotId;
use tacsim::port::HullRow;
use tacsim::port::market::{LOCKER_ELSEWHERE, RECOVER_CHARTER_CARGO, RECOVER_NOT_AT_VENUE};

use crate::driving_rig::{
    Rig, board, drain, file_and_launch, handles, hold_vault_of, land_quietly, load, run, seed_lot,
    staff_hand, station_room, stocked, teleport, typed,
};
use crate::ex1b_venue::locker_vault;
use crate::hull_resale_ex2::{captain, exchange, owner_of_her};

/// `pilot` sails for Stickney, and the ship is lost on the way. Staff bring them to Ceres.
pub(crate) fn lose(rig: &mut Rig, pilot: ObjId, row: &HullRow, seed: u64) {
    load(rig, row, 60, 40, seed);
    board(rig, pilot);
    let hull = ObjId(row.hull);
    let _ = file_and_launch(rig, pilot, hull, "+ship/undock stickney");
    assert!(staff_hand(rig, |ctx| {
        let lost = mush_sim::fail_carrier_journey(ctx, hull, "her drive is gone");
        let _ = mush_sim::unplace(ctx, pilot, "staff");
        lost
    }));
    exchange(rig, pilot);
}

/// The vault that `lot` lies in.
fn vault_of(rig: &mut Rig, lot: LotId) -> VaultId {
    let families = handles(&rig.tw).inventory.expect("the inventory");
    let lot = typed(&mut rig.tw, &families.lots, &lot).expect("the lot");
    lot.endpoint().vault()
}

/// `who` recovers `lot` out of `from` into `to`: what they are told, and whether it is done.
fn recover(
    rig: &mut Rig,
    who: ObjId,
    (hull, from): (u32, VaultId),
    lot: LotId,
    to: VaultId,
) -> (String, bool) {
    let before = vault_of(rig, lot);
    let line = format!("@salvage/recover {hull}/{}/{lot}={}", from.0, to.0);
    let out = run(&mut rig.tw, who, &line);
    let queued = drain(&mut rig.tw);
    land_quietly(rig, &queued);
    let now = vault_of(rig, lot);
    let done = now != before;
    assert!(!done || now == to, "{out}");
    assert_eq!(done, !queued.is_empty(), "a refusal comes at once: {out}");
    (out, done)
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn the_cargo_of_a_lost_ship_comes_in_where_her_owner_stands() {
    let mut rig = stocked();
    let (owner, row) = owner_of_her(&mut rig, "Owner", 81, "Grey Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    exchange(&mut rig, owner);
    let _ = run(&mut rig.tw, owner, "+locker/open");
    let locker = locker_vault(&rig, owner).expect("a locker");
    let [first, second] = [0xf1, 0xf2].map(LotId);
    for lot in [first, second] {
        seed_lot(&mut rig, hold, "metals", 2, lot);
    }
    let wreck = (row.hull, hold);
    let (out, done) = recover(&mut rig, owner, wreck, first, locker);
    assert!(!done && out.contains("There is no such wreck."), "{out}");

    lose(&mut rig, owner, &row, 9_100);
    // Between ports, and at another one than that of the vault.
    teleport(&mut rig.tw, owner, LIMBO);
    let (out, done) = recover(&mut rig, owner, wreck, first, locker);
    assert!(!done && out.contains(RECOVER_NOT_AT_VENUE), "{out}");
    let stickney = station_room(&rig.tw, "stickney_port", "room.p01_berth_gallery");
    teleport(&mut rig.tw, owner, stickney);
    let (out, done) = recover(&mut rig, owner, wreck, first, locker);
    let elsewhere = LOCKER_ELSEWHERE.replace("{port}", "Stickney Yards");
    assert!(!done && out.contains(&elsewhere), "{out}");
    // A lot that does not lie there reads as a ship that is not lost.
    exchange(&mut rig, owner);
    let (out, done) = recover(&mut rig, owner, (row.hull, locker), first, hold);
    assert!(!done && out.contains("There is no such wreck."), "{out}");

    let (out, done) = recover(&mut rig, owner, wreck, first, locker);
    assert!(done, "{out}");
    // Staff put it where they are told to, from anywhere.
    let (out, done) = recover(&mut rig, GOD, wreck, second, locker);
    assert!(done, "{out}");
}

/// **An owner whose ship is one of many that are lost recovers her cargo** (doc 53 unit SF1): forty
/// were lost before her and nobody brought them in.
#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn sf1_forty_other_lost_ships_do_not_hide_hers() {
    let mut rig = stocked();
    let (owner, row) = owner_of_her(&mut rig, "Owner", 83, "Grey Tern");
    let hold = hold_vault_of(&rig.tw, &row);
    exchange(&mut rig, owner);
    let _ = run(&mut rig.tw, owner, "+locker/open");
    let locker = locker_vault(&rig, owner).expect("a locker");
    let lot = LotId(0xf4);
    seed_lot(&mut rig, hold, "metals", 2, lot);
    lose(&mut rig, owner, &row, 9_140);
    let book = rig.tw.world_mut();
    let book = book.module_state_mut::<mush_sim::JourneyBook>();
    let book = book.expect("the journeys");
    let lost = book.get(ObjId(row.hull)).expect("her last").clone();
    for other in 1..=40 {
        assert!(other < row.hull);
        book.journeys.insert(ObjId(other), lost.clone());
    }
    let status = run(&mut rig.tw, owner, "@salvage/status");
    assert!(status.contains(&format!("Wreck #{}", row.hull)), "{status}");
    let (out, done) = recover(&mut rig, owner, (row.hull, hold), lot, locker);
    assert!(done, "{out}");
}

#[tokio::test(flavor = "multi_thread", worker_threads = 2)]
async fn the_cargo_of_a_chartered_ship_stays_with_her() {
    let mut rig = stocked();
    let (pilot, row) = captain(&mut rig, "Pilot", 82, "Salt Moth");
    let hold = hold_vault_of(&rig.tw, &row);
    exchange(&mut rig, pilot);
    let _ = run(&mut rig.tw, pilot, "+locker/open");
    let locker = locker_vault(&rig, pilot).expect("a locker");
    let lot = LotId(0xf3);
    seed_lot(&mut rig, hold, "metals", 2, lot);
    lose(&mut rig, pilot, &row, 9_120);
    let status = run(&mut rig.tw, pilot, "@salvage/status");
    assert!(status.contains(&format!("Wreck #{}", row.hull)), "{status}");
    let (out, done) = recover(&mut rig, pilot, (row.hull, hold), lot, locker);
    let line = RECOVER_CHARTER_CARGO.replace("{name}", "Salt Moth");
    assert!(!done && out.contains(&line), "{out}");
    assert_eq!(vault_of(&mut rig, lot), hold);
}
