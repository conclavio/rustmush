//! Doc 18 cut IC7 — the `market.*` fact provider (L10).
//!
//! D-E7-30 gives each crate exactly one namespace and `EconomyModule::with_facts`
//! **panics** on a duplicate; the market had none until a Draw sale needed one, so this
//! is the sixth, `market`, with one kind, [`FACT_LOT_DRAWN`]. `mush_sim`'s
//! `sim.station.served` is the precedent: an applied marker written in the
//! authoritative bundle, a RAM mirror, and a provider that answers from the mirror.
//!
//! **Answered from the mirror of a durable receipt, never from a status.** The Draw
//! writes its `market_lot_draws` receipt inside its own bundle, so a Draw that did not
//! commit leaves none; the market sweep's mirror arm (`boot::reconcile_draws`) is the
//! only writer of `Quote::drawn_at`, and this answers only from that. The fact is
//! therefore **behind** the receipt by at most the mirror's rotation and never ahead —
//! the inventory mirror's rule (`mush-inventory/src/facts.rs`) — because
//! `FactProvider::resolve` receives `&World` and typed state lives on the engine.
//!
//! **Who can see the id, truthfully (F8).** The id is `"{quote}/{accepted_at}"`, where
//! `accepted_at` is the real `World::now()` second the deal came into force. A purchase
//! contract is `Parties`-visible and `@contract/show` renders a fact condition as
//! `the fact market/market.lot.drawn/<id>`, so the contract's own parties read it; a
//! third party cannot derive it without the accept instant. Naming the fact in a
//! contract of one's own gains nothing either: it answers only from the receipt mirror,
//! i.e. only once the market itself has seen those goods move.

use mush_core::World;
use mush_economy::{FactProvider, FactState};
use mush_org::PrincipalId;

use crate::ids::QuoteId;
use crate::record::{FACT_LOT_DRAWN, PaidKind};
use crate::store::{MarketStore, NS};

/// The one `market.*` provider this crate registers (doc 18 cut IC7). The game's root
/// wires it into `EconomyModule::with_facts` in cut IC8; a composition with Draw listings
/// and without it refuses every Draw sale before money moves.
#[derive(Clone, Copy, Debug, Default)]
pub struct MarketFactProvider;

impl FactProvider for MarketFactProvider {
    fn provider(&self) -> &str {
        NS
    }

    fn resolve(&self, w: &World, kind: &str, id: &str, revision: Option<u64>) -> Option<FactState> {
        if kind == crate::record::FACT_ASSET_STATE {
            return asset_state(w, id, revision);
        }
        // A receipt is written once and never amended, so any named revision other
        // than 1 is a reference to a world this crate never had.
        if kind != FACT_LOT_DRAWN || revision.is_some_and(|revision| revision != 1) {
            return None;
        }
        let mut parts = id.split('/');
        let (Some(quote), Some(accepted_at), None) = (parts.next(), parts.next(), parts.next())
        else {
            return None;
        };
        let quote = QuoteId(quote.parse::<u64>().ok()?);
        let accepted_at = accepted_at.parse::<i64>().ok()?;
        let store = w.module_state::<MarketStore>()?;
        let q = store.quote(quote)?;
        let lot = q.lot.as_ref()?;
        // Doc 48e (exchange G2): a hold-backed sale's Consume writes the same receipt.
        if !matches!(lot.kind, PaidKind::Draw | PaidKind::Hold) || lot.accepted_at != accepted_at {
            return None;
        }
        let at = q
            .drawn_at
            .or_else(|| q.contract.and_then(|c| store.drawn_mirror.get(&c).copied()))?;
        let actor = match q.buyer {
            PrincipalId::Object(buyer) => Some(buyer),
            PrincipalId::Organization(_) | PrincipalId::System(_) => None,
        };
        Some(FactState {
            satisfied: true,
            actor,
            // Real seconds: when the market's mirror learned of the move, behind the
            // Draw itself by at most the mirror lag.
            at,
        })
    }
}

/// **`market.asset.state`** (doc 48 cut EX.2, Q-48-52): `"{object}/{digest}"` is satisfied
/// while the composition's asset-sale seam reads `object`'s state at `digest`, and stands
/// unsatisfied once it drifts, so a sale pinned to it never settles on another state and
/// refunds at its window. Unknown (`None`) for a malformed id, a named revision, or no seam.
fn asset_state(w: &World, id: &str, revision: Option<u64>) -> Option<FactState> {
    if revision.is_some() {
        return None;
    }
    let (object, digest) = id.split_once('/')?;
    let object = mush_core::ObjId(object.parse::<u32>().ok()?);
    let digest = digest.parse::<u64>().ok()?;
    let now = crate::module::asset_sale(w)?.state_digest(w, object);
    Some(FactState {
        satisfied: now == Some(digest),
        actor: None,
        // Not known: the state has stood since before the sale, at no moment the seam keeps.
        at: 0,
    })
}

#[cfg(test)]
mod tests {
    //! Doc 18 cut IC10 (an IC7 residual): the id parsing and revision arms.

    use super::*;

    fn draw_quote(drawn_at: Option<i64>) -> crate::record::Quote {
        serde_json::from_value(serde_json::json!({
            "id": 7, "listing": 1, "buyer": { "Object": 5 }, "seller": { "Organization": 1 },
            "catalog": { "ruleset": "tacsim", "code": "metals" }, "market": "ceres",
            "price": 10, "quantity": 2, "activated": true,
            "observed": { "definition_version": 1, "listing": 1, "artefact": null },
            "expires": { "clock": "RealUtc", "at": 10_000 }, "contract": 3,
            "lot": { "kind": "draw", "source": 11, "destination": 12, "commodity": "metals",
                     "grade": 0, "accepted_at": 100, "draw_by": 3_100 },
            "drawn_at": drawn_at, "revision": 2,
        }))
        .expect("a draw quote loads")
    }

    fn world(drawn_at: Option<i64>) -> World {
        let mut w = World::new_minimal();
        let mut store = MarketStore::default();
        let q = draw_quote(drawn_at);
        store.quotes.insert(q.id, q);
        store.reindex();
        w.module_state_insert(store);
        w
    }

    #[test]
    fn ic10_the_drawn_fact_refuses_a_malformed_id_and_a_later_revision() {
        let w = world(Some(150));
        let provider = MarketFactProvider;
        for bad in ["x/1", "1", "1/x", "7/100/1", "7/", "/100", ""] {
            assert!(
                provider.resolve(&w, FACT_LOT_DRAWN, bad, None).is_none(),
                "{bad:?} must answer nothing"
            );
        }
        assert!(
            provider
                .resolve(&w, FACT_LOT_DRAWN, "7/100", Some(2))
                .is_none()
        );
        // The wrong accept instant names another deal.
        assert!(
            provider
                .resolve(&w, FACT_LOT_DRAWN, "7/101", None)
                .is_none()
        );
        // Another kind is never answered.
        assert!(
            provider
                .resolve(&w, "market.lot.other", "7/100", None)
                .is_none()
        );
    }

    /// Doc 48 cut EX.2: a seam that knows one object, #9, at a digest the test moves.
    #[derive(Debug)]
    struct Pinned(std::sync::atomic::AtomicU64);

    impl crate::module::AssetSale for Pinned {
        fn admit(
            &self,
            _: &mush_core::Ctx<'_>,
            _: mush_core::ObjId,
            _: &PrincipalId,
        ) -> Option<Result<mush_economy::CatalogRef, String>> {
            None
        }
        fn state_digest(&self, _: &World, object: mush_core::ObjId) -> Option<u64> {
            (object == mush_core::ObjId(9))
                .then(|| self.0.load(std::sync::atomic::Ordering::SeqCst))
        }
    }

    /// **The asset-state fact holds while the state does** (doc 48 cut EX.2, Q-48-52): true at
    /// the pinned digest, false once it drifts or for an object the seam no longer knows (a
    /// sale pinned to it never settles), and unknown for a malformed id, a named revision, or
    /// a world with no seam.
    #[test]
    fn ex2_the_asset_state_fact_holds_while_the_state_does() {
        use std::sync::Arc;
        use std::sync::atomic::{AtomicU64, Ordering};
        let pinned = Arc::new(Pinned(AtomicU64::new(41)));
        let mut w = World::new_minimal();
        let mut store = MarketStore::default();
        store.tables.asset_sale = Some(pinned.clone());
        w.module_state_insert(store);
        let provider = MarketFactProvider;
        let fact = crate::trade::asset_state_fact(mush_core::ObjId(9), 41);
        assert_eq!(fact.provider.as_str(), NS);
        assert_eq!(fact.kind.as_str(), crate::record::FACT_ASSET_STATE);
        assert_eq!(fact.id.as_str(), "9/41");
        assert_eq!(fact.revision, None);
        let answer = |w: &World, id: &str, revision: Option<u64>| {
            provider.resolve(w, crate::record::FACT_ASSET_STATE, id, revision)
        };
        assert!(
            answer(&w, "9/41", None).is_some_and(|f| f.satisfied),
            "as pinned"
        );
        pinned.0.store(42, Ordering::SeqCst);
        assert!(
            answer(&w, "9/41", None).is_some_and(|f| !f.satisfied),
            "drifted"
        );
        assert!(
            answer(&w, "9/42", None).is_some_and(|f| f.satisfied),
            "the new state"
        );
        assert!(
            answer(&w, "8/42", None).is_some_and(|f| !f.satisfied),
            "unknown object"
        );
        for bad in ["9", "x/42", "9/x", "9/42/1", "", "/42"] {
            assert!(
                answer(&w, bad, None).is_none(),
                "{bad:?} must answer nothing"
            );
        }
        assert!(answer(&w, "9/42", Some(1)).is_none(), "a named revision");
        let mut bare = World::new_minimal();
        let store = MarketStore::default();
        bare.module_state_insert(store);
        assert!(answer(&bare, "9/42", None).is_none(), "no seam");
    }

    #[test]
    fn ic10_the_drawn_fact_answers_from_drawn_at_only() {
        let provider = MarketFactProvider;
        let w = world(Some(150));
        for revision in [None, Some(1)] {
            let state = provider
                .resolve(&w, FACT_LOT_DRAWN, "7/100", revision)
                .expect("a mirrored draw answers");
            assert!(state.satisfied);
            assert_eq!(state.at, 150);
            assert_eq!(state.actor, Some(mush_core::ObjId(5)));
        }
        // Not yet mirrored: unknown, which is unsatisfied.
        let w = world(None);
        assert!(
            provider
                .resolve(&w, FACT_LOT_DRAWN, "7/100", None)
                .is_none()
        );
    }
}
