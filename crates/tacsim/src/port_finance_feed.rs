//! **Structured port finance, credit, co-op, contracts, price history & order-book depth feed**
//! (`port.finance`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render personal & authorized org credit accounts, Co-op First Captain
//! statements/buyout progress, live obligations/debts, active contracts, 24-week
//! market price history series, and venue order-book depth tiers without
//! regex-scraping prose from `+credit`, `+coop`, `+debt`, `+market/history`, or
//! `+market/depth`.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.finance`.

use std::cmp::Reverse;
use std::collections::BTreeMap;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::{
    Account, AccountId, AccountStatus, Amount, ContractState, EconomicContract, EconomicVisibility,
    EconomySnapshot, EconomyStore, InstrumentId, Obligation, ObligationStatus,
};
use mush_market::{HISTORY_PERIODS, MarketId, MarketStore, PERIOD_IC_SECS, PriceSeries, PriceSide};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::client_sync::{decode_closed_params, format_price};
use crate::economy::CREDIT;
use crate::port::board::money;
use crate::port::coop::{Books, Enrolment, EnrolmentStatus, account_books, share_words};
use crate::port::credit::own_account;
use crate::port_feed_wire::{
    FeedFrame, Reader, Sections, Share, capped, deadline_json, disabled_frame, enabled_store,
    merged, panel_reply, port_of_entry,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live credit accounts, Co-op statement, obligations,
/// contracts, 24-week price history, and venue order-book depth.
pub const PORT_FINANCE_FEED: &str = "port.finance";

/// Schema version for `port.finance`.
pub const PORT_FINANCE_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
const SECTIONS: [&str; 7] = [
    "credit",
    "accounts",
    "coop",
    "obligations",
    "contracts",
    "market_history",
    "order_depth",
];
/// Maximum visible accounts included in one frame.
const MAX_ACCOUNTS: usize = 32;
/// Maximum obligations included in one frame.
const MAX_OBLIGATIONS: usize = 48;
/// Maximum contracts included in one frame.
const MAX_CONTRACTS: usize = 48;
/// Maximum goods in the price history, and in the order book. Twice what the largest shipped port
/// prices, so that no port has goods a client cannot learn of (B-491).
const MAX_GOODS: usize = 64;
/// Maximum price tiers per side (ask/bid) for one good in order-book depth.
const MAX_DEPTH_TIERS_PER_SIDE: usize = 12;
/// Maximum UTF-8 bytes in the optional `good` query filter.
const MAX_GOOD_QUERY_BYTES: usize = 64;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortFinanceParams {
    #[serde(default)]
    good: Option<String>,
    #[serde(default)]
    include_closed_accounts: Option<bool>,
    #[serde(default)]
    include_terminal_contracts: Option<bool>,
    #[serde(default)]
    include_every_organization: Option<bool>,
    #[serde(default)]
    sections: Sections,
}

/// Register the `port.finance` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_FINANCE_FEED)?);
    reg.query_handler(PORT_FINANCE_FEED, Arc::new(PortFinanceQuery))?;
    Ok(())
}

struct PortFinanceQuery;

fn validate_good_filter(raw: Option<String>, err_msg: &str) -> Result<Option<String>, RichText> {
    let Some(s) = raw else {
        return Ok(None);
    };
    let trimmed = s.trim();
    if trimmed.is_empty() || s.len() > MAX_GOOD_QUERY_BYTES || s.chars().any(char::is_control) {
        return Err(RichText::plain(err_msg));
    }
    Ok(Some(trimmed.to_owned()))
}

impl QueryHandler for PortFinanceQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port finance query.";
        let mut parsed: PortFinanceParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        parsed.sections.check(&SECTIONS, BAD_QUERY)?;
        parsed.good = validate_good_filter(parsed.good.take(), BAD_QUERY)?;
        let reader = Reader::of(w, actor, parsed.include_every_organization, BAD_QUERY)?;
        let data = build_port_finance_frame(w, reader, &parsed);
        panel_reply(PORT_FINANCE_FEED, data, "Port finance payload too large.")
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        self.query(context.world(), actor, params)
    }
}

fn account_status_label(status: AccountStatus) -> &'static str {
    match status {
        AccountStatus::Active => "active",
        AccountStatus::Frozen => "frozen",
        AccountStatus::Closing => "closing",
        AccountStatus::Closed => "closed",
    }
}

fn contract_state_label(state: &ContractState) -> &'static str {
    match state {
        ContractState::Draft => "draft",
        ContractState::Offered => "offered",
        ContractState::Active => "active",
        ContractState::ReadyToSettle => "ready_to_settle",
        ContractState::Settled { .. } => "settled",
        ContractState::Disputed => "disputed",
        ContractState::Cancelled => "canceled",
        ContractState::Expired => "expired",
    }
}

fn visibility_label(vis: &EconomicVisibility) -> &'static str {
    match vis {
        EconomicVisibility::Parties => "parties",
        EconomicVisibility::Staff => "staff",
        EconomicVisibility::Public => "public",
        EconomicVisibility::Audience { .. } => "audience",
    }
}

fn obligation_status_fields(status: &ObligationStatus) -> (&'static str, u8, Option<Value>) {
    match status {
        ObligationStatus::Active => ("active", 0, None),
        ObligationStatus::Grace { missed, deadline } => {
            ("grace", *missed, Some(deadline_json(*deadline)))
        }
        ObligationStatus::Delinquent => ("delinquent", 0, None),
        ObligationStatus::Suspended { .. } => ("suspended", 0, None),
        ObligationStatus::Satisfied => ("satisfied", 0, None),
        ObligationStatus::Cancelled => ("canceled", 0, None),
    }
}

fn enrolment_status_label(status: EnrolmentStatus) -> &'static str {
    match status {
        EnrolmentStatus::Active => "active",
        EnrolmentStatus::BuyoutPending => "buyout_pending",
        EnrolmentStatus::Graduated => "graduated",
        EnrolmentStatus::Revoked => "revoked",
    }
}

fn good_label(store: &TacsimStore, code: &str) -> String {
    store
        .goods()
        .and_then(|g| CanonicalId::new(code).ok().and_then(|cid| g.good(&cid)))
        .map_or_else(|| code.to_owned(), |row| row.label.clone())
}

fn build_account_json(w: &World, actor: ObjId, account: &Account) -> Value {
    let available = account.available().unwrap_or(Amount::ZERO);
    let inst = Some(&account.instrument);
    let is_personal = account.owner == PrincipalId::Object(actor);
    json!({
        "id": account.id.0,
        "name": account.name.as_str(),
        "instrument": account.instrument.as_str(),
        "is_personal": is_personal,
        "scope_id": account.scope.map(|s| s.0),
        "status": account_status_label(account.status),
        "posted_minor": account.posted_balance.minor(),
        "posted_text": format_price(w, inst, account.posted_balance),
        "held_minor": account.held_amount.minor(),
        "held_text": format_price(w, inst, account.held_amount),
        "available_minor": available.minor(),
        "available_text": format_price(w, inst, available),
    })
}

/// The accounts that are the reader's to follow: open before closed, by [`Share`], then the lowest
/// number.
fn build_accounts_json(w: &World, reader: Reader, include_closed: bool) -> Value {
    let share = |account: &Account| match &account.owner {
        PrincipalId::Organization(_) => reader.of_organization(|| {
            mush_economy::may_view_account_by_right(w, reader.actor, account.id)
        }),
        owner => reader.share(w, owner),
    };
    let mut seen: Vec<(Share, &Account)> = w
        .module_state::<EconomyStore>()
        .into_iter()
        .flat_map(|economy| economy.snapshot().accounts())
        .filter(|account| include_closed || account.status != AccountStatus::Closed)
        .filter_map(|account| Some((share(account)?, account)))
        .collect();
    seen.sort_by_key(|(share, account)| {
        (account.status == AccountStatus::Closed, *share, account.id)
    });
    capped(seen, MAX_ACCOUNTS, |(_, account)| {
        build_account_json(w, reader.actor, account)
    })
}

fn build_coop_json(w: &World, actor: ObjId, enrolment: &Enrolment) -> Value {
    let available_minor = own_account(w, actor)
        .and_then(Account::available)
        .map_or(0, |available| available.minor().max(0));
    let buyout_gap_minor = enrolment
        .buyout_minor
        .saturating_sub(available_minor)
        .max(0);
    let coop = json!({
        "record_unreadable": false,
        "status": enrolment_status_label(enrolment.status),
        "hull_id": enrolment.hull.to_string(),
        "hull_name": enrolment.name.as_str(),
        "mark": enrolment.mark.as_str(),
        "lease_contract_id": enrolment.lease,
        "vault_id": enrolment.vault,
        "credit_account_id": enrolment.credit_account,
        "stake_minor": enrolment.stake_minor,
        "stake_text": money(w, Amount::from_minor(enrolment.stake_minor)),
        "share_permille": enrolment.share_permille,
        "share_words": share_words(enrolment.share_permille),
        "buyout_minor": enrolment.buyout_minor,
        "buyout_text": money(w, Amount::from_minor(enrolment.buyout_minor)),
        "buyout_gap_minor": buyout_gap_minor,
        "buyout_gap_text": money(w, Amount::from_minor(buyout_gap_minor)),
        "sales": enrolment.sales,
        "margin_minor": enrolment.margin_minor,
        "margin_text": money(w, Amount::from_minor(enrolment.margin_minor)),
        "shares_minor": enrolment.shares_minor,
        "shares_text": money(w, Amount::from_minor(enrolment.shares_minor)),
        "enrolled_utc": enrolment.enrolled_at,
        "leased_utc": enrolment.leased_at,
        "buyout_contract_id": enrolment.buyout,
        "ended_utc": enrolment.ended_at,
    });
    merged(coop, port_of_entry(w, Some(&enrolment.entry)))
}

/// An account number, when `actor` may view the account; `@obligation/list` prints "an account"
/// otherwise. Being a party to a debt gives no standing over the other side's account (B-497).
fn shown_account(w: &World, actor: ObjId, id: AccountId) -> Option<u64> {
    mush_economy::may_view_account(w, actor, id).then_some(id.0)
}

/// The reader's side of a debt and their share in it. Between two that are both theirs it is the
/// nearer one, and what is owed before what is due. `None` when the debt is not shown to them.
fn side_of(w: &World, reader: Reader, debt: &Obligation) -> Option<(Share, &'static str)> {
    let owes = reader
        .share(w, &debt.debtor)
        .map(|share| (share, 0, "debtor"));
    let due = reader
        .share(w, &debt.creditor)
        .map(|share| (share, 1, "creditor"));
    let (share, _, role) = owes.into_iter().chain(due).min()?;
    Some((share, role))
}

/// Every live debt the reader is a party to, with their role in it: by [`Share`], then one that has
/// missed a payment, then the newest.
fn obligations_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
) -> Vec<(&'static str, &'a Obligation)> {
    let mut seen: Vec<(Share, &str, &Obligation)> = economy
        .obligations()
        .filter(|o| {
            !matches!(
                o.status,
                ObligationStatus::Satisfied | ObligationStatus::Cancelled
            )
        })
        .filter_map(|o| side_of(w, reader, o).map(|(share, role)| (share, role, o)))
        .collect();
    seen.sort_by_key(|(share, _, o)| {
        let missed = matches!(
            o.status,
            ObligationStatus::Grace { .. } | ObligationStatus::Delinquent
        );
        (*share, !missed, Reverse(o.id.0))
    });
    seen.into_iter().map(|(_, role, o)| (role, o)).collect()
}

fn build_obligations_json(w: &World, reader: Reader) -> Value {
    let actor = reader.actor;
    let credit_inst = InstrumentId::new(CREDIT);
    let seen = w
        .module_state::<EconomyStore>()
        .map_or_else(Vec::new, |economy| {
            obligations_in_view(w, economy.snapshot(), reader)
        });
    capped(seen, MAX_OBLIGATIONS, |(role, o)| {
        let (status, grace_missed, grace_deadline) = obligation_status_fields(&o.status);
        json!({
            "id": o.id.0,
            "role": role,
            "status": status,
            "amount_minor": o.amount.minor(),
            "amount_text": format_price(w, credit_inst.as_ref(), o.amount),
            "debit_account_id": shown_account(w, actor, o.debit_account),
            "credit_account_id": shown_account(w, actor, o.credit_account),
            "grace_missed": grace_missed,
            "grace_deadline": grace_deadline,
        })
    })
}

/// Every contract the reader is a party to: live before finished, then by [`Share`], the newest
/// first.
fn contracts_in_view<'a>(
    w: &World,
    economy: &'a EconomySnapshot,
    reader: Reader,
    include_terminal: bool,
) -> Vec<&'a EconomicContract> {
    let is_staff = mush_atlas::is_staff(w, reader.actor);
    let mut seen: Vec<(Share, &EconomicContract)> = economy
        .contracts()
        .filter(|c| include_terminal || !c.state.is_terminal())
        .filter(|c| is_staff || !matches!(c.consent.visibility, EconomicVisibility::Staff))
        .filter_map(|c| {
            let parties = c.consent.parties.iter();
            let share = parties.filter_map(|p| reader.share(w, p)).min()?;
            Some((share, c))
        })
        .collect();
    seen.sort_by_key(|(share, c)| (c.state.is_terminal(), *share, Reverse(c.id.0)));
    seen.into_iter().map(|(_, c)| c).collect()
}

fn build_contracts_json(w: &World, reader: Reader, include_terminal: bool) -> Value {
    let seen = w
        .module_state::<EconomyStore>()
        .map_or_else(Vec::new, |economy| {
            contracts_in_view(w, economy.snapshot(), reader, include_terminal)
        });
    capped(seen, MAX_CONTRACTS, |c| {
        let conditions_satisfied = c.satisfied.iter().filter(|s| s.is_some()).count();
        json!({
            "id": c.id.0,
            "name": c.name.as_str(),
            "state": contract_state_label(&c.state),
            "is_terminal": c.state.is_terminal(),
            "visibility": visibility_label(&c.consent.visibility),
            "accepted_count": c.acceptances.len(),
            "party_count": c.consent.parties.len(),
            "conditions_total": c.consent.conditions.len(),
            "conditions_satisfied": conditions_satisfied,
            "escrow_hold_count": c.escrow.len(),
            "deadline": c.consent.deadline.map(deadline_json),
        })
    })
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

fn build_market_history_json(
    w: &World,
    store: &TacsimStore,
    venue: Option<&MarketId>,
    good_filter: Option<&str>,
) -> Value {
    let seen: Vec<&PriceSeries> = w
        .module_state::<MarketStore>()
        .zip(venue)
        .into_iter()
        .flat_map(|(market_store, venue)| market_store.history_for_venue(venue))
        .filter(|series| good_filter.is_none_or(|wanted| series.catalog.code == wanted))
        .collect();
    capped(seen, MAX_GOODS, |series| {
        let code = series.catalog.code.as_str();
        let latest_ask = series.latest(PriceSide::Ask);
        let latest_bid = series.latest(PriceSide::Bid);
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
            "latest_ask_minor": latest_ask.map(|(_, sp)| sp.price.minor()),
            "latest_ask_factor_permille": latest_ask.map(|(_, sp)| sp.factor_permille),
            "latest_bid_minor": latest_bid.map(|(_, sp)| sp.price.minor()),
            "latest_bid_factor_permille": latest_bid.map(|(_, sp)| sp.factor_permille),
            "ask_delta_minor": series_side_delta(series, PriceSide::Ask),
            "bid_delta_minor": series_side_delta(series, PriceSide::Bid),
            "periods": periods,
        })
    })
}

#[derive(Default)]
struct DepthTier {
    qty: u64,
    funded_qty: u64,
    listing_count: u32,
    price_text: String,
}

#[derive(Default)]
struct GoodDepthBook {
    asks: BTreeMap<i64, DepthTier>,
    bids: BTreeMap<i64, DepthTier>,
}

fn build_order_depth_json(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    venue: Option<&MarketId>,
    good_filter: Option<&str>,
) -> Value {
    let now_utc = w.now();
    let mut books: BTreeMap<String, GoodDepthBook> = BTreeMap::new();

    let listings = w
        .module_state::<MarketStore>()
        .into_iter()
        .flat_map(MarketStore::live_listings);
    for l in listings {
        if Some(&l.market) != venue || l.quantity == 0 || mush_market::listing_lapsed(l, now_utc) {
            continue;
        }
        if !mush_market::may_view_listing(w, actor, l) {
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
        let tiers = if l.source.is_wanted() {
            &mut book.bids
        } else {
            &mut book.asks
        };
        let tier = tiers.entry(unit_minor).or_default();
        tier.qty = tier.qty.saturating_add(l.quantity);
        if summary.funded {
            tier.funded_qty = tier.funded_qty.saturating_add(l.quantity);
        }
        tier.listing_count = tier.listing_count.saturating_add(1);
        if tier.price_text.is_empty() {
            tier.price_text = price_text;
        }
    }

    capped(books.into_iter().collect(), MAX_GOODS, |(code, book)| {
        let best_ask_minor = book.asks.keys().next().copied();
        let best_bid_minor = book.bids.keys().next_back().copied();
        let mut ask_cum: u64 = 0;
        let asks: Vec<(i64, DepthTier)> = book.asks.into_iter().collect();
        let asks = capped(asks, MAX_DEPTH_TIERS_PER_SIDE, |(unit_minor, tier)| {
            ask_cum = ask_cum.saturating_add(tier.qty);
            json!({
                "unit_price_minor": unit_minor,
                "price_text": tier.price_text,
                "qty": tier.qty,
                "cumulative_qty": ask_cum,
                "listing_count": tier.listing_count,
            })
        });

        let mut bid_cum: u64 = 0;
        let bids: Vec<(i64, DepthTier)> = book.bids.into_iter().rev().collect();
        let bids = capped(bids, MAX_DEPTH_TIERS_PER_SIDE, |(unit_minor, tier)| {
            bid_cum = bid_cum.saturating_add(tier.qty);
            json!({
                "unit_price_minor": unit_minor,
                "price_text": tier.price_text,
                "qty": tier.qty,
                "funded_qty": tier.funded_qty,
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
            "bids": bids,
        })
    })
}

/// Build the structured `port.finance` keyframe JSON for `actor`.
#[must_use]
fn build_port_finance_frame(w: &World, reader: Reader, params: &PortFinanceParams) -> Value {
    let actor = reader.actor;
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_FINANCE_FEED, PORT_FINANCE_SCHEMA_VERSION);
    };
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_FINANCE_FEED,
        PORT_FINANCE_SCHEMA_VERSION,
        &params.sections,
    );
    let venue = frame.venue.clone();
    let good = params.good.as_deref();
    frame.put("history_window_periods", json!(HISTORY_PERIODS));
    frame.put("history_period_ic_secs", json!(PERIOD_IC_SECS));
    frame.put("good_filter", json!(good));

    frame.section("credit", || {
        json!(own_account(w, actor).map(|account| build_account_json(w, actor, account)))
    });
    frame.section("accounts", || {
        build_accounts_json(w, reader, params.include_closed_accounts.unwrap_or(false))
    });
    frame.section("coop", || {
        // The reader's own enrolment, or that the account's books do not read, which `+coop` says
        // too. Never another character's enrolment on the account.
        let own = store.enrolment_of(actor);
        match (own, account_books(w, actor, own)) {
            (Some(enrolment), _) => build_coop_json(w, actor, enrolment),
            (None, Books::Unreadable) => json!({ "record_unreadable": true }),
            (None, Books::Absent | Books::Present(_)) => Value::Null,
        }
    });
    frame.section("obligations", || build_obligations_json(w, reader));
    frame.section("contracts", || {
        build_contracts_json(
            w,
            reader,
            params.include_terminal_contracts.unwrap_or(false),
        )
    });
    frame.section("market_history", || {
        build_market_history_json(w, store, venue.as_ref(), good)
    });
    frame.section("order_depth", || {
        build_order_depth_json(w, store, actor, venue.as_ref(), good)
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::coop::ENROLMENT_SCHEMA;
    use mush_core::{AccountId as GatewayAccountId, Flags, ObjKind};
    use mush_economy::CatalogRef;
    use mush_market::{PricePeriod, SidePoint};
    use mush_proto::PanelFrameKind;
    use smol_str::SmolStr;
    use std::collections::BTreeSet;

    use crate::port_feed_wire::test_rig::{name_faults, pull, rows, wired_world};

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    fn enabled_world() -> mush_testkit::TestWorld {
        let cfg = crate::config::TacsimConfig {
            enabled: true,
            ..Default::default()
        };
        mush_testkit::TestWorld::with_modules(vec![Box::new(crate::TacsimRuleset::with_config(
            cfg,
        ))])
    }

    /// The reader of their own business.
    fn own_reader(w: &World, actor: ObjId) -> Result<Reader, &'static str> {
        Reader::of(w, actor, None, "no").map_err(|_| "a reader")
    }

    /// Staff, who ask for every organization's.
    fn every(w: &World, actor: ObjId) -> Result<Reader, &'static str> {
        Reader::of(w, actor, Some(true), "no").map_err(|_| "staff")
    }

    #[test]
    fn disabled_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortFinanceQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_FINANCE_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_FINANCE_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_FINANCE_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_bad_good_filters_and_non_players() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Ledger", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortFinanceQuery;

        for bad in [
            json!({ "extra": 1 }),
            json!({ "good": "" }),
            json!({ "good": "metals\n" }),
            json!({ "good": "a".repeat(80) }),
        ] {
            check!(handler.query(w, alice, &bad).is_err());
        }
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({ "good": "metals", "include_terminal_contracts": true })
                )
                .is_ok()
        );
        Ok(())
    }

    #[test]
    fn isolates_coop_enrolment_by_actor_and_computes_buyout_gap() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let acct_id = GatewayAccountId::mint("alice", 1_000)?;
        let enrolment = Enrolment {
            schema: ENROLMENT_SCHEMA,
            account: acct_id,
            pilot: alice,
            programme: CanonicalId::new("coop.first_captain")?,
            pack: CanonicalId::new("tacsim.lane.ceres_phobos")?,
            entry: CanonicalId::new("ceres_port")?,
            hull: ObjId(901),
            mark: "FPC-D-0401".to_owned(),
            laid_up_name: "Slack Water".to_owned(),
            name: "Salt Moth".to_owned(),
            lease: 55,
            vault: 66,
            credit_account: 77,
            stake_minor: 2_500_000,
            share_permille: 250,
            buyout_minor: 12_000_000,
            enrolled_at: 1_000,
            status: EnrolmentStatus::Active,
            leased_at: 1_000,
            buyout: None,
            ended_at: None,
            ended: None,
            sales: 4,
            margin_minor: 800_000,
            shares_minor: 200_000,
        };

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store.enrolments.insert(acct_id, enrolment);
        }

        let w = &tw.engine().world;
        let alice_frame =
            build_port_finance_frame(w, own_reader(w, alice)?, &PortFinanceParams::default());
        check_eq!(alice_frame["enabled"], json!(true));
        check_eq!(alice_frame["history_window_periods"], json!(24));
        check_eq!(alice_frame["coop"]["status"], json!("active"));
        check_eq!(alice_frame["coop"]["hull_name"], json!("Salt Moth"));
        check_eq!(alice_frame["coop"]["share_words"], json!("a quarter"));
        check_eq!(alice_frame["coop"]["buyout_minor"], json!(12_000_000));
        check_eq!(alice_frame["coop"]["buyout_gap_minor"], json!(12_000_000));
        check_eq!(alice_frame["coop"]["sales"], json!(4));
        check_eq!(alice_frame["coop"]["shares_minor"], json!(200_000));

        check_eq!(alice_frame["coop"]["port"], json!("ceres_port"));
        check_eq!(alice_frame["coop"]["enrolled_utc"], json!(1_000));
        check_eq!(name_faults(&alice_frame), Vec::<String>::new());

        // Bob must never see Alice's enrollment.
        let bob_frame =
            build_port_finance_frame(w, own_reader(w, bob)?, &PortFinanceParams::default());
        check_eq!(bob_frame["coop"], Value::Null);
        Ok(())
    }

    /// Alice's characters are one account's, and nobody else has one.
    #[derive(Debug)]
    struct Accounts(Vec<ObjId>, GatewayAccountId);

    impl mush_core::AccountIdentity for Accounts {
        fn account_of(&self, character: ObjId) -> Option<GatewayAccountId> {
            self.0.contains(&character).then_some(self.1)
        }
    }

    /// **B-552**: books that do not read are not "never enrolled", which would have the account sign
    /// up again. Only that account's characters are told.
    #[test]
    fn coop_books_that_do_not_read_say_so_to_their_own_account() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let alt = tw.spawn_player("Alt");
        let bob = tw.spawn_player("Bob");
        let account = GatewayAccountId::mint("alice", 1_000)?;
        let oracle = Accounts(vec![alice, alt], account);
        *tw.world_mut()
            .module_state_mut::<mush_sim::AccountOracle>()
            .ok_or("the oracle's slot")? =
            mush_sim::AccountOracle::new(std::sync::Arc::new(oracle));
        let coop = |tw: &mut mush_testkit::TestWorld, reader| {
            pull(tw, reader, PORT_FINANCE_FEED, json!({})).map(|frame| frame["coop"].clone())
        };
        check_eq!(coop(&mut tw, alice), Some(Value::Null));
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .enrolment_keys
            .insert(crate::port::coop::enrolment_key(account));
        for (reader, told) in [
            (alice, json!({ "record_unreadable": true })),
            (alt, json!({ "record_unreadable": true })),
            (bob, Value::Null),
        ] {
            check_eq!(coop(&mut tw, reader), Some(told));
        }
        Ok(())
    }

    /// **B-491**: no shipped port prices more goods than the lists carry.
    #[test]
    fn the_goods_caps_are_above_the_largest_shipped_port() -> TestResult {
        fn goods(v: &Value, into: &mut BTreeSet<String>) {
            match v {
                Value::Array(items) => items.iter().for_each(|item| goods(item, into)),
                Value::Object(fields) => {
                    into.extend(
                        fields
                            .get("good")
                            .and_then(Value::as_str)
                            .map(str::to_owned),
                    );
                    fields.values().for_each(|field| goods(field, into));
                }
                _ => {}
            }
        }
        let lane: Value = serde_json::from_str(crate::definitions::content::LANE_JSON)?;
        let entries = lane["entries"].as_object().ok_or("the lane's entries")?;
        let largest = entries
            .values()
            .filter(|entry| entry["kind"] == "port")
            .map(|entry| {
                let mut found = BTreeSet::new();
                goods(entry, &mut found);
                found.len()
            })
            .max()
            .unwrap_or(0);
        check!(largest >= 29, "Stickney prices 29 goods, not {largest}");
        check!(largest < MAX_GOODS, "{largest} goods against {MAX_GOODS}");
        Ok(())
    }

    const GUILD: PrincipalId = PrincipalId::Organization(mush_org::OrgId(7));

    /// **B-553**: an account of the reader's own goes before an organization's, and a closed one last.
    #[test]
    fn the_readers_own_open_accounts_come_first() -> TestResult {
        let mut tw = wired_world();
        let staff = ObjId(1);
        let own = PrincipalId::Object(staff);
        let mut out = mush_core::Outbox::new();
        let engine = tw.engine_mut();
        let mut ctx = mush_core::Ctx {
            w: &mut engine.world,
            actor: staff,
            switches: Default::default(),
            args: Default::default(),
            out: &mut out,
            reg: &engine.registry,
            module: Some("tacsim".into()),
            typed_state: mush_core::ModuleActionState::unavailable(),
        };
        let instrument = InstrumentId::new(CREDIT).ok_or("the credit")?;
        for (id, owner, status) in [
            (901, own.clone(), AccountStatus::Closed),
            (902, GUILD, AccountStatus::Active),
            (903, own.clone(), AccountStatus::Active),
            (904, own.clone(), AccountStatus::Active),
        ] {
            let account = Account {
                id: AccountId(id),
                owner,
                instrument: instrument.clone(),
                scope: None,
                name: SmolStr::new("purse"),
                status,
                posted_balance: Amount::ZERO,
                held_amount: Amount::ZERO,
                last_hold_seq: 0,
                credit: mush_economy::CreditPolicy::forbid(),
                last_journal_seq: 0,
                revision: 1,
                approval: None,
            };
            check!(mush_economy::open_account(&mut ctx, account));
        }
        let mut ids = |args: Value| -> Result<(Vec<u64>, Value), Box<dyn std::error::Error>> {
            let frame = pull(&mut tw, staff, PORT_FINANCE_FEED, args).ok_or("answers")?;
            let list = frame["accounts"].clone();
            let ids = rows(&list)?
                .iter()
                .filter_map(|row| row["id"].as_u64())
                .filter(|id| *id > 900)
                .collect();
            Ok((ids, list["total"].clone()))
        };
        // A closed one is left out, and out of the total, unless asked for.
        let (open, open_total) = ids(json!({ "include_every_organization": true }))?;
        check_eq!(open, [903, 904, 902]);
        let (all, total) = ids(json!({
            "include_closed_accounts": true, "include_every_organization": true,
        }))?;
        check_eq!(all, [903, 904, 902, 901]);
        // Staff who do not ask read their own (B-501).
        check_eq!(ids(json!({}))?.0, [903, 904]);
        check_eq!(total.as_u64(), open_total.as_u64().map(|open| open + 1));
        Ok(())
    }

    /// **B-553**: a live contract goes before a finished one, the reader's own before an
    /// organization's, and the newest first. Of the debts their own go before an organization's, then
    /// one that has missed a payment, then the newest.
    #[test]
    fn the_readers_own_live_business_comes_first() -> TestResult {
        let tw = enabled_world();
        let staff = ObjId(1);
        let own = PrincipalId::Object(staff);
        let mut economy = EconomySnapshot::default();
        for (id, party, state) in [
            (1, own.clone(), ContractState::Active),
            (2, own.clone(), ContractState::Active),
            (3, GUILD, ContractState::Active),
            (4, own.clone(), ContractState::Cancelled),
        ] {
            economy.put_contract(contract_of(id, party, state));
        }
        let (mine, all) = (own_reader(tw.world(), staff)?, every(tw.world(), staff)?);
        let ids = |reader, finished| -> Vec<u64> {
            contracts_in_view(tw.world(), &economy, reader, finished)
                .iter()
                .map(|c| c.id.0)
                .collect()
        };
        check_eq!(ids(all, true), [2, 1, 3, 4]);
        check_eq!(ids(all, false), [2, 1, 3]);
        // Staff who do not ask read their own (B-501).
        check_eq!(ids(mine, false), [2, 1]);

        for (id, debtor, status) in [
            (1, own.clone(), ObligationStatus::Active),
            (2, own.clone(), ObligationStatus::Delinquent),
            (3, own.clone(), ObligationStatus::Active),
            (4, GUILD, ObligationStatus::Delinquent),
            (5, GUILD, ObligationStatus::Active),
        ] {
            economy.put_obligation(Obligation {
                status,
                ..debt_of(id, debtor)
            });
        }
        // The guild's claim on them is a debt of theirs, not money they are due.
        economy.put_obligation(Obligation {
            creditor: GUILD,
            ..debt_of(6, own)
        });
        economy.put_obligation(Obligation {
            creditor: PrincipalId::Object(staff),
            ..debt_of(7, GUILD)
        });
        let debts = |reader| -> Vec<(u64, &str)> {
            obligations_in_view(tw.world(), &economy, reader)
                .iter()
                .map(|(role, o)| (o.id.0, *role))
                .collect()
        };
        let theirs = [
            (2, "debtor"),
            (7, "creditor"),
            (6, "debtor"),
            (3, "debtor"),
            (1, "debtor"),
        ];
        check_eq!(debts(mine), theirs);
        let guilds = [(4, "debtor"), (5, "debtor")];
        check_eq!(debts(all), [&theirs[..], &guilds].concat());
        Ok(())
    }

    /// Each list of the reader's business has its cap, and a contract that only staff may read is in
    /// no count of a party's: neither the row nor the total tells them of it. The economy's records
    /// are loaded as at a boot and read through the engine.
    #[test]
    fn business_lists_are_cut_at_their_caps_and_do_not_count_a_staff_contract() -> TestResult {
        let mut tw = wired_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let own = PrincipalId::Object(alice);
        let staff = PrincipalId::Object(ObjId(1));
        let mut kv: Vec<(SmolStr, Value)> = Vec::new();
        for id in 1_001..=1_050 {
            let account = Account {
                id: AccountId(id),
                owner: own.clone(),
                instrument: InstrumentId::new(CREDIT).ok_or("the credit")?,
                scope: None,
                name: SmolStr::new("purse"),
                status: AccountStatus::Active,
                posted_balance: Amount::ZERO,
                held_amount: Amount::ZERO,
                last_hold_seq: 0,
                credit: mush_economy::CreditPolicy::forbid(),
                last_journal_seq: 0,
                revision: 1,
                approval: None,
            };
            let debt = Obligation {
                debit_account: AccountId(1_001),
                credit_account: AccountId(1_002),
                ..debt_of(id, own.clone())
            };
            let job = contract_of(id, own.clone(), ContractState::Active);
            let (debt_id, job_id) = (debt.id, job.id);
            kv.push((
                mush_economy::account_key(account.id),
                serde_json::to_value(&account)?,
            ));
            kv.push((
                mush_economy::obligation_doc_key(debt_id),
                serde_json::to_value(&debt)?,
            ));
            kv.push((
                mush_economy::contract_key(job_id),
                serde_json::to_value(&job)?,
            ));
        }
        for (id, party) in [(1_051, own), (1_052, staff)] {
            let mut secret = contract_of(id, party, ContractState::Active);
            secret.name = SmolStr::new("an inquiry");
            secret.consent.visibility = EconomicVisibility::Staff;
            kv.push((
                mush_economy::contract_key(secret.id),
                serde_json::to_value(&secret)?,
            ));
        }
        let boot = mush_core::ModuleBootData {
            kv,
            ..Default::default()
        };
        let (mut out, mut fx) = (mush_core::Outbox::new(), mush_core::Effects::new());
        tw.engine_mut()
            .module_loaded(mush_economy::NS, boot, &mut out, &mut fx)?;

        let mut pull = |who| pull(&mut tw, who, PORT_FINANCE_FEED, json!({})).ok_or("answers");
        let frame = pull(alice)?;
        for (name, cap) in [
            ("accounts", MAX_ACCOUNTS),
            ("obligations", MAX_OBLIGATIONS),
            ("contracts", MAX_CONTRACTS),
        ] {
            let list = &frame[name];
            check_eq!((name, rows(list)?.len()), (name, cap));
            check_eq!((name, &list["total"]), (name, &json!(50)));
            check_eq!((name, &list["truncated"]), (name, &json!(true)));
        }
        check!(!frame.to_string().contains("an inquiry"), "{frame}");
        let stranger = pull(bob)?;
        for name in ["accounts", "obligations", "contracts"] {
            check_eq!((name, &stranger[name]["total"]), (name, &json!(0)));
        }
        let staffs = pull(ObjId(1))?;
        check_eq!(staffs["contracts"]["rows"][0]["name"], json!("an inquiry"));
        Ok(())
    }

    fn contract_of(id: u64, party: PrincipalId, state: ContractState) -> EconomicContract {
        let consent = mush_economy::ConsentSurface {
            fact_consent: None,
            managed: None,
            parties: vec![party.clone()],
            terms: mush_economy::ContractTerms {
                consideration: Vec::new(),
                deliverables: Vec::new(),
                split: Vec::new(),
                remainder_to: AccountId(1),
                on_expiry: mush_economy::Expiry::Refund,
                outcomes: Vec::new(),
            },
            conditions: Vec::new(),
            deadline: None,
            visibility: EconomicVisibility::Parties,
            scope: None,
            adjudicator: None,
            evidence: Vec::new(),
        };
        EconomicContract {
            id: mush_economy::ContractId(id),
            issuer: party.clone(),
            name: SmolStr::new("a job"),
            consent_hash: mush_economy::consent_hash(&party, &consent),
            consent,
            acceptances: Vec::new(),
            satisfied: Vec::new(),
            escrow: Vec::new(),
            state,
            settle_attempts: 0,
            created_at: 100,
            amendments: 0,
            generation_started_at: 100,
            disputed_at: None,
            canon_published: None,
            roster_locked: true,
            deposits: Vec::new(),
            agreements: Vec::new(),
            pending: None,
            roles: mush_economy::ContractRoles::default(),
            real_deadline_extension_secs: 0,
            paused_real_remaining_secs: None,
            revision: 1,
        }
    }

    fn debt_of(id: u64, debtor: PrincipalId) -> Obligation {
        Obligation {
            id: mush_economy::ObligationId(id),
            debtor,
            creditor: PrincipalId::Object(ObjId(999)),
            debit_account: AccountId(1),
            credit_account: AccountId(2),
            amount: Amount::from_minor(1_000),
            schedule: mush_economy::EconomicSchedule::new(
                mush_economy::EconomicClock::WorldIc,
                100,
                None,
                mush_economy::MAX_CATCH_UP_CAP,
            ),
            grace: mush_economy::GracePolicy::new(mush_economy::PLAYER_OWED_MIN_GRACE),
            status: ObligationStatus::Active,
            minted_by: None,
            periods_settled: 0,
            history: Vec::new(),
            missed_total: 0,
            settled_total: 0,
            service_terms: None,
            forgiven_total: 0,
            suspensions: BTreeSet::new(),
            notify_on_success: false,
            cause: mush_economy::ObligationCause::Ruleset {
                namespace: SmolStr::new("test"),
            },
            arrears: None,
            revision: 1,
        }
    }

    #[test]
    fn a_debt_in_grace_says_which_clock_its_deadline_is_on() -> TestResult {
        let grace = ObligationStatus::Grace {
            missed: 2,
            deadline: mush_economy::EconomicDeadline::real(500),
        };
        check_eq!(
            obligation_status_fields(&grace),
            ("grace", 2, Some(json!({ "clock": "utc", "at": 500 })))
        );
        Ok(())
    }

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
