//! The `market_history` section of `port.finance`: past prices at the port.

use mush_core::World;
use mush_economy::{Amount, CatalogRef};
use mush_market::{MarketId, MarketStore, PERIOD_IC_SECS, PriceSeries, PriceSide, SidePoint};
use mush_org::{OrgId, PrincipalId};
use serde_json::{Value, json};

use super::{MAX_GOODS, good_label};
use crate::port::market::port_of_venue;
use crate::port::price::catalog_of_good;
use crate::port_feed_wire::capped;
use crate::store::TacsimStore;

/// What the port's houses post `side` at now (B-500): their lowest ask or highest bid on the board that
/// everybody reads, and the last recorded week's point when it is at that price. The point alone does
/// not say it: a house that is sold out records its weeks all the same, one in arrears records none
/// while its bid stands, and a bid whose factor holds keeps its price while the recorded one moves with
/// the reach premium. An ask counts when the port has its house ask the good: the authority that sells
/// what it seized is a seller of the port too, and no house.
fn posted_now(
    w: &World,
    series: &PriceSeries,
    side: PriceSide,
) -> Option<(Amount, Option<SidePoint>)> {
    let (def, map) = port_of_venue(w, &series.venue)?;
    let map = map?;
    let is_bid = side == PriceSide::Bid;
    let is_house = |seller: &PrincipalId| {
        def.vendors.iter().any(|v| {
            (is_bid
                || v.asks
                    .iter()
                    .any(|a| catalog_of_good(&a.good) == series.catalog))
                && map
                    .orgs
                    .get(&v.org)
                    .is_some_and(|o| *seller == PrincipalId::Organization(OrgId(o.org)))
        })
    };
    let posted = w
        .module_state::<MarketStore>()?
        .listings_for(&series.catalog, &series.venue)
        .filter(|l| {
            l.source.is_wanted() == is_bid
                && mush_market::is_public_listing(w, l)
                && is_house(&l.seller)
        })
        .map(|l| l.price);
    let price = if is_bid { posted.max() } else { posted.min() }?;
    let week = series.latest(side).map(|(_, point)| point);
    Some((price, week.filter(|point| point.price == price)))
}

fn series_side_delta(series: &PriceSeries, side: PriceSide) -> Option<i64> {
    let mut prices = series.periods.iter().filter_map(|p| match side {
        PriceSide::Ask => p.ask.map(|sp| sp.price.minor()),
        PriceSide::Bid => p.bid.map(|sp| sp.price.minor()),
    });
    let first = prices.next()?;
    let last = prices.next_back()?;
    Some(last.saturating_sub(first))
}

pub(super) fn build_market_history_json(
    w: &World,
    store: &TacsimStore,
    venue: Option<&MarketId>,
    good_filter: Option<&CatalogRef>,
) -> Value {
    let seen: Vec<&PriceSeries> = w
        .module_state::<MarketStore>()
        .zip(venue)
        .into_iter()
        .flat_map(|(market_store, venue)| market_store.history_for_venue(venue))
        .filter(|series| good_filter.is_none_or(|wanted| series.catalog == *wanted))
        .collect();
    capped(seen, MAX_GOODS, |series| {
        let code = series.catalog.code.as_str();
        let (ask, ask_week) = posted_now(w, series, PriceSide::Ask).unzip();
        let (bid, bid_week) = posted_now(w, series, PriceSide::Bid).unzip();
        let (ask_week, bid_week) = (ask_week.flatten(), bid_week.flatten());
        let periods: Vec<Value> = series
            .periods
            .iter()
            .map(|p| {
                json!({
                    "start_ic": p.period.saturating_mul(PERIOD_IC_SECS),
                    "ask_minor": p.ask.map(|a| a.price.minor()),
                    "ask_factor_permille": p.ask.map(|a| a.factor_permille),
                    "bid_minor": p.bid.map(|b| b.price.minor()),
                    "bid_factor_permille": p.bid.map(|b| b.factor_permille),
                })
            })
            .collect();
        json!({
            "venue": series.venue.as_str(),
            "good": code,
            "good_label": good_label(store, code),
            "period_count": series.periods.len(),
            "latest_ask_minor": ask.map(Amount::minor),
            "latest_ask_factor_permille": ask_week.map(|sp| sp.factor_permille),
            "latest_bid_minor": bid.map(Amount::minor),
            "latest_bid_factor_permille": bid_week.map(|sp| sp.factor_permille),
            "ask_delta_minor": ask_week.and_then(|_| series_side_delta(series, PriceSide::Ask)),
            "bid_delta_minor": bid_week.and_then(|_| series_side_delta(series, PriceSide::Bid)),
            "periods": periods,
        })
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use mush_market::PricePeriod;
    use smol_str::SmolStr;

    use crate::port_finance_feed::tests::TestResult;

    #[test]
    fn price_series_delta_computes_ask_and_bid_trends() -> TestResult {
        let Some(venue) = MarketId::new("ceres") else {
            return crate::test_checks::failed("bad market id");
        };
        let series = PriceSeries {
            venue,
            catalog: CatalogRef {
                ruleset: SmolStr::new("tacsim"),
                code: SmolStr::new("metals"),
            },
            instrument: None,
            periods: vec![
                PricePeriod {
                    period: 1,
                    ask: Some(SidePoint {
                        price: Amount::from_minor(10_000),
                        factor_permille: 1_000,
                    }),
                    bid: Some(SidePoint {
                        price: Amount::from_minor(8_500),
                        factor_permille: 1_000,
                    }),
                },
                PricePeriod {
                    period: 2,
                    ask: Some(SidePoint {
                        price: Amount::from_minor(11_500),
                        factor_permille: 1_150,
                    }),
                    bid: Some(SidePoint {
                        price: Amount::from_minor(8_000),
                        factor_permille: 941,
                    }),
                },
            ],
        };
        check_eq!(series_side_delta(&series, PriceSide::Ask), Some(1_500));
        check_eq!(series_side_delta(&series, PriceSide::Bid), Some(-500));
        Ok(())
    }
}
