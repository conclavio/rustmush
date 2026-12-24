//! The bay tab of the Exchange desk (doc 53 unit CL.35): its words against the file that all three clients
//! read, and its keys against the recorded server.

#![cfg(test)]

use serde_json::json;

use std::time::{Duration, Instant};

use super::super::super::desk::HeldKey;
use super::super::super::recorded_server::{ANSWERED, RecordedServer, sample};
use super::*;

/// The drawer on its Works tab, and from there the last of its rows.
const BAY: &[u8] = b"\x14\tjjjjjjjjj\r";

fn job(selector: &str, credits: i64) -> Value {
    let (kind, target) = selector.split_once(':').unwrap();
    json!({
        "selector": selector, "target": target, "text": format!("{kind} {target}"), "job": { "kind": kind },
        "needs_facility": "carrier bay", "cost_minor": credits * 100, "cost_text": format!("{credits}.00cr"),
        "part_minor": 0, "part_text": "0.00cr", "duration_ic_secs": 1800, "can_order": true,
        "order_blocked_text": null, "fits": null,
    })
}

fn hull(id: &str, name: &str, jobs: Vec<Value>) -> Value {
    json!({
        "hull_id": id, "hull_name": name, "right": { "kind": "title", "text": "title (everything)" },
        "facility": { "class": "workshop", "away": false, "multiplier_permille": 1000 },
        "facility_blocked_text": null, "condition": "operational", "needs_repair": !jobs.is_empty(),
        "sections": [{ "section": "hull", "condition": "intact", "points": 40, "points_max": 100 }],
        "components": [], "magazines": [], "last_order": null, "bale": null,
        "quote": { "jobs": jobs, "total": null, "draws": [], "bale_after": null, "berth_cost_minor": null },
        "can_order": true, "order_blocked_text": null, "can_cancel": false, "cancel_blocked_text": "none",
        "can_berth": false, "berth_blocked_text": "That hull is in the workshop already.",
        "stow_targets": null, "scrap": null, "bale_return": null,
    })
}

fn two_jobs() -> Vec<Value> {
    vec![
        job("unjam:turret.cannon", 15),
        job("rearm:turret.cannon", 30),
    ]
}

fn bay(server: &mut RecordedServer) -> &mut Value {
    &mut server.frames.get_mut(INDUSTRY_FEED).unwrap()["bay"]
}

fn open(rows: Vec<Value>) -> RecordedServer {
    let mut server = RecordedServer::new();
    *bay(&mut server) = json!({ "total": rows.len(), "truncated": false, "rows": rows });
    server.press(BAY);
    server.pass(ANSWERED);
    server.commands.clear();
    server
}

fn shows(server: &mut RecordedServer, texts: &[&str]) {
    let screen = server.screen();
    for text in texts {
        assert!(screen.contains(text), "{text:?} is not on\n{screen}");
    }
}

/// A line and its act as the file has them. The terminal takes two presses for every act, so it does not
/// say which of them the others take on one.
fn words(line: &BayLine) -> Vec<String> {
    let act = line.act.as_ref().map(|act| {
        let does = format!("{} -> {}", act.names, act.command);
        match &act.gate {
            Gate::Open => format!("  {does}"),
            Gate::Shut(why) => format!("  off: {does}: {why}"),
            Gate::NotOffered => panic!("{does} is not for the player"),
        }
    });
    std::iter::once(line.text.clone()).chain(act).collect()
}

#[test]
fn the_desk_says_the_same_as_the_other_clients() {
    let file = sample("../bay_desk_words.json");
    let cases = file["cases"].as_array().unwrap();
    assert!(cases.len() > 5);
    let ours = sample("port_industry_bay.json")["bay"]["rows"][0].take();
    for case in cases {
        let row = if case["row"].is_null() {
            &ours
        } else {
            &case["row"]
        };
        let mut said = vec![hull_title(row)];
        for group in bay_desk(row) {
            said.push(format!("== {}", group.title));
            said.extend(group.lines.iter().flat_map(words));
        }
        let expected: Vec<String> = serde_json::from_value(case["words"].clone()).unwrap();
        let expected: Vec<String> = expected
            .iter()
            .map(|line| line.replace(" (one press)", ""))
            .collect();
        assert_eq!(said, expected, "{}", case["name"]);
    }
}

/// The done test of CL.35: the tab sends no command. B-529: whole structure is no whole ship.
#[test]
fn the_works_tab_opens_the_bay_and_asks_for_its_section_once() {
    let mut server = open(vec![hull("#77", "Phoenix", two_jobs())]);
    let asked = server.asked.iter().filter(|r| r.feed == INDUSTRY_FEED);
    let asked: Vec<_> = asked.map(|r| r.params.clone()).collect();
    assert_eq!(asked, [json!({ "sections": ["bay"] })]);
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "Ship Bay: Phoenix (#77)",
            "Condition: operational, needs repair.",
        ],
    );
    let sections = &sections(&hull("#77", "Phoenix", Vec::new())).lines;
    assert_eq!(sections[0].text, "hull: intact, 40/100 points");
}

#[test]
fn one_of_two_jobs_on_one_mount_is_ordered_on_the_second_press_and_once() {
    let mut server = open(vec![hull("#77", "Phoenix", two_jobs())]);
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &[
            "Press Enter again to order unjam turret.cannon for 15.00cr, in 0h30 IC time (+bay/order #77=unjam:turret.cannon)",
        ],
    );
    server.press(b"\r");
    assert_eq!(server.commands, ["+bay/order #77=unjam:turret.cannon"]);
    // Nothing more goes out until the bay was read again, from no row.
    shows(&mut server, &["Sent, waiting for the game."]);
    server.press(b"j\r\r");
    assert_eq!(server.commands.len(), 1);
}

/// One long press is no second press.
#[test]
fn a_key_that_is_held_down_orders_nothing() {
    let mut server = open(vec![hull("#77", "Phoenix", two_jobs())]);
    server.hold(b"\r\r\r\r");
    assert_eq!(server.commands, [""; 0]);
    shows(&mut server, &["Press Enter again to order"]);
    server.press(b"\r");
    assert_eq!(server.commands, ["+bay/order #77=unjam:turret.cannon"]);
}

/// A keyboard waits before a key that is held down comes again: 660 ms is the longest of the usual settings.
#[test]
fn the_first_repeat_of_a_held_key_is_the_same_press() {
    let mut key = HeldKey::default();
    let mut now = Instant::now();
    assert!(!key.repeats(now));
    key.press(now);
    now += Duration::from_millis(660);
    for _ in 0..50 {
        assert!(key.repeats(now));
        now += Duration::from_millis(30);
    }
    now += Duration::from_millis(500);
    assert!(!key.repeats(now));
}

/// The key that sent an order is still down when the answer comes, and then another act has its row.
#[test]
fn a_key_that_is_held_down_does_not_do_what_comes_into_its_row() {
    let mut server = open(vec![hull("#77", "Phoenix", two_jobs())]);
    server.press(b"\r\r");
    let mut ordered = hull("#77", "Phoenix", Vec::new());
    ordered["last_order"] = json!({
        "seq": 1, "status": "open", "facility_class": "workshop", "fee_minor": 1500, "fee_text": "15.00cr",
        "remaining_ic_secs": 1800, "paused_remaining_ic_secs": null, "note": null, "jobs": [],
    });
    ordered["can_cancel"] = json!(true);
    bay(&mut server)["rows"] = json!([ordered]);
    server.pass(ANSWERED);
    server.hold(b"\r\r\r\r");
    assert_eq!(server.commands, ["+bay/order #77=unjam:turret.cannon"]);
    // Another key says that it was let go.
    server.press(b"kj\r\r");
    let last = server.commands.last().unwrap();
    assert_eq!(last, "+bay/cancel #77");
}

#[test]
fn a_price_that_has_changed_under_the_first_press_asks_anew() {
    let mut server = open(vec![hull("#77", "Phoenix", two_jobs())]);
    server.press(b"\r");
    let dearer = vec![job("unjam:turret.cannon", 900)];
    bay(&mut server)["rows"] = json!([hull("#77", "Phoenix", dearer)]);
    server.change(&["port.industry/bay"]);
    server.pass(ANSWERED);
    server.press(b"\r");
    assert_eq!(server.commands, [""; 0]);
    shows(
        &mut server,
        &["Press Enter again to order unjam turret.cannon for 900.00cr"],
    );
}

#[test]
fn a_shut_gate_says_why_in_the_words_of_the_command() {
    let why = "The work draws 10 ammo_he_105 from the carrier's hold, which carries 4.";
    let mut rearm = job("rearm:turret.cannon", 30);
    rearm["can_order"] = json!(false);
    rearm["order_blocked_text"] = json!(why);
    let mut server = open(vec![hull("#77", "Phoenix", vec![rearm])]);
    shows(&mut server, &[&format!("Order rearm turret.cannon: {why}")]);
    server.press(b"\r\r");
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn enter_on_another_hull_asks_for_her_whole_row_and_a_cut_list_says_so() {
    let other = hull("#12", "Dunnage", two_jobs());
    let mut server = open(vec![hull("#77", "Phoenix", Vec::new()), other.clone()]);
    bay(&mut server)["total"] = json!(5);
    bay(&mut server)["truncated"] = json!(true);
    let mut hers = server.frames[INDUSTRY_FEED].clone();
    hers["bay"] = json!({ "rows": [other], "total": 1, "truncated": false });
    server.named.insert("hull_id", hers);
    server.press(b"rj");
    server.pass(ANSWERED);
    shows(
        &mut server,
        &[
            "Hulls in the bays",
            "> Dunnage (#12): operational, needs repair",
            "3 more not shown.",
            "Enter: Show her bay",
        ],
    );
    server.press(b"\r");
    server.pass(ANSWERED);
    let last = server.asked.last().unwrap();
    assert_eq!(
        last.params,
        json!({ "sections": ["bay"], "hull_id": "#12" })
    );
    shows(&mut server, &["Ship Bay: Dunnage (#12)"]);
    assert_eq!(server.commands, [""; 0]);
}

#[test]
fn a_lost_answer_is_no_empty_bay() {
    let mut server = RecordedServer::new();
    server.refusal = Some("You're doing that too fast.");
    server.press(BAY);
    server.pass(ANSWERED);
    shows(&mut server, &["too fast. Press r to ask again."]);
    server.refusal = None;
    for (rows, says) in [
        (json!([]), "No ship and no rig of yours is here."),
        (Value::Null, UNKNOWN_LIST),
    ] {
        bay(&mut server)["rows"] = rows;
        server.press(b"r");
        server.pass(ANSWERED);
        shows(&mut server, &[says]);
    }
}

/// The rigs that stand in the room are in the list, and no hint tells of a walk.
#[test]
fn another_room_asks_for_the_bay_again() {
    let mut server = open(vec![hull("#77", "Phoenix", Vec::new())]);
    let room = |id: &str| {
        let room = json!({ "id": id, "name": "Dock", "desc": [], "exits": [], "contents": [], "ambient": {} });
        mush_proto::OutputEvent::Room(serde_json::from_value(room).unwrap())
    };
    server.deliver(&room("#50"));
    server.pass(ANSWERED);
    server.asked.clear();
    server.deliver(&room("#51"));
    server.pass(ANSWERED);
    let asked = server.asked.iter().filter(|r| r.feed == INDUSTRY_FEED);
    assert_eq!(asked.count(), 1);
}
