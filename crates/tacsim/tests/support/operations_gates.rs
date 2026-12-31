//! **The gates of `port.operations`, held to their commands** (doc 53 unit CL.26): what a `can_*` says
//! no to is refused by the command behind it, in the same words, and what it offers is not. The
//! stories of `domain_economy` and `domain_field` ask it at the turns of their own worlds.

#![allow(dead_code)]

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{Audience, ObjId};
use mush_proto::OutputEvent;
use mush_testkit::TestWorld;
use serde_json::{Value, json};

use crate::gate_names::gates_in;

/// Every gate: where it is, its act, the command that shows the act and does nothing, where there is
/// one, and the command that does it. A `{name}` is a value of the gate's object, or of one around it.
pub(crate) const GATES: [(&str, &str, Option<&str>, &str); 18] = [
    ("/license", "buy", Some("+license/buy"), "+license/buy go"),
    (
        "/rigs/lease_offers/*",
        "lease",
        Some("+tv/lease {design}"),
        "+tv/lease {design} go",
    ),
    (
        "/rigs/rows/*",
        "return",
        Some("+tv/{slot} lease return"),
        "+tv/{slot} lease return go",
    ),
    (
        "/rigs/rows/*",
        "sign_loans",
        Some("+tv/{slot}/permissions"),
        "+tv/{slot}/permissions go",
    ),
    ("/rigs/rows/*/cab", "board", None, "+tv/{slot} board"),
    ("/rigs/rows/*/cab", "leave", None, "+tv/{slot} leave"),
    (
        "/stations/rows/*",
        "focus",
        None,
        "+focus {unit_id}/{station}",
    ),
    (
        "/stations/rows/*",
        "handoff",
        None,
        "@station/handoff {unit_id}/{station}",
    ),
    (
        "/stations/rows/*",
        "release",
        None,
        "@station/release {unit_id}/{station}",
    ),
    (
        "/claims/stakes/*",
        "stake",
        Some("+claim/stake {slot}"),
        "+claim/stake {slot} go",
    ),
    (
        "/claims/rows/*",
        "renew",
        Some("+claim/renew {site} {block}"),
        "+claim/renew {site} {block} go",
    ),
    (
        "/claims/rows/*",
        "release",
        Some("+claim/release {site} {block}"),
        "+claim/release {site} {block} go",
    ),
    (
        "/claims/rows/*",
        "contest",
        Some("+claim/contest {block}"),
        "+claim/contest {block} go",
    ),
    (
        "/salvage/custody/rows/*",
        "file",
        Some("+salvage/claim {hull_id}"),
        "+salvage/claim {hull_id} go",
    ),
    (
        "/salvage/custody/rows/*",
        "contest",
        Some("+salvage/contest {hull_id}"),
        "+salvage/contest {hull_id} go",
    ),
    (
        "/used_hulls/rows/*",
        "buy",
        Some("+salvage/buy {hull_id}"),
        "+salvage/buy {hull_id} go",
    ),
    (
        "/active_fields/rows/*/parties/*",
        "mark",
        None,
        "+field/mark {party}=hostile",
    ),
    ("/active_fields/void_offer", "void", None, "+field/void"),
];

/// The sections that have a gate.
const SECTIONS: [&str; 7] = [
    "license",
    "rigs",
    "stations",
    "claims",
    "salvage",
    "used_hulls",
    "active_fields",
];

/// The words that name a gate's object.
type Words = BTreeMap<String, String>;

/// Everything at `path` in `v`, where `*` is each item of a list, with the words on the way there.
fn at<'a>(v: &'a Value, path: &str) -> Vec<(Words, &'a Value)> {
    let name = |mut words: Words, v: &Value| {
        for (key, v) in v.as_object().into_iter().flatten() {
            match v {
                Value::String(text) => words.insert(key.clone(), text.clone()),
                Value::Number(n) => words.insert(key.clone(), n.to_string()),
                _ => None,
            };
        }
        words
    };
    let mut found = vec![(Words::new(), v)];
    for step in path.split('/').filter(|step| !step.is_empty()) {
        let inner = |(words, v): (Words, &'a Value)| -> Vec<(Words, &'a Value)> {
            let items: Vec<&Value> = match v {
                Value::Array(items) if step == "*" => items.iter().collect(),
                Value::Object(fields) => fields.get(step).into_iter().collect(),
                _ => Vec::new(),
            };
            let named = |v| (name(words.clone(), v), v);
            items.into_iter().map(named).collect()
        };
        found = found.into_iter().flat_map(inner).collect();
    }
    found
}

/// Where a gate is and its act. The act alone names no row: a license and a used hull are both bought.
pub(crate) type Gate = (&'static str, &'static str);

/// One act that a frame speaks of.
pub(crate) struct Offer {
    /// The row of the table: where its gate is, and its act.
    gate: Gate,
    /// What shows the act, when something does.
    show: Option<String>,
    /// What does it.
    pub command: String,
    /// The line with which it would be refused, none when it would be taken.
    pub blocked: Option<String>,
}

/// The acts that the gated sections of `frame` speak of. A gate that is in no row of the table fails
/// here, and so does one whose reason does not go with its answer.
pub(crate) fn offers(frame: &Value) -> Vec<Offer> {
    let mut offers = Vec::new();
    for (path, act, show, command) in GATES {
        for (words, gate) in at(frame, path) {
            let Some(can) = gate[format!("can_{act}")].as_bool() else {
                assert!(
                    gate[format!("{act}_blocked_text")].is_null(),
                    "{act}: {gate}"
                );
                continue;
            };
            let blocked = gate[format!("{act}_blocked_text")].as_str();
            assert_eq!(can, blocked.is_none(), "{path} {act}: {gate}");
            let line = |command: &str| {
                // The pool's own design has no word.
                let mut line = command.replace("{design}", words.get("design").map_or("", |w| w));
                for (key, word) in &words {
                    line = line.replace(&format!("{{{key}}}"), word);
                }
                assert!(!line.contains('{'), "{line}: {gate}");
                line
            };
            offers.push(Offer {
                gate: (path, act),
                show: show.map(line),
                command: line(command),
                blocked: blocked.map(str::to_owned),
            });
        }
    }
    let there: usize = SECTIONS.iter().map(|name| gates_in(&frame[*name])).sum();
    assert_eq!(
        offers.len(),
        there,
        "a gate is in no row of the table: {frame}"
    );
    offers
}

/// What `who`'s client pulls of the gated sections.
pub(crate) fn pull(tw: &mut TestWorld, who: ObjId, mut args: Value) -> Value {
    args["sections"] = json!(SECTIONS);
    let feed = tacsim::port_operations_feed::PORT_OPERATIONS_FEED;
    crate::support::pull_feed(tw, who, feed, args)
}

/// The line with which `line` is refused to `who`, if it is.
pub(crate) fn refusal(tw: &mut TestWorld, who: ObjId, line: &str) -> Option<String> {
    let events = tw.run(who, line);
    events.iter().find_map(|(_, event)| match event {
        OutputEvent::Sys(text) => text
            .spans()
            .iter()
            .any(|span| span.tag.as_deref() == Some("error"))
            .then(|| text.to_plain_text()),
        _ => None,
    })
}

/// Whether a reason is about another row than the one the command would work on, so that the command
/// never says it: the page tells a client so.
fn is_elsewhere(blocked: &str) -> bool {
    blocked.ends_with("is contested from aboard your ship there.")
        || (blocked.starts_with("+tv/") && blocked.contains(" names "))
        || blocked.starts_with("+field/mark marks from ")
}

/// Which gates were seen to say no, and which to offer their act.
#[derive(Default)]
pub(crate) struct Seen(pub BTreeSet<(Gate, bool)>);

impl Seen {
    /// **Every act that `who`'s feed says no to is refused with the text beside it**, and every act it
    /// offers is shown and not refused, where a command shows it. Nothing of it changes anything.
    /// Answers the frame.
    pub(crate) fn agree(&mut self, tw: &mut TestWorld, who: ObjId) -> Value {
        let shown = pull(tw, who, json!({}));
        for offer in offers(&shown) {
            self.0.insert((offer.gate, offer.blocked.is_none()));
            match (&offer.blocked, &offer.show) {
                (Some(blocked), _) if is_elsewhere(blocked) => {}
                (Some(blocked), _) => {
                    let said = refusal(tw, who, &offer.command);
                    let said = said.as_deref().map(str::trim);
                    assert_eq!(said, Some(blocked.trim()), "{}", offer.command);
                }
                (None, Some(show)) => {
                    assert_eq!(refusal(tw, who, show), None, "{show}: {shown}");
                }
                (None, None) => {}
            }
        }
        assert_eq!(
            pull(tw, who, json!({})),
            shown,
            "a refusal changed something"
        );
        shown
    }
}

/// The command that would do `act` for `who` now. The feed must offer it, and only one gate have it.
pub(crate) fn offered(tw: &mut TestWorld, who: ObjId, act: &str) -> String {
    let rows: Vec<Gate> = gates().into_iter().filter(|gate| gate.1 == act).collect();
    let [gate] = rows[..] else {
        panic!("{act} stands at {rows:?}: name the one with `offered_at`");
    };
    offered_at(tw, who, gate)
}

/// [`offered`] for an act that more than one gate has.
pub(crate) fn offered_at(tw: &mut TestWorld, who: ObjId, gate: Gate) -> String {
    let frame = pull(tw, who, json!({}));
    let offer = offers(&frame).into_iter().find(|offer| offer.gate == gate);
    let offer = offer.unwrap_or_else(|| panic!("no {gate:?} in {frame}"));
    assert_eq!(offer.blocked, None, "{}", offer.command);
    offer.command
}

/// Who gets a frame of `panel.changed` now, with the numbers that it has for `port.operations`.
pub(crate) fn hints(tw: &mut TestWorld) -> BTreeMap<ObjId, BTreeMap<String, u64>> {
    let now = tw.world().now().saturating_add(2);
    tw.set_now(now);
    let mut out = mush_core::Outbox::new();
    let engine = tw.engine_mut();
    mush_core::panel_changes::send_due(&mut engine.world, &engine.registry, &mut out);
    let numbers = |data: &Value| {
        let revisions = data["revisions"].as_object().expect("the numbers");
        let named = revisions.iter().filter_map(|(name, n)| {
            let section = name.strip_prefix("port.operations/")?;
            Some((section.to_owned(), n.as_u64()?))
        });
        named.collect()
    };
    out.events()
        .iter()
        .filter_map(|(audience, event)| match (audience, event) {
            (Audience::Actor(who), OutputEvent::Panel { feed, data, .. })
                if feed.as_str() == "panel.changed" =>
            {
                Some((*who, numbers(data)))
            }
            _ => None,
        })
        .collect()
}

/// Every gate of the table.
pub(crate) fn gates() -> BTreeSet<Gate> {
    GATES
        .iter()
        .map(|(path, act, _, _)| (*path, *act))
        .collect()
}
