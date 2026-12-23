//! The `facilities` section of `port.industry`: the works and the yard at the port.

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::money_opt;
use crate::port::coop::name_of;
use crate::port::works::{
    self, DAY_SECS, Desk, Front, ORDER_DARK, STORAGE_GRACE_SECS, YARD_HEAVY_CAPABILITY,
};

pub(super) fn build_facility_json(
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
