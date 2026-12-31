//! **The studio's mind scripts think in the engine** (53a: B-192). Check only proves that a script
//! parses, so each starter template and each doctrine of the New Wizard is run here on a field with a
//! hostile in sight, from its first think with the power off to its first shots.
//!
//! `tests/support/studio_presets/starter_minds.json` holds the starter templates (written by the web
//! test `studio-preset-goldens.test.ts`), and `tests/support/studio_wizards/mind.json` the wizard's
//! doctrines.

use std::collections::BTreeSet;
use std::path::PathBuf;
use std::sync::Arc;

use serde_json::Value;
use tacsim::arena::core::{ClassTable, CoreClass};
use tacsim::arena::intents::IntentKind;
use tacsim::arena::mind::{MindRunner, ThinkJob};
use tacsim::arena::perception::FrameNotice;
use tacsim::arena::profile_rules::BoundProgram;
use tacsim::arena::profile_runtime::ProfileToken;
use tacsim::arena::runtime_card::{
    CardCatalog, CardDefinition, ProfileDefinition, ProfileKey, RuntimeCard,
};
use tacsim::arena::schema::validate_envelope;
use tacsim::arena::state::{Channel, Controller};
use tacsim::config::ArenaConfig;
use tacsim::minds::RhaiRunner;

use super::minds_rhai::{Kept, RED, RED2, Recorded, Rig, digest, the_j_field};

/// How long the field runs: the start of power, the first sight of the hostile and some fighting.
const UNTIL_MS: i64 = 12_000;

fn support(file: &str) -> Value {
    let path = PathBuf::from(env!("CARGO_MANIFEST_DIR"))
        .join("tests/support")
        .join(file);
    let text = std::fs::read_to_string(&path)
        .unwrap_or_else(|error| panic!("{}: {error}", path.display()));
    serde_json::from_str(&text).unwrap_or_else(|error| panic!("{file}: {error}"))
}

fn runner(what: &str, source: &str) -> Arc<RhaiRunner> {
    Arc::new(
        RhaiRunner::new(&ArenaConfig::default(), source, digest(source))
            .unwrap_or_else(|error| panic!("{what}: {error}")),
    )
}

/// Fly both of the field's minds with `inner` and keep every think.
fn flown(inner: Option<Arc<dyn MindRunner>>) -> Vec<Kept> {
    let mut arena = the_j_field(Controller::Mind);
    let kept = Recorded::on(inner.unwrap_or_else(|| Arc::clone(&arena.mind_runner)));
    arena.mind_runner = kept.clone();
    let mut rig = Rig::new(arena);
    rig.to(UNTIL_MS);
    kept.kept()
}

#[test]
fn every_starter_template_flies_a_hull() {
    let golden = support("studio_presets/starter_minds.json");
    let minds = golden["minds"].as_array().expect("minds");
    assert_eq!(minds.len(), 6);
    for mind in minds {
        let kind = mind["kind"].as_str().expect("a kind");
        let source = mind["source"].as_str().expect("a source");
        let ground = ["flanker", "heavy_anchor", "brawler_kiter"].contains(&kind);
        let kept = flown(Some(runner(kind, source)));
        let mut said = BTreeSet::new();
        for think in &kept {
            assert_eq!(think.result.fault, None, "{kind}: {:?}", think.result.trace);
            for notice in &think.view.notices {
                assert!(
                    !ground || !matches!(notice, FrameNotice::Refused { .. }),
                    "{kind}: {notice:?}"
                );
            }
            if think.unit == RED {
                said.extend(think.result.intents.iter().map(IntentKind::as_str));
            }
        }
        // The space templates never start a ground hull's power, so they only have to run.
        if ground {
            for verb in ["startup", "lock", "fire"] {
                assert!(said.contains(verb), "{kind} never says {verb}: {said:?}");
            }
        }
    }
}

/// The card, program and class of one profile of a doctrine's envelope.
fn card(envelope: &Value, profile: &str) -> (RuntimeCard, BoundProgram, CoreClass) {
    let class = match envelope["declared_class"].as_str() {
        Some("I") => CoreClass::I,
        Some("II") => CoreClass::II,
        Some("III") => CoreClass::III,
        other => panic!("a class: {other:?}"),
    };
    let checked = validate_envelope(
        &envelope["schema"],
        &envelope["presets"],
        &envelope["profiles"],
        &envelope["rules"],
        class,
    )
    .expect("a valid envelope");
    let definition = CardDefinition {
        schema: checked.schema,
        declared_class: class,
        profiles: checked
            .profiles
            .into_iter()
            .map(|(name, values)| ProfileDefinition {
                name,
                values,
                rules: Vec::new(),
            })
            .collect(),
    };
    let index = definition
        .profiles
        .iter()
        .position(|row| row.name == profile)
        .expect("the profile");
    let mut catalog = CardCatalog::default();
    let definition = catalog.admit(definition).expect("an admissible card");
    let card = catalog
        .resolve(ProfileKey {
            definition,
            index: u8::try_from(index).expect("few profiles"),
        })
        .expect("the card");
    let program = BoundProgram::bind(
        &[],
        &[],
        &[Channel::Helm, Channel::Sensors, Channel::Fire],
        &ClassTable::STOCK.row(class),
        100,
    )
    .expect("no rules");
    (card, program, class)
}

/// The doctrines read cards of their own, which the field's hulls do not carry. So the stock mind
/// flies the field, and each doctrine thinks on the same views with its own card, keeping its memory.
#[test]
fn every_wizard_doctrine_thinks_with_each_of_its_profiles() {
    let field = flown(None);
    let golden = support("studio_wizards/mind.json");
    let cases = golden["cases"].as_array().expect("cases");
    assert_eq!(cases.len(), 3);
    for case in cases {
        let files = case["files"].as_array().expect("files");
        let source = files
            .iter()
            .find_map(|file| file["source"].as_str())
            .expect("a script");
        let envelope = files
            .iter()
            .map(|file| &file["doc"])
            .find(|doc| doc["schema"].is_object())
            .expect("an envelope");
        for profile in envelope["profiles"].as_object().expect("profiles").keys() {
            let what = format!("{} {profile}", case["name"]);
            let runner = runner(&what, source);
            let (card, program, class) = card(envelope, profile);
            let row = ClassTable::STOCK.row(class);
            for unit in [RED, RED2] {
                let mut memory = Vec::new();
                let mut said = BTreeSet::new();
                for frame in field.iter().filter(|frame| frame.unit == unit) {
                    let result = runner.think(&ThinkJob {
                        memory: &memory,
                        profile: &row,
                        card: &card,
                        program: &program,
                        profile_token: ProfileToken {
                            unit,
                            generation: 1,
                            key: card.key(),
                        },
                        ..frame.job()
                    });
                    assert_eq!(result.fault, None, "{what}: {:?}", result.trace);
                    said.extend(result.intents.iter().map(IntentKind::as_str));
                    memory = result.memory;
                }
                // The other hull carries no gun, so it picks no target.
                for (verb, says) in [
                    ("startup", true),
                    ("drive", true),
                    ("lock", unit == RED),
                    ("fire", unit == RED),
                ] {
                    assert_eq!(said.contains(verb), says, "{what} {verb}: {said:?}");
                }
            }
        }
    }
}
