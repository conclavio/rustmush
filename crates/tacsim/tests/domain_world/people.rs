//! **The people of a room as they come and go** (`tacsim.people`): each reader's frame is what a look
//! would show them, it comes at once, and nobody learns from it of somebody whom they do not see.

use super::onboarding_quests::{giver, visit};
use super::port_feed_samples::port_sample::hold_sample;
use super::*;
use mush_core::{Flags, ObjKind};
use serde_json::{Value, json};

const NOBODY: Vec<Value> = Vec::new();

/// The one row of each frame that `events` push to `reader`.
fn pushed(events: &[(Audience, OutputEvent)], reader: ObjId) -> Vec<Value> {
    let rows = events.iter().filter_map(|(audience, event)| match event {
        OutputEvent::Panel { feed, data, .. }
            if feed == "tacsim.people" && *audience == Audience::Actor(reader) =>
        {
            let rows = data["rooms"].as_array().expect("the rooms of a frame");
            assert_eq!(rows.len(), 1, "only the reader's own room: {data}");
            Some(rows[0].clone())
        }
        _ => None,
    });
    rows.collect()
}

/// The same row, made of the room view that `reader` gets when they look.
fn looked(rig: &mut Rig, reader: ObjId) -> Value {
    let seen = rig.tw.run(reader, "look");
    let room = seen.iter().find_map(|(_, event)| match event {
        OutputEvent::Room(room) => Some(room),
        _ => None,
    });
    let room = room.expect("a look shows the room");
    let none = json!({});
    json!({
        "room_id": room.id,
        "contents": room.contents,
        "occupants": room.ambient.get("occupants").unwrap_or(&none),
    })
}

fn has(row: &Value, who: ObjId) -> bool {
    let contents = row["contents"].as_array().unwrap();
    contents.iter().any(|one| one["id"] == who.to_string())
}

/// `who` goes to `room` by the hand of staff.
fn sent_to(rig: &mut Rig, who: ObjId, room: ObjId) -> Vec<(Audience, OutputEvent)> {
    rig.tw
        .run(GOD, &format!("@teleport #{}=#{}", who.0, room.0))
}

/// The next second begins.
fn next_second(rig: &mut Rig) {
    let now = rig.tw.world().now();
    rig.tw.set_now(now + 1);
}

/// **A traveler who goes aboard leaves the bar for everybody there at once** (playtest report 19), and
/// the captain at the berth sees them come and go. Whoever is in another room hears nothing.
#[test]
fn a_traveler_who_goes_aboard_leaves_the_bar_for_everybody_there() {
    let mut rig = stocked();
    let (captain, _) = passengers::charter(&mut rig, "Captain", 201, "Passenger Moth");
    let reader = pilot(&mut rig, "Reader", 202);
    let far = pilot(&mut rig, "Far", 203);
    let npc = mush_atlas::travel::latched_object(
        rig.tw.world(),
        &mush_atlas::RecordKey::new(cid("tacsim.passengers.ceres"), cid("npc.nadia_okafor_sato")),
    )
    .unwrap();
    visit(&mut rig, captain, npc);
    visit(&mut rig, reader, npc);
    let registry = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    let _ = sent_to(&mut rig, far, registry);
    let _ = passengers::book(&mut rig, captain, npc, "300");
    let gallery = station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    let _ = sent_to(&mut rig, captain, gallery);
    next_second(&mut rig);

    let events = rig.tw.run(captain, &format!("+passage/board #{}", npc.0));
    let bar = pushed(&events, reader);
    assert_eq!(bar.len(), 1, "{bar:?}");
    assert!(!has(&bar[0], npc), "{bar:?}");
    assert_eq!(bar[0], looked(&mut rig, reader));
    let berth: Vec<bool> = pushed(&events, captain)
        .iter()
        .map(|row| has(row, npc))
        .collect();
    assert_eq!(berth, [true, false], "they come to the lock and go in");
    assert_eq!(pushed(&events, far), NOBODY);
}

/// **A frame is what a look shows this reader**: also of a player who comes, and one whose link ends. The
/// clients' tests read the sample.
#[test]
fn a_frame_is_what_a_look_shows() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let guest = pilot(&mut rig, "Guest", 203);
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    visit(&mut rig, reader, ma);
    next_second(&mut rig);

    let events = sent_to(&mut rig, guest, bar);
    let rows = pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], guest));
    let players = json!([guest.to_string()]);
    assert_eq!(rows[0]["occupants"]["players"], players);
    assert_eq!(rows[0], looked(&mut rig, reader));
    let whole = events.iter().find_map(|(audience, event)| match event {
        OutputEvent::Panel { feed, data, .. }
            if feed == "tacsim.people" && *audience == Audience::Actor(reader) =>
        {
            Some(data.clone())
        }
        _ => None,
    });
    let shown = ["/rooms", "/rooms/0/contents", "/rooms/0/occupants/npcs"];
    hold_sample("tacsim_people.json", &whole.unwrap(), &shown).unwrap();
    // Whoever comes gets the room without themselves.
    assert_eq!(pushed(&events, guest), [looked(&mut rig, guest)]);

    let mut out = mush_core::Outbox::new();
    let mut fx = mush_core::Effects::new();
    let theirs = (1..=64).find(|conn| rig.tw.engine().actor_of(*conn) == Some(guest));
    let down = mush_core::Inbound::ConnDown {
        conn: theirs.expect("the guest's connection"),
        actor: guest,
        reason: mush_core::DisconnectKind::Lost,
    };
    let gone = mush_core::Inbound::SessionGone { actor: guest };
    for step in [down, gone] {
        rig.tw.engine_mut().step(step, &mut out, &mut fx);
    }
    let events = out.take();
    let rows = pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(!has(&rows[0], guest), "{rows:?}");
    let events = rig.tw.connect(guest);
    let rows = pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], guest), "{rows:?}");
}

/// **Somebody who comes or goes unseen causes no frame**, or the frame itself would tell of them. Staff
/// who see hidden things get theirs, and a person who shows themselves is there with the port tick.
#[test]
fn a_hidden_person_causes_no_frame() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let staff = pilot(&mut rig, "Staff", 203);
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let registry = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    let person = rig.tw.world_mut().get_mut(staff).unwrap();
    person.powers.insert(mush_core::Powers::SEE_HIDDEN);
    for who in [reader, staff] {
        visit(&mut rig, who, ma);
    }
    let hide = |rig: &mut Rig, who: ObjId, hidden: bool| {
        let w = rig.tw.world_mut();
        w.set_flag(who, Flags::DARK, hidden).unwrap();
    };
    let _ = sent_to(&mut rig, ma, registry);
    hide(&mut rig, ma, true);
    next_second(&mut rig);

    let events = sent_to(&mut rig, ma, bar);
    assert_eq!(pushed(&events, reader), NOBODY);
    let rows = pushed(&events, staff);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], ma), "{rows:?}");

    hide(&mut rig, ma, false);
    let (events, _) = fire(&mut rig);
    let rows = pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], ma), "{rows:?}");

    // A dark room shows its people to nobody.
    hide(&mut rig, bar, true);
    let _ = fire(&mut rig);
    let events = sent_to(&mut rig, ma, registry);
    assert_eq!(pushed(&events, reader), NOBODY);
}

/// **A crowd at the door has a bound**: four times in one second at once, and the last state with the
/// tick after it.
#[test]
fn a_room_with_much_coming_and_going_waits_for_the_tick() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let registry = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    visit(&mut rig, reader, ma);
    assert_eq!(rig.tw.world().get(ma).unwrap().kind, ObjKind::Npc);
    next_second(&mut rig);
    let mut at_once = 0;
    for step in 0..7 {
        let to = if step % 2 == 0 { registry } else { bar };
        let events = sent_to(&mut rig, ma, to);
        at_once += pushed(&events, reader).len();
    }
    assert_eq!(at_once, 4);
    // The last one at once had them here. They are gone, and the tick says so.
    let now = rig.tw.world().now() + 1;
    rig.tw.set_now(now);
    let events = rig.tw.fire_due(now * 1_000);
    let rows = pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(!has(&rows[0], ma), "{rows:?}");
}
