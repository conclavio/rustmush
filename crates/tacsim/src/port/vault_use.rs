//! **What keeps a vault open in the game** (doc 53c §3.19), beside the goods in it: what this
//! crate answers when a vault is to be closed.
//!
//! - **A vault that a thing is part of** is closed by staff alone, empty or not: a ship's hold (her
//!   tank and her stores are in it), a locker, the escrow of an order and the stores of a facility.
//!   Each is found by the thing it belongs to, whether it is open or closed, so its owner could
//!   never have another.
//! - **Goods on their way** keep any vault open, for staff too: a purchase or a sale that has not
//!   moved yet, a bid that buys into the vault, a haul to or from it, a goods move that the works or
//!   the workshop owes, and an order that delivers into it.

use std::sync::Arc;

use mush_core::{HookReadContext, World};
use mush_economy::{Vault, VaultId, VaultUse};
use mush_inventory::EndpointRef;

use crate::port::bay_work::BayHullState;
use crate::port::coop::name_of;
use crate::port::voyage::{Pending, goods_pending_aboard};
use crate::services::haul::HaulStage;
use crate::store::TacsimStore;

/// The refusal to close a ship's hold: `{name}`.
pub const CLOSE_HOLD: &str = "That is {name}'s hold. It stays with the ship, empty or not.";
/// The refusal to close a locker.
pub const CLOSE_LOCKER: &str =
    "That is your only locker at its market, so it stays. An empty one costs nothing.";
/// The refusal to close an order's escrow.
pub const CLOSE_ESCROW: &str =
    "That vault holds an order's goods. It closes by itself when you collect or cancel the order.";
/// The refusal to close a facility's stores: `{name}`.
pub const CLOSE_STORES: &str =
    "Those are the stores of {name}. They stay with it, and go with it when it is sold.";
/// The refusal while a purchase's goods have not arrived: `{quote}`.
pub const CLOSE_COMING: &str = "Quote #{quote}'s goods are still on their way into that vault. Close it once they have come and gone.";
/// The refusal while a sale's goods have not left: `{quote}`.
pub const CLOSE_LEAVING: &str = "Quote #{quote}'s goods have not left that vault yet; +market/accept {quote} asks for them again.";
/// The refusal while a listing sells out of the vault: `{listing}`.
pub const CLOSE_LISTING: &str =
    "Listing #{listing} still sells goods out of that vault. Withdraw it first.";
/// The refusal while a bid buys into the vault.
pub const CLOSE_BID: &str = "A bid still buys into that vault. Withdraw it first.";
/// The refusal while the works or the workshop owes a move into or out of the vault.
pub const CLOSE_OWED: &str =
    "Goods are still being moved into or out of that vault. Try again in a moment.";
/// The refusal while a haul carries goods to or from the vault: `{job}`.
pub const CLOSE_HAUL: &str =
    "Haul {job} still carries goods to or from that vault. Close it once the haul is done.";
/// The refusal while a work order delivers into the vault: `{order}`.
pub const CLOSE_ORDER: &str =
    "Order {order} still delivers into that vault. Wait for it, or cancel it: @wo/cancel {order}.";

/// The game's answer.
#[derive(Clone, Copy, Debug, Default)]
struct PortVaults;

/// **What both composition roots wire** (`EconomyModule::with_vault_uses`): the goods in a vault,
/// and with the ports on, the ports' own answer before it.
#[must_use]
pub fn vault_uses(ports: bool) -> Vec<Arc<dyn VaultUse>> {
    let mut uses: Vec<Arc<dyn VaultUse>> = Vec::new();
    if ports {
        uses.push(Arc::new(PortVaults));
    }
    uses.push(Arc::new(mush_inventory::GoodsInVault));
    uses
}

impl VaultUse for PortVaults {
    fn module(&self) -> &'static str {
        crate::NS
    }

    fn in_use(&self, read: &HookReadContext<'_>, vault: &Vault, staff: bool) -> Option<String> {
        let w = read.world();
        let kept = if staff { None } else { part_of(w, vault.id) };
        kept.or_else(|| on_its_way(w, vault.id)).or_else(|| {
            match crate::port::works::open_order_into(read, vault.id) {
                Ok(order) => order.map(|id| CLOSE_ORDER.replace("{order}", &id.to_string())),
                Err(line) => Some(line),
            }
        })
    }
}

/// The thing `vault` is part of, as the refusal.
fn part_of(w: &World, vault: VaultId) -> Option<String> {
    let at = EndpointRef(vault);
    if let Some(view) = crate::port::market::governed_hold(w, at) {
        return Some(CLOSE_HOLD.replace("{name}", &name_of(w, view.hull())));
    }
    if crate::port::locker::is_locker(w, at) {
        return Some(CLOSE_LOCKER.to_owned());
    }
    if crate::port::works::is_works_escrow(w, vault) {
        return Some(CLOSE_ESCROW.to_owned());
    }
    crate::port::market::facility_of_vault(w, vault)
        .map(|facility| CLOSE_STORES.replace("{name}", &name_of(w, facility)))
}

/// Goods promised into or out of `vault` that have not moved yet, as the refusal.
fn on_its_way(w: &World, vault: VaultId) -> Option<String> {
    if let Some(pending) = goods_pending_aboard(w, EndpointRef(vault)) {
        return Some(match pending {
            Pending::Quote(quote) => CLOSE_COMING.replace("{quote}", &quote.to_string()),
            Pending::Sale(quote) => CLOSE_LEAVING.replace("{quote}", &quote.to_string()),
            Pending::Listing(listing) => CLOSE_LISTING.replace("{listing}", &listing.to_string()),
        });
    }
    if let Some(job) = crate::services::haul::live_hauls(w).find(|job| {
        job.stage != HaulStage::Delivered && (job.source == vault.0 || job.drop == vault.0)
    }) {
        return Some(CLOSE_HAUL.replace("{job}", &job.contract.to_string()));
    }
    if crate::port::buyout::open_bid_into(w, vault) {
        return Some(CLOSE_BID.to_owned());
    }
    let store = w.module_state::<TacsimStore>()?;
    let works = store
        .works_contracts()
        .iter()
        .filter_map(|contract| contract.owed.as_ref())
        .any(|owed| owed.from == vault.0 || owed.to == vault.0);
    let workshop = store.bay_owing_hulls().into_iter().any(|hull| {
        matches!(
            store.bay_hull(hull),
            Some(BayHullState::Present(row))
                if row.owed.as_ref().is_some_and(|owed| owed.vault == Some(vault.0))
        )
    });
    (works || workshop).then(|| CLOSE_OWED.to_owned())
}
