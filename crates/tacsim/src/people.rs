//! **Who is in the room, as it changes** (`tacsim.people`). A room view is sent to a player who moves or
//! looks. Nobody sent one when somebody else walked in or out, so a graphical client kept the figure of a
//! person who had left. This feed sends the people of the room again, with no line of text.
//!
//! **What a reader gets is what their room view would show**: [`contents_shown`] decides both, for this
//! reader. A frame goes out only when it is another than the last, so somebody who comes in unseen causes
//! none: a frame without a change would tell of them.
//!
//! The server pushes to the players in a room that somebody left or entered, at once. After
//! [`AT_ONCE`] times in one second the room waits for the tick, which sends the last state once. The port
//! tick looks at everybody, for what no event tells: a person who was hidden, a new name, a lock on a
//! door. Nothing is stored, and there is nothing to ask for: a client starts from the room view.
//!
//! **The people of the next rooms** go along under a key of their own, `next`. They are not present: the
//! talk, the marks and the targets of a client read `rooms`. A room is next when an exit that the reader
//! sees leads there and they could step through it now, by the same checks as the step itself
//! ([`mush_atlas::next_through`]). A room without a row can be empty, dark, locked or private, and
//! nothing says which. The tick tells the readers beside a room of who came and went there.
//!
//! A room view and a frame of one step can come in either order: the view waits for the commit, and a
//! frame does not. So the tick sends the people once more to whoever got a room view. The look is their
//! own, so this frame tells them of nobody.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::{Arc, Mutex, PoisonError};
use std::time::Duration;

use mush_core::module::{
    EventHook, HookPoint, HookReadContext, ModError, Registrar, SceneId, TickCadence, WorldEvent,
    WorldEventKind, WorldObserver,
};
use mush_core::{
    Audience, Ctx, DeliveryClass, ObjId, ObjKind, World, contents_shown, exits_shown, obj_ref,
};
use mush_proto::{ObjRef, OutputEvent, PanelFrameKind};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::avatar::read_avatar_spec;
use crate::port::ship::hull_of_room;

/// The feed that says who is in the reader's room.
pub const PEOPLE_FEED: &str = "tacsim.people";
/// Schema version for `tacsim.people`.
pub const PEOPLE_SCHEMA_VERSION: u32 = 1;

/// How often in one second a room's people are sent at once (provisional). More changes than this wait
/// for the tick, so that a crowd at a door does not cost a frame for each reader and each step.
pub const AT_ONCE: u32 = 4;

/// The tick for the rooms that wait, and how often it runs (provisional).
const TICK: &str = "tacsim_people";
const TICK_PERIOD: Duration = Duration::from_secs(1);

/// What was sent, and what waits.
#[derive(Clone, Default)]
struct Sent {
    /// The frame that each player who is on got last.
    frames: BTreeMap<ObjId, Value>,
    /// The second that `rooms` counts.
    second: i64,
    /// How often each room was sent in that second.
    rooms: BTreeMap<ObjId, u32>,
    /// The rooms that changed after that.
    late: BTreeSet<ObjId>,
    /// The rooms that somebody left or entered since the last tick, for the readers in the rooms beside.
    near: BTreeSet<ObjId>,
}

impl Sent {
    /// Whether `room` may be sent now. If not, it waits for the tick.
    fn may_send(&mut self, room: ObjId, now: i64) -> bool {
        if self.second != now {
            self.second = now;
            self.rooms.clear();
        }
        let sent = self.rooms.entry(room).or_default();
        if *sent >= AT_ONCE {
            self.late.insert(room);
            return false;
        }
        *sent += 1;
        true
    }
}

/// Who got a room view since the last tick. The hook cannot write to the world, so it notes them here.
#[derive(Clone, Default)]
struct Looked(Arc<Mutex<BTreeSet<ObjId>>>);

impl EventHook for Looked {
    fn room_ambient(
        &self,
        _ctx: &HookReadContext<'_>,
        looker: ObjId,
        _room: ObjId,
    ) -> Vec<(SmolStr, Value)> {
        let mut looked = self.0.lock().unwrap_or_else(PoisonError::into_inner);
        looked.insert(looker);
        Vec::new()
    }
}

/// Register the feed and what makes it look again.
///
/// # Errors
///
/// [`ModError`] if a name is already taken.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    // Push only, so the handle is dropped: a subscribe gets the engine's "subscribed" line.
    drop(reg.panel_feed(PEOPLE_FEED)?);
    reg.state(Sent::default());
    let observer: Arc<dyn WorldObserver> = Arc::new(on_event);
    reg.subscribe_moved(TICK, 1, Arc::clone(&observer))?;
    reg.subscribe(WorldEventKind::Connected, Arc::clone(&observer));
    reg.subscribe(WorldEventKind::Disconnected, observer);
    let looked = Looked::default();
    reg.hook(HookPoint::RoomAmbient, Arc::new(looked.clone()));
    reg.tick(
        TICK,
        TickCadence::Coarse(TICK_PERIOD),
        Arc::new(
            move |ctx: &mut Ctx<'_>, _tag: &str, _scene: Option<SceneId>| {
                send_late(ctx, &looked);
            },
        ),
    )
}

/// Whether `who` is a player, on or not.
pub(crate) fn is_player(w: &World, who: ObjId) -> bool {
    w.get(who)
        .is_some_and(|object| object.kind == ObjKind::Player)
}

/// Whether `who` is a player who is on.
fn is_reader(w: &World, who: ObjId) -> bool {
    w.is_connected(who) && is_player(w, who)
}

/// The rows of the rooms next to `here`, where `reader` stands: the people whom they would see there. It
/// asks about a way only after that way is known to be a step, for a hook of `MoveAttempt` can act.
fn next_rooms(ctx: &Ctx<'_>, reader: ObjId, here: ObjId) -> Vec<Value> {
    let w = &*ctx.w;
    let ship = mush_sim::anchored_space_of(w, here).and_then(|_| hull_of_room(w, here));
    let mut done = BTreeSet::from([here]);
    let mut rows = Vec::new();
    for exit in exits_shown(w, reader, here) {
        let Some(to) = w.get(exit).and_then(|way| way.destination) else {
            continue;
        };
        if done.contains(&to) {
            continue;
        }
        // No exit joins a ship and a station, and a hull's own exits are no portals.
        let found = match &ship {
            Some((hull, _)) => hull
                .row
                .rooms
                .iter()
                .find(|(_, room)| **room == to.0)
                .filter(|_| ctx.authorize_traversal(reader, Some(exit), to).is_ok())
                .map(|(entry, _)| (None, entry.clone())),
            None => mush_atlas::next_through(ctx, reader, exit)
                .map(|(_, key)| (Some(key.pack), key.entry)),
        };
        // A second way to the room may be open where this one is not.
        let Some((pack, entry)) = found else { continue };
        done.insert(to);
        let shown = contents_shown(w, reader, to, |who| ctx.can_perceive(reader, who));
        let mut occupants = mush_npc::occupants(w, &shown);
        occupants.retain(|kind, _| kind == "npcs" || kind == "players");
        let is_in = |kind: &str, who: ObjId| {
            let ids = occupants.get(kind).and_then(Value::as_array);
            ids.is_some_and(|ids| ids.contains(&json!(who.to_string())))
        };
        let people: Vec<ObjId> = shown
            .into_iter()
            .filter(|&who| is_in("npcs", who) || is_in("players", who))
            .collect();
        if people.is_empty() {
            continue;
        }
        let looks: BTreeMap<String, String> = people
            .iter()
            .filter(|&&who| is_in("players", who))
            .filter_map(|&who| Some((who.to_string(), read_avatar_spec(w, who)?)))
            .collect();
        let contents: Vec<ObjRef> = people.iter().map(|&who| obj_ref(w, who)).collect();
        let mut row = json!({
            "room_id": to.to_string(),
            "name": w.get(to).map(|room| room.name.as_str()),
            "entry": entry,
            "contents": contents,
            "occupants": occupants,
        });
        if let Some(pack) = pack {
            row["pack"] = json!(pack);
        }
        if !looks.is_empty() {
            row["looks"] = json!(looks);
        }
        rows.push(row);
    }
    rows
}

/// What `reader` sees where they stand, or `None` when they stand nowhere. `rooms` has one row, their own
/// room. Its keys are those of a room view, so a client puts them into the view that it holds. `next` has
/// the people of the rooms beside it, and is left out when there are none.
fn frame(ctx: &Ctx<'_>, reader: ObjId) -> Option<Value> {
    let w = &*ctx.w;
    let room = w.get(reader)?.location?;
    let shown = contents_shown(w, reader, room, |who| ctx.can_perceive(reader, who));
    let contents: Vec<ObjRef> = shown.iter().map(|&who| obj_ref(w, who)).collect();
    let mut data = json!({
        "schema": { "id": PEOPLE_FEED, "version": PEOPLE_SCHEMA_VERSION, "retain": "latest" },
        "rooms": [{
            "room_id": room.to_string(),
            "contents": contents,
            "occupants": mush_npc::occupants(w, &shown),
        }],
    });
    let next = next_rooms(ctx, reader, room);
    if !next.is_empty() {
        data["next"] = json!(next);
    }
    Some(data)
}

/// Send `reader` the people of their room and of the next ones, unless they have them.
fn push(ctx: &mut Ctx<'_>, reader: ObjId) {
    let Some(data) = frame(ctx, reader) else {
        return;
    };
    let Some(sent) = ctx.w.module_state_mut::<Sent>() else {
        return;
    };
    if sent.frames.get(&reader) == Some(&data) {
        return;
    }
    sent.frames.insert(reader, data.clone());
    // `BestEffort`: the tick can share its step with another tick's write. A frame that waited for that
    // write would be lost with it, and `Sent` would hold back the next.
    ctx.out.push_classified(
        DeliveryClass::BestEffort,
        Audience::Actor(reader),
        OutputEvent::Panel {
            feed: SmolStr::new_static(PEOPLE_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        },
    );
}

/// Somebody came into `room` or left it: tell the players there, now or with the tick.
fn changed(ctx: &mut Ctx<'_>, room: ObjId) {
    let readers: Vec<ObjId> = ctx
        .w
        .contents_of(room)
        .iter()
        .copied()
        .filter(|&who| is_reader(ctx.w, who))
        .collect();
    let now = ctx.w.now();
    if readers.is_empty()
        || !ctx
            .w
            .module_state_mut::<Sent>()
            .is_some_and(|sent| sent.may_send(room, now))
    {
        return;
    }
    for reader in readers {
        push(ctx, reader);
    }
}

/// Note that somebody came into `room` or left it, for the readers in the rooms beside.
fn note_near(ctx: &mut Ctx<'_>, room: ObjId) {
    if let Some(sent) = ctx.w.module_state_mut::<Sent>() {
        sent.near.insert(room);
    }
}

fn on_event(ctx: &mut Ctx<'_>, event: &WorldEvent) {
    match event {
        WorldEvent::Moved { who, from, to } => {
            if ctx.w.get(*who).is_some_and(|one| one.kind.is_actor()) {
                for room in from.iter().chain([to]) {
                    note_near(ctx, *room);
                }
            }
            for room in from.iter().chain([to]) {
                changed(ctx, *room);
            }
        }
        WorldEvent::Connected { who } | WorldEvent::Disconnected { who } => {
            // The next connection starts from a room view of its own.
            if let Some(sent) = ctx.w.module_state_mut::<Sent>() {
                sent.frames.remove(who);
            }
            if let Some(room) = ctx.w.get(*who).and_then(|object| object.location) {
                note_near(ctx, room);
                changed(ctx, room);
            }
        }
        _ => {}
    }
}

/// The tick: the rooms that changed too often to be sent at once, the readers beside a room that changed,
/// and those who got a room view.
fn send_late(ctx: &mut Ctx<'_>, looked: &Looked) {
    let looked = std::mem::take(&mut *looked.0.lock().unwrap_or_else(PoisonError::into_inner));
    let Some(sent) = ctx.w.module_state_mut::<Sent>() else {
        return;
    };
    // Their client shows that view, and not the last frame.
    sent.frames.retain(|reader, _| !looked.contains(reader));
    let late = std::mem::take(&mut sent.late);
    let near = std::mem::take(&mut sent.near);
    for room in late {
        changed(ctx, room);
    }
    let w = &*ctx.w;
    let beside: BTreeSet<ObjId> = near
        .iter()
        .flat_map(|&room| w.exits_of(room))
        .filter_map(|&exit| w.get(exit)?.destination)
        .collect();
    let mut readers = looked;
    readers.extend(beside.iter().flat_map(|&room| w.contents_of(room)));
    readers.retain(|&who| is_reader(w, who));
    for reader in readers {
        push(ctx, reader);
    }
}

/// Send everybody who is on what changed for them. The port tick calls it for what no event tells.
pub(crate) fn push_changed(ctx: &mut Ctx<'_>) {
    let readers: Vec<ObjId> = ctx.w.connected().collect();
    for reader in readers {
        push(ctx, reader);
    }
}
