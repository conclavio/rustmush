//! **Whom the standing offers name**, in RAM: the family is keyed by the core, and a list of one
//! player's offers would read all of it otherwise.
//!
//! The book may name a player whose offer is gone, so a reader always asks the record. It never
//! misses one: an offer is entered while it is being written, and all of them at the boot. An offer
//! that does not read stays under its names, and a boot that did not read them all is remembered.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use mush_core::{Ctx, ObjId, StateFamilyHandle, WorldEvent, WorldObserver};

use super::{OFFER_FAMILY, ResaleHost, ResaleOffer};
use crate::port_tick::Reads;

/// The players that each core's offer names, its seller and its buyer.
#[derive(Clone, Default)]
pub(super) struct OfferBook(Arc<Mutex<Pages>>);

#[derive(Default)]
struct Pages {
    named: BTreeMap<ObjId, BTreeSet<ObjId>>,
    /// The boot did not read every offer, so one that names a player may be missing here.
    is_dark: bool,
}

impl OfferBook {
    fn pages(&self) -> MutexGuard<'_, Pages> {
        self.0.lock().unwrap_or_else(PoisonError::into_inner)
    }

    /// Whether an offer may be missing from the book.
    pub(super) fn is_dark(&self) -> bool {
        self.pages().is_dark
    }

    /// The offer of `core` names `players`, beside those whom one that it replaces named.
    pub(super) fn note(&self, core: ObjId, players: [ObjId; 2]) {
        let mut pages = self.pages();
        pages.named.entry(core).or_default().extend(players);
    }

    /// The cores with an offer that may name `who`.
    pub(super) fn cores_of(&self, who: ObjId) -> Vec<ObjId> {
        let pages = self.pages();
        let naming = pages
            .named
            .iter()
            .filter(|(_, players)| players.contains(&who));
        naming.map(|(core, _)| *core).collect()
    }

    /// The offer of `core` names the players that were `read` and nobody else. Answers those whom it
    /// named before or names now. One that does not read stays under its names, and nobody is told.
    fn settle<E>(&self, core: ObjId, read: Result<Option<[ObjId; 2]>, E>) -> BTreeSet<ObjId> {
        let Ok(players) = read else {
            return BTreeSet::new();
        };
        let now: BTreeSet<ObjId> = players.into_iter().flatten().collect();
        let mut pages = self.pages();
        let before = if now.is_empty() {
            pages.named.remove(&core)
        } else {
            pages.named.insert(core, now.clone())
        };
        let mut told = before.unwrap_or_default();
        told.extend(now);
        told
    }

    /// Enter every standing offer: the boot's.
    pub(super) fn fill(&self, ctx: &impl Reads, offers: &StateFamilyHandle<ObjId, ResaleOffer>) {
        let whole = crate::port::census::scan(ctx, offers, |offer| {
            self.note(offer.core, [offer.seller, offer.buyer]);
        });
        if !whole {
            tracing::error!("tacsim: the core offers do not read at the boot");
            self.pages().is_dark = true;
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
            let read = ctx.action_state(&host.offers, &core);
            let names = read.map(|offer| offer.map(|offer| [offer.seller, offer.buyer]));
            for who in host.book.settle(core, names) {
                crate::port_industry_feed::core_shop_changed(ctx.w, who);
            }
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    /// tacsim with the offers' family and nothing else.
    struct Offers;

    impl mush_core::GameModule for Offers {
        fn name(&self) -> &'static str {
            crate::NS
        }
        fn register(
            &mut self,
            reg: &mut mush_core::Registrar<'_>,
        ) -> Result<(), mush_core::ModError> {
            let family = super::super::offer_family(reg)?;
            reg.state(family);
            Ok(())
        }
    }

    /// A boot that cannot read the offers says that some may be missing, and not that there are none.
    #[test]
    fn a_boot_that_does_not_read_the_offers_is_remembered() {
        let tw = mush_testkit::TestWorld::with_modules(vec![Box::new(Offers)]);
        let w = tw.world();
        let offers = w.module_state::<StateFamilyHandle<ObjId, ResaleOffer>>();
        let blind = mush_core::HookReadContext::without_typed_state(w, crate::NS);
        let book = OfferBook::default();
        assert!(!book.is_dark());
        book.fill(&blind, offers.expect("the family"));
        assert!(book.is_dark());
    }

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
        let told = book.settle(core, Ok::<_, ()>(Some([seller, second])));
        assert_eq!(told, BTreeSet::from([seller, first, second]));
        assert_eq!(book.cores_of(first), []);

        // It is not gone because it does not read.
        assert_eq!(book.settle(core, Err(())), BTreeSet::new());
        assert_eq!(book.cores_of(second), [core]);

        let told = book.settle(core, Ok::<_, ()>(None));
        assert_eq!(told, BTreeSet::from([seller, second]));
        assert_eq!(book.cores_of(seller), []);
    }
}
