//! **Port security** (doc 41 cut RS.7; §4.6, Q-41-24, Q-41-25, Q-38-20, doc 27 Q-S4), on the
//! record of proven offenses (doc 50 unit LW.2; Q-50-37, Q-50-38, Q-50-68).
//!
//! A site's evidence log (`SiteRecord.unlawful`, Q-36-30) is evidence, never an enforcement. A
//! row becomes the Registry's business only when it is **proven**: a `Recovery` row whose claim a
//! `recovery` contest vacated (the registry adjudicated it), or any row a witness reported to the
//! registry with evidence of their own (`+salvage/report <site>[=<who>|#<hull>] registry`). At the
//! moment of proof the row is copied into the actor's record of proven offenses under the polity
//! that proved it ([`crate::offense`]), since the site's ring keeps only its last 64 rows
//! (round-2 item 41-6). The Freeport Registry keeps the lane's claims, so it is the Freeport that
//! proves a salvage offense ([`proving_polity`]).
//!
//! - **Jurisdiction** (Q-50-38): an offense binds only at the ports its polity holds de facto
//!   ([`crate::offense::binds_at`]). Other ports ignore it: wanted at Ceres is clean at Stickney.
//! - **Who answers** (Q-50-68, [`crate::offense::answerer_for_hull`]): the docking hull's pilot,
//!   or, for an organization's hull, the organization. Never a passenger or a crew member.
//! - **The fine** ([`on_docked`], the docking hook): at a port, every proven unfined offense
//!   against the hull's answerer that the port's holder proved is fined by kind ([`fine_major`])
//!   to the port's governing authority. The fine is a one-term debt (RS.5's `create_debt`, under
//!   [`FINE_NAMESPACE`] so `+debts` lists it), paid in the same step when the account covers it;
//!   the row carries the debt's id, so it is never charged twice.
//! - **The quarantine** (`quarantine_line`, read by `prepare_departure`): while a fine of the
//!   port's holder stands past its grace against the hull's answerer, the hull that docked does
//!   not lift **from that polity's ports**. Elsewhere, a site's pad included, she lifts. It lifts
//!   when the debt is paid: `+debts/pay`, or the docking check reinstating it at every later
//!   docking there so the sweep tries again.

use std::collections::BTreeMap;

use mush_core::{CanonicalId, CmdError, Ctx, GOD, ObjId, World};
use mush_economy::{AccountId, Amount, ObligationId, ObligationStatus};
use mush_faction::FactionId;
use mush_org::{OrgId, PrincipalId};

use crate::offense::{
    Evidence, MAX_OFFENSE_ROWS, Offender, OffenseKey, OffenseKind, Proof, ProvenOffense,
    record_offense,
};
use crate::store::TacsimStore;
use crate::surface::claim::UnlawfulAct;
use crate::surface::retrieval::{DEBT_NAMESPACES, FINE_NAMESPACE};
use crate::surface::site_record::ProvenUnlawfulMark;

/// Maximum site-level proven-act marks cached per site in RAM (M19).
const MAX_PROVEN_CACHE_PER_SITE: usize = crate::surface::claim::MAX_UNLAWFUL * 2;

/// **In-RAM index of unlawful site acts already proven to port security** (M19): paired with the
/// durable [`crate::surface::site_record::SiteRecord::proven_unlawful`] list so replays are
/// refused immediately (even before the durable `MarkProven` action lands) and durably across
/// server restarts after settled offenses roll off `OffenseRecord` past `MAX_OFFENSE_ROWS`.
#[derive(Clone, Debug, Default)]
pub(crate) struct ProvenActs(BTreeMap<CanonicalId, Vec<ProvenUnlawfulMark>>);

/// **Pending durable `MarkProven` writes queued for `SiteRecord.proven_unlawful`** (M19):
/// flushed by [`flush_proven_marks`] on proof and on every [`crate::surface::claim::tick`].
#[derive(Clone, Debug, Default)]
pub(crate) struct PendingProvenMarks {
    by_site: BTreeMap<CanonicalId, Vec<ProvenUnlawfulMark>>,
    next_tag: u32,
}

/// Whether `act` on `site` has already been proven (in RAM or durably on `SiteRecord.proven_unlawful`).
fn is_already_proven(ctx: &Ctx<'_>, site: &CanonicalId, act: &UnlawfulAct) -> bool {
    let record = crate::surface::tow::record_of(ctx, site);
    is_already_proven_with(ctx.w, record.as_ref(), site, act)
}

/// Core check for [`is_already_proven`]: RAM [`ProvenActs`] cache OR durable `SiteRecord.proven_unlawful`.
fn is_already_proven_with(
    w: &World,
    record: Option<&crate::surface::site_record::SiteRecord>,
    site: &CanonicalId,
    act: &UnlawfulAct,
) -> bool {
    let mark = ProvenUnlawfulMark::of(act);
    if w.module_state::<ProvenActs>()
        .and_then(|cache| cache.0.get(site))
        .is_some_and(|marks| marks.contains(&mark))
    {
        return true;
    }
    record.is_some_and(|record| record.is_proven_unlawful(act))
}

/// Record `(site, act)` as proven in RAM and queue its durable write onto
/// `SiteRecord.proven_unlawful` (M19).
fn remember_proven(ctx: &mut Ctx<'_>, site: &CanonicalId, act: &UnlawfulAct) {
    let mark = ProvenUnlawfulMark::of(act);
    if let Some(cache) = ctx.w.module_state_mut::<ProvenActs>() {
        let entry = cache.0.entry(site.clone()).or_default();
        if !entry.contains(&mark) {
            if entry.len() >= MAX_PROVEN_CACHE_PER_SITE {
                entry.remove(0);
            }
            entry.push(mark);
        }
    }
    if let Some(pending) = ctx.w.module_state_mut::<PendingProvenMarks>() {
        let entry = pending.by_site.entry(site.clone()).or_default();
        if !entry.contains(&mark) {
            if entry.len() >= crate::surface::claim::MAX_UNLAWFUL {
                entry.remove(0);
            }
            entry.push(mark);
        }
    }
}

/// Flush pending durable [`ProvenUnlawfulMark`] writes onto their `SiteRecord`s via
/// `ClaimOrder::MarkProven` submitted under the site's clerk Thing (never `GOD`) (M19).
pub(crate) fn flush_proven_marks(ctx: &mut Ctx<'_>) {
    let sites: Vec<CanonicalId> = ctx
        .w
        .module_state::<PendingProvenMarks>()
        .map(|pending| pending.by_site.keys().cloned().collect())
        .unwrap_or_default();
    if sites.is_empty() {
        return;
    }
    for site in sites {
        let Some(record) = crate::surface::tow::record_of(ctx, &site) else {
            // No SiteRecord exists yet (e.g. unit test without a site record); keep RAM cache
            // intact and drop the pending durable write so we never spin.
            if let Some(pending) = ctx.w.module_state_mut::<PendingProvenMarks>() {
                pending.by_site.remove(&site);
            }
            continue;
        };
        let Some(clerk) = crate::surface::claim::clerk_of(ctx.w, &site) else {
            if let Some(pending) = ctx.w.module_state_mut::<PendingProvenMarks>() {
                pending.by_site.remove(&site);
            }
            continue;
        };
        let remaining: Vec<ProvenUnlawfulMark> = ctx
            .w
            .module_state::<PendingProvenMarks>()
            .and_then(|pending| pending.by_site.get(&site))
            .map(|marks| {
                marks
                    .iter()
                    .copied()
                    .filter(|mark| !record.proven_unlawful.contains(mark))
                    .collect()
            })
            .unwrap_or_default();
        if remaining.is_empty() {
            if let Some(pending) = ctx.w.module_state_mut::<PendingProvenMarks>() {
                pending.by_site.remove(&site);
            }
            continue;
        }
        if ctx.authoritative_pending(clerk) {
            continue;
        }
        let tag = ctx
            .w
            .module_state_mut::<PendingProvenMarks>()
            .map_or(1, |pending| {
                pending.next_tag = pending.next_tag.wrapping_add(1).max(1);
                pending.next_tag
            });
        let order = crate::surface::tow::TowOrder::Claim {
            order: Box::new(crate::surface::claim::ClaimOrder::MarkProven {
                site: site.clone(),
                clerk,
                marks: remaining,
            }),
        };
        let _ = crate::surface::tow::submit(ctx, clerk, clerk, order, tag);
    }
}

/// **The fine for an unlawful pickup**, major credits (Q-41-25, provisional).
pub const FINE_PICKUP_MAJOR: u64 = 500;
/// **The fine for unlawful scrapping**, major credits (Q-41-25, provisional).
pub const FINE_SCRAP_MAJOR: u64 = 2_000;
/// **The fine for an unlawful recovery**, major credits (Q-41-25, provisional).
pub const FINE_RECOVERY_MAJOR: u64 = 5_000;
/// How long after an act a witness's own record of the site still evidences it, IC seconds.
pub const REPORT_SIGHT_IC_S: i64 = 86_400;

/// `+salvage/report … registry`: the rows taken: `{n}`, `{site}`, `{actor}`.
pub const REPORTED: &str =
    "The Freeport Registry takes your report of {n} at {site} against {actor} on your evidence.";
/// Nothing on the site's log matches.
pub const REPORT_NOTHING: &str = "The registry's log for {site} shows nothing of that kind.";
/// Rows match but the reporter holds no evidence of them.
pub const REPORT_NO_EVIDENCE: &str =
    "You hold no record of your own of what happened at {site}; the registry acts on evidence.";
/// Every matching row is before the registry already.
pub const REPORT_ALREADY: &str = "The registry already has that before it.";
/// One's own act.
pub const REPORT_OWN: &str = "You cannot report yourself.";
/// No such site: `{site}`.
pub const REPORT_NO_SITE: &str = "There is no site called {site}.";
/// The registry's books are unavailable.
pub const REPORT_DARK: &str = "The registry cannot take a report now; try again shortly.";
/// The fine paid at docking: `{authority}`, `{name}`, `{port}`, `{amount}`, `{what}`.
pub const FINED_PAID: &str =
    "The {authority} fines you {amount} at {port} for {what}; it is paid from your account.";
/// The fine owed: `{authority}`, `{name}`, `{port}`, `{amount}`, `{what}`.
pub const FINED_OWED: &str = "The {authority} fines you {amount} at {port} for {what}; your \
     account cannot cover it, so it stands as a debt (+debts); unpaid when its 28 IC days of grace \
     run out, it holds the {name} at this polity's ports until it is paid.";
/// **The quarantine** (`DepartRefusalKind::Quarantined`): `{name}`, `{port}`, `{amount}`.
pub const QUARANTINED: &str = "The {name} is held at {port}: a fine of {amount} stands against \
     her master; it lifts when it is paid.";

/// **The fine for a salvage `kind`**, major credits (Q-41-25); `None` for an offense fined by
/// the tonne (`fine_of`).
#[must_use]
pub const fn fine_major(kind: OffenseKind) -> Option<u64> {
    match kind {
        OffenseKind::SalvagePickup => Some(FINE_PICKUP_MAJOR),
        OffenseKind::SalvageScrap => Some(FINE_SCRAP_MAJOR),
        OffenseKind::SalvageRecovery => Some(FINE_RECOVERY_MAJOR),
        OffenseKind::UnlicensedPossession
        | OffenseKind::RestrictedSale
        | OffenseKind::RestrictedPurchase
        | OffenseKind::UnpaidDuty => None,
    }
}

/// **The share of a collected fine a reporter is paid** (Q-50-43), per mille (provisional 20%).
pub const REPORT_REWARD_PERMILLE: i64 = 200;

/// **One offense's fine, major credits** (doc 50 unit LW.3): a salvage kind's fixed fine; a
/// restricted good's by the tonne, from the port's terms row (`TermsRow::fine`), else the picket's
/// scale (500 cr a tonne begun, never under 1,000; provisional).
fn fine_of(w: &World, row: &ProvenOffense, entry: &CanonicalId) -> Option<u64> {
    if let Some(major) = fine_major(row.kind) {
        return Some(major);
    }
    let units = row.units()?.max(1);
    let scale = crate::polity::terms_at(w, entry)
        .and_then(|t| t.row)
        .and_then(|r| r.fine)
        .map_or(
            (
                u64::try_from(crate::space::picket::CUSTOMS_FINE_MAJOR_PER_TONNE).unwrap_or(500),
                u64::try_from(crate::space::picket::CUSTOMS_FINE_MIN_MAJOR).unwrap_or(1_000),
            ),
            |f| (f.per_t_major, f.floor_major),
        );
    Some(units.saturating_mul(scale.0).max(scale.1))
}

/// **The polity that proves a salvage offense** (Q-50-38): the Freeport Registry keeps the lane's
/// claims and adjudicates their contests, so the polity it answers to proves them. `None` before
/// the Registry or its polity is made.
#[must_use]
pub fn proving_polity(w: &World) -> Option<FactionId> {
    let (org, _, _) = crate::space::picket::resolve_registry_principal_and_account(w)?;
    crate::polity::polity_of_org(w, org)
}

/// **Prove `act` on `site`** (Q-41-24): written into its actor's record under the proving polity
/// ([`record_offense`]) unless it is there already. Answers whether it was added. A row that
/// proves no offense of its own (a `Vacated` row, a capture), or a world with no proving polity,
/// proves nothing.
pub(crate) fn prove(
    ctx: &mut Ctx<'_>,
    site: &CanonicalId,
    act: &UnlawfulAct,
    proof: Proof,
) -> bool {
    let Some(kind) = OffenseKind::of_unlawful(act.kind) else {
        return false;
    };
    let Some(polity) = proving_polity(ctx.w) else {
        tracing::error!(
            actor = act.actor.0,
            "tacsim: a proven salvage act has no proving polity (the Registry or its polity is \
             not made); it is not kept"
        );
        return false;
    };
    let key = OffenseKey {
        offender: Offender::Character(act.actor),
        polity,
    };
    // M19: refuse to re-prove an act already marked proven (even after its settled row rolled off
    // `OffenseRecord` past `MAX_OFFENSE_ROWS`).
    if is_already_proven(ctx, site, act) {
        return false;
    }
    // M19: if `OffenseRecord` is already at cap and `record_offense` is about to evict a settled
    // site offense (including pre-existing rows created before durable marks), preserve its mark
    // so it cannot be re-reported and double-fined after eviction.
    let evicting_site_act: Option<(CanonicalId, UnlawfulAct)> =
        crate::offense::record_of(ctx.w, &key)
            .filter(|rec| rec.rows.len() >= MAX_OFFENSE_ROWS)
            .and_then(|rec| {
                rec.rows
                    .iter()
                    .find(|row| crate::offense::is_settled(ctx.w, row))
                    .and_then(ProvenOffense::site_act)
                    .map(|(old_site, old_act)| (old_site.clone(), old_act.clone()))
            });
    let offense = ProvenOffense {
        kind,
        evidence: Evidence::Site {
            site: site.clone(),
            act: act.clone(),
        },
        proof,
        proven_ic: ctx.w.world_ic_now().at,
        debt: None,
        payout: None,
    };
    let added = record_offense(ctx, key, offense, crate::offense::is_settled);
    if added {
        if let Some((old_site, old_act)) = evicting_site_act {
            remember_proven(ctx, &old_site, &old_act);
        }
        remember_proven(ctx, site, act);
        flush_proven_marks(ctx);
    }
    added
}

/// **The lane port at `entry`**: its definition and map.
fn port_at<'w>(
    w: &'w World,
    entry: &CanonicalId,
) -> Option<(&'w crate::port::PortDef, &'w crate::port::PortMap)> {
    crate::port::market::ports(w)
        .into_iter()
        .find(|(id, _, _)| id == entry)
        .and_then(|(_, def, map)| Some((def, map?)))
}

/// **The port's governing authority** (Q-50-38: a fine is paid to the enforcing authority): its
/// name and its account, when the port authors one.
fn authority_of(w: &World, entry: &CanonicalId) -> Option<(String, AccountId)> {
    let (def, map) = port_at(w, entry)?;
    let row = map.orgs.get(def.authority.as_ref()?)?;
    let account = AccountId(row.account?);
    let name =
        crate::surface::retrieval::principal_name(w, &PrincipalId::Organization(OrgId(row.org)));
    Some((name, account))
}

/// **The credit account a fine is drawn on**: a character's own, or an organization's
/// (`port::berth`'s, which upkeep and berthing already charge).
fn account_of(w: &World, offender: Offender) -> Option<AccountId> {
    match offender {
        Offender::Character(who) => crate::port::credit::own_account(w, who).map(|a| a.id),
        Offender::Organization(org) => crate::port::berth::org_account(w, org),
        Offender::Account(_) => None,
    }
}

/// The character told of a fine: the character offender, or an organization's hull's pilot.
fn told(w: &World, offender: Offender, hull: ObjId) -> Option<ObjId> {
    match offender {
        Offender::Character(who) => Some(who),
        Offender::Organization(_) => crate::port::coop::helm_holder(w, hull)
            .or_else(|| crate::port::owned::org_flyer(w, hull)),
        Offender::Account(_) => None,
    }
}

/// **The minor units of the fines on `key` that hold a hull**: those past their 28-IC-day grace
/// unpaid (`retrieval::past_due`: `Delinquent`, or reinstated and not yet collected; the owner's
/// 2026-11-04 rule: a fine still within its grace is owed and listed on `+debts`, but the hull
/// may undock).
fn owed_minor(w: &World, key: &OffenseKey) -> i64 {
    let Some(record) = crate::offense::record_of(w, key) else {
        return 0;
    };
    let Some(debtor) = key.offender.principal() else {
        return 0;
    };
    let ids: Vec<u64> = record
        .rows
        .iter()
        .filter(|row| {
            row.debt.is_some_and(|id| {
                w.module_state::<mush_economy::EconomyStore>()
                    .and_then(|e| e.snapshot().obligation(ObligationId(id)).cloned())
                    .is_some_and(|o| crate::surface::retrieval::past_due(&o))
            })
        })
        .filter_map(|row| row.debt)
        .collect();
    if ids.is_empty() {
        return 0;
    }
    mush_economy::debts_of(w, &debtor, DEBT_NAMESPACES)
        .iter()
        .filter(|o| ids.contains(&o.id.0))
        .fold(0_i64, |sum, o| sum.saturating_add(o.amount.minor()))
}

/// **The record that binds `carrier` at `entry`**: her answerer's, under the port's de facto
/// holder. `None` at a place no polity holds, or for a hull nobody answers for.
fn binding_key(w: &World, carrier: ObjId, entry: &CanonicalId) -> Option<OffenseKey> {
    Some(OffenseKey {
        offender: crate::offense::answerer_for_hull(w, carrier)?,
        polity: crate::offense::jurisdiction_at(w, entry)?,
    })
}

/// **The total past-due minor units holding `carrier` at `entry`** (`P2-TSW-5`): reads the hull's
/// answerer record under the port's de facto holder, plus (when the hull answers through an
/// organization whose duty fell back onto its pilot's personal account) any past-due `UnpaidDuty`
/// on that pilot's record naming `carrier`.
fn quarantine_total(w: &World, carrier: ObjId, entry: &CanonicalId) -> i64 {
    let Some(key) = binding_key(w, carrier, entry) else {
        return 0;
    };
    let mut total = owed_minor(w, &key);
    if matches!(key.offender, Offender::Organization(_))
        && let Some(pilot) = crate::port::coop::helm_holder(w, carrier)
            .or_else(|| crate::port::owned::org_flyer(w, carrier))
    {
        let pilot_key = OffenseKey {
            offender: Offender::Character(pilot),
            polity: key.polity,
        };
        if let Some(record) = crate::offense::record_of(w, &pilot_key) {
            let ids: Vec<u64> = record
                .rows
                .iter()
                .filter(|row| {
                    row.kind == OffenseKind::UnpaidDuty
                        && matches!(row.evidence, Evidence::Duty { hull, .. } if hull == carrier)
                        && row.debt.is_some_and(|id| {
                            w.module_state::<mush_economy::EconomyStore>()
                                .and_then(|e| e.snapshot().obligation(ObligationId(id)).cloned())
                                .is_some_and(|o| crate::surface::retrieval::past_due(&o))
                        })
                })
                .filter_map(|row| row.debt)
                .collect();
            if !ids.is_empty() {
                let extra = mush_economy::debts_of(w, &PrincipalId::Object(pilot), DEBT_NAMESPACES)
                    .iter()
                    .filter(|o| ids.contains(&o.id.0))
                    .fold(0_i64, |sum, o| sum.saturating_add(o.amount.minor()));
                total = total.saturating_add(extra);
            }
        }
    }
    total
}

/// **Whether port security holds `carrier` at `entry`** (`DepartRefusalKind::Quarantined`): a
/// fine of the port's holder against her answerer, past its 28-IC-day grace unpaid.
#[must_use]
pub fn holds_at(w: &World, carrier: ObjId, entry: &CanonicalId) -> bool {
    quarantine_total(w, carrier, entry) > 0
}

/// **The quarantine's line for `carrier` docked at `entry`** (`DepartRefusalKind::Quarantined`):
/// `Some` while a fine of the port's holder stands past its grace against her answerer.
#[must_use]
pub(crate) fn quarantine_line(
    w: &World,
    carrier: ObjId,
    entry: &CanonicalId,
    (name, port): (&str, &str),
) -> Option<String> {
    let total = quarantine_total(w, carrier, entry);
    (total > 0).then(|| {
        QUARANTINED
            .replace("{name}", name)
            .replace("{port}", port)
            .replace(
                "{amount}",
                &crate::port::board::money(w, mush_economy::Amount::from_minor(total)),
            )
    })
}

/// **A carrier docked at the port `entry`** (Q-41-25, Q-50-38; the docking hook): every offense
/// the port's holder proved against her answerer and has not fined is fined, and every such fine
/// still delinquent is reinstated so the sweep tries it again while the hold stands.
pub fn on_docked(ctx: &mut Ctx<'_>, carrier: ObjId, entry: &CanonicalId, port: &str) {
    let Some(key) = binding_key(ctx.w, carrier, entry) else {
        return;
    };
    let name = crate::port::coop::name_of(ctx.w, carrier);
    let to = told(ctx.w, key.offender, carrier);
    fine_offender(ctx, &key, to, entry, (&name, port));
}

/// **Fine an offense as soon as it is proven** (doc 50 unit LW.3; Q-50-68's offender fined when
/// proven): every unfined offense on `key`, at the port `entry` (its authority is the payee),
/// `to` told.
pub(crate) fn fine_now(
    ctx: &mut Ctx<'_>,
    key: &OffenseKey,
    entry: &CanonicalId,
    to: Option<ObjId>,
) {
    let port = port_at(ctx.w, entry).map_or_else(
        || entry.to_string(),
        |(def, _)| crate::port::coop::port_name(def),
    );
    fine_offender(ctx, key, to, entry, ("ship", &port));
}

/// The fines and the reinstatements on one record (`on_docked`, [`fine_now`]).
#[allow(clippy::too_many_lines)] // the reinstatements, then each row's fine, in order
fn fine_offender(
    ctx: &mut Ctx<'_>,
    key: &OffenseKey,
    to: Option<ObjId>,
    entry: &CanonicalId,
    (name, port): (&str, &str),
) {
    let Some(mut record) = crate::offense::record_of(ctx.w, key) else {
        return;
    };
    // A character acts on their own account; an organization's fine is levied by the port's
    // authority with staff authority, as no character acts for it at a docking.
    let acting = match key.offender {
        Offender::Character(who) => who,
        Offender::Organization(_) | Offender::Account(_) => GOD,
    };
    let saved = ctx.actor;
    ctx.actor = acting;
    // The fines owed already: a delinquent one goes back to the due pool (a one-shot never
    // retries unprompted).
    for row in &record.rows {
        let Some(debt) = row.debt.and_then(|id| {
            let economy = ctx.w.module_state::<mush_economy::EconomyStore>()?;
            economy.snapshot().obligation(ObligationId(id)).cloned()
        }) else {
            continue;
        };
        let id = debt.id.0;
        // The row's debt is a fine or the duty that went unpaid, each under its own name.
        if debt.status == ObligationStatus::Delinquent
            && let Some(mush_economy::DebtCause::Ruleset(namespace)) =
                crate::surface::retrieval::debt_cause(&debt)
            && let Err(error) = mush_economy::reinstate_debt(ctx, debt.id, namespace)
        {
            tracing::warn!(key = %key.doc_key(), debt = id, %error, "tacsim: a delinquent fine could not be reinstated at docking");
        }
    }
    let Some((authority, payee)) = authority_of(ctx.w, entry) else {
        tracing::warn!(%entry, "tacsim: a port with no governing authority fines nothing");
        ctx.actor = saved;
        return;
    };
    let account = account_of(ctx.w, key.offender);
    let mut changed = false;
    for i in 0..record.rows.len() {
        if record.rows[i].debt.is_some() {
            continue;
        }
        let kind = record.rows[i].kind;
        let Some(minor) = fine_of(ctx.w, &record.rows[i], entry).and_then(|major| {
            crate::port::apply::minor_of(major, crate::port::apply::credit_scale(ctx.w))
        }) else {
            continue;
        };
        let Some(account) = account else {
            tracing::warn!(
                key = %key.doc_key(),
                "tacsim: a fine meets an offender with no account; it waits"
            );
            continue;
        };
        let due = crate::surface::retrieval::debt_due(ctx.w);
        let id = match mush_economy::create_debt_due(
            ctx,
            (account, payee),
            Amount::from_minor(minor),
            FINE_NAMESPACE,
            due,
        ) {
            Ok(id) => id,
            Err(error) => {
                tracing::error!(key = %key.doc_key(), %error, "tacsim: a port-security fine could not be opened; it waits");
                continue;
            }
        };
        record.rows[i].debt = Some(id.0);
        changed = true;
        let covers = ctx
            .w
            .module_state::<mush_economy::EconomyStore>()
            .and_then(|e| e.snapshot().account(account).and_then(|a| a.available()))
            .is_some_and(|a| a.minor() >= minor);
        let paid = covers
            && matches!(
                mush_economy::pay_debt(ctx, id, FINE_NAMESPACE),
                Ok(mush_economy::PostOutcome::Posted(_))
            );
        if let Some(to) = to {
            let line = if paid { FINED_PAID } else { FINED_OWED }
                .replace("{authority}", &authority)
                .replace("{name}", name)
                .replace("{port}", port)
                .replace("{amount}", &crate::port::coop::money_minor(ctx, minor))
                .replace("{what}", kind.what());
            ctx.out.sys_to_actor(to, "tacsim.security", line);
        }
    }
    if changed {
        crate::offense::put_receipts(ctx, &record);
    }
    ctx.actor = saved;
    ctx.out.pin_deferred();
}

/// **Pay the reporters whose fines were collected** (doc 50 unit LW.3; Q-50-43, Q-50-67; the
/// port tick): for each proven offense with an unpaid [`crate::offense::Payout`] whose fine is
/// settled, the reporter is paid the price they paid (a reporting buyer) and
/// [`REPORT_REWARD_PERMILLE`] of the fine, both out of the fine and never more than it, from the
/// account the fine was paid to. The offender is never told who.
pub(crate) fn pay_reporters(ctx: &mut Ctx<'_>) {
    let records: Vec<crate::offense::OffenseRecord> = ctx
        .w
        .module_state::<TacsimStore>()
        .map(|store| {
            store
                .offenses
                .values()
                .filter_map(|slot| match slot {
                    crate::offense::OffenseSlot::Present(r) => Some((**r).clone()),
                    crate::offense::OffenseSlot::Unreadable => None,
                })
                .filter(|r| {
                    r.rows
                        .iter()
                        .any(|row| row.payout.as_ref().is_some_and(|p| !p.paid))
                })
                .collect()
        })
        .unwrap_or_default();
    for mut record in records {
        let mut changed = false;
        for row in &mut record.rows {
            let (Some(id), Some(payout)) = (row.debt, row.payout.as_mut()) else {
                continue;
            };
            if payout.paid {
                continue;
            }
            let Some(fine) = ctx
                .w
                .module_state::<mush_economy::EconomyStore>()
                .and_then(|e| e.snapshot().obligation(ObligationId(id)).cloned())
                .filter(|o| matches!(o.status, ObligationStatus::Satisfied))
            else {
                continue;
            };
            let gross = fine.amount.minor();
            let owed = payout
                .repay_minor
                .max(0)
                .saturating_add(gross.saturating_mul(REPORT_REWARD_PERMILLE) / 1_000)
                .min(gross);
            let Some(to) = crate::port::credit::own_account(ctx.w, payout.to).map(|a| a.id) else {
                continue;
            };
            if owed > 0 && pay_from(ctx, fine.credit_account, to, owed, id).is_err() {
                continue;
            }
            payout.paid = true;
            changed = true;
            let line = REPORT_PAID
                .replace("{amount}", &crate::port::coop::money_minor(ctx, owed))
                .replace("{what}", row.kind.what());
            ctx.out.sys_to_actor(payout.to, "tacsim.security", line);
        }
        if changed {
            crate::offense::put_receipts(ctx, &record);
        }
    }
}

/// A reporter's payout: `{amount}`, `{what}`.
pub const REPORT_PAID: &str =
    "The fine for {what} you reported has been collected; you are paid {amount}.";

/// One payment from the account a fine was paid to (an organization's) to a reporter, posted as
/// that organization for itself.
fn pay_from(
    ctx: &mut Ctx<'_>,
    from: AccountId,
    to: AccountId,
    minor: i64,
    debt: u64,
) -> Result<(), String> {
    let owner = ctx
        .w
        .module_state::<mush_economy::EconomyStore>()
        .and_then(|e| e.snapshot().account(from).map(|a| a.owner.clone()))
        .ok_or("the fine's account does not read")?;
    let debit = Amount::from_minor(minor)
        .checked_neg()
        .ok_or("an amount overflows")?;
    let plan = mush_economy::EconomyPlan {
        description: format!("A reporter's share of fine #{debt}"),
        ..mush_economy::EconomyPlan::new(
            mush_economy::IdempotencyKey::new("tacsim.law.payout", debt.to_string()),
            owner,
            mush_economy::EconomicCause::Internal {
                kind: smol_str::SmolStr::new_static("tacsim.law.payout"),
                id: debt,
            },
            vec![
                mush_economy::RequestedLine {
                    account: from,
                    delta: debit,
                    memo: smol_str::SmolStr::new_static("tacsim.law.payout"),
                },
                mush_economy::RequestedLine {
                    account: to,
                    delta: Amount::from_minor(minor),
                    memo: smol_str::SmolStr::new_static("tacsim.law.payout"),
                },
            ],
        )
    };
    match mush_economy::post(ctx, &plan) {
        Ok(mush_economy::PostOutcome::Posted(_)) => Ok(()),
        Ok(other) => Err(format!("{other:?}")),
        Err(error) => Err(error.to_string()),
    }
}

/// **`+salvage/report <site>[=<who>|#<hull>] registry`** (Q-41-24): a witness reports the
/// site's logged acts against `who` (or on `#<hull>`, or every act there) to the registry; the
/// rows the reporter holds evidence of — a sensor or sight record pinned on the hull's custody,
/// or their own record of the site from within a day after the act — are proven. Committed on
/// the one command, as a report to a clerk is.
///
/// # Errors
///
/// The refusal.
pub(crate) fn report_cmd(ctx: &mut Ctx<'_>, head: &str) -> Result<(), CmdError> {
    let (word, target) = match head.split_once('=') {
        Some((word, target)) => (word.trim(), Some(target.trim())),
        None => (head.trim(), None),
    };
    let site = site_named(ctx.w, word)
        .ok_or_else(|| CmdError::msg(REPORT_NO_SITE.replace("{site}", word)))?;
    let me = ctx.actor;
    let (actor, subject) = match target {
        None => (None, None),
        Some(t) if t.starts_with('#') => (
            None,
            Some(
                t.trim_start_matches('#')
                    .parse::<u32>()
                    .map_err(|_| CmdError::msg(crate::surface::claim::SALVAGE_USAGE))?,
            ),
        ),
        Some(t) => {
            let who = ctx
                .w
                .iter()
                .find(|o| o.kind == mush_core::ObjKind::Player && o.name.eq_ignore_ascii_case(t))
                .map(|o| o.id)
                .ok_or_else(|| {
                    CmdError::msg(crate::surface::claim::NO_SUCH_WHO.replace("{who}", t))
                })?;
            (Some(who), None)
        }
    };
    if actor == Some(me) {
        return Err(CmdError::msg(REPORT_OWN));
    }
    let record = crate::surface::tow::record_or_new(ctx, &site.entry);
    let rows: Vec<UnlawfulAct> = record
        .unlawful
        .iter()
        .filter(|act| OffenseKind::of_unlawful(act.kind).is_some() && act.actor != me)
        .filter(|act| actor.is_none_or(|who| act.actor == who))
        .filter(|act| subject.is_none_or(|s| act.subject == s))
        .cloned()
        .collect();
    let fill = |line: &str| line.replace("{site}", &site.name);
    if rows.is_empty() {
        return Err(CmdError::msg(fill(REPORT_NOTHING)));
    }
    let seen: Vec<UnlawfulAct> = rows
        .into_iter()
        .filter(|act| witnessed(&record, me, act))
        .collect();
    if seen.is_empty() {
        return Err(CmdError::msg(fill(REPORT_NO_EVIDENCE)));
    }
    if ctx.w.module_state::<TacsimStore>().is_none() {
        return Err(CmdError::msg(REPORT_DARK));
    }
    let mut taken: BTreeMap<ObjId, usize> = BTreeMap::new();
    for act in &seen {
        if prove(ctx, &site.entry, act, Proof::Reported { by: me }) {
            *taken.entry(act.actor).or_default() += 1;
        }
    }
    if taken.is_empty() {
        return Err(CmdError::msg(REPORT_ALREADY));
    }
    for (who, n) in taken {
        let n = if n == 1 {
            "one act".to_owned()
        } else {
            format!("{n} acts")
        };
        let line = fill(REPORTED)
            .replace("{n}", &n)
            .replace("{actor}", &crate::port::coop::name_of(ctx.w, who));
        ctx.out.sys_to_actor(me, "tacsim.salvage", line);
    }
    Ok(())
}

/// **The lane site `word` names**: its name, location or entry, or its port's venue (`urvara`,
/// as the bot types it).
fn site_named(w: &World, word: &str) -> Option<crate::surface::chart::LaneSite> {
    crate::surface::chart::site_named(w, word).or_else(|| {
        let wanted = word.trim().to_lowercase();
        let entry = crate::port::voyage::lane_ports(w)
            .into_iter()
            .find(|(def, _)| def.site.is_some() && def.venue.as_str() == wanted)
            .and_then(|(_, map)| map.map(|m| m.entry.clone()))?;
        crate::surface::chart::site_named(w, entry.as_str())
    })
}

/// **Whether `who` holds evidence of `act`** (doc 27 Q-S4): a witness pinned on a live custody
/// row over the act's hull, or `who`'s own record of the site learned within
/// [`REPORT_SIGHT_IC_S`] after the act.
fn witnessed(
    record: &crate::surface::site_record::SiteRecord,
    who: ObjId,
    act: &UnlawfulAct,
) -> bool {
    let pinned = record.custody.iter().any(|row| {
        row.hull.0 == act.subject && crate::surface::claim::evidence_of(row, who).is_some()
    });
    pinned
        || record.known.iter().any(|known| {
            known.principal == who
                && known.seen_ic >= act.at_ic
                && known.seen_ic <= act.at_ic.saturating_add(REPORT_SIGHT_IC_S)
        })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::surface::claim::UnlawfulKind;
    use crate::surface::site_record::{SiteKey, SiteRecord};

    /// **M19**: once an unlawful site act has been proven and durably marked on
    /// `SiteRecord.proven_unlawful`, evicting its settled row from `OffenseRecord` past
    /// `MAX_OFFENSE_ROWS` (64) — even across a full restart that clears RAM caches — must not
    /// allow the act to be re-proven or double-fined.
    #[test]
    fn m19_evicted_settled_offense_cannot_be_reproved_after_restart() {
        let mut tw = mush_testkit::TestWorld::with_modules(vec![
            Box::new(mush_economy::EconomyModule::new()),
            Box::new(crate::TacsimRuleset::default()),
        ]);
        let site = CanonicalId::new("urvara_port").expect("site");
        let offender = ObjId(77);
        let polity = FactionId(1);
        let act = UnlawfulAct {
            kind: UnlawfulKind::Recovery,
            actor: offender,
            subject: 300,
            landholder: Some(ObjId(99)),
            at_ic: 1_000,
        };

        // 1. Persist a `SiteRecord` carrying `act` in `unlawful` and marked in `proven_unlawful`
        // (and verify `SiteRecord` round-trips `proven_unlawful` through JSON cleanly).
        let mut site_rec = SiteRecord::new(site.clone());
        crate::surface::claim::log_unlawful(&mut site_rec, act.clone());
        site_rec.mark_proven_unlawful(ProvenUnlawfulMark::of(&act));
        assert!(site_rec.is_proven_unlawful(&act));
        let encoded = serde_json::to_value(&site_rec).expect("encodes");
        let decoded: SiteRecord = serde_json::from_value(encoded).expect("decodes");
        assert!(decoded.is_proven_unlawful(&act));
        decoded.check().expect("site record valid");

        let sites_handle = tw
            .world()
            .module_state::<crate::port::families::PortHandles>()
            .expect("handles")
            .families
            .sites
            .clone();
        {
            let engine = tw.engine_mut();
            let prepared = {
                let mut txn = engine.action_transaction(&sites_handle).expect("txn");
                txn.insert(&sites_handle, &SiteKey(site.clone()), decoded)
                    .expect("insert");
                txn.prepare().expect("prepares")
            };
            let (_, install) = prepared.into_parts();
            engine.install_prepared_action(install).expect("installs");
        }

        // 2. Simulate post-eviction + restart state: `OffenseRecord` no longer holds `act` (empty
        // or holds 64 newer rows), AND RAM `ProvenActs` is completely empty.
        if let Some(cache) = tw.world_mut().module_state_mut::<ProvenActs>() {
            cache.0.clear();
        }
        let key = OffenseKey {
            offender: Offender::Character(offender),
            polity,
        };
        assert!(crate::offense::record_of(tw.world(), &key).is_none());

        // `is_already_proven_with` must still recognize `act` from durable `SiteRecord.proven_unlawful`!
        let stored_record = tw
            .engine()
            .action_state()
            .get(&sites_handle, &SiteKey(site.clone()))
            .expect("reads site record");
        assert!(
            is_already_proven_with(tw.world(), stored_record, &site, &act),
            "durable SiteRecord.proven_unlawful must block replay after eviction & restart"
        );

        // 3. Also verify `log_unlawful` prunes `proven_unlawful` once the act rolls off `unlawful`.
        let mut rolling = SiteRecord::new(site);
        crate::surface::claim::log_unlawful(&mut rolling, act.clone());
        rolling.mark_proven_unlawful(ProvenUnlawfulMark::of(&act));
        for i in 1..=crate::surface::claim::MAX_UNLAWFUL {
            crate::surface::claim::log_unlawful(
                &mut rolling,
                UnlawfulAct {
                    kind: UnlawfulKind::Pickup,
                    actor: offender,
                    subject: 400 + u32::try_from(i).expect("small"),
                    landholder: Some(ObjId(99)),
                    at_ic: 2_000 + i64::try_from(i).expect("small"),
                },
            );
        }
        assert!(
            !rolling.is_proven_unlawful(&act),
            "mark pruned once its unlawful act has rolled off the site log"
        );
        rolling.check().expect("valid after pruning");
    }
}
