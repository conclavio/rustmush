//! **Who is told that their business in `port.finance` changed** (doc 53c §4), for `panel.changed`.

use mush_core::module::{ModError, Registrar};
use mush_core::{Ctx, ObjId, PanelSectionHandle, World};
use mush_economy::{EconomicEvent, EconomyObserver, EconomyStore};
use mush_market::MarketWatch;
use mush_org::PrincipalId;

/// The sections that are counted here.
#[derive(Clone)]
struct Counted {
    my_listings: PanelSectionHandle,
    my_orders: PanelSectionHandle,
    obligations: PanelSectionHandle,
}

pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let counted = Counted {
        my_listings: reg.panel_section("port.finance/my_listings")?,
        my_orders: reg.panel_section("port.finance/my_orders")?,
        obligations: reg.panel_section("port.finance/obligations")?,
    };
    reg.state(counted);
    Ok(())
}

/// Count a change of one section for those whose business `party`'s is by right, as the lists here
/// have it: the person, or everybody on who acts for the organization. Staff who read every
/// organization's are told nothing of it.
fn mark(w: &mut World, section: fn(&Counted) -> &PanelSectionHandle, party: &PrincipalId) {
    let Some(counted) = w.module_state::<Counted>().cloned() else {
        return;
    };
    let readers: Vec<ObjId> = match party {
        PrincipalId::Object(id) => vec![*id],
        PrincipalId::Organization(_) => w
            .connected()
            .filter(|reader| mush_economy::acts_for_by_right(w, *reader, party))
            .collect(),
        PrincipalId::System(_) => Vec::new(),
    };
    for reader in readers {
        section(&counted).mark(w, reader);
    }
}

/// **The ear of `port.finance`**, on the market for listings and orders and on the economy for
/// debts. The composition wires it into both.
#[derive(Clone, Copy, Debug, Default)]
pub struct FinanceWatch;

impl MarketWatch for FinanceWatch {
    fn listings_changed(&self, w: &mut World, seller: &PrincipalId) {
        mark(w, |counted| &counted.my_listings, seller);
    }

    fn orders_changed(&self, w: &mut World, buyer: &PrincipalId) {
        // `my_orders` has a person's own alone, as `+market/orders` does.
        if matches!(buyer, PrincipalId::Object(_)) {
            mark(w, |counted| &counted.my_orders, buyer);
        }
    }
}

impl EconomyObserver for FinanceWatch {
    fn on_economic_event(&self, ctx: &mut Ctx<'_>, event: &EconomicEvent) {
        let EconomicEvent::ObligationChanged { id, .. } = event else {
            return;
        };
        let economy = ctx.w.module_state::<EconomyStore>();
        let debt = economy.and_then(|economy| economy.snapshot().obligation(*id));
        let parties = debt.map(|debt| [debt.debtor.clone(), debt.creditor.clone()]);
        for party in parties.iter().flatten() {
            mark(ctx.w, |counted| &counted.obligations, party);
        }
    }
}
