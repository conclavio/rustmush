//! Doc 54 unit DP.2: burn, coast, burn. The hours and tonnes of doc 54 were worked out apart from this
//! code, so they hold it to the law.

#![cfg(test)]

use super::*;
use crate::config::EphemerisConfig;

/// The first instant of doc 54's tables, and one real week of it at the live rate.
const FIRST_IC: i64 = 74_298_800_000;
const WEEK_IC: i64 = 7 * 24 * 86_400;
const HOUR_IC: i64 = 24 * 3_600;
const DRY_KG: u64 = 240_000;
const CARGO_KG: u64 = 100_000;

fn cid(word: &str) -> CanonicalId {
    CanonicalId::new(word).expect("a canonical id")
}

fn lane() -> RulesPack {
    crate::pack::load_pack(crate::definitions::content::LANE_JSON).expect("the shipped lane")
}

/// The lane's sky as it moves in the game.
fn moving(pack: &RulesPack) -> Sky {
    let config = EphemerisConfig {
        rate: 1_000,
        ..EphemerisConfig::default()
    };
    Sky::from_pack(pack, &config)
}

fn drive(class: &str, accel_mg: u32, exhaust_kms: u32, ceiling_t: u64) -> HullDrive {
    HullDrive {
        class: cid(class),
        law: DriveLaw::Flip {
            accel_mg,
            exhaust_kms,
            landing_accel_mg: Some(50),
        },
        payload_ceiling_kg: ceiling_t * 1_000,
        throttle_permille: DEFAULT_THROTTLE_PERMILLE,
    }
}

fn dray() -> HullDrive {
    drive("coast_hauler", 1_000, 26_833, 181)
}

/// The soonest passage over `bodies`, one leg between each two.
fn way<'a>(
    sky: &'a Sky,
    drive: &'a HullDrive,
    bodies: &[&str],
    payload_kg: u64,
    depart_ic: i64,
) -> Way<'a> {
    let mut legs = Vec::new();
    let mut t0 = depart_ic;
    for pair in bodies.windows(2) {
        let [from, to] = pair else { continue };
        let passes = intercept_passes(
            sky,
            &cid(from),
            &cid(to),
            t0,
            drive,
            DRY_KG,
            payload_kg,
            INTERCEPT_PASSES,
        );
        let (dist_km, secs) = *passes.expect("plans").last().expect("a pass");
        let t1 = t0 + i64::from(secs);
        legs.push(LegPlan {
            to: cid(to),
            body: cid(to),
            dist_km,
            secs,
            t0,
            t1,
            ascent_mps: 0,
            coast_s: 0,
        });
        t0 = t1;
    }
    let soonest = PassagePlan {
        route: cid("asked"),
        law: cid("flip"),
        depart_ic,
        sky_rev: sky.revision().expect("a revision"),
        total_s: t0 - depart_ic,
        burn_t: passage_burn(drive, DRY_KG, payload_kg, &legs).expect("burns"),
        crew_days: crew_days(1, &legs).expect("eats"),
        legs,
        throttle_permille: 1_000,
        landed_crew_days: 0,
        asked: None,
    };
    Way {
        sky,
        drive,
        dry_kg: DRY_KG,
        payload_kg,
        occupants: 1,
        from: cid(bodies.first().expect("a start")),
        soonest,
    }
}

/// `plan` at the weight of 100 t of cargo and of the fuel that it burns.
fn with_its_fuel(plan: impl Fn(u64) -> Option<PassagePlan>) -> Option<PassagePlan> {
    let mut fuel_t = 0;
    for _ in 0..40 {
        let planned = plan(CARGO_KG + fuel_t * 1_000)?;
        if planned.burn_t <= fuel_t {
            return Some(planned);
        }
        fuel_t = planned.burn_t;
    }
    None
}

/// How much of the time she coasts, percent.
fn coasts(plan: &PassagePlan) -> f64 {
    let coast_s: u32 = plan.legs.iter().map(|leg| leg.coast_s).sum();
    100.0 * f64::from(coast_s) / plan.total_s as f64
}

/// The table of doc 54 section 3: hours and minutes, and tonnes, today and so many weeks on.
#[test]
fn the_soonest_flights_are_those_of_doc_54() {
    const WEEKS: [i64; 8] = [0, 1, 2, 3, 4, 6, 8, 12];
    type Row = (&'static str, &'static str, [(i64, u64); 8]);
    const ROWS: [Row; 10] = [
        ("ceres", "kirkwood", [(48, 11); 8]),
        (
            "ceres",
            "vesta",
            [
                (248, 36),
                (220, 30),
                (246, 36),
                (313, 41),
                (326, 43),
                (334, 45),
                (421, 54),
                (554, 72),
            ],
        ),
        (
            "ceres",
            "phobos",
            [
                (601, 73),
                (552, 72),
                (501, 62),
                (330, 44),
                (354, 49),
                (521, 66),
                (524, 66),
                (514, 64),
            ],
        ),
        (
            "ceres",
            "luna",
            [
                (533, 68),
                (421, 54),
                (450, 60),
                (526, 67),
                (344, 47),
                (457, 61),
                (509, 63),
                (430, 56),
            ],
        ),
        (
            "ceres",
            "pallas",
            [
                (533, 68),
                (546, 70),
                (553, 72),
                (557, 72),
                (602, 73),
                (616, 76),
                (545, 70),
                (553, 72),
            ],
        ),
        (
            "phobos",
            "luna",
            [
                (207, 28),
                (347, 48),
                (422, 55),
                (401, 50),
                (307, 40),
                (404, 51),
                (358, 50),
                (422, 55),
            ],
        ),
        (
            "phobos",
            "vesta",
            [
                (525, 66),
                (525, 66),
                (500, 62),
                (346, 47),
                (245, 35),
                (427, 56),
                (526, 67),
                (249, 36),
            ],
        ),
        (
            "luna",
            "venus",
            [
                (157, 26),
                (246, 36),
                (342, 47),
                (253, 37),
                (145, 23),
                (323, 43),
                (253, 37),
                (327, 44),
            ],
        ),
        (
            "pallas",
            "juno",
            [
                (215, 29),
                (315, 41),
                (346, 48),
                (352, 49),
                (335, 45),
                (222, 31),
                (333, 45),
                (318, 42),
            ],
        ),
        (
            "pallas",
            "hygiea",
            [
                (336, 46),
                (412, 53),
                (420, 54),
                (355, 49),
                (259, 38),
                (231, 32),
                (427, 55),
                (616, 76),
            ],
        ),
    ];
    let pack = lane();
    let (sky, drive) = (moving(&pack), dray());
    let mut wrong = Vec::new();
    for (from, to, cells) in ROWS {
        for (week, (hmm, tonnes)) in WEEKS.into_iter().zip(cells) {
            let at = FIRST_IC + week * WEEK_IC;
            let plan = with_its_fuel(|kg| Some(way(&sky, &drive, &[from, to], kg, at).soonest))
                .expect("plans");
            let minutes = (hmm / 100) * 60 + hmm % 100;
            let slack = if to == "kirkwood" { 4 } else { 1 };
            let off_s = (plan.total_s - minutes * HOUR_IC / 60).abs();
            if off_s > (slack * 60 + 30) * 24 || plan.burn_t.abs_diff(tonnes) > 1 {
                wrong.push(format!(
                    "{from}-{to} +{week}: {} min, {} t",
                    plan.total_s / 1_440,
                    plan.burn_t
                ));
            }
        }
    }
    assert!(wrong.is_empty(), "{wrong:#?}");
}

/// The table of doc 54 section 5.1: what an hour of arrival burns, and how much of the way she coasts.
#[test]
fn an_hour_of_arrival_burns_what_doc_54_says() {
    let pack = lane();
    let (sky, drive) = (moving(&pack), dray());
    for (from, to, hours, tonnes, share) in [
        ("ceres", "kirkwood", 8, Some(1), None),
        ("ceres", "kirkwood", 12, Some(1), None),
        ("ceres", "vesta", 8, Some(6), Some(94.0)),
        ("ceres", "vesta", 12, Some(4), None),
        ("ceres", "phobos", 8, Some(31), Some(70.0)),
        ("ceres", "phobos", 12, Some(18), Some(88.0)),
        ("ceres", "pallas", 8, Some(26), Some(75.0)),
        ("ceres", "pallas", 12, Some(16), None),
        ("luna", "titan", 8, None, None),
        ("luna", "titan", 12, Some(36), Some(77.0)),
    ] {
        let named = format!("{from}-{to} in {hours} h");
        let plan = with_its_fuel(|kg| {
            let way = way(&sky, &drive, &[from, to], kg, FIRST_IC);
            way.at(hours * HOUR_IC, FINAL_PASSES).expect("plans")
        });
        assert_eq!(plan.is_some(), tonnes.is_some(), "{named}: {plan:?}");
        let (Some(plan), Some(tonnes)) = (plan, tonnes) else {
            continue;
        };
        assert_eq!(plan.total_s, hours * HOUR_IC, "{named}");
        assert!(
            plan.burn_t.abs_diff(tonnes) <= 1,
            "{named}: {}",
            plan.burn_t
        );
        if let Some(share) = share {
            assert!((coasts(&plan) - share).abs() <= 2.0, "{named}: {plan:?}");
        }
    }
}

/// The soonest arrival on so much fuel, by doc 54's load.
#[test]
fn the_fuel_that_is_named_gives_the_hour_of_doc_54() {
    let pack = lane();
    let (sky, drive) = (moving(&pack), dray());
    for (from, to, fuel_t, minutes) in [
        ("ceres", "phobos", 40, 6 * 60 + 49),
        ("ceres", "phobos", 20, 10 * 60 + 57),
        ("luna", "titan", 80, 8 * 60 + 16),
    ] {
        let ways = [way(
            &sky,
            &drive,
            &[from, to],
            CARGO_KG + fuel_t * 1_000,
            FIRST_IC,
        )];
        let most = Spend {
            burn_t: fuel_t,
            crew_days: u64::MAX,
        };
        let plan = soonest_within(&ways, most).expect("plans");
        assert_eq!(plan.burn_t, fuel_t, "{from}-{to}");
        let off_s = plan.total_s - minutes * 60 * 24;
        assert!(
            off_s.abs() <= 2 * 60 * 24,
            "{from}-{to} on {fuel_t} t: {} min",
            plan.total_s / 1_440
        );
    }
}

/// The seconds of three flights with 140 t aboard, worked out apart from this code.
#[test]
fn a_leg_coasts_the_seconds_that_the_law_gives() {
    let pack = lane();
    let (sky, drive) = (moving(&pack), dray());
    let near = |a: u32, b: u32, off_s: u32| a.abs_diff(b) <= off_s;
    let direct = way(&sky, &drive, &["ceres", "mars"], 140_000, FIRST_IC);
    assert!((direct.soonest.total_s - 498_069).abs() <= 5);
    assert_eq!(direct.soonest.burn_t, 70);
    let plan = direct.at(8 * HOUR_IC, FINAL_PASSES).expect("plans");
    let plan = plan.expect("it can be met");
    let [leg] = &plan.legs[..] else {
        panic!("one leg");
    };
    assert!(near(leg.coast_s, 479_224, 5), "{leg:?}");
    assert_eq!(plan.burn_t, 32);

    let by_kirkwood = way(
        &sky,
        &drive,
        &["ceres", "kirkwood", "mars"],
        140_000,
        FIRST_IC,
    );
    let plan = by_kirkwood.at(8 * HOUR_IC, FINAL_PASSES).expect("plans");
    let plan = plan.expect("it can be met");
    let [first, second] = &plan.legs[..] else {
        panic!("two legs");
    };
    assert_eq!(plan.total_s, 8 * HOUR_IC);
    // Where Kirkwood stands was worked out a little apart there, by under a minute of this way.
    assert!(
        near(first.secs, 82_862, 60) && near(first.coast_s, 47_673, 60),
        "{plan:?}"
    );
    assert!(
        near(second.secs, 608_338, 60) && near(second.coast_s, 349_993, 90),
        "{plan:?}"
    );
    assert_eq!(plan.burn_t, 43);
}

/// The lane's passages from Ceres and the moons, and the hulls that fly them.
fn aimed_on(
    pack: &RulesPack,
    routes: &[&str],
    (drive, dry_kg, payload_kg): (&HullDrive, u64, u64),
    asked: AskedPassage,
    spend: Option<Spend>,
) -> Result<PassagePlan, PlanError> {
    let sky = moving(pack);
    let routes: Vec<CanonicalId> = routes.iter().map(|route| cid(route)).collect();
    choose_route_aimed(
        &sky,
        &sky.revision().expect("a revision"),
        pack,
        &routes,
        drive,
        dry_kg,
        payload_kg,
        1,
        FIRST_IC,
        None,
        asked,
        spend,
    )
}

const TO_STICKNEY: [&str; 2] = ["ceres_stickney_direct", "ceres_stickney"];

fn arrive(hours: i64) -> AskedPassage {
    AskedPassage {
        arrive_ic: Some(FIRST_IC + hours * HOUR_IC),
        fuel_t: None,
    }
}

fn on(fuel_t: u64) -> AskedPassage {
    AskedPassage {
        arrive_ic: None,
        fuel_t: Some(fuel_t),
    }
}

/// **A bare departure flies as before.** On every route of the lane the plan of [`choose_route`] writes
/// neither of the new keys, and one with fuel to spare is the same passage.
#[test]
fn a_bare_passage_is_todays() {
    let pack = lane();
    let (sky, drive) = (moving(&pack), dray());
    let mut planned = 0;
    for (id, entry) in pack.entries() {
        if !matches!(entry, PackEntry::Route(_)) {
            continue;
        }
        let bare = choose_route(
            &sky,
            &pack,
            std::slice::from_ref(id),
            &drive,
            DRY_KG,
            60_000,
            1,
            FIRST_IC,
            RoutePolicy::Fastest,
            None,
        )
        .expect("the lane plans");
        let wire = serde_json::to_string(&bare).expect("serializes");
        assert!(
            !wire.contains("coast_s") && !wire.contains("asked"),
            "{wire}"
        );
        let load = (&drive, DRY_KG, 60_000);
        match aimed_on(&pack, &[id.as_str()], load, on(10_000), None) {
            Ok(plan) => assert_eq!(
                PassagePlan {
                    asked: None,
                    ..plan
                },
                bare,
                "{id}"
            ),
            Err(PlanError::OneTime { total_s }) => assert_eq!(total_s, bare.total_s, "{id}"),
            Err(error) => panic!("{id}: {error}"),
        }
        planned += 1;
    }
    assert!(planned > 20, "{planned}");
}

/// An hour is kept to the second, and fuel is never overspent. A tonne more is never later, and one
/// question has one answer.
#[test]
fn an_hour_is_exact_and_fuel_is_a_limit() {
    let pack = lane();
    let dray = dray();
    let corvette = drive("patrol_corvette", 3_000, 29_394, 181);
    let cruiser = drive("relief_cruiser", 2_000, 37_947, 1_920);
    for (name, load, routes) in [
        ("a Dray", (&dray, DRY_KG, 140_000), &TO_STICKNEY[..]),
        (
            "a Dray to a moon",
            (&dray, DRY_KG, 60_000),
            &["aitken_voltaire"][..],
        ),
        (
            "a Dray to a pad",
            (&dray, DRY_KG, 60_000),
            &["ceres_rheasilvia"][..],
        ),
        ("a corvette", (&corvette, DRY_KG, 80_000), &TO_STICKNEY[..]),
        (
            "a cruiser",
            (&cruiser, 4_000_000, 1_000_000),
            &TO_STICKNEY[..],
        ),
    ] {
        let soonest = aimed_on(&pack, routes, load, on(1_000_000), None).expect(name);
        for hours in [7, 10, 24] {
            let plan = aimed_on(&pack, routes, load, arrive(hours), None).expect(name);
            assert_eq!(plan.total_s, hours * HOUR_IC, "{name}");
            assert!(plan.burn_t < soonest.burn_t, "{name}: {plan:?}");
            assert_eq!(plan.asked, Some(arrive(hours)), "{name}");
        }
        let mut before: Option<i64> = None;
        for tenth in 3..=11 {
            let fuel_t = soonest.burn_t * tenth / 10;
            let plan = aimed_on(&pack, routes, load, on(fuel_t), None).expect(name);
            assert!(plan.burn_t <= fuel_t, "{name} on {fuel_t}: {plan:?}");
            assert!(
                before.is_none_or(|b| plan.total_s <= b),
                "{name} on {fuel_t}"
            );
            let more = aimed_on(&pack, routes, load, on(fuel_t + 1), None).expect(name);
            assert!(more.total_s <= plan.total_s, "{name} on {fuel_t} and one");
            let again = aimed_on(&pack, routes, load, on(fuel_t), None);
            assert_eq!(again.as_ref(), Ok(&plan), "{name} on {fuel_t}");
            before = Some(plan.total_s);
        }
    }
}

/// Of two routes that keep the hour she takes the one that burns less. An hour that none keeps, one that
/// takes more fuel than was named with it, a drop of fuel, and an hour for a hop are refused.
#[test]
fn the_cheapest_route_that_keeps_the_hour_is_flown_and_the_rest_is_refused() {
    let pack = lane();
    let dray = dray();
    let load = (&dray, DRY_KG, 140_000);
    let plan = aimed_on(
        &pack,
        &["ceres_stickney", "ceres_stickney_direct"],
        load,
        arrive(10),
        None,
    );
    assert_eq!(plan.expect("plans").route, cid("ceres_stickney_direct"));

    let soonest = aimed_on(&pack, &TO_STICKNEY, load, on(1_000), None).expect("plans");
    assert_eq!(
        aimed_on(&pack, &TO_STICKNEY, load, arrive(4), None),
        Err(PlanError::TooSoon {
            arrive_ic: FIRST_IC + 4 * HOUR_IC,
            soonest_ic: FIRST_IC + soonest.total_s,
            burn_t: soonest.burn_t,
        })
    );
    let at_eight = aimed_on(&pack, &TO_STICKNEY, load, arrive(8), None).expect("plans");
    let asked = AskedPassage {
        fuel_t: Some(at_eight.burn_t - 1),
        ..arrive(8)
    };
    assert_eq!(
        aimed_on(&pack, &TO_STICKNEY, load, asked, None),
        Err(PlanError::OverFuel {
            arrive_ic: FIRST_IC + 8 * HOUR_IC,
            burn_t: at_eight.burn_t,
            fuel_t: at_eight.burn_t - 1,
        })
    );
    let Err(PlanError::FuelTooLittle { fuel_t: 1, least_t }) =
        aimed_on(&pack, &TO_STICKNEY, load, on(1), None)
    else {
        panic!("a tonne is too little");
    };
    assert!((2..at_eight.burn_t).contains(&least_t), "{least_t}");
    assert!(aimed_on(&pack, &TO_STICKNEY, load, on(least_t), None).is_ok());
    let hop = aimed_on(&pack, &["ceres_ahuna"], load, arrive(8), None);
    assert!(matches!(hop, Err(PlanError::OneTime { .. })), "{hop:?}");
}

/// With what she may spend, the hour gives way: to the stores with an earlier arrival, to the fuel with a
/// later one. A hop flies its one time.
#[test]
fn an_hour_gives_way_to_what_is_aboard() {
    let pack = lane();
    let dray = dray();
    let load = (&dray, DRY_KG, 140_000);
    let with = |asked, burn_t, crew_days| {
        let spend = Spend { burn_t, crew_days };
        aimed_on(&pack, &TO_STICKNEY, load, asked, Some(spend))
    };
    // Ten hours are ten IC days: with stores for eight she is there in eight.
    let plan = with(arrive(10), 80, 8).expect("sails");
    assert_eq!((plan.crew_days, plan.total_s), (8, 8 * 86_400));
    let plan = with(arrive(10), 80, 10).expect("sails");
    assert_eq!(plan.total_s, 10 * HOUR_IC);
    // Too soon, and then too dear: the soonest that the tank allows.
    let soonest = with(on(1_000), 80, 100).expect("sails");
    assert_eq!(
        with(arrive(4), 80, 100).expect("sails").total_s,
        soonest.total_s
    );
    let plan = with(arrive(7), 20, 100).expect("sails");
    assert_eq!(plan.burn_t, 20);
    assert!(plan.total_s > 10 * HOUR_IC, "{plan:?}");
    // Stores for eight days and 20 t: no hour has both, and the stores are what is short.
    let days = plan.crew_days;
    assert_eq!(
        with(arrive(7), 20, 8),
        Err(PlanError::StoresTooFew {
            crew_days: days,
            have: 8
        })
    );
    assert!(matches!(
        with(arrive(7), 1, 100),
        Err(PlanError::FuelTooLittle { fuel_t: 1, .. })
    ));
    let spend = Spend {
        burn_t: 0,
        crew_days: 0,
    };
    let hop = aimed_on(&pack, &["ceres_ahuna"], load, arrive(8), Some(spend));
    assert_eq!(hop.expect("flies").legs.len(), 1);
}

/// The most that one search may cost: a tonne for Stickney, by both routes. A `fill` asks some of these.
#[test]
fn the_longest_search_measures_the_sky_a_bounded_number_of_times() {
    let pack = lane();
    let dray = dray();
    let before = super::tests::MEASURED.with(std::cell::Cell::get);
    let plan = aimed_on(&pack, &TO_STICKNEY, (&dray, DRY_KG, 140_000), on(1), None);
    assert!(plan.is_err());
    let measured = super::tests::MEASURED.with(std::cell::Cell::get) - before;
    assert!((96..=900).contains(&measured), "{measured}");
}

/// While she coasts the drive gives nothing and her speed stays. The speed is the change of her place at
/// every moment, and she has made all of the way when the leg ends.
#[test]
fn a_coasting_ship_moves_as_her_plan_says() {
    let pack = lane();
    let dray = dray();
    let plan = aimed_on(
        &pack,
        &TO_STICKNEY,
        (&dray, DRY_KG, 140_000),
        arrive(8),
        None,
    );
    let plan = plan.expect("plans");
    let leg = plan.legs.first().expect("a leg");
    let burn_s = i64::from(leg.secs - leg.coast_s) / 2;
    let at = |s: i64| motion_at(&plan, s).expect("a motion");
    let profile = flip_profile(&dray, DRY_KG, 140_000, &plan.legs).expect("a profile");
    assert!((at(plan.total_s / 2).speed_mps - profile.peak_mps).abs() < profile.peak_mps / 1_000.0);
    for s in (600..plan.total_s - 600).step_by(9_973) {
        let motion = at(s);
        let way_m = (at(s + 300).made - at(s - 300).made) * leg.dist_km as f64 * 1_000.0;
        assert!(
            (way_m / 600.0 - motion.speed_mps).abs() <= profile.peak_mps / 200.0,
            "at {s}"
        );
        let coasting = s > burn_s && s < plan.total_s - burn_s - 1;
        assert_eq!(
            motion.thrust_permille,
            if coasting { 0 } else { 1_000 },
            "at {s}"
        );
    }
    assert!(at(0).made.abs() < 1e-9 && at(0).speed_mps.abs() < 1e-9);
    assert!((at(plan.total_s).made - 1.0).abs() < 1e-9);
}
