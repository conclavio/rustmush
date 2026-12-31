//! E7c3 B7 — boot hydration, the deposit quarantine, and the fact mirror.
//!
//! # The document table, and the direction of every loss
//!
//! Cut 3 owns **one** conventional document — the survey disclosure map — and
//! five authoritative typed families. The kernel's hydration rule is the
//! stricter one and applies to the five: `ActionStateStore::hydrate` is atomic,
//! and a record that fails path, envelope, schema, bounds, typed validation or
//! canonical decode→serialize equality **refuses the boot**.
//!
//! | family / document | class | corrupt → | direction of the loss |
//! |---|---|---|---|
//! | `industry.deposit` (`OreDeposit`) | authoritative | **boot refuses** | the curve and `accessibility` decide a cycle's yield *and* whether a cycle is legal; a body nobody can decode would either stop producing silently or produce on a default |
//! | `industry.claim` (`ClaimRecord`) | authoritative | **boot refuses** | the fail-open shape here is *"the missing claim was the one that had been seized"* — losing it would let a seized holder extract again |
//! | `industry.run` (`ExtractionRun`) | authoritative | **boot refuses** | losing `next_cycle` reuses a deterministic key, so a replayed cycle would read as fresh |
//! | `industry.applied` (`AppliedMarker`) | authoritative | **boot refuses** | a marker is what a settlement points at; unreadable must read as neither "happened" nor "did not" |
//! | `industry.place_census` / `industry.claim_census` | authoritative | **boot refuses** | a lost census is a cap that stops being enforced, silently |
//! | `industry:survey:<deposit>` (`SurveyDoc`) | **exempt**, legacy-post-image | **skipped loudly, deposit marked** | the loss is *disclosure only*: no legality check reads a band, so a dropped row costs a surveyor their knowledge and costs nobody their authority. It is refused rather than truncated past `MAX_SURVEY_BANDS`, because a silently dropped row is a principal who was told something the record then denies |
//!
//! # What this module adds on top
//!
//! The kernel decodes each family independently and cannot see across them, or
//! across crates. Three cross-cutting shapes are checked here, and all three
//! **quarantine the deposit** — every `@extract` and every `@claim` mutation
//! against it refuses until it is reconciled, and its pool never rises:
//!
//! * the economy hydrated **no vault** for the endpoint the deposit names
//!   (`Quarantine::VaultMissing`);
//! * the endpoint's pool is **half-present** — cut 2's own quarantine, asked
//!   through `InventoryStore` (`Quarantine::EndpointQuarantined`);
//! * the survey document for the deposit failed its wire
//!   (`Quarantine::SurveyLost`).
//!
//! A **fully-absent** pool pair at a still-hydrated vault (both `inventory.pool`
//! and `inventory.book` gone, which the kernel does not refuse at boot because
//! *missing* is not *corrupt*) is **not** a distinct quarantine shape: it
//! degrades to `Depleted` by design (E7c3 verify fold R2). That is fail-closed —
//! `remaining()` reads 0, `next_yield` is 0, and extraction refuses — and it is
//! why cut 3 constructs no `NoPool` variant. A fully-absent pool at a hydrated
//! vault is unreachable through this crate's own verbs (`open_deposit` seeds the
//! pool in the same bundle as the record), so the shape can only arise from
//! external corruption, and the fail-closed degradation is the honest answer.
//!
//! The load-bearing rule is that **a skipped record must not raise
//! authorization or availability**. A quarantined deposit authorizes nobody and
//! yields nothing; it does not quietly become an unclaimed one.

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{Ctx, ObjId, Outbox, StateFamilyHandle, World, WorldEvent, WorldObserver};
use mush_economy::{EconomyStore, InstrumentId, VaultId};
use mush_inventory::{EndpointRef, InventoryStore};
use mush_org::PrincipalId;
use smol_str::SmolStr;

use crate::facility::{FacilityRecord, facility_of_key};
use crate::record::{
    AppliedMarker, MAX_APPLIED_MARKERS, MAX_MARKER_ID_BYTES, NS, OreDeposit, OreDepositId,
    SurveyDoc,
};
use crate::workorder::WorkOrderMarker;

/// Cooldown between repeated level-2 staff pages for the same `(claim, kind)`
/// in `@claim/*` (P2-MOD-49; matches `mush_economy::ESCALATION_RENOTIFY_SECS`).
pub const CLAIM_PAGE_COOLDOWN_SECS: i64 = 3_600;
/// Cap on tracked level-2 `@claim/*` page cooldown entries in RAM (P2-MOD-49).
pub const MAX_CLAIM_PAGES: usize = 256;

/// The document key one deposit's disclosure map lives at.
#[must_use]
pub fn survey_key(deposit: OreDepositId) -> SmolStr {
    SmolStr::new(format!("survey:{:016x}", deposit.0))
}

/// The deposit a survey document key names, if it is one.
#[must_use]
pub fn survey_of_key(key: &str) -> Option<OreDepositId> {
    let body = key.strip_prefix("survey:")?;
    (body.len() == 16)
        .then(|| u64::from_str_radix(body, 16).ok())
        .flatten()
        .map(OreDepositId)
}

/// Why one ore body is quarantined, and the reconciliation a staffer runs.
#[derive(Clone, Copy, Debug, Eq, Ord, PartialEq, PartialOrd)]
pub enum Quarantine {
    /// The economy has no vault record for the endpoint the deposit names.
    VaultMissing,
    /// Cut 2 quarantined the endpoint the deposit pools at.
    EndpointQuarantined,
    /// The survey document for this deposit failed its wire and was skipped.
    SurveyLost,
    /// Doc 20 §3.4 (cut SM.6): the external provider's draws do not account
    /// for this body's pool — `initial_reserve − pool ≠ Σ drawn` — on this body
    /// or a sibling of its block (same place, same provider).
    DrawsMismatch,
    /// Doc 20 §3.4 (cut SM.6): the composed `ExternalDraws` could not answer
    /// for this body (or a sibling of its block).
    DrawsUnanswered,
    /// Doc 20 §3.4 (cut SM.6): the body names an external provider and this
    /// server composed no `ExternalDraws` to account for it.
    ExternalUnwired,
}

/// Why one facility is quarantined (R4, independent verify fold), and the
/// reconciliation a staffer runs. A quarantined facility's availability reads 0
/// and every submit against it refuses — the fail-closed direction §3.4's
/// document table calls the only one forbidden to reverse.
#[derive(Clone, Copy, Debug, Eq, Ord, PartialEq, PartialOrd)]
pub enum FacilityQuarantine {
    /// A live (`Running`/`Interrupted`/`AwaitingDelivery`/`Ready`) work order
    /// holds a slot at this facility, but its authoritative capacity book
    /// (`industry.facility_slots` **and** `industry.facility_book`) is **wholly
    /// absent** — the "missing is not corrupt" shape the kernel does not refuse at
    /// boot. Reading `maximum_slots` here would let availability RISE with a live
    /// reservation gone; instead the facility reads 0 and refuses until reconciled.
    CapacityLost,
}

impl FacilityQuarantine {
    /// The one line a staff surface prints.
    #[must_use]
    pub const fn runbook(self) -> &'static str {
        match self {
            Self::CapacityLost => {
                "a live work order holds a slot here but this facility's capacity book is gone; \
                 availability reads 0 and every submit refuses. Restore the capacity records or \
                 cancel the stranded orders, then re-run the sweep"
            }
        }
    }
}

/// **WS02-S5b** — why one *drafted* work order no longer matches the recipe
/// authority, and what a staffer reading the sweep's log line is looking at.
///
/// A `Draft` pins the recipe's lines at draft time (`PinnedRecipe`), and every
/// arithmetic step downstream — the reservation, the production plan,
/// `wo_deliver`'s mint — runs off that pin rather than off the pack. So a pin
/// that disagrees with what the pack publishes *now* is either a pack that was
/// republished under the draft, or a pin that was never the pack's; the sweep
/// cannot tell the two apart and refuses both, which is the fail-closed
/// direction.
#[derive(Clone, Copy, Debug, Eq, Ord, PartialEq, PartialOrd)]
pub enum DraftDrift {
    /// The pack version publishes no such recipe any more — a retirement, or a
    /// republish that dropped it. `RecipeAuthority::resolve` answers `None`.
    Unpublished,
    /// The recipe still resolves, but under a **different pack digest**: an
    /// ordinary republication. `@wo/submit`'s own digest re-check catches this
    /// one too, and tells the requester to redraft.
    DigestMoved,
    /// The pack digest still agrees and the **pinned lines do not**. Either the
    /// pack republished lines its digest does not cover, or the draft's lines
    /// were never the authority's — the shape WS02-S5 closed at draft. Nothing
    /// on the submit path compares lines, so this is the arm that matters.
    LinesDiffer,
}

impl DraftDrift {
    /// The one line the sweep logs beside the order, for an operator who has to
    /// tell a republication from a forgery.
    #[must_use]
    pub const fn runbook(self) -> &'static str {
        match self {
            Self::Unpublished => {
                "its pack version no longer publishes this recipe (retired, or republished \
                 without it); the draft can never be priced again"
            }
            Self::DigestMoved => {
                "its pack republished this recipe under a new digest; this is the ordinary \
                 drift, and the requester is told to redraft"
            }
            Self::LinesDiffer => {
                "its pack digest still agrees but its PINNED LINES do not — either a \
                 republication the digest does not cover, or lines that were never the \
                 authority's. Both mint off the pin, so both are refused"
            }
        }
    }
}

impl Quarantine {
    /// The one line a staff surface prints, with the order filled in. Staff
    /// intervention is the last resort: this names a decision, never a chore
    /// (08c §4.6, and never park state on "wait for staff").
    #[must_use]
    pub const fn runbook(self) -> &'static str {
        match self {
            Self::VaultMissing => {
                "the economy hydrated no vault for this body's endpoint, so its reserve is \
                 unreachable; restore the vault record (`@vault/show <id>`), then \
                 `@deposit/show <id>`"
            }
            Self::EndpointQuarantined => {
                "cut 2 quarantined this body's endpoint; run `@inv/quarantine`, reconcile the \
                 endpoint it names, then `@deposit/show <id>`"
            }
            Self::SurveyLost => {
                "this body's survey disclosure document failed its wire and was skipped; the \
                 bands every surveyor was told are lost. Restore the document or accept the \
                 loss with `@deposit/show <id>` — no authority depends on it"
            }
            Self::DrawsMismatch => {
                "the surface provider's draws do not account for this body's pool; the whole \
                 block is closed: reconcile the pool against the cursor sidecar, then let the \
                 next sweep clear it"
            }
            Self::DrawsUnanswered => {
                "the surface provider could not say what it drew from this body; the whole \
                 block is closed until it can: check its cursor sidecar, then let the next \
                 sweep clear it"
            }
            Self::ExternalUnwired => {
                "this body is worked by a provider this server does not compose; nobody may \
                 work it until the provider is wired"
            }
        }
    }
}

/// The module's RAM projection: the one conventional document it owns, what
/// boot derived, and what a `&World`-only reader (the fact provider) may see.
#[derive(Clone, Debug, Default)]
pub struct IndustryStore {
    /// Deposits whose cross-family state disagreed, and why.
    quarantined: BTreeMap<OreDepositId, Quarantine>,
    /// Doc 20 cut SM.6: the externally worked bodies whose draws quarantine has
    /// already paged this boot (bounded by the deposit walk; RAM only).
    draws_paged: BTreeSet<OreDepositId>,
    /// E7c4 R4: facilities whose live work orders reference a capacity book that
    /// is wholly absent — the fail-open both-absent shape, fenced fail-closed.
    facility_quarantined: BTreeMap<ObjId, FacilityQuarantine>,
    /// The one conventional document: per-deposit disclosure.
    surveys: BTreeMap<OreDepositId, SurveyDoc>,
    /// E7c4 B1: the facility definition documents (`industry:facility:<obj>`),
    /// exempt/legacy-post-image, hydrated at boot and read at draft/offer time.
    facilities: BTreeMap<ObjId, FacilityRecord>,
    /// The extraction applied-marker mirror the `industry.*` fact provider answers
    /// from.
    applied: BTreeMap<SmolStr, AppliedMarker>,
    /// E7c4 B7: the work-order completion-marker mirror the SAME provider's second
    /// arm (`industry.workorder.completed`) answers from (DECIDED (f)).
    wo_applied: BTreeMap<SmolStr, WorkOrderMarker>,
    /// Whether the last reconciliation completed inside its page budget **and**
    /// held the whole marker family in the RAM mirror. A truncated walk — the
    /// page budget tripped, or the mirror pruned past `MAX_APPLIED_MARKERS`
    /// (E7c3 verify fold R1) — leaves the store **fail-closed**: it does not
    /// claim the mirror is complete, and `facts::resolve` answers nothing at
    /// all, for the newest fact as much as the oldest. Never a non-monotone
    /// flip. The durable family is unbounded until cut 4 prunes it, so past the
    /// cap facts go dark honestly and loudly rather than answering some.
    complete: bool,
    /// How many reconciliations have run — the pin that keeps the mirror off
    /// the command path (cut 2's fold B4).
    reconciliations: u64,
    /// The extraction-licence instrument this deployment names. `None` refuses
    /// every extraction, loudly and by design: a server that has not said what
    /// a licence *is* must not let anyone extract without one.
    licence: Option<InstrumentId>,
    /// IC second the last mutating submission was stamped with, and its ordinal
    /// inside that second (cut 2's fold R1(b)). Two deliberately retyped
    /// intents are two requests; one submission driven twice is still one.
    attempt_at: i64,
    attempt_seq: u32,
    /// **E7r1 R1** — the budget sweep's rotation cursor: the encoded work-order key
    /// the next fire resumes *after*. `None` restarts at the head, which is both the
    /// boot state and what running off the end means, so no order is ever
    /// permanently past the cursor. It is RAM-only on purpose: the arm is a no-op
    /// past the applied point (the hold's own status is the marker), so a reboot
    /// re-running it from the head *is* the reconcile.
    ///
    /// **Coverage, recorded beside correctness (independent verify fold, D9).** That
    /// argument is exactly right about the *correctness* of repeats and says nothing
    /// about *coverage*. Terminal orders are never pruned from the family,
    /// `MAX_WO_VISITED_PER_FIRE` is 64 and `SWEEP_PERIOD_SECS` is 60, so a world with
    /// several hundred orders that restarts more often than a full rotation only ever
    /// settles the first `MAX_WO_SETTLE_PER_FIRE` unsettled orders per boot session.
    /// It **converges** rather than starving — a settled order is a no-op on the next
    /// pass, so each boot session advances by the settle budget — which is why this is
    /// a recorded deferral (§15.3) and not a fix. Promoting it means persisting the
    /// cursor in the conventional document beside `licence`.
    settle_cursor: Option<String>,
    /// The last order with a live budget hold that the sweep visited. The next fire
    /// starts after it, so orders that cannot settle never keep the rest waiting.
    settle_held_cursor: Option<crate::workorder::WorkOrderId>,
    /// **E7r1 R1** — orders seen once holding a budget reservation they should not
    /// still have (a `Draft` whose submission was refused after the place). The
    /// compensating release runs on the **second** consecutive sighting, never the
    /// first: a hold placed by the command and a submission still in the same drain
    /// are indistinguishable to a walk, and two Coarse fires apart they are not.
    settle_pending: BTreeSet<crate::workorder::WorkOrderId>,
    /// How many notes were dropped at [`crate::money::MAX_SETTLE_PENDING`] since
    /// boot — counted rather than silent (D9).
    settle_pending_dropped: u64,
    /// **WS02-S4** — the per-requester index of **non-terminal** work orders, so
    /// the draft offer can read `MAX_WORK_ORDERS_PER_REQUESTER` without walking
    /// `industry.workorder`. `project_legal_actions` runs every provider on every
    /// projection pass, including every authoritative submission, and a family
    /// scan there is a walk per projection rather than a walk per commit.
    ///
    /// Maintained on open/terminate by the `ActionStateChanged` observer
    /// [`WorkOrderIndex`] and rebuilt from the family by [`reconcile`] at boot and
    /// on every sweep, so a missed announcement heals inside one sweep period.
    /// The **command** keeps its own bounded scan: the durable-DoS bound must not
    /// rest on a mirror that can lag, and the command has a world to walk with.
    ///
    /// Bounded by the family it mirrors: an entry exists only for a requester
    /// with a live order and is dropped when their last one goes terminal. Keyed
    /// by `mush_economy::principal_token`, the canonical spelling the claim gate
    /// already compares principals by — `PrincipalId` itself is not `Ord`.
    open_orders: BTreeMap<SmolStr, BTreeSet<crate::workorder::WorkOrderId>>,
    /// **Doc 48 unit PL.9** (Q-48-45) — the same index by facility, kept and rebuilt beside
    /// [`Self::open_orders`], so a facility's sale can ask whether an order is open there. The
    /// market's listing runs in the market's context, which may not read `industry.workorder`.
    open_at: BTreeMap<ObjId, BTreeSet<crate::workorder::WorkOrderId>>,
    /// **Doc 48e (services G17)** — the orders at each facility that are past their draft (and any
    /// org approval) and not yet terminal: the ones that hold a slot. A `Draft` escrows nothing,
    /// so a facility's running costs (tacsim's `port::upkeep`) bill only these as worked.
    worked_at: BTreeMap<ObjId, BTreeSet<crate::workorder::WorkOrderId>>,
    /// **WS02-S5b** — `Draft` orders the last complete sweep found no longer
    /// matching the recipe authority, and why.
    ///
    /// A pack republication is a legitimate operator act, and it silently leaves
    /// every draft pinned against the old lines behind: the draft still submits,
    /// still produces and still mints `order.pinned().outputs()`, because nothing
    /// on the submit path compares the LINES (both upstream re-checks compare the
    /// digest). [`reconcile`] rebuilds this map from the family on every sweep, so
    /// a draft that goes non-`Draft` drops out of it and a repaired pack clears it.
    ///
    /// It is a refusal, never a durable transition: a module tick holds a `Ctx`,
    /// whose typed-family capability is read-only by construction, and one
    /// `submit_authoritative` per drifted order is what cut 2's fold C4 forbids
    /// this arm outright (`money::sweep` records the same wall). So the state stays
    /// `Draft` on the record, `@wo/submit` refuses it, and `@wo/cancel` — which the
    /// requester can always type — is the exit that actually writes `Cancelled`.
    drifted_drafts: BTreeMap<crate::workorder::WorkOrderId, DraftDrift>,
    /// CRIT-14: whether the last work-order reconciliation scan hit its page
    /// budget or failed. Callers that enforce work-order caps or delivery gates
    /// fail CLOSED when this is true.
    orders_truncated: bool,
    /// P2-MOD-49: bounded per-claim cooldown table `(claim_id, kind) -> last_paged_wall_secs`
    /// deduplicating level-2 `@claim/seize` (pledged) and `@claim/contest` (disputed) staff pages.
    claim_pages: BTreeMap<(crate::record::ClaimId, u8), i64>,
    /// P2-MOD-49: total deduplicated level-2 `@claim/*` staff pages emitted since boot.
    claim_pages_emitted: u64,
    /// Phase 2: `(action_state_rev, economy_store_rev)` from the last complete
    /// reconciliation, plus whether any deposit carries an external provider, so
    /// idle 60 s sweeps short-circuit in O(1).
    last_reconcile_revs: Option<(u64, u64)>,
    has_external_deposits: bool,
}

impl IndustryStore {
    /// Name the extraction-licence instrument.
    pub fn set_licence(&mut self, instrument: Option<InstrumentId>) {
        self.licence = instrument;
    }

    /// The extraction-licence instrument, if this deployment names one.
    #[must_use]
    pub const fn licence(&self) -> Option<&InstrumentId> {
        self.licence.as_ref()
    }

    /// **E7r1 R1** — where the budget sweep resumes.
    #[must_use]
    pub fn settle_cursor(&self) -> Option<&str> {
        self.settle_cursor.as_deref()
    }

    /// Advance the budget sweep past the last work order it **visited**.
    pub fn set_settle_cursor(&mut self, cursor: Option<String>) {
        self.settle_cursor = cursor;
    }

    /// The last order with a live budget hold that the sweep visited.
    pub(crate) const fn settle_held_cursor(&self) -> Option<crate::workorder::WorkOrderId> {
        self.settle_held_cursor
    }

    /// Record the last order with a live budget hold that the sweep visited.
    pub(crate) fn set_settle_held_cursor(&mut self, order: crate::workorder::WorkOrderId) {
        self.settle_held_cursor = Some(order);
    }

    /// Note one order as carrying an unexpected reservation; `true` once it has been
    /// seen on **two** consecutive fires and the compensating release is due.
    ///
    /// Bounded by [`crate::money::MAX_SETTLE_PENDING`] (independent verify fold, D9):
    /// the set had no declared cap and no constant ceiling, only requesters ×
    /// `MAX_WORK_ORDERS_PER_REQUESTER`. Past the cap a **fresh** note is dropped and
    /// counted rather than inserted — an order already noted still promotes — so the
    /// only cost is that one orphan waits another rotation, which the attempt-scoped
    /// settle key makes safe.
    pub fn note_settle_pending(&mut self, order: crate::workorder::WorkOrderId) -> bool {
        if self.settle_pending.contains(&order) {
            return true;
        }
        if self.settle_pending.len() >= crate::money::MAX_SETTLE_PENDING {
            self.settle_pending_dropped = self.settle_pending_dropped.saturating_add(1);
            return false;
        }
        self.settle_pending.insert(order);
        false
    }

    /// How many settlement notes were dropped at the cap since boot (D9).
    #[must_use]
    pub const fn settle_pending_dropped(&self) -> u64 {
        self.settle_pending_dropped
    }

    /// How many orders currently carry a settlement note (D9's observable).
    #[must_use]
    pub fn settle_pending_len(&self) -> usize {
        self.settle_pending.len()
    }

    /// Forget one order's pending note (its state moved on, or the release landed).
    pub fn clear_settle_pending(&mut self, order: crate::workorder::WorkOrderId) {
        self.settle_pending.remove(&order);
    }

    /// **WS02-S4** — how many non-terminal work orders this requester holds, from
    /// the RAM index rather than a walk of `industry.workorder`.
    #[must_use]
    pub fn open_work_orders(&self, requester: &PrincipalId) -> usize {
        self.open_orders
            .get(&mush_economy::principal_token(requester))
            .map_or(0, BTreeSet::len)
    }

    /// Open (non-terminal) work order IDs recorded for `requester` in the RAM index.
    #[must_use]
    pub fn open_order_ids(&self, requester: &PrincipalId) -> Vec<crate::workorder::WorkOrderId> {
        self.open_orders
            .get(&mush_economy::principal_token(requester))
            .map(|set| set.iter().copied().collect())
            .unwrap_or_default()
    }

    /// CRIT-14: whether the last work-order scan truncated or errored.
    #[must_use]
    pub const fn orders_truncated(&self) -> bool {
        self.orders_truncated
    }

    /// Note one work order as live or terminal. Idempotent by construction — the
    /// index is a set of ids, not a delta count, so replaying one announcement
    /// changes nothing and a missed one is repaired by the next [`reconcile`].
    pub fn note_work_order(
        &mut self,
        requester: &PrincipalId,
        order: crate::workorder::WorkOrderId,
        open: bool,
    ) {
        let token = mush_economy::principal_token(requester);
        if open {
            self.open_orders.entry(token).or_default().insert(order);
        } else if let Some(live) = self.open_orders.get_mut(&token) {
            live.remove(&order);
            if live.is_empty() {
                self.open_orders.remove(&token);
            }
        }
    }

    /// **Doc 48 unit PL.9** — note one work order at `facility` as live or terminal, as
    /// [`Self::note_work_order`] does by requester; `worked` when it is also past its draft
    /// ([`Self::worked_orders_at`]).
    pub fn note_facility_order(
        &mut self,
        facility: ObjId,
        order: crate::workorder::WorkOrderId,
        open: bool,
        worked: bool,
    ) {
        if open && worked {
            self.worked_at.entry(facility).or_default().insert(order);
        } else if let Some(live) = self.worked_at.get_mut(&facility) {
            live.remove(&order);
            if live.is_empty() {
                self.worked_at.remove(&facility);
            }
        }
        if open {
            self.open_at.entry(facility).or_default().insert(order);
        } else if let Some(live) = self.open_at.get_mut(&facility) {
            live.remove(&order);
            if live.is_empty() {
                self.open_at.remove(&facility);
            }
        }
    }

    /// **Doc 48 unit PL.9** — how many non-terminal work orders stand at `facility`, from the
    /// RAM index.
    #[must_use]
    pub fn open_orders_at(&self, facility: ObjId) -> usize {
        self.open_at.get(&facility).map_or(0, BTreeSet::len)
    }

    /// **Doc 48e (services G17)** — how many orders at `facility` are past their draft and not
    /// terminal: [`Self::open_orders_at`] less its drafts. A facility's worked slots.
    #[must_use]
    pub fn worked_orders_at(&self, facility: ObjId) -> usize {
        self.worked_at.get(&facility).map_or(0, BTreeSet::len)
    }

    /// How many requesters currently hold a live order (the index's observable).
    #[must_use]
    pub fn open_requesters(&self) -> usize {
        self.open_orders.len()
    }

    /// **WS02-S5b** — why the last complete sweep found this `Draft` no longer
    /// matching the recipe authority, if it did.
    #[must_use]
    pub fn drift_cancelled(&self, order: crate::workorder::WorkOrderId) -> Option<DraftDrift> {
        self.drifted_drafts.get(&order).copied()
    }

    /// How many drafts the last complete sweep cancelled (the arm's observable).
    #[must_use]
    pub fn drift_cancelled_len(&self) -> usize {
        self.drifted_drafts.len()
    }

    /// Whether one body is quarantined.
    #[must_use]
    pub fn is_quarantined(&self, deposit: OreDepositId) -> bool {
        self.quarantined.contains_key(&deposit)
    }

    /// Why one body is quarantined.
    #[must_use]
    pub fn quarantine(&self, deposit: OreDepositId) -> Option<Quarantine> {
        self.quarantined.get(&deposit).copied()
    }

    /// Every quarantined body, in canonical order.
    #[must_use]
    pub fn quarantined(&self) -> Vec<(OreDepositId, Quarantine)> {
        self.quarantined
            .iter()
            .map(|(id, why)| (*id, *why))
            .collect()
    }

    /// Whether one facility is quarantined (R4): its capacity book is gone while a
    /// live work order still holds a slot there.
    #[must_use]
    pub fn is_facility_quarantined(&self, object: ObjId) -> bool {
        self.facility_quarantined.contains_key(&object)
    }

    /// Why one facility is quarantined.
    #[must_use]
    pub fn facility_quarantine(&self, object: ObjId) -> Option<FacilityQuarantine> {
        self.facility_quarantined.get(&object).copied()
    }

    /// Every quarantined facility, in canonical order.
    #[must_use]
    pub fn facilities_quarantined(&self) -> Vec<(ObjId, FacilityQuarantine)> {
        self.facility_quarantined
            .iter()
            .map(|(id, why)| (*id, *why))
            .collect()
    }

    /// One body's disclosure document.
    #[must_use]
    pub fn survey(&self, deposit: OreDepositId) -> Option<&SurveyDoc> {
        self.surveys.get(&deposit)
    }

    /// Install one disclosure document (the single RAM write path).
    pub fn put_survey(&mut self, doc: SurveyDoc) {
        self.surveys.insert(doc.deposit(), doc);
    }

    /// Whether the marker mirror is complete enough to answer a fact.
    #[must_use]
    pub const fn is_complete(&self) -> bool {
        self.complete
    }

    /// How many reconciliations have run.
    #[must_use]
    pub const fn reconciliations(&self) -> u64 {
        self.reconciliations
    }

    /// One extraction applied marker, if the mirror has it.
    #[must_use]
    pub fn marker(&self, id: &str) -> Option<&AppliedMarker> {
        self.applied.get(id)
    }

    /// One work-order completion marker, if the mirror has it.
    #[must_use]
    pub fn wo_marker(&self, id: &str) -> Option<&WorkOrderMarker> {
        self.wo_applied.get(id)
    }

    /// One facility definition document, if hydrated.
    #[must_use]
    pub fn facility(&self, object: ObjId) -> Option<&FacilityRecord> {
        self.facilities.get(&object)
    }

    /// Install one facility definition document (the single RAM write path).
    pub fn put_facility(&mut self, facility: FacilityRecord) {
        self.facilities.insert(facility.object(), facility);
    }

    /// Every hydrated facility, in canonical order.
    #[must_use]
    pub fn facilities(&self) -> Vec<&FacilityRecord> {
        self.facilities.values().collect()
    }

    /// Every mirrored marker of one kind, newest last.
    #[must_use]
    pub fn markers_of(&self, kind: &str) -> Vec<&AppliedMarker> {
        self.applied
            .values()
            .filter(|marker| marker.kind() == kind)
            .collect()
    }

    /// The next ordinal inside one IC second, for a submission discriminator.
    pub fn next_attempt(&mut self, at: i64) -> u32 {
        if self.attempt_at == at {
            self.attempt_seq = self.attempt_seq.saturating_add(1);
        } else {
            self.attempt_at = at;
            self.attempt_seq = 0;
        }
        self.attempt_seq
    }

    /// Record a level-2 `@claim/*` staff page for `(claim, kind)` at wall second
    /// `now`, returning `true` iff a fresh page should be emitted (not already
    /// paged within [`CLAIM_PAGE_COOLDOWN_SECS`]). Bounded at [`MAX_CLAIM_PAGES`]
    /// (P2-MOD-49).
    pub fn note_claim_page(&mut self, claim: crate::record::ClaimId, kind: u8, now: i64) -> bool {
        let key = (claim, kind);
        if let Some(&last) = self.claim_pages.get(&key)
            && now.saturating_sub(last) < CLAIM_PAGE_COOLDOWN_SECS
        {
            return false;
        }
        if !self.claim_pages.contains_key(&key) && self.claim_pages.len() >= MAX_CLAIM_PAGES {
            self.claim_pages
                .retain(|_, last| now.saturating_sub(*last) < CLAIM_PAGE_COOLDOWN_SECS);
            if self.claim_pages.len() >= MAX_CLAIM_PAGES
                && let Some(oldest) = self
                    .claim_pages
                    .iter()
                    .min_by_key(|(_, last)| **last)
                    .map(|(k, _)| *k)
            {
                self.claim_pages.remove(&oldest);
            }
        }
        self.claim_pages.insert(key, now);
        self.claim_pages_emitted = self.claim_pages_emitted.saturating_add(1);
        true
    }

    /// Total deduplicated level-2 `@claim/*` staff pages emitted since boot (P2-MOD-49).
    #[must_use]
    pub const fn claim_pages_emitted(&self) -> u64 {
        self.claim_pages_emitted
    }
}

/// Load the one conventional document family, skipping a corrupt one **loudly**
/// and marking its subject.
///
/// # Panics
/// Never: every arm is total.
pub fn hydrate(store: &mut IndustryStore, kv: &[(SmolStr, serde_json::Value)]) {
    let mut lost = BTreeSet::new();
    for (key, value) in kv {
        // E7c4 B1: facility definition documents — skipped LOUDLY on a wire
        // failure, exactly as a survey is; the loss is availability (a facility
        // whose document is gone offers no slots), the fail-closed direction.
        if let Some(object) = facility_of_key(key.as_str()) {
            match serde_json::from_value::<FacilityRecord>(value.clone()) {
                Ok(facility) if facility.object() == object => store.put_facility(facility),
                Ok(_) | Err(_) => {
                    tracing::error!(
                        target: "industry",
                        key = %key,
                        "industry: a facility document failed its wire or disagrees with its \
                         key; skipped"
                    );
                }
            }
            continue;
        }
        let Some(deposit) = survey_of_key(key.as_str()) else {
            // A key this crate does not own. Not an error: the namespace may
            // grow, and a boot must not refuse on a document it will simply
            // never read.
            continue;
        };
        match serde_json::from_value::<SurveyDoc>(value.clone()) {
            Ok(doc) if doc.deposit() == deposit => {
                store.put_survey(doc);
            }
            Ok(doc) => {
                // The key and the document disagree: a key is not proof of what
                // it names (cut 2's fold C10, same rule).
                tracing::error!(
                    target: "industry",
                    key = %key,
                    named = %doc.deposit(),
                    "industry: a survey document disagrees with its own key; skipped"
                );
                lost.insert(deposit);
            }
            Err(error) => {
                tracing::error!(
                    target: "industry",
                    key = %key,
                    %error,
                    "industry: a survey document failed its wire; skipped, and its body is marked"
                );
                lost.insert(deposit);
            }
        }
    }
    for deposit in lost {
        store.quarantined.insert(deposit, Quarantine::SurveyLost);
    }
}

/// Queue one facility definition document write (E7c4 B1, legacy-post-image).
pub fn persist_facility(out: &mut Outbox, facility: &FacilityRecord) {
    let Ok(value) = serde_json::to_value(facility) else {
        tracing::error!(
            target: "industry",
            object = facility.object().0,
            "industry: a facility document would not serialize; not written"
        );
        return;
    };
    out.defer(mush_core::Deferred::Persist(mush_core::ModuleOp {
        ns: SmolStr::new_static(NS),
        op: mush_core::ModuleWrite::JsonSet {
            key: crate::facility::facility_key(facility.object()),
            value,
        },
    }));
}

/// Queue one survey document write.
pub fn persist_survey(out: &mut Outbox, doc: &SurveyDoc) {
    let Ok(value) = serde_json::to_value(doc) else {
        tracing::error!(
            target: "industry",
            deposit = %doc.deposit(),
            "industry: a survey document would not serialize; not written"
        );
        return;
    };
    out.defer(mush_core::Deferred::Persist(mush_core::ModuleOp {
        ns: SmolStr::new_static(NS),
        op: mush_core::ModuleWrite::JsonSet {
            key: survey_key(doc.deposit()),
            value,
        },
    }));
}

/// The cross-family reconciliation the kernel cannot make, plus the marker
/// mirror refresh.
///
/// Bounded on records **visited**, never on records matched (D-LBK-5), and
/// deliberately **off the command path** — boot and the coarse sweep keep the
/// mirror, which is exactly what 08i answer 15 grants.
///
/// **WS02-S5b**: `recipes` is the recipe authority the module was composed with,
/// and it is what lets the work-order walk this function already makes ask the
/// one question no ingress asks — whether a `Draft`'s pinned lines are still the
/// ones the pack publishes. `None` (a server that composed no authority, which
/// can draft nothing anyway) marks nothing rather than guessing.
/// Revision-gated wrapper for the periodic 60 s `industry.sweep` tick: skips
/// full-family scans when neither typed action state nor `EconomyStore` has
/// changed since the last clean pass and no open drafts or external deposits
/// require re-checking against live recipe/draw tables.
pub(crate) fn reconcile_if_changed(
    ctx: &mut mush_core::ModuleCtx<'_>,
    families: &crate::IndustryFamilies,
    recipes: Option<&dyn crate::workorder::RecipeAuthority>,
    draws: Option<&dyn crate::seams::ExternalDraws>,
) {
    let cur_revs = ctx.typed_state.store_revision().map(|action_rev| {
        (
            action_rev,
            ctx.w.module_state_rev::<mush_economy::EconomyStore>(),
        )
    });
    if let Some(revs) = cur_revs
        && ctx.w.module_state::<IndustryStore>().is_some_and(|s| {
            s.complete
                && !s.orders_truncated
                && s.reconciliations > 0
                && s.quarantined.is_empty()
                && s.facility_quarantined.is_empty()
                && !s.has_external_deposits
                && s.open_orders.is_empty()
                && s.drifted_drafts.is_empty()
                && s.last_reconcile_revs == Some(revs)
        })
    {
        if let Some(store) = ctx.w.module_state_mut::<IndustryStore>() {
            store.reconciliations = store.reconciliations.saturating_add(1);
        }
        return;
    }
    reconcile(ctx, families, recipes, draws);
}

/// Rebuild the RAM projection from the typed families.
pub fn reconcile(
    ctx: &mut mush_core::ModuleCtx<'_>,
    families: &crate::IndustryFamilies,
    recipes: Option<&dyn crate::workorder::RecipeAuthority>,
    draws: Option<&dyn crate::seams::ExternalDraws>,
) {
    let mut quarantined: BTreeMap<OreDepositId, Quarantine> = BTreeMap::new();
    // Doc 20 §3.4 (cut SM.6): every body an external provider works, gathered on
    // the deposit walk (so bounded by it) for the draws invariant below.
    let mut externals: Vec<OreDeposit> = Vec::new();
    let mut applied: BTreeMap<SmolStr, AppliedMarker> = BTreeMap::new();
    let mut complete = true;

    // ---- the deposits, and the three cross-cutting shapes ----
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_LIST_PAGES {
            complete = false;
            break;
        }
        pages += 1;
        let page = match ctx.scan_action_state(
            &families.deposits,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) {
            Ok(page) => page,
            Err(error) => {
                tracing::error!(
                    target: "industry",
                    %error,
                    "industry: the deposit family is unreadable at boot"
                );
                complete = false;
                break;
            }
        };
        let mut rows: Vec<OreDeposit> = Vec::new();
        for entry in page.entries() {
            rows.push(entry.value().clone());
        }
        let next = page.next_after().map(ToString::to_string);
        for deposit in rows {
            if let Some(why) = deposit_quarantine(ctx.w, &deposit) {
                quarantined.insert(deposit.id(), why);
            }
            if deposit.external().is_some() {
                externals.push(deposit);
            }
        }
        match next {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }

    // ---- doc 20 §3.4, cut SM.6: the external draws invariant ----
    let draws_quarantined = external_draws(ctx, families, &externals, draws);
    for (deposit, why) in &draws_quarantined {
        quarantined.entry(*deposit).or_insert(*why);
    }

    // ---- the marker mirror the facts answer from ----
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    // E7c3 verify fold R1: cut 2 carries this flag and cut 3 dropped it. The RAM
    // mirror keeps only the newest `MAX_APPLIED_MARKERS`, but `is_complete()`
    // stayed true after a `pop_first`, so `facts::resolve` answered `None`
    // (unsatisfied) for the older-but-durable, committed markers while the newest
    // answered `Some` — a silent, non-monotone flip a reboot re-derived. A pruned
    // mirror is truncated, and a truncated mirror is fail-closed for the WHOLE
    // family, exactly as cut 2 arranges (same 4096 cap / 256-page budget).
    let mut truncated = false;
    loop {
        if pages >= crate::record::MAX_MARKER_PAGES {
            tracing::error!(
                target: "industry",
                "industry: the applied-marker walk hit its page budget; the fact mirror is \
                 incomplete and answers nothing"
            );
            complete = false;
            break;
        }
        pages += 1;
        let page = match ctx.scan_action_state(
            &families.applied,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) {
            Ok(page) => page,
            Err(error) => {
                tracing::error!(
                    target: "industry",
                    %error,
                    "industry: the applied-marker family is unreadable at boot"
                );
                complete = false;
                break;
            }
        };
        let mut rows: Vec<(SmolStr, AppliedMarker)> = Vec::new();
        for entry in page.entries() {
            if entry.encoded_key().len() <= MAX_MARKER_ID_BYTES {
                rows.push((SmolStr::new(entry.encoded_key()), entry.value().clone()));
            }
        }
        let next = page.next_after().map(ToString::to_string);
        for (key, marker) in rows {
            applied.insert(key, marker);
            // Canonical key order IS time order (the id carries the IC second
            // first), so keeping the newest is a `pop_first`, never a sort.
            while applied.len() > MAX_APPLIED_MARKERS {
                applied.pop_first();
                truncated = true;
            }
        }
        match next {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    if truncated {
        // A pruned mirror is not "behind by one sweep" — it is a mirror that
        // silently drops committed markers, so it answers NOTHING for the whole
        // family until the durable family is pruned (cut 4's seam). An operator
        // event, not a note.
        tracing::error!(
            target: "industry",
            markers = applied.len(),
            "industry: the applied-marker mirror is truncated; every industry fact answers \
             unsatisfied until the durable marker family is pruned (cut 4)"
        );
        complete = false;
    }

    // ---- E7c4 B7: the work-order completion-marker mirror ----
    let mut wo_applied: BTreeMap<SmolStr, WorkOrderMarker> = BTreeMap::new();
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_MARKER_PAGES {
            complete = false;
            break;
        }
        pages += 1;
        let page = match ctx.scan_action_state(
            &families.wo_applied,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) {
            Ok(page) => page,
            Err(_) => {
                complete = false;
                break;
            }
        };
        let mut rows: Vec<(SmolStr, WorkOrderMarker)> = Vec::new();
        for entry in page.entries() {
            if entry.encoded_key().len() <= MAX_MARKER_ID_BYTES {
                rows.push((SmolStr::new(entry.encoded_key()), entry.value().clone()));
            }
        }
        let next = page.next_after().map(ToString::to_string);
        for (key, marker) in rows {
            wo_applied.insert(key, marker);
            while wo_applied.len() > MAX_APPLIED_MARKERS {
                wo_applied.pop_first();
                complete = false;
            }
        }
        match next {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }

    // ---- E7c4 R4: the work-order → capacity cross-family check ----
    // The kernel refuses a boot on a *corrupt* authoritative record, but "missing
    // is not corrupt": if a facility's capacity book (`industry.facility_slots`
    // AND `industry.facility_book`) is wholly absent while a live work order still
    // holds a slot there, `available_slots` would read `maximum_slots` — the one
    // fail-open direction §3.4 forbids. Quarantine such a facility so its
    // availability reads 0 and every submit refuses (its reservations stand — the
    // slot the vanished book held is not released). A corrupt (not absent)
    // authoritative work order still refuses the whole boot by design.
    let mut facility_quarantined: BTreeMap<ObjId, FacilityQuarantine> = BTreeMap::new();
    // WS02-S4: the per-requester open-order index, rebuilt on the walk this loop
    // was already making. Installed only if the walk saw the whole family — a
    // truncated walk would under-count, and an under-counting index is a cap that
    // silently stops being read.
    let mut open_orders: BTreeMap<SmolStr, BTreeSet<crate::workorder::WorkOrderId>> =
        BTreeMap::new();
    let mut open_at: BTreeMap<ObjId, BTreeSet<crate::workorder::WorkOrderId>> = BTreeMap::new();
    let mut worked_at: BTreeMap<ObjId, BTreeSet<crate::workorder::WorkOrderId>> = BTreeMap::new();
    // WS02-S5b: the drafts whose pinned lines the authority no longer publishes,
    // gathered on the same walk and under the same page budget.
    let mut drifted: BTreeMap<crate::workorder::WorkOrderId, DraftDrift> = BTreeMap::new();
    let mut orders_complete = true;
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_LIST_PAGES {
            // P2-MOD-15: work-order scan truncation flips `orders_truncated`
            // (failing closed work-order cap/delivery paths) without flipping
            // `complete` (the completion-marker mirror completeness flag), so
            // retained terminal work orders cannot brick `IndustryFactProvider`
            // or kernel-bound refit/integration operations.
            tracing::error!(
                target: "industry",
                pages,
                "industry: the work-order walk hit its page budget; work-order caps \
                 fail closed until terminal orders prune"
            );
            orders_complete = false;
            break;
        }
        pages += 1;
        let page = match ctx.scan_action_state(
            &families.work_orders,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) {
            Ok(page) => page,
            Err(_) => {
                complete = false;
                orders_complete = false;
                break;
            }
        };
        let mut rows: Vec<crate::workorder::WorkOrder> = Vec::new();
        for entry in page.entries() {
            rows.push(entry.value().clone());
        }
        let next = page.next_after().map(ToString::to_string);
        for order in rows {
            if !order.state().is_terminal() {
                open_orders
                    .entry(mush_economy::principal_token(order.requester()))
                    .or_default()
                    .insert(order.id());
                open_at
                    .entry(order.facility())
                    .or_default()
                    .insert(order.id());
                if holds_slot(order.state()) {
                    worked_at
                        .entry(order.facility())
                        .or_default()
                        .insert(order.id());
                }
            }
            // WS02-S5b: only a `Draft` is asked. Past the submit the pin is what
            // the reservation, the production plan and the delivery mint all ran
            // off, and re-pricing a live order against a republished pack would be
            // a second, worse fail-open; a drifted *running* order is the
            // schedule's own `Stale` problem, which the kernel already skips.
            if let Some(authority) = recipes
                && *order.state() == crate::workorder::WorkOrderState::Draft
                && let Some(why) = draft_drift(authority, ctx.w, &order)
            {
                drifted.insert(order.id(), why);
            }
            if !order.state().holds_resources() {
                continue;
            }
            let facility = order.facility();
            if facility_quarantined.contains_key(&facility) {
                continue;
            }
            let Ok(key) = crate::facility::facility_capacity_key(facility) else {
                continue;
            };
            let book_present = ctx
                .action_state(&families.facility_books, &key)
                .ok()
                .flatten()
                .is_some();
            let scalar_present = ctx
                .action_state(&families.facility_slots, &key)
                .ok()
                .flatten()
                .is_some();
            if !book_present && !scalar_present {
                facility_quarantined.insert(facility, FacilityQuarantine::CapacityLost);
            }
        }
        match next {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    for (facility, why) in &facility_quarantined {
        tracing::error!(
            target: "industry",
            facility = facility.0,
            runbook = why.runbook(),
            "industry: a facility is quarantined — a live work order's capacity book is gone"
        );
    }
    // WS02-S5b: one loud line per cancelled draft and a summary count, because a
    // republication and a forgery are indistinguishable here and only an operator
    // can tell them apart — from the pack history, not from this record.
    for (order, why) in &drifted {
        tracing::error!(
            target: "industry",
            order = %order,
            runbook = why.runbook(),
            "industry: a drafted work order is canceled — its pinned recipe is no longer \
             the one its pack publishes; `@wo/submit` refuses it and the requester must \
             `@wo/cancel` it and redraft"
        );
    }
    if !drifted.is_empty() {
        tracing::error!(
            target: "industry",
            orders = drifted.len(),
            "industry: the sweep canceled drafted work orders whose pinned recipes have \
             drifted from their packs"
        );
    }

    let reconcile_revs = if complete && orders_complete {
        ctx.typed_state.store_revision().map(|action_rev| {
            (
                action_rev,
                ctx.w.module_state_rev::<mush_economy::EconomyStore>(),
            )
        })
    } else {
        None
    };

    let Some(store) = ctx.w.module_state_mut::<IndustryStore>() else {
        return;
    };
    // A survey document that failed its wire at boot already marked its body;
    // keep those marks, because the document walk does not run again here.
    for (deposit, why) in &store.quarantined {
        if *why == Quarantine::SurveyLost {
            quarantined
                .entry(*deposit)
                .or_insert(Quarantine::SurveyLost);
        }
    }
    for (deposit, why) in &quarantined {
        tracing::error!(
            target: "industry",
            deposit = %deposit,
            runbook = why.runbook(),
            "industry: an ore body is quarantined"
        );
    }
    // Doc 20 cut SM.6: a draws quarantine pages once a boot per body, on top of
    // the per-sweep line above, so an operator's pager is not a metronome.
    for (deposit, why) in &draws_quarantined {
        if store.draws_paged.insert(*deposit) {
            tracing::error!(
                target: "industry",
                deposit = %deposit,
                runbook = why.runbook(),
                "industry: PAGE — an externally worked ore body's block is quarantined"
            );
        }
    }
    store.quarantined = quarantined;
    store.facility_quarantined = facility_quarantined;
    store.orders_truncated = !orders_complete;
    if orders_complete {
        store.open_orders = open_orders;
        store.open_at = open_at;
        store.worked_at = worked_at;
        // Same rule, same reason: a truncated walk under-marks, and an
        // under-marking set is a refusal that silently stops being made. Keep the
        // last complete answer rather than installing a partial one.
        store.drifted_drafts = drifted;
    }
    store.applied = applied;
    store.wo_applied = wo_applied;
    store.complete = complete;
    store.has_external_deposits = !externals.is_empty();
    store.last_reconcile_revs = reconcile_revs;
    store.reconciliations = store.reconciliations.saturating_add(1);
}

/// **The external draws invariant** (doc 20 §3.4, D-20-5; cut SM.6; 10b §3.3's
/// handoff): for every body whose `external` is set, `initial_reserve − pool ==
/// drawn`, where `drawn` is the composed [`ExternalDraws`](crate::seams::ExternalDraws)'
/// answer and `pool` the balance at the body's endpoint (absent is 0). No
/// composed seam is [`Quarantine::ExternalUnwired`]; a `None` answer is
/// [`Quarantine::DrawsUnanswered`]; anything else that disagrees — a balance
/// above the reserve included — is [`Quarantine::DrawsMismatch`]. Then **every
/// body sharing a quarantined body's place and provider** is quarantined with
/// the same cause: that is the block ("a mismatch quarantines the block
/// fail-closed"). Bounded by `externals`, which the deposit walk bounded.
fn external_draws(
    ctx: &mush_core::ModuleCtx<'_>,
    families: &crate::IndustryFamilies,
    externals: &[OreDeposit],
    draws: Option<&dyn crate::seams::ExternalDraws>,
) -> BTreeMap<OreDepositId, Quarantine> {
    let mut blocks: BTreeMap<(ObjId, SmolStr), Quarantine> = BTreeMap::new();
    for deposit in externals {
        let Some(provider) = deposit.external() else {
            continue;
        };
        let why = match draws {
            None => Some(Quarantine::ExternalUnwired),
            Some(draws) => match draws.drawn(ctx, deposit) {
                None => Some(Quarantine::DrawsUnanswered),
                Some(drawn) => {
                    let balance = mush_inventory::pool_key(deposit.endpoint(), deposit.commodity())
                        .ok()
                        .and_then(|key| ctx.action_state(&families.inventory.pools, &key).ok())
                        .map(|scalar| {
                            scalar.and_then(|scalar| u64::try_from(scalar.current()).ok())
                        });
                    match balance {
                        // The pool family is unreadable: the invariant cannot be
                        // checked, so the block is closed.
                        None => Some(Quarantine::DrawsUnanswered),
                        Some(balance) => {
                            let balance = balance.unwrap_or(0);
                            if deposit.initial_reserve().checked_sub(balance) == Some(drawn) {
                                None
                            } else {
                                Some(Quarantine::DrawsMismatch)
                            }
                        }
                    }
                }
            },
        };
        if let Some(why) = why {
            blocks
                .entry((deposit.place(), provider.clone()))
                .or_insert(why);
        }
    }
    let mut out = BTreeMap::new();
    for deposit in externals {
        let Some(provider) = deposit.external() else {
            continue;
        };
        if let Some(why) = blocks.get(&(deposit.place(), provider.clone())) {
            out.insert(deposit.id(), *why);
        }
    }
    out
}

/// Largest number of touched keys one announcement is decoded from — well past
/// what a single work-order commit touches, and never an unbounded walk.
const MAX_INDEX_NOTES: usize = 64;

/// **WS02-S4** — the `industry.workorder` open-order index, maintained on
/// open/terminate.
///
/// Interface plan I13's `ActionStateChanged` is the only seam that says "this
/// typed record went live" with a world in hand: a `prepare_authoritative`
/// provider has no world and cannot touch module state, and the coarse sweep is
/// a minute away. So the index is announced into here, and [`reconcile`] rebuilds
/// it from the family at boot and on every sweep — a missed announcement costs at
/// most one sweep period of drift, and the **command**'s own bounded scan, which
/// this does not replace, keeps enforcing the durable cap exactly meanwhile.
///
/// It writes RAM only. An observer of this event must not persist: it runs after
/// the commit's own flush, and a queued legacy op would make the next prepared
/// action's flush refuse itself as mixed work.
pub(crate) struct WorkOrderIndex {
    pub(crate) work_orders:
        StateFamilyHandle<crate::workorder::WorkOrderId, crate::workorder::WorkOrder>,
}

impl WorldObserver for WorkOrderIndex {
    fn on_event(&self, ctx: &mut Ctx<'_>, ev: &WorldEvent) {
        let WorldEvent::ActionStateChanged {
            owner,
            family,
            keys,
        } = ev
        else {
            return;
        };
        // A foreign owner's family that happens to share a name is not ours to
        // decode (the vitals republish's own rule).
        if owner != self.work_orders.owner() || family != self.work_orders.descriptor().id() {
            return;
        }
        let mut notes: Vec<(
            PrincipalId,
            ObjId,
            crate::workorder::WorkOrderId,
            bool,
            bool,
        )> = Vec::new();
        for key in keys.iter().take(MAX_INDEX_NOTES) {
            let Some(id) = crate::workorder::WorkOrderId::parse(key) else {
                continue;
            };
            // A record that is gone leaves its note where it was: orders are never
            // pruned, so this cannot happen, and if it ever does the next
            // `reconcile` is the repair rather than a guessed-at requester.
            let Ok(Some(order)) = ctx.action_state(&self.work_orders, &id) else {
                continue;
            };
            notes.push((
                order.requester().clone(),
                order.facility(),
                order.id(),
                !order.state().is_terminal(),
                holds_slot(order.state()),
            ));
        }
        if keys.len() > MAX_INDEX_NOTES {
            tracing::warn!(
                target: "industry",
                keys = keys.len(),
                cap = MAX_INDEX_NOTES,
                "industry: a work-order commit touched more records than the index cap"
            );
        }
        if let Some(store) = ctx.w.module_state_mut::<IndustryStore>() {
            for (requester, facility, order, open, worked) in notes {
                store.note_work_order(&requester, order, open);
                store.note_facility_order(facility, order, open, worked);
            }
        }
    }
}

/// **WS02-S5b** — whether one `Draft`'s pinned recipe still is the one its pack
/// publishes, and if not, which way it moved.
///
/// The comparison is on the decoded [`crate::PinnedRecipe`] values, not on their JSON:
/// both sides are structs the authority and the record each hold, so a
/// re-ordered or re-spaced blob is not even a representable difference here, and
/// a moved unit count always is.
fn draft_drift(
    recipes: &dyn crate::workorder::RecipeAuthority,
    world: &World,
    order: &crate::workorder::WorkOrder,
) -> Option<DraftDrift> {
    let reference = order.recipe();
    let Some((published, pinned)) =
        recipes.resolve(world, reference.pack(), reference.version(), reference.id())
    else {
        return Some(DraftDrift::Unpublished);
    };
    if published.digest() != reference.digest() {
        return Some(DraftDrift::DigestMoved);
    }
    (pinned != *order.pinned()).then_some(DraftDrift::LinesDiffer)
}

/// The three cross-cutting shapes, asked of one deposit.
fn deposit_quarantine(world: &World, deposit: &OreDeposit) -> Option<Quarantine> {
    let endpoint = deposit.endpoint();
    let vault: VaultId = endpoint.vault();
    let known = world
        .module_state::<EconomyStore>()
        .and_then(|store| store.snapshot().vault(vault).cloned())
        .is_some();
    if !known {
        return Some(Quarantine::VaultMissing);
    }
    if world
        .module_state::<InventoryStore>()
        .is_some_and(|store| store.is_quarantined(EndpointRef(vault)))
    {
        return Some(Quarantine::EndpointQuarantined);
    }
    None
}

/// Whether one ore body is currently quarantined, for a command's own
/// pre-check.
#[must_use]
pub fn is_quarantined(world: &World, deposit: OreDepositId) -> bool {
    world
        .module_state::<IndustryStore>()
        .is_some_and(|store| store.is_quarantined(deposit))
}

/// Whether the actor is staff, re-derived locally because
/// `mush_economy::api::is_staff` is `pub(crate)` (the `mush-market` precedent).
#[must_use]
pub fn is_staff(world: &World, actor: ObjId) -> bool {
    mush_core::perm::has_power(world, actor, mush_core::Powers::SIM_ADMIN)
        || mush_core::perm::has_role(world, actor, mush_core::Role::Royalty)
}

/// **Whether `actor` may order at `facility`** (doc 39 cut IN.3, §4.12, Q-39-30): staff, a
/// principal that acts for the owner, or — at a [`Customers::Public`](crate::facility::Customers)
/// facility — any principal holding an `Active` account of their own. The one predicate
/// `@wo/draft`, `@wo/submit` and the offer's facility book all ask.
#[must_use]
pub fn may_order(world: &World, actor: ObjId, facility: &FacilityRecord) -> bool {
    is_staff(world, actor)
        || mush_economy::acts_for(world, actor, facility.owner())
        || (facility.customers() == crate::facility::Customers::Public
            && world
                .module_state::<mush_economy::EconomyStore>()
                .is_some_and(|store| {
                    store
                        .snapshot()
                        .accounts_of(&PrincipalId::Object(actor))
                        .any(|account| account.status == mush_economy::AccountStatus::Active)
                }))
}

/// **A facility passed to its buyer** (doc 48 unit PL.9, Q-48-45, Q-48-53): its owner replaced and
/// it owner-held ([`FacilityRecord::sold_to`]), persisted. `public` keeps it open to every
/// customer (a sold yard). The payee follows the owner (`money::payee_account` reads the live
/// record). A facility already the buyer's is left as it is, so a replayed settlement does
/// nothing.
///
/// # Errors
/// No such facility, or a revision at its bound.
pub fn sell_facility(
    ctx: &mut mush_core::Ctx<'_>,
    object: ObjId,
    owner: PrincipalId,
    public: bool,
) -> Result<(), String> {
    let facility = ctx
        .w
        .module_state::<IndustryStore>()
        .and_then(|store| store.facility(object).cloned())
        .ok_or("no such facility")?;
    if *facility.owner() == owner && !facility.holding().is_authored() {
        return Ok(());
    }
    let sold = facility
        .sold_to(owner, public)
        .map_err(|error| error.to_string())?;
    persist_facility(ctx.out, &sold);
    if let Some(store) = ctx.w.module_state_mut::<IndustryStore>() {
        store.put_facility(sold);
    }
    Ok(())
}

/// Install a composition-authored facility without replacing an existing identity.
/// The content owner validates its location and institution before calling.
pub fn install_authored_facility(
    ctx: &mut mush_core::Ctx<'_>,
    facility: FacilityRecord,
) -> Result<(), String> {
    let store = ctx
        .w
        .module_state::<IndustryStore>()
        .ok_or("Industry unavailable")?;
    if let Some(existing) = store.facility(facility.object()) {
        // Doc 48 unit PL.6 (Q-48-25): a lane bump that only grows the capabilities (Stickney's
        // yard taking `tacsim.yard.heavy`) widens the facility in place, then applies as any
        // other bump does. Neither revision moves (`FacilityRecord::with_capabilities_grown`).
        if existing.grows_to(&facility) {
            let grown = existing
                .with_capabilities_grown(facility.capabilities())
                .map_err(|error| error.to_string())?;
            persist_facility(ctx.out, &grown);
            if let Some(store) = ctx.w.module_state_mut::<IndustryStore>() {
                store.put_facility(grown);
            }
            return install_authored_facility(ctx, facility);
        }
        if !existing.stands_as_authored(&facility) {
            return Err("Authored facility identity drift".into());
        }
        // Doc 48 unit PL.9 (Q-48-53): an owner-held facility keeps its owner's terms; the lane
        // applies it without reverting them.
        if !existing.holding().is_authored() {
            return Ok(());
        }
        if existing.cost() == facility.cost() && existing.customers() == facility.customers() {
            return Ok(());
        }
        // Doc 39 cut IN.4: a changed cost model re-prices the facility in place, bumping its
        // policy revision so an order drafted against the old numbers re-validates. Cut IN.3:
        // a changed customer policy is the same kind of change, in the same bump.
        let mut repriced = existing.clone();
        if existing.cost() != facility.cost() {
            repriced = repriced
                .with_cost(facility.cost().copied())
                .map_err(|error| error.to_string())?;
        }
        if existing.customers() != facility.customers() {
            repriced = repriced
                .with_customers(facility.customers())
                .map_err(|error| error.to_string())?;
        }
        persist_facility(ctx.out, &repriced);
        if let Some(store) = ctx.w.module_state_mut::<IndustryStore>() {
            store.put_facility(repriced);
        }
        return Ok(());
    }
    if ctx.w.get(facility.object()).is_none() {
        return Err("Authored facility object missing".into());
    }
    persist_facility(ctx.out, &facility);
    if let Some(store) = ctx.w.module_state_mut::<IndustryStore>() {
        store.put_facility(facility);
    }
    Ok(())
}

/// **Whether an order in `state` holds one of its facility's slots** (doc 48e, services G17):
/// past its draft and any org approval it waits on, so its budget is held, and not yet
/// terminal. A draft or an order awaiting approval has reserved nothing.
fn holds_slot(state: &crate::workorder::WorkOrderState) -> bool {
    !state.is_terminal()
        && !matches!(
            state,
            crate::workorder::WorkOrderState::Draft
                | crate::workorder::WorkOrderState::AwaitingApproval { .. }
        )
}

#[cfg(test)]
mod worked_index_tests {
    use super::*;
    use crate::workorder::WorkOrderId;

    /// **Doc 48e (services G17): a draft holds no slot.** The facility index counts a draft as
    /// open (it still blocks a sale) but not as worked (it is never billed as busy); once
    /// submitted it is both, and at its end neither.
    #[test]
    fn g17_a_draft_is_open_but_not_worked() {
        let mut store = IndustryStore::default();
        let (facility, order) = (ObjId(7), WorkOrderId(1));
        store.note_facility_order(facility, order, true, false);
        assert_eq!(store.open_orders_at(facility), 1);
        assert_eq!(store.worked_orders_at(facility), 0, "a draft is not worked");
        store.note_facility_order(facility, order, true, true);
        assert_eq!(store.open_orders_at(facility), 1);
        assert_eq!(store.worked_orders_at(facility), 1, "a submitted order is");
        store.note_facility_order(facility, order, false, true);
        assert_eq!(store.open_orders_at(facility), 0);
        assert_eq!(
            store.worked_orders_at(facility),
            0,
            "a closed order is neither"
        );
    }
}
