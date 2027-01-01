//! Doc 54 unit DP.1: the times and the fuel of the charts are those of a loaded ship.

use serde_json::{Value, json};

use super::passage_feed::feed_passage;
use super::*;

/// The sky chart of `who`, two seconds after the last question.
fn chart(rig: &mut Rig, who: ObjId) -> Value {
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 2);
    support::pull_feed(&mut rig.tw, who, "sky.chart", json!({}))["chart"].clone()
}

fn route<'a>(chart: &'a Value, venue: &str) -> &'a Value {
    let routes = chart["routes"].as_array().expect("the routes");
    let found = routes.iter().find(|route| route["venue"] == venue);
    found.unwrap_or_else(|| panic!("no route to {venue}: {routes:?}"))
}

/// A world whose bodies move, at the live rate.
fn moving() -> Rig {
    let mut rig = stocked_with(Roster {
        sky_rate: 1_000,
        ..Roster::default()
    });
    set_rate(&mut rig.tw, 24);
    rig
}

/// **Her captain reads the passages of the ship as she is loaded**, by the figures of `port.passage`, before and after the fuel for one is bought. Somebody else
/// reads a full hold, which her load does not change.
#[test]
fn the_charts_have_the_passages_of_her_own_load() {
    let mut rig = moving();
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    let (other, _) = chartered_as(&mut rig, "Other", 2, "Grey Tern");
    let walker = super::pilot(&mut rig, "Walker", 3);
    let hold = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, hold, "metals", 40, LotId(901));
    seed_pool(&mut rig, hold, "provisions", 60, LotId(902));

    let held = |rig: &mut Rig| {
        let chart = chart(rig, pilot);
        assert_eq!(chart["vantage"]["load"], "aboard", "{}", chart["vantage"]);
        assert_eq!(chart["vantage"]["hull"], "Salt Moth");
        for route in chart["routes"].as_array().expect("the routes") {
            let ask = json!({ "to": route["venue"] });
            let passage = feed_passage(rig, pilot, ask)["passage"].clone();
            let now = &route["loaded"];
            assert_eq!(now["burn_t"], passage["burn_t"], "{route}");
            assert_eq!(now["crew_days"], passage["crew_days"], "{route}");
            // The bodies go on between the questions.
            let secs = [&now["total_s"], &passage["total_ic_secs"]];
            let [a, b] = secs.map(|secs| secs.as_i64().expect("seconds"));
            assert!((a - b).abs() <= 30, "{b}: {route}");
            assert_eq!(chart["vantage"]["payload_kg"], passage["payload_kg"]);
        }
        chart
    };
    let others = [other, walker].map(|who| chart(&mut rig, who)["routes"].clone());
    let before = held(&mut rig);
    let stickney = route(&before, "stickney").clone();
    let burn = stickney["loaded"]["burn_t"].as_u64().expect("a burn");
    // With the 1 t that every departure keeps for maneuvers.
    seed_pool(&mut rig, hold, "propellant", burn + 1, LotId(903));
    let after = held(&mut rig);
    assert_eq!(
        route(&after, "stickney")["loaded"]["burn_t"],
        burn,
        "the same once its fuel is aboard"
    );
    // With a full hold it takes more of both, and the captain reads both.
    let figure = |of: &Value, key: &str| of[key].as_i64().expect("a figure");
    let (now, full) = (&stickney["loaded"], &stickney["full"]);
    assert_eq!(full["cargo_t"], 100, "{stickney}");
    assert!(figure(full, "burn_t") > figure(now, "burn_t"), "{stickney}");
    assert!(figure(full, "total_s") > figure(now, "total_s"));

    let said = run(&mut rig.tw, pilot, "+chart");
    let line = said
        .lines()
        .find(|line| line.starts_with("  Stickney Yards: "));
    let line = line.unwrap_or_else(|| panic!("{said}"));
    assert!(line.contains(" at this load ("), "{line}");
    assert!(line.contains(&format!("burn {burn} t")), "{line}");
    let end = format!(" and {} t", figure(full, "burn_t"));
    assert!(
        line.contains("; with a full hold ") && line.contains(&end),
        "{line}"
    );
    // A question that reads no hold is of a full one, and never empty.
    let blind = tacsim::port::chart_frame(rig.tw.world(), pilot).expect("a chart");
    assert_eq!(blind["chart"]["vantage"]["load"], "full");
    let blind = route(&blind["chart"], "stickney");
    assert_eq!(blind["full"]["burn_t"], full["burn_t"], "{blind}");
    assert_eq!(blind["loaded"]["burn_t"], full["burn_t"], "{blind}");

    // The Grey Tern is another captain's: hers is empty, and she is not the Salt Moth.
    assert_eq!(chart(&mut rig, other)["vantage"]["hull"], "Grey Tern");
    let walked = chart(&mut rig, walker);
    assert_eq!(walked["vantage"]["load"], "full");
    assert_eq!(walked["vantage"]["hull"], "Dray-class bulk hauler");
    let now = [other, walker].map(|who| chart(&mut rig, who)["routes"].clone());
    let burns = |routes: &[Value; 2]| -> Vec<Value> {
        let rows = routes
            .iter()
            .flat_map(|of| of.as_array().expect("rows").iter());
        rows.map(|route| route["loaded"]["burn_t"].clone())
            .collect()
    };
    assert_eq!(burns(&now), burns(&others), "another's load moves nothing");
}

/// **The figures of a full hold are what she takes with one**, and they are the figures of a captain whose
/// hold is full. To the far site that is the way out at the weight of its own fuel, in `port.passage` too:
/// she cannot carry the fuel for the leg home as well.
#[test]
fn a_full_hold_is_what_the_chart_says_it_is() {
    let mut rig = moving();
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    let hold = hold_vault(&rig.tw, &row);
    let told = chart(&mut rig, pilot);
    seed_pool(&mut rig, hold, "metals", 100, LotId(901));
    let full = chart(&mut rig, pilot);
    for venue in ["stickney", "luna", "ahuna", "rheasilvia"] {
        let (told, full) = (route(&told, venue), route(&full, venue));
        let near = |a: &Value, b: &Value, by: i64| {
            let (a, b) = (a.as_i64().expect("a figure"), b.as_i64().expect("a figure"));
            assert!((a - b).abs() <= by, "{venue}: {a} and {b}");
        };
        near(
            &told["full"]["burn_t"],
            &full["loaded"]["burn_t"],
            if venue == "ahuna" { 3 } else { 0 },
        );
        near(&told["full"]["total_s"], &full["loaded"]["total_s"], 120);
        assert_eq!(told["full"]["burn_t"], full["full"]["burn_t"]);
    }
    let passage = feed_passage(&mut rig, pilot, json!({ "to": "rheasilvia" }))["passage"].clone();
    let burn = &route(&full, "rheasilvia")["loaded"]["burn_t"];
    assert_eq!(&passage["burn_t"], burn, "{passage}");
    assert!(
        passage["tank_needed_t"].as_u64() > burn.as_u64(),
        "the leg home is still asked for: {passage}"
    );
}

/// **No figure of a chart takes more than a full tank** (doc 54 section 5.1): Titan from Luna with a full
/// hold is a coast of 8 to 10 hours, and the best and the worst day of the year fit too. The
/// window is that of a full hold for whoever asks, and says so.
#[test]
fn no_passage_of_a_chart_takes_more_than_a_full_tank() {
    let mut rig = moving();
    let walker = super::pilot(&mut rig, "Walker", 3);
    let (pilot, row) = chartered(&mut rig, "Pilot", 1);
    let hold = hold_vault(&rig.tw, &row);
    seed_pool(&mut rig, hold, "metals", 10, LotId(901));
    let mine = chart(&mut rig, pilot);
    // Past the hour for which a window is kept, so that this one is worked out anew.
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 200);
    let theirs = chart(&mut rig, walker);
    let extremes = |chart: &Value| -> Vec<[Value; 3]> {
        let rows = chart["window"].as_array().expect("windows").iter();
        rows.map(|row| ["fastest", "cheapest", "worst"].map(|key| row[key].clone()))
            .collect()
    };
    for (mine, theirs) in extremes(&mine).iter().zip(extremes(&theirs)) {
        for (mine, theirs) in mine.iter().zip(&theirs) {
            let burns = [mine, theirs].map(|day| day["burn_t"].as_i64().expect("a burn"));
            assert!((burns[0] - burns[1]).abs() <= 1, "{mine}: {theirs}");
        }
    }
    let said = run(&mut rig.tw, pilot, "+chart stickney");
    assert!(
        said.starts_with(
            "The window for Stickney Yards from Ceres Freeport, a Dray-class bulk hauler with a full \
             hold of 100 t, scanned"
        ),
        "{said}"
    );
    let gallery = station_room(&rig.tw, "luna_port", "room.l01_berth_gallery");
    teleport(&mut rig.tw, walker, gallery);
    // The one hull of the programme there is the Concord's own cruiser. A captain has a Dray.
    let from_luna = chart(&mut rig, walker);
    assert_eq!(from_luna["vantage"]["hull"], "Dray-class bulk hauler");
    assert_eq!(from_luna["vantage"]["body"], "luna");
    for chart in [&theirs, &from_luna] {
        for row in chart["window"].as_array().expect("windows") {
            for key in ["now", "fastest", "cheapest", "worst"] {
                let burn = row[key]["burn_t"].as_u64().expect("a burn");
                assert!(burn <= 79, "{key}: {row}");
            }
        }
    }
    let titan = route(&from_luna, "titan");
    assert_eq!(titan["full"]["burn_t"], 79, "{titan}");
    let minutes = titan["full"]["total_s"].as_i64().expect("seconds") / 24 / 60;
    assert!((8 * 60..10 * 60).contains(&minutes), "{minutes}: {titan}");
    assert_eq!(titan["direct"], Value::Null, "{titan}");
}
