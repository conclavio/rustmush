#![cfg(test)]
//! **Q-53-12: `+helm/repair` is a patch** (review 53a B-219). It takes 30 real seconds for one
//! subsystem, a new hit there stops it, it lasts for the fight, and the damage goes back on her
//! record at check-in.

use mush_core::ObjId;

use super::*;
use crate::space::custody;

const ID: &str = "hull.77";

/// A stock hull alone in a bubble.
fn alone(ship: SpaceShipState) -> LocalSpaceBubble {
    let mut bubble = LocalSpaceBubble::new("b.patch", "kirkwood", "Patch", 1_000);
    bubble.insert_ship(ship);
    bubble
}

fn dray() -> SpaceShipState {
    let party = PartyId::nth(0).expect("the arena letters a first party");
    SpaceShipState::new_dray(ID, "Salt Moth", party, [0; 3], [0; 3])
}

fn step(bubble: &mut LocalSpaceBubble, ms: u32) -> Vec<SpaceCombatEvent> {
    bubble.step_wall_ms_at(ms, 1_000).events
}

fn patched(crit: SubsystemCrit) -> SpaceCombatEvent {
    SpaceCombatEvent::SubsystemPatched {
        ship_id: ID.to_owned(),
        crit,
    }
}

fn lost(crit: SubsystemCrit) -> SpaceCombatEvent {
    SpaceCombatEvent::SubsystemPatchLost {
        ship_id: ID.to_owned(),
        crit,
    }
}

#[test]
fn b219_a_patch_takes_thirty_seconds_one_subsystem_at_a_time() {
    let mut ship = dray();
    // Her rear armor holds 60, so 100 reaches her hull and her drive, 50 each.
    let _ = ship.apply_damage(FacetBand::Rear, 160);
    assert_eq!(
        ship.crits,
        [SubsystemCrit::RadiatorDamaged, SubsystemCrit::DriveDegraded]
    );
    let mut bubble = alone(ship);
    let sound = bubble.state_hash();
    bubble
        .order_patch(ID, SubsystemCrit::DriveDegraded)
        .expect("in hand");
    assert_ne!(bubble.state_hash(), sound, "a replay sees the patch");
    bubble
        .order_patch(ID, SubsystemCrit::RadiatorDamaged)
        .expect("behind it");
    bubble
        .order_patch(ID, SubsystemCrit::DriveDegraded)
        .expect("asked again");
    assert_eq!(bubble.ships[ID].patches.len(), 2);
    assert!(
        bubble
            .order_patch(ID, SubsystemCrit::SensorDegraded)
            .is_err()
    );

    assert!(step(&mut bubble, PATCH_WORK_MS - 250).is_empty());
    assert_eq!(bubble.ships[ID].crits.len(), 2, "nothing is patched yet");
    assert_eq!(
        step(&mut bubble, 250),
        [patched(SubsystemCrit::DriveDegraded)]
    );
    assert_eq!(bubble.ships[ID].crits, [SubsystemCrit::RadiatorDamaged]);
    assert!(step(&mut bubble, PATCH_WORK_MS - 250).is_empty());
    assert_eq!(
        step(&mut bubble, 250),
        [patched(SubsystemCrit::RadiatorDamaged)]
    );
    assert!(bubble.ships[ID].crits.is_empty());
}

#[test]
fn b219_only_a_hit_on_that_subsystem_stops_the_work() {
    let mut ship = dray();
    let _ = ship.apply_damage(FacetBand::Rear, 160);
    let mut bubble = alone(ship);
    for crit in [SubsystemCrit::DriveDegraded, SubsystemCrit::RadiatorDamaged] {
        bubble.order_patch(ID, crit).expect("in hand");
    }
    let _ = step(&mut bubble, 10_000);
    // Her flank armor takes this one whole: nothing under it is hit.
    let ship = bubble.ships.get_mut(ID).expect("her ship");
    assert_eq!(ship.apply_damage(FacetBand::Left, 20).2, 0);
    // This one reaches her hull and not her drive.
    let _ = ship.apply_damage(FacetBand::Front, 130);
    assert_eq!(
        step(&mut bubble, 250),
        [lost(SubsystemCrit::RadiatorDamaged)]
    );
    assert_eq!(
        bubble.ships[ID].patches.len(),
        1,
        "the work on her drive goes on"
    );
    // A small hit from astern reaches both.
    let ship = bubble.ships.get_mut(ID).expect("her ship");
    let _ = ship.apply_damage(FacetBand::Rear, 10);
    assert_eq!(step(&mut bubble, 250), [lost(SubsystemCrit::DriveDegraded)]);
    assert!(step(&mut bubble, PATCH_WORK_MS).is_empty());
    assert_eq!(bubble.ships[ID].crits.len(), 2, "both faults stand");
}

#[test]
fn b219_old_damage_does_not_undo_a_patch_and_a_new_crit_does() {
    let mut ship = dray();
    let _ = ship.apply_damage(FacetBand::Rear, 160);
    let mut bubble = alone(ship);
    bubble
        .order_patch(ID, SubsystemCrit::DriveDegraded)
        .expect("in hand");
    let _ = step(&mut bubble, PATCH_WORK_MS);
    // Her drive had lost 50 internals, past the 25 that raise the crit. The next hits, one on her
    // armor and one that takes 5 more, brought it back before.
    let ship = bubble.ships.get_mut(ID).expect("her ship");
    let _ = ship.apply_damage(FacetBand::Left, 1);
    let _ = ship.apply_damage(FacetBand::Rear, 10);
    assert_eq!(ship.crits, [SubsystemCrit::RadiatorDamaged]);
    assert!(step(&mut bubble, 250).is_empty(), "the patch holds");
    // Two more of 20, half of each on her drive: 25 since the patch, a new crit.
    let ship = bubble.ships.get_mut(ID).expect("her ship");
    let _ = ship.apply_damage(FacetBand::Rear, 20);
    assert!(!ship.crits.contains(&SubsystemCrit::DriveDegraded));
    let _ = ship.apply_damage(FacetBand::Rear, 20);
    assert!(ship.crits.contains(&SubsystemCrit::DriveDegraded));
    assert_eq!(step(&mut bubble, 250), [lost(SubsystemCrit::DriveDegraded)]);
    // It is damage like any other, and can be patched again.
    bubble
        .order_patch(ID, SubsystemCrit::DriveDegraded)
        .expect("in hand again");
}

#[test]
fn b219_a_lost_point_defense_patch_takes_its_mounts_down_again() {
    let mut ship = dray();
    // Two hits from ahead strip both her mounts, one each.
    let _ = ship.apply_damage(FacetBand::Front, 145);
    let _ = ship.apply_damage(FacetBand::Front, 25);
    assert_eq!(ship.pdcs.len(), 2);
    assert!(ship.pdcs.iter().all(|pdc| !pdc.operational));
    let mut bubble = alone(ship);
    bubble
        .order_patch(ID, SubsystemCrit::PdcOffline)
        .expect("in hand");
    let _ = step(&mut bubble, PATCH_WORK_MS);
    let ship = bubble.ships.get_mut(ID).expect("her ship");
    for pdc in &ship.pdcs {
        assert!(pdc.operational && ship.pdc_stripped(&pdc.id), "by a patch");
    }
    // One more hit strips one mount, and the patch that held the other goes with it.
    let _ = ship.apply_damage(FacetBand::Front, 25);
    assert!(ship.crits.contains(&SubsystemCrit::PdcOffline));
    assert!(ship.pdcs.iter().all(|pdc| !pdc.operational));
}

/// What the bay reads is her record, and it is the same whether or not a crew patched her: its
/// quote mends her power part for the drive and radiator crits, and has a line and a price of its
/// own for each of the other two. The next bubble starts with all four, and her stripped mount down.
#[test]
fn b219_check_in_puts_the_patched_damage_back_on_her_record() {
    let (unit, spec) =
        custody::instantiate_stock_space_unit(ObjId(77), "tacsim.unit.dray").expect("a stock Dray");
    let out = |unit: &mush_tactics::TacticalUnit| {
        let party = PartyId::nth(0).expect("the arena letters a first party");
        custody::space_ship_from_tactical_unit(unit, ID, "Salt Moth", party, [0; 3], [0; 3])
            .expect("her ship")
    };
    let mut ship = out(&unit);
    let _ = ship.apply_damage(FacetBand::Front, 200);
    let hurt = ship.crits.clone();
    assert_eq!(hurt.len(), 4, "{hurt:?}");
    let down: Vec<bool> = ship.pdcs.iter().map(|pdc| !pdc.operational).collect();
    let mut bubble = alone(ship);
    for crit in &hurt {
        bubble.order_patch(ID, *crit).expect("in hand");
    }
    // The same fight, but her crew never touches the damage.
    let mut neglected = bubble.ships[ID].clone();
    neglected.patches.clear();
    let mut neglected = alone(neglected);
    let _ = step(&mut neglected, 4 * PATCH_WORK_MS);
    let _ = step(&mut bubble, 4 * PATCH_WORK_MS);
    let ship = &bubble.ships[ID];
    assert!(ship.crits.is_empty() && ship.pdcs.iter().all(|pdc| pdc.operational));

    let check_in = |ship: &SpaceShipState| {
        custody::build_space_damage_mutation_plan(&unit, ship, Some(&spec), 60_000)
            .expect("her check-in plan")
            .0
    };
    let after = check_in(ship);
    assert_eq!(after, check_in(&neglected.ships[ID]));
    let mends = |unit: &mush_tactics::TacticalUnit| {
        let tariff = crate::definitions::workshop::workshop_tariff().expect("the tariff");
        let quote = crate::port::bay_work::jobs::quote(
            unit,
            &spec,
            &crate::field_ops::anatomy_for_unit_spec(&spec).expect("her anatomy"),
            &crate::builtin_definitions().expect("the catalog"),
            &crate::definitions::goods::goods_table().expect("the goods"),
            &tariff,
            crate::port::bay_work::FacilityClass::Workshop,
        )
        .expect("her quote");
        let mends = quote.select("mend").unwrap_or_default();
        for job in &mends {
            assert_eq!(job.cost_minor, tariff.cost_repair_component);
            assert_eq!(job.secs, tariff.duration_ic_repair_component);
        }
        let words = mends.iter().map(|job| job.job.selector());
        words.collect::<Vec<_>>()
    };
    assert!(mends(&unit).is_empty());
    assert_eq!(mends(&after), ["mend:power", "crit:pdc", "crit:sensor"]);
    let again = out(&after);
    for crit in hurt {
        assert!(again.crits.contains(&crit), "{crit:?} is on her record");
    }
    let again_down: Vec<bool> = again.pdcs.iter().map(|pdc| !pdc.operational).collect();
    assert_eq!(again_down, down);
    assert!(again.patches.is_empty());
}
