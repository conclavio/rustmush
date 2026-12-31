//! **The keys of the port drawer that spend money** (Q-53-7). The first press says how much of what is
//! bought and for how much, and the second press of the same purchase sends it. It goes out once: the
//! keys do nothing more until the server has sent again what the purchase changes, nor while the key is
//! held down. The twins are `buy` in `TacsimPortModals.svelte` and Unity's `PressToPay`.

use super::super::desk::HeldKey;
use super::super::port_feeds::{Params, PortFeedStore, SectionView};
use super::*;

/// How long a price that was asked for is taken up when it comes.
pub(super) const QUOTE_WAIT: Duration = Duration::from_secs(12);

/// What a purchase from the board changes.
pub(super) const BOARD: &[&str] = &["listings", "ship"];
/// What an order of the sailing plan changes.
pub(super) const PLAN: &[&str] = &["ship"];

#[derive(Clone, Debug, Default)]
pub(super) struct Spending {
    /// The sections that have not been read again since the last purchase went out.
    unread: Vec<&'static str>,
    /// The key that spends, since a purchase went out.
    pub(super) key: HeldKey,
}

impl Spending {
    pub(super) fn went_out(&mut self, changes: &[&'static str]) {
        self.unread = changes.to_vec();
    }

    /// Another key was pressed, so the one that spends is no longer held down.
    pub(super) fn let_go(&mut self) {
        self.key.let_go();
    }

    /// Call it when an answer may have come. A lost answer is none, and `r` asks again.
    pub(super) fn settle(&mut self, feeds: &PortFeedStore) {
        self.unread.retain(
            |section| match feeds.view(PORT_TRADE_FEED, section, &Params::new()) {
                SectionView::Data(section) => section.old,
                SectionView::NotHere => false,
                SectionView::Loading | SectionView::Failed(_) => true,
            },
        );
    }
}

/// What waits for the second press: the commands, and what the player reads of them.
pub(super) fn press_of(sends: &str, terms: &str) -> String {
    format!("{sends}\n{terms}")
}

impl PortWalkState {
    /// Whether `press` was the last first press, and in time.
    pub(super) fn is_armed(&self, press: &str, now: Instant) -> bool {
        self.armed_drawer_action.is_armed(&press.to_owned(), now)
    }

    /// [`Self::is_armed`]. Either way none is armed any more.
    pub(super) fn is_second(&mut self, press: &str, now: Instant) -> bool {
        self.asked = self.armed_drawer_action.is_second(&press.to_owned(), now);
        self.asked
    }

    /// Another key, or a press that does something else: what waited is dropped, and nothing is held down.
    pub(super) fn let_go_of_the_first(&mut self) {
        self.armed_drawer_action.disarm();
        self.spending.let_go();
    }

    /// Whether the key that asked for `press` is still held down. That is no second press, and the first one waits on.
    pub(super) fn is_held_down(&mut self, press: &str, now: Instant) -> bool {
        let waits = self.armed_drawer_action.waiting();
        waits.is_some_and(|waits| waits == press) && self.asks_key.repeats(now)
    }

    /// The player lets go of the key, for a test whose clock is its own.
    #[cfg(test)]
    pub fn let_go(&mut self) {
        self.asks_key.let_go();
    }

    /// **Whether this press spends.** `terms` are what the player reads before the second press, and one
    /// that would send or cost anything else is a first press again. `changes` are the sections that have
    /// to be read again after the last purchase.
    pub(super) fn confirms(
        &mut self,
        sends: &str,
        terms: &str,
        changes: &[&'static str],
        now: Instant,
    ) -> bool {
        let press = press_of(sends, terms);
        let second = self.is_second(&press, now);
        if self.spending.key.repeats(now) {
            return false;
        }
        self.spending.key.press(now);
        if self.is_selling_hold() {
            return false;
        }
        let quoted = self
            .pending_quote
            .as_ref()
            .is_some_and(|quote| now.saturating_duration_since(quote.created_at) <= QUOTE_WAIT);
        if quoted || changes.iter().any(|s| self.spending.unread.contains(s)) {
            self.push_drawer_log(
                "[BUY] A purchase is on its way. Wait for the game's answer, or press r on the Trade tab."
                    .to_owned(),
            );
            return false;
        }
        if !second {
            self.spending.key.let_go();
            self.armed_drawer_action.wait(press, now);
            self.push_drawer_log(format!(
                "[Confirm] {terms}. Press the key again to send it, or another to cancel."
            ));
        }
        second
    }

    /// Orders of the sailing plan, which the port runs at once while the ship is docked.
    pub(super) fn send_plan_orders(&mut self, orders: Vec<String>, out: &mut WalkKeyOutcome) {
        self.spending.went_out(PLAN);
        out.refresh_trade = true;
        for order in orders {
            self.push_drawer_log(format!("> {order}"));
            out.commands.push(order);
        }
    }

    /// Fills the tank and the stores for the next departure. Only the port knows how much that takes, and
    /// it runs the order after those before it, so there is no total to show.
    pub(super) fn top_up(
        &mut self,
        fuel: bool,
        stores: bool,
        now: Instant,
        out: &mut WalkKeyOutcome,
    ) {
        let what = match (fuel, stores) {
            (true, true) => "Reaction mass and provisions",
            (true, false) => "Reaction mass",
            (false, true) => "Provisions",
            (false, false) => {
                self.push_drawer_log(
                    "[Turnaround] Fuel tank and crew stores are already full.".to_owned(),
                );
                return;
            }
        };
        let orders = super::super::trade_desk::build_turnaround_commands(fuel, stores);
        let terms = format!("{what} for the next departure, at the port's price");
        if self.confirms(&orders.join("\n"), &terms, PLAN, now) {
            self.send_plan_orders(orders, out);
        }
    }
}

#[cfg(test)]
mod tests;
