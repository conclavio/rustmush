//! Choosing a passage, against the server's own sample files (doc 53 unit CL.34). The web and Unity read the same
//! file of cases and words.

#![cfg(test)]

use std::time::Duration;

use super::super::port_feeds::GATHER;
use super::super::quests::{self, KNOWN_DESTINATIONS, QuestsSnapshot};
use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// A request is out by then.
const ASKED: Duration = GATHER.saturating_add(super::super::pixel::FRAME_INTERVAL);

/// Ctrl-T opens the drawer on its Jobs tab, and two tabs on is Sailing.
const SAILING: &[u8] = b"\x14\t\t";

impl Passages {
    /// A short hop to every port, for which only an empty tank or an empty locker is too little.
    pub fn hops(tank_kg: i64, stores: i64) -> Passages {
        Passages::needing(1, 1, tank_kg, stores)
    }

    /// Every voyage burns this much, and 1 t of fuel stays aboard for maneuvers.
    pub fn needing(burn: i64, days: i64, tank_kg: i64, stores: i64) -> Passages {
        let tank = tank_kg / 1_000;
        let (fuel, food) = ((burn + 1 - tank).max(0), (days - stores).max(0));
        let blocked = match (fuel, food) {
            (0, 0) => Value::Null,
            (0, _) => json!("The locker is short."),
            _ => json!("The tank is short."),
        };
        let passage = Passage::of(&json!({ "passage": {
            "burn_t": burn, "maneuver_t": 1, "tank_t": tank, "tank_needed_t": burn + 1, "tank_short_t": fuel,
            "stores_crew_days": stores, "stores_needed_crew_days": days, "stores_short_crew_days": food,
            "total_ic_secs": 86_400, "can_depart": blocked.is_null(), "depart_blocked_text": blocked,
        } }));
        let port = |(venue, name, _): &(&str, &str, &[&str])| Destination {
            venue: (*venue).to_owned(),
            name: (*name).to_owned(),
            is_site: false,
            about: None,
        };
        let ports: Vec<_> = KNOWN_DESTINATIONS.iter().map(port).collect();
        Passages {
            aimed: None,
            to: ports
                .iter()
                .map(|port| (port.venue.clone(), passage.clone()))
                .collect(),
            ports: Some(ports),
        }
    }
}

/// The part `key` of the words of all three clients.
pub fn shared(key: &str) -> Vec<Value> {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/fixtures/passage.json"
    );
    let text = std::fs::read_to_string(path).expect("the cases");
    let file: Value = serde_json::from_str(&text).expect("the cases");
    file[key].as_array().expect("a list").clone()
}

fn cases() -> Vec<Value> {
    shared("cases")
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
    let leaves = cases()
        .into_iter()
        .filter(|case| case["leaves"].is_string());
    let mut told = 0;
    for case in leaves {
        let now = case["now_utc"].as_i64().expect("a time");
        let has_hour = case["has_hour"].as_bool().expect("whether");
        let said =
            Passage::of(&frame(&case)).leaving_words(now, has_hour, case["at_once"] != false);
        assert_eq!(said, case["leaves"], "{}", case["name"]);
        told += 1;
    }
    assert!(told > 5);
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

#[test]
fn each_arrival_and_what_a_later_one_saves_have_the_words_that_every_client_says() {
    for case in shared("choices") {
        let name = &case["name"];
        let frame = frame(&case);
        let now = case["now_utc"].as_i64().expect("a time");
        let passage = Passage::of(&frame);
        let rows: Vec<_> = passage.arrivals.iter().map(|row| row.words(now)).collect();
        assert_eq!(json!(rows), case["rows"], "{name}");
        for saves in case["saves"].as_array().expect("a list") {
            let said = match saves[0].as_u64() {
                None => passage.saves.clone(),
                Some(at) => {
                    let row = &frame["passage"]["arrivals"][usize::try_from(at).expect("a row")];
                    let number = |key: &str| row[key].as_i64();
                    let (secs, burn) = (number("total_ic_secs"), number("burn_t"));
                    saves_words(&passage.arrivals, secs, burn, 24)
                }
            };
            assert_eq!(json!(said), saves[1], "{name}: {}", saves[0]);
        }
    }
    let later = shared("later_arrivals");
    let named: Vec<_> = later.iter().map(|pair| pair[0].clone()).collect();
    assert_eq!(json!(named), json!(arrivals::LATER_ARRIVALS));
    for pair in later.iter().chain(&shared("spans")) {
        let arrive = pair[0].as_str().expect("a span");
        assert_eq!(json!(arrivals::arrival_name(arrive)), pair[1]);
    }
}

/// The Sailing tab on Stickney, which a ship with little fuel can reach at six times. `can_depart` is the server's
/// word for the arrival that was asked for.
fn coasting_ship(can_depart: bool) -> RecordedServer {
    let mut server = RecordedServer::new();
    without_a_plan(&mut server);
    let mut soonest = sample("port_passage_coast.json");
    soonest["passage"]["asked"] = Value::Null;
    soonest["params"] = json!({ "to": "stickney" });
    soonest["destinations"]
        .as_array_mut()
        .expect("the ports")
        .retain(|port| port["is_site"] == false);
    let mut coasts = soonest.clone();
    coasts["params"]["arrive"] = json!("+8h");
    coasts["passage"]["can_depart"] = json!(can_depart);
    server.frames.insert(PASSAGE_FEED.to_owned(), soonest);
    server.named.insert("arrive", coasts);
    let _ = sailing_tab(&mut server);
    server.press(b"j");
    answered(&mut server);
    server
}

fn answered(server: &mut RecordedServer) -> String {
    let _ = server.screen();
    server.pass(ANSWERED);
    server.screen()
}

#[test]
fn the_sailing_tab_steps_through_the_arrivals_and_leaves_for_the_one_that_is_chosen() {
    let mut server = coasting_ship(true);
    let screen = server.screen();
    assert!(screen.contains("> Stickney Yards"), "{screen}");
    assert!(
        screen.contains("Arrival: Soonest: 36 t, 4 d, there "),
        "{screen}"
    );
    assert!(screen.contains(" UTC"), "{screen}");
    server.press(b"a");
    let screen = answered(&mut server);
    assert!(
        screen.contains("Arrival: 4 h: 21 t, 4 d, there "),
        "{screen}"
    );
    server.press(b"aa");
    let screen = answered(&mut server);
    assert!(
        screen.contains("Arrival: 8 h: 9 t, 8 d, there "),
        "{screen}"
    );
    let saves = "Two hours more saves 2 t of fuel.";
    assert!(unbroken(&screen).contains(saves), "{screen}");
    let wants = json!({ "to": "stickney", "arrive": "+8h" });
    assert!(asked(&server).contains(&wants), "{:?}", asked(&server));
    server.press(b"u");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    let screen = server.screen();
    assert!(
        screen.contains("+ship/undock stickney arrive=+8h"),
        "{screen}"
    );
    server.press(b"u");
    assert_eq!(server.commands, ["+ship/undock stickney arrive=+8h"]);
    // The next one is the soonest again.
    let screen = answered(&mut server);
    assert!(screen.contains("Arrival: Soonest: "), "{screen}");
}

#[test]
fn a_filed_or_plotted_departure_has_the_arrival_and_the_next_one_is_the_soonest() {
    let mut server = coasting_ship(false);
    server.press(b"a");
    let _ = answered(&mut server);
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+ship/order depart stickney arrive=+4h"]);
    server.commands.clear();
    server.press(b"r\r");
    assert_eq!(server.commands, ["+ship/plan stickney"]);
    server.commands.clear();
    server.press(b"a\r");
    assert_eq!(server.commands, ["+ship/plan stickney arrive=+4h"]);
    // Another port takes the soonest too, and so does the way back to this one.
    server.commands.clear();
    server.press(b"kj\r");
    assert_eq!(server.commands, ["+ship/plan stickney"]);
}

/// An arrival that she cannot keep holds her at the berth, though the soonest would not.
#[test]
fn she_leaves_only_when_the_server_lets_her_for_the_arrival_that_is_chosen() {
    let mut server = coasting_ship(false);
    let soonest = server.frames.get_mut(PASSAGE_FEED).expect("a frame");
    soonest["passage"]["can_depart"] = json!(true);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    let screen = answered(&mut server);
    assert!(screen.contains("[READY TO LEAVE]"), "{screen}");
    server.press(b"a");
    let screen = answered(&mut server);
    assert!(screen.contains("[FUEL SHORT]"), "{screen}");
    server.press(b"u");
    server.press(b"u");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
}

/// Behind another departure, a filed one leaves with a load that nobody knows. One that is only plotted leaves now.
#[test]
fn an_arrival_behind_another_departure_has_no_figures() {
    let plan = RecordedServer::new().frames["port.fleet"].clone();
    let mut server = coasting_ship(true);
    server.press(b"a");
    server.frames.insert("port.fleet".to_owned(), plan);
    server.change(&["port.fleet/hulls"]);
    server.pass(ANSWERED);
    let screen = answered(&mut server);
    assert!(screen.contains("Arrival: 4 h  (a: next"), "{screen}");
    assert!(!screen.contains("more saves"), "{screen}");
    server.press(b"r");
    let screen = server.screen();
    assert!(screen.contains("Arrival: 4 h: 21 t"), "{screen}");
}

/// The leg from the port before has its own times, whatever the way from this berth has.
#[test]
fn a_leg_behind_another_departure_has_its_choices_though_the_way_from_here_has_one_time() {
    let mut server = RecordedServer::new();
    let screen = sailing_tab(&mut server);
    assert!(screen.contains("> Ceres Freeport"), "{screen}");
    assert!(screen.contains("Arrival: Soonest  (a: next"), "{screen}");
    let refused = json!({ "to": "ceres", "arrive": "+6h" });
    let mut hop = sample("port_passage.json");
    hop["passage"] = Value::Null;
    hop["refused_text"] = json!("The hop to Ceres has one time.");
    server.named.insert("arrive", hop);
    server.press(b"aa");
    let screen = answered(&mut server);
    assert!(asked(&server).contains(&refused), "{:?}", asked(&server));
    assert!(screen.contains("Arrival: 6 h  (a: next"), "{screen}");
    // The refusal is of the way from here.
    assert!(!screen.contains("has one time"), "{screen}");
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+ship/order depart ceres arrive=+6h"]);
}

#[test]
fn arrivals_that_were_not_read_are_not_said_to_be_one() {
    let mut server = coasting_ship(true);
    let mut none = server.frames[PASSAGE_FEED].clone();
    none["passage"] = Value::Null;
    none["refused_text"] = json!("No way leads there today.");
    server.frames.insert(PASSAGE_FEED.to_owned(), none);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    let _ = answered(&mut server);
    server.press(b"a");
    let screen = unbroken(&server.screen());
    assert!(screen.contains("are not known."), "{screen}");
    assert!(screen.contains("No way leads there today."), "{screen}");
    assert!(!screen.contains("There is one arrival"), "{screen}");
}

/// Each minute at the berth leaves her less time for the way, and then the hour is one of tomorrow.
#[test]
fn the_figures_for_an_hour_of_the_clock_are_read_again_and_no_press_takes_old_ones() {
    for key in [b"u", b"\r"] {
        let mut server = coasting_ship(true);
        server.press(b"h07:10\r");
        let _ = answered(&mut server);
        let hour = json!({ "to": "stickney", "arrive": "07:10" });
        let count =
            |server: &RecordedServer| asked(server).iter().filter(|ask| **ask == hour).count();
        assert_eq!(count(&server), 1);
        server.press(key);
        assert!(server.screen().contains("again to run"));
        // The server does not answer when it is asked again.
        server.silent = true;
        server.pass(Duration::from_secs(61));
        let _ = server.screen();
        assert_eq!(count(&server), 2);
        server.press(key);
        server.press(key);
        assert!(server.commands.is_empty(), "{:?}", server.commands);
        let screen = unbroken(&server.screen());
        assert!(
            screen.contains("The figures for that hour are old."),
            "{screen}"
        );
        // Then it does.
        server.silent = false;
        let later = server.named.get_mut("arrive").expect("a frame");
        later["now_utc"] = json!(later["now_utc"].as_i64().expect("a second") + 80);
        server.press(b"u");
        server.pass(Duration::from_secs(15));
        let _ = answered(&mut server);
        server.press(key);
        assert!(server.commands.is_empty(), "{:?}", server.commands);
        server.press(key);
        assert_eq!(server.commands.len(), 1, "{:?}", server.commands);
    }
}

#[test]
fn an_hour_is_written_in_utc_and_any_other_text_is_refused() {
    let mut server = coasting_ship(true);
    server.press(b"r");
    server.press(b"h7:xq1");
    let screen = server.screen();
    assert!(screen.contains("There at (HH:MM, UTC): 7:1_"), "{screen}");
    server.press(b"\x7f\r");
    let screen = server.screen();
    assert!(
        screen.contains("Write the hour as HH:MM, in UTC"),
        "{screen}"
    );
    server.press(b"10\r");
    let screen = answered(&mut server);
    assert!(screen.contains("Arrival: There at 07:10 UTC"), "{screen}");
    let wants = json!({ "to": "stickney", "arrive": "07:10" });
    assert!(asked(&server).contains(&wants), "{:?}", asked(&server));
    server.press(b"\r");
    assert_eq!(server.commands, ["+ship/plan stickney arrive=07:10"]);
    // The one after a written hour is the soonest.
    server.press(b"a");
    let screen = answered(&mut server);
    assert!(screen.contains("Arrival: Soonest: "), "{screen}");
}

#[test]
fn a_passage_with_one_time_has_nothing_to_choose() {
    let mut server = RecordedServer::new();
    without_a_plan(&mut server);
    let screen = sailing_tab(&mut server);
    assert!(!screen.contains("Arrival:"), "{screen}");
    server.press(b"ah");
    let screen = server.screen();
    assert!(
        screen.contains("There is one arrival at Ceres Freeport"),
        "{screen}"
    );
    server.press(b"r\r");
    assert_eq!(server.commands, ["+ship/plan ceres"]);
}

/// Nobody knows the load that she will have then.
#[test]
fn a_later_leg_has_the_same_choices_without_figures() {
    let mut server = RecordedServer::new();
    let _ = sailing_tab(&mut server);
    for _ in 0..20 {
        server.press(b"j");
        if server.screen().contains("> Stickney Yards") {
            break;
        }
    }
    server.press(b"aa");
    let screen = server.screen();
    assert!(screen.contains("Arrival: 6 h  (a: next"), "{screen}");
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+ship/order depart stickney arrive=+6h"]);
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
        "key": quests::GUIDED_TOUR_KEYS[4],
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
        ..Default::default()
    };
    let port = Some("ceres");
    let rail = quests::render_quest_tracker_lines_full(&snap, None, None, Some(&hold), port);
    let rail: Vec<_> = rail.iter().map(ToString::to_string).collect();
    let rail = rail.join("\n");
    assert!(
        rail.contains("[FUEL SHORT] Fuel 42/60 t (18 t short)"),
        "{rail}"
    );
    let need = QuestsSnapshot::origin_port_restock_need(&snap.active[0], &hold, "ceres");
    let need = need.expect("she is short of fuel");
    assert_eq!(
        (need.commodity_slug.as_str(), need.target_quantity),
        ("propellant", 60)
    );
}

fn asked(server: &RecordedServer) -> Vec<Value> {
    let asked = server.asked.iter().filter(|ask| ask.feed == PASSAGE_FEED);
    asked.map(|ask| ask.params.clone()).collect()
}

#[test]
fn the_sailing_tab_shows_the_verdict_and_the_reason_and_lets_her_leave_only_when_the_server_does() {
    let mut server = loaded_ship();
    // An older server says nothing of what a port is.
    let ports = server.frames.get_mut(PASSAGE_FEED).expect("a frame");
    for port in ports["destinations"].as_array_mut().expect("the ports") {
        port["about"] = Value::Null;
    }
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
    // The ports are those that the server clears her for. Her plan has a departure, so a later one can go anywhere.
    assert!(screen.contains("Isidis Concession   port"), "{screen}");
    assert!(
        screen.contains("Ligeia Terminal     a later leg"),
        "{screen}"
    );
    assert_eq!(asked(&server), [json!({}), json!({ "to": "ceres" })]);
    server.press(b"uu");
    assert!(server.commands.is_empty(), "{:?}", server.commands);

    let passage = sample("port_passage.json");
    let fuel = |key: &str| passage["passage"][key].to_string();
    let takes = format!("{} of {} t of fuel", fuel("burn_t"), fuel("tank_t"));
    let ready = format!(
        "[READY TO LEAVE] Fuel {}/{} t",
        fuel("tank_t"),
        fuel("tank_needed_t")
    );
    server.frames.insert(PASSAGE_FEED.to_owned(), passage);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    assert!(server.screen().contains(&ready), "{ready}");
    server.press(b"u");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    let screen = server.screen();
    for words in [
        "Ceres Freeport: 4.1 IC days, ~4h 04m real, there about",
        takes.as_str(),
        "146 d of provisions.",
        "Press u again to run +ship/undock ceres",
        "cancels).",
    ] {
        assert!(screen.contains(words), "{words}: {screen}");
    }
    server.press(b"u");
    assert_eq!(server.commands, ["+ship/undock ceres"]);
}

/// The text of a place, as each frame has it.
fn place(venue: &str) -> Value {
    let places = include_str!("../../../../../web/src/lib/fixtures/places.json");
    let places: Value = serde_json::from_str(places).expect("the places");
    places[venue].clone()
}

/// The text of the screen without the lines and the edges that break it.
fn unbroken(screen: &str) -> String {
    let words = screen.split(|c: char| c.is_whitespace() || c == '║');
    words
        .filter(|word| !word.is_empty())
        .collect::<Vec<_>>()
        .join(" ")
}

#[test]
fn the_sailing_tab_says_what_each_port_is_and_why_one_goes_to_the_one_that_it_is_on() {
    let mut server = RecordedServer::new();
    without_a_plan(&mut server);
    let ports = &mut server.frames.get_mut(PASSAGE_FEED).expect("a frame")["destinations"];
    // The longest text there is, a port without one, and a site.
    ports[0]["about"] = place("luna");
    ports[1]["about"] = Value::Null;
    let site = json!({ "venue": "ahuna", "port_name": "Ahuna Flank", "is_site": true, "via_options": [], "about": place("ahuna") });
    ports.as_array_mut().expect("the ports").push(site);
    let screen = sailing_tab(&mut server);
    for row in [
        "> Ceres Freeport      Orbital port over the Moon",
        "  Isidis Concession   port",
        "  Ahuna Flank         Mining ground, ice volcano",
    ] {
        assert!(screen.contains(row), "{row:?} is not on\n{screen}");
    }
    let said = |screen: &str, venue: &str| {
        let text = place(venue);
        let [about, why] = ["about", "why"].map(|key| text[key].as_str().expect(key).to_owned());
        unbroken(screen).contains(&format!("{about} {why}"))
    };
    assert!(said(&screen, "luna"), "{screen}");
    assert!(!said(&screen, "ahuna"), "{screen}");
    let at = |text: &str| screen.find(text).expect(text);
    assert!(
        at("The Concord's port") < at("[READY TO LEAVE]"),
        "{screen}"
    );
    // Short of room, the reason goes first, and no sentence is cut.
    let rows = |rows| server.app.port_walk.place_lines(100, rows).0.len();
    assert_eq!(
        [rows(9), rows(5), rows(4), rows(3), rows(2)],
        [5, 5, 3, 3, 0]
    );

    server.press(b"j");
    let screen = server.screen();
    assert!(screen.contains("> Isidis Concession   port"), "{screen}");
    assert!(!said(&screen, "luna"), "{screen}");
    server.press(b"j");
    let screen = server.screen();
    assert!(said(&screen, "ahuna"), "{screen}");
}

#[test]
fn a_departure_is_filed_on_the_second_enter_and_any_other_key_drops_the_first() {
    let mut server = RecordedServer::new();
    without_a_plan(&mut server);
    let _ = sailing_tab(&mut server);
    server.press(b"\r");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    let screen = server.screen();
    for words in ["there about", "Press Enter again to run"] {
        assert!(screen.contains(words), "{words}: {screen}");
    }
    server.press(b"j\r");
    server.press(b"k\r");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    server.press(b"\r");
    assert_eq!(server.commands, ["+ship/order depart ceres"]);
    // To plot a course is no departure.
    server.commands.clear();
    server.press(b"r\r");
    assert_eq!(server.commands, ["+ship/plan ceres"]);
}

/// Not every terminal tells a held key from one that is pressed again.
#[test]
fn a_key_that_is_held_down_neither_files_a_departure_nor_takes_her_out() {
    for (key, command) in [
        (b"\r", "+ship/order depart ceres"),
        (b"u", "+ship/undock ceres"),
    ] {
        let mut server = RecordedServer::new();
        without_a_plan(&mut server);
        let _ = sailing_tab(&mut server);
        for _ in 0..40 {
            server.hold(key);
        }
        assert!(server.commands.is_empty(), "{:?}", server.commands);
        // Let go, it is the second press.
        server.press(key);
        assert_eq!(server.commands, [command]);
    }
}

#[test]
fn every_other_key_drops_the_first_press_as_the_drawer_says() {
    // To plot a course, and to resume a plan that has nothing to resume.
    for other in ["\r", "P"] {
        for first in ["u", "x", "w"] {
            let mut server = RecordedServer::new();
            let _ = sailing_tab(&mut server);
            server.press(b"r");
            for key in [first, other, first] {
                server.press(key.as_bytes());
            }
            let sent = server.commands.iter();
            let sent: Vec<_> = sent
                .filter(|line| !line.starts_with("+ship/plan"))
                .collect();
            assert!(sent.is_empty(), "{first} {other}: {sent:?}");
            server.press(first.as_bytes());
            assert!(!server.commands.is_empty(), "{first} {other}");
        }
    }
}

#[test]
fn a_top_up_without_room_on_the_plan_drops_the_first_press_too() {
    for (first, command) in [
        ("u", "+ship/undock ceres"),
        ("\r", "+ship/order depart ceres"),
    ] {
        let mut server = RecordedServer::new();
        let fleet = server.frames.get_mut("port.fleet").expect("a frame");
        for row in fleet["hulls"]["rows"].as_array_mut().expect("the ships") {
            // Room for a departure, and a top-up is two steps.
            row["orders_plan"] = json!({
                "state": "running", "steps": { "rows": [] }, "max_step_count": 1, "unfinished_step_count": 0,
            });
        }
        let _ = sailing_tab(&mut server);
        for key in [first, "w", first] {
            server.press(key.as_bytes());
        }
        assert!(server.commands.is_empty(), "{:?}", server.commands);
        server.press(first.as_bytes());
        assert_eq!(server.commands, [command]);
    }
}

#[test]
fn an_undock_with_no_port_to_clear_for_drops_the_first_press_too() {
    let mut server = RecordedServer::new();
    let passage = server.frames.get_mut(PASSAGE_FEED).expect("a frame");
    passage["destinations"] = json!([]);
    let _ = sailing_tab(&mut server);
    server.press(b"r");
    server.press(b"xux");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    server.press(b"x");
    assert_eq!(server.commands, ["+ship/order clear"]);
}

#[test]
fn a_departure_behind_another_order_has_no_time_of_arrival() {
    let buy = json!({ "state": "pending", "id": 1, "summary": "buy", "what": { "kind": "buy" } });
    for (state, steps, words, at_once) in [
        ("running", json!([]), "there about", true),
        ("paused", json!([]), "At her load now: Ceres", false),
        ("running", json!([buy]), "At her load now: Ceres", false),
    ] {
        let mut server = RecordedServer::new();
        let fleet = server.frames.get_mut("port.fleet").expect("a frame");
        for row in fleet["hulls"]["rows"].as_array_mut().expect("the ships") {
            row["orders_plan"] = json!({
                "state": state, "steps": { "rows": steps }, "max_step_count": 16, "unfinished_step_count": 0,
            });
        }
        let _ = sailing_tab(&mut server);
        server.press(b"\r");
        let screen = server.screen();
        assert!(screen.contains(words), "{state} {words}: {screen}");
        assert_eq!(screen.contains("there about"), at_once, "{screen}");
    }
}

#[test]
fn a_plan_that_was_not_read_again_gives_no_figures() {
    let mut server = RecordedServer::new();
    without_a_plan(&mut server);
    let _ = sailing_tab(&mut server);
    // A departure was filed since, and nobody has read it.
    server.silent = true;
    server.change(&["port.fleet/hulls"]);
    let _ = server.screen();
    server.press(b"\r");
    let screen = server.screen();
    assert!(screen.contains("Press Enter again to run"), "{screen}");
    assert!(!screen.contains("there about"), "{screen}");
}

#[test]
fn it_asks_again_when_the_ship_or_the_money_has_changed_and_waits_when_it_asks_too_often() {
    let mut server = loaded_ship();
    let show = Passages::shows(&["ceres".to_owned()], None, false);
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
        Passages::read(&server.app.port_feeds, &["ceres".to_owned()], None)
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

/// The server with one passage on the screen, and the frame with which it says to wait for `secs`.
fn one_passage(secs: i64) -> (RecordedServer, Value) {
    let mut server = loaded_ship();
    let show = Passages::shows(&["ceres".to_owned()], None, false);
    server.app.port_feeds.show("test", show);
    let mut wait = server.frames[PASSAGE_FEED].clone();
    wait["passage"] = Value::Null;
    wait["refused_text"] = json!("You ask too often.");
    wait["ask_again_utc"] = json!(wait["now_utc"].as_i64().expect("a time") + secs);
    (server, wait)
}

/// What is held of it: its tag, whether it is old, and its trouble.
fn held(server: &RecordedServer) -> (String, bool, Option<Trouble>) {
    let view = server
        .app
        .port_feeds
        .view(PASSAGE_FEED, PASSAGE[0], &params("ceres", ""));
    let SectionView::Data(section) = view else {
        panic!("{view:?}");
    };
    (
        Passage::read(view).tag,
        section.old,
        section.trouble.clone(),
    )
}

fn answers_with(server: &mut RecordedServer, frame: &Value, latency: Duration) {
    server.frames.insert(PASSAGE_FEED.to_owned(), frame.clone());
    server.latency = latency;
}

// The three clients have this story and the next two.
#[test]
fn an_older_answer_is_shown_after_a_newer_request_was_told_to_wait_and_is_old() {
    let (mut server, wait) = one_passage(5);
    let passage = server.frames[PASSAGE_FEED].clone();
    let (soon, late) = (server.latency, 4 * GATHER);
    server.latency = late;
    server.pass(ASKED);
    answers_with(&mut server, &wait, soon);
    server.change(&["port.trade/ship"]);
    server.pass(ANSWERED);
    assert_eq!(held(&server), ("[NO PASSAGE]".to_owned(), false, None));
    server.pass(late);
    let fuel_short = "[FUEL SHORT]".to_owned();
    assert_eq!(held(&server), (fuel_short.clone(), true, None));
    // It has the number of the newer request still, so a hint for something else asks nothing.
    server.change(&["port.finance/credit"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&server).len(), 2);
    answers_with(&mut server, &passage, soon);
    server.pass(Duration::from_secs(5));
    assert_eq!(asked(&server).len(), 3);
    assert_eq!(held(&server), (fuel_short, false, None));
}

#[test]
fn a_word_to_wait_is_no_trouble_and_nothing_at_all_after_a_newer_request() {
    let (mut server, wait) = one_passage(600);
    let passage = server.frames[PASSAGE_FEED].clone();
    let (soon, late) = (server.latency, 4 * GATHER);
    let ask = |server: &mut RecordedServer| server.app.port_feeds.refresh(PASSAGE_FEED, PASSAGE);
    let is = |old: bool, trouble: Option<&str>| {
        let trouble = trouble.map(|line| Trouble::Refused(line.to_owned()));
        ("[FUEL SHORT]".to_owned(), old, trouble)
    };
    server.pass(ANSWERED);
    server.refusal = Some("Not now.");
    ask(&mut server);
    server.pass(ANSWERED);
    assert_eq!(held(&server), is(true, Some("Not now.")));
    server.refusal = None;
    answers_with(&mut server, &wait, soon);
    ask(&mut server);
    server.pass(ANSWERED);
    assert_eq!(held(&server), is(true, None));
    let mut wait = wait;
    wait["ask_again_utc"] = json!(wait["now_utc"].as_i64().expect("a time") + 1);
    for refusal in [Some("Not now."), None] {
        server.refusal = None;
        answers_with(&mut server, &wait, late);
        ask(&mut server);
        server.pass(ASKED);
        answers_with(&mut server, &passage, soon);
        server.refusal = refusal;
        ask(&mut server);
        for time in [ANSWERED, late] {
            server.pass(time);
            assert_eq!(held(&server), is(refusal.is_some(), refusal));
        }
    }
    server.pass(Duration::from_mins(1));
    assert_eq!(asked(&server).len(), 7);
}

#[test]
fn a_passage_from_before_the_first_hint_is_compared_by_the_start_that_it_tells() {
    let (mut server, _) = one_passage(1);
    server.pass(ANSWERED);
    // The numbers agree.
    server.started_utc += 60;
    for old in [true, false] {
        server.change(&[]);
        assert_eq!(held(&server).1, old);
        server.pass(ANSWERED);
        assert_eq!(asked(&server).len(), 2);
    }
}

fn sailing_tab(server: &mut RecordedServer) -> String {
    server.press(SAILING);
    server.pass(ANSWERED);
    let _ = server.screen();
    server.pass(ANSWERED);
    server.screen()
}

/// No ship has a sailing plan.
fn without_a_plan(server: &mut RecordedServer) {
    let fleet = server.frames.get_mut("port.fleet").expect("a frame");
    for row in fleet["hulls"]["rows"].as_array_mut().expect("the ships") {
        row["orders_plan"] = Value::Null;
    }
}

fn enter_room(server: &mut RecordedServer, id: &str) {
    let room = json!({ "id": id, "name": "Airlock", "desc": [], "exits": [], "contents": [], "ambient": {} });
    let room = serde_json::from_value(room).expect("a room");
    server.deliver(&mush_proto::OutputEvent::Room(room));
}

#[test]
fn a_captain_who_was_refused_ashore_comes_aboard_and_leaves() {
    let mut server = RecordedServer::new();
    let aboard = server.frames[PASSAGE_FEED].clone();
    let mut ashore = aboard.clone();
    ashore["passage"]["can_depart"] = json!(false);
    ashore["passage"]["depart_blocked_text"] = json!("You undock from aboard the Passenger Moth.");
    server.frames.insert(PASSAGE_FEED.to_owned(), ashore);
    let screen = sailing_tab(&mut server);
    enter_room(&mut server, "#40");
    assert!(screen.contains("You undock from aboard"), "{screen}");

    // Nothing in `panel.changed` tells that she came aboard.
    server.frames.insert(PASSAGE_FEED.to_owned(), aboard);
    enter_room(&mut server, "#41");
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(screen.contains("[READY TO LEAVE]"), "{screen}");
    server.press(b"u");
    server.press(b"u");
    assert_eq!(server.commands, ["+ship/undock ceres"]);
}

#[test]
fn a_refused_press_asks_the_server_once_more() {
    let mut server = loaded_ship();
    let _ = sailing_tab(&mut server);
    server
        .frames
        .insert(PASSAGE_FEED.to_owned(), sample("port_passage.json"));
    server.press(b"u");
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(screen.contains("[READY TO LEAVE]"), "{screen}");
    server.press(b"u");
    server.press(b"u");
    assert_eq!(server.commands, ["+ship/undock ceres"]);
}

#[test]
fn a_later_leg_can_be_filed_back_to_the_port_where_she_lies() {
    let mut server = RecordedServer::new();
    let plan = server.frames["port.fleet"].clone();
    without_a_plan(&mut server);
    let screen = sailing_tab(&mut server);
    assert!(!screen.contains("a later leg"), "{screen}");
    server.frames.insert("port.fleet".to_owned(), plan);
    server.change(&["port.fleet/hulls"]);
    server.pass(ANSWERED);
    let _ = server.screen();
    // She lies at Stickney, and her plan leaves for Ceres.
    for _ in 0..20 {
        server.press(b"j");
        if server.screen().contains("> Stickney Yards") {
            break;
        }
    }
    let screen = server.screen();
    assert!(screen.contains("Stickney Yards: a later leg."), "{screen}");
    server.press(b"uu");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    server.press(b"\r");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    let screen = server.screen();
    assert!(screen.contains("Press Enter again to run"), "{screen}");
    // The figures of this berth would be those of another leg.
    assert!(!screen.contains("there about"), "{screen}");
    // She cannot clear for it now, and the key drops the first press all the same.
    server.press(b"u\r");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    server.press(b"\r");
    assert_eq!(server.commands, ["+ship/order depart stickney"]);
}

#[test]
fn a_departure_behind_another_one_shows_no_figures_of_this_berth() {
    let mut server = RecordedServer::new();
    let screen = sailing_tab(&mut server);
    assert!(screen.contains("> Ceres Freeport"), "{screen}");
    server.press(b"\r");
    let screen = server.screen();
    assert!(screen.contains("Press Enter again to run"), "{screen}");
    assert!(!screen.contains("there about"), "{screen}");
}

#[test]
fn enter_says_so_when_there_is_no_port() {
    let mut server = RecordedServer::new();
    without_a_plan(&mut server);
    server.frames.get_mut(PASSAGE_FEED).expect("a frame")["destinations"] = json!([]);
    let _ = sailing_tab(&mut server);
    server.press(b"\r");
    assert!(server.commands.is_empty(), "{:?}", server.commands);
    let screen = server.screen();
    let said = screen.contains("[Sailing] She can clear for no port from here.");
    assert!(said, "{screen}");
}

/// With a quest to Ceres, which is the tracked one, and another to Isidis.
fn two_quests() -> RecordedServer {
    let mut server = RecordedServer::new();
    let quest = |key: &str, title: &str, port: &str| {
        json!({ "key": key, "title": title, "checkpoints": [{
            "id": "go", "title": format!("Dock there (+ship/plan {port})"), "checked": false, "live_ready": false,
        }] })
    };
    let active = [
        quest("one", "First", "ceres"),
        quest("two", "Second", "isidis"),
    ];
    let frame = json!({ "schema": 1, "available": [], "completed": [], "active": active });
    server.deliver(&mush_proto::OutputEvent::Panel {
        feed: quests::QUESTS_FEED.into(),
        kind: mush_proto::PanelFrameKind::Keyframe,
        data: frame,
    });
    let _ = sailing_tab(&mut server);
    server.press(b"\x1b");
    assert!(!asked(&server).contains(&json!({ "to": "isidis" })));
    server
}

#[test]
fn the_palette_asks_about_its_quests_and_shows_the_verdict_when_it_has_come() {
    let mut server = two_quests();
    server.press(b"\x0bsecond"); // Ctrl-K
    let _ = server.screen();
    server.pass(ANSWERED);
    let screen = server.screen();
    let mut rows = screen.lines().filter(|row| row.contains("Second"));
    assert!(rows.any(|row| row.contains("[READY TO LEAVE]")), "{screen}");
}

#[test]
fn the_quest_on_the_card_is_asked_about_though_another_one_is_tracked() {
    let mut server = two_quests();
    let to = |port: &str| json!({ "to": port });

    server.press(b"\x1b[23~"); // F11
    let _ = server.screen();
    server.press(b"\x1b[B");
    let _ = server.screen();
    server.pass(ANSWERED);
    let _ = server.screen();
    server.pass(ANSWERED);
    assert!(
        asked(&server).contains(&to("isidis")),
        "{:?}",
        asked(&server)
    );
    let screen = server.screen();
    assert!(!screen.contains("The server was asked"), "{screen}");
    // Nobody asks about this port, so nothing says that the server was asked.
    let not_asked = Passages::read(&server.app.port_feeds, &[], None).to("titan");
    assert_eq!(
        (not_asked.tag.as_str(), not_asked.reason.as_str()),
        ("[UNKNOWN]", "")
    );
}

#[test]
fn the_time_of_the_player_goes_by_the_rate_that_the_server_says() {
    let passage = |header: Value| {
        let mut frame =
            json!({ "passage": { "to": { "port_name": "Ceres" }, "total_ic_secs": 86_400 } });
        frame["ic_rate"] = header;
        let it = Passage::of(&frame);
        (it.leaving_words(0, false, true), it.time)
    };
    let (leaves, time) = passage(Value::Null);
    assert_eq!(time, "1.0 IC days, ~1h real");
    assert!(leaves.contains("there about 01:00 UTC today"), "{leaves}");
    let (leaves, time) = passage(json!(48));
    assert_eq!(time, "1.0 IC days, ~30m real");
    assert!(leaves.contains("there about 00:30 UTC today"), "{leaves}");
}
