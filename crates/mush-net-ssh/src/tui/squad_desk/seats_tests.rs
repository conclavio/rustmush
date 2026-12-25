//! The seats of an operation and its muster, of the Squad desk against the recorded server (doc 53 unit CL.58).

#![cfg(test)]

use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer};
use super::unit_tests::{asked, frame, go_to, hides, shows};
use super::*;

/// The desk on tab `number`, at the time of the sample.
fn desk(server: &mut RecordedServer, number: &[u8]) {
    super::unit_tests::desk(server, number);
    server.app.set_clock(|| 16);
}

fn row<'a>(server: &'a mut RecordedServer, section: &str, at: usize) -> &'a mut Value {
    &mut frame(server, CAMPAIGN)[section]["rows"][at]
}

#[test]
fn a_seat_names_the_unit_the_npc_and_the_task_and_has_the_one_act_of_its_state() {
    let mut server = RecordedServer::new();
    // Its offer has lapsed long ago, and whoever drives it can still leave it.
    row(&mut server, "seats", 0)["expires_ic"] = json!(0);
    desk(&mut server, b"4");
    for (seat, says, asks, sends) in [
        (
            "you drive it",
            &["Whoever has it directs Ace.", "Seat 1 of operation #1."][..],
            "give up your seat at Tank · pilot for good",
            "+seat/leave",
        ),
        (
            "yours, not active yet",
            &["Whoever has it directs Duce.", "The offer runs out in 1d."],
            "activate the seat at Jeep · pilot, and give up your seat at Tank · pilot for good",
            "+seat/activate op1/seat2",
        ),
        (
            " open",
            &["The task: hold the refinery", "Seat 4 of operation #1."],
            "accept the seat at Jeep · pilot",
            "+seat/accept op1/seat4",
        ),
    ] {
        go_to(&mut server, seat);
        shows(&mut server, says);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0], "{seat}");
        shows(&mut server, &[&format!("Press Enter again to {asks}")]);
        server.press(b"\r");
        assert_eq!(server.commands, [sends]);
        server.pass(ANSWERED);
        server.commands.clear();
    }
    // Somebody else has this one.
    go_to(&mut server, " taken");
    hides(&mut server, &["│Enter: ", "No such seat.", "runs out"]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);

    // Without a seat that is driven nothing is given up.
    frame(&mut server, CAMPAIGN)["seats"]["rows"]
        .as_array_mut()
        .unwrap()
        .remove(0);
    asked(&mut server);
    server.change(&["campaign/seats"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [(CAMPAIGN, json!(["seats"]))]);
    go_to(&mut server, "yours, not active yet");
    shows(&mut server, &["Enter: Activate the seat at Jeep · pilot"]);
    hides(&mut server, &["give up"]);
}

#[test]
fn a_seat_that_a_locked_roster_kept_says_why_it_can_be_taken_up() {
    let mut server = RecordedServer::new();
    for (at, can) in [(1, "can_activate"), (2, "can_accept")] {
        row(&mut server, "seats", at)["expires_ic"] = json!(0);
        row(&mut server, "seats", at)[can] = json!(true);
    }
    desk(&mut server, b"4");
    let kept = "The offer has run out, but the locked roster keeps";
    for seat in ["yours, not active yet", " open"] {
        go_to(&mut server, seat);
        shows(&mut server, &[kept]);
    }
    row(&mut server, "seats", 2)["can_accept"] = json!(false);
    row(&mut server, "seats", 2)["accept_blocked_text"] = json!("No.");
    server.change(&["campaign/seats"]);
    server.pass(ANSWERED);
    go_to(&mut server, " open");
    shows(&mut server, &["The offer has run out."]);
    hides(&mut server, &["locked roster"]);
}

#[test]
fn an_offer_that_has_run_out_is_asked_for_once() {
    let mut server = RecordedServer::new();
    // That of a driven seat ends nothing.
    row(&mut server, "seats", 0)["expires_ic"] = json!(0);
    desk(&mut server, b"4");
    // 28 IC days are 28 hours.
    server.app.set_clock(|| 16 + 100_799);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), []);
    server.app.set_clock(|| 16 + 100_800);
    server.pass(ANSWERED);
    let again = asked(&mut server);
    assert!(again.contains(&(CAMPAIGN, json!(["seats"]))), "{again:?}");
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), []);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn the_muster_is_of_the_operation_that_is_chosen_from_the_list() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"5");
    let text = super::unit_tests::list(&server, SquadDeskTab::FoundryMuster);
    // It lists none of the notices.
    assert!(!text.contains("Operation #5") && !text.contains("Operation #6"));
    go_to(&mut server, "Operation #1:");
    shows(
        &mut server,
        &["Enter: Show its muster", "2 units in it, 2 of them yours."],
    );
    server.press(b"\r");
    server.pass(ANSWERED);
    let request = server.asked.pop().unwrap();
    let muster = json!({ "operation": 1, "sections": ["muster"] });
    assert_eq!((request.feed, request.params), (CAMPAIGN, muster));
    go_to(&mut server, "Lock Roster");
    shows(
        &mut server,
        &[
            "Muster of Operation #1",
            "roster open, 1 vacancy",
            "Tank · pilot: a human-directed NPC",
            "Jeep · gunner: vacant",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &["Press Enter again to lock the roster of operation #1 for good (+muster/lock op1)"],
    );
    frame(&mut server, CAMPAIGN)["muster"]["is_locked"] = json!(true);
    server.press(b"\r");
    assert_eq!(server.commands, ["+muster/lock op1"]);
    server.pass(ANSWERED);
    shows(&mut server, &["roster locked, 1 vacancy"]);
    hides(&mut server, &["Lock Roster\n", "  Lock Roster "]);

    // It goes with its operation.
    row(&mut server, "operations", 2)["state"] = json!("resolved");
    server.change(&["campaign/operations"]);
    server.pass(ANSWERED);
    hides(&mut server, &["Muster of Operation #1", "Operation #1:"]);
}

#[test]
fn the_ship_that_the_player_commands_is_committed_to_an_operation_of_their_own() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"5");
    let text = super::unit_tests::list(&server, SquadDeskTab::FoundryMuster);
    // Not to the one that somebody else declared.
    assert_eq!(text.matches("Commit the Passenger Moth").count(), 3);
    go_to(&mut server, "Commit the Passenger Moth to operation #3");
    shows(&mut server, &["That operation is no longer taking units."]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    go_to(&mut server, "Commit the Passenger Moth to operation #1");
    shows(
        &mut server,
        &["The Passenger Moth, which you command, is not in it."],
    );
    server.press(b"\r\r");
    let ship = commanded(&mut server);
    assert_eq!(server.commands, [format!("@op/join op1={ship}")]);

    row(&mut server, "operations", 2)["units"] = json!([{ "id": ship, "name": "Passenger Moth" }]);
    server.pass(ANSWERED);
    hides(&mut server, &["Commit the Passenger Moth to operation #1"]);
}

/// The number of the ship that the player commands, in the sample.
fn commanded(server: &mut RecordedServer) -> String {
    let hull = &frame(server, FLEET)["hulls"]["rows"][0]["hull_id"];
    hull.as_str().unwrap().to_owned()
}

#[test]
fn a_ship_without_a_captain_has_no_row_but_for_staff() {
    let mut server = RecordedServer::new();
    frame(&mut server, FLEET)["hulls"]["rows"][0]["is_captain"] = json!(false);
    desk(&mut server, b"5");
    let text = super::unit_tests::list(&server, SquadDeskTab::FoundryMuster);
    let why = "The Passenger Moth has no captain now. File a passage for her, and you can commit her until she docks.";
    // Nobody reads it in the operation that somebody else declared.
    assert_eq!(text.matches(why).count(), 3, "{text}");
    assert!(!text.contains("Commit the Passenger Moth"), "{text}");
    // `@op/join` takes any unit from staff.
    frame(&mut server, CAMPAIGN)["max_live"] = Value::Null;
    server.press(b"r");
    server.pass(ANSWERED);
    let text = super::unit_tests::list(&server, SquadDeskTab::FoundryMuster);
    assert!(!text.contains("has no captain now"), "{text}");
    server.commands.clear();
    go_to(&mut server, "Commit the Passenger Moth to operation #1");
    server.press(b"\r\r");
    let ship = commanded(&mut server);
    assert_eq!(server.commands, [format!("@op/join op1={ship}")]);
}

#[test]
fn the_roster_of_somebody_elses_operation_has_no_lock() {
    let mut server = RecordedServer::new();
    let muster = &mut frame(&mut server, CAMPAIGN)["muster"];
    muster["operation_id"] = json!(4);
    muster["can_lock"] = json!(false);
    muster["lock_blocked_text"] = json!("No such operation.");
    desk(&mut server, b"5");
    go_to(&mut server, "Operation #4:");
    server.press(b"\r");
    server.pass(ANSWERED);
    go_to(&mut server, "Jeep · gunner: vacant");
    shows(&mut server, &["Muster of Operation #4"]);
    hides(&mut server, &["  Lock Roster "]);
}

/// The list scrolls with the cursor alone.
#[test]
fn the_cursor_reaches_every_station_under_its_operation() {
    let mut server = RecordedServer::new();
    let slots = (0..64).map(|n| {
        json!({ "unit": { "id": "#8", "name": "Jeep" }, "station": format!("s{n}"), "filled_by": "vacant" })
    });
    frame(&mut server, CAMPAIGN)["muster"]["slots"] =
        json!({ "rows": slots.collect::<Vec<_>>(), "total": 64, "truncated": false });
    desk(&mut server, b"5");
    go_to(&mut server, "Operation #1:");
    server.press(b"\r");
    server.pass(ANSWERED);
    // Past the ship that can be committed to it, and before the next operation.
    server.press(b"j");
    for n in 0..64 {
        server.press(b"j");
        shows(&mut server, &[&format!("│>     Jeep · s{n}: vacant")]);
    }
    server.press(b"j");
    shows(&mut server, &["│>     Lock Roster"]);
    server.press(b"j");
    shows(&mut server, &["│> Operation #4:"]);
}

#[test]
fn what_is_not_said_of_a_seat_or_a_muster_is_unknown() {
    let mut server = RecordedServer::new();
    let campaign = frame(&mut server, CAMPAIGN);
    campaign["seats"] = json!({ "rows": [{}, { "state": "open" }] });
    campaign["operations"] = json!({ "rows": [{ "lens": "plan", "id": 1, "units": [] }] });
    campaign["muster"] = json!({ "slots": { "rows": [] } });
    desk(&mut server, b"4");
    go_to(&mut server, "open");
    shows(
        &mut server,
        &[
            "The server did not say whether you can.",
            "Whoever has it directs unknown.",
            "The task: unknown",
            "The offer runs out at an unknown time.",
        ],
    );
    server.press(b"5");
    server.pass(ANSWERED);
    go_to(&mut server, "Operation #1:");
    shows(&mut server, &["unknown units in it, 0 of them yours."]);
    server.press(b"\r");
    server.pass(ANSWERED);
    shows(
        &mut server,
        &[
            "roster: unknown, unknown vacancies",
            "None of your units is in it.",
        ],
    );
    server.commands.clear();
    go_to(&mut server, "Lock Roster");
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}
