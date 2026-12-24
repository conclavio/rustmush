//! **A player's own mind sealed aboard a ship** (doc 44 unit MW.13; Q-44-26; doc 23 D-23-11,
//! D-23-12; doc 17 "Private filing and the owner's licence").
//!
//! `+ship/mind filed:<licence> [org=<organisation>] go`, typed at the helm of a hull docked at a
//! port, seals a filed mind its holder may fly on her. The mind has her helm and sensors, and
//! no fire channel (the ruling: "the fire channels wait for the mounts' redesign"). Its class
//! comes from the hull's core, as on the ground. It flies her only while her crew has no link
//! (`crate::space::backup`): a crew at its stations flies her itself.
//!
//! # The seal is the Roll's claim
//!
//! Nothing is sealed here. The verb files a claim cursor on the hull's epoch record
//! ([`ShipEpochRecord::claim`]); the port tick's epoch arm then opens the Roll's claim by the
//! path a rig's launch uses (doc 23 §17.3: the IC host, a `StartPermit` over the hull as it
//! stands at her berth, submitted as the operator), and the claim's own capture is the one seal
//! (D-23-14: `minds::ic_sortie`'s `Execution::capture`, through `seal_with_policy`). So the
//! seal, its class, its principal and its claim are the claim book's, which the Roll and the
//! four owners persist; a restart reads back the same seal with nothing in a bubble's record
//! to rebuild it from. This is D-23-12's "cut that cores a ship": D-23-11 holds unchanged, with
//! the port's berth as the hangar.
//!
//! # Its life
//!
//! | The cursor | Means | Moves when |
//! |---|---|---|
//! | `Opening` | the holder asked; the claim opens, then stands | the hull's epoch closes at a port (`Closing`, in the bundle that closes the epoch); `+ship/mind off` at her berth; the seal no longer fits her (`fits`) |
//! | `Closing` | the claim's Close is owed | the book holds the claim closed |
//! | `Refused` | the Registry did not admit the claim | the next `+ship/mind` |
//!
//! A ship's cursor is never `Open`: the book says whether the claim is open
//! (`claim_of`), and one fact is not kept in two places. The claim closes once, because one
//! record's one cursor names one open token and the book closes a token once.
//!
//! # A seal is checked again where it is used
//!
//! `sealed` is the only reader the space seat has, and it answers a seal only while the
//! hull still carries the core the seal was taken over and the character who sealed it still
//! has authority over the hull (`mush_roll::commerce::ic_claims::hull_authority`, the rule the
//! claim's Open asked). So no route by which a hull's core or title changes has to remember
//! the seal: a refit, a strip, a sale, a sweep, a repossession or a staff transfer each leave a
//! seal that `sealed` no longer answers, and the arm closes its claim on its next fire
//! (`void`).

use std::collections::{BTreeMap, BTreeSet, VecDeque};
use std::sync::Arc;

use mush_core::{
    ActionError, ActionErrorCode, ActionInvocation, ActionTxn, AuthoritativeActionOutput, CmdError,
    CommitToken, Ctx, IdempotencyKeyText, ObjId, PerceivedRef, PrepareCtx, World,
};
use serde::{Deserialize, Serialize};
use serde_json::json;
use smol_str::SmolStr;

use crate::arena::mind::MindSeal;
use crate::minds::ic_sortie::{
    ClaimRead, IcHostTicket, SurfaceClose, active_under_licence, claim_closed, claim_execution,
    claim_of, claim_seal, opens_by_dispatcher_since,
};
use crate::port::coop::{helm_of, name_of, say};
use crate::port::epoch::{EPOCH_KEY_PREFIX, EpochKey, EpochProvider, ShipEpochRecord};
use crate::port::ship::berth_of;
use crate::port_tick::{Fire, NoticeLevel, PortTickState, Reads, Step, SwapRefused, port_error};
use crate::surface::dispatch::{Dispatched, MindWord};
use crate::surface::excursion::{ClaimCloseKind, ClaimCursor};

/// The switch.
pub const MIND_SWITCH: &str = "mind";
/// The grammar.
pub const MIND_USAGE: &str = "Usage: +ship/mind | +ship/mind filed:<license> [org=<organization>] [go] | +ship/mind off [go]";
/// No mind aboard: `{name}`.
pub const MIND_NONE: &str =
    "No mind is sealed aboard the {name}. If you lose your link, the house default takes her home.";
/// A claim on its way: `{name}`, `{licence}`.
pub const MIND_ADMITTING: &str =
    "The Registry is admitting license {licence}'s claim on the {name}.";
/// A mind aboard: `{mind}`, `{name}`, `{licence}`, `{class}`.
pub const MIND_ABOARD: &str = "{mind} is sealed aboard the {name} under license {licence}, at Class {class}.\nIt has her helm and sensors while her crew has no link, until she next docks at a port.";
/// A mind aboard that no longer fits her: `{mind}`, `{name}`.
pub const MIND_UNFIT: &str =
    "{mind} was sealed aboard the {name}.\nIt no longer fits her; its claim is being closed.";
/// A claim closing: `{name}`.
pub const MIND_CLOSING: &str = "The claim on the mind last sealed aboard the {name} is closing.";
/// The last claim was refused: `{name}`.
pub const MIND_WAS_REFUSED: &str =
    "The Registry did not admit the last mind you asked to seal aboard the {name}.";
/// Not at a berth: `{name}`.
pub const MIND_BERTH: &str =
    "A mind is sealed aboard the {name} at her berth in a port, before she undocks.";
/// No core: `{name}`.
pub const MIND_NO_CORE: &str =
    "The {name} carries no core; her drive ROM flies a filed plan and decides nothing.";
/// Already sealed: `{name}`.
pub const MIND_ALREADY: &str =
    "A mind is already sealed aboard the {name}; +ship/mind off unseals it at her berth.";
/// The last passage's close has not landed: `{name}`.
pub const MIND_PASSAGE: &str =
    "The {name}'s last passage is still being written up; try again in a moment.";
/// A draft: no ship's core seals one yet.
pub const MIND_DRAFT: &str =
    "A ship's core seals a filed mind; an unfiled draft cannot be sealed aboard a ship.";
/// A lapsed or revoked licence: `{licence}`, `{state}`.
pub const MIND_LAPSED: &str = "License {licence} is {state}; nothing is sealed aboard.";
/// The preview: `{licence}`, `{name}`.
pub const MIND_PREVIEW: &str = "Seal license {licence} aboard the {name}: its mind takes her helm and sensors while her crew has no link,\nand holds a seat of the license until she next docks at a port. Add go to seal it.";
/// Nothing to unseal: `{name}`.
pub const MIND_NOT_SEALED: &str = "The {name} has no mind sealed aboard to unseal.";
/// Another's seal: `{name}`.
pub const MIND_NOT_YOURS: &str =
    "The mind aboard the {name} was sealed by someone else; they unseal it.";
/// The claim has not opened yet: `{name}`.
pub const MIND_NOT_YET: &str =
    "The Registry has not admitted the {name}'s mind claim yet; try again in a moment.";
/// The unseal's preview: `{name}`.
pub const MIND_OFF_PREVIEW: &str = "Unseal the mind aboard the {name}: its claim closes and the license's seat is free.\nAdd go to unseal it.";
/// The tick's word once the claim is open: `{mind}`, `{name}`, `{class}`.
pub const MIND_SEALED: &str =
    "The Registry admits the claim: {mind} is sealed aboard the {name} at Class {class}.";
/// The tick's word once the claim is refused: `{name}`.
pub const MIND_REFUSED: &str =
    "The Registry would not admit her mind's claim: nothing is sealed aboard the {name}.";
/// The tick's word once the claim is closed: `{name}`.
pub const MIND_UNSEALED: &str = "The mind aboard the {name} is unsealed and its claim is closed.";
/// The tick's word when a seal no longer fits: `{name}`, `{why}`.
pub const MIND_VOIDED: &str =
    "The mind aboard the {name} no longer fits her ({why}); its claim is being closed.";
/// A refit, a strip, a fitting or a scrapping asked of a hull with a mind sealed aboard:
/// `{name}`. The unit's owner holds a hull under a claim as she is (`mush_tactics`'
/// `ic_custody`), so the yard says why before it tries.
pub const MIND_HOLDS_HER: &str =
    "The {name} is held as she is while a mind is sealed aboard: +ship/mind off, at her berth.";
/// The verb is not wired on this roster.
pub const MIND_UNWIRED: &str = "Minds cannot be sealed aboard a ship here.";

/// Submissions an Open is given before the arm gives the claim up (the Roll refused it on
/// each: a seat already held, a holding gone, a hull changed).
pub const MAX_OPEN_TRIES: u8 = 5;

/// Per-principal ship-mind seal limit per rolling window (P2-TSC-6): keeps legitimate fitting
/// and test cycles unobstructed while preventing zero-cost claim-book cycling.
const MAX_SEALS_PER_PRINCIPAL_WINDOW: usize = 8;
/// Real-time window (seconds) enforced in-memory on [`MindArm`].
const SEAL_REAL_WINDOW_SECS: i64 = 3_600;
/// IC-time window (seconds) enforced durably against [`crate::minds::ic_sortie::IcSorties`].
const SEAL_IC_WINDOW_SECS: i64 = 86_400;
/// Maximum tracked principals in [`MindArm::seal_history`] before pruning stale entries.
const MAX_SEAL_HISTORY_PRINCIPALS: usize = 4_096;
/// Private refusal sentence (kept non-public so the `mush-bot` sentence census stays exact).
fn rate_limit_msg() -> &'static str {
    "You have sealed too many ship minds recently; try again later."
}

/// **The four acts on a hull's mind claim**, each an `op` of the ship's epoch action.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) enum MindOp {
    /// `+ship/mind filed:<n> go`: file the cursor.
    Seal,
    /// `+ship/mind off go`: close the claim at her berth.
    Unseal,
    /// The arm's: close a claim whose seal no longer fits the hull.
    Void,
    /// The arm's: give up a claim the Roll would not open.
    Refuse,
}

impl MindOp {
    /// Every op.
    pub(crate) const ALL: [MindOp; 4] =
        [MindOp::Seal, MindOp::Unseal, MindOp::Void, MindOp::Refuse];

    /// The word.
    pub(crate) fn word(self) -> &'static str {
        match self {
            MindOp::Seal => "mind",
            MindOp::Unseal => "unmind",
            MindOp::Void => "void",
            MindOp::Refuse => "refuse",
        }
    }

    /// The op a word names.
    pub(crate) fn parse(word: &str) -> Option<MindOp> {
        match word {
            "mind" => Some(MindOp::Seal),
            "unmind" => Some(MindOp::Unseal),
            "void" => Some(MindOp::Void),
            "refuse" => Some(MindOp::Refuse),
            _ => None,
        }
    }
}

/// **What an actor may do to one hull's mind claim now**, as the epoch action's offer fixes
/// it. The prepare reads every fact again from the world.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub(crate) struct MindOffer {
    /// The op words offered.
    pub(crate) ops: Vec<SmolStr>,
}

/// **Why a seal no longer fits its hull.**
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum Unfit {
    /// The hull has no unit, or its unit carries no core.
    NoCore,
    /// The hull's core is not of the class, or not under the governor, the seal was taken over.
    Core,
    /// The character who sealed it no longer has authority over the hull.
    Holder,
    /// The claim is one the hull's cursor does not name: an Open that landed after its cursor
    /// was given up.
    LeftOpen,
}

impl Unfit {
    /// The clause [`MIND_VOIDED`] is filled with.
    pub(crate) fn clause(self) -> &'static str {
        match self {
            Unfit::NoCore => "she carries no core",
            Unfit::Core => "her core has changed",
            Unfit::Holder => "she is no longer yours to fly it on",
            Unfit::LeftOpen => "an earlier claim on her was left open",
        }
    }
}

/// **Whether `seal`, taken for `dispatcher`, still fits `hull`** (the module note): the hull
/// carries a core of the class and governor the seal was taken over, and the dispatcher still
/// has authority over her by the Roll's rule.
///
/// # Errors
///
/// The first way it does not.
pub(crate) fn fits(
    w: &World,
    hull: ObjId,
    seal: &MindSeal,
    dispatcher: ObjId,
) -> Result<(), Unfit> {
    let unit = mush_tactics::module::unit_of(w, hull).ok_or(Unfit::NoCore)?;
    let core = crate::arena::core::read_core(unit).ok_or(Unfit::NoCore)?;
    if crate::match_::seal::core_impounded(w, unit) {
        return Err(Unfit::NoCore);
    }
    if seal.core.is_none() || core.class != seal.core_class || core.governed != seal.governed {
        return Err(Unfit::Core);
    }
    use mush_roll::commerce::ic_claims::{HullRefusal, hull_authority};
    match hull_authority(w, hull, dispatcher) {
        // An economy that cannot be read is not a change of holder.
        Ok(_) | Err(HullRefusal::Unavailable) => Ok(()),
        Err(HullRefusal::Untitled | HullRefusal::Anothers { .. }) => Err(Unfit::Holder),
    }
}

/// Whether `actor` has hit the per-principal ship-mind seal quota in either the volatile
/// real-time window (`MindArm::seal_history`) or the durable IC-time claim book.
fn seal_rate_limited(w: &World, actor: ObjId) -> bool {
    let real_recent = w
        .module_state::<PortTickState>()
        .map_or(0, |state| state.mind_arm.recent_seals(actor, w.now()));
    if real_recent >= MAX_SEALS_PER_PRINCIPAL_WINDOW {
        return true;
    }
    let now_ic = w.world_ic_now();
    let ic_recent = opens_by_dispatcher_since(
        w,
        actor,
        now_ic.clock,
        now_ic.at.saturating_sub(SEAL_IC_WINDOW_SECS),
    );
    ic_recent >= MAX_SEALS_PER_PRINCIPAL_WINDOW
}

/// **A mind sealed aboard a hull, as the space seat reads it**, borrowed from the claim book.
#[derive(Clone, Copy, Debug)]
pub(crate) struct Sealed<'w> {
    /// The claim's open token.
    pub(crate) open: CommitToken,
    /// Who sealed it: the claim's dispatcher, and the seal's principal.
    pub(crate) dispatcher: ObjId,
    /// The claim's own seal.
    pub(crate) seal: &'w MindSeal,
    /// The source the claim retains.
    pub(crate) source: &'w str,
}

/// **The mind sealed aboard `hull`, if one still stands** (the module note): the claim book's
/// active claim on the hull, its seal and its retained source, and only while the seal still
/// fits her ([`fits`]). The one reader the space seat has.
#[must_use]
pub(crate) fn sealed(w: &World, hull: ObjId) -> Option<Sealed<'_>> {
    let (open, dispatcher, seal, source) = claim_execution(w, hull)?;
    fits(w, hull, seal, dispatcher).ok()?;
    Some(Sealed {
        open,
        dispatcher,
        seal,
        source,
    })
}

/// **What is sealed aboard a hull, as a reader sees it** (a story; staff): the claim, who
/// sealed it, the mind and its licence, the class it thinks at and the core it was taken
/// over, its channels and how many rows its rule program binds.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Aboard {
    /// The claim's open token.
    pub claim: CommitToken,
    /// Who sealed it: the claim's dispatcher.
    pub dispatcher: ObjId,
    /// The seal's principal, when it is a character.
    pub principal: Option<ObjId>,
    /// The mind's name.
    pub mind: SmolStr,
    /// Its licence, as its seal's origin labels it.
    pub licence: SmolStr,
    /// The class it thinks at.
    pub class: crate::arena::core::CoreClass,
    /// The class of the core it was sealed over.
    pub core_class: crate::arena::core::CoreClass,
    /// Whether that core is governed.
    pub governed: bool,
    /// The channels the seal carries.
    pub channels: Vec<crate::arena::state::Channel>,
    /// The rows its opening profile's rule program binds.
    pub rules: usize,
    /// The SHA-256 of its source.
    pub source_sha256: [u8; 32],
    /// The seal's own digest.
    pub seal_digest: [u8; 32],
}

/// **What is sealed aboard `hull`** ([`Aboard`]), if a mind still stands there (`sealed`).
#[must_use]
pub fn aboard(w: &World, hull: ObjId) -> Option<Aboard> {
    let sealed = sealed(w, hull)?;
    let seal = sealed.seal;
    Some(Aboard {
        claim: sealed.open,
        dispatcher: sealed.dispatcher,
        principal: match &seal.principal {
            Some(crate::deliberation::order::CharacterRef::Character { id }) => Some(*id),
            _ => None,
        },
        mind: seal.mind.clone(),
        licence: seal.requested.origin.licence_label().into(),
        class: seal.class,
        core_class: seal.core_class,
        governed: seal.governed,
        channels: seal.channels.clone(),
        rules: seal
            .cards
            .programs
            .first()
            .map_or(0, |program| program.rows.len()),
        source_sha256: seal.source_sha256,
        seal_digest: seal.digest(),
    })
}

/// **The mind sealed aboard `hull`, made ready to think on `w`'s host**, if one stands
/// (`sealed`): the space seat's first source (`crate::space::backup`).
#[must_use]
pub(crate) fn thinker(w: &World, hull: ObjId) -> Option<Arc<crate::space::thinks::SealedMind>> {
    #[cfg(test)]
    if let Some(mind) = test_support::aboard(hull) {
        return Some(mind);
    }
    let sealed = sealed(w, hull)?;
    let host = crate::space::thinks::host_of(w)?;
    let classes = w
        .module_state::<crate::store::TacsimStore>()
        .map_or(crate::arena::core::ClassTable::STOCK, |store| {
            store.cfg.minds.classes
        });
    host.sealed_mind(hull, sealed.seal, sealed.source, &classes)
}

/// **Whether a mind claim holds `hull` as she is** (doc 44 unit MW.13): the claim book holds
/// an active claim on her, or her cursor has asked for one that is on its way. While it does
/// the unit's owner refuses her every change of fit (a refit, a component's fitting or
/// stripping, a core's, a scrapping), so the routes a player reaches say so first
/// ([`MIND_HOLDS_HER`]).
#[must_use]
pub(crate) fn holds(ctx: &impl Reads, hull: ObjId) -> bool {
    // A claim anchored at a berth is a ship's; a rig's, anchored in a bay, is not this
    // module's and keeps the refusals it had.
    if mush_sim::ic_exclusion::held_at_berth(ctx.world(), hull).is_some() {
        return true;
    }
    matches!(
        crate::port::epoch::record_at(ctx, hull),
        Ok(Some(record)) if matches!(record.claim.as_deref(), Some(ClaimCursor::Opening { .. }))
    )
}

/// **Whether a ship's cursor still stands in the way of a new seal**: a claim asked or open
/// (`Opening`), or a Close the book does not hold yet (`Closing`). A `Closing` cursor whose
/// claim the book holds closed is where a ship's cursor rests, as is `Refused`: the next
/// `+ship/mind` replaces either.
fn cursor_live(w: &World, cursor: Option<&ClaimCursor>) -> bool {
    match cursor {
        Some(ClaimCursor::Opening { .. } | ClaimCursor::Open { .. }) => true,
        Some(ClaimCursor::Closing { open, .. }) => claim_closed(w, *open).is_none(),
        Some(ClaimCursor::Closed { .. } | ClaimCursor::Refused { .. }) | None => false,
    }
}

/// Every ship hull the world holds: the programme ports' rows, the yards' and the owned-hull
/// register's ships.
fn ship_hulls(w: &World) -> BTreeSet<ObjId> {
    let mut hulls: BTreeSet<ObjId> = crate::port::coop::programme_ports(w)
        .into_iter()
        .flat_map(|port| port.map.hulls.iter().map(|row| ObjId(row.hull)))
        .collect();
    hulls.extend(
        crate::port::yard::yards(w)
            .into_iter()
            .flat_map(|yard| yard.row.hulls.iter().map(|row| ObjId(row.hull))),
    );
    hulls.extend(crate::port::owned::ships(w));
    hulls
}

/// The hangar port's host room `hull` is docked at, if she is.
fn berth_host(w: &World, hull: ObjId) -> Option<ObjId> {
    berth_of(w, hull)
        .hangar()
        .and_then(|(map, _)| map.host)
        .map(ObjId)
}

// ---- the offer and the prepare -----------------------------------------------------------------

/// **The hulls whose mind claim `actor` may act on now**, for the epoch action's offer: the
/// hull at whose helm they stand (seal, unseal), and every hull whose cursor names them
/// (unseal, and the arm's `void` and `refuse`).
pub(crate) fn offers(
    engine: &mush_core::Engine,
    provider: &EpochProvider,
    actor: ObjId,
) -> BTreeMap<String, MindOffer> {
    let w: &World = &engine.world;
    let mut offers: BTreeMap<String, MindOffer> = BTreeMap::new();
    let helm = helm_of(w, actor).map(|helm| helm.hull);
    for hull in ship_hulls(w) {
        let record = engine
            .action_state()
            .get(&provider.records, &EpochKey(hull))
            .ok()
            .flatten();
        let cursor = record.and_then(|record| record.claim.as_deref());
        let mut ops: Vec<SmolStr> = Vec::new();
        let mine = matches!(
            cursor,
            Some(ClaimCursor::Opening { operator, .. }) if *operator == actor
        );
        if helm == Some(hull) && !cursor_live(w, cursor) {
            ops.push(MindOp::Seal.word().into());
        }
        if mine {
            ops.extend([
                SmolStr::new_static(MindOp::Unseal.word()),
                SmolStr::new_static(MindOp::Void.word()),
                SmolStr::new_static(MindOp::Refuse.word()),
            ]);
        } else if matches!(
            claim_of(w, hull),
            ClaimRead::Active { dispatcher, .. } if dispatcher == actor
        ) {
            // A claim of theirs the cursor does not name (the module note, "orphans").
            ops.push(MindOp::Void.word().into());
        }
        if !ops.is_empty() {
            offers.insert(hull.0.to_string(), MindOffer { ops });
        }
    }
    offers
}

fn refuse(line: impl Into<String>) -> ActionError {
    ActionError::new(ActionErrorCode::ProviderRejected, false, line.into()).unwrap_or_else(|_| {
        port_error(
            ActionErrorCode::ProviderRejected,
            "the mind cannot be sealed aboard",
        )
    })
}

fn conflict(message: &'static str) -> ActionError {
    port_error(ActionErrorCode::Conflict, message)
}

/// The `mind` and `org` parameters of a seal.
fn mind_param(
    parameters: &serde_json::Map<String, serde_json::Value>,
) -> Result<(MindWord, Option<mush_org::OrgId>), ActionError> {
    let invalid = |message: &'static str| port_error(ActionErrorCode::InvalidRequest, message);
    let org = match parameters.get("org") {
        None => None,
        Some(value) => Some(mush_org::OrgId(
            value
                .as_u64()
                .ok_or_else(|| invalid("an organization is its number"))?,
        )),
    };
    parameters
        .get("mind")
        .and_then(serde_json::Value::as_str)
        .filter(|word| word.len() <= crate::surface::dispatch::MAX_MIND_WORD_BYTES)
        .and_then(MindWord::parse)
        .map(|word| (word, org))
        .ok_or_else(|| invalid("a mind is filed:<n> or a draft's name"))
}

/// **The mind ops' preparation** (the module note), called by the epoch action's prepare for
/// an op that is not an end of the epoch. Every fact is read from the world in hand: off the
/// composed path nothing is sealed or closed.
///
/// # Errors
///
/// The verb's refusals, as the sentence the operator reads; a conflict when the world has
/// moved under an op the arm submitted.
#[allow(clippy::too_many_lines)] // one ordered refusal list for each of four small ops
pub(crate) fn prepare(
    provider: &EpochProvider,
    invocation: &ActionInvocation,
    txn: &mut ActionTxn<'_>,
    context: &mut PrepareCtx<'_>,
    hull: ObjId,
    op: MindOp,
) -> Result<AuthoritativeActionOutput, ActionError> {
    let actor = invocation.actor();
    let parameters = invocation.parameters().as_object().ok_or_else(|| {
        port_error(
            ActionErrorCode::InvalidRequest,
            "a ship's mind names a hull and an act",
        )
    })?;
    let offered: MindOffer = parameters
        .get("minds")
        .and_then(|minds| minds.get(hull.0.to_string()))
        .cloned()
        .and_then(|value| serde_json::from_value(value).ok())
        .ok_or_else(|| {
            port_error(
                ActionErrorCode::Unauthorized,
                "that ship's mind is not yours to seal",
            )
        })?;
    if !offered.ops.iter().any(|word| word == op.word()) {
        return Err(port_error(
            ActionErrorCode::Unauthorized,
            "that ship's mind is not yours to seal",
        ));
    }
    let integrity = |message: &'static str| port_error(ActionErrorCode::Integrity, message);
    let key = EpochKey(hull);
    let prior = txn
        .get(&provider.records, &key)
        .map_err(|_| integrity("a ship's epoch records are unavailable"))?
        .cloned();
    let existed = prior.is_some();
    let mut record = prior.unwrap_or_else(|| ShipEpochRecord::fresh(hull));
    record
        .check()
        .map_err(|_| integrity("a ship's epoch record cannot move until it is repaired"))?;
    let unavailable = || refuse(crate::surface::dispatch::MIND_UNAVAILABLE);
    match op {
        MindOp::Seal => {
            let now = {
                let world = context.world().map_err(|_| unavailable())?;
                let name = name_of(world, hull);
                if helm_of(world, actor).map(|helm| helm.hull) != Some(hull) {
                    return Err(port_error(
                        ActionErrorCode::Unauthorized,
                        "that ship's mind is not yours to seal",
                    ));
                }
                if cursor_live(world, record.claim.as_deref())
                    || claim_of(world, hull) != ClaimRead::None
                {
                    return Err(refuse(MIND_ALREADY.replace("{name}", &name)));
                }
                if berth_host(world, hull).is_none() {
                    return Err(refuse(MIND_BERTH.replace("{name}", &name)));
                }
                if record.open.is_some() {
                    return Err(refuse(MIND_PASSAGE.replace("{name}", &name)));
                }
                let Some(unit) = mush_tactics::module::unit_of(world, hull) else {
                    return Err(refuse(MIND_NO_CORE.replace("{name}", &name)));
                };
                if crate::arena::core::read_core(unit).is_none()
                    || crate::match_::seal::core_impounded(world, unit)
                {
                    return Err(refuse(MIND_NO_CORE.replace("{name}", &name)));
                }
                if seal_rate_limited(world, actor) {
                    return Err(refuse(rate_limit_msg()));
                }
                world.world_ic_now().at
            };
            let (word, org) = mind_param(parameters)?;
            let dispatched = crate::surface::dispatch::dispatch(
                context,
                txn,
                (actor, hull, now),
                Some((&word, org)),
            )?;
            let (licence, seats) = match dispatched {
                Some(Dispatched::Claim { licence, seats, .. }) => (licence, seats),
                Some(Dispatched::Sealed(sealed)) if sealed.fell_to_doctrine() => {
                    let state = sealed
                        .facts
                        .licence_state
                        .map_or("lapsed", |state| state.as_str());
                    return Err(refuse(
                        MIND_LAPSED
                            .replace("{licence}", &sealed.facts.licence)
                            .replace("{state}", state),
                    ));
                }
                // A draft on an ungoverned core is sealed by the dispatch itself and opens no
                // claim; nothing here would carry such a seal, so a ship takes none.
                Some(Dispatched::Sealed(sealed)) if sealed.licence.is_none() => {
                    return Err(refuse(MIND_DRAFT));
                }
                Some(Dispatched::Sealed(_)) | None => return Err(unavailable()),
            };
            if let Some(seats) = seats {
                let held = context
                    .world()
                    .map_or(0, |world| active_under_licence(world, licence));
                if held >= usize::from(seats) {
                    return Err(refuse(
                        crate::surface::dispatch::MIND_SEATS_HELD
                            .replace("{licence}", &licence.to_string())
                            .replace("{held}", &held.to_string())
                            .replace("{seats}", &seats.to_string()),
                    ));
                }
            }
            record.claim = Some(Box::new(ClaimCursor::Opening {
                operator: actor,
                licence,
                org: org.map(|org| org.0),
                launch_ic: now,
                tries: 0,
            }));
        }
        MindOp::Void => {
            // The arm's: close a claim on this hull that should stand no longer. It is the
            // cursor's own claim whose seal no longer fits, or a claim the cursor does not
            // name at all (an Open that landed after its cursor was given up).
            let world = context.world().map_err(|_| unavailable())?;
            let ClaimRead::Active { open, dispatcher } = claim_of(world, hull) else {
                return Err(conflict("that ship's mind claim has not opened"));
            };
            if dispatcher != actor {
                return Err(port_error(
                    ActionErrorCode::Unauthorized,
                    "that ship's mind is not yours to unseal",
                ));
            }
            match record.claim.as_deref() {
                Some(ClaimCursor::Closing { open: closing, .. }) if *closing == open => {
                    return Err(conflict("that ship's mind claim is closing"));
                }
                Some(ClaimCursor::Opening { operator, .. })
                    if *operator == actor && standing(world, hull, &record, open).is_ok() =>
                {
                    return Err(conflict("that ship's mind still stands"));
                }
                _ => {}
            }
            let base = berth_host(world, hull)
                .or_else(|| record.open.as_ref().map(|open| open.base))
                .ok_or_else(|| conflict("that ship's mind claim has no base to close to"))?;
            record.claim = Some(Box::new(ClaimCursor::Closing {
                open,
                kind: ClaimCloseKind::PoweredDownInBase { base },
                operator: dispatcher,
            }));
        }
        MindOp::Unseal | MindOp::Refuse => {
            let Some(ClaimCursor::Opening { operator, .. }) = record.claim.as_deref() else {
                return Err(conflict("that ship has no mind claim standing"));
            };
            let operator = *operator;
            if operator != actor {
                return Err(port_error(
                    ActionErrorCode::Unauthorized,
                    "that ship's mind is not yours to unseal",
                ));
            }
            let world = context.world().map_err(|_| unavailable())?;
            let name = name_of(world, hull);
            let read = claim_of(world, hull);
            let berth = berth_host(world, hull);
            let now = world.world_ic_now().at;
            record.claim = Some(Box::new(match (op, read) {
                // An Open still on its way may land after this: the arm then closes the
                // claim the cursor no longer names (`owes`).
                (MindOp::Refuse, ClaimRead::None) => ClaimCursor::Refused {
                    reason: "the Registry did not admit the claim".into(),
                    at_ic: now,
                },
                (MindOp::Refuse, ClaimRead::Active { .. }) => {
                    return Err(conflict("that ship's mind claim has opened"));
                }
                (_, ClaimRead::None) => {
                    return Err(refuse(MIND_NOT_YET.replace("{name}", &name)));
                }
                (_, ClaimRead::Active { open, dispatcher }) => {
                    if dispatcher != operator {
                        return Err(conflict("that ship's mind claim is another's"));
                    }
                    let Some(base) = berth.filter(|_| record.open.is_none()) else {
                        return Err(refuse(MIND_BERTH.replace("{name}", &name)));
                    };
                    ClaimCursor::Closing {
                        open,
                        kind: ClaimCloseKind::PoweredDownInBase { base },
                        operator,
                    }
                }
            }));
        }
    }
    record
        .check()
        .map_err(|_| integrity("a ship's epoch record is out of bounds"))?;
    let staged = if existed {
        txn.replace(&provider.records, &key, record)
    } else {
        txn.insert(&provider.records, &key, record)
    };
    staged.map_err(|_| integrity("a ship's epoch record did not stage"))?;
    provider.output(invocation, (hull, op.word(), false))
}

/// **Why a standing claim's seal should stand no longer**, or `Ok`: the seal does not fit the
/// hull ([`fits`]), or the hull's epoch closed after the mind was sealed and the close did not
/// move the cursor (a close prepared with no world in hand).
fn standing(
    w: &World,
    hull: ObjId,
    record: &ShipEpochRecord,
    open: CommitToken,
) -> Result<(), &'static str> {
    let Some(ClaimCursor::Opening {
        operator,
        launch_ic,
        ..
    }) = record.claim.as_deref()
    else {
        return Ok(());
    };
    let Some(seal) = claim_seal(w, open) else {
        return Ok(());
    };
    if seal.sortie != crate::arena::mind::SortieId::ic(hull, *launch_ic) {
        return Err(Unfit::LeftOpen.clause());
    }
    fits(w, hull, &seal, *operator).map_err(Unfit::clause)?;
    let docked_since = record.open.is_none()
        && record.last.as_ref().is_some_and(|last| {
            last.op == crate::port::epoch::EpochOp::Close && last.at_ic > *launch_ic
        });
    if docked_since {
        return Err("her passage has ended");
    }
    Ok(())
}

/// **The epoch's close moves the cursor** (the module note), in the bundle that closes the
/// epoch: a claim that stands closes by the epoch's own kind; one the Roll had not yet
/// admitted is given up. With no world in hand nothing moves, and the arm closes the claim on
/// its next fire ([`standing`]).
pub(crate) fn close_with_epoch(
    world: Option<&World>,
    hull: ObjId,
    record: &mut ShipEpochRecord,
    kind: ClaimCloseKind,
    at_ic: i64,
) {
    let Some(ClaimCursor::Opening { operator, .. }) = record.claim.as_deref() else {
        return;
    };
    let operator = *operator;
    let Some(world) = world else {
        return;
    };
    record.claim = Some(Box::new(match claim_of(world, hull) {
        ClaimRead::Active { open, dispatcher } if dispatcher == operator => ClaimCursor::Closing {
            open,
            kind,
            operator,
        },
        ClaimRead::Active { .. } | ClaimRead::None => ClaimCursor::Refused {
            reason: "her passage ended before the Registry admitted the claim".into(),
            at_ic,
        },
    }));
}

// ---- the arm -----------------------------------------------------------------------------------

/// One transition the arm is trying this boot: what, and how often.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
struct MindTry {
    /// The cursor's own mark: an Opening's `launch_ic`, a Closing's open token's low word.
    mark: i64,
    submissions: u8,
    last_fire: u64,
}

/// **The arm's slot** (RAM; a reboot owes every transition again from the record): each
/// hull's ticket in flight, with the claim it is for, and its tries.
#[derive(Clone, Default)]
pub(crate) struct MindArm {
    /// An Open in flight, with the instant (`launch_ic`) its seal was asked.
    opens: BTreeMap<ObjId, (i64, Arc<IcHostTicket>)>,
    /// A Close in flight, with the open token it closes.
    closes: BTreeMap<ObjId, (CommitToken, Arc<IcHostTicket>)>,
    /// Submissions made this boot.
    tries: BTreeMap<ObjId, MindTry>,
    /// Recent real-UTC seal open timestamps per principal (P2-TSC-6 rate limiting).
    seal_history: BTreeMap<ObjId, VecDeque<i64>>,
}

impl MindArm {
    fn recent_seals(&self, actor: ObjId, now_real: i64) -> usize {
        let cutoff = now_real.saturating_sub(SEAL_REAL_WINDOW_SECS);
        self.seal_history
            .get(&actor)
            .map_or(0, |times| times.iter().filter(|&&ts| ts >= cutoff).count())
    }

    fn record_seal_open(&mut self, actor: ObjId, now_real: i64) {
        let cutoff = now_real.saturating_sub(SEAL_REAL_WINDOW_SECS);
        if self.seal_history.len() >= MAX_SEAL_HISTORY_PRINCIPALS
            && !self.seal_history.contains_key(&actor)
        {
            self.seal_history.retain(|_, times| {
                while times.front().is_some_and(|&ts| ts < cutoff) {
                    times.pop_front();
                }
                !times.is_empty()
            });
            if self.seal_history.len() >= MAX_SEAL_HISTORY_PRINCIPALS
                && let Some(first) = self.seal_history.keys().next().copied()
            {
                self.seal_history.remove(&first);
            }
        }
        let times = self.seal_history.entry(actor).or_default();
        while times.front().is_some_and(|&ts| ts < cutoff) {
            times.pop_front();
        }
        if times.len() >= MAX_SEALS_PER_PRINCIPAL_WINDOW * 2 {
            times.pop_front();
        }
        times.push_back(now_real);
    }
}

impl std::fmt::Debug for MindArm {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("MindArm")
            .field("opens", &self.opens.keys().collect::<Vec<_>>())
            .field("closes", &self.closes.keys().collect::<Vec<_>>())
            .field("tries", &self.tries)
            .finish()
    }
}

/// What a hull's cursor owes on this fire.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum Owes {
    /// Submit the claim's Open.
    Open,
    /// The Open has landed: acknowledge it and tell the operator.
    Seen,
    /// The seal stands no longer: close its claim.
    Void(&'static str),
    /// The Roll would not open it: give it up.
    GiveUp,
    /// The arm holds an Open's ticket its cursor no longer asks: release it.
    Stale,
    /// Submit the claim's Close.
    Close,
    /// The Close has landed: acknowledge it and tell the operator.
    Closed,
}

/// What `record`'s cursor owes now, and as whom; and whether the hull's launch waits for it.
fn owes(
    w: &World,
    state: &PortTickState,
    hull: ObjId,
    record: &ShipEpochRecord,
) -> (Option<(ObjId, Owes)>, bool) {
    let arm = &state.mind_arm;
    // An Open's ticket the cursor no longer asks (given up, or its passage ended) is released
    // first: the host keeps one Open pending an actor, so a ticket left there would refuse
    // its holder's next seal on any hull until a restart.
    if let Some((mark, ticket)) = arm.opens.get(&hull) {
        let asked = matches!(
            record.claim.as_deref(),
            Some(ClaimCursor::Opening { launch_ic, .. }) if launch_ic == mark
        );
        if !asked {
            return (Some((ticket.actor(), Owes::Stale)), false);
        }
    }
    let read = claim_of(w, hull);
    match (record.claim.as_deref(), read) {
        (Some(ClaimCursor::Opening { operator, .. }), ClaimRead::Active { open, dispatcher })
            if dispatcher == *operator =>
        {
            let owed = match standing(w, hull, record, open) {
                Err(why) => Some(Owes::Void(why)),
                Ok(()) if arm.opens.contains_key(&hull) => Some(Owes::Seen),
                Ok(()) => None,
            };
            (owed.map(|owed| (*operator, owed)), false)
        }
        (Some(ClaimCursor::Closing { open, operator, .. }), _)
            if claim_closed(w, *open).is_none() =>
        {
            (Some((*operator, Owes::Close)), false)
        }
        // **A claim the cursor does not name** (the second reader's finding 1): an Open that
        // was still on its way when its cursor was given up or its passage ended, landed
        // since. Left alone it would hold its licence's seat and fly her for ever; the arm
        // closes it, as its dispatcher.
        (_, ClaimRead::Active { dispatcher, .. }) => (
            Some((dispatcher, Owes::Void(Unfit::LeftOpen.clause()))),
            false,
        ),
        (
            Some(ClaimCursor::Opening {
                operator,
                launch_ic,
                ..
            }),
            ClaimRead::None,
        ) => {
            let tried = arm
                .tries
                .get(&hull)
                .filter(|tried| tried.mark == *launch_ic);
            let owed = match tried {
                Some(tried) if tried.submissions >= MAX_OPEN_TRIES => Some(Owes::GiveUp),
                Some(tried) if state.fires <= tried.last_fire => None,
                Some(_) | None => Some(Owes::Open),
            };
            (owed.map(|owed| (*operator, owed)), true)
        }
        (Some(ClaimCursor::Closing { operator, .. }), ClaimRead::None) => (
            arm.closes
                .contains_key(&hull)
                .then_some((*operator, Owes::Closed)),
            false,
        ),
        _ => (None, false),
    }
}

/// **The hulls whose mind claim owes a transition this fire** (the module note): `(offered,
/// withheld)`, as the epoch arm's own pair. A hull whose claim has not opened yet is withheld
/// from the launch arm, so the claim opens over the hull at her berth (doc 23 D-23-21: the
/// claim first).
pub(crate) fn agents(
    ctx: &Ctx<'_>,
    state: &PortTickState,
    skip: &BTreeSet<ObjId>,
) -> (Vec<(ObjId, ObjId)>, BTreeSet<ObjId>) {
    let mut offered = Vec::new();
    let mut withheld = BTreeSet::new();
    if state.epoch_action.is_none() || crate::surface::mind_claim::host_of(ctx.w).is_none() {
        return (offered, withheld);
    }
    for hull in ship_hulls(ctx.w) {
        if skip.contains(&hull) {
            continue;
        }
        let Ok(Some(record)) = crate::port::epoch::record_at(ctx, hull) else {
            continue;
        };
        let (owed, wait) = owes(ctx.w, state, hull, &record);
        if wait {
            withheld.insert(hull);
        }
        if let Some((operator, _)) = owed {
            offered.push((hull, operator));
        }
    }
    (offered, withheld)
}

/// Count one submission of `mark` for `hull` on this fire.
fn tried(state: &mut PortTickState, hull: ObjId, mark: i64) {
    let submissions = state
        .mind_arm
        .tries
        .get(&hull)
        .filter(|tried| tried.mark == mark)
        .map_or(0, |tried| tried.submissions)
        .saturating_add(1);
    state.mind_arm.tries.insert(
        hull,
        MindTry {
            mark,
            submissions,
            last_fire: state.fires,
        },
    );
}

fn close_of(kind: ClaimCloseKind) -> SurfaceClose {
    match kind {
        ClaimCloseKind::ReturnedToBase { base } => SurfaceClose::ReturnedToBase(base),
        ClaimCloseKind::PoweredDownInBase { base } => SurfaceClose::PoweredDownInBase(base),
        ClaimCloseKind::Destroyed => SurfaceClose::Destroyed,
        ClaimCloseKind::RecoveredToBase { base } => SurfaceClose::RecoveredToBase(base),
    }
}

/// **Release an Open's ticket the arm no longer needs**: acknowledged when the book holds
/// its claim (the host drops it), withdrawn when it does not
/// (`IcHost::withdraw_surface_open`).
fn release(w: &World, host: &crate::minds::ic_sortie::IcHost, hull: ObjId, ticket: &IcHostTicket) {
    if matches!(host.acknowledge(w, ticket), Ok(Some(_))) {
        return;
    }
    if let Err(error) = host.withdraw_surface_open(w, ticket) {
        tracing::warn!(hull = hull.0, %error, "tacsim: a ship's mind claim's ticket was not released; its holder's next seal waits for a restart");
    }
}

/// Submit one mind op of the epoch action as `operator`.
fn submit_op(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    action: &mush_core::DefinitionRef,
    (hull, operator): (ObjId, ObjId),
    op: MindOp,
    (mark, fires): (i64, u64),
) -> Step {
    // The fire is part of the key: an op refused on one fire (the world had not caught up)
    // is a new submission on the next.
    let Ok(key) = IdempotencyKeyText::parse_canonical(format!(
        "{EPOCH_KEY_PREFIX}{}/{mark}/{}/tick{fires}",
        hull.0,
        op.word()
    )) else {
        return Step::Refused;
    };
    let parameters = json!({ "hull": hull.0.to_string(), "op": op.word() });
    match fire.as_principal(ctx, hull, operator, |ctx| {
        ctx.submit_authoritative(
            action.clone(),
            PerceivedRef::SelfActor,
            Vec::new(),
            parameters,
            key,
        );
    }) {
        Ok(()) => Step::Submitted,
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => Step::Deferred,
        Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
    }
}

/// Submit one host ticket as `operator`.
fn submit_ticket(
    ctx: &mut Ctx<'_>,
    fire: &mut Fire,
    host: &crate::minds::ic_sortie::IcHost,
    ticket: &IcHostTicket,
    (hull, operator): (ObjId, ObjId),
) -> Step {
    match fire.as_principal(ctx, hull, operator, |ctx| host.submit_as_host(ctx, ticket)) {
        Ok(Ok(())) => Step::Submitted,
        Ok(Err(error)) => {
            tracing::warn!(hull = hull.0, %error, "tacsim: a ship's mind claim was not submitted; it waits");
            Step::Refused
        }
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => Step::Deferred,
        Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
    }
}

/// **One visit to a hull whose mind claim owes a transition**, as its operator (the module
/// note; `crate::surface::mind_claim` is the rig's arm, and the transitions are the same).
#[allow(clippy::too_many_lines)] // six small transitions, one a branch
pub(crate) fn step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    hull: ObjId,
    principal: ObjId,
) -> Step {
    let Some(action) = state.epoch_action.clone() else {
        return Step::Idle;
    };
    let Some(host) = crate::surface::mind_claim::host_of(ctx.w) else {
        return Step::Idle;
    };
    let Ok(Some(record)) = crate::port::epoch::record_at(ctx, hull) else {
        return Step::Idle;
    };
    let (Some((operator, owed)), _) = owes(ctx.w, state, hull, &record) else {
        return Step::Idle;
    };
    if operator != principal {
        return Step::Idle;
    }
    let name = name_of(ctx.w, hull);
    match (owed, record.claim.as_deref()) {
        (
            Owes::Open,
            Some(ClaimCursor::Opening {
                licence, launch_ic, ..
            }),
        ) => {
            let kept = state
                .mind_arm
                .opens
                .get(&hull)
                .filter(|(at, _)| at == launch_ic)
                .map(|(_, ticket)| Arc::clone(ticket));
            let ticket = match kept {
                Some(ticket) => ticket,
                None => {
                    if let Some((_, stale)) = state.mind_arm.opens.remove(&hull) {
                        release(ctx.w, &host, hull, &stale);
                    }
                    let minted = crate::minds::ic_sortie::surface::surface_start(
                        ctx.w, operator, hull, *launch_ic,
                    )
                    .and_then(|permit| {
                        let licence =
                            mush_roll::commerce::LicenceId::new(*licence).map_err(|_| {
                                mush_core::participant::ParticipantError::refused(
                                    "ship mind claim license",
                                )
                            })?;
                        host.enqueue_start(&permit, licence, vec![])
                    });
                    match minted {
                        Ok(ticket) => {
                            let ticket = Arc::new(ticket);
                            state.mind_arm.record_seal_open(operator, ctx.w.now());
                            state
                                .mind_arm
                                .opens
                                .insert(hull, (*launch_ic, Arc::clone(&ticket)));
                            ticket
                        }
                        Err(error) => {
                            tracing::warn!(hull = hull.0, %error, "tacsim: a ship's mind claim could not be enqueued; it waits");
                            tried(state, hull, *launch_ic);
                            return Step::Deferred;
                        }
                    }
                }
            };
            let step = submit_ticket(ctx, fire, &host, &ticket, (hull, operator));
            if matches!(step, Step::Submitted | Step::Refused) {
                tried(state, hull, *launch_ic);
            }
            step
        }
        (Owes::Seen, _) => {
            if let Some((_, ticket)) = state.mind_arm.opens.remove(&hull) {
                let _ = host.acknowledge(ctx.w, &ticket);
            }
            state.mind_arm.tries.remove(&hull);
            if let Some(sealed) = sealed(ctx.w, hull) {
                let line = MIND_SEALED
                    .replace("{mind}", sealed.seal.mind.as_str())
                    .replace("{name}", &name)
                    .replace("{class}", sealed.seal.class.as_str());
                crate::port_tick::notify_budget(ctx, operator, &fit(&line), NoticeLevel::Trip);
            }
            Step::Worked
        }
        (Owes::Void(why), cursor) => {
            // An orphan's cursor is not an Opening for it: its mark is zero.
            let mark = match cursor {
                Some(ClaimCursor::Opening { launch_ic, .. }) => *launch_ic,
                _ => 0,
            };
            let step = submit_op(
                ctx,
                fire,
                &action,
                (hull, operator),
                MindOp::Void,
                (mark, state.fires),
            );
            if step == Step::Submitted {
                let line = MIND_VOIDED.replace("{name}", &name).replace("{why}", why);
                crate::port_tick::notify_budget(ctx, operator, &fit(&line), NoticeLevel::Trip);
            }
            step
        }
        (Owes::GiveUp, Some(ClaimCursor::Opening { launch_ic, .. })) => {
            let step = submit_op(
                ctx,
                fire,
                &action,
                (hull, operator),
                MindOp::Refuse,
                (*launch_ic, state.fires),
            );
            // The Open's ticket stays with the arm until the cursor is `Refused` (`Owes::Stale`
            // then withdraws it): a refuse the book refuses leaves the claim standing.
            if step == Step::Submitted {
                let line = MIND_REFUSED.replace("{name}", &name);
                crate::port_tick::notify_budget(ctx, operator, &fit(&line), NoticeLevel::Trip);
            }
            step
        }
        (Owes::Stale, _) => {
            if let Some((_, ticket)) = state.mind_arm.opens.remove(&hull) {
                release(ctx.w, &host, hull, &ticket);
            }
            state.mind_arm.tries.remove(&hull);
            Step::Worked
        }
        (Owes::Close, Some(ClaimCursor::Closing { open, kind, .. })) => {
            let kept = state
                .mind_arm
                .closes
                .get(&hull)
                .filter(|(of, _)| of == open)
                .map(|(_, ticket)| Arc::clone(ticket));
            let ticket = match kept {
                Some(ticket) => ticket,
                None => {
                    if let Some((_, stale)) = state.mind_arm.closes.remove(&hull) {
                        let _ = host.acknowledge(ctx.w, &stale);
                    }
                    let minted = crate::minds::ic_sortie::surface::surface_close(
                        ctx.w,
                        operator,
                        *open,
                        close_of(*kind),
                    )
                    .and_then(|event| host.enqueue_close(&event));
                    match minted {
                        Ok(ticket) => {
                            let ticket = Arc::new(ticket);
                            state
                                .mind_arm
                                .closes
                                .insert(hull, (*open, Arc::clone(&ticket)));
                            ticket
                        }
                        Err(error) => {
                            tracing::warn!(hull = hull.0, %error, "tacsim: a ship's mind claim's close could not be enqueued; it waits");
                            return Step::Deferred;
                        }
                    }
                }
            };
            submit_ticket(ctx, fire, &host, &ticket, (hull, operator))
        }
        (Owes::Closed, _) => {
            if let Some((_, ticket)) = state.mind_arm.closes.remove(&hull) {
                let _ = host.acknowledge(ctx.w, &ticket);
            }
            let line = MIND_UNSEALED.replace("{name}", &name);
            crate::port_tick::notify_budget(ctx, operator, &fit(&line), NoticeLevel::Trip);
            Step::Worked
        }
        _ => Step::Idle,
    }
}

// ---- the verb ----------------------------------------------------------------------------------

/// **A `+ship/mind` line as said: no row past the 120-column floor** (doc 47 CO.11, D2). The
/// words break their own lines where a sentence ends; a hull's name (32 bytes) and a mind's are
/// the player's, so each line is wrapped on spaces as well, continuation rows indented two.
fn fit(text: &str) -> String {
    text.split('\n')
        .flat_map(crate::port::site_map::wrap)
        .collect::<Vec<_>>()
        .join("\n")
}

/// **What stands of a mind aboard a hull**, as `+ship/mind` reads her claim.
pub(crate) enum MindState {
    /// None is sealed aboard.
    None,
    /// None is, and the last claim was refused.
    Refused,
    /// The claim is on its way.
    Admitting { licence: u64 },
    /// One is sealed aboard and fits her.
    Aboard { licence: u64, seal: Box<MindSeal> },
    /// One is sealed aboard that no longer fits her.
    Unfit { seal: Box<MindSeal> },
    /// The claim on the last one is closing.
    Closing,
}

/// The [`MindState`] of `hull`, whose epoch record is `record`.
pub(crate) fn mind_state(w: &World, hull: ObjId, record: Option<&ShipEpochRecord>) -> MindState {
    match record.and_then(|record| record.claim.as_deref()) {
        Some(ClaimCursor::Opening { licence, .. }) => match claim_of(w, hull) {
            ClaimRead::Active { open, dispatcher } => match claim_seal(w, open).map(Box::new) {
                Some(seal) if fits(w, hull, &seal, dispatcher).is_ok() => MindState::Aboard {
                    licence: *licence,
                    seal,
                },
                Some(seal) => MindState::Unfit { seal },
                None => MindState::None,
            },
            ClaimRead::None => MindState::Admitting { licence: *licence },
        },
        Some(ClaimCursor::Closing { open, .. }) if claim_closed(w, *open).is_none() => {
            MindState::Closing
        }
        // A claim the cursor does not name: the arm is closing it.
        _ if claim_of(w, hull) != ClaimRead::None => MindState::Closing,
        Some(ClaimCursor::Refused { .. }) => MindState::Refused,
        _ => MindState::None,
    }
}

/// What `+ship/mind` reads of a hull's claim.
fn status_line(w: &World, hull: ObjId, record: Option<&ShipEpochRecord>) -> String {
    let name = name_of(w, hull);
    match mind_state(w, hull, record) {
        MindState::None => MIND_NONE.replace("{name}", &name),
        MindState::Refused => format!(
            "{}\n{}",
            MIND_WAS_REFUSED.replace("{name}", &name),
            MIND_NONE.replace("{name}", &name)
        ),
        MindState::Admitting { licence } => MIND_ADMITTING
            .replace("{licence}", &licence.to_string())
            .replace("{name}", &name),
        MindState::Aboard { licence, seal } => MIND_ABOARD
            .replace("{mind}", seal.mind.as_str())
            .replace("{name}", &name)
            .replace("{licence}", &licence.to_string())
            .replace("{class}", seal.class.as_str()),
        MindState::Unfit { seal } => MIND_UNFIT
            .replace("{mind}", seal.mind.as_str())
            .replace("{name}", &name),
        MindState::Closing => MIND_CLOSING.replace("{name}", &name),
    }
}

/// The ship's epoch action, which carries a seal: none where the claim path is not composed.
fn seal_action(w: &World) -> Option<mush_core::DefinitionRef> {
    w.module_state::<PortTickState>()
        .and_then(|state| state.epoch_action.clone())
        .filter(|_| crate::minds::ic_sortie::claim_path_composed(w))
}

/// **Whether `actor` may unseal the mind aboard `hull` now**, before they confirm it.
///
/// # Errors
///
/// The refusal line.
fn unseal_open(
    w: &World,
    actor: ObjId,
    hull: ObjId,
    record: Option<&ShipEpochRecord>,
) -> Result<(), String> {
    let line = |text: &str| Err(text.replace("{name}", &name_of(w, hull)));
    match record.and_then(|record| record.claim.as_deref()) {
        Some(ClaimCursor::Opening { operator, .. }) if *operator != actor => {
            return line(MIND_NOT_YOURS);
        }
        Some(ClaimCursor::Opening { .. }) => {}
        _ => return line(MIND_NOT_SEALED),
    }
    if berth_host(w, hull).is_none() || record.is_some_and(|record| record.open.is_some()) {
        return line(MIND_BERTH);
    }
    if claim_of(w, hull) == ClaimRead::None {
        return line(MIND_NOT_YET);
    }
    Ok(())
}

/// **Whether `hull` can take a mind now**, whichever it is: the refusals a read of her settles, in the
/// prepare's own order. Answers her core.
///
/// # Errors
///
/// The refusal line.
fn seal_open(
    w: &World,
    hull: ObjId,
    record: Option<&ShipEpochRecord>,
) -> Result<crate::arena::core::CoreHardware, String> {
    let line = |text: &str| text.replace("{name}", &name_of(w, hull));
    // A claim the cursor does not name stands in the way as well, until the arm closes it.
    if cursor_live(w, record.and_then(|record| record.claim.as_deref()))
        || claim_of(w, hull) != ClaimRead::None
    {
        return Err(line(MIND_ALREADY));
    }
    if berth_host(w, hull).is_none() {
        return Err(line(MIND_BERTH));
    }
    if record.is_some_and(|record| record.open.is_some()) {
        return Err(line(MIND_PASSAGE));
    }
    mush_tactics::module::unit_of(w, hull)
        .filter(|unit| !crate::match_::seal::core_impounded(w, unit))
        .and_then(crate::arena::core::read_core)
        .ok_or_else(|| line(MIND_NO_CORE))
}

/// **Whether `actor` may ask for a claim on `hull` now**, and the action that carries it. The
/// license's own refusals are the prepare's, where the Roll's holding reads are in hand.
///
/// # Errors
///
/// The refusal line.
fn claim_open(w: &World, actor: ObjId, hull: ObjId) -> Result<mush_core::DefinitionRef, String> {
    let action = seal_action(w).ok_or(MIND_UNWIRED)?;
    if let Some(line) = crate::surface::dispatch::untitled_refusal(w, actor, hull) {
        return Err(line);
    }
    if seal_rate_limited(w, actor) {
        return Err(rate_limit_msg().to_owned());
    }
    Ok(action)
}

/// **Why `+ship/mind filed:<n> go` seals no mind aboard `actor`'s `hull` now**, whichever license it
/// names. `None` when it does, but for what is wrong with the license.
pub(crate) fn seal_refusal(
    w: &World,
    actor: ObjId,
    hull: ObjId,
    record: Option<&ShipEpochRecord>,
) -> Option<String> {
    let hull_refuses = seal_open(w, hull, record).err();
    hull_refuses.or_else(|| claim_open(w, actor, hull).err())
}

/// **Why `+ship/mind off go` does not unseal the mind aboard `actor`'s `hull` now**. `None` when it
/// does.
pub(crate) fn unseal_refusal(
    w: &World,
    actor: ObjId,
    hull: ObjId,
    record: Option<&ShipEpochRecord>,
) -> Option<String> {
    let refused = unseal_open(w, actor, hull, record).err();
    refused.or_else(|| seal_action(w).is_none().then(|| MIND_UNWIRED.to_owned()))
}

/// **`+ship/mind`** (the module note): the read, the seal and the unseal.
///
/// # Errors
///
/// Every refusal is a [`CmdError`] line said to the actor; on a refusal nothing is written.
pub(crate) fn mind_cmd(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let actor = ctx.actor;
    let Some(helm) = helm_of(ctx.w, actor) else {
        return Err(crate::port::ship::no_charter(ctx.w, actor));
    };
    let hull = helm.hull;
    let name = name_of(ctx.w, hull);
    let record =
        crate::port::epoch::record_at(ctx, hull).map_err(|()| CmdError::msg(MIND_UNWIRED))?;
    let (raw, go) = crate::surface::retrieval::split_go(ctx.args.raw());
    if raw.is_empty() && !go {
        let line = status_line(ctx.w, hull, record.as_ref());
        say(ctx, fit(&line));
        return Ok(());
    }
    let now = ctx.w.world_ic_now().at;
    let attempt = record.as_ref().map_or(0, |record| record.attempts);
    let key = |op: MindOp| {
        IdempotencyKeyText::parse_canonical(format!(
            "{EPOCH_KEY_PREFIX}{}/{now}/{}/{attempt}",
            hull.0,
            op.word()
        ))
        .map_err(|_| CmdError::msg(MIND_UNWIRED))
    };
    if raw.eq_ignore_ascii_case("off") {
        unseal_open(ctx.w, actor, hull, record.as_ref()).map_err(CmdError::msg)?;
        if !go {
            say(ctx, fit(&MIND_OFF_PREVIEW.replace("{name}", &name)));
            return Ok(());
        }
        let action = seal_action(ctx.w).ok_or_else(|| CmdError::msg(MIND_UNWIRED))?;
        let key = key(MindOp::Unseal)?;
        ctx.submit_authoritative(
            action,
            PerceivedRef::SelfActor,
            Vec::new(),
            json!({ "hull": hull.0.to_string(), "op": MindOp::Unseal.word() }),
            key,
        );
        return Ok(());
    }
    // The seal: `<word> [org=<organisation>]`.
    let mut word: Option<&str> = None;
    let mut org: Option<&str> = None;
    for token in raw.split_whitespace() {
        match token.split_once('=') {
            Some((key, value)) if key.eq_ignore_ascii_case("org") && org.is_none() => {
                org = Some(value);
            }
            None if word.is_none() => word = Some(token),
            _ => return Err(CmdError::msg(MIND_USAGE)),
        }
    }
    let Some(word) = word else {
        return Err(CmdError::msg(MIND_USAGE));
    };
    if word.len() > crate::surface::dispatch::MAX_MIND_WORD_BYTES {
        return Err(CmdError::msg(MIND_USAGE));
    }
    let Some(parsed) = MindWord::parse(word) else {
        return Err(CmdError::msg(MIND_USAGE));
    };
    let org = match org {
        None => None,
        Some(text) => {
            let refuse = || CmdError::msg(crate::surface::dispatch::MIND_NOT_FOR_ORG);
            let org = mush_economy::resolve_org_visible(ctx, text).ok_or_else(refuse)?;
            mush_roll::commerce::org_holder::acts_for(ctx.w, org, actor).map_err(|_| refuse())?;
            Some(org)
        }
    };
    // Where the claim path is not composed nothing would carry a seal; said after the refusals a
    // read of the hull settles, so a coreless hull is told she has no core.
    let core = seal_open(ctx.w, hull, record.as_ref()).map_err(CmdError::msg)?;
    let licence = match &parsed {
        MindWord::Filed(licence) => licence.get(),
        MindWord::Draft(_) if core.governed => {
            return Err(CmdError::msg(crate::surface::dispatch::MIND_GOVERNED_DRAFT));
        }
        MindWord::Draft(_) => return Err(CmdError::msg(MIND_DRAFT)),
    };
    let action = claim_open(ctx.w, actor, hull).map_err(CmdError::msg)?;
    if !go {
        say(
            ctx,
            fit(&MIND_PREVIEW
                .replace("{licence}", &licence.to_string())
                .replace("{name}", &name)),
        );
        return Ok(());
    }
    let key = key(MindOp::Seal)?;
    let mut parameters = json!({
        "hull": hull.0.to_string(),
        "op": MindOp::Seal.word(),
        "mind": word,
    });
    if let (Some(org), Some(object)) = (org, parameters.as_object_mut()) {
        object.insert("org".into(), json!(org.0));
    }
    ctx.submit_authoritative(action, PerceivedRef::SelfActor, Vec::new(), parameters, key);
    Ok(())
}

#[cfg(test)]
pub(crate) mod test_support {
    //! A unit test's way to put a sealed mind aboard a hull of a rig that composes no claim
    //! path: the mind [`super::thinker`] answers for that hull, on this thread, until the
    //! guard is dropped. A world's sealed mind is always the claim book's.

    use std::cell::RefCell;
    use std::collections::BTreeMap;
    use std::sync::Arc;

    use mush_core::ObjId;

    use crate::space::thinks::SealedMind;

    thread_local! {
        static ABOARD: RefCell<BTreeMap<ObjId, Arc<SealedMind>>> = const { RefCell::new(BTreeMap::new()) };
    }

    /// The sealed minds put aboard on this thread, taken off again when it is dropped.
    #[derive(Debug)]
    pub(crate) struct Aboard(Vec<ObjId>);

    impl Drop for Aboard {
        fn drop(&mut self) {
            ABOARD.with(|aboard| {
                let mut aboard = aboard.borrow_mut();
                for hull in &self.0 {
                    aboard.remove(hull);
                }
            });
        }
    }

    /// Put each mind aboard its hull for as long as the answer lives.
    pub(crate) fn seal_aboard(minds: Vec<(ObjId, Arc<SealedMind>)>) -> Aboard {
        let hulls = minds.iter().map(|(hull, _)| *hull).collect();
        ABOARD.with(|aboard| aboard.borrow_mut().extend(minds));
        Aboard(hulls)
    }

    pub(super) fn aboard(hull: ObjId) -> Option<Arc<SealedMind>> {
        ABOARD.with(|aboard| aboard.borrow().get(&hull).map(Arc::clone))
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// **Every `+ship/mind` line fits the 120-column floor** (doc 47 CO.11, D2: the read of a
    /// sealed hull was one 154-column sentence for the Salt Moth). Filled at a 32-byte hull
    /// name, a long mind and a ten-digit licence: what the verb and the arm say goes through
    /// [`fit`]; the refusals and [`MIND_HOLDS_HER`] (said by the yard and the refit, unwrapped)
    /// fit as they stand.
    #[test]
    fn co11_every_ship_mind_line_fits_120_columns() {
        let name = "N".repeat(crate::port::coop::MAX_HULL_NAME_BYTES);
        let fill = |line: &str| {
            line.replace("{name}", &name)
                .replace("{mind}", "Concordat Pilot Keeper 2")
                .replace("{licence}", "4294967295")
                .replace("{class}", "III")
                .replace("{state}", "revoked")
                .replace("{why}", Unfit::Holder.clause())
        };
        let rows = |text: &str| -> Vec<String> { text.split('\n').map(str::to_owned).collect() };
        let fitted = [
            MIND_NONE,
            MIND_ADMITTING,
            MIND_ABOARD,
            MIND_UNFIT,
            MIND_CLOSING,
            MIND_PREVIEW,
            MIND_OFF_PREVIEW,
            MIND_SEALED,
            MIND_REFUSED,
            MIND_UNSEALED,
            MIND_VOIDED,
        ];
        let said_as_is = [
            MIND_USAGE,
            MIND_WAS_REFUSED,
            MIND_BERTH,
            MIND_NO_CORE,
            MIND_ALREADY,
            MIND_PASSAGE,
            MIND_DRAFT,
            MIND_LAPSED,
            MIND_NOT_SEALED,
            MIND_NOT_YOURS,
            MIND_NOT_YET,
            MIND_HOLDS_HER,
            MIND_UNWIRED,
        ];
        for line in fitted {
            for row in rows(&fit(&fill(line))) {
                assert!(row.chars().count() <= 120, "{}: {row}", row.chars().count());
            }
        }
        for line in said_as_is {
            for row in rows(&fill(line)) {
                assert!(row.chars().count() <= 120, "{}: {row}", row.chars().count());
            }
        }
        // The read of a sealed hull, as MW.21 flew it: two rows, the second whole.
        let aboard = fit(&MIND_ABOARD
            .replace("{mind}", "keeper")
            .replace("{name}", "Salt Moth")
            .replace("{licence}", "2")
            .replace("{class}", "II"));
        assert_eq!(
            rows(&aboard),
            [
                "keeper is sealed aboard the Salt Moth under license 2, at Class II.",
                "It has her helm and sensors while her crew has no link, until she next docks at a port.",
            ]
        );
        // A mind's name past any floor still wraps.
        let long = fit(&MIND_SEALED
            .replace("{mind}", &"m".repeat(60))
            .replace("{name}", &name)
            .replace("{class}", "III"));
        assert!(
            long.split('\n').all(|row| row.chars().count() <= 120),
            "{long}"
        );
    }

    /// The op words round-trip, and none is an end of the epoch.
    #[test]
    fn mw13_the_mind_ops_have_their_own_words() {
        for op in MindOp::ALL {
            assert_eq!(MindOp::parse(op.word()), Some(op));
        }
        assert_eq!(MindOp::parse("open"), None);
        assert_eq!(MindOp::parse("close"), None);
    }

    /// **The epoch's close moves a standing cursor and nothing else** (doc 44 unit MW.13):
    /// with no world in hand the cursor is left for the arm; a record with no cursor, or one
    /// already closing, is untouched.
    #[test]
    fn mw13_the_epochs_close_leaves_a_cursor_it_cannot_read_for_the_arm() {
        let hull = ObjId(5011);
        let kind = ClaimCloseKind::ReturnedToBase { base: ObjId(7) };
        let mut bare = ShipEpochRecord::fresh(hull);
        close_with_epoch(None, hull, &mut bare, kind, 900);
        assert_eq!(bare, ShipEpochRecord::fresh(hull));
        let opening = ClaimCursor::Opening {
            operator: ObjId(10),
            licence: 4,
            org: None,
            launch_ic: 100,
            tries: 0,
        };
        let mut standing = ShipEpochRecord::fresh(hull);
        standing.claim = Some(Box::new(opening.clone()));
        close_with_epoch(None, hull, &mut standing, kind, 900);
        assert_eq!(standing.claim.as_deref(), Some(&opening));
        // The cursor rides the record's wire and a record without one reads as it always did.
        let wire = serde_json::to_value(&standing).expect("encodes");
        assert_eq!(wire["claim"]["state"], "opening");
        assert_eq!(
            serde_json::from_value::<ShipEpochRecord>(wire).expect("decodes"),
            standing
        );
        assert_eq!(
            serde_json::to_value(ShipEpochRecord::fresh(hull)).expect("encodes"),
            json!({"hull": 5011, "attempts": 0})
        );
    }

    #[test]
    fn p2_tsc_6_principal_seal_rate_limit_caps_rapid_seals_within_window() {
        let mut arm = MindArm::default();
        let spammer = ObjId(101);
        let innocent = ObjId(102);
        let t0 = 10_000_i64;
        for i in 0..MAX_SEALS_PER_PRINCIPAL_WINDOW {
            assert_eq!(arm.recent_seals(spammer, t0 + i as i64), i);
            arm.record_seal_open(spammer, t0 + i as i64);
        }
        assert_eq!(
            arm.recent_seals(spammer, t0 + 100),
            MAX_SEALS_PER_PRINCIPAL_WINDOW,
            "9th rapid seal within the window must hit per-principal cap"
        );
        assert_eq!(
            arm.recent_seals(innocent, t0 + 100),
            0,
            "rate limit is per-principal and does not affect other operators"
        );
        // Once the window elapses, the principal can seal again.
        assert_eq!(
            arm.recent_seals(spammer, t0 + SEAL_REAL_WINDOW_SECS + 100),
            0
        );
    }
}
