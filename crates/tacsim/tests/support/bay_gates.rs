//! **The gates of a `bay` row of `port.industry`, held to the bay's commands** (doc 53 unit CL.22):
//! what `can_*` says no to is refused by the command behind it, with the same words. The stories of
//! `domain_economy` and `domain_field` ask it at the turns of their own worlds.

// Each binary uses its share of these.
#![allow(dead_code)]

use std::collections::BTreeMap;

use mush_core::{Audience, ObjId};
use mush_proto::OutputEvent;
use mush_testkit::TestWorld;
use serde_json::{Value, json};

/// Every gate in a row: where in it the gate is, its act, and the command that asks the same. In
/// the command `{hull}` is the hull of the row, and any other name a field beside the gate.
pub(crate) const GATES: [(&str, &str, &str); 10] = [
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

/// One act that a row speaks of.
pub(crate) struct Offer {
    /// What the player would type.
    pub command: String,
    /// The line with which it would be refused, none when it would be taken.
    pub blocked: Option<String>,
}

/// Everything at `path` in `v`, where `*` is each item of a list.
fn at<'a>(v: &'a Value, path: &str) -> Vec<&'a Value> {
    let steps = path.split('/').filter(|step| !step.is_empty());
    steps.fold(vec![v], |found, step| {
        let inner = |v: &'a Value| -> Vec<&'a Value> {
            match v {
                Value::Array(items) if step == "*" => items.iter().collect(),
                Value::Object(fields) => fields.get(step).into_iter().collect(),
                _ => Vec::new(),
            }
        };
        found.into_iter().flat_map(inner).collect()
    })
}

/// How many gates `v` has, whatever they are called and wherever they stand.
fn gates_in(v: &Value) -> usize {
    match v {
        Value::Array(items) => items.iter().map(gates_in).sum(),
        Value::Object(fields) => fields
            .iter()
            .map(|(key, v)| {
                let gate = key.starts_with("can_") || key.starts_with("may_");
                usize::from(gate && !v.is_null()) + gates_in(v)
            })
            .sum(),
        _ => 0,
    }
}

/// The acts that `row` speaks of. A gate that is in no row of [`GATES`] fails here.
pub(crate) fn offers(row: &Value) -> Vec<Offer> {
    let hull = row["hull_id"].as_str().expect("a hull");
    let mut offers = Vec::new();
    for (path, act, command) in GATES {
        for gate in at(row, path) {
            let Some(can) = gate[format!("can_{act}")].as_bool() else {
                continue;
            };
            let blocked = gate[format!("{act}_blocked_text")].as_str();
            assert_eq!(can, blocked.is_none(), "{path} {act}: {gate}");
            let mut command = command.replace("{hull}", hull);
            for name in ["component", "selector", "hull_id"] {
                if let Some(word) = gate[name].as_str() {
                    command = command.replace(&format!("{{{name}}}"), word);
                }
            }
            offers.push(Offer {
                command,
                blocked: blocked.map(str::to_owned),
            });
        }
    }
    assert_eq!(
        offers.len(),
        gates_in(row),
        "a gate is in no row of the table: {row}"
    );
    offers
}

/// `hull`'s row in `who`'s feed, asked for by her number.
pub(crate) fn row(tw: &mut TestWorld, who: ObjId, hull: ObjId) -> Value {
    let named = json!({ "hull_id": hull.to_string() });
    crate::support::bay_block(tw, who, hull, named).unwrap_or_else(|| panic!("no row of {hull}"))
}

/// **Every act that `hull`'s row says no to is refused with the text beside it**, and none of the
/// refusals changes her. Answers the row, and how many acts it said no to.
pub(crate) fn agree(tw: &mut TestWorld, who: ObjId, hull: ObjId) -> (Value, usize) {
    let shown = row(tw, who, hull);
    let mut refused = 0;
    for Offer { command, blocked } in offers(&shown) {
        let Some(blocked) = blocked else {
            continue;
        };
        let events = tw.run(who, &command);
        let said = tw.seen_by(&events, who).join("\n");
        assert_eq!(said.trim(), blocked.trim(), "{command}");
        refused += 1;
    }
    assert_eq!(row(tw, who, hull), shown, "a refusal changed her");
    (shown, refused)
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
    let now = tw.world().now().saturating_add(2);
    tw.set_now(now);
    let mut out = mush_core::Outbox::new();
    let engine = tw.engine_mut();
    mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
    out.events()
        .iter()
        .filter_map(|(audience, event)| match (audience, event) {
            (Audience::Actor(who), OutputEvent::Panel { feed, data, .. })
                if feed.as_str() == "panel.changed" =>
            {
                let count = data["revisions"]["port.industry/bay"].as_u64();
                Some((*who, count.unwrap_or(0)))
            }
            _ => None,
        })
        .collect()
}
