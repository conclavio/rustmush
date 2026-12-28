//! The legs of a passage against the server's own sample files (doc 53 unit CL.53). The web and Unity read
//! the same file of cases and words.

#![cfg(test)]

use std::sync::atomic::{AtomicI64, Ordering};

use serde_json::json;

use super::super::port_feeds::Params;
use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::super::sailing_plan::{FLEET_FEED, tests::frame};
use super::super::voyage_strip::countdown;
use super::*;

/// Ctrl-T opens the drawer on its Jobs tab, and two tabs on is Sailing.
const SAILING: &[u8] = b"\x14\t\t";

/// The client with this answer, and the Sailing tab open.
fn tab(frame: Value, clock: fn() -> i64) -> RecordedServer {
    let mut server = RecordedServer::new();
    server.app.set_clock(clock);
    server.frames.insert(FLEET_FEED.to_owned(), frame);
    server.press(SAILING);
    server.pass(ANSWERED);
    let _ = server.screen();
    server.commands.clear();
    server.asked.clear();
    server
}

fn view(server: &RecordedServer) -> &SectionView {
    let whole = Params::new();
    server.app.port_feeds.view(FLEET_FEED, "hulls", &whole)
}

#[test]
fn every_case_has_the_words_of_all_three_clients() {
    let path = concat!(
        env!("CARGO_MANIFEST_DIR"),
        "/../../web/src/lib/fixtures/voyage_legs_words.json"
    );
    let text = std::fs::read_to_string(path).expect("the cases");
    let file: Value = serde_json::from_str(&text).expect("the cases");
    let cases = file["cases"].as_array().expect("a list");
    assert!(cases.len() > 12);
    for case in cases {
        let name = &case["name"];
        let frame = frame(case);
        let read = frame["now_utc"].as_i64().expect("a clock");
        let server = tab(frame, || 0);
        let passed = case["passed"].as_i64().expect("a number");
        let said = lines(view(&server), read + passed);
        let said: Vec<String> = said
            .into_iter()
            .map(|(line, warns)| match line {
                line if line.starts_with("The passage of the ") => format!("== {line}"),
                line if warns => format!("! {line}"),
                line => line,
            })
            .collect();
        assert_eq!(json!(said), case["words"], "{name}");
        let asks = |after: i64| ran_out(view(&server), read + after);
        match case["again"].as_i64() {
            Some(again) => {
                assert_eq!(asks(again - 1), None, "{name}");
                assert_eq!(asks(again), Some(read + again), "{name}");
            }
            None => assert_eq!(asks(1_000_000_000), None, "{name}"),
        }
    }
}

#[test]
fn the_sailing_tab_shows_each_leg_and_why_a_ship_stopped_and_sends_no_command() {
    static NOW: AtomicI64 = AtomicI64::new(0);
    let clock = || NOW.load(Ordering::Relaxed);
    let sails = sample("port_fleet_under_way.json");
    NOW.store(
        sails["now_utc"].as_i64().expect("a clock"),
        Ordering::Relaxed,
    );
    let ship = &sails["hulls"]["rows"][0];
    let leg = &ship["voyage"]["legs"][0];
    let left = leg["due_ic"].as_u64().expect("a time") - sails["now_ic"].as_u64().expect("a clock");
    let mut server = tab(frame(&json!({ "sample": "port_fleet_under_way" })), clock);
    let screen = server.screen();
    for text in [
        format!(
            "The passage of the {} ({})",
            word(ship, "hull_name"),
            word(ship, "hull_id")
        ),
        format!(
            "Leg 1 to {}: arrives in {}",
            word(leg, "to_name"),
            countdown(left / 24)
        ),
    ] {
        assert!(screen.contains(&text), "{text}\n{screen}");
    }
    assert_eq!(server.commands, [""; 0]);

    let mut server = tab(frame(&json!({ "sample": "port_fleet_stopped" })), clock);
    let screen = server.screen();
    assert!(screen.contains(&stopped()), "{screen}");
    let mut server = tab(frame(&json!({ "sample": "port_fleet" })), clock);
    let screen = server.screen();
    assert!(!screen.contains("The passage of"), "{screen}");
}

/// Why the ship of the sample stopped, as every client says it.
fn stopped() -> String {
    let sample = sample("port_fleet_stopped.json");
    let why = word(&sample["hulls"]["rows"][0]["voyage"], "stopped_text");
    format!("Her passage stopped: {why}")
}

/// The rows of the drawer as it is under the station walk: three fifths of the 120-column floor.
fn docked(server: &mut RecordedServer, height: u16) -> Vec<String> {
    use ratatui::{Terminal, backend::TestBackend, buffer::Cell};
    server.screen();
    let mut term = Terminal::new(TestBackend::new(120, height)).expect("a terminal");
    let walk = &server.app.port_walk;
    term.draw(|f| walk.draw_bottom_panel(f, f.area(), true, &|_| {}))
        .expect("a picture");
    let cells = term.backend().buffer().content();
    let rows = cells.chunks(120).map(|row| {
        let row: String = row[..71].iter().map(Cell::symbol).collect();
        row.trim_matches(['║', ' ']).to_owned()
    });
    rows.collect()
}

#[test]
fn the_drawer_under_the_walk_wraps_the_reason_and_keeps_the_plan_and_the_chosen_port() {
    let fleet = || {
        let mut fleet = frame(&json!({ "sample": "port_fleet_stopped" }));
        let ship = fleet["hulls"]["rows"][0].clone();
        fleet["hulls"]["rows"] = json!(vec![ship; 4]);
        fleet
    };
    let mut server = tab(fleet(), || 0);
    let whole = docked(&mut server, 34).join(" ");
    assert_eq!(whole.matches(&stopped()).count(), 4, "{whole}");
    assert!(!whole.contains("no room here"), "{whole}");

    // At 34 rows the picture and the bar of keys leave it these eight.
    let mut chosen = Vec::new();
    let plan = "You have filed no sailing plan for the Salt Moth.";
    for keys in [&b""[..], b"\x1b[B", b"r"] {
        server.press(keys);
        let low = docked(&mut server, 8);
        let more = low
            .iter()
            .any(|row| row.contains("Lines about passages with no room here: "));
        assert!(more && low.iter().any(|row| row == plan), "{low:#?}");
        let port = low.iter().find(|row| row.starts_with("> "));
        chosen.push(port.unwrap_or_else(|| panic!("{low:#?}")).clone());
    }
    assert_ne!(chosen[0], chosen[1]);
}

#[test]
fn the_times_count_down_and_the_ships_are_asked_for_once_when_one_has_passed() {
    static NOW: AtomicI64 = AtomicI64::new(0);
    let sails = sample("port_fleet_under_way.json");
    let (utc, ic) = (sails["now_utc"].as_i64(), sails["now_ic"].as_i64());
    let (utc, ic) = (utc.expect("a clock"), ic.expect("a clock"));
    NOW.store(utc, Ordering::Relaxed);
    let due = json!({ "/hulls/rows/0/voyage/legs/0/due_ic": ic + 100 * 24 });
    let case = json!({ "sample": "port_fleet_under_way", "set": due });
    let mut server = tab(frame(&case), || NOW.load(Ordering::Relaxed));
    for (passed, words) in [
        (0, "arrives in 01:40"),
        (50, "arrives in 00:50"),
        (101, "due now"),
    ] {
        NOW.store(utc + passed, Ordering::Relaxed);
        let app = &mut server.app;
        let held = app.port_feeds.view(FLEET_FEED, "hulls", &Params::new());
        let (_, reads_anew) = app.port_walk.legs_tick(held, utc + passed);
        assert_eq!(reads_anew, passed > 0, "and then it is painted");
        let screen = server.screen();
        assert!(screen.contains(words), "{words}\n{screen}");
    }
    server.pass(ANSWERED);
    let of_ships = |server: &RecordedServer| {
        let asked = server.asked.iter().filter(|ask| ask.feed == FLEET_FEED);
        asked.count()
    };
    assert_eq!(of_ships(&server), 0, "{:?}", server.asked);
    for passed in [160, 161, 1_000] {
        NOW.store(utc + passed, Ordering::Relaxed);
        server.pass(ANSWERED);
        assert_eq!(of_ships(&server), 1);
    }
    assert!(server.screen().contains("due now"));
}

#[test]
fn a_leg_goes_by_the_rate_that_the_server_says() {
    let mut case = json!({ "sample": "port_fleet_under_way" });
    let header = frame(&case);
    let (utc, ic) = (header["now_utc"].as_i64(), header["now_ic"].as_i64());
    let (utc, ic) = (utc.expect("a clock"), ic.expect("a clock"));
    case["set"] = json!({ "/hulls/rows/0/voyage/legs/0/due_ic": ic + 100 * 48 });
    let mut fleet = frame(&case);
    fleet["ic_rate"] = json!(48);
    let server = tab(fleet, || 0);
    let lines = lines(view(&server), utc);
    let says = |(line, _): &LegLine| line.ends_with("arrives in 01:40");
    assert!(lines.iter().any(says), "{lines:?}");
}
