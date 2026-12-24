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
//!    every station first. It is common knowledge and free, and it is the only remote view of a
//!    board (Q-53-10): `+market/list` and `+market/depth` for another port print its rows and
//!    their age (`board_lines`).
//!
//! 2. **What a person paid for what they hold** (`tacsim:cost_basis:v1`; Q-53-11):
//!    a weighted-average purchase cost per `(owner, vault, good)`, so a hull's next captain never
//!    reads the last one's prices. A purchase is counted as it settles, and each port tick brings
//!    the rows into step with the vaults (`CostBasisLedger::settle`): whatever took goods out (a
//!    sale, a burn, a delivery, a meal), a row is never larger than what its vault holds, and a
//!    person's own `@inv/move` carries the cost with the goods. Ore a person's own rig unloads
//!    joins their row at no cost. It is a display estimate: no fee, share or law may read it.

use std::borrow::Cow;
use std::collections::BTreeMap;

use mush_core::{CanonicalId, Ctx, ObjId, World};
use mush_economy::{Amount, VaultId};
use mush_inventory::EndpointRef;
use mush_market::{Legality, MarketStore, MarketVisibility};
use mush_org::PrincipalId;
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::port::board::money;
use crate::port::coop::port_name;
use crate::port::mill::ic_day;
use crate::store::TacsimStore;

/// Persisted document key for the system-wide daily port market bulletin.
pub const BULLETIN_KEY: &str = "tacsim:market_bulletin:v1";

/// Persisted document key for the cost basis ledger.
pub const COST_BASIS_KEY: &str = "tacsim:cost_basis:v1";

/// Upper bound on rows in a single published daily port market bulletin.
/// Each row is some 280 bytes of the `port.trade` frame, which is held to 128 KiB.
pub const MAX_BULLETIN_ENTRIES: usize = 384;

/// Upper bound on `(owner, vault, good)` cost-basis rows persisted in `TacsimStore`.
pub const MAX_COST_BASIS_ENTRIES: usize = 2_048;

/// Upper bound on arrivals waiting for the next port tick.
const MAX_ARRIVALS: usize = 256;

/// Upper bound on the moves remembered as counted.
const MAX_COUNTED: usize = 1_024;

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
    /// How much is wanted at `best_bid_minor`: what a sale at that price can count on.
    pub best_bid_qty: u64,
    /// Total funded public bid quantity wanted at this port, at every price.
    #[serde(default)]
    pub bid_qty: u64,
    /// Lowest in-stock public ask (what the port charges when you buy), minor units.
    #[serde(default, skip_serializing_if = "Option::is_none")]
    pub best_ask_minor: Option<i64>,
    /// How much is on offer at `best_ask_minor`: what that price buys.
    pub best_ask_qty: u64,
    /// Total in-stock public ask quantity available at this port, at every price.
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
    /// Whether the first stocking is over: every authored ask was on sale once, or the IC day of
    /// the first bulletin has passed. Until then a new world's bulletin follows its clerks; after
    /// that there is one publication an IC day.
    #[serde(default)]
    pub bootstrap_complete: bool,
    /// Published public port bid/ask rows, sorted deterministically by `(good, venue)`.
    #[serde(default)]
    pub entries: Vec<BulletinQuote>,
}

impl MarketBulletinBoard {
    /// Whole IC hours since it was published.
    fn age_ic_hours(&self, w: &World) -> i64 {
        if self.published_ic_secs <= 0 {
            return 0;
        }
        let age = w.world_ic_now().at.saturating_sub(self.published_ic_secs);
        age.max(0) / 3_600
    }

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

/// **What one person paid for one good in one vault** (Q-53-11).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct CostBasisEntry {
    /// Who paid.
    pub owner: ObjId,
    /// Vault object ID (`EndpointRef::vault().0`).
    pub vault: u64,
    /// Commodity code (e.g. `"metals"`).
    pub good: SmolStr,
    /// Units this row still answers for, bought or mined.
    pub qty: u64,
    /// Total acquisition cost across `qty` units, in minor currency units.
    pub total_cost_minor: i64,
    /// Most recent purchase unit price, in minor currency units.
    pub last_unit_minor: i64,
    /// IC timestamp (seconds) of the last update.
    pub updated_ic_secs: i64,
    /// Whether some of it is ore its owner mined, at no cost.
    #[serde(default)]
    pub mined: bool,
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

    /// Take `qty` units out at the average cost, leaving the rest.
    fn split_off(&mut self, qty: u64) -> Self {
        let qty = qty.min(self.qty);
        let rest = self.qty.saturating_sub(qty);
        let kept =
            i128::from(self.total_cost_minor) * i128::from(rest) / i128::from(self.qty.max(1));
        let kept = i64::try_from(kept).unwrap_or(i64::MAX);
        let out = Self {
            qty,
            total_cost_minor: self.total_cost_minor.saturating_sub(kept),
            ..self.clone()
        };
        self.qty = rest;
        self.total_cost_minor = kept;
        out
    }
}

/// A settled purchase, or ore just unloaded, that waits for the next [`CostBasisLedger::settle`]:
/// a settlement is heard on the economy's context, where a vault cannot be read.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Arrival {
    /// What came, for whom, into which vault.
    bought: CostBasisEntry,
    /// The real second from which its owner could have moved it on. A purchase settles up to
    /// minutes after its goods land.
    since: i64,
}

/// One person's move of goods between two vaults of theirs.
#[derive(Clone, Debug)]
struct Move {
    /// Its applied marker's id.
    marker: SmolStr,
    /// The real second it was asked for.
    wall: i64,
    /// The vault it went to.
    to: u64,
    /// How much.
    units: u64,
}

/// How much of one [`Move`] has already carried a cost, so that no later look carries it again.
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct Counted {
    marker: SmolStr,
    wall: i64,
    units: u64,
}

/// What [`CostBasisLedger::settle`] reads of the vaults.
trait Vaults {
    /// The units of `good` in `vault`; `None` when they cannot be read.
    fn held(&self, vault: u64, good: &str) -> Option<u64>;
    /// `owner`'s own moves of `good` out of `vault` since the real second `since`, oldest first.
    fn moved(&self, owner: ObjId, vault: u64, good: &str, since: i64) -> Vec<Move>;
}

/// How far before the last look a move is still looked for, real seconds: a move is stamped as it
/// is asked for and commits a little later.
const MOVE_SLACK_SECS: i64 = 10;

/// How far back any look goes, real seconds, and so how long a counted move is remembered: a
/// purchase settles inside its contract's window.
const MOVE_LOOK_BACK_SECS: i64 = 2 * mush_market::DRAW_WINDOW_SECS;

/// Wire wrapper for serializing [`CostBasisLedger`] as a JSON array of rows.
#[derive(Clone, Debug, Default, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
struct CostBasisLedgerWire {
    #[serde(default)]
    entries: Vec<CostBasisEntry>,
    #[serde(default)]
    arrivals: Vec<Arrival>,
    #[serde(default)]
    counted: Vec<Counted>,
}

/// **Every person's purchase costs** (`tacsim:cost_basis:v1`; Q-53-11).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct CostBasisLedger {
    entries: BTreeMap<(ObjId, u64, SmolStr), CostBasisEntry>,
    /// Arrivals not yet counted in, oldest first.
    arrivals: Vec<Arrival>,
    /// Moves that carried a cost within [`MOVE_LOOK_BACK_SECS`], oldest first.
    counted: Vec<Counted>,
    /// The real second of the last [`Self::settle`]; `0` before the first after a boot.
    looked: i64,
}

impl CostBasisLedger {
    /// What `owner` paid for the `good` in `vault`.
    #[must_use]
    pub fn get(&self, owner: ObjId, vault: u64, good: &str) -> Option<&CostBasisEntry> {
        self.entries.get(&(owner, vault, SmolStr::new(good)))
    }

    /// Number of tracked `(owner, vault, good)` entries.
    #[must_use]
    pub fn len(&self) -> usize {
        self.entries.len()
    }

    /// Whether the ledger has no entries.
    #[must_use]
    pub fn is_empty(&self) -> bool {
        self.entries.is_empty()
    }

    /// Count `row` into the ledger, averaging its cost with what is there.
    fn add(&mut self, row: CostBasisEntry) {
        if row.vault == 0
            || row.good.is_empty()
            || row.qty == 0
            || row.total_cost_minor < 0
            || row.last_unit_minor < 0
        {
            return;
        }
        let key = (row.owner, row.vault, row.good.clone());
        if let Some(entry) = self.entries.get_mut(&key) {
            entry.qty = entry.qty.saturating_add(row.qty);
            entry.total_cost_minor = entry.total_cost_minor.saturating_add(row.total_cost_minor);
            entry.last_unit_minor = row.last_unit_minor;
            entry.updated_ic_secs = row.updated_ic_secs;
            entry.mined |= row.mined;
        } else {
            if self.entries.len() >= MAX_COST_BASIS_ENTRIES {
                self.evict_oldest();
            }
            self.entries.insert(key, row);
        }
    }

    /// Keep an arrival for the next [`Self::settle`].
    fn arrive(&mut self, arrival: Arrival) {
        if self.arrivals.len() >= MAX_ARRIVALS {
            self.arrivals.remove(0);
        }
        self.arrivals.push(arrival);
    }

    /// **Bring every row into step with the vaults.** Goods without a known cost leave a vault
    /// first, so a row is cut only when its vault holds less than it answers for. What the row
    /// lost follows its owner's own moves, and the cost of anything else that left is forgotten.
    /// The arrivals since are counted in after that cut, so they are never averaged with goods that
    /// are gone; a move made while a purchase waited to settle is looked for from its deal on, and
    /// no move carries more than it took. Returns whether the ledger changed.
    fn settle(&mut self, vaults: &impl Vaults, now: i64) -> bool {
        let looked = std::mem::replace(&mut self.looked, now);
        let since = if looked == 0 {
            now
        } else {
            looked.saturating_sub(MOVE_SLACK_SECS)
        };
        // How much came into each vault, and from when it was there.
        let mut came: BTreeMap<(u64, SmolStr), (u64, i64)> = BTreeMap::new();
        for Arrival { bought, since } in &self.arrivals {
            let (units, first) = came
                .entry((bought.vault, bought.good.clone()))
                .or_insert((0, *since));
            *units = units.saturating_add(bought.qty);
            *first = (*first).min(*since);
        }
        let mut changed = false;
        let mut gone: Vec<(CostBasisEntry, i64)> = Vec::new();
        for row in self.entries.values_mut() {
            let Some(held) = vaults.held(row.vault, &row.good) else {
                continue;
            };
            let (units, first) = came
                .get(&(row.vault, row.good.clone()))
                .copied()
                .unwrap_or((0, since));
            let stayed = held.saturating_sub(units);
            if row.qty > stayed {
                let out = row.split_off(row.qty.saturating_sub(stayed));
                gone.push((out, first.min(since)));
            }
        }
        for mut arrival in std::mem::take(&mut self.arrivals) {
            let Some(held) = vaults.held(arrival.bought.vault, &arrival.bought.good) else {
                self.arrivals.push(arrival);
                continue;
            };
            changed = true;
            let short = arrival.bought.qty.saturating_sub(held);
            if short > 0 {
                gone.push((arrival.bought.split_off(short), arrival.since));
            }
            self.add(arrival.bought);
        }
        changed |= !gone.is_empty();
        if !changed {
            return false;
        }
        let oldest = now.saturating_sub(MOVE_LOOK_BACK_SECS);
        self.counted.retain(|counted| counted.wall >= oldest);
        for (mut row, since) in gone {
            for moved in vaults.moved(row.owner, row.vault, &row.good, since.max(oldest)) {
                let mut carried = row.split_off(self.uncounted(&moved));
                if carried.qty > 0 {
                    self.count(&moved, carried.qty);
                    carried.vault = moved.to;
                    self.add(carried);
                }
            }
        }
        // A row a move or a second buyer's purchase filled past what its vault holds.
        for row in self.entries.values_mut() {
            if let Some(held) = vaults.held(row.vault, &row.good)
                && row.qty > held
            {
                let _ = row.split_off(row.qty.saturating_sub(held));
            }
        }
        self.entries.retain(|_, row| row.qty > 0);
        true
    }

    /// How much of `moved` has carried no cost yet.
    fn uncounted(&self, moved: &Move) -> u64 {
        let counted = self.counted.iter().find(|c| c.marker == moved.marker);
        moved
            .units
            .saturating_sub(counted.map_or(0, |counted| counted.units))
    }

    /// Remember that `units` of `moved` carried a cost.
    fn count(&mut self, moved: &Move, units: u64) {
        if let Some(counted) = self.counted.iter_mut().find(|c| c.marker == moved.marker) {
            counted.units = counted.units.saturating_add(units);
            return;
        }
        if self.counted.len() >= MAX_COUNTED {
            self.counted.remove(0);
        }
        self.counted.push(Counted {
            marker: moved.marker.clone(),
            wall: moved.wall,
            units,
        });
    }

    /// Serialize to a JSON value for module persistence.
    ///
    /// # Errors
    /// Propagates `serde_json::Error`.
    pub fn to_json_value(&self) -> Result<serde_json::Value, serde_json::Error> {
        let wire = CostBasisLedgerWire {
            entries: self.entries.values().cloned().collect(),
            arrivals: self.arrivals.clone(),
            counted: self.counted.clone(),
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
        let mut arrivals = wire.arrivals;
        arrivals.truncate(MAX_ARRIVALS);
        let mut counted = wire.counted;
        counted.truncate(MAX_COUNTED);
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
            entries.insert((row.owner, row.vault, row.good.clone()), row);
        }
        Ok(Self {
            entries,
            arrivals,
            counted,
            looked: 0,
        })
    }

    fn evict_oldest(&mut self) {
        if let Some(oldest_key) = self
            .entries
            .iter()
            .min_by_key(|(_, v)| (v.updated_ic_secs, v.vault, v.owner))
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

/// **What `actor` paid for the `held_qty` of `good` in `vault`** ([`CostBasisLedger`]). Ore they are
/// known to have mined is `"mined"` and cost nothing; goods nothing is known of are `"unknown"`.
#[must_use]
pub fn resolve_cost_basis(
    store: &TacsimStore,
    actor: ObjId,
    vault: Option<u64>,
    good: &str,
    held_qty: u64,
) -> CostBasisView {
    let bought = vault
        .filter(|_| held_qty > 0)
        .and_then(|vault| store.cost_basis().get(actor, vault, good))
        .filter(|entry| entry.qty > 0);
    let (cost, total, cost_source) = match bought {
        // Mined, and nothing bought with it.
        Some(entry) if entry.total_cost_minor == 0 => {
            if held_qty <= entry.qty {
                (Some(0), Some(0), "mined")
            } else {
                (None, None, "unknown")
            }
        }
        Some(entry) if held_qty <= entry.qty => {
            let avg = entry.avg_unit_minor();
            let total = i128::from(avg).saturating_mul(i128::from(held_qty));
            (
                Some(avg),
                Some(i64::try_from(total).unwrap_or(i64::MAX)),
                if entry.mined { "mixed" } else { "purchased" },
            )
        }
        // More is held than the row answers for.
        Some(entry) => {
            let total = entry.total_cost_minor.max(0);
            let avg = i128::from(total) / i128::from(held_qty);
            (
                Some(i64::try_from(avg).unwrap_or(i64::MAX)),
                Some(total),
                "mixed",
            )
        }
        None => (None, None, "unknown"),
    };
    CostBasisView {
        avg_cost_minor: cost,
        total_cost_minor: total,
        cost_source,
    }
}

/// Keep a person's settled purchase for the next [`settle_costs`].
pub(crate) fn record_purchase(
    ctx: &mut Ctx<'_>,
    buyer: ObjId,
    purchase: &mush_market::SettledPurchase<'_>,
) {
    let unit = purchase.price.minor();
    let Some(total) = i64::try_from(purchase.quantity)
        .ok()
        .and_then(|units| units.checked_mul(unit))
    else {
        return;
    };
    let bought = CostBasisEntry {
        owner: buyer,
        vault: purchase.destination.vault().0,
        good: SmolStr::new(purchase.commodity.as_str()),
        qty: purchase.quantity,
        total_cost_minor: total,
        last_unit_minor: unit,
        updated_ic_secs: ctx.w.world_ic_now().at,
        mined: false,
    };
    // The goods landed after the deal, and could be moved on before it settled.
    let since = purchase.accepted_at;
    arrive(ctx, [Arrival { bought, since }]);
}

/// Keep the ore a person's own rig just unloaded into `hold`, at no cost, for the next
/// [`settle_costs`].
pub(crate) fn record_mined(
    ctx: &mut Ctx<'_>,
    operator: ObjId,
    hold: VaultId,
    ore: &BTreeMap<CanonicalId, u64>,
) {
    let since = ctx.w.now().saturating_sub(MOVE_SLACK_SECS);
    let updated_ic_secs = ctx.w.world_ic_now().at;
    let landed = ore.iter().map(|(good, qty)| Arrival {
        bought: CostBasisEntry {
            owner: operator,
            vault: hold.0,
            good: SmolStr::new(good.as_str()),
            qty: *qty,
            total_cost_minor: 0,
            last_unit_minor: 0,
            updated_ic_secs,
            mined: true,
        },
        since,
    });
    arrive(ctx, landed);
}

fn arrive(ctx: &mut Ctx<'_>, arrivals: impl IntoIterator<Item = Arrival>) {
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        for arrival in arrivals {
            store.cost_basis.arrive(arrival);
        }
        crate::store::put_cost_basis(ctx);
    }
}

/// The vaults, through the port tick's own typed-state reads.
struct LiveVaults<'c, 'w>(&'c Ctx<'w>);

impl Vaults for LiveVaults<'_, '_> {
    fn held(&self, vault: u64, good: &str) -> Option<u64> {
        let good = CanonicalId::new(good).ok()?;
        crate::port_tick::read_held(self.0, EndpointRef(VaultId(vault)), &good).ok()
    }

    fn moved(&self, owner: ObjId, vault: u64, good: &str, since: i64) -> Vec<Move> {
        let from = EndpointRef(VaultId(vault));
        let Some(families) = self
            .0
            .w
            .module_state::<crate::port::families::PortHandles>()
            .and_then(|handles| handles.inventory.as_ref())
        else {
            return Vec::new();
        };
        let Ok(Some(ring)) = self.0.action_state(&families.marker_ring, &from) else {
            return Vec::new();
        };
        ring.entries()
            .iter()
            .filter(|entry| entry.wall >= since)
            .filter_map(|entry| {
                let marker = self.0.action_state(&families.applied, &entry.key).ok()??;
                let to = marker.to()?;
                (marker.kind() == mush_inventory::FACT_TRANSFERRED
                    && marker.actor() == owner
                    && marker.commodity().as_str() == good
                    && mush_inventory::may_take(self.0.w, owner, to))
                .then(|| Move {
                    marker: entry.key.clone(),
                    wall: entry.wall,
                    to: to.vault().0,
                    units: marker.quantity(),
                })
            })
            .collect()
    }
}

/// Port-tick hook: [`CostBasisLedger::settle`], persisted when it changed anything.
pub(crate) fn settle_costs(ctx: &mut Ctx<'_>) {
    let Some(mut ledger) = ctx
        .w
        .module_state_mut::<TacsimStore>()
        .map(|store| std::mem::take(&mut store.cost_basis))
    else {
        return;
    };
    let changed = ledger.settle(&LiveVaults(ctx), ctx.w.now());
    if let Some(store) = ctx.w.module_state_mut::<TacsimStore>() {
        store.cost_basis = ledger;
    }
    if changed {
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
                best_bid_qty: 0,
                bid_qty: 0,
                best_ask_minor: None,
                best_ask_qty: 0,
                ask_qty: 0,
            });

        if l.source.is_wanted() {
            // As far as the buyer can pay, and not all that is asked for (B-493).
            let buys = mush_market::bid_units(w, l);
            if buys > 0 {
                if row.best_bid_minor.is_none_or(|best| price_minor > best) {
                    row.best_bid_minor = Some(price_minor);
                    row.best_bid_qty = 0;
                }
                if row.best_bid_minor == Some(price_minor) {
                    row.best_bid_qty = row.best_bid_qty.saturating_add(buys);
                }
                row.bid_qty = row.bid_qty.saturating_add(buys);
            }
        } else {
            if row.best_ask_minor.is_none_or(|best| price_minor < best) {
                row.best_ask_minor = Some(price_minor);
                row.best_ask_qty = 0;
            }
            if row.best_ask_minor == Some(price_minor) {
                row.best_ask_qty = row.best_ask_qty.saturating_add(l.quantity);
            }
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

/// Periodic port-tick hook: publishes a fresh public market bulletin once per IC day. The first
/// day's follows the port stock clerks until all their asks are seeded.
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
                b.bootstrap_complete || (b.published_ic_secs > 0 && b.published_ic_day < today),
                b.entries
                    .iter()
                    .filter(|e| e.best_ask_minor.is_some())
                    .count(),
            )
        });
    if already_today && !was_empty && prev_complete {
        return;
    }

    let mut snapshot = build_snapshot(ctx.w);
    // The first stocking ends once, with its IC day at the latest: a house good that is never
    // restocked would hold it open for good (B-429).
    snapshot.bootstrap_complete |= prev_complete;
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

/// The bulletin as anyone may read it: the persisted daily publication once published, else an
/// on-the-fly read-only snapshot for today (a freshly-seeded world prior to the first tick).
fn published(w: &World) -> Cow<'_, MarketBulletinBoard> {
    w.module_state::<TacsimStore>()
        .map(TacsimStore::market_bulletin)
        .filter(|b| b.published_ic_secs > 0 && !b.entries.is_empty())
        .map_or_else(|| Cow::Owned(build_snapshot(w)), Cow::Borrowed)
}

/// **The goods in the daily bulletin's rows for `venue`**, by their code, with no price: which goods a
/// port deals in, as anybody may read it (Q-53-10).
pub(crate) fn goods_at(w: &World, venue: &str) -> Vec<SmolStr> {
    let board = published(w);
    let mut goods: Vec<SmolStr> = board
        .entries
        .iter()
        .filter(|row| row.venue == venue)
        .map(|row| row.good.clone())
        .collect();
    goods.sort();
    goods.dedup();
    goods
}

/// **`port`'s rows of the daily bulletin as text**, of one `good` when it is named: what
/// `+market/list` and `+market/depth` show of a port from elsewhere (Q-53-10).
pub(crate) fn board_lines(
    w: &World,
    port: &crate::port::PortDef,
    good: Option<&str>,
) -> Vec<String> {
    let board = published(w);
    let goods = w.module_state::<TacsimStore>().and_then(TacsimStore::goods);
    let price = |minor: Option<i64>, at_best: u64, in_all: u64, verb: &str| {
        minor.map(|minor| {
            let price = money(w, Amount::from_minor(minor));
            format!("{verb} at {price}, {at_best} at that price, {in_all} in all")
        })
    };
    let mut lines = vec![format!(
        "{}, from the daily bulletin, {} IC hours old. Prices there may have moved since.",
        port_name(port),
        board.age_ic_hours(w)
    )];
    for row in board.entries.iter().filter(|row| {
        row.venue.as_str() == port.venue.as_str() && good.is_none_or(|good| row.good == good)
    }) {
        let label = CanonicalId::new(row.good.as_str())
            .ok()
            .and_then(|id| goods?.good(&id))
            .map_or(row.good.as_str(), |good| good.label.as_str());
        let sides: Vec<String> = [
            price(
                row.best_ask_minor,
                row.best_ask_qty,
                row.ask_qty,
                "for sale",
            ),
            price(row.best_bid_minor, row.best_bid_qty, row.bid_qty, "wanted"),
        ]
        .into_iter()
        .flatten()
        .collect();
        lines.push(format!("  {label}: {}", sides.join("; ")));
    }
    if lines.len() == 1 {
        lines.push("  It lists nothing.".to_owned());
    }
    lines
}

/// Project the latest daily published port market bulletin (`published`) into the `port.trade`
/// JSON shape.
#[must_use]
pub fn project_bulletin_json(w: &World, current_venue: Option<&str>) -> serde_json::Value {
    let board = published(w);
    let age_ic_hours = board.age_ic_hours(w);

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
                    "best_bid_qty": q.best_bid_qty,
                    "bid_qty": q.bid_qty,
                    "best_ask_minor": q.best_ask_minor,
                    "best_ask_text": best_ask_text,
                    "best_ask_qty": q.best_ask_qty,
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

    /// Vaults a test fills by hand: what each holds, and every move out of one.
    #[derive(Default)]
    struct Shelf {
        held: BTreeMap<(u64, &'static str), u64>,
        moves: Vec<(ObjId, u64, &'static str, i64, u64, u64)>,
    }

    impl Vaults for Shelf {
        fn held(&self, vault: u64, good: &str) -> Option<u64> {
            Some(
                self.held
                    .iter()
                    .find(|((v, g), _)| *v == vault && *g == good)
                    .map_or(0, |(_, units)| *units),
            )
        }

        fn moved(&self, owner: ObjId, vault: u64, good: &str, since: i64) -> Vec<Move> {
            self.moves
                .iter()
                .enumerate()
                .filter(|(_, m)| m.0 == owner && m.1 == vault && m.2 == good && m.3 >= since)
                .map(|(n, m)| Move {
                    marker: SmolStr::new(n.to_string()),
                    wall: m.3,
                    to: m.4,
                    units: m.5,
                })
                .collect()
        }
    }

    const ADA: ObjId = ObjId(7);
    const BO: ObjId = ObjId(8);

    fn buy(ledger: &mut CostBasisLedger, owner: ObjId, vault: u64, qty: u64, unit: i64) {
        buy_at(ledger, owner, vault, qty, unit, 0);
    }

    /// [`buy`], its deal struck at the real second `since`.
    fn buy_at(
        ledger: &mut CostBasisLedger,
        owner: ObjId,
        vault: u64,
        qty: u64,
        unit: i64,
        since: i64,
    ) {
        ledger.arrive(Arrival {
            bought: CostBasisEntry {
                owner,
                vault,
                good: SmolStr::new_static("metals"),
                qty,
                total_cost_minor: i64::try_from(qty).expect("fits") * unit,
                last_unit_minor: unit,
                updated_ic_secs: 1_000,
                mined: false,
            },
            since,
        });
    }

    fn paid(ledger: &CostBasisLedger, owner: ObjId, vault: u64) -> Option<(u64, i64)> {
        ledger
            .get(owner, vault, "metals")
            .map(|row| (row.qty, row.avg_unit_minor()))
    }

    /// Two purchases average; whatever leaves takes its share of the cost, and the next purchase is
    /// never averaged with goods that are gone (review 53a B-040).
    #[test]
    fn a_row_averages_what_is_held_and_forgets_what_left() {
        let (mut ledger, mut shelf) = (CostBasisLedger::default(), Shelf::default());
        shelf.held.insert((42, "metals"), 20);
        buy(&mut ledger, ADA, 42, 10, 20_000);
        buy(&mut ledger, ADA, 42, 10, 24_000);
        assert!(ledger.settle(&shelf, 100));
        assert_eq!(paid(&ledger, ADA, 42), Some((20, 22_000)));
        assert!(!ledger.settle(&shelf, 105), "nothing changed");

        // Fifteen leave, and five more come at another price before the next look.
        shelf.held.insert((42, "metals"), 10);
        buy(&mut ledger, ADA, 42, 5, 30_000);
        assert!(ledger.settle(&shelf, 110));
        assert_eq!(paid(&ledger, ADA, 42), Some((10, 26_000)));

        shelf.held.insert((42, "metals"), 0);
        assert!(ledger.settle(&shelf, 115));
        assert!(ledger.is_empty());
    }

    /// An owner's own move carries the cost; nobody else's goods or moves touch it.
    #[test]
    fn a_move_carries_the_cost_and_a_row_is_its_owners_alone() {
        let (mut ledger, mut shelf) = (CostBasisLedger::default(), Shelf::default());
        shelf.held.insert((42, "metals"), 10);
        buy(&mut ledger, ADA, 42, 10, 20_000);
        assert!(ledger.settle(&shelf, 100));
        assert_eq!(paid(&ledger, BO, 42), None, "not Bo's");

        shelf.held.insert((42, "metals"), 3);
        shelf.held.insert((43, "metals"), 6);
        shelf.moves.push((BO, 42, "metals", 104, 44, 1));
        shelf.moves.push((ADA, 42, "metals", 104, 43, 6));
        assert!(ledger.settle(&shelf, 105));
        assert_eq!(paid(&ledger, ADA, 42), Some((3, 20_000)));
        assert_eq!(paid(&ledger, ADA, 43), Some((6, 20_000)));
        assert_eq!(paid(&ledger, ADA, 44), None);
        assert_eq!(ledger.len(), 2);
    }

    /// One move carries its goods' cost once, however often it is looked at: neither what is sold
    /// seconds after it nor a purchase struck after it goes along (review 53a B-040).
    #[test]
    fn a_move_carries_a_cost_once() {
        let (mut ledger, mut shelf) = (CostBasisLedger::default(), Shelf::default());
        shelf.held.insert((42, "metals"), 10);
        shelf.held.insert((43, "metals"), 5);
        buy(&mut ledger, ADA, 42, 10, 200);
        buy(&mut ledger, ADA, 43, 5, 100);
        assert!(ledger.settle(&shelf, 100));

        shelf.held.insert((42, "metals"), 5);
        shelf.held.insert((43, "metals"), 10);
        shelf.moves.push((ADA, 42, "metals", 104, 43, 5));
        assert!(ledger.settle(&shelf, 105));
        assert_eq!(paid(&ledger, ADA, 43), Some((10, 150)));

        // The other five are sold at once, while the move is still inside the slack.
        shelf.held.insert((42, "metals"), 0);
        assert!(ledger.settle(&shelf, 110));
        assert_eq!(paid(&ledger, ADA, 43), Some((10, 150)), "sold, not moved");

        // An hour later five more are bought and sold before the purchase settles; a restart
        // forgets nothing.
        let kept = ledger.to_json_value().expect("serializes");
        let mut ledger = CostBasisLedger::from_json_value(kept).expect("decodes");
        buy_at(&mut ledger, ADA, 42, 5, 900, 100);
        assert!(ledger.settle(&shelf, 3_700));
        assert_eq!(paid(&ledger, ADA, 43), Some((10, 150)), "an old move");
        assert_eq!(ledger.len(), 1);
    }

    /// Goods moved on while a purchase waited to settle keep their cost, the ones that were there
    /// before it and the new ones (review 53a B-040).
    #[test]
    fn a_move_before_the_purchase_settles_carries_its_cost() {
        let (mut ledger, mut shelf) = (CostBasisLedger::default(), Shelf::default());
        shelf.held.insert((42, "metals"), 40);
        buy(&mut ledger, ADA, 42, 40, 100);
        assert!(ledger.settle(&shelf, 100));

        // Forty more land at 200, and forty go to the locker, long before the deal settles.
        shelf.held.insert((43, "metals"), 40);
        shelf.moves.push((ADA, 42, "metals", 125, 43, 40));
        for now in [130, 160, 190] {
            assert!(!ledger.settle(&shelf, now), "nothing is missing yet");
        }
        buy_at(&mut ledger, ADA, 42, 40, 200, 105);
        assert!(ledger.settle(&shelf, 195));
        assert_eq!(paid(&ledger, ADA, 43), Some((40, 100)));
        assert_eq!(paid(&ledger, ADA, 42), Some((40, 200)));

        // Twenty more land at 300, and everything goes in one move before that deal settles: the
        // forty are missed at once, the twenty only as their deal settles.
        shelf.held.insert((42, "metals"), 0);
        shelf.held.insert((43, "metals"), 100);
        shelf.moves.push((ADA, 42, "metals", 199, 43, 60));
        assert!(ledger.settle(&shelf, 200));
        assert_eq!(paid(&ledger, ADA, 43), Some((80, 150)));
        buy_at(&mut ledger, ADA, 42, 20, 300, 196);
        assert!(ledger.settle(&shelf, 300));
        assert_eq!(paid(&ledger, ADA, 43), Some((100, 180)));
    }

    #[test]
    fn cost_basis_roundtrips_json_and_rejects_corrupt_rows() {
        let (mut ledger, mut shelf) = (CostBasisLedger::default(), Shelf::default());
        shelf.held.insert((7, "metals"), 12);
        buy(&mut ledger, ADA, 7, 12, 10_500);
        assert!(ledger.settle(&shelf, 0));
        buy(&mut ledger, ADA, 7, 1, 11_000);
        let val = ledger.to_json_value().expect("serializes");
        let decoded = CostBasisLedger::from_json_value(val).expect("decodes");
        assert_eq!(decoded, ledger);

        let row = |total: i64| {
            serde_json::json!({
                "entries": [{
                    "owner": 7,
                    "vault": 7,
                    "good": "volatiles",
                    "qty": 5,
                    "total_cost_minor": total,
                    "last_unit_minor": 100,
                    "updated_ic_secs": 0
                }]
            })
        };
        assert!(CostBasisLedger::from_json_value(row(100)).is_ok());
        assert!(CostBasisLedger::from_json_value(row(-100)).is_err());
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
                best_bid_qty: 80,
                bid_qty: 120,
                best_ask_minor: None,
                best_ask_qty: 0,
                ask_qty: 0,
            }],
        };
        assert!(board.check().is_ok());

        board.entries[0].best_bid_minor = Some(-1);
        assert!(board.check().is_err());
    }
}
