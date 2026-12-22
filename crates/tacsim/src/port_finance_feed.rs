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

use std::collections::BTreeMap;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::{
    Account, AccountId, AccountStatus, Amount, ContractState, EconomicContract, EconomicVisibility,
    EconomyStore, InstrumentId, Obligation, ObligationStatus,
};
use mush_market::{HISTORY_PERIODS, MarketId, MarketStore, PriceSeries, PriceSide};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::{
    check_keyframe_size, decode_closed_params, format_price, resolve_actor_venue,
};
use crate::economy::CREDIT;
use crate::port::board::money;
use crate::port::coop::{Enrolment, EnrolmentStatus, port_name, share_words};
use crate::port::credit::own_account;
use crate::port::market::port_of_venue;
use crate::store::TacsimStore;

/// Pulled panel feed returning live credit accounts, Co-op statement, obligations,
/// contracts, 24-week price history, and venue order-book depth.
pub const PORT_FINANCE_FEED: &str = "port.finance";

/// Schema version for `port.finance`.
pub const PORT_FINANCE_SCHEMA_VERSION: u32 = 1;

/// Maximum outbound keyframe byte size for `port.finance`.
const MAX_FINANCE_KEYFRAME_BYTES: usize = 128 * 1024;
/// Maximum visible accounts included in one frame.
const MAX_ACCOUNTS: usize = 32;
/// Maximum obligations included in one frame.
const MAX_OBLIGATIONS: usize = 48;
/// Maximum contracts included in one frame.
const MAX_CONTRACTS: usize = 48;
/// Maximum 24-week price history series included when no `good` filter is set.
const MAX_HISTORY_SERIES: usize = 24;
/// Maximum distinct goods in order-book depth when no `good` filter is set.
const MAX_DEPTH_GOODS: usize = 24;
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
    include_terminal_contracts: Option<bool>,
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
        let parsed: PortFinanceParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        let good_filter = validate_good_filter(parsed.good, BAD_QUERY)?;
        let data = build_port_finance_frame(
            w,
            actor,
            good_filter.as_deref(),
            parsed.include_terminal_contracts.unwrap_or(false),
        );
        check_keyframe_size(
            &data,
            MAX_FINANCE_KEYFRAME_BYTES,
            "Port finance payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_FINANCE_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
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

fn obligation_status_fields(status: &ObligationStatus) -> (&'static str, u8, Option<i64>) {
    match status {
        ObligationStatus::Active => ("active", 0, None),
        ObligationStatus::Grace { missed, deadline } => ("grace", *missed, Some(deadline.at)),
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

fn build_accounts_and_credit(w: &World, actor: ObjId) -> (Option<Value>, Vec<Value>, i64) {
    let primary = own_account(w, actor);
    let primary_available_minor = primary
        .and_then(Account::available)
        .map_or(0, |a| a.minor().max(0));
    let credit_json = primary.map(|a| build_account_json(w, actor, a));

    let Some(economy) = w.module_state::<EconomyStore>() else {
        return (credit_json, Vec::new(), primary_available_minor);
    };
    let snap = economy.snapshot();
    let self_principal = PrincipalId::Object(actor);

    let mut accounts_json = Vec::new();
    for account in snap.accounts() {
        if accounts_json.len() >= MAX_ACCOUNTS {
            break;
        }
        let is_own = account.owner == self_principal;
        let is_org_actor_views = matches!(account.owner, PrincipalId::Organization(_))
            && mush_economy::may_view_account(w, actor, account.id);
        if is_own || is_org_actor_views {
            accounts_json.push(build_account_json(w, actor, account));
        }
    }
    (credit_json, accounts_json, primary_available_minor)
}

fn build_coop_json(w: &World, enrolment: &Enrolment, available_minor: i64) -> Value {
    let buyout_gap_minor = enrolment
        .buyout_minor
        .saturating_sub(available_minor)
        .max(0);
    json!({
        "status": enrolment_status_label(enrolment.status),
        "hull_id": enrolment.hull.to_string(),
        "hull_name": enrolment.name.as_str(),
        "mark": enrolment.mark.as_str(),
        "port_entry": enrolment.entry.as_str(),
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
        "enrolled_at": enrolment.enrolled_at,
        "leased_at": enrolment.leased_at,
        "buyout_contract_id": enrolment.buyout,
        "ended_at": enrolment.ended_at,
    })
}

fn actor_acts_for_or_is(w: &World, actor: ObjId, principal: &PrincipalId) -> bool {
    if principal == &PrincipalId::Object(actor) {
        return true;
    }
    matches!(principal, PrincipalId::Organization(_)) && mush_economy::acts_for(w, actor, principal)
}

/// An account number, when `actor` may view the account; `@obligation/list` prints "an account"
/// otherwise. Being a party to a debt gives no standing over the other side's account (B-497).
fn shown_account(w: &World, actor: ObjId, id: AccountId) -> Option<u64> {
    mush_economy::may_view_account(w, actor, id).then_some(id.0)
}

fn build_obligations_json(w: &World, actor: ObjId) -> Vec<Value> {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let credit_inst = InstrumentId::new(CREDIT);
    let mut rows: Vec<&Obligation> = economy
        .snapshot()
        .obligations()
        .filter(|o| {
            !matches!(
                o.status,
                ObligationStatus::Satisfied | ObligationStatus::Cancelled
            ) && (actor_acts_for_or_is(w, actor, &o.debtor)
                || actor_acts_for_or_is(w, actor, &o.creditor))
        })
        .collect();
    rows.sort_by_key(|o| o.id.0);

    rows.into_iter()
        .take(MAX_OBLIGATIONS)
        .map(|o| {
            let role = if actor_acts_for_or_is(w, actor, &o.debtor) {
                "debtor"
            } else {
                "creditor"
            };
            let (status, grace_missed, grace_deadline_at) = obligation_status_fields(&o.status);
            json!({
                "id": o.id.0,
                "role": role,
                "status": status,
                "amount_minor": o.amount.minor(),
                "amount_text": format_price(w, credit_inst.as_ref(), o.amount),
                "debit_account_id": shown_account(w, actor, o.debit_account),
                "credit_account_id": shown_account(w, actor, o.credit_account),
                "grace_missed": grace_missed,
                "grace_deadline_at": grace_deadline_at,
            })
        })
        .collect()
}

fn build_contracts_json(w: &World, actor: ObjId, include_terminal: bool) -> Vec<Value> {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return Vec::new();
    };
    let is_staff = mush_atlas::is_staff(w, actor);
    let mut rows: Vec<&EconomicContract> = economy
        .snapshot()
        .contracts()
        .filter(|c| {
            if !include_terminal && c.state.is_terminal() {
                return false;
            }
            if matches!(c.consent.visibility, EconomicVisibility::Staff) && !is_staff {
                return false;
            }
            c.consent
                .parties
                .iter()
                .any(|p| actor_acts_for_or_is(w, actor, p))
        })
        .collect();
    rows.sort_by_key(|c| std::cmp::Reverse(c.id.0));

    rows.into_iter()
        .take(MAX_CONTRACTS)
        .map(|c| {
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
                "deadline_at": c.consent.deadline.map(|d| d.at),
            })
        })
        .collect()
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
) -> Vec<Value> {
    let Some(venue) = venue else {
        return Vec::new();
    };
    let Some(market_store) = w.module_state::<MarketStore>() else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for series in market_store.history_for_venue(venue) {
        let code = series.catalog.code.as_str();
        if let Some(wanted) = good_filter
            && code != wanted
        {
            continue;
        }
        if out.len() >= MAX_HISTORY_SERIES {
            break;
        }
        let latest_ask = series.latest(PriceSide::Ask);
        let latest_bid = series.latest(PriceSide::Bid);
        let periods: Vec<Value> = series
            .periods
            .iter()
            .map(|p| {
                json!({
                    "period": p.period,
                    "ask_minor": p.ask.map(|a| a.price.minor()),
                    "ask_factor_permille": p.ask.map(|a| a.factor_permille),
                    "bid_minor": p.bid.map(|b| b.price.minor()),
                    "bid_factor_permille": p.bid.map(|b| b.factor_permille),
                })
            })
            .collect();
        out.push(json!({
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
        }));
    }
    out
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
) -> Vec<Value> {
    let Some(venue) = venue else {
        return Vec::new();
    };
    let Some(market_store) = w.module_state::<MarketStore>() else {
        return Vec::new();
    };
    let now_utc = w.now();
    let mut books: BTreeMap<String, GoodDepthBook> = BTreeMap::new();

    for l in market_store.live_listings() {
        if &l.market != venue || l.quantity == 0 || mush_market::listing_lapsed(l, now_utc) {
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

    let mut out = Vec::new();
    for (code, book) in books.into_iter().take(MAX_DEPTH_GOODS) {
        let mut ask_cum: u64 = 0;
        let asks: Vec<Value> = book
            .asks
            .into_iter()
            .take(MAX_DEPTH_TIERS_PER_SIDE)
            .map(|(unit_minor, tier)| {
                ask_cum = ask_cum.saturating_add(tier.qty);
                json!({
                    "unit_price_minor": unit_minor,
                    "price_text": tier.price_text,
                    "qty": tier.qty,
                    "cumulative_qty": ask_cum,
                    "listing_count": tier.listing_count,
                })
            })
            .collect();

        let mut bid_cum: u64 = 0;
        let bids: Vec<Value> = book
            .bids
            .into_iter()
            .rev()
            .take(MAX_DEPTH_TIERS_PER_SIDE)
            .map(|(unit_minor, tier)| {
                bid_cum = bid_cum.saturating_add(tier.qty);
                json!({
                    "unit_price_minor": unit_minor,
                    "price_text": tier.price_text,
                    "qty": tier.qty,
                    "funded_qty": tier.funded_qty,
                    "cumulative_qty": bid_cum,
                    "listing_count": tier.listing_count,
                })
            })
            .collect();

        let best_ask_minor = asks.first().and_then(|v| v["unit_price_minor"].as_i64());
        let best_bid_minor = bids.first().and_then(|v| v["unit_price_minor"].as_i64());
        let spread_minor = match (best_ask_minor, best_bid_minor) {
            (Some(a), Some(b)) => Some(a.saturating_sub(b)),
            _ => None,
        };

        out.push(json!({
            "good": code.as_str(),
            "good_label": good_label(store, &code),
            "best_ask_minor": best_ask_minor,
            "best_bid_minor": best_bid_minor,
            "spread_minor": spread_minor,
            "asks": asks,
            "bids": bids,
        }));
    }
    out
}

/// Build the structured `port.finance` keyframe JSON for `actor`.
#[must_use]
pub fn build_port_finance_frame(
    w: &World,
    actor: ObjId,
    good_filter: Option<&str>,
    include_terminal_contracts: bool,
) -> Value {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return json!({
            "schema": { "id": PORT_FINANCE_FEED, "version": PORT_FINANCE_SCHEMA_VERSION },
            "enabled": false,
        });
    };
    if !store.enabled() {
        return json!({
            "schema": { "id": PORT_FINANCE_FEED, "version": PORT_FINANCE_SCHEMA_VERSION },
            "enabled": false,
        });
    }

    let now_ic = w.world_ic_now().at;
    let now_utc = w.now();
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let venue_port_label = venue
        .as_ref()
        .and_then(|v| port_of_venue(w, v))
        .map(|(def, _)| port_name(def));

    let (credit_json, accounts_json, primary_available_minor) = build_accounts_and_credit(w, actor);
    let coop_json = store
        .enrolment_of(actor)
        .map(|e| build_coop_json(w, e, primary_available_minor));
    let obligations_json = build_obligations_json(w, actor);
    let contracts_json = build_contracts_json(w, actor, include_terminal_contracts);
    let market_history_json = build_market_history_json(w, store, venue.as_ref(), good_filter);
    let order_depth_json = build_order_depth_json(w, store, actor, venue.as_ref(), good_filter);

    json!({
        "schema": { "id": PORT_FINANCE_FEED, "version": PORT_FINANCE_SCHEMA_VERSION },
        "enabled": true,
        "venue": venue.as_ref().map(MarketId::as_str),
        "port_name": venue_port_label,
        "aboard_docked_port": aboard_docked_port,
        "now_ic": now_ic,
        "now_utc": now_utc,
        "history_window_periods": HISTORY_PERIODS,
        "good_filter": good_filter,
        "credit": credit_json,
        "accounts": accounts_json,
        "coop": coop_json,
        "obligations": obligations_json,
        "contracts": contracts_json,
        "market_history": market_history_json,
        "order_depth": order_depth_json,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::coop::ENROLMENT_SCHEMA;
    use mush_core::{AccountId as GatewayAccountId, Flags, ObjKind};
    use mush_economy::CatalogRef;
    use mush_market::{PricePeriod, SidePoint};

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
        let alice_frame = build_port_finance_frame(w, alice, None, false);
        check_eq!(alice_frame["enabled"], json!(true));
        check_eq!(alice_frame["history_window_periods"], json!(24));
        check_eq!(alice_frame["coop"]["status"], json!("active"));
        check_eq!(alice_frame["coop"]["hull_name"], json!("Salt Moth"));
        check_eq!(alice_frame["coop"]["share_words"], json!("a quarter"));
        check_eq!(alice_frame["coop"]["buyout_minor"], json!(12_000_000));
        check_eq!(alice_frame["coop"]["buyout_gap_minor"], json!(12_000_000));
        check_eq!(alice_frame["coop"]["sales"], json!(4));
        check_eq!(alice_frame["coop"]["shares_minor"], json!(200_000));

        // Bob must never see Alice's enrollment.
        let bob_frame = build_port_finance_frame(w, bob, None, false);
        check_eq!(bob_frame["coop"], Value::Null);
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
