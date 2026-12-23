//! **Structured port industry, works, yard & bay feed** (`port.industry`).
//!
//! Pull-only panel feed for graphical and TUI clients (Web, Unity URP, SSH TUI),
//! served exclusively over authenticated `PanelSubscribe` queries so clients can
//! render live works/yard facility capacity, recipe bills, active player work
//! orders, escrow shortfalls, and the bay state of their ship and rigs without
//! regex-scraping prose output from `+works`, `+yard`, or `+bay`.
//!
//! Does not end in any auto-subscribed suffix (`.vitals`, `.view`, `.unit`,
//! `.sheet`, `.roll`, `.chart`, `.map`, `.market`), so existing clients ignore
//! it until they explicitly query `port.industry`.

use std::cell::RefCell;
use std::cmp::Reverse;
use std::collections::BTreeMap;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, Flags, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_industry::{WorkOrder, WorkOrderState};
use mush_inventory::record::EndpointRef;
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::client_sync::decode_closed_params;
use crate::port::bay_work::{self, BayHull, BayHullState, BayJob, BayQuote, OrderStatus, Right};
use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port::ship::{Berth, Sails, berth_of, hull_view};
use crate::port::works::{
    self, Close, DAY_SECS, DarkContract, Desk, EscrowLots, Front, LotLines,
    MAX_OPEN_CONTRACTS_PER_ACTOR, ORDER_DARK, STORAGE_GRACE_SECS, WorksContract,
    YARD_HEAVY_CAPABILITY,
};
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Reader, Sections, Share, capped, disabled_frame, enabled_store, marked,
    merged, object_id, panel_reply, port_of_entry, principal_json,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live port works/yard facilities, actor orders,
/// escrow delivery shortfalls, and authorized hull bay repair state.
pub const PORT_INDUSTRY_FEED: &str = "port.industry";

/// Schema version for `port.industry`.
pub const PORT_INDUSTRY_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 4] = ["facilities", "recipes", "orders", "bay"];
/// Maximum contracts included in one frame.
const MAX_ORDERS: usize = 64;
/// Maximum hulls in the bay section of one frame.
const MAX_BAY_HULLS: usize = 16;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortIndustryParams {
    #[serde(default)]
    include_closed: Option<bool>,
    #[serde(default)]
    include_every_organization: Option<bool>,
    /// The one hull whose bay block is asked for, as `+bay #<id>` names it.
    #[serde(default, deserialize_with = "object_id")]
    hull_id: Option<ObjId>,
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
    let reader = Reader::of(w, actor, parsed.include_every_organization, BAD_QUERY)?;
    let data = build_port_industry_frame(ctx, w, reader, &parsed);
    panel_reply(
        PORT_INDUSTRY_FEED,
        params,
        data,
        "Port industry payload too large.",
    )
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
    actor: ObjId,
    front: Front,
    (_, facility): &Desk,
) -> Value {
    let quarantined = w
        .module_state::<mush_industry::IndustryStore>()
        .is_some_and(|s| s.is_facility_quarantined(facility.object()));
    let free_slots = ctx.and_then(|hook| works::slots_free(hook, facility).ok());
    let capabilities: Vec<&str> = facility
        .capabilities()
        .iter()
        .map(CanonicalId::as_str)
        .collect();
    let is_heavy_yard = capabilities.contains(&YARD_HEAVY_CAPABILITY);
    // The gate of `+works/order` itself, for the order a player books without naming anybody.
    let account = crate::port::credit::own_account(w, actor).map(|account| account.id);
    let refused = |beneficiary: &PrincipalId| {
        let Some(hook) = ctx else {
            return Some(ORDER_DARK.to_owned());
        };
        works::order_gate(hook, actor, front, facility, beneficiary, account).err()
    };
    let order_blocked = refused(&PrincipalId::Object(actor));
    // And for the operator, whose own order has a rule of its own, to those who act for it.
    let operator = facility.owner();
    let for_operator = (matches!(operator, PrincipalId::Organization(_))
        && mush_economy::acts_for(w, actor, operator))
    .then(|| refused(operator));
    let (booking_fee_minor, booking_fee_text) = money_opt(w, facility.booking_fee_minor());
    let (daily_cost_minor, daily_cost_text) = money_opt(
        w,
        facility
            .cost()
            .map(mush_industry::FacilityCostDef::daily_cost_minor),
    );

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
        "may_order": order_blocked.is_none(),
        "order_blocked_text": order_blocked,
        "may_order_for_operator": for_operator.as_ref().map(Option::is_none),
        "order_for_operator_blocked_text": for_operator.flatten(),
        "booking_fee_minor": booking_fee_minor,
        "booking_fee_text": booking_fee_text,
        "daily_cost_minor": daily_cost_minor,
        "daily_cost_text": daily_cost_text,
        "storage_grace_ic_days": STORAGE_GRACE_SECS / DAY_SECS,
    })
}

/// What the facility makes, and for how much. Apart from the facility itself, because it is long and
/// almost never changes.
fn build_recipes_json(w: &World, store: &TacsimStore, front: Front, (_, facility): &Desk) -> Value {
    let (booking_fee_minor, booking_fee_text) = money_opt(w, facility.booking_fee_minor());
    capped(works::menu(w, facility), NO_CAP, |(recipe, pinned)| {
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
        json!({
            "recipe": recipe.id().as_str(),
            "pack": recipe.pack().as_str(),
            "version": recipe.version(),
            "work_units": units,
            "ic_days": works::days_of(units),
            "max_order_qty": works::most_runs(front, &pinned),
            "requires_heavy_yard": requires_heavy_yard,
            "fee_minor": fee_minor,
            "fee_text": fee_text,
            "booking_fee_minor": booking_fee_minor,
            "booking_fee_text": booking_fee_text,
            "inputs": inputs,
            "outputs": outputs,
        })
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

/// The work order `c` is bound to, none before its draft lands. `Err` when it does not read, which
/// is not the same: such an order may be running, or delivered.
fn bound_order_in(
    ctx: Option<&HookReadContext<'_>>,
    c: &WorksContract,
) -> Result<Option<WorkOrder>, ()> {
    match ctx {
        Some(hook) => works::bound_order(hook, c).map_err(drop),
        None if c.order.is_none() => Ok(None),
        None => Err(()),
    }
}

/// Whether `c` is over and its escrow waits to be collected, as far as its records say.
fn to_collect(c: &WorksContract, work_order: Result<Option<&WorkOrder>, ()>) -> bool {
    c.closed.is_none()
        && match work_order {
            Ok(Some(order)) => matches!(
                order.state(),
                WorkOrderState::Completed { .. }
                    | WorkOrderState::Cancelled
                    | WorkOrderState::Failed
            ),
            Ok(None) | Err(()) => c.delivered_ic.is_some(),
        }
}

/// What is known of the materials of an order.
#[derive(Clone, Copy, PartialEq, Eq)]
enum Materials {
    /// The escrow holds what was delivered: the work has not begun, or never will.
    InEscrow,
    /// The whole bill was delivered. The work takes it out of the escrow.
    AllDelivered,
    /// Nothing: the order is closed, or it cannot be told how far it is.
    Unknown,
}

fn materials_of(c: &WorksContract, work_order: Result<Option<&WorkOrder>, ()>) -> Materials {
    if c.closed.is_some() {
        return Materials::Unknown;
    }
    match work_order {
        Ok(Some(order)) => match order.state() {
            WorkOrderState::Draft | WorkOrderState::Cancelled | WorkOrderState::Failed => {
                Materials::InEscrow
            }
            _ => Materials::AllDelivered,
        },
        Ok(None) | Err(()) if c.delivered_ic.is_some() => Materials::AllDelivered,
        Ok(None) => Materials::InEscrow,
        Err(()) => Materials::Unknown,
    }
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

/// Where the reader stands at a port: its two desks, or why there is none.
struct Desks {
    works: Result<Desk, String>,
    yard: Result<Desk, String>,
}

impl Desks {
    const fn of(&self, front: Front) -> &Result<Desk, String> {
        match front {
            Front::Works => &self.works,
            Front::Yard => &self.yard,
        }
    }

    /// What `row` says of each desk that is here, under the desk's name.
    fn each(&self, row: impl Fn(Front, &Desk) -> Value) -> Value {
        let at = |front| self.of(front).as_ref().ok().map(|desk| row(front, desk));
        json!({ "works": at(Front::Works), "yard": at(Front::Yard) })
    }
}

/// The lots that a frame has read, so that no place is read twice.
#[derive(Default)]
struct FrameLots {
    /// Those in the escrows of the orders that wait to be collected.
    escrows: EscrowLots,
    /// Those where goods are delivered from: a hold, or a facility's stores.
    sources: RefCell<BTreeMap<EndpointRef, Result<LotLines, String>>>,
}

impl FrameLots {
    /// The lots at `source`, by `read` when nobody has asked for them yet.
    fn at(
        &self,
        source: EndpointRef,
        read: impl FnOnce() -> Result<LotLines, String>,
    ) -> Result<LotLines, String> {
        let mut sources = self.sources.borrow_mut();
        sources.entry(source).or_insert_with(read).clone()
    }
}

/// One order's row.
fn build_order_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    desks: &Desks,
    lots: &FrameLots,
    c: &WorksContract,
) -> Value {
    let facility = works::facility_record(w, c.facility);
    let fee_risen = facility
        .as_ref()
        .is_some_and(|fac| works::fee_risen(fac, c));
    let bound = bound_order_in(ctx, c);
    let work_order = bound.as_ref().map(Option::as_ref).or(Err(()));

    let materials = materials_of(c, work_order);
    let mut bill_json = Vec::with_capacity(c.bill.len());
    let mut covered = Some(true);
    for line in &c.bill {
        let delivered = match materials {
            Materials::InEscrow => {
                ctx.and_then(|hook| works::escrow_units(hook, c, &line.good).ok())
            }
            Materials::AllDelivered => Some(line.units),
            Materials::Unknown => None,
        };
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
    let output = lots.escrows.get(&c.escrow());
    let record_unreadable = work_order.is_err()
        || (materials == Materials::InEscrow && covered.is_none())
        || (to_collect(c, work_order) && output.is_none());

    let grace_ends_ic = c
        .delivered_ic
        .map(|delivered| delivered.saturating_add(STORAGE_GRACE_SECS));
    let desk = desks.of(c.front);
    let at_current_port = desk
        .as_ref()
        .is_ok_and(|(_, facility)| facility.object() == c.facility);
    let settling = c.owed.is_some()
        || ctx
            .zip(output)
            .is_some_and(|(hook, lots)| works::output_settling(hook, lots));
    // Each act's own check says whether it would be taken, and why not. Nothing is offered on an
    // order whose records do not read, whatever else is known of it.
    let refused = |check: &dyn Fn(&HookReadContext<'_>, &Desk) -> Result<(), String>| {
        let Some(hook) = ctx.filter(|_| !record_unreadable) else {
            return Some(ORDER_DARK.to_owned());
        };
        match desk {
            Ok(desk) if works::served_at(desk, c) => check(hook, desk).err(),
            Ok(_) => Some(works::NO_ORDER.to_owned()),
            Err(nowhere) => Some(nowhere.clone()),
        }
    };
    let nothing = Vec::new();
    let deliver_blocked = refused(&|hook, desk| {
        works::check_deliver(hook, actor, desk, c, |from| {
            lots.at(from, || works::escrow_lots(hook, from))
        })
    });
    let collect_blocked = refused(&|hook, desk| {
        works::check_collect(hook, actor, desk, c, output.unwrap_or(&nothing))
    });
    let cancel_blocked = refused(&|hook, _| works::cancelable(hook, actor, c).map(drop));
    // The commands do not tell an officer which colleague booked an order. Staff are told.
    let is_requester = c.requester == actor;
    let requester = (is_requester || crate::commands::is_staff(w, actor))
        .then(|| principal_json(w, &PrincipalId::Object(c.requester)));

    let (booking_minor, booking_text) = money_opt(w, Some(c.booking_minor));
    let (pinned_fee_minor, pinned_fee_text) = money_opt(w, c.fee_minor);

    json!({
        "id": c.id,
        "front": c.front.word(),
        "facility_id": c.facility.to_string(),
        "facility_name": name_of(w, c.facility),
        "at_current_port": at_current_port,
        "is_requester": is_requester,
        "requester": requester,
        "beneficiary": principal_json(w, &c.beneficiary),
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
        "can_deliver": deliver_blocked.is_none(),
        "deliver_blocked_text": deliver_blocked,
        "can_collect": collect_blocked.is_none(),
        "collect_blocked_text": collect_blocked,
        "can_cancel": cancel_blocked.is_none(),
        "cancel_blocked_text": cancel_blocked,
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

/// A hull's open or last order in the bays.
fn build_bay_order_json(w: &World, rec: &BayHull, now_ic: i64) -> Option<Value> {
    let ord = rec.order.as_ref()?;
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
                // An order that files no fee charges for no line of it.
                "cost_minor": ord.contract.map(|_| j.cost_minor),
                "part_minor": ord.contract.map(|_| j.part_minor),
                "duration_ic_secs": BayQuote::secs(std::slice::from_ref(j), ord.class),
                "points": j.points,
            })
        })
        .collect();
    Some(json!({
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
    }))
}

/// **What `+bay <hull>` tells anybody it answers**, of a block's fields: one who stands by her, or
/// who holds a right that is less than her title. The rest is for her crew and her title holder.
const TOLD_TO_ANYBODY: [&str; 12] = [
    "hull_id",
    "hull_name",
    "docked",
    "port",
    "venue",
    "port_name",
    "standing",
    "damage_summary",
    "berthed",
    "active_order",
    "settling",
    "record_unreadable",
];
/// The same of her berth.
const BERTH_TOLD: [&str; 2] = ["workshop_id", "workshop_name"];
/// The same of her open or last order, which the one who booked it reads whole.
const ORDER_TOLD: [&str; 9] = [
    "seq",
    "status",
    "facility_class",
    "fee_minor",
    "fee_text",
    "due_ic",
    "remaining_ic_secs",
    "paused_remaining_ic_secs",
    "note",
];

/// Null every field of `block` that is not in `told`.
fn withhold(block: &mut Value, told: &[&str]) {
    for (_, value) in block
        .as_object_mut()
        .into_iter()
        .flatten()
        .filter(|(name, _)| !told.contains(&name.as_str()))
    {
        *value = Value::Null;
    }
}

/// The record of a hull's bay work, when there is one and it reads.
const fn present(state: Option<&BayHullState>) -> Option<&BayHull> {
    match state {
        Some(BayHullState::Present(record)) => Some(record),
        Some(BayHullState::Unreadable) | None => None,
    }
}

/// Whether `actor` booked the hull's open or last order.
fn booked_by(record: &BayHull, actor: ObjId) -> bool {
    record
        .order
        .as_ref()
        .is_some_and(|order| order.requester == actor)
}

/// **The hulls whose bay block a frame carries.** The one the client named, when `+bay` would tell
/// the reader of her. Else the ship they act from, then the rigs in a bay or a workshop that they
/// hold a right over, then the other rigs that stand in the room.
fn bay_hulls(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    reader: Reader,
    room: Option<ObjId>,
    ship: Option<ObjId>,
    named: Option<ObjId>,
) -> Vec<ObjId> {
    let actor = reader.actor;
    let Some(hook) = ctx else {
        return Vec::new();
    };
    if let Some(hull) = named {
        let known =
            hull_view(w, hull).is_some() || mush_tactics::module::unit_of(w, hull).is_some();
        let told = known && bay_work::command::may_inspect(hook, actor, hull);
        return told.then_some(hull).into_iter().collect();
    }
    let is_staff = crate::commands::is_staff(w, actor);
    let worked_on = |hull: ObjId| {
        present(store.bay_hull(hull)).is_some_and(|record| {
            booked_by(record, actor) || record.berth.as_ref().is_some_and(|at| at.by == actor)
        })
    };
    let mut theirs: Vec<(Share, ObjId)> = bay_work::rigs_in_bays(w)
        .into_iter()
        .filter_map(|hull| {
            let share = match bay_work::own_right_in(hook, actor, hull) {
                // One grant may be over every rig of an organization: those come after the
                // reader's own.
                Some(Right::Grant) => Share::Organization,
                Some(_) => Share::Own,
                // Staff may do more. That is their business where they did it, or when they ask.
                None if is_staff && bay_work::right_in(hook, actor, hull).is_some() => {
                    reader.of_organization(|| worked_on(hull))?
                }
                None => return None,
            };
            Some((share, hull))
        })
        .collect();
    theirs.sort_unstable();
    let theirs: Vec<ObjId> = theirs.into_iter().map(|(_, hull)| hull).collect();
    let beside = room
        .map_or(&[][..], |room| w.contents_of(room))
        .iter()
        .copied()
        .filter(|hull| !theirs.contains(hull) && bay_work::is_rig(w, *hull))
        .filter(|hull| {
            let dark = w.get(*hull).is_none_or(|o| o.flags.contains(Flags::DARK));
            is_staff || (!dark && hook.can_perceive(actor, *hull))
        });
    ship.into_iter()
        .chain(theirs.iter().copied())
        .chain(beside)
        .collect()
}

/// `hull`'s bay block. `standing` is the reader's word for the ship they act from.
fn build_bay_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    sails: &Sails,
    hull: ObjId,
    standing: Option<&'static str>,
    port_id: Option<&CanonicalId>,
) -> Value {
    let actor = sails.actor;
    let now_ic = w.world_ic_now().at;
    let view = hull_view(w, hull);
    let rig_mark = || {
        crate::port::owned::rig_row(w, hull)
            .map(|rig| rig.mark.clone())
            .or_else(|| crate::port::yard::rig_lease(w, hull).map(|lease| lease.mark))
    };
    let right = ctx.and_then(|hook| bay_work::right_in(hook, actor, hull));
    let crew = view.is_some() && sails.may_view_stowage(w, hull);
    // Same P2-TSW-45 authorization gate as `port.trade`: never expose bay/repair internals
    // to passengers, visitors, stowaways, or captives.
    let free = crate::field::crew::held(w, actor).is_none();
    let full = crew || crate::commands::is_staff(w, actor) || (right == Some(Right::Title) && free);
    let standing = match standing {
        None if crew => json!(sails.standing(hull).standing_word),
        None => json!(right),
        Some(word) => json!(word),
    };
    let (docked, docked_port) = match berth_of(w, hull) {
        Berth::Docked { map, .. } => (true, Some(map.entry.clone())),
        // A rig is where the port's workshop, or her carrier there, has her.
        Berth::UnderWay | Berth::Elsewhere => {
            let facility = bay_work::facility_of(w, hull).ok();
            (false, facility.and_then(|at| at.port))
        }
    };
    let under_sale = bay_work::under_sale(w, hull);
    let damage_summary = crate::port::ship::damage_line(w, hull);

    let bay_state = store.bay_hull(hull);
    let bay_record = present(bay_state);

    let mut berthed_json = bay_record.and_then(|rec| {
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

    let mut active_order_json = bay_record.and_then(|rec| build_bay_order_json(w, rec, now_ic));

    let booked = free && bay_record.is_some_and(|rec| booked_by(rec, actor));
    for (block, told, whole) in [
        (&mut berthed_json, &BERTH_TOLD[..], full),
        (&mut active_order_json, &ORDER_TOLD, full || booked),
    ] {
        if let Some(block) = block.as_mut().filter(|_| !whole) {
            withhold(block, told);
        }
    }

    let bale_json = bay_record.and_then(|rec| {
        rec.bale.map(|b| {
            json!({
                "alloys_kg": b.alloys_kg,
                "fittings_kg": b.fittings_kg,
            })
        })
    });

    let shop_bale_json = port_id.map(|pid| build_shop_bale_json(w, store, pid));

    let unit = view.as_ref().map(|view| view.unit.clone());
    let unit = unit.or_else(|| crate::port::hull::live_unit_id(w, hull));
    let mut bay = json!({
        "hull_id": hull.to_string(),
        "hull_name": name_of(w, hull),
        "mark": view.as_ref().map_or_else(rig_mark, |view| Some(view.row.mark.clone())),
        "unit": unit.map(|unit| unit.to_string()),
        "class": view.as_ref().map_or("rig", |view| view.class_word()),
        "docked": docked,
        "standing": standing,
        "under_sale": under_sale,
        "damage_summary": damage_summary,
        "scrapped_ic": bay_record.and_then(|r| r.scrapped_ic),
        "bale": bale_json,
        "berthed": berthed_json,
        "active_order": active_order_json,
        "shop_bale": shop_bale_json,
    });
    bay = merged(bay, bay_totals(bay_state));
    bay = merged(bay, port_of_entry(w, docked_port.as_ref()));
    if !full {
        withhold(&mut bay, &TOLD_TO_ANYBODY);
    }
    bay
}

/// Whose an order is to the reader: the one who booked it, and one who acts for the organization
/// it is for.
fn share_in_order(
    w: &World,
    reader: Reader,
    requester: Option<ObjId>,
    beneficiary: Option<&PrincipalId>,
) -> Option<Share> {
    if requester == Some(reader.actor) {
        return Some(Share::Own);
    }
    let organization = beneficiary.filter(|who| matches!(who, PrincipalId::Organization(_)))?;
    reader.share(w, organization)
}

/// The orders that are the reader's to follow: open before closed, by [`Share`], the newest first.
fn orders_in_view<'a>(
    w: &World,
    reader: Reader,
    store: &'a TacsimStore,
    include_closed: bool,
) -> Vec<&'a WorksContract> {
    let orders: Vec<&WorksContract> = match reader.parties(w) {
        Some(parties) => parties
            .iter()
            .flat_map(|party| store.works.of(party, include_closed))
            .collect(),
        None if include_closed => store.works.all().collect(),
        None => store.works.open().collect(),
    };
    let mut seen: Vec<(Share, &WorksContract)> = orders
        .into_iter()
        .filter_map(|c| {
            let share = share_in_order(w, reader, Some(c.requester), Some(&c.beneficiary))?;
            Some((share, c))
        })
        .collect();
    seen.sort_by_key(|(share, c)| (c.closed.is_some(), *share, Reverse((c.booked_ic, c.id))));
    // One that the reader booked for an organization of theirs came from both.
    seen.dedup_by_key(|(_, c)| c.id);
    seen.into_iter().map(|(_, c)| c).collect()
}

/// Build the structured `port.industry` keyframe JSON for `actor`.
#[must_use]
fn build_port_industry_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    reader: Reader,
    params: &PortIndustryParams,
) -> Value {
    let actor = reader.actor;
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
    let actor_room = w.get(actor).and_then(|o| o.location);

    let desks = Desks {
        works: works::here(w, actor, Front::Works),
        yard: works::here(w, actor, Front::Yard),
    };
    let entry = [&desks.works, &desks.yard]
        .into_iter()
        .flatten()
        .map(|(entry, _)| entry.clone())
        .next();
    if entry.is_some() {
        frame.stand_at(port_of_entry(w, entry.as_ref()));
    }

    frame.put(
        "storage_grace_ic_days",
        json!(STORAGE_GRACE_SECS / DAY_SECS),
    );
    frame.put("max_open_contracts", json!(MAX_OPEN_CONTRACTS_PER_ACTOR));
    // An order whose own contract does not read has no row. It counts as an open one until it says
    // that it closed, and as the reader's own until it says who booked it.
    let dark: Vec<&DarkContract> = store
        .works
        .dark()
        .map(|(_, body)| body)
        .filter(|body| {
            share_in_order(w, reader, body.requester, body.beneficiary.as_ref()).is_some()
        })
        .collect();
    let open_dark = dark.iter().any(|body| !body.closed);
    let own_dark = dark
        .iter()
        .any(|body| !body.closed && body.requester.is_none_or(|who| who == actor));
    frame.put(
        "open_contract_count",
        json!((!own_dark).then(|| works::open_orders_of(w, actor))),
    );

    frame.section("facilities", || {
        desks.each(|front, desk| build_facility_json(ctx, w, actor, front, desk))
    });
    frame.section("recipes", || {
        desks.each(|front, desk| build_recipes_json(w, store, front, desk))
    });
    frame.section("orders", || {
        let include_closed = params.include_closed.unwrap_or(false);
        let seen = orders_in_view(w, reader, store, include_closed);
        // Read together for every order that waits to be collected.
        let waiting = seen.iter().take(MAX_ORDERS).filter(|c| {
            let bound = bound_order_in(ctx, c);
            to_collect(c, bound.as_ref().map(Option::as_ref).or(Err(())))
        });
        let lots = FrameLots {
            escrows: ctx.map_or_else(EscrowLots::new, |hook| {
                works::lots_of(hook, waiting.map(|c| c.escrow()))
            }),
            ..FrameLots::default()
        };
        let list = capped(seen, MAX_ORDERS, |c| {
            build_order_json(ctx, w, store, actor, &desks, &lots, c)
        });
        marked(list, open_dark || (include_closed && !dark.is_empty()))
    });
    frame.section("bay", || {
        // Once for the whole section (B-555).
        let sails = Sails::of(w, actor);
        let ship = sails
            .active(w, actor_room, venue.as_ref())
            .filter(|ship| sails.may_view_stowage(w, ship.hull));
        let hulls = bay_hulls(
            ctx,
            w,
            store,
            reader,
            actor_room,
            ship.map(|ship| ship.hull),
            params.hull_id,
        );
        capped(hulls, MAX_BAY_HULLS, |hull| {
            let standing = ship
                .filter(|ship| ship.hull == hull)
                .map(|ship| ship.standing_word);
            build_bay_json(ctx, w, store, &sails, hull, standing, entry.as_ref())
        })
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::port::bay_work::{Bale, BayHull, BayJob, BayOrder, FacilityClass, QuotedJob};
    use crate::port::works::{Goods, WorksState};
    use crate::port_feed_wire::test_rig::{name_faults, pull, rows, wired_world};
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
        }) = handler.query(w, alice, &json!({ "sections": ["orders"] }))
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

        let closed_too = json!({ "sections": ["orders"], "include_closed": true });
        let Ok(OutputEvent::Panel {
            data: alice_all, ..
        }) = handler.query(w, alice, &closed_too)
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

        let Ok(OutputEvent::Panel { data: bob_data, .. }) = handler.query(w, bob, &closed_too)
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
        let reader = Reader::of(w, alice, None, "no").map_err(|_| "a reader")?;
        let params = PortIndustryParams {
            sections: Sections::default().or_all(&SECTIONS),
            ..Default::default()
        };
        let data = build_port_industry_frame(None, w, reader, &params);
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
            // Staff act for every organization, so they may ask for an order of one.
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
        let every = json!({ "include_closed": true, "include_every_organization": true });
        let frame = pull(&mut tw, staff, PORT_INDUSTRY_FEED, every).ok_or("the feed answers")?;
        let list = &frame["orders"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|r| r["id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=60).rev().chain((67..=70).rev()).collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(71));
        check_eq!(list["truncated"], json!(true));
        // The count is what the limit is of, however many more they are shown (B-487).
        check_eq!(frame["open_contract_count"], json!(60));

        // Staff who do not ask read their own business (B-501).
        let frame =
            pull(&mut tw, staff, PORT_INDUSTRY_FEED, all.clone()).ok_or("the feed answers")?;
        check_eq!(frame["orders"]["total"], json!(61));
        check_eq!(frame["open_contract_count"], json!(60));

        // Somebody else's orders are in no count.
        let frame = pull(&mut tw, bob, PORT_INDUSTRY_FEED, all).ok_or("the feed answers")?;
        check_eq!(frame["orders"]["total"], json!(10));
        check_eq!(frame["orders"]["truncated"], json!(false));
        Ok(())
    }

    /// An officer finds what anybody booked for their organization, and what they booked for it
    /// themselves is there once.
    #[test]
    fn an_order_for_ones_organization_is_there_once() -> TestResult {
        let mut tw = wired_world();
        let [officer, clerk] = ["Officer", "Clerk"].map(|name| tw.spawn_player(name));
        drop(tw.run(ObjId(1), "@org/create Guild"));
        let grant = format!("@org/grant #{}=Guild economy.account.post", officer.0);
        drop(tw.run(ObjId(1), &grant));
        let guild = tw
            .world()
            .module_state::<mush_org::OrgStore>()
            .and_then(|orgs| orgs.state().orgs().find(|org| org.name == "Guild"))
            .map(|org| PrincipalId::Organization(org.id))
            .ok_or("the guild")?;
        for (id, requester) in [(1, officer), (2, clerk)] {
            let mut order = sample_contract(id, requester, ObjId(0), None)?;
            order.beneficiary = guild.clone();
            tw.world_mut()
                .module_state_mut::<TacsimStore>()
                .ok_or("the store")?
                .works
                .insert(id, WorksState::Present(Box::new(order)));
        }
        for (who, told) in [(officer, &[1, 2][..]), (clerk, &[2])] {
            let args = json!({ "sections": ["orders"] });
            let frame = pull(&mut tw, who, PORT_INDUSTRY_FEED, args).ok_or("answers")?;
            let ids: Vec<u64> = rows(&frame["orders"])?
                .iter()
                .filter_map(|row| row["id"].as_u64())
                .collect();
            check_eq!((who, &ids[..]), (who, told));
        }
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
        // Staff act for every organization, so they may ask for an order of one.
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
        for (reader, ask, unreadable, rows, open) in [
            (alice, None, true, 0, Value::Null),
            (staff, None, false, 0, json!(0)),
            // It is Alice's, so it counts against no limit of theirs.
            (staff, Some("include_every_organization"), true, 0, json!(0)),
            (bob, None, false, 1, json!(1)),
            (bob, Some("include_closed"), true, 1, json!(1)),
        ] {
            let args: Value = ask
                .map(|name| (name.to_owned(), json!(true)))
                .into_iter()
                .collect();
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
        use crate::port_feed_wire::test_rig::{port_map_at_ceres, yard_ship};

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
            contract: Some(77),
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
            &[
                "/bay/rows/0/active_order",
                "/bay/rows/0/bale",
                "/bay/rows/0/berthed",
            ],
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
            let shown = sample["bay"]["rows"][0]["active_order"]["jobs"]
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

    /// **B-490**: the materials are counted in the escrow only while they are there. The work takes
    /// them out, so an order that runs or is done was given its whole bill; and of one that is
    /// closed, or whose work order does not read, nobody can say.
    #[test]
    fn a_bill_is_not_short_once_the_work_has_its_materials() -> TestResult {
        let mut c = sample_contract(1, ObjId(7), ObjId(8), None)?;
        check!(materials_of(&c, Ok(None)) == Materials::InEscrow);
        check!(materials_of(&c, Err(())) == Materials::Unknown);
        c.delivered_ic = Some(5);
        check!(materials_of(&c, Ok(None)) == Materials::AllDelivered);
        check!(materials_of(&c, Err(())) == Materials::AllDelivered);
        c.closed = Some(Close::Collected);
        check!(materials_of(&c, Ok(None)) == Materials::Unknown);
        Ok(())
    }

    /// **A frame's cost** (B-485): each order that is short of parts asks what the same hold carries,
    /// and one reading, good or bad, answers them all.
    #[test]
    fn the_lots_of_a_hold_are_read_once_for_every_order() {
        let lots = FrameLots::default();
        let read = std::cell::Cell::new(0);
        for (vault, found) in [(1, Ok(Vec::new())), (2, Err("dark".to_owned()))] {
            for _ in 0..3 {
                let told = lots.at(EndpointRef(mush_economy::VaultId(vault)), || {
                    read.set(read.get() + 1);
                    found.clone()
                });
                assert_eq!(told, found);
            }
        }
        assert_eq!(read.get(), 2);
    }

    /// **B-489**: work in a carrier's bay takes twice as long, and away from port nobody is charged.
    #[test]
    fn a_job_in_a_carriers_bay_has_its_own_time_and_no_price() -> TestResult {
        let tw = enabled_world();
        let mut rec = BayHull::new(ObjId(777));
        let mut order: BayOrder = serde_json::from_value(json!({
            "seq": 1, "requester": 5, "right": "title", "facility": 6, "class": "workshop",
            "jobs": [{ "job": { "job": "armor", "section": "bow" },
                       "cost_minor": 2_500, "secs": 3_600, "points": 10 }],
            "fee_minor": 2_500, "contract": 9, "munitions_vault": null, "unit_revision": 1,
            "started_ic": 0, "due_ic": 3_600, "status": "open", "closed_ic": null, "note": null,
        }))?;
        let mut line = |order: &BayOrder| {
            rec.order = Some(order.clone());
            let sent = build_bay_order_json(tw.world(), &rec, 0).unwrap_or_default();
            sent["jobs"][0].clone()
        };
        let docked = line(&order);
        check_eq!(docked["duration_ic_secs"], json!(3_600));
        check_eq!(docked["cost_minor"], json!(2_500));
        order.class = FacilityClass::CarrierBay;
        order.contract = None;
        let away = line(&order);
        check_eq!(away["duration_ic_secs"], json!(7_200));
        check_eq!(away["cost_minor"], Value::Null);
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
