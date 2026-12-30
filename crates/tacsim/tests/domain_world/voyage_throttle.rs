//! The throttle in free flight (owner, 2026-12-29): how long it holds, what it costs and what ends it.

use super::*;

/// The owner's ruling of 2026-12-29: in free flight the throttle holds until it is changed, as it
/// does in an encounter, and it never goes into the return reserve by itself.
#[test]
fn the_throttle_holds_in_free_flight_until_it_is_changed_or_she_comes_to_her_reserve() {
    let mut rig = stocked_with(Roster::default());
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    let hull = ObjId(row.hull);
    let vault_id = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, vault_id, "propellant", 54, LotId(905));
    seed_pool(&mut rig, vault_id, "provisions", 60, LotId(906));
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, pilot);
    let pending = undock_and_burn(&mut rig, pilot, hull);
    let _ = fire_quietly(&mut rig);
    let _ = to_ic(&mut rig, pending.plan.depart_ic + 21_600);
    let _ = run(&mut rig.tw, pilot, "+helm/decouple");
    // The clock of the live game: one tick is 24 seconds, less than one paid burn.
    set_rate(&mut rig.tw, 24);

    let flight = |rig: &Rig| {
        rig.tw
            .world()
            .module_state::<tacsim::space::SpaceBubbleBook>()
            .and_then(|book| book.free_flight_for_hull(hull).cloned())
            .expect("free flight record")
    };
    let throttle = |rig: &mut Rig| {
        query_space_panel(&mut rig.tw, pilot, tacsim::space::SPACE_COCKPIT_FEED)["thrust_permille"]
            .clone()
    };
    let steps = |rig: &mut Rig, ticks: i64| {
        let mut told = String::new();
        for _ in 0..ticks {
            let next = ic_now(&rig.tw) + i64::from(world_rate(&rig.tw));
            let events = to_ic(rig, next);
            told.push_str(&said(&rig.tw, &events, pilot));
        }
        told
    };

    // 1. It burns on after the minute that one order pays for, without a gap, and is shown as set.
    let set = run(&mut rig.tw, pilot, "+helm/thrust 350,0,0,1000");
    assert!(set.contains("She holds it until you change it"), "{set}");
    let _ = steps(&mut rig, 1);
    let (rate, before) = (flight(&rig).thrust_mmps2[2], flight(&rig).vel_mps[2]);
    assert!(rate > 0);
    let told = steps(&mut rig, 20);
    let gained = flight(&rig).vel_mps[2] - before;
    let whole = rate * 20 * 24 / 1_000;
    assert!(
        (whole * 9 / 10..=whole * 11 / 10).contains(&gained),
        "20 ticks gave {gained} m/s of {whole}"
    );
    assert!(!told.contains("[HELM]"), "{told}");
    assert_eq!(throttle(&mut rig), serde_json::json!(350));

    // 2. A new order takes its place, and 0 ends it.
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 700");
    let _ = steps(&mut rig, 5);
    assert_eq!(throttle(&mut rig), serde_json::json!(700));
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 0");
    let _ = steps(&mut rig, 5);
    assert_eq!(flight(&rig).thrust_mmps2, [0, 0, 0]);
    assert_eq!(throttle(&mut rig), serde_json::json!(0));

    // `same` changes how hard she burns and not which way, for a pilot who eases off a brake.
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 700,astern");
    let astern = flight(&rig).thrust_mmps2;
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 350,same");
    let eased = flight(&rig).thrust_mmps2;
    for (before, after) in astern.iter().zip(eased) {
        assert!((before / 2 - after).abs() <= 2, "{astern:?} {eased:?}");
    }
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 700");
    let ahead = flight(&rig).thrust_mmps2;
    assert!(
        ahead
            .iter()
            .zip(astern)
            .all(|(one, other)| (one + other).abs() <= 2),
        "{ahead:?}"
    );

    // Half the thrust takes half the fuel: a minute is not rounded up to a whole kilogram each time,
    // which would make it 160 kg and 280. Each run first uses up what the one before it had paid
    // for, a minute at most.
    let burned = |rig: &mut Rig, permille: u32| {
        let of = |rig: &Rig| {
            let book = rig
                .tw
                .world()
                .module_state::<tacsim::space::SpaceBubbleBook>();
            book.and_then(|book| book.propellant_ledgers.get(&hull))
                .expect("a ledger")
                .total_burned_kg
        };
        let _ = run(&mut rig.tw, pilot, "+helm/thrust 0");
        let before = of(rig);
        let _ = run(&mut rig.tw, pilot, &format!("+helm/thrust {permille}"));
        let _ = steps(rig, 100);
        of(rig) - before
    };
    let (half, whole) = (burned(&mut rig, 350), burned(&mut rig, 700));
    assert!(
        half > 50 && whole.abs_diff(half * 2) <= 16,
        "{half} kg at 350, {whole} kg at 700"
    );
    // Steps in one moment cost no more than the last of them.
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 0");
    let spent = |rig: &Rig| {
        let book = rig
            .tw
            .world()
            .module_state::<tacsim::space::SpaceBubbleBook>();
        book.and_then(|book| book.propellant_ledgers.get(&hull))
            .expect("a ledger")
            .total_burned_kg
    };
    let before = spent(&rig);
    for _ in 0..10 {
        let _ = run(&mut rig.tw, pilot, "+helm/thrust 700");
        let _ = run(&mut rig.tw, pilot, "+helm/thrust 0");
    }
    assert!(spent(&rig) - before <= 8, "{} kg", spent(&rig) - before);

    // 3. A timed burn is still over when its time is.
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 350");
    let _ = run(&mut rig.tw, pilot, "+helm/burn 1,ahead 30");
    let _ = steps(&mut rig, 5);
    assert_eq!(flight(&rig).held_throttle, None);
    assert_eq!(flight(&rig).thrust_mmps2, [0, 0, 0]);

    // 4. Left alone, it ends above the reserve and the bridge hears why.
    set_rate(&mut rig.tw, 600);
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 1000");
    let mut told = String::new();
    for _ in 0..400 {
        told.push_str(&steps(&mut rig, 1));
        if flight(&rig).held_throttle.is_none() {
            break;
        }
    }
    assert_eq!(flight(&rig).held_throttle, None, "it never ended");
    assert_eq!(
        told.matches("[HELM] The throttle is at 0: she has come to her return reserve")
            .count(),
        1,
        "{told}"
    );
    assert!(pool(&mut rig.tw, vault_id, "propellant") > 0);
    let _ = steps(&mut rig, 1);
    assert_eq!(flight(&rig).thrust_mmps2, [0, 0, 0]);

    // 5. `force` still goes into it, for one burn.
    let forced = run(&mut rig.tw, pilot, "+helm/thrust 1000 force");
    assert!(
        forced.contains("Helm thrust set") && !forced.contains("She holds it"),
        "{forced}"
    );
    assert_eq!(flight(&rig).held_throttle, None);
    no_refused_writes(&rig.tw);
}

/// A throttle that stood when the server went down does not burn on without a crew, and does not come
/// back to life under a pilot who logs in later.
#[test]
fn a_throttle_that_stood_through_a_restart_coasts_and_ends_at_the_next_login() {
    let mut rig = stocked_with(Roster::default());
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    let hull = ObjId(row.hull);
    let vault_id = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, vault_id, "propellant", 54, LotId(907));
    seed_pool(&mut rig, vault_id, "provisions", 60, LotId(908));
    set_rate(&mut rig.tw, 3_600);
    board(&mut rig, pilot);
    let pending = undock_and_burn(&mut rig, pilot, hull);
    let _ = fire_quietly(&mut rig);
    let _ = to_ic(&mut rig, pending.plan.depart_ic + 21_600);
    let _ = run(&mut rig.tw, pilot, "+helm/decouple");
    set_rate(&mut rig.tw, 24);
    let _ = run(&mut rig.tw, pilot, "+helm/thrust 350");
    let next = ic_now(&rig.tw) + 24;
    let _ = to_ic(&mut rig, next);

    let mut rig = reboot_with(rig, Roster::default());
    let flight = |rig: &Rig| {
        rig.tw
            .world()
            .module_state::<tacsim::space::SpaceBubbleBook>()
            .and_then(|book| book.free_flight_for_hull(hull).cloned())
            .expect("free flight record")
    };
    assert!(flight(&rig).held_throttle.is_some(), "it is kept");
    // The test world drops its sessions and keeps their count. A real restart has none.
    rig.tw.world_mut().set_live_conns(pilot, 0);
    for _ in 0..6 {
        let next = ic_now(&rig.tw) + 24;
        let _ = to_ic(&mut rig, next);
    }
    assert!(flight(&rig).held_throttle.is_some());
    assert_eq!(flight(&rig).thrust_mmps2, [0, 0, 0], "nobody pays for it");

    let events = rig.tw.connect(pilot);
    let told = said(&rig.tw, &events, pilot);
    assert_eq!(flight(&rig).held_throttle, None);
    assert!(told.contains("[HELM] The throttle is at 0"), "{told}");
}
