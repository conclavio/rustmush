//! The `core_shop` section of `port.industry`: what `+core` does for the reader.

use std::cell::LazyCell;

use mush_core::module::{ModError, Registrar};
use mush_core::{HookReadContext, ObjId, PanelSectionHandle, World};
use mush_economy::core_integration::CoreClass;
use mush_industry::core_production::DieClass;
use mush_org::PrincipalId;
use serde_json::{Value, json};

use super::bay_desk::{amount, gate};
use crate::hardware::counter::{self, Shop, name_of, roman};
use crate::hardware::sale;
use crate::hardware::sale::resale::{self, ResaleHost, ResaleOffer};
use crate::ic_return::room_entry;
use crate::port_feed_wire::{NO_CAP, capped, marked, merged, principal_json};

/// The section, as `panel.changed` counts it.
#[derive(Clone)]
struct CoreShopSection(PanelSectionHandle);

/// Register the count of the section's changes.
pub(super) fn register(reg: &mut Registrar<'_>) -> Result<(), ModError> {
    let section = reg.panel_section("port.industry/core_shop")?;
    reg.state(CoreShopSection(section));
    Ok(())
}

/// **The counter's work for `who`, or an offer that names them, changed.** The section is theirs
/// alone.
pub(crate) fn core_shop_changed(w: &mut World, who: ObjId) {
    if let Some(CoreShopSection(section)) = w.module_state::<CoreShopSection>().cloned() {
        section.mark(w, who);
    }
}

/// [`amount`] of what is never less than nothing.
fn price(w: &World, name: &str, minor: Option<i64>) -> Value {
    amount(w, name, minor.and_then(|minor| u64::try_from(minor).ok()))
}

/// The section, null on a world with no fitting shop. Without a read context, as only a test asks,
/// nothing of it is known.
pub(super) fn build_core_shop_json(
    ctx: Option<&HookReadContext<'_>>,
    w: &World,
    actor: ObjId,
) -> Value {
    let Some(shop) = counter::shop(w) else {
        return Value::Null;
    };
    let Some(hook) = ctx else {
        return json!({ "record_unreadable": true });
    };
    let place = w.get(shop.factory).and_then(|o| o.location);
    let cores = counter::cores_in_hand(w, actor);
    let work = counter::under_way(w, actor).map(|work| {
        json!({
            "kind": if work.fitting.is_some() { "fit" } else { "buy" },
            "class": roman(work.class),
            "core_id": work.fitting.map(|(core, _)| core.to_string()),
            "hull_id": work.fitting.map(|(_, hull)| hull.to_string()),
            "work_text": work.what,
            "stage_text": work.stage,
        })
    });
    let resales = ResaleHost::of(w);
    let rows: Vec<Value> = cores
        .iter()
        .map(|(core, class, _)| core_json(hook, resales, actor, *core, *class))
        .collect();
    json!({
        "record_unreadable": false,
        "shop_name": name_of(w, shop.factory),
        "place_name": place.map(|place| name_of(w, place)),
        "place_entry": place
            .and_then(|place| room_entry(w, place))
            .map(|entry| entry.to_string()),
        "classes": classes_json(hook, &shop, actor),
        "cores": rows,
        "fit": (!cores.is_empty()).then(|| fit_json(hook, &shop, actor)),
        "work_under_way": work,
        "offers": offers_json(hook, resales, actor),
    })
}

/// What each class of core costs to have made, and whether the reader may have one made now.
fn classes_json(hook: &HookReadContext<'_>, shop: &Shop, actor: ObjId) -> Vec<Value> {
    let w = hook.world();
    // The shop's loose dies, read once for the three of them.
    let spare = LazyCell::new(|| counter::dies_in_stock(hook, shop));
    [DieClass::I, DieClass::II, DieClass::III]
        .into_iter()
        .map(|class| {
            let buy = counter::check_buy(hook, actor, class, || spare.clone())
                .and_then(|_| counter::check_idle(w, actor));
            let row = json!({
                "class": roman(class),
                "ic_hours": counter::hours(class, false),
            });
            let row = merged(row, price(w, "price", counter::price_of(class).ok()));
            merged(row, gate("buy", &buy))
        })
        .collect()
}

/// A core in the reader's hands: what the shop pays for it, and whether they may offer it.
fn core_json(
    hook: &HookReadContext<'_>,
    resales: Option<&ResaleHost>,
    actor: ObjId,
    core: ObjId,
    class: CoreClass,
) -> Value {
    let w = hook.world();
    let class = counter::die_class(class);
    let sell = sale::check_sell(w, actor, core);
    let offer = resales
        .ok_or_else(|| resale::RESALE_OFF.to_owned())
        .and_then(|host| resale::check_offer(hook, host, actor, core));
    let row = json!({
        "core_id": core.to_string(),
        "core_name": name_of(w, core),
        "class": roman(class),
        "fit_ic_hours": counter::hours(class, true),
    });
    let credit = sell.as_ref().ok().map(|quote| quote.price.minor());
    let row = merged(row, price(w, "sale_credit", credit));
    merged(merged(row, gate("sell", &sell)), gate("offer", &offer))
}

/// What a fitting costs, and the reader's hulls at the shop, to one who stands there. The hours are
/// the core's.
fn fit_json(hook: &HookReadContext<'_>, shop: &Shop, actor: ObjId) -> Value {
    let w = hook.world();
    let here = counter::at_shop(w, shop, actor);
    let titled = |hull: &ObjId| {
        w.module_state::<mush_economy::EconomyStore>()
            .and_then(|economy| economy.snapshot().asset(*hull))
            .is_some_and(|title| title.title_owner == PrincipalId::Object(actor))
    };
    let hulls: Vec<Value> = here
        .iter()
        .flat_map(|()| counter::hulls_at_shop(w, shop, actor))
        .filter(titled)
        .map(|hull| {
            let fit = counter::check_fit(hook, shop, actor, hull)
                .and_then(|_| counter::check_idle(w, actor));
            let row = json!({ "hull_id": hull.to_string(), "hull_name": name_of(w, hull) });
            merged(row, gate("fit", &fit))
        })
        .collect();
    let fee = mush_economy::core_refit::FITTING_MINOR;
    let row = merged(json!({ "hulls": hulls }), price(w, "fee", Some(fee)));
    merged(row, gate("fit", &here))
}

/// The private offers to and from the reader.
fn offers_json(hook: &HookReadContext<'_>, resales: Option<&ResaleHost>, actor: ObjId) -> Value {
    let (offers, unreadable) = resales.map_or_else(
        || (Vec::new(), false),
        |host| resale::offers_of(hook, host, actor),
    );
    let rows: Vec<Value> = resales
        .into_iter()
        .flat_map(|host| offers.iter().map(move |offer| (host, offer)))
        .map(|(host, offer)| offer_json(hook, host, actor, offer))
        .collect();
    marked(capped(rows, NO_CAP, |row| row), unreadable)
}

/// One offer, with the act that is the reader's: the buyer takes it, and the seller withdraws it.
fn offer_json(
    hook: &HookReadContext<'_>,
    host: &ResaleHost,
    actor: ObjId,
    offer: &ResaleOffer,
) -> Value {
    let w = hook.world();
    let is_seller = offer.seller == actor;
    let other = if is_seller { offer.buyer } else { offer.seller };
    let hull = offer.hull.as_ref().map(|hull| hull.hull);
    let object = hull.unwrap_or(offer.core);
    let accept = (!is_seller).then(|| resale::check_accept(hook, host, actor, offer));
    let withdraw = is_seller.then(|| resale::check_withdraw(hook, host, actor, object).map(drop));
    let split = resale::split(host, offer.price_minor).ok().flatten();
    let split = split.as_ref();
    let parts = [
        price(w, "price", Some(offer.price_minor)),
        price(w, "venue_cut", split.map(|split| split.cut)),
        price(w, "levy", split.map(|split| split.levy)),
        price(w, "seller_net", split.map(|split| split.net)),
    ];
    let row = json!({
        "object_id": object.to_string(),
        "core_id": offer.core.to_string(),
        "hull_id": hull.map(|hull| hull.to_string()),
        "hull_name": hull.map(|hull| name_of(w, hull)),
        "role": if is_seller { "seller" } else { "buyer" },
        "counterparty": principal_json(w, &PrincipalId::Object(other)),
        "made_ic": offer.made_ic,
        "lapses_ic": offer.lapses_ic,
        "can_accept": accept.as_ref().map(Result::is_ok),
        "accept_blocked_text": accept.and_then(Result::err),
        "accept_command": (!is_seller).then(|| resale::accept_command(offer)),
        "can_withdraw": withdraw.as_ref().map(Result::is_ok),
        "withdraw_blocked_text": withdraw.and_then(Result::err),
    });
    parts.into_iter().fold(row, merged)
}
