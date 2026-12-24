//! **The `campaign` feed** (doc 53c §3.16, unit CL.45a): the declared operations that `@op/list`
//! shows the reader, what `@op/full` tells them of each, and what `@op` would let them do with it.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`, which
//! [`mush_core::panel_wire`] keeps.
//!
//! ## Who reads what
//!
//! [`lens_for`] decides, as it does for the command:
//!
//! - **Whoever may only read the notice** gets the number and the three times. Who declared it is
//!   null, unless the operation is public or its terms say so: who comes for them is what a
//!   defender must not get for free. That it has begun, ended or was called off is not in the row
//!   either, and no hint tells of it.
//! - **Whoever may read the plan** gets the rest, and the names of those units that they command.
//! - **`terms`** is for whoever may set them: the declarer and staff.
//!
//! [`mark_changed`] tells a reader to ask again. It compares the rows that they get, so a hint
//! says nothing that the row does not.

use std::cmp::Reverse;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::panel_wire::{
    FeedFrame, NO_CAP, Sections, capped, decode_closed_params, merged, panel_reply,
};
use mush_core::{CmdError, ObjId, ObjKind, PanelSectionHandle, QueryHandler, World};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::commands::{
    activate_gate, amend_gate, concede_gate, declare_gate, fund_gate, join_gate, may_amend,
    may_commit_unit, objective_word, resolve_gate, room_for_a_unit, visibility_word,
    withdraw_any_gate,
};
use crate::record::{Bond, Consequence, OperationDoc, OperationState};
use crate::render::{Lens, announces_issuer, bond_amount_text, is_in_audience, is_staff, lens_for};
use crate::store::{CampaignStore, MAX_OPERATIONS_PER_ISSUER};

/// The feed's name, for a client to ask by.
pub const CAMPAIGN_FEED: &str = "campaign";

const SCHEMA_VERSION: u32 = 1;
const OPERATIONS: &str = "operations";
/// The sections a client may ask for by name.
const SECTIONS: [&str; 1] = [OPERATIONS];

/// The count behind `panel.changed`. A state slot of its own, because boot replaces the
/// [`CampaignStore`] whole.
#[derive(Clone, Debug)]
struct Counts {
    operations: PanelSectionHandle,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct CampaignParams {
    #[serde(default)]
    sections: Sections,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        operations: reg.panel_section("campaign/operations")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(CAMPAIGN_FEED)?);
    reg.query_handler(CAMPAIGN_FEED, Arc::new(CampaignQuery))?;
    reg.state(counts);
    Ok(())
}

struct CampaignQuery;

impl QueryHandler for CampaignQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid campaign query.";
        let CampaignParams { sections } = decode_closed_params(w, actor, params, BAD_QUERY)?;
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
        let data = frame.finish();
        panel_reply(CAMPAIGN_FEED, params, data, "Campaign payload too large.")
    }
}

// ---------------------------------------------------------------------------
// The section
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
    [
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
    ]
    .into_iter()
    .fold(merged(notice, plan), |mut row, (act, gate)| {
        let text = blocked(gate);
        row[format!("can_{act}")] = json!(text.is_none());
        row[format!("{act}_blocked_text")] = json!(text);
        row
    })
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
// The hint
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
