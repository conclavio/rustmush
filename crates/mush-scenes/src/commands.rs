//! The timestop command surface: `+timestop` (+ `/who /next /pause /resume
//! /rewind /nudge /release /end`), the read-only `+scene` (+ `/outcome`), and
//! the consent requests they open (interface programme D6).
//!
//! Any connected player may `+timestop` their room (becoming its facilitator);
//! driving the scene (`/next /pause /resume /end`) is the facilitator's or
//! staff's. Every mutation mirrors write-through and keeps the core
//! exclusive-scene index in step with membership.

use std::sync::Arc;

use mush_core::output::display_name;
use mush_core::request::{RequestCompletion, RequestOutcome};
use mush_core::{
    ArgShape, CmdError, CommandSpec, Ctx, Flags, ModError, ObjId, ObjKind, Powers, Registrar, Role,
    StoreReadCompletion, StoreReadResult, World, archive_page_range, chunk_key, perm,
    read_cold_range,
};
use mush_proto::{RequestKind, RequestOption, RespondChoice, RichText};
use smol_str::SmolStr;

use crate::data::{
    CONSENT_DEADLINE_S, CONSENT_END, CONSENT_NUDGE, CONSENT_OUTCOME, CONSENT_REWIND, ConsentVote,
    DEFAULT_ROUND_SECONDS, KIND_TIMESTOP, MAX_IC_FLOOR_LEAD_SECS, MAX_NUDGE_MINUTES,
    MAX_OUTCOME_NOTE_BYTES, MAX_OUTCOME_SUBJECTS, MAX_RETAINED_CLOSED_SCENES, PauseReason,
    PendingArchiveRead, SCENE_IDLE_TIMEOUT_SECS, SceneEvent, SceneEventKind, SceneMode,
    SceneOutcome, SceneRecord, SceneStatus, SceneUid, ScenesState, emit_pruned_scene_deletes,
    persist_meta, persist_scene,
};

/// Record one lifecycle event into `s`'s log (stamped with the current wall
/// time, `s`'s scene-local IC time, and its present membership as witnesses).
fn log_event(
    ctx: &mut Ctx<'_>,
    s: &SceneRecord,
    kind: SceneEventKind,
    actor: Option<ObjId>,
    detail: serde_json::Value,
) {
    let now = ctx.w.now();
    crate::record_scene_event(ctx, s.id, SceneEvent::new(s, now, kind, actor, detail));
}

fn state<'a>(ctx: &'a mut Ctx<'_>) -> &'a mut ScenesState {
    ctx.w
        .module_state_mut::<ScenesState>()
        .expect("scenes state slot installed at registration")
}

fn state_ref<'a>(ctx: &'a Ctx<'_>) -> &'a ScenesState {
    ctx.w
        .module_state::<ScenesState>()
        .expect("scenes state slot installed at registration")
}

pub(crate) fn is_staff(w: &World, who: ObjId) -> bool {
    perm::has_role(w, who, Role::Royalty)
}

/// Announce a system line to everyone in `room` (shared impl in `lib`).
fn announce(ctx: &mut Ctx<'_>, room: ObjId, text: impl Into<String>) {
    crate::announce_scene(ctx, room, text);
}

fn to_actor(ctx: &mut Ctx<'_>, text: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "scene", text.into());
}

/// One scene event as a line that opens with the game's own `before`. The rest
/// is marked as player text whatever its kind: an emit is all the player's
/// words, and nothing in a transcript is for a client to read a state from.
fn event_to_actor(ctx: &mut Ctx<'_>, before: &str, event: &str) {
    let actor = ctx.actor;
    ctx.out
        .player_text_to_actor(actor, "scene", before, event, "");
}

/// The actor's current room, or a user error.
fn actor_room(ctx: &Ctx<'_>) -> Result<ObjId, CmdError> {
    ctx.w
        .get(ctx.actor)
        .and_then(|o| o.location)
        .ok_or_else(|| CmdError::msg("You are nowhere."))
}

/// Tell the player whose turn it now is, as a `Notice` (interface plan I11,
/// programme D3): the client-neutral signal a Discord follow, a web toast or
/// the SSH notice rail all render. Only players are told (an NPC's turn is
/// the NPC module's); `pause` never fires it, `next` and `resume` do.
fn your_turn_notice(ctx: &mut Ctx<'_>, s: &SceneRecord) {
    if s.status != SceneStatus::Active {
        return;
    }
    let Some(actor) = s.current_actor() else {
        return;
    };
    if ctx.w.get(actor).is_none_or(|o| o.kind != ObjKind::Player) {
        return;
    }
    ctx.notice_info(
        actor,
        "scene",
        format!("It is your turn (round {}).", s.round),
        None,
    );
}

pub(crate) fn is_dark(w: &World, who: ObjId) -> bool {
    w.get(who).is_some_and(|o| o.flags.contains(Flags::DARK))
}

/// Whether `viewer` is permitted to see `target`'s identity/presence in scene
/// surfaces (self, staff, or non-`DARK` target).
pub(crate) fn can_see_actor(w: &World, viewer: ObjId, target: ObjId) -> bool {
    viewer == target || is_staff(w, viewer) || !is_dark(w, target)
}

fn public_name(w: &World, who: ObjId) -> String {
    if is_dark(w, who) {
        "Someone".to_string()
    } else {
        display_name(w, who)
    }
}

fn viewer_name(w: &World, viewer: ObjId, who: ObjId) -> String {
    if can_see_actor(w, viewer, who) {
        display_name(w, who)
    } else {
        "Someone".to_string()
    }
}

/// A one-line turn summary safe for room-wide broadcasts (masks `Flags::DARK`
/// actors as `"Someone"` so hidden presence is never leaked to the room).
fn turn_line(w: &World, s: &SceneRecord) -> String {
    match s.current_actor() {
        Some(a) => format!("Round {} — it is {}'s turn.", s.round, public_name(w, a)),
        None => format!("Round {} — no participants.", s.round),
    }
}

/// A one-line turn summary tailored to `viewer` (reveals a `Flags::DARK` actor
/// only to themselves and staff).
fn turn_line_for(w: &World, viewer: ObjId, s: &SceneRecord) -> String {
    match s.current_actor() {
        Some(a) => format!(
            "Round {} — it is {}'s turn.",
            s.round,
            viewer_name(w, viewer, a)
        ),
        None => format!("Round {} — no participants.", s.round),
    }
}

/// Prune excess closed scenes past [`MAX_RETAINED_CLOSED_SCENES`] and emit KV
/// deletions for each evicted record and its persisted ledger chunks.
fn prune_closed_scenes(ctx: &mut Ctx<'_>) {
    let evicted = state(ctx).prune_closed_scenes_detailed(MAX_RETAINED_CLOSED_SCENES);
    emit_pruned_scene_deletes(ctx.out, &evicted);
}

// ----------------------------------------------------------------------
// +timestop  (start + lifecycle switches)
// ----------------------------------------------------------------------

fn cmd_timestop(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("who") {
        show_scene(ctx)
    } else if ctx.switches.has("log") {
        if ctx.switches.has("archive") {
            archive_read(ctx, false)
        } else {
            timestop_log(ctx)
        }
    } else if ctx.switches.has("next") {
        timestop_next(ctx)
    } else if ctx.switches.has("pause") {
        timestop_pause(ctx)
    } else if ctx.switches.has("resume") {
        timestop_resume(ctx)
    } else if ctx.switches.has("rewind") {
        timestop_rewind(ctx)
    } else if ctx.switches.has("nudge") {
        timestop_nudge(ctx)
    } else if ctx.switches.has("release") {
        timestop_release(ctx)
    } else if ctx.switches.has("leave") {
        timestop_leave(ctx)
    } else if ctx.switches.has("end") {
        timestop_end(ctx)
    } else {
        timestop_start(ctx)
    }
}

fn timestop_start(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    if ctx.w.get(actor).is_none_or(|o| o.kind != ObjKind::Player) {
        return Err(CmdError::msg("Only players start a timestop."));
    }
    let room = actor_room(ctx)?;
    // One exclusive scene per room, and one per actor.
    if state_ref(ctx).active_scene_at(room).is_some() {
        return Err(CmdError::msg("A scene is already running here."));
    }
    if ctx.w.in_exclusive_scene(actor) {
        return Err(CmdError::msg("You are already in a scene."));
    }
    let now = ctx.w.now();
    if !is_staff(ctx.w, actor)
        && let Err(wait) = state(ctx).check_creation_limit(actor, now)
    {
        return Err(CmdError::msg(format!(
            "You have started too many scenes recently; wait {wait}s before starting another."
        )));
    }

    // Participants: connected visible players present, then visible NPCs
    // present, in dbref order (the turn order). Everyone captured is frozen
    // for the duration (non-facilitator participants may self-release with
    // `+timestop/leave`). `Flags::DARK` bystanders and `Flags::DARK` NPCs are
    // excluded so starting a timestop never scoops up or reveals hidden staff
    // or concealed actors; an already-frozen object is skipped defensively.
    let mut participants: Vec<ObjId> = ctx
        .w
        .contents_of(room)
        .iter()
        .copied()
        .filter(|&o| {
            ctx.w.get(o).is_some_and(|x| {
                x.kind == ObjKind::Player && (o == actor || !x.flags.contains(Flags::DARK))
            }) && ctx.w.is_connected(o)
                && !ctx.w.in_exclusive_scene(o)
        })
        .collect();
    let mut npcs: Vec<ObjId> = ctx
        .w
        .contents_of(room)
        .iter()
        .copied()
        .filter(|&o| {
            ctx.w
                .get(o)
                .is_some_and(|x| x.kind == ObjKind::Npc && !x.flags.contains(Flags::DARK))
                && !ctx.w.in_exclusive_scene(o)
        })
        .collect();
    participants.sort_by_key(|o| o.0);
    npcs.sort_by_key(|o| o.0);
    participants.extend(npcs);

    let ic_now = ctx.w.world_ic_now();
    let room_name = display_name(ctx.w, room);
    let rec = {
        let st = state(ctx);
        let id = st.alloc_uid();
        let rec = SceneRecord {
            id,
            title: format!("Timestop in {room_name}"),
            kind: smol_str::SmolStr::new(KIND_TIMESTOP),
            mode: SceneMode::TurnBased,
            status: SceneStatus::Active,
            pause_reason: None,
            exclusive: true,
            anchor: room,
            participants,
            observers: Vec::new(),
            facilitator: actor,
            created_by: actor,
            created_at: now,
            ic_started_at: ic_now,
            clock_generation: 1,
            turn: 0,
            round_seconds: DEFAULT_ROUND_SECONDS,
            round: 1,
            turn_index: 0,
            ended_at: None,
            sealer: None,
            seal_run: None,
            outcome: None,
            ic_floor: 0,
            log_chunks: None,
            consent: Vec::new(),
            nudge_after_s: None,
            turn_started_at: now,
            turn_visit: 0,
            nudged: None,
        };
        st.scenes.insert(id, rec.clone());
        st.record_creation(actor, now);
        st.note_activity(id, now);
        rec
    };
    // Freeze every member in the core index.
    for obj in rec.members().collect::<Vec<_>>() {
        ctx.w.set_exclusive_scene_member(obj);
    }
    let next_uid = state_ref(ctx).next_scene_uid;
    persist_scene(ctx.out, &rec);
    persist_meta(ctx.out, next_uid);
    log_event(
        ctx,
        &rec,
        SceneEventKind::Started,
        Some(actor),
        serde_json::json!({
            "participants": rec.participants.iter().map(|o| o.0).collect::<Vec<_>>()
        }),
    );

    let order: Vec<String> = rec
        .participants
        .iter()
        .copied()
        .filter(|&p| !is_dark(ctx.w, p))
        .map(|p| display_name(ctx.w, p))
        .collect();
    announce(
        ctx,
        room,
        format!(
            "Time freezes — a timestop begins (scene #{}). Turn order: {}. {}",
            rec.id,
            if order.is_empty() {
                "(none)".into()
            } else {
                order.join(", ")
            },
            turn_line(ctx.w, &rec)
        ),
    );
    crate::panel::publish(ctx, &rec);
    crate::fire_started(ctx, &rec);
    Ok(())
}

/// The scene that goes on for `who`: the one they are in, or, for **staff** who
/// are in none, the one anchored to the room they are standing in — the recovery
/// path when, say, the facilitator was destroyed and an admin walks in to end
/// it. The `scenes` feed asks this too, so its reader sees what they can drive.
pub(crate) fn current_scene(w: &World, who: ObjId) -> Option<&SceneRecord> {
    let scenes = w.module_state::<ScenesState>()?;
    scenes.active_scene_of(who).or_else(|| {
        let room = w.get(who).filter(|_| is_staff(w, who))?.location?;
        scenes.active_scene_at(room)
    })
}

/// Resolve the scene the actor may drive, checking the facilitator/staff gate.
fn driver_scene(ctx: &Ctx<'_>) -> Result<SceneRecord, CmdError> {
    let actor = ctx.actor;
    let s = current_scene(ctx.w, actor)
        .cloned()
        .ok_or_else(|| CmdError::msg("You are not in a scene."))?;
    if s.facilitator != actor && !is_staff(ctx.w, actor) {
        return Err(CmdError::msg(
            "Only the scene's facilitator (or staff) can do that.",
        ));
    }
    Ok(s)
}

/// The scene the actor may READ here (`+scene`, `/who`, `/log`, `+recap`): the
/// most recent scene they are a member of — **including one that just closed**,
/// so the transcript stays reviewable right after it ends — or, for staff, the
/// most recent scene anchored to the room they stand in. No facilitator gate;
/// reads are open to any member.
fn readable_scene(ctx: &Ctx<'_>) -> Option<SceneRecord> {
    let actor = ctx.actor;
    state_ref(ctx).latest_scene_of(actor).cloned().or_else(|| {
        if !is_staff(ctx.w, actor) {
            return None;
        }
        let room = ctx.w.get(actor).and_then(|o| o.location)?;
        state_ref(ctx).latest_scene_at(room).cloned()
    })
}

fn timestop_next(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let s = driver_scene(ctx)?;
    if s.status != SceneStatus::Active {
        return Err(CmdError::msg("The scene is not active (resume it first)."));
    }
    advance_scene_turn(ctx, s.id).map_err(CmdError::msg)
}

/// Advance `scene`'s turn — the body of `+timestop/next`, and what a nudge's
/// `pass` does (D6): mutate, persist, announce, the your-turn notice, the log
/// entry, the panel keyframe, and the NPC turn event.
fn advance_scene_turn(ctx: &mut Ctx<'_>, scene: SceneUid) -> Result<(), String> {
    let now = ctx.w.now();
    let (anchor, updated) = {
        let st = state(ctx);
        let out = st
            .scenes
            .update_scene(scene, |rec| {
                if rec.status != SceneStatus::Active {
                    return Err("The scene is not active.".to_string());
                }
                rec.advance_turn().map_err(|error| error.to_string())?;
                rec.turn_started_at = now;
                rec.nudged = None;
                Ok((rec.anchor, rec.clone()))
            })
            .ok_or_else(|| "That scene no longer exists.".to_string())??;
        st.note_activity(scene, now);
        out
    };
    persist_scene(ctx.out, &updated);
    announce(ctx, anchor, turn_line(ctx.w, &updated));
    your_turn_notice(ctx, &updated);
    // H2b: an NPC's turn is a durable decision (D-H-11). The log says so, and
    // the world event hands the turn to the NPC module, which requests the
    // capture; the scene itself does not advance when it resolves.
    let npc_turn = updated
        .current_actor()
        .filter(|&who| ctx.w.get(who).is_some_and(|o| o.kind == ObjKind::Npc));
    log_event(
        ctx,
        &updated,
        SceneEventKind::TurnAdvanced,
        updated.current_actor(),
        serde_json::json!({ "round": updated.round, "npc_turn": npc_turn.is_some() }),
    );
    crate::panel::publish(ctx, &updated);
    if let Some(actor) = npc_turn {
        ctx.emit_world_event(&mush_core::WorldEvent::SceneTurn {
            scene: updated.id.0,
            actor,
            round: updated.round,
        });
    }
    Ok(())
}

/// `+timestop/rewind` (D6) — the facilitator steps the turn back one
/// participant (into the previous round if need be). The participants are
/// asked whether they agree; the rewind does not wait for them.
fn timestop_rewind(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let s = driver_scene(ctx)?;
    if s.status != SceneStatus::Active {
        return Err(CmdError::msg("The scene is not active (resume it first)."));
    }
    let now = ctx.w.now();
    let (anchor, updated) = {
        let st = state(ctx);
        let out = st
            .scenes
            .update_scene(s.id, |rec| -> Result<_, CmdError> {
                rec.rewind_turn()
                    .ok_or_else(|| CmdError::msg("There is no earlier turn to go back to."))?;
                rec.turn_started_at = now;
                rec.nudged = None;
                Ok((rec.anchor, rec.clone()))
            })
            .expect("resolved above")?;
        st.note_activity(s.id, now);
        out
    };
    persist_scene(ctx.out, &updated);
    announce(
        ctx,
        anchor,
        format!("The turn goes back. {}", turn_line(ctx.w, &updated)),
    );
    your_turn_notice(ctx, &updated);
    log_event(
        ctx,
        &updated,
        SceneEventKind::Rewound,
        Some(ctx.actor),
        serde_json::json!({ "round": updated.round }),
    );
    crate::panel::publish(ctx, &updated);
    let asker = ctx.actor;
    ask_participants(ctx, &updated, CONSENT_REWIND, asker, |name| {
        let turn = updated
            .current_actor()
            .map(name)
            .unwrap_or_else(|| "no one".to_string());
        format!(
            "{} rewound scene #{} to {turn}'s turn (round {}). Do you agree?",
            name(asker),
            updated.id,
            updated.round
        )
    });
    Ok(())
}

/// `+timestop/nudge <minutes>|off` (D6) — after that long on their turn, the
/// current actor is asked to pass or hold; a pass advances the turn.
fn timestop_nudge(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let s = driver_scene(ctx)?;
    let arg = ctx.args.raw().trim().to_ascii_lowercase();
    let after = match arg.as_str() {
        "off" | "0" | "none" => None,
        "" => {
            return Err(CmdError::msg(
                "Usage: +timestop/nudge <minutes>  (or +timestop/nudge off)",
            ));
        }
        n => {
            let minutes: u32 = n
                .parse()
                .ok()
                .filter(|m| (1..=MAX_NUDGE_MINUTES).contains(m))
                .ok_or_else(|| {
                    CmdError::msg(format!(
                        "Nudge after how many minutes? 1 to {MAX_NUDGE_MINUTES}, or off."
                    ))
                })?;
            Some(minutes * 60)
        }
    };
    let now = ctx.w.now();
    let updated = {
        let st = state(ctx);
        st.scenes
            .update_scene(s.id, |rec| {
                rec.invalidate_nudge();
                rec.nudge_after_s = after;
                rec.turn_started_at = now;
                rec.nudged = None;
                rec.clone()
            })
            .expect("resolved above")
    };
    persist_scene(ctx.out, &updated);
    match after {
        Some(secs) => to_actor(
            ctx,
            format!(
                "Nudging on: after {} minutes on their turn, the current actor is asked to \
                 pass or hold.",
                secs / 60
            ),
        ),
        None => to_actor(ctx, "Nudging off."),
    }
    crate::panel::publish(ctx, &updated);
    Ok(())
}

// ----------------------------------------------------------------------
// D6 — consent: the requests a scene opens, and their answers
// ----------------------------------------------------------------------

/// The nudge tick's tag (registered in `lib`).
pub(crate) const NUDGE_TICK_TAG: &str = "nudge";

/// Open one consent request (`Confirm`) to every **player** participant of
/// `rec` other than `asker` (the one whose command this is). Observers are
/// never asked (they have no stake in the turn), NPCs cannot answer, and the
/// asker's own answer is the command. Silence for `CONSENT_DEADLINE_S` is an
/// abstention. Nothing waits on the answers.
///
/// `prompt` builds each subject's text through a namer that renders any
/// object **as that subject sees it** (interface plan I10 hardening): an
/// object the subject cannot perceive, or one that is DARK to them (the `look`
/// rule — waived by `SEE_HIDDEN` or control), is "Someone" — the clients'
/// unattributed-actor fallback — since a poll must still reach the subject
/// where a room line would simply be withheld. Every object a prompt names
/// (the asker, the turn's actor) goes through it. The scene's own room
/// announce and panel keyframe still name actors ungated, so this is
/// consistency between the ask and what the subject could see, not
/// confidentiality the scene otherwise lacks.
fn ask_participants(
    ctx: &mut Ctx<'_>,
    rec: &SceneRecord,
    about: &str,
    asker: ObjId,
    prompt: impl Fn(&dyn Fn(ObjId) -> String) -> String,
) {
    let subjects: Vec<ObjId> = rec
        .participants
        .iter()
        .copied()
        .filter(|&p| p != asker)
        .filter(|&p| ctx.w.get(p).is_some_and(|o| o.kind == ObjKind::Player))
        .collect();
    for subject in subjects {
        let text = {
            let see_hidden = perm::has_power(ctx.w, subject, Powers::SEE_HIDDEN);
            let name = |obj: ObjId| -> String {
                let dark = ctx
                    .w
                    .get(obj)
                    .is_some_and(|o| o.flags.contains(Flags::DARK));
                let visible = ctx.can_perceive(subject, obj)
                    && (!dark || see_hidden || perm::controls(ctx.w, subject, obj));
                if visible {
                    display_name(ctx.w, obj)
                } else {
                    "Someone".to_string()
                }
            };
            prompt(&name)
        };
        let payload = consent_payload(rec, about, subject);
        ctx.open_request(
            subject,
            RequestKind::Confirm,
            RichText::plain(text),
            Vec::new(),
            CONSENT_DEADLINE_S * 1000,
            payload,
        );
    }
}

/// The JSON continuation a consent request carries back to `ConsentDone`.
fn consent_payload(rec: &SceneRecord, about: &str, participant: ObjId) -> String {
    serde_json::json!({
        "scene": rec.id.0,
        "about": about,
        "participant": participant.0,
        "round": rec.round,
        "turn_index": rec.turn_index,
        "turn_visit": rec.turn_visit,
    })
    .to_string()
}

/// The re-entry point for every consent request this module opens (D6). The
/// answer is re-validated against the scene as it is now (treaty ruling 3):
/// the scene must still exist and the subject must still be a participant; a
/// nudge's `pass` additionally requires that the turn it was asked about is
/// still the current one — a late pass after the facilitator advanced is
/// ignored entirely.
pub(crate) struct ConsentDone;

impl RequestCompletion for ConsentDone {
    fn on_respond(&self, ctx: &mut Ctx<'_>, payload: &str, outcome: RequestOutcome) {
        let Ok(payload) = serde_json::from_str::<serde_json::Value>(payload) else {
            return;
        };
        let scene = SceneUid(payload["scene"].as_u64().unwrap_or_default());
        let about = payload["about"].as_str().unwrap_or_default().to_string();
        let Some(participant) = payload["participant"]
            .as_u64()
            .and_then(|id| u32::try_from(id).ok())
            .map(ObjId)
        else {
            return;
        };
        let round =
            u32::try_from(payload["round"].as_u64().unwrap_or_default()).unwrap_or(u32::MAX);
        let turn_index = usize::try_from(payload["turn_index"].as_u64().unwrap_or_default())
            .unwrap_or(usize::MAX);
        if participant != ctx.actor || ctx.w.get(participant).is_none() {
            return;
        }
        let Some(rec) = state_ref(ctx).scenes.get(&scene).cloned() else {
            return;
        };
        if !rec.participants.contains(&participant) {
            return;
        }
        let choice: &str = match (about.as_str(), &outcome) {
            (CONSENT_NUDGE, RequestOutcome::Answered(RespondChoice::Choose(id))) => {
                match id.as_str() {
                    "pass" => "pass",
                    "hold" => "hold",
                    _ => return,
                }
            }
            (CONSENT_NUDGE, RequestOutcome::Answered(_) | RequestOutcome::Expired) => "abstain",
            (_, RequestOutcome::Answered(RespondChoice::Confirm(true))) => "agree",
            (_, RequestOutcome::Answered(RespondChoice::Confirm(false))) => "disagree",
            (_, RequestOutcome::Answered(_) | RequestOutcome::Expired) => "abstain",
        };
        if about == CONSENT_NUDGE {
            // Only the turn that was asked about may be answered.
            let current = rec.status == SceneStatus::Active
                && rec.nudge_after_s.is_some()
                && rec.turn_visit < u64::MAX
                && payload["turn_visit"].as_u64() == Some(rec.turn_visit)
                && rec.round == round
                && rec.turn_index == turn_index
                && rec.current_actor() == Some(participant);
            if !current {
                return;
            }
        }
        record_consent(ctx, &rec, &about, participant, choice, round);
        if about == CONSENT_NUDGE
            && choice == "pass"
            && let Err(error) = advance_scene_turn(ctx, rec.id)
        {
            tracing::debug!(scene = rec.id.0, %error, "nudge pass could not advance");
        }
    }
}

/// Append one vote to the record and the log, tell the participant and the
/// facilitator, refresh the keyframe.
fn record_consent(
    ctx: &mut Ctx<'_>,
    rec: &SceneRecord,
    about: &str,
    participant: ObjId,
    choice: &str,
    round: u32,
) {
    let now = ctx.w.now();
    let Some(updated) = state(ctx).scenes.update_scene(rec.id, |live| {
        live.record_consent(ConsentVote {
            about: SmolStr::new(about),
            participant,
            choice: SmolStr::new(choice),
            round,
            at: now,
        });
        live.clone()
    }) else {
        return;
    };
    persist_scene(ctx.out, &updated);
    log_event(
        ctx,
        &updated,
        SceneEventKind::Consent,
        Some(participant),
        serde_json::json!({ "about": about, "choice": choice, "round": round }),
    );
    restamp_log_chunks(ctx, updated.id);
    if choice != "abstain" {
        to_actor(
            ctx,
            format!("Recorded: {choice} ({about}, scene #{}).", updated.id),
        );
    }
    let facilitator = updated.facilitator;
    if facilitator != participant && ctx.w.get(facilitator).is_some() {
        let tally = updated.consent_tally(about);
        let counts: Vec<String> = tally.iter().map(|(c, n)| format!("{n} {c}")).collect();
        ctx.out.sys_to_actor(
            facilitator,
            "scene",
            format!(
                "{} on {about} (scene #{}): {choice}. Tally: {}.",
                display_name(ctx.w, participant),
                updated.id,
                counts.join(", ")
            ),
        );
    }
    crate::panel::publish(ctx, &updated);
}

/// Close one idle exclusive scene automatically so a public room cannot stay
/// frozen indefinitely if a facilitator goes AFK or abandons the freeze.
fn auto_end_idle_scene(ctx: &mut Ctx<'_>, id: SceneUid, now: i64) {
    let Some((anchor, members, mut updated)) = state(ctx)
        .scenes
        .update_scene(id, |rec| {
            if !rec.exclusive || !rec.status.holds_members() {
                return None;
            }
            rec.status = SceneStatus::Closed;
            rec.pause_reason = None;
            rec.ended_at = Some(now);
            let members: Vec<ObjId> = rec.members().collect();
            Some((rec.anchor, members, rec.clone()))
        })
        .flatten()
    else {
        return;
    };
    state(ctx).last_activity.remove(&id);
    for obj in members {
        ctx.w.clear_exclusive_scene_member(obj);
    }
    log_event(
        ctx,
        &updated,
        SceneEventKind::Ended,
        None,
        serde_json::json!({ "reason": "idle_timeout" }),
    );
    let log_chunks = {
        let st = state_ref(ctx);
        let log_id = updated.id.to_string();
        st.events
            .has_tail(&log_id)
            .then(|| st.events.open_chunk(&log_id))
            .or_else(|| st.known_log_max_chunk.get(&updated.id).copied())
    };
    if let Some(log_chunks) = log_chunks {
        updated.log_chunks = Some(log_chunks);
        state(ctx).scenes.update_scene(updated.id, |rec| {
            rec.log_chunks = Some(log_chunks);
        });
    }
    persist_scene(ctx.out, &updated);
    announce(
        ctx,
        anchor,
        format!(
            "Time resumes — the timestop (scene #{}) ended automatically after being idle.",
            updated.id
        ),
    );
    crate::emit_scene_concluded(ctx, &updated);
    crate::panel::publish(ctx, &updated);
    crate::fire_ended(ctx, &updated);
    prune_closed_scenes(ctx);
}

/// The `Coarse` nudge tick (D6): scans active scenes only via the active-only
/// index, auto-releasing any idle exclusive timestop past
/// [`SCENE_IDLE_TIMEOUT_SECS`], and for every remaining active scene with a
/// nudge interval, asks an idle current player actor — once per turn — to pass
/// or hold. Only players are asked (an NPC's turn is the NPC module's, H2b).
pub(crate) fn nudge_tick(ctx: &mut Ctx<'_>, _tag: &str, _scene: Option<mush_core::SceneId>) {
    // A scene created while the world clock was uninitialized (`<= 0`, e.g. in
    // a harness before `world_task` syncs wall time to Unix epoch) must be
    // re-anchored on the first real-clock tick instead of closing immediately
    // as decades-idle.
    const REAL_EPOCH_FLOOR: i64 = 1_000_000_000;
    let now = ctx.w.now();
    let mut reanchor: Vec<SceneUid> = Vec::new();
    let mut idle: Vec<SceneUid> = Vec::new();
    {
        let st = state_ref(ctx);
        for rec in st.scenes.active_records().filter(|rec| rec.exclusive) {
            let last = st.last_activity_at(rec);
            if last <= 0 && now >= REAL_EPOCH_FLOOR {
                reanchor.push(rec.id);
            } else if now.saturating_sub(last) >= SCENE_IDLE_TIMEOUT_SECS {
                idle.push(rec.id);
            }
        }
    }
    if !reanchor.is_empty() {
        let st = state(ctx);
        for id in reanchor {
            st.note_activity(id, now);
        }
    }
    for id in idle {
        auto_end_idle_scene(ctx, id, now);
    }
    let due: Vec<SceneRecord> = state_ref(ctx)
        .scenes
        .active_records()
        .filter(|rec| rec.status == SceneStatus::Active && rec.turn_visit < u64::MAX)
        .filter(|rec| {
            rec.nudge_after_s
                .is_some_and(|after| now.saturating_sub(rec.turn_started_at) >= i64::from(after))
        })
        .filter(|rec| rec.nudged != Some((rec.round, rec.turn_index)))
        .filter(|rec| {
            rec.current_actor()
                .is_some_and(|a| ctx.w.get(a).is_some_and(|o| o.kind == ObjKind::Player))
        })
        .cloned()
        .collect();
    for rec in due {
        let Some(actor) = rec.current_actor() else {
            continue;
        };
        let Some(updated) = state(ctx).scenes.update_scene(rec.id, |live| {
            live.nudged = Some((rec.round, rec.turn_index));
            live.clone()
        }) else {
            continue;
        };
        persist_scene(ctx.out, &updated);
        let minutes = updated.nudge_after_s.unwrap_or_default() / 60;
        ctx.open_request(
            actor,
            RequestKind::Choice,
            RichText::plain(format!(
                "It has been your turn in scene #{} for {minutes} minutes. Pass, or hold it?",
                updated.id
            )),
            vec![
                RequestOption {
                    id: "pass".into(),
                    label: "Pass".into(),
                },
                RequestOption {
                    id: "hold".into(),
                    label: "Hold".into(),
                },
            ],
            CONSENT_DEADLINE_S * 1000,
            consent_payload(&updated, CONSENT_NUDGE, actor),
        );
    }
}

fn timestop_pause(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let s = driver_scene(ctx)?;
    if s.status == SceneStatus::Paused {
        return Err(CmdError::msg("The scene is already paused."));
    }
    let now = ctx.w.now();
    let (anchor, updated) = {
        let st = state(ctx);
        let out = st
            .scenes
            .update_scene(s.id, |rec| {
                rec.status = SceneStatus::Paused;
                rec.pause_reason = Some(PauseReason::Facilitator);
                (rec.anchor, rec.clone())
            })
            .expect("resolved above");
        st.note_activity(s.id, now);
        out
    };
    persist_scene(ctx.out, &updated);
    announce(
        ctx,
        anchor,
        format!("The timestop (scene #{}) is paused.", updated.id),
    );
    log_event(
        ctx,
        &updated,
        SceneEventKind::Paused,
        Some(ctx.actor),
        serde_json::json!({}),
    );
    crate::panel::publish(ctx, &updated);
    Ok(())
}

fn timestop_resume(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let s = driver_scene(ctx)?;
    if s.status == SceneStatus::Active {
        return Err(CmdError::msg("The scene is already active."));
    }
    let now = ctx.w.now();
    let (anchor, updated) = {
        let st = state(ctx);
        let out = st
            .scenes
            .update_scene(s.id, |rec| {
                rec.invalidate_nudge();
                rec.status = SceneStatus::Active;
                rec.pause_reason = None;
                rec.turn_started_at = now;
                rec.nudged = None;
                (rec.anchor, rec.clone())
            })
            .expect("resolved above");
        st.note_activity(s.id, now);
        out
    };
    persist_scene(ctx.out, &updated);
    announce(
        ctx,
        anchor,
        format!(
            "The timestop (scene #{}) resumes. {}",
            updated.id,
            turn_line(ctx.w, &updated)
        ),
    );
    your_turn_notice(ctx, &updated);
    log_event(
        ctx,
        &updated,
        SceneEventKind::Resumed,
        Some(ctx.actor),
        serde_json::json!({}),
    );
    crate::panel::publish(ctx, &updated);
    Ok(())
}

/// Remove `who` from scene `id`, clear their exclusive freeze bit, persist,
/// log, and notify without leaking `Flags::DARK` presence.
fn release_member(
    ctx: &mut Ctx<'_>,
    id: SceneUid,
    who: ObjId,
    self_release: bool,
) -> Result<(), CmdError> {
    let (anchor, updated, found) = state(ctx)
        .scenes
        .update_scene(id, |rec| {
            let found = rec.remove_member(who);
            (rec.anchor, rec.clone(), found)
        })
        .ok_or_else(|| CmdError::msg("That scene no longer exists."))?;
    if !found {
        return Err(CmdError::msg("They are not in this scene."));
    }
    ctx.w.clear_exclusive_scene_member(who);
    persist_scene(ctx.out, &updated);
    let target_dark = is_dark(ctx.w, who);
    if target_dark {
        ctx.out.sys_to_actor(
            who,
            "scene",
            format!(
                "You are released from the timestop (scene #{}).",
                updated.id
            ),
        );
        if ctx.actor != who {
            to_actor(
                ctx,
                format!(
                    "{} is released from the timestop (scene #{}).",
                    display_name(ctx.w, who),
                    updated.id
                ),
            );
        }
    } else {
        let name = display_name(ctx.w, who);
        let msg = if self_release {
            format!("{name} leaves the timestop (scene #{}).", updated.id)
        } else {
            format!(
                "{name} is released from the timestop (scene #{}).",
                updated.id
            )
        };
        announce(ctx, anchor, msg);
    }
    if !target_dark {
        log_event(
            ctx,
            &updated,
            SceneEventKind::Released,
            Some(who),
            serde_json::json!({ "self_release": self_release }),
        );
    }
    crate::panel::publish(ctx, &updated);
    crate::panel::publish_released(ctx, who);
    Ok(())
}

/// `+timestop/leave` — self-release for any non-facilitator participant or
/// observer caught in a timestop, preventing non-consensual public room traps.
fn timestop_leave(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let s = state_ref(ctx)
        .active_scene_of(actor)
        .cloned()
        .ok_or_else(|| CmdError::msg("You are not in a scene."))?;
    if s.facilitator == actor {
        return Err(CmdError::msg(
            "The facilitator ends the scene with +timestop/end, not /leave.",
        ));
    }
    release_member(ctx, s.id, actor, true)
}

/// `+timestop/release [<participant>]` — the facilitator (or staff) surgically
/// releases one participant from the freeze, without ending the scene. Any
/// non-facilitator participant may also release themselves with
/// `+timestop/release`, `+timestop/release me`, or `+timestop/release <self>`
/// (same as `+timestop/leave`). The facilitator releases *themselves* via
/// `+timestop/end`.
fn timestop_release(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let arg = ctx.args.raw().trim().to_string();
    if let Some(s) = state_ref(ctx).active_scene_of(actor).cloned()
        && s.facilitator != actor
    {
        let targeting_self = arg.is_empty()
            || arg.eq_ignore_ascii_case("me")
            || mush_core::match_object(ctx.w, actor, &arg).ok() == Some(actor);
        if targeting_self {
            return release_member(ctx, s.id, actor, true);
        }
    }
    let s = driver_scene(ctx)?;
    if arg.is_empty() {
        return Err(CmdError::msg("Usage: +timestop/release <participant>"));
    }
    let who = mush_core::match_object(ctx.w, actor, &arg)?;
    if !is_staff(ctx.w, actor) && who != actor && is_dark(ctx.w, who) {
        return Err(CmdError::msg("They are not in this scene."));
    }
    if who == s.facilitator {
        return Err(CmdError::msg(
            "The facilitator ends the scene with +timestop/end, not /release.",
        ));
    }
    release_member(ctx, s.id, who, false)
}

fn timestop_end(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let s = driver_scene(ctx)?;
    let now = ctx.w.now();
    let (anchor, members, mut updated) = {
        let st = state(ctx);
        let out = st
            .scenes
            .update_scene(s.id, |rec| {
                rec.status = SceneStatus::Closed;
                rec.pause_reason = None;
                rec.ended_at = Some(now);
                let members: Vec<ObjId> = rec.members().collect();
                (rec.anchor, members, rec.clone())
            })
            .expect("resolved above");
        st.last_activity.remove(&s.id);
        out
    };
    // Release the freeze atomically.
    for obj in members {
        ctx.w.clear_exclusive_scene_member(obj);
    }
    // The closing event is logged BEFORE the record persists, so the archive
    // bound stamped below (H1, D-H-2) sees the chunk that event landed in —
    // an `Ended` that rolls the chunk over would otherwise leave the bound one
    // short. Nothing fallible follows the mutation, so the ledger contract
    // (append only on the success path) holds.
    log_event(
        ctx,
        &updated,
        SceneEventKind::Ended,
        Some(ctx.actor),
        serde_json::json!({}),
    );
    let log_chunks = {
        let st = state_ref(ctx);
        let log_id = updated.id.to_string();
        st.events
            .has_tail(&log_id)
            .then(|| st.events.open_chunk(&log_id))
            .or_else(|| st.known_log_max_chunk.get(&updated.id).copied())
    };
    if let Some(log_chunks) = log_chunks {
        updated.log_chunks = Some(log_chunks);
        state(ctx).scenes.update_scene(updated.id, |rec| {
            rec.log_chunks = Some(log_chunks);
        });
    }
    persist_scene(ctx.out, &updated);
    announce(
        ctx,
        anchor,
        format!("Time resumes — the timestop (scene #{}) ends.", updated.id),
    );
    crate::emit_scene_concluded(ctx, &updated);
    crate::panel::publish(ctx, &updated);
    crate::fire_ended(ctx, &updated);
    // D6: an advisory poll — the scene is already over; the answers are the
    // record of who agreed with ending it here.
    let asker = ctx.actor;
    ask_participants(ctx, &updated, CONSENT_END, asker, |name| {
        format!(
            "{} ended scene #{}. Do you agree with ending it here?",
            name(asker),
            updated.id
        )
    });
    prune_closed_scenes(ctx);
    Ok(())
}

// ----------------------------------------------------------------------
// H1 — the archive: cold pages of a scene's log through the store-read seam
// ----------------------------------------------------------------------

/// Re-stamp a scene's archive bound from the ledger's open chunk after an
/// append that may have rolled the chunk (the seal or post-close consent on a
/// closed scene), and persist the record only when the bound moved (H1, D-H-2).
fn restamp_log_chunks(ctx: &mut Ctx<'_>, id: SceneUid) {
    let log_id = id.to_string();
    let open = {
        let st = state_ref(ctx);
        if !st.events.has_tail(&log_id) {
            return;
        }
        st.events.open_chunk(&log_id)
    };
    let changed = state(ctx)
        .scenes
        .update_scene(id, |rec| {
            if (rec.log_chunks.is_some() || rec.status == SceneStatus::Closed)
                && rec.log_chunks != Some(open)
            {
                rec.log_chunks = Some(open);
                Some(rec.clone())
            } else {
                None
            }
        })
        .flatten();
    if let Some(rec) = changed {
        persist_scene(ctx.out, &rec);
    }
}

/// `+timestop/log/archive [page]` and `+recap/archive [page]` — request one
/// page of a scene's **cold** log (sealed chunks on disk, or a scene closed
/// before the last restart whose tail is no longer in RAM) through the
/// module store-read seam. Page 0 is the newest. The page renders when the
/// read completes ([`ScenesArchiveRead`]); the world loop never waits.
fn archive_read(ctx: &mut Ctx<'_>, recap: bool) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let Some(s) = readable_scene(ctx) else {
        to_actor(ctx, "You are not in a scene.");
        return Ok(());
    };
    // D-H-3: one read in flight per actor; a second is refused, never queued.
    // Verify fold B1: unless the pending one is past the stale window — a read
    // that never launched (refused while booting/recovering) would otherwise
    // wedge this actor's archive until a restart. Superseding it makes any
    // late completion for the old correlation a stale drop.
    let now = ctx.w.now();
    if let Some(p) = state_ref(ctx).pending_reads.get(&actor)
        && now.saturating_sub(p.requested_at) < mush_core::STORE_READ_STALE_SECS
    {
        to_actor(
            ctx,
            "An archive read is already in flight for you; wait for it to answer.",
        );
        return Ok(());
    }
    let raw = ctx.args.raw().trim().to_string();
    let page: u64 = if raw.is_empty() {
        0
    } else {
        raw.parse()
            .map_err(|_| CmdError::msg("Usage: /archive [page]  (page 0 is the newest)"))?
    };
    let log_id = s.id.to_string();
    let (open_chunk, tail_live) = {
        let st = state_ref(ctx);
        (
            st.events.open_chunk(&log_id),
            st.events.next_seq(&log_id) > 0 && !st.archived_on_boot.contains(&s.id),
        )
    };
    // Which chunks are on disk. A live tail (the log is in RAM) means every
    // chunk below the open one is sealed history; a scene closed before the
    // last restart carries its bound on the record; a pre-H1 record without
    // one is paged by probing forward from chunk 0, oldest first.
    let (lo, hi) = if tail_live {
        if open_chunk == 0 {
            to_actor(
                ctx,
                format!(
                    "Nothing of scene #{} is archived yet; its whole log is still live \
                     (+timestop/log).",
                    s.id
                ),
            );
            return Ok(());
        }
        let Some(range) = archive_page_range(open_chunk - 1, page) else {
            to_actor(ctx, "No such archive page.");
            return Ok(());
        };
        range
    } else if let Some(bound) = s.log_chunks {
        let Some(range) = archive_page_range(bound, page) else {
            to_actor(ctx, "No such archive page.");
            return Ok(());
        };
        range
    } else {
        let lo = page.saturating_mul(mush_core::DEFAULT_ARCHIVE_PAGE_CHUNKS);
        (
            lo,
            lo.saturating_add(mush_core::DEFAULT_ARCHIVE_PAGE_CHUNKS - 1),
        )
    };
    let keys: Vec<SmolStr> = (lo..=hi).map(|n| chunk_key(&log_id, n)).collect();
    let correlation = match ctx.read_store(keys) {
        Ok(c) => c,
        Err(error) => {
            to_actor(
                ctx,
                format!("That archive page cannot be requested: {error}."),
            );
            return Ok(());
        }
    };
    state(ctx).pending_reads.insert(
        actor,
        PendingArchiveRead {
            correlation,
            requested_at: now,
            scene: s.id,
            page,
            recap,
            chunk_lo: lo,
            chunk_hi: hi,
        },
    );
    to_actor(
        ctx,
        format!(
            "Reading page {page} of scene #{}'s archive (chunks {lo}–{hi}) …",
            s.id
        ),
    );
    Ok(())
}

/// The scenes module's [`StoreReadCompletion`] (H1): render the archive page
/// a reader asked for, through the **same** renderers the live path uses
/// ([`render_event`] for the timeline, [`recap_line`] plus the frozen
/// witness set for the personal recap).
pub(crate) struct ScenesArchiveRead;

impl StoreReadCompletion for ScenesArchiveRead {
    fn on_read(&self, ctx: &mut Ctx<'_>, correlation: u64, result: StoreReadResult) {
        let actor = ctx.actor;
        let pending = {
            let st = state(ctx);
            match st.pending_reads.get(&actor) {
                Some(p) if p.correlation == correlation => st.pending_reads.remove(&actor),
                Some(p) => {
                    tracing::warn!(
                        %actor,
                        correlation,
                        pending = p.correlation,
                        "scenes: stale archive completion dropped"
                    );
                    return;
                }
                None => {
                    tracing::warn!(
                        %actor,
                        correlation,
                        "scenes: archive completion with no pending read dropped"
                    );
                    return;
                }
            }
        };
        let Some(pending) = pending else {
            return;
        };
        // Re-validate (treaty ruling 3): the actor and the scene must still
        // exist, and the actor must still be entitled to read the scene.
        if ctx.w.get(actor).is_none() {
            return;
        }
        let Some(s) = state_ref(ctx).scenes.get(&pending.scene).cloned() else {
            to_actor(ctx, "That scene no longer exists.");
            return;
        };
        let staff = is_staff(ctx.w, actor);
        if !staff && !s.members().any(|m| m == actor) {
            to_actor(ctx, "You are not a member of that scene.");
            return;
        }
        let log_id = s.id.to_string();
        let docs = match result {
            StoreReadResult::Failed(detail) => {
                to_actor(
                    ctx,
                    format!(
                        "The archive read for scene #{} did not complete ({detail}); ask again.",
                        s.id
                    ),
                );
                return;
            }
            StoreReadResult::Oversized { bytes } => {
                to_actor(
                    ctx,
                    format!(
                        "Page {} of scene #{}'s archive is too large to read at once \
                         ({bytes} bytes).",
                        pending.page, s.id
                    ),
                );
                return;
            }
            // Absent keys are dropped: a chunk past the bound is normal (a
            // seal rolled the chunk after the stamp, or a probe ran off the
            // end); an interior hole is a gap `read_cold_range` reports.
            StoreReadResult::Docs { docs, .. } => docs,
        };
        if docs.is_empty() {
            to_actor(
                ctx,
                format!(
                    "Scene #{} has no archived chunks {}–{}.",
                    s.id, pending.chunk_lo, pending.chunk_hi
                ),
            );
            return;
        }
        let entries = match read_cold_range(&docs, &log_id) {
            Ok(entries) => entries,
            Err(error) => {
                to_actor(
                    ctx,
                    format!(
                        "Page {} of scene #{}'s archive cannot be read: {error}.",
                        pending.page, s.id
                    ),
                );
                return;
            }
        };
        let events: Vec<(u64, SceneEvent)> = entries
            .iter()
            .filter_map(|e| {
                serde_json::from_value::<SceneEvent>(e.value.clone())
                    .ok()
                    .map(|ev| (e.seq, ev))
            })
            .collect();
        if pending.recap {
            // The personal recap: only what this viewer perceived (everything,
            // for staff), by the witness set frozen when each event was recorded.
            let lines: Vec<String> = events
                .iter()
                .filter(|(_, ev)| staff || ev.actor == Some(actor) || ev.witnesses.contains(&actor))
                .filter_map(|(_, ev)| recap_line(ctx, &s, actor, staff, ev))
                .collect();
            to_actor(
                ctx,
                format!(
                    "Recap of {} (scene #{}), archive page {} — as you witnessed it:",
                    s.title, s.id, pending.page
                ),
            );
            if lines.is_empty() {
                to_actor(ctx, "  (nothing you witnessed)");
            }
            for l in lines {
                event_to_actor(ctx, "  ", &l);
            }
        } else {
            let privileged = actor == s.facilitator || staff;
            let lines: Vec<(u64, String)> = events
                .iter()
                .filter_map(|(seq, ev)| {
                    render_event(ctx.w, &s, actor, staff, privileged, ev)
                        .map(|rendered| (*seq, rendered))
                })
                .collect();
            to_actor(
                ctx,
                format!(
                    "Scene #{} — archive page {} (chunks {}–{}), {} event(s):",
                    s.id,
                    pending.page,
                    pending.chunk_lo,
                    pending.chunk_hi,
                    lines.len()
                ),
            );
            for (seq, l) in lines {
                event_to_actor(ctx, &format!("  {seq:>3}. "), &l);
            }
        }
    }
}

// ----------------------------------------------------------------------
// +scene  (read-only)  +  +timestop/log  +  +recap
// ----------------------------------------------------------------------

/// Whether `ev` is a `Joined`/`Left` event for a `Flags::DARK` non-member
/// visitor that must be concealed from non-staff viewers (EXT-P2-13).
///
/// New moves by `Flags::DARK` non-members are skipped at recording time in
/// `on_moved`; this read-side guard also hides legacy persisted entries across
/// `+timestop/log`, `+timestop/log/archive`, `+recap`, and `+recap/archive`.
fn is_hidden_dark_visitor_event(
    w: &World,
    scene: &SceneRecord,
    viewer: ObjId,
    staff: bool,
    ev: &SceneEvent,
) -> bool {
    if staff {
        return false;
    }
    let Some(actor) = ev.actor else {
        return false;
    };
    if actor == viewer || !is_dark(w, actor) {
        return false;
    }
    match ev.kind {
        SceneEventKind::Joined | SceneEventKind::Left => !scene.members().any(|m| m == actor),
        SceneEventKind::Released | SceneEventKind::Rolled => true,
        SceneEventKind::Said => {
            let narr = ev
                .detail
                .get("narr")
                .and_then(serde_json::Value::as_str)
                .unwrap_or("");
            !matches!(narr, "emit" | "spoof")
        }
        _ => false,
    }
}

/// Render one recorded [`SceneEvent`] to a one-line summary for `viewer`, or
/// `None` if the event must be hidden from this viewer.
///
/// Consent votes are attributed only when `privileged` (facilitator or staff)
/// or when the event is the viewer's own vote, matching [`consent_lines`] so
/// `+timestop/log` and `+timestop/log/archive` cannot deanonymize another
/// participant's consent choice. `Emit`/`Spoof` events omit their author for
/// non-staff viewers so `+timestop/log` cannot de-anonymize emits/spoofs.
/// Legacy `Joined`/`Left`/`Released`/`Said` (non-emit/spoof)/`Rolled` events
/// for currently `Flags::DARK` actors are omitted for non-staff viewers.
fn render_event(
    w: &World,
    scene: &SceneRecord,
    viewer: ObjId,
    staff: bool,
    privileged: bool,
    ev: &SceneEvent,
) -> Option<String> {
    if is_hidden_dark_visitor_event(w, scene, viewer, staff, ev) {
        return None;
    }
    let who = ev.actor.map_or_else(String::new, |a| {
        if staff || a == viewer || !is_dark(w, a) {
            display_name(w, a)
        } else {
            "Someone".to_string()
        }
    });
    let s = |k: &str| ev.detail.get(k).and_then(|v| v.as_str()).unwrap_or("");
    let line = match ev.kind {
        SceneEventKind::Started => "The scene began.".to_string(),
        SceneEventKind::TurnAdvanced => {
            let round = ev
                .detail
                .get("round")
                .and_then(serde_json::Value::as_u64)
                .unwrap_or(0);
            if ev.detail.get("npc_turn") == Some(&serde_json::Value::Bool(true)) {
                format!("Round {round} — {who}'s turn (an NPC: its decision was requested).")
            } else {
                format!("Round {round} — {who}'s turn.")
            }
        }
        SceneEventKind::Paused => "The scene was paused.".to_string(),
        SceneEventKind::Resumed => "The scene resumed.".to_string(),
        SceneEventKind::Released => format!("{who} was released from the scene."),
        SceneEventKind::Ended => "The scene ended.".to_string(),
        SceneEventKind::Said => {
            let narr = s("narr");
            if !staff && matches!(narr, "emit" | "spoof") {
                format!("[{narr}]: {}", s("text"))
            } else {
                format!("{who} [{narr}]: {}", s("text"))
            }
        }
        SceneEventKind::Rolled => format!("{who} rolled: {}", s("summary")),
        SceneEventKind::Joined => format!("{who} arrives."),
        SceneEventKind::Left => format!("{who} leaves."),
        SceneEventKind::Sealed => format!("{who} sealed the outcome: {}.", s("outcome")),
        SceneEventKind::Consent => {
            let label = if privileged || ev.actor == Some(viewer) {
                who
            } else {
                "A participant".to_string()
            };
            format!("{label} on {}: {}.", s("about"), s("choice"))
        }
        SceneEventKind::Rewound => format!("{who} rewound the turn (round {}).", s("round")),
    };
    Some(line)
}

/// `+timestop/log` — the recent (RAM-resident tail) events of the scene you are
/// in, as a deterministic mechanical timeline. Older, sealed history is on
/// disk and pages in through `+timestop/log/archive` (H1); for a
/// normal-length scene the tail is the whole log.
fn timestop_log(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let Some(s) = readable_scene(ctx) else {
        to_actor(ctx, "You are not in a scene.");
        return Ok(());
    };
    let log_id = s.id.to_string();
    // Distinguish "nothing recorded" from "the open tail rolled over" — the
    // total is the ledger's sequence count, not just the RAM tail's length.
    // Closed scenes loaded at boot are served through `+timestop/log/archive`
    // even when their open tail is kept resident for post-restart sealing.
    let (total, archived_on_boot) = {
        let st = state_ref(ctx);
        (
            st.events.next_seq(&log_id),
            st.archived_on_boot.contains(&s.id),
        )
    };
    if total == 0 || (s.status == SceneStatus::Closed && archived_on_boot) {
        let msg = if s.status == SceneStatus::Closed {
            format!(
                "Scene #{}'s transcript is archived; read it with +timestop/log/archive [page].",
                s.id
            )
        } else {
            format!("Scene #{} has no recorded events yet.", s.id)
        };
        to_actor(ctx, msg);
        return Ok(());
    }
    let staff = is_staff(ctx.w, ctx.actor);
    let privileged = ctx.actor == s.facilitator || staff;
    let viewer = ctx.actor;
    let entries = state_ref(ctx).events.open_entries(&log_id).to_vec();
    let archived = total.saturating_sub(entries.len() as u64);
    let lines: Vec<(u64, String)> = entries
        .iter()
        .filter_map(|e| {
            serde_json::from_value::<SceneEvent>(e.value.clone())
                .ok()
                .and_then(|ev| render_event(ctx.w, &s, viewer, staff, privileged, &ev))
                .map(|rendered| (e.seq, rendered))
        })
        .collect();
    let header = if archived > 0 {
        let visible_total = archived.saturating_add(lines.len() as u64);
        format!(
            "Scene #{} — showing {} of {} events ({} earlier are in the archive: \
             +timestop/log/archive):",
            s.id,
            lines.len(),
            visible_total,
            archived
        )
    } else {
        format!("Scene #{} — {} event(s):", s.id, lines.len())
    };
    to_actor(ctx, header);
    for (seq, line) in lines {
        event_to_actor(ctx, &format!("  {seq:>3}. "), &line);
    }
    Ok(())
}

/// Render one witnessed [`SceneEvent`] as a line of narrative prose, or `None`
/// to omit purely structural events (or concealed DARK visitor moves) from the
/// recap.
fn recap_line(
    ctx: &Ctx<'_>,
    scene: &SceneRecord,
    viewer: ObjId,
    staff: bool,
    ev: &SceneEvent,
) -> Option<String> {
    if is_hidden_dark_visitor_event(ctx.w, scene, viewer, staff, ev) {
        return None;
    }
    let who = ev
        .actor
        .map_or_else(String::new, |a| display_name(ctx.w, a));
    let s = |k: &str| {
        ev.detail
            .get(k)
            .and_then(|v| v.as_str())
            .unwrap_or("")
            .to_string()
    };
    match ev.kind {
        SceneEventKind::Started => Some("The scene begins.".to_string()),
        SceneEventKind::TurnAdvanced => {
            let r = ev
                .detail
                .get("round")
                .and_then(serde_json::Value::as_u64)
                .unwrap_or(0);
            Some(format!("-- round {r} --"))
        }
        SceneEventKind::Said => Some(match s("narr").as_str() {
            "say" => format!("{who} says, \"{}\"", s("text")),
            "pose" => format!("{who} {}", s("text")),
            "semipose" => format!("{who}{}", s("text")),
            "emit" | "spoof" => s("text"),
            _ => format!("{who}: {}", s("text")),
        }),
        SceneEventKind::Rolled => Some(format!("{who} rolls — {}", s("summary"))),
        SceneEventKind::Joined => Some(format!("{who} arrives.")),
        SceneEventKind::Left => Some(format!("{who} departs.")),
        SceneEventKind::Ended => Some("The scene ends.".to_string()),
        SceneEventKind::Sealed => Some(format!("The outcome is sealed: {}.", s("outcome"))),
        SceneEventKind::Rewound => Some("-- the turn goes back --".to_string()),
        // Pause/resume/release and consent answers are operational, not
        // narrative.
        SceneEventKind::Paused
        | SceneEventKind::Resumed
        | SceneEventKind::Released
        | SceneEventKind::Consent => None,
    }
}

/// `+recap` — a narrative recap of the scene you are in, filtered to the events
/// **you witnessed** (a personal recap; staff see everything). Distinct from
/// `+timestop/log`, which is the raw mechanical timeline. Reads the RAM-resident
/// tail; a finished scene from a prior session is read with `+recap/archive`
/// (H1), through the same witness filter and renderer.
fn scene_recap(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("archive") {
        return archive_read(ctx, true);
    }
    let actor = ctx.actor;
    let Some(s) = readable_scene(ctx) else {
        to_actor(ctx, "You are not in a scene.");
        return Ok(());
    };
    let staff = is_staff(ctx.w, actor);
    let log_id = s.id.to_string();
    let (total, archived_on_boot) = {
        let st = state_ref(ctx);
        (
            st.events.next_seq(&log_id),
            st.archived_on_boot.contains(&s.id),
        )
    };
    if total == 0 || (s.status == SceneStatus::Closed && archived_on_boot) {
        let msg = if s.status == SceneStatus::Closed {
            "That scene's transcript is archived; read it with +recap/archive [page]."
        } else {
            "Nothing has happened yet."
        };
        to_actor(
            ctx,
            format!("Recap of {} (scene #{}): {msg}", s.title, s.id),
        );
        return Ok(());
    }
    let entries = state_ref(ctx).events.open_entries(&log_id).to_vec();
    let omitted = total.saturating_sub(entries.len() as u64);
    let lines: Vec<String> = entries
        .iter()
        .filter_map(|e| serde_json::from_value::<SceneEvent>(e.value.clone()).ok())
        // Personal recap: only what this viewer perceived (all events, for
        // staff). The witness set was frozen when each event was recorded.
        .filter(|ev| staff || ev.actor == Some(actor) || ev.witnesses.contains(&actor))
        .filter_map(|ev| recap_line(ctx, &s, actor, staff, &ev))
        .collect();
    to_actor(
        ctx,
        format!(
            "Recap of {} (scene #{}) — as you witnessed it:",
            s.title, s.id
        ),
    );
    if omitted > 0 {
        to_actor(
            ctx,
            format!("  (… {omitted} earlier event(s) are in the archive: +recap/archive …)"),
        );
    }
    if lines.is_empty() {
        to_actor(ctx, "  (nothing you witnessed)");
    }
    for l in lines {
        event_to_actor(ctx, "  ", &l);
    }
    Ok(())
}

fn show_scene(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let Some(s) = readable_scene(ctx) else {
        to_actor(ctx, "You are not in a scene.");
        return Ok(());
    };
    let viewer = ctx.actor;
    let mut lines = vec![
        format!("{} (scene #{}) — {}", s.title, s.id, s.status.label()),
        turn_line_for(ctx.w, viewer, &s),
    ];
    let order: Vec<String> = s
        .participants
        .iter()
        .enumerate()
        .filter(|(_, p)| can_see_actor(ctx.w, viewer, **p))
        .map(|(i, &p)| {
            let marker = if i == s.turn_index { " <=" } else { "" };
            format!("  {}{}", display_name(ctx.w, p), marker)
        })
        .collect();
    lines.push("Participants (turn order):".to_string());
    lines.extend(order);
    if let Some(PauseReason::ServerRestart) = s.pause_reason {
        lines.push(
            "  (paused by a server restart — the facilitator must +timestop/resume)".to_string(),
        );
    }
    if let Some(minutes) = s.nudge_after_s.map(|n| n / 60) {
        lines.push(format!(
            "Nudge: the current actor is asked to pass or hold after {minutes} min on their turn."
        ));
    }
    lines.extend(consent_lines(ctx, &s));
    for line in lines {
        to_actor(ctx, line);
    }
    Ok(())
}

/// Whether `viewer` may read who answered what in the consent requests of `s`: the facilitator and
/// staff. Everybody else reads the counts. The `scenes` feed asks this too.
pub(crate) fn reads_votes(w: &World, viewer: ObjId, s: &SceneRecord) -> bool {
    viewer == s.facilitator || is_staff(w, viewer)
}

/// The consent tally for `+timestop/who` (D6): everyone sees counts; the
/// facilitator and staff also see who answered what.
fn consent_lines(ctx: &Ctx<'_>, s: &SceneRecord) -> Vec<String> {
    let mut subjects: Vec<&str> = s.consent.iter().map(|v| v.about.as_str()).collect();
    subjects.sort_unstable();
    subjects.dedup();
    if subjects.is_empty() {
        return Vec::new();
    }
    let privileged = reads_votes(ctx.w, ctx.actor, s);
    let mut lines = vec!["Consent:".to_string()];
    for about in subjects {
        let tally = s.consent_tally(about);
        let counts: Vec<String> = tally.iter().map(|(c, n)| format!("{n} {c}")).collect();
        lines.push(format!("  {about}: {}", counts.join(", ")));
        if privileged {
            for vote in s.consent.iter().filter(|v| v.about == about) {
                lines.push(format!(
                    "    {} — {} (round {})",
                    viewer_name(ctx.w, ctx.actor, vote.participant),
                    vote.choice,
                    vote.round
                ));
            }
        }
    }
    lines
}

// ----------------------------------------------------------------------
// ---- E6b: B6 — the conferred sealer, the outcome, and the IC floor ----
// ----------------------------------------------------------------------

/// Rule 2 (08i §4): **nothing may let an NPC's completion seal a settlement.**
///
/// The sealer of a scene outcome must be a live world *player* object. An
/// `ObjKind::Npc` is driven by `NpcModule::on_complete` (and, in a later cut, by
/// an LLM controller), so conferring the seal on one would hand a settlement
/// authority to a process, not a principal. Refused at conferral **and** at
/// seal, because the object could in principle change kind in between.
fn is_sealable_principal(w: &World, who: ObjId) -> bool {
    w.get(who).is_some_and(|o| o.kind == ObjKind::Player)
}

/// **Rule 22 for the seal** (E6b independent verify fold, M4): whether `who` stands
/// on one side of run `run`, and so may not be the authority that ends it.
///
/// The answer comes from the composition-frozen [`crate::SealerGate`] the server
/// wires from the economy — `mush-scenes` has no economy edge and the run id is
/// opaque here. A composition that wired none cannot ask the question, and answers
/// `false`: that server has no runs for a seal to settle.
fn seals_own_run(w: &World, run: u64, who: ObjId) -> bool {
    w.module_state::<ScenesState>()
        .and_then(|st| st.sealer_gate.0.clone())
        .is_some_and(|gate| gate(w, run, who))
}

/// The refusal both ends share, so conferral and seal say the same thing.
const SEALER_IS_A_PARTY: &str = "The seal settles that run, so it is never held by someone standing in it — not a party,      not its fixer, not its Johnson.";

/// The scene a **staff** verb names: `@scene/... <id|here>=...`.
fn staff_scene(ctx: &Ctx<'_>, arg: &str) -> Result<SceneRecord, CmdError> {
    let arg = arg.trim();
    let st = state_ref(ctx);
    if arg.is_empty() || arg.eq_ignore_ascii_case("here") {
        let room = actor_room(ctx)?;
        return st
            .latest_scene_at(room)
            .cloned()
            .ok_or_else(|| CmdError::msg("No such scene."));
    }
    let id = arg
        .trim_start_matches('#')
        .parse::<u64>()
        .map_err(|_| CmdError::msg("No such scene."))?;
    st.scenes
        .get(&SceneUid(id))
        .cloned()
        .ok_or_else(|| CmdError::msg("No such scene."))
}

/// Write `rec` back into the state and mirror it. One path, so a scene mutation
/// can never persist without the state agreeing with it.
fn store_scene(ctx: &mut Ctx<'_>, rec: &SceneRecord) {
    if let Some(st) = ctx.w.module_state_mut::<ScenesState>() {
        st.scenes.insert(rec.id, rec.clone());
    }
    persist_scene(ctx.out, rec);
}

/// `+scene` — the read, plus E6b's `/outcome` seal.
fn cmd_scene(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("outcome") {
        scene_outcome(ctx)
    } else {
        show_scene(ctx)
    }
}

fn cmd_scene_staff(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("facilitate") {
        scene_facilitate(ctx)
    } else if ctx.switches.has("icfloor") {
        scene_icfloor(ctx)
    } else {
        Err(CmdError::msg(
            "Usage: @scene/facilitate <scene>=<who>  |  @scene/icfloor <scene>=<unix>",
        ))
    }
}

/// `@scene/facilitate <scene>=<who>` (staff) — confer the **seal** authority.
/// This is not the scene's `facilitator`, which any player grants themselves by
/// starting a scene; it is the conferred authority 08f §4.1 requires.
fn scene_facilitate(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    const USAGE: &str = "Usage: @scene/facilitate <scene>=<who|none> [run=<id>]";
    let lhs = ctx.args.lhs().to_string();
    let raw = ctx.args.rhs().unwrap_or_default().to_string();
    let mut rec = staff_scene(ctx, &lhs)?;
    // E6b verify fold (M2/R12): staff confer **which run** this scene may seal, and
    // `+scene/outcome` may name no other. The id is opaque — `mush-scenes` has no
    // economy edge and never asks what it means — but binding it at conferral is
    // what stops a sealer conferred on one scene from settling somebody else's run
    // by typing its number.
    let (rhs, run) = match find_key(&raw, "run=") {
        Some(at) => {
            let rest = raw[at + "run=".len()..].trim();
            let token = rest.split_whitespace().next().unwrap_or("");
            let run = token
                .trim_start_matches('#')
                .parse::<u64>()
                .map_err(|_| CmdError::msg(USAGE))?;
            (raw[..at].trim().to_string(), Some(run))
        }
        None => (raw.trim().to_string(), None),
    };
    if rhs.is_empty() {
        return Err(CmdError::msg(USAGE));
    }
    if rhs.eq_ignore_ascii_case("none") {
        if rec.outcome.is_some() {
            return Err(CmdError::msg(
                "That scene is already sealed; its sealer is part of the record.",
            ));
        }
        rec.sealer = None;
        rec.seal_run = None;
        store_scene(ctx, &rec);
        to_actor(ctx, format!("Scene #{} can no longer be sealed.", rec.id));
        return Ok(());
    }
    let who = mush_core::match_object(ctx.w, ctx.actor, &rhs)?;
    if !is_sealable_principal(ctx.w, who) {
        return Err(CmdError::msg(
            "Only a player may be conferred a scene's seal — an NPC is driven, not accountable.",
        ));
    }
    if rec.outcome.is_some() {
        return Err(CmdError::msg(
            "That scene is already sealed; its outcome is terminal.",
        ));
    }
    // E6b independent verify fold (M4): **a run's own payee may not be conferred the
    // seal that pays them.** `@scene/facilitate` performed no party check of any
    // kind, and the economy has no edge here to make one — so a staffer could hand a
    // crew member the authority that decides which outcome row their own run pays,
    // and the shipped acceptance test did exactly that. This is 08e answer 22's rule
    // (the authority that ends a run never stands on one side of it) applied to the
    // canon route, where the adjudicator rule already applies it to the other three.
    if let Some(run) = run
        && seals_own_run(ctx.w, run, who)
    {
        return Err(CmdError::msg(SEALER_IS_A_PARTY));
    }
    rec.sealer = Some(who);
    rec.seal_run = run;
    store_scene(ctx, &rec);
    let name = display_name(ctx.w, who);
    to_actor(
        ctx,
        match run {
            Some(id) => format!(
                "{name} may now seal the outcome of scene #{} for run {id}, and for no other.",
                rec.id
            ),
            None => format!(
                "{name} may now seal the outcome of scene #{} — for the chronicle only, since no                  run was named (`run=<id>` binds it to one).",
                rec.id
            ),
        },
    );
    Ok(())
}

/// `@scene/icfloor <scene>=<unix>` (staff) — raise the scene's IC time floor.
/// Monotonic, and it never writes `clock_generation` (08i §9 answer 9).
fn scene_icfloor(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().to_string();
    let rhs = ctx.args.rhs().unwrap_or_default().trim().to_string();
    let mut rec = staff_scene(ctx, &lhs)?;
    let now = ctx.w.game_now_unix();
    let at = if rhs.eq_ignore_ascii_case("now") {
        now
    } else {
        rhs.parse::<i64>()
            .map_err(|_| CmdError::msg("Usage: @scene/icfloor <scene>=<unix seconds|now>"))?
    };
    // E6b verify fold (R4): **monotonic and unrepairable means bounded.** The raise
    // has no inverse anywhere in the crate, so one pasted epoch-millis value would
    // stamp every future canon record from this scene at the year 55 000 for ever.
    // A floor is for catching a scene clock up to the world, so it may not run ahead
    // of the world it is catching up to.
    if at > now.saturating_add(MAX_IC_FLOOR_LEAD_SECS) {
        return Err(CmdError::msg(format!(
            "That floor is further ahead of the world's IC clock than a scene may be raised              (at most {MAX_IC_FLOOR_LEAD_SECS} s). The world reads {now}."
        )));
    }
    // And never after the seal: the outcome's `ic_time` is already canon.
    if rec.outcome.is_some() {
        return Err(CmdError::msg(
            "That scene is already sealed; its IC time is part of the chronicle.",
        ));
    }
    let generation = rec.clock_generation;
    rec.raise_ic_floor(at).map_err(CmdError::msg)?;
    debug_assert_eq!(generation, rec.clock_generation);
    if rec.validate_clock().is_err() {
        return Err(CmdError::msg("The scene IC floor only moves forward."));
    }
    store_scene(ctx, &rec);
    to_actor(
        ctx,
        format!(
            "Scene #{}'s IC floor is now {at} (its clock reads {}).",
            rec.id,
            rec.scene_ic_time()
        ),
    );
    Ok(())
}

/// What `+scene/outcome`'s right-hand side parsed to.
struct OutcomeArgs {
    subjects: Vec<String>,
    run: Option<u64>,
    note: String,
}

/// Parse `<subject>[, <subject>…] run=<id> [note=<text>]`.
///
/// `note=` is greedy to end of line (chronicle prose contains spaces); `run=`
/// is a single token. Everything before either is the comma-separated subject
/// list. Bounded by [`MAX_OUTCOME_SUBJECTS`] and [`MAX_OUTCOME_NOTE_BYTES`].
fn parse_outcome_args(rhs: &str) -> Result<OutcomeArgs, CmdError> {
    let usage = || {
        CmdError::msg("Usage: +scene/outcome <row>=<subject>[,<subject>] run=<id> [note=<text>]")
    };
    let (head, note) = match find_key(rhs, "note=") {
        Some(at) => (&rhs[..at], rhs[at + "note=".len()..].trim().to_string()),
        None => (rhs, String::new()),
    };
    let (head, run) = match find_key(head, "run=") {
        Some(at) => {
            let rest = &head[at + "run=".len()..];
            let token = rest.split_whitespace().next().unwrap_or("");
            let run = token
                .trim_start_matches('#')
                .parse::<u64>()
                .map_err(|_| usage())?;
            (&head[..at], Some(run))
        }
        None => (head, None),
    };
    if note.len() > MAX_OUTCOME_NOTE_BYTES {
        return Err(CmdError::msg(format!(
            "A sealed outcome's note is at most {MAX_OUTCOME_NOTE_BYTES} bytes."
        )));
    }
    let subjects: Vec<String> = head
        .split(',')
        .map(|s| s.trim().to_string())
        .filter(|s| !s.is_empty())
        .collect();
    if subjects.is_empty() {
        return Err(usage());
    }
    if subjects.len() > MAX_OUTCOME_SUBJECTS {
        return Err(CmdError::msg(format!(
            "A sealed outcome names at most {MAX_OUTCOME_SUBJECTS} subjects."
        )));
    }
    Ok(OutcomeArgs {
        subjects,
        run,
        note,
    })
}

/// The byte offset of `key` in `text` at a token boundary, case-insensitively.
fn find_key(text: &str, key: &str) -> Option<usize> {
    let lower = text.to_ascii_lowercase();
    let mut from = 0usize;
    while let Some(rel) = lower[from..].find(key) {
        let at = from + rel;
        let boundary = at == 0
            || lower[..at]
                .chars()
                .next_back()
                .is_some_and(char::is_whitespace);
        if boundary {
            return Some(at);
        }
        from = at + key.len();
    }
    None
}

/// `+scene/outcome <row>=<subject…> run=<id> [note=<text>]` — **the seal**.
///
/// Only from the conferred `sealer` or staff, only once, only on an
/// `Active`/`Paused`/`Closed` scene, and only on a scene that has a sealer at
/// all (fail-closed: `None` means this scene cannot be sealed). The commit is
/// terminal (`mush_canon::commit` pins the deferred prefix), so it is the last
/// mutating act on the path.
fn scene_outcome(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let staff = is_staff(ctx.w, actor);
    let name = ctx.args.lhs().trim().to_string();
    let rhs = ctx.args.rhs().unwrap_or_default().to_string();
    if name.is_empty() {
        return Err(CmdError::msg(
            "Usage: +scene/outcome <row>=<subject>[,<subject>] run=<id> [note=<text>]",
        ));
    }
    let Some(mut rec) = readable_scene(ctx) else {
        return Err(CmdError::msg("You are not in a scene."));
    };
    // Fail closed, before anything else is resolved: no conferred sealer, no
    // seal — for staff too. A scene nobody was made accountable for produces no
    // outcome at all (08f §4.1).
    // E6b verify fold (D9): **one refusal.** "Nobody was conferred the seal here" and
    // "somebody was, and it is not you" were two messages, so any participant could
    // read a staff conferral off the difference — and conferral is told only to the
    // staffer who made it. Staff, who may see everything anyway, keep the detail.
    const NOT_YOURS: &str = "You cannot seal this scene's outcome.";
    let Some(sealer) = rec.sealer else {
        return Err(CmdError::msg(if staff {
            "No one has been conferred the seal on this scene (@scene/facilitate)."
        } else {
            NOT_YOURS
        }));
    };
    if sealer != actor && !staff {
        return Err(CmdError::msg(NOT_YOURS));
    }
    // Rule 2, again at seal: neither the conferred sealer nor the actor may be
    // an NPC, whose completion would otherwise seal a settlement.
    if !is_sealable_principal(ctx.w, sealer) || !is_sealable_principal(ctx.w, actor) {
        return Err(CmdError::msg(
            "Only a player may seal a scene outcome — an NPC is driven, not accountable.",
        ));
    }
    if rec.outcome.is_some() {
        return Err(CmdError::msg(
            "That scene's outcome is already sealed; a seal is written once.",
        ));
    }
    // Rule 2, again at seal: neither the conferred sealer nor the actor may be an
    // NPC. (The check above this one refuses before the scene's state is disclosed.)
    if matches!(rec.status, SceneStatus::Preparing) {
        return Err(CmdError::msg(
            "A scene that has not begun has no outcome to seal.",
        ));
    }
    let args = parse_outcome_args(&rhs)?;
    // E6b verify fold (M2/R12): the seal names **the run staff bound to this scene**,
    // and no other. Giving `run=` is allowed as a confirmation and must agree.
    if let Some(named) = args.run
        && rec.seal_run != Some(named)
    {
        return Err(CmdError::msg(
            "This scene's seal is not for that run. Staff bind a scene to the run it settles              (@scene/facilitate <scene>=<who> run=<id>).",
        ));
    }
    // E6b independent verify fold (M4), **again at seal**: a contract's roster moves
    // between conferral and seal (`+run/crew accept` amends it), so a sealer who was
    // a bystander when staff conferred can be a crew member by the time they seal.
    // Asked of the actor as well as the conferred sealer, because staff may seal too.
    if let Some(run) = rec.seal_run
        && (seals_own_run(ctx.w, run, sealer) || seals_own_run(ctx.w, run, actor))
    {
        return Err(CmdError::msg(SEALER_IS_A_PARTY));
    }
    let mut subjects: Vec<ObjId> = Vec::with_capacity(args.subjects.len());
    for s in &args.subjects {
        let who = mush_core::match_object(ctx.w, actor, s)?;
        if !subjects.contains(&who) {
            subjects.push(who);
        }
    }
    let now = ctx.w.now();
    let outcome = SceneOutcome::new(
        smol_str::SmolStr::new(&name),
        subjects,
        args.note,
        actor,
        now,
    )
    .ok_or_else(|| CmdError::msg("That outcome does not fit a seal's bounds."))?;
    // OPEN 3: the seal **raises the floor to the world IC clock first**, then
    // stamps `scene_ic_time()`. One rule, identical value: the chronicle can
    // never sit before events the settlement followed, and the general floor is
    // the same floor `@scene/icfloor` and cut 6's raise use.
    let ic_now = ctx.w.game_now_unix();
    let _ = rec.raise_ic_floor(ic_now);
    rec.outcome = Some(outcome.clone());
    if let Err(error) = rec.validate_clock() {
        return Err(CmdError::msg(format!(
            "That seal is not recordable: {error}"
        )));
    }
    store_scene(ctx, &rec);
    log_event(
        ctx,
        &rec,
        SceneEventKind::Sealed,
        Some(actor),
        serde_json::json!({ "outcome": name, "run": rec.seal_run }),
    );
    // H1: a seal on a closed scene appends after the close stamped the
    // archive bound; if that append rolled the chunk, the bound moves.
    restamp_log_chunks(ctx, rec.id);
    let anchor = rec.anchor;
    announce(
        ctx,
        anchor,
        format!("The outcome of scene #{} is sealed: {name}.", rec.id),
    );
    // D6: an advisory poll on the sealed outcome. A request is a deferred
    // open, not a world mutation, and nothing after it can fail.
    ask_participants(ctx, &rec, CONSENT_OUTCOME, actor, |namer| {
        format!(
            "{} sealed the outcome of scene #{} as \"{name}\". Do you agree?",
            namer(actor),
            rec.id
        )
    });
    // Terminal, and therefore last (`mush_canon::commit` pins the deferred
    // prefix; nothing mutating may follow it on a path that can still fail).
    crate::emit_scene_outcome(ctx, &rec, &outcome);
    Ok(())
}

// ----------------------------------------------------------------------
// Registration
// ----------------------------------------------------------------------

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.command(
        CommandSpec {
            name: "+timestop".into(),
            shape: ArgShape::Raw,
            switches: vec![
                "who".into(),
                "log".into(),
                "archive".into(),
                "next".into(),
                "pause".into(),
                "resume".into(),
                "rewind".into(),
                "nudge".into(),
                "release".into(),
                "leave".into(),
                "end".into(),
            ],
            help: "+timestop  --  Freeze the current room into an exclusive, turn-based scene: \
                   everyone present is held in place (no wandering off), NPCs stop acting on \
                   their own, and initiative order + rounds are tracked. You become its \
                   facilitator.\n\
                   +timestop/who   --  Show the scene here (round, whose turn, order).\n\
                   +timestop/log   --  Show the scene's recorded event timeline (speech, turns, \
                   arrivals) — a deterministic transcript of what happened.\n\
                   +timestop/log/archive [page]  --  Read older history: the sealed pages of a \
                   long scene's log, or the whole log of a scene that ended before the last \
                   restart. Page 0 is the newest; the page arrives a moment later.\n\
                   +timestop/next  --  (facilitator/staff) Advance to the next turn; wrapping \
                   past the last starts a new round.\n\
                   +timestop/pause , +timestop/resume  --  Freeze / unfreeze turn advancement.\n\
                   +timestop/rewind  --  (facilitator/staff) Step the turn back one participant \
                   (into the previous round if need be); the participants are asked whether they \
                   agree.\n\
                   +timestop/nudge <minutes>|off  --  (facilitator/staff) After that long on their \
                   turn, the current actor is asked to pass or hold; a pass advances the turn.\n\
                   Consent: ending a scene, sealing its outcome and rewinding ask every player \
                   participant to agree or disagree (15 minutes to answer; silence abstains). \
                   Nothing waits on the answers — they are the record, shown in +timestop/who and \
                   the log.\n\
                   +timestop/leave  --  Release yourself from a timestop you did not start.\n\
                   +timestop/release [<who>]  --  (facilitator/staff) Release one participant from \
                   the freeze without ending the scene, or release yourself if you are not the \
                   facilitator.\n\
                   +timestop/end   --  End the scene and release everyone.\n\
                   Staff (Royalty+) can drive or end a scene by standing in its room. A scene \
                   has a durable id and survives a server restart, rehydrating paused until a \
                   facilitator resumes it. See also +scene."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_timestop),
    )?;
    reg.command(
        CommandSpec {
            name: "+scene".into(),
            shape: ArgShape::EqPair,
            switches: vec!["outcome".into()],
            help: "+scene  --  Show the scene you are in: its status, the round and whose turn \
                   it is, and the participants in turn order (your position marked).\n\
                   +scene/outcome <row>=<subject>[,<subject>] run=<id> [note=<text>]  --  Seal \
                   this scene's outcome. Only the conferred sealer (or staff) may, only once, \
                   and only on a scene a staffer conferred the seal on (@scene/facilitate); the \
                   subjects are named here, never inherited from the participant list, and the \
                   run is the contract the seal answers. The seal becomes canon."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_scene),
    )?;
    reg.command(
        CommandSpec {
            name: "@scene".into(),
            shape: ArgShape::EqPair,
            min_role: Role::Royalty,
            switches: vec!["facilitate".into(), "icfloor".into()],
            help: "@scene/facilitate <scene>=<who|none>  --  Confer (or withdraw) the authority \
                   to seal that scene's outcome. This is NOT the scene's facilitator, which any \
                   player grants themselves by starting a scene: a scene with no conferred \
                   sealer cannot be sealed at all. Only a player may be conferred it.\n\
                   @scene/icfloor <scene>=<unix|now>  --  Raise the scene's IC time floor. \
                   Monotonic (a lower value is refused) and it never re-clocks the scene.\n\
                   <scene> is a durable scene id, or `here` for the room you stand in."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_scene_staff),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::ReadOnly);
    reg.command(
        CommandSpec {
            name: "+recap".into(),
            shape: ArgShape::Raw,
            switches: vec!["archive".into()],
            help: "+recap  --  A narrative recap of the scene you are in, told as the events you \
                   witnessed: speech, arrivals, the rounds. (The raw mechanical timeline is \
                   +timestop/log.)\n\
                   +recap/archive [page]  --  The same recap over older history: a long scene's \
                   sealed pages, or a scene that ended before the last restart. Page 0 is the \
                   newest; the page arrives a moment later."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(scene_recap),
    )?;
    reg.classify_commands(mush_core::CommandCompatibility::LegacyPostImage);
    Ok(())
}
