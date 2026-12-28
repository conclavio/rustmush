//! Doc 54 unit DP.2: a departure that names its arrival or its fuel, from the command to the berth.

use serde_json::{Value, json};
use tacsim::port::aim;

use super::passage_feed::feed_passage;
use super::*;
use crate::knowing::port_feed_samples::port_sample::hold_sample;

/// A captain aboard at the live rate, with a full load and `tank` and `locker`.
fn at_the_live_rate(tank: u64, locker: u64) -> (Rig, ObjId, HullRow) {
    aboard_with_load(24, tank, locker)
}

fn passage(rig: &mut Rig, who: ObjId, asked: Value) -> Value {
    let frame = feed_passage(rig, who, asked);
    assert_eq!(frame["refused_text"], Value::Null, "{frame}");
    frame["passage"].clone()
}

fn figure(of: &Value, key: &str) -> i64 {
    of[key].as_i64().unwrap_or_else(|| panic!("{key}: {of}"))
}

/// The row of `arrivals` that `arrive` names.
fn arrival(passage: &Value, arrive: Value) -> Value {
    let rows = passage["arrivals"].as_array().expect("the arrivals");
    let row = rows.iter().find(|row| row["arrive"] == arrive);
    row.unwrap_or_else(|| panic!("{arrive}: {rows:?}")).clone()
}

/// **She is there at the hour that was named, on less fuel, with the drive off on the way.** The query,
/// the plan and the departure agree. The voyage in `port.trade` and `port.fleet` has her burn, coast and
/// brake, and it lives through a restart. Leaving the lanes in mid-coast gives back half the burn and
/// not the share of the time.
#[test]
fn a_departure_that_names_its_hour_coasts_and_is_there_by_it() {
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    let hull = ObjId(row.hull);
    let asked = passage(
        &mut rig,
        pilot,
        json!({ "to": "stickney", "arrive": "+8h" }),
    );
    let day = 24 * 3_600;
    assert_eq!(figure(&asked, "total_ic_secs"), 8 * day);
    assert_eq!(asked["asked"]["is_met"], true, "{asked}");
    assert_eq!(asked["asked"]["fuel_t"], Value::Null);
    assert_eq!(asked["asked"]["arrive_ic"], asked["arrival_ic"]);
    let soonest = &asked["soonest"];
    assert!(
        figure(soonest, "burn_t") > 2 * figure(&asked, "burn_t"),
        "{asked}"
    );
    assert!(figure(&asked, "coast_ic_secs") > 4 * day, "{asked}");

    let plan = run(&mut rig.tw, pilot, "+ship/plan stickney arrive=+8h");
    let (burn, _) = plan_numbers(&plan, "Burn ", "(tank ").expect(&plan);
    assert_eq!(asked["burn_t"], burn, "{plan}");
    assert!(plan.contains(" with the drive off and brakes "), "{plan}");
    assert!(
        !plan.contains("Later:") && !plan.contains("Window:"),
        "{plan}"
    );

    let (out, queued) = undock(&mut rig, pilot, "+ship/undock stickney arrive=+8h");
    let filed = voyage(&rig.tw, hull).and_then(|v| v.pending).expect(&out);
    assert_eq!(filed.plan.total_s, 8 * day);
    assert_eq!(filed.plan.burn_t, burn);
    assert!(out.contains(&format!("burns {burn} t")), "{out}");
    land_all(&mut rig, &queued);
    let _ = fire_quietly(&mut rig);
    let depart = filed.plan.depart_ic;
    let flown = ticket(&mut rig.tw, hull, filed.seq).expect("the ticket");
    assert_eq!(flown.plan, filed.plan, "the ticket holds what was asked");

    let _ = to_ic(&mut rig, depart + 4 * day);
    let mut rig = reboot_with(rig, Roster::default());
    let _ = rig.tw.connect(pilot);
    let coast_s = figure(&asked, "coast_ic_secs");
    let turn = (8 * day - coast_s) / 2;
    let phases = json!([
        { "kind": "burn", "until_ic_secs": turn },
        { "kind": "coast", "until_ic_secs": turn + coast_s },
        { "kind": "brake", "until_ic_secs": 8 * day },
    ]);
    let trade = support::pull_feed(&mut rig.tw, pilot, "port.trade", json!({}));
    assert_eq!(trade["ship"]["voyage"]["phases"], phases, "{trade}");
    let fleet = support::pull_feed(
        &mut rig.tw,
        pilot,
        "port.fleet",
        json!({ "sections": ["hulls"] }),
    );
    let fleet = fleet.to_string();
    assert!(fleet.contains(&phases.to_string()), "{fleet}");

    let said = run(&mut rig.tw, pilot, "+helm/decouple");
    assert!(said.contains("Decoupled from corridor leg"), "{said}");
    let book = rig
        .tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>();
    let back = book.expect("the book").free_flights[&hull].prepaid_unflown_t;
    assert!(back.abs_diff(burn / 2) <= 1, "{back} of {burn}");

    // At nine tenths of the time she still coasts, and the time alone would give a tenth.
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    let hull = ObjId(row.hull);
    let (_, queued) = undock(&mut rig, pilot, "+ship/undock stickney arrive=+20h");
    land_all(&mut rig, &queued);
    let filed = voyage(&rig.tw, hull)
        .and_then(|v| v.pending)
        .expect("a clearance");
    let _ = fire_quietly(&mut rig);
    let _ = to_ic(&mut rig, filed.plan.depart_ic + 18 * day);
    let _ = run(&mut rig.tw, pilot, "+helm/decouple");
    let book = rig
        .tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>();
    let back = book.expect("the book").free_flights[&hull].prepaid_unflown_t;
    assert!(
        back.abs_diff(filed.plan.burn_t / 2) <= 1,
        "{back}: {:?}",
        filed.plan
    );
}

/// A bare flight in the feeds: a burn and a brake for each leg, over the whole voyage.
#[test]
fn a_bare_flight_burns_and_brakes_on_every_leg() {
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    let hull = ObjId(row.hull);
    let pending = undock_and_burn(&mut rig, pilot, hull);
    let trade = support::pull_feed(&mut rig.tw, pilot, "port.trade", json!({}));
    assert_eq!(
        trade["ship"]["voyage"]["phases"],
        Value::Null,
        "not away yet"
    );
    let _ = fire_quietly(&mut rig);
    let [first, second] = &pending.plan.legs[..] else {
        panic!("two legs");
    };
    let (one, two) = (i64::from(first.secs), i64::from(second.secs));
    let trade = support::pull_feed(&mut rig.tw, pilot, "port.trade", json!({}));
    assert_eq!(
        trade["ship"]["voyage"]["phases"],
        json!([
            { "kind": "burn", "until_ic_secs": one / 2 },
            { "kind": "brake", "until_ic_secs": one },
            { "kind": "burn", "until_ic_secs": one + two / 2 },
            { "kind": "brake", "until_ic_secs": one + two },
        ])
    );
}

/// **What each arrival takes does not change when it is bought** (C7), and the figures of a row are those
/// of the passage that names it. An hour that cannot be kept is refused, and the arrivals stay (C8). A hop
/// on one body has one.
#[test]
fn the_arrivals_are_for_the_weight_that_she_leaves_with() {
    let (mut rig, pilot, row) = at_the_live_rate(5, 60);
    let hold = hold_vault(&rig.tw, &row);
    let before = passage(&mut rig, pilot, json!({ "to": "stickney" }));
    let named: Vec<&Value> = before["arrivals"]
        .as_array()
        .expect("the arrivals")
        .iter()
        .map(|row| &row["arrive"])
        .collect();
    assert_eq!(named[0], &Value::Null, "{before}");
    assert!(named.contains(&&json!("+8h")) && named.contains(&&json!("+10h")));
    let eight = arrival(&before, json!("+8h"));
    let short = figure(&eight, "tank_short_t");
    assert_eq!(short, figure(&eight, "burn_t") - 5, "{eight}");
    let ask = json!({ "to": "stickney", "arrive": "+8h" });
    let frame = feed_passage(&mut rig, pilot, ask);
    let one = frame["passage"].clone();
    for key in [
        "burn_t",
        "crew_days",
        "total_ic_secs",
        "coast_ic_secs",
        "tank_short_t",
    ] {
        assert_eq!(one[key], eight[key], "{key}: {one}");
    }
    assert_eq!(one["soonest"], before["soonest"]);
    assert_eq!(one["can_depart"], false);
    let why = one["depart_blocked_text"].as_str().expect("a line");
    assert!(why.starts_with("To be at Stickney Yards by "), "{why}");
    assert!(
        why.contains("the tank holds 5 t. Nothing was burned.\nArrival: "),
        "{why}"
    );

    let shown = ["/passage/asked", "/passage/arrivals/2", "/passage/soonest"];
    hold_sample("port_passage_coast.json", &frame, &shown).expect("the sample");

    let more = u64::try_from(short).expect("a figure");
    seed_pool(&mut rig, hold, "propellant", more, LotId(950));
    let after = passage(
        &mut rig,
        pilot,
        json!({ "to": "stickney", "arrive": "+8h" }),
    );
    let bought = arrival(&after, json!("+8h"));
    for key in ["burn_t", "crew_days", "total_ic_secs"] {
        assert_eq!(bought[key], eight[key], "{key}: {bought}");
    }
    assert_eq!(bought["tank_short_t"], 0, "{bought}");
    assert_eq!(after["can_depart"], true, "{after}");
    // The one that fits what is aboard is there too, and she can leave for it.
    let rows = after["arrivals"].as_array().expect("the arrivals");
    let fits: Vec<&Value> = rows.iter().filter(|row| row["fits"] == true).collect();
    let [fits] = fits[..] else {
        panic!("one that fits: {rows:?}");
    };
    assert!(figure(fits, "burn_t") <= figure(&after, "tank_t"), "{fits}");
    let ask = json!({ "to": "stickney", "arrive": fits["arrive"] });
    let taken = passage(&mut rig, pilot, ask);
    assert_eq!(taken["can_depart"], true, "{taken}");
    assert_eq!(taken["burn_t"], fits["burn_t"], "{taken}");

    let soon = passage(
        &mut rig,
        pilot,
        json!({ "to": "stickney", "arrive": "+1h" }),
    );
    assert_eq!(soon["burn_t"], Value::Null, "{soon}");
    assert_eq!(soon["asked"]["is_met"], false, "{soon}");
    assert_eq!(soon["soonest"], after["soonest"], "{soon}");
    assert_eq!(arrival(&soon, json!("+8h"))["burn_t"], bought["burn_t"]);
    // The soonest needs much more, and once that is aboard too it is the flight that was told at first.
    let short = figure(&arrival(&after, Value::Null), "tank_short_t");
    assert!(short > 10, "{after}");
    let more = u64::try_from(short).expect("a figure");
    seed_pool(&mut rig, hold, "propellant", more, LotId(951));
    let filled = passage(&mut rig, pilot, json!({ "to": "stickney" }));
    assert_eq!(filled["soonest"], before["soonest"], "{filled}");
    assert_eq!(filled["burn_t"], before["burn_t"], "{filled}");
    assert_eq!(filled["can_depart"], true, "{filled}");
    let hop = passage(&mut rig, pilot, json!({ "to": "ahuna" }));
    assert_eq!(hop["arrivals"].as_array().map(Vec::len), Some(1), "{hop}");
    let space = passage(&mut rig, pilot, json!({ "to": "neptune" }));
    assert_eq!(
        space["arrivals"].as_array().map(Vec::len),
        Some(1),
        "{space}"
    );
}

/// **The figures hold for every minute about the soonest arrival** (C7): an hour that is kept takes no less
/// than the next one, and what she is short of for the first of them is enough once it is aboard.
#[test]
fn an_hour_just_before_the_soonest_takes_what_it_says() {
    let (mut rig, pilot, row) = at_the_live_rate(5, 60);
    let hold = hold_vault(&rig.tw, &row);
    let bare = passage(&mut rig, pilot, json!({ "to": "luna" }));
    let soonest = figure(&bare["soonest"], "total_ic_secs") / 24 / 60;
    let ask = |minutes: i64| json!({ "to": "luna", "arrive": format!("+{minutes}m") });
    let mut kept: Vec<(i64, i64)> = Vec::new();
    for minutes in soonest - 6..=soonest + 4 {
        if let Some(burn) = passage(&mut rig, pilot, ask(minutes))["burn_t"].as_i64() {
            kept.push((minutes, burn));
        }
    }
    assert!(kept.len() >= 4, "{soonest}: {kept:?}");
    assert!(kept.is_sorted_by(|a, b| a.1 >= b.1), "{soonest}: {kept:?}");
    let (first, burn) = kept[0];
    let more = u64::try_from(burn - 5).expect("more than is aboard");
    seed_pool(&mut rig, hold, "propellant", more, LotId(960));
    let after = passage(&mut rig, pilot, ask(first));
    assert_eq!(figure(&after, "burn_t"), burn, "{kept:?}: {after}");
    assert_eq!(after["tank_short_t"], 0, "{after}");
}

/// Each refusal has its words, and the query, the plan and the departure say the same. Nothing is filed.
#[test]
fn what_cannot_be_kept_is_refused_in_one_line() {
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    let hull = ObjId(row.hull);
    let refused = |rig: &mut Rig, to: &str, more: &str| {
        let (out, queued) = undock(rig, pilot, &format!("+ship/undock {to} {more}"));
        assert!(queued.is_empty(), "{out}");
        assert_eq!(voyage(&rig.tw, hull).and_then(|v| v.pending), None, "{out}");
        let plan = run(&mut rig.tw, pilot, &format!("+ship/plan {to} {more}"));
        let line = out.trim().to_owned();
        let unburned = line.replace(" Nothing was burned.", "");
        if to != "neptune" {
            assert!(plan.contains(&unburned), "{unburned}\n{plan}");
        }
        let mut ask = json!({ "to": to });
        for word in more.split_whitespace() {
            let (key, value) = word.split_once('=').expect("a word");
            ask[key] = value.parse::<u64>().map_or(value.into(), Into::into);
        }
        if more.contains("policy=") || more == "fuel=0" || more == "fuel=x" {
            return line;
        }
        let frame = feed_passage(rig, pilot, ask);
        let told = [
            &frame["refused_text"],
            &frame["passage"]["plan_blocked_text"],
        ];
        assert!(told.contains(&&json!(unburned)), "{unburned}: {frame}");
        line
    };
    for (to, more, line) in [
        ("stickney", "arrive=7:10", aim::BAD_ARRIVE),
        ("stickney", "arrive=now", aim::BAD_ARRIVE),
        ("stickney", "arrive=daily", aim::BAD_ARRIVE),
        ("stickney", "arrive=+25h", aim::BAD_ARRIVE),
        ("stickney", "fuel=0", aim::BAD_FUEL),
        ("stickney", "fuel=x", aim::BAD_FUEL),
        ("stickney", "arrive=+8h policy=cheapest", aim::NO_POLICY),
        ("neptune", "arrive=+8h", aim::NOT_IN_SPACE),
    ] {
        assert_eq!(refused(&mut rig, to, more), line, "{to} {more}");
    }
    let line = refused(&mut rig, "stickney", "arrive=+2h");
    assert!(
        line.starts_with("The Salt Moth cannot be at Stickney Yards by "),
        "{line}"
    );
    assert!(
        line.contains(" UTC ") && line.contains(". The soonest is "),
        "{line}"
    );
    let line = refused(&mut rig, "stickney", "arrive=+8h fuel=3");
    assert!(line.starts_with("To be at Stickney Yards by "), "{line}");
    assert!(
        line.contains(" of reaction mass, more than fuel=3."),
        "{line}"
    );
    let line = refused(&mut rig, "stickney", "fuel=1");
    let head = "1 t is too little for Stickney Yards: within 24 hours she needs at least ";
    assert!(line.starts_with(head), "{line}");
    let line = refused(&mut rig, "ahuna", "arrive=+8h");
    assert!(
        line.starts_with("The hop to Ahuna Flank has one time, "),
        "{line}"
    );
    assert!(line.ends_with(". Leave out arrive= and fuel=."), "{line}");

    // A clock hour is the next one after now.
    let now = rig.tw.world().now();
    let at = now - now.rem_euclid(60) + 9 * 3_600;
    let clock = format!("{:02}:{:02}", at / 3_600 % 24, at / 60 % 60);
    let (out, _) = undock(
        &mut rig,
        pilot,
        &format!("+ship/undock stickney arrive={clock}"),
    );
    let filed = voyage(&rig.tw, hull).and_then(|v| v.pending).expect(&out);
    let left = filed.plan.total_s;
    assert_eq!(left, (at - now) * 24, "{out}");
    assert!(out.contains(&format!("about {clock} UTC")), "{out}");

    // With the clock stopped no hour has a place, and fuel can still be named.
    let mut rig = stocked();
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    load(&mut rig, &row, 80, 60);
    board(&mut rig, pilot);
    let _ = run(&mut rig.tw, GOD, "@tacsim/time rate=0");
    if world_rate(&rig.tw) == 0 {
        let (out, _) = undock(&mut rig, pilot, "+ship/undock stickney arrive=+8h");
        assert_eq!(out.trim(), aim::NO_CLOCK);
        let (out, _) = undock(&mut rig, pilot, "+ship/undock stickney fuel=30");
        assert!(out.contains("Clearance filed for Stickney Yards"), "{out}");
    }
}

/// `+ship/plan` of a bare passage names the later arrivals and what they burn, by the panel's figures.
#[test]
fn a_bare_plan_names_the_later_arrivals() {
    let (mut rig, pilot, _) = at_the_live_rate(80, 60);
    let plan = run(&mut rig.tw, pilot, "+ship/plan stickney");
    let later = plan.lines().find(|line| line.starts_with("Later: "));
    let later = later.unwrap_or_else(|| panic!("{plan}"));
    let sent = passage(&mut rig, pilot, json!({ "to": "stickney" }));
    for hours in ["+8h", "+10h"] {
        let burn = figure(&arrival(&sent, json!(hours)), "burn_t");
        assert!(
            later.contains(&format!("arrive={hours} burns {burn} t")),
            "{later}"
        );
    }
    let hop = run(&mut rig.tw, pilot, "+ship/plan ahuna");
    assert!(!hop.contains("Later: "), "{hop}");
}
