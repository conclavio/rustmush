//! **How a sample of a port feed is held to the server** (doc 53a, B-557): the one rule that
//! `domain_world`'s story and the feeds' own tests share, so that every file in
//! `web/src/lib/fixtures/port/` is compared and rewritten alike.

use serde_json::{Value, json};

/// The fields whose word is one of a closed set, which a client compares: a new word there is a change of the
/// feed.
const WORDS: [&str; 6] = ["berth_state", "kind", "phase", "side", "state", "status"];

/// The kinds of the values in a frame: every key, and of a list each kind of row once, so that the
/// numbers, the names and how many rows there are do not count. The words of [`WORDS`] do.
fn shape(v: &Value) -> Value {
    match v {
        Value::Object(fields) => fields
            .iter()
            .map(|(k, v)| match v {
                Value::String(_) if WORDS.contains(&k.as_str()) => (k.clone(), v.clone()),
                _ => (k.clone(), shape(v)),
            })
            .collect(),
        Value::Array(items) => {
            let mut kinds: Vec<Value> = items.iter().map(shape).collect();
            kinds.sort_by_key(Value::to_string);
            kinds.dedup();
            Value::Array(kinds)
        }
        Value::Null => json!("null"),
        Value::Bool(_) => json!("bool"),
        // A client that reads a whole number refuses `1.5`.
        Value::Number(n) if n.is_f64() => json!("decimal"),
        Value::Number(_) => json!("integer"),
        Value::String(_) => json!("string"),
    }
}

/// The sentences of a frame that hold a word which only the server knows: the id of a good, of a room
/// or of a lot, the code of a cause, a number of the IC clock, or an amount without its currency. `typed_text` and `refused_text` are left out:
/// they hold what a player types. With `bare`, the currency of the world has no sign.
fn raw_words(v: &Value, goods: &[String], bare: bool, found: &mut Vec<String>) {
    let is_raw = |key: &str, text: &str| {
        let bare_amount = !bare && key != "text" && text.parse::<i64>().is_ok();
        let mut words =
            text.split(|c: char| !(c.is_ascii_alphanumeric() || matches!(c, '_' | '.' | '#')));
        bare_amount
            || ["neighborhood.", "tacsim.", "industry.", "lot#", "RealUtc"]
                .iter()
                .any(|raw| text.contains(raw))
            || text
                .split("IC ")
                .skip(1)
                .any(|rest| rest.starts_with(|c: char| c.is_ascii_digit()))
            || words.any(|word| {
                let word = word.trim_end_matches('.');
                goods.iter().any(|good| good == word)
                    || ["operator.", "billing.", "relay."]
                        .iter()
                        .any(|raw| word.starts_with(raw))
            })
    };
    match v {
        Value::Object(fields) => {
            for (key, v) in fields {
                match v {
                    Value::String(text)
                        if (key == "text" || key.ends_with("_text"))
                            && !matches!(key.as_str(), "typed_text" | "refused_text")
                            && is_raw(key, text) =>
                    {
                        found.push(format!("{key}: {text}"));
                    }
                    _ => raw_words(v, goods, bare, found),
                }
            }
        }
        Value::Array(items) => {
            for v in items {
                raw_words(v, goods, bare, found);
            }
        }
        _ => {}
    }
}

/// The ids of the goods that no sentence has as a word of its own: `carbon_ore`, not `metals`.
fn ids_of_goods() -> Result<Vec<String>, String> {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../tacsim/content/market/goods.json");
    let text = std::fs::read_to_string(path).map_err(|e| format!("the goods: {e}"))?;
    let table: Value = serde_json::from_str(&text).map_err(|e| format!("the goods: {e}"))?;
    let goods = table["goods"].as_array().ok_or("a list of goods")?;
    let ids = goods.iter().filter_map(|good| good["id"].as_str());
    Ok(ids
        .filter(|id| id.contains('_'))
        .map(str::to_owned)
        .collect())
}

/// Hold `web/src/lib/fixtures/port/{name}` to `frame`, or write it under `TACSIM_BLESS=1`. A key at
/// one of `shown` must have something in it: a null or an empty list there shows a client nothing.
pub(crate) fn hold_sample(name: &str, frame: &Value, shown: &[&str]) -> Result<(), String> {
    for at in shown {
        let there = match frame.pointer(at) {
            None | Some(Value::Null) => false,
            Some(Value::Array(items)) => !items.is_empty(),
            Some(_) => true,
        };
        if !there {
            return Err(format!("{name} shows nothing at {at}: {frame}"));
        }
    }
    let mut raw = Vec::new();
    // The gold of the campaigns' own rig has no sign.
    raw_words(frame, &ids_of_goods()?, name == "campaign.json", &mut raw);
    if !raw.is_empty() {
        return Err(format!("{name} says to a player: {}", raw.join("; ")));
    }
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../web/src/lib/fixtures/port")
        .join(name);
    if std::env::var_os("TACSIM_BLESS").is_some() {
        let text = serde_json::to_string_pretty(frame).map_err(|e| e.to_string())?;
        std::fs::write(&path, format!("{text}\n")).map_err(|e| format!("{name}: {e}"))?;
    }
    let text = std::fs::read_to_string(&path).map_err(|e| format!("{name}: {e}"))?;
    let sample: Value = serde_json::from_str(&text).map_err(|e| format!("{name}: {e}"))?;
    if shape(&sample) != shape(frame) {
        return Err(format!(
            "{name} no longer has the shape of the live frame: rerun with TACSIM_BLESS=1 and fix \
             its clients"
        ));
    }
    Ok(())
}
