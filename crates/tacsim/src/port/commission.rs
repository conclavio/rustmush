//! **The commission** (doc 39 cut IN.9, §4.13; Q-39-33 revising Q-39-18, Q-39-36): the second
//! half of a yard order, from the kit lot in the escrow to a hull somebody can sail.
//!
//! `+yard/collect <order>` on a delivered hull order writes one **`YardCommission`** record
//! (`tacsim:commission:{order}`, keyed by the order) at `Step::Consuming` and owes one
//! `tacsim_works` move that **consumes** the kit lot (by its `workorder.output` lineage, the relay
//! foundry's check) and the part lots in the escrow (`crate::port::works::Then::Commissioned`):
//! the record is written before the inputs go, so nothing is lost between them. When the works
//! ledger shows the move landed, the record steps on, and the port tick (`tick`) runs every
//! remaining step on every fire, each idempotent and recorded:
//!
//! 1. **Laying** — the Thing, the unit (`mush_tactics::module::create_unit` on the design), the
//!    rooms, the exits, the spaces, the bays (a ship) or the cab and its console (a rig): the
//!    applier's own steps (`crate::port::hull::lay_up_one`, `crate::port::vehicle::lay_up_rig`)
//!    over this record's row, never a programme row.
//! 2. **Placed** — a ship docked on the yard port's domain; a rig in the port's workshop room.
//! 3. **Titled** — to the beneficiary, under the registry issuer, with the fresh mark.
//! 4. **Vault** — a ship's hold vault on its stowage (what `+coop/enrol` does), the
//!    beneficiary's.
//! 5. **Emptied** — every magazine to zero (Q-39-36): the first load is a `+bay/order rearm`
//!    from the hold. Beam charge is a cell, not a magazine, and stays full: a magazine is a part
//!    whose rounds a munitions good loads.
//! 6. **Provenance** — the `tacsim:hull_provenance:{order}` record.
//! 7. **Registered** — the `tacsim:owned_hull:{hull}` register row.
//! 8. **Berthed** — a rig's yard berth row (`BerthRow` with no carrier), so `held` locks it to
//!    the floor and `+bay` quotes it; a ship needs none.
//!
//! A step that fails leaves the record where it was, and the next fire resumes it (the
//! applier's re-apply shape: "a re-apply creates nothing"), so a failure between the kit's
//! consumption and the title leaves a record that finishes, never a half-hull.

use mush_core::{CanonicalId, Ctx, ObjId, World};
use mush_economy::{CustodyRef, Vault, VaultStatus};
use mush_inventory::LotId;
use mush_org::{OrgScopeId, PrincipalId, SystemPrincipalId};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::TacsimStore;
use crate::port::hull::{HullPlan, HullRowSink, REGISTRY_ISSUER, registry_mark};
use crate::port::map::{HullRow, RigRow};
use crate::port::owned::{Held, HullProvenance, OwnedBody, OwnedHull};
use crate::port::vehicle::{RigPlace, RigPlan, RigRowSink};

/// The commission's document prefix: `tacsim:commission:{order}`.
pub const COMMISSION_PREFIX: &str = "tacsim:commission:";
/// The prefix of a hull kit good: `tacsim.hull_kit.<design>` (§4.13's `class: kit` row).
pub const KIT_PREFIX: &str = crate::definitions::goods::KIT_PREFIX;
/// The prefix of a unit design id.
pub const UNIT_PREFIX: &str = "tacsim.unit.";
/// The registry prefix of a yard-built hull's mark: `SYB-01`, `SYB-02`, … (a fresh mark a
/// commission, never a programme's or a yard's).
pub const BUILT_PREFIX: &str = "SYB-";
/// The most part lots one commission consumes.
pub const MAX_COMMISSION_PARTS: usize = crate::port::owned::MAX_PROVENANCE_PARTS;
/// Built ships stand on the port's domain past the programme's eight: `(0, (16 + n) × spacing)`.
const BUILT_SHIP_ROW: i64 = 16;

/// **Where a commission stands**, in order.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Serialize, Deserialize)]
#[serde(rename_all = "snake_case")]
pub enum Step {
    /// The kit and the parts are owed to the consumption move.
    Consuming,
    /// Consumed: the Thing, unit, rooms, spaces and bays or console.
    Laying,
    /// Laid up: the placement.
    Placed,
    /// Placed: the title.
    Titled,
    /// Titled: a ship's hold vault.
    Vault,
    /// The magazines.
    Emptied,
    /// The provenance record.
    Provenance,
    /// The register row.
    Registered,
    /// A rig's yard berth row.
    Berthed,
    /// Finished.
    Done,
}

impl Step {
    /// The step after this one.
    #[must_use]
    pub const fn next(self) -> Self {
        match self {
            Self::Consuming => Self::Laying,
            Self::Laying => Self::Placed,
            Self::Placed => Self::Titled,
            Self::Titled => Self::Vault,
            Self::Vault => Self::Emptied,
            Self::Emptied => Self::Provenance,
            Self::Provenance => Self::Registered,
            Self::Registered => Self::Berthed,
            Self::Berthed | Self::Done => Self::Done,
        }
    }
}

/// **One yard commission** (`tacsim:commission:{order}`).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct YardCommission {
    /// The order: the key (the contract's number, its escrow vault's id).
    pub order: u64,
    /// The work order the kit came from.
    pub work_order: u64,
    /// The yard.
    pub facility: ObjId,
    /// The port entry the yard stands in.
    pub home: CanonicalId,
    /// The design.
    pub design: CanonicalId,
    /// Who collected it.
    pub requester: ObjId,
    /// Who it is titled to.
    pub beneficiary: PrincipalId,
    /// The fresh registry mark.
    pub mark: String,
    /// The pool index the mark was cut from.
    pub n: u32,
    /// A ship (docked, a hold) or a rig (on the workshop floor, berthed).
    pub ship: bool,
    /// The kit lot.
    pub kit: LotId,
    /// The part lots.
    pub parts: Vec<LotId>,
    /// Where it stands.
    pub step: Step,
    /// The lay-up row, once step 1 made the Thing.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub row: Option<OwnedBody>,
    /// A ship's hold vault, once made.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub hold: Option<u64>,
    /// When it was collected, IC seconds.
    pub at_ic: i64,
}

impl YardCommission {
    /// Bounds.
    ///
    /// # Errors
    ///
    /// A sentence naming what is wrong.
    pub fn check(&self) -> Result<(), String> {
        if self.parts.len() > MAX_COMMISSION_PARTS || self.mark.is_empty() {
            return Err(format!(
                "a commission names its mark and at most {MAX_COMMISSION_PARTS} parts"
            ));
        }
        if self.work_order != 0 && self.kit.0 == 0 {
            return Err("a yard commission names its hull kit lot".into());
        }
        let mut seen = std::collections::BTreeSet::new();
        for lot in &self.parts {
            if (self.work_order != 0 && *lot == self.kit) || !seen.insert(*lot) {
                return Err("a commission names distinct part lots".into());
            }
        }
        if self
            .row
            .as_ref()
            .is_some_and(|row| matches!(row, OwnedBody::Ship(_)) != self.ship)
        {
            return Err("a commission's row is the kind it builds".into());
        }
        Ok(())
    }

    /// **Verify that a yard commission carries the design's required part count** (CRIT-20):
    /// seeded hulls (`work_order == 0`) have no kit or parts; every yard-built hull must consume
    /// every part slot named by `crate::port::bill::design_bill`.
    ///
    /// # Errors
    ///
    /// Missing design bill or part count mismatch.
    pub fn check_parts(&self, w: &World) -> Result<(), String> {
        if self.work_order == 0 {
            return Ok(());
        }
        if self.kit.0 == 0 {
            return Err("a yard commission names its hull kit lot".into());
        }
        let store = w
            .module_state::<TacsimStore>()
            .ok_or("the yard's definitions are unavailable")?;
        let goods = store.goods().ok_or("the goods table is unavailable")?;
        let bill = crate::port::bill::design_bill(store.definitions(), goods, &self.design)?;
        let required: u64 = bill.part_lines().values().copied().sum();
        let actual = u64::try_from(self.parts.len()).unwrap_or(u64::MAX);
        if actual != required {
            return Err(format!(
                "a commission for {} consumes {required} required part(s), not {actual}",
                self.design
            ));
        }
        Ok(())
    }

    /// The document key.
    #[must_use]
    pub fn key(&self) -> String {
        commission_key(self.order)
    }

    /// The Thing, once made.
    #[must_use]
    pub fn object(&self) -> Option<ObjId> {
        self.row.as_ref().map(OwnedBody::object)
    }
}

/// The commission key of `order`.
#[must_use]
pub fn commission_key(order: u64) -> String {
    format!("{COMMISSION_PREFIX}{order}")
}

/// **The design a kit good builds**: `tacsim.hull_kit.tv_escort` → `tacsim.unit.tv_escort`.
#[must_use]
pub fn design_of_kit(kit: &CanonicalId) -> Option<CanonicalId> {
    let rest = kit.as_str().strip_prefix(KIT_PREFIX)?;
    CanonicalId::new(format!("{UNIT_PREFIX}{rest}")).ok()
}

/// **The kit good of a design**: `tacsim.unit.tv_escort` → `tacsim.hull_kit.tv_escort`.
#[must_use]
pub fn kit_of_design(design: &CanonicalId) -> Option<CanonicalId> {
    let rest = design.as_str().strip_prefix(UNIT_PREFIX)?;
    CanonicalId::new(format!("{KIT_PREFIX}{rest}")).ok()
}

/// Whether `good` is a hull kit.
#[must_use]
pub fn is_kit(good: &CanonicalId) -> bool {
    good.as_str().starts_with(KIT_PREFIX)
}

// ---- the store ------------------------------------------------------------------------------

/// Install a commission, queue its document, and count the change of the order that it is a part of:
/// the order is closed by then, so nothing else tells that its hull stands.
pub(crate) fn put(ctx: &mut Ctx<'_>, record: &YardCommission) {
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        store
            .yard
            .commissions
            .insert(record.order, Held::Present(Box::new(record.clone())));
    }
    crate::port::owned::write(ctx, record.key(), record);
    if let Some(order) = crate::port::works::contract(ctx.w, record.order) {
        crate::port_industry_feed::order_changed(ctx.w, &order);
    }
}

/// **One commission**, if it read.
#[must_use]
pub fn commission(w: &World, order: u64) -> Option<&YardCommission> {
    w.module_state::<TacsimStore>()?
        .yard
        .commissions
        .get(&order)?
        .present()
}

/// **Every commission that read**, in order.
#[must_use]
pub fn commissions(w: &World) -> Vec<YardCommission> {
    w.module_state::<TacsimStore>()
        .map(|store| {
            store
                .yard
                .commissions
                .values()
                .filter_map(Held::present)
                .cloned()
                .collect()
        })
        .unwrap_or_default()
}

/// **The first pool index of a recovery house's seeded hulls** (doc 41 cut RS.6a): far past any
/// yard order's, so a house hull never takes a built ship's mooring row on the port's domain.
pub const HOUSE_POOL_BASE: u32 = 64;

/// **The next pool index for a fresh mark**: one past every yard order's commission, so a mark
/// is never re-issued (L12). A recovery house's seeds ([`HOUSE_POOL_BASE`] and up, marks of their
/// own) are known by their identity — no work order (`work_order == 0`) — not by their index,
/// and are not counted; the yard's indices step past theirs (doc 38a/b, Astra #10: an index
/// test stopped counting at the 65th commission and re-issued its mark ever after).
#[must_use]
pub fn next_mark(w: &World) -> (u32, String) {
    let n = w
        .module_state::<TacsimStore>()
        .map_or(0, |store| yard_index(store.yard.commissions.values()));
    (n, registry_mark(BUILT_PREFIX, n))
}

/// [`next_mark`]'s index over the commission records: the count of the yard's own (every record
/// but a house seed's, an unreadable one included), skipping the indices house seeds hold.
fn yard_index<'a>(records: impl IntoIterator<Item = &'a Held<YardCommission>>) -> u32 {
    let mut house = std::collections::BTreeSet::new();
    let mut ours = 0_u32;
    for held in records {
        match held {
            Held::Present(record) if record.work_order == 0 => {
                house.insert(record.n);
            }
            _ => ours = ours.saturating_add(1),
        }
    }
    // The `ours`-th index no house seed holds.
    let mut n = 0_u32;
    let mut left = ours;
    loop {
        if !house.contains(&n) {
            if left == 0 {
                break n;
            }
            left -= 1;
        }
        n = n.saturating_add(1);
    }
}

// ---- the sinks ------------------------------------------------------------------------------

/// A commission's ship row, written through the record.
struct ShipRows<'r>(&'r mut YardCommission);

impl HullRowSink for ShipRows<'_> {
    fn row(&self) -> Option<&HullRow> {
        match &self.0.row {
            Some(OwnedBody::Ship(row)) => Some(row),
            _ => None,
        }
    }
    fn row_mut(&mut self) -> Option<&mut HullRow> {
        match &mut self.0.row {
            Some(OwnedBody::Ship(row)) => Some(row),
            _ => None,
        }
    }
    fn push(&mut self, row: HullRow) {
        self.0.row = Some(OwnedBody::Ship(row));
    }
    fn save(&self, ctx: &mut Ctx<'_>) {
        put(ctx, self.0);
    }
}

/// A commission's rig row, written through the record.
struct RigRows<'r>(&'r mut YardCommission);

impl RigRowSink for RigRows<'_> {
    fn row(&self) -> Option<&RigRow> {
        match &self.0.row {
            Some(OwnedBody::Rig(row)) => Some(row),
            _ => None,
        }
    }
    fn row_mut(&mut self) -> Option<&mut RigRow> {
        match &mut self.0.row {
            Some(OwnedBody::Rig(row)) => Some(row),
            _ => None,
        }
    }
    fn push(&mut self, row: RigRow) -> Result<(), String> {
        self.0.row = Some(OwnedBody::Rig(row));
        Ok(())
    }
    fn save(&self, ctx: &mut Ctx<'_>) {
        put(ctx, self.0);
    }
}

// ---- the steps ------------------------------------------------------------------------------

/// The yard port's facts a step needs: the domain, the gallery and the workshop room.
struct Yard {
    domain: mush_sim::data::DomainId,
    gallery: ObjId,
    workshop: Option<ObjId>,
}

fn yard_of(w: &World, home: &CanonicalId) -> Result<Yard, String> {
    let (entry, def, map) = crate::port::market::ports(w)
        .into_iter()
        .find(|(entry, ..)| entry == home)
        .ok_or_else(|| format!("{home}: the yard's port is not on the lane"))?;
    let map = map.ok_or_else(|| format!("{home}: the yard's port is not laid up"))?;
    let domain = map
        .domain
        .map(mush_sim::data::DomainId)
        .ok_or_else(|| format!("{home}: the port has no domain"))?;
    let gallery = map
        .presentation
        .map(ObjId)
        .ok_or_else(|| format!("{home}: the port has no gallery"))?;
    let workshop = crate::port::workshop::room(w, &entry, def)?;
    Ok(Yard {
        domain,
        gallery,
        workshop,
    })
}

/// The beneficiary's title scope: an organization's root scope, none for a character.
fn scope_of(w: &World, owner: &PrincipalId) -> Option<OrgScopeId> {
    let PrincipalId::Organization(org) = owner else {
        return None;
    };
    let store = w.module_state::<TacsimStore>()?;
    store
        .port_maps()
        .flat_map(|map| map.orgs.values())
        .find(|row| row.org == org.0)
        .map(|row| OrgScopeId(row.root_scope))
        // Doc 47 cut CO.9: an organization staff made (a House) is on no port map; its root
        // scope is its own record's, so a `unit.deploy` grant there reaches the title.
        .or_else(|| {
            w.module_state::<mush_org::OrgStore>()?
                .state()
                .org(*org)
                .map(|record| record.root_scope)
        })
}

/// **The first pool index of a staff-seeded House hull** (doc 47 cut CO.9): past a recovery
/// house's ([`HOUSE_POOL_BASE`]), so a seed never takes another hull's mooring row.
pub const SEED_POOL_BASE: u32 = 128;
/// The most House hulls staff may seed on one world (the seeds' pool indices stay below 256).
pub const MAX_SEEDS: u32 = 128;

/// **Staff seed a hull for an organization** (doc 47 cut CO.9): `@tacsim/port seed`. One
/// commission with no work order and no kit (a house seed's identity, so [`next_mark`] steps
/// past it), at [`Step::Laying`], titled to `owner` on its root scope, docked at `home` by the
/// commission arm on the port's next fires. The mark is the caller's and must be fresh: a
/// second seed under one mark is refused, so a bring-up typed twice seeds once. Ships only.
///
/// # Errors
///
/// A sentence: an unknown port or design, a design with no drive, a mark in use, or the seeds
/// spent.
pub fn seed(
    ctx: &mut Ctx<'_>,
    home: &CanonicalId,
    design: &CanonicalId,
    mark: &str,
    owner: PrincipalId,
) -> Result<YardCommission, String> {
    if !matches!(owner, PrincipalId::Organization(_)) {
        return Err("A seeded hull is titled to an organization.".into());
    }
    if mark.is_empty()
        || mark.len() > 16
        || !mark
            .bytes()
            .all(|b| b.is_ascii_uppercase() || b.is_ascii_digit() || b == b'-')
    {
        return Err("A mark is 1 to 16 of A-Z, 0-9 and -.".into());
    }
    yard_of(ctx.w, home)?;
    let drive = ctx
        .w
        .module_state::<TacsimStore>()
        .and_then(|store| store.definitions().specs.get(design))
        .ok_or_else(|| format!("No such design: {design}."))?
        .logistics
        .as_ref()
        .is_some_and(|logistics| logistics.drive.is_some());
    if !drive {
        return Err(format!("{design} is not a ship: only a ship is seeded."));
    }
    let records = commissions(ctx.w);
    let taken = records.iter().any(|record| record.mark == mark)
        || crate::port::owned::rows(ctx.w).any(|row| row.mark == mark);
    if taken {
        return Err(format!("The mark {mark} is already a hull's."));
    }
    let n = records
        .iter()
        .filter(|record| record.work_order == 0 && record.n >= SEED_POOL_BASE)
        .map(|record| record.n.saturating_add(1))
        .max()
        .unwrap_or(SEED_POOL_BASE);
    if n >= SEED_POOL_BASE.saturating_add(MAX_SEEDS) {
        return Err(format!(
            "This world holds its {MAX_SEEDS} seeded hulls already."
        ));
    }
    let order = crate::port::apply::alloc_vault_id(ctx)?.0;
    let record = YardCommission {
        order,
        work_order: 0,
        facility: ctx.actor,
        home: home.clone(),
        design: design.clone(),
        requester: ctx.actor,
        beneficiary: owner,
        mark: mark.to_owned(),
        n,
        ship: true,
        kit: LotId(0),
        parts: Vec::new(),
        step: Step::Laying,
        row: None,
        hold: None,
        at_ic: ctx.w.world_ic_now().at,
    };
    record.check()?;
    put(ctx, &record);
    Ok(record)
}

/// **Run every step left of `record`** — the port tick's body for one record, and the story's
/// staff hand (a `limit` of steps, so a commission can be stopped between the consumption and
/// the title and left for the next fire). Answers the step it stopped at.
///
/// # Errors
///
/// The sentence of the step that failed; the record keeps its last recorded step.
pub fn advance(ctx: &mut Ctx<'_>, order: u64, limit: usize) -> Result<Step, String> {
    let mut record = commission(ctx.w, order)
        .cloned()
        .ok_or_else(|| format!("commission {order}: no readable record"))?;
    for _ in 0..limit {
        if matches!(record.step, Step::Consuming | Step::Done) {
            break;
        }
        step(ctx, &mut record)?;
        record.step = record.step.next();
        put(ctx, &record);
        if record.step == Step::Done {
            announce(ctx, &record);
        }
    }
    Ok(record.step)
}

#[allow(clippy::too_many_lines)] // one record's steps, in order
fn step(ctx: &mut Ctx<'_>, record: &mut YardCommission) -> Result<(), String> {
    let id = CanonicalId::new(format!("commission.{}", record.order))
        .map_err(|_| "a commission's label".to_owned())?;
    let yard = yard_of(ctx.w, &record.home)?;
    match record.step {
        Step::Consuming | Step::Done => Ok(()),
        Step::Laying => {
            record.check()?;
            record.check_parts(ctx.w)?;
            lay(ctx, &id, record, &yard)
        }
        Step::Placed => {
            let obj = record.object().ok_or("the commission has no hull yet")?;
            if !record.ship {
                // A rig stands on the workshop floor as a berthed hull does: in the room, with
                // no simulation placement (the stow places her in a bay).
                let room = yard
                    .workshop
                    .ok_or("the yard's port has no workshop room for a rig")?;
                if ctx.w.get(obj).and_then(|o| o.location) != Some(room) {
                    ctx.w.move_to(obj, room).map_err(|e| e.to_string())?;
                }
                return Ok(());
            }
            let placed = ctx
                .w
                .module_state::<mush_sim::data::SpatialState>()
                .is_some_and(|st| {
                    st.placements.contains_key(&obj) || st.held_placement(obj).is_some()
                });
            if placed {
                return Ok(());
            }
            let y_cm = (BUILT_SHIP_ROW.saturating_add(i64::from(record.n)))
                .saturating_mul(crate::port::hull::HULL_SPACING_CM);
            let pose = mush_sim::data::Pose {
                x_cm: 0,
                y_cm,
                z_cm: 0,
                heading_mdeg: 0,
                posture: mush_sim::data::passive_rules_value(serde_json::json!({}))
                    .map_err(|e| e.to_string())?,
            };
            mush_sim::place(ctx, obj, yard.domain, pose)
        }
        Step::Titled => {
            let obj = record.object().ok_or("the commission has no hull yet")?;
            let titled = ctx
                .w
                .module_state::<mush_economy::EconomyStore>()
                .is_some_and(|store| store.snapshot().asset(obj).is_some());
            if titled {
                return Ok(());
            }
            let issuer = SystemPrincipalId::new(REGISTRY_ISSUER)
                .ok_or("the registry issuer is not a system principal")?;
            let scope = scope_of(ctx.w, &record.beneficiary);
            mush_economy::issue_title(ctx, obj, record.beneficiary.clone(), scope, issuer, None)
                .map(|_| ())
                .map_err(|e| format!("the hull could not be titled: {e}"))
        }
        Step::Vault => {
            if !record.ship || record.hold.is_some() {
                return Ok(());
            }
            let Some(OwnedBody::Ship(row)) = &record.row else {
                return Err("the commission has no ship row".into());
            };
            let interior = template(ctx.w, &record.design)?.0;
            let stowage = row
                .rooms
                .get(&interior.store)
                .map(|room| ObjId(*room))
                .ok_or("the hull has no stowage")?;
            let vault = crate::port::apply::alloc_vault_id(ctx)?;
            let scope = scope_of(ctx.w, &record.beneficiary);
            mush_economy::create_vault(
                ctx,
                Vault {
                    id: vault,
                    owner: record.beneficiary.clone(),
                    scope,
                    name: SmolStr::new(format!("{} hold", record.mark)),
                    backing: CustodyRef::SpatialInterior(stowage),
                    status: VaultStatus::Active,
                    revision: 1,
                },
            );
            record.hold = Some(vault.0);
            put(ctx, record);
            Ok(())
        }
        Step::Emptied => {
            let obj = record.object().ok_or("the commission has no hull yet")?;
            empty_magazines(ctx, obj)
        }
        Step::Provenance => {
            let obj = record.object().ok_or("the commission has no hull yet")?;
            let digest = design_digest(ctx.w, &record.design).unwrap_or_else(|| "unknown".into());
            crate::port::owned::put_provenance(
                ctx,
                &HullProvenance {
                    order: record.order,
                    work_order: record.work_order,
                    hull: obj,
                    facility: record.facility,
                    design: record.design.clone(),
                    design_digest: digest,
                    kit: record.kit,
                    parts: record.parts.clone(),
                    at_ic: record.at_ic,
                },
            );
            Ok(())
        }
        Step::Registered => {
            let body = record.row.clone().ok_or("the commission has no hull yet")?;
            crate::port::owned::put_owned(
                ctx,
                &OwnedHull {
                    hull: body.object(),
                    design: record.design.clone(),
                    mark: record.mark.clone(),
                    home: record.home.clone(),
                    provenance: record.order,
                    body,
                },
            );
            Ok(())
        }
        Step::Berthed => {
            if record.ship {
                return Ok(());
            }
            let obj = record.object().ok_or("the commission has no hull yet")?;
            let room = yard
                .workshop
                .ok_or("the yard's port has no workshop room for a rig")?;
            crate::port::bay_work::berth_built(ctx, obj, room, record.requester)
        }
    }
}

/// The design's interior, spec and logistics.
fn template<'w>(
    w: &'w World,
    design: &CanonicalId,
) -> Result<
    (
        &'w crate::definitions::InteriorDef,
        &'w mush_tactics::UnitSpec,
        &'w crate::definitions::LogisticsDef,
    ),
    String,
> {
    let store = w
        .module_state::<TacsimStore>()
        .ok_or("the TacSim layer is not composed")?;
    let label = CanonicalId::new("tacsim.yard").map_err(|_| "a label".to_owned())?;
    crate::port::vehicle::template_of(store, &label, design)
}

/// The published digest of the pack that defines `design`.
fn design_digest(w: &World, design: &CanonicalId) -> Option<String> {
    let store = w.module_state::<TacsimStore>()?;
    store.published().find_map(|record| {
        let loaded = store.pack(record.id(), record.version())?;
        loaded
            .pack
            .entries()
            .iter()
            .any(|(id, _)| id == design)
            .then(|| record.digest().to_string())
    })
}

/// Step 1: the applier's steps over the record's row.
fn lay(
    ctx: &mut Ctx<'_>,
    id: &CanonicalId,
    record: &mut YardCommission,
    yard: &Yard,
) -> Result<(), String> {
    let (interior, spec, _) = {
        let (interior, spec, logistics) = template(ctx.w, &record.design)?;
        (interior.clone(), spec.clone(), logistics.clone())
    };
    let slot = mush_sim::SlotId::new(interior.berths_slot.id.as_str())
        .ok_or("the design's berths compartment is not a slot id")?;
    let (mark, n) = (record.mark.clone(), record.n);
    if record.ship {
        let bays = crate::port::yard::unit_bays(&interior);
        let name = design_label(ctx.w, &record.design);
        crate::port::hull::lay_up_one(
            ctx,
            id,
            &mut ShipRows(record),
            &HullPlan {
                name: Some(name.as_str()),
                mark,
                interior: &interior,
                spec: &spec,
                slot: &slot,
                bays: &bays,
                n,
            },
            yard.gallery,
        )
    } else {
        let room = yard
            .workshop
            .ok_or("the yard's port has no workshop room for a rig")?;
        crate::port::vehicle::lay_up_rig(
            ctx,
            id,
            &mut RigRows(record),
            &RigPlan {
                mark,
                place: RigPlace::Shed(room),
                interior: &interior,
                spec: &spec,
                slot: &slot,
                n,
            },
        )
    }
}

/// The design's label (`Dray-P`), else its id.
pub(crate) fn design_label(w: &World, design: &CanonicalId) -> String {
    w.module_state::<TacsimStore>()
        .and_then(|store| store.definitions().specs.get(design))
        .map_or_else(|| design.as_str().to_owned(), |spec| spec.label.clone())
}

/// **Q-39-36: a commissioned hull's magazines are empty** — every magazine's `ammo` cell set to
/// zero in one plan (a no-op once they are). A magazine is a part whose rounds a munitions good
/// loads; beam charge (a laser's `ammo` cell, which no good loads) is a cell, not a magazine,
/// and stays full (doc 49 §4a, from the second review, doc 48b: it was zeroed too).
fn empty_magazines(ctx: &mut Ctx<'_>, obj: ObjId) -> Result<(), String> {
    let Some(unit) = mush_tactics::module::unit_of(ctx.w, obj) else {
        return Err("the hull has no unit".into());
    };
    let store = ctx
        .w
        .module_state::<TacsimStore>()
        .ok_or("TacSim is not loaded")?;
    let wanted = unit.schema().key().id.as_str();
    let spec = store
        .definitions()
        .specs
        .iter()
        .find(|(id, _)| id.as_str() == wanted)
        .map(|(_, spec)| spec)
        .ok_or("the hull's design is not in the catalog")?;
    let goods = store.goods().ok_or("the goods table is not loaded")?;
    let magazine = |component: &mush_tactics::unit::ComponentId| {
        crate::port::bay_work::jobs::munitions_good_of(spec, store.definitions(), goods, component)
            .is_some()
    };
    let mut ops: Vec<mush_tactics::UnitMutationOp> = unit
        .cells()
        .filter(|(addr, cell)| {
            matches!(addr, mush_tactics::CellAddr::Component { component, cell: id }
                if id.as_str() == crate::definitions::unit::AMMO_CELL && magazine(component))
                && cell.current > 0
        })
        .map(|(addr, _)| mush_tactics::UnitMutationOp::SetCell {
            addr: addr.clone(),
            value: 0,
        })
        .collect();
    // 48e review rounds:G7 (Q-39-36, A-14): a space hull's rounds live in her magazine record,
    // whose absence reads every magazine full; a commissioned hull's record holds each at 0.
    let empty: std::collections::BTreeMap<String, u32> =
        crate::port::bay_work::magazines::magazines(unit)
            .into_iter()
            .filter(|magazine| magazine.left > 0)
            .map(|magazine| (magazine.mount, 0))
            .collect();
    if !empty.is_empty() {
        let mut rounds = crate::space::custody::kept_magazines(unit);
        rounds.extend(empty);
        if let Some(op) =
            crate::space::custody::magazine_op(unit, &rounds).map_err(|e| e.to_string())?
        {
            ops.push(op);
        }
    }
    if ops.is_empty() {
        return Ok(());
    }
    let plan = mush_tactics::UnitMutationPlan::new(
        ops,
        Some(unit.revision()),
        Some("doc 39 IN.9: a commissioned hull's magazines are empty".into()),
    )
    .map_err(|e| e.to_string())?;
    mush_tactics::module::apply_plan(ctx, obj, &plan).map(|_| ())
}

fn announce(ctx: &mut Ctx<'_>, record: &YardCommission) {
    let Some(obj) = record.object() else {
        return;
    };
    let name = mush_core::output::display_name(ctx.w, obj);
    // Doc 47 cut CO.9: a hull titled to an organization is said to be its, not the requester's.
    let to = match &record.beneficiary {
        PrincipalId::Organization(org) => ctx
            .w
            .module_state::<mush_org::OrgStore>()
            .and_then(|store| store.state().org(*org).map(|o| o.name.to_string()))
            .unwrap_or_else(|| format!("org #{}", org.0)),
        _ => "you".to_owned(),
    };
    let line = if record.ship {
        format!(
            "Order {}: the yard hands over {name} ({}), docked here and titled to {to}.",
            record.order, record.mark
        )
    } else {
        format!(
            "Order {}: the yard hands over {name} ({}) on the workshop floor, titled to {to}; \
             `+bay/stow {name}=<carrier>` puts her in a carrier's bay.",
            record.order, record.mark
        )
    };
    ctx.out.info(record.requester, line);
}

/// **The commission arm** (the port tick, after the works arm): every record past its
/// consumption runs its remaining steps; a failure is logged and left for the next fire.
pub(crate) fn tick(ctx: &mut Ctx<'_>) {
    for record in commissions(ctx.w) {
        if matches!(record.step, Step::Consuming | Step::Done) {
            continue;
        }
        if let Err(error) = advance(ctx, record.order, usize::MAX) {
            tracing::warn!(order = record.order, %error, "tacsim: a commission step failed; it resumes on the next fire");
        }
    }
}

/// **The consumption landed** (the works arm's settle of a `Commissioned` move): the record
/// steps from [`Step::Consuming`] to [`Step::Laying`].
pub(crate) fn consumed(ctx: &mut Ctx<'_>, order: u64) {
    if let Some(mut record) = commission(ctx.w, order).cloned()
        && record.step == Step::Consuming
    {
        record.step = Step::Laying;
        put(ctx, &record);
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn record(work_order: u64, n: u32) -> Held<YardCommission> {
        Held::Present(Box::new(YardCommission {
            order: u64::from(n) + 1,
            work_order,
            facility: ObjId(1),
            home: CanonicalId::new("ceres_port").expect("an id"),
            design: CanonicalId::new("dray_p").expect("an id"),
            requester: ObjId(2),
            beneficiary: PrincipalId::Object(ObjId(2)),
            mark: registry_mark(BUILT_PREFIX, n),
            n,
            ship: true,
            kit: LotId(0),
            parts: Vec::new(),
            step: Step::Done,
            row: None,
            hold: None,
            at_ic: 0,
        }))
    }

    /// Doc 38a/b (Astra #10): the 65th commission and every one after takes a fresh index, past
    /// a recovery house's seeds at [`HOUSE_POOL_BASE`], never one already issued.
    #[test]
    fn yard_indices_step_past_the_house_seeds_and_never_repeat() {
        let mut records = vec![record(0, HOUSE_POOL_BASE), record(0, HOUSE_POOL_BASE + 1)];
        let mut issued = std::collections::BTreeSet::new();
        for _ in 0..80 {
            let n = yard_index(&records);
            assert!(
                !(HOUSE_POOL_BASE..=HOUSE_POOL_BASE + 1).contains(&n),
                "a house seed's index: {n}"
            );
            assert!(issued.insert(n), "index {n} issued twice");
            records.push(record(7, n));
        }
        assert_eq!(yard_index(&records), 82);
    }

    /// **CRIT-20**: `YardCommission::check` rejects missing kit lots, duplicate part lots, and
    /// aliasing the kit lot in `parts` for yard work-order commissions while still allowing seeded
    /// hulls (`work_order == 0`).
    #[test]
    fn crit20_commission_check_rejects_missing_kit_and_duplicate_parts() {
        let seeded = match record(0, HOUSE_POOL_BASE) {
            Held::Present(r) => *r,
            Held::Unreadable => panic!("present"),
        };
        assert!(seeded.check().is_ok());

        let mut built = match record(7, 1) {
            Held::Present(r) => *r,
            Held::Unreadable => panic!("present"),
        };
        assert!(built.check().is_err(), "kit=0 rejected for work_order!=0");
        built.kit = LotId(10);
        built.parts = vec![LotId(11), LotId(12)];
        assert!(built.check().is_ok());

        let mut dup = built.clone();
        dup.parts = vec![LotId(11), LotId(11)];
        assert!(dup.check().is_err(), "duplicate part lots rejected");

        let mut alias = built;
        alias.parts = vec![LotId(10), LotId(11)];
        assert!(alias.check().is_err(), "kit aliased as part rejected");
    }
}
