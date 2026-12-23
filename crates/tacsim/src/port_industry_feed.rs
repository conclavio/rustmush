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

use std::cmp::Reverse;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_industry::{FacilityRecord, WorkOrder, WorkOrderId, WorkOrderState};
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::client_sync::decode_closed_params;
use crate::port::bay_work::{self, BayHullState, BayJob, OrderStatus};
use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port::ship::{Berth, berth_of, hull_view, may_view_stowage, resolve_actor_hull};
use crate::port::works::{
    self, Close, DAY_SECS, Front, MAX_OPEN_CONTRACTS_PER_ACTOR, STORAGE_GRACE_SECS, WorksContract,
    YARD_HEAVY_CAPABILITY,
};
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Sections, capped, disabled_frame, enabled_store, marked, merged,
    panel_reply, port_of_entry,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live port works/yard facilities, actor orders,
/// escrow delivery shortfalls, and authorized hull bay repair state.
pub const PORT_INDUSTRY_FEED: &str = "port.industry";

/// Schema version for `port.industry`.
pub const PORT_INDUSTRY_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
const SECTIONS: [&str; 3] = ["facilities", "orders", "bay"];
/// Maximum contracts included in one frame.
const MAX_ORDERS: usize = 64;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortIndustryParams {
    #[serde(default)]
    include_closed: Option<bool>,
    #[serde(default)]
    sections: Sections,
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

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port industry query.";
    let parsed: PortIndustryParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let data = build_port_industry_frame(ctx, w, actor, &parsed);
    panel_reply(PORT_INDUSTRY_FEED, data, "Port industry payload too large.")
}

impl QueryHandler for PortIndustryQuery {
    fn query(&self, w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
        answer(None, w, actor, params)
    }

    fn query_with_context(
        &self,
        context: &HookReadContext<'_>,
        actor: ObjId,
        params: &Value,
    ) -> Result<OutputEvent, RichText> {
        answer(Some(context), context.world(), actor, params)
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
    let free_slots = ctx.and_then(|hook| works::slots_free_in(hook, facility).ok());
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
            "recipe": recipe.id().as_str(),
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
        "record_unreadable": free_slots.is_none(),
        "free_slots": free_slots,
        "quarantined": quarantined,
        "may_order": may_order,
        "booking_fee_minor": booking_fee_minor,
        "booking_fee_text": booking_fee_text,
        "daily_cost_minor": daily_cost_minor,
        "daily_cost_text": daily_cost_text,
        "storage_grace_ic_days": STORAGE_GRACE_SECS / DAY_SECS,
        "recipes": capped(recipes, NO_CAP, |recipe| recipe),
    })
}

fn close_label(close: Close) -> &'static str {
    match close {
        Close::Collected => "collected",
        Close::Cancelled => "canceled",
        Close::Seized => "seized",
        Close::Failed => "failed",
    }
}

/// What a client says of an order whose `can_*` flags are off because its records do not read.
const ORDER_DARK: &str = "That order's records cannot be read right now.";

/// The work order `c` is bound to, none before its draft lands. `Err` when it does not read, which
/// is not the same: such an order may be running, or delivered.
fn bound_order_in<'a>(
    ctx: Option<&HookReadContext<'a>>,
    c: &WorksContract,
) -> Result<Option<&'a WorkOrder>, ()> {
    let Some(id) = c.order else {
        return Ok(None);
    };
    let hook = ctx.ok_or(())?;
    let (industry, _) = works::handles(hook.world()).ok_or(())?;
    hook.action_state(&industry.work_orders, &WorkOrderId(id))
        .map_err(|error| {
            tracing::warn!(contract = c.id, %error, "tacsim: a work order cannot be read");
        })
}

/// Where an order stands: its word, that word for people, and the work done of the whole.
type Phase = (&'static str, String, u64, u64);

/// **Where `c` stands**, or none when the record that would say does not read. `covered` is whether
/// the escrow holds the whole bill, none when that is not known.
fn phase_of(
    c: &WorksContract,
    work_order: Result<Option<&WorkOrder>, ()>,
    covered: Option<bool>,
) -> Option<Phase> {
    let whole = c.work_units;
    if let Some(closed) = c.closed {
        let label = close_label(closed);
        return Some((label, label.to_owned(), whole, whole));
    }
    let delivered = || {
        (
            "delivered",
            "delivered, ready to collect".to_owned(),
            whole,
            whole,
        )
    };
    // The contract itself notes the delivery, so this much is known without the work order.
    let Ok(work_order) = work_order else {
        return c.delivered_ic.map(|_| delivered());
    };
    let Some(order) = work_order else {
        return Some(match c.delivered_ic {
            Some(_) => delivered(),
            None => ("booked", "booked".to_owned(), 0, whole),
        });
    };
    Some(match order.state() {
        WorkOrderState::Draft => match covered? {
            true => (
                "supplied",
                "supplied, waiting for a slot".to_owned(),
                0,
                whole,
            ),
            false => ("booked", "booked, awaiting materials".to_owned(), 0, whole),
        },
        WorkOrderState::Ready | WorkOrderState::AwaitingApproval { .. } => {
            ("starting", "starting".to_owned(), 0, whole)
        }
        WorkOrderState::Running | WorkOrderState::Interrupted { .. } => {
            let (done, total) = order
                .schedule()
                .map_or((0, whole), |s| (s.progress_units(), s.total_units()));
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
            whole,
            whole,
        ),
        WorkOrderState::Completed { .. } => delivered(),
        WorkOrderState::Cancelled => ("canceled", "canceled".to_owned(), 0, whole),
        WorkOrderState::Failed => ("failed", "failed".to_owned(), 0, whole),
    })
}

fn build_order_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    local_facilities: &[ObjId],
    c: &WorksContract,
) -> Value {
    let facility = works::facility_record(w, c.facility);
    let fee_risen = facility
        .as_ref()
        .is_some_and(|fac| works::fee_risen(fac, c));
    let work_order = bound_order_in(ctx, c);

    let mut bill_json = Vec::with_capacity(c.bill.len());
    let mut covered = Some(true);
    for line in &c.bill {
        let delivered = ctx.and_then(|hook| {
            crate::port_tick::read_pool_in(hook, c.escrow(), &line.good)
                .inspect_err(|error| {
                    tracing::warn!(contract = c.id, ?error, "tacsim: an escrow cannot be read");
                })
                .ok()
        });
        let shortfall = delivered.map(|held| line.units.saturating_sub(held));
        covered = covered.and_then(|so_far| Some(so_far && shortfall? == 0));
        bill_json.push(json!({
            "good": line.good.as_str(),
            "good_label": good_label(store, &line.good),
            "required": line.units,
            "delivered": delivered,
            "shortfall": shortfall,
        }));
    }
    let stands = phase_of(c, work_order, covered);
    let phase = stands.as_ref().map(|(phase, ..)| *phase);
    // `+works/collect` takes the escrow's lots too, and refuses while they do not read.
    let to_collect =
        c.closed.is_none() && matches!(phase, Some("delivered" | "canceled" | "failed"));
    let lots_read = || ctx.is_some_and(|hook| works::escrow_reads_in(hook, c.escrow()));
    let record_unreadable =
        work_order.is_err() || covered.is_none() || (to_collect && !lots_read());

    let grace_ends_ic = c
        .delivered_ic
        .map(|delivered| delivered.saturating_add(STORAGE_GRACE_SECS));
    let at_current_port = local_facilities.contains(&c.facility);
    let settling = c.owed.is_some();
    let is_requester = c.requester == actor;
    // Nothing is offered on an order whose records do not read, whatever else is known of it.
    let may_act =
        c.closed.is_none() && is_requester && at_current_port && !settling && !record_unreadable;
    let can_deliver = may_act && phase == Some("booked");
    let can_collect = may_act && to_collect;
    let cancel_past_half = stands
        .as_ref()
        .is_some_and(|(.., done, total)| *total > 0 && done.saturating_mul(2) > *total);
    let can_cancel = may_act
        && matches!(phase, Some("booked" | "supplied" | "starting" | "running"))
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
        "record_unreadable": record_unreadable,
        "phase": phase,
        "phase_text": stands.as_ref().map(|(_, text, ..)| text),
        "progress_units": stands.as_ref().map(|(.., done, _)| *done),
        "total_units": stands.as_ref().map(|(.., total)| *total),
        "delivered_ic": c.delivered_ic,
        "storage_charged_ic_days": c.storage_days,
        "storage_grace_remaining_ic_secs": grace_ends_ic.map(|ends| ends.saturating_sub(w.world_ic_now().at).max(0)),
        // Storage is charged by the whole day, so the first charge falls a day after the grace.
        "first_storage_charge_ic": grace_ends_ic.map(|ends| ends.saturating_add(DAY_SECS)),
        "settling": settling,
        "can_deliver": can_deliver,
        "can_collect": can_collect,
        "can_cancel": can_cancel,
        "blocked_text": record_unreadable.then_some(ORDER_DARK),
        "bill": bill_json,
    })
}

/// A bay job as its record has it, with the feed's names for its kind and its lot.
fn build_bay_job_json(job: &BayJob) -> Value {
    let mut fields = json!(job);
    if let Some(fields) = fields.as_object_mut() {
        for (stored, sent) in [("job", "kind"), ("lot", "lot_id")] {
            if let Some(value) = fields.remove(stored) {
                fields.insert(sent.to_owned(), value);
            }
        }
    }
    fields
}

/// What the bays have ever done to a hull, and whether they still owe her an inventory act. A hull with
/// no record has had nothing done; of one whose record does not read nobody knows, so 0 or false would
/// be a false answer.
fn bay_totals(state: Option<&BayHullState>) -> Value {
    let record = match state {
        Some(BayHullState::Unreadable) => {
            return json!({
                "record_unreadable": true,
                "orders_total": null,
                "repaired_kg": null,
                "scrapped_kg": null,
                "loaded_kg": null,
                "settling": null,
            });
        }
        Some(BayHullState::Present(rec)) => Some(rec),
        None => None,
    };
    json!({
        "record_unreadable": false,
        "orders_total": record.map_or(0, |rec| rec.orders),
        "repaired_kg": record.map_or(0, |rec| rec.repaired_kg),
        "scrapped_kg": record.map_or(0, |rec| rec.scrapped_kg),
        "loaded_kg": record.map_or(0, |rec| rec.loaded_kg),
        "settling": record.is_some_and(|rec| rec.owed.is_some()),
    })
}

/// The loose material a port's workshop keeps. A port with no record has kept none; one whose
/// record does not read may have some.
fn build_shop_bale_json(w: &World, store: &TacsimStore, port: &CanonicalId) -> Value {
    let bale = store.shop_bale(port);
    let kept = json!({
        "record_unreadable": bale.is_none(),
        "alloys_kg": bale.as_ref().map(|shop| shop.kg.alloys_kg),
        "fittings_kg": bale.as_ref().map(|shop| shop.kg.fittings_kg),
        "pending": bale.as_ref().map(|shop| shop.pending.is_some()),
    });
    merged(kept, port_of_entry(w, Some(port)))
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
        Berth::Docked { map, .. } => (true, Some(&map.entry)),
        Berth::UnderWay | Berth::Elsewhere => (false, None),
    };
    let under_sale = bay_work::under_sale(w, resolved.hull);
    let damage_summary = crate::port::ship::damage_line(w, resolved.hull);

    let bay_state = store.bay_hull(resolved.hull);
    let bay_record = match bay_state {
        Some(BayHullState::Present(rec)) => Some(rec),
        Some(BayHullState::Unreadable) | None => None,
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
                        "job": build_bay_job_json(&j.job),
                        "needs_facility": j.job.needs().word(),
                        "cost_minor": j.cost_minor,
                        "part_minor": j.part_minor,
                        "duration_ic_secs": j.secs,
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

    let shop_bale_json = port_id.map(|pid| build_shop_bale_json(w, store, pid));

    let bay = json!({
        "hull_id": resolved.hull.to_string(),
        "hull_name": name_of(w, resolved.hull),
        "mark": view.row.mark,
        "unit": view.unit.to_string(),
        "class": view.class_word(),
        "docked": docked,
        "standing": resolved.standing_word,
        "under_sale": under_sale,
        "damage_summary": damage_summary,
        "scrapped_ic": bay_record.and_then(|r| r.scrapped_ic),
        "bale": bale_json,
        "berthed": berthed_json,
        "active_order": active_order_json,
        "shop_bale": shop_bale_json,
    });
    let bay = merged(bay, bay_totals(bay_state));
    Some(merged(bay, port_of_entry(w, docked_port)))
}

/// The orders `actor` may see: open before closed, their own before those of an organization they
/// act for, the newest first.
fn orders_in_view<'a>(
    w: &World,
    actor: ObjId,
    contracts: &[&'a WorksContract],
    include_closed: bool,
) -> Vec<&'a WorksContract> {
    let mut seen: Vec<&WorksContract> = contracts
        .iter()
        .copied()
        .filter(|c| include_closed || c.closed.is_none())
        .filter(|c| works::may_view(w, actor, Some(c.requester), Some(&c.beneficiary)))
        .collect();
    seen.sort_by_key(|c| {
        (
            c.closed.is_some(),
            c.requester != actor,
            Reverse((c.booked_ic, c.id)),
        )
    });
    seen
}

/// Build the structured `port.industry` keyframe JSON for `actor`.
#[must_use]
fn build_port_industry_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortIndustryParams,
) -> Value {
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_INDUSTRY_FEED, PORT_INDUSTRY_SCHEMA_VERSION);
    };
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_INDUSTRY_FEED,
        PORT_INDUSTRY_SCHEMA_VERSION,
        &params.sections,
    );
    let venue = frame.venue.clone();
    let now_ic = w.world_ic_now().at;
    let actor_room = w.get(actor).and_then(|o| o.location);

    let works_here = actor_room.and_then(|room| works::facility_at_room(w, room, Front::Works));
    let yard_here = actor_room.and_then(|room| works::facility_at_room(w, room, Front::Yard));
    let entry = works_here
        .as_ref()
        .or(yard_here.as_ref())
        .map(|(entry, _)| entry.clone());
    if entry.is_some() {
        frame.stand_at(port_of_entry(w, entry.as_ref()));
    }
    let local_facilities: Vec<ObjId> = [&works_here, &yard_here]
        .into_iter()
        .flatten()
        .map(|(_, facility)| facility.object())
        .collect();

    let contracts = store.works_contracts();
    let contracts: Vec<&WorksContract> = contracts.iter().collect();
    frame.put(
        "storage_grace_ic_days",
        json!(STORAGE_GRACE_SECS / DAY_SECS),
    );
    frame.put("max_open_contracts", json!(MAX_OPEN_CONTRACTS_PER_ACTOR));
    // An order whose own contract does not read has no row. It counts as an open one until it says
    // that it closed.
    let dark = works::dark_contracts(w, actor);
    let open_dark = dark.iter().any(|(_, body)| !body.closed);
    frame.put(
        "open_contract_count",
        json!((!open_dark).then(|| orders_in_view(w, actor, &contracts, false).len())),
    );

    frame.section("facilities", || {
        json!({
            "works": works_here
                .as_ref()
                .map(|(_, fac)| build_facility_json(ctx, w, store, actor, Front::Works, fac)),
            "yard": yard_here
                .as_ref()
                .map(|(_, fac)| build_facility_json(ctx, w, store, actor, Front::Yard, fac)),
        })
    });
    frame.section("orders", || {
        let include_closed = params.include_closed.unwrap_or(false);
        let seen = orders_in_view(w, actor, &contracts, include_closed);
        let list = capped(seen, MAX_ORDERS, |c| {
            build_order_json(ctx, w, store, actor, &local_facilities, c)
        });
        marked(list, open_dark || (include_closed && !dark.is_empty()))
    });
    frame.section("bay", || {
        json!(build_bay_json(
            w,
            store,
            actor,
            now_ic,
            actor_room,
            venue.as_ref(),
            entry.as_ref(),
        ))
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::bay_work::{Bale, BayHull, BayJob, BayOrder, FacilityClass, QuotedJob, Right};
    use crate::port::works::{Goods, WorksState};
    use crate::port_feed_wire::test_rig::{name_faults, pull, rows};
    use mush_core::{Flags, ObjKind};
    use mush_org::PrincipalId;
    use mush_proto::PanelFrameKind;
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
        let Some(orders) = alice_default["orders"]["rows"].as_array() else {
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
        let Some(all_orders) = alice_all["orders"]["rows"].as_array() else {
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
        let Some(bob_orders) = bob_data["orders"]["rows"].as_array() else {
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
        let data = build_port_industry_frame(None, w, alice, &PortIndustryParams::default());
        check_eq!(data["storage_grace_ic_days"], json!(28));
        let Some(orders) = data["orders"]["rows"].as_array() else {
            return crate::test_checks::failed("missing orders");
        };
        check_eq!(orders.len(), 1);
        check_eq!(
            orders.first().map(|v| &v["phase"]),
            Some(&json!("delivered"))
        );
        check_eq!(
            orders.first().map(|v| &v["storage_charged_ic_days"]),
            Some(&json!(1))
        );
        let grace = orders
            .first()
            .and_then(|v| v["storage_grace_remaining_ic_secs"].as_i64())
            .unwrap_or(-1);
        check!(grace > 0);
        // The 28 days, and the one that is charged when it is over.
        check_eq!(
            orders.first().map(|v| &v["first_storage_charge_ic"]),
            Some(&json!(1_000 + 29 * DAY_SECS))
        );
        check_eq!(name_faults(&data), Vec::<String>::new());
        Ok(())
    }

    /// **B-553**: past the cap the oldest open order goes, never a new one, an open one before a
    /// closed one, or the reader's own before an organization's. The frame says how many there are.
    #[test]
    fn a_cut_order_list_keeps_the_readers_newest_open_orders() -> TestResult {
        let mut tw = enabled_world();
        let (staff, bob) = (ObjId(1), tw.spawn_player("Bob"));
        let mut book = |id: u64, requester, closed| -> TestResult {
            let mut order = sample_contract(id, requester, ObjId(0), closed)?;
            order.booked_ic = i64::try_from(id)?;
            // Staff act for every organization, so they see an order for one.
            order.beneficiary = PrincipalId::Organization(mush_org::OrgId(7));
            let store = tw
                .world_mut()
                .module_state_mut::<TacsimStore>()
                .ok_or("the store")?;
            store.works.insert(id, WorksState::Present(Box::new(order)));
            Ok(())
        };
        for id in 1..=60 {
            book(id, staff, None)?;
        }
        for id in 61..=70 {
            book(id, bob, None)?;
        }
        book(71, staff, Some(Close::Collected))?;
        let all = json!({ "include_closed": true });
        let frame =
            pull(&mut tw, staff, PORT_INDUSTRY_FEED, all.clone()).ok_or("the feed answers")?;
        let list = &frame["orders"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|r| r["id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=60).rev().chain((67..=70).rev()).collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(71));
        check_eq!(list["truncated"], json!(true));
        check_eq!(frame["open_contract_count"], json!(70));

        // Somebody else's orders are in no count.
        let frame = pull(&mut tw, bob, PORT_INDUSTRY_FEED, all).ok_or("the feed answers")?;
        check_eq!(frame["orders"]["total"], json!(10));
        check_eq!(frame["orders"]["truncated"], json!(false));
        Ok(())
    }

    /// **B-552**: an order whose own contract does not read has no row, so the list says that it is
    /// not whole, and nobody counts the open ones. Only those who are shown the order are told, and
    /// one that says it closed only when they ask for closed ones.
    #[test]
    fn an_order_whose_contract_does_not_read_is_told_to_those_who_see_it() -> TestResult {
        use crate::port::works::DarkContract;

        let mut tw = enabled_world();
        let (staff, alice) = (ObjId(1), tw.spawn_player("Alice"));
        let bob = tw.spawn_player("Bob");
        let mut open = sample_contract(1, alice, ObjId(0), None)?;
        // Staff act for every organization, so they see an order for one.
        open.beneficiary = PrincipalId::Organization(mush_org::OrgId(7));
        let closed = sample_contract(2, bob, ObjId(0), Some(Close::Seized))?;
        let mut torn = Vec::new();
        for contract in [open, closed] {
            let mut body = serde_json::to_value(&contract)?;
            body["quantity"] = json!("many");
            torn.push((contract.id, DarkContract::of(&body)));
        }
        // One that names nobody is nobody's to be told of.
        torn.push((3, DarkContract::of(&json!({ "requester": "somebody" }))));
        let readable = sample_contract(4, bob, ObjId(0), None)?;
        let store = tw
            .world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?;
        for (id, dark) in torn {
            store.works.insert(id, WorksState::Unreadable(dark));
        }
        store
            .works
            .insert(4, WorksState::Present(Box::new(readable)));
        for (reader, ask_closed, unreadable, rows, open) in [
            (alice, false, true, 0, Value::Null),
            (staff, false, true, 0, Value::Null),
            (bob, false, false, 1, json!(1)),
            (bob, true, true, 1, json!(1)),
        ] {
            let args = json!({ "include_closed": ask_closed });
            let frame = pull(&mut tw, reader, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
            let list = &frame["orders"];
            check_eq!(list["record_unreadable"], json!(unreadable));
            check_eq!(list["total"].is_null(), unreadable);
            check_eq!(self::rows(list)?.len(), rows);
            check_eq!(frame["open_contract_count"], open);
        }
        Ok(())
    }

    /// **B-557**: the sample of what `port_industry.json` has no example of: a ship in the bay with
    /// work under way and an opened bale, and an order that waits to be collected.
    #[test]
    fn the_bay_sample_matches_the_live_frame() -> TestResult {
        use crate::port_feed_wire::port_sample::hold_sample;
        use crate::port_feed_wire::test_rig::{port_map_at_ceres, wired_world, yard_ship};

        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let hull = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let shop = tw
            .world_mut()
            .create(ObjKind::Room, "Refit Hall", ObjId(1), None)?;
        let now = tw.world().world_ic_now().at;

        let mut record = BayHull::new(hull);
        record.orders = 1;
        record.repaired_kg = 200;
        record.bale = Some(Bale {
            alloys_kg: 450,
            fittings_kg: 220,
        });
        record.berth = Some(crate::port::bay_work::BerthRow {
            workshop: shop,
            carrier: None,
            bay_room: None,
            slot: None,
            by: alice,
            at_ic: now - 200,
        });
        let quoted = |job, part_minor| QuotedJob {
            job,
            cost_minor: 2_500,
            secs: 3_600,
            points: 10,
            part_minor,
        };
        record.order = Some(BayOrder {
            seq: 1,
            requester: alice,
            right: Right::Title,
            facility: shop,
            class: FacilityClass::Workshop,
            jobs: vec![
                quoted(
                    BayJob::Armor {
                        section: SectionId::new("bow")?,
                    },
                    0,
                ),
                quoted(
                    BayJob::Replace {
                        component: mush_tactics::unit::ComponentId::new("drive")?,
                        lot: Some(mush_inventory::LotId(9)),
                    },
                    90_000,
                ),
            ],
            fee_minor: 95_000,
            contract: None,
            munitions_vault: None,
            part_vault: None,
            goods: Vec::new(),
            store_goods: Vec::new(),
            store_vault: None,
            draw_act: None,
            bale_after: None,
            unit_revision: 1,
            started_ic: now - 100,
            due_ic: now + 7_100,
            status: OrderStatus::Open,
            closed_ic: None,
            note: None,
            paused: None,
            fee_terms: None,
        });
        let mut delivered = sample_contract(301, alice, shop, None)?;
        delivered.delivered_ic = Some(now - 100);
        let store = tw
            .world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?;
        store.bay_hulls.insert(hull, BayHullState::Present(record));
        store
            .works
            .insert(301, WorksState::Present(Box::new(delivered)));
        let args = json!({ "sections": ["bay", "orders"] });
        let frame = pull(&mut tw, alice, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
        check_eq!(frame["orders"]["rows"][0]["phase"], json!("delivered"));
        check_eq!(name_faults(&frame), Vec::<String>::new());
        hold_sample(
            "port_industry_bay.json",
            &frame,
            &["/bay/active_order", "/bay/bale", "/bay/berthed"],
        )?;
        Ok(())
    }

    /// **B-557**: every kind of bay job is in the bay sample or in the rules page's table of the
    /// kinds that are in none, so that a client author has met each of them.
    #[test]
    fn every_kind_of_bay_job_has_an_example_or_a_row() -> TestResult {
        // Serde names every kind there is when it refuses one that is not.
        let refused = serde_json::from_value::<BayJob>(json!({ "job": "no_such_job" }))
            .err()
            .ok_or("no such job")?
            .to_string();
        let (_, known) = refused.split_once("expected one of ").ok_or("the kinds")?;
        let kinds: Vec<&str> = known.split('`').skip(1).step_by(2).collect();
        check!(kinds.contains(&"armor") && kinds.len() > 7, "{refused}");

        let root = std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../..");
        let sample = root.join("web/src/lib/fixtures/port/port_industry_bay.json");
        let sample: Value = serde_json::from_str(&std::fs::read_to_string(sample)?)?;
        let page = std::fs::read_to_string(root.join("docs/interface/08-panel-feeds.md"))?;
        let rows: Vec<&str> = page
            .lines()
            .skip_while(|line| !line.starts_with("| A `job` in the bay |"))
            .take_while(|line| line.starts_with('|'))
            .filter_map(|line| line.split('|').nth(2))
            .collect();
        for kind in kinds {
            let shown = sample["bay"]["active_order"]["jobs"]
                .as_array()
                .ok_or("the jobs")?
                .iter()
                .any(|job| job["job"]["kind"] == json!(kind));
            let row = rows
                .iter()
                .any(|kinds| kinds.contains(&format!("`{kind}`")));
            check!(shown || row, "{kind} is in no sample and not on the page");
        }
        Ok(())
    }

    /// **B-552**: a workshop's material is null when its record does not read, and 0 when there is
    /// no record.
    #[test]
    fn a_shop_bale_that_does_not_read_is_not_an_empty_one() -> TestResult {
        let mut tw = enabled_world();
        let port = CanonicalId::new("ceres_port")?;
        for (dark, kept, pending) in [
            (false, json!(0), json!(false)),
            (true, Value::Null, Value::Null),
        ] {
            if dark {
                let store = tw
                    .world_mut()
                    .module_state_mut::<TacsimStore>()
                    .ok_or("the store")?;
                store.shop_bales.insert(port.clone(), None);
            }
            let store = enabled_store(tw.world()).ok_or("the store")?;
            let row = build_shop_bale_json(tw.world(), store, &port);
            check_eq!(row["record_unreadable"], json!(dark));
            check_eq!(row["alloys_kg"], kept);
            check_eq!(row["fittings_kg"], kept);
            check_eq!(row["pending"], pending);
        }
        Ok(())
    }

    /// **B-552**: what is known of an order when its work order, or its escrow, does not read. The
    /// contract's own word still stands: that it is closed, or that it was delivered.
    #[test]
    fn an_order_is_given_no_phase_its_records_do_not_show() -> TestResult {
        let open = sample_contract(1, ObjId(7), ObjId(8), None)?;
        let mut delivered = open.clone();
        delivered.delivered_ic = Some(5);
        let closed = sample_contract(1, ObjId(7), ObjId(8), Some(Close::Collected))?;
        let word = |c: &WorksContract, order| phase_of(c, order, Some(true)).map(|p| p.0);
        check_eq!(word(&open, Err(())), None);
        check_eq!(word(&open, Ok(None)), Some("booked"));
        check_eq!(word(&delivered, Err(())), Some("delivered"));
        check_eq!(word(&closed, Err(())), Some("collected"));
        Ok(())
    }

    #[test]
    fn a_bay_record_that_does_not_read_has_no_totals() -> TestResult {
        let mut record = BayHull::new(ObjId(777));
        record.orders = 3;
        for (state, unreadable, total, repaired, settling) in [
            (None, false, json!(0), json!(0), json!(false)),
            (
                Some(BayHullState::Present(record)),
                false,
                json!(3),
                json!(0),
                json!(false),
            ),
            (
                Some(BayHullState::Unreadable),
                true,
                Value::Null,
                Value::Null,
                Value::Null,
            ),
        ] {
            let totals = bay_totals(state.as_ref());
            check_eq!(totals["record_unreadable"], json!(unreadable));
            check_eq!(totals["orders_total"], total);
            check_eq!(totals["repaired_kg"], repaired);
            check_eq!(totals["settling"], settling);
        }
        Ok(())
    }

    #[test]
    fn a_bay_job_names_its_kind_and_its_lot() -> TestResult {
        let part = BayJob::Replace {
            component: mush_tactics::unit::ComponentId::new("drive")?,
            lot: Some(mush_inventory::LotId(9)),
        };
        check_eq!(
            build_bay_job_json(&part),
            json!({ "kind": "replace", "component": "drive", "lot_id": 9 })
        );
        Ok(())
    }
}
