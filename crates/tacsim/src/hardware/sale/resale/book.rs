//! **Whom the standing offers name**, in RAM: the family is keyed by the core, and a list of one
//! player's offers would read all of it otherwise.
//!
//! The book may name a player whose offer is gone, so a reader always asks the record. It never
//! misses one: an offer is entered while it is being written, and all of them at the boot.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use mush_core::{Ctx, ObjId, WorldEvent, WorldObserver};

use super::{OFFER_FAMILY, ResaleHost, offer_of};

/// The players that each core's offer names, its seller and its buyer.
#[derive(Clone, Default)]
pub(super) struct OfferBook(Arc<Mutex<BTreeMap<ObjId, BTreeSet<ObjId>>>>);

impl OfferBook {
    fn named(&self) -> MutexGuard<'_, BTreeMap<ObjId, BTreeSet<ObjId>>> {
        self.0.lock().unwrap_or_else(PoisonError::into_inner)
    }

    /// The offer of `core` names `players`, beside those whom one that it replaces named.
    pub(super) fn note(&self, core: ObjId, players: [ObjId; 2]) {
        self.named().entry(core).or_default().extend(players);
    }

    /// The cores with an offer that may name `who`.
    pub(super) fn cores_of(&self, who: ObjId) -> Vec<ObjId> {
        let named = self.named();
        let naming = named.iter().filter(|(_, players)| players.contains(&who));
        naming.map(|(core, _)| *core).collect()
    }

    /// The offer of `core` names `players` now and nobody else. Answers those whom it named before
    /// or names now.
    fn settle(&self, core: ObjId, players: Option<[ObjId; 2]>) -> BTreeSet<ObjId> {
        let now: BTreeSet<ObjId> = players.into_iter().flatten().collect();
        let mut named = self.named();
        let before = if now.is_empty() {
            named.remove(&core)
        } else {
            named.insert(core, now.clone())
        };
        let mut told = before.unwrap_or_default();
        told.extend(now);
        told
    }
}

/// Enter every standing offer: the boot's.
pub(super) fn fill(ctx: &Ctx<'_>, host: &ResaleHost) {
    let mut cursor: Option<String> = None;
    loop {
        let page = match ctx.scan_action_state(&host.offers, cursor.as_deref(), 128) {
            Ok(page) => page,
            Err(error) => {
                tracing::error!(%error, "tacsim: the core offers do not read at the boot");
                return;
            }
        };
        for entry in page.entries() {
            let offer = entry.value();
            host.book.note(offer.core, [offer.seller, offer.buyer]);
        }
        cursor = page.next_after().map(ToString::to_string);
        if cursor.is_none() {
            return;
        }
    }
}

/// An offer was made, replaced, withdrawn or taken: those whom it named and those whom it names
/// are told that their core shop changed, and nobody else is.
pub(super) struct Observer;

impl WorldObserver for Observer {
    fn on_event(&self, ctx: &mut Ctx<'_>, event: &WorldEvent) {
        let WorldEvent::ActionStateChanged {
            owner,
            family,
            keys,
        } = event
        else {
            return;
        };
        if owner.as_str() != crate::NS || family.as_str() != OFFER_FAMILY {
            return;
        }
        let Some(host) = ResaleHost::of(ctx.w).cloned() else {
            return;
        };
        for core in keys.iter().filter_map(|key| key.parse().ok()).map(ObjId) {
            let names = offer_of(ctx, &host, core).map(|offer| [offer.seller, offer.buyer]);
            for who in host.book.settle(core, names) {
                crate::port_industry_feed::core_shop_changed(ctx.w, who);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// An offer that replaces another is told to the buyer of both, and the one who lost theirs is
    /// told no more of that core after it.
    #[test]
    fn those_an_offer_named_are_told_of_it_once_more() {
        let [seller, first, second] = [1, 2, 3].map(ObjId);
        let core = ObjId(50);
        let book = OfferBook::default();
        book.note(core, [seller, first]);
        assert_eq!(book.cores_of(first), [core]);
        assert_eq!(book.cores_of(second), []);

        book.note(core, [seller, second]);
        let told = book.settle(core, Some([seller, second]));
        assert_eq!(told, BTreeSet::from([seller, first, second]));
        assert_eq!(book.cores_of(first), []);

        let told = book.settle(core, None);
        assert_eq!(told, BTreeSet::from([seller, second]));
        assert_eq!(book.cores_of(seller), []);
    }
}
