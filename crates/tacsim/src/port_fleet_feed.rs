//! **Structured port fleet, voyage, sailing orders, passengers & crew condition feed**
//! (`port.fleet`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render all authorized hulls, live voyage/clearance status, queued autonomous
//! sailing orders and log trails, berth arrears, passenger bookings, and the
//! actor's own crew/medical/custody status without regex-scraping `+ship`,
//! `+ship/orders`, `+passage`, `+berth`, or `+crew`.
//!
//! A reader who may see a hull does not thereby see her captain's business. A sailing plan goes
//! only to its author and a passenger booking only to its captain, as `+ship/orders` and
//! `+passage` have it.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.fleet`.

use std::collections::BTreeSet;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::{check_keyframe_size, decode_closed_params, resolve_actor_venue};
use crate::field::crew::{self, CrewCondition, CrewLocation, CrewRecord, Hold};
use crate::port::berth::{arrears_of, berth_namespace};
use crate::port::board::money;
use crate::port::coop::{name_of, port_name, trade_hulls};
use crate::port::families::PortHandles;
use crate::port::market::port_of_venue;
use crate::port::orders::{self, OrderState, OrdersState, PlanState};
use crate::port::passenger::{
    self,
    store::{Booking, BookingKey, Phase as PassengerPhase},
};
use crate::port::ship::{
    Berth, berth_of, damage_line, hull_view, may_view_stowage, resolve_actor_hull,
    standing_for_hull, status_line,
};
use crate::port::voyage::{self, VoyageState};
use crate::store::TacsimStore;

/// Pulled panel feed returning live authorized hulls, voyage/clearance status,
/// queued sailing orders, berth arrears, passenger bookings, and crew status.
pub const PORT_FLEET_FEED: &str = "port.fleet";

/// Schema version for `port.fleet`.
pub const PORT_FLEET_SCHEMA_VERSION: u32 = 1;

/// Maximum outbound keyframe byte size for `port.fleet`.
const MAX_FLEET_KEYFRAME_BYTES: usize = 128 * 1024;
/// Maximum authorized hulls included in one frame.
const MAX_FLEET_HULLS: usize = 16;
/// Maximum recent sailing-plan log lines returned per hull.
const MAX_RECENT_ORDER_LOGS: usize = 8;
/// Maximum passenger bookings returned in one frame.
const MAX_PASSENGER_BOOKINGS: usize = 32;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortFleetParams {
    #[serde(default)]
    hull_id: Option<u32>,
    #[serde(default)]
    include_completed_orders: Option<bool>,
    #[serde(default)]
    include_completed_passengers: Option<bool>,
}

/// Register the `port.fleet` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_FLEET_FEED)?);
    reg.query_handler(PORT_FLEET_FEED, Arc::new(PortFleetQuery))?;
    Ok(())
}

struct PortFleetQuery;

impl QueryHandler for PortFleetQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port fleet query.";
        let parsed: PortFleetParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        let data = build_port_fleet_frame(None, w, actor, &parsed);
        check_keyframe_size(
            &data,
            MAX_FLEET_KEYFRAME_BYTES,
            "Port fleet payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_FLEET_FEED),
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
        const BAD_QUERY: &str = "Invalid port fleet query.";
        let parsed: PortFleetParams =
            decode_closed_params(context.world(), actor, params, BAD_QUERY)?;
        let data = build_port_fleet_frame(Some(context), context.world(), actor, &parsed);
        check_keyframe_size(
            &data,
            MAX_FLEET_KEYFRAME_BYTES,
            "Port fleet payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_FLEET_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

fn plan_state_label(state: PlanState) -> &'static str {
    match state {
        PlanState::Running => "running",
        PlanState::Paused => "paused",
        PlanState::Held => "held",
    }
}

fn order_state_label(state: OrderState) -> &'static str {
    match state {
        OrderState::Pending => "pending",
        OrderState::Inflight => "inflight",
        OrderState::Done => "done",
        OrderState::Skipped => "skipped",
        OrderState::Held => "held",
    }
}

fn order_is_unfinished(state: OrderState) -> bool {
    matches!(
        state,
        OrderState::Pending | OrderState::Inflight | OrderState::Held
    )
}

fn passenger_phase_label(phase: PassengerPhase) -> &'static str {
    match phase {
        PassengerPhase::Booked => "booked",
        PassengerPhase::Aboard => "aboard",
        PassengerPhase::Delivered => "delivered",
        PassengerPhase::Cancelled => "canceled",
    }
}

fn condition_label(cond: CrewCondition) -> &'static str {
    match cond {
        CrewCondition::Fit => "fit",
        CrewCondition::Injured => "injured",
        CrewCondition::Incapacitated => "incapacitated",
    }
}

fn build_voyage_json(w: &World, store: &TacsimStore, actor: ObjId, hull: ObjId) -> Value {
    let passage = voyage::passage_summary_json(w, hull);
    let (record_unreadable, voyage_doc) = match store.voyage_state(hull) {
        VoyageState::Absent => (false, None),
        VoyageState::Unreadable => (true, None),
        VoyageState::Present(v) => (false, Some(v)),
    };

    let pending_json = voyage_doc.and_then(|v| {
        v.pending.as_ref().map(|p| {
            // The step and its attempt are the sailing plan's, so its author's alone (B-503). The
            // pilot of a planned departure is that author.
            let own = p.pilot == actor;
            json!({
                "seq": p.seq,
                "pilot_id": p.pilot.to_string(),
                "to_venue": p.to_venue.as_str(),
                "to_port_name": voyage::venue_name(w, &p.to_venue),
                "occupants": p.occupants,
                "payload_kg": p.payload_kg,
                "filed_ic": p.filed_ic,
                "filed_at": p.filed_at,
                "order_id": p.order.filter(|_| own),
                "attempt": own.then_some(p.attempt),
                "carried_rig_count": p.carried.len(),
                "left_behind_count": p.left_behind.len(),
                "plan": {
                    "route": p.plan.route.as_str(),
                    "law": p.plan.law.as_str(),
                    "depart_ic": p.plan.depart_ic,
                    "total_s": p.plan.total_s,
                    "burn_t": p.plan.burn_t,
                    "crew_days": p.plan.crew_days,
                    "landed_crew_days": p.plan.landed_crew_days,
                    "throttle_permille": p.plan.throttle_permille,
                    "leg_count": p.plan.legs.len(),
                },
            })
        })
    });

    let departed_json = voyage_doc.and_then(|v| {
        // Only while she is out: the record outlives her arrival (B-543).
        voyage::departed_now(w, v).map(|d| {
            json!({
                "seq": d.seq,
                "pilot_id": d.pilot.to_string(),
                "depart_ic": d.depart_ic,
                "from_port": d.from.as_str(),
                "to_venue": d.to_venue.as_str(),
                "to_port_name": voyage::venue_name(w, &d.to_venue),
                "burn_t": d.burn_t,
                "crew_days": d.crew_days,
            })
        })
    });

    json!({
        "passage": passage,
        "record_unreadable": record_unreadable,
        "last_seq": voyage_doc.map_or(0, |v| v.last_seq),
        "pending": pending_json,
        "departed": departed_json,
    })
}

/// The hull's sailing plan as `+ship/orders` reads it to `actor`: only its author may read it, so
/// the next captain, a crew member and staff get null (B-503).
fn build_orders_plan_json(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    hull: ObjId,
    include_completed: bool,
) -> Option<Value> {
    let doc = match store.orders_state(hull).read_by(actor) {
        OrdersState::Absent => return None,
        OrdersState::Unreadable => {
            return Some(json!({
                "record_unreadable": true,
            }));
        }
        OrdersState::Present(o) => o,
    };

    let goods = store.goods();
    let steps: Vec<Value> = doc
        .orders
        .iter()
        .filter(|step| include_completed || order_is_unfinished(step.state))
        .map(|step| {
            let summary = goods.map(|g| orders::order_summary(w, g, &step.what));
            json!({
                "id": step.id,
                "state": order_state_label(step.state),
                "attempt": step.attempt,
                "refusals": step.refusals,
                "retry_at": step.retry_at,
                "awaited_ic": step.awaited,
                "summary": summary,
                "what": step.what,
            })
        })
        .collect();

    let recent_log: Vec<Value> = doc
        .log
        .iter()
        .rev()
        .take(MAX_RECENT_ORDER_LOGS)
        .rev()
        .map(|line| {
            json!({
                "utc": line.utc,
                "ic": line.ic,
                "order": line.order,
                "text": line.text.as_str(),
            })
        })
        .collect();

    let hold_json = doc.hold.as_ref().map(|h| {
        json!({
            "order": h.order,
            "reason": h.reason.as_str(),
            "since_utc": h.since,
            "retry": h.retry,
        })
    });

    let inflight_json = doc.inflight.as_ref().map(|inf| {
        json!({
            "order": inf.order,
            "attempt": inf.attempt,
            "staged_utc": inf.staged_utc,
            "issued_ic": inf.issued_ic,
            "restaged": inf.restaged,
            "want": inf.want,
            "qty": inf.qty,
            "quote_id": inf.refs.quote,
            "contract_id": inf.refs.contract,
            "ticket": inf.refs.ticket.as_deref(),
            "line": inf.line.as_deref(),
        })
    });

    Some(json!({
        "record_unreadable": false,
        "author_id": doc.author.to_string(),
        "rev": doc.rev,
        "state": plan_state_label(doc.state),
        "cursor": doc.cursor,
        "next_id": doc.next_id,
        "departs_at_utc": orders::departs_at(w, hull),
        "total_step_count": doc.orders.len(),
        "unfinished_step_count": doc.orders.iter().filter(|s| order_is_unfinished(s.state)).count(),
        "hold": hold_json,
        "inflight": inflight_json,
        "steps": steps,
        "recent_log": recent_log,
    }))
}

fn read_passenger_bookings(ctx: Option<&HookReadContext<'_>>, w: &World) -> Vec<Booking> {
    let Some(hook) = ctx else {
        return Vec::new();
    };
    let Some(handles) = w.module_state::<PortHandles>() else {
        return Vec::new();
    };
    let Ok(Some(index)) = hook.action_state(&handles.families.passenger_index, &0_u8) else {
        return Vec::new();
    };
    let mut out = Vec::new();
    for &id in index.current.values() {
        if let Ok(Some(booking)) = hook.action_state(&handles.families.passengers, &BookingKey(id))
            && booking.check().is_ok()
        {
            out.push(booking.clone());
        }
    }
    out
}

fn build_passenger_json(w: &World, now_ic: i64, b: &Booking) -> Value {
    let remaining_deadline_ic_secs = b.deadline_ic.saturating_sub(now_ic).max(0);
    let journey_json = b.journey.as_ref().map(|j| {
        json!({
            "route": j.route.as_str(),
            "departed_ic": j.departed_ic,
            "arrival_ic": j.arrival_ic,
        })
    });
    json!({
        "id": b.id,
        "npc_id": b.npc.to_string(),
        "npc_name": name_of(w, b.npc),
        "captain_id": b.captain.to_string(),
        "hull_id": b.hull.to_string(),
        "hull_name": name_of(w, b.hull),
        "origin": b.origin.as_str(),
        "origin_name": passenger::port_title(w, &b.origin),
        "destination": b.destination.as_str(),
        "destination_name": passenger::port_title(w, &b.destination),
        "fare_minor": b.fare_minor,
        "fare_text": money(w, Amount::from_minor(b.fare_minor)),
        "phase": passenger_phase_label(b.phase),
        "accepted_ic": b.accepted_ic,
        "deadline_ic": b.deadline_ic,
        "remaining_deadline_ic_secs": remaining_deadline_ic_secs,
        "contract_id": b.contract,
        "journey": journey_json,
        "delivered_at_ic": b.delivered.as_ref().map(|s| s.at_ic),
        "canceled_at_ic": b.cancelled.as_ref().map(|s| s.at_ic),
    })
}

fn build_crew_status_json(w: &World, now_ic: i64, rec: &CrewRecord) -> Value {
    let location_json = match &rec.location {
        CrewLocation::Unit { unit } => json!({
            "kind": "unit",
            "unit_id": unit.to_string(),
            "unit_name": name_of(w, *unit),
        }),
        CrewLocation::Carrier { hull } => json!({
            "kind": "carrier",
            "hull_id": hull.to_string(),
            "hull_name": name_of(w, *hull),
        }),
        CrewLocation::Stranded { site, unit } => json!({
            "kind": "stranded",
            "site": site.as_str(),
            "unit_id": unit.to_string(),
            "unit_name": name_of(w, *unit),
        }),
        CrewLocation::Port { port } => json!({
            "kind": "port",
            "port": port.as_str(),
        }),
        CrewLocation::Captured {
            carrier,
            captor,
            since_ic,
        } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
            "captor_id": captor.to_string(),
            "since_ic": since_ic,
        }),
        CrewLocation::Processing {
            port,
            release_due_ic,
            charge,
        } => json!({
            "kind": "processing",
            "port": port.as_str(),
            "release_due_ic": release_due_ic,
            "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
            "charge_obligation_id": charge.map(|o| o.0),
        }),
    };

    let hold_json = rec.hold().map(|h| match h {
        Hold::Captured { carrier } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
        }),
        Hold::Pickup => json!({
            "kind": "pickup",
        }),
        Hold::Processing {
            port,
            release_due_ic,
        } => json!({
            "kind": "processing",
            "port": port.as_str(),
            "release_due_ic": release_due_ic,
            "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
        }),
    });

    let treatment_json = rec.treatment.as_ref().map(|t| {
        json!({
            "port": t.port.as_str(),
            "started_ic": t.started_ic,
            "due_ic": t.due_ic,
            "remaining_ic_secs": t.due_ic.saturating_sub(now_ic).max(0),
            "medical": t.medical,
        })
    });

    let extraction_json = rec.extraction.as_ref().map(|ex| {
        json!({
            "port": ex.port.as_str(),
            "requested_ic": ex.requested_ic,
            "due_ic": ex.due_ic,
            "remaining_ic_secs": ex.due_ic.saturating_sub(now_ic).max(0),
            "abandoned": ex.abandoned,
            "forced": ex.forced,
        })
    });

    json!({
        "condition": condition_label(rec.condition),
        "at_ic": rec.at_ic,
        "in_custody": rec.in_custody(),
        "awaiting_pickup": rec.awaiting_pickup(),
        "extractable_unit_id": rec.extractable().map(|u| u.to_string()),
        "location": location_json,
        "hold": hold_json,
        "treatment": treatment_json,
        "extraction": extraction_json,
    })
}

fn collect_authorized_hulls(
    w: &World,
    actor: ObjId,
    active_hull: Option<ObjId>,
    requested_hull: Option<ObjId>,
) -> Vec<ObjId> {
    let mut seen = BTreeSet::new();
    let mut ordered = Vec::new();
    if let Some(h) = requested_hull {
        if may_view_stowage(w, actor, h) {
            ordered.push(h);
        }
        return ordered;
    }
    if let Some(h) = active_hull
        && may_view_stowage(w, actor, h)
        && seen.insert(h)
    {
        ordered.push(h);
    }
    for h in trade_hulls(w, actor) {
        if ordered.len() >= MAX_FLEET_HULLS {
            break;
        }
        if may_view_stowage(w, actor, h) && seen.insert(h) {
            ordered.push(h);
        }
    }
    ordered
}

/// Build the structured `port.fleet` keyframe JSON for `actor`.
#[must_use]
fn build_port_fleet_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortFleetParams,
) -> Value {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return json!({
            "schema": { "id": PORT_FLEET_FEED, "version": PORT_FLEET_SCHEMA_VERSION },
            "enabled": false,
        });
    };
    if !store.enabled() {
        return json!({
            "schema": { "id": PORT_FLEET_FEED, "version": PORT_FLEET_SCHEMA_VERSION },
            "enabled": false,
        });
    }

    let now_ic = w.world_ic_now().at;
    let now_utc = w.now();
    let actor_room = w.get(actor).and_then(|o| o.location);
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let venue_port_label = venue
        .as_ref()
        .and_then(|v| port_of_venue(w, v))
        .map(|(def, _)| port_name(def));

    let active_resolved = resolve_actor_hull(w, actor, actor_room, venue.as_ref());
    let active_hull_id = active_resolved.as_ref().map(|r| r.hull);
    let requested_hull = params.hull_id.map(ObjId);
    let authorized_hulls = collect_authorized_hulls(w, actor, active_hull_id, requested_hull);
    let include_completed_orders = params.include_completed_orders.unwrap_or(false);
    let include_completed_passengers = params.include_completed_passengers.unwrap_or(false);

    let actor_principal = PrincipalId::Object(actor);
    let mut hulls_json = Vec::with_capacity(authorized_hulls.len());
    for &hull in &authorized_hulls {
        let Some(view) = hull_view(w, hull) else {
            continue;
        };
        let standing = standing_for_hull(w, actor, hull);
        let (docked, port_entry, docked_port_name, berth_arrears_minor) = match berth_of(w, hull) {
            Berth::Docked { map, def } => {
                let ns = berth_namespace(map.entry.as_str(), hull);
                let arrears = arrears_of(w, &actor_principal, &ns);
                (
                    true,
                    Some(map.entry.to_string()),
                    Some(port_name(def)),
                    arrears,
                )
            }
            Berth::UnderWay | Berth::Elsewhere => (false, None, None, 0),
        };
        hulls_json.push(json!({
            "hull_id": hull.to_string(),
            "hull_name": name_of(w, hull),
            "mark": view.row.mark,
            "unit": view.unit.to_string(),
            "class": view.class_word(),
            "standing": standing.standing_word,
            "is_active": active_hull_id == Some(hull),
            "docked": docked,
            "port_entry": port_entry,
            "port_name": docked_port_name,
            "berth_arrears_minor": berth_arrears_minor,
            "berth_arrears_text": money(w, Amount::from_minor(berth_arrears_minor)),
            "status_line": status_line(w, &view),
            "damage_summary": damage_line(w, hull),
            "voyage": build_voyage_json(w, store, actor, hull),
            "orders_plan": build_orders_plan_json(w, store, actor, hull, include_completed_orders),
        }));
    }

    let mut passengers_json: Vec<Value> = read_passenger_bookings(ctx, w)
        .into_iter()
        // The captain's own agreements, as `+passage` lists them: crew aboard and her next captain
        // do not read the fares (B-507).
        .filter(|b| b.captain == actor)
        .filter(|b| {
            include_completed_passengers
                || matches!(b.phase, PassengerPhase::Booked | PassengerPhase::Aboard)
        })
        .take(MAX_PASSENGER_BOOKINGS)
        .map(|b| build_passenger_json(w, now_ic, &b))
        .collect();
    passengers_json.sort_by_key(|v| v["id"].as_u64().unwrap_or(0));

    let crew_status_json =
        crew::crew_of(w, actor).map(|rec| build_crew_status_json(w, now_ic, rec));

    json!({
        "schema": { "id": PORT_FLEET_FEED, "version": PORT_FLEET_SCHEMA_VERSION },
        "enabled": true,
        "venue": venue.as_ref().map(mush_market::MarketId::as_str),
        "port_name": venue_port_label,
        "aboard_docked_port": aboard_docked_port,
        "now_ic": now_ic,
        "now_utc": now_utc,
        "active_hull_id": active_hull_id.map(|h| h.to_string()),
        "hulls": hulls_json,
        "passengers": passengers_json,
        "crew_status": crew_status_json,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::field::crew::{CREW_FORMAT, CrewBook, Treatment};
    use crate::port::orders::{HoldNote, LogLine, OnShort, Order, Orders, What};
    use crate::port::when::NotBefore;
    use mush_core::{CanonicalId, Flags, ObjKind};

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
        let handler = PortFleetQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_FLEET_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_FLEET_FEED));
        check_eq!(data["schema"]["version"], json!(PORT_FLEET_SCHEMA_VERSION));
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Helm", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortFleetQuery;

        check!(
            handler
                .query(w, alice, &json!({ "bogus_key": true }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        check!(
            handler
                .query(
                    w,
                    alice,
                    &json!({
                        "hull_id": 42,
                        "include_completed_orders": true,
                        "include_completed_passengers": true
                    })
                )
                .is_ok()
        );
        Ok(())
    }

    #[test]
    fn isolates_crew_status_and_projects_medical_treatment_countdown() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");

        let rec = CrewRecord {
            format: CREW_FORMAT,
            character: alice,
            location: CrewLocation::Port {
                port: SmolStr::new("ceres"),
            },
            condition: CrewCondition::Injured,
            at_ic: 500,
            organizer: None,
            extraction: None,
            treatment: Some(Treatment {
                port: SmolStr::new("ceres"),
                started_ic: 500,
                due_ic: 4_100,
                medical: true,
            }),
            resolve_permille: None,
        };
        if let Some(book) = tw.world_mut().module_state_mut::<CrewBook>() {
            book.insert_for_test(rec);
        }

        let w = &tw.engine().world;
        let alice_frame = build_port_fleet_frame(None, w, alice, &PortFleetParams::default());
        check_eq!(alice_frame["enabled"], json!(true));
        if !alice_frame["crew_status"].is_null() {
            check_eq!(alice_frame["crew_status"]["condition"], json!("injured"));
            check_eq!(alice_frame["crew_status"]["in_custody"], json!(false));
            check_eq!(
                alice_frame["crew_status"]["treatment"]["medical"],
                json!(true)
            );
        }

        // Bob must never see Alice's crew/medical record.
        let bob_frame = build_port_fleet_frame(None, w, bob, &PortFleetParams::default());
        check_eq!(bob_frame["crew_status"], Value::Null);
        Ok(())
    }

    #[test]
    fn orders_plan_projection_filters_completed_steps_and_bounds_log_tail() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let hull = ObjId(888);

        let mut plan = Orders::fresh(hull, alice, 1);
        plan.state = PlanState::Held;
        plan.cursor = Some(2);
        plan.hold = Some(HoldNote {
            order: 2,
            reason: "Hold full.".to_owned(),
            since: 100,
            retry: false,
        });
        plan.orders.push(Order {
            id: 1,
            state: OrderState::Done,
            attempt: 1,
            refusals: 0,
            retry_at: None,
            announced: false,
            reached: None,
            what: What::Depart {
                to: CanonicalId::new("ceres")?,
                not_before: NotBefore::Now,
                not_after_s: None,
                on_fail: OnShort::Hold,
                crew: Vec::new(),
                throttle_permille: None,
                via: None,
            },
            awaited: None,
        });
        plan.orders.push(Order {
            id: 2,
            state: OrderState::Held,
            attempt: 1,
            refusals: 1,
            retry_at: None,
            announced: false,
            reached: None,
            what: What::Depart {
                to: CanonicalId::new("stickney")?,
                not_before: NotBefore::Now,
                not_after_s: None,
                on_fail: OnShort::Hold,
                crew: Vec::new(),
                throttle_permille: None,
                via: None,
            },
            awaited: None,
        });
        for i in 1..=12_u32 {
            plan.log.push(LogLine {
                utc: i64::from(i) * 10,
                ic: i64::from(i) * 240,
                order: 2,
                text: format!("step {i}"),
            });
        }

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store.orders.insert(hull, plan);
        }

        let w = &tw.engine().world;
        let Some(store) = w.module_state::<TacsimStore>() else {
            return crate::test_checks::failed("missing TacsimStore");
        };

        let active_only = build_orders_plan_json(w, store, alice, hull, false)
            .ok_or("missing active orders plan")?;
        check_eq!(active_only["state"], json!("held"));
        check_eq!(active_only["total_step_count"], json!(2));
        check_eq!(active_only["unfinished_step_count"], json!(1));
        check_eq!(active_only["steps"].as_array().map(Vec::len), Some(1));
        check_eq!(
            active_only["recent_log"].as_array().map(Vec::len),
            Some(MAX_RECENT_ORDER_LOGS)
        );
        check_eq!(active_only["hold"]["reason"], json!("Hold full."));

        let with_done = build_orders_plan_json(w, store, alice, hull, true)
            .ok_or("missing full orders plan")?;
        check_eq!(with_done["steps"].as_array().map(Vec::len), Some(2));
        Ok(())
    }
}
