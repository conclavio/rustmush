//! ---- E7r2: P2 — the `SalvageSource`, hosted at the composition root ----
//!
//! 10b §15.1 item 4. `mush_inventory::SalvageSource` is declared in `mush-inventory`
//! and implemented **here**, for the same reason `sim_routes::TacsimRouteCatalog` and
//! `industry_recipes` are: this is the one crate with edges to both halves. Whether a
//! carrier root is a recoverable wreck is `mush-sim`'s fact and where its cargo sits
//! is `mush-economy`'s, while the crate that must move the lot is `mush-inventory`,
//! whose edge set is exactly `{mush-core, mush-economy}` and is pinned by
//! `mush-inventory/tests/e7c2.rs`. **No `mush-inventory → mush-sim` edge appears**,
//! and that is the whole point of the seam.
//!
//! Read-only and bounded on records **visited**: a wreck is looked up by herself or by a vault
//! aboard her, never by a walk of every journey, with at most `MAX_SALVAGE_SUBTREE` objects of
//! her subtree and at most `MAX_SALVAGE_ENDPOINTS` endpoints reported — and the endpoint lookup is a **point
//! lookup** on the economy's own one-vault-per-backing index, never a walk of every
//! vault in the world.

use mush_core::{ObjId, World};
use mush_economy::{CustodyRef, EconomyStore};
use mush_inventory::{EndpointRef, MAX_SALVAGE_ENDPOINTS, SalvageSource, WreckReport};
use mush_sim::{JourneyBook, JourneyState, SpatialState};

/// The most objects of one wreck's spatial subtree the endpoint search visits.
///
/// Bounded on records **visited** (D-LBK-5). A hull with a larger subtree than this
/// reports the endpoints found inside the budget and no more; the honest consequence
/// is that a deeply-nested hold is not offered, never that a lot is silently lost —
/// the lot stays exactly where it is, and staff still reach it through `@inv/show`.
pub const MAX_SALVAGE_SUBTREE: usize = 256;

/// The one salvage oracle, handed to `InventoryModule::with_salvage_source` at
/// composition. Holds nothing: it reads the per-world `JourneyBook`, `SpatialState`
/// and `EconomyStore`.
#[derive(Clone, Copy, Debug, Default)]
pub struct SimSalvageSource;

/// The terminal loss states cut 6 records, and the only two a wreck can be in.
///
/// `Arrived` is not a loss and `Cruising`/`Promoted`/`Diverted` are still under way,
/// so neither is salvageable — a journey that is merely late must not become an
/// excuse to walk its cargo out.
fn is_wreck(state: &JourneyState) -> bool {
    matches!(state, JourneyState::Failed | JourneyState::Captured { .. })
}

/// **Whether `root`, whose journey stands at `state`, is lost now.** Staff can put her at a berth by hand
/// (`@spatial/place/domain`), which leaves her last journey as it was. She is back all the same. A pad on
/// a site is the field, where a wreck can lie.
fn is_lost(world: &World, root: ObjId, state: &JourneyState) -> bool {
    is_wreck(state) && crate::port::ship::hangar_port_of(world, root).is_none()
}

/// Every inventory endpoint that belongs to `root` — its own vault, plus any vault
/// backed by an object inside it.
fn endpoints_of(world: &World, root: ObjId) -> Vec<EndpointRef> {
    let Some(economy) = world.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let snapshot = economy.snapshot();
    let mut objects = vec![root];
    if let Some(spatial) = world.module_state::<SpatialState>() {
        for child in spatial.descendant_edges(root) {
            if objects.len() >= MAX_SALVAGE_SUBTREE {
                break;
            }
            objects.push(child);
        }
    }
    let mut out = Vec::new();
    for object in objects {
        // A point lookup on the economy's own one-vault-per-backing index, for both
        // backing shapes that name a world object. `CustodyRef::Registered` names
        // none and is therefore not a wreck's endpoint by construction.
        for backing in [
            CustodyRef::Container(object),
            CustodyRef::SpatialInterior(object),
        ] {
            if out.len() >= MAX_SALVAGE_ENDPOINTS {
                return out;
            }
            if let Some(vault) = snapshot.vault_by_backing(&backing) {
                out.push(EndpointRef(vault.id));
            }
        }
    }
    out
}

impl SalvageSource for SimSalvageSource {
    fn wreck_of(&self, world: &World, endpoint: EndpointRef) -> Option<ObjId> {
        let economy = world.module_state::<EconomyStore>()?;
        let place = economy.snapshot().vault(endpoint.vault())?;
        let place = place.backing.object()?;
        let spatial = world.module_state::<SpatialState>()?;
        let above = mush_sim::graph::ancestors(spatial, place).ok()?;
        let mut ships = std::iter::once(place).chain(above);
        ships.find(|ship| {
            let wreck = self.wreck(world, *ship);
            wreck.is_some_and(|wreck| wreck.endpoints().contains(&endpoint))
        })
    }

    fn wreck(&self, world: &World, root: ObjId) -> Option<WreckReport> {
        let book = world.module_state::<JourneyBook>()?;
        let journey = book.get(root)?;
        if !is_lost(world, root, journey.state()) {
            return None;
        }
        let captured_by = match journey.state() {
            JourneyState::Captured { by } => Some(*by),
            _ => None,
        };
        // Cut 6 quarantines a stopped root into `recovery_room`; that is where the
        // hull is and it is what `@salvage/status` renders. It is read from the live
        // `SpatialState` rather than from the default constant, because a world may
        // declare its own.
        let site = world
            .module_state::<SpatialState>()
            .map_or(mush_core::LIMBO, |spatial| spatial.recovery_room);
        WreckReport::new(root, captured_by, site, endpoints_of(world, root))
    }
}
