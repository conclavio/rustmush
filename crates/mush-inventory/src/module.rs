//! E7c2 B2/B7 — the module: five typed families, one guard validator, one
//! command lane, one sweep.

use std::sync::Arc;
use std::time::Duration;

use mush_core::{
    BoundedScalar, CanonicalId, GameModule, ModError, ModuleBootData, ModuleCtx, Registrar,
    ReservationBook, ReservationBookId, ReservationBookStateCodec, ReservationId,
    StateFamilyDescriptor, StateFamilyId, TickCadence, reservation_book_state_family_descriptor,
};
use serde_json::Value;
use smol_str::SmolStr;

use crate::guard::ReservationGuardValidator;
use crate::pool::InventoryFamilies;
use crate::record::{
    AppliedMarker, EndpointRef, Lot, LotCensus, LotId, MAX_MARKER_ID_BYTES, NS, PoolCensus,
    PoolTranche, TrancheId,
};
use crate::store::InventoryStore;

/// The coarse reconciliation cadence. It exists for one reason: the fact mirror
/// (see `crate::facts`) must catch up with the authoritative markers even in a
/// world where nobody types `@inv`.
pub const SWEEP_TAG: &str = "inventory.sweep";
/// Seconds between sweeps.
pub const SWEEP_PERIOD_SECS: u64 = 60;

/// The crate's family handles, published in module state.
///
/// A handle is a capability, not authority: writing one still needs an
/// [`ActionTxn`](mush_core::ActionTxn) stamped with this crate's own `OwnerId`.
/// Publishing them is what lets a consumer (cut 3's extraction, cut 4's work
/// orders) call the exported verbs without owning the registration — 08i answer
/// 16's "owner-exported `pub fn` seams", with the handles they take reachable.
#[derive(Clone, Debug)]
pub struct InventoryHandles(pub InventoryFamilies);

/// A composition-root cell this module fills with its family handles during
/// its own `register`.
///
/// Module state is installed *after* every module has registered, so a module
/// composed later cannot read [`InventoryHandles`] while it is registering —
/// and cut 3's provider needs the handles at registration time. The cell is the
/// composition root's own wire between two modules whose order it already
/// fixes: inventory registers before industry, so the cell is filled by the
/// time industry looks. It carries a **capability**, not authority: writing an
/// inventory family still needs the delegation
/// ([`InventoryModule::with_quantity_delegates`]).
pub type InventoryHandleCell = Arc<std::sync::OnceLock<InventoryFamilies>>;

/// The neutral quantity authority (Q13A/Q2D, D-E7-3).
#[derive(Debug, Default)]
pub struct InventoryModule {
    families: Option<InventoryFamilies>,
    delegates: Vec<SmolStr>,
    cell: Option<InventoryHandleCell>,
    salvage: Option<std::sync::Arc<dyn crate::salvage::SalvageSource>>,
    capacity: Option<std::sync::Arc<dyn crate::provider::PoolCapacity>>,
    /// Doc 48e (exchange G7): the game's rule for a player's `@inv/move`.
    move_policy: Option<std::sync::Arc<dyn crate::provider::MovePolicy>>,
    core_inputs: Option<crate::core_input::CoreInputBinding>,
    bay_parts: Option<crate::bay_part::BayPartBinding>,
    indivisible: Option<std::sync::Arc<dyn crate::lot_hold::IndivisibleGoods>>,
    lot_watch: Option<Arc<dyn crate::places::LotWatch>>,
}

impl InventoryModule {
    /// A fresh module.
    #[must_use]
    pub const fn new() -> Self {
        Self {
            families: None,
            delegates: Vec::new(),
            cell: None,
            salvage: None,
            capacity: None,
            move_policy: None,
            core_inputs: None,
            bay_parts: None,
            indivisible: None,
            lot_watch: None,
        }
    }

    /// **Doc 53 unit CL.28d**: install the ear on the lots in each vault ([`crate::places::LotWatch`]).
    #[must_use]
    pub fn with_lot_watch(mut self, watch: Arc<dyn crate::places::LotWatch>) -> Self {
        self.lot_watch = Some(watch);
        self
    }

    /// **Name the composition's indivisible goods** (doc 39 cut IN.2, Q-39-27): a part is one
    /// identified lot, and split, merge and dissolve refuse it. The same seam shape as
    /// [`InventoryModule::with_pool_capacity`]: the class is the game's. Unwired, every good
    /// divides.
    #[must_use]
    pub fn with_indivisible_goods(
        mut self,
        goods: std::sync::Arc<dyn crate::lot_hold::IndivisibleGoods>,
    ) -> Self {
        self.indivisible = Some(goods);
        self
    }

    /// **Name the composition's capacity rule** (doc 36a P2-4): what room an endpoint has for
    /// pooled quantity, consulted when a lot dissolves into its pool. The same seam shape as
    /// [`InventoryModule::with_salvage_source`], for the same reason: a hull's hold is the
    /// game's to measure and this crate has no edge to it. Unwired, a dissolve asks nothing.
    #[must_use]
    pub fn with_pool_capacity(
        mut self,
        capacity: std::sync::Arc<dyn crate::provider::PoolCapacity>,
    ) -> Self {
        self.capacity = Some(capacity);
        self
    }

    /// **Name the composition's rule for a player's move** (doc 48e, exchange G7; 48d C-03): where
    /// a player stands, which of their vaults, and what is under sale, asked by `@inv/move` before
    /// it submits ([`crate::provider::MovePolicy`]). Staff are never asked. Unwired, a move is
    /// judged by its endpoints alone, as before.
    #[must_use]
    pub fn with_move_policy(
        mut self,
        policy: std::sync::Arc<dyn crate::provider::MovePolicy>,
    ) -> Self {
        self.move_policy = Some(policy);
        self
    }

    /// ---- E7r2: P2 — **name the composition's wreck oracle** ----
    ///
    /// [`InventoryModule::with_handle_cell`] and
    /// [`InventoryModule::with_quantity_delegates`]' exact shape, and for the same
    /// reason: whether a carrier root is a recoverable wreck is `mush-sim`'s fact,
    /// this crate has no edge to `mush-sim` (`mush-inventory → {core, economy}`,
    /// pinned by `tests/e7c2.rs`), and `mush-server` is the one crate with edges to
    /// both. Declaring the trait here and implementing it there is what keeps the
    /// edge set frozen — the seam is at the composition root **because** the
    /// dependency may not be.
    ///
    /// **Unwired is fail-closed**: no salvage action is registered at all, so
    /// `@salvage/status` shows nothing and `@salvage/recover` refuses byte-identically
    /// to a wreck that does not exist.
    #[must_use]
    pub fn with_salvage_source(
        mut self,
        source: std::sync::Arc<dyn crate::salvage::SalvageSource>,
    ) -> Self {
        self.salvage = Some(source);
        self
    }

    /// Publish this crate's family handles into a composition-root cell.
    #[must_use]
    pub fn with_handle_cell(mut self, cell: InventoryHandleCell) -> Self {
        self.cell = Some(cell);
        self
    }

    /// Closed optional exact-input protocol; normal pooled quantity behavior
    /// and registration remain unchanged when absent.
    #[must_use]
    pub fn with_core_inputs(mut self, binding: crate::core_input::CoreInputBinding) -> Self {
        self.core_inputs = Some(binding);
        self
    }

    /// Doc 31 UD.4b: the closed bay part custody for the Industry bay refit;
    /// absent, no bay family is registered.
    #[must_use]
    pub fn with_bay_parts(mut self, binding: crate::bay_part::BayPartBinding) -> Self {
        self.bay_parts = Some(binding);
        self
    }

    /// Name the composed owners this crate delegates its typed families to
    /// (E7c2's cut-3 handoff: *"the cross-owner write — an `ActionTxn` is
    /// owner-stamped, so a `mush-industry` provider cannot write `inventory`'s
    /// families directly — cut 3 owns that bridge"*).
    ///
    /// The delegation is **this crate's own statement**, made at composition by
    /// the composition root that knows both crates, exactly as
    /// `EconomyModule::with_title_issuers` names its issuers. A grantee still
    /// touches quantity only through the exported verbs on
    /// [`InventoryFamilies`], which are the only place the arithmetic and
    /// `ReservationBook::checked_apply_resource` live: what the delegation
    /// widens is the **bundle**, never the gate.
    #[must_use]
    pub fn with_quantity_delegates<I, S>(mut self, delegates: I) -> Self
    where
        I: IntoIterator<Item = S>,
        S: Into<SmolStr>,
    {
        self.delegates = delegates.into_iter().map(Into::into).collect();
        self
    }
}

fn family_id(name: &str) -> Result<StateFamilyId, ModError> {
    StateFamilyId::new(name).map_err(|error| ModError::msg(error.to_string()))
}

fn canonical(name: &str) -> Result<CanonicalId, ModError> {
    CanonicalId::new(name).map_err(|error| ModError::msg(error.to_string()))
}

impl GameModule for InventoryModule {
    fn name(&self) -> &'static str {
        NS
    }

    fn register(&mut self, reg: &mut Registrar<'_>) -> Result<(), ModError> {
        // ---- E7c3 B1: the cross-owner write bridge cut 2 handed to cut 3 ----
        for grantee in &self.delegates {
            reg.delegate_state_families(grantee.as_str())?;
        }
        // ---- E7c2: B2 — the pool pair (OPEN 2) ----
        // Two families under one `OwnerId`, written in ONE bundle and never
        // separately. `inventory.pool` is K's own `BoundedScalar` (its
        // `Deserialize` re-runs `BoundedScalar::new`, so the wire re-checks every
        // bound); `inventory.book` is K's own descriptor and codec, so cut 2
        // defines no schema identity of its own for it.
        let pools = reg.state_family::<ReservationBookId, BoundedScalar, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_pools")?,
                canonical("reservation_book_id.v1")?,
                canonical("inventory.pool.v1")?,
                1,
                canonical("inventory.pool.decode_json.v1")?,
                canonical("inventory.pool.bounds.v1")?,
                canonical("inventory.pool.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &ReservationBookId| Ok(key.canonical_hash().to_hex()),
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &BoundedScalar| {
                if value.minimum() == 0 && value.maximum() == crate::record::MAX_POOL_QUANTITY {
                    Ok(())
                } else {
                    Err("a pool scalar is bounded 0..=MAX_POOL_QUANTITY".to_owned())
                }
            },
            |value: &BoundedScalar| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;
        let books = reg.state_family::<ReservationBookId, ReservationBook, _, _, _, _>(
            reservation_book_state_family_descriptor(family_id("inventory_books")?)
                .map_err(|error| ModError::msg(error.to_string()))?,
            ReservationBookStateCodec,
            ReservationBookStateCodec,
            ReservationBookStateCodec,
            ReservationBookStateCodec,
        )?;
        // ---- E7c2: B3 — lots and tranches (OPEN 3: no world object per lot) ----
        let lots = reg.state_family::<LotId, Lot, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_lots")?,
                canonical("inventory.lot_id.v1")?,
                canonical("inventory.lot.v1")?,
                1,
                canonical("inventory.lot.decode_json.v1")?,
                canonical("inventory.lot.invariants.v1")?,
                canonical("inventory.lot.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &LotId| Ok(format!("{:016x}", key.0)),
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            // The wire already re-ran every constructor invariant; this is the
            // descriptor's own second look, which is what makes a hand-edited
            // document fail at BOTH gates.
            |value: &Lot| {
                if value.quantity() == 0 {
                    Err("a lot holds a non-zero quantity".to_owned())
                } else {
                    Ok(())
                }
            },
            |value: &Lot| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;
        let tranches = reg.state_family::<TrancheId, PoolTranche, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_tranches")?,
                canonical("inventory.tranche_id.v1")?,
                canonical("inventory.tranche.v1")?,
                1,
                canonical("inventory.tranche.decode_json.v1")?,
                canonical("inventory.tranche.invariants.v1")?,
                canonical("inventory.tranche.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &TrancheId| Ok(format!("{:016x}", key.0)),
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &PoolTranche| {
                // E7c2 fold C2: a root records matter it absorbed, matter it
                // inherited from another endpoint's root, or both — never
                // neither.
                if value.absorbed().is_empty() && value.inherited().is_empty() {
                    Err("a tranche absorbed or inherited at least one root".to_owned())
                } else {
                    Ok(())
                }
            },
            |value: &PoolTranche| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;
        // ---- E7c2: OPEN 5 — the applied marker the facts answer from ----
        let applied = reg.state_family::<SmolStr, AppliedMarker, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_applied")?,
                canonical("inventory.marker_id.v1")?,
                canonical("inventory.applied.v1")?,
                1,
                canonical("inventory.applied.decode_json.v1")?,
                canonical("inventory.applied.invariants.v1")?,
                canonical("inventory.applied.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &SmolStr| {
                if key.is_empty() || key.len() > MAX_MARKER_ID_BYTES {
                    Err("an applied-marker id is 1..=96 bytes".to_owned())
                } else if key
                    .bytes()
                    .all(|byte| byte.is_ascii_lowercase() || byte.is_ascii_digit())
                {
                    Ok(key.to_string())
                } else {
                    Err("an applied-marker id is lowercase hex".to_owned())
                }
            },
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &AppliedMarker| {
                if value.quantity() == 0 {
                    Err("an applied marker names a non-zero quantity".to_owned())
                } else {
                    Ok(())
                }
            },
            |value: &AppliedMarker| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;

        // ---- E7c2 fold B8 — the per-endpoint census §7's bounds are counted on ----
        let endpoint_key = |key: &EndpointRef| {
            key.key_text()
                .map(|text| text.as_str().to_owned())
                .map_err(|error| error.to_string())
        };
        let census = reg.state_family::<EndpointRef, PoolCensus, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_census")?,
                canonical("inventory.endpoint_id.v1")?,
                canonical("inventory.census.v1")?,
                1,
                canonical("inventory.census.decode_json.v1")?,
                canonical("inventory.census.bounds.v1")?,
                canonical("inventory.census.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            endpoint_key,
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &PoolCensus| {
                if value.get() as usize > crate::record::MAX_POOLS_PER_ENDPOINT {
                    Err("an endpoint pools at most MAX_POOLS_PER_ENDPOINT commodities".to_owned())
                } else {
                    Ok(())
                }
            },
            |value: &PoolCensus| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;
        let lot_census = reg.state_family::<EndpointRef, LotCensus, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_lot_census")?,
                canonical("inventory.endpoint_id.v1")?,
                canonical("inventory.lot_census.v1")?,
                1,
                canonical("inventory.lot_census.decode_json.v1")?,
                canonical("inventory.lot_census.bounds.v1")?,
                canonical("inventory.lot_census.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            endpoint_key,
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &LotCensus| {
                if value.get() > crate::record::MAX_LOTS_PER_ENDPOINT {
                    Err("an endpoint holds at most MAX_LOTS_PER_ENDPOINT lots".to_owned())
                } else {
                    Ok(())
                }
            },
            |value: &LotCensus| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;
        // ---- Doc 39 cut IN.1 — the units held in lots, per endpoint and commodity ----
        // Keyed like `pools`: what a capacity reading adds for a good that never pools (a
        // part), written in the same bundle as the lot it counts.
        let lot_tally = reg.state_family::<ReservationBookId, u64, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_lot_tally")?,
                canonical("reservation_book_id.v1")?,
                canonical("inventory.lot_tally.v1")?,
                1,
                canonical("inventory.lot_tally.decode_json.v1")?,
                canonical("inventory.lot_tally.bounds.v1")?,
                canonical("inventory.lot_tally.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &ReservationBookId| Ok(key.canonical_hash().to_hex()),
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &u64| {
                if *value == 0 {
                    Err("a lot tally is removed at zero, never stored".to_owned())
                } else {
                    Ok(())
                }
            },
            |value: &u64| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;
        // ---- Doc 18 §9 risk 19, cut IC14 row 1 — the per-endpoint marker ring ----
        // Keyed like `census`: one ring per source endpoint, written in the
        // same bundle as the marker it records, so `inventory.applied` is
        // bounded per endpoint without retiring a marker any read or replay
        // could still need (E7c2 owner decision D1; `MarkerRing::push`).
        let marker_ring = reg.state_family::<EndpointRef, crate::record::MarkerRing, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_marker_ring")?,
                canonical("inventory.endpoint_id.v1")?,
                canonical("inventory.marker_ring.v1")?,
                1,
                canonical("inventory.marker_ring.decode_json.v1")?,
                canonical("inventory.marker_ring.invariants.v1")?,
                canonical("inventory.marker_ring.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            endpoint_key,
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |value: &crate::record::MarkerRing| {
                crate::record::MarkerRing::new(value.entries().to_vec())
                    .map(|_| ())
                    .map_err(|error| error.to_string())
            },
            |value: &crate::record::MarkerRing| {
                serde_json::to_value(value).map_err(|e| e.to_string())
            },
        )?;
        // ---- E7c2 fold B10 — the reservation → book index the guard reads ----
        let reservations = reg.state_family::<ReservationId, ReservationBookId, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_reservation_index")?,
                canonical("inventory.reservation_id.v1")?,
                canonical("inventory.reservation_index.v1")?,
                1,
                canonical("inventory.reservation_index.decode_json.v1")?,
                canonical("inventory.reservation_index.bounds.v1")?,
                canonical("inventory.reservation_index.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &ReservationId| Ok(key.0.to_hex()),
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            |_value: &ReservationBookId| Ok(()),
            |value: &ReservationBookId| serde_json::to_value(value).map_err(|e| e.to_string()),
        )?;

        // ---- Doc 39 cut IN.2 — one exact lot held for one holder ----
        let lot_holds = reg.state_family::<LotId, crate::lot_hold::LotHold, _, _, _, _>(
            StateFamilyDescriptor::new(
                family_id("inventory_lot_holds")?,
                canonical("inventory.lot_id.v1")?,
                canonical("inventory.lot_hold.v1")?,
                1,
                canonical("inventory.lot_hold.decode_json.v1")?,
                canonical("inventory.lot_hold.invariants.v1")?,
                canonical("inventory.lot_hold.json.v1")?,
            )
            .map_err(|error| ModError::msg(error.to_string()))?,
            |key: &LotId| Ok(format!("{:016x}", key.0)),
            |value: &Value| serde_json::from_value(value.clone()).map_err(|e| e.to_string()),
            crate::lot_hold::LotHold::validate,
            |value: &crate::lot_hold::LotHold| {
                serde_json::to_value(value).map_err(|e| e.to_string())
            },
        )?;

        let core_inputs = self
            .core_inputs
            .clone()
            .map(|binding| {
                crate::core_input::registration::register(
                    reg,
                    binding,
                    lots.clone(),
                    lot_census.clone(),
                    lot_holds.clone(),
                )
            })
            .transpose()?;
        let bay_parts = self
            .bay_parts
            .clone()
            .map(|binding| {
                crate::bay_part::register(
                    reg,
                    binding,
                    lots.clone(),
                    lot_census.clone(),
                    core_inputs.clone(),
                    lot_holds.clone(),
                )
            })
            .transpose()?;
        if let (Some(core), Some(bay)) = (&core_inputs, &bay_parts) {
            core.bind_bay_parts(bay.hold_check());
        }
        let families = InventoryFamilies {
            pools,
            books: books.clone(),
            lots,
            tranches,
            applied,
            census,
            lot_census,
            lot_tally,
            reservations: reservations.clone(),
            marker_ring,
            lot_holds,
            core_inputs,
            bay_parts,
            indivisible: self.indivisible.clone(),
        };

        // ---- E7c2: B4 — the first `Reservation` validator on the tree ----
        // `mush-sim`'s `register` is the pattern: state family handle →
        // validator → `authority_guard_validator(kind, ..)`. The registry is
        // keyed `(OwnerId, AuthorityGuardKind)` and the registrar stamps THIS
        // module's owner, so cut 4 registering the same kind under
        // `mush-industry`'s owner is legal by construction, not by luck.
        reg.authority_guard_validator(
            mush_core::AuthorityGuardKind::Reservation,
            ReservationGuardValidator::new(books, reservations),
        )?;

        // ---- E7c2: B5 — the prepared path ----
        crate::provider::register(
            reg,
            &families,
            self.salvage.as_ref(),
            self.capacity.as_ref(),
            self.move_policy.as_ref(),
        )?;

        reg.state(InventoryStore::default());
        // E7r2 P2: the composed wreck oracle, published read-only so `@salvage`'s
        // read and pre-check arms reach exactly the source `project_offer` gates on —
        // one internal view, two readers, and they cannot drift.
        reg.state(crate::salvage::SalvageHandle(self.salvage.clone()));
        // 08i answer 16: the exported verbs are the ONLY way a consumer touches
        // quantity, and a consumer that does not own the registration still
        // needs the handles they take. Publishing them in module state is that
        // seam — read-only capabilities, useless without an `ActionTxn` this
        // owner stamped, and the shape cut 3's extraction writes through.
        reg.state(InventoryHandles(families.clone()));
        let sweep_families = families.clone();
        reg.tick(
            SWEEP_TAG,
            TickCadence::Coarse(Duration::from_secs(SWEEP_PERIOD_SECS)),
            Arc::new(
                move |ctx: &mut ModuleCtx<'_>, _tag: &str, _scene: Option<mush_core::SceneId>| {
                    crate::store::reconcile_if_changed(ctx, &sweep_families);
                },
            ),
        )?;
        reg.subscribe(
            mush_core::WorldEventKind::ActionStateChanged,
            Arc::new(AppliedMarkerObserver {
                applied: families.applied.clone(),
            }),
        );

        // Doc 53c §3.2: which goods lie where, kept with each commit that touches them.
        reg.subscribe(
            mush_core::WorldEventKind::ActionStateChanged,
            Arc::new(crate::places::GoodsIndex {
                books: families.books.clone(),
                lots: families.lots.clone(),
                lot_holds: families.lot_holds.clone(),
                watch: self.lot_watch.clone(),
            }),
        );

        // ---- E7c2: B7 — commands ----
        crate::commands::register(reg, &families, self.move_policy.clone())?;
        if let Some(cell) = &self.cell {
            let _ = cell.set(families.clone());
        }
        self.families = Some(families);
        Ok(())
    }

    fn on_world_loaded(
        &mut self,
        ctx: &mut ModuleCtx<'_>,
        _data: ModuleBootData,
    ) -> Result<(), ModError> {
        // Cut 2 owns no conventional document, so `_data` is empty by design:
        // every family it writes is authoritative typed state the kernel has
        // already hydrated (strictly — a corrupt record refused this boot).
        // What is left is the cross-family pair check the kernel cannot make.
        let Some(families) = self.families.clone() else {
            return Err(ModError::msg("inventory: register did not run"));
        };
        crate::store::reconcile(ctx, &families);
        let (places, pools) = crate::places::build(ctx, &families);
        if let Some(store) = ctx.w.module_state_mut::<InventoryStore>() {
            store.places = places;
            store.pools = pools;
        }
        Ok(())
    }
}

/// RAM-only `ActionStateChanged` observer that mirrors newly committed
/// `inventory_applied` markers immediately and notifies `mush-economy` so
/// fact-gated contracts (such as merchant bid sales) settle on the next world
/// turn rather than waiting up to 60 s + 30 s for periodic sweeps.
///
/// Never queues persistence ops; `inventory.sweep` remains the recovery
/// backstop.
struct AppliedMarkerObserver {
    applied: mush_core::StateFamilyHandle<SmolStr, AppliedMarker>,
}

impl mush_core::WorldObserver for AppliedMarkerObserver {
    fn on_event(&self, ctx: &mut mush_core::Ctx<'_>, ev: &mush_core::WorldEvent) {
        let mush_core::WorldEvent::ActionStateChanged {
            owner,
            family,
            keys,
        } = ev
        else {
            return;
        };
        if owner.as_str() != NS || family.as_str() != "inventory_applied" {
            return;
        }
        if !ctx
            .w
            .module_state::<InventoryStore>()
            .is_some_and(InventoryStore::is_complete)
        {
            return;
        }
        let mut newly_mirrored: Vec<(SmolStr, SmolStr)> = Vec::new();
        for key in keys {
            let cloned = match ctx.action_state(&self.applied, key) {
                Ok(Some(marker)) => marker.clone(),
                _ => continue,
            };
            let kind = SmolStr::new(cloned.kind());
            if let Some(store) = ctx.w.module_state_mut::<InventoryStore>() {
                store.record_applied_marker(key.clone(), cloned);
                newly_mirrored.push((key.clone(), kind));
            }
        }
        for (key, kind) in newly_mirrored {
            mush_economy::notify_fact_changed(ctx, NS, kind.as_str(), key.as_str());
        }
    }
}
