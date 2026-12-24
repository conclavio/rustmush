//! The `scenes` panel feed, its query, and the room-ambient glance
//! (interface plan I1, D-I-4).
//!
//! Three read-only projections of one [`SceneRecord`], from one place:
//!
//! - [`glance`] — what fits on a status line (`RoomView.ambient["scene"]`),
//!   contributed by [`SceneAmbient`] for the room the scene is anchored to;
//! - [`keyframe`] — the full scene screen payload, answered by
//!   [`ScenesQuery`] for the actor's [`current_scene`] and **pushed to every
//!   member, and to the staff in the room,** by [`publish`] after each
//!   lifecycle command (start, next, pause, resume, release, end) has mutated
//!   and persisted the record;
//! - `null`, pushed by [`publish_released`] to a member released mid-scene so
//!   their screen clears.
//!
//! Nothing here is authority: the record is the scene, this is its picture.

use mush_core::output::obj_ref;
use mush_core::{Ctx, EventHook, HookReadContext, ObjId, ObjKind, QueryHandler, World};
use mush_proto::{OutputEvent, PanelFrameKind, RichText, SmolStr};

use crate::commands::{can_see_actor, current_scene, is_staff, reads_votes};
use crate::data::{SceneRecord, ScenesState};

/// The panel feed and query name.
pub const FEED: &str = "scenes";
/// The `RoomView.ambient` key the glance rides under.
pub const AMBIENT_KEY: &str = "scene";

/// The status-line glance: id, title, kind, mode, status, round, turn, and
/// whose turn it is (filtering `Flags::DARK` actors for non-staff viewers).
pub(crate) fn glance(w: &World, viewer: ObjId, rec: &SceneRecord) -> serde_json::Value {
    let current_actor = rec
        .current_actor()
        .filter(|&a| can_see_actor(w, viewer, a))
        .map(|a| obj_ref(w, a));
    serde_json::json!({
        "id": rec.id.0,
        "title": rec.title,
        "kind": rec.kind,
        "mode": rec.mode,
        "status": rec.status,
        "round": rec.round,
        "turn": rec.turn,
        "current_actor": current_actor,
    })
}

/// Who answered what in the scene's consent requests, for whom `+timestop/who` tells it: `null` for
/// everybody else. `who` is null for a voter whom the viewer may not see.
fn votes(w: &World, viewer: ObjId, rec: &SceneRecord) -> Option<Vec<serde_json::Value>> {
    reads_votes(w, viewer, rec).then(|| {
        rec.consent
            .iter()
            .map(|vote| {
                let who = can_see_actor(w, viewer, vote.participant)
                    .then(|| obj_ref(w, vote.participant));
                serde_json::json!({
                    "who": who,
                    "about": vote.about,
                    "choice": vote.choice,
                    "round": vote.round,
                })
            })
            .collect()
    })
}

/// The full scene-screen keyframe: the glance plus membership, anchor,
/// facilitator, clocks (filtering `Flags::DARK` actors for non-staff viewers).
pub(crate) fn keyframe(w: &World, viewer: ObjId, rec: &SceneRecord) -> serde_json::Value {
    let refs = |ids: &[ObjId]| -> Vec<mush_proto::ObjRef> {
        ids.iter()
            .copied()
            .filter(|&id| can_see_actor(w, viewer, id))
            .map(|id| obj_ref(w, id))
            .collect()
    };
    let facilitator =
        can_see_actor(w, viewer, rec.facilitator).then(|| obj_ref(w, rec.facilitator));
    let mut value = glance(w, viewer, rec);
    if let Some(object) = value.as_object_mut() {
        object.insert(
            "participants".into(),
            serde_json::to_value(refs(&rec.participants)).unwrap_or_default(),
        );
        object.insert(
            "observers".into(),
            serde_json::to_value(refs(&rec.observers)).unwrap_or_default(),
        );
        object.insert(
            "facilitator".into(),
            serde_json::to_value(facilitator).unwrap_or_default(),
        );
        object.insert(
            "anchor".into(),
            serde_json::to_value(obj_ref(w, rec.anchor)).unwrap_or_default(),
        );
        object.insert("created_at".into(), rec.created_at.into());
        object.insert("ic_time".into(), rec.scene_ic_time().into());
        object.insert("round_seconds".into(), rec.round_seconds.into());
        object.insert(
            "ended_at".into(),
            serde_json::to_value(rec.ended_at).unwrap_or_default(),
        );
        object.insert(
            "pause_reason".into(),
            serde_json::to_value(rec.pause_reason).unwrap_or_default(),
        );
        // D6: the consent tally as counts per subject, for everybody. Who voted
        // what is in `votes`, for the facilitator and staff alone.
        object.insert("consent".into(), rec.consent_summary());
        object.insert(
            "votes".into(),
            serde_json::to_value(votes(w, viewer, rec)).unwrap_or_default(),
        );
        object.insert(
            "nudge_after_s".into(),
            serde_json::to_value(rec.nudge_after_s).unwrap_or_default(),
        );
    }
    value
}

fn panel(data: serde_json::Value) -> OutputEvent {
    OutputEvent::Panel {
        feed: SmolStr::new_static(FEED),
        kind: PanelFrameKind::Keyframe,
        data,
    }
}

/// Push the scene's keyframe to every current member (participants and
/// observers), filtered per recipient for `Flags::DARK` privacy. Call after
/// the mutation and its persist, never before.
///
/// Staff who stand in the scene's room get it too. They drive the scene
/// ([`current_scene`]), and once it is over no query answers with it, so this is
/// how they read who agreed to its end.
///
/// People answer a scene's last questions after it has closed. Whoever is in
/// another scene by then gets that one again: a frame of the old one would
/// take the new one off their screen.
pub(crate) fn publish(ctx: &mut Ctx<'_>, rec: &SceneRecord) {
    let members: Vec<ObjId> = rec.members().collect();
    let staff_here = ctx.w.contents_of(rec.anchor).iter().copied().filter(|who| {
        let player = ctx.w.get(*who).is_some_and(|o| o.kind == ObjKind::Player);
        player && is_staff(ctx.w, *who) && !members.contains(who)
    });
    for reader in members.iter().copied().chain(staff_here) {
        let data = keyframe(ctx.w, reader, current_scene(ctx.w, reader).unwrap_or(rec));
        ctx.out.to_actor(reader, panel(data));
    }
}

/// Tell a member who just left the scene which one they have now: none, or for
/// staff the one of the room.
pub(crate) fn publish_released(ctx: &mut Ctx<'_>, who: ObjId) {
    ctx.out.to_actor(who, panel(current_keyframe(ctx.w, who)));
}

fn current_keyframe(w: &World, who: ObjId) -> serde_json::Value {
    current_scene(w, who).map_or(serde_json::Value::Null, |rec| keyframe(w, who, rec))
}

/// The `scenes` query: the actor's [`current_scene`] as a keyframe, or `null`
/// when they have none.
pub(crate) struct ScenesQuery;

impl QueryHandler for ScenesQuery {
    fn query(
        &self,
        w: &World,
        actor: ObjId,
        _params: &serde_json::Value,
    ) -> Result<OutputEvent, RichText> {
        Ok(panel(current_keyframe(w, actor)))
    }
}

/// The `RoomAmbient` hook: the glance of the active scene anchored to the
/// rendered room, if any.
pub(crate) struct SceneAmbient;

impl EventHook for SceneAmbient {
    fn room_ambient(
        &self,
        ctx: &HookReadContext<'_>,
        looker: ObjId,
        room: ObjId,
    ) -> Vec<(SmolStr, serde_json::Value)> {
        let w = ctx.world();
        w.module_state::<ScenesState>()
            .and_then(|st| st.active_scene_at(room))
            .map(|rec| vec![(SmolStr::new_static(AMBIENT_KEY), glance(w, looker, rec))])
            .unwrap_or_default()
    }
}
