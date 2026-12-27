//! What the tour tells a player to do next, from the fit-out to the pad and home, by the words of the shipped quests. The
//! twin of the web is `preflightAndPad.test.ts`.

#![cfg(test)]

use serde_json::{Value, json};

use super::super::action_bar::{
    ActionBarContext, ActionBarInput, ActionSlotCommand, ContextActionBar,
};
use super::super::passage::Passages;
use super::super::quests::{
    GUIDED_TOUR_KEYS, GuidedTourStepStatus, MINING_SITES, QuestStowageTelemetry, QuestsSnapshot,
    parse_frame,
};

pub(in crate::tui) const FIT_OUT: &str = "quest.guide_08_preflight";
pub(in crate::tui) const MINING: &str = "quest.guide_06_surface_mining";
pub(in crate::tui) const STEPS: [&str; 4] = [
    "get_license",
    "lease_rig",
    "buy_provisions",
    "buy_propellant",
];
pub(in crate::tui) const SCANNED: &[&str] = &["scan_landing_site"];
const SOUNDED: &[&str] = &["scan_landing_site", "sound_mineral_pocket"];
const MINED: &[&str] = &[
    "scan_landing_site",
    "sound_mineral_pocket",
    "mine_carbon_ore",
];

/// The quest as the server sends it, with the steps of `done` met.
pub(in crate::tui) fn told(entry: &str, done: &[&str]) -> Value {
    let pack = include_str!("../../../../tacsim/content/quests/guided_onboarding.json");
    let pack: Value = serde_json::from_str(pack).expect("the shipped pack");
    let mut quest = pack["entries"][entry]["def"].clone();
    quest["key"] = json!(format!("tacsim.quests.guided_onboarding/{entry}"));
    let mut next = Value::Null;
    for step in quest["checkpoints"].as_array_mut().expect("steps") {
        let met = done.contains(&step["id"].as_str().expect("an id"));
        step["live_ready"] = json!(met);
        if !met && next.is_null() {
            next = step.clone();
        }
    }
    quest["next_step"] = next["title"].clone();
    quest["next_room_entry"] = next["room_entry"].clone();
    // On a pad the server lets a step be recorded aboard, and that must not hide the next act.
    quest["can_check_now"] = json!(entry == MINING && !done.is_empty());
    json!({ "schema": 1, "active": [quest] })
}

fn room(state: Option<&str>) -> Value {
    let rigs = state.map(|state| vec![json!({ "slot": 1, "state": state })]);
    json!({ "docked": true, "settled_pad": true, "rigs": rigs.unwrap_or_default() })
}

fn on_pad(done: &[&str], room: &Value, site: Option<Value>) -> QuestsSnapshot {
    let mut snap = parse_frame(&told(MINING, done));
    snap.observe_ship(|ship| ship.observe_room(true, Some(room)));
    if let Some(site) = site {
        let family = snap.pad_family(None);
        snap.observe_ship(|ship| ship.observe_site(&site, family.as_deref()));
    }
    snap
}

/// A `site.map` with rig 1 at cell (100, 100), and a row for each reading: target, meters from the rig, grade. The `m` of
/// a row counts from the pad, as in the view of the whole site.
pub(in crate::tui) fn map(readings: &[(&str, i64, &str)], act: Option<&str>) -> Value {
    let rows = readings.iter().map(|(target, m, grade)| {
        json!({ "target": target, "m": 5_000, "grade": grade, "family": "carbon", "cell": [100 + m / 10, 100] })
    });
    json!({ "site": {
        "family_word": "carbon", "readings": rows.collect::<Vec<_>>(),
        "rigs": [{ "slot": 1, "cell": [100, 100], "doing": act.map(|kind| json!({ "kind": kind, "started_ic": 0, "due_ic": 9 })) }],
    }})
}

fn hold() -> QuestStowageTelemetry {
    QuestStowageTelemetry {
        propellant_kg: 9_000,
        provisions_days: 9,
        passages: Passages::hops(9_000, 9),
        ..Default::default()
    }
}

#[test]
fn each_line_of_the_rule_has_its_act() {
    let site = |readings: &[(&str, i64, &str)]| Some(map(readings, None));
    let two = json!({ "docked": true, "settled_pad": true, "rigs": [
        { "slot": 1, "state": "bay" }, { "slot": 2, "state": "parked" }] });
    let (bay, out) = (room(Some("bay")), room(Some("out")));
    let cases = [
        (
            on_pad(&[], &room(None), None),
            "Fly Home for a Rig",
            "+ship/plan ceres",
        ),
        (on_pad(MINED, &out, None), "Recover Rig", "+tv/1 recover go"),
        (on_pad(MINED, &two, None), "Recover Rig", "+tv/2 recover go"),
        (on_pad(MINED, &bay, None), "Fly Home", "+ship/plan ceres"),
        (on_pad(&[], &bay, None), "Launch and Scan", "+tv/1 scan go"),
        (on_pad(&[], &out, None), "Scan Site", "+tv/1 scan go"),
        (
            on_pad(
                SCANNED,
                &out,
                site(&[
                    ("C-N", 0, "barren"),
                    ("C-NE", 330, "lean"),
                    ("C-NW", 640, "rich"),
                ]),
            ),
            "Drive to Carbon",
            "+tv/1 drive C-NW go",
        ),
        (
            on_pad(
                SCANNED,
                &out,
                site(&[("C-N", 40, "fair"), ("C-NW", 330, "fair")]),
            ),
            "Sound Pockets",
            "+tv/1 sound go",
        ),
        (
            on_pad(SCANNED, &out, site(&[("C-N", 40, "barren")])),
            "Drive On and Scan",
            "+tv/1 drive ne 300 go",
        ),
        (
            on_pad(
                SOUNDED,
                &out,
                site(&[
                    ("C-N", 0, "rich"),
                    ("C118", 90, "rich"),
                    ("C117", 20, "lean"),
                ]),
            ),
            "Drive to C117",
            "+tv/1 drive C117 go",
        ),
        (
            on_pad(SOUNDED, &out, site(&[("C117", 10, "lean")])),
            "Mine Carbon",
            "+tv/1 mine carbon 1 go",
        ),
        (
            on_pad(
                SOUNDED,
                &out,
                site(&[("C-N", 0, "rich"), ("C117", 0, "barren")]),
            ),
            "Drive On and Sound",
            "+tv/1 drive ne 300 go",
        ),
        (
            on_pad(SCANNED, &out, None),
            "Sound Pockets",
            "+tv/1 sound go",
        ),
    ];
    for (snap, label, command) in cases {
        let quest = &snap.active[0];
        let act = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
            quest,
            Some(&hold()),
            Some("ahuna"),
        );
        let act = act.map(|act| (act.label, act.command));
        assert_eq!(act, Some((label.to_owned(), command.to_owned())));
        let step = snap.pad_step(None).expect(label);
        let deck = snap.active_ship_target_compartment_for_location(None, None, true);
        assert_eq!(
            deck,
            Some(if command.starts_with("+ship") {
                "bridge"
            } else {
                "bay"
            }),
            "{label}"
        );
        let to = snap.active_destination_port(None).map(|it| it.port_id);
        let mined = snap
            .surface_mining_status(None)
            .is_some_and(|it| it.mine_done);
        assert_eq!(to, mined.then(|| "ceres".to_owned()), "{label}");
        let hint = snap
            .surface_mining_status(None)
            .expect("the quest")
            .prep_hint_line();
        assert!(!hint.contains("lease"), "{label}: {hint}");
        for (context, crew, sim, cargo) in [
            (ActionBarContext::ShipDeck, false, false, false),
            (ActionBarContext::ShipDeck, true, false, false),
            (ActionBarContext::ShipDeck, false, true, false),
            (ActionBarContext::ShipDeck, false, false, true),
            (ActionBarContext::SpaceHelm, false, false, false),
            (ActionBarContext::SurfaceRig, false, false, false),
        ] {
            let bar = ContextActionBar::build(&ActionBarInput {
                context: Some(context),
                on_pad: true,
                pad: Some(&step),
                low_supplies: true,
                has_local_payday: true,
                in_crew: crew,
                in_engineering: sim,
                in_hold: cargo,
                rig_slot: 1,
                ..Default::default()
            });
            let bar = bar.expect("a bar");
            assert_eq!(
                bar.slots[0].command,
                ActionSlotCommand::Prefill(command.to_owned())
            );
            assert_eq!(bar.slots[0].label, label);
            for slot in &bar.slots {
                let leaves = ActionSlotCommand::Prefill("+ship/leave".to_owned());
                assert_ne!(slot.command, leaves, "{context:?}: {}", slot.label);
                let word = slot.label.to_ascii_lowercase();
                assert!(
                    !word.contains("ashore") && !word.contains("refuel"),
                    "{word}"
                );
            }
            if context == ActionBarContext::ShipDeck {
                assert_eq!(bar.slots[6].label, "Rig Bay");
            }
        }
    }
}

#[test]
fn without_a_quest_a_pad_has_no_market_either() {
    let bar = |on_pad: bool| {
        let bar = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::ShipDeck),
            on_pad,
            low_supplies: true,
            ..Default::default()
        });
        bar.expect("a bar").slots[0].label.clone()
    };
    assert_eq!([bar(false), bar(true)], ["Refuel Ashore", "Take Helm"]);
}

#[test]
fn a_rig_at_work_is_shown_and_nothing_is_offered() {
    for (done, again) in [(SCANNED, "Scan Site"), (SOUNDED, "Sound Pockets")] {
        let mut snap = on_pad(done, &room(Some("out")), Some(map(&[], Some("drive"))));
        let step = snap.pad_step(None).expect("a step");
        assert_eq!(
            (step.command, step.line.as_str()),
            (None, "Rig 1: Driving.")
        );
        assert_eq!(QuestsSnapshot::suggested_action_for(&snap.active[0]), None);
        // It has driven on, so it looks again. When that shows nothing, it drives on.
        let idle = json!({ "rig": { "slot": 1, "state": "out" } });
        snap.observe_ship(|ship| ship.observe_rig_status(&idle));
        assert_eq!(snap.pad_step(None).expect("a step").label, again);
        for act in [Some("scan"), None] {
            snap.observe_ship(|ship| ship.observe_site(&map(&[], act), Some("carbon")));
        }
        assert!(
            snap.pad_step(None)
                .expect("a step")
                .label
                .starts_with("Drive On")
        );
    }
}

#[test]
fn she_does_not_lift_while_any_rig_works() {
    let bay = json!({ "docked": true, "settled_pad": true, "rigs": [
        { "slot": 1, "state": "bay" }, { "slot": 2, "state": "bay" }] });
    let mut snap = on_pad(MINED, &bay, None);
    for (doing, label, line) in [
        (
            json!({ "kind": "unload", "started_ic": 0, "due_ic": 600 }),
            "",
            "Rig 2: Unloading into the hold.",
        ),
        (Value::Null, "Fly Home", ""),
    ] {
        let rig = json!({ "rig": { "slot": 2, "state": "bay", "doing": doing } });
        snap.observe_ship(|ship| ship.observe_rig_status(&rig));
        let step = snap.pad_step(None).expect("a step");
        assert_eq!((step.label.as_str(), step.line.as_str()), (label, line));
    }
}

#[test]
fn nothing_is_said_of_rigs_that_nobody_named() {
    let unnamed = json!({ "docked": true, "settled_pad": true });
    let mut snap = on_pad(&[], &unnamed, None);
    assert_eq!(snap.pad_step(None).expect("a step").label, "Scan Site");
    assert!(!snap.ship.has_no_rig());
    snap.observe_ship(|ship| ship.observe_room(true, Some(&room(None))));
    assert!(snap.ship.has_no_rig());
    let line = "No rig aboard. Lease one in the Exchange Hall at Ceres.";
    assert_eq!(snap.pad_step(None).expect("a step").line, line);
    // Ashore nobody says, so an empty bay is not remembered.
    snap.observe_ship(|ship| ship.observe_room(false, None));
    assert!(!snap.ship.has_no_rig());
    // A map of another ore is none.
    let mut snap = on_pad(SCANNED, &room(Some("out")), None);
    let mut metals = map(&[("C117", 0, "rich")], None);
    metals["site"]["family_word"] = json!("metals");
    snap.observe_ship(|ship| ship.observe_site(&metals, Some("carbon")));
    assert!(snap.ship.needs_map());
}

#[test]
fn the_ship_goes_to_the_site_of_the_quest_and_home() {
    let at = |aboard: bool, room: Value, done: &[&str]| {
        let mut snap = parse_frame(&told(MINING, done));
        snap.observe_ship(|ship| ship.observe_room(aboard, Some(&room)));
        let to = snap.active_destination_port(None).map(|it| it.port_id);
        let act = QuestsSnapshot::suggested_action_for(&snap.active[0]);
        (to, act.map(|act| act.command))
    };
    let some = |text: &str| Some(text.to_owned());
    let berth = json!({ "docked": true, "settled_pad": false });
    let way = json!({ "docked": false, "settled_pad": false });
    let ahuna = (some("ahuna"), some("+ship/plan ahuna"));
    assert_eq!(at(true, berth.clone(), &[]), ahuna);
    assert_eq!(at(false, berth, &[]), ahuna);
    assert_eq!(at(true, way.clone(), &[]), (None, None));
    assert_eq!(at(true, way, MINED).0, some("ceres"));
    assert_eq!(at(true, room(Some("bay")), &[]).0, None);
    // A quest that names no site means the Commons, as those from before version 7 do.
    let mut old = told(MINING, &[]);
    for step in old["active"][0]["checkpoints"]
        .as_array_mut()
        .expect("steps")
    {
        step["instructions"] = json!("Go to a landing site. +ship/plan ceres takes you home.");
    }
    let to = parse_frame(&old).active_destination_port(None);
    assert_eq!(to.expect("a site").port_id, "commons");
}

#[test]
fn the_sites_are_those_of_the_server() {
    let reference = include_str!("../../../../../web/src/lib/tacsim/reference.json");
    let reference: Value = serde_json::from_str(reference).expect("the reference");
    let ports = reference["ports"].as_object().expect("ports");
    let mut sites: Vec<_> = ports
        .iter()
        .filter(|(_, port)| !port["site"].is_null())
        .collect();
    sites.sort_by_key(|(id, _)| *id);
    let mut known = MINING_SITES.to_vec();
    known.sort_unstable();
    assert_eq!(
        sites.iter().map(|(id, _)| id.as_str()).collect::<Vec<_>>(),
        known
    );
}

#[test]
fn an_empty_bay_is_a_warning_before_the_flight_and_does_not_hold_her() {
    let check = |rigs: Value, aboard: bool| {
        let mut snap = parse_frame(&told(MINING, &[]));
        let room = json!({ "docked": true, "rigs": rigs });
        snap.observe_ship(|ship| ship.observe_room(aboard, Some(&room)));
        QuestsSnapshot::preflight_readiness_line_for_port(&snap.active[0], &hold(), Some("ceres"))
            .expect("a check")
    };
    let warning = "No rig in your bay. There is nothing to do at a landing site without one.";
    let (line, stocked) = check(json!([]), true);
    assert!(
        line.contains("Ahuna Flank") && line.ends_with(warning) && stocked,
        "{line}"
    );
    assert!(
        !check(json!([{ "slot": 1, "state": "bay" }]), true)
            .0
            .contains(warning)
    );
    assert!(!check(Value::Null, true).0.contains(warning));
}

#[test]
fn the_fit_out_has_a_next_act_and_a_room_for_each_step() {
    let wants = [
        ("+license/buy", "room.c07_exchange"),
        ("+tv/lease", "room.c07_exchange"),
        ("+market/list", "room.c08_chandlery"),
        ("+market/list", "room.c07_exchange"),
    ];
    let empty = QuestStowageTelemetry::default();
    for (at, (command, room)) in wants.into_iter().enumerate() {
        let mut snap = parse_frame(&told(FIT_OUT, &STEPS[..at]));
        snap.observe_ship(|ship| ship.observe_room(false, None));
        let act = QuestsSnapshot::suggested_action_for(&snap.active[0]);
        assert_eq!(act.expect("an act").command, command);
        let to = snap.active_objective_room_with_stowage(None, Some(&empty), None);
        assert_eq!(to.expect("a room").0, room);
        assert_eq!(snap.surface_mining_status(None), None);
        assert_eq!(snap.active_destination_port(None), None);
    }
    // The objective says what to buy, and not the words.
    let mut frame = told(FIT_OUT, &[]);
    for step in frame["active"][0]["checkpoints"]
        .as_array_mut()
        .expect("steps")
    {
        for key in ["id", "title", "instructions"] {
            step[key] = json!("Metals for 99");
        }
    }
    let needs = parse_frame(&frame).active_trade_needs(None);
    let needs: Vec<_> = needs
        .iter()
        .map(|it| {
            (
                it.commodity_slug.as_str(),
                it.target_quantity,
                it.wants_buy,
                it.wants_sell,
            )
        })
        .collect();
    assert_eq!(
        needs,
        [
            ("provisions", 10, true, false),
            ("propellant", 5, true, false)
        ]
    );
}

#[test]
fn the_fit_out_counts_as_done_for_a_player_who_is_past_it() {
    let done = |completed: &[usize], active: &[usize]| {
        let rows = |at: &[usize]| {
            at.iter()
                .map(|n| json!({ "key": GUIDED_TOUR_KEYS[*n], "title": "x" }))
                .collect::<Vec<_>>()
        };
        let snap = parse_frame(&json!({ "completed": rows(completed), "active": rows(active) }));
        let tour = snap.guided_tour_progress().expect("the tour");
        (
            tour.completed,
            tour.all_done,
            snap.guided_tour_roadmap()[2].status,
        )
    };
    assert_eq!(
        done(&[0, 1], &[]),
        (2, false, GuidedTourStepStatus::Upcoming)
    );
    assert_eq!(
        done(&[0, 1], &[2]),
        (2, false, GuidedTourStepStatus::Active)
    );
    assert_eq!(
        done(&[0, 1], &[3]),
        (3, false, GuidedTourStepStatus::Completed)
    );
    assert_eq!(
        done(&[0, 1, 3, 4, 5, 6, 7], &[]),
        (8, true, GuidedTourStepStatus::Completed)
    );
}
