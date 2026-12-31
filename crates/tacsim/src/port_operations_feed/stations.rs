//! The `stations` section of `port.operations`: the reader's billets, as `+stations` lists them.

use mush_core::{HookReadContext, ObjId, World};
use mush_sim::billets::{Billet, BilletGates, Billets, billets_of, gates_of};
use serde_json::{Value, json};

use super::gate_json;
use crate::port::coop::name_of;
use crate::port_feed_wire::{NO_CAP, capped, merged};

/// One station that the reader has a seat at, or directs a crew member at.
fn build_station_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    billet: &Billet,
) -> Value {
    let gates = ctx.map(|ctx| {
        let perceives = |observer, subject| ctx.can_perceive(observer, subject);
        gates_of(w, &perceives, actor, billet)
    });
    let (focus, hand_off, release) = gates.map_or((None, None, None), |gates| {
        let BilletGates {
            focus,
            hand_off,
            release,
        } = gates;
        (Some(focus), Some(hand_off), Some(release))
    });
    let row = json!({
        "unit_id": billet.unit.to_string(),
        "unit_name": name_of(w, billet.unit),
        "station": billet.station.as_str(),
        "role": billet.role.as_deref(),
        "is_focused": billet.focused,
        "directs_id": billet.directs.map(|npc| npc.to_string()),
        "directs_name": billet.directs.map(|npc| name_of(w, npc)),
    });
    let row = merged(row, gate_json("focus", focus));
    let row = merged(row, gate_json("handoff", hand_off));
    merged(row, gate_json("release", release))
}

/// The reader's own billets, by unit and station, then the seat of the crew member they direct.
pub(super) fn build_stations_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
) -> Value {
    let Billets { rows, total } = billets_of(w, actor);
    let shown = rows.len();
    let list = capped(rows, NO_CAP, |billet| {
        build_station_json(ctx, w, actor, &billet)
    });
    // The walk of the billets has a cap of its own.
    merged(list, json!({ "total": total, "truncated": shown < total }))
}
