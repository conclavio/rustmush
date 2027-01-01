//! The `facilities` section of `port.industry`: the works and the yard at the port.

use mush_core::{CanonicalId, HookReadContext, ObjId, World};
use mush_org::{Organization, PrincipalId};
use serde_json::{Value, json};

use super::money_opt;
use crate::port::coop::name_of;
use crate::port::works::{
    self, DAY_SECS, Desk, Front, ORDER_DARK, STORAGE_GRACE_SECS, YARD_HEAVY_CAPABILITY,
};
use crate::port_feed_wire::{NO_CAP, capped};

pub(super) fn build_facility_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
    houses: &[&Organization],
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
    let gate = |beneficiary: &PrincipalId| {
        let hook = ctx.ok_or_else(|| ORDER_DARK.to_owned())?;
        works::order_gate(hook, actor, front, facility, beneficiary, account)
    };
    let refused = |beneficiary: &PrincipalId| gate(beneficiary).err();
    let order_blocked = refused(&PrincipalId::Object(actor));
    // And for the operator, whose own order has a rule of its own, to those who act for it.
    let operator = facility.owner();
    let for_operator = (matches!(operator, PrincipalId::Organization(_))
        && mush_economy::acts_for(w, actor, operator))
    .then(|| refused(operator));
    // `+works/order <recipe>=org:<id>`, for each of them. The fee is what the booking would hold: a
    // house that orders at its own facility pays none.
    let organizations = capped(houses.to_vec(), NO_CAP, |org| {
        let terms = gate(&PrincipalId::Organization(org.id));
        let held = terms.as_ref().ok().map(|terms| terms.booking);
        let (booking_fee_minor, booking_fee_text) = money_opt(w, held);
        json!({
            "organization_id": org.id.0,
            "organization_name": org.name.as_str(),
            "may_order": terms.is_ok(),
            "order_blocked_text": terms.err(),
            "booking_fee_minor": booking_fee_minor,
            "booking_fee_text": booking_fee_text,
        })
    });
    let (booking_fee_minor, booking_fee_text) = money_opt(w, facility.booking_fee_minor());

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
        "organizations": organizations,
        "booking_fee_minor": booking_fee_minor,
        "booking_fee_text": booking_fee_text,
        "storage_grace_ic_days": STORAGE_GRACE_SECS / DAY_SECS,
    })
}
