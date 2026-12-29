//! **The sale of the whole hold, one command at a time** (plans PT12 and PT15). The server takes one act of a player
//! at a time, so the next command goes out only when the hold, read again, shows that the last sale was taken: its
//! goods are out, or sold and on their way out. Where the server says that a sale has to wait, the run sells to the
//! others first, and then waits. A buyer that took only a part gets the rest too, if it takes more. A sale that cannot
//! be made is left out, and the end says which ones and why. No line of the server is read. The twins are `BatchRun` of the
//! web client and `TacSimBatchCommandQueue` in Unity.

use super::super::port_feeds::{Params, PortFeedStore, SectionView};
use super::*;

/// How long one sale may take to show in the hold.
pub(super) const SALE_WAIT: Duration = Duration::from_secs(8);
/// How long a sale's goods may take to leave before the next sale goes out without that. Until they have left, the
/// server may still have the last act in hand.
pub(super) const HAND_OVER_WAIT: Duration = Duration::from_secs(2);
/// How often a sale goes out that does not show.
const TRIES: usize = 2;
/// How often the hold is asked for while every sale left has to wait. What they wait for has no hint.
pub(super) const ASK_EVERY: Duration = Duration::from_secs(5);
/// How long the run waits for the server to take more. Sales settle within two minutes.
pub(super) const ROOM_WAIT: Duration = Duration::from_secs(180);

/// One command, and what it sells.
#[derive(Clone, Debug)]
pub(super) struct Sale {
    pub(super) good: String,
    pub(super) label: String,
    /// The bid that the player agreed to.
    pub(super) listing: i64,
    pub(super) command: String,
    /// A sale before it took only a part of the good.
    pub(super) is_rest: bool,
}

/// The sale that is out.
#[derive(Clone, Debug)]
struct Sent {
    sale: Sale,
    /// What the hold had of its good before, and how much of that was not sold.
    before: (i64, i64),
    at: Instant,
    tries: usize,
}

/// The run waits with no sale out.
#[derive(Clone, Copy, Debug)]
struct Waits {
    /// For the server to take more, and else for the hold to be read.
    for_room: bool,
    until: Instant,
    /// When the hold was asked for last.
    asked: Instant,
}

#[derive(Clone, Debug, Default)]
pub(super) struct HoldSale {
    left: VecDeque<Sale>,
    count: usize,
    sent: usize,
    out: Option<Sent>,
    /// What was not sold, and why.
    left_out: Vec<(String, String)>,
    waits: Option<Waits>,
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

    fn leave_out(&mut self, sale: &Sale, why: &str) {
        let rest = if sale.is_rest { "the rest of " } else { "" };
        let line = (format!("{rest}{}", sale.label), why.to_owned());
        if !self.left_out.contains(&line) {
            self.left_out.push(line);
        }
    }
}

/// What a sale can do now.
enum Now {
    Go,
    /// Not yet, for this reason.
    Wait(String),
    /// Not at all, for this reason.
    Never(String),
}

impl PortWalkState {
    /// How much of a good lies in the hold, and how much of that is not sold.
    fn held(&self, good: &str) -> (i64, i64) {
        let rows = self.stowage_details.iter().filter(|row| row.good == good);
        rows.fold((0, 0), |(all, free), row| {
            (all + row.qty, free + row.qty - row.handing_over_qty)
        })
    }

    fn can_go(&self, sale: &Sale) -> Now {
        let mut rows = self.stowage_details.iter();
        let bid = rows.find_map(|row| {
            let bid = row.bid_here.as_ref()?;
            (row.good == sale.good && row.qty > 0 && bid.listing == sale.listing).then_some(bid)
        });
        match bid {
            None => Now::Never("Its bid takes no more of it.".to_owned()),
            Some(bid) => match (&bid.blocked, bid.waits) {
                (None, _) => Now::Go,
                (Some(why), true) => Now::Wait(why.clone()),
                (Some(why), false) => Now::Never(why.clone()),
            },
        }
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

    /// Goes on with the sale of the hold by what the hold shows. True when the drawer has something new to say.
    pub fn follow_hold_sale(&mut self, feeds: &mut PortFeedStore, now: Instant) -> bool {
        if !self.hold_sale.is_on() {
            return false;
        }
        let ship = feeds.view(PORT_TRADE_FEED, "ship", &Params::new());
        let is_read = matches!(ship, SectionView::Data(section) if !section.old);
        if let Some(out) = &self.hold_sale.out {
            let (all, free) = self.held(&out.sale.good);
            let waited = now.saturating_duration_since(out.at);
            let is_sold = free < out.before.1;
            if !(is_read && is_sold && (all < out.before.0 || waited >= HAND_OVER_WAIT)) {
                if waited < SALE_WAIT {
                    return false;
                }
                if !is_read {
                    self.stop_hold_sale("The game did not answer.");
                    return true;
                }
                let Some(out) = self.hold_sale.out.take() else {
                    return false;
                };
                if out.tries < TRIES && matches!(self.can_go(&out.sale), Now::Go) {
                    self.send_sale(feeds, out.sale, out.tries + 1, now);
                    return true;
                }
                let why = "The game does not show that it was sold.";
                self.hold_sale.leave_out(&out.sale, why);
            }
            let run = &mut self.hold_sale;
            if let Some(Sent { sale, .. }) = run.out.take()
                && free > 0
                // A part sells by its number, and the player agreed to no more of them.
                && sale.command.ends_with("=all")
                && !run.left.iter().any(|next| next.good == sale.good)
            {
                run.count += 1;
                run.left.push_front(Sale {
                    is_rest: true,
                    ..sale
                });
            }
        }
        self.next_sale(feeds, is_read, now)
    }

    /// Sends the first sale that can go, and else waits or ends.
    fn next_sale(&mut self, feeds: &mut PortFeedStore, is_read: bool, now: Instant) -> bool {
        let mut held_up = None;
        if is_read {
            let mut waiting = VecDeque::new();
            while let Some(sale) = self.hold_sale.left.pop_front() {
                match self.can_go(&sale) {
                    Now::Go => {
                        waiting.append(&mut self.hold_sale.left);
                        self.hold_sale.left = waiting;
                        self.hold_sale.sent += 1;
                        self.hold_sale.waits = None;
                        self.send_sale(feeds, sale, 1, now);
                        return true;
                    }
                    Now::Wait(why) => {
                        held_up.get_or_insert(why);
                        waiting.push_back(sale);
                    }
                    Now::Never(why) => self.hold_sale.leave_out(&sale, &why),
                }
            }
            self.hold_sale.left = waiting;
            if held_up.is_none() {
                self.end_hold_sale("The sale of the hold is over.");
                return true;
            }
        }
        let for_room = match self.hold_sale.waits {
            Some(waits) => waits.for_room || held_up.is_some(),
            None => held_up.is_some(),
        };
        let begun = self.hold_sale.waits.filter(|it| it.for_room == for_room);
        let mut waits = begun.unwrap_or(Waits {
            for_room,
            until: now + if for_room { ROOM_WAIT } else { SALE_WAIT },
            asked: now,
        });
        if now >= waits.until {
            self.stop_hold_sale(held_up.as_deref().unwrap_or("The game did not answer."));
            return true;
        }
        if is_read && now.saturating_duration_since(waits.asked) >= ASK_EVERY {
            waits.asked = now;
            feeds.refresh(PORT_TRADE_FEED, &["ship"]);
        }
        self.hold_sale.waits = Some(waits);
        if let (None, Some(why)) = (begun, held_up) {
            self.push_drawer_log(format!("[SELL] {why} The rest then goes out by itself."));
            return true;
        }
        false
    }

    fn send_sale(&mut self, feeds: &mut PortFeedStore, sale: Sale, tries: usize, now: Instant) {
        self.push_drawer_log(format!("> {}", sale.command));
        self.pending_orders.push(sale.command.clone());
        feeds.refresh(PORT_TRADE_FEED, &["ship"]);
        let before = self.held(&sale.good);
        self.hold_sale.out = Some(Sent {
            sale,
            before,
            at: now,
            tries,
        });
    }

    /// Sends no more of it, and says what was not sold.
    pub fn stop_hold_sale(&mut self, why: &str) {
        if !self.hold_sale.is_on() {
            return;
        }
        let left = std::mem::take(&mut self.hold_sale.left);
        for sale in left {
            self.hold_sale.leave_out(&sale, "It did not go out.");
        }
        self.end_hold_sale(why);
    }

    /// Says how the sale ended, what was not sold and why, and what is still on its way out.
    fn end_hold_sale(&mut self, how: &str) {
        let run = std::mem::take(&mut self.hold_sale);
        let mut said = vec![how.to_owned()];
        if !run.left_out.is_empty() {
            said.push(format!("{} of {} sales went out.", run.sent, run.count));
        }
        self.push_drawer_log(format!("[SELL] {}", said.join(" ")));
        for (label, why) in run.left_out {
            let line = format!("Not sold: {label}. {why}");
            self.push_drawer_log(format!("[SELL] {line}"));
            said.push(line);
        }
        let on_the_way: Vec<_> = self
            .stowage_details
            .iter()
            .filter(|row| row.handing_over_qty > 0)
            .map(|row| row.label.as_str())
            .collect();
        if !on_the_way.is_empty() {
            let line = format!(
                "Sold, but still in the hold: {}. The game hands it over in a minute or two, and then the ship can leave.",
                on_the_way.join(", ")
            );
            self.push_drawer_log(format!("[SELL] {line}"));
            said.push(line);
        }
        // The drawer may be closed.
        if said.len() > 1 {
            self.trade_delta_toasts.push(said.join(" "));
        }
    }
}

#[cfg(test)]
mod tests;
