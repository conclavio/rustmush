//! **A line to somebody who is gone.** A line that opens with the name of a person who is not in the room,
//! and a comma or colon after it, is not for the people who are there, so none of them wakes, and the
//! speaker reads that the person is not here. A bare name, or one with a question mark, is ordinary talk:
//! it can answer or ask somebody who is there.
//!
//! The rule goes by what the speaker saw, and by nothing else: only by the full names of people whom
//! [`contents_shown`] showed them since they came into this room. So the answer is the same whether the
//! person walked out or hides here, and a name that the speaker never saw here gets no answer of this
//! kind, whether or not somebody has it.

use std::collections::{BTreeSet, HashMap};

use mush_core::{Ctx, ObjId, ObjKind, World, contents_shown};

use crate::module::{addresses_in_room, display_name, is_connected_player};

/// Whom each player who is on saw where they stand, by name. Nothing is stored.
#[derive(Clone, Default)]
pub(crate) struct SeenHere(HashMap<ObjId, BTreeSet<String>>);

fn is_person(w: &World, who: ObjId) -> bool {
    w.get(who)
        .is_some_and(|object| matches!(object.kind, ObjKind::Npc | ObjKind::Player))
}

/// The people in `room` whom `reader` sees, of those that `asked` lets through.
fn people_shown(
    ctx: &Ctx<'_>,
    reader: ObjId,
    room: ObjId,
    asked: impl Fn(ObjId) -> bool,
) -> Vec<ObjId> {
    contents_shown(ctx.w, reader, room, |who| {
        asked(who) && is_person(ctx.w, who) && ctx.can_perceive(reader, who)
    })
}

fn note(ctx: &mut Ctx<'_>, reader: ObjId, people: &[ObjId]) {
    let names: Vec<String> = people.iter().map(|&one| display_name(ctx.w, one)).collect();
    if let Some(seen) = ctx.state_mut::<SeenHere>() {
        seen.0.entry(reader).or_default().extend(names);
    }
}

/// `who` came into `room`, or their link came up there: the readers there see them, and they see the room.
pub(crate) fn came(ctx: &mut Ctx<'_>, who: ObjId, room: ObjId) {
    forget(ctx, who);
    if !is_person(ctx.w, who) {
        return;
    }
    if is_connected_player(ctx.w, who) {
        let people = people_shown(ctx, who, room, |_| true);
        note(ctx, who, &people);
    }
    let readers: Vec<ObjId> = ctx.w.contents_of(room).to_vec();
    for reader in readers {
        if reader != who && is_connected_player(ctx.w, reader) {
            let people = people_shown(ctx, reader, room, |one| one == who);
            if !people.is_empty() {
                note(ctx, reader, &people);
            }
        }
    }
}

/// What `who` saw counts no more: they went to another room, or they are off.
pub(crate) fn forget(ctx: &mut Ctx<'_>, who: ObjId) {
    if let Some(seen) = ctx.state_mut::<SeenHere>() {
        seen.0.remove(&who);
    }
}

/// The name of the person to whom `speaker` says `text`, when they saw that person here and do not see
/// them now. `None` when the line is also for somebody whom they do see.
pub(crate) fn addressed(
    ctx: &mut Ctx<'_>,
    speaker: ObjId,
    room: ObjId,
    text: &str,
) -> Option<String> {
    if !is_connected_player(ctx.w, speaker) {
        return None;
    }
    // Somebody who was hidden when the speaker came can be in view now.
    let people = people_shown(ctx, speaker, room, |_| true);
    note(ctx, speaker, &people);
    let here = |one: &ObjId| addresses_in_room(ctx.w, room, *one, text);
    if people.iter().any(here) {
        return None;
    }
    let line = text.trim().to_lowercase();
    let opens_with = |name: &&String| {
        let name = name.to_lowercase();
        let rest = line.strip_prefix(&name).filter(|_| !name.is_empty());
        rest.is_some_and(|rest| rest.trim_start().starts_with([',', ':']))
    };
    let seen = ctx.state::<SeenHere>()?.0.get(&speaker)?;
    seen.iter().find(opens_with).cloned()
}
