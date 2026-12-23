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

use std::cmp::Reverse;
use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, HookReadContext, ObjId, QueryHandler, World};
use mush_economy::Amount;
use mush_org::PrincipalId;
use mush_proto::{OutputEvent, RichText};
use serde::Deserialize;
use serde_json::{Value, json};

use crate::client_sync::decode_closed_params;
use crate::field::crew::{self, CrewCondition, CrewLocation, CrewRecord, Hold};
use crate::port::apply::{credit_scale, minor_of};
use crate::port::berth::{berth_debtor, berth_debts};
use crate::port::board::money;
use crate::port::coop::{helm_of, name_of, titled_to, trade_hulls};
use crate::port::orders::{self, Order, OrderState, OrdersState, PlanState, RunsAt, What};
use crate::port::owned;
use crate::port::passenger::store::{self as passenger_store, Booking, Phase as PassengerPhase};
use crate::port::passenger::{boarding_open, cancellation_open, economy as fare};
use crate::port::ship::{
    Berth, HullView, berth_of, command_refusal, damage_line, hull_view, is_hangar_port,
    may_view_stowage, off_the_lanes, operates, resolve_actor_hull, ship_line, standing_for_hull,
};
use crate::port::voyage::{self, VoyageState};
use crate::port::when::{NotBefore, hhmm_minutes};
use crate::port_feed_wire::{
    FeedFrame, NO_CAP, Sections, capped, disabled_frame, enabled_store, marked, merged, object_id,
    panel_reply, port_of_entry, port_of_venue_word, site_fields,
};
use crate::store::TacsimStore;

/// Pulled panel feed returning live authorized hulls, voyage/clearance status,
/// queued sailing orders, berth arrears, passenger bookings, and crew status.
pub const PORT_FLEET_FEED: &str = "port.fleet";

/// Schema version for `port.fleet`.
pub const PORT_FLEET_SCHEMA_VERSION: u32 = 1;

/// The sections a client may ask for by name.
pub(crate) const SECTIONS: [&str; 3] = ["hulls", "passengers", "crew_status"];
/// Why there is no row for the hull a client asked for. One line, whether there is no such ship or
/// the reader may not see her, so that a guess at a number learns nothing.
const NO_SUCH_HULL: &str = "No ship of that number is yours to see.";
/// Maximum authorized hulls included in one frame.
const MAX_FLEET_HULLS: usize = 16;
/// Maximum recent sailing-plan log lines returned per hull.
const MAX_RECENT_ORDER_LOGS: usize = 8;
/// Maximum passenger bookings returned in one frame.
const MAX_PASSENGER_BOOKINGS: usize = 32;

#[derive(Debug, Default, Deserialize)]
#[serde(deny_unknown_fields)]
struct PortFleetParams {
    #[serde(default, deserialize_with = "object_id")]
    hull_id: Option<ObjId>,
    #[serde(default)]
    include_completed_orders: Option<bool>,
    #[serde(default)]
    include_completed_passengers: Option<bool>,
    #[serde(default)]
    sections: Sections,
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

fn answer(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &Value,
) -> Result<OutputEvent, RichText> {
    const BAD_QUERY: &str = "Invalid port fleet query.";
    let parsed: PortFleetParams = decode_closed_params(w, actor, params, BAD_QUERY)?;
    parsed.sections.check(&SECTIONS, BAD_QUERY)?;
    let data = build_port_fleet_frame(ctx, w, actor, &parsed);
    panel_reply(
        PORT_FLEET_FEED,
        params,
        data,
        "Port fleet payload too large.",
    )
}

impl QueryHandler for PortFleetQuery {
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

/// The passage `port.trade` sends, with its times and its ports under this feed's names. Clients
/// read the other spelling there, so the shared object keeps it.
fn build_passage_json(w: &World, hull: ObjId) -> Option<Value> {
    let mut passage = voyage::passage_summary_json(w, hull)?;
    if let Some(fields) = passage.as_object_mut() {
        for (shared, sent) in [
            ("origin", "from_port_name"),
            ("destination", "to_port_name"),
            ("eta_ic_days", "eta_ic_days_text"),
            ("eta_real_seconds", "remaining_utc_secs"),
            ("eta_utc", "eta_text"),
        ] {
            if let Some(value) = fields.remove(shared) {
                fields.insert(sent.to_owned(), value);
            }
        }
    }
    Some(passage)
}

fn build_voyage_json(w: &World, store: &TacsimStore, actor: ObjId, hull: ObjId) -> Value {
    // Off the lanes her journey is only paused, and its arrival moves back with the clock (B-540).
    let passage = (!off_the_lanes(w, hull))
        .then(|| build_passage_json(w, hull))
        .flatten();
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
                "to": port_of_venue_word(w, Some(p.to_venue.as_str())),
                "occupants": p.occupants,
                "payload_kg": p.payload_kg,
                "filed_ic": p.filed_ic,
                "filed_utc": p.filed_at,
                "step_id": p.order.filter(|_| own),
                "attempt": own.then_some(p.attempt),
                "carried_rig_count": p.carried.len(),
                "left_behind_count": p.left_behind.len(),
                "plan": {
                    "route": p.plan.route.as_str(),
                    "law": p.plan.law.as_str(),
                    "depart_ic": p.plan.depart_ic,
                    "total_ic_secs": p.plan.total_s,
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
                "from": port_of_entry(w, Some(&d.from)),
                "to": port_of_venue_word(w, Some(d.to_venue.as_str())),
                "burn_t": d.burn_t,
                "crew_days": d.crew_days,
            })
        })
    });

    json!({
        "passage": passage,
        "record_unreadable": record_unreadable,
        "last_seq": (!record_unreadable).then(|| voyage_doc.map_or(0, |v| v.last_seq)),
        "pending": pending_json,
        "departed": departed_json,
    })
}

/// What one step of a plan does. The stored form keeps whole credits and bare object numbers, so the
/// step is written out here in the feed's own.
fn build_step_what_json(w: &World, what: &What) -> Value {
    let unit_price = |major: Option<u64>| major.and_then(|m| minor_of(m, credit_scale(w)));
    match what {
        What::Buy {
            good,
            qty,
            max_major,
            on_short,
        } => json!({
            "kind": "buy",
            "good": good.as_str(),
            "qty": qty,
            "max_unit_price_minor": unit_price(*max_major),
            "on_short": on_short,
        }),
        What::Sell {
            good,
            qty,
            min_major,
            on_short,
        } => json!({
            "kind": "sell",
            "good": good.as_str(),
            "qty": qty,
            "min_unit_price_minor": unit_price(*min_major),
            "on_short": on_short,
        }),
        What::Depart {
            to,
            not_before,
            not_after_s,
            on_fail,
            crew,
            throttle_permille,
            via,
        } => {
            let (when, not_before_utc, daily_utc_time) = match not_before {
                NotBefore::Now => ("now", None, None),
                NotBefore::Utc(at) => ("at", Some(at), None),
                NotBefore::UtcDaily(hhmm) => ("daily", None, Some(hhmm)),
            };
            json!({
                "kind": "depart",
                "to": port_of_venue_word(w, Some(to.as_str())),
                "when": when,
                "not_before_utc": not_before_utc,
                "daily_utc_text": daily_utc_time,
                "daily_utc_secs": daily_utc_time
                    .and_then(|hhmm| hhmm_minutes(hhmm))
                    .map(|minutes| minutes.saturating_mul(60)),
                "window_utc_secs": not_after_s,
                "on_fail": on_fail,
                "crew_ids": crew.iter().map(ObjId::to_string).collect::<Vec<_>>(),
                "throttle_permille": throttle_permille,
                "via": via.as_ref().map(CanonicalId::as_str),
            })
        }
        What::Stop => json!({ "kind": "stop" }),
        What::AwaitTv { slot, until_ic_h } => json!({
            "kind": "await_tv",
            "slot": slot,
            "wait_ic_secs": i64::from(*until_ic_h).saturating_mul(3_600),
        }),
    }
}

/// The hull's sailing plan as `+ship/orders` reads it to `actor`: only its author may read it, so
/// the next captain, a crew member and staff get null (B-503). The steps still to do go before the
/// finished ones, which a cut may take, and each says its place in the queue.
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
    let next_departure = orders::next_departure(w, doc);
    let mut steps: Vec<(usize, &Order, Option<RunsAt>)> = (1..)
        .zip(&doc.orders)
        .zip(orders::ports_of_orders(w, doc))
        .map(|((position, step), at)| (position, step, at))
        .filter(|(_, step, _)| include_completed || order_is_unfinished(step.state))
        .collect();
    steps.sort_by_key(|(_, step, _)| !order_is_unfinished(step.state));
    let steps = capped(steps, NO_CAP, |(position, step, at)| {
        let summary = goods.map(|g| orders::order_summary(w, g, &step.what));
        let venue = at.as_ref().and_then(|at| at.venue.as_ref());
        let port = merged(
            port_of_venue_word(w, venue.map(CanonicalId::as_str)),
            json!({ "port_name": at.as_ref().map(|at| at.name.as_str()) }),
        );
        let row = json!({
            "id": step.id,
            "position": position,
            "state": order_state_label(step.state),
            "attempt": step.attempt,
            "refusals": step.refusals,
            "retry_utc": step.retry_at,
            "due_utc": next_departure.filter(|_| doc.cursor == Some(step.id)),
            "awaited_ic": step.awaited,
            "summary": summary,
            "what": build_step_what_json(w, &step.what),
        });
        merged(row, port)
    });

    let recent_log = capped(
        doc.log.iter().rev().collect(),
        MAX_RECENT_ORDER_LOGS,
        |line| {
            json!({
                "at_utc": line.utc,
                "at_ic": line.ic,
                "step_id": line.order,
                "text": line.text.as_str(),
            })
        },
    );

    let hold_json = doc.hold.as_ref().map(|h| {
        json!({
            "step_id": h.order,
            "reason": h.reason.as_str(),
            "since_utc": h.since,
            "retry": h.retry,
        })
    });

    let inflight_json = doc.inflight.as_ref().map(|inf| {
        json!({
            "step_id": inf.order,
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
        "cursor_step_id": doc.cursor,
        "next_step_id": doc.next_id,
        "departs_utc": orders::departs_at(w, hull),
        "total_step_count": doc.orders.len(),
        "unfinished_step_count": doc.orders.iter().filter(|s| order_is_unfinished(s.state)).count(),
        "hold": hold_json,
        "inflight": inflight_json,
        "steps": steps,
        "recent_log": recent_log,
    }))
}

/// One of the captain's agreements, with what `+passage` says of its fare and whether
/// `+passage/board` and `+passage/cancel` are open (B-538).
fn build_passenger_json(w: &World, now_ic: i64, b: &Booking) -> Value {
    let remaining_deadline_ic_secs = b.deadline_ic.saturating_sub(now_ic).max(0);
    let journey_json = b.journey.as_ref().map(|j| {
        json!({
            "route": j.route.as_str(),
            "departed_ic": j.departed_ic,
            "arrival_ic": j.arrival_ic,
        })
    });
    let board_blocked = boarding_open(w, b).err();
    let cancel_blocked = cancellation_open(w, b).err();
    json!({
        "id": b.id,
        "npc_id": b.npc.to_string(),
        "npc_name": name_of(w, b.npc),
        "captain_id": b.captain.to_string(),
        "hull_id": b.hull.to_string(),
        "hull_name": name_of(w, b.hull),
        "from": port_of_venue_word(w, Some(b.origin.as_str())),
        "to": port_of_venue_word(w, Some(b.destination.as_str())),
        "fare_minor": b.fare_minor,
        "fare_text": money(w, Amount::from_minor(b.fare_minor)),
        "phase": passenger_phase_label(b.phase),
        "fare_reserved": fare::active(w, b),
        // The contract of a canceled passage settles too, with the fare back to the traveler.
        "paid": b.phase == PassengerPhase::Delivered && fare::settled(w, b),
        "can_board": board_blocked.is_none(),
        "board_blocked_text": board_blocked,
        "can_cancel": cancel_blocked.is_none(),
        "cancel_blocked_text": cancel_blocked,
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
    // The crew book names a port by its market's word.
    let at_port = |port: &str, fields: Value| merged(fields, port_of_venue_word(w, Some(port)));
    // Where `+sortie/condition` puts them: a running field's carrier goes before the record.
    let place = crew::crew_location(w, rec.character).unwrap_or_else(|| rec.location.clone());
    let location_json = match &place {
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
        CrewLocation::Stranded { site, unit } => merged(
            json!({
                "kind": "stranded",
                "unit_id": unit.to_string(),
                "unit_name": name_of(w, *unit),
            }),
            site_fields(w, Some(site)),
        ),
        CrewLocation::Port { port } => at_port(port, json!({ "kind": "port" })),
        CrewLocation::Captured {
            carrier,
            captor,
            since_ic,
        } => json!({
            "kind": "captured",
            "carrier_id": carrier.to_string(),
            "captor_id": captor.to_string(),
            "since_ic": since_ic,
            "extract_from_ic": crew::captive_bound_ic(w, *since_ic),
        }),
        CrewLocation::Processing {
            port,
            release_due_ic,
            charge,
        } => at_port(
            port,
            json!({
                "kind": "processing",
                "release_due_ic": release_due_ic,
                "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
                "charge_obligation_id": charge.map(|o| o.0),
            }),
        ),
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
        } => at_port(
            &port,
            json!({
                "kind": "processing",
                "release_due_ic": release_due_ic,
                "remaining_ic_secs": release_due_ic.saturating_sub(now_ic).max(0),
            }),
        ),
    });

    let treatment_json = rec.treatment.as_ref().map(|t| {
        let treatment = json!({
            "started_ic": t.started_ic,
            "due_ic": t.due_ic,
            "remaining_ic_secs": t.due_ic.saturating_sub(now_ic).max(0),
            "medical": t.medical,
        });
        at_port(&t.port, treatment)
    });

    let extraction_json = rec.extraction.as_ref().map(|ex| {
        let extraction = json!({
            "requested_ic": ex.requested_ic,
            "due_ic": ex.due_ic,
            "remaining_ic_secs": ex.due_ic.saturating_sub(now_ic).max(0),
            "abandoned": ex.abandoned,
            "forced": ex.forced,
        });
        at_port(&ex.port, extraction)
    });

    let extract_blocked = crew::extraction_open(w, rec.character).err();
    json!({
        "condition": condition_label(rec.condition),
        "at_ic": rec.at_ic,
        "in_custody": rec.in_custody(),
        "awaiting_pickup": rec.awaiting_pickup(),
        "can_extract": extract_blocked.is_none(),
        "extract_blocked_text": extract_blocked,
        "location": location_json,
        "hold": hold_json,
        "treatment": treatment_json,
        "extraction": extraction_json,
    })
}

/// The `crew_status` section: the reader's own record.
fn build_crew_status_section(w: &World, actor: ObjId, now_ic: i64) -> Value {
    json!(crew::crew_of(w, actor).map(|rec| build_crew_status_json(w, now_ic, rec)))
}

/// Whether `actor` may see `hull`. A captive sees the ships that are theirs, as `+ship` has it, and
/// not one they had a station on (B-504).
fn may_see(w: &World, actor: ObjId, hull: ObjId) -> bool {
    operates(w, actor, hull) || may_view_stowage(w, actor, hull)
}

/// The hulls the reader sails, the active one first, then the one their commands go to, then their
/// own (chartered, assigned or titled to them), then those they hold title to for an organization.
/// Each group goes by number.
fn hulls_of(w: &World, actor: ObjId, active: Option<ObjId>) -> Vec<ObjId> {
    let owner = PrincipalId::Object(actor);
    let commanded = helm_of(w, actor).map(|helm| helm.hull);
    let first: Vec<ObjId> = active
        .into_iter()
        .chain(commanded.filter(|hull| Some(*hull) != active))
        .collect();
    let mut others = trade_hulls(w, actor);
    others.retain(|hull| !first.contains(hull));
    others.sort_by_cached_key(|hull| {
        let own = titled_to(w, *hull, &owner)
            || standing_for_hull(w, actor, *hull).standing_word != "title";
        !own
    });
    first.into_iter().chain(others).collect()
}

/// The hulls the reader may see, in the order of [`hulls_of`]: the one asked for alone when they
/// named one.
fn hulls_in_view(
    w: &World,
    actor: ObjId,
    active: Option<ObjId>,
    requested: Option<ObjId>,
) -> Vec<(ObjId, HullView<'_>)> {
    let mut hulls: Vec<ObjId> = match requested {
        Some(hull) => vec![hull],
        None => hulls_of(w, actor, active),
    };
    hulls.retain(|hull| may_see(w, actor, *hull));
    hulls
        .into_iter()
        .filter_map(|hull| Some((hull, hull_view(w, hull)?)))
        .collect()
}

/// What is owed for `hull`'s berths at every port, or null when the debts are not the reader's: they
/// are the debtor, or act for the organization that is.
fn build_berth_arrears_json(w: &World, actor: ObjId, hull: ObjId) -> Option<Value> {
    let debtor = berth_debtor(w, hull).filter(|who| match who {
        PrincipalId::Object(id) => *id == actor,
        PrincipalId::Organization(_) => mush_economy::acts_for(w, actor, who),
        PrincipalId::System(_) => false,
    })?;
    let debts = berth_debts(w, &debtor, hull);
    let sum = |minor: i64, fields: &str| {
        json!({
            format!("{fields}_minor"): minor,
            format!("{fields}_text"): money(w, Amount::from_minor(minor)),
        })
    };
    let total = debts
        .values()
        .fold(0_i64, |sum, minor| sum.saturating_add(*minor));
    let ports: Vec<Value> = debts
        .iter()
        .map(|(port, minor)| {
            let entry = CanonicalId::new(port.as_str()).ok();
            merged(sum(*minor, "amount"), port_of_entry(w, entry.as_ref()))
        })
        .collect();
    Some(merged(sum(total, "total"), json!({ "ports": ports })))
}

/// Whether `+ship/order` and `+ship/undock` take `hull` from the reader now, and the line that
/// refuses when they do not (B-505).
fn build_commands_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    hull: ObjId,
) -> Value {
    let refused = command_refusal(w, actor, hull);
    let order_blocked = refused.clone().or_else(|| {
        let refusal = orders::filing_open(w, actor, hull).err()?;
        Some(refusal.to_string())
    });
    let undock_blocked = refused.or_else(|| {
        let book = || ctx.map_or(Err(String::new()), passenger_store::list_in);
        let refusal = voyage::clearance_open(w, actor, hull, book).err()?;
        Some(refusal.line)
    });
    json!({
        "can_order": order_blocked.is_none(),
        "order_blocked_text": order_blocked,
        "can_undock": undock_blocked.is_none(),
        "undock_blocked_text": undock_blocked,
        "may_trade_hold": trade_hulls(w, actor).contains(&hull),
    })
}

/// Where a ship is, in one word (B-540).
fn berth_word(w: &World, hull: ObjId, berth: &Berth<'_>) -> &'static str {
    match berth {
        Berth::Docked { def, .. } if is_hangar_port(def) => "docked",
        Berth::Docked { .. } => "settled",
        Berth::UnderWay if off_the_lanes(w, hull) => "free_flight",
        Berth::UnderWay => "under_way",
        Berth::Elsewhere => "elsewhere",
    }
}

fn build_hull_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    active: Option<ObjId>,
    (hull, view): (ObjId, HullView<'_>),
    include_completed_orders: bool,
) -> Value {
    let berth = berth_of(w, hull);
    let docked_port = match berth {
        Berth::Docked { map, .. } => Some(&map.entry),
        Berth::UnderWay | Berth::Elsewhere => None,
    };
    let row = json!({
        "hull_id": hull.to_string(),
        "hull_name": name_of(w, hull),
        "mark": view.row.mark,
        "unit": view.unit.to_string(),
        "class": view.class_word(),
        "standing": standing_for_hull(w, actor, hull).standing_word,
        "is_active": active == Some(hull),
        "is_commanded": helm_of(w, actor).is_some_and(|helm| helm.hull == hull),
        "berth": berth_word(w, hull, &berth),
        "aboard": voyage::aboard(w, hull, actor),
        "berth_arrears": build_berth_arrears_json(w, actor, hull),
        "status_line": ship_line(w, &view),
        "damage_summary": damage_line(w, hull),
        "voyage": build_voyage_json(w, store, actor, hull),
        "orders_plan": build_orders_plan_json(w, store, actor, hull, include_completed_orders),
    });
    let row = merged(row, build_commands_json(ctx, w, actor, hull));
    merged(row, port_of_entry(w, docked_port))
}

/// The `hulls` section: the ships of [`hulls_in_view`].
fn build_hulls_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    active: Option<ObjId>,
    requested: Option<ObjId>,
    include_completed_orders: bool,
) -> Value {
    let seen = hulls_in_view(w, actor, active, requested);
    let list = capped(seen, MAX_FLEET_HULLS, |hull| {
        build_hull_json(ctx, w, store, actor, active, hull, include_completed_orders)
    });
    // Whoever would have a yard-built ship in their list is told when her register row does not
    // read.
    let unreadable = owned::dark_hulls_of(w, actor)
        .into_iter()
        .any(|hull| requested.is_none_or(|asked| asked == hull));
    marked(list, unreadable)
}

/// The captain's own agreements, as `+passage` lists them: crew aboard and her next captain do not
/// read the fares (B-507). Those on the hull asked for alone, when the reader named one. Live before
/// finished, the newest first.
fn build_passengers_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    now_ic: i64,
    requested: Option<ObjId>,
    include_completed: bool,
) -> Value {
    let live = |b: &Booking| matches!(b.phase, PassengerPhase::Booked | PassengerPhase::Aboard);
    // One bad receipt fails the whole book, as it does for `+passage`, so every reader is told the
    // same and nobody learns whose it is.
    let book = ctx.and_then(|hook| {
        passenger_store::list_in(hook)
            .inspect_err(|error| {
                tracing::warn!(%error, "tacsim: the passenger book cannot be read");
            })
            .ok()
    });
    let unreadable = book.is_none();
    let mut seen: Vec<Booking> = book
        .into_iter()
        .flatten()
        .filter(|b| b.captain == actor && requested.is_none_or(|hull| b.hull == hull))
        .filter(|b| include_completed || live(b))
        .collect();
    seen.sort_by_key(|b| (!live(b), Reverse(b.id)));
    let list = capped(seen, MAX_PASSENGER_BOOKINGS, |b| {
        build_passenger_json(w, now_ic, &b)
    });
    marked(list, unreadable)
}

/// Build the structured `port.fleet` keyframe JSON for `actor`.
#[must_use]
fn build_port_fleet_frame(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    params: &PortFleetParams,
) -> Value {
    let Some(store) = enabled_store(w) else {
        return disabled_frame(PORT_FLEET_FEED, PORT_FLEET_SCHEMA_VERSION);
    };
    let mut frame = FeedFrame::open(
        w,
        actor,
        PORT_FLEET_FEED,
        PORT_FLEET_SCHEMA_VERSION,
        &params.sections,
    );
    let now_ic = w.world_ic_now().at;
    let actor_room = w.get(actor).and_then(|o| o.location);
    let commanded = helm_of(w, actor).map(|helm| helm.hull);
    // Aboard a ship they may not see, a captor's or a friend's, the reader's own is the active one.
    let active = resolve_actor_hull(w, actor, actor_room, frame.venue.as_ref())
        .map(|resolved| resolved.hull)
        .filter(|hull| may_see(w, actor, *hull))
        .or(commanded);
    frame.put("active_hull_id", json!(active.map(|h| h.to_string())));
    frame.put("commanded_hull_id", json!(commanded.map(|h| h.to_string())));
    // One whose record does not read is marked in `hulls` for whoever would have her there.
    let refused = params.hull_id.is_some_and(|hull| {
        hulls_in_view(w, actor, active, Some(hull)).is_empty()
            && !owned::dark_hulls_of(w, actor).contains(&hull)
    });
    frame.put("hull_refused_text", json!(refused.then_some(NO_SUCH_HULL)));

    frame.section("hulls", || {
        let completed = params.include_completed_orders.unwrap_or(false);
        build_hulls_section(ctx, w, store, actor, active, params.hull_id, completed)
    });
    frame.section("passengers", || {
        let completed = params.include_completed_passengers.unwrap_or(false);
        build_passengers_json(ctx, w, actor, now_ic, params.hull_id, completed)
    });
    frame.section("crew_status", || {
        build_crew_status_section(w, actor, now_ic)
    });
    frame.finish()
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::field::crew::{CREW_FORMAT, CrewBook, Treatment};
    use crate::port::families::PortHandles;
    use crate::port::orders::{HoldNote, LogLine, OnShort, Orders};
    use crate::port::passenger::{self, store::BookingKey};
    use crate::port_feed_wire::test_rig::{
        self, handles_mut, name_faults, port_map_at_ceres, rows, stage_lane, wired_world, with_ctx,
        yard_ship,
    };
    use mush_core::{Flags, ObjKind};
    use mush_proto::PanelFrameKind;
    use smol_str::SmolStr;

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
        stage_lane(tw.world_mut())?;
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
        let stranded = CrewRecord {
            location: CrewLocation::Stranded {
                site: CanonicalId::new("occator_port")?,
                unit: ObjId(12),
            },
            ..rec.clone()
        };
        crew::hold_for_tests(tw.world_mut(), rec);

        let w = &tw.engine().world;
        let crew_status = PortFleetParams {
            sections: Sections::default().or_all(&["crew_status"]),
            ..Default::default()
        };
        let alice_frame = build_port_fleet_frame(None, w, alice, &crew_status);
        check_eq!(alice_frame["enabled"], json!(true));
        if !alice_frame["crew_status"].is_null() {
            check_eq!(alice_frame["crew_status"]["condition"], json!("injured"));
            check_eq!(alice_frame["crew_status"]["in_custody"], json!(false));
            check_eq!(
                alice_frame["crew_status"]["treatment"]["medical"],
                json!(true)
            );
        }

        // The crew book has the market's word; the frame gives the port its three names.
        let treatment = &alice_frame["crew_status"]["treatment"];
        check_eq!(treatment["port"], json!("ceres_port"));
        check_eq!(treatment["venue"], json!("ceres"));
        check!(treatment["port_name"].is_string(), "{treatment}");
        check_eq!(name_faults(&alice_frame), Vec::<String>::new());

        // Bob must never see Alice's crew/medical record.
        let bob_frame = build_port_fleet_frame(None, w, bob, &crew_status);
        check_eq!(bob_frame.get("crew_status"), Some(&Value::Null));

        crew::hold_for_tests(tw.world_mut(), stranded.clone());
        let stranded = build_crew_status_json(tw.world(), 600, &stranded);
        check!(stranded["location"]["port_name"].is_string(), "{stranded}");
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
        check_eq!(
            active_only["steps"]["rows"].as_array().map(Vec::len),
            Some(1)
        );
        check_eq!(
            active_only["recent_log"]["rows"].as_array().map(Vec::len),
            Some(MAX_RECENT_ORDER_LOGS)
        );
        check_eq!(active_only["hold"]["reason"], json!("Hold full."));
        check_eq!(active_only["hold"]["step_id"], json!(2));
        // The newest lines, the last one first, and how many there are.
        let log = &active_only["recent_log"];
        check_eq!(log["rows"][0]["text"], json!("step 12"));
        check_eq!(log["total"], json!(12));
        check_eq!(log["truncated"], json!(true));
        check_eq!(name_faults(&active_only), Vec::<String>::new());

        let with_done = build_orders_plan_json(w, store, alice, hull, true)
            .ok_or("missing full orders plan")?;
        // The step still to do is first, since a cut takes the last, and each has its place.
        let steps: Vec<Value> = rows(&with_done["steps"])?
            .iter()
            .map(|step| json!([step["id"], step["position"], step["state"]]))
            .collect();
        check_eq!(steps, [json!([2, 2, "held"]), json!([1, 1, "done"])]);
        Ok(())
    }

    /// **B-553**: past the cap an organization's ship goes before one of the reader's own, though hers
    /// has the highest number. The ship they are aboard is first of all.
    #[test]
    fn a_cut_hull_list_keeps_the_readers_own() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        // Staff act for every organization, so they hold title to its ships as an officer does.
        let staff = ObjId(1);
        let mut hulls = Vec::new();
        for n in 1..=u32::try_from(MAX_FLEET_HULLS)? + 2 {
            let owner = if n == u32::try_from(MAX_FLEET_HULLS)? + 2 {
                PrincipalId::Object(staff)
            } else {
                PrincipalId::Organization(mush_org::OrgId(7))
            };
            hulls.push(yard_ship(&mut tw, n, &format!("Dray {n}"), owner)?);
        }
        let own = hulls.pop().ok_or("the reader's own")?;
        let listed = hulls_of(tw.world(), staff, None);
        check_eq!(listed.first(), Some(&own));
        check_eq!(listed.get(1..), Some(hulls.as_slice()));

        // The same through the engine. A plan's log is cut too, its newest lines first.
        let mut plan = Orders::fresh(own, staff, 1);
        for i in 1..=12_u32 {
            plan.log.push(LogLine {
                utc: i64::from(i) * 10,
                ic: i64::from(i) * 240,
                order: 2,
                text: format!("step {i}"),
            });
        }
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .orders
            .insert(own, plan);
        let frame = test_rig::pull(&mut tw, staff, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
        let list = &frame["hulls"];
        check_eq!(rows(list)?.len(), MAX_FLEET_HULLS);
        check_eq!(list["total"], json!(MAX_FLEET_HULLS + 2));
        check_eq!(list["truncated"], json!(true));
        check_eq!(list["rows"][0]["hull_id"], json!(own.to_string()));
        let log = &list["rows"][0]["orders_plan"]["recent_log"];
        check_eq!(rows(log)?.len(), MAX_RECENT_ORDER_LOGS);
        check_eq!(log["rows"][0]["text"], json!("step 12"));
        check_eq!(log["total"], json!(12));

        // A stranger who asks for a hull by its number learns nothing, not even that there is one.
        let bob = tw.spawn_player("Bob");
        let no_hulls =
            json!({ "rows": [], "total": 0, "truncated": false, "record_unreadable": false });
        for hull in [own, ObjId(4_000_000)] {
            let asked = json!({ "hull_id": hull.to_string() });
            let frame = test_rig::pull(&mut tw, bob, PORT_FLEET_FEED, asked).ok_or("answers")?;
            check_eq!(frame["hulls"], no_hulls);
            check_eq!(frame["hull_refused_text"], json!(NO_SUCH_HULL));
        }
        // Who asks for no hull, or for one that is theirs to see, is refused nothing.
        for (who, args) in [
            (bob, json!({})),
            (staff, json!({ "hull_id": own.to_string() })),
        ] {
            let frame = test_rig::pull(&mut tw, who, PORT_FLEET_FEED, args).ok_or("answers")?;
            check_eq!(frame["hull_refused_text"], Value::Null);
        }

        let aboard = hulls.remove(4);
        let listed = hulls_of(tw.world(), staff, Some(aboard));
        check_eq!(listed.get(..2), Some([aboard, own].as_slice()));
        check_eq!(listed.get(2..), Some(hulls.as_slice()));

        // B-552: a ship whose register row does not read has no row here, so whoever holds her
        // title is told that the list is not whole. A stranger who asks for her still learns
        // nothing.
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .yard
            .owned
            .insert(own, crate::port::owned::Held::Unreadable);
        let ask = |hull: ObjId| json!({ "hull_id": hull.to_string() });
        for (args, unreadable) in [(json!({}), true), (ask(own), true), (ask(aboard), false)] {
            let frame = test_rig::pull(&mut tw, staff, PORT_FLEET_FEED, args).ok_or("answers")?;
            check_eq!(frame["hulls"]["record_unreadable"], json!(unreadable));
            check_eq!(frame["hulls"]["total"].is_null(), unreadable);
            check_eq!(frame["hull_refused_text"], Value::Null);
        }
        let frame = test_rig::pull(&mut tw, bob, PORT_FLEET_FEED, ask(own)).ok_or("answers")?;
        check_eq!(frame["hulls"], no_hulls);
        check_eq!(frame["hull_refused_text"], json!(NO_SUCH_HULL));
        // Her owner still is, once taken: the ship is theirs (B-504).
        let taken = CrewLocation::Captured {
            carrier: aboard,
            captor: bob,
            since_ic: 0,
        };
        crew::hold_for_tests(tw.world_mut(), crew_record(staff, taken));
        let frame = test_rig::pull(&mut tw, staff, PORT_FLEET_FEED, ask(own)).ok_or("answers")?;
        check_eq!(frame["hulls"]["record_unreadable"], json!(true));
        Ok(())
    }

    fn crew_record(character: ObjId, location: CrewLocation) -> CrewRecord {
        CrewRecord {
            format: CREW_FORMAT,
            character,
            location,
            condition: CrewCondition::Fit,
            at_ic: 0,
            organizer: None,
            extraction: None,
            treatment: None,
            resolve_permille: None,
        }
    }

    /// What `line` answers `who`.
    fn said(tw: &mut mush_testkit::TestWorld, who: ObjId, line: &str) -> String {
        tw.run(who, line)
            .iter()
            .map(|(_, event)| format!("{event:?}\n"))
            .collect()
    }

    /// Put `debtor` in arrears for `hull`'s berth at `port`, as the port's tick does.
    fn owe_berth(
        tw: &mut mush_testkit::TestWorld,
        debtor: &PrincipalId,
        port: &str,
        hull: ObjId,
        minor: i64,
    ) -> TestResult {
        use mush_economy::{Account, AccountId, AccountStatus, InstrumentId};
        let (debit, credit) = match debtor {
            PrincipalId::Object(id) => (u64::from(id.0), 9_000),
            _ => (8_000, 9_000),
        };
        for (id, owner) in [
            (debit, debtor.clone()),
            (credit, PrincipalId::Object(mush_core::GOD)),
        ] {
            let account = Account {
                id: AccountId(id),
                owner,
                instrument: InstrumentId::new(crate::economy::CREDIT).ok_or("the credit")?,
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
            check!(with_ctx(tw, |ctx| mush_economy::open_account(ctx, account)));
        }
        let ns = crate::port::berth::berth_namespace(port, hull);
        let (debit, credit) = (AccountId(debit), AccountId(credit));
        let amount = Amount::from_minor(minor);
        let _ = with_ctx(tw, |ctx| {
            mush_economy::create_debt(ctx, debit, credit, amount, &ns)
        })
        .map_err(|e| format!("the debt: {e}"))?;
        Ok(())
    }

    fn mates_station() -> Result<mush_sim::StationId, &'static str> {
        mush_sim::StationId::new("mate").ok_or("a station id")
    }

    /// Give `hull` a cabin with `who` in it, at a station of hers.
    fn seat_aboard(tw: &mut mush_testkit::TestWorld, hull: ObjId, who: ObjId) -> TestResult {
        let w = tw.world_mut();
        let cabin = w.create(ObjKind::Room, "Cabin", ObjId(1), None)?;
        let dock = w.create(ObjKind::Room, "Dock", ObjId(1), None)?;
        let yard = &mut w.module_state_mut::<TacsimStore>().ok_or("the store")?.yard;
        if let Some(owned::Held::Present(row)) = yard.owned.get_mut(&hull)
            && let owned::OwnedBody::Ship(row) = &mut row.body
        {
            row.rooms.insert(CanonicalId::new("cabin")?, cabin.0);
        }
        w.move_to(who, cabin)?;
        let station = mates_station()?;
        let posture = mush_sim::passive_rules_value(json!({}))?;
        let channels = [mush_core::ChannelId::new("comms").ok_or("a channel")?].into();
        with_ctx(tw, |ctx| -> Result<(), String> {
            let domain =
                mush_sim::open_passive_domain(ctx, dock, dock).map_err(|e| e.to_string())?;
            let pose = mush_sim::data::Pose::passive(posture);
            mush_sim::place(ctx, hull, domain, pose).map_err(|e| e.to_string())?;
            mush_sim::declare_station(ctx, hull, &station, "mate", &channels, None, 1)
                .map_err(|e| e.to_string())?;
            mush_sim::commands::assign_station(ctx, hull, &station, who)
                .map_err(|e| e.to_string())?;
            Ok(())
        })?;
        Ok(())
    }

    /// **B-504, B-509**: a captive keeps the ships that are theirs and sees nothing of the captor's.
    /// Each `can_*` is false with the line that its command answers, and extraction opens at the
    /// moment the frame names.
    #[test]
    fn a_captive_keeps_their_own_ships_and_is_told_when_they_may_leave() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let (alice, bob) = (tw.spawn_player("Alice"), tw.spawn_player("Bob"));
        let own = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let captors = yard_ship(&mut tw, 2, "Grey Tern", PrincipalId::Object(bob))?;
        seat_aboard(&mut tw, captors, alice)?;
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .orders
            .insert(own, Orders::fresh(own, alice, 1));
        // At her station she sees both, and her commands go to her own.
        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        let free = pull(json!({})).ok_or("answers")?;
        let ids = |frame: &Value| -> Result<Vec<Value>, String> {
            let list = rows(&frame["hulls"])?;
            Ok(list.iter().map(|row| row["hull_id"].clone()).collect())
        };
        let (own_id, captors_id) = (json!(own.to_string()), json!(captors.to_string()));
        check_eq!(ids(&free)?, [captors_id.clone(), own_id.clone()]);
        check_eq!(free["active_hull_id"], captors_id);
        check_eq!(free["commanded_hull_id"], own_id);

        let bound = i64::from(crate::field::config(tw.world()).captive_bound_s);
        let now = tw.world().world_ic_now().at;
        let taken = |since_ic| CrewLocation::Captured {
            carrier: captors,
            captor: bob,
            since_ic,
        };
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, taken(now)));
        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        let held = pull(json!({})).ok_or("answers")?;
        check_eq!(json!(ids(&held)?), json!([own_id]));
        check_eq!(held["active_hull_id"], own_id);
        let ask = json!({ "hull_id": captors_id });
        check_eq!(ids(&pull(ask).ok_or("answers")?)?, Vec::<Value>::new());
        let row = &held["hulls"]["rows"][0];
        check_eq!(row["orders_plan"]["author_id"], json!(alice.to_string()));
        let status = &held["crew_status"];
        check_eq!(status["location"]["extract_from_ic"], json!(now + bound));
        for (gate, text, line) in [
            (
                &row["can_order"],
                &row["order_blocked_text"],
                "+ship/order stop",
            ),
            (
                &row["can_undock"],
                &row["undock_blocked_text"],
                "+ship/undock stickney",
            ),
            (
                &status["can_extract"],
                &status["extract_blocked_text"],
                "+sortie/extract",
            ),
        ] {
            check_eq!((line, gate), (line, &json!(false)));
            let text = text.as_str().ok_or("a reason")?;
            let answer = said(&mut tw, alice, line);
            check!(answer.contains(text), "{line}: {answer}, not {text}");
        }
        check!(said(&mut tw, alice, "+ship").contains("Salt Moth"));

        // Past the bound it opens, and once asked for it is on its way.
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, taken(now - bound)));
        let extract = |tw: &mut mush_testkit::TestWorld| -> Result<Value, &'static str> {
            let frame = test_rig::pull(tw, alice, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
            let status = &frame["crew_status"];
            Ok(json!([
                status["can_extract"],
                status["extract_blocked_text"]
            ]))
        };
        check_eq!(extract(&mut tw)?, json!([true, null]));
        check!(said(&mut tw, alice, "+sortie/extract").contains("Extraction requested"));
        let coming = extract(&mut tw)?;
        check_eq!(coming[0], json!(false));
        let text = coming[1].as_str().ok_or("a reason")?;
        check!(text.contains("already on its way"), "{text}");
        check!(said(&mut tw, alice, "+sortie/extract").contains(text));

        // A passenger set free aboard a ship that is not theirs may ask, and nobody at a port.
        let released = CrewLocation::Carrier { hull: captors };
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, released));
        tw.world_mut().move_to(alice, captors)?;
        check_eq!(extract(&mut tw)?, json!([true, null]));
        let ashore = CrewLocation::Port {
            port: SmolStr::new("ceres"),
        };
        crew::hold_for_tests(tw.world_mut(), crew_record(alice, ashore));
        check_eq!(extract(&mut tw)?, json!([false, crew::NOT_STRANDED]));
        Ok(())
    }

    /// **B-552**: a member who may only fly an organization's ship has her in the list, so they too
    /// are told when her register row does not read. Another member is told nothing.
    #[test]
    fn a_pilot_without_office_is_told_that_the_ship_does_not_read() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let staff = ObjId(1);
        let _ = tw.run(staff, "@org/create Harbor House");
        let house = tw
            .world()
            .module_state::<mush_org::OrgStore>()
            .and_then(|store| store.state().orgs().find(|org| org.name == "Harbor House"))
            .map(|org| org.id)
            .ok_or("the house")?;
        let (pilot, clerk) = (tw.spawn_player("Pilot"), tw.spawn_player("Clerk"));
        for (who, capability) in [(pilot, "unit.deploy"), (clerk, "relay.speak")] {
            let _ = tw.run(staff, &format!("@org/grant {who}={} {capability}", house.0));
        }
        let friends = yard_ship(&mut tw, 1, "Grey Tern", PrincipalId::Object(staff))?;
        let hull = yard_ship(&mut tw, 2, "Dray 1", PrincipalId::Organization(house))?;
        check!(!owned::titled_for(tw.world(), hull, pilot));

        // B-510: at a station of a friend's ship they still have the House's, and it is theirs to fly
        // and not to trade from. An officer trades from it.
        let officer = tw.spawn_player("Officer");
        let _ = tw.run(
            staff,
            &format!("@org/grant {officer}={} economy.account.post", house.0),
        );
        check!(owned::titled_for(tw.world(), hull, officer));
        let home = tw.world().get(pilot).and_then(|o| o.location);
        seat_aboard(&mut tw, friends, pilot)?;
        for (who, want) in [
            (
                pilot,
                json!([
                    [friends.to_string(), "crew", false, false],
                    [hull.to_string(), "title", true, false],
                ]),
            ),
            (officer, json!([[hull.to_string(), "title", true, true]])),
        ] {
            let frame =
                test_rig::pull(&mut tw, who, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
            let sent: Vec<Value> = rows(&frame["hulls"])?
                .iter()
                .map(|row| {
                    json!([
                        row["hull_id"],
                        row["standing"],
                        row["is_commanded"],
                        row["may_trade_hold"]
                    ])
                })
                .collect();
            check_eq!((who, json!(sent)), (who, want));
        }
        // As a visitor the friend's ship is not theirs to see.
        let station = mates_station()?;
        with_ctx(&mut tw, |ctx| {
            mush_sim::vacate_station(ctx, friends, &station, pilot).map_err(|e| e.to_string())
        })?;
        let frame = test_rig::pull(&mut tw, pilot, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
        check_eq!(frame["active_hull_id"], json!(hull.to_string()));
        check_eq!(frame["hulls"]["total"], json!(1));
        tw.world_mut().move_to(pilot, home.ok_or("a room")?)?;

        for (dark, pilots) in [
            (false, json!([1, 1, false])),
            (true, json!([0, null, true])),
        ] {
            if dark {
                tw.world_mut()
                    .module_state_mut::<TacsimStore>()
                    .ok_or("the store")?
                    .yard
                    .owned
                    .insert(hull, owned::Held::Unreadable);
            }
            for (who, seen) in [(pilot, pilots), (clerk, json!([0, 0, false]))] {
                let frame =
                    test_rig::pull(&mut tw, who, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
                let list = &frame["hulls"];
                let sent = json!([rows(list)?.len(), list["total"], list["record_unreadable"]]);
                check_eq!((who, dark, sent), (who, dark, seen));
            }
        }

        // With a ship of their own their commands would not go to the House's, so she would not be in
        // their list and it is whole. An officer would trade from her.
        for who in [pilot, officer] {
            yard_ship(&mut tw, 2 + who.0, "Own", PrincipalId::Object(who))?;
        }
        for (who, unreadable) in [(pilot, false), (officer, true)] {
            let frame =
                test_rig::pull(&mut tw, who, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
            let list = &frame["hulls"];
            check_eq!(rows(list)?.len(), 1);
            check_eq!((who, &list["record_unreadable"]), (who, &json!(unreadable)));
        }
        Ok(())
    }

    /// **B-506**: what is owed for a ship's berths is her debtor's, at every port, wherever she lies.
    /// Whoever acts for an organization reads its debts; a pilot of its ship, her crew and staff do
    /// not.
    #[test]
    fn berth_arrears_are_the_debtors_at_every_port() -> TestResult {
        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let staff = ObjId(1);
        let _ = tw.run(staff, "@org/create Harbor House");
        let house = tw
            .world()
            .module_state::<mush_org::OrgStore>()
            .and_then(|store| store.state().orgs().find(|org| org.name == "Harbor House"))
            .map(|org| org.id)
            .ok_or("the house")?;
        let (alice, mate) = (tw.spawn_player("Alice"), tw.spawn_player("Mate"));
        let (officer, pilot) = (tw.spawn_player("Officer"), tw.spawn_player("Pilot"));
        for (who, capability) in [(officer, "economy.account.post"), (pilot, "unit.deploy")] {
            let _ = tw.run(staff, &format!("@org/grant {who}={} {capability}", house.0));
        }
        let own = PrincipalId::Object(alice);
        let hull = yard_ship(&mut tw, 1, "Salt Moth", own.clone())?;
        let other = yard_ship(&mut tw, 2, "Brine Lark", own.clone())?;
        let houses = yard_ship(&mut tw, 3, "Dray 1", PrincipalId::Organization(house))?;
        seat_aboard(&mut tw, hull, mate)?;
        let org = PrincipalId::Organization(house);
        owe_berth(&mut tw, &own, "ceres_port", hull, 1_500)?;
        owe_berth(&mut tw, &own, "stickney_port", hull, 500)?;
        owe_berth(&mut tw, &own, "ceres_port", other, 70_000)?;
        owe_berth(&mut tw, &org, "ceres_port", houses, 2_500)?;

        let owed = |tw: &mut mush_testkit::TestWorld, who, hull: ObjId| -> Result<Value, String> {
            let ask = json!({ "hull_id": hull.to_string() });
            let frame = test_rig::pull(tw, who, PORT_FLEET_FEED, ask).ok_or("answers")?;
            let list = rows(&frame["hulls"])?;
            Ok(list.first().ok_or("her row")?["berth_arrears"].clone())
        };
        let sent = owed(&mut tw, alice, hull)?;
        check_eq!(sent["total_minor"], json!(2_000));
        let by_port: Vec<Value> = sent["ports"]
            .as_array()
            .ok_or("the ports")?
            .iter()
            .map(|row| json!([row["port"], row["venue"], row["amount_minor"]]))
            .collect();
        check_eq!(
            by_port,
            [
                json!(["ceres_port", "ceres", 1_500]),
                json!(["stickney_port", "stickney", 500])
            ]
        );
        check_eq!(name_faults(&sent), Vec::<String>::new());
        // The same debts as the command lists.
        let listed = said(&mut tw, alice, "+debts");
        for row in sent["ports"].as_array().into_iter().flatten() {
            let text = row["amount_text"].as_str().ok_or("a text")?;
            check!(listed.contains(text), "{listed}: {text}");
        }
        check_eq!(owed(&mut tw, officer, houses)?["total_minor"], json!(2_500));
        for (who, hull) in [(mate, hull), (staff, hull), (pilot, houses)] {
            check_eq!((who, owed(&mut tw, who, hull)?), (who, Value::Null));
        }
        Ok(())
    }

    /// **B-557**: the sample of what the other two fleet samples have no example of: a plan that is
    /// held, with a step of each kind, and a crew member who is not at liberty.
    #[test]
    fn the_held_sample_matches_the_live_frame() -> TestResult {
        use crate::field::crew::Extraction;

        let mut tw = wired_world();
        port_map_at_ceres(&mut tw)?;
        let alice = tw.spawn_player("Alice");
        let hull = yard_ship(&mut tw, 1, "Salt Moth", PrincipalId::Object(alice))?;
        let mut plan = Orders::fresh(hull, alice, 1);
        plan.state = PlanState::Held;
        plan.cursor = Some(1);
        plan.hold = Some(HoldNote {
            order: 1,
            reason: "The hold is full.".to_owned(),
            since: 100,
            retry: false,
        });
        plan.log.push(LogLine {
            utc: 100,
            ic: 2_400,
            order: 1,
            text: "The hold is full.".to_owned(),
        });
        let metals = CanonicalId::new("metals")?;
        let depart = |not_before, not_after_s, via| -> Result<What, Box<dyn std::error::Error>> {
            Ok(What::Depart {
                to: CanonicalId::new("stickney")?,
                not_before,
                not_after_s,
                on_fail: OnShort::Skip,
                crew: vec![ObjId(12)],
                throttle_permille: Some(800),
                via,
            })
        };
        let steps = [
            What::Buy {
                good: metals.clone(),
                qty: orders::Qty::Units(10),
                max_major: Some(40),
                on_short: OnShort::Partial,
            },
            What::Buy {
                good: CanonicalId::new("volatiles")?,
                qty: orders::Qty::Fill,
                max_major: None,
                on_short: OnShort::Hold,
            },
            What::Sell {
                good: metals,
                qty: orders::Qty::All,
                min_major: Some(30),
                on_short: OnShort::Skip,
            },
            depart(NotBefore::Utc(900), None, None)?,
            depart(
                NotBefore::UtcDaily("19:30".to_owned()),
                Some(3_600),
                Some(CanonicalId::new("luna")?),
            )?,
            What::AwaitTv {
                slot: Some(1),
                until_ic_h: 2,
            },
            What::Stop,
        ];
        for (id, what) in (1..).zip(steps) {
            let held = id == 1;
            plan.orders.push(Order {
                id,
                state: if held {
                    OrderState::Held
                } else {
                    OrderState::Pending
                },
                attempt: u32::from(held),
                refusals: u8::from(held),
                retry_at: held.then_some(160),
                announced: false,
                reached: None,
                what,
                awaited: None,
            });
        }
        tw.world_mut()
            .module_state_mut::<TacsimStore>()
            .ok_or("the store")?
            .orders
            .insert(hull, plan);
        owe_berth(
            &mut tw,
            &PrincipalId::Object(alice),
            "ceres_port",
            hull,
            1_500,
        )?;
        let ceres = SmolStr::new_static("ceres");
        let record = CrewRecord {
            format: CREW_FORMAT,
            character: alice,
            location: CrewLocation::Processing {
                port: ceres.clone(),
                release_due_ic: 90_000,
                charge: Some(mush_economy::ObligationId(4)),
            },
            condition: CrewCondition::Injured,
            at_ic: 500,
            organizer: None,
            extraction: Some(Extraction {
                port: ceres.clone(),
                requested_ic: 400,
                due_ic: 80_000,
                abandoned: false,
                forced: true,
                capture: None,
            }),
            treatment: Some(Treatment {
                port: ceres,
                started_ic: 500,
                due_ic: 85_000,
                medical: true,
            }),
            resolve_permille: None,
        };
        if let Some(book) = tw.world_mut().module_state_mut::<CrewBook>() {
            book.insert_for_test(record);
        }
        let npc = tw
            .world_mut()
            .create(ObjKind::Npc, "Leila", ObjId(1), None)?;
        let booking = Booking {
            schema: 1,
            id: 12,
            revision: 2,
            npc,
            captain: alice,
            hull,
            traveller_key: "leila".to_owned(),
            origin: "ceres".to_owned(),
            destination: "stickney".to_owned(),
            purse: 1,
            payee: 2,
            fare_minor: 35_000,
            accepted_ic: 100,
            deadline_ic: 90_000,
            contract: 12,
            phase: PassengerPhase::Delivered,
            journey: Some(passenger::store::JourneyProof {
                route: "stickney_ceres_direct".to_owned(),
                departed_ic: 200,
                arrival_ic: 2_000,
            }),
            delivered: Some(passenger::store::OutcomeStamp {
                at_ic: 2_100,
                at_utc: 2_100,
            }),
            cancelled: None,
        };
        let families = handles_mut(&mut tw)?.families.clone();
        test_rig::commit(&mut tw, &families.passengers, &BookingKey(12), booking)?;
        let mut index = passenger::store::BookingIndex::default();
        index.current.insert(npc.0, 12);
        test_rig::commit(&mut tw, &families.passenger_index, &0, index)?;
        let args = json!({ "include_completed_passengers": true });
        let frame = test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args).ok_or("answers")?;
        check_eq!(name_faults(&frame), Vec::<String>::new());
        check_eq!(
            rows(&frame["hulls"]["rows"][0]["orders_plan"]["steps"])?.len(),
            7
        );
        crate::port_feed_wire::port_sample::hold_sample(
            "port_fleet_held.json",
            &frame,
            &[
                "/hulls/rows/0/berth_arrears/ports",
                "/hulls/rows/0/orders_plan/hold",
                "/hulls/rows/0/orders_plan/recent_log/rows",
                "/crew_status/location",
                "/crew_status/hold",
                "/crew_status/treatment",
                "/crew_status/extraction",
                "/passengers/rows/0/journey",
            ],
        )?;
        Ok(())
    }

    /// **B-556**: a step's prices are in minor units, its crew are object ids, and its times say
    /// their clock.
    #[test]
    fn a_step_is_written_by_the_wire_rules() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let _ = tw.spawn_player("Alice");
        let w = &tw.engine().world;
        let buy = build_step_what_json(
            w,
            &What::Buy {
                good: CanonicalId::new("metals")?,
                qty: orders::Qty::Fill,
                max_major: Some(40),
                on_short: OnShort::Partial,
            },
        );
        let scale = 10_u64.pow(u32::from(credit_scale(w)));
        check_eq!(buy["max_unit_price_minor"], json!(40 * scale));
        check_eq!(buy["qty"], json!("fill"));
        let depart = build_step_what_json(
            w,
            &What::Depart {
                to: CanonicalId::new("stickney")?,
                not_before: NotBefore::Utc(900),
                not_after_s: Some(3_600),
                on_fail: OnShort::Hold,
                crew: vec![ObjId(12)],
                throttle_permille: None,
                via: None,
            },
        );
        check_eq!(depart["crew_ids"], json!(["#12"]));
        check_eq!(depart["to"]["port"], json!("stickney_port"));
        check_eq!(depart["to"]["venue"], json!("stickney"));
        check_eq!(depart["not_before_utc"], json!(900));
        check_eq!(depart["window_utc_secs"], json!(3_600));
        let wait = What::AwaitTv {
            slot: Some(1),
            until_ic_h: 2,
        };
        let wait = build_step_what_json(w, &wait);
        check_eq!(wait["wait_ic_secs"], json!(7_200));
        // The hour of a daily departure can be read without taking the text apart.
        let daily = What::Depart {
            to: CanonicalId::new("stickney")?,
            not_before: NotBefore::UtcDaily("19:30".to_owned()),
            not_after_s: None,
            on_fail: OnShort::Hold,
            crew: Vec::new(),
            throttle_permille: None,
            via: None,
        };
        let daily = build_step_what_json(w, &daily);
        check_eq!(daily["daily_utc_text"], json!("19:30"));
        check_eq!(daily["daily_utc_secs"], json!(70_200));
        for step in [buy, depart, wait, daily] {
            check_eq!(name_faults(&step), Vec::<String>::new());
        }
        Ok(())
    }

    /// **B-511**: an object id is taken as a frame writes it, or as a bare number.
    #[test]
    fn a_hull_is_asked_for_by_the_id_a_frame_sends() -> TestResult {
        for asked in [json!("#901"), json!(901)] {
            let params: PortFleetParams = serde_json::from_value(json!({ "hull_id": asked }))?;
            check_eq!(params.hull_id, Some(ObjId(901)));
        }
        for bad in [json!("901"), json!("#x"), json!(-1), json!([901])] {
            let refused = serde_json::from_value::<PortFleetParams>(json!({ "hull_id": bad }));
            check!(refused.is_err(), "{refused:?}");
        }
        let none: PortFleetParams = serde_json::from_value(json!({ "hull_id": null }))?;
        check_eq!(none.hull_id, None);
        Ok(())
    }

    #[test]
    fn a_voyage_record_that_does_not_read_has_no_last_sequence() -> TestResult {
        let hull = ObjId(888);
        for (state, unreadable, last) in [
            (VoyageState::Absent, false, json!(0)),
            (VoyageState::Unreadable, true, Value::Null),
        ] {
            let mut tw = enabled_world();
            let alice = tw.spawn_player("Alice");
            if matches!(state, VoyageState::Unreadable)
                && let Some(store) = tw.world_mut().module_state_mut::<TacsimStore>()
            {
                store.voyage_keys.insert(voyage::voyage_key(hull));
            }
            let w = &tw.engine().world;
            let store = enabled_store(w).ok_or("the store")?;
            let row = build_voyage_json(w, store, alice, hull);
            check_eq!(row["record_unreadable"], json!(unreadable));
            check_eq!(row["last_seq"], last);
        }
        Ok(())
    }

    /// **B-553**: past the cap a finished booking goes before a live one, and an old one before a new
    /// one. Another captain's are in no count.
    #[test]
    fn a_cut_passenger_list_keeps_the_live_bookings() -> TestResult {
        let mut tw = wired_world();
        stage_lane(tw.world_mut())?;
        let alice = tw.spawn_player("Alice");
        let bob = tw.spawn_player("Bob");
        let families = tw
            .world()
            .module_state::<PortHandles>()
            .ok_or("port handles")?
            .families
            .clone();
        let mut index = passenger::store::BookingIndex::default();
        for id in 1..=41_u64 {
            let npc = 9_000 + u32::try_from(id)?;
            let done = id > 30 && id <= 40;
            index.current.insert(npc, id);
            let booking = Booking {
                schema: 1,
                id,
                revision: 1,
                npc: ObjId(npc),
                captain: if id == 41 { bob } else { alice },
                hull: ObjId(901),
                traveller_key: "leila".to_owned(),
                origin: "ceres".to_owned(),
                destination: "stickney".to_owned(),
                purse: 1,
                payee: 2,
                fare_minor: 100,
                accepted_ic: 10,
                deadline_ic: 5_000,
                contract: id,
                phase: if done {
                    PassengerPhase::Delivered
                } else {
                    PassengerPhase::Booked
                },
                journey: done.then(|| passenger::store::JourneyProof {
                    route: "ceres_stickney".to_owned(),
                    departed_ic: 11,
                    arrival_ic: 19,
                }),
                delivered: done.then_some(passenger::store::OutcomeStamp {
                    at_ic: 20,
                    at_utc: 20,
                }),
                cancelled: None,
            };
            test_rig::commit(&mut tw, &families.passengers, &BookingKey(id), booking)?;
        }
        test_rig::commit(&mut tw, &families.passenger_index, &0, index)?;

        let mut pull = |args| test_rig::pull(&mut tw, alice, PORT_FLEET_FEED, args);
        let live = pull(json!({})).ok_or("the feed answers")?;
        check_eq!(live["passengers"]["total"], json!(30));
        check_eq!(live["passengers"]["truncated"], json!(false));
        check_eq!(
            live["passengers"]["rows"][0]["from"]["port"],
            json!("ceres_port")
        );
        check_eq!(name_faults(&live), Vec::<String>::new());
        let all = pull(json!({ "include_completed_passengers": true })).ok_or("answers")?;
        let list = &all["passengers"];
        let ids: Vec<u64> = rows(list)?
            .iter()
            .filter_map(|r| r["id"].as_u64())
            .collect();
        let want: Vec<u64> = (1..=30).rev().chain([40, 39]).collect();
        check_eq!(ids, want);
        check_eq!(list["total"], json!(40));
        check_eq!(list["truncated"], json!(true));
        // B-542: a client that asks for one ship gets the bookings on her alone.
        for (hull, total) in [("#901", 30), ("#902", 0)] {
            let asked = pull(json!({ "hull_id": hull })).ok_or("answers")?;
            check_eq!((hull, &asked["passengers"]["total"]), (hull, &json!(total)));
        }

        // B-552: one receipt that is gone fails the book, as it does for `+passage`. Every captain
        // is told so, and none is told whose it is or shown a shorter list as the whole.
        let mut index = passenger::store::BookingIndex::default();
        for id in 1..=42 {
            index.current.insert(9_000 + u32::try_from(id)?, id);
        }
        test_rig::commit(&mut tw, &families.passenger_index, &0, index)?;
        for reader in [alice, bob] {
            let frame =
                test_rig::pull(&mut tw, reader, PORT_FLEET_FEED, json!({})).ok_or("answers")?;
            check_eq!(
                frame["passengers"],
                json!({
                    "rows": [], "total": null, "truncated": false, "record_unreadable": true,
                })
            );
        }
        Ok(())
    }
}
