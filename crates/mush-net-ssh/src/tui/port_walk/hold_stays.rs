//! **What the sale of the whole hold leaves aboard, and what the player buys without the ship.** Each lot that stays has
//! a row of its own that sells it. Unity's twins are `TacSimHoldStays.cs` and `QuestTradeNeed.IsBoughtElsewhere`.

use super::super::full_hold::amount;
use super::super::lode::is_find;
use super::super::quests::{CargoWant, OpenRun, normalize_good_slug, port_label};
use super::super::trade_desk::StowageItemDetail;
use super::super::voyage_strip::BerthState;
use super::purchase::is_part;
use super::*;

/// Why a lot stays aboard that an open quest wants, and what to say when the best buyer of what it sells is a person.
const FOR_THE_QUEST: &str = "for the quest";
const FOR_THE_QUEST_TO_A_PERSON: &str =
    "for the quest, but the buyer here is a person, and that does not count";

/// What the quests want of the hold, and which goods count only when they are bought into it.
#[derive(Clone, Debug, Default)]
pub(super) struct QuestCargo {
    wants: Vec<CargoWant>,
    runs: Vec<OpenRun>,
}

/// A good without the note behind its name: `metal ore` of `metal ore, run-of-mine`.
fn short_name(label: &str) -> &str {
    label.split(',').next().unwrap_or(label).trim()
}

fn is_same_port(one: &str, other: &str) -> bool {
    let slug = |port: &str| PortWalkState::normalize_port_slug(port);
    slug(one)
        .zip(slug(other))
        .map_or_else(|| one.eq_ignore_ascii_case(other), |(a, b)| a == b)
}

impl AskRow {
    /// Whether a quest counts what is bought from this row. What a person sells it does not count.
    pub(super) fn is_for(&self, need: &QuestTradeNeed) -> bool {
        !self.by_person && need.matches_listing(&self.good_id, &self.good_name, false)
    }
}

impl BidRow {
    /// Whether a quest counts what is sold into this row. What a person buys it does not count.
    pub(super) fn is_for(&self, need: &QuestTradeNeed) -> bool {
        !self.by_person && need.matches_listing(&self.good_id, &self.good_name, true)
    }
}

impl PortWalkState {
    /// Tells what the open steps of all quests want of the hold, and which runs still have their load to buy.
    pub fn observe_quest_cargo(&mut self, wants: Vec<CargoWant>, runs: Vec<OpenRun>) {
        self.quest_cargo = QuestCargo { wants, runs };
    }

    /// The port where the hold is sold now. None while the ship is elsewhere or cleared to leave.
    fn sells_the_hold_at(&self) -> Option<&str> {
        let lies_here = self.hold_lies_here() && self.place.passage().is_none();
        self.current_port_slug().filter(|_| lies_here)
    }

    /// Whether an open quest wants this lot, and would lose it by a sale here. What a quest sells here is sold with the
    /// rest, but not to a person, for that sale does not count.
    pub(super) fn is_kept_for_a_quest(&self, item: &StowageItemDetail) -> bool {
        let good = normalize_good_slug(&item.good);
        let here = self.sells_the_hold_at();
        let to_a_person = item.bid_here.as_ref().is_some_and(|bid| bid.by_person);
        let mut wants = self.quest_cargo.wants.iter();
        wants.any(|want| {
            let sells_here = want
                .sold_at
                .as_ref()
                .zip(here)
                .is_some_and(|(port, here)| is_same_port(port, here));
            want.good == good && (!sells_here || to_a_person)
        })
    }

    /// Whether a quest wants this lot sold, and the best buyer here is a person, so that a sale does not count for it.
    pub(super) fn sells_for_nothing(&self, item: &StowageItemDetail) -> bool {
        let good = normalize_good_slug(&item.good);
        let mut wants = self.quest_cargo.wants.iter();
        item.bid_here.as_ref().is_some_and(|bid| bid.by_person)
            && wants.any(|want| want.good == good && want.sold_at.is_some())
    }

    /// Why this lot stays aboard when the whole hold is sold, or `None` when it goes with the rest.
    pub(super) fn why_it_stays(&self, item: &StowageItemDetail) -> Option<&'static str> {
        let is_kit = item.category == "kit"
            || normalize_good_slug(&item.good).starts_with("tacsim.hull_kit.");
        if self.is_kept_for_a_quest(item) {
            let to_a_person = self.sells_for_nothing(item);
            Some(if to_a_person {
                FOR_THE_QUEST_TO_A_PERSON
            } else {
                FOR_THE_QUEST
            })
        } else if is_find(&item.good) {
            Some("a find is sold by itself")
        } else if is_part(item) || item.category == "part" {
            Some("sold one at a time")
        } else if is_kit {
            Some("a kit is sold by itself")
        } else if ["round", "box", "canister"].contains(&item.unit.as_str()) {
            // What is counted so is for the guns and the launchers of a unit.
            Some("munitions are sold by themselves")
        } else {
            None
        }
    }

    /// The lots that stay, each with the words why. What is sold and still lies there is none of them.
    pub(super) fn lots_that_stay(&self) -> Vec<(&StowageItemDetail, &'static str)> {
        let rows = self.stowage_details.iter();
        rows.filter(|item| item.qty > item.handing_over_qty)
            .filter_map(|item| Some((item, self.why_it_stays(item)?)))
            .collect()
    }

    /// Whether what the player buys here goes to a locker: they stand at a port where their ship is known not to be, or
    /// they have none.
    pub(super) fn buys_go_to_locker(&self) -> bool {
        let place = &self.place;
        let is_placed = place.berth != BerthState::Unknown
            || place.port_name.is_some()
            || place.voyage.is_some();
        self.current_venue.is_some()
            && !self.port_name.is_empty()
            && !self.hold_lies_here()
            && (is_placed || self.has_no_ship)
    }

    /// Whether goods that are bought here have no place to go to: no hold of the player's lies here, and the server says
    /// that no locker is open. None that was read does not say so.
    pub(super) fn has_no_place(&self) -> bool {
        let is_closed = self.locker.as_ref().is_some_and(|locker| !locker.open);
        is_closed && self.buys_go_to_locker()
    }

    /// Whether this port is another one than that where the purchase counts.
    fn is_bought_at_another_port(&self, need: &QuestTradeNeed) -> bool {
        let is_named = need.wants_buy && !need.buy_port.is_empty();
        let here = self.current_port_slug();
        is_named && here.is_some_and(|here| !is_same_port(&need.buy_port, here))
    }

    /// Whether this is the load of a run, and would go to a locker now, where the run does not count it.
    fn waits_for_the_ship(&self, need: &QuestTradeNeed) -> bool {
        need.wants_buy && need.into_hold && self.buys_go_to_locker()
    }

    /// Whether the ship lies here and is cleared to leave. Nothing goes into her then, fuel and stores neither.
    pub(super) fn is_cleared_to_leave(&self) -> bool {
        self.hold_lies_here() && self.place.passage().is_some()
    }

    /// Whether goods are still to be bought here for a ship that is cleared to leave.
    fn is_held_by_clearance(&self, need: &QuestTradeNeed) -> bool {
        need.buys_into_the_ship() && self.is_cleared_to_leave() && self.units_to_buy(need) > 0
    }

    /// Whether goods are still to be bought, and no purchase here counts now.
    pub(super) fn is_bought_elsewhere(&self, need: &QuestTradeNeed) -> bool {
        self.is_bought_at_another_port(need)
            || self.waits_for_the_ship(need)
            || self.is_held_by_clearance(need)
    }

    /// Whether a purchase from this row brings the quest on now.
    pub(super) fn is_quest_ask(&self, need: &QuestTradeNeed, ask: &AskRow) -> bool {
        ask.is_for(need) && !self.is_bought_elsewhere(need)
    }

    fn units_to_buy(&self, need: &QuestTradeNeed) -> i64 {
        need.units_to_buy(self.hold_commodity_quantity(&need.commodity_slug))
    }

    /// `60 t of metal concentrate`: what is still to be bought.
    fn left_to_buy(&self, need: &QuestTradeNeed) -> String {
        let left = self.units_to_buy(need);
        let (label, ..) = self.lookup_goods_meta(&need.commodity_slug);
        let left = amount(left.max(1), &self.unit_of(&need.commodity_slug));
        format!("{left} of {}", short_name(&label).replace('_', " "))
    }

    /// What the quest says of goods that go into no hold here now, or `None`: they would go to a locker, or the ship is
    /// cleared to leave.
    pub(super) fn ship_wait_words(&self) -> Option<String> {
        let need = self.effective_quest_trade_need()?;
        let when = if self.is_bought_at_another_port(&need) {
            return None;
        } else if self.waits_for_the_ship(&need) {
            "here once your ship is here"
        } else if self.is_held_by_clearance(&need) {
            "here, but your ship is cleared to leave"
        } else {
            return None;
        };
        Some(format!("{}, bought {when}.", self.left_to_buy(&need)))
    }

    /// What the quest key says where no purchase counts, or `None` when there is something to buy or to sell here.
    pub(super) fn bought_elsewhere_words(&self) -> Option<String> {
        let need = self.effective_quest_trade_need()?;
        if self.is_bought_at_another_port(&need) {
            // A part of the load that is at the port of its sale is sold before the rest is bought.
            let sells_here = need.wants_sell
                && !self.sells_elsewhere(&need)
                && self.hold_commodity_quantity(&need.commodity_slug) > 0;
            let port = port_label(&need.buy_port).unwrap_or(&need.buy_port);
            return (!sells_here)
                .then(|| format!("{}, bought at {port}.", self.left_to_buy(&need)));
        }
        self.ship_wait_words()
    }

    /// What the player has to know before they buy from this row into the open locker, when a run waits for the same goods.
    pub(super) fn locker_warning(&self, ask: &AskRow) -> Option<String> {
        let good = normalize_good_slug(&ask.good_id);
        let mut runs = self.quest_cargo.runs.iter();
        let is_open = self.locker.as_ref().is_some_and(|locker| locker.open);
        let run = runs.find(|run| run.good == good && is_open && self.buys_go_to_locker())?;
        Some(format!(
            "Your ship is not here. The goods go into your locker here and do not count for \"{}\", which wants them \
             bought into the hold of your ship.",
            run.quest_title
        ))
    }
}

/// `metal concentrate (for the quest); 30 mm AP rounds, autocannon shells (munitions are sold by themselves)`.
pub(super) fn stays_text(lots: &[(&StowageItemDetail, &'static str)]) -> String {
    let mut groups: Vec<(&str, Vec<&str>)> = Vec::new();
    for (item, why) in lots {
        let name = short_name(&item.label);
        match groups.iter_mut().find(|(known, _)| known == why) {
            Some((_, names)) => names.push(name),
            None => groups.push((why, vec![name])),
        }
    }
    let said = groups
        .iter()
        .map(|(why, names)| format!("{} ({why})", names.join(", ")));
    said.collect::<Vec<_>>().join("; ")
}

#[cfg(test)]
mod tests;
