//! **Corridor Economy, Port Locker, Arbitrage, Sailing, Transit & Quarry Helpers**
//! (Waves B–M, LU & LV parity for the SSH Kitty & ANSI TUI client).
//!
//! Pure, deterministic decoders and calculators over `port.trade` v2 keyframes
//! (`market_bulletins`, `locker`, enriched `ship.stowage` with acquisition cost
//! basis and `supplies`, `ship.voyage`), `+market/history` price tables,
//! `+ship/orders` sailing queues, and `site.map` / `body.ground` quarry telemetry.

use std::collections::HashMap;

use serde_json::Value;

use super::backend::sanitize_control_sequences as sanitize;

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
    pub total_mass_kg: i64,
    pub total_volume_l: i64,
    pub reference_minor: i64,
    pub note: String,
    pub avg_cost_minor: Option<i64>,
    pub avg_cost_text: Option<String>,
    pub total_cost_minor: Option<i64>,
    pub cost_source: String,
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
            total_mass_kg: obj
                .get("total_mass_kg")
                .and_then(Value::as_i64)
                .unwrap_or(0),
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
    pub mass_kg: i64,
    pub mass_limit_kg: i64,
    pub volume_l: i64,
    pub volume_limit_l: i64,
    pub rate_minor: i64,
    pub rate_text: String,
    pub arrears_minor: i64,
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
            open: obj.get("open").and_then(Value::as_bool).unwrap_or(false),
            venue: obj
                .get("venue")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            vault_id: obj.get("vault_id").and_then(Value::as_u64),
            mass_kg: obj.get("mass_kg").and_then(Value::as_i64).unwrap_or(0),
            mass_limit_kg: obj
                .get("mass_limit_kg")
                .and_then(Value::as_i64)
                .unwrap_or(20_000),
            volume_l: obj.get("volume_l").and_then(Value::as_i64).unwrap_or(0),
            volume_limit_l: obj
                .get("volume_limit_l")
                .and_then(Value::as_i64)
                .unwrap_or(40_000),
            rate_minor: obj.get("rate_minor").and_then(Value::as_i64).unwrap_or(0),
            rate_text: obj
                .get("rate_text")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            arrears_minor: obj
                .get("arrears_minor")
                .and_then(Value::as_i64)
                .unwrap_or(0),
            arrears_text: obj
                .get("arrears_text")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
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
    pub age_ic_hours: i64,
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
            age_ic_hours: obj.get("age_ic_hours").and_then(Value::as_i64).unwrap_or(0),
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

/// Decoded live voyage transit telemetry (`port.trade.ship.voyage`, Wave L Living Bridge).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct VoyageTransitState {
    pub status: String,
    pub origin: Option<String>,
    pub destination: String,
    pub leg: u64,
    pub legs: u64,
    pub eta_ic_days: String,
    pub eta_real_seconds: Option<u64>,
    pub eta_utc: Option<String>,
    pub progress_permille: u32,
    pub astern: Option<String>,
    pub summary: String,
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
            leg: obj.get("leg").and_then(Value::as_u64).unwrap_or(1),
            legs: obj.get("legs").and_then(Value::as_u64).unwrap_or(1),
            eta_ic_days: obj
                .get("eta_ic_days")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
            eta_real_seconds: obj.get("eta_real_seconds").and_then(Value::as_u64),
            eta_utc: obj.get("eta_utc").and_then(Value::as_str).map(sanitize),
            progress_permille: obj
                .get("progress_permille")
                .and_then(Value::as_u64)
                .and_then(|n| u32::try_from(n.min(1_000)).ok())
                .unwrap_or(0),
            astern: obj.get("astern").and_then(Value::as_str).map(sanitize),
            summary: obj
                .get("summary")
                .and_then(Value::as_str)
                .map(sanitize)
                .unwrap_or_default(),
        })
    }

    /// True while burning under way (`status == "under_way"`).
    #[must_use]
    pub fn is_under_way(&self) -> bool {
        self.status == "under_way"
    }

    /// Flip-and-burn phase label for the Living Bridge HUD (Wave L).
    #[must_use]
    pub fn burn_phase_label(&self) -> &'static str {
        if self.status == "departing" {
            "Undocking"
        } else if self.progress_permille < 480 {
            "Accel Burn"
        } else if self.progress_permille <= 520 {
            "Turnover Flip"
        } else {
            "Braking Burn"
        }
    }

    /// Compact transit strip for the Living Bridge & StationWalk HUD.
    #[must_use]
    pub fn format_bridge_strip(&self, est_payout_minor: Option<i64>) -> String {
        let pct = self.progress_permille / 10;
        let phase = self.burn_phase_label();
        let eta = self.eta_real_seconds.map_or_else(
            || {
                if self.eta_ic_days.is_empty() {
                    String::new()
                } else {
                    format!(" ETA {}d", self.eta_ic_days)
                }
            },
            |s| format!(" ETA {}", format_compact_real_secs(s)),
        );
        let payout = est_payout_minor
            .filter(|&m| m > 0)
            .map_or_else(String::new, |m| {
                format!(" · Est Payout {}", format_minor_credits(m))
            });
        let leg_tag = if self.legs > 1 {
            format!(" ({}/{})", self.leg, self.legs)
        } else {
            String::new()
        };
        format!(
            "Transit -> {}{leg_tag} [{phase} {pct}%]{eta}{payout}",
            self.destination
        )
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

/// Format real wall-clock seconds concisely (`42s`, `3m15s`, `1h12m`).
#[must_use]
pub fn format_compact_real_secs(secs: u64) -> String {
    if secs < 60 {
        format!("{secs}s")
    } else if secs < 3_600 {
        format!("{}m{:02}s", secs / 60, secs % 60)
    } else {
        format!("{}h{:02}m", secs / 3_600, (secs % 3_600) / 60)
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

/// Live Ask affordability & hold-fit preview (Wave LU).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct AskAffordability {
    pub affordable_qty: i64,
    pub hold_fit_qty: i64,
    pub max_buy_qty: i64,
    pub shortfall_minor: i64,
    pub badge_text: String,
}

/// Compute how many units of an Ask listing the player can afford and fit in their hold/tanks.
#[must_use]
pub fn evaluate_ask_affordability(
    unit_price_minor: i64,
    listing_qty: i64,
    want_qty: i64,
    credits_minor: i64,
    hold_fit_qty: Option<i64>,
) -> AskAffordability {
    let stock = listing_qty.max(0);
    let affordable_qty = if unit_price_minor <= 0 {
        stock
    } else {
        (credits_minor.max(0) / unit_price_minor).min(stock)
    };
    let fit = hold_fit_qty.map_or(stock, |f| f.max(0).min(stock));
    let max_buy_qty = affordable_qty.min(fit).min(stock);
    let req_qty = want_qty.max(1);
    let total_cost = unit_price_minor.saturating_mul(req_qty);
    let shortfall_minor = total_cost.saturating_sub(credits_minor.max(0)).max(0);
    let badge_text = if shortfall_minor > 0 {
        format!("Short {}", format_minor_credits(shortfall_minor))
    } else if let Some(f) = hold_fit_qty {
        if f < req_qty {
            format!("Fits {f}")
        } else {
            format!("Fit:{f}")
        }
    } else {
        format!("Afford:{affordable_qty}")
    };
    AskAffordability {
        affordable_qty,
        hold_fit_qty: fit,
        max_buy_qty,
        shortfall_minor,
        badge_text,
    }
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
    pub est_profit_minor: i64,
}

/// Rank top profitable buy-here -> sell-remote trade routes from daily bulletins (Wave G).
#[must_use]
pub fn compute_arbitrage_opportunities(
    bulletins: &MarketBulletinState,
    current_venue: Option<&str>,
    credits_minor: i64,
    limit: usize,
) -> Vec<ArbitrageOpportunity> {
    let mut opps = Vec::new();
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
        // Review 53a B-041: by what the load earns, so that one high bid for a unit or two never
        // hides the port that takes the rest.
        let best_sell = quotes
            .iter()
            .filter(|q| {
                !q.venue.eq_ignore_ascii_case(&buy_q.venue)
                    && q.best_bid_minor.is_some_and(|b| b > buy_minor)
                    && q.bid_qty > 0
            })
            .max_by_key(|q| (est_profit(q), q.best_bid_minor));
        let Some(sell_q) = best_sell else {
            continue;
        };
        let Some(sell_minor) = sell_q.best_bid_minor else {
            continue;
        };
        let spread_minor = sell_minor.saturating_sub(buy_minor);
        let spread_pct = (spread_minor.saturating_mul(100)) / buy_minor.max(1);
        opps.push(ArbitrageOpportunity {
            good: good.clone(),
            buy_port_id: buy_q.port_id.clone(),
            buy_port_name: buy_q.port_name.clone(),
            buy_minor,
            sell_port_id: sell_q.port_id.clone(),
            sell_port_name: sell_q.port_name.clone(),
            sell_minor,
            spread_minor,
            spread_pct,
            avail_qty: avail_at(sell_q),
            est_profit_minor: est_profit(sell_q),
        });
    }
    opps.sort_by(|a, b| {
        b.spread_minor
            .cmp(&a.spread_minor)
            .then_with(|| b.est_profit_minor.cmp(&a.est_profit_minor))
            .then_with(|| a.good.cmp(&b.good))
    });
    opps.truncate(limit);
    opps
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

/// Multi-port ore payout comparison across daily bulletins (Wave LV).
/// Returns `(best_port_id, best_port_name, best_payout_minor, runner_up_delta_minor)`.
#[must_use]
pub fn best_ore_payout_port(
    hold_items: &[StowageItemDetail],
    bulletins: &MarketBulletinState,
) -> Option<(String, String, i64, i64)> {
    let ore_items: Vec<&StowageItemDetail> = hold_items
        .iter()
        .filter(|i| is_ore_good(&i.good, &i.stowage))
        .collect();
    if ore_items.is_empty() {
        return None;
    }
    let mut by_port: HashMap<String, (String, i64)> = HashMap::new();
    for item in ore_items {
        for q in bulletins.quotes_for(&item.good) {
            if let Some(bid) = q.best_bid_minor
                && bid > 0
                && q.bid_qty > 0
            {
                // B-80: cap sellable ore by the port's available bid depth.
                let sellable = item.qty.max(0).min(q.bid_qty);
                if sellable > 0 {
                    let entry = by_port
                        .entry(q.port_id.clone())
                        .or_insert_with(|| (q.port_name.clone(), 0));
                    entry.1 = entry.1.saturating_add(bid.saturating_mul(sellable));
                }
            }
        }
    }
    let mut ranked: Vec<(String, String, i64)> = by_port
        .into_iter()
        .map(|(pid, (pname, total))| (pid, pname, total))
        .collect();
    ranked.sort_by(|a, b| b.2.cmp(&a.2).then_with(|| a.0.cmp(&b.0)));
    let (best_id, best_name, best_val) = ranked.first()?.clone();
    let runner_up = ranked.get(1).map_or(0, |r| r.2);
    Some((
        best_id,
        best_name,
        best_val,
        best_val.saturating_sub(runner_up),
    ))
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

/// Build ONLY the guarded buy leg of an arbitrage opportunity (`short=hold` so
/// a failed/short buy never sails an empty ship out of port, B-64).
#[must_use]
pub fn build_arbitrage_buy_leg(opp: &ArbitrageOpportunity, qty: i64) -> String {
    let q = qty.max(1);
    format!("+ship/order buy {} {q} short=hold", opp.good)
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

/// Parsed 24-week `+market/history` price trend with Unicode sparklines (Wave B).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct PriceHistorySummary {
    pub good_label: String,
    pub ask_sparkline: String,
    pub bid_sparkline: String,
    pub latest_ask: String,
    pub latest_bid: String,
    pub sample_count: usize,
}

/// Render a numeric series into a compact Unicode (`▁▂▃▄▅▆▇█`) or ASCII sparkline.
#[must_use]
pub fn render_sparkline(values: &[i64], utf8: bool) -> String {
    if values.is_empty() {
        return String::new();
    }
    let min_v = values.iter().copied().min().unwrap_or(0);
    let max_v = values.iter().copied().max().unwrap_or(0);
    let span = (max_v - min_v).max(1);
    const UNICODE: [char; 8] = ['▁', '▂', '▃', '▄', '▅', '▆', '▇', '█'];
    const ASCII: [char; 8] = ['.', '_', '-', '=', '+', '*', '#', '@'];
    let glyphs = if utf8 { &UNICODE } else { &ASCII };
    values
        .iter()
        .map(|&v| {
            let idx = if max_v == min_v {
                3usize
            } else {
                usize::try_from(((v - min_v) * 7) / span)
                    .unwrap_or(0)
                    .min(7)
            };
            glyphs[idx]
        })
        .collect()
}

fn parse_cr_token_minor(raw: &str) -> Option<i64> {
    let trimmed = raw
        .trim()
        .trim_end_matches([',', ';', '.'])
        .trim_end_matches("cr")
        .trim_end_matches("CR")
        .replace(',', "");
    if trimmed.is_empty()
        || trimmed == "-"
        || trimmed == "--"
        || trimmed.eq_ignore_ascii_case("none")
    {
        return None;
    }
    if let Some((w, frac)) = trimmed.split_once('.') {
        let whole = w.parse::<i64>().ok()?;
        let mut cents_str = frac.chars().take(2).collect::<String>();
        while cents_str.len() < 2 {
            cents_str.push('0');
        }
        let cents = cents_str.parse::<i64>().ok()?;
        Some(whole.saturating_mul(100).saturating_add(cents))
    } else {
        Some(trimmed.parse::<i64>().ok()?.saturating_mul(100))
    }
}

/// Extract the good label from a `+market/history` heading line:
/// - Real server (`mush-market/src/history.rs:268`): `"House prices of {good} here, by IC week, newest first ({n}):"`
/// - Legacy fixture: `"History for {good}:"`
fn parse_price_history_heading(line: &str) -> Option<String> {
    let trimmed = line.trim();
    if let Some(rest) = trimmed.strip_prefix("House prices of ") {
        let good = rest
            .split(" here")
            .next()
            .unwrap_or(rest)
            .trim_end_matches(':')
            .trim();
        if !good.is_empty() {
            return Some(good.to_string());
        }
    }
    if let Some(rest) = trimmed.strip_prefix("History for ") {
        let good = rest.trim_end_matches(':').trim();
        if !good.is_empty() {
            return Some(good.to_string());
        }
    }
    None
}

/// Parse ONLY the latest `+market/history <good>` block from the drawer log into a
/// sparkline summary so two goods' histories never merge (Wave B + B-107).
#[must_use]
pub fn parse_price_history_lines(lines: &[String], utf8: bool) -> Option<PriceHistorySummary> {
    let last_heading = lines
        .iter()
        .enumerate()
        .rev()
        .find_map(|(idx, raw)| parse_price_history_heading(raw).map(|label| (idx, label)));

    let (start_idx, mut good_label, has_heading) = match last_heading {
        Some((idx, label)) => (idx + 1, label, true),
        None => (0, String::new(), false),
    };

    let mut asks = Vec::new();
    let mut bids = Vec::new();
    let mut latest: Option<[String; 2]> = None;

    for raw in lines.iter().skip(start_idx) {
        let line = raw.trim();
        if line.is_empty() {
            if has_heading && (!asks.is_empty() || !bids.is_empty()) {
                break;
            }
            continue;
        }
        // Typical server line: `  IC-W14: ask 182.50, bid 164.00` or `2026-W14  ask 182.50cr  bid 164.00cr`
        let lower = line.to_ascii_lowercase();
        if !lower.contains("ask ") && !lower.contains("bid ") {
            if has_heading {
                break;
            }
            continue;
        }
        let price = |side: &str| {
            let after = line[lower.find(side)? + side.len()..].trim_start_matches([':', ' ']);
            parse_cr_token_minor(after.split_whitespace().next()?)
        };
        let row = [price("ask "), price("bid ")];
        // The newest row alone is the latest: an older price is not today's.
        if latest.is_none() && (has_heading || row != [None, None]) {
            latest = Some(row.map(|p| p.map_or_else(|| "none".to_string(), format_minor_credits)));
        }
        asks.extend(row[0]);
        bids.extend(row[1]);
        if row != [None, None] && good_label.is_empty() {
            good_label = "Market Trend".to_string();
        }
    }

    let sample_count = asks.len().max(bids.len());
    if sample_count < 2 {
        return None;
    }
    // Server prints newest-first; reverse so sparklines flow left-to-right chronologically.
    asks.reverse();
    bids.reverse();
    let [latest_ask, latest_bid] = latest.unwrap_or_default();
    Some(PriceHistorySummary {
        good_label,
        ask_sparkline: render_sparkline(&asks, utf8),
        bid_sparkline: render_sparkline(&bids, utf8),
        latest_ask,
        latest_bid,
        sample_count,
    })
}

/// Snapshot of key `port.trade` metrics used to generate arrival/trade delta toasts (Wave D).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct TradeDeltaSnapshot {
    pub credits_minor: i64,
    pub cargo_kg: i64,
    pub reaction_kg: i64,
    pub stores_days: i64,
    pub docked: bool,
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
    if !prev.docked && curr.docked {
        out.push("Docked in port (+ship/leave to step ashore)".to_string());
    }
    out
}

/// Parsed sailing queue order entry from `+ship/orders` (Wave I).
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct SailingOrderEntry {
    pub index: usize,
    pub text: String,
    pub paused: bool,
}

/// Parse ONLY the latest `+ship/orders` block and subsequent strike/pause/resume/clear
/// notices from the drawer log so old legs never repeat and resumed/cleared state
/// clears cleanly (Wave I + B-107).
#[must_use]
pub fn parse_sailing_orders(lines: &[String]) -> Vec<SailingOrderEntry> {
    let mut out: Vec<SailingOrderEntry> = Vec::new();
    let mut paused = false;
    for raw in lines {
        let line = raw.trim();
        if line.is_empty() {
            continue;
        }
        let low = line.to_ascii_lowercase();
        // Reset on a fresh `+ship/orders` listing header (`The <name>'s sailing plan (<mark>),
        // revision <n>: <state>.`) or an explicit clear/empty notice.
        if low.contains("'s sailing plan (") {
            out.clear();
            paused = low.ends_with(": paused.");
            continue;
        }
        // `+ship/order del`: `Order <n> is struck from the sailing plan.`
        if let Some(struck) = low
            .strip_prefix("order ")
            .and_then(|rest| rest.strip_suffix(" is struck from the sailing plan."))
            .and_then(|n| n.parse::<usize>().ok())
        {
            out.retain(|entry| entry.index != struck);
            continue;
        }
        if low.contains("the sailing plan is cleared")
            || low.contains("no sailing plan")
            || low.contains("sailing plan cleared")
        {
            out.clear();
            paused = false;
            continue;
        }
        if low.contains("the sailing plan is paused") || low.contains("while the plan is paused") {
            paused = true;
            for entry in &mut out {
                entry.paused = true;
            }
            continue;
        }
        if low.contains("the sailing plan runs again")
            || low.contains("the sailing plan is running")
            || low.contains("sailing plan resumed")
        {
            paused = false;
            for entry in &mut out {
                entry.paused = false;
            }
            continue;
        }
        // Match server rows `"  1. buy Metals, 20 t — pending"` or `"1. buy metals 10 ..."`
        let stripped = line.trim_start_matches('#');
        let digits: String = stripped.chars().take_while(char::is_ascii_digit).collect();
        if digits.is_empty() {
            continue;
        }
        let after_digits = &stripped[digits.len()..];
        if !after_digits.starts_with(['.', ')', ':', ' ']) {
            continue;
        }
        let rest = after_digits.trim_start_matches(['.', ')', ':', ' ']);
        let low_rest = rest.to_ascii_lowercase();
        if !(low_rest.starts_with("buy ")
            || low_rest.starts_with("sell ")
            || low_rest.starts_with("depart ")
            || low_rest.starts_with("stop")
            || low_rest.starts_with("await ")
            || low_rest.starts_with("load ")
            || low_rest.starts_with("unload "))
        {
            continue;
        }
        if let Ok(idx) = digits.parse::<usize>() {
            let entry = SailingOrderEntry {
                index: idx,
                text: rest.to_string(),
                paused,
            };
            if let Some(existing) = out.iter_mut().find(|e| e.index == idx) {
                *existing = entry;
            } else {
                out.push(entry);
            }
        }
    }
    out
}

/// Yield grade classification for Quarry sounding pins (Waves D, M, LV), the best first.
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord)]
pub enum SoundingYieldGrade {
    Rich,
    Moderate,
    Trace,
    Barren,
}

/// Classify a `site.readings[].line` into a yield grade for color-coded sounding pins.
#[must_use]
pub fn classify_sounding_yield_grade(line: &str) -> SoundingYieldGrade {
    let low = line.to_ascii_lowercase();
    if low.contains("barren") || low.contains("empty") || low.contains("none") || low.contains("0%")
    {
        SoundingYieldGrade::Barren
    } else if low.contains("rich")
        || low.contains("high")
        || low.contains("bonanza")
        || low.contains("vein")
        || low.contains("dense")
    {
        SoundingYieldGrade::Rich
    } else if low.contains("moderate")
        || low.contains("good")
        || low.contains("fair")
        || low.contains("medium")
    {
        SoundingYieldGrade::Moderate
    } else {
        SoundingYieldGrade::Trace
    }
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
    let any_drilling = rigs.iter().any(|r| {
        r.pointer("/run/text")
            .and_then(Value::as_str)
            .is_some_and(|s| !s.is_empty())
    });
    let claim_active = site
        .get("claim")
        .and_then(Value::as_str)
        .is_some_and(|s| !s.is_empty())
        || site
            .get("hold")
            .and_then(|h| h.get("line"))
            .and_then(Value::as_str)
            .is_some_and(|s| s.to_ascii_lowercase().contains("claim"));

    let stage_idx = if ore_stowed == Some(true) {
        4
    } else if any_drilling {
        3
    } else if claim_active || has_readings {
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

    // The readings come nearest first: offer the nearest Rich one, else the nearest Moderate one.
    let mut nearest_pocket_hint = None;
    for r in readings {
        let text = r.get("line").and_then(Value::as_str).unwrap_or("");
        let grade = classify_sounding_yield_grade(text);
        if grade == SoundingYieldGrade::Rich
            || grade == SoundingYieldGrade::Moderate && nearest_pocket_hint.is_none()
        {
            let tag = r
                .get("letter")
                .and_then(Value::as_str)
                .or_else(|| text.split_whitespace().next())
                .unwrap_or("A");
            let grade_lbl = if grade == SoundingYieldGrade::Rich {
                "Rich"
            } else {
                "Moderate"
            };
            nearest_pocket_hint = Some(format!(
                "Best Pocket [{tag}] ({grade_lbl}): +tv/1 drive {tag}  |  +claim / +registry"
            ));
            if grade == SoundingYieldGrade::Rich {
                break;
            }
        }
    }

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
    fn bid_profit_loss_and_ask_affordability_match_wave_lu_rules() {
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

        let aff = evaluate_ask_affordability(10_000, 20, 5, 35_000, Some(8));
        assert_eq!(aff.affordable_qty, 3);
        assert_eq!(aff.max_buy_qty, 3);
        assert_eq!(aff.shortfall_minor, 15_000);
        assert!(aff.badge_text.contains("Short 150cr"));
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

        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 180_000, 5);
        assert_eq!(opps.len(), 1);
        assert_eq!(opps[0].good, "metals");
        assert_eq!(opps[0].sell_port_id, "stickney");
        assert_eq!(opps[0].spread_minor, 6_000);

        let loop_cmds = build_arbitrage_sailing_loop(&opps[0], 5, Some("ceres"));
        assert_eq!(
            loop_cmds,
            vec![
                "+ship/order buy metals 5 short=hold",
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
        let best = best_ore_payout_port(&ore, &bulletins).expect("best ore port");
        assert_eq!(best.0, "stickney");
        assert_eq!(best.2, 55_000);
        assert_eq!(best.3, 15_000);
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
        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 10_000_000, 5);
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
        let opps = compute_arbitrage_opportunities(&bulletins, Some("ceres"), 4_500_000, 5);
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
    fn price_history_sparkline_and_trade_deltas_and_quarry_pipeline() {
        let lines = vec![
            "History for Refined Metals:".to_string(),
            "2026-W16  ask 240.00cr  bid 210.00cr".to_string(),
            "2026-W15  ask 200.00cr  bid 180.00cr".to_string(),
            "2026-W14  ask 180.00cr  bid 160.00cr".to_string(),
        ];
        let hist = parse_price_history_lines(&lines, true).expect("sparkline");
        assert_eq!(hist.sample_count, 3);
        assert_eq!(hist.ask_sparkline.chars().count(), 3);
        assert_eq!(hist.latest_ask, "240cr");

        let deltas = diff_trade_deltas(
            TradeDeltaSnapshot {
                credits_minor: 10_000,
                cargo_kg: 0,
                reaction_kg: 2_000,
                stores_days: 5,
                docked: false,
            },
            TradeDeltaSnapshot {
                credits_minor: 25_000,
                cargo_kg: 4_000,
                reaction_kg: 7_000,
                stores_days: 15,
                docked: true,
            },
        );
        assert!(deltas.iter().any(|d| d.contains("+150cr")));
        assert!(deltas.iter().any(|d| d.contains("+4t")));
        assert!(deltas.iter().any(|d| d.contains("+5t")));
        assert!(deltas.iter().any(|d| d.contains("Docked")));

        let q = evaluate_quarry_pipeline(
            &json!({
                "site": {
                    "rigs": [],
                    "readings": [{"letter": "B", "line": "B metal_ore rich vein"}]
                }
            }),
            Some(false),
        )
        .expect("pipeline");
        assert_eq!(q.stage_idx, 2);
        assert!(q.nearest_pocket_hint.unwrap().contains("+tv/1 drive B"));
    }

    #[test]
    fn b64_b80_b107_b145_server_shaped_history_orders_ore_and_bid_caps() {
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

        // B-80: estimate_hold_payout_at_port and best_ore_payout_port cap by bid_qty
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
            compute_arbitrage_opportunities(&bulletins, Some("ceres"), 100_000, 5).is_empty(),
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
        let best = best_ore_payout_port(&hold, &bulletins).expect("best ore");
        assert_eq!(best.2, 50_000);

        // B-107: parse_price_history_lines uses ONLY the last real server heading
        let hist_lines = vec![
            "House prices of Water here, by IC week, newest first (2):".to_string(),
            "  2026-W15: ask 90.00, bid 80.00".to_string(),
            "  2026-W14: ask 85.00, bid 75.00".to_string(),
            "House prices of Metals here, by IC week, newest first (2):".to_string(),
            "  2026-W15: ask 210.00, bid 195.00".to_string(),
            "  2026-W14: ask 190.00, bid none".to_string(),
        ];
        let h = parse_price_history_lines(&hist_lines, true).expect("metals history");
        assert_eq!(h.good_label, "Metals");
        assert_eq!(h.sample_count, 2);
        assert_eq!(h.latest_ask, "210cr");

        // B-107: parse_sailing_orders resets on header/clear and clears paused on resume
        let order_lines = vec![
            "The Copperfinch's sailing plan (DP-7), revision 1: running.".to_string(),
            "  1. buy Water, 10 t — pending".to_string(),
            "The sailing plan is paused; nothing more runs until +ship/order resume.".to_string(),
            "The Copperfinch's sailing plan (DP-7), revision 3: paused.".to_string(),
            "  1. buy Metals, 20 t — pending".to_string(),
            "  2. depart Stickney — pending".to_string(),
            "The sailing plan is paused; nothing more runs until +ship/order resume.".to_string(),
            "The sailing plan runs again from order 1.".to_string(),
        ];
        let parsed = parse_sailing_orders(&order_lines);
        assert_eq!(parsed.len(), 2);
        assert_eq!(parsed[0].index, 1);
        assert!(parsed[0].text.contains("Metals"));
        assert!(!parsed[0].paused, "resume must clear paused state");

        let mut cleared_lines = order_lines;
        cleared_lines.push("The sailing plan is cleared.".to_string());
        assert!(parse_sailing_orders(&cleared_lines).is_empty());
    }

    /// B-136: the queue drops an order the player deletes, whether the notice or a fresh
    /// listing says so. The lines are the server's own (`tacsim::port::orders`).
    #[test]
    fn b136_the_sailing_queue_forgets_struck_orders() {
        let mut lines: Vec<String> = [
            "The Salt Moth's sailing plan (DP-7), revision 4: running.",
            "  1. sell Metals, all — next",
            "  2. buy Reaction mass, fill — pending",
            "  3. depart for Stickney now — pending",
            "Next due: order 1 on the next tick.",
            "Log: nothing yet.",
        ]
        .map(str::to_string)
        .to_vec();
        let indexes = |lines: &[String]| -> Vec<usize> {
            parse_sailing_orders(lines)
                .iter()
                .map(|o| o.index)
                .collect()
        };
        assert_eq!(indexes(&lines), [1, 2, 3]);

        lines.push("Order 1 is struck from the sailing plan.".to_string());
        assert_eq!(indexes(&lines), [2, 3], "the notice alone drops the row");

        lines.extend(
            [
                "The Salt Moth's sailing plan (DP-7), revision 6: paused.",
                "  3. depart for Stickney now — next",
                "  4. await rig 1, at most 6 IC h — pending",
                "Next due: nothing while the plan is paused (order 3 is next).",
            ]
            .map(str::to_string),
        );
        assert_eq!(indexes(&lines), [3, 4], "a fresh listing replaces the old");
        assert!(parse_sailing_orders(&lines).iter().all(|o| o.paused));
    }

    /// B-372: the latest prices are the newest row's, and `none` where it has none.
    #[test]
    fn the_latest_price_is_the_newest_rows_own() {
        let lines = [
            "House prices of metal concentrate here, by IC week, newest first (3):",
            "  this IC week: ask 240.00, bid none",
            "  2026-W14: ask 210.00, bid 195.00",
            "  2026-W13: ask 190.00, bid 180.00",
        ]
        .map(str::to_string);
        let h = parse_price_history_lines(&lines, false).expect("the history");
        assert_eq!(
            (h.latest_ask.as_str(), h.latest_bid.as_str()),
            ("240cr", "none")
        );
        assert_eq!(h.sample_count, 3);
    }

    /// B-369: with only fair readings the hint names the nearest, which comes first.
    #[test]
    fn the_best_pocket_is_the_nearest_of_its_grade() {
        let hint = |lines: &[&str]| {
            let readings: Vec<Value> = lines.iter().map(|l| json!({ "line": l })).collect();
            evaluate_quarry_pipeline(&json!({ "site": { "readings": readings } }), None)
                .and_then(|p| p.nearest_pocket_hint)
                .expect("a hint")
        };
        let fair = ["A12 fair metals 100 m N", "B40 fair metals 900 m N"];
        assert!(hint(&fair).starts_with("Best Pocket [A12] (Moderate)"));
        let rich = [fair[0], fair[1], "C7 rich metals 1200 m E"];
        assert!(hint(&rich).starts_with("Best Pocket [C7] (Rich)"));
    }
}
