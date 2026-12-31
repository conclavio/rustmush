//! **The shops of a port on the Trade tab** (plan PT12): each deals in some of the goods, and the board shows the rows
//! of one of them, or of the whole port. The tab holds the whole board either way, for the quests and the fuel of a
//! voyage read it, and the rows of the shop stand first in it.
//!
//! The server says the shops with the listings (`shops`, and `shop` of each row). Without them the board is that of
//! the whole port.

use super::*;

/// A shop, as `port.trade` says it.
#[derive(Clone, Debug, PartialEq, Eq)]
pub(super) struct Shop {
    pub(super) id: String,
    pub(super) name: String,
    keeper_id: String,
    keeper_name: String,
    /// The entry and the name of each room. The first is the keeper's.
    rooms: Vec<(String, String)>,
    /// Its list stands apart: of its bids the whole port has only those for what lies in the hold.
    own_list: bool,
}

impl Shop {
    fn decode(raw: &Value) -> Option<Self> {
        let text = |raw: &Value, key: &str| raw[key].as_str().map(sanitize).unwrap_or_default();
        let rooms = raw["rooms"].as_array().into_iter().flatten();
        Some(Self {
            id: Some(text(raw, "id")).filter(|id| !id.is_empty())?,
            name: text(raw, "name"),
            keeper_id: text(raw, "keeper_id"),
            keeper_name: text(raw, "keeper_name"),
            rooms: rooms
                .map(|room| (text(room, "room_entry"), text(room, "room_name")))
                .collect(),
            own_list: raw["own_list"] == true,
        })
    }

    /// `Ice and fuel, Exchange Hall`.
    fn place(&self) -> String {
        match self.rooms.first() {
            Some((_, room)) if !room.is_empty() => format!("{}, {room}", self.name),
            _ => self.name.clone(),
        }
    }
}

impl PortWalkState {
    pub(super) fn decode_shops(&mut self, raw: Option<&Value>) {
        let shops = raw.and_then(Value::as_array).into_iter().flatten();
        self.shops = shops.take(16).filter_map(Shop::decode).collect();
        if self.shop_named(self.shop.as_deref()).is_none() {
            self.shop = None;
        }
    }

    fn shop_named(&self, id: Option<&str>) -> Option<&Shop> {
        self.shops.iter().find(|shop| Some(shop.id.as_str()) == id)
    }

    /// Whether the open shop deals in a row of the board. For a bid see [`Self::is_shown_bid`].
    pub(super) fn is_shown(&self, shop: Option<&String>) -> bool {
        self.shop.is_none() || self.shop.as_ref() == shop
    }

    /// Whether the board shows this bid as a row: of a shop whose list stands apart, the whole port shows only the
    /// bids for what lies in the hold.
    pub(super) fn is_shown_bid(&self, bid: &BidRow) -> bool {
        let is_folded = self.shop.is_none()
            && self
                .shop_named(bid.shop.as_deref())
                .is_some_and(|shop| shop.own_list)
            && !self.cargo_lots.iter().any(|lot| lot.good_id == bid.good_id);
        self.is_shown(bid.shop.as_ref()) && !is_folded
    }

    /// The shops with bids that the whole port does not show, each with how many. A row stands for them, behind the
    /// bids.
    pub(super) fn folded_shops(&self) -> Vec<(&Shop, usize)> {
        let count = |shop: &Shop| {
            let theirs = |bid: &&BidRow| bid.shop.as_ref() == Some(&shop.id);
            let folded = self.bids.iter().filter(theirs);
            folded.filter(|bid| !self.is_shown_bid(bid)).count()
        };
        let shops = self.shops.iter().filter(|_| self.shop.is_none());
        shops
            .map(|shop| (shop, count(shop)))
            .filter(|(_, count)| *count > 0)
            .collect()
    }

    /// The shop of the row that stands for its bids, when the cursor is on one.
    pub(super) fn picked_fold(&self) -> Option<String> {
        let at = self.cursor_row.checked_sub(self.shown_bids().len())?;
        let folded = (self.trade_subtab == 1).then(|| self.folded_shops())?;
        folded.get(at).map(|(shop, _)| shop.id.clone())
    }

    /// `Minerals and finds: 22 bids at the Registry & Co-op Desk  (Enter: open)`, or `20 more bids` with some shown.
    pub(super) fn fold_line(&self, shop: &Shop, count: usize) -> String {
        let is_more = self
            .shown_bids()
            .iter()
            .any(|bid| bid.shop.as_ref() == Some(&shop.id));
        let more = if is_more { " more" } else { "" };
        let unread = self.trade_next_after.is_some();
        let plus = if unread { "+" } else { "" };
        let bids = if count == 1 && !unread { "bid" } else { "bids" };
        let place = match shop.rooms.first() {
            Some((_, room)) if !room.is_empty() => format!(" at the {room}"),
            _ => String::new(),
        };
        format!(
            "{}: {count}{plus}{more} {bids}{place}  (Enter: open)",
            shop.name
        )
    }

    /// The asks of the open shop, which stand first among all: see [`Self::sort_trade_listings`].
    pub(super) fn shown_asks(&self) -> &[AskRow] {
        let shown = |ask: &AskRow| self.is_shown(ask.shop.as_ref());
        &self.asks[..self.asks.partition_point(shown)]
    }

    pub(super) fn shown_bids(&self) -> &[BidRow] {
        let shown = |bid: &BidRow| self.is_shown_bid(bid);
        &self.bids[..self.bids.partition_point(shown)]
    }

    /// Shows this shop, or the whole port. The cursor stays on its listing if that is still there.
    pub(super) fn set_shop(&mut self, shop: Option<String>) {
        if self.shop == shop {
            return;
        }
        let picked = self.picked_listing();
        self.shop = shop;
        // The order of the board, which the shop before has changed: the newest listing first.
        self.asks
            .sort_by_key(|ask| std::cmp::Reverse(ask.listing_id));
        self.bids
            .sort_by_key(|bid| std::cmp::Reverse(bid.listing_id));
        self.sort_trade_listings(picked);
        if self.cursor_row >= self.trade_row_count() {
            self.cursor_row = 0;
        }
        // The rows that count toward the reading limit are now others.
        if self.board_open() && self.trade_page.is_none() && self.reads_on() {
            self.trade_page = self.trade_next_after;
        }
    }

    /// Opens a shop at its desk or its keeper, on the bids where it sells nothing.
    pub(super) fn open_shop(&mut self, shop: String) {
        self.shop_due = false;
        self.set_shop(Some(shop));
        self.show_a_side_with_rows();
        self.show_quest_bid();
    }

    fn show_a_side_with_rows(&mut self) {
        if self.shop.is_some() {
            let only_bids = self.shown_asks().is_empty() && !self.shown_bids().is_empty();
            self.trade_subtab = usize::from(only_bids);
            self.cursor_row = 0;
        }
    }

    /// The shop that the Trade tab opens on when nobody named one: that of the quest's good if it is traded here, else
    /// the one whose own room this is, else the whole port. While the board is still read, this waits for the quest's
    /// good, as long as the player presses no key.
    pub(super) fn show_first_shop(&mut self) {
        self.shop_due = self.shops.is_empty() || (self.quest_shop().is_none() && self.reads_on());
        // A hold that must be empty can hold the goods of any shop.
        let clears_hold = self
            .quest_refit_hold_readiness()
            .is_some_and(|refit| !refit.ready);
        let key = &self.active_location_key;
        let mut own = self
            .shops
            .iter()
            .filter(|shop| shop.rooms.first().is_some_and(|(room, _)| room == key));
        let of_room = own.next().filter(|_| own.next().is_none());
        let of_room = of_room.map(|shop| shop.id.clone());
        let first = self.quest_shop().cloned().or(of_room);
        let first = first.filter(|_| !clears_hold);
        if first != self.shop {
            self.set_shop(first);
            self.show_a_side_with_rows();
        }
    }

    /// The row of the board with what the tracked quest trades here: its name and its shop.
    fn quest_row(&self) -> Option<(&str, &String)> {
        let need = self.effective_quest_trade_need()?;
        if self.quest_trade_ready_to_sail_dest().is_some() {
            return None;
        }
        let is_sold_here = !self.sells_elsewhere(&need);
        let asks = self
            .asks
            .iter()
            .filter(|ask| need.matches_listing(&ask.good_id, &ask.good_name, false))
            .map(|ask| (&ask.good_name, &ask.shop));
        let bids = self
            .bids
            .iter()
            .filter(|bid| is_sold_here && need.matches_listing(&bid.good_id, &bid.good_name, true))
            .map(|bid| (&bid.good_name, &bid.shop));
        asks.chain(bids)
            .find_map(|(name, shop)| Some((name.as_str(), shop.as_ref()?)))
    }

    pub(super) fn quest_shop(&self) -> Option<&String> {
        self.quest_row().map(|(_, shop)| shop)
    }

    /// Puts the cursor on a row of the whole board, and opens its shop when another one is open.
    pub(super) fn show_row(&mut self, tab: usize, at: usize) {
        let row = match tab {
            0 => self
                .asks
                .get(at)
                .map(|ask| (ask.listing_id, &ask.shop, self.is_shown(ask.shop.as_ref()))),
            _ => self
                .bids
                .get(at)
                .map(|bid| (bid.listing_id, &bid.shop, self.is_shown_bid(bid))),
        };
        let Some((id, shop, is_shown)) = row.map(|(id, shop, shown)| (id, shop.clone(), shown))
        else {
            return;
        };
        self.trade_subtab = tab;
        if !is_shown {
            self.set_shop(shop);
        }
        let at = match tab {
            0 => self.asks.iter().position(|ask| ask.listing_id == id),
            _ => self.bids.iter().position(|bid| bid.listing_id == id),
        };
        self.cursor_row = at.unwrap_or(0);
    }

    /// The key that switches between a shop and the whole port. From there it opens the shop of the picked row.
    pub(super) fn switch_shop(&mut self) {
        let next = self.shop.is_none().then(|| self.picked_shop()).flatten();
        self.set_shop(next);
    }

    fn picked_shop(&self) -> Option<String> {
        match self.trade_subtab {
            0 => self.asks.get(self.cursor_row)?.shop.clone(),
            1 => match self.shown_bids().get(self.cursor_row) {
                Some(bid) => bid.shop.clone(),
                None => self.picked_fold(),
            },
            _ => None,
        }
    }

    /// The shops with a counter in this room, each with the words of its desk.
    pub(super) fn shop_desks(&self) -> Vec<(String, String)> {
        let key = &self.active_location_key;
        let here = |shop: &&Shop| shop.rooms.iter().any(|(room, _)| room == key);
        let here = self.shops.iter().filter(|_| !self.aboard_ship).filter(here);
        here.map(|shop| (shop.id.clone(), self.shop_label(&shop.id)))
            .collect()
    }

    pub(super) fn shop_label(&self, id: &str) -> String {
        let mark = match self.quest_shop() {
            Some(shop) if shop == id => "[Q] ",
            _ => "",
        };
        let name = self
            .shop_named(Some(id))
            .map_or(id, |shop| shop.name.as_str());
        format!("{mark}Shop: {name}")
    }

    /// The shops of the person that the player talks to, first the one with the quest's good.
    pub(super) fn keepers_shops(&self) -> Vec<&Shop> {
        let person = self
            .actors
            .iter()
            .find(|actor| actor.npc && actor.name == self.selected_npc_name);
        let keeps = |shop: &&Shop| person.is_some_and(|person| person.id == shop.keeper_id);
        let mut shops: Vec<_> = self.shops.iter().filter(keeps).collect();
        let quest = self.quest_shop();
        shops.sort_by_key(|shop| quest != Some(&shop.id));
        shops
    }

    /// Behind a row of the whole port: its shop and where that is.
    pub(super) fn shop_of_row(&self, shop: Option<&str>) -> String {
        self.shop_named(shop)
            .filter(|_| self.shop.is_none())
            .map_or_else(String::new, |shop| format!("  {}", shop.place()))
    }

    /// Which shop the board shows and what the key leads to, and where the quest's good is when that is another shop.
    pub(super) fn shop_lines(&self, width: usize) -> Vec<Line<'static>> {
        if self.shops.is_empty() || self.trade_subtab > 1 {
            return Vec::new();
        }
        let bold = Style::new().add_modifier(Modifier::BOLD);
        let (shown, leads_to) = match self.shop_named(self.shop.as_deref()) {
            Some(shop) if shop.keeper_name.is_empty() => (shop.name.clone(), Some("whole port")),
            Some(shop) => {
                let kept = format!("{} ({})", shop.name, shop.keeper_name);
                (kept, Some("whole port"))
            }
            None => {
                let picked = self.shop_named(self.picked_shop().as_deref());
                (
                    "Whole port".to_owned(),
                    picked.map(|shop| shop.name.as_str()),
                )
            }
        };
        let key = leads_to.map_or_else(String::new, |to| format!("  (o: {to})"));
        let title = format!("{}{key}", shown.to_uppercase());
        let mut lines = vec![Line::styled(truncate_str(&title, width), bold)];
        if let Some((good, shop)) = self.quest_row()
            && !self.is_shown(Some(shop))
            && let Some(shop) = self.shop_named(Some(shop))
        {
            // A good without the note behind its name.
            let good = good.split(',').next().unwrap_or(good).trim();
            let said = format!("Your quest's {good} is at {}. (g: go there)", shop.place());
            let said = Span::styled(said, bold.fg(Color::LightYellow));
            lines.extend(wrap_spans(&[said], width).into_iter().map(Line::from));
        }
        lines
    }

    /// What stands in place of the rows when there are none.
    pub(super) fn empty_board(&self) -> String {
        let is_buying = self.trade_subtab == 0;
        match self.shop_named(self.shop.as_deref()) {
            // A page that is not read yet can have rows of this shop.
            Some(_) if self.trade_next_after.is_some() => "Reading the board...".to_owned(),
            Some(shop) => {
                let does = if is_buying { "sells" } else { "buys" };
                format!("{} {does} nothing here now.", shop.name)
            }
            None => {
                let rows = if is_buying { "asks" } else { "bids" };
                format!("No {rows} loaded (press r at a port exchange).")
            }
        }
    }
}

#[cfg(test)]
mod tests;
