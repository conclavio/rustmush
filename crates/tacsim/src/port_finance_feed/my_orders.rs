//! The `my_orders` section of `port.finance`: what the reader buys on the exchange, from the quote to
//! the goods.

use std::cmp::Reverse;

use mush_core::{ObjId, World};
use mush_market::{MarketStore, Quote};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::good_label;
use crate::port_feed_wire::{capped, merged, port_of_venue_word};
use crate::port_trade_feed::format_price;
use crate::store::TacsimStore;

/// Maximum orders included in one frame.
const MAX_ORDERS: usize = 48;

/// Where an order stands: a quote to take up, one that is taken up and paid for, and one whose goods
/// have come. `None` for a quote whose terms no longer stand, because nothing can come of it.
fn order_state(w: &World, q: &Quote) -> Option<&'static str> {
    if q.settled.is_some() {
        Some("settled")
    } else if q.contract.is_some() {
        Some("paid")
    } else {
        mush_market::terms_stand(w, q).then_some("open")
    }
}

/// The quotes that `buyer` can still take up.
pub(crate) fn open_quotes(w: &World, buyer: ObjId) -> Vec<&Quote> {
    let me = PrincipalId::Object(buyer);
    w.module_state::<MarketStore>()
        .into_iter()
        .flat_map(|market| market.quotes_of_buyer(&me))
        .filter(|q| order_state(w, q) == Some("open"))
        .collect()
}

/// The orders of `+market/orders`: those that are not settled first, then the newest.
pub(super) fn build_my_orders_json(w: &World, store: &TacsimStore, actor: ObjId) -> Value {
    let me = PrincipalId::Object(actor);
    let mut seen: Vec<(&Quote, &'static str)> = w
        .module_state::<MarketStore>()
        .into_iter()
        .flat_map(|market| market.quotes_of_buyer(&me))
        .filter_map(|q| Some((q, order_state(w, q)?)))
        .collect();
    seen.sort_by_key(|(q, _)| (q.settled.is_some(), Reverse(q.id)));
    capped(seen, MAX_ORDERS, |(q, state)| {
        let code = q.catalog.code.as_str();
        let order = json!({
            "id": q.id.0,
            "listing_id": q.listing.0,
            "state": state,
            "contract_id": q.contract.map(|id| id.0),
            "good": code,
            "good_label": good_label(store, code),
            "quantity": q.quantity,
            "unit_price_minor": q.price.minor(),
            "price_text": format_price(w, None, q.price),
            "total_minor": q.total().minor(),
            "total_text": format_price(w, None, q.total()),
            "expires_utc": q.contract.is_none().then_some(q.expires.at),
            "settled_utc": q.settled.map(|settled| settled.at),
        });
        merged(order, port_of_venue_word(w, Some(q.market.as_str())))
    })
}
