//! **The unit design registry** (doc 31 cut UD.3, D-31-9): a design published
//! over the `unit_design` invoke is a registry row; the same version is never
//! published twice; `@design` lists, shows and withdraws; and a restart that
//! hands the rows' packs in beside `[tacsim].pack_paths`
//! (`tacsim::design::design_sources`, what the host does) loads the design into
//! the catalogue the boot freezes.

use std::collections::{BTreeMap, HashMap};

use mush_core::engine::{Effects, Inbound};
use mush_core::{Audience, GOD, ModuleBootData, ModuleWrite, Outbox};
use mush_proto::{
    ContentStudioRequest, ContentStudioResponse, InvokeRequest, InvokeResult, OutputEvent,
    UnitDesignRequest, UnitDesignResponse,
};
use mush_testkit::{TestWorld, text_of};
use serde_json::Value;
use smol_str::SmolStr;
use tacsim::{TacsimConfig, TacsimRuleset, TacsimStore};

const CONN: u64 = 931;
const ID: &str = "tacsim.unit.design.laser_tank";

fn boot(cfg: TacsimConfig) -> TestWorld {
    let mut tw = TestWorld::with_modules(vec![Box::new(TacsimRuleset::with_config(cfg))]);
    let mut out = Outbox::new();
    tw.engine_mut().step(
        Inbound::ConnUp {
            conn: CONN,
            actor: GOD,
            caps_structured: true,
            from_linkdead: false,
        },
        &mut out,
        &mut Effects::new(),
    );
    tw
}

fn enabled() -> TacsimConfig {
    TacsimConfig {
        enabled: true,
        ..TacsimConfig::default()
    }
}

/// The shipped laser tank's rules and look, for a design to start from.
fn laser() -> (Value, Value) {
    let pack: Value =
        serde_json::from_str(include_str!("../../content/units/line_tank_laser.json"))
            .expect("JSON");
    let rules = pack["entries"]["tacsim.unit.line_tank_laser"]["def"].clone();
    let mut look: Value =
        serde_json::from_str(include_str!("../../../mush-pixel/looks/tracked_tank.json"))
            .expect("JSON");
    look["units"] = serde_json::json!([ID]);
    (rules, look)
}

fn invoke(tw: &mut TestWorld, request: InvokeRequest) -> InvokeResult {
    let mut out = Outbox::new();
    tw.engine_mut().step(
        Inbound::Invoke {
            conn: CONN,
            actor: GOD,
            id: 77,
            request,
        },
        &mut out,
        &mut Effects::new(),
    );
    out.take()
        .into_iter()
        .find_map(|(_, event)| match event {
            OutputEvent::InvokeResult { id: 77, result } => Some(result),
            _ => None,
        })
        .expect("the studio is answered")
}

fn publish_design(
    tw: &mut TestWorld,
    id: &str,
    version: u32,
    (rules, look): (Value, Value),
) -> UnitDesignResponse {
    let request = UnitDesignRequest::Publish {
        id: id.into(),
        version,
        rules,
        look,
    };
    match invoke(tw, InvokeRequest::UnitDesign(request)) {
        InvokeResult::UnitDesign(response) => response,
        other => panic!("{other:?}"),
    }
}

fn publish(tw: &mut TestWorld, version: u32) -> UnitDesignResponse {
    publish_design(tw, ID, version, laser())
}

/// The refusals and the signed file of the Content Studio's Check & Sign.
fn sign(tw: &mut TestWorld, file: &Value) -> (Vec<String>, Option<Value>) {
    let request = ContentStudioRequest::Check {
        id: file["manifest"]["id"].as_str().expect("an id").to_string(),
        content: file.clone(),
        live_check: true,
    };
    match invoke(tw, InvokeRequest::ContentStudio(request)) {
        InvokeResult::ContentStudio(ContentStudioResponse::Checked { refusals, pack, .. }) => {
            (refusals, pack)
        }
        other => panic!("{other:?}"),
    }
}

fn texts(events: &[(Audience, OutputEvent)]) -> String {
    events
        .iter()
        .map(|(_, e)| text_of(e))
        .collect::<Vec<_>>()
        .join("\n")
}

fn snap(tw: &TestWorld) -> &TacsimStore {
    tw.world()
        .module_state::<TacsimStore>()
        .expect("the tacsim slot")
}

/// Every TacSim document written since the world was built.
fn rows(tw: &mut TestWorld) -> Vec<(SmolStr, Value)> {
    let mut kv: BTreeMap<SmolStr, Value> = BTreeMap::new();
    for op in tw.take_module_ops() {
        if op.ns != tacsim::NS {
            continue;
        }
        match op.op {
            ModuleWrite::JsonSet { key, value } => {
                kv.insert(key, value);
            }
            ModuleWrite::Del { key } => {
                kv.remove(&key);
            }
            ModuleWrite::StreamAppend { .. } => {}
        }
    }
    kv.into_iter().collect()
}

#[test]
fn ud3_a_published_design_is_kept_never_republished_and_loads_after_a_restart() {
    let mut tw = boot(enabled());
    match publish(&mut tw, 1) {
        UnitDesignResponse::Published { refusals, .. } => {
            assert_eq!(refusals, Vec::<String>::new());
        }
        other => panic!("not published: {other:?}"),
    }
    assert_eq!(snap(&tw).designs().count(), 1);
    match publish(&mut tw, 1) {
        UnitDesignResponse::Published { refusals, .. } => {
            assert!(
                refusals[0].contains("already published"),
                "a version never changes: {refusals:?}"
            );
        }
        other => panic!("{other:?}"),
    }
    let listed = texts(&tw.run(GOD, "@design/list"));
    assert!(listed.contains(&format!("{ID}@1")), "{listed}");
    let shown = texts(&tw.run(GOD, &format!("@design/show {ID}")));
    assert!(shown.contains("tacsim.pack.design.laser_tank"), "{shown}");
    assert!(
        shown.contains(&format!(
            "tacsim.pack.laser_mk1@{}",
            crate::support::version_of(tacsim::definitions::content::LASER_MK1_JSON)
        )),
        "its requires: {shown}"
    );

    // The restart: the host reads the rows and hands their packs in.
    let docs = rows(&mut tw);
    let plain: Vec<(String, Value)> = docs
        .iter()
        .map(|(k, v)| (k.to_string(), v.clone()))
        .collect();
    let sources = tacsim::design::design_sources(&plain);
    assert_eq!(sources.len(), 1);
    let cfg = TacsimConfig {
        packs: sources,
        ..enabled()
    };
    // Doc 31 cut UD.3b: the tactics module's catalogue over the same packs
    // (what the host composes `@unit/create` with) holds the design; the
    // shipped-only one does not.
    assert!(
        tacsim::composition::tactics_catalog_with(&cfg)
            .get(ID)
            .is_some()
    );
    assert!(tacsim::composition::tactics_catalog().get(ID).is_none());
    let boot_data: HashMap<SmolStr, ModuleBootData> = HashMap::from([(
        SmolStr::new(tacsim::NS),
        ModuleBootData {
            kv: docs,
            ..Default::default()
        },
    )]);
    let mut tw = tw
        .reboot_into(vec![Box::new(TacsimRuleset::with_config(cfg))], boot_data)
        .expect("the restart loads the design");
    assert!(
        snap(&tw)
            .definitions()
            .specs
            .keys()
            .any(|id| id.as_str() == ID),
        "the design is in the catalog the boot froze"
    );
    assert_eq!(snap(&tw).designs().count(), 1, "the registry row hydrated");
    // Doc 31 cut UD.3b (D-31-16): the looks feed answers the design's look and
    // nothing for a type that is not a design.
    let frame = tacsim::design::looks_frame(
        Some(snap(&tw)),
        &serde_json::json!({ "types": [ID, "tacsim.unit.line_tank"] }),
    );
    assert_eq!(frame["looks"][ID]["units"][0], ID);
    assert!(frame["looks"].get("tacsim.unit.line_tank").is_none());
    assert!(!snap(&tw).design_withdrawn(ID));

    // Withdrawn: still loaded, no longer offered.
    let withdrawn = texts(&tw.run(GOD, &format!("@design/withdraw {ID}")));
    assert!(withdrawn.contains("Withdrawn"), "{withdrawn}");
    assert!(snap(&tw).design_withdrawn(ID));
    assert!(
        snap(&tw)
            .definitions()
            .specs
            .keys()
            .any(|id| id.as_str() == ID)
    );
}

/// Doc 31 D-31-8: once the file of a published design ships, a boot has two copies of that version, and they
/// must be one text. The web starts a design from a shipped file and keeps its `requires`.
#[test]
fn cs10a_the_studio_signs_a_design_as_the_registry_keeps_it() {
    let mut tw = boot(enabled());
    let shipped: Value = serde_json::from_str(include_str!("../../content/units/line_tank.json"))
        .expect("the shipped tank");
    let id = "tacsim.unit.design.probe";
    let mut file = serde_json::json!({
        "manifest": shipped["manifest"],
        "entries": { id: shipped["entries"]["tacsim.unit.line_tank"] },
    });
    file["manifest"]["id"] = "tacsim.pack.design.probe".into();
    let cannon = |file: &mut Value, part: &str, version: u32| {
        file["manifest"]["version"] = version.into();
        let parts = file["entries"][id]["def"]["components"]
            .as_array_mut()
            .expect("components");
        let cannon = parts
            .iter_mut()
            .find(|part| part["id"] == "cannon")
            .expect("the cannon");
        cannon["role"]["weapon"] = part.into();
    };
    // As the tank ships, and with its cannon changed for a gun of another pack.
    for (version, part) in [
        (1, "tacsim.weapon.cannon_105"),
        (2, "tacsim.weapon.autocannon_30"),
    ] {
        cannon(&mut file, part, version);
        let (refusals, signed) = sign(&mut tw, &file);
        assert_eq!(refusals, Vec::<String>::new());
        let rules = file["entries"][id]["def"].clone();
        let mut look = laser().1;
        look["units"] = serde_json::json!([id]);
        match publish_design(&mut tw, id, version, (rules, look)) {
            UnitDesignResponse::Published { refusals, .. } => {
                assert_eq!(refusals, Vec::<String>::new());
            }
            other => panic!("{other:?}"),
        }
        let kept = snap(&tw)
            .designs()
            .find(|design| design.version == version)
            .expect("the registry's copy");
        let signed = signed.expect("a signed file");
        // The digest is in the manifest, and covers all of the pack.
        assert_eq!(signed["manifest"], kept.pack["manifest"]);
    }

    // An edit after that is another text of version 2.
    cannon(&mut file, "tacsim.weapon.cannon_105", 2);
    let (refusals, _) = sign(&mut tw, &file);
    assert!(
        refusals
            .iter()
            .any(|line| line.contains("raise the design's version")),
        "{refusals:?}"
    );
    cannon(&mut file, "tacsim.weapon.cannon_105", 3);
    assert_eq!(sign(&mut tw, &file).0, Vec::<String>::new());
}

/// R1-09-05: a client drops a look that it cannot read, so the registry takes only one that draws the unit.
#[test]
fn a_design_is_published_only_with_a_look_that_draws_it() {
    let mut tw = boot(enabled());
    let (rules, look) = laser();
    let with = |key: &str, value: Value| {
        let mut look = look.clone();
        look[key] = value;
        look
    };
    for (look, reason) in [
        (serde_json::json!({}), "look"),
        (with("no_such_key", 1.into()), "no_such_key"),
        (with("model", "no_such_model".into()), "unknown baked model"),
        (
            with("units", serde_json::json!(["tacsim.unit.line_tank"])),
            "and not tacsim.unit.design.laser_tank",
        ),
    ] {
        match publish_design(&mut tw, ID, 1, (rules.clone(), look)) {
            UnitDesignResponse::Published { refusals, .. } => assert!(
                refusals.len() == 1 && refusals[0].contains(reason),
                "{reason}: {refusals:?}"
            ),
            other => panic!("{other:?}"),
        }
        assert_eq!(snap(&tw).designs().count(), 0, "{reason}");
    }
}

#[test]
fn ud3_a_published_design_takes_the_design_namespace() {
    let mut tw = boot(enabled());
    let (rules, look) = laser();
    let mut out = Outbox::new();
    tw.engine_mut().step(
        Inbound::Invoke {
            conn: CONN,
            actor: GOD,
            id: 78,
            request: InvokeRequest::UnitDesign(UnitDesignRequest::Publish {
                id: "tacsim.unit.laser_tank_mk2".into(),
                version: 1,
                rules,
                look,
            }),
        },
        &mut out,
        &mut Effects::new(),
    );
    let refused = out.take().into_iter().any(|(_, e)| {
        matches!(e, OutputEvent::InvokeResult {
            result: InvokeResult::UnitDesign(UnitDesignResponse::Published { refusals, .. }), ..
        } if refusals.iter().any(|r| r.contains("tacsim.unit.design.")))
    });
    assert!(refused, "an id outside the namespace is refused");
    assert_eq!(snap(&tw).designs().count(), 0);
}

#[test]
fn ud3_the_registry_is_staff_only() {
    let mut tw = boot(enabled());
    let player = tw.spawn_player("Rigger");
    let refused = texts(&tw.run(player, "@design/list"));
    assert!(refused.contains("Permission denied."), "{refused}");
}
