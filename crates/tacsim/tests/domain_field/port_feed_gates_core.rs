//! **The fitting shop in `port.industry` and the end-user register in `port.operations`, held to
//! `+core` and `+enduser`** (doc 53 unit CL.23). The stories of `co6_cored_ship`, `ex2b_core_resale`
//! and `m8_end_user` ask the gate tables (`support/gate_table.rs`) at the turns of a core's life.

use mush_core::ObjId;
use mush_testkit::TestWorld;
use serde_json::{Value, json};

use crate::gate_table::{CORE_SHOP, END_USER, agree, offers};
use crate::m8_world::M8World;

#[path = "../support/port_sample.rs"]
mod port_sample;

/// `who`'s `core_shop`.
fn core_shop(tw: &mut TestWorld, who: ObjId) -> Value {
    let feed = tacsim::port_industry_feed::PORT_INDUSTRY_FEED;
    crate::support::pull_feed(tw, who, feed, json!({ "sections": ["core_shop"] }))
}

/// `who`'s `core_shop` with every gate held to its command.
pub(crate) fn shop_agrees(world: &mut M8World, who: ObjId) -> Value {
    let read = |tw: &mut TestWorld| core_shop(tw, who)["core_shop"].clone();
    let core = read(&mut world.rig.tw)["cores"][0]["core_id"].clone();
    let core = core.as_str().unwrap_or("no core");
    let named = [("core", core), ("player", "#1")];
    agree(&mut world.rig.tw, who, &CORE_SHOP, &named, read).0
}

/// `who`'s `end_user` with its gate held to `+enduser/apply`.
pub(crate) fn register_agrees(world: &mut M8World, who: ObjId) -> Value {
    let read = |tw: &mut TestWorld| register_of(tw, who);
    agree(&mut world.rig.tw, who, &END_USER, &[], read).0
}

/// The `end_user` section to `who`.
pub(crate) fn register_of(tw: &mut TestWorld, who: ObjId) -> Value {
    let feed = tacsim::port_operations_feed::PORT_OPERATIONS_FEED;
    crate::support::pull_feed(tw, who, feed, json!({ "sections": ["end_user"] }))["end_user"]
        .clone()
}

/// Hold the clients' sample of the register, for one who is not in it.
pub(crate) fn register_sample(world: &mut M8World, who: ObjId) {
    let feed = tacsim::port_operations_feed::PORT_OPERATIONS_FEED;
    let asked = json!({ "sections": ["end_user"] });
    let frame = crate::support::pull_feed(&mut world.rig.tw, who, feed, asked);
    port_sample::hold_sample("port_operations_end_user.json", &frame, &["/end_user"])
        .expect("the sample");
}

/// Who is told now that their `core_shop` changed.
pub(crate) fn told(world: &mut M8World) -> Vec<ObjId> {
    let hints = crate::gate_table::hints(&mut world.rig.tw, "port.industry/core_shop");
    let counted = hints.into_iter().filter(|(_, count)| *count > 0);
    counted.map(|(who, _)| who).collect()
}

/// Hold the clients' sample of a `core_shop` with a core in hand, a hull at the shop and an offer.
pub(crate) fn sample(world: &mut M8World, who: ObjId) {
    let frame = core_shop(&mut world.rig.tw, who);
    let shown = [
        "/core_shop/cores",
        "/core_shop/fit/hulls",
        "/core_shop/offers/rows",
    ];
    port_sample::hold_sample("port_industry_core_shop.json", &frame, &shown).expect("the sample");
}

/// The gates in the clients' samples of the core shop and of the register are in the tables (doc 53c
/// §3).
#[test]
fn every_gate_of_a_core_shop_sample_is_in_the_tables() {
    let samples =
        std::path::Path::new(env!("CARGO_MANIFEST_DIR")).join("../../web/src/lib/fixtures/port");
    let sample = |name: &str| -> Value {
        let text = std::fs::read_to_string(samples.join(name)).expect("the sample");
        serde_json::from_str(&text).expect("json")
    };
    let shop = sample("port_industry_core_shop.json");
    assert!(offers(&CORE_SHOP, &shop["core_shop"], &[]).len() > 6);
    let register = sample("port_operations_end_user.json");
    assert_eq!(offers(&END_USER, &register["end_user"], &[]).len(), 1);
}
