//! **The sale of the whole hold, one command at a time** (plan PT12). The server takes one act of a player at a time,
//! so the next command goes out only when the hold, read again, has less of the good that was sold. A sale that does
//! not show in time stops the rest, and one that its bid no longer takes is left out: a port house buys no worn part.
//! No line of the server is read. The twins are `BatchRun` of the web client and `TacSimBatchCommandQueue` in Unity.

use super::super::port_feeds::{Params, PortFeedStore, SectionView};
use super::*;

/// How long one sale may take to show in the hold.
pub(super) const SALE_WAIT: Duration = Duration::from_secs(8);

/// One command, and what it sells.
#[derive(Clone, Debug)]
pub(super) struct Sale {
    pub(super) good: String,
    pub(super) label: String,
    /// The bid that the player agreed to.
    pub(super) listing: i64,
    pub(super) command: String,
}

#[derive(Clone, Debug, Default)]
pub(super) struct HoldSale {
    left: VecDeque<Sale>,
    count: usize,
    sent: usize,
    /// The good of the sale that is out, and how much of it the hold had before.
    out: Option<(String, i64)>,
    gives_up_at: Option<Instant>,
}

impl HoldSale {
    pub(super) fn new(sales: Vec<Sale>) -> Self {
        Self {
            count: sales.len(),
            left: sales.into(),
            ..Self::default()
        }
    }

    pub(super) fn is_on(&self) -> bool {
        self.out.is_some() || !self.left.is_empty()
    }
}

impl PortWalkState {
    fn held(&self, good: &str) -> i64 {
        let rows = self.stowage_details.iter();
        rows.filter(|row| row.good == good).map(|row| row.qty).sum()
    }

    /// Whether the hold still has something for the bid of `sale`.
    fn still_sells(&self, sale: &Sale) -> bool {
        let mut rows = self.stowage_details.iter();
        rows.any(|row| {
            let bid = row.bid_here.as_ref();
            row.good == sale.good && row.qty > 0 && bid.is_some_and(|it| it.listing == sale.listing)
        })
    }

    /// Whether the hold is being sold, which the drawer then says: another sale or purchase would get in its way.
    pub(super) fn is_selling_hold(&mut self) -> bool {
        if self.hold_sale.is_on() {
            self.push_drawer_log(
                "[SELL] The hold is being sold. Wait until that is over.".to_owned(),
            );
        }
        self.hold_sale.is_on()
    }

    /// Sends the next sale when the last one shows in the hold. True when the drawer has something new to say.
    pub fn follow_hold_sale(&mut self, feeds: &mut PortFeedStore, now: Instant) -> bool {
        if !self.hold_sale.is_on() {
            return false;
        }
        let ship = feeds.view(PORT_TRADE_FEED, "ship", &Params::new());
        let is_read = matches!(ship, SectionView::Data(section) if !section.old);
        let out = self.hold_sale.out.as_ref();
        if is_read && out.is_none_or(|(good, before)| self.held(good) < *before) {
            let mut next = self.hold_sale.left.pop_front();
            while let Some(sale) = next.take_if(|sale| !self.still_sells(sale)) {
                self.hold_sale.left.retain(|left| left.good != sale.good);
                let said = format!("Not sold: {}. Its bid takes no more of it.", sale.label);
                self.push_drawer_log(format!("[SELL] {said}"));
                self.trade_delta_toasts.push(said);
                next = self.hold_sale.left.pop_front();
            }
            let Some(sale) = next else {
                self.hold_sale = HoldSale::default();
                self.push_drawer_log("[SELL] The sale of the hold is over.".to_owned());
                return true;
            };
            let held = self.held(&sale.good);
            self.hold_sale.out = Some((sale.good, held));
            self.hold_sale.sent += 1;
            self.hold_sale.gives_up_at = Some(now + SALE_WAIT);
            self.push_drawer_log(format!("> {}", sale.command));
            self.pending_orders.push(sale.command);
            feeds.refresh(PORT_TRADE_FEED, &["ship"]);
            return true;
        }
        let gives_up_at = self.hold_sale.gives_up_at.get_or_insert(now + SALE_WAIT);
        if now < *gives_up_at {
            return false;
        }
        self.stop_hold_sale("The game does not show that the last sale was done.");
        true
    }

    /// Sends no more of it, and says what was not sold.
    pub fn stop_hold_sale(&mut self, why: &str) {
        let sale = std::mem::take(&mut self.hold_sale);
        if sale.out.is_none() && sale.left.is_empty() {
            return;
        }
        let mut labels: Vec<_> = sale.left.iter().map(|sale| sale.label.as_str()).collect();
        labels.dedup();
        let said = format!("{why} {} of {} sales went out.", sale.sent, sale.count);
        self.push_drawer_log(format!("[SELL] {said}"));
        for label in &labels {
            self.push_drawer_log(format!("[SELL] Not sold: {label}"));
        }
        let not_sold = if labels.is_empty() {
            String::new()
        } else {
            format!(" Not sold: {}.", labels.join(", "))
        };
        // The drawer may be closed.
        self.trade_delta_toasts.push(said + &not_sold);
    }
}

#[cfg(test)]
mod tests;
