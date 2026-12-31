//! **What keeps a vault open in the game** (doc 53c §3.19), beside the goods in it: what this
//! crate answers when a vault is to be closed.
//!
//! - **A vault that a thing is part of** is closed by staff alone, empty or not: a ship's hold (her
//!   tank and her stores are in it), a locker, the escrow of an order and the stores of a facility.
//!   Each is found by the thing it belongs to, whether it is open or closed, so its owner could
//!   never have another.
//! - **Goods on their way** keep any vault open, for staff too: a purchase or a sale that has not
//!   moved yet, a listing that sells out of the vault, a bid that buys into it, a haul to or from it,
//!   a goods move that the works or the workshop owes, and an order, drafted or in work, or an
//!   extraction run that delivers into it.

use std::sync::Arc;

use mush_core::{HookReadContext, World};
use mush_economy::{EconomyStore, Vault, VaultId, VaultUse};
use mush_industry::WorkOrderState;
use mush_industry::provider::cancel_cutoff;
use mush_inventory::EndpointRef;
use mush_market::{LotMatter, MarketStore, PaidKind};
use mush_org::PrincipalId;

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
/// The refusal while a drafted work order delivers into the vault: `{order}`. Canceling it costs
/// nothing.
pub const CLOSE_ORDER: &str =
    "Order {order} still delivers into that vault. Cancel it first: @wo/cancel {order}.";
/// The same to staff, over the escrow of an order booked at a port: `{order}`. A cancel takes the
/// booking fee of the person who booked it.
pub const CLOSE_ORDER_BOOKED: &str = "Order {order} still delivers into that vault, which closes by itself once the order is collected or canceled. @wo/cancel {order} cancels it, and its booking fee is forfeit.";
/// The refusal while a work order in work can still be canceled: `{order}`.
pub const CLOSE_ORDER_WORK: &str = "Order {order} still delivers into that vault. Wait for it and @wo/deliver {order}, or cancel it and pay for the work done so far: @wo/cancel {order}.";
/// The refusal while a work order past its cancel cutoff is still in work: `{order}`.
pub const CLOSE_ORDER_LATE: &str = "Order {order} still delivers into that vault, and it is too late to cancel it. When its work is done, @wo/deliver {order} brings the goods; close the vault once they are out of it.";
/// The refusal while a finished work order waits to be delivered: `{order}`.
pub const CLOSE_ORDER_DONE: &str = "Order {order} is done, and its goods are due in that vault: @wo/deliver {order} brings them. Close it once they are out of it.";
/// The refusal while a work order that the closer cannot end delivers into the vault: `{order}`,
/// `{who}`. One in work ends when its slot expires, days after its work is done.
pub const CLOSE_ORDER_THEIRS: &str = "Order {order} of {who} still delivers into that vault, and only they can cancel or deliver it. An order in work ends by itself in time. Close the vault once it has ended.";
/// The refusal while an extraction run delivers into the vault: `{body}`.
pub const CLOSE_EXTRACTION: &str =
    "The extraction at {body} still delivers into that vault. Stop it first: @extract/stop {body}.";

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
        kept.or_else(|| on_its_way(w, vault.id))
            .or_else(|| made_into(read, vault, staff).unwrap_or_else(Some))
    }
}

/// What will still be made into `vault`, by an order or an extraction run, as the refusal. An
/// `Err` is one too: a record that does not read.
///
/// An order is its requester's to end, and a draft staff's too. A closer who is not staff owns the
/// vault. Staff alone are told whose order it is.
fn made_into(
    read: &HookReadContext<'_>,
    vault: &Vault,
    staff: bool,
) -> Result<Option<String>, String> {
    if let Some(order) = crate::port::works::open_order_into(read, vault.id)? {
        let id = order.id().to_string();
        let own = !staff && order.requester() == &vault.owner;
        let line = if (own || staff) && !order.state().holds_resources() {
            if crate::port::works::is_works_escrow(read.world(), vault.id) {
                CLOSE_ORDER_BOOKED
            } else {
                CLOSE_ORDER
            }
        } else if !own {
            let who = match order.requester() {
                PrincipalId::Object(who) if staff => {
                    format!("{} (#{})", name_of(read.world(), *who), who.0)
                }
                _ => "somebody else".to_owned(),
            };
            let line = CLOSE_ORDER_THEIRS.replace("{order}", &id);
            return Ok(Some(line.replace("{who}", &who)));
        } else if cancel_cutoff(order).is_none() {
            CLOSE_ORDER_WORK
        } else if *order.state() == WorkOrderState::AwaitingDelivery {
            CLOSE_ORDER_DONE
        } else {
            CLOSE_ORDER_LATE
        };
        return Ok(Some(line.replace("{order}", &id)));
    }
    let body = crate::port::works::running_extraction_into(read, vault.id)?;
    Ok(body.map(|id| CLOSE_EXTRACTION.replace("{body}", &id.to_string())))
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

/// A purchase whose goods are still to be drawn from `vault`, or a listing that is sold by drawing
/// from it: a house's storefront, which sells on when its shelf is empty for now. No ship's hold is
/// one, so [`goods_pending_aboard`] does not look for these.
fn drawn_from(w: &World, vault: VaultId) -> Option<Pending> {
    let market = w.module_state::<MarketStore>()?;
    let economy = w.module_state::<EconomyStore>()?.snapshot();
    let stands = |contract| {
        let contract = economy.contract(contract);
        contract.is_some_and(|contract| !contract.state.is_terminal())
    };
    let sold = market.quotes().find(|quote| {
        let drawn = quote.lot.as_ref().filter(|lot| lot.kind == PaidKind::Draw);
        drawn.is_some_and(|lot| lot.source.vault() == vault)
            && quote.activated
            && quote.settled.is_none()
            && quote.drawn_at.is_none()
            && quote.contract.is_some_and(stands)
    });
    let listed = || {
        market.live_listings().find(|listing| {
            matches!(
                market.lot_matter(listing),
                Some(LotMatter::Draw { source, .. }) if source.vault() == vault
            )
        })
    };
    sold.map(|quote| Pending::Sale(quote.id))
        .or_else(|| Some(Pending::Listing(listed()?.id)))
}

/// Goods promised into or out of `vault` that have not moved yet, as the refusal.
fn on_its_way(w: &World, vault: VaultId) -> Option<String> {
    let line = |pending| match pending {
        Pending::Quote(quote) => CLOSE_COMING.replace("{quote}", &quote.to_string()),
        Pending::Sale(quote) => CLOSE_LEAVING.replace("{quote}", &quote.to_string()),
        Pending::Listing(listing) => CLOSE_LISTING.replace("{listing}", &listing.to_string()),
    };
    if let Some(pending) = goods_pending_aboard(w, EndpointRef(vault)) {
        return Some(line(pending));
    }
    if let Some(job) = crate::services::haul::live_hauls(w).find(|job| {
        job.stage != HaulStage::Delivered && (job.source == vault.0 || job.drop == vault.0)
    }) {
        return Some(CLOSE_HAUL.replace("{job}", &job.contract.to_string()));
    }
    if crate::port::buyout::open_bid_into(w, vault) {
        return Some(CLOSE_BID.to_owned());
    }
    if let Some(pending) = drawn_from(w, vault) {
        return Some(line(pending));
    }
    let store = w.module_state::<TacsimStore>()?;
    // A closed one owes nothing.
    let works = store
        .open_works_contracts()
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
