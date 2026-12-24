//! E7 cut 10 B4–B8 — the seat, crew and muster command surface (10b §3.10).
//!
//! ## Registration groups (K8.5: classify BEFORE the first `reg.command`)
//!
//! | verb | class | why |
//! |---|---|---|
//! | `+seat` | `Authoritative` | `/activate` and `/leave` reach K6's lease through cut 5's ingress (`@station`'s precedent) |
//! | `@seat` | `Authoritative` | `/revoke` reaches the same lease |
//! | `@crew` · `+crewcall` · `+muster` | `LegacyPostImage` | they write only the exempt `campaign.crew` / `campaign.muster` workflow documents |
//!
//! `LegacyPostImage` is restored last, so the module still ends in the class its
//! own documents ride.
//!
//! ## What activation is, mechanically
//!
//! `+seat/activate` is the K6 gate's **two policy refusals** followed by ONE call
//! into `mush_sim::request_seat_activation`, which performs the billet write, the
//! narrowed grant, the focus claim and the `control_handoff_request`. Cut 10
//! opens **no second lease-creation path**, persists **no lease-like record**,
//! and reaches **no eviction path**.
//!
//! `Active { epoch }` is never written here: the grant stays `Dormant` until the
//! campaign tick's seat arm **pulls** the lease and sees the seat actually held
//! (the cut-6 kernel fact — a reaction to durable state is a Coarse pull, never
//! an observer, and there is no world-side seam on a scheduled commit).

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{
    AccountId, ArgShape, ChannelId, CmdError, CommandCompatibility, CommandSpec, Ctx, ObjId, World,
    match_object,
};
use mush_sim::{SeatError, SeatRequest};
use smol_str::SmolStr;

use crate::ids::OperationId;
use crate::record::{OperationDoc, UnitRef};
use crate::render::{self, Lens, NO_SUCH_OPERATION, is_staff};
use crate::seat::{
    CrewComplement, DriverToken, EligibilitySpec, FallbackSpec, GrantState, MAX_CREW_NAMED,
    MAX_SEAT_OFFERS_PER_OPERATION, RevocationTerms, SEAT_OFFER_TTL_SECS, SeatGrant, SeatOffer,
    SeatOfferId, SeatScope, SlotFill, seat_consent_hash,
};
use crate::store::{
    CampaignStore, persist_meta, put_crew, put_muster, put_seat_grant, put_seat_grant_since,
    put_seat_offer,
};

/// The one refusal for a seat a viewer may not see, may not take, or that does
/// not exist. **Byte-identical across all three**, at every verbosity (§4 rule 4;
/// cut 5 B1's `NO_SUCH_STATION` discipline).
pub const NO_SUCH_SEAT: &str = "No such seat.";

/// The one refusal for a crew surface a viewer holds no authority over.
pub const NO_SUCH_CREW: &str = "No such crew.";

/// **The one line a character the account oracle does not know is refused
/// with** (16b cut F.4).
///
/// It used to say "your account is not mapped yet; reconnect and try again",
/// from the days when the map was built once at boot and a character created
/// after it was unmapped until the next restart. The map learns of a character
/// in the world-task turn that creates it now, so reaching this means the
/// character genuinely belongs to no account — a seeded `#1`, or an account
/// document that does not name it — and reconnecting re-reads nothing. The line
/// says what is true and promises no repair that exists.
pub const NO_ACCOUNT_ON_RECORD: &str =
    "This character has no account on record, so it cannot take a seat.";

fn deny() -> CmdError {
    CmdError::msg("Permission denied.")
}

fn no_seat() -> CmdError {
    CmdError::msg(NO_SUCH_SEAT)
}

fn info(ctx: &mut Ctx<'_>, msg: impl Into<String>) {
    let actor = ctx.actor;
    ctx.out.sys_to_actor(actor, "campaign", msg.into());
}

// ---- authority ------------------------------------------------------------

/// **Who may offer or assign a seat** (OPEN 5, as decided): staff, the unit's own
/// controller, a ship's captain, or `force.assign` on the formation node that owns the unit —
/// cut 9's vocabulary, resolved through `mush_org::authorize_in_world` against
/// the node's own `OrgScopeId`. A crew is **not** an org scope (R2) and the org
/// tree never mirrors the order of battle; the compartment is the formation's.
fn may_seat(w: &World, who: ObjId, unit: UnitRef) -> bool {
    crate::commands::may_direct(w, who, unit, "force.assign")
}

/// **Who may TAKE and DRIVE one seat** (E7 cut 10 independent verify fold, A1 /
/// decision E1(a)).
///
/// Cut 10 had no such predicate at all. `visible_offer` asked
/// `render::visible_operation(..) != Lens::Hidden` and nothing else, and
/// `render::lens_for` hands `Lens::Notice` to **every actor in the world** for a
/// `Public` operation — so a stranger with no side, no audience membership, no
/// unit and no capability listed the commander's seat, accepted it and activated
/// it, consuming the account-scoped proxy focus on the commander's own NPC and
/// narrowing the commander's own station. `SeatOffer.audience` and
/// `SeatOffer.eligibility` were read only by the cap check and by
/// `seat_consent_hash`: a hashed field with a writer and no reader (cut 9's fold
/// B13), and the writer was **wrong as well** — `+seat/offer` wrote
/// `doc.terms.eligible_defenders`, i.e. the ENEMY list.
///
/// `render::lens_for` stays the ONE projection predicate; this is a **command**
/// predicate beside it (cut 9's fold E1(a) shape), and it reuses the very
/// `acts_for` the lens uses, so no second disclosure rule appears. [`standing_of`]
/// asks it for `+seat/accept`, `+crewcall/apply`, `+seat/list` and **again** for
/// `+seat/activate`, so a grant taken before an audience narrowing cannot be
/// driven; every refusal is the byte-identical [`NO_SUCH_SEAT`].
fn may_take_seat(w: &World, who: ObjId, offer: &SeatOffer) -> bool {
    offer
        .audience
        .members
        .iter()
        .any(|p| render::acts_for(w, who, p))
        || may_seat(w, who, offer.scope.unit)
}

// ---- parsing --------------------------------------------------------------

fn parse_operation(text: &str) -> Result<OperationId, CmdError> {
    OperationId::parse(text).ok_or_else(|| CmdError::msg(NO_SUCH_OPERATION))
}

/// `<op>/<offer>` — the coordinates every seat verb after `/offer` takes.
fn parse_seat_ref(text: &str) -> Result<(OperationId, SeatOfferId), CmdError> {
    let (op, id) = text.trim().split_once('/').ok_or_else(no_seat)?;
    let operation = OperationId::parse(op).ok_or_else(no_seat)?;
    let offer = SeatOfferId::parse(id).ok_or_else(no_seat)?;
    Ok((operation, offer))
}

// ---- what a reader is told of a seat (doc 53 unit CL.45b) ------------------

/// How a seat stands for one reader, theirs first. Whose a taken one is stays secret.
#[derive(Copy, Clone, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) enum SeatStanding {
    /// The reader drives it.
    Driving,
    /// The reader took it, and does not drive it.
    Yours,
    /// Nobody has it, or nobody that the server still knows: whoever took it has to accept it
    /// again after a restart, and so may anybody else to whom it is offered.
    Open,
    /// Somebody else has it.
    Taken,
}

impl SeatStanding {
    /// The feed's word.
    pub(crate) const fn word(self) -> &'static str {
        match self {
            SeatStanding::Driving => "driving",
            SeatStanding::Yours => "yours",
            SeatStanding::Open => "open",
            SeatStanding::Taken => "taken",
        }
    }
}

fn is_grant_of(grant: &SeatGrant, offer: &SeatOffer) -> bool {
    grant.operation == offer.operation && grant.offer == offer.id
}

/// How `offer` stands for `who`, or nothing when they may not know of it or nothing can come of
/// it any more: its time is up, its operation is over, or somebody already had it and gave it up.
/// **The seat that they drive stands whatever became of its offer**, since they still have to
/// leave it. `driven` is [`active_grant_of`] them.
fn standing_of(
    w: &World,
    who: ObjId,
    driven: Option<&SeatGrant>,
    offer: &SeatOffer,
) -> Option<SeatStanding> {
    if driven.is_some_and(|grant| is_grant_of(grant, offer)) {
        return Some(SeatStanding::Driving);
    }
    let store = w.module_state::<CampaignStore>()?;
    let doc = store.operation(offer.operation)?;
    if doc.runtime.state.is_terminal()
        || crate::seatstate::has_lapsed(store, offer, &w.world_ic_now())
        || !may_take_seat(w, who, offer)
        || render::lens_by_terms(w, doc, who) == Lens::Hidden
    {
        return None;
    }
    let Some(grant) = store.seat_grant(offer.operation, offer.id) else {
        return Some(SeatStanding::Open);
    };
    let token = grant.driver.0.as_str();
    if grant.state.is_terminal() {
        None
    } else if !crate::seatstate::audit_knows(w, token) {
        Some(SeatStanding::Open)
    } else if crate::seatstate::account_of(w, who)
        .is_some_and(|account| crate::seatstate::audit_is(w, token, account))
    {
        Some(SeatStanding::Yours)
    } else {
        Some(SeatStanding::Taken)
    }
}

/// **The seats that `who` may know of**, or those of `only` one operation: theirs first, then
/// those that are open, each by its number.
pub(crate) fn seats_for(
    w: &World,
    who: ObjId,
    only: Option<OperationId>,
) -> Vec<(&SeatOffer, SeatStanding)> {
    let Some(store) = w.module_state::<CampaignStore>() else {
        return Vec::new();
    };
    let driven = active_grant_of(w, who);
    let mut seats: Vec<(&SeatOffer, SeatStanding)> = store
        .seat_offers()
        .filter(|offer| only.is_none_or(|operation| offer.operation == operation))
        .filter_map(|offer| Some((offer, standing_of(w, who, driven, offer)?)))
        .collect();
    seats.sort_by_key(|(offer, standing)| (*standing, offer.operation, offer.id));
    seats
}

/// The seat `id`, if `who` may know of it. **Existence-hiding**: one that is not offered to them,
/// one that is over and one that never was are one answer.
fn known_seat(w: &World, who: ObjId, operation: OperationId, id: SeatOfferId) -> Option<SeatOffer> {
    let store = w.module_state::<CampaignStore>()?;
    let offer = store.seat_offer(operation, id)?;
    standing_of(w, who, active_grant_of(w, who), offer).map(|_| offer.clone())
}

// ---- +seat ----------------------------------------------------------------

/// The `+seat` primary verb.
pub(crate) fn cmd_seat(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("offer") {
        seat_offer(ctx)
    } else if ctx.switches.has("accept") {
        seat_accept(ctx)
    } else if ctx.switches.has("decline") {
        seat_decline(ctx)
    } else if ctx.switches.has("activate") {
        seat_activate(ctx)
    } else if ctx.switches.has("leave") {
        seat_leave(ctx)
    } else if ctx.switches.has("list") || ctx.args.raw().trim().is_empty() {
        seat_list(ctx)
    } else {
        Err(CmdError::msg(
            "Usage: +seat/offer <op>/<unit>/<station>=<npc>[,<channel>…][,to:<who>][,area:<where>] · \
             +seat/list · \
             +seat/accept <op>/<id> · +seat/decline <op>/<id> · +seat/activate <op>/<id> · \
             +seat/leave",
        ))
    }
}

/// `+seat/offer <op>/<unit>/<station>=<npc>[,<channel>…]` — publish one seat.
fn seat_offer(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().trim().to_owned();
    let rhs = ctx.args.rhs().unwrap_or("").trim().to_owned();
    let mut parts = lhs.splitn(3, '/');
    let operation = parse_operation(parts.next().unwrap_or_default())?;
    let unit_ref = parts.next().unwrap_or_default().trim().to_owned();
    let station = parts.next().unwrap_or_default().trim().to_ascii_lowercase();
    if unit_ref.is_empty() || station.is_empty() || rhs.is_empty() {
        return Err(CmdError::msg(
            "Usage: +seat/offer <op>/<unit>/<station>=<npc>[,<channel>…][,to:<who>][,area:<where>]",
        ));
    }
    let mut fields = rhs.split(',').map(str::trim);
    let npc_ref = fields.next().unwrap_or_default().to_owned();
    // `area:<obj>` is the ONE writer of `SeatScope.permitted_area`. It is inside
    // the hashed consent surface, so it must have a writer AND a reader before
    // it may exist at all (cut 9's fold B13: a hashed field with no writer is a
    // hash-space change waiting for its first one). Its reader is the
    // permitted-area check in `seat_activate`.
    let mut area_ref: Option<String> = None;
    // A1: the explicit narrower call. `to:<who>` names one principal the seat is
    // offered to, beside the operation's own attacking side.
    let mut to_refs: Vec<String> = Vec::new();
    let mut channels: BTreeSet<SmolStr> = BTreeSet::new();
    for field in fields.filter(|c| !c.is_empty()) {
        if let Some(area) = field.strip_prefix("area:") {
            area_ref = Some(area.trim().to_owned());
        } else if let Some(who) = field.strip_prefix("to:") {
            to_refs.push(who.trim().to_owned());
        } else {
            channels.insert(SmolStr::new(field.to_ascii_lowercase()));
        }
    }
    // The operation must exist AND be visible: an invisible one is refused
    // byte-identically to one that never existed.
    let (doc, lens) = render::visible_operation(ctx.w, operation, ctx.actor)
        .ok_or_else(|| CmdError::msg(NO_SUCH_OPERATION))?;
    // HIGH-31: prevent cross-operation seat injection & 32-offer exhaustion by
    // requiring Plan lens, roster authority over the operation, and a non-terminal
    // operation. All authority/membership failures return `no_seat()` so the
    // refusal stays existence-hiding (G3).
    if lens != Lens::Plan
        || !crate::commands::may_roster(ctx.w, ctx.actor, &doc)
        || doc.runtime.state.is_terminal()
    {
        return Err(no_seat());
    }
    let unit = UnitRef(match_object(ctx.w, ctx.actor, &unit_ref).map_err(|_| no_seat())?);
    let npc = UnitRef(match_object(ctx.w, ctx.actor, &npc_ref).map_err(|_| no_seat())?);
    // **Existence-hidden authority** (hazard axis 2) + HIGH-31: the unit must
    // be live, committed to THIS operation (`holds`), and under `may_seat`.
    let unit_live = ctx
        .w
        .get(unit.0)
        .is_some_and(|o| !o.flags.contains(mush_core::Flags::GOING));
    if !unit_live || !doc.runtime.holds(unit) || !may_seat(ctx.w, ctx.actor, unit) {
        return Err(no_seat());
    }
    // HIGH-29: `<npc>` must be a live `ObjKind::Npc` (`!GOING`) that the caller
    // controls or has `may_seat` authority over, preventing player/actor hijack
    // or focus eviction via `+seat/offer`.
    let npc_valid = ctx.w.get(npc.0).is_some_and(|o| {
        o.kind == mush_core::ObjKind::Npc && !o.flags.contains(mush_core::Flags::GOING)
    });
    if !npc_valid || !may_seat(ctx.w, ctx.actor, npc) {
        return Err(no_seat());
    }
    if channels.is_empty() {
        return Err(CmdError::msg(
            "Name at least one control channel the seat may use.",
        ));
    }
    // **A15: a dead seat is never published.** `SeatScope::check` bounds lengths
    // and counts and nothing else, so cut 10 published, consent-hashed and let a
    // driver accept a seat naming a station the unit does not carry or channels
    // it does not publish — discovered only at `+seat/activate`, where the
    // refusal collapses to the existence-hiding line, so the driver could not
    // tell a mis-typed offer from a revoked one. The same clamp
    // `request_seat_activation` applies is run HERE, at publish time, so the
    // consent surface never freezes an unreachable scope.
    let station_channels: BTreeSet<SmolStr> = ctx
        .w
        .module_state::<mush_sim::SpatialState>()
        .and_then(|state| state.stations.get(&unit.0))
        .and_then(|host| mush_sim::StationId::new(&station).and_then(|id| host.stations.get(&id)))
        .map(|spec| {
            spec.channels
                .iter()
                .map(|c| SmolStr::new(c.as_str()))
                .collect()
        })
        .ok_or_else(no_seat)?;
    if channels.intersection(&station_channels).next().is_none() {
        return Err(no_seat());
    }
    let now = ctx.w.world_ic_now();
    let mut expires = now.clone();
    expires.at = now
        .at
        .checked_add(SEAT_OFFER_TTL_SECS)
        .ok_or_else(|| CmdError::msg("That seat cannot be timed on this clock."))?;
    let id = ctx
        .w
        .module_state_mut::<CampaignStore>()
        .and_then(|store| store.mint_seat_offer(operation))
        .ok_or_else(|| {
            CmdError::msg(format!(
                "That operation already carries {MAX_SEAT_OFFERS_PER_OPERATION} seat offers."
            ))
        })?;
    let permitted_area = match area_ref {
        Some(area) => Some(UnitRef(
            match_object(ctx.w, ctx.actor, &area).map_err(|_| no_seat())?,
        )),
        None => None,
    };
    // **A1's corrected writer.** Cut 10 wrote `doc.terms.eligible_defenders`
    // under the comment "visible to exactly the operation's eligible
    // defenders/audience" — the field's declared value was the ENEMY list, and
    // because it was inert the wrongness was invisible. A seat is offered by the
    // operation's own side: its attacker principal, plus whoever `to:<who>`
    // names.
    let mut members: Vec<mush_org::PrincipalId> = vec![doc.terms.attacker.clone()];
    for who in &to_refs {
        let id = match_object(ctx.w, ctx.actor, who).map_err(|_| no_seat())?;
        let principal = mush_org::PrincipalId::Object(id);
        if !members.contains(&principal) {
            members.push(principal);
        }
    }
    if members.len() > mush_economy::MAX_AUDIENCE {
        return Err(CmdError::msg(format!(
            "A seat is offered to at most {} principals.",
            mush_economy::MAX_AUDIENCE
        )));
    }
    let scope = SeatScope {
        unit,
        station: SmolStr::new(&station),
        channels,
        mission_order: SmolStr::new(doc.terms.objective.summary.as_str()),
        roe: SmolStr::new_static("operation"),
        permitted_area,
    };
    let mut offer = SeatOffer {
        id,
        operation,
        // The seat's own audience: the operation's attacking side and whoever
        // `to:<who>` names, and NOBODY else. `may_take_seat` is its reader.
        audience: crate::record::AudienceSpec { members },
        eligibility: EligibilitySpec::default(),
        expires,
        scope,
        revocation: RevocationTerms {
            by_commander: true,
            on_operation_end: true,
        },
        fallback: FallbackSpec { holder: npc },
        consent_hash: [0; 32],
    };
    offer.check().map_err(|e| CmdError::msg(e.to_string()))?;
    offer.consent_hash = seat_consent_hash(&offer);
    if !put_seat_offer(ctx, offer) {
        return Err(CmdError::msg("That seat could not be published."));
    }
    persist_meta(ctx);
    info(
        ctx,
        format!("Published seat {id} on operation {operation}."),
    );
    Ok(())
}

/// `+seat/list` — the viewer's own seats and the offers they may see, with what each asks of
/// them. Shows **nothing** about an operation the viewer is not in the audience of.
///
/// **K8: filter BEFORE bounding.** Cut 10 took a global 256-row prefix in key order and only then
/// asked the lens, so invisible (covert) offers consumed a visible viewer's budget. [`seats_for`]
/// filters, and the bound is on what is shown.
fn seat_list(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let now = ctx.w.world_ic_now().at;
    let lines: Vec<String> = seats_for(ctx.w, ctx.actor, None)
        .into_iter()
        .take(MAX_SEAT_OFFERS_PER_OPERATION * 8)
        .map(|(offer, standing)| seat_lines(ctx.w, now, offer, standing))
        .collect();
    if lines.is_empty() {
        info(ctx, "No seats are offered to you.");
    } else {
        info(ctx, format!("Seats offered to you:\n{}", lines.join("\n")));
    }
    Ok(())
}

/// One seat of the list. Both clients read the first line until units CL.58, so what is new stands
/// in a second one.
fn seat_lines(w: &World, now: i64, offer: &SeatOffer, standing: SeatStanding) -> String {
    let (taken, whose) = match standing {
        SeatStanding::Driving => (" (taken)", "You are driving it"),
        SeatStanding::Yours => (" (taken)", "You took it"),
        SeatStanding::Open => ("", "It is open"),
        SeatStanding::Taken => (" (taken)", "Somebody else has it"),
    };
    let left = offer.expires.at.saturating_sub(now);
    let time = if left > 0 {
        format!(
            "is offered for {} more IC days {} hours",
            left.div_euclid(86_400),
            left.rem_euclid(86_400).div_euclid(3_600)
        )
    } else {
        // It is driven, or the lock of the roster kept it.
        "its offer has run out".to_owned()
    };
    format!(
        "  {} — operation {}, station `{}`{taken}\n    {whose}. It directs {} on {}, and {time}. \
         The order: {}",
        offer.id,
        offer.operation,
        offer.scope.station,
        mush_core::output::display_name(w, offer.fallback.holder.0),
        mush_core::output::display_name(w, offer.scope.unit.0),
        offer.scope.mission_order,
    )
}

// ---- the gates (doc 53 unit CL.45b) ----------------------------------------
//
// What each verb refuses before it acts, for a seat that [`known_seat`] found. The verb asks its
// gate, and so does the panel feed.

/// Whether `who` could accept `offer` now, and the account that the seat would be theirs by.
pub(crate) fn accept_gate(w: &World, who: ObjId, offer: &SeatOffer) -> Result<AccountId, CmdError> {
    if !offer.consent_intact() {
        return Err(CmdError::msg(
            "That seat's terms no longer match what was offered; it cannot be accepted.",
        ));
    }
    // **A9(2): a locked roster is a gate now.** `MusterReport.locked` had no
    // reader anywhere, so C23A/C24A's "an account may materially assist only one
    // side" was enforced nowhere and nothing re-checked after `+muster/lock`.
    roster_gate(w, who, offer)?;
    // **B7: a grant whose token has no audit row** — the state EVERY restart produces, since the
    // log is process-local by design — is accepted again: the token is re-minted and the row
    // re-recorded over it. Doc 53 unit CL.45b: one that was being driven too. Boot gave its
    // station back, and nobody drives it.
    let existing = w
        .module_state::<CampaignStore>()
        .and_then(|store| store.seat_grant(offer.operation, offer.id));
    if existing.is_some_and(|grant| {
        grant.state.is_terminal() || crate::seatstate::audit_knows(w, grant.driver.0.as_str())
    }) {
        return Err(no_seat());
    }
    // The account whose ONE foreground focus this seat will consume. `None` =
    // unknown = refuse, never a default (fail closed).
    let account =
        crate::seatstate::account_of(w, who).ok_or_else(|| CmdError::msg(NO_ACCOUNT_ON_RECORD))?;
    // HIGH-29 defense-in-depth: refuse accepting a seat whose fallback actor is
    // no longer a live NPC.
    if !is_live_npc(w, offer.fallback.holder) {
        return Err(no_seat());
    }
    Ok(account)
}

/// Whether `who` could activate `offer` now, by what they know themselves: that the seat is
/// theirs, its time, and that the roster is open. **That its unit is not where the seat may be
/// driven, or that somebody holds the station, only the act says**: asked for without a word, it
/// would tell when a hidden unit arrives.
pub(crate) fn activate_gate(
    w: &World,
    who: ObjId,
    offer: &SeatOffer,
) -> Result<SeatGrant, CmdError> {
    let grant = w
        .module_state::<CampaignStore>()
        .and_then(|store| store.seat_grant(offer.operation, offer.id))
        .ok_or_else(no_seat)?;
    // Before the next one, or a player whom the lock shuts out is sent to an accept that it
    // refuses too.
    roster_gate(w, who, offer)?;
    // **A grant whose audit row is missing refuses activation** — it never activates
    // un-attributed (R3/R7). It paged staff too, though every restart of the server leaves every
    // grant so and whoever took the seat can mend it themselves.
    if !crate::seatstate::audit_knows(w, grant.driver.0.as_str()) {
        return Err(CmdError::msg(format!(
            "The server no longer knows who took that seat. Accept it again first: \
             `+seat/accept {}/{}`.",
            offer.operation.0, offer.id.0
        )));
    }
    // **A2: attribution is not a boolean.** Cut 10's only check was
    // `audit_knows(token)` — "does ANY row exist" — so account B drove a grant
    // whose one `token -> account` row named account A, and R7/T9's dual
    // actor/account attribution resolved to somebody who was not driving. The
    // row must name the DRIVING account, and a mismatch refuses byte-identically
    // to a seat that never existed. It comes before all that the grant itself says, so that
    // nobody is told of another's.
    let account =
        crate::seatstate::account_of(w, who).ok_or_else(|| CmdError::msg(NO_ACCOUNT_ON_RECORD))?;
    if !crate::seatstate::audit_is(w, grant.driver.0.as_str(), account) {
        return Err(no_seat());
    }
    // A revoked grant can never be re-activated, and an expired one is gone. One that is `Active`
    // can: whoever took it lost their connection for good, came back, and drives nothing.
    if grant.state.is_terminal() {
        return Err(no_seat());
    }
    // **B14: asked of WORLD state, not of the grant document.**
    // `Active` is written only by the 15 s campaign tick, so for up to one whole
    // period a second `+seat/activate` passed every check and re-ran the focus
    // bump — and `cgen` is per UNIT, so each re-run staled every OTHER crew
    // member's captured intents as well as the driver's own.
    if crate::seatstate::proxy_focus_of(w, who)
        .is_some_and(|focus| crate::seatstate::is_drive_of(focus, grant, offer))
    {
        return Err(CmdError::msg("You are already driving that seat."));
    }
    // **A12: "frozen at acceptance" is enforced.** `seat_accept` copies the
    // offer's hash into the grant and cut 10 then checked only
    // `offer.consent_intact()` — the offer's self-consistency, which any re-hash
    // satisfies. The point of the frozen hash is to catch a future edit verb, a
    // held-document repair or a hand-edited `seat_offer:` key.
    if grant.consent_hash != offer.consent_hash
        // HIGH-29 defense-in-depth: a seat grant may only drive a live NPC.
        || !is_live_npc(w, grant.actor)
        || !offer.consent_intact()
    {
        return Err(no_seat());
    }
    Ok(grant.clone())
}

/// The seat that `who` could leave now. `+seat/leave` names none: it is the one they drive.
pub(crate) fn leave_gate(w: &World, who: ObjId) -> Result<(SeatGrant, SeatOffer), CmdError> {
    let grant = active_grant_of(w, who).ok_or_else(|| CmdError::msg("You are driving no seat."))?;
    let offer = w
        .module_state::<CampaignStore>()
        .and_then(|store| store.seat_offer(grant.operation, grant.offer))
        .ok_or_else(no_seat)?;
    custody_gate(w, offer)?;
    Ok((grant.clone(), offer.clone()))
}

/// [`leave_gate`] for the row of `offer`: true in the row of the driven seat alone.
pub(crate) fn leave_this_gate(w: &World, who: ObjId, offer: &SeatOffer) -> Result<(), CmdError> {
    let (grant, _) = leave_gate(w, who)?;
    if !is_grant_of(&grant, offer) {
        return Err(CmdError::msg("You are driving another seat."));
    }
    Ok(())
}

/// **16b cut T.3, admission site 5 of 6** (doc 16 §3.1 "Custody"). A seat on a
/// unit an arena holds is a *cockpit*: the arena authorises every order
/// against a `(unit, channel)` epoch the world publishes, and a third party
/// revoking that seat reaches no arena at all — there is no hook for it, and
/// an arena that never hears about it keeps taking the evicted pilot's queued
/// orders. So the eviction is refused at the door instead, which is the one
/// defence the seam's shape allows.
fn custody_gate(w: &World, offer: &SeatOffer) -> Result<(), CmdError> {
    mush_sim::deployed::refuse_if_custodied(w, offer.scope.unit.0)
        .map_err(|error| CmdError::msg(error.to_string()))
}

fn is_live_npc(w: &World, npc: UnitRef) -> bool {
    w.get(npc.0).is_some_and(|o| {
        o.kind == mush_core::ObjKind::Npc && !o.flags.contains(mush_core::Flags::GOING)
    })
}

/// `+seat/accept <op>/<id>` — **accepting seizes nothing.** The grant is
/// `Dormant`, the driver token is minted, and the audit row is recorded outside
/// the world. A grant whose audit row cannot be stored is refused rather than
/// created un-attributed.
fn seat_accept(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (operation, id) = parse_seat_ref(ctx.args.raw())?;
    // **A1.** The audience is a predicate now, and the refusal is byte-identical
    // to an id that never existed.
    let offer = known_seat(ctx.w, ctx.actor, operation, id).ok_or_else(no_seat)?;
    let account = accept_gate(ctx.w, ctx.actor, &offer)?;
    let actor = offer.fallback.holder;
    let now = ctx.w.world_ic_now();
    // K5: the SEED is the seat's own coordinates; the token itself is minted
    // server-side with a process nonce folded in, so it cannot be inverted from
    // four public coordinates and cannot be forged for a seat one does not hold.
    // A hash failure REFUSES rather than falling back to the coordinates in
    // plaintext.
    let seed = DriverToken::seed(operation, id, actor, &now).ok_or_else(|| {
        CmdError::msg("That seat's driver token could not be minted; the seat was not taken.")
    })?;
    // R3/R7: the row lives OUTSIDE the world. If it cannot be stored, the grant
    // is not created — a seat is never taken un-attributed.
    let Some(token) = crate::seatstate::audit_record(ctx, seed.as_str(), account) else {
        return Err(CmdError::msg(
            "Seat attribution is unavailable on this server; the seat was not taken.",
        ));
    };
    let driver = DriverToken(token);
    let grant = SeatGrant {
        operation,
        offer: id,
        actor,
        driver: driver.clone(),
        accepted_at: now,
        consent_hash: offer.consent_hash,
        state: GrantState::Dormant,
    };
    if !put_seat_grant(ctx, grant) {
        return Err(CmdError::msg("That seat could not be taken."));
    }
    info(
        ctx,
        format!(
            "You accept seat {id} on operation {operation}. It is dormant: \
             `+seat/activate {operation}/{id}` when you are ready to drive it."
        ),
    );
    Ok(())
}

/// `+seat/decline <op>/<id>` — **leaves no trace a third party can read.** No
/// document is written at all, so there is nothing for a projection to leak.
fn seat_decline(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (operation, id) = parse_seat_ref(ctx.args.raw())?;
    // P2-MOD-81: the same question as `seat_accept`'s, byte-identical, closing the seat-offer
    // existence oracle.
    known_seat(ctx.w, ctx.actor, operation, id).ok_or_else(no_seat)?;
    info(ctx, format!("You decline seat {id}."));
    Ok(())
}

/// Whether the operation's latest muster locked its roster (fold A9(2):
/// `MusterReport.locked` had no reader anywhere in production).
pub(crate) fn roster_locked(w: &World, operation: OperationId) -> bool {
    w.module_state::<CampaignStore>()
        .and_then(|store| store.latest_muster(operation))
        .is_some_and(|report| report.locked)
}

/// What a locked roster refuses: every seat but one that was driven when it was locked and that
/// nobody gave up since. **Whoever drove that one takes it up again** after a restart of the server
/// or a lost connection. After a restart nobody knows who they were, so what the lock made sure of
/// is asked again: that their account has no other station on the roster, and no other of the seats
/// that were driven, or the first one to come back could take them all.
fn roster_gate(w: &World, who: ObjId, offer: &SeatOffer) -> Result<(), CmdError> {
    let Some(store) = w.module_state::<CampaignStore>() else {
        return Ok(());
    };
    let Some(kept) = crate::seatstate::kept_seats(store, offer.operation) else {
        return Ok(());
    };
    if !kept.iter().any(|grant| is_grant_of(grant, offer)) {
        return Err(CmdError::msg(
            "That operation's roster is locked; no further seat can be taken on it.",
        ));
    }
    let has_another_seat = crate::seatstate::account_of(w, who).is_some_and(|account| {
        kept.iter().any(|grant| {
            !is_grant_of(grant, offer)
                && crate::seatstate::audit_is(w, grant.driver.0.as_str(), account)
        })
    });
    if has_another_seat || crate::seatstate::has_a_station(w, offer.operation, who) {
        return Err(CmdError::msg(
            "That operation's roster is locked, and your account has another station on it.",
        ));
    }
    Ok(())
}

/// `+seat/activate <op>/<id>` — the K6 gate, then `mush-sim`.
fn seat_activate(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (operation, id) = parse_seat_ref(ctx.args.raw())?;
    // **A1, asked a SECOND time**: a grant taken before an audience narrowing
    // cannot be driven after it.
    let offer = known_seat(ctx.w, ctx.actor, operation, id).ok_or_else(no_seat)?;
    let grant = activate_gate(ctx.w, ctx.actor, &offer)?;
    let channels: BTreeSet<ChannelId> = offer
        .scope
        .channels
        .iter()
        .filter_map(|c| ChannelId::new(c.as_str()))
        .collect();
    if channels.is_empty() {
        return Err(no_seat());
    }
    // **K6 gate leg (2), cut 10's OWN policy check** (08j S1): no channel in the
    // seat's set is under a live lease held by anyone but the grant's own
    // fallback. The kernel's `checked_request_handoff` never asks — requesting
    // over a live lease is its ordinary path — so this refusal is ours, and it
    // names the station and nothing else about the holder.
    //
    // **E5/B5: an unknown answer is not a vacancy.** The mirror the seam reads is
    // refreshed only from `mush-sim`'s own Coarse fire and the `Disconnected`
    // hook, so between boot and the first fire it is empty AND self-declared
    // incomplete — while `control_leases` is durable K state that survived the
    // reboot. Cut 10 never consulted `is_complete()` (which had zero production
    // callers tree-wide), so leg (2) read ignorance as "nobody holds this".
    // (A world-state READ of a published type, exactly as `FocusState` and
    // `SpatialState` are read — not a third seam: `e7c10_p5` pins that
    // `mush-campaign` CALLS only `request_seat_activation` and
    // `channel_lease_holder`.)
    if !ctx
        .w
        .module_state::<mush_sim::ControlLeaseView>()
        .is_some_and(mush_sim::ControlLeaseView::is_complete)
    {
        return Err(CmdError::msg(
            "That unit's control state is still being read; try again in a moment.",
        ));
    }
    let permitted = [
        mush_core::PrincipalId::Object {
            id: offer.fallback.holder.0,
        },
        mush_core::PrincipalId::Object { id: grant.actor.0 },
    ];
    for channel in &channels {
        if let Some(holder) = mush_sim::channel_lease_holder(ctx.w, offer.scope.unit.0, channel)
            && !permitted.contains(&holder)
        {
            return Err(CmdError::msg(format!(
                "`{}` on that unit is under another controller's lease.",
                offer.scope.station
            )));
        }
    }
    // **T11's area arm.** A seat declared for one area does not activate outside
    // it: the check is against the unit's own PROJECTED location — what a
    // bystander would see it in — never a record the seat could carry with it.
    //
    // **K7: it is not an oracle.** Cut 10 answered with a DISTINCT refusal
    // ("That seat is not authorized where its unit currently is."), and a
    // grant-holder may retry freely with nothing rate-limiting them — so polling
    // turned the refusal into a boolean "is the unit at `<area>` yet" that
    // flipped at the instant of arrival: a fogged-position bit about a unit the
    // driver may not otherwise perceive. The refusal is now byte-identical to
    // [`NO_SUCH_SEAT`], so a poller learns the same thing from an area mismatch,
    // a revoked seat and an id that never existed: nothing.
    if let Some(area) = offer.scope.permitted_area
        && ctx.w.get(offer.scope.unit.0).and_then(|o| o.location) != Some(area.0)
    {
        return Err(no_seat());
    }
    let station = mush_sim::StationId::new(offer.scope.station.as_str()).ok_or_else(no_seat)?;
    // ---- E7c11 independent verify fold, D5 (T11's "assumption of another
    // station", on the activation path) ----
    // The B14 short-circuit above fires only for the SAME `(unit, station)`; a
    // proxy focus on a **different** seat fell straight through, and
    // `FocusState::claim` displaced the incumbent. The mechanical half was sound
    // — `seat::activate` clears the displaced seat's narrowing — but the
    // campaign half was never told: grant 1 stayed non-terminal with a live
    // `SeatAudit` row, `active_grant_of` resolved only grant 2, and on a
    // single-channel unit the tick promoted grant 1 to `Active { epoch }` with
    // nobody driving it, after which the epoch comparison answered `no_seat()`
    // for ever and staff `@seat/revoke` was the only exit.
    //
    // The incumbent is stood down through the ONE seam (`stand_down` ->
    // `request_seat_activation(Revoke)`), which revokes grant 1, forgets its
    // audit row and clears its narrowing, before the new activation. It is the
    // last fallible step before the activation itself, so a refusal above leaves
    // the incumbent untouched; the two submissions it can stage are keyed on two
    // different NPCs, so cut 2's one-submit-per-actor rule (C4) still holds.
    // If the stand-down itself refuses, grant 2 is left untaken and grant 1 is
    // NAMED — a seat is never displaced silently.
    if let Some(previous) = active_grant_of(ctx.w, ctx.actor).cloned()
        && !(previous.operation == operation && previous.offer == id)
    {
        let previous_offer = ctx
            .w
            .module_state::<CampaignStore>()
            .and_then(|store| store.seat_offer(previous.operation, previous.offer))
            .cloned()
            .ok_or_else(no_seat)?;
        stand_down(ctx, &previous, &previous_offer).map_err(|_| {
            CmdError::msg(format!(
                "You are already driving seat {}/{}; +seat/leave it before taking another.",
                previous.operation.0, previous.offer.0
            ))
        })?;
        // That seat is gone, whatever becomes of the next one.
        ctx.out.pin_deferred();
    }
    let ticket = mush_sim::request_seat_activation(
        ctx,
        &SeatRequest::Activate {
            unit: offer.scope.unit.0,
            station,
            npc: grant.actor.0,
            granted: channels,
            fallback: Some(offer.fallback.holder.0),
        },
    )
    .map_err(render_seat_error)?;
    // The focus is `mush-sim`'s, and no record of this crate is written until its tick.
    crate::panel::mark_seats_of(ctx.w, ctx.actor);
    info(
        ctx,
        format!(
            "You take seat {id}: you now direct {} at `{}`. Your own character stays where \
             it is and cannot act. ({} channel(s) granted.)",
            mush_core::output::display_name(ctx.w, grant.actor.0),
            offer.scope.station,
            ticket.channels.len()
        ),
    );
    Ok(())
}

/// `+seat/leave` — relinquish the driven seat. **Restores AI control and does
/// not move the character.**
fn seat_leave(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (grant, offer) = leave_gate(ctx.w, ctx.actor)?;
    stand_down(ctx, &grant, &offer)?;
    info(
        ctx,
        "You leave the seat; its declared controller takes it back.",
    );
    Ok(())
}

/// The grant whose NPC this account is currently driving, if any.
///
/// **A5.** Cut 10 resolved the caller's proxy focus to `(unit, station)` and then
/// took the FIRST non-terminal grant on that station in `(operation, offer)` key
/// order, never comparing the driver token to the caller — so `+seat/leave`
/// revoked another player's grant and forgot *their* audit row, while the
/// leaver's own grant stayed re-activatable. The grant is resolved through the
/// audit seam now: it must be the caller's OWN.
fn active_grant_of(w: &World, who: ObjId) -> Option<&SeatGrant> {
    let focus = crate::seatstate::proxy_focus_of(w, who)?;
    let store = w.module_state::<CampaignStore>()?;
    store.seat_grants().find(|grant| {
        !grant.state.is_terminal()
            && store
                .seat_offer(grant.operation, grant.offer)
                .is_some_and(|offer| crate::seatstate::is_drive_of(focus, grant, offer))
            && crate::seatstate::audit_is(w, grant.driver.0.as_str(), focus.account)
    })
}

/// The shared stand-down: `mush-sim` clears the narrowing, bumps the epoch and
/// fires the declared fallback at a safe boundary; the grant becomes terminal
/// and its audit row is forgotten. Of a seat that was only accepted there is nothing to clear, and
/// its NPC may be anywhere, or directed by another seat.
fn stand_down(ctx: &mut Ctx<'_>, grant: &SeatGrant, offer: &SeatOffer) -> Result<(), CmdError> {
    let seats = crate::panel::seats_read(ctx.w, grant.operation);
    if crate::seatstate::seat_is_live(ctx.w, grant) {
        custody_gate(ctx.w, offer)?;
        let station = mush_sim::StationId::new(offer.scope.station.as_str()).ok_or_else(no_seat)?;
        mush_sim::request_seat_activation(
            ctx,
            &SeatRequest::Revoke {
                unit: offer.scope.unit.0,
                station,
                npc: grant.actor.0,
            },
        )
        .map_err(render_seat_error)?;
    }
    let mut done = grant.clone();
    done.state = GrantState::Revoked;
    crate::seatstate::audit_forget(ctx, done.driver.0.as_str());
    put_seat_grant_since(ctx, done, &seats);
    Ok(())
}

fn render_seat_error(error: SeatError) -> CmdError {
    match error {
        // Leg (1): a live human operator is never evicted, and the refusal names
        // the station and nothing else about the holder.
        SeatError::StationHeld => CmdError::msg(
            "That station is held by another controller; seats are never taken by force.",
        ),
        SeatError::ChannelLeased { channel } => CmdError::msg(format!(
            "`{channel}` on that unit is under another controller's lease."
        )),
        SeatError::UnmappedAccount => CmdError::msg(NO_ACCOUNT_ON_RECORD),
        SeatError::OutOfReach => {
            CmdError::msg("That seat's console cannot be reached from where its crew stands.")
        }
        SeatError::CounterExhausted => CmdError::msg(
            "That unit's control generation is exhausted; staff must repair it before it can be \
             crewed.",
        ),
        // B5/E5(a): distinct, but neutral — it names no holder and no station.
        SeatError::ControlUnknown => {
            CmdError::msg("That unit's control state is still being read; try again in a moment.")
        }
        // Everything else collapses to the one existence-hiding line.
        SeatError::NoSuchStation
        | SeatError::NoChannel
        | SeatError::TooManyChannels
        | SeatError::NotSeated
        | SeatError::Unavailable => CmdError::msg(NO_SUCH_SEAT),
    }
}

// ---- @seat ----------------------------------------------------------------

/// The `@seat` primary verb (staff and the offering commander).
pub(crate) fn cmd_seat_staff(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("revoke") {
        seat_revoke(ctx)
    } else if ctx.switches.has("audit") {
        seat_audit(ctx)
    } else {
        Err(CmdError::msg(
            "Usage: @seat/revoke <op>/<id> · @seat/audit <op>/<id>[=<character>] (staff)",
        ))
    }
}

/// `@seat/revoke <op>/<id>` — bump the epoch **immediately** so every queued
/// intent under the old grant fails stale, clear the narrowing, and return the
/// seat to its declared fallback **at a safe boundary**.
fn seat_revoke(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let (operation, id) = parse_seat_ref(ctx.args.raw())?;
    // By the terms, as [`standing_of`] asks: a seat is known by its offer before the notice is given.
    let offer = ctx
        .w
        .module_state::<CampaignStore>()
        .filter(|store| {
            store
                .operation(operation)
                .is_some_and(|doc| render::lens_by_terms(ctx.w, doc, ctx.actor) != Lens::Hidden)
        })
        .and_then(|store| store.seat_offer(operation, id))
        .cloned()
        .ok_or_else(no_seat)?;
    if !may_seat(ctx.w, ctx.actor, offer.scope.unit) {
        return Err(no_seat());
    }
    let grant = ctx
        .w
        .module_state::<CampaignStore>()
        .and_then(|store| store.seat_grant(operation, id))
        .cloned()
        .ok_or_else(no_seat)?;
    if grant.state.is_terminal() {
        return Err(no_seat());
    }
    stand_down(ctx, &grant, &offer)?;
    info(ctx, format!("Seat {id} is revoked."));
    Ok(())
}

/// `@seat/audit <op>/<id>[=<character>]` (staff, read-only) — cut 5's
/// `@identity/audit` shape, and **no token is ever typed by hand or printed**.
///
/// **K6.** Cut 10's verb took a raw token and answered `audit_knows`, a boolean
/// — while no render, page, log or journal anywhere printed a token, so a
/// staffer investigating a proxy seat had neither an input to the verb nor an
/// answer from it, and `SeatAudit::account_for` (documented "staff only, and
/// never rendered ... exactly one staff verb resolves it") had **no production
/// caller at all**. The verb now names the seat by its own public coordinates
/// and answers SAME / DIFFERENT / UNKNOWN about a character, through
/// `account_for`, printing no id on any arm.
fn seat_audit(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if !is_staff(ctx.w, ctx.actor) {
        return Err(deny());
    }
    let lhs = ctx.args.lhs().trim().to_owned();
    let rhs = ctx.args.rhs().unwrap_or("").trim().to_owned();
    if lhs.is_empty() {
        return Err(CmdError::msg(
            "Usage: @seat/audit <op>/<id>[=<character>] (staff)",
        ));
    }
    let (operation, id) = parse_seat_ref(&lhs)?;
    let grant = ctx
        .w
        .module_state::<CampaignStore>()
        .and_then(|store| store.seat_grant(operation, id))
        .cloned()
        .ok_or_else(no_seat)?;
    if rhs.is_empty() {
        let known = crate::seatstate::audit_knows(ctx.w, grant.driver.0.as_str());
        info(
            ctx,
            if known {
                "That seat is attributed to a known account."
            } else {
                "That seat has no attribution row."
            },
        );
        return Ok(());
    }
    let who = match_object(ctx.w, ctx.actor, &rhs).map_err(|_| no_seat())?;
    let verdict = crate::seatstate::audit_verdict(ctx.w, grant.driver.0.as_str(), who);
    let name = mush_core::output::display_name(ctx.w, who);
    info(
        ctx,
        match verdict {
            crate::seatstate::AuditVerdict::Same => {
                format!("SAME: that seat is driven from {name}'s account.")
            }
            crate::seatstate::AuditVerdict::Different => {
                format!("DIFFERENT: that seat is not driven from {name}'s account.")
            }
            crate::seatstate::AuditVerdict::Unknown => {
                "UNKNOWN: that seat has no attribution row on this server.".to_owned()
            }
        },
    );
    Ok(())
}

// ---- +muster --------------------------------------------------------------

/// The operation whose muster `who` may read: one whose plan they read. Else nothing, and a hidden
/// one and one that never was are the same nothing.
pub(crate) fn mustered(w: &World, who: ObjId, operation: OperationId) -> Option<&OperationDoc> {
    w.module_state::<CampaignStore>()?
        .operation(operation)
        .filter(|doc| render::lens_for(w, doc, who) == Lens::Plan)
}

/// **K2 / decision E2(a): the units of `doc` that `who` may actually command**, which are all that
/// a muster shows them.
///
/// `lens_for` grants `Lens::Plan` to staff, to the attacker, to ANY named side
/// principal — i.e. the declared defender — and to any committed unit's
/// controller, because those are the parties entitled to *see* the plan. Cut
/// 10 used that lens as the entire gate on a render that walks BOTH sides'
/// participants, calls `places_of`/`seat_holder` on each and classifies each
/// slot from `ActiveFocus.proxy` — so `+muster` handed a named defender the
/// attacker's station-by-station manning (which ships are on a skeleton crew,
/// which stations are empty) at the same lens where `render::render`
/// deliberately publishes only `Participants: N of M` and names no unit.
pub(crate) fn mustered_units(w: &World, who: ObjId, doc: &OperationDoc) -> Vec<UnitRef> {
    let units = doc.runtime.participants.iter().map(|p| p.unit);
    units.filter(|unit| may_seat(w, who, *unit)).collect()
}

/// Whether `+muster/lock` is open to `who`. **Not whether two seats are one account's**: that only
/// the act says, or the flag would tell who plays whom.
///
/// The write gate (cut 9's fold C1, P2-MOD-59): the lock permanently freezes the operation's
/// roster and evaluates OOC account distinctness across it, so it requires operation-level roster
/// authority (`may_roster`: the issuer or staff) on a non-terminal operation, never merely control
/// of a single committed unit. Nor may a commander query cross-unit OOC account distinctness over
/// units outside their own command.
pub(crate) fn lock_gate(w: &World, who: ObjId, doc: &OperationDoc) -> Result<(), CmdError> {
    if !crate::commands::may_roster(w, who, doc) || doc.runtime.state.is_terminal() {
        return Err(CmdError::msg(NO_SUCH_OPERATION));
    }
    // A second one would count the seats that are driven then, and after a restart that shuts out
    // every driver who has not come back yet.
    if roster_locked(w, doc.id()) {
        return Err(CmdError::msg("That operation's roster is already locked."));
    }
    if mustered_units(w, who, doc).len() < doc.runtime.participants.len() {
        return Err(CmdError::msg(
            "Cannot lock a roster containing units outside your command; ask staff to lock \
             the full roster.",
        ));
    }
    Ok(())
}

/// The `+muster` primary verb.
pub(crate) fn cmd_muster(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lock = ctx.switches.has("lock");
    let operation = parse_operation(ctx.args.raw())?;
    let doc = mustered(ctx.w, ctx.actor, operation)
        .cloned()
        .ok_or_else(|| CmdError::msg(NO_SUCH_OPERATION))?;
    if lock {
        lock_gate(ctx.w, ctx.actor, &doc)?;
    }
    // Both the record and the render are of the units that this caller commands: only then may it
    // carry the `HumanDirectedNpc` bit, the skeleton-crew tell. A lock is of the whole roster,
    // because its gate wants all of it under their command.
    let units = mustered_units(ctx.w, ctx.actor, &doc);
    let report = crate::seatstate::take_muster(ctx.w, &doc, &units, lock);
    let lines: Vec<String> = report
        .slots
        .iter()
        .map(|slot| {
            format!(
                "  {} `{}` — {}",
                mush_core::output::display_name(ctx.w, slot.unit.0),
                slot.station,
                match slot.fill {
                    SlotFill::Player => "a player character",
                    SlotFill::HumanDirectedNpc => "a human-directed NPC",
                    SlotFill::AiNpc => "an AI-controlled NPC",
                    SlotFill::Automation => "automation",
                    SlotFill::Vacant => "VACANT",
                }
            )
        })
        .collect();
    let vacancies = report.vacancies();
    let locked = if lock {
        // **Roster lock stores only the VERDICT** (Q11A/R3): the account id never
        // enters this or any other record, and an oracle answering `None` fails
        // closed — the lock is refused, the operation is untouched.
        match report.accounts_distinct {
            Some(true) => {}
            Some(false) => {
                return Err(CmdError::msg(
                    "Two of this roster's human-directed slots resolve to one account; a single \
                     account may materially assist only one side.",
                ));
            }
            None => {
                return Err(CmdError::msg(
                    "The account oracle cannot answer for this roster; the lock is refused.",
                ));
            }
        }
        if !put_muster(ctx, report) {
            return Err(CmdError::msg("That muster could not be recorded."));
        }
        persist_meta(ctx);
        true
    } else {
        // HIGH-32: unswitched `+muster <op>` is strictly read-only — it never
        // writes a muster report and never clears an existing `+muster/lock`.
        roster_locked(ctx.w, operation)
    };
    info(
        ctx,
        format!(
            "Muster for operation {operation}{}:\n{}\n{vacancies} vacancy(ies) — the operation \
             stands.",
            if locked { " (roster locked)" } else { "" },
            if units.is_empty() {
                "  (no committed units)".to_owned()
            } else if lines.is_empty() {
                "  (your units have no station yet)".to_owned()
            } else {
                lines.join("\n")
            }
        ),
    );
    Ok(())
}

// ---- +crewcall ------------------------------------------------------------

/// `+crewcall/list` · `+crewcall/apply <op>/<id>` — the player-facing half of the
/// seat market. `apply` is `+seat/accept` under the name the crew call uses.
pub(crate) fn cmd_crewcall(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("apply") {
        seat_accept(ctx)
    } else {
        seat_list(ctx)
    }
}

// ---- @crew ----------------------------------------------------------------

/// The `@crew` primary verb.
pub(crate) fn cmd_crew(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    if ctx.switches.has("assign") {
        crew_assign(ctx)
    } else if ctx.switches.has("readiness") {
        crew_readiness(ctx)
    } else if ctx.switches.has("complement") || ctx.args.raw().trim().is_empty() {
        crew_complement(ctx)
    } else {
        Err(CmdError::msg(
            "Usage: @crew/assign <unit>/<station>=<who> · @crew/complement <unit> · \
             @crew/readiness <unit>[=<0-100>]",
        ))
    }
}

fn resolve_unit(ctx: &Ctx<'_>, text: &str) -> Result<UnitRef, CmdError> {
    match_object(ctx.w, ctx.actor, text.trim())
        .map(UnitRef)
        .map_err(|_| CmdError::msg(NO_SUCH_CREW))
}

/// `@crew/assign <unit>/<station>=<who>` — record a named crew position on the
/// aggregate complement. **The named half IS cut 5's billets**; this is the
/// aggregate's own index and takes no part in authority.
fn crew_assign(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let lhs = ctx.args.lhs().trim().to_owned();
    let rhs = ctx.args.rhs().unwrap_or("").trim().to_owned();
    let (unit_ref, station) = lhs
        .split_once('/')
        .ok_or_else(|| CmdError::msg("Usage: @crew/assign <unit>/<station>=<who>"))?;
    let unit = resolve_unit(ctx, unit_ref)?;
    if !may_seat(ctx.w, ctx.actor, unit) {
        return Err(CmdError::msg(NO_SUCH_CREW));
    }
    let who = resolve_unit(ctx, &rhs)?;
    let station = SmolStr::new(station.trim().to_ascii_lowercase());
    if station.is_empty() {
        return Err(CmdError::msg(NO_SUCH_CREW));
    }
    let mut crew = ctx
        .w
        .module_state::<CampaignStore>()
        .and_then(|store| store.crew(unit))
        .cloned()
        .unwrap_or_else(|| CrewComplement::new(unit));
    if !crew.named.contains_key(&station) && crew.named.len() >= MAX_CREW_NAMED {
        return Err(CmdError::msg(format!(
            "That crew already names {MAX_CREW_NAMED} positions."
        )));
    }
    crew.named.insert(station.clone(), who);
    if !put_crew(ctx, crew) {
        return Err(CmdError::msg(NO_SUCH_CREW));
    }
    info(
        ctx,
        format!(
            "{} is now the named crew for `{station}`.",
            mush_core::output::display_name(ctx.w, who.0)
        ),
    );
    Ok(())
}

/// `@crew/complement <unit>` — the aggregate. Names no unit location and no
/// account.
fn crew_complement(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let unit = resolve_unit(ctx, ctx.args.lhs())?;
    if !may_seat(ctx.w, ctx.actor, unit) {
        return Err(CmdError::msg(NO_SUCH_CREW));
    }
    let crew = ctx
        .w
        .module_state::<CampaignStore>()
        .and_then(|store| store.crew(unit))
        .cloned()
        .unwrap_or_else(|| CrewComplement::new(unit));
    let named: Vec<String> = crew
        .named
        .iter()
        .map(|(station, who)| {
            format!(
                "  `{station}` — {}",
                mush_core::output::display_name(ctx.w, who.0)
            )
        })
        .collect();
    info(
        ctx,
        format!(
            "Complement of {}: readiness {}, capacity {}, morale {}{}{}",
            mush_core::output::display_name(ctx.w, unit.0),
            crew.readiness,
            crew.capacity,
            crew.morale,
            if crew.obligation.is_some() {
                " (readiness obligation live)"
            } else {
                ""
            },
            if named.is_empty() {
                String::new()
            } else {
                format!("\n{}", named.join("\n"))
            }
        ),
    );
    Ok(())
}

/// `@crew/readiness <unit>[=<0-100>]` — read or set readiness, and start the
/// periodic readiness obligation from the **command** (a provider has no world
/// and cannot post — cut 4's deviation (a)).
fn crew_readiness(ctx: &mut Ctx<'_>) -> Result<(), CmdError> {
    let unit = resolve_unit(ctx, ctx.args.lhs())?;
    if !may_seat(ctx.w, ctx.actor, unit) {
        return Err(CmdError::msg(NO_SUCH_CREW));
    }
    let rhs = ctx.args.rhs().unwrap_or("").trim().to_owned();
    let mut crew = ctx
        .w
        .module_state::<CampaignStore>()
        .and_then(|store| store.crew(unit))
        .cloned()
        .unwrap_or_else(|| CrewComplement::new(unit));
    if !rhs.is_empty() {
        let value: u8 = rhs
            .parse()
            .ok()
            .filter(|v| *v <= 100)
            .ok_or_else(|| CmdError::msg("Readiness is 0-100."))?;
        crew.readiness = value;
        if !put_crew(ctx, crew.clone()) {
            return Err(CmdError::msg(NO_SUCH_CREW));
        }
    }
    info(
        ctx,
        format!(
            "{}: readiness {}.",
            mush_core::output::display_name(ctx.w, unit.0),
            crew.readiness
        ),
    );
    Ok(())
}

// ---- registration ---------------------------------------------------------

/// Register cut 10's five primary verbs in two classified groups. **K8.5:
/// `classify_commands` before the first `reg.command` of each group, and
/// `LegacyPostImage` restored last.**
pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    // Group A — the two verbs that reach K6's lease (cut 5's `@station`
    // precedent: an ingress onto a migrated authoritative action publishes
    // `Authoritative`, whoever stages it).
    reg.classify_commands(CommandCompatibility::Authoritative);
    reg.command(
        CommandSpec {
            name: "+seat".into(),
            switches: vec![
                "offer".into(),
                "list".into(),
                "accept".into(),
                "decline".into(),
                "activate".into(),
                "leave".into(),
            ],
            shape: ArgShape::EqPair,
            help: "+seat/offer <op>/<unit>/<station>=<npc>[,<channel>…][,to:<who>] · +seat/list · \
                   +seat/accept <op>/<id> · +seat/decline <op>/<id> · +seat/activate <op>/<id> · \
                   +seat/leave — proxy seats. Accepting seizes nothing; activating consumes your \
                   one foreground focus and leaves your own character present, vulnerable and \
                   unable to act."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_seat),
    )?;
    reg.command(
        CommandSpec {
            name: "@seat".into(),
            switches: vec!["revoke".into(), "audit".into()],
            shape: ArgShape::EqPair,
            help: "@seat/revoke <op>/<id> · @seat/audit <op>/<id>[=<character>] (staff) — end a \
                   proxy seat at a safe boundary, or ask whether a seat is driven from a \
                   character's own account. The audit verb prints no account and no token."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_seat_staff),
    )?;
    // Group B — the exempt workflow documents. Restored last, so the module ends
    // in the class its own records ride.
    reg.classify_commands(CommandCompatibility::LegacyPostImage);
    reg.command(
        CommandSpec {
            name: "+crewcall".into(),
            switches: vec!["list".into(), "apply".into()],
            shape: ArgShape::EqPair,
            help: "+crewcall/list · +crewcall/apply <op>/<id> — the open seats and how to take \
                   one."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_crewcall),
    )?;
    reg.command(
        CommandSpec {
            name: "+muster".into(),
            switches: vec!["lock".into()],
            shape: ArgShape::EqPair,
            help: "+muster <op> · +muster/lock <op> — who is actually crewing an operation. A \
                   vacancy reduces discretion; it never cancels a valid operation."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_muster),
    )?;
    reg.command(
        CommandSpec {
            name: "@crew".into(),
            switches: vec!["assign".into(), "complement".into(), "readiness".into()],
            shape: ArgShape::EqPair,
            help: "@crew/assign <unit>/<station>=<who> · @crew/complement <unit> · \
                   @crew/readiness <unit>[=<0-100>] — the aggregate complement beside the \
                   billets. The named half IS the billets; this is readiness, capacity and \
                   morale."
                .into(),
            ..CommandSpec::default()
        },
        Arc::new(cmd_crew),
    )?;
    Ok(())
}
