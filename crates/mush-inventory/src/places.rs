//! **Which lots lie where** (doc 53c §3.2): `inventory.lots` by endpoint.
//!
//! The family is keyed by lot and holds every lot in the game, so what lies in one hold used to be
//! a walk of them all. [`InventoryStore`] keeps this index in RAM. A boot builds it from the family,
//! and from then on each commit announces the lots it touched ([`WorldEvent::ActionStateChanged`]).
//! The sweep leaves it alone: a walk of every lot each minute is what the index is there to save.
//!
//! The index can be behind: a commit is live before it is announced, and a goods move must never
//! lose a lot. So a reader takes what the index says only when it is as many lots as the endpoint's
//! own census counts and each of them says itself that it lies there. Else it walks.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_core::action_state::{ModuleActionStateReadError, StateFamilyId};
use mush_core::module::WorldObserver;
use mush_core::{CanonicalHash, Ctx, ReservationBookId, StateFamilyHandle, World, WorldEvent};

use crate::lot_hold::LotHold;
use crate::pool::InventoryFamilies;
use crate::reads::Reads;
use crate::record::{EndpointRef, Lot, LotId};
use crate::store::{BOOT_SCAN_PAGE, InventoryStore, endpoint_of, parse_endpoint_text};

/// Every lot by the endpoint it lies in.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub(crate) struct LotPlaces {
    at: BTreeMap<EndpointRef, BTreeSet<LotId>>,
    of: BTreeMap<LotId, EndpointRef>,
}

impl LotPlaces {
    /// `lot` lies at `place` now, or is gone. Where it lay before is given back.
    pub(crate) fn note(&mut self, lot: LotId, place: Option<EndpointRef>) -> Option<EndpointRef> {
        let old = self.of.remove(&lot);
        if let Some(old) = old
            && let Some(lots) = self.at.get_mut(&old)
        {
            lots.remove(&lot);
            if lots.is_empty() {
                self.at.remove(&old);
            }
        }
        if let Some(place) = place {
            self.of.insert(lot, place);
            self.at.entry(place).or_default().insert(lot);
        }
        old
    }

    /// The index of the whole family. A family that does not read gives an index that is behind.
    pub(crate) fn build(ctx: &Ctx<'_>, families: &InventoryFamilies) -> Self {
        let mut places = Self::default();
        let read = walk(ctx, families, |lot| {
            places.note(lot.id(), Some(lot.endpoint()));
        });
        if let Err(error) = read {
            tracing::error!(%error, "inventory: the lots do not read; their index is not whole");
        }
        places
    }
}

/// Every lot in the game, handed to `each` in lot order.
fn walk<'a>(
    ctx: &'a impl Reads,
    families: &InventoryFamilies,
    mut each: impl FnMut(&'a Lot),
) -> Result<(), ModuleActionStateReadError> {
    let mut after = None;
    loop {
        let page = ctx.page(&families.lots, after.as_deref(), BOOT_SCAN_PAGE)?;
        for entry in page.entries() {
            each(entry.value());
        }
        after = page.next_after().cloned();
        if after.is_none() {
            return Ok(());
        }
    }
}

/// **Who is told that the lots in a vault are not what they were** (doc 53c §4): one came, went, was
/// split or merged, or began or ceased to be held. The index tells it once for each vault that a
/// commit touched. Composition-frozen ([`crate::InventoryModule::with_lot_watch`]); unwired, nobody
/// is told.
pub trait LotWatch: Send + Sync + std::fmt::Debug {
    /// The lots at `endpoint` changed. It may write RAM only, as every observer of a commit.
    fn lots_changed(&self, w: &mut World, endpoint: EndpointRef);
}

/// Keeps [`LotPlaces`] with each commit that touches a lot, and tells the [`LotWatch`]. It writes RAM
/// only: an observer of this event must not persist.
pub(crate) struct LotIndex {
    pub(crate) lots: StateFamilyHandle<LotId, Lot>,
    pub(crate) lot_holds: StateFamilyHandle<LotId, LotHold>,
    pub(crate) watch: Option<Arc<dyn LotWatch>>,
}

impl WorldObserver for LotIndex {
    fn on_event(&self, ctx: &mut Ctx<'_>, ev: &WorldEvent) {
        let WorldEvent::ActionStateChanged {
            owner,
            family,
            keys,
        } = ev
        else {
            return;
        };
        let of_lots = family == self.lots.descriptor().id();
        let of_holds = family == self.lot_holds.descriptor().id();
        if owner != self.lots.owner() || !(of_lots || of_holds) {
            return;
        }
        let mut touched = BTreeSet::new();
        for key in keys {
            let Ok(id) = u64::from_str_radix(key, 16) else {
                continue;
            };
            let lot = LotId(id);
            if of_holds {
                let store = ctx.w.module_state::<InventoryStore>();
                touched.extend(store.and_then(|store| store.places.of.get(&lot)));
                continue;
            }
            let place = match ctx.action_state(&self.lots, &lot) {
                Ok(record) => record.map(Lot::endpoint),
                Err(_) => continue,
            };
            if let Some(store) = ctx.w.module_state_mut::<InventoryStore>() {
                touched.extend(store.places.note(lot, place));
                touched.extend(place);
            }
        }
        if let Some(watch) = &self.watch {
            for endpoint in touched {
                watch.lots_changed(ctx.w, endpoint);
            }
        }
    }
}

/// **The places whose goods a commit changed**, read from its announcement
/// ([`WorldEvent::ActionStateChanged`], one for each family that it touched), for a module that shows
/// what lies somewhere. It is empty for every other event.
///
/// The key of a pool is a hash, and no place can be read back from it. The pool's book has the same
/// key and says whose it is, and every verb that writes one writes both. A lot says where it lies,
/// and the census of a place is written whenever a lot comes there or goes.
#[must_use]
pub fn changed_places(
    ctx: &Ctx<'_>,
    families: &InventoryFamilies,
    ev: &WorldEvent,
) -> BTreeSet<EndpointRef> {
    let WorldEvent::ActionStateChanged {
        owner,
        family,
        keys,
    } = ev
    else {
        return BTreeSet::new();
    };
    if owner != families.books.owner() {
        return BTreeSet::new();
    }
    keys.iter()
        .filter_map(|key| place_of(ctx, families, family, key))
        .collect()
}

/// The place of the record of `family` under `key`.
fn place_of(
    ctx: &Ctx<'_>,
    families: &InventoryFamilies,
    family: &StateFamilyId,
    key: &str,
) -> Option<EndpointRef> {
    if family == families.books.descriptor().id() {
        let id = ReservationBookId(CanonicalHash::from_hex(key).ok()?);
        let book = ctx.action_state(&families.books, &id).ok()??;
        return endpoint_of(book.resource().subject.clone());
    }
    if family == families.lots.descriptor().id() {
        let id = LotId(u64::from_str_radix(key, 16).ok()?);
        let lot = ctx.action_state(&families.lots, &id).ok()??;
        return Some(lot.endpoint());
    }
    (family == families.lot_census.descriptor().id())
        .then(|| parse_endpoint_text(key))
        .flatten()
}

/// **The lots at `endpoint`, in lot order, by the index**, for a reader that has no [`Ctx`].
/// `count` is the endpoint's own count of them (`inventory.lot_census`, which each lot verb writes
/// with the lot), and `get` reads one lot. `None` when the index is behind: only a walk of the
/// family tells then.
///
/// # Errors
///
/// A lot does not read.
pub fn indexed_lots_at<'a, E>(
    w: &World,
    endpoint: EndpointRef,
    count: u32,
    mut get: impl FnMut(LotId) -> Result<Option<&'a Lot>, E>,
) -> Result<Option<Vec<&'a Lot>>, E> {
    let ids = w
        .module_state::<InventoryStore>()
        .and_then(|store| store.places.at.get(&endpoint));
    if ids.map_or(0, BTreeSet::len) != count as usize {
        return Ok(None);
    }
    let mut lots = Vec::new();
    for id in ids.into_iter().flatten() {
        match get(*id)? {
            Some(lot) if lot.endpoint() == endpoint => lots.push(lot),
            _ => return Ok(None),
        }
    }
    Ok(Some(lots))
}

/// **The lots at `endpoint`, in lot order.**
///
/// # Errors
///
/// The endpoint's count or a lot does not read.
pub fn lots_at<'a>(
    ctx: &'a impl Reads,
    families: &InventoryFamilies,
    endpoint: EndpointRef,
) -> Result<Vec<&'a Lot>, ModuleActionStateReadError> {
    let count = ctx.record(&families.lot_census, &endpoint)?;
    let count = count.map_or(0, |census| census.get());
    let get = |id| ctx.record(&families.lots, &id);
    if let Some(lots) = indexed_lots_at(ctx.world(), endpoint, count, get)? {
        return Ok(lots);
    }
    let mut lots = Vec::new();
    walk(ctx, families, |lot| {
        if lot.endpoint() == endpoint {
            lots.push(lot);
        }
    })?;
    Ok(lots)
}
