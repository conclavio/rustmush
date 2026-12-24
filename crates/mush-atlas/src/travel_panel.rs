//! **The `atlas.travel` feed** (doc 53c §3.15, unit CL.44): the reader's own journey, what they could
//! watch from where they stand, whom they wait for and what they hold.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`, which
//! [`mush_core::panel_wire`] keeps. The feed `atlas.map` is another kind of thing: a grid that is
//! pushed.
//!
//! ## Three things that it never says
//!
//! - **Where another traveler goes.** `destination` is of the reader's own journey on foot. A row of
//!   `holding` says who is stopped and where the reader stands with them, as the room was told.
//! - **That a hidden road exists.** Every road, checkpoint and vehicle in it is one that
//!   `+stakeout` and `+intercept` would name to this reader.
//! - **Whether the person one waits for is under way.** `waiting_for` repeats the order and nothing
//!   else, and the order outlives their journeys.
//!
//! ## Who is told to ask again
//!
//! A mark is made beside the write, in [`crate::travel`]: [`mark_journey`] for a journey and
//! [`mark_watch`] for a watch, an order to wait and a hold at a stop. Each marks those who are in the
//! journey or have the row, and never somebody who waits for its traveler. What goes by the place
//! where the reader stands is told to them when they move ([`Place`]).

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::output::display_name;
use mush_core::panel_changes;
use mush_core::panel_wire::{
    FeedFrame, NO_CAP, Sections, capped, decode_closed_params, merged, panel_reply,
};
use mush_core::{ObjId, PanelSectionHandle, QueryHandler, World};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::module::AtlasState;
use crate::record::RecordKey;
use crate::travel::{
    HoldReason, JourneyRec, JourneyState, Node, TravelState, Traveler, Way, hold_gate, holder_name,
    intercept_hold_ends, node_name, node_room, resolve_connection, service_stop_room,
    service_vehicle, watch_gate,
};
use crate::travel_cmd::{Lookout, roads_past, stranded_on, vehicle_here, watchable};

/// The feed's name, for a client to ask by.
pub const TRAVEL_FEED: &str = "atlas.travel";

const SCHEMA_VERSION: u32 = 1;
const JOURNEY: &str = "journey";
const WATCH: &str = "watch";
/// The sections a client may ask for by name.
const SECTIONS: [&str; 2] = [JOURNEY, WATCH];

/// The counts behind `panel.changed`, one for each section.
#[derive(Clone, Debug)]
struct Counts {
    journey: PanelSectionHandle,
    watch: PanelSectionHandle,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct TravelParams {
    #[serde(default)]
    sections: Sections,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        journey: reg.panel_section("atlas.travel/journey")?,
        watch: reg.panel_section("atlas.travel/watch")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(TRAVEL_FEED)?);
    reg.query_handler(TRAVEL_FEED, Arc::new(TravelQuery))?;
    reg.state(counts);
    Ok(())
}

struct TravelQuery;

impl QueryHandler for TravelQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid atlas travel query.";
        let TravelParams { sections } = decode_closed_params(w, actor, params, BAD_QUERY)?;
        sections.check(&SECTIONS, BAD_QUERY)?;
        let st = w
            .module_state::<AtlasState>()
            .ok_or_else(|| RichText::plain("The atlas is not composed on this server."))?;
        let here = w.get(actor).and_then(|o| o.location);
        let mut frame = FeedFrame::open(w, actor, TRAVEL_FEED, SCHEMA_VERSION, &sections);
        frame.section(JOURNEY, || journey_json(st, w, actor, here));
        frame.section(WATCH, || watch_json(st, w, actor, here));
        panel_reply(
            TRAVEL_FEED,
            params,
            frame.finish(),
            "Atlas travel payload too large.",
        )
    }
}

// ---------------------------------------------------------------------------
// The journey
// ---------------------------------------------------------------------------

/// The journey that `who` is on, standing in `here`, in the order in which `+travel/status` looks
/// for one.
fn journey_json(st: &AtlasState, w: &World, who: ObjId, here: Option<ObjId>) -> Value {
    let row = |kind: &str, vehicle: Option<ObjId>, j: Option<&JourneyRec>| {
        let cancel_blocked = st.travel.journey_to_cancel(who).err();
        let name = |node: &Node| node_name(&st.records, w, node);
        let held = j.and_then(|j| match &j.state {
            JourneyState::Held { by, since } => Some(json!({
                "by_name": holder_name(w, who, by.by()),
                "since_ic": since.at,
            })),
            _ => None,
        });
        // While it is held, no hour is known.
        let runs = j.filter(|_| held.is_none());
        json!({
            "kind": kind,
            "vehicle": vehicle.map(|v| display_name(w, v)),
            "way": j.and_then(|j| way_name(st, &j.way)),
            "at": j.and_then(JourneyRec::here).map(name),
            "next": j.and_then(JourneyRec::ahead).map(|node| json!({
                "name": name(node),
                "due_ic": runs.and_then(JourneyRec::next_due),
            })),
            "arrival_ic": runs.and_then(JourneyRec::arrival_at),
            "held": held,
            "destination": j
                .filter(|j| j.traveler.obj() == who)
                .and_then(JourneyRec::destination)
                .map(|room| display_name(w, room)),
            "can_cancel": cancel_blocked.is_none(),
            "turns_back": j.is_some_and(|j| {
                cancel_blocked.is_none() && j.turns_back_to().is_some()
            }),
            "cancel_blocked_text": cancel_blocked,
        })
    };
    if let Some(ship) = crate::travel::aboard_carrier(w, who) {
        return row("ship", Some(ship), None);
    }
    if let Some(j) = st.travel.journey_of(who) {
        return row("road", None, Some(j));
    }
    let Some(here) = here else {
        return Value::Null;
    };
    if let Some(j) = st.travel.journey_of(here) {
        return row("vehicle", Some(here), Some(j));
    }
    let Some((way, at, heading)) = stranded_on(st, who, here) else {
        return Value::Null;
    };
    // Without the record that a restart loses, nobody knows how far along they are.
    let known = st.travel.stranded.get(&who);
    let known = known.is_some_and(|(stopped_on, ..)| *stopped_on == way);
    let conn = st.records.connections.get(way.key()).filter(|_| known);
    let route = conn.and_then(|conn| resolve_connection(&st.records, conn, heading).ok());
    let node = route.and_then(|route| route.nodes.get(usize::try_from(at).ok()?).cloned());
    merged(
        row("stranded", None, None),
        json!({
            "way": way_name(st, &way),
            "at": node.map(|node| node_name(&st.records, w, &node)),
        }),
    )
}

/// The name of a road, which a timed portal has none of.
fn way_name<'a>(st: &'a AtlasState, way: &Way) -> Option<&'a str> {
    match way {
        Way::Connection(key) => st.records.connections.get(key).map(|c| c.name.as_str()),
        Way::Portal(_) => None,
    }
}

// ---------------------------------------------------------------------------
// The watch
// ---------------------------------------------------------------------------

/// What `who`, standing in `here`, watches, could watch, waits for and holds.
fn watch_json(st: &AtlasState, w: &World, who: ObjId, here: Option<ObjId>) -> Value {
    let waiting_for = st.travel.intercepts.keys().find(|(_, by)| *by == who);
    let waiting_for = waiting_for.map(|(traveler, _)| object(w, *traveler));
    merged(
        Place::of(st, w, who, here).0,
        json!({ "waiting_for": waiting_for }),
    )
}

fn object(w: &World, obj: ObjId) -> Value {
    json!({ "id": obj.to_string(), "name": display_name(w, obj) })
}

/// The part of `watch` that goes by the place where the reader stands, which is all of it but
/// `waiting_for`.
#[derive(PartialEq)]
struct Place(Value);

impl Place {
    fn of(st: &AtlasState, w: &World, who: ObjId, here: Option<ObjId>) -> Self {
        let blocked = watch_gate(st, w, who).err();
        let checkpoints = here.map_or_else(Vec::new, |here| watchable(st, w, who, here));
        let vehicle = here.and_then(|here| vehicle_here(st, w, who, here));
        Self(json!({
            "watching": watched(st, who, here).map(|key| json!({
                "checkpoint": node_name(&st.records, w, &Node::Checkpoint { key: key.clone() }),
                "ways": roads_past(st, w, who, key),
            })),
            "checkpoints": capped(checkpoints, NO_CAP, |Lookout { name, ways, .. }| json!({
                "name": name,
                "ways": ways,
                "can_watch": blocked.is_none(),
                "watch_blocked_text": blocked,
            })),
            "holding": capped(holding(st, w, who, here), NO_CAP, |row| row),
            "vehicle_here": vehicle.map(|(conn, vehicle)| {
                let blocked = hold_gate(st, w, who, &conn, vehicle).err();
                merged(
                    object(w, vehicle),
                    json!({ "can_hold": blocked.is_none(), "hold_blocked_text": blocked }),
                )
            }),
        }))
    }
}

/// The checkpoint that `who` watches: by a stake-out, or because they stand there and travel nowhere,
/// which stops whatever comes as well (`watcher_at`). `+stakeout/end` ends both.
fn watched(st: &AtlasState, who: ObjId, here: Option<ObjId>) -> Option<&RecordKey> {
    if let Some(watch) = st.travel.watches.get(&who) {
        return Some(&watch.checkpoint);
    }
    let here = here.filter(|_| st.travel.journey_of(who).is_none())?;
    st.travel.patch_at(here)
}

/// What `who` holds where they stand. When they leave a checkpoint and somebody else stays there, the
/// hold is that one's, and its end is not theirs to learn.
fn holding(st: &AtlasState, w: &World, who: ObjId, here: Option<ObjId>) -> Vec<Value> {
    if here.is_none() {
        return Vec::new();
    }
    let row = |held: ObjId, at: String, by: &str, ends: Option<i64>| {
        merged(
            object(w, held),
            json!({ "at": at, "by": by, "ends_utc": ends }),
        )
    };
    let on_the_road = st.travel.journeys.values().filter_map(|j| {
        let by = holder_of(j).filter(|(holder, _)| *holder == who)?.1;
        let node = j.here().filter(|node| node_room(st, node) == here)?;
        let ends = intercept_hold_ends(st, w, j);
        Some(row(
            j.traveler.obj(),
            node_name(&st.records, w, node),
            by,
            ends,
        ))
    });
    let at_a_stop = st.travel.services.iter().filter_map(|(conn, service)| {
        let holds = service.held_by == Some(who);
        let stop = service_stop_room(st, conn).filter(|stop| holds && Some(*stop) == here)?;
        let vehicle = service_vehicle(w, st.records.connections.get(conn)?)?;
        let at = display_name(w, stop);
        Some(row(vehicle, at, "intercept", service.hold_ends()))
    });
    on_the_road.chain(at_a_stop).collect()
}

/// The player who holds a journey, and by what. A hold by staff is nobody's row.
fn holder_of(j: &JourneyRec) -> Option<(ObjId, &'static str)> {
    let JourneyState::Held { by, .. } = &j.state else {
        return None;
    };
    match by {
        HoldReason::Watch { by } => Some((*by, "stakeout")),
        HoldReason::Intercept { by } => Some((*by, "intercept")),
        HoldReason::Staff { .. } => None,
    }
}

// ---------------------------------------------------------------------------
// The hint
// ---------------------------------------------------------------------------

/// A journey is written as `j`, or was `j` until now: tell whoever is on it, and whoever holds it.
/// A holder who has left the place has no row of it, so they hear nothing either. Those aboard are
/// told of `watch` too, because nobody can go and watch a checkpoint while they are under way.
pub(crate) fn mark_journey(w: &mut World, j: &JourneyRec) {
    let Some(counts) = w.module_state::<Counts>().cloned() else {
        return;
    };
    let aboard = match j.traveler {
        Traveler::Character(who) => vec![who],
        Traveler::Carrier(vehicle) => w.contents_of(vehicle).to_vec(),
        Traveler::Object(_) => Vec::new(),
    };
    for who in aboard {
        counts.journey.mark(w, who);
        counts.watch.mark(w, who);
    }
    let place = w
        .module_state::<AtlasState>()
        .and_then(|st| node_room(st, j.here()?));
    if let Some((holder, _)) = holder_of(j)
        && w.get(holder).and_then(|o| o.location) == place
    {
        counts.watch.mark(w, holder);
    }
}

/// Who watches what, who waits for whom and who holds what at a stop: each with one thing of theirs.
pub(crate) type Rows = BTreeSet<(ObjId, Option<ObjId>, Option<RecordKey>)>;

pub(crate) fn rows_of(travel: &TravelState) -> Rows {
    let watches = travel.watches.iter();
    let orders = travel.intercepts.keys();
    let holds = travel.services.iter();
    watches
        .map(|(who, watch)| (*who, None, Some(watch.checkpoint.clone())))
        .chain(orders.map(|(traveler, who)| (*who, Some(*traveler), None)))
        .chain(holds.filter_map(|(conn, s)| s.held_by.map(|who| (who, None, Some(conn.clone())))))
        .collect()
}

/// Tell each of those whose row came or went between `before` and `after`.
pub(crate) fn mark_watch(w: &mut World, before: &Rows, after: &Rows) {
    let Some(counts) = w.module_state::<Counts>().cloned() else {
        return;
    };
    let changed = before.symmetric_difference(after).map(|(who, ..)| *who);
    for who in changed.collect::<BTreeSet<_>>() {
        counts.watch.mark(w, who);
    }
}

/// What `who` reads that goes by where they stand, as it would be in `room`: taken for the old room
/// and for the new one when they move.
#[derive(PartialEq)]
pub(crate) struct Standing {
    journey: Value,
    place: Place,
}

impl Standing {
    /// Nothing, for somebody who is not on.
    pub(crate) fn in_room(w: &World, who: ObjId, room: Option<ObjId>) -> Option<Self> {
        panel_changes::started_utc(w, who)?;
        let st = w.module_state::<AtlasState>()?;
        Some(Self {
            journey: journey_json(st, w, who, room),
            place: Place::of(st, w, who, room),
        })
    }

    /// `who` moved from the room of `self` to that of `now`: tell them what reads differently.
    pub(crate) fn mark(self, w: &mut World, who: ObjId, now: &Self) {
        let Some(counts) = w.module_state::<Counts>().cloned() else {
            return;
        };
        if self.journey != now.journey {
            counts.journey.mark(w, who);
        }
        if self.place != now.place {
            counts.watch.mark(w, who);
        }
    }
}
