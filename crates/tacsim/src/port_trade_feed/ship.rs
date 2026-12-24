//! The `ship` section of `port.trade`.

use mush_core::{HookReadContext, ObjId, World};
use mush_economy::Amount;
use serde_json::{Value, json};

use crate::port::board::money;
use crate::port::coop::{EnrolmentStatus, name_of, port_name};
use crate::port::ship::{
    Berth, berth_of, berth_state, hull_stowage_json, hull_view, may_view_stowage,
    resolve_actor_hull,
};
use crate::store::TacsimStore;

/// The ship that `actor` is aboard or acts from.
pub(super) fn build_ship_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    actor_room: Option<ObjId>,
    venue: Option<&mush_market::MarketId>,
) -> Option<Value> {
    let resolved = resolve_actor_hull(w, actor, actor_room, venue)?;
    let view = hull_view(w, resolved.hull)?;
    let berth = berth_of(w, resolved.hull);
    let docked_at = match berth {
        Berth::Docked { map, def } => Some((map.entry.to_string(), port_name(def))),
        Berth::UnderWay | Berth::Elsewhere => None,
    };
    let docked = docked_at.is_some();
    let (port_entry, port_name) = docked_at.unzip();
    let (sales, buyout_minor) = match resolved.charter_contract {
        Some(contract) => store
            .enrolment_for_lease(contract.0)
            .filter(|e| e.status == EnrolmentStatus::Active)
            .map_or((0_u32, 0_i64), |e| (e.sales, e.buyout_minor)),
        None => (0_u32, 0_i64),
    };
    // P2-TSW-45: only reveal itemized hold stowage to authorized crew/operators (never
    // visitors, passengers, stowaways, or held captives).
    let stowage = ctx
        .filter(|_| may_view_stowage(w, actor, resolved.hull))
        .and_then(|c| hull_stowage_json(c, w, store, actor, &view));
    let voyage = crate::port::voyage::passage_summary_json(w, resolved.hull);
    Some(json!({
        "hull_id": resolved.hull.to_string(),
        "hull_name": name_of(w, resolved.hull),
        "mark": view.row.mark,
        "unit": view.unit.to_string(),
        "class": view.class_word(),
        "docked": docked,
        "berth_state": berth_state(w, resolved.hull, &berth),
        "port": port_entry,
        "port_name": port_name,
        "standing": resolved.standing_word,
        "sales": sales,
        "buyout_minor": buyout_minor,
        "buyout_text": money(w, Amount::from_minor(buyout_minor)),
        "stowage": stowage,
        "voyage": voyage,
    }))
}
