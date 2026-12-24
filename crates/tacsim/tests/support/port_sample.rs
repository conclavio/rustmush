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
