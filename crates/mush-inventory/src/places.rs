//! **Which goods lie where** (doc 53c §3.2): `inventory.lots` and the pools by endpoint.
//!
//! The family is keyed by lot and holds every lot in the game, so what lies in one hold used to be
//! a walk of them all. [`InventoryStore`] keeps this index in RAM. A boot builds it from the family,
//! and from then on each commit announces the lots it touched ([`WorldEvent::ActionStateChanged`]).
//! The sweep leaves it alone: a walk of every lot each minute is what the index is there to save.
//!
//! The index can be behind: a commit is live before it is announced, and a goods move must never
//! lose a lot. So a reader takes what the index says only when it is as many lots as the endpoint's
//! own census counts and each of them says itself that it lies there. Else it walks.
//!
//! A pool's key is a hash, and only its book says where it is, so the pools have the same index (doc
//! 53c §3.19). A pool that was made once stays where it is for good, empty or not.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_core::action_state::{ModuleActionStateReadError, StateFamilyId, StateFamilyPage};
use mush_core::module::WorldObserver;
use mush_core::{
    CanonicalHash, Ctx, HookReadContext, ReservationBook, ReservationBookId, StateFamilyHandle,
    World, WorldEvent,
};
use smol_str::SmolStr;

use crate::lot_hold::LotHold;
use crate::pool::InventoryFamilies;
use crate::reads::Reads;
use crate::record::{EndpointRef, Lot, LotId};
use crate::store::{BOOT_SCAN_PAGE, InventoryStore, endpoint_of, parse_endpoint_text};

/// Every lot, or every pool by the key of its book, by the endpoint it lies in.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(crate) struct Places<K> {
    at: BTreeMap<EndpointRef, BTreeSet<K>>,
    of: BTreeMap<K, EndpointRef>,
}

impl<K> Default for Places<K> {
    fn default() -> Self {
        let (at, of) = (BTreeMap::new(), BTreeMap::new());
        Self { at, of }
    }
}

impl<K: Copy + Ord> Places<K> {
    /// `id` lies at `place` now, or is gone. Where it lay before is given back.
    pub(crate) fn note(&mut self, id: K, place: Option<EndpointRef>) -> Option<EndpointRef> {
        let old = self.of.remove(&id);
        if let Some(old) = old
            && let Some(ids) = self.at.get_mut(&old)
        {
            ids.remove(&id);
            if ids.is_empty() {
                self.at.remove(&old);
            }
        }
        if let Some(place) = place {
            self.of.insert(id, place);
            self.at.entry(place).or_default().insert(id);
        }
        old
    }

    /// Those that lie at `place`, when they are as many as its own `count` says. `None` when the
    /// index is behind.
    fn whole_at(&self, place: EndpointRef, count: u32) -> Option<Vec<K>> {
        let ids: Vec<K> = self.at.get(&place).into_iter().flatten().copied().collect();
        (ids.len() == count as usize).then_some(ids)
    }
}

/// The indexes of both families. A family that does not read gives an index that is behind.
pub(crate) fn build(
    ctx: &Ctx<'_>,
    families: &InventoryFamilies,
) -> (Places<LotId>, Places<ReservationBookId>) {
    let (mut lots, mut pools) = (Places::default(), Places::default());
    let page = |after: Option<&str>| ctx.scan_action_state(&families.lots, after, BOOT_SCAN_PAGE);
    let read = walk(page, |_, lot| {
        lots.note(lot.id(), Some(lot.endpoint()));
    });
    let page = |after: Option<&str>| ctx.scan_action_state(&families.books, after, BOOT_SCAN_PAGE);
    let read = read.and(walk(page, |key, book| {
        if let Some(id) = book_id(key) {
            pools.note(id, endpoint_of(book.resource().subject.clone()));
        }
    }));
    if let Err(error) = read {
        tracing::error!(%error, "inventory: the goods do not read; their index is not whole");
    }
    (lots, pools)
}

/// The book whose encoded key `key` is.
fn book_id(key: &str) -> Option<ReservationBookId> {
    CanonicalHash::from_hex(key).ok().map(ReservationBookId)
}

/// Every record of a family, by `page`, handed to `each` in order with its key.
fn walk<'a, V: 'a>(
    page: impl Fn(Option<&str>) -> Result<StateFamilyPage<'a, V>, ModuleActionStateReadError>,
    mut each: impl FnMut(&str, &'a V),
) -> Result<(), ModuleActionStateReadError> {
    let mut after = None::<SmolStr>;
    loop {
        let page = page(after.as_deref())?;
        for entry in page.entries() {
            each(entry.encoded_key(), entry.value());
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

/// Keeps [`Places`] with each commit that touches a lot or a pool, and tells the [`LotWatch`] of the
/// lots. It writes RAM only: an observer of this event must not persist.
pub(crate) struct GoodsIndex {
    pub(crate) books: StateFamilyHandle<ReservationBookId, ReservationBook>,
    pub(crate) lots: StateFamilyHandle<LotId, Lot>,
    pub(crate) lot_holds: StateFamilyHandle<LotId, LotHold>,
    pub(crate) watch: Option<Arc<dyn LotWatch>>,
}

impl WorldObserver for GoodsIndex {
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
        if owner != self.lots.owner() {
            return;
        }
        if family == self.books.descriptor().id() {
            for id in keys.iter().filter_map(|key| book_id(key)) {
                let Ok(book) = ctx.action_state(&self.books, &id) else {
                    continue;
                };
                let place = book.and_then(|book| endpoint_of(book.resource().subject.clone()));
                if let Some(store) = ctx.w.module_state_mut::<InventoryStore>() {
                    store.pools.note(id, place);
                }
            }
            return;
        }
        if !(of_lots || of_holds) {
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
        let book = ctx.action_state(&families.books, &book_id(key)?).ok()??;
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
    let index = w
        .module_state::<InventoryStore>()
        .map(|store| &store.places);
    let Some(ids) = index.and_then(|lots| lots.whole_at(endpoint, count)) else {
        return Ok(None);
    };
    let mut lots = Vec::new();
    for id in ids {
        match get(id)? {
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
    let page = |after: Option<&str>| ctx.page(&families.lots, after, BOOT_SCAN_PAGE);
    walk(page, |_, lot| {
        if lot.endpoint() == endpoint {
            lots.push(lot);
        }
    })?;
    Ok(lots)
}

/// **The keys of the pools at `endpoint`**, the empty ones too, by the index, and by a walk of every
/// book only when the index is behind the endpoint's own count of them.
pub(crate) fn pools_at(
    read: &HookReadContext<'_>,
    families: &InventoryFamilies,
    endpoint: EndpointRef,
) -> Result<Vec<ReservationBookId>, ModuleActionStateReadError> {
    let count = read.action_state(&families.census, &endpoint)?;
    let count = count.map_or(0, |census| census.get());
    let store = read.world().module_state::<InventoryStore>();
    if let Some(pools) = store.and_then(|store| store.pools.whole_at(endpoint, count)) {
        return Ok(pools);
    }
    let mut pools = Vec::new();
    let page = |after: Option<&str>| read.scan_action_state(&families.books, after, BOOT_SCAN_PAGE);
    walk(page, |key, book| {
        if endpoint_of(book.resource().subject.clone()) == Some(endpoint) {
            pools.extend(book_id(key));
        }
    })?;
    Ok(pools)
}
