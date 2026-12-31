//! The `used_hulls` section of `port.operations`: what the recovery houses have for sale, as
//! `+salvage/forsale` lists it for anybody.

use mush_core::{ObjId, World};
use serde_json::{Value, json};

use super::{gate_json, money_json};
use crate::port::coop::name_of;
use crate::port::house_sale::{Listing, may_buy, on_offer};
use crate::port::hull::live_unit_id;
use crate::port::ship::hull_view;
use crate::port_feed_wire::{NO_CAP, capped, merged, port_of_entry};
use crate::surface::retrieval::principal_name;

fn build_used_hull_json(w: &World, actor: ObjId, listing: &Listing) -> Value {
    let hull = listing.hull;
    let row = json!({
        "hull_id": hull.to_string(),
        "hull_name": name_of(w, hull),
        "unit": live_unit_id(w, hull).map(|unit| unit.to_string()),
        "class": hull_view(w, hull).map_or("rig", |view| view.class_word()),
        "house_name": principal_name(w, &listing.house),
    });
    let row = merged(row, port_of_entry(w, Some(&listing.port)));
    let row = merged(row, money_json(w, "price", Some(listing.price().minor())));
    merged(row, gate_json("buy", Some(may_buy(w, actor, listing))))
}

/// The restored hulls that nobody is buying yet, by the port where they lie and then by number.
pub(super) fn build_used_hulls_json(w: &World, actor: ObjId) -> Value {
    let mut listings: Vec<Listing> = on_offer(w).collect();
    listings.sort_by(|a, b| (&a.port, a.hull).cmp(&(&b.port, b.hull)));
    capped(listings, NO_CAP, |listing| {
        build_used_hull_json(w, actor, &listing)
    })
}
