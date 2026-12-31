//! **What the studio's tools write passes the studio's own Check** (53a: B-187, B-189, B-195 to
//! B-199).
//!
//! `tests/support/studio_presets/<tool>.json` holds what the quick trade leg, the outer bodies
//! editor, the raider and picket presets and the conduct presets make of the shipped files. The web
//! test `studio-preset-goldens.test.ts` writes the files, and the Unity twin is held to them. Here
//! each one goes through Check, with the live check on, and then Publish.

use std::path::PathBuf;

use mush_proto::{ContentStudioRequest, ContentStudioResponse};
use serde_json::Value;

use super::studio_wizards::{ask, content, golden, world};

fn support_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("tests/support/studio_presets")
}

/// Every refusal of Check and Publish for the cases of one tool. A case changes the shipped file, so
/// each tool gets a world of its own and each case is read back from the world as it then stands.
fn refusals(tool: &str) -> Vec<String> {
    let (mut tw, staff) = world();
    let golden = golden(&support_dir().join(format!("{tool}.json")));
    let cases = golden["cases"].as_array().expect("cases");
    assert!(!cases.is_empty(), "{tool} has no case");
    let mut refused = Vec::new();
    for case in cases {
        for file in case["files"].as_array().expect("files") {
            let id = file["id"].as_str().expect("an id").to_owned();
            let what = format!("{tool} {}: {id}", case["name"]);
            let content: Value = content(&mut tw, staff, file);
            let check = ContentStudioRequest::Check {
                id: id.clone(),
                content: content.clone(),
                live_check: true,
            };
            let ContentStudioResponse::Checked { refusals, .. } = ask(&mut tw, staff, check) else {
                panic!("{what}: not a check result");
            };
            if !refusals.is_empty() {
                refused.extend(refusals.iter().map(|r| format!("{what}: check: {r}")));
                continue;
            }
            let publish = ContentStudioRequest::Publish {
                id,
                content,
                relocate_npcs: Vec::new(),
            };
            let ContentStudioResponse::Published { refusals, .. } = ask(&mut tw, staff, publish)
            else {
                panic!("{what}: not a publish result");
            };
            refused.extend(refusals.iter().map(|r| format!("{what}: publish: {r}")));
        }
    }
    refused
}

#[test]
fn a_preset_of_a_component_passes_check_and_publish() {
    assert_eq!(refusals("component_presets"), Vec::<String>::new());
}

#[test]
fn a_quick_trade_leg_passes_check_and_publish() {
    assert_eq!(refusals("trade_leg"), Vec::<String>::new());
}

#[test]
fn a_copied_stamped_or_healed_raider_passes_check_and_publish() {
    assert_eq!(refusals("raiders"), Vec::<String>::new());
}

#[test]
fn an_edited_or_healed_proving_scenario_passes_check_and_publish() {
    assert_eq!(refusals("proving_scenarios"), Vec::<String>::new());
}

#[test]
fn a_picket_course_or_doctrine_passes_check_and_publish() {
    assert_eq!(refusals("picket_cast"), Vec::<String>::new());
}

#[test]
fn a_healed_or_standard_conduct_passes_check_and_publish() {
    assert_eq!(refusals("proving_conduct"), Vec::<String>::new());
}

#[test]
fn a_relay_schedule_passes_check_and_publish() {
    assert_eq!(refusals("relay_service"), Vec::<String>::new());
}

#[test]
fn an_added_stamped_copied_or_edited_outer_body_passes_check_and_publish() {
    assert_eq!(refusals("outer_bodies"), Vec::<String>::new());
}
