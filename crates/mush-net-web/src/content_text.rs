//! JSON text that keeps its author's layout.
//!
//! The content files are written by hand, each with its own key order, number spelling and
//! indentation. A studio client reads only the values, so the text it sends back has none of that.
//! [`patch_json_text`] applies the values it sends to the text on the base branch, so that a pull
//! request moves only the lines that say something new.
//!
//! Nothing here knows of the web server, of git or of packs.

use std::collections::BTreeMap;
use std::ops::Range;

use serde_json::Value;
use sha2::{Digest as _, Sha256};

/// The most item pairs that two arrays are aligned over; larger ones are paired in order.
const MAX_ALIGN_CELLS: usize = 1_000_000;

/// Write `value` as the studio clients do before they hash a baseline: compact, with sorted keys and
/// with numbers as JavaScript prints them. A browser reads `10.0` as the number 10 and cannot write
/// the original text back, so hashing the server's own form would call every such file changed.
pub(crate) fn client_canonical_json(value: &Value) -> String {
    fn write(value: &Value, out: &mut String) {
        match value {
            Value::Array(items) => {
                out.push('[');
                for (idx, item) in items.iter().enumerate() {
                    if idx > 0 {
                        out.push(',');
                    }
                    write(item, out);
                }
                out.push(']');
            }
            Value::Object(map) => {
                let mut members: Vec<(&String, &Value)> = map.iter().collect();
                members.sort_unstable_by_key(|(key, _)| *key);
                out.push('{');
                for (idx, (key, member)) in members.into_iter().enumerate() {
                    if idx > 0 {
                        out.push(',');
                    }
                    out.push_str(&Value::from(key.as_str()).to_string());
                    out.push(':');
                    write(member, out);
                }
                out.push('}');
            }
            Value::Number(num) => match num.as_f64() {
                Some(float) => out.push_str(&client_number_text(float)),
                None => out.push_str(&num.to_string()),
            },
            other => out.push_str(&other.to_string()),
        }
    }
    let mut out = String::new();
    write(value, &mut out);
    out
}

/// The text of a number as JavaScript's `JSON.stringify` writes it.
fn client_number_text(float: f64) -> String {
    let size = float.abs();
    if size == 0.0 {
        // Also negative zero, which JavaScript writes without its sign.
        return "0".to_owned();
    }
    if (1e-6..1e21).contains(&size) {
        return format!("{float}");
    }
    let text = format!("{float:e}");
    if size >= 1e21 {
        text.replace('e', "e+")
    } else {
        text
    }
}

/// Apply the values of `edited` to `base`, and keep the layout of `base` wherever its values stay.
///
/// Two numbers count as one when a browser reads them as one, so `10.0` stays where the client sent
/// `10`. The answer reads, to a browser, as exactly the value of `edited`. It is `None` when either
/// text is not JSON, or when an object in one of them names a key twice.
pub(crate) fn patch_json_text(base: &str, edited: &str) -> Option<String> {
    let old = Document::parse(base)?;
    let new = Document::parse(edited)?;
    let mut out = String::with_capacity(base.len());
    out.push_str(old.text.get(..old.root.span.start)?);
    Patch {
        style: Style::of(&old),
        old: &old,
        new: &new,
    }
    .merge(&old.root, &new.root, Slot::default(), &mut out);
    out.push_str(old.text.get(old.root.span.end..)?);

    let read = |text: &str| {
        serde_json::from_str::<Value>(text)
            .ok()
            .map(|value| client_canonical_json(&value))
    };
    (read(&out)? == read(edited)?).then_some(out)
}

/// `text` with the string at `path` replaced and nothing else touched, or `None` when `path` does not
/// lead to a string.
pub(crate) fn replace_json_string(text: &str, path: &[&str], value: &str) -> Option<String> {
    let document = Document::parse(text)?;
    let mut node = &document.root;
    for key in path {
        let Kind::Object(parts) = &node.kind else {
            return None;
        };
        node = &parts.iter().find(|part| part.key == *key)?.node;
    }
    if !document.slice(&node.span).starts_with('"') {
        return None;
    }
    let mut out = text.to_owned();
    out.replace_range(node.span.clone(), &Value::from(value).to_string());
    Some(out)
}

/// One JSON value, and where its text is.
struct Node {
    span: Range<usize>,
    /// Equal for two values that a browser reads as one, whatever their text.
    id: [u8; 32],
    kind: Kind,
}

enum Kind {
    Scalar,
    Array(Vec<Part>),
    Object(Vec<Part>),
}

impl Node {
    fn parts(&self) -> &[Part] {
        match &self.kind {
            Kind::Scalar => &[],
            Kind::Array(parts) | Kind::Object(parts) => parts,
        }
    }
}

/// An item of an array or a member of an object.
struct Part {
    /// The space between the bracket or comma before the part and the part itself.
    lead: Range<usize>,
    /// The key of a member; an item has none.
    key: String,
    key_span: Range<usize>,
    node: Node,
    /// The space between the part and the comma or bracket after it.
    tail: Range<usize>,
}

/// A JSON text and the places of all its values.
struct Document<'a> {
    text: &'a str,
    root: Node,
}

impl<'a> Document<'a> {
    fn parse(text: &'a str) -> Option<Self> {
        // The reader below finds places in a text that is known to be JSON, and to be no deeper than
        // serde_json allows.
        serde_json::from_str::<Value>(text).ok()?;
        let mut reader = Reader { text, at: 0 };
        reader.space();
        let root = reader.value()?;
        Some(Self { text, root })
    }

    fn slice(&self, span: &Range<usize>) -> &'a str {
        self.text.get(span.clone()).unwrap_or_default()
    }
}

struct Reader<'a> {
    text: &'a str,
    at: usize,
}

impl Reader<'_> {
    fn peek(&self) -> Option<u8> {
        self.text.as_bytes().get(self.at).copied()
    }

    /// Step over white space, and answer where it was.
    fn space(&mut self) -> Range<usize> {
        let start = self.at;
        while matches!(self.peek(), Some(b' ' | b'\t' | b'\r' | b'\n')) {
            self.at += 1;
        }
        start..self.at
    }

    /// Step over a string, and answer where it was.
    fn string(&mut self) -> Option<Range<usize>> {
        let start = self.at;
        self.at += 1;
        loop {
            match self.peek()? {
                b'"' => {
                    self.at += 1;
                    return Some(start..self.at);
                }
                b'\\' => self.at += 2,
                _ => self.at += 1,
            }
        }
    }

    fn value(&mut self) -> Option<Node> {
        let start = self.at;
        let (kind, id) = match self.peek()? {
            b'[' => {
                let parts = self.parts(b']', false)?;
                let id = id_of(b"[", parts.iter().map(|part| part.node.id));
                (Kind::Array(parts), id)
            }
            b'{' => {
                let parts = self.parts(b'}', true)?;
                let ids: BTreeMap<&str, [u8; 32]> = parts
                    .iter()
                    .map(|part| (part.key.as_str(), part.node.id))
                    .collect();
                if ids.len() != parts.len() {
                    return None;
                }
                let members = ids
                    .iter()
                    .flat_map(|(key, id)| [Sha256::digest(key.as_bytes()).into(), *id]);
                let id = id_of(b"{", members);
                (Kind::Object(parts), id)
            }
            first => {
                if first == b'"' {
                    self.string()?;
                } else {
                    while matches!(
                        self.peek(),
                        Some(b'0'..=b'9' | b'a'..=b'z' | b'A'..=b'Z' | b'+' | b'-' | b'.')
                    ) {
                        self.at += 1;
                    }
                }
                let value: Value = serde_json::from_str(self.text.get(start..self.at)?).ok()?;
                let id = Sha256::digest(client_canonical_json(&value).as_bytes()).into();
                (Kind::Scalar, id)
            }
        };
        Some(Node {
            span: start..self.at,
            id,
            kind,
        })
    }

    fn parts(&mut self, close: u8, keyed: bool) -> Option<Vec<Part>> {
        let mut parts = Vec::new();
        self.at += 1;
        loop {
            let lead = self.space();
            if parts.is_empty() && self.peek()? == close {
                self.at += 1;
                return Some(parts);
            }
            let mut key = String::new();
            let mut key_span = self.at..self.at;
            if keyed {
                key_span = self.string()?;
                key = serde_json::from_str(self.text.get(key_span.clone())?).ok()?;
                self.space();
                self.at += 1;
                self.space();
            }
            let node = self.value()?;
            let tail = self.space();
            parts.push(Part {
                lead,
                key,
                key_span,
                node,
                tail,
            });
            let after = self.peek()?;
            self.at += 1;
            if after == close {
                return Some(parts);
            }
        }
    }
}

fn id_of(open: &[u8], ids: impl Iterator<Item = [u8; 32]>) -> [u8; 32] {
    let mut hasher = Sha256::new();
    hasher.update(open);
    for id in ids {
        hasher.update(id);
    }
    hasher.finalize().into()
}

/// How a text lays out what it has no example for.
struct Style<'a> {
    newline: &'static str,
    /// One step of indentation.
    step: &'a str,
    /// What stands between a key and its value.
    colon: &'a str,
    /// What stands between two values on one line.
    comma: &'static str,
    /// What stands inside the brackets of an object on one line.
    pad: &'static str,
}

impl<'a> Style<'a> {
    fn of(document: &Document<'a>) -> Self {
        let first = document.root.parts().first();
        let colon = first
            .filter(|part| !part.key_span.is_empty())
            .map_or(": ", |part| {
                document.slice(&(part.key_span.end..part.node.span.start))
            });
        Self {
            newline: if document.text.contains("\r\n") {
                "\r\n"
            } else {
                "\n"
            },
            step: first
                .and_then(|part| document.slice(&part.lead).rsplit_once('\n'))
                .map_or("  ", |(_, step)| step),
            colon,
            comma: if colon == ":" { "," } else { ", " },
            pad: if document.text.contains("{ \"") {
                " "
            } else {
                ""
            },
        }
    }
}

/// The place that a value is written to.
#[derive(Clone, Copy, Default)]
struct Slot<'a> {
    /// The indentation of the line that the value starts on.
    indent: &'a str,
    /// Whether the value stands in a row, so that it must not break the line.
    inline: bool,
}

struct Patch<'a> {
    old: &'a Document<'a>,
    new: &'a Document<'a>,
    style: Style<'a>,
}

impl<'a> Patch<'a> {
    /// Whether a value is an array or object with parts, all on one line.
    fn is_row(&self, node: &Node) -> bool {
        !node.parts().is_empty() && !self.old.slice(&node.span).contains('\n')
    }

    fn merge(&self, old: &'a Node, new: &'a Node, slot: Slot<'a>, out: &mut String) {
        if old.id == new.id {
            out.push_str(self.old.slice(&old.span));
            return;
        }
        let plan = match (&old.kind, &new.kind) {
            (Kind::Array(was), Kind::Array(now)) if !was.is_empty() && !now.is_empty() => {
                align_items(was, now)
            }
            (Kind::Object(was), Kind::Object(now)) if !was.is_empty() && !now.is_empty() => {
                align_members(was, now)
            }
            _ => {
                let inline = slot.inline || self.is_row(old);
                self.render(new, slot.indent, inline, out);
                return;
            }
        };
        let was = old.parts();
        let first_lead = was.first().map_or("", |part| self.old.slice(&part.lead));
        let next_lead = match was.get(1) {
            Some(part) => self.old.slice(&part.lead),
            None if first_lead.contains('\n') => first_lead,
            None => " ",
        };
        let (open, close) = brackets(old);
        out.push(open);
        let last = plan.len().saturating_sub(1);
        for (place, (from, part)) in plan.into_iter().enumerate() {
            let kept = from.and_then(|index| was.get(index));
            let lead = match kept {
                _ if place == 0 => first_lead,
                Some(kept) if from != Some(0) => self.old.slice(&kept.lead),
                _ => next_lead,
            };
            if place > 0 {
                out.push(',');
            }
            out.push_str(lead);
            let mut inner = match lead.rsplit_once('\n') {
                Some((_, indent)) => Slot {
                    indent,
                    inline: false,
                },
                None => Slot {
                    indent: slot.indent,
                    inline: true,
                },
            };
            if let Some(kept) = kept {
                let key = kept.key_span.start..kept.node.span.start;
                out.push_str(self.old.slice(&key));
                self.merge(&kept.node, &part.node, inner, out);
                if place != last && from != was.len().checked_sub(1) {
                    out.push_str(self.old.slice(&kept.tail));
                }
            } else {
                // A new part looks like the last one of its kind beside it.
                inner.inline |= was
                    .iter()
                    .rev()
                    .find(|beside| {
                        !beside.node.parts().is_empty()
                            && brackets(&beside.node) == brackets(&part.node)
                    })
                    .is_some_and(|beside| self.is_row(&beside.node));
                self.render_part(part, inner.indent, inner.inline, out);
            }
        }
        out.push_str(was.last().map_or("", |part| self.old.slice(&part.tail)));
        out.push(close);
    }

    fn render_part(&self, part: &Part, indent: &str, inline: bool, out: &mut String) {
        if !part.key_span.is_empty() {
            out.push_str(self.new.slice(&part.key_span));
            out.push_str(self.style.colon);
        }
        self.render(&part.node, indent, inline, out);
    }

    /// Write a value that the old text does not have. Its numbers and strings stay as they were sent.
    fn render(&self, node: &Node, indent: &str, inline: bool, out: &mut String) {
        if matches!(node.kind, Kind::Scalar) {
            out.push_str(self.new.slice(&node.span));
            return;
        }
        let (open, close) = brackets(node);
        out.push(open);
        let parts = node.parts();
        if inline {
            let pad = if open == '{' && !parts.is_empty() {
                self.style.pad
            } else {
                ""
            };
            out.push_str(pad);
            for (index, part) in parts.iter().enumerate() {
                if index > 0 {
                    out.push_str(self.style.comma);
                }
                self.render_part(part, indent, true, out);
            }
            out.push_str(pad);
        } else if !parts.is_empty() {
            let inner = format!("{indent}{}", self.style.step);
            for (index, part) in parts.iter().enumerate() {
                if index > 0 {
                    out.push(',');
                }
                out.push_str(self.style.newline);
                out.push_str(&inner);
                self.render_part(part, &inner, false, out);
            }
            out.push_str(self.style.newline);
            out.push_str(indent);
        }
        out.push(close);
    }
}

fn brackets(node: &Node) -> (char, char) {
    match node.kind {
        Kind::Object(_) => ('{', '}'),
        Kind::Array(_) | Kind::Scalar => ('[', ']'),
    }
}

/// The parts of the new value in the order to write them, each with the old part that it edits.
type Plan<'a> = Vec<(Option<usize>, &'a Part)>;

/// The members keep their old order, and new ones follow.
fn align_members<'a>(was: &[Part], now: &'a [Part]) -> Plan<'a> {
    let mut left: BTreeMap<&str, &'a Part> =
        now.iter().map(|part| (part.key.as_str(), part)).collect();
    let mut plan: Plan<'a> = Vec::with_capacity(now.len());
    for (index, part) in was.iter().enumerate() {
        if let Some(member) = left.remove(part.key.as_str()) {
            plan.push((Some(index), member));
        }
    }
    plan.extend(
        now.iter()
            .filter(|part| left.contains_key(part.key.as_str()))
            .map(|part| (None, part)),
    );
    plan
}

/// Items that are in both arrays, in the same order, stay as they are. Between two of them, the first
/// new item edits the first old one, and so on.
fn align_items<'a>(was: &[Part], now: &'a [Part]) -> Plan<'a> {
    let same = |(a, b): &(&Part, &Part)| a.node.id == b.node.id;
    let head = was.iter().zip(now).take_while(same).count();
    let most = was.len().min(now.len()) - head;
    let foot = was
        .iter()
        .rev()
        .zip(now.iter().rev())
        .take(most)
        .take_while(same)
        .count();
    let old_ids: Vec<[u8; 32]> = middle(was, head, foot).map(|part| part.node.id).collect();
    let new_ids: Vec<[u8; 32]> = middle(now, head, foot).map(|part| part.node.id).collect();

    // The pairs that stay, and then the end of both arrays as one more.
    let mut anchors: Vec<(usize, usize)> = (0..head).map(|index| (index, index)).collect();
    anchors.extend(
        common_items(&old_ids, &new_ids)
            .into_iter()
            .map(|(old, new)| (old + head, new + head)),
    );
    anchors.extend(
        (0..=foot)
            .rev()
            .map(|left| (was.len() - left, now.len() - left)),
    );

    let mut plan: Plan<'a> = Vec::with_capacity(now.len());
    let (mut old_at, mut new_at) = (0, 0);
    for (old_stop, new_stop) in anchors {
        for (step, part) in now.iter().enumerate().take(new_stop).skip(new_at) {
            let edited = old_at + (step - new_at);
            plan.push(((edited < old_stop).then_some(edited), part));
        }
        if let Some(part) = now.get(new_stop) {
            plan.push((Some(old_stop), part));
        }
        (old_at, new_at) = (old_stop + 1, new_stop + 1);
    }
    plan
}

fn middle(parts: &[Part], head: usize, foot: usize) -> impl Iterator<Item = &Part> {
    parts.iter().take(parts.len() - foot).skip(head)
}

/// The longest run of items that both lists have in the same order, as pairs of indexes.
fn common_items(old: &[[u8; 32]], new: &[[u8; 32]]) -> Vec<(usize, usize)> {
    if old.is_empty() || new.is_empty() || old.len().saturating_mul(new.len()) > MAX_ALIGN_CELLS {
        return Vec::new();
    }
    // `rows[i][j]` is the length of the run in `old[i..]` and `new[j..]`; the last row and column are 0.
    let mut rows: Vec<Vec<u32>> = vec![vec![0; new.len() + 1]];
    for item in old.iter().rev() {
        let below = rows.last().map_or(&[][..], Vec::as_slice);
        let mut row = vec![0; new.len() + 1];
        let mut right = 0;
        for (slot, (other, pair)) in row.iter_mut().zip(new.iter().zip(below.windows(2))).rev() {
            let (down, diagonal) = match pair {
                [down, diagonal] => (*down, *diagonal),
                _ => (0, 0),
            };
            right = if item == other {
                diagonal + 1
            } else {
                down.max(right)
            };
            *slot = right;
        }
        rows.push(row);
    }
    rows.reverse();
    let length = |i: usize, j: usize| rows.get(i).and_then(|row| row.get(j)).copied().unwrap_or(0);
    let (mut i, mut j) = (0, 0);
    let mut pairs = Vec::new();
    while let (Some(a), Some(b)) = (old.get(i), new.get(j)) {
        if a == b {
            pairs.push((i, j));
            i += 1;
            j += 1;
        } else if length(i + 1, j) >= length(i, j + 1) {
            i += 1;
        } else {
            j += 1;
        }
    }
    pairs
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::path::{Path, PathBuf};

    /// `text` as a browser sends it back: the values, with sorted keys and its own numbers.
    fn as_sent(value: &Value) -> String {
        client_canonical_json(value)
    }

    fn parse(text: &str) -> Value {
        serde_json::from_str(text).expect("JSON")
    }

    fn patch(base: &str, edited: &str) -> String {
        patch_json_text(base, edited).expect("patched")
    }

    /// Every JSON file that the pull request service may write.
    fn shipped_files() -> Vec<(PathBuf, String)> {
        fn walk(dir: &Path, out: &mut Vec<(PathBuf, String)>) {
            for entry in std::fs::read_dir(dir).expect("content folder") {
                let path = entry.expect("entry").path();
                if path.is_dir() {
                    walk(&path, out);
                } else if path.extension().is_some_and(|ext| ext == "json") {
                    let text = std::fs::read_to_string(&path).expect("content file");
                    out.push((path, text));
                }
            }
        }
        let crates = Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
        let mut out = Vec::new();
        walk(&crates.join("tacsim/content"), &mut out);
        walk(&crates.join("mush-pixel/looks"), &mut out);
        assert!(out.len() > 100, "found {} content files", out.len());
        out
    }

    /// The JSON pointer of every value that is no array or object.
    fn leaves(value: &Value, at: &str, out: &mut Vec<String>) {
        match value {
            Value::Object(map) => {
                for (key, member) in map {
                    let key = key.replace('~', "~0").replace('/', "~1");
                    leaves(member, &format!("{at}/{key}"), out);
                }
            }
            Value::Array(items) => {
                for (index, item) in items.iter().enumerate() {
                    leaves(item, &format!("{at}/{index}"), out);
                }
            }
            _ => out.push(at.to_owned()),
        }
    }

    fn changed_lines(before: &str, after: &str) -> usize {
        assert_eq!(before.lines().count(), after.lines().count());
        before
            .lines()
            .zip(after.lines())
            .filter(|(a, b)| a != b)
            .count()
    }

    /// 53a, B-045: the studio reads a shipped file and sends it back with one value changed.
    #[test]
    fn one_edit_in_a_shipped_file_changes_one_line_of_it() {
        for (path, base) in shipped_files() {
            let name = path.display();
            let value = parse(&base);
            assert_eq!(patch(&base, &as_sent(&value)), base, "{name}: no edit");

            let mut pointers = Vec::new();
            leaves(&value, "", &mut pointers);
            for pointer in pointers.iter().step_by(pointers.len() / 8 + 1) {
                let mut edited = value.clone();
                let leaf = edited.pointer_mut(pointer).expect("leaf");
                *leaf = match &*leaf {
                    Value::Number(num) => match num.as_i64() {
                        Some(whole) => Value::from(whole ^ 1),
                        None => Value::from(num.as_f64().expect("float") + 0.5),
                    },
                    Value::String(text) => Value::from(format!("{text}, edited")),
                    Value::Bool(flag) => Value::from(!*flag),
                    _ => Value::from(1),
                };
                let sent = as_sent(&edited);
                let patched = patch(&base, &sent);
                assert_eq!(as_sent(&parse(&patched)), sent, "{name}{pointer}");
                assert_eq!(changed_lines(&base, &patched), 1, "{name}{pointer}");
            }
        }
    }

    /// Whole-number floats keep their point, and nothing but the price moves.
    #[test]
    fn one_price_in_the_lane_pack_changes_one_line() {
        let (_, base) = shipped_files()
            .into_iter()
            .find(|(path, _)| path.ends_with("lane/ceres_phobos.json"))
            .expect("the lane pack");
        assert!(base.contains("-10.0"));
        let mut value = parse(&base);
        let mut pointers = Vec::new();
        leaves(&value, "", &mut pointers);
        let price = pointers
            .iter()
            .find(|at| at.contains("price") && value.pointer(at).is_some_and(Value::is_u64))
            .expect("a price");
        *value.pointer_mut(price).expect("price") = Value::from(987_654_321);
        assert_eq!(changed_lines(&base, &patch(&base, &as_sent(&value))), 1);
    }

    #[test]
    fn new_parts_take_the_layout_around_them() {
        let base = "{\r\n    \"z\": 1.50,\r\n    \"rows\": [\r\n        { \"id\": \"a\", \"at\": [1, 2] },\r\n        { \"id\": \"b\", \"at\": [3.0, 4] },\r\n        { \"id\": \"c\", \"at\": [] }\r\n    ],\r\n    \"none\": []\r\n}";
        let edited = r#"{"added":{"deep":[1]},"none":[7],"rows":[{"at":[1,2],"id":"a"},{"at":[9,9],"id":"new"},{"at":[3,4],"id":"b"},{"at":[5],"id":"c","s":""}],"z":1.5}"#;
        assert_eq!(
            patch(base, edited),
            "{\r\n    \"z\": 1.50,\r\n    \"rows\": [\r\n        { \"id\": \"a\", \"at\": [1, 2] },\r\n        { \"at\": [9, 9], \"id\": \"new\" },\r\n        { \"id\": \"b\", \"at\": [3.0, 4] },\r\n        { \"id\": \"c\", \"at\": [5], \"s\": \"\" }\r\n    ],\r\n    \"none\": [\r\n        7\r\n    ],\r\n    \"added\": {\r\n        \"deep\": [\r\n            1\r\n        ]\r\n    }\r\n}"
        );
    }

    #[test]
    fn a_removed_part_takes_only_its_own_lines() {
        let base = "{\n  \"a\": 1,\n  \"list\": [\n    \"x\",\n    \"y\",\n    \"z\"\n  ],\n  \"b\": 2\n}\n";
        assert_eq!(
            patch(base, r#"{"b":2,"list":["x","z"]}"#),
            "{\n  \"list\": [\n    \"x\",\n    \"z\"\n  ],\n  \"b\": 2\n}\n"
        );
        assert_eq!(
            patch(base, r#"{"a":1,"b":2,"list":[]}"#),
            "{\n  \"a\": 1,\n  \"list\": [],\n  \"b\": 2\n}\n"
        );
    }

    /// Any two values, in any two layouts: the answer reads as the second one.
    #[test]
    fn every_pair_of_small_documents_patches_to_the_edited_value() {
        let texts = [
            "{}",
            "{ }",
            r#"{"a":1}"#,
            "{\n\t\"a\": 1.0,\n\t\"b\": [1, 2, 3]\n}\n",
            r#"{"b":[3,2,1],"a":{"a":null}}"#,
            "{ \"b\": [ ], \"a\": { \"a\": \"\\u0041\\\"]\" } }",
            r#"{"b":[[1],[2],{"c":[1]}],"d":true}"#,
            r#"{"b":[{"c":[1,2]},[2],[1]],"":-0.0}"#,
            r#"{"b":[1,5,2,6,3,7,7],"a":1e-7}"#,
            "[1]",
            "\"a\"",
        ];
        for base in texts {
            for edited in texts {
                let patched = patch_json_text(base, edited);
                let patched = patched.unwrap_or_else(|| panic!("{base} to {edited}"));
                assert_eq!(
                    as_sent(&parse(&patched)),
                    as_sent(&parse(edited)),
                    "{base} to {edited}"
                );
            }
        }
    }

    #[test]
    fn a_text_with_a_key_named_twice_is_not_patched() {
        assert_eq!(patch_json_text(r#"{"a":1,"a":2}"#, r#"{"a":3}"#), None);
        assert_eq!(patch_json_text("{", r#"{"a":3}"#), None);
    }

    #[test]
    fn replaces_one_string_in_place() {
        let text = "{ \"digest\": \"old\", \"manifest\": { \"digest\": \"old\" } }";
        assert_eq!(
            replace_json_string(text, &["manifest", "digest"], "new").as_deref(),
            Some("{ \"digest\": \"old\", \"manifest\": { \"digest\": \"new\" } }")
        );
        assert_eq!(replace_json_string(text, &["manifest"], "new"), None);
    }
}
