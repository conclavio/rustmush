//! The `hulls` section of `port.fleet`: the ships the reader sails or crews, with their voyages,
//! sailing plans and berth debts.

use std::collections::BTreeMap;
use std::sync::{Arc, Mutex, PoisonError};

use mush_core::{CanonicalId, CmdError, HookReadContext, ObjId, World};
use mush_economy::Amount;
use mush_org::PrincipalId;
use mush_sim::{CarrierJourney, JourneyBook, JourneyState};
use serde_json::{Value, json};

use crate::port::aim::ArriveBy;
use crate::port::apply::{credit_scale, minor_of};
use crate::port::berth::{berth_debtor_for, berth_debts};
use crate::port::board::{label_of, money};
use crate::port::chart::ChartRateLimiter;
use crate::port::coop::{helm_holder, name_of, titled_to};
use crate::port::epoch::record_at;
use crate::port::executor::{self, Trade};
use crate::port::orders::{
    self, NextDue, Order, OrderState, Orders, OrdersState, PlanState, RunsAt, What,
};
use crate::port::owned;
use crate::port::passenger::store as passenger_store;
use crate::port::refit::refit_refusals;
use crate::port::ship::{
    Berth, HullView, Sails, berth_of, berth_state, board_refusal, command_refusal, damage_line,
    hull_view, leave_refusal, off_the_lanes, posture_open, ship_line,
};
use crate::port::ship_mind::{self, MindState};
use crate::port::voyage::{self, VoyageState};
use crate::port::when::{NotBefore, hhmm_minutes};
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, port_of_entry, port_of_venue_word};
use crate::store::TacsimStore;
use crate::surface::retrieval::payable;

/// Maximum authorized hulls included in one frame.
const MAX_FLEET_HULLS: usize = 16;
/// Maximum recent sailing-plan log lines returned per hull.
const MAX_RECENT_ORDER_LOGS: usize = 8;

/// How often a reader gets the forecasts of their plan: as often as the sky chart, which plans passages
/// too.
#[derive(Clone, Debug, Default)]
pub(super) struct ForecastLimiter(Arc<Mutex<ChartRateLimiter>>);

/// **Whether `actor` may have a sailing plan dry-run now**, or the second from which they may.
/// `port.fleet`, `+ship/order check` and `+ship/plan` ask this one limit, because each of them does the
/// same work, so what a player asks of one counts for the others.
pub(crate) fn admit_forecast(w: &World, actor: ObjId) -> Result<(), Option<i64>> {
    let limiter = w.module_state::<ForecastLimiter>().ok_or(None)?;
    let mut limiter = limiter.0.lock().unwrap_or_else(PoisonError::into_inner);
    if limiter.admit(actor, w.now()) {
        Ok(())
    } else {
        Err(limiter.admits_from(actor))
    }
}

/// The dry run of a plan for its reader.
#[derive(Default)]
struct Forecasts {
    by_step: BTreeMap<u32, Result<Trade, String>>,
    /// When they asked too often: the second from which they get one again.
    from_utc: Option<i64>,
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

/// Every leg of `journey`. When she passes the end of one is known only while she is under way, and of
/// one that is behind her no more: a pause moves the whole journey back.
fn build_legs_json(w: &World, journey: &CarrierJourney) -> Vec<Value> {
    let flown = usize::try_from(journey.cursor()).unwrap_or(usize::MAX);
    let due = |leg: usize| {
        let ahead = leg >= flown && journey.state().is_under_way();
        ahead.then(|| journey.leg_due_at(leg)).flatten()
    };
    let names = voyage::leg_names(w, journey);
    let rows = names.into_iter().enumerate().map(|(leg, name)| {
        json!({
            "to_name": name,
            "ic_secs": journey.leg_secs(leg),
            "due_ic": due(leg),
            "is_done": leg < flown,
        })
    });
    rows.collect()
}

fn build_voyage_json(w: &World, store: &TacsimStore, actor: ObjId, hull: ObjId) -> Value {
    // Off the lanes her journey is only paused, and its arrival moves back with the clock (B-540).
    let on_the_lanes = !off_the_lanes(w, hull);
    let passage = on_the_lanes.then(|| build_passage_json(w, hull)).flatten();
    let journey = w
        .module_state::<JourneyBook>()
        .and_then(|book| book.get(hull));
    // The record of a voyage that stopped outlives the tow or the hand of staff that berths her.
    let stopped = journey.filter(|journey| {
        *journey.state() == JourneyState::Failed
            && !matches!(berth_of(w, hull), Berth::Docked { .. })
    });
    let flown = journey.filter(|journey| on_the_lanes && journey.state().is_under_way());
    let legs = flown.or(stopped).map(|journey| build_legs_json(w, journey));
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
                "held_text": voyage::launch_held(w, hull).then(|| voyage::held_line(w, hull, p)),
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
                    "coast_ic_secs": p.plan.legs.iter().map(|leg| i64::from(leg.coast_s)).sum::<i64>(),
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
        "legs": legs.unwrap_or_default(),
        "stopped_text": stopped.and_then(CarrierJourney::stopped_reason),
        "record_unreadable": record_unreadable,
        "last_seq": (!record_unreadable).then(|| voyage_doc.map_or(0, |v| v.last_seq)),
        "pending": pending_json,
        "departed": departed_json,
    })
}

/// What one step of a plan does. The stored form keeps whole credits and bare object numbers, so the
/// step is written out here in the feed's own.
pub(crate) fn build_step_what_json(w: &World, what: &What) -> Value {
    let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
    let label = |good: &CanonicalId| goods.map(|goods| label_of(goods, good));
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
            "good_label": label(good),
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
            "good_label": label(good),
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
            arrive,
            fuel_t,
        } => {
            let (arrive_utc, arrive_after) = match arrive {
                Some(ArriveBy::Utc(at)) => (Some(at), None),
                Some(ArriveBy::After(span)) => (None, Some(span)),
                None => (None, None),
            };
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
                "via_label": via.as_ref().map(|place| voyage::waypoint_label(w, place)),
                "arrive_utc": arrive_utc,
                "arrive_after_utc_secs": arrive_after,
                "fuel_t": fuel_t,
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

/// What one step would trade as things stand, or why nothing.
pub(crate) fn build_forecast_json(w: &World, trade: Result<Trade, String>) -> Value {
    let (units, at, cut_by) = match trade {
        Ok(trade) => {
            let cut_by = trade.cut_by();
            (trade.units, trade.at, cut_by)
        }
        Err(why) => (0, None, Some(why)),
    };
    let (price, vendor) = at.unzip();
    json!({
        "units": units,
        "unit_price_minor": price.map(Amount::minor),
        "unit_price_text": price.map(|price| money(w, price)),
        "vendor_name": vendor,
        "cut_by_text": cut_by,
    })
}

/// What the plan does next, as `Next due:` prints it.
fn build_next_due_json(w: &World, hull: ObjId, next: NextDue<'_>) -> Value {
    let (state, step, waits_for) = match next {
        NextDue::Done => ("done", None, None),
        NextDue::Paused(id) => ("paused", Some(id), None),
        NextDue::Held(id) => ("held", Some(id), None),
        NextDue::Inflight(id) => ("inflight", Some(id), None),
        NextDue::Departs { id, .. } => ("scheduled", Some(id), None),
        NextDue::NextTick(id) => ("next_tick", Some(id), None),
        NextDue::Parking { id, .. } => ("waiting", Some(id), Some("parking")),
        NextDue::Docking { id, .. } => ("waiting", Some(id), Some("docking")),
    };
    let due = match next {
        NextDue::Departs { due, .. } => Some(due),
        NextDue::Docking { not_before, .. } => not_before,
        _ => None,
    };
    json!({
        "step_id": step,
        "state": state,
        "due_utc": due,
        "waits_for": waits_for,
        "text": next.text(w, hull),
    })
}

/// What `+ship/order` does with step `id` of `plan`, and the line that refuses when it does not:
/// `blocked` where it takes nothing for this ship.
fn build_step_gates_json(plan: &Orders, id: u32, blocked: Option<&str>) -> Value {
    let refused = |by_step: Option<CmdError>| {
        let line = || by_step.map(|refused| refused.to_string());
        blocked.map(str::to_owned).or_else(line)
    };
    let (places, unmoved) = match orders::move_places(plan, id) {
        Ok(places) => (Some(places), None),
        Err(refusal) => (None, Some(refusal)),
    };
    let strike = refused(orders::strike_open(plan, id).err());
    let skip = refused(orders::skip_open(plan, id).err());
    let moves = refused(unmoved);
    let (first, last) = places.filter(|_| moves.is_none()).unzip();
    json!({
        "can_strike": strike.is_none(),
        "strike_blocked_text": strike,
        "can_skip": skip.is_none(),
        "skip_blocked_text": skip,
        "can_move": moves.is_none(),
        "move_blocked_text": moves,
        "move_min": first,
        "move_max": last,
    })
}

/// The hull's sailing plan as `+ship/orders` reads it to `actor`: only its author may read it, so
/// the next captain, a crew member and staff get null (B-503). The steps still to do go before the
/// finished ones, which a cut may take, and each says its place in the queue. `blocked` is why
/// `+ship/order` takes nothing for this ship from them now.
fn build_orders_plan_json(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    hull: ObjId,
    include_completed: bool,
    blocked: Option<&str>,
    mut forecasts: Forecasts,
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
    let ports = orders::ports_of_orders(w, doc);
    let mut steps: Vec<(usize, &Order, Option<&RunsAt>)> = (1..)
        .zip(&doc.orders)
        .zip(&ports)
        .map(|((position, step), at)| (position, step, at.as_ref()))
        .filter(|(_, step, _)| include_completed || order_is_unfinished(step.state))
        .collect();
    steps.sort_by_key(|(_, step, _)| !order_is_unfinished(step.state));
    let steps = capped(steps, NO_CAP, |(position, step, at)| {
        let summary = goods.map(|g| orders::order_summary(w, g, &step.what));
        let venue = at.and_then(|at| at.venue.as_ref());
        let port = merged(
            port_of_venue_word(w, venue.map(CanonicalId::as_str)),
            json!({ "port_name": at.map(|at| at.name.as_str()) }),
        );
        let row = json!({
            "id": step.id,
            "position": position,
            "state": order_state_label(step.state),
            "attempt": step.attempt,
            "refusals": step.refusals,
            "retry_utc": step.retry_at,
            "awaited_ic": step.awaited,
            "summary": summary,
            "what": build_step_what_json(w, &step.what),
            "forecast": forecasts.by_step.remove(&step.id).map(|trade| build_forecast_json(w, trade)),
        });
        let row = merged(row, build_step_gates_json(doc, step.id, blocked));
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

    let resume_blocked = blocked.map(str::to_owned).or_else(|| {
        let refused = orders::resume_open(doc).err()?;
        Some(refused.to_string())
    });
    Some(json!({
        "record_unreadable": false,
        "author_id": doc.author.to_string(),
        "rev": doc.rev,
        "state": plan_state_label(doc.state),
        "cursor_step_id": doc.cursor,
        "next_step_id": doc.next_id,
        "next_due": build_next_due_json(w, hull, orders::next_due(w, doc, &ports)),
        "departs_utc": orders::departs_at(w, hull),
        "forecasts_from_utc": forecasts.from_utc,
        "can_pause": blocked.is_none(),
        "pause_blocked_text": blocked,
        "can_resume": resume_blocked.is_none(),
        "resume_blocked_text": resume_blocked,
        "max_step_count": orders::MAX_ORDERS,
        "total_step_count": doc.orders.len(),
        "unfinished_step_count": doc.orders.iter().filter(|s| order_is_unfinished(s.state)).count(),
        "hold": hold_json,
        "inflight": inflight_json,
        "steps": steps,
        "recent_log": recent_log,
    }))
}

/// The hulls the reader sails, the active one first, then the one their commands go to, then their
/// own (chartered, assigned or titled to them), then those they hold title to for an organization.
/// Each group goes by number.
fn hulls_of(w: &World, sails: &Sails, active: Option<ObjId>) -> Vec<ObjId> {
    let owner = PrincipalId::Object(sails.actor);
    let commanded = sails.helm.map(|helm| helm.hull);
    let first: Vec<ObjId> = active
        .into_iter()
        .chain(commanded.filter(|hull| Some(*hull) != active))
        .collect();
    let mut others = sails.trade.clone();
    others.retain(|hull| !first.contains(hull));
    others.sort_by_cached_key(|hull| {
        let own = titled_to(w, *hull, &owner) || sails.standing(*hull).standing_word != "title";
        !own
    });
    first.into_iter().chain(others).collect()
}

/// The hulls the reader may see, in the order of [`hulls_of`]: the one asked for alone when they
/// named one.
pub(super) fn hulls_in_view<'w>(
    w: &'w World,
    sails: &Sails,
    active: Option<ObjId>,
    requested: Option<ObjId>,
) -> Vec<(ObjId, HullView<'w>)> {
    let mut hulls: Vec<ObjId> = match requested {
        Some(hull) => vec![hull],
        None => hulls_of(w, sails, active),
    };
    hulls.retain(|hull| sails.may_see(w, *hull));
    hulls
        .into_iter()
        .filter_map(|hull| Some((hull, hull_view(w, hull)?)))
        .collect()
}

/// What is owed for `hull`'s berths at every port, or null when the debts are not the reader's.
/// `+debts/pay` takes one debt at a time, so each has a row.
fn build_berth_arrears_json(w: &World, actor: ObjId, hull: ObjId) -> Option<Value> {
    let debtor = berth_debtor_for(w, actor, hull)?;
    let by_port = berth_debts(w, &debtor, hull);
    let sum = |minor: i64, fields: &str| {
        json!({
            format!("{fields}_minor"): minor,
            format!("{fields}_text"): money(w, Amount::from_minor(minor)),
        })
    };
    let total = by_port
        .values()
        .flatten()
        .fold(0_i64, |sum, debt| sum.saturating_add(debt.amount.minor()));
    // `+debts/pay` finds the reader's own debts alone, and these are all of one debtor.
    let me = PrincipalId::Object(actor);
    let is_own = debtor == me;
    let rows: Vec<Value> = by_port
        .iter()
        .flat_map(|(port, debts)| debts.iter().map(move |debt| (port, debts, debt)))
        .map(|(port, debts, debt)| {
            let own: &[_] = if is_own { debts } else { &[] };
            let blocked = payable(w, &me, own, debt.id.0).err();
            let row = json!({
                "debt_id": debt.id.0,
                "can_pay": blocked.is_none(),
                "pay_blocked_text": blocked,
            });
            let entry = CanonicalId::new(port.as_str()).ok();
            let row = merged(row, sum(debt.amount.minor(), "amount"));
            merged(row, port_of_entry(w, entry.as_ref()))
        })
        .collect();
    Some(merged(sum(total, "total"), json!({ "debts": rows })))
}

/// Whether `+ship` does each of its acts with `hull` for the reader now, and the line that refuses
/// when it does not (B-505). `refused` is [`command_refusal`]'s.
fn build_commands_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    sails: &Sails,
    hull: ObjId,
    refused: Option<String>,
) -> Value {
    let actor = sails.actor;
    let posture_blocked = refused.clone().or_else(|| {
        let refusal = posture_open(w, actor, hull).err()?;
        Some(refusal.to_string())
    });
    let undock_blocked = refused.or_else(|| {
        let book = || ctx.map_or(Err(String::new()), passenger_store::list);
        let refusal = voyage::clearance_open(w, actor, hull, book).err()?;
        Some(refusal.line)
    });
    let board_blocked = board_refusal(w, sails, hull);
    let leave_blocked = leave_refusal(w, actor, hull);
    json!({
        "can_undock": undock_blocked.is_none(),
        "undock_blocked_text": undock_blocked,
        "can_board": board_blocked.is_none(),
        "board_blocked_text": board_blocked,
        "can_leave": leave_blocked.is_none(),
        "leave_blocked_text": leave_blocked,
        "may_set_posture": posture_blocked.is_none(),
        "set_posture_blocked_text": posture_blocked,
        "may_trade_hold": sails.trade.contains(&hull),
    })
}

/// What each `+coop/refit` would do with the ship that the reader commands. It costs nothing and is
/// done at once, so there is no price or time to tell.
fn build_refit_json(ctx: &HookReadContext<'_>, sails: &Sails) -> Value {
    refit_refusals(ctx, sails.actor, sails.helm)
        .into_iter()
        .map(|(to, blocked)| {
            json!({
                "to": to,
                "can_refit": blocked.is_none(),
                "refit_blocked_text": blocked,
            })
        })
        .collect()
}

/// The mind sealed aboard `hull` as `+ship/mind` reads it, and whether that command seals or unseals one
/// now. It reads the ship that the reader commands and no other, so `refused`, which is
/// [`command_refusal`]'s, leaves nothing to tell.
fn build_mind_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    hull: ObjId,
    refused: Option<String>,
) -> Value {
    let told = |mind: Value, seal_blocked: Option<String>, unseal_blocked: Option<String>| {
        json!({
            "mind": mind,
            "can_seal": seal_blocked.is_none(),
            "seal_blocked_text": seal_blocked,
            "can_unseal": unseal_blocked.is_none(),
            "unseal_blocked_text": unseal_blocked,
        })
    };
    if refused.is_some() {
        return told(Value::Null, refused.clone(), refused);
    }
    let read = ctx.and_then(|ctx| Some((ctx, record_at(ctx, hull).ok()?)));
    let Some((ctx, record)) = read else {
        let line = Some(ship_mind::MIND_UNWIRED.to_owned());
        return told(json!({ "record_unreadable": true }), line.clone(), line);
    };
    let record = record.as_ref();
    let (state, name, license) = match ship_mind::mind_state(w, hull, record) {
        MindState::None => ("none", None, None),
        MindState::Refused => ("refused", None, None),
        MindState::Admitting { licence } => ("admitting", None, Some(licence)),
        MindState::Aboard { licence, seal } => ("aboard", Some(seal.mind), Some(licence)),
        MindState::Unfit { seal } => ("unfit", Some(seal.mind), None),
        MindState::Closing => ("closing", None, None),
    };
    let mind = json!({
        "record_unreadable": false,
        "state": state,
        "name": name,
        "license_id": license,
        "holds_hull": ship_mind::holds(ctx, hull),
    });
    told(
        mind,
        ship_mind::seal_refusal(w, actor, hull, record),
        ship_mind::unseal_refusal(w, actor, hull, record),
    )
}

/// The dry run of the reader's plan for `view`'s ship. It tells the prices on the board where she
/// lies, so it is for whoever may amend her plan: they are aboard, or in that port (Q-53-10). One who
/// asks too often is told when to ask again.
fn forecasts_of(
    ctx: Option<&HookReadContext<'_>>,
    store: &TacsimStore,
    actor: ObjId,
    view: &HullView<'_>,
) -> Forecasts {
    let (Some(ctx), OrdersState::Present(plan)) =
        (ctx, store.orders_state(view.hull()).read_by(actor))
    else {
        return Forecasts::default();
    };
    let w = ctx.world();
    let mut from_utc = None;
    let by_step = executor::forecasts(ctx, view, plan, || {
        admit_forecast(w, actor)
            .map_err(|from| from_utc = from)
            .is_ok()
    });
    Forecasts { by_step, from_utc }
}

fn build_hull_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    sails: &Sails,
    active: Option<ObjId>,
    (hull, view): (ObjId, HullView<'_>),
    include_completed_orders: bool,
) -> Value {
    let actor = sails.actor;
    let berth = berth_of(w, hull);
    let docked_port = match berth {
        Berth::Docked { map, .. } => Some(&map.entry),
        Berth::UnderWay | Berth::Elsewhere => None,
    };
    let refused = command_refusal(w, sails, hull);
    let order_blocked = refused.clone().or_else(|| {
        let refusal = orders::filing_open(w, actor, hull).err()?;
        Some(refusal.to_string())
    });
    let forecasts = if order_blocked.is_none() {
        forecasts_of(ctx, store, actor, &view)
    } else {
        Forecasts::default()
    };
    let plan = build_orders_plan_json(
        w,
        store,
        actor,
        hull,
        include_completed_orders,
        order_blocked.as_deref(),
        forecasts,
    );
    let is_commanded = sails.helm.is_some_and(|helm| helm.hull == hull);
    let row = json!({
        "hull_id": hull.to_string(),
        "hull_name": name_of(w, hull),
        "mark": view.row.mark,
        "unit": view.unit.to_string(),
        "class": view.class_word(),
        "standing": sails.standing(hull).standing_word,
        "is_active": active == Some(hull),
        "is_commanded": is_commanded,
        // The campaign's own rule for whose ship she is to commit (doc 53 unit CL.58).
        "is_captain": helm_holder(w, hull) == Some(actor),
        "berth_state": berth_state(w, hull, &berth),
        "aboard": voyage::aboard(w, hull, actor),
        "berth_arrears": build_berth_arrears_json(w, actor, hull),
        "status_line": ship_line(w, &view),
        "structure_damage": damage_line(w, hull),
        // `+ship/posture` tells it of no other ship than the one it sets.
        "posture": is_commanded.then(|| crate::posture::record::of(w, hull).as_str()),
        // `+coop/refit` works on no other ship either.
        "refit": ctx.filter(|_| is_commanded).map(|ctx| build_refit_json(ctx, sails)),
        "voyage": build_voyage_json(w, store, actor, hull),
        "orders_plan": plan,
        "can_order": order_blocked.is_none(),
        "order_blocked_text": order_blocked,
    });
    let row = merged(row, build_mind_json(ctx, w, actor, hull, refused.clone()));
    let row = merged(row, build_commands_json(ctx, w, sails, hull, refused));
    merged(row, port_of_entry(w, docked_port))
}

/// The `hulls` section: the ships of [`hulls_in_view`].
pub(super) fn build_hulls_section(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    sails: &Sails,
    active: Option<ObjId>,
    requested: Option<ObjId>,
    include_completed_orders: bool,
) -> Value {
    let seen = hulls_in_view(w, sails, active, requested);
    let list = capped(seen, MAX_FLEET_HULLS, |hull| {
        build_hull_json(ctx, w, store, sails, active, hull, include_completed_orders)
    });
    // Whoever would have a yard-built ship in their list is told when her register row does not
    // read.
    let unreadable = owned::dark_hulls_of(w, sails.actor)
        .into_iter()
        .any(|hull| requested.is_none_or(|asked| asked == hull));
    marked(list, unreadable)
}

#[cfg(test)]
pub(super) mod tests {
    use super::*;
    use mush_core::ObjKind;
    use smol_str::SmolStr;

    use crate::field::crew::{self, CrewLocation};
    use crate::port::orders::{HoldNote, LogLine, OnShort, Orders};
    use crate::port_feed_wire::enabled_store;
    use crate::port_feed_wire::test_rig::{
        self, name_faults, port_map_at_ceres, rows, stage_lane, wired_world, with_ctx, yard_ship,
    };
    use crate::port_fleet_feed::crew_status::tests::crew_record;
    use crate::port_fleet_feed::tests::{TestResult, enabled_world, said};
    use crate::port_fleet_feed::{NO_SUCH_HULL, PORT_FLEET_FEED};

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
                arrive: None,
                fuel_t: None,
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
                arrive: None,
                fuel_t: None,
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

        let plan = |finished| {
            build_orders_plan_json(w, store, alice, hull, finished, None, Forecasts::default())
        };
        let active_only = plan(false).ok_or("missing active orders plan")?;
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

        let with_done = plan(true).ok_or("missing full orders plan")?;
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
        let listed = hulls_of(tw.world(), &Sails::of(tw.world(), staff), None);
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
        let sails = Sails::of(tw.world(), staff);
        let listed = hulls_of(tw.world(), &sails, Some(aboard));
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

    /// Put `debtor` in arrears for `hull`'s berth at `port`, as the port's tick does.
    pub(crate) fn owe_berth(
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
    pub(crate) fn seat_aboard(
        tw: &mut mush_testkit::TestWorld,
        hull: ObjId,
        who: ObjId,
    ) -> TestResult {
        let w = tw.world_mut();
        let cabin = w.create(ObjKind::Room, "Cabin", ObjId(1), None)?;
        let dock = w.create(ObjKind::Room, "Dock", ObjId(1), None)?;
        test_rig::lay_room(w, hull, "cabin", cabin)?;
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
            // `+ship/mind` reads the ship that they command and no other.
            for row in rows(&frame["hulls"])? {
                check_eq!(row["is_commanded"], json!(row["mind"].is_object()));
            }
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

    /// **B-555**: somebody's yard-built craft are looked up by who holds the title. That gives every
    /// one that a walk of the whole register would: their own, those that an office or a grant lets
    /// them act for, and to staff every organization's.
    #[test]
    fn the_craft_of_a_pilot_are_those_a_walk_of_the_register_finds() -> TestResult {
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
        let who = ["Pilot", "Officer", "Clerk", "Rival"].map(|name| tw.spawn_player(name));
        let [pilot, officer, clerk, rival] = who;
        for (who, capability) in [
            (pilot, "unit.deploy"),
            (officer, "economy.account.post"),
            (clerk, "relay.speak"),
        ] {
            let _ = tw.run(staff, &format!("@org/grant {who}={} {capability}", house.0));
        }
        let own = PrincipalId::Object;
        yard_ship(&mut tw, 1, "Grey Tern", own(rival))?;
        yard_ship(&mut tw, 2, "Dray 1", PrincipalId::Organization(house))?;
        yard_ship(&mut tw, 3, "Salt Moth", own(pilot))?;
        yard_ship(&mut tw, 4, "Dray 2", PrincipalId::Organization(house))?;
        test_rig::yard_rig(&mut tw, 5, "Escort", own(pilot))?;
        for (who, many) in [(pilot, 3), (officer, 2), (clerk, 0), (rival, 1), (staff, 2)] {
            let w = tw.world();
            let walked: Vec<ObjId> = owned::ships(w)
                .into_iter()
                .filter(|hull| owned::may_take_out(w, *hull, who))
                .collect();
            check_eq!((who, walked.len()), (who, many));
            check_eq!((who, owned::helm_hulls(w, who)), (who, walked));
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
        // Two stays at Ceres are two debts, since each is paid by itself.
        owe_berth(&mut tw, &own, "ceres_port", hull, 1_500)?;
        owe_berth(&mut tw, &own, "stickney_port", hull, 500)?;
        owe_berth(&mut tw, &own, "ceres_port", hull, 300)?;
        owe_berth(&mut tw, &own, "ceres_port", other, 70_000)?;
        owe_berth(&mut tw, &org, "ceres_port", houses, 2_500)?;
        // Each debt is told to those who read it, and to nobody else who may see the ship.
        let told = [alice, mate, officer, pilot]
            .map(|who| mush_core::panel_changes::revision(tw.world(), who, "port.fleet/hulls"));
        check_eq!(told, [4, 0, 1, 0]);

        let owed = |tw: &mut mush_testkit::TestWorld, who, hull: ObjId| -> Result<Value, String> {
            let ask = json!({ "hull_id": hull.to_string() });
            let frame = test_rig::pull(tw, who, PORT_FLEET_FEED, ask).ok_or("answers")?;
            let list = rows(&frame["hulls"])?;
            Ok(list.first().ok_or("her row")?["berth_arrears"].clone())
        };
        let sent = owed(&mut tw, alice, hull)?;
        check_eq!(sent["total_minor"], json!(2_300));
        let debts = sent["debts"].as_array().ok_or("the debts")?;
        let by_port: Vec<Value> = debts
            .iter()
            .map(|row| json!([row["port"], row["venue"], row["amount_minor"]]))
            .collect();
        check_eq!(
            by_port,
            [
                json!(["ceres_port", "ceres", 1_500]),
                json!(["ceres_port", "ceres", 300]),
                json!(["stickney_port", "stickney", 500])
            ]
        );
        check_eq!(name_faults(&sent), Vec::<String>::new());
        // The same debts as the command lists, and each is refused as the command refuses it: her
        // purse is empty, and an organization's debt is not its officer's to pay so.
        let listed = said(&mut tw, alice, "+debts");
        let theirs = owed(&mut tw, officer, houses)?;
        check_eq!(theirs["total_minor"], json!(2_500));
        let theirs = theirs["debts"].as_array().ok_or("the debts")?;
        for (who, debts) in [(alice, debts), (officer, theirs)] {
            for row in debts {
                let id = row["debt_id"].as_u64().ok_or("a debt")?;
                let text = row["amount_text"].as_str().ok_or("a text")?;
                let line = format!("#{id}  {text} to ");
                check_eq!((who, listed.contains(&line)), (who, who == alice));
                check_eq!(row["can_pay"], json!(false));
                let why = row["pay_blocked_text"].as_str().ok_or("a reason")?;
                let answer = said(&mut tw, who, &format!("+debts/pay {id}"));
                check!(answer.contains(why), "{answer}, not {why}");
            }
        }
        for (who, hull) in [(mate, hull), (staff, hull), (pilot, houses)] {
            check_eq!((who, owed(&mut tw, who, hull)?), (who, Value::Null));
        }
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
        check_eq!(buy["good_label"], json!("metal concentrate"));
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
                via: Some(CanonicalId::new("kirkwood_depot")?),
                arrive: None,
                fuel_t: None,
            },
        );
        check_eq!(depart["via"], json!("kirkwood_depot"));
        check_eq!(depart["via_label"], json!("Kirkwood Depot"));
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
            arrive: None,
            fuel_t: None,
        };
        let daily = build_step_what_json(w, &daily);
        check_eq!(daily["daily_utc_text"], json!("19:30"));
        check_eq!(daily["daily_utc_secs"], json!(70_200));
        for step in [buy, depart, wait, daily] {
            check_eq!(name_faults(&step), Vec::<String>::new());
        }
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
}
