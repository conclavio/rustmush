//! **The marks over people** (`tacsim.marks`, doc 53 unit CL.14b): a mark is the answer of the command
//! that it leads to, for one reader, and the server pushes it when it changes.
//!
//! The passage has its own story in `passengers`, the hire in `ex7_wages` and the guided quests in
//! `quest_followups`.

use super::onboarding_quests::{giver, visit};
use super::port_feed_samples::port_sample::hold_sample;
use super::*;
use serde_json::{Value, json};
use support::{NO_ERRAND, mark_over, pull_feed, said_of_work};

/// The room ids and the marks of the frames that `events` push to `reader`.
pub(super) fn pushed(events: &[(Audience, OutputEvent)], reader: ObjId) -> Vec<Value> {
    events
        .iter()
        .filter_map(|(audience, event)| match event {
            OutputEvent::Panel { feed, data, .. }
                if feed == "tacsim.marks" && *audience == Audience::Actor(reader) =>
            {
                Some(data.clone())
            }
            _ => None,
        })
        .collect()
}

/// **A quest that others have used up has no mark.** The survey board is finite: when four pilots hold
/// its commissions, the clerk's invitation goes for everybody else, with the mark over her.
#[test]
fn a_quest_that_others_have_taken_loses_its_mark() {
    const OPEN: &str = "tacsim.quests.test/quest.open_commission";
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 901);
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@account/open #{}=tacsim.credit", reader.0),
    );
    let clerk = giver(&rig.tw, "quest.qureshi_first_readings");
    // The authored commission waits for other quests. This one is open to everybody.
    let authored = rig.tw.world().attr(clerk, "quest:definition").unwrap();
    let owner = authored.owner;
    let mut quests = authored.as_json().unwrap().clone();
    let quests = quests.as_array_mut().unwrap();
    quests.retain(|quest| quest["key"] == "tacsim.quests.survey_work/quest.qureshi_signed_work");
    quests[0]["key"] = json!(OPEN);
    quests[0]["prerequisite"] = json!("open");
    let quests = mush_core::Attr::json(json!(quests), owner);
    rig.tw
        .world_mut()
        .set_attr(clerk, "quest:definition", quests)
        .unwrap();

    visit(&mut rig, reader, clerk);
    let mark = mark_over(&mut rig.tw, reader, clerk).expect("the commission is open");
    assert_eq!(
        (&mark["marker"], &mark["quest_key"]),
        (&json!("available"), &json!(OPEN))
    );
    let line = mark["command"].as_str().unwrap().to_owned();
    let (said, _) = command(&mut rig, reader, &line);
    assert!(said.contains("+quest/accept "), "{said}");

    for (n, offer) in ["ahuna-a", "kerwan-f", "juling-k", "occator-p"]
        .into_iter()
        .enumerate()
    {
        let taker = pilot(
            &mut rig,
            &format!("Taker{n}"),
            902 + i64::try_from(n).unwrap(),
        );
        let _ = run(
            &mut rig.tw,
            GOD,
            &format!("@account/open #{}=tacsim.credit", taker.0),
        );
        accept_commission(&mut rig, taker, offer);
    }
    assert_eq!(mark_over(&mut rig.tw, reader, clerk), None);
    let (said, _) = command(&mut rig, reader, &line);
    assert!(!said.contains("+quest/accept "), "{said}");
}

/// **The frame comes by itself**: with the room that a pilot walks into, and again after a restart. A
/// second look at the same marks sends nothing. The bar at Ceres is the clients' sample.
#[test]
fn the_marks_come_with_the_room_and_again_after_a_restart() {
    let mut rig = stocked();
    let (reader, _) = passengers::charter(&mut rig, "Reader", 911, "Bar Moth");
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let events = rig
        .tw
        .run(GOD, &format!("@teleport #{}=#{}", reader.0, bar.0));
    let frames = pushed(&events, reader);
    assert_eq!(frames.len(), 1, "{frames:?}");
    let frame = frames[0].clone();
    assert_eq!(frame["room_id"], bar.to_string());
    assert_eq!(
        pull_feed(&mut rig.tw, reader, "tacsim.marks", json!({})),
        frame
    );
    hold_sample("tacsim_marks.json", &frame, &["/marks"]).unwrap();

    // Each kind that the bar has, once, and each command answers with what the mark says.
    let marks = frame["marks"].as_array().unwrap();
    for (kind, answer) in [
        ("available", "+quest/accept "),
        ("passenger", "+passage/accept "),
        ("crew_hire", "+sortie/hire "),
    ] {
        let mark = marks.iter().find(|mark| mark["marker"] == kind);
        let mark = mark.unwrap_or_else(|| panic!("a mark of the kind {kind}: {frame}"));
        let (said, _) = command(&mut rig, reader, mark["command"].as_str().unwrap());
        assert!(said.contains(answer), "{mark}: {said}");
    }
    // And whoever has no mark has nothing: no quest, no passage and no terms.
    let npcs: Vec<ObjId> = rig.tw.world().contents_of(bar).to_vec();
    for npc in npcs {
        let is_npc = rig.tw.world().get(npc).unwrap().kind == mush_core::ObjKind::Npc;
        if !is_npc || marks.iter().any(|mark| mark["npc_id"] == npc.to_string()) {
            continue;
        }
        let (quest, _) = command(&mut rig, reader, &format!("+quest/offer #{}", npc.0));
        assert!(!quest.contains("+quest/accept "), "{quest}");
        let (passage, _) = command(&mut rig, reader, &format!("+passage/offer #{}", npc.0));
        assert!(!passage.contains("+passage/accept "), "{passage}");
        let (crew, _) = command(&mut rig, reader, "+sortie/crew");
        assert!(
            !crew.contains(&format!("+sortie/hire #{}", npc.0)),
            "{crew}"
        );
    }

    let (events, _) = fire(&mut rig);
    assert_eq!(pushed(&events, reader), Vec::<Value>::new());

    // Staff take the first person's quests away, and the tick tells the reader, who did nothing.
    let quests = rig.tw.world().attr(ma, "quest:definition").unwrap().clone();
    let none = mush_core::Attr::json(json!([]), quests.owner);
    let write = |rig: &mut Rig, attr| {
        rig.tw
            .world_mut()
            .set_attr(ma, "quest:definition", attr)
            .unwrap();
    };
    write(&mut rig, none);
    let (events, _) = fire(&mut rig);
    let frames = pushed(&events, reader);
    assert_eq!(frames.len(), 1, "{frames:?}");
    let ma_id = ma.to_string();
    let marked = |frame: &Value| {
        let marks = frame["marks"].as_array().unwrap().iter();
        marks.filter(|mark| mark["npc_id"] == ma_id).count()
    };
    assert_eq!(marked(&frames[0]), 0, "{frames:?}");
    write(&mut rig, quests);

    // A restart changes no mark: the frame that was there before comes with the connection.
    rig = reboot(rig, &[]);
    let events = rig.tw.connect(reader);
    assert_eq!(pushed(&events, reader).last(), Some(&frame));
    let again = pull_feed(&mut rig.tw, reader, "tacsim.marks", json!({}));
    assert_eq!(again, frame);

    // Somebody walks out, and their mark goes at once.
    let desk = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    let events = rig.tw.run(GOD, &format!("@teleport {ma_id}=#{}", desk.0));
    let frames = pushed(&events, reader);
    assert_eq!(frames.len(), 1, "{frames:?}");
    assert_eq!(marked(&frames[0]), 0, "{frames:?}");
}

/// **A room view carries no marks**, so they no longer take the room's 2,048 bytes.
#[test]
fn a_room_view_carries_no_marks() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Looker", 921);
    let ma = giver(&rig.tw, "quest.ma_connections");
    visit(&mut rig, reader, ma);
    let seen = rig.tw.run(reader, "look");
    let room = seen.iter().find_map(|(_, event)| match event {
        OutputEvent::Room(room) => Some(room),
        _ => None,
    });
    assert!(!room.unwrap().ambient.contains_key("quest_markers"));
}

/// **What a traveler says agrees with the mark over them** (review 53a B-569). She speaks for the
/// quest service too. When she has no quest for the captain who asks, she says that she wants passage,
/// by the check of her mark. Whoever sees no mark hears of no errand, and not of the passage. The hire
/// has its part in `port_feed_gates_match_the_commands_for_a_hire`.
#[test]
fn a_traveler_without_a_quest_says_what_their_mark_says() {
    let (mut rig, captain, _, leila) = passengers::at_stickney();
    let walker = pilot(&mut rig, "Walker", 202);
    visit(&mut rig, walker, leila);
    let _ = fire(&mut rig);
    let mark = mark_over(&mut rig.tw, captain, leila).expect("she wants passage");
    assert_eq!(mark["marker"], "passenger", "{mark}");
    let said = said_of_work(&mut rig.tw, captain, leila);
    let fare = mark["command"].as_str().unwrap();
    assert_eq!(
        said,
        format!(
            "I have no errand for you right now, but I am looking for passage to Ceres Freeport. \
             Ask me for a fare: {fare}"
        )
    );
    for line in ["+quest/offer", "+quest"] {
        let (answer, _) = command(&mut rig, captain, &format!("{line} #{}", leila.0));
        assert!(answer.contains(&said), "{line}: {answer}");
    }
    assert_eq!(mark_over(&mut rig.tw, walker, leila), None);
    assert_eq!(said_of_work(&mut rig.tw, walker, leila), NO_ERRAND);

    let _ = passengers::book(&mut rig, captain, leila, "350.00");
    let _ = fire(&mut rig);
    assert_eq!(mark_over(&mut rig.tw, captain, leila), None);
    assert_eq!(said_of_work(&mut rig.tw, captain, leila), NO_ERRAND);
}
