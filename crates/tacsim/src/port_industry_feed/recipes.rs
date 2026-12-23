//! The `recipes` section of `port.industry`: what each facility makes.

use mush_core::World;
use serde_json::{Value, json};

use super::{good_label, money_opt};
use crate::port::works::{self, Desk, Front, YARD_HEAVY_CAPABILITY};
use crate::port_feed_wire::{NO_CAP, capped};
use crate::store::TacsimStore;

/// What the facility makes, and for how much. Apart from the facility itself, because it is long and
/// almost never changes.
pub(super) fn build_recipes_json(
    w: &World,
    store: &TacsimStore,
    front: Front,
    (_, facility): &Desk,
) -> Value {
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
