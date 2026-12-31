//! `mush-economy` (E2a) — the pure accountable-value engine.
//!
//! This crate is **world-free**: checked money amounts, the instrument/account/
//! journal record model, the authoritative [`EconomySnapshot`], the pure
//! plan/[`validate`]/[`apply`] posting engine over the nine §7.1 invariants, the
//! canonical [`plan_hash`], and the idempotent reversal builder — all unit-tested on
//! hand-built state, exactly the shipped M32/E1a pure-library shape. The
//! `EconomyModule` that attaches this to the world (the journal on the E0 `Ledger`,
//! the full-bundle `WriteBatch`, the durable money ack-gate, directional boot
//! self-heal) is **E2b**.
//!
//! ## Design spine (reviewed)
//!
//! - **The journal is the sole authority.** Balances, the idempotency index, the
//!   allocators, and the txid index are all projections re-derived from the journal
//!   at boot; a projection that merely lags self-heals, and only real drift / a lost
//!   tail / an unreplayable journal freezes (E2b).
//! - **Money arithmetic is checked, always.** [`Amount`] has no `Add`/`Sub`/`Neg` —
//!   only `checked_*` (R-R3). Validation sums in `i128`; a posted line and projected
//!   balance must fit `i64`.
//! - **Validate is total; apply is infallible.** [`validate`] proves the nine
//!   invariants + per-instrument zero-sum + credit policy + boundedness caps against
//!   one immutable snapshot; [`apply`] then folds the projections without failing.
//! - **`plan_hash` is a deterministic function of the plan alone** — sorted lines,
//!   excluding concurrency metadata — so a retry rebuilt against a re-fetched
//!   snapshot still matches (R-B3).
//! - **Reversal is idempotent + at-most-once** — a deterministic `econ.reverse/{id}`
//!   key plus a `reverses`/`is_reversed` guard (R-B4).
//! - **Authorization is injected + live.** The [`AuthEval`] seam keeps this crate
//!   independent of the org module and is re-evaluated at every post (R-D4).
//!
//! ## E3a — assets, vaults, approvals (still pure)
//!
//! A transaction now carries **money and/or title and custody** in one durable
//! bundle: [`AssetOp`]/[`CustodyOp`] in the plan, [`AssetEffect`]/[`CustodyEffect`]
//! in the journal entry, [`EconomicAsset`]/[`Vault`]/[`ApprovalRequest`] in the
//! snapshot, and invariants 10–22 in [`validate`]. Three spine points:
//!
//! - **Effects are journal authority** (D-E3-1): each [`AssetEffect`] carries the
//!   full post-state, so replay rebuilds title from the journal alone and a dropped
//!   `asset:{obj}` doc can never desync title from the money that bought it. The
//!   `frozen` latch is doc authority, never inside an effect — the `Account.status`
//!   split.
//! - **Approvals are re-derived, never stored as "satisfied"** (D-E3-2): a request
//!   binds the [`plan_hash`], and every recorded approver is re-qualified LIVE
//!   through [`AuthEval::authorize_approver`] at post time.
//! - **Both sides of a title transfer need authority** (D-E3-12): title carries
//!   liabilities that a money credit does not, so receiving is not free.
//!
//! The world-attached half (persistence, boot heal, the custody providers, the
//! commands, the approval workflow) is E3b.
//!
//! ## E3b2 — org wallets, approvals, and the disclosure boundary
//!
//! The live authorization half. Four spine points, all of them about failing
//! **closed** where E2 failed open:
//!
//! - **The money rules moved into the bridge** (§4.4). A negative delta on a
//!   `System` faucet needs staff *in `WorldAuth`*, not merely in the command that
//!   happens to build the plan — E2's comment said "gated by the command layer",
//!   which stopped being true the moment `@econ/pay` learned about divisional
//!   wallets. A scoped debit additionally needs the org `Active` and the scope
//!   `Active`; a credit reaches a `Dissolving` org (final settlement) but never a
//!   `Suspended` or `Closed` one.
//! - **Approvals are live, minted, and singular** (§4.6, invariant 17).
//!   [`post`] mints one [`ApprovalRequest`] per plan hash, re-serves it on every
//!   later submission, and consumes it in the same durable bundle as the
//!   transaction; every recorded approver is re-qualified through
//!   [`AuthEval::authorize_approver`] at post time, and the requester never counts.
//! - **Reads are bounded and existence-hiding** (§4.5, D-E3-6). Non-staff may read
//!   what they own or hold a `*.view` capability over; every other refusal renders
//!   as "No such …", so "denied" and "nonexistent" are one message.
//! - **The module refuses shapes it cannot apply atomically.** A prepared plan with
//!   more than one custody effect is refused before any provider runs: custody moves
//!   one provider call at a time, so a refusal on the second would strand the first.

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(clippy::unwrap_used, clippy::panic_in_result_fn)]

// The deny above has no test exemption, so a test or fixture helper that
// returns `Result` checks with `check!`/`check_eq!`/`check_ne!` — its asserts
// as early `Err` returns. Declared before every other module because
// `macro_rules!` is textually scoped.
#[cfg(test)]
#[macro_use]
mod test_checks;

/// One account's fold before-image: its id, running balance, last touching
/// transaction and touch count, as the managed install paths restore them.
pub(crate) type AccountBeforeImage = (AccountId, Option<i128>, Option<u64>, Option<u64>);

// E2a — the pure library.
mod amount;
pub mod bay_refit;
pub mod core_integration;
pub mod core_refit;
mod engine;
mod hash;
pub mod holder;
mod ids;
pub mod managed_charter_transfer;
pub mod managed_coverage;
pub mod managed_entitlement;
pub mod managed_house_purchase;
pub mod managed_house_renewal;
pub mod managed_paid_resale;
pub mod managed_purchase;
pub mod managed_renewal;
mod managed_title;
pub use managed_title::CoreProvenanceNote;
mod plan;
mod record;
pub(crate) mod refit_twin;
pub mod registry_filing;
pub mod renewal_twin;
mod snapshot;
pub mod unit_authority;

// E4a — clocks, holds, obligations, contracts (still pure).
mod clock;
mod contract;
mod obligation;
mod party_index;
pub use obligation::ServiceTerms;

// E4b1 — the graded escalation ladder and the one economy sweep tick.
mod escalation;
mod sweep;

// E4b2 — contracts live: the `@contract/*` surface and the settlement/unwind
// machinery the sweep shares with it.
mod contract_live;

// E4c — the seams that connect the economy to the rest of the world: external
// facts, the canon attestation observer, and the post-commit event seam.
mod attest;
mod facts;
mod observer;

// E2b — the world-attached module (the journal on the E0 Ledger, the atomic
// full-bundle post, the strict durable money ack-gate, and directional boot
// self-heal). E3b1 adds the custody seam, asset/vault persistence + boot, the
// destroy gate, and the `@asset`/`@vault` surface.
mod api;
pub mod bloom;
mod boot;
pub mod census;
pub mod checkpoint;
mod commands;
mod config;
mod custody;
mod declared;
pub mod fold;
mod gates;
pub mod keys;
mod module;
mod notice;
mod render;

pub use amount::{Amount, MAX_SCALE};
pub use engine::{
    APPROVAL_GC_AFTER_SECS, APPROVAL_TTL_SECS, AllowAll, AuthEval, CAPABILITIES, CustodyEval,
    ESCALATION_RENOTIFY_SECS, ESCALATION_WINDOW_SECS, FactEval, HOLD_GC_AFTER_SECS, KeyGate,
    KeyVerdict, MAX_ACTIVE_HOLDS_PER_ACCOUNT, MAX_APPROVERS_PER_REQUEST, MAX_ASSET_OPS_PER_PLAN,
    MAX_CUSTODY_OPS_PER_PLAN, MAX_DESCRIPTION_BYTES, MAX_ENCUMBRANCES_PER_ASSET, MAX_ENTRY_BYTES,
    MAX_HOLD_EXPIRIES_PER_SWEEP, MAX_HOLD_OPS_PER_PLAN, MAX_LINES_PER_TX, MAX_MEMO_BYTES,
    MAX_OBLIGATIONS_PER_SWEEP, MAX_PENDING_PER_ACCOUNT, MAX_PENDING_PER_REQUESTER,
    MAX_POSTS_PER_SWEEP, MAX_REASON_BYTES, MapOnlyKeys, NoCustody, NoFacts, ValidateEnv, apply,
    plan_reversal, validate,
};
pub use hash::{PLAN_HASH_DOMAIN, plan_hash};
pub use holder::Holder;
pub use ids::{
    AccountId, ApprovalRequestId, CadenceId, ContractId, EscalationId, HoldId, InstrumentId,
    ObligationId, TransactionId, VaultId,
};
pub use plan::{
    AccountRevision, ApprovalNeed, AssetOp, AssetRevision, CustodyOp, EconomyError, EconomyPlan,
    HoldOp, HoldRevision, NamedResource, PlanResult, Prepared, RequestedLine,
};
pub use record::{
    Account, AccountStatus, AcquisitionRecord, Approval, ApprovalDebit, ApprovalPayee,
    ApprovalRequest, ApprovalRule, ApprovalStatus, ApprovalWindow, AssetAssignment, AssetEffect,
    AssetEffectKind, AssetLifecycle, CatalogRef, CausalRef, ContractStateKind, CreditPolicy,
    CustodyDirection, CustodyEffect, CustodyRef, Decision, EconomicAsset, EconomicCause,
    EconomicEvent, EconomicTransaction, EconomicVisibility, Encumbrance, ExternalRef, Hold,
    HoldEffect, HoldEffectKind, HoldPurpose, HoldStatus, IdempotencyKey, IdempotencyRecord,
    InstrumentDef, InstrumentDisplay, InstrumentKind, InstrumentStatus, JournalLine,
    MAX_APPROVAL_WINDOW_SECS, MAX_AUDIENCE, MAX_EXTERNAL_REF_FIELD_BYTES,
    MAX_EXTERNAL_REF_ID_BYTES, MAX_SYMBOL_BYTES, NegativePolicy, ObligationStatusKind,
    StolenReport, StolenVisibility, SymbolPosition, Vault, VaultStatus, Verdict, object_principal,
};
pub use render::{render_amount, render_amount_on};
// E6b: the new economy seams and types the ruleset half calls.
pub use attest::{
    CanonEvidence, CanonEvidenceSeam, CanonRecord, MAX_CANON_RECORDS_PER_SOURCE,
    MAX_CANON_SOURCE_LOOKUPS,
};
pub use bloom::ScalableBloom;
pub use checkpoint::{
    CHECKPOINT_FORMAT, CheckpointMeta, DEFAULT_CHECKPOINT_EVERY_ENTRIES, is_checkpoint_key,
};
pub use contract::{
    DepositReturn, DisputeGuard, MAX_HOME_VAULT_VISIT, PartyCap, PartyCapSource, deposit_returns,
    owner_home, principal_token,
};
pub use contract_live::accept_contract_as;
// Doc 48 cut EX.1a (Q-48-50): standing acceptance, a listing's or bid's poster accepting
// in advance within the listing's own terms.
pub use contract::StandingAcceptance;
pub use contract_live::{StandingAccepted, accept_contract_standing};
pub use fold::FoldState;
pub use keys::{IDEM_PREFIX, IdemDoc, idem_key, is_idem_key};
pub use module::{
    ColdKey, DEFAULT_IDEMPOTENCY_WINDOW_MAX, DEFAULT_IDEMPOTENCY_WINDOW_SECS, KeyMode,
};
pub use module::{
    DEFAULT_TX_TAIL_MAX, EXTERNAL_ORG_OFFER_WINDOW_SECS, MAX_CANON_ENTITIES,
    MAX_EXTERNAL_ORG_OFFERS_PER_WINDOW, MAX_PARTY_CAPS, MAX_REFUSAL_ACTORS, MAX_REFUSAL_ROWS,
    PartyCapTable, PendingEconomyRead, PendingEconomyReadKind, RefusalTally, ReplayStats, TxRef,
};
pub use party_index::PartyIndex;
pub use snapshot::EconomySnapshot;

// E6a step 1 (DL-04) — the notice queue and the "who is told" predicates a server
// observer delivers an organization's notices through.
pub use notice::{
    MAX_NOTICE_BYTES, MAX_NOTICE_DELIVERIES_PER_SWEEP, MAX_NOTICE_HOLDERS, MAX_PENDING_NOTICES,
    PendingNotice, acts_for, acts_for_by_right, deliver_notice, deliver_notice_for, notice_key,
    principal_holders, queue_notice,
};

// E4a — clocks, holds, obligations, contracts.
pub use clock::{
    CADENCE_GENERATION_INITIAL, CADENCE_SCHEMA_DECLARED, CADENCE_SCHEMA_LEGACY, CadenceClock,
    CadenceSource, Clocks, DEFAULT_CATCH_UP, EconomicClock, EconomicDeadline, EconomicSchedule,
    MAX_CATCH_UP_CAP, SWEEP_GAP_DOWNTIME_SECS, SWEEP_PERIOD_SECS, advance, advance_cadence,
    advance_cadence_manual, cadence_elapsed, due_periods, reanchor,
};
pub use contract::{
    Acceptance, Attestation, AttestorRef, AttestorSet, CONSENT_DOMAIN_CAMPAIGN_OPERATION,
    CONSENT_DOMAIN_CAMPAIGN_SEAT, CONSENT_DOMAIN_CONTRACT, CanonOutcomeKinds, ConsentSurface,
    Consideration, ContractAuth, ContractError, ContractPurpose, ContractRoles, ContractState,
    ContractTerms, DISPUTE_TTL_SECS, DRAFT_TTL_SECS, Deliverable, DepositRecord, EconomicContract,
    EvidenceKind, ExpenseTreatment, Expiry, MAX_AGREEMENTS, MAX_AMENDMENTS, MAX_CONDITIONS,
    MAX_CONTRACT_NAME_BYTES, MAX_DELIVERABLES, MAX_DEPOSITS, MAX_LIVE_CONTRACTS_PER_PARTY,
    MAX_OPEN_CONTRACTS_PER_ISSUER, MAX_ORG_PARTIES_PER_CONTRACT, MAX_OUTCOME_NAME_BYTES,
    MAX_OUTCOMES, MAX_PARTIES, MAX_RETAINED_CANCELLED_DRAFTS,
    MAX_RETAINED_CANCELLED_DRAFTS_PER_ISSUER, MAX_SETTLE_ATTEMPTS, MAX_SHARES,
    MAX_UNACCEPTED_CONTRACTS_PER_EXTERNAL_ORG, MAX_UNCONSENTED_ORG_PARTIES,
    MIN_LEASE_OBLIGATION_EVERY_SECS, MIN_PLAYER_OBLIGATION_EVERY_SECS, ObligationTemplate,
    OutcomeTerms, PERMILLE, PartyAgreement, PayoutShare, PendingKind, PendingTerminal,
    QualifyingEscrow, Readiness, Resolution, STALE_CONTRACT_AGE_SECS, Share, TypedCondition,
    activate_key, activation_asset_ops, apply_outcome, apply_split, canon_set_accepts,
    canonical_visibility, check_offerable, check_structure, condition_holds, conditions_met,
    consent_digest, consent_hash, contract_encumbrance, contract_op_key, forfeit_key, forfeit_plan,
    is_lease_shaped, outcome_conditions, party_escrow_backed, principal_key, qualifying_claims,
    qualifying_escrow, readiness, refund_key, refund_plan, refund_plan_except, release_asset_ops,
    resolve_outcome, reverify, settle_key, settlement_plan, stamp_observed,
};
pub use obligation::{
    DEFAULT_GRACE_PERIODS, ForgiveCause, GracePolicy, MAX_GRACE_PERIODS, MAX_OBLIGATION_HISTORY,
    MAX_SUSPENSION_KEY_BYTES, Obligation, ObligationCause, ObligationError, ObligationEvent,
    ObligationStatus, SettleOutcome, SuspendReason, SuspensionKey, SweepIntent,
    advance as advance_obligation, classify_forgiveness, due_now, forgive, forgive_all, hold,
    obligation_key, plan_sweep, release,
};

// E4b1 verify fold (M1) — the ruleset's configurable limits. SP1 (D-LBK-7) — the
// declared cadences and their composition-frozen clock provider.
pub use config::{
    DEFAULT_MINT_OBLIGATION_CAP_MAJOR, DeclaredCadence, DeclaredCadenceClock, DeclaredCadenceError,
    EconomyConfig, InstrumentCaps, MAX_DECLARED_CADENCES, declared_cadence_clock_id,
};
pub use declared::{DeclaredCadenceProvider, cadence_by_name};

// E4b1 — the ladder + the sweep.
pub use escalation::{
    ESCALATION_GC_AFTER_SECS, Escalation, EscalationKind, EscalationSubject, MAX_BOOT_ESCALATIONS,
    MAX_ESCALATION_CONTEXT_BYTES, MAX_RECOMMENDED_COMMANDS, escalation_key,
};
pub use sweep::{FAST_SETTLE_TAG, SWEEP_TAG, notify_fact_changed, request_fast_settle};

// E4b2 — contracts live. E5b adds the lease seam a layered module offers under;
// E6a step 1 adds the programmatic offer/accept/amend seams a ruleset runs a board on.
pub use contract_live::{
    AcceptOutcome, AmendOutcome, AmendReoffer, ConsiderationSpec, ContractAmendment, ContractSpec,
    LeaseEnd, LeaseKey, LeaseSpec, accept_contract, amend_contract, cancel_contract,
    contract_notice, decide_next_key, deliver_settled, end_lease, may_offer_contract,
    may_place_escrow, may_view_contract, offer_contract, offer_lease, pause_real_time_deadlines,
    refuse_contract, refuse_contract_offer, resume_real_time_deadlines, stands_in_contract,
};
// Doc 36 cut GC.6 (Q-36-24, Q-36-27): the salvage claim, an E4b2 contract with a `RealUtc`
// contest window, and the registry's award of an uncontested claim's title.
pub use contract_live::{
    MAX_SALVAGE_CLAIM_WINDOW_SECS, SALVAGE_CLAIM_WINDOW_SECS, SalvageClaimSpec,
    award_salvage_title, close_salvage_claim, file_salvage_claim, live_salvage_claim,
    salvage_claim_hull, salvage_claim_window,
};
// Doc 41 cut RS.5 (Q-41-8): the retrieval contract, posted by a hull's title holder and
// accepted by whoever takes the job.
pub use contract_live::{
    JOB_BOND_ABOVE_MINOR, JOB_BOND_PERMILLE, JobShape, JoinTerms, MAX_LIVE_JOBS_PER_PRINCIPAL,
    RetrievalSpec, accept_retrieval, cancel_retrieval, job_acceptor, job_bond, job_shape, join_job,
    may_join_job, post_retrieval, retrieval_acceptor, retrieval_contract_hull,
};
// Doc 48 cut EX.6: a job with no object (a haul, an escort).
pub use contract_live::{JobSpec, cancel_job, lapse_job, post_job};

// E4c — facts, events, evidence.
pub use attest::{MAX_CANON_CONTRACTS_VISITED, MAX_OBSERVER_SETTLEMENTS_PER_EVENT};
pub use facts::scoped::{ContractFactScope, FactPurpose, ScopedFactContext, contract_fact};
pub use facts::{FactProvider, FactState, FactTable, WorldFacts, has_fact_provider};
pub use module::CANON_TAIL;
pub use observer::{EconomyObserver, MAX_OBSERVER_DEPTH, ObserverTable, Written, observer_depth};
pub use sweep::MAX_REPUBLISH_PER_SWEEP;

// E2b/E3b1 public surface.
// Doc 48 cut EX.4 (Q-48-54): the player-owed obligation class.
pub use api::{
    ARREARS_DUE_IC_SECS, create_player_obligation, is_staff as is_staff_actor,
    player_obligations_of, reprice_player_obligation,
};
pub use api::{
    CadenceError, DebtCause, ENGINE_OWNED_RESERVATIONS, MAX_CADENCE_NAME_BYTES, MAX_CADENCES,
    META_KEY, ObligationSpec, PostOutcome, SanctionSpec, account_key, acknowledge_escalation,
    approval_key, asset_key, cadence_key, cancel_obligation, capture_engine_reservation_part,
    contract_key, create_cadence, create_debt, create_debt_due, create_obligation,
    create_sanction_obligation, create_service_obligation, create_system_obligation, create_vault,
    cure_service_obligation, debts_of, debts_of_with, hold_key, idempotency_resolved,
    instrument_key, is_engine_owned_reservation, issue_title, mark_canon_published, may_place_hold,
    obligation_key as obligation_doc_key, open_account, open_escalation, pay_debt,
    pay_sanction_debt, post, post_capability, register_instrument, rehome_vault, reinstate_debt,
    reinstate_obligation, reinstate_sanction_debt, reservation_words, resolve_idempotency,
    resume_obligation, reverse, set_account_approval, set_account_status, set_asset_frozen,
    set_economy_frozen, set_system_obligation, set_vault_status, settle_engine_reservation,
    suspend_obligation, vault_key,
};
pub use commands::{
    ASSET_PAGE_VISIT, may_view_account, may_view_account_by_right, may_view_asset, may_view_claims,
    may_view_hold, may_view_obligation, may_view_vault, may_view_vault_by_right,
    views_asset_by_right, views_vault_by_right, visible_encumbrances,
};
pub use obligation::{Arrears, PLAYER_OWED_MIN_GRACE};
// E6a step 1 (E5b-D36/D37): the parsing and existence-hiding helpers a ruleset
// layered on the economy needs, exported so it never keeps a third copy.
// E6b (B1): one masking renderer — `render_account` plus the history collapse
// helper on the same predicate, and the named org-listing wrapper.
pub use commands::{
    MASKED_ACCOUNTS, MAX_CATALOG_PART_BYTES, deposit_into_vault, is_hidden, mask_account,
    may_list_org, may_view_stolen_report, money, money_on, note_refusal, parse_account,
    parse_amount, parse_catalog, parse_opts, parse_principal, refuse, refuse_named, render_account,
    render_account_entry, render_org_listed, render_principal, resolve_org_visible,
};
pub use custody::{
    ContainerProvider, CustodyError, CustodyProvider, CustodyTable, EndpointState, VaultUse,
    endpoint_state, live_takeable_vaults, may_take_from_vault,
};
pub use gates::{
    Asks, AssetAct, ContractAct, HoldAct, ObligationAct, approval_counts, condition_text,
    contract_party_of, contract_party_word, hides_why_it_is_held, may_act_on_asset,
    may_act_on_contract, may_act_on_hold, may_act_on_obligation, may_close_vault, may_decide,
    may_decide_by_right, may_deposit, may_know_org, may_put_in, may_spend_from,
    may_view_hold_by_right, may_withdraw, vault_contents,
};
pub use module::{
    CHECKPOINT_REVIEW_ENTRIES, CHECKPOINT_REVIEW_SECS, EconomyModule, EconomyScopeUse,
    EconomyStore, JOURNAL_LOG, MAX_WINDOW_ENTRIES, NS, WindowTail,
};

#[cfg(test)]
mod help_figures;
