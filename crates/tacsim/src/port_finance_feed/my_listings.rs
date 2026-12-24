//! The `my_listings` section of `port.finance`: the reader's own listings and bids at every port,
//! and those of the organizations they act for.

use std::cmp::Reverse;

use mush_core::World;
use mush_economy::EconomicClock;
use mush_market::{Listing, MAX_LISTINGS_PER_SELLER, MarketStore};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::{good_label, whose_json};
use crate::port_feed_wire::{Reader, Share, capped, merged, port_of_venue_word, principal_json};
use crate::port_trade_feed::format_price;
use crate::store::TacsimStore;

/// Maximum listings included in one frame: all that a person may have open, and as many of their
/// organizations'.
const MAX_LISTINGS: usize = 2 * MAX_LISTINGS_PER_SELLER;

/// What `+market/mine` lists, open before closed, by [`Share`], the newest first. One that is sold or
/// has run out stays until its goods are out of it.
pub(super) fn build_my_listings_json(w: &World, store: &TacsimStore, reader: Reader) -> Value {
    let now = w.now();
    let market = w.module_state::<MarketStore>().into_iter();
    let listings: Vec<&Listing> = match reader.parties(w) {
        Some(parties) => market
            .flat_map(|market| {
                let of = |party| market.personal_listings_of(party);
                parties.iter().flat_map(of)
            })
            .collect(),
        None => market
            .flat_map(MarketStore::live_listings)
            .filter(|l| l.is_personal())
            .collect(),
    };
    let mut seen: Vec<(bool, Share, &Listing)> = listings
        .into_iter()
        .filter_map(|l| {
            let share = reader.share(w, &l.seller)?;
            Some((mush_market::listing_lapsed(l, now), share, l))
        })
        .collect();
    seen.sort_by_key(|(lapsed, share, l)| (*lapsed, *share, Reverse(l.id)));
    let list = capped(seen, MAX_LISTINGS, |(lapsed, _, l)| {
        listing_json(w, store, reader, l, !lapsed)
    });
    let me = PrincipalId::Object(reader.actor);
    let limits = json!({
        "max_listings": MAX_LISTINGS_PER_SELLER,
        "open_listing_count": mush_market::seller::open_listings_of(w, &me),
    });
    merged(list, limits)
}

fn listing_json(
    w: &World,
    store: &TacsimStore,
    reader: Reader,
    l: &Listing,
    is_open: bool,
) -> Value {
    let summary = mush_market::summarize_listing(w, l);
    let code = l.catalog.code.as_str();
    let blocked = mush_market::seller::may_withdraw(w, reader.actor, l.id).err();
    let expires = (l.expires.clock == EconomicClock::RealUtc).then_some(l.expires.at);
    let object = l.object.and_then(|id| w.get(id));
    let listing = json!({
        "id": l.id.0,
        "side": if l.source.is_wanted() { "bid" } else { "ask" },
        "good": code,
        "good_label": good_label(store, code),
        "grade": l.source.lot().map(|(_, _, grade)| grade),
        "object_id": l.object.map(|id| id.to_string()),
        "object_name": object.map(|object| object.name.as_str()),
        "quantity": l.quantity,
        "unit_price_minor": summary.price.minor(),
        "price_text": format_price(w, summary.instrument.as_ref(), summary.price),
        "private_to": l.private_to.as_ref().map(|to| principal_json(w, to)),
        "is_open": is_open,
        "expires_utc": expires,
        "can_withdraw": blocked.is_none(),
        "withdraw_blocked_text": blocked.map(|why| why.to_string()),
    });
    let port = port_of_venue_word(w, Some(l.market.as_str()));
    merged(merged(listing, port), whose_json(w, &l.seller))
}
