//! **The marks over people** (`tacsim.marks`, doc 53 unit CL.14b, Q-53-17). A mark means "this person
//! has something for you now". One person has one mark, the first of these that fits: a quest, then
//! work, then themselves for hire.
//!
//! **A mark is the answer of the command that it leads to.** Each kind asks the check that the
//! command makes, for this reader, and carries the command. So a mark tells nobody what the command
//! would not tell them, and it goes when somebody else has taken the thing.
//!
//! The server pushes the frame when it changes: when the reader comes into a room or connects, when
//! somebody else walks in or out, when a quest, a passage or a hire is recorded, and otherwise with
//! the port tick. A client asks for it once, when it connects. Nothing is stored, so the first tick
//! after a restart sends every frame anew.

use std::collections::BTreeMap;
use std::sync::Arc;

use mush_core::module::{
    HookReadContext, ModError, QueryHandler, Registrar, WorldEvent, WorldEventKind, WorldObserver,
};
use mush_core::{Audience, Ctx, DeliveryClass, Flags, ObjId, ObjKind, World};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::detachment::crew;
use crate::port_tick::{Read, Reads};
use crate::quest::{QuestReads, journal_of, mark_over};

/// The feed that says who has something for the reader where they stand.
pub const MARKS_FEED: &str = "tacsim.marks";
/// Schema version for `tacsim.marks`.
pub const MARKS_SCHEMA_VERSION: u32 = 1;

/// The records whose change can give or take a mark. A quest or a passage writes its index with its
/// record, so the record alone is named.
const FAMILIES: [&str; 3] = [
    crate::quest::store::FAMILY,
    crate::port::passenger::store::FAMILY,
    crew::FAMILY,
];

/// The frame that each player who is on got last.
#[derive(Clone, Default)]
struct Sent(BTreeMap<ObjId, Value>);

/// Register the feed, its query and what makes it look again.
///
/// # Errors
///
/// [`ModError`] if a name is already taken.
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(MARKS_FEED)?);
    reg.state(Sent::default());
    reg.query_handler(MARKS_FEED, Arc::new(MarksQuery))?;
    let observer: Arc<dyn WorldObserver> = Arc::new(MarksObserver);
    reg.subscribe_moved("tacsim_marks", 1, Arc::clone(&observer))?;
    reg.subscribe(WorldEventKind::Connected, Arc::clone(&observer));
    reg.subscribe(WorldEventKind::ActionStateChanged, observer);
    Ok(())
}

/// Whether `who` stands in a room, and neither they nor the room is hidden or going. The marks, the quests, the
/// passages and the hires all ask it of the person that they are about.
pub(crate) fn in_the_open(w: &World, who: ObjId) -> bool {
    let shown = |id: ObjId| {
        w.get(id)
            .filter(|object| !object.flags.intersects(Flags::GOING | Flags::DARK))
    };
    shown(who)
        .and_then(|object| object.location)
        .is_some_and(|room| shown(room).is_some())
}

/// The people in `reader`'s room whom they see. Nobody else has a mark or an offer.
pub(crate) fn people_here(ctx: &impl Reads, reader: ObjId) -> Vec<ObjId> {
    let w = ctx.world();
    let Some(room) = w.get(reader).and_then(|object| object.location) else {
        return Vec::new();
    };
    w.contents_of(room)
        .iter()
        .copied()
        .filter(|&npc| {
            w.get(npc).is_some_and(|object| object.kind == ObjKind::Npc)
                && in_the_open(w, npc)
                && !mush_sim::deployed::is_custodied(w, npc)
                && ctx.perceives(reader, npc)
        })
        .collect()
}

/// The marks that `reader` sees where they stand.
fn frame(ctx: &impl QuestReads, reader: ObjId) -> Value {
    let w = ctx.world();
    // A journal that does not read is no journal: `+quest` refuses, so no quest has a mark.
    let journal = journal_of(ctx, reader).ok();
    let for_hire = crew::for_hire(ctx, reader, Read::Current);
    let marks: Vec<Value> = people_here(ctx, reader)
        .into_iter()
        .filter_map(|npc| {
            let quest = journal
                .as_ref()
                .and_then(|own| mark_over(ctx, reader, npc, own));
            let mut mark = if let Some(quest) = quest {
                json!({
                    "marker": quest.kind,
                    "title": quest.title,
                    "command": quest.command,
                    "count": quest.count,
                    "quest_key": quest.key,
                    "category": quest.category,
                })
            } else {
                let service = service_of(ctx, reader, npc, &for_hire, Read::Current)?;
                let (kind, title) = match &service {
                    Service::Passage { to } => {
                        ("passenger", format!("Seeking paid passage to {to}"))
                    }
                    Service::Hire { line } => ("crew_hire", line.clone()),
                };
                json!({
                    "marker": kind,
                    "title": title,
                    "command": service.command(npc),
                    "count": 1,
                })
            };
            mark["npc_id"] = json!(format!("#{}", npc.0));
            mark["npc_name"] = json!(crate::port::coop::name_of(w, npc));
            Some(mark)
        })
        .collect();
    let room = w.get(reader).and_then(|object| object.location);
    json!({
        "schema": { "id": MARKS_FEED, "version": MARKS_SCHEMA_VERSION, "retain": "latest" },
        "room_id": room.map(|room| format!("#{}", room.0)).unwrap_or_default(),
        "marks": marks,
    })
}

/// What a person has for a player besides quests.
enum Service {
    /// They want passage to the port with this name.
    Passage { to: String },
    /// They are for hire, on these terms.
    Hire { line: String },
}

impl Service {
    /// The command that it leads to.
    fn command(&self, npc: ObjId) -> String {
        match self {
            Self::Passage { .. } => format!("+passage/offer #{}", npc.0),
            Self::Hire { .. } => "+sortie/crew".to_owned(),
        }
    }
}

/// **What `npc` has for `reader` besides quests**, by the check of the command that it leads to.
/// Their mark and what they say both ask here. `for_hire` has the people for hire in the room.
fn service_of(
    ctx: &impl Reads,
    reader: ObjId,
    npc: ObjId,
    for_hire: &BTreeMap<ObjId, String>,
    read: Read,
) -> Option<Service> {
    use crate::port::passenger::{may_offer, port_title, traveller};
    if may_offer(ctx, reader, npc, read).is_ok() {
        let to = traveller(ctx.world(), npc)?.destination;
        return Some(Service::Passage {
            to: port_title(ctx.world(), &to),
        });
    }
    let line = for_hire.get(&npc)?.clone();
    Some(Service::Hire { line })
}

/// What `npc`, who has no quest for `reader`, says that they have for them instead.
pub(crate) fn said_of_service(
    ctx: &impl Reads,
    reader: ObjId,
    npc: ObjId,
    read: Read,
) -> Option<String> {
    let for_hire = crew::for_hire(ctx, reader, read);
    let service = service_of(ctx, reader, npc, &for_hire, read)?;
    let command = service.command(npc);
    Some(match service {
        Service::Passage { to } => {
            format!("I am looking for passage to {to}. Ask me for a fare: {command}")
        }
        Service::Hire { .. } => format!("I am for hire as crew. Read my terms: {command}"),
    })
}

/// Send `reader` their marks, unless they have them.
fn push(ctx: &mut Ctx<'_>, reader: ObjId) {
    if !ctx.w.is_connected(reader)
        || ctx
            .w
            .get(reader)
            .is_none_or(|object| object.kind != ObjKind::Player)
    {
        return;
    }
    let data = frame(ctx, reader);
    let Some(sent) = ctx.w.module_state_mut::<Sent>() else {
        return;
    };
    if sent.0.get(&reader) == Some(&data) {
        return;
    }
    sent.0.insert(reader, data.clone());
    // `BestEffort`: the tick can share its step with another tick's write. A frame that waited for that
    // write would be lost with it, and `Sent` would hold back the next.
    ctx.out.push_classified(
        DeliveryClass::BestEffort,
        Audience::Actor(reader),
        OutputEvent::Panel {
            feed: SmolStr::new_static(MARKS_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        },
    );
}

/// Send everybody who is on what changed for them. The port tick calls it for what no event tells:
/// a payment that settled, a ship that left, a port whose terms changed.
pub(crate) fn push_changed(ctx: &mut Ctx<'_>) {
    let readers: Vec<ObjId> = ctx.w.connected().collect();
    if let Some(sent) = ctx.w.module_state_mut::<Sent>() {
        sent.0.retain(|reader, _| readers.contains(reader));
    }
    for reader in readers {
        push(ctx, reader);
    }
}

struct MarksObserver;

impl WorldObserver for MarksObserver {
    fn on_event(&self, ctx: &mut Ctx<'_>, event: &WorldEvent) {
        match event {
            WorldEvent::Connected { who } => push(ctx, *who),
            WorldEvent::Moved { who, from, to } => {
                if ctx
                    .w
                    .get(*who)
                    .is_none_or(|object| object.kind != ObjKind::Npc)
                {
                    push(ctx, *who);
                    return;
                }
                let near: Vec<ObjId> = ctx
                    .w
                    .connected()
                    .filter(|reader| {
                        let room = ctx.w.get(*reader).and_then(|object| object.location);
                        room.is_some() && (room == Some(*to) || room == *from)
                    })
                    .collect();
                for reader in near {
                    push(ctx, reader);
                }
            }
            WorldEvent::ActionStateChanged { owner, family, .. }
                if owner.as_str() == crate::NS && FAMILIES.contains(&family.as_str()) =>
            {
                push_changed(ctx);
            }
            _ => {}
        }
    }
}

struct MarksQuery;

impl QueryHandler for MarksQuery {
    fn query(&self, _: &World, _: ObjId, _: &Value) -> Result<OutputEvent, RichText> {
        Err(RichText::plain("The marks cannot be read now."))
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        _params: &Value,
    ) -> Result<OutputEvent, RichText> {
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(MARKS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: frame(context, actor),
        })
    }
}
