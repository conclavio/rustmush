//! **Who is told that their business in `port.finance` changed** (doc 53c §4), for `panel.changed`.
//!
//! `credit` is counted in [`crate::panel_marks`], with the balance of `port.trade`.

use std::collections::BTreeSet;

use mush_core::module::{ModError, Registrar};
use mush_core::{Ctx, ObjId, PanelSectionHandle, World};
use mush_economy::{Account, EconomicEvent, EconomyObserver, EconomyStore, Vault, Written};
use mush_inventory::{EndpointRef, LotWatch};
use mush_market::MarketWatch;
use mush_org::PrincipalId;

use super::assets::reads_differently;
use crate::port::ship::{hold_vault, hull_view};

/// The sections that are counted here.
#[derive(Clone)]
struct Counted {
    accounts: PanelSectionHandle,
    approvals: PanelSectionHandle,
    holds: PanelSectionHandle,
    assets: PanelSectionHandle,
    vaults: PanelSectionHandle,
    lots: PanelSectionHandle,
    contracts: PanelSectionHandle,
    coop: PanelSectionHandle,
    my_listings: PanelSectionHandle,
    my_orders: PanelSectionHandle,
    my_sales: PanelSectionHandle,
    obligations: PanelSectionHandle,
}

/// One of the sections.
type Section = fn(&Counted) -> &PanelSectionHandle;

pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counted = Counted {
        accounts: reg.panel_section("port.finance/accounts")?,
        approvals: reg.panel_section("port.finance/approvals")?,
        holds: reg.panel_section("port.finance/holds")?,
        assets: reg.panel_section("port.finance/assets")?,
        vaults: reg.panel_section("port.finance/vaults")?,
        lots: reg.panel_section("port.finance/lots")?,
        contracts: reg.panel_section("port.finance/contracts")?,
        coop: reg.panel_section("port.finance/coop")?,
        my_listings: reg.panel_section("port.finance/my_listings")?,
        my_orders: reg.panel_section("port.finance/my_orders")?,
        my_sales: reg.panel_section("port.finance/my_sales")?,
        obligations: reg.panel_section("port.finance/obligations")?,
    };
    reg.state(counted);
    Ok(())
}

/// Count a change of each of `sections` for the `readers` that are found.
fn mark(w: &mut World, sections: &[Section], readers: impl FnOnce(&World) -> Vec<ObjId>) {
    let Some(counted) = w.module_state::<Counted>().cloned() else {
        return;
    };
    for reader in readers(w) {
        for section in sections {
            section(&counted).mark(w, reader);
        }
    }
}

/// What the Co-op's books say of `pilot` was written, or what their charter goes by.
pub(crate) fn coop_changed(w: &mut World, pilot: ObjId) {
    mark(w, &[|c| &c.coop], |_| vec![pilot]);
}

/// Those whose business `party`'s is by right, as the lists here have it: the person, or everybody on
/// who acts for the organization. Staff who read every organization's are told nothing of it.
fn readers_of(w: &World, party: &PrincipalId) -> Vec<ObjId> {
    match party {
        PrincipalId::Object(id) => vec![*id],
        PrincipalId::Organization(_) => on_who(w, |reader| {
            mush_economy::acts_for_by_right(w, reader, party)
        }),
        PrincipalId::System(_) => Vec::new(),
    }
}

/// Those whose `accounts` have `account`.
fn followers_of(w: &World, account: &Account) -> Vec<ObjId> {
    on_who(w, |reader| {
        mush_economy::may_view_account_by_right(w, reader, account.id)
    })
}

/// Those whose `vaults` have `vault`, and whose `lots` what lies in it.
fn viewers_of(w: &World, vault: &Vault) -> Vec<ObjId> {
    match &vault.owner {
        PrincipalId::Organization(_) => on_who(w, |reader| {
            mush_economy::views_vault_by_right(w, reader, vault)
        }),
        owner => readers_of(w, owner),
    }
}

/// Count a change of `sections` for those who may look into the vault at `endpoint`.
fn mark_vault(w: &mut World, sections: &[Section], endpoint: EndpointRef) {
    mark(w, sections, |w| {
        let economy = w.module_state::<EconomyStore>();
        let vault = economy.and_then(|e| e.snapshot().vault(endpoint.vault()));
        vault.map_or_else(Vec::new, |vault| viewers_of(w, vault))
    });
}

/// Goods came to `places` or went: whether any are left there, and so what can be done with a vault.
pub(crate) fn goods_changed(w: &mut World, places: &BTreeSet<EndpointRef>) {
    for place in places {
        mark_vault(w, &[|c| &c.vaults], *place);
    }
}

/// **`ship` is lost, or was brought in**: what her hold is changed with it, for whoever may look into it.
pub(crate) fn ship_lost_or_found(w: &mut World, ship: ObjId) {
    let hold = hull_view(w, ship).and_then(|view| hold_vault(w, &view));
    if let Some(hold) = hold {
        mark_vault(w, &[|c| &c.vaults, |c| &c.lots], EndpointRef(hold));
    }
}

/// Everybody on for whom `is` holds.
fn on_who(w: &World, is: impl Fn(ObjId) -> bool) -> Vec<ObjId> {
    w.connected().filter(|reader| is(*reader)).collect()
}

/// **The ear of `port.finance`**, on the market for listings and orders, on the economy for its
/// records and on the inventory for its lots. The composition wires it into all three.
#[derive(Clone, Copy, Debug, Default)]
pub struct FinanceWatch;

impl MarketWatch for FinanceWatch {
    fn listings_changed(&self, w: &mut World, seller: &PrincipalId) {
        mark(w, &[|c| &c.my_listings], |w| readers_of(w, seller));
    }

    fn bid_changed(&self, w: &mut World, bid: &mush_market::Listing) {
        crate::panel_marks::bid_changed(w, bid);
    }

    fn orders_changed(&self, w: &mut World, buyer: &PrincipalId) {
        // `my_orders` has a person's own alone, as `+market/orders` does, and so have the open quotes
        // of `port.trade`.
        if let PrincipalId::Object(person) = buyer {
            mark(w, &[|c| &c.my_orders], |_| vec![*person]);
            crate::panel_marks::open_quotes_changed(w, *person);
            crate::quest::panel::own_business_changed(w, *person);
        }
    }

    fn sales_changed(&self, w: &mut World, seller: &PrincipalId) {
        if let PrincipalId::Object(person) = seller {
            mark(w, &[|c| &c.my_sales], |_| vec![*person]);
            crate::quest::panel::own_business_changed(w, *person);
        }
    }
}

impl LotWatch for FinanceWatch {
    fn lots_changed(&self, w: &mut World, endpoint: EndpointRef) {
        mark_vault(w, &[|c| &c.lots], endpoint);
    }
}

impl EconomyObserver for FinanceWatch {
    /// An event tells of a change of state alone, and [`Self::on_written`] of that too.
    fn on_economic_event(&self, _: &mut Ctx<'_>, _: &EconomicEvent) {}

    fn on_written(&self, w: &mut World, record: Written<'_>) {
        match record {
            Written::Obligation { debt, before } => {
                let sides = [&debt.debtor, &debt.creditor].into_iter().chain(before);
                mark_parties(w, &[|c| &c.obligations], sides);
            }
            Written::Contract { contract, before } => {
                let parties = contract.consent.parties.iter().chain(before);
                mark_parties(w, &[|c| &c.contracts], parties);
            }
            Written::Account(account) => mark(w, &[|c| &c.accounts], |w| followers_of(w, account)),
            Written::Hold(hold) => mark(w, &[|c| &c.holds], |w| {
                let economy = w.module_state::<EconomyStore>();
                let account = economy.and_then(|e| e.snapshot().account(hold.account));
                let on_theirs = account.map(|account| followers_of(w, account));
                let mut readers = on_theirs.unwrap_or_default();
                for party in std::iter::once(&hold.placed_by).chain(&hold.beneficiary) {
                    readers.extend(readers_of(w, party));
                }
                readers.sort_unstable();
                readers.dedup();
                readers
            }),
            Written::Asset { asset, before } => mark(w, &[|c| &c.assets], |w| {
                on_who(w, |reader| reads_differently(w, reader, asset, before))
            }),
            Written::Vault { vault, before } => mark(w, &[|c| &c.vaults, |c| &c.lots], |w| {
                let mut viewers = viewers_of(w, vault);
                viewers.extend(before.map(|old| viewers_of(w, old)).unwrap_or_default());
                viewers.sort_unstable();
                viewers.dedup();
                viewers
            }),
            // One who is named to sign may follow the account while something waits for them, and what is
            // held on it.
            Written::Approval(request) => {
                let sections: [Section; 3] = [|c| &c.approvals, |c| &c.accounts, |c| &c.holds];
                mark(w, &sections, |w| {
                    on_who(w, |reader| {
                        mush_economy::may_decide_by_right(w, reader, request)
                    })
                });
            }
        }
    }
}

/// Count a change of `sections` for those whose business it is as one of the `parties`.
fn mark_parties<'a>(
    w: &mut World,
    sections: &[Section],
    parties: impl Iterator<Item = &'a PrincipalId>,
) {
    let mut told: Vec<&PrincipalId> = Vec::new();
    for party in parties {
        if !told.contains(&party) {
            told.push(party);
            mark(w, sections, |w| readers_of(w, party));
        }
    }
}
