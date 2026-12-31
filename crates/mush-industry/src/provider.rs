//! E7c3 B2/B4/B6 — the prepared path, on `crates/ruleset-wod/src/authoritative.rs`'s
//! shape: state family + definition validator + definitions + `reg.action_provider`.
//!
//! # Where legality lives, and why there
//!
//! `prepare_authoritative` receives an `ActionTxn` and **no world**, so a
//! licence account, a vault's status and `acts_for` cannot be read inside a
//! provider. Legality therefore lives where the tree already puts it (cut 2's
//! deviation (d)): [`ActionProvider::project_offer`] publishes the ore bodies
//! this actor may work **right now** as `ProjectedParameterKind::Choice`
//! values, and `Engine::resolve_legal_action` **regenerates and re-validates
//! the offer immediately before preparation**. A licence that expires, a claim
//! that is suspended or a body that depletes between the command and the commit
//! therefore drops out of the regenerated list and the submission is refused.
//! This is not a check that can go stale — it is the same mechanism a station
//! grant uses.
//!
//! It is also the **fog** property: a body the actor may not work never appears
//! in the list at all, so naming one is refused identically whether it exists,
//! is depleted, is claimed by somebody else or has never been surveyed.
//!
//! What the provider *can* see it re-checks anyway: the claim, the run and the
//! deposit are this owner's typed families, and the cycle re-reads all three
//! under **checked revisions** before it writes a thing.
//!
//! # No RNG
//!
//! Nothing in this file draws. Yield is `YieldCurve::at` — a bounded walk over
//! a monotone table with checked integer arithmetic in a fixed order — so two
//! evaluations of one cycle always agree and a replay is a HIT.

use std::collections::BTreeMap;

use mush_core::{
    ActionError, ActionErrorCode, ActionInvocation, ActionPresentation, ActionProvider, ActionTxn,
    AuthoritativeActionOutput, CanonicalHash, CanonicalId, ClockStamp, CommitToken,
    DefinitionDescriptor, DefinitionDigest, DefinitionId, DefinitionKind, DefinitionRef,
    DefinitionValidationContext, DurableSchedule, DurableScheduleDraft, Engine, LegalActionQuery,
    MAX_ACTION_PARAMETER_BYTES, ModError, ObjId, ObjKind, PerceivedRef,
    PrincipalId as CorePrincipalId, Registrar, ReservationId, RevisionSet, RulesValue,
    ScheduleActionAdapter, ScheduleActionDraft, ScheduleAdvance, ScheduleCatchUpOrder,
    ScheduleEvaluation, ScheduleId, ScheduleRestartPolicy, StateFamilyHandle, SubjectKey, World,
};
use mush_economy::{AccountId, ContractId, EconomicVisibility, ExternalRef, VaultId};
use mush_inventory::{EndpointRef, Grade};
use mush_org::PrincipalId;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::families::{
    Cycled, IndustryError, IndustryFamilies, derive_claim_id, derive_deposit_id, marker_id,
};
use crate::record::{
    Accessibility, BandId, ClaimId, ClaimRecord, ClaimSubject, ContestState, CurvePoint,
    Exclusivity, ExtractionRun, FACT_WORKORDER_COMPLETED, MAX_ACCESSIBILITY, MAX_BAND_BYTES,
    MAX_CLAIM_PRIORITY, MAX_CLAIM_TERM_SECS, MAX_CURVE_POINTS, MAX_ORE_RESERVE, MAX_REASON_BYTES,
    MAX_STAFF_CLAIM_TERM_SECS, NS, OreDeposit, OreDepositId, RunState, Transferability, YieldCurve,
};
use crate::workorder::{
    DeliveryTarget, InterruptionCause, PRODUCTION_CADENCE_SECS, PRODUCTION_MAX_CATCH_UP,
    PRODUCTION_UNITS_PER_OCCURRENCE, PinnedRecipe, ProductionJob, ProductionSchedule, RecipeRef,
    WorkOrder, WorkOrderId, WorkOrderMarker, WorkOrderState, derive_work_order_id, wo_holder,
};

/// The eight action ids, and the one outcome schema they share.
pub const ACTION_DEPOSIT_OPEN: &str = "industry_deposit_open";
/// Move a body's accessibility (the attributed campaign event).
pub const ACTION_DEPOSIT_ACCESS: &str = "industry_deposit_access";
/// File a claim.
pub const ACTION_CLAIM_FILE: &str = "industry_claim_file";
/// The record half of a title transfer.
pub const ACTION_CLAIM_MOVE: &str = "industry_claim_move";
/// Move a claim's contest state.
pub const ACTION_CLAIM_CONTEST: &str = "industry_claim_contest";
/// Open an extraction run.
pub const ACTION_EXTRACT_START: &str = "industry_extract_start";
/// Run one extraction cycle.
pub const ACTION_EXTRACT_CYCLE: &str = "industry_extract_cycle";
/// Stop an extraction run.
pub const ACTION_EXTRACT_STOP: &str = "industry_extract_stop";
/// Draft a work order (E7c4).
pub const ACTION_WO_DRAFT: &str = "industry_wo_draft";
/// Submit (acquire + start) a work order (E7c4).
pub const ACTION_WO_SUBMIT: &str = "industry_wo_submit";
/// Advance a work order's production one occurrence (E7c4, the schedule action).
pub const ACTION_WO_ADVANCE: &str = "industry_wo_advance";
/// Deliver (complete) a work order (E7c4).
pub const ACTION_WO_DELIVER: &str = "industry_wo_deliver";
/// Cancel a work order (E7c4).
pub const ACTION_WO_CANCEL: &str = "industry_wo_cancel";
/// Restamp an interrupted work order (E7c4).
pub const ACTION_WO_RESTAMP: &str = "industry_wo_restamp";
/// Doc 20 cut SM.10 (§9, D-20-12): one tenure act a composed
/// [`TenureAuthority`](crate::seams::TenureAuthority) vouches for.
pub const ACTION_CLAIM_TENURE: &str = "industry_claim_tenure";
/// HIGH-33: reclaim an elapsed facility slot reservation (scheduled expiry or
/// authorized facility operator `@wo/reclaim`).
pub const ACTION_WO_RECLAIM: &str = "industry_wo_reclaim";
/// The one durable outcome schema all actions reference.
pub const OUTCOME_ID: &str = "industry_result";

/// Largest ore-body choice list one offer publishes. Well inside K's
/// `MAX_PROJECTED_ACTION_CHOICES` (256).
pub const MAX_DEPOSIT_CHOICES: usize = 64;
/// Maximum encumbered claim-object IDs carried in one `ClaimContest` offer's
/// `CLAIM_CONTEST_PLEDGED` or `CLAIM_CONTEST_DISPUTED` list (P2-MOD-78).
/// Two lists of at most 256 `u32` IDs stay well inside
/// `MAX_PROJECTED_LEGAL_ACTION_BYTES` (64 KiB).
pub const MAX_CONTEST_ENCUMBRANCES: usize = 256;
/// Largest commodity id one parameter may carry.
pub const MAX_COMMODITY_BYTES: usize = 64;
/// Largest facility book one `WoDraft` offer publishes.
pub const MAX_WO_OFFER_FACILITIES: usize = 16;
/// Largest endpoint book one `WoDraft` offer publishes.
pub const MAX_WO_OFFER_ENDPOINTS: usize = 16;
/// Largest account book one `WoDraft` offer publishes.
pub const MAX_WO_OFFER_ACCOUNTS: usize = 16;
/// Largest recipe book one `WoDraft` offer publishes. Well inside K's
/// `MAX_PROJECTED_ACTION_CHOICES` (256) and, at 96 rows, inside
/// [`MAX_WO_OFFER_BOOK_BYTES`] for any key a pack can spell.
pub const MAX_OFFERED_RECIPES: usize = 96;
/// Largest the recipe book may grow, in bytes of key + pinned hash + pack
/// digest. The whole fixed object still has to canonicalize inside
/// `MAX_ACTION_PARAMETER_BYTES` and the offer inside
/// `MAX_PROJECTED_LEGAL_ACTION_BYTES`; this is the crate's own, much tighter
/// bound, so the book is never what breaks either.
///
/// WS02-S5 doubled it because each row grew the 64-hex pack digest: the digest
/// is no longer a client parameter, so the book is the only place `wo_draft` can
/// read it from. At 96 rows the count cap still bites first for any key a real
/// pack spells; the byte cap is what catches a pathological one.
pub const MAX_WO_OFFER_BOOK_BYTES: usize = 16 * 1024;
/// Largest curve text one parameter may carry (`c:y,c:y,…`).
pub const MAX_CURVE_BYTES: usize = 256;

pub use crate::custody::{backing as deposit_backing, deposit_of as deposit_of_backing};

/// Which of the eight this provider instance owns.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum IndustryVerb {
    /// Open one ore body and seed its endpoint pool.
    DepositOpen,
    /// Move one body's accessibility for the **next** cycle.
    DepositAccess,
    /// File one claim over a body or a place.
    ClaimFile,
    /// The record half of a title transfer.
    ClaimMove,
    /// Move one claim's contest state.
    ClaimContest,
    /// Open an extraction run at one body.
    ExtractStart,
    /// Run exactly one extraction cycle.
    ExtractCycle,
    /// Stop an extraction run.
    ExtractStop,
    /// E7c4 B3: draft one work order (Draft state, no reservation).
    WoDraft,
    /// E7c4 B4: acquire and start one work order (reserve materials + capacity).
    WoSubmit,
    /// E7c4 B7: run one production occurrence (progress; the schedule advance).
    WoAdvance,
    /// E7c4 B7: complete and deliver one work order (consume, materialize, place).
    WoDeliver,
    /// E7c4 B7: cancel one work order (release every reservation once).
    WoCancel,
    /// E7c4 B6: restamp one interrupted order under a campaign-registered policy.
    WoRestamp,
    /// Doc 20 cut SM.10 (§9, D-20-12): one block-wide tenure act — a stake, a
    /// renewal, a lapse, a contest transfer or a seed — that the composed
    /// [`TenureAuthority`](crate::seams::TenureAuthority) vouches for as a
    /// server-authored row (SM.6's `SystemOpener` pattern). Appended last.
    ClaimTenure,
    /// HIGH-33: reclaim an elapsed facility slot reservation via `expire_slot`
    /// (driven by the `slot_expiry` schedule source or operator `@wo/reclaim`).
    WoReclaim,
}

impl IndustryVerb {
    /// Every verb, in registration order.
    #[must_use]
    pub const fn all() -> [Self; 16] {
        [
            Self::DepositOpen,
            Self::DepositAccess,
            Self::ClaimFile,
            Self::ClaimMove,
            Self::ClaimContest,
            Self::ExtractStart,
            Self::ExtractCycle,
            Self::ExtractStop,
            Self::WoDraft,
            Self::WoSubmit,
            Self::WoAdvance,
            Self::WoDeliver,
            Self::WoCancel,
            Self::WoRestamp,
            Self::ClaimTenure,
            Self::WoReclaim,
        ]
    }

    const fn id(self) -> &'static str {
        match self {
            Self::DepositOpen => ACTION_DEPOSIT_OPEN,
            Self::DepositAccess => ACTION_DEPOSIT_ACCESS,
            Self::ClaimFile => ACTION_CLAIM_FILE,
            Self::ClaimMove => ACTION_CLAIM_MOVE,
            Self::ClaimContest => ACTION_CLAIM_CONTEST,
            Self::ExtractStart => ACTION_EXTRACT_START,
            Self::ExtractCycle => ACTION_EXTRACT_CYCLE,
            Self::ExtractStop => ACTION_EXTRACT_STOP,
            Self::WoDraft => ACTION_WO_DRAFT,
            Self::WoSubmit => ACTION_WO_SUBMIT,
            Self::WoAdvance => ACTION_WO_ADVANCE,
            Self::WoDeliver => ACTION_WO_DELIVER,
            Self::WoCancel => ACTION_WO_CANCEL,
            Self::WoRestamp => ACTION_WO_RESTAMP,
            Self::ClaimTenure => ACTION_CLAIM_TENURE,
            Self::WoReclaim => ACTION_WO_RECLAIM,
        }
    }

    /// The future family a verb's descriptor names (rule 1's tell).
    const fn family(self) -> &'static str {
        match self {
            Self::WoDraft
            | Self::WoSubmit
            | Self::WoAdvance
            | Self::WoDeliver
            | Self::WoCancel
            | Self::WoRestamp
            | Self::WoReclaim => "industry.workorder",
            _ => "industry.deposit",
        }
    }

    const fn verb(self) -> &'static str {
        match self {
            Self::DepositOpen => "deposit-open",
            Self::DepositAccess => "deposit-access",
            Self::ClaimFile => "claim-file",
            Self::ClaimMove => "claim-move",
            Self::ClaimContest => "claim-contest",
            Self::ExtractStart => "extract-start",
            Self::ExtractCycle => "extract-cycle",
            Self::ExtractStop => "extract-stop",
            Self::WoDraft => "wo-draft",
            Self::WoSubmit => "wo-submit",
            Self::WoAdvance => "wo-advance",
            Self::WoDeliver => "wo-deliver",
            Self::WoCancel => "wo-cancel",
            Self::WoRestamp => "wo-restamp",
            Self::ClaimTenure => "claim-tenure",
            Self::WoReclaim => "wo-reclaim",
        }
    }

    const fn label(self) -> (&'static str, &'static str) {
        match self {
            Self::DepositOpen => (
                "Open an ore body",
                "Record an ore body and seed its reserve.",
            ),
            Self::DepositAccess => (
                "Change accessibility",
                "Record a campaign event that moves an ore body's next cycle.",
            ),
            Self::ClaimFile => ("File a claim", "File tenure over an ore body or a place."),
            Self::ClaimMove => ("Move a claim", "Record a claim's new holder."),
            Self::ClaimContest => ("Contest a claim", "Move a claim's contest state."),
            Self::ExtractStart => ("Start extraction", "Open an extraction run at an ore body."),
            Self::ExtractCycle => ("Run a cycle", "Run one extraction cycle."),
            Self::ExtractStop => ("Stop extraction", "Stop an extraction run."),
            Self::WoDraft => (
                "Draft a work order",
                "Record a production order at a facility.",
            ),
            Self::WoSubmit => (
                "Submit a work order",
                "Reserve materials and a facility slot and start production.",
            ),
            Self::WoAdvance => (
                "Advance production",
                "Run one scheduled production occurrence.",
            ),
            Self::WoDeliver => (
                "Deliver a work order",
                "Complete production and place the output at its destination.",
            ),
            Self::WoCancel => ("Cancel a work order", "Release every reservation once."),
            Self::ClaimTenure => (
                "Hold tenure",
                "A tenure act a composed authority vouches for.",
            ),
            Self::WoRestamp => (
                "Restamp a work order",
                "Re-anchor an interrupted order under a campaign policy.",
            ),
            Self::WoReclaim => (
                "Reclaim an expired facility slot",
                "Expire an elapsed slot reservation and release abandoned order resources.",
            ),
        }
    }
}

/// What the same-issuer exclusive rule finds over one subject
/// (`IndustryProvider::exclusive_conflict`; doc 20 cut SM.10 factored it out
/// of `file()`).
enum ExclusiveConflict {
    /// No conflicting claim.
    Clear,
    /// A live conflicting claim.
    Live,
    /// A lapsed conflicting claim: take it over.
    Lapsed,
}

/// One industry action's provider.
pub struct IndustryProvider {
    verb: IndustryVerb,
    action: DefinitionRef,
    outcome: DefinitionRef,
    families: IndustryFamilies,
    /// The composition root's recipe authority, the same `Arc` the command lane
    /// and the production schedule adapter hold. `None` on a server that has said
    /// nothing about what a recipe is: `@wo/draft` already refuses there, and the
    /// offer follows it.
    recipes: Option<std::sync::Arc<dyn crate::workorder::RecipeAuthority>>,
    /// Doc 20 cut SM.6 (§3.4, D-20-5): the composed system opener that admits a
    /// non-staff actor to `DepositOpen` for exactly the one server-authored
    /// opening it makes next. `None` keeps `DepositOpen` staff-only.
    opener: Option<std::sync::Arc<dyn crate::seams::SystemOpener>>,
    /// Doc 20 cut SM.6 (§9.6, D-20-12): the contest offer's jurisdiction row,
    /// [`crate::seams::ActsForJurisdiction`] unless the root composed another.
    jurisdiction: std::sync::Arc<dyn crate::seams::JurisdictionAuthority>,
    /// Doc 20 cut SM.10 (§9, D-20-12): the composed tenure authority that
    /// admits an actor to `ClaimTenure` for exactly the ONE server-authored
    /// act it vouches for. `None`: the verb registers and offers nothing.
    tenure: Option<std::sync::Arc<dyn crate::seams::TenureAuthority>>,
    /// The configured `(ruleset, code)` claim title catalog (P2-MOD-16), used to
    /// vouch only freshly minted unclaimed claim title objects on `ClaimFile`.
    claim_catalog: (SmolStr, SmolStr),
    /// The hashed catalog, keyed on [`crate::workorder::RecipeAuthority::catalog_revision`]. The
    /// walk and the hashing happen once per pack publish, not once per
    /// projection — and `project_legal_actions` runs every provider on every
    /// projection pass, including every authoritative submission.
    catalog: std::sync::Mutex<Option<(u64, std::sync::Arc<Vec<CatalogEntry>>)>>,
    /// The catalog revision the truncation warning has already been logged for,
    /// so a truncated book says so once per publish rather than once per
    /// projection.
    truncation_warned: std::sync::Mutex<Option<u64>>,
}

fn error(code: ActionErrorCode, message: impl Into<String>) -> ActionError {
    ActionError::new(code, false, message).expect("bounded industry action error")
}

/// The deterministic `ScheduleId` one work order's production schedule lives at
/// (`production.{order:016x}` under `mush-industry`'s owner). Factored so the
/// terminal transitions can tear the same schedule down that `open_schedule`
/// created (R1, independent verify fold).
fn production_schedule_id(order: WorkOrderId) -> Result<ScheduleId, ActionError> {
    let local = CanonicalId::new(format!("production.{:016x}", order.0))
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
    ScheduleId::derive(&crate::record::owner(), &local)
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))
}

/// Deterministic `ScheduleId` for one facility slot's expiry schedule (HIGH-33).
fn slot_expiry_schedule_id(
    facility: ObjId,
    reservation: ReservationId,
) -> Result<ScheduleId, ActionError> {
    let hex: String = reservation.0.to_hex().chars().take(24).collect();
    let local = CanonicalId::new(format!("slot.{}.{hex}", facility.0))
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
    ScheduleId::derive(&crate::record::owner(), &local)
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))
}

/// **One message, whatever the reason.** Depletion, a missing licence, a
/// suspended claim and a body the actor may not know exists all answer the same
/// sentence to a non-staff principal (08c §6.2's D1 shape, §4 rule 4): two
/// refusals a viewer may not distinguish are byte-identical.
const REFUSED: &str = "You cannot work that here.";

/// The actor the `ClaimFile` offer was projected to, published as a fixed
/// parameter so the prepare can tell its own offer from somebody else's.
pub const CLAIM_FILED_BY: &str = "claim_filed_by";
/// Whether that actor was staff when the `ClaimFile` offer was projected — the
/// only way to reach `file()` with an issuer no organization vouches for.
pub const CLAIM_FILE_STAFF: &str = "claim_file_staff";
/// The `principal_token` spellings of the authorities a non-staff actor may file
/// under, published as a fixed parameter beside the offer's own `Choice`.
pub const CLAIM_ISSUERS: &str = "claim_issuers";
/// Server-authored map of freshly minted unclaimed claim title objects
/// (`object_id -> title_owner principal_token`) that `ClaimFile` may bind
/// (P2-MOD-16), preventing arbitrary `ObjId` binding on direct `ClaimFile`.
pub const CLAIM_FILE_OBJECTS: &str = "claim_file_objects";

/// Doc 20 cut SM.6 (§3.4): the actor a system opening was offered to, published
/// as a fixed parameter so `open()` can tell its own offer from somebody else's.
pub const SYSTEM_OPENER: &str = "system_opener";
/// Doc 20 cut SM.6 (§3.4): the server-authored opening the offer carries, an
/// object of **one** key — the opening's receipt → its
/// [`SystemOpening`](crate::seams::SystemOpening) — so the prepare reads
/// `system_openings[receipt]` exactly as a multi-row offer would (reviewer F5:
/// one row an offer).
pub const SYSTEM_OPENINGS: &str = "system_openings";
/// Doc 20 cut SM.6 (§9.6): the actor the `ClaimContest` offer was projected to.
pub const CLAIM_CONTEST_BY: &str = "claim_contest_by";
/// Doc 20 cut SM.6: whether that actor was staff when the offer was projected.
pub const CLAIM_CONTEST_STAFF: &str = "claim_contest_staff";
/// Doc 20 cut SM.6 (§9.6, D-20-12): the claims a non-staff actor may move the
/// contest state of — `administrable_claims` ∪ the jurisdiction row — as
/// strings, published beside the offer's `Choice` (the issuer gate's layer-3
/// shape).
pub const CLAIM_ADMINISTRABLE: &str = "claim_administrable";
/// Server-authored list of titled claim object IDs currently carrying
/// `Encumbrance::Collateral`, published beside `ClaimContest` so a direct
/// offer (`SubmitSelf`) cannot seize a pledged claim by bypassing `@claim/seize`.
pub const CLAIM_CONTEST_PLEDGED: &str = "claim_contest_pledged";
/// Server-authored list of titled claim object IDs currently carrying
/// `Encumbrance::Disputed`, published beside `ClaimContest` so a direct
/// offer (`SubmitSelf`) cannot mark a claim `"contested"` while its adjudicator
/// is itself disputed.
pub const CLAIM_CONTEST_DISPUTED: &str = "claim_contest_disputed";
/// Server-authored fail-closed flag set when the staff `ClaimContest` pledged
/// encumbrance scan hit [`MAX_CONTEST_ENCUMBRANCES`] or `MAX_LIST_PAGES`
/// (P2-MOD-78): refuses seizure rather than risking collateral destruction.
pub const CLAIM_CONTEST_PLEDGED_TRUNCATED: &str = "claim_contest_pledged_truncated";
/// Server-authored fail-closed flag set when the staff `ClaimContest` disputed
/// encumbrance scan hit [`MAX_CONTEST_ENCUMBRANCES`] or `MAX_LIST_PAGES`
/// (P2-MOD-78): refuses marking `"contested"` while an adjudicator may be disputed.
pub const CLAIM_CONTEST_DISPUTED_TRUNCATED: &str = "claim_contest_disputed_truncated";
/// Server-authored list of claim IDs in `CLAIM_ADMINISTRABLE` that a non-staff
/// governing-jurisdiction actor may keep non-authorizing (`suspended`/`seized`)
/// but may NOT reopen to `uncontested`/`contested` (P2-MOD-47).
pub const CLAIM_CONTEST_NO_LIFT: &str = "claim_contest_no_lift";
/// Doc 20 cut SM.10 (§9): the actor a tenure act was offered to, published as a
/// fixed parameter so `tenure()` can tell its own offer from somebody else's.
pub const TENURE_ACTOR: &str = "tenure_actor";
/// Doc 20 cut SM.10 (§9): the ONE server-authored
/// [`TenureAct`](crate::seams::TenureAct) the offer carries, as a fixed
/// parameter `merge_parameters` keeps unforgeable; its `receipt` is the offer's
/// one `Choice`.
pub const TENURE_ACT: &str = "tenure_act";

/// The actor the `WoDraft` offer was projected to, published as a fixed
/// parameter so the prepare can tell its own offer from somebody else's.
pub const WO_DRAFTER: &str = "wo_drafter";
/// Whether that actor was staff when the `WoDraft` offer was projected — staff
/// may draft at any facility by id, exactly as they may name any claim by id.
pub const WO_DRAFT_STAFF: &str = "wo_draft_staff";
/// The facilities the drafter may draft at, `id → {slots, capacity_revision,
/// policy_revision, capabilities}`, server-authored beside the offer.
pub const WO_FACILITIES: &str = "wo_facilities";
/// The drafter's live inventory endpoints, server-authored beside the offer.
pub const WO_ENDPOINTS: &str = "wo_endpoints";
/// The drafter's own active accounts, server-authored beside the offer.
pub const WO_ACCOUNTS: &str = "wo_accounts";
/// The recipes the drafter's facilities can actually run,
/// `"<pack>/<version>/<id>" → 32-hex pinned hash`.
pub const WO_RECIPES: &str = "wo_recipes";
/// Whether [`WO_RECIPES`] left something out — the flag an operator reads when a
/// recipe that exists cannot be drafted.
pub const WO_RECIPES_TRUNCATED: &str = "wo_recipes_truncated";
/// CRIT-15: actor the `WoSubmit` offer was projected to.
pub const WO_SUBMIT_BY: &str = "wo_submit_by";
/// CRIT-15: server-authored map `order_id -> verified_live_hold_id` for eligible drafts.
pub const WO_SUBMIT_HOLDS: &str = "wo_submit_holds";
/// CRIT-14: actor the `WoDeliver` offer was projected to.
pub const WO_DELIVER_BY: &str = "wo_deliver_by";
/// CRIT-14: server-authored allowlist of funded open order IDs eligible to deliver.
pub const WO_DELIVERABLE: &str = "wo_deliverable";
/// CRIT-14: server-authored list of settled terminal order IDs eligible to prune.
pub const WO_PRUNABLE: &str = "wo_prunable";
/// Doc 53c §3.19: the staff member the `WoCancel` offer was projected to, and null for everybody
/// else. Always present, so nobody can submit one of their own.
pub const WO_CANCEL_STAFF: &str = "wo_cancel_staff";
/// HIGH-33: actor the manual `WoReclaim` offer was projected to.
pub const WO_RECLAIM_BY: &str = "wo_reclaim_by";
/// HIGH-33: whether the `WoReclaim` actor was staff.
pub const WO_RECLAIM_STAFF: &str = "wo_reclaim_staff";
/// HIGH-33: facility object IDs the non-staff actor may reclaim elapsed slots at.
pub const WO_RECLAIM_FACILITIES: &str = "wo_reclaim_facilities";
/// HIGH-35: actor the `ExtractStop` offer was projected to.
pub const EXTRACT_STOP_BY: &str = "extract_stop_by";
/// HIGH-35: whether the `ExtractStop` actor was staff.
pub const EXTRACT_STOP_STAFF: &str = "extract_stop_staff";
/// HIGH-35: deposit IDs whose running extraction runs this actor may stop.
pub const EXTRACT_STOP_DEPOSITS: &str = "extract_stop_deposits";
/// HIGH-37: actor the `ClaimMove` offer was projected to.
pub const CLAIM_MOVE_BY: &str = "claim_move_by";
/// HIGH-37: server-authored map `claim_id -> expected_title_owner_token` for
/// transferable, non-lapsed, unencumbered claims this actor may move.
pub const CLAIM_MOVE_ALLOWED: &str = "claim_move_allowed";

/// The one line every work-order refusal a viewer may not distinguish renders.
pub(crate) const WO_REFUSED: &str = "You cannot do that with that work order.";
/// The line a replayed delivery renders (a marker HIT).
const WO_ALREADY: &str = "That work order has already been delivered.";

fn refuse(source: &IndustryError) -> ActionError {
    match source {
        IndustryError::State | IndustryError::Identity => error(
            ActionErrorCode::Integrity,
            "that ore body cannot be used right now",
        ),
        // Every mechanical refusal a principal could mine for information
        // renders identically.
        IndustryError::NoDeposit
        | IndustryError::NoClaim
        | IndustryError::NoRun
        | IndustryError::RunStopped
        | IndustryError::RunNotYours
        | IndustryError::Unworkable
        | IndustryError::Depleted => error(ActionErrorCode::ProviderRejected, REFUSED),
        // Every work-order mechanical refusal a competitor could mine for
        // information renders identically (the P lens): a full facility slot, a
        // missing order, a stale record and a half-present capacity book all read
        // the same to a principal who may not see the order.
        IndustryError::NoWorkOrder
        | IndustryError::WorkOrderExists
        | IndustryError::Book(_)
        | IndustryError::Reservation(_)
        | IndustryError::CapacityHalf
        | IndustryError::NoCapacity => error(ActionErrorCode::ProviderRejected, WO_REFUSED),
        other => error(ActionErrorCode::ProviderRejected, other.to_string()),
    }
}

// ---- parameter helpers ----

fn text_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<String, ActionError> {
    parameters
        .get(key)
        .and_then(Value::as_str)
        .map(str::to_owned)
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("an industry action needs a {key}"),
            )
        })
}

fn u64_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
    max: u64,
) -> Result<u64, ActionError> {
    parameters
        .get(key)
        .and_then(Value::as_u64)
        .filter(|value| *value >= 1 && *value <= max)
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("an industry action needs a {key} between 1 and {max}"),
            )
        })
}

fn deposit_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<OreDepositId, ActionError> {
    OreDepositId::parse(&text_field(parameters, key)?)
        .ok_or_else(|| error(ActionErrorCode::InvalidRequest, REFUSED))
}

fn claim_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<ClaimId, ActionError> {
    ClaimId::parse(&text_field(parameters, key)?)
        .ok_or_else(|| error(ActionErrorCode::InvalidRequest, REFUSED))
}

fn endpoint_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<EndpointRef, ActionError> {
    text_field(parameters, key)?
        .parse::<u64>()
        .ok()
        .map(|id| EndpointRef(VaultId(id)))
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("an industry action needs an endpoint for {key}"),
            )
        })
}

/// A **required** endpoint carried as an integer — the shape `project_offer`
/// declares for `source` and `destination`, and the shape `@wo/draft` stages.
///
/// ---- E7r1 fold Z4: `@wo/draft` never resolved on a real server ----
///
/// Found by driving Z2's rung, not on the verify's list. `IndustryVerb::WoDraft`'s
/// projection declares `integer("destination", …)` and the command stages a JSON
/// **number**, while [`endpoint_field`] reads through [`text_field`]'s
/// `Value::as_str` — so the prepare answered *"an industry action needs a
/// destination"* on every submission that actually went through
/// `resolve_legal_action`. Nothing caught it because every shipped test builds a
/// `WorkOrder` by hand or stages a submission it never resolves. `source` was
/// already read numerically by [`optional_endpoint`]; this is its required twin, so
/// the declaration, the staging and the read are one shape.
fn required_endpoint(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<EndpointRef, ActionError> {
    parameters
        .get(key)
        .and_then(Value::as_u64)
        .filter(|id| *id != 0)
        .map(|id| EndpointRef(VaultId(id)))
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("an industry action needs an endpoint for {key}"),
            )
        })
}

fn work_order_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<WorkOrderId, ActionError> {
    WorkOrderId::parse(&text_field(parameters, key)?)
        .ok_or_else(|| error(ActionErrorCode::InvalidRequest, WO_REFUSED))
}

fn canonical_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
    max: usize,
) -> Result<CanonicalId, ActionError> {
    let raw = text_field(parameters, key)?;
    if raw.len() > max {
        return Err(error(ActionErrorCode::InvalidRequest, WO_REFUSED));
    }
    CanonicalId::new(&raw).map_err(|_| error(ActionErrorCode::InvalidRequest, WO_REFUSED))
}

fn optional_endpoint(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<Option<EndpointRef>, ActionError> {
    match parameters.get(key).and_then(Value::as_u64) {
        None | Some(0) => Ok(None),
        Some(id) => Ok(Some(EndpointRef(VaultId(id)))),
    }
}

fn commodity_field(
    parameters: &serde_json::Map<String, Value>,
) -> Result<CanonicalId, ActionError> {
    let raw = text_field(parameters, "commodity")?;
    if raw.len() > MAX_COMMODITY_BYTES {
        return Err(error(
            ActionErrorCode::InvalidRequest,
            "that commodity id is too long",
        ));
    }
    CanonicalId::new(&raw).map_err(|_| {
        error(
            ActionErrorCode::InvalidRequest,
            "that is not a commodity id",
        )
    })
}

fn band_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<BandId, ActionError> {
    BandId::new(&text_field(parameters, key)?)
        .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))
}

fn principal_field(
    parameters: &serde_json::Map<String, Value>,
    key: &str,
) -> Result<PrincipalId, ActionError> {
    let raw = text_field(parameters, key)?;
    parse_principal(&raw).ok_or_else(|| {
        error(
            ActionErrorCode::InvalidRequest,
            format!("an industry action needs a principal for {key}"),
        )
    })
}

/// `obj:<n>` / `org:<n>` / `sys:<name>` — the economy's own `principal_token`
/// spelling, read back. Cut 3 defines no second principal text.
#[must_use]
pub fn parse_principal(text: &str) -> Option<PrincipalId> {
    let text = text.trim();
    if let Some(rest) = text.strip_prefix("obj:") {
        return rest
            .parse::<u32>()
            .ok()
            .map(|id| PrincipalId::Object(ObjId(id)));
    }
    if let Some(rest) = text.strip_prefix("org:") {
        return rest
            .parse::<u64>()
            .ok()
            .map(|id| PrincipalId::Organization(mush_org::OrgId(id)));
    }
    if let Some(rest) = text.strip_prefix("sys:") {
        return mush_org::SystemPrincipalId::new(rest).map(PrincipalId::System);
    }
    None
}

/// `c:y,c:y,…` — a bounded monotone curve, parsed once.
///
/// # Errors
/// [`ActionError`] for an oversized, malformed or non-monotone table.
pub fn parse_curve(text: &str) -> Result<YieldCurve, ActionError> {
    if text.len() > MAX_CURVE_BYTES {
        return Err(error(
            ActionErrorCode::InvalidRequest,
            "that yield curve is too long",
        ));
    }
    let mut points = Vec::new();
    for token in text.split(',') {
        if points.len() >= MAX_CURVE_POINTS {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                format!("a yield curve names at most {MAX_CURVE_POINTS} points"),
            ));
        }
        let (cumulative, per_cycle) = token.trim().split_once(':').ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                "a yield curve point is <cumulative>:<per-cycle>",
            )
        })?;
        let cumulative = cumulative.trim().parse::<u64>().map_err(|_| {
            error(
                ActionErrorCode::InvalidRequest,
                "a yield curve threshold is a whole number",
            )
        })?;
        let per_cycle = per_cycle.trim().parse::<u64>().map_err(|_| {
            error(
                ActionErrorCode::InvalidRequest,
                "a yield curve yield is a whole number",
            )
        })?;
        points.push(CurvePoint {
            cumulative,
            per_cycle,
        });
    }
    YieldCurve::new(points)
        .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))
}

/// The IC stamp a preparation uses. Deliberately **not** the wall clock: every
/// `term` comparison later is `ClockStamp::checked_cmp`, which refuses to
/// compare across generations rather than expiring a claim early.
fn prepare_now(parameters: &serde_json::Map<String, Value>) -> Result<ClockStamp, ActionError> {
    parameters
        .get("now")
        .and_then(|value| serde_json::from_value::<ClockStamp>(value.clone()).ok())
        .ok_or_else(|| {
            error(
                ActionErrorCode::Unavailable,
                "the world clock is unavailable",
            )
        })
}

fn parameter(
    id: &str,
    required: bool,
    kind: mush_core::ProjectedParameterKind,
) -> Result<mush_core::ProjectedParameter, ActionError> {
    Ok(mush_core::ProjectedParameter {
        id: CanonicalId::new(id)
            .map_err(|_| error(ActionErrorCode::Integrity, "industry parameter id"))?,
        required,
        kind,
    })
}

fn text(id: &str, bytes: usize) -> Result<mush_core::ProjectedParameter, ActionError> {
    parameter(
        id,
        true,
        mush_core::ProjectedParameterKind::Text {
            maximum_bytes: bytes,
        },
    )
}

fn integer(id: &str, min: i64, max: i64) -> Result<mush_core::ProjectedParameter, ActionError> {
    parameter(
        id,
        true,
        mush_core::ProjectedParameterKind::Integer {
            minimum: min,
            maximum: max,
        },
    )
}

/// Point-lookup every claim recorded in `claim_index` for `subject` (HIGH-34).
/// Never hits a global 256-claim scan cutoff.
fn claims_over_state(
    state: &mush_core::ActionStateStore,
    families: &IndustryFamilies,
    subject: ClaimSubject,
) -> Vec<ClaimRecord> {
    let token = crate::families::claim_subject_token(subject);
    let Ok(Some(index)) = state.get(&families.claim_index, &token) else {
        return Vec::new();
    };
    let mut out = Vec::with_capacity(index.len());
    for id in index.claims() {
        if let Ok(Some(claim)) = state.get(&families.claims, id) {
            out.push(claim.clone());
        }
    }
    out
}

/// Every ore body `actor` (acting as `operator`) may currently extract from,
/// resolved via per-deposit `claim_index` point lookups (HIGH-34) so global
/// claim volume never truncates a deposit's own claims at 256 rows.
#[must_use]
pub fn authorized_deposits(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
    operator: &PrincipalId,
) -> Vec<OreDepositId> {
    let world = &engine.world;
    let state = engine.action_state();
    let now = world.world_ic_now();
    let licence = world
        .module_state::<crate::store::IndustryStore>()
        .and_then(|store| store.licence().cloned());

    let mut out = Vec::new();
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if out.len() > MAX_DEPOSIT_CHOICES || pages >= crate::record::MAX_LIST_PAGES {
            break;
        }
        pages += 1;
        let Ok(page) = state.scan_family(
            &families.deposits,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) else {
            return Vec::new();
        };
        let mut rows: Vec<OreDeposit> = page
            .entries()
            .iter()
            .map(|entry| entry.value().clone())
            .collect();
        let next = page.next_after().map(ToString::to_string);
        rows.sort_by_key(OreDeposit::id);
        for deposit in rows {
            if out.len() > MAX_DEPOSIT_CHOICES {
                break;
            }
            if crate::store::is_quarantined(world, deposit.id()) {
                continue;
            }
            // Doc 20 §3.4, D-20-5, cut SM.6: a body an external provider works
            // (a surface block) is never offered to industry's own `@extract`,
            // so nothing drains its pool behind the provider's cursor. This
            // closes SM.5's residual F12 (ii): a staff-seeded surface claim
            // could otherwise extract here.
            if deposit.external().is_some() {
                continue;
            }
            let remaining = state
                .get(&families.inventory.pools, &{
                    match mush_inventory::pool_key(deposit.endpoint(), deposit.commodity()) {
                        Ok(key) => key,
                        Err(_) => continue,
                    }
                })
                .ok()
                .flatten()
                .and_then(|scalar| u64::try_from(scalar.current()).ok())
                .unwrap_or(0);
            let mut mine = claims_over_state(
                state,
                families,
                ClaimSubject::Deposit {
                    deposit: deposit.id(),
                },
            );
            mine.extend(claims_over_state(
                state,
                families,
                ClaimSubject::Place {
                    place: deposit.place(),
                },
            ));
            if crate::licence::extraction_authorized(
                world,
                actor,
                operator,
                &deposit,
                remaining,
                &mine,
                licence.as_ref(),
                &now,
            )
            .is_ok()
            {
                out.push(deposit.id());
            }
        }
        match next {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    out.sort_unstable();
    out.truncate(MAX_DEPOSIT_CHOICES);
    out
}

/// Filter claims across the paged `claims` family (up to `MAX_LIST_PAGES`),
/// capping matched results at `MAX_DEPOSIT_CHOICES` without a premature 256-row
/// total-claim cutoff (HIGH-34).
fn filter_claims<T>(
    engine: &Engine,
    families: &IndustryFamilies,
    mut f: impl FnMut(&ClaimRecord) -> Option<T>,
) -> Vec<T> {
    let state = engine.action_state();
    let mut out = Vec::new();
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_LIST_PAGES || out.len() >= MAX_DEPOSIT_CHOICES {
            break;
        }
        pages += 1;
        let Ok(page) = state.scan_family(
            &families.claims,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) else {
            return Vec::new();
        };
        for entry in page.entries() {
            if out.len() >= MAX_DEPOSIT_CHOICES {
                break;
            }
            if let Some(item) = f(entry.value()) {
                out.push(item);
            }
        }
        match page.next_after().map(ToString::to_string) {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    out
}

/// How much `ClaimContest` access a non-staff actor holds over one claim,
/// enforcing the authority hierarchy so issuing orgs cannot override or lift
/// staff-imposed or governing-jurisdiction suspensions/seizures (P2-MOD-47).
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub(crate) enum NonStaffContestAccess {
    /// Cannot touch this claim's contest state at all.
    Denied,
    /// May keep the claim non-authorizing (`suspended`/`seized`) but may NOT
    /// reopen it (`uncontested`/`contested`).
    NonReopeningOnly,
    /// Full non-staff contest transitions (`uncontested`, `contested`,
    /// `suspended`, `seized` without `holder`/`discovered`).
    Full,
}

fn is_staff_or_system(world: &World, who: &PrincipalId) -> bool {
    match who {
        PrincipalId::System(_) => true,
        PrincipalId::Object(obj) => crate::store::is_staff(world, *obj),
        PrincipalId::Organization(_) => false,
    }
}

/// Evaluate whether a non-staff `actor` may move `claim`'s contest state
/// given `deposit_jurisdiction` (if `claim` is over a `Deposit`) and whether
/// `actor` holds governing-jurisdiction standing (`has_jurisdiction_standing`)
/// (P2-MOD-47).
///
/// Authority hierarchy on an existing `Suspended { by }` or `Seized { by, .. }`:
/// 1. Staff or `System` (`is_staff_or_system(by)`): **never** overridable or
///    liftable by any non-staff actor (including governing jurisdiction).
/// 2. Distinct governing jurisdiction (`gov != claim.issuer()`): cannot be
///    overridden or lifted by `claim.issuer()`; only staff or governing
///    jurisdiction may modify it.
/// 3. Claim issuer's own non-staff suspension/seizure: `claim.issuer()` may
///    manage it; a distinct governing jurisdiction without issuer standing may
///    supersede it with `suspended`/`seized` (`NonReopeningOnly`) but not lift
///    it back to `uncontested`/`contested`.
#[must_use]
pub(crate) fn non_staff_contest_access(
    world: &World,
    claim: &ClaimRecord,
    deposit_jurisdiction: Option<&PrincipalId>,
    actor: ObjId,
    has_jurisdiction_standing: bool,
) -> NonStaffContestAccess {
    let by = match claim.contest_state() {
        ContestState::Uncontested | ContestState::Contested { .. } => {
            return NonStaffContestAccess::Full;
        }
        ContestState::Suspended { by } | ContestState::Seized { by, .. } => by,
    };
    if is_staff_or_system(world, by) {
        return NonStaffContestAccess::Denied;
    }
    let distinct_gov = deposit_jurisdiction.filter(|gov| *gov != claim.issuer());
    let imposed_by_distinct_gov = distinct_gov.is_some_and(|gov| {
        by == gov
            || matches!(by, PrincipalId::Object(who) if mush_economy::acts_for(world, *who, gov))
    });
    let imposed_by_issuer = !imposed_by_distinct_gov
        && (by == claim.issuer()
            || matches!(by, PrincipalId::Object(who) if mush_economy::acts_for(world, *who, claim.issuer())));
    if has_jurisdiction_standing {
        if imposed_by_issuer && !mush_economy::acts_for(world, actor, claim.issuer()) {
            NonStaffContestAccess::NonReopeningOnly
        } else {
            NonStaffContestAccess::Full
        }
    } else if imposed_by_issuer {
        NonStaffContestAccess::Full
    } else {
        NonStaffContestAccess::Denied
    }
}

fn claim_deposit_jurisdiction(
    state: &mush_core::ActionStateStore,
    families: &IndustryFamilies,
    claim: &ClaimRecord,
) -> Option<PrincipalId> {
    let ClaimSubject::Deposit { deposit } = claim.subject() else {
        return None;
    };
    state
        .get(&families.deposits, &deposit)
        .ok()
        .flatten()
        .and_then(|body| body.jurisdiction().cloned())
}

/// The claims a non-staff actor may move the **contest state** of: those whose
/// `issuer()` its principal `acts_for` (E7c3 verify fold C1), excluding any
/// claim locked by staff/system or a distinct governing jurisdiction (P2-MOD-47).
/// Bounded, sorted, capped at [`MAX_DEPOSIT_CHOICES`]. Staff are not restricted
/// here — this feeds the non-staff `Choice`, so a griefer is never offered a
/// foreign claim id.
#[must_use]
pub fn administrable_claims(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
) -> Vec<ClaimId> {
    let state = engine.action_state();
    let mut jur_cache: BTreeMap<OreDepositId, Option<PrincipalId>> = BTreeMap::new();
    let mut out = filter_claims(engine, families, |claim| {
        if !mush_economy::acts_for(&engine.world, actor, claim.issuer()) {
            return None;
        }
        let dep_jur = match claim.subject() {
            ClaimSubject::Deposit { deposit } => jur_cache
                .entry(deposit)
                .or_insert_with(|| claim_deposit_jurisdiction(state, families, claim))
                .clone(),
            ClaimSubject::Place { .. } => None,
        };
        let has_jur = dep_jur
            .as_ref()
            .is_some_and(|gov| mush_economy::acts_for(&engine.world, actor, gov));
        (non_staff_contest_access(&engine.world, claim, dep_jur.as_ref(), actor, has_jur)
            != NonStaffContestAccess::Denied)
            .then_some(claim.id())
    });
    out.sort_unstable();
    out.dedup();
    out.truncate(MAX_DEPOSIT_CHOICES);
    out
}

/// **The jurisdiction row** (doc 20 §9.6, D-20-12; cut SM.6): every claim over
/// a `Deposit` whose recorded [`OreDeposit::jurisdiction`] `actor` `acts_for`,
/// whoever issued it — excluding claims locked by staff or `System` (P2-MOD-47)
/// — so an issuer may move the contest state of a foreign claim at its own
/// sites, and nowhere else. A deposit with no jurisdiction never matches.
#[must_use]
pub fn jurisdiction_claims(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
) -> Vec<ClaimId> {
    let state = engine.action_state();
    let mut jur_cache: BTreeMap<OreDepositId, Option<PrincipalId>> = BTreeMap::new();
    let mut out = filter_claims(engine, families, |claim| {
        let ClaimSubject::Deposit { deposit } = claim.subject() else {
            return None;
        };
        let dep_jur = jur_cache
            .entry(deposit)
            .or_insert_with(|| {
                state
                    .get(&families.deposits, &deposit)
                    .ok()
                    .flatten()
                    .and_then(|body| body.jurisdiction().cloned())
            })
            .clone();
        let gov = dep_jur.as_ref()?;
        if !mush_economy::acts_for(&engine.world, actor, gov) {
            return None;
        }
        (non_staff_contest_access(&engine.world, claim, Some(gov), actor, true)
            != NonStaffContestAccess::Denied)
            .then_some(claim.id())
    });
    out.sort_unstable();
    out.dedup();
    out.truncate(MAX_DEPOSIT_CHOICES);
    out
}

/// Server-authored bindings carried on a `ClaimContest` offer.
struct ClaimContestBinding {
    claims: Vec<String>,
    no_lift: Vec<String>,
    pledged: Vec<u32>,
    disputed: Vec<u32>,
    pledged_truncated: bool,
    disputed_truncated: bool,
}

/// Collect titled claim object IDs that carry `Encumbrance::Collateral`
/// (pledged) or `Encumbrance::Disputed` for the claims reachable by this
/// `ClaimContest` offer (bounded by [`MAX_CONTEST_ENCUMBRANCES`] and
/// `MAX_LIST_PAGES`, P2-MOD-78).
///
/// For non-staff offers, only the offered `claims` are inspected. For staff
/// offers, only actual `ClaimRecord` objects from `families.claims` (never
/// unrelated economy assets) are inspected, capped at
/// [`MAX_CONTEST_ENCUMBRANCES`] with explicit fail-closed truncation flags so
/// the projected offer stays safely inside `MAX_PROJECTED_LEGAL_ACTION_BYTES`.
fn claim_contest_encumbrances(
    engine: &Engine,
    families: &IndustryFamilies,
    claims: Option<&[ClaimId]>,
) -> (Vec<u32>, Vec<u32>, bool, bool) {
    let Some(econ) = engine.world.module_state::<mush_economy::EconomyStore>() else {
        return (Vec::new(), Vec::new(), false, false);
    };
    let snap = econ.snapshot();
    let mut pledged: std::collections::BTreeSet<u32> = std::collections::BTreeSet::new();
    let mut disputed: std::collections::BTreeSet<u32> = std::collections::BTreeSet::new();
    let mut pledged_truncated = false;
    let mut disputed_truncated = false;
    let mut record_asset = |asset: &mush_economy::EconomicAsset| {
        if asset
            .encumbrances
            .iter()
            .any(|e| matches!(e, mush_economy::Encumbrance::Collateral { .. }))
            && !pledged.contains(&asset.object.0)
        {
            if pledged.len() >= MAX_CONTEST_ENCUMBRANCES {
                pledged_truncated = true;
            } else {
                pledged.insert(asset.object.0);
            }
        }
        if asset
            .encumbrances
            .iter()
            .any(|e| matches!(e, mush_economy::Encumbrance::Disputed { .. }))
            && !disputed.contains(&asset.object.0)
        {
            if disputed.len() >= MAX_CONTEST_ENCUMBRANCES {
                disputed_truncated = true;
            } else {
                disputed.insert(asset.object.0);
            }
        }
    };
    let state = engine.action_state();
    match claims {
        Some(ids) => {
            for id in ids {
                if let Ok(Some(claim)) = state.get(&families.claims, id)
                    && let Some(asset) = snap.asset(claim.object())
                {
                    record_asset(asset);
                }
            }
        }
        None => {
            let mut cursor: Option<String> = None;
            let mut pages = 0;
            loop {
                if pages >= crate::record::MAX_LIST_PAGES {
                    pledged_truncated = true;
                    disputed_truncated = true;
                    break;
                }
                pages += 1;
                let Ok(page) = state.scan_family(
                    &families.claims,
                    cursor.as_deref(),
                    crate::record::INDUSTRY_PAGE,
                ) else {
                    pledged_truncated = true;
                    disputed_truncated = true;
                    break;
                };
                for entry in page.entries() {
                    if let Some(asset) = snap.asset(entry.value().object()) {
                        record_asset(asset);
                    }
                }
                match page.next_after().map(ToString::to_string) {
                    Some(next) => cursor = Some(next),
                    None => break,
                }
            }
        }
    }
    (
        pledged.into_iter().collect(),
        disputed.into_iter().collect(),
        pledged_truncated,
        disputed_truncated,
    )
}

/// The contest offer's structural half (doc 20 cut SM.6, §9.6; the issuer
/// gate's layer-3 shape, [`authorize_claim_file`]): run inside `contest()`
/// before anything is written. The invocation must carry the offer's own
/// [`CLAIM_CONTEST_BY`] naming this actor; staff ([`CLAIM_CONTEST_STAFF`]) may
/// move any claim; every other actor only a claim listed in
/// [`CLAIM_ADMINISTRABLE`]. An invocation with no such list refuses outright.
/// Every arm answers the one `REFUSED` line.
fn authorize_claim_contest(
    actor: ObjId,
    parameters: &serde_json::Map<String, Value>,
    claim: ClaimId,
) -> Result<(), ActionError> {
    let unauthorized = || error(ActionErrorCode::Unauthorized, REFUSED);
    let by = parameters
        .get(CLAIM_CONTEST_BY)
        .and_then(Value::as_u64)
        .and_then(|id| u32::try_from(id).ok())
        .map(ObjId);
    if by != Some(actor) {
        return Err(unauthorized());
    }
    if parameters
        .get(CLAIM_CONTEST_STAFF)
        .and_then(Value::as_bool)
        .unwrap_or(false)
    {
        return Ok(());
    }
    let token = claim.to_string();
    let listed = parameters
        .get(CLAIM_ADMINISTRABLE)
        .and_then(Value::as_array)
        .is_some_and(|list| {
            list.iter()
                .filter_map(Value::as_str)
                .any(|allowed| allowed == token.as_str())
        });
    if listed { Ok(()) } else { Err(unauthorized()) }
}

/// The authorities a **non-staff** actor may file a claim under: the
/// organizations it is a member of, plus the organizations it holds a direct
/// capability grant in, filtered by `acts_for` — which for an organization means
/// holding `economy.account.post` on its root compartment.
///
/// Both halves come from `OrgState`'s reverse indexes (`member_orgs`,
/// `grant_orgs`), never from a walk of `orgs()`: the cost is `O(this actor's
/// orgs)` and does not grow with the size of the world. Sorted by id, deduped and
/// capped at [`MAX_DEPOSIT_CHOICES`], so the offer is deterministic and bounded.
///
/// An `Object` principal is never in the list — not even the actor's own, and not
/// one it MUSH-controls. An issuer is an authority *over* the ground; a player who
/// could name themselves would be issuing tenure to themselves by fiat, which is
/// the thing the whole gate exists to refuse. Staff are not restricted here: this
/// feeds the non-staff `Choice` only.
#[must_use]
pub fn issuable_authorities(engine: &Engine, actor: ObjId) -> Vec<PrincipalId> {
    let Some(store) = engine.world.module_state::<mush_org::OrgStore>() else {
        return Vec::new();
    };
    let state = store.state();
    let mut orgs: Vec<mush_org::OrgId> = state
        .member_orgs(actor)
        .chain(state.grant_orgs(actor))
        .collect();
    orgs.sort_unstable();
    orgs.dedup();
    // Capped **before** the filter, not after: `acts_for` is a capability lookup
    // per candidate, run on the world thread once per projection, so the cap has
    // to bound the probes and not merely the answer. The cost is that an org the
    // filter would have dropped can shorten the offered list — the same
    // truncate-and-accept posture the sibling `administrable_claims` takes.
    orgs.truncate(MAX_DEPOSIT_CHOICES);
    orgs.into_iter()
        .map(PrincipalId::Organization)
        .filter(|who| mush_economy::acts_for(&engine.world, actor, who))
        .collect()
}

/// The issuer gate's structural half, run inside `file()` before anything is
/// written.
///
/// It compares the submitted `issuer` against the offer's own fixed parameters —
/// [`CLAIM_FILED_BY`], [`CLAIM_FILE_STAFF`] and [`CLAIM_ISSUERS`], which
/// `merge_parameters` will not let a submission overwrite — so the authority a
/// claim is filed under is one the **projection** vouched for, not one the
/// parameters merely assert. An invocation that reached the provider by some other
/// route carries no such list and is refused outright.
///
/// Every arm answers the identical `REFUSED` line: which of the three failed is
/// not a fact a refused filer gets to learn.
fn authorize_claim_file(
    invocation: &ActionInvocation,
    parameters: &serde_json::Map<String, Value>,
    issuer: &PrincipalId,
) -> Result<(), ActionError> {
    let actor = invocation.actor();
    let unauthorized = || error(ActionErrorCode::Unauthorized, REFUSED);
    // Nobody issues their own tenure, staff included (the command refuses this
    // first; this is the half a hand-built invocation still meets).
    if issuer == &PrincipalId::Object(actor) {
        return Err(unauthorized());
    }
    // The offer was projected to *this* actor: a replayed invocation cannot carry
    // one filer's authority list under another filer's name.
    let filed_by = parameters
        .get(CLAIM_FILED_BY)
        .and_then(Value::as_u64)
        .and_then(|id| u32::try_from(id).ok())
        .map(ObjId);
    if filed_by != Some(actor) {
        return Err(unauthorized());
    }
    if parameters
        .get(CLAIM_FILE_STAFF)
        .and_then(Value::as_bool)
        .unwrap_or(false)
    {
        return Ok(());
    }
    let token = mush_economy::principal_token(issuer);
    let vouched = parameters
        .get(CLAIM_ISSUERS)
        .and_then(Value::as_array)
        .is_some_and(|list| {
            list.iter()
                .filter_map(Value::as_str)
                .any(|allowed| allowed == token.as_str())
        });
    if vouched { Ok(()) } else { Err(unauthorized()) }
}

/// P2-MOD-16: collect freshly minted, unclaimed claim title objects that
/// `ClaimFile` may bind for `actor`, mapping `obj_id -> title_owner token`.
///
/// Fails closed (returns an empty map) if the `claims` family scan errors or
/// truncates past `MAX_LIST_PAGES`, so a direct `ClaimFile` submission can
/// never bind an already-claimed object, a non-claim asset, or a title whose
/// owner disagrees with the submitted `holder`.
fn unclaimed_claim_objects(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
    staff: bool,
    claim_catalog: &(SmolStr, SmolStr),
) -> serde_json::Map<String, Value> {
    let Some(economy) = engine.world.module_state::<mush_economy::EconomyStore>() else {
        return serde_json::Map::new();
    };
    let state = engine.action_state();
    let mut claimed: std::collections::BTreeSet<ObjId> = std::collections::BTreeSet::new();
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_LIST_PAGES {
            // Fail closed on truncated scan rather than risking double-binding.
            return serde_json::Map::new();
        }
        pages += 1;
        let Ok(page) = state.scan_family(
            &families.claims,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) else {
            return serde_json::Map::new();
        };
        for entry in page.entries() {
            claimed.insert(entry.value().object());
        }
        match page.next_after().map(ToString::to_string) {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    let mut eligible: Vec<(ObjId, String)> = economy
        .snapshot()
        .assets()
        .filter(|asset| {
            asset.lifecycle == mush_economy::AssetLifecycle::Active
                && !asset.frozen
                && asset.encumbrances.is_empty()
                && !claimed.contains(&asset.object)
                && asset.catalog.as_ref().is_some_and(|cat| {
                    cat.ruleset == claim_catalog.0 && cat.code == claim_catalog.1
                })
                && engine
                    .world
                    .get(asset.object)
                    .is_some_and(|obj| obj.kind == ObjKind::Thing && (staff || obj.owner == actor))
        })
        .map(|asset| {
            (
                asset.object,
                mush_economy::principal_token(&asset.title_owner).to_string(),
            )
        })
        .collect();
    // Newest minted objects first so freshly created `@claim/file` objects are
    // always included inside the bounded map.
    eligible.sort_by_key(|a| std::cmp::Reverse(a.0));
    eligible.truncate(MAX_DEPOSIT_CHOICES);
    let mut out = serde_json::Map::new();
    for (obj, owner) in eligible {
        out.insert(obj.0.to_string(), json!(owner));
    }
    out
}

/// CRIT-14: point-lookup all open (non-terminal) work orders for `actor` via
/// the durable `requester_orders` index merged with `IndustryStore::open_order_ids`.
/// Fails closed (`Err(())`) when the store reports a truncated work-order scan
/// or typed state is unreadable.
fn open_orders_for(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
) -> Result<Vec<WorkOrder>, ()> {
    let store = engine.world.module_state::<crate::store::IndustryStore>();
    if store.is_some_and(crate::store::IndustryStore::orders_truncated) {
        return Err(());
    }
    let requester = PrincipalId::Object(actor);
    let token = mush_economy::principal_token(&requester);
    let state = engine.action_state();
    let mut ids: std::collections::BTreeSet<WorkOrderId> = std::collections::BTreeSet::new();
    match state.get(&families.requester_orders, &token) {
        Ok(Some(idx)) => ids.extend(idx.orders().iter().copied()),
        Ok(None) => {}
        Err(_) => return Err(()),
    }
    if let Some(store) = store {
        ids.extend(store.open_order_ids(&requester));
    }
    let mut out = Vec::with_capacity(ids.len());
    for id in ids {
        match state.get(&families.work_orders, &id) {
            Ok(Some(order)) => {
                if order.requester() == &requester && !order.state().is_terminal() {
                    out.push(order.clone());
                }
            }
            Ok(None) => {}
            Err(_) => return Err(()),
        }
    }
    Ok(out)
}

/// CRIT-14 / P2-MOD-15: settled terminal work orders beyond the recent retention
/// floor (64) whose economy budget hold has already cleared.
///
/// Drains in oldest-first priority:
/// 1. Overflow bucket `2` (`wo_terminal_ring[2]`), holding orders evicted from
///    bucket `1` before their holds cleared.
/// 2. Settled bucket `1` (`wo_terminal_ring[1]`) past the newest 64 entries.
/// 3. Bounded scan over `families.work_orders` for any untracked terminal order
///    outside the recent retention sets, guaranteeing bursts past 256/512 or
///    pre-ring rows still prune cleanly.
///
/// Emits canonical `WorkOrderId::to_string()` (`wo#<16hex>`) matching
/// [`WorkOrderId::parse`].
fn prunable_terminal_work_orders(engine: &Engine, families: &IndustryFamilies) -> Vec<String> {
    const KEEP_RECENT_FUNDED: usize = 64;
    const MAX_PRUNE_PER_COMMIT: usize = 16;
    let state = engine.action_state();

    let draft_ring = state
        .get(
            &families.wo_terminal_ring,
            &crate::workorder::TERMINAL_RING_DRAFT_CANCELS,
        )
        .ok()
        .flatten();
    let settled_ring = state
        .get(
            &families.wo_terminal_ring,
            &crate::workorder::TERMINAL_RING_SETTLED_ORDERS,
        )
        .ok()
        .flatten();
    let overflow_ring = state
        .get(
            &families.wo_terminal_ring,
            &crate::workorder::TERMINAL_RING_OVERFLOW_ORDERS,
        )
        .ok()
        .flatten();

    let mut keep: std::collections::BTreeSet<WorkOrderId> = std::collections::BTreeSet::new();
    if let Some(ring) = draft_ring {
        keep.extend(ring.orders().iter().copied());
    }
    let settled_kept = settled_ring.map_or(0, |ring| {
        let keep_from = ring.len().saturating_sub(KEEP_RECENT_FUNDED);
        let slice = &ring.orders()[keep_from..];
        keep.extend(slice.iter().copied());
        slice.len()
    });

    let mut out: Vec<WorkOrderId> = Vec::with_capacity(MAX_PRUNE_PER_COMMIT);
    let mut seen: std::collections::BTreeSet<WorkOrderId> = std::collections::BTreeSet::new();

    if let Some(ring) = overflow_ring {
        for &id in ring.orders() {
            if out.len() >= MAX_PRUNE_PER_COMMIT {
                break;
            }
            if keep.contains(&id) || !seen.insert(id) {
                continue;
            }
            if crate::money::live_hold_in(&engine.world, id).is_none() {
                out.push(id);
            }
        }
    }

    if out.len() < MAX_PRUNE_PER_COMMIT
        && let Some(ring) = settled_ring
    {
        let overflow = ring.len().saturating_sub(KEEP_RECENT_FUNDED);
        for &id in ring.orders().iter().take(overflow) {
            if out.len() >= MAX_PRUNE_PER_COMMIT {
                break;
            }
            if keep.contains(&id) || !seen.insert(id) {
                continue;
            }
            if crate::money::live_hold_in(&engine.world, id).is_none() {
                out.push(id);
            }
        }
    }

    if out.len() < MAX_PRUNE_PER_COMMIT {
        let mut untracked_grace = KEEP_RECENT_FUNDED.saturating_sub(settled_kept);
        let mut cursor: Option<String> = None;
        let mut pages = 0;
        loop {
            if out.len() >= MAX_PRUNE_PER_COMMIT || pages >= crate::record::MAX_LIST_PAGES {
                break;
            }
            pages += 1;
            let Ok(page) = state.scan_family(
                &families.work_orders,
                cursor.as_deref(),
                crate::record::INDUSTRY_PAGE,
            ) else {
                break;
            };
            for entry in page.entries() {
                if out.len() >= MAX_PRUNE_PER_COMMIT {
                    break;
                }
                let order = entry.value();
                let id = order.id();
                if !order.state().is_terminal() || keep.contains(&id) || seen.contains(&id) {
                    continue;
                }
                if untracked_grace > 0 {
                    untracked_grace -= 1;
                    continue;
                }
                if crate::money::live_hold_in(&engine.world, id).is_none() && seen.insert(id) {
                    out.push(id);
                }
            }
            match page.next_after() {
                Some(next) => cursor = Some(next.to_string()),
                None => break,
            }
        }
    }

    out.into_iter().map(|id| id.to_string()).collect()
}

/// Parse server-authored `WO_PRUNABLE` terminal work order IDs.
fn prunable_ids_field(parameters: &serde_json::Map<String, Value>) -> Vec<WorkOrderId> {
    parameters
        .get(WO_PRUNABLE)
        .and_then(Value::as_array)
        .map(|arr| {
            arr.iter()
                .filter_map(Value::as_str)
                .filter_map(WorkOrderId::parse)
                .collect()
        })
        .unwrap_or_default()
}

/// CRIT-14: point-lookup `actor`'s open orders that are missing a live budget
/// hold (replaces the truncated 32-entry global scan denylist).
#[must_use]
fn unfunded_orders(engine: &Engine, families: &IndustryFamilies, actor: ObjId) -> Vec<String> {
    let Ok(orders) = open_orders_for(engine, families, actor) else {
        return Vec::new();
    };
    orders
        .into_iter()
        .filter(|order| crate::money::budget_missing_in(&engine.world, order))
        .map(|order| order.id().0.to_string())
        .collect()
}

/// CRIT-14: server-authored allowlist of open `Running | AwaitingDelivery`
/// orders belonging to `actor` whose budget hold is live (fail-closed on
/// truncated scans or unreadable state).
fn deliverable_orders(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
) -> Result<Vec<String>, ()> {
    let orders = open_orders_for(engine, families, actor)?;
    Ok(orders
        .into_iter()
        .filter(|order| {
            matches!(
                order.state(),
                WorkOrderState::Running | WorkOrderState::AwaitingDelivery
            ) && !crate::money::budget_missing_in(&engine.world, order)
        })
        .map(|order| order.id().to_string())
        .collect())
}

/// CRIT-15: server-authored map `order_id -> verified_live_hold_id` for `actor`'s
/// `Draft` work orders that pass ALL `@wo/submit` guards (requester, `Draft`,
/// live facility + `may_order` + `!is_facility_quarantined` + matching revisions,
/// non-drifted recipe digest AND pinned lines, and a live economy budget hold
/// matching `order.budget_account()` and `order_price`).
fn eligible_submit_holds(
    engine: &Engine,
    families: &IndustryFamilies,
    recipes: Option<&dyn crate::workorder::RecipeAuthority>,
    actor: ObjId,
) -> Result<serde_json::Map<String, Value>, ()> {
    let orders = open_orders_for(engine, families, actor)?;
    let Some(store) = engine.world.module_state::<crate::store::IndustryStore>() else {
        return Err(());
    };
    let mut map = serde_json::Map::new();
    for order in orders {
        if *order.state() != WorkOrderState::Draft {
            continue;
        }
        let Some(facility) = store.facility(order.facility()) else {
            continue;
        };
        if !crate::store::may_order(&engine.world, actor, facility)
            || store.is_facility_quarantined(order.facility())
            || facility.capacity_revision() != order.capacity_revision()
            || facility.policy_revision() != order.policy_revision()
            || store.drift_cancelled(order.id()).is_some()
        {
            continue;
        }
        let recipe_ok = recipes.is_some_and(|authority| {
            authority
                .resolve(
                    &engine.world,
                    order.recipe().pack(),
                    order.recipe().version(),
                    order.recipe().id(),
                )
                .is_some_and(|(published, pinned)| {
                    published.digest() == order.recipe().digest() && pinned == *order.pinned()
                })
        });
        if !recipe_ok {
            continue;
        }
        // P2-MOD-17: re-verify the budget account is an active currency account
        // belonging to the requester with a live payee at this facility.
        if crate::money::check_wo_accounts_in(
            &engine.world,
            order.requester(),
            order.budget_account(),
            facility.owner(),
        )
        .is_err()
        {
            continue;
        }
        let expected_amount = crate::money::order_price(&engine.world, &order);
        let Some(hold) = crate::money::live_hold_in(&engine.world, order.id()) else {
            continue;
        };
        if hold.id.0 == 0
            || hold.account != order.budget_account()
            || hold.amount != expected_amount
        {
            continue;
        }
        map.insert(order.id().to_string(), json!(hold.id.0));
    }
    Ok(map)
}

/// HIGH-35: deposits with a live `Running` extraction run that `actor` `acts_for`.
fn stoppable_runs(engine: &Engine, families: &IndustryFamilies, actor: ObjId) -> Vec<OreDepositId> {
    let state = engine.action_state();
    let mut out = Vec::new();
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_LIST_PAGES || out.len() >= MAX_DEPOSIT_CHOICES {
            break;
        }
        pages += 1;
        let Ok(page) = state.scan_family(
            &families.runs,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) else {
            return Vec::new();
        };
        for entry in page.entries() {
            if out.len() >= MAX_DEPOSIT_CHOICES {
                break;
            }
            let run = entry.value();
            if run.state() == RunState::Running
                && mush_economy::acts_for(&engine.world, actor, run.operator())
            {
                out.push(run.deposit());
            }
        }
        match page.next_after().map(ToString::to_string) {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    out.sort_unstable();
    out.dedup();
    out.truncate(MAX_DEPOSIT_CHOICES);
    out
}

/// HIGH-33: facilities `actor` (staff or owner via `acts_for`) may reclaim an
/// elapsed `Held` slot reservation at.
fn reclaimable_facilities(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
    staff: bool,
) -> Vec<ObjId> {
    let Some(store) = engine.world.module_state::<crate::store::IndustryStore>() else {
        return Vec::new();
    };
    let state = engine.action_state();
    let now = engine.world.world_ic_now();
    let mut out = Vec::new();
    for facility in store.facilities() {
        if out.len() >= MAX_DEPOSIT_CHOICES {
            break;
        }
        if !staff && !mush_economy::acts_for(&engine.world, actor, facility.owner()) {
            continue;
        }
        let Ok(key) = crate::facility::facility_capacity_key(facility.object()) else {
            continue;
        };
        let Ok(Some(book)) = state.get(&families.facility_books, &key) else {
            continue;
        };
        let has_elapsed = book.records().iter().any(|rec| {
            rec.state() == mush_core::ReservationState::Held
                && matches!(
                    rec.expires().checked_cmp(&now),
                    Ok(std::cmp::Ordering::Less | std::cmp::Ordering::Equal)
                )
                && crate::workorder::parse_wo_holder(rec.holder()).is_some_and(|wo_id| {
                    state
                        .get(&families.work_orders, &wo_id)
                        .ok()
                        .flatten()
                        .is_some_and(|order| {
                            !order.state().is_terminal() && order.facility() == facility.object()
                        })
                })
        });
        if has_elapsed {
            out.push(facility.object());
        }
    }
    out.sort_unstable();
    out.dedup();
    out
}

/// HIGH-37 / P2-MOD-48: claims eligible for `ClaimMove` — `Transferable`,
/// non-lapsed, authorizing contest state, `staff || acts_for(claim.holder())`,
/// and backed by a live, unencumbered, non-frozen E4 titled asset — mapped to
/// the live E4 `asset.title_owner` token so `mv()` cannot split claim tenure
/// from title.
///
/// Scans across `MAX_LIST_PAGES` and prioritizes claims whose E4
/// `asset.title_owner` already differs from `claim.holder()` (pending sync
/// after `@claim/transfer`) ahead of already-synced claims so >64 transferable
/// claims never silently truncate the targeted transfer out of the projection.
fn movable_claims_map(
    engine: &Engine,
    families: &IndustryFamilies,
    actor: ObjId,
    staff: bool,
) -> BTreeMap<ClaimId, String> {
    let Some(econ) = engine.world.module_state::<mush_economy::EconomyStore>() else {
        return BTreeMap::new();
    };
    let snap = econ.snapshot();
    let state = engine.action_state();
    let mut pending_sync: BTreeMap<ClaimId, String> = BTreeMap::new();
    let mut in_sync: BTreeMap<ClaimId, String> = BTreeMap::new();
    let mut cursor: Option<String> = None;
    let mut pages = 0;
    loop {
        if pages >= crate::record::MAX_LIST_PAGES || pending_sync.len() >= MAX_DEPOSIT_CHOICES {
            break;
        }
        pages += 1;
        let Ok(page) = state.scan_family(
            &families.claims,
            cursor.as_deref(),
            crate::record::INDUSTRY_PAGE,
        ) else {
            return BTreeMap::new();
        };
        for entry in page.entries() {
            if pending_sync.len() >= MAX_DEPOSIT_CHOICES {
                break;
            }
            let claim = entry.value();
            if claim.transferability() != Transferability::Transferable
                || claim.is_lapsed()
                || !claim.contest_state().authorizes()
            {
                continue;
            }
            if !staff && !mush_economy::acts_for(&engine.world, actor, claim.holder()) {
                continue;
            }
            let Some(asset) = snap.asset(claim.object()) else {
                continue;
            };
            if asset.frozen
                || !matches!(asset.lifecycle, mush_economy::AssetLifecycle::Active)
                || !asset.encumbrances.is_empty()
            {
                continue;
            }
            let owner_token = mush_economy::principal_token(&asset.title_owner).to_string();
            if asset.title_owner != *claim.holder() {
                pending_sync.insert(claim.id(), owner_token);
            } else if in_sync.len() < MAX_DEPOSIT_CHOICES {
                in_sync.insert(claim.id(), owner_token);
            }
        }
        match page.next_after().map(ToString::to_string) {
            Some(next) => cursor = Some(next),
            None => break,
        }
    }
    let mut out = pending_sync;
    for (id, owner) in in_sync {
        if out.len() >= MAX_DEPOSIT_CHOICES {
            break;
        }
        out.entry(id).or_insert(owner);
    }
    out
}

/// The transferable, unencumbered claims a non-staff actor may move the **holder**
/// of: those it holds or `acts_for` the holder of (E7c3 verify fold C4; HIGH-37).
#[must_use]
pub fn movable_claims(engine: &Engine, families: &IndustryFamilies, actor: ObjId) -> Vec<ClaimId> {
    movable_claims_map(engine, families, actor, false)
        .into_keys()
        .collect()
}

// ---- WS02-S4: the work-order draft offer's server-authored books ------------
//
// The `WoDraft` arm used to declare thirteen free parameters and nothing else:
// every one of them client-supplied, no facility gate, no recipe gate, and the
// command's three checks (owner/`acts_for`, quarantine, the per-requester cap)
// reachable only by typing `@wo/draft`. A direct offer submission met none of
// them. The three layers below are `ClaimFile`'s, applied here:
//
// 1. the **command** still refuses first, with its own diagnostics;
// 2. the **offer** refuses to exist at all for an actor with no facility to
//    draft at — the same nothing a verb that does not exist projects, so the
//    projection is not a facility-existence oracle either;
// 3. the **books** ride the offer's fixed parameters, which `merge_parameters`
//    refuses to let a submitter collide with, so `wo_draft` re-derives the
//    drafter's authority from the offer that produced the invocation instead of
//    trusting the parameters beside it.

/// One published recipe, reduced to what an offer has to carry: its key, the
/// hash of its pinned lines, and the facility capabilities it needs.
#[derive(Clone, Debug, Eq, PartialEq)]
pub struct CatalogEntry {
    /// `"<pack>/<version>/<id>"`.
    pub key: String,
    /// The 32-hex prefix of the pinned lines' canonical hash.
    pub hash: String,
    /// The pack digest the authority publishes for it — the value `wo_draft`
    /// pins on the `RecipeRef`, read from here and never from the client.
    pub digest: DefinitionDigest,
    /// What a facility must offer to run it.
    pub requires: std::collections::BTreeSet<CanonicalId>,
}

/// The four books one `WoDraft` offer publishes, and whether the recipe book
/// left anything out.
#[derive(Clone, Debug, Default)]
pub struct WoOfferBooks {
    /// `id → {slots, capacity_revision, policy_revision, capabilities}`.
    pub facilities: serde_json::Map<String, Value>,
    /// The drafter's live endpoints, ascending.
    pub endpoints: Vec<u64>,
    /// The drafter's own active accounts, ascending.
    pub accounts: Vec<u64>,
    /// `"<pack>/<version>/<id>" → {hash, digest}` — the 32-hex pinned hash and
    /// the 64-hex pack digest, both the authority's.
    pub recipes: serde_json::Map<String, Value>,
    /// Whether a cap bit — [`MAX_OFFERED_RECIPES`] or
    /// [`MAX_WO_OFFER_BOOK_BYTES`].
    pub truncated: bool,
}

/// The 32-hex identity of one pinned recipe, the value the recipe book carries.
///
/// # Errors
/// [`ActionError`] if the pinned lines will not canonicalize inside
/// `MAX_ACTION_PARAMETER_BYTES` — which a constructed [`PinnedRecipe`] cannot do.
pub fn pinned_hash(pinned: &PinnedRecipe) -> Result<String, ActionError> {
    let value =
        serde_json::to_value(pinned).map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
    let hash = CanonicalHash::for_canonical_value(
        "industry.pinned",
        1,
        &value,
        MAX_ACTION_PARAMETER_BYTES,
    )
    .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
    Ok(hash.to_hex().chars().take(32).collect())
}

/// The published catalog, reduced to [`CatalogEntry`] rows in key order.
///
/// Deterministic: the authority answers `(pack, version, id)` order and this
/// sorts on the rendered key anyway, so two walks of one unchanged world produce
/// the identical vector — which is what makes the offer's cache and its
/// byte-identical projections true rather than hopeful.
#[must_use]
pub fn catalog_entries(
    recipes: &dyn crate::workorder::RecipeAuthority,
    world: &World,
) -> Vec<CatalogEntry> {
    let mut out: Vec<CatalogEntry> = recipes
        .catalog(world)
        .into_iter()
        .filter_map(|(reference, pinned)| {
            Some(CatalogEntry {
                key: recipe_key(&reference),
                hash: pinned_hash(&pinned).ok()?,
                digest: reference.digest(),
                requires: pinned.requires().clone(),
            })
        })
        .collect();
    out.sort_by(|left, right| left.key.cmp(&right.key));
    out.dedup_by(|left, right| left.key == right.key);
    out
}

/// The book key one recipe reference is spelled under.
#[must_use]
pub fn recipe_key(reference: &RecipeRef) -> String {
    recipe_book_key(reference.pack(), reference.version(), reference.id())
}

/// The same key, spelled from the parts a submission carries — `wo_draft` has no
/// [`RecipeRef`] to ask until it has read the digest out of the book this key
/// finds. One function so the projection's spelling and the prepare's cannot
/// drift apart.
#[must_use]
fn recipe_book_key(pack: &CanonicalId, version: u32, id: &CanonicalId) -> String {
    format!("{}/{version}/{}", pack.as_str(), id.as_str())
}

/// **The facilities this actor may draft at right now**: staff, the owner, or a
/// principal the actor `acts_for` — `commands.rs`'s own predicate, minus the
/// quarantined ones, bounded at [`MAX_WO_OFFER_FACILITIES`].
///
/// An empty answer is what makes the offer disappear, so a stranger sees exactly
/// what an actor looking at a facility that does not exist sees.
#[must_use]
pub fn draftable_facilities(
    engine: &Engine,
    actor: ObjId,
    staff: bool,
) -> Vec<crate::facility::FacilityRecord> {
    let Some(store) = engine.world.module_state::<crate::store::IndustryStore>() else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for facility in store.facilities() {
        if out.len() >= MAX_WO_OFFER_FACILITIES {
            break;
        }
        // R4: a facility whose capacity book was lost authorizes nobody — the
        // command's refusal, in the shape the offer can express it.
        if store.is_facility_quarantined(facility.object()) {
            continue;
        }
        // Doc 39 cut IN.3 (Q-39-30): a Public facility is in every account holder's book.
        if !(staff || crate::store::may_order(&engine.world, actor, facility)) {
            continue;
        }
        out.push(facility.clone());
    }
    out
}

/// Build the four books for one drafter, from the facilities they may draft at
/// and the hashed catalog.
///
/// The recipe book is scoped to what those facilities can actually run, sorted,
/// and cut at [`MAX_OFFERED_RECIPES`] or [`MAX_WO_OFFER_BOOK_BYTES`], whichever
/// bites first. A recipe outside the cut is undraftable and refuses with the
/// byte-identical `WO_REFUSED`; [`WoOfferBooks::truncated`] and the log line the
/// offer emits are how an operator learns that is why.
#[must_use]
pub fn wo_offer_books(
    engine: &Engine,
    actor: ObjId,
    facilities: &[crate::facility::FacilityRecord],
    catalog: &[CatalogEntry],
) -> WoOfferBooks {
    let mut books = WoOfferBooks::default();
    for facility in facilities {
        let facility_accounts = facility_drafter_accounts(&engine.world, actor, facility.owner());
        books.facilities.insert(
            facility.object().0.to_string(),
            json!({
                "slots": facility.maximum_slots(),
                "capacity_revision": facility.capacity_revision(),
                "policy_revision": facility.policy_revision(),
                "capabilities": facility
                    .capabilities()
                    .iter()
                    .map(CanonicalId::as_str)
                    .collect::<Vec<_>>(),
                "accounts": facility_accounts,
            }),
        );
    }
    books.endpoints = mush_inventory::live_endpoints(&engine.world, actor)
        .into_iter()
        .take(MAX_WO_OFFER_ENDPOINTS)
        .map(|vault| vault.0)
        .collect();
    books.accounts = drafter_accounts(&engine.world, actor, facilities);
    let mut bytes = 0_usize;
    for entry in catalog {
        if !facilities
            .iter()
            .any(|facility| facility.offers(&entry.requires))
        {
            continue;
        }
        if books.recipes.len() >= MAX_OFFERED_RECIPES {
            books.truncated = true;
            break;
        }
        // The row's own weight, quotes and separators included — cheap, and it
        // bounds the book on the axis the offer's canonical limit cares about.
        let digest = entry.digest.to_hex();
        let weight = entry.key.len() + entry.hash.len() + digest.len() + 24;
        if bytes + weight > MAX_WO_OFFER_BOOK_BYTES {
            books.truncated = true;
            break;
        }
        bytes += weight;
        books.recipes.insert(
            entry.key.clone(),
            json!({ "hash": entry.hash.clone(), "digest": digest }),
        );
    }
    books
}

/// The drafter's **own** active `InstrumentKind::Currency` accounts that have a
/// valid payee at `facility_owner` (`money::check_wo_accounts_in`, P2-MOD-17).
#[must_use]
fn facility_drafter_accounts(
    world: &World,
    actor: ObjId,
    facility_owner: &PrincipalId,
) -> Vec<u64> {
    let owner = PrincipalId::Object(actor);
    let Some(store) = world.module_state::<mush_economy::EconomyStore>() else {
        return Vec::new();
    };
    let mut out: Vec<u64> = Vec::new();
    for account in store.snapshot().accounts_of(&owner) {
        if out.len() >= MAX_WO_OFFER_ACCOUNTS {
            break;
        }
        if crate::money::check_wo_accounts_in(world, &owner, account.id, facility_owner).is_ok() {
            out.push(account.id.0);
        }
    }
    out.sort_unstable();
    out
}

/// The drafter's **own** active `InstrumentKind::Currency` accounts accepted by
/// `money::check_wo_accounts_in` for at least one offered facility (P2-MOD-17).
#[must_use]
fn drafter_accounts(
    world: &World,
    actor: ObjId,
    facilities: &[crate::facility::FacilityRecord],
) -> Vec<u64> {
    let owner = PrincipalId::Object(actor);
    let Some(store) = world.module_state::<mush_economy::EconomyStore>() else {
        return Vec::new();
    };
    let mut out: Vec<u64> = Vec::new();
    for account in store.snapshot().accounts_of(&owner) {
        if out.len() >= MAX_WO_OFFER_ACCOUNTS {
            break;
        }
        if facilities.iter().any(|facility| {
            crate::money::check_wo_accounts_in(world, &owner, account.id, facility.owner()).is_ok()
        }) {
            out.push(account.id.0);
        }
    }
    out.sort_unstable();
    out
}

/// Everything one `WoDraft` submission's **books** say about the facility and the
/// recipe it names — every number the order goes on to pin, read off the offer
/// the projection minted rather than off the parameters beside it.
#[derive(Clone, Debug)]
struct DraftAuthority {
    /// The facility's own concurrent-slot cap.
    facility_slots: u32,
    /// The facility's capacity staleness stamp.
    capacity_revision: u64,
    /// The facility's policy staleness stamp.
    policy_revision: u64,
    /// What the facility can run, for the `requires` subset test.
    capabilities: std::collections::BTreeSet<CanonicalId>,
    /// The drafter's active currency accounts that match a valid payee at THIS
    /// facility (P2-MOD-17).
    accounts: Vec<u64>,
    /// The authority's published pack digest for the named recipe.
    digest: DefinitionDigest,
    /// The 32-hex canonical hash of the authority's pinned lines.
    pinned_hash: String,
}

/// **The draft's structural gate** — `file()`'s shape, for the facility instead
/// of the issuer: re-derive the drafter's authority from the offer that produced
/// this invocation rather than from the parameters beside it.
///
/// A `prepare_authoritative` provider gets no world, so it cannot ask `acts_for`
/// anything. What it can do is refuse a facility or a recipe the projection that
/// minted this offer did not publish, and **read the numbers out of the books
/// instead of off the wire** — a submitter cannot reach either, because
/// `merge_parameters` refuses a supplied key that collides with a fixed one.
/// Every refusal is the byte-identical `WO_REFUSED`.
///
/// ---- WS02-S5: the books are the source, not a cross-check ----
///
/// S4 published these books and compared them against client-supplied
/// `facility_slots`, `capacity_revision`, `policy_revision` and `digest`. That
/// left the one line nobody compared — `pinned` — free, and `pinned` is what
/// `wo_deliver` mints from. Those four parameters are gone from the projection
/// now (so `ProjectedParameterSchema::validate` refuses a submission that even
/// mentions one) and this function *returns* them, so the only way a number
/// reaches a `WorkOrder` is through a book the server wrote.
///
/// The staff shortcut went with them. It could only ever have skipped straight
/// past values that no longer exist to skip to; staff authority is expressed by
/// `draftable_facilities` putting **every** facility in a staff drafter's book,
/// which is where it belonged.
fn wo_draft_authority(
    parameters: &serde_json::Map<String, Value>,
    actor: ObjId,
    facility: ObjId,
    recipe_key: &str,
) -> Result<DraftAuthority, ActionError> {
    let refused = || error(ActionErrorCode::Unauthorized, WO_REFUSED);
    // The offer was projected to *this* actor: a replayed invocation cannot carry
    // one drafter's books under another drafter's name.
    let drafter = parameters
        .get(WO_DRAFTER)
        .and_then(Value::as_u64)
        .and_then(|id| u32::try_from(id).ok())
        .map(ObjId);
    if drafter != Some(actor) {
        return Err(refused());
    }
    let row = parameters
        .get(WO_FACILITIES)
        .and_then(Value::as_object)
        .and_then(|book| book.get(&facility.0.to_string()))
        .and_then(Value::as_object)
        .ok_or_else(refused)?;
    // The staleness stamps and the slot cap are the record's, full stop: an offer
    // route could otherwise pin a 1-slot facility as an 8-slot one, or pin
    // revisions that never existed so the submit's drift check could not fire.
    let facility_slots = row
        .get("slots")
        .and_then(Value::as_u64)
        .and_then(|slots| u32::try_from(slots).ok())
        .filter(|slots| *slots >= 1 && *slots <= crate::facility::MAX_FACILITY_SLOTS)
        .ok_or_else(refused)?;
    let capacity_revision = row
        .get("capacity_revision")
        .and_then(Value::as_u64)
        .filter(|revision| *revision >= 1)
        .ok_or_else(refused)?;
    let policy_revision = row
        .get("policy_revision")
        .and_then(Value::as_u64)
        .filter(|revision| *revision >= 1)
        .ok_or_else(refused)?;
    let capabilities = row
        .get("capabilities")
        .and_then(Value::as_array)
        .ok_or_else(refused)?
        .iter()
        .map(|entry| {
            entry
                .as_str()
                .and_then(|id| CanonicalId::new(id).ok())
                .ok_or_else(refused)
        })
        .collect::<Result<std::collections::BTreeSet<CanonicalId>, ActionError>>()?;
    let accounts = row
        .get("accounts")
        .and_then(Value::as_array)
        .ok_or_else(refused)?
        .iter()
        .map(|entry| entry.as_u64().ok_or_else(refused))
        .collect::<Result<Vec<u64>, ActionError>>()?;
    let recipe = parameters
        .get(WO_RECIPES)
        .and_then(Value::as_object)
        .and_then(|book| book.get(recipe_key))
        .and_then(Value::as_object)
        .ok_or_else(refused)?;
    let pinned_hash = recipe
        .get("hash")
        .and_then(Value::as_str)
        .ok_or_else(refused)?
        .to_owned();
    let digest = recipe
        .get("digest")
        .and_then(Value::as_str)
        .and_then(|hex| DefinitionDigest::from_hex(hex).ok())
        .ok_or_else(refused)?;
    Ok(DraftAuthority {
        facility_slots,
        capacity_revision,
        policy_revision,
        capabilities,
        accounts,
        digest,
        pinned_hash,
    })
}

impl IndustryProvider {
    fn parameters<'i>(
        &self,
        invocation: &'i ActionInvocation,
    ) -> Result<&'i serde_json::Map<String, Value>, ActionError> {
        if invocation.subject() != &PerceivedRef::SelfActor || !invocation.targets().is_empty() {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                "an industry action is self-scoped and takes no targets",
            ));
        }
        invocation.parameters().as_object().ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                "industry parameters must be an object",
            )
        })
    }

    /// The hashed catalog and the revision it was walked at, from the cache when
    /// no pack has been published since.
    ///
    /// A poisoned lock is not a crash on the one task that must never panic: the
    /// walk simply happens again, which is slower and just as correct.
    fn catalog_book(&self, world: &World) -> (u64, std::sync::Arc<Vec<CatalogEntry>>) {
        let Some(recipes) = self.recipes.as_ref() else {
            return (0, std::sync::Arc::new(Vec::new()));
        };
        let revision = recipes.catalog_revision(world);
        if let Ok(guard) = self.catalog.lock()
            && let Some((cached, book)) = guard.as_ref()
            && *cached == revision
        {
            return (revision, std::sync::Arc::clone(book));
        }
        let book = std::sync::Arc::new(catalog_entries(recipes.as_ref(), world));
        if let Ok(mut guard) = self.catalog.lock() {
            *guard = Some((revision, std::sync::Arc::clone(&book)));
        }
        (revision, book)
    }

    /// Say once per pack publish that a drafter's recipe book was cut short —
    /// the operator-facing half of the truncation, which no player sees.
    fn warn_truncated(&self, revision: u64, actor: ObjId, offered: usize) {
        let Ok(mut guard) = self.truncation_warned.lock() else {
            return;
        };
        if *guard == Some(revision) {
            return;
        }
        *guard = Some(revision);
        tracing::warn!(
            target: "industry",
            actor = actor.0,
            offered,
            cap = MAX_OFFERED_RECIPES,
            bytes = MAX_WO_OFFER_BOOK_BYTES,
            "industry: a work-order draft offer's recipe book was truncated; \
             recipes past the cut cannot be drafted"
        );
    }
}

impl ActionProvider for IndustryProvider {
    fn validate_invocation(&self, invocation: &ActionInvocation) -> Result<(), ActionError> {
        self.parameters(invocation).map(|_| ())
    }

    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &LegalActionQuery,
        engine: &Engine,
    ) -> Result<Option<mush_core::ProviderOfferDraft>, ActionError> {
        let SubjectKey::Object { id: subject } = query.truth_subject() else {
            return Ok(None);
        };
        if action != &self.action
            || query.actor() != *subject
            || query.projected_subject() != &PerceivedRef::SelfActor
        {
            return Ok(None);
        }
        let actor = query.actor();
        let staff = crate::store::is_staff(&engine.world, actor);
        let mut parameters = Vec::new();
        // The `ClaimFile` offer's server-authored authority list and unclaimed
        // claim-title object map, published below as fixed parameters so
        // `prepare_authoritative` can re-check them.
        let mut claim_issuers: Vec<String> = Vec::new();
        let mut claim_file_objects: Option<serde_json::Map<String, Value>> = None;
        // The `WoDraft` offer's server-authored books, published the same way and
        // for the same reason.
        let mut wo_books: Option<WoOfferBooks> = None;
        // Doc 20 cut SM.6: the one server-authored system opening (§3.4), and
        // the contest offer's administrable union (§9.6), published below as
        // fixed parameters.
        let mut system_opening: Option<crate::seams::SystemOpening> = None;
        let mut contest_binding: Option<Box<ClaimContestBinding>> = None;
        // Doc 20 cut SM.10: the one server-authored tenure act (§9).
        let mut tenure_act: Option<crate::seams::TenureAct> = None;
        // CRIT-15 / CRIT-14 / HIGH-33 / HIGH-35 / HIGH-37 server-authored bindings.
        let mut claim_move_allowed: Option<serde_json::Map<String, Value>> = None;
        let mut extract_stop_deposits: Option<Vec<String>> = None;
        let mut wo_submit_holds: Option<serde_json::Map<String, Value>> = None;
        let mut wo_deliverable: Option<Vec<String>> = None;
        let mut wo_reclaim_facilities: Option<Vec<u32>> = None;
        let mut wo_prunable: Option<Vec<String>> = None;
        match self.verb {
            IndustryVerb::ClaimTenure => {
                // Doc 20 §9, D-20-12 (cut SM.10): every actor — staff included,
                // whose own tenure tools are `@claim` — is offered exactly the
                // ONE act the composed authority vouches for, or nothing. The
                // row rides as a fixed parameter below; its receipt is the only
                // `Choice`. The block place must be a live object: this is the
                // one seam on the prepared path that holds a world (the
                // prepare re-checks every claim and deposit against it).
                let Some(act) = self
                    .tenure
                    .as_ref()
                    .and_then(|tenure| tenure.next_tenure(engine, actor))
                else {
                    return Ok(None);
                };
                if act.actor != actor || engine.world.get(act.place).is_none() {
                    return Ok(None);
                }
                parameters.push(parameter(
                    "receipt",
                    true,
                    mush_core::ProjectedParameterKind::Choice {
                        choices: vec![act.receipt.to_string()],
                    },
                )?);
                tenure_act = Some(act);
            }
            IndustryVerb::DepositOpen if !staff => {
                // Opening an ore body is a staff act: it credits a pool from
                // nothing, which is the one thing no player may do. **Doc 20
                // §3.4, D-20-5 (cut SM.6):** the one exception is a composed
                // system opener — a site clerk on the port tick — admitted for
                // exactly the ONE server-authored opening it makes next, carried
                // as a fixed parameter `merge_parameters` will not let a
                // submission overwrite, with the receipt its only `Choice`.
                let Some(opening) = self
                    .opener
                    .as_ref()
                    .and_then(|opener| opener.next_opening(engine, actor))
                else {
                    return Ok(None);
                };
                parameters.push(parameter(
                    "receipt",
                    true,
                    mush_core::ProjectedParameterKind::Choice {
                        choices: vec![opening.receipt.to_string()],
                    },
                )?);
                system_opening = Some(opening);
            }
            IndustryVerb::DepositOpen => {
                parameters.push(integer("place", 0, i64::from(u32::MAX))?);
                parameters.push(text("commodity", MAX_COMMODITY_BYTES)?);
                parameters.push(integer("grade", 0, i64::from(mush_inventory::MAX_GRADE))?);
                parameters.push(integer("accessibility", 0, i64::from(MAX_ACCESSIBILITY))?);
                parameters.push(text("grade_class", MAX_BAND_BYTES)?);
                parameters.push(text("reserve_class", MAX_BAND_BYTES)?);
                parameters.push(text("curve", MAX_CURVE_BYTES)?);
                parameters.push(text("endpoint", 32)?);
                parameters.push(integer(
                    "reserve",
                    1,
                    i64::try_from(MAX_ORE_RESERVE).unwrap_or(i64::MAX),
                )?);
            }
            IndustryVerb::DepositAccess => {
                if !staff {
                    return Ok(None);
                }
                parameters.push(text("deposit", 32)?);
                parameters.push(integer("accessibility", 0, i64::from(MAX_ACCESSIBILITY))?);
                parameters.push(text("event", MAX_REASON_BYTES)?);
            }
            IndustryVerb::ClaimFile => {
                parameters.push(text("subject", 40)?);
                // ---- The issuer gate, layer 2: the offer itself ----
                //
                // Free text here let any actor file tenure in any government's
                // name. Staff may still name any authority by token; every other
                // actor is offered a `Choice` over exactly the organizations it
                // `acts_for`, so a forged issuer is refused by
                // `ProjectedParameterSchema::validate` before the provider runs.
                // An actor who speaks for nobody gets **no offer at all** — the
                // same nothing an actor sees for a verb that does not exist, so
                // the projection is not an org-membership oracle either.
                if staff {
                    parameters.push(text("issuer", 64)?);
                } else {
                    claim_issuers = issuable_authorities(engine, actor)
                        .iter()
                        .map(|who| mush_economy::principal_token(who).to_string())
                        .collect();
                    if claim_issuers.is_empty() {
                        return Ok(None);
                    }
                    parameters.push(parameter(
                        "issuer",
                        true,
                        mush_core::ProjectedParameterKind::Choice {
                            choices: claim_issuers.clone(),
                        },
                    )?);
                }
                claim_file_objects = Some(unclaimed_claim_objects(
                    engine,
                    &self.families,
                    actor,
                    staff,
                    &self.claim_catalog,
                ));
                parameters.push(text("holder", 64)?);
                parameters.push(integer("object", 0, i64::from(u32::MAX))?);
                parameters.push(text("exclusivity", 16)?);
                parameters.push(integer("priority", 0, i64::from(MAX_CLAIM_PRIORITY))?);
                parameters.push(integer("term", i64::MIN, i64::MAX)?);
                parameters.push(text("transferability", 16)?);
            }
            IndustryVerb::ClaimMove => {
                // E7c3 verify fold C4 + HIGH-37: pre-check Transferable, non-lapsed,
                // authorizing contest state, holder/staff authority, AND live
                // unencumbered E4 asset, binding each claim ID to its live E4
                // `asset.title_owner` token so `mv()` cannot split tenure from title.
                let allowed_map = movable_claims_map(engine, &self.families, actor, staff);
                if allowed_map.is_empty() {
                    return Ok(None);
                }
                let mut fixed_map = serde_json::Map::new();
                for (cid, owner_token) in &allowed_map {
                    fixed_map.insert(cid.to_string(), json!(owner_token));
                }
                if staff {
                    parameters.push(text("claim", 32)?);
                } else {
                    parameters.push(parameter(
                        "claim",
                        true,
                        mush_core::ProjectedParameterKind::Choice {
                            choices: allowed_map.keys().map(ToString::to_string).collect(),
                        },
                    )?);
                }
                claim_move_allowed = Some(fixed_map);
                parameters.push(text("holder", 64)?);
                parameters.push(integer("revision", 1, i64::MAX)?);
            }
            IndustryVerb::ClaimContest => {
                // E7c3 verify fold C1: the whole contest path — suspend, seize,
                // contest, release — is gated here, the seam that has `&Engine`
                // (`prepare_authoritative` gets no world). Staff may contest any
                // claim by id; every other actor is offered a `Choice` only over
                // the claims whose `issuer()` its principal `acts_for`, so naming
                // a foreign claim is refused identically whether it exists or not,
                // and no griefer can forge an issuer's suspension or seizure or
                // undo a real authority's.
                //
                // Doc 20 §9.6, D-20-12 (cut SM.6): the non-staff `Choice` is the
                // union of the issuer's own claims and the composed jurisdiction
                // row (by default every claim over a deposit whose jurisdiction
                // the actor acts for), published again as the fixed
                // `CLAIM_ADMINISTRABLE` list `contest()` re-checks.
                if staff {
                    parameters.push(text("claim", 32)?);
                    let (pledged, disputed, pledged_truncated, disputed_truncated) =
                        claim_contest_encumbrances(engine, &self.families, None);
                    contest_binding = Some(Box::new(ClaimContestBinding {
                        claims: Vec::new(),
                        no_lift: Vec::new(),
                        pledged,
                        disputed,
                        pledged_truncated,
                        disputed_truncated,
                    }));
                } else {
                    let issuer_claims = administrable_claims(engine, &self.families, actor);
                    let jur_claims: std::collections::BTreeSet<ClaimId> = self
                        .jurisdiction
                        .claims(engine, &self.families, actor)
                        .into_iter()
                        .collect();
                    let mut candidate_ids = issuer_claims;
                    candidate_ids.extend(jur_claims.iter().copied());
                    candidate_ids.sort_unstable();
                    candidate_ids.dedup();
                    let state = engine.action_state();
                    let mut claims = Vec::new();
                    let mut no_lift = Vec::new();
                    for id in candidate_ids {
                        if claims.len() >= MAX_DEPOSIT_CHOICES {
                            break;
                        }
                        let Ok(Some(claim)) = state.get(&self.families.claims, &id) else {
                            continue;
                        };
                        let dep_jur = claim_deposit_jurisdiction(state, &self.families, claim);
                        let has_jur = jur_claims.contains(&id)
                            || dep_jur.as_ref().is_some_and(|gov| {
                                mush_economy::acts_for(&engine.world, actor, gov)
                            });
                        match non_staff_contest_access(
                            &engine.world,
                            claim,
                            dep_jur.as_ref(),
                            actor,
                            has_jur,
                        ) {
                            NonStaffContestAccess::Denied => {}
                            NonStaffContestAccess::NonReopeningOnly => {
                                claims.push(id);
                                no_lift.push(id.to_string());
                            }
                            NonStaffContestAccess::Full => {
                                claims.push(id);
                            }
                        }
                    }
                    if claims.is_empty() {
                        return Ok(None);
                    }
                    let (pledged, disputed, pledged_truncated, disputed_truncated) =
                        claim_contest_encumbrances(engine, &self.families, Some(&claims));
                    let choices: Vec<String> = claims.iter().map(ToString::to_string).collect();
                    parameters.push(parameter(
                        "claim",
                        true,
                        mush_core::ProjectedParameterKind::Choice {
                            choices: choices.clone(),
                        },
                    )?);
                    contest_binding = Some(Box::new(ClaimContestBinding {
                        claims: choices,
                        no_lift,
                        pledged,
                        disputed,
                        pledged_truncated,
                        disputed_truncated,
                    }));
                }
                parameters.push(text("state", 16)?);
                parameters.push(integer("revision", 1, i64::MAX)?);
                parameters.push(parameter(
                    "contract",
                    false,
                    mush_core::ProjectedParameterKind::Integer {
                        minimum: 0,
                        maximum: i64::MAX,
                    },
                )?);
                // Doc 20 §9.4 (cut SM.6, the seize-transfers-tenure fix): a
                // **staff** seizure may name the holder the claim passes to,
                // and the discovery stamp it carries. Never on the non-staff
                // offer: an issuer or jurisdiction agent may suspend or seize
                // (it administers the paper), but naming a holder rewrites
                // `record.holder` with no title, transferability or pledge
                // check — the split ClaimMove's own gate (fold C4) exists to
                // prevent. SM.10's contest carries its challenger as a
                // server-authored row of its own; `contest()` refuses a
                // non-staff holder structurally.
                if staff {
                    parameters.push(parameter(
                        "holder",
                        false,
                        mush_core::ProjectedParameterKind::Text { maximum_bytes: 64 },
                    )?);
                    parameters.push(parameter(
                        "discovered",
                        false,
                        mush_core::ProjectedParameterKind::Integer {
                            minimum: 0,
                            maximum: i64::MAX,
                        },
                    )?);
                }
            }
            IndustryVerb::ExtractStart | IndustryVerb::ExtractCycle => {
                let operator = PrincipalId::Object(actor);
                let bodies = authorized_deposits(engine, &self.families, actor, &operator);
                if bodies.is_empty() {
                    // No authorized body: **no offer at all**. A viewer whose
                    // licence lapsed sees exactly what a viewer who never had
                    // one sees, and both see what a viewer looking at a body
                    // that does not exist sees.
                    return Ok(None);
                }
                parameters.push(parameter(
                    "deposit",
                    true,
                    mush_core::ProjectedParameterKind::Choice {
                        choices: bodies.iter().map(ToString::to_string).collect(),
                    },
                )?);
                if self.verb == IndustryVerb::ExtractStart {
                    // The destination is a `Choice` over the actor's own live
                    // endpoints, on cut 2's exact pattern, for a reason that is
                    // not decoration: `mint_origin` CREATES matter, so a free
                    // text field would let an operator mint lots into somebody
                    // else's vault — a gift they cannot refuse and, at 512 lots
                    // per endpoint, a denial they cannot undo. An actor with no
                    // live endpoint of their own gets no offer at all.
                    let endpoints = mush_inventory::live_endpoints(&engine.world, actor);
                    if endpoints.is_empty() {
                        return Ok(None);
                    }
                    parameters.push(parameter(
                        "endpoint",
                        true,
                        mush_core::ProjectedParameterKind::Choice {
                            choices: endpoints.iter().map(|vault| vault.0.to_string()).collect(),
                        },
                    )?);
                }
            }
            IndustryVerb::ExtractStop => {
                // HIGH-35: gate `ExtractStop` on staff OR live `Running` runs
                // whose `operator()` this actor `acts_for`.
                if staff {
                    parameters.push(text("deposit", 32)?);
                    extract_stop_deposits = Some(Vec::new());
                } else {
                    let runs = stoppable_runs(engine, &self.families, actor);
                    if runs.is_empty() {
                        return Ok(None);
                    }
                    let choices: Vec<String> = runs.iter().map(ToString::to_string).collect();
                    parameters.push(parameter(
                        "deposit",
                        true,
                        mush_core::ProjectedParameterKind::Choice {
                            choices: choices.clone(),
                        },
                    )?);
                    extract_stop_deposits = Some(choices);
                }
            }
            IndustryVerb::WoDraft => {
                let facilities = draftable_facilities(engine, actor, staff);
                if facilities.is_empty() {
                    return Ok(None);
                }
                // CRIT-14: fail closed if work-order scan truncated, and count
                // open orders via point lookup (`open_orders_for`).
                let Ok(open_orders) = open_orders_for(engine, &self.families, actor) else {
                    return Ok(None);
                };
                if open_orders.len() >= crate::workorder::MAX_WORK_ORDERS_PER_REQUESTER {
                    return Ok(None);
                }
                let (revision, catalog) = self.catalog_book(&engine.world);
                let books = wo_offer_books(engine, actor, &facilities, &catalog);
                if books.recipes.is_empty() {
                    return Ok(None);
                }
                if books.truncated {
                    self.warn_truncated(revision, actor, books.recipes.len());
                }
                wo_books = Some(books);
                wo_prunable = Some(prunable_terminal_work_orders(engine, &self.families));
                parameters.push(integer("facility", 0, i64::from(u32::MAX))?);
                parameters.push(text("pack", 64)?);
                parameters.push(integer("version", 1, i64::from(u32::MAX))?);
                parameters.push(text("recipe", 64)?);
                parameters.push(integer(
                    "quantity",
                    1,
                    i64::from(crate::workorder::MAX_WORK_ORDER_QUANTITY),
                )?);
                parameters.push(integer("account", 0, i64::MAX)?);
                parameters.push(integer("source", 0, i64::MAX)?);
                parameters.push(integer("destination", 0, i64::MAX)?);
                parameters.push(text("beneficiary", 64)?);
                parameters.push(text("pinned", 4096)?);
            }
            IndustryVerb::WoSubmit => {
                // CRIT-15: bind every eligible draft order server-side to its
                // verified live `HoldId`, authz, quarantine, facility revisions,
                // and non-drifted recipe digest + pinned lines.
                let Ok(holds) =
                    eligible_submit_holds(engine, &self.families, self.recipes.as_deref(), actor)
                else {
                    return Ok(None);
                };
                if holds.is_empty() {
                    return Ok(None);
                }
                wo_submit_holds = Some(holds);
                parameters.push(text("order", 32)?);
                parameters.push(integer("hold", 0, i64::MAX)?);
            }
            IndustryVerb::WoDeliver => {
                // CRIT-14: server-authored allowlist of funded open orders via
                // point lookups (fails closed on truncation; replaces 32-entry denylist).
                let Ok(allowed) = deliverable_orders(engine, &self.families, actor) else {
                    return Ok(None);
                };
                if allowed.is_empty() {
                    return Ok(None);
                }
                wo_deliverable = Some(allowed);
                wo_prunable = Some(prunable_terminal_work_orders(engine, &self.families));
                parameters.push(text("order", 32)?);
            }
            IndustryVerb::WoCancel | IndustryVerb::WoRestamp => {
                if self.verb == IndustryVerb::WoCancel {
                    wo_prunable = Some(prunable_terminal_work_orders(engine, &self.families));
                }
                parameters.push(text("order", 32)?);
                if self.verb == IndustryVerb::WoRestamp {
                    parameters.push(text("policy", 64)?);
                }
            }
            IndustryVerb::WoReclaim => {
                // HIGH-33: operator manual reclaim of elapsed facility slot
                // reservations (staff or facility owner via `acts_for`).
                let facilities = reclaimable_facilities(engine, &self.families, actor, staff);
                if facilities.is_empty() {
                    return Ok(None);
                }
                wo_reclaim_facilities = Some(facilities.into_iter().map(|id| id.0).collect());
                wo_prunable = Some(prunable_terminal_work_orders(engine, &self.families));
                parameters.push(integer("facility", 0, i64::from(u32::MAX))?);
            }
            IndustryVerb::WoAdvance => {
                // The production advance is **not** player-offered: it enters only
                // through the schedule source's adapter `plan`, on the scheduler
                // principal. No offer at all.
                return Ok(None);
            }
        }
        let definitions = engine.registry.definitions().ok_or_else(|| {
            error(
                ActionErrorCode::Integrity,
                "industry definition registry is unavailable",
            )
        })?;
        let mut guards = engine
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry guard registry is unavailable",
                )
            })?;
        guards
            .add_definition(action.clone(), definitions)
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry definition guard is unavailable",
                )
            })?;
        let (label, help) = self.verb.label();
        // ---- E7r1 fold D4: the delivery offer's unfunded list ----
        //
        // Server-authored, computed HERE because this is the only place on the
        // prepared path that holds a world, and unforgeable because
        // `merge_parameters` refuses a submitted key that collides with a fixed one.
        // `wo_deliver` refuses any order it names, so a direct offer submission can no
        // longer materialise output for an order whose budget reservation vanished —
        // the hole R1's own comment believed the `hold != 0` check had closed.
        let mut fixed = json!({ "now": engine.world.world_ic_now() });
        // Doc 39 cut IN.3 (Q-39-29): the cancel reads the same list — an order whose budget
        // vanished is past no cutoff, so its exit stays open.
        if matches!(self.verb, IndustryVerb::WoDeliver | IndustryVerb::WoCancel)
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(
                crate::money::UNFUNDED_ORDERS.to_owned(),
                json!(unfunded_orders(engine, &self.families, actor)),
            );
        }
        if self.verb == IndustryVerb::WoCancel
            && let Some(map) = fixed.as_object_mut()
        {
            let by = staff.then_some(actor.0);
            map.insert(WO_CANCEL_STAFF.to_owned(), json!(by));
        }
        // ---- The issuer gate, layer 3: the structural half ----
        //
        // The same server-authored trick, for the same reason: `merge_parameters`
        // refuses a submitted key that collides with a fixed one, so these three
        // reach `file()` exactly as this projection wrote them. The `Choice` above
        // already refuses a forged issuer on the offer route; this is what makes
        // the rule structural rather than presentational — `file()` re-derives the
        // authority from the offer that produced the invocation instead of
        // trusting the parameter beside it.
        if self.verb == IndustryVerb::ClaimFile
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(CLAIM_FILED_BY.to_owned(), json!(actor.0));
            map.insert(CLAIM_FILE_STAFF.to_owned(), json!(staff));
            map.insert(CLAIM_ISSUERS.to_owned(), json!(claim_issuers));
            map.insert(
                CLAIM_FILE_OBJECTS.to_owned(),
                Value::Object(claim_file_objects.unwrap_or_default()),
            );
        }
        // ---- Doc 20 cut SM.6: the contest gate's structural half (§9.6) ----
        if let Some(binding) = contest_binding
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(CLAIM_CONTEST_BY.to_owned(), json!(actor.0));
            map.insert(CLAIM_CONTEST_STAFF.to_owned(), json!(staff));
            map.insert(CLAIM_ADMINISTRABLE.to_owned(), json!(binding.claims));
            map.insert(CLAIM_CONTEST_NO_LIFT.to_owned(), json!(binding.no_lift));
            map.insert(CLAIM_CONTEST_PLEDGED.to_owned(), json!(binding.pledged));
            map.insert(CLAIM_CONTEST_DISPUTED.to_owned(), json!(binding.disputed));
            map.insert(
                CLAIM_CONTEST_PLEDGED_TRUNCATED.to_owned(),
                json!(binding.pledged_truncated),
            );
            map.insert(
                CLAIM_CONTEST_DISPUTED_TRUNCATED.to_owned(),
                json!(binding.disputed_truncated),
            );
        }
        // ---- Doc 20 cut SM.6: the one server-authored system opening (§3.4) ----
        if let Some(opening) = system_opening
            && let Some(map) = fixed.as_object_mut()
        {
            let receipt = opening.receipt.to_string();
            let row = serde_json::to_value(&opening).map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry system opening cannot be encoded",
                )
            })?;
            map.insert(SYSTEM_OPENER.to_owned(), json!(actor.0));
            let mut openings = serde_json::Map::new();
            openings.insert(receipt, row);
            map.insert(SYSTEM_OPENINGS.to_owned(), Value::Object(openings));
        }
        // ---- Doc 20 cut SM.10: the one server-authored tenure act (§9) ----
        if let Some(act) = tenure_act
            && let Some(map) = fixed.as_object_mut()
        {
            let row = serde_json::to_value(&act).map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry tenure act cannot be encoded",
                )
            })?;
            map.insert(TENURE_ACTOR.to_owned(), json!(actor.0));
            map.insert(TENURE_ACT.to_owned(), row);
        }
        // ---- The facility gate, layer 3: the structural half (WS02-S4) ----
        //
        // Same trick, same reason: `merge_parameters` refuses a submitted key
        // that collides with a fixed one, so these five reach `wo_draft` exactly
        // as this projection wrote them and a direct offer submission cannot
        // forge itself a facility, a revision pair or a recipe it was not
        // offered. Deterministic given an unchanged world: the books are sorted
        // maps over sorted sources, so two projections in one IC second produce
        // byte-identical fixed parameters — and therefore the identical offer id.
        if let Some(books) = wo_books
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(WO_DRAFTER.to_owned(), json!(actor.0));
            map.insert(WO_DRAFT_STAFF.to_owned(), json!(staff));
            map.insert(WO_FACILITIES.to_owned(), Value::Object(books.facilities));
            map.insert(WO_ENDPOINTS.to_owned(), json!(books.endpoints));
            map.insert(WO_ACCOUNTS.to_owned(), json!(books.accounts));
            map.insert(WO_RECIPES.to_owned(), Value::Object(books.recipes));
            map.insert(WO_RECIPES_TRUNCATED.to_owned(), json!(books.truncated));
        }
        if let Some(allowed) = claim_move_allowed
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(CLAIM_MOVE_BY.to_owned(), json!(actor.0));
            map.insert(CLAIM_MOVE_ALLOWED.to_owned(), Value::Object(allowed));
        }
        if let Some(deposits) = extract_stop_deposits
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(EXTRACT_STOP_BY.to_owned(), json!(actor.0));
            map.insert(EXTRACT_STOP_STAFF.to_owned(), json!(staff));
            map.insert(EXTRACT_STOP_DEPOSITS.to_owned(), json!(deposits));
        }
        if let Some(holds) = wo_submit_holds
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(WO_SUBMIT_BY.to_owned(), json!(actor.0));
            map.insert(WO_SUBMIT_HOLDS.to_owned(), Value::Object(holds));
        }
        if let Some(allowed) = wo_deliverable
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(WO_DELIVER_BY.to_owned(), json!(actor.0));
            map.insert(WO_DELIVERABLE.to_owned(), json!(allowed));
        }
        if let Some(facilities) = wo_reclaim_facilities
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(WO_RECLAIM_BY.to_owned(), json!(actor.0));
            map.insert(WO_RECLAIM_STAFF.to_owned(), json!(staff));
            map.insert(WO_RECLAIM_FACILITIES.to_owned(), json!(facilities));
        }
        if let Some(prunable) = wo_prunable
            && !prunable.is_empty()
            && let Some(map) = fixed.as_object_mut()
        {
            map.insert(WO_PRUNABLE.to_owned(), json!(prunable));
        }
        Ok(Some(mush_core::ProviderOfferDraft {
            // The IC stamp rides the offer's FIXED parameters, so preparation
            // never reaches for a clock it does not have and two replays of one
            // request stamp the identical marker.
            fixed_parameters: fixed,
            parameters: mush_core::ProjectedParameterSchema::new(parameters).map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry parameter schema is invalid",
                )
            })?,
            targets: mush_core::ProjectedTargetSchema::None,
            required_channels: Vec::new(),
            expires: None,
            presentation: ActionPresentation::new(self.verb.verb(), label, help).map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry presentation is invalid",
                )
            })?,
            guards: guards.finish().map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "industry offer guards are invalid",
                )
            })?,
        }))
    }

    fn project_receipt(
        &self,
        action: &DefinitionRef,
        outcome: &RulesValue,
        viewer: &CorePrincipalId,
    ) -> Result<Option<mush_proto::ProjectedActionResult>, ActionError> {
        if action != &self.action || outcome.schema() != &self.outcome {
            return Err(error(
                ActionErrorCode::Integrity,
                "industry receipt carries the wrong durable schema",
            ));
        }
        let actor = outcome
            .data()
            .get("actor")
            .and_then(Value::as_u64)
            .and_then(|id| u32::try_from(id).ok())
            .map(ObjId)
            .ok_or_else(|| {
                error(
                    ActionErrorCode::Integrity,
                    "industry receipt names no actor",
                )
            })?;
        if viewer != &(CorePrincipalId::Object { id: actor }) {
            return Err(error(
                ActionErrorCode::Integrity,
                "industry receipt disagrees with its eligible viewer",
            ));
        }
        let summary = outcome
            .data()
            .get("summary")
            .and_then(Value::as_str)
            .unwrap_or("Done.")
            .to_owned();
        mush_proto::ProjectedActionResult::new(self.verb.id(), summary, outcome.data().clone())
            .map(Some)
            .map_err(|_| {
                error(
                    ActionErrorCode::BoundsExceeded,
                    "industry receipt exceeds public bounds",
                )
            })
    }

    fn prepare_authoritative(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
    ) -> Result<AuthoritativeActionOutput, ActionError> {
        let parameters = self.parameters(invocation)?.clone();
        let now = prepare_now(&parameters)?;
        let actor = invocation.actor();
        let mut data = BTreeMap::<String, Value>::new();
        data.insert("actor".to_owned(), json!(actor.0));
        data.insert("verb".to_owned(), json!(self.verb.id()));

        let summary = match self.verb {
            IndustryVerb::DepositOpen => self.open(txn, invocation, &parameters, &mut data)?,
            IndustryVerb::DepositAccess => self.access(txn, &parameters, &mut data)?,
            IndustryVerb::ClaimFile => self.file(txn, invocation, &parameters, &now, &mut data)?,
            IndustryVerb::ClaimMove => self.mv(txn, &parameters, actor, &mut data)?,
            IndustryVerb::ClaimContest => self.contest(txn, &parameters, &now, actor, &mut data)?,
            IndustryVerb::ExtractStart => self.start(txn, &parameters, actor, &mut data)?,
            IndustryVerb::ExtractCycle => {
                self.cycle(txn, invocation, &parameters, &now, actor, &mut data)?
            }
            IndustryVerb::ExtractStop => self.stop(txn, &parameters, actor, &mut data)?,
            IndustryVerb::WoDraft => {
                self.wo_draft(txn, invocation, &parameters, actor, &mut data)?
            }
            IndustryVerb::WoSubmit => self.wo_submit(txn, &parameters, &now, actor, &mut data)?,
            IndustryVerb::WoAdvance => self.wo_advance(txn, &parameters, &mut data)?,
            IndustryVerb::WoDeliver => {
                self.wo_deliver(txn, invocation, &parameters, &now, actor, &mut data)?
            }
            IndustryVerb::WoCancel => self.wo_cancel(txn, &parameters, actor, &mut data)?,
            IndustryVerb::WoRestamp => self.wo_restamp(txn, &parameters, &now, actor, &mut data)?,
            IndustryVerb::ClaimTenure => {
                self.tenure(txn, invocation, &parameters, &now, &mut data)?
            }
            IndustryVerb::WoReclaim => {
                self.wo_reclaim(txn, invocation, &parameters, &now, actor, &mut data)?
            }
        };
        data.insert("summary".to_owned(), json!(summary));
        let outcome = RulesValue::new(self.outcome.clone(), json!(data)).map_err(|_| {
            error(
                ActionErrorCode::BoundsExceeded,
                "industry outcome exceeds canonical bounds",
            )
        })?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}

impl IndustryProvider {
    /// B2 — open one ore body and seed its endpoint pool, in one bundle.
    fn open(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        if parameters.contains_key(SYSTEM_OPENINGS) {
            return self.open_system(txn, invocation, parameters, data);
        }
        let place = obj_field(parameters, "place")?;
        let commodity = commodity_field(parameters)?;
        let grade = parameters
            .get("grade")
            .and_then(Value::as_u64)
            .and_then(|value| u8::try_from(value).ok())
            .and_then(|value| mush_inventory::Grade::new(value).ok())
            .ok_or_else(|| error(ActionErrorCode::InvalidRequest, "that is not a grade"))?;
        let accessibility = accessibility_field(parameters)?;
        let grade_class = band_field(parameters, "grade_class")?;
        let reserve_class = band_field(parameters, "reserve_class")?;
        let curve = parse_curve(&text_field(parameters, "curve")?)?;
        let endpoint = endpoint_field(parameters, "endpoint")?;
        let reserve = u64_field(parameters, "reserve", MAX_ORE_RESERVE)?;
        let id = derive_deposit_id(invocation.request(), 0).map_err(|source| refuse(&source))?;
        let deposit = OreDeposit::new(
            id,
            place,
            commodity,
            grade,
            accessibility,
            grade_class,
            reserve_class,
            curve,
            endpoint,
            reserve,
        )
        .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))?;
        self.families
            .open_deposit(txn, deposit)
            .map_err(|source| refuse(&source))?;
        data.insert("deposit".to_owned(), json!(id.to_string()));
        Ok(format!("Opened {id}."))
    }

    /// **Doc 20 §3.4, D-20-5 (cut SM.6): a system opening.** The composed
    /// [`SystemOpener`](crate::seams::SystemOpener)'s one server-authored row,
    /// read back from the offer's own fixed parameters: the opener must be this
    /// actor, the receipt its row's key, the id derived from the receipt alone
    /// (so a second opening refuses `DepositExists` whoever submits it), and
    /// the body opened with its `external` provider and `jurisdiction`. **The
    /// reserve never goes in the outcome.**
    fn open_system(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let unauthorized = || error(ActionErrorCode::Unauthorized, REFUSED);
        let opener = parameters
            .get(SYSTEM_OPENER)
            .and_then(Value::as_u64)
            .and_then(|id| u32::try_from(id).ok())
            .map(ObjId);
        if opener != Some(invocation.actor()) {
            return Err(unauthorized());
        }
        let Some(rows) = parameters.get(SYSTEM_OPENINGS).and_then(Value::as_object) else {
            return Err(unauthorized());
        };
        // The offer never makes more than one row (reviewer F5).
        if rows.len() != 1 {
            return Err(unauthorized());
        }
        let receipt = text_field(parameters, "receipt")?;
        let Some(row) = rows.get(&receipt) else {
            return Err(unauthorized());
        };
        if !crate::families::is_receipt(&receipt) {
            return Err(unauthorized());
        }
        let opening: crate::seams::SystemOpening = serde_json::from_value(row.clone())
            .map_err(|_| error(ActionErrorCode::Integrity, REFUSED))?;
        if opening.receipt.as_str() != receipt {
            return Err(unauthorized());
        }
        let id = crate::families::derive_system_deposit_id(&receipt)
            .map_err(|source| refuse(&source))?;
        let invalid = |source: crate::record::IndustryRecordError| {
            error(ActionErrorCode::InvalidRequest, source.to_string())
        };
        let grade = mush_inventory::Grade::new(opening.grade)
            .map_err(|_| error(ActionErrorCode::InvalidRequest, "that is not a grade"))?;
        let mut deposit = OreDeposit::new(
            id,
            opening.place,
            opening.commodity.clone(),
            grade,
            Accessibility::new(opening.accessibility).map_err(invalid)?,
            BandId::new(&opening.grade_class).map_err(invalid)?,
            BandId::new(&opening.reserve_class).map_err(invalid)?,
            YieldCurve::new(opening.curve.clone()).map_err(invalid)?,
            opening.endpoint,
            opening.reserve,
        )
        .map_err(invalid)?
        .with_external(&opening.external)
        .map_err(invalid)?;
        if let Some(jurisdiction) = opening.jurisdiction.clone() {
            deposit = deposit.with_jurisdiction(jurisdiction);
        }
        self.families
            .open_deposit(txn, deposit)
            .map_err(|source| match source {
                IndustryError::DepositExists => error(
                    ActionErrorCode::ProviderRejected,
                    "that opening is already made",
                ),
                other => refuse(&other),
            })?;
        data.insert("deposit".to_owned(), json!(id.to_string()));
        data.insert("receipt".to_owned(), json!(receipt));
        Ok(format!("Opened {id}."))
    }

    /// **The same-issuer exclusive rule** over one subject, shared by `file()`
    /// and the tenure stake (doc 20 cut SM.10 factored it out of `file()`).
    ///
    /// Exclusivity is enforced against the live set, not against a count: one
    /// live exclusive claim per issuer per subject. Two governments may still
    /// each issue one over the same ground — that is two issuers, and it is
    /// exactly what §3.3 asks for without a `ControlKind`. Doc 20 §9.2 (cut
    /// SM.6, reviewer F4): a LAPSED exclusive claim still blocks, because the
    /// remedy is the take-over (`IndustryFamilies::take_over_claim`), which
    /// never spends `MAX_CLAIMS_PER_SUBJECT` — a lifetime bound, the index
    /// being add-only. Only the answer differs. The first conflicting claim
    /// decides.
    fn exclusive_conflict(
        &self,
        txn: &mut ActionTxn<'_>,
        subject: ClaimSubject,
        issuer: &PrincipalId,
        exclusivity: Exclusivity,
        now: &ClockStamp,
    ) -> Result<ExclusiveConflict, ActionError> {
        for existing in self
            .families
            .claims_over(txn, subject)
            .map_err(|source| refuse(&source))?
        {
            if existing.issuer() == issuer
                && existing.contest_state().authorizes()
                && (exclusivity == Exclusivity::Exclusive
                    || existing.exclusivity() == Exclusivity::Exclusive)
            {
                if existing.is_lapsed() {
                    return Ok(ExclusiveConflict::Lapsed);
                }
                if crate::families::claim_is_expired(&existing, now) {
                    continue;
                }
                return Ok(ExclusiveConflict::Live);
            }
        }
        Ok(ExclusiveConflict::Clear)
    }

    /// **Doc 20 §9, D-20-12 (cut SM.10): one block-wide tenure act.** The
    /// composed [`TenureAuthority`](crate::seams::TenureAuthority)'s one
    /// server-authored row, read back from the offer's own fixed parameters
    /// ([`TENURE_ACTOR`], [`TENURE_ACT`]) — SM.6's system-opening pattern. Any
    /// structural mismatch refuses `Unauthorized` with the one [`REFUSED`] line,
    /// and nothing is written on any error (`ActionTxn` discards the bundle).
    ///
    /// In order: the row checks (the actor, the receipt, the bounds, every
    /// named claim at its revision over a deposit of the row's place, every
    /// named deposit at that place); the tenure before the act; the kind's own
    /// writes — the block-level seam ([`IndustryFamilies::tenure_hold`] /
    /// [`IndustryFamilies::tenure_lapse`]) **first**, so the claims' own seams
    /// find the epoch already moved and write no tenure (the block-event
    /// contract); then the authority's own staging
    /// ([`TenureAuthority::stage`](crate::seams::TenureAuthority::stage)), last,
    /// with the epoch before and after. The outcome is `{ actor, verb, summary,
    /// receipt, place }`: never a deposit count, a claim list, a stamp or a
    /// reserve.
    fn tenure(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        use crate::seams::{
            ClaimRev, MAX_TENURE_CLAIMS, MAX_TENURE_GAME_BYTES, MAX_TENURE_SUMMARY_BYTES,
            TenureAct, TenureKind, TenureOutcome,
        };
        let unauthorized = || error(ActionErrorCode::Unauthorized, REFUSED);
        let Some(authority) = self.tenure.as_ref() else {
            return Err(unauthorized());
        };
        // ---- 1. The row checks ----
        let fixed_actor = parameters
            .get(TENURE_ACTOR)
            .and_then(Value::as_u64)
            .and_then(|id| u32::try_from(id).ok())
            .map(ObjId);
        if fixed_actor != Some(invocation.actor()) {
            return Err(unauthorized());
        }
        let Some(row) = parameters.get(TENURE_ACT) else {
            return Err(unauthorized());
        };
        let act: TenureAct = serde_json::from_value(row.clone()).map_err(|_| unauthorized())?;
        if act.actor != invocation.actor() {
            return Err(unauthorized());
        }
        let receipt = text_field(parameters, "receipt")?;
        if receipt != act.receipt.as_str() || !crate::families::is_receipt(&receipt) {
            return Err(unauthorized());
        }
        let game_bytes = serde_json::to_vec(&act.game).map_or(usize::MAX, |bytes| bytes.len());
        if act.summary.len() > MAX_TENURE_SUMMARY_BYTES || game_bytes > MAX_TENURE_GAME_BYTES {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                "a tenure act's summary or payload is too long",
            ));
        }
        let place = act.place;
        // Every list within `MAX_TENURE_CLAIMS`; every list may be empty (a
        // block with no opened deposit, reviewer F4).
        let too_long = |len: usize| len > MAX_TENURE_CLAIMS;
        let (named_claims, named_deposits, over): (Vec<ClaimRev>, Vec<OreDepositId>, bool) =
            match &act.kind {
                TenureKind::Stake {
                    file, take_over, ..
                } => (
                    take_over.clone(),
                    file.clone(),
                    too_long(file.len()) || too_long(take_over.len()),
                ),
                TenureKind::Renew {
                    claims, suspend, ..
                } => (
                    claims.iter().chain(suspend.iter()).copied().collect(),
                    Vec::new(),
                    too_long(claims.len()) || too_long(suspend.len()),
                ),
                TenureKind::Lapse { claims, .. } | TenureKind::Contest { claims, .. } => {
                    (claims.clone(), Vec::new(), too_long(claims.len()))
                }
                TenureKind::Seed { deposits, .. } => {
                    (Vec::new(), deposits.clone(), too_long(deposits.len()))
                }
            };
        if over {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                "a tenure act names at most four claims or deposits a list",
            ));
        }
        // Every named claim at its revision, over a deposit of this place.
        let mut claims: BTreeMap<ClaimId, (ClaimRecord, OreDeposit)> = BTreeMap::new();
        for rev in &named_claims {
            let claim = self
                .families
                .claim(txn, rev.claim)
                .map_err(|source| refuse(&source))?
                .ok_or_else(unauthorized)?;
            if claim.revision() != rev.revision {
                return Err(unauthorized());
            }
            let ClaimSubject::Deposit { deposit } = claim.subject() else {
                return Err(unauthorized());
            };
            let body = self
                .families
                .deposit(txn, deposit)
                .map_err(|source| refuse(&source))?
                .ok_or_else(unauthorized)?;
            if body.place() != place {
                return Err(unauthorized());
            }
            if claims.insert(rev.claim, (claim, body)).is_some() {
                // One claim named twice.
                return Err(unauthorized());
            }
        }
        // Every named deposit at this place.
        let mut deposits: BTreeMap<OreDepositId, OreDeposit> = BTreeMap::new();
        for id in &named_deposits {
            let body = self
                .families
                .deposit(txn, *id)
                .map_err(|source| refuse(&source))?
                .ok_or_else(unauthorized)?;
            if body.place() != place || deposits.insert(*id, body).is_some() {
                return Err(unauthorized());
            }
        }
        let stamp = |at: i64| ClockStamp {
            clock: now.clock.clone(),
            at,
        };
        let claim_of = |id: ClaimId| claims.get(&id).ok_or_else(unauthorized);

        // ---- 2. The tenure before the act ----
        let before = self
            .families
            .tenure(txn, place)
            .map_err(|source| refuse(&source))?;
        let epoch_before = before.epoch();
        let since_before = before.since().map(|since| since.at);

        // ---- 3–7. The kind's own writes ----
        match &act.kind {
            TenureKind::Stake {
                issuer,
                holder,
                term_at,
                discovered_at,
                reopen,
                file,
                take_over,
            } => {
                if !take_over.is_empty() && !reopen {
                    return Err(unauthorized());
                }
                for rev in take_over {
                    let (claim, _) = claim_of(rev.claim)?;
                    if claim.issuer() != issuer {
                        return Err(unauthorized());
                    }
                }
                for id in file {
                    let body = deposits.get(id).ok_or_else(unauthorized)?;
                    if body.jurisdiction() != Some(issuer) {
                        return Err(unauthorized());
                    }
                    match self.exclusive_conflict(
                        txn,
                        ClaimSubject::Deposit { deposit: *id },
                        issuer,
                        Exclusivity::Exclusive,
                        now,
                    )? {
                        ExclusiveConflict::Clear => {}
                        ExclusiveConflict::Live => {
                            return Err(error(
                                ActionErrorCode::ProviderRejected,
                                "That block is under claim.",
                            ));
                        }
                        // A lapsed claim is taken over, never filed beside.
                        ExclusiveConflict::Lapsed => return Err(unauthorized()),
                    }
                }
                if *reopen {
                    self.families
                        .tenure_hold(txn, place, holder, now)
                        .map_err(|source| refuse(&source))?;
                } else if let Some(until) = self
                    .families
                    .cooling_until(txn, place, holder, now)
                    .map_err(|source| refuse(&source))?
                {
                    return Err(refuse(&IndustryError::Cooling { until }));
                }
                for (ordinal, id) in file.iter().enumerate() {
                    let ordinal = u32::try_from(ordinal).map_err(|_| unauthorized())?;
                    let claim_id = derive_claim_id(invocation.request(), ordinal)
                        .map_err(|source| refuse(&source))?;
                    let claim = ClaimRecord::new(
                        claim_id,
                        ClaimSubject::Deposit { deposit: *id },
                        issuer.clone(),
                        holder.clone(),
                        place,
                        Exclusivity::Exclusive,
                        1,
                        stamp(*term_at),
                        Transferability::Bound,
                    )
                    .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))?
                    .with_discovery(stamp(*discovered_at));
                    self.families
                        .file_claim(txn, claim)
                        .map_err(|source| refuse(&source))?;
                }
                for rev in take_over {
                    self.families
                        .take_over_claim(
                            txn,
                            rev.claim,
                            rev.revision,
                            holder.clone(),
                            stamp(*term_at),
                            Some(stamp(*discovered_at)),
                            now,
                        )
                        .map_err(|source| refuse(&source))?;
                }
            }
            TenureKind::Renew {
                claims: renewed,
                term_at,
                suspend,
                by,
            } => {
                for rev in renewed {
                    self.families
                        .renew_claim(txn, rev.claim, rev.revision, stamp(*term_at))
                        .map_err(|source| refuse(&source))?;
                }
                if !suspend.is_empty() {
                    let Some(by) = by else {
                        return Err(unauthorized());
                    };
                    for rev in suspend {
                        let (claim, body) = claim_of(rev.claim)?;
                        if body.jurisdiction() != Some(by) {
                            return Err(unauthorized());
                        }
                        let next = claim
                            .with_contest_state(ContestState::Suspended { by: by.clone() })
                            .map_err(|source| {
                                error(ActionErrorCode::InvalidRequest, source.to_string())
                            })?;
                        self.families
                            .put_claim(txn, rev.revision, next)
                            .map_err(|source| refuse(&source))?;
                    }
                }
            }
            TenureKind::Lapse {
                holder,
                claims: lapsing,
                at,
                cooling_until,
            } => {
                for rev in lapsing {
                    let (claim, _) = claim_of(rev.claim)?;
                    if claim.holder() != holder {
                        return Err(unauthorized());
                    }
                }
                let (at, cooling_until) = (stamp(*at), stamp(*cooling_until));
                self.families
                    .tenure_lapse(txn, place, holder, &at, &cooling_until)
                    .map_err(|source| refuse(&source))?;
                for rev in lapsing {
                    self.families
                        .lapse_claim(txn, rev.claim, rev.revision, &at, &cooling_until)
                        .map_err(|source| refuse(&source))?;
                }
            }
            TenureKind::Contest {
                claims: contested,
                to,
                discovered_at,
                term_at,
            } => {
                for rev in contested {
                    let (claim, body) = claim_of(rev.claim)?;
                    if body.jurisdiction() != Some(claim.issuer()) {
                        return Err(unauthorized());
                    }
                }
                let discovered = stamp(*discovered_at);
                if !matches!(
                    discovered.checked_cmp(now),
                    Ok(std::cmp::Ordering::Less | std::cmp::Ordering::Equal)
                ) {
                    return Err(error(
                        ActionErrorCode::InvalidRequest,
                        "a discovery cannot postdate the seizure",
                    ));
                }
                self.families
                    .tenure_hold(txn, place, to, now)
                    .map_err(|source| refuse(&source))?;
                for rev in contested {
                    self.families
                        .transfer_tenure_termed(
                            txn,
                            rev.claim,
                            rev.revision,
                            to.clone(),
                            Some(discovered.clone()),
                            stamp(*term_at),
                            now,
                        )
                        .map_err(|source| refuse(&source))?;
                }
            }
            TenureKind::Seed {
                issuer,
                holder,
                term_at,
                deposits: seeded,
                contest,
            } => {
                for id in seeded {
                    let already = self
                        .families
                        .claims_over(txn, ClaimSubject::Deposit { deposit: *id })
                        .map_err(|source| refuse(&source))?
                        .iter()
                        .any(|claim| claim.issuer() == issuer);
                    if already {
                        return Err(error(
                            ActionErrorCode::ProviderRejected,
                            "that block is already seeded",
                        ));
                    }
                }
                for (ordinal, id) in seeded.iter().enumerate() {
                    let ordinal = u32::try_from(ordinal).map_err(|_| unauthorized())?;
                    let claim_id = derive_claim_id(invocation.request(), ordinal)
                        .map_err(|source| refuse(&source))?;
                    let mut claim = ClaimRecord::new(
                        claim_id,
                        ClaimSubject::Deposit { deposit: *id },
                        issuer.clone(),
                        holder.clone(),
                        place,
                        Exclusivity::Exclusive,
                        1,
                        stamp(*term_at),
                        Transferability::Bound,
                    )
                    .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))?;
                    if let Some(contract) = contest {
                        claim = claim.with_initial_contest(ContestState::Contested {
                            contract: *contract,
                        });
                    }
                    self.families
                        .file_claim(txn, claim)
                        .map_err(|source| refuse(&source))?;
                }
            }
        }

        // ---- 8. The composing game's own staging, and the outcome ----
        let epoch_after = self
            .families
            .tenure(txn, place)
            .map_err(|source| refuse(&source))?
            .epoch();
        authority
            .stage(
                txn,
                &act,
                &TenureOutcome {
                    epoch_before,
                    since_before,
                    epoch_after,
                },
                now,
            )
            .map_err(|line| {
                tracing::info!(
                    target: "industry",
                    actor = invocation.actor().0,
                    place = place.0,
                    kind = act.kind.word(),
                    %line,
                    "industry: a tenure act's staging refused it (doc 20 §9, cut SM.10)"
                );
                error(ActionErrorCode::ProviderRejected, line)
            })?;
        data.insert("receipt".to_owned(), json!(act.receipt.as_str()));
        data.insert("place".to_owned(), json!(place.0));
        Ok(act.summary.clone())
    }

    /// B2 — the attributed journaled campaign event.
    ///
    /// It moves the **next** cycle's effective yield and never a completed one:
    /// a completed cycle's quantity is already a lot, and this arm writes no
    /// quantity at all.
    fn access(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let deposit = deposit_field(parameters, "deposit")?;
        let accessibility = accessibility_field(parameters)?;
        let event = text_field(parameters, "event")?;
        if event.is_empty() || event.len() > MAX_REASON_BYTES {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                format!("an accessibility event is named in 1..={MAX_REASON_BYTES} bytes"),
            ));
        }
        let live = self
            .families
            .deposit(txn, deposit)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, REFUSED))?;
        let next = self
            .families
            .set_accessibility(txn, deposit, live.revision(), accessibility)
            .map_err(|source| refuse(&source))?;
        data.insert("deposit".to_owned(), json!(deposit.to_string()));
        data.insert("event".to_owned(), json!(event));
        data.insert(
            "accessibility".to_owned(),
            json!(next.accessibility().get()),
        );
        Ok(format!(
            "{deposit} accessibility is now {}%.",
            next.accessibility().get()
        ))
    }

    /// B4 — the record half of filing a claim.
    ///
    /// The **title** half is E4's and was issued by the command handler through
    /// `mush_economy::issue_title` before this ran: cut 3 defines no second
    /// title record and no second transfer path. A crash between the two leaves
    /// a titled object with no claim record, which authorizes **nobody** — the
    /// fail-closed direction, chosen deliberately.
    fn file(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let subject = subject_field(parameters)?;
        let issuer = principal_field(parameters, "issuer")?;
        authorize_claim_file(invocation, parameters, &issuer)?;
        let is_staff_file = parameters
            .get(CLAIM_FILE_STAFF)
            .and_then(Value::as_bool)
            .unwrap_or(false);
        // P2-MOD-49: validate every parameter and server-authored unclaimed-object
        // binding BEFORE reading `families.deposit` so invalid arguments or
        // unowned objects can never distinguish missing deposits from foreign
        // jurisdictions.
        let holder = principal_field(parameters, "holder")?;
        let object = obj_field(parameters, "object")?;
        // P2-MOD-16: verify the submitted `object` is a freshly minted,
        // unclaimed claim title whose live E4 `title_owner` matches `holder`,
        // as vouched by the offer's server-authored `CLAIM_FILE_OBJECTS` map.
        // Non-staff always require this proof; staff also check it whenever
        // the offer route populated `CLAIM_FILE_OBJECTS`.
        if !is_staff_file || parameters.contains_key(CLAIM_FILE_OBJECTS) {
            let holder_token = mush_economy::principal_token(&holder);
            let vouched_owner = parameters
                .get(CLAIM_FILE_OBJECTS)
                .and_then(Value::as_object)
                .and_then(|map| map.get(&object.0.to_string()))
                .and_then(Value::as_str);
            if vouched_owner != Some(holder_token.as_str()) {
                return Err(error(ActionErrorCode::Unauthorized, REFUSED));
            }
        }
        let exclusivity = match text_field(parameters, "exclusivity")?.as_str() {
            "exclusive" => Exclusivity::Exclusive,
            "shared" => Exclusivity::Shared,
            _ => {
                return Err(error(
                    ActionErrorCode::InvalidRequest,
                    "exclusivity is `exclusive` or `shared`",
                ));
            }
        };
        let transferability = match text_field(parameters, "transferability")?.as_str() {
            "transferable" => Transferability::Transferable,
            "bound" => Transferability::Bound,
            _ => {
                return Err(error(
                    ActionErrorCode::InvalidRequest,
                    "transferability is `transferable` or `bound`",
                ));
            }
        };
        let priority = parameters
            .get("priority")
            .and_then(Value::as_u64)
            .and_then(|value| u32::try_from(value).ok())
            .filter(|value| *value <= MAX_CLAIM_PRIORITY)
            .ok_or_else(|| {
                error(
                    ActionErrorCode::InvalidRequest,
                    format!("a claim priority is 0..={MAX_CLAIM_PRIORITY}"),
                )
            })?;
        let term = term_field(parameters, now, is_staff_file)?;
        // HIGH-34 + P2-MOD-16 + P2-MOD-49: fail closed for non-staff on
        // `ClaimSubject::Place`, missing deposits, un-jurisdicted deposits, and
        // foreign-jurisdiction deposits with the identical `Unauthorized` +
        // `REFUSED` error so `ClaimFile` is never a deposit/jurisdiction oracle.
        match subject {
            ClaimSubject::Place { .. } => {
                if !is_staff_file {
                    return Err(error(ActionErrorCode::Unauthorized, REFUSED));
                }
            }
            ClaimSubject::Deposit {
                deposit: deposit_id,
            } => {
                let deposit = self
                    .families
                    .deposit(txn, deposit_id)
                    .map_err(|source| refuse(&source))?
                    .ok_or_else(|| error(ActionErrorCode::Unauthorized, REFUSED))?;
                if !is_staff_file && deposit.jurisdiction() != Some(&issuer) {
                    return Err(error(ActionErrorCode::Unauthorized, REFUSED));
                }
            }
        }
        let id = derive_claim_id(invocation.request(), 0).map_err(|source| refuse(&source))?;

        match self.exclusive_conflict(txn, subject, &issuer, exclusivity, now)? {
            ExclusiveConflict::Clear => {}
            ExclusiveConflict::Lapsed => {
                return Err(error(
                    ActionErrorCode::ProviderRejected,
                    "that claim has lapsed: take it over",
                ));
            }
            ExclusiveConflict::Live => {
                return Err(error(
                    ActionErrorCode::ProviderRejected,
                    "that authority already holds an exclusive claim over that subject",
                ));
            }
        }
        let claim = ClaimRecord::new(
            id,
            subject,
            issuer,
            holder,
            object,
            exclusivity,
            priority,
            term,
            transferability,
        )
        .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))?;
        self.families
            .file_claim_at(txn, claim, now)
            .map_err(|source| refuse(&source))?;
        data.insert("claim".to_owned(), json!(id.to_string()));
        data.insert("object".to_owned(), json!(object.0));
        Ok(format!("Filed {id}."))
    }

    /// B4 — the record half of a transfer (hardened by HIGH-37).
    ///
    /// Verifies the server-authored `CLAIM_MOVE_BY` and `CLAIM_MOVE_ALLOWED`
    /// bindings (Transferable, non-lapsed, authorizing, unencumbered live E4
    /// asset) and requires the submitted `holder` to match the live E4
    /// `asset.title_owner` so a direct offer submission cannot split tenure
    /// from title or bypass encumbrances.
    fn mv(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let unauthorized = || error(ActionErrorCode::Unauthorized, REFUSED);
        let by = parameters
            .get(CLAIM_MOVE_BY)
            .and_then(Value::as_u64)
            .and_then(|id| u32::try_from(id).ok())
            .map(ObjId);
        if by != Some(actor) {
            return Err(unauthorized());
        }
        let id = claim_field(parameters, "claim")?;
        let holder = principal_field(parameters, "holder")?;
        let revision = revision_field(parameters)?;
        let expected_owner = parameters
            .get(CLAIM_MOVE_ALLOWED)
            .and_then(Value::as_object)
            .and_then(|allowed| allowed.get(&id.to_string()))
            .and_then(Value::as_str)
            .ok_or_else(unauthorized)?;
        if mush_economy::principal_token(&holder).as_str() != expected_owner {
            return Err(unauthorized());
        }
        let live = self
            .families
            .claim(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, REFUSED))?;
        if live.transferability() != Transferability::Transferable {
            return Err(error(
                ActionErrorCode::ProviderRejected,
                "that tenure is personal to its holder",
            ));
        }
        if live.is_lapsed() || !live.contest_state().authorizes() {
            return Err(error(ActionErrorCode::ProviderRejected, REFUSED));
        }
        let next = live
            .with_holder(holder)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_claim(txn, revision, next)
            .map_err(|source| refuse(&source))?;
        data.insert("claim".to_owned(), json!(id.to_string()));
        Ok(format!("{id} has a new holder."))
    }

    /// B4 — the contest-state machine.
    ///
    /// The pledge itself is E4's `Encumbrance::Collateral` on the titled
    /// object, and the command handler is the only place that can read an
    /// asset — so `Seized` on a **pledged** claim is refused there and pages
    /// level 2 with the command filled in, because seizure would silently
    /// destroy a lender's collateral.
    fn contest(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let id = claim_field(parameters, "claim")?;
        // Doc 20 cut SM.6 (§9.6): the offer's own fixed list, before anything is
        // read or written — a hand-built contest of a claim the projection never
        // offered this actor refuses here.
        authorize_claim_contest(actor, parameters, id)?;
        // The seize-transfers-tenure parameters are staff-only (the offer
        // declares them only for staff): a non-staff invocation carrying either
        // refuses before anything is read, with the one `REFUSED` line.
        let staff = parameters
            .get(CLAIM_CONTEST_STAFF)
            .and_then(Value::as_bool)
            .unwrap_or(false);
        let carries = |key: &str| !matches!(parameters.get(key), None | Some(Value::Null));
        if !staff && (carries("holder") || carries("discovered")) {
            return Err(error(ActionErrorCode::Unauthorized, REFUSED));
        }
        let revision = revision_field(parameters)?;
        let holder = match parameters.get("holder") {
            None | Some(Value::Null) => None,
            Some(_) => {
                let raw = text_field(parameters, "holder")?;
                if raw.len() > 64 {
                    return Err(error(
                        ActionErrorCode::InvalidRequest,
                        "an industry action needs a principal for holder",
                    ));
                }
                Some(principal_field(parameters, "holder")?)
            }
        };
        let discovered = match parameters.get("discovered") {
            None | Some(Value::Null) => None,
            Some(value) => Some(
                value
                    .as_i64()
                    .filter(|at| *at >= 0)
                    .map(|at| ClockStamp {
                        clock: now.clock.clone(),
                        at,
                    })
                    .ok_or_else(|| {
                        error(
                            ActionErrorCode::InvalidRequest,
                            "a discovery is the IC second it was made",
                        )
                    })?,
            ),
        };
        if discovered.is_some() && holder.is_none() {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                "a discovery stamp goes with a holder",
            ));
        }
        let live = self
            .families
            .claim(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, REFUSED))?;
        // E7c3 verify fold C1: the contest is attributed to the **acting**
        // principal, not forged as the claim's issuer. `project_offer` has
        // already gated this verb to staff or an actor who `acts_for` the
        // issuer, so the acting object is the honest author of a suspension or
        // seizure — the previous `by: live.issuer()` attributed every griefed
        // suspension to an authority that never acted.
        let state_word = text_field(parameters, "state")?;
        if holder.is_some() && state_word != "seized" {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                "a holder goes with a seizure",
            ));
        }
        // P2-MOD-47: structural guard — non-staff can never override a System
        // suspension/seizure or reopen a claim marked non-reopening in the offer.
        if !staff {
            if matches!(
                live.contest_state(),
                ContestState::Suspended {
                    by: PrincipalId::System(_)
                } | ContestState::Seized {
                    by: PrincipalId::System(_),
                    ..
                }
            ) {
                return Err(error(ActionErrorCode::Unauthorized, REFUSED));
            }
            if matches!(state_word.as_str(), "uncontested" | "contested") {
                let claim_token = id.to_string();
                let no_lift = parameters
                    .get(CLAIM_CONTEST_NO_LIFT)
                    .and_then(Value::as_array)
                    .is_some_and(|list| {
                        list.iter()
                            .filter_map(Value::as_str)
                            .any(|blocked| blocked == claim_token.as_str())
                    });
                if no_lift {
                    return Err(error(ActionErrorCode::Unauthorized, REFUSED));
                }
            }
        }
        // Server-authored encumbrance guard: require the projection's pledged
        // and disputed lists and refuse seizing a pledged claim or contesting
        // a disputed claim even via direct `SubmitSelf` bypassing `@claim`.
        // P2-MOD-78: fail closed when the bounded staff encumbrance scan was
        // truncated so collateral/disputes are never silently overridden.
        let pledged_list = parameters
            .get(CLAIM_CONTEST_PLEDGED)
            .and_then(Value::as_array)
            .ok_or_else(|| error(ActionErrorCode::Unauthorized, REFUSED))?;
        let disputed_list = parameters
            .get(CLAIM_CONTEST_DISPUTED)
            .and_then(Value::as_array)
            .ok_or_else(|| error(ActionErrorCode::Unauthorized, REFUSED))?;
        let pledged_truncated = parameters
            .get(CLAIM_CONTEST_PLEDGED_TRUNCATED)
            .and_then(Value::as_bool)
            .unwrap_or(false);
        let disputed_truncated = parameters
            .get(CLAIM_CONTEST_DISPUTED_TRUNCATED)
            .and_then(Value::as_bool)
            .unwrap_or(false);
        let claim_obj = u64::from(live.object().0);
        if state_word == "seized"
            && (pledged_truncated || pledged_list.iter().any(|v| v.as_u64() == Some(claim_obj)))
        {
            return Err(error(
                ActionErrorCode::ProviderRejected,
                "a pledged claim cannot be seized while its collateral stands",
            ));
        }
        if state_word == "contested"
            && (disputed_truncated || disputed_list.iter().any(|v| v.as_u64() == Some(claim_obj)))
        {
            return Err(error(
                ActionErrorCode::ProviderRejected,
                "a claim whose adjudicator is disputed must be suspended, not contested",
            ));
        }
        // ---- Doc 20 §9.4, cut SM.6: the seize-transfers-tenure fix ----
        //
        // A staff seizure that names a holder settles the contest for the challenger:
        // the claim passes to `holder`, `Uncontested`, at the block's tenure
        // epoch advanced once for the block event
        // (`IndustryFamilies::transfer_tenure`), carrying `discovered` — the
        // challenger's own heard-sounding stamp, which SM.10's contest passes so
        // priority by discovery carries over. **Absent, the stamp is `now`**:
        // the conservative choice for a staff seizure with no evidence row,
        // which narrows later contests to soundings after the seizure. The title
        // half (`TransferTitle` on `claim.object()`) is the command's, and the
        // pledged-claim refusal stays the command's (`commands.rs`). The outcome
        // names the holder and the actor, never the stamp.
        if let Some(to) = holder {
            let stamp = discovered.unwrap_or_else(|| now.clone());
            if !matches!(
                stamp.checked_cmp(now),
                Ok(std::cmp::Ordering::Less | std::cmp::Ordering::Equal)
            ) {
                return Err(error(
                    ActionErrorCode::InvalidRequest,
                    "a discovery cannot postdate the seizure",
                ));
            }
            self.families
                .transfer_tenure(txn, id, revision, to.clone(), Some(stamp), now)
                .map_err(|source| refuse(&source))?;
            data.insert("claim".to_owned(), json!(id.to_string()));
            data.insert(
                "holder".to_owned(),
                json!(mush_economy::principal_token(&to).to_string()),
            );
            data.insert(
                "by".to_owned(),
                json!(mush_economy::principal_token(&PrincipalId::Object(actor)).to_string()),
            );
            return Ok(format!("{id} moved."));
        }
        let state = match state_word.as_str() {
            "uncontested" => ContestState::Uncontested,
            "contested" => {
                let contract = parameters
                    .get("contract")
                    .and_then(Value::as_u64)
                    .ok_or_else(|| {
                        error(
                            ActionErrorCode::InvalidRequest,
                            "a contest names its adjudicating contract",
                        )
                    })?;
                ContestState::Contested {
                    contract: ContractId(contract),
                }
            }
            "suspended" => ContestState::Suspended {
                by: PrincipalId::Object(actor),
            },
            "seized" => ContestState::Seized {
                by: PrincipalId::Object(actor),
                at: now.clone(),
            },
            _ => {
                return Err(error(
                    ActionErrorCode::InvalidRequest,
                    "a contest state is `uncontested`, `contested`, `suspended` or `seized`",
                ));
            }
        };
        let next = live
            .with_contest_state(state)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_claim(txn, revision, next)
            .map_err(|source| refuse(&source))?;
        data.insert("claim".to_owned(), json!(id.to_string()));
        Ok(format!("{id} moved."))
    }

    /// B6 — open a run. Writes no quantity.
    fn start(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let deposit = deposit_field(parameters, "deposit")?;
        let endpoint = endpoint_field(parameters, "endpoint")?;
        // Doc 20 §3.4, D-20-5 (cut SM.6): a body an external provider works is
        // refused here too — the structural half, for an invocation that did
        // not come from a regenerated offer (`authorized_deposits` already
        // drops it) — in the one sentence a missing body answers.
        match self
            .families
            .deposit(txn, deposit)
            .map_err(|source| refuse(&source))?
        {
            Some(body) if body.external().is_none() => {}
            _ => return Err(error(ActionErrorCode::ProviderRejected, REFUSED)),
        }
        let run = ExtractionRun::new(deposit, PrincipalId::Object(actor), endpoint)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_run(txn, run)
            .map_err(|source| refuse(&source))?;
        data.insert("deposit".to_owned(), json!(deposit.to_string()));
        Ok(format!("Extraction opened at {deposit}."))
    }

    /// B6 — **one cycle, one bundle** (the D lens).
    fn cycle(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let deposit_id = deposit_field(parameters, "deposit")?;
        let deposit = self
            .families
            .deposit(txn, deposit_id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, REFUSED))?;
        // Doc 20 §3.4, D-20-5 (cut SM.6): the structural half of the external
        // refusal, as in `start()`.
        if deposit.external().is_some() {
            return Err(error(ActionErrorCode::ProviderRejected, REFUSED));
        }
        let run = self
            .families
            .run(txn, deposit_id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, REFUSED))?;
        let holder = invocation.idempotency().clone();
        // Replay-stable and derived, never drawn: the commit token that marks a
        // consumed hold is this request's own identity, so a replayed cycle
        // presents the identical token and cut 2's own rule ("a `Consumed`
        // reservation replayed with the same commit token under a different
        // holder refuses") does the rest.
        let commit = mush_core::CommitToken::from_bytes(*invocation.request().as_bytes());
        let source = self.source(deposit_id, run.next_cycle());
        let cycled: Cycled = self
            .families
            .run_cycle(
                txn,
                &deposit,
                &run,
                actor,
                invocation.request(),
                &holder,
                now,
                commit,
                source,
            )
            .map_err(|source| refuse(&source))?;
        data.insert("deposit".to_owned(), json!(deposit_id.to_string()));
        data.insert("cycle".to_owned(), json!(cycled.cycle));
        data.insert("quantity".to_owned(), json!(cycled.quantity));
        data.insert("lot".to_owned(), json!(cycled.lot.to_string()));
        // Deliberately NOT the remaining reserve: that is the number the whole
        // fog budget was spent closing. The operator learns what they
        // extracted, never what is left.
        Ok(format!(
            "Cycle {} produced {} into {}.",
            cycled.cycle, cycled.quantity, cycled.lot
        ))
    }

    /// B6 — stop a run (gated by HIGH-35 on `acts_for(run.operator())` or staff).
    fn stop(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let unauthorized = || error(ActionErrorCode::Unauthorized, REFUSED);
        let by = parameters
            .get(EXTRACT_STOP_BY)
            .and_then(Value::as_u64)
            .and_then(|id| u32::try_from(id).ok())
            .map(ObjId);
        if by != Some(actor) {
            return Err(unauthorized());
        }
        let deposit = deposit_field(parameters, "deposit")?;
        let is_staff_stop = parameters
            .get(EXTRACT_STOP_STAFF)
            .and_then(Value::as_bool)
            .unwrap_or(false);
        if !is_staff_stop {
            let token = deposit.to_string();
            let listed = parameters
                .get(EXTRACT_STOP_DEPOSITS)
                .and_then(Value::as_array)
                .is_some_and(|list| {
                    list.iter()
                        .filter_map(Value::as_str)
                        .any(|allowed| allowed == token.as_str())
                });
            if !listed {
                return Err(unauthorized());
            }
        }
        let run = self
            .families
            .run(txn, deposit)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, REFUSED))?;
        if run.state() == RunState::Stopped {
            return Err(error(ActionErrorCode::ProviderRejected, REFUSED));
        }
        let next = run
            .stopped()
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_run(txn, next)
            .map_err(|source| refuse(&source))?;
        data.insert("deposit".to_owned(), json!(deposit.to_string()));
        Ok(format!("Extraction stopped at {deposit}."))
    }

    /// The `ExternalRef` a minted lot's `Lineage::Origin` names.
    ///
    /// §4 rule 3: the retryable key shape is named here in the doc, not in a
    /// code review — `extract/{deposit}/{cycle}`, and cut 3 defines no second
    /// key shape.
    fn source(&self, deposit: OreDepositId, cycle: u64) -> ExternalRef {
        ExternalRef {
            provider: SmolStr::new_static(NS),
            kind: SmolStr::new_static("extraction.cycle"),
            id: SmolStr::new(format!("extract/{deposit}/{cycle:x}")),
            revision: Some(1),
        }
    }

    // ---- E7c4: the work-order lifecycle ----

    /// B3 — write one Draft work order from the resolved inputs the draft command
    /// computed (world available there; the provider has no world), with every
    /// number that governs production read back out of the offer's own books.
    ///
    /// ---- WS02-S5: `pinned` was the line nobody compared ----
    ///
    /// `wo_deliver` mints `order.pinned().outputs()` straight into the destination
    /// endpoint. Upstream grew two digest re-checks — one at `@wo/submit`, one at
    /// the plan-stage advance — and both compare the **digest**, so a forged
    /// digest fails closed. Neither has ever looked at the pinned lines. An honest
    /// `pack`/`version`/`recipe`/`digest` carried beside a `pinned` whose output
    /// units are multiplied passes both and mints the inflated amount: free
    /// matter, from a parameter the client wrote.
    ///
    /// So the pinned lines are checked against the authority here, at the only
    /// seam that has the book: decode, re-serialize through `serde_json::to_value`
    /// and hash under the same `industry.pinned` domain the projection used.
    /// Re-ordered keys and re-spaced JSON therefore hash identically and are
    /// accepted; anything that moves a unit count is a different hash and refuses.
    /// The refusal is [`ActionErrorCode::Stale`], because the honest cause is a
    /// pack republished between the projection and the submission and a driver
    /// should discard-and-redraft rather than treat it as a malformed request —
    /// and the player-visible text is the byte-identical `WO_REFUSED`, so a
    /// forgery and a drift read the same.
    fn wo_draft(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let refused = || error(ActionErrorCode::Unauthorized, WO_REFUSED);
        let facility = obj_field(parameters, "facility")?;
        let pack = canonical_field(parameters, "pack", 64)?;
        let version = u32::try_from(u64_field(parameters, "version", u64::from(u32::MAX))?)
            .map_err(|_| error(ActionErrorCode::InvalidRequest, WO_REFUSED))?;
        let recipe_id = canonical_field(parameters, "recipe", 64)?;
        // The book key is spelled from the submitted parameters and looked up; an
        // unpublished recipe refuses with the byte-identical line, so the book is
        // no catalog oracle either.
        let key = recipe_book_key(&pack, version, &recipe_id);
        let authority = wo_draft_authority(parameters, actor, facility, &key)?;
        let quantity = u32::try_from(u64_field(
            parameters,
            "quantity",
            u64::from(crate::workorder::MAX_WORK_ORDER_QUANTITY),
        )?)
        .map_err(|_| error(ActionErrorCode::InvalidRequest, WO_REFUSED))?;
        let account = AccountId(u64_field(parameters, "account", u64::MAX)?);
        let source = optional_endpoint(parameters, "source")?;
        let destination = DeliveryTarget::Endpoint {
            // Z4: read as the integer it is declared and staged as, never as text.
            endpoint: required_endpoint(parameters, "destination")?,
        };
        // `wo_submit` reserves every material input out of the order's `source`
        // and `wo_deliver` mints every output into its `destination`, neither with
        // an ownership test — free text here let a submission drain a rival's
        // endpoint or dump lots into one. Both, and the budget account, are
        // members of the drafter's own server-authored books or nothing.
        let endpoints = parameters
            .get(WO_ENDPOINTS)
            .and_then(Value::as_array)
            .ok_or_else(refused)?;
        let member = |wanted: u64| {
            endpoints
                .iter()
                .filter_map(Value::as_u64)
                .any(|id| id == wanted)
        };
        if !member(destination.endpoint().0.0) {
            return Err(refused());
        }
        if let Some(from) = source
            && !member(from.0.0)
        {
            return Err(refused());
        }
        // P2-MOD-17: require the budget account to be an active currency account
        // matching a valid payee for THIS specific facility (from the facility's
        // server-authored `accounts` list in `WO_FACILITIES`).
        if !authority.accounts.contains(&account.0) {
            return Err(refused());
        }
        let beneficiary = principal_field(parameters, "beneficiary")?;
        // Decoding is itself a gate: `PinnedRecipe`'s deserializer runs `new`, so a
        // zero-input recipe with output still refuses at `RecipeMintsFromNothing`.
        let pinned: PinnedRecipe = serde_json::from_str(&text_field(parameters, "pinned")?)
            .map_err(|_| error(ActionErrorCode::InvalidRequest, WO_REFUSED))?;
        if pinned_hash(&pinned)? != authority.pinned_hash {
            return Err(error(ActionErrorCode::Stale, WO_REFUSED));
        }
        // The capability test the command has always run, applied on the route the
        // command does not stand in front of, against the book's capabilities.
        if !pinned.requires().is_subset(&authority.capabilities) {
            return Err(refused());
        }
        let recipe = RecipeRef::new(pack, version, recipe_id, authority.digest)
            .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))?;
        let id = derive_work_order_id(invocation.request(), 0).map_err(|source| refuse(&source))?;
        let order = WorkOrder::draft(
            id,
            PrincipalId::Object(actor),
            beneficiary,
            facility,
            authority.facility_slots,
            authority.capacity_revision,
            authority.policy_revision,
            recipe,
            pinned,
            quantity,
            account,
            source,
            destination,
            EconomicVisibility::Parties,
        )
        .map_err(|source| error(ActionErrorCode::InvalidRequest, source.to_string()))?;
        let open_count = self
            .families
            .requester_open_count(txn, &PrincipalId::Object(actor))
            .map_err(|source| refuse(&source))?;
        if open_count >= crate::workorder::MAX_WORK_ORDERS_PER_REQUESTER {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        let prunable = prunable_ids_field(parameters);
        self.families
            .prune_terminal_work_orders(txn, &prunable)
            .map_err(|source| refuse(&source))?;
        self.families
            .open_work_order(txn, order)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        Ok(format!("Drafted {id}."))
    }

    /// B4 — acquire and start: reserve every material input (cut 2), one capacity
    /// slot (B1), open the production schedule, and transition Draft → Running —
    /// **one bundle**. The acquisition order is fixed and every reservation
    /// carries the work order's deterministic holder key.
    fn wo_submit(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let id = work_order_field(parameters, "order")?;
        let order = self
            .families
            .work_order(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
        self.require_requester(&order, actor)?;
        if *order.state() != WorkOrderState::Draft {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        // CRIT-15: bind every submitted order server-side to the verified live
        // `HoldId`, facility authz, quarantine, revision match, and non-drifted
        // recipe digest + pinned lines projected into fixed `WO_SUBMIT_HOLDS`.
        let by = parameters
            .get(WO_SUBMIT_BY)
            .and_then(Value::as_u64)
            .and_then(|v| u32::try_from(v).ok())
            .map(ObjId);
        if by != Some(actor) {
            return Err(error(ActionErrorCode::Unauthorized, WO_REFUSED));
        }
        let expected_hold = parameters
            .get(WO_SUBMIT_HOLDS)
            .and_then(Value::as_object)
            .and_then(|holds| holds.get(&id.to_string()))
            .and_then(Value::as_u64)
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
        let hold = u64_field(parameters, "hold", u64::MAX).unwrap_or(0);
        if hold == 0 {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        if hold != expected_hold {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        let holder = wo_holder(id).map_err(|source| refuse(&source))?;
        let mut reservations = Vec::new();
        let total_units = order
            .pinned()
            .work_units()
            .checked_mul(u64::from(order.quantity()))
            .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?;
        // ---- doc 39 cut IN.3 (§4.12, Q-39-28): the deadline is the work plus the TTL ----
        //
        // Every hold an order places lives as long as its production does and then the
        // ordinary TTL, so a 20-day order's materials and slot do not lapse on the seventh day
        // (round 2's 2.2.3). One work unit is one cadence of the production schedule.
        let lead = i64::try_from(total_units)
            .ok()
            .and_then(|units| units.checked_mul(PRODUCTION_CADENCE_SECS))
            .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?;
        // money Hold → materials → capacity → destination (the fixed order). The
        // Hold is the submit command's E4b1 economy post; its id is recorded on
        // the order below.
        if !order.pinned().inputs().is_empty() {
            let source = order.material_source().ok_or_else(|| {
                error(
                    ActionErrorCode::ProviderRejected,
                    "a recipe with inputs needs a material source",
                )
            })?;
            for line in order.pinned().inputs() {
                let amount = line
                    .units()
                    .checked_mul(u64::from(order.quantity()))
                    .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?;
                let rid = self
                    .families
                    .inventory
                    .reserve_for(txn, source, line.commodity(), &holder, amount, now, lead)
                    .map_err(|error| refuse(&IndustryError::Inventory(error)))?;
                reservations.push(rid);
            }
        }
        let capacity = self
            .families
            .reserve_slot_for(
                txn,
                order.facility(),
                order.facility_slots(),
                &holder,
                now,
                lead,
            )
            .map_err(|source| refuse(&source))?;
        reservations.push(capacity);
        // HIGH-33: arm a one-shot durable slot-expiry schedule at the slot
        // reservation's deadline so an abandoned order's slot and resources are
        // reclaimed automatically via `expire_slot`.
        if let Some(slot_rec) = self
            .families
            .slot_reservation(txn, order.facility(), capacity)
            .map_err(|source| refuse(&source))?
        {
            self.open_slot_expiry_schedule(
                txn,
                order.facility(),
                capacity,
                Some(id),
                actor,
                slot_rec.expires().clone(),
            )?;
        }

        let production = self.open_schedule(txn, &order, now, actor, total_units)?;
        // The placed hold, denormalized onto the record. It is an INDEX, never the
        // authority: `money::live_hold` finds the reservation by purpose, so an
        // `AlreadyPosted` retry and a lost document both converge.
        let mut holds = order.holds().to_vec();
        let hold = mush_economy::HoldId(hold);
        if !holds.contains(&hold) {
            holds.push(hold);
        }
        let next = order
            .acquired(
                holds,
                reservations,
                Some(production),
                WorkOrderState::Running,
            )
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_work_order(txn, order.revision(), next)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        Ok(format!("Submitted {id}; production started."))
    }

    /// Open the production schedule in the same bundle as the transition to
    /// `Running` (B5): a `DurableSchedule` on `ClockRef::WorldIc`, a job sidecar
    /// keyed by `ScheduleId`, and an occupancy check before reuse (handoff's
    /// pattern).
    fn open_schedule(
        &self,
        txn: &mut ActionTxn<'_>,
        order: &WorkOrder,
        now: &ClockStamp,
        actor: ObjId,
        total_units: u64,
    ) -> Result<ProductionSchedule, ActionError> {
        let schedule_id = production_schedule_id(order.id())?;
        // Occupancy: a prior schedule at this id may be reused only if it is
        // Completed and no live job stands (handoff.rs's rule).
        let prior = txn
            .get(&self.families.schedules, &schedule_id)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
            .cloned();
        if prior
            .as_ref()
            .is_some_and(|prior| prior.state() != mush_core::ScheduleState::Completed)
            || txn
                .get(&self.families.jobs, &schedule_id)
                .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
                .is_some()
        {
            return Err(error(
                ActionErrorCode::ProviderRejected,
                "that facility slot's production schedule is still occupied",
            ));
        }
        let next_due = ClockStamp {
            clock: now.clock.clone(),
            at: now
                .at
                .checked_add(PRODUCTION_CADENCE_SECS)
                .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?,
        };
        let schedule = DurableSchedule::new(DurableScheduleDraft {
            id: schedule_id,
            owner: crate::record::owner(),
            clock: now.clock.clone(),
            next_due,
            cadence: Some(PRODUCTION_CADENCE_SECS),
            generation: 1,
            next_ordinal: 0,
            restart: ScheduleRestartPolicy::Resume,
            catch_up_order: ScheduleCatchUpOrder::OldestFirst,
            max_catch_up: PRODUCTION_MAX_CATCH_UP,
        })
        .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        if prior.is_some() {
            txn.replace(&self.families.schedules, &schedule_id, schedule)
        } else {
            txn.insert(&self.families.schedules, &schedule_id, schedule)
        }
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        let job = ProductionJob::new(
            schedule_id,
            order.id(),
            actor,
            PRODUCTION_UNITS_PER_OCCURRENCE,
            1,
        )
        .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        txn.insert(&self.families.jobs, &schedule_id, job)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        let policy = CanonicalId::new("production")
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        ProductionSchedule::new(schedule_id, now.clone(), policy, total_units, 0)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))
    }

    /// HIGH-33: arm a one-shot durable schedule that fires `WoReclaim` when a
    /// facility slot reservation's deadline elapses.
    fn open_slot_expiry_schedule(
        &self,
        txn: &mut ActionTxn<'_>,
        facility: ObjId,
        reservation: ReservationId,
        order: Option<WorkOrderId>,
        actor: ObjId,
        expires: ClockStamp,
    ) -> Result<(), ActionError> {
        let sid = slot_expiry_schedule_id(facility, reservation)?;
        let prior = txn
            .get(&self.families.slot_expiry_schedules, &sid)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
            .cloned();
        let generation = prior
            .as_ref()
            .map_or(1, |p| p.generation().saturating_add(1));
        let next_ordinal = prior.as_ref().map_or(0, DurableSchedule::next_ordinal);
        let schedule = DurableSchedule::new(DurableScheduleDraft {
            id: sid,
            owner: crate::record::owner(),
            clock: expires.clock.clone(),
            next_due: expires,
            cadence: None,
            generation,
            next_ordinal,
            restart: ScheduleRestartPolicy::Resume,
            catch_up_order: ScheduleCatchUpOrder::OldestFirst,
            max_catch_up: 1,
        })
        .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        if prior.is_some() {
            txn.replace(&self.families.slot_expiry_schedules, &sid, schedule)
        } else {
            txn.insert(&self.families.slot_expiry_schedules, &sid, schedule)
        }
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        let job = crate::workorder::SlotExpiryJob::new(sid, facility, reservation, order, actor);
        if txn
            .get(&self.families.slot_expiry_jobs, &sid)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
            .is_some()
        {
            txn.replace(&self.families.slot_expiry_jobs, &sid, job)
        } else {
            txn.insert(&self.families.slot_expiry_jobs, &sid, job)
        }
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        Ok(())
    }

    /// B6 — one scheduled production occurrence's progress. Driven only by an
    /// occurrence (the schedule adapter), never by observation. When production
    /// completes, the order moves to `AwaitingDelivery`.
    fn wo_advance(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let id = work_order_field(parameters, "order")?;
        let units = u64_field(parameters, "units", crate::workorder::MAX_RECIPE_WORK_UNITS)?;
        let order = self
            .families
            .work_order(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
        if *order.state() != WorkOrderState::Running {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        let mut next = order
            .with_progress(units)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        if next.schedule().is_some_and(ProductionSchedule::is_complete) {
            next = next
                .with_state(WorkOrderState::AwaitingDelivery)
                .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
            // The kernel already seeded this occurrence's completed cursor.
            // Deleting it here would be a second mutation of the same key.
            // Delivery/cancellation may later prune that terminal cursor.
            let sid = production_schedule_id(id)?;
            if txn
                .get(&self.families.jobs, &sid)
                .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
                .is_some()
            {
                txn.remove(&self.families.jobs, &sid)
                    .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
            }
        }
        self.families
            .put_work_order(txn, order.revision(), next)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        Ok(format!("Advanced {id}."))
    }

    /// B7 — the terminal transition: consume every material reservation (cut 2),
    /// release the capacity slot (B1), materialize the output lot at the
    /// destination (cut 2's `mint_origin`), write the completion marker the fact
    /// answers from, and transition to `Completed { commit }` — **one plan, one
    /// batch, no fallible step after the first install**. A retry from
    /// `AwaitingDelivery` re-runs neither production nor consumption (the marker
    /// and the derived lot are the replay guards).
    fn wo_deliver(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let id = work_order_field(parameters, "order")?;
        // CRIT-14: fail-closed server-authored allowlist `WO_DELIVERABLE`
        // (point lookups over the requester's open orders; replaces the
        // truncated 32-entry denylist).
        let deliver_by = parameters
            .get(WO_DELIVER_BY)
            .and_then(Value::as_u64)
            .and_then(|v| u32::try_from(v).ok())
            .map(ObjId);
        if deliver_by != Some(actor) {
            return Err(error(ActionErrorCode::Unauthorized, WO_REFUSED));
        }
        let id_str = id.to_string();
        let allowed = parameters
            .get(WO_DELIVERABLE)
            .and_then(Value::as_array)
            .is_some_and(|list| {
                list.iter()
                    .filter_map(Value::as_str)
                    .any(|named| named == id_str.as_str())
            });
        if !allowed {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        if parameters
            .get(crate::money::UNFUNDED_ORDERS)
            .and_then(Value::as_array)
            .is_some_and(|unfunded| {
                unfunded
                    .iter()
                    .filter_map(Value::as_str)
                    .any(|named| named == id.0.to_string())
            })
        {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        let order = self
            .families
            .work_order(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
        self.require_requester(&order, actor)?;
        // Deliverable only once production has finished, and only from a live
        // resource-holding state; a second deliver is a marker HIT below.
        match order.state() {
            WorkOrderState::Running | WorkOrderState::AwaitingDelivery => {}
            _ => return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED)),
        }
        // ---- E7r1: R5(b) — `InterruptionCause::TimelineChanged`'s ONE writer ----
        //
        // 10b §15.1 item 8: the variant was declared at cut 4 and **set nowhere**, so
        // the D-E7-8 default it names — *a new rate generation with no registered
        // restamp pauses the order* — was a promise with no producer. This is it.
        //
        // It lives here rather than on the production schedule's own advance for a
        // reason the tree already decided: cut 8's `schedule_scan_clock_is_skippable`
        // makes the kernel **skip** a stale-generation schedule, so `wo_advance`
        // never fires to notice. The next thing that touches the order does, and
        // `@wo/restamp` — which already exists, and already resumes an `Interrupted`
        // order to `Running` — is the exit.
        if stale_generation(&order, now) {
            let paused = order
                .with_state(WorkOrderState::Interrupted {
                    cause: InterruptionCause::TimelineChanged,
                })
                .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
            self.families
                .put_work_order(txn, order.revision(), paused)
                .map_err(|source| refuse(&source))?;
            data.insert("order".to_owned(), json!(id.to_string()));
            return Ok(format!(
                "{id} was started on an earlier world-time generation and is paused; \
                 `@wo/restamp {id}` re-anchors it and resumes production."
            ));
        }
        if !order
            .schedule()
            .is_some_and(ProductionSchedule::is_complete)
        {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        let holder = wo_holder(id).map_err(|source| refuse(&source))?;
        let commit = CommitToken::from_bytes(*invocation.request().as_bytes());

        // The completion marker is the epoch-free replay guard: it REFUSES an
        // existing marker rather than rewriting it, so a retry cannot mint twice.
        let marker_key = marker_id(invocation.request(), now.at);
        if txn
            .get(&self.families.wo_applied, &marker_key)
            .map_err(|error| refuse(&IndustryError::from(error)))?
            .is_some()
        {
            return Err(error(ActionErrorCode::ProviderRejected, WO_ALREADY));
        }

        // Consume every material reservation.
        if !order.pinned().inputs().is_empty() {
            let source = order.material_source().ok_or_else(|| {
                error(
                    ActionErrorCode::Integrity,
                    "a running order lost its source",
                )
            })?;
            for line in order.pinned().inputs() {
                let resource = mush_inventory::pool_resource(source, line.commodity())
                    .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
                let rid = ReservationId::derive(&holder, &resource)
                    .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
                let record = self
                    .families
                    .inventory
                    .reservation(txn, source, line.commodity(), rid)
                    .map_err(|error| refuse(&IndustryError::Inventory(error)))?
                    .ok_or_else(|| error(ActionErrorCode::Integrity, WO_REFUSED))?;
                self.families
                    .inventory
                    .consume(
                        txn,
                        source,
                        line.commodity(),
                        rid,
                        record.revision(),
                        now,
                        commit,
                    )
                    .map_err(|error| refuse(&IndustryError::Inventory(error)))?;
            }
        }
        // Release the capacity slot (it returns to the facility).
        let cap_resource = crate::facility::facility_resource(order.facility())
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        let cap_id = ReservationId::derive(&holder, &cap_resource)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        if let Some(record) = self
            .families
            .slot_reservation(txn, order.facility(), cap_id)
            .map_err(|source| refuse(&source))?
            && record.state() == mush_core::ReservationState::Held
        {
            self.families
                .release_slot(txn, order.facility(), cap_id, record.revision())
                .map_err(|source| refuse(&source))?;
        }
        // Materialize the output at the destination. The commodity output is a
        // cut-2 lot; a unit-representation output's title/maintenance is cut 5's
        // (issue_title needs a world the provider does not have).
        let dest = order.destination().endpoint();
        let grade = Grade::new(0).map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        for (ordinal, line) in order.pinned().outputs().iter().enumerate() {
            let amount = line
                .units()
                .checked_mul(u64::from(order.quantity()))
                .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?;
            let lot = mush_inventory::derive_lot_id(
                invocation.request(),
                u32::try_from(ordinal)
                    .map_err(|_| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?,
            )
            .map_err(|source| refuse(&IndustryError::Inventory(source)))?;
            self.families
                .inventory
                .mint_origin(
                    txn,
                    dest,
                    line.commodity(),
                    amount,
                    grade,
                    self.wo_source(id),
                    lot,
                )
                .map_err(|error| refuse(&IndustryError::Inventory(error)))?;
        }
        let marker = WorkOrderMarker::new(FACT_WORKORDER_COMPLETED, id, actor, now.at)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        // R3 (independent verify fold): the completion marker rides a per-facility
        // FIFO so `industry.wo_applied` stays bounded and the fact mirror never
        // truncates (an unbounded family blacked out EVERY industry fact past the
        // cap). The refuse-an-existing-marker guard above and the request-derived
        // lot id remain the durable replay guards.
        self.families
            .record_wo_completion(txn, order.facility(), marker_key, marker)
            .map_err(|source| refuse(&source))?;
        // R1: the schedule was already torn down when production completed
        // (`wo_advance` → AwaitingDelivery); this is idempotent belt-and-suspenders
        // for a deliver that raced straight from `Running`, so nothing survives to
        // tick against a terminal order.
        self.families
            .tear_down_production(txn, production_schedule_id(id)?)
            .map_err(|source| refuse(&source))?;
        self.families
            .tear_down_slot_expiry(
                txn,
                slot_expiry_schedule_id(order.facility(), cap_id)?,
                false,
            )
            .map_err(|source| refuse(&source))?;
        let next = order
            .with_state(WorkOrderState::Completed { commit })
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        let prunable = prunable_ids_field(parameters);
        self.families
            .put_work_order_pruning(txn, order.revision(), next, &prunable)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        Ok(format!("Delivered {id}."))
    }

    /// B7 — cancel: release every reservation exactly once and mark `Cancelled`.
    /// A second cancel is a HIT (the order is already terminal).
    ///
    /// The requester's act. Staff may do it too while the order holds nothing (doc 53c §3.19): a
    /// draft never ends by itself, and the vault it delivers into cannot be closed before it has.
    fn wo_cancel(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let id = work_order_field(parameters, "order")?;
        let order = self
            .families
            .work_order(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
        let staff =
            parameters.get(WO_CANCEL_STAFF).and_then(Value::as_u64) == Some(u64::from(actor.0));
        if !staff || order.state().holds_resources() {
            self.require_requester(&order, actor)?;
        }
        if order.state().is_terminal() {
            // A second cancel resurrects nothing and releases nothing again.
            data.insert("order".to_owned(), json!(id.to_string()));
            return Ok(format!("{id} was already terminal."));
        }
        // ---- doc 39 cut IN.3 (§4.12, Q-39-29): the cutoff ----
        //
        // The work done is the facility's: no cancel once production has finished, and none
        // once more than half the order's work units are done, so a funded requester cannot
        // hold a slot to the end and walk away (review 2 #9). An order whose budget vanished
        // (the server-authored `unfunded` list) is past no cutoff: cancelling it is the exit
        // the sweep's page names.
        let unfunded = parameters
            .get(crate::money::UNFUNDED_ORDERS)
            .and_then(Value::as_array)
            .is_some_and(|named| {
                named
                    .iter()
                    .filter_map(Value::as_str)
                    .any(|named| named == id.0.to_string())
            });
        if !unfunded && let Some(refusal) = cancel_cutoff(&order) {
            return Err(error(ActionErrorCode::ProviderRejected, refusal));
        }
        let holder = wo_holder(id).map_err(|source| refuse(&source))?;
        if order.state().holds_resources() {
            if !order.pinned().inputs().is_empty()
                && let Some(source) = order.material_source()
            {
                for line in order.pinned().inputs() {
                    let resource = mush_inventory::pool_resource(source, line.commodity())
                        .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
                    let rid = ReservationId::derive(&holder, &resource)
                        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
                    if let Some(record) = self
                        .families
                        .inventory
                        .reservation(txn, source, line.commodity(), rid)
                        .map_err(|error| refuse(&IndustryError::Inventory(error)))?
                        && record.state() == mush_core::ReservationState::Held
                    {
                        self.families
                            .inventory
                            .release(txn, source, line.commodity(), rid, record.revision())
                            .map_err(|error| refuse(&IndustryError::Inventory(error)))?;
                    }
                }
            }
            let cap_resource = crate::facility::facility_resource(order.facility())
                .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
            let cap_id = ReservationId::derive(&holder, &cap_resource)
                .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
            if let Some(record) = self
                .families
                .slot_reservation(txn, order.facility(), cap_id)
                .map_err(|source| refuse(&source))?
                && record.state() == mush_core::ReservationState::Held
            {
                self.families
                    .release_slot(txn, order.facility(), cap_id, record.revision())
                    .map_err(|source| refuse(&source))?;
            }
            self.families
                .tear_down_slot_expiry(
                    txn,
                    slot_expiry_schedule_id(order.facility(), cap_id)?,
                    false,
                )
                .map_err(|source| refuse(&source))?;
        }
        // R1: cancelling from any non-terminal state ends the production schedule
        // and its job in the same bundle, so no post-cancel tick raises
        // `ProviderRejected`.
        self.families
            .tear_down_production(txn, production_schedule_id(id)?)
            .map_err(|source| refuse(&source))?;
        let next = order
            .with_state(WorkOrderState::Cancelled)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        let prunable = prunable_ids_field(parameters);
        self.families
            .put_work_order_pruning(txn, order.revision(), next, &prunable)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        Ok(format!("Canceled {id}."))
    }

    /// B6 / R2 (independent verify fold) — restamp reconciles a paused production
    /// schedule to the **current** `WorldIc` generation, the default policy a
    /// generation change needs to recover. A generation bump leaves the schedule
    /// pinned to a now-stale generation; the shared scan SKIPS it (it no longer
    /// freezes the world), so it is paused until this rebuilds it at `now`'s clock
    /// and resumes an interrupted order. Requester-gated, like every other
    /// work-order transition.
    fn wo_restamp(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let id = work_order_field(parameters, "order")?;
        let order = self
            .families
            .work_order(txn, id)
            .map_err(|source| refuse(&source))?
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
        self.require_requester(&order, actor)?;
        // Meaningful only for a live order still bound to a schedule.
        if order.schedule().is_none() {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        match order.state() {
            WorkOrderState::Running | WorkOrderState::Interrupted { .. } => {}
            _ => return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED)),
        }
        // ---- E7r1 fold Z3: the MATERIAL reservations are re-anchored too ----
        //
        // Also found by the fold's own grounding while driving C2 end to end, and it
        // is what kept `@wo/restamp` from being an exit even after the schedule stamp
        // was rewritten: `mush_inventory::reserve` stamps
        // `reservation_deadline(now)` with `now`'s generation, and
        // `ReservationBook::checked_consume` runs `require_future(expires, now)`,
        // whose `ClockStamp::checked_cmp` refuses two **incomparable** generations
        // outright. So an order whose recipe has inputs met
        // `"reservation deadline clock mismatch: WorldIc { generation: 1 } versus
        // WorldIc { generation: 2 }"` on the very next delivery — a rate change
        // bricked it one layer below the pause.
        //
        // The E-side adapter renews material reservations AND re-anchors the
        // facility slot reservation + `slot_expiry_schedule` inside this same
        // bundle (P2-MOD-77), using `renew_slot_for` so `order.reservations()`
        // keeps the same `ReservationId` while moving both deadlines onto
        // `now`'s clock generation. Contention is re-run by `checked_replace`,
        // and refit/integration slots are excluded by `P2-MOD-2`.
        let holder = wo_holder(id).map_err(|source| refuse(&source))?;
        let schedule_id = production_schedule_id(id)?;
        let prior = txn
            .get(&self.families.schedules, &schedule_id)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
            .cloned();
        let cap_resource = crate::facility::facility_resource(order.facility())
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        let cap_id = ReservationId::derive(&holder, &cap_resource)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        let slot_sid = slot_expiry_schedule_id(order.facility(), cap_id)?;
        let slot_rec = self
            .families
            .slot_reservation(txn, order.facility(), cap_id)
            .map_err(|source| refuse(&source))?;
        let slot_stale = slot_rec.as_ref().is_some_and(|rec| {
            rec.state() == mush_core::ReservationState::Held && rec.expires().clock != now.clock
        });
        let slot_sched_stale = txn
            .get(&self.families.slot_expiry_schedules, &slot_sid)
            .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?
            .is_some_and(|sched| sched.clock() != &now.clock);
        // Nothing to reconcile if the production schedule, slot reservation, and
        // slot-expiry schedule are all already on the current generation and the
        // order is not interrupted (P2-MOD-77).
        if let Some(prior) = prior.as_ref()
            && prior.clock() == &now.clock
            && *order.state() == WorkOrderState::Running
            && !slot_stale
            && !slot_sched_stale
        {
            return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
        }
        if !order.pinned().inputs().is_empty()
            && let Some(source) = order.material_source()
        {
            for line in order.pinned().inputs() {
                let resource = mush_inventory::pool_resource(source, line.commodity())
                    .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
                let rid = ReservationId::derive(&holder, &resource)
                    .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
                let Some(record) = self
                    .families
                    .inventory
                    .reservation(txn, source, line.commodity(), rid)
                    .map_err(|error| refuse(&IndustryError::Inventory(error)))?
                else {
                    continue;
                };
                if record.state() != mush_core::ReservationState::Held {
                    continue;
                }
                // Doc 39 cut IN.3: renewed for the work still to do, plus the TTL.
                self.families
                    .inventory
                    .renew_for(
                        txn,
                        source,
                        line.commodity(),
                        rid,
                        record.revision(),
                        now,
                        remaining_secs(&order),
                    )
                    .map_err(|error| refuse(&IndustryError::Inventory(error)))?;
            }
        }
        // P2-MOD-77: re-anchor the standard work order's facility slot
        // reservation and its one-shot `slot_expiry_schedule` to `now`'s clock
        // generation (`renew_slot_for` enforces the P2-MOD-2 standard-WO check
        // so refit/integration slots are never touched).
        if let Some(slot_rec) = slot_rec
            && slot_rec.state() == mush_core::ReservationState::Held
        {
            let new_expires = self
                .families
                .renew_slot_for(
                    txn,
                    order.facility(),
                    cap_id,
                    slot_rec.revision(),
                    now,
                    remaining_secs(&order),
                )
                .map_err(|source| refuse(&source))?;
            self.open_slot_expiry_schedule(
                txn,
                order.facility(),
                cap_id,
                Some(id),
                actor,
                new_expires,
            )?;
        }
        let next_due = ClockStamp {
            clock: now.clock.clone(),
            at: now
                .at
                .checked_add(PRODUCTION_CADENCE_SECS)
                .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, WO_REFUSED))?,
        };
        let generation = prior
            .as_ref()
            .map_or(1, |p| p.generation().saturating_add(1));
        let next_ordinal = prior.as_ref().map_or(0, DurableSchedule::next_ordinal);
        let restamped = DurableSchedule::new(DurableScheduleDraft {
            id: schedule_id,
            owner: crate::record::owner(),
            clock: now.clock.clone(),
            next_due,
            cadence: Some(PRODUCTION_CADENCE_SECS),
            generation,
            next_ordinal,
            restart: ScheduleRestartPolicy::Resume,
            catch_up_order: ScheduleCatchUpOrder::OldestFirst,
            max_catch_up: PRODUCTION_MAX_CATCH_UP,
        })
        .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        if prior.is_some() {
            txn.replace(&self.families.schedules, &schedule_id, restamped)
        } else {
            txn.insert(&self.families.schedules, &schedule_id, restamped)
        }
        .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
        // ---- E7r1 fold: C2 — the restamp REWRITES the stamp the pause reads ----
        //
        // `stale_generation` compares `order.schedule().started().clock` — the stamp
        // on the **`WorkOrder` record's own `ProductionSchedule`** — against `now`.
        // Its single writer in the tree is `open_schedule`'s
        // `ProductionSchedule::new(.., now, ..)`, called only from `wo_submit` via
        // `order.acquired(..)`. Before the fold this arm rebuilt the kernel's
        // `DurableSchedule` and then only `with_state(Running)`, and `with_state`
        // clones the record — schedule included — so the predicate was still true on
        // the very next `@wo/deliver` and the order re-paused: restamp, deliver,
        // restamp, deliver, for ever, with its budget hold, its material reservations
        // and its facility slot held the whole time and nothing paging, because
        // `Interrupted` holds resources and is not terminal. One `@tacsim/time rate=`
        // bricked every in-flight order, and §15.1 row 8's declared exit did not
        // exist.
        //
        // The predicate is evaluated **per attempt** over an input no other verb
        // rewrites, so it is a permanent filter unless its exit rewrites that input.
        // This is that rewrite: a fresh `ProductionSchedule` at `now`'s clock,
        // carrying the schedule's own `progress_units()` (the fifth argument, which
        // is exactly what preserves production progress), written back through
        // `acquired` under the checked revision in the same bundle as the
        // `DurableSchedule` replace. No field is added and no wire changes.
        let reanchored = match order.schedule() {
            Some(schedule) => Some(
                ProductionSchedule::new(
                    schedule.schedule(),
                    now.clone(),
                    schedule.clock_policy().clone(),
                    schedule.total_units(),
                    schedule.progress_units(),
                )
                .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?,
            ),
            None => None,
        };
        let next = order
            .acquired(
                order.holds().to_vec(),
                order.reservations().to_vec(),
                reanchored,
                WorkOrderState::Running,
            )
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_work_order(txn, order.revision(), next)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        Ok(format!("Restamped {id} to the current generation."))
    }

    /// HIGH-33: reclaim one elapsed facility slot reservation via `expire_slot`,
    /// tearing down its expiry schedule and, if it belongs to a non-terminal work
    /// order, releasing the order's material reservations, tearing down its
    /// production schedule, and transitioning the order to `Failed` so the money
    /// sweep releases its budget hold.
    fn wo_reclaim(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        parameters: &serde_json::Map<String, Value>,
        now: &ClockStamp,
        actor: ObjId,
        data: &mut BTreeMap<String, Value>,
    ) -> Result<String, ActionError> {
        let is_scheduler = matches!(
            invocation.principal(),
            CorePrincipalId::Scoped { owner, class, .. }
                if *owner == crate::record::owner() && class.as_str() == "scheduler"
        );
        let facility = obj_field(parameters, "facility")?;
        let (slot_rec, order) = if is_scheduler {
            let hex = text_field(parameters, "reservation")?;
            let hash = CanonicalHash::from_hex(&hex)
                .map_err(|_| error(ActionErrorCode::InvalidRequest, WO_REFUSED))?;
            let reservation = ReservationId(hash);
            let slot_rec = self
                .families
                .slot_reservation(txn, facility, reservation)
                .map_err(|source| refuse(&source))?
                .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
            if slot_rec.state() != mush_core::ReservationState::Held {
                return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
            }
            let order_id = crate::workorder::parse_wo_holder(slot_rec.holder())
                .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
            if let Some(param_order) = parameters.get("order").and_then(Value::as_str)
                && WorkOrderId::parse(param_order) != Some(order_id)
            {
                return Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED));
            }
            let order = self
                .families
                .work_order(txn, order_id)
                .map_err(|source| refuse(&source))?
                .filter(|order| !order.state().is_terminal() && order.facility() == facility)
                .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
            self.families
                .expire_slot(txn, facility, reservation, slot_rec.revision(), now)
                .map_err(|source| refuse(&source))?;
            self.families
                .tear_down_slot_expiry(txn, slot_expiry_schedule_id(facility, reservation)?, true)
                .map_err(|source| refuse(&source))?;
            (slot_rec, order)
        } else {
            let by = parameters
                .get(WO_RECLAIM_BY)
                .and_then(Value::as_u64)
                .and_then(|id| u32::try_from(id).ok())
                .map(ObjId);
            let staff = parameters
                .get(WO_RECLAIM_STAFF)
                .and_then(Value::as_bool)
                .unwrap_or(false);
            let allowed = parameters
                .get(WO_RECLAIM_FACILITIES)
                .and_then(Value::as_array)
                .is_some_and(|list| {
                    list.iter()
                        .any(|entry| entry.as_u64() == Some(u64::from(facility.0)))
                });
            if by != Some(actor) || (!staff && !allowed) {
                return Err(error(ActionErrorCode::Unauthorized, WO_REFUSED));
            }
            let slot_rec = self
                .families
                .first_elapsed_slot_reservation(txn, facility, now)
                .map_err(|source| refuse(&source))?
                .ok_or_else(|| {
                    error(
                        ActionErrorCode::ProviderRejected,
                        "no elapsed slot reservation to reclaim",
                    )
                })?;
            let order_id = crate::workorder::parse_wo_holder(slot_rec.holder())
                .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
            let order = self
                .families
                .work_order(txn, order_id)
                .map_err(|source| refuse(&source))?
                .filter(|order| !order.state().is_terminal() && order.facility() == facility)
                .ok_or_else(|| error(ActionErrorCode::ProviderRejected, WO_REFUSED))?;
            let reservation = slot_rec.id();
            self.families
                .expire_slot(txn, facility, reservation, slot_rec.revision(), now)
                .map_err(|source| refuse(&source))?;
            self.families
                .tear_down_slot_expiry(txn, slot_expiry_schedule_id(facility, reservation)?, false)
                .map_err(|source| refuse(&source))?;
            (slot_rec, order)
        };
        let id = order.id();
        let prunable = prunable_ids_field(parameters);
        let holder = wo_holder(id).map_err(|source| refuse(&source))?;
        if !order.pinned().inputs().is_empty()
            && let Some(source) = order.material_source()
        {
            for line in order.pinned().inputs() {
                let resource = mush_inventory::pool_resource(source, line.commodity())
                    .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
                let rid = ReservationId::derive(&holder, &resource)
                    .map_err(|_| error(ActionErrorCode::Integrity, WO_REFUSED))?;
                let Some(record) = self
                    .families
                    .inventory
                    .reservation(txn, source, line.commodity(), rid)
                    .map_err(|error| refuse(&IndustryError::Inventory(error)))?
                else {
                    continue;
                };
                if record.state() == mush_core::ReservationState::Held {
                    self.families
                        .inventory
                        .release(txn, source, line.commodity(), rid, record.revision())
                        .map_err(|error| refuse(&IndustryError::Inventory(error)))?;
                }
            }
        }
        self.families
            .tear_down_production(txn, production_schedule_id(id)?)
            .map_err(|source| refuse(&source))?;
        let next = order
            .with_state(WorkOrderState::Failed)
            .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        self.families
            .put_work_order_pruning(txn, order.revision(), next, &prunable)
            .map_err(|source| refuse(&source))?;
        data.insert("order".to_owned(), json!(id.to_string()));
        data.insert("facility".to_owned(), json!(facility.0));
        data.insert("reservation".to_owned(), json!(slot_rec.id().0.to_hex()));
        Ok(format!(
            "Reclaimed elapsed slot at facility #{}.",
            facility.0
        ))
    }

    fn require_requester(&self, order: &WorkOrder, actor: ObjId) -> Result<(), ActionError> {
        if order.requester() == &PrincipalId::Object(actor) {
            Ok(())
        } else {
            Err(error(ActionErrorCode::ProviderRejected, WO_REFUSED))
        }
    }

    /// The `ExternalRef` a delivered lot's `Lineage::Origin` names.
    fn wo_source(&self, order: WorkOrderId) -> ExternalRef {
        ExternalRef {
            provider: SmolStr::new_static(NS),
            kind: SmolStr::new_static("workorder.output"),
            id: SmolStr::new(format!("wo/{:016x}", order.0)),
            revision: Some(1),
        }
    }
}

/// The cutoff's refusal for an order that has finished its work.
pub const CANCEL_DONE: &str = "That order's work is done; it can no longer be canceled.";
/// The cutoff's refusal for an order past half its work units.
pub const CANCEL_PAST_HALF: &str =
    "That order is past half its work; it can no longer be canceled.";

/// **Whether `order` is past the cancel cutoff** (doc 39 cut IN.3, §4.12, Q-39-29): the refusal
/// for an order awaiting delivery, or one more than half of whose work units are done; `None`
/// when it may still be cancelled.
#[must_use]
pub fn cancel_cutoff(order: &WorkOrder) -> Option<&'static str> {
    if *order.state() == WorkOrderState::AwaitingDelivery {
        return Some(CANCEL_DONE);
    }
    let past_half = order.schedule().is_some_and(|schedule| {
        u128::from(schedule.progress_units()) * 2 > u128::from(schedule.total_units())
    });
    (order.state().holds_resources() && past_half).then_some(CANCEL_PAST_HALF)
}

/// **The work an order still has to do, seconds** (doc 39 cut IN.3): its schedule's remaining
/// units at one cadence each; 0 without a schedule. Saturates, so a restamp of an absurd order
/// stamps the latest deadline rather than none.
fn remaining_secs(order: &WorkOrder) -> i64 {
    order.schedule().map_or(0, |schedule| {
        let units = schedule
            .total_units()
            .saturating_sub(schedule.progress_units());
        i64::try_from(units)
            .unwrap_or(i64::MAX)
            .saturating_mul(PRODUCTION_CADENCE_SECS)
    })
}

/// **Whether this order's production was started on a world-time generation that is
/// no longer live** (E7r1 R5(b)).
///
/// A pure comparison of two recorded stamps: the schedule's own `started` clock and
/// the `now` the prepare was handed. No world is read, nothing is drawn, so two
/// evaluations of one order agree — which is what lets the pause be idempotent.
/// An order with no schedule is not stale; it is not producing.
#[must_use]
fn stale_generation(order: &WorkOrder, now: &ClockStamp) -> bool {
    order
        .schedule()
        .is_some_and(|schedule| schedule.started().clock != now.clock)
}

fn obj_field(parameters: &serde_json::Map<String, Value>, key: &str) -> Result<ObjId, ActionError> {
    parameters
        .get(key)
        .and_then(Value::as_u64)
        .and_then(|id| u32::try_from(id).ok())
        .map(ObjId)
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("an industry action needs an object for {key}"),
            )
        })
}

fn accessibility_field(
    parameters: &serde_json::Map<String, Value>,
) -> Result<Accessibility, ActionError> {
    parameters
        .get("accessibility")
        .and_then(Value::as_u64)
        .and_then(|value| u8::try_from(value).ok())
        .and_then(|value| Accessibility::new(value).ok())
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("accessibility is a percentage 0..={MAX_ACCESSIBILITY}"),
            )
        })
}

fn revision_field(parameters: &serde_json::Map<String, Value>) -> Result<u64, ActionError> {
    parameters
        .get("revision")
        .and_then(Value::as_u64)
        .filter(|value| *value >= 1)
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                "an industry action names the revision it read",
            )
        })
}

/// A claim's term, carried on the wire as the **absolute IC second** it expires
/// at and rebuilt here into the [`ClockStamp`] the record keeps.
///
/// ---- WS02-A2: `@claim/file` never resolved on a real server ----
///
/// [`required_endpoint`]'s defect, one arm over. `IndustryVerb::ClaimFile`'s
/// projection declares `integer("term", …)` and `@claim/file` staged a
/// `ClockStamp` **object**, so `ProjectedParameterSchema::validate` answered
/// `InvalidParameters` on every submission that actually went through
/// `resolve_legal_action` — no player could file tenure at all. Nothing caught
/// it because the shipped tests file a `ClaimRecord` by hand or build the
/// invocation themselves and never resolve it.
///
/// So the wire is an integer end to end, and the generation comes from the
/// offer's own fixed `now` rather than from the client: a submitted stamp could
/// have named any generation it liked, and this one cannot name a generation the
/// world is not living in. The old object shape stays refused — `Value::as_i64`
/// is None for it — which is what keeps the declaration, the staging and the
/// read one shape rather than two that happen to agree.
fn term_field(
    parameters: &serde_json::Map<String, Value>,
    now: &ClockStamp,
    is_staff: bool,
) -> Result<ClockStamp, ActionError> {
    let at = parameters
        .get("term")
        .and_then(Value::as_i64)
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                "a claim names the IC second its term expires at",
            )
        })?;
    let max_term = if is_staff {
        MAX_STAFF_CLAIM_TERM_SECS
    } else {
        MAX_CLAIM_TERM_SECS
    };
    let Some(duration) = at.checked_sub(now.at) else {
        return Err(error(
            ActionErrorCode::InvalidRequest,
            "a claim term must be in the future",
        ));
    };
    if duration <= 0 || duration > max_term {
        return Err(error(
            ActionErrorCode::InvalidRequest,
            "a claim term must be positive and within the allowed maximum",
        ));
    }
    Ok(ClockStamp {
        clock: now.clock.clone(),
        at,
    })
}

fn subject_field(parameters: &serde_json::Map<String, Value>) -> Result<ClaimSubject, ActionError> {
    let raw = text_field(parameters, "subject")?;
    if let Some(rest) = raw.strip_prefix("place:") {
        return rest
            .trim()
            .parse::<u32>()
            .ok()
            .map(|id| ClaimSubject::Place { place: ObjId(id) })
            .ok_or_else(|| error(ActionErrorCode::InvalidRequest, REFUSED));
    }
    OreDepositId::parse(raw.strip_prefix("deposit:").unwrap_or(&raw))
        .map(|deposit| ClaimSubject::Deposit { deposit })
        .ok_or_else(|| error(ActionErrorCode::InvalidRequest, REFUSED))
}

fn descriptor(kind: &str, id: &str, payload: Value) -> Result<DefinitionDescriptor, ModError> {
    DefinitionDescriptor::new(
        DefinitionKind::new(kind).map_err(|error| ModError::msg(error.to_string()))?,
        DefinitionId::new(id).map_err(|error| ModError::msg(error.to_string()))?,
        1,
        payload,
    )
    .map(DefinitionDescriptor::as_current)
    .map_err(|error| ModError::msg(error.to_string()))
}

fn exact_validator(
    descriptors: &[DefinitionDescriptor],
) -> impl Fn(&DefinitionValidationContext<'_>) -> Result<(), String> + Send + Sync + 'static {
    let expected: BTreeMap<_, _> = descriptors
        .iter()
        .map(|descriptor| {
            let mut references = descriptor.references().to_vec();
            references.sort();
            (
                (descriptor.id().clone(), descriptor.version()),
                (
                    descriptor.payload().clone(),
                    references,
                    descriptor.is_current(),
                ),
            )
        })
        .collect();
    move |context| {
        let definition = context.definition();
        let key = (
            definition.reference().key().id.clone(),
            definition.reference().version(),
        );
        let Some((payload, references, current)) = expected.get(&key) else {
            return Err("unknown industry definition".to_owned());
        };
        if definition.payload() != payload
            || definition.references() != references
            || definition.is_current() != *current
        {
            return Err("industry definition shape mismatch".to_owned());
        }
        Ok(())
    }
}

/// Register the outcome, the eight actions and their providers.
///
/// # Errors
/// [`ModError`] if any definition or provider registration is refused.
pub fn register(
    reg: &mut Registrar<'_>,
    families: &IndustryFamilies,
    recipes: Option<std::sync::Arc<dyn crate::workorder::RecipeAuthority>>,
    opener: Option<std::sync::Arc<dyn crate::seams::SystemOpener>>,
    jurisdiction: std::sync::Arc<dyn crate::seams::JurisdictionAuthority>,
    tenure: Option<std::sync::Arc<dyn crate::seams::TenureAuthority>>,
) -> Result<(), ModError> {
    register_with_core_origins(
        reg,
        families,
        recipes,
        Seams {
            opener,
            jurisdiction,
            tenure,
            claim_catalog: (
                SmolStr::new_static(crate::module::CLAIM_CATALOG_RULESET),
                SmolStr::new_static(crate::module::CLAIM_CATALOG_CODE),
            ),
        },
        None,
        None,
        None,
    )
}

/// The doc 20 seams [`register`] hands every [`IndustryProvider`]: the system
/// opener (cut SM.6), the jurisdiction row (cut SM.6) and the tenure authority
/// (cut SM.10).
pub(crate) struct Seams {
    pub(crate) opener: Option<std::sync::Arc<dyn crate::seams::SystemOpener>>,
    pub(crate) jurisdiction: std::sync::Arc<dyn crate::seams::JurisdictionAuthority>,
    pub(crate) tenure: Option<std::sync::Arc<dyn crate::seams::TenureAuthority>>,
    pub(crate) claim_catalog: (SmolStr, SmolStr),
}

pub(crate) fn register_with_core_origins(
    reg: &mut Registrar<'_>,
    families: &IndustryFamilies,
    recipes: Option<std::sync::Arc<dyn crate::workorder::RecipeAuthority>>,
    seams: Seams,
    origins: Option<&crate::core_production::CoreOriginConfig>,
    factory: Option<&crate::core_production::integration::CoreFactoryConfig>,
    bay: Option<&crate::bay_refit::BayRefitConfig>,
) -> Result<(), ModError> {
    let Seams {
        opener,
        jurisdiction,
        tenure,
        claim_catalog,
    } = seams;
    let outcome_descriptor = descriptor(
        "outcome",
        OUTCOME_ID,
        json!({ "fields": ["actor", "verb", "summary"] }),
    )?;
    let mut outcomes = vec![outcome_descriptor.clone()];
    if let Some(config) = origins {
        outcomes.push(config.outcome_descriptor()?);
    }
    if factory.is_some() {
        outcomes.push(crate::core_production::integration::runtime::outcome_descriptor()?);
    }
    if factory.and_then(|c| c.refit.as_ref()).is_some() {
        outcomes.push(crate::core_production::refit::runtime::outcome_descriptor()?);
    }
    if bay.is_some() {
        outcomes.push(crate::bay_refit::runtime::outcome_descriptor()?);
    }
    reg.definition_validator(
        DefinitionKind::new("outcome").map_err(|error| ModError::msg(error.to_string()))?,
        exact_validator(&outcomes),
    )?;
    let outcome = reg.definition(outcome_descriptor)?;

    let verbs = IndustryVerb::all();
    let descriptors = verbs
        .iter()
        .map(|verb| {
            descriptor(
                "action",
                verb.id(),
                json!({ "subject": "self_actor", "targets": 0, "family": verb.family() }),
            )
            .map(|descriptor| descriptor.with_references(vec![outcome.clone()]))
        })
        .collect::<Result<Vec<_>, ModError>>()?;
    let mut action_shapes = descriptors.clone();
    if let Some(config) = origins {
        action_shapes.extend([config.policy.action(true)?, config.policy.action(false)?]);
        for (_, source) in crate::core_production::uncertified::ACTIONS {
            action_shapes.push(crate::core_production::uncertified::action(
                &config.policy,
                source,
            )?);
        }
    }
    if let Some(config) = factory {
        if config.payment().delivery.is_some() {
            action_shapes.push(
                config
                    .payment()
                    .action_descriptor(crate::core_production::integration::delivery::ACTION)
                    .map_err(|e| ModError::msg(e.to_string()))?,
            );
        }
        if let Some(refit) = &config.refit {
            for name in crate::core_production::refit::ACTIONS {
                action_shapes.push(
                    refit
                        .action_descriptor(name)
                        .map_err(|e| ModError::msg(e.to_string()))?,
                );
            }
        }
        for name in crate::core_production::integration::ACTIONS {
            action_shapes.push(
                config
                    .payment()
                    .action_descriptor(name)
                    .map_err(|e| ModError::msg(e.to_string()))?,
            );
        }
    }
    if let Some(config) = bay {
        action_shapes.extend(crate::bay_refit::runtime::action_descriptors(config)?);
    }
    reg.definition_validator(
        DefinitionKind::new("action").map_err(|error| ModError::msg(error.to_string()))?,
        exact_validator(&action_shapes),
    )?;
    let mut advance_action: Option<DefinitionRef> = None;
    let mut reclaim_action: Option<DefinitionRef> = None;
    for (verb, descriptor) in verbs.into_iter().zip(descriptors) {
        let action = reg.definition(descriptor)?;
        if verb == IndustryVerb::WoAdvance {
            advance_action = Some(action.clone());
        }
        if verb == IndustryVerb::WoReclaim {
            reclaim_action = Some(action.clone());
        }
        reg.action_provider(
            action.clone(),
            IndustryProvider {
                verb,
                action,
                outcome: outcome.clone(),
                families: families.clone(),
                recipes: recipes.clone(),
                opener: opener.clone(),
                jurisdiction: std::sync::Arc::clone(&jurisdiction),
                tenure: tenure.clone(),
                claim_catalog: claim_catalog.clone(),
                catalog: std::sync::Mutex::new(None),
                truncation_warned: std::sync::Mutex::new(None),
            },
        )?;
    }

    // ---- E7c4: B5 — the production schedule source, on `handoff.rs`'s shape ----
    let advance_action = advance_action
        .ok_or_else(|| ModError::msg("industry: the production advance action is unregistered"))?;
    reg.schedule_source(
        CanonicalId::new("production").map_err(|error| ModError::msg(error.to_string()))?,
        advance_action,
        families.schedules.clone(),
        ProductionScheduleAdapter {
            schedules: families.schedules.clone(),
            jobs: families.jobs.clone(),
            work_orders: families.work_orders.clone(),
            recipes,
        },
    )?;
    // ---- HIGH-33: the slot-expiry schedule source ----
    let reclaim_action = reclaim_action
        .ok_or_else(|| ModError::msg("industry: the slot reclaim action is unregistered"))?;
    reg.schedule_source(
        CanonicalId::new("slot_expiry").map_err(|error| ModError::msg(error.to_string()))?,
        reclaim_action,
        families.slot_expiry_schedules.clone(),
        SlotExpiryScheduleAdapter {
            schedules: families.slot_expiry_schedules.clone(),
            jobs: families.slot_expiry_jobs.clone(),
            facility_books: families.facility_books.clone(),
            work_orders: families.work_orders.clone(),
        },
    )?;
    Ok(())
}

/// HIGH-33 / P2-MOD-2: schedule adapter for one-shot facility slot expiry.
/// Re-derives the candidate from stored state, verifies the slot reservation is
/// still `Held` for an existing non-terminal standard work order, and emits a
/// `WoReclaim` draft invoking `expire_slot`.
#[derive(Clone)]
struct SlotExpiryScheduleAdapter {
    schedules: StateFamilyHandle<ScheduleId, DurableSchedule>,
    jobs: StateFamilyHandle<ScheduleId, crate::workorder::SlotExpiryJob>,
    facility_books: StateFamilyHandle<mush_core::ReservationBookId, mush_core::ReservationBook>,
    work_orders: StateFamilyHandle<WorkOrderId, WorkOrder>,
}

impl ScheduleActionAdapter for SlotExpiryScheduleAdapter {
    fn completes(&self, _advance: &ScheduleAdvance, _engine: &Engine) -> bool {
        true
    }

    fn plan(
        &self,
        action: &DefinitionRef,
        advance: &ScheduleAdvance,
        engine: &Engine,
    ) -> Result<ScheduleActionDraft, ActionError> {
        let current = engine
            .action_state()
            .get(&self.schedules, &advance.schedule())
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "slot expiry schedule is unavailable",
                )
            })?;
        let candidate_is_current = current.is_some_and(|schedule| {
            matches!(
                schedule.plan_due(schedule.revision(), advance.observed_at(), advance.cause()),
                Ok(ScheduleEvaluation::Advance(planned)) if planned.as_ref() == advance
            )
        });
        if !candidate_is_current {
            return Err(error(
                ActionErrorCode::Stale,
                "slot expiry schedule candidate is no longer current",
            ));
        }
        let job = engine
            .action_state()
            .get(&self.jobs, &advance.schedule())
            .map_err(|_| error(ActionErrorCode::Integrity, "slot expiry job is unavailable"))?
            .ok_or_else(|| {
                error(
                    ActionErrorCode::Stale,
                    "slot expiry schedule outlived its job",
                )
            })?;
        let key = crate::facility::facility_capacity_key(job.facility())
            .map_err(|_| error(ActionErrorCode::Stale, "invalid facility capacity key"))?;
        let book = engine
            .action_state()
            .get(&self.facility_books, &key)
            .map_err(|_| error(ActionErrorCode::Integrity, "facility book is unavailable"))?;
        let held_rec = book.and_then(|book| {
            book.records().iter().find(|rec| {
                rec.id() == job.reservation() && rec.state() == mush_core::ReservationState::Held
            })
        });
        let Some(held_rec) = held_rec else {
            return Err(error(
                ActionErrorCode::Stale,
                "slot reservation is no longer held",
            ));
        };
        let Some(wo_id) = crate::workorder::parse_wo_holder(held_rec.holder()) else {
            return Err(error(
                ActionErrorCode::Stale,
                "slot reservation does not belong to a standard work order",
            ));
        };
        let order_live = engine
            .action_state()
            .get(&self.work_orders, &wo_id)
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "work order family is unavailable",
                )
            })?
            .is_some_and(|order| {
                !order.state().is_terminal() && order.facility() == job.facility()
            });
        if !order_live {
            return Err(error(
                ActionErrorCode::Stale,
                "slot reservation work order is missing or already terminal",
            ));
        }
        let definitions = engine.registry.definitions().ok_or_else(|| {
            error(
                ActionErrorCode::Integrity,
                "definition registry is unavailable",
            )
        })?;
        let mut guards = engine
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| error(ActionErrorCode::Integrity, "guard registry is unavailable"))?;
        guards
            .add_definition(action.clone(), definitions)
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "definition guard is unavailable",
                )
            })?;
        let mut params = json!({
            "facility": job.facility().0,
            "reservation": job.reservation().0.to_hex(),
            "now": advance.observed_at(),
        });
        if let Some(order_id) = job.order()
            && let Some(map) = params.as_object_mut()
        {
            map.insert("order".to_owned(), json!(order_id.to_string()));
        }
        Ok(ScheduleActionDraft {
            actor: job.actor(),
            subject: PerceivedRef::SelfActor,
            targets: Vec::new(),
            parameters: params,
            guards: guards
                .finish()
                .map_err(|_| error(ActionErrorCode::Integrity, "slot expiry guards are invalid"))?,
        })
    }
}

/// The production schedule's adapter (the `HandoffScheduleAdapter` shape): `plan`
/// re-derives the candidate from stored state and **refuses a stale one** rather
/// than acting on it, then builds the `WoAdvance` draft on the requester's actor
/// with the definition guard the kernel requires.
#[derive(Clone)]
struct ProductionScheduleAdapter {
    schedules: StateFamilyHandle<ScheduleId, DurableSchedule>,
    jobs: StateFamilyHandle<ScheduleId, ProductionJob>,
    work_orders: StateFamilyHandle<WorkOrderId, WorkOrder>,
    recipes: Option<std::sync::Arc<dyn crate::workorder::RecipeAuthority>>,
}

impl ScheduleActionAdapter for ProductionScheduleAdapter {
    fn completes(&self, advance: &ScheduleAdvance, engine: &Engine) -> bool {
        let Ok(Some(job)) = engine.action_state().get(&self.jobs, &advance.schedule()) else {
            return false;
        };
        let Ok(Some(order)) = engine.action_state().get(&self.work_orders, &job.order()) else {
            return false;
        };
        let Some(progress) = order.schedule() else {
            return false;
        };
        let units = (advance.occurrences().len() as u64).saturating_mul(job.units_per_occurrence());
        progress.progress_units().saturating_add(units) >= progress.total_units()
    }

    fn plan(
        &self,
        action: &DefinitionRef,
        advance: &ScheduleAdvance,
        engine: &Engine,
    ) -> Result<ScheduleActionDraft, ActionError> {
        let current = engine
            .action_state()
            .get(&self.schedules, &advance.schedule())
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "production schedule is unavailable",
                )
            })?;
        // Re-derive: the candidate is current only if re-planning the live cursor
        // yields the identical advance (handoff's `candidate_is_current`).
        let candidate_is_current = current.is_some_and(|schedule| {
            matches!(
                schedule.plan_due(schedule.revision(), advance.observed_at(), advance.cause()),
                Ok(ScheduleEvaluation::Advance(planned)) if planned.as_ref() == advance
            )
        });
        if !candidate_is_current {
            return Err(error(
                ActionErrorCode::Stale,
                "production schedule candidate is no longer current",
            ));
        }
        let job = engine
            .action_state()
            .get(&self.jobs, &advance.schedule())
            .map_err(|_| error(ActionErrorCode::Integrity, "production job is unavailable"))?
            .ok_or_else(|| error(ActionErrorCode::Integrity, "production job is missing"))?;
        // R1 (belt-and-suspenders for a historical orphan the teardown never
        // reached) + C1 (the recipe authority is world-available here, at `plan`,
        // where `prepare` is not): the order this schedule drives must be live and
        // `Running`, and its pinned recipe digest must still match the authority's
        // published one. A terminal/missing order or a drifted recipe is `Stale`,
        // which the driver DISCARDS rather than freezing on — so a re-pinned recipe
        // never mints and a stale schedule never raises `ProviderRejected`.
        let order = engine
            .action_state()
            .get(&self.work_orders, &job.order())
            .map_err(|_| error(ActionErrorCode::Integrity, "work order is unavailable"))?;
        let Some(order) = order else {
            return Err(error(
                ActionErrorCode::Stale,
                "production schedule outlived its work order",
            ));
        };
        if *order.state() != WorkOrderState::Running {
            return Err(error(
                ActionErrorCode::Stale,
                "production schedule's work order is no longer running",
            ));
        }
        if let Some(recipes) = self.recipes.as_ref()
            && recipes.digest_of(&engine.world, order.recipe()) != Some(order.recipe().digest())
        {
            return Err(error(
                ActionErrorCode::Stale,
                "production recipe has drifted from the authority; the order will not advance",
            ));
        }
        let occurrences = u64::try_from(advance.occurrences().len())
            .map_err(|_| error(ActionErrorCode::BoundsExceeded, "too many occurrences"))?;
        let units = occurrences
            .checked_mul(job.units_per_occurrence())
            .ok_or_else(|| error(ActionErrorCode::BoundsExceeded, "occurrence overflow"))?;
        let definitions = engine.registry.definitions().ok_or_else(|| {
            error(
                ActionErrorCode::Integrity,
                "definition registry is unavailable",
            )
        })?;
        let mut guards = engine
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| error(ActionErrorCode::Integrity, "guard registry is unavailable"))?;
        guards
            .add_definition(action.clone(), definitions)
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "definition guard is unavailable",
                )
            })?;
        Ok(ScheduleActionDraft {
            // The invocation's actor is the requester (from the job), while its
            // principal is the scheduler — the `HandoffScheduleAdapter` shape.
            actor: job.actor(),
            subject: PerceivedRef::SelfActor,
            targets: Vec::new(),
            parameters: json!({
                "order": job.order().to_string(),
                "units": units,
                "now": advance.observed_at(),
            }),
            guards: guards
                .finish()
                .map_err(|_| error(ActionErrorCode::Integrity, "production guards are invalid"))?,
        })
    }
}

/// The registered `DefinitionRef` for one verb, rebuilt from the frozen
/// registry so a command handler can name it without holding a handle.
#[must_use]
pub fn action_ref(registry: &mush_core::Registry, verb: IndustryVerb) -> Option<DefinitionRef> {
    let definitions = registry.definitions()?;
    let id = DefinitionId::new(verb.id()).ok()?;
    let kind = DefinitionKind::new("action").ok()?;
    definitions
        .current(&mush_core::DefinitionKey {
            owner: crate::record::owner(),
            kind,
            id,
        })
        .cloned()
}
