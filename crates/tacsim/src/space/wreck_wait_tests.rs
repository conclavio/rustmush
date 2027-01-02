//! The wait beside a disabled ship, in one bubble and without the world's clock.

#![cfg(test)]

use mush_core::GOD;
use serde_json::json;

use super::*;
use crate::space::bubble::{EmconPosture, LocalSpaceBubble, admitted_party};
use crate::space::tick::interdictor_tests::{INTERDICTOR, interdiction};
use crate::space::tick::{
    CARRIER_PARTY, INTERDICTOR_PARTY, SALVAGE_HOLD_TIMEOUT_WALL_S, step_derelict_approach_in_bubble,
};

const HER: ObjId = ObjId(20);
const FRIEND: ObjId = ObjId(21);
const AT: [i64; 3] = [6_000, 0, 0];
/// So far off that no sensor of a small ship holds it.
const FAR: [i64; 3] = [900_000_000, 0, 0];

fn derelict() -> HullStatus {
    HullStatus::DisabledDerelict {
        epoch_open: true,
        life_support_remaining_s: 3_600,
    }
}

/// `HER` in an encounter, `AT` from an interdictor that is disabled.
fn won() -> ActiveInterdictionBubble {
    let mut active = interdiction(&[(HER, CARRIER_PARTY, AT, [0, 0, 0])]);
    set_interdictor(&mut active, derelict(), EmconPosture::Standard, [0, 0, 0]);
    active
}

fn set_interdictor(
    active: &mut ActiveInterdictionBubble,
    status: HullStatus,
    emcon: EmconPosture,
    at: [i64; 3],
) {
    let ships = &mut active.bubble.ships;
    let ship = ships.get_mut(INTERDICTOR).expect("the interdictor");
    (ship.status, ship.emcon, ship.pos_m) = (status, emcon, at);
}

/// A hostile ship `id` beside the others, disabled or not.
fn add_hostile(active: &mut ActiveInterdictionBubble, id: &str, status: HullStatus, at: [i64; 3]) {
    let mut ship = SpaceShipState::new_corvette(id, id, INTERDICTOR_PARTY, at, [0, 0, 0]);
    ship.status = status;
    if at == FAR {
        ship.emcon = EmconPosture::Ghost;
    }
    active.bubble.insert_ship(ship);
}

fn tick(active: &mut ActiveInterdictionBubble, at: i64) -> Vec<ObjId> {
    let _ = active.lapse_holds(at);
    active.track_wreck_waits(at, false, &BTreeSet::new())
}

/// The first second from `from` on which `hull` may go on.
fn goes_on_at(active: &mut ActiveInterdictionBubble, hull: ObjId, from: i64) -> i64 {
    for at in from..from + 400 {
        let _ = tick(active, at);
        if active.is_carrier_clear_to_resume(hull) {
            return at;
        }
    }
    panic!("the ship never goes on");
}

fn stay(active: &ActiveInterdictionBubble, hull: ObjId) -> &WreckStay {
    &active.carriers[&hull].wreck
}

fn left(active: &ActiveInterdictionBubble, hull: ObjId) -> Option<i64> {
    stay(active, hull).wait.map(|wait| wait.left_s)
}

#[test]
fn a_won_encounter_waits_thirty_seconds_and_no_second_less() {
    let mut active = won();
    assert!(active.is_carrier_clear_to_resume(HER), "the fight is over");
    assert_eq!(tick(&mut active, 100), [HER], "the crew is told once");
    assert_eq!(left(&active, HER), Some(WRECK_WAIT_WALL_S));
    assert_eq!(active.adaptive_step_wall_ms(), 1_000, "the helm answers");
    for at in 101..130 {
        assert!(tick(&mut active, at).is_empty());
        assert_eq!(left(&active, HER), Some(130 - at));
        assert!(!active.is_carrier_clear_to_resume(HER), "at {at}");
    }
    assert!(tick(&mut active, 130).is_empty());
    assert!(active.is_carrier_clear_to_resume(HER));
    assert!(tick(&mut active, 131).is_empty(), "it runs once");
    assert!(active.is_carrier_clear_to_resume(HER));
}

#[test]
fn nothing_waits_where_no_disabled_ship_is_in_sight() {
    // A disabled ship that the sensors do not hold.
    let mut active = won();
    set_interdictor(&mut active, derelict(), EmconPosture::Ghost, FAR);
    assert!(!active.sees_a_wreck(HER));
    assert_eq!(goes_on_at(&mut active, HER, 100), 100);
    assert_eq!(stay(&active, HER), &WreckStay::default());

    // The interdictor has stood her down.
    let mut active = won();
    let lit = EmconPosture::Standard;
    set_interdictor(&mut active, HullStatus::Operational, lit, [0, 0, 0]);
    let _ = tick(&mut active, 100);
    assert!(!active.is_carrier_clear_to_resume(HER));
    for (a, b) in [
        (CARRIER_PARTY, INTERDICTOR_PARTY),
        (INTERDICTOR_PARTY, CARRIER_PARTY),
    ] {
        active.bubble.set_party_relation(a, b, None);
    }
    assert_eq!(goes_on_at(&mut active, HER, 101), 101);
}

/// Another ship comes during the wait: the wait is forgotten, and begins anew after that fight.
#[test]
fn a_fight_that_begins_again_ends_the_wait_and_the_next_one_is_whole() {
    let mut active = won();
    for at in 100..120 {
        let _ = tick(&mut active, at);
    }
    add_hostile(
        &mut active,
        "raider",
        HullStatus::Operational,
        [0, 9_000, 0],
    );
    let _ = tick(&mut active, 120);
    assert_eq!(stay(&active, HER), &WreckStay::default());
    for at in 121..200 {
        assert!(tick(&mut active, at).is_empty());
        assert!(!active.is_carrier_clear_to_resume(HER));
    }
    active.bubble.ships.get_mut("raider").expect("it").status = derelict();
    assert_eq!(goes_on_at(&mut active, HER, 200), 200 + WRECK_WAIT_WALL_S);

    // So does one that comes when the wait is over and she is still here.
    active.bubble.ships.get_mut("raider").expect("it").status = HullStatus::Operational;
    let _ = tick(&mut active, 231);
    active.bubble.ships.get_mut("raider").expect("it").status = derelict();
    assert_eq!(goes_on_at(&mut active, HER, 232), 232 + WRECK_WAIT_WALL_S);
}

/// **A ship in the dark changes nothing that her crew can read**: not the line that they are told,
/// not the seconds, not whether an order can be given. Only the encounter stays open, as before.
#[test]
fn a_ship_that_the_sensors_do_not_hold_does_not_show_in_the_wait() {
    for press_at in [None, Some(110)] {
        let mut alone = won();
        let mut watched = won();
        add_hostile(&mut watched, "lurker", HullStatus::Operational, FAR);
        let held = observe(&watched, "lurker");
        assert!(!held, "the sensors do not hold it");
        for at in 100..200 {
            assert_eq!(tick(&mut alone, at), tick(&mut watched, at), "at {at}");
            if press_at == Some(at) {
                for active in [&mut alone, &mut watched] {
                    active.begin_approach(HER, INTERDICTOR.to_owned(), at + 60);
                }
            }
            assert_eq!(alone.carriers, watched.carriers, "at {at}");
            if alone.is_carrier_clear_to_resume(HER) {
                break;
            }
        }
        assert!(alone.is_carrier_clear_to_resume(HER));
        assert!(!watched.is_carrier_clear_to_resume(HER));
    }
}

fn observe(active: &ActiveInterdictionBubble, id: &str) -> bool {
    let ships = &active.bubble.ships;
    is_bubble_ship_detected(
        &ships[active.carrier_ship_id_for(HER)],
        &ships[id],
        active.bubble.ic_timestamp_s,
    )
}

#[test]
fn of_two_ships_one_may_go_on_and_the_other_waits() {
    let other = admitted_party(3);
    let mut active = interdiction(&[
        (HER, CARRIER_PARTY, AT, [0, 0, 0]),
        (FRIEND, other, [0, 6_000, 0], [0, 0, 0]),
    ]);
    set_interdictor(&mut active, derelict(), EmconPosture::Standard, [0, 0, 0]);
    assert_eq!(tick(&mut active, 100), [HER, FRIEND]);
    let _ = tick(&mut active, 101);
    active.end_stay(HER);
    let _ = tick(&mut active, 102);
    assert!(active.is_carrier_clear_to_resume(HER));
    assert!(!active.is_carrier_clear_to_resume(FRIEND));
    assert_eq!(left(&active, FRIEND), Some(28));
    let _ = active.carriers.remove(&HER);
    assert_eq!(goes_on_at(&mut active, FRIEND, 103), 130);
}

#[test]
fn an_approach_holds_sixty_seconds_from_each_press_beside_the_wait() {
    let mut active = won();
    for at in 100..130 {
        let _ = tick(&mut active, at);
    }
    let until = 129 + SALVAGE_HOLD_TIMEOUT_WALL_S;
    active.begin_approach(HER, INTERDICTOR.to_owned(), until);
    assert_eq!(goes_on_at(&mut active, HER, 130), 189);

    // A press anew counts anew, and one early in the wait outlasts it.
    let mut active = won();
    for at in 100..106 {
        let _ = tick(&mut active, at);
    }
    for press in [105, 140] {
        active.begin_approach(HER, INTERDICTOR.to_owned(), press + 60);
        for at in press + 1..press + 35 {
            let _ = tick(&mut active, at);
            assert!(!active.is_carrier_clear_to_resume(HER));
        }
    }
    assert_eq!(goes_on_at(&mut active, HER, 175), 200);
    assert_eq!(stay(&active, HER).approach_ship_id, None);
}

#[test]
fn a_docking_or_a_collar_that_ends_begins_the_wait_anew() {
    let busy = BTreeSet::from([HER]);
    let mut active = won();
    for at in 100..125 {
        let _ = tick(&mut active, at);
    }
    for at in 125..150 {
        assert!(active.track_wreck_waits(at, false, &busy).is_empty());
        assert_eq!(stay(&active, HER), &WreckStay::default());
    }
    assert_eq!(goes_on_at(&mut active, HER, 150), 150 + WRECK_WAIT_WALL_S);

    // Also after a wait that was over, and for a docking that lies between two ticks.
    active
        .carriers
        .get_mut(&HER)
        .expect("she is here")
        .wreck
        .forget_wait();
    assert_eq!(goes_on_at(&mut active, HER, 181), 181 + WRECK_WAIT_WALL_S);
}

/// A restart, a stall and a frozen world take no second of the choice away.
#[test]
fn the_wait_counts_only_the_seconds_in_which_somebody_could_choose() {
    let mut active = won();
    for at in 100..110 {
        let _ = tick(&mut active, at);
    }
    assert_eq!(left(&active, HER), Some(21));
    let kept = serde_json::to_string(&active).expect("it is stored");
    let mut active: ActiveInterdictionBubble = serde_json::from_str(&kept).expect("and read");
    let _ = tick(&mut active, 5_000);
    assert_eq!(left(&active, HER), Some(21 - WRECK_WAIT_TICK_MAX_S));
    for at in 5_001..5_100 {
        let _ = active.track_wreck_waits(at, true, &BTreeSet::new());
        assert_eq!(left(&active, HER), Some(19), "the world stands still");
    }
    let _ = tick(&mut active, 40);
    assert_eq!(left(&active, HER), Some(19), "a clock that is put back");
    assert_eq!(goes_on_at(&mut active, HER, 41), 59);
}

#[test]
fn a_stored_encounter_without_the_fields_reads_on() {
    let active = won();
    let kept = serde_json::to_value(&active).expect("it is stored");
    assert!(!kept.to_string().contains("\"wreck\""), "nothing to keep");
    let mut read: ActiveInterdictionBubble = serde_json::from_value(kept).expect("and read");
    assert_eq!(read.carriers, active.carriers);
    assert_eq!(goes_on_at(&mut read, HER, 100), 100 + WRECK_WAIT_WALL_S);
}

fn meant(active: &ActiveInterdictionBubble, word: &str) -> Option<String> {
    meant_derelict(active, HER, word).map(|meant| meant.ship_id)
}

#[test]
fn a_named_wreck_is_the_one_and_the_word_is_the_lock_or_the_nearest() {
    let mut active = won();
    add_hostile(&mut active, "a_far_hulk", derelict(), [0, 30_000, 0]);
    add_hostile(&mut active, "a_dark_hulk", derelict(), FAR);
    add_hostile(
        &mut active,
        "b_raider",
        HullStatus::Operational,
        [5_000, 0, 0],
    );
    let nearest = Some(INTERDICTOR.to_owned());
    assert_eq!(meant(&active, "derelict"), nearest);
    assert_eq!(meant(&active, "a_far_hulk").as_deref(), Some("a_far_hulk"));
    assert_eq!(meant(&active, "FAR_HULK").as_deref(), Some("a_far_hulk"));
    assert_eq!(meant(&active, "a_dark_hulk"), None, "nobody sees it");
    let works = meant_derelict(&active, HER, "b_raider").expect("it is in sight");
    assert!(!works.disabled);

    let own = active.carrier_ship_id_for(HER).to_owned();
    for (lock, wanted) in [
        ("a_far_hulk", "a_far_hulk"),
        ("b_raider", INTERDICTOR),
        ("a_dark_hulk", INTERDICTOR),
    ] {
        let ship = active.bubble.ships.get_mut(&own).expect("her ship");
        ship.locked_target_id = Some(lock.to_owned());
        assert_eq!(
            meant(&active, "derelict").as_deref(),
            Some(wanted),
            "{lock}"
        );
    }
}

/// It used to fly to the nearest wreck, whichever the pilot had named.
#[test]
fn an_approach_flies_to_the_wreck_that_was_named() {
    let flown = |named: Option<&str>| {
        let mut active = won();
        add_hostile(&mut active, "a_far_hulk", derelict(), [0, 30_000, 0]);
        let ship_id = active.carrier_ship_id_for(HER).to_owned();
        let ship = active.bubble.ships.get_mut(&ship_id).expect("her ship");
        (ship.propellant_kg, ship.delta_v_mps) = (40_000, 4_000);
        active.begin_approach(HER, named.unwrap_or("gone").to_owned(), 160);
        for _ in 0..60 {
            step_derelict_approach_in_bubble(&mut active, 1_000);
        }
        assert!(!active.carriers[&HER].approaching_derelict, "it is there");
        let ships = &active.bubble.ships;
        let mut wrecks = [INTERDICTOR, "a_far_hulk"].into_iter();
        wrecks.find(|id| distance_3d_m(ships[&ship_id].pos_m, ships[*id].pos_m) < 1_000)
    };
    assert_eq!(flown(Some("a_far_hulk")), Some("a_far_hulk"));
    assert_eq!(flown(Some(INTERDICTOR)), Some(INTERDICTOR));
    assert_eq!(flown(None), Some(INTERDICTOR), "the nearest, as before");
}

/// A book of `active` in a world, for what a frame says to `HER` crew.
fn world_with(active: ActiveInterdictionBubble) -> mush_testkit::TestWorld {
    let mut tw = crate::port_feed_wire::test_rig::wired_world();
    let w = tw.world_mut();
    let book = w.module_state_mut::<SpaceBubbleBook>().expect("the book");
    book.by_domain.insert(active.domain, active);
    tw
}

fn contacts_of(active: &ActiveInterdictionBubble) -> Vec<Value> {
    let bubble: &LocalSpaceBubble = &active.bubble;
    let frame = bubble.cockpit_feed(active.carrier_ship_id_for(HER));
    frame.expect("her frame").contacts
}

#[test]
fn the_interdictor_hails_lets_go_and_does_not_a_second_time() {
    let lit = EmconPosture::Standard;
    let says = |active: &ActiveInterdictionBubble| {
        let contacts = contacts_of(active);
        let tw = world_with(active.clone());
        json!(interdictor_feed(tw.world(), HER, &contacts))
    };
    let mut active = won();
    assert_eq!(says(&active), Value::Null, "a wreck hails nobody");
    set_interdictor(&mut active, HullStatus::Operational, lit, [0, 0, 0]);
    let hail = json!({ "id": INTERDICTOR, "state": "hails", "under_mps": 10 });
    assert_eq!(says(&active), hail);
    active.stood_down.insert(HER);
    assert_eq!(says(&active)["state"], "again");
    active
        .bubble
        .set_party_relation(INTERDICTOR_PARTY, CARRIER_PARTY, None);
    assert_eq!(says(&active)["state"], "let_go");
    // One that the sensors do not hold is not named, whatever it has done.
    set_interdictor(
        &mut active,
        HullStatus::Operational,
        EmconPosture::Ghost,
        FAR,
    );
    assert_eq!(says(&active), Value::Null);
}

#[test]
fn the_frame_says_the_seconds_of_the_wait_or_what_holds_the_ship() {
    let says = |active: &ActiveInterdictionBubble, now: i64| {
        let contacts = contacts_of(active);
        let mut tw = world_with(active.clone());
        tw.set_now(now);
        let (wait, hold) = stay_feed(tw.world(), HER, &contacts);
        (wait, json!(hold))
    };
    let mut active = won();
    assert_eq!(says(&active, 99), (None, Value::Null));
    let _ = tick(&mut active, 100);
    let _ = tick(&mut active, 106);
    assert_eq!(says(&active, 106), (Some(28), Value::Null));
    active.begin_approach(HER, INTERDICTOR.to_owned(), 160);
    let hold = json!({ "id": INTERDICTOR, "flies": true, "left_s": 50 });
    assert_eq!(says(&active, 110), (None, hold));
    // A burn of the pilot ends the flight, and the hold runs on.
    assert!(active.end_approach_flight(HER));
    assert!(!active.end_approach_flight(HER));
    let hold = json!({ "id": INTERDICTOR, "flies": false, "left_s": 40 });
    assert_eq!(says(&active, 120), (None, hold));
    // The wreck drifts out of sight.
    set_interdictor(&mut active, derelict(), EmconPosture::Ghost, FAR);
    assert_eq!(says(&active, 120).1["id"], Value::Null);
    active.end_stay(HER);
    assert_eq!(says(&active, 121), (None, Value::Null));
}

/// What keeps her is her own: a docking, a wreck in the collar, or nothing.
#[test]
fn going_on_is_refused_by_what_is_her_own_alone() {
    let gate = |tw: &mush_testkit::TestWorld| {
        let answer = resume_gate(tw.world(), HER);
        answer.err().map(|refusal| refusal.to_string())
    };
    let nothing = "Nothing waits here. The voyage goes on by itself once the encounter is over.";
    let mut fight = won();
    set_interdictor(
        &mut fight,
        HullStatus::Operational,
        EmconPosture::Standard,
        [0, 0, 0],
    );
    assert_eq!(gate(&world_with(fight)).as_deref(), Some(nothing));
    let elsewhere = crate::port_feed_wire::test_rig::wired_world();
    assert_eq!(gate(&elsewhere).as_deref(), Some(nothing));

    let mut active = won();
    let _ = tick(&mut active, 100);
    let mut tw = world_with(active);
    assert_eq!(gate(&tw), None);
    let w = tw.world_mut();
    let wreck = w.create(mush_core::ObjKind::Thing, "Drifter", GOD, None);
    let wreck = wreck.expect("a hull");
    let book = w.module_state_mut::<SpaceBubbleBook>().expect("the book");
    book.clamped_derelicts.insert(HER, wreck);
    assert_eq!(
        gate(&tw).as_deref(),
        Some("Drifter is in the collar. Tow it or let it go first.")
    );
}

const APPROACH: &str = "+helm/approach derelict";

/// What a crew can read: the two keys, the rows, and each answer.
type Read = Vec<(i64, String, Value, Value, Value, Value)>;

/// The same seconds and orders at a wreck, in the wait or after it was let go, with `dark` or with nobody else there.
fn read_through(dark: bool, orders: &[(i64, &str)]) -> Result<Read, Box<dyn std::error::Error>> {
    use crate::space::commands::space_engineering_tests::setup_active_bubble_world;
    use mush_core::QueryHandler as _;

    let (mut tw, hull, pilot) = setup_active_bubble_world("helm")?;
    let mut active = interdiction(&[(hull, CARRIER_PARTY, AT, [0, 0, 0])]);
    set_interdictor(&mut active, derelict(), EmconPosture::Standard, [0, 0, 0]);
    let own = active.carrier_ship_id_for(hull).to_owned();
    let ship = active.bubble.ships.get_mut(&own).ok_or("her ship")?;
    (ship.propellant_kg, ship.delta_v_mps) = (40_000, 4_000);
    let entry = active.carriers.get_mut(&hull).ok_or("her entry")?;
    entry.last_synced_propellant_kg = 40_000;
    if dark {
        add_hostile(&mut active, "lurker", HullStatus::Operational, FAR);
    }
    let book = tw.world_mut().module_state_mut::<SpaceBubbleBook>();
    let book = book.ok_or("the book")?;
    book.by_domain.clear();
    book.by_domain.insert(active.domain, active);

    let mut read = Vec::new();
    for at in 100..180 {
        tw.set_now(at);
        let book = tw.world_mut().module_state_mut::<SpaceBubbleBook>();
        let active = book.and_then(|book| book.active_for_hull_mut(hull));
        let active = active.ok_or("her encounter")?;
        let _ = tick(active, at);
        // This hull has no tank on record to pay from, so the order of an approach is given to
        // the encounter itself.
        if orders.contains(&(at, APPROACH)) {
            active.begin_approach(hull, INTERDICTOR.to_owned(), at + 60);
        }
        let mut heard = String::new();
        for (_, line) in orders
            .iter()
            .filter(|(second, line)| *second == at && *line != APPROACH)
        {
            let events = tw.run(pilot, line);
            heard.push_str(&tw.seen_by(&events, pilot).join("\n"));
        }
        let query = crate::space::commands::SpaceCockpitQuery;
        let frame = query.query(tw.world(), pilot, &Value::Null);
        let Ok(mush_proto::OutputEvent::Panel { data, .. }) = frame else {
            return Err("no frame".into());
        };
        read.push((
            at,
            heard,
            data["goes_on_in_s"].clone(),
            data["hold"].clone(),
            data["orders"].clone(),
            data["order_refusals"].clone(),
        ));
    }
    Ok(read)
}

/// **Nobody learns of a ship in the dark.** With one there and with nobody there, every second of
/// the frame and every answer are letter for letter the same: in the wait, under an approach that
/// a burn ends, and after `+helm/resume`.
#[test]
fn a_ship_in_the_dark_shows_in_no_answer_and_in_no_frame() -> Result<(), Box<dyn std::error::Error>>
{
    let orders = [
        (105, APPROACH),
        (107, "+helm/approach nobody"),
        (110, "+helm/thrust 0"),
        (120, "+helm/resume"),
        (121, "+helm/resume"),
        (140, APPROACH),
    ];
    for orders in [&orders[..], &[]] {
        let alone = read_through(false, orders)?;
        assert_eq!(alone, read_through(true, orders)?);
        assert_eq!(alone[0].2, json!(30));
        if orders.is_empty() {
            assert_eq!(alone[29].2, json!(1));
            assert_eq!(alone[30].2, Value::Null);
            continue;
        }
        assert_eq!(alone[5].3["flies"], true, "{:?}", alone[5]);
        assert!(alone[7].1.contains("No such contact."), "{}", alone[7].1);
        assert!(
            alone[10].1.contains("approach has ended"),
            "{}",
            alone[10].1
        );
        assert_eq!(alone[10].3["flies"], false);
        assert!(alone[20].1.contains(RESUMED), "{}", alone[20].1);
        assert!(
            alone[21].1.contains("Nothing waits here."),
            "{}",
            alone[21].1
        );
        assert_eq!(alone[40].3["left_s"], 60);
    }
    Ok(())
}
