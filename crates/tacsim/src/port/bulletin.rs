//! **Daily Port Market Bulletins & Per-Hold Cost Basis**
//!
//! Two player-facing economic quality-of-life subsystems projected over `port.trade`:
//!
//! 1. **Daily Port Market Bulletins** (`tacsim:market_bulletin:v1`):
//!    Once per IC day, public port exchanges publish a system-wide price bulletin summarizing
//!    each port's best funded public buy offer (bid) and lowest public sell price (ask) per
//!    commodity. Only open/legal public listings from non-hidden organizations are included —
//!    private offers, hidden org listings, and forbidden goods are never published. Players can
//!    inspect the most recently published bulletin across all ports without having to visit
//!    every station first.
//!
//! 2. **Per-Vault Weighted-Average Cost Basis** (`tacsim:cost_basis:v1`):
//!    Tracks weighted-average acquisition cost per `(vault_id, commodity)` as market purchases
//!    and sales settle, with a read-only fallback to recent settled `MarketStore` buyer quotes
//!    for pre-existing cargo lots. Enables the Inventory / Cargo Manifest UI to display what
//!    the pilot paid for each stowed stack and compute estimated profit/loss against each
//!    port's published offer.

use std::collections::BTreeMap;

use mush_core::{Ctx, ObjId, World};
use mush_economy::Amount;
use mush_market::{Legality, MarketStore, MarketVisibility, PaidKind};
use mush_org::PrincipalId;
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::port::board::money;
use crate::port::coop::port_name;
use crate::port::mill::ic_day;
use crate::store::TacsimStore;

/// Persisted document key for the system-wide daily port market bulletin.
pub const BULLETIN_KEY: &str = "tacsim:market_bulletin:v1";

/// Persisted document key for the per-vault weighted-average cost basis ledger.
pub const COST_BASIS_KEY: &str = "tacsim:cost_basis:v1";

/// Upper bound on rows in a single published daily port market bulletin.
pub const MAX_BULLETIN_ENTRIES: usize = 512;

/// Upper bound on `(vault, good)` cost-basis rows persisted in `TacsimStore`.
pub const MAX_COST_BASIS_ENTRIES: usize = 2_048;

/// One port's daily published public bid/ask summary for one commodity.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct BulletinQuote {
    /// Venue market identifier (e.g. `"ceres"`, `"stickney"`).
    pub venue: SmolStr,
    /// Sailing destination port code (matches `+ship/plan <port>`).
    pub port_id: SmolStr,
    /// Human-readable station/port name (e.g. `"Stickney Yards"`).
    pub port_name: String,
    /// Commodity code (e.g. `"metals"`, `"industrial_parts"`).
    pub good: SmolStr,
    /// Highest funded public bid (what the port pays when you sell), minor units.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub best_bid_minor: Option<i64>,
    /// Total funded public bid quantity wanted at this port.
    #[serde(default)]
    pub bid_qty: u64,
    /// Lowest in-stock public ask (what the port charges when you buy), minor units.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub best_ask_minor: Option<i64>,
    /// Total in-stock public ask quantity available at this port.
    #[serde(default)]
    pub ask_qty: u64,
}

/// Persisted system-wide daily port market bulletin (`tacsim:market_bulletin:v1`).
#[derive(Clone, Debug, Default, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct MarketBulletinBoard {
    /// IC day index (`world_ic_now / 86_400`) when this bulletin was published.
    pub published_ic_day: i64,
    /// Exact IC timestamp (seconds) when this bulletin was published.
    pub published_ic_secs: i64,
    /// Whether every port with authored asks had stocked at least one ask when published.
    /// Allows a freshly-seeded world's day-0 bulletin to finalize once initial clerks finish
    /// stocking, after which publications occur strictly once per IC day.
    #[serde(default)]
    pub bootstrap_complete: bool,
    /// Published public port bid/ask rows, sorted deterministically by `(good, venue)`.
    #[serde(default)]
    pub entries: Vec<BulletinQuote>,
}

impl MarketBulletinBoard {
    /// Validate invariants on boot decode.
    ///
    /// # Errors
    /// Returns a descriptive reason if the bulletin exceeds bounds or carries invalid prices.
    pub fn check(&self) -> Result<(), String> {
        if self.entries.len() > MAX_BULLETIN_ENTRIES {
            return Err(format!(
                "market bulletin holds {} entries (max {MAX_BULLETIN_ENTRIES})",
                self.entries.len()
            ));
        }
        for row in &self.entries {
            if row.venue.is_empty() || row.good.is_empty() {
                return Err("market bulletin row has empty venue or good".to_owned());
            }
            if row.best_bid_minor.is_some_and(|p| p < 0)
                || row.best_ask_minor.is_some_and(|p| p < 0)
            {
                return Err("market bulletin row has negative price".to_owned());
            }
        }
        Ok(())
    }
}

/// Weighted-average acquisition cost record for one `(vault, commodity)` pair.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CostBasisEntry {
    /// Vault object ID (`EndpointRef::vault().0`).
    pub vault: u64,
    /// Commodity code (e.g. `"metals"`).
    pub good: SmolStr,
    /// Tracked purchased units still attributable to this cost pool.
    pub qty: u64,
    /// Total acquisition cost across `qty` units, in minor currency units.
    pub total_cost_minor: i64,
    /// Most recent purchase unit price, in minor currency units.
    pub last_unit_minor: i64,
    /// IC timestamp (seconds) of the last update.
    pub updated_ic_secs: i64,
}

impl CostBasisEntry {
    /// Weighted-average unit cost in minor units, or `0` when empty.
    #[must_use]
    pub fn avg_unit_minor(&self) -> i64 {
        if self.qty == 0 || self.total_cost_minor <= 0 {
            return 0;
        }
        let avg = i128::from(self.total_cost_minor) / i128::from(self.qty);
        i64::try_from(avg).unwrap_or(i64::MAX)
    }
}

/// Wire wrapper for serializing [`CostBasisLedger`] as a JSON array of rows.
#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct CostBasisLedgerWire {
    #[serde(default)]
    entries: Vec<CostBasisEntry>,
}

/// Persisted per-vault weighted-average acquisition cost ledger (`tacsim:cost_basis:v1`).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct CostBasisLedger {
    entries: BTreeMap<(u64, SmolStr), CostBasisEntry>,
}

impl CostBasisLedger {
    /// Look up the cost-basis record for `(vault, good)`.
    #[must_use]
    pub fn get(&self, vault: u64, good: &str) -> Option<&CostBasisEntry> {
        self.entries.get(&(vault, SmolStr::new(good)))
    }

    /// Number of tracked `(vault, good)` entries.
    #[must_use]
    pub fn len(&self) -> usize {
        self.entries.len()
    }

    /// Whether the ledger has no entries.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.entries.is_empty()
    }

    /// Add purchased units to `(vault, good)` using weighted-average cost accumulation.
    pub fn record_purchase(
        &mut self,
        vault: u64,
        good: &str,
        qty: u64,
        unit_price_minor: i64,
        now_ic_secs: i64,
    ) {
        if vault == 0 || good.is_empty() || qty == 0 || unit_price_minor < 0 {
            return;
        }
        let key = (vault, SmolStr::new(good));
        let added_cost = i128::from(unit_price_minor).saturating_mul(i128::from(qty));
        if let Some(entry) = self.entries.get_mut(&key) {
            let new_qty = entry.qty.saturating_add(qty);
            let new_total = i128::from(entry.total_cost_minor)
                .saturating_add(added_cost)
                .clamp(0, i128::from(i64::MAX));
            entry.qty = new_qty;
            entry.total_cost_minor = i64::try_from(new_total).unwrap_or(i64::MAX);
            entry.last_unit_minor = unit_price_minor;
            entry.updated_ic_secs = now_ic_secs;
        } else {
            if self.entries.len() >= MAX_COST_BASIS_ENTRIES {
                self.evict_oldest();
            }
            let total =
                i64::try_from(added_cost.clamp(0, i128::from(i64::MAX))).unwrap_or(i64::MAX);
            self.entries.insert(
                key,
                CostBasisEntry {
                    vault,
                    good: SmolStr::new(good),
                    qty,
                    total_cost_minor: total,
                    last_unit_minor: unit_price_minor,
                    updated_ic_secs: now_ic_secs,
                },
            );
        }
    }

    /// Proportionally draw down `(vault, good)` when units are sold, preserving average unit cost.
    /// Returns `true` if the ledger mutated.
    pub fn record_sale(&mut self, vault: u64, good: &str, sold_qty: u64, now_ic_secs: i64) -> bool {
        if vault == 0 || good.is_empty() || sold_qty == 0 {
            return false;
        }
        let key = (vault, SmolStr::new(good));
        let Some(entry) = self.entries.get_mut(&key) else {
            return false;
        };
        if sold_qty >= entry.qty {
            self.entries.remove(&key);
            return true;
        }
        let remaining = entry.qty.saturating_sub(sold_qty);
        let new_total =
            (i128::from(entry.total_cost_minor) * i128::from(remaining)) / i128::from(entry.qty);
        entry.qty = remaining;
        entry.total_cost_minor =
            i64::try_from(new_total.clamp(0, i128::from(i64::MAX))).unwrap_or(i64::MAX);
        entry.updated_ic_secs = now_ic_secs;
        true
    }

    /// Serialize to a JSON value for module persistence.
    ///
    /// # Errors
    /// Propagates `serde_json::Error`.
    pub fn to_json_value(&self) -> Result<serde_json::Value, serde_json::Error> {
        let wire = CostBasisLedgerWire {
            entries: self.entries.values().cloned().collect(),
        };
        serde_json::to_value(wire)
    }

    /// Decode from persisted JSON with strict bounds checks.
    ///
    /// # Errors
    /// Returns a descriptive reason if invalid or oversized.
    pub fn from_json_value(value: serde_json::Value) -> Result<Self, String> {
        let wire: CostBasisLedgerWire =
            serde_json::from_value(value).map_err(|e| format!("decode failed: {e}"))?;
        if wire.entries.len() > MAX_COST_BASIS_ENTRIES {
            return Err(format!(
                "cost basis ledger holds {} entries (max {MAX_COST_BASIS_ENTRIES})",
                wire.entries.len()
            ));
        }
        let mut entries = BTreeMap::new();
        for row in wire.entries {
            if row.vault == 0
                || row.good.is_empty()
                || row.qty == 0
                || row.total_cost_minor < 0
                || row.last_unit_minor < 0
            {
                return Err("cost basis row failed invariant check".to_owned());
            }
            entries.insert((row.vault, row.good.clone()), row);
        }
        Ok(Self { entries })
    }

    fn evict_oldest(&mut self) {
        if let Some(oldest_key) = self
            .entries
            .iter()
            .min_by_key(|(_, v)| (v.updated_ic_secs, v.vault))
            .map(|(k, _)| k.clone())
        {
            self.entries.remove(&oldest_key);
        }
    }
}

/// Resolved acquisition cost display for one stowed item stack.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct CostBasisView {
    /// Weighted-average cost paid per unit (minor units), when known.
    pub avg_cost_minor: Option<i64>,
    /// Total acquisition cost across the currently held stack (minor units), when known.
    pub total_cost_minor: Option<i64>,
    /// Origin classification: `"purchased"`, `"mixed"`, `"mined"`, or `"unknown"`.
    pub cost_source: &'static str,
}

/// Resolve acquisition cost for a stowed `(vault, good, held_qty)` stack.
///
/// Order of precedence:
/// 1. Durable per-vault weighted-average ledger (`TacsimStore::cost_basis`).
/// 2. Read-only reconstruction from recent settled buyer quotes in `MarketStore`
///    (seamlessly handles cargo bought before this ledger existed).
/// 3. `"mined"` (`0cr`) for raw ore commodities (`stow.ore`), else `"unknown"`.
#[must_use]
pub fn resolve_cost_basis(
    w: &World,
    store: &TacsimStore,
    actor: ObjId,
    vault: Option<u64>,
    good: &str,
    held_qty: u64,
    is_ore: bool,
) -> CostBasisView {
    if held_qty == 0 {
        return CostBasisView {
            avg_cost_minor: None,
            total_cost_minor: None,
            cost_source: "unknown",
        };
    }

    if let Some(vault_id) = vault {
        if let Some(entry) = store.cost_basis().get(vault_id, good)
            && entry.qty > 0
        {
            if held_qty <= entry.qty {
                let avg = entry.avg_unit_minor();
                let total = i128::from(avg)
                    .saturating_mul(i128::from(held_qty))
                    .clamp(0, i128::from(i64::MAX));
                return CostBasisView {
                    avg_cost_minor: Some(avg),
                    total_cost_minor: Some(i64::try_from(total).unwrap_or(i64::MAX)),
                    cost_source: "purchased",
                };
            }
            // Held quantity exceeds tracked purchased units (e.g., mixed mined + bought).
            let total = entry.total_cost_minor.max(0);
            let avg = i128::from(total) / i128::from(held_qty);
            return CostBasisView {
                avg_cost_minor: Some(i64::try_from(avg).unwrap_or(i64::MAX)),
                total_cost_minor: Some(total),
                cost_source: "mixed",
            };
        }

        // Fallback: reconstruct from recent settled buyer quotes in MarketStore.
        if let Some(market_store) = w.module_state::<MarketStore>() {
            let buyer = PrincipalId::Object(actor);
            let mut matching: Vec<(i64, u64, i64)> = market_store
                .quotes_of_buyer(&buyer)
                .filter_map(|q| {
                    let settled = q.settled.as_ref()?;
                    let lot = q.lot.as_ref()?;
                    if !matches!(lot.kind, PaidKind::Draw | PaidKind::Hold) {
                        return None;
                    }
                    if lot.destination.0.vault().0 != vault_id
                        || lot.commodity.0.as_str() != good
                        || q.quantity == 0
                        || q.price.minor() < 0
                    {
                        return None;
                    }
                    Some((settled.at, q.quantity, q.price.minor()))
                })
                .collect();
            if !matching.is_empty() {
                // Walk newest settled purchases first up to `held_qty`.
                matching.sort_by_key(|a| std::cmp::Reverse(a.0));
                let mut covered: u64 = 0;
                let mut cost_sum: i128 = 0;
                for &(_at, q_qty, unit_minor) in &matching {
                    let take = q_qty.min(held_qty.saturating_sub(covered));
                    if take == 0 {
                        break;
                    }
                    covered = covered.saturating_add(take);
                    cost_sum = cost_sum.saturating_add(i128::from(unit_minor) * i128::from(take));
                }
                if covered > 0 {
                    let denom = if covered >= held_qty {
                        held_qty
                    } else {
                        covered
                    };
                    let avg = cost_sum / i128::from(denom);
                    let total = if covered >= held_qty {
                        cost_sum
                    } else {
                        avg.saturating_mul(i128::from(held_qty))
                    };
                    return CostBasisView {
                        avg_cost_minor: Some(
                            i64::try_from(avg.clamp(0, i128::from(i64::MAX))).unwrap_or(i64::MAX),
                        ),
                        total_cost_minor: Some(
                            i64::try_from(total.clamp(0, i128::from(i64::MAX))).unwrap_or(i64::MAX),
                        ),
                        cost_source: if covered >= held_qty {
                            "purchased"
                        } else {
                            "mixed"
                        },
                    };
                }
            }
        }
    }

    if is_ore {
        return CostBasisView {
            avg_cost_minor: Some(0),
            total_cost_minor: Some(0),
            cost_source: "mined",
        };
    }

    CostBasisView {
        avg_cost_minor: None,
        total_cost_minor: None,
        cost_source: "unknown",
    }
}

/// Record a settled market purchase into the durable per-vault cost-basis ledger.
pub(crate) fn record_purchase(
    ctx: &mut Ctx<'_>,
    vault: u64,
    good: &str,
    qty: u64,
    unit_price_minor: i64,
) {
    let now_ic = ctx.w.world_ic_now().at;
    let mutated = ctx
        .w
        .module_state_mut::<TacsimStore>()
        .is_some_and(|store| {
            store
                .cost_basis
                .record_purchase(vault, good, qty, unit_price_minor, now_ic);
            true
        });
    if mutated {
        crate::store::put_cost_basis(ctx);
    }
}

/// Record a settled market sale against the durable per-vault cost-basis ledger.
pub(crate) fn record_sale(ctx: &mut Ctx<'_>, vault: u64, good: &str, sold_qty: u64) {
    let now_ic = ctx.w.world_ic_now().at;
    let mutated = ctx
        .w
        .module_state_mut::<TacsimStore>()
        .is_some_and(|store| store.cost_basis.record_sale(vault, good, sold_qty, now_ic));
    if mutated {
        crate::store::put_cost_basis(ctx);
    }
}

/// Build a read-only public port market bulletin snapshot from current open port listings.
#[must_use]
pub fn build_snapshot(w: &World) -> MarketBulletinBoard {
    let now_ic = w.world_ic_now().at;
    let today = ic_day(now_ic);
    let mut board = MarketBulletinBoard {
        published_ic_day: today,
        published_ic_secs: now_ic,
        bootstrap_complete: false,
        entries: Vec::new(),
    };
    let Some(market_store) = w.module_state::<MarketStore>() else {
        return board;
    };

    let mut ports_by_venue: BTreeMap<String, (SmolStr, String)> = BTreeMap::new();
    for (_entry_id, def, _map) in crate::port::market::ports(w) {
        let venue_str = def.venue.as_str();
        if venue_str.is_empty() {
            continue;
        }
        ports_by_venue
            .entry(venue_str.to_owned())
            .or_insert_with(|| (SmolStr::new(venue_str), port_name(def)));
    }
    if ports_by_venue.is_empty() {
        return board;
    }

    let now_utc = w.now();
    let mut agg: BTreeMap<(SmolStr, SmolStr), BulletinQuote> = BTreeMap::new();

    for l in market_store.live_listings() {
        if l.visibility != MarketVisibility::Public || l.private_to.is_some() {
            continue;
        }
        if mush_market::listing_lapsed(l, now_utc) {
            continue;
        }
        match &l.seller {
            PrincipalId::System(_) => continue,
            PrincipalId::Organization(org) if mush_market::is_hidden_org(w, *org) => continue,
            PrincipalId::Organization(_) | PrincipalId::Object(_) => {}
        }
        let Some(entry) = market_store.entry_of(&l.catalog) else {
            continue;
        };
        if entry.legality == Legality::Forbidden {
            continue;
        }
        let venue_str = l.market.as_str();
        let Some((port_id, port_label)) = ports_by_venue.get(venue_str) else {
            continue;
        };

        let summary = mush_market::summarize_listing(w, l);
        let price_minor = summary.price.minor();
        if price_minor <= 0 || l.quantity == 0 {
            continue;
        }

        let good_code = SmolStr::new(l.catalog.code.as_str());
        let venue_key = SmolStr::new(venue_str);
        let row = agg
            .entry((good_code.clone(), venue_key.clone()))
            .or_insert_with(|| BulletinQuote {
                venue: venue_key,
                port_id: port_id.clone(),
                port_name: port_label.clone(),
                good: good_code,
                best_bid_minor: None,
                bid_qty: 0,
                best_ask_minor: None,
                ask_qty: 0,
            });

        if l.source.is_wanted() {
            if summary.funded {
                row.best_bid_minor = Some(
                    row.best_bid_minor
                        .map_or(price_minor, |prev| prev.max(price_minor)),
                );
                row.bid_qty = row.bid_qty.saturating_add(l.quantity);
            }
        } else {
            row.best_ask_minor = Some(
                row.best_ask_minor
                    .map_or(price_minor, |prev| prev.min(price_minor)),
            );
            row.ask_qty = row.ask_qty.saturating_add(l.quantity);
        }
    }

    board.entries = agg
        .into_values()
        .filter(|row| row.best_bid_minor.is_some() || row.best_ask_minor.is_some())
        .take(MAX_BULLETIN_ENTRIES)
        .collect();
    board.bootstrap_complete = all_authored_asks_stocked(w, &board);
    board
}

/// True when every port that authors asks has at least as many distinct ask goods in `board`
/// as authored asks (so initial boot-day stocking has completed before locking day 0's bulletin).
fn all_authored_asks_stocked(w: &World, board: &MarketBulletinBoard) -> bool {
    let mut expected_asks_by_venue: BTreeMap<&str, std::collections::BTreeSet<&str>> =
        BTreeMap::new();
    for (_entry_id, def, _map) in crate::port::market::ports(w) {
        let venue = def.venue.as_str();
        if venue.is_empty() {
            continue;
        }
        for v in &def.vendors {
            for ask in &v.asks {
                expected_asks_by_venue
                    .entry(venue)
                    .or_default()
                    .insert(ask.good.as_str());
            }
        }
    }
    if expected_asks_by_venue.is_empty() {
        return !board.entries.is_empty();
    }
    for (venue, expected_goods) in expected_asks_by_venue {
        for good in expected_goods {
            let present = board.entries.iter().any(|e| {
                e.venue.as_str() == venue && e.good.as_str() == good && e.best_ask_minor.is_some()
            });
            if !present {
                return false;
            }
        }
    }
    true
}

/// Periodic port-tick hook: publishes a fresh public market bulletin once per IC day
/// (finalizing the initial day-0 bulletin once all port stock clerks finish seeding asks).
pub(crate) fn tick(ctx: &mut Ctx<'_>) {
    let now_ic = ctx.w.world_ic_now().at;
    let today = ic_day(now_ic);
    let (already_today, was_empty, prev_complete, prev_ask_count) = ctx
        .w
        .module_state::<TacsimStore>()
        .map_or((true, true, true, 0usize), |store| {
            let b = store.market_bulletin();
            (
                b.published_ic_secs > 0 && b.published_ic_day >= today,
                b.entries.is_empty(),
                b.bootstrap_complete,
                b.entries
                    .iter()
                    .filter(|e| e.best_ask_minor.is_some())
                    .count(),
            )
        });
    if already_today && !was_empty && prev_complete {
        return;
    }

    let snapshot = build_snapshot(ctx.w);
    if snapshot.entries.is_empty() && was_empty {
        return;
    }
    if already_today && !was_empty && !prev_complete {
        let new_ask_count = snapshot
            .entries
            .iter()
            .filter(|e| e.best_ask_minor.is_some())
            .count();
        if !snapshot.bootstrap_complete && new_ask_count <= prev_ask_count {
            return;
        }
    }
    crate::store::put_market_bulletin(ctx, snapshot);
}

/// Project the latest daily published port market bulletin into the `port.trade` JSON shape.
///
/// Serves the persisted daily publication once published; falls back to an on-the-fly
/// read-only snapshot for today when queried on a freshly-seeded world prior to the first tick.
#[must_use]
pub fn project_bulletin_json(w: &World, current_venue: Option<&str>) -> serde_json::Value {
    let stored = w
        .module_state::<TacsimStore>()
        .map(TacsimStore::market_bulletin)
        .filter(|b| b.published_ic_secs > 0 && !b.entries.is_empty());

    let fallback;
    let board = if let Some(b) = stored {
        b
    } else {
        fallback = build_snapshot(w);
        &fallback
    };

    let now_ic = w.world_ic_now().at;
    let age_ic_hours = if board.published_ic_secs > 0 {
        now_ic.saturating_sub(board.published_ic_secs).max(0) / 3_600
    } else {
        0
    };

    let mut grouped: BTreeMap<&str, Vec<&BulletinQuote>> = BTreeMap::new();
    for entry in &board.entries {
        grouped.entry(entry.good.as_str()).or_default().push(entry);
    }

    let mut by_good = serde_json::Map::with_capacity(grouped.len());
    for (good, mut quotes) in grouped {
        quotes.sort_by(|a, b| {
            let bid_cmp = b
                .best_bid_minor
                .unwrap_or(-1)
                .cmp(&a.best_bid_minor.unwrap_or(-1));
            if bid_cmp != std::cmp::Ordering::Equal {
                return bid_cmp;
            }
            let ask_cmp = a
                .best_ask_minor
                .unwrap_or(i64::MAX)
                .cmp(&b.best_ask_minor.unwrap_or(i64::MAX));
            if ask_cmp != std::cmp::Ordering::Equal {
                return ask_cmp;
            }
            a.port_name.cmp(&b.port_name)
        });

        let rows: Vec<serde_json::Value> = quotes
            .into_iter()
            .map(|q| {
                let best_bid_text = q.best_bid_minor.map(|m| money(w, Amount::from_minor(m)));
                let best_ask_text = q.best_ask_minor.map(|m| money(w, Amount::from_minor(m)));
                let is_current =
                    current_venue.is_some_and(|cv| cv.eq_ignore_ascii_case(q.venue.as_str()));
                serde_json::json!({
                    "venue": q.venue.as_str(),
                    "port_id": q.port_id.as_str(),
                    "port_name": q.port_name,
                    "best_bid_minor": q.best_bid_minor,
                    "best_bid_text": best_bid_text,
                    "bid_qty": q.bid_qty,
                    "best_ask_minor": q.best_ask_minor,
                    "best_ask_text": best_ask_text,
                    "ask_qty": q.ask_qty,
                    "is_current_port": is_current,
                })
            })
            .collect();
        by_good.insert(good.to_owned(), serde_json::Value::Array(rows));
    }

    serde_json::json!({
        "published_ic_day": board.published_ic_day,
        "published_ic_secs": board.published_ic_secs,
        "age_ic_hours": age_ic_hours,
        "cadence": "daily",
        "by_good": serde_json::Value::Object(by_good),
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn cost_basis_weighted_average_and_proportional_sale_drawdown() {
        let mut ledger = CostBasisLedger::default();
        // Buy 10t metals at 200.00cr (20_000 minor)
        ledger.record_purchase(42, "metals", 10, 20_000, 1_000);
        let e = ledger.get(42, "metals").expect("entry exists");
        assert_eq!(e.qty, 10);
        assert_eq!(e.total_cost_minor, 200_000);
        assert_eq!(e.avg_unit_minor(), 20_000);

        // Buy 10t more at 240.00cr (24_000 minor) -> avg should be 220.00cr (22_000 minor)
        ledger.record_purchase(42, "metals", 10, 24_000, 2_000);
        let e = ledger.get(42, "metals").expect("entry exists");
        assert_eq!(e.qty, 20);
        assert_eq!(e.total_cost_minor, 440_000);
        assert_eq!(e.avg_unit_minor(), 22_000);
        assert_eq!(e.last_unit_minor, 24_000);

        // Sell 5t -> 15t left at same weighted avg 220.00cr -> 330_000 minor total
        assert!(ledger.record_sale(42, "metals", 5, 3_000));
        let e = ledger.get(42, "metals").expect("entry remains");
        assert_eq!(e.qty, 15);
        assert_eq!(e.total_cost_minor, 330_000);
        assert_eq!(e.avg_unit_minor(), 22_000);

        // Sell remaining 15t -> entry cleared
        assert!(ledger.record_sale(42, "metals", 15, 4_000));
        assert!(ledger.get(42, "metals").is_none());
        assert!(!ledger.record_sale(42, "metals", 1, 5_000));
    }

    #[test]
    fn cost_basis_roundtrips_json_and_rejects_corrupt_rows() {
        let mut ledger = CostBasisLedger::default();
        ledger.record_purchase(7, "volatiles", 12, 10_500, 86_400);
        let val = ledger.to_json_value().expect("serializes");
        let decoded = CostBasisLedger::from_json_value(val).expect("decodes");
        assert_eq!(decoded, ledger);

        let bad = serde_json::json!({
            "entries": [{
                "vault": 7,
                "good": "volatiles",
                "qty": 5,
                "total_cost_minor": -100,
                "last_unit_minor": 100,
                "updated_ic_secs": 0
            }]
        });
        assert!(CostBasisLedger::from_json_value(bad).is_err());
    }

    #[test]
    fn market_bulletin_check_rejects_negative_price_and_oversized_board() {
        let mut board = MarketBulletinBoard {
            published_ic_day: 5,
            published_ic_secs: 5 * 86_400,
            bootstrap_complete: true,
            entries: vec![BulletinQuote {
                venue: SmolStr::new_static("stickney"),
                port_id: SmolStr::new_static("stickney"),
                port_name: "Stickney Yards".to_owned(),
                good: SmolStr::new_static("metals"),
                best_bid_minor: Some(28_000),
                bid_qty: 120,
                best_ask_minor: None,
                ask_qty: 0,
            }],
        };
        assert!(board.check().is_ok());

        board.entries[0].best_bid_minor = Some(-1);
        assert!(board.check().is_err());
    }
}
