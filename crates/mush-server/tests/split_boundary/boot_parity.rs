//! WS04-S2: the split half boots the roster the all-in-one boots.
//!
//! `mush-server::build_engine` composed the built-ins, worldgen, the NPC agent
//! and the selected character ruleset — and then stopped. `mushd` pushed one
//! more module after that list, the TacSim layer, and passed the operator's
//! `[tacsim.recovery]` policy into the built-ins where the split half passed
//! `RecoveryConfig::default()` and said so in a comment. So the forked half —
//! the PRODUCTION target — ran a world with `@tacsim`/`@unit` absent, a dead
//! `[tacsim.recovery]` block, and `TacsimRouteCatalog::resolve` answering `None`
//! for every route an operator's pack declared, which is `@journey/depart`
//! silently falling back to the fabricated manual route.
//!
//! These cases pin the composition through the one root both halves now call:
//!
//! - the order, as a golden list, with `tacsim` LAST — the claim
//!   `modules.rs`'s `e7c1_wiring_tacsim_composes_after_the_character_ruleset`
//!   makes about a hand-built list, now made about the roster a server boots;
//! - the layer really composes: a booted split engine loads the packs the
//!   config named, and a route resolves once its seed is applied;
//! - a pack that will not verify fails the split boot naming the file;
//! - the J5 archive pass is joined at shutdown rather than dropped detached;
//! - and (WS04-S3) `--check-config` finds each of those refusals WITHOUT
//!   booting, so an operator meets them before a supervisor does.
//!
//! WS04-S4 finishes the job in the direction the fork actually runs: the SPLIT
//! root is the reference and the all-in-one is measured against it, because the
//! split half is the production target and `mushd` is the local rig. Four
//! groups are added here:
//!
//! - the roster and `build_hello_manifest` goldens over the one production
//!   composition x `{tacsim off | on}`, so a module added, dropped or reordered
//!   fails a named test with `boot.rs` in the message rather than changing what
//!   a client is told in silence. (16b cut R-b collapsed the `{no ruleset | wod
//!   | shadowrun}` half of that matrix: the two character rulesets are gone and
//!   the one game sheet composes unconditionally, so there is exactly one
//!   composition left to state a golden for.);
//! - the config-read coverage table below — every boot-relevant knob set to a
//!   non-default value with an observable asserted, on EVERY entry point that
//!   reads it, including the `serve_with_store` caller-supplied-store branch
//!   where `[store.archive]` is deliberately ignored and says so;
//! - the one-root tripwire: `Engine::compose_modules(` and `panel_feeds()`
//!   appear exactly ONCE across `mush-server/src/{lib,boot}.rs` and
//!   `mushd/src/{main,boot}.rs`, so a second transcription of the composition
//!   root cannot land quietly (`mushd/tests/durable_process/boot_composition.rs`'s own
//!   tripwire makes the narrower "mushd re-states nothing" claim; this one
//!   counts the whole fork);
//! - and the three `mushd` rigs that used to rebuild the manifest by hand now
//!   call [`boot::build_hello_manifest`], which is what makes it the single
//!   producer it is documented as being.
//!
//! # The config-read coverage table
//!
//! | knob | entry point(s) | the case that proves it |
//! |------|----------------|-------------------------|
//! | `[store].receipt_policy` | `open_store` (both roots) | `the_store_knobs_are_read_where_the_store_is_opened` |
//! | `[store.archive].enabled` | `open_store` | `the_store_knobs_are_read_where_the_store_is_opened` |
//! | `[store.archive].enabled` | `serve_with_store` + caller store | `a_caller_supplied_store_says_the_archive_tier_is_ignored` |
//! | `[store.archive].enabled` | `serve` (shutdown tail) | `the_split_shutdown_awaits_the_archive_job` |
//! | `[store.archive].window` | `spawn_ledger_archive` / `check_config` | `check_config_finds_the_world_half_refusals_without_booting` |
//! | `[atlas].pack_paths` | `game_modules` -> `build_engine` / `check_config` | `check_config_finds_the_world_half_refusals_without_booting` |
//! | `[tacsim].enabled` / `.pack_paths` | `game_modules` -> `build_engine` | `split_build_engine_composes_the_tacsim_layer`, the matrix |
//! | `[tacsim].seed_paths` | `build_engine` + an applied seed | `a_seeded_pack_resolves_a_route` |
//! | `[tacsim.minds].launch_path` | `game_modules` / `check_config` | `check_config_preflights_the_bounded_named_launch_document` (formats 1 and 2), `the_shipped_launch_example_decodes_to_the_provisional_terms` |
//! | `[tacsim].recovery` | `game_modules` (into the built-ins) | `the_split_boot_carries_the_operator_recovery_policy` |
//! | `[tacsim].ground_pulse_ms` / `.space_pulse_ms` | `build_engine` post-composition | `the_engine_knobs_reach_the_booted_world` |
//! | `[llm].decision_workers` | `build_engine` -> `BootedEngine` | `the_engine_knobs_reach_the_booted_world` |
//! | `[game].world_clock_checkpoint_s` | `build_engine` -> `BootedEngine` | `the_engine_knobs_reach_the_booted_world` |
//! | `[game].max_characters` | `build_engine` -> `@newchar` | `the_engine_knobs_reach_the_booted_world` |
//! | `[offers].key_dir`, `[server].data_dir` (decision keys) | `build_engine` key rings | `the_engine_knobs_reach_the_booted_world` |
//! | `[tacsim.economy].housing` / `.market` / `.reserved_rooms` | `game_modules` -> `server_modules_with` | `modules.rs`'s `lb_e5cc231_…`, `tests/commerce_composition/market_issuer.rs` |
//! | `[llm]` (the service handle) | `build_engine` -> `ServerDeps::production` (both roots) | `the_production_deps_carry_the_booted_mind_and_one_registry` |
//! | `[tacsim.geology].key_dir` | `build_engine` key load + post-composition `install_geology` | `sm1_the_geology_key_is_pinned_and_a_wrong_one_disables_the_layer` |
//!
//! A knob added to `mush-config` and never wired into `boot.rs` leaves a row
//! missing from this table — a documented, greppable gap rather than a silent
//! one — and a knob wired into one entry point only (the shape this workstream
//! exists to abolish) is a missing ROW, not a missing test file.

use std::collections::BTreeSet;
use std::path::PathBuf;
use std::sync::atomic::{AtomicUsize, Ordering};
use std::sync::{Arc, Mutex, OnceLock};
use std::time::Duration;

use mush_config::config::Config;
use mush_core::{CanonicalId, Effects, GOD, GameModule, Inbound, ObjId, ObjKind, Outbox};
use mush_llm::LlmService;
use mush_proto::OutputEvent;
use mush_server::boot::{self, BootedEngine};
use mush_server::quarantine::QuarantineSpool;
use mush_server::sim_routes::TacsimRouteCatalog;
use mush_server::staff::StaffOpKind;
use mush_sim::RouteCatalog;
use mush_store::{InMemoryStore, ObjectStore};
use serde_json::{Value, json};
use tacsim::TacsimStore;
use tracing::instrument::WithSubscriber;

// ---- rig -------------------------------------------------------------------

fn scratch_dir(tag: &str) -> PathBuf {
    let dir = std::env::temp_dir().join(format!(
        "mush-bootparity-{tag}-{}-{}",
        std::process::id(),
        std::time::SystemTime::now()
            .duration_since(std::time::UNIX_EPOCH)
            .map_or(0, |d| d.as_nanos())
    ));
    let _ = std::fs::remove_dir_all(&dir);
    std::fs::create_dir_all(&dir).unwrap();
    dir
}

/// A memory-backed config on a scratch data dir — the roster a stock server
/// composes.
///
/// 16b cut R-b: there is nothing to select. `[rulesets].enabled` selected one of
/// two character rulesets and is read by nothing now, so the stock config IS the
/// production composition.
fn stock_config(tag: &str) -> Config {
    let mut cfg = Config::default();
    cfg.store.store = "memory".to_string();
    cfg.server.data_dir = scratch_dir(tag);
    cfg.ipc.listen = "127.0.0.1:0".to_string();
    cfg
}

/// Write the compiled-in corridor fixture out as the two pack FILES a host
/// configures, and point `[tacsim]` at them — the path an operator's own pack
/// takes, digests and all.
fn enable_tacsim(cfg: &mut Config) {
    let dir = cfg.server.data_dir.join("packs");
    std::fs::create_dir_all(&dir).unwrap();
    let core = dir.join("tacsim_core.json");
    let corridor = dir.join("tacsim_corridor.json");
    std::fs::write(&core, tacsim::fixture::CORE_JSON).unwrap();
    std::fs::write(&corridor, tacsim::fixture::CORRIDOR_JSON).unwrap();
    cfg.tacsim.enabled = true;
    cfg.tacsim.pack_paths = vec![core.display().to_string()];
    cfg.tacsim.seed_paths = vec![corridor.display().to_string()];
    cfg.tacsim.corridor = tacsim::fixture::CORRIDOR_PACK.to_string();
}

fn llm_handle(cfg: &Config) -> Arc<LlmService> {
    let llm_config = mush_server::config_ext::llm_config(&cfg.llm).expect("[llm] parses");
    Arc::new(LlmService::from_config(&llm_config).expect("a keyless service still builds"))
}

fn spool(cfg: &Config) -> QuarantineSpool {
    QuarantineSpool::open(cfg.server.data_dir.join("quarantine")).expect("a fresh spool opens")
}

fn names(mods: &[Box<dyn GameModule>]) -> Vec<&str> {
    mods.iter().map(|m| m.name()).collect()
}

/// Type one line into a booted engine as God, and hand back what was said.
fn run(engine: &mut mush_core::Engine, line: &str) -> String {
    run_as(engine, GOD, line)
}

/// The same, typed by `actor`.
fn run_as(engine: &mut mush_core::Engine, actor: ObjId, line: &str) -> String {
    let mut out = Outbox::new();
    let mut fx = Effects::new();
    engine.step(
        Inbound::Cmd {
            conn: 0,
            actor,
            line: line.to_string(),
        },
        &mut out,
        &mut fx,
    );
    out.take()
        .iter()
        .map(|(_, event)| mush_testkit::text_of(event))
        .collect::<Vec<_>>()
        .join("\n")
}

/// One booted split engine and the config it was booted from, on a scratch data
/// dir this cleans up on drop.
///
/// Every case below is a full [`boot::build_engine`] — three key rings, the K3
/// recovery barrier, the writable bootstrap, migrations, the world load and
/// every module's boot pass — so the rig is shared or the suite is
/// unmaintainable. Roughly a dozen boots run here; on the memory backend each
/// costs a few tens of milliseconds, which is the accepted price of asserting
/// the composition a server actually reaches rather than one a test hand-builds.
struct Fixture {
    cfg: Config,
    booted: BootedEngine,
    /// Held for the fixture's life: the store the engine was booted against,
    /// and the K0 spool whose lock covers the scratch data dir.
    _store: Arc<dyn ObjectStore>,
    _spool: QuarantineSpool,
}

impl Drop for Fixture {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.cfg.server.data_dir);
    }
}

/// Boot the SPLIT root — the production half, and therefore the reference this
/// whole file measures against — over a stock memory-backed config `mutate` may
/// adjust first.
async fn boot_fixture(tag: &str, mutate: impl FnOnce(&mut Config)) -> Fixture {
    let mut cfg = stock_config(tag);
    mutate(&mut cfg);
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let spool = spool(&cfg);
    let pending = boot::build_engine(&cfg, &store, &spool);
    // A caller may add tracing or sequence several boots, as the readiness
    // regression below does. Its future must not embed the entire boot state.
    assert!(std::mem::size_of_val(&pending) <= 128);
    let booted = pending.await.expect("the split half boots");
    Fixture {
        cfg,
        booted,
        _store: store,
        _spool: spool,
    }
}

/// The roster the composition root builds — **the golden**, and the one place
/// this suite states it.
///
/// The built-ins first (`modules::server_modules_with`), then the root's own
/// worldgen and NPC modules, then the one game sheet and its rules interface,
/// then the TacSim layer, then content. `tacsim` is in the list whether or not
/// `[tacsim].enabled`: the layer always composes (its state slot always
/// exists), and the flag decides what it DOES, not whether a client is told
/// about it.
///
/// 16b cut R-b: the `Option<&str>` selection is gone with the two character
/// rulesets. `pilot` and `rules_interface` are now unconditional rows.
fn expected_roster() -> Vec<&'static str> {
    let mut roster = vec![
        "comsys",
        "canon",
        "privileges",
        "org",
        "faction",
        "scenes",
        "sim",
        "tactics",
        "propagation",
        "economy",
        "inventory",
        "industry",
        "campaign",
        "mail",
        "jobs",
        "housing",
        // CRIT-17: the atlas composes after every deny-only `MoveAttempt` hook
        // (`scenes`, `sim`, `tactics`, `industry`, `housing`) and before `weather`.
        "atlas",
        "weather",
        "party",
        // Roll's final audit opens the readiness required by Market's recovery.
        "roll",
        "market",
        "script",
        // The composition root's own two, after the built-ins.
        "worldgen",
        "npc",
    ];
    // ...then the one game sheet, and (S6) the rules interface the server
    // composes beside it — both unconditional since 16b cut R-b.
    roster.push("pilot");
    roster.push("rules_interface");
    // ...the TacSim layer next: its boot reads the character sheet's facts.
    roster.push("tacsim");
    // ...and the content module LAST: its boot pass drives every other module's
    // appliers, so every owner must have hydrated before it runs (S1).
    roster.push("content");
    roster
}

/// The panel feeds the composition advertises, in registration order, plus the
/// two `build_hello_manifest` appends engine-side.
fn expected_panels() -> Vec<&'static str> {
    let mut panels = vec![
        "commands.list",
        // Doc 53 unit CL.19a: core's pushed signal that a section changed, which the boot
        // registers before the modules.
        "panel.changed",
        "comsys",
        "scenes",
        "tactics.unit",
        "tactics.vitals",
        "tactics.contacts",
        "mail",
        // S1/S4 + CRIT-17: the atlas composes after `mush-housing` (after every
        // deny-only `MoveAttempt` hook) and before `mush-weather`, and the map
        // frame is the feed it publishes.
        "atlas.map",
        "weather",
        // Doc 53 unit CL.27: the reader's parties and invitations, a pulled feed.
        "party",
        "worldgen.draft",
        "llm.dashboard",
        "npc.thinking",
        "intel",
    ];
    // 16b cut R-b: the one game sheet's ONE feed, where the selected ruleset's
    // block of three used to sit. It is named for the sheet SCHEMA's ruleset id
    // (`tacsim`) and not for the module (`pilot`): `register_sheet_commands`
    // reserves `<schema.ruleset>.sheet`. There is deliberately no `.roll` feed
    // and no `.vitals` feed — doc 16 §3.3 leaves M32's `TacticalUnit` cells the
    // one damage authority, so the sheet declares no health track to publish.
    panels.push("tacsim.sheet");
    // Structured quest markers, dialog offers, tracker, and completed history.
    panels.push("tacsim.quests");
    // Doc 19 cut A.3b: the sky chart's feed, registered by the tacsim layer with
    // its port verbs — before `arena_bridge::register` and so before the arena's.
    panels.push("sky.chart");
    // Doc 20 cut SM.4b: the site map's pulled feed, registered right after the sky chart's.
    panels.push("site.map");
    // Doc 20 cut SM.9: the pushed rig-status feed (push only: the quarry screens' cue to pull
    // the map again), registered right after the site map's...
    panels.push("tv.status");
    // ...and the ground chart's pulled feed, registered right after the site map's module.
    panels.push("body.ground");
    // Doc 31 cut UD.3b: the pulled looks feed of the published unit designs,
    // registered with the designer's invoke, after the port's feeds.
    panels.push("unit.looks");
    panels.push("port.trade");
    panels.push("tacsim.content");
    // Space orbital holotank & cockpit panel query feeds, registered by
    // `client_sync::register` right after `tacsim.content` so Bridge clients
    // receive live telemetry immediately on subscribe/resync.
    panels.push("space.holotank");
    panels.push("space.cockpit");
    // Structured graphical client sync port workbench feeds (pull-only,
    // registered in `client_sync::register` right after `space.cockpit`).
    panels.push("port.industry");
    panels.push("port.finance");
    panels.push("port.fleet");
    panels.push("port.operations");
    panels.push("port.network");
    // Doc 53c CL.7: a voyage before it is filed, and the pushed answer to a plan filed whole.
    panels.push("port.passage");
    panels.push("port.plan");
    panels.push("port.jobs");
    // 16b cut T.2: the arena's cockpit frame feed, registered by the TacSim LAYER
    // (module `tacsim`) rather than by the sheet (module `pilot`) — hence after
    // `tacsim.sheet` in registration order. It is registered whether or not
    // `[tacsim].enabled` is set, for the same reason the layer's verbs are: a
    // disabled layer refuses out loud rather than making a feed appear and
    // disappear under the web client's manifest. Cut K's cockpit is the consumer.
    panels.push("arena.cockpit");
    // 16b cut Q.3: the terrain feed, registered immediately after the cockpit
    // frame's in `arena_bridge::register` and therefore listed here next. It is
    // pull-only — nothing is ever pushed on it — but it is a registered feed so
    // that it reaches the client manifest and so that a `PanelSubscribe` routes
    // to its query handler.
    panels.push("arena.map");
    // 16b cut I.1: the replay feed, registered right after the terrain feed.
    // `SIM REPLAY` pushes its grid on it and its query answers the replay the
    // asker's cursor names.
    panels.push("arena.replay");
    // 16b cut I.4: the staff picture's feed, registered right after the
    // replay feed. Pushed to a match's watchers and to nobody else; its query
    // answers a watcher who resyncs.
    panels.push("arena.observer");
    // M6 registers source-free own-mind trace, bench and proving views here.
    panels.push("arena.mind");
    panels.push("mind.bench");
    panels.push("mind.bulk");
    // 17g C3a: the player market's two pulled panels, registered with `+minds` at
    // the end of `arena_bridge::register`, after the proving feed.
    panels.push("mind.market");
    panels.push("mind.holdings");
    // Wave N: server-synced 3D character avatar customization feed, registered
    // right after `ic_return::register` in `TacsimRuleset::register`.
    panels.push("tacsim.avatar");
    panels.push("who");
    panels.push("legal.actions");
    panels
}

/// A `MakeWriter` that collects formatted log lines into a shared buffer.
#[derive(Clone, Default)]
struct Capture(Arc<Mutex<Vec<u8>>>);

impl Capture {
    fn text(&self) -> String {
        String::from_utf8_lossy(&self.0.lock().expect("the capture buffer")).into_owned()
    }
}

impl std::io::Write for Capture {
    fn write(&mut self, buf: &[u8]) -> std::io::Result<usize> {
        self.0
            .lock()
            .expect("the capture buffer")
            .extend_from_slice(buf);
        Ok(buf.len())
    }
    fn flush(&mut self) -> std::io::Result<()> {
        Ok(())
    }
}

impl<'a> tracing_subscriber::fmt::MakeWriter<'a> for Capture {
    type Writer = Capture;
    fn make_writer(&'a self) -> Capture {
        self.clone()
    }
}

/// Keep callsite registration independent of which parallel test reaches it
/// first. With just one registered dispatcher, tracing-core 0.1.36 consults
/// only the registering thread's default: an unsubscribed sibling can cache
/// `never` for a callsite this capture needs. A second, inert dispatcher keeps
/// registration on the path that considers every live subscriber.
fn capture_dispatch(capture: Capture, level: tracing::Level) -> tracing::Dispatch {
    static REGISTRATION_ANCHOR: OnceLock<tracing::Dispatch> = OnceLock::new();
    REGISTRATION_ANCHOR
        .get_or_init(|| tracing::Dispatch::new(tracing::subscriber::NoSubscriber::default()));
    tracing::Dispatch::new(
        tracing_subscriber::fmt()
            .with_ansi(false)
            .with_max_level(level)
            .with_writer(capture)
            .finish(),
    )
}

#[test]
fn a_callsite_first_reached_without_a_subscriber_is_still_captured() {
    fn shared_callsite() {
        tracing::info!("boot capture shared-callsite regression");
    }
    let capture = Capture::default();
    let dispatch = capture_dispatch(capture.clone(), tracing::Level::INFO);
    std::thread::spawn(shared_callsite).join().unwrap();
    tracing::dispatcher::with_default(&dispatch, shared_callsite);
    assert_eq!(
        capture
            .text()
            .matches("boot capture shared-callsite regression")
            .count(),
        1,
        "the sibling's event is excluded and this capture's event is retained"
    );
}

// ---- 1: the order ----------------------------------------------------------

/// The composition order, as a golden list.
///
/// `modules.rs` already asserts "TacSim composes after the character ruleset"
/// against a list its own test hand-builds. That assertion was true and the
/// shipped split root did not satisfy it, because the root never pushed the
/// module at all. This is the same claim made about the roster a server boots.
#[test]
fn game_modules_pins_the_composition_order() {
    let cfg = stock_config("order");
    let llm = llm_handle(&cfg);
    let mods = boot::game_modules(&cfg, &llm).expect("the stock roster composes");
    assert_eq!(
        names(&mods),
        expected_roster(),
        "the roster, and the one place its order is stated"
    );
    assert_eq!(
        names(&mods).iter().rev().nth(1).copied(),
        Some("tacsim"),
        "the TacSim layer must compose after the character sheet: its boot reads that \
         sheet's facts; only the content module, whose boot pass drives every other \
         module's appliers, comes after it"
    );
    assert_eq!(
        names(&mods).last().copied(),
        Some("content"),
        "the content module composes LAST: its boot pass writes other modules' RAM slots"
    );
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

/// `[tacsim.recovery]` reaches `mush-campaign` — which composes INSIDE the
/// built-ins — only through this root's mapping. The split half passed
/// `RecoveryConfig::default()` there and said so in a comment, so an operator
/// who enabled recovery on the forked half got a provider that answered "not
/// enabled" for the life of the deployment. `@recovery/status` is where that
/// shows, so that is what is asserted.
#[tokio::test]
async fn the_split_boot_carries_the_operator_recovery_policy() {
    let mut fx = boot_fixture("recovery", |cfg| {
        enable_tacsim(cfg);
        cfg.tacsim.recovery.enabled = true;
        cfg.tacsim.recovery.pool_account = 4242;
        cfg.tacsim.recovery.tiers = vec!["salvage".to_string()];
    })
    .await;

    let said = run(&mut fx.booted.engine, "@recovery/status");
    assert!(
        !said.contains(mush_campaign::recoverycmd::NOT_ENABLED),
        "an enabled [tacsim.recovery] must reach the provider, not RecoveryConfig::default(): \
         {said}"
    );
}

// ---- 1b: the roster and the hello manifest, across the matrix --------------

/// The roster AND the web `hello` manifest, as goldens, over the one production
/// composition x `{tacsim off | on}` — measured on the SPLIT root, which is the
/// production half and therefore the reference the all-in-one is equal to,
/// rather than the other way round.
///
/// 16b cut R-b collapsed the `{no ruleset | wod | shadowrun}` half of this
/// matrix. It used to make the claim *"`[rulesets].enabled` moves exactly one
/// module and one block of panel feeds, and moves nothing else"*; there is one
/// composition now, and what is left of that claim is stated positively — the
/// sheet is `pilot` and `rules_interface`, and its panel feeds are exactly
/// `tacsim.sheet` (see [`expected_roster`] and [`expected_panels`]).
///
/// The claim only a matrix can make survives whole:
///
/// - `[tacsim].enabled` moves NOTHING in the manifest. The layer composes
///   either way (its state slot always exists), so the feature is advertised
///   either way and the flag decides what the layer DOES — which is why
///   enabled-ness is asserted on the module state beside the manifest rather
///   than inferred from it. Before WS04-S2 the split root pushed no TacSim
///   module at all and its `Hello` could not carry the feature; that it now
///   does is asserted here in its own right.
///
/// The failure message names `crates/mush-server/src/boot.rs` because that is
/// the one file to edit when a module is added on purpose.
#[tokio::test]
async fn the_roster_and_hello_manifest_are_golden_across_the_matrix() {
    for tacsim_on in [false, true] {
        let tag = format!("matrix-{tacsim_on}");
        let fx = boot_fixture(&tag, |cfg| {
            if tacsim_on {
                enable_tacsim(cfg);
            }
        })
        .await;
        let case = format!("[tacsim].enabled = {tacsim_on}");

        let roster = names(fx.booted.engine.modules());
        assert_eq!(
            roster,
            expected_roster(),
            "the booted roster drifted from the golden ({case}); if that was \
             deliberate, `game_modules` in crates/mush-server/src/boot.rs is the \
             one file to edit"
        );

        let (features, panels) = boot::build_hello_manifest(&fx.booted.engine);
        let features: Vec<&str> = features.iter().map(String::as_str).collect();
        let expected_features: Vec<&str> = expected_roster()
            .into_iter()
            .map(|name| if name == "comsys" { "channels" } else { name })
            .collect();
        assert_eq!(
            features, expected_features,
            "the web hello FEATURES are the roster with comsys advertised as \
             channels, and nothing else ({case})"
        );
        let panels: Vec<&str> = panels.iter().map(String::as_str).collect();
        assert_eq!(
            panels,
            expected_panels(),
            "the web hello PANELS drifted from the golden ({case}): a module \
             registered or dropped a panel feed, and every web client was told so \
             in silence"
        );
        assert!(
            features.contains(&"tacsim"),
            "the SPLIT root's hello must advertise the tacsim layer ({case}): \
             before WS04-S2 it composed no such module and could not"
        );
        // …and `[tacsim]` still moves NO module: the game sheet composes on both
        // arms, which is the half of the old matrix's claim that survives.
        assert!(
            features.contains(&"pilot") && features.contains(&"rules_interface"),
            "the one game sheet composes whatever [tacsim] says ({case}): {features:?}"
        );

        let tacsim = fx
            .booted
            .engine
            .world
            .module_state::<TacsimStore>()
            .expect("the layer composes whatever [tacsim].enabled says");
        assert_eq!(
            tacsim.enabled(),
            tacsim_on,
            "[tacsim].enabled decides what the composed layer DOES, and that is \
             the only thing it decides ({case})"
        );
    }
}

/// Doc 53 units CL.19a and CL.27: the booted server runs the `panel.changed` service. A section
/// that a module counts is told to its reader within the second.
#[tokio::test]
async fn the_booted_server_says_which_section_changed() {
    let mut fx = boot_fixture("panel-changed", |_| {}).await;
    let engine = &mut fx.booted.engine;
    let started = engine.world.now();
    let (mut out, mut effects) = (Outbox::new(), Effects::new());
    engine.step(
        Inbound::ConnUp {
            conn: 1,
            actor: GOD,
            caps_structured: true,
            from_linkdead: false,
        },
        &mut out,
        &mut effects,
    );
    let answer = run(engine, "+party/create Night Shift");
    assert!(answer.contains("You lead it."), "{answer}");
    engine.set_now(started + 1);
    engine.fire_due((started + 1) * 1_000, &mut out, &mut effects);
    let frames: Vec<_> = out
        .events()
        .iter()
        .filter_map(|(audience, event)| match event {
            mush_proto::OutputEvent::Panel { feed, data, .. } if feed == "panel.changed" => {
                Some((audience.clone(), data["revisions"].clone()))
            }
            _ => None,
        })
        .collect();
    assert_eq!(
        frames,
        [(
            mush_core::Audience::Actor(GOD),
            serde_json::json!({ "party/invitations": 1, "party/parties": 1 })
        )]
    );
}

/// The answer of `feed` to `args`, or none when it refuses.
fn ask(engine: &mut mush_core::Engine, actor: ObjId, feed: &str, args: Value) -> Option<Value> {
    let (mut out, mut effects) = (Outbox::new(), Effects::new());
    let query = Inbound::Query {
        conn: 1,
        actor,
        id: 1,
        name: feed.into(),
        args,
    };
    engine.step(query, &mut out, &mut effects);
    out.events().iter().find_map(|(_, event)| match event {
        OutputEvent::Reply { event, .. } => match event.as_ref() {
            OutputEvent::Panel { data, .. } => Some(data.clone()),
            _ => None,
        },
        _ => None,
    })
}

/// Doc 53 unit CL.27: `mush-party` has its own copy of the rules for a request and the header,
/// because it has no edge to the crate that has those of the port feeds. The same requests go to both
/// here, and one that only one of them takes fails. So does a header key that only one of them has,
/// until it is in the list of that one's own. The next test holds the rules for a list.
#[tokio::test]
async fn the_party_feed_answers_by_the_rules_of_the_port_feeds() {
    /// A request of `bytes` bytes that names the two sections over and over.
    fn request_of(bytes: usize, [one, two]: [&str; 2]) -> Value {
        let named = |n: usize, m: usize| {
            let names = std::iter::repeat_n(one, n).chain(std::iter::repeat_n(two, m));
            json!({ "sections": names.collect::<Vec<_>>() })
        };
        (0..40)
            .flat_map(|n| (0..40).map(move |m| (n, m)))
            .map(|(n, m)| named(n, m))
            .find(|args| args.to_string().len() == bytes)
            .expect("a request of that length")
    }
    fn requests(sections: [&str; 2]) -> Vec<Value> {
        let [one, two] = sections;
        vec![
            Value::Null,
            json!({}),
            json!({ "sections": null }),
            json!({ "sections": [] }),
            json!({ "sections": [one] }),
            json!({ "sections": [two, one, one] }),
            request_of(256, sections),
            request_of(258, sections),
            json!({ "sections": ["no_such_section"] }),
            json!({ "sections": [one, "no_such_section"] }),
            json!({ "sections": [one.to_uppercase()] }),
            json!({ "sections": one }),
            json!({ "sections": [1] }),
            json!({ "no_such_parameter": true }),
            json!([]),
            json!(7),
        ]
    }
    /// The keys of a header without those that only this feed has.
    fn shared(frame: &Value, sections: [&str; 2], own: &[&str]) -> BTreeSet<String> {
        let mut keys: BTreeSet<_> = frame
            .as_object()
            .expect("a frame")
            .keys()
            .cloned()
            .collect();
        keys.retain(|key| !sections.contains(&key.as_str()));
        for key in own {
            assert!(keys.remove(*key), "{key} is not in the header");
        }
        keys
    }

    let mut fx = boot_fixture("party-wire", enable_tacsim).await;
    let engine = &mut fx.booted.engine;
    let world = &mut engine.world;
    let mut create = |kind, name| world.create(kind, name, GOD, None).expect("an object");
    let player = create(ObjKind::Player, "Ann");
    let npc = create(ObjKind::Npc, "Guard");
    let gone = create(ObjKind::Player, "Bob");
    let flags = &mut world.get_mut(gone).expect("Bob").flags;
    flags.insert(mush_core::Flags::GOING);

    let sections = ["parties", "invitations"];
    let port_sections = ["hulls", "crew_status"];
    let mut answered = 0;
    for actor in [player, npc, gone] {
        for (party, port) in requests(sections).into_iter().zip(requests(port_sections)) {
            let what = format!("{actor}: {party}");
            let ours = ask(engine, actor, "party", party.clone());
            let theirs = ask(engine, actor, "port.fleet", port.clone());
            assert_eq!(ours.is_some(), theirs.is_some(), "{what}");
            let (Some(ours), Some(theirs)) = (ours, theirs) else {
                continue;
            };
            answered += 1;
            let party_only = ["can_create", "create_blocked_text"];
            let port_only = [
                "started_utc",
                "port",
                "venue",
                "port_name",
                "aboard_docked_port_name",
                "active_hull_id",
                "commanded_hull_id",
                "hull_refused_text",
                "no_ship_text",
            ];
            let keys = shared(&ours, sections, &party_only);
            assert_eq!(keys, shared(&theirs, port_sections, &port_only), "{what}");
            for key in keys
                .iter()
                .filter(|key| !["schema", "params", "revisions"].contains(&key.as_str()))
            {
                assert!(!ours[key].is_null(), "{what}: {key}");
                assert_eq!(ours[key], theirs[key], "{what}: {key}");
            }
            assert_eq!(ours["schema"], json!({ "id": "party", "version": 1 }));
            assert_eq!(
                theirs["schema"],
                json!({ "id": "port.fleet", "version": 1 })
            );
            for (frame, asked) in [(&ours, &party), (&theirs, &port)] {
                let asked = if asked.is_null() { &json!({}) } else { asked };
                assert_eq!(&frame["params"], asked, "{what}");
            }
            let asks = |args: &Value, name: &str| {
                let names = args["sections"].as_array();
                names.is_some_and(|names| names.iter().any(|asked| asked == name))
            };
            for name in sections {
                assert_eq!(ours.get(name).is_some(), asks(&party, name), "{what}");
            }
            for (feed, frame, sections) in [
                ("party", &ours, sections),
                ("port.fleet", &theirs, port_sections),
            ] {
                let sent = sections.iter().filter(|name| frame.get(**name).is_some());
                let numbers: serde_json::Map<String, Value> = sent
                    .map(|name| (format!("{feed}/{name}"), json!(0)))
                    .collect();
                assert_eq!(frame["revisions"], Value::Object(numbers), "{what}");
            }
        }
    }
    // The player's, down to the request of 256 bytes, and the empty array.
    assert_eq!(answered, 8);
}

/// Doc 53 unit CL.27: the rest of what `mush-party` copied is the shape of a list, the most bytes of
/// a frame, and the cut of its longest list to that. The player has too many rows in two lists of each
/// feed: the first does not fit a frame, and the second is over its cap.
#[tokio::test]
async fn the_party_feed_cuts_its_lists_by_the_rules_of_the_port_feeds() {
    use mush_party::{
        LIST_CAP, MAX_PARTIES_PER_LEADER, MAX_PARTIES_PER_MEMBER, MAX_PARTY_INVITES, MAX_PARTY_SIZE,
    };

    let mut fx = boot_fixture("party-cut", enable_tacsim).await;
    let engine = &mut fx.booted.engine;
    let mut player = |name: &str| {
        let made = engine.world.create(ObjKind::Player, name, GOD, None);
        made.expect("a player")
    };
    let ann = player("Ann");
    // Two digits make each name as long as a name can be.
    let long = "\u{10348}".repeat(mush_core::world::MAX_OBJECT_NAME_CHARS - 2);
    let others: Vec<ObjId> = (0..MAX_PARTY_SIZE - 1 + MAX_PARTY_INVITES)
        .map(|n| player(&format!("{long}{n:02}")))
        .collect();
    let (crew, guests) = others.split_at(MAX_PARTY_SIZE - 1);
    // The parties that Ann is in are full. A party's id is its place in the order they are made in.
    for id in 0..MAX_PARTIES_PER_MEMBER {
        let leader = crew[id / MAX_PARTIES_PER_LEADER];
        run_as(engine, leader, &format!("+party/create {id:02} crew"));
        for who in crew.iter().chain([&ann]).filter(|who| **who != leader) {
            run_as(engine, leader, &format!("+party/invite {id} {who}"));
            run_as(engine, *who, &format!("+party/accept {id}"));
        }
        for who in guests {
            run_as(engine, leader, &format!("+party/invite {id} {who}"));
        }
    }
    for n in 0..=LIST_CAP {
        let (leader, id) = (
            guests[n / MAX_PARTIES_PER_LEADER],
            MAX_PARTIES_PER_MEMBER + n,
        );
        run_as(engine, leader, &format!("+party/create {n:02} guests"));
        run_as(engine, leader, &format!("+party/invite {id} {ann}"));
    }
    let region_cap = 64;
    for n in 0..40 {
        let alias = format!("{n:02}{}", "a".repeat(mush_faction::MAX_NAME_LEN - 2));
        run(engine, &format!("@faction/create {n:02} house"));
        let aliases = vec![alias; 100].join(",");
        run(
            engine,
            &format!("@faction/set {n:02} house=aliases:{aliases}"),
        );
    }
    for n in 0..=region_cap {
        run(engine, &format!("@region/create {n:02} region"));
    }
    // With those that the game comes with, which stand after these by name.
    let known = engine.world.module_state::<mush_faction::FactionState>();
    let known = known.expect("factions are composed");

    let party = [
        ("parties", MAX_PARTIES_PER_MEMBER, None),
        ("invitations", LIST_CAP + 1, Some(LIST_CAP)),
    ];
    let port = [
        ("factions", known.factions.len(), None),
        ("regions", known.regions.len(), Some(region_cap)),
    ];
    for (feed, lists) in [("party", party), ("port.network", port)] {
        let names = lists.map(|(name, ..)| name);
        let frame = ask(engine, ann, feed, json!({ "sections": names })).expect("a frame");
        // No row takes 10 KiB, so this is as full as the limit lets it be.
        let bytes = frame.to_string().len();
        let limit = 128 * 1024;
        assert!(
            (limit - 10 * 1024..=limit).contains(&bytes),
            "{feed}: {bytes}"
        );
        for (name, total, cap) in lists {
            let mut list = frame[name].clone();
            let rows = list["rows"].take();
            let rows = rows.as_array().expect("a list");
            let cut = json!({ "rows": null, "total": total, "truncated": true });
            assert_eq!(list, cut, "{name}");
            let kept = rows.len();
            assert!(
                cap.map_or((1..total).contains(&kept), |cap| kept == cap),
                "{name}: {kept}"
            );
            for (n, row) in rows.iter().enumerate() {
                let label = row.pointer("/party/name").unwrap_or(&row["name"]);
                let label = label.as_str().expect("a name");
                assert!(
                    label.starts_with(&format!("{n:02} ")),
                    "{name}: {n} is {label}"
                );
            }
        }
    }
}

// ---- doc 20 cut SM.1: the geology key ----------------------------------------

/// The readiness report's geology line on a booted engine.
fn geology_line(engine: &mush_core::Engine) -> tacsim::port::ReadinessLine {
    tacsim::port::readiness(&engine.world)
        .lines
        .into_iter()
        .find(|line| line.binding == tacsim::port::Binding::Geology)
        .expect("a geology line")
}

// Keep successive complete boot results out of the caller's async frame.
// This remains the actual production boot, with unchanged errors and laziness.
fn boxed_boot_engine<'a>(
    cfg: &'a Config,
    store: &'a Arc<dyn ObjectStore>,
    quarantine: &'a QuarantineSpool,
) -> std::pin::Pin<Box<impl std::future::Future<Output = Result<Box<BootedEngine>, String>> + 'a>> {
    Box::pin(async move {
        boot::build_engine(cfg, store, quarantine)
            .await
            .map(Box::new)
    })
}

/// **Doc 20 cut SM.1 (Q-20-12, §16)**: the production root loads the geology key from
/// `[tacsim.geology].key_dir`, hands it to the layer after composition, and the first boot pins
/// its fingerprint; a second boot over the same store and directory compares it and reads Ready;
/// a boot with a fresh key directory reads Flagged with the mismatch reason and still boots (a
/// lost key is a disabled layer, not a corrupted one); a key directory that will not load reads
/// Flagged with the store's error and still boots (decision 15: never `?`); a config with no key
/// directory reads Flagged, not configured.
#[tokio::test]
async fn sm1_the_geology_key_is_pinned_and_a_wrong_one_disables_the_layer() {
    let mut cfg = stock_config("geology");
    cfg.tacsim.enabled = true;
    let key_dir = cfg.server.data_dir.join("geology-keys");
    cfg.tacsim.geology.key_dir = Some(key_dir.clone());
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let quarantine = spool(&cfg);

    let booted = boxed_boot_engine(&cfg, &store, &quarantine)
        .await
        .expect("a keyed world boots");
    let line = geology_line(&booted.engine);
    assert_eq!(line.state, tacsim::port::LineState::Ready, "{}", line.text);
    assert!(
        line.text.starts_with("geology: key v1, fingerprint "),
        "{}",
        line.text
    );
    assert!(
        key_dir.join("geology-key-0000000001.hex").is_file(),
        "the first boot provisions the key"
    );
    drop(booted);

    let again = boxed_boot_engine(&cfg, &store, &quarantine)
        .await
        .expect("the same store and key boot again");
    let line = geology_line(&again.engine);
    assert_eq!(line.state, tacsim::port::LineState::Ready, "{}", line.text);
    drop(again);

    // A fresh key directory: a new key, not the pinned one. The boot is never refused.
    std::fs::remove_dir_all(&key_dir).expect("the key directory is removed");
    let wrong = boxed_boot_engine(&cfg, &store, &quarantine)
        .await
        .expect("a wrong key disables the layer and never refuses the boot");
    let line = geology_line(&wrong.engine);
    assert_eq!(
        line.state,
        tacsim::port::LineState::Flagged,
        "{}",
        line.text
    );
    assert!(
        line.text
            .starts_with("geology: disabled: the key's fingerprint ")
            && line
                .text
                .ends_with("; restore the key directory this world first booted with."),
        "{}",
        line.text
    );
    drop(wrong);

    // A key directory that will not load (its manifest is garbage): the load errs inside
    // `build_engine`, which must never `?` it (decision 15) — the boot succeeds and the layer
    // reads disabled with the store's own error text.
    std::fs::write(
        key_dir.join("geology-ring-0000000001.json"),
        b"not a manifest",
    )
    .expect("the manifest is overwritten");
    let unreadable = boxed_boot_engine(&cfg, &store, &quarantine)
        .await
        .expect("an unreadable key directory disables the layer and never refuses the boot");
    let line = geology_line(&unreadable.engine);
    assert_eq!(
        line.state,
        tacsim::port::LineState::Flagged,
        "{}",
        line.text
    );
    assert!(
        line.text
            .starts_with("geology: disabled: the key directory did not load (")
            && line.text.ends_with(")."),
        "{}",
        line.text
    );
    drop(unreadable);
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);

    // No key directory at all: the layer reads disabled, not configured.
    let mut keyless = stock_config("geology-keyless");
    keyless.tacsim.enabled = true;
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let quarantine = spool(&keyless);
    let booted = boxed_boot_engine(&keyless, &store, &quarantine)
        .await
        .expect("a keyless world boots");
    let line = geology_line(&booted.engine);
    assert_eq!(
        (line.state, line.text.as_str()),
        (
            tacsim::port::LineState::Flagged,
            "geology: disabled: no [tacsim.geology].key_dir is configured."
        )
    );
    drop(booted);
    let _ = std::fs::remove_dir_all(&keyless.server.data_dir);
}

// ---- S1: the starter area ---------------------------------------------------

/// The lot applies at a fresh world's first boot, lands in the store in the SAME
/// batch as its latch, and a second boot over that store loads it rather than
/// applying it again; a server with `[game].starter_area = false` boots Limbo and
/// God alone. No provider is configured on any of these boots, and none is needed.
#[tokio::test]
async fn the_starter_area_boots_once_and_is_durable() {
    let cfg = stock_config("starter");
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let quarantine = spool(&cfg);
    let rooms = |engine: &mush_core::Engine| {
        engine
            .world
            .iter()
            .filter(|o| o.kind == mush_core::ObjKind::Room)
            .count()
    };
    let booted = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("a fresh world boots with the starter area");
    assert_eq!(
        rooms(&booted.engine),
        mush_atlas::starter::LOT_ROOMS + 2,
        "fourteen lot rooms, the bus interior, and Limbo"
    );
    let objects = booted.engine.world.iter().count();
    for ns in ["atlas", "content"] {
        assert!(
            booted.archive_namespaces.iter().any(|n| n == ns),
            "{ns} is a composed module: {:?}",
            booted.archive_namespaces
        );
    }
    drop(booted);

    // The same store, booted again: the objects came back from the store and the
    // latch kept the packs from applying twice (P8).
    let again = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("a second boot over the same store");
    assert_eq!(rooms(&again.engine), mush_atlas::starter::LOT_ROOMS + 2);
    assert_eq!(
        again.engine.world.iter().count(),
        objects,
        "nothing applied twice"
    );
    let content = again
        .engine
        .world
        .module_state::<mush_content::ContentState>()
        .expect("the content module composed");
    assert_eq!(content.latches.all().count(), 3, "three latches came back");
    assert!(content.latches.all().all(|l| l.anomaly().is_none()));
    drop(again);

    let mut off = stock_config("starter-off");
    off.game.starter_area = false;
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let spool_off = spool(&off);
    let bare = boot::build_engine(&off, &store, &spool_off)
        .await
        .expect("boots without the starter area");
    assert_eq!(bare.engine.world.iter().count(), 2, "Limbo and God");
    drop(bare);
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
    let _ = std::fs::remove_dir_all(&off.server.data_dir);
}

/// **Doc 18 cut IC1** (§4.7): a world that booted with the game off — the
/// starter's three packs latched, nothing of tacsim's — is switched on over the
/// SAME store, as dev1's kept world takes a new binary: the real split boot
/// applies the proving ground's two packs and the four station packs it has
/// never latched, leaves the starter latches' digests where they were, and a
/// third boot over that store applies nothing at all.
#[tokio::test]
async fn ic1_a_kept_world_takes_the_stations_when_the_game_is_switched_on() {
    use tacsim::definitions::content::{
        CERES_PACK, CERES_ROOMS, LANE_PACK, LANE_ROUTE_OUT, LANE_VERSION, SITE_SOURCES,
        STATION_SOURCES, STICKNEY_PACK, STICKNEY_ROOMS, WIDE_SITE_SOURCES,
    };

    let mut cfg = stock_config("ic1");
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let quarantine = spool(&cfg);
    let latches =
        |engine: &mush_core::Engine| -> std::collections::BTreeMap<String, (u32, String)> {
            engine
                .world
                .module_state::<mush_content::ContentState>()
                .expect("the content module composed")
                .latches
                .all()
                .map(|l| (l.pack().to_string(), (l.version(), l.digest().to_hex())))
                .collect()
        };
    // Doc 18 cut IC2 (lead ruling R2): the real boot's `tacsim_module_wired`
    // switch loads the lane into `TacsimStore.loaded` beside the latch that
    // applied its rooms, so the lane route materializes on this world — the
    // latch alone (from `content_module_with`) would leave it unresolvable.
    let lane_resolves = |engine: &mush_core::Engine| {
        let store = engine
            .world
            .module_state::<TacsimStore>()
            .expect("the tacsim module composed");
        let lane = CanonicalId::new(LANE_PACK).expect("a canonical id");
        assert!(
            store.pack(&lane, LANE_VERSION).is_some(),
            "{LANE_PACK}@{LANE_VERSION} is loaded by the store"
        );
        let route = CanonicalId::new(LANE_ROUTE_OUT).expect("a canonical id");
        assert!(
            store.route_in_world(&engine.world, &route).is_some(),
            "{LANE_ROUTE_OUT} materializes on the booted world"
        );
        // Doc 18 cut IC3: the split boot bound both ports — their maps, the
        // nine institutions — and a production roster is never a test world.
        for entry in ["ceres_port", "stickney_port"] {
            let entry = CanonicalId::new(entry).expect("a canonical id");
            assert!(
                matches!(
                    store.port_map(&lane, &entry),
                    tacsim::port::PortMapState::Present(_)
                ),
                "{entry}'s port map exists"
            );
        }
        let orgs = engine
            .world
            .module_state::<mush_org::OrgStore>()
            .expect("the org module composed")
            .state()
            .orgs()
            .count();
        assert_eq!(
            orgs, 30,
            "(doc 50b item 9: and Meridiani Security Group, one more) (doc 50 cut KC.2: and the Republic Customs Office, one more) the twenty-eight institutions: the Isidis Concession's two (doc 50 cut OP.1), the corridor's nine, the moons' eleven (doc 19 cut \
             A.8), the Freeport Registry (doc 20 cut SM.2), the Pallas Syndicate (doc 20 cut \
             SM.10), Freeport Works (doc 39 cut IN.5) and the Vesta Carrying Company (doc 48 unit \
             EX.10), plus the Malapert Exchange (doc 15 cut R1) and Concord relief command (R9b)"
        );
        assert!(
            !store.test_world(),
            "the production roster is no test world"
        );
        // Doc 18 cut IC4: the Ceres map records the programme's eight hulls,
        // each titled to the Co-op First Captain Trust.
        let ceres = CanonicalId::new("ceres_port").expect("a canonical id");
        let tacsim::port::PortMapState::Present(map) = store.port_map(&lane, &ceres) else {
            panic!("ceres_port's port map is readable");
        };
        assert_eq!(map.hulls.len(), 8, "the eight program hulls");
        let trust = map
            .orgs
            .get(&CanonicalId::new("coop_trust").expect("a canonical id"))
            .map(|row| mush_org::PrincipalId::Organization(mush_org::OrgId(row.org)))
            .expect("the Trust's map row");
        let economy = engine
            .world
            .module_state::<mush_economy::EconomyStore>()
            .expect("the economy composed");
        for row in &map.hulls {
            let owner = economy
                .snapshot()
                .asset(mush_core::ObjId(row.hull))
                .map(|asset| asset.title_owner.clone());
            assert_eq!(owner.as_ref(), Some(&trust), "{} is the Trust's", row.mark);
        }
    };

    // (a) The game off, the starter on: three latches.
    let booted = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("a fresh world boots with the starter area");
    let starter = latches(&booted.engine);
    assert_eq!(starter.len(), 3, "{starter:?}");
    let objects = booted.engine.world.iter().count();
    drop(booted);

    // (b) The same store, the game switched on.
    enable_tacsim(&mut cfg);
    let on = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("a kept world boots the game's packs without refusal");
    let after = latches(&on.engine);
    for (pack, latch) in &starter {
        assert_eq!(after.get(pack), Some(latch), "{pack} moved");
    }
    for pack in [
        tacsim::definitions::content::PROVING_GROUND_ATLAS_PACK,
        tacsim::definitions::content::PROVING_GROUND_PACK,
    ] {
        assert!(after.contains_key(pack), "{pack} applied: {after:?}");
    }
    // Doc 18 cut IC12: `neighborhood.ceres_freeport` ships at version 2 and
    // `neighborhood.stickney_yards` at 3 (the five 18a details; Stickney was 2 from
    // cut IC8's P11 fittings card), the two region packs at 1; doc 18 cut IC14
    // re-published Stickney at 4 (three verb meta-text clauses struck), and B-570 at 5 (the
    // windows of the observation gallery).
    let station_version = |pack: &str| match pack {
        CERES_PACK => 4,
        STICKNEY_PACK => 5,
        _ => 1,
    };
    for (pack, _) in STATION_SOURCES {
        assert_eq!(
            after.get(pack).map(|l| l.0),
            Some(station_version(pack)),
            "{pack}: {after:?}"
        );
    }
    // Doc 18 cut IC2: and the lane, at the shipped version (3 since cut IC8; was nine
    // latches).
    assert_eq!(
        after.get(LANE_PACK).map(|l| l.0),
        Some(LANE_VERSION),
        "{LANE_PACK}: {after:?}"
    );
    // Doc 20 cut SM.2: the twelve site packs, each at 1.
    // Doc 32 cut S.1: and the two wide site packs after them.
    for (pack, _) in SITE_SOURCES.iter().chain(WIDE_SITE_SOURCES.iter()) {
        assert_eq!(after.get(*pack).map(|l| l.0), Some(1), "{pack}: {after:?}");
    }
    // Doc 20 cut SM.12a: the relay seed ships at 3 (v2 re-signed for lane v14).
    // Doc 20 cut SM.12b: relay v4 requires lane v15.
    // Qureshi's trust service: relay v6 requires Ceres v4. Doc 32 cut S.1: relay v8 requires
    // lane v17; doc 36 cut GC.7: relay v9 requires lane v18; cut GC.13: relay v10, lane v19;
    // doc 39 IN.1: relay v11, lane v20; doc 41 cut RS.1: relay v12, lane v21; doc 39 cut IN.6:
    // relay v13, lane v22; doc 42 cut CR.2: relay v14, lane v23; doc 39 cut IN.5: relay v15, lane
    // v24.
    // Doc 39 cut IN.9: relay v18, lane v27; doc 41 cut RS.6a: relay v19, lane v28.
    // Doc 39 cut IN.10: relay v20, lane v29; the player-response floor: relay v22, lane v31.
    // Doc 39 cut IN.11: relay v23, lane v32; the IN.11 house-restock ruling: relay v24, lane v33.
    // Doc 47 unit CO.10: relay v25, lane v34; doc 48 unit PL.1: relay v26, lane v35.
    // Doc 48 unit PL.2: relay v27, lane v36; doc 48 unit PL.3: relay v28, lane v37.
    // Doc 48 unit EX.3: relay v29, lane v38. B-570: relay v47, Stickney v5.
    assert_eq!(after.get("tacsim.relay.luna_ceres").map(|l| l.0), Some(47));
    assert!(after.contains_key(tacsim::port::passenger::content::PACK));
    assert_eq!(
        after.len(),
        54,
        "five, twelve station packs, six station cast packs (doc 50 cut OP.1: Isidis's three), twelve site packs, two wide site packs, the lane, seven R10 relay/geography packs, two passenger packs, the crew pack and starter & guided quests"
    );
    lane_resolves(&on.engine);
    let atlas = on
        .engine
        .world
        .module_state::<mush_atlas::AtlasState>()
        .expect("the atlas composed");
    let in_pack = |pack: &str| {
        atlas
            .records
            .roomgeo
            .values()
            .filter(|g| g.neighborhood.pack.as_str() == pack)
            .count()
    };
    assert_eq!(in_pack(CERES_PACK), CERES_ROOMS);
    assert_eq!(in_pack(STICKNEY_PACK), STICKNEY_ROOMS);
    let switched = on.engine.world.iter().count();
    assert!(switched > objects);
    drop(on);

    // (c) A third boot of (b)'s config over the same store creates nothing.
    let again = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("a third boot over the same store");
    assert_eq!(
        again.engine.world.iter().count(),
        switched,
        "nothing applied twice"
    );
    assert_eq!(latches(&again.engine), after);
    lane_resolves(&again.engine);
    drop(again);
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

/// **Doc 20 cut SM.2** (§3.1, §3.4): the production root lays up every site — six `Site`
/// readiness lines, each Ready, and each site's port map row complete: sixteen block places
/// and the site clerk.
#[tokio::test]
async fn sm2_the_production_root_lays_up_every_site() {
    let mut cfg = stock_config("sm2_sites");
    enable_tacsim(&mut cfg);
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let quarantine = spool(&cfg);
    let booted = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("the production root boots");
    let w = &booted.engine.world;
    let report = tacsim::port::readiness(w);
    let sites: Vec<&tacsim::port::ReadinessLine> = report
        .lines
        .iter()
        .filter(|line| line.binding == tacsim::port::Binding::Site)
        .collect();
    // Doc 32 cut S.1: seven with Urvara Reach.
    assert_eq!(sites.len(), 7, "{sites:#?}");
    for line in &sites {
        assert_eq!(line.state, tacsim::port::LineState::Ready, "{}", line.text);
    }
    let tacsim_store = w
        .module_state::<TacsimStore>()
        .expect("the tacsim module composed");
    let lane = CanonicalId::new(tacsim::definitions::content::LANE_PACK).expect("an id");
    for entry in [
        "commons_port",
        "kerwan_port",
        "ahuna_port",
        "juling_port",
        "occator_port",
        "rheasilvia_port",
        "urvara_port",
    ] {
        let entry = CanonicalId::new(entry).expect("an id");
        let tacsim::port::PortMapState::Present(map) = tacsim_store.port_map(&lane, &entry) else {
            panic!("{entry}'s port map is readable");
        };
        let row = map.site.as_ref().expect("a site row");
        assert_eq!(row.blocks.len(), 16, "{entry}");
        assert!(row.clerk.is_some(), "{entry}");
    }
    drop(booted);
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

/// **The production root's inventory reads a part as indivisible** (doc 39 cut IN.2; the
/// owner's IN.11 ruling of 2026-11-05): the server's market sold parts by the presence gate
/// alone, because this root composed the inventory without tacsim's `PartGoods` (and its
/// hold capacity) that tacsim's own root wires. A bulk good still divides.
#[tokio::test]
async fn in11_the_production_root_reads_a_part_as_indivisible() {
    let mut cfg = stock_config("in11_indivisible");
    enable_tacsim(&mut cfg);
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let quarantine = spool(&cfg);
    let booted = boot::build_engine(&cfg, &store, &quarantine)
        .await
        .expect("the production root boots");
    let families = &booted
        .engine
        .world
        .module_state::<mush_inventory::InventoryHandles>()
        .expect("the inventory composed")
        .0;
    let part = CanonicalId::new("tacsim.part.plant.hauler_mk1").expect("an id");
    let bulk = CanonicalId::new("structural_alloys").expect("an id");
    assert!(families.is_indivisible(&part), "a part is one lot");
    assert!(!families.is_indivisible(&bulk), "a bulk good divides");
    drop(booted);
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

// ---- 2: the layer really composes -----------------------------------------

/// A booted split engine holds the TacSim layer, enabled, with the operator's
/// packs loaded.
///
/// Deliberately NOT asserted: that the state slot exists. `TacsimRuleset`
/// installs it unconditionally ("the state slot always exists, even disabled"),
/// so that assertion passes against the very tree this step fixes.
#[tokio::test]
async fn split_build_engine_composes_the_tacsim_layer() {
    let fx = boot_fixture("layer", enable_tacsim).await;

    let tacsim = fx
        .booted
        .engine
        .world
        .module_state::<TacsimStore>()
        .expect("the layer composed");
    assert!(
        tacsim.enabled(),
        "the split boot must carry the operator's [tacsim].enabled through to the module"
    );
    assert!(
        tacsim.packs().next().is_some(),
        "the packs [tacsim].pack_paths named were not loaded on the split half"
    );
    assert!(
        fx.booted.archive_namespaces.iter().any(|ns| ns == "tacsim"),
        "the archive namespace list must cover every composed module: {:?}",
        fx.booted.archive_namespaces
    );
}

/// [`boot_fixture`] with the boot's own log captured at `INFO`.
///
/// The same device as `a_caller_supplied_store_says_the_archive_tier_is_ignored`
/// below, at a lower level: the only observable of "the boot said so" is the log,
/// so the log is what these read.
async fn boot_saying(tag: &str, mutate: impl FnOnce(&mut Config)) -> (String, Fixture) {
    let capture = Capture::default();
    let dispatch = capture_dispatch(capture.clone(), tracing::Level::INFO);
    let fx = boot_fixture(tag, mutate).with_subscriber(dispatch).await;
    (capture.text(), fx)
}

/// **The boot says which way the layer went, and whether the centre is ready**
/// (16b cut F.4).
///
/// Near-miss headers are refused by Config::load. A missing or disabled section
/// warns, and an enabled centre reports both readiness and any configured slot
/// ceiling clamped to its available pods.
#[tokio::test]
async fn the_boot_says_whether_the_simulator_is_there() {
    let (said, fx) = boot_saying("tacsim-log-on", enable_tacsim).await;
    assert!(
        said.contains("tacsim enabled: the simulator's arena and its stock tanks apply at boot"),
        "the layer went on and the boot must say so: {said}"
    );
    assert!(
        said.contains("simulator center ready: the arena is applied and its tanks are standing"),
        "and then whether the center is whole: {said}"
    );
    assert!(
        said.contains("roster_tanks=12 of 12 pods=12 of 12"),
        "doc 16 §3.3's stock tanks and the center's pods, both counted against the twelve \
         16b cut Z.3 seats: {said}"
    );
    assert!(
        !said.contains("NOT ready") && !said.contains("partly ready"),
        "a whole center must not warn: {said}"
    );
    assert_eq!(
        said.matches("simulator slots clamped").count(),
        1,
        "the default ceiling exceeds the six pods and must warn once: {said}"
    );
    assert!(said.contains("configured_slots_per_side=12"), "{said}");
    assert!(said.contains("available_pods_per_side=6"), "{said}");
    drop(fx);

    let (said, fx) = boot_saying("tacsim-log-no-clamp", |cfg| {
        enable_tacsim(cfg);
        cfg.tacsim.match_.max_slots_per_side = 6;
    })
    .await;
    assert!(!said.contains("simulator slots clamped"), "{said}");
    drop(fx);

    // A deliberately disabled layer remains supported and warns.
    let (said, fx) = boot_saying("tacsim-log-off", |cfg| cfg.tacsim.enabled = false).await;
    assert!(
        said.contains("tacsim disabled ([tacsim].enabled is false or the section is missing)"),
        "the negative is the line an operator greps for: {said}"
    );
    assert!(
        said.lines()
            .any(|line| line.contains("WARN") && line.contains("tacsim disabled")),
        "the disabled layer must warn: {said}"
    );
    assert!(
        !said.contains("simulator center ready") && !said.contains("simulator center NOT ready"),
        "with no layer there is no arena, so there is no readiness either way to report: {said}"
    );
    drop(fx);
}

/// …and once the seed is applied, a route the pack declares RESOLVES.
///
/// This is the observable the split half lost. `TacsimRouteCatalog::resolve`
/// answers `None` until an applied seed latch has placed every place a route
/// names — and with no TacSim module composed at all it could never answer
/// anything else, so `@journey/depart <route>` fell back to the fabricated
/// manual route with zero declared propellant. A bare boot is therefore NOT
/// evidence: the seed has to be applied first, which is what this drives.
#[tokio::test]
async fn a_seeded_pack_resolves_a_route() {
    let mut fx = boot_fixture("route", enable_tacsim).await;

    let route = CanonicalId::new(tacsim::fixture::ROUTE).expect("a well-formed id");
    let catalog = TacsimRouteCatalog;
    assert!(
        catalog.resolve(&fx.booted.engine.world, &route).is_none(),
        "before the seed is applied nothing is placed, so nothing resolves"
    );

    let said = run(
        &mut fx.booted.engine,
        &format!("@tacsim/seed {} commit", tacsim::fixture::CORRIDOR_PACK),
    );

    let resolved = catalog.resolve(&fx.booted.engine.world, &route);
    assert!(
        resolved.is_some(),
        "a seeded pack's route must resolve through the composed layer; \
         the seed answered: {said}"
    );
}

// ---- 3: a bad pack fails the split boot ------------------------------------

/// A pack whose bytes no longer match its declared digest refuses the SPLIT
/// boot, naming the file.
///
/// Only the observable contract is asserted. Two sites can refuse — the host
/// reads the packs in `config_ext::tacsim_config`, and `TacsimModule::register`
/// independently returns its cached load error — and which one fires depends on
/// construction, so the test pins the operator-facing half: the boot stops, and
/// the message says which file.
#[tokio::test]
async fn a_digest_mismatched_pack_fails_the_split_boot() {
    let mut cfg = stock_config("tampered");
    enable_tacsim(&mut cfg);
    let path = PathBuf::from(&cfg.tacsim.pack_paths[0]);
    let tampered = std::fs::read_to_string(&path)
        .unwrap()
        .replace("alloy_smelt", "alloy_smelts");
    std::fs::write(&path, tampered).unwrap();

    let error = mush_server::serve_with_store(cfg.clone(), None, None)
        .await
        .expect_err("a pack that will not verify must refuse the split boot");
    assert!(
        error.contains("tacsim_core.json"),
        "the refusal must name the offending file: {error}"
    );
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

// ---- 5: the archive pass is joined, not detached ---------------------------

/// The shutdown tail JOINS the J5 pass.
///
/// The pass never ends on its own — it sleeps in a loop for the life of the
/// process — so "joined" has to mean cancel-then-await, and the failure mode is
/// a caller that drops the handle and returns with the task still live inside a
/// runtime it is about to tear down. A dropped `JoinHandle` does not stop a
/// tokio task, so the observable is simply whether the task is still doing work
/// afterwards: this stands in a ticking task for the pass and requires it to
/// have STOPPED when `stop_ledger_archive` returns.
///
/// On tokio's paused clock (doc 51 unit FL.6, row 10 of
/// `docs/flaky-tests.md`). It once slept 20 ms of real time and asserted that
/// the stand-in had ticked, which a loaded runner did not always allow. Here
/// the stand-in's sleeps are virtual, the test waits for its first tick by
/// the kit's `idle` barrier, and the 50 ms after the stop are fifty of the
/// stand-in's periods that a live task could not sit through without ticking.
#[tokio::test(start_paused = true)]
async fn stop_ledger_archive_joins_the_pass_rather_than_detaching_it() {
    let ticks = Arc::new(AtomicUsize::new(0));
    let counter = Arc::clone(&ticks);
    // The shape of the real pass: a sleep loop with no shutdown seam of its own.
    let job = tokio::spawn(async move {
        loop {
            tokio::time::sleep(Duration::from_millis(1)).await;
            counter.fetch_add(1, Ordering::SeqCst);
        }
    });
    let start = tokio::time::Instant::now();
    while ticks.load(Ordering::SeqCst) == 0 {
        assert!(
            start.elapsed() < Duration::from_millis(20),
            "the stand-in pass never ran, so this case would prove nothing"
        );
        mush_storykit::idle().await;
    }

    boot::stop_ledger_archive(Some(job)).await;
    let after_stop = ticks.load(Ordering::SeqCst);
    tokio::time::sleep(Duration::from_millis(50)).await;
    assert_eq!(
        ticks.load(Ordering::SeqCst),
        after_stop,
        "stop_ledger_archive returned with the pass still running: the handle was detached"
    );

    // `None` (the tier is off) is a no-op, not a panic.
    boot::stop_ledger_archive(None).await;
}

/// …and the tail's join does not wedge a real shutdown.
///
/// A tail that awaited the pass WITHOUT cancelling it would hang here forever,
/// because the pass has no shutdown seam: this boots the split server with the
/// archive tier armed (the `open_store` branch — no caller-supplied store), lets
/// a gateway connect and send the operator shutdown, and requires `serve` to
/// return. (Until doc 33 GG.2 the gateway's EOF was the shutdown; now a link's
/// end detaches only that link's connections and the world runs on, so the
/// stop has to be asked for.)
#[tokio::test]
async fn the_split_shutdown_awaits_the_archive_job() {
    let mut cfg = stock_config("shutdown");
    cfg.store.archive.enabled = true;
    let data_dir = cfg.server.data_dir.clone();
    let (bound_tx, bound_rx) = tokio::sync::oneshot::channel();
    let (done_tx, done_rx) = std::sync::mpsc::channel();

    // `serve`'s future is not `Send` (the module list is not `Sync`), so the
    // server gets its own thread and its own runtime — the same rig the other
    // split-process tests boot through.
    std::thread::spawn(move || {
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .enable_all()
            .build()
            .unwrap();
        let _ = done_tx.send(runtime.block_on(mush_server::serve(cfg, Some(bound_tx))));
    });
    let endpoint = tokio::time::timeout(Duration::from_secs(60), bound_rx)
        .await
        .expect("the split server bound its socket")
        .expect("the bound endpoint");

    let (reader, mut writer) = mush_ipc::connect(&endpoint).await.unwrap();
    let mut frames = mush_ipc::FrameReader::new(reader);
    assert!(matches!(
        frames.read::<mush_ipc::ToGateway>().await.unwrap().unwrap(),
        mush_ipc::ToGateway::Hello { .. }
    ));
    // The operator shutdown over the link: the server shuts the world down
    // and walks its whole tail — including the archive join.
    mush_ipc::write_frame(
        &mut writer,
        &mush_ipc::ToServer::Hello {
            proto: mush_ipc::IPC_VERSION,
            min_proto: mush_ipc::IPC_MIN_PROTO,
        },
    )
    .await
    .unwrap();
    mush_ipc::write_frame(
        &mut writer,
        &mush_ipc::ToServer::Control(mush_core::ControlMsg::Shutdown),
    )
    .await
    .unwrap();

    done_rx
        .recv_timeout(Duration::from_secs(60))
        .expect("the shutdown tail must not wedge on the never-ending archive pass")
        .expect("an operator shutdown is an ordinary exit");
    drop(frames);
    drop(writer);
    let _ = std::fs::remove_dir_all(&data_dir);
}

// ---- 6: --check-config finds the world half's refusals without booting ------

/// WS04-S3. `boot::check_config` is what `mushd --check-config` and
/// `mush-server --check-config` run, and its whole value is that it refuses the
/// same values `build_engine`/`spawn_ledger_archive` refuse — at a cost of
/// nothing, against a config a live instance may already be serving.
///
/// So it is asserted against the two refusals only the WORLD half can find, and
/// each is checked to actually name what it refused: a preflight that says "no"
/// without saying which line is no better than the boot failure it replaces.
#[test]
fn check_config_finds_the_world_half_refusals_without_booting() {
    // A stock config preflights clean, or the flag is a thing that always says
    // no and no operator would run it twice.
    let mut cfg = stock_config("check-clean");
    assert!(
        boot::check_config(&cfg).is_empty(),
        "{:?}",
        boot::check_config(&cfg)
    );

    // (a) a pack whose bytes no longer match its declared digest — the refusal
    // `a_digest_mismatched_pack_fails_the_split_boot` proves the boot makes,
    // made here without opening the store.
    let mut tampered_cfg = stock_config("check-tampered");
    enable_tacsim(&mut tampered_cfg);
    let path = PathBuf::from(&tampered_cfg.tacsim.pack_paths[0]);
    let tampered = std::fs::read_to_string(&path)
        .unwrap()
        .replace("alloy_smelt", "alloy_smelts");
    std::fs::write(&path, tampered).unwrap();
    let refusals = boot::check_config(&tampered_cfg);
    assert!(
        refusals.iter().any(|r| r.contains("tacsim_core.json")),
        "the preflight must name the offending pack: {refusals:?}"
    );

    // (b) an unparseable archive window. `spawn_ledger_archive` refuses the
    // boot on it rather than leaving the nightly pass silently unscheduled for
    // the life of the deployment — which makes it exactly the kind of value
    // worth finding ahead of a restart.
    cfg.store.archive.enabled = true;
    cfg.store.archive.window = "25:61-03:00".to_owned();
    let refusals = boot::check_config(&cfg);
    assert!(
        refusals.iter().any(|r| r.contains("25:61")),
        "the preflight must name the offending window: {refusals:?}"
    );
    // ...and a disabled tier does not care what the window says, because
    // nothing will ever read it.
    cfg.store.archive.enabled = false;
    assert!(boot::check_config(&cfg).is_empty());

    // (c) S1: `[atlas].pack_paths` is host-read and boot-fatal exactly as
    // `[tacsim].pack_paths` is, so the preflight has to find it too — and name
    // the file, which is the whole reason the atlas reads its packs host-side.
    let mut atlas_cfg = stock_config("check-atlas");
    let missing = PathBuf::from(&atlas_cfg.server.data_dir).join("no-such-pack.json");
    atlas_cfg.atlas.pack_paths = vec![missing.display().to_string()];
    let refusals = boot::check_config(&atlas_cfg);
    assert!(
        refusals.iter().any(|r| r.contains("no-such-pack.json")),
        "the preflight must name the offending atlas pack: {refusals:?}"
    );
    let _ = std::fs::remove_dir_all(&atlas_cfg.server.data_dir);

    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
    let _ = std::fs::remove_dir_all(&tampered_cfg.server.data_dir);
}

// ---- 7: the config-read coverage table -------------------------------------

#[test]
fn check_config_preflights_the_bounded_named_launch_document() {
    let mut cfg = stock_config("check-launch");
    let path = cfg.server.data_dir.join("named-launch.json");
    cfg.tacsim.minds.launch_path = Some(path.display().to_string());
    assert!(
        boot::check_config(&cfg)
            .iter()
            .any(|r| r.contains("launch deployment requires enabled Tacsim"))
    );
    enable_tacsim(&mut cfg);
    assert!(
        boot::check_config(&cfg)
            .iter()
            .any(|r| r.contains("named-launch.json"))
    );
    for bytes in [
        Vec::new(),
        b"{\"format\":1,\"eligible\":true}".to_vec(),
        vec![b' '; tacsim::launch::MAX_DEPLOYMENT_BYTES + 1],
    ] {
        std::fs::write(&path, bytes).unwrap();
        assert!(
            boot::check_config(&cfg)
                .iter()
                .any(|r| r.contains("named-launch.json") && r.contains("launch deployment"))
        );
    }
    // 17g C1b: a valid format-2 document (any ids: the preflight only decodes,
    // and the world identities are checked at boot) yields no refusal.
    let valid = serde_json::to_value(format_two_launch()).unwrap();
    std::fs::write(&path, serde_json::to_vec(&valid).unwrap()).unwrap();
    assert_eq!(boot::check_config(&cfg), Vec::<String>::new());
    // A format-2 document naming GOD as its clerk, and one whose operators are
    // not strictly ascending, are refused, naming the file.
    for (pointer, value) in [
        ("/market/clerk", serde_json::json!(1)),
        (
            "/market/registry_authority/operators",
            serde_json::json!([41, 40]),
        ),
    ] {
        let mut invalid = valid.clone();
        *invalid.pointer_mut(pointer).unwrap() = value;
        std::fs::write(&path, serde_json::to_vec(&invalid).unwrap()).unwrap();
        let refusals = boot::check_config(&cfg);
        assert!(
            refusals.iter().any(|r| r.contains("named-launch.json")
                && r.contains("launch deployment player market differs")),
            "{pointer}: {refusals:?}"
        );
    }
    cfg.tacsim.minds.launch_path = Some(String::new());
    assert!(
        boot::check_config(&cfg)
            .iter()
            .any(|r| r.contains("launch deployment path is empty"))
    );
    cfg.tacsim.minds.launch_path = None;
    assert!(boot::check_config(&cfg).is_empty());
    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

/// 17g C1b: a format-2 named launch document with illustrative ids. Decoding
/// it checks shape and bounds only; no world is read.
fn format_two_launch() -> tacsim::launch::LaunchDeployment {
    use mush_core::ObjId;
    use mush_economy::{
        AccountId, VaultId, core_integration::ScopedCoreAccount, managed_entitlement::Recipient,
    };
    use mush_org::{OrgId, OrgScopeId, PrincipalId, SystemPrincipalId};
    use tacsim::launch::{
        HardwareCoordinates, HouseDeployment, LaunchDeployment, LaunchMode, LaunchVenue,
        MarketTerms, NamedHouses, PlayerMarket, RegistryAuthority,
    };
    let system = |name: &str| SystemPrincipalId::new(name).unwrap();
    let house = |n: u64, name: &str| HouseDeployment {
        organization: OrgId(n),
        scope: OrgScopeId(n),
        treasury: AccountId(n),
        publisher: ObjId(1),
        source_name: name.into(),
        attestation_agent: None,
        stipend_minor_per_ic_day: None,
    };
    LaunchDeployment {
        format: 2,
        mode: LaunchMode::Initialize,
        registry_issuer: system("hardware.factory"),
        registry: Recipient {
            account: AccountId(20),
            owner: PrincipalId::System(system("launch.registry")),
        },
        venue: LaunchVenue {
            name: mush_market::MarketId::new("launch.counter").unwrap(),
            room: ObjId(30),
            recipient: Recipient {
                account: AccountId(21),
                owner: PrincipalId::System(system("launch.venue")),
            },
        },
        houses: NamedHouses {
            meridiani: house(1, "Meridiani Field Series"),
            coprates: house(2, "Coprates Drill"),
            tycho: house(3, "Safe Conduct"),
        },
        republic: mush_faction::FactionId(1),
        hardware: HardwareCoordinates {
            importer: OrgId(4),
            stock_scope: OrgScopeId(4),
            depot: VaultId(1),
            agents: [
                mush_industry::core_production::OriginAgent {
                    actor: ObjId(1),
                    stock: VaultId(2),
                },
                mush_industry::core_production::OriginAgent {
                    actor: ObjId(31),
                    stock: VaultId(3),
                },
            ],
            grades: [
                mush_inventory::Grade::new(10).unwrap(),
                mush_inventory::Grade::new(20).unwrap(),
                mush_inventory::Grade::new(30).unwrap(),
            ],
            supplier_account: AccountId(4),
            integrator: ScopedCoreAccount {
                account: AccountId(5),
                organization: OrgId(4),
                scope: OrgScopeId(5),
            },
            factory: ObjId(32),
            output_container: ObjId(33),
            ungovern: None,
            bay: None,
            buy_back_permille: None,
            depot_stock: Vec::new(),
        },
        market: Some(PlayerMarket {
            clerk: ObjId(40),
            registry_authority: RegistryAuthority {
                organization: OrgId(6),
                scope: OrgScopeId(6),
                operators: vec![ObjId(41)],
            },
            terms: MarketTerms::PROVISIONAL,
        }),
        procurement: Vec::new(),
    }
}

/// 17g C1b: the shipped example named launch document (the runbook's starting
/// point) decodes as a format-2 deployment with exactly the provisional terms.
#[test]
fn the_shipped_launch_example_decodes_to_the_provisional_terms() {
    let path = std::path::Path::new(env!("CARGO_MANIFEST_DIR"))
        .join("../../deploy/instance/launch.json.example");
    let bytes = std::fs::read(&path).unwrap();
    let deployment = tacsim::launch::LaunchDeployment::decode(&bytes).unwrap();
    assert_eq!(deployment.format, 2);
    assert_eq!(deployment.mode, tacsim::launch::LaunchMode::Initialize);
    assert_eq!(
        deployment.market.map(|market| market.terms),
        Some(tacsim::launch::MarketTerms::PROVISIONAL)
    );
}

/// Every boot-relevant knob the ENGINE half owns, set to a non-default value in
/// one boot, each with an observable asserted.
///
/// The table in this file's header is the index; this is the row-set that needs
/// a booted world. A knob that parses, validates and then reaches nothing is the
/// failure this catches: `[llm].decision_workers` fed a worker pool that was
/// built from a second reading of the stanza, `[tacsim].ground_pulse_ms` was
/// "parsed and inert" for two cuts, and `[game].max_characters` is enforced by a
/// closure captured at registration — none of which any config test can see.
#[tokio::test]
async fn the_engine_knobs_reach_the_booted_world() {
    let mut fx = boot_fixture("knobs", |cfg| {
        cfg.llm = toml::from_str("decision_workers = 5").expect("[llm] is a table");
        cfg.game.max_characters = 7;
        cfg.game.world_clock_checkpoint_s = 3;
        cfg.tacsim.ground_pulse_ms = 5_000;
        cfg.tacsim.space_pulse_ms = 11_000;
        cfg.offers.key_dir = Some(cfg.server.data_dir.join("secrets").join("offers"));
    })
    .await;

    // `[llm].decision_workers` — read once at boot and carried on the booted
    // engine, so the serving half never re-parses `[llm]` to find it.
    assert_eq!(
        fx.booted.decision_workers, 5,
        "[llm].decision_workers must reach the serving half through BootedEngine"
    );

    // `[game].world_clock_checkpoint_s` — the W-clock checkpoint cadence, read
    // once at boot and carried the same way into the production spawn.
    assert_eq!(
        fx.booted.world_clock_checkpoint_s, 3,
        "[game].world_clock_checkpoint_s must reach the serving half through BootedEngine"
    );

    // `[tacsim].ground_pulse_ms` / `.space_pulse_ms` — the post-composition
    // upgrade of the sim's live cadence (the same claim mushd's own boot suite
    // makes about the all-in-one; this is the split half's).
    let pulse = fx
        .booted
        .engine
        .world
        .module_state::<mush_sim::tick::PulseConfig>()
        .copied()
        .expect("the sim composes the pulse slot");
    assert_eq!(
        (pulse.ground_ms, pulse.space_ms),
        (5_000, 11_000),
        "the split root must upgrade the pulse cadence from [tacsim]"
    );

    // `[offers].key_dir` — the K5 ring goes where the operator put it, and the
    // K7 decision ring (which has no override) goes under `[server].data_dir`.
    let offers_dir = fx.cfg.offer_key_dir();
    assert!(
        std::fs::read_dir(&offers_dir).is_ok_and(|d| d.count() > 0),
        "[offers].key_dir must hold the provisioned ring: {}",
        offers_dir.display()
    );
    assert!(
        std::fs::read_dir(fx.cfg.decision_key_dir()).is_ok_and(|d| d.count() > 0),
        "the K7 decision ring lives under [server].data_dir"
    );

    // `[game].max_characters` — captured by the `@newchar` handler at
    // registration, so the only place it is visible is the op the handler
    // queues for the off-loop executor.
    let said = run(&mut fx.booted.engine, "@newchar Rosalind");
    let queued = fx.booted.staff.drain();
    let cap = queued.iter().find_map(|op| match &op.kind {
        StaffOpKind::NewChar { max_characters, .. } => Some(*max_characters),
        _ => None,
    });
    assert_eq!(
        cap,
        Some(7),
        "[game].max_characters must reach the @newchar handler; it said: {said}"
    );
}

/// The `[store]` knobs, on the entry point that reads them — [`boot::open_store`],
/// which both roots call and which the caller-supplied-store branch skips.
///
/// `receipt_policy` is asserted through its refusals because that is the whole
/// point of the knob: an unparseable value must name itself rather than
/// downgrade to `applied` in silence, and `host_power_loss` on the memory
/// backend is a promise nothing in RAM can keep.
#[tokio::test]
async fn the_store_knobs_are_read_where_the_store_is_opened() {
    let mut cfg = stock_config("store-knobs");

    // A spelling the parser does not know refuses, naming the value.
    cfg.store.receipt_policy = "hostpowerloss".to_owned();
    let error = boot::open_store(&cfg)
        .await
        .expect_err("an unknown receipt policy must refuse the boot");
    assert!(
        error.contains("hostpowerloss"),
        "the refusal must name the offending value: {error}"
    );

    // ...and the strongest policy is refused outright on the memory backend.
    cfg.store.receipt_policy = "host_power_loss".to_owned();
    let error = boot::open_store(&cfg)
        .await
        .expect_err("host_power_loss on memory is unkeepable");
    assert!(
        error.contains("requires the Redis backend"),
        "the refusal must say the policy needs Redis: {error}"
    );
    cfg.store.receipt_policy = "applied".to_owned();

    // `[store.archive].enabled` opens the tier under `[server].data_dir` and
    // hands the handle back for the nightly pass. The split root reached this
    // branch for the first time in WS04-S1; before that `[store.archive]` was
    // an all-in-one-only knob.
    assert!(
        boot::open_store(&cfg)
            .await
            .expect("the stock config opens")
            .archive
            .is_none(),
        "the tier is off by default, so nothing is opened"
    );
    cfg.store.archive.enabled = true;
    let opened = boot::open_store(&cfg)
        .await
        .expect("an enabled archive tier opens");
    assert!(
        opened.archive.is_some(),
        "[store.archive].enabled must attach a LedgerArchive on the SPLIT root"
    );
    assert!(
        cfg.server.data_dir.join(&cfg.store.archive.dir).is_dir(),
        "the tier lives under [server].data_dir/{}",
        cfg.store.archive.dir
    );

    let _ = std::fs::remove_dir_all(&cfg.server.data_dir);
}

/// The other entry point for the same knob: a caller who brought their OWN
/// store never reaches [`boot::open_store`], so `[store.archive]` composes
/// nothing and schedules nothing — and WS04-S2 made that branch SAY so.
///
/// This is the row the coverage table exists for. A knob that works through one
/// entry point and silently does nothing through another is the exact shape
/// this workstream abolishes, and the only observable of "said out loud" is the
/// log line, so the log is what this reads.
///
/// The warn is emitted on the thread that drives `serve_with_store`'s future to
/// the bind point, which is this test's own server thread under its own scoped
/// subscriber. Both log readers use `capture_dispatch`, so parallel boot
/// callsites remain visible even when a sibling first reaches them uncaptured.
#[tokio::test]
async fn a_caller_supplied_store_says_the_archive_tier_is_ignored() {
    let mut cfg = stock_config("archive-ignored");
    cfg.store.archive.enabled = true;
    let data_dir = cfg.server.data_dir.clone();
    let store: Arc<dyn ObjectStore> = Arc::new(InMemoryStore::new());
    let capture = Capture::default();
    let sink = capture.clone();
    let (bound_tx, bound_rx) = tokio::sync::oneshot::channel();
    let (done_tx, done_rx) = std::sync::mpsc::channel();

    // `serve`'s future is not `Send`, so the server gets its own thread and its
    // own runtime — the same rig the other split-process cases boot through.
    std::thread::spawn(move || {
        let runtime = tokio::runtime::Builder::new_multi_thread()
            .enable_all()
            .build()
            .unwrap();
        let dispatch = capture_dispatch(sink, tracing::Level::WARN);
        let served = runtime.block_on(
            mush_server::serve_with_store(cfg, Some(bound_tx), Some(store))
                .with_subscriber(dispatch),
        );
        let _ = done_tx.send(served);
    });
    let endpoint = tokio::time::timeout(Duration::from_secs(60), bound_rx)
        .await
        .expect("the split server bound its socket")
        .expect("the bound endpoint");

    let logged = capture.text();
    assert!(
        logged.contains("[store.archive].enabled is ignored on this boot"),
        "a caller-supplied store disarms the archive tier, and the boot must say so \
         rather than leave an operator watching a ledger that never stops growing; \
         the boot logged: {logged}"
    );

    // The operator shutdown over a link ends the server (a link's EOF no
    // longer does, doc 33 GG.2), so the thread and its scratch dir go away.
    let (reader, mut writer) = mush_ipc::connect(&endpoint).await.unwrap();
    mush_ipc::write_frame(
        &mut writer,
        &mush_ipc::ToServer::Hello {
            proto: mush_ipc::IPC_VERSION,
            min_proto: mush_ipc::IPC_MIN_PROTO,
        },
    )
    .await
    .unwrap();
    mush_ipc::write_frame(
        &mut writer,
        &mush_ipc::ToServer::Control(mush_core::ControlMsg::Shutdown),
    )
    .await
    .unwrap();
    let _ = done_rx.recv_timeout(Duration::from_secs(60));
    drop(reader);
    drop(writer);
    let _ = std::fs::remove_dir_all(&data_dir);
}

// ---- 8: one composition root, across the whole fork ------------------------

/// `Engine::compose_modules(` and `panel_feeds()` each appear EXACTLY ONCE
/// across the four files that boot a world: `mush-server/src/{lib,boot}.rs` and
/// `mushd/src/{main,boot}.rs`.
///
/// Two transcriptions of one boot do not disagree loudly — they disagree by
/// omission, which is how the all-in-one came to run a world with no decision
/// key ring while the split half ran one with it, and how the split half came to
/// advertise a hello manifest the all-in-one assembled differently. `mushd`'s
/// own suite makes the narrower claim (`boot_composition.rs`: mushd re-states
/// nothing); this one counts the whole fork, so a SECOND composition or a second
/// manifest assembly cannot land on either side.
///
/// Scoped to exactly these four files and no wider on purpose:
/// `mush-contract-tests/tests/ci_policy/legacy_handler_allowlist.rs` legitimately
/// hand-builds compositions through `Engine::compose_modules`, and a widened
/// tripwire would trip on a test that is doing the right thing.
#[test]
fn the_composition_root_is_stated_once_across_the_fork() {
    const FILES: [(&str, &str); 4] = [
        (
            "crates/mush-server/src/boot.rs",
            include_str!("../../src/boot.rs"),
        ),
        (
            "crates/mush-server/src/lib.rs",
            include_str!("../../src/lib.rs"),
        ),
        (
            "crates/mushd/src/boot.rs",
            include_str!("../../../mushd/src/boot.rs"),
        ),
        (
            "crates/mushd/src/main.rs",
            include_str!("../../../mushd/src/main.rs"),
        ),
    ];
    for needle in ["Engine::compose_modules(", "panel_feeds()"] {
        let sites: Vec<String> = FILES
            .iter()
            .filter(|(_, src)| src.contains(needle))
            .map(|(name, src)| format!("{name} x{}", src.matches(needle).count()))
            .collect();
        let total: usize = FILES
            .iter()
            .map(|(_, src)| src.matches(needle).count())
            .sum();
        assert_eq!(
            total, 1,
            "`{needle}` must be stated exactly once across the fork's four boot \
             files, in crates/mush-server/src/boot.rs; found it at {sites:?}. A \
             second site is the world boot being transcribed again, and the two \
             will drift by omission exactly as they did before WS04-S0"
        );
        assert_eq!(
            sites,
            ["crates/mush-server/src/boot.rs x1"],
            "`{needle}`'s one home is the shared root"
        );
    }
}

// ---- 9: the world task's dependencies (16b cut AC.1) -------------------------

/// The one production constructor hands the world task the booted engine's own
/// LLM service, the booted staff queue and the caller's metrics registry — the
/// three identities 16c `B-82` was about.
///
/// The split half used to build its deps as throwaway in-memory ones and
/// overwrite five fields, never `llm`, so every LLM-backed
/// `Effect::ModuleAsync` on the production shape met no service while the
/// all-in-one, which hand-built the struct with the service in it, ran them.
/// (The `metrics` identity cannot fail on its own — it is the constructor's
/// argument — which is why the next case pins the one registry at the source.)
#[tokio::test]
async fn the_production_deps_carry_the_booted_mind_and_one_registry() {
    let fx = boot_fixture("deps", |_| {}).await;
    let metrics = Arc::new(mush_config::metrics::Metrics::new());
    let deps = mush_server::world_task::ServerDeps::production(
        &fx.booted,
        Arc::new(InMemoryStore::new()),
        Arc::new(mush_config::ipguard::IpGuard::new()),
        Arc::clone(&metrics),
        QuarantineSpool::in_memory(),
        Vec::new(),
    );
    assert!(
        Arc::ptr_eq(
            deps.llm
                .as_ref()
                .expect("production always carries the booted service"),
            &fx.booted.llm
        ),
        "the world task's effect dispatcher must run against the service the \
         modules were composed with: 16c B-82"
    );
    assert!(
        Arc::ptr_eq(&deps.staff, &fx.booted.staff),
        "the world loop must drain the booted staff queue, or `@boot` enqueues \
         onto an orphan"
    );
    assert!(
        Arc::ptr_eq(&deps.metrics, &metrics),
        "one registry for the sink and the world loop"
    );
    assert!(
        deps.outbox_adapters.is_empty(),
        "the constructor adds no outbox adapter the caller did not hand it"
    );
}

/// Both binaries build their world task's deps through
/// `ServerDeps::production`, neither hand-builds the struct nor starts from the
/// throwaway in-memory deps, and the split root makes ONE metrics registry.
///
/// Plain `str::matches`, so comments count — deliberately: neither root may
/// spell the needles even in prose, which is what keeps this tripwire a count
/// and not a parser. 16c `B-82` was the two roots transcribing one struct and
/// disagreeing by omission (the split half never set `llm`); a hand-built
/// struct on either side, or a second registry, is that bug coming back the
/// same way. The registry count reads only the production half of `lib.rs`
/// (the text before its first `#[cfg(test)]`, the split
/// `world_task.rs`'s `e7c2_b1_both_ingresses_call_one_five_step_function`
/// makes): its test module legitimately builds registries of its own.
#[test]
fn both_binaries_build_their_deps_through_the_production_constructor() {
    const ROOTS: [(&str, &str); 2] = [
        (
            "crates/mush-server/src/lib.rs",
            include_str!("../../src/lib.rs"),
        ),
        (
            "crates/mushd/src/main.rs",
            include_str!("../../../mushd/src/main.rs"),
        ),
    ];
    for (name, src) in ROOTS {
        assert_eq!(
            src.matches("ServerDeps::production(").count(),
            1,
            "{name} must build its world task's deps through \
             `ServerDeps::production` exactly once (16b cut AC.1): a root that \
             builds them any other way is 16c B-82 coming back by omission"
        );
        assert_eq!(
            src.matches("ServerDeps::in_memory()").count(),
            0,
            "{name} must not start production's deps from the throwaway \
             in-memory ones: overwriting fields one by one is how the split half \
             lost its LLM service (16c B-82)"
        );
        assert_eq!(
            src.matches("ServerDeps {").count(),
            0,
            "{name} must not hand-build `ServerDeps`: a hand-built struct on \
             either side is 16c B-82 coming back by omission"
        );
    }
    let production_half = ROOTS[0].1.split("#[cfg(test)]").next().unwrap_or("");
    assert_eq!(
        production_half.matches("Metrics::new()").count(),
        1,
        "crates/mush-server/src/lib.rs's production half must make exactly one \
         metrics registry — the one the `SocketSink`, the writer, the reader, the \
         archive pass and the world loop share (16b cut AC.1, 16c B-82); a second \
         is two registries by accident, the shape the old code only avoided by \
         chance"
    );
}
