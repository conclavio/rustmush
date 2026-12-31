//! **How far a step that counts something is** (the `progress` of a checkpoint in `tacsim.quests`): what
//! counts now, by the functions that decide the step, what is on its way, and what to do next. All of it
//! is the player's own.
use mush_core::World;
use mush_market::PaidKind;
use serde::Serialize;
use std::collections::BTreeSet;

use super::QuestReads;
use super::evidence::{self, ObjectiveProof, SurveyEvidenceBook, TradeReceipt};
use super::model::{Checkpoint, Objective, QuestRecord};
use super::works;
use crate::port::works::{Phase, WorksContract, bound_order, shortfall};

/// What a trade or an order at a works waits for.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Serialize)]
#[serde(rename_all = "snake_case")]
pub(super) enum Stage {
    /// The numbers are of the purchase.
    Buy,
    /// The numbers are of the sale.
    Sell,
    /// Runs are still to be ordered.
    Order,
    /// An order waits for its materials.
    Supply,
    /// The works has all it needs, or a move of goods settles.
    Working,
    /// An order lies ready.
    Collect,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, Serialize)]
pub(super) struct Progress {
    /// What counts now, at most `need`.
    pub have: u64,
    pub need: u64,
    /// What is on its way, at most what is missing.
    pub pending: u64,
    pub stage: Option<Stage>,
}

impl Progress {
    fn new(have: u64, need: u64, pending: u64, stage: Option<Stage>) -> Self {
        let have = have.min(need);
        Self {
            have,
            need,
            pending: pending.min(need - have),
            stage: stage.filter(|_| have < need),
        }
    }

    /// The progress of `checkpoint` of `row`, `None` for a step that counts nothing. `recorded` is
    /// whether a check has it; `book` and `aboard` are the player's own.
    pub(super) fn of(
        ctx: &impl QuestReads,
        row: &QuestRecord,
        checkpoint: &Checkpoint,
        recorded: bool,
        book: Option<&SurveyEvidenceBook>,
        aboard: &[ObjectiveProof],
    ) -> Option<Self> {
        let w = ctx.world();
        let need = match &checkpoint.objective {
            Objective::MarketPurchase { quantity, .. }
            | Objective::MarketSale { quantity, .. }
            | Objective::Trade { quantity, .. }
            | Objective::SurfaceMine { quantity, .. } => *quantity,
            Objective::WorksOrder { runs, .. } => *runs,
            _ => return None,
        };
        if recorded {
            return Some(Self::new(need, need, 0, None));
        }
        Some(match &checkpoint.objective {
            Objective::MarketPurchase {
                market, commodity, ..
            } => {
                let bought = sum(&evidence::market_lots(w, row, checkpoint));
                let have = bought.max(evidence::units_aboard(aboard, market, commodity));
                let agreed = agreed(w, row, PaidKind::Draw, market, commodity);
                Self::new(have, need, units(&agreed), None)
            }
            Objective::MarketSale {
                market, commodity, ..
            } => {
                let sold = sum(&evidence::market_lots(w, row, checkpoint));
                let agreed = agreed(w, row, PaidKind::Deliver, market, commodity);
                Self::new(sold, need, units(&agreed), None)
            }
            Objective::Trade {
                origin,
                destination,
                commodity,
                ..
            } => {
                let mut buying = agreed(w, row, PaidKind::Draw, origin, commodity);
                buying.retain(|lot| !evidence::is_ashore(w, lot.0));
                trade(
                    &evidence::trade_lots(w, row, checkpoint),
                    &buying,
                    &agreed(w, row, PaidKind::Deliver, destination, commodity),
                    destination,
                    need,
                )
            }
            Objective::SurfaceMine { commodity, .. } => {
                let mined = evidence::mined_since(w, row, commodity, book);
                Self::new(mined.map_or(0, |receipt| receipt.quantity), need, 0, None)
            }
            _ => orders(ctx, row, checkpoint, need),
        })
    }
}

fn sum(lots: &[TradeReceipt]) -> u64 {
    lots.iter()
        .map(|lot| lot.quantity)
        .fold(0, u64::saturating_add)
}

/// A deal in force that is not settled: the hold that takes or gives the goods, and how many.
type Agreed = (u64, u64);

fn units(lots: &[Agreed]) -> u64 {
    lots.iter().map(|lot| lot.1).fold(0, u64::saturating_add)
}

fn agreed(
    w: &World,
    row: &QuestRecord,
    kind: PaidKind,
    market: &str,
    commodity: &str,
) -> Vec<Agreed> {
    evidence::agreed_lots(w, row.actor, kind)
        .filter(|(quote, lot)| {
            quote.market.as_str() == market
                && lot.commodity.0.as_str() == commodity
                && lot.accepted_at >= row.accepted.at_utc
        })
        .map(|(quote, lot)| {
            let hold = if kind == PaidKind::Draw {
                lot.destination
            } else {
                lot.source
            };
            (hold.0.0.0, quote.quantity)
        })
        .collect()
}

/// A trade is of one hold, so the numbers are those of the hold that is furthest.
fn trade(
    lots: &[TradeReceipt],
    buying: &[Agreed],
    selling: &[Agreed],
    destination: &str,
    need: u64,
) -> Progress {
    let holds: BTreeSet<u64> = lots
        .iter()
        .map(|lot| lot.hold)
        .chain(buying.iter().map(|lot| lot.0))
        .collect();
    let of_hold = |hold: u64| {
        let theirs = |purchase: bool| -> Vec<TradeReceipt> {
            let lots = lots.iter().filter(|lot| lot.hold == hold);
            lots.filter(|lot| lot.purchase == purchase)
                .cloned()
                .collect()
        };
        let agreed = |deals: &[Agreed]| {
            let deals = deals.iter().filter(|lot| lot.0 == hold);
            deals.map(|lot| lot.1).fold(0, u64::saturating_add)
        };
        let haul = evidence::haul(&theirs(true), &theirs(false), destination, need);
        let bought = haul.delivered.saturating_add(haul.aboard);
        if bought >= need {
            let selling = agreed(selling).min(haul.aboard);
            Progress::new(haul.delivered, need, selling, Some(Stage::Sell))
        } else {
            Progress::new(bought, need, agreed(buying), Some(Stage::Buy))
        }
    };
    holds
        .into_iter()
        .map(of_hold)
        .max_by_key(|p| (p.stage != Some(Stage::Buy), p.have, p.pending))
        .unwrap_or_else(|| Progress::new(0, need, 0, Some(Stage::Buy)))
}

fn orders(ctx: &impl QuestReads, row: &QuestRecord, step: &Checkpoint, need: u64) -> Progress {
    let Objective::WorksOrder { market, recipe, .. } = &step.objective else {
        return Progress::new(0, need, 0, None);
    };
    let w = ctx.world();
    let have = works::runs(&works::collected(w, row, market, recipe));
    let mut pending = 0u64;
    let mut stages = BTreeSet::new();
    for order in works::booked(w, row, market, recipe) {
        // An order that does not read is still an order, with nothing that the player can do about it.
        match stage_of(ctx, order) {
            Ok(None) => continue,
            Ok(Some(stage)) => {
                stages.insert(stage as u8);
            }
            Err(()) => {}
        }
        pending = pending.saturating_add(order.quantity.into());
    }
    let has = |stage: Stage| stages.contains(&(stage as u8));
    // What the player can do comes first, and what is nearest to its end first of that.
    let stage = if has(Stage::Collect) {
        Some(Stage::Collect)
    } else if has(Stage::Supply) {
        Some(Stage::Supply)
    } else if have.saturating_add(pending) < need {
        Some(Stage::Order)
    } else if has(Stage::Working) {
        Some(Stage::Working)
    } else {
        None
    };
    Progress::new(have, need, pending, stage)
}

/// What an order waits for, `None` when nothing more comes of it.
///
/// # Errors
///
/// Its records do not read.
fn stage_of(ctx: &impl QuestReads, order: &WorksContract) -> Result<Option<Stage>, ()> {
    let bound = bound_order(ctx, order);
    let bound = bound.as_ref().map(Option::as_ref).map_err(drop);
    let short = || shortfall(ctx, order).map_err(drop);
    Ok(match Phase::of(order, bound, short)? {
        Phase::Canceled | Phase::Failed | Phase::Collected | Phase::Seized => None,
        // A move of its goods settles.
        _ if order.owed.is_some() => Some(Stage::Working),
        // Its draft may not have landed, and then it takes goods all the same.
        Phase::Booked(_) if !short()?.is_empty() => Some(Stage::Supply),
        Phase::Delivered => Some(Stage::Collect),
        _ => Some(Stage::Working),
    })
}
