//! Choosing a passage, against the server's own sample files (doc 53 unit CL.34). The web and Unity read the same
//! file of cases and words.

#![cfg(test)]

use std::time::Duration;

use super::super::quests::{self, KNOWN_DESTINATIONS, QuestsSnapshot};
use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, and two tabs on is Sailing.
const SAILING: &[u8] = b"\x14\t\t";

impl Passages {
    /// A short hop to every port, for which only an empty tank or an empty locker is too little.
    pub fn hops(tank_kg: i64, stores: i64) -> Passages {
        Passages::needing(1, 1, tank_kg, stores)
    }

    /// Every voyage takes this much.
    pub fn needing(burn: i64, days: i64, tank_kg: i64, stores: i64) -> Passages {
        let tank = tank_kg / 1_000;
        let (fuel, food) = ((burn - tank).max(0), (days - stores).max(0));
        let blocked = match (fuel, food) {
            (0, 0) => Value::Null,
            (0, _) => json!("The locker is short."),
            _ => json!("The tank is short."),
        };
        let passage = Passage::of(&json!({ "passage": {
            "tank_t": tank, "tank_needed_t": burn, "tank_short_t": fuel,
            "stores_crew_days": stores, "stores_needed_crew_days": days, "stores_short_crew_days": food,
            "total_ic_secs": 86_400, "can_depart": blocked.is_null(), "depart_blocked_text": blocked,
        } }));
        let port = |(venue, name, _): &(&str, &str, &[&str])| Destination {
            venue: (*venue).to_owned(),
            name: (*name).to_owned(),
            is_site: false,
        };
        let ports: Vec<_> = KNOWN_DESTINATIONS.iter().map(port).collect();
        Passages {
            to: ports
                .iter()
                .map(|port| (port.venue.clone(), passage.clone()))
                .collect(),
            ports: Some(ports),
        }
    }
}

fn cases() -> Vec<Value> {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/fixtures/passage.json"
    );
    let text = std::fs::read_to_string(path).expect("the cases");
    let file: Value = serde_json::from_str(&text).expect("the cases");
    file["cases"].as_array().expect("a list").clone()
}

fn frame(case: &Value) -> Value {
    let mut frame = sample(&format!(
        "{}.json",
        case["sample"].as_str().expect("a file")
    ));
    for (pointer, value) in case["set"].as_object().into_iter().flatten() {
        let (of, key) = pointer.rsplit_once('/').expect("a pointer");
        frame.pointer_mut(of).expect(pointer)[key] = value.clone();
    }
    for pointer in case["drop"].as_array().into_iter().flatten() {
        let pointer = pointer.as_str().expect("a pointer");
        let (of, key) = pointer.rsplit_once('/').expect("a pointer");
        let of = frame.pointer_mut(of).expect(pointer).as_object_mut();
        of.expect(pointer).remove(key);
    }
    frame
}

#[test]
fn it_says_the_words_that_every_client_says() {
    for case in cases() {
        let it = Passage::of(&frame(&case));
        let said = json!({
            "tag": it.tag, "supplies": it.supplies, "time": it.time, "reason": it.reason, "advice": it.advice,
            "short": [it.tank_short, it.stores_short],
        });
        assert_eq!(said, case["says"], "{}", case["name"]);
    }
    assert_eq!(
        Passage::default().reason,
        "The server was asked for the passage."
    );
    let refused = SectionView::Failed(Trouble::Refused("Not now.".to_owned()));
    assert_eq!(Passage::read(&refused).reason, "Not now.");
    let silent = Passage::read(&SectionView::Failed(Trouble::NoAnswer));
    assert_eq!(
        (silent.tag.as_str(), silent.reason.as_str()),
        ("[UNKNOWN]", "The server did not answer.")
    );
}

/// The loaded ship of 53a B-574: 42 t of fuel, and a voyage to Ceres that takes 59 t.
fn loaded_ship() -> RecordedServer {
    let cases = cases();
    let case = cases
        .iter()
        .find(|case| case["name"].as_str().unwrap_or("").contains("B-574"));
    let mut server = RecordedServer::new();
    server
        .frames
        .insert(PASSAGE_FEED.to_owned(), frame(case.expect("the case")));
    server
}

#[test]
fn the_quest_rail_and_what_it_buys_first_take_the_servers_figure_and_not_the_tank_alone() {
    let snap = quests::parse_frame(
        &json!({ "schema": 1, "available": [], "completed": [], "active": [{
        "key": quests::GUIDED_TOUR_KEYS[6],
        "title": "Sell the Ore",
        "checkpoints": [{
            "id": "sell_carbon_ore", "title": "Sell 1t carbon_ore at Stickney Yards",
            "instructions": "Fly to Stickney Yards (+ship/plan stickney).", "checked": false, "live_ready": false,
        }],
    }] }),
    );
    let hold = quests::QuestStowageTelemetry {
        cargo_kg: 45_000,
        propellant_kg: 42_000,
        provisions_days: 146,
        cargo_lots: vec![("tacsim:carbon_ore".into(), "Carbon Ore".into(), 45)],
        passages: Passages::needing(59, 10, 42_000, 146),
    };
    let port = Some("ceres");
    let rail = quests::render_quest_tracker_lines_full(&snap, None, None, Some(&hold), port);
    let rail: Vec<_> = rail.iter().map(ToString::to_string).collect();
    let rail = rail.join("\n");
    assert!(
        rail.contains("[FUEL SHORT] Fuel 42/59 t (17 t short)"),
        "{rail}"
    );
    let need = QuestsSnapshot::origin_port_restock_need(&snap.active[0], &hold, "ceres");
    let need = need.expect("she is short of fuel");
    assert_eq!(
        (need.commodity_slug.as_str(), need.target_quantity),
        ("propellant", 59)
    );
}

fn asked(server: &RecordedServer) -> Vec<Value> {
    let asked = server.asked.iter().filter(|ask| ask.feed == PASSAGE_FEED);
    asked.map(|ask| ask.params.clone()).collect()
}

#[test]
fn the_sailing_tab_shows_the_verdict_and_the_reason_and_lets_her_leave_only_when_the_server_does() {
    let mut server = loaded_ship();
    server.press(SAILING);
    server.pass(ANSWERED);
    let _ = server.screen();
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(
        screen.contains("[FUEL SHORT] Fuel 42/59 t (17 t short)"),
        "{screen}"
    );
    assert!(
        screen.contains("You undock from aboard the Passenger Moth."),
        "{screen}"
    );
    // The ports are those that the server clears her for.
    assert!(
        screen.contains("Ceres Freeport") && screen.contains("Isidis Concession"),
        "{screen}"
    );
    assert!(!screen.contains("Ligeia Terminal"), "{screen}");
    assert_eq!(asked(&server), [json!({}), json!({ "to": "ceres" })]);
    server.press(b"uu");
    assert!(server.commands.is_empty(), "{:?}", server.commands);

    server
        .frames
        .insert(PASSAGE_FEED.to_owned(), sample("port_passage.json"));
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    assert!(server.screen().contains("[READY TO LEAVE] Fuel 108/50 t"));
    server.press(b"uu");
    assert_eq!(server.commands, ["+ship/undock ceres"]);
}

#[test]
fn it_asks_again_when_the_ship_or_the_money_has_changed_and_waits_when_it_asks_too_often() {
    let mut server = loaded_ship();
    let show = Passages::shows(&["ceres".to_owned()], false);
    server.app.port_feeds.show("test", show);
    server.pass(ANSWERED);
    for (section, times) in [
        ("port.trade/ship", 2),
        ("port.finance/credit", 2),
        ("port.fleet/hulls", 3),
        ("port.trade/balance", 4),
    ] {
        server.change(&[section]);
        server.pass(ANSWERED);
        assert_eq!(asked(&server).len(), times, "{section}");
    }

    let held = server.frames[PASSAGE_FEED].clone();
    let mut wait = held.clone();
    wait["passage"] = Value::Null;
    wait["refused_text"] = json!("You ask too often.");
    wait["ask_again_utc"] = json!(held["now_utc"].as_i64().expect("a time") + 3);
    server.frames.insert(PASSAGE_FEED.to_owned(), wait);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    let read = |server: &RecordedServer| {
        Passages::read(&server.app.port_feeds, &["ceres".to_owned()])
            .to("ceres")
            .tag
    };
    assert_eq!(
        (asked(&server).len(), read(&server).as_str()),
        (5, "[FUEL SHORT]")
    );
    server.frames.insert(PASSAGE_FEED.to_owned(), held);
    server.pass(Duration::from_secs(2));
    assert_eq!(asked(&server).len(), 5);
    server.pass(Duration::from_secs(2));
    assert_eq!(asked(&server).len(), 6);
}
