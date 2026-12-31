//! **What the quests want of the hold, and which purchases count only aboard the ship.** Unity's twins are
//! `TacSimQuestJournal.Cargo.cs` and `QuestTradeNeed.IsBoughtElsewhere`.

use super::*;

/// Goods that an open quest wants, and where they go.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct CargoWant {
    pub good: String,
    /// The port where they are sold. `None` for goods that the works need.
    pub sold_at: Option<String>,
}

/// A run whose load is still to be bought. The server counts what was bought into the hold of a ship alone.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct OpenRun {
    pub good: String,
    pub quest_title: String,
}

/// Whether this step is a run that still buys.
fn is_buying(step: &QuestCheckpoint) -> bool {
    let is_run = step.objective.as_ref().is_some_and(|it| it.kind == "trade");
    is_run && step.progress.as_ref().is_some_and(|it| it.stage == "buy")
}

/// Whether the goods of this step count only when they are bought into a hold: those of a run, and those of a purchase
/// from which a run of the same quest starts.
pub(super) fn buys_into_hold(quest: &ActiveQuest, step: &QuestCheckpoint) -> bool {
    let left = |step: &QuestCheckpoint| step.progress.as_ref().map_or(0, StepProgress::left);
    let is_open = |run: &&QuestCheckpoint| is_buying(run) && left(run) > 0;
    let Some(objective) = &step.objective else {
        return false;
    };
    match objective.kind.as_str() {
        "trade" => is_open(&step),
        "market_purchase" if step.progress.is_none() || left(step) > 0 => {
            quest.checkpoints.iter().filter(is_open).any(|run| {
                let run = run.objective.as_ref();
                run.is_some_and(|run| {
                    run.origin == objective.market && run.commodity == objective.commodity
                })
            })
        }
        _ => false,
    }
}

/// What this step wants of the goods in the hold.
fn wants_of(step: &QuestCheckpoint) -> Vec<CargoWant> {
    let Some(objective) = &step.objective else {
        return Vec::new();
    };
    let progress = step.progress.as_ref();
    let is_over = progress.is_some_and(|it| it.left() == 0);
    match objective.kind.as_str() {
        kind @ ("trade" | "market_sale") => {
            // Of a run that still buys, the count is that of the purchase. What was aboard before the quest does not
            // count, at whatever port it is sold.
            let is_none_bought = is_buying(step) && progress.is_some_and(|it| it.agreed() == 0);
            if (is_over && !is_buying(step)) || is_none_bought {
                return Vec::new();
            }
            let port = match kind {
                "trade" => &objective.destination,
                _ => &objective.market,
            };
            let want = (!port.is_empty()).then(|| CargoWant {
                good: objective.commodity.clone(),
                sold_at: Some(port.clone()),
            });
            want.into_iter().collect()
        }
        "works_order" => {
            // An order that is booked can still lack goods.
            if is_over && progress.is_some_and(|it| it.stage != "supply") {
                return Vec::new();
            }
            let recipe = &reference()["recipes"][objective.recipe.as_str()];
            let inputs = recipe["inputs"].as_array();
            let inputs = inputs.filter(|_| recipe["shop"] == "works");
            let goods = inputs.into_iter().flatten();
            goods
                .filter_map(|input| input["good"].as_str())
                .map(|good| CargoWant {
                    good: normalize_good_slug(good),
                    sold_at: None,
                })
                .collect()
        }
        _ => Vec::new(),
    }
}

impl QuestTradeNeed {
    /// Whether the server names a purchase that goes into the hold of the ship while she lies at that port.
    pub(crate) fn buys_into_the_ship(&self) -> bool {
        self.wants_buy && (self.into_hold || !self.buy_port.is_empty())
    }

    /// How much of the `held` units in the hold the quest counts. Of a run that still buys, the server says how much:
    /// goods that were bought before the quest, or came aboard out of a locker, are in the hold too.
    pub(crate) fn counted_aboard(&self, held: i64) -> i64 {
        match self.left_to_buy {
            Some(left) if self.into_hold && self.wants_sell => {
                held.min((self.target_quantity - left).max(0))
            }
            _ => held,
        }
    }

    /// How much is still to be bought: as the server counts it, or else what is not aboard.
    pub(crate) fn units_to_buy(&self, held: i64) -> i64 {
        self.left_to_buy
            .unwrap_or(self.target_quantity.max(1) - held)
            .max(0)
    }
}

impl QuestStowageTelemetry {
    /// Why nothing is bought here now for `need`, of which some is still to be bought: it would go to a locker, where a
    /// run does not count it, or the ship is cleared to leave.
    pub(crate) fn why_nothing_is_bought(&self, need: &QuestTradeNeed) -> Option<&'static str> {
        if need.into_hold && self.buys_go_to_locker {
            Some("Buy cargo once your ship is here")
        } else if need.buys_into_the_ship() && self.is_cleared_to_leave {
            Some("No cargo to buy: your ship is cleared to leave")
        } else {
            None
        }
    }
}

impl QuestsSnapshot {
    fn open_steps(&self) -> impl Iterator<Item = (&ActiveQuest, &QuestCheckpoint)> {
        let steps = |quest| {
            let quest: &ActiveQuest = quest;
            quest.checkpoints.iter().map(move |step| (quest, step))
        };
        let all = self.active.iter().flat_map(steps);
        all.filter(|(_, step)| !step.checked && !step.live_ready)
    }

    /// What the open steps of all quests want of the goods in the hold, by the typed fields of each step alone.
    #[must_use]
    pub fn cargo_wants(&self) -> Vec<CargoWant> {
        self.open_steps()
            .flat_map(|(_, step)| wants_of(step))
            .collect()
    }

    /// The runs of all quests whose load is still to be bought.
    #[must_use]
    pub fn open_runs(&self) -> Vec<OpenRun> {
        let runs = self
            .open_steps()
            .filter(|(quest, step)| is_buying(step) && buys_into_hold(quest, step));
        runs.filter_map(|(quest, step)| {
            Some(OpenRun {
                good: step.objective.as_ref()?.commodity.clone(),
                quest_title: quest.title.clone(),
            })
        })
        .collect()
    }
}

#[cfg(test)]
mod tests;
