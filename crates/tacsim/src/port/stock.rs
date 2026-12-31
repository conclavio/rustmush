//! **Finite seeded stock and the lapsed-hold release** (doc 18 cut IC8; doc 18 §4.3
//! "Finite seeded stock", "The driver"; D-18-26, D-18-32, Q-18-31; lead rulings L4,
//! L5, L7, L19, L20).
//!
//! Six things live here, all driven by the `tacsim.port` tick
//! ([`crate::port_tick`]), which runs as GOD and submits nothing itself: every
//! authoritative act below is made inside `Fire::as_principal`, as the principal it
//! is for, at most one per principal per fire (D-18-32).
//!
//! - **`tacsim_port_stock`, tacsim's first production action provider**
//!   (`StockProvider`): one op — refuse when the stock issue's receipt exists,
//!   otherwise `mint_origin` the authored quantity into the storefront vault as a
//!   `Lineage::Origin` lot and insert the [`StockReceipt`] **in the same bundle**.
//!   The receipt is the durable replay guard (idempotency keys do not survive a
//!   reboot). The offer carries the clerk's stock rows as **server-authenticated
//!   fixed parameters**, derived from the port map at projection (lead ruling L4, the
//!   IC7 `paid` precedent): the submission names a row by its issue key only, and the
//!   prepare re-derives the issue id and refuses a receipted row.
//! - **The stock arm** (`stock_step`): one step per port clerk per fire — mint a
//!   row with no receipt, dissolve a minted lot into the storefront pool, and once
//!   every row is seeded list each ask as a Draw (`Supply::Stock` on the storefront)
//!   when no listing stands, no Draw on the pool is in flight and the pool holds
//!   stock (lead ruling L5's one rule). The drift check pages once per boot per pool
//!   (lead ruling L19). The clerk is a Thing: nobody is notified.
//! - **The intake drip** (`drip_step`; doc 20 cut SM.5, §7.3, Q-20-11): the stock
//!   arm's step for a bid with a `refresh` (the Ceres ore intakes), after the ask list
//!   step and before the lapsed-bid re-post. Once an IC-day boundary has passed since
//!   the row's last post (`BidRow.posted_ic`), the clerk withdraws the standing bid
//!   and posts it afresh at `min(cap, unfilled + per_ic_day)` within what the house
//!   can fund (`drip_target`); one act a fire. A standing bid near its deadline is
//!   renewed at its standing quantity, a lapsed one comes back at one drip, and one
//!   withdrawn by hand waits for its deadline. **One drip per IC day at most**, measured
//!   from the last post: downtime accrues nothing beyond one, and a row that waited at
//!   its cap through a quiet IC day holds **one banked drip** (its `posted_ic` is not
//!   advanced), spent at the first fire after a sale into it — never more than one. A
//!   row whose act the market refused having moved nothing waits for the next IC day,
//!   so it never stalls the rows after it (lead ruling L24's rule).
//! - **The mill** (`crate::port::mill`; doc 20 cut SM.12a, §7.3 "The mill"): after the
//!   intake drip and before the lapsed-bid re-post, one restock or one batch a fire: a
//!   restock raises a house's drawn ask by the units its mills made and the ask does not
//!   yet carry (`mush_market::restock_ask`, the counter in the same outbox); a batch debits
//!   ore and credits product at the storefront under the mill's ledger
//!   (`tacsim_port_mill`). The drift check and the list step read the milled units not yet
//!   listed, so the gap between a batch and its restock never pages.
//! - **A haul through a storefront** (`crate::port::carried`): an organization's haul loads out
//!   of its house's storefront pool and may land in one, moving the pool and never the listing.
//!   Before the drift check the clerk lowers or raises the ask by the landed leg, one act a
//!   fire, and marks the haul's record in the same outbox.
//! - **Rounds that a workshop sold out of the stores** (`follow_bay`): the bay moves the asks itself
//!   as its draw lands, ahead of this arm, and back when a canceled order returns them.
//! - **The lapsed-hold release arm** (`release_verify`, `release_agent`,
//!   `release_step`): a player's hold-backed lot listing that lapsed is released
//!   by the tick acting **as the vault's owner** through
//!   `mush_market::release_lapsed_hold` — never by the GOD market sweep (D-18-26,
//!   Q-18-31; lead ruling L7) — and the holder is told once, on a later fire, after
//!   the market sweep has deleted the listing (the pull verification: the sweep
//!   deletes it only once the hold reads `Gone`).
//!
//! **The typed-family key rule** (lead 2c-iii): the receipt family's value validator
//! cannot see the key, so a writer derives the key from the value (the prepare
//! re-derives the [`StockIssueId`]) and every reader re-checks it
//! (`receipt_at`); a mismatch reads as unreadable — fail closed, logged once.

use std::collections::BTreeMap;
use std::sync::atomic::{AtomicBool, Ordering};

use mush_core::{
    ActionErrorCode, ActionInvocation, ActionProvider, ActionTxn, AuthoritativeActionOutput,
    CanonicalId, Ctx, DefinitionRef, GOD, IdempotencyKeyText, ObjId, PerceivedRef,
    ProjectedParameter, ProjectedParameterKind, ProjectedParameterSchema, ProjectedTargetSchema,
    ProviderOfferDraft, RevisionSet, RulesValue, StateFamilyHandle, SubjectKey, World,
};
use mush_economy::{Amount, CatalogRef, VaultId};
use mush_inventory::record::{EndpointRef, Grade, LotId};
use mush_inventory::{InventoryFamilies, InventoryVerb};
use mush_market::{ListingId, MarketStore, MarketVisibility, Supply};
use mush_org::PrincipalId;
use serde_json::{Map, Value, json};

use crate::definitions::content::LANE_PACK;
use crate::port::def::PortDef;
use crate::port::families::{PortHandles, StockIssueId, StockReceipt};
use crate::port::map::PortMap;
use crate::port::readiness::report_ports;
use crate::port_tick::{
    Fire, PortTickState, Reads, Step, SwapRefused, gone, notify, port_error, read_pool,
};
use crate::store::TacsimStore;

/// The mint action's id (doc 18 §4.3).
pub const STOCK_ACTION: &str = "tacsim_port_stock";
/// The mint's outcome id.
pub const STOCK_OUTCOME: &str = "tacsim_port_stock_result";
/// The most stock rows one clerk's offer carries (every vendor of its port).
pub const MAX_CLERK_ROWS: usize = 64;
/// How many times one stock row's mint is submitted with no receipt before the clerk
/// skips it for the boot (doc 18 cut IC14 row 29; lead ruling L24): a mint the prepare
/// always refuses (a tampered map row) never stalls the port's arm.
pub const MAX_STOCK_ATTEMPTS: u8 = 3;
/// A mint's idempotency-key prefix: `tacsim.port.stock/<issue key text>`.
pub const STOCK_KEY_PREFIX: &str = "tacsim.port.stock/";
/// A dissolve's idempotency-key prefix: `tacsim.port.dissolve/<issue key text>`.
pub const DISSOLVE_KEY_PREFIX: &str = "tacsim.port.dissolve/";
/// The `ExternalRef.kind` a minted lot's `Lineage::Origin` names.
pub const STOCK_SOURCE_KIND: &str = "port.stock";
/// The release arm's in-flight ceiling (RAM).
pub const MAX_RELEASING: usize = 64;
/// Fires a staged release is left before it may be re-staged (about two minutes at
/// the 5 s cadence: two market sweeps of grace). A refused release waits the same
/// grace before it is offered again (`PortTickState.release_backoff`).
pub(crate) const RELEASE_GRACE_FIRES: u64 = 24;
/// Fires an in-flight release is watched before it is dropped (about twenty minutes).
const RELEASE_WATCH_FIRES: u64 = 240;

/// One staged lapsed-hold release, awaiting its pull verification (RAM only).
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct Releasing {
    /// The vault's owner the release was staged as.
    pub holder: ObjId,
    /// `PortTickState.fires` when it was staged.
    pub staged_fire: u64,
    /// The quantity the hold reserved.
    pub quantity: u64,
    /// The catalogue entry's name.
    pub name: String,
}

// ---- the typed-family key rule ---------------------------------------------------

/// Set once the first key mismatch has been logged (the rule logs once per process).
static KEY_MISMATCH_LOGGED: AtomicBool = AtomicBool::new(false);

fn checked(found: Option<&StockReceipt>, id: &StockIssueId) -> Result<Option<StockReceipt>, ()> {
    match found {
        None => Ok(None),
        Some(receipt) if receipt.issue_id().ok().as_ref() == Some(id) => Ok(Some(receipt.clone())),
        Some(_) => {
            if !KEY_MISMATCH_LOGGED.swap(true, Ordering::Relaxed) {
                tracing::error!(
                    key = %id.key_text(),
                    "tacsim: a stock receipt is stored under another issue's key; it reads as \
                     unreadable (fail closed)"
                );
            }
            Err(())
        }
    }
}

/// **One stock receipt, read through this module's own typed-state lens**, with the key
/// re-checked (`receipt.issue_id() == key`; lead 2c-iii). `Err` when the lens refuses or
/// the receipt names another issue — never "absent".
pub(crate) fn receipt_at(
    ctx: &impl Reads,
    handle: &StateFamilyHandle<StockIssueId, StockReceipt>,
    id: &StockIssueId,
) -> Result<Option<StockReceipt>, ()> {
    let found = ctx.record(handle, id).map_err(|_| ())?;
    checked(found, id)
}

// ---- the clerk's port ------------------------------------------------------------

/// **Whether a lane port entry is latched now** (doc 18 cut IC14 row 31; lead ruling
/// L25): the lane's content latch is applied, not retired, and its entries hold
/// `entry`. A port entry a later lane version dropped keeps its port map (retire keeps
/// the map so a later apply reuses every row), but its clerk idles. Read per entry from
/// the content latch only — never `TacsimStore::applied_in`'s legacy-seed fallback,
/// which is for routes, not for a port's clerk.
#[must_use]
pub(crate) fn entry_latched(w: &World, entry: &CanonicalId) -> bool {
    let Ok(lane) = CanonicalId::new(LANE_PACK) else {
        return false;
    };
    w.module_state::<mush_content::ContentState>()
        .and_then(|content| content.latches.applied(&lane))
        .is_some_and(|applied| !applied.is_retired() && applied.entries().contains_key(entry))
}

/// The lane port whose map records `clerk` as its stock clerk, with its entry (cloned,
/// so the caller may hold `&mut Ctx`). `None` when no present lane map names it, or
/// (doc 18 cut IC14 row 31) when the map's entry is no longer latched.
pub(crate) fn clerk_port(w: &World, clerk: ObjId) -> Option<(PortMap, PortDef)> {
    let store = w.module_state::<TacsimStore>()?;
    let map = store.port_maps().find(|map| {
        map.pack.as_str() == LANE_PACK && map.clerk.as_ref().is_some_and(|c| c.thing == clerk.0)
    })?;
    if !entry_latched(w, &map.entry) {
        return None;
    }
    let (_, ports) = report_ports(store, w);
    let def = ports
        .into_iter()
        .find(|(entry, _)| *entry == map.entry)
        .map(|(_, def)| def.clone())?;
    Some((map.clone(), def))
}

/// **The clerk's stock rows as the offer's fixed parameters** (lead ruling L4): every
/// stock row of every vendor the clerk's map records, keyed by issue key text in
/// ascending order, at most [`MAX_CLERK_ROWS`]. Derived from authoritative state at
/// projection — never from the submitter.
pub(crate) fn clerk_rows(w: &World, clerk: ObjId) -> BTreeMap<String, Value> {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return BTreeMap::new();
    };
    let mut rows = rows_of(store.port_maps(), clerk);
    // Doc 39 cut IN.2: a part row carries the hardware row its lots are, for their `Seeded`
    // provenance (the prepare has no world to look it up in).
    for row in rows.values_mut() {
        let good = row
            .get("good")
            .and_then(Value::as_str)
            .and_then(|g| CanonicalId::new(g).ok());
        if let (Some(good), Some(map)) = (good, row.as_object_mut())
            && crate::port_tick::is_part(&good)
            && let Some(part) = part_row_of(w, &good)
            && let Ok(value) = serde_json::to_value(&part)
        {
            map.insert("part".to_owned(), value);
        }
    }
    rows
}

/// **The hardware row a part good is** (doc 39 cut IN.2): the catalogue's part index read
/// backwards, any component that stocks as `good`. A core module (doc 48 unit PL.7) is its core's
/// definition: made, stocked and delivered with provenance like any part, it is never in the part
/// index, so no bay fits it and no strip or scrap yields one.
pub(crate) fn part_row_of(w: &World, good: &CanonicalId) -> Option<DefinitionRef> {
    let definitions = w.module_state::<TacsimStore>()?.definitions();
    definitions
        .parts
        .values()
        .find(|row| &row.commodity == good)
        .map(|row| row.row.clone())
        .or_else(|| crate::port::bill::core_module_row(definitions, good))
}

/// **The `n`th one-unit lot a part stock issue mints** (doc 39 cut IN.2): the issue's own lot
/// id first ([`StockIssueId::lot_id`], the receipt's `lot`), then one derived per unit.
#[must_use]
pub fn seed_lot_id(id: &StockIssueId, n: u64) -> LotId {
    if n == 0 {
        return id.lot_id();
    }
    mush_core::CanonicalHash::for_canonical_value(
        "tacsim.stock_part_lot.v1",
        1,
        &json!({ "issue": id.key_text(), "unit": n }),
        1024,
    )
    .map_or_else(
        |_| id.lot_id(),
        |hash| {
            let mut head = [0_u8; 8];
            head.copy_from_slice(&hash.as_bytes()[..8]);
            LotId(u64::from_be_bytes(head))
        },
    )
}

/// [`clerk_rows`] over a set of port maps (pure).
fn rows_of<'a>(maps: impl Iterator<Item = &'a PortMap>, clerk: ObjId) -> BTreeMap<String, Value> {
    let mut rows: BTreeMap<String, Value> = BTreeMap::new();
    for map in maps.filter(|map| {
        map.pack.as_str() == LANE_PACK && map.clerk.as_ref().is_some_and(|c| c.thing == clerk.0)
    }) {
        for (org, vendor) in &map.vendors {
            for row in &vendor.stock {
                rows.insert(
                    row.id.clone(),
                    json!({
                        "pack": map.pack.as_str(),
                        "entry": map.entry.as_str(),
                        "org": org.as_str(),
                        "good": row.good.as_str(),
                        "issue": row.issue,
                        "qty": row.qty,
                        "grade": row.grade,
                        "vault": vendor.vault,
                        "lot": row.lot,
                        "clerk": clerk.0,
                    }),
                );
            }
        }
    }
    rows.into_iter().take(MAX_CLERK_ROWS).collect()
}

// ---- the provider ------------------------------------------------------------------

/// **`tacsim_port_stock`** (doc 18 §4.3 "Finite seeded stock"; lead ruling L4).
pub(crate) struct StockProvider {
    pub action: DefinitionRef,
    pub outcome: DefinitionRef,
    pub receipts: StateFamilyHandle<StockIssueId, StockReceipt>,
    pub inventory: InventoryFamilies,
    /// `tacsim.bay_parts` (doc 39 cut IN.2): a part seed's `Seeded` rows.
    pub parts: StateFamilyHandle<LotId, crate::port::bay_work::act::PartProvenance>,
}

fn invalid() -> mush_core::ActionError {
    port_error(
        ActionErrorCode::InvalidRequest,
        "the stock mint is self-scoped, takes no targets and names one stock issue",
    )
}

fn text<'p>(entry: &'p Map<String, Value>, key: &str) -> Result<&'p str, mush_core::ActionError> {
    entry.get(key).and_then(Value::as_str).ok_or_else(invalid)
}

fn number(entry: &Map<String, Value>, key: &str) -> Result<u64, mush_core::ActionError> {
    entry.get(key).and_then(Value::as_u64).ok_or_else(invalid)
}

fn canonical(entry: &Map<String, Value>, key: &str) -> Result<CanonicalId, mush_core::ActionError> {
    CanonicalId::new(text(entry, key)?).map_err(|_| invalid())
}

/// The invocation's parameters, checked for shape: self-scoped, no targets, an object
/// naming one `issue`.
fn parameters(
    invocation: &ActionInvocation,
) -> Result<&Map<String, Value>, mush_core::ActionError> {
    if invocation.subject() != &PerceivedRef::SelfActor || !invocation.targets().is_empty() {
        return Err(invalid());
    }
    let parameters = invocation.parameters().as_object().ok_or_else(invalid)?;
    parameters
        .get("issue")
        .and_then(Value::as_str)
        .ok_or_else(invalid)?;
    Ok(parameters)
}

impl ActionProvider for StockProvider {
    fn validate_invocation(
        &self,
        invocation: &ActionInvocation,
    ) -> Result<(), mush_core::ActionError> {
        parameters(invocation).map(|_| ())
    }

    fn project_offer(
        &self,
        action: &DefinitionRef,
        query: &mush_core::LegalActionQuery,
        engine: &mush_core::Engine,
    ) -> Result<Option<ProviderOfferDraft>, mush_core::ActionError> {
        let SubjectKey::Object { id: subject } = query.truth_subject() else {
            return Ok(None);
        };
        if action != &self.action
            || query.actor() != *subject
            || query.projected_subject() != &PerceivedRef::SelfActor
        {
            return Ok(None);
        }
        let rows = clerk_rows(&engine.world, query.actor());
        if rows.is_empty() {
            return Ok(None);
        }
        let choices: Vec<String> = rows.keys().cloned().collect();
        let integrity = |message: &'static str| port_error(ActionErrorCode::Integrity, message);
        let definitions = engine
            .registry
            .definitions()
            .ok_or_else(|| integrity("the stock mint's definition registry is unavailable"))?;
        let mut guards = engine
            .registry
            .server_guard_set_builder(RevisionSet::default())
            .map_err(|_| integrity("the stock mint's guard registry is unavailable"))?;
        guards
            .add_definition(action.clone(), definitions)
            .map_err(|_| integrity("the stock mint's definition guard is unavailable"))?;
        let issue = ProjectedParameter {
            id: CanonicalId::new("issue")
                .map_err(|_| integrity("the stock mint's parameter id is invalid"))?,
            required: true,
            kind: ProjectedParameterKind::Choice { choices },
        };
        Ok(Some(ProviderOfferDraft {
            fixed_parameters: json!({ "rows": Value::Object(rows.into_iter().collect()) }),
            parameters: ProjectedParameterSchema::new(vec![issue])
                .map_err(|_| integrity("the stock mint's parameter schema is invalid"))?,
            targets: ProjectedTargetSchema::None,
            required_channels: Vec::new(),
            expires: None,
            presentation: mush_core::ActionPresentation::new(
                "tacsim-port-stock",
                "Mint port stock",
                "A port stock clerk mints one authored stock issue into its storefront.",
            )
            .map_err(|_| integrity("the stock mint's presentation is invalid"))?,
            guards: guards
                .finish()
                .map_err(|_| integrity("the stock mint's offer guards are invalid"))?,
        }))
    }

    fn prepare_authoritative(
        &self,
        invocation: &ActionInvocation,
        txn: &mut ActionTxn<'_>,
    ) -> Result<AuthoritativeActionOutput, mush_core::ActionError> {
        let parameters = parameters(invocation)?;
        let key = text(parameters, "issue")?;
        // 1. The server-authenticated rows (L4); an absent one is not this clerk's.
        let carried = parameters
            .get("rows")
            .and_then(Value::as_object)
            .ok_or_else(invalid)?;
        let entry = carried
            .get(key)
            .and_then(Value::as_object)
            .ok_or_else(invalid)?;
        let actor = invocation.actor();
        let first = self.plan_row(txn, key, entry, actor)?;
        // 5. The receipt is the replay guard.
        if first.prior {
            return Err(port_error(
                ActionErrorCode::Conflict,
                "that stock issue is already minted",
            ));
        }
        let (lot, qty, vault) = (first.receipt.lot, first.receipt.qty, first.receipt.vault.0);
        // Doc 39 cut IN.6: a bulk row's mint also lays every part row of the same vendor not
        // yet minted, so the workshop's stores cost the clerk no fire of its own at a boot.
        let mut planned = vec![first];
        if !crate::port_tick::is_part(&planned[0].receipt.good) {
            for (other, row) in carried {
                if other == key {
                    continue;
                }
                let Some(row) = row.as_object() else {
                    return Err(invalid());
                };
                let same_vendor = ["pack", "entry", "org"]
                    .iter()
                    .all(|field| row.get(*field) == entry.get(*field));
                let is_part = row
                    .get("good")
                    .and_then(Value::as_str)
                    .and_then(|good| CanonicalId::new(good).ok())
                    .is_some_and(|good| crate::port_tick::is_part(&good));
                if !same_vendor || !is_part {
                    continue;
                }
                let part = self.plan_row(txn, other, row, actor)?;
                if part.receipt.vault.0 != vault {
                    return Err(invalid());
                }
                if !part.prior {
                    planned.push(part);
                }
            }
        }
        // 6. The lots and the receipts, in this one bundle.
        let rows: Vec<_> = planned.iter().flat_map(|p| p.rows.clone()).collect();
        self.inventory
            .mint_origins_from(txn, EndpointRef(VaultId(vault)), &rows)
            .map_err(|_| {
                port_error(
                    ActionErrorCode::ProviderRejected,
                    "the stock lot could not be minted",
                )
            })?;
        for plan in planned {
            if let Some(definition) = &plan.part {
                for (_, _, _, lot, _) in &plan.rows {
                    let row = crate::port::bay_work::act::PartProvenance {
                        lot: *lot,
                        definition: definition.clone(),
                        condition: mush_tactics::field_ops::ComponentCondition::Intact,
                        legality: mush_tactics::field_ops::ProvenanceLegalityStatus::CleanTitle,
                        fitted_into: None,
                        origin: crate::port::bay_work::act::PartOrigin::Seeded {
                            receipt: plan.id.key_text(),
                        },
                    };
                    txn.insert(&self.parts, lot, row).map_err(|_| {
                        port_error(
                            ActionErrorCode::Integrity,
                            "the seeded part's provenance did not stage",
                        )
                    })?;
                }
            }
            txn.insert(&self.receipts, &plan.id, plan.receipt)
                .map_err(|_| {
                    port_error(
                        ActionErrorCode::Integrity,
                        "the stock receipt did not stage",
                    )
                })?;
        }
        let outcome = RulesValue::new(
            self.outcome.clone(),
            json!({ "actor": actor.0, "issue": key, "lot": lot, "qty": qty, "vault": vault }),
        )
        .map_err(|_| {
            port_error(
                ActionErrorCode::BoundsExceeded,
                "the stock mint's outcome exceeds canonical bounds",
            )
        })?;
        Ok(AuthoritativeActionOutput::new(outcome)
            .with_eligible_witnesses(vec![invocation.principal().clone()]))
    }
}

/// **One stock row, checked and planned** ([`StockProvider`]'s prepare): its issue, its receipt,
/// the lots it mints (each rooted in its own issue) and, for a part, the hardware row its
/// `Seeded` rows name; `prior` when its receipt already exists.
struct PlannedRow {
    id: StockIssueId,
    receipt: StockReceipt,
    rows: Vec<(CanonicalId, u64, Grade, LotId, mush_economy::ExternalRef)>,
    part: Option<DefinitionRef>,
    prior: bool,
}

impl StockProvider {
    /// Steps 2–5 of the prepare for the carried row `entry` under `key`.
    fn plan_row(
        &self,
        txn: &mut ActionTxn<'_>,
        key: &str,
        entry: &Map<String, Value>,
        actor: ObjId,
    ) -> Result<PlannedRow, mush_core::ActionError> {
        let pack = canonical(entry, "pack")?;
        let port = canonical(entry, "entry")?;
        let org = canonical(entry, "org")?;
        let good = canonical(entry, "good")?;
        let issue = u32::try_from(number(entry, "issue")?).map_err(|_| invalid())?;
        let qty = number(entry, "qty")?;
        let grade = u8::try_from(number(entry, "grade")?).map_err(|_| invalid())?;
        let vault = number(entry, "vault")?;
        let lot = number(entry, "lot")?;
        let clerk = u32::try_from(number(entry, "clerk")?).map_err(|_| invalid())?;
        // 2. The row is the acting clerk's.
        if clerk != actor.0 {
            return Err(port_error(
                ActionErrorCode::Unauthorized,
                "that stock issue is another clerk's",
            ));
        }
        // 3–4. The key, the lot and the grade re-derived from the row itself.
        let id = StockIssueId::derive(&pack, &port, &org, &good, issue).map_err(|_| {
            port_error(
                ActionErrorCode::Integrity,
                "the stock issue identity cannot be derived",
            )
        })?;
        if id.key_text() != key || id.lot_id().0 != lot {
            return Err(port_error(
                ActionErrorCode::Integrity,
                "the stock row does not name its own issue",
            ));
        }
        let grade_value = Grade::new(grade).map_err(|_| invalid())?;
        let prior = txn
            .get(&self.receipts, &id)
            .map_err(|_| {
                port_error(
                    ActionErrorCode::Integrity,
                    "the stock receipts are unavailable",
                )
            })?
            .is_some();
        let source = mush_economy::ExternalRef {
            provider: smol_str::SmolStr::new_static(crate::NS),
            kind: smol_str::SmolStr::new_static(STOCK_SOURCE_KIND),
            id: smol_str::SmolStr::new(format!("{pack}/{port}/{org}/{good}")),
            revision: Some(u64::from(issue)),
        };
        // Doc 39 cut IN.2 (Q-39-27): a part row mints one identified lot a unit, each with its
        // `Seeded` provenance row, and the clerk never dissolves them; any other row mints
        // one lot of the quantity, as it always has.
        let part = if crate::port_tick::is_part(&good) {
            let definition: DefinitionRef = entry
                .get("part")
                .cloned()
                .and_then(|v| serde_json::from_value(v).ok())
                .ok_or_else(invalid)?;
            if qty > crate::port::bay_work::act::MAX_ACT_ROWS as u64 {
                return Err(invalid());
            }
            Some(definition)
        } else {
            None
        };
        let rows = match &part {
            Some(_) => (0..qty)
                .map(|n| {
                    (
                        good.clone(),
                        1,
                        grade_value,
                        seed_lot_id(&id, n),
                        source.clone(),
                    )
                })
                .collect(),
            None => vec![(good.clone(), qty, grade_value, id.lot_id(), source)],
        };
        let receipt = StockReceipt {
            pack,
            entry: port,
            org,
            good,
            issue,
            qty,
            grade,
            vault: VaultId(vault),
            lot,
            clerk: actor,
        };
        receipt.check().map_err(|_| {
            port_error(
                ActionErrorCode::ProviderRejected,
                "the stock receipt is out of bounds",
            )
        })?;
        Ok(PlannedRow {
            id,
            receipt,
            rows,
            part,
            prior,
        })
    }
}

// ---- the stock arm -------------------------------------------------------------

/// What one ask's pool and listing read as (the drift check, the readiness report).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(crate) struct AskReading {
    /// The live listing on `(vault, good)` and its quantity.
    pub listing: Option<(ListingId, u64)>,
    /// Σ quantity over open Draw quotes on the pool not yet drawn.
    pub undrawn: u64,
    /// Whether any Draw quote on the pool is unsettled.
    pub in_flight: bool,
}

/// The listing and the open Draw quotes on one storefront pool.
pub(crate) fn ask_reading(store: &MarketStore, vault: u64, good: &CanonicalId) -> AskReading {
    let endpoint = EndpointRef(VaultId(vault));
    let listing = store
        .lot_listing_of(endpoint, good)
        .and_then(|id| store.listing(id).map(|l| (id, l.quantity)));
    // Doc 20 cut SM.12a (12a-M5): the undrawn rule has one copy, the market's.
    let (undrawn, in_flight) = store.draw_reading(endpoint, good);
    AskReading {
        listing,
        undrawn,
        in_flight,
    }
}

/// **Move the standing asks of the storefront `vault` by what a bay order moved in its pools**
/// (doc 49 unit CC.7 part 2): lowered by the rounds that a landed draw took (`took`), or raised by
/// those that a canceled order gave back. The bay's settle calls it once a landed act, in the
/// outbox that lets the act go, and it runs ahead of the stock arm, so the drift check never reads
/// the gap. An ask whose every unit was taken is withdrawn. With no ask standing there is nothing
/// to move: the list step lists the pool as it stands. A refusal is warned, and the drift check
/// pages what is left.
pub(crate) fn follow_bay(
    ctx: &mut Ctx<'_>,
    vault: u64,
    goods: &[crate::port::bay_work::act::GoodUnits],
    took: bool,
) {
    let clerk = crate::port::market::ports(ctx.w)
        .into_iter()
        .filter_map(|(_, _, map)| map)
        .find(|map| map.vendors.values().any(|row| row.vault == vault))
        .and_then(|map| map.clerk.as_ref())
        .map(|clerk| ObjId(clerk.thing));
    let Some(clerk) = clerk else {
        return;
    };
    let now = ctx.w.now();
    for row in goods.iter().filter(|row| row.units > 0) {
        let standing = ctx.w.module_state::<MarketStore>().and_then(|market| {
            let id = market.lot_listing_of(EndpointRef(VaultId(vault)), &row.good)?;
            let listing = market.listing(id)?;
            (!mush_market::listing_lapsed(listing, now)).then_some((id, listing.quantity))
        });
        let Some((listing, listed)) = standing else {
            continue;
        };
        let spec = mush_market::RestockSpec {
            listing,
            good: row.good.clone(),
            units: row.units,
        };
        let saved = std::mem::replace(&mut ctx.actor, clerk);
        let moved = if !took {
            mush_market::restock_ask(ctx, spec).map(|_| ())
        } else if row.units < listed {
            mush_market::shrink_ask(ctx, spec).map(|_| ())
        } else {
            mush_market::withdraw_listing(ctx, listing)
        };
        ctx.actor = saved;
        if let Err(error) = moved {
            tracing::warn!(
                vault, good = %row.good, listing = listing.0, units = row.units, took, ?error,
                "tacsim: an ask could not follow the rounds that a bay order moved"
            );
        }
    }
}

/// Whether a reading drifts (doc 18 §4.3; lead ruling L19): fewer in the pool than
/// listed (an oversell risk), or a live listing with more in the pool than it and the
/// undrawn Draws account for (un-listed stock while a listing stands).
pub(crate) fn drifts(pool: u64, reading: &AskReading) -> bool {
    match reading.listing {
        Some((_, listed)) => pool < listed || pool > listed.saturating_add(reading.undrawn),
        None => false,
    }
}

/// Whether `org`, a vendor of the port, is throttled (doc 48 cut EX.8, Q-48-39).
fn house_throttled(w: &World, map: &PortMap, org: &CanonicalId) -> bool {
    map.orgs
        .get(org)
        .is_some_and(|row| crate::port::price::throttled(w, mush_org::OrgId(row.org)))
}

/// `price_major` in the credit's minor units on this world (`None` when zero).
fn ask_price(w: &World, price_major: u64) -> Option<Amount> {
    if price_major == 0 {
        return None;
    }
    let scale = crate::port::apply::credit_scale(w);
    crate::port::apply::minor_of(price_major, scale).map(Amount::from_minor)
}

/// One swapped submission's step: `Submitted`, or why not. Doc 20 cut SM.12a: the
/// mill's batch maps its submission through it too (`crate::port::mill`).
pub(crate) fn swapped(result: Result<(), SwapRefused>) -> Step {
    match result {
        Ok(()) => Step::Submitted,
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => Step::Deferred,
        Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
    }
}

/// **Mint, then dissolve, row by row in authored order** (`stock_step`'s steps 1–3): the bulk
/// rows (`parts` false), or — doc 39 cut IN.6 — the part rows, which the clerk seeds last, after
/// every ask is listed and every bid stands, so the stores' scores of lots never hold up a port's
/// boot. `uncarried` counts the rows the clerk's offer does not carry.
#[allow(clippy::too_many_arguments, clippy::too_many_lines)]
fn seed_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
    map: &PortMap,
    def: &PortDef,
    action: &DefinitionRef,
    parts: bool,
    uncarried: &mut usize,
) -> Option<Step> {
    let handles = ctx.w.module_state::<PortHandles>().cloned()?;
    let Some(inventory) = handles.inventory.clone() else {
        return Some(Step::Refused);
    };
    let carried = clerk_rows(ctx.w, clerk);
    for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        for stock in row
            .stock
            .iter()
            .filter(|s| crate::port_tick::is_part(&s.good) == parts)
        {
            if !carried.contains_key(&stock.id) {
                *uncarried = uncarried.saturating_add(1);
                continue;
            }
            if state.stock_skipped.contains(&stock.id) {
                continue;
            }
            let Some(id) = StockIssueId::parse(&stock.id) else {
                tracing::error!(
                    entry = %map.entry, org = %vendor.org, good = %stock.good,
                    "tacsim: a recorded stock row names no issue id; repair the port map"
                );
                return Some(Step::Refused);
            };
            let Ok(receipt) = receipt_at(ctx, &handles.families.port_stock, &id) else {
                return Some(Step::Refused);
            };
            if receipt.is_some() {
                state.stock_attempts.remove(&stock.id);
            }
            match receipt {
                None => {
                    let attempts = state.stock_attempts.get(&stock.id).copied().unwrap_or(0);
                    if attempts >= MAX_STOCK_ATTEMPTS && !ctx.authoritative_pending(clerk) {
                        if state.stock_skipped.len() < MAX_CLERK_ROWS {
                            state.stock_skipped.insert(stock.id.clone());
                        }
                        state.stock_attempts.remove(&stock.id);
                        tracing::warn!(
                            entry = %map.entry, org = %vendor.org, good = %stock.good,
                            issue = %stock.id,
                            attempts,
                            "tacsim: a stock row's mint never lands; the clerk skips it this \
                             boot and stocks the rest (repair the port map row)"
                        );
                        continue;
                    }
                    let key = format!("{STOCK_KEY_PREFIX}{}", stock.id);
                    let Ok(key) = IdempotencyKeyText::parse_canonical(key) else {
                        return Some(Step::Refused);
                    };
                    let parameters = json!({ "issue": stock.id });
                    let step = swapped(fire.as_principal(ctx, clerk, clerk, |ctx| {
                        ctx.submit_authoritative(
                            action.clone(),
                            PerceivedRef::SelfActor,
                            Vec::new(),
                            parameters,
                            key,
                        );
                    }));
                    if step == Step::Submitted
                        && (state.stock_attempts.contains_key(&stock.id)
                            || state.stock_attempts.len() < MAX_CLERK_ROWS)
                    {
                        state
                            .stock_attempts
                            .insert(stock.id.clone(), attempts.saturating_add(1));
                    }
                    return Some(step);
                }
                // Doc 39 cut IN.2: a part's lots are never dissolved; they are listed one by
                // one ([`part_ask_step`]).
                Some(_) if crate::port_tick::is_part(&stock.good) => {}
                Some(receipt) => {
                    let standing = ctx
                        .action_state(&inventory.lots, &LotId(receipt.lot))
                        .map(|lot| lot.is_some());
                    match standing {
                        Err(_) => return Some(Step::Refused),
                        Ok(false) => {}
                        Ok(true) => {
                            let Some(dissolve) =
                                mush_inventory::action_ref(ctx.reg, InventoryVerb::Dissolve)
                            else {
                                return Some(Step::Refused);
                            };
                            let key = format!("{DISSOLVE_KEY_PREFIX}{}", stock.id);
                            let Ok(key) = IdempotencyKeyText::parse_canonical(key) else {
                                return Some(Step::Refused);
                            };
                            let parameters = json!({
                                "endpoint": receipt.vault.0.to_string(),
                                "lot": LotId(receipt.lot).to_string(),
                            });
                            return Some(swapped(fire.as_principal(ctx, clerk, clerk, |ctx| {
                                ctx.submit_authoritative(
                                    dissolve,
                                    PerceivedRef::SelfActor,
                                    Vec::new(),
                                    parameters,
                                    key,
                                );
                            })));
                        }
                    }
                }
            }
        }
    }
    None
}

/// **The stock arm** (doc 18 §4.3 "The driver"; D-18-26, D-18-32; lead ruling L5): one
/// step for the port's clerk this fire — the first that is due, in authored order: mint
/// a row with no receipt, dissolve a minted lot still standing at the storefront, then
/// (every row seeded) list an ask whose pool has stock, no live listing and no Draw in
/// flight, then (doc 20 cut SM.5) the intake drip for a refreshed bid, then (doc 20 cut
/// SM.12a) the mill: a restock, then a batch, then (doc 18 cut IC10, lead 2h-ii) re-post a
/// lapsed standing bid. Ahead of the drift check, an ask is squared with a haul's leg through
/// its storefront (`crate::port::carried`). The drift check takes no step; it and the list
/// step net out the units the mills made and the ask does not yet carry
/// (`crate::port::mill::unlisted`), and a mill fault skips only the asks of the good it is
/// about (D8: nothing the mill reads returns early). An ask whose listing the market refused is passed over for the rest of
/// that IC day (`PortTickState::list_refused`; doc 20 cut SM.12a, D8, lead ruling L24's
/// rule): a milled pool a suspended or retired house cannot list never spends the clerk's
/// every act. Nothing is notified: the clerk is a Thing.
#[allow(clippy::too_many_lines)]
pub(crate) fn stock_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
) -> Step {
    if gone(ctx.w, clerk) {
        return Step::Refused;
    }
    let Some((map, def)) = clerk_port(ctx.w, clerk) else {
        return Step::Idle;
    };
    // Doc 48 cut EX.8 (Q-48-18): once an IC week the port's house prices step with its stock.
    // Market documents only, written beside whatever this act does; it takes no act of its own.
    crate::port::price::weekly_step(ctx, &map, &def);
    // Doc 19 cut A.4b: the emergency bids come first — life support before stock.
    if let Some(step) = emergency_step(ctx, state, fire, clerk, &map, &def) {
        return step;
    }
    // Doc 39 cut IN.6: then a store lot a bay order has taken, its ask withdrawn for the order.
    if let Some(step) = claimed_step(ctx, fire, clerk, &map) {
        return step;
    }
    let Some(action) = state.stock_action.clone() else {
        return Step::Idle;
    };
    let Some(handles) = ctx.w.module_state::<PortHandles>().cloned() else {
        return Step::Refused;
    };
    if handles.inventory.is_none() {
        return Step::Refused;
    }
    // 1–3. Mint, then dissolve, row by row in authored order. Doc 18 cut IC14 row 29
    // (lead ruling L24): a row the clerk's offer does not carry, or whose mint was
    // refused `MAX_STOCK_ATTEMPTS` times, is skipped (warned once a boot) and the step
    // goes on to the next row — it never stalls the port's arm.
    let mut uncarried = 0_usize;
    if let Some(step) = seed_step(
        ctx,
        state,
        fire,
        clerk,
        &map,
        &def,
        &action,
        false,
        &mut uncarried,
    ) {
        return step;
    }
    if uncarried > 0 && state.stock_uncarried.insert(map.entry.clone()) {
        tracing::warn!(
            entry = %map.entry,
            uncarried,
            max = MAX_CLERK_ROWS,
            "tacsim: a port records more stock rows than its clerk carries; the rows past \
             the clerk's bound are never minted (re-author the port under the bound)"
        );
    }
    // Doc 39 cut IN.5: a works' house purchase, ahead of the list step that re-lists what it
    // moved out of the seller's pool.
    if let Some(step) = crate::port::supply::supply_step(ctx, state, fire, clerk, &map, &def) {
        return step;
    }
    // A haul's leg through a storefront (doc 50 cut OP.3's vault-to-vault hauls): its ask comes
    // down by a load and up by a delivery or a return, ahead of the drift check that reads it.
    if let Some(step) = crate::port::carried::carried_step(ctx, state, fire, clerk, &map, &def) {
        return step;
    }
    // 4–5. Every row is seeded: the drift check, then the list step.
    let mut due: Option<(mush_market::VendorId, u64, CanonicalId, u64, u64)> = None;
    // Doc 20 cut SM.12a (F1): the due ask's vendor org and its mills' target counters.
    let mut due_counters: Option<(CanonicalId, Vec<(CanonicalId, u64)>)> = None;
    let mills = handles.families.mills.clone();
    // Doc 20 cut SM.12a (D8; lead ruling L24's rule, as the drip applies it): an ask whose
    // listing the market refused today waits for the next IC day, so a house that cannot
    // list (suspended, retired) never spends the clerk's every act on it.
    let today = ctx.w.world_ic_now().at.div_euclid(IC_DAY);
    for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        // Doc 39 cut IN.2: a part's ask is a listing a lot ([`part_ask_step`]), never a pool.
        for ask in vendor
            .asks
            .iter()
            .filter(|ask| !crate::port_tick::is_part(&ask.good))
        {
            let Ok(pool) = read_pool(ctx, EndpointRef(VaultId(row.vault)), &ask.good) else {
                return Step::Refused;
            };
            // Doc 20 cut SM.12a (F3, D8, D21, D27): the units this vendor's mills made and
            // the ask does not yet carry are netted out of the pool; a mill fault skips this
            // ask alone (warned once a boot) and never returns from the arm.
            let net = match crate::port::mill::unlisted(ctx, &mills, &map, vendor, row, &ask.good) {
                Err(error) => {
                    crate::port::mill::mill_warn(state, row.vault, error.ore(), error.warn(), "");
                    continue;
                }
                Ok(unlisted) => match pool.checked_sub(unlisted) {
                    Some(net) => net,
                    None => {
                        crate::port::mill::mill_warn(
                            state,
                            row.vault,
                            &ask.good,
                            crate::port::mill::MillWarn::Underflow,
                            "",
                        );
                        continue;
                    }
                },
            };
            let reading = ctx
                .w
                .module_state::<MarketStore>()
                .map(|store| ask_reading(store, row.vault, &ask.good))
                .unwrap_or_default();
            // Doc 39 cut IN.5: a works' house purchase lowered the ask by the lot it is moving.
            let Ok(moving) = crate::port::supply::moving(ctx, row.vault, &ask.good) else {
                continue;
            };
            let net = net.saturating_sub(moving);
            // A haul's landed leg the clerk has not squared the ask with yet (it waits out a Draw
            // in flight): the pool reads as its ask knows it meanwhile.
            let (hauled_out, hauled_back) =
                crate::port::carried::pending(ctx, row.vault, &ask.good);
            let net = crate::port::carried::as_listed(net, hauled_out, hauled_back);
            // Doc 48 unit PL.1: and an own-stock mill by the batch it has drawn and not milled.
            let net = net.saturating_sub(crate::port::mill::drawn(
                vendor,
                &ask.good,
                net,
                reading.listing.map(|(_, listed)| listed),
                reading.undrawn,
            ));
            // Doc 48 unit EX.9: and a consumption by the day's units it has drawn and not used.
            let net = net.saturating_sub(crate::port::consume::drawn(
                vendor,
                &ask.good,
                net,
                reading.listing.map(|(_, listed)| listed),
                reading.undrawn,
            ));
            if drifts(net, &reading) && state.paged.insert((row.vault, ask.good.clone())) {
                tracing::error!(
                    vault = row.vault,
                    good = %ask.good,
                    listing = reading.listing.map(|(id, _)| id.0),
                    pool,
                    runbook = "@tacsim/port status; @inv/show <vault>",
                    "tacsim: a port storefront's stock and its listing disagree"
                );
            }
            if due.is_none()
                && reading.listing.is_none()
                && !reading.in_flight
                && pool > 0
                && !state
                    .list_refused
                    .get(&(row.vault, ask.good.clone()))
                    .is_some_and(|day| *day == today)
                && let Some(vendor_id) = row.vendor
            {
                due = Some((
                    mush_market::VendorId(vendor_id),
                    row.vault,
                    ask.good.clone(),
                    // Doc 48 cut EX.8: a re-listed ask starts from its carried factor.
                    crate::port::price::ask_price_major(ctx.w, &def, &ask.good, ask.price_major),
                    pool,
                ));
                due_counters = Some((
                    vendor.org.clone(),
                    mill_targets(ctx, &mills, &map, vendor, &ask.good),
                ));
            }
        }
    }
    let Some((vendor, vault, good, price_major, pool)) = due else {
        // Doc 20 cut SM.5 (lead ruling 4): the intake drip, before the lapsed-bid
        // re-post (which never touches a refresh row).
        if let Some(step) = drip_step(ctx, state, fire, clerk, &map, &def) {
            return step;
        }
        // Doc 20 cut SM.12a (D4): the mill — a restock, then a batch — before the
        // lapsed-bid re-post.
        if let Some(step) = crate::port::mill::mill_step(ctx, state, fire, clerk, &map, &def) {
            return step;
        }
        // Doc 48 unit EX.9: a house's day of consumption, after the mill.
        if let Some(step) = crate::port::consume::consume_step(ctx, state, fire, clerk, &map, &def)
        {
            return step;
        }
        // Doc 39 cut IN.2: a seeded part not yet listed is listed as its own lot ask. Doc 39
        // cut IN.6: the part rows are minted and listed last, so the stores' scores of lots
        // never hold up a pooled ask, a bid, the drip or the mill.
        return match bid_step(ctx, state, fire, clerk, &map, &def) {
            Step::Idle => seed_step(ctx, state, fire, clerk, &map, &def, &action, true, &mut 0)
                .or_else(|| part_ask_step(ctx, state, fire, clerk, &map, &def))
                // Doc 48 unit PL.8: the workshop's used parts, after the seeded ones.
                .or_else(|| used_part_step(ctx, state, fire, clerk, &map, &def))
                .unwrap_or(Step::Idle),
            step => step,
        };
    };
    let Some(price) = ask_price(ctx.w, price_major) else {
        return Step::Refused;
    };
    let spec = mush_market::ListingSpec {
        vendor,
        catalog: CatalogRef {
            ruleset: smol_str::SmolStr::new_static(crate::NS),
            code: smol_str::SmolStr::new(good.as_str()),
        },
        price,
        quantity: pool.min(mush_market::MAX_QUANTITY),
        source: Supply::Stock {
            vault: VaultId(vault),
        },
        object: None,
        visibility: MarketVisibility::Public,
        ttl_secs: mush_market::MAX_LISTING_TTL_SECS,
        private_to: None,
    };
    match fire.as_principal(ctx, clerk, clerk, |ctx| mush_market::list_goods(ctx, spec)) {
        Ok(Ok(_)) => {
            state.list_refused.remove(&(vault, good.clone()));
            // Doc 20 cut SM.12a (F1): a fresh listing of the whole pool carries every unit
            // the vendor's mills of this good made, so their counters are set to their
            // ledger totals — written only when one differs, in the same outbox.
            if let Some((org, targets)) = due_counters
                && let Some(next) = counters_set(&map, &org, &targets)
            {
                crate::store::put_port_map(ctx, &next);
            }
            Step::Worked
        }
        Ok(Err(error)) => {
            tracing::warn!(
                vault, good = %good, ?error,
                "tacsim: the stock clerk could not list an ask"
            );
            // Doc 20 cut SM.12a (D8): passed over for the rest of this IC day (stale days
            // pruned first, so the bound holds the live refusals).
            state.list_refused.retain(|_, day| *day == today);
            let key = (vault, good.clone());
            if state.list_refused.contains_key(&key) || state.list_refused.len() < MAX_CLERK_ROWS {
                state.list_refused.insert(key, today);
            }
            Step::Refused
        }
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => Step::Deferred,
        Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
    }
}

/// **A part lot in a vendor's stores** (doc 39 cut IN.6, Q-39-11): a seeded lot of one good
/// still at the storefront, free or standing in its own lot ask.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) struct StoreLot {
    /// The lot.
    pub lot: LotId,
    /// Its grade.
    pub grade: u8,
    /// The lot ask that holds it, when one does (withdrawn when a bay order takes the lot).
    pub listing: Option<ListingId>,
}

/// **The lots of `good` in `row`'s stores** (doc 39 cut IN.6; the index, IN.7): each part lot
/// of `good` at the storefront — seeded, made, scrapped or sold into it — traced, unfitted,
/// clean and intact (doc 48e, production G12), held by nothing but its own lot ask and claimed
/// by no open bay order (`claimed`), lowest grade first.
pub(crate) fn store_lots(
    ctx: &impl Reads,
    row: &crate::port::map::VendorRow,
    good: &CanonicalId,
    claimed: &std::collections::BTreeSet<LotId>,
) -> Vec<StoreLot> {
    let w = ctx.world();
    let Some(handles) = w.module_state::<PortHandles>().cloned() else {
        return Vec::new();
    };
    let Some(inventory) = handles.inventory.clone() else {
        return Vec::new();
    };
    let storefront = EndpointRef(VaultId(row.vault));
    let market = w.module_state::<MarketStore>();
    let mut found = Vec::new();
    for here in storefront_lots(ctx, &inventory, storefront, good) {
        let lot = here.id();
        if claimed.contains(&lot) {
            continue;
        }
        // Doc 48e, production G12: intact as well. A worn lot the scrap desk took in is scrap,
        // so no buyer is served it at the catalogue price, in a hull or by a replace.
        if !matches!(
            crate::port::bay_work::act::provenance(ctx, lot),
            Ok(Some(part)) if part.fitted_into.is_none()
                && !part.is_hot()
                && part.condition == mush_tactics::field_ops::ComponentCondition::Intact
        ) {
            continue;
        }
        let listing = market.and_then(|m| {
            m.lot_listings()
                .find(|l| l.source.exact_lot() == Some(lot))
                .map(|l| l.id)
        });
        let holder = ctx.record(&inventory.lot_holds, &lot).ok();
        let free = match (holder.flatten(), listing) {
            (None, _) => true,
            (Some(hold), Some(listing)) => {
                hold.holder() == mush_market::listing_holder_text(listing)
            }
            (Some(_), None) => false,
        };
        if free {
            found.push(StoreLot {
                lot,
                grade: here.grade().get(),
                listing,
            });
        }
    }
    found.sort_by_key(|s| (s.grade, s.lot));
    found
}

/// The lots of `good` at `storefront` (doc 39 cut IN.7).
fn storefront_lots<'a>(
    ctx: &'a impl Reads,
    inventory: &mush_inventory::InventoryFamilies,
    storefront: EndpointRef,
    good: &CanonicalId,
) -> Vec<&'a mush_inventory::Lot> {
    let mut lots = crate::port::works::lots_at(ctx, inventory, storefront).unwrap_or_default();
    lots.retain(|lot| lot.commodity() == good);
    lots
}

/// **The ask of a store lot a bay order has taken** (doc 39 cut IN.6): the clerk withdraws it,
/// as the one who listed it, so the listing's hold is given back and the order's can land
/// (`bay_work` waits for that without spending a try). One a fire, the first in listing order.
fn claimed_step(ctx: &mut Ctx<'_>, fire: &mut Fire, clerk: ObjId, map: &PortMap) -> Option<Step> {
    let claimed = crate::port::bay_work::claimed_store_lots(ctx.w);
    if claimed.is_empty() {
        return None;
    }
    let vaults: std::collections::BTreeSet<u64> = map.vendors.values().map(|r| r.vault).collect();
    let listing = ctx.w.module_state::<MarketStore>().and_then(|m| {
        m.lot_listings()
            .filter(|l| {
                l.source
                    .exact_lot()
                    .is_some_and(|lot| claimed.contains(&lot))
                    && l.source
                        .lot()
                        .is_some_and(|(endpoint, ..)| vaults.contains(&endpoint.vault().0))
            })
            .map(|l| l.id)
            .min()
    })?;
    Some(
        match fire.as_principal(ctx, clerk, clerk, |ctx| {
            mush_market::withdraw_listing(ctx, listing)
        }) {
            Ok(Ok(())) => Step::Worked,
            Ok(Err(error)) => {
                tracing::warn!(
                    listing = listing.0,
                    ?error,
                    "tacsim: the stock clerk could not withdraw a store lot's ask for a bay order"
                );
                Step::Refused
            }
            Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => {
                Step::Deferred
            }
            Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
        },
    )
}

/// **The part asks** (doc 39 cut IN.2, Q-39-27's "sold"): a seeded part is listed as **a lot
/// ask** — one hold-backed listing of that one lot (`Supply::Lot` naming it), so its sale hands
/// the lot itself, its id and its `Seeded` row, to the buyer. One listing a fire: the first
/// seeded lot of a part ask's good still at the storefront, unheld, unlisted and taken by no bay
/// order, for a good with no lot ask standing (doc 39 cut IN.6: one a good at a time). An ask the
/// market refused today waits for the next IC day, as the pooled asks do.
fn part_ask_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
    map: &PortMap,
    def: &PortDef,
) -> Option<Step> {
    let handles = ctx.w.module_state::<PortHandles>().cloned()?;
    let inventory = handles.inventory.clone()?;
    let today = ctx.w.world_ic_now().at.div_euclid(IC_DAY);
    // Doc 39 cut IN.6: a lot a bay order has taken from the stores is never listed again.
    let claimed = crate::port::bay_work::claimed_store_lots(ctx.w);
    let mut due = None;
    'vendors: for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        let Some(vendor_id) = row.vendor else {
            continue;
        };
        // Doc 39 cut IN.6: a vendor at the market's listing bound lists no more lots; the
        // unlisted ones stay in the stores, which the workshop draws from all the same.
        if ctx.w.module_state::<MarketStore>().is_some_and(|m| {
            m.listings_of_vendor(mush_market::VendorId(vendor_id))
                >= mush_market::MAX_LISTINGS_PER_VENDOR
        }) {
            continue;
        }
        let storefront = EndpointRef(VaultId(row.vault));
        for ask in vendor
            .asks
            .iter()
            .filter(|ask| crate::port_tick::is_part(&ask.good))
        {
            if state
                .list_refused
                .get(&(row.vault, ask.good.clone()))
                .is_some_and(|day| *day == today)
            {
                continue;
            }
            // Doc 39 cut IN.6: one lot ask a part good stands at a time; the next lot is listed
            // when it sells or a bay order takes it.
            let standing = ctx.w.module_state::<MarketStore>().is_some_and(|m| {
                m.lot_listings().any(|l| {
                    l.source.exact_lot().is_some()
                        && l.source.lot().is_some_and(|(endpoint, commodity, _)| {
                            endpoint == storefront && *commodity == ask.good
                        })
                })
            });
            if standing {
                continue;
            }
            for stock in row.stock.iter().filter(|s| s.good == ask.good) {
                let Some(id) = StockIssueId::parse(&stock.id) else {
                    continue;
                };
                if !matches!(
                    receipt_at(ctx, &handles.families.port_stock, &id),
                    Ok(Some(_))
                ) {
                    continue;
                }
                for n in 0..stock.qty {
                    let lot = seed_lot_id(&id, n);
                    let here = ctx
                        .action_state(&inventory.lots, &lot)
                        .ok()
                        .flatten()
                        .filter(|l| l.endpoint() == storefront)
                        .cloned();
                    let Some(here) = here else {
                        continue;
                    };
                    let held = !matches!(ctx.action_state(&inventory.lot_holds, &lot), Ok(None));
                    let listed = ctx.w.module_state::<MarketStore>().is_some_and(|m| {
                        m.lot_listings().any(|l| l.source.exact_lot() == Some(lot))
                    });
                    if held || listed || claimed.contains(&lot) {
                        continue;
                    }
                    due = Some((
                        mush_market::VendorId(vendor_id),
                        row.vault,
                        ask.good.clone(),
                        ask.price_major,
                        lot,
                        here.grade().get(),
                    ));
                    break 'vendors;
                }
            }
        }
    }
    let (vendor, vault, good, price_major, lot, grade) = due?;
    let Some(price) = ask_price(ctx.w, price_major) else {
        return Some(Step::Refused);
    };
    let spec = mush_market::ListingSpec {
        vendor,
        catalog: CatalogRef {
            ruleset: smol_str::SmolStr::new_static(crate::NS),
            code: smol_str::SmolStr::new(good.as_str()),
        },
        price,
        quantity: 1,
        source: Supply::Lot {
            endpoint: mush_market::LotEndpoint(EndpointRef(VaultId(vault))),
            commodity: mush_market::LotCommodity(good.clone()),
            grade,
            lot: Some(lot),
        },
        object: None,
        visibility: MarketVisibility::Public,
        ttl_secs: mush_market::MAX_LISTING_TTL_SECS,
        private_to: None,
    };
    Some(
        match fire.as_principal(ctx, clerk, clerk, |ctx| mush_market::list_goods(ctx, spec)) {
            Ok(Ok(_)) => Step::Worked,
            Ok(Err(error)) => {
                tracing::warn!(
                    vault, good = %good, ?error,
                    "tacsim: the stock clerk could not list a part"
                );
                state.list_refused.retain(|_, day| *day == today);
                let key = (vault, good);
                if state.list_refused.contains_key(&key)
                    || state.list_refused.len() < MAX_CLERK_ROWS
                {
                    state.list_refused.insert(key, today);
                }
                Step::Refused
            }
            Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => {
                Step::Deferred
            }
            Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
        },
    )
}

/// **A workshop's used parts** (doc 48 unit PL.8, Q-48-29): the port's workshop lists the parts
/// it took in, from a scrap's buy-back desk and from its own part bids, as **lot asks** at the
/// good's reference price, one public ask a good at a time, one listing a fire, after the seeded
/// parts.
///
/// A lot is listed when it is in the workshop operator's storefront, sound (not at
/// [`crate::hardware::bay::WORN_GRADE`], a strip's or a scrap's grade for a damaged part), cool,
/// unfitted, free (held by nothing, taken by no bay order: [`store_lots`]) and not one of the
/// operator's authored seed lots, which [`part_ask_step`] lists at their authored asks. A worn
/// part is not listed: a damaged part is scrap (doc 48b G-9). These asks are no authored ask rows, so the lane's rule that a vendor
/// never both asks and bids one good still governs every authored row, and EX.8's price step
/// leaves them at their reference, as it leaves every part ask.
fn used_part_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
    map: &PortMap,
    def: &PortDef,
) -> Option<Step> {
    let operator = &def.workshop.as_ref()?.operator;
    let row = map.vendors.get(operator)?;
    let vendor = mush_market::VendorId(row.vendor?);
    if ctx
        .w
        .module_state::<MarketStore>()
        .is_some_and(|m| m.listings_of_vendor(vendor) >= mush_market::MAX_LISTINGS_PER_VENDOR)
    {
        return None;
    }
    let today = ctx.w.world_ic_now().at.div_euclid(IC_DAY);
    let storefront = EndpointRef(VaultId(row.vault));
    let claimed = crate::port::bay_work::claimed_store_lots(ctx.w);
    let seeded: std::collections::BTreeSet<LotId> = row
        .stock
        .iter()
        .filter(|stock| crate::port_tick::is_part(&stock.good))
        .filter_map(|stock| StockIssueId::parse(&stock.id).map(|id| (id, stock.qty)))
        .flat_map(|(id, qty)| (0..qty).map(move |n| seed_lot_id(&id, n)))
        .collect();
    let store = ctx.w.module_state::<TacsimStore>()?;
    let goods: std::collections::BTreeSet<CanonicalId> = store
        .definitions()
        .parts
        .values()
        .map(|part| part.commodity.clone())
        .collect();
    let references = store.goods()?.clone();
    let mut due = None;
    for good in goods {
        if state
            .list_refused
            .get(&(row.vault, good.clone()))
            .is_some_and(|day| *day == today)
        {
            continue;
        }
        let standing = ctx.w.module_state::<MarketStore>().is_some_and(|m| {
            m.lot_listings().any(|l| {
                l.source.exact_lot().is_some()
                    && l.source.lot().is_some_and(|(endpoint, commodity, _)| {
                        endpoint == storefront && *commodity == good
                    })
            })
        });
        if standing {
            continue;
        }
        let Some(lot) = store_lots(ctx, row, &good, &claimed)
            .into_iter()
            .find(|lot| {
                lot.grade != crate::hardware::bay::WORN_GRADE
                    && lot.listing.is_none()
                    && !seeded.contains(&lot.lot)
            })
        else {
            continue;
        };
        let Some(reference) = references.good(&good).map(|g| g.reference_major) else {
            continue;
        };
        due = Some((good, lot, reference));
        break;
    }
    let (good, StoreLot { lot, grade, .. }, reference) = due?;
    let Some(price) = ask_price(ctx.w, reference) else {
        return Some(Step::Refused);
    };
    let spec = mush_market::ListingSpec {
        vendor,
        catalog: CatalogRef {
            ruleset: smol_str::SmolStr::new_static(crate::NS),
            code: smol_str::SmolStr::new(good.as_str()),
        },
        price,
        quantity: 1,
        source: Supply::Lot {
            endpoint: mush_market::LotEndpoint(storefront),
            commodity: mush_market::LotCommodity(good.clone()),
            grade,
            lot: Some(lot),
        },
        object: None,
        visibility: MarketVisibility::Public,
        ttl_secs: mush_market::MAX_LISTING_TTL_SECS,
        private_to: None,
    };
    let vault = row.vault;
    Some(
        match fire.as_principal(ctx, clerk, clerk, |ctx| mush_market::list_goods(ctx, spec)) {
            Ok(Ok(_)) => Step::Worked,
            Ok(Err(error)) => {
                tracing::warn!(
                    vault, good = %good, ?error,
                    "tacsim: the stock clerk could not list a used part"
                );
                state.list_refused.retain(|_, day| *day == today);
                let key = (vault, good);
                if state.list_refused.contains_key(&key)
                    || state.list_refused.len() < MAX_CLERK_ROWS
                {
                    state.list_refused.insert(key, today);
                }
                Step::Refused
            }
            Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => {
                Step::Deferred
            }
            Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
        },
    )
}

/// **A fresh listing's target counters** (doc 20 cut SM.12a, F1): for each of the vendor's
/// authored mill rows whose ledger exists and whose ledger `into` is `good`, `(the mill's
/// ore, the ledger's product total)`. A ledger that will not read is skipped (the ask of
/// its row's good was skipped before it could be due, `crate::port::mill::unlisted`).
fn mill_targets(
    ctx: &Ctx<'_>,
    mills: &StateFamilyHandle<crate::port::mill::MillId, crate::port::mill::MillLedger>,
    map: &PortMap,
    vendor: &crate::port::def::VendorDef,
    good: &CanonicalId,
) -> Vec<(CanonicalId, u64)> {
    vendor
        .mill
        .iter()
        .filter_map(|mill| {
            let id = crate::port::mill::MillId::derive(
                &map.pack,
                &map.entry,
                &vendor.org,
                mill.key_good(),
            )
            .ok()?;
            let ledger = crate::port::mill::ledger_at(ctx, mills, &id).ok()??;
            (&ledger.into == good).then(|| (mill.key_good().clone(), ledger.product_t))
        })
        .collect()
}

/// **The map with a vendor's mill counters set to `targets`** (doc 20 cut SM.12a, F1), or
/// `None` when every target already matches its stored counter (an absent counter reads
/// 0), so a fresh listing with no milled units — every seed listing — writes no counter
/// and no extra port-map document. Pure.
fn counters_set(
    map: &PortMap,
    org: &CanonicalId,
    targets: &[(CanonicalId, u64)],
) -> Option<PortMap> {
    let row = map.vendors.get(org)?;
    let differs = targets
        .iter()
        .any(|(ore, target)| row.mill_listed.get(ore).copied().unwrap_or(0) != *target);
    if !differs {
        return None;
    }
    let mut next = map.clone();
    let row = next.vendors.get_mut(org)?;
    for (ore, target) in targets {
        row.mill_listed.insert(ore.clone(), *target);
    }
    Some(next)
}

/// **The clerk's bid re-post** (doc 18 cut IC10, lead 2h-ii; decisions 7 and 23): the
/// stock arm's last step kind. The **first** bid in authored order whose `BidRow`
/// exists, whose listing is gone from the market, whose recorded deadline has passed
/// and which the applier itself would post afresh (`posts_afresh`: the authored intake
/// unchanged) is posted again as the clerk — at its **full authored intake** and price,
/// built by the applier's own `wanted_spec` — and only that `BidRow`'s `listing` and
/// `expires` are rewritten. It submits nothing; a duplicate is refused by
/// `post_wanted`. The actor swap's refusals map exactly as the ask list step's do.
fn bid_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
    map: &PortMap,
    def: &PortDef,
) -> Step {
    let now = ctx.w.now();
    let mut due: Option<(
        CanonicalId,
        crate::port::def::BidDef,
        VaultId,
        mush_market::VendorId,
    )> = None;
    'vendors: for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        let Some(vendor_id) = row.vendor else {
            continue;
        };
        // Doc 48 cut EX.8 (Q-48-39): a throttled house posts no new bids.
        if house_throttled(ctx.w, map, &vendor.org) {
            continue;
        }
        for bid in &vendor.bids {
            // Doc 20 cut SM.5 (lead ruling 4): a refreshed intake is the drip's, and
            // `posts_afresh` is never consulted for it.
            if bid.refresh.is_some() {
                continue;
            }
            let Some(recorded) = row.bids.get(&bid.good) else {
                continue;
            };
            let gone = ctx
                .w
                .module_state::<MarketStore>()
                .is_some_and(|s| s.listing(ListingId(recorded.listing)).is_none());
            if gone
                && now >= recorded.expires
                && crate::port::vendor::posts_afresh(ctx.w, Some(recorded), bid)
            {
                due = Some((
                    vendor.org.clone(),
                    bid.clone(),
                    VaultId(row.vault),
                    mush_market::VendorId(vendor_id),
                ));
                break 'vendors;
            }
        }
    }
    let Some((org, bid, vault, vendor)) = due else {
        return Step::Idle;
    };
    // Doc 19 cut A.4 (D-19-14): the re-post reads the port's reach premium.
    let Some(price) = ask_price(ctx.w, crate::port::price::bid_price_major(ctx.w, def, &bid))
    else {
        return Step::Refused;
    };
    let spec = crate::port::vendor::wanted_spec(vendor, vault, &bid, price);
    match fire.as_principal(ctx, clerk, clerk, |ctx| mush_market::post_wanted(ctx, spec)) {
        Ok(Ok(listing)) => {
            let expires = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.listing(listing).map(|l| l.expires.at));
            let mut map = map.clone();
            if let (Some(expires), Some(row)) = (expires, map.vendors.get_mut(&org))
                && let Some(recorded) = row.bids.get_mut(&bid.good)
            {
                recorded.listing = listing.0;
                recorded.expires = expires;
                // Doc 20 cut SM.5: every post records its IC instant.
                recorded.posted_ic = Some(ctx.w.world_ic_now().at);
                crate::store::put_port_map(ctx, &map);
            }
            Step::Worked
        }
        Ok(Err(error)) => {
            if state.bid_warned.insert((vault.0, bid.good.clone())) {
                tracing::warn!(
                    vault = vault.0, good = %bid.good, ?error,
                    "tacsim: the stock clerk could not post a lapsed bid again"
                );
            }
            Step::Refused
        }
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => Step::Deferred,
        Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
    }
}

// ---- doc 20 cut SM.5: the intake drip ----------------------------------------------

/// **How close to its recorded deadline a standing refresh bid is renewed**, real
/// seconds (doc 20 cut SM.5; reviewer F2): one real day. A standing intake whose
/// deadline is within it (or already past, unswept) is withdrawn and re-posted, so an
/// untouched intake never ages to the market's 90-day TTL.
pub(crate) const DRIP_RENEW_SECS: i64 = 86_400;

/// An IC day, seconds: the drip's boundary is a change of `instant.div_euclid(IC_DAY)`.
/// Doc 20 cut SM.12a: the mill's day tally reads it too (`crate::port::mill::ic_day`).
pub(crate) const IC_DAY: i64 = 86_400;

/// **Why the drip warned** (doc 20 cut SM.5; reviewer F10): two keys, so the first
/// warning of a `(vault, good)` never hides the second.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub(crate) enum DripWarn {
    /// The house cannot fund one unit of the intake: nothing is posted.
    Unfunded,
    /// The market refused the drip's withdraw or post.
    Refused,
}

/// **The drip's target** (doc 20 §7.3, Q-20-11; cut SM.5): `min(cap, unfilled +
/// per_ic_day, fundable, MAX_QUANTITY)` — never past the cap, never past what the house
/// can pay, never past the market's own bound. Pure.
#[must_use]
pub(crate) fn drip_target(cap: u64, per_ic_day: u64, unfilled: u64, fundable: u64) -> u64 {
    cap.min(unfilled.saturating_add(per_ic_day))
        .min(fundable)
        .min(mush_market::MAX_QUANTITY)
}

/// **Whether a refresh row has nothing to do this fire, read without its price** (the drip's
/// cost on a quiet fire). The same cases as [`drip_step`]'s, conservatively: `true` only where
/// the drip would pass the row over at whatever price it read.
/// - Standing, no renewal due, no IC-day boundary since its last post: case 3 does nothing.
/// - Standing, no renewal due, a boundary passed, and the drip would hold the unfilled intake
///   (`cap` and one day's drip reach no higher, and the house funds the unfilled intake at the
///   price's ceiling, [`crate::port::price::bid_price_ceiling_major`], so at the price too):
///   case 3's target equals the unfilled intake.
/// - Gone before its recorded deadline: case 5 waits.
///
/// Every other row (unrecorded, a renewal due, lapsed, or one a short purse would shrink) is
/// priced and read by the cases themselves.
#[allow(clippy::too_many_arguments)]
fn drip_quiet(
    w: &World,
    def: &PortDef,
    bid: &crate::port::def::BidDef,
    refresh: crate::port::def::RefreshDef,
    recorded: Option<&crate::port::map::BidRow>,
    standing: Option<(ListingId, u64)>,
    vendor: mush_market::VendorId,
    now: i64,
    now_ic: i64,
) -> bool {
    match (recorded, standing) {
        (None, _) => false,
        (Some(r), None) => now < r.expires,
        (Some(r), Some((_, unfilled))) => {
            if r.expires.saturating_sub(now) <= DRIP_RENEW_SECS {
                return false;
            }
            let boundary = r
                .posted_ic
                .is_none_or(|p| p.div_euclid(IC_DAY) < now_ic.div_euclid(IC_DAY));
            if !boundary {
                return true;
            }
            let reach = refresh
                .cap
                .min(unfilled.saturating_add(refresh.per_ic_day))
                .min(mush_market::MAX_QUANTITY);
            if reach != unfilled {
                return false;
            }
            let Some(ceiling) =
                ask_price(w, crate::port::price::bid_price_ceiling_major(w, def, bid))
            else {
                return false;
            };
            w.module_state::<MarketStore>().is_some_and(|market| {
                crate::port::board::vendor_fundable_units(w, market, vendor, ceiling) >= unfilled
            })
        }
    }
}

/// **What a lapsed refresh row comes back at** (doc 20 §7.3; owner-critical default,
/// decision 20): **one drip**, within the house's funds — `drip_target(cap, per_ic_day,
/// 0, fundable)`. The one rule the drip's case 4 and the port applier's part (e).8 (a
/// staff `@atlas/pack apply` of a later version while an intake is lapsed) both post
/// by, so the two cannot drift (the lead's pre-commit round, item 2). Pure.
#[must_use]
pub(crate) fn lapsed_drip(refresh: crate::port::def::RefreshDef, fundable: u64) -> u64 {
    drip_target(refresh.cap, refresh.per_ic_day, 0, fundable)
}

/// **Whether a drip target of 0 is the house's want of funds** (the lead's pre-commit
/// round, item 3(c)): only when it cannot fund one unit. A target of 0 also comes from a
/// renewal due with no IC-day boundary passed over an exhausted bid (`unfilled 0`, `per
/// 0`), which is no warning: warning it would spend the once-a-boot `Unfunded` key for
/// that `(vault, good)` and hide a later genuine one. `None` when no warning is owed.
/// Pure.
#[must_use]
pub(crate) fn drip_zero_warning(target: u64, fundable: u64) -> Option<DripWarn> {
    (target == 0 && fundable == 0).then_some(DripWarn::Unfunded)
}

/// How one drip act landed, for [`drip_row`].
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub(crate) enum DripLanded {
    /// The new listing stands, with its deadline.
    Posted {
        /// The new listing.
        listing: u64,
        /// Its real-time deadline.
        expires: i64,
    },
    /// The standing listing was withdrawn and the post then refused.
    RefusedAfterWithdraw,
    /// The withdraw (or a post with nothing to withdraw) was refused: nothing moved.
    Refused,
}

/// **The `BidRow` a drip act leaves** (doc 20 cut SM.5): pure, so case 5's bookkeeping
/// is tested without a world. A post rewrites only the row's `listing`, `expires` and
/// `posted_ic` (an unrecorded row is recorded whole, at the authored price and intake —
/// the drip never touches those, which the applier compares); a post refused after its
/// withdraw landed rewrites only `expires = now`, so the row reads lapsed and the next
/// fire posts one drip (case 4); a refusal that moved nothing writes nothing (`None`).
#[must_use]
pub(crate) fn drip_row(
    recorded: Option<&crate::port::BidRow>,
    bid: &crate::port::def::BidDef,
    landed: DripLanded,
    now: i64,
    now_ic: i64,
) -> Option<crate::port::BidRow> {
    match (landed, recorded) {
        (DripLanded::Posted { listing, expires }, Some(row)) => Some(crate::port::BidRow {
            listing,
            expires,
            posted_ic: Some(now_ic),
            ..row.clone()
        }),
        (DripLanded::Posted { listing, expires }, None) => Some(crate::port::BidRow {
            listing,
            price_major: bid.price_major,
            intake: bid.intake,
            expires,
            posted_ic: Some(now_ic),
        }),
        (DripLanded::RefusedAfterWithdraw, Some(row)) => Some(crate::port::BidRow {
            expires: now,
            ..row.clone()
        }),
        (DripLanded::RefusedAfterWithdraw | DripLanded::Refused, _) => None,
    }
}

/// One drip act chosen for this fire.
struct DripAct {
    org: CanonicalId,
    bid: crate::port::def::BidDef,
    vault: VaultId,
    vendor: mush_market::VendorId,
    price: Amount,
    /// The standing listing to withdraw first, if any.
    withdraw: Option<ListingId>,
    /// The quantity to post.
    target: u64,
}

/// Warn once a boot under `(vault, good, kind)`.
fn drip_warn(
    state: &mut PortTickState,
    vault: u64,
    good: &CanonicalId,
    kind: DripWarn,
    detail: &str,
) {
    if state.drip_warned.insert((vault, good.clone(), kind)) {
        match kind {
            DripWarn::Unfunded => tracing::warn!(
                vault, good = %good,
                "tacsim: a house cannot fund a unit of its ore intake; it posts nothing"
            ),
            DripWarn::Refused => tracing::warn!(
                vault, good = %good, error = detail,
                "tacsim: the clerk's intake drip was refused"
            ),
        }
    }
}

/// **The intake drip** (doc 20 §7.3, Q-20-11; cut SM.5, lead ruling 4): the stock arm's
/// step for the refreshed intakes (`BidDef.refresh`), after the ask list step and
/// before the lapsed-bid re-post, which never touches a refresh row. It walks the
/// refresh rows in authored order (vendors, then bids) whose vendor row names a market
/// vendor, and **the first row with something to do acts — one act a fire**:
///
/// 1. **Unrecorded** (the apply never posted it): post the opening intake (within the
///    house's funds) and record the row — a world whose apply never posted it heals.
/// 2. **Standing, renewal due** (its recorded deadline within [`DRIP_RENEW_SECS`], or
///    past and unswept): re-post at `drip_target(cap, boundary ? per_ic_day : 0,
///    unfilled, fundable)`, **even at the standing quantity** (reviewer F2: a bid at its
///    cap is never sold into and would otherwise age to the market's TTL); a target of
///    0 is left to lapse.
/// 3. **Standing, an IC-day boundary passed since the row's last post** (`posted_ic`),
///    and the target differs from the unfilled intake: re-post at the target — **smaller
///    too**, when the house's funds bound it (reviewer F10: a standing bid never promises
///    more than the house can pay). A target of 0 leaves the standing listing as it is
///    (the sale's own funds check refuses an unfunded sale) and warns once a boot. A
///    target equal to the unfilled intake does nothing and **does not advance
///    `posted_ic`**, so a row that waited at its cap through a quiet IC day keeps **one
///    banked drip**, which the first fire after a sale into it spends at once — at most
///    one drip, never more (decision 4b).
/// 4. **Gone past its recorded deadline** (it lapsed: the server was down across the
///    renewal window, or an unfunded house let it lapse): post **one drip** at once
///    (owner-critical default, decision 20).
/// 5. **Gone before its recorded deadline**: withdrawn by hand, and — `posts_afresh`'s
///    rule — not re-posted until that deadline, after which case 4 holds. The drip's own
///    withdraw-then-refused-post marks the row lapsed (`expires = now`, [`drip_row`]) so
///    case 4 re-posts it on the next fire.
///
/// The act is ONE actor swap as the clerk: withdraw the standing listing, then
/// `post_wanted` at the target through the applier's own `wanted_spec`; only that
/// `BidRow`'s `listing`, `expires` and `posted_ic` are rewritten. The authored price
/// is posted (`bid_price_major`: ore has no reach premium). Every refresh act churns
/// the bid's listing id (decision 19). A refused act that moved nothing (the withdraw
/// refused, or a post with nothing to withdraw) is `Step::Refused` this fire and the
/// row is passed over for the rest of that IC day (`PortTickState::drip_refused`,
/// lead ruling L24's rule), so one row's standing refusal never stalls the other
/// intakes or the lapsed-bid re-post. `None` when no refresh row has anything to do —
/// the stock arm goes on.
fn drip_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
    map: &PortMap,
    def: &PortDef,
) -> Option<Step> {
    let now = ctx.w.now();
    let now_ic = ctx.w.world_ic_now().at;
    let mut act: Option<DripAct> = None;
    'vendors: for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        let Some(vendor_id) = row.vendor.map(mush_market::VendorId) else {
            continue;
        };
        // Doc 48 cut EX.8 (Q-48-39): a throttled house posts no new bids.
        if house_throttled(ctx.w, map, &vendor.org) {
            continue;
        }
        for bid in &vendor.bids {
            let Some(refresh) = bid.refresh else {
                continue;
            };
            // A row the market refused today, having moved nothing, waits for the next
            // IC day: it never stalls the rows after it (lead ruling L24's rule).
            if state
                .drip_refused
                .get(&(row.vault, bid.good.clone()))
                .is_some_and(|day| *day == now_ic.div_euclid(IC_DAY))
            {
                continue;
            }
            let recorded = row.bids.get(&bid.good);
            let standing = {
                let market = ctx.w.module_state::<MarketStore>()?;
                recorded.and_then(|r| {
                    market
                        .listing(ListingId(r.listing))
                        .map(|listing| (listing.id, listing.quantity))
                })
            };
            // A row with nothing to do is passed over before it is priced: a port's premium
            // reads the reach (`price::reach_for`, a route plot per supplier), and a fire's
            // drip walks every refresh row of every port. The cases below act on the same rows.
            if drip_quiet(
                ctx.w, def, bid, refresh, recorded, standing, vendor_id, now, now_ic,
            ) {
                continue;
            }
            fire.drip_priced();
            let Some(price) =
                ask_price(ctx.w, crate::port::price::bid_price_major(ctx.w, def, bid))
            else {
                continue;
            };
            let fundable = {
                let market = ctx.w.module_state::<MarketStore>()?;
                crate::port::board::vendor_fundable_units(ctx.w, market, vendor_id, price)
            };
            // (target, withdraw), or the next row.
            let chosen: Option<(u64, Option<ListingId>)> = match (recorded, standing) {
                // 1. Unrecorded.
                (None, _) => Some((
                    bid.intake.min(fundable).min(mush_market::MAX_QUANTITY),
                    None,
                )),
                (Some(r), Some((listing, unfilled))) => {
                    let boundary = r
                        .posted_ic
                        .is_none_or(|p| p.div_euclid(IC_DAY) < now_ic.div_euclid(IC_DAY));
                    if r.expires.saturating_sub(now) <= DRIP_RENEW_SECS {
                        // 2. Renewal due.
                        let per = if boundary { refresh.per_ic_day } else { 0 };
                        Some((
                            drip_target(refresh.cap, per, unfilled, fundable),
                            Some(listing),
                        ))
                    } else if boundary {
                        // 3. A boundary passed.
                        let target =
                            drip_target(refresh.cap, refresh.per_ic_day, unfilled, fundable);
                        if target == unfilled {
                            None
                        } else {
                            Some((target, Some(listing)))
                        }
                    } else {
                        None
                    }
                }
                // 4. Lapsed: one drip, at once (the applier's re-post reads the same rule).
                (Some(r), None) if now >= r.expires => Some((lapsed_drip(refresh, fundable), None)),
                // 5. Withdrawn by hand before its deadline: wait for it.
                (Some(_), None) => None,
            };
            let Some((target, withdraw)) = chosen else {
                continue;
            };
            if target == 0 {
                // Nothing to post: the standing listing (if any) is left as it is, and
                // the next row is read. Warned only when the house cannot fund a unit
                // (a renewal with no boundary over an exhausted bid is no warning).
                if let Some(kind) = drip_zero_warning(target, fundable) {
                    drip_warn(state, row.vault, &bid.good, kind, "");
                }
                continue;
            }
            act = Some(DripAct {
                org: vendor.org.clone(),
                bid: bid.clone(),
                vault: VaultId(row.vault),
                vendor: vendor_id,
                price,
                withdraw,
                target,
            });
            break 'vendors;
        }
    }
    let act = act?;
    let posted = crate::port::def::BidDef {
        intake: act.target,
        ..act.bid.clone()
    };
    let spec = crate::port::vendor::wanted_spec(act.vendor, act.vault, &posted, act.price);
    let withdraw = act.withdraw;
    let outcome = fire.as_principal(ctx, clerk, clerk, |ctx| {
        if let Some(listing) = withdraw {
            mush_market::withdraw_listing(ctx, listing)
                .map_err(|error| (false, format!("{error:?}")))?;
        }
        mush_market::post_wanted(ctx, spec)
            .map_err(|error| (withdraw.is_some(), format!("{error:?}")))
    });
    let recorded = map
        .vendors
        .get(&act.org)
        .and_then(|row| row.bids.get(&act.bid.good))
        .cloned();
    let refused_key = (act.vault.0, act.bid.good.clone());
    let (landed, step) = match outcome {
        Ok(Ok(listing)) => {
            state.drip_refused.remove(&refused_key);
            let expires = ctx
                .w
                .module_state::<MarketStore>()
                .and_then(|s| s.listing(listing).map(|l| l.expires.at))
                .unwrap_or_else(|| now.saturating_add(mush_market::MAX_LISTING_TTL_SECS));
            (
                DripLanded::Posted {
                    listing: listing.0,
                    expires,
                },
                Step::Worked,
            )
        }
        Ok(Err((withdrew, error))) => {
            drip_warn(state, act.vault.0, &act.bid.good, DripWarn::Refused, &error);
            let landed = if withdrew {
                // The withdraw landed: the row is marked lapsed (case 5) and the next
                // fire posts it again.
                DripLanded::RefusedAfterWithdraw
            } else {
                // Nothing moved: the row waits for the next IC day, and the next fire
                // reads the rows after it.
                if state.drip_refused.contains_key(&refused_key)
                    || state.drip_refused.len() < MAX_CLERK_ROWS
                {
                    state
                        .drip_refused
                        .insert(refused_key, now_ic.div_euclid(IC_DAY));
                }
                DripLanded::Refused
            };
            (landed, Step::Refused)
        }
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => {
            return Some(Step::Deferred);
        }
        Err(SwapRefused::God | SwapRefused::Gone) => return Some(Step::Refused),
    };
    if let Some(row) = drip_row(recorded.as_ref(), &act.bid, landed, now, now_ic) {
        let mut map = map.clone();
        if let Some(vendor) = map.vendors.get_mut(&act.org) {
            vendor.bids.insert(act.bid.good.clone(), row);
            crate::store::put_port_map(ctx, &map);
        }
    }
    Some(step)
}

// ---- doc 19 cut A.4b: the emergency bids -----------------------------------------

/// What the emergency reading calls for this fire.
enum EmergencyAct {
    /// Post the bid for `good`: `reference` under the premium's cap is `price`.
    Post {
        good: CanonicalId,
        reference: u64,
        price: Amount,
    },
    /// Withdraw the standing bid for `good`: the reach fell back.
    Withdraw {
        good: CanonicalId,
        listing: ListingId,
    },
}

/// **The clerk's emergency bids** (doc 19 §6, cut A.4b; D-19-14): once an hour
/// ([`crate::port::price::EMERGENCY_CHECK_SECS`]; one IC day at rate 24) the clerk
/// reads the port's reach for each emergency good against its synodic median. A
/// good whose reach is at or past the port's ratio and has no standing emergency
/// bid gets one — `emergency.org`'s vendor posts a Wanted for the authored intake
/// at the premium's cap over the good's reference, as the clerk, signed as every
/// bid is; a house that cannot fund one unit posts nothing and is warned once a
/// boot; a bid gone before its recorded deadline (its intake taken) is not posted
/// again until the deadline passes. A good whose reach fell back under the ratio
/// while its bid stands has the bid withdrawn. One act a fire, authored order; the
/// reading's hour is spent only when nothing was due. `None` when the port has no
/// emergency block, no premium, no vendor row for the org, or the hour has not
/// passed — the stock arm goes on.
/// Whether a port vendor at `def.venue` currently has a live public ask listing with positive
/// quantity for `good` (`P2-TSW-33`).
fn has_live_local_public_ask(
    w: &World,
    market: &MarketStore,
    def: &PortDef,
    good: &CanonicalId,
) -> bool {
    market.live_listings().any(|listing| {
        listing.market.as_str() == def.venue.as_str()
            && listing.private_to.is_none()
            && listing.quantity > 0
            && !listing.source.is_wanted()
            && listing.catalog.ruleset.as_str() == crate::NS
            && listing.catalog.code.as_str() == good.as_str()
            && mush_market::VenueGate::port_seller(
                &crate::port::market::PortVenueGate,
                w,
                &listing.market,
                &listing.seller,
            )
    })
}

fn emergency_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    clerk: ObjId,
    map: &PortMap,
    def: &PortDef,
) -> Option<Step> {
    let emergency = def.emergency.as_ref()?;
    let premium = def.premium.as_ref()?;
    let now = ctx.w.now();
    // P2-TSW-33: if a standing emergency bid now coexists with a live local public port-vendor
    // ask, bypass the hourly check interval so it is withdrawn immediately.
    let must_withdraw_for_local_ask = !map.emergencies.is_empty()
        && ctx.w.module_state::<MarketStore>().is_some_and(|market| {
            emergency.goods.iter().any(|good| {
                map.emergencies
                    .get(good)
                    .is_some_and(|r| market.listing(ListingId(r.listing)).is_some())
                    && has_live_local_public_ask(ctx.w, market, def, good)
            })
        });
    if !must_withdraw_for_local_ask
        && state
            .emergency_checked
            .get(&map.entry)
            .is_some_and(|&at| now < at.saturating_add(crate::port::price::EMERGENCY_CHECK_SECS))
    {
        return None;
    }
    let row = map.vendors.get(&emergency.org)?;
    let vendor = mush_market::VendorId(row.vendor?);
    let vault = VaultId(row.vault);
    // The readings, then the first act they call for.
    let mut act: Option<EmergencyAct> = None;
    {
        let market = ctx.w.module_state::<MarketStore>()?;
        let goods = ctx
            .w
            .module_state::<crate::store::TacsimStore>()
            .and_then(crate::store::TacsimStore::goods);
        for good in &emergency.goods {
            let recorded = map.emergencies.get(good);
            let standing = recorded.is_some_and(|r| market.listing(ListingId(r.listing)).is_some());
            let local_ask = has_live_local_public_ask(ctx.w, market, def, good);
            if local_ask
                && standing
                && let Some(recorded) = recorded
            {
                act = Some(EmergencyAct::Withdraw {
                    good: good.clone(),
                    listing: ListingId(recorded.listing),
                });
                break;
            }
            if must_withdraw_for_local_ask {
                continue;
            }
            let crossed = crate::port::price::reach_for(ctx.w, def, good).is_some_and(|reach| {
                crate::port::price::emergency_crossed(reach, emergency.ratio_permille)
            });
            // P2-TSW-33: only post an emergency bid when live local public ask stock is depleted,
            // preventing riskless same-port arbitrage against local 1.0x asks.
            if crossed && !standing && !local_ask {
                if recorded.is_some_and(|r| now < r.expires) {
                    continue;
                }
                let Some(reference) = goods.and_then(|goods| {
                    crate::port::price::emergency_reference_major(def, goods, good)
                }) else {
                    continue;
                };
                let price_major = crate::port::price::priced(reference, premium.cap_permille);
                let Some(price) = ask_price(ctx.w, price_major) else {
                    continue;
                };
                if !crate::port::board::vendor_funds(ctx.w, market, vendor, price) {
                    if state.bid_warned.insert((row.vault, good.clone())) {
                        tracing::warn!(
                            vault = row.vault, good = %good, price_major,
                            "tacsim: a house cannot fund a unit of its emergency bid; it posts nothing"
                        );
                    }
                    continue;
                }
                act = Some(EmergencyAct::Post {
                    good: good.clone(),
                    reference,
                    price,
                });
                break;
            }
            if !crossed
                && standing
                && let Some(recorded) = recorded
            {
                act = Some(EmergencyAct::Withdraw {
                    good: good.clone(),
                    listing: ListingId(recorded.listing),
                });
                break;
            }
        }
    }
    let Some(act) = act else {
        state.emergency_checked.insert(map.entry.clone(), now);
        return None;
    };
    let step = match act {
        EmergencyAct::Post {
            good,
            reference,
            price,
        } => {
            let bid = crate::port::def::BidDef {
                good: good.clone(),
                price_major: reference,
                intake: emergency.intake,
                as_name: None,
                boards: Vec::new(),
                refresh: None,
            };
            let spec = crate::port::vendor::wanted_spec(vendor, vault, &bid, price);
            match fire.as_principal(ctx, clerk, clerk, |ctx| mush_market::post_wanted(ctx, spec)) {
                Ok(Ok(listing)) => {
                    let expires = ctx
                        .w
                        .module_state::<MarketStore>()
                        .and_then(|s| s.listing(listing).map(|l| l.expires.at))
                        .unwrap_or_else(|| now.saturating_add(mush_market::MAX_LISTING_TTL_SECS));
                    let mut map = map.clone();
                    map.emergencies.insert(
                        good,
                        crate::port::BidRow {
                            listing: listing.0,
                            price_major: reference,
                            intake: emergency.intake,
                            expires,
                            // Doc 20 cut SM.5: every post records its IC instant
                            // (read only by the intake drip, never for this row).
                            posted_ic: Some(ctx.w.world_ic_now().at),
                        },
                    );
                    crate::store::put_port_map(ctx, &map);
                    Step::Worked
                }
                Ok(Err(error)) => {
                    if state.bid_warned.insert((row.vault, good.clone())) {
                        tracing::warn!(
                            vault = row.vault, good = %good, ?error,
                            "tacsim: the stock clerk could not post an emergency bid"
                        );
                    }
                    Step::Refused
                }
                Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => {
                    Step::Deferred
                }
                Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
            }
        }
        EmergencyAct::Withdraw { good, listing } => {
            match fire.as_principal(ctx, clerk, clerk, |ctx| {
                mush_market::withdraw_listing(ctx, listing)
            }) {
                Ok(Ok(())) => {
                    let mut map = map.clone();
                    map.emergencies.remove(&good);
                    crate::store::put_port_map(ctx, &map);
                    Step::Worked
                }
                Ok(Err(error)) => {
                    tracing::warn!(
                        listing = listing.0, good = %good, ?error,
                        "tacsim: the stock clerk could not withdraw an emergency bid"
                    );
                    Step::Refused
                }
                Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => {
                    Step::Deferred
                }
                Err(SwapRefused::God | SwapRefused::Gone) => Step::Refused,
            }
        }
    };
    Some(step)
}

// ---- the release arm ------------------------------------------------------------

/// The notice a released holder reads (live, or queued for their next login).
#[must_use]
pub fn release_notice(listing: u64, quantity: u64, name: &str) -> String {
    format!(
        "Your market listing #{listing} lapsed; the {quantity} of {name} it held are free again."
    )
}

/// Hard cap on `PortTickState::release_warned` (`P2-TSW-49`).
const MAX_RELEASE_WARNED: usize = 4_096;

/// Record `listing` as warned once, enforcing [`MAX_RELEASE_WARNED`] (`P2-TSW-49`).
fn note_release_warned(warned: &mut std::collections::BTreeSet<u64>, listing: u64) -> bool {
    if !warned.insert(listing) {
        return false;
    }
    while warned.len() > MAX_RELEASE_WARNED {
        if warned.pop_first().is_none() {
            break;
        }
    }
    true
}

/// Prune `release_warned` to listings still present in `MarketStore` (`P2-TSW-49`).
fn prune_release_warned(w: &World, state: &mut PortTickState) {
    if state.release_warned.is_empty() {
        return;
    }
    if let Some(market) = w.module_state::<MarketStore>() {
        state
            .release_warned
            .retain(|&id| market.listing(ListingId(id)).is_some());
    }
}

/// **The release arm's pull verification** (D-18-32 step 5), run at the top of every
/// fire that finds the layer on, whether or not any agent is offered: a staged release
/// whose listing is gone from the market — which the sweep does only once the hold
/// reads `Gone` — tells its holder and is forgotten; one watched past
/// [`RELEASE_WATCH_FIRES`] with its listing still standing is dropped and logged. It
/// submits nothing and needs no swap.
pub(crate) fn release_verify(ctx: &mut Ctx<'_>, state: &mut PortTickState) {
    prune_release_warned(ctx.w, state);
    let entries: Vec<(u64, Releasing)> = state
        .releasing
        .iter()
        .map(|(id, entry)| (*id, entry.clone()))
        .collect();
    for (listing, entry) in entries {
        let standing = ctx
            .w
            .module_state::<MarketStore>()
            .is_some_and(|store| store.listing(ListingId(listing)).is_some());
        if !standing {
            notify(
                ctx,
                entry.holder,
                &release_notice(listing, entry.quantity, &entry.name),
            );
            state.releasing.remove(&listing);
        } else if entry.staged_fire.saturating_add(RELEASE_WATCH_FIRES) < state.fires {
            tracing::warn!(
                listing,
                holder = entry.holder.0,
                "tacsim: a lapsed listing's release was not seen to land; it will be staged again"
            );
            state.releasing.remove(&listing);
        }
    }
}

/// **The storefront and clerk for the vendor whose storefront vault is `vault`** (doc 48e,
/// exchange G14): the vendor's storefront Thing, and the clerk Thing of the lane port that lists
/// it. The storefront is the release's agent and the clerk its principal: the clerk is already
/// the stock arm's agent, and one object is one arm's agent a fire.
fn clerk_of_storefront(w: &World, vault: u64) -> Option<(ObjId, ObjId)> {
    crate::port::market::ports(w)
        .into_iter()
        .filter_map(|(_, _, map)| map)
        .find_map(|map| {
            let row = map.vendors.values().find(|row| row.vault == vault)?;
            let clerk = map.clerk.as_ref()?;
            Some((ObjId(row.storefront), ObjId(clerk.thing)))
        })
}

/// **The fire's one release agent** (doc 18 §5's IC8 row; D-18-26): the lowest-id
/// lapsed hold-backed listing whose endpoint vault a live player object owns, or (doc 48e,
/// exchange G14) a port vendor's storefront, for which the port's clerk is the holder; that is
/// not inside its re-stage grace and that was not refused within the last
/// [`RELEASE_GRACE_FIRES`]. Another org's vault, and a vault whose owner is GOD or gone, has no
/// holder the tick may act as (`Fire::turn` refuses both): each is skipped and logged once. **Skipped listings are filtered before the
/// window is taken** (`mush_market::lapsed_holds_where`), so no number of them — the
/// sweep keeps every lapsed hold-backed listing until its hold is gone (lead ruling
/// L7) — and no listing that is always refused can starve a later player's release.
pub(crate) fn release_agent(w: &World, state: &mut PortTickState) -> Option<(ObjId, ObjId, u64)> {
    prune_release_warned(w, state);
    let economy = w.module_state::<mush_economy::EconomyStore>()?;
    let fires = state.fires;
    state
        .release_backoff
        .retain(|_, refused| refused.saturating_add(RELEASE_GRACE_FIRES) > fires);
    let PortTickState {
        releasing,
        release_warned,
        release_backoff,
        ..
    } = state;
    let mut holder: Option<(ObjId, ObjId)> = None;
    let first = mush_market::lapsed_holds_where(w, 1, |hold| {
        let listing = hold.listing.0;
        if release_backoff.contains_key(&listing)
            || releasing
                .get(&listing)
                .is_some_and(|r| r.staged_fire.saturating_add(RELEASE_GRACE_FIRES) > fires)
        {
            return false;
        }
        let owner = economy
            .snapshot()
            .vault(hold.endpoint.vault())
            .map(|vault| vault.owner.clone());
        match owner {
            Some(PrincipalId::Object(owner)) if owner != GOD && !gone(w, owner) => {
                holder = Some((owner, owner));
                true
            }
            // Doc 48e (exchange G14; 48d H-03): a vendor's storefront is its org's, and the port
            // clerk acts for the port's vendors, so it releases their lapsed holds (an abandoned
            // `+yard/buy` part ask, a refunded sale's lot) rather than leave the lot off the board.
            Some(PrincipalId::Organization(_)) => {
                match clerk_of_storefront(w, hold.endpoint.vault().0) {
                    Some((storefront, clerk)) if !gone(w, clerk) => {
                        holder = Some((storefront, clerk));
                        true
                    }
                    _ => {
                        if note_release_warned(release_warned, listing) {
                            tracing::info!(
                                listing,
                                "tacsim: a lapsed hold-backed listing's org vault is no port vendor's;                                  it is left for its owner or staff to withdraw"
                            );
                        }
                        false
                    }
                }
            }
            _ => {
                if note_release_warned(release_warned, listing) {
                    tracing::info!(
                        listing,
                        "tacsim: a lapsed hold-backed listing's vault has no live player \
                         owner; it is left for its owner or staff to withdraw"
                    );
                }
                false
            }
        }
    });
    let listing = first.first()?.listing.0;
    holder.map(|(agent, holder)| (agent, holder, listing))
}

/// **The release step** (lead rulings L7, L20): as the holder, stage the release of
/// the lapsed listing's hold through `mush_market::release_lapsed_hold`. `Submitted`
/// records it for [`release_verify`]; it never deletes a market document. Every
/// refusal puts the listing in `PortTickState.release_backoff`, so the next fire's
/// agent is the next listing in line; a deferral (the holder has already acted, or
/// has a submission queued) does not.
pub(crate) fn release_step(
    ctx: &mut Ctx<'_>,
    state: &mut PortTickState,
    fire: &mut Fire,
    agent: ObjId,
    holder: ObjId,
    listing: u64,
) -> Step {
    let Some(hold) = mush_market::lapsed_holds_where(ctx.w, 1, |hold| hold.listing.0 == listing)
        .into_iter()
        .next()
    else {
        return Step::Idle;
    };
    if state.releasing.len() >= MAX_RELEASING && !state.releasing.contains_key(&listing) {
        if note_release_warned(&mut state.release_warned, listing) {
            tracing::warn!(
                listing,
                "tacsim: the release arm is watching as many releases as it holds; this one waits"
            );
        }
        state.release_backoff.insert(listing, state.fires);
        return Step::Refused;
    }
    match fire.as_principal(ctx, agent, holder, |ctx| {
        mush_market::release_lapsed_hold(ctx, ListingId(listing))
    }) {
        Ok(Ok(())) => {
            state.releasing.insert(
                listing,
                Releasing {
                    holder,
                    staged_fire: state.fires,
                    quantity: hold.quantity,
                    name: hold.name,
                },
            );
            Step::Submitted
        }
        Ok(Err(error)) => {
            if note_release_warned(&mut state.release_warned, listing) {
                tracing::warn!(
                    listing,
                    holder = holder.0,
                    ?error,
                    "tacsim: a lapsed listing's release could not be staged"
                );
            }
            state.release_backoff.insert(listing, state.fires);
            Step::Refused
        }
        Err(SwapRefused::AlreadyActed | SwapRefused::Owed | SwapRefused::Pending) => Step::Deferred,
        Err(SwapRefused::God | SwapRefused::Gone) => {
            state.release_backoff.insert(listing, state.fires);
            Step::Refused
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::map::{ClerkRow, StockRow, VendorRow};

    fn cid(text: &str) -> CanonicalId {
        CanonicalId::new(text).expect("id")
    }

    /// **The offer rows are derived from the map** (lead ruling L4): every stock row of
    /// every recorded vendor of the clerk's lane map, keyed by its issue id, carrying
    /// the storefront vault and the clerk — and nothing for another object.
    /// **A part seed's lots** (doc 39 cut IN.2): the first is the issue's own lot (the
    /// receipt's), every unit's id is distinct and derived, so a replay names the same lots.
    #[test]
    fn in2_a_part_seed_mints_a_distinct_derived_lot_a_unit() {
        let id = StockIssueId::derive(
            &cid("tacsim.pack.lane"),
            &cid("stickney_port"),
            &cid("stickney_yards"),
            &cid("tacsim.part.sensor.visual_mk1"),
            1,
        )
        .expect("an issue");
        assert_eq!(seed_lot_id(&id, 0), id.lot_id());
        let lots: std::collections::BTreeSet<_> = (0..6).map(|n| seed_lot_id(&id, n)).collect();
        assert_eq!(lots.len(), 6);
        assert_eq!(seed_lot_id(&id, 4), seed_lot_id(&id, 4));
    }

    #[test]
    fn ic8_the_offer_rows_are_derived_from_the_map() {
        let pack = cid(LANE_PACK);
        let entry = cid("ceres_port");
        let org = cid("freeport_exchange");
        let good = cid("metals");
        let id = StockIssueId::derive(&pack, &entry, &org, &good, 1).expect("derives");
        let mut map = PortMap::new(pack, entry);
        map.clerk = Some(ClerkRow {
            agent: cid("ceres_port.clerk"),
            thing: 40,
        });
        map.vendors.insert(
            org.clone(),
            VendorRow {
                storefront: 41,
                vault: 7,
                vendor: Some(2),
                signatory: 42,
                grant: Some(3),
                stock: vec![StockRow {
                    good: good.clone(),
                    issue: 1,
                    qty: 4_000,
                    grade: 50,
                    id: id.key_text(),
                    lot: id.lot_id().0,
                }],
                bids: BTreeMap::new(),
                mill_listed: BTreeMap::new(),
            },
        );
        let rows = rows_of(std::iter::once(&map), ObjId(40));
        assert_eq!(rows.len(), 1);
        let row = rows.get(&id.key_text()).expect("the row, by its issue key");
        assert_eq!(row["org"], "freeport_exchange");
        assert_eq!(row["good"], "metals");
        assert_eq!(row["qty"], 4_000);
        assert_eq!(row["grade"], 50);
        assert_eq!(row["vault"], 7);
        assert_eq!(row["lot"], id.lot_id().0);
        assert_eq!(row["clerk"], 40);
        assert!(
            rows_of(std::iter::once(&map), ObjId(41)).is_empty(),
            "another object gets nothing"
        );
    }

    /// Doc 20 cut SM.5 (§7.3, Q-20-11): the drip's target is the unfilled intake plus one
    /// drip, never past the cap, the house's funds or the market's bound.
    #[test]
    fn sm5_the_drip_target_is_bounded_by_cap_and_funds() {
        // A sale left 154 of 240: one drip of 40 → 194.
        assert_eq!(drip_target(240, 40, 154, u64::MAX), 194);
        // Never past the cap.
        assert_eq!(drip_target(240, 40, 230, u64::MAX), 240);
        assert_eq!(drip_target(240, 40, 240, u64::MAX), 240);
        // Funds bound it, below the standing quantity too (reviewer F10).
        assert_eq!(drip_target(240, 40, 154, 100), 100);
        assert_eq!(drip_target(240, 40, 154, 0), 0);
        // A lapsed row comes back at one drip; a renewal with no boundary keeps it.
        assert_eq!(drip_target(240, 40, 0, u64::MAX), 40);
        assert_eq!(drip_target(240, 0, 240, u64::MAX), 240);
        // The market's own bound.
        assert_eq!(
            drip_target(u64::MAX, u64::MAX, u64::MAX, u64::MAX),
            mush_market::MAX_QUANTITY
        );
        assert_eq!(drip_target(12, 2, 0, 1), 1);
    }

    /// The lead's pre-commit round, item 2 (decision 20): a lapsed refresh row comes back
    /// at one drip within the house's funds — the one rule the drip's case 4 and the port
    /// applier's part (e).8 both post by — never at its cap.
    #[test]
    fn sm5_a_lapsed_row_comes_back_at_one_drip() {
        let metal = crate::port::def::RefreshDef {
            per_ic_day: 40,
            cap: 240,
        };
        assert_eq!(lapsed_drip(metal, u64::MAX), 40);
        assert_eq!(lapsed_drip(metal, 25), 25, "within the house's funds");
        assert_eq!(
            lapsed_drip(metal, 0),
            0,
            "nothing an unfunded house can post"
        );
        let strategic = crate::port::def::RefreshDef {
            per_ic_day: 2,
            cap: 12,
        };
        assert_eq!(lapsed_drip(strategic, u64::MAX), 2);
    }

    /// The lead's pre-commit round, item 3(c): a drip target of 0 warns `Unfunded` only when
    /// the house cannot fund a unit. A renewal due with no IC-day boundary over an exhausted
    /// bid (`unfilled 0`, `per 0`) also targets 0 with the house funded; it warns nothing,
    /// so the once-a-boot key stays free for a genuine want of funds later.
    #[test]
    fn sm5_a_zero_target_warns_only_when_the_house_cannot_fund_a_unit() {
        // The renewal with no boundary over an exhausted bid, the house funded.
        let renewal = drip_target(240, 0, 0, 1_000);
        assert_eq!(renewal, 0);
        assert_eq!(drip_zero_warning(renewal, 1_000), None);
        // The house cannot fund a unit: warned.
        let unfunded = drip_target(240, 40, 154, 0);
        assert_eq!(unfunded, 0);
        assert_eq!(drip_zero_warning(unfunded, 0), Some(DripWarn::Unfunded));
        assert_eq!(
            drip_zero_warning(
                lapsed_drip(
                    crate::port::def::RefreshDef {
                        per_ic_day: 40,
                        cap: 240
                    },
                    0
                ),
                0
            ),
            Some(DripWarn::Unfunded)
        );
        // A target to post is never a warning.
        assert_eq!(drip_zero_warning(40, 0), None);
        assert_eq!(drip_zero_warning(40, 1_000), None);
    }

    /// Doc 20 cut SM.5 (case 5): a drip post refused after its withdraw landed marks the
    /// row lapsed (`expires = now`) and nothing else; a refusal that moved nothing writes
    /// nothing; a post rewrites only the listing, the deadline and `posted_ic`.
    #[test]
    fn sm5_the_drip_row_bookkeeping() {
        let bid = crate::port::def::BidDef {
            good: cid("metal_ore"),
            price_major: 70,
            intake: 240,
            as_name: None,
            boards: Vec::new(),
            refresh: Some(crate::port::def::RefreshDef {
                per_ic_day: 40,
                cap: 240,
            }),
        };
        let row = crate::port::BidRow {
            listing: 7,
            price_major: 70,
            intake: 240,
            expires: 9_000,
            posted_ic: Some(100),
        };
        assert_eq!(
            drip_row(Some(&row), &bid, DripLanded::RefusedAfterWithdraw, 500, 600),
            Some(crate::port::BidRow {
                expires: 500,
                ..row.clone()
            })
        );
        assert_eq!(
            drip_row(Some(&row), &bid, DripLanded::Refused, 500, 600),
            None
        );
        assert_eq!(drip_row(None, &bid, DripLanded::Refused, 500, 600), None);
        assert_eq!(
            drip_row(
                Some(&row),
                &bid,
                DripLanded::Posted {
                    listing: 8,
                    expires: 20_000
                },
                500,
                600
            ),
            Some(crate::port::BidRow {
                listing: 8,
                expires: 20_000,
                posted_ic: Some(600),
                ..row.clone()
            })
        );
        // An unrecorded row is recorded whole at the authored price and intake.
        assert_eq!(
            drip_row(
                None,
                &bid,
                DripLanded::Posted {
                    listing: 9,
                    expires: 20_000
                },
                500,
                600
            ),
            Some(crate::port::BidRow {
                listing: 9,
                price_major: 70,
                intake: 240,
                expires: 20_000,
                posted_ic: Some(600),
            })
        );
    }

    #[test]
    fn p2_tsw_49_release_warned_is_capped_and_pruned_when_listings_leave_market() {
        let mut state = PortTickState::default();
        for id in 1..=(MAX_RELEASE_WARNED as u64 + 25) {
            assert!(note_release_warned(&mut state.release_warned, id));
        }
        assert_eq!(state.release_warned.len(), MAX_RELEASE_WARNED);
        assert!(!state.release_warned.contains(&1));
        assert!(
            state
                .release_warned
                .contains(&(MAX_RELEASE_WARNED as u64 + 25))
        );

        let tw =
            mush_testkit::TestWorld::with_modules(vec![Box::new(mush_market::MarketModule::new())]);
        prune_release_warned(tw.world(), &mut state);
        assert!(
            state.release_warned.is_empty(),
            "listings gone from MarketStore must be pruned from release_warned"
        );
    }
}
