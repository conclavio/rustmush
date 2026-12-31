//! **Corridor Economy, Port Locker, Arbitrage, Sailing, Transit & Quarry Helpers**
//! (Waves B–M, LU & LV parity for the SSH Kitty & ANSI TUI client).
//!
//! Pure, deterministic decoders and calculators over `port.trade` v2 keyframes
//! (`market_bulletins`, `locker`, enriched `ship.stowage` with acquisition cost
//! basis and `supplies`, `ship.voyage`), and
//! `site.map` / `body.ground` quarry telemetry.

use std::collections::HashMap;

use ratatui::buffer::Buffer;
use ratatui::layout::Rect;
use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;
use super::full_hold::BidHere;

/// Quick filter chips for the Exchange Trade drawer (Wave LU).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum TradeFilterKind {
    #[default]
    All,
    InHold,
    Profitable,
}

impl TradeFilterKind {
    #[must_use]
    pub const fn cycle(self) -> Self {
        match self {
            Self::All => Self::InHold,
            Self::InHold => Self::Profitable,
            Self::Profitable => Self::All,
        }
    }

    #[must_use]
    pub const fn label(self) -> &'static str {
        match self {
            Self::All => "All",
            Self::InHold => "In Hold",
            Self::Profitable => "Profitable",
        }
    }
}

/// Inventory category filter for the Cargo Hold & Port Locker drawer (Waves C, H).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum InventoryCategoryFilter {
    #[default]
    All,
    Trade,
    Ore,
    Supplies,
}

impl InventoryCategoryFilter {
    #[must_use]
    pub const fn cycle(self) -> Self {
        match self {
            Self::All => Self::Trade,
            Self::Trade => Self::Ore,
            Self::Ore => Self::Supplies,
            Self::Supplies => Self::All,
        }
    }

    #[must_use]
    pub const fn label(self) -> &'static str {
        match self {
            Self::All => "All",
            Self::Trade => "Trade",
            Self::Ore => "Ore",
            Self::Supplies => "Supplies",
        }
    }

    #[must_use]
    pub fn matches(self, item: &StowageItemDetail, is_supply: bool) -> bool {
        match self {
            Self::All => true,
            Self::Supplies => is_supply || item.category.eq_ignore_ascii_case("ship_supply"),
            Self::Ore => !is_supply && is_ore_good(&item.good, &item.stowage),
            Self::Trade => !is_supply && !is_ore_good(&item.good, &item.stowage),
        }
    }
}

/// True ONLY when `good` / `stowage` represents raw mined ore (never `"core"` parts, B-145).
#[must_use]
pub fn is_ore_good(good: &str, stowage: &str) -> bool {
    if stowage.eq_ignore_ascii_case("stow.ore") {
        return true;
    }
    let norm = normalize_good_code(good);
    norm == "ore" || norm.ends_with("_ore") || norm.ends_with("-ore")
}

/// True when `good` is eligible for `+ship/order` standing trade orders (B-64).
/// Server `port/orders.rs` (`orderable`) refuses the `part` and `kit` classes, which the feed does
/// not carry: their ids say it.
#[must_use]
pub fn is_standing_orderable_good(good: &str) -> bool {
    let norm = normalize_good_code(good);
    !norm.is_empty() && !norm.starts_with("tacsim.part.") && !norm.starts_with("tacsim.hull_kit.")
}
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct StowageItemDetail {
    pub good: String,
    pub label: String,
    pub category: String,
    pub unit: String,
    pub stowage: String,
    pub qty: i64,
    /// What one `@inv/move` can take: 0 for a part and for a sealed lot.
    pub movable_qty: i64,
    pub unit_mass_kg: i64,
    pub unit_volume_l: i64,
    pub total_mass_kg: Option<i64>,
    pub total_volume_l: i64,
    pub reference_minor: i64,
    pub note: String,
    pub avg_cost_minor: Option<i64>,
    pub avg_cost_text: Option<String>,
    pub total_cost_minor: Option<i64>,
    pub cost_source: String,
    /// How much of `qty` is sold and has not left the hold yet.
    pub handing_over_qty: i64,
    /// The best bid of this port for it that the player may sell into.
    pub bid_here: Option<BidHere>,
}

impl StowageItemDetail {
    /// What one unit cost its owner: 0 when they mined it, `None` when the server does not know.
    /// An unknown cost gives no profit.
    #[must_use]
    pub fn unit_cost_minor(&self) -> Option<i64> {
        match self.cost_source.as_str() {
            "mined" => Some(0),
            "unknown" => None,
            _ => self.avg_cost_minor,
        }
    }

    /// Decode one item object from `ship.stowage.items`, `ship.stowage.supplies`, or `locker.items`.
    #[must_use]
    pub fn decode(v: &Value) -> Option<Self> {
        let obj = v.as_object()?;
        let good = obj
            .get("good")
            .or_else(|| obj.get("good_id"))
            .and_then(Value::as_str)
            .map(sanitize)
            .unwrap_or_default();
        if good.is_empty() {
            return None;
        }
        let label = obj
            .get("label")
            .or_else(|| obj.get("name"))
            .and_then(Value::as_str)
            .map(sanitize)
            .filter(|s| !s.is_empty())
            .unwrap_or_else(|| good.clone());
        let qty = obj
            .get("qty")
            .or_else(|| obj.get("quantity"))
            .and_then(Value::as_i64)
            .unwrap_or(0);
        if qty <= 0 {
            return None;
        }
        Some(Self {
            good,
            label,
            category: obj
                .get("category")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_else(|| "trade".to_string()),
            unit: obj
                .get("unit")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_else(|| "t".to_string()),
            stowage: obj
                .get("stowage")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_else(|| "stow.bulk".to_string()),
            qty,
            movable_qty: obj.get("movable_qty").and_then(Value::as_i64).unwrap_or(0),
            unit_mass_kg: obj.get("unit_mass_kg").and_then(Value::as_i64).unwrap_or(0),
            unit_volume_l: obj
                .get("unit_volume_l")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            total_mass_kg: obj.get("total_mass_kg").and_then(Value::as_i64),
            total_volume_l: obj
                .get("total_volume_l")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            reference_minor: obj
                .get("reference_minor")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            note: obj
                .get("note")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            avg_cost_minor: obj.get("avg_cost_minor").and_then(Value::as_i64),
            avg_cost_text: obj
                .get("avg_cost_text")
                .and_then(Value::as_str)
                .map(sanitize),
            total_cost_minor: obj.get("total_cost_minor").and_then(Value::as_i64),
            cost_source: obj
                .get("cost_source")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_else(|| "unknown".to_string()),
            handing_over_qty: obj
                .get("handing_over_qty")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            bid_here: obj.get("bid_here").and_then(BidHere::decode),
        })
    }
}

/// What is shown when `port.trade` has no locker at a port. The server sends one there, open or not,
/// unless the goods in it do not read (B-432).
pub const LOCKER_UNREAD: &str = "Your port locker cannot be read right now.";

/// Decoded `port.trade.locker` snapshot (Wave H).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct LockerState {
    pub open: bool,
    pub venue: String,
    pub vault_id: Option<u64>,
    pub mass_kg: Option<i64>,
    pub mass_limit_kg: Option<i64>,

    pub rate_text: String,
    pub arrears_minor: Option<i64>,
    pub arrears_text: String,
    pub items: Vec<StowageItemDetail>,
}

impl LockerState {
    #[must_use]
    pub fn decode(v: &Value) -> Option<Self> {
        let obj = v.as_object()?;
        let items = obj
            .get("items")
            .and_then(Value::as_array)
            .map(|arr| {
                arr.iter()
                    .take(64)
                    .filter_map(StowageItemDetail::decode)
                    .collect()
            })
            .unwrap_or_default();
        Some(Self {
            open: obj.get("open").and_then(Value::as_bool)?,
            venue: obj
                .get("venue")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            vault_id: obj.get("vault_id").and_then(Value::as_u64),
            mass_kg: obj.get("mass_kg").and_then(Value::as_i64),
            mass_limit_kg: obj.get("mass_limit_kg").and_then(Value::as_i64),

            rate_text: obj
                .get("rate_text")
                .and_then(Value::as_str)
                .map_or_else(|| "--".to_owned(), sanitize),
            arrears_minor: obj.get("arrears_minor").and_then(Value::as_i64),
            arrears_text: obj
                .get("arrears_text")
                .and_then(Value::as_str)
                .map_or_else(|| "--".to_owned(), sanitize),
            items,
        })
    }
}

/// One port quote entry inside `port.trade.market_bulletins.by_good[good]`.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct BulletinQuoteRow {
    pub venue: String,
    pub port_id: String,
    pub port_name: String,
    pub best_bid_minor: Option<i64>,
    pub best_bid_text: Option<String>,
    /// Units wanted at `best_bid_minor`, not at every price.
    pub bid_qty: i64,
    pub best_ask_minor: Option<i64>,
    pub best_ask_text: Option<String>,
    /// Units on offer at `best_ask_minor`, not at every price.
    pub ask_qty: i64,
    pub is_current_port: bool,
}

/// Decoded daily corridor market bulletin board (Wave G).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct MarketBulletinState {
    pub published_ic_day: i64,
    pub age_ic_hours: Option<i64>,
    pub by_good: HashMap<String, Vec<BulletinQuoteRow>>,
}

impl MarketBulletinState {
    #[must_use]
    pub fn decode(v: &Value) -> Option<Self> {
        let obj = v.as_object()?;
        let mut by_good = HashMap::new();
        if let Some(map) = obj.get("by_good").and_then(Value::as_object) {
            for (good, rows_val) in map {
                let Some(arr) = rows_val.as_array() else {
                    continue;
                };
                let mut rows = Vec::new();
                for q in arr.iter().take(16) {
                    let Some(qobj) = q.as_object() else {
                        continue;
                    };
                    rows.push(BulletinQuoteRow {
                        venue: qobj
                            .get("venue")
                            .and_then(Value::as_str)
                            .map(sanitize)
                            .unwrap_or_default(),
                        port_id: qobj
                            .get("port_id")
                            .and_then(Value::as_str)
                            .map(sanitize)
                            .unwrap_or_default(),
                        port_name: qobj
                            .get("port_name")
                            .and_then(Value::as_str)
                            .map(sanitize)
                            .unwrap_or_default(),
                        best_bid_minor: qobj.get("best_bid_minor").and_then(Value::as_i64),
                        best_bid_text: qobj
                            .get("best_bid_text")
                            .and_then(Value::as_str)
                            .map(sanitize),
                        bid_qty: qobj
                            .get("best_bid_qty")
                            .and_then(Value::as_i64)
                            .unwrap_or(0),
                        best_ask_minor: qobj.get("best_ask_minor").and_then(Value::as_i64),
                        best_ask_text: qobj
                            .get("best_ask_text")
                            .and_then(Value::as_str)
                            .map(sanitize),
                        ask_qty: qobj
                            .get("best_ask_qty")
                            .and_then(Value::as_i64)
                            .unwrap_or(0),
                        is_current_port: qobj
                            .get("is_current_port")
                            .and_then(Value::as_bool)
                            .unwrap_or(false),
                    });
                }
                by_good.insert(normalize_good_code(good), rows);
            }
        }
        Some(Self {
            published_ic_day: obj
                .get("published_ic_day")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            age_ic_hours: obj.get("age_ic_hours").and_then(Value::as_i64),
            by_good,
        })
    }

    /// Look up bulletin quotes for `good_id` (stripping any `tacsim:` prefix).
    #[must_use]
    pub fn quotes_for(&self, good_id: &str) -> &[BulletinQuoteRow] {
        self.by_good
            .get(&normalize_good_code(good_id))
            .map_or(&[], Vec::as_slice)
    }
}

/// `ship.voyage` of `port.trade`. [`ShipPlace`](super::voyage_strip::ShipPlace) reads it for the player.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct VoyageTransitState {
    pub status: String,
    pub origin: Option<String>,
    pub destination: String,
    pub leg: u64,
    pub legs: u64,
    pub eta_ic_days: String,
    pub eta_real_seconds: Option<u64>,
    pub progress_permille: u32,
    /// Her clearance is filed and the passage cannot begin. `None` when the server did not say.
    pub is_held: Option<bool>,
    /// The whole passage in order, all legs together. Empty when she flies no plan of her own.
    pub phases: Vec<FlightPhase>,
}

/// A part of a passage: `burn`, `coast` or `brake`, until so long after the departure.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct FlightPhase {
    kind: String,
    until_ic_secs: i64,
}

impl FlightPhase {
    #[must_use]
    pub fn list(phases: &Value) -> Vec<FlightPhase> {
        let rows = phases.as_array().into_iter().flatten();
        let read = |row: &Value| {
            let kind = row["kind"].as_str()?;
            Some(FlightPhase {
                kind: ["burn", "coast", "brake"]
                    .contains(&kind)
                    .then(|| kind.to_owned())?,
                until_ic_secs: row["until_ic_secs"].as_i64()?,
            })
        };
        rows.filter_map(read).collect()
    }
}

/// Where each phase but the last ends, in thousandths of the passage.
#[must_use]
pub fn phase_ends(phases: &[FlightPhase]) -> Vec<i64> {
    let Some((last, before)) = phases.split_last() else {
        return Vec::new();
    };
    let ends = before.iter().map(|phase| phase.until_ic_secs);
    ends.map(|end| end.saturating_mul(1_000) / last.until_ic_secs.max(1))
        .collect()
}

/// What she does now and what comes next, or `None` when nobody sent her phases. `fixtures/passage.json` has the same
/// words for all three clients.
#[must_use]
pub fn flight_words(phases: &[FlightPhase], progress_permille: u32, rate: i64) -> Option<String> {
    let last = phases.last()?;
    let at = i64::from(progress_permille).saturating_mul(last.until_ic_secs);
    let left = |phase: &FlightPhase| phase.until_ic_secs.saturating_mul(1_000) - at;
    let index = phases.iter().position(|phase| left(phase) > 0);
    let index = index.unwrap_or(phases.len() - 1);
    let phase = &phases[index];
    let minutes = (left(phase) / (60_000 * rate)).max(1);
    let time = match (minutes / 60, minutes % 60) {
        (0, minutes) => format!("{minutes}m"),
        (hours, minutes) => format!("{hours}h {minutes:02}m"),
    };
    let coasts_next = phases
        .get(index + 1)
        .is_some_and(|next| next.kind == "coast");
    Some(match phase.kind.as_str() {
        "brake" => "Brake".to_owned(),
        "coast" => format!("Coast, brakes in {time}"),
        _ if coasts_next => format!("Burn, drive off in {time}"),
        _ => format!("Burn, turns in {time}"),
    })
}

impl VoyageTransitState {
    #[must_use]
    pub fn decode(v: &Value) -> Option<Self> {
        let obj = v.as_object()?;
        let status = obj
            .get("status")
            .and_then(Value::as_str)
            .map(sanitize)
            .unwrap_or_default();
        if status.is_empty() {
            return None;
        }
        Some(Self {
            status,
            origin: obj.get("origin").and_then(Value::as_str).map(sanitize),
            destination: obj
                .get("destination")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            leg: obj.get("leg").and_then(Value::as_u64).unwrap_or(0),
            legs: obj.get("legs").and_then(Value::as_u64).unwrap_or(0),
            eta_ic_days: obj
                .get("eta_ic_days")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            eta_real_seconds: obj.get("eta_real_seconds").and_then(Value::as_u64),
            progress_permille: obj
                .get("progress_permille")
                .and_then(Value::as_u64)
                .and_then(|n| u32::try_from(n.min(1_000)).ok())
                .unwrap_or(0),
            is_held: obj.get("is_held").and_then(Value::as_bool),
            phases: FlightPhase::list(&v["phases"]),
        })
    }

    /// True while burning under way (`status == "under_way"`).
    #[must_use]
    pub fn is_under_way(&self) -> bool {
        self.status == "under_way"
    }
}

/// The phase of the burn at this much of a passage, when the feed has none.
#[must_use]
pub fn burn_phase_label(progress_permille: u32) -> &'static str {
    if progress_permille < 480 {
        "Accel Burn"
    } else if progress_permille <= 520 {
        "Turnover Flip"
    } else {
        "Braking Burn"
    }
}

/// Normalize a good code (`tacsim:metals` -> `metals`).
#[must_use]
pub fn normalize_good_code(raw: &str) -> String {
    let trimmed = raw.trim().to_ascii_lowercase();
    trimmed
        .strip_prefix("tacsim:")
        .unwrap_or(&trimmed)
        .replace(['-', ' '], "_")
}

/// Format minor credit units (`100` minor = `1.00cr`) compactly.
#[must_use]
pub fn format_minor_credits(minor: i64) -> String {
    let neg = minor < 0;
    let abs = minor.unsigned_abs();
    let whole = abs / 100;
    let cents = abs % 100;
    let sign = if neg { "-" } else { "" };
    if cents == 0 {
        format!("{sign}{whole}cr")
    } else {
        format!("{sign}{whole}.{cents:02}cr")
    }
}

/// Live Sell-Bid Profit/Loss preview against weighted-average cost basis (Wave LU).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct BidProfitLoss {
    pub profit_per_unit_minor: i64,
    pub total_profit_minor: i64,
    pub is_profitable: bool,
    pub is_loss: bool,
    pub badge_text: String,
}

/// Evaluate live Bid P/L for selling `sell_qty` units at `bid_price_minor` against a held item's cost basis.
#[must_use]
pub fn evaluate_bid_profit_loss(
    bid_price_minor: i64,
    sell_qty: i64,
    held_item: Option<&StowageItemDetail>,
) -> Option<BidProfitLoss> {
    let item = held_item?;
    let qty = sell_qty.max(1);
    if item.cost_source == "mined" {
        let total = bid_price_minor.saturating_mul(qty);
        return Some(BidProfitLoss {
            profit_per_unit_minor: bid_price_minor,
            total_profit_minor: total,
            is_profitable: total > 0,
            is_loss: false,
            badge_text: format!("Mined +{}", format_minor_credits(total)),
        });
    }
    let avg = item.unit_cost_minor()?;
    let delta_unit = bid_price_minor.saturating_sub(avg);
    let total = delta_unit.saturating_mul(qty);
    let badge_text = if delta_unit > 0 {
        format!("+{} profit", format_minor_credits(total))
    } else if delta_unit < 0 {
        format!("{} loss", format_minor_credits(total))
    } else {
        "Break-even".to_string()
    };
    Some(BidProfitLoss {
        profit_per_unit_minor: delta_unit,
        total_profit_minor: total,
        is_profitable: delta_unit > 0,
        is_loss: delta_unit < 0,
        badge_text,
    })
}

/// Exact Max-Sell clamp (`min(bid_wanted, held_qty)`, Wave LU).
#[must_use]
pub fn clamp_max_sell_qty(bid_wanted: i64, held_qty: i64) -> i64 {
    bid_wanted.max(0).min(held_qty.max(0))
}

/// Cross-port daily bulletin arbitrage opportunity (Wave G).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ArbitrageOpportunity {
    pub good: String,
    pub buy_port_id: String,
    pub buy_port_name: String,
    pub buy_minor: i64,
    pub sell_port_id: String,
    pub sell_port_name: String,
    pub sell_minor: i64,
    pub spread_minor: i64,
    pub spread_pct: i64,
    pub avail_qty: i64,
    /// Over the cost, before fuel.
    pub est_profit_minor: i64,
    /// How long a full hold flies there, by the clock of the game. None is unknown.
    pub flight_ic_secs: Option<i64>,
}

/// How long a ship with a full hold flies to each port, from the solar chart of one port.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct FullHoldFlights {
    /// The name of the port that the chart is of.
    from: String,
    /// By the venue word of the port, in seconds of the game's clock.
    ic_secs: HashMap<String, i64>,
}

impl FullHoldFlights {
    #[must_use]
    pub fn read(frame: &Value) -> Self {
        let chart = &frame["chart"];
        let routes = chart["routes"].as_array().into_iter().flatten();
        let to = |route: &Value| {
            let venue = route["venue"].as_str()?.to_ascii_lowercase();
            Some((venue, route["full"]["total_s"].as_i64()?))
        };
        Self {
            from: chart["vantage"]["port"]
                .as_str()
                .map(sanitize)
                .unwrap_or_default(),
            ic_secs: routes.filter_map(to).collect(),
        }
    }

    /// None when the chart is of another port, or has no such passage.
    #[must_use]
    pub fn between(&self, from_name: &str, to_venue: &str) -> Option<i64> {
        let to = self.ic_secs.get(&to_venue.to_ascii_lowercase());
        to.copied().filter(|_| self.from == from_name)
    }
}

/// The nearest first, and an unknown time last.
fn by_flight(flight: Option<i64>) -> (bool, Option<i64>) {
    (flight.is_none(), flight)
}

/// The profitable buy-here -> sell-remote routes of the daily bulletins (Wave G), for the `limit` goods with the best
/// price. The buyers of a good stand together, the nearest first: which one is worth the way is the captain's to say.
#[must_use]
pub fn compute_arbitrage_opportunities(
    bulletins: &MarketBulletinState,
    current_venue: Option<&str>,
    credits_minor: i64,
    flights: &FullHoldFlights,
    limit: usize,
) -> Vec<ArbitrageOpportunity> {
    let mut goods: Vec<Vec<ArbitrageOpportunity>> = Vec::new();
    for (good, quotes) in &bulletins.by_good {
        // B-64: exclude Part/Kit goods that `+ship/order` refuses.
        if !is_standing_orderable_good(good) {
            continue;
        }
        let local_ask = quotes.iter().find(|q| {
            q.best_ask_minor.is_some_and(|p| p > 0)
                && q.ask_qty > 0
                && (q.is_current_port
                    || current_venue.is_some_and(|cv| cv.eq_ignore_ascii_case(&q.venue)))
        });
        let Some(buy_q) = local_ask else {
            continue;
        };
        let Some(buy_minor) = buy_q.best_ask_minor else {
            continue;
        };
        let avail_at = |q: &BulletinQuoteRow| buy_q.ask_qty.min(q.bid_qty).max(1);
        let est_profit = |q: &BulletinQuoteRow| {
            let avail = avail_at(q);
            let afford = if credits_minor > 0 {
                (credits_minor / buy_minor.max(1)).clamp(1, avail)
            } else {
                avail.min(10)
            };
            let bid = q.best_bid_minor.unwrap_or(0);
            bid.saturating_sub(buy_minor).saturating_mul(afford)
        };
        let sells = |q: &&BulletinQuoteRow| {
            !q.venue.eq_ignore_ascii_case(&buy_q.venue)
                && q.best_bid_minor.is_some_and(|b| b > buy_minor)
                && q.bid_qty > 0
        };
        let row = |sell_q: &BulletinQuoteRow| {
            let sell_minor = sell_q.best_bid_minor.unwrap_or(0);
            let spread_minor = sell_minor.saturating_sub(buy_minor);
            ArbitrageOpportunity {
                good: good.clone(),
                buy_port_id: buy_q.port_id.clone(),
                buy_port_name: buy_q.port_name.clone(),
                buy_minor,
                sell_port_id: sell_q.port_id.clone(),
                sell_port_name: sell_q.port_name.clone(),
                sell_minor,
                spread_minor,
                spread_pct: (spread_minor.saturating_mul(100)) / buy_minor.max(1),
                avail_qty: avail_at(sell_q),
                est_profit_minor: est_profit(sell_q),
                flight_ic_secs: flights.between(&buy_q.port_name, &sell_q.venue),
            }
        };
        let mut rows: Vec<_> = quotes.iter().filter(sells).map(row).collect();
        rows.sort_by(|a, b| {
            by_flight(a.flight_ic_secs)
                .cmp(&by_flight(b.flight_ic_secs))
                .then_with(|| b.est_profit_minor.cmp(&a.est_profit_minor))
                .then_with(|| a.sell_port_id.cmp(&b.sell_port_id))
        });
        if !rows.is_empty() {
            goods.push(rows);
        }
    }
    // Review 53a B-041: a good goes by what its load earns, so that one high bid for a unit or two never puts it first.
    let price = |rows: &[ArbitrageOpportunity]| {
        let earns = rows
            .iter()
            .map(|row| (row.est_profit_minor, row.spread_minor));
        earns.max().map(|(est, spread)| (spread, est))
    };
    goods.sort_by(|a, b| {
        price(b)
            .cmp(&price(a))
            .then_with(|| a[0].good.cmp(&b[0].good))
    });
    goods.truncate(limit);
    goods.into_iter().flatten().collect()
}

/// Estimate total payout of currently stowed cargo at `dest_port` (Wave L / LV).
#[must_use]
pub fn estimate_hold_payout_at_port(
    hold_items: &[StowageItemDetail],
    bulletins: &MarketBulletinState,
    dest_port: &str,
) -> Option<i64> {
    if hold_items.is_empty() || dest_port.is_empty() {
        return None;
    }
    let needle = dest_port.trim().to_ascii_lowercase();
    let mut total = 0i64;
    let mut matched = false;
    for item in hold_items {
        let quotes = bulletins.quotes_for(&item.good);
        if let Some(q) = quotes.iter().find(|q| {
            q.port_id.eq_ignore_ascii_case(&needle)
                || q.venue.eq_ignore_ascii_case(&needle)
                || q.port_name.to_ascii_lowercase().contains(&needle)
        }) && let Some(bid) = q.best_bid_minor
            && bid > 0
            && q.bid_qty > 0
        {
            // B-80: cap sellable quantity by the port's available bid depth.
            let sellable = item.qty.max(0).min(q.bid_qty);
            if sellable > 0 {
                total = total.saturating_add(bid.saturating_mul(sellable));
                matched = true;
            }
        }
    }
    matched.then_some(total)
}

/// What the ore aboard brings at a port.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct OrePayout {
    pub port_name: String,
    pub minor: i64,
    /// How long a full hold flies there from `from_name`, by the clock of the game. None is unknown.
    pub flight_ic_secs: Option<i64>,
}

/// The ports that buy the ore aboard, by the daily bulletins (Wave LV), the nearest first.
#[must_use]
pub fn ore_payouts(
    hold_items: &[StowageItemDetail],
    bulletins: &MarketBulletinState,
    from_name: &str,
    flights: &FullHoldFlights,
) -> Vec<OrePayout> {
    let ore = hold_items
        .iter()
        .filter(|i| is_ore_good(&i.good, &i.stowage));
    let mut by_port: HashMap<String, OrePayout> = HashMap::new();
    for item in ore {
        for q in bulletins.quotes_for(&item.good) {
            // B-80: cap sellable ore by the port's available bid depth.
            let sellable = item.qty.max(0).min(q.bid_qty);
            let pays = q.best_bid_minor.unwrap_or(0).saturating_mul(sellable);
            if pays > 0 {
                let port = by_port
                    .entry(q.port_id.clone())
                    .or_insert_with(|| OrePayout {
                        port_name: q.port_name.clone(),
                        minor: 0,
                        flight_ic_secs: flights.between(from_name, &q.venue),
                    });
                port.minor = port.minor.saturating_add(pays);
            }
        }
    }
    let mut ports: Vec<OrePayout> = by_port.into_values().collect();
    ports.sort_by(|a, b| {
        by_flight(a.flight_ic_secs)
            .cmp(&by_flight(b.flight_ic_secs))
            .then_with(|| a.port_name.cmp(&b.port_name))
    });
    ports
}

/// Format an `@inv/move` command for Hold <-> Locker transfer (Wave H).
///
/// # Errors
/// Returns a concise reason when the hold is charter-locked or vault IDs are unavailable.
pub fn build_vault_transfer_command(
    from_vault: Option<u64>,
    to_vault: Option<u64>,
    good_id: &str,
    qty: i64,
    charter_locked: bool,
) -> Result<String, &'static str> {
    if charter_locked {
        return Err("Charter-locked hold cargo cannot be transferred to a locker.");
    }
    let (Some(from_id), Some(to_id)) = (from_vault, to_vault) else {
        return Err("Both ship hold and open port locker vaults are required.");
    };
    if from_id == 0 || to_id == 0 || from_id == to_id {
        return Err("Invalid source or destination vault.");
    }
    if qty <= 0 {
        return Err("Transfer quantity must be positive.");
    }
    let clean_good = normalize_good_code(good_id);
    if clean_good.is_empty() {
        return Err("Missing commodity code.");
    }
    Ok(format!("@inv/move {from_id}/{clean_good}:{qty}={to_id}"))
}

/// Build 1-click Docked Turnaround sailing-queue top-up commands (Wave C).
#[must_use]
pub fn build_turnaround_commands(want_fuel: bool, want_stores: bool) -> Vec<String> {
    let mut cmds = Vec::new();
    if want_fuel {
        cmds.push("+ship/order buy propellant fill short=partial".to_string());
    }
    if want_stores {
        cmds.push("+ship/order buy provisions fill short=partial".to_string());
    }
    cmds
}

/// A price as the `max=` of an order, which takes whole credits only: rounded up, or the order would
/// never buy at a price with cents.
#[must_use]
pub fn most_whole_credits(minor: i64) -> i64 {
    (minor.saturating_add(99) / 100).max(1)
}

/// Build ONLY the guarded buy leg of an arbitrage opportunity (`short=hold` so
/// a failed/short buy never sails an empty ship out of port, B-64). The bulletin's price is an old one, so
/// `max=` holds the plan when the port asks more by now.
#[must_use]
pub fn build_arbitrage_buy_leg(opp: &ArbitrageOpportunity, qty: i64) -> String {
    let q = qty.max(1);
    let max = most_whole_credits(opp.buy_minor);
    format!("+ship/order buy {} {q} max={max} short=hold", opp.good)
}

/// Build a sailing arbitrage loop (`buy` -> `depart` -> `sell` -> `depart`, Wave I).
/// Uses `short=hold` on the buy leg so an unfilled buy holds in port instead of sailing empty (B-64).
#[must_use]
pub fn build_arbitrage_sailing_loop(
    opp: &ArbitrageOpportunity,
    qty: i64,
    return_port: Option<&str>,
) -> Vec<String> {
    let mut cmds = vec![
        build_arbitrage_buy_leg(opp, qty),
        format!("+ship/order depart {}", opp.sell_port_id),
        format!("+ship/order sell {} all short=skip", opp.good),
    ];
    if let Some(ret) =
        return_port.filter(|r| !r.is_empty() && !r.eq_ignore_ascii_case(&opp.sell_port_id))
    {
        cmds.push(format!("+ship/order depart {ret}"));
    }
    cmds
}

/// The steps of a sparkline, and those of a terminal without UTF-8.
const SPARKS: [char; 8] = ['▁', '▂', '▃', '▄', '▅', '▆', '▇', '█'];
const ASCII_SPARKS: [char; 8] = ['.', '_', '-', '=', '+', '*', '#', '@'];

/// A row of numbers as a line of small bars, the lowest number as the shortest bar.
#[must_use]
pub fn render_sparkline(values: &[i64]) -> String {
    let min = values.iter().copied().min().unwrap_or(0);
    let max = values.iter().copied().max().unwrap_or(0);
    let step = |value: i64| match max.saturating_sub(min) {
        0 => 3,
        span => usize::try_from((value - min).saturating_mul(7) / span).unwrap_or(0),
    };
    values.iter().map(|&v| SPARKS[step(v).min(7)]).collect()
}

/// The sparklines in `area` for a terminal without UTF-8.
pub fn sparklines_to_ascii(buf: &mut Buffer, area: Rect) {
    for at in area.positions() {
        let cell = &mut buf[at];
        let step = SPARKS.iter().position(|c| cell.symbol().starts_with(*c));
        if let Some(step) = step {
            cell.set_char(ASCII_SPARKS[step]);
        }
    }
}

/// Snapshot of key `port.trade` metrics used to generate arrival/trade delta toasts (Wave D).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct TradeDeltaSnapshot {
    pub credits_minor: i64,
    pub cargo_kg: i64,
    pub reaction_kg: i64,
    pub stores_days: i64,
}

/// Diff two consecutive `port.trade` snapshots into compact delta notifications (Wave D).
#[must_use]
pub fn diff_trade_deltas(prev: TradeDeltaSnapshot, curr: TradeDeltaSnapshot) -> Vec<String> {
    let mut out = Vec::new();
    let d_cr = curr.credits_minor.saturating_sub(prev.credits_minor);
    if d_cr != 0 {
        let sign = if d_cr > 0 { "+" } else { "" };
        out.push(format!("Credits {sign}{}", format_minor_credits(d_cr)));
    }
    let d_cargo_t = (curr.cargo_kg.saturating_sub(prev.cargo_kg)) / 1_000;
    if d_cargo_t != 0 {
        let sign = if d_cargo_t > 0 { "+" } else { "" };
        out.push(format!("Cargo {sign}{d_cargo_t}t"));
    }
    let d_fuel_t = (curr.reaction_kg.saturating_sub(prev.reaction_kg)) / 1_000;
    if d_fuel_t != 0 {
        let sign = if d_fuel_t > 0 { "+" } else { "" };
        out.push(format!("Fuel {sign}{d_fuel_t}t"));
    }
    let d_stores = curr.stores_days.saturating_sub(prev.stores_days);
    if d_stores != 0 {
        let sign = if d_stores > 0 { "+" } else { "" };
        out.push(format!("Stores {sign}{d_stores}d"));
    }
    out
}

/// The grades that the server names, the best first.
const GRADES: [&str; 4] = ["rich", "fair", "lean", "barren"];

/// How good the best is that a reading can be, 0 for the best. One without a grade comes last.
#[must_use]
pub fn grade_rank(reading: &Value) -> usize {
    let grade = reading["grade"].as_str();
    let known = GRADES.iter().position(|known| Some(*known) == grade);
    known.unwrap_or(GRADES.len())
}

/// The grade of a reading in words, "Fair or lean" for a field that reads two. The twins are `yieldBadge` on the web and
/// Unity's `GradeWords`.
#[must_use]
pub fn grade_words(reading: &Value) -> String {
    let Some(grade) = GRADES.get(grade_rank(reading)) else {
        return "Unknown".to_owned();
    };
    let words = match reading["grade_low"].as_str() {
        Some(low) if low != *grade => format!("{grade} or {low}"),
        _ => (*grade).to_owned(),
    };
    super::sheet::capitalize(&words)
}

/// Quarry 4-stage workflow pipeline summary + nearest rich pocket drive hint (Waves D, M, LV).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct QuarryPipelineSummary {
    pub stage_idx: u8, // 1=Survey, 2=Claim, 3=Drill, 4=Recover & Sell
    pub pipeline_line: String,
    pub nearest_pocket_hint: Option<String>,
}

/// Evaluate the 4-stage surface mining pipeline and nearest rich pocket from a `site.map` frame.
#[must_use]
pub fn evaluate_quarry_pipeline(
    frame: &Value,
    ore_stowed: Option<bool>,
) -> Option<QuarryPipelineSummary> {
    let site = frame.get("site")?.as_object()?;
    let rigs = site
        .get("rigs")
        .and_then(Value::as_array)
        .map_or(&[][..], Vec::as_slice);
    let readings = site
        .get("readings")
        .and_then(Value::as_array)
        .map_or(&[][..], Vec::as_slice);
    let has_readings = !readings.is_empty();
    let any_drilling = rigs.iter().any(|rig| rig["run"].is_object());
    let stage_idx = if ore_stowed == Some(true) {
        4
    } else if any_drilling {
        3
    } else if has_readings {
        2
    } else {
        1
    };

    let mark = |n: u8, name: &str| {
        if stage_idx > n {
            format!("[x]{name}")
        } else if stage_idx == n {
            format!("[>]{name}")
        } else {
            format!("[ ]{name}")
        }
    };
    let pipeline_line = format!(
        "Pipeline: {} -> {} -> {} -> {}",
        mark(1, "Survey"),
        mark(2, "Claim"),
        mark(3, "Drill"),
        mark(4, "Recover & Sell")
    );

    // The readings come nearest first: offer the nearest odd echo, else a strong one, a rich pocket, a fair one.
    let nearest = |rank: usize| readings.iter().find(|reading| grade_rank(reading) == rank);
    let echo = |strength: &str| {
        let mut readings = readings.iter();
        readings.find(|reading| reading["hint"]["strength"] == strength)
    };
    let best = echo("odd").or_else(|| echo("strong"));
    let best = best.or_else(|| nearest(0)).or_else(|| nearest(1));
    let nearest_pocket_hint = best.and_then(|reading| {
        let target = reading["target"].as_str()?;
        let grade = match reading["hint"]["strength"].as_str() {
            Some(strength) => format!("{} echo", super::sheet::capitalize(strength)),
            None => grade_words(reading),
        };
        Some(format!(
            "Best Pocket [{target}] ({grade}): +tv/1 drive {target}  |  +claim / +registry"
        ))
    });

    Some(QuarryPipelineSummary {
        stage_idx,
        pipeline_line,
        nearest_pocket_hint,
    })
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    #[test]
    fn bid_profit_loss_matches_wave_lu_rules() {
        let purchased = StowageItemDetail {
            good: "metals".into(),
            label: "Refined Metals".into(),
            qty: 10,
            avg_cost_minor: Some(20_000),
            cost_source: "purchased".into(),
            ..Default::default()
        };
        let gain = evaluate_bid_profit_loss(25_000, 4, Some(&purchased)).expect("gain");
        assert!(gain.is_profitable);
        assert_eq!(gain.total_profit_minor, 20_000);
        assert!(gain.badge_text.contains("+200cr profit"));

        let loss = evaluate_bid_profit_loss(18_000, 2, Some(&purchased)).expect("loss");
        assert!(loss.is_loss);
        assert!(loss.badge_text.contains("-40cr loss"));

        let mined = StowageItemDetail {
            good: "metal_ore".into(),
            qty: 8,
            cost_source: "mined".into(),
            ..Default::default()
        };
        let mined_pl = evaluate_bid_profit_loss(5_000, 3, Some(&mined)).expect("mined");
        assert!(mined_pl.is_profitable);
        assert!(mined_pl.badge_text.contains("Mined +150cr"));

        assert_eq!(clamp_max_sell_qty(15, 7), 7);
    }

    #[test]
    fn bulletin_arbitrage_and_ore_payout_rank_best_ports() {
        let bulletins = MarketBulletinState::decode(&json!({
            "published_ic_day": 42,
            "age_ic_hours": 3,
            "by_good": {
                "metals": [
                    {
                        "venue": "ceres",
                        "port_id": "ceres",
                        "port_name": "Ceres Freeport",
                        "best_ask_minor": 18000,
                        "best_ask_qty": 25,
                        "best_bid_minor": 16000,
                        "best_bid_qty": 20,
                        "is_current_port": true
                    },
                    {
                        "venue": "stickney",
                        "port_id": "stickney",
                        "port_name": "Stickney Yards",
                        "best_bid_minor": 24000,
                        "best_bid_qty": 15,
                        "is_current_port": false
                    }
                ],
                "metal_ore": [
                    {
                        "venue": "ceres",
                        "port_id": "ceres",
                        "port_name": "Ceres Freeport",
                        "best_bid_minor": 4000,
                        "best_bid_qty": 40,
                        "is_current_port": true
                    },
                    {
                        "venue": "stickney",
                        "port_id": "stickney",
                        "port_name": "Stickney Yards",
                        "best_bid_minor": 5500,
                        "best_bid_qty": 40,
                        "is_current_port": false
                    }
                ]
            }
        }))
        .expect("bulletins");

        let far = FullHoldFlights::default();
        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 180_000, &far, 5);
        assert_eq!(opps.len(), 1);
        assert_eq!(opps[0].good, "metals");
        assert_eq!(opps[0].sell_port_id, "stickney");
        assert_eq!(opps[0].spread_minor, 6_000);

        let loop_cmds = build_arbitrage_sailing_loop(&opps[0], 5, Some("ceres"));
        assert_eq!(
            loop_cmds,
            vec![
                "+ship/order buy metals 5 max=180 short=hold",
                "+ship/order depart stickney",
                "+ship/order sell metals all short=skip",
                "+ship/order depart ceres",
            ]
        );

        let ore = vec![StowageItemDetail {
            good: "metal_ore".into(),
            stowage: "stow.ore".into(),
            qty: 10,
            ..Default::default()
        }];
        // The nearest stands first, whatever it pays, and a port that is not on the chart last.
        let ports = |chart: &Value| {
            let flights = FullHoldFlights::read(chart);
            let ports = ore_payouts(&ore, &bulletins, "Ahuna Flank", &flights);
            let ports = ports.into_iter();
            ports
                .map(|port| (port.port_name, port.minor, port.flight_ic_secs))
                .collect::<Vec<_>>()
        };
        let route = |venue: &str, secs: i64| json!({ "venue": venue, "full": { "total_s": secs }, "loaded": { "total_s": 1 } });
        let chart = |from: &str, routes: Value| json!({ "chart": { "vantage": { "port": from }, "routes": routes } });
        let (ceres, stickney) = (
            ("Ceres Freeport".to_owned(), 40_000),
            ("Stickney Yards".to_owned(), 55_000),
        );
        let near = json!([route("ceres", 3_600), route("stickney", 400_000)]);
        assert_eq!(
            ports(&chart("Ahuna Flank", near.clone())),
            [
                (ceres.0.clone(), ceres.1, Some(3_600)),
                (stickney.0.clone(), stickney.1, Some(400_000)),
            ]
        );
        let one = ports(&chart("Ahuna Flank", json!([route("stickney", 400_000)])));
        assert_eq!((&one[0].0, one[1].2), (&stickney.0, None));
        // The chart of another port says nothing here.
        let other = ports(&chart("Aitken Highport", near));
        assert!(other.iter().all(|port| port.2.is_none()), "{other:?}");
    }

    /// A limit counts goods, and the buyers of one stand together, the nearest first.
    #[test]
    fn each_good_has_a_row_for_every_port_that_buys_it() {
        let bid = |venue: &str, minor: i64| json!({ "venue": venue, "port_id": venue, "port_name": venue, "best_bid_minor": minor, "best_bid_qty": 10 });
        let ask = json!({ "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport", "best_ask_minor": 100, "best_ask_qty": 10, "is_current_port": true });
        let bulletins = MarketBulletinState::decode(&json!({ "by_good": {
            "metals": [ask, bid("titan", 900), bid("luna", 300), bid("stickney", 200), bid("deimos", 90)],
            "structural_alloys": [ask, bid("titan", 400), bid("luna", 500)],
            "volatiles": [ask, bid("luna", 110)],
        } }))
        .expect("bulletins");
        let flights = FullHoldFlights::read(&json!({ "chart": {
            "vantage": { "port": "Ceres Freeport" },
            "routes": [
                { "venue": "luna", "full": { "total_s": 396_450 } },
                { "venue": "stickney", "full": { "total_s": 200_000 } },
                { "venue": "titan", "full": null },
            ],
        } }));
        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 0, &flights, 2);
        let rows: Vec<_> = opps
            .iter()
            .map(|opp| {
                (
                    opp.good.as_str(),
                    opp.sell_port_id.as_str(),
                    opp.flight_ic_secs,
                )
            })
            .collect();
        assert_eq!(
            rows,
            [
                ("metals", "stickney", Some(200_000)),
                ("metals", "luna", Some(396_450)),
                ("metals", "titan", None),
                ("structural_alloys", "luna", Some(396_450)),
                ("structural_alloys", "titan", None),
            ]
        );
    }

    #[test]
    fn the_part_of_a_flight_has_the_words_that_every_client_says() {
        let cases = crate::tui::passage::tests::shared("flights");
        assert!(cases.len() > 7);
        for case in cases {
            let phases = case["phases"].as_array().into_iter().flatten();
            let phases: Vec<_> = phases
                .map(|phase| json!({ "kind": phase[0], "until_ic_secs": phase[1] }))
                .collect();
            let permille = case["progress_permille"].as_u64().expect("a number");
            let phases = FlightPhase::list(&json!(phases));
            let said = flight_words(&phases, u32::try_from(permille).expect("a number"), 24);
            assert_eq!(json!(said), case["words"], "{}", case["name"]);
        }
    }

    /// Review 53a B-041: one unit at 1 credit beside 7,000 at 450 prices one unit, not the stock.
    #[test]
    fn a_best_price_covers_only_the_units_offered_at_it() {
        let bulletins = MarketBulletinState::decode(&json!({
            "by_good": {
                "structural_alloys": [
                    { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport", "best_ask_minor": 100, "best_ask_qty": 1, "ask_qty": 7001, "is_current_port": true },
                    { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney Yards", "best_bid_minor": 52_000, "best_bid_qty": 3, "bid_qty": 90, "is_current_port": false }
                ]
            }
        }))
        .expect("bulletins");
        let far = FullHoldFlights::default();
        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 10_000_000, &far, 5);
        assert_eq!((opps[0].avail_qty, opps[0].est_profit_minor), (1, 51_900));
        let hold = [StowageItemDetail {
            good: "structural_alloys".into(),
            qty: 50,
            ..Default::default()
        }];
        assert_eq!(
            estimate_hold_payout_at_port(&hold, &bulletins, "stickney"),
            Some(3 * 52_000)
        );
    }

    /// Review 53a B-041: one unit wanted at 770 does not hide the 720 wanted at 760.
    #[test]
    fn one_high_bid_for_a_unit_never_hides_the_port_that_takes_the_rest() {
        let bulletins = MarketBulletinState::decode(&json!({
            "by_good": {
                "structural_alloys": [
                    { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport", "best_ask_minor": 45_000, "best_ask_qty": 900, "is_current_port": true },
                    { "venue": "luna", "port_id": "luna", "port_name": "Aitken Highport", "best_bid_minor": 77_000, "best_bid_qty": 1, "is_current_port": false },
                    { "venue": "titan", "port_id": "titan", "port_name": "Ligeia Terminal", "best_bid_minor": 76_000, "best_bid_qty": 720, "is_current_port": false }
                ]
            }
        }))
        .expect("bulletins");
        let far = FullHoldFlights::default();
        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 4_500_000, &far, 5);
        assert_eq!(opps.len(), 2);
        assert_eq!(opps[0].sell_port_id, "titan");
        assert_eq!(
            (opps[0].avail_qty, opps[0].est_profit_minor),
            (720, 100 * 31_000)
        );
    }

    /// Review 53a B-040: the server knows no cost, so there is no profit, whatever the good is.
    #[test]
    fn an_unknown_cost_gives_no_profit() {
        let decode = |source: &str, cost: Value| {
            StowageItemDetail::decode(&json!({
                "good": "metal_ore", "stowage": "stow.ore", "qty": 8, "movable_qty": 6,
                "avg_cost_minor": cost, "cost_source": source,
            }))
            .expect("a row")
        };
        let unknown = decode("unknown", Value::Null);
        assert_eq!(unknown.movable_qty, 6);
        assert_eq!(unknown.unit_cost_minor(), None);
        assert!(evaluate_bid_profit_loss(5_000, 3, Some(&unknown)).is_none());
        let mined = decode("mined", json!(0));
        let pl = evaluate_bid_profit_loss(5_000, 3, Some(&mined)).expect("mined");
        assert_eq!(pl.total_profit_minor, 15_000);
    }

    #[test]
    fn vault_transfer_respects_charter_lock_and_formats_inv_move() {
        assert!(build_vault_transfer_command(Some(10), Some(20), "metals", 5, true).is_err());
        let cmd = build_vault_transfer_command(Some(10), Some(20), "tacsim:metals", 5, false)
            .expect("valid move");
        assert_eq!(cmd, "@inv/move 10/metals:5=20");
    }

    #[test]
    fn trade_deltas_and_quarry_pipeline() {
        let deltas = diff_trade_deltas(
            TradeDeltaSnapshot {
                credits_minor: 10_000,
                cargo_kg: 0,
                reaction_kg: 2_000,
                stores_days: 5,
            },
            TradeDeltaSnapshot {
                credits_minor: 25_000,
                cargo_kg: 4_000,
                reaction_kg: 7_000,
                stores_days: 15,
            },
        );
        assert!(deltas.iter().any(|d| d.contains("+150cr")));
        assert!(deltas.iter().any(|d| d.contains("+4t")));
        assert!(deltas.iter().any(|d| d.contains("+5t")));

        let q = evaluate_quarry_pipeline(
            &json!({
                "site": {
                    "rigs": [],
                    "readings": [{"target": "B", "grade": "rich", "grade_low": "rich"}]
                }
            }),
            Some(false),
        )
        .expect("pipeline");
        assert_eq!(q.stage_idx, 2);
        assert!(q.nearest_pocket_hint.unwrap().contains("+tv/1 drive B"));
    }

    #[test]
    fn b64_b80_b107_b145_server_shaped_orders_ore_and_bid_caps() {
        // B-145: core parts never match as ore; metal_ore does
        assert!(!is_ore_good("core", "stow.cargo"));
        assert!(!is_ore_good("reactor_core", ""));
        assert!(is_ore_good("metal_ore", ""));
        assert!(is_ore_good("unknown_rock", "stow.ore"));

        // B-64: Part/Kit goods are excluded from standing-order arbitrage
        // (B-368: by the ids the server ships, not by made-up ones)
        let table: Value =
            serde_json::from_str(include_str!("../../../tacsim/content/market/goods.json"))
                .expect("the goods table");
        let goods = table["goods"].as_array().expect("goods");
        assert!(goods.iter().any(|g| g["class"] == "kit"));
        for good in goods {
            let id = good["id"].as_str().expect("id");
            let sold_as_itself = good["class"] == "part" || good["class"] == "kit";
            assert_eq!(is_standing_orderable_good(id), !sold_as_itself, "{id}");
        }

        // B-80: estimate_hold_payout_at_port and ore_payouts cap by bid_qty
        let bulletins = MarketBulletinState::decode(&json!({
            "by_good": {
                "tacsim.part.core.line": [
                    { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres", "best_ask_minor": 1000, "best_ask_qty": 5, "is_current_port": true },
                    { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney", "best_bid_minor": 9000, "best_bid_qty": 5, "is_current_port": false }
                ],
                "metal_ore": [
                    { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney", "best_bid_minor": 5000, "best_bid_qty": 10, "is_current_port": false }
                ]
            }
        }))
        .expect("bulletins");
        assert!(
            compute_arbitrage_opportunities(
                &bulletins,
                Some("ceres"),
                100_000,
                &FullHoldFlights::default(),
                5
            )
            .is_empty(),
            "a part must not appear in arbitrage standing-order opportunities"
        );
        let hold = vec![StowageItemDetail {
            good: "metal_ore".into(),
            stowage: "stow.ore".into(),
            qty: 100, // far larger than bid_qty=10
            ..Default::default()
        }];
        assert_eq!(
            estimate_hold_payout_at_port(&hold, &bulletins, "stickney"),
            Some(50_000)
        );
        let ports = ore_payouts(&hold, &bulletins, "", &FullHoldFlights::default());
        assert_eq!(ports[0].minor, 50_000);
    }

    /// B-369: with only fair readings the hint names the nearest, which comes first.
    #[test]
    fn the_best_pocket_is_the_nearest_of_its_grade() {
        let hint = |readings: &[(&str, &str)]| {
            let readings: Vec<Value> = readings
                .iter()
                .map(|(target, grade)| json!({ "target": target, "grade": grade }))
                .collect();
            evaluate_quarry_pipeline(&json!({ "site": { "readings": readings } }), None)
                .and_then(|p| p.nearest_pocket_hint)
        };
        let starts = |readings: &[(&str, &str)], words: &str| {
            let hint = hint(readings).expect("a hint");
            assert!(hint.starts_with(words), "{hint}");
        };
        let fair = [("A12", "fair"), ("B40", "fair")];
        starts(&fair, "Best Pocket [A12] (Fair)");
        starts(
            &[fair[0], fair[1], ("C7", "rich")],
            "Best Pocket [C7] (Rich)",
        );
        assert_eq!(hint(&[("A1", "lean"), ("A2", "barren")]), None);
    }

    #[test]
    fn the_best_echo_is_the_odd_one_and_then_a_strong_one() {
        let echo = |target: &str, strength: &str| json!({ "target": target, "grade": null, "hint": { "strength": strength } });
        let hint = |readings: Value| {
            let frame = json!({ "site": { "readings": readings } });
            evaluate_quarry_pipeline(&frame, None).and_then(|p| p.nearest_pocket_hint)
        };
        let said = hint(json!([
            echo("A1", "faint"),
            echo("A2", "strong"),
            echo("A3", "odd")
        ]));
        assert!(
            said.expect("a hint")
                .starts_with("Best Pocket [A3] (Odd echo)")
        );
        let said = hint(json!([echo("A1", "faint"), echo("A2", "strong")]));
        assert!(
            said.expect("a hint")
                .starts_with("Best Pocket [A2] (Strong echo)")
        );
        assert_eq!(hint(json!([echo("A1", "faint")])), None);
    }

    /// The terminal says a grade as the other clients do (CL.38b).
    #[test]
    fn a_grade_reads_the_same_as_on_the_other_clients() {
        let words = super::super::recorded_server::sample("../field_desk_words.json");
        let cases = words["cases"].as_array().expect("cases").iter();
        let cases: Vec<_> = cases.filter(|case| case["desk"] == "grades").collect();
        assert!(!cases.is_empty());
        for case in cases {
            let readings = case["set"]["/site/readings"].as_array().expect("readings");
            let said: Vec<_> = readings.iter().map(grade_words).collect();
            assert_eq!(json!(said), case["words"], "{}", case["name"]);
        }
    }
}
