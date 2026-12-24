//! **The gates of the works, the yard, the fitting shop, the end-user register, the relay foundry and the Isidis
//! operation, held to their commands** (doc 53c §3, rule 3), and what a story asks of such a table: what a `can_*` says no to is
//! refused by the command behind it, with the same words. The stories ask it at the turns of their own
//! worlds.

// Each binary uses its share of these.
#![allow(dead_code)]

use std::collections::BTreeMap;

use mush_core::{Audience, ObjId};
use mush_proto::OutputEvent;
use mush_testkit::TestWorld;
use serde_json::Value;

use crate::gate_names::{gates_in, with_around};

/// One gate of a table: where it is, with `*` for each item of a list, or `*haul` for those of that `kind`; its act, whose flag is
/// `can_<act>`; and the command that asks the same. In the command `{name}` is a field beside the
/// gate, or of the row around it, or a name that the story gives.
pub(crate) type Gate = (&'static str, &'static str, &'static str);

/// Every gate of a row of `orders` in `port.industry`. A story names the `{verb}`, `+works` or `+yard`.
pub(crate) const ORDER: [Gate; 5] = [
    ("", "deliver", "{verb}/deliver {id}=all"),
    ("", "buy", "{verb}/buy {id}"),
    ("/bill/*", "buy", "{verb}/buy {id}={good}"),
    ("", "collect", "{verb}/collect {id}"),
    ("", "cancel", "{verb}/cancel {id}"),
];

/// Every gate of a row of `recipes` at the yard.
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

/// Every gate of `relay_foundry` and `relay_fleet` in `port.network`.
pub(crate) const RELAY: [Gate; 9] = [
    ("/relay_foundry", "issue_stock", "+relaypair/stock"),
    (
        "/relay_foundry/pairs/rows/*",
        "collect",
        "+relaypair/collect {work_order}",
    ),
    (
        "/relay_foundry/pairs/rows/*/halves/*",
        "load",
        "+relaypair/load {id}",
    ),
    (
        "/relay_foundry/pairs/rows/*/halves/*",
        "unload",
        "+relaypair/unload {id}",
    ),
    (
        "/relay_foundry/mounts_here/rows/*",
        "discover",
        "+relaypair/discover {half_id}",
    ),
    ("/relay_fleet", "fund", "+relayfleet/fund"),
    ("/relay_fleet", "consent", "+relayfleet/consent yes"),
    ("/relay_fleet", "remove", "+relayfleet/remove"),
    (
        "/relay_fleet/refits/rows/*",
        "refit",
        "+relayfleet/refit {work_order}",
    ),
];

/// Every gate of `isidis_operation` in `port.network`. A story names the `{hull}` that an escort as a whole is asked
/// with: the player's first, or one that is not theirs when they have none.
pub(crate) const ISIDIS: [Gate; 4] = [
    ("/work/rows/*haul", "take", "+haul/accept {job} go"),
    (
        "/work/rows/*escort",
        "take",
        "+escort/accept {job} with={hull} go",
    ),
    (
        "/work/rows/*escort/escort/with/*",
        "take",
        "+escort/accept {job} with={hull_id} go",
    ),
    ("/bid", "sell", "+market/sell {listing_id}=all"),
];

/// One act that a feed speaks of.
pub(crate) struct Offer {
    /// What the player would type.
    pub command: String,
    /// The line with which it would be refused, none when it would be taken.
    pub blocked: Option<String>,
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
        for around in with_around(root, path) {
            let gate = around.last().expect("the gate");
            let Some(can) = gate[format!("can_{act}")].as_bool() else {
                continue;
            };
            let blocked = gate[format!("{act}_blocked_text")].as_str();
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
