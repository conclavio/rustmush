//! E7c2 B5 — the prepared path: five action definitions, five providers.
//!
//! Shaped on `crates/ruleset-wod/src/authoritative.rs` (K8.4's migrated-action
//! pattern: state family + definition validator + definitions + `action_provider`)
//! and on `mush-tactics`' `brace` (idempotency + checked revision,
//! authoritative-only preparation).
//!
//! **Every quantity mutation is on the prepared path from the first commit**
//! (§4.1's cut-2 rows), so pools, reservations, lots and tranches are never
//! conventional documents and E7k has nothing of cut 2's to move (§5).
//!
//! **No ambient RNG anywhere in this file** — nothing here draws, and
//! `crates/mush-contract-tests/tests/ci_policy/provider_rng_policy.rs` scans it.
//!
//! # Where endpoint legality is enforced, and why there
//!
//! `prepare_authoritative` has an `ActionTxn` and no world, so a vault's *status*
//! cannot be read there. It is enforced instead where the tree already enforces
//! legality: [`ActionProvider::project_offer`] enumerates the actor's **live,
//! usable** endpoints as `ProjectedParameterKind::Choice` values, and
//! `Engine::resolve_legal_action` **regenerates and re-validates the offer
//! immediately before preparation**. An endpoint frozen, closed, destroyed or
//! contested between the command and the commit therefore drops out of the
//! regenerated choice list and the submission is refused — it is not a check that
//! can go stale, it is the same mechanism a station grant uses.

use std::collections::BTreeMap;

use mush_core::{
    ActionError, ActionErrorCode, ActionInvocation, ActionPresentation, ActionProvider,
    ActionStateError, ActionTxn, AuthoritativeActionOutput, CanonicalId, ClockStamp,
    DefinitionDescriptor, DefinitionId, DefinitionKind, DefinitionRef, DefinitionValidationContext,
    Engine, LegalActionQuery, ModError, ObjId, PerceivedRef, PrincipalId, ProjectedParameter,
    ProjectedParameterKind, ProjectedParameterSchema, ProjectedTargetSchema, ProviderOfferDraft,
    Registrar, RevisionSet, RulesValue, SubjectKey,
};
use mush_economy::{EconomyStore, EndpointState, VaultId, endpoint_state};
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::pool::{InventoryError, InventoryFamilies};
use crate::record::{
    AppliedMarker, EndpointRef, FACT_LOT_CREATED, FACT_TRANSFERRED, Grade, LotId, MAX_GRADE,
    MAX_LOT_PARENTS, MAX_LOT_QUANTITY, TrancheId,
};

/// The five action ids, and the one outcome schema they share.
pub const ACTION_MOVE: &str = "inv_move";
/// Split one lot.
pub const ACTION_SPLIT: &str = "inv_split";
/// Merge several lots.
pub const ACTION_MERGE: &str = "inv_merge";
/// Pour a lot into its pool.
pub const ACTION_DISSOLVE: &str = "inv_dissolve";
/// Mint a lot out of a pool.
pub const ACTION_CRYSTALLIZE: &str = "inv_crystallize";
/// The one durable outcome schema all five reference.
pub const OUTCOME_ID: &str = "inv_result";

/// Largest endpoint choice list one offer publishes. Well inside K's
/// `MAX_PROJECTED_ACTION_CHOICES` (256): a projection nobody can read is not a
/// projection, and a hundred vaults is already an operator problem.
pub const MAX_ENDPOINT_CHOICES: usize = 64;
/// Largest commodity id one parameter may carry.
pub const MAX_COMMODITY_BYTES: usize = 64;
/// Largest lot-list text one merge may carry (`MAX_LOT_PARENTS` × 17 + slack).
pub const MAX_LOT_LIST_BYTES: usize = 512;

/// Which of the five this provider instance owns.
#[derive(Clone, Copy, Debug, Eq, PartialEq)]
pub enum InventoryVerb {
    /// Pool quantity between two endpoints: one debit, one credit, one bundle.
    Move,
    /// Split one lot.
    Split,
    /// Merge several lots.
    Merge,
    /// Pour one lot into its endpoint's pool.
    Dissolve,
    /// Mint one lot out of a pool.
    Crystallize,
}

impl InventoryVerb {
    const fn id(self) -> &'static str {
        match self {
            Self::Move => ACTION_MOVE,
            Self::Split => ACTION_SPLIT,
            Self::Merge => ACTION_MERGE,
            Self::Dissolve => ACTION_DISSOLVE,
            Self::Crystallize => ACTION_CRYSTALLIZE,
        }
    }

    const fn verb(self) -> &'static str {
        match self {
            Self::Move => "inv-move",
            Self::Split => "inv-split",
            Self::Merge => "inv-merge",
            Self::Dissolve => "inv-dissolve",
            Self::Crystallize => "inv-crystallize",
        }
    }

    const fn label(self) -> (&'static str, &'static str) {
        match self {
            Self::Move => ("Move stock", "Move pooled quantity between two endpoints."),
            Self::Split => ("Split a lot", "Split a quantity off one lot."),
            Self::Merge => ("Merge lots", "Merge lots of one commodity and grade."),
            Self::Dissolve => (
                "Dissolve a lot",
                "Pour one lot into its endpoint's pool, keeping its provenance.",
            ),
            Self::Crystallize => (
                "Crystallize stock",
                "Mint one lot out of a pool, parented to that pool's tranche.",
            ),
        }
    }
}

/// One inventory action's provider.
pub struct InventoryProvider {
    verb: InventoryVerb,
    action: DefinitionRef,
    outcome: DefinitionRef,
    families: InventoryFamilies,
    capacity: Option<std::sync::Arc<dyn PoolCapacity>>,
    move_policy: Option<std::sync::Arc<dyn MovePolicy>>,
}

/// **The room an endpoint has for pooled quantity** (doc 36a P2-4): the composition's capacity
/// rule — a hull's hold is the game's to measure, and this crate has no edge to it — consulted
/// when a lot dissolves into its endpoint's pool, as the market's draw consults it. `plan` is
/// read at projection and rides the offer's fixed parameters (the prepare has no world); `check`
/// weighs `quantity` more of `commodity` against it, reading the endpoint's pools through
/// `read_pool` (a pool that cannot be read refuses, never reads as 0). Unwired, nothing is
/// asked, and the offer is byte-identical to cut E7c2's.
pub trait PoolCapacity: Send + Sync + std::fmt::Debug {
    /// The rule for `endpoint`, as a value the prepare can carry; `None` for an ungoverned
    /// endpoint.
    fn plan(&self, world: &mush_core::World, endpoint: EndpointRef) -> Option<Value>;

    /// Whether `quantity` more of `commodity` fits under `plan`.
    ///
    /// # Errors
    ///
    /// The refusal, as the line the actor reads.
    fn check(
        &self,
        plan: &Value,
        commodity: &CanonicalId,
        quantity: u64,
        read_pool: &mut dyn FnMut(&CanonicalId) -> Result<u64, PoolReadFailed>,
    ) -> Result<(), String>;
}

/// **The composition's rule for a player's `@inv/move`** (doc 48e, exchange G7; 48d C-03). D-18-37
/// left locality off because a pilot held one vault and only staff made vaults; EX.1b's lockers
/// and EX.3's scrap vaults ended that, so a player's move between two of their vaults is the
/// game's to judge: where they stand, which vaults, and what is under sale. Asked by `@inv/move`
/// before it submits, never for staff. Unwired, every move the endpoints allow is admitted, as
/// before. The destination's room is asked separately, inside the prepare, by
/// [`PoolCapacity`].
pub trait MovePolicy: Send + Sync + std::fmt::Debug {
    /// Whether `actor` may move goods from `from` to `to`; the refusal, in the game's words.
    ///
    /// # Errors
    ///
    /// The sentence the player hears.
    fn admit(
        &self,
        w: &mush_core::World,
        actor: mush_core::ObjId,
        from: EndpointRef,
        to: EndpointRef,
    ) -> Result<(), String>;

    /// Whether `actor` may bring a lot out of `from`, a vault of a lost carrier, into `to`
    /// (`@salvage/recover`; doc 53c, Q-53-37). It is asked as [`Self::admit`] is: before the
    /// command submits, and never for staff.
    ///
    /// # Errors
    ///
    /// The sentence the player hears.
    fn admit_recovery(
        &self,
        w: &mush_core::World,
        actor: mush_core::ObjId,
        from: EndpointRef,
        to: EndpointRef,
    ) -> Result<(), String>;
}

/// A pool [`PoolCapacity::check`] asked for could not be read.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct PoolReadFailed;

fn error(code: ActionErrorCode, message: impl Into<String>) -> ActionError {
    ActionError::new(code, false, message).expect("bounded inventory action error")
}

fn state_error(_source: &ActionStateError) -> ActionError {
    error(
        ActionErrorCode::Integrity,
        "inventory typed state is unavailable",
    )
}

fn refuse(source: &InventoryError) -> ActionError {
    match source {
        InventoryError::State | InventoryError::Identity | InventoryError::HalfPool => error(
            ActionErrorCode::Integrity,
            "That endpoint cannot be used right now.",
        ),
        other => error(ActionErrorCode::ProviderRejected, other.to_string()),
    }
}

/// Whether the actor may **take** quantity out of that endpoint.
///
/// E7c2 fold C8 / owner decision D4: this is E3's own vault-withdraw authority,
/// asked through `mush_economy`'s exported seam and rebuilt nowhere. Before the
/// fold the write gate and the read gate were the *same* predicate —
/// `has_role(Royalty) || acts_for(actor, &vault.owner)` — whose `Organization`
/// arm answers true on `holds_capability("economy.account.post", root)`, so an
/// org's **money-posting** grant read as authority to walk its physical stock
/// out. §3.2's invariant (3) says the custody rules are E3's, unchanged; this is
/// what makes that true, and it is the one `may_take` its custody test row names.
#[must_use]
pub fn may_take(world: &mush_core::World, actor: ObjId, endpoint: EndpointRef) -> bool {
    mush_economy::may_take_from_vault(world, actor, endpoint.vault())
}

/// Every endpoint the actor may **take from** and that is live right now.
///
/// Bounded on records visited, and total: an unreadable economy answers an empty
/// list, which projects no offer rather than an offer nobody can honour.
///
/// E7c2 fold C12: the matching set is collected, sorted and *then* truncated —
/// it used to `break` at [`MAX_ENDPOINT_CHOICES`] in snapshot order and sort
/// whatever survived, so past 64 vaults an actor silently lost endpoints they
/// hold. [`endpoints_truncated`] says whether the cap was reached, and the
/// command layer says so out loud rather than projecting a quiet omission.
///
/// Doc 20 cut SM.6: **a person's or an organization's vault is listed before a
/// machine's** (`Vault::is_system_owned`: a hopper, a site's spoil or block vault,
/// a faucet), each half in id order. Staff may take from every vault, and the
/// lane lays sixteen system-owned block vaults a site before any hull's hold
/// exists, so an id-ordered list put every hold made after the lane past the cap
/// and out of a staff `@inv/move` or `@market/vendor stock` offer. Machine vaults
/// still fill whatever room remains.
#[must_use]
pub fn live_endpoints(world: &mush_core::World, actor: ObjId) -> Vec<VaultId> {
    collect_live_endpoints(world, actor).0
}

/// Whether the actor holds more live endpoints than one offer may publish.
#[must_use]
pub fn endpoints_truncated(world: &mush_core::World, actor: ObjId) -> bool {
    collect_live_endpoints(world, actor).1
}

fn collect_live_endpoints(world: &mush_core::World, actor: ObjId) -> (Vec<VaultId>, bool) {
    let Some(store) = world.module_state::<EconomyStore>() else {
        return (Vec::new(), false);
    };
    // Two halves (the doc's SM.6 paragraph): held vaults first, machines after,
    // each kept to one past the cap.
    let mut out = Vec::new();
    let mut machines = Vec::new();
    for vault in store.snapshot().vaults() {
        // Bounded on records VISITED: one past the cap is all it takes to know
        // "there were more", and it is never an unbounded scan.
        if out.len() > MAX_ENDPOINT_CHOICES {
            break;
        }
        let machine = vault.is_system_owned();
        if machine && machines.len() > MAX_ENDPOINT_CHOICES {
            continue;
        }
        if !may_take(world, actor, EndpointRef(vault.id)) {
            continue;
        }
        if endpoint_state(world, vault.id).is_live() {
            if machine {
                machines.push(vault.id);
            } else {
                out.push(vault.id);
            }
        }
    }
    out.sort_unstable();
    machines.sort_unstable();
    out.extend(machines);
    let truncated = out.len() > MAX_ENDPOINT_CHOICES;
    out.truncate(MAX_ENDPOINT_CHOICES);
    (out, truncated)
}

fn endpoint_choices(endpoints: &[VaultId]) -> Vec<String> {
    endpoints.iter().map(|id| id.0.to_string()).collect()
}

fn parameter(
    id: &str,
    required: bool,
    kind: ProjectedParameterKind,
) -> Result<ProjectedParameter, ActionError> {
    Ok(ProjectedParameter {
        id: CanonicalId::new(id)
            .map_err(|_| error(ActionErrorCode::Integrity, "inventory parameter id"))?,
        required,
        kind,
    })
}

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
                format!("inventory action needs a {key}"),
            )
        })
}

fn u64_field(parameters: &serde_json::Map<String, Value>, key: &str) -> Result<u64, ActionError> {
    parameters
        .get(key)
        .and_then(Value::as_u64)
        .filter(|value| *value >= 1 && *value <= MAX_LOT_QUANTITY)
        .ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                format!("inventory action needs a {key} between 1 and {MAX_LOT_QUANTITY}"),
            )
        })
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
                format!("inventory action needs an endpoint for {key}"),
            )
        })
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

fn lot_field(parameters: &serde_json::Map<String, Value>, key: &str) -> Result<LotId, ActionError> {
    LotId::parse(&text_field(parameters, key)?)
        .ok_or_else(|| error(ActionErrorCode::InvalidRequest, "that is not a lot id"))
}

fn lots_field(parameters: &serde_json::Map<String, Value>) -> Result<Vec<LotId>, ActionError> {
    let raw = text_field(parameters, "lots")?;
    if raw.len() > MAX_LOT_LIST_BYTES {
        return Err(error(
            ActionErrorCode::InvalidRequest,
            "that is too many lots",
        ));
    }
    let mut lots = Vec::new();
    for token in raw.split(',') {
        if lots.len() >= MAX_LOT_PARENTS {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                format!("a merge names at most {MAX_LOT_PARENTS} lots"),
            ));
        }
        let lot = LotId::parse(token)
            .ok_or_else(|| error(ActionErrorCode::InvalidRequest, "that is not a lot id"))?;
        lots.push(lot);
    }
    Ok(lots)
}

/// The IC stamp a preparation uses. Deliberately **not** the wall clock: every
/// deadline comparison later is `ClockStamp::checked_cmp`, which refuses to
/// compare across generations rather than expiring a hold early.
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

/// The **real** (OOC) second the offer was drafted (doc 18 §9 risk 19, cut
/// IC14 row 1): the offer's `"wall"` fixed parameter, beside `"now"`. It is
/// the age the applied-marker ring measures against
/// [`MARKER_RETENTION_SECS`](crate::record::MARKER_RETENTION_SECS) — the IC
/// clock runs at up to 3,600× real, so an IC age says nothing about a real
/// window. Absent or not an integer refuses exactly as a missing `"now"`
/// does: an offer drafted before cut IC14 is refused and re-drafted, never
/// stamped with a guess.
pub(crate) fn prepare_wall(
    parameters: &serde_json::Map<String, Value>,
) -> Result<i64, ActionError> {
    parameters
        .get("wall")
        .and_then(Value::as_i64)
        .ok_or_else(|| {
            error(
                ActionErrorCode::Unavailable,
                "the world clock is unavailable",
            )
        })
}

impl InventoryProvider {
    /// **The destination's room for a move** (doc 48e, exchange G7; 48d C-03): by the plan the
    /// offer carried for it, every good it holds read as its pool and its lots. An endpoint the
    /// offer carried no plan for is ungoverned and takes the move.
    fn move_room(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        to: EndpointRef,
        commodity: &CanonicalId,
        quantity: u64,
    ) -> Result<(), ActionError> {
        let plan = parameters
            .get("capacity")
            .and_then(Value::as_object)
            .and_then(|plans| plans.get(&to.vault().0.to_string()));
        let (Some(capacity), Some(plan)) = (&self.capacity, plan) else {
            return Ok(());
        };
        let mut read = |good: &CanonicalId| {
            let pooled = self
                .families
                .pool(txn, to, good)
                .map(|pool| pool.map_or(0, |pool| pool.quantity))
                .map_err(|_| PoolReadFailed)?;
            let lots = self
                .families
                .lot_quantity(txn, to, good)
                .map_err(|_| PoolReadFailed)?;
            Ok(pooled.saturating_add(lots))
        };
        capacity
            .check(plan, commodity, quantity, &mut read)
            .map_err(|line| error(ActionErrorCode::ProviderRejected, line))
    }

    /// **The endpoint's room for `lot`** (doc 36a P2-4), by the plan the offer carried for it;
    /// an endpoint the offer carried no plan for is ungoverned and takes the lot.
    fn room_for(
        &self,
        txn: &mut ActionTxn<'_>,
        parameters: &serde_json::Map<String, Value>,
        endpoint: EndpointRef,
        lot: LotId,
    ) -> Result<(), ActionError> {
        let plan = parameters
            .get("capacity")
            .and_then(Value::as_object)
            .and_then(|plans| plans.get(&endpoint.vault().0.to_string()));
        let (Some(capacity), Some(plan)) = (&self.capacity, plan) else {
            return Ok(());
        };
        let record = txn
            .get(&self.families.lots, &lot)
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "That endpoint cannot be used right now.",
                )
            })?
            .cloned()
            .ok_or_else(|| error(ActionErrorCode::ProviderRejected, "no such lot"))?;
        // P2-MOD-50: authorize the lot against the offer's validated endpoint before consulting
        // PoolCapacity, so a cross-endpoint lot returns the exact same missing-lot refusal
        // without disclosing existence, commodity, or mass.
        if record.endpoint() != endpoint {
            return Err(error(ActionErrorCode::ProviderRejected, "no such lot"));
        }
        // Doc 48e (48c #6, 48d C-03): the endpoint holds its pools and its lots, every good's; the
        // lot dissolving is already in its tally, so it is counted once, as the incoming units.
        let dissolving = (record.commodity().clone(), record.quantity());
        let mut read = |good: &CanonicalId| {
            let pooled = self
                .families
                .pool(txn, endpoint, good)
                .map(|pool| pool.map_or(0, |pool| pool.quantity))
                .map_err(|_| PoolReadFailed)?;
            let lots = self
                .families
                .lot_quantity(txn, endpoint, good)
                .map_err(|_| PoolReadFailed)?;
            let lots = if *good == dissolving.0 {
                lots.saturating_sub(dissolving.1)
            } else {
                lots
            };
            Ok(pooled.saturating_add(lots))
        };
        capacity
            .check(plan, record.commodity(), record.quantity(), &mut read)
            .map_err(|line| error(ActionErrorCode::ProviderRejected, line))
    }

    fn parameters<'i>(
        &self,
        invocation: &'i ActionInvocation,
    ) -> Result<&'i serde_json::Map<String, Value>, ActionError> {
        if invocation.subject() != &PerceivedRef::SelfActor || !invocation.targets().is_empty() {
            return Err(error(
                ActionErrorCode::InvalidRequest,
                "an inventory action is self-scoped and takes no targets",
            ));
        }
        invocation.parameters().as_object().ok_or_else(|| {
            error(
                ActionErrorCode::InvalidRequest,
                "inventory parameters must be an object",
            )
        })
    }

    /// The marker id one request's fact is stored and answered under.
    ///
    /// `{at}{request}`: the IC second the offer's FIXED parameters stamped,
    /// order-preserving in 16 hex bytes, then the request digest. E7c2 fold R3 —
    /// canonical key order is therefore **time** order, so the RAM mirror keeps
    /// the newest `MAX_APPLIED_MARKERS` rather than whichever request digests
    /// happened to sort first, and a committed transfer's fact stops answering
    /// unsatisfied for ever once the family passes its cap.
    ///
    /// It stays a pure function of durable causal input: the stamp rides the
    /// offer, so two replays of one request name the identical marker.
    fn marker_id(&self, invocation: &ActionInvocation, now: &ClockStamp) -> SmolStr {
        let ordered = (now.at as u64) ^ (1_u64 << 63);
        SmolStr::new(format!("{ordered:016x}{}", invocation.request().to_hex()))
    }

    #[allow(clippy::too_many_arguments)]
    fn write_marker(
        &self,
        txn: &mut ActionTxn<'_>,
        invocation: &ActionInvocation,
        kind: &str,
        from: Option<EndpointRef>,
        to: Option<EndpointRef>,
        commodity: &CanonicalId,
        quantity: u64,
        now: &ClockStamp,
        wall: i64,
    ) -> Result<(), ActionError> {
        let marker = AppliedMarker::new(
            kind,
            from,
            to,
            commodity.clone(),
            quantity,
            invocation.actor(),
            now.at,
        )
        .map_err(|source| error(ActionErrorCode::Integrity, source.to_string()))?;
        let id = self.marker_id(invocation, now);
        // E7c2 fold R1(a) / owner decision D1: **the marker IS the replay
        // guard**. It used to be `txn.replace`d, which made it a rewritable
        // mirror rather than evidence — and `InventoryVerb::Move` derives
        // nothing and consumes nothing, so a retry after a reboot (whose
        // `ScopedIdempotencyKey` carries a per-process random epoch and
        // therefore does not survive one) moved the quantity twice and rewrote
        // the same fact over it. The id is epoch-free and stable across a
        // reboot, so refusing an existing one closes the whole cut with one
        // branch. `Dissolve` alone writes none: its guard is the consumed lot.
        if txn
            .get(&self.families.applied, &id)
            .map_err(|error| state_error(&error))?
            .is_some()
        {
            return Err(error(
                ActionErrorCode::ProviderRejected,
                "that request has already been applied",
            ));
        }
        txn.insert(&self.families.applied, &id, marker)
            .map_err(|error| state_error(&error))?;
        // Doc 18 §9 risk 19, cut IC14 row 1: the marker joins its source
        // endpoint's ring (the destination's when the fact has no source) in
        // this same bundle; a full young ring refuses the whole move.
        if let Some(endpoint) = from.or(to) {
            self.families
                .retain_marker(txn, endpoint, &id, wall)
                .map_err(|source| refuse(&source))?;
        }
        Ok(())
    }

    /// Enforce the server-authenticated `MovePolicy` admission bitmask injected by
    /// `project_offer` so a direct `inv_move` submission cannot bypass `@inv/move`'s policy.
    fn check_move_policy(
        &self,
        parameters: &serde_json::Map<String, Value>,
        from: EndpointRef,
        to: EndpointRef,
    ) -> Result<(), ActionError> {
        if self.move_policy.is_none() {
            return Ok(());
        }
        if parameters
            .get("move_policy_exempt")
            .and_then(Value::as_bool)
            .unwrap_or(false)
        {
            return Ok(());
        }
        let endpoints = parameters
            .get("move_policy_endpoints")
            .and_then(Value::as_array);
        let masks = parameters
            .get("move_policy_masks")
            .and_then(Value::as_array);
        let admitted = endpoints
            .zip(masks)
            .filter(|(eps, ms)| eps.len() == ms.len())
            .and_then(|(eps, ms)| {
                let from_idx = eps
                    .iter()
                    .position(|v| v.as_u64() == Some(from.vault().0))?;
                let to_idx = eps.iter().position(|v| v.as_u64() == Some(to.vault().0))?;
                let mask = ms.get(from_idx)?.as_u64()?;
                let bit = 1_u64.checked_shl(u32::try_from(to_idx).ok()?)?;
                Some((mask & bit) != 0)
            })
            .unwrap_or(false);
        if !admitted {
            return Err(error(
                ActionErrorCode::ProviderRejected,
                "That move is not allowed here.",
            ));
        }
        Ok(())
    }
}

impl ActionProvider for InventoryProvider {
    fn validate_invocation(&self, invocation: &ActionInvocation) -> Result<(), ActionError> {
        self.parameters(invocation).map(|_| ())
    }

    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &LegalActionQuery,
        engine: &Engine,
    ) -> Result<Option<ProviderOfferDraft>, ActionError> {
        let SubjectKey::Object { id: subject } = query.truth_subject() else {
            return Ok(None);
        };
        if action != &self.action
            || query.actor() != *subject
            || query.projected_subject() != &PerceivedRef::SelfActor
        {
            return Ok(None);
        }
        let endpoints = live_endpoints(&engine.world, query.actor());
        if endpoints.is_empty() {
            // No live endpoint the actor may act on: no offer at all. A viewer
            // with no inventory sees exactly what a viewer with a frozen one
            // sees — nothing.
            return Ok(None);
        }
        let choices = endpoint_choices(&endpoints);
        let mut parameters = Vec::new();
        let mut move_policy_fixed: Option<(bool, Vec<u64>, Vec<u64>)> = None;
        match self.verb {
            InventoryVerb::Move => {
                let (from_choices, to_choices) = if let Some(policy) = &self.move_policy {
                    if mush_core::perm::has_role(
                        &engine.world,
                        query.actor(),
                        mush_core::Role::Royalty,
                    ) {
                        move_policy_fixed = Some((true, Vec::new(), Vec::new()));
                        (choices.clone(), choices)
                    } else {
                        let mut masks = vec![0_u64; endpoints.len()];
                        let mut to_mask = 0_u64;
                        for (i, from) in endpoints.iter().enumerate() {
                            let mut row_mask = 0_u64;
                            for (j, to) in endpoints.iter().enumerate() {
                                if let Ok(shift) = u32::try_from(j)
                                    && let Some(bit) = 1_u64.checked_shl(shift)
                                    && policy
                                        .admit(
                                            &engine.world,
                                            query.actor(),
                                            EndpointRef(*from),
                                            EndpointRef(*to),
                                        )
                                        .is_ok()
                                {
                                    row_mask |= bit;
                                    to_mask |= bit;
                                }
                            }
                            if let Some(slot) = masks.get_mut(i) {
                                *slot = row_mask;
                            }
                        }
                        let from_allowed: Vec<String> = endpoints
                            .iter()
                            .enumerate()
                            .filter(|(i, _)| masks.get(*i).copied().unwrap_or(0) != 0)
                            .map(|(_, id)| id.0.to_string())
                            .collect();
                        let to_allowed: Vec<String> = endpoints
                            .iter()
                            .enumerate()
                            .filter(|(j, _)| {
                                u32::try_from(*j)
                                    .ok()
                                    .and_then(|s| 1_u64.checked_shl(s))
                                    .is_some_and(|bit| (to_mask & bit) != 0)
                            })
                            .map(|(_, id)| id.0.to_string())
                            .collect();
                        if from_allowed.is_empty() || to_allowed.is_empty() {
                            return Ok(None);
                        }
                        let ep_ids = endpoints.iter().map(|v| v.0).collect();
                        move_policy_fixed = Some((false, ep_ids, masks));
                        (from_allowed, to_allowed)
                    }
                } else {
                    (choices.clone(), choices)
                };
                parameters.push(parameter(
                    "from",
                    true,
                    ProjectedParameterKind::Choice {
                        choices: from_choices,
                    },
                )?);
                parameters.push(parameter(
                    "to",
                    true,
                    ProjectedParameterKind::Choice {
                        choices: to_choices,
                    },
                )?);
                parameters.push(parameter(
                    "commodity",
                    true,
                    ProjectedParameterKind::Text {
                        maximum_bytes: MAX_COMMODITY_BYTES,
                    },
                )?);
                parameters.push(parameter(
                    "quantity",
                    true,
                    ProjectedParameterKind::Integer {
                        minimum: 1,
                        maximum: i64::try_from(MAX_LOT_QUANTITY).unwrap_or(i64::MAX),
                    },
                )?);
            }
            InventoryVerb::Split => {
                parameters.push(parameter(
                    "endpoint",
                    true,
                    ProjectedParameterKind::Choice { choices },
                )?);
                parameters.push(parameter(
                    "lot",
                    true,
                    ProjectedParameterKind::Text { maximum_bytes: 32 },
                )?);
                parameters.push(parameter(
                    "quantity",
                    true,
                    ProjectedParameterKind::Integer {
                        minimum: 1,
                        maximum: i64::try_from(MAX_LOT_QUANTITY).unwrap_or(i64::MAX),
                    },
                )?);
            }
            InventoryVerb::Merge => {
                parameters.push(parameter(
                    "endpoint",
                    true,
                    ProjectedParameterKind::Choice { choices },
                )?);
                parameters.push(parameter(
                    "lots",
                    true,
                    ProjectedParameterKind::Text {
                        maximum_bytes: MAX_LOT_LIST_BYTES,
                    },
                )?);
            }
            InventoryVerb::Dissolve => {
                parameters.push(parameter(
                    "endpoint",
                    true,
                    ProjectedParameterKind::Choice { choices },
                )?);
                parameters.push(parameter(
                    "lot",
                    true,
                    ProjectedParameterKind::Text { maximum_bytes: 32 },
                )?);
            }
            InventoryVerb::Crystallize => {
                parameters.push(parameter(
                    "endpoint",
                    true,
                    ProjectedParameterKind::Choice { choices },
                )?);
                parameters.push(parameter(
                    "commodity",
                    true,
                    ProjectedParameterKind::Text {
                        maximum_bytes: MAX_COMMODITY_BYTES,
                    },
                )?);
                parameters.push(parameter(
                    "quantity",
                    true,
                    ProjectedParameterKind::Integer {
                        minimum: 1,
                        maximum: i64::try_from(MAX_LOT_QUANTITY).unwrap_or(i64::MAX),
                    },
                )?);
                parameters.push(parameter(
                    "grade",
                    true,
                    ProjectedParameterKind::Integer {
                        minimum: 0,
                        maximum: i64::from(MAX_GRADE),
                    },
                )?);
            }
        }
        let definitions = engine.registry.definitions().ok_or_else(|| {
            error(
                ActionErrorCode::Integrity,
                "inventory definition registry is unavailable",
            )
        })?;
        let mut guards = engine
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "inventory guard registry is unavailable",
                )
            })?;
        guards
            .add_definition(action.clone(), definitions)
            .map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "inventory definition guard is unavailable",
                )
            })?;
        let (label, help) = self.verb.label();
        // The IC stamp rides the offer's FIXED parameters, so preparation
        // never reaches for a clock it does not have and two replays of one
        // request stamp the identical marker. Doc 18 cut IC14 row 1: the
        // real second rides beside it, for the marker ring's age.
        let mut fixed = json!({
            "now": engine.world.world_ic_now(),
            "wall": engine.world.now(),
        });
        // Doc 36a P2-4: a dissolve carries each governed live endpoint's capacity plan, so
        // the prepare (which has no world) refuses a lot its pool has no room for. Without a
        // rule, or on any other verb, the offer is byte-identical to cut E7c2's.
        // Doc 48e (exchange G7): a move carries them too, so its destination's room is asked
        // inside the bundle that moves the matter.
        if matches!(self.verb, InventoryVerb::Dissolve | InventoryVerb::Move)
            && let Some(capacity) = &self.capacity
        {
            let plans: serde_json::Map<String, Value> = endpoints
                .iter()
                .filter_map(|vault| {
                    capacity
                        .plan(&engine.world, EndpointRef(*vault))
                        .map(|plan| (vault.0.to_string(), plan))
                })
                .collect();
            if !plans.is_empty() {
                fixed["capacity"] = Value::Object(plans);
            }
        }
        if let Some((exempt, ep_ids, masks)) = move_policy_fixed {
            if exempt {
                fixed["move_policy_exempt"] = json!(true);
            } else {
                fixed["move_policy_endpoints"] = json!(ep_ids);
                fixed["move_policy_masks"] = json!(masks);
            }
        }
        Ok(Some(ProviderOfferDraft {
            fixed_parameters: fixed,
            parameters: ProjectedParameterSchema::new(parameters).map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "inventory parameter schema is invalid",
                )
            })?,
            targets: ProjectedTargetSchema::None,
            required_channels: Vec::new(),
            expires: None,
            presentation: ActionPresentation::new(self.verb.verb(), label, help).map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "inventory presentation is invalid",
                )
            })?,
            guards: guards.finish().map_err(|_| {
                error(
                    ActionErrorCode::Integrity,
                    "inventory offer guards are invalid",
                )
            })?,
        }))
    }

    fn project_receipt(
        &self,
        action: &DefinitionRef,
        outcome: &RulesValue,
        viewer: &PrincipalId,
    ) -> Result<Option<mush_proto::ProjectedActionResult>, ActionError> {
        if action != &self.action || outcome.schema() != &self.outcome {
            return Err(error(
                ActionErrorCode::Integrity,
                "inventory receipt carries the wrong durable schema",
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
                    "inventory receipt names no actor",
                )
            })?;
        if viewer != &(PrincipalId::Object { id: actor }) {
            return Err(error(
                ActionErrorCode::Integrity,
                "inventory receipt disagrees with its eligible viewer",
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
                    "inventory receipt exceeds public bounds",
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
        let wall = prepare_wall(&parameters)?;
        let actor = invocation.actor();
        let mut data = BTreeMap::<String, Value>::new();
        data.insert("actor".to_owned(), json!(actor.0));
        data.insert("verb".to_owned(), json!(self.verb.id()));

        let summary = match self.verb {
            InventoryVerb::Move => {
                let from = endpoint_field(&parameters, "from")?;
                let to = endpoint_field(&parameters, "to")?;
                let commodity = commodity_field(&parameters)?;
                let quantity = u64_field(&parameters, "quantity")?;
                self.check_move_policy(&parameters, from, to)?;
                // Doc 48e (exchange G7): the destination's room, by the plan the offer carried.
                if from != to {
                    self.move_room(txn, &parameters, to, &commodity, quantity)?;
                }
                let moved = self
                    .families
                    .transfer(txn, from, to, &commodity, quantity)
                    .map_err(|source| refuse(&source))?;
                // E7c2 fold C6: a same-endpoint move is a no-op HIT on purpose
                // (deviation (g)) and writes nothing — so it must publish no
                // `inventory.transferred` fact either. It used to commit a
                // marker naming a quantity that never moved, and
                // `FactProvider::resolve` returns only `{satisfied, actor, at}`,
                // so no consumer of D-E7-31's gate could tell the difference.
                if moved.moved > 0 {
                    self.write_marker(
                        txn,
                        invocation,
                        FACT_TRANSFERRED,
                        Some(from),
                        Some(to),
                        &commodity,
                        quantity,
                        &now,
                        wall,
                    )?;
                }
                data.insert("from".to_owned(), json!(from.vault().0));
                data.insert("to".to_owned(), json!(to.vault().0));
                data.insert("commodity".to_owned(), json!(commodity.as_str()));
                data.insert("quantity".to_owned(), json!(quantity));
                data.insert("balance".to_owned(), json!(moved.balance));
                data.insert("available".to_owned(), json!(moved.available));
                if from == to {
                    format!("{quantity} {commodity} was already there; nothing moved.")
                } else {
                    format!("Moved {quantity} {commodity} to {to}.")
                }
            }
            InventoryVerb::Split => {
                // E7c2 fold C1: the `endpoint` Choice the offer minted from the
                // actor's own live set is READ here, not decoration. Before the
                // fold the three lot arms never read it, so the list authorised
                // endpoint A while the mechanic mutated endpoint B.
                let endpoint = endpoint_field(&parameters, "endpoint")?;
                let lot = lot_field(&parameters, "lot")?;
                let quantity = u64_field(&parameters, "quantity")?;
                let child = crate::pool::derive_lot_id(invocation.request(), 0)
                    .map_err(|source| refuse(&source))?;
                let created = self
                    .families
                    .split(txn, endpoint, lot, quantity, child)
                    .map_err(|source| refuse(&source))?;
                // E7c2 fold C11: every verb that mints a lot publishes
                // `inventory.lot.created`, so a consumer waiting on a split-off
                // parcel does not wait for ever.
                self.write_marker(
                    txn,
                    invocation,
                    FACT_LOT_CREATED,
                    None,
                    Some(created.endpoint()),
                    created.commodity(),
                    created.quantity(),
                    &now,
                    wall,
                )?;
                data.insert("lot".to_owned(), json!(created.id().0));
                data.insert("parent".to_owned(), json!(lot.0));
                data.insert("quantity".to_owned(), json!(quantity));
                format!("Split {quantity} off {lot} into {}.", created.id())
            }
            InventoryVerb::Merge => {
                let endpoint = endpoint_field(&parameters, "endpoint")?;
                let lots = lots_field(&parameters)?;
                let child = crate::pool::derive_lot_id(invocation.request(), 0)
                    .map_err(|source| refuse(&source))?;
                let created = self
                    .families
                    .merge(txn, endpoint, &lots, child)
                    .map_err(|source| refuse(&source))?;
                self.write_marker(
                    txn,
                    invocation,
                    FACT_LOT_CREATED,
                    None,
                    Some(created.endpoint()),
                    created.commodity(),
                    created.quantity(),
                    &now,
                    wall,
                )?;
                data.insert("lot".to_owned(), json!(created.id().0));
                data.insert("quantity".to_owned(), json!(created.quantity()));
                data.insert(
                    "parents".to_owned(),
                    json!(lots.iter().map(|lot| lot.0).collect::<Vec<_>>()),
                );
                format!("Merged {} lots into {}.", lots.len(), created.id())
            }
            InventoryVerb::Dissolve => {
                let endpoint = endpoint_field(&parameters, "endpoint")?;
                let lot = lot_field(&parameters, "lot")?;
                self.room_for(txn, &parameters, endpoint, lot)?;
                let (tranche, moved) = self
                    .families
                    .dissolve(txn, endpoint, lot)
                    .map_err(|source| refuse(&source))?;
                data.insert("lot".to_owned(), json!(lot.0));
                data.insert("tranche".to_owned(), json!(tranche.0));
                data.insert("balance".to_owned(), json!(moved.balance));
                data.insert("available".to_owned(), json!(moved.available));
                format!("Dissolved {lot} into {tranche}.")
            }
            InventoryVerb::Crystallize => {
                let endpoint = endpoint_field(&parameters, "endpoint")?;
                let commodity = commodity_field(&parameters)?;
                let quantity = u64_field(&parameters, "quantity")?;
                let grade = parameters
                    .get("grade")
                    .and_then(Value::as_u64)
                    .and_then(|value| u8::try_from(value).ok())
                    .and_then(|value| Grade::new(value).ok())
                    .ok_or_else(|| {
                        error(
                            ActionErrorCode::InvalidRequest,
                            format!("a grade is 0 to {MAX_GRADE}"),
                        )
                    })?;
                let child = crate::pool::derive_lot_id(invocation.request(), 0)
                    .map_err(|source| refuse(&source))?;
                let (created, moved) = self
                    .families
                    .crystallize(txn, endpoint, &commodity, quantity, grade, child)
                    .map_err(|source| refuse(&source))?;
                self.write_marker(
                    txn,
                    invocation,
                    FACT_LOT_CREATED,
                    None,
                    Some(endpoint),
                    &commodity,
                    quantity,
                    &now,
                    wall,
                )?;
                data.insert("lot".to_owned(), json!(created.id().0));
                data.insert("endpoint".to_owned(), json!(endpoint.vault().0));
                data.insert("commodity".to_owned(), json!(commodity.as_str()));
                data.insert("quantity".to_owned(), json!(quantity));
                data.insert("balance".to_owned(), json!(moved.balance));
                data.insert("available".to_owned(), json!(moved.available));
                format!("Crystallized {quantity} {commodity} as {}.", created.id())
            }
        };
        data.insert("summary".to_owned(), json!(summary));
        let outcome = RulesValue::new(self.outcome.clone(), json!(data)).map_err(|_| {
            error(
                ActionErrorCode::BoundsExceeded,
                "inventory outcome exceeds canonical bounds",
            )
        })?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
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
            return Err("unknown inventory definition".to_owned());
        };
        if definition.payload() != payload
            || definition.references() != references
            || definition.is_current() != *current
        {
            return Err("inventory definition shape mismatch".to_owned());
        }
        Ok(())
    }
}

/// Register the outcome, the five actions and their providers — **and, when the
/// composition wired one, E7r2 P2's sixth action**.
///
/// The salvage action is registered *here* rather than from a second `register` of
/// its own for one structural reason: `reg.definition_validator` takes one closure per
/// `(owner, kind)`, and this crate's `"action"` validator is `exact_validator` over
/// the whole descriptor set. Registering a second one would either collide or make the
/// first inexact. So the descriptor joins the list and the set stays exact — which is
/// also why a salvage action that was never composed is not merely unreachable but
/// **absent from the registry**, the fail-closed shape `salvage::action_ref` reports.
///
/// It is **not** an [`InventoryVerb`]: the enum stays at five, and
/// `mush-market/tests/e7r2.rs` pins it.
///
/// # Errors
/// [`ModError`] if any definition or provider registration is refused.
pub fn register(
    reg: &mut Registrar<'_>,
    families: &InventoryFamilies,
    salvage: Option<&std::sync::Arc<dyn crate::salvage::SalvageSource>>,
    capacity: Option<&std::sync::Arc<dyn PoolCapacity>>,
    move_policy: Option<&std::sync::Arc<dyn MovePolicy>>,
) -> Result<(), ModError> {
    let outcome_descriptor = descriptor(
        "outcome",
        OUTCOME_ID,
        json!({ "fields": ["actor", "verb", "summary"] }),
    )?;
    reg.definition_validator(
        DefinitionKind::new("outcome").map_err(|error| ModError::msg(error.to_string()))?,
        exact_validator(std::slice::from_ref(&outcome_descriptor)),
    )?;
    let outcome = reg.definition(outcome_descriptor)?;

    let verbs = [
        InventoryVerb::Move,
        InventoryVerb::Split,
        InventoryVerb::Merge,
        InventoryVerb::Dissolve,
        InventoryVerb::Crystallize,
    ];
    let mut descriptors = verbs
        .iter()
        .map(|verb| {
            descriptor(
                "action",
                verb.id(),
                json!({ "subject": "self_actor", "targets": 0, "family": "inventory.pool" }),
            )
            .map(|descriptor| descriptor.with_references(vec![outcome.clone()]))
        })
        .collect::<Result<Vec<_>, ModError>>()?;
    // E7r2 P2: the sixth descriptor exists only on a composition that wired a
    // `SalvageSource`, so the validated set on an unwired server is byte-identical to
    // cut 2's five.
    let salvage_descriptor = salvage
        .map(|_| {
            descriptor(
                "action",
                crate::salvage::ACTION_SALVAGE,
                json!({ "subject": "self_actor", "targets": 0, "family": "inventory.lot" }),
            )
            .map(|descriptor| descriptor.with_references(vec![outcome.clone()]))
        })
        .transpose()?;
    if let Some(descriptor) = &salvage_descriptor {
        descriptors.push(descriptor.clone());
    }
    reg.definition_validator(
        DefinitionKind::new("action").map_err(|error| ModError::msg(error.to_string()))?,
        exact_validator(&descriptors),
    )?;
    for (verb, descriptor) in verbs.into_iter().zip(descriptors) {
        let action = reg.definition(descriptor)?;
        reg.action_provider(
            action.clone(),
            InventoryProvider {
                verb,
                action,
                outcome: outcome.clone(),
                families: families.clone(),
                capacity: capacity.cloned(),
                move_policy: (verb == InventoryVerb::Move)
                    .then(|| move_policy.cloned())
                    .flatten(),
            },
        )?;
    }
    if let Some(descriptor) = salvage_descriptor {
        let action = reg.definition(descriptor)?;
        if let Some(provider) =
            crate::salvage::provider_for(action.clone(), outcome, families, salvage, capacity)
        {
            reg.action_provider(action, provider)?;
        }
    }
    Ok(())
}

/// The registered `DefinitionRef` for one verb, rebuilt from the frozen
/// registry so a command handler can name it without holding a handle.
///
/// # Errors
/// `None` when the definition registry is not frozen or the id is unknown.
#[must_use]
pub fn action_ref(registry: &mush_core::Registry, verb: InventoryVerb) -> Option<DefinitionRef> {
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

/// Whether an endpoint is one this actor may **read**, for the command layer's
/// **byte-identical** refusal (§4 rule 4): an endpoint the viewer may not read
/// and one that does not exist answer the same way.
///
/// E7c2 fold C8 / owner decision D4: this delegates to E3's own
/// `may_view_vault` — staff, the exact object-owner, or `vault.view` on the
/// vault's scope under `scope_coherent`. It used to be a predicate of cut 2's
/// own, which disagreed with `@vault/show` in both directions: a `vault.view`
/// grantee got `NO_SUCH_ENDPOINT` from `@inv/show`, and an org's money-posting
/// grantee got a read they had never been given.
///
/// The one addition is fold R7's: **staff see a quarantined endpoint** even when
/// the economy hydrated no vault for it, because otherwise the quantity stranded
/// there is invisible to the only people who could reconcile it.
#[must_use]
pub fn endpoint_visible(world: &mush_core::World, actor: ObjId, endpoint: EndpointRef) -> bool {
    if mush_economy::may_view_vault(world, actor, endpoint.vault()) {
        return true;
    }
    mush_core::perm::has_role(world, actor, mush_core::Role::Royalty)
        && world
            .module_state::<crate::store::InventoryStore>()
            .is_some_and(|store| store.is_quarantined(endpoint))
}

/// The endpoint's live state, for a command's own pre-check.
#[must_use]
pub fn endpoint_status(world: &mush_core::World, endpoint: EndpointRef) -> EndpointState {
    endpoint_state(world, endpoint.vault())
}

/// The tranche id one endpoint's commodity pools into at `generation`, for a
/// projection. The root is a sequence (fold B2), so a projection that wants the
/// current one asks `InventoryFamilies::tranche_for` inside a transaction.
///
/// # Errors
/// [`InventoryError::Identity`] if the canonical value cannot be hashed.
pub fn tranche_of(
    endpoint: EndpointRef,
    commodity: &CanonicalId,
    generation: u32,
) -> Result<TrancheId, InventoryError> {
    crate::pool::tranche_key(endpoint, commodity, generation)
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::{InventoryHandleCell, InventoryModule};
    use mush_core::{
        CommitToken, GOD, IdempotencyKey, IdempotencyScope, ObjKind, OfferExecutionContext,
        OfferSubmission, RequestUid, ScopedIdempotencyKey,
    };
    use mush_economy::{EconomyModule, EconomyStore};
    use mush_testkit::TestWorld;
    use serde_json::json;
    use std::sync::Arc;
    type Result<T = ()> = std::result::Result<T, Box<dyn std::error::Error>>;

    /// Doc 18 cut IC14 row 1: an offer drafted before the cut carries no
    /// `"wall"` stamp and is refused (re-drafted), never stamped with a guess;
    /// a non-integer stamp refuses the same way.
    #[test]
    fn ic14_an_offer_without_a_wall_stamp_is_refused() {
        let params = |value: serde_json::Value| value.as_object().cloned().unwrap_or_default();
        assert!(prepare_wall(&params(json!({ "now": 1 }))).is_err());
        assert!(prepare_wall(&params(json!({ "now": 1, "wall": "soon" }))).is_err());
        assert!(matches!(
            prepare_wall(&params(json!({ "now": 1, "wall": 1_700_000_000 }))),
            Ok(1_700_000_000)
        ));
    }

    /// Policy that admits only explicit directed pairs `(from, to)` (plus optional same-endpoint).
    #[derive(Debug)]
    struct PairPolicy {
        allowed: Vec<(EndpointRef, EndpointRef)>,
    }

    impl MovePolicy for PairPolicy {
        fn admit(
            &self,
            _w: &mush_core::World,
            _actor: ObjId,
            from: EndpointRef,
            to: EndpointRef,
        ) -> std::result::Result<(), String> {
            if self.allowed.contains(&(from, to)) {
                Ok(())
            } else {
                Err("blocked by move policy".to_owned())
            }
        }

        fn admit_recovery(
            &self,
            w: &mush_core::World,
            actor: ObjId,
            from: EndpointRef,
            to: EndpointRef,
        ) -> std::result::Result<(), String> {
            self.admit(w, actor, from, to)
        }
    }

    fn make_vault(w: &mut TestWorld, owner: ObjId, name: &str) -> Result<EndpointRef> {
        let object = w.world_mut().create(ObjKind::Thing, name, owner, None)?;
        w.run(
            GOD,
            &format!(
                "@vault/create {name}=container:#{} owner=#{}",
                object.0, owner.0
            ),
        );
        let id = w
            .world()
            .module_state::<EconomyStore>()
            .ok_or("economy")?
            .snapshot()
            .vaults()
            .find(|v| v.name.as_str() == name)
            .ok_or("vault")?
            .id;
        Ok(EndpointRef(id))
    }

    fn direct_move(
        w: &mut TestWorld,
        actor: ObjId,
        from: EndpointRef,
        to: EndpointRef,
        qty: u64,
        salt: u8,
    ) -> std::result::Result<(), String> {
        let action = action_ref(&w.engine().registry, InventoryVerb::Move)
            .ok_or_else(|| "missing inv_move".to_owned())?;
        let principal = PrincipalId::Object { id: actor };
        let query = w
            .engine()
            .legal_action_query(principal.clone(), actor, PerceivedRef::SelfActor)
            .map_err(|e| format!("query: {e:?}"))?;
        let offers = w
            .engine()
            .project_legal_actions(&query)
            .map_err(|e| format!("project: {e:?}"))?;
        let offer = offers
            .projected_for_action(&action)
            .ok_or_else(|| "no_offer".to_owned())?
            .clone();
        let req = RequestUid::from_bytes([salt; 16]);
        let key = ScopedIdempotencyKey::new(
            IdempotencyScope {
                principal: principal.clone(),
                owner: crate::record::owner(),
                namespace: CanonicalId::new("inv_test").map_err(|e| e.to_string())?,
            },
            1,
            IdempotencyKey::Request(req),
        );
        let resolved = w
            .engine()
            .resolve_legal_action(
                &offers,
                OfferExecutionContext {
                    request: req,
                    principal,
                    actor,
                    idempotency: key,
                    viewer_scope: query.viewer_scope(),
                    now: None,
                },
                OfferSubmission {
                    offer: offer.offer(),
                    subject: PerceivedRef::SelfActor,
                    targets: Vec::new(),
                    parameters: json!({
                        "from": from.vault().0.to_string(),
                        "to": to.vault().0.to_string(),
                        "commodity": "iron",
                        "quantity": qty,
                    }),
                },
            )
            .map_err(|e| format!("resolve: {e:?}"))?;
        let (act, inv, _) = resolved.into_authoritative_parts();
        let (prepared, _) = w
            .engine_mut()
            .prepare_registered_authoritative_action(
                &act,
                inv.invocation(),
                CommitToken::from_bytes([salt; 16]),
            )
            .map_err(|e| format!("prepare: {e:?}"))?;
        let (_, install) = prepared.into_parts();
        w.engine_mut()
            .install_prepared_action(install)
            .map_err(|e| format!("install: {e:?}"))
    }

    /// HIGH-21 regression: direct `inv_move` submissions (bypassing `@inv/move`) must still be
    /// gated by the registered `MovePolicy` in both `project_offer` and `prepare_authoritative`,
    /// while admitted pairs and staff moves succeed.
    #[test]
    fn high21_direct_inv_move_enforces_move_policy() -> Result {
        // First build a world with an empty policy to check total-denial yields no offer,
        // then a world where A->C and B->A are allowed (so A and B are both in from/to choices)
        // while A->B is forbidden.
        let cell: InventoryHandleCell = Arc::default();
        // Predict vault ids: 0, 1, 2 for A, B, C.
        let policy = Arc::new(PairPolicy {
            allowed: vec![
                (EndpointRef(VaultId(0)), EndpointRef(VaultId(2))),
                (EndpointRef(VaultId(1)), EndpointRef(VaultId(0))),
            ],
        });
        let inventory = InventoryModule::new()
            .with_handle_cell(Arc::clone(&cell))
            .with_move_policy(policy);
        let mut w =
            TestWorld::with_modules(vec![Box::new(EconomyModule::new()), Box::new(inventory)]);
        w.engine_mut().set_offer_keys(
            mush_core::OfferKeyRing::new(
                mush_core::OfferSecret::new(1, [0x41; 32]).map_err(|e| format!("{e:?}"))?,
                [],
            )
            .map_err(|e| format!("{e:?}"))?,
        );
        w.world_mut().set_now(1000);
        let pilot = w.spawn_player("Pilot");
        let a = make_vault(&mut w, pilot, "HoldA")?;
        let b = make_vault(&mut w, pilot, "HoldB")?;
        let c = make_vault(&mut w, pilot, "HoldC")?;
        check_eq!(a.vault().0, 0);
        check_eq!(b.vault().0, 1);
        check_eq!(c.vault().0, 2);

        let families = cell.get().ok_or("families")?.clone();
        let iron = CanonicalId::new("iron")?;
        {
            let mut txn = w.engine_mut().action_transaction(&families.pools)?;
            families.credit(&mut txn, a, &iron, 50)?;
            let (_, install) = txn.prepare()?.into_parts();
            w.engine_mut().install_prepared_action(install)?;
        }

        // Direct `inv_move` for forbidden pair A -> B fails (even though A is an allowed `from`
        // and B is a valid endpoint, B is dropped from `to` choices -> resolve fails!).
        let err_ab = direct_move(&mut w, pilot, a, b, 10, 1);
        check!(err_ab.is_err(), "A -> B must be refused by MovePolicy");

        // Direct `inv_move` for B -> C (B is in `from` choices via B->A, C is in `to` choices via
        // A->C, so BOTH endpoints appear in parameter choices, yet pair (B, C) is NOT admitted!).
        {
            let mut txn = w.engine_mut().action_transaction(&families.pools)?;
            families.credit(&mut txn, b, &iron, 20)?;
            let (_, install) = txn.prepare()?.into_parts();
            w.engine_mut().install_prepared_action(install)?;
        }
        let err_bc = direct_move(&mut w, pilot, b, c, 5, 2);
        check!(
            err_bc.as_ref().is_err_and(|e| e.starts_with("prepare:")),
            "B -> C must be refused inside prepare_authoritative: {err_bc:?}"
        );

        // Direct `inv_move` for admitted pair A -> C succeeds.
        direct_move(&mut w, pilot, a, c, 10, 3).map_err(|e| format!("A -> C should pass: {e}"))?;

        // Staff (GOD) is exempt from MovePolicy and can move A -> B directly.
        direct_move(&mut w, GOD, a, b, 5, 4).map_err(|e| format!("staff move should pass: {e}"))?;

        // When MovePolicy admits NO pair at all for an actor, no `inv_move` offer is projected.
        let stranger = w.spawn_player("Stranger");
        let _d = make_vault(&mut w, stranger, "HoldD")?;
        let action = action_ref(&w.engine().registry, InventoryVerb::Move).ok_or("action")?;
        let query = w.engine().legal_action_query(
            PrincipalId::Object { id: stranger },
            stranger,
            PerceivedRef::SelfActor,
        )?;
        let offers = w.engine().project_legal_actions(&query)?;
        check!(
            offers.projected_for_action(&action).is_none(),
            "actor with no policy-admitted pairs must receive no inv_move offer"
        );
        Ok(())
    }
}
