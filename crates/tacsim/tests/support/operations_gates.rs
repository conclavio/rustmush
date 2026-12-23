//! **The gates of `port.operations`, held to their commands** (doc 53 unit CL.26): what a `can_*` says
//! no to is refused by the command behind it, in the same words, and what it offers is not. The
//! stories of `domain_economy` and `domain_field` ask it at the turns of their own worlds.

#![allow(dead_code)]

use std::collections::{BTreeMap, BTreeSet};

use mush_core::{Audience, ObjId};
use mush_proto::OutputEvent;
use mush_testkit::TestWorld;
use serde_json::{Value, json};

/// Every gate: where it is, its act, the command that shows the act and does nothing, where there is
/// one, and the command that does it. A `{name}` is a value of the gate's object, or of one around it.
const GATES: [(&str, &str, Option<&str>, &str); 18] = [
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

/// One act that a frame speaks of.
pub(crate) struct Offer {
    act: &'static str,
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
                act,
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

/// Which acts were seen to be refused, and which to be offered.
#[derive(Default)]
pub(crate) struct Seen(pub BTreeSet<(&'static str, bool)>);

impl Seen {
    /// **Every act that `who`'s feed says no to is refused with the text beside it**, and every act it
    /// offers is shown and not refused, where a command shows it. Nothing of it changes anything.
    /// Answers the frame.
    pub(crate) fn agree(&mut self, tw: &mut TestWorld, who: ObjId) -> Value {
        let shown = pull(tw, who, json!({}));
        for offer in offers(&shown) {
            self.0.insert((offer.act, offer.blocked.is_none()));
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

/// The command that would do `act` for `who` now. The feed must offer it.
pub(crate) fn offered(tw: &mut TestWorld, who: ObjId, act: &str) -> String {
    let frame = pull(tw, who, json!({}));
    let offer = offers(&frame).into_iter().find(|offer| offer.act == act);
    let offer = offer.unwrap_or_else(|| panic!("no {act} in {frame}"));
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

/// Every act of the table.
pub(crate) fn acts() -> BTreeSet<&'static str> {
    GATES.iter().map(|(_, act, _, _)| *act).collect()
}
