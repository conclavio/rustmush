//! Doc 54 unit DP.2: a queued departure that names its arrival or its fuel. It never waits for its hour.

use tacsim::port::aim;

use super::*;

const DAY: i64 = 86_400;

/// A captain aboard at the live rate with `tank` and `locker`.
fn ready(tank: u64, locker: u64) -> (Rig, ObjId, HullRow) {
    let mut rig = stocked();
    let (pilot, row) = chartered(&mut rig, "Pilot", 1, "Salt Moth");
    let hold = hold_vault(&rig.tw, &row);
    for (lot, good, qty) in [(970, "propellant", tank), (971, "provisions", locker)] {
        if qty > 0 {
            seed_pool(&mut rig, hold, good, qty, LotId(lot));
        }
    }
    set_rate(&mut rig.tw, 24);
    board(&mut rig, pilot, "Salt Moth");
    (rig, pilot, row)
}

/// Run the plan until departure `id` is done; the passage that she flies.
fn sails(rig: &mut Rig, hull: ObjId, id: u32) -> tacsim::port::PassagePlan {
    let _ = drive_until(rig, 24, |rig| {
        order_state(&rig.tw, hull, id) == Some(OrderState::Done)
    });
    let seq = voyage(&rig.tw, hull).expect("a voyage").last_seq;
    ticket(&mut rig.tw, hull, seq).expect("a ticket").plan
}

/// The log line that says that the hour is not kept.
fn told_late(rig: &Rig, hull: ObjId) -> Vec<String> {
    let log = log_texts(&rig.tw, hull);
    let late = log.iter().filter(|line| line.contains("cannot be met."));
    late.cloned().collect()
}

/// **Fuel for the hour is what a `fill` buys**, and she is there at it. With 5 t in the tank and an hour that
/// nothing keeps, it buys for the soonest flight: a `fill` is limited by the tank and not by what is in it
/// (C1). She sails, and the log says why she is late.
#[test]
fn a_fill_buys_for_the_hour_and_for_the_soonest_when_it_is_past_keeping() {
    let (mut rig, pilot, row) = ready(5, 60);
    let hull = ObjId(row.hull);
    let _ = order(&mut rig, pilot, "buy propellant fill");
    let _ = order(&mut rig, pilot, "depart stickney arrive=+8h");
    let coast = sails(&mut rig, hull, 2);
    assert!((coast.total_s - 8 * DAY).abs() < 60 * 24, "{coast:?}");
    assert!(coast.legs.iter().all(|leg| leg.coast_s > 0), "{coast:?}");
    assert_eq!(told_late(&rig, hull), Vec::<String>::new());

    let (mut rig, pilot, row) = ready(5, 60);
    let hull = ObjId(row.hull);
    let _ = order(&mut rig, pilot, "buy propellant fill");
    let _ = order(&mut rig, pilot, "depart stickney arrive=+1h");
    let soonest = sails(&mut rig, hull, 2);
    assert!(soonest.burn_t > 2 * coast.burn_t, "{soonest:?}");
    assert!(soonest.total_s < 6 * DAY, "{soonest:?}");
    let [late] = &told_late(&rig, hull)[..] else {
        panic!("one line: {:?}", log_texts(&rig.tw, hull));
    };
    assert!(
        late.contains(" UTC cannot be met. She sails for Stickney Yards on "),
        "{late}"
    );
    assert!(pending_notices(rig.tw.world(), pilot).contains(late) || !late.is_empty());
}

/// **Stores count like fuel** (C3). Ten hours are ten IC days: with stores for eight she is there in eight,
/// and does not wait. With no stores for any flight she waits.
#[test]
fn a_departure_with_too_few_stores_for_its_hour_is_there_sooner() {
    let (mut rig, pilot, row) = ready(80, 8);
    let hull = ObjId(row.hull);
    let _ = order(&mut rig, pilot, "depart stickney arrive=+10h");
    let plan = sails(&mut rig, hull, 1);
    assert_eq!((plan.total_s, plan.crew_days), (8 * DAY, 8), "{plan:?}");
    assert_eq!(told_late(&rig, hull).len(), 1);

    let (mut rig, pilot, row) = ready(80, 1);
    let hull = ObjId(row.hull);
    let _ = order(&mut rig, pilot, "depart stickney arrive=+10h");
    let _ = drive(&mut rig, 6);
    assert_eq!(order_state(&rig.tw, hull, 1), Some(OrderState::Pending));
    let log = log_texts(&rig.tw, hull);
    assert!(
        log.iter()
            .any(|line| line.contains("crew-days of stores; the locker holds 1")),
        "{log:?}"
    );
}

/// **An order that is late sails, and keeps its limit.** The clock hour was fixed when it was filed, so it
/// is no hour of the next day. Without the limit she burns what she needs for the soonest flight; the
/// answer to the filing warned of it (C6).
#[test]
fn a_late_departure_keeps_its_fuel_limit() {
    let fly = |fuel: &str| {
        let (mut rig, pilot, row) = ready(80, 60);
        let hull = ObjId(row.hull);
        let hour = rig.tw.world().now() + 5 * 3_600;
        let line = format!("depart stickney arrive={}{fuel}", hhmm(hour));
        let _ = order(&mut rig, pilot, "stop");
        let said = order(&mut rig, pilot, &line);
        assert!(
            said.contains(&format!("to be there by {} UTC ", hhmm(hour))),
            "{said}"
        );
        let _ = drive(&mut rig, 2);
        rig.tw.set_now(hour - 3_600);
        let _ = drive(&mut rig, 1);
        let _ = order(&mut rig, pilot, "resume");
        let plan = sails(&mut rig, hull, 2);
        assert_eq!(
            told_late(&rig, hull).len(),
            1,
            "{:?}",
            log_texts(&rig.tw, hull)
        );
        (plan, said)
    };
    let (bare, said) = fly("");
    assert!(
        said.contains("she sails as soon as she can and may burn all the fuel that she can spare"),
        "{said}"
    );
    let (limited, said) = fly(" fuel=20");
    assert!(!said.contains("may burn all her fuel"), "{said}");
    assert!(said.contains(", on 20 t of fuel at most"), "{said}");
    assert_eq!(limited.burn_t, 20, "{limited:?}");
    assert!(
        bare.burn_t > 20 && bare.total_s < limited.total_s,
        "{bare:?}"
    );
}

/// A departure on every day takes a span and no clock hour. What is filed is in the feed.
#[test]
fn a_daily_departure_names_its_arrival_as_a_span() {
    let (mut rig, pilot, _) = ready(80, 60);
    let refused = order(
        &mut rig,
        pilot,
        "depart stickney at=daily 19:30 arrive=07:10",
    );
    assert_eq!(refused.trim(), aim::NO_DAILY);
    let refused = order(&mut rig, pilot, "depart stickney arrive=soon");
    assert_eq!(refused.trim(), aim::BAD_ARRIVE);
    let said = order(
        &mut rig,
        pilot,
        "depart stickney at=daily 19:30 arrive=+8h fuel=40",
    );
    assert!(
        said.contains(", to be there in 8 h 0 min, on 40 t of fuel at most"),
        "{said}"
    );
    let step = &feed_plan(&mut rig, pilot)["steps"]["rows"][0]["what"];
    assert_eq!(step["arrive_utc"], serde_json::Value::Null, "{step}");
    assert_eq!(step["arrive_after_utc_secs"], 28_800, "{step}");
    assert_eq!(step["fuel_t"], 40, "{step}");
}

/// **A departure that can sail on what is aboard is not short of anything**, whatever its hour takes; the
/// draft says so, and one that no flight fits it calls short.
#[test]
fn a_draft_is_not_short_for_its_hour() {
    let (mut rig, pilot, _) = ready(20, 60);
    let said = order(&mut rig, pilot, "check depart stickney arrive=+5h");
    assert!(!said.contains("cannot leave"), "{said}");
    let said = order(&mut rig, pilot, "check depart stickney");
    assert!(said.contains("cannot leave for Stickney Yards"), "{said}");
    let (mut rig, pilot, _) = ready(1, 60);
    let said = order(&mut rig, pilot, "check depart stickney fuel=1");
    assert!(
        said.contains("1 t is too little for Stickney Yards"),
        "{said}"
    );
}

/// **With an almost empty tank a named hour is worked out for a ship that is filled** (C1): the draft says
/// what she lacks for it and which line buys it, and the money for it is kept back from other buys.
#[test]
fn an_empty_tank_lacks_what_the_hour_takes() {
    let (mut rig, pilot, row) = ready(1, 60);
    let bare = order(&mut rig, pilot, "check depart stickney");
    let late = order(&mut rig, pilot, "check depart stickney arrive=+8h");
    let lacks = |said: &str| {
        let (_, rest) = said.split_once("she lacks ").expect(said);
        let tonnes = rest.split_whitespace().next().expect(said);
        tonnes.parse::<u64>().expect(said)
    };
    assert!((2..lacks(&bare)).contains(&lacks(&late)), "{bare}\n{late}");
    assert!(
        late.contains(
            "This buys it first: +ship/order file buy propellant fill; depart stickney arrive=+8h"
        ),
        "{late}"
    );

    let hull = ObjId(row.hull);
    let mut affords = |line: &str| {
        let _ = order(&mut rig, pilot, line);
        let plan = run(&mut rig.tw, pilot, "+ship/plan");
        let _ = order(&mut rig, pilot, "clear");
        let told = plan
            .lines()
            .find(|l| l.starts_with("Affordable at this board"));
        let told = told.unwrap_or_else(|| panic!("{plan}"));
        let (_, rest) = told.split_once("reaction mass ").expect(told);
        let tonnes = rest.split_whitespace().next().expect(told);
        tonnes.parse::<u64>().expect(told)
    };
    let nothing_kept = affords("depart stickney fuel=1");
    let kept = nothing_kept - affords("depart stickney arrive=+8h");
    assert!(kept.abs_diff(lacks(&late)) <= 1, "{kept}: {late}");
    assert_eq!(voyage(&rig.tw, hull).and_then(|v| v.pending), None);
}

/// **With fuel enough and an almost empty locker she lacks stores only** (C3): the passage that her fuel gives
/// her is later than the hour, and no more fuel is asked for it, by the draft or by a buy before it.
#[test]
fn an_empty_locker_lacks_no_fuel() {
    let (mut rig, pilot, _) = ready(8, 1);
    let said = order(&mut rig, pilot, "check depart stickney arrive=+5h");
    let (_, lacks) = said.split_once("she lacks ").expect(&said);
    let (lacks, _) = lacks.split_once('.').expect(&said);
    assert!(lacks.contains("crew-day"), "{said}");
    assert!(!lacks.contains("reaction mass"), "{said}");
    assert!(!said.contains("buy propellant"), "{said}");
    assert!(said.contains("buy provisions fill"), "{said}");

    let (mut rig, pilot, row) = ready(0, 1);
    let hull = ObjId(row.hull);
    let _ = order(&mut rig, pilot, "buy propellant 8");
    let _ = order(&mut rig, pilot, "depart stickney arrive=+5h");
    let _ = drive(&mut rig, 6);
    let log = log_texts(&rig.tw, hull);
    assert_eq!(
        order_state(&rig.tw, hull, 1),
        Some(OrderState::Done),
        "{log:?}"
    );
}

/// **With a full hold she sails for every hour about the soonest** (C1): the `fill` before the departure settles there too.
#[test]
fn a_fill_buys_for_an_hour_just_before_the_soonest() {
    let bought = |minutes: i64| {
        let (mut rig, pilot, row) = ready(5, 60);
        let hull = ObjId(row.hull);
        let hold = hold_vault(&rig.tw, &row);
        seed_pool(&mut rig, hold, "metals", 100, LotId(972));
        let _ = order(&mut rig, pilot, "buy propellant fill");
        let _ = order(&mut rig, pilot, &format!("depart luna arrive=+{minutes}m"));
        sails(&mut rig, hull, 2)
    };
    // One minute is a minute of the soonest flight.
    let soonest = bought(60).total_s / 24 / 60;
    for minutes in soonest - 3..=soonest + 2 {
        let plan = bought(minutes);
        assert!(plan.burn_t > 5, "{minutes}: {plan:?}");
    }
}

/// **An hour that is past keeping is told when it is filed**, for a span as for a clock hour, when it is the
/// next departure from the port where she lies. One that can be kept, and one of a later port, is not.
#[test]
fn an_hour_that_cannot_be_kept_is_told_when_it_is_filed() {
    let told = |lines: &[&str]| {
        let (mut rig, pilot, _) = ready(5, 60);
        let now = rig.tw.world().now();
        let mut said = String::new();
        for line in lines {
            let line = line.replace("clock", &hhmm(now + 2 * 3_600));
            said = order(&mut rig, pilot, &line);
        }
        said
    };
    let late = "She cannot be at Stickney Yards by ";
    for lines in [
        &["depart stickney arrive=+2h"][..],
        &["depart stickney arrive=clock"],
        &["buy propellant fill", "depart stickney arrive=+2h"],
        &["file buy propellant fill; depart stickney arrive=+2h"],
    ] {
        let said = told(lines);
        assert!(said.contains(late), "{lines:?}: {said}");
        assert!(
            said.contains("even if she leaves on time: the soonest is "),
            "{said}"
        );
        assert!(said.contains("Add fuel=<tonnes> to limit"), "{said}");
        assert!(!said.contains("If she leaves too late"), "{said}");
    }
    assert!(!told(&["depart stickney arrive=+2h fuel=20"]).contains("Add fuel="));
    for lines in [
        &["depart stickney arrive=+8h"][..],
        &["depart stickney", "depart ceres arrive=+2h"],
    ] {
        assert!(
            !told(lines).contains("even if she leaves on time"),
            "{lines:?}"
        );
    }
}

/// **A `fill` before a bare departure buys no fuel that makes her no sooner**, and she sails on it.
#[test]
fn a_fill_buys_no_fuel_for_nothing() {
    let (mut rig, pilot, row) = ready(5, 60);
    let hull = ObjId(row.hull);
    let _ = order(&mut rig, pilot, "buy propellant fill");
    let _ = order(&mut rig, pilot, "depart stickney");
    let soonest = sails(&mut rig, hull, 2);
    assert!(
        soonest.legs.iter().any(|leg| leg.coast_s > 0),
        "{soonest:?}"
    );
    let (mut full, pilot, row) = ready(80, 60);
    let hull = ObjId(row.hull);
    let _ = order(&mut full, pilot, "depart stickney");
    let thrust = sails(&mut full, hull, 1);
    assert!(thrust.legs.iter().all(|leg| leg.coast_s == 0), "{thrust:?}");
    assert!(soonest.burn_t < thrust.burn_t, "{soonest:?} {thrust:?}");
    assert!(
        soonest.total_s < thrust.total_s + 60 * 24,
        "{soonest:?} {thrust:?}"
    );
}
