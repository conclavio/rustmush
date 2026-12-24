//! The last matches on the Sim tab, against the recorded server (doc 53 unit CL.52).

#![cfg(test)]

use super::super::super::port_feeds::Trouble;
use super::super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

const UNSAID: &str = "The server did not say whether you can.";

fn section(file: &str) -> Value {
    sample(file)["simulator_history"].clone()
}

fn lines(last: &SimHistory) -> Vec<&str> {
    let rows = last.rows.iter().flatten();
    rows.map(|row| row.line.as_str()).collect()
}

fn gates(last: &SimHistory) -> Vec<Option<Gate>> {
    let rows = last.rows.iter().flatten();
    rows.map(|row| row.replay.clone()).collect()
}

fn shut(reason: &str) -> Option<Gate> {
    Some(Gate::Shut(reason.to_owned()))
}

/// The three clients have this test, with the same words.
#[test]
fn it_reads_the_servers_own_rows_and_offers_a_replay_by_its_gate_alone() {
    let last = sim_history(&section("port_trade_matches.json"));
    assert_eq!(last.title, "Last matches");
    assert_eq!(
        lines(&last),
        [
            "#41 · aborted (the server restarted) · 0 s · 0 v 0 · 1970-01-01 00:00 UTC",
            "#31 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
            "#21 · blue won (blue held the key spot) [hold] · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
            "#11 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
            "#1 · aborted · 1 s · 1 v 1 · 1970-01-01 00:00 UTC · you flew",
        ]
    );
    assert_eq!(
        gates(&last),
        [
            shut("The server restarted during match 41; there is no replay of it."),
            shut("The ground of match 31 is not the ground loaded on this server."),
            Some(Gate::Open),
            shut("Match 11 was recorded before replays existed; there is nothing to watch of it."),
            Some(Gate::Open),
        ]
    );
}

#[test]
fn a_run_in_a_ships_own_simulator_has_a_score_and_no_replay() {
    let last = sim_history(&section("port_trade_ship_runs.json"));
    assert_eq!(last.title, "Last runs");
    assert_eq!(
        lines(&last),
        [
            "Custom Skirmish — aborted · 12 s · not scored",
            "Drill: Belt Gunnery Qualification — win · 1 m 35 s · 6416 pts",
        ]
    );
    assert_eq!(gates(&last), [None, None]);
}

#[test]
fn what_the_server_left_out_is_unknown_and_a_lost_list_is_not_empty() {
    let last = sim_history(&json!({
        "matches": [{}, { "match_id": 7, "arena_ms": 3_723_000 }, { "can_replay": true }],
        "runs": null,
    }));
    let nothing = "#unknown · unknown [mode unknown] · unknown · unknown v unknown · unknown · you flew: unknown";
    let known = "#7 · unknown [mode unknown] · 1 h 2 m 3 s · unknown v unknown · unknown · you flew: unknown";
    assert_eq!(lines(&last), [nothing, known, nothing]);
    assert_eq!(gates(&last), [shut(UNSAID), shut(UNSAID), shut(UNSAID)]);
    let last = sim_history(&json!({ "matches": null, "runs": [{}] }));
    assert_eq!(lines(&last), ["unknown — unknown · unknown · unknown pts"]);

    let said = |section: Value| {
        let last = sim_history(&section);
        (last.rows.map(|rows| rows.len()), last.none)
    };
    let center = (Some(0), "The center has no finished match on record.");
    assert_eq!(said(json!({ "matches": [], "runs": null })), center);
    let bay = (Some(0), "No completed runs logged yet.");
    assert_eq!(said(json!({ "matches": null, "runs": [] })), bay);
    assert_eq!(said(json!({})), (None, UNKNOWN_LIST));
}

#[test]
fn a_date_is_the_servers_own() {
    for (utc, text) in [
        (0, "1970-01-01 00:00 UTC"),
        (951_782_399, "2000-02-28 23:59 UTC"),
        (951_782_400, "2000-02-29 00:00 UTC"),
        (1_790_258_520, "2026-09-24 14:02 UTC"),
        (1_798_761_599, "2026-12-31 23:59 UTC"),
    ] {
        assert_eq!(utc_minute(utc), text);
    }
}

// ---- the list in the drawer ----

/// The drawer on its Sim tab, with every answer there.
fn sim_tab() -> RecordedServer {
    let mut server = RecordedServer::new();
    server.press(b"\x14\t\t\t\t");
    server.pass(ANSWERED);
    server.asked.clear();
    server
}

/// The sections of every request since the last call.
fn asked(server: &mut RecordedServer) -> Vec<Value> {
    let requests = server.asked.drain(..);
    requests
        .map(|request| request.params["sections"].clone())
        .collect()
}

#[test]
fn the_list_asks_when_it_opens_and_on_its_key_and_sends_no_command() {
    let mut server = sim_tab();
    server.press(b"H");
    assert!(server.screen().contains("(loading...)"));
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!(["simulator_history"])]);
    let screen = server.screen();
    assert!(screen.contains("> #41 · aborted (the server"), "{screen}");

    // A line of the game is no reader's business any more.
    server.deliver(&mush_proto::OutputEvent::Sys(mush_proto::RichText::plain(
        "  #99  red won (blue eliminated)  4 m 32 s  2 v 2  2026-09-24 14:02 UTC",
    )));
    server.pass(ANSWERED);
    assert!(asked(&mut server).is_empty());
    server.press(b"r");
    server.pass(ANSWERED);
    assert_eq!(
        asked(&mut server),
        [json!(["simulator", "simulator_history"])]
    );
    // Back, and nobody shows it any more.
    server.press(b"H");
    let screen = server.screen();
    assert!(!screen.contains("Last matches"), "{screen}");
    server.pass(ANSWERED);
    server.press(b"H");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [json!(["simulator_history"])]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn enter_replays_the_match_under_the_cursor_and_a_shut_one_says_why() {
    let mut server = sim_tab();
    server.press(b"e");
    server.pass(ANSWERED);
    let screen = server.screen();
    let why = "Watch the replay: The server restarted during match 41; there is no replay of it.";
    assert!(screen.contains(why), "{screen}");
    server.press(b"\re");
    assert_eq!(server.commands, [""; 0]);
    server.press(b"jj");
    let screen = server.screen();
    assert!(screen.contains("Enter: Watch the replay"), "{screen}");
    server.press(b"\r");
    assert_eq!(server.commands, ["SIM REPLAY 21"]);
    assert!(!server.app.port_walk.drawer_open());
}

/// Under the station walk the drawer has three fifths of the 120-column floor, which is less than a row.
#[test]
fn the_docked_drawer_shows_the_key_and_the_chosen_row_and_its_reason_whole() {
    use ratatui::{Terminal, backend::TestBackend};
    /// The drawer's own rows, without its frame, as one text.
    fn docked(server: &mut RecordedServer) -> String {
        server.screen();
        let mut term = Terminal::new(TestBackend::new(120, 9)).unwrap();
        let walk = &server.app.port_walk;
        term.draw(|f| walk.draw_bottom_panel(f, f.area(), true, &|_| {}))
            .unwrap();
        let cells: Vec<_> = term.backend().buffer().content().to_vec();
        let rows = cells.chunks(120).map(|row| {
            let row: String = row[..71]
                .iter()
                .map(ratatui::buffer::Cell::symbol)
                .collect();
            row.trim_matches(['║', ' ']).to_owned()
        });
        rows.collect::<Vec<_>>().join(" ")
    }
    let mut server = sim_tab();
    let trade = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
    let rows = trade["simulator_history"]["matches"].as_array_mut();
    let rows = rows.unwrap();
    // The last row, so that a line too many would cut the end off it.
    rows.swap(2, 4);
    let row = rows.last_mut().unwrap();
    row["ended_utc"] = json!(1_790_258_520);
    let long = "The ground of match 21 is not the ground loaded on this server.";
    row["can_replay"] = json!(false);
    row["replay_blocked_text"] = json!(long);
    let screen = docked(&mut server);
    let hint = " H: the last matches and their replays ";
    assert!(screen.contains(hint), "{screen}");

    server.press(b"H");
    server.pass(ANSWERED);
    server.screen();
    server.press(b"jjjj");
    let screen = docked(&mut server);
    assert!(!screen.contains(hint), "{screen}");
    let row = "> #21 · blue won (blue held the key spot) [hold] · 1 s · 1 v 1 · 2026-09-24 14:02 UTC · you flew";
    assert!(screen.contains(row), "{screen}");
    let why = format!("Watch the replay: {long}");
    assert!(screen.contains(&why), "{screen}");
    // The rows beside it have what is left.
    assert!(screen.contains("#1 · aborted"), "{screen}");
}

/// A drawer of a few rows: the notes above the list give way to it, and not it to them.
#[test]
fn a_short_drawer_keeps_the_chosen_row() {
    /// The list without its heading, and without what the drawer cuts off.
    fn drawn(matches: Option<Value>, trouble: Option<Trouble>, height: usize) -> Vec<String> {
        let mut server = sim_tab();
        if let Some(matches) = matches {
            let trade = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
            trade["simulator_history"]["matches"] = matches;
        }
        server.press(b"H");
        server.pass(ANSWERED);
        server.screen();
        let list = &mut server.app.port_walk.matches;
        let SectionView::Data(section) = &mut list.view else {
            panic!("no answer: {:?}", list.view);
        };
        section.trouble = trouble;
        let lines = list.lines(0, 69, height).into_iter().take(height);
        lines.skip(1).map(|line| line.to_string()).collect()
    }
    let row = "> #41 · aborted (the server restarted) · 0 s · 0 v 0 · 1970-01-01";
    let why = "Watch the replay: The server restarted during match 41; there is no";
    let stale = "This may be out of date. No answer from the game. Press r to ask";
    let late = Some(Trouble::NoAnswer);
    assert_eq!(drawn(None, None, 2), [row]);
    assert_eq!(drawn(None, None, 3), [why, row]);
    assert_eq!(drawn(None, None, 4), [why, "replay of it.", row]);
    assert_eq!(drawn(None, late.clone(), 3), [stale, row]);
    assert_eq!(drawn(None, late.clone(), 4), [stale, why, row]);
    let none = "The center has no finished match on record.";
    assert_eq!(drawn(Some(json!([])), late, 3), [stale, none]);
}

/// The bay of a ship keeps no replay, so Enter does nothing there.
#[test]
fn a_ships_runs_offer_no_replay() {
    let mut server = sim_tab();
    let trade = server.frames.get_mut(PORT_TRADE_FEED).unwrap();
    trade["simulator_history"] = section("port_trade_ship_runs.json");
    server.press(b"H");
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(screen.contains("Last runs"), "{screen}");
    assert!(screen.contains("not scored"), "{screen}");
    assert!(!screen.contains("Watch the replay"), "{screen}");
    server.press(b"j\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_refusal_and_a_place_without_a_simulator_are_no_empty_list() {
    let mut server = sim_tab();
    server.refusal = Some("You're doing that too fast.");
    server.press(b"H");
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(
        screen.contains("doing that too fast. Press r to ask again."),
        "{screen}"
    );
    server.refusal = None;
    server.frames.get_mut(PORT_TRADE_FEED).unwrap()["simulator_history"] = Value::Null;
    server.press(b"r");
    server.pass(ANSWERED);
    let screen = server.screen();
    assert!(screen.contains("nothing here for you"), "{screen}");
}
