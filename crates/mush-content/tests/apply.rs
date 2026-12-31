//! The I lens on the frame: can any sequence of applies create a second object, lose
//! the latch, or leave the latch describing a world that is not there?

use std::collections::BTreeMap;
use std::sync::Arc;

use mush_content::{
    Appliers, ApplyError, EntryApplier, Latches, Pack, RawEntry, Step, apply, load_pack,
    parse_pack, plan, retire_pack,
};
use mush_core::{CanonicalId, Ctx, ObjId, ObjKind, Outbox, World};
use mush_testkit::boot_world;

fn id(s: &str) -> CanonicalId {
    CanonicalId::new(s).expect("id")
}

/// A stub owner: `thing` entries become Things in Limbo; a def with `"refuse": true`
/// is refused at create; a thing whose def has `"pinned": true` refuses retire.
struct Things;

impl EntryApplier for Things {
    fn kinds(&self) -> Vec<CanonicalId> {
        vec![id("thing")]
    }

    fn phase(&self) -> u8 {
        1
    }

    fn create(
        &self,
        ctx: &mut Ctx<'_>,
        _pack: &Pack,
        id: &CanonicalId,
        entry: &RawEntry,
        _placed: &BTreeMap<CanonicalId, ObjId>,
    ) -> Result<Option<ObjId>, String> {
        if entry
            .def()
            .get("refuse")
            .is_some_and(|v| v == &serde_json::Value::Bool(true))
        {
            return Err(format!("{id} is marked refuse"));
        }
        let name = entry
            .def()
            .get("name")
            .and_then(|v| v.as_str())
            .unwrap_or("thing");
        let obj = ctx
            .w
            .create(ObjKind::Thing, name, mush_core::GOD, Some(mush_core::LIMBO))
            .map_err(|e| e.to_string())?;
        Ok(Some(obj))
    }

    fn retire_check(
        &self,
        ctx: &Ctx<'_>,
        _pack: &CanonicalId,
        id: &CanonicalId,
        existing: Option<ObjId>,
        _placed: &BTreeMap<CanonicalId, ObjId>,
    ) -> Result<(), String> {
        let pinned = existing
            .and_then(|o| ctx.w.get(o))
            .is_some_and(|o| o.name.ends_with("(pinned)"));
        if pinned {
            return Err(format!("{id} is pinned"));
        }
        Ok(())
    }

    fn retire(
        &self,
        ctx: &mut Ctx<'_>,
        _pack: &CanonicalId,
        _id: &CanonicalId,
        existing: Option<ObjId>,
    ) -> Result<(), String> {
        if let Some(o) = existing {
            ctx.w.destroy(o).map_err(|e| e.to_string())?;
        }
        Ok(())
    }
}

fn signed(id_str: &str, version: u32, entries: &str) -> String {
    let draft = format!(
        r#"{{"manifest":{{"id":"{id_str}","version":{version},"kind":"neighborhood","digest":"{}","requires":[]}},"entries":{entries}}}"#,
        "0".repeat(64)
    );
    let digest = parse_pack(&draft)
        .expect("parses")
        .computed_digest()
        .expect("digests");
    draft.replace(&"0".repeat(64), &digest.to_hex())
}

struct Harness {
    world: World,
    registry: mush_core::Registry,
    latches: Latches,
    appliers: Appliers,
}

impl Harness {
    fn new() -> Harness {
        let (world, registry) = boot_world();
        let mut appliers = Appliers::new();
        appliers
            .register("test", Arc::new(Things))
            .expect("registered");
        Harness {
            world,
            registry,
            latches: Latches::new(),
            appliers,
        }
    }

    fn with_ctx<T>(
        &mut self,
        f: impl FnOnce(&mut Ctx<'_>, &mut Latches, &Appliers) -> T,
    ) -> (T, Outbox) {
        let mut out = Outbox::new();
        let result = {
            let mut ctx = Ctx {
                w: &mut self.world,
                actor: mush_core::GOD,
                switches: mush_core::SwitchSet::default(),
                args: mush_core::ParsedArgs::default(),
                out: &mut out,
                reg: &self.registry,
                module: Some(smol_str::SmolStr::new(mush_content::NS)),
                typed_state: mush_core::ModuleActionState::unavailable(),
            };
            f(&mut ctx, &mut self.latches, &self.appliers)
        };
        (result, out)
    }

    fn things(&self) -> usize {
        self.world
            .get(mush_core::LIMBO)
            .map(|l| {
                l.contents
                    .iter()
                    .filter(|o| {
                        self.world
                            .get(**o)
                            .is_some_and(|o| o.kind == ObjKind::Thing)
                    })
                    .count()
            })
            .unwrap_or(0)
    }
}

const TWO: &str = r#"{"thing.a":{"kind":"thing","def":{"name":"A"}},"thing.b":{"kind":"thing","def":{"name":"B"}}}"#;

#[test]
fn an_unowned_first_boot_pack_fails_at_boot_with_its_identity_and_cause() {
    let pack = load_pack(&signed("lot", 1, TWO)).expect("loads");
    let module = mush_content::ContentModule::new().with_boot_packs(vec![pack]);
    let (world, registry) = boot_world();
    let mut engine = mush_core::Engine::with_modules(world, registry, vec![Box::new(module)])
        .expect("content registers");
    let error = engine
        .modules_loaded(
            Default::default(),
            &mut Outbox::new(),
            &mut mush_core::Effects::new(),
        )
        .expect_err("a missing boot pack must not become a later missing room");
    let message = error.to_string();
    assert!(
        message.contains("first-boot pack lot@1 refused"),
        "{message}"
    );
    assert!(
        message.contains("thing"),
        "the unowned kind is named: {message}"
    );
}

#[test]
#[should_panic(expected = "first-boot pack lot@1 stopped")]
fn a_first_boot_entry_anomaly_also_fails_the_test_world_immediately() {
    let mut appliers = Appliers::new();
    appliers.register("test", Arc::new(Things)).expect("owner");
    let pack = load_pack(&signed(
        "lot", 1,
        r#"{"thing.a":{"kind":"thing","def":{"name":"A"}},"thing.b":{"kind":"thing","def":{"refuse":true}}}"#,
    )).expect("loads");
    let module = mush_content::ContentModule::new()
        .with_appliers(appliers)
        .with_boot_packs(vec![pack]);
    let _ = mush_testkit::TestWorld::with_modules(vec![Box::new(module)]);
}

#[test]
fn an_unchanged_pack_applied_twice_creates_nothing_and_plans_nothing() {
    let mut h = Harness::new();
    let pack = load_pack(&signed("lot", 1, TWO)).expect("loads");
    let ((first, report), out) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("applies"));
    assert_eq!(report.created, 2);
    assert_eq!(first.placed().len(), 2);
    assert_eq!(h.things(), 2);
    assert!(
        out.deferred()
            .iter()
            .any(|d| matches!(d, mush_core::Deferred::Persist(op) if op.ns == "content")),
        "the latch was persisted in the same batch"
    );
    let ((second, report), _) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("applies"));
    assert_eq!(
        (
            report.created,
            report.updated,
            report.retired,
            report.unchanged
        ),
        (0, 0, 0, 2)
    );
    assert_eq!(second.placed(), first.placed(), "the same objects");
    assert_eq!(h.things(), 2, "no second object");
    let p = plan(&pack, h.latches.applied(&id("lot"))).expect("plan");
    assert!(p.is_noop());
}

#[test]
fn a_newer_version_with_the_same_entries_is_work_until_the_latch_has_it() {
    let mut h = Harness::new();
    let old = load_pack(&signed("lot", 1, TWO)).expect("loads");
    let ((first, _), _) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &old).expect("applies"));
    let new = load_pack(&signed("lot", 2, TWO)).expect("loads");
    let p = plan(&new, h.latches.applied(&id("lot"))).expect("plan");
    assert!(p.keeps_every_entry() && !p.is_noop());
    assert_eq!((p.latched, p.version), (Some(1), 2));
    let ((second, report), _) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &new).expect("applies"));
    assert_eq!(report.unchanged, 2);
    assert_eq!((second.version(), second.placed()), (2, first.placed()));
    let p = plan(&new, h.latches.applied(&id("lot"))).expect("plan");
    assert!(p.is_noop());
}

#[test]
fn boot_deferral_is_opt_in_and_only_for_older_active_dependencies() {
    // A new seed can wait for an explicit dependency upgrade, but the same
    // policy must not turn missing/newer/corrupt content into a successful boot.
    for (dependency_version, defer, bad_digest, held_seed, expected) in [
        (Some(1), true, false, false, "deferred"),
        (Some(2), true, false, false, "applied"),
        (Some(1), false, false, false, "requires base@2"),
        (Some(3), true, false, false, "requires base@2"),
        (None, true, false, false, "requires base@2"),
        (Some(2), true, true, false, "at digest"),
        (Some(1), true, false, true, "held"),
    ] {
        let mut doc: serde_json::Value =
            serde_json::from_str(&signed("seed", 1, TWO)).expect("wire");
        doc["manifest"]["requires"] = serde_json::json!([{"id": "base", "version": 2}]);
        if bad_digest {
            doc["manifest"]["requires"][0]["digest"] = "f".repeat(64).into();
        }
        let digest = parse_pack(&doc.to_string())
            .expect("draft")
            .computed_digest()
            .expect("digest");
        doc["manifest"]["digest"] = digest.to_hex().into();
        let seed = load_pack(&doc.to_string()).expect("signed seed");
        let mut packs = Vec::new();
        if let Some(version) = dependency_version {
            packs.push(load_pack(&signed("base", version, "{}")).expect("dependency"));
        }
        packs.push(seed);
        let mut appliers = Appliers::new();
        appliers.register("test", Arc::new(Things)).expect("owner");
        let mut module = mush_content::ContentModule::new()
            .with_appliers(appliers)
            .with_boot_packs(packs);
        if defer {
            module = module.wait_for_dependency_upgrades(id("seed"));
        }
        let (world, registry) = boot_world();
        let mut engine = mush_core::Engine::with_modules(world, registry, vec![Box::new(module)])
            .expect("content registers");
        let mut boot = std::collections::HashMap::new();
        if held_seed {
            boot.insert(
                mush_content::NS.into(),
                mush_core::ModuleBootData {
                    kv: vec![("applied:seed".into(), serde_json::json!({"bad": "latch"}))],
                    ..Default::default()
                },
            );
        }
        let result =
            engine.modules_loaded(boot, &mut Outbox::new(), &mut mush_core::Effects::new());
        if matches!(expected, "deferred" | "applied") {
            result.expect(expected);
            let state = engine
                .world
                .module_state::<mush_content::ContentState>()
                .expect("state");
            assert_eq!(
                state.latches.applied(&id("seed")).is_some(),
                expected == "applied"
            );
            assert_eq!(
                state.latches.applied(&id("base")).map(|l| l.version()),
                dependency_version,
                "boot never upgrades the dependency"
            );
            assert_eq!(
                engine
                    .world
                    .iter()
                    .filter(|o| o.kind == ObjKind::Thing)
                    .count(),
                if expected == "applied" { 2 } else { 0 }
            );
        } else {
            let error = result.expect_err(expected).to_string();
            assert!(error.contains(expected), "{error}");
        }
    }
}

#[test]
fn a_new_boot_pack_goes_in_over_a_trial_of_a_pack_that_it_requires() {
    // Staff published base@3 in the studio, and the build ships base@2 and a new pack that pins it.
    let mut h = Harness::new();
    let trial = load_pack(&signed("base", 3, "{}")).expect("the trial");
    let ((latch, _), _) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &trial).expect("applies"));
    let mut seed: serde_json::Value = serde_json::from_str(&signed("seed", 1, TWO)).expect("wire");
    seed["manifest"]["requires"] = serde_json::json!([{"id": "base", "version": 2}]);
    let mut appliers = Appliers::new();
    appliers.register("test", Arc::new(Things)).expect("owner");
    let module = mush_content::ContentModule::new()
        .with_appliers(appliers)
        .with_boot_packs(vec![
            load_pack(&signed("base", 2, "{}")).expect("the shipped base"),
            parse_pack(&seed.to_string()).expect("the new pack"),
        ]);
    let (world, registry) = boot_world();
    let mut engine = mush_core::Engine::with_modules(world, registry, vec![Box::new(module)])
        .expect("content registers");
    let boot = std::collections::HashMap::from([(
        mush_content::NS.into(),
        mush_core::ModuleBootData {
            kv: vec![(
                "applied:base".into(),
                serde_json::to_value(&latch).expect("latch"),
            )],
            ..Default::default()
        },
    )]);
    engine
        .modules_loaded(boot, &mut Outbox::new(), &mut mush_core::Effects::new())
        .expect("the server starts");
    let latches = &engine
        .world
        .module_state::<mush_content::ContentState>()
        .expect("state")
        .latches;
    let version = |pack: &str| latches.applied(&id(pack)).map(|latch| latch.version());
    assert_eq!((version("base"), version("seed")), (Some(3), Some(1)));
}

#[test]
fn an_edited_entry_updates_and_a_dropped_entry_retires() {
    let mut h = Harness::new();
    let v1 = load_pack(&signed("lot", 1, TWO)).expect("v1");
    h.with_ctx(|ctx, l, a| apply(ctx, l, a, &v1).expect("applies"));
    let edited = TWO
        .replace(r#""name":"A""#, r#""name":"A prime""#)
        .replace(r#","thing.b":{"kind":"thing","def":{"name":"B"}}"#, "");
    let v2 = load_pack(&signed("lot", 2, &edited)).expect("v2");
    let p = plan(&v2, h.latches.applied(&id("lot"))).expect("plan");
    assert_eq!(p.count(Step::Update), 1);
    assert_eq!(p.count(Step::Retire), 1);
    let ((applied, report), _) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &v2).expect("applies"));
    assert_eq!((report.created, report.updated, report.retired), (0, 1, 1));
    assert_eq!(applied.version(), 2);
    assert_eq!(applied.entries().len(), 1);
    assert_eq!(h.things(), 1);
    let name = applied
        .object_of(&id("thing.a"))
        .and_then(|o| h.world.get(o))
        .map(|o| o.name.to_string());
    assert_eq!(name.as_deref(), Some("A prime"));
    let err = h
        .with_ctx(|ctx, l, a| apply(ctx, l, a, &v1))
        .0
        .expect_err("a downgrade is refused");
    assert!(matches!(err, ApplyError::Downgrade { .. }), "{err}");
}

/// **What an apply made stays latched, though the command that asked for it refuses.** The objects are
/// in the world, and dispatch drops the writes of a refusal: after a restart the next apply would make
/// them a second time.
#[test]
fn the_latch_of_a_stopped_apply_outlives_a_refusal() {
    let mut appliers = Appliers::new();
    appliers.register("test", Arc::new(Things)).expect("owner");
    let module = mush_content::ContentModule::new().with_appliers(appliers);
    let mut tw = mush_testkit::TestWorld::with_modules(vec![Box::new(module)]);
    let pack = load_pack(&signed(
        "lot", 1,
        r#"{"thing.a":{"kind":"thing","def":{"name":"A"}},"thing.b":{"kind":"thing","def":{"refuse":true}}}"#,
    )).expect("loads");
    let engine = tw.engine_mut();
    let mut out = Outbox::new();
    let mut ctx = Ctx {
        w: &mut engine.world,
        actor: mush_core::GOD,
        switches: mush_core::SwitchSet::default(),
        args: mush_core::ParsedArgs::default(),
        out: &mut out,
        reg: &engine.registry,
        module: Some(smol_str::SmolStr::new(mush_content::NS)),
        typed_state: mush_core::ModuleActionState::unavailable(),
    };
    let (_, report) = mush_content::apply_pack(&mut ctx, &pack).expect("latched honestly");
    assert!(report.anomaly.is_some());
    // As dispatch does after a refusal.
    out.truncate_deferred(0);
    let latch = out
        .deferred()
        .iter()
        .any(|d| matches!(d, mush_core::Deferred::Persist(op) if op.ns == mush_content::NS));
    assert!(latch);
}

#[test]
fn a_refused_entry_stops_the_apply_and_the_latch_describes_the_world() {
    let mut h = Harness::new();
    let entries = r#"{"thing.a":{"kind":"thing","def":{"name":"A"}},"thing.b":{"kind":"thing","def":{"name":"B","refuse":true}},"thing.c":{"kind":"thing","def":{"name":"C"}}}"#;
    let pack = load_pack(&signed("lot", 1, entries)).expect("loads");
    let ((applied, report), _) =
        h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("latched honestly"));
    assert_eq!(report.created, 1, "a was made, b refused, c never reached");
    assert!(
        report
            .anomaly
            .as_deref()
            .is_some_and(|a| a.contains("thing.b"))
    );
    assert_eq!(applied.anomaly(), report.anomaly.as_deref());
    assert_eq!(applied.entries().len(), 1);
    assert_eq!(h.things(), 1);
    // The next apply continues from the latch: a is unchanged, b refuses again, c waits.
    let ((again, report), _) =
        h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("latched honestly"));
    assert_eq!((report.created, report.unchanged), (0, 1));
    assert_eq!(again.entries().len(), 1);
    assert_eq!(h.things(), 1, "no duplicate of a");
}

#[test]
fn a_retire_that_would_orphan_a_reference_is_refused_whole() {
    let mut h = Harness::new();
    let entries = r#"{"thing.a":{"kind":"thing","def":{"name":"A (pinned)"}},"thing.b":{"kind":"thing","def":{"name":"B"}}}"#;
    let pack = load_pack(&signed("lot", 1, entries)).expect("loads");
    h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("applies"));
    let only_b = r#"{"thing.b":{"kind":"thing","def":{"name":"B"}}}"#;
    let v2 = load_pack(&signed("lot", 2, only_b)).expect("v2");
    let err = h
        .with_ctx(|ctx, l, a| apply(ctx, l, a, &v2))
        .0
        .expect_err("refused");
    assert!(
        matches!(err, ApplyError::RetireRefused { ref entry, .. } if entry == "thing.a"),
        "{err}"
    );
    assert_eq!(h.things(), 2, "nothing was touched");
    assert_eq!(
        h.latches
            .applied(&id("lot"))
            .map(mush_content::Applied::version),
        Some(1)
    );
    let err = h
        .with_ctx(|ctx, l, a| retire_pack(ctx, l, a, &id("lot"), "test"))
        .0
        .expect_err("the pack retire is refused too");
    assert!(matches!(err, ApplyError::RetireRefused { .. }));
}

#[test]
fn a_retired_pack_keeps_its_latch_and_does_not_satisfy_requires() {
    let mut h = Harness::new();
    let pack = load_pack(&signed("lot", 1, TWO)).expect("loads");
    h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("applies"));
    let ((retired, report), _) =
        h.with_ctx(|ctx, l, a| retire_pack(ctx, l, a, &id("lot"), "test").expect("retires"));
    assert_eq!(report.retired, 2);
    assert!(retired.is_retired());
    assert_eq!(h.things(), 0);
    assert!(h.latches.loaded().is_empty());
    let dependent = format!(
        r#"{{"manifest":{{"id":"annex","version":1,"kind":"site","digest":"{}","requires":[{{"id":"lot","version":1}}]}},"entries":{{}}}}"#,
        "0".repeat(64)
    );
    let digest = parse_pack(&dependent)
        .expect("p")
        .computed_digest()
        .expect("d");
    let dependent =
        load_pack(&dependent.replace(&"0".repeat(64), &digest.to_hex())).expect("loads");
    let err = h
        .with_ctx(|ctx, l, a| apply(ctx, l, a, &dependent))
        .0
        .expect_err("requires fail closed");
    assert!(
        matches!(
            err,
            ApplyError::Pack(mush_content::PackError::MissingRequire { .. })
        ),
        "{err}"
    );
    // Re-applying the retired pack is an explicit act that works again.
    let ((back, report), _) = h.with_ctx(|ctx, l, a| apply(ctx, l, a, &pack).expect("re-applies"));
    assert!(!back.is_retired());
    assert_eq!(report.created, 2);
    assert_eq!(h.things(), 2);
}

#[test]
fn an_unknown_kind_is_refused_naming_the_entry() {
    let mut h = Harness::new();
    let entries = r#"{"thing.a":{"kind":"thing","def":{}},"wall.x":{"kind":"feature","def":{}}}"#;
    let pack = load_pack(&signed("lot", 1, entries)).expect("loads");
    let err = h
        .with_ctx(|ctx, l, a| apply(ctx, l, a, &pack))
        .0
        .expect_err("refused");
    assert!(
        matches!(err, ApplyError::Pack(mush_content::PackError::UnknownEntryKind { ref entry, .. }) if entry == "wall.x"),
        "{err}"
    );
    assert_eq!(h.things(), 0);
}

#[test]
fn transitively_deferred_boot_packs_require_exact_checked_predecessors() {
    fn needs(name: &str, dep: &str, version: u32, digest: Option<&str>) -> Pack {
        let mut doc: serde_json::Value = serde_json::from_str(&signed(name, 1, TWO)).unwrap();
        doc["manifest"]["requires"] = serde_json::json!([{"id":dep,"version":version}]);
        if let Some(d) = digest {
            doc["manifest"]["requires"][0]["digest"] = d.into();
        }
        doc["manifest"]["digest"] = parse_pack(&doc.to_string())
            .unwrap()
            .computed_digest()
            .unwrap()
            .to_hex()
            .into();
        load_pack(&doc.to_string()).unwrap()
    }
    for (case, version, wrong_digest, held, reverse, defer) in [
        ("valid", 1, false, false, false, true),
        ("wrong-version", 2, false, false, false, true),
        ("wrong-digest", 1, true, false, false, true),
        ("held", 1, false, true, false, true),
        // The module puts each pack behind those that it requires.
        (
            "written-before-its-requirement",
            1,
            false,
            false,
            true,
            true,
        ),
        ("not-opted-in", 1, false, false, false, false),
    ] {
        let base = load_pack(&signed("base", 1, "{}")).unwrap();
        let middle = needs("middle", "base", 2, None);
        let digest = if wrong_digest {
            "f".repeat(64)
        } else {
            middle.manifest().digest().to_hex()
        };
        let top = needs("top", "middle", version, Some(&digest));
        let packs = if reverse {
            vec![base, top, middle]
        } else {
            vec![base, middle, top]
        };
        let mut appliers = Appliers::new();
        appliers.register("test", Arc::new(Things)).unwrap();
        let mut module = mush_content::ContentModule::new()
            .with_appliers(appliers)
            .with_boot_packs(packs)
            .wait_for_dependency_upgrades(id("middle"));
        if defer {
            module = module.wait_for_dependency_upgrades(id("top"));
        }
        let (world, registry) = boot_world();
        let mut engine =
            mush_core::Engine::with_modules(world, registry, vec![Box::new(module)]).unwrap();
        let mut boot = std::collections::HashMap::new();
        if held {
            boot.insert(
                mush_content::NS.into(),
                mush_core::ModuleBootData {
                    kv: vec![("applied:middle".into(), serde_json::json!({"bad":"latch"}))],
                    ..Default::default()
                },
            );
        }
        let result =
            engine.modules_loaded(boot, &mut Outbox::new(), &mut mush_core::Effects::new());
        let valid = matches!(case, "valid" | "written-before-its-requirement");
        assert_eq!(result.is_ok(), valid, "{case}: {result:?}");
        if valid {
            let state = engine
                .world
                .module_state::<mush_content::ContentState>()
                .unwrap();
            assert!(state.latches.applied(&id("middle")).is_none());
            assert!(state.latches.applied(&id("top")).is_none());
        }
    }
}
