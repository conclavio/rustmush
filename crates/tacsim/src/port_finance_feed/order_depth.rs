//! The `order_depth` section of `port.finance`: the port's order book.

use std::cmp::Reverse;
use std::collections::BTreeMap;

use mush_core::World;
use mush_economy::{CatalogRef, EconomyStore};
use mush_market::{MarketId, MarketStore, PROJECTION_WINDOW_SECS, Projection};
use serde_json::{Value, json};

use super::{MAX_GOODS, good_label};
use crate::port_feed_wire::{capped, merged};
use crate::port_trade_feed::format_price;
use crate::store::TacsimStore;

/// Maximum rows in each list of one good in order-book depth.
const MAX_DEPTH_ROWS: usize = 12;

/// The offers at one price.
#[derive(Default)]
struct DepthTier {
    /// What can be bought, or of a bid what its buyers take and pay for now.
    qty: u64,
    /// What a bid asks for beyond that.
    unfunded_qty: u64,
    listing_count: u32,
    price_text: String,
}

#[derive(Default)]
struct GoodDepthBook {
    /// By price and grade.
    asks: BTreeMap<(i64, Option<u8>), DepthTier>,
    /// The lots that nobody can buy a part of, by price.
    whole_lots: Vec<(i64, Value)>,
    /// By price, and by what of it is left to the seller: of a person's bid the port takes more.
    bids: BTreeMap<(i64, Option<i64>), DepthTier>,
}

impl GoodDepthBook {
    fn is_empty(&self) -> bool {
        self.asks.is_empty() && self.whole_lots.is_empty() && self.bids.is_empty()
    }
}

/// **The board that everybody at `venue` reads** (B-494), so it is the same for each of them: a
/// private or hidden offer is not in it, whoever asks. Away from every port there is no venue and
/// nothing to read: the daily bulletin is the one remote view of a board (Q-53-10).
pub(super) fn build_order_depth_json(
    w: &World,
    store: &TacsimStore,
    venue: Option<&MarketId>,
    good_filter: Option<&CatalogRef>,
) -> Value {
    let mut books: BTreeMap<CatalogRef, GoodDepthBook> = BTreeMap::new();
    let market = w.module_state::<MarketStore>();
    let is_asked = |at: &MarketId, good: &CatalogRef| {
        Some(at) == venue && good_filter.is_none_or(|wanted| good == wanted)
    };

    for l in market.into_iter().flat_map(MarketStore::live_listings) {
        if !is_asked(&l.market, &l.catalog) || !mush_market::is_public_listing(w, l) {
            continue;
        }
        let summary = mush_market::summarize_listing(w, l);
        let unit_minor = summary.price.minor();
        if unit_minor <= 0 {
            continue;
        }
        let price_text = format_price(w, summary.instrument.as_ref(), summary.price);
        let book = books.entry(l.catalog.clone()).or_default();
        // Ungraded goods stand at 0 in a lot and at nothing in a storefront's pool.
        let grade = l.source.lot().map(|(_, _, grade)| grade).filter(|g| *g > 0);
        let (tier, qty) = if l.source.is_wanted() {
            let net = mush_market::fees::bid_net_unit(w, l).map(|net| net.minor());
            let tier = book.bids.entry((unit_minor, net)).or_default();
            (tier, mush_market::bid_units(w, l))
        } else if mush_market::sells_quantity(l, 1) {
            let tier = book.asks.entry((unit_minor, grade)).or_default();
            (tier, l.quantity)
        } else {
            let lot = json!({
                "unit_price_minor": unit_minor,
                "price_text": price_text,
                "qty": l.quantity,
                "grade": grade,
            });
            book.whole_lots.push((unit_minor, lot));
            continue;
        };
        tier.qty = tier.qty.saturating_add(qty);
        tier.unfunded_qty = tier
            .unfunded_qty
            .saturating_add(l.quantity.saturating_sub(qty));
        tier.listing_count = tier.listing_count.saturating_add(1);
        if tier.price_text.is_empty() {
            tier.price_text = price_text;
        }
    }

    // A good that nobody offers now but that was sold here lately has its last price.
    for q in market.into_iter().flat_map(MarketStore::quotes) {
        if q.is_trade() && is_asked(&q.market, &q.catalog) {
            books.entry(q.catalog.clone()).or_default();
        }
    }
    // The public record of each good, which `+market/depth` prints for everybody alike.
    let hidden = mush_market::hidden_seller_orgs(w);
    let economy = w.module_state::<EconomyStore>();
    let public = |good: &CatalogRef| -> Projection {
        let known = market.zip(economy).zip(venue);
        known.map_or_else(Projection::default, |((market, economy), venue)| {
            market.projection(good, venue, economy.snapshot(), &hidden, w.now())
        })
    };
    let books: Vec<(CatalogRef, GoodDepthBook, Projection)> = books
        .into_iter()
        .map(|(good, book)| {
            let public = public(&good);
            (good, book, public)
        })
        .filter(|(_, book, public)| !book.is_empty() || public.last_trade.is_some())
        .collect();

    let list = capped(books, MAX_GOODS, |(good, book, public)| {
        let code = good.code.as_str();
        // An empty band is two zeros, and no price is zero.
        let (low, high) = public.band;
        let band = |edge: mush_economy::Amount| Some(edge.minor()).filter(|minor| *minor > 0);
        let best_ask_minor = book.asks.keys().next().map(|(unit_minor, _)| *unit_minor);
        let mut ask_cum: u64 = 0;
        let asks: Vec<((i64, Option<u8>), DepthTier)> = book.asks.into_iter().collect();
        let asks = capped(asks, MAX_DEPTH_ROWS, |((unit_minor, grade), tier)| {
            ask_cum = ask_cum.saturating_add(tier.qty);
            json!({
                "unit_price_minor": unit_minor,
                "price_text": tier.price_text,
                "grade": grade,
                "qty": tier.qty,
                "cumulative_qty": ask_cum,
                "listing_count": tier.listing_count,
            })
        });
        let mut whole_lots = book.whole_lots;
        whole_lots.sort_by_key(|(unit_minor, _)| *unit_minor);
        let whole_lots = capped(whole_lots, MAX_DEPTH_ROWS, |(_, lot)| lot);

        // A bid that buys nothing now goes last, or it could push one that does out of the list.
        let mut bids: Vec<((i64, Option<i64>), DepthTier)> = book.bids.into_iter().collect();
        bids.sort_by_key(|(price, tier)| (tier.qty == 0, Reverse(*price)));
        let best_bid_minor = bids
            .first()
            .filter(|(_, tier)| tier.qty > 0)
            .map(|((unit_minor, _), _)| *unit_minor);
        let mut bid_cum: u64 = 0;
        let bids = capped(bids, MAX_DEPTH_ROWS, |((unit_minor, net_minor), tier)| {
            bid_cum = bid_cum.saturating_add(tier.qty);
            json!({
                "unit_price_minor": unit_minor,
                "net_unit_minor": net_minor,
                "price_text": tier.price_text,
                "funded_qty": tier.qty,
                "unfunded_qty": tier.unfunded_qty,
                "cumulative_qty": bid_cum,
                "listing_count": tier.listing_count,
            })
        });

        let spread_minor = best_ask_minor
            .zip(best_bid_minor)
            .map(|(ask, bid)| ask.saturating_sub(bid));
        json!({
            "good": code,
            "good_label": good_label(store, code),
            "last_trade_minor": public.last_trade.map(mush_economy::Amount::minor),
            "traded_minor": public.volume.minor(),
            "band_low_minor": band(low),
            "band_high_minor": band(high),
            "best_ask_minor": best_ask_minor,
            "best_bid_minor": best_bid_minor,
            "spread_minor": spread_minor,
            "asks": asks,
            "whole_lots": whole_lots,
            "bids": bids,
        })
    });
    merged(list, json!({ "window_utc_secs": PROJECTION_WINDOW_SECS }))
}
