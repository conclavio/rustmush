//! **The people of `port.fleet`, held to their commands** (doc 53 unit CL.25): the rows of the gate
//! table for a passenger, a captive and the reader's own condition, and whom a change of a fare is
//! told to. Who may know of a captive is tested beside the section.
//!
//! **Seeds**: the crew records of those who are held, which a field writes, and a carrier that is in
//! no port.

use super::passengers::{acceptance, at_stickney, pump};
use super::port_feed_samples::port_sample::hold_sample;
use super::*;
use serde_json::{Value, json};
use tacsim::field::crew::{CREW_FORMAT, CrewRecord, hold_for_tests};
use tacsim::field::{CrewCondition, CrewLocation};
use tacsim::port_fleet_feed::PORT_FLEET_FEED;

/// Every gate: its section, its act, the command behind it, and the key whose value goes after that.
const GATES: [(&str, &str, &str, &str); 4] = [
    ("passengers", "board", "+passage/board", "npc_id"),
    ("passengers", "cancel", "+passage/cancel", "npc_id"),
    ("captives", "release", "+ship/release", "person_id"),
    ("crew_status", "extract", "+sortie/extract", ""),
];

/// The sections that are held here.
const SECTIONS: [&str; 3] = ["passengers", "captives", "crew_status"];

/// The commands that `frame` speaks of, each with the line that would refuse it. A gate that is in no
/// row of the table fails here, and so does one whose reason does not go with its answer.
fn offers(frame: &Value) -> Vec<(String, Option<String>)> {
    let mut offers = Vec::new();
    for section in SECTIONS {
        let own = [frame[section].clone()];
        let objects = match frame[section]["rows"].as_array() {
            Some(rows) => &rows[..],
            None => &own,
        };
        for object in objects {
            let Some(fields) = object.as_object() else {
                continue;
            };
            let gates = GATES.iter().filter(|(of, ..)| *of == section);
            let named = |key: &&String| key.starts_with("can_") || key.starts_with("may_");
            assert_eq!(
                fields.keys().filter(named).count(),
                gates.clone().count(),
                "a gate is in no row of the table: {object}"
            );
            for (_, act, command, key) in gates {
                let can = object[format!("can_{act}")].as_bool().expect("a gate");
                let blocked = object[format!("{act}_blocked_text")].as_str();
                assert_eq!(can, blocked.is_none(), "{act}: {object}");
                let whom = object[*key].as_str().unwrap_or_default();
                let line = format!("{command} {whom}");
                offers.push((line.trim().to_owned(), blocked.map(str::to_owned)));
            }
        }
    }
    offers
}

fn pull(rig: &mut Rig, who: ObjId) -> Value {
    let args = json!({ "sections": SECTIONS, "include_completed_passengers": true });
    support::pull_feed(&mut rig.tw, who, PORT_FLEET_FEED, args)
}

/// The line with which `line` is refused to `who`, if it is.
pub(super) fn refusal(rig: &mut Rig, who: ObjId, line: &str) -> Option<String> {
    let events = rig.tw.run(who, line);
    events.iter().find_map(|(_, event)| match event {
        OutputEvent::Sys(text) => text
            .spans()
            .iter()
            .any(|span| span.tag.as_deref() == Some("error"))
            .then(|| text.to_plain_text()),
        _ => None,
    })
}

/// **Every act that `who`'s frame says no to is refused with the text beside it**, and changes nothing.
/// Answers the frame, and for each act whether it is offered.
fn agree(rig: &mut Rig, who: ObjId) -> (Value, Vec<bool>) {
    let shown = pull(rig, who);
    let offers = offers(&shown);
    for (command, blocked) in &offers {
        if blocked.is_some() {
            assert_eq!(&refusal(rig, who, command), blocked, "{command}");
        }
    }
    assert_eq!(pull(rig, who), shown, "a refusal changed something");
    let offered = offers.iter().map(|(_, blocked)| blocked.is_none());
    (shown, offered.collect())
}

/// Do the act of `command` that `who`'s frame offers, and land what it stages.
fn take(rig: &mut Rig, who: ObjId, command: &str) {
    let offers = offers(&pull(rig, who));
    let (line, blocked) = offers
        .into_iter()
        .find(|(line, _)| line.starts_with(command))
        .unwrap_or_else(|| panic!("no {command}"));
    assert_eq!(blocked, None, "{line}");
    assert_eq!(refusal(rig, who, &line), None, "{line}");
    let queued = drain(&mut rig.tw);
    land_all(rig, &queued);
}

fn held(who: ObjId, carrier: ObjId, captor: ObjId, since_ic: i64) -> CrewRecord {
    CrewRecord {
        format: CREW_FORMAT,
        character: who,
        location: CrewLocation::Captured {
            carrier,
            captor,
            since_ic,
        },
        condition: CrewCondition::Fit,
        at_ic: since_ic,
        organizer: None,
        extraction: None,
        treatment: None,
        resolve_permille: None,
    }
}

/// **Every gate of a passenger, a captive and the reader's own condition is the answer of its
/// command** (doc 53c §3): what it says no to is refused in the same words, and what it offers is
/// taken.
#[test]
fn port_feed_gates_match_the_commands() {
    let (mut rig, captain, row, npc) = at_stickney();

    // ---- A passenger, from the captain's word to the end of it ----
    let (quote, _) = command(&mut rig, captain, &format!("+passage/offer #{}=350", npc.0));
    let (_, queued) = command(&mut rig, captain, &acceptance(&quote));
    land_all(&mut rig, &queued);
    // The last is the captain's own extraction, whom nobody holds.
    assert_eq!(agree(&mut rig, captain).1, [false, true, false]);
    pump(&mut rig, 4);
    assert_eq!(agree(&mut rig, captain).1, [true, true, false]);
    take(&mut rig, captain, "+passage/board");
    pump(&mut rig, 2);
    assert_eq!(agree(&mut rig, captain).1, [false, true, false]);
    take(&mut rig, captain, "+passage/cancel");
    let (frame, offered) = agree(&mut rig, captain);
    assert_eq!(frame["passengers"]["rows"][0]["phase"], "canceled");
    assert_eq!(offered, [false; 3]);

    // ---- Captives: aboard her ship, which is in port, and aboard one that is not ----
    let ship = ObjId(row.hull);
    let [ash, birch, cedar, other, stranger] =
        ["Ash", "Birch", "Cedar", "Other", "Stranger"].map(|name| rig.tw.spawn_player(name));
    let w = rig.tw.world_mut();
    let away = w.create(mush_core::ObjKind::Thing, "Red Moth", GOD, None);
    let away = away.expect("a carrier");
    let raider = w.create(mush_core::ObjKind::Npc, "Yara", GOD, None);
    let raider = raider.expect("a raider's pilot");
    let since = w.world_ic_now().at - 7_200;
    hold_for_tests(w, held(ash, ship, captain, since));
    hold_for_tests(w, held(birch, away, captain, since));
    // Taken by somebody else and put aboard the captain's ship.
    hold_for_tests(w, held(cedar, ship, other, since));
    hold_for_tests(
        w,
        CrewRecord {
            resolve_permille: Some(400),
            ..held(raider, away, captain, since)
        },
    );
    let (frame, _) = agree(&mut rig, captain);
    let row = |who: ObjId| {
        let rows = frame["captives"]["rows"].as_array().expect("captives");
        let row = rows.iter().find(|row| row["person_id"] == who.to_string());
        row.cloned().unwrap_or_else(|| panic!("no {who}: {frame}"))
    };
    for (who, can, to) in [
        (ash, true, json!("port")),
        (birch, true, json!("carrier")),
        (cedar, true, json!("port")),
        (raider, false, Value::Null),
    ] {
        let row = row(who);
        assert_eq!(
            (&row["can_release"], &row["released_to"]["kind"]),
            (&json!(can), &to)
        );
    }
    assert_eq!(row(ash)["released_to"]["port"], "stickney_port");
    let asked = json!({ "sections": ["captives"] });
    let sample = support::pull_feed(&mut rig.tw, captain, PORT_FLEET_FEED, asked);
    hold_sample("port_fleet_captives.json", &sample, &["/captives/rows"]).expect("the sample");
    for (who, total) in [(other, 1), (stranger, 0)] {
        let (frame, _) = agree(&mut rig, who);
        assert_eq!(frame["captives"]["total"], total, "{frame}");
    }

    // Before the bound a captive may not ask to be lifted out, and past it they may, once.
    let (frame, offered) = agree(&mut rig, ash);
    assert_eq!(
        (&frame["captives"], &offered[..]),
        (&Value::Null, &[false][..])
    );
    assert_eq!(agree(&mut rig, birch).1, [false]);
    let bound = i64::from(TacsimConfig::default().field.captive_bound_s);
    let long_held = held(birch, away, captain, since - bound);
    hold_for_tests(rig.tw.world_mut(), long_held);
    assert_eq!(agree(&mut rig, birch).1, [true]);
    take(&mut rig, birch, "+sortie/extract");
    assert_eq!(agree(&mut rig, birch).1, [false]);

    // Let go in port, one stands in it.
    take(&mut rig, captain, &format!("+ship/release {ash}"));
    let (frame, _) = agree(&mut rig, ash);
    assert_eq!(frame["crew_status"]["location"]["port"], "stickney_port");
    assert_eq!(agree(&mut rig, captain).0["captives"]["total"], 3);

    // The files that the clients are tested against have no gate that is not held here.
    let samples =
        std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../../web/src/lib/fixtures/port");
    for name in [
        "port_fleet.json",
        "port_fleet_held.json",
        "port_fleet_captives.json",
    ] {
        let text = std::fs::read_to_string(samples.join(name)).expect("the sample");
        let sample: Value = serde_json::from_str(&text).expect("json");
        assert!(!offers(&sample).is_empty(), "{name}");
    }
}

/// How often `panel.changed` has told each player who is on that their `section` changed.
pub(super) fn told(rig: &mut Rig, section: &str) -> BTreeMap<ObjId, u64> {
    let people: Vec<ObjId> = rig.tw.world().connected().collect();
    for who in people {
        // A new connection brings a frame with the numbers as they stand.
        rig.tw.connect(who);
    }
    let now = rig.tw.world().now().saturating_add(2);
    rig.tw.set_now(now);
    let mut out = mush_core::Outbox::new();
    let engine = rig.tw.engine_mut();
    mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
    let frames = out.events().iter();
    let numbers = frames.filter_map(|(audience, event)| match (audience, event) {
        (Audience::Actor(who), OutputEvent::Panel { feed, data, .. })
            if feed.as_str() == "panel.changed" =>
        {
            Some((*who, data["revisions"][section].as_u64()?))
        }
        _ => None,
    });
    numbers.collect()
}

/// **What the economy does with a fare is told to the captain and to nobody else** (doc 53c §4): when
/// it is held for the passage, and when it is paid. The booking itself does not change then.
#[test]
fn a_fare_is_told_to_its_captain() {
    let (mut rig, captain, row, npc) = at_stickney();
    let _ = pilot(&mut rig, "Stranger", 202);
    let flag = |rig: &mut Rig, flag: &str| {
        let frame = pull(rig, captain);
        frame["passengers"]["rows"][0][flag]
            .as_bool()
            .expect("a flag")
    };
    let alone = |rig: &mut Rig| {
        let told = told(rig, "port.fleet/passengers");
        let people: Vec<ObjId> = told.keys().copied().collect();
        assert_eq!(people, [captain], "{told:?}");
        told[&captain]
    };

    let (quote, _) = command(&mut rig, captain, &format!("+passage/offer #{}=350", npc.0));
    let (_, queued) = command(&mut rig, captain, &acceptance(&quote));
    land_all(&mut rig, &queued);
    let accepted = alone(&mut rig);
    assert!(!flag(&mut rig, "fare_reserved"));
    pump(&mut rig, 4);
    assert!(flag(&mut rig, "fare_reserved"));
    let reserved = alone(&mut rig);
    assert!(reserved > accepted, "{reserved}, after {accepted}");

    take(&mut rig, captain, "+passage/board");
    pump(&mut rig, 2);
    passengers::captain_boards_at_stickney(&mut rig, captain);
    let ticket = file_and_launch(&mut rig, captain, ObjId(row.hull), "+ship/undock ceres");
    passengers::arrive(&mut rig, &ticket, "ceres_port");
    let arrived = alone(&mut rig);
    assert!(!flag(&mut rig, "paid"));
    for _ in 0..8 {
        survey_sweep(&mut rig);
    }
    assert!(flag(&mut rig, "paid"));
    let paid = alone(&mut rig);
    assert!(paid > arrived, "{paid}, after {arrived}");
}
