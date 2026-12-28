//! **What a player had made at a port's works for a quest** (the objective `works_order`): their own
//! orders of one recipe there, booked since they accepted the quest. The orders are the evidence: a
//! closed one is kept for good.
use mush_core::World;
use serde::{Deserialize, Serialize};

use super::evidence::{MAX_CUMULATIVE_RECEIPTS, ObjectiveProof};
use super::model::{Objective, QuestRecord, Stamp};
use crate::port::works::{Close, WorksContract, own_orders};

/// One order that was made and collected.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct WorksReceipt {
    pub order: u64,
    pub runs: u64,
    pub booked_ic: i64,
}

/// The orders of `recipe` at the works of `market` that `row`'s player booked for themselves since they
/// accepted it, by number.
pub(super) fn booked<'w>(
    w: &'w World,
    row: &QuestRecord,
    market: &str,
    recipe: &str,
) -> Vec<&'w WorksContract> {
    own_orders(w, row.actor, market, recipe, row.accepted.at_ic)
}

/// Those of [`booked`] that were collected: they count, each once. Of more than a record holds, the
/// largest.
pub(super) fn collected(
    w: &World,
    row: &QuestRecord,
    market: &str,
    recipe: &str,
) -> Vec<WorksReceipt> {
    let mut orders: Vec<WorksReceipt> = booked(w, row, market, recipe)
        .into_iter()
        .filter(|order| order.closed == Some(Close::Collected))
        .map(|order| WorksReceipt {
            order: order.id,
            runs: order.quantity.into(),
            booked_ic: order.booked_ic,
        })
        .collect();
    orders.sort_by_key(|order| (std::cmp::Reverse(order.runs), order.order));
    orders.truncate(MAX_CUMULATIVE_RECEIPTS);
    orders
}

/// The runs that `orders` add up to.
pub(super) fn runs(orders: &[WorksReceipt]) -> u64 {
    orders
        .iter()
        .map(|order| order.runs)
        .fold(0, u64::saturating_add)
}

/// The proof for `objective`, once enough was collected.
pub(super) fn proof(w: &World, row: &QuestRecord, objective: &Objective) -> Option<ObjectiveProof> {
    let Objective::WorksOrder {
        market,
        recipe,
        runs: least,
    } = objective
    else {
        return None;
    };
    let orders = collected(w, row, market, recipe);
    (runs(&orders) >= *least).then(|| ObjectiveProof::WorksOrder {
        actor: row.actor,
        market: market.clone(),
        recipe: recipe.clone(),
        orders,
    })
}

/// Whether `orders` reach `least` runs, and none is there twice.
pub(super) fn reach(orders: &[WorksReceipt], least: u64) -> bool {
    let numbers: std::collections::BTreeSet<u64> = orders.iter().map(|o| o.order).collect();
    numbers.len() == orders.len()
        && orders.len() <= MAX_CUMULATIVE_RECEIPTS
        && orders.iter().all(|order| order.runs > 0)
        && runs(orders) >= least
}

/// Whether every one of `orders` was booked between `accepted` and `checked`.
pub(super) fn between(orders: &[WorksReceipt], accepted: &Stamp, checked: &Stamp) -> bool {
    orders
        .iter()
        .all(|order| (accepted.at_ic..=checked.at_ic).contains(&order.booked_ic))
}
