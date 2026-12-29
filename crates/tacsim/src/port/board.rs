//! **The boards** (doc 18 cut IC8; doc 18 §4.3 "Stock and capital"; 18a C07, C08,
//! P07, P08, P09 and P11 Items; lead ruling L15).
//!
//! The rooms 18a puts a board in show, on `look`, what is left: each ask's remaining
//! stock and price, `SOLD OUT` once the last tonne is drawn, and each standing bid's
//! price and intake still wanted, or "not buying" when the bidder cannot fund a
//! unit. Which room shows which line is content: a good hangs in the rooms of the shop that
//! deals in it ([`crate::port::shops`]), and one that no shop deals in where the lane
//! says (`boards`). The applier records the room of each role that `boards` names in the
//! port map, so this hook finds its rooms in the map and never scans the atlas at look
//! time. `SOLD OUT` reads the port map and the stock
//! receipts, which the market cannot see — which is why the board is the game's and
//! `+market/list` stays the market's own render.
//!
//! The board prints no recommended mix. P07's "funded balance" figure (18a P07 Items;
//! IC8 L15 deferred it to cut IC10, IC10 to IC12) is built by doc 18 cut IC14 (row 53;
//! Q-18-47): on the board of the [`FUNDS_BOARD_ROLE`] room only, after each bidding
//! house's bid lines, [`BID_FUNDS_LINE`] says what the house has on hand (its
//! account's available balance), and is omitted when that cannot be read. Cut IC10
//! adds the exhausted bid's "not buying". Nothing renders for any other room, nor
//! while the store is absent or the layer is disabled; nothing is written.

use std::sync::Arc;

use mush_core::module::{ModError, Registrar};
use mush_core::{CanonicalId, EventHook, HookPoint, HookReadContext, ObjId, World};
use mush_economy::{Amount, EconomyStore, InstrumentId, VaultId};
use mush_inventory::record::{EndpointRef, LotId};
use mush_market::{ListingId, MarketStore};
use mush_proto::RichText;

use crate::definitions::GoodsTable;
use crate::definitions::content::LANE_PACK;
use crate::economy::CREDIT;
use crate::port::coop::name_of;
use crate::port::def::{BidDef, PortDef};
use crate::port::families::{PortHandles, StockIssueId};
use crate::port::map::{PortMap, VendorRow};
use crate::port::readiness::report_ports;
use crate::port::shops::{shop_of, signatory_of};
use crate::port::stock::{ask_reading, receipt_at};
use crate::port_tick::read_pool_in;
use crate::store::TacsimStore;

/// The line the board block opens with.
pub const BOARD_HEADING: &str = "The board:";

/// **P07's funded balance** (doc 18 cut IC14 row 53; 18a P07 Items; Q-18-47): after a
/// house's bid lines on the [`FUNDS_BOARD_ROLE`] board, `{house}` its name and
/// `{available}` its account's available balance in the credit's render.
pub const BID_FUNDS_LINE: &str = "{house} has {available} on hand to pay for what it buys.";

/// The board role whose board carries [`BID_FUNDS_LINE`]: the intake board 18a puts
/// in P07 (lane v3 names that room's role `receiving`).
pub const FUNDS_BOARD_ROLE: &str = "receiving";

/// What the house behind `row` has on hand: its market vendor's account's posted
/// balance less what is held, in the credit's render. `None` when anything on the
/// way is unreadable.
fn house_funds(w: &World, market: &MarketStore, row: &VendorRow) -> Option<String> {
    let vendor = market.vendor(mush_market::VendorId(row.vendor?))?;
    let account = w
        .module_state::<EconomyStore>()?
        .snapshot()
        .account(vendor.account)
        .cloned()?;
    let available = account
        .posted_balance
        .minor()
        .saturating_sub(account.held_amount.minor());
    Some(money(w, Amount::from_minor(available)))
}

/// **Thousands grouped with commas** (`9,600`; doc 18 §4.3 writes "seeded 9,600 t").
#[must_use]
pub fn group_thousands(n: u64) -> String {
    let digits = n.to_string();
    let mut out = String::with_capacity(digits.len().saturating_add(digits.len() / 3));
    for (i, c) in digits.chars().enumerate() {
        if i > 0 && digits.len().saturating_sub(i) % 3 == 0 {
            out.push(',');
        }
        out.push(c);
    }
    out
}

/// The word a quantity of `good` is counted in: `t`, `crew-days`, else the ledger
/// unit.
pub(crate) fn unit_of(goods: &GoodsTable, good: &CanonicalId) -> String {
    match goods.good(good).map(|row| row.ledger_unit.as_str()) {
        Some("t") => "t".to_owned(),
        Some("crew_day") => "crew-days".to_owned(),
        Some(other) => other.to_owned(),
        None => String::new(),
    }
}

/// [`unit_of`] beside the number `qty`: a good counted in cases is `1 case` and `2 cases`.
pub(crate) fn units_of(goods: &GoodsTable, good: &CanonicalId, qty: u64) -> String {
    let mut unit = unit_of(goods, good);
    if unit == "case" && qty != 1 {
        unit.push('s');
    }
    unit
}

/// `13 t of metal ore` or `2 cases of amber tar`; a find is counted by itself: `1 star window`,
/// `2 star windows`.
pub(crate) fn goods_words(goods: &GoodsTable, good: &CanonicalId, qty: u64) -> String {
    let (n, label) = (group_thousands(qty), label_of(goods, good));
    if goods.good(good).is_some_and(|row| row.is_find) {
        return format!("{n} {label}{}", if qty == 1 { "" } else { "s" });
    }
    format!("{n} {} of {label}", units_of(goods, good, qty))
}

/// A price for one: `70.00cr/t`, and `300.00cr each` of a good that is counted by itself.
pub(crate) fn rate_words(goods: &GoodsTable, good: &CanonicalId, price: &str) -> String {
    match unit_of(goods, good).as_str() {
        crate::definitions::goods::PART_UNIT => format!("{price} each"),
        unit => format!("{price}/{unit}"),
    }
}

/// How many: `240 t`, `12 cases`, and `12` of a good that is counted by itself.
fn count_words(goods: &GoodsTable, good: &CanonicalId, qty: u64) -> String {
    let n = group_thousands(qty);
    match units_of(goods, good, qty).as_str() {
        crate::definitions::goods::PART_UNIT => n,
        unit => format!("{n} {unit}"),
    }
}

/// A good's label, else its id.
pub(crate) fn label_of(goods: &GoodsTable, good: &CanonicalId) -> String {
    goods
        .good(good)
        .map_or_else(|| good.to_string(), |row| row.label.clone())
}

/// A price in the credit's render (`200.00cr`).
pub(crate) fn money(w: &World, amount: Amount) -> String {
    match (w.module_state::<EconomyStore>(), InstrumentId::new(CREDIT)) {
        (Some(economy), Some(instrument)) => {
            mush_economy::render_amount(economy.snapshot(), &instrument, amount)
        }
        _ => format!("{}", amount.minor()),
    }
}

/// **The name a house trades under** (doc 18 cut IC8's board, factored for cut IC10's
/// sale line): the bid's `as` name when it has one, else the org's authored name, else
/// the org id.
pub(crate) fn house_name(def: &PortDef, org: &CanonicalId, bid: Option<&BidDef>) -> String {
    bid.and_then(|b| b.as_name.clone()).unwrap_or_else(|| {
        def.orgs
            .iter()
            .find(|o| &o.id == org)
            .map_or_else(|| org.to_string(), |o| o.name.clone())
    })
}

/// Whether the vendor behind `listing` can fund one unit at `price` from its own
/// account. Unreadable reads as not.
pub(crate) fn funds_one(w: &World, market: &MarketStore, listing: ListingId) -> bool {
    let Some(listing) = market.listing(listing) else {
        return false;
    };
    vendor_funds(w, market, listing.vendor, listing.price)
}

/// Whether `vendor`'s org can fund one unit at `price` from its own account
/// (doc 19 cut A.4b: asked before an emergency bid is posted). Unreadable reads
/// as not.
pub(crate) fn vendor_funds(
    w: &World,
    market: &MarketStore,
    vendor: mush_market::VendorId,
    price: Amount,
) -> bool {
    let Some(vendor) = market.vendor(vendor) else {
        return false;
    };
    w.module_state::<EconomyStore>()
        .and_then(|e| e.snapshot().account(vendor.account).cloned())
        .is_some_and(|a| {
            a.posted_balance
                .minor()
                .saturating_sub(a.held_amount.minor())
                >= price.minor()
        })
}

/// **How many whole units `vendor`'s org can fund at `price`** (doc 20 cut SM.5; the
/// intake drip's funds bound, §7.3): its account's available funds (posted less held)
/// over the price, floored — [`crate::port::executor::funds_units`]' arithmetic with no
/// reserve. 0 when anything is unreadable or the price is not positive.
pub(crate) fn vendor_fundable_units(
    w: &World,
    market: &MarketStore,
    vendor: mush_market::VendorId,
    price: Amount,
) -> u64 {
    let Some(vendor) = market.vendor(vendor) else {
        return 0;
    };
    let Some(account) = w
        .module_state::<EconomyStore>()
        .and_then(|e| e.snapshot().account(vendor.account).cloned())
    else {
        return 0;
    };
    let available = Amount::from_minor(
        account
            .posted_balance
            .minor()
            .saturating_sub(account.held_amount.minor()),
    );
    crate::port::executor::funds_units(available, Amount::ZERO, price)
}

/// What a vendor's stock rows for one good read as: `Some((seeded, receipted qty))`
/// when every row's receipt reads (seeded = every receipt present and its lot gone),
/// `None` when anything is unreadable.
fn rows_seeded(
    hook: &HookReadContext<'_>,
    handles: &PortHandles,
    row: &VendorRow,
    good: &CanonicalId,
) -> Option<(bool, u64)> {
    let inventory = handles.inventory.as_ref()?;
    let mut seeded = true;
    let mut total: u64 = 0;
    for stock in row.stock.iter().filter(|s| &s.good == good) {
        let id = StockIssueId::parse(&stock.id)?;
        match receipt_at(hook, &handles.families.port_stock, &id).ok()? {
            None => seeded = false,
            Some(receipt) => {
                total = total.saturating_add(receipt.qty);
                if hook
                    .action_state(&inventory.lots, &LotId(receipt.lot))
                    .ok()?
                    .is_some()
                {
                    seeded = false;
                }
            }
        }
    }
    Some((seeded, total))
}

/// Whether the row of `good` hangs in a room of `roles`: where its shop has a counter
/// ([`crate::port::shops`]), so that a room's board is that of its shops. A good that no shop deals in
/// hangs where its `boards` say.
fn hangs_in(
    def: &PortDef,
    good: &CanonicalId,
    boards: &[CanonicalId],
    roles: &[CanonicalId],
) -> bool {
    let rooms = shop_of(def, good.as_str()).map_or(boards, |shop| &shop.rooms);
    rooms.iter().any(|room| roles.contains(room))
}

/// **The board lines one room shows** (lead ruling L15): every ask, then every bid, of
/// every vendor in authored order that [`hangs_in`] one of `roles`.
#[allow(clippy::too_many_arguments)]
fn port_lines(
    hook: &HookReadContext<'_>,
    goods: &GoodsTable,
    handles: &PortHandles,
    market: &MarketStore,
    def: &PortDef,
    map: &PortMap,
    roles: &[CanonicalId],
    out: &mut Vec<String>,
) {
    let w = hook.world();
    let house_of = |org: &CanonicalId| house_name(def, org, None);
    let signs = |org: &CanonicalId, good: &CanonicalId| {
        signatory_of(w, def, map, org, good.as_str())
            .map_or_else(String::new, |who| name_of(w, who))
    };
    for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        let house = house_of(&vendor.org);
        for ask in vendor
            .asks
            .iter()
            .filter(|a| hangs_in(def, &a.good, &a.boards, roles))
        {
            let signatory = signs(&vendor.org, &ask.good);
            let label = label_of(goods, &ask.good);
            let reading = ask_reading(market, row.vault, &ask.good);
            let line = match reading.listing {
                Some((id, quantity)) => {
                    let price = market
                        .listing(id)
                        .map_or_else(String::new, |l| money(w, l.price));
                    format!(
                        "  {label}: {}, {} left ({house}; signed {signatory}).",
                        rate_words(goods, &ask.good, &price),
                        count_words(goods, &ask.good, quantity)
                    )
                }
                None => {
                    let pool = read_pool_in(hook, EndpointRef(VaultId(row.vault)), &ask.good).ok();
                    match (rows_seeded(hook, handles, row, &ask.good), pool) {
                        (Some((true, seeded)), Some(pool)) if pool <= reading.undrawn => format!(
                            "  {label}: SOLD OUT: seeded {}, 0 left ({house}).",
                            count_words(goods, &ask.good, seeded)
                        ),
                        _ => format!("  {label}: not yet on the board ({house})."),
                    }
                }
            };
            out.push(line);
        }
    }
    let funds_board = roles.iter().any(|r| r.as_str() == FUNDS_BOARD_ROLE);
    for vendor in &def.vendors {
        let Some(row) = map.vendors.get(&vendor.org) else {
            continue;
        };
        let mut bid_lines = 0_usize;
        for bid in vendor
            .bids
            .iter()
            .filter(|b| hangs_in(def, &b.good, &b.boards, roles))
        {
            let signatory = signs(&vendor.org, &bid.good);
            let label = label_of(goods, &bid.good);
            let house = house_name(def, &vendor.org, Some(bid));
            let live = row
                .bids
                .get(&bid.good)
                .map(|b| ListingId(b.listing))
                .and_then(|id| market.listing(id).filter(|l| l.source.is_wanted()));
            // Doc 18 cut IC10: an exhausted bid stands at quantity 0 and is not buying.
            let line = match live {
                Some(listing) if listing.quantity > 0 && funds_one(w, market, listing.id) => {
                    format!(
                        "  wanted, {label}: {}, {} more ({house}; signed {signatory}).",
                        rate_words(goods, &bid.good, &money(w, listing.price)),
                        count_words(goods, &bid.good, listing.quantity)
                    )
                }
                _ => format!("  wanted, {label}: not buying ({house})."),
            };
            out.push(line);
            bid_lines = bid_lines.saturating_add(1);
        }
        // Doc 18 cut IC14 row 53: P07's funded balance, after the house's bid lines.
        if funds_board
            && bid_lines > 0
            && let Some(available) = house_funds(w, market, row)
        {
            out.push(format!(
                "  {}",
                BID_FUNDS_LINE
                    .replace("{house}", &house_name(def, &vendor.org, None))
                    .replace("{available}", &available)
            ));
        }
    }
}

/// **The board hook** (doc 18 cut IC8; lead ruling L15).
#[derive(Debug)]
pub struct BoardLook;

impl EventHook for BoardLook {
    fn look_rendered(
        &self,
        ctx: &HookReadContext<'_>,
        _looker: ObjId,
        room: ObjId,
    ) -> Vec<RichText> {
        let w = ctx.world();
        let Some(store) = w.module_state::<TacsimStore>() else {
            return Vec::new();
        };
        if !store.enabled() {
            return Vec::new();
        }
        let (Some(market), Some(handles), Some(goods)) = (
            w.module_state::<MarketStore>(),
            w.module_state::<PortHandles>(),
            store.goods(),
        ) else {
            return Vec::new();
        };
        let (_, ports) = report_ports(store, w);
        let mut lines: Vec<String> = Vec::new();
        for map in store
            .port_maps()
            .filter(|map| map.pack.as_str() == LANE_PACK)
        {
            let roles: Vec<CanonicalId> = map
                .boards
                .iter()
                .filter(|(_, obj)| **obj == room.0)
                .map(|(role, _)| role.clone())
                .collect();
            if roles.is_empty() {
                continue;
            }
            let Some((_, def)) = ports.iter().find(|(entry, _)| *entry == map.entry) else {
                continue;
            };
            port_lines(ctx, goods, handles, market, def, map, &roles, &mut lines);
        }
        if lines.is_empty() {
            return Vec::new();
        }
        std::iter::once(BOARD_HEADING.to_owned())
            .chain(lines)
            .map(|line| RichText::new().text(line))
            .collect()
    }
}

/// Register [`BoardLook`] on the `LookRendered` point.
///
/// # Errors
///
/// Never today; the `Result` is the registrar's shape.
pub fn register_hooks(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    reg.hook(HookPoint::LookRendered, Arc::new(BoardLook));
    reg.hook(
        HookPoint::LookRendered,
        Arc::new(super::traffic::TrafficLook),
    );
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn ic8_thousands_are_grouped() {
        assert_eq!(group_thousands(0), "0");
        assert_eq!(group_thousands(30), "30");
        assert_eq!(group_thousands(999), "999");
        assert_eq!(group_thousands(9_600), "9,600");
        assert_eq!(group_thousands(4_000_000), "4,000,000");
    }

    /// Ore is counted in tonnes, a mineral in cases, and a find by itself.
    #[test]
    fn a_find_is_counted_by_itself() {
        let goods = crate::definitions::goods::goods_table().expect("the goods table");
        let id = |good| CanonicalId::new(good).expect("an id");
        let words = |good, qty| goods_words(&goods, &id(good), qty);
        assert_eq!(words("metal_ore", 13), "13 t of metal ore, run-of-mine");
        assert_eq!(words("amber_tar_ore", 1), "1 case of amber tar");
        assert_eq!(words("star_window", 1), "1 star window");
        assert_eq!(words("survey_rover", 2), "2 lost survey rovers");
        let (find, case) = (id("survey_rover"), id("amber_tar_ore"));
        assert_eq!(rate_words(&goods, &find, "300.00cr"), "300.00cr each");
        assert_eq!(rate_words(&goods, &case, "21.00cr"), "21.00cr/case");
        assert_eq!(count_words(&goods, &find, 12), "12");
        assert_eq!(count_words(&goods, &case, 12), "12 cases");
    }
}
