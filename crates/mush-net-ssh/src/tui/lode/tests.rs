#![cfg(test)]

use serde_json::json;

use super::super::recorded_server::sample;
use super::*;

/// The web reads the same sample. The server's own frame takes its place.
fn frame() -> Value {
    sample("../site/site_map_echoes.json")
}

fn words(rig: &Value) -> Vec<String> {
    let lines = rig_lines(rig);
    lines
        .iter()
        .map(|line| line.to_string().trim().to_owned())
        .collect()
}

#[test]
fn a_rig_shows_its_mix_its_find_and_the_next_core() {
    let mut frame = frame();
    let rig = &mut frame["site"]["rigs"][0];
    assert_eq!(
        words(rig),
        [
            "1 case flight recorder, 2 cases sky silver, 4 t metal ore, 2 cases cobalt bloom and 3 more, about 3012 cr",
            "FLIGHT RECORDER",
            "Lander, 2169.",
            "Both tanks dry. Ahuna in sight. We can see the bright salt from here.",
            "Richer below, if the core holds: 25 in 100 come up crushed.",
            "m: go deeper (25 in 100 crushed)",
        ]
    );
    rig["ask"]["yes"] = Value::Null;
    let last = words(rig).pop().expect("a line");
    assert!(last.starts_with("Richer below"), "{last}");
    assert!(
        words(&json!({ "slot": 1, "contents": [], "hopper_worth_cr": 0, "ask": null })).is_empty()
    );
}

#[test]
fn the_order_to_drill_is_the_next_core_or_the_ore_of_the_quest() {
    let mut frame = frame();
    let order = |frame: &Value, wants| drill_order(Some(frame), 1, wants);
    let next = Some("+tv/1 mine metals at=G71:7 go".to_owned());
    assert_eq!(order(&frame, None), next);
    // The pocket with carbon is not the one under the rig.
    assert_eq!(order(&frame, Some("carbon")), next);
    let readings = frame["site"]["readings"].as_array_mut().expect("readings");
    let mut here = readings[1].clone();
    here["family"] = json!("carbon");
    readings.push(here);
    let carbon = Some("+tv/1 mine carbon go".to_owned());
    assert_eq!(order(&frame, Some("carbon")), carbon);
    frame["site"]["rigs"][0]["ask"] = Value::Null;
    assert_eq!(order(&frame, None).as_deref(), Some("+tv/1 mine go"));
    frame["site"]["echoes"] = Value::Null;
    assert_eq!(order(&frame, Some("carbon")), None);
}

#[test]
fn a_find_is_told_once_and_not_at_login() {
    let status = |find: Value| json!({ "rig": { "tv": 40, "slot": 1, "find": find } });
    let find = |id: &str| json!({ "id": id, "good": "recorder", "title": "FLIGHT RECORDER" });
    let mut news = LodeNews::default();
    assert_eq!(news.status(&status(find("40-7"))), None);
    assert_eq!(news.status(&status(Value::Null)), None);
    let told = Some("Rig 1 brought up a find: FLIGHT RECORDER".to_owned());
    assert_eq!(news.status(&status(find("4711-52"))), told);
    assert_eq!(news.status(&status(find("4711-52"))), None);
    // The map of the site has the same find.
    assert!(news.site(&frame()).is_empty());
}

#[test]
fn a_rare_mineral_is_told_when_it_is_new() {
    let mut news = LodeNews::default();
    let mut told = |good: &str, unit: &str, qty: i64, worth: i64| {
        let row =
            json!({ "good": good, "label": good, "unit": unit, "qty": qty, "worth_cr": worth });
        let rig = json!({ "mark": "TV-01", "slot": 1, "contents": [row], "find": { "id": "1", "good": "recorder" } });
        news.site(&json!({ "site": { "rigs": [rig] } }))
    };
    assert!(told("silver", "case", 1, 200).is_empty());
    assert_eq!(
        told("silver", "case", 3, 600),
        ["Rig 1 brought up 2 cases silver, about 400 cr"]
    );
    assert!(told("silver", "case", 3, 600).is_empty());
    assert!(told("cobalt", "case", 9, 540).is_empty());
    assert!(told("strategic", "t", 4, 3_280).is_empty());
    assert!(told("recorder", "case", 1, 2_000).is_empty());
}

#[test]
fn an_echo_has_the_color_of_its_group() {
    let color = |group: Value, strength: &str| {
        let reading = json!({ "hint": { "group": group, "strength": strength } });
        echo_style(&reading).and_then(|style| style.fg)
    };
    assert_eq!(color(Value::Null, "odd"), Some(Color::Magenta));
    assert_eq!(color(json!("briny"), "faint"), Some(Color::Cyan));
    assert_eq!(color(json!("dark"), "strong"), Some(Color::LightRed));
    assert!(echo_style(&json!({ "grade": "rich" })).is_none());
}

#[test]
fn the_drill_slot_of_the_bar_takes_the_next_core() {
    use super::super::action_bar::{
        ActionBarContext, ActionBarInput, ActionSlotCommand, ContextActionBar,
    };
    let order = |drill| {
        let bar = ContextActionBar::build(&ActionBarInput {
            context: Some(ActionBarContext::SurfaceRig),
            rig_slot: 1,
            drill,
            ..ActionBarInput::default()
        });
        let bar = bar.expect("a bar");
        bar.slot(3).expect("slot 3").command.clone()
    };
    let next = "+tv/1 mine metals at=G71:7 go";
    assert_eq!(
        order(Some(next)),
        ActionSlotCommand::Prefill(next.to_owned())
    );
    let plain = ActionSlotCommand::Prefill("+tv/1 mine go".to_owned());
    assert_eq!(order(None), plain);
}
