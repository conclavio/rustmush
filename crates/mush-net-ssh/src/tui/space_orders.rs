//! **What the player may order on the bridge**, read from the `orders` of `space.cockpit` (doc 53
//! unit CL.8e, Q-53-1). The server answers each row with the check of the command itself, so a key
//! asks for its line here and works nothing out by itself. The rows are described in
//! `docs/interface/08-panel-feeds.md`, "What the reader may order". The web (`spaceOrders.ts`) and
//! Unity (`TacSimSpaceOrders.cs`) hold the same rule, and all three read
//! `web/src/lib/fixtures/space/bridge_orders.json` in their tests.

use serde_json::Value;

use super::port_feeds::Gate;
use super::render::clean;

/// What a key says whose order the frame does not have.
pub const NO_SUCH_ORDER: &str = "There is no such order to give now.";
const UNKNOWN: &str = "The server did not say whether you can.";
/// The rows that stand for one whole line. The plain row of the same command says nothing of them.
const WHOLE_LINES: [&str; 3] = ["+helm/thrust 0", "+tac/lock off", "+helm/tow release"];
/// These only read, so they have no row.
const READS: [&str; 4] = ["+helm/status", "+tac/status", "+mine", "+mine/status"];

/// Whether `line` is an order of the bridge, whose key asks [`space_order`] first.
#[must_use]
pub fn is_space_order(line: &str) -> bool {
    ["+helm/", "+tac/", "+mine/"]
        .iter()
        .any(|family| line.starts_with(family))
}

/// The gate of `line`, one order of the bridge. `frame` is the last `space.cockpit`.
#[must_use]
pub fn space_order(frame: Option<&Value>, line: &str) -> Gate {
    let line = line.split_whitespace().collect::<Vec<_>>().join(" ");
    let (command, rest) = line.split_once(' ').unwrap_or((&line, ""));
    if READS.contains(&command) {
        return Gate::Open;
    }
    let Some((frame, rows)) =
        frame.and_then(|frame| Some((frame, frame.get("orders")?.as_array()?)))
    else {
        return Gate::Shut(UNKNOWN.to_owned());
    };
    // These two have their answer in `bridge`, and so no row.
    let bridge = &frame["bridge"];
    match (command, rest) {
        ("+helm/guidance", "intercept" | "match") if bridge.is_null() => return Gate::NotOffered,
        ("+helm/guidance", "intercept" | "match") => {
            return Gate::of(bridge, &format!("can_{rest}"));
        }
        ("+helm/station", "off") if bridge["assigned"] == true => return Gate::Open,
        ("+helm/station", "off") => return Gate::NotOffered,
        _ => {}
    }
    let named = |order: &str| rows.iter().find(|row| row["order"] == order);
    let word = rest.split(' ').next().unwrap_or_default();
    let row = if command == "+helm/dock" && ["abort", "tape", "DOCK"].contains(&word) {
        named("+helm/dock abort")
    } else if WHOLE_LINES.contains(&line.as_str()) {
        named(&line)
    } else {
        // In a bubble `+helm/approach` and `+helm/dock` take a derelict and nothing else.
        let derelict = || is_derelict(frame, rest).then(|| named(&format!("{command} derelict")));
        named(command).or_else(|| derelict().flatten())
    };
    let Some(row) = row else {
        return Gate::NotOffered;
    };
    match row["can_give"].as_bool() {
        Some(true) => Gate::Open,
        Some(false) => {
            let place = row["refusal"]
                .as_u64()
                .and_then(|at| usize::try_from(at).ok());
            let line = place.and_then(|at| frame["order_refusals"].get(at)?.as_str());
            Gate::Shut(clean(line.unwrap_or("You cannot do this now.")))
        }
        None => Gate::Shut(UNKNOWN.to_owned()),
    }
}

/// Why `line` cannot be given now, in the server's words, or `None` when it can.
#[must_use]
pub fn order_refusal(frame: Option<&Value>, line: &str) -> Option<String> {
    match space_order(frame, line) {
        Gate::Open => None,
        Gate::Shut(why) => Some(why),
        Gate::NotOffered => Some(NO_SUCH_ORDER.to_owned()),
    }
}

fn is_derelict(frame: &Value, id: &str) -> bool {
    let contacts = frame["contacts"].as_array();
    contacts.into_iter().flatten().any(|contact| {
        contact["kind"] == "derelict"
            && contact["id"]
                .as_str()
                .is_some_and(|other| other.eq_ignore_ascii_case(id))
    })
}

/// Frames for the tests of the keys. The server's own rows are in the samples of the web client.
#[cfg(test)]
pub(crate) mod testing {
    use serde_json::{Value, json};

    const ORDERS: [&str; 35] = [
        "+helm/station",
        "+helm/emcon",
        "+helm/decouple",
        "+helm/dock",
        "+helm/heading",
        "+helm/roll",
        "+helm/guidance",
        "+helm/thrust",
        "+helm/thrust 0",
        "+helm/burn",
        "+helm/autopilot",
        "+helm/approach",
        "+helm/resume",
        "+helm/match",
        "+helm/repair",
        "+helm/coolant",
        "+helm/submit",
        "+helm/run",
        "+helm/tow",
        "+helm/tow release",
        "+helm/dock abort",
        "+mine/ping",
        "+mine/stake",
        "+mine/contest",
        "+mine/laser",
        "+mine/drones",
        "+tac/scan",
        "+tac/lock",
        "+tac/lock off",
        "+tac/hail",
        "+tac/beam",
        "+tac/torp",
        "+tac/railgun",
        "+tac/pdc",
        "+tac/decoy",
    ];

    /// `frame` with every order on, but for those that `refused` names with a line.
    pub(crate) fn with_orders(mut frame: Value, refused: &[(&str, &str)]) -> Value {
        let rows =
            ORDERS.iter().map(
                |order| match refused.iter().position(|(off, _)| off == order) {
                    Some(at) => json!({ "order": order, "can_give": false, "refusal": at }),
                    None => json!({ "order": order, "can_give": true }),
                },
            );
        frame["orders"] = rows.collect();
        frame["order_refusals"] = refused.iter().map(|(_, line)| Value::from(*line)).collect();
        frame
    }

    /// `frame` without the rows of `orders`: they make no sense for the player now.
    pub(crate) fn without_orders(frame: Value, orders: &[&str]) -> Value {
        let mut frame = with_orders(frame, &[]);
        if let Some(rows) = frame["orders"].as_array_mut() {
            rows.retain(|row| {
                row["order"]
                    .as_str()
                    .is_none_or(|row| !orders.contains(&row))
            });
        }
        frame
    }

    /// A file of `web/src/lib/fixtures/space`, which the three clients share.
    pub(crate) fn space_sample(name: &str) -> Value {
        let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../../web/src/lib/fixtures/space")
            .join(name);
        let text = std::fs::read_to_string(&path).expect("a sample of the web client");
        serde_json::from_str(&text).expect("the sample is JSON")
    }
}

#[cfg(test)]
mod tests {
    use super::testing::space_sample;
    use super::*;

    /// One table holds which row answers a line, for the three clients.
    #[test]
    fn cl8e_a_line_is_answered_by_the_row_that_the_other_clients_ask() {
        let table = space_sample("bridge_orders.json");
        let cases = table["cases"].as_array().expect("cases");
        assert!(cases.len() > 30);
        for case in cases {
            let name = case["frame"].as_str().expect("a frame");
            let frame = if name.ends_with(".json") {
                space_sample(name)
            } else {
                table["frames"][name].clone()
            };
            let line = case["line"].as_str().expect("a line");
            let gate = space_order(Some(&frame).filter(|frame| !frame.is_null()), line);
            let state = match &gate {
                Gate::Open => "on",
                Gate::Shut(_) => "off",
                Gate::NotOffered => "none",
            };
            assert_eq!(state, case["state"], "{name}: {line}");
            if let (Gate::Shut(why), Some(reason)) = (&gate, case["reason"].as_str()) {
                assert_eq!(why, reason, "{name}: {line}");
            }
            let refusal = order_refusal(Some(&frame), line);
            assert_eq!(refusal.is_none(), state == "on", "a key says why: {line}");
        }
    }
}
