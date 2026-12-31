//! **Structured port trade feed** (`port.trade`).
//!
//! Pull-only panel feed for graphical 3D clients (such as the Unity URP
//! client), served exclusively over authenticated WebSocket `PanelSubscribe`
//! queries (working identically in all-in-one `mushd` and split
//! `mush-gateway` + `mush-server` deployments): structured port venue (gated by
//! [`PortVenueGate`]), actor liquid credit balance (via [`own_account`]),
//! paginated visible market asks/bids with post-spread execution prices and
//! funding flags (via [`mush_market::summarize_listing`]), open buyer quotes for
//! correlated purchase confirmation, own-hull stowage gauges, and contextual
//! berth / simulator rosters.
//!
//! Does not end in a suffix auto-subscribed by the web SPA or SSH TUI
//! (`.vitals`, `.view`, `.unit`, `.sheet`, `.roll`, `.chart`, `.map`,
//! `.market`), so existing clients ignore it unless they explicitly query it.

mod berth;
mod listings;
mod locker;
mod market_bulletins;
mod open_quotes;
mod ship;
mod shops;
mod simulator;
mod simulator_history;

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{HookReadContext, ObjId, QueryHandler, World};
use mush_economy::{Amount, EconomyStore, InstrumentId};
use mush_market::MarketStore;
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use self::berth::build_berth_section;
use self::listings::build_listings_json;
pub(crate) use self::listings::party_of;
use self::locker::build_locker_section;
use self::market_bulletins::build_bulletins_section;
use self::open_quotes::build_open_quotes_json;
use self::ship::build_ship_json;
use self::shops::build_shops_json;
use self::simulator::build_simulator_section;
use self::simulator_history::build_simulator_history_section;
use crate::client_sync::{SCHEMA_VERSION, check_keyframe_size};
use crate::economy::CREDIT;
use crate::port::board::money;
use crate::port::coop::port_name;
use crate::port::credit::own_account;
use crate::port::market::{PortVenueGate, port_of_venue};
use crate::port::ship::{Berth, berth_of, hull_of_room};
use crate::port_feed_wire::{
    FeedFrame, Sections, decode_closed_params, disabled_frame, enabled_store,
};

/// Pulled panel feed returning structured port market listings, actor credits,
/// open buyer quotes, stowage gauges, and contextual berth/simulator rosters.
pub const PORT_TRADE_FEED: &str = "port.trade";
/// Maximum outbound keyframe byte size for `port.trade`.
const MAX_TRADE_KEYFRAME_BYTES: usize = 128 * 1024;

#[derive(Debug, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortTradeParams {
    #[serde(default)]
    after: Option<u64>,
    #[serde(default)]
    sections: Sections,
}

/// The sections that a request without a list gets, for the clients that are older than the list.
pub(crate) const TRADE_SECTIONS: [&str; 7] = [
    "listings",
    "open_quotes",
    "market_bulletins",
    "ship",
    "locker",
    "berth",
    "simulator",
];

/// The sections that are sent only to a client that names them, so that they make no older request
/// dearer.
pub(crate) const NAMED_SECTIONS: [&str; 1] = ["simulator_history"];

/// Register the `port.trade` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_TRADE_FEED)?);
    reg.query_handler(PORT_TRADE_FEED, Arc::new(PortTradeQuery))?;
    Ok(())
}

pub(crate) struct PortTradeQuery;

fn actor_credit_balance(w: &World, actor: ObjId) -> (i64, String) {
    let Some(economy) = w.module_state::<EconomyStore>() else {
        return (0, "0.00cr".to_owned());
    };
    let Some(instrument) = InstrumentId::new(CREDIT) else {
        return (0, "0.00cr".to_owned());
    };
    let available = own_account(w, actor)
        .and_then(mush_economy::Account::available)
        .unwrap_or(Amount::ZERO);
    let available_minor = available.minor().max(0);
    let text = mush_economy::render_amount(
        economy.snapshot(),
        &instrument,
        Amount::from_minor(available_minor),
    );
    (available_minor, text)
}

/// Resolve the market venue where `actor` can actually execute `Presence::Here`
/// trades (`PortVenueGate` excludes hull rooms, so no hull-room fallback is used).
pub(crate) fn resolve_actor_venue(
    w: &World,
    actor: ObjId,
) -> (Option<mush_market::MarketId>, Option<String>) {
    let Some(loc) = w.get(actor).and_then(|o| o.location) else {
        return (None, None);
    };
    use mush_market::VenueGate as _;
    if let Some(v) = PortVenueGate.venue_of_room(w, loc) {
        return (Some(v), None);
    }
    let docked_port_hint =
        hull_of_room(w, loc).and_then(|(view, _)| match berth_of(w, view.hull()) {
            Berth::Docked { def, .. } if !def.venue.as_str().is_empty() => Some(port_name(def)),
            _ => None,
        });
    (None, docked_port_hint)
}

pub(crate) fn format_price(w: &World, instrument: Option<&InstrumentId>, amount: Amount) -> String {
    if let (Some(economy), Some(inst)) = (w.module_state::<EconomyStore>(), instrument) {
        mush_economy::render_amount(economy.snapshot(), inst, amount)
    } else {
        money(w, amount)
    }
}

fn build_port_trade_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
    asked: PortTradeParams,
) -> Value {
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_TRADE_FEED, SCHEMA_VERSION);
    };
    let named = !asked.sections.left_out();
    let sections = asked.sections.or_all(&TRADE_SECTIONS);
    let (balance_minor, balance_text) = actor_credit_balance(w, actor);
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let port = venue.as_ref().and_then(|v| port_of_venue(w, v));
    let port_label = port.map(|(def, _)| port_name(def));
    let mut frame = FeedFrame::empty(&sections);
    let actor_room = w.get(actor).and_then(|o| o.location);
    let venue = venue.as_ref();
    let venue_word = venue.map(mush_market::MarketId::as_str);
    frame.put(
        "schema",
        json!({ "id": PORT_TRADE_FEED, "version": SCHEMA_VERSION }),
    );
    frame.put("enabled", json!(true));
    if named {
        frame.put("params", params.clone());
        frame.put_revisions(w, actor, PORT_TRADE_FEED, Some("balance"));
    }
    frame.put("venue", json!(venue_word));
    frame.put("port_name", json!(port_label));
    frame.put("aboard_docked_port", json!(aboard_docked_port));
    frame.put("balance_minor", json!(balance_minor));
    frame.put("balance_text", json!(balance_text));

    if sections.asks("listings") {
        let def = port.map(|(def, _)| def);
        let (listings, next_after) = build_listings_json(w, store, actor, venue, def, asked.after);
        frame.put("listings", json!(listings));
        frame.put("next_after", json!(next_after));
        frame.put("shops", json!(build_shops_json(w, port, actor_room)));
    }
    frame.section("open_quotes", || {
        let market = w.module_state::<MarketStore>();
        json!(market.map_or_else(Vec::new, |market| build_open_quotes_json(w, market, actor)))
    });
    frame.section("market_bulletins", || {
        build_bulletins_section(w, venue_word)
    });
    frame.section("ship", || {
        json!(build_ship_json(ctx, w, store, actor, actor_room, venue))
    });
    frame.section("locker", || {
        build_locker_section(ctx, w, store, actor, venue)
    });
    frame.section("berth", || build_berth_section(w, store, actor, actor_room));
    frame.section("simulator", || {
        build_simulator_section(w, actor, actor_room)
    });
    frame.section("simulator_history", || {
        build_simulator_history_section(w, actor)
    });
    frame.finish()
}

fn answer_port_trade(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port trade query.";
    let asked: PortTradeParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    asked
        .sections
        .check(&[&TRADE_SECTIONS[..], &NAMED_SECTIONS].concat(), BAD_QUERY)?;
    let data = build_port_trade_frame(ctx, w, actor, params, asked);
    check_keyframe_size(
        &data,
        MAX_TRADE_KEYFRAME_BYTES,
        "Port trade payload too large.",
    )?;
    Ok(OutputEvent::Panel {
        feed: SmolStr::new_static(PORT_TRADE_FEED),
        kind: PanelFrameKind::Keyframe,
        data,
    })
}

impl QueryHandler for PortTradeQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer_port_trade(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer_port_trade(Some(context), context.world(), actor, params)
    }
}
