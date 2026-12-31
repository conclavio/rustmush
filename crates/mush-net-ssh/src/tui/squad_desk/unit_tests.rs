//! The parties, the billets, the fields and the rigs (doc 53 unit CL.38a) and the homes (CL.56) of the Squad desk
//! against the recorded server.

#![cfg(test)]

use mush_proto::{OutputEvent, RichText};
use serde_json::json;

use super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// The desk on tab `number` at the time of `party.json`, with every answer there and nothing noted yet.
pub(super) fn desk(server: &mut RecordedServer, number: &[u8]) {
    server.app.set_clock(|| 1_000);
    server.press(b"\x02");
    server.press(number);
    server.pass(ANSWERED);
    server.commands.clear();
    server.asked.clear();
}

pub(super) fn asked(server: &mut RecordedServer) -> Vec<(&'static str, Value)> {
    let requests = server.asked.drain(..);
    requests
        .map(|r| (r.feed, r.params["sections"].clone()))
        .collect()
}

pub(super) fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

pub(super) fn hides(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(!screen.contains(text), "{text:?} is on\n{screen}");
    }
}

/// Down until the cursor stands on a row that has `text`.
pub(super) fn go_to(server: &mut RecordedServer, text: &str) {
    for _ in 0..60 {
        let screen = server.screen();
        // The border of the desk stands before the cursor.
        let at = |line: &str| line.contains("│> ");
        if screen.lines().any(|line| at(line) && line.contains(text)) {
            return;
        }
        server.press(b"j");
    }
    panic!("no row has {text:?}\n{}", server.screen());
}

/// The list as text, however long it is.
pub(super) fn list(server: &RecordedServer, tab: SquadDeskTab) -> String {
    let feeds = DeskFeeds {
        port: &server.app.port_feeds,
        panels: &super::super::panels::PanelStore::new(),
        void_offer: None,
        now: 1_000,
    };
    let lines = tab.lines(feeds, None).into_iter().map(|line| match line {
        DeskLine::Heading(text) => text.into_owned(),
        DeskLine::Note(note) => note.to_string(),
        DeskLine::Row(row) => row.label,
        DeskLine::Action(action) => action.label.to_owned(),
    });
    lines.collect::<Vec<_>>().join("\n")
}

pub(super) fn frame<'a>(server: &'a mut RecordedServer, feed: &str) -> &'a mut Value {
    server.frames.get_mut(feed).unwrap()
}

/// Takes sections from another sample of `port.operations`.
fn holds(server: &mut RecordedServer, file: &str, sections: &[&str]) {
    let other = sample(file);
    for section in sections {
        frame(server, OPERATIONS)[section] = other[section].clone();
    }
}

pub(super) fn without(row: &mut Value, key: &str) {
    row.as_object_mut().unwrap().remove(key);
}

#[test]
fn the_tabs_send_no_command() {
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 1_000);
    server.press(b"\x02");
    server.pass(ANSWERED);
    assert_eq!(
        asked(&mut server),
        [(PARTY, json!(["parties", "invitations"]))]
    );
    server.press(b"6");
    server.pass(ANSWERED);
    let field = json!(["active_fields", "open_fields", "rigs"]);
    assert_eq!(asked(&mut server), [(OPERATIONS, field)]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_party_shows_its_people_and_each_act_from_its_gate() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"1");
    let text = list(&server, SquadDeskTab::Party);
    for line in [
        "#2 Long Haul, from Eve, runs out in 7d",
        "forming          led by Ann",
        "    Bob [face]",
        "    invited: Cid, runs out in 7d",
        "locked to a job  led by Dee",
        "Form a party",
    ] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    go_to(&mut server, "Accept the invitation to party #2");
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    server.press(b"\r");
    assert_eq!(server.commands, ["+party/accept 2"]);
    // It goes out once, until the lists have been read again.
    shows(&mut server, &["Sent, waiting for the game."]);
    server.press(b"\r\r\r\r");
    assert_eq!(server.commands.len(), 1);
    server.pass(ANSWERED);
    hides(&mut server, &["Sent, waiting for the game."]);

    server.commands.clear();
    for (row, reason) in [
        (
            "Accept the invitation to party #3",
            "That party is full (8 members).",
        ),
        (
            "    Ann  ",
            "You lead that party; use +party/disband to end it.",
        ),
        ("Leave party #1", "That party is locked to a job;"),
        ("Disband party #1", "You do not lead that party."),
    ] {
        go_to(&mut server, row);
        shows(&mut server, &[reason]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0], "{row}");
    }
    for (row, sends) in [
        ("Bob [face]", "+party/kick 0 #3"),
        ("invited: Cid", "+party/uninvite 0 #4"),
        ("Leave party #0", "+party/leave 0"),
        ("Disband party #0", "+party/disband 0"),
    ] {
        go_to(&mut server, row);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0], "{row}");
        shows(&mut server, &[&format!("({sends})")]);
        server.press(b"\r");
        assert_eq!(server.commands, [sends]);
        server.pass(ANSWERED);
        server.commands.clear();
    }
    go_to(&mut server, "Invite somebody to party #0");
    server.press(b"\r");
    server.press(b"Gil\r");
    assert_eq!(server.commands, ["+party/invite 0 Gil"]);
}

/// 53c §5.11: the voice of a party member is shown and is no act. What the server left out is unknown.
#[test]
fn words_make_no_act_and_what_is_not_there_is_unknown() {
    let mut server = RecordedServer::new();
    let party = &mut frame(&mut server, PARTY)["parties"]["rows"][0];
    party["name"] = json!("+core/accept #99=go\x1b[2J");
    party["members"][1]["role"] = json!("+party/kick 0 #2");
    desk(&mut server, b"1");
    go_to(&mut server, "+core/accept #99=go");
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
    assert_eq!(server.app.offer_buttons().len(), 0);
    hides(&mut server, &["\x1b", "Press Enter again"]);

    let mut server = RecordedServer::new();
    let data = frame(&mut server, PARTY);
    data["parties"]["rows"] = json!([{ "members": [{}] }]);
    data["invitations"] = json!({});
    without(data, "can_create");
    desk(&mut server, b"1");
    let text = list(&server, SquadDeskTab::Party);
    for line in [
        "What is in this list is unknown.",
        "#unk",
        "led by unknown",
        "invited: unknown",
    ] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    for row in ["Leave party", "Invite somebody", "Form a party"] {
        go_to(&mut server, row);
        shows(&mut server, &["The server did not say whether you can."]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0], "{row}");
        shows(&mut server, &["Squad & Ops"]);
    }

    // The gate is open, and nobody knows of which party.
    let mut server = RecordedServer::new();
    without(&mut frame(&mut server, PARTY)["parties"]["rows"][0], "id");
    desk(&mut server, b"1");
    go_to(&mut server, "Leave party #unknown");
    shows(&mut server, &["The server did not say which one it is."]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

/// The hint comes a minute after an invitation has run out, so the desk asks once by itself.
#[test]
fn an_invitation_that_runs_out_on_the_screen_is_asked_for_once() {
    let mut server = RecordedServer::new();
    let list = &mut frame(&mut server, PARTY)["invitations"];
    list["rows"][0]["expires_utc"] = json!(1_010);
    desk(&mut server, b"1");
    server.app.set_clock(|| 1_010);
    for _ in 0..3 {
        server.pass(ANSWERED);
    }
    assert_eq!(asked(&mut server).len(), 1);
}

#[test]
fn a_field_shows_the_marks_to_its_leader_and_opens_no_other() {
    let mut server = RecordedServer::new();
    holds(
        &mut server,
        "port_operations_field.json",
        &["active_fields"],
    );
    desk(&mut server, b"6");
    go_to(&mut server, "Field #1");
    shows(
        &mut server,
        &[
            "Field #1 is open on Occator Rim: your party is A; 2 parties are on the ground.",
            "Salt Moth (you are aboard)",
            "Party B: hostile",
        ],
    );
    for row in ["Mark a contact hostile", "Open fire on a contact"] {
        go_to(&mut server, row);
        shows(&mut server, &["you are in one: mark a party of it"]);
        server.press(b"\r");
        shows(&mut server, &["Squad & Ops"]);
    }
    let text = list(&server, SquadDeskTab::FieldRigs);
    assert!(text.contains("Occator Rim (field #1)"), "{text}");
    go_to(&mut server, "Party B: hostile");
    server.press(b"\r");
    server.press(b"clear\r");
    assert_eq!(server.commands, ["+field/mark occator_port#1/B=clear"]);

    let field = |change: fn(&mut Value)| {
        let mut server = RecordedServer::new();
        holds(
            &mut server,
            "port_operations_field.json",
            &["active_fields"],
        );
        change(&mut frame(&mut server, OPERATIONS)["active_fields"]);
        desk(&mut server, b"6");
        list(&server, SquadDeskTab::FieldRigs)
    };
    let text = field(|fields| fields["rows"][0]["parties"] = Value::Null);
    assert!(
        text.contains("The leader of your party marks the others."),
        "{text}"
    );
    let text = field(|fields| without(&mut fields["rows"][0], "parties"));
    assert!(text.contains("The other parties: unknown"), "{text}");
    let text = field(|fields| fields["rows"][0]["parties"][1]["mark"] = Value::Null);
    assert!(text.contains("Party B: no mark"), "{text}");
    for key in ["site", "ordinal"] {
        let mut server = RecordedServer::new();
        let fields = ["active_fields"];
        holds(&mut server, "port_operations_field.json", &fields);
        let fields = &mut frame(&mut server, OPERATIONS)["active_fields"];
        without(&mut fields["rows"][0], key);
        desk(&mut server, b"6");
        go_to(&mut server, "Party B: hostile");
        shows(&mut server, &["The server did not say which one it is."]);
    }
    let text = field(|fields| {
        fields["rows"] = json!([]);
        fields["record_unreadable"] = json!(true);
    });
    assert!(
        text.contains("A record cannot be read, so there can be more."),
        "{text}"
    );
    assert!(!text.contains("No field holds a party of yours."), "{text}");
}

/// Outside a field both commands open one, and nobody knows it while the list is not there.
#[test]
fn a_contact_is_marked_only_when_no_field_is_known_to_hold_the_player() {
    for (row, typed, command) in [
        ("Open fire on a contact", "n\r", "+field/fire n"),
        (
            "Mark a contact hostile",
            "e near=hostile\r",
            "+field/mark bearing e near=hostile",
        ),
    ] {
        let mut server = RecordedServer::new();
        desk(&mut server, b"6");
        go_to(&mut server, row);
        server.press(b"\r");
        server.press(typed.as_bytes());
        assert_eq!(server.commands, [command]);
    }
    for change in [(|fields| *fields = json!({})) as fn(&mut Value), |fields| {
        fields["record_unreadable"] = json!(true)
    }] {
        let mut server = RecordedServer::new();
        change(&mut frame(&mut server, OPERATIONS)["active_fields"]);
        desk(&mut server, b"6");
        go_to(&mut server, "Open fire on a contact");
        shows(&mut server, &["It is not known whether you are in a field"]);
    }
}

/// The list was read before a field opened or ended, and the next answer has not come, or the server refused it.
#[test]
fn an_old_list_of_fields_marks_nobody() {
    const PARTY: (&str, &str) = ("Party B: hostile", "This list may be out of date");
    const CONTACT: (&str, &str) = (
        "Mark a contact hostile",
        "It is not known whether you are in a field",
    );
    for (is_in_field, (row, why)) in [(true, PARTY), (false, CONTACT)] {
        for refusal in [None, Some("You're doing that too fast.")] {
            let mut server = RecordedServer::new();
            if is_in_field {
                let fields = ["active_fields"];
                holds(&mut server, "port_operations_field.json", &fields);
            }
            desk(&mut server, b"6");
            go_to(&mut server, row);
            hides(&mut server, &[why]);
            server.refusal = refusal;
            server.change(&["port.operations/active_fields"]);
            if refusal.is_some() {
                server.pass(ANSWERED);
            }
            shows(&mut server, &[why]);
            server.press(b"\r");
            // The desk is still open: nothing went into the input box.
            shows(&mut server, &["Squad & Ops", why]);
            // The next answer opens it again.
            server.refusal = None;
            server.change(&["port.operations/active_fields"]);
            server.pass(ANSWERED);
            hides(&mut server, &[why]);
        }
    }
}

#[test]
fn a_void_offer_says_what_it_cancels() {
    let mut server = RecordedServer::new();
    server.app.set_clock(|| 0);
    let fields = ["active_fields", "now_ic", "now_utc"];
    holds(&mut server, "port_operations_field.json", &fields);
    server.press(b"\x026");
    server.pass(ANSWERED);
    shows(
        &mut server,
        &[
            "Void the friendly fire",
            "A void cancels 1 change of standing. Yours:",
            "Field #1 on Occator Rim, party B: Skulk Syndicate -4",
            "Your next command ends this offer, whatever it is.",
        ],
    );
}

fn rig(server: &mut RecordedServer) -> &mut Value {
    &mut frame(server, OPERATIONS)["rigs"]["rows"][0]
}

#[test]
fn a_rig_is_handed_back_when_the_server_said_what_that_costs() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"6");
    let text = list(&server, SquadDeskTab::FieldRigs);
    for line in [
        "The bay of the Salt Moth: 1 OWP-TV-01, yours; 2 empty.",
        "Rig 1: OWP-TV-01, of the Salt Moth, 100% charge, leased for 167d more (IC)",
    ] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    go_to(&mut server, "Rig 1: OWP-TV-01");
    shows(
        &mut server,
        &["on the ground at the stern ramp on Ahuna Flank, hopper 0 of 12 t, posture: return"],
    );
    go_to(&mut server, "Board the cab of rig 1");
    shows(
        &mut server,
        &["Unit must be in the selected carrier's actual vehicle bay."],
    );
    hides(&mut server, &["Leave the cab"]);

    let terms = json!({
        "is_write_off": false, "restoration_minor": 12_000, "restoration_text": "120.00cr",
        "deposit_released_minor": 488_000, "deposit_released_text": "4880.00cr", "debt_minor": 0,
        "debt_text": "0.00cr",
    });
    let mut server = RecordedServer::new();
    rig(&mut server)["can_return"] = json!(true);
    rig(&mut server)["return_terms"] = terms.clone();
    desk(&mut server, b"6");
    go_to(&mut server, "Hand rig 1 (OWP-TV-01) back to Occator");
    let costs = "Its damage costs 120.00cr. 4880.00cr of the deposit comes back.";
    shows(&mut server, &[costs]);
    // The first press asks for the game's own words, and the second one signs.
    server.press(b"\r");
    assert_eq!(server.commands, ["+tv/1 lease return"]);
    server.press(b"\r");
    server.press(b"\r\r");
    assert_eq!(
        server.commands,
        ["+tv/1 lease return", "+tv/1 lease return go"]
    );

    let says = |key: &str, value: Value| {
        let mut terms = terms.clone();
        terms[key] = value;
        return_words(&terms)
    };
    let past = says("restoration_minor", Value::Null);
    assert_eq!(
        past.unwrap(),
        "It is past repair: Occator keeps the deposit."
    );
    assert!(
        says("is_write_off", json!(true))
            .unwrap()
            .starts_with("It is a wreck")
    );
    assert!(
        says("debt_minor", json!(5))
            .unwrap()
            .ends_with("You still owe 0.00cr.")
    );
    for gone in [
        "is_write_off",
        "restoration_minor",
        "deposit_released_text",
        "debt_minor",
    ] {
        let mut terms = terms.clone();
        without(&mut terms, gone);
        assert_eq!(return_words(&terms), None, "{gone}");
        let mut server = RecordedServer::new();
        rig(&mut server)["can_return"] = json!(true);
        rig(&mut server)["return_terms"] = terms;
        desk(&mut server, b"6");
        go_to(&mut server, "Hand rig 1");
        shows(
            &mut server,
            &["The server did not say what the return costs."],
        );
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0], "{gone}");
    }
}

fn return_words(terms: &Value) -> Option<String> {
    super::rigs::return_terms(terms)
}

/// The loans of a rig read as on the other clients (CL.38b).
#[test]
fn the_loans_of_a_rig_say_the_same_as_on_the_other_clients() {
    let words = sample("../field_desk_words.json");
    let cases = words["cases"].as_array().unwrap().iter();
    let cases: Vec<_> = cases.filter(|case| case["desk"] == "loans").collect();
    assert!(!cases.is_empty());
    for case in cases {
        let mut frame = sample("port_operations.json");
        let row = &mut frame["rigs"]["rows"][0];
        without(row, "loans");
        if let Some(loans) = case["set"].get("/rigs/rows/0/loans") {
            row["loans"] = loans.clone();
        }
        let said = super::rigs::loans(row).unwrap_or_default();
        assert_eq!(json!([said]), case["words"], "{}", case["name"]);
    }
}

#[test]
fn the_loans_of_a_rig_are_signed_for_on_the_second_press() {
    let mut server = RecordedServer::new();
    rig(&mut server)["can_sign_loans"] = json!(true);
    desk(&mut server, b"6");
    go_to(&mut server, "Sign for the equipment loans of rig 1");
    server.press(b"\r");
    server.press(b"\r");
    assert_eq!(
        server.commands,
        ["+tv/1/permissions", "+tv/1/permissions go"]
    );
    // They land a moment after the command, and no hint tells of it.
    server.pass(ANSWERED);
    server.asked.clear();
    server.app.set_clock(|| 1_002);
    server.pass(ANSWERED);
    server.pass(ANSWERED);
    let rigs = asked(&mut server).into_iter();
    assert_eq!(rigs.filter(|(feed, _)| *feed == OPERATIONS).count(), 1);

    let mut server = RecordedServer::new();
    rig(&mut server)["can_sign_loans"] = Value::Null;
    desk(&mut server, b"6");
    hides(&mut server, &["Sign for the equipment loans"]);
}

#[test]
fn a_lease_is_never_guessed() {
    let says = |change: fn(&mut Value)| {
        let mut server = RecordedServer::new();
        change(rig(&mut server));
        desk(&mut server, b"6");
        list(&server, SquadDeskTab::FieldRigs)
    };
    for (change, line) in [
        (
            (|rig| rig["standing"] = json!("title")) as fn(&mut Value),
            "yours by title, no lease",
        ),
        (
            |rig| rig["lease_ended"] = json!(true),
            "its lease has ended: hand it back",
        ),
        (
            |rig| rig["status"] = json!("forfeit"),
            "its deposit is forfeit: hand it back",
        ),
        (
            |rig| rig["past_term"] = json!(true),
            "past its term: you owe 0.00cr",
        ),
        (|rig| without(rig, "past_term"), "lease: unknown"),
        (
            |rig| without(rig, "remaining_term_ic_secs"),
            "lease: unknown",
        ),
        (|rig| without(rig, "charge_pct"), "unknown% charge"),
    ] {
        let text = says(change);
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
}

#[test]
fn a_lease_names_its_whole_price_and_goes_out_once() {
    let lease = |change: fn(&mut Value)| {
        let mut server = RecordedServer::new();
        let offer = &mut frame(&mut server, OPERATIONS)["rigs"]["lease_offers"][1];
        offer["can_lease"] = json!(true);
        change(offer);
        desk(&mut server, b"6");
        go_to(&mut server, "escort");
        server
    };
    let mut server = lease(|_| {});
    let price = "2500.00cr for 168 IC days, and 15000.00cr held as a deposit";
    shows(
        &mut server,
        &[&format!("Enter: Lease it for 17500cr: {price}")],
    );
    server.press(b"\r\r\r\r");
    assert_eq!(server.commands, ["+tv/lease escort", "+tv/lease escort go"]);
    for change in [
        (|offer| without(offer, "fee_minor")) as fn(&mut Value),
        |offer| without(offer, "deposit_minor"),
        |offer| without(offer, "design"),
        |offer| offer["design"] = json!("escort go; x"),
    ] {
        let mut server = lease(change);
        shows(&mut server, &["The server did not say how much it is."]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0]);
    }
}

#[test]
fn what_is_owed_for_late_rigs_stands_in_a_lease_and_a_return() {
    let opened = |row: &str, change: fn(&mut Value)| {
        let mut server = RecordedServer::new();
        let list = &mut frame(&mut server, OPERATIONS)["rigs"];
        let mut second = list["rows"][0].clone();
        for (key, value) in [
            ("tv_id", json!("#565")),
            ("slot", json!(2)),
            ("mark", json!("OWP-TV-02")),
            ("can_return", json!(true)),
            (
                "return_terms",
                json!({
                    "is_write_off": false, "restoration_minor": 0, "restoration_text": "0.00cr",
                    "deposit_released_text": "5000.00cr", "debt_minor": 0, "debt_text": "0.00cr",
                }),
            ),
        ] {
            second[key] = value;
        }
        // A rig held by title has no term.
        let mut titled = second.clone();
        titled["tv_id"] = json!("#566");
        titled["standing"] = json!("title");
        titled["past_term"] = Value::Null;
        let late = &mut list["rows"][0];
        late["past_term"] = json!(true);
        late["owed_minor"] = json!(140_000);
        late["owed_text"] = json!("1400.00cr");
        list["rows"]
            .as_array_mut()
            .unwrap()
            .extend([second, titled]);
        list["lease_offers"][1]["can_lease"] = json!(true);
        change(list);
        desk(&mut server, b"6");
        go_to(&mut server, row);
        server
    };
    let settles = [
        "First Occator takes what you owe for rigs past their term: 1400.00cr for rig 1 (OWP-TV-01).",
        "It keeps the deposit",
    ];
    let (lease, back) = ("escort", "Hand rig 2 (OWP-TV-02) back to Occator");
    let mut server = opened(lease, |_| {});
    // Without the 1400.00cr: the server takes the deposit when the account cannot pay them.
    shows(&mut server, &["Enter: Lease it for 17500cr: 2500.00cr"]);
    shows(&mut server, &settles);
    let mut server = opened(back, |_| {});
    shows(&mut server, &["5000.00cr of the deposit comes back."]);
    shows(&mut server, &settles);
    for change in [
        (|list| without(&mut list["rows"][0], "owed_text")) as fn(&mut Value),
        |list| without(&mut list["rows"][0], "past_term"),
        |list| list["truncated"] = json!(true),
        |list| list["record_unreadable"] = json!(true),
    ] {
        for row in [lease, back] {
            let mut server = opened(row, change);
            shows(
                &mut server,
                &["It is not known what Occator takes first for rigs past their term."],
            );
            server.press(b"\r\r");
            assert_eq!(server.commands, [""; 0]);
        }
    }
}

#[test]
fn soundings_are_turned_off_and_on_by_what_the_server_says() {
    for (quiet, row, sends) in [
        (json!(false), "Mute the soundings", "+tv/quiet on"),
        (json!(true), "Hear the soundings", "+tv/quiet off"),
    ] {
        let mut server = RecordedServer::new();
        frame(&mut server, OPERATIONS)["rigs"]["quiet_soundings"] = quiet;
        desk(&mut server, b"6");
        go_to(&mut server, row);
        server.press(b"\r\r");
        assert_eq!(server.commands, [sends]);
    }
}

#[test]
fn a_station_is_taken_handed_off_and_given_up_from_its_gates() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"3");
    let text = list(&server, SquadDeskTab::QuartersRelay);
    assert!(
        text.contains("Control Billets\nSalt Moth, mate: role: mate"),
        "{text}"
    );
    // The server knows these two only for the station that the player drives.
    for act in ["Request a handoff", "Give up your control"] {
        assert!(!text.contains(act), "{text}");
    }
    go_to(&mut server, "Take control");
    shows(
        &mut server,
        &["You are not at Salt Moth's console; move there first."],
    );

    let mut server = RecordedServer::new();
    holds(&mut server, "port_operations_cab.json", &["stations"]);
    desk(&mut server, b"3");
    let text = list(&server, SquadDeskTab::QuartersRelay);
    assert!(
        text.contains("OWP-TV-01, pilot: role: pilot [focused]"),
        "{text}"
    );
    for (row, sends) in [
        ("Release the focus", "+focus/release"),
        ("Request a handoff", "@station/handoff #564/pilot"),
        (
            "Give up your control of the station",
            "@station/release #564/pilot",
        ),
    ] {
        go_to(&mut server, row);
        server.press(b"\r\r");
        assert_eq!(server.commands, [sends]);
        server.commands.clear();
        server.pass(ANSWERED);
    }

    let mut server = RecordedServer::new();
    let seat = &mut frame(&mut server, OPERATIONS)["stations"]["rows"][0];
    seat["directs_id"] = json!("#9");
    seat["directs_name"] = json!("Mitya");
    desk(&mut server, b"3");
    let text = list(&server, SquadDeskTab::QuartersRelay);
    assert!(text.contains("Salt Moth, mate: you direct Mitya"), "{text}");
    assert!(!text.contains("Take control"), "{text}");
    go_to(&mut server, "Leave the seat");
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    let asks = "Press Enter again to give up your seat at Salt Moth · mate for good (+seat/leave)";
    shows(&mut server, &[asks]);
    server.press(b"\r");
    assert_eq!(server.commands, ["+seat/leave"]);
}

/// No hint says that the player came to another counter, cab or console.
#[test]
fn another_room_asks_again_for_the_rigs_and_the_billets() {
    let mut server = RecordedServer::new();
    let room = |id: &str| {
        let room = json!({ "id": id, "name": "Dock", "desc": [], "exits": [], "contents": [], "ambient": {} });
        OutputEvent::Room(serde_json::from_value(room).unwrap())
    };
    server.deliver(&room("#50"));
    for (tab, section) in [(b"3", "stations"), (b"6", "rigs")] {
        desk(&mut server, tab);
        server.deliver(&room("#50"));
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), []);
        server.deliver(&room("#51"));
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [(OPERATIONS, json!([section]))]);
        server.deliver(&room("#50"));
        server.press(b"\x1b");
    }
}

/// A refusal is a line of the game, and the desk lets the act go out again.
#[test]
fn a_refused_act_can_go_out_again() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"1");
    go_to(&mut server, "Leave party #0");
    server.press(b"\r\r");
    let refusal = "Too many actions are committing right now.";
    server.deliver(&OutputEvent::Sys(RichText::plain(refusal)));
    shows(&mut server, &[refusal]);
    // Nobody answers the read either.
    server.silent = true;
    server.pass(ANSWERED + super::super::port_feeds::ANSWER * 2);
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+party/leave 0", "+party/leave 0"]);
}

// ---- the homes ----

fn home(server: &mut RecordedServer, at: usize) -> &mut Value {
    &mut frame(server, HOME)["homes"]["rows"][at]
}

#[test]
fn the_homes_say_what_home_prints_and_a_hint_asks_again() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"3");
    let text = list(&server, SquadDeskTab::QuartersRelay);
    for line in [
        "Your Homes\nLoft (#0) [active]\n    Admit a guest to Loft (#0)\n    Move out of Loft (#0)\n",
        "The Flat (#1) [eviction pending]\n    guest: Gale\n    Admit a guest",
        // Nothing can be done in the home that is under review.
        "Attic (#3) [under review]\nGuest Access\nGarden: you are a guest here.\n",
    ] {
        assert!(text.contains(line), "{line:?} is not in\n{text}");
    }
    for (row, says) in [
        (
            "Loft (#0) [",
            &[
                "Tenants: Pat, Rex",
                "Funding: exact, contract #0, rent obligation #0",
                "Guests: 0 of 16",
            ][..],
        ),
        (
            "The Flat (#1) [",
            &[
                "Funding: abstract, unknown",
                "Inspection: Ironhold (while delinquent)",
                "Staff were asked to decide. Nothing else will happen on its own.",
                "Guests: 1 of 16",
            ],
        ),
        (
            "Attic (#3) [",
            &["Staff have to repair the records of this home."],
        ),
    ] {
        go_to(&mut server, row);
        shows(&mut server, says);
    }
    frame(&mut server, HOME)["homes"]["rows"] = json!([]);
    frame(&mut server, HOME)["guest_of"]["rows"] = json!([]);
    server.change(&["home/homes", "home/guest_of"]);
    server.pass(ANSWERED);
    assert_eq!(asked(&mut server), [(HOME, json!(["homes", "guest_of"]))]);
    let text = list(&server, SquadDeskTab::QuartersRelay);
    let empty = "Your Homes\nYou have no home.\nGuest Access\nYou have no standing invitation.\n";
    assert!(text.contains(empty), "{text}");
    assert_eq!(server.commands, [""; 0]);
}

/// 53c §5.18: a guest in another room can be sent away, and the second press of a move says when it ends the
/// home for everybody.
#[test]
fn a_tenant_moves_out_admits_and_sends_away() {
    let mut server = RecordedServer::new();
    home(&mut server, 1)["guests"][0]["name"] = json!(null);
    desk(&mut server, b"3");
    for (row, says, sends) in [
        (
            "Move out of Loft (#0)",
            "Press Enter again to move out for good and end the home for everybody (+home/leave #0) — any",
            "+home/leave #0",
        ),
        (
            "guest: somebody who has left the game",
            "Press Enter again to send somebody who has left the game away",
            "+guest remove #11 home=#1",
        ),
        (
            "Move out of The Flat (#1)",
            "Press Enter again to move out for good (+home/leave #1)",
            "+home/leave #1",
        ),
    ] {
        go_to(&mut server, row);
        server.press(b"\r");
        assert_eq!(server.commands, [""; 0], "{row}");
        shows(&mut server, &[says]);
        server.press(b"\r\r\r");
        assert_eq!(server.commands, [sends]);
        server.pass(ANSWERED);
        server.commands.clear();
    }
    go_to(&mut server, "Admit a guest to The Flat (#1)");
    server.press(b"\r");
    server.press(b"Gil\r");
    assert_eq!(server.commands, ["+guest add home=#1 Gil"]);

    let mut server = RecordedServer::new();
    let loft = home(&mut server, 0);
    loft["can_admit_guest"] = json!(false);
    loft["admit_guest_blocked_text"] = json!("too many: guests per tenancy");
    desk(&mut server, b"3");
    go_to(&mut server, "Admit a guest to Loft (#0)");
    shows(&mut server, &["too many: guests per tenancy"]);
    server.press(b"\r\r");
    shows(&mut server, &["Squad & Ops"]);
}

#[test]
fn what_is_not_said_of_a_home_is_unknown_and_nobody_moves_out_blind() {
    let mut server = RecordedServer::new();
    without(home(&mut server, 0), "leaving_ends_it_for_all");
    without(home(&mut server, 1), "tenancy_id");
    frame(&mut server, HOME)["homes"]["rows"][2] = json!({ "tenancy_id": 3 });
    desk(&mut server, b"3");
    for (row, says) in [
        (
            "Move out of Loft (#0)",
            "The server did not say whether it ends the home for everybody.",
        ),
        (
            "Move out of The Flat (#unknown)",
            "The server did not say which one it is.",
        ),
        ("guest: Gale", "The server did not say which one it is."),
        (
            "Admit a guest to The Flat",
            "The server did not say which one it is.",
        ),
        (
            "Admit a guest to unknown (#3)",
            "The server did not say whether you can.",
        ),
    ] {
        go_to(&mut server, row);
        shows(&mut server, &[says]);
        server.press(b"\r\r");
        assert_eq!(server.commands, [""; 0], "{row}");
    }
    go_to(&mut server, "unknown (#3) [unknown]");
    let unknown = [
        "Tenants: unknown",
        "Funding: unknown",
        "Inspection: unknown",
        "Whether staff were asked to decide: unknown",
        "Guests: unknown",
    ];
    shows(&mut server, &unknown);
}

// ---- what a second press agrees to, and when it goes out ----

/// Rig 1 can go back and every design can be leased. The term of the rig ends ten seconds after the answer.
fn a_term_ends_soon(server: &mut RecordedServer) {
    let operations = frame(server, OPERATIONS);
    operations["now_utc"] = json!(1_000);
    let ends = operations["now_ic"].as_i64().unwrap() + 240;
    let rigs = &mut operations["rigs"];
    let row = &mut rigs["rows"][0];
    let term = row["term_ends_ic"].as_i64().unwrap() - row["leased_at_ic"].as_i64().unwrap();
    row["term_ends_ic"] = json!(ends);
    row["leased_at_ic"] = json!(ends - term);
    row["can_return"] = json!(true);
    row["return_terms"] = json!({
        "is_write_off": false, "restoration_minor": 0, "restoration_text": "0.00cr",
        "deposit_released_text": row["deposit_text"], "debt_minor": 0, "debt_text": "0.00cr",
    });
    for offer in rigs["lease_offers"].as_array_mut().unwrap() {
        offer["can_lease"] = json!(true);
    }
}

/// What the server says after the term. The sum is one fee of the sample.
fn the_term_has_ended(server: &mut RecordedServer) -> String {
    let operations = frame(server, OPERATIONS);
    operations["now_utc"] = json!(1_012);
    operations["now_ic"] = json!(operations["now_ic"].as_i64().unwrap() + 12 * 24);
    let row = &mut operations["rigs"]["rows"][0];
    row["past_term"] = json!(true);
    row["terms_due"] = json!(1);
    row["owed_minor"] = row["fee_minor"].clone();
    row["owed_text"] = row["fee_text"].clone();
    let owed = row["owed_text"].as_str().unwrap();
    format!("First Occator takes what you owe for rigs past their term: {owed} for rig 1")
}

const HAND_BACK: &str = "Hand rig 1 (OWP-TV-01) back";
const AGAIN: &str = "Press Enter again to";

#[test]
fn a_lease_and_a_return_wait_for_the_new_terms_when_the_term_of_a_rig_ends() {
    let ended = "The term of a rig has ended since this list was read.";
    let rigs = |server: &mut RecordedServer| {
        let asked = asked(server).into_iter();
        let field = json!(["active_fields", "open_fields", "rigs"]);
        asked
            .map(|ask| assert_eq!(ask, (OPERATIONS, field.clone())))
            .count()
    };
    let mut server = RecordedServer::new();
    a_term_ends_soon(&mut server);
    desk(&mut server, b"6");
    server.app.set_clock(|| 1_009);
    go_to(&mut server, HAND_BACK);
    server.press(b"\r");
    assert_eq!(server.commands, ["+tv/1 lease return"]);
    shows(
        &mut server,
        &[AGAIN, "5000.00cr of the deposit comes back."],
    );

    server.app.set_clock(|| 1_010);
    server.pass(ANSWERED);
    shows(&mut server, &[ended]);
    hides(&mut server, &[AGAIN]);
    server.press(b"\r\r");
    go_to(&mut server, "escort");
    shows(&mut server, &[ended]);
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+tv/1 lease return"]);
    assert_eq!(rigs(&mut server), 0);

    // Once, also when the read fails. The old terms do not come back.
    server.refusal = Some("Busy.");
    server.app.set_clock(|| 1_012);
    server.pass(ANSWERED * 4);
    assert_eq!(rigs(&mut server), 1);
    shows(&mut server, &[ended]);
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+tv/1 lease return"]);

    server.refusal = None;
    let settles = the_term_has_ended(&mut server);
    server.press(b"r");
    server.pass(ANSWERED);
    assert_eq!(rigs(&mut server), 1);
    shows(&mut server, &[&settles]);
    hides(&mut server, &[ended]);
    go_to(&mut server, HAND_BACK);
    shows(&mut server, &[&settles]);
    server.commands.clear();
    server.press(b"\r\r");
    assert_eq!(
        server.commands,
        ["+tv/1 lease return", "+tv/1 lease return go"]
    );
    server.pass(ANSWERED);
    assert_eq!(rigs(&mut server), 1);

    // It is late by one more whole term, and the sum grows. The term of the sample is seven real days.
    let term = frame(&mut server, OPERATIONS)["rigs"]["lease_offers"][0]["term_ic_days"].clone();
    assert_eq!(term, json!(7 * 24));
    server.app.set_clock(|| 1_009 + 7 * 86_400);
    server.pass(ANSWERED);
    hides(&mut server, &[ended]);
    assert_eq!(rigs(&mut server), 0);
    server.app.set_clock(|| 1_012 + 7 * 86_400);
    server.pass(ANSWERED);
    shows(&mut server, &[ended]);
    assert_eq!(rigs(&mut server), 1);
}

#[test]
fn a_lease_that_is_over_ends_no_term() {
    for (key, value) in [
        ("lease_ended", json!(true)),
        ("status", json!("forfeit")),
        ("past_term", Value::Null),
    ] {
        let mut server = RecordedServer::new();
        a_term_ends_soon(&mut server);
        rig(&mut server)[key] = value;
        desk(&mut server, b"6");
        server.app.set_clock(|| 1_012);
        server.pass(ANSWERED);
        assert_eq!(asked(&mut server), [], "{key}");
        go_to(&mut server, "escort");
        shows(&mut server, &["Enter: Lease it for"]);
    }
}

#[test]
fn other_terms_ask_for_a_second_press_again() {
    for (row, first, sends) in [
        ("escort", "+tv/lease escort", "+tv/lease escort go"),
        (HAND_BACK, "+tv/1 lease return", "+tv/1 lease return go"),
    ] {
        let mut server = RecordedServer::new();
        a_term_ends_soon(&mut server);
        desk(&mut server, b"6");
        go_to(&mut server, row);
        server.press(b"\r");
        shows(&mut server, &[AGAIN]);
        // The answer says no more than what Occator takes first.
        let settles = the_term_has_ended(&mut server);
        server.change(&["port.operations/rigs"]);
        server.pass(ANSWERED);
        shows(&mut server, &[&settles]);
        hides(&mut server, &[AGAIN]);
        server.press(b"\r");
        assert_eq!(server.commands, [first, first]);
        server.press(b"\r");
        assert_eq!(server.commands, [first, first, sends]);
    }
}

#[test]
fn a_first_press_runs_out_after_eight_seconds() {
    let mut server = RecordedServer::new();
    desk(&mut server, b"1");
    go_to(&mut server, "Leave party #0");
    server.press(b"\r");
    server.app.set_clock(|| 1_007);
    server.pass(ANSWERED);
    shows(&mut server, &[AGAIN]);
    server.app.set_clock(|| 1_008);
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    server.app.set_clock(|| 1_016);
    server.pass(ANSWERED);
    hides(&mut server, &[AGAIN]);
    server.press(b"\r\r");
    assert_eq!(server.commands, ["+party/leave 0"]);
}

/// The trouble of an earlier read says nothing of the one that follows the act.
#[test]
fn a_stale_failure_is_no_answer_to_the_next_purchase() {
    let mut server = RecordedServer::new();
    a_term_ends_soon(&mut server);
    desk(&mut server, b"6");
    go_to(&mut server, "prospector");
    server.refusal = Some("Busy.");
    server.press(b"r");
    server.pass(ANSWERED);
    let sent = ["+tv/lease", "+tv/lease go"];
    server.press(b"\r\r\r\r");
    assert_eq!(server.commands, sent);
    // The read that belongs to it fails too. Nobody waits any more.
    server.pass(ANSWERED);
    server.press(b"\r\r");
    assert_eq!(server.commands, [sent, sent].concat());
}

/// The answer to an earlier read comes while another tab is open, and the read after the act has not gone out.
#[test]
fn an_earlier_read_is_no_answer_to_an_act_while_another_tab_is_open() {
    for refusal in [None, Some("Busy.")] {
        let mut server = RecordedServer::new();
        a_term_ends_soon(&mut server);
        desk(&mut server, b"6");
        go_to(&mut server, "prospector");
        let latency = server.latency;
        server.latency = 2 * ANSWERED;
        server.refusal = refusal;
        server.press(b"r");
        server.pass(ANSWERED);
        server.press(b"\r\r1");
        let sent = ["+tv/lease", "+tv/lease go"];
        assert_eq!(server.commands, sent);
        server.pass(2 * ANSWERED);
        (server.latency, server.refusal) = (latency, None);
        server.press(b"j6");
        go_to(&mut server, "prospector");
        server.press(b"\r\r");
        assert_eq!(server.commands, sent);
        server.pass(ANSWERED);
        server.press(b"\r\r");
        assert_eq!(server.commands, [sent, sent].concat());
    }
}

#[test]
fn an_act_goes_out_once_through_a_change_of_the_tab() {
    let mut server = RecordedServer::new();
    a_term_ends_soon(&mut server);
    desk(&mut server, b"5");
    server.press(b"1");
    server.pass(ANSWERED);
    server.press(b"6");
    server.pass(ANSWERED);
    go_to(&mut server, "prospector");
    let sent = ["+tv/lease", "+tv/lease go"];
    // The player leaves before the list is asked for, and the other tab has been read.
    server.press(b"\r\r1");
    server.pass(ANSWERED);
    server.press(b"j6");
    go_to(&mut server, "prospector");
    server.press(b"\r\r");
    assert_eq!(server.commands, sent);
    server.pass(ANSWERED);
    server.press(b"\r\r");
    assert_eq!(server.commands, [sent, sent].concat());

    // An act of another tab does not wait for it.
    server.press(b"1");
    go_to(&mut server, "Leave party #0");
    server.pass(ANSWERED);
    server.press(b"\r\r");
    assert_eq!(server.commands.last().unwrap(), "+party/leave 0");
}
