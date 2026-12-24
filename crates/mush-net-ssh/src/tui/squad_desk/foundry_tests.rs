//! The relay foundry and the relief cruiser of the Squad desk against the recorded server (doc 53 unit CL.59).

#![cfg(test)]

use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::unit_tests::{asked, desk, frame, go_to, hides, shows, without};
use super::*;

const ASKS: [&str; 2] = ["relay_foundry", "relay_fleet"];

/// The player stands at the foundry as its official, owns three pairs and commands the cruiser.
fn as_official(server: &mut RecordedServer) {
    let seen = sample("port_network_foundry.json");
    for section in ASKS {
        frame(server, NETWORK)[section] = seen[section].clone();
    }
}

/// The number of a half of the player's pairs in the sample, in the order of the list.
fn half(at: usize) -> String {
    let seen = sample("port_network_foundry.json");
    let pairs = seen["relay_foundry"]["pairs"]["rows"].as_array().unwrap();
    let mut halves = pairs
        .iter()
        .flat_map(|pair| pair["halves"].as_array().unwrap());
    halves.nth(at).unwrap()["id"].as_str().unwrap().to_owned()
}

/// The clock of the server when the sample was taken.
fn sample_now() -> i64 {
    static NOW: std::sync::OnceLock<i64> = std::sync::OnceLock::new();
    *NOW.get_or_init(|| sample("port_network.json")["now_utc"].as_i64().unwrap())
}

fn open(server: &mut RecordedServer) {
    let now = frame(server, NETWORK)["now_utc"].as_i64();
    assert_eq!(now, Some(sample_now()));
    desk(server, b"5");
    server.app.set_clock(sample_now);
}

fn list(server: &RecordedServer) -> String {
    super::unit_tests::list(server, SquadDeskTab::FoundryMuster)
}

#[test]
fn nobody_but_an_official_reads_the_counts_and_not_zero_either() {
    let mut server = RecordedServer::new();
    open(&mut server);
    go_to(&mut server, "Lunar entanglement foundry");
    let stands = "It stands at Visiting Berth Gallery, and Concord Orbital Access runs it.";
    shows(&mut server, &["in service", stands]);
    hides(
        &mut server,
        &["Blanks", "Pairs made", "starting blanks", "│Enter: "],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    let text = list(&server);
    for line in [
        "You have no relay pair.",
        "You see no installed relay half here.",
    ] {
        assert!(text.contains(line), "{text}");
    }
    assert!(!text.contains("Refit"), "{text}");

    as_official(&mut server);
    server.press(b"r");
    server.pass(ANSWERED);
    let blocked = &sample("port_network_foundry.json")["relay_foundry"]["issue_stock_blocked_text"];
    // The line goes on below, so the first words are enough.
    let words: Vec<&str> = blocked.as_str().unwrap().split(' ').take(3).collect();
    let issue = format!(
        "Issue the foundry's starting blanks, once: {}",
        words.join(" ")
    );
    shows(
        &mut server,
        &[
            "Blanks: 0 received, 8 of 13 issued.",
            "Pairs made: 3 of 13.",
            "The starting blanks are issued.",
            &issue,
        ],
    );
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_pair_is_collected_by_its_owner_and_each_half_has_the_one_act_of_where_it_is() {
    let mut server = RecordedServer::new();
    as_official(&mut server);
    let halves = &mut frame(&mut server, NETWORK)["relay_foundry"]["pairs"]["rows"][2]["halves"];
    halves[1]["is_aboard"] = json!(true);
    halves[1]["place_name"] = json!("Long Vigil");
    halves[1]["can_unload"] = json!(true);
    open(&mut server);
    for (at, detail, sends) in [
        (
            "waits for you at the foundry",
            "Enter: Collect pair wo#00000000000000d1",
            "+relaypair/collect wo#00000000000000d1",
        ),
        (
            &format!("Your half {}: not installed", half(1)),
            "At Visiting Berth Gallery.",
            &format!("+relaypair/load {}", half(1)),
        ),
        (
            &format!("Your half {}: aboard", half(3)),
            "Aboard the Long Vigil.",
            &format!("+relaypair/unload {}", half(3)),
        ),
    ] {
        go_to(&mut server, at);
        shows(&mut server, &[detail]);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0], "{at}");
        server.press(b"\r");
        assert_eq!(server.commands, [sends]);
        server.commands.clear();
        server.pass(ANSWERED);
        assert!(asked(&mut server).contains(&(NETWORK, json!(ASKS))));
    }
    // One that stands installed has none.
    go_to(&mut server, &format!("Your half {}: installed", half(0)));
    hides(&mut server, &["Load your half", "No usable titled"]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);

    // An official who owns none has no row to collect.
    frame(&mut server, NETWORK)["relay_foundry"]["pairs"] =
        json!({ "rows": [], "total": 0, "truncated": false, "record_unreadable": false });
    server.change(&["port.network/relay_foundry"]);
    server.pass(ANSWERED);
    let text = list(&server);
    assert!(!text.contains("waits for you"), "{text}");
}

#[test]
fn one_end_of_a_pair_is_discovered_and_nothing_is_said_of_the_other() {
    let mut server = RecordedServer::new();
    let seen = sample("port_network_foundry.json");
    let foundry = &mut frame(&mut server, NETWORK)["relay_foundry"];
    foundry["mounts_here"] = seen["relay_foundry"]["mounts_here"].clone();
    // A pair of which the player has one half.
    let mut pair = seen["relay_foundry"]["pairs"]["rows"][2].clone();
    pair["halves"].as_array_mut().unwrap().remove(0);
    foundry["pairs"]["rows"] = json!([pair]);
    open(&mut server);
    go_to(&mut server, "Relay pair 00000000000000d2 half 1 (5 tonnes)");
    shows(
        &mut server,
        &[
            "installed here",
            "Discover files what you see here as intelligence.",
            "public chronicle for good, with your name",
        ],
    );
    let text = list(&server);
    let (mate, mine) = (half(1), half(2));
    for word in ["half 2", &mate, &mine, "other half", "missing", "lost"] {
        assert!(!text.contains(word), "{word} is in\n{text}");
    }
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    let sends = format!("+relaypair/discover {}", half(0));
    let asks = format!("discover and publish this pair for good ({sends})");
    shows(&mut server, &[&format!("Press Enter again to {asks}")]);
    server.press(b"\r");
    assert_eq!(server.commands, [sends]);
}

#[test]
fn the_program_says_how_far_it_is_and_each_act_what_it_does() {
    let mut server = RecordedServer::new();
    as_official(&mut server);
    let fleet = &mut frame(&mut server, NETWORK)["relay_fleet"];
    fleet["can_consent"] = json!(true);
    fleet["can_remove"] = json!(true);
    fleet["payments"]["next_ic"] = json!(sample_now() + 30 * 86_400);
    open(&mut server);
    go_to(&mut server, "A Half Afloat: the relief cruiser Long Vigil");
    shows(
        &mut server,
        &[
            "0 of 8 steps",
            "Payments: 0 of 6, 10000.00cr each. The next one is due in 1d.",
            "The Postmaster has not consented yet.",
            "No relay pair has been fitted to her yet.",
            "She does not relay now.",
        ],
    );
    hides(&mut server, &["stands still"]);
    for (row, does, command) in [
        (
            "Fund Fleet",
            "pledge 6 payments of 10000.00cr from the Fleet treasury",
            "+relayfleet/fund",
        ),
        (
            "Postmaster Consent",
            "record the Postmaster's consent for good",
            "+relayfleet/consent yes",
        ),
        (
            "Remove Pair",
            "take the relay pair out of the Long Vigil",
            "+relayfleet/remove",
        ),
        (
            "Refit with pair wo#00000000000000d3",
            "bind this pair to the Long Vigil for good",
            "+relayfleet/refit wo#00000000000000d3",
        ),
    ] {
        go_to(&mut server, row);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0], "{row}");
        shows(
            &mut server,
            &[&format!("Press Enter again to {does} ({command})")],
        );
        server.press(b"\r");
        // It is on its way, and goes out once.
        server.press(b"\r\r");
        assert_eq!(server.commands, [command]);
        server.commands.clear();
        server.pass(ANSWERED);
    }
    go_to(&mut server, "Refit with pair wo#00000000000000d2");
    shows(&mut server, &["Refit needs both titled, usable halves"]);

    let fleet = &mut frame(&mut server, NETWORK)["relay_fleet"];
    fleet["is_refitted"] = json!(true);
    fleet["is_relaying"] = Value::Null;
    fleet["consent_given"] = json!(true);
    fleet["repair_text"] = json!("Fleet front missing");
    fleet["payments"]["next_ic"] = json!(sample_now());
    server.press(b"r");
    server.pass(ANSWERED);
    shows(&mut server, &["Fit this pair to the Long Vigil again"]);
    go_to(&mut server, "A Half Afloat");
    shows(
        &mut server,
        &[
            "The next one is due now.",
            "The Postmaster has consented.",
            "Her relay pair has been taken out, and only that one can go back.",
            "The program stands still: Fleet front missing",
        ],
    );
    // Whether she relays is not for this player.
    hides(&mut server, &["relays now", "relay now", "Whether she"]);
}

#[test]
fn another_room_asks_again_and_no_program_says_so() {
    let mut server = RecordedServer::new();
    frame(&mut server, NETWORK)["relay_fleet"] = Value::Null;
    let room = |id: &str| {
        let room = json!({ "id": id, "name": "Dock", "desc": [], "exits": [], "contents": [], "ambient": {} });
        mush_proto::OutputEvent::Room(serde_json::from_value(room).unwrap())
    };
    server.deliver(&room("#50"));
    open(&mut server);
    assert!(list(&server).contains("There is no relief program."));
    server.deliver(&room("#51"));
    server.pass(ANSWERED);
    // The strip asks for the ship there too.
    let mut asked = asked(&mut server);
    asked.retain(|(feed, _)| *feed == NETWORK);
    assert_eq!(asked, [(NETWORK, json!(ASKS))]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn what_is_not_said_of_the_foundry_or_the_cruiser_is_unknown() {
    let mut server = RecordedServer::new();
    frame(&mut server, NETWORK)["relay_foundry"] = json!({});
    frame(&mut server, NETWORK)["relay_fleet"] = json!({});
    open(&mut server);
    go_to(&mut server, "state: unknown");
    shows(
        &mut server,
        &[
            "It stands at unknown, and unknown runs it.",
            "Blanks: unknown received, unknown of unknown issued.",
            "Whether the starting blanks are issued: unknown",
            "The server did not say whether you can.",
        ],
    );
    server.press(b"\r\r");
    go_to(&mut server, "A Half Afloat");
    shows(
        &mut server,
        &[
            "unknown of unknown steps",
            "Whether the Postmaster has consented: unknown",
            "Whether a relay pair has been fitted to her: unknown",
            "Whether she relays: unknown",
        ],
    );
    assert_eq!(server.commands, [""; 0]);

    let foundry = &mut frame(&mut server, NETWORK)["relay_foundry"];
    *foundry = sample("port_network.json")["relay_foundry"].clone();
    foundry["is_commissioned"] = json!(false);
    foundry["facility_name"] = Value::Null;
    foundry["pairs"]["record_unreadable"] = json!(true);
    without(&mut foundry["mounts_here"], "rows");
    server.press(b"r");
    server.pass(ANSWERED);
    let text = list(&server);
    for line in [
        "The lunar relay foundry",
        "not commissioned yet",
        "A record cannot be read, so there can be more.",
        "What is in this list is unknown.",
    ] {
        assert!(text.contains(line), "{text}");
    }
}
