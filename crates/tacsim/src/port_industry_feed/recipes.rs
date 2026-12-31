//! The `recipes` section of `port.industry`: what each facility makes.

use mush_core::{HookReadContext, World};
use mush_org::{OrgStore, PrincipalId};
use serde_json::{Value, json};

use super::{good_label, money_opt};
use crate::port::pools;
use crate::port::works::{self, Desk, Front, Goods, ORDER_DARK, RunsQuote, YARD_HEAVY_CAPABILITY};
use crate::port_feed_wire::{NO_CAP, Reader, capped};
use crate::store::TacsimStore;

/// What the client asked of the recipes: one of them, and how many runs of it.
#[derive(Clone, Copy)]
pub(super) struct Asked<'a> {
    pub recipe: Option<&'a str>,
    pub quantity: u32,
}

/// The lines of a bill, or of what comes out.
fn lines_json(store: &TacsimStore, lines: &[Goods]) -> Vec<Value> {
    lines
        .iter()
        .map(|line| {
            json!({
                "good": line.good.as_str(),
                "good_label": good_label(store, &line.good),
                "units": line.units,
            })
        })
        .collect()
}

/// What the facility makes, and for how much. Apart from the facility itself, because it is long and
/// almost never changes. Of the one recipe that a client names it says what an order takes too.
pub(super) fn build_recipes_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    store: &TacsimStore,
    reader: Reader,
    asked: Asked<'_>,
    front: Front,
    desk: &Desk,
) -> Value {
    let facility = &desk.1;
    let (booking_fee_minor, booking_fee_text) = money_opt(w, facility.booking_fee_minor());
    let mut menu = works::menu(w, facility);
    menu.retain(|(recipe, _)| asked.recipe.is_none_or(|word| recipe.id().as_str() == word));
    capped(menu, NO_CAP, |(recipe, pinned)| {
        let units = pinned.work_units();
        let (fee_minor, fee_text) = money_opt(w, facility.fee_minor(units));
        let requires_heavy_yard = pinned
            .requires()
            .iter()
            .any(|cap| cap.as_str() == YARD_HEAVY_CAPABILITY);
        let outputs: Vec<Value> = pinned
            .outputs()
            .iter()
            .map(|line| {
                json!({
                    "good": line.commodity().as_str(),
                    "good_label": good_label(store, line.commodity()),
                    "units": line.units(),
                })
            })
            .collect();
        let (quote, refused) = match asked.recipe {
            None => (None, None),
            Some(word) => match works::quote_of(w, front, facility, word, asked.quantity) {
                Ok(quote) => (Some(quote_json(w, store, asked.quantity, &quote)), None),
                Err(why) => (None, Some(why)),
            },
        };
        let fund = asked
            .recipe
            .filter(|_| works::takes_a_house_order(front, desk))
            .map_or(Value::Null, |word| fund_json(ctx, w, reader, word));
        json!({
            "recipe": recipe.id().as_str(),
            "pack": recipe.pack().as_str(),
            "version": recipe.version(),
            "work_units": units,
            "ic_days": works::days_of(units),
            "max_order_qty": works::most_runs(front, &pinned),
            "requires_heavy_yard": requires_heavy_yard,
            "fee_minor": fee_minor,
            "fee_text": fee_text,
            "booking_fee_minor": booking_fee_minor,
            "booking_fee_text": booking_fee_text,
            "inputs": lines_json(store, &works::bill_with_parts(w, &pinned, 1)),
            "outputs": outputs,
            "quote": quote,
            "quote_blocked_text": refused,
            "fund": fund,
        })
    })
}

/// What an order of so many runs takes.
fn quote_json(w: &World, store: &TacsimStore, quantity: u32, quote: &RunsQuote) -> Value {
    let (fee_minor, fee_text) = money_opt(w, quote.fee_minor);
    let (booking_fee_minor, booking_fee_text) = money_opt(w, quote.booking_fee_minor);
    json!({
        "quantity": quantity,
        "bill": lines_json(store, &quote.bill),
        "work_units": quote.work_units,
        "ic_days": quote.ic_days,
        "fee_minor": fee_minor,
        "fee_text": fee_text,
        "booking_fee_minor": booking_fee_minor,
        "booking_fee_text": booking_fee_text,
    })
}

/// **What the hull costs an organization that orders her for itself** (`+yard/fund`), and which of
/// those that the reader acts for may. Null for a reader who acts for none.
fn fund_json(ctx: Option<&HookReadContext<'_>>, w: &World, reader: Reader, recipe: &str) -> Value {
    let organizations: Vec<_> = w
        .module_state::<OrgStore>()
        .into_iter()
        .flat_map(|store| store.state().orgs())
        .filter(|org| {
            let whom = PrincipalId::Organization(org.id);
            reader.share(w, &whom).is_some()
        })
        .collect();
    if organizations.is_empty() {
        return Value::Null;
    }
    // One price for all of them: each part of her bill may walk the stores.
    let price = ctx
        .ok_or_else(|| ORDER_DARK.to_owned())
        .and_then(|hook| pools::hull_price(hook, recipe));
    let terms = price.as_ref().ok();
    let (price_minor, price_text) = money_opt(w, terms.map(|terms| terms.price_minor));
    let organizations = capped(organizations, NO_CAP, |org| {
        let refused = pools::fund_gate(w, org.id, recipe, &price).err();
        json!({
            "organization_id": org.id.0,
            "organization_name": org.name.as_str(),
            "can_fund": refused.is_none(),
            "fund_blocked_text": refused,
        })
    });
    json!({
        "price_minor": price_minor,
        "price_text": price_text,
        "ic_days": terms.map(|terms| terms.days),
        "organizations": organizations,
    })
}
