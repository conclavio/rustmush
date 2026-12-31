//! **The people of a room as they come and go** (`tacsim.people`): each reader's frame is what a look
//! would show them, it comes at once, and nobody learns from it of somebody whom they do not see.

use super::onboarding_quests::{giver, visit};
use super::port_feed_samples::port_sample::hold_sample;
use super::*;
use crate::support::{mark_over, next_pushed, people_frames, people_pushed, with_ctx};
use mush_core::{
    DeliveryClass, EventHook, Flags, HookReadContext, ObjKind, Perceive, WorldEvent, contents_shown,
};
use serde_json::{Value, json};

const NOBODY: Vec<Value> = Vec::new();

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

/// The link of `who` ends, and their session with it.
fn cut_off(rig: &mut Rig, who: ObjId) -> Vec<(Audience, OutputEvent)> {
    let mut out = mush_core::Outbox::new();
    let mut fx = mush_core::Effects::new();
    let theirs = (1..=64).find(|conn| rig.tw.engine().actor_of(*conn) == Some(who));
    let down = mush_core::Inbound::ConnDown {
        conn: theirs.expect("a connection"),
        actor: who,
        reason: mush_core::DisconnectKind::Lost,
    };
    let gone = mush_core::Inbound::SessionGone { actor: who };
    for step in [down, gone] {
        rig.tw.engine_mut().step(step, &mut out, &mut fx);
    }
    out.take()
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
    let bar = people_pushed(&events, reader);
    assert_eq!(bar.len(), 1, "{bar:?}");
    assert!(!has(&bar[0], npc), "{bar:?}");
    assert_eq!(bar[0], looked(&mut rig, reader));
    let berth: Vec<bool> = people_pushed(&events, captain)
        .iter()
        .map(|row| has(row, npc))
        .collect();
    assert_eq!(berth, [true, false], "they come to the lock and go in");
    assert_eq!(people_pushed(&events, far), NOBODY);

    // A line to them is for nobody else in the bar (playtest report 16).
    let events = rig.tw.run(reader, "say Nadia Okafor-Sato, hi");
    let told = events.iter().any(|(audience, event)| {
        *audience == Audience::Actor(reader)
            && matches!(event, OutputEvent::Sys(line)
                if line.to_plain_text() == "Nadia Okafor-Sato is not here.")
    });
    assert!(told, "{events:?}");
}

/// **A frame is what a look shows this reader**: also of a player who comes, and one whose link ends. The
/// clients' tests read the sample.
#[test]
fn a_frame_is_what_a_look_shows() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let guest = pilot(&mut rig, "Guest", 203);
    let neighbor = pilot(&mut rig, "Neighbor", 204);
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let look = wears_a_look(&mut rig, neighbor);
    let concourse = station_room(&rig.tw, "ceres_port", "room.c04_concourse");
    let _ = sent_to(&mut rig, neighbor, concourse);
    visit(&mut rig, reader, ma);
    next_second(&mut rig);

    let events = sent_to(&mut rig, guest, bar);
    let rows = people_pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], guest));
    let players = json!([guest.to_string()]);
    assert_eq!(rows[0]["occupants"]["players"], players);
    assert_eq!(rows[0], looked(&mut rig, reader));
    // The door of the bar leads to the Concourse, and the look of a player there goes along.
    let whole = people_frames(&events, reader).remove(0);
    let next = &whole["next"][0];
    assert_eq!(next["entry"], "room.c04_concourse");
    assert_eq!(next["looks"], json!({ neighbor.to_string(): look }));
    let shown = [
        "/rooms",
        "/rooms/0/contents",
        "/rooms/0/occupants/npcs",
        "/next/0/contents",
        "/next/0/looks",
    ];
    hold_sample("tacsim_people.json", &whole, &shown).unwrap();
    // Whoever comes gets the room without themselves.
    assert_eq!(people_pushed(&events, guest), [looked(&mut rig, guest)]);

    let events = cut_off(&mut rig, guest);
    let rows = people_pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(!has(&rows[0], guest), "{rows:?}");
    let events = rig.tw.connect(guest);
    let rows = people_pushed(&events, reader);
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
    assert_eq!(people_pushed(&events, reader), NOBODY);
    let rows = people_pushed(&events, staff);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], ma), "{rows:?}");

    hide(&mut rig, ma, false);
    let (events, _) = fire(&mut rig);
    let rows = people_pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], ma), "{rows:?}");

    // A dark room shows its people to nobody.
    hide(&mut rig, bar, true);
    let _ = fire(&mut rig);
    let events = sent_to(&mut rig, ma, registry);
    assert_eq!(people_pushed(&events, reader), NOBODY);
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
        at_once += people_pushed(&events, reader).len();
    }
    assert_eq!(at_once, 4);
    // The last one at once had them here. They are gone, and the tick says so.
    let now = rig.tw.world().now() + 1;
    rig.tw.set_now(now);
    let events = rig.tw.fire_due(now * 1_000);
    let rows = people_pushed(&events, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(!has(&rows[0], ma), "{rows:?}");
}

/// The next second begins, and its ticks run.
fn next_tick(rig: &mut Rig) -> Vec<(Audience, OutputEvent)> {
    next_second(rig);
    let now = rig.tw.world().now();
    rig.tw.fire_due(now * 1_000)
}

/// **Two who are put into one room in one step see each other**, though the frame that tells the first of
/// the second goes out before the room view of that step, which waits for the commit.
#[test]
fn two_who_are_put_into_one_room_in_one_step_see_each_other() {
    let mut rig = stocked();
    let first = pilot(&mut rig, "First", 202);
    let second = pilot(&mut rig, "Second", 203);
    let registry = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    let gallery = station_room(&rig.tw, "ceres_port", "room.c01_berth_gallery");
    for who in [first, second] {
        let _ = sent_to(&mut rig, who, gallery);
    }
    let _ = next_tick(&mut rig);
    let mut events = with_ctx(&mut rig.tw, |ctx| {
        for who in [first, second] {
            ctx.w.move_to(who, registry).unwrap();
            ctx.emit_world_event(&WorldEvent::Moved {
                who,
                from: Some(gallery),
                to: registry,
            });
            ctx.show_room(who, registry);
        }
        ctx.out.take_classified()
    });
    events.sort_by_key(|(class, ..)| *class != DeliveryClass::BestEffort);

    // The client holds one room, and drops a frame for another.
    let mut screen = (gallery.to_string(), false);
    for (_, audience, event) in events {
        match event {
            OutputEvent::Room(view) if audience == Audience::Actor(first) => {
                let there = view.contents.iter().any(|one| one.id == second.to_string());
                screen = (view.id.to_string(), there);
            }
            event => {
                for row in people_pushed(&[(audience, event)], first) {
                    if row["room_id"] == screen.0.as_str() {
                        screen.1 = has(&row, second);
                    }
                }
            }
        }
    }
    assert_eq!(screen, (registry.to_string(), false), "the late view");
    let rows = people_pushed(&next_tick(&mut rig), first);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], second), "{rows:?}");
    // Once is enough.
    assert_eq!(people_pushed(&next_tick(&mut rig), first), NOBODY);
}

/// **A look while the room waits for the tick** shows a state that no frame told. When the people are then
/// as in the last frame again, the tick still sends them.
#[test]
fn a_look_between_two_frames_does_not_keep_the_wrong_people() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let ma = giver(&rig.tw, "quest.ma_connections");
    let bar = rig.tw.world().get(ma).unwrap().location.unwrap();
    let registry = station_room(&rig.tw, "ceres_port", "room.c05_registry");
    visit(&mut rig, reader, ma);
    let _ = next_tick(&mut rig);
    next_second(&mut rig);
    // Four at once, and the fifth waits.
    for to in [registry, bar, registry, bar, registry] {
        let _ = sent_to(&mut rig, ma, to);
    }
    assert!(!has(&looked(&mut rig, reader), ma));
    let events = sent_to(&mut rig, ma, bar);
    assert_eq!(people_pushed(&events, reader), NOBODY);
    let rows = people_pushed(&next_tick(&mut rig), reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert!(has(&rows[0], ma), "{rows:?}");
}

// ---- the next rooms ---------------------------------------------------------------------

/// `who` saves a look of their own.
fn wears_a_look(rig: &mut Rig, who: ObjId) -> String {
    use tacsim::avatar::{AvatarArchetype, AvatarSpec};
    let look = AvatarSpec::default_for(AvatarArchetype::Astra).to_wire();
    let _ = rig.tw.run(who, &format!("+avatar/set {look}"));
    look
}

/// The room of Ceres Freeport by the entry that made it.
fn ceres(rig: &Rig, entry: &str) -> ObjId {
    station_room(&rig.tw, "ceres_port", entry)
}

/// The rows of the next rooms that `reader` has now. After a look the tick always sends a frame.
fn beside(rig: &mut Rig, reader: ObjId) -> Vec<Value> {
    let _ = rig.tw.run(reader, "look");
    let mut frames = next_pushed(&next_tick(rig), reader);
    frames.pop().expect("a frame after a look")
}

/// The entries of the rows that have `who`.
fn entries_with(rows: &[Value], who: ObjId) -> Vec<String> {
    let rows = rows.iter().filter(|row| has(row, who));
    rows.map(|row| row["entry"].as_str().unwrap().to_owned())
        .collect()
}

fn flag(rig: &mut Rig, what: ObjId, flag: Flags, on: bool) {
    rig.tw.world_mut().set_flag(what, flag, on).unwrap();
}

/// The exit from one room to another.
fn way(rig: &Rig, from: ObjId, to: ObjId) -> ObjId {
    let w = rig.tw.world();
    let mut exits = w.exits_of(from).iter().copied();
    exits
        .find(|&exit| w.get(exit).unwrap().destination == Some(to))
        .expect("a way")
}

/// Lock `exit` for everybody but God.
fn lock(rig: &mut Rig, exit: ObjId) {
    let lock = mush_core::lock::parse_lock("#1", |_| None).unwrap();
    let exit = rig.tw.world_mut().get_mut(exit).unwrap();
    exit.locks.insert(mush_core::lock::LockType::Basic, lock);
}

/// Hides one person from everybody else.
struct Cloak(ObjId);

impl EventHook for Cloak {
    fn perceives(&self, _: &HookReadContext<'_>, observer: ObjId, subject: ObjId) -> Perceive {
        if subject == self.0 && observer != subject {
            Perceive::Conceal
        } else {
            Perceive::Abstain
        }
    }
}

/// **A row of a next room has whom a look from the door would show**, and says where it is.
#[test]
fn a_next_room_has_the_people_whom_this_reader_sees_there() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let other = pilot(&mut rig, "Other", 203);
    let look = wears_a_look(&mut rig, other);
    let arrivals = ceres(&rig, "room.c03_arrivals");
    let _ = sent_to(&mut rig, other, arrivals);
    let ball = with_ctx(&mut rig.tw, |ctx| {
        ctx.w
            .create(ObjKind::Thing, "ball", GOD, Some(arrivals))
            .unwrap()
    });
    let rows = beside(&mut rig, reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    let row = &rows[0];
    assert_eq!(row["room_id"], arrivals.to_string());
    assert_eq!(row["pack"], "neighborhood.ceres_freeport");
    assert_eq!(row["entry"], "room.c03_arrivals");
    assert_eq!(
        row["name"],
        rig.tw.world().get(arrivals).unwrap().name.as_str()
    );
    assert_eq!(row["looks"], json!({ other.to_string(): look }));
    assert_eq!(row["occupants"]["players"], json!([other.to_string()]));
    let shown = with_ctx(&mut rig.tw, |ctx| {
        contents_shown(ctx.w, reader, arrivals, |who| ctx.can_perceive(reader, who))
    });
    assert!(shown.contains(&ball) && !has(row, ball), "no things: {row}");
    let kinds = row["occupants"].as_object().unwrap();
    let listed: BTreeSet<&str> = kinds
        .values()
        .flat_map(|ids| ids.as_array().unwrap())
        .map(|id| id.as_str().unwrap())
        .collect();
    assert!(kinds.keys().all(|kind| kind == "npcs" || kind == "players"));
    let shown: Vec<String> = shown.iter().map(ObjId::to_string).collect();
    let expected: Vec<&String> = shown
        .iter()
        .filter(|id| listed.contains(id.as_str()))
        .collect();
    let given = row["contents"].as_array().unwrap().iter();
    let given: Vec<&str> = given.map(|one| one["id"].as_str().unwrap()).collect();
    assert_eq!(given, expected);
}

/// **Nothing is told of somebody unseen next door**: no row, and no frame when they come. A dark room, an
/// opaque room and a room where nobody is are the same to the reader.
#[test]
fn a_person_unseen_next_door_causes_no_row_and_no_frame() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let staff = pilot(&mut rig, "Staff", 203);
    let other = pilot(&mut rig, "Other", 204);
    let person = rig.tw.world_mut().get_mut(staff).unwrap();
    person.powers.insert(mush_core::Powers::SEE_HIDDEN);
    let arrivals = ceres(&rig, "room.c03_arrivals");
    let far = ceres(&rig, "room.c08_chandlery");
    let _ = sent_to(&mut rig, other, far);
    flag(&mut rig, other, Flags::DARK, true);
    let before = beside(&mut rig, reader);
    let _ = beside(&mut rig, staff);

    let _ = sent_to(&mut rig, other, arrivals);
    let events = next_tick(&mut rig);
    assert_eq!(people_pushed(&events, reader), NOBODY);
    let rows = next_pushed(&events, staff).remove(0);
    assert_eq!(entries_with(&rows, other), ["room.c03_arrivals"]);
    assert_eq!(beside(&mut rig, reader), before);

    // They show themselves: the port tick tells of it.
    flag(&mut rig, other, Flags::DARK, false);
    let (events, _) = fire(&mut rig);
    let rows = next_pushed(&events, reader).remove(0);
    assert_eq!(entries_with(&rows, other), ["room.c03_arrivals"]);
    for hidden in [Flags::DARK, Flags::OPAQUE] {
        flag(&mut rig, arrivals, hidden, true);
        assert_eq!(beside(&mut rig, reader), NOBODY, "{hidden:?}");
        flag(&mut rig, arrivals, hidden, false);
        assert_eq!(beside(&mut rig, reader).len(), 1);
    }
    // Whom a module hides is hidden through the door too.
    let registry = &mut rig.tw.engine_mut().registry;
    mush_core::module::Registrar::new(registry, "test_cloak").hook(
        mush_core::module::HookPoint::Perceive,
        Arc::new(Cloak(other)),
    );
    let rows = beside(&mut rig, reader);
    assert_eq!(entries_with(&rows, other), [""; 0], "{rows:?}");
}

/// **A player who is off is in no next room**, and is there again when they come on.
#[test]
fn a_player_who_is_off_is_not_next_door() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let other = pilot(&mut rig, "Other", 203);
    let arrivals = ceres(&rig, "room.c03_arrivals");
    let _ = sent_to(&mut rig, other, arrivals);
    assert_eq!(entries_with(&beside(&mut rig, reader), other).len(), 1);
    let _ = cut_off(&mut rig, other);
    let rows = next_pushed(&next_tick(&mut rig), reader).remove(0);
    assert_eq!(entries_with(&rows, other), [""; 0]);
    let _ = rig.tw.connect(other);
    let rows = next_pushed(&next_tick(&mut rig), reader).remove(0);
    assert_eq!(entries_with(&rows, other), ["room.c03_arrivals"]);
}

/// **Only a step on one floor counts**: not the stair, not the staff ladder, not the way from Limbo. A
/// door that is locked now shows nobody.
#[test]
fn a_stair_a_hidden_way_and_a_locked_door_show_nobody() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let other = pilot(&mut rig, "Other", 203);
    let [registry, arrivals] = ["room.c05_registry", "room.c03_arrivals"].map(|e| ceres(&rig, e));
    let ways = [
        (arrivals, ceres(&rig, "room.c14_dockmaster")),
        (registry, ceres(&rig, "room.c16_authority")),
        (mush_core::LIMBO, arrivals),
    ];
    for (from, to) in ways {
        let _ = sent_to(&mut rig, reader, from);
        let _ = sent_to(&mut rig, other, to);
        let rows = beside(&mut rig, reader);
        assert_eq!(entries_with(&rows, other), [""; 0], "{from} to {to}");
    }
    // Nor for staff, who could climb the ladder.
    let _ = sent_to(&mut rig, reader, registry);
    let _ = sent_to(&mut rig, other, ways[1].1);
    let person = rig.tw.world_mut().get_mut(reader).unwrap();
    person
        .powers
        .insert(mush_core::Powers::SIM_ADMIN | mush_core::Powers::SEE_HIDDEN);
    assert_eq!(entries_with(&beside(&mut rig, reader), other), [""; 0]);
    rig.tw.world_mut().get_mut(reader).unwrap().powers = mush_core::Powers::empty();

    let _ = sent_to(&mut rig, other, arrivals);
    assert_eq!(entries_with(&beside(&mut rig, reader), other).len(), 1);
    // A door that the reader does not see tells them nothing either.
    let door = way(&rig, registry, arrivals);
    flag(&mut rig, door, Flags::DARK, true);
    assert_eq!(beside(&mut rig, reader), NOBODY);
    flag(&mut rig, door, Flags::DARK, false);
    assert_eq!(entries_with(&beside(&mut rig, reader), other).len(), 1);
    lock(&mut rig, door);
    let (events, _) = fire(&mut rig);
    assert_eq!(next_pushed(&events, reader), [NOBODY]);
}

/// **Aboard a ship each compartment one exit away counts**, by the word of its template. Whoever is
/// outside sees nobody in her, and nobody in her sees the station.
#[test]
fn aboard_a_ship_the_next_compartments_show_their_people() {
    let mut rig = stocked();
    let (captain, row) = passengers::charter(&mut rig, "Captain", 201, "Passenger Moth");
    let outside = pilot(&mut rig, "Outside", 202);
    let mate = pilot(&mut rig, "Mate", 203);
    let gallery = ceres(&rig, "room.c01_berth_gallery");
    let _ = sent_to(&mut rig, outside, gallery);
    let deck = |entry: &str| ObjId(row.rooms[&cid(entry)]);
    for (who, entry) in [(captain, "airlock"), (mate, "passage")] {
        teleport(&mut rig.tw, who, deck(entry));
    }
    for (reader, other, entry) in [(captain, mate, "passage"), (mate, captain, "airlock")] {
        let rows = beside(&mut rig, reader);
        assert_eq!(entries_with(&rows, other), [entry]);
        let with = rows.iter().find(|row| has(row, other)).unwrap();
        assert!(with.get("pack").is_none(), "{with}");
        assert_eq!(with["room_id"], deck(entry).to_string());
        assert_eq!(entries_with(&rows, outside), [""; 0]);
    }
    // Another deck counts, two exits do not.
    teleport(&mut rig.tw, mate, deck("bridge"));
    assert_eq!(entries_with(&beside(&mut rig, captain), mate), [""; 0]);
    teleport(&mut rig.tw, captain, deck("passage"));
    assert_eq!(entries_with(&beside(&mut rig, captain), mate), ["bridge"]);
    let rows = beside(&mut rig, outside);
    assert_eq!(entries_with(&rows, captain), [""; 0]);
    // A locked hatch shows nobody.
    let hatch = way(&rig, deck("passage"), deck("bridge"));
    lock(&mut rig, hatch);
    assert_eq!(entries_with(&beside(&mut rig, captain), mate), [""; 0]);
}

/// **A step between the own room and the next** is one frame at once, with both.
#[test]
fn a_step_through_the_door_is_one_frame_with_both_rooms() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let other = pilot(&mut rig, "Other", 203);
    let _ = next_tick(&mut rig);
    next_second(&mut rig);
    for (way, here) in [("s", false), ("n", true)] {
        let events = rig.tw.run(other, way);
        let own = people_pushed(&events, reader);
        let next = next_pushed(&events, reader);
        assert_eq!((own.len(), next.len()), (1, 1), "{way}");
        assert_eq!(has(&own[0], other), here, "{way}");
        let there: &[&str] = if here { &[] } else { &["room.c03_arrivals"] };
        assert_eq!(entries_with(&next[0], other), there, "{way}");
    }
}

/// **A step next door that does not touch the own room waits for the tick**, and many are one frame.
#[test]
fn steps_beyond_the_door_come_with_the_tick() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let other = pilot(&mut rig, "Other", 203);
    let [arrivals, concourse] = ["room.c03_arrivals", "room.c04_concourse"].map(|e| ceres(&rig, e));
    let _ = sent_to(&mut rig, other, concourse);
    let _ = beside(&mut rig, reader);
    next_second(&mut rig);
    for step in 0..21 {
        let to = if step % 2 == 0 { arrivals } else { concourse };
        let events = sent_to(&mut rig, other, to);
        assert_eq!(people_pushed(&events, reader), NOBODY);
    }
    let rows = next_pushed(&next_tick(&mut rig), reader);
    assert_eq!(rows.len(), 1, "{rows:?}");
    assert_eq!(entries_with(&rows[0], other), ["room.c03_arrivals"]);
}

/// **The reader who goes through the door** has the rows of the new room with the next tick, and so has
/// one who comes back after a lost connection.
#[test]
fn a_reader_who_moves_or_comes_back_has_the_next_rooms() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let other = pilot(&mut rig, "Other", 203);
    let mut events = rig.tw.run(reader, "s");
    events.extend(next_tick(&mut rig));
    let last = next_pushed(&events, reader).pop().unwrap();
    assert_eq!(entries_with(&last, other), ["room.c05_registry"]);
    let _ = cut_off(&mut rig, reader);
    let mut events = rig.tw.connect(reader);
    events.extend(next_tick(&mut rig));
    let last = next_pushed(&events, reader).pop().unwrap();
    assert_eq!(entries_with(&last, other), ["room.c05_registry"]);
}

/// **Whoever is next door is not present**: no mark over them, and nothing of them in the room view.
#[test]
fn a_neighbor_is_not_present() {
    let mut rig = stocked();
    let reader = pilot(&mut rig, "Reader", 202);
    let ma = giver(&rig.tw, "quest.ma_connections");
    visit(&mut rig, reader, ma);
    assert!(mark_over(&mut rig.tw, reader, ma).is_some());
    let concourse = ceres(&rig, "room.c04_concourse");
    let _ = sent_to(&mut rig, reader, concourse);
    let rows = beside(&mut rig, reader);
    assert_eq!(entries_with(&rows, ma), ["room.c10_slack_line"]);
    assert!(mark_over(&mut rig.tw, reader, ma).is_none());
    let view = looked(&mut rig, reader);
    assert!(!has(&view, ma), "{view}");
    assert!(!view["occupants"].to_string().contains(&ma.to_string()));
}
