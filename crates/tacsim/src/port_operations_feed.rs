//! **Structured port operations, prospecting license, rigs, mining claims,
//! surveyed salvage, active fields, and player tickets feed** (`port.operations`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render prospecting license status, leased and owned terrain vehicles and live
//! surface telemetry, public block claims/tenure, strictly actor-scoped surveyed
//! salvage and salvage claims, active tactical fields the actor participates in, and
//! actor-scoped support/job tickets without regex-scraping `+license`, `+tv`,
//! `+registry`, `+salvage`, `+field`, or `+jobs`.
//!
//! Privacy boundaries enforced unconditionally:
//! - `SiteRecord.units`, `SiteRecord.objects`, and `SiteRecord.promoted.by` are
//!   objective staff truth (Q-CF-28) and are NEVER projected here.
//! - `salvage.known_salvage` includes ONLY the actor's own surveyed `KnownSalvage`
//!   row; `salvage.custody` includes ONLY the hulls `+salvage` lists for the actor
//!   (`claim_roles`), and what that command does not print goes to the custodian.
//! - `claims` project ONLY public `BlockTenure` metadata (never pocket counts or
//!   ore reserves).
//! - `rigs` include ONLY the rigs the actor leases and those they hold the title of
//!   (`title_views_for`), never one that somebody else leased into their ship.
//! - `rigs[].telemetry` is the reader's own: a rig's record is keyed by the rig and
//!   outlives a lease, so it goes only to the live lease whose lessee, or crew
//!   working for them, wrote it. A title is asked the same. The run and the log go
//!   only while the excursion they were written on is open. The plan goes to the
//!   one who filed it, as `+tv` shows it, in the bay between trips too.
//! - `active_fields` include ONLY running fields where the actor leads a party now
//!   (as `+field` asks it), pilots a unit, or is crew aboard an admitted
//!   carrier. A captive, a passenger or a visitor aboard one gets nothing.
//! - `tickets` include ONLY those opened by or assigned to the actor.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.operations`.

use std::cell::LazyCell;
use std::cmp::Reverse;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::output::display_name;
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_jobs::{Job, JobStatus, jobs_for_actor};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::decode_closed_params;
use crate::field::{FieldBook, FieldLive, FieldUnit, crew, parties};
use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port::def::BLOCK_LETTERS;
use crate::port::families::PortHandles;
use crate::port::licence::{self, Licence, LicenceStanding};
use crate::port::owned::{title_views_dark, title_views_for};
use crate::port::readiness::report_ports;
use crate::port::ship::is_crew_of;
use crate::port::site_map::excursion_log;
use crate::port::tv::{TvLease, TvLeaseStatus};
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Sections, capped, disabled_frame, enabled_store, is_active_member, marked,
    merged, panel_reply, preview, principal_json, site_fields,
};
use crate::store::TacsimStore;
use crate::surface::claim::{ClaimRole, claim_roles, custody_records, effective_window};
use crate::surface::claims::{BlockKey, BlockTenure, PaperState};
use crate::surface::excursion::{
    ExcursionId, PlanView, RigKey, RigRecord, TvRec, TvRecState, TvState,
};
use crate::surface::plan::plan_view_for;
use crate::surface::salvage::{ClaimSeam, SalvageCustody};
use crate::surface::site_record::{SiteKey, SiteRecord};
use crate::surface::tick::projection_of_plan;

/// Pulled panel feed returning live operations state (prospecting license,
/// terrain vehicles, public mining claims, actor-scoped salvage/custody,
/// active fields, and actor-scoped tickets).
pub const PORT_OPERATIONS_FEED: &str = "port.operations";

/// Schema version for `port.operations`.
pub const PORT_OPERATIONS_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 7] = [
    "license",
    "rigs",
    "claims",
    "salvage",
    "open_fields",
    "active_fields",
    "tickets",
];
/// Maximum terrain vehicles returned per frame.
const MAX_RIGS: usize = 16;
/// Maximum recent rig log lines returned per rig.
const MAX_RIG_LOG_LINES: usize = 8;
/// Maximum public mining claims returned per frame.
const MAX_CLAIMS: usize = 64;
/// Maximum salvage custody records returned per frame.
const MAX_CUSTODY_ROWS: usize = 32;
/// Maximum actor-scoped tickets returned per frame.
const MAX_TICKETS: usize = 32;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortOperationsParams {
    #[serde(default)]
    site: Option<String>,
    #[serde(default)]
    own_claims_only: Option<bool>,
    #[serde(default)]
    include_lapsed_claims: Option<bool>,
    #[serde(default)]
    include_returned_leases: Option<bool>,
    #[serde(default)]
    include_closed_tickets: Option<bool>,
    #[serde(default)]
    sections: Sections,
}

/// Register the `port.operations` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_OPERATIONS_FEED)?);
    reg.query_handler(PORT_OPERATIONS_FEED, Arc::new(PortOperationsQuery))?;
    Ok(())
}

struct PortOperationsQuery;

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port operations query.";
    let parsed: PortOperationsParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let data = build_port_operations_frame(ctx, w, actor, &parsed);
    panel_reply(
        PORT_OPERATIONS_FEED,
        params,
        data,
        "Port operations payload too large.",
    )
}

impl QueryHandler for PortOperationsQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer(Some(context), context.world(), actor, params)
    }
}

fn tv_lease_status_label(status: TvLeaseStatus) -> &'static str {
    match status {
        TvLeaseStatus::Active => "active",
        TvLeaseStatus::Forfeit => "forfeit",
        TvLeaseStatus::Returned => "returned",
    }
}

fn tv_state_label(state: TvState) -> &'static str {
    match state {
        TvState::Bay => "bay",
        TvState::Out => "out",
        TvState::Held => "held",
        TvState::Parked => "parked",
    }
}

fn claim_role_label(role: ClaimRole) -> &'static str {
    match role {
        ClaimRole::Custodian => "custodian",
        ClaimRole::Title => "title",
        ClaimRole::Landholder => "landholder",
        ClaimRole::Evidence => "evidence",
    }
}

fn paper_state_label(state: PaperState) -> &'static str {
    match state {
        PaperState::Contested => "contested",
        PaperState::Suspended => "suspended",
    }
}

fn job_status_label(status: JobStatus) -> &'static str {
    match status {
        JobStatus::Open => "open",
        JobStatus::InProgress => "in_progress",
        JobStatus::Resolved => "resolved",
        JobStatus::Denied => "denied",
    }
}

/// Where a license stands. Of one whose record does not read nobody knows, so "not authorized" would
/// be a false answer.
fn license_standing_json(standing: LicenceStanding, now_ic: i64) -> Value {
    let (status, authorized, expires_ic, lapses_ic, remaining_ic_secs) = match standing {
        LicenceStanding::Unlicensed => (Some("unlicensed"), Some(false), None, None, None),
        LicenceStanding::InForce {
            expires_ic,
            lapses_ic,
        } => (
            Some("in_force"),
            Some(true),
            Some(expires_ic),
            Some(lapses_ic),
            Some(expires_ic.saturating_sub(now_ic).max(0)),
        ),
        LicenceStanding::Grace {
            expired_ic,
            lapses_ic,
        } => (
            Some("grace"),
            Some(true),
            Some(expired_ic),
            Some(lapses_ic),
            Some(lapses_ic.saturating_sub(now_ic).max(0)),
        ),
        LicenceStanding::Lapsed { at_ic } => {
            (Some("lapsed"), Some(false), None, Some(at_ic), Some(0))
        }
        LicenceStanding::Suspended => (Some("suspended"), Some(false), None, None, None),
        LicenceStanding::Other => (Some("other_character"), Some(false), None, None, None),
        LicenceStanding::Unreadable => (None, None, None, None, None),
    };
    json!({
        "record_unreadable": matches!(standing, LicenceStanding::Unreadable),
        "status": status,
        "authorized": authorized,
        "expires_ic": expires_ic,
        "lapses_ic": lapses_ic,
        "remaining_ic_secs": remaining_ic_secs,
    })
}

fn build_license_json(w: &World, store: &TacsimStore, actor: ObjId, now_ic: i64) -> Value {
    let own_record: Option<&Licence> = match licence::gateway_account(w, actor) {
        Some(acct) => match store.licence_state(acct) {
            licence::LicenceState::Present(rec) if rec.holder == actor => Some(rec),
            _ => None,
        },
        None => store.licence_of_holder(actor),
    };

    let record = json!({
        "issuer": own_record.map(|r| r.issuer.as_str()),
        "entitlement_account_id": own_record.map(|r| r.entitlement),
        "terms_bought": own_record.map(|r| r.terms),
        "first_bought_ic": own_record.map(|r| r.first_bought_ic),
        "last_contract_id": own_record.map(|r| r.contract),
    });
    let standing = licence::licence_standing(w, actor, now_ic);
    merged(record, license_standing_json(standing, now_ic))
}

/// The telemetry `actor` may read of the rig on `lease`: null unless the lease is live and the
/// rig's record is the lessee's own work (B-481). The record is keyed by the rig, so on a returned
/// lease it is the next lessee's, and on a new one it is still the last lessee's. A fill plan names
/// its own author, so a lessee's plan is sent whoever wrote the record, by the rule `+tv` and the
/// site map ask.
fn build_telemetry_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    lease: &TvLease,
    now_ic: i64,
) -> Option<Value> {
    if !lease.live() {
        return None;
    }
    let rec = match store.tv_rec(lease.tv) {
        Some(TvRecState::Present(rec)) => Some(rec),
        Some(TvRecState::Unreadable) => return Some(json!({ "record_unreadable": true })),
        None => None,
    };
    // The rig's own record says who works for the lessee and what she has open. Without it a rig
    // out on the ground would read as one with nothing written (B-552).
    let rig: Option<&RigRecord> = match ctx.zip(w.module_state::<PortHandles>()) {
        None => None,
        Some((hook, handles)) => {
            match hook.action_state(&handles.families.excursions, &RigKey(lease.tv)) {
                Ok(rig) => rig,
                Err(error) => {
                    tracing::warn!(tv = lease.tv.0, %error, "tacsim: a rig record cannot be read");
                    return Some(json!({ "record_unreadable": true }));
                }
            }
        }
    };
    let plan = plan_view_for(rig.and_then(|rig| rig.plan.as_ref()), Some(actor));
    let own = |operator: ObjId| {
        operator == actor
            || rig
                .and_then(|rig| rig.field_crew.as_deref())
                .is_some_and(|crew| crew.works_for(operator, actor))
    };
    let Some(rec) = rec.filter(|rec| rec.operator.is_some_and(own)) else {
        // Nothing of theirs is written yet. A plan they filed still shows, on a fresh record.
        let plan = plan?;
        let fresh = projection_of_plan(w, rig?)?;
        return Some(build_tv_rec_json(w, &fresh, Some(&plan), None, now_ic));
    };
    let open = rig
        .and_then(|rig| rig.excursion.as_ref())
        .map(|excursion| excursion.id);
    Some(build_tv_rec_json(w, rec, plan.as_ref(), open, now_ic))
}

/// `open` is the rig's open excursion: the run and the log are that excursion's or empty. `plan` is
/// the reader's own; it outlives an excursion, since a plan makes several trips.
fn build_tv_rec_json(
    w: &World,
    rec: &TvRec,
    plan: Option<&PlanView>,
    open: Option<ExcursionId>,
    now_ic: i64,
) -> Value {
    let on_open = open.is_some() && rec.excursion == open;
    let pose_json = rec.pose.map(|p| {
        json!({
            "x_cm": p.x_cm,
            "y_cm": p.y_cm,
            "heading_mdeg": p.heading_mdeg,
        })
    });
    let act_json = rec.act.map(|a| {
        json!({
            "ordinal": a.ordinal,
            "kind": a.kind.word(),
            "due_ic": a.due_ic,
            "remaining_ic_secs": a.due_ic.saturating_sub(now_ic).max(0),
        })
    });
    let run_json = rec.run.as_ref().filter(|_| on_open).map(|r| {
        json!({
            "ordinal": r.ordinal,
            "cycle": r.k,
            "cycles": r.cycles,
            "due_ic": r.due_ic,
            "remaining_ic_secs": r.due_ic.saturating_sub(now_ic).max(0),
            "pocket": (!r.addr.is_empty()).then_some(r.addr.as_str()),
            "good": r.good.as_ref().map(CanonicalId::as_str),
            "stopping": r.stop,
            "blind": r.blind,
        })
    });
    let plan_json = plan.map(|p| {
        json!({
            "no": p.no,
            "state": p.state.as_str(),
            "step": p.step,
            "steps": p.steps,
            "next": p.next,
            "deadline_ic": p.deadline_ic,
            "remaining_ic_secs": p.deadline_ic.saturating_sub(now_ic).max(0),
            "end": p.end.as_deref(),
        })
    });
    let mut log = open.map_or_else(Vec::new, |open| excursion_log(rec, open));
    log.reverse();
    let recent_log = capped(log, MAX_RIG_LOG_LINES, |l| {
        json!({
            "at_ic": l.at_ic,
            "text": l.text.as_str(),
        })
    });

    let telemetry = json!({
        "record_unreadable": false,
        "state": tv_state_label(rec.state),
        "pose": pose_json,
        "act": act_json,
        "run": run_json,
        "plan": plan_json,
        "waypoint_count": rec.leg.as_ref().map_or(0, |l| l.waypoints.len()),
        "recent_log": recent_log,
    });
    merged(telemetry, site_fields(w, rec.site.as_ref()))
}

/// One rig of the reader's. A rig they own comes as a view in the shape of a lease with no fee and an
/// endless term, so everything a lease alone has is null on its row.
fn build_rig_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    lease: &TvLease,
    now_ic: i64,
) -> Value {
    let rig = json!({
        "tv_id": lease.tv.to_string(),
        "tv_name": name_of(w, lease.tv),
        "mark": lease.mark.as_str(),
        "hull_id": lease.hull.to_string(),
        "hull_name": name_of(w, lease.hull),
        "slot": lease.slot,
        "telemetry": build_telemetry_json(ctx, w, store, actor, lease, now_ic),
    });
    let mut of_lease = build_lease_json(w, lease, now_ic);
    if lease.is_house()
        && let Value::Object(fields) = &mut of_lease
    {
        fields.values_mut().for_each(|value| *value = Value::Null);
        fields.insert("standing".to_owned(), json!("title"));
    }
    merged(rig, of_lease)
}

/// What a row says of the lease itself.
fn build_lease_json(w: &World, lease: &TvLease, now_ic: i64) -> Value {
    let past_term = lease.status == TvLeaseStatus::Active && now_ic >= lease.term_ends_ic;
    let remaining_term_ic_secs = if lease.status == TvLeaseStatus::Active {
        lease.term_ends_ic.saturating_sub(now_ic).max(0)
    } else {
        0
    };
    json!({
        "standing": "lease",
        "lease_id": lease.lease,
        "status": tv_lease_status_label(lease.status),
        "past_term": past_term,
        "fee_minor": lease.fee_minor,
        "fee_text": money(w, Amount::from_minor(lease.fee_minor)),
        "deposit_minor": lease.deposit_minor,
        "deposit_text": money(w, Amount::from_minor(lease.deposit_minor)),
        "leased_at_ic": lease.leased_at_ic,
        "term_ends_ic": lease.term_ends_ic,
        "remaining_term_ic_secs": remaining_term_ic_secs,
        "terms_paid": lease.terms_paid,
        "ended_at_ic": lease.ended_at_ic,
        "repossessed": lease.repossessed,
        "written_off": lease.written_off,
        "wreck_aboard_ic": lease.wreck_aboard_ic,
        "loans_issued": lease.loans_issued,
    })
}

/// The rigs the reader leases or owns: running before forfeit before returned, then by bay slot, the
/// newest first.
fn build_rigs_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    now_ic: i64,
    include_returned: bool,
) -> Value {
    let owned = title_views_for(w, actor);
    let mut leases: Vec<&TvLease> = store
        .tv_leases_of(actor)
        .chain(&owned)
        .filter(|l| include_returned || l.status != TvLeaseStatus::Returned)
        .collect();
    leases.sort_by_key(|l| {
        let rank = match l.status {
            TvLeaseStatus::Active => 0_u8,
            TvLeaseStatus::Forfeit => 1,
            TvLeaseStatus::Returned => 2,
        };
        (rank, l.slot, Reverse(l.lease))
    });
    let list = capped(leases, MAX_RIGS, |l| {
        build_rig_json(ctx, w, store, actor, l, now_ic)
    });
    // A lease that does not read is on this list when it still names the reader, as `+tv` has it.
    let unreadable = store.tv_lease_unreadable_for(actor) || title_views_dark(w, actor);
    marked(list, unreadable)
}

/// Whether `holder` is the reader or an organization they are an active member of.
fn is_own(w: &World, actor: ObjId, holder: &PrincipalId) -> bool {
    match holder {
        PrincipalId::Object(id) => *id == actor,
        PrincipalId::Organization(org) => is_active_member(w, actor, *org),
        PrincipalId::System(_) => false,
    }
}

/// One block's public tenure. A lapsed claim is null unless `include_lapsed`, which leaves the row
/// to the other issuer's paper.
fn build_claim_json(
    w: &World,
    tenure: &BlockTenure,
    now_ic: i64,
    actor: ObjId,
    include_lapsed: bool,
) -> Value {
    let claim = tenure
        .claim
        .as_ref()
        .filter(|c| include_lapsed || c.lapsed_ic.is_none());
    let claim_json = claim.map(|c| {
        let is_own = is_own(w, actor, &c.holder);
        let remaining = if c.live(now_ic) {
            c.term_end_ic.saturating_sub(now_ic).max(0)
        } else {
            0
        };
        json!({
            "holder": principal_json(w, &c.holder),
            "is_own": is_own,
            "player_held": c.player_held(),
            "epoch": c.epoch,
            "registered_ic": c.registered_ic,
            "term_start_ic": c.term_start_ic,
            "term_end_ic": c.term_end_ic,
            "remaining_ic_secs": remaining,
            "live": c.live(now_ic),
            "lapsing": c.lapsing(now_ic),
            "lapsed_ic": c.lapsed_ic,
            "declared_ore": c.declared.map(|f| f.id()),
            // Only on the player's own claims: `+registry` does not print it (B-497).
            "fee_contract_id": c.fee.filter(|_| is_own),
        })
    });
    let paper_json = tenure.paper.as_ref().map(|p| {
        json!({
            "issuer": p.issuer.as_str(),
            "row": p.row.as_str(),
            "contract_id": p.contract,
            "state": paper_state_label(p.state),
            "suspended_ic": p.suspended_ic,
        })
    });
    let row = json!({
        "block": tenure.letter.as_str(),
        "record_unreadable": false,
        "place_id": tenure.place.to_string(),
        "claim": claim_json,
        "paper": paper_json,
    });
    merged(row, site_fields(w, Some(&tenure.site)))
}

/// A block whose tenure does not read. It may be anybody's, so it is sent and named: left out, it
/// would read as open ground.
fn build_dark_claim_json(w: &World, key: &BlockKey) -> Value {
    let row = json!({
        "block": key.letter.to_string(),
        "record_unreadable": true,
        "place_id": Value::Null,
        "claim": Value::Null,
        "paper": Value::Null,
    });
    merged(row, site_fields(w, Some(&key.site)))
}

/// Strictly the reader's own surveyed salvage memories (Q-CF-28); never expose raw `rec.units`,
/// `rec.objects`, or another principal's `rec.known` rows.
fn build_known_salvage_json(
    w: &World,
    actor: ObjId,
    site: &CanonicalId,
    rec: &SiteRecord,
) -> Option<Value> {
    let known = rec.known.iter().find(|k| k.principal == actor)?;
    if known.items.is_empty() {
        return None;
    }
    let items: Vec<Value> = known
        .items
        .iter()
        .map(|item| {
            json!({
                "kind": item.0.word(),
                "cell_x": item.1,
                "cell_y": item.2,
            })
        })
        .collect();
    let row = json!({ "seen_ic": known.seen_ic, "items": items });
    Some(merged(row, site_fields(w, Some(site))))
}

/// A salvaged hull the reader has a part in. `site` is where she was brought to, or none while she is
/// in space. `+salvage` prints neither the ids nor the recovery, so only her custodian reads them.
fn build_custody_json(
    w: &World,
    site: Option<&CanonicalId>,
    c: &SalvageCustody,
    roles: &[ClaimRole],
) -> Value {
    let (claim_status, claim_contract_id) = match c.claim {
        ClaimSeam::Owed => ("owed", None),
        ClaimSeam::Filed { contract } => ("filed", Some(contract)),
    };
    // The end is on the real clock. While an outage pauses it nobody knows when it will be.
    let window = effective_window(w, c);
    let paused = window.is_some_and(|(_, paused)| paused);
    let contests = c.file.as_deref().map_or(0, |file| file.contests.len());
    let filed = claim_contract_id.is_some();
    let holds = roles.contains(&ClaimRole::Custodian);
    let row = json!({
        "roles": roles.iter().copied().map(claim_role_label).collect::<Vec<_>>(),
        "hull_id": c.hull.to_string(),
        "hull_name": name_of(w, c.hull),
        "in_space": site.is_none(),
        "carrier_id": holds.then(|| c.carrier.to_string()),
        "carrier_name": name_of(w, c.carrier),
        "recovered_by_id": holds.then(|| c.recovered_by.to_string()),
        "recovered_ic": holds.then_some(c.recovered_ic),
        "left_ic": c.left_ic.filter(|_| holds),
        "claim_status": claim_status,
        "claim_contract_id": claim_contract_id,
        "claim_window_ends_utc": window.filter(|_| !paused).map(|(end, _)| end),
        "claim_window_paused": filed.then_some(paused),
        "claim_contest_count": filed.then_some(contests),
    });
    merged(row, site_fields(w, site))
}

/// The salvaged hulls the reader has a part in, as `+salvage` lists them. Those they hold come first,
/// the last recovered at the top. The rest go by number: an order by time would tell the reader when
/// each was recovered, which the row withholds.
fn build_custody_list(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    site_filter: Option<&str>,
) -> Value {
    let reads = ctx.zip(w.module_state::<PortHandles>());
    let records = custody_records(w, |key| {
        let (hook, handles) = reads?;
        hook.action_state(&handles.families.sites, key)
            .ok()
            .flatten()
    });
    let mut seen: Vec<(Option<CanonicalId>, &SalvageCustody, Vec<ClaimRole>)> = records
        .into_iter()
        .filter(|(site, _)| {
            site_filter.is_none_or(|wanted| {
                site.as_ref()
                    .is_some_and(|site| site.as_str().eq_ignore_ascii_case(wanted))
            })
        })
        .filter_map(|(site, row)| Some((site, row, claim_roles(row, actor)?)))
        .collect();
    seen.sort_by_key(|(_, row, _)| {
        let held = row.holder == actor;
        (!held, Reverse(held.then_some(row.recovered_ic)), row.hull)
    });
    capped(seen, MAX_CUSTODY_ROWS, |(site, row, roles)| {
        build_custody_json(w, site.as_ref(), row, &roles)
    })
}

fn collect_site_entries(
    w: &World,
    store: &TacsimStore,
    site_filter: Option<&str>,
) -> Vec<CanonicalId> {
    let (_, ports) = report_ports(store, w);
    let mut out = Vec::new();
    for (entry, def) in ports {
        if def.site.is_none() {
            continue;
        }
        if let Some(filter) = site_filter
            && !entry.as_str().eq_ignore_ascii_case(filter)
        {
            continue;
        }
        out.push(entry);
    }
    out.sort();
    out
}

/// The records of the sites asked for.
struct SiteRecords<'a> {
    read: Vec<(&'a CanonicalId, &'a SiteRecord)>,
    /// Whether one of them does not read. Every list made from them is marked then: any may be
    /// missing rows, and nobody knows which.
    unreadable: bool,
}

impl<'a> SiteRecords<'a> {
    fn read(ctx: Option<&'a HookReadContext<'_>>, w: &'a World, sites: &'a [CanonicalId]) -> Self {
        let reads = ctx.zip(w.module_state::<PortHandles>());
        let mut records = Self {
            read: Vec::new(),
            unreadable: reads.is_none(),
        };
        let Some((hook, handles)) = reads else {
            return records;
        };
        for site in sites {
            match hook.action_state(&handles.families.sites, &SiteKey(site.clone())) {
                Ok(Some(rec)) => records.read.push((site, rec)),
                Ok(None) => {}
                Err(error) => {
                    tracing::warn!(site = site.as_str(), %error, "tacsim: a site record cannot be read");
                    records.unreadable = true;
                }
            }
        }
        records
    }

    /// The list of what `row` makes of each record.
    fn list(&self, row: impl Fn(&CanonicalId, &SiteRecord) -> Option<Value>) -> Value {
        let rows: Vec<Value> = self
            .read
            .iter()
            .filter_map(|(site, rec)| row(site, rec))
            .collect();
        marked(capped(rows, NO_CAP, |row| row), self.unreadable)
    }
}

/// What the sites' records hold for the reader. The hulls under tow in space are in the space state,
/// so `custody` is marked too while that is held for repair.
fn build_salvage_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    records: &SiteRecords<'_>,
    site_filter: Option<&str>,
) -> Value {
    let custody = build_custody_list(ctx, w, actor, site_filter);
    let custody_unreadable = records.unreadable || store.is_space_state_held();
    json!({
        "known_salvage": records.list(|site, rec| build_known_salvage_json(w, actor, site, rec)),
        "custody": marked(custody, custody_unreadable),
    })
}

/// The sites where a field is open.
fn build_open_fields_json(w: &World, records: &SiteRecords<'_>) -> Value {
    records.list(|site, rec| build_open_field_json(w, site, rec))
}

/// Physical promotion state ONLY (never disclose `promoted.by`, which is private).
fn build_open_field_json(w: &World, site: &CanonicalId, rec: &SiteRecord) -> Option<Value> {
    let promo = rec.promoted.as_ref()?;
    let row = json!({ "ordinal": promo.ordinal, "opened_ic": promo.at_ic });
    Some(merged(row, site_fields(w, Some(site))))
}

/// The public tenure of every block that is held or papered: standing before run out, the reader's own
/// before the rest, then by site and block.
fn build_claims_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    now_ic: i64,
    sites: &[CanonicalId],
    own_claims_only: bool,
    include_lapsed: bool,
) -> Value {
    // A tenure that does not read is kept as a key alone.
    let mut seen: Vec<(BlockKey, Option<&BlockTenure>)> = Vec::new();
    let reads = ctx.zip(w.module_state::<PortHandles>());
    for site in sites {
        let Some((hook, handles)) = reads else {
            break;
        };
        for letter in BLOCK_LETTERS {
            let key = BlockKey {
                site: site.clone(),
                letter,
            };
            match hook.action_state(&handles.families.claims, &key) {
                Ok(Some(tenure)) => seen.push((key, Some(tenure))),
                Ok(None) => {}
                Err(error) => {
                    tracing::warn!(site = site.as_str(), %error, "tacsim: a claim cannot be read");
                    seen.push((key, None));
                }
            }
        }
    }
    let own = |tenure: &BlockTenure| {
        tenure
            .claim
            .as_ref()
            .is_some_and(|c| is_own(w, actor, &c.holder))
    };
    let shown = |tenure: &BlockTenure| {
        tenure
            .claim
            .as_ref()
            .is_some_and(|c| include_lapsed || c.lapsed_ic.is_none())
    };
    seen.retain(|(_, tenure)| {
        tenure.is_none_or(|tenure| {
            if own_claims_only {
                shown(tenure) && own(tenure)
            } else {
                shown(tenure) || tenure.paper.is_some()
            }
        })
    });
    seen.sort_by_cached_key(|(_, tenure)| {
        tenure.map_or((false, true), |tenure| {
            let live = tenure.claim.as_ref().is_some_and(|c| c.live(now_ic));
            (!live && tenure.paper.is_none(), !own(tenure))
        })
    });
    let list = capped(seen, MAX_CLAIMS, |(key, tenure)| {
        tenure.map_or_else(
            || build_dark_claim_json(w, &key),
            |tenure| build_claim_json(w, tenure, now_ic, actor, include_lapsed),
        )
    });
    marked(list, reads.is_none())
}

/// Whether `actor` is crew aboard the carrier of `row` now. The row's list is everyone who was aboard
/// at admission and is never rewritten, so alone it would also pass a captive, a passenger, and
/// someone who has since left her (B-545).
fn crew_aboard(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    live: &FieldLive,
    row: &FieldUnit,
    actor: ObjId,
) -> bool {
    row.aboard.contains(&actor)
        && crew::held(w, actor).is_none()
        && crew::inside(w, actor, row.unit)
        && (is_crew_of(w, actor, row.unit)
            || ctx.is_some_and(|hook| {
                live.parties
                    .iter()
                    .find(|party| party.party == row.party)
                    .is_some_and(|party| parties::on_roster(hook, party, actor))
            }))
}

/// The fields the reader has a part in. An operation that does not read marks the list for every
/// reader alike: whose it is nobody can tell, and a mark for its own crew alone would tell a
/// stranger from them.
fn build_active_fields_json(ctx: Option<&HookReadContext<'_>>, w: &World, actor: ObjId) -> Value {
    let mut out = Vec::new();
    let mut unreadable = false;
    let running = w.module_state::<FieldBook>().into_iter();
    for (site, hosted) in running.flat_map(FieldBook::running) {
        let live = &hosted.live;
        unreadable |= !parties::operations_read(ctx, live);
        // `+field`'s own order: the party the actor leads now, by the operation's current roster
        // and not by the leader named at admission, then the unit they pilot. Crew aboard a
        // carrier come last; `+field` has no such case.
        let actor_party = ctx
            .and_then(|hook| parties::led_now(hook, live, actor))
            .or_else(|| {
                live.units
                    .iter()
                    .find(|u| u.pilot.as_ref().is_some_and(|(who, _)| *who == actor))
                    .or_else(|| {
                        live.units
                            .iter()
                            .find(|u| crew_aboard(ctx, w, live, u, actor))
                    })
                    .map(|u| u.party)
            });
        let Some(party_id) = actor_party else {
            continue;
        };
        let actor_units: Vec<Value> = live
            .units
            .iter()
            .filter(|u| u.party == party_id)
            .map(|u| {
                json!({
                    "unit_id": u.unit.to_string(),
                    "unit_name": name_of(w, u.unit),
                    "is_pilot": u.pilot.as_ref().is_some_and(|(who, _)| *who == actor),
                    "is_aboard": u.aboard.contains(&actor),
                    "arrived": u.arrived,
                })
            })
            .collect();
        let row = json!({
            "ordinal": live.field.ordinal,
            "opened_ic": live.opened_ic,
            "at_field_ms": live.at_ms,
            "party": party_id.letter().to_string(),
            "party_count": live.parties.len(),
            "party_units": actor_units,
        });
        out.push(merged(row, site_fields(w, Some(site))));
    }
    marked(capped(out, NO_CAP, |row| row), unreadable)
}

/// The names and the comments are those `+jobs` and `+job` print to the opener and the assignee.
fn build_ticket_json(w: &World, actor: ObjId, job: &Job) -> Value {
    let latest_comment = job.comments.last().map(|c| {
        let (text, text_truncated) = preview(&c.text);
        json!({
            "who_id": c.who.to_string(),
            "who_name": display_name(w, c.who),
            "at_utc": c.ts,
            "text": text,
            "text_truncated": text_truncated,
        })
    });
    json!({
        "id": job.id,
        "queue": job.queue.as_str(),
        "title": job.title.as_str(),
        "status": job_status_label(job.status),
        "opener_name": display_name(w, job.opener),
        "assignee_name": job.assignee.map(|who| display_name(w, who)),
        "is_opener": job.opener == actor,
        "is_assignee": job.assignee == Some(actor),
        "tags": job.tags.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "comment_count": job.comments.len(),
        "latest_comment": latest_comment,
        "opened_utc": job.opened_at,
        "updated_utc": job.updated_at,
    })
}

/// The reader's tickets: open before closed, the last touched first.
fn build_tickets_json(w: &World, actor: ObjId, include_closed: bool) -> Value {
    let mut jobs = jobs_for_actor(w, actor, include_closed);
    jobs.sort_by_key(|j| (j.status.is_terminal(), Reverse((j.updated_at, j.id))));
    capped(jobs, MAX_TICKETS, |j| build_ticket_json(w, actor, j))
}

/// Build the structured `port.operations` keyframe JSON for `actor`.
#[must_use]
fn build_port_operations_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortOperationsParams,
) -> Value {
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_OPERATIONS_FEED, PORT_OPERATIONS_SCHEMA_VERSION);
    };
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_OPERATIONS_FEED,
        PORT_OPERATIONS_SCHEMA_VERSION,
        &params.sections,
    );
    let now_ic = w.world_ic_now().at;
    let sites = collect_site_entries(w, store, params.site.as_deref());

    frame.section("license", || build_license_json(w, store, actor, now_ic));
    frame.section("rigs", || {
        let returned = params.include_returned_leases.unwrap_or(false);
        build_rigs_json(ctx, w, store, actor, now_ic, returned)
    });
    frame.section("claims", || {
        let own_only = params.own_claims_only.unwrap_or(false);
        let lapsed = params.include_lapsed_claims.unwrap_or(false);
        build_claims_json(ctx, w, actor, now_ic, &sites, own_only, lapsed)
    });
    // Two sections are made from the site records, and a frame with both reads them once.
    let records = LazyCell::new(|| SiteRecords::read(ctx, w, &sites));
    frame.section("salvage", || {
        build_salvage_json(ctx, w, store, actor, &records, params.site.as_deref())
    });
    frame.section("open_fields", || build_open_fields_json(w, &records));
    frame.section("active_fields", || build_active_fields_json(ctx, w, actor));
    frame.section("tickets", || {
        build_tickets_json(w, actor, params.include_closed_tickets.unwrap_or(false))
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::detachment::sortie::{FlightKey, OperationId, SortieHandles, SurfaceCrew};
    use crate::field::{FieldLive, FieldParty, FieldUnit, PartyKey};
    use crate::port::tv::{TV_LEASE_SCHEMA, TvLeaseState};
    use crate::port_feed_wire::test_rig::{
        self, commit, foreign_handles, handles_mut, name_faults, port_map_at_ceres, rows,
        stage_lane, wired_world, with_ctx, yard_rig, yard_ship,
    };
    use crate::surface::excursion::{
        ActKind, ActView, Excursion, RunView, TV_REC_SCHEMA, TvLogLine, TvPose,
    };
    use crate::surface::plan::{FillPlan, FillState, PLAN_BOUND_IC_SECS, PlanStep, PlanTally};
    use crate::surface::site_record::{
        GroundKind, GroundObject, KnownItem, KnownSalvage, KnownWhat, LeftCondition, LeftUnit,
        PromotedBy, Promotion, SITE_RECORD_SCHEMA, SitePose,
    };
    use mush_core::{Flags, ObjKind};
    use mush_proto::PanelFrameKind;
    use std::collections::BTreeSet;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_jobs::JobsModule::new()),
            Box::new(crate::TacsimRuleset::with_config(cfg)),
        ])
    }

    /// The feed as `actor`'s client pulls it.
    fn pull(tw: &mut mush_testkit::TestWorld, actor: ObjId, args: Value) -> Option<Value> {
        test_rig::pull(tw, actor, PORT_OPERATIONS_FEED, args)
    }

    fn lease_of(
        lease: u64,
        tv: ObjId,
        hull: ObjId,
        pilot: ObjId,
        status: TvLeaseStatus,
    ) -> TvLease {
        TvLease {
            schema: TV_LEASE_SCHEMA,
            lease,
            tv,
            mark: "OWP-TV-01".to_owned(),
            pilot,
            hull,
            slot: 1,
            hold: 500 + lease,
            fee_minor: 140_000,
            deposit_minor: 500_000,
            term_secs: 168 * 86_400,
            leased_at_ic: 100,
            term_ends_ic: 10_000,
            terms_paid: 1,
            status,
            ended_at_ic: None,
            repossessed: false,
            written_off: false,
            wreck_aboard_ic: None,
            loans_issued: true,
        }
    }

    /// **B-553**: with more leases than fit, a returned one goes before a forfeit one and that before
    /// a running one.
    #[test]
    fn a_cut_rig_list_keeps_the_running_leases() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let store = tw
            .world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("tacsim is composed")?;
        for id in 1..=20_u64 {
            let status = match id {
                1..=6 => TvLeaseStatus::Active,
                7..=10 => TvLeaseStatus::Forfeit,
                _ => TvLeaseStatus::Returned,
            };
            let tv = ObjId(800 + u32::try_from(id)?);
            let lease = lease_of(id, tv, ObjId(700), alice, status);
            store.tv_leases.insert(id, TvLeaseState::Present(lease));
        }
        let args = json!({ "include_returned_leases": true });
        let frame = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        let list = &frame["rigs"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|row| row["lease_id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=6)
            .rev()
            .chain((7..=10).rev())
            .chain((15..=20).rev())
            .collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(20));
        check_eq!(list["truncated"], json!(true));
        Ok(())
    }

    /// `rig` with a live fill plan `author` filed.
    fn planned(
        mut rig: RigRecord,
        hull: ObjId,
        author: ObjId,
    ) -> Result<RigRecord, Box<dyn std::error::Error>> {
        rig.plans = 1;
        rig.plan = Some(FillPlan {
            no: 1,
            author,
            hull,
            slot: 1,
            site: CanonicalId::new("occator_port")?,
            family: crate::surface::geology::OreFamily::Metals,
            filed_ic: 1_000,
            deadline_ic: 1_000 + PLAN_BOUND_IC_SECS,
            list: vec!["C117".to_owned()],
            steps: vec![PlanStep::Mine { pocket: [20, 52] }],
            cursor: 0,
            passed: Vec::new(),
            state: FillState::Live,
            seq: 1,
            tally: PlanTally::default(),
            notes: Vec::new(),
            side: 256,
        });
        Ok(rig)
    }

    /// The rig's own record, out on the excursion `operator` launched at IC 1,000.
    fn rig_out(
        tv: ObjId,
        hull: ObjId,
        operator: ObjId,
    ) -> Result<RigRecord, Box<dyn std::error::Error>> {
        let mut rig = RigRecord::fresh_unread(tv);
        rig.excursion = Some(Excursion {
            id: ExcursionId {
                tv,
                launch_ic: 1_000,
            },
            operator,
            hull,
            slot: 1,
            site: CanonicalId::new("occator_port")?,
        });
        Ok(rig)
    }

    /// The tick's projection of that excursion, with one log line from before the launch.
    fn projection_out(
        tv: ObjId,
        operator: ObjId,
        rig: &RigRecord,
    ) -> Result<TvRec, Box<dyn std::error::Error>> {
        let mut rec = TvRec::new(tv, 1);
        rec.operator = Some(operator);
        rec.excursion = rig.excursion.as_ref().map(|out| out.id);
        rec.state = TvState::Out;
        rec.site = Some(CanonicalId::new("occator_port")?);
        rec.pose = Some(TvPose {
            x_cm: 12_500,
            y_cm: 24_500,
            heading_mdeg: 90_000,
        });
        rec.run = Some(Box::new(RunView {
            ordinal: 4,
            k: 2,
            cycles: 6,
            due_ic: 3_600,
            addr: "C117".to_owned(),
            good: Some(CanonicalId::new("metal_ore")?),
            stop: false,
            blind: false,
        }));
        rec.push_log(900, "before the launch");
        rec.push_log(1_100, "a reading");
        Ok(rec)
    }

    fn set_rec(tw: &mut mush_testkit::TestWorld, rec: TvRec) {
        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store.tv_recs.insert(rec.tv.0, TvRecState::Present(rec));
        }
    }

    fn set_lease(tw: &mut mush_testkit::TestWorld, lease: TvLease) {
        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .tv_leases
                .insert(lease.lease, TvLeaseState::Present(lease));
        }
    }

    /// The telemetry of `pilot`'s one lease row.
    fn telemetry(
        tw: &mut mush_testkit::TestWorld,
        pilot: ObjId,
    ) -> Result<Value, Box<dyn std::error::Error>> {
        let frame = pull(tw, pilot, json!({ "include_returned_leases": true }))
            .ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        match rows(&frame["rigs"])?.as_slice() {
            [row] => Ok(row["telemetry"].clone()),
            other => Err(format!("one lease row, not {other:?}").into()),
        }
    }

    /// **B-481**: the rig's record outlives a lease. The lessee before never reads the lessee now,
    /// and the lessee now never reads the one before.
    #[test]
    fn a_rigs_telemetry_is_its_own_lessees() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        let rigs = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .excursions
            .clone();
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        let out = planned(rig_out(tv, hull, alice)?, hull, alice)?;
        set_rec(&mut tw, projection_out(tv, alice, &out)?);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;

        // Her own, on the excursion she has open: everything, and no line from before the launch.
        let own = telemetry(&mut tw, alice)?;
        check_eq!(own["state"], json!("out"));
        check_eq!(own["run"]["pocket"], json!("C117"));
        check_eq!(own["plan"]["no"], json!(1));
        check_eq!(
            own["recent_log"]["rows"],
            json!([{ "at_ic": 1_100, "text": "a reading" }])
        );

        // In the bay between two trips of her plan: that excursion's work is not sent, and the
        // plan, which is still live, is.
        let bay = planned(RigRecord::fresh_unread(tv), hull, alice)?;
        commit(&mut tw, &rigs, &RigKey(tv), bay)?;
        let closed = telemetry(&mut tw, alice)?;
        check_eq!(closed["state"], json!("out"));
        check_eq!(closed["run"], Value::Null);
        check_eq!(closed["plan"]["no"], json!(1));
        check_eq!(closed["plan"]["state"], json!("live"));
        check_eq!(closed["recent_log"]["rows"], json!([]));

        // She returns it and Bob leases it. Until his first act the record is still hers.
        set_lease(
            &mut tw,
            lease_of(1, tv, hull, alice, TvLeaseStatus::Returned),
        );
        set_lease(&mut tw, lease_of(2, tv, hull, bob, TvLeaseStatus::Active));
        check_eq!(telemetry(&mut tw, bob)?, Value::Null);
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);

        // Bob files a plan from the bay. The stored record is still hers, and he reads his plan
        // and nothing of hers.
        let bay = planned(RigRecord::fresh_unread(tv), hull, bob)?;
        commit(&mut tw, &rigs, &RigKey(tv), bay)?;
        let filed = telemetry(&mut tw, bob)?;
        check_eq!(filed["plan"]["state"], json!("live"));
        for hers in ["site", "pose", "act", "run"] {
            check_eq!((hers, &filed[hers]), (hers, &Value::Null));
        }
        check_eq!(filed["recent_log"]["rows"], json!([]));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);

        // Bob takes it out: he reads it and she does not.
        let out = rig_out(tv, hull, bob)?;
        set_rec(&mut tw, projection_out(tv, bob, &out)?);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;
        check_eq!(telemetry(&mut tw, bob)?["run"]["pocket"], json!("C117"));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);
        Ok(())
    }

    /// A rig's log is cut to its newest lines, and the row says how many this excursion has.
    #[test]
    fn a_rigs_log_is_cut_to_its_newest_lines() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        let rigs = handles_mut(&mut tw)?.families.excursions.clone();
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        let out = rig_out(tv, hull, alice)?;
        // It has two lines already, one of them from before the launch.
        let mut rec = projection_out(tv, alice, &out)?;
        for n in 1..=10 {
            rec.push_log(1_100 + n, &format!("line {n}"));
        }
        set_rec(&mut tw, rec);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;
        let log = telemetry(&mut tw, alice)?["recent_log"].clone();
        check_eq!(rows(&log)?.len(), MAX_RIG_LOG_LINES);
        check_eq!(log["rows"][0]["text"], json!("line 10"));
        check_eq!(log["total"], json!(11));
        check_eq!(log["truncated"], json!(true));
        Ok(())
    }

    /// **B-481**: a crew member working the rig for its lessee writes the record in their own name,
    /// and the lessee reads it. Anyone else's work is null, though the lease is live.
    #[test]
    fn a_lessee_reads_the_rig_their_crew_works() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let mate = tw.spawn_player("Mate");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        let rigs = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .excursions
            .clone();
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        for (principal, reads) in [(alice, true), (bob, false)] {
            let mut out = rig_out(tv, hull, mate)?;
            out.field_crew = Some(Box::new(SurfaceCrew {
                operation: OperationId {
                    organizer: principal,
                    draft: mush_tactics::detachment::planning::PlanId(1),
                    activation: 1,
                },
                flight: FlightKey {
                    unit: tv,
                    ordinal: 1,
                },
                operator: mate,
                principal,
            }));
            set_rec(&mut tw, projection_out(tv, mate, &out)?);
            commit(&mut tw, &rigs, &RigKey(tv), out)?;
            let seen = telemetry(&mut tw, alice)?;
            if reads {
                check_eq!(seen["run"]["pocket"], json!("C117"));
            } else {
                check_eq!(seen, Value::Null);
            }
        }
        Ok(())
    }

    /// **B-552**: a rig record that does not read is not a rig with nothing written, and a lease that
    /// does not read is not the lack of one. Only the pilot it names is told.
    #[test]
    fn a_rig_whose_record_does_not_read_says_so() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let (tv, hull) = (ObjId(50_001), ObjId(900));
        set_lease(&mut tw, lease_of(1, tv, hull, alice, TvLeaseStatus::Active));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);
        handles_mut(&mut tw)?.families.excursions = foreign_handles()?.families.excursions;
        let dark = json!({ "record_unreadable": true });
        check_eq!(telemetry(&mut tw, alice)?, dark);

        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .tv_leases
            .insert(
                2,
                TvLeaseState::Unreadable {
                    pilot: Some(alice),
                    hull: None,
                    tv: None,
                },
            );
        for (reader, told, total) in [(alice, true, Value::Null), (bob, false, json!(0))] {
            let frame = pull(&mut tw, reader, json!({})).ok_or("the feed answers")?;
            check_eq!(frame["rigs"]["record_unreadable"], json!(told));
            check_eq!(frame["rigs"]["total"], total);
        }
        Ok(())
    }

    /// Stand `tv` on a site's ground.
    fn on_ground(tw: &mut mush_testkit::TestWorld, tv: ObjId) -> TestResult {
        let ground = tw
            .world_mut()
            .create(ObjKind::Room, "Ground", ObjId(1), None)?;
        let pose = mush_sim::data::Pose::passive(mush_sim::passive_rules_value(json!({}))?);
        with_ctx(tw, |ctx| -> Result<(), String> {
            let domain = mush_sim::open_passive_domain(ctx, ground, ground)?;
            mush_sim::place(ctx, tv, domain, pose)
        })?;
        Ok(())
    }

    /// `tv` out on a site from `carrier`, on an excursion `who` launched from slot 1.
    fn at_work(
        tw: &mut mush_testkit::TestWorld,
        tv: ObjId,
        carrier: ObjId,
        who: ObjId,
    ) -> TestResult {
        let out = rig_out(tv, carrier, who)?;
        let mut rec = projection_out(tv, who, &out)?;
        rec.hull = Some(carrier);
        set_rec(tw, rec);
        on_ground(tw, tv)?;
        let rigs = handles_mut(tw)?.families.excursions.clone();
        commit(tw, &rigs, &RigKey(tv), out)
    }

    /// **B-512**: a rig the reader owns has no lease record and is on the list all the same, with
    /// nothing said of a lease. When what says where it is does not read, the list says so.
    #[test]
    fn a_rig_the_reader_owns_is_listed_beside_the_leased_ones() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let ship = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let owned = yard_rig(&mut tw, 2, "SYN-02", PrincipalId::Object(alice))?;
        let leased = ObjId(50_001);
        set_lease(
            &mut tw,
            lease_of(1, leased, ship, alice, TvLeaseStatus::Active),
        );
        // Another person's lease in her ship is not hers to read.
        set_lease(
            &mut tw,
            lease_of(2, ObjId(50_002), ship, bob, TvLeaseStatus::Active),
        );
        at_work(&mut tw, owned, ship, alice)?;

        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows(&frame["rigs"])?;
        check_eq!(frame["rigs"]["total"], json!(2));
        let standings: Vec<Value> = list
            .iter()
            .map(|row| {
                json!([
                    row["tv_id"],
                    row["standing"],
                    row["status"],
                    row["fee_minor"]
                ])
            })
            .collect();
        check_eq!(
            standings,
            [
                json!([leased.to_string(), "lease", "active", 140_000]),
                json!([owned.to_string(), "title", null, null]),
            ]
        );
        let hers = &list[1];
        check_eq!(hers["mark"], json!("SYN-02"));
        check_eq!(hers["hull_name"], json!("Salt Moth"));
        check_eq!(hers["telemetry"]["run"]["pocket"], json!("C117"));
        for of_lease in ["lease_id", "deposit_text", "term_ends_ic", "past_term"] {
            check_eq!((of_lease, &hers[of_lease]), (of_lease, &Value::Null));
        }
        let keys = |row: &Value| row.as_object().map(|row| row.keys().cloned().collect());
        check_eq!(keys(hers), keys(&list[0]) as Option<Vec<String>>);
        let others = pull(&mut tw, bob, json!({})).ok_or("the feed answers")?;
        check_eq!(others["rigs"]["total"], json!(1));

        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .tv_recs
            .insert(owned.0, TvRecState::Unreadable);
        for (reader, told, total) in [(alice, true, Value::Null), (bob, false, json!(1))] {
            let frame = pull(&mut tw, reader, json!({})).ok_or("the feed answers")?;
            check_eq!(rows(&frame["rigs"])?.len(), 1);
            check_eq!(frame["rigs"]["record_unreadable"], json!(told));
            check_eq!(frame["rigs"]["total"], total);
        }
        Ok(())
    }

    /// Lay a bay in `ship`.
    fn lay_bay(
        tw: &mut mush_testkit::TestWorld,
        ship: ObjId,
    ) -> Result<ObjId, Box<dyn std::error::Error>> {
        let bay = tw
            .world_mut()
            .create(ObjKind::Room, "Bay", ObjId(1), None)?;
        let store = tw.world_mut().module_state_mut::<TacsimStore>();
        let held = store.and_then(|store| store.yard.owned.get_mut(&ship));
        let Some(crate::port::owned::Held::Present(owned)) = held else {
            return Err("the ship's row".into());
        };
        let crate::port::owned::OwnedBody::Ship(row) = &mut owned.body else {
            return Err("a ship".into());
        };
        row.rooms.insert(CanonicalId::new("bay")?, bay.0);
        let slot = mush_sim::SlotId::new("rigs").ok_or("a slot")?;
        with_ctx(tw, |ctx| -> Result<(), String> {
            let anchor = mush_sim::SpaceAnchor::MovingObject { host: ship };
            crate::port::hull::declare_space(ctx, bay, anchor)?;
            mush_sim::declare_compartment(ctx, bay, slot, Some(4))
        })?;
        Ok(bay)
    }

    /// Put `rig` in `bay`, from wherever she is.
    fn stow(tw: &mut mush_testkit::TestWorld, bay: ObjId, rig: ObjId) -> TestResult {
        let slot = mush_sim::SlotId::new("rigs");
        with_ctx(tw, |ctx| mush_sim::place_interior(ctx, rig, bay, slot))?;
        Ok(())
    }

    /// The slot and the rig of each row that `who` reads.
    fn slots(
        tw: &mut mush_testkit::TestWorld,
        who: ObjId,
    ) -> Result<Vec<Value>, Box<dyn std::error::Error>> {
        let frame = pull(tw, who, json!({})).ok_or("the feed answers")?;
        let list = rows(&frame["rigs"])?;
        let slot = |row: &Value| json!([row["slot"], row["tv_id"]]);
        Ok(list.iter().map(slot).collect())
    }

    /// The rows of `rigs` in those slots.
    fn in_slots<const N: usize>(rigs: [(u8, ObjId); N]) -> Vec<Value> {
        let slot = |(n, tv): (u8, ObjId)| json!([n, tv.to_string()]);
        rigs.into_iter().map(slot).collect()
    }

    /// `+tv/<slot>` names a rig by the slot of its row, so no two rigs of one ship have the same: an
    /// owned one in the bay leaves out the slot of a lease, that of an owned one that is out, and
    /// that of the owned one before it.
    #[test]
    fn the_rigs_of_one_ship_have_a_slot_each() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let ship = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let mut rig = |n| yard_rig(&mut tw, n, "Rig", PrincipalId::Object(alice));
        let (first, second, out) = (rig(2)?, rig(3)?, rig(4)?);
        let bay = lay_bay(&mut tw, ship)?;
        stow(&mut tw, bay, first)?;
        stow(&mut tw, bay, second)?;
        at_work(&mut tw, out, ship, alice)?;
        let leased = ObjId(50_001);
        let lease = lease_of(1, leased, ship, alice, TvLeaseStatus::Active);
        set_lease(&mut tw, TvLease { slot: 2, ..lease });

        let want = in_slots([(1, out), (2, leased), (3, first), (4, second)]);
        check_eq!(slots(&mut tw, alice)?, want);
        Ok(())
    }

    /// The record of a rig's last trip outlives it. She has the slot she launched from while she is
    /// out and when she is in that bay again, whichever rig was stowed in between, and none in a
    /// workshop, where the slot is free for another.
    #[test]
    fn a_rig_keeps_her_slot_until_she_is_out_of_the_ship() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let ship = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let mut rig = |n| yard_rig(&mut tw, n, "Rig", PrincipalId::Object(alice));
        let (first, second) = (rig(2)?, rig(3)?);
        let bay = lay_bay(&mut tw, ship)?;
        at_work(&mut tw, second, ship, alice)?;
        stow(&mut tw, bay, first)?;
        let hers = in_slots([(1, second), (2, first)]);
        check_eq!(slots(&mut tw, alice)?, hers);
        stow(&mut tw, bay, second)?;
        check_eq!(slots(&mut tw, alice)?, hers);
        // The first had slot 1 herself, before the second did.
        let mut rec = TvRec::new(first, 1);
        rec.hull = Some(ship);
        rec.push_log(800, "an older trip");
        set_rec(&mut tw, rec);
        check_eq!(slots(&mut tw, alice)?, hers);

        // `+bay/berth`, which leaves her record as it is.
        with_ctx(&mut tw, |ctx| mush_sim::unplace(ctx, second, "a berth"))?;
        check_eq!(slots(&mut tw, alice)?, in_slots([(1, first)]));
        let taken = crate::port::tv::live_on_hull(tw.world(), ship);
        let taken: Vec<ObjId> = taken.iter().map(|rig| rig.tv).collect();
        check_eq!(taken, [first]);
        // Nor is the list dark when that record does not read.
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .tv_recs
            .insert(second.0, TvRecState::Unreadable);
        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        check_eq!(frame["rigs"]["record_unreadable"], json!(false));
        Ok(())
    }

    /// **B-552**: a block whose tenure does not read is not open ground. It has a row that says so,
    /// also when the reader asks for their own claims, for it may be theirs.
    #[test]
    fn a_block_whose_tenure_does_not_read_is_not_left_out() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let store = tw.world().module_state::<TacsimStore>().ok_or("a store")?;
        let site = collect_site_entries(tw.world(), store, None)
            .into_iter()
            .next()
            .ok_or("a site")?;
        let args = json!({ "site": site.as_str(), "own_claims_only": true });
        let open = pull(&mut tw, alice, args.clone()).ok_or("the feed answers")?;
        check_eq!(open["claims"]["total"], json!(0));

        handles_mut(&mut tw)?.families.claims = foreign_handles()?.families.claims;
        let dark = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        let list = rows(&dark["claims"])?;
        check_eq!(list.len(), BLOCK_LETTERS.len());
        check_eq!(dark["claims"]["record_unreadable"], json!(false));
        for row in list {
            check_eq!(row["record_unreadable"], json!(true));
            check_eq!(row["site"], json!(site.as_str()));
            for unknown in ["claim", "paper", "place_id"] {
                check_eq!((unknown, &row[unknown]), (unknown, &Value::Null));
            }
        }
        Ok(())
    }

    /// **B-552**: a site record that does not read marks the three lists made from it, whichever
    /// section they are in.
    #[test]
    fn salvage_of_a_site_that_does_not_read_says_so() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        for (dark, total) in [(false, json!(0)), (true, Value::Null)] {
            if dark {
                handles_mut(&mut tw)?.families.sites = foreign_handles()?.families.sites;
            }
            let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
            let salvage = &frame["salvage"];
            for (name, list) in [
                ("known_salvage", &salvage["known_salvage"]),
                ("custody", &salvage["custody"]),
                ("open_fields", &frame["open_fields"]),
            ] {
                check_eq!((name, rows(list)?.len()), (name, 0));
                check_eq!((name, &list["record_unreadable"]), (name, &json!(dark)));
                check_eq!((name, &list["total"]), (name, &total));
            }
        }
        Ok(())
    }

    /// The hulls under tow in space are in the space state. When a document of it does not read, all
    /// of it is held for repair and no such row is found, so `custody` says that rows may be missing.
    #[test]
    fn a_space_state_held_for_repair_marks_the_custody_list_alone() -> TestResult {
        use crate::space::{load_space_kv_entry, space_custody_key};
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        for (held, total) in [(false, json!(0)), (true, Value::Null)] {
            if held {
                let store = tw.world_mut().module_state_mut::<TacsimStore>();
                let key = space_custody_key(mush_sim::DomainId(1));
                load_space_kv_entry(store.ok_or("the store")?, &key, &json!({ "format": 999 }));
            }
            let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
            let salvage = &frame["salvage"];
            check_eq!(salvage["custody"]["record_unreadable"], json!(held));
            check_eq!(salvage["custody"]["total"], total);
            for list in [&salvage["known_salvage"], &frame["open_fields"]] {
                check_eq!(list["record_unreadable"], json!(false));
            }
        }
        Ok(())
    }

    /// A license that does not read is not a missing one.
    #[test]
    fn a_license_that_does_not_read_says_so_and_no_more() -> TestResult {
        let shown = |standing| {
            let row = license_standing_json(standing, 100);
            json!([row["record_unreadable"], row["status"], row["authorized"]])
        };
        check_eq!(
            shown(LicenceStanding::Unreadable),
            json!([true, null, null])
        );
        check_eq!(
            shown(LicenceStanding::Unlicensed),
            json!([false, "unlicensed", false])
        );
        Ok(())
    }

    /// **B-497**: the fee contract's number goes with the player's own claim only.
    #[test]
    fn a_claims_fee_contract_is_its_holders_to_read() -> TestResult {
        let (alice, bob) = (ObjId(7), ObjId(8));
        let tw = enabled_world();
        let tenure = BlockTenure {
            schema: crate::surface::claims::CLAIM_SCHEMA,
            site: CanonicalId::new("occator_port")?,
            letter: "A".to_owned(),
            place: ObjId(70),
            claim: Some(crate::surface::claims::BlockClaim {
                holder: PrincipalId::Object(alice),
                account: None,
                epoch: 0,
                opened_ic: None,
                registered_ic: 100,
                term_start_ic: 100,
                term_end_ic: 200,
                worked_at_term_start: 0,
                discovered_ic: Some(90),
                declared: None,
                fee: Some(4),
                refund: None,
                lapsed_ic: None,
            }),
            paper: None,
        };
        let w = tw.world();
        let row = |reader| build_claim_json(w, &tenure, 150, reader, false);
        check_eq!(row(alice)["claim"]["fee_contract_id"], json!(4));
        check_eq!(row(bob)["claim"]["is_own"], json!(false));
        check_eq!(row(bob)["claim"]["fee_contract_id"], Value::Null);
        Ok(())
    }

    /// **B-553**: a lapsed claim is left out unless asked for, and past the cap the reader's own go
    /// last, then the standing ones. A paper keeps its block's row, without the lapsed claim under it.
    #[test]
    fn a_cut_claim_list_keeps_the_readers_own_and_the_standing_claims() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let claims = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .claims
            .clone();
        let now = tw.world().world_ic_now().at;
        let account = mush_core::AccountId::mint("holder", 1)?;
        let store = tw.world().module_state::<TacsimStore>().ok_or("a store")?;
        let sites = collect_site_entries(tw.world(), store, None);
        let mut blocks: Vec<(CanonicalId, char)> = sites
            .iter()
            .flat_map(|site| BLOCK_LETTERS.map(|letter| (site.clone(), letter)))
            .collect();
        check!(blocks.len() > MAX_CLAIMS + 4, "{} blocks", blocks.len());
        let mut hold = |(site, letter): (CanonicalId, char), holder, lapsed: bool, paper: bool| {
            let mut tenure = BlockTenure::new(site.clone(), letter, ObjId(70));
            tenure.claim = Some(crate::surface::claims::BlockClaim {
                holder: PrincipalId::Object(holder),
                account: Some(account),
                epoch: 0,
                opened_ic: None,
                registered_ic: now - 100,
                term_start_ic: now - 100,
                term_end_ic: now + 100,
                worked_at_term_start: 0,
                discovered_ic: Some(now - 200),
                declared: None,
                fee: Some(4),
                refund: None,
                lapsed_ic: lapsed.then_some(now - 1),
            });
            if paper {
                tenure.paper = Some(crate::surface::claims::BlockPaper {
                    issuer: CanonicalId::new("pallas_syndicate")?,
                    row: CanonicalId::new("occator_outer")?,
                    contract: 9,
                    state: PaperState::Contested,
                    suspended_ic: None,
                });
            }
            commit(&mut tw, &claims, &BlockKey { site, letter }, tenure)
        };
        // Hers is the last block of all; the two before it have lapsed, one with a paper over it.
        let hers = blocks.pop().ok_or("a block")?;
        let papered = blocks.pop().ok_or("a block")?;
        let lapsed = blocks.pop().ok_or("a block")?;
        let standing = blocks.len();
        hold(hers.clone(), alice, false, false)?;
        hold(papered.clone(), bob, true, true)?;
        hold(lapsed, bob, true, false)?;
        for block in blocks {
            hold(block, bob, false, false)?;
        }

        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        let list = &frame["claims"];
        check_eq!(rows(list)?.len(), MAX_CLAIMS);
        check_eq!(list["truncated"], json!(true));
        check_eq!(list["total"], json!(standing + 2));
        check_eq!(list["rows"][0]["block"], json!(hers.1.to_string()));
        check!(list["rows"][0]["port_name"].is_string(), "{list}");
        check_eq!(
            list["rows"][0]["claim"]["holder"],
            json!({ "kind": "object", "id": alice.to_string(), "name": "Alice" })
        );
        check_eq!(name_faults(&frame), Vec::<String>::new());

        let site = json!({ "site": papered.0.as_str() });
        let frame = pull(&mut tw, alice, site.clone()).ok_or("the feed answers")?;
        let under = rows(&frame["claims"])?
            .iter()
            .find(|row| row["block"] == json!(papered.1.to_string()))
            .ok_or("the papered block")?;
        check_eq!(under["claim"], Value::Null);
        check_eq!(under["paper"]["contract_id"], json!(9));

        let mut asked = site;
        asked["include_lapsed_claims"] = json!(true);
        let frame = pull(&mut tw, alice, asked).ok_or("the feed answers")?;
        let list = rows(&frame["claims"])?;
        check_eq!(list.len(), BLOCK_LETTERS.len());
        let last = list.last().ok_or("a row")?;
        check_eq!(last["claim"]["live"], json!(false));
        check_eq!(last["claim"]["lapsed_ic"], json!(now - 1));
        Ok(())
    }

    /// An operation `organizer` set up, its slots `crew`'s characters in units 901 and up. The first
    /// leads.
    fn operation_of(
        organizer: ObjId,
        carrier: ObjId,
        crew: &[ObjId],
    ) -> Result<crate::detachment::sortie::OperationRecord, Box<dyn std::error::Error>> {
        use mush_tactics::detachment::planning::{Plan, PlanId, PlannedController, SlotPlan};
        let mut slots = Vec::new();
        for (n, who) in (1_u16..).zip(crew) {
            slots.push(SlotPlan {
                slot: mush_tactics::detachment::roster::Slot::new(n)?,
                unit: Some(ObjId(900 + u32::from(n))),
                controller: PlannedController::Player { character: *who },
                role: None,
                mind: None,
            });
        }
        let plan = Plan {
            carrier,
            slots,
            npc_commander: None,
            financial_terms: None,
            work_point: None,
        };
        let began = mush_core::ClockStamp {
            clock: mush_core::ClockRef::WorldIc { generation: 1 },
            at: 1_000,
        };
        let mut roster = crate::detachment::activation::ActiveDetachment {
            schema: 1,
            organizer,
            draft: PlanId(1),
            detachment: 0,
            revision: 1,
            source_revision: 1,
            plan_hash: plan.material_hash()?,
            plan,
            duty: crate::detachment::crew::CrewDuty::Combat,
            npc_terms: std::collections::BTreeMap::new(),
            activated_at: began.clone(),
            closed_at: None,
        };
        roster.detachment = crate::detachment::activation::detachment_id(roster.reference())?;
        Ok(crate::detachment::sortie::OperationRecord {
            schema: 1,
            id: OperationId::of(&roster),
            roster,
            began,
            ended: None,
            flights: Vec::new(),
            command: None,
            orders: None,
        })
    }

    /// The field `operation` fights at Occator Rim from `carrier`, as it was admitted: under
    /// `leader`, with `aboard` in her.
    fn field_of(
        operation: &crate::detachment::sortie::OperationRecord,
        leader: ObjId,
        carrier: ObjId,
        aboard: Vec<ObjId>,
    ) -> Result<FieldLive, Box<dyn std::error::Error>> {
        let party = crate::arena::PartyId::nth(0).ok_or("party A")?;
        Ok(FieldLive {
            format: crate::field::record::FIELD_LIVE_FORMAT,
            field: crate::surface::site_record::FieldId {
                site: CanonicalId::new("occator_port")?,
                ordinal: 1,
            },
            opened_ic: 100,
            segment: 1,
            at_ms: 0,
            parties: vec![FieldParty {
                party,
                key: PartyKey::Operation {
                    operation: operation.id,
                },
                leader: Some(leader),
                stance_hostile: Vec::new(),
                director: false,
            }],
            units: vec![FieldUnit {
                unit: carrier,
                party,
                pilot: None,
                epoch: None,
                aboard,
                arrived: true,
                away: None,
            }],
            homes: Vec::new(),
            fire: None,
            owed_exits: Vec::new(),
            held: Vec::new(),
            tally: Vec::new(),
            carried: Vec::new(),
        })
    }

    /// Seat each of `seats` at a station of its name aboard `hull`.
    fn crew_stations(
        tw: &mut mush_testkit::TestWorld,
        hull: ObjId,
        seats: &[(&str, ObjId)],
    ) -> TestResult {
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: mush_core::GOD,
            switches: mush_core::SwitchSet::default(),
            args: mush_core::ParsedArgs::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some(SmolStr::new(crate::store::NS)),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        let channels = BTreeSet::from([mush_core::ChannelId::new("comms").ok_or("a channel id")?]);
        for (name, who) in seats {
            let station = mush_sim::StationId::new(name).ok_or("a station id")?;
            mush_sim::declare_station(&mut ctx, hull, &station, name, &channels, None, 1)
                .map_err(|e| format!("the station: {e}"))?;
            mush_sim::commands::assign_station(&mut ctx, hull, &station, *who)
                .map_err(|e| format!("the seat: {e}"))?;
        }
        Ok(())
    }

    /// Write `who`'s crew record at `location`.
    fn crew_at(tw: &mut mush_testkit::TestWorld, who: ObjId, location: crew::CrewLocation) {
        crew::hold_for_tests(
            tw.world_mut(),
            crew::CrewRecord {
                format: crew::CREW_FORMAT,
                character: who,
                location,
                condition: crew::CrewCondition::Fit,
                at_ic: 50,
                organizer: None,
                extraction: None,
                treatment: None,
                resolve_permille: None,
            },
        );
    }

    /// How many fields `reader`'s client is shown.
    fn fields_shown(
        tw: &mut mush_testkit::TestWorld,
        reader: ObjId,
    ) -> Result<usize, Box<dyn std::error::Error>> {
        let frame = pull(tw, reader, json!({})).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        Ok(rows(&frame["active_fields"])?.len())
    }

    /// **B-545**: a field's party is the one `+field` names. It follows the operation's current
    /// leader, not the one written at admission. Of the people aboard the carrier at admission, only
    /// crew who are still aboard are told anything: a captive is not, held, released or gone.
    #[test]
    fn a_fields_party_follows_its_leader_and_is_kept_from_a_captive() -> TestResult {
        let mut tw = wired_world();
        let old = tw.spawn_player("Old");
        let new = tw.spawn_player("New");
        let mate = tw.spawn_player("Mate");
        let gunner = tw.spawn_player("Gunner");
        let ashore = tw.spawn_player("Ashore");
        let captive = tw.spawn_player("Captive");
        let taken = tw.spawn_player("Taken");
        let passenger = tw.spawn_player("Passenger");
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", ObjId(1), None)?;
        let dock = tw
            .world()
            .get(mate)
            .and_then(|o| o.location)
            .ok_or("a room")?;
        for who in [mate, gunner, captive, taken, passenger] {
            tw.world_mut().move_to(who, carrier)?;
        }
        // The mate and the one ashore hold stations; the gunner and the one taken hold slots.
        crew_stations(&mut tw, carrier, &[("mate", mate), ("purser", ashore)])?;
        let operation = operation_of(old, carrier, &[new, gunner, taken])?;
        let operations = tw
            .world()
            .module_state::<SortieHandles>()
            .ok_or("sortie handles")?
            .operations
            .clone();
        let aboard = vec![mate, gunner, ashore, captive, taken, passenger];
        let live = field_of(&operation, old, carrier, aboard)?;
        commit(&mut tw, &operations, &operation.id.clone(), operation)?;
        if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
            book.host_for_test(live);
        }
        let captured = crew::CrewLocation::Captured {
            carrier,
            captor: old,
            since_ic: 50,
        };
        for who in [captive, taken] {
            crew_at(&mut tw, who, captured.clone());
        }

        for (reader, parties, who) in [
            (new, 1, "the leader now"),
            (old, 0, "the leader replaced"),
            (mate, 1, "crew at a station aboard"),
            (gunner, 1, "crew of the operation aboard"),
            (ashore, 0, "crew who has left her"),
            (captive, 0, "a captive aboard"),
            (taken, 0, "a captive who holds a slot"),
            (passenger, 0, "a passenger"),
        ] {
            check_eq!((who, fields_shown(&mut tw, reader)?), (who, parties));
        }
        // `+ship/release` leaves the captive aboard and `+sortie/extract` puts them in a port. The
        // row lists them through both.
        crew_at(
            &mut tw,
            captive,
            crew::CrewLocation::Carrier { hull: carrier },
        );
        check_eq!(fields_shown(&mut tw, captive)?, 0);
        let port = SmolStr::new_static("ceres_port");
        crew_at(&mut tw, captive, crew::CrewLocation::Port { port });
        tw.world_mut().move_to(captive, dock)?;
        check_eq!(fields_shown(&mut tw, captive)?, 0);
        // `+field` agrees about the two leaders.
        for (reader, stands) in [(new, true), (old, false)] {
            let events = tw.run(reader, "+field");
            let said = tw.seen_by(&events, reader).join("\n");
            check_eq!(said.contains(crate::field::NO_FIELD), !stands);
        }

        // B-552: when the operation does not read, nobody can tell who leads it. The leader has no
        // row, and the list says that it is not whole. It says the same to a stranger, so nothing in
        // it tells the two apart.
        let foreign = wired_world()
            .world()
            .module_state::<SortieHandles>()
            .cloned()
            .ok_or("sortie handles")?;
        *tw.world_mut()
            .module_state_mut::<SortieHandles>()
            .ok_or("sortie handles")? = foreign;
        for reader in [new, passenger] {
            let args = json!({ "sections": ["active_fields"] });
            let frame = pull(&mut tw, reader, args).ok_or("the feed answers")?;
            check_eq!(
                frame["active_fields"],
                json!({ "rows": [], "total": null, "truncated": false, "record_unreadable": true })
            );
        }
        Ok(())
    }

    /// **B-557**: the sample of what `port_operations.json` has no example of: a rig at work under
    /// a plan, a rig the reader owns, a block with a paper over it, and a field that is running.
    #[test]
    fn the_field_sample_matches_the_live_frame() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let now = tw.world().world_ic_now().at;
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Salt Moth", ObjId(1), None)?;
        let tv = tw
            .world_mut()
            .create(ObjKind::Thing, "OWP-TV-01", ObjId(1), None)?;
        let place = tw
            .world_mut()
            .create(ObjKind::Thing, "Block C", ObjId(1), None)?;

        set_lease(
            &mut tw,
            lease_of(1, tv, carrier, alice, TvLeaseStatus::Active),
        );
        let out = planned(rig_out(tv, carrier, alice)?, carrier, alice)?;
        set_rec(&mut tw, projection_out(tv, alice, &out)?);
        let families = handles_mut(&mut tw)?.families.clone();
        commit(&mut tw, &families.excursions, &RigKey(tv), out)?;
        let own = PrincipalId::Object(alice);
        let ship = yard_ship(&mut tw, 1, "Brine Lark", own.clone())?;
        let owned = yard_rig(&mut tw, 2, "SYN-02", own)?;
        at_work(&mut tw, owned, ship, alice)?;

        let site = CanonicalId::new("occator_port")?;
        let mut tenure = BlockTenure::new(site.clone(), 'C', place);
        tenure.paper = Some(crate::surface::claims::BlockPaper {
            issuer: CanonicalId::new("pallas_syndicate")?,
            row: CanonicalId::new("occator_outer")?,
            contract: 9,
            state: PaperState::Suspended,
            suspended_ic: Some(now - 100),
        });
        commit(
            &mut tw,
            &families.claims,
            &BlockKey { site, letter: 'C' },
            tenure,
        )?;

        let operation = operation_of(alice, carrier, &[alice])?;
        let live = field_of(&operation, alice, carrier, vec![alice])?;
        let operations = tw
            .world()
            .module_state::<SortieHandles>()
            .ok_or("sortie handles")?
            .operations
            .clone();
        commit(&mut tw, &operations, &operation.id.clone(), operation)?;
        if let Some(book) = tw.world_mut().module_state_mut::<FieldBook>() {
            book.host_for_test(live);
        }
        let args = json!({ "sections": ["rigs", "claims", "active_fields"] });
        let frame = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        check_eq!(frame["rigs"]["rows"][1]["standing"], json!("title"));
        crate::port_feed_wire::port_sample::hold_sample(
            "port_operations_field.json",
            &frame,
            &[
                "/rigs/rows/0/telemetry/plan",
                "/rigs/rows/0/telemetry/run",
                "/claims/rows/0/paper",
                "/active_fields/rows/0/party_units",
            ],
        )?;
        Ok(())
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortOperationsQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_OPERATIONS_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_OPERATIONS_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_OPERATIONS_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Drill", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortOperationsQuery;

        check!(
            handler
                .query(w, alice, &json!({ "unknown_param": 1 }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({
                        "site": "occator_port",
                        "own_claims_only": true,
                        "include_returned_leases": true,
                        "include_closed_tickets": true
                    })
                )
                .is_ok()
        );
        Ok(())
    }

    #[test]
    fn isolates_rigs_and_projects_live_tv_telemetry() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let hull = tw
            .world_mut()
            .create(ObjKind::Thing, "Dray-P", alice, None)?;
        let tv_active = tw
            .world_mut()
            .create(ObjKind::Thing, "TV-01", alice, None)?;
        let tv_returned = tw
            .world_mut()
            .create(ObjKind::Thing, "TV-02", alice, None)?;

        let active_lease = TvLease {
            schema: TV_LEASE_SCHEMA,
            lease: 101,
            tv: tv_active,
            mark: "OWP-TV-01".to_owned(),
            pilot: alice,
            hull,
            slot: 1,
            hold: 501,
            fee_minor: 140_000,
            deposit_minor: 500_000,
            term_secs: 168 * 86_400,
            leased_at_ic: 100,
            term_ends_ic: 10_000,
            terms_paid: 1,
            status: TvLeaseStatus::Active,
            ended_at_ic: None,
            repossessed: false,
            written_off: false,
            wreck_aboard_ic: None,
            loans_issued: true,
        };
        let returned_lease = TvLease {
            lease: 102,
            tv: tv_returned,
            mark: "OWP-TV-02".to_owned(),
            slot: 2,
            status: TvLeaseStatus::Returned,
            ended_at_ic: Some(500),
            ..active_lease.clone()
        };
        let mut rec = TvRec::new(tv_active, 1);
        let out = rig_out(tv_active, hull, alice)?;
        rec.schema = TV_REC_SCHEMA;
        rec.operator = Some(alice);
        rec.excursion = out.excursion.as_ref().map(|out| out.id);
        rec.state = TvState::Out;
        rec.site = Some(CanonicalId::new("occator_port")?);
        rec.pose = Some(TvPose {
            x_cm: 12_500,
            y_cm: 24_500,
            heading_mdeg: 90_000,
        });
        rec.act = Some(ActView {
            ordinal: 3,
            kind: ActKind::Scan,
            due_ic: 2_500,
        });
        rec.run = Some(Box::new(RunView {
            ordinal: 4,
            k: 2,
            cycles: 6,
            due_ic: 3_600,
            addr: "C117".to_owned(),
            good: Some(CanonicalId::new("metal_ore")?),
            stop: false,
            blind: false,
        }));
        for i in 1..=12_i64 {
            rec.log.push(TvLogLine {
                at_ic: 1_000 + i * 100,
                text: format!("log {i}"),
            });
        }

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .tv_leases
                .insert(active_lease.lease, TvLeaseState::Present(active_lease));
            store
                .tv_leases
                .insert(returned_lease.lease, TvLeaseState::Present(returned_lease));
            store.tv_recs.insert(tv_active.0, TvRecState::Present(rec));
        }
        let rigs = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .excursions
            .clone();
        commit(&mut tw, &rigs, &RigKey(tv_active), out)?;

        let alice_active = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        let rigs = rows(&alice_active["rigs"])?;
        check_eq!(rigs.len(), 1);
        check_eq!(rigs[0]["mark"], json!("OWP-TV-01"));
        check_eq!(rigs[0]["telemetry"]["state"], json!("out"));
        check_eq!(rigs[0]["telemetry"]["run"]["pocket"], json!("C117"));
        // The newest lines, the last one first, and how many the excursion has.
        let log = &rigs[0]["telemetry"]["recent_log"];
        check_eq!(rows(log)?.len(), MAX_RIG_LOG_LINES);
        check_eq!(log["rows"][0]["text"], json!("log 12"));
        check_eq!(log["total"], json!(12));
        check_eq!(log["truncated"], json!(true));

        let alice_all = pull(&mut tw, alice, json!({ "include_returned_leases": true }))
            .ok_or("the feed answers")?;
        check_eq!(rows(&alice_all["rigs"])?.len(), 2);

        // Bob must never see Alice's leased rigs.
        let bob_frame = pull(&mut tw, bob, json!({})).ok_or("the feed answers")?;
        check_eq!(rows(&bob_frame["rigs"])?.len(), 0);
        check_eq!(bob_frame["rigs"]["total"], json!(0));
        Ok(())
    }

    #[test]
    fn site_record_projection_hides_staff_truth_and_isolates_salvage() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", alice, None)?;
        let wreck = tw.world_mut().create(ObjKind::Thing, "Wreck", bob, None)?;
        let site_id = CanonicalId::new("occator_port")?;

        let rec = SiteRecord {
            schema: SITE_RECORD_SCHEMA,
            site: site_id.clone(),
            ordinal: 2,
            promoted: Some(Promotion {
                ordinal: 2,
                at_ic: 1_234,
                by: PromotedBy::Fire {
                    pilot: bob,
                    shooter: wreck,
                    target: carrier,
                },
                settled: Vec::new(),
                exits: Vec::new(),
            }),
            demoted_ic: None,
            units: vec![LeftUnit {
                unit: wreck,
                pose: SitePose::at_cell(10, 20),
                condition: LeftCondition::Wreck,
                epoch: None,
                left_ic: 900,
            }],
            objects: vec![GroundObject {
                id: 1,
                pose: SitePose::at_cell(12, 22),
                footprint: 1,
                kind: GroundKind::Remains {
                    of: Some(wreck),
                    mass_kg: 5_000,
                    merged: 1,
                },
                left_ic: 900,
            }],
            next_object: 1,
            known: vec![KnownSalvage {
                principal: alice,
                seen_ic: 1_000,
                items: vec![KnownItem(KnownWhat::Wreck, 10, 20)],
            }],
            side: 256,
            tows: crate::surface::tow::Tows::default(),
            custody: vec![SalvageCustody {
                hull: wreck,
                holder: alice,
                carrier,
                recovered_by: alice,
                recovered_ic: 1_100,
                left_ic: Some(900),
                claim: ClaimSeam::Owed,
                operation: None,
                pin: None,
                file: None,
                told: Vec::new(),
                evidence: Vec::new(),
                at_risk: Vec::new(),
            }],
            unlawful: Vec::new(),
            proven_unlawful: Vec::new(),
            land_grants: Vec::new(),
            consent_asks: Vec::new(),
            pending: Vec::new(),
            matter: crate::surface::site_record::SiteMatter::default(),
        };

        let w = &tw.engine().world;
        let known = build_known_salvage_json(w, alice, &site_id, &rec).ok_or("her salvage")?;
        let open = build_open_field_json(w, &site_id, &rec).ok_or("the field")?;
        // Must NEVER include `promoted.by` (who fired or marked is private).
        check!(open.get("by").is_none());
        check_eq!(name_faults(&json!([known, open])), Vec::<String>::new());

        // Bob must not see Alice's surveyed salvage, and NEVER the raw un-surveyed units/objects.
        check!(build_known_salvage_json(w, bob, &site_id, &rec).is_none());

        // The same through the engine, with more taken than one frame carries: a full record at
        // each of two sites. Bob's one is in no count of hers.
        let hers = rec.custody.first().cloned().ok_or("her custody")?;
        let sites = handles_mut(&mut tw)?.families.sites.clone();
        for (at, site) in [site_id, CanonicalId::new("ahuna_port")?]
            .into_iter()
            .enumerate()
        {
            let custody = (0..32_u32)
                .map(|n| {
                    let holder = if at == 1 && n == 31 { bob } else { alice };
                    SalvageCustody {
                        hull: ObjId(5_000 + n),
                        holder,
                        recovered_by: holder,
                        recovered_ic: 1_100 + i64::from(n),
                        ..hers.clone()
                    }
                })
                .collect();
            let full = SiteRecord {
                site: site.clone(),
                custody,
                ..rec.clone()
            };
            commit(&mut tw, &sites, &SiteKey(site), full)?;
        }
        for (reader, known, sent, total) in [(alice, 2, MAX_CUSTODY_ROWS, 63), (bob, 0, 1, 1)] {
            let frame = pull(&mut tw, reader, json!({})).ok_or("the feed answers")?;
            let salvage = &frame["salvage"];
            check_eq!(rows(&salvage["known_salvage"])?.len(), known);
            check_eq!(rows(&frame["open_fields"])?.len(), 2);
            check_eq!(rows(&salvage["custody"])?.len(), sent);
            check_eq!(salvage["custody"]["total"], json!(total));
            check_eq!(salvage["custody"]["truncated"], json!(total > sent));
            check_eq!(name_faults(&frame), Vec::<String>::new());
            let last = &salvage["custody"]["rows"][0];
            check_eq!(last["roles"], json!(["custodian"]));
            check_eq!(last["recovered_ic"], json!(1_131));
            check_eq!(last["in_space"], json!(false));
            // Nothing is filed, so there is no window to say anything of.
            for of_claim in [
                "contract_id",
                "window_ends_utc",
                "window_paused",
                "contest_count",
            ] {
                check_eq!(last[format!("claim_{of_claim}")], Value::Null);
            }
        }
        // The `site` parameter asks of the salvage and of the open fields too.
        let args = json!({ "site": "ahuna_port" });
        let one = pull(&mut tw, alice, args).ok_or("the feed answers")?;
        check_eq!(one["salvage"]["custody"]["total"], json!(31));
        check_eq!(one["open_fields"]["total"], json!(1));
        Ok(())
    }

    #[test]
    fn isolates_actor_tickets_and_filters_closed_ones() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let _ = tw.run(alice, "+request Need clearance check=please verify");
        let _ = tw.run(bob, "+request Bob private request=secret");

        let args = json!({ "sections": ["tickets"] });
        let alice_frame = pull(&mut tw, alice, args.clone()).ok_or("the feed answers")?;
        let bob_frame = pull(&mut tw, bob, args).ok_or("the feed answers")?;

        let alice_tickets = rows(&alice_frame["tickets"])?;
        let bob_tickets = rows(&bob_frame["tickets"])?;
        check_eq!(alice_tickets.len(), 1);
        check_eq!(bob_tickets.len(), 1);
        check_eq!(alice_tickets[0]["is_opener"], json!(true));
        check!(
            alice_tickets[0]["title"]
                .as_str()
                .is_some_and(|t| t.contains("Need clearance check"))
        );
        check!(
            bob_tickets[0]["title"]
                .as_str()
                .is_some_and(|t| t.contains("Bob private request"))
        );
        Ok(())
    }

    /// **B-554**: sixteen tickets with comments at their limit used to refuse the whole frame. Each
    /// comment is now a preview that says so, and a ticket carries the names `+jobs` prints.
    #[test]
    fn long_tickets_do_not_cost_the_reader_the_frame() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let long = "\u{2014}".repeat(mush_jobs::MAX_JOB_COMMENT_BYTES / 3);
        for n in 1..=16 {
            let _ = tw.run(alice, &format!("+request Ticket {n}={long}"));
        }
        let _ = tw.run(ObjId(1), "+job/assign 1=#1");
        let frame = pull(&mut tw, alice, json!({})).ok_or("the feed answers")?;
        check!(frame["license"].is_object(), "{frame}");
        check_eq!(name_faults(&frame), Vec::<String>::new());
        let list = rows(&frame["tickets"])?;
        check_eq!(list.len(), 16);
        let find = |id: u64| list.iter().find(|row| row["id"] == json!(id));
        let waiting = find(2).ok_or("ticket 2")?;
        check_eq!(waiting["latest_comment"]["text_truncated"], json!(true));
        let text = waiting["latest_comment"]["text"].as_str().ok_or("a text")?;
        check!(text.len() <= 512 && long.starts_with(text), "{text}");
        check_eq!(waiting["opener_name"], json!("Alice"));
        check_eq!(waiting["assignee_name"], Value::Null);
        let taken = find(1).ok_or("ticket 1")?;
        let staff = display_name(tw.world(), ObjId(1));
        check_eq!(taken["assignee_name"], json!(staff));
        let events = tw.run(alice, "+jobs");
        let printed = tw.seen_by(&events, alice).join("\n");
        check!(printed.contains(&format!("Alice / {staff}")), "{printed}");
        Ok(())
    }

    /// **B-553**: forty open tickets do not fit. The frame says that there are forty, and a closed one
    /// takes no open one's place.
    #[test]
    fn a_cut_ticket_list_says_so_and_keeps_the_open_ones() -> TestResult {
        let mut tw = enabled_world();
        let staff = ObjId(1);
        for n in 1..=41 {
            let _ = tw.run(staff, &format!("+request Ticket {n}=please"));
        }
        let _ = tw.run(staff, "+job/approve 41=done");
        let all = json!({ "include_closed_tickets": true });
        let frame = pull(&mut tw, staff, all).ok_or("the feed answers")?;
        let list = &frame["tickets"];
        check_eq!(rows(list)?.len(), MAX_TICKETS);
        check_eq!(list["total"], json!(41));
        check_eq!(list["truncated"], json!(true));
        check!(
            rows(list)?.iter().all(|row| row["status"] == json!("open")),
            "{list}"
        );
        Ok(())
    }
}
