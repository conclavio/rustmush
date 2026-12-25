//! **The `campaign` feed** (doc 53c §3.16, units CL.45a and b): the declared operations that
//! `@op/list` shows the reader, what `@op/full` tells them of each, and what `@op` would let them do
//! with it; the seats of `+seat/list`; and the muster of one operation, as `+muster` has it.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`, which
//! [`mush_core::panel_wire`] keeps.
//!
//! ## Who reads what
//!
//! [`lens_for`] decides, as it does for the command:
//!
//! - **Whoever may only read the notice** reads it from the activation on, and gets the number and the
//!   three times. Who declared it is
//!   null, unless the operation is public or its terms say so: who comes for them is what a
//!   defender must not get for free. That it has begun, ended or was called off is not in the row
//!   either, and no hint tells of it.
//! - **Whoever may read the plan** gets the rest, and the names of those units that they command.
//! - **`terms`** is for whoever may set them: the declarer and staff.
//! - **A seat** is for those to whom it is offered ([`seats_for`]). They read what they are asked to
//!   consent to, and never whose a taken seat is.
//! - **The muster** is for whoever may read the plan, and has the units that they command.
//!
//! [`mark_changed`] and [`mark_seats`] tell a reader to ask again. They compare the rows that the
//! reader gets, so a hint says nothing that the row does not. The muster has none, because
//! `mush-sim` tells nobody who sits at a station.

use std::cmp::Reverse;
use std::collections::BTreeMap;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::panel_wire::{
    FeedFrame, NO_CAP, Sections, capped, decode_closed_params, gated, merged, panel_reply,
};
use mush_core::{
    CmdError, HookReadContext, ObjId, ObjKind, OfferBody, OfferEnd, OfferVerb, PanelOffer,
    PanelSectionHandle, QueryHandler, World,
};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::commands::{
    activate_gate, amend_gate, concede_gate, declare_gate, fund_gate, join_gate, may_amend,
    may_commit_unit, objective_word, resolve_gate, room_for_a_unit, visibility_word,
    withdraw_any_gate,
};
use crate::ids::OperationId;
use crate::record::{Bond, Consequence, OperationDoc, OperationState};
use crate::render::{Lens, announces_issuer, bond_amount_text, is_in_audience, is_staff, lens_for};
use crate::seat::SeatOffer;
use crate::seatcmd::{
    self, SeatStanding, accept_gate, leave_this_gate, lock_gate, mustered, mustered_units,
    roster_locked, seats_for,
};
use crate::seatstate::{places_of, take_muster};
use crate::store::{CampaignStore, MAX_OPERATIONS_PER_ISSUER};

/// The feed's name, for a client to ask by.
pub const CAMPAIGN_FEED: &str = "campaign";

const SCHEMA_VERSION: u32 = 1;
const OPERATIONS: &str = "operations";
const SEATS: &str = "seats";
const MUSTER: &str = "muster";
/// The sections a client may ask for by name.
const SECTIONS: [&str; 3] = [OPERATIONS, SEATS, MUSTER];

/// The count behind `panel.changed`. A state slot of its own, because boot replaces the
/// [`CampaignStore`] whole.
#[derive(Clone, Debug)]
struct Counts {
    operations: PanelSectionHandle,
    seats: PanelSectionHandle,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct CampaignParams {
    #[serde(default)]
    sections: Sections,
    /// Whose muster is asked for.
    #[serde(default)]
    operation: Option<u64>,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        operations: reg.panel_section("campaign/operations")?,
        seats: reg.panel_section("campaign/seats")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(CAMPAIGN_FEED)?);
    reg.query_handler(CAMPAIGN_FEED, Arc::new(CampaignQuery))?;
    reg.panel_offers(open_seats);
    reg.state(counts);
    Ok(())
}

struct CampaignQuery;

impl QueryHandler for CampaignQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid campaign query.";
        let CampaignParams {
            sections,
            operation,
        } = decode_closed_params(w, actor, params, BAD_QUERY)?;
        sections.check(&SECTIONS, BAD_QUERY)?;
        let store = w
            .module_state::<CampaignStore>()
            .ok_or_else(|| RichText::plain("The campaign system is not running."))?;
        let mut frame = FeedFrame::open(w, actor, CAMPAIGN_FEED, SCHEMA_VERSION, &sections);
        let declare_blocked = blocked(declare_gate(w, actor));
        frame.put("can_declare", json!(declare_blocked.is_none()));
        frame.put("declare_blocked_text", json!(declare_blocked));
        let live = store.live_operations_for(&PrincipalId::Object(actor));
        frame.put("live_count", json!(live));
        // The limit is not for staff.
        let max_live = (!is_staff(w, actor)).then_some(MAX_OPERATIONS_PER_ISSUER);
        frame.put("max_live", json!(max_live));
        frame.section(OPERATIONS, || operations(w, store, actor));
        frame.section(SEATS, || seats(w, actor));
        frame.section(MUSTER, || muster(w, actor, operation.map(OperationId)));
        let data = frame.finish();
        panel_reply(CAMPAIGN_FEED, params, data, "Campaign payload too large.")
    }
}

// ---------------------------------------------------------------------------
// The sections
// ---------------------------------------------------------------------------

/// The reader's own first, then those whose plan they read, then the notices. What is over comes
/// last in each. A notice does not say whether it is, so there the end of the window decides, or
/// the order would tell.
fn operations(w: &World, store: &CampaignStore, who: ObjId) -> Value {
    let now_ic = w.world_ic_now().at;
    let mut seen: Vec<(&OperationDoc, Lens)> = store
        .operations()
        .map(|doc| (doc, lens_for(w, doc, who)))
        .filter(|(_, lens)| *lens != Lens::Hidden)
        .collect();
    seen.sort_by_key(|(doc, lens)| {
        let share = match lens {
            Lens::Plan if doc.terms.attacker == PrincipalId::Object(who) => 0,
            Lens::Plan => 1,
            Lens::Notice | Lens::Hidden => 2,
        };
        let is_over = match lens {
            Lens::Plan => doc.runtime.state.is_terminal(),
            Lens::Notice | Lens::Hidden => doc.terms.window.1.at <= now_ic,
        };
        (share, is_over, Reverse(doc.id()))
    });
    capped(seen, NO_CAP, |(doc, lens)| operation_row(w, doc, lens, who))
}

/// One operation, as `lens` shows it to `who`.
fn operation_row(w: &World, doc: &OperationDoc, lens: Lens, who: ObjId) -> Value {
    let reads_plan = lens == Lens::Plan;
    let (terms, runtime) = (&doc.terms, &doc.runtime);
    let names_declarer = reads_plan || announces_issuer(&terms.visibility);
    let notice = json!({
        "id": doc.id().0,
        "lens": if reads_plan { "plan" } else { "notice" },
        "declarer": names_declarer.then(|| principal(w, who, &terms.attacker)),
        "opens_ic": terms.window.0.at,
        "closes_ic": terms.window.1.at,
        "notice_ic": terms.notice.at,
    });
    let pending = match &runtime.state {
        OperationState::Resolving { pending } => Some(pending.len()),
        _ => None,
    };
    let bond_state = match &terms.bond {
        None => "none",
        Some(Bond { hold: None, .. }) => "not_placed",
        Some(Bond { hold: Some(_), .. }) => "reserved",
    };
    let units = || -> Vec<Value> {
        let units = runtime.participants.iter().map(|p| p.unit);
        units
            .filter(|unit| may_commit_unit(w, who, *unit))
            .map(|unit| json!({ "id": unit.0.to_string(), "name": name_of(w, who, unit.0) }))
            .collect()
    };
    let plan = json!({
        "state": reads_plan.then(|| runtime.state.label()),
        "objective": reads_plan.then_some(&terms.objective.summary),
        "legal_targets": reads_plan.then_some(&terms.legal_targets),
        "unit_count": reads_plan.then_some(runtime.participants.len()),
        "stake_count": reads_plan.then_some(terms.stakes.len()),
        "bond_state": reads_plan.then_some(bond_state),
        "paused_text": runtime.paused.as_ref().filter(|_| reads_plan).map(|why| why.label()),
        "pending_count": pending.filter(|_| reads_plan),
        "units": reads_plan.then(units),
        "terms": may_amend(w, who, doc).then(|| terms_row(w, doc, who)),
    });
    let gates = [
        ("amend", amend_gate(w, who, doc)),
        (
            "activate",
            activate_gate(w, who, doc).and_then(|()| fund_gate(w, doc)),
        ),
        (
            "join",
            join_gate(w, who, doc, lens).and_then(|()| room_for_a_unit(runtime)),
        ),
        ("withdraw", withdraw_any_gate(w, who, doc, lens)),
        ("concede", concede_gate(w, who, doc)),
        ("drop", resolve_gate(w, who, doc, "abort")),
    ];
    gated(merged(notice, plan), gates)
}

/// The seats of [`seats_for`] them.
fn seats(w: &World, who: ObjId) -> Value {
    capped(seats_for(w, who, None), NO_CAP, |(offer, standing)| {
        seat_row(w, who, offer, standing)
    })
}

/// The seats that `who` can still take, for `panel.offers`: each points at its row here.
fn open_seats(hook: &HookReadContext<'_>, who: ObjId) -> Vec<PanelOffer> {
    seats_for(hook.world(), who, None)
        .into_iter()
        .filter(|(_, standing)| *standing == SeatStanding::Open)
        .map(|(offer, _)| {
            let (operation, seat) = (offer.operation.0, offer.id.0);
            PanelOffer {
                verb: OfferVerb::AcceptSeat,
                key: format!("{operation}.{seat}"),
                command: format!("+seat/accept {operation}/{seat}"),
                ends: Some(OfferEnd::Ic(offer.expires.at)),
                body: OfferBody::Row {
                    feed: CAMPAIGN_FEED,
                    section: Some(SEATS),
                    params: json!({}),
                    list: SEATS,
                    row: json!({ "operation_id": operation, "seat_id": seat }),
                },
            }
        })
        .collect()
}

/// One seat, as `+seat/list` tells it. Whoever is asked to consent reads what they consent to.
fn seat_row(w: &World, who: ObjId, offer: &SeatOffer, standing: SeatStanding) -> Value {
    let name = |id: ObjId| w.get(id).map(|o| o.name.as_str());
    let row = json!({
        "operation_id": offer.operation.0,
        "seat_id": offer.id.0,
        "state": standing.word(),
        "unit_name": name(offer.scope.unit.0),
        "npc_name": name(offer.fallback.holder.0),
        "station": offer.scope.station,
        "mission_order": offer.scope.mission_order,
        "expires_ic": offer.expires.at,
    });
    let gates = [
        ("accept", accept_gate(w, who, offer).map(drop)),
        ("activate", seatcmd::activate_gate(w, who, offer).map(drop)),
        ("leave", leave_this_gate(w, who, offer)),
    ];
    gated(row, gates)
}

/// Who crews the units of `operation` that the reader commands. Null when none was asked for, and
/// when `+muster` knows no such operation: the client cannot tell which.
fn muster(w: &World, who: ObjId, operation: Option<OperationId>) -> Value {
    let Some(doc) = operation.and_then(|id| mustered(w, who, id)) else {
        return Value::Null;
    };
    let units = mustered_units(w, who, doc);
    let report = take_muster(w, doc, &units, false);
    let total = places_of(w, &units).len();
    let truncated = report.slots.len() < total;
    let vacancies = report.vacancies();
    let slots = capped(report.slots, NO_CAP, |slot| {
        json!({
            "unit": { "id": slot.unit.0.to_string(), "name": name_of(w, who, slot.unit.0) },
            "station": slot.station,
            "filled_by": slot.fill,
        })
    });
    let row = json!({
        "operation_id": doc.id().0,
        "is_locked": roster_locked(w, doc.id()),
        "vacancies": vacancies,
        "slots": merged(slots, json!({ "total": total, "truncated": truncated })),
    });
    gated(row, [("lock", lock_gate(w, who, doc))])
}

/// Every term that `@op/terms` sets and the row does not have, for whoever may set them.
fn terms_row(w: &World, doc: &OperationDoc, who: ObjId) -> Value {
    let terms = &doc.terms;
    let (notice, window) = terms.hours();
    let sides = terms
        .sides
        .iter()
        .map(|side| json!({ "name": side.name, "principal": principal(w, who, &side.principal) }));
    let stakes = terms.stakes.iter().map(|stake| match stake {
        Consequence::Front { region, control } => {
            json!({ "kind": "front", "region_id": region, "control": control })
        }
        Consequence::Outcome { contract, row } => {
            json!({ "kind": "outcome", "contract_id": contract, "outcome": row })
        }
    });
    let people = |of: &mut dyn Iterator<Item = &PrincipalId>| -> Vec<Value> {
        of.map(|p| principal(w, who, p)).collect()
    };
    json!({
        "objective_kind": objective_word(&terms.objective.kind),
        "notice_ic_hours": notice,
        "window_ic_hours": window,
        "visibility": visibility_word(&terms.visibility),
        "defenders": people(&mut terms.eligible_defenders.members.iter()),
        "other_readers": people(&mut terms.other_readers()),
        "sides": sides.collect::<Vec<_>>(),
        "stakes": stakes.collect::<Vec<_>>(),
        "bond": terms.bond.as_ref().map(|bond| json!({
            "account_id": bond.account.0,
            "amount_minor": bond.amount.minor(),
            "amount_text": bond_amount_text(w, bond),
            "forfeit_to": bond.forfeit_to.as_ref().map(|(to, _)| principal(w, who, to)),
            "forfeit_account_id": bond.forfeit_to.as_ref().map(|(_, account)| account.0),
            "hold_id": crate::bond::live_hold(w, doc.id()).map(|hold| hold.id.0),
        })),
    })
}

/// The line with which a command would refuse, or none.
fn blocked(gate: Result<(), CmdError>) -> Option<String> {
    gate.err().map(|refusal| refusal.to_string())
}

/// Who a term names. `@op/terms` takes any number, so a name goes only to somebody who could learn
/// it without: else a declarer would read the names of hidden things and organizations by counting.
fn principal(w: &World, who: ObjId, named: &PrincipalId) -> Value {
    match named {
        PrincipalId::Object(id) => {
            json!({ "kind": "object", "id": id.to_string(), "name": name_of(w, who, *id) })
        }
        PrincipalId::Organization(id) => {
            let name = w
                .module_state::<mush_org::OrgStore>()
                .and_then(|orgs| orgs.state().org(*id))
                .filter(|_| mush_economy::may_list_org(w, who, *id))
                .map(|org| org.name.as_str());
            json!({ "kind": "organization", "id": id.0, "name": name })
        }
        PrincipalId::System(word) => {
            json!({ "kind": "system", "id": null, "name": word.as_str() })
        }
    }
}

/// The name of a player, or of something that `who` commands.
fn name_of(w: &World, who: ObjId, id: ObjId) -> Option<&str> {
    w.get(id)
        .filter(|o| {
            o.kind == ObjKind::Player || may_commit_unit(w, who, crate::record::UnitRef(id))
        })
        .map(|o| o.name.as_str())
}

// ---------------------------------------------------------------------------
// The hints
// ---------------------------------------------------------------------------

/// **Tell everybody whose row this write changed** (`panel.changed`). `old` is the record before it
/// and none for a new operation, `new` is the one that is in the store now.
///
/// The public gets none for a public operation: only somebody whom the terms name, or who reads the
/// plan. A write that changes nothing in their row, such as the start or the end of an operation of
/// which they read the notice, is not told.
pub(crate) fn mark_changed(w: &mut World, old: Option<&OperationDoc>, new: &OperationDoc) {
    let Some(counts) = w.module_state::<Counts>().cloned() else {
        return;
    };
    let row = |doc: &OperationDoc, who: ObjId| {
        let lens = lens_for(w, doc, who);
        (lens != Lens::Hidden).then(|| operation_row(w, doc, lens, who))
    };
    let is_named = |doc: &OperationDoc, who: ObjId| {
        lens_for(w, doc, who) == Lens::Plan || is_in_audience(w, doc, who)
    };
    let told: Vec<ObjId> = w
        .connected()
        .filter(|who| is_named(new, *who) || old.is_some_and(|old| is_named(old, *who)))
        .filter(|who| old.and_then(|old| row(old, *who)) != row(new, *who))
        .collect();
    for who in told {
        counts.operations.mark(w, who);
    }
}

/// Each player who is on and reads a seat of one operation, with their rows.
pub(crate) type SeatRows = BTreeMap<ObjId, Vec<Value>>;

/// The seats of `operation` as everybody reads them now, for [`mark_seats`] after a write.
pub(crate) fn seats_read(w: &World, operation: OperationId) -> SeatRows {
    let offered = w.module_state::<CampaignStore>().is_some_and(|store| {
        store
            .seat_offers()
            .any(|offer| offer.operation == operation)
    });
    if !offered {
        return SeatRows::new();
    }
    w.connected()
        .map(|who| {
            let seats = seats_for(w, who, Some(operation)).into_iter();
            let rows = seats.map(|(offer, standing)| seat_row(w, who, offer, standing));
            (who, rows.collect::<Vec<_>>())
        })
        .filter(|(_, rows)| !rows.is_empty())
        .collect()
}

/// **Tell everybody whose seats this write changed.** `old` is [`seats_read`] before it.
pub(crate) fn mark_seats(w: &mut World, operation: OperationId, old: &SeatRows) {
    let new = seats_read(w, operation);
    let told: Vec<ObjId> = w
        .connected()
        .filter(|who| old.get(who) != new.get(who))
        .collect();
    for who in told {
        mark_seats_of(w, who);
    }
}

/// Tell `who` that a seat of theirs reads differently, by something that is written nowhere here.
pub(crate) fn mark_seats_of(w: &mut World, who: ObjId) {
    if let Some(counts) = w.module_state::<Counts>().cloned() {
        counts.seats.mark(w, who);
    }
}
