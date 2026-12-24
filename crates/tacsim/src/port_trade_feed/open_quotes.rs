//! The `open_quotes` section of `port.trade`: quotes the reader can still accept.

use mush_core::{ObjId, World};
use mush_economy::{Amount, EconomicClock, EconomicDeadline, EconomyStore};
use mush_market::MarketStore;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::format_price;

fn deadline_lapsed(w: &World, deadline: EconomicDeadline) -> bool {
    match deadline.clock {
        EconomicClock::RealUtc => w.now() >= deadline.at,
        EconomicClock::WorldIc => w.world_ic_now().at >= deadline.at,
        EconomicClock::Manual => false,
        EconomicClock::Cadence(id) => w
            .module_state::<EconomyStore>()
            .and_then(|e| e.snapshot().cadence(id))
            .is_some_and(|c| i64::try_from(c.position).map_or(true, |pos| pos >= deadline.at)),
    }
}

pub(super) fn build_open_quotes_json(
    w: &World,
    market_store: &MarketStore,
    actor: ObjId,
) -> Vec<Value> {
    let buyer = PrincipalId::Object(actor);
    let mut out = Vec::new();
    for q in market_store.quotes_of_buyer(&buyer) {
        if q.contract.is_some() || q.settled.is_some() || deadline_lapsed(w, q.expires) {
            continue;
        }
        let Some(l) = market_store.listing(q.listing) else {
            continue;
        };
        if deadline_lapsed(w, l.expires)
            || l.revision != q.observed.listing
            || l.definition_version != q.observed.definition_version
            || l.quantity < q.quantity
            || mush_market::asset_state(w, l) != q.observed.state
        {
            continue;
        }
        if let (Some(src_id), Some(obs_rev)) = (&q.source, q.observed.source)
            && !market_store
                .source(*src_id)
                .is_some_and(|s| s.revision == obs_rev)
        {
            continue;
        }
        let summary = mush_market::summarize_listing(w, l);
        let total_minor = q
            .price
            .minor()
            .saturating_mul(i64::try_from(q.quantity).unwrap_or(i64::MAX));
        out.push(json!({
            "quote_id": q.id.0,
            "listing_id": q.listing.0,
            "good": q.catalog.code.as_str(),
            "market": q.market.as_str(),
            "quantity": q.quantity,
            "unit_price_minor": q.price.minor(),
            "total_minor": total_minor,
            "price_text": format_price(w, summary.instrument.as_ref(), q.price),
            "total_text": format_price(w, summary.instrument.as_ref(), Amount::from_minor(total_minor)),
            "expires_at": q.expires.at,
        }));
    }
    out
}
