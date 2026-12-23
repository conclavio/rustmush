//! The `order_depth` section of `port.finance`: the port's order book.

use std::cmp::Reverse;
use std::collections::BTreeMap;

use mush_core::World;
use mush_market::{MarketId, MarketStore};
use serde_json::{Value, json};

use super::{MAX_GOODS, good_label};
use crate::port_feed_wire::capped;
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
    bids: BTreeMap<i64, DepthTier>,
}

/// **The board that everybody at `venue` reads** (B-494), so it is the same for each of them: a
/// private or hidden offer is not in it, whoever asks. Away from every port there is no venue and
/// nothing to read: the daily bulletin is the one remote view of a board (Q-53-10).
pub(super) fn build_order_depth_json(
    w: &World,
    store: &TacsimStore,
    venue: Option<&MarketId>,
    good_filter: Option<&str>,
) -> Value {
    let mut books: BTreeMap<String, GoodDepthBook> = BTreeMap::new();

    let listings = w
        .module_state::<MarketStore>()
        .into_iter()
        .flat_map(MarketStore::live_listings);
    for l in listings {
        if Some(&l.market) != venue || !mush_market::is_public_listing(w, l) {
            continue;
        }
        let code = l.catalog.code.as_str();
        if let Some(wanted) = good_filter
            && code != wanted
        {
            continue;
        }
        let summary = mush_market::summarize_listing(w, l);
        let unit_minor = summary.price.minor();
        if unit_minor <= 0 {
            continue;
        }
        let price_text = format_price(w, summary.instrument.as_ref(), summary.price);
        let book = books.entry(code.to_owned()).or_default();
        // Ungraded goods stand at 0 in a lot and at nothing in a storefront's pool.
        let grade = l.source.lot().map(|(_, _, grade)| grade).filter(|g| *g > 0);
        let (tier, qty) = if l.source.is_wanted() {
            let tier = book.bids.entry(unit_minor).or_default();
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

    capped(books.into_iter().collect(), MAX_GOODS, |(code, book)| {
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
        let mut bids: Vec<(i64, DepthTier)> = book.bids.into_iter().collect();
        bids.sort_by_key(|(unit_minor, tier)| (tier.qty == 0, Reverse(*unit_minor)));
        let best_bid_minor = bids
            .first()
            .filter(|(_, tier)| tier.qty > 0)
            .map(|(unit_minor, _)| *unit_minor);
        let mut bid_cum: u64 = 0;
        let bids = capped(bids, MAX_DEPTH_ROWS, |(unit_minor, tier)| {
            bid_cum = bid_cum.saturating_add(tier.qty);
            json!({
                "unit_price_minor": unit_minor,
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
            "good": code.as_str(),
            "good_label": good_label(store, &code),
            "best_ask_minor": best_ask_minor,
            "best_bid_minor": best_bid_minor,
            "spread_minor": spread_minor,
            "asks": asks,
            "whole_lots": whole_lots,
            "bids": bids,
        })
    })
}
