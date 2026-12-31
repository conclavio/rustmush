//! Private offers and journal reads; advancement requires the player's command.
use std::collections::BTreeMap;
use std::sync::{Arc, Mutex, PoisonError};

use mush_core::{
    AbilityCall, ArgShape, CmdError, CommandCompatibility, CommandSpec, Ctx, HookReadContext,
    InterfaceAbility, InterfaceAbilityProvider, InterfaceError, InterfaceReply, ModError, ObjId,
    OfferBody, OfferEnd, OfferVerb, PanelOffer, Registrar, World,
};
use serde_json::{Value, json};

use super::{
    QuestReads, available, bookings_for, check_place, checked_anywhere, close, definitions, detail,
    model::{
        self, CheckEvidence, ClosureKind, Objective, Prerequisite, QuestDef, QuestKey, QuestRecord,
        Stamp,
    },
    paid,
    panel::{category_label, guided_first, suppressed_for_new_player_focus},
    store,
};
use crate::port::passenger::store as passengers;
use crate::port_tick::Read;

const UNAVAILABLE: &str = "No optional quest is available for you here right now.";
const NO_ERRAND: &str = "I have no errand for you right now";
pub(super) const OFFER_SECONDS: i64 = 600;
const MAX_SHOWN_OFFER_PAIRS: usize = 256;
const HELP: &str = "+quest [<giver>[=<quest-key>]] -- your private quest journal.\n+quest/offer <giver>[=<quest-key>] -- ask a present acquaintance about available favors.\n+quest/accept <giver>[=<token|quest-key>] -- explicitly accept the offered favor/path shown to you.\n+quest/decline <giver>[=<token|quest-key>] -- permanently decline that offer, without a penalty or reward.\n+quest/check <giver>[=<quest-key>] -- verify the next objective at its named location, and those after it that are met. A step of the guided series that a receipt proves is verified from anywhere.\n+quest/finish <giver>[=<quest-key>] -- return to the giver to compare notes.\n+quest/abandon <giver>[=<quest-key>] -- close an accepted quest from anywhere, without a penalty or reward.\nUse the quest-key shown in your journal when a giver has several active favors. Declined and abandoned quests cannot be restarted; accepting a path keeps that choice even if abandoned. Conversation can explain an offer; only these commands advance your journal. Offers expire after ten minutes.";

/// Last quest offers shown to `(actor, npc)` in RAM (mirrors crew hiring's
/// `ShownOffers`). Allows short `+quest/accept #<npc>` (or `=<quest-key>`)
/// when unambiguous while still validating expiry and exact canonical digest.
#[derive(Clone, Debug)]
struct ShownQuestOffer {
    key: String,
    until: i64,
    hash: String,
}

#[derive(Default)]
struct ShownQuestOffers(BTreeMap<(ObjId, ObjId), Vec<ShownQuestOffer>>);

impl ShownQuestOffers {
    fn record(&mut self, actor: ObjId, npc: ObjId, offers: Vec<ShownQuestOffer>, now: i64) {
        self.0.retain(|_, list| {
            list.retain(|o| o.until >= now);
            !list.is_empty()
        });
        if self.0.len() >= MAX_SHOWN_OFFER_PAIRS
            && !self.0.contains_key(&(actor, npc))
            && let Some(oldest_key) = self
                .0
                .iter()
                .min_by_key(|(_, list)| list.iter().map(|o| o.until).min().unwrap_or(i64::MAX))
                .map(|(k, _)| *k)
        {
            self.0.remove(&oldest_key);
        }
        if !offers.is_empty() {
            self.0.insert((actor, npc), offers);
        }
    }

    fn get(&self, actor: ObjId, npc: ObjId) -> Vec<ShownQuestOffer> {
        self.0.get(&(actor, npc)).cloned().unwrap_or_default()
    }

    /// Whom `actor` has offers of, with the offers.
    fn of(&self, actor: ObjId) -> Vec<(ObjId, Vec<ShownQuestOffer>)> {
        let theirs = (actor, ObjId(0))..=(actor, ObjId(u32::MAX));
        let shown = self.0.range(theirs);
        shown
            .map(|((_, npc), offers)| (*npc, offers.clone()))
            .collect()
    }

    fn remove_key(&mut self, actor: ObjId, npc: ObjId, key: &str) {
        if let Some(list) = self.0.get_mut(&(actor, npc)) {
            list.retain(|o| o.key != key);
            if list.is_empty() {
                self.0.remove(&(actor, npc));
            }
        }
    }
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let shown = Arc::new(Mutex::new(ShownQuestOffers::default()));
    reg.interface_provider(
        "quest",
        Arc::new(QuestInterface {
            shown: Arc::clone(&shown),
        }),
    )?;
    super::panel::register(reg)?;
    let told = Arc::clone(&shown);
    reg.panel_offers(move |hook, reader| standing_offers(hook, reader, &told));
    reg.classify_commands(CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: "+quest".into(),
            shape: ArgShape::EqPair,
            switches: ["offer", "accept", "check", "finish", "decline", "abandon"]
                .map(Into::into)
                .to_vec(),
            help: HELP.into(),
            ..CommandSpec::default()
        },
        Arc::new(move |ctx: &mut Ctx<'_>| command(ctx, &shown)),
    )?;
    reg.classify_commands(CommandCompatibility::LegacyPostImage);
    Ok(())
}

fn rows(ctx: &impl QuestReads, actor: ObjId, read: Read) -> Result<Vec<QuestRecord>, String> {
    let w = ctx.world();
    let mut rows = match read {
        Read::Current => store::list_for(ctx, actor)?,
        Read::Conversation if store::projection_ready_for(w, actor) => store::list_world(w),
        Read::Conversation => {
            return Err("My journal is still loading. Please ask again shortly.".into());
        }
    };
    rows.retain(|row| row.actor == actor);
    Ok(rows)
}

fn with_npc(row: &QuestRecord, npc: ObjId) -> bool {
    row.npc == npc || row.turn_in_npc() == npc
}

fn own_rows(ctx: &Ctx<'_>, npc: ObjId, read: Read) -> Result<Vec<QuestRecord>, String> {
    let mut own = rows(ctx, ctx.actor, read)?;
    own.retain(|row| with_npc(row, npc));
    Ok(own)
}

/// The one quest of `own` that a command about `npc` means.
fn pick<'r>(
    own: &'r [QuestRecord],
    npc: ObjId,
    selector: Option<&str>,
    switch: &str,
) -> Result<&'r QuestRecord, String> {
    let mut candidates: Vec<&QuestRecord> = own.iter().filter(|row| with_npc(row, npc)).collect();
    if let Some(key) = selector {
        candidates.retain(|row| row.definition.key == key);
    } else if candidates.iter().any(|row| row.is_active()) {
        candidates.retain(|row| row.is_active());
    }
    match candidates.as_slice() {
        [row] => Ok(row),
        [] => Err(
            "Accept this favor before recording progress. Use +quest to read your journal.".into(),
        ),
        _ => Err(format!(
            "This giver has several quests in your journal. Choose one explicitly:\n{}",
            candidates
                .iter()
                .map(|r| format!(
                    "{}: +quest/{switch} #{}={}",
                    r.definition.title, npc.0, r.definition.key
                ))
                .collect::<Vec<_>>()
                .join("\n")
        )),
    }
}

fn selected(
    ctx: &Ctx<'_>,
    npc: ObjId,
    selector: Option<&str>,
    switch: &str,
) -> Result<QuestRecord, String> {
    pick(&own_rows(ctx, npc, Read::Current)?, npc, selector, switch).cloned()
}

/// One quest that a person offers now, with what an acceptance binds.
pub(super) struct Basis {
    pub(super) definition: QuestDef,
    pub(super) passage: Option<passengers::Booking>,
    pub(super) prerequisite_receipt: Option<QuestKey>,
}

fn passage_rows(ctx: &impl QuestReads, read: Read) -> Result<Vec<passengers::Booking>, String> {
    let w = ctx.world();
    match read {
        Read::Current => ctx.bookings(),
        Read::Conversation if passengers::projection_ready(w) => Ok(passengers::list_world(w)),
        Read::Conversation => {
            Err("My passage record is still loading. Please ask again shortly.".into())
        }
    }
}

fn basis_for(
    ctx: &impl QuestReads,
    actor: ObjId,
    npc: ObjId,
    def: QuestDef,
    own: &[QuestRecord],
    read: Read,
) -> Result<Basis, String> {
    let w = ctx.world();
    if !crate::port::passenger::at_station(w, npc, &def.destination) || !available(w, &def) {
        return Err(UNAVAILABLE.into());
    }
    if def
        .checkpoints
        .iter()
        .any(|checkpoint| matches!(checkpoint.objective, Objective::PaidPassage { .. }))
    {
        let bookings = passage_rows(ctx, read)?;
        for checkpoint in &def.checkpoints {
            if let Objective::PaidPassage { npc, .. } = &checkpoint.objective
                && !super::evidence::paid_passage_available(
                    w,
                    actor,
                    &checkpoint.objective,
                    bookings.iter().find(|booking| booking.npc == *npc),
                )
            {
                return Err(UNAVAILABLE.into());
            }
        }
    }
    if def
        .checkpoints
        .iter()
        .any(|checkpoint| checkpoint.objective == Objective::SurveyCommission)
    {
        let rows = match read {
            Read::Current => ctx.commissions()?,
            Read::Conversation => store::commission_rows_world(w)
                .ok_or("The survey board is still loading. Please ask again shortly.")?
                .to_vec(),
        };
        if !crate::port::survey::quest_available(w, actor, &rows) {
            return Err(UNAVAILABLE.into());
        }
    }
    let passage = if def.prerequisite == Prerequisite::PaidPassage {
        let bookings = passage_rows(ctx, read)?;
        Some(
            bookings
                .into_iter()
                .find(|b| paid(w, b, actor, npc, &def))
                .ok_or(UNAVAILABLE)?,
        )
    } else {
        None
    };
    if own.iter().any(|r| {
        r.key.source == def.key
            && match &passage {
                Some(booking) => r.key.booking == Some(booking.id),
                None => r.key.actor == Some(actor),
            }
            && !r.is_restartable_abandoned()
    }) {
        return Err("This favor is already in your journal. Use +quest to read it.".into());
    }
    if let Some(choice) = &def.choice
        && own.iter().any(|r| {
            !r.closed
                .as_ref()
                .is_some_and(|closed| closed.kind == ClosureKind::Declined)
                && r.definition
                    .choice
                    .as_ref()
                    .is_some_and(|taken| taken.group == choice.group && taken.path != choice.path)
        })
    {
        return Err(
            "You already chose another path for this follow-up. That choice remains recorded."
                .into(),
        );
    }
    if let Prerequisite::NotCompleted { quest } = &def.prerequisite
        && own
            .iter()
            .any(|row| row.key.source == *quest && row.closed.is_none())
    {
        return Err(UNAVAILABLE.into());
    }
    let follows = def.prerequisite.follows();
    let prerequisite_receipt = if follows.is_empty() {
        None
    } else {
        let done = own.iter().find(|row| {
            follows.contains(&row.key.source) && row.completed.is_some() && row.closed.is_none()
        });
        Some(done.ok_or(UNAVAILABLE)?.key.clone())
    };
    Ok(Basis {
        definition: def,
        passage,
        prerequisite_receipt,
    })
}

/// **What `+quest/offer` shows `actor` of `npc` now**, every quest or the one that `selector` names.
/// `own` is the actor's journal.
fn bases_among(
    ctx: &impl QuestReads,
    actor: ObjId,
    npc: ObjId,
    selector: Option<&str>,
    own: &[QuestRecord],
    read: Read,
) -> Result<Vec<Basis>, String> {
    if !close(ctx, actor, npc) {
        return Err(UNAVAILABLE.into());
    }
    let defs = definitions(ctx.world(), npc);
    if let Some(key) = selector {
        let def = defs
            .into_iter()
            .find(|def| def.key == key)
            .ok_or(UNAVAILABLE)?;
        return basis_for(ctx, actor, npc, def, own, read).map(|basis| vec![basis]);
    }
    let eligible: Vec<_> = defs
        .into_iter()
        .filter_map(|def| basis_for(ctx, actor, npc, def, own, read).ok())
        .collect();
    if eligible.is_empty() {
        Err(UNAVAILABLE.into())
    } else {
        Ok(eligible)
    }
}

fn bases(
    ctx: &Ctx<'_>,
    npc: ObjId,
    selector: Option<&str>,
    read: Read,
) -> Result<Vec<Basis>, String> {
    let own = rows(ctx, ctx.actor, read)?;
    bases_among(ctx, ctx.actor, npc, selector, &own, read)
}

/// The offers of `npc` that the clients list: what `+quest/offer` shows `reader`, without the side
/// quests that wait for the first steps of a new pilot. The guided series comes first.
pub(super) fn offers_listed(
    ctx: &impl QuestReads,
    reader: ObjId,
    npc: ObjId,
    own: &[QuestRecord],
) -> Vec<Basis> {
    let mut offers = bases_among(ctx, reader, npc, None, own, Read::Current).unwrap_or_default();
    offers.retain(|basis| !suppressed_for_new_player_focus(&basis.definition, own));
    offers.sort_by(|a, b| guided_first(&a.definition, &b.definition));
    offers
}

/// `reader`'s own journal.
///
/// # Errors
///
/// It does not read, and `+quest` refuses too.
pub(crate) fn journal_of(ctx: &impl QuestReads, reader: ObjId) -> Result<Vec<QuestRecord>, String> {
    rows(ctx, reader, Read::Current)
}

/// What a person has for one player now, by the check of the command it leads to.
pub(crate) struct QuestMark {
    pub kind: &'static str,
    pub key: String,
    pub title: String,
    pub category: String,
    /// How many quests of this kind they have.
    pub count: usize,
    pub command: String,
}

/// **The quest mark over `npc` for `reader`**, whose journal is `own`: a quest to hand in, else one to
/// take, else a step to record with them. A quest under way with nothing to do here has none.
pub(crate) fn mark_over(
    ctx: &impl QuestReads,
    reader: ObjId,
    npc: ObjId,
    own: &[QuestRecord],
) -> Option<QuestMark> {
    let mark = |kind, def: &QuestDef, count, switch: &str| QuestMark {
        kind,
        key: def.key.clone(),
        title: def.title.clone(),
        category: category_label(def).to_owned(),
        count,
        command: format!("+quest/{switch} #{}={}", npc.0, def.key),
    };
    let mut active: Vec<_> = own
        .iter()
        .filter(|row| row.is_active() && with_npc(row, npc))
        .filter_map(|row| pick(own, npc, Some(&row.definition.key), "check").ok())
        .collect();
    active.sort_by(|a, b| guided_first(&a.definition, &b.definition));
    let (mut hand_in, mut steps) = (Vec::new(), Vec::new());
    for row in active {
        if finish_gate(ctx, reader, npc, row) == Ok(true) {
            hand_in.push((row, "finish"));
        } else if check_gate(ctx, row).is_ok() {
            let list = if only_checks_left(ctx, npc, row) {
                &mut hand_in
            } else {
                &mut steps
            };
            list.push((row, "check"));
        }
    }
    if let Some((row, switch)) = hand_in.first() {
        return Some(mark("turn_in", &row.definition, hand_in.len(), switch));
    }
    let offers = offers_listed(ctx, reader, npc, own);
    if let Some(basis) = offers.first() {
        return Some(mark("available", &basis.definition, offers.len(), "offer"));
    }
    steps
        .first()
        .map(|(row, switch)| mark("in_progress", &row.definition, steps.len(), switch))
}

/// Whether a guided quest can be recorded to its end and handed in to `npc` without a step away.
fn only_checks_left(ctx: &impl QuestReads, npc: ObjId, row: &QuestRecord) -> bool {
    row.definition.is_guided()
        && row.turn_in_npc() == npc
        && row
            .definition
            .checkpoints
            .get(row.checks.len()..)
            .is_some_and(|left| {
                left.iter().all(|checkpoint| {
                    !checkpoint.objective.in_person()
                        && super::evidence::capture(ctx, row, checkpoint).is_ok()
                })
            })
}

pub(crate) fn compute_offer_token(
    w: &World,
    actor: ObjId,
    def: &QuestDef,
    passage: Option<&passengers::Booking>,
    prerequisite_receipt: Option<&QuestKey>,
) -> Result<String, String> {
    let until = w.now().checked_add(OFFER_SECONDS).ok_or(UNAVAILABLE)?;
    let hash = mush_core::CanonicalHash::for_canonical_value(
        "tacsim.quest_offer.v1",
        1,
        &json!([def, passage, prerequisite_receipt, actor, until]),
        32_768,
    )
    .map(|hash| hash.to_hex())
    .map_err(|_| UNAVAILABLE.to_owned())?;
    Ok(format!("{until}.{hash}"))
}

fn digest(basis: &Basis, actor: ObjId, until: i64) -> Result<String, String> {
    mush_core::CanonicalHash::for_canonical_value(
        "tacsim.quest_offer.v1",
        1,
        &json!([
            basis.definition,
            basis.passage,
            basis.prerequisite_receipt,
            actor,
            until
        ]),
        32_768,
    )
    .map(|hash| hash.to_hex())
    .map_err(|_| UNAVAILABLE.into())
}

fn offer_one(
    ctx: &Ctx<'_>,
    npc: ObjId,
    basis: &Basis,
) -> Result<(String, ShownQuestOffer), String> {
    let def = &basis.definition;
    let until = ctx.w.now().checked_add(OFFER_SECONDS).ok_or(UNAVAILABLE)?;
    let hash = digest(basis, ctx.actor, until)?;
    let steps = def
        .checkpoints
        .iter()
        .map(|c| format!("{}: {}", c.title, c.instructions))
        .collect::<Vec<_>>()
        .join("\n");
    let choice = def.choice.as_ref().map(|choice| format!("\nPath: {}. Accepting records this choice and rules out the alternative path, even if you later abandon it. Declining this offer leaves the alternative available.", choice.path)).unwrap_or_default();
    let reward_line = def.reward_summary.as_deref().map_or_else(
        || "Return to me afterward to compare notes. Completion bonus: +10 trust and +5 disposition with me, once per quest; no credit payment.".to_owned(),
        |summary| format!("Reward: {summary}."),
    );
    let shown = ShownQuestOffer {
        key: def.key.clone(),
        until,
        hash: hash.clone(),
    };
    let text = format!(
        "{}\n{}\n{}{}\n{reward_line} All activities are available without accepting this optional quest.\nTo accept explicitly:\n+quest/accept #{}={until}.{hash}\nTo decline this quest permanently, without a penalty or reward:\n+quest/decline #{}={until}.{hash}",
        def.title, def.introduction, steps, choice, npc.0, npc.0
    );
    Ok((text, shown))
}

/// What `npc` answers when they have no quest to offer the one who asks: the quests that are under way
/// between them, else what else they have for them, by the check that makes their mark.
///
/// # Errors
///
/// They have nothing else, or are not here, or do have another quest.
fn no_quest(ctx: &Ctx<'_>, npc: ObjId, read: Read) -> Result<String, String> {
    if !close(ctx, ctx.actor, npc) || bases(ctx, npc, None, read).is_ok() {
        return Err(UNAVAILABLE.into());
    }
    let mut open = own_rows(ctx, npc, read)?;
    open.retain(QuestRecord::is_active);
    if !open.is_empty() {
        let entries: Vec<_> = open.iter().map(|row| journal(ctx, row)).collect();
        return Ok(entries.join("\n\n"));
    }
    crate::marks::said_of_service(ctx, ctx.actor, npc, read)
        .map(|service| format!("{NO_ERRAND}, but {service}"))
        .ok_or_else(|| format!("{NO_ERRAND}."))
}

fn offer(
    ctx: &mut Ctx<'_>,
    npc: ObjId,
    selector: Option<&str>,
    read: Read,
    shown: &Mutex<ShownQuestOffers>,
) -> Result<String, String> {
    let eligible = match bases(ctx, npc, selector, read) {
        Err(why) if why == UNAVAILABLE => return no_quest(ctx, npc, read),
        found => found?,
    };
    let mut texts = Vec::with_capacity(eligible.len());
    let mut recorded = Vec::with_capacity(eligible.len());
    for basis in &eligible {
        let (text, entry) = offer_one(ctx, npc, basis)?;
        texts.push(text);
        recorded.push(entry);
    }
    shown.lock().unwrap_or_else(PoisonError::into_inner).record(
        ctx.actor,
        npc,
        recorded,
        ctx.w.now(),
    );
    mush_core::panel_offers::look(ctx.w, ctx.actor);
    Ok(texts.join("\n\n"))
}

/// **The quests that `reader` was shown and that `+quest/accept` still takes** (`panel.offers`). It names
/// only those that `tacsim.quests` lists, because the title, the reward and both commands are there.
fn standing_offers(
    hook: &HookReadContext<'_>,
    reader: ObjId,
    shown: &Mutex<ShownQuestOffers>,
) -> Vec<PanelOffer> {
    let told = shown
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .of(reader);
    if told.is_empty() {
        return Vec::new();
    }
    let Ok(own) = rows(hook, reader, Read::Current) else {
        return Vec::new();
    };
    let mut standing = Vec::new();
    for (npc, offers) in told {
        let listed = offers_listed(hook, reader, npc, &own);
        standing.extend(
            offers
                .into_iter()
                .filter(|offer| {
                    listed.iter().any(|basis| {
                        digest(basis, reader, offer.until).is_ok_and(|hash| hash == offer.hash)
                    })
                })
                .map(|offer| PanelOffer {
                    verb: OfferVerb::AcceptQuest,
                    key: format!("{npc}.{}.{}", offer.key, offer.until),
                    command: format!("+quest/accept {npc}={}.{}", offer.until, offer.hash),
                    ends: Some(OfferEnd::Utc(offer.until)),
                    body: OfferBody::Row {
                        feed: super::panel::QUESTS_FEED,
                        section: None,
                        params: json!({}),
                        list: "available",
                        row: json!({ "key": offer.key, "giver_id": npc.to_string() }),
                    },
                }),
        );
    }
    standing
}

fn journal(ctx: &Ctx<'_>, row: &QuestRecord) -> String {
    let giver = crate::port::coop::name_of(ctx.w, row.npc);
    let turn_in_id = row.turn_in_npc();
    let turn_in_name = crate::port::coop::name_of(ctx.w, turn_in_id);
    let path = row
        .definition
        .choice
        .as_ref()
        .map(|choice| format!("\nChosen path: {}.", choice.path))
        .unwrap_or_default();
    if let Some(closed) = &row.closed {
        let state = match closed.kind {
            ClosureKind::Declined => "declined",
            ClosureKind::Abandoned => "abandoned",
        };
        let path = if closed.kind == ClosureKind::Abandoned {
            path
        } else {
            String::new()
        };
        let restart_note = if row.is_restartable_abandoned() {
            format!("You can accept this guided quest again from {giver}.")
        } else {
            "This quest cannot be restarted.".to_owned()
        };
        return format!(
            "{} — {state}; closed without a quest reward or penalty. {restart_note}{path}\nQuest key: {}",
            row.definition.title, row.definition.key
        );
    }
    let notes = row
        .checks
        .iter()
        .map(|c| {
            format!(
                "\nRecorded observation ({}): {}",
                c.checkpoint, c.detail_text
            )
        })
        .collect::<String>();
    if row.completed.is_some() {
        return format!(
            "{} — completed with {turn_in_name}.\n{turn_in_name}'s account: {}{path}{notes}\nQuest key: {}",
            row.definition.title, row.definition.completion, row.definition.key
        );
    }
    let progress = match row.definition.checkpoints.get(row.checks.len()) {
        Some(first) => {
            let record = super::panel::next_objective(ctx, row).map_or_else(
                || "Record this step".to_owned(),
                |(to_do, instructions)| {
                    format!("{}. {instructions}\nRecord what you have done", to_do.title)
                },
            );
            format!(
                "{} — {giver}\nNext: {record} {}: +quest/check #{}={}",
                row.definition.title,
                check_place(
                    ctx.w,
                    first,
                    checked_anywhere(row, first, &bookings_for(ctx, first))
                ),
                row.npc.0,
                row.definition.key
            )
        }
        None => format!(
            "{} — objectives recorded. Speak with {turn_in_name} and use +quest/finish #{}={} to complete.",
            row.definition.title, turn_in_id.0, row.definition.key
        ),
    };
    let abandon_note = if row.definition.allow_restart {
        format!(
            "To abandon this guided quest (you can accept it again later): +quest/abandon #{}={}",
            row.npc.0, row.definition.key
        )
    } else {
        format!(
            "To close this quest permanently without a reward or penalty: +quest/abandon #{}={}",
            row.npc.0, row.definition.key
        )
    };
    format!(
        "{progress}{path}{notes}\n{abandon_note}\nQuest key: {}",
        row.definition.key
    )
}

fn status(ctx: &Ctx<'_>, npc: ObjId, selector: Option<&str>, read: Read) -> Result<String, String> {
    let mut own = own_rows(ctx, npc, read)?;
    let has_open = own.iter().any(QuestRecord::is_active);
    own.retain(|row| selector.is_none_or(|key| row.definition.key == key));
    let mut parts: Vec<_> = own.iter().map(|row| journal(ctx, row)).collect();
    let offers = bases(ctx, npc, selector, read).unwrap_or_default();
    if offers.is_empty() && (parts.is_empty() || !has_open) {
        match no_quest(ctx, npc, read) {
            Ok(said) => parts.push(said),
            Err(why) if parts.is_empty() => return Err(why),
            Err(_) => {}
        }
    }
    for basis in offers {
        parts.push(format!(
            "Optional favor available: {}. Use +quest/offer #{}={} or ask me about it.",
            basis.definition.title, npc.0, basis.definition.key
        ));
    }
    Ok(parts.join("\n\n"))
}

fn accept(
    ctx: &mut Ctx<'_>,
    npc: ObjId,
    token: Option<&str>,
    decline: bool,
    shown: &Mutex<ShownQuestOffers>,
) -> Result<String, String> {
    let trimmed = token.map(str::trim).filter(|t| !t.is_empty());
    let (until, hash) = match trimmed.and_then(|t| {
        let (u, h) = t.split_once('.')?;
        let until = u.parse::<i64>().ok()?;
        Some((until, h.to_owned()))
    }) {
        Some(pair) => pair,
        None => {
            let entries = shown
                .lock()
                .unwrap_or_else(PoisonError::into_inner)
                .get(ctx.actor, npc);
            let picked = match trimmed {
                None => match entries.as_slice() {
                    [only] => only.clone(),
                    [] => {
                        return Err(format!(
                            "Ask for a quest offer first (+quest/offer #{}), or use the exact token from +quest/offer.",
                            npc.0
                        ));
                    }
                    _ => {
                        return Err(
                            "Several favors were offered — specify the quest key or exact token from +quest/offer."
                                .into(),
                        );
                    }
                },
                Some(selector) => entries
                    .into_iter()
                    .find(|entry| entry.key == selector)
                    .ok_or("Use the exact token from +quest/offer.")?,
            };
            (picked.until, picked.hash)
        }
    };
    let stale = "This offer expired or its terms changed. Ask for a fresh +quest/offer.";
    if until < ctx.w.now() || until > ctx.w.now().saturating_add(OFFER_SECONDS) {
        return Err(stale.into());
    }
    let basis = bases(ctx, npc, None, Read::Current)?
        .into_iter()
        .find(|basis| digest(basis, ctx.actor, until).is_ok_and(|candidate| candidate == hash));
    let Some(Basis {
        definition: def,
        passage,
        prerequisite_receipt,
    }) = basis
    else {
        return Err(stale.into());
    };
    let accepted_key = def.key.clone();
    let row = QuestRecord {
        schema: 1,
        key: QuestKey {
            source: def.key.clone(),
            booking: passage.as_ref().map(|passage| passage.id),
            actor: if passage.is_none() {
                Some(ctx.actor)
            } else {
                None
            },
        },
        revision: 1,
        actor: ctx.actor,
        npc,
        passage,
        prerequisite_receipt,
        definition: def,
        accepted: Stamp::now(ctx.w),
        checks: Vec::new(),
        completed: None,
        closed: None,
        restart_count: 0,
    };
    let title = row.definition.title.clone();
    if decline {
        store::stage_decline(ctx, row)?;
        shown
            .lock()
            .unwrap_or_else(PoisonError::into_inner)
            .remove_key(ctx.actor, npc, &accepted_key);
        return Ok(format!(
            "Decline of {title} submitted. This quest will be closed without a reward or penalty. Use +quest to read the committed journal."
        ));
    }
    store::stage_accept(ctx, row)?;
    shown
        .lock()
        .unwrap_or_else(PoisonError::into_inner)
        .remove_key(ctx.actor, npc, &accepted_key);
    Ok(format!(
        "Acceptance of {title} submitted. Use +quest to read the committed journal and next objective."
    ))
}

/// **What `+quest/check` records of `row` now.**
///
/// # Errors
///
/// The line that the command answers.
fn check_gate(ctx: &impl QuestReads, row: &QuestRecord) -> Result<CheckEvidence, String> {
    let w = ctx.world();
    if !row.is_active() {
        return Err(
            "This favor is already complete or closed. Use +quest to read your journal.".into(),
        );
    }
    let checkpoint = row.definition.checkpoints.get(row.checks.len()).ok_or(
        "Your objectives are already recorded. Speak with the quest contact and use +quest/finish.",
    )?;
    if mush_sim::deployed::is_custodied(w, row.actor) {
        return Err("You are deployed. Record this step when you are back.".into());
    }
    let at_checkpoint = w.get(row.actor).and_then(|p| p.location) == Some(checkpoint.room)
        && ctx.perceives(row.actor, checkpoint.room);
    if !at_checkpoint && !checked_anywhere(row, checkpoint, &bookings_for(ctx, checkpoint)) {
        return Err(format!(
            "\"{}\" is recorded {}. {}",
            checkpoint.title,
            check_place(w, checkpoint, false),
            checkpoint.instructions
        ));
    }
    if checkpoint.objective != Objective::Observation {
        return super::evidence::capture(ctx, row, checkpoint);
    }
    let text = detail(w, checkpoint)
        .ok_or("The reference detail is unavailable; no observation was recorded.")?;
    Ok(CheckEvidence {
        checkpoint: checkpoint.id.clone(),
        room: checkpoint.room,
        detail_hash: model::detail_hash(&text)?,
        detail_text: text,
        at: Stamp::now(w),
        proof: None,
    })
}

fn check(ctx: &mut Ctx<'_>, npc: ObjId, selector: Option<&str>) -> Result<String, String> {
    let row = selected(ctx, npc, selector, "check")?;
    let mut checked = row.clone();
    checked.checks.push(check_gate(ctx, &row)?);
    // Those after it that are met as well.
    while let Ok(evidence) = check_gate(ctx, &checked) {
        checked.checks.push(evidence);
    }
    let recorded = checked.checks.split_off(row.checks.len());
    let open = row.definition.checkpoints.iter().skip(row.checks.len());
    let mut said: Vec<String> = Vec::new();
    for (checkpoint, evidence) in open.zip(&recorded) {
        let text = &evidence.detail_text;
        said.push(match checkpoint.objective {
            Objective::Observation => format!("You check the {}: {text}", checkpoint.detail),
            _ => format!("Verified: {text}"),
        });
    }
    let what = match (recorded.as_slice(), said.len()) {
        ([only], _) if only.proof.is_none() => "Observation".to_owned(),
        (_, 1) => "Objective".to_owned(),
        (_, n) => format!("{n} objectives"),
    };
    said.push(format!("{what} submitted; use +quest for the next step."));
    store::stage_check(ctx, &row, recorded)?;
    Ok(said.join("\n"))
}

/// **Whether `+quest/finish` hands `row` in to `npc` now**: `false` when it was done before.
///
/// # Errors
///
/// The line that the command answers.
fn finish_gate(
    ctx: &impl QuestReads,
    actor: ObjId,
    npc: ObjId,
    row: &QuestRecord,
) -> Result<bool, String> {
    let w = ctx.world();
    let turn_in = row.turn_in_npc();
    if npc != turn_in || !close(ctx, actor, turn_in) {
        let turn_in_name = crate::port::coop::name_of(w, turn_in);
        return Err(format!(
            "Speak with {turn_in_name} in person to turn in this quest."
        ));
    }
    if row.completed.is_some() {
        return Ok(false);
    }
    if row.closed.is_some() {
        return Err("This favor is closed and cannot be finished.".into());
    }
    if row.checks.len() != row.definition.checkpoints.len() {
        return Err(
            "There are still objectives to complete. Use +quest for the next objective.".into(),
        );
    }
    if !super::evidence::completion_ready(w, row) {
        return Err("The original payments are unavailable or were reversed. Ask again after the receipts finish loading.".into());
    }
    Ok(true)
}

fn finish(ctx: &mut Ctx<'_>, npc: ObjId, selector: Option<&str>) -> Result<String, String> {
    let row = selected(ctx, npc, selector, "finish")?;
    if !finish_gate(ctx, ctx.actor, npc, &row)? {
        return Ok("You already completed this favor together.".into());
    }
    store::stage_finish(ctx, &row)?;
    Ok(format!(
        "You compare notes. Completion of {} submitted; your shared experience will be recorded once.\n{}",
        row.definition.title, row.definition.completion
    ))
}

fn abandon(ctx: &mut Ctx<'_>, npc: ObjId, selector: Option<&str>) -> Result<String, String> {
    let row = selected(ctx, npc, selector, "abandon")?;
    if !row.is_active() {
        return Err("This favor is already complete or closed.".into());
    }
    store::stage_abandon(ctx, &row)?;
    if row.definition.allow_restart {
        Ok(format!(
            "Abandonment of {} submitted. You can accept this guided quest again later without penalty. Use +quest to read the committed journal.",
            row.definition.title
        ))
    } else {
        Ok(format!(
            "Abandonment of {} submitted. This quest cannot be restarted and no quest reward or penalty will be given. Any chosen path remains recorded. Use +quest to read the committed journal.",
            row.definition.title
        ))
    }
}

fn resolve(ctx: &Ctx<'_>, name: &str) -> Result<ObjId, String> {
    if name.is_empty() {
        return Err(HELP.into());
    }
    if let Ok(npc) = mush_core::match_object(ctx.w, ctx.actor, name)
        && !definitions(ctx.w, npc).is_empty()
        && close(ctx, ctx.actor, npc)
    {
        return Ok(npc);
    }
    let name = name.to_lowercase();
    let mut candidates: Vec<_> = store::list(ctx)?
        .into_iter()
        .filter(|r| r.actor == ctx.actor)
        .flat_map(|r| {
            let turn_in = r.turn_in_npc();
            [r.npc, turn_in]
        })
        .filter(|&target| {
            name == format!("#{}", target.0)
                || ctx
                    .w
                    .get(target)
                    .is_some_and(|o| o.name.to_lowercase().starts_with(&name))
        })
        .collect();
    candidates.sort();
    candidates.dedup();
    match candidates.as_slice() {
        [npc] => Ok(*npc),
        _ => Err(UNAVAILABLE.into()),
    }
}

fn command(ctx: &mut Ctx<'_>, shown: &Mutex<ShownQuestOffers>) -> Result<(), CmdError> {
    let _ = passengers::refresh(ctx); // Paid prerequisites perform their own fallible read.
    store::refresh(ctx).map_err(CmdError::msg)?;
    let lhs = ctx.args.lhs().trim().to_owned();
    let rhs = ctx.args.rhs().map(str::to_owned);
    let switches: Vec<_> = ["offer", "accept", "check", "finish", "decline", "abandon"]
        .into_iter()
        .filter(|s| ctx.switches.has(s))
        .collect();
    if switches.len() > 1 {
        return Err(CmdError::msg(HELP));
    }
    if lhs.is_empty() && switches.is_empty() && rhs.is_none() {
        let own: Vec<_> = store::list(ctx)
            .map_err(CmdError::msg)?
            .into_iter()
            .filter(|r| r.actor == ctx.actor)
            .collect();
        if own.is_empty() {
            ctx.out.info(
                ctx.actor,
                "Your quest journal is empty. Talk to acquaintances to discover favors.",
            );
        }
        for row in own {
            ctx.out.info(ctx.actor, journal(ctx, &row));
        }
        return Ok(());
    }
    let npc = resolve(ctx, &lhs).map_err(CmdError::msg)?;
    let text = match (switches.first().copied(), rhs.as_deref().map(str::trim)) {
        (None, selector) => status(ctx, npc, selector, Read::Current),
        (Some("offer"), selector) => offer(ctx, npc, selector, Read::Current, shown),
        (Some("accept"), token) => accept(ctx, npc, token, false, shown),
        (Some("decline"), token) => accept(ctx, npc, token, true, shown),
        (Some("check"), selector) => check(ctx, npc, selector),
        (Some("finish"), selector) => finish(ctx, npc, selector),
        (Some("abandon"), selector) => abandon(ctx, npc, selector),
        _ => Err(HELP.into()),
    }
    .map_err(CmdError::msg)?;
    // Only an offer prints these as whole lines, each with the token it was made with.
    let offered: Vec<&str> = text
        .lines()
        .filter(|l| l.starts_with("+quest/accept #") || l.starts_with("+quest/decline #"))
        .collect();
    ctx.out.offer_to_actor(ctx.actor, "system", &text, &offered);
    Ok(())
}

struct QuestInterface {
    shown: Arc<Mutex<ShownQuestOffers>>,
}

/// InterfaceReply truncates oversized strings. Keep complete commands and
/// consent terms instead: large journals/catalogs link to the full command
/// view, and the model can request one exact quest for a smaller response.
fn conversation_reply(
    ctx: &Ctx<'_>,
    npc: ObjId,
    selector: Option<&str>,
    offering: bool,
    full: String,
) -> Result<String, String> {
    if full.len() <= mush_core::MAX_INTERFACE_REPLY_BYTES {
        return Ok(full);
    }
    let mut parts = Vec::new();
    let offers = bases(ctx, npc, selector, Read::Conversation).unwrap_or_default();
    // Somebody with no quest to offer answers with the ones that are under way.
    if !offering || offers.is_empty() {
        for row in own_rows(ctx, npc, Read::Conversation)?
            .into_iter()
            .filter(|row| selector.is_none_or(|key| row.definition.key == key))
        {
            let state = match &row.closed {
                Some(closed) if closed.kind == ClosureKind::Declined => "declined",
                Some(_) => "abandoned",
                None if row.completed.is_some() => "completed",
                None => "active",
            };
            let outcome = if row.completed.is_some() {
                format!(" Giver's account: {}", row.definition.completion)
            } else {
                String::new()
            };
            let path = row
                .definition
                .choice
                .as_ref()
                .filter(|_| {
                    !row.closed
                        .as_ref()
                        .is_some_and(|closed| closed.kind == ClosureKind::Declined)
                })
                .map(|choice| format!(" Chosen path: {}.", choice.path))
                .unwrap_or_default();
            parts.push(format!(
                "{}: {state}.{path}{outcome}\nRead: +quest #{}={}",
                row.definition.title, npc.0, row.definition.key
            ));
        }
    }
    for basis in offers {
        let def = basis.definition;
        let path = def
            .choice
            .as_ref()
            .map(|choice| format!(" (path: {})", choice.path))
            .unwrap_or_default();
        parts.push(format!("Available: {}{path}\nRead the full offer: +quest/offer #{}={}\nOr call quest.offer with quest=\"{}\".", def.title, npc.0, def.key, def.key));
    }
    Ok(compact_reply(npc, parts))
}

fn compact_reply(npc: ObjId, parts: Vec<String>) -> String {
    let mut text = "Private quest summary. Accepting a path fixes that choice even if abandoned. Declining leaves alternatives available. Declined or abandoned quests cannot restart and give no quest reward or penalty. Ordinary services remain independent.\n".to_owned();
    let footer = format!(
        "\nFull details: +quest #{}. Read a full offer before accepting or declining it; use its exact token. For one quest, call quest.status or quest.offer with its exact quest key.",
        npc.0
    );
    for part in parts {
        if text.len() + part.len() + 1 + footer.len() > mush_core::MAX_INTERFACE_REPLY_BYTES {
            break;
        }
        text.push_str(&part);
        text.push('\n');
    }
    text.push_str(&footer);
    text
}

impl InterfaceAbilityProvider for QuestInterface {
    fn abilities(&self) -> Vec<InterfaceAbility> {
        [ ("quest.status", "Read only the current asker's verified quest situation. Do not reveal another person's journal or invent progress."),
          ("quest.offer", "Read eligible authored favors for the current asker. Supply an exact quest key to select one. Returns explicit acceptance instructions or a command to read full terms when the catalog is large. Never chooses, accepts, declines, abandons, checks, finishes or grants rewards.") ]
            .into_iter().map(|(name, description)| InterfaceAbility { name: name.into(), command: "+quest".into(), description: description.into(),
                params_schema: json!({"type":"object","properties":{"quest":{"type":"string","description":"Optional exact quest key returned by this service."}},"additionalProperties":false}) }).collect()
    }

    fn invoke(
        &self,
        ctx: &mut Ctx<'_>,
        call: AbilityCall,
        name: &str,
        input: &Value,
    ) -> Result<InterfaceReply, InterfaceError> {
        if !matches!(name, "quest.status" | "quest.offer") {
            return Err(InterfaceError::Unknown(name.into()));
        }
        if ctx.actor != call.asker || !close(ctx, ctx.actor, call.npc) {
            return Err(InterfaceError::Refused(UNAVAILABLE.into()));
        }
        if !input.as_object().is_some_and(|o| {
            o.iter().all(|(key, value)| {
                key == "quest"
                    && value
                        .as_str()
                        .is_some_and(|key| !key.is_empty() && key.len() <= 160)
            })
        }) {
            return Err(InterfaceError::Invalid(
                "Use an empty object or an exact quest string; the service supplies the current asker.".into(),
            ));
        }
        let selector = input.get("quest").and_then(Value::as_str);
        let text = if name == "quest.offer" {
            offer(ctx, call.npc, selector, Read::Conversation, &self.shown)
        } else {
            status(ctx, call.npc, selector, Read::Conversation)
        }
        .map_err(InterfaceError::Refused)?;
        let text = conversation_reply(ctx, call.npc, selector, name == "quest.offer", text)
            .map_err(InterfaceError::Refused)?;
        Ok(InterfaceReply::text(text))
    }

    fn serves_through(&self, w: &World, npc: ObjId) -> bool {
        !definitions(w, npc).is_empty()
            || w.iter().any(|giver| {
                definitions(w, giver.id)
                    .iter()
                    .any(|quest| quest.turn_in_npc == Some(npc))
            })
    }

    fn npc_context(&self, w: &World, npc: ObjId) -> Option<String> {
        if definitions(w, npc).is_empty() {
            return None;
        }
        Some("You may offer optional authored quests and follow-ups. Use quest.status or quest.offer for the current asker's verified availability, saved path, instructions, closure and bonus. Let conversation lead into it and respect refusal. Completed work and chosen paths are reliable service facts even when your conversational recall is imperfect. The ordinary services work without any quest or prescribed order; explain those commands when useful. Replies are private. Never infer acceptance, choices, work, payment or completion from dialogue. Only returned +quest commands advance or close the journal. Acceptance fixes a path; declining leaves alternatives open; abandonment closes the quest without rewards or penalties and keeps the chosen path. Never promise a restart, another quest or another reward.".into())
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn large_conversation_summaries_preserve_whole_commands_and_closure_terms() {
        let parts: Vec<_> = (0..model::MAX_QUESTS)
            .map(|n| format!("{}\nRead: +quest #42=example/quest.{n}", "é".repeat(128)))
            .collect();
        let reply = compact_reply(ObjId(42), parts);
        assert!(reply.len() <= mush_core::MAX_INTERFACE_REPLY_BYTES);
        assert!(reply.contains("Declined or abandoned quests cannot restart"));
        assert!(reply.contains("Read: +quest #42=example/quest.0\n"));
        assert!(reply.contains("Full details: +quest #42."));
        assert_eq!(InterfaceReply::text(reply.clone()).text, reply);
    }
}
