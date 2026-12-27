//! **The marks over people** (`tacsim.marks`, doc 53 unit CL.14b): a mark is the answer of the command
//! that it leads to, for one reader, and the server pushes it when it changes.
//!
//! The passage has its own story in `passengers`, the hire in `ex7_wages` and the guided quests in
//! `quest_followups`.

use super::onboarding_quests::{giver, pump, visit};
use super::port_feed_samples::port_sample::hold_sample;
use super::*;
use serde_json::{Value, json};
use support::{NO_ERRAND, mark_over, pull_feed, row_of_offer, said_of_work};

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

/// **Nobody in a dark room has a mark, and no number typed gets their offer**: the room shows its people to nobody. The
/// same goes for a traveler who is hidden in an open room.
#[test]
fn a_person_who_is_not_seen_has_no_mark_and_no_offer() {
    let mut rig = stocked();
    let (reader, _) = passengers::charter(&mut rig, "Reader", 931, "Bar Moth");
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let _ = rig
        .tw
        .run(GOD, &format!("@teleport #{}=#{}", reader.0, bar.0));
    let marks = |rig: &mut Rig| {
        let frame = pull_feed(&mut rig.tw, reader, "tacsim.marks", json!({}));
        frame["marks"].as_array().unwrap().clone()
    };
    let hide = |rig: &mut Rig, who: ObjId, hidden: bool| {
        let w = rig.tw.world_mut();
        w.set_flag(who, mush_core::Flags::DARK, hidden).unwrap();
    };
    let all = marks(&mut rig);
    let offers = [
        ("available", "+quest/accept "),
        ("passenger", "+passage/accept "),
        ("crew_hire", "+sortie/hire "),
    ]
    .map(|(kind, answer)| {
        let mark = all.iter().find(|mark| mark["marker"] == kind);
        let mark = mark.unwrap_or_else(|| panic!("a mark of the kind {kind}: {all:?}"));
        (mark.clone(), answer)
    });
    let made = |rig: &mut Rig| {
        offers.clone().map(|(mark, answer)| {
            let (said, _) = command(rig, reader, mark["command"].as_str().unwrap());
            said.contains(answer)
        })
    };
    assert_eq!(made(&mut rig), [true; 3]);
    hide(&mut rig, bar, true);
    assert_eq!(marks(&mut rig), Vec::<Value>::new());
    assert_eq!(made(&mut rig), [false; 3]);
    hide(&mut rig, bar, false);
    assert_eq!(marks(&mut rig), all);

    let traveler = offers[1].0["npc_id"].as_str().unwrap();
    let traveler = ObjId(traveler.trim_start_matches('#').parse().unwrap());
    hide(&mut rig, traveler, true);
    assert_eq!(mark_over(&mut rig.tw, reader, traveler), None);
    assert!(!made(&mut rig)[1]);
}

/// **A person whom a `Perceive` hook hides from the reader is not for hire to them**: `+sortie/crew`,
/// its section of `port.jobs` and the short hire all leave them out.
#[test]
fn a_person_hidden_by_a_hook_is_not_for_hire() {
    use mush_core::{HookPoint, HookReadContext, Perceive};
    struct Cloak(ObjId);
    impl mush_core::EventHook for Cloak {
        fn perceives(&self, _: &HookReadContext<'_>, observer: ObjId, subject: ObjId) -> Perceive {
            if subject == self.0 && observer != subject {
                Perceive::Conceal
            } else {
                Perceive::Abstain
            }
        }
    }
    let mut rig = stocked();
    let (reader, _) = passengers::charter(&mut rig, "Reader", 941, "Bar Moth");
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let there = format!("@teleport #{}=#{}", reader.0, bar.0);
    let _ = rig.tw.run(GOD, &there);
    let listed = |rig: &mut Rig| -> Vec<String> {
        let feed = pull_feed(
            &mut rig.tw,
            reader,
            "port.jobs",
            json!({ "sections": ["crew_for_hire"] }),
        );
        let rows = feed["crew_for_hire"]["rows"].as_array();
        let rows = rows.unwrap_or_else(|| panic!("the people for hire: {feed}"));
        let ids = rows.iter().map(|row| row["person"]["id"].as_str().unwrap());
        ids.map(str::to_owned).collect()
    };
    let hire = |npc: &str| format!("+sortie/hire {npc}");
    let all = listed(&mut rig);
    let hidden = all.first().expect("somebody is for hire").clone();
    let (said, _) = command(&mut rig, reader, "+sortie/crew");
    assert!(said.contains(&hire(&hidden)), "{said}");

    let who = ObjId(hidden.trim_start_matches('#').parse().unwrap());
    let registry = &mut rig.tw.engine_mut().registry;
    mush_core::module::Registrar::new(registry, "cloak")
        .hook(HookPoint::Perceive, std::sync::Arc::new(Cloak(who)));
    // They read the terms before, and still cannot take them.
    let (said, _) = command(&mut rig, reader, &hire(&hidden));
    assert!(said.contains("Crew or contract unavailable"), "{said}");
    let (said, _) = command(&mut rig, reader, "+sortie/crew");
    assert!(!said.contains(&hire(&hidden)), "{said}");
    assert_eq!(listed(&mut rig), all[1..]);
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

/// **Somebody with a quest under way says so when they are asked for work**, as their mark does, and
/// not that they have no errand (review 53a B-569). That goes for whoever gave the quest and for
/// whoever only takes it in.
#[test]
fn a_person_with_a_quest_under_way_names_it() {
    const STEP: &str = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 931);
    let maren = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(
            cid("tacsim.quests.guided_onboarding"),
            cid("npc.maren_halvorsen"),
        ),
    )
    .expect("Maren gives the first quest of the tour");
    visit(&mut rig, reader, maren);
    pump(&mut rig);
    let (offer, _) = command(
        &mut rig,
        reader,
        &format!("+quest/offer #{}={STEP}", maren.0),
    );
    let accept = offer.lines().find(|line| line.starts_with("+quest/accept"));
    let (out, queued) = command(&mut rig, reader, accept.expect("an offer"));
    assert_eq!(queued.len(), 1, "{out}");
    land_all(&mut rig, &queued);
    pump(&mut rig);

    // Under way, with nothing to do here: no mark, and she names it.
    assert_eq!(mark_over(&mut rig.tw, reader, maren), None);
    let to_check = format!("+quest/check #{}={STEP}", maren.0);
    let said = said_of_work(&mut rig.tw, reader, maren);
    assert!(said.contains(&to_check), "{said}");
    assert!(!said.contains("no errand"), "{said}");

    // Ready to hand in, to somebody who gives no quest of their own.
    let ilse = giver(&rig.tw, "quest.oduya_first_hull");
    let none = mush_core::Attr::json(json!([]), GOD);
    rig.tw
        .world_mut()
        .set_attr(ilse, "quest:definition", none)
        .unwrap();
    visit(&mut rig, reader, ilse);
    let _ = run(&mut rig.tw, reader, "+coop/enroll Mark Readers");
    pump(&mut rig);
    for (switch, line) in [
        ("check", to_check),
        ("finish", format!("+quest/finish #{}={STEP}", ilse.0)),
    ] {
        let mark = mark_over(&mut rig.tw, reader, ilse).expect("a quest to hand in");
        assert_eq!(mark["marker"], "turn_in", "{mark}");
        assert_eq!(
            mark["command"],
            format!("+quest/{switch} #{}={STEP}", ilse.0)
        );
        let said = said_of_work(&mut rig.tw, reader, ilse);
        assert!(said.contains(&line), "{said}");
        assert!(!said.contains("no errand"), "{said}");
        let (answer, _) = command(&mut rig, reader, &format!("+quest/offer #{}", ilse.0));
        assert!(answer.contains(&line), "{answer}");
        let (out, queued) = command(&mut rig, reader, mark["command"].as_str().unwrap());
        assert_eq!(queued.len(), 1, "{out}");
        land_all(&mut rig, &queued);
        pump(&mut rig);
    }
    assert_eq!(mark_over(&mut rig.tw, reader, ilse), None);
    let (answer, _) = command(&mut rig, reader, &format!("+quest/offer #{}", ilse.0));
    assert!(answer.contains(NO_ERRAND), "{answer}");
}

/// **What a port offers in words stands in `panel.offers` as data** (doc 53 unit CL.10a): a price, a
/// fare, a hire, a survey and a quest, to the one who was told and to nobody else. One that a feed has
/// a row for points at that row alone. Each is taken by its own command, and then it is gone. The
/// frame with all five is the clients' sample.
#[test]
#[allow(clippy::too_many_lines)] // one story, in order
fn what_is_offered_in_words_stands_as_data_until_it_is_taken() {
    let mut rig = stocked();
    let (reader, _) = passengers::charter(&mut rig, "Reader", 941, "Bar Moth");
    let other = pilot(&mut rig, "Other", 942);
    let _ = run(
        &mut rig.tw,
        GOD,
        &format!("@account/open #{}=tacsim.credit", reader.0),
    );
    assert_eq!(rig.tw.panel_offers(reader), Vec::<Value>::new());

    // The words: at the exchange, and then in the bar.
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    teleport(&mut rig.tw, reader, exchange);
    let asked = json!({ "sections": ["listings"] });
    let trade = pull_feed(&mut rig.tw, reader, "port.trade", asked);
    let listings = trade["listings"].as_array().unwrap();
    let ask = listings
        .iter()
        .find(|row| row["side"] == "ask" && row["good"] == "metals")
        .unwrap();
    let quote = format!("+market/quote {}=1", ask["id"]);
    let (said, _) = command(&mut rig, reader, &quote);
    assert!(said.contains("+market/accept #"), "{said}");
    let _ = run(&mut rig.tw, reader, "+survey ahuna-a");
    let ma = giver(&rig.tw, "quest.ma_connections");
    visit(&mut rig, reader, ma);
    let bar = rig.tw.world().get(reader).unwrap().location.unwrap();
    let frame = pull_feed(&mut rig.tw, reader, "tacsim.marks", json!({}));
    let marks = frame["marks"].as_array().unwrap();
    for kind in ["available", "passenger", "crew_hire"] {
        let mark = marks.iter().find(|mark| mark["marker"] == kind).unwrap();
        let _ = command(&mut rig, reader, mark["command"].as_str().unwrap());
    }

    let told = rig.tw.panel_offers(reader);
    assert_eq!(rig.tw.panel_offers(other), Vec::<Value>::new());
    let of = |told: &[Value], verb: &str| -> Option<Value> {
        told.iter().find(|offer| offer["verb"] == verb).cloned()
    };
    for (verb, act) in [
        ("accept_quote", "spending"),
        ("hire_crew", "spending"),
        ("accept_survey", "plain"),
        ("accept_quest", "plain"),
    ] {
        let offer = of(&told, verb).unwrap_or_else(|| panic!("no {verb}: {told:?}"));
        assert_eq!(offer["act"], act);
        for own in ["from", "terms", "can_accept", "accept_blocked_text"] {
            assert_eq!(offer[own], Value::Null, "{verb} has no copy of {own}");
        }
        let row = row_of_offer(&mut rig.tw, reader, &offer);
        let words = offer["command"].as_str().unwrap();
        let named = match verb {
            "accept_quote" => row["state"] == "open" && offer["ends"]["at"] == row["expires_utc"],
            "hire_crew" => words.ends_with(row["terms_hash"].as_str().unwrap()),
            "accept_survey" => row["can_take"] == true && words == "+survey/accept ahuna-a go",
            _ => row["accept_cmd"].is_string(),
        };
        assert!(named, "{offer} and {row}");
    }
    let fare = of(&told, "accept_fare").unwrap();
    assert_eq!(
        (&fare["row"], &fare["act"]),
        (&Value::Null, &json!("plain"))
    );
    assert_eq!(fare["can_accept"], true, "{fare}");
    assert!(fare["terms"]["fare_minor"].as_i64() > Some(0), "{fare}");
    assert_eq!(fare["terms"]["hull_name"], "Bar Moth");
    assert_eq!(fare["terms"]["to"]["port"], "stickney_port");
    let sample = json!({
        "schema": { "id": "panel.offers", "version": 1, "retain": "latest" },
        "offers": { "rows": told, "total": told.len(), "truncated": false },
    });
    hold_sample("panel_offers.json", &sample, &["/offers/rows"]).unwrap();

    // Out of the bar the fare stands and says why it cannot be taken. Those who are left behind offer
    // nothing: their rows are gone too. The survey and the price know no room.
    teleport(&mut rig.tw, reader, exchange);
    let away = rig.tw.panel_offers(reader);
    let fare_away = of(&away, "accept_fare").unwrap();
    assert_eq!(fare_away["can_accept"], false, "{fare_away}");
    let (said, _) = command(&mut rig, reader, fare["command"].as_str().unwrap());
    let why = fare_away["accept_blocked_text"].as_str().unwrap();
    assert_eq!(said.trim(), why, "the command says the same");
    assert_eq!((&fare_away["id"], away.len()), (&fare["id"], 3), "{away:?}");
    teleport(&mut rig.tw, reader, bar);

    // Each command takes its offer up. The hire has its story in `ex7_wages`.
    for verb in ["accept_quest", "accept_fare", "accept_survey"] {
        let before = rig.tw.panel_offers(reader);
        let offer = of(&before, verb).unwrap_or_else(|| panic!("no {verb}: {before:?}"));
        let line = offer["command"].as_str().unwrap();
        let (said, queued) = command(&mut rig, reader, line);
        assert!(!queued.is_empty(), "{line}: {said}");
        land_all(&mut rig, &queued);
        // What it leaves to the tick, as the escrow of a survey is.
        let (_, queued) = fire(&mut rig);
        land_all(&mut rig, &queued);
        let after = rig.tw.panel_offers(reader);
        let left = after.iter().any(|now| now["id"] == offer["id"]);
        assert!(!left, "{verb} was taken: {after:?}");
    }

    // Time ends the price.
    let price = of(&rig.tw.panel_offers(reader), "accept_quote").unwrap();
    let over = price["ends"]["at"].as_i64().unwrap();
    rig.tw.set_now(over);
    assert_eq!(of(&rig.tw.panel_offers(reader), "accept_quote"), None);
}

/// **An offer of somebody in the room is there while both are** (doc 53 unit CL.10a), on one connection:
/// it goes when the player or the person leaves, and it is back with them. No other offer stands that
/// would have the list read each second. A survey stands ten minutes after it was read, and then the
/// sources are left alone.
#[test]
fn an_offer_of_the_room_goes_and_comes_with_its_people() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 943);
    let _ = rig.tw.connect(reader);
    let ma = giver(&rig.tw, "quest.ma_connections");
    visit(&mut rig, reader, ma);
    let bar = rig.tw.world().get(reader).unwrap().location.unwrap();
    let exchange = station_room(&rig.tw, "ceres_port", "room.c07_exchange");
    assert_eq!(rig.tw.told_offers(reader), Some(Vec::new()), "the greeting");
    let verbs = |told: Option<Vec<Value>>| -> Vec<String> {
        let told = told.expect("a frame");
        let mut verbs: Vec<_> = told
            .iter()
            .map(|offer| offer["verb"].as_str().unwrap().to_owned())
            .collect();
        verbs.sort();
        verbs.dedup();
        verbs
    };

    let _ = command(&mut rig, reader, &format!("+quest/offer #{}", ma.0));
    assert_eq!(verbs(rig.tw.told_offers(reader)), ["accept_quest"]);
    for (who, home) in [(reader, bar), (ma, bar)] {
        teleport(&mut rig.tw, who, exchange);
        assert_eq!(rig.tw.told_offers(reader), Some(Vec::new()), "#{}", who.0);
        assert_eq!(rig.tw.told_offers(reader), None);
        teleport(&mut rig.tw, who, home);
        assert_eq!(verbs(rig.tw.told_offers(reader)), ["accept_quest"]);
    }

    let _ = command(&mut rig, reader, "+sortie/crew");
    assert_eq!(
        verbs(rig.tw.told_offers(reader)),
        ["accept_quest", "hire_crew"]
    );
    teleport(&mut rig.tw, reader, exchange);
    assert_eq!(rig.tw.told_offers(reader), Some(Vec::new()));
    teleport(&mut rig.tw, reader, bar);
    assert_eq!(
        verbs(rig.tw.told_offers(reader)),
        ["accept_quest", "hire_crew"]
    );

    teleport(&mut rig.tw, reader, exchange);
    let _ = run(&mut rig.tw, reader, "+survey ahuna-a");
    let told = rig.tw.told_offers(reader);
    let over = told.as_ref().unwrap()[0]["ends"]["at"].as_i64().unwrap();
    assert_eq!(verbs(told), ["accept_survey"]);
    rig.tw.set_now(over);
    assert_eq!(rig.tw.told_offers(reader), Some(Vec::new()));
    let due = mush_core::panel_offers::next_due_unix_ms(rig.tw.world());
    assert_eq!(due, None);
}
