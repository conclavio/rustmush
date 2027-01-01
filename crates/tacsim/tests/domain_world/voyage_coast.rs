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
    assert_eq!(short, figure(&eight, "burn_t") + 1 - 5, "{eight}");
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
        why.contains(&format!(
            "the tank holds 5 t. Buy {short} t of reaction mass. Nothing was burned.\nArrival: "
        )),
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
    assert!(figure(fits, "burn_t") < figure(&after, "tank_t"), "{fits}");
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
    let more = u64::try_from(burn + 1 - 5).expect("more than is aboard");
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

/// The number before `unit` in what a refusal says to buy.
pub(super) fn to_buy(line: &str, unit: &str) -> Option<u64> {
    let (_, buy) = line.split_once(" Buy ")?;
    let (buy, _) = buy.split_once(". ")?;
    let part = buy.split(" and ").find(|part| part.ends_with(unit))?;
    part.split_whitespace().next()?.parse().ok()
}

/// **She buys what the refusal names, and then she leaves** (play of 2026-12-28): from an empty tank and from
/// a part of one, with and without stores, for the soonest arrival, a span, a clock hour, a limit of fuel and
/// a way with a stop. The plan and the panel name the same burn, before and after.
#[test]
fn what_a_refusal_says_to_buy_is_enough() {
    for (tank, locker, more) in [
        (0, 60, ""),
        (3, 60, ""),
        (0, 60, "arrive=+8h"),
        (2, 1, "arrive=+8h"),
        (3, 60, "arrive=clock"),
        (0, 60, "fuel=25"),
        (0, 60, "via=kirkwood"),
        (2, 1, "via=kirkwood arrive=+9h"),
        (3, 60, "throttle=600"),
    ] {
        let (mut rig, pilot, row) = at_the_live_rate(tank, locker);
        let hull = ObjId(row.hull);
        let hold = hold_vault(&rig.tw, &row);
        let at = rig.tw.world().now() + 9 * 3_600;
        let clock = format!("arrive={:02}:{:02}", at / 3_600 % 24, at / 60 % 60);
        let more = more.replace("arrive=clock", &clock);
        let line = format!("+ship/undock stickney {more}");
        let told = format!("{tank} t, {locker} crew-days, {more}");
        let (out, queued) = undock(&mut rig, pilot, &line);
        assert!(queued.is_empty(), "{told}: {out}");
        let fuel = to_buy(&out, "t of reaction mass").unwrap_or_else(|| panic!("{told}: {out}"));
        let stores = to_buy(&out, "crew-days of stores").unwrap_or(0);
        assert_eq!(stores > 0, locker == 1, "{told}: {out}");
        let plan = format!("+ship/plan stickney {more}");
        let burn = |plan: &str| plan_numbers(plan, "Burn ", "(tank ").expect(plan).0;
        let passage_line = |plan: &str| {
            let line = plan.lines().find(|line| line.starts_with("Passage "));
            line.expect("the time").to_owned()
        };
        let before = run(&mut rig.tw, pilot, &plan);
        // The 1 t for maneuvers is bought with the burn.
        assert_eq!(burn(&before) + 1, tank + fuel, "{told}: {before}");
        assert!(
            before.contains(&format!("; {fuel} t short with 1 t for maneuvers")),
            "{told}: {before}"
        );

        seed_pool(&mut rig, hold, "propellant", fuel, LotId(980));
        if stores > 0 {
            seed_pool(&mut rig, hold, "provisions", stores, LotId(981));
        }
        let after = run(&mut rig.tw, pilot, &plan);
        assert_eq!(burn(&after), burn(&before), "{told}: {after}");
        assert_eq!(passage_line(&after), passage_line(&before), "{told}");
        let (out, _) = undock(&mut rig, pilot, &line);
        let filed = voyage(&rig.tw, hull).and_then(|v| v.pending);
        assert_eq!(
            filed.expect(&told).plan.burn_t + 1,
            tank + fuel,
            "{told}: {out}"
        );
    }
    // The least that a flight takes is for a ship with it aboard, in the hint too.
    let mut wrong = Vec::new();
    for (way, more_t) in [
        ("stickney", 0),
        ("luna", 0),
        ("stickney via=kirkwood", 0),
        ("stickney throttle=500", 0),
        ("luna throttle=400", 0),
        ("luna throttle=300", 30),
    ] {
        let (mut rig, pilot, row) = at_the_live_rate(0, 60);
        let hold = hold_vault(&rig.tw, &row);
        if more_t > 0 {
            seed_pool(&mut rig, hold, "metals", more_t, LotId(981));
        }
        let (out, _) = undock(&mut rig, pilot, &format!("+ship/undock {way} fuel=1"));
        let said = out.split("she needs at least ").skip(1);
        let said: Vec<u64> = said
            .filter_map(|least| least.split(' ').next()?.parse().ok())
            .collect();
        let [least, hint] = said[..] else {
            panic!("{out}");
        };
        assert_eq!(hint, least, "{out}");
        seed_pool(&mut rig, hold, "propellant", least + 1, LotId(980));
        let line = format!("+ship/undock {way} fuel={least}");
        let (out, _) = undock(&mut rig, pilot, &line);
        if !out.contains("Clearance filed for ") {
            wrong.push(format!("{line}: {out}"));
        }
    }
    assert!(wrong.is_empty(), "{wrong:#?}");
}

/// **So does one that is bound for a place in open space**, by the figures of the panel.
#[test]
fn what_a_refusal_says_to_buy_is_enough_for_open_space() {
    for (to, tank, throttle) in [
        ("ceres_halo", 0, 500),
        ("pallas_inclined_belt", 0, 500),
        ("pallas_inclined_belt", 3, 500),
        ("neptune", 0, 1_000),
        ("neptune", 3, 1_000),
        ("saturn", 0, 500),
    ] {
        let (mut rig, pilot, row) = at_the_live_rate(tank, 120);
        let hold = hold_vault(&rig.tw, &row);
        let line = format!("+ship/undock {to} throttle={throttle}");
        let told = format!("{line} on {tank} t");
        let (out, _) = undock(&mut rig, pilot, &line);
        let fuel = to_buy(&out, "t of reaction mass").unwrap_or_else(|| panic!("{told}: {out}"));
        let ask = json!({ "to": to, "throttle": throttle });
        let sent = passage(&mut rig, pilot, ask);
        assert_eq!(sent["tank_short_t"], json!(fuel), "{told}: {out}");
        let blocked = sent["depart_blocked_text"].as_str().expect(&told);
        assert_eq!(to_buy(blocked, "t of reaction mass"), Some(fuel), "{told}");
        seed_pool(&mut rig, hold, "propellant", fuel, LotId(980));
        let (out, queued) = undock(&mut rig, pilot, &line);
        assert_eq!(queued.len(), 1, "{told}: {out}");
    }
}

/// **A refusal never says to buy more stores than the locker takes.** It says how much that is.
#[test]
fn a_refusal_says_what_the_locker_takes() {
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    for who in ["Asha", "Bram", "Cleo", "Dima", "Esme", "Finn"] {
        let guest = rig.tw.spawn_player(who);
        teleport(&mut rig.tw, guest, room_of(&row, "airlock"));
    }
    let (out, _) = undock(&mut rig, pilot, "+ship/undock saturn throttle=250");
    assert_eq!(to_buy(&out, "crew-days of stores"), None, "{out}");
    assert!(
        out.contains(" crew-days of stores short. Her locker takes 120 crew-days at most. Nothing"),
        "{out}"
    );
}

/// **The window line speaks of the flight that the plan shows**: with fuel still to be bought, the day that
/// it names takes what the plan of that day says.
#[test]
fn the_window_is_of_the_flight_that_she_would_make() {
    let mut named = 0;
    for to in ["stickney", "luna"] {
        let mut rig = stocked_with(Roster {
            sky_rate: 1_000,
            ..Roster::default()
        });
        let (pilot, row) = chartered(&mut rig, "Pilot", 1);
        load(&mut rig, &row, 0, 60);
        set_rate(&mut rig.tw, 24);
        board(&mut rig, pilot);
        let start = ic_now(&rig.tw);
        let ask = format!("+ship/plan {to}");
        let plan = run(&mut rig.tw, pilot, &ask);
        let window = plan.lines().find(|line| line.starts_with("Window: "));
        let window = window.unwrap_or_else(|| panic!("{plan}")).to_owned();
        let Some((_, day)) = window.split_once("(in ") else {
            continue;
        };
        let (days, rest) = day.split_once(" IC days): ").expect(&window);
        let (_, burn) = rest.split_once(" and ").expect(&window);
        let burn: u64 = burn
            .split(' ')
            .next()
            .and_then(|n| n.parse().ok())
            .expect(&window);
        let days: i64 = days.parse().expect(&window);
        let _ = to_ic(&mut rig, start + days * 86_400);
        let then = run(&mut rig.tw, pilot, &ask);
        assert_eq!(
            plan_numbers(&then, "Burn ", "(tank ").map(|(burn, _)| burn),
            Some(burn),
            "{window}: {then}"
        );
        named += 1;
    }
    assert!(named > 0, "no better day");
}

/// **The soonest that a refusal names is that of the ship with the fuel aboard**: the one of the panel, and
/// she is there by it once the fuel is bought.
#[test]
fn the_soonest_is_for_the_weight_that_she_leaves_with() {
    let (mut rig, pilot, row) = at_the_live_rate(0, 60);
    let hold = hold_vault(&rig.tw, &row);
    let (soon, _) = undock(&mut rig, pilot, "+ship/undock stickney arrive=+2h");
    let tail = |line: &str| {
        let (_, tail) = line.split_once("The soonest is ").expect(line);
        tail.split(" t.").next().expect(line).to_owned()
    };
    let feed = passage(
        &mut rig,
        pilot,
        json!({ "to": "stickney", "arrive": "+2h" }),
    );
    let burn = figure(&feed["soonest"], "burn_t");
    assert!(
        tail(&soon).ends_with(&format!(", on {burn}")),
        "{burn}: {soon}"
    );
    let blocked = feed["plan_blocked_text"].as_str().expect("a line");
    assert_eq!(tail(blocked), tail(&soon));
    let plan = run(&mut rig.tw, pilot, "+ship/plan stickney arrive=+2h");
    assert_eq!(tail(&plan), tail(&soon));
    // What an hour takes, where it is more than the fuel that is named with it.
    for hour in ["+250m", "+260m", "+270m", "+5h"] {
        let feed = passage(&mut rig, pilot, json!({ "to": "stickney", "arrive": hour }));
        let burn = figure(&feed, "burn_t");
        let line = format!("+ship/undock stickney arrive={hour} fuel=2");
        let (out, _) = undock(&mut rig, pilot, &line);
        let takes = format!(" takes {burn} t of reaction mass, more than fuel=2.");
        assert!(out.contains(&takes), "{hour}, {takes}: {out}");
    }

    seed_pool(
        &mut rig,
        hold,
        "propellant",
        u64::try_from(burn + 1).expect("a figure"),
        LotId(980),
    );
    let (out, _) = undock(&mut rig, pilot, "+ship/undock stickney");
    let told = tail(&soon);
    let (hour, _) = told.split_once(", on ").expect(&told);
    assert!(out.contains(&format!("about {hour}")), "{hour}: {out}");
}

/// **Where fuel is still to be bought, the soonest flight takes none that makes her no sooner.** No limit of
/// fuel is there more than a minute before it, and no later row of the choice is as early. With the fuel
/// for full thrust aboard she flies as she always did.
#[test]
fn the_soonest_takes_no_fuel_for_nothing() {
    for to in ["stickney", "luna"] {
        let (mut rig, pilot, _) = at_the_live_rate(0, 60);
        let bare = passage(&mut rig, pilot, json!({ "to": to }));
        let rows = bare["arrivals"].as_array().expect("the arrivals").clone();
        let soonest = &rows[0];
        assert_eq!(soonest["arrive"], Value::Null);
        let (best, burn) = (figure(soonest, "total_ic_secs"), figure(soonest, "burn_t"));
        let minute = 24 * 60;
        let mut sooner = 0;
        for fuel in 20..=80 {
            let row = passage(&mut rig, pilot, json!({ "to": to, "fuel": fuel }));
            let Some(secs) = row["total_ic_secs"].as_i64() else {
                continue;
            };
            assert!(
                secs + minute >= best,
                "{to} on {fuel} t: {secs} before {best}"
            );
            if fuel < burn {
                assert!(secs > best, "{to} on {fuel} t is as soon as on {burn}");
            }
            sooner += i64::from(secs <= best);
        }
        assert!(sooner > 0, "{to}");
        for row in &rows[1..] {
            assert!(figure(row, "total_ic_secs") > best, "{to}: {rows:?}");
        }
        let (mut full, pilot, _) = at_the_live_rate(80, 60);
        let bare = passage(&mut full, pilot, json!({ "to": to }));
        assert_eq!(bare["coast_ic_secs"], 0, "{bare}");
        assert!(figure(&bare, "burn_t") > burn, "{to}: {bare}");
    }
}

/// `+ship` and `+travel/status` say what she does now, from the plan that she flies.
#[test]
fn a_ship_under_way_says_what_she_does_now() {
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    let hull = ObjId(row.hull);
    let (_, queued) = undock(&mut rig, pilot, "+ship/undock stickney arrive=+8h");
    let plan = voyage(&rig.tw, hull)
        .and_then(|v| v.pending)
        .expect("a clearance")
        .plan;
    land_all(&mut rig, &queued);
    let _ = fire_quietly(&mut rig);
    let leg = &plan.legs[0];
    let turn = i64::from(leg.secs - leg.coast_s) / 2;
    let brakes = turn + i64::from(leg.coast_s);
    for (at, says) in [
        (0, "Burning; the drive goes off in "),
        (turn + 3_600, "Coasting, drive off; brakes in "),
        (brakes + 3_600, "Braking."),
    ] {
        let _ = to_ic(&mut rig, plan.depart_ic + at);
        for ask in ["+ship", "+travel/status"] {
            let said = run(&mut rig.tw, pilot, ask);
            assert!(said.contains(says), "{at} {ask}: {said}");
        }
    }
    // A bare flight turns, and one that is not away says nothing of it.
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    assert!(!run(&mut rig.tw, pilot, "+ship").contains("Burning"));
    let _ = undock_and_burn(&mut rig, pilot, ObjId(row.hull));
    let _ = fire_quietly(&mut rig);
    let said = run(&mut rig.tw, pilot, "+ship");
    assert!(said.contains("Burning; she turns to brake in "), "{said}");
}

/// A ship `hours` IC hours out on a passage of eight days to Stickney that took all her fuel but 1 t. She
/// had `locker` crew-days when she left.
fn away_on_the_last_of_her_fuel(locker: u64, hours: i64) -> (Rig, ObjId, ObjId) {
    let (mut rig, pilot, row) = at_the_live_rate(0, locker);
    let hull = ObjId(row.hull);
    let hold = hold_vault(&rig.tw, &row);
    let line = "+ship/undock stickney arrive=+8h";
    let (out, _) = undock(&mut rig, pilot, line);
    let fuel = to_buy(&out, "t of reaction mass").expect(&out);
    seed_pool(&mut rig, hold, "propellant", fuel, LotId(980));
    let (out, queued) = undock(&mut rig, pilot, line);
    land_all(&mut rig, &queued);
    let filed = voyage(&rig.tw, hull).and_then(|v| v.pending).expect(&out);
    assert_eq!(filed.plan.burn_t + 1, fuel, "all but the 1 t: {out}");
    let _ = fire_quietly(&mut rig);
    let _ = to_ic(&mut rig, filed.plan.depart_ic + hours * 3_600);
    (rig, pilot, hull)
}

/// **A ship that leaves the lanes in mid-coast is not lost** (play of 2026-12-28): the answer and
/// `+helm/status` say what is credited to her, and the autopilot takes her in on that, with the drive off on
/// the way.
#[test]
fn a_decouple_in_mid_coast_leaves_a_way_in() {
    let (mut rig, pilot, hull) = away_on_the_last_of_her_fuel(60, 60);
    let said = run(&mut rig.tw, pilot, "+helm/decouple");
    assert!(said.contains("Decoupled from corridor leg"), "{said}");
    let book = rig
        .tw
        .world()
        .module_state::<tacsim::space::SpaceBubbleBook>();
    let credit = book.expect("the book").free_flights[&hull].prepaid_unflown_t;
    let told =
        format!("{credit} t of the fuel for that passage is credited to her next +helm/autopilot.");
    assert!(said.contains(&told), "{said}");
    let status = run(&mut rig.tw, pilot, "+helm/status");
    assert!(status.contains(&told), "{status}");
    let out = run(&mut rig.tw, pilot, "+helm/autopilot stickney");
    assert!(
        out.contains("Autopilot engaged for Stickney Yards"),
        "{out}"
    );
    let flown = voyage(&rig.tw, hull)
        .and_then(|v| v.departed)
        .and_then(|departed| departed.plan)
        .expect("the plan");
    // With the 1 t that she kept for maneuvers.
    assert!(flown.burn_t <= credit + 1, "{credit}: {flown:?}");
    assert!(flown.legs[0].coast_s > 0, "{flown:?}");
}

/// **Where nothing aboard would stop her, a decouple asks once more**, says which store is short, and does
/// nothing before the answer.
#[test]
fn a_decouple_that_strands_her_asks_first() {
    let cannot = "She cannot stop at any port from here: ";
    let (mut rig, pilot, _) = away_on_the_last_of_her_fuel(60, 24);
    // The credit and the 1 t for maneuvers still take her to a port, and each new flight takes more of both.
    let mut asked = run(&mut rig.tw, pilot, "+helm/decouple");
    for _ in 0..6 {
        if asked.contains(cannot) {
            break;
        }
        let mut ports = ["stickney", "deimos", "isidis", "ceres", "luna"].into_iter();
        let found = ports.any(|port| {
            let out = run(&mut rig.tw, pilot, &format!("+helm/autopilot {port}"));
            out.contains("Autopilot engaged for")
        });
        assert!(found, "a port in reach: {asked}");
        let burn = drain_space_and_industry(&mut rig.tw);
        land_quietly(&mut rig, &burn);
        let later = ic_now(&rig.tw) + 24 * 3_600;
        let _ = to_ic(&mut rig, later);
        asked = run(&mut rig.tw, pilot, "+helm/decouple");
    }
    let fuel = format!("{cannot}the tank holds 0 t, and ");
    assert!(asked.contains(&fuel), "{asked}");
    assert!(!asked.contains("crew-days"), "{asked}");

    let (mut rig, pilot, hull) = away_on_the_last_of_her_fuel(8, 60);
    let asked = run(&mut rig.tw, pilot, "+helm/decouple");
    let stores = format!("{cannot}that takes ");
    let have = " crew-days of stores at least, and the locker holds 0. She would drift.";
    assert!(asked.contains(&stores) && asked.contains(have), "{asked}");
    assert!(!asked.contains("the tank"), "{asked}");
    assert!(asked.contains("type: +helm/decouple go"), "{asked}");
    let adrift = |rig: &Rig| {
        let book = rig
            .tw
            .world()
            .module_state::<tacsim::space::SpaceBubbleBook>();
        book.is_some_and(|book| book.free_flight_for_hull(hull).is_some())
    };
    assert!(!adrift(&rig));
    let said = run(&mut rig.tw, pilot, "+helm/decouple go");
    assert!(said.contains("Decoupled from corridor leg"), "{said}");
    assert!(adrift(&rig));
}

/// **An hour that is far off is asked about once more**, with how long it is; one that is near is not. The
/// answer to `go` names the length too.
#[test]
fn an_hour_of_tomorrow_is_asked_about_once_more() {
    let (mut rig, pilot, row) = at_the_live_rate(80, 60);
    let hull = ObjId(row.hull);
    let past = (rig.tw.world().now() - 600).rem_euclid(86_400);
    let clock = format!("{:02}:{:02}", past / 3_600, past / 60 % 60);
    let line = format!("+ship/undock stickney arrive={clock}");
    let (asked, queued) = undock(&mut rig, pilot, &line);
    assert!(queued.is_empty(), "{asked}");
    assert_eq!(voyage(&rig.tw, hull).and_then(|v| v.pending), None);
    assert!(asked.starts_with("That is 23 h "), "{asked}");
    assert!(
        asked.trim_end().ends_with(&format!("type: {line} go")),
        "{asked}"
    );
    let (said, queued) = undock(&mut rig, pilot, &format!("{line} go"));
    assert_eq!(queued.len(), 1, "{said}");
    assert!(said.contains(" That is 23 h "), "{said}");

    let (mut rig, pilot, _) = at_the_live_rate(80, 60);
    let (said, queued) = undock(&mut rig, pilot, "+ship/undock stickney arrive=+20h");
    assert_eq!(queued.len(), 1, "a span is what it says: {said}");
}

/// A way with a stop is told as two legs, with the place where she stops.
#[test]
fn a_plan_with_a_stop_speaks_of_two_legs() {
    let (mut rig, pilot, _) = at_the_live_rate(80, 60);
    let two = " She flies it in two legs, with a stop at Kirkwood Depot.";
    for more in ["via=kirkwood", "via=kirkwood arrive=+10h"] {
        let plan = run(&mut rig.tw, pilot, &format!("+ship/plan stickney {more}"));
        assert!(plan.contains(two), "{plan}");
    }
    let plan = run(&mut rig.tw, pilot, "+ship/plan stickney arrive=+8h");
    assert!(!plan.contains(" legs"), "{plan}");
}
