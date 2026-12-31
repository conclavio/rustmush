//! [`EconomySnapshot`] — the in-RAM authoritative economic state the pure engine
//! reads (E2a, grown in E3a). It is the E2a analog of `OrgState`: the instrument
//! registry, the account projections, the idempotency index, the set of
//! already-reversed transactions, and (E3a) the asset / vault / approval maps plus
//! their derived indexes. The engine validates against ONE immutable snapshot
//! (invariant 5); [`crate::apply`] returns a NEW snapshot rather than mutating in
//! place.

use std::collections::{BTreeMap, BTreeSet, HashMap};

use mush_core::ObjId;
use mush_org::PrincipalId;
use smol_str::SmolStr;

use crate::clock::CadenceClock;
use crate::contract::{ContractState, EconomicContract, TypedCondition};
use crate::ids::{
    AccountId, ApprovalRequestId, CadenceId, ContractId, HoldId, InstrumentId, ObligationId,
    TransactionId, VaultId,
};
use crate::obligation::{Obligation, ObligationStatus};
use crate::party_index::PartyIndex;
use crate::record::{
    Account, ApprovalRequest, ApprovalStatus, AssetLifecycle, CustodyRef, EconomicAsset, Hold,
    HoldPurpose, HoldStatus, IdempotencyKey, IdempotencyRecord, InstrumentDef, Vault,
};

/// The authoritative economic state (pre-image for validation). In the live module
/// (E2b/E3b) this is re-derived from the journal at boot; here it is the value the
/// pure engine reads and `apply` advances.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct EconomySnapshot {
    instruments: BTreeMap<InstrumentId, InstrumentDef>,
    accounts: BTreeMap<AccountId, Account>,
    /// Derived: the accounts each principal owns. Keyed by a `Hash`-only
    /// `PrincipalId` exactly as `assets_by_owner` is; the VALUES are ordered sets, so
    /// every iteration a caller sees is deterministic. `Account.owner` is immutable
    /// after [`EconomySnapshot::put_account`] (`account_mut` touches balances, holds,
    /// status and approval only), so this cannot drift.
    accounts_by_owner: HashMap<PrincipalId, BTreeSet<AccountId>>,
    idempotency: BTreeMap<IdempotencyKey, IdempotencyRecord>,
    reversed: BTreeSet<TransactionId>,
    // ---- E3a ----
    assets: BTreeMap<ObjId, EconomicAsset>,
    /// Derived from actual managed-title birth receipts, never catalogue text
    /// or a mutable asset document. No serialized or public mutation surface.
    pub(crate) managed_titles: crate::managed_title::ManagedTitleIndex,
    vaults: BTreeMap<VaultId, Vault>,
    approvals: BTreeMap<ApprovalRequestId, ApprovalRequest>,
    /// The ONE live (pending) request per plan hash (A1: duplicate live requests per
    /// hash would let a plan collect approvals twice).
    approvals_by_hash: BTreeMap<[u8; 32], ApprovalRequestId>,
    /// Derived: the assets each principal holds title to. Keyed by a `Hash`-only
    /// `PrincipalId`; the VALUES are ordered sets, so every iteration a caller sees
    /// is deterministic (the map itself is never iterated wholesale, and nothing
    /// derived from it is ever hashed).
    assets_by_owner: HashMap<PrincipalId, BTreeSet<ObjId>>,
    /// Derived: one vault per backing.
    vaults_by_backing: BTreeMap<CustodyRef, VaultId>,
    // ---- E4a ----
    holds: BTreeMap<HoldId, Hold>,
    /// Derived: every hold on an account, in id order — the `held_amount`
    /// re-derivation and the per-account hold cap read it.
    holds_by_account: BTreeMap<AccountId, BTreeSet<HoldId>>,
    /// Derived from held reservation purposes; lets product owners audit their
    /// bounded inventory without walking unrelated world holds.
    held_reservations_by_kind: BTreeMap<SmolStr, BTreeSet<HoldId>>,
    cadences: BTreeMap<CadenceId, CadenceClock>,
    obligations: BTreeMap<ObligationId, Obligation>,
    /// Derived active services and terminal services with unpaid installments.
    service_obligations_by_owner: BTreeMap<SmolStr, BTreeSet<ObligationId>>,
    contracts: BTreeMap<ContractId, EconomicContract>,
    /// Derived: non-terminal contracts plus any terminal contract still carrying
    /// a pending recovery transition (P2-MOD-14), keeping sweep and attestation
    /// scans O(live) regardless of historical settled contracts.
    live_contracts: BTreeSet<ContractId>,
    /// Immutable creator object stamped when a contract is first drafted
    /// (P2-MOD-11). Persisted alongside `contract:{id}` and never mutated by
    /// `@contract/role author`.
    contract_creators: BTreeMap<ContractId, ObjId>,
    /// Contracts filed through [`crate::file_salvage_claim`] (never player
    /// `@contract/draft`). Persisted alongside `contract:{id}` so expired
    /// salvage claims stay intact for downstream award/write-off handling
    /// without letting player drafts evade P2-MOD-14 tombstone GC.
    filed_salvage_claims: BTreeSet<ContractId>,
    /// Derived: the `(object, vault)` pairs a **live** contract's `DepositInto`
    /// condition holds, and which contract holds each. Only that contract's own
    /// settlement or refund may withdraw the object (§3.5).
    contract_locks: BTreeMap<(ObjId, VaultId), ContractId>,
    /// Derived: what each principal has. It lies on the heap, because a boot holds several snapshots
    /// on its stack.
    by_principal: Box<ByPrincipal>,
}

/// Indexes of an [`EconomySnapshot`] by principal.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
struct ByPrincipal {
    /// Derived: the vaults each principal owns, in id order (E6b independent verify
    /// fold, R2). `Vault.owner` changes only through [`EconomySnapshot::put_vault`]
    /// (`rehome_vault`, doc 18 cut IC13), which re-indexes, and `vault_mut` touches
    /// `status`/`revision` only, so this cannot drift. It is
    /// the indexed answer to "where does this principal's property go home to",
    /// which `owner_home` asked by walking every vault.
    vaults: HashMap<PrincipalId, BTreeSet<VaultId>>,
    /// Derived (Phase 2): vaults owned by `PrincipalId::Object(_)`, in id order,
    /// allowing non-staff endpoint discovery to skip all `System` and unrelated
    /// `Organization` vaults without missing controller/ZMO-delegated object vaults.
    object_vaults: BTreeSet<VaultId>,
    /// Derived (Phase 2): `HoldPurpose::Escrow { contract }` holds indexed by
    /// contract id so `has_no_economic_history` checks escrow history in `O(log N)`.
    escrow_holds_by_contract: BTreeMap<ContractId, BTreeSet<HoldId>>,
    /// Derived (Phase 2): `ObligationCause::Contract(contract)` obligations
    /// indexed by contract id so `has_no_economic_history` and housing's
    /// `obligation_of_contract` run in `O(log N)`.
    obligations_by_contract: BTreeMap<ContractId, BTreeSet<ObligationId>>,
    /// Derived (Phase 2): assets carrying a `Collateral` or `Lease` encumbrance
    /// for a contract, indexed by contract id.
    encumbered_assets_by_contract: BTreeMap<ContractId, BTreeSet<ObjId>>,
    /// Derived (Phase 2): unmanaged terminal contracts with no recorded escrow,
    /// deposits, pending transition, or canon publication (`Cancelled`, `Expired`,
    /// or zero-tx empty `Settled`), keeping contract tombstone GC `O(tombstones)`
    /// rather than scanning all lifetime settled contracts every 30 s.
    zero_history_terminal_contracts: BTreeSet<ContractId>,
    /// The assets each principal holds title to or has assigned, the written-off ones last.
    assets: PartyIndex<ObjId>,
    /// The obligations each principal owes or is owed, the satisfied and the cancelled ones last.
    obligations: PartyIndex<ObligationId>,
    /// The contracts each principal is a party to, the terminal ones last.
    contracts: PartyIndex<ContractId>,
    /// The holds each principal placed or is to have, the ended ones last.
    holds: PartyIndex<HoldId>,
    /// The holds on each account that still stand.
    held: BTreeMap<AccountId, BTreeSet<HoldId>>,
    untold: Untold,
}

fn is_zero_history_terminal_candidate(contract: &EconomicContract) -> bool {
    let terminal_prunable = match contract.state {
        ContractState::Cancelled | ContractState::Expired => true,
        ContractState::Settled { transaction } => {
            transaction.0 == 0
                && contract.consent.terms.consideration.is_empty()
                && contract.consent.terms.deliverables.is_empty()
        }
        ContractState::Draft
        | ContractState::Offered
        | ContractState::Active
        | ContractState::ReadyToSettle
        | ContractState::Disputed => false,
    };
    terminal_prunable
        && contract.consent.managed.is_none()
        && contract.escrow.is_empty()
        && contract.deposits.is_empty()
        && contract.pending.is_none()
        && contract.canon_published.is_none()
}

fn encumbrance_contract(e: &crate::record::Encumbrance) -> Option<ContractId> {
    match e {
        crate::record::Encumbrance::Collateral { contract }
        | crate::record::Encumbrance::Lease { contract, .. } => Some(*contract),
        crate::record::Encumbrance::Lien { .. } | crate::record::Encumbrance::Disputed { .. } => {
            None
        }
    }
}

/// **What the posts changed of the assets and nobody was told of yet**: each with how it was before,
/// `None` for a new one. It says nothing of the state, so two snapshots are equal whatever is in it.
#[derive(Clone, Debug, Default)]
struct Untold(Vec<(ObjId, Option<EconomicAsset>)>);

impl PartialEq for Untold {
    fn eq(&self, _: &Self) -> bool {
        true
    }
}
impl Eq for Untold {}

/// Those whose `asset` is: who holds the title, and who has it assigned.
fn parties_to(asset: &EconomicAsset) -> impl Iterator<Item = &PrincipalId> {
    let assignment = asset.assignment.as_ref();
    std::iter::once(&asset.title_owner).chain(assignment.map(|to| &to.assigned_to))
}

/// Whether `asset` is no more, and only its record is kept.
fn is_written_off(asset: &EconomicAsset) -> bool {
    asset.lifecycle == AssetLifecycle::WrittenOff
}

/// Hand out one record, and count it as read ([`mush_core::read_count`]).
fn read<T>(record: T) -> T {
    mush_core::read_count::note();
    record
}

impl EconomySnapshot {
    /// An empty snapshot.
    #[must_use]
    pub fn new() -> EconomySnapshot {
        EconomySnapshot::default()
    }

    // ---- reads ------------------------------------------------------------

    /// Look up an instrument.
    #[must_use]
    pub fn instrument(&self, id: &InstrumentId) -> Option<&InstrumentDef> {
        self.instruments.get(id)
    }
    /// Look up an account.
    #[must_use]
    pub fn account(&self, id: AccountId) -> Option<&Account> {
        self.accounts.get(&id).map(read)
    }
    /// The idempotency record for a key, if any.
    #[must_use]
    pub fn idempotency(&self, key: &IdempotencyKey) -> Option<&IdempotencyRecord> {
        self.idempotency.get(key)
    }
    /// Whether a transaction has already been reversed.
    #[must_use]
    pub fn is_reversed(&self, tx: TransactionId) -> bool {
        self.reversed.contains(&tx)
    }
    /// Every account (staff inspection / conservation checks).
    pub fn accounts(&self) -> impl Iterator<Item = &Account> {
        self.accounts.values().map(read)
    }
    /// The accounts a principal owns, in id order (E6a verify fold, D13).
    ///
    /// The indexed answer to "which wallet is theirs", so a caller that asks it once
    /// per roster member does not walk the whole registry once per member.
    pub fn accounts_of(&self, owner: &PrincipalId) -> impl Iterator<Item = &Account> {
        self.accounts_by_owner
            .get(owner)
            .into_iter()
            .flat_map(|set| set.iter().filter_map(|id| self.accounts.get(id)))
            .map(read)
    }
    /// Live reservations for one product namespace, in hold-id order. Journal
    /// replay rebuilds this index through `put_hold`; it is never persisted.
    pub fn held_reservations(&self, kind: &str) -> impl Iterator<Item = &Hold> {
        self.held_reservations_by_kind
            .get(kind)
            .into_iter()
            .flat_map(|ids| ids.iter().filter_map(|id| self.holds.get(id)))
    }
    /// Every instrument.
    pub fn instruments(&self) -> impl Iterator<Item = &InstrumentDef> {
        self.instruments.values()
    }

    /// Look up an asset by the object it titles.
    #[must_use]
    pub fn asset(&self, object: ObjId) -> Option<&EconomicAsset> {
        self.assets.get(&object).map(read)
    }
    /// Every asset, in object order. One that is written off is kept for good, so this grows with
    /// the age of the world: a reader of one owner's takes [`Self::assets_of`].
    pub fn assets(&self) -> impl Iterator<Item = &EconomicAsset> {
        self.assets.values().map(read)
    }
    /// Every asset strictly after `after`, in object order (O(log N) seek, P2-MOD-44).
    pub(crate) fn assets_after(
        &self,
        after: Option<ObjId>,
    ) -> impl Iterator<Item = &EconomicAsset> {
        use std::ops::Bound::{Excluded, Unbounded};
        self.assets
            .range((after.map_or(Unbounded, Excluded), Unbounded))
            .map(|(_, a)| a)
    }
    /// The assets a principal holds title to, in object order.
    pub fn assets_of(&self, owner: &PrincipalId) -> impl Iterator<Item = &EconomicAsset> {
        self.assets_by_owner
            .get(owner)
            .into_iter()
            .flat_map(|set| set.iter().filter_map(|o| self.assets.get(o)))
            .map(read)
    }
    /// The assets that `party` holds title to or has assigned, in object order, without the
    /// written-off ones. Those are kept for good.
    pub fn assets_with(&self, party: &PrincipalId) -> impl Iterator<Item = &EconomicAsset> {
        self.by_principal
            .assets
            .of(party, false)
            .filter_map(|id| self.assets.get(&id))
            .map(read)
    }
    /// Whether `object` is a governed core that was made under the Registry's rules.
    #[must_use]
    pub fn is_governed_core(&self, object: ObjId) -> bool {
        self.managed_titles.core(object).is_some()
    }
    /// A bounded continuation of the existing current-title index. Seeking the
    /// cursor uses the ordered index; it never scans another owner's assets or
    /// walks an arbitrary prefix merely to find the next owned charter.
    /// **Whether `owner` holds a mind charter title** (doc 17h cut M8g G3): an active asset it
    /// owns whose title was born of a Registry filing (the managed charter index, never a
    /// catalogue word). The quirk claim's "an author".
    #[must_use]
    pub fn holds_charter_title(&self, owner: &PrincipalId) -> bool {
        self.assets_of(owner).any(|asset| {
            asset.lifecycle == crate::AssetLifecycle::Active
                && self.managed_titles.charter(asset.object).is_some()
        })
    }
    pub fn assets_of_after(
        &self,
        owner: &PrincipalId,
        after: Option<ObjId>,
        limit: usize,
    ) -> impl Iterator<Item = &EconomicAsset> {
        use std::ops::Bound::{Excluded, Unbounded};
        self.assets_by_owner
            .get(owner)
            .into_iter()
            .flat_map(move |set| {
                set.range((after.map_or(Unbounded, Excluded), Unbounded))
                    .take(limit)
                    .filter_map(|id| self.assets.get(id))
            })
    }
    /// Look up a vault.
    #[must_use]
    pub fn vault(&self, id: VaultId) -> Option<&Vault> {
        self.vaults.get(&id)
    }
    /// Every vault, in id order.
    pub fn vaults(&self) -> impl Iterator<Item = &Vault> {
        self.vaults.values()
    }
    /// The vaults a principal owns, in id order (E6b independent verify fold, R2).
    ///
    /// The indexed answer `accounts_of`/`assets_of` already give for the other two
    /// registries. `owner_home` walked `vaults()` and bounded the walk *before* the
    /// owner filter, so an org whose vault sorted past the bound had no home at all
    /// and its deposit stayed in the counterparty's vault for ever.
    pub fn vaults_of(&self, owner: &PrincipalId) -> impl Iterator<Item = &Vault> {
        self.by_principal
            .vaults
            .get(owner)
            .into_iter()
            .flat_map(|set| set.iter().filter_map(|id| self.vaults.get(id)))
    }
    /// Every vault owned by an object principal (`PrincipalId::Object(_)`), in id order.
    pub fn object_vaults(&self) -> impl Iterator<Item = &Vault> {
        self.by_principal
            .object_vaults
            .iter()
            .filter_map(|id| self.vaults.get(id))
    }
    /// Whether any hold (held or terminal) in the snapshot carries
    /// `HoldPurpose::Escrow { contract }` (`O(log N)`).
    #[must_use]
    pub fn has_escrow_hold_for_contract(&self, contract: ContractId) -> bool {
        self.by_principal
            .escrow_holds_by_contract
            .contains_key(&contract)
    }
    /// Whether any obligation in the snapshot carries `ObligationCause::Contract(contract)`
    /// (`O(log N)`).
    #[must_use]
    pub fn has_obligation_for_contract(&self, contract: ContractId) -> bool {
        self.by_principal
            .obligations_by_contract
            .contains_key(&contract)
    }
    /// The lowest-id obligation whose cause is `ObligationCause::Contract(contract)` (`O(log N)`).
    #[must_use]
    pub fn obligation_of_contract(&self, contract: ContractId) -> Option<ObligationId> {
        self.by_principal
            .obligations_by_contract
            .get(&contract)?
            .iter()
            .next()
            .copied()
    }
    /// Whether any asset in the snapshot carries a `Collateral` or `Lease` encumbrance
    /// naming `contract` (`O(log N)`).
    #[must_use]
    pub fn has_encumbered_asset_for_contract(&self, contract: ContractId) -> bool {
        self.by_principal
            .encumbered_assets_by_contract
            .contains_key(&contract)
    }
    /// Unmanaged zero-history terminal contract candidates, in ascending `ContractId` order.
    pub(crate) fn zero_history_terminal_contracts(
        &self,
    ) -> impl Iterator<Item = &EconomicContract> {
        self.by_principal
            .zero_history_terminal_contracts
            .iter()
            .filter_map(|id| self.contracts.get(id))
            .map(read)
    }
    /// The single vault bound to a backing, if any (one vault per backing).
    #[must_use]
    pub fn vault_by_backing(&self, backing: &CustodyRef) -> Option<&Vault> {
        self.vaults_by_backing
            .get(backing)
            .and_then(|id| self.vaults.get(id))
    }
    /// Whether `object` is the backing of some vault (entering one is a `Deposit`,
    /// never a plain withdrawal destination — invariant 15 / A2).
    #[must_use]
    pub fn is_vault_backing(&self, object: ObjId) -> bool {
        self.vaults_by_backing
            .contains_key(&CustodyRef::Container(object))
            || self
                .vaults_by_backing
                .contains_key(&CustodyRef::SpatialInterior(object))
    }
    /// Look up an approval request.
    #[must_use]
    pub fn approval(&self, id: ApprovalRequestId) -> Option<&ApprovalRequest> {
        self.approvals.get(&id)
    }
    /// Every approval request, in id order.
    pub fn approvals(&self) -> impl Iterator<Item = &ApprovalRequest> {
        self.approvals.values().map(read)
    }
    /// The pending approval requests. A consumed one is kept in [`Self::approvals`] for good, so
    /// whoever asks what waits for a signature reads these.
    pub fn pending_approvals(&self) -> impl Iterator<Item = &ApprovalRequest> {
        self.approvals_by_hash
            .values()
            .filter_map(|id| self.approvals.get(id))
            .map(read)
            .filter(|r| r.status == ApprovalStatus::Pending)
    }
    /// The ONE live (pending) request bound to a plan hash, if any.
    #[must_use]
    pub fn live_approval_for_hash(&self, hash: &[u8; 32]) -> Option<&ApprovalRequest> {
        self.approvals_by_hash
            .get(hash)
            .and_then(|id| self.approvals.get(id))
            .filter(|r| r.status == ApprovalStatus::Pending)
    }

    // ---- E4a reads --------------------------------------------------------

    /// Look up a hold.
    #[must_use]
    pub fn hold(&self, id: HoldId) -> Option<&Hold> {
        self.holds.get(&id)
    }
    /// Every hold, in id order.
    pub fn holds(&self) -> impl Iterator<Item = &Hold> {
        self.holds.values()
    }
    /// The holds against one account, in id order.
    pub fn holds_of(&self, account: AccountId) -> impl Iterator<Item = &Hold> {
        self.holds_by_account
            .get(&account)
            .into_iter()
            .flat_map(|set| set.iter().filter_map(|h| self.holds.get(h)))
    }
    /// One past the highest hold id in the snapshot — the allocator floor a caller
    /// with no persisted allocator can still mint safely from. E4b1 floors the real
    /// allocator from the JOURNAL's hold effects instead, because GC deletes terminal
    /// hold docs and a stale `Contract.escrow` id must never be re-minted.
    #[must_use]
    pub fn next_hold_floor(&self) -> u64 {
        self.holds
            .keys()
            .next_back()
            .map_or(1, |h| h.0.saturating_add(1))
    }
    /// How many `Held` holds an account currently carries (invariant 26's cap).
    #[must_use]
    pub fn active_holds_on(&self, account: AccountId) -> usize {
        self.by_principal
            .held
            .get(&account)
            .map_or(0, BTreeSet::len)
    }
    /// The holds on one account that still stand, in id order. An ended one stays in
    /// [`Self::holds_of`] until the sweep collects it.
    pub fn standing_holds_on(&self, account: AccountId) -> impl Iterator<Item = &Hold> {
        let ids = self.by_principal.held.get(&account);
        ids.into_iter()
            .flatten()
            .filter_map(|id| self.holds.get(id))
            .map(read)
    }
    /// The holds that still stand which `party` placed or is to have, in id order.
    pub fn standing_holds_for(&self, party: &PrincipalId) -> impl Iterator<Item = &Hold> {
        self.by_principal
            .holds
            .of(party, false)
            .filter_map(|id| self.holds.get(&id))
            .map(read)
    }
    /// Look up a cadence clock.
    #[must_use]
    pub fn cadence(&self, id: CadenceId) -> Option<&CadenceClock> {
        self.cadences.get(&id)
    }
    /// Every cadence clock, in id order.
    pub fn cadences(&self) -> impl Iterator<Item = &CadenceClock> {
        self.cadences.values()
    }
    /// Look up an obligation.
    #[must_use]
    pub fn obligation(&self, id: ObligationId) -> Option<&Obligation> {
        self.obligations.get(&id).map(read)
    }
    /// Every obligation, in id order.
    pub fn obligations(&self) -> impl Iterator<Item = &Obligation> {
        self.obligations.values().map(read)
    }
    /// The obligations `party` owes or is owed that are neither satisfied nor cancelled, in id
    /// order.
    pub fn open_obligations_of(&self, party: &PrincipalId) -> impl Iterator<Item = &Obligation> {
        self.obligations_of(party, false)
    }
    /// The obligations of [`Self::open_obligations_of`], and with `finished` the satisfied and the
    /// cancelled ones after them. Those are kept for good.
    pub fn obligations_of(
        &self,
        party: &PrincipalId,
        finished: bool,
    ) -> impl Iterator<Item = &Obligation> {
        self.by_principal
            .obligations
            .of(party, finished)
            .filter_map(|id| self.obligations.get(&id))
            .map(read)
    }
    /// Look up a contract.
    #[must_use]
    pub fn contract(&self, id: ContractId) -> Option<&EconomicContract> {
        self.contracts.get(&id).map(read)
    }
    /// Every contract, in id order. The settled ones are kept for good, so this grows with the age
    /// of the world: a reader of what is under way takes [`Self::live_contracts`], and a reader of
    /// one party's [`Self::contracts_of`].
    pub fn contracts(&self) -> impl Iterator<Item = &EconomicContract> {
        self.contracts.values().map(read)
    }
    /// Non-terminal contracts (plus any terminal contract still carrying a
    /// pending recovery transition), in contract-id order.
    pub fn live_contracts(&self) -> impl Iterator<Item = &EconomicContract> {
        self.live_contracts
            .iter()
            .filter_map(|id| self.contracts.get(id))
            .map(read)
    }
    /// The non-terminal contracts `party` is a party to, in id order, and with `terminal` the
    /// terminal ones after them.
    pub fn contracts_of(
        &self,
        party: &PrincipalId,
        terminal: bool,
    ) -> impl Iterator<Item = &EconomicContract> {
        self.by_principal
            .contracts
            .of(party, terminal)
            .filter_map(|id| self.contracts.get(&id))
            .map(read)
    }
    /// The immutable world object that originally drafted `id`, if recorded.
    #[must_use]
    pub(crate) fn contract_creator(&self, id: ContractId) -> Option<ObjId> {
        self.contract_creators.get(&id).copied()
    }
    /// Record the immutable creator for `id` (write-once per contract id).
    pub(crate) fn set_contract_creator(&mut self, id: ContractId, creator: ObjId) {
        self.contract_creators.entry(id).or_insert(creator);
    }
    /// Whether `id` was filed through [`crate::file_salvage_claim`].
    #[must_use]
    pub(crate) fn is_filed_salvage_claim(&self, id: ContractId) -> bool {
        self.filed_salvage_claims.contains(&id)
    }
    /// Mark `id` as filed through [`crate::file_salvage_claim`].
    pub(crate) fn mark_filed_salvage_claim(&mut self, id: ContractId) {
        self.filed_salvage_claims.insert(id);
    }
    /// Clear the salvage-claim marker for `id` (used only on failed creation rollback).
    pub(crate) fn unmark_filed_salvage_claim(&mut self, id: ContractId) {
        self.filed_salvage_claims.remove(&id);
    }
    /// Every `(object, vault)` pair a live contract holds (§3.5). Re-derived at boot
    /// from the `Active`/`ReadyToSettle` contracts' `DepositInto` conditions.
    #[must_use]
    pub fn contract_locks(&self) -> BTreeSet<(ObjId, VaultId)> {
        self.contract_locks.keys().copied().collect()
    }
    /// Which contract holds `object` in `vault`, if any.
    #[must_use]
    pub fn custody_lock(&self, object: ObjId, vault: VaultId) -> Option<ContractId> {
        self.contract_locks.get(&(object, vault)).copied()
    }
    /// Which live contract already names `object` as a deposit deliverable, into
    /// **any** vault (E6b independent verify fold, M1).
    ///
    /// `TypedCondition::DepositInto` is a pure state predicate: it asks whether the
    /// object is in the vault, and nothing anywhere asked whether some *other*
    /// contract was already being paid for the same delivery. Eight contracts naming
    /// one object were eight escrows and eight settlements off one hand-over. One
    /// object is one deposit deliverable at a time — the `MAX_DEPOSITS` 1 spirit,
    /// applied across contracts instead of within one.
    ///
    /// The lookup is a range over the `(object, vault)` key, so it is O(log n) and
    /// never a walk.
    #[must_use]
    pub fn deposit_lock_of(&self, object: ObjId) -> Option<ContractId> {
        self.deposits_asked_of(object).map(|(_, c)| c).next()
    }
    /// The vaults that a live contract asks for `object` in, each with the contract.
    pub fn deposits_asked_of(
        &self,
        object: ObjId,
    ) -> impl Iterator<Item = (VaultId, ContractId)> + '_ {
        self.contract_locks
            .range((object, VaultId(u64::MIN))..=(object, VaultId(u64::MAX)))
            .map(|((_, vault), contract)| (*vault, *contract))
    }

    // ---- writes (test construction + `apply`) -----------------------------

    /// Insert/replace an instrument.
    pub fn put_instrument(&mut self, def: InstrumentDef) {
        self.instruments.insert(def.id.clone(), def);
    }
    /// Insert/replace an account, keeping the owner index coherent.
    pub fn put_account(&mut self, account: Account) {
        if let Some(prev) = self.accounts.get(&account.id)
            && prev.owner != account.owner
            && let Some(set) = self.accounts_by_owner.get_mut(&prev.owner)
        {
            set.remove(&account.id);
            if set.is_empty() {
                let owner = prev.owner.clone();
                self.accounts_by_owner.remove(&owner);
            }
        }
        self.accounts_by_owner
            .entry(account.owner.clone())
            .or_default()
            .insert(account.id);
        self.accounts.insert(account.id, account);
    }
    /// Record an idempotency result.
    pub fn put_idempotency(&mut self, record: IdempotencyRecord) {
        self.idempotency.insert(record.idempotency.clone(), record);
    }
    /// Doc 13: drop a key from the RAM window (the sweep's eviction in W2; a test
    /// rig's in W1). The key stays on disk and in the filter.
    pub(crate) fn remove_idempotency(&mut self, key: &IdempotencyKey) -> Option<IdempotencyRecord> {
        self.idempotency.remove(key)
    }
    /// Keys in the RAM window.
    #[must_use]
    pub fn idempotency_len(&self) -> usize {
        self.idempotency.len()
    }
    /// Mark a transaction reversed (at-most-once guard).
    pub fn mark_reversed(&mut self, tx: TransactionId) {
        self.reversed.insert(tx);
    }
    /// Note how `object` stands before a post changes it.
    pub(crate) fn note_asset_change(&mut self, object: ObjId) {
        let before = self.assets.get(&object).cloned();
        self.by_principal.untold.0.push((object, before));
    }
    /// What [`Self::note_asset_change`] noted since the last time.
    pub(crate) fn take_untold_assets(&mut self) -> Vec<(ObjId, Option<EconomicAsset>)> {
        std::mem::take(&mut self.by_principal.untold.0)
    }
    /// Insert/replace an asset, keeping the indexes coherent.
    pub fn put_asset(&mut self, asset: EconomicAsset) {
        let object = asset.object;
        if let Some(prev) = self.assets.get(&object) {
            self.by_principal
                .assets
                .remove(parties_to(prev), is_written_off(prev), object);
            for contract in prev.encumbrances.iter().filter_map(encumbrance_contract) {
                if let Some(set) = self
                    .by_principal
                    .encumbered_assets_by_contract
                    .get_mut(&contract)
                {
                    set.remove(&object);
                    if set.is_empty() {
                        self.by_principal
                            .encumbered_assets_by_contract
                            .remove(&contract);
                    }
                }
            }
        }
        self.by_principal
            .assets
            .insert(parties_to(&asset), is_written_off(&asset), object);
        for contract in asset.encumbrances.iter().filter_map(encumbrance_contract) {
            self.by_principal
                .encumbered_assets_by_contract
                .entry(contract)
                .or_default()
                .insert(object);
        }
        if let Some(prev) = self.assets.get(&object)
            && prev.title_owner != asset.title_owner
            && let Some(set) = self.assets_by_owner.get_mut(&prev.title_owner)
        {
            set.remove(&object);
            if set.is_empty() {
                self.assets_by_owner.remove(&prev.title_owner);
            }
        }
        self.assets_by_owner
            .entry(asset.title_owner.clone())
            .or_default()
            .insert(object);
        self.assets.insert(object, asset);
    }
    /// Insert/replace a vault, keeping the backing index coherent (one vault per
    /// backing; a re-bound vault releases its old backing).
    pub fn put_vault(&mut self, vault: Vault) {
        if let Some(prev) = self.vaults.get(&vault.id) {
            if prev.backing != vault.backing {
                self.vaults_by_backing.remove(&prev.backing);
            }
            // E6b independent verify fold (R2): the owner index stays coherent the
            // same way `accounts_by_owner` does — a re-owned vault leaves its old
            // owner's set, and an emptied set leaves the map.
            if prev.owner != vault.owner
                && let Some(set) = self.by_principal.vaults.get_mut(&prev.owner)
            {
                set.remove(&vault.id);
                if set.is_empty() {
                    let owner = prev.owner.clone();
                    self.by_principal.vaults.remove(&owner);
                }
            }
        }
        self.vaults_by_backing
            .insert(vault.backing.clone(), vault.id);
        self.by_principal
            .vaults
            .entry(vault.owner.clone())
            .or_default()
            .insert(vault.id);
        if matches!(vault.owner, PrincipalId::Object(_)) {
            self.by_principal.object_vaults.insert(vault.id);
        } else {
            self.by_principal.object_vaults.remove(&vault.id);
        }
        self.vaults.insert(vault.id, vault);
    }
    /// Insert/replace an approval request, keeping the by-hash index coherent.
    ///
    /// The index holds at most ONE live request per hash, **first one wins**: a
    /// second pending request for the same hash never displaces the live one (E3b
    /// refuses to mint it in the first place; this keeps the pure index honest if it
    /// somehow does).
    pub fn put_approval(&mut self, request: ApprovalRequest) {
        let hash = request.plan_hash;
        let id = request.id;
        let pending = request.status == ApprovalStatus::Pending;
        match self.approvals_by_hash.get(&hash).copied() {
            Some(cur) if cur == id => {
                if !pending {
                    self.approvals_by_hash.remove(&hash);
                }
            }
            Some(cur) => {
                // Keep the incumbent unless it is no longer live.
                let incumbent_live = self
                    .approvals
                    .get(&cur)
                    .is_some_and(|r| r.status == ApprovalStatus::Pending);
                if !incumbent_live && pending {
                    self.approvals_by_hash.insert(hash, id);
                }
            }
            None => {
                if pending {
                    self.approvals_by_hash.insert(hash, id);
                }
            }
        }
        self.approvals.insert(id, request);
    }
    /// Take hold `id` out of the indexes of who has it, as it was written.
    fn unindex_hold(&mut self, id: HoldId) {
        let Some(old) = self.holds.get(&id) else {
            return;
        };
        let sides = std::iter::once(&old.placed_by).chain(&old.beneficiary);
        self.by_principal
            .holds
            .remove(sides, !old.status.is_held(), id);
        if let Some(ids) = self.by_principal.held.get_mut(&old.account) {
            ids.remove(&id);
            if ids.is_empty() {
                self.by_principal.held.remove(&old.account);
            }
        }
        if let HoldPurpose::Escrow { contract } = old.purpose
            && let Some(ids) = self
                .by_principal
                .escrow_holds_by_contract
                .get_mut(&contract)
        {
            ids.remove(&id);
            if ids.is_empty() {
                self.by_principal.escrow_holds_by_contract.remove(&contract);
            }
        }
    }
    /// Insert/replace a hold, keeping the indexes coherent.
    pub fn put_hold(&mut self, hold: Hold) {
        self.unindex_hold(hold.id);
        let sides = std::iter::once(&hold.placed_by).chain(&hold.beneficiary);
        self.by_principal
            .holds
            .insert(sides, !hold.status.is_held(), hold.id);
        if hold.status.is_held() {
            let held = self.by_principal.held.entry(hold.account);
            held.or_default().insert(hold.id);
        }
        if let HoldPurpose::Escrow { contract } = hold.purpose {
            self.by_principal
                .escrow_holds_by_contract
                .entry(contract)
                .or_default()
                .insert(hold.id);
        }
        self.unindex_reservation(hold.id);
        if hold.status == HoldStatus::Held
            && let HoldPurpose::Reservation { kind, .. } = &hold.purpose
        {
            self.held_reservations_by_kind
                .entry(kind.clone())
                .or_default()
                .insert(hold.id);
        }
        if let Some(prev) = self.holds.get(&hold.id)
            && prev.account != hold.account
            && let Some(set) = self.holds_by_account.get_mut(&prev.account)
        {
            set.remove(&hold.id);
            if set.is_empty() {
                self.holds_by_account.remove(&prev.account);
            }
        }
        self.holds_by_account
            .entry(hold.account)
            .or_default()
            .insert(hold.id);
        self.holds.insert(hold.id, hold);
    }
    fn unindex_reservation(&mut self, id: HoldId) {
        if let Some(Hold {
            purpose: HoldPurpose::Reservation { kind, .. },
            ..
        }) = self.holds.get(&id)
            && let Some(ids) = self.held_reservations_by_kind.get_mut(kind)
        {
            ids.remove(&id);
            if ids.is_empty() {
                self.held_reservations_by_kind.remove(kind);
            }
        }
    }
    /// Drop a **terminal** hold from the projection (the sweep's GC, §4.3 step 4).
    /// Its whole history stays in the journal forever; only the read-side record and
    /// its `hold:{id}` doc go. The allocator floor is journal-derived precisely so a
    /// collected id can never be re-minted (D-E4-1).
    pub(crate) fn remove_hold(&mut self, id: HoldId) {
        self.unindex_hold(id);
        self.unindex_reservation(id);
        if let Some(prev) = self.holds.remove(&id)
            && let Some(set) = self.holds_by_account.get_mut(&prev.account)
        {
            set.remove(&id);
            if set.is_empty() {
                self.holds_by_account.remove(&prev.account);
            }
        }
    }
    /// Drop a garbage-collected `Draft` contract (the sweep's GC, §4.3 step 4). Its
    /// custody locks go with it — a draft holds none, because a lock exists only
    /// while a contract is `Active`/`ReadyToSettle`. The allocator floor comes from
    /// `meta`'s high-water mark, which every mint persists, so a collected id can
    /// never be re-minted.
    pub(crate) fn remove_contract(&mut self, id: ContractId) {
        self.contract_locks.retain(|_, c| *c != id);
        self.live_contracts.remove(&id);
        self.by_principal
            .zero_history_terminal_contracts
            .remove(&id);
        self.contract_creators.remove(&id);
        self.filed_salvage_claims.remove(&id);
        if let Some(old) = self.contracts.remove(&id) {
            self.unindex_parties(&old);
        }
    }
    /// Take `contract` out of the party index, as it was written.
    fn unindex_parties(&mut self, contract: &EconomicContract) {
        self.by_principal.contracts.remove(
            &contract.consent.parties,
            contract.state.is_terminal(),
            contract.id,
        );
    }
    /// Drop a dead approval request (the sweep's GC — the same rule boot applies).
    pub(crate) fn remove_approval(&mut self, id: ApprovalRequestId) {
        if let Some(prev) = self.approvals.remove(&id)
            && self.approvals_by_hash.get(&prev.plan_hash) == Some(&id)
        {
            self.approvals_by_hash.remove(&prev.plan_hash);
        }
    }
    /// Insert/replace a cadence clock.
    pub fn put_cadence(&mut self, cadence: CadenceClock) {
        self.cadences.insert(cadence.id, cadence);
    }
    /// Bounded product reverse audit without walking unrelated obligations.
    pub fn service_obligations(&self, namespace: &str) -> impl Iterator<Item = &Obligation> {
        self.service_obligations_by_owner
            .get(namespace)
            .into_iter()
            .flat_map(|ids| ids.iter())
            .filter_map(|id| self.obligations.get(id))
    }
    /// Insert/replace an obligation.
    pub fn put_obligation(&mut self, obligation: Obligation) {
        let finished = |of: &Obligation| {
            matches!(
                of.status,
                ObligationStatus::Satisfied | ObligationStatus::Cancelled
            )
        };
        if let Some(old) = self.obligations.get(&obligation.id) {
            let sides = [&old.debtor, &old.creditor];
            self.by_principal
                .obligations
                .remove(sides, finished(old), old.id);
            if let crate::ObligationCause::Contract(contract) = old.cause
                && let Some(ids) = self.by_principal.obligations_by_contract.get_mut(&contract)
            {
                ids.remove(&old.id);
                if ids.is_empty() {
                    self.by_principal.obligations_by_contract.remove(&contract);
                }
            }
        }
        let sides = [&obligation.debtor, &obligation.creditor];
        self.by_principal
            .obligations
            .insert(sides, finished(&obligation), obligation.id);
        if let crate::ObligationCause::Contract(contract) = obligation.cause {
            self.by_principal
                .obligations_by_contract
                .entry(contract)
                .or_default()
                .insert(obligation.id);
        }
        if let Some(old) = self.obligations.get(&obligation.id)
            && let crate::ObligationCause::Ruleset { namespace } = &old.cause
            && let Some(ids) = self.service_obligations_by_owner.get_mut(namespace)
        {
            ids.remove(&old.id);
            if ids.is_empty() {
                self.service_obligations_by_owner.remove(namespace);
            }
        }
        if let Some(terms) = &obligation.service_terms
            && let crate::ObligationCause::Ruleset { namespace } = &obligation.cause
            && (!matches!(
                obligation.status,
                crate::ObligationStatus::Cancelled | crate::ObligationStatus::Satisfied
            ) || terms.cured_misses < obligation.missed_total)
        {
            self.service_obligations_by_owner
                .entry(namespace.clone())
                .or_default()
                .insert(obligation.id);
        }
        self.obligations.insert(obligation.id, obligation);
    }
    /// Insert/replace a contract, re-deriving its custody locks.
    ///
    /// A contract holds `(object, vault)` only while it is `Active` or
    /// `ReadyToSettle`; every other state (including `Disputed`, whose escrow is
    /// frozen but whose deposits are not the economy's to strand forever) releases
    /// the lock, so a terminal contract can never trap someone's property.
    pub fn put_contract(&mut self, contract: EconomicContract) {
        if let Some(old) = self.contracts.remove(&contract.id) {
            self.unindex_parties(&old);
        }
        self.contract_locks.retain(|_, c| *c != contract.id);
        if matches!(
            contract.state,
            ContractState::Active | ContractState::ReadyToSettle
        ) {
            for condition in &contract.consent.conditions {
                if let TypedCondition::DepositInto { object, vault } = condition {
                    self.contract_locks.insert((*object, *vault), contract.id);
                }
            }
        }
        let needs_sweep = !contract.state.is_terminal()
            || contract.pending.is_some()
            || (matches!(contract.state, ContractState::Settled { .. })
                && contract.canon_published.is_none()
                && contract.consent.visibility.is_public());
        if needs_sweep {
            self.live_contracts.insert(contract.id);
        } else {
            self.live_contracts.remove(&contract.id);
        }
        if is_zero_history_terminal_candidate(&contract) {
            self.by_principal
                .zero_history_terminal_contracts
                .insert(contract.id);
        } else {
            self.by_principal
                .zero_history_terminal_contracts
                .remove(&contract.id);
        }
        self.by_principal.contracts.insert(
            &contract.consent.parties,
            contract.state.is_terminal(),
            contract.id,
        );
        self.contracts.insert(contract.id, contract);
    }
    /// Mutable access to an account (used by `apply` to fold a delta).
    pub(crate) fn account_mut(&mut self, id: AccountId) -> Option<&mut Account> {
        self.accounts.get_mut(&id)
    }
    /// Mutable access to an asset — **doc-authority fields only** (the `frozen`
    /// latch; the recovery backstop and boot liveness pass). Journal-authority
    /// fields move only through [`crate::apply`]; changing `title_owner` here would
    /// desync the owner index.
    pub(crate) fn asset_mut(&mut self, object: ObjId) -> Option<&mut EconomicAsset> {
        self.assets.get_mut(&object)
    }
    /// Mutable access to a vault — **`status`/`revision` only** (staff freeze/close
    /// and the recovery backstop); re-binding a backing must go through
    /// [`EconomySnapshot::put_vault`] so the index stays coherent.
    pub(crate) fn vault_mut(&mut self, id: VaultId) -> Option<&mut Vault> {
        self.vaults.get_mut(&id)
    }
    /// Mark an approval request consumed by a transaction, dropping it from the live
    /// by-hash index (used by `apply`).
    pub(crate) fn consume_approval(&mut self, id: ApprovalRequestId, transaction: TransactionId) {
        if let Some(r) = self.approvals.get_mut(&id) {
            r.status = ApprovalStatus::Consumed { transaction };
            r.revision += 1;
            let hash = r.plan_hash;
            if self.approvals_by_hash.get(&hash) == Some(&id) {
                self.approvals_by_hash.remove(&hash);
            }
        }
    }
}

#[cfg(test)]
mod hold_index_tests {
    use super::*;
    use crate::amount::Amount;

    /// **Whoever has a hold finds it, and an ended one no longer**: by its account, and as the one who
    /// placed it or is to have it. A hold that is replaced leaves no trace of what it was.
    #[test]
    fn a_standing_hold_is_found_by_its_account_and_by_both_sides() {
        let [payer, payee, other] = [7, 9, 11].map(|id| PrincipalId::Object(ObjId(id)));
        let hold = |id: u64, to: Option<&PrincipalId>, status: HoldStatus| Hold {
            id: HoldId(id),
            account: AccountId(1),
            amount: Amount::from_minor(5),
            beneficiary: to.cloned(),
            purpose: HoldPurpose::Manual {
                reason: SmolStr::new("rent"),
            },
            placed_by: payer.clone(),
            holder: IdempotencyKey::new("test", id.to_string()),
            expires: None,
            status,
            last_journal_seq: 0,
            revision: 1,
        };
        let mut snapshot = EconomySnapshot::new();
        snapshot.put_hold(hold(1, Some(&payee), HoldStatus::Held));
        snapshot.put_hold(hold(2, None, HoldStatus::Held));
        let found = |snapshot: &EconomySnapshot| {
            let ids = |holds: Vec<&Hold>| holds.iter().map(|h| h.id.0).collect::<Vec<_>>();
            let of = |party| ids(snapshot.standing_holds_for(party).collect());
            (
                ids(snapshot.standing_holds_on(AccountId(1)).collect()),
                of(&payer),
                of(&payee),
                of(&other),
            )
        };
        assert_eq!(found(&snapshot), (vec![1, 2], vec![1, 2], vec![1], vec![]));
        assert_eq!(snapshot.active_holds_on(AccountId(1)), 2);
        snapshot.put_hold(hold(1, Some(&other), HoldStatus::Held));
        assert_eq!(found(&snapshot), (vec![1, 2], vec![1, 2], vec![], vec![1]));
        snapshot.put_hold(hold(1, Some(&other), HoldStatus::Released));
        assert_eq!(found(&snapshot), (vec![2], vec![2], vec![], vec![]));
        assert_eq!(snapshot.active_holds_on(AccountId(1)), 1);
        snapshot.remove_hold(HoldId(1));
        snapshot.remove_hold(HoldId(2));
        assert_eq!(snapshot, EconomySnapshot::new());
    }
}

#[cfg(test)]
mod owner_page_tests {
    use super::*;

    fn asset(object: u32, owner: ObjId) -> EconomicAsset {
        EconomicAsset {
            object: ObjId(object),
            title_owner: PrincipalId::Object(owner),
            scope: None,
            assignment: None,
            maintenance_account: None,
            catalog: None,
            encumbrances: vec![],
            acquisition: None,
            lifecycle: AssetLifecycle::Active,
            last_journal_seq: 0,
            revision: 1,
            stolen: None,
            frozen: false,
            frozen_reason: None,
        }
    }

    /// An asset is found by its owner and by whoever has it assigned, until it changes hands, is taken
    /// back or is written off.
    #[test]
    fn an_asset_is_found_by_its_owner_and_by_whoever_has_it_assigned() {
        let [owner, mate, heir] = [7, 9, 11].map(ObjId);
        let lent = |to| crate::record::AssetAssignment {
            assigned_to: PrincipalId::Object(to),
            purpose: SmolStr::default(),
            valid_until: None,
        };
        let mut snapshot = EconomySnapshot::new();
        snapshot.put_asset(asset(20, owner));
        let mut put = |change: &dyn Fn(&mut EconomicAsset)| {
            let mut lamp = asset(10, owner);
            change(&mut lamp);
            snapshot.put_asset(lamp);
            [owner, mate, heir].map(|who| {
                let who = PrincipalId::Object(who);
                let found = snapshot.assets_with(&who);
                found.map(|asset| asset.object.0).collect::<Vec<_>>()
            })
        };
        assert_eq!(put(&|_| {}), [vec![10, 20], vec![], vec![]]);
        assert_eq!(
            put(&|lamp| lamp.assignment = Some(lent(mate))),
            [vec![10, 20], vec![10], vec![]]
        );
        assert_eq!(
            put(&|lamp| lamp.assignment = Some(lent(heir))),
            [vec![10, 20], vec![], vec![10]]
        );
        assert_eq!(
            put(&|lamp| lamp.title_owner = PrincipalId::Object(heir)),
            [vec![20], vec![], vec![10]]
        );
        let gone = AssetLifecycle::WrittenOff;
        assert_eq!(
            put(&|lamp| {
                lamp.assignment = Some(lent(mate));
                lamp.lifecycle = gone;
            }),
            [vec![20], vec![], vec![]]
        );
        let owner = PrincipalId::Object(owner);
        assert_eq!(snapshot.assets_of(&owner).count(), 2, "its record is kept");
    }

    #[test]
    fn owned_asset_pages_seek_exclusively_and_follow_current_title_index() {
        let first = ObjId(7);
        let second = ObjId(9);
        let mut snapshot = EconomySnapshot::new();
        for (object, owner) in [
            (50, first),
            (40, second),
            (10, first),
            (30, first),
            (20, second),
        ] {
            snapshot.put_asset(asset(object, owner));
        }
        let page = |snapshot: &EconomySnapshot, owner, after, limit| {
            snapshot
                .assets_of_after(&PrincipalId::Object(owner), after, limit)
                .map(|asset| asset.object)
                .collect::<Vec<_>>()
        };
        assert_eq!(page(&snapshot, first, None, 2), vec![ObjId(10), ObjId(30)]);
        assert_eq!(page(&snapshot, first, Some(ObjId(10)), 1), vec![ObjId(30)]);
        assert_eq!(
            page(&snapshot, first, Some(ObjId(20)), 2),
            vec![ObjId(30), ObjId(50)]
        );
        assert!(page(&snapshot, first, Some(ObjId(50)), 2).is_empty());
        assert!(page(&snapshot, first, None, 0).is_empty());
        assert!(page(&snapshot, ObjId(99), None, 2).is_empty());
        snapshot.put_asset(asset(30, second));
        assert_eq!(page(&snapshot, first, Some(ObjId(10)), 2), vec![ObjId(50)]);
        assert_eq!(
            page(&snapshot, second, Some(ObjId(20)), 2),
            vec![ObjId(30), ObjId(40)]
        );
    }
}
