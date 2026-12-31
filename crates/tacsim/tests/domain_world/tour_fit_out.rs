//! **The fit-out of the guided tour and the trip after it**: a pilot who does what the text of
//! `quest.guide_08_preflight` and `quest.guide_06_surface_mining` says gets it recorded, also in
//! another order and aboard on a pad, and the clients are sent what they guide them by.

use super::onboarding_quests::{giver, pump, visit};
use super::quest_followups::{accept, amend, offer, progress, refused, step};
use super::*;
use serde_json::{Value, json};
use tacsim::port::voyage::{SETTLES_NO_RIG, SETTLES_RIG};
use tacsim::surface::drive::{DriveRates, drive_leg, target_cell};
use tacsim::surface::geology::{OreFamily, Word};

const PREFLIGHT: &str = "tacsim.quests.guided_onboarding/quest.guide_08_preflight";
const MINING: &str = "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining";

const READINGS: &str = "tacsim.quests.first_steps/quest.qureshi_first_readings";
const SIGNED: &str = "tacsim.quests.survey_work/quest.qureshi_signed_work";

/// Rosalind, who offers both steps to anybody who asks.
fn rosalind(rig: &mut Rig) -> ObjId {
    let npc = giver(&rig.tw, "quest.qureshi_first_readings");
    for quest in [PREFLIGHT, MINING] {
        amend(rig, npc, quest, |terms| {
            terms["prerequisite"] = "open".into()
        });
    }
    npc
}

/// Which objectives of the quest under way are met, in each `tacsim.quests` frame of `events`.
fn pushed(events: &[(Audience, OutputEvent)], reader: ObjId) -> Vec<Vec<bool>> {
    events
        .iter()
        .filter_map(|(audience, event)| match event {
            OutputEvent::Panel { feed, data, .. }
                if feed == "tacsim.quests" && *audience == Audience::Actor(reader) =>
            {
                Some(met(&data["active"][0]))
            }
            _ => None,
        })
        .collect()
}

fn met(quest: &Value) -> Vec<bool> {
    let steps = quest["checkpoints"].as_array().unwrap();
    steps
        .iter()
        .map(|step| step["live_ready"] == true)
        .collect()
}

fn shown(rig: &mut Rig, actor: ObjId) -> Value {
    support::pull_feed(&mut rig.tw, actor, "tacsim.quests", json!({}))
}

/// `line`, and the first frame that the server pushes with objective `index` met.
fn do_step(rig: &mut Rig, actor: ObjId, line: &str, index: usize) -> Vec<bool> {
    assert!(!met(&shown(rig, actor)["active"][0])[index], "{line}");
    let (out, queued) = command(rig, actor, line);
    land_all(rig, &queued);
    for _ in 0..14 {
        let next = ic_now(&rig.tw) + 61;
        let (events, queued) = advance_to(rig, next);
        land_quietly(rig, &queued);
        if let Some(found) = pushed(&events, actor)
            .into_iter()
            .find(|frame| frame[index])
        {
            return found;
        }
    }
    panic!("{line}: no frame with objective {index} met: {out}");
}

/// `ambient.tacsim` of the reader's own room.
fn ambient(rig: &Rig, reader: ObjId) -> Value {
    let room = rig.tw.world().get(reader).unwrap().location.unwrap();
    let lens = mush_core::TypedStateLens::Detached(mush_core::DetachedTypedState::Test);
    mush_core::output::room_view(rig.tw.registry(), rig.tw.world(), reader, room, lens)
        .expect("the room renders")
        .ambient["tacsim"]
        .clone()
}

/// **The four steps in another order than the list**: each one that is met reaches the client by
/// itself, though the first one is still open. Then they are recorded, and the turn-in says what
/// comes next, offers the mining step and does not mind that the rig went back.
#[test]
fn the_fit_out_is_met_in_any_order_and_leads_to_the_mining_step() {
    let mut rig = stocked();
    let (actor, _) = passengers::charter(&mut rig, "FirstHop", 861, "First Hop");
    let out = run(&mut rig.tw, actor, "+coop/refit prospector");
    assert!(out.contains("as a Dray-P"), "{out}");
    let npc = rosalind(&mut rig);
    amend(&mut rig, npc, MINING, |terms| {
        terms["prerequisite"] = json!({"completed": {"quest": PREFLIGHT}});
    });
    accept(&mut rig, actor, npc, PREFLIGHT);
    pump(&mut rig);
    let asked = shown(&mut rig, actor)["active"][0].clone();
    assert_eq!(met(&asked), [false; 4]);
    let kinds: Vec<Value> = asked["checkpoints"]
        .as_array()
        .unwrap()
        .iter()
        .map(|step| step["objective"].clone())
        .collect();
    assert_eq!(
        kinds,
        [
            json!({"kind": "prospecting_license"}),
            json!({"kind": "rig_aboard"}),
            json!({"kind": "market_purchase", "market": "ceres", "commodity": "provisions", "quantity": 10}),
            json!({"kind": "market_purchase", "market": "ceres", "commodity": "propellant", "quantity": 5}),
        ]
    );
    let check = format!("+quest/check #{}={PREFLIGHT}", npc.0);
    let (out, queued) = command(&mut rig, actor, &check);
    assert!(
        queued.is_empty() && out.contains("Get a prospecting license first: +license/buy go."),
        "{out}"
    );

    let fuel = "+market/buy propellant 5 go";
    assert_eq!(
        do_step(&mut rig, actor, fuel, 3),
        [false, false, false, true]
    );
    assert_eq!(
        do_step(&mut rig, actor, "+license/buy go", 0),
        [true, false, false, true]
    );
    step(&mut rig, actor, npc, PREFLIGHT, "check");
    let (out, queued) = command(&mut rig, actor, &check);
    assert!(
        queued.is_empty() && out.contains("No mining rig is in your bay. Lease one"),
        "{out}"
    );
    assert_eq!(
        do_step(&mut rig, actor, "+tv/lease go", 1),
        [true, true, false, true]
    );
    let chandlery = station_room(&rig.tw, "ceres_port", "room.c08_chandlery");
    teleport(&mut rig.tw, actor, chandlery);
    let stores = "+market/buy provisions 10 go";
    assert_eq!(do_step(&mut rig, actor, stores, 2), [true; 4]);
    step(&mut rig, actor, npc, PREFLIGHT, "check");
    visit(&mut rig, actor, npc);
    let (out, _) = command(&mut rig, actor, "+tv/1 lease return go");
    assert!(rigs_of(&rig.tw, actor).is_empty(), "{out}");
    let finish = format!("+quest/finish #{}={PREFLIGHT}", npc.0);
    let (out, queued) = command(&mut rig, actor, &finish);
    assert_eq!(queued.len(), 1, "{out}");
    assert!(
        out.contains(
            "your shared experience will be recorded once.\nLicense, rig, stores and fuel"
        ),
        "{out}"
    );
    land_all(&mut rig, &queued);
    pump(&mut rig);
    let row = progress(&mut rig, PREFLIGHT, actor, None).unwrap();
    assert!(row["completed"].is_object());
    let here = shown(&mut rig, actor);
    let offers = here["available"].as_array().unwrap();
    let mining = offers.iter().find(|quest| quest["key"] == MINING);
    let mining = mining.unwrap_or_else(|| panic!("{here}"));
    assert_eq!(
        mining["checkpoints"][0]["objective"],
        json!({"kind": "survey", "mode": "scan"}),
        "an offer has the objectives too"
    );
    no_refused_writes(&rig.tw);
}

/// **What a pilot has counts**: a ship with everything aboard meets the four steps at once, and one
/// check records them all (tour of 2026-12-27), each as a step of the receipt.
#[test]
fn a_ship_that_has_everything_meets_the_fit_out_at_once() {
    let mut rig = stocked();
    let (actor, hull) = prospector(&mut rig, "OldHand", 862, "All There");
    lease_one(&mut rig, actor);
    load(&mut rig, &hull, 5, 10, 98_620);
    let npc = rosalind(&mut rig);
    accept(&mut rig, actor, npc, PREFLIGHT);
    pump(&mut rig);
    let quest = shown(&mut rig, actor)["active"][0].clone();
    assert_eq!(met(&quest), [true; 4], "{quest}");
    let check = format!("+quest/check #{}={PREFLIGHT}", npc.0);
    let (out, queued) = command(&mut rig, actor, &check);
    assert_eq!(queued.len(), 1, "one write: {out}");
    assert_eq!(out.matches("Verified: ").count(), 4, "{out}");
    assert!(out.contains("4 objectives submitted"), "{out}");
    land_all(&mut rig, &queued);
    pump(&mut rig);
    let row = progress(&mut rig, PREFLIGHT, actor, None).unwrap();
    assert_eq!(row["revision"], 5);
    step(&mut rig, actor, npc, PREFLIGHT, "finish");
    let row = progress(&mut rig, PREFLIGHT, actor, None).unwrap();
    let checks = row["checks"].as_array().unwrap();
    assert_eq!(checks.len(), 4);
    assert_eq!(
        checks[0]["detail_text"],
        "You hold a prospecting license in force."
    );
    let rig_check = checks[1]["detail_text"].as_str().unwrap();
    assert!(
        rig_check.starts_with("Rig OWP-TV-") && rig_check.ends_with(" is in your ship's bay."),
        "{rig_check}"
    );
    no_refused_writes(&rig.tw);
}

/// **Only a mining rig of one's own that is ready in the bay counts**, and only a license that the
/// ground takes. What the feed shows as met is what the check records.
#[test]
fn a_rig_that_cannot_work_and_a_license_that_lapsed_meet_nothing() {
    let mut rig = stocked();
    let (actor, _) = prospector(&mut rig, "NotYet", 863, "Not Yet");
    let account = tacsim::port::credit::own_account(rig.tw.world(), actor)
        .unwrap()
        .id;
    let treasury = port_map(&rig.tw, "ceres_port").treasury.unwrap();
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@econ/mint {treasury}={} 10000000", account.0),
    );
    let npc = rosalind(&mut rig);
    accept(&mut rig, actor, npc, PREFLIGHT);
    let check = format!("+quest/check #{}={PREFLIGHT}", npc.0);
    let license = |rig: &mut Rig| met(&shown(rig, actor)["active"][0])[0];
    // The check records what is met, so a refused one is asked for and a good one is only read.
    let has_rig = |rig: &mut Rig| {
        let feed = met(&shown(rig, actor)["active"][0])[1];
        if !feed {
            refused(rig, actor, &check);
        }
        feed
    };

    let key = tacsim::port::licence::licence_key(rig.oracle.0.lock().unwrap()[&actor]);
    let expire = |rig: Rig, grace: i64| {
        let now = ic_now(&rig.tw);
        reboot_editing(rig, key.as_str(), &[actor], |doc| {
            doc["expires_ic"] = json!(now - 1);
            doc["grace_secs"] = json!(grace);
        })
    };
    assert!(license(&mut rig), "in force");
    rig = expire(rig, 0);
    pump(&mut rig);
    assert!(!license(&mut rig), "lapsed");
    let (out, queued) = command(&mut rig, actor, &check);
    assert!(
        queued.is_empty() && out.contains("Your license lapsed at"),
        "{out}"
    );
    rig = expire(rig, 90 * 86_400);
    pump(&mut rig);
    assert!(license(&mut rig), "in its grace");
    step(&mut rig, actor, npc, PREFLIGHT, "check");

    assert!(!has_rig(&mut rig), "none");
    let (neighbor, _) = prospector(&mut rig, "Neighbor", 864, "Next Berth");
    lease_one(&mut rig, neighbor);
    assert!(!has_rig(&mut rig), "somebody else's");
    let counter = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, actor, counter);
    let out = run(&mut rig.tw, actor, "+tv/lease tender go");
    assert_eq!(rigs_of(&rig.tw, actor).len(), 1, "{out}");
    assert!(!has_rig(&mut rig), "a tender has no scanner and no drill");
    lease_one(&mut rig, actor);
    let tv = rigs_of(&rig.tw, actor)[1];
    assert!(has_rig(&mut rig), "a rig that can work");

    let lease = store(&rig.tw).tv_leases_of(actor).find(|r| r.tv == tv);
    let key = tacsim::port::tv::tv_lease_key(lease.unwrap().lease);
    for (status, counts) in [("forfeit", false), ("active", true)] {
        rig = reboot_editing(rig, key.as_str(), &[actor], |doc| {
            doc["status"] = json!(status);
        });
        pump(&mut rig);
        assert_eq!(has_rig(&mut rig), counts, "a lease that is {status}");
    }

    let chassis = |rig: &mut Rig, condition: &str, internals: i64| {
        let damaged = support::with_ctx(&mut rig.tw, |ctx| {
            let section = mush_tactics::SectionId::new("chassis").unwrap();
            let cell = tacsim::definitions::unit::INTERNALS_CELL;
            let plan = mush_tactics::UnitMutationPlan::new(
                vec![
                    mush_tactics::UnitMutationOp::SetSectionCondition {
                        section: section.clone(),
                        condition: mush_tactics::ConditionId::new(condition).unwrap(),
                    },
                    mush_tactics::UnitMutationOp::SetCell {
                        addr: mush_tactics::CellAddr::Section {
                            section,
                            cell: mush_tactics::CellId::new(cell).unwrap(),
                        },
                        value: internals,
                    },
                ],
                None,
                Some(SmolStr::new_static("test:damage")),
            );
            mush_tactics::module::apply_plan(ctx, tv, &plan.unwrap()).map(|_| ())
        });
        damaged.expect("the damage is written");
    };
    chassis(&mut rig, "destroyed", 0);
    assert!(tacsim::port::tv::wrecked(rig.tw.world(), tv));
    assert!(!has_rig(&mut rig), "a wreck");
    chassis(&mut rig, "ok", 1);
    assert!(has_rig(&mut rig), "mended");

    to_cell(&mut rig, tv, RAMP_CELL);
    assert!(!has_rig(&mut rig), "on the ground");
    no_refused_writes(&rig.tw);
}

/// **A license that cannot be read is refused by the step, and the log is not filled with it**: the
/// feed asks on every port tick, and the mark over the contact each time it is drawn.
#[test]
fn a_license_that_cannot_be_read_fills_no_log() {
    let mut rig = stocked();
    let (actor, _) = prospector(&mut rig, "DarkBook", 868, "Dark Book");
    let npc = rosalind(&mut rig);
    accept(&mut rig, actor, npc, PREFLIGHT);
    visit(&mut rig, actor, npc);
    let key = tacsim::port::licence::licence_key(rig.oracle.0.lock().unwrap()[&actor]);
    rig = reboot_editing(rig, key.as_str(), &[actor], |doc| {
        *doc = json!("unreadable")
    });

    let log = crate::error_log::Capture::default();
    let dispatch = crate::error_log::capture_dispatch(log.clone());
    let _guard = tracing::dispatcher::set_default(&dispatch);
    pump(&mut rig);
    assert!(!met(&shown(&mut rig, actor)["active"][0])[0]);
    let _ = support::mark_over(&mut rig.tw, actor, npc);
    let check = format!("+quest/check #{}={PREFLIGHT}", npc.0);
    let (out, queued) = command(&mut rig, actor, &check);
    assert!(
        queued.is_empty() && out.contains(tacsim::port::licence::LICENCE_BOOKS_DARK),
        "{out}"
    );
    let log = log.text();
    assert!(!log.contains("unreadable license"), "{log}");
}

/// **A pilot past the fit-out is not sent back to it**: the lists do not offer it while they hold the
/// mining step or have done it. `+quest/offer` still shows it.
#[test]
fn the_fit_out_is_not_offered_to_a_pilot_who_is_past_it() {
    let mut rig = stocked();
    let actor = pilot(&mut rig, "PastIt", 865);
    let npc = rosalind(&mut rig);
    visit(&mut rig, actor, npc);
    let offered = |rig: &mut Rig| {
        let here = shown(rig, actor);
        let offers = here["available"].as_array().unwrap();
        offers.iter().any(|quest| quest["key"] == PREFLIGHT)
    };
    assert!(offered(&mut rig));
    accept(&mut rig, actor, npc, MINING);
    pump(&mut rig);
    assert!(!offered(&mut rig));
    let mark = support::mark_over(&mut rig.tw, actor, npc);
    assert!(
        mark.is_none_or(|mark| mark["quest_key"] != PREFLIGHT),
        "nor by a mark"
    );
    assert!(offer(&mut rig, actor, npc, PREFLIGHT).contains("+quest/accept "));
    step(&mut rig, actor, npc, MINING, "abandon");
    pump(&mut rig);
    assert!(offered(&mut rig));
}

/// The carbon rows of the rig's own map, nearest first, without the ones that read none.
fn carbon(rig: &mut Rig, actor: ObjId) -> Vec<Value> {
    let args = json!({"view": "drive", "rig": 1, "family": "carbon"});
    let map = support::pull_feed(&mut rig.tw, actor, "site.map", args);
    let rows = map["site"]["readings"].as_array().cloned();
    let mut rows = rows.unwrap_or_else(|| panic!("{map}"));
    rows.retain(|row| row["grade"] != "barren");
    rows
}

/// Whether a map row is a pocket: its address ends in a digit.
fn is_pocket(row: &Value) -> bool {
    row["target"].as_str().unwrap().ends_with(char::is_numeric)
}

/// Run `line` and everything that it starts, until the rig is idle.
fn work(rig: &mut Rig, actor: ObjId, tv: ObjId, line: &str) {
    let _ = act_go(rig, actor, line);
    for _ in 0..200 {
        let record = record_of(&mut rig.tw, tv).unwrap();
        let due = record.act.as_ref().map(|act| act.due_ic);
        let due = due.or(record.run.as_ref().map(|run| run.due_ic));
        if due.is_none() && record.queued.is_none() {
            assert_eq!(record.last.unwrap().result, ActResult::Done, "{line}");
            return;
        }
        let next = due.unwrap_or(0).max(ic_now(&rig.tw) + 1);
        let (_, queued) = advance_to(rig, next);
        land_quietly(rig, &queued);
    }
    panic!("{line} did not end");
}

/// **The mining step from the text of the quest, all of it aboard**: the pad says what the rig is for,
/// each reading and the ore are recorded on the pad, the lock says why it stays shut, and the room
/// tells the pilot, and nobody else, where the rig is.
#[test]
fn the_mining_step_is_done_and_recorded_aboard_on_the_pad() {
    let _ = the_mining_step(stocked(), "+tv/1 mine carbon 1 go");
}

/// **The same step while the lode test runs at Ahuna Flank**, by its text and by the bare order: a
/// quest that wants one ore has it cored where the pocket has it. The plain part of the core counts.
#[test]
fn the_mining_step_is_done_on_the_trial_site_too() {
    for order in ["+tv/1 mine carbon 1 go", "+tv/1 mine go"] {
        let _ = the_mining_step(
            stocked_on(Roster { lode: true }, true, Packs::Shipped),
            order,
        );
    }
}

/// The pilot who did it, back at Ceres, and their ship.
pub(super) fn the_mining_step(mut rig: Rig, order: &str) -> (Rig, ObjId, HullRow) {
    let (actor, hull) = prospector(&mut rig, "PadWorker", 866, "Pad Worker");
    lease_one(&mut rig, actor);
    let tv = rigs_of(&rig.tw, actor)[0];
    load(&mut rig, &hull, 5, 10, 98_660);
    let npc = rosalind(&mut rig);
    // Her practice with the same scan and sounding is for a pilot who does without this step.
    visit(&mut rig, actor, npc);
    let offers = |rig: &mut Rig, quest| offer(rig, actor, npc, quest).contains("+quest/accept ");
    assert!(offers(&mut rig, READINGS));
    accept(&mut rig, actor, npc, MINING);
    assert!(!offers(&mut rig, READINGS), "while it is under way");
    assert!(!offers(&mut rig, SIGNED));
    board(&mut rig, actor);
    let in_bay = json!([{"slot": 1, "state": "bay"}]);
    assert_eq!(ambient(&rig, actor)["rigs"], in_bay);
    open_ahuna(&mut rig);
    let hull_row = hull;
    let hull = ObjId(hull_row.hull);
    let guest = rig.tw.spawn_player("Guest");
    let room = rig.tw.world().get(actor).unwrap().location.unwrap();
    teleport(&mut rig.tw, guest, room);
    let ticket = file_and_launch(&mut rig, actor, hull, "+ship/undock ahuna");
    let events = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    let heard = said(&rig.tw, &events, actor);
    let rig_line = SETTLES_RIG.replace("{n}", "1");
    assert!(heard.contains(&rig_line), "{heard}");
    let heard = said(&rig.tw, &events, guest);
    assert!(
        heard.contains("settles onto the pad at Ahuna Flank.") && !heard.contains(&rig_line),
        "{heard}"
    );
    warm(&mut rig);
    let pad = ambient(&rig, actor);
    assert_eq!((&pad["settled_pad"], &pad["rigs"]), (&json!(true), &in_bay));
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert_eq!(
        out,
        "The Pad Worker is settled on the pad at Ahuna Flank. Nobody steps out onto a pad. Work your \
         rig from aboard (+tv), then fly home."
    );

    let recorded = |rig: &mut Rig, n: usize| {
        pump(rig);
        let quest = shown(rig, actor)["active"][0].clone();
        assert_eq!(quest["can_check_now"], true, "{quest}");
        step(rig, actor, npc, MINING, "check");
        let row = progress(rig, MINING, actor, None).unwrap();
        assert_eq!(row["checks"].as_array().unwrap().len(), n);
    };
    work(&mut rig, actor, tv, "+tv/1 scan go");
    recorded(&mut rig, 1);
    let out_there = json!([{"slot": 1, "state": "out"}]);
    assert_eq!(ambient(&rig, actor)["rigs"], out_there);
    // A guest aboard is told nothing of rigs.
    assert_eq!(ambient(&rig, guest)["settled_pad"], true);
    assert_eq!(ambient(&rig, guest).get("rigs"), None);

    // The field that reads best for carbon, the nearest of two that read the same.
    let grade = |row: &Value| {
        let words = ["barren", "lean", "fair", "rich"];
        let of = |key: &str| words.iter().position(|word| row[key] == *word).unwrap();
        (of("grade"), of("grade_low"))
    };
    let rows = carbon(&mut rig, actor);
    let field = rows.iter().rev().max_by_key(|row| grade(row));
    let field = field.expect("the scan of nine fields reads carbon in one of them");
    let target = field["target"].as_str().unwrap().to_owned();
    work(&mut rig, actor, tv, &format!("+tv/1 drive {target} go"));
    let there = carbon(&mut rig, actor);
    let there = there.iter().find(|row| row["target"] == target.as_str());
    let m = &there.unwrap()["m"];
    println!(
        "a drive of {} m to field {target} ends {m} m from its reading",
        field["m"]
    );
    assert_eq!(m, 0, "a drive to a field ends in its middle");
    let mut soundings = 0;
    let pocket = loop {
        work(&mut rig, actor, tv, "+tv/1 sound go");
        soundings += 1;
        if soundings == 1 {
            recorded(&mut rig, 2);
        }
        let rows = carbon(&mut rig, actor);
        if let Some(pocket) = rows.iter().find(|row| is_pocket(row)) {
            break pocket.clone();
        }
        assert!(soundings < 3, "no carbon in three soundings: {rows:?}");
        work(&mut rig, actor, tv, "+tv/1 drive ne 300 go");
    };
    let target = pocket["target"].as_str().unwrap();
    if pocket["m"] != 0 {
        work(&mut rig, actor, tv, &format!("+tv/1 drive {target} go"));
    }
    let there = carbon(&mut rig, actor);
    let there = there.iter().find(|row| row["target"] == target).unwrap();
    println!(
        "a drive of {} m to pocket {target} ends {} m from it",
        pocket["m"], there["m"]
    );
    assert_eq!(there["m"], 0, "a drive to a pocket ends on it");
    work(&mut rig, actor, tv, order);
    recorded(&mut rig, 3);
    work(&mut rig, actor, tv, "+tv/1 recover go");
    assert_eq!(ambient(&rig, actor)["rigs"], in_bay);

    let ticket = file_and_launch(&mut rig, actor, hull, "+ship/undock ceres");
    let _ = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    pump(&mut rig);
    let out = run(&mut rig.tw, actor, "+ship/leave");
    assert!(out.contains("You cycle the lock out into"), "{out}");
    visit(&mut rig, actor, npc);
    step(&mut rig, actor, npc, MINING, "finish");
    let row = progress(&mut rig, MINING, actor, None).unwrap();
    assert!(row["completed"].is_object());
    assert!(!offers(&mut rig, READINGS), "and when it is done");
    accept(&mut rig, actor, npc, SIGNED);
    let signed = progress(&mut rig, SIGNED, actor, None).unwrap();
    assert_eq!(signed["prerequisite_receipt"]["source"], MINING);
    let mined = &row["checks"][2]["proof"]["receipt"];
    assert!((1..=3).contains(&mined["quantity"].as_u64().unwrap()));
    no_refused_writes(&rig.tw);
    (rig, actor, hull_row)
}

/// **A ship that lands without a rig is told that there is nothing to do.**
#[test]
fn a_ship_without_a_rig_is_told_so_on_the_pad() {
    let mut rig = stocked();
    let (actor, hull) = prospector(&mut rig, "EmptyBay", 867, "Empty Bay");
    load(&mut rig, &hull, 5, 10, 98_670);
    board(&mut rig, actor);
    open_ahuna(&mut rig);
    let ticket = file_and_launch(&mut rig, actor, ObjId(hull.hull), "+ship/undock ahuna");
    let events = to_ic(&mut rig, ticket.plan.depart_ic + ticket.plan.total_s);
    let heard = said(&rig.tw, &events, actor);
    assert!(heard.contains(SETTLES_NO_RIG), "{heard}");
    assert_eq!(ambient(&rig, actor)["rigs"], json!([]));
}

/// **The words of the quest find carbon at Ahuna Flank under any key**: the ground is drawn from a
/// secret of the server, so one key proves nothing. Under each of 500 keys the pilot scans at the
/// ramp, drives to the field that reads best for carbon when another one beats their own, and sounds;
/// while that finds no carbon pocket they drive `ne 300` and sound again.
#[test]
fn the_words_of_the_mining_step_find_carbon_under_any_key() {
    const KEYS: usize = 500;
    let mut rig = stocked();
    let site = ahuna(&mut rig.tw);
    let surface = site.surface();
    let table = mush_atlas::physics::LocomotionTable::shipped();
    let rates = DriveRates {
        max_speed_cms: 300,
        cu_per_nominal_cell: battery().drive_cu_per_nominal_cell,
    };
    let scheme = site.spec.scheme();
    let mut ways = BTreeMap::new();
    let mut drive = |from: (i64, i64), target: Option<(i64, i64)>| -> Option<(i64, i64)> {
        let to = target?;
        let centre = (from.0 * 1_000 + 500, from.1 * 1_000 + 500);
        let open = from == to
            || *ways
                .entry((from, to))
                .or_insert_with(|| drive_leg(surface, table, centre, to, &rates).is_ok());
        open.then_some(to)
    };
    let rank = |reading: FieldReading| match reading {
        FieldReading::Exact(word) => (word.code(), word.code()),
        FieldReading::Band(low, high) => (high.code(), low.code()),
        FieldReading::NoReturn => (0, 0),
    };
    let family = usize::from(OreFamily::CarbonFeedstock.code());
    let ne_300 = tacsim::surface::drive::parse_target(&["ne", "300"]).unwrap();
    let mut found = [0_usize; 3];
    for key in 0..KEYS {
        let bytes = format!("rustmush-tour-ground-key-{key:07}");
        let mac = mac(bytes.into_bytes().try_into().expect("32 bytes"));
        let field = |at: (i64, i64)| {
            let shift = site.spec.shifts[scheme.block_index_of_field(at).unwrap()];
            let origin = (site.spec.origin.0 / 8 + at.0, site.spec.origin.1 / 8 + at.1);
            field_ground(&mac, &site.body, origin, shift).expect("the field's ground")
        };
        let mut stand = RAMP_CELL;
        let own = scheme.field_of_cell(stand).unwrap();
        let footing = footing_at(surface, stand).expect("a footing at the ramp");
        let (seen, _) = seen_fields(surface, stand, &scanner());
        let reads = |at| rank(read_r1(&mac, &site.body, &field(at), footing)[family]);
        let best = seen
            .iter()
            .filter_map(|index| scheme.field_of_index(*index))
            .max_by_key(|at| (reads(*at), *at == own))
            .unwrap();
        if reads(best) > reads(own) {
            let target = tacsim::surface::drive::Target::Field {
                fx: best.0,
                fy: best.1,
            };
            stand = drive(stand, target_cell(&target, stand, site.spec.side)).unwrap_or(stand);
        }
        let radius = i64::from(scanner().sound_radius_cells);
        for (sounding, count) in found.iter_mut().enumerate() {
            if sounding > 0 {
                stand = drive(stand, target_cell(&ne_300, stand, site.spec.side)).unwrap_or(stand);
            }
            let carbon = scheme
                .pockets_in_reach(stand, radius)
                .into_iter()
                .filter(|(px, py)| {
                    let row = field((px / 8, py / 8)).pocket(px % 8, py % 8).unwrap();
                    row.classes[family] != Word::Barren && row.tonnes[family] > 0
                })
                .any(|(px, py)| drive(stand, Some((px * 4 + 2, py * 4 + 2))).is_some());
            if carbon {
                *count += 1;
                break;
            }
        }
    }
    let within = [found[0], found[0] + found[1], found.iter().sum::<usize>()];
    println!("a carbon pocket within 1, 2 and 3 soundings, of {KEYS} keys: {within:?}");
    assert!(within[0] >= 490 && within[2] == KEYS, "{within:?}");
}
