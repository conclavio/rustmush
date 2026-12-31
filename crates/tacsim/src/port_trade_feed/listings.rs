//! The `listings` section of `port.trade`: a page of what the reader may trade. The goods of a shop
//! with a list of its own ([`crate::port::shops::Shop::own_list`]) come beside the page and do not
//! fill it, so the rest of the port stands on the page where it stood without them.

use mush_core::{ObjId, World};
use mush_market::{
    Listing, ListingId, MARKET_PAGE, MARKET_PAGE_MAX, MarketFilter, MarketStore, Supply,
};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::format_price;
use crate::port::def::PortDef;
use crate::port::shops::shop_of;
use crate::store::TacsimStore;

/// **Who posted `listing`**: a `house` of the port, an `organization` or a `person`. A quest counts no trade
/// with a person.
pub(crate) fn party_of(listing: &Listing) -> &'static str {
    match listing.seller {
        PrincipalId::Object(_) => "person",
        _ if listing.is_personal() => "organization",
        _ => "house",
    }
}

/// One page of what `actor` may trade at `venue`, whose port is `def`, and where the next page starts.
pub(super) fn build_listings_json(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    venue: Option<&mush_market::MarketId>,
    def: Option<&PortDef>,
    after: Option<u64>,
) -> (Vec<Value>, Option<u64>) {
    let Some((market_store, venue)) = w.module_state::<MarketStore>().zip(venue) else {
        return (Vec::new(), None);
    };
    let after = after.map(ListingId);
    let read = |filter, rows| mush_market::visible(w, actor, Some(&filter), rows, after);
    let next = read(MarketFilter::Board(venue.clone()), MARKET_PAGE).next;
    // Every row of the same stretch of the board, from `after` down to `next`.
    let ids = read(MarketFilter::Market(venue.clone()), MARKET_PAGE_MAX).ids;
    let goods = store.goods();
    let mut listings_json = Vec::new();
    for id in ids
        .into_iter()
        .filter(|id| next.is_none_or(|next| *id >= next))
    {
        let Some(l) = market_store.listing(id) else {
            continue;
        };
        let summary = mush_market::summarize_listing(w, l);
        let is_bid = l.source.is_wanted();
        let side = if is_bid { "bid" } else { "ask" };
        // B-493: a bid is good for what its buyer can pay for, as in the bulletin.
        let available_qty = if is_bid {
            mush_market::bid_units(w, l)
        } else {
            l.quantity
        };
        let supply_kind = if l.object.is_some() {
            "asset"
        } else {
            match &l.source {
                Supply::Stock { .. } => "stock",
                Supply::Lot { .. } => "lot",
                Supply::Wanted { .. } => "wanted",
                Supply::Market { .. } => "market",
                Supply::Procurement { .. } => "procurement",
            }
        };
        let is_exact_lot = l.source.exact_lot().is_some();
        let is_private = l.private_to.is_some();
        let grade = l.source.lot().map(|(_, _, g)| g);
        let good_code = l.catalog.code.to_string();
        let good_label = goods
            .and_then(|g| {
                mush_core::CanonicalId::new(&good_code)
                    .ok()
                    .and_then(|cid| g.good(&cid))
            })
            .map_or_else(|| good_code.clone(), |row| row.label.clone());
        let seller_display = if summary.seller_name.is_empty() {
            l.market.as_str().to_owned()
        } else {
            summary.seller_name
        };
        listings_json.push(json!({
            "id": l.id.0,
            "side": side,
            "supply_kind": supply_kind,
            "is_exact_lot": is_exact_lot,
            "is_private": is_private,
            "grade": grade,
            "good": good_code,
            "good_label": good_label,
            "shop": def
                .and_then(|def| shop_of(def, &good_code))
                .map(|shop| shop.id.as_str()),
            "vendor_name": seller_display,
            "is_personal": l.is_personal(),
            "party": party_of(l),
            "funded": available_qty > 0,
            "unit_price_minor": summary.price.minor(),
            "net_unit_minor": mush_market::fees::bid_net_unit(w, l).map(|net| net.minor()),
            "price_text": format_price(w, summary.instrument.as_ref(), summary.price),
            "available_qty": available_qty,
            "wanted_qty": is_bid.then_some(l.quantity),
        }));
    }
    (listings_json, next.map(|id| id.0))
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn a_row_says_who_posted_it() {
        let party = |seller: Value, personal: bool| {
            let mut row = json!({
                "id": 7, "seller": seller, "vendor": 1, "market": "ceres",
                "catalog": {"ruleset": "tacsim", "code": "metals"},
                "source": {"lot": {"endpoint": 3, "commodity": "metals", "grade": 2, "lot": 161}},
                "price": 700, "quantity": 10, "expires": {"clock": "RealUtc", "at": 10}
            });
            if personal {
                row["vendor"] = mush_market::NO_VENDOR.0.into();
                row["account"] = 9.into();
            }
            party_of(&serde_json::from_value(row).expect("a listing loads"))
        };
        assert_eq!(party(json!({"Object": 5}), true), "person");
        assert_eq!(party(json!({"Organization": 5}), true), "organization");
        assert_eq!(party(json!({"Organization": 5}), false), "house");
    }
}
