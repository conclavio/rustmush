//! The `isidis_operation` section of `port.network`: the operation for the Isidis Concession, as `+operation` tells it
//! to everybody. `can_take` and `can_sell` are the reader's own.
//!
//! Why the last declaration was refused is for staff, and is not here.

use mush_core::{HookReadContext, ObjId, World};
use mush_market::Presence;
use serde_json::{Value, json};

use crate::isidis_op::{self, IsidisOp, PastOp};
use crate::op_page::{
    self, MAX_PAST, capitalized, holder, live, open_work, outcome_word, republic_bid, stake,
    terms_words,
};
use crate::operations::{OperationPhase, OperationStatus};
use crate::polity::polity_name;
use crate::port::board::money;
use crate::port_feed_wire::{capped, marked, merged, port_of_venue_word, principal_json};
use crate::port_jobs_feed::open_jobs_json;
use crate::services::{escort, haul};
use crate::{concession, stockpile};

const fn phase_word(phase: OperationPhase) -> &'static str {
    match phase {
        // One that is declared is activated in the same step, but for a verb of staff.
        OperationPhase::Declared | OperationPhase::Notice => "notice",
        OperationPhase::Running => "open",
        OperationPhase::Settling => "settling",
        OperationPhase::Settled => "decided",
    }
}

fn operation_json(w: &World, record: &IsidisOp, status: &OperationStatus) -> Value {
    let defenders = status.defenders.iter().map(|who| principal_json(w, who));
    let (opens, closes) = status.window;
    // While it settles it can still be aborted, so nobody is told an outcome that may not stand.
    let outcome = status.outcome.map(outcome_word);
    let outcome = outcome.filter(|_| status.phase == OperationPhase::Settled);
    json!({
        "id": record.operation,
        "phase": phase_word(status.phase),
        "declarer": principal_json(w, &status.declarer),
        "defenders": defenders.collect::<Vec<_>>(),
        "declared_ic": record.declared_ic,
        "opens_ic": opens,
        "closes_ic": closes,
        "outcome": outcome,
    })
}

fn clock_json(clock: &mush_faction::Clock, title: &str, side: &str) -> Value {
    json!({
        "title": title,
        "side": side,
        "filled": clock.filled,
        "segments": clock.segments,
    })
}

/// The Republic's bid at Stickney. Its gate is that of a sale of all that it takes.
fn bid_json(hook: &HookReadContext<'_>, actor: ObjId) -> Option<Value> {
    let w = hook.world();
    let bid = republic_bid(w)?;
    let blocked = mush_market::may_sell_all(hook, actor, bid.id, Presence::Here).err();
    let row = json!({
        "listing_id": bid.id.0,
        "buyer": principal_json(w, &bid.seller),
        "good": op_page::BID_GOOD,
        "good_label": good_label(w, op_page::BID_GOOD),
        "remaining": bid.quantity,
        "unit_price_minor": bid.price.minor(),
        "unit_price_text": money(w, bid.price),
        "can_sell": blocked.is_none(),
        "sell_blocked_text": blocked.map(|refusal| refusal.to_string()),
    });
    Some(merged(
        row,
        port_of_venue_word(w, Some(bid.market.as_str())),
    ))
}

fn good_label(w: &World, good: &str) -> Option<String> {
    let good = mush_core::CanonicalId::new(good).ok()?;
    Some(haul::label(w, &good))
}

pub(super) fn build_isidis_operation_json(hook: &HookReadContext<'_>, actor: ObjId) -> Value {
    let w = hook.world();
    let record = isidis_op::record(w);
    let operation = record.zip(isidis_op::status(w));
    let farm = stockpile::arm(w);
    let clocks = [
        (
            concession::review_clock(w),
            concession::CONCESSION_REVIEW_TITLE,
            "republic",
        ),
        (
            concession::hold_clock(w),
            concession::HOLD_THE_CONCESSION_TITLE,
            "freeport",
        ),
    ];
    let clocks = clocks.iter().filter_map(|(clock, title, side)| {
        let clock = clock.as_ref()?;
        Some(clock_json(clock, title, side))
    });
    // The page lists work and the bid until the window closes.
    let is_live = live(w).is_some();
    let work = if is_live { open_work(w) } else { Vec::new() };
    let dark = is_live && (haul::any_unreadable(w) || escort::any_unreadable(w));
    let past: Vec<&PastOp> = record
        .into_iter()
        .flat_map(|r| r.past.iter().rev())
        .collect();
    json!({
        "operation": operation.as_ref().map(|(record, status)| operation_json(w, record, status)),
        "stake_text": operation.is_some().then(|| stake(w)),
        "holder": holder(w).map(|(side, since)| json!({
            "side": side,
            "name": polity_name(side),
            "since_ic": since,
            "terms_text": format!("{}.", capitalized(&terms_words(w, side))),
        })),
        "tank_farm": {
            "good": stockpile::STOCKPILE_GOOD,
            "good_label": good_label(w, stockpile::STOCKPILE_GOOD),
            "level_t": farm.and_then(|farm| farm.level),
            "read_ic_day": farm.and_then(|farm| farm.read_day),
            "target_t": stockpile::STOCKPILE_THRESHOLD_T,
        },
        "clocks": clocks.collect::<Vec<_>>(),
        "work": marked(open_jobs_json(hook, actor, work), dark),
        "bid": if is_live { bid_json(hook, actor) } else { None },
        "past": capped(past, MAX_PAST, |past| json!({
            "id": past.operation,
            "declared_ic": past.declared_ic,
            "outcome": past.outcome,
        })),
    })
}
