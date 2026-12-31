//! **What a purchase needs, and the board that is read whole** (plan PT7): the free room and the money for an ask,
//! what the tracked quest still has the player buy, the order of the board, its next page, and the sale from the hold.

use super::super::full_hold::{
    BOUGHT_BEFORE, BidHere, NOT_RECORDED, Purchase, SoldHere, amount, in_the_way,
};
use super::super::port_feeds::PortSections;
use super::super::quests::{infer_station_port_from_room_entry, normalize_good_slug};
use super::super::trade_desk::{StowageItemDetail, normalize_good_code};
use super::super::voyage_strip::BerthState;
use super::hold_sale::{HoldSale, Sale};
use super::hold_stays::stays_text;
use super::*;

/// How many listings the board reads by itself while it is open. More come with a press.
pub(super) const BOARD_READS: usize = 100;

/// The place of a listing in the order of the board, from its number in the feed.
pub(super) fn listing_id(id: u64) -> i64 {
    i64::try_from(id).unwrap_or(i64::MAX)
}

/// Which of the two supplies of a voyage this ask sells.
pub(super) fn supply_of(ask: &AskRow) -> Option<&'static str> {
    let good = normalize_good_slug(&ask.good_id);
    let name = normalize_good_slug(&ask.good_name);
    let is_fuel = |name: &str| name.contains("propellant") || name.contains("reaction_mass");
    if good == "provisions" || name.contains("provisions") {
        Some("provisions")
    } else if good == "propellant" || is_fuel(&name) {
        Some("propellant")
    } else {
        None
    }
}

/// The port where the quest sells: that of the step's room.
fn sale_port(need: &QuestTradeNeed) -> Option<&'static str> {
    let port = infer_station_port_from_room_entry(&need.room_entry);
    port.filter(|_| need.wants_sell)
}

pub(super) fn is_part(item: &StowageItemDetail) -> bool {
    item.good.contains("tacsim.part.")
}

/// What one sale into `bid` takes of a row, and the word for it: its loose units, or one part, for the server refuses
/// `=all` of two or more.
fn one_sale(item: &StowageItemDetail, bid: &BidHere) -> (i64, &'static str) {
    if is_part(item) {
        (1, "1")
    } else {
        (item.movable_qty.min(bid.qty), "all")
    }
}

impl PortWalkState {
    /// Whether the player looks at the asks or the bids.
    pub(super) fn board_open(&self) -> bool {
        self.drawer == Some(PortDrawerKind::Trade) && self.trade_subtab <= 1
    }

    /// The board as it opens: on the asks, or on the quest's bid when only its sale at this port is left.
    pub(super) fn show_board(&mut self) {
        self.show_whole_board();
        self.show_first_shop();
        self.show_quest_bid();
    }

    /// The asks of the whole port, with no filter. The tab that a key of another drawer picked is not kept.
    pub(super) fn show_whole_board(&mut self) {
        self.trade_subtab = 0;
        self.trade_filter = super::super::trade_desk::TradeFilterKind::All;
        self.inv_category = super::super::trade_desk::InventoryCategoryFilter::All;
        self.locker_pane_right = false;
        self.cursor_row = 0;
        self.quest_bid_due = false;
        self.shop_due = false;
        self.set_shop(None);
    }

    /// Whether the open board reads its next page by itself. The rows behind a changed page do not count, and those of
    /// another shop than the open one do not either.
    pub(super) fn reads_on(&self) -> bool {
        let asks = self
            .asks
            .iter()
            .filter(|ask| self.is_shown(ask.shop.as_ref()));
        let bids = self.bids.iter().filter(|bid| self.is_shown_bid(bid));
        let ids = asks
            .map(|ask| ask.listing_id)
            .chain(bids.map(|bid| bid.listing_id));
        self.trade_next_after
            .map(listing_id)
            .is_some_and(|next| ids.filter(|&id| id >= next).count() < BOARD_READS)
    }

    /// The listing that the cursor stands on.
    pub(super) fn picked_listing(&self) -> Option<i64> {
        match self.trade_subtab {
            0 => self
                .shown_asks()
                .get(self.cursor_row)
                .map(|ask| ask.listing_id),
            1 => self
                .shown_bids()
                .get(self.cursor_row)
                .map(|bid| bid.listing_id),
            _ => None,
        }
    }

    /// Puts the rows of the open shop at the top of each list, first of them the quest's, and behind it the bids for what
    /// lies in the hold. The cursor stays on `picked`, or the next key would trade another listing.
    pub(super) fn sort_trade_listings(&mut self, picked: Option<i64>) {
        let need = self.effective_quest_trade_need();
        let sold_for_it: HashSet<i64> = self
            .asks
            .iter()
            .filter(|ask| {
                need.as_ref()
                    .is_some_and(|need| self.is_quest_ask(need, ask))
            })
            .map(|ask| ask.listing_id)
            .collect();
        let open = self.shop.clone();
        let is_shown = |shop: &Option<String>| open.is_none() || open == *shop;
        self.asks.sort_by_key(|a| {
            let is_quests = sold_for_it.contains(&a.listing_id);
            (!is_shown(&a.shop), !is_quests)
        });
        let aboard: HashSet<&str> = self
            .cargo_lots
            .iter()
            .map(|lot| lot.good_id.as_str())
            .collect();
        let folded: HashSet<i64> = self
            .bids
            .iter()
            .filter(|bid| !self.is_shown_bid(bid))
            .map(|bid| bid.listing_id)
            .collect();
        self.bids.sort_by_key(|b| {
            let sells = b.funded != Some(false) && aboard.contains(b.good_id.as_str());
            let is_quests = need.as_ref().is_some_and(|need| b.is_for(need));
            let place = match (is_quests, sells) {
                (true, _) => 0,
                (false, true) => 1,
                (false, false) => 2,
            };
            (folded.contains(&b.listing_id), place)
        });
        let row = picked.and_then(|id| match self.trade_subtab {
            0 => self.asks.iter().position(|ask| ask.listing_id == id),
            _ => self.bids.iter().position(|bid| bid.listing_id == id),
        });
        if self.drawer == Some(PortDrawerKind::Trade) {
            self.cursor_row = row.unwrap_or(self.cursor_row);
        }
    }

    /// The picked row of the hold, with the best bid here for it.
    pub(super) fn held_bid(&self) -> Option<(StowageItemDetail, BidHere)> {
        if self.trade_subtab != 2 || self.locker_pane_right {
            return None;
        }
        let (item, _) = self
            .filtered_hold_items()
            .into_iter()
            .nth(self.cursor_row)?;
        let bid = item.bid_here.clone()?;
        Some((item, bid))
    }

    /// What to say of the picked row before it is sold, when a quest wants it and the best buyer here is a person.
    pub(super) fn sale_note(&self) -> Option<&'static str> {
        let (item, _) = self.held_bid()?;
        self.sells_for_nothing(&item)
            .then_some("The buyer here is a person, and that does not count for the quest.")
    }

    /// Sells all that the bid takes of the picked row.
    pub(super) fn sell_from_hold(&mut self, out: &mut WalkKeyOutcome) {
        let Some((item, bid)) = self.held_bid() else {
            return;
        };
        if self.is_selling_hold() {
            return;
        }
        let (sold, word) = one_sale(&item, &bid);
        out.commands
            .push(format!("+market/sell {}={word}", bid.listing));
        out.refresh_trade = true;
        self.push_drawer_log(format!(
            "[SELL] Selling {} of {} into bid #{}...",
            amount(sold, &item.unit),
            item.label,
            bid.listing
        ));
    }

    /// Asks for the price of the picked ask, on the second press.
    pub(super) fn execute_trade_buy(&mut self, now: Instant, out: &mut WalkKeyOutcome) {
        let Some(ask) = self.shown_asks().get(self.cursor_row).cloned() else {
            return;
        };
        if self.has_no_place() {
            let why = "[BUY] No locker: your ship is not here, and no locker of yours is open here. +locker/open opens one.";
            self.push_wrapped_log(why.to_owned());
            return;
        }
        let (Some(stock), Some(price)) = (ask.quantity, ask.unit_price_minor) else {
            self.push_drawer_log(format!(
                "[BUY] The server did not say the price or the stock of #{}.",
                ask.listing_id
            ));
            return;
        };
        if stock <= 0 {
            self.push_drawer_log(format!("[BUY] #{} has no available stock.", ask.listing_id));
            return;
        }
        let preset = self.active_trade_qty_setting();
        let want_qty = if preset == 0 {
            let Some(max_fit) = self.max_fit_for_ask(&ask) else {
                self.push_drawer_log(
                    "[BUY] Hold stowage unavailable; press r to refresh before using Max Fit."
                        .to_string(),
                );
                return;
            };
            if ask.sold_whole {
                stock
            } else {
                max_fit.max(1)
            }
        } else if ask.sold_whole {
            stock
        } else {
            preset.min(stock)
        };
        if let Some(why) = self.purchase_of(&ask, want_qty).block() {
            self.push_drawer_log(format!("[BUY] {why}."));
            return;
        }
        let Some(authorized_total_minor) = price.checked_mul(want_qty) else {
            self.push_drawer_log("[BUY] Quote total overflow; purchase halted.".to_string());
            return;
        };
        // Canonical server syntax (`mush-market/src/commands.rs:700-711`): `+market/quote <id>=<qty>` (`C-20`).
        let quote = format!("+market/quote {}={want_qty}", ask.listing_id);
        let whole = if ask.sold_whole { "Sold whole: " } else { "" };
        let total = format_credits(authorized_total_minor);
        let terms = format!("{whole}{want_qty} x {} for {total}", ask.good_name);
        let warning = self.locker_warning(&ask);
        let press = [Some(quote.clone()), warning.clone()];
        let press = press.into_iter().flatten().collect::<Vec<_>>().join("\n");
        if let Some(warning) = warning
            && !self.is_armed(&spending::press_of(&press, &terms), now)
        {
            self.push_wrapped_log(format!("[BUY] {warning}"));
        }
        if !self.confirms(&press, &terms, spending::BOARD, now) {
            return;
        }
        let prior_quote_ids = self.own_quotes.iter().map(|q| q.quote_id.clone()).collect();
        self.pending_quote = Some(PendingQuote {
            listing_id: ask.listing_id,
            quantity: want_qty,
            max_unit_price_minor: price,
            authorized_total_minor,
            prior_quote_ids,
            created_at: now,
        });
        out.commands.push(quote);
        out.refresh_trade = true;
        self.push_drawer_log(format!(
            "[QUOTE] Requesting {want_qty} x {} @ {}...",
            ask.good_name,
            format_credits(price)
        ));
    }

    /// Sells into the picked bid, or opens the shop of the row that stands for its bids.
    pub(super) fn execute_trade_sell(&mut self, out: &mut WalkKeyOutcome) {
        if let Some(shop) = self.picked_fold() {
            self.open_shop(shop);
            return;
        }
        let Some(bid) = self.shown_bids().get(self.cursor_row).cloned() else {
            return;
        };
        let Some(wanted) = bid.quantity_wanted else {
            self.push_drawer_log(format!(
                "[SELL] The server did not say how much #{} takes.",
                bid.listing_id
            ));
            return;
        };
        if bid.funded == Some(false) || wanted <= 0 {
            self.push_drawer_log(format!(
                "[SELL] Bid #{} is not buying right now: the buyer cannot pay, or takes no more.",
                bid.listing_id
            ));
            return;
        }
        if !self.stowage_loaded {
            self.push_drawer_log(
                "[SELL] Hold stowage unavailable; press r to refresh before selling.".to_string(),
            );
            return;
        }
        let held = self
            .cargo_lots
            .iter()
            .filter(|c| c.good_id == bid.good_id)
            .map(|c| c.quantity)
            .sum::<i64>();
        if held <= 0 {
            self.push_drawer_log(format!("[SELL] Hold carries 0 units of {}.", bid.good_name));
            return;
        }
        let preset = self.active_trade_qty_setting();
        let sell_qty = if preset == 0 {
            held.min(wanted)
        } else {
            preset.min(held).min(wanted)
        };
        if sell_qty <= 0 || self.is_selling_hold() {
            return;
        }
        // Canonical server syntax (`mush-market/src/commands.rs:889-910`): `+market/sell <id>=<qty>` (`C-20`).
        out.commands
            .push(format!("+market/sell {}={sell_qty}", bid.listing_id));
        out.refresh_trade = true;
        self.push_drawer_log(format!(
            "[SELL] Selling {sell_qty} x {} into bid #{}...",
            bid.good_name, bid.listing_id
        ));
    }

    /// Every lot of the hold that a funded bid of this port takes, in whatever shop, and how much of it, but none of
    /// [those that stay](Self::why_it_stays).
    fn sellable_lots(&self) -> Vec<(&StowageItemDetail, &BidHere, i64)> {
        self.stowage_details
            .iter()
            .filter(|item| self.why_it_stays(item).is_none())
            .filter_map(|item| Some((item, item.bid_here.as_ref()?)))
            .map(|(item, bid)| (item, bid, one_sale(item, bid).0))
            .filter(|(_, _, qty)| *qty > 0)
            .collect()
    }

    /// `sell the 3 lots that sell here for 4200.00 cr, 1 stays aboard`, or `None` when nothing of the hold sells with
    /// the rest here.
    pub(super) fn sells_here(&self) -> Option<String> {
        let lots = self.sellable_lots();
        let paid = |(_, bid, qty): &(_, &BidHere, i64)| bid.unit_price_minor.saturating_mul(*qty);
        let total = format_credits(lots.iter().map(paid).sum());
        let but = match self.lots_that_stay().len() {
            0 => String::new(),
            1 => ", 1 stays aboard".to_owned(),
            count => format!(", {count} stay aboard"),
        };
        match lots.len() {
            0 => None,
            1 => Some(format!("sell the 1 lot that sells here for {total}{but}")),
            count => Some(format!(
                "sell the {count} lots that sell here for {total}{but}"
            )),
        }
    }

    /// The first press says the lots, the total and what stays aboard, and the second one sells them all.
    pub(super) fn sell_every_lot(&mut self, now: Instant) {
        let mut stays = self.lots_that_stay();
        let Some(terms) = self.sells_here() else {
            stays.retain(|(item, _)| item.bid_here.is_some());
            let why = if stays.is_empty() {
                "[SELL] Nothing in the hold sells here.".to_owned()
            } else {
                let stays = stays_text(&stays);
                format!("[SELL] What sells here is sold on its own row: {stays}.")
            };
            self.push_wrapped_log(why);
            return;
        };
        let stays = (!stays.is_empty()).then(|| format!("Stays aboard: {}.", stays_text(&stays)));
        let (mut sales, mut said) = (Vec::new(), Vec::new());
        for (item, bid, qty) in self.sellable_lots() {
            let sale = Sale {
                good: item.good.clone(),
                label: item.label.clone(),
                listing: bid.listing,
                command: format!("+market/sell {}={}", bid.listing, one_sale(item, bid).1),
                is_rest: false,
            };
            sales.push(sale);
            said.push(format!(
                "[SELL] {} of {} for {}",
                amount(qty, &item.unit),
                item.label,
                format_credits(bid.unit_price_minor.saturating_mul(qty))
            ));
        }
        let sends = sales.iter().map(|sale| sale.command.as_str());
        let sends: Vec<_> = sends.chain(stays.as_deref()).collect();
        let sends = sends.join("\n");
        let terms = format!("It will {terms}");
        let is_armed = self.is_armed(&spending::press_of(&sends, &terms), now);
        if !is_armed && !self.hold_sale.is_on() {
            for lot in said {
                self.push_drawer_log(lot);
            }
            if let Some(stays) = stays {
                self.push_wrapped_log(format!("[SELL] {stays}"));
            }
        }
        // What this tab goes by is read with the hold. The board may not be on the screen.
        if self.confirms(&sends, &terms, &["ship"], now) {
            self.hold_sale = HoldSale::new(sales, self.newest_sale());
        }
    }

    /// How many units of a good still fit: in the hold, the tank or the locker of stores. `None` when nobody has said.
    /// `measure` is the mass and the volume of one while the goods table has none.
    fn room_for(&self, good_id: &str, measure: (i64, i64)) -> Option<i64> {
        let [no_mass, no_volume, no_tank, no_stores] = self.stowage.unknown;
        if !self.stowage_loaded {
            return None;
        }
        let hold = &self.stowage;
        let (mass_kg, vol_dm3) = self
            .lookup_goods_meta_opt(good_id)
            .map_or(measure, |(_, mass, vol)| (mass, vol));
        let (mass_kg, vol_dm3) = (mass_kg.max(1), vol_dm3.max(1));
        match normalize_good_code(good_id).as_str() {
            "propellant" => {
                (!no_tank).then(|| (hold.max_reaction_kg - hold.reaction_kg).max(0) / mass_kg)
            }
            "provisions" => (!no_stores).then(|| (hold.max_stores_days - hold.stores_days).max(0)),
            _ if no_mass || no_volume => None,
            _ => {
                let free_dm3 = (hold.max_cargo_m3 - hold.cargo_m3).max(0.0) * 1000.0;
                let by_mass = (hold.max_cargo_kg - hold.cargo_kg).max(0) / mass_kg;
                // A cubic meter is a fraction in binary, so the sum of some can end just under the whole liter.
                Some(by_mass.min((free_dm3 + 0.001).floor() as i64 / vol_dm3))
            }
        }
    }

    /// How many units the hold takes and the wallet pays for, `None` when nobody has said.
    pub(super) fn max_fit_for_ask(&self, ask: &AskRow) -> Option<i64> {
        let room = self.room_for(&ask.good_id, (ask.unit_mass_kg, ask.unit_vol_dm3))?;
        let (stock, price) = (ask.quantity?, ask.unit_price_minor?);
        let by_cash = if price > 0 {
            self.credits_minor?.max(0) / price
        } else {
            stock
        };
        Some(stock.min(by_cash).min(room).max(0))
    }

    /// Whether the hold lies at this port, so that a purchase goes into it and a sale comes out of it.
    pub(super) fn hold_lies_here(&self) -> bool {
        let port = self.place.port_name.as_ref();
        self.current_venue.is_some()
            && self.place.berth == BerthState::Docked
            && port.is_none_or(|port| *port == self.port_name)
    }

    /// What a good is counted in.
    pub(super) fn unit_of(&self, good_id: &str) -> String {
        let good = normalize_good_code(good_id);
        let known = self.goods_units.get(&good).cloned();
        known.unwrap_or_else(|| match good.as_str() {
            "provisions" => "crew_day".to_owned(),
            _ => "t".to_owned(),
        })
    }

    pub(super) fn purchase_of(&self, ask: &AskRow, qty: i64) -> Purchase {
        let measure = (ask.unit_mass_kg, ask.unit_vol_dm3);
        let room = self.room_for(&ask.good_id, measure);
        Purchase {
            qty,
            unit: self.unit_of(&ask.good_id),
            room: room.filter(|_| self.hold_lies_here()),
            price_minor: ask.unit_price_minor,
            credits_minor: self.credits_minor,
        }
    }

    /// Whether the player buys at this port what the quest asks for.
    fn buys_here(&self, need: &QuestTradeNeed) -> bool {
        let sold_at = sale_port(need);
        need.wants_buy
            && !(sold_at.is_some() && sold_at == self.current_port_slug())
            && !self.is_bought_elsewhere(need)
    }

    /// Whether the quest sells at another port than this one.
    pub(super) fn sells_elsewhere(&self, need: &QuestTradeNeed) -> bool {
        let ports = sale_port(need).zip(self.current_port_slug());
        ports.is_some_and(|(sold_at, here)| sold_at != here)
    }

    /// What the player still has to buy of what the tracked quest asks for, and what there is for it here. Purchases add
    /// up, and the server says how much it counts. Without its figure, what lies in the hold was bought already.
    pub(super) fn quest_purchase(&self) -> Option<Purchase> {
        let need = self
            .effective_quest_trade_need()
            .filter(|need| self.buys_here(need))?;
        let has = self.stowage_readiness_for(&need)?;
        let qty = Some(need.units_to_buy(has.current_qty)).filter(|&qty| qty > 0)?;
        let slug = &need.commodity_slug;
        let asks = self
            .asks
            .iter()
            .filter(|ask| ask.is_for(&need))
            .filter(|ask| ask.quantity.is_some_and(|stock| stock > 0))
            .filter_map(|ask| ask.unit_price_minor);
        // The bulletin of the day has the price of an ask on a page that nobody has read.
        let bulletins = self.bulletins.as_ref();
        let quotes = bulletins
            .filter(|_| self.trade_next_after.is_some())
            .and_then(|bulletins| bulletins.by_good.get(slug));
        let quoted = quotes
            .into_iter()
            .flatten()
            .filter(|quote| Some(&quote.venue) == self.current_venue.as_ref())
            .filter_map(|quote| quote.best_ask_minor);
        let price_minor = asks.chain(quoted).filter(|&price| price > 0).min();
        Some(Purchase {
            qty,
            unit: self.unit_of(slug),
            room: self
                .lookup_goods_meta_opt(slug)
                .and_then(|(_, mass, volume)| self.room_for(slug, (mass, volume))),
            price_minor,
            credits_minor: self.credits_minor,
        })
    }

    /// What to say while goods that a quest has the player buy are aboard and the server has not said that it recorded the
    /// purchase. It counts only what was bought after the quest was accepted, but fuel and stores also when they were
    /// aboard before. Of a run that it counts it says itself why something does not count, in the words of the step.
    pub(super) fn purchase_unrecorded(&self) -> Option<&'static str> {
        let need = self.quest_trade_needs.iter().find(|need| {
            let has = self.stowage_readiness_for(need);
            need.wants_buy
                && (!need.wants_sell || need.buy_step_missing)
                && has.is_some_and(|has| has.gauge_kind == "cargo" && has.ready)
        })?;
        Some(if need.wants_sell {
            BOUGHT_BEFORE
        } else {
            NOT_RECORDED
        })
    }

    /// Whether all that the quest asks for is aboard, and no purchase of it is in doubt.
    pub(super) fn is_quest_loaded(&self) -> bool {
        let has = self.quest_stowage_readiness();
        has.is_some_and(|has| has.ready) && self.purchase_unrecorded().is_none()
    }

    /// What stands in the way of that purchase, in words. Goods that go into no hold here now wait for the ship.
    #[must_use]
    pub fn quest_in_the_way(&self) -> Option<String> {
        let need = self.effective_quest_trade_need()?;
        if let Some(words) = self.ship_wait_words() {
            return Some(words);
        }
        let here = self.hold_lies_here();
        // Never what the quest has the player buy, nor what another one wants of the hold.
        let is_sold = |item: &&StowageItemDetail| {
            here && !need.matches_listing(&item.good, &item.label, false)
                && !self.is_kept_for_a_quest(item)
        };
        let rows = self.stowage_details.iter().filter(is_sold);
        let hold: Vec<_> = rows
            .filter_map(|item| {
                Some(SoldHere {
                    label: &item.label,
                    unit: &item.unit,
                    qty: item.qty,
                    mass_kg: item.total_mass_kg.unwrap_or(0),
                    bid: item.bid_here.as_ref()?,
                })
            })
            .collect();
        in_the_way(&self.quest_purchase()?, &hold)
    }

    /// The sections that the quest tracker goes by, while its quest has the player buy something at this port: what lies in
    /// the hold and sells here, and what the purchase costs: the first page of the board, and the bulletin for the rest.
    #[must_use]
    pub fn quest_shows(&self) -> Vec<PortSections> {
        let need = self.effective_quest_trade_need();
        let buys = need.is_some_and(|need| self.buys_here(&need));
        let is_at_port = self.current_port_slug().is_some() && !self.settled_pad;
        // A run waits for its ship, and the server says when she comes.
        let waits = self.ship_wait_words().is_some();
        let is_short = !self.stowage_loaded || self.quest_purchase().is_some();
        if is_at_port && (waits || (buys && is_short)) {
            let sections = &["listings", "market_bulletins", "ship"];
            vec![PortSections::new(PORT_TRADE_FEED, sections)]
        } else {
            Vec::new()
        }
    }
}

#[cfg(test)]
mod tests;
