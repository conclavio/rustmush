//! **Structured port operations, prospecting license, rigs, mining claims,
//! surveyed salvage, active fields, and player tickets feed** (`port.operations`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render prospecting license status, leased terrain vehicles and live surface
//! telemetry, public block claims/tenure, strictly actor-scoped surveyed salvage
//! and custody records, active tactical fields the actor participates in, and
//! actor-scoped support/job tickets without regex-scraping `+license`, `+tv`,
//! `+registry`, `+salvage`, `+field`, or `+jobs`.
//!
//! Privacy boundaries enforced unconditionally:
//! - `SiteRecord.units`, `SiteRecord.objects`, and `SiteRecord.promoted.by` are
//!   objective staff truth (Q-CF-28) and are NEVER projected here.
//! - `salvage.known_salvage` includes ONLY the actor's own surveyed `KnownSalvage`
//!   row; `salvage.custody` includes ONLY hulls held by the actor.
//! - `claims` project ONLY public `BlockTenure` metadata (never pocket counts or
//!   ore reserves).
//! - `rigs[].telemetry` is the lessee's own: a rig's record is keyed by the rig and
//!   outlives a lease, so it goes only to the live lease whose lessee, or crew
//!   working for them, wrote it. The run and the log go only while the excursion
//!   they were written on is open. The plan goes to the lessee who filed it, as
//!   `+tv` shows it, in the bay between trips too.
//! - `active_fields` include ONLY running fields where the actor leads a party now
//!   (as `+field` asks it), pilots a unit, or is crew aboard an admitted
//!   carrier. A captive, a passenger or a visitor aboard one gets nothing.
//! - `jobs` include ONLY tickets opened by or assigned to the actor.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.operations`.

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_jobs::{Job, JobStatus, jobs_for_actor};
use mush_org::{OrgStore, PrincipalId};
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::{check_keyframe_size, decode_closed_params, resolve_actor_venue};
use crate::field::{FieldBook, FieldLive, FieldUnit, crew, parties};
use crate::port::board::money;
use crate::port::coop::{name_of, port_name};
use crate::port::def::BLOCK_LETTERS;
use crate::port::families::PortHandles;
use crate::port::licence::{self, Licence, LicenceStanding};
use crate::port::market::port_of_venue;
use crate::port::readiness::report_ports;
use crate::port::ship::is_crew_of;
use crate::port::site_map::excursion_log;
use crate::port::tv::{TvLease, TvLeaseStatus};
use crate::store::TacsimStore;
use crate::surface::claims::{BlockKey, BlockTenure, PaperState};
use crate::surface::excursion::{
    ExcursionId, PlanView, RigKey, RigRecord, TvRec, TvRecState, TvState,
};
use crate::surface::plan::plan_view_for;
use crate::surface::retrieval::principal_name;
use crate::surface::salvage::{ClaimSeam, SalvageCustody};
use crate::surface::site_record::{KnownSalvage, SiteKey, SiteRecord};
use crate::surface::tick::projection_of_plan;

/// Pulled panel feed returning live operations state (prospecting license,
/// terrain vehicles, public mining claims, actor-scoped salvage/custody,
/// active fields, and actor-scoped tickets).
pub const PORT_OPERATIONS_FEED: &str = "port.operations";

/// Schema version for `port.operations`.
pub const PORT_OPERATIONS_SCHEMA_VERSION: u32 = 1;

/// Maximum outbound keyframe byte size for `port.operations`.
const MAX_OPERATIONS_KEYFRAME_BYTES: usize = 128 * 1024;
/// Maximum terrain vehicle leases returned per frame.
const MAX_RIG_LEASES: usize = 16;
/// Maximum recent rig log lines returned per rig.
const MAX_RIG_LOG_LINES: usize = 8;
/// Maximum public mining claims returned per frame.
const MAX_CLAIMS: usize = 64;
/// Maximum salvage custody records returned per frame.
const MAX_CUSTODY_ROWS: usize = 32;
/// Maximum actor-scoped tickets returned per frame.
const MAX_JOBS: usize = 32;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortOperationsParams {
    #[serde(default)]
    site: Option<String>,
    #[serde(default)]
    own_claims_only: Option<bool>,
    #[serde(default)]
    include_returned_leases: Option<bool>,
    #[serde(default)]
    include_closed_jobs: Option<bool>,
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

impl QueryHandler for PortOperationsQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port operations query.";
        let parsed: PortOperationsParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        let data = build_port_operations_frame(None, w, actor, &parsed);
        check_keyframe_size(
            &data,
            MAX_OPERATIONS_KEYFRAME_BYTES,
            "Port operations payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_OPERATIONS_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port operations query.";
        let parsed: PortOperationsParams =
            decode_closed_params(context.world(), actor, params, BAD_QUERY)?;
        let data = build_port_operations_frame(Some(context), context.world(), actor, &parsed);
        check_keyframe_size(
            &data,
            MAX_OPERATIONS_KEYFRAME_BYTES,
            "Port operations payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_OPERATIONS_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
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

fn build_license_json(w: &World, store: &TacsimStore, actor: ObjId, now_ic: i64) -> Value {
    let standing = licence::licence_standing(w, actor, now_ic);
    let own_record: Option<&Licence> = match licence::gateway_account(w, actor) {
        Some(acct) => match store.licence_state(acct) {
            licence::LicenceState::Present(rec) if rec.holder == actor => Some(rec),
            _ => None,
        },
        None => store.licence_of_holder(actor),
    };

    let (status, authorized, expires_ic, lapses_ic, remaining_ic_secs) = match standing {
        LicenceStanding::Unlicensed => ("unlicensed", false, None, None, None),
        LicenceStanding::InForce {
            expires_ic,
            lapses_ic,
        } => (
            "in_force",
            true,
            Some(expires_ic),
            Some(lapses_ic),
            Some(expires_ic.saturating_sub(now_ic).max(0)),
        ),
        LicenceStanding::Grace {
            expired_ic,
            lapses_ic,
        } => (
            "grace",
            true,
            Some(expired_ic),
            Some(lapses_ic),
            Some(lapses_ic.saturating_sub(now_ic).max(0)),
        ),
        LicenceStanding::Lapsed { at_ic } => ("lapsed", false, None, Some(at_ic), Some(0)),
        LicenceStanding::Suspended => ("suspended", false, None, None, None),
        LicenceStanding::Other => ("other_character", false, None, None, None),
        LicenceStanding::Unreadable => ("unreadable", false, None, None, None),
    };

    json!({
        "status": status,
        "authorized": authorized,
        "expires_ic": expires_ic,
        "lapses_ic": lapses_ic,
        "remaining_ic_secs": remaining_ic_secs,
        "issuer": own_record.map(|r| r.issuer.as_str()),
        "entitlement_account_id": own_record.map(|r| r.entitlement),
        "terms_bought": own_record.map(|r| r.terms),
        "first_bought_ic": own_record.map(|r| r.first_bought_ic),
        "last_contract_id": own_record.map(|r| r.contract),
    })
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
    let rig: Option<&RigRecord> = ctx.and_then(|hook| {
        let handles = w.module_state::<PortHandles>()?;
        hook.action_state(&handles.families.excursions, &RigKey(lease.tv))
            .ok()
            .flatten()
    });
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
        return Some(build_tv_rec_json(&fresh, Some(&plan), None, now_ic));
    };
    let open = rig
        .and_then(|rig| rig.excursion.as_ref())
        .map(|excursion| excursion.id);
    Some(build_tv_rec_json(rec, plan.as_ref(), open, now_ic))
}

/// `open` is the rig's open excursion: the run and the log are that excursion's or empty. `plan` is
/// the reader's own; it outlives an excursion, since a plan makes several trips.
fn build_tv_rec_json(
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
    let recent_log: Vec<Value> = open
        .map_or_else(Vec::new, |open| excursion_log(rec, open))
        .into_iter()
        .rev()
        .take(MAX_RIG_LOG_LINES)
        .rev()
        .map(|l| {
            json!({
                "at_ic": l.at_ic,
                "text": l.text.as_str(),
            })
        })
        .collect();

    json!({
        "record_unreadable": false,
        "state": tv_state_label(rec.state),
        "site": rec.site.as_ref().map(CanonicalId::as_str),
        "pose": pose_json,
        "act": act_json,
        "run": run_json,
        "plan": plan_json,
        "waypoint_count": rec.leg.as_ref().map_or(0, |l| l.waypoints.len()),
        "recent_log": recent_log,
    })
}

fn build_rig_lease_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    lease: &TvLease,
    now_ic: i64,
) -> Value {
    let past_term = lease.status == TvLeaseStatus::Active && now_ic >= lease.term_ends_ic;
    let remaining_term_ic_secs = if lease.status == TvLeaseStatus::Active {
        lease.term_ends_ic.saturating_sub(now_ic).max(0)
    } else {
        0
    };
    let telemetry = build_telemetry_json(ctx, w, store, actor, lease, now_ic);
    json!({
        "lease_id": lease.lease,
        "tv_id": lease.tv.to_string(),
        "tv_name": name_of(w, lease.tv),
        "mark": lease.mark.as_str(),
        "hull_id": lease.hull.to_string(),
        "hull_name": name_of(w, lease.hull),
        "slot": lease.slot,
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
        "telemetry": telemetry,
    })
}

fn build_rigs_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    now_ic: i64,
    include_returned: bool,
) -> Vec<Value> {
    let mut leases: Vec<&TvLease> = store
        .tv_leases_of(actor)
        .filter(|l| include_returned || l.status != TvLeaseStatus::Returned)
        .collect();
    leases.sort_by_key(|l| (l.slot, l.lease));
    leases
        .into_iter()
        .take(MAX_RIG_LEASES)
        .map(|l| build_rig_lease_json(ctx, w, store, actor, l, now_ic))
        .collect()
}

fn actor_principals(w: &World, actor: ObjId) -> BTreeSet<String> {
    let mut owned = BTreeSet::new();
    owned.insert(format!("obj:{}", actor.0));
    if let Some(store) = w.module_state::<OrgStore>() {
        let orgs = store.state();
        for org_id in orgs.member_orgs(actor) {
            if orgs
                .membership(org_id, actor)
                .is_some_and(|m| m.status == mush_org::MembershipStatus::Active)
            {
                owned.insert(format!("org:{}", org_id.0));
            }
        }
    }
    owned
}

fn principal_key(p: &PrincipalId) -> String {
    match p {
        PrincipalId::Object(id) => format!("obj:{}", id.0),
        PrincipalId::Organization(id) => format!("org:{}", id.0),
        PrincipalId::System(sys) => format!("system:{sys}"),
    }
}

fn build_claim_json(
    w: &World,
    tenure: &BlockTenure,
    now_ic: i64,
    owned_principals: &BTreeSet<String>,
) -> Value {
    let claim_json = tenure.claim.as_ref().map(|c| {
        let key = principal_key(&c.holder);
        let is_own = owned_principals.contains(&key);
        let remaining = if c.live(now_ic) {
            c.term_end_ic.saturating_sub(now_ic).max(0)
        } else {
            0
        };
        json!({
            "holder": key,
            "holder_name": principal_name(w, &c.holder),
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
    json!({
        "site": tenure.site.as_str(),
        "block": tenure.letter.as_str(),
        "place_id": tenure.place.to_string(),
        "claim": claim_json,
        "paper": paper_json,
    })
}

fn build_known_salvage_json(site: &CanonicalId, known: &KnownSalvage) -> Value {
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
    json!({
        "site": site.as_str(),
        "seen_ic": known.seen_ic,
        "items": items,
    })
}

fn build_custody_json(w: &World, site: &CanonicalId, c: &SalvageCustody) -> Value {
    let (claim_status, claim_contract_id) = match c.claim {
        ClaimSeam::Owed => ("owed", None),
        ClaimSeam::Filed { contract } => ("filed", Some(contract)),
    };
    json!({
        "site": site.as_str(),
        "hull_id": c.hull.to_string(),
        "hull_name": name_of(w, c.hull),
        "carrier_id": c.carrier.to_string(),
        "carrier_name": name_of(w, c.carrier),
        "recovered_by_id": c.recovered_by.to_string(),
        "recovered_ic": c.recovered_ic,
        "left_ic": c.left_ic,
        "claim_status": claim_status,
        "claim_contract_id": claim_contract_id,
    })
}

fn collect_site_entries(
    w: &World,
    store: &TacsimStore,
    site_filter: Option<&str>,
) -> Vec<(CanonicalId, String)> {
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
        out.push((entry, port_name(def)));
    }
    out.sort_by(|a, b| a.0.cmp(&b.0));
    out
}

fn project_site_records_for_actor(
    w: &World,
    actor: ObjId,
    sites: &[(CanonicalId, String)],
    ctx: Option<&HookReadContext<'_>>,
) -> (Vec<Value>, Vec<Value>, Vec<Value>) {
    let Some(hook) = ctx else {
        return (Vec::new(), Vec::new(), Vec::new());
    };
    let Some(handles) = w.module_state::<PortHandles>() else {
        return (Vec::new(), Vec::new(), Vec::new());
    };

    let mut known_out = Vec::new();
    let mut custody_out = Vec::new();
    let mut promoted_out = Vec::new();

    for (site_id, site_name) in sites {
        let Ok(Some(rec)) = hook.action_state(&handles.families.sites, &SiteKey(site_id.clone()))
        else {
            continue;
        };
        collect_site_record_views(
            w,
            actor,
            site_id,
            site_name,
            rec,
            &mut known_out,
            &mut custody_out,
            &mut promoted_out,
        );
    }

    (known_out, custody_out, promoted_out)
}

#[allow(clippy::too_many_arguments)]
fn collect_site_record_views(
    w: &World,
    actor: ObjId,
    site_id: &CanonicalId,
    site_name: &str,
    rec: &SiteRecord,
    known_out: &mut Vec<Value>,
    custody_out: &mut Vec<Value>,
    promoted_out: &mut Vec<Value>,
) {
    // Strictly actor's own surveyed salvage memories (Q-CF-28); never expose raw
    // `rec.units`, `rec.objects`, or another principal's `rec.known` rows.
    if let Some(known) = rec.known.iter().find(|k| k.principal == actor)
        && !known.items.is_empty()
    {
        known_out.push(build_known_salvage_json(site_id, known));
    }

    // Strictly hulls held in `actor`'s own custody.
    for cust in rec.custody.iter().filter(|c| c.holder == actor) {
        if custody_out.len() >= MAX_CUSTODY_ROWS {
            break;
        }
        custody_out.push(build_custody_json(w, site_id, cust));
    }

    // Physical promotion state ONLY (never disclose `promoted.by`, which is private).
    if let Some(promo) = &rec.promoted {
        promoted_out.push(json!({
            "site": site_id.as_str(),
            "site_name": site_name,
            "ordinal": promo.ordinal,
            "opened_ic": promo.at_ic,
        }));
    }
}

fn collect_claims_json(
    w: &World,
    actor: ObjId,
    now_ic: i64,
    sites: &[(CanonicalId, String)],
    own_claims_only: bool,
    ctx: Option<&HookReadContext<'_>>,
) -> Vec<Value> {
    let Some(hook) = ctx else {
        return Vec::new();
    };
    let Some(handles) = w.module_state::<PortHandles>() else {
        return Vec::new();
    };
    let owned = actor_principals(w, actor);
    let mut out = Vec::new();

    for (site_id, _) in sites {
        for letter in BLOCK_LETTERS {
            if out.len() >= MAX_CLAIMS {
                return out;
            }
            let key = BlockKey {
                site: site_id.clone(),
                letter,
            };
            let Ok(Some(tenure)) = hook.action_state(&handles.families.claims, &key) else {
                continue;
            };
            if tenure.claim.is_none() && tenure.paper.is_none() {
                continue;
            }
            if own_claims_only {
                let is_own = tenure
                    .claim
                    .as_ref()
                    .is_some_and(|c| owned.contains(&principal_key(&c.holder)));
                if !is_own {
                    continue;
                }
            }
            out.push(build_claim_json(w, tenure, now_ic, &owned));
        }
    }
    out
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

fn build_active_fields_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
) -> Vec<Value> {
    let Some(book) = w.module_state::<FieldBook>() else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for (site, hosted) in book.running() {
        let live = &hosted.live;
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
        out.push(json!({
            "site": site.as_str(),
            "ordinal": live.field.ordinal,
            "opened_ic": live.opened_ic,
            "at_ms": live.at_ms,
            "party": party_id.letter().to_string(),
            "party_count": live.parties.len(),
            "party_units": actor_units,
        }));
    }
    out
}

fn build_job_json(w: &World, actor: ObjId, job: &Job) -> Value {
    let latest_comment = job.comments.last().map(|c| {
        json!({
            "who_id": c.who.to_string(),
            "who_name": name_of(w, c.who),
            "ts": c.ts,
            "text": c.text.as_str(),
        })
    });
    json!({
        "id": job.id,
        "queue": job.queue.as_str(),
        "title": job.title.as_str(),
        "status": job_status_label(job.status),
        "is_opener": job.opener == actor,
        "is_assignee": job.assignee == Some(actor),
        "tags": job.tags.iter().map(SmolStr::as_str).collect::<Vec<_>>(),
        "comment_count": job.comments.len(),
        "latest_comment": latest_comment,
        "opened_at": job.opened_at,
        "updated_at": job.updated_at,
    })
}

fn build_jobs_json(w: &World, actor: ObjId, include_closed: bool) -> Vec<Value> {
    let mut jobs = jobs_for_actor(w, actor, include_closed);
    jobs.sort_by_key(|j| std::cmp::Reverse((j.updated_at, j.id)));
    jobs.into_iter()
        .take(MAX_JOBS)
        .map(|j| build_job_json(w, actor, j))
        .collect()
}

/// Build the structured `port.operations` keyframe JSON for `actor`.
#[must_use]
fn build_port_operations_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortOperationsParams,
) -> Value {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return json!({
            "schema": { "id": PORT_OPERATIONS_FEED, "version": PORT_OPERATIONS_SCHEMA_VERSION },
            "enabled": false,
        });
    };
    if !store.enabled() {
        return json!({
            "schema": { "id": PORT_OPERATIONS_FEED, "version": PORT_OPERATIONS_SCHEMA_VERSION },
            "enabled": false,
        });
    }

    let now_ic = w.world_ic_now().at;
    let now_utc = w.now();
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let venue_port_label = venue
        .as_ref()
        .and_then(|v| port_of_venue(w, v))
        .map(|(def, _)| port_name(def));

    let sites = collect_site_entries(w, store, params.site.as_deref());
    let own_claims_only = params.own_claims_only.unwrap_or(false);
    let include_returned_leases = params.include_returned_leases.unwrap_or(false);
    let include_closed_jobs = params.include_closed_jobs.unwrap_or(false);

    let license_json = build_license_json(w, store, actor, now_ic);
    let rigs_json = build_rigs_json(ctx, w, store, actor, now_ic, include_returned_leases);
    let claims_json = collect_claims_json(w, actor, now_ic, &sites, own_claims_only, ctx);
    let (known_salvage, custody, promoted_sites) =
        project_site_records_for_actor(w, actor, &sites, ctx);
    let active_fields_json = build_active_fields_json(ctx, w, actor);
    let jobs_json = build_jobs_json(w, actor, include_closed_jobs);

    json!({
        "schema": { "id": PORT_OPERATIONS_FEED, "version": PORT_OPERATIONS_SCHEMA_VERSION },
        "enabled": true,
        "venue": venue.as_ref().map(mush_market::MarketId::as_str),
        "port_name": venue_port_label,
        "aboard_docked_port": aboard_docked_port,
        "now_ic": now_ic,
        "now_utc": now_utc,
        "license": license_json,
        "rigs": rigs_json,
        "claims": claims_json,
        "salvage": {
            "known_salvage": known_salvage,
            "custody": custody,
            "promoted_sites": promoted_sites,
        },
        "active_fields": active_fields_json,
        "jobs": jobs_json,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::detachment::sortie::{FlightKey, OperationId, SortieHandles, SurfaceCrew};
    use crate::field::{FieldLive, FieldParty, FieldUnit, PartyKey};
    use crate::port::tv::{TV_LEASE_SCHEMA, TvLeaseState};
    use crate::surface::excursion::{
        ActKind, ActView, Excursion, RunView, TV_REC_SCHEMA, TvLogLine, TvPose,
    };
    use crate::surface::plan::{FillPlan, FillState, PLAN_BOUND_IC_SECS, PlanStep, PlanTally};
    use crate::surface::site_record::{
        GroundKind, GroundObject, KnownItem, KnownWhat, LeftCondition, LeftUnit, PromotedBy,
        Promotion, SITE_RECORD_SCHEMA, SitePose,
    };
    use mush_core::{Flags, ObjKind};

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

    /// The composed game, so the typed families a pulled feed reads are registered.
    fn wired_world() -> mush_testkit::TestWorld {
        let (mut modules, inventory) = crate::composition::domain_modules_with_tacsim();
        modules.push(crate::composition::tacsim_module_wired(
            crate::config::TacsimConfig {
                enabled: true,
                ..Default::default()
            },
            false,
            inventory,
        ));
        mush_testkit::TestWorld::with_modules(modules)
    }

    /// The feed as `actor`'s client pulls it.
    fn pull(tw: &mut mush_testkit::TestWorld, actor: ObjId, args: Value) -> Option<Value> {
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut().step(
            mush_core::Inbound::Query {
                conn: 1,
                actor,
                id: 1,
                name: SmolStr::new_static(PORT_OPERATIONS_FEED),
                args,
            },
            &mut out,
            &mut fx,
        );
        out.events().iter().find_map(|(_, event)| match event {
            OutputEvent::Reply { event, .. } => match event.as_ref() {
                OutputEvent::Panel { data, .. } => Some(data.clone()),
                _ => None,
            },
            _ => None,
        })
    }

    /// Commit one typed record, as an authoritative action would.
    fn commit<K, V>(
        tw: &mut mush_testkit::TestWorld,
        family: &mush_core::StateFamilyHandle<K, V>,
        key: &K,
        value: V,
    ) -> TestResult
    where
        K: Send + Sync + 'static,
        V: Clone + Send + Sync + 'static,
    {
        let engine = tw.engine_mut();
        let prepared = {
            let mut txn = engine.action_transaction(family)?;
            if txn.get(family, key)?.is_some() {
                txn.replace(family, key, value)?;
            } else {
                txn.insert(family, key, value)?;
            }
            txn.prepare()?
        };
        let (_, install) = prepared.into_parts();
        engine.install_prepared_action(install)?;
        Ok(())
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
            site: CanonicalId::new("occator_rim")?,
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
        rec.site = Some(CanonicalId::new("occator_rim")?);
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
    fn telemetry(tw: &mut mush_testkit::TestWorld, pilot: ObjId) -> Result<Value, String> {
        let frame = pull(tw, pilot, json!({ "include_returned_leases": true }))
            .ok_or("the feed answers")?;
        match frame["rigs"].as_array().map(Vec::as_slice) {
            Some([row]) => Ok(row["telemetry"].clone()),
            other => Err(format!("one lease row, not {other:?}")),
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
            own["recent_log"],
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
        check_eq!(closed["recent_log"], json!([]));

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
        check_eq!(filed["recent_log"], json!([]));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);

        // Bob takes it out: he reads it and she does not.
        let out = rig_out(tv, hull, bob)?;
        set_rec(&mut tw, projection_out(tv, bob, &out)?);
        commit(&mut tw, &rigs, &RigKey(tv), out)?;
        check_eq!(telemetry(&mut tw, bob)?["run"]["pocket"], json!("C117"));
        check_eq!(telemetry(&mut tw, alice)?, Value::Null);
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
        let row = |reader| build_claim_json(w, &tenure, 150, &actor_principals(w, reader));
        check_eq!(row(alice)["claim"]["fee_contract_id"], json!(4));
        check_eq!(row(bob)["claim"]["is_own"], json!(false));
        check_eq!(row(bob)["claim"]["fee_contract_id"], Value::Null);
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
        let fields = frame["active_fields"].as_array().ok_or("active_fields")?;
        Ok(fields.len())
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
        let party = crate::arena::PartyId::nth(0).ok_or("party A")?;
        let live = FieldLive {
            format: crate::field::record::FIELD_LIVE_FORMAT,
            field: crate::surface::site_record::FieldId {
                site: CanonicalId::new("occator_rim")?,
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
                leader: Some(old),
                stance_hostile: Vec::new(),
                director: false,
            }],
            units: vec![FieldUnit {
                unit: carrier,
                party,
                pilot: None,
                epoch: None,
                aboard: vec![mate, gunner, ashore, captive, taken, passenger],
                arrived: true,
                away: None,
            }],
            homes: Vec::new(),
            fire: None,
            owed_exits: Vec::new(),
            held: Vec::new(),
            tally: Vec::new(),
            carried: Vec::new(),
        };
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
                        "site": "occator_rim",
                        "own_claims_only": true,
                        "include_returned_leases": true,
                        "include_closed_jobs": true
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
        rec.site = Some(CanonicalId::new("occator_rim")?);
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
        check_eq!(alice_active["rigs"].as_array().map(Vec::len), Some(1));
        check_eq!(alice_active["rigs"][0]["mark"], json!("OWP-TV-01"));
        check_eq!(alice_active["rigs"][0]["telemetry"]["state"], json!("out"));
        check_eq!(
            alice_active["rigs"][0]["telemetry"]["run"]["pocket"],
            json!("C117")
        );
        check_eq!(
            alice_active["rigs"][0]["telemetry"]["recent_log"]
                .as_array()
                .map(Vec::len),
            Some(MAX_RIG_LOG_LINES)
        );

        let alice_all = pull(&mut tw, alice, json!({ "include_returned_leases": true }))
            .ok_or("the feed answers")?;
        check_eq!(alice_all["rigs"].as_array().map(Vec::len), Some(2));

        // Bob must never see Alice's leased rigs.
        let bob_frame = pull(&mut tw, bob, json!({})).ok_or("the feed answers")?;
        check_eq!(bob_frame["rigs"].as_array().map(Vec::len), Some(0));
        Ok(())
    }

    #[test]
    fn site_record_projection_hides_staff_truth_and_isolates_salvage() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let carrier = tw
            .world_mut()
            .create(ObjKind::Thing, "Carrier", alice, None)?;
        let wreck = tw.world_mut().create(ObjKind::Thing, "Wreck", bob, None)?;
        let site_id = CanonicalId::new("occator_rim")?;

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
        let (mut a_known, mut a_cust, mut a_promo) = (Vec::new(), Vec::new(), Vec::new());
        collect_site_record_views(
            w,
            alice,
            &site_id,
            "Occator Rim",
            &rec,
            &mut a_known,
            &mut a_cust,
            &mut a_promo,
        );
        check_eq!(a_known.len(), 1);
        check_eq!(a_cust.len(), 1);
        check_eq!(a_promo.len(), 1);
        // Must NEVER include `promoted.by` (who fired or marked is private).
        check!(a_promo[0].get("by").is_none());

        // Bob must see NEITHER Alice's surveyed salvage NOR Alice's custody,
        // and NEVER the raw un-surveyed units/objects.
        let (mut b_known, mut b_cust, mut b_promo) = (Vec::new(), Vec::new(), Vec::new());
        collect_site_record_views(
            w,
            bob,
            &site_id,
            "Occator Rim",
            &rec,
            &mut b_known,
            &mut b_cust,
            &mut b_promo,
        );
        check_eq!(b_known.len(), 0);
        check_eq!(b_cust.len(), 0);
        check_eq!(b_promo.len(), 1);
        Ok(())
    }

    #[test]
    fn isolates_actor_tickets_and_filters_closed_jobs() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let _ = tw.run(alice, "+request Need clearance check=please verify");
        let _ = tw.run(bob, "+request Bob private request=secret");

        let w = &tw.engine().world;
        let alice_frame =
            build_port_operations_frame(None, w, alice, &PortOperationsParams::default());
        let bob_frame = build_port_operations_frame(None, w, bob, &PortOperationsParams::default());

        let alice_jobs = alice_frame["jobs"]
            .as_array()
            .ok_or("missing alice jobs array")?;
        let bob_jobs = bob_frame["jobs"]
            .as_array()
            .ok_or("missing bob jobs array")?;
        check_eq!(alice_jobs.len(), 1);
        check_eq!(bob_jobs.len(), 1);
        check_eq!(alice_jobs[0]["is_opener"], json!(true));
        check!(
            alice_jobs[0]["title"]
                .as_str()
                .is_some_and(|t| t.contains("Need clearance check"))
        );
        check!(
            bob_jobs[0]["title"]
                .as_str()
                .is_some_and(|t| t.contains("Bob private request"))
        );
        Ok(())
    }
}
