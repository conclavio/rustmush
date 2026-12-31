//! The structured `"tacsim.quests"` panel feed for Unity, Web, and SSH TUI clients. The marks over
//! people are the feed [`crate::marks`].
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
    HookReadContext, ModError, PanelFeedHandle, QueryHandler, Registrar, WorldEvent,
    WorldEventKind, WorldObserver,
};
use mush_core::{Audience, CanonicalId, Ctx, Flags, ObjId, ObjKind, World};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde_json::{Value, json};
use smol_str::SmolStr;

use super::evidence::{ObjectiveProof, SurveyEvidenceBook, checkpoint_live_ready};
use super::model::{Checkpoint, Objective, QuestDef, QuestIndexKey, QuestKey, QuestRecord};
use super::progress::Progress;
use super::{QuestReads, check_place, checked_anywhere, close_world, commands, evidence, store};
use crate::port::families::PortHandles;
use crate::port::passenger::store::{Booking, BookingKey};
use crate::surface::survey::{SurveyKey, SurveyRecord};

/// Structured panel feed carrying per-player active quests, available offers at
/// the current room, and completed quest history.
pub const QUESTS_FEED: &str = "tacsim.quests";

const MAX_FINGERPRINT_ACTORS: usize = 8_192;
const QUEST_PUSH_WAKE_TAG: &str = "tacsim.quest_push";

#[derive(Clone)]
struct QuestPanelState {
    feed: PanelFeedHandle,
    wake: mush_core::WakeHandle,
    fingerprints: BTreeMap<ObjId, u64>,
    pending_push: BTreeSet<ObjId>,
    push_armed: bool,
    /// Players whose deals or orders changed since the last frame.
    due: BTreeSet<ObjId>,
}

/// **A deal or an order of `player` changed**: their steps that count one are looked at again when the
/// next write lands, and not only at the next port tick.
pub(crate) fn own_business_changed(w: &mut World, player: ObjId) {
    if w.is_connected(player)
        && let Some(state) = w.module_state_mut::<QuestPanelState>()
    {
        state.due.insert(player);
    }
}

/// Register the `"tacsim.quests"` panel feed, query handler, and live push observers (`Moved`, `ActionStateChanged`).
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let feed = reg.panel_feed(QUESTS_FEED)?;
    let wake = reg.on_demand_wake(QUEST_PUSH_WAKE_TAG, Arc::new(flush_pending_pushes))?;
    reg.state(QuestPanelState {
        feed,
        wake,
        fingerprints: BTreeMap::new(),
        pending_push: BTreeSet::new(),
        push_armed: false,
        due: BTreeSet::new(),
    });
    reg.query_handler(QUESTS_FEED, Arc::new(QuestsQuery))?;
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
    /// What the reader's docked ships hold for their own use, when a quest under way asks to buy.
    aboard: Vec<ObjectiveProof>,
    /// What a step says of goods that do not count for it, by the quest and the step.
    not_counted: Vec<(QuestKey, String, String)>,
    /// How far each step of a quest under way is that counts something, by the quest and the step.
    progress: Vec<(QuestKey, String, Progress)>,
}

/// The [`Progress`] of every step of the quests under way.
fn progress_for(
    ctx: &impl QuestReads,
    rows: &[QuestRecord],
    book: Option<&SurveyEvidenceBook>,
    aboard: &[ObjectiveProof],
) -> Vec<(QuestKey, String, Progress)> {
    let mut found = Vec::new();
    for row in rows.iter().filter(|row| row.is_active()) {
        for (idx, step) in row.definition.checkpoints.iter().enumerate() {
            let recorded = idx < row.checks.len();
            if let Some(progress) = Progress::of(ctx, row, step, recorded, book, aboard) {
                found.push((row.key.clone(), step.id.clone(), progress));
            }
        }
    }
    found
}

/// The notes on trades that a quest under way does not count ([`evidence::not_counted`]).
fn not_counted_for(ctx: &impl QuestReads, rows: &[QuestRecord]) -> Vec<(QuestKey, String, String)> {
    let mut notes = Vec::new();
    for row in rows.iter().filter(|row| row.is_active()) {
        for step in row.definition.checkpoints.iter().skip(row.checks.len()) {
            if let Some(note) = evidence::not_counted(ctx, row, step, false) {
                notes.push((row.key.clone(), step.id.clone(), note));
            }
        }
    }
    notes
}

impl QuestSnapshot {
    /// What `step` of `row` tells the player to do, with what does not count for it first.
    fn instructions(&self, row: &QuestRecord, step: &Checkpoint) -> String {
        let of_step =
            |(key, id, _): &&(QuestKey, String, String)| *key == row.key && *id == step.id;
        match self.not_counted.iter().find(of_step) {
            Some((_, _, note)) => format!("{note} {}", step.instructions),
            None => step.instructions.clone(),
        }
    }

    /// How far `step` of `row` is, `None` when it counts nothing or the record cannot be read here.
    fn progress(&self, row: &QuestRecord, step: &Checkpoint) -> Option<Progress> {
        let mut of_step = self.progress.iter();
        of_step
            .find(|(key, id, _)| *key == row.key && *id == step.id)
            .map(|(_, _, progress)| *progress)
    }
}

/// **The other rooms where `step` can be done**: a trade counter of the port where its goods are sold, or
/// a counter of the works where its order is made. The commands work in every public room of a port.
fn also_rooms(w: &World, step: &Checkpoint) -> Vec<String> {
    let (venue, sold) = match &step.objective {
        Objective::MarketSale {
            market, commodity, ..
        } => (market, Some(commodity)),
        Objective::Trade {
            destination,
            commodity,
            ..
        } => (destination, Some(commodity)),
        Objective::WorksOrder { market, .. } => (market, None),
        _ => return Vec::new(),
    };
    let port = mush_market::MarketId::new(venue.as_str())
        .and_then(|venue| crate::port::market::port_of_venue(w, &venue));
    let Some((def, _)) = port else {
        return Vec::new();
    };
    let served = match sold {
        Some(good) => {
            let mut bids = def.vendors.iter().flat_map(|vendor| &vendor.bids);
            bids.any(|bid| bid.good.as_str() == good)
        }
        None => def.works.is_some(),
    };
    let rooms = crate::port::market::port_rooms(w, def).into_iter();
    rooms
        .filter(|room| served && *room != step.room)
        .map(|room| format!("#{}", room.0))
        .collect()
}

fn aboard_for(ctx: &impl QuestReads, actor: ObjId, rows: &[QuestRecord]) -> Vec<ObjectiveProof> {
    let asked = rows.iter().filter(|row| row.is_active()).any(|row| {
        let mut left = row.definition.checkpoints.iter().skip(row.checks.len());
        left.any(|cp| matches!(cp.objective, Objective::MarketPurchase { .. }))
    });
    if asked {
        evidence::stores_aboard(ctx, actor)
    } else {
        Vec::new()
    }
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
    let aboard = aboard_for(ctx, actor, &own_rows);
    QuestSnapshot {
        progress: progress_for(ctx, &own_rows, survey_book.as_ref(), &aboard),
        aboard,
        not_counted: not_counted_for(ctx, &own_rows),
        own_rows,
        survey_book,
        bookings,
        commissions,
    }
}

struct SharedQuestData {
    bookings: Vec<Booking>,
    commissions: Vec<SurveyRecord>,
}

impl SharedQuestData {
    fn from_ctx(ctx: &Ctx<'_>) -> Self {
        let bookings = crate::port::passenger::store::list(ctx)
            .unwrap_or_else(|_| crate::port::passenger::store::list_world(ctx.w));
        let commissions = crate::port::survey::records(ctx).unwrap_or_else(|_| {
            store::commission_rows_world(ctx.w)
                .map(<[SurveyRecord]>::to_vec)
                .unwrap_or_default()
        });
        Self {
            bookings,
            commissions,
        }
    }
}

fn read_snapshot_from_ctx(ctx: &Ctx<'_>, actor: ObjId) -> QuestSnapshot {
    read_snapshot_from_ctx_with_shared(ctx, actor, None)
}

fn read_snapshot_from_ctx_with_shared(
    ctx: &Ctx<'_>,
    actor: ObjId,
    shared: Option<&SharedQuestData>,
) -> QuestSnapshot {
    let w: &World = ctx.w;
    let own_rows: Vec<QuestRecord> = store::list_for(ctx, actor)
        .unwrap_or_else(|_| store::list_world(w))
        .into_iter()
        .filter(|row| row.actor == actor)
        .collect();
    let survey_book =
        store::survey_book(ctx, actor).unwrap_or_else(|_| store::survey_book_world(w, actor));
    let (bookings, commissions) = match shared {
        Some(shared) => (shared.bookings.clone(), shared.commissions.clone()),
        None => {
            let shared = SharedQuestData::from_ctx(ctx);
            (shared.bookings, shared.commissions)
        }
    };
    let aboard = aboard_for(ctx, actor, &own_rows);
    QuestSnapshot {
        progress: progress_for(ctx, &own_rows, survey_book.as_ref(), &aboard),
        aboard,
        not_counted: not_counted_for(ctx, &own_rows),
        own_rows,
        survey_book,
        bookings,
        commissions,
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
        survey_book: store::survey_book_world(w, actor),
        bookings,
        commissions,
        aboard: Vec::new(),
        not_counted: Vec::new(),
        progress: Vec::new(),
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
                        &snap.aboard,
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

/// [`objective_to_do`] of the reader's own quest and what it tells them to do, for the journal.
pub(super) fn next_objective<'a>(
    ctx: &Ctx<'_>,
    row: &'a QuestRecord,
) -> Option<(&'a Checkpoint, String)> {
    let snap = read_snapshot_from_ctx(ctx, row.actor);
    let step = objective_to_do(row, &objectives_met(ctx.w, row, &snap))?;
    Some((step, snap.instructions(row, step)))
}

pub(super) fn category_label(def: &QuestDef) -> &str {
    def.category.as_deref().unwrap_or("optional")
}

/// The guided series before the side quests, the favors of the lode test after them, and then by key.
/// The mark over a person and the clients lead to the first.
pub(super) fn guided_first(a: &QuestDef, b: &QuestDef) -> std::cmp::Ordering {
    let of_the_trial = |def: &QuestDef| {
        def.key
            .split_once('/')
            .is_some_and(|(pack, _)| pack == super::packs::AHUNA_MINERALS_PACK)
    };
    b.is_guided()
        .cmp(&a.is_guided())
        .then_with(|| of_the_trial(a).cmp(&of_the_trial(b)))
        .then_with(|| a.key.cmp(&b.key))
}

/// The guided steps that the side quests of Ceres wait for.
const GUIDED_ENROLL: &str = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
const GUIDED_METALS: &str = "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery";
const GUIDED_ORE_SALE: &str = "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore";
/// The fit-out of the tour, and the mining step that it leads to.
const GUIDED_PREFLIGHT: &str = "tacsim.quests.guided_onboarding/quest.guide_08_preflight";
const GUIDED_MINING: &str = "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining";

/// Returns `true` when an optional Ceres side quest should stay hidden from
/// the `!` marks and the graphical `available` offer list until a pilot has
/// finished the guided step that teaches what it asks for, and when the guided
/// fit-out should: a pilot who holds or has done the mining step is past it.
/// Rosalind's readings, which the tour has too, are only for a pilot who has left it.
/// Direct CLI `+quest/offer` commands remain available for experienced pilots
/// and integration suites.
pub(super) fn suppressed_for_new_player_focus(def: &QuestDef, own: &[QuestRecord]) -> bool {
    if def.key == GUIDED_PREFLIGHT {
        return own
            .iter()
            .any(|r| r.key.source == GUIDED_MINING && r.closed.is_none());
    }
    if def.is_guided() {
        return false;
    }
    let on_the_tour = own
        .iter()
        .any(|r| r.definition.is_guided() && r.closed.is_none());
    let after = match def.key.as_str() {
        // The same enrollment as the first guided step.
        "tacsim.quests.first_steps/quest.oduya_first_hull" => GUIDED_METALS,
        // The tour has the same scan and sounding: this is for a pilot who took it up and left it.
        "tacsim.quests.first_steps/quest.qureshi_first_readings" => {
            return on_the_tour || !own.iter().any(|r| r.definition.is_guided());
        }
        // The guided steps go on until the ore is sold.
        "tacsim.quests.survey_work/quest.qureshi_signed_work" if on_the_tour => GUIDED_ORE_SALE,
        // The passage needs a ship.
        "tacsim.quests.safe_passage/quest.ma_safe_passage" => GUIDED_ENROLL,
        _ => return false,
    };
    !own.iter()
        .any(|r| r.key.source == after && r.completed.is_some() && r.closed.is_none())
}

/// The quests that the people around `reader` offer them now, each with who offers it.
fn offers_here(
    ctx: &impl QuestReads,
    reader: ObjId,
    own: &[QuestRecord],
) -> Vec<(ObjId, commands::Basis)> {
    crate::marks::people_here(ctx, reader)
        .into_iter()
        .flat_map(|npc| {
            commands::offers_listed(ctx, reader, npc, own)
                .into_iter()
                .map(move |basis| (npc, basis))
        })
        .collect()
}

/// What a checkpoint asks for, as data. A person's object number stays out: the feed names people.
fn objective_json(objective: &Objective) -> Value {
    let mut value = serde_json::to_value(objective).unwrap_or(Value::Null);
    if let Some(fields) = value.as_object_mut() {
        fields.remove("npc");
    }
    value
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
    offers: Vec<(ObjId, commands::Basis)>,
) -> (Value, u64) {
    let room = w.get(actor).and_then(|o| o.location);

    let mut active_rows: Vec<&QuestRecord> =
        snap.own_rows.iter().filter(|r| r.is_active()).collect();
    active_rows.sort_by(|a, b| guided_first(&a.definition, &b.definition));

    let mut active_json = Vec::with_capacity(active_rows.len());
    let mut fp_hasher = std::collections::hash_map::DefaultHasher::new();
    room.hash(&mut fp_hasher);

    for row in active_rows {
        let giver_id = row.npc;
        let giver_name = crate::port::coop::name_of(w, giver_id);
        let turn_in_id = row.turn_in_npc();
        let turn_in_name = crate::port::coop::name_of(w, turn_in_id);
        let turn_in_here = close_world(w, turn_in_id, actor);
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
                let anywhere = checked_anywhere(row, cp, &snap.bookings);
                can_check_now = live_ready
                    && (anywhere || room == Some(cp.room))
                    && !mush_sim::deployed::is_custodied(w, actor);
                // The objective to do, or else the place where this one is recorded.
                let next = to_do.unwrap_or(cp);
                next_room_entry.clone_from(&next.room_entry);
                next_room_name = crate::port::coop::name_of(w, next.room);
                if to_do.is_some() {
                    next_step.clone_from(&next.title);
                    next_instructions = snap.instructions(row, next);
                } else {
                    let place = check_place(w, cp, anywhere);
                    next_step = format!("Record this step {place} (+quest/check)");
                    next_instructions = format!(
                        "You have done this step. Record it {place} (+quest/check #{}={}).",
                        giver_id.0, row.definition.key
                    );
                    go_to_taker = anywhere;
                }
            }
            let progress = snap.progress(row, cp);
            progress.hash(&mut fp_hasher);
            checkpoints_json.push(json!({
                "id": cp.id,
                "title": cp.title,
                "instructions": snap.instructions(row, cp),
                "objective": objective_json(&cp.objective),
                "room_entry": cp.room_entry,
                "room_name": cp_room_name,
                "also_rooms": also_rooms(w, cp),
                "progress": progress,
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
        next_instructions.hash(&mut fp_hasher);
        // Every objective: one that is met out of order moves no other field.
        met.hash(&mut fp_hasher);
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
    for (giver_id, offer) in offers {
        let def = &offer.definition;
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
                    "objective": objective_json(&cp.objective),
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
        "room_id": room.map(|room| format!("#{}", room.0)).unwrap_or_default(),
        "room_name": room.map(|room| crate::port::coop::name_of(w, room)).unwrap_or_default(),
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
        let (data, _) = build_quests_payload(w, actor, &snap, Vec::new());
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
        let offers = offers_here(context, actor, &snap.own_rows);
        let (data, _) = build_quests_payload(context.world(), actor, &snap, offers);
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

fn push_actor_inner(
    ctx: &mut Ctx<'_>,
    actor: ObjId,
    force: bool,
    require_active: bool,
    check_offers_when_empty: bool,
    shared: Option<&SharedQuestData>,
) {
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
    let snap = read_snapshot_from_ctx_with_shared(ctx, actor, shared);
    let has_any = !snap.own_rows.is_empty();
    let has_active = snap.own_rows.iter().any(QuestRecord::is_active);
    let had_fp = ctx
        .w
        .module_state::<QuestPanelState>()
        .is_some_and(|s| s.fingerprints.contains_key(&actor));
    if require_active && !has_active && !had_fp {
        return;
    }
    if !force && !has_any && !had_fp && !check_offers_when_empty {
        return;
    }
    let offers = offers_here(ctx, actor, &snap.own_rows);
    if !force && !has_any && !had_fp && offers.is_empty() {
        return;
    }
    let (data, fp) = build_quests_payload(ctx.w, actor, &snap, offers);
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
    let pending: BTreeSet<ObjId> = if let Some(state) = ctx.w.module_state_mut::<QuestPanelState>()
    {
        state
            .fingerprints
            .retain(|id, _| connected_set.contains(id));
        // Self-heal `push_armed` in case a caller aborted after arming the
        // deferred wake, and drain any actors queued for immediate push.
        state.push_armed = false;
        std::mem::take(&mut state.pending_push)
    } else {
        BTreeSet::new()
    };
    if connected.is_empty() {
        return;
    }
    let shared = SharedQuestData::from_ctx(ctx);
    for actor in connected {
        let require_active = !pending.contains(&actor);
        push_actor_inner(ctx, actor, false, require_active, false, Some(&shared));
    }
}

/// Queue an immediate `"tacsim.quests"` panel push for `actor` on the next
/// world-loop turn under `tacsim`'s module identity (so cross-module callers
/// such as economy observers still read full `tacsim` typed state cleanly).
pub(crate) fn request_push(ctx: &mut Ctx<'_>, actor: ObjId) {
    if !ctx.w.is_connected(actor) {
        return;
    }
    let wake = {
        let Some(state) = ctx.w.module_state_mut::<QuestPanelState>() else {
            return;
        };
        if state.pending_push.len() >= MAX_FINGERPRINT_ACTORS {
            return;
        }
        state.pending_push.insert(actor);
        if state.push_armed {
            None
        } else {
            state.push_armed = true;
            Some(state.wake.clone())
        }
    };
    if let Some(wake) = wake {
        ctx.schedule_wake(&wake, 0);
    }
}

fn flush_pending_pushes(ctx: &mut Ctx<'_>, _tag: &str, _scene: Option<mush_core::SceneId>) {
    let actors: Vec<ObjId> = {
        let Some(state) = ctx.w.module_state_mut::<QuestPanelState>() else {
            return;
        };
        state.push_armed = false;
        std::mem::take(&mut state.pending_push)
            .into_iter()
            .collect()
    };
    if actors.is_empty() {
        return;
    }
    let shared = SharedQuestData::from_ctx(ctx);
    for actor in actors {
        push_actor_inner(ctx, actor, false, false, false, Some(&shared));
    }
}

/// Send a frame to those whose deals or orders changed, when it says something new.
fn push_due(ctx: &mut Ctx<'_>) {
    let players: BTreeSet<ObjId> = ctx
        .w
        .module_state_mut::<QuestPanelState>()
        .map_or_else(BTreeSet::new, |state| std::mem::take(&mut state.due));
    if players.is_empty() {
        return;
    }
    let shared = SharedQuestData::from_ctx(ctx);
    for player in players {
        push_actor_inner(ctx, player, false, true, false, Some(&shared));
    }
}

fn push_on_quest_state_changed(ctx: &mut Ctx<'_>, family: &str, keys: &[SmolStr]) {
    if let Some(targets) = target_actors_for_quest_event(family, keys) {
        let connected_targets: Vec<ObjId> = targets
            .into_iter()
            .filter(|actor| ctx.w.is_connected(*actor))
            .collect();
        if connected_targets.is_empty() {
            return;
        }
        let shared = SharedQuestData::from_ctx(ctx);
        for actor in connected_targets {
            push_actor_inner(ctx, actor, false, false, false, Some(&shared));
        }
        return;
    }
    let connected: Vec<ObjId> = ctx.w.connected().collect();
    let connected_set: BTreeSet<ObjId> = connected.iter().copied().collect();
    if let Some(state) = ctx.w.module_state_mut::<QuestPanelState>() {
        state
            .fingerprints
            .retain(|id, _| connected_set.contains(id));
    }
    if connected.is_empty() {
        return;
    }
    let shared = SharedQuestData::from_ctx(ctx);
    for actor in connected {
        push_actor_inner(ctx, actor, false, false, false, Some(&shared));
    }
}

/// Extract the exact affected actor(s) from an `ActionStateChanged` key list
/// for `tacsim.quest*` families. Returns `None` when any key is legacy/global
/// (e.g. `QuestIndexKey::Legacy` = `"0"` or a booking-keyed quest) so the
/// caller falls back to checking connected players.
fn target_actors_for_quest_event(family: &str, keys: &[SmolStr]) -> Option<BTreeSet<ObjId>> {
    if keys.is_empty() {
        return None;
    }
    let mut actors = BTreeSet::new();
    for key in keys {
        let actor = match family {
            "tacsim.quest_survey_evidence" => key.as_str().parse::<u32>().ok().filter(|&n| n != 0),
            "tacsim.quest_index" => key
                .as_str()
                .strip_prefix("actor/")
                .and_then(|rest| rest.parse::<u32>().ok())
                .filter(|&n| n != 0),
            "tacsim.quest" => key
                .as_str()
                .strip_suffix("/open")
                .and_then(|prefix| prefix.rsplit_once("/actor/"))
                .and_then(|(_, rest)| rest.parse::<u32>().ok())
                .filter(|&n| n != 0),
            _ => None,
        }?;
        actors.insert(ObjId(actor));
    }
    Some(actors)
}

struct QuestPushObserver;

impl WorldObserver for QuestPushObserver {
    fn on_event(&self, ctx: &mut Ctx<'_>, ev: &WorldEvent) {
        match ev {
            WorldEvent::Moved { who, to, .. } => {
                crate::panel_offers::moved(ctx.w, *who, *to);
                if ctx.w.is_connected(*who) {
                    push_actor_inner(ctx, *who, false, false, true, None);
                }
            }
            WorldEvent::ActionStateChanged {
                owner,
                family,
                keys,
            } if owner.as_str() == crate::NS
                && matches!(
                    family.as_str(),
                    "tacsim.quest" | "tacsim.quest_index" | "tacsim.quest_survey_evidence"
                ) =>
            {
                push_on_quest_state_changed(ctx, family.as_str(), keys);
            }
            WorldEvent::ActionStateChanged { .. } => push_due(ctx),
            _ => {}
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::quest::evidence::{MineReceipt, TradeReceipt};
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
    fn side_quests_wait_for_the_guided_step_that_teaches_them() {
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
        let done = |source: &str| {
            let at = |at| Stamp {
                at_ic: at,
                at_utc: at,
            };
            QuestRecord {
                schema: 1,
                key: QuestKey {
                    source: source.to_owned(),
                    booking: None,
                    actor: Some(ObjId(1)),
                },
                revision: 2,
                actor: ObjId(1),
                npc: ObjId(2),
                passage: None,
                prerequisite_receipt: None,
                definition: make_def(source, Some("guided")),
                accepted: at(1),
                checks: Vec::new(),
                completed: Some(at(100)),
                closed: None,
                restart_count: 0,
            }
        };
        // How many of the three guided steps, in the order of the tour, a side quest waits for.
        let own = [GUIDED_ENROLL, GUIDED_ORE_SALE, GUIDED_METALS].map(done);
        for (quest, waits_for) in [
            ("tacsim.quests.first_steps/quest.ma_connections", 0),
            ("tacsim.quests.safe_passage/quest.ma_safe_passage", 1),
            ("tacsim.quests.first_steps/quest.oduya_first_hull", 3),
        ] {
            let def = make_def(quest, None);
            for (steps, rows) in (0..=own.len()).map(|n| (n, own.get(..n).unwrap())) {
                assert_eq!(
                    suppressed_for_new_player_focus(&def, rows),
                    steps < waits_for,
                    "{quest} after {steps}"
                );
            }
        }
        // Rosalind's readings are for a pilot who took up the tour and left it, and not for a new one.
        // Her commission is also for one who has sold the ore of the tour.
        let readings = make_def(
            "tacsim.quests.first_steps/quest.qureshi_first_readings",
            None,
        );
        let signed = make_def("tacsim.quests.survey_work/quest.qureshi_signed_work", None);
        let mut left = done(GUIDED_ENROLL);
        left.completed = None;
        left.closed = Some(ClosedQuest {
            kind: ClosureKind::Abandoned,
            at: left.accepted.clone(),
        });
        for (rows, hidden) in [
            (&[][..], [true, false]),
            (std::slice::from_ref(&left), [false, false]),
            (&own[..1], [true, true]),
            (&own[..2], [true, false]),
        ] {
            let found = [&readings, &signed].map(|def| suppressed_for_new_player_focus(def, rows));
            assert_eq!(found, hidden, "{} rows", rows.len());
        }
        let guided = make_def(GUIDED_ENROLL, Some("guided"));
        assert!(!suppressed_for_new_player_focus(&guided, &[]));

        // Nobody who holds or has done the mining step is sent back to the fit-out.
        let preflight = make_def(GUIDED_PREFLIGHT, Some("guided"));
        assert!(!suppressed_for_new_player_focus(&preflight, &own));
        let mut mining = done(GUIDED_MINING);
        assert!(suppressed_for_new_player_focus(
            &preflight,
            std::slice::from_ref(&mining)
        ));
        mining.completed = None;
        assert!(suppressed_for_new_player_focus(
            &preflight,
            std::slice::from_ref(&mining)
        ));
        mining.closed = Some(ClosedQuest {
            kind: ClosureKind::Abandoned,
            at: mining.accepted.clone(),
        });
        assert!(!suppressed_for_new_player_focus(&preflight, &[mining]));
    }

    #[test]
    fn an_objective_is_sent_with_its_own_fields_and_never_a_persons_number() {
        let meet = Objective::PaidPassage {
            npc: ObjId(30),
            origin: "ceres".into(),
            destination: "stickney".into(),
        };
        assert_eq!(
            objective_json(&meet),
            json!({"kind": "paid_passage", "origin": "ceres", "destination": "stickney"})
        );
        for (objective, kind) in [
            (Objective::Contact { npc: ObjId(30) }, "contact"),
            (Objective::Passenger { npc: ObjId(30) }, "passenger"),
            (Objective::ProspectingLicense, "prospecting_license"),
            (Objective::RigAboard, "rig_aboard"),
            (Objective::Observation, "observation"),
        ] {
            assert_eq!(objective_json(&objective), json!({ "kind": kind }));
        }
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
            aboard: Vec::new(),
            not_counted: Vec::new(),
            progress: Vec::new(),
        };
        let (payload, _) = build_quests_payload(&w, player, &snap_before, Vec::new());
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
            aboard: Vec::new(),
            not_counted: Vec::new(),
            progress: Vec::new(),
        };
        let (payload, _) = build_quests_payload(&w, player, &snap_after, Vec::new());
        let cps = payload["active"][0]["checkpoints"].as_array().unwrap();
        assert_eq!(cps[0]["checked"], true);
        assert_eq!(cps[1]["live_ready"], true);
    }

    #[test]
    fn quest_push_wake_delivers_panel_without_port_tick() {
        struct WakeModule;
        impl mush_core::GameModule for WakeModule {
            fn name(&self) -> &'static str {
                crate::NS
            }
            fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
                super::register(reg)
            }
        }

        let mut w = World::new_minimal();
        let room = w
            .create(ObjKind::Room, "Exchange Hall", GOD, None)
            .expect("room");
        let player = w
            .create(ObjKind::Player, "Pilot", GOD, Some(room))
            .expect("player");
        let comp = mush_core::Engine::compose_modules(
            mush_core::Registry::new(),
            vec![Box::new(WakeModule)],
        )
        .expect("compose quest panel");
        let mut engine = mush_core::Engine::from_composition(w, comp);
        engine.set_now(1_000);
        let mut out = mush_core::Outbox::new();
        let mut fx = mush_core::Effects::new();
        engine.step(
            mush_core::Inbound::ConnUp {
                conn: 1,
                actor: player,
                caps_structured: true,
                from_linkdead: false,
            },
            &mut out,
            &mut fx,
        );
        let _ = out.take();

        // Seed a stale fingerprint and queue the on-demand wake as `request_push`
        // does on trade settlement, then fire due timers at the same instant
        // (0 ms advance, no port_tick).
        {
            let state = engine
                .world
                .module_state_mut::<QuestPanelState>()
                .expect("panel state mut");
            state.fingerprints.insert(player, 0);
            state.pending_push.insert(player);
            state.push_armed = true;
        }
        let now_ms = engine.world.now().saturating_mul(1_000);
        engine.sched.insert(
            now_ms,
            mush_core::ScheduledKind::ModuleWake {
                module: crate::NS.into(),
                tag: QUEST_PUSH_WAKE_TAG.into(),
            },
        );
        engine.fire_due(now_ms, &mut out, &mut fx);

        let pushed = out.events().iter().any(|(_, event)| {
            matches!(
                event,
                OutputEvent::Panel { feed, .. } if feed.as_str() == QUESTS_FEED
            )
        });
        assert!(
            pushed,
            "tacsim.quest_push wake must push {QUESTS_FEED} immediately without port_tick"
        );
        let state = engine
            .world
            .module_state::<QuestPanelState>()
            .expect("panel state");
        assert!(!state.push_armed, "push_armed must reset after wake fires");
        assert!(state.pending_push.is_empty());
    }

    #[test]
    fn target_actors_for_quest_event_scopes_modern_keys_and_falls_back_for_legacy() {
        let keys = vec![SmolStr::new("pack/quest.a/actor/42/open")];
        assert_eq!(
            target_actors_for_quest_event("tacsim.quest", &keys),
            Some(BTreeSet::from([ObjId(42)]))
        );
        let legacy_quest = vec![SmolStr::new("pack/quest.leila/7")];
        assert_eq!(
            target_actors_for_quest_event("tacsim.quest", &legacy_quest),
            None
        );
        let idx_actor = vec![SmolStr::new("actor/99")];
        assert_eq!(
            target_actors_for_quest_event("tacsim.quest_index", &idx_actor),
            Some(BTreeSet::from([ObjId(99)]))
        );
        let idx_legacy = vec![SmolStr::new("0")];
        assert_eq!(
            target_actors_for_quest_event("tacsim.quest_index", &idx_legacy),
            None
        );
        let survey = vec![SmolStr::new("17"), SmolStr::new("23")];
        assert_eq!(
            target_actors_for_quest_event("tacsim.quest_survey_evidence", &survey),
            Some(BTreeSet::from([ObjId(17), ObjId(23)]))
        );
        assert_eq!(
            target_actors_for_quest_event("tacsim.quest_survey_evidence", &[]),
            None
        );
    }
}
