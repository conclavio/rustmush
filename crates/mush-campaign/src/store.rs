//! The campaign store, its persistence and its boot (E7 cut 9).
//!
//! ## The document discipline (§4 rules 1 and 2)
//!
//! | doc | class | a refused one |
//! |---|---|---|
//! | `op:{id}` | container | **held, never deleted**, its subject marked and staff paged |
//! | `formation:{id}` | container | **held, never deleted**, its subject marked |
//! | `campaign_meta` | allocators + the tick cursor | tolerated field by field, floored by the keys |
//!
//! An operation is a container for the same reason a tenancy is: its state **is**
//! the record — and, unlike a tenancy, it may be holding a live money `Hold` whose
//! only statement of purpose is this document. Deleting it would strand the
//! attacker's funds with nothing left in the world to say what they were for. So a
//! refused document is **held** (cut 6's `JourneyBook::held` precedent), the world
//! still boots, and staff are paged with the decode error and the command.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_core::module::{ModuleOp, ModuleWrite};
use mush_core::{Ctx, Outbox, World};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::formation::{FormationAuthority, FormationKind, FormationNode};
use crate::ids::{FormationId, OperationId, formation_key, operation_key};
use crate::record::{OperationDoc, UnitRef};
use crate::seat::{
    CrewComplement, MAX_SEAT_OFFERS_PER_OPERATION, MusterReport, SeatGrant, SeatOffer, SeatOfferId,
    crew_key, muster_key, seat_grant_key, seat_offer_key,
};

/// The module's persistence namespace and registered name.
pub const NS: &str = "campaign";
/// The allocator/cursor document.
pub const META_KEY: &str = "campaign_meta";
/// The largest number of operations one world may carry.
pub const MAX_OPERATIONS: usize = 512;
/// The largest number of **terminal** (`Resolved` / `Aborted`) operations
/// retained in the store ring before the oldest terminal entries are pruned
/// (HIGH-30: prevents terminal records from permanently exhausting
/// [`MAX_OPERATIONS`] or starving the tick rotation).
pub const MAX_RETAINED_TERMINAL_OPERATIONS: usize = 64;
/// The largest number of **live** operations one issuer may carry at once (E7 cut 9
/// independent verify fold, B8; decision E5(a)).
///
/// `@op/declare` asked for no capability, no bond, no scope and no rate limit, and
/// nothing anywhere removes an `op:<id>` document — so the only bound was the global
/// [`MAX_OPERATIONS`], and one unprivileged player exhausted the world's allocator
/// permanently and starved the tick's rotation besides (512 documents against
/// `MAX_VISITED_PER_FIRE` 64 is eight fires per round). Counted over
/// `terms.attacker` for states that are not terminal, so resolving or abandoning one
/// frees the slot; staff are not counted.
pub const MAX_OPERATIONS_PER_ISSUER: usize = 32;
/// Maximum non-staff `@op/declare` calls per issuer inside [`DECLARATION_WINDOW_SECS`]
/// (HIGH-30: caps declare/activate/resolve churn).
pub const MAX_DECLARATIONS_PER_ISSUER_WINDOW: usize = 64;
/// Sliding window, in real seconds, for [`MAX_DECLARATIONS_PER_ISSUER_WINDOW`].
pub const DECLARATION_WINDOW_SECS: i64 = 3_600;
/// Maximum defender-notice deliveries one non-staff object issuer may trigger
/// inside [`NOTICE_WINDOW_SECS`] (HIGH-30: stops anonymous GOD-sender mail/trip spam).
pub const MAX_NOTICES_PER_ISSUER_WINDOW: usize = 32;
/// Sliding window, in real seconds, for [`MAX_NOTICES_PER_ISSUER_WINDOW`].
pub const NOTICE_WINDOW_SECS: i64 = 3_600;
/// Minimum real seconds between defender notices from the same non-staff object
/// issuer to the same recipient (HIGH-30).
pub const NOTICE_RECIPIENT_COOLDOWN_SECS: i64 = 300;
/// Upper bound on distinct issuers tracked in persisted rate-limit logs.
const MAX_TRACKED_ISSUERS: usize = 512;
/// Upper bound on `(issuer, recipient)` cooldown rows persisted in `campaign_meta`.
const MAX_TRACKED_NOTICE_PAIRS: usize = 1_024;

/// Stable string key for a [`mush_org::PrincipalId`] in persisted rate-limit
/// logs and structured audit tracing.
pub(crate) fn principal_tag(p: &mush_org::PrincipalId) -> SmolStr {
    let (kind, id, name) = mush_economy::principal_key(p);
    if name.is_empty() {
        SmolStr::from(format!("{kind}:{id}"))
    } else {
        SmolStr::from(format!("{kind}:{id}:{name}"))
    }
}
/// The largest number of formation nodes one world may carry.
pub const MAX_FORMATION_NODES: usize = 1_024;
/// The largest number of refused documents kept for `@op/held`-style inspection
/// (cut 7's `MAX_HELD_DOCUMENTS` shape).
pub const MAX_HELD_DOCUMENTS: usize = 64;

/// One document the boot could not decode, kept with its error.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct HeldDoc {
    /// The key it was stored at.
    pub key: SmolStr,
    /// Why it was refused.
    pub error: String,
}

/// What one tick fire did (the pin every budget test reads).
#[derive(Copy, Clone, Debug, Default, PartialEq, Eq)]
pub struct TickStats {
    /// How many operations were touched at all.
    pub visited: usize,
    /// How many were worked.
    pub worked: usize,
    /// How many consumers were advanced (at most one per operation per fire).
    pub consumers: usize,
    /// How many were paused this fire.
    pub paused: usize,
}

/// The world-attached campaign state.
#[derive(Clone, Default)]
pub struct CampaignStore {
    ops: BTreeMap<u64, OperationDoc>,
    formations: BTreeMap<u64, FormationNode>,
    /// Kinds, hydrated from the composition-frozen authority at boot. Empty when
    /// no authority is wired, which makes `@force/create` refuse — fail-closed.
    kinds: BTreeMap<SmolStr, FormationKind>,
    authority: Option<Arc<dyn FormationAuthority>>,
    /// E7c10 B2/B3/B7: the seat lane's own documents, keyed exactly as they
    /// persist. All four are EXEMPT workflow records — no legality check reads
    /// one (a probe pins it), and cut 10 persists no lease-like record at all.
    seat_offers: BTreeMap<(u64, u64), SeatOffer>,
    seat_grants: BTreeMap<(u64, u64), SeatGrant>,
    crews: BTreeMap<u32, CrewComplement>,
    musters: BTreeMap<(u64, u64), MusterReport>,
    /// The next seat-offer id per operation, floored past every id on disk so a
    /// held document's id can never be re-issued underneath it.
    next_seat_offer: BTreeMap<u64, u64>,
    /// The muster sweep's own monotonic cycle (the tick arm's cursor).
    pub(crate) muster_cycle: u64,
    /// **E7r1 R3** — the recovery lane's three documents, keyed exactly as they
    /// persist. All three are EXEMPT workflow records (`recovery.queue`): no
    /// legality check reads one, they take no part in authority or prepared
    /// mechanics, and the lease itself is an ordinary E4b2 contract the economy owns.
    recovery_queue: crate::recovery::RecoveryQueue,
    recovery_apps: BTreeMap<u32, crate::recovery::RecoveryApplication>,
    recovery_grants: BTreeMap<u32, crate::recovery::RecoveryGrant>,
    /// Wreck object IDs that have already waived a recovery cooldown (bounded by
    /// [`crate::recovery::MAX_COMPENSATED_WRECKS`]), persisted in `campaign_meta`
    /// and hydrated from both `campaign_meta` and loaded grants.
    compensated_wrecks: BTreeSet<u32>,
    /// Operational units recently removed from a formation via `@force/assign -`,
    /// mapping `ObjId.0 -> released_at_ic` (P2-MOD-60). Persisted in `campaign_meta`
    /// so releasing an operational hull cannot evade recovery eligibility for
    /// [`crate::recovery::RECOVERY_COOLDOWN_SECS`].
    formation_releases: BTreeMap<u32, i64>,
    /// The recovery arm's own rotation cursor — the raw applicant id it resumes
    /// **past**, so a queue longer than one fire's budget is worked round-robin and
    /// nobody at the back is starved by the front.
    pub(crate) recovery_cursor: u32,
    /// In-RAM rotation cursor for `recoverycmd::disburse_accepted`, so a
    /// blocked or failing applicant stipend cannot starve later accepted grants
    /// (P2-MOD-57).
    pub(crate) disburse_cursor: u32,
    /// In-RAM rotation cursor for `recoverycmd::expire_unaccepted`, so a
    /// transiently stuck `end_lease` cannot starve expiry of later unaccepted offers.
    pub(crate) expire_cursor: u32,
    /// In-RAM rotation cursor for `seatstate::observe_activations` (P2-MOD-58).
    pub(crate) seat_observe_cursor: (u64, u64),
    /// In-RAM rotation cursor for `seatstate::expire_grants` (P2-MOD-58).
    pub(crate) seat_expire_cursor: (u64, u64),
    held: Vec<HeldDoc>,
    /// How many refused documents did not fit in `held` (E7 cut 9 fold, B14). Past
    /// [`MAX_HELD_DOCUMENTS`] the 65th was dropped from the list with no counter and
    /// no log, so staff were told about 64 of them and silently not about the rest —
    /// the exact failure mode that made a bond-bearing document invisible.
    held_overflow: usize,
    next_operation: u64,
    next_formation: u64,
    /// The rotation cursor: the tick resumes **past the last visited id**, skipped
    /// ones included (housing's `tick.rs`, D-LBK-2).
    pub(crate) cursor: u64,
    /// The last fire's budget accounting.
    pub(crate) last_fire: TickStats,
    /// Subjects already paged, so a repeated failure pages once rather than once a
    /// fire (08c §4.6's dedupe-by-subject rule).
    pub(crate) paged: BTreeSet<SmolStr>,
    /// Per-issuer declaration timestamps inside [`DECLARATION_WINDOW_SECS`] (HIGH-30),
    /// persisted in `campaign_meta` so restarts do not reset creation churn limits.
    declaration_log: BTreeMap<SmolStr, Vec<i64>>,
    /// Per-issuer defender-notice timestamps inside [`NOTICE_WINDOW_SECS`] (HIGH-30),
    /// persisted in `campaign_meta` so restarts do not reset anti-spam caps.
    notice_log: BTreeMap<SmolStr, Vec<i64>>,
    /// Last real second a non-staff issuer pushed a defender notice to a given
    /// recipient object (HIGH-30), persisted in `campaign_meta`.
    notice_pair_log: BTreeMap<(SmolStr, u32), i64>,
}

impl std::fmt::Debug for CampaignStore {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("CampaignStore")
            .field("operations", &self.ops.len())
            .field("formations", &self.formations.len())
            .field("kinds", &self.kinds.len())
            .field("seat_offers", &self.seat_offers.len())
            .field("seat_grants", &self.seat_grants.len())
            .field("crews", &self.crews.len())
            .field("held", &self.held.len())
            .field("cursor", &self.cursor)
            .finish()
    }
}

/// The `campaign_meta` document.
#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(default, deny_unknown_fields)]
struct Meta {
    next_operation: u64,
    next_formation: u64,
    cursor: u64,
    /// E7c10 B7: the muster sweep's monotonic cycle, so a reboot re-running the
    /// sweep is a no-op past the applied point rather than a re-write.
    #[serde(default)]
    muster_cycle: u64,
    /// **E7r1 R3** — the recovery arm's rotation cursor.
    #[serde(default)]
    recovery_cursor: u32,
    /// Wreck object IDs already compensated by a recovery grant.
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    compensated_wrecks: Vec<u32>,
    /// Recently released formation members (`(unit_id, released_at_ic)`) for
    /// recovery eligibility anti-evasion (P2-MOD-60).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    formation_releases: Vec<(u32, i64)>,
    /// Per-issuer declaration timestamps (HIGH-30).
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    declaration_log: BTreeMap<SmolStr, Vec<i64>>,
    /// Per-issuer defender-notice timestamps (HIGH-30).
    #[serde(default, skip_serializing_if = "BTreeMap::is_empty")]
    notice_log: BTreeMap<SmolStr, Vec<i64>>,
    /// Per-(issuer, recipient) last notice timestamps (HIGH-30).
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    notice_pair_log: Vec<(SmolStr, u32, i64)>,
}

impl CampaignStore {
    /// One operation.
    #[must_use]
    pub fn operation(&self, id: OperationId) -> Option<&OperationDoc> {
        self.ops.get(&id.0)
    }

    /// Every operation, in id order.
    pub fn operations(&self) -> impl Iterator<Item = &OperationDoc> {
        self.ops.values()
    }

    /// Every operation id, in order — the tick's rotation reads this.
    #[must_use]
    pub fn operation_ids(&self) -> Vec<OperationId> {
        self.ops.keys().copied().map(OperationId).collect()
    }

    /// One formation node.
    #[must_use]
    pub fn formation(&self, id: FormationId) -> Option<&FormationNode> {
        self.formations.get(&id.0)
    }

    /// Every formation node, in id order.
    pub fn formations(&self) -> impl Iterator<Item = &FormationNode> {
        self.formations.values()
    }

    /// One formation kind, as the composition-frozen authority authored it.
    #[must_use]
    pub fn kind(&self, id: &str) -> Option<&FormationKind> {
        self.kinds.get(id)
    }

    /// Every known kind, in id order.
    pub fn kinds(&self) -> impl Iterator<Item = &FormationKind> {
        self.kinds.values()
    }

    /// The documents the boot refused, with their errors.
    #[must_use]
    pub fn held(&self) -> &[HeldDoc] {
        &self.held
    }

    /// Whether the boot refused (and is holding) this operation's document. A held
    /// operation is **not** in `ops`, so every `@op` verb answers the
    /// existence-hiding refusal — and its bond, if it had one, is a live reservation
    /// no campaign command can otherwise reach (E7 cut 9 fold, C3).
    #[must_use]
    pub fn is_held(&self, id: OperationId) -> bool {
        let key = operation_key(id);
        self.held.iter().any(|doc| doc.key == key)
    }

    /// How many further documents the boot refused past [`MAX_HELD_DOCUMENTS`].
    #[must_use]
    pub fn held_overflow(&self) -> usize {
        self.held_overflow
    }

    /// How many **live** operations `issuer` is carrying — the per-issuer cap's own
    /// count (B8). A terminal operation is not one.
    #[must_use]
    pub fn live_operations_for(&self, issuer: &mush_org::PrincipalId) -> usize {
        self.ops
            .values()
            .filter(|doc| !doc.runtime.state.is_terminal() && doc.terms.attacker == *issuer)
            .count()
    }

    /// The last fire's accounting.
    #[must_use]
    pub fn last_fire(&self) -> TickStats {
        self.last_fire
    }

    /// **The one-operation rule (R1)**: which operation, if any, already holds
    /// `unit`. A `Resolved` or `Aborted` operation holds nothing.
    #[must_use]
    pub fn operation_holding(&self, unit: UnitRef) -> Option<OperationId> {
        self.ops
            .values()
            .find(|doc| {
                !matches!(
                    doc.runtime.state,
                    crate::record::OperationState::Resolved
                        | crate::record::OperationState::Aborted
                ) && doc.runtime.holds(unit)
            })
            .map(OperationDoc::id)
    }

    // ---- E7c10: the seat lane's accessors and installers ----

    /// One live seat offer.
    #[must_use]
    pub fn seat_offer(&self, operation: OperationId, id: SeatOfferId) -> Option<&SeatOffer> {
        self.seat_offers.get(&(operation.0, id.0))
    }

    /// Every seat offer, in (operation, offer) order.
    pub fn seat_offers(&self) -> impl Iterator<Item = &SeatOffer> {
        self.seat_offers.values()
    }

    /// How many offers one operation carries - the cap's own count.
    #[must_use]
    pub fn seat_offer_count(&self, operation: OperationId) -> usize {
        self.seat_offers
            .range((operation.0, 0)..=(operation.0, u64::MAX))
            .count()
    }

    /// One seat grant.
    #[must_use]
    pub fn seat_grant(&self, operation: OperationId, id: SeatOfferId) -> Option<&SeatGrant> {
        self.seat_grants.get(&(operation.0, id.0))
    }

    /// Every seat grant, in (operation, offer) order.
    /// How many grants one operation carries (B10's counted cap).
    #[must_use]
    pub fn seat_grant_count(&self, operation: OperationId) -> usize {
        self.seat_grants
            .range((operation.0, 0)..=(operation.0, u64::MAX))
            .count()
    }

    pub fn seat_grants(&self) -> impl Iterator<Item = &SeatGrant> {
        self.seat_grants.values()
    }

    /// One unit's crew complement.
    #[must_use]
    pub fn crew(&self, unit: UnitRef) -> Option<&CrewComplement> {
        self.crews.get(&unit.0.0)
    }

    /// Every crew complement, in unit order.
    pub fn crews(&self) -> impl Iterator<Item = &CrewComplement> {
        self.crews.values()
    }

    /// The newest muster report for an operation, if any.
    #[must_use]
    pub fn latest_muster(&self, operation: OperationId) -> Option<&MusterReport> {
        self.musters
            .range((operation.0, 0)..=(operation.0, u64::MAX))
            .next_back()
            .map(|(_, report)| report)
    }

    /// Mint the next seat-offer id for an operation, or `None` past
    /// [`crate::seat::MAX_SEAT_OFFERS_PER_OPERATION`].
    pub(crate) fn mint_seat_offer(&mut self, operation: OperationId) -> Option<SeatOfferId> {
        if self.seat_offer_count(operation) >= MAX_SEAT_OFFERS_PER_OPERATION {
            return None;
        }
        let slot = self.next_seat_offer.entry(operation.0).or_insert(1);
        let id = (*slot).max(1);
        *slot = id.checked_add(1)?;
        Some(SeatOfferId(id))
    }

    pub(crate) fn install_seat_offer(&mut self, offer: SeatOffer) {
        let slot = self.next_seat_offer.entry(offer.operation.0).or_insert(1);
        *slot = (*slot).max(offer.id.0.saturating_add(1));
        self.seat_offers
            .insert((offer.operation.0, offer.id.0), offer);
    }

    pub(crate) fn install_seat_grant(&mut self, grant: SeatGrant) {
        self.seat_grants
            .insert((grant.operation.0, grant.offer.0), grant);
    }

    pub(crate) fn install_crew(&mut self, crew: CrewComplement) {
        self.crews.insert(crew.unit.0.0, crew);
    }

    /// **The muster ring** (E7 cut 10 fold, B1): keep this operation's newest
    /// [`crate::MAX_RETAINED_MUSTERS`] reports and return the cycles evicted, so the
    /// caller can `Del` their documents in the same bundle. Only
    /// [`CampaignStore::latest_muster`] reads the collection, so no history is
    /// needed at all.
    pub(crate) fn prune_musters(&mut self, operation: OperationId) -> Vec<u64> {
        let doomed: Vec<u64> = self
            .musters
            .range((operation.0, 0)..=(operation.0, u64::MAX))
            .rev()
            .skip(crate::seat::MAX_RETAINED_MUSTERS)
            .map(|((_, cycle), _)| *cycle)
            .collect();
        for cycle in &doomed {
            self.musters.remove(&(operation.0, *cycle));
        }
        doomed
    }

    /// **The recovery application ring** (independent verify fold, B7): keep every
    /// live application and the newest
    /// [`crate::recovery::MAX_RETAINED_RECOVERY_RECORDS`] **closed** ones, returning
    /// the applicants evicted so the caller can `Del` their documents in the same
    /// bundle. A queued application carries a live claim and is never evicted.
    pub(crate) fn prune_recovery_apps(&mut self) -> Vec<mush_core::ObjId> {
        let doomed: Vec<u32> = self
            .recovery_apps
            .iter()
            .filter(|(_, app)| app.state() == crate::recovery::ApplicationState::Closed)
            .map(|(id, _)| *id)
            .rev()
            .skip(crate::recovery::MAX_RETAINED_RECOVERY_RECORDS)
            .collect();
        for id in &doomed {
            self.recovery_apps.remove(id);
        }
        doomed.into_iter().map(mush_core::ObjId).collect()
    }

    /// **The recovery grant ring** (B7), over **ended** grants whose cooldown is
    /// no longer active at `now`: live loaners AND ended grants with an active
    /// cooldown are never evicted. Only expired or waived ended grants past
    /// [`crate::recovery::MAX_RETAINED_RECOVERY_RECORDS`] are evicted, oldest
    /// `ended_at` first.
    pub(crate) fn prune_recovery_grants(
        &mut self,
        now: i64,
        cooldown_secs: i64,
        mut is_voided: impl FnMut(mush_core::ObjId) -> bool,
    ) -> Vec<mush_core::ObjId> {
        let mut evictable: Vec<(i64, u32)> = self
            .recovery_grants
            .iter()
            .filter_map(|(id, grant)| {
                let ended = grant.ended_at()?;
                if grant.cooldown_active(now, cooldown_secs, is_voided(mush_core::ObjId(*id))) {
                    return None;
                }
                Some((ended, *id))
            })
            .collect();
        evictable.sort_by(|a, b| b.cmp(a));
        let doomed: Vec<u32> = evictable
            .into_iter()
            .skip(crate::recovery::MAX_RETAINED_RECOVERY_RECORDS)
            .map(|(_, id)| id)
            .collect();
        for id in &doomed {
            self.recovery_grants.remove(id);
        }
        doomed.into_iter().map(mush_core::ObjId).collect()
    }

    /// Whether `wreck` has already been compensated by a prior recovery grant.
    #[must_use]
    pub fn is_wreck_compensated(&self, wreck: mush_core::ObjId) -> bool {
        self.compensated_wrecks.contains(&wreck.0)
    }

    /// Record a wreck as compensated, capping retention at
    /// [`crate::recovery::MAX_COMPENSATED_WRECKS`].
    pub(crate) fn record_compensated_wreck(&mut self, wreck: mush_core::ObjId) {
        if wreck.0 == 0 {
            return;
        }
        self.compensated_wrecks.insert(wreck.0);
        while self.compensated_wrecks.len() > crate::recovery::MAX_COMPENSATED_WRECKS {
            let _ = self.compensated_wrecks.pop_first();
        }
    }

    /// Record that `unit` was removed from a formation at `now_ic`, pruning
    /// expired entries and bounding retention at [`MAX_FORMATION_NODES`]
    /// (P2-MOD-60).
    pub(crate) fn record_formation_release(&mut self, unit: mush_core::ObjId, now_ic: i64) {
        if unit.0 == 0 {
            return;
        }
        let cutoff = now_ic.saturating_sub(crate::recovery::RECOVERY_COOLDOWN_SECS);
        self.formation_releases.retain(|_, &mut at| at > cutoff);
        self.formation_releases.insert(unit.0, now_ic);
        while self.formation_releases.len() > MAX_FORMATION_NODES {
            let oldest = self
                .formation_releases
                .iter()
                .min_by_key(|(id, at)| (**at, **id))
                .map(|(id, _)| *id);
            let Some(oldest) = oldest else {
                break;
            };
            self.formation_releases.remove(&oldest);
        }
    }

    /// Clear any pending formation-release marker for `unit` when it is
    /// re-assigned to a formation; returns `true` if a marker was present.
    pub(crate) fn clear_formation_release(&mut self, unit: mush_core::ObjId) -> bool {
        self.formation_releases.remove(&unit.0).is_some()
    }

    /// Whether `unit` was removed from a formation within
    /// [`crate::recovery::RECOVERY_COOLDOWN_SECS`] of `now_ic` (P2-MOD-60).
    #[must_use]
    pub(crate) fn recently_released_from_formation(
        &self,
        unit: mush_core::ObjId,
        now_ic: i64,
    ) -> bool {
        self.formation_releases
            .get(&unit.0)
            .is_some_and(|&released_at| {
                now_ic < released_at.saturating_add(crate::recovery::RECOVERY_COOLDOWN_SECS)
            })
    }

    pub(crate) fn install_muster(&mut self, report: MusterReport) {
        self.muster_cycle = self.muster_cycle.max(report.cycle);
        self.musters
            .insert((report.operation.0, report.cycle), report);
    }

    fn meta_doc(&self) -> serde_json::Value {
        serde_json::to_value(Meta {
            next_operation: self.next_operation,
            next_formation: self.next_formation,
            cursor: self.cursor,
            muster_cycle: self.muster_cycle,
            recovery_cursor: self.recovery_cursor,
            compensated_wrecks: self.compensated_wrecks.iter().copied().collect(),
            formation_releases: self
                .formation_releases
                .iter()
                .map(|(&unit, &at)| (unit, at))
                .collect(),
            declaration_log: self.declaration_log.clone(),
            notice_log: self.notice_log.clone(),
            notice_pair_log: self
                .notice_pair_log
                .iter()
                .map(|((issuer, recipient), at)| (issuer.clone(), *recipient, *at))
                .collect(),
        })
        .unwrap_or(serde_json::Value::Null)
    }

    /// Whether `operation` still carries any non-terminal seat grant.
    fn has_live_seat_grant(&self, operation: OperationId) -> bool {
        self.seat_grants
            .range((operation.0, 0)..=(operation.0, u64::MAX))
            .any(|(_, grant)| !grant.state.is_terminal())
    }

    /// The operations that may be forgotten, oldest first.
    fn evictable_operations(&self) -> impl Iterator<Item = u64> {
        self.ops
            .iter()
            .filter(|(id, doc)| {
                doc.runtime.state.is_terminal() && !self.has_live_seat_grant(OperationId(**id))
            })
            .map(|(id, _)| *id)
    }

    /// Whether [`Self::mint_operation_with_pruning`] has room for one more.
    pub(crate) fn has_room_for_an_operation(&self) -> bool {
        self.ops.len() < MAX_OPERATIONS || self.evictable_operations().next().is_some()
    }

    /// Prune the oldest evictable terminal operations (`Resolved` or `Aborted`
    /// with no remaining live seat grants) past `max_retained`, returning the
    /// persisted keys to delete (including associated seat offers, seat grants,
    /// and muster reports). Never lowers `next_operation`, so evicted ids are
    /// never reused (HIGH-30).
    pub(crate) fn prune_terminal_operations(&mut self, max_retained: usize) -> Vec<SmolStr> {
        let evictable: Vec<u64> = self.evictable_operations().collect();
        let excess = evictable.len().saturating_sub(max_retained);
        if excess == 0 {
            return Vec::new();
        }
        let mut deleted = Vec::new();
        for id in evictable.into_iter().take(excess) {
            let op = OperationId(id);
            self.ops.remove(&id);
            self.next_seat_offer.remove(&id);
            deleted.push(operation_key(op));

            let offer_ids: Vec<u64> = self
                .seat_offers
                .range((id, 0)..=(id, u64::MAX))
                .map(|((_, oid), _)| *oid)
                .collect();
            for oid in offer_ids {
                self.seat_offers.remove(&(id, oid));
                deleted.push(seat_offer_key(op, SeatOfferId(oid)));
            }

            let grant_ids: Vec<u64> = self
                .seat_grants
                .range((id, 0)..=(id, u64::MAX))
                .map(|((_, oid), _)| *oid)
                .collect();
            for oid in grant_ids {
                self.seat_grants.remove(&(id, oid));
                deleted.push(seat_grant_key(op, SeatOfferId(oid)));
            }

            let muster_cycles: Vec<u64> = self
                .musters
                .range((id, 0)..=(id, u64::MAX))
                .map(|((_, cycle), _)| *cycle)
                .collect();
            for cycle in muster_cycles {
                self.musters.remove(&(id, cycle));
                deleted.push(muster_key(op, cycle));
            }
        }
        deleted
    }

    /// Mint the next operation id, pruning the oldest evictable terminal
    /// operations first if the map has reached [`MAX_OPERATIONS`], so terminal
    /// operations can never permanently brick the global allocator (HIGH-30).
    pub(crate) fn mint_operation_with_pruning(&mut self) -> (Option<OperationId>, Vec<SmolStr>) {
        let evicted = if self.ops.len() >= MAX_OPERATIONS {
            let kept = self.evictable_operations().count().saturating_sub(1);
            self.prune_terminal_operations(kept)
        } else {
            Vec::new()
        };
        (self.mint_operation(), evicted)
    }

    /// Check whether a non-staff issuer is still within
    /// [`MAX_DECLARATIONS_PER_ISSUER_WINDOW`] inside [`DECLARATION_WINDOW_SECS`].
    pub(crate) fn check_declaration_rate(&self, issuer: &str, now: i64) -> Result<(), usize> {
        let cutoff = now.saturating_sub(DECLARATION_WINDOW_SECS);
        let times = self.declaration_log.get(issuer);
        let recent = times.map_or(0, |times| times.iter().filter(|t| **t > cutoff).count());
        if recent >= MAX_DECLARATIONS_PER_ISSUER_WINDOW {
            Err(recent)
        } else {
            Ok(())
        }
    }

    /// Record one non-staff declaration timestamp for `issuer` (HIGH-30).
    pub(crate) fn record_declaration(&mut self, issuer: SmolStr, now: i64) {
        let cutoff = now.saturating_sub(DECLARATION_WINDOW_SECS);
        self.declaration_log.retain(|_, times| {
            times.retain(|t| *t > cutoff);
            !times.is_empty()
        });
        let entry = self.declaration_log.entry(issuer).or_default();
        entry.push(now);
        if entry.len() > MAX_DECLARATIONS_PER_ISSUER_WINDOW {
            let excess = entry.len() - MAX_DECLARATIONS_PER_ISSUER_WINDOW;
            entry.drain(..excess);
        }
        while self.declaration_log.len() > MAX_TRACKED_ISSUERS {
            let oldest = self
                .declaration_log
                .iter()
                .min_by_key(|(_, times)| times.last().copied().unwrap_or(i64::MIN))
                .map(|(k, _)| k.clone());
            let Some(oldest) = oldest else {
                break;
            };
            self.declaration_log.remove(&oldest);
        }
    }

    /// Check and record whether a non-staff object issuer may push a defender
    /// notice to `recipient` at real second `now` (HIGH-30).
    pub(crate) fn admit_notice_recipient(
        &mut self,
        issuer: &str,
        recipient: mush_core::ObjId,
        now: i64,
    ) -> bool {
        let window_cutoff = now.saturating_sub(NOTICE_WINDOW_SECS);
        self.notice_log.retain(|_, times| {
            times.retain(|t| *t > window_cutoff);
            !times.is_empty()
        });
        let pair_cutoff = now.saturating_sub(NOTICE_RECIPIENT_COOLDOWN_SECS);
        self.notice_pair_log.retain(|_, at| *at > pair_cutoff);

        let recent = self.notice_log.get(issuer).map_or(0, Vec::len);
        if recent >= MAX_NOTICES_PER_ISSUER_WINDOW {
            return false;
        }
        let pair_key = (SmolStr::new(issuer), recipient.0);
        if self.notice_pair_log.contains_key(&pair_key) {
            return false;
        }
        let entry = self.notice_log.entry(SmolStr::new(issuer)).or_default();
        entry.push(now);
        while self.notice_log.len() > MAX_TRACKED_ISSUERS {
            let oldest = self
                .notice_log
                .iter()
                .min_by_key(|(_, times)| times.last().copied().unwrap_or(i64::MIN))
                .map(|(k, _)| k.clone());
            let Some(oldest) = oldest else {
                break;
            };
            self.notice_log.remove(&oldest);
        }
        self.notice_pair_log.insert(pair_key, now);
        while self.notice_pair_log.len() > MAX_TRACKED_NOTICE_PAIRS {
            let oldest = self
                .notice_pair_log
                .iter()
                .min_by_key(|(_, at)| **at)
                .map(|(k, _)| k.clone());
            let Some(oldest) = oldest else {
                break;
            };
            self.notice_pair_log.remove(&oldest);
        }
        true
    }

    /// Mint the next operation id, or `None` past [`MAX_OPERATIONS`].
    pub(crate) fn mint_operation(&mut self) -> Option<OperationId> {
        if self.ops.len() >= MAX_OPERATIONS {
            return None;
        }
        let id = self.next_operation.max(1);
        self.next_operation = id.checked_add(1)?;
        Some(OperationId(id))
    }

    /// Mint the next formation id, or `None` past [`MAX_FORMATION_NODES`].
    pub(crate) fn mint_formation(&mut self) -> Option<FormationId> {
        if self.formations.len() >= MAX_FORMATION_NODES {
            return None;
        }
        let id = self.next_formation.max(1);
        self.next_formation = id.checked_add(1)?;
        Some(FormationId(id))
    }

    pub(crate) fn install_operation(&mut self, doc: OperationDoc) {
        self.next_operation = self.next_operation.max(doc.id().0.saturating_add(1));
        self.ops.insert(doc.id().0, doc);
    }

    pub(crate) fn install_formation(&mut self, node: FormationNode) {
        self.next_formation = self.next_formation.max(node.id.0.saturating_add(1));
        self.formations.insert(node.id.0, node);
    }

    pub(crate) fn hold(&mut self, key: SmolStr, error: String) {
        if self.held.len() >= MAX_HELD_DOCUMENTS {
            // Counted, not silently dropped: the boot pages the overflow once.
            self.held_overflow = self.held_overflow.saturating_add(1);
            return;
        }
        self.held.push(HeldDoc { key, error });
    }

    pub(crate) fn set_authority(&mut self, authority: Option<Arc<dyn FormationAuthority>>) {
        self.authority = authority;
    }

    /// Re-read the composition-frozen authority. Called once at boot; the kinds are
    /// rules data and never change at runtime.
    pub(crate) fn hydrate_kinds(&mut self, world: &World) {
        let Some(authority) = self.authority.clone() else {
            return;
        };
        self.kinds = authority
            .kinds(world)
            .into_iter()
            .map(|k| (k.id.clone(), k))
            .collect();
    }
}

impl CampaignStore {
    /// **E7r1 R3** — the recovery queue, in claim order.
    #[must_use]
    pub fn recovery_queue(&self) -> &crate::recovery::RecoveryQueue {
        &self.recovery_queue
    }

    /// One applicant's application.
    #[must_use]
    pub fn recovery_application(
        &self,
        applicant: mush_core::ObjId,
    ) -> Option<&crate::recovery::RecoveryApplication> {
        self.recovery_apps.get(&applicant.0)
    }

    /// One applicant's grant, live or ended.
    #[must_use]
    pub fn recovery_grant(
        &self,
        applicant: mush_core::ObjId,
    ) -> Option<&crate::recovery::RecoveryGrant> {
        self.recovery_grants.get(&applicant.0)
    }

    /// Every grant, in applicant order.
    pub fn recovery_grants(&self) -> impl Iterator<Item = &crate::recovery::RecoveryGrant> {
        self.recovery_grants.values()
    }

    /// How many live loaners are out — the one aggregate `@recovery/status` may show
    /// everybody, because it names nobody.
    #[must_use]
    pub fn recovery_live_grants(&self) -> usize {
        self.recovery_grants
            .values()
            .filter(|grant| grant.is_live())
            .count()
    }
}

/// Install the recovery queue and queue its document. **The single write path.**
pub(crate) fn put_recovery_queue(ctx: &mut Ctx<'_>, queue: crate::recovery::RecoveryQueue) {
    let value = serde_json::to_value(&queue).unwrap_or(serde_json::Value::Null);
    if let Some(store) = ctx.w.module_state_mut::<CampaignStore>() {
        store.recovery_queue = queue;
    }
    push(
        ctx.out,
        ModuleWrite::JsonSet {
            key: SmolStr::new_static(crate::recovery::RECOVERY_QUEUE_KEY),
            value,
        },
    );
}

/// Install one application and queue its document, **evicting the oldest CLOSED
/// applications past [`crate::recovery::MAX_RETAINED_RECOVERY_RECORDS`] in the same
/// bundle** (independent verify fold, B7 — cut 10's muster ring, one file over).
pub(crate) fn put_recovery_application(
    ctx: &mut Ctx<'_>,
    app: crate::recovery::RecoveryApplication,
) {
    let key = crate::recovery::recovery_application_key(app.applicant());
    let value = serde_json::to_value(&app).unwrap_or(serde_json::Value::Null);
    let evicted = match ctx.w.module_state_mut::<CampaignStore>() {
        Some(store) => {
            store.recovery_apps.insert(app.applicant().0, app);
            store.prune_recovery_apps()
        }
        None => Vec::new(),
    };
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    for applicant in evicted {
        push(
            ctx.out,
            ModuleWrite::Del {
                key: crate::recovery::recovery_application_key(applicant),
            },
        );
    }
}

/// Install one grant and queue its document, **evicting the oldest expired ENDED
/// grants past [`crate::recovery::MAX_RETAINED_RECOVERY_RECORDS`] in the same
/// bundle** (B7). Active cooldowns and live grants are never evicted.
pub(crate) fn put_recovery_grant(ctx: &mut Ctx<'_>, grant: crate::recovery::RecoveryGrant) {
    let key = crate::recovery::recovery_grant_key(grant.applicant());
    let value = serde_json::to_value(&grant).unwrap_or(serde_json::Value::Null);
    let now = ctx.w.world_ic_now().at;
    let cooldown_secs = crate::recovery::policy(ctx).cooldown_secs;
    let voided: BTreeSet<u32> = ctx
        .w
        .module_state::<CampaignStore>()
        .map(|store| {
            store
                .recovery_grants
                .keys()
                .copied()
                .chain(std::iter::once(grant.applicant().0))
                .filter(|id| mush_sim::relay::cover_voided(ctx.w, mush_core::ObjId(*id)))
                .collect()
        })
        .unwrap_or_default();
    let evicted = match ctx.w.module_state_mut::<CampaignStore>() {
        Some(store) => {
            if let Some(wreck) = grant.compensated_wreck() {
                store.record_compensated_wreck(wreck);
            }
            store.recovery_grants.insert(grant.applicant().0, grant);
            store.prune_recovery_grants(now, cooldown_secs, |id| voided.contains(&id.0))
        }
        None => Vec::new(),
    };
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    for applicant in evicted {
        push(
            ctx.out,
            ModuleWrite::Del {
                key: crate::recovery::recovery_grant_key(applicant),
            },
        );
    }
}

/// **Forget one grant entirely** (independent verify fold, D7): an offer that expired
/// unaccepted is not a loan that ended, so it must not leave an `ended_at` behind for
/// [`crate::recovery::cooldown_until`] to charge the applicant a cooldown for a hull
/// they never had. The document is `Del`eted in the same bundle the lease is unwound
/// in, which is the muster ring's own eviction shape.
pub(crate) fn del_recovery_grant(ctx: &mut Ctx<'_>, applicant: mush_core::ObjId) {
    if let Some(store) = ctx.w.module_state_mut::<CampaignStore>() {
        store.recovery_grants.remove(&applicant.0);
    }
    push(
        ctx.out,
        ModuleWrite::Del {
            key: crate::recovery::recovery_grant_key(applicant),
        },
    );
}

fn push(out: &mut Outbox, op: ModuleWrite) {
    out.defer(mush_core::Deferred::Persist(ModuleOp {
        ns: SmolStr::new_static(NS),
        op,
    }));
}

/// Install an operation into RAM and queue its document. **The single write path**:
/// there is no route that writes one without the other.
/// **The write path is the gate** (E7 cut 9 independent verify fold, C3).
///
/// §3.9's rule is "a stored set over any cap refuses on load, never truncates", and
/// the refused document is *held* — but `@op/withdraw` and the `ForceRetirement`
/// consumer wrote without ever re-running the constructor, so ordinary play could
/// store a document the next boot refused. The operation then left the store,
/// `store.operation(id)` answered `None`, every `@op` verb answered the
/// existence-hiding `No such operation.`, and the live E4 `Hold` stood against the
/// attacker's account with no campaign path left to it at all.
///
/// So the write re-runs both constructors. A document that would not load is **not
/// written** — the caller's own validation should have caught it, and reaching here
/// is a level-2 page with the document left exactly as it was.
pub(crate) fn put_operation(ctx: &mut Ctx<'_>, doc: OperationDoc) -> bool {
    if let Err(error) = doc.terms.check() {
        page_refused_write(ctx, doc.id(), &error.to_string());
        return false;
    }
    if let Err(error) = doc.runtime.check() {
        page_refused_write(ctx, doc.id(), &error.to_string());
        return false;
    }
    let key = operation_key(doc.id());
    let terminal = doc.runtime.state.is_terminal();
    let value = serde_json::to_value(&doc).unwrap_or(serde_json::Value::Null);
    let store = ctx.w.module_state::<CampaignStore>();
    let old = store.and_then(|s| s.operation(doc.id()).cloned());
    let seats = crate::panel::seats_read(ctx.w, doc.id());
    let evicted = match ctx.w.module_state_mut::<CampaignStore>() {
        Some(store) => {
            store.install_operation(doc.clone());
            if terminal {
                store.prune_terminal_operations(MAX_RETAINED_TERMINAL_OPERATIONS)
            } else {
                Vec::new()
            }
        }
        None => Vec::new(),
    };
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    for doomed in evicted {
        push(ctx.out, ModuleWrite::Del { key: doomed });
    }
    crate::panel::mark_changed(ctx.w, old.as_ref(), &doc);
    crate::panel::mark_seats(ctx.w, doc.id(), &seats);
    true
}

/// Queue `ModuleWrite::Del` for a batch of evicted document keys.
pub(crate) fn del_keys(ctx: &mut Ctx<'_>, keys: Vec<SmolStr>) {
    for key in keys {
        push(ctx.out, ModuleWrite::Del { key });
    }
}

fn page_refused_write(ctx: &mut Ctx<'_>, id: crate::ids::OperationId, error: &str) {
    crate::settle::page(
        ctx,
        SmolStr::new(format!("op:{}:write", id.0)),
        &format!("a write to operation {id} was refused before it was stored ({error})"),
        &format!(
            "operation {id} was about to be written in a shape the next boot would refuse and \
             hold; the write was dropped and the stored document is unchanged. Inspect it with \
             `@op/show/full {id}` and, if it cannot go on, abandon it with `@op/resolve \
             {id}=abort`, which releases its bond"
        ),
    );
}

/// Install a formation node into RAM and queue its document.
pub(crate) fn put_formation(ctx: &mut Ctx<'_>, node: FormationNode) {
    let key = formation_key(node.id);
    let value = serde_json::to_value(&node).unwrap_or(serde_json::Value::Null);
    if let Some(store) = ctx.w.module_state_mut::<CampaignStore>() {
        store.install_formation(node);
    }
    push(ctx.out, ModuleWrite::JsonSet { key, value });
}

/// Install a seat offer into RAM and queue its document - **the single write
/// path**, re-running the constructor so ordinary play can never store a
/// document the next boot would refuse and hold (cut 9 fold C3's discipline).
pub(crate) fn put_seat_offer(ctx: &mut Ctx<'_>, offer: SeatOffer) -> bool {
    if offer.check().is_err() {
        return false;
    }
    let operation = offer.operation;
    let seats = crate::panel::seats_read(ctx.w, operation);
    let key = seat_offer_key(operation, offer.id);
    let value = serde_json::to_value(&offer).unwrap_or(serde_json::Value::Null);
    if let Some(store) = ctx.w.module_state_mut::<CampaignStore>() {
        store.install_seat_offer(offer);
    }
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    crate::panel::mark_seats(ctx.w, operation, &seats);
    true
}

/// Install a seat grant into RAM and queue its document (the same discipline).
///
/// **B10: `MAX_SEAT_GRANTS_PER_OPERATION` has a refusal now.** It was declared,
/// re-exported and enforced nowhere — the bound was achieved structurally (a
/// grant is keyed `(operation, offer)` and offers are capped at mint), which is
/// exactly the "documentation only" shape cut 9's fold struck. A NEW grant past
/// the cap is refused here, at the one write path.
pub(crate) fn put_seat_grant(ctx: &mut Ctx<'_>, grant: SeatGrant) -> bool {
    let seats = crate::panel::seats_read(ctx.w, grant.operation);
    put_seat_grant_since(ctx, grant, &seats)
}

/// [`put_seat_grant`] at the end of a longer act: `seats` is what was read before its first write.
/// **Whoever stands a seat down reads them first**, because without the focus the row of a driven
/// seat is gone already when the grant is written.
pub(crate) fn put_seat_grant_since(
    ctx: &mut Ctx<'_>,
    grant: SeatGrant,
    seats: &crate::panel::SeatRows,
) -> bool {
    if grant.check().is_err() {
        return false;
    }
    if let Some(store) = ctx.w.module_state::<CampaignStore>()
        && store.seat_grant(grant.operation, grant.offer).is_none()
        && store.seat_grant_count(grant.operation) >= crate::seat::MAX_SEAT_GRANTS_PER_OPERATION
    {
        return false;
    }
    let operation = grant.operation;
    let key = seat_grant_key(operation, grant.offer);
    let value = serde_json::to_value(&grant).unwrap_or(serde_json::Value::Null);
    if let Some(store) = ctx.w.module_state_mut::<CampaignStore>() {
        store.install_seat_grant(grant);
    }
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    crate::panel::mark_seats(ctx.w, operation, seats);
    true
}

/// Install a crew complement into RAM and queue its document.
pub(crate) fn put_crew(ctx: &mut Ctx<'_>, crew: CrewComplement) -> bool {
    if crew.check().is_err() {
        return false;
    }
    let key = crew_key(crew.unit);
    let value = serde_json::to_value(&crew).unwrap_or(serde_json::Value::Null);
    if let Some(store) = ctx.w.module_state_mut::<CampaignStore>() {
        store.install_crew(crew);
    }
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    true
}

/// Install a muster report into RAM and queue its document, **evicting this
/// operation's oldest reports past [`crate::MAX_RETAINED_MUSTERS`] in the same bundle**
/// (E7 cut 10 fold, B1). A superseded report is `Del`eted by policy — it is not
/// a stored set truncated on load, which §4 rule 1 forbids.
pub(crate) fn put_muster(ctx: &mut Ctx<'_>, report: MusterReport) -> bool {
    if report.check().is_err() {
        return false;
    }
    let operation = report.operation;
    let seats = crate::panel::seats_read(ctx.w, operation);
    let key = muster_key(report.operation, report.cycle);
    let value = serde_json::to_value(&report).unwrap_or(serde_json::Value::Null);
    let evicted = match ctx.w.module_state_mut::<CampaignStore>() {
        Some(store) => {
            store.install_muster(report);
            store.prune_musters(operation)
        }
        None => Vec::new(),
    };
    push(ctx.out, ModuleWrite::JsonSet { key, value });
    for cycle in evicted {
        push(
            ctx.out,
            ModuleWrite::Del {
                key: muster_key(operation, cycle),
            },
        );
    }
    crate::panel::mark_seats(ctx.w, operation, &seats);
    true
}

/// Queue the allocator/cursor document.
pub(crate) fn persist_meta(ctx: &mut Ctx<'_>) {
    let Some(meta) = ctx
        .w
        .module_state::<CampaignStore>()
        .map(CampaignStore::meta_doc)
    else {
        return;
    };
    push(
        ctx.out,
        ModuleWrite::JsonSet {
            key: SmolStr::new_static(META_KEY),
            value: meta,
        },
    );
}

/// Load the boot documents. A refused container is **held**, never dropped and
/// never fatal; the allocators are floored by the keys that survived, so a stale or
/// missing meta can never re-issue a live id.
pub(crate) fn load(kv: Vec<(SmolStr, serde_json::Value)>) -> CampaignStore {
    let mut store = CampaignStore::default();
    for (key, value) in kv {
        if key == META_KEY {
            match serde_json::from_value::<Meta>(value) {
                Ok(meta) => {
                    store.next_operation = meta.next_operation;
                    store.next_formation = meta.next_formation;
                    store.cursor = meta.cursor;
                    store.muster_cycle = meta.muster_cycle;
                    store.recovery_cursor = meta.recovery_cursor;
                    for wreck in meta.compensated_wrecks {
                        store.record_compensated_wreck(mush_core::ObjId(wreck));
                    }
                    for (unit, released_at) in meta
                        .formation_releases
                        .into_iter()
                        .take(MAX_FORMATION_NODES)
                    {
                        if unit != 0 {
                            store.formation_releases.insert(unit, released_at);
                        }
                    }
                    store.declaration_log = meta
                        .declaration_log
                        .into_iter()
                        .take(MAX_TRACKED_ISSUERS)
                        .collect();
                    store.notice_log = meta
                        .notice_log
                        .into_iter()
                        .take(MAX_TRACKED_ISSUERS)
                        .collect();
                    for (issuer, recipient, at) in meta
                        .notice_pair_log
                        .into_iter()
                        .take(MAX_TRACKED_NOTICE_PAIRS)
                    {
                        store.notice_pair_log.insert((issuer, recipient), at);
                    }
                }
                Err(error) => {
                    tracing::warn!(%key, %error, "campaign: the meta document was ignored");
                }
            }
        } else if let Some(raw) = key.strip_prefix("op:") {
            let id = raw.parse::<u64>().unwrap_or(0);
            match serde_json::from_value::<OperationDoc>(value) {
                Ok(doc) if doc.id().0 == id && id != 0 => store.install_operation(doc),
                Ok(_) => {
                    store.next_operation = store.next_operation.max(id.saturating_add(1));
                    store.hold(key, "the document's id disagrees with its key".to_owned());
                }
                Err(error) => {
                    // The allocator still floors past a held id, so a refused
                    // operation can never have its id re-issued underneath it.
                    store.next_operation = store.next_operation.max(id.saturating_add(1));
                    store.hold(key, error.to_string());
                }
            }
        } else if let Some(raw) = key.strip_prefix("formation:") {
            let id = raw.parse::<u64>().unwrap_or(0);
            match serde_json::from_value::<FormationNode>(value) {
                Ok(node) if node.id.0 == id && id != 0 => store.install_formation(node),
                Ok(_) => {
                    store.next_formation = store.next_formation.max(id.saturating_add(1));
                    store.hold(key, "the document's id disagrees with its key".to_owned());
                }
                Err(error) => {
                    store.next_formation = store.next_formation.max(id.saturating_add(1));
                    store.hold(key, error.to_string());
                }
            }
        } else if key.starts_with("seat_offer:") {
            // E7c10 B2: an over-cap or malformed offer is HELD, never deleted -
            // a seat grant may be live against it - and its id is floored so it
            // can never be re-issued underneath a document staff must repair.
            match serde_json::from_value::<SeatOffer>(value) {
                Ok(offer) if seat_offer_key(offer.operation, offer.id) == key => {
                    store.install_seat_offer(offer)
                }
                Ok(_) => store.hold(key, "the offer's id disagrees with its key".to_owned()),
                Err(error) => store.hold(key, error.to_string()),
            }
        } else if key.starts_with("seat_grant:") {
            match serde_json::from_value::<SeatGrant>(value) {
                Ok(grant) if seat_grant_key(grant.operation, grant.offer) == key => {
                    store.install_seat_grant(grant)
                }
                Ok(_) => store.hold(key, "the grant's id disagrees with its key".to_owned()),
                Err(error) => store.hold(key, error.to_string()),
            }
        } else if key.starts_with("crew:") {
            match serde_json::from_value::<CrewComplement>(value) {
                Ok(crew) if crew_key(crew.unit) == key => store.install_crew(crew),
                Ok(_) => store.hold(key, "the crew's unit disagrees with its key".to_owned()),
                Err(error) => store.hold(key, error.to_string()),
            }
        } else if key.starts_with("muster:") {
            match serde_json::from_value::<MusterReport>(value) {
                Ok(report) if muster_key(report.operation, report.cycle) == key => {
                    store.install_muster(report)
                }
                Ok(_) => store.hold(key, "the report's key disagrees with itself".to_owned()),
                Err(error) => store.hold(key, error.to_string()),
            }
        } else if key == crate::recovery::RECOVERY_QUEUE_KEY {
            // E7r1 R3: a queue past `MAX_RECOVERY_QUEUE` is REFUSED on load and
            // **held**, never truncated — a silently dropped applicant is a player
            // who was told they were in the queue and is not.
            match serde_json::from_value::<crate::recovery::RecoveryQueue>(value) {
                Ok(queue) => store.recovery_queue = queue,
                Err(error) => store.hold(key, error.to_string()),
            }
        } else if key.starts_with("recovery_app:") {
            match serde_json::from_value::<crate::recovery::RecoveryApplication>(value) {
                Ok(app) if crate::recovery::recovery_application_key(app.applicant()) == key => {
                    store.recovery_apps.insert(app.applicant().0, app);
                }
                Ok(_) => store.hold(
                    key,
                    "the application's applicant disagrees with its key".to_owned(),
                ),
                Err(error) => store.hold(key, error.to_string()),
            }
        } else if key.starts_with("recovery_grant:") {
            match serde_json::from_value::<crate::recovery::RecoveryGrant>(value) {
                Ok(grant) if crate::recovery::recovery_grant_key(grant.applicant()) == key => {
                    if let Some(wreck) = grant.compensated_wreck() {
                        store.record_compensated_wreck(wreck);
                    }
                    store.recovery_grants.insert(grant.applicant().0, grant);
                }
                Ok(_) => store.hold(
                    key,
                    "the grant's applicant disagrees with its key".to_owned(),
                ),
                Err(error) => store.hold(key, error.to_string()),
            }
        } else {
            tracing::warn!(%key, "campaign: unknown persisted key ignored");
        }
    }
    // **B1: the boot hydration is bounded too.** A store written by a build
    // without the ring can carry an unbounded muster book, and cut 10 installed
    // every one it found — so the growth cost boot-time RAM as well as disk.
    let operations: Vec<OperationId> = store
        .musters
        .keys()
        .map(|(operation, _)| OperationId(*operation))
        .collect::<std::collections::BTreeSet<_>>()
        .into_iter()
        .collect();
    for operation in operations {
        let dropped = store.prune_musters(operation).len();
        if dropped > 0 {
            tracing::warn!(
                %operation,
                dropped,
                "campaign: muster book over the retention ring; the oldest reports were left on \
                 disk and not hydrated"
            );
        }
    }
    // **B7 (independent verify fold): the recovery books hydrate bounded too**, on
    // the muster ring's own shape. A store written by a build without the ring — or
    // simply by a long-lived world, since `@recovery/apply` is a free player verb and
    // nothing ever `Del`eted a record — carries one application and one grant per
    // character who ever applied, and cut-11's `load` installed every one it found,
    // so the growth cost boot-time RAM as well as disk. Live records are always kept;
    // only closed applications and ended grants past the ring are left on disk, and
    // the count is **paged into the log** rather than dropped silently.
    let dropped_apps = store.prune_recovery_apps().len();
    if dropped_apps > 0 {
        tracing::warn!(
            dropped_apps,
            retained = crate::recovery::MAX_RETAINED_RECOVERY_RECORDS,
            "campaign: the recovery application book was over its retention ring; the oldest \
             CLOSED applications were left on disk and not hydrated"
        );
    }
    let dropped_terminal_ops = store
        .prune_terminal_operations(MAX_RETAINED_TERMINAL_OPERATIONS)
        .len();
    if dropped_terminal_ops > 0 {
        tracing::warn!(
            dropped_terminal_ops,
            retained = MAX_RETAINED_TERMINAL_OPERATIONS,
            "campaign: terminal operations exceeded the retention ring; the oldest settled \
             records were left unhydrated"
        );
    }
    store
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::ids::OperationId;
    use crate::record::OperationRuntime;
    use crate::terms::operation_consent_hash;
    use crate::testfix::terms_fixture;

    fn doc(id: OperationId) -> OperationDoc {
        let mut terms = terms_fixture(id);
        terms.consent_hash = operation_consent_hash(&terms);
        OperationDoc {
            terms,
            runtime: OperationRuntime::declared(id),
        }
    }

    #[test]
    fn e7c9_b2_a_refused_operation_document_is_held_and_its_id_is_never_reissued() {
        let good = serde_json::to_value(doc(OperationId(1))).expect("serializes");
        let mut bad = serde_json::to_value(doc(OperationId(7))).expect("serializes");
        bad["runtime"]["participants"] = serde_json::json!([
            { "unit": 1, "side": "a", "command_parent": null, "joined_at": 0 },
            { "unit": 1, "side": "a", "command_parent": null, "joined_at": 0 },
        ]);
        let store = load(vec![
            (SmolStr::new_static("op:1"), good),
            (SmolStr::new_static("op:7"), bad),
        ]);
        assert!(store.operation(OperationId(1)).is_some());
        assert!(store.operation(OperationId(7)).is_none(), "refused");
        assert_eq!(store.held().len(), 1);
        assert_eq!(store.held()[0].key, "op:7");
        // …and the allocator floored past the held id, so the next mint cannot
        // collide with a document staff have yet to repair.
        let mut store = store;
        assert_eq!(store.mint_operation(), Some(OperationId(8)));
    }

    #[test]
    fn e7c9_b2_a_document_whose_id_disagrees_with_its_key_is_held_not_installed() {
        let mut wrong = serde_json::to_value(doc(OperationId(3))).expect("serializes");
        wrong["terms"]["operation"] = serde_json::json!(3);
        let store = load(vec![(SmolStr::new_static("op:4"), wrong)]);
        assert!(store.operation(OperationId(3)).is_none());
        assert!(store.operation(OperationId(4)).is_none());
        assert_eq!(store.held().len(), 1);
    }

    // ---- E7 cut 9 independent verify fold ----

    /// **B14. A boot with more refused documents than the held list carries counts
    /// the overflow.** Past `MAX_HELD_DOCUMENTS` cut 9 dropped the 65th with no
    /// counter and no log, so staff were told about 64 of them and silently not about
    /// the rest — while every one of them was still on disk and still floored the
    /// allocator, which is exactly what makes the silence dangerous.
    #[test]
    fn vf_b14a_a_boot_with_sixty_seven_refused_documents_counts_the_overflow() {
        let mut kv = Vec::new();
        for n in 1..=67u64 {
            let mut bad = serde_json::to_value(doc(OperationId(n))).expect("serializes");
            bad["runtime"]["participants"] = serde_json::json!([
                { "unit": 1, "side": "a", "command_parent": null, "joined_at": 0 },
                { "unit": 1, "side": "a", "command_parent": null, "joined_at": 0 },
            ]);
            kv.push((SmolStr::new(format!("op:{n}")), bad));
        }
        let mut store = load(kv);
        assert_eq!(store.held().len(), MAX_HELD_DOCUMENTS);
        assert_eq!(store.held_overflow(), 67 - MAX_HELD_DOCUMENTS);
        // Nothing was installed, nothing was deleted, and the allocator is floored
        // past every one of them — including the ones the list could not carry.
        assert_eq!(store.operations().count(), 0);
        assert_eq!(store.mint_operation(), Some(OperationId(68)));
    }

    /// **CL.45a. What the panel says of the room is what the mint does**, and one that a live seat
    /// keeps does not stand in the way of another that can go.
    #[test]
    fn the_room_for_an_operation_is_what_the_mint_finds() {
        let mut store = CampaignStore::default();
        for n in 1..=MAX_OPERATIONS as u64 {
            store.install_operation(doc(OperationId(n)));
        }
        assert!(!store.has_room_for_an_operation());
        assert_eq!(store.mint_operation_with_pruning(), (None, Vec::new()));

        let over = |store: &mut CampaignStore, n: u64| {
            let mut d = doc(OperationId(n));
            d.runtime.state = crate::record::OperationState::Aborted;
            store.install_operation(d);
        };
        over(&mut store, 3);
        store.install_seat_grant(SeatGrant {
            operation: OperationId(3),
            offer: SeatOfferId(1),
            actor: UnitRef(mush_core::ObjId(7)),
            driver: crate::seat::DriverToken("driver".into()),
            accepted_at: doc(OperationId(3)).terms.notice,
            consent_hash: [0; 32],
            state: crate::seat::GrantState::Dormant,
        });
        assert!(!store.has_room_for_an_operation());
        assert_eq!(store.mint_operation_with_pruning().0, None);

        over(&mut store, 4);
        assert!(store.has_room_for_an_operation());
        let (id, evicted) = store.mint_operation_with_pruning();
        assert_eq!(id, Some(OperationId(MAX_OPERATIONS as u64 + 1)));
        assert_eq!(evicted, ["op:4"]);
    }

    /// **B8. The per-issuer count is over live operations only.**
    #[test]
    fn vf_b8b_the_per_issuer_count_ignores_terminal_operations() {
        let mut store = CampaignStore::default();
        let issuer = mush_org::PrincipalId::Object(mush_core::ObjId(100));
        for (n, state) in [
            crate::record::OperationState::Declared,
            crate::record::OperationState::Activated,
            crate::record::OperationState::Running,
            crate::record::OperationState::Resolved,
            crate::record::OperationState::Aborted,
        ]
        .into_iter()
        .enumerate()
        {
            let id = OperationId(n as u64 + 1);
            let mut d = doc(id);
            d.runtime.state = state;
            store.install_operation(d);
        }
        assert_eq!(store.live_operations_for(&issuer), 3);
        assert_eq!(
            store.live_operations_for(&mush_org::PrincipalId::Object(mush_core::ObjId(101))),
            0
        );
    }
}
