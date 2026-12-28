#![cfg(test)]

use serde_json::json;

use super::super::recorded_server::sample;
use super::*;

/// The server's own frame, which its test `the_sample_of_the_echoes_is_the_servers` writes. The web reads it too.
fn frame() -> Value {
    sample("../site/site_map_echoes.json")
}

/// The rows while the key `m` gives `key`.
fn words(rig: &Value, key: &str) -> Vec<String> {
    let lines = rig_lines(rig, Some(key));
    lines
        .iter()
        .map(|line| line.to_string().trim().to_owned())
        .collect()
}

#[test]
fn a_rig_shows_its_mix_its_find_and_the_next_core() {
    let mut frame = frame();
    let rig = &mut frame["site"]["rigs"][0];
    let next = "+tv/1 mine metals at=N241:5 go";
    assert_eq!(
        words(rig, next),
        [
            "1 case sealed crate, 3 t metal ore, 4 cases penny copper, 10 cases star iron and 1 more, about 823 cr",
            "SEALED CRATE",
            "Painted by hand across the lid: HAPPY BIRTHDAY, WHOEVER IS STILL HERE.",
            "Something slides when you tilt it.",
            "About the same below, if the core holds: 82 in 100 come up crushed.",
            "m: go deeper (82 in 100 crushed)",
        ]
    );
    // The key drills with another rig, or for the ore of a quest.
    for other in ["+tv/2 mine go", "+tv/1 mine carbon go"] {
        let last = words(rig, other).pop();
        let said = format!("{next}: go deeper (82 in 100 crushed)");
        assert_eq!(last, Some(said));
    }
    // A last core of 1 t cannot be crushed, and the drill gives no clear sign of it.
    rig["ask"]["sign"] = json!("none");
    let last = words(rig, next).pop();
    let said = "m: go deeper (82 in 100 full cores crushed)";
    assert_eq!(last.as_deref(), Some(said));
    rig["ask"]["yes"] = Value::Null;
    let last = words(rig, next).pop().expect("a line");
    assert!(last.starts_with("About the same below"), "{last}");
    let empty = json!({ "slot": 1, "contents": [], "hopper_worth_cr": 0, "ask": null });
    assert!(words(&empty, next).is_empty());
}

#[test]
fn the_order_to_drill_is_the_next_core_or_the_ore_of_the_quest() {
    let mut frame = frame();
    let order = |frame: &Value, wants| drill_order(Some(frame), 1, wants);
    let next = Some("+tv/1 mine metals at=N241:5 go".to_owned());
    assert_eq!(order(&frame, None), next);
    // The quest wants the very ore that the drill asks about: the order still names the hole and its depth.
    assert_eq!(order(&frame, Some("metals")), next);
    // The pocket with carbon is not the one under the rig.
    assert_eq!(order(&frame, Some("carbon")), next);
    let readings = frame["site"]["readings"].as_array_mut().expect("readings");
    let here = readings.iter().find(|row| row["target"] == "N241");
    let mut here = here.expect("the pocket under the rig").clone();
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
    let mut told = |good: &str, prize: bool, qty: i64, worth: i64| {
        let row = json!({ "good": good, "label": good, "unit": "case", "qty": qty, "worth_cr": worth, "prize": prize });
        let rig = json!({ "mark": "TV-01", "slot": 1, "contents": [row] });
        news.site(&json!({ "site": { "rigs": [rig] } }))
    };
    assert!(told("silver", true, 1, 160).is_empty());
    assert_eq!(
        told("silver", true, 3, 480),
        ["Rig 1 brought up 2 cases silver, about 320 cr"]
    );
    assert!(told("silver", true, 3, 480).is_empty());
    // The server says what is a prize, not the price.
    assert!(told("wire gold", false, 2, 480).is_empty());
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
    let next = "+tv/1 mine metals at=N241:5 go";
    assert_eq!(
        order(Some(next)),
        ActionSlotCommand::Prefill(next.to_owned())
    );
    let plain = ActionSlotCommand::Prefill("+tv/1 mine go".to_owned());
    assert_eq!(order(None), plain);
}
