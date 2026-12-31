//! **The wire rules that every panel feed shares** (doc 53c §3.13, unit CL.42): what a request may
//! hold, the header, a list and a text that can be cut, and the cut of a frame that is too large.
//!
//! `docs/interface/08-panel-feeds.md` states the rules for a client author. Nothing here knows what
//! a feed is about. What names a port, a site or an organization is in the crate that has those.
//!
//! ## A new feed
//!
//! ```
//! use mush_core::panel_wire::{
//!     FeedFrame, NO_CAP, Sections, capped, decode_closed_params, panel_reply,
//! };
//! use mush_core::{ObjId, World};
//! use mush_proto::{OutputEvent, RichText};
//! use serde_json::{Value, json};
//!
//! const FEED: &str = "home";
//! const VERSION: u32 = 1;
//! const SECTIONS: [&str; 1] = ["homes"];
//! const BAD_QUERY: &str = "Invalid home query.";
//!
//! #[derive(serde::Deserialize)]
//! #[serde(deny_unknown_fields)]
//! struct Params {
//!     #[serde(default)]
//!     sections: Sections,
//! }
//!
//! /// The body of the feed's `QueryHandler`.
//! fn answer(w: &World, actor: ObjId, params: &Value) -> Result<OutputEvent, RichText> {
//!     let asked: Params = decode_closed_params(w, actor, params, BAD_QUERY)?;
//!     asked.sections.check(&SECTIONS, BAD_QUERY)?;
//!     let mut frame = FeedFrame::open(w, actor, FEED, VERSION, &asked.sections);
//!     frame.put("max_guests", json!(4));
//!     frame.section("homes", || {
//!         let homes: Vec<&str> = Vec::new(); // Only those that `actor` may read.
//!         capped(homes, NO_CAP, |name| json!({ "name": name }))
//!     });
//!     panel_reply(FEED, params, frame.finish(), "Home payload too large.")
//! }
//! # let w = World::new_minimal();
//! # assert!(answer(&w, ObjId(9_999), &json!({})).is_err());
//! ```
//!
//! - Register the feed with `reg.panel_feed(FEED)` and drop the handle, because it is never pushed.
//!   Register the query with `reg.query_handler`, and each section that is counted with
//!   `reg.panel_section("home/homes")`. The number in the header is found by that name, and
//!   [`panel_changes`] says where to mark it.
//! - [`FeedFrame::section`] builds only what was asked for. Do not build a section before it.
//! - Give each list to [`capped`], or a frame that is too large cannot be cut. A list whose record can
//!   fail to read goes through [`marked`] too.
//! - A row, a total and a flag are given by the function that decides them for the command. A flag
//!   `can_x` has its reason beside it, `x_blocked_text`: [`gate_json`] makes the two, and [`gated`] puts them
//!   into a row.

use std::fmt::Display;

use mush_proto::{OutputEvent, PanelFrameKind, RichText, SmolStr};
use serde::Deserialize;
use serde::de::DeserializeOwned;
use serde_json::{Map, Value, json};

use crate::flags::Flags;
use crate::obj::{ObjId, ObjKind};
use crate::panel_changes;
use crate::world::World;

/// The most bytes the parameters of a request may take.
const MAX_QUERY_PARAMS_BYTES: usize = 256;
/// The most bytes one frame may take, as `port.trade` has it.
pub const MAX_FEED_FRAME_BYTES: usize = 128 * 1024;
/// The most bytes sent of a text that has no short limit of its own.
pub const MAX_PREVIEW_BYTES: usize = 512;
/// The cap of a list that is cut only when its frame is too large.
pub const NO_CAP: usize = usize::MAX;

/// **The sections a client asked for.** A request that names none gets the header alone, so that a
/// new section makes no older request dearer.
#[derive(Debug, Default, Deserialize)]
#[serde(transparent)]
pub struct Sections(Option<Vec<String>>);

impl Sections {
    /// Whether the client asked for the section `name`.
    pub fn asks(&self, name: &str) -> bool {
        self.0.iter().flatten().any(|asked| asked == name)
    }

    /// Whether the request has no list of sections, not even an empty one.
    pub const fn left_out(&self) -> bool {
        self.0.is_none()
    }

    /// The same, or all of `known` when the list is left out. The clients of `port.trade` are
    /// older than its sections, and read them all.
    pub fn or_all(self, known: &[&str]) -> Self {
        let all = || known.iter().map(|name| (*name).to_owned()).collect();
        Self(Some(self.0.unwrap_or_else(all)))
    }

    /// Refuse a name the feed does not have, as an unknown parameter is refused: a client that
    /// misspells a section would otherwise read its absence as an answer.
    ///
    /// # Errors
    ///
    /// `err_msg`, for such a name.
    pub fn check(&self, known: &[&str], err_msg: &str) -> Result<(), RichText> {
        let unknown = self
            .0
            .iter()
            .flatten()
            .any(|name| !known.contains(&name.as_str()));
        if unknown {
            return Err(RichText::plain(err_msg));
        }
        Ok(())
    }
}

/// **The parameters of a request**, or a refusal with `err_msg`: `actor` is no player any more, they
/// take too many bytes, or they are no `T`. Every `T` has `#[serde(deny_unknown_fields)]`, so that a
/// parameter with a slip in its name is refused and not passed over.
///
/// # Errors
///
/// `err_msg`, for each of the three.
pub fn decode_closed_params<T: DeserializeOwned>(
    w: &World,
    actor: ObjId,
    params: &Value,
    err_msg: &str,
) -> Result<T, RichText> {
    let bad = || RichText::plain(err_msg);
    let plays = w
        .get(actor)
        .is_some_and(|o| o.kind == ObjKind::Player && !o.flags.contains(Flags::GOING));
    if !plays || encoded_len(params) > MAX_QUERY_PARAMS_BYTES {
        return Err(bad());
    }
    let normalized = if params.is_null() {
        json!({})
    } else {
        params.clone()
    };
    serde_json::from_value(normalized).map_err(|_| bad())
}

/// All a client reads where the system behind the feed is switched off.
pub fn disabled_frame(feed: &str, version: u32) -> Value {
    json!({ "schema": { "id": feed, "version": version }, "enabled": false })
}

/// **One frame being built**: the header every feed sends, then the sections asked for.
pub struct FeedFrame<'a> {
    data: Map<String, Value>,
    sections: &'a Sections,
}

impl<'a> FeedFrame<'a> {
    /// A frame with nothing in it yet, for a feed that has a header of its own.
    pub fn empty(sections: &'a Sections) -> Self {
        Self {
            data: Map::new(),
            sections,
        }
    }

    /// A frame with the header that every feed sends. [`panel_reply`] adds the request to it.
    pub fn open(w: &World, actor: ObjId, feed: &str, version: u32, sections: &'a Sections) -> Self {
        let mut frame = Self::empty(sections);
        frame.put("schema", json!({ "id": feed, "version": version }));
        frame.put("enabled", json!(true));
        frame.put("now_ic", json!(w.world_ic_now().at));
        frame.put("now_utc", json!(w.now()));
        frame.put("ic_rate", json!(w.world_timeline().current().rate));
        frame.put_revisions(w, actor, feed, None);
        frame
    }

    /// Say how often each section asked for has changed for the reader, by the count that
    /// `panel.changed` sends, and when that count began. `in_header` is a section that the header
    /// itself holds, so it is in every answer.
    pub fn put_revisions(&mut self, w: &World, actor: ObjId, feed: &str, in_header: Option<&str>) {
        let asked = self.sections.0.iter().flatten().map(String::as_str);
        let revisions: Map<String, Value> = asked
            .chain(in_header)
            .map(|name| {
                let section = format!("{feed}/{name}");
                let changed = panel_changes::revision(w, actor, &section);
                (section, json!(changed))
            })
            .collect();
        self.put("revisions", Value::Object(revisions));
        self.put("started_utc", json!(panel_changes::started_utc(w, actor)));
    }

    /// Put a header value, sent whatever sections are asked for.
    pub fn put(&mut self, name: &str, value: Value) {
        self.data.insert(name.to_owned(), value);
    }

    /// Add a section when the client asked for it. One nobody asked for is not built.
    pub fn section(&mut self, name: &str, build: impl FnOnce() -> Value) {
        if self.sections.asks(name) {
            self.put(name, build());
        }
    }

    /// The answer, for [`panel_reply`].
    pub fn finish(self) -> Value {
        Value::Object(self.data)
    }
}

/// Send `data`, the answer to `params`, with its longest lists cut if it is too large. `err_msg` is
/// for a frame that is too large with every list empty.
///
/// The request goes back in the header, because not every client keeps the id that ties an answer to
/// it, and the same feed can be asked for in two ways at once.
///
/// # Errors
///
/// `err_msg`, as said.
pub fn panel_reply(
    feed: &'static str,
    params: &Value,
    mut data: Value,
    err_msg: &str,
) -> Result<OutputEvent, RichText> {
    if data["enabled"] == json!(true) {
        data["params"] = match params {
            Value::Null => json!({}),
            asked => asked.clone(),
        };
    }
    if !fit_frame(&mut data, MAX_FEED_FRAME_BYTES) {
        return Err(RichText::plain(err_msg));
    }
    Ok(OutputEvent::Panel {
        feed: SmolStr::new_static(feed),
        kind: PanelFrameKind::Keyframe,
        data,
    })
}

/// **The one shape of a list that can be cut**: at most `cap` rows, how many there are, and whether
/// rows are missing. `items` are only what the reader may see, or the total would tell of the rest,
/// and stand in order of need, because a cut takes the last.
pub fn capped<T>(items: Vec<T>, cap: usize, row: impl FnMut(T) -> Value) -> Value {
    let total = items.len();
    let rows: Vec<Value> = items.into_iter().take(cap).map(row).collect();
    json!({ "total": total, "truncated": rows.len() < total, "rows": rows })
}

/// **A [`capped`] list that says whether its record read.** Every list a record can fail to give
/// goes through here, so that no rows never reads as nothing there: of one that did not read,
/// nobody knows how many there are.
pub fn marked(list: Value, unreadable: bool) -> Value {
    let list = merged(list, json!({ "record_unreadable": unreadable }));
    if unreadable {
        return merged(list, json!({ "total": Value::Null }));
    }
    list
}

/// The start of `text`, cut at a character boundary, and whether it was cut.
pub fn preview(text: &str) -> (&str, bool) {
    let end = text.floor_char_boundary(MAX_PREVIEW_BYTES);
    (text.get(..end).unwrap_or_default(), end < text.len())
}

fn encoded_len(v: &Value) -> usize {
    serde_json::to_vec(v).map_or(usize::MAX, |bytes| bytes.len())
}

/// Cut the longest list, then the next longest, until `data` fits `max` bytes. False when nothing
/// is left to cut.
fn fit_frame(data: &mut Value, max: usize) -> bool {
    loop {
        let over = encoded_len(data).saturating_sub(max);
        if over == 0 {
            return true;
        }
        let mut longest = None;
        measure(data, &mut String::new(), &mut longest);
        let Some(list) = longest.and_then(|(_, at)| data.pointer_mut(&at)) else {
            return false;
        };
        let mut freed = 0_usize;
        if let Some(rows) = list.get_mut("rows").and_then(Value::as_array_mut) {
            while freed < over
                && let Some(row) = rows.pop()
            {
                freed = freed.saturating_add(encoded_len(&row)).saturating_add(1);
            }
        }
        if let Some(truncated) = list.get_mut("truncated") {
            *truncated = Value::Bool(true);
        }
    }
}

/// The bytes of `v`, and in `longest` the [`capped`] list with the most of its own. A list inside a
/// row counts for itself and not for the list around it, so that a long log is cut before the ship
/// it belongs to.
fn measure(v: &Value, at: &mut String, longest: &mut Option<(usize, String)>) -> usize {
    let mut child = |key: &str, v: &Value, at: &mut String| {
        let end = at.len();
        at.push('/');
        // A JSON pointer writes these two of a key in another way.
        at.push_str(&key.replace('~', "~0").replace('/', "~1"));
        let bytes = measure(v, at, longest);
        at.truncate(end);
        bytes.saturating_add(1)
    };
    match v {
        Value::Array(items) => {
            let mut bytes = 0_usize;
            for (n, item) in items.iter().enumerate() {
                bytes = bytes.saturating_add(child(&n.to_string(), item, at));
            }
            bytes
        }
        Value::Object(fields) => {
            if let (Some(rows @ Value::Array(items)), Some(Value::Bool(_))) =
                (fields.get("rows"), fields.get("truncated"))
            {
                let bytes = child("rows", rows, at);
                if !items.is_empty() && longest.as_ref().is_none_or(|(most, _)| bytes >= *most) {
                    *longest = Some((bytes, at.clone()));
                }
                return 0;
            }
            let mut bytes = 0_usize;
            for (key, field) in fields {
                bytes = bytes
                    .saturating_add(key.len().saturating_add(3))
                    .saturating_add(child(key, field, at));
            }
            bytes
        }
        Value::Null | Value::Bool(_) | Value::Number(_) | Value::String(_) => encoded_len(v),
    }
}

/// **A gate**: `can_<act>` and `<act>_blocked_text`, from the answer of the act's own check. Both are null
/// for an act that there is no command for, or that is not the reader's to do there.
pub fn gate_json<E: Display>(act: &str, answer: Option<Result<(), E>>) -> Value {
    let blocked = match &answer {
        Some(Err(refusal)) => Some(refusal.to_string()),
        Some(Ok(())) | None => None,
    };
    json!({
        format!("can_{act}"): answer.map(|answer| answer.is_ok()),
        format!("{act}_blocked_text"): blocked,
    })
}

/// `row` with a [`gate_json`] for each act.
pub fn gated<E: Display, const N: usize>(row: Value, gates: [(&str, Result<(), E>); N]) -> Value {
    gates.into_iter().fold(row, |row, (act, gate)| {
        merged(row, gate_json(act, Some(gate)))
    })
}

/// `base` with the fields of `more`.
pub fn merged(mut base: Value, more: Value) -> Value {
    if let (Value::Object(base), Value::Object(more)) = (&mut base, more) {
        base.extend(more);
    }
    base
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::obj::{GOD, LIMBO};
    use crate::panel_changes::PanelSectionHandle;

    const SECTIONS: [&str; 2] = ["homes", "guest_of"];

    #[derive(Debug, Deserialize)]
    #[serde(deny_unknown_fields)]
    struct Params {
        #[serde(default)]
        sections: Sections,
    }

    /// The sections that `actor`'s request asks for, or none when it is refused.
    fn asked(w: &World, actor: ObjId, params: &Value) -> Option<Sections> {
        const BAD_QUERY: &str = "Invalid home query.";
        let taken =
            decode_closed_params(w, actor, params, BAD_QUERY).and_then(|Params { sections }| {
                sections.check(&SECTIONS, BAD_QUERY).map(|()| sections)
            });
        if let Err(refusal) = &taken {
            assert_eq!(refusal, &RichText::plain(BAD_QUERY), "{params}");
        }
        taken.ok()
    }

    fn someone(w: &mut World, kind: ObjKind, name: &str) -> ObjId {
        w.create(kind, name, GOD, Some(LIMBO)).unwrap()
    }

    /// **CL.42**: what a request may hold, and who may send one. A mistake is refused and never
    /// passed over.
    #[test]
    fn a_request_is_closed_short_and_from_a_player() {
        /// A request of `bytes` bytes with a word of any length in it.
        fn of_length(bytes: usize) -> Value {
            let empty = json!({ "sections": [""] }).to_string().len();
            json!({ "sections": ["x".repeat(bytes - empty)] })
        }

        let mut w = World::new_minimal();
        let ann = someone(&mut w, ObjKind::Player, "Ann");
        for (params, names) in [
            (Value::Null, &[][..]),
            (json!({}), &[]),
            (json!({ "sections": null }), &[]),
            (json!({ "sections": [] }), &[]),
            (json!({ "sections": ["homes"] }), &["homes"]),
            (
                json!({ "sections": ["guest_of", "homes", "homes"] }),
                &SECTIONS,
            ),
        ] {
            let sections = asked(&w, ann, &params).unwrap();
            for name in SECTIONS {
                assert_eq!(
                    sections.asks(name),
                    names.contains(&name),
                    "{params}: {name}"
                );
            }
        }
        for params in [
            json!({ "sections": ["no_such_section"] }),
            json!({ "sections": ["homes", "no_such_section"] }),
            json!({ "sections": ["Homes"] }),
            json!({ "sections": "homes" }),
            json!({ "sections": [1] }),
            json!({ "no_such_parameter": true }),
            json!(7),
        ] {
            assert!(asked(&w, ann, &params).is_none(), "{params}");
        }

        let decoded =
            |actor, params: Value| decode_closed_params::<Params>(&w, actor, &params, "no").is_ok();
        assert!(decoded(ann, of_length(MAX_QUERY_PARAMS_BYTES)));
        assert!(!decoded(ann, of_length(MAX_QUERY_PARAMS_BYTES + 1)));

        let guard = someone(&mut w, ObjKind::Npc, "Guard");
        let bob = someone(&mut w, ObjKind::Player, "Bob");
        w.get_mut(bob).unwrap().flags.insert(Flags::GOING);
        for nobody in [guard, bob, ObjId(9_999)] {
            assert!(asked(&w, nobody, &json!({})).is_none(), "{nobody}");
        }
    }

    /// **CL.42**: the header of every feed. A section that nobody asked for is neither built nor
    /// numbered, and the answer repeats the request.
    #[test]
    fn a_frame_has_the_header_and_the_sections_asked_for() {
        let mut w = World::new_minimal();
        w.set_game_clock(crate::clock::GameClock {
            ic_ratio: 24,
            epoch_offset: 0,
        });
        w.set_now(1_000);
        let ann = someone(&mut w, ObjKind::Player, "Ann");
        w.panel_changes.arrive(ann, 1_000);
        for section in ["home/homes", "home/homes", "home/guest_of"] {
            PanelSectionHandle::new(section.into()).mark(&mut w, ann);
        }
        let params = json!({ "sections": ["homes"] });
        let sections = asked(&w, ann, &params).unwrap();
        let mut frame = FeedFrame::open(&w, ann, "home", 3, &sections);
        frame.put("max_guests", json!(4));
        frame.section("homes", || capped(vec!["Loft"], NO_CAP, |name| json!(name)));
        frame.section("guest_of", || unreachable!("nobody asked for it"));
        let sent = |params: &Value, data: Value| match panel_reply("home", params, data, "large") {
            Ok(OutputEvent::Panel { feed, kind, data }) => {
                assert_eq!((feed.as_str(), kind), ("home", PanelFrameKind::Keyframe));
                data
            }
            other => unreachable!("{other:?}"),
        };
        let header = json!({
            "schema": { "id": "home", "version": 3 },
            "enabled": true,
            "params": { "sections": ["homes"] },
            "now_ic": w.world_ic_now().at,
            "now_utc": 1_000,
            "ic_rate": 24,
            "revisions": { "home/homes": 2 },
            "started_utc": 1_000,
        });
        let own = json!({
            "max_guests": 4,
            "homes": { "total": 1, "truncated": false, "rows": ["Loft"] },
        });
        assert_eq!(sent(&params, frame.finish()), merged(header, own));

        let bare = FeedFrame::empty(&sections);
        let enabled = merged(bare.finish(), json!({ "enabled": true }));
        assert_eq!(sent(&Value::Null, enabled)["params"], json!({}));
        let disabled = disabled_frame("home", 3);
        assert_eq!(sent(&params, disabled.clone()), disabled);

        let large = json!({ "text": "x".repeat(MAX_FEED_FRAME_BYTES) });
        let refused = panel_reply("home", &params, large, "large");
        assert_eq!(refused, Err(RichText::plain("large")));
    }

    /// A frame of two lists, the first with a list of its own inside its one row.
    fn sample() -> Value {
        let text = |n: usize| json!({ "text": "x".repeat(n) });
        json!({
            "enabled": true,
            "ships": capped(vec![1], NO_CAP, |_| json!({
                "name": "Salt Moth",
                "log": capped(vec![100; 40], NO_CAP, text),
            })),
            "jobs": capped(vec![100; 5], NO_CAP, text),
        })
    }

    /// **B-554**: a frame that is too large loses the last rows of its longest list, says so, and
    /// keeps the rest. A log inside a ship's row is cut before the ship.
    #[test]
    fn an_oversized_frame_loses_the_end_of_its_longest_list() {
        let whole = sample();
        let mut cut = whole.clone();
        assert!(fit_frame(&mut cut, encoded_len(&whole)));
        assert_eq!(cut, whole);

        let max = encoded_len(&whole) - 1_000;
        assert!(fit_frame(&mut cut, max));
        assert!(encoded_len(&cut) <= max);
        let log = &cut["ships"]["rows"][0]["log"];
        let kept = log["rows"].as_array().map_or(0, Vec::len);
        assert!((25..40).contains(&kept), "{kept} log rows kept");
        assert_eq!(log["total"], json!(40));
        assert_eq!(log["truncated"], json!(true));
        assert_eq!(cut["ships"]["truncated"], json!(false));
        assert_eq!(cut["jobs"], whole["jobs"]);

        // Then the next longest, and at last nothing is left to cut.
        assert!(fit_frame(&mut cut, 700));
        assert_eq!(cut["ships"]["rows"][0]["log"]["rows"], json!([]));
        assert_eq!(cut["jobs"]["truncated"], json!(true));
        assert!(!fit_frame(&mut cut, 50));
    }

    /// A key with the two characters that a JSON pointer writes in another way is found again.
    #[test]
    fn a_list_under_a_key_with_a_slash_is_cut_too() {
        let text = |n: usize| json!({ "text": "x".repeat(n) });
        let mut cut = json!({ "port/a~b": { "log": capped(vec![100; 5], NO_CAP, text) } });
        assert!(fit_frame(&mut cut, 300));
        assert_eq!(cut["port/a~b"]["log"]["truncated"], json!(true));
    }

    /// **B-552**: of a list whose record does not read nobody knows the total, and no rows is not
    /// none.
    #[test]
    fn a_list_whose_record_does_not_read_has_no_total() {
        let list = || capped(vec![1, 2], NO_CAP, |n| json!(n));
        assert_eq!(
            marked(list(), false),
            json!({ "rows": [1, 2], "total": 2, "truncated": false, "record_unreadable": false })
        );
        assert_eq!(
            marked(list(), true),
            json!({ "rows": [1, 2], "total": null, "truncated": false, "record_unreadable": true })
        );
    }

    #[test]
    fn a_long_text_is_cut_between_characters_and_says_so() {
        let short = "a".repeat(MAX_PREVIEW_BYTES);
        assert_eq!(preview(&short), (short.as_str(), false));
        // Three bytes each, and the limit falls inside one.
        let long = "\u{2014}".repeat(MAX_PREVIEW_BYTES);
        let (text, cut) = preview(&long);
        assert!(cut);
        assert_eq!(text.len(), MAX_PREVIEW_BYTES / 3 * 3);
    }
}
