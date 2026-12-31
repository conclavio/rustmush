//! **What the tables of gates share** (doc 53c §3, rule 3). A gate is a `can_` or a `may_` of a feed.
//! Each unit keeps a table of the gates that it asks, with the command behind each: `gate_table.rs`,
//! `bay_gates.rs`, `operations_gates.rs`, `people_gates.rs`, `port_feed_gates_jobs.rs`,
//! `port_feed_gates_finance.rs` and `port_feed_gates_ship.rs`. The rule over them all is
//! `every_gate_of_a_sample_is_in_the_table` in `port_feed_rules.rs`.

// Each binary uses its share of these.
#![allow(dead_code)]

use serde_json::Value;

/// Whether a field of this name is a gate.
pub(crate) fn is_gate(key: &str) -> bool {
    key.starts_with("can_") || key.starts_with("may_")
}

/// How many gates `v` has, whatever they are called and wherever they stand. One that is null is not
/// for the reader.
pub(crate) fn gates_in(v: &Value) -> usize {
    match v {
        Value::Array(items) => items.iter().map(gates_in).sum(),
        Value::Object(fields) => fields
            .iter()
            .map(|(key, v)| usize::from(is_gate(key) && !v.is_null()) + gates_in(v))
            .sum(),
        _ => 0,
    }
}

/// Everything at `path` in `v`, where `*` is each item of a list and `*haul` each whose `kind` is `haul`.
pub(crate) fn at<'a>(v: &'a Value, path: &str) -> Vec<&'a Value> {
    let found = with_around(v, path).into_iter();
    found.filter_map(|around| around.last().copied()).collect()
}

/// [`at`], each with what is around it, the outermost first and itself last.
pub(crate) fn with_around<'a>(v: &'a Value, path: &str) -> Vec<Vec<&'a Value>> {
    let steps = path.split('/').filter(|step| !step.is_empty());
    steps.fold(vec![vec![v]], |found, step| {
        let inner = |around: Vec<&'a Value>| -> Vec<Vec<&'a Value>> {
            let next: Vec<&'a Value> = match around.last() {
                Some(Value::Array(items)) => match step.strip_prefix('*') {
                    Some("") => items.iter().collect(),
                    Some(kind) => items.iter().filter(|item| item["kind"] == kind).collect(),
                    None => Vec::new(),
                },
                Some(Value::Object(fields)) => fields.get(step).into_iter().collect(),
                _ => Vec::new(),
            };
            let with = |v| around.iter().copied().chain([v]).collect();
            next.into_iter().map(with).collect()
        };
        found.into_iter().flat_map(inner).collect()
    })
}

/// The name of the gate of `act` at `path` of a section, which `place` names with its feed. It leaves
/// out the steps of a list, as [`names_in`] does.
pub(crate) fn name_of(place: &str, path: &str, act: &str) -> String {
    let steps = path.split('/');
    let steps = steps.filter(|step| !matches!(*step, "" | "rows") && !step.starts_with('*'));
    let steps: String = steps.map(|step| format!("/{step}")).collect();
    format!("{place}{steps}/can_{act}")
}

/// The names of all gates in `v`, null or not, each after `place`.
pub(crate) fn names_in(v: &Value, place: &str, names: &mut Vec<String>) {
    match v {
        Value::Array(items) => items.iter().for_each(|item| names_in(item, place, names)),
        Value::Object(fields) => {
            for (key, v) in fields {
                if is_gate(key) {
                    names.push(format!("{place}/{key}"));
                } else if key == "rows" {
                    names_in(v, place, names);
                } else {
                    names_in(v, &format!("{place}/{key}"), names);
                }
            }
        }
        _ => {}
    }
}
