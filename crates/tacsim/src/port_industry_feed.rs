//! **Structured port industry, works, yard & bay feed** (`port.industry`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render live works/yard facility capacity, recipe bills, active player work
//! orders, escrow shortfalls, and authorized hull bay/repair state without
//! regex-scraping prose output from `+works`, `+yard`, or `+bay`.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.industry`.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_industry::{FacilityRecord, WorkOrder, WorkOrderId, WorkOrderState};
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, PanelFrameKind, RichText};
use serde::Deserialize;
use serde_json::{Value, json};
use smol_str::SmolStr;

use crate::client_sync::{check_keyframe_size, decode_closed_params, resolve_actor_venue};
use crate::port::bay_work::{self, BayHullState, OrderStatus};
use crate::port::board::money;
use crate::port::coop::{name_of, port_name};
use crate::port::market::port_of_venue;
use crate::port::ship::{Berth, berth_of, hull_view, may_view_stowage, resolve_actor_hull};
use crate::port::works::{
    self, Close, DAY_SECS, Front, MAX_OPEN_CONTRACTS_PER_ACTOR, STORAGE_GRACE_SECS, WorksContract,
    YARD_HEAVY_CAPABILITY,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live port works/yard facilities, actor orders,
/// escrow delivery shortfalls, and authorized hull bay repair state.
pub const PORT_INDUSTRY_FEED: &str = "port.industry";

/// Schema version for `port.industry`.
pub const PORT_INDUSTRY_SCHEMA_VERSION: u32 = 1;

/// Maximum outbound keyframe byte size for `port.industry`.
const MAX_INDUSTRY_KEYFRAME_BYTES: usize = 128 * 1024;
/// Maximum open contracts included in one frame.
const MAX_OPEN_ORDERS: usize = 64;
/// Maximum recent closed contracts included when `include_closed` is requested.
const MAX_CLOSED_ORDERS: usize = 16;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortIndustryParams {
    #[serde(default)]
    include_closed: Option<bool>,
}

/// Register the `port.industry` pulled panel feed and query handler.
///
/// # Errors
///
/// [`ModError`] if the feed or query handler name is already taken.
pub fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    drop(reg.panel_feed(PORT_INDUSTRY_FEED)?);
    reg.query_handler(PORT_INDUSTRY_FEED, Arc::new(PortIndustryQuery))?;
    Ok(())
}

struct PortIndustryQuery;

impl QueryHandler for PortIndustryQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        const BAD_QUERY: &str = "Invalid port industry query.";
        let parsed: PortIndustryParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
        let data =
            build_port_industry_frame(None, w, actor, parsed.include_closed.unwrap_or(false));
        check_keyframe_size(
            &data,
            MAX_INDUSTRY_KEYFRAME_BYTES,
            "Port industry payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_INDUSTRY_FEED),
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
        const BAD_QUERY: &str = "Invalid port industry query.";
        let parsed: PortIndustryParams =
            decode_closed_params(context.world(), actor, params, BAD_QUERY)?;
        let data = build_port_industry_frame(
            Some(context),
            context.world(),
            actor,
            parsed.include_closed.unwrap_or(false),
        );
        check_keyframe_size(
            &data,
            MAX_INDUSTRY_KEYFRAME_BYTES,
            "Port industry payload too large.",
        )?;
        Ok(OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_INDUSTRY_FEED),
            kind: PanelFrameKind::Keyframe,
            data,
        })
    }
}

fn good_label(store: &TacsimStore, good: &CanonicalId) -> String {
    store
        .goods()
        .and_then(|g| g.good(good))
        .map_or_else(|| good.as_str().to_owned(), |row| row.label.clone())
}

fn money_opt(w: &World, minor: Option<u64>) -> (Option<i64>, Option<String>) {
    let Some(m) = minor.and_then(|v| i64::try_from(v).ok()) else {
        return (None, None);
    };
    (Some(m), Some(money(w, Amount::from_minor(m))))
}

fn build_facility_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    front: Front,
    facility: &FacilityRecord,
) -> Value {
    let quarantined = w
        .module_state::<mush_industry::IndustryStore>()
        .is_some_and(|s| s.is_facility_quarantined(facility.object()));
    let free_slots = if quarantined {
        0
    } else {
        ctx.map_or_else(
            || u64::from(facility.maximum_slots()),
            |c| works::slots_free_in(c, w, facility),
        )
    };
    let capabilities: Vec<&str> = facility
        .capabilities()
        .iter()
        .map(CanonicalId::as_str)
        .collect();
    let is_heavy_yard = capabilities.contains(&YARD_HEAVY_CAPABILITY);
    let may_order = mush_industry::may_order(w, actor, facility);
    let (booking_fee_minor, booking_fee_text) = money_opt(w, facility.booking_fee_minor());
    let (daily_cost_minor, daily_cost_text) = money_opt(
        w,
        facility
            .cost()
            .map(mush_industry::FacilityCostDef::daily_cost_minor),
    );
    let max_order_qty: u32 = if front == Front::Yard { 1 } else { 100 };

    let mut recipes = Vec::new();
    for (recipe, pinned) in works::menu(w, facility) {
        let units = pinned.work_units();
        let (fee_minor, fee_text) = money_opt(w, facility.fee_minor(units));
        let requires_heavy_yard = pinned
            .requires()
            .iter()
            .any(|cap| cap.as_str() == YARD_HEAVY_CAPABILITY);
        let inputs: Vec<Value> = works::bill_with_parts(w, &pinned, 1)
            .into_iter()
            .map(|line| {
                json!({
                    "good": line.good.as_str(),
                    "good_label": good_label(store, &line.good),
                    "units": line.units,
                })
            })
            .collect();
        let outputs: Vec<Value> = pinned
            .outputs()
            .iter()
            .map(|line| {
                json!({
                    "good": line.commodity().as_str(),
                    "good_label": good_label(store, line.commodity()),
                    "units": line.units(),
                })
            })
            .collect();
        recipes.push(json!({
            "id": recipe.id().as_str(),
            "pack": recipe.pack().as_str(),
            "version": recipe.version(),
            "work_units": units,
            "ic_days": works::days_of(units),
            "max_order_qty": max_order_qty,
            "requires_heavy_yard": requires_heavy_yard,
            "fee_minor": fee_minor,
            "fee_text": fee_text,
            "booking_fee_minor": booking_fee_minor,
            "booking_fee_text": booking_fee_text,
            "inputs": inputs,
            "outputs": outputs,
        }));
    }

    json!({
        "front": front.word(),
        "facility_id": facility.object().to_string(),
        "name": name_of(w, facility.object()),
        "capabilities": capabilities,
        "is_heavy_yard": is_heavy_yard,
        "max_slots": facility.maximum_slots(),
        "free_slots": free_slots,
        "quarantined": quarantined,
        "may_order": may_order,
        "booking_fee_minor": booking_fee_minor,
        "booking_fee_text": booking_fee_text,
        "daily_cost_minor": daily_cost_minor,
        "daily_cost_text": daily_cost_text,
        "storage_grace_days": STORAGE_GRACE_SECS / DAY_SECS,
        "recipes": recipes,
    })
}

fn actor_may_view_contract(w: &World, actor: ObjId, c: &WorksContract) -> bool {
    if c.requester == actor {
        return true;
    }
    if matches!(c.beneficiary, PrincipalId::Organization(_))
        && mush_economy::acts_for(w, actor, &c.beneficiary)
    {
        return true;
    }
    false
}

fn close_label(close: Close) -> &'static str {
    match close {
        Close::Collected => "collected",
        Close::Cancelled => "canceled",
        Close::Seized => "seized",
        Close::Failed => "failed",
    }
}

fn work_order_in(ctx: &HookReadContext<'_>, w: &World, id: u64) -> Option<WorkOrder> {
    let (industry, _) = works::handles(w)?;
    ctx.action_state(&industry.work_orders, &WorkOrderId(id))
        .ok()
        .flatten()
        .cloned()
}

fn build_order_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    now_ic: i64,
    local_facilities: &[ObjId],
    c: &WorksContract,
) -> Value {
    let facility = works::facility_record(w, c.facility);
    let fee_risen = facility
        .as_ref()
        .is_some_and(|fac| works::fee_risen(fac, c));
    let work_order = ctx.and_then(|h| c.order.and_then(|id| work_order_in(h, w, id)));

    let mut bill_json = Vec::with_capacity(c.bill.len());
    let mut all_covered = true;
    for line in &c.bill {
        let delivered = ctx.map_or(0, |h| {
            crate::port_tick::read_pool_in(h, c.escrow(), &line.good).unwrap_or(0)
        });
        let shortfall = line.units.saturating_sub(delivered);
        if shortfall > 0 {
            all_covered = false;
        }
        bill_json.push(json!({
            "good": line.good.as_str(),
            "good_label": good_label(store, &line.good),
            "required": line.units,
            "delivered": delivered,
            "shortfall": shortfall,
        }));
    }

    let (phase, phase_text, progress_units, total_units) = if let Some(closed) = c.closed {
        let label = close_label(closed);
        (label, label.to_owned(), c.work_units, c.work_units)
    } else if let Some(order) = work_order.as_ref() {
        match order.state() {
            WorkOrderState::Draft => {
                if ctx.is_some() && all_covered {
                    (
                        "supplied",
                        "supplied, waiting for a slot".to_owned(),
                        0,
                        c.work_units,
                    )
                } else {
                    (
                        "booked",
                        "booked, awaiting materials".to_owned(),
                        0,
                        c.work_units,
                    )
                }
            }
            WorkOrderState::Ready | WorkOrderState::AwaitingApproval { .. } => {
                ("starting", "starting".to_owned(), 0, c.work_units)
            }
            WorkOrderState::Running | WorkOrderState::Interrupted { .. } => {
                let (done, total) = order
                    .schedule()
                    .map_or((0, c.work_units), |s| (s.progress_units(), s.total_units()));
                (
                    "running",
                    format!("running, {done} of {total} work units"),
                    done,
                    total,
                )
            }
            WorkOrderState::AwaitingDelivery => (
                "awaiting_delivery",
                "done, delivering".to_owned(),
                c.work_units,
                c.work_units,
            ),
            WorkOrderState::Completed { .. } => (
                "delivered",
                "delivered, ready to collect".to_owned(),
                c.work_units,
                c.work_units,
            ),
            WorkOrderState::Cancelled => ("canceled", "canceled".to_owned(), 0, c.work_units),
            WorkOrderState::Failed => ("failed", "failed".to_owned(), 0, c.work_units),
        }
    } else if c.delivered_ic.is_some() {
        (
            "delivered",
            "delivered, ready to collect".to_owned(),
            c.work_units,
            c.work_units,
        )
    } else {
        ("booked", "booked".to_owned(), 0, c.work_units)
    };

    let storage_grace_remaining_secs = c.delivered_ic.map(|del_ic| {
        del_ic
            .saturating_add(STORAGE_GRACE_SECS)
            .saturating_sub(now_ic)
            .max(0)
    });
    let at_current_port = local_facilities.contains(&c.facility);
    let settling = c.owed.is_some();
    let is_requester = c.requester == actor;
    let can_deliver =
        c.closed.is_none() && is_requester && at_current_port && !settling && phase == "booked";
    let can_collect = c.closed.is_none()
        && is_requester
        && at_current_port
        && !settling
        && matches!(phase, "delivered" | "canceled" | "failed");
    let cancel_past_half = total_units > 0 && progress_units.saturating_mul(2) > total_units;
    let can_cancel = c.closed.is_none()
        && is_requester
        && at_current_port
        && !settling
        && matches!(phase, "booked" | "supplied" | "starting" | "running")
        && !cancel_past_half;

    let (booking_minor, booking_text) = money_opt(w, Some(c.booking_minor));
    let (pinned_fee_minor, pinned_fee_text) = money_opt(w, c.fee_minor);

    json!({
        "id": c.id,
        "front": c.front.word(),
        "facility_id": c.facility.to_string(),
        "facility_name": name_of(w, c.facility),
        "at_current_port": at_current_port,
        "is_requester": is_requester,
        "is_house": c.house,
        "recipe": c.recipe.as_str(),
        "pack": c.pack.as_str(),
        "version": c.version,
        "quantity": c.quantity,
        "work_units": c.work_units,
        "ic_days": works::days_of(c.work_units),
        "booked_ic": c.booked_ic,
        "booking_minor": booking_minor,
        "booking_text": booking_text,
        "pinned_fee_minor": pinned_fee_minor,
        "pinned_fee_text": pinned_fee_text,
        "fee_risen": fee_risen,
        "stale": c.stale,
        "closed": c.closed.map(close_label),
        "phase": phase,
        "phase_text": phase_text,
        "progress_units": progress_units,
        "total_units": total_units,
        "delivered_ic": c.delivered_ic,
        "storage_days": c.storage_days,
        "storage_grace_remaining_secs": storage_grace_remaining_secs,
        "settling": settling,
        "can_deliver": can_deliver,
        "can_collect": can_collect,
        "can_cancel": can_cancel,
        "bill": bill_json,
    })
}

fn build_bay_json(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    now_ic: i64,
    actor_room: Option<ObjId>,
    venue: Option<&mush_market::MarketId>,
    port_id: Option<&CanonicalId>,
) -> Option<Value> {
    let resolved = resolve_actor_hull(w, actor, actor_room, venue)?;
    // Same P2-TSW-45 authorization gate as `port.trade`: never expose bay/repair internals
    // to passengers, visitors, stowaways, or captives.
    if !may_view_stowage(w, actor, resolved.hull) {
        return None;
    }
    let view = hull_view(w, resolved.hull)?;
    let (docked, docked_port) = match berth_of(w, resolved.hull) {
        Berth::Docked { map, .. } => (true, Some(map.entry.to_string())),
        Berth::UnderWay | Berth::Elsewhere => (false, None),
    };
    let under_sale = bay_work::under_sale(w, resolved.hull);
    let damage_summary = crate::port::ship::damage_line(w, resolved.hull);

    let (record_unreadable, bay_record) = match store.bay_hull(resolved.hull) {
        Some(BayHullState::Unreadable) => (true, None),
        Some(BayHullState::Present(rec)) => (false, Some(rec)),
        None => (false, None),
    };

    let berthed_json = bay_record.and_then(|rec| {
        rec.berth.as_ref().map(|b| {
            json!({
                "workshop_id": b.workshop.to_string(),
                "workshop_name": name_of(w, b.workshop),
                "carrier_id": b.carrier.map(|id| id.to_string()),
                "bay_room_id": b.bay_room.map(|id| id.to_string()),
                "at_ic": b.at_ic,
            })
        })
    });

    let active_order_json = bay_record.and_then(|rec| {
        rec.order.as_ref().map(|ord| {
            let remaining_ic_secs = if ord.status == OrderStatus::Open {
                Some(
                    ord.paused
                        .unwrap_or_else(|| ord.due_ic.saturating_sub(now_ic).max(0)),
                )
            } else {
                Some(0)
            };
            let jobs: Vec<Value> = ord
                .jobs
                .iter()
                .map(|j| {
                    json!({
                        "job": j.job,
                        "needs_facility": j.job.needs().word(),
                        "cost_minor": j.cost_minor,
                        "part_minor": j.part_minor,
                        "secs": j.secs,
                        "points": j.points,
                    })
                })
                .collect();
            json!({
                "seq": ord.seq,
                "status": ord.status,
                "right": ord.right,
                "facility_id": ord.facility.to_string(),
                "facility_class": ord.class.word(),
                "fee_minor": ord.fee_minor,
                "fee_text": money(w, Amount::from_minor(ord.fee_minor)),
                "started_ic": ord.started_ic,
                "due_ic": ord.due_ic,
                "remaining_ic_secs": remaining_ic_secs,
                "paused_remaining_ic_secs": ord.paused,
                "closed_ic": ord.closed_ic,
                "note": ord.note,
                "job_count": ord.jobs.len(),
                "jobs": jobs,
                "settling": ord.draw_act.is_some() && rec.owed.is_some(),
            })
        })
    });

    let bale_json = bay_record.and_then(|rec| {
        rec.bale.map(|b| {
            json!({
                "alloys_kg": b.alloys_kg,
                "fittings_kg": b.fittings_kg,
            })
        })
    });

    let shop_bale_json = port_id.and_then(|pid| {
        store.shop_bale(pid).map(|sb| {
            json!({
                "port": sb.port.as_str(),
                "alloys_kg": sb.kg.alloys_kg,
                "fittings_kg": sb.kg.fittings_kg,
                "pending": sb.pending.is_some(),
            })
        })
    });

    Some(json!({
        "hull_id": resolved.hull.to_string(),
        "hull_name": name_of(w, resolved.hull),
        "mark": view.row.mark,
        "unit": view.unit.to_string(),
        "class": view.class_word(),
        "docked": docked,
        "port": docked_port,
        "standing": resolved.standing_word,
        "under_sale": under_sale,
        "damage_summary": damage_summary,
        "record_unreadable": record_unreadable,
        "scrapped_ic": bay_record.and_then(|r| r.scrapped_ic),
        "orders_total": bay_record.map_or(0, |r| r.orders),
        "settling": bay_record.is_some_and(|r| r.owed.is_some()),
        "repaired_kg": bay_record.map_or(0, |r| r.repaired_kg),
        "scrapped_kg": bay_record.map_or(0, |r| r.scrapped_kg),
        "loaded_kg": bay_record.map_or(0, |r| r.loaded_kg),
        "bale": bale_json,
        "berthed": berthed_json,
        "active_order": active_order_json,
        "shop_bale": shop_bale_json,
    }))
}

/// Build the structured `port.industry` keyframe JSON for `actor`.
#[must_use]
pub fn build_port_industry_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    include_closed: bool,
) -> Value {
    let Some(store) = w.module_state::<TacsimStore>() else {
        return json!({
            "schema": { "id": PORT_INDUSTRY_FEED, "version": PORT_INDUSTRY_SCHEMA_VERSION },
            "enabled": false,
        });
    };
    if !store.enabled() {
        return json!({
            "schema": { "id": PORT_INDUSTRY_FEED, "version": PORT_INDUSTRY_SCHEMA_VERSION },
            "enabled": false,
        });
    }

    let now_ic = w.world_ic_now().at;
    let actor_room = w.get(actor).and_then(|o| o.location);
    let (venue, aboard_docked_port) = resolve_actor_venue(w, actor);
    let venue_port_label = venue
        .as_ref()
        .and_then(|v| port_of_venue(w, v))
        .map(|(def, _)| port_name(def));

    let works_here = actor_room.and_then(|room| works::facility_at_room(w, room, Front::Works));
    let yard_here = actor_room.and_then(|room| works::facility_at_room(w, room, Front::Yard));
    let port_id = works_here
        .as_ref()
        .map(|(entry, _)| entry.clone())
        .or_else(|| yard_here.as_ref().map(|(entry, _)| entry.clone()));

    let mut local_facilities = Vec::new();
    let works_json = works_here.as_ref().map(|(_, fac)| {
        local_facilities.push(fac.object());
        build_facility_json(ctx, w, store, actor, Front::Works, fac)
    });
    let yard_json = yard_here.as_ref().map(|(_, fac)| {
        local_facilities.push(fac.object());
        build_facility_json(ctx, w, store, actor, Front::Yard, fac)
    });

    let all_contracts = store.works_contracts();
    let mut open_contracts: Vec<&WorksContract> = all_contracts
        .iter()
        .filter(|c| c.closed.is_none() && actor_may_view_contract(w, actor, c))
        .collect();
    open_contracts.sort_by_key(|c| (c.booked_ic, c.id));
    let open_count = open_contracts.len();

    let mut orders_json: Vec<Value> = open_contracts
        .into_iter()
        .take(MAX_OPEN_ORDERS)
        .map(|c| build_order_json(ctx, w, store, actor, now_ic, &local_facilities, c))
        .collect();

    if include_closed {
        let mut closed_contracts: Vec<&WorksContract> = all_contracts
            .iter()
            .filter(|c| c.closed.is_some() && actor_may_view_contract(w, actor, c))
            .collect();
        closed_contracts.sort_by_key(|a| std::cmp::Reverse((a.booked_ic, a.id)));
        for c in closed_contracts.into_iter().take(MAX_CLOSED_ORDERS) {
            orders_json.push(build_order_json(
                ctx,
                w,
                store,
                actor,
                now_ic,
                &local_facilities,
                c,
            ));
        }
    }

    let bay_json = build_bay_json(
        w,
        store,
        actor,
        now_ic,
        actor_room,
        venue.as_ref(),
        port_id.as_ref(),
    );

    json!({
        "schema": { "id": PORT_INDUSTRY_FEED, "version": PORT_INDUSTRY_SCHEMA_VERSION },
        "enabled": true,
        "venue": venue.as_ref().map(mush_market::MarketId::as_str),
        "port_id": port_id.as_ref().map(CanonicalId::as_str),
        "port_name": venue_port_label,
        "aboard_docked_port": aboard_docked_port,
        "now_ic": now_ic,
        "storage_grace_days": STORAGE_GRACE_SECS / DAY_SECS,
        "max_open_contracts": MAX_OPEN_CONTRACTS_PER_ACTOR,
        "open_contract_count": open_count,
        "facilities": {
            "works": works_json,
            "yard": yard_json,
        },
        "orders": orders_json,
        "bay": bay_json,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::bay_work::{Bale, BayHull, BayJob, BayOrder, FacilityClass, QuotedJob, Right};
    use crate::port::works::{Goods, WorksState};
    use mush_core::{Flags, ObjKind};
    use mush_tactics::unit::SectionId;

    type TestResult = Result<(), Box<dyn std::error::Error>>;

    fn sample_contract(
        id: u64,
        requester: ObjId,
        facility: ObjId,
        closed: Option<Close>,
    ) -> Result<WorksContract, Box<dyn std::error::Error>> {
        Ok(WorksContract {
            id,
            front: Front::Works,
            facility,
            escrow_crate: ObjId(500),
            requester,
            payer: PrincipalId::Object(requester),
            beneficiary: PrincipalId::Object(requester),
            account: 7,
            house: false,
            pack: CanonicalId::new("tacsim.recipes")?,
            version: 1,
            recipe: CanonicalId::new("industrial_parts")?,
            quantity: 2,
            bill: vec![Goods {
                good: CanonicalId::new("metals")?,
                units: 6,
            }],
            work_units: 48,
            booked_ic: 10_000,
            booking_minor: 5_000,
            order: Some(99),
            unbound: 0,
            delivered_ic: None,
            storage_days: 0,
            acts: 0,
            owed: None,
            closed,
            stale: false,
            fee_minor: Some(12_000),
        })
    }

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
    fn disabled_or_unwired_world_returns_enabled_false_schema_v1() -> TestResult {
        let mut tw = mush_testkit::TestWorld::new();
        let alice = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let handler = PortIndustryQuery;
        let Ok(OutputEvent::Panel { feed, kind, data }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected Panel output event");
        };
        check_eq!(feed.as_str(), PORT_INDUSTRY_FEED);
        check_eq!(kind, PanelFrameKind::Keyframe);
        check_eq!(data["schema"]["id"], json!(PORT_INDUSTRY_FEED));
        check_eq!(
            data["schema"]["version"],
            json!(PORT_INDUSTRY_SCHEMA_VERSION)
        );
        check_eq!(data["enabled"], json!(false));
        Ok(())
    }

    #[test]
    fn rejects_unknown_params_and_non_player_actors() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let thing = tw
            .world_mut()
            .create(ObjKind::Thing, "Crate", ObjId(1), None)?;
        let going_player = tw.spawn_player("GoingPlayer");
        if let Some(obj) = tw.world_mut().get_mut(going_player) {
            obj.flags.insert(Flags::GOING);
        }
        let w = &tw.engine().world;
        let handler = PortIndustryQuery;

        check!(
            handler
                .query(w, alice, &json!({ "unexpected_field": true }))
                .is_err()
        );
        check!(handler.query(w, thing, &json!({})).is_err());
        check!(handler.query(w, going_player, &json!({})).is_err());
        check!(handler.query(w, alice, &Value::Null).is_ok());
        Ok(())
    }

    #[test]
    fn isolates_works_contracts_by_actor_and_filters_closed_contracts() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let room = tw
            .world()
            .get(alice)
            .and_then(|o| o.location)
            .unwrap_or(ObjId(0));

        let alice_open = sample_contract(101, alice, room, None)?;
        let alice_closed = sample_contract(102, alice, room, Some(Close::Collected))?;
        let bob_open = sample_contract(201, bob, room, None)?;

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .works
                .insert(101, WorksState::Present(Box::new(alice_open)));
            store
                .works
                .insert(102, WorksState::Present(Box::new(alice_closed)));
            store
                .works
                .insert(201, WorksState::Present(Box::new(bob_open)));
        }

        let w = &tw.engine().world;
        let handler = PortIndustryQuery;

        let Ok(OutputEvent::Panel {
            data: alice_default,
            ..
        }) = handler.query(w, alice, &json!({}))
        else {
            return crate::test_checks::failed("expected alice default panel");
        };
        check_eq!(alice_default["enabled"], json!(true));
        check_eq!(alice_default["open_contract_count"], json!(1));
        let Some(orders) = alice_default["orders"].as_array() else {
            return crate::test_checks::failed("missing orders array");
        };
        check_eq!(orders.len(), 1);
        check_eq!(orders.first().map(|v| &v["id"]), Some(&json!(101)));
        check_eq!(
            orders.first().map(|v| &v["recipe"]),
            Some(&json!("industrial_parts"))
        );
        check_eq!(orders.first().map(|v| &v["quantity"]), Some(&json!(2)));
        check_eq!(orders.first().map(|v| &v["ic_days"]), Some(&json!(2)));
        check_eq!(
            orders.first().map(|v| &v["bill"][0]["good"]),
            Some(&json!("metals"))
        );
        check_eq!(
            orders.first().map(|v| &v["bill"][0]["required"]),
            Some(&json!(6))
        );

        let Ok(OutputEvent::Panel {
            data: alice_all, ..
        }) = handler.query(w, alice, &json!({ "include_closed": true }))
        else {
            return crate::test_checks::failed("expected alice include_closed panel");
        };
        let Some(all_orders) = alice_all["orders"].as_array() else {
            return crate::test_checks::failed("missing all_orders array");
        };
        check_eq!(all_orders.len(), 2);
        check_eq!(all_orders.first().map(|v| &v["id"]), Some(&json!(101)));
        check_eq!(all_orders.get(1).map(|v| &v["id"]), Some(&json!(102)));
        check_eq!(
            all_orders.get(1).map(|v| &v["closed"]),
            Some(&json!("collected"))
        );

        let Ok(OutputEvent::Panel { data: bob_data, .. }) =
            handler.query(w, bob, &json!({ "include_closed": true }))
        else {
            return crate::test_checks::failed("expected bob panel");
        };
        let Some(bob_orders) = bob_data["orders"].as_array() else {
            return crate::test_checks::failed("missing bob_orders array");
        };
        check_eq!(bob_orders.len(), 1);
        check_eq!(bob_orders.first().map(|v| &v["id"]), Some(&json!(201)));
        Ok(())
    }

    #[test]
    fn storage_grace_countdown_and_delivered_phase_project_accurately() -> TestResult {
        let mut tw = enabled_world();
        let alice = tw.spawn_player("Alice");
        let room = tw
            .world()
            .get(alice)
            .and_then(|o| o.location)
            .unwrap_or(ObjId(0));

        let mut delivered = sample_contract(301, alice, room, None)?;
        delivered.delivered_ic = Some(1_000);
        delivered.storage_days = 1;

        let mut bay_rec = BayHull::new(ObjId(777));
        bay_rec.bale = Some(Bale {
            alloys_kg: 450,
            fittings_kg: 220,
        });
        bay_rec.order = Some(BayOrder {
            seq: 1,
            requester: alice,
            right: Right::Title,
            facility: room,
            class: FacilityClass::Workshop,
            jobs: vec![QuotedJob {
                job: BayJob::Armor {
                    section: SectionId::new("bow")?,
                },
                cost_minor: 2_500,
                secs: 3_600,
                points: 10,
                part_minor: 0,
            }],
            fee_minor: 2_500,
            contract: None,
            munitions_vault: None,
            part_vault: None,
            goods: Vec::new(),
            store_goods: Vec::new(),
            store_vault: None,
            draw_act: None,
            bale_after: None,
            unit_revision: 1,
            started_ic: 100,
            due_ic: 3_700,
            status: OrderStatus::Open,
            closed_ic: None,
            note: None,
            paused: None,
            fee_terms: None,
        });

        if let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>() {
            store
                .works
                .insert(301, WorksState::Present(Box::new(delivered)));
            store
                .bay_hulls
                .insert(ObjId(777), BayHullState::Present(bay_rec));
        }

        let w = &tw.engine().world;
        let data = build_port_industry_frame(None, w, alice, false);
        check_eq!(data["storage_grace_days"], json!(28));
        let Some(orders) = data["orders"].as_array() else {
            return crate::test_checks::failed("missing orders");
        };
        check_eq!(orders.len(), 1);
        check_eq!(
            orders.first().map(|v| &v["phase"]),
            Some(&json!("delivered"))
        );
        check_eq!(orders.first().map(|v| &v["storage_days"]), Some(&json!(1)));
        let grace = orders
            .first()
            .and_then(|v| v["storage_grace_remaining_secs"].as_i64())
            .unwrap_or(-1);
        check!(grace > 0);
        Ok(())
    }
}
