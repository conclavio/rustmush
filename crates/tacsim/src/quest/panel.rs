//! Live WoW-style NPC quest markers (`RoomView.ambient.quest_markers`) and the
//! structured `"tacsim.quests"` panel feed for Unity, Web, and SSH TUI clients.
//!
//! All data is computed directly from authoritative typed quest state
//! (`tacsim.quest`, `tacsim.quest_index`, `tacsim.quest_survey_evidence`,
//! `tacsim.surveys`, `tacsim.passengers`). Every action command emitted in the
//! feed (`accept_cmd`, `decline_cmd`, `check_cmd`, `finish_cmd`, `abandon_cmd`)
//! is a signed, verified `+quest/...` verb.

use std::collections::{BTreeMap, BTreeSet};
use std::hash::{Hash, Hasher};
use std::sync::Arc;

use mush_core::module::{
    EventHook, HookPoint, HookReadContext, ModError, PanelFeedHandle, QueryHandler, Registrar,
    WorldEvent, WorldEventKind, WorldObserver,
};
use mush_core::{Audience, CanonicalId, Ctx, Flags, ObjId, ObjKind, World};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde_json::{Value, json};
use smol_str::SmolStr;

use super::evidence::{SurveyEvidenceBook, checkpoint_live_ready};
use super::model::{
    Checkpoint, ClosureKind, Objective, Prerequisite, QuestDef, QuestIndexKey, QuestKey,
    QuestRecord,
};
use super::{
    available, check_place, checked_with_person, close_world, commands, definitions, evidence,
    paid, store,
};
use crate::port::families::PortHandles;
use crate::port::passenger::store::{Booking, BookingKey};
use crate::surface::survey::{SurveyKey, SurveyRecord};

/// Structured panel feed carrying per-player active quests, available offers at
/// the current room, completed quest history, and live room NPC quest markers.
pub const QUESTS_FEED: &str = "tacsim.quests";

/// Ambient key merged into `RoomView.ambient` for rooms containing quest NPCs.
pub const ROOM_MARKERS_AMBIENT_KEY: &str = "quest_markers";

const MAX_FINGERPRINT_ACTORS: usize = 8_192;

#[derive(Clone)]
struct QuestPanelState {
    feed: PanelFeedHandle,
    fingerprints: BTreeMap<ObjId, u64>,
}

/// Register the `"tacsim.quests"` panel feed, query handler, `RoomAmbient`
/// marker hook, and live push observers (`Moved`, `ActionStateChanged`).
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let feed = reg.panel_feed(QUESTS_FEED)?;
    reg.state(QuestPanelState {
        feed,
        fingerprints: BTreeMap::new(),
    });
    reg.query_handler(QUESTS_FEED, Arc::new(QuestsQuery))?;
    reg.hook(HookPoint::RoomAmbient, Arc::new(QuestAmbientHook));
    reg.subscribe(
        WorldEventKind::ActionStateChanged,
        Arc::new(QuestPushObserver),
    );
    // The observer's `Moved` arm runs only for a callback subscribed to `Moved`
    // (`observers_matching` filters by kind): without this a room change reached
    // the panel only at the next port tick, and never for a player with no rows.
    reg.subscribe_moved("quest_panel_push", 1, Arc::new(QuestPushObserver))?;
    Ok(())
}

struct QuestSnapshot {
    own_rows: Vec<QuestRecord>,
    survey_book: Option<SurveyEvidenceBook>,
    bookings: Vec<Booking>,
    commissions: Vec<SurveyRecord>,
    /// The people for hire in the reader's room, by the check `+sortie/crew` makes. Empty where
    /// the crew contracts cannot be read, so no mark promises a hire that is refused.
    for_hire: BTreeMap<ObjId, String>,
}

fn read_snapshot_from_hook(ctx: &HookReadContext<'_>, actor: ObjId) -> QuestSnapshot {
    let w = ctx.world();
    let Some(handles) = w.module_state::<PortHandles>() else {
        return fallback_snapshot(w, actor);
    };
    let mut own_rows = Vec::new();
    let mut readable = false;
    for scope in [QuestIndexKey::Legacy, QuestIndexKey::Actor(actor)] {
        if let Ok(Some(index)) = ctx.action_state(&handles.families.quest_index, &scope) {
            readable = true;
            for key in &index.keys {
                if let Ok(Some(row)) = ctx.action_state(&handles.families.quests, key)
                    && row.actor == actor
                    && row.check().is_ok()
                {
                    own_rows.push(row.clone());
                }
            }
        } else if ctx
            .action_state(&handles.families.quest_index, &scope)
            .is_ok()
        {
            readable = true;
        }
    }
    if !readable {
        return fallback_snapshot(w, actor);
    }
    let survey_book = ctx
        .action_state(&handles.families.quest_survey_evidence, &actor)
        .ok()
        .flatten()
        .cloned();
    let mut bookings = Vec::new();
    if let Ok(Some(p_index)) = ctx.action_state(&handles.families.passenger_index, &0_u8) {
        for &id in p_index.current.values() {
            if let Ok(Some(row)) = ctx.action_state(&handles.families.passengers, &BookingKey(id))
                && row.check().is_ok()
            {
                bookings.push(row.clone());
            }
        }
    }
    let mut commissions = Vec::new();
    for offer in crate::port::survey::offers() {
        if let Some(key) = SurveyKey::parse(offer.id)
            && let Ok(Some(row)) = ctx.action_state(&handles.families.surveys, &key)
            && row.check().is_ok()
        {
            commissions.push(row.clone());
        }
    }
    QuestSnapshot {
        own_rows,
        survey_book,
        bookings,
        commissions,
        for_hire: crate::detachment::crew::for_hire(w, actor, |handles, npc| {
            ctx.action_state(&handles.contracts, &npc)
                .map_err(|e| e.to_string())
        }),
    }
}

fn read_snapshot_from_ctx(ctx: &Ctx<'_>, actor: ObjId) -> QuestSnapshot {
    let w: &World = ctx.w;
    let Some(handles) = w.module_state::<PortHandles>() else {
        return fallback_snapshot(w, actor);
    };
    let own_rows = store::list_for(ctx, actor)
        .unwrap_or_else(|_| store::list_world(w))
        .into_iter()
        .filter(|row| row.actor == actor)
        .collect();
    let survey_book = ctx
        .action_state(&handles.families.quest_survey_evidence, &actor)
        .ok()
        .flatten()
        .cloned();
    let bookings = crate::port::passenger::store::list(ctx)
        .unwrap_or_else(|_| crate::port::passenger::store::list_world(w));
    let commissions = crate::port::survey::records(ctx).unwrap_or_else(|_| {
        store::commission_rows_world(w)
            .map(<[SurveyRecord]>::to_vec)
            .unwrap_or_default()
    });
    QuestSnapshot {
        own_rows,
        survey_book,
        bookings,
        commissions,
        for_hire: crate::detachment::crew::for_hire(w, actor, |handles, npc| {
            ctx.action_state(&handles.contracts, &npc)
                .map_err(|e| e.to_string())
        }),
    }
}

fn fallback_snapshot(w: &World, actor: ObjId) -> QuestSnapshot {
    let own_rows = store::list_world(w)
        .into_iter()
        .filter(|row| row.actor == actor)
        .collect();
    let bookings = crate::port::passenger::store::list_world(w);
    let commissions = store::commission_rows_world(w)
        .map(<[SurveyRecord]>::to_vec)
        .unwrap_or_default();
    QuestSnapshot {
        own_rows,
        survey_book: None,
        bookings,
        commissions,
        for_hire: BTreeMap::new(),
    }
}

/// Whether each objective of a quest is recorded, or met and ready to be recorded.
fn objectives_met(w: &World, row: &QuestRecord, snap: &QuestSnapshot) -> Vec<bool> {
    row.definition
        .checkpoints
        .iter()
        .enumerate()
        .map(|(idx, cp)| {
            // Transient room-presence objectives (Contact, Observation) can only be checked
            // when they are the active sequential checkpoint (`idx == row.checks.len()`); reporting
            // `live_ready = true` on a later unchecked room checkpoint makes the tracker toggle
            // between two unchecked objectives when walking between rooms.
            idx < row.checks.len()
                || !(idx > row.checks.len()
                    && matches!(
                        cp.objective,
                        Objective::Contact { .. } | Objective::Observation
                    ))
                    && checkpoint_live_ready(
                        w,
                        row,
                        cp,
                        snap.survey_book.as_ref(),
                        &snap.bookings,
                        &snap.commissions,
                    )
        })
        .collect()
}

/// The objective that the player has to do next. `None` when they have to record one first, because
/// every objective is met, or because an objective that is met only in person comes before the
/// record or after it.
fn objective_to_do<'a>(row: &'a QuestRecord, met: &[bool]) -> Option<&'a Checkpoint> {
    let mut unrecorded = row
        .definition
        .checkpoints
        .iter()
        .zip(met)
        .skip(row.checks.len());
    let (first, first_met) = unrecorded.next()?;
    if !first_met {
        return Some(first);
    }
    let (next, _) = unrecorded.find(|(_, met)| !**met)?;
    (!first.objective.in_person() && !next.objective.in_person()).then_some(next)
}

/// [`objective_to_do`] of the reader's own quest, for the journal.
pub(super) fn next_objective<'a>(ctx: &Ctx<'_>, row: &'a QuestRecord) -> Option<&'a Checkpoint> {
    let snap = read_snapshot_from_ctx(ctx, row.actor);
    objective_to_do(row, &objectives_met(ctx.w, row, &snap))
}

struct EligibleOffer {
    npc: ObjId,
    definition: QuestDef,
    passage: Option<Booking>,
    prerequisite_receipt: Option<QuestKey>,
}

fn check_offer_eligible(
    w: &World,
    actor: ObjId,
    npc: ObjId,
    def: QuestDef,
    snap: &QuestSnapshot,
    at_station_fn: &impl Fn(&World, ObjId, &str) -> bool,
) -> Option<EligibleOffer> {
    if !at_station_fn(w, npc, &def.destination) || !available(w, &def) {
        return None;
    }
    for checkpoint in &def.checkpoints {
        if let Objective::PaidPassage {
            npc: traveller_npc, ..
        } = &checkpoint.objective
            && !evidence::paid_passage_available(
                w,
                actor,
                &checkpoint.objective,
                snap.bookings.iter().find(|b| b.npc == *traveller_npc),
            )
        {
            return None;
        }
    }
    if def
        .checkpoints
        .iter()
        .any(|c| c.objective == Objective::SurveyCommission)
        && !crate::port::survey::quest_available(w, actor, &snap.commissions)
    {
        return None;
    }
    let passage = if def.prerequisite == Prerequisite::PaidPassage {
        Some(
            snap.bookings
                .iter()
                .find(|b| paid(w, b, actor, npc, &def))?
                .clone(),
        )
    } else {
        None
    };
    if snap.own_rows.iter().any(|r| {
        r.key.source == def.key
            && match &passage {
                Some(booking) => r.key.booking == Some(booking.id),
                None => r.key.actor == Some(actor),
            }
            && !r.is_restartable_abandoned()
    }) {
        return None;
    }
    if let Some(choice) = &def.choice
        && snap.own_rows.iter().any(|r| {
            !r.closed
                .as_ref()
                .is_some_and(|closed| closed.kind == ClosureKind::Declined)
                && r.definition
                    .choice
                    .as_ref()
                    .is_some_and(|taken| taken.group == choice.group && taken.path != choice.path)
        })
    {
        return None;
    }
    let prerequisite_receipt = match &def.prerequisite {
        Prerequisite::Completed { quest } => Some(
            snap.own_rows
                .iter()
                .find(|row| {
                    row.key.source == *quest && row.completed.is_some() && row.closed.is_none()
                })?
                .key
                .clone(),
        ),
        _ => None,
    };
    Some(EligibleOffer {
        npc,
        definition: def,
        passage,
        prerequisite_receipt,
    })
}

fn npc_visible_in_room(w: &World, room: ObjId, npc: ObjId) -> bool {
    let Some(object) = w.get(npc) else {
        return false;
    };
    let enabled = object
        .attrs
        .get(mush_npc::PROFILE_ATTR)
        .and_then(|a| a.as_json())
        .and_then(|v| serde_json::from_value::<mush_npc::AgentProfile>(v.clone()).ok())
        .is_some_and(|p| p.enabled && p.validate().is_ok());
    enabled
        && object.kind == ObjKind::Npc
        && object.location == Some(room)
        && !object.flags.intersects(Flags::GOING | Flags::DARK)
        && !mush_sim::deployed::is_custodied(w, npc)
}

fn row_ready_at_turn_in(w: &World, row: &QuestRecord, snap: &QuestSnapshot) -> bool {
    if !row.is_active() {
        return false;
    }
    if row.checks.len() == row.definition.checkpoints.len() {
        return evidence::completion_ready(w, row);
    }
    // For guided quests, if every remaining objective is already satisfied live
    // and can be verified right at the turn-in NPC, treat the turn-in NPC as ready!
    if row.definition.is_guided() {
        let remaining = row
            .definition
            .checkpoints
            .get(row.checks.len()..)
            .unwrap_or(&[]);
        return !remaining.is_empty()
            && remaining.iter().all(|cp| {
                !matches!(
                    cp.objective,
                    Objective::Observation
                        | Objective::Passenger { .. }
                        | Objective::Contact { .. }
                ) && checkpoint_live_ready(
                    w,
                    row,
                    cp,
                    snap.survey_book.as_ref(),
                    &snap.bookings,
                    &snap.commissions,
                )
            });
    }
    false
}

fn category_label(def: &QuestDef) -> &str {
    def.category.as_deref().unwrap_or("optional")
}

/// Guided Step 1 and Step 3 canonical keys used to focus Ceres quest markers
/// for newcomers so they follow a clean linear path (enroll -> fuel & stores ->
/// profitable metals haul to Stickney) before optional side quests on Ceres
/// pull them into Stickney-sourced fittings or surface surveying.
const GUIDED_STEP1_ENROLL: &str = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
const GUIDED_STEP3_METALS: &str = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";

/// Returns `true` when an optional Ceres side quest should stay hidden from
/// `!` room markers and the graphical `available` offer list until a pilot has
/// finished their first Ceres -> Stickney freight run (`GUIDED_STEP3_METALS`).
/// Direct CLI `+quest/offer` commands remain available for experienced pilots
/// and integration suites.
fn suppressed_for_new_player_focus(def: &QuestDef, snap: &QuestSnapshot) -> bool {
    if def.is_guided() {
        return false;
    }
    let completed_step3 = snap.own_rows.iter().any(|r| {
        r.key.source == GUIDED_STEP3_METALS && r.completed.is_some() && r.closed.is_none()
    });
    if completed_step3 {
        return false;
    }
    let completed_step1 = snap.own_rows.iter().any(|r| {
        r.key.source == GUIDED_STEP1_ENROLL && r.completed.is_some() && r.closed.is_none()
    });
    match def.key.as_str() {
        // Duplicates Guided Step 1 on Ilse at Ceres Registry.
        "tacsim.quests.first_steps/quest.oduya_first_hull" => true,
        // Requires buying `industrial_parts` at Stickney and selling at Ceres;
        // confusing on Ceres before a pilot has ever visited Stickney.
        "tacsim.quests.first_steps/quest.dov_fittings" => true,
        // Surface surveying/mining pulls newcomers in a second direction before
        // their first corridor run (Guided Steps 5-7 introduce mining cleanly).
        "tacsim.quests.first_steps/quest.qureshi_first_readings"
        | "tacsim.quests.survey_work/quest.qureshi_signed_work" => true,
        // Passenger voyage to Stickney requires a ship first; hold until Step 1 done.
        "tacsim.quests.safe_passage/quest.ma_safe_passage" => !completed_step1,
        _ => false,
    }
}

fn room_markers_for(
    w: &World,
    actor: ObjId,
    room: ObjId,
    snap: &QuestSnapshot,
    can_perceive_fn: impl Fn(ObjId) -> bool,
    at_station_fn: &impl Fn(&World, ObjId, &str) -> bool,
) -> (Vec<Value>, Vec<EligibleOffer>) {
    let mut markers = Vec::new();
    let mut all_offers = Vec::new();
    let npcs: Vec<ObjId> = w
        .contents_of(room)
        .iter()
        .copied()
        .filter(|&id| npc_visible_in_room(w, room, id) && can_perceive_fn(id))
        .collect();
    for npc in npcs {
        let mut turn_in_quests: Vec<&QuestRecord> = snap
            .own_rows
            .iter()
            .filter(|r| r.is_active() && r.turn_in_npc() == npc && row_ready_at_turn_in(w, r, snap))
            .collect();
        turn_in_quests.sort_by(|a, b| {
            b.definition
                .is_guided()
                .cmp(&a.definition.is_guided())
                .then_with(|| a.definition.key.cmp(&b.definition.key))
        });

        let mut offers: Vec<EligibleOffer> = definitions(w, npc)
            .into_iter()
            .filter(|def| !suppressed_for_new_player_focus(def, snap))
            .filter_map(|def| check_offer_eligible(w, actor, npc, def, snap, at_station_fn))
            .collect();
        offers.sort_by(|a, b| {
            b.definition
                .is_guided()
                .cmp(&a.definition.is_guided())
                .then_with(|| a.definition.key.cmp(&b.definition.key))
        });

        let mut in_progress: Vec<&QuestRecord> = snap
            .own_rows
            .iter()
            .filter(|r| r.is_active() && (r.npc == npc || r.turn_in_npc() == npc))
            .collect();
        in_progress.sort_by(|a, b| {
            b.definition
                .is_guided()
                .cmp(&a.definition.is_guided())
                .then_with(|| a.definition.key.cmp(&b.definition.key))
        });

        let npc_name = crate::port::coop::name_of(w, npc);
        if let Some(first) = turn_in_quests.first() {
            markers.push(json!({
                "npc_id": format!("#{}", npc.0),
                "npc_name": npc_name,
                "marker": "turn_in",
                "symbol": "?",
                "quest_key": first.definition.key,
                "quest_title": first.definition.title,
                "category": category_label(&first.definition),
                "quest_count": turn_in_quests.len(),
            }));
        } else if let Some(first) = offers.first() {
            markers.push(json!({
                "npc_id": format!("#{}", npc.0),
                "npc_name": npc_name,
                "marker": "available",
                "symbol": "!",
                "quest_key": first.definition.key,
                "quest_title": first.definition.title,
                "category": category_label(&first.definition),
                "quest_count": offers.len(),
            }));
        } else if let Some(first) = in_progress.first() {
            markers.push(json!({
                "npc_id": format!("#{}", npc.0),
                "npc_name": npc_name,
                "marker": "in_progress",
                "symbol": "?",
                "quest_key": first.definition.key,
                "quest_title": first.definition.title,
                "category": category_label(&first.definition),
                "quest_count": in_progress.len(),
            }));
        } else if let Some(summary) =
            crate::port::passenger::board::awaiting_passage_summary(w, npc)
        {
            markers.push(json!({
                "npc_id": format!("#{}", npc.0),
                "npc_name": npc_name,
                "marker": "passenger",
                "symbol": "$",
                "quest_key": "",
                "quest_title": summary,
                "category": "service",
                "quest_count": 1,
            }));
        } else if let Some(summary) = snap.for_hire.get(&npc) {
            markers.push(json!({
                "npc_id": format!("#{}", npc.0),
                "npc_name": npc_name,
                "marker": "crew_hire",
                "symbol": "#",
                "quest_key": "",
                "quest_title": summary,
                "category": "service",
                "quest_count": 1,
            }));
        }
        all_offers.extend(offers);
    }
    (markers, all_offers)
}

fn reward_summary_for(w: &World, def: &QuestDef, turn_in: ObjId) -> String {
    if let Some(summary) = &def.reward_summary {
        return summary.clone();
    }
    let name = crate::port::coop::name_of(w, turn_in);
    format!("+10 trust and +5 disposition with {name} (once per quest)")
}

fn build_quests_payload(
    w: &World,
    actor: ObjId,
    snap: &QuestSnapshot,
    can_perceive_fn: impl Fn(ObjId) -> bool,
) -> (Value, u64) {
    build_quests_payload_with(
        w,
        actor,
        snap,
        can_perceive_fn,
        &crate::port::passenger::at_station,
    )
}

fn build_quests_payload_with(
    w: &World,
    actor: ObjId,
    snap: &QuestSnapshot,
    can_perceive_fn: impl Fn(ObjId) -> bool,
    at_station_fn: &impl Fn(&World, ObjId, &str) -> bool,
) -> (Value, u64) {
    let room = w.get(actor).and_then(|o| o.location);
    let (room_id_str, room_name_str, room_markers, offers) = match room {
        Some(room_id) => {
            let (markers, offers) =
                room_markers_for(w, actor, room_id, snap, can_perceive_fn, at_station_fn);
            (
                format!("#{}", room_id.0),
                crate::port::coop::name_of(w, room_id),
                markers,
                offers,
            )
        }
        None => (String::new(), String::new(), Vec::new(), Vec::new()),
    };

    let mut active_rows: Vec<&QuestRecord> =
        snap.own_rows.iter().filter(|r| r.is_active()).collect();
    active_rows.sort_by(|a, b| {
        b.definition
            .is_guided()
            .cmp(&a.definition.is_guided())
            .then_with(|| a.definition.key.cmp(&b.definition.key))
    });

    let mut active_json = Vec::with_capacity(active_rows.len());
    let mut fp_hasher = std::collections::hash_map::DefaultHasher::new();
    room.hash(&mut fp_hasher);
    Value::Array(room_markers.clone())
        .to_string()
        .hash(&mut fp_hasher);

    for row in active_rows {
        let giver_id = row.npc;
        let giver_name = crate::port::coop::name_of(w, giver_id);
        let turn_in_id = row.turn_in_npc();
        let turn_in_name = crate::port::coop::name_of(w, turn_in_id);
        let turn_in_here = close_world(w, turn_in_id, actor);
        let giver_here = close_world(w, giver_id, actor);
        let all_checked = row.checks.len() == row.definition.checkpoints.len();
        let ready_to_finish = all_checked && evidence::completion_ready(w, row);

        let mut checkpoints_json = Vec::with_capacity(row.definition.checkpoints.len());
        let mut next_step = String::new();
        let mut next_instructions = String::new();
        let mut next_room_entry = String::new();
        let mut next_room_name = String::new();
        let mut next_objective_ready = false;
        let mut can_check_now = false;

        let met = objectives_met(w, row, snap);
        let to_do = objective_to_do(row, &met);
        let mut go_to_taker = all_checked;
        for (idx, (cp, &live_ready)) in row.definition.checkpoints.iter().zip(&met).enumerate() {
            let recorded = row.checks.get(idx);
            let checked = recorded.is_some();
            let cp_room_name = crate::port::coop::name_of(w, cp.room);
            if idx == row.checks.len() {
                next_objective_ready = live_ready;
                let with_person = checked_with_person(row, cp);
                let at_room = room == Some(cp.room);
                can_check_now =
                    live_ready && (at_room || (with_person && (turn_in_here || giver_here)));
                // The objective to do, or else the place where this one is recorded.
                let next = to_do.unwrap_or(cp);
                next_room_entry.clone_from(&next.room_entry);
                next_room_name = crate::port::coop::name_of(w, next.room);
                if to_do.is_some() {
                    next_step.clone_from(&next.title);
                    next_instructions.clone_from(&next.instructions);
                } else {
                    let place = check_place(w, row, cp);
                    next_step = format!("Record this step {place} (+quest/check)");
                    next_instructions = format!(
                        "You have done this step. Record it {place} (+quest/check #{}={}).",
                        giver_id.0, row.definition.key
                    );
                    go_to_taker = with_person;
                }
            }
            checkpoints_json.push(json!({
                "id": cp.id,
                "title": cp.title,
                "instructions": cp.instructions,
                "room_entry": cp.room_entry,
                "room_name": cp_room_name,
                "checked": checked,
                "live_ready": live_ready,
                "detail_text": recorded.map(|c| c.detail_text.as_str()),
            }));
        }

        if all_checked {
            next_step = format!("Turn in to {turn_in_name}");
            next_instructions = format!(
                "Speak with {turn_in_name} and turn in this quest (+quest/finish #{}={}).",
                turn_in_id.0, row.definition.key
            );
        }
        if go_to_taker && let Some(turn_in_room) = w.get(turn_in_id).and_then(|o| o.location) {
            next_room_name = crate::port::coop::name_of(w, turn_in_room);
            if let Some(entry) = room_entry_for_obj(w, turn_in_room) {
                next_room_entry = entry;
            }
        }

        let check_target = if turn_in_here { turn_in_id } else { giver_id };
        let check_cmd = format!("+quest/check #{}={}", check_target.0, row.definition.key);
        let finish_cmd = format!("+quest/finish #{}={}", turn_in_id.0, row.definition.key);
        let abandon_cmd = format!("+quest/abandon #{}={}", giver_id.0, row.definition.key);
        let can_finish_now = ready_to_finish && turn_in_here;

        row.key.source.hash(&mut fp_hasher);
        row.revision.hash(&mut fp_hasher);
        next_step.hash(&mut fp_hasher);
        next_objective_ready.hash(&mut fp_hasher);
        can_check_now.hash(&mut fp_hasher);
        can_finish_now.hash(&mut fp_hasher);

        active_json.push(json!({
            "key": row.definition.key,
            "title": row.definition.title,
            "category": category_label(&row.definition),
            "introduction": row.definition.introduction,
            "reward_summary": reward_summary_for(w, &row.definition, turn_in_id),
            "giver_id": format!("#{}", giver_id.0),
            "giver_name": giver_name,
            "turn_in_id": format!("#{}", turn_in_id.0),
            "turn_in_name": turn_in_name,
            "turn_in_here": turn_in_here,
            "allow_restart": row.definition.allow_restart,
            "ready_to_finish": ready_to_finish,
            "next_step": next_step,
            "next_instructions": next_instructions,
            "next_room_entry": next_room_entry,
            "next_room_name": next_room_name,
            "next_objective_ready": next_objective_ready,
            "can_check_now": can_check_now,
            "can_finish_now": can_finish_now,
            "check_cmd": check_cmd,
            "finish_cmd": finish_cmd,
            "abandon_cmd": abandon_cmd,
            "checkpoints": checkpoints_json,
        }));
    }

    // An offer's accept and decline commands carry a token good for
    // `OFFER_SECONDS`. Fold a half-life bucket into the fingerprint so the port
    // tick pushes fresh tokens before the ones on the client's panel expire.
    if !offers.is_empty() {
        w.now()
            .div_euclid(commands::OFFER_SECONDS / 2)
            .hash(&mut fp_hasher);
    }
    let mut available_json = Vec::with_capacity(offers.len());
    for offer in offers {
        let def = &offer.definition;
        let giver_id = offer.npc;
        let giver_name = crate::port::coop::name_of(w, giver_id);
        let turn_in_id = def.turn_in_npc.unwrap_or(giver_id);
        let turn_in_name = crate::port::coop::name_of(w, turn_in_id);
        let Ok(token) = commands::compute_offer_token(
            w,
            actor,
            def,
            offer.passage.as_ref(),
            offer.prerequisite_receipt.as_ref(),
        ) else {
            continue;
        };
        let checkpoints: Vec<Value> = def
            .checkpoints
            .iter()
            .map(|cp| {
                json!({
                    "id": cp.id,
                    "title": cp.title,
                    "instructions": cp.instructions,
                    "room_entry": cp.room_entry,
                    "room_name": crate::port::coop::name_of(w, cp.room),
                })
            })
            .collect();
        def.key.hash(&mut fp_hasher);
        giver_id.0.hash(&mut fp_hasher);
        available_json.push(json!({
            "key": def.key,
            "title": def.title,
            "category": category_label(def),
            "introduction": def.introduction,
            "reward_summary": reward_summary_for(w, def, turn_in_id),
            "giver_id": format!("#{}", giver_id.0),
            "giver_name": giver_name,
            "turn_in_id": format!("#{}", turn_in_id.0),
            "turn_in_name": turn_in_name,
            "allow_restart": def.allow_restart,
            "accept_cmd": format!("+quest/accept #{}={token}", giver_id.0),
            "decline_cmd": format!("+quest/decline #{}={token}", giver_id.0),
            "checkpoints": checkpoints,
        }));
    }

    let mut completed_rows: Vec<&QuestRecord> = snap
        .own_rows
        .iter()
        .filter(|r| r.completed.is_some() && r.closed.is_none())
        .collect();
    completed_rows.sort_by(|a, b| {
        b.completed
            .as_ref()
            .map(|s| s.at_utc)
            .cmp(&a.completed.as_ref().map(|s| s.at_utc))
            .then_with(|| a.definition.key.cmp(&b.definition.key))
    });
    let mut completed_json = Vec::with_capacity(completed_rows.len());
    for row in completed_rows {
        let turn_in_id = row.turn_in_npc();
        row.key.source.hash(&mut fp_hasher);
        completed_json.push(json!({
            "key": row.definition.key,
            "title": row.definition.title,
            "category": category_label(&row.definition),
            "giver_name": crate::port::coop::name_of(w, row.npc),
            "turn_in_name": crate::port::coop::name_of(w, turn_in_id),
            "completion": row.definition.completion,
            "reward_summary": reward_summary_for(w, &row.definition, turn_in_id),
            "completed_at_utc": row.completed.as_ref().map_or(0, |s| s.at_utc),
        }));
    }

    let payload = json!({
        "schema": 1,
        "room_id": room_id_str,
        "room_name": room_name_str,
        "room_markers": room_markers,
        "active": active_json,
        "available": available_json,
        "completed": completed_json,
    });
    (payload, fp_hasher.finish())
}

fn room_entry_for_obj(w: &World, room: ObjId) -> Option<String> {
    let content = w.module_state::<mush_content::ContentState>()?;
    for pack_id in [
        "neighborhood.ceres_freeport",
        "neighborhood.stickney_yards",
        "neighborhood.aitken_highport",
        "neighborhood.voltaire_anchorage",
        "neighborhood.isidis_concession",
        "neighborhood.ligeia_terminal",
    ] {
        let Ok(id) = CanonicalId::new(pack_id) else {
            continue;
        };
        let Some(latch) = content.latches.applied(&id) else {
            continue;
        };
        for (entry_id, applied) in latch.entries() {
            if applied.kind().as_str() == "room" && applied.object() == Some(room) {
                return Some(entry_id.as_str().to_owned());
            }
        }
    }
    None
}

struct QuestsQuery;

impl QueryHandler for QuestsQuery {
    fn query(&self, w: &World, actor: ObjId, _params: &Value) -> Result<OutputEvent, RichText> {
        let snap = fallback_snapshot(w, actor);
        let (data, _) = build_quests_payload(w, actor, &snap, |_| true);
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        _params: &Value,
    ) -> Result<OutputEvent, RichText> {
        let snap = read_snapshot_from_hook(context, actor);
        let (data, _) = build_quests_payload(context.world(), actor, &snap, |npc| {
            context.can_perceive(actor, npc)
        });
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

struct QuestAmbientHook;

impl EventHook for QuestAmbientHook {
    fn room_ambient(
        &self,
        ctx: &HookReadContext<'_>,
        looker: ObjId,
        room: ObjId,
    ) -> Vec<(SmolStr, Value)> {
        let w = ctx.world();
        if !w
            .get(looker)
            .is_some_and(|o| o.kind == ObjKind::Player && !o.flags.contains(Flags::GOING))
        {
            return Vec::new();
        }
        let snap = read_snapshot_from_hook(ctx, looker);
        let (markers, _) = room_markers_for(
            w,
            looker,
            room,
            &snap,
            |npc| ctx.can_perceive(looker, npc),
            &crate::port::passenger::at_station,
        );
        if markers.is_empty() {
            return Vec::new();
        }
        vec![(
            SmolStr::new_static(ROOM_MARKERS_AMBIENT_KEY),
            Value::Array(markers),
        )]
    }
}

fn push_actor(ctx: &mut Ctx<'_>, actor: ObjId, force: bool, require_active: bool) {
    if !ctx.w.is_connected(actor) {
        return;
    }
    if !ctx
        .w
        .get(actor)
        .is_some_and(|o| o.kind == ObjKind::Player && !o.flags.contains(Flags::GOING))
    {
        return;
    }
    let snap = read_snapshot_from_ctx(ctx, actor);
    let has_any = !snap.own_rows.is_empty();
    let has_active = snap.own_rows.iter().any(QuestRecord::is_active);
    let had_fp = ctx
        .w
        .module_state::<QuestPanelState>()
        .is_some_and(|s| s.fingerprints.contains_key(&actor));
    if require_active && !has_active && !had_fp {
        return;
    }
    if !force && !has_any && !had_fp {
        return;
    }
    let (data, fp) = build_quests_payload(ctx.w, actor, &snap, |npc| ctx.can_perceive(actor, npc));
    let Some(state) = ctx.w.module_state_mut::<QuestPanelState>() else {
        return;
    };
    let prev = state.fingerprints.get(&actor).copied();
    if !force && prev == Some(fp) {
        return;
    }
    if state.fingerprints.len() >= MAX_FINGERPRINT_ACTORS
        && !state.fingerprints.contains_key(&actor)
    {
        state.fingerprints.clear();
    }
    state.fingerprints.insert(actor, fp);
    // On periodic ticks, never emit an unsolicited initial frame after a restart
    // (clients hydrate via `QueryHandler`); only push once a previously observed
    // active quest state actually changes.
    if require_active && prev.is_none() {
        return;
    }
    let feed = state.feed.clone();
    feed.keyframe_to(ctx, Audience::Actor(actor), data);
}

pub(crate) fn push_connected_if_changed(ctx: &mut Ctx<'_>) {
    let connected: Vec<ObjId> = ctx.w.connected().collect();
    let connected_set: BTreeSet<ObjId> = connected.iter().copied().collect();
    if let Some(state) = ctx.w.module_state_mut::<QuestPanelState>() {
        state
            .fingerprints
            .retain(|id, _| connected_set.contains(id));
    }
    for actor in connected {
        push_actor(ctx, actor, false, true);
    }
}

fn push_on_quest_state_changed(ctx: &mut Ctx<'_>) {
    let connected: Vec<ObjId> = ctx.w.connected().collect();
    let connected_set: BTreeSet<ObjId> = connected.iter().copied().collect();
    if let Some(state) = ctx.w.module_state_mut::<QuestPanelState>() {
        state
            .fingerprints
            .retain(|id, _| connected_set.contains(id));
    }
    for actor in connected {
        push_actor(ctx, actor, false, false);
    }
}

struct QuestPushObserver;

impl WorldObserver for QuestPushObserver {
    fn on_event(&self, ctx: &mut Ctx<'_>, ev: &WorldEvent) {
        match ev {
            WorldEvent::Moved { who, .. } if ctx.w.is_connected(*who) => {
                push_actor(ctx, *who, true, false);
            }
            WorldEvent::ActionStateChanged { owner, family, .. }
                if owner.as_str() == crate::NS
                    && matches!(
                        family.as_str(),
                        "tacsim.quest" | "tacsim.quest_index" | "tacsim.quest_survey_evidence"
                    ) =>
            {
                push_on_quest_state_changed(ctx);
            }
            _ => {}
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::quest::evidence::{MineReceipt, ObjectiveProof, SurveyEvidenceBook, TradeReceipt};
    use crate::quest::model::{
        CheckEvidence, Checkpoint, ClosedQuest, ClosureKind, Objective, Prerequisite, QuestDef,
        QuestKey, QuestRecord, Stamp, detail_hash,
    };
    use mush_core::{Attr, GOD};

    fn make_guided_def(npc_turn_in: Option<ObjId>, room: ObjId) -> QuestDef {
        QuestDef {
            schema: 1,
            key: "tacsim.quests.guided_onboarding/quest.test_step".into(),
            title: "Test Guided Step".into(),
            introduction: "Walk through this optional guided step.".into(),
            destination: "ceres".into(),
            prerequisite: Prerequisite::Open,
            choice: None,
            category: Some("guided".into()),
            reward_summary: Some("Guided Step Reward".into()),
            turn_in_npc: npc_turn_in,
            turn_in_destination: npc_turn_in.map(|_| "ceres".into()),
            allow_restart: true,
            checkpoints: vec![Checkpoint {
                id: "buy_fuel".into(),
                title: "Buy propellant".into(),
                room_pack: "neighborhood.ceres_freeport".into(),
                room_entry: "room.c07_exchange".into(),
                room,
                detail: String::new(),
                objective: Objective::MarketPurchase {
                    market: "ceres".into(),
                    commodity: "propellant".into(),
                    quantity: 5,
                },
                instructions: "Buy 5 tonnes of propellant.".into(),
            }],
            completion: "Step completed cleanly.".into(),
        }
    }

    #[test]
    fn new_objective_proofs_validate_purchase_sale_refit_and_surface_mine() {
        let accepted = Stamp {
            at_ic: 100,
            at_utc: 100,
        };
        let checked = Stamp {
            at_ic: 120,
            at_utc: 120,
        };
        let buy_obj = Objective::MarketPurchase {
            market: "ceres".into(),
            commodity: "provisions".into(),
            quantity: 10,
        };
        let buy_proof = ObjectiveProof::MarketPurchase {
            purchase: TradeReceipt {
                actor: ObjId(7),
                quote: 1,
                contract: 1,
                transaction: 1,
                market: "ceres".into(),
                commodity: "provisions".into(),
                quantity: 10,
                hold: 1,
                purchase: true,
                accepted_at: 105,
                settled_at: 110,
            },
            extra_purchases: Vec::new(),
        };
        assert!(
            buy_proof
                .check_for(&buy_obj, ObjId(7), &accepted, &checked)
                .is_ok()
        );
        assert!(
            buy_proof
                .check_for(&buy_obj, ObjId(8), &accepted, &checked)
                .is_err()
        );

        let sell_obj = Objective::MarketSale {
            market: "stickney".into(),
            commodity: "carbon_ore".into(),
            quantity: 1,
        };
        let sell_proof = ObjectiveProof::MarketSale {
            sale: TradeReceipt {
                actor: ObjId(7),
                quote: 2,
                contract: 2,
                transaction: 2,
                market: "stickney".into(),
                commodity: "carbon_ore".into(),
                quantity: 2,
                hold: 1,
                purchase: false,
                accepted_at: 105,
                settled_at: 115,
            },
            extra_sales: Vec::new(),
        };
        assert!(
            sell_proof
                .check_for(&sell_obj, ObjId(7), &accepted, &checked)
                .is_ok()
        );

        let refit_obj = Objective::ShipRefit {
            unit: "tacsim.unit.dray_p".into(),
        };
        let refit_proof = ObjectiveProof::ShipRefit {
            actor: ObjId(7),
            hull: ObjId(20),
            unit: "tacsim.unit.dray_p".into(),
        };
        assert!(
            refit_proof
                .check_for(&refit_obj, ObjId(7), &accepted, &checked)
                .is_ok()
        );

        let mine_obj = Objective::SurfaceMine {
            commodity: "carbon_ore".into(),
            quantity: 1,
        };
        let mine_receipt = MineReceipt {
            actor: ObjId(7),
            tv: ObjId(30),
            ordinal: 3,
            site: CanonicalId::new("ahuna_port").unwrap(),
            commodity: "carbon_ore".into(),
            quantity: 2,
            due_ic: 110,
            at_utc: 112,
        };
        let mine_proof = ObjectiveProof::SurfaceMine {
            receipt: mine_receipt.clone(),
        };
        assert!(
            mine_proof
                .check_for(&mine_obj, ObjId(7), &accepted, &checked)
                .is_ok()
        );
        let book = SurveyEvidenceBook {
            schema: 1,
            actor: ObjId(7),
            scan: None,
            sound: None,
            mined: vec![mine_receipt],
        };
        assert!(book.check().is_ok());
        assert!(evidence::proof_current(Some(&book), ObjId(7), &mine_proof));
    }

    #[test]
    fn guided_quests_can_abandon_and_restart_while_non_guided_stay_terminal() {
        let def = make_guided_def(None, ObjId(20));
        let mut active = QuestRecord {
            schema: 1,
            key: QuestKey {
                source: def.key.clone(),
                booking: None,
                actor: Some(ObjId(11)),
            },
            revision: 1,
            actor: ObjId(11),
            npc: ObjId(10),
            passage: None,
            prerequisite_receipt: None,
            definition: def,
            accepted: Stamp {
                at_ic: 10,
                at_utc: 10,
            },
            checks: Vec::new(),
            completed: None,
            closed: None,
            restart_count: 0,
        };
        assert!(store::progress_valid(None, &active));

        let mut abandoned = active.clone();
        abandoned.revision = 2;
        abandoned.closed = Some(ClosedQuest {
            kind: ClosureKind::Abandoned,
            at: Stamp {
                at_ic: 20,
                at_utc: 20,
            },
        });
        assert!(store::progress_valid(Some(&active), &abandoned));
        assert!(abandoned.is_restartable_abandoned());

        let mut restarted = abandoned.clone();
        restarted.revision = 3;
        restarted.restart_count = 1;
        restarted.accepted = Stamp {
            at_ic: 30,
            at_utc: 30,
        };
        restarted.closed = None;
        assert!(store::progress_valid(Some(&abandoned), &restarted));

        // Legacy non-restartable quests cannot reopen once abandoned.
        active.definition.allow_restart = false;
        abandoned.definition.allow_restart = false;
        restarted.definition.allow_restart = false;
        assert!(!abandoned.is_restartable_abandoned());
        assert!(!store::progress_valid(Some(&abandoned), &restarted));
    }

    #[test]
    fn quest_markers_prioritize_turn_in_over_available_over_in_progress() {
        let mut w = World::new_minimal();
        let room = w
            .create(ObjKind::Room, "Port Watch Arrivals", GOD, None)
            .unwrap();
        let player = w
            .create(ObjKind::Player, "Captain", GOD, Some(room))
            .unwrap();
        let npc = w
            .create(ObjKind::Npc, "Maren Halvorsen", GOD, Some(room))
            .unwrap();
        w.set_connected(player, true);
        w.set_attr(
            npc,
            mush_npc::PROFILE_ATTR,
            Attr::json(json!(mush_npc::AgentProfile::default()), GOD),
        )
        .unwrap();

        let def = make_guided_def(Some(npc), room);
        w.set_attr(
            npc,
            crate::quest::DEFINITION_ATTR,
            Attr::json(serde_json::to_value(&def).unwrap(), GOD),
        )
        .unwrap();

        // 1. No active quest: marker is "available" ("!") with signed accept_cmd!
        let empty_snap = QuestSnapshot {
            own_rows: Vec::new(),
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        let (payload, _) =
            build_quests_payload_with(&w, player, &empty_snap, |_| true, &|_, _, _| true);
        assert_eq!(payload["room_markers"][0]["marker"], "available");
        assert_eq!(payload["room_markers"][0]["symbol"], "!");
        assert!(
            payload["available"][0]["accept_cmd"]
                .as_str()
                .unwrap()
                .starts_with(&format!("+quest/accept #{}=", npc.0))
        );

        // 2. Active quest not yet checked: marker is "in_progress" ("?").
        let active_row = QuestRecord {
            schema: 1,
            key: QuestKey {
                source: def.key.clone(),
                booking: None,
                actor: Some(player),
            },
            revision: 1,
            actor: player,
            npc,
            passage: None,
            prerequisite_receipt: None,
            definition: def.clone(),
            accepted: Stamp {
                at_ic: 10,
                at_utc: 10,
            },
            checks: Vec::new(),
            completed: None,
            closed: None,
            restart_count: 0,
        };
        let in_prog_snap = QuestSnapshot {
            own_rows: vec![active_row.clone()],
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        let (payload, _) =
            build_quests_payload_with(&w, player, &in_prog_snap, |_| true, &|_, _, _| true);
        assert_eq!(payload["room_markers"][0]["marker"], "in_progress");
        assert_eq!(payload["room_markers"][0]["symbol"], "?");
        assert_eq!(payload["active"].as_array().unwrap().len(), 1);

        // 3. All checkpoints verified: marker upgrades to "turn_in" ("?")!
        let mut ready_row = active_row;
        ready_row.revision = 2;
        ready_row.checks.push(CheckEvidence {
            checkpoint: "buy_fuel".into(),
            room,
            detail_hash: detail_hash("Verified.").unwrap(),
            detail_text: "Verified.".into(),
            at: Stamp {
                at_ic: 20,
                at_utc: 20,
            },
            proof: None,
        });
        let turn_in_snap = QuestSnapshot {
            own_rows: vec![ready_row],
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        let (payload, _) =
            build_quests_payload_with(&w, player, &turn_in_snap, |_| true, &|_, _, _| true);
        assert_eq!(payload["room_markers"][0]["marker"], "turn_in");
        assert_eq!(payload["room_markers"][0]["symbol"], "?");
        assert_eq!(payload["active"][0]["can_finish_now"], true);
    }

    #[test]
    fn the_objective_to_do_skips_what_is_met_but_never_what_is_met_only_in_person() {
        let mut definition = make_guided_def(None, ObjId(20));
        let mut second = definition.checkpoints[0].clone();
        second.id = "buy_provisions".into();
        definition.checkpoints.push(second);
        let mut row = QuestRecord {
            schema: 1,
            key: QuestKey {
                source: definition.key.clone(),
                booking: None,
                actor: Some(ObjId(11)),
            },
            revision: 1,
            actor: ObjId(11),
            npc: ObjId(10),
            passage: None,
            prerequisite_receipt: None,
            definition,
            accepted: Stamp {
                at_ic: 10,
                at_utc: 10,
            },
            checks: Vec::new(),
            completed: None,
            closed: None,
            restart_count: 0,
        };
        let to_do = |row: &QuestRecord, met: &[bool]| {
            objective_to_do(row, met).map(|checkpoint| checkpoint.id.clone())
        };
        assert_eq!(to_do(&row, &[false, false]).as_deref(), Some("buy_fuel"));
        assert_eq!(
            to_do(&row, &[true, false]).as_deref(),
            Some("buy_provisions")
        );
        assert_eq!(to_do(&row, &[true, true]), None);

        // A meeting is recorded on the spot, so it is not skipped, and it waits for the records
        // before it.
        for meeting in 0..2 {
            let mut contact = row.clone();
            contact.definition.checkpoints[meeting].objective =
                Objective::Contact { npc: ObjId(30) };
            assert_eq!(to_do(&contact, &[true, false]), None);
        }

        row.checks.push(CheckEvidence {
            checkpoint: "buy_fuel".into(),
            room: ObjId(20),
            detail_hash: detail_hash("Verified.").unwrap(),
            detail_text: "Verified.".into(),
            at: Stamp {
                at_ic: 20,
                at_utc: 20,
            },
            proof: None,
        });
        assert_eq!(
            to_do(&row, &[true, false]).as_deref(),
            Some("buy_provisions")
        );
    }

    #[test]
    fn new_player_focus_hides_distracting_ceres_side_quests_until_step3_completed() {
        let make_def = |key: &str, category: Option<&str>| QuestDef {
            schema: 1,
            key: key.to_owned(),
            title: "Test".to_owned(),
            introduction: String::new(),
            destination: "ceres".to_owned(),
            prerequisite: Prerequisite::Open,
            choice: None,
            checkpoints: Vec::new(),
            completion: String::new(),
            turn_in_npc: None,
            turn_in_destination: None,
            category: category.map(str::to_owned),
            allow_restart: false,
            reward_summary: None,
        };
        let empty = QuestSnapshot {
            own_rows: Vec::new(),
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        let guided = make_def(GUIDED_STEP1_ENROLL, Some("guided"));
        let dov = make_def("tacsim.quests.first_steps/quest.dov_fittings", None);
        let qureshi = make_def(
            "tacsim.quests.first_steps/quest.qureshi_first_readings",
            None,
        );
        let oduya_dup = make_def("tacsim.quests.first_steps/quest.oduya_first_hull", None);
        let ma_local = make_def("tacsim.quests.first_steps/quest.ma_connections", None);
        let ma_pass = make_def("tacsim.quests.safe_passage/quest.ma_safe_passage", None);

        assert!(!suppressed_for_new_player_focus(&guided, &empty));
        assert!(suppressed_for_new_player_focus(&dov, &empty));
        assert!(suppressed_for_new_player_focus(&qureshi, &empty));
        assert!(suppressed_for_new_player_focus(&oduya_dup, &empty));
        assert!(suppressed_for_new_player_focus(&ma_pass, &empty));
        assert!(!suppressed_for_new_player_focus(&ma_local, &empty));

        // Once Step 3 (Metals Down the Corridor) is complete, all optional side quests appear.
        let step3_done = QuestSnapshot {
            own_rows: vec![QuestRecord {
                schema: 1,
                key: QuestKey {
                    source: GUIDED_STEP3_METALS.to_owned(),
                    booking: None,
                    actor: Some(ObjId(1)),
                },
                revision: 2,
                actor: ObjId(1),
                npc: ObjId(2),
                passage: None,
                prerequisite_receipt: None,
                definition: make_def(GUIDED_STEP3_METALS, Some("guided")),
                accepted: Stamp {
                    at_ic: 1,
                    at_utc: 1,
                },
                checks: Vec::new(),
                completed: Some(Stamp {
                    at_ic: 100,
                    at_utc: 100,
                }),
                closed: None,
                restart_count: 0,
            }],
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        assert!(!suppressed_for_new_player_focus(&dov, &step3_done));
        assert!(!suppressed_for_new_player_focus(&qureshi, &step3_done));
        assert!(!suppressed_for_new_player_focus(&oduya_dup, &step3_done));
        assert!(!suppressed_for_new_player_focus(&ma_pass, &step3_done));
    }

    #[test]
    fn out_of_order_contact_checkpoint_does_not_toggle_live_ready_until_previous_checked() {
        let mut w = World::new_minimal();
        let room_a = w
            .create(ObjKind::Room, "Co-op Chandlery", GOD, None)
            .unwrap();
        let room_b = w.create(ObjKind::Room, "Exchange Hall", GOD, None).unwrap();
        let giver = w
            .create(ObjKind::Npc, "Ma Petrossian", GOD, Some(room_a))
            .unwrap();
        let dov = w.create(ObjKind::Npc, "Dov", GOD, Some(room_a)).unwrap();
        let rosalind = w
            .create(ObjKind::Npc, "Rosalind", GOD, Some(room_b))
            .unwrap();
        let player = w
            .create(ObjKind::Player, "Nick", GOD, Some(room_b))
            .unwrap();
        w.set_connected(player, true);
        for npc in [giver, dov, rosalind] {
            w.set_attr(
                npc,
                mush_npc::PROFILE_ATTR,
                Attr::json(json!(mush_npc::AgentProfile::default()), GOD),
            )
            .unwrap();
        }

        let def = QuestDef {
            schema: 1,
            key: "tacsim.quests.first_steps/quest.ma_connections".into(),
            title: "People who keep the port moving".into(),
            introduction: "Meet Dov and Rosalind.".into(),
            destination: "ceres".into(),
            prerequisite: Prerequisite::Open,
            choice: None,
            checkpoints: vec![
                Checkpoint {
                    id: "meet_dov".into(),
                    title: "Meet Dov at the Co-op Chandlery".into(),
                    room_pack: "neighborhood.ceres_freeport".into(),
                    room_entry: "room.c06_chandlery".into(),
                    room: room_a,
                    detail: String::new(),
                    instructions: "Visit Dov.".into(),
                    objective: Objective::Contact { npc: dov },
                },
                Checkpoint {
                    id: "meet_rosalind".into(),
                    title: "Meet Rosalind at the Exchange Hall".into(),
                    room_pack: "neighborhood.ceres_freeport".into(),
                    room_entry: "room.c07_exchange".into(),
                    room: room_b,
                    detail: String::new(),
                    instructions: "Visit Rosalind.".into(),
                    objective: Objective::Contact { npc: rosalind },
                },
            ],
            completion: "Well done.".into(),
            turn_in_npc: None,
            turn_in_destination: None,
            category: Some("optional".into()),
            allow_restart: false,
            reward_summary: None,
        };
        let mut row = QuestRecord {
            schema: 1,
            key: QuestKey {
                source: def.key.clone(),
                booking: None,
                actor: Some(player),
            },
            revision: 1,
            actor: player,
            npc: giver,
            passage: None,
            prerequisite_receipt: None,
            definition: def,
            accepted: Stamp {
                at_ic: 10,
                at_utc: 10,
            },
            checks: Vec::new(),
            completed: None,
            closed: None,
            restart_count: 0,
        };

        // Player is standing in room_b (checkpoint 1) BEFORE checkpoint 0 is checked:
        // checkpoint 1 must NOT report live_ready=true out of order.
        let snap_before = QuestSnapshot {
            own_rows: vec![row.clone()],
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        let (payload, _) =
            build_quests_payload_with(&w, player, &snap_before, |_| true, &|_, _, _| true);
        let cps = payload["active"][0]["checkpoints"].as_array().unwrap();
        assert_eq!(cps[0]["live_ready"], false);
        assert_eq!(cps[1]["live_ready"], false);

        // Once checkpoint 0 IS checked, standing in room_b makes checkpoint 1 live_ready=true.
        row.checks.push(CheckEvidence {
            checkpoint: "meet_dov".into(),
            room: room_a,
            detail_hash: detail_hash("Met Dov.").unwrap(),
            detail_text: "Met Dov.".into(),
            at: Stamp {
                at_ic: 12,
                at_utc: 12,
            },
            proof: None,
        });
        let snap_after = QuestSnapshot {
            own_rows: vec![row],
            survey_book: None,
            bookings: Vec::new(),
            commissions: Vec::new(),
            for_hire: BTreeMap::new(),
        };
        let (payload, _) =
            build_quests_payload_with(&w, player, &snap_after, |_| true, &|_, _, _| true);
        let cps = payload["active"][0]["checkpoints"].as_array().unwrap();
        assert_eq!(cps[0]["checked"], true);
        assert_eq!(cps[1]["live_ready"], true);
    }
}
