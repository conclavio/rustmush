//! **The words for a hold that is full** (plan PT7): what sells here, why a purchase cannot work, and what stands in
//! the way of the purchase that a quest asks for.
//!
//! The web's twin is `web/src/lib/tacsim/fullHold.ts`, and `fixtures/full_hold_words.json` there holds both to the same
//! words.

use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;

/// What the clients say while the goods of a quest are aboard and the server has not recorded their purchase.
pub const NOT_RECORDED: &str = "The purchase is not recorded yet. Goods that you bought before you accepted the quest do not count.";

/// The same for a quest that has no step for the purchase: the server counts it, and does not say so.
pub const BOUGHT_BEFORE: &str = "Goods that you bought before you accepted the quest do not count.";

/// The best bid of this port that the player may sell a good of the hold into (`bid_here`).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct BidHere {
    pub listing: i64,
    /// What the bid still takes.
    pub qty: i64,
    pub unit_price_minor: i64,
    pub price_text: String,
    /// Why a sale into it is refused now, or `None`.
    pub blocked: Option<String>,
    /// Whether that ends by itself.
    pub waits: bool,
    /// A person buys here, so a sale counts for no quest (`party`).
    pub by_person: bool,
}

/// Whether a person posted this row, or this bid. The server counts trades with an organization alone for a quest, and
/// an older one does not say who it was.
#[must_use]
pub fn is_of_a_person(row: &Value) -> bool {
    row["party"] == "person"
}

impl BidHere {
    #[must_use]
    pub fn decode(raw: &Value) -> Option<Self> {
        let number = |key: &str| raw[key].as_i64().filter(|&n| n > 0);
        Some(Self {
            listing: number("listing")?,
            qty: number("qty")?,
            unit_price_minor: number("unit_price_minor").unwrap_or(0),
            price_text: raw["price_text"].as_str().map(sanitize).unwrap_or_default(),
            blocked: (raw["can_sell"] == false)
                .then(|| raw["sell_blocked_text"].as_str().map(sanitize))
                .map(|why| why.unwrap_or_else(|| "It cannot be sold now.".to_owned())),
            waits: raw["sell_waits"] == true,
            by_person: is_of_a_person(raw),
        })
    }
}

/// The name of a unit, for one of it: `crew-day`.
fn unit_name(unit: &str) -> String {
    unit.replace('_', "-")
}

/// `51 t` or `117 crew-days`; a good that is counted by itself is `3`.
#[must_use]
pub fn amount(qty: i64, unit: &str) -> String {
    if unit == "each" {
        return qty.to_string();
    }
    let name = unit_name(unit);
    let ending = match name.as_str() {
        _ if qty == 1 => "",
        "crew-day" | "case" | "canister" | "round" => "s",
        "box" => "es",
        _ => "",
    };
    format!("{qty} {name}{ending}")
}

fn short_by(minor: i64) -> String {
    let digits = (minor / 100).to_string();
    let mut whole = String::new();
    for (at, digit) in digits.chars().enumerate() {
        if at > 0 && (digits.len() - at).is_multiple_of(3) {
            whole.push(',');
        }
        whole.push(digit);
    }
    match minor % 100 {
        0 => format!("Short {whole} cr"),
        cents => format!("Short {whole}.{cents:02} cr"),
    }
}

/// `70.00cr/t` or `300.00cr each`.
fn rate(price_text: &str, unit: &str) -> String {
    match unit {
        "each" => format!("{price_text} each"),
        unit => format!("{price_text}/{}", unit_name(unit)),
    }
}

/// `Sells here: 70.00cr/t`.
#[must_use]
pub fn sells_here(price_text: &str, unit: &str) -> String {
    format!("Sells here: {}", rate(price_text, unit))
}

/// What a purchase takes, and what there is for it. `None` is what nobody has said, and that holds up nothing.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Purchase {
    pub qty: i64,
    pub unit: String,
    /// How many units still fit.
    pub room: Option<i64>,
    pub price_minor: Option<i64>,
    pub credits_minor: Option<i64>,
}

impl Purchase {
    fn shortfall(&self) -> Option<i64> {
        let cost = self.qty.saturating_mul(self.price_minor?);
        Some(cost.saturating_sub(self.credits_minor?)).filter(|&short| short > 0)
    }

    fn lacks_room(&self) -> Option<i64> {
        self.room.filter(|&room| self.qty > room)
    }

    /// Why it cannot work, or `None`.
    #[must_use]
    pub fn block(&self) -> Option<String> {
        let room = self.lacks_room();
        room.map(|room| format!("Room for {}", amount(room, &self.unit)))
            .or_else(|| self.shortfall().map(short_by))
    }

    /// The most that can be bought now, no more than the purchase asks for.
    #[must_use]
    pub fn possible(&self) -> i64 {
        let paid = self
            .price_minor
            .filter(|&price| price > 0)
            .zip(self.credits_minor)
            .map_or(self.qty, |(price, credits)| credits.max(0) / price);
        self.qty.min(self.room.unwrap_or(self.qty)).min(paid).max(0)
    }
}

/// A row of the hold with its bid here, as far as these words go.
pub struct SoldHere<'a> {
    pub label: &'a str,
    pub unit: &'a str,
    pub qty: i64,
    pub mass_kg: i64,
    pub bid: &'a BidHere,
}

/// What stands in the way of `buy`, which is what a quest still needs, or `None`.
#[must_use]
pub fn in_the_way(buy: &Purchase, hold: &[SoldHere<'_>]) -> Option<String> {
    if buy.qty <= 0 {
        return None;
    }
    let mut said = Vec::new();
    if let Some(room) = buy.lacks_room() {
        let (more, free) = (amount(buy.qty, &buy.unit), amount(room, &buy.unit));
        said.push(format!("No room: {more} more to buy, {free} free."));
    }
    said.extend(buy.shortfall().map(|short| format!("{}.", short_by(short))));
    if said.is_empty() {
        return None;
    }
    // The first of those that weigh the same, as on the web.
    let heaviest = hold.iter().rev().max_by_key(|row| row.mass_kg);
    said.extend(heaviest.map(|row| {
        // A good without the note behind its name: `metal ore` of `metal ore, run-of-mine`.
        let name = row.label.split(',').next().unwrap_or(row.label).trim();
        let sold = amount(row.qty.min(row.bid.qty), row.unit);
        let rate = rate(&row.bid.price_text, row.unit);
        format!("Sell {sold} of {name} here first ({rate}).")
    }));
    Some(said.join(" "))
}

#[cfg(test)]
mod tests {
    use super::super::recorded_server::sample;
    use super::*;

    #[test]
    fn a_full_hold_reads_the_same_as_on_the_web() {
        let words = sample("../full_hold_words.json");
        let cases = |kind: &str| words[kind].as_array().expect("cases").clone();
        let text = |case: &Value, key: &str| case[key].as_str().expect("text").to_owned();
        assert_eq!(NOT_RECORDED, text(&words, "not_recorded"));
        assert_eq!(BOUGHT_BEFORE, text(&words, "bought_before"));
        for case in cases("amounts") {
            let qty = case["qty"].as_i64().expect("qty");
            assert_eq!(amount(qty, &text(&case, "unit")), text(&case, "says"));
        }
        for case in cases("sells_here") {
            let said = sells_here(&text(&case, "price_text"), &text(&case, "unit"));
            assert_eq!(said, text(&case, "says"));
        }
        let buy = |case: &Value, qty: &str| Purchase {
            qty: case[qty].as_i64().expect("qty"),
            unit: text(case, "unit"),
            room: case["room"].as_i64(),
            price_minor: case["price_minor"].as_i64(),
            credits_minor: case["credits_minor"].as_i64(),
        };
        for case in cases("buys") {
            let said = buy(&case, "qty").block();
            assert_eq!(said.as_deref(), case["says"].as_str(), "{}", case["name"]);
        }
        for case in cases("in_the_way") {
            let rows = case["hold"].as_array().expect("hold");
            let bids: Vec<_> = rows
                .iter()
                .filter(|row| row["bid_here"].is_object())
                .map(|row| {
                    let bid = &row["bid_here"];
                    let bid = BidHere {
                        listing: 1,
                        qty: bid["qty"].as_i64().expect("qty"),
                        unit_price_minor: 0,
                        price_text: text(bid, "price_text"),
                        ..BidHere::default()
                    };
                    (row, bid)
                })
                .collect();
            let hold: Vec<_> = bids
                .iter()
                .map(|(row, bid)| SoldHere {
                    label: row["label"].as_str().expect("label"),
                    unit: row["unit"].as_str().expect("unit"),
                    qty: row["qty"].as_i64().expect("qty"),
                    mass_kg: row["mass_kg"].as_i64().expect("mass"),
                    bid,
                })
                .collect();
            let said = in_the_way(&buy(&case, "more"), &hold);
            assert_eq!(said.as_deref(), case["says"].as_str(), "{}", case["name"]);
        }
    }
}
