//! **The gates of the port feeds, held to the commands** (doc 53c §3, rule 3): what `can_*` or
//! `may_*` says no to is refused by the command behind it, with the same words. Each section has a
//! table of its gates; the stories ask it at the turns of their own worlds.

// Each binary uses its share of these.
#![allow(dead_code)]

use std::collections::BTreeMap;

use mush_core::{Audience, ObjId};
use mush_proto::OutputEvent;
use mush_testkit::TestWorld;
use serde_json::Value;

/// One gate of a table: where it is, with `*` for each item of a list; its act, whose flag is
/// `can_<act>`, or the flag itself when it begins with `may_`; and the command that asks the same. In
/// the command `{name}` is a field beside the gate, or of the row around it, or a name that the
/// story gives.
pub(crate) type Gate = (&'static str, &'static str, &'static str);

/// Every gate of a row of `orders` in `port.industry`. A story names the `{verb}`, `+works` or `+yard`.
pub(crate) const ORDER: [Gate; 5] = [
    ("", "deliver", "{verb}/deliver {id}=all"),
    ("", "buy", "{verb}/buy {id}"),
    ("/bill/*", "buy", "{verb}/buy {id}={good}"),
    ("", "collect", "{verb}/collect {id}"),
    ("", "cancel", "{verb}/cancel {id}"),
];

/// Every gate of the works or the yard in `facilities`. A story names a `{recipe}` made there.
pub(crate) const FACILITY: [Gate; 2] = [
    ("", "may_order", "{verb}/order {recipe}"),
    (
        "",
        "may_order_for_operator",
        "{verb}/order {recipe}=org:{operator}",
    ),
];

/// Every gate of a row of `recipes`.
pub(crate) const RECIPE: [Gate; 1] = [(
    "/fund/organizations/rows/*",
    "fund",
    "+yard/fund {recipe}=org:{organization_id}",
)];

/// Every gate of `core_shop`. A story names the `{core}` that it fits and a `{player}` to offer one to.
pub(crate) const CORE_SHOP: [Gate; 7] = [
    ("/classes/*", "buy", "+core/buy {class} go"),
    ("/cores/*", "sell", "+core/sell {core_id}"),
    (
        "/cores/*",
        "offer",
        "+core/offer {core_id}={player} price=100",
    ),
    ("/fit", "fit", "+core/fit {core}=her go"),
    ("/fit/hulls/*", "fit", "+core/fit {core}={hull_id} go"),
    ("/offers/rows/*", "accept", "+core/accept {object_id}=go"),
    (
        "/offers/rows/*",
        "withdraw",
        "+core/offer {object_id}=withdraw",
    ),
];

/// The gate of `end_user` in `port.operations`.
pub(crate) const END_USER: [Gate; 1] = [("", "apply", "+enduser/apply")];

/// One act that a feed speaks of.
pub(crate) struct Offer {
    /// What the player would type.
    pub command: String,
    /// The line with which it would be refused, none when it would be taken.
    pub blocked: Option<String>,
}

/// Everything at `path` in `v`, each with what is around it, the outermost first.
fn at<'a>(v: &'a Value, path: &str) -> Vec<Vec<&'a Value>> {
    let steps = path.split('/').filter(|step| !step.is_empty());
    steps.fold(vec![vec![v]], |found, step| {
        let inner = |around: Vec<&'a Value>| -> Vec<Vec<&'a Value>> {
            let next: Vec<&'a Value> = match around.last() {
                Some(Value::Array(items)) if step == "*" => items.iter().collect(),
                Some(Value::Object(fields)) => fields.get(step).into_iter().collect(),
                _ => Vec::new(),
            };
            let with = |v| around.iter().copied().chain([v]).collect();
            next.into_iter().map(with).collect()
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

/// `command` with its names filled: those of the story, then those beside the gate.
fn filled(command: &str, around: &[&Value], named: &[(&str, &str)]) -> String {
    let mut command = command.to_owned();
    for (name, word) in named {
        command = command.replace(&format!("{{{name}}}"), word);
    }
    for fields in around.iter().rev().filter_map(|v| v.as_object()) {
        for (name, v) in fields {
            let word = v.as_str().map(str::to_owned);
            if let Some(word) = word.or_else(|| v.as_u64().map(|n| n.to_string())) {
                command = command.replace(&format!("{{{name}}}"), &word);
            }
        }
    }
    command
}

/// The acts that `root` speaks of, by `table`. A gate that is in no row of the table fails here.
pub(crate) fn offers(table: &[Gate], root: &Value, named: &[(&str, &str)]) -> Vec<Offer> {
    let mut offers = Vec::new();
    for (path, act, command) in table {
        let bare = act.strip_prefix("may_");
        let flag = bare.map_or_else(|| format!("can_{act}"), |_| (*act).to_owned());
        let why = format!("{}_blocked_text", bare.unwrap_or(act));
        for around in at(root, path) {
            let gate = around.last().expect("the gate");
            let Some(can) = gate[&flag].as_bool() else {
                continue;
            };
            let blocked = gate[&why].as_str();
            assert_eq!(can, blocked.is_none(), "{path} {act}: {gate}");
            offers.push(Offer {
                command: filled(command, &around, named),
                blocked: blocked.map(str::to_owned),
            });
        }
    }
    assert_eq!(
        offers.len(),
        gates_in(root),
        "a gate is in no row of the table: {root}"
    );
    offers
}

/// **Every act that `read`'s answer says no to is refused with the text beside it**, and none of the
/// refusals changes that answer. Answers it, and how many acts it said no to.
pub(crate) fn agree(
    tw: &mut TestWorld,
    who: ObjId,
    table: &[Gate],
    named: &[(&str, &str)],
    read: impl Fn(&mut TestWorld) -> Value,
) -> (Value, usize) {
    let shown = read(tw);
    let mut refused = 0;
    for Offer { command, blocked } in offers(table, &shown, named) {
        let Some(blocked) = blocked else {
            continue;
        };
        let events = tw.run(who, &command);
        let said = tw.seen_by(&events, who).join("\n");
        assert_eq!(said.trim(), blocked.trim(), "{command}");
        refused += 1;
    }
    assert_eq!(read(tw), shown, "a refusal changed something");
    (shown, refused)
}

/// Who gets a frame of `panel.changed` now, with the number that it has for `section`.
pub(crate) fn hints(tw: &mut TestWorld, section: &str) -> BTreeMap<ObjId, u64> {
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
                let count = data["revisions"][section].as_u64();
                Some((*who, count.unwrap_or(0)))
            }
            _ => None,
        })
        .collect()
}
