//! The `relay_fleet` section of `port.network`: how far the program of the relief cruiser is, as `+relayfleet`
//! prints it, and what the reader may do for it.

use mush_core::{ObjId, World};
use mush_economy::{Amount, acts_for};
use mush_industry::WorkOrderId;
use mush_org::PrincipalId;
use mush_propagation::access;
use serde_json::{Value, json};

use super::relay_foundry::own_halves;
use crate::port::board::money;
use crate::port::coop::name_of;
use crate::port_feed_wire::{NO_CAP, capped};
use crate::relay_foundry;
use crate::relay_mobile::{
    PAYMENT_MINOR, PAYMENTS, Programme, STEPS, active, clock_ok, commands_fleet, current,
    may_consent, may_fund, may_refit, may_remove, mounted,
};

/// Whether the cruiser relays now. `+relayfleet` does not print it, so while the pair is aboard it goes to those who
/// act for the Fleet or may know of the link. Everybody else reads null: the other half stands at the Lunar dock for
/// all to see, and whether this one is up is not for them.
fn is_relaying(w: &World, actor: ObjId, p: &Programme, is_fleet: bool) -> Option<bool> {
    let Some((mount, _)) = mounted(w, p.hull) else {
        return Some(false);
    };
    let pair = relay_foundry::pair_id(p.refit?).ok()?;
    (is_fleet || access::discoverable(w, actor, &pair)).then(|| active(w, mount).is_some())
}

/// The whole pairs of the cruiser's commander, each with whether it can be fitted. Nobody else has any to fit.
fn refits_json(w: &World, actor: ObjId, p: &Programme, repair: Option<&String>) -> Value {
    let foundry = relay_foundry::current(w).filter(|_| commands_fleet(w, actor, p).is_ok());
    let pairs = foundry.into_iter().flat_map(|f| &f.machines);
    let own = pairs.filter(|(_, machines)| own_halves(w, actor, machines).len() == 2);
    capped(own.map(|(order, _)| *order).collect(), NO_CAP, |order| {
        let blocked = repair.cloned();
        let blocked = blocked.or_else(|| may_refit(w, actor, p, order).err());
        json!({
            "work_order": WorkOrderId(order).to_string(),
            "can_refit": blocked.is_none(),
            "refit_blocked_text": blocked,
        })
    })
}

/// Null where there is no such program.
pub(super) fn build_relay_fleet_json(w: &World, actor: ObjId) -> Value {
    let Some(p) = current(w) else {
        return Value::Null;
    };
    // Every command of the program asks this first.
    let repair = clock_ok(w, p).err();
    let blocked = |refused: Option<String>| repair.clone().or(refused);
    let fund_blocked = blocked(may_fund(w, actor, p).err());
    let consent_blocked = blocked(may_consent(w, actor, p).err());
    let remove_blocked = blocked(may_remove(w, actor, p).err());
    let is_fleet = acts_for(w, actor, &PrincipalId::Organization(p.fleet));
    json!({
        "hull_id": p.hull.to_string(),
        "hull_name": name_of(w, p.hull),
        "steps_done": p.progress(),
        "step_count": STEPS,
        "payments": {
            "made": p.payments.len(),
            "needed": PAYMENTS,
            "unit_minor": PAYMENT_MINOR,
            "unit_text": money(w, Amount::from_minor(PAYMENT_MINOR)),
            // That it is authorized is what `/fund` tells those who may ask it.
            "next_ic": p.next_payment.filter(|_| is_fleet),
        },
        "consent_given": p.consent.is_some(),
        "is_refitted": p.refit.is_some(),
        "is_mounted": mounted(w, p.hull).is_some(),
        "is_relaying": is_relaying(w, actor, p, is_fleet),
        "repair_text": repair,
        "can_fund": fund_blocked.is_none(),
        "fund_blocked_text": fund_blocked,
        "can_consent": consent_blocked.is_none(),
        "consent_blocked_text": consent_blocked,
        "can_remove": remove_blocked.is_none(),
        "remove_blocked_text": remove_blocked,
        "refits": refits_json(w, actor, p, repair.as_ref()),
    })
}
