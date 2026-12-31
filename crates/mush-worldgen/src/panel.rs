//! **The `build` feed** (doc 53c §3.17, unit CL.46): the reader's own proposals, as `+build/status`
//! and `+build/show` tell of them, with what `+build` would let the reader do; their standing; and
//! the places where a site can be asked for.
//!
//! It is asked for and never pushed, by the rules in `docs/interface/08-panel-feeds.md`, which
//! [`mush_core::panel_wire`] keeps. `worldgen.draft` is another feed: `@gen` pushes it to staff.
//!
//! ## Who reads what
//!
//! - **`proposals`** and **`standing`** are the reader's own and nobody else's, for staff too. A
//!   `proposal_id` of somebody else's gets the empty list that a number nobody has gets.
//! - **`places`** are for everybody. How many sites a place has is the one thing in the feed that
//!   other players change, and no hint tells of it.
//!
//! Each `can_` is the command's own gate. **`can_build` says less than its command:** that the plan
//! is ready. Whether the ground still takes it is for the act to find out.

use std::cmp::Reverse;
use std::sync::Arc;

use mush_atlas::AtlasState;
use mush_atlas::hydrate::{self, MAX_PROSE_BYTES, RequestRec, RequestStatus};
use mush_atlas::place::PlaceRef;
use mush_content::Step;
use mush_core::module::{ModError, Registrar};
use mush_core::panel_wire::{
    FeedFrame, NO_CAP, Sections, capped, decode_closed_params, gated, merged, panel_reply, preview,
};
use mush_core::{ObjId, PanelSectionHandle, QueryHandler, World};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::data::WorldgenState;
use crate::proposal::{
    MAX_ANSWER_BYTES, ProposalRec, ProposalSource, answer_gate, build_gate, entry_name,
    feedback_gate, neighborhood_here, pack_changes, place_gate, proposals_of, stale_requests,
    withdraw_gate,
};

/// The feed's name, for a client to ask by.
pub const BUILD_FEED: &str = "build";

const SCHEMA_VERSION: u32 = 1;
const PROPOSALS: &str = "proposals";
const STANDING: &str = "standing";
const PLACES: &str = "places";
/// The sections a client may ask for by name.
const SECTIONS: [&str; 3] = [PROPOSALS, STANDING, PLACES];

/// The count behind `panel.changed`.
#[derive(Clone, Debug)]
struct Counts {
    proposals: PanelSectionHandle,
    standing: PanelSectionHandle,
}

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct BuildParams {
    #[serde(default)]
    sections: Sections,
    /// The one proposal that is asked for whole.
    #[serde(default)]
    proposal_id: Option<u64>,
}

pub(crate) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counts = Counts {
        proposals: reg.panel_section("build/proposals")?,
        standing: reg.panel_section("build/standing")?,
    };
    // Never pushed, so the handle is dropped.
    drop(reg.panel_feed(BUILD_FEED)?);
    reg.query_handler(BUILD_FEED, Arc::new(BuildQuery))?;
    reg.state(counts);
    Ok(())
}

struct BuildQuery;

impl QueryHandler for BuildQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid build query.";
        let BuildParams {
            sections,
            proposal_id,
        } = decode_closed_params(w, actor, params, BAD_QUERY)?;
        sections.check(&SECTIONS, BAD_QUERY)?;
        let slots = w
            .module_state::<WorldgenState>()
            .zip(w.module_state::<AtlasState>());
        let (st, atlas) =
            slots.ok_or_else(|| RichText::plain("The atlas is not composed on this server."))?;
        let mut frame = FeedFrame::open(w, actor, BUILD_FEED, SCHEMA_VERSION, &sections);
        frame.put("max_brief_bytes", json!(MAX_PROSE_BYTES));
        frame.put("max_answer_bytes", json!(MAX_ANSWER_BYTES));
        frame.section(PROPOSALS, || proposals(w, st, actor, proposal_id));
        frame.section(STANDING, || standing(atlas, actor));
        frame.section(PLACES, || places(w, st, atlas, actor));
        let data = frame.finish();
        panel_reply(BUILD_FEED, params, data, "Build payload too large.")
    }
}

// ---------------------------------------------------------------------------
// The sections
// ---------------------------------------------------------------------------

/// The reader's own proposals, or the one of them that `only` names, whole.
fn proposals(w: &World, st: &WorldgenState, who: ObjId, only: Option<u64>) -> Value {
    let mut mine = proposals_of(st, who);
    mine.retain(|rec| only.is_none_or(|id| rec.id == id));
    capped(mine, NO_CAP, |rec| {
        proposal_row(w, st, who, rec, only.is_some())
    })
}

fn proposal_row(
    w: &World,
    st: &WorldgenState,
    who: ObjId,
    rec: &ProposalRec,
    is_whole: bool,
) -> Value {
    let (kind, brief, from_pack) = match &rec.source {
        ProposalSource::Prose { text } => (None, Some(text.as_str()), None),
        ProposalSource::Pack { id, version } => {
            (None, None, Some(json!({ "id": id, "version": version })))
        }
        ProposalSource::Request { kind, prose, .. } => (Some(kind), Some(prose.as_str()), None),
    };
    let (brief, brief_truncated) = match brief {
        Some(text) if !is_whole => {
            let (start, was_cut) = preview(text);
            (Some(start), was_cut)
        }
        text => (text, false),
    };
    let row = json!({
        "id": rec.id,
        // The word of the record.
        "status": json!(rec.status)["status"],
        "status_text": rec.status.message(),
        "kind": kind,
        "brief": brief,
        "brief_truncated": brief_truncated,
        "from_pack": from_pack,
        "request_id": rec.request_id(),
        "cost_usd": rec.cost_usd,
        "rounds": rec.rounds,
        "model": (!rec.model.is_empty()).then_some(&rec.model),
    });
    let row = merged(
        row,
        json!({
            "pack": rec.pack.as_ref().filter(|_| is_whole).map(|pack| json!({
                "id": pack.manifest().id(),
                "version": pack.manifest().version(),
                "entries": capped(pack.entries().iter().collect(), NO_CAP, |(id, entry)| {
                    json!({ "id": id, "kind": entry.kind(), "name": entry_name(entry) })
                }),
            })),
            "changes": rec.pack.as_ref().filter(|_| is_whole).and_then(|pack| {
                let (_, plan) = pack_changes(w, pack)?;
                let mut changed = plan.entries;
                changed.retain(|entry| entry.step != Step::Unchanged);
                Some(capped(changed, NO_CAP, |entry| {
                    json!({ "id": entry.id, "kind": entry.kind, "change": entry.step.label() })
                }))
            }),
            "findings": is_whole.then(|| {
                capped(rec.findings.iter().collect(), NO_CAP, |finding| {
                    json!({ "text": finding.line(), "is_blocking": finding.blocks() })
                })
            }),
            "questions": is_whole.then(|| {
                capped(rec.questions.iter().collect(), NO_CAP, |question| {
                    let row = json!({
                        "number": question.n,
                        "text": question.text,
                        "answer": question.answer,
                    });
                    let gate = answer_gate(st, rec, question.n).map(drop);
                    gated(row, [("answer", gate)])
                })
            }),
            "feedback": is_whole.then(|| {
                capped(rec.feedback.iter().collect(), NO_CAP, |text| json!(text))
            }),
        }),
    );
    let gates = [
        ("send_feedback", feedback_gate(st, rec)),
        ("build", build_gate(w, rec, who).map(drop)),
        ("withdraw", withdraw_gate(w, rec, who)),
    ];
    gated(row, gates)
}

/// The reader's standing, as [`hydrate::standing_lines`] prints it.
fn standing(atlas: &AtlasState, who: ObjId) -> Value {
    let book = &atlas.hydration;
    let mut requests: Vec<&RequestRec> = book.requests_of(who).collect();
    requests.sort_by_key(|r| (!r.status.outstanding(), Reverse(r.updated)));
    json!({
        "cap": hydrate::cap_of(atlas, who),
        "used": book.outstanding_of(who).count(),
        "strikes": book.standing.get(&who).map_or(0, |standing| standing.strikes),
        "requests": capped(requests, NO_CAP, |request| request_row(atlas, request)),
    })
}

fn request_row(atlas: &AtlasState, request: &RequestRec) -> Value {
    let (proposal, ticket, reason) = match &request.status {
        RequestStatus::Proposed { proposal } => (Some(*proposal), None, None),
        RequestStatus::Activated { job, .. } | RequestStatus::NeedsChanges { job, .. } => {
            (None, *job, None)
        }
        RequestStatus::Withdrawn { reason } | RequestStatus::Struck { reason } => {
            (None, None, Some(reason).filter(|reason| !reason.is_empty()))
        }
        RequestStatus::Generating | RequestStatus::Approved { .. } => (None, None, None),
    };
    let place = atlas.records.neighborhoods.get(&request.neighborhood);
    json!({
        "id": request.id,
        "kind": request.kind,
        "place": place.map(|nb| &nb.name),
        // The word of the record.
        "state": json!(request.status)["status"],
        "reason": reason,
        "proposal_id": proposal,
        "ticket_id": ticket,
    })
}

/// The neighborhoods that take sites: the one where the reader stands, then by name.
fn places(w: &World, st: &WorldgenState, atlas: &AtlasState, who: ObjId) -> Value {
    let here = neighborhood_here(w, atlas, who).map(|nb| &nb.key);
    let stale = stale_requests(st, w.now());
    let mut open: Vec<_> = (atlas.records.neighborhoods.values())
        .filter(|nb| nb.hydration.enabled)
        .collect();
    open.sort_by_key(|nb| (Some(&nb.key) != here, &nb.name));
    capped(open, NO_CAP, |nb| {
        let row = json!({
            "id": PlaceRef::Neighborhood(nb.key.clone()).id(),
            "name": nb.name,
            "used": hydrate::units_used(atlas, &nb.key, &stale),
            "allowed": nb.hydration.max_player_sites,
            "is_here": Some(&nb.key) == here,
        });
        gated(row, [("place", place_gate(w, atlas, who, nb, &stale))])
    })
}

// ---------------------------------------------------------------------------
// The hints
// ---------------------------------------------------------------------------

/// Tell the author that a proposal of theirs was written or is gone (`panel.changed`).
pub(crate) fn mark_proposals(w: &mut World, author: ObjId) {
    if let Some(counts) = w.module_state::<Counts>().cloned() {
        counts.proposals.mark(w, author);
    }
}

/// Tell a character that their requests, their cap or their strikes read differently. The atlas
/// calls it ([`hydrate::register_standing_observer`]).
pub(crate) fn mark_standing(w: &mut World, who: ObjId) {
    if let Some(counts) = w.module_state::<Counts>().cloned() {
        counts.standing.mark(w, who);
    }
}
