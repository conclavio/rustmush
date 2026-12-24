//! **The gates of a `bay` row of `port.industry`, held to the bay's commands** (doc 53 unit CL.22), by
//! the rule of `support/gate_table.rs`. The stories of `domain_economy` and `domain_field` ask it at the
//! turns of their own worlds.

// Each binary uses its share of these.
#![allow(dead_code)]

use std::collections::BTreeMap;

use mush_core::ObjId;
use mush_testkit::TestWorld;
use serde_json::{Value, json};

use crate::gate_table::{self as gates, Gate, Offer};

/// Every gate in a row. In the command `{hull}` is the hull of the row.
pub(crate) const GATES: [Gate; 10] = [
    ("", "order", "+bay/order {hull}=all"),
    ("", "cancel", "+bay/cancel {hull}"),
    ("", "berth", "+bay/berth {hull}"),
    ("/components/*", "strip", "+bay/strip {hull}={component}"),
    ("/quote/total", "order", "+bay/order {hull}=all"),
    ("/quote/jobs/*", "order", "+bay/order {hull}={selector}"),
    (
        "/quote/jobs/*/fits/rows/*",
        "fit",
        "+bay/fit {hull}={selector}",
    ),
    ("/scrap", "scrap", "+bay/scrap {hull}"),
    ("/bale_return", "return", "+bay/return {hull}"),
    ("/stow_targets/*", "stow", "+bay/stow {hull}={hull_id}"),
];

/// The acts that `row` speaks of. A gate that is in no row of [`GATES`] fails here.
pub(crate) fn offers(row: &Value) -> Vec<Offer> {
    let hull = row["hull_id"].as_str().expect("a hull");
    gates::offers(&GATES, row, &[("hull", hull)])
}

/// `hull`'s row in `who`'s feed, asked for by her number.
pub(crate) fn row(tw: &mut TestWorld, who: ObjId, hull: ObjId) -> Value {
    let named = json!({ "hull_id": hull.to_string() });
    crate::support::bay_block(tw, who, hull, named).unwrap_or_else(|| panic!("no row of {hull}"))
}

/// **Every act that `hull`'s row says no to is refused with the text beside it**, and none of the
/// refusals changes her. Answers the row, and how many acts it said no to.
pub(crate) fn agree(tw: &mut TestWorld, who: ObjId, hull: ObjId) -> (Value, usize) {
    let named = hull.to_string();
    let named = [("hull", named.as_str())];
    gates::agree(tw, who, &GATES, &named, |tw| row(tw, who, hull))
}

/// The command that would take `act` on `hull` for `who`, with what is typed after the hull. The
/// row must say that it would be taken.
pub(crate) fn offered(tw: &mut TestWorld, who: ObjId, hull: ObjId, act: &str) -> String {
    let shown = row(tw, who, hull);
    let start = format!("+bay/{act}");
    let offers = offers(&shown);
    let offer = offers
        .iter()
        .find(|offer| offer.command.starts_with(&start));
    let offer = offer.unwrap_or_else(|| panic!("no {start} in {shown}"));
    assert_eq!(offer.blocked, None, "{}", offer.command);
    offer.command.clone()
}

/// Who gets a frame of `panel.changed` now, with the number that it has for the bay.
pub(crate) fn hints(tw: &mut TestWorld) -> BTreeMap<ObjId, u64> {
    gates::hints(tw, "port.industry/bay")
}
