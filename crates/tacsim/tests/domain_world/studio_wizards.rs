//! **The studio wizards' output passes the studio's own Check** (doc 53 cut CS.6).
//!
//! `tests/support/studio_wizards/<wizard>.json` holds what each offered wizard writes. The web
//! test `studio-wizard-goldens.test.ts` writes the files, and the Unity twin is held to them. Here
//! each file goes through the same requests that both clients send, on a world with every shipped
//! pack applied: Check with the live check on, and then Publish, which decodes an exit's portal and
//! builds an arena's ground, where Check alone does not.
//!
//! The client's own audits passed most of these files while the server refused them (B-016 to
//! B-023, B-200 and B-201), so a new wizard needs a golden file here before a client offers it.

use std::path::PathBuf;

use mush_core::{Audience, Effects, Flags, Inbound, ObjId, Outbox, Powers};
use mush_economy::EconomyConfig;
use mush_proto::{
    ContentStudioRequest, ContentStudioResponse, InvokeRequest, InvokeResult, OutputEvent,
};
use mush_testkit::TestWorld;
use serde_json::Value;
use tacsim::TacsimConfig;

pub(super) fn golden(path: &std::path::Path) -> Value {
    serde_json::from_str(&std::fs::read_to_string(path).expect("a golden file"))
        .expect("a golden file is JSON")
}

fn support_dir() -> PathBuf {
    PathBuf::from(env!("CARGO_MANIFEST_DIR")).join("tests/support/studio_wizards")
}

/// A world with every shipped pack applied, and a member of staff on it.
pub(super) fn world() -> (TestWorld, ObjId) {
    use tacsim::composition as comp;

    let (mut mods, inventory) = comp::domain_modules_with_economy(
        EconomyConfig::default(),
        mush_atlas::AtlasConfig::default(),
        &tacsim::GameEconomyConfig::default(),
    );
    mods.push(comp::npc_module(comp::npc_agent_adapter()));
    mods.push(comp::tacsim_test_world_module_wired(
        TacsimConfig {
            enabled: true,
            ..TacsimConfig::default()
        },
        true,
        inventory,
    ));
    mods.push(comp::content_module_with(true, true).expect("the content module composes"));
    let mut tw = TestWorld::with_modules(mods);
    let staff = tw.spawn_player("Staff");
    let object = tw.world_mut().get_mut(staff).expect("the player stands");
    object.flags.insert(Flags::WIZARD);
    object.powers.insert(Powers::BUILDER_LLM);
    (tw, staff)
}

/// Send one studio request on the staff member's own connection.
pub(super) fn ask(
    tw: &mut TestWorld,
    staff: ObjId,
    request: ContentStudioRequest,
) -> ContentStudioResponse {
    const CONN: u64 = 9_001;
    let mut out = Outbox::new();
    let mut fx = Effects::new();
    tw.engine_mut().step(
        Inbound::BareUp {
            conn: CONN,
            actor: staff,
        },
        &mut out,
        &mut fx,
    );
    tw.engine_mut().step(
        Inbound::Invoke {
            conn: CONN,
            actor: staff,
            id: 1,
            request: InvokeRequest::ContentStudio(request),
        },
        &mut out,
        &mut fx,
    );
    out.take()
        .into_iter()
        .find_map(|(audience, event)| match (audience, event) {
            (
                Audience::Conn(CONN),
                OutputEvent::InvokeResult {
                    result: InvokeResult::ContentStudio(response),
                    ..
                },
            ) => Some(response),
            (Audience::Conn(CONN), other) => panic!("the studio answered {other:?}"),
            _ => None,
        })
        .expect("the studio answers")
}

/// The content that the client sends for one file of a golden. A file that patches a shipped pack
/// adds to the pack as the studio reads it, as both clients do.
pub(super) fn content(tw: &mut TestWorld, staff: ObjId, file: &Value) -> Value {
    if let Some(doc) = file.get("doc") {
        return doc.clone();
    }
    if let Some(source) = file.get("source") {
        return serde_json::json!({ "source": source });
    }
    let ContentStudioResponse::Document {
        content: mut doc, ..
    } = ask(
        tw,
        staff,
        ContentStudioRequest::Read {
            id: file["id"].as_str().expect("an id").to_owned(),
        },
    )
    else {
        panic!("the wizard patches a pack that the studio cannot read");
    };
    for add in file["adds"].as_array().expect("a doc, a source or adds") {
        let (parent, key) = add["at"]
            .as_str()
            .and_then(|at| at.rsplit_once('/'))
            .expect("a pointer");
        match doc
            .pointer_mut(parent)
            .expect("the shipped pack has the parent")
        {
            Value::Array(rows) => rows.push(add["value"].clone()),
            Value::Object(fields) => {
                fields.insert(key.to_owned(), add["value"].clone());
            }
            other => panic!("{parent} is {other}"),
        }
    }
    doc
}

#[test]
fn every_offered_wizard_passes_check_and_publish() {
    let (mut tw, staff) = world();
    let mut paths: Vec<PathBuf> = std::fs::read_dir(support_dir())
        .expect("the golden files")
        .map(|entry| entry.expect("a golden file").path())
        .collect();
    paths.sort();
    assert_eq!(paths.len(), 10, "twelve wizards, two of them not offered");

    let mut refused: Vec<String> = Vec::new();
    for path in paths {
        let golden = golden(&path);
        let wizard = golden["wizard"].as_str().expect("a wizard");
        for case in golden["cases"].as_array().expect("cases") {
            for file in case["files"].as_array().expect("files") {
                let id = file["id"].as_str().expect("an id").to_owned();
                let what = format!("{wizard} {}: {id}", case["name"]);
                let content = content(&mut tw, staff, file);
                let ContentStudioResponse::Checked { refusals, .. } = ask(
                    &mut tw,
                    staff,
                    ContentStudioRequest::Check {
                        id: id.clone(),
                        content: content.clone(),
                        live_check: true,
                    },
                ) else {
                    panic!("{what}: not a check result");
                };
                refused.extend(refusals.iter().map(|r| format!("{what}: check: {r}")));
                if !refusals.is_empty() {
                    continue;
                }
                let ContentStudioResponse::Published { refusals, .. } = ask(
                    &mut tw,
                    staff,
                    ContentStudioRequest::Publish {
                        id,
                        content,
                        relocate_npcs: Vec::new(),
                    },
                ) else {
                    panic!("{what}: not a publish result");
                };
                refused.extend(refusals.iter().map(|r| format!("{what}: publish: {r}")));
            }
        }
    }
    assert!(refused.is_empty(), "{}", refused.join("\n"));
}

/// What `LaunchRecipe::draft` compares when a doctrine ships, on the text that both clients export:
/// the script as it stands, which has to end in a newline or the export adds one, and the indented
/// envelope with a newline after it. Check passes over a digest whose sibling file it does not hold.
#[test]
fn a_doctrine_pins_the_bytes_of_its_exported_files() {
    let mind = golden(&support_dir().join("mind.json"));
    for case in mind["cases"].as_array().expect("cases") {
        let [script, envelope, manifest] = case["files"].as_array().expect("files").as_slice()
        else {
            panic!("a doctrine is three files");
        };
        let source = script["source"].as_str().expect("a script");
        assert!(source.ends_with('\n'), "{}", case["name"]);
        let envelope = serde_json::to_string_pretty(&envelope["doc"]).expect("an envelope") + "\n";
        let pins = &manifest["doc"];
        assert_eq!(
            pins["source_sha256"],
            mush_roll::source_digest(source).to_hex(),
            "{}",
            case["name"]
        );
        assert_eq!(pins["source_bytes"], source.len(), "{}", case["name"]);
        assert_eq!(
            pins["envelope_sha256"],
            mush_roll::source_digest(&envelope).to_hex(),
            "{}",
            case["name"]
        );
    }
}

/// A manifest pins the files that a pull request writes for its envelope and its script, so all three
/// can also be published live, with the manifest last. An envelope that changes after that needs a new
/// pin.
#[test]
fn a_doctrine_is_published_live_with_its_manifest_last() {
    let mind = golden(&support_dir().join("mind.json"));
    let (mut tw, staff) = world();
    for case in mind["cases"].as_array().expect("cases") {
        let [script, envelope, manifest] = case["files"].as_array().expect("files").as_slice()
        else {
            panic!("a doctrine is three files");
        };
        let mut edited = envelope.clone();
        edited["doc"]["schema"]["sections"][0]["label"] = serde_json::json!("Edited");
        let mut answers = Vec::new();
        for file in [envelope, script, manifest, &edited, manifest] {
            let content = content(&mut tw, staff, file);
            let ContentStudioResponse::Published {
                refusals, summary, ..
            } = ask(
                &mut tw,
                staff,
                ContentStudioRequest::Publish {
                    id: file["id"].as_str().expect("an id").to_owned(),
                    content,
                    relocate_npcs: Vec::new(),
                },
            )
            else {
                panic!("not a publish result");
            };
            if refusals.is_empty() {
                assert!(
                    summary.starts_with("Stored for the next build"),
                    "{summary}"
                );
            }
            answers.push(refusals);
        }
        let stale = answers.pop().expect("the last answer");
        assert_eq!(answers, vec![Vec::<String>::new(); 4], "{}", case["name"]);
        assert!(
            matches!(stale.as_slice(), [one] if one.contains("envelope_sha256")),
            "{stale:?}"
        );
    }
}

/// Check applies nothing, so a new station waits for its region and a cast for its station. The
/// wizard's summary gives the order to publish them in.
#[test]
fn a_station_waits_for_its_published_region() {
    let (mut tw, staff) = world();
    let station = golden(&support_dir().join("station.json"));
    let answers: Vec<Vec<String>> = station["cases"][0]["files"]
        .as_array()
        .expect("files")
        .iter()
        .map(|file| {
            let request = ContentStudioRequest::Check {
                id: file["id"].as_str().expect("an id").to_owned(),
                content: file["doc"].clone(),
                live_check: true,
            };
            let ContentStudioResponse::Checked { refusals, .. } = ask(&mut tw, staff, request)
            else {
                panic!("not a check result");
            };
            refusals
        })
        .collect();
    let [region, station, cast] = answers.as_slice() else {
        panic!("a station is three files");
    };
    assert!(region.is_empty(), "{region:?}");
    // The station checks of `@atlas/pack` also name each reference to the pack that is not there.
    let waits_for = |lines: &[String], pack: &str| {
        lines
            .iter()
            .any(|l| l.contains(&format!("requires {pack}@1")))
            && lines.iter().all(|l| l.contains("vesta_outpost"))
    };
    assert!(waits_for(station, "region.vesta_outpost"), "{station:?}");
    assert!(waits_for(cast, "neighborhood.vesta_outpost"), "{cast:?}");
}
