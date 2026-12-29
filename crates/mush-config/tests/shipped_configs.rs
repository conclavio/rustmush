//! WS25-S3: the shipped instance template renders a WHOLE config, and the
//! shipped example cannot drift away from it.
//!
//! A missing section silently takes compiled-in defaults the operator never
//! saw. Every instance now renders `deploy/instance/mushd.toml.tmpl`, so this
//! gate holds that common deployment lane to its documented configuration:
//!
//! - every section in `REQUIRED_SECTIONS` is declared in the rendered file;
//!   deployment choices and live simulator keys are explicitly present;
//! - a `__PLACEHOLDER__` with no line in `instance.env` fails here rather than
//!   installing a config with `__START_ROOM__` in it;
//! - `[ipc].listen` cannot be the port `[store].redis_url` already holds — the
//!   WS08-S13 refusal, exercised over the real template rather than a fixture;
//! - each box's `[onboarding]` is the shape that box CHOSE, which is not the
//!   same shape for all of them (see [`Onboarding`]);
//! - the deploy-time `EXTERNAL_IP` marker is substituted before a render and is
//!   in nothing after one — and, so that rule is not a check on itself, the
//!   unresolved render really does produce an SSH listener nothing can bind;
//! - each box's `[web]` table is the shape that box CHOSE — native TLS on the
//!   external address, or plain HTTP on loopback behind a TLS-terminating
//!   reverse proxy on the same box, trusting that proxy's `X-Forwarded-For`
//!   (see [`WebShape`]);
//! - and `mushd.toml.example` declares exactly the template's section set, so a
//!   section added to one and forgotten in the other is a red test.
//!
//! Cut L removed the unused hand-written dev2 lane; dev2 came back as a render
//! of the same template (deploy/dev2/instance.env) and sits in [`SHIPPED`]
//! beside dev1. A further instance joins the same way when committed.

use std::collections::{BTreeMap, BTreeSet};
use std::net::{IpAddr, SocketAddr};
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};

use mush_config::config::{Config, ConfigError, LogFormat};

/// The ten sections absent from the box this template exists to fix.
/// `[tacsim.recovery]` rides along as the sub-block `[tacsim]` gained after
/// those boxes were written, and which `mushd.toml.example` had already drifted
/// past; `[tacsim.economy]` and the eight combat blocks of 16b cut G are later
/// additions held to the same rule. The count in the prose above is about the
/// deployed boxes' history, not the length of this list.
const REQUIRED_SECTIONS: &[&str] = &[
    "log",
    "store.archive",
    "offers",
    "resolution",
    "discord",
    "economy",
    "weather",
    "worldgen",
    "onboarding",
    "npc",
    "tacsim",
    "tacsim.time",
    "tacsim.time.ephemeris",
    "tacsim.recovery",
    "tacsim.economy",
    // 16b cut G — the combat arena's five blocks, three of them with their own
    // sub-tables. Doc 16 §7's Configuration paragraph requires all of them in
    // the example and the instance template.
    "tacsim.arena",
    "tacsim.arena.tempo",
    "tacsim.arena.intents",
    "tacsim.arena.ledger",
    // 16b cut N.1 added the block and did not add the row; 16b cut F.4 did.
    "tacsim.arena.reflex",
    "tacsim.match",
    "tacsim.sensors",
    "tacsim.resolution",
    "tacsim.harness",
];

/// What a box's `[onboarding]` block is FOR. The shipped instances deliberately
/// differ here, so "the start rooms are not Limbo" cannot be one rule for all of
/// them — it is the REFERENCE instance's rule, and a box with the other shape
/// gets the assertion that matches its own design instead.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum Onboarding {
    /// The reference instance: chargen is gated behind staff approval, and the
    /// two start rooms are rooms the operator digs before opening. Neither may
    /// be Limbo — the bootstrap room seeded beside God, reserved from housing,
    /// and not a place to open a game — and they may not be the same room, or
    /// the gate holds unapproved characters nowhere.
    Gated,
    /// No gate at all: `chargen_required = false` with BOTH rooms Limbo. This
    /// is not a half-configured `Gated` — it is `mush_core::OnboardingConfig`'s
    /// all-default form, written up in `crates/mush-core/src/onboarding.rs` as
    /// "the gate always passes, the hook never fires, the spawn move is a no-op,
    /// and approval moves no one — exactly the pre-onboarding behaviour". It is
    /// the right answer on a box with no approval staff whose starter area hangs
    /// straight off Limbo, which is dev1.
    Open,
}

/// How a box's `[web]` listener meets the internet. Three instance.env keys
/// (`WEB_BIND`, `WEB_TLS`, `WEB_TRUSTED_PROXIES`) render it, and the two shapes
/// they are meant to produce differ in every live line of the table — so a box
/// that mixed them (loopback with a cert, or a public bind that trusts a
/// forwarded header) is a box nobody chose, and this is where it is caught.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum WebShape {
    /// The gateway terminates HTTPS itself: `listen` is the SAME external
    /// address `[ssh].listen` uses, `tls` names a cert and a key, and nothing
    /// is trusted about `X-Forwarded-For` because nothing is in front.
    NativeTls,
    /// A TLS-terminating reverse proxy on the SAME box (Caddy on dev1/dev2):
    /// `listen` is loopback, there is no `tls` key at all (plain HTTP — not a
    /// `tls` pointing at files nobody reads), and `trusted_proxies` is
    /// non-empty and entirely loopback, so the client address behind bans and
    /// the auth rate limit is the proxy's header and not the proxy — and no
    /// peer other than the box itself can ever be believed about it.
    BehindLoopbackProxy,
}

/// One shipped `instance.env`, and the claims that are ITS rather than the
/// template's. A knob a box is free to choose does not belong in a rule applied
/// to every box; it belongs here, next to the box that chose it.
struct ShippedInstance {
    /// The env file, relative to the repository root.
    env: &'static str,
    /// The `[log].format` this box renders, and it must be one
    /// `mush_config::config::LogCfg::format` actually knows: an unrecognised
    /// value degrades to `pretty` with a line on stderr rather than refusing the
    /// boot, so a typo here is a box that is not logging the way its operator
    /// believes. `json` is for a box with a log shipper; `pretty` is for a box
    /// whose operator reads `journalctl` by eye.
    log_format: &'static str,
    /// The onboarding shape this box chose.
    onboarding: Onboarding,
    /// The IC seconds per real second this box renders into `[game].ic_ratio`.
    /// A clock a box is free to choose belongs beside the box, not in a rule
    /// applied to every box; 16b cut AC.2 made it a key so the render stops
    /// reverting it.
    ic_ratio: u32,
    /// The IC date and time at unix 0 this box renders into `[game].ic_epoch`,
    /// as the parsed config carries it — the quotes are the template's.
    ic_epoch: &'static str,
    /// The `[web]` shape this box chose.
    web: WebShape,
    /// Doc 44 cut MW.1: whether this box's `MINDS_LAUNCH` switch is on. On,
    /// `render.sh` writes `[tacsim.minds].launch_path` live once the box's
    /// launch document exists; the dev boxes run the mind market (Q-44-3).
    minds_launch: bool,
    /// Doc 44 cut MW.1 (Q-44-41): the `[tacsim.minds].registry_pulse_ms` this
    /// box runs. An empty `REGISTRY_PULSE_MS` leaves the template's commented
    /// line alone, which is the server's 1,000; a dev box renders 50.
    registry_pulse_ms: u64,
    /// Doc 44 cut MW.1 (Q-44-7): the `[tacsim.field].raid_director` this box
    /// renders. On for the dev boxes, which nobody staffs.
    raid_director: bool,
    /// Doc 44 cut MW.18 (Q-44-47): the `[npc].wake_majors` this box renders. On
    /// for the dev boxes, whose wiped worlds create the major NPCs enabled.
    wake_majors: bool,
    /// The lode test: the `[tacsim.surface].trial_site` this box renders. An
    /// empty `SURFACE_TRIAL_SITE` leaves the template's line commented.
    trial_site: Option<&'static str>,
}

/// The shipped parameterisations. 16b cut R-b: one game — the Shadowrun env left
/// with its ruleset, and the disabled-`[tacsim]` branch it used to exercise is
/// rendered by `mush-server`'s `provisioning_smoke` from the reference env with
/// `TACSIM_ENABLED` overridden. 16b cut F.5 added dev1, the first DEPLOYED box
/// to be a render rather than a hand-written file.
const SHIPPED: &[ShippedInstance] = &[
    ShippedInstance {
        env: "deploy/instance/instance.env.example",
        log_format: "json",
        onboarding: Onboarding::Gated,
        ic_ratio: 1,
        ic_epoch: "2020-01-01 00:00",
        web: WebShape::NativeTls,
        minds_launch: false,
        registry_pulse_ms: 1_000,
        raid_director: false,
        wake_majors: false,
        trial_site: None,
    },
    ShippedInstance {
        env: "deploy/dev1/instance.env",
        log_format: "pretty",
        onboarding: Onboarding::Open,
        // The owner's clock of 2026-10-18 (doc 18 R10, commit 29230ff5): at rate 24 from
        // this epoch the fresh store read 2351-05-13 06:00 at 2026-10-19T03:00Z — the lane's
        // epoch, one IC day per real hour. (Before: rate 4 from 2123-01-19 11:15, 16c T-88.)
        ic_ratio: 24,
        ic_epoch: "0987-04-20 06:00",
        // Caddy on conclav.io since 2026-10-31 (deploy/README.md → "Behind Caddy").
        web: WebShape::BehindLoopbackProxy,
        // Doc 44 (Q-44-3, Q-44-41, Q-44-7, Q-44-47): the mind market, the fast
        // Registry, the raid director and the major NPCs, on both dev boxes.
        minds_launch: true,
        registry_pulse_ms: 50,
        raid_director: true,
        wake_majors: true,
        trial_site: Some("ahuna_port"),
    },
    ShippedInstance {
        env: "deploy/dev2/instance.env",
        log_format: "pretty",
        onboarding: Onboarding::Open,
        // The same lane as dev1: both boxes run the gateway generations on the
        // same clock (deploy plan of 2026-10-31).
        ic_ratio: 24,
        ic_epoch: "0987-04-20 06:00",
        web: WebShape::BehindLoopbackProxy,
        minds_launch: true,
        registry_pulse_ms: 50,
        raid_director: true,
        wake_majors: true,
        trial_site: None,
    },
];

/// The value `EXTERNAL_IP` carries in a committed `instance.env` that resolves
/// its address at deploy time. It is a MARKER, not an address: both dev1 deploy
/// scripts rewrite the whole line with the source IP of the box's default route
/// before they render, because the box's address is not a fact about the
/// repository and a committed address is one nobody notices has gone stale.
const DEPLOY_TIME_MARKER: &str = "auto";

/// What a test substitutes where the deploy substitutes the real address — RFC
/// 5737 TEST-NET-3, which is documentation-only and routes nowhere.
const DOCUMENTATION_IP: &str = "203.0.113.10";

fn repo_root() -> PathBuf {
    Path::new(env!("CARGO_MANIFEST_DIR")).join("..").join("..")
}

fn read(path: &Path) -> String {
    std::fs::read_to_string(path).unwrap_or_else(|e| panic!("cannot read {}: {e}", path.display()))
}

/// The uncommented TOML table headers a config declares, in file order.
/// `[[array.of.tables]]` and commented-out headers are deliberately excluded:
/// they are documentation, not a section the server reads.
fn declared_sections(text: &str) -> Vec<String> {
    text.lines()
        .filter_map(|line| {
            let rest = line.strip_prefix('[')?;
            if rest.starts_with('[') {
                return None;
            }
            let name = rest.split_once(']')?.0;
            Some(name.trim().to_string())
        })
        .collect()
}

/// The part of a line the deploy's completeness check looks at: everything
/// before the first `#`. `grep -n '^[^#]*__'` in deploy/README.md, in the
/// template's own header and in `deploy/instance/render.sh` IS this function;
/// every placeholder rule below goes through it so the shell and the test cannot
/// drift apart.
fn live(line: &str) -> &str {
    line.split('#').next().unwrap_or("")
}

/// Parse an `instance.env` into its `KEY=value` pairs.
fn parse_env(text: &str) -> Vec<(String, String)> {
    text.lines()
        .map(str::trim)
        .filter(|l| !l.is_empty() && !l.starts_with('#'))
        .filter_map(|l| l.split_once('='))
        .map(|(k, v)| (k.trim().to_string(), v.trim().to_string()))
        .collect()
}

/// The substitution half of the render: every `__KEY__` token replaced by that
/// key's value from `instance.env`, and nothing else. Until doc 44 cut MW.1 this
/// was the whole render, and with `MINDS_LAUNCH` off and the other
/// [`RENDER_KEYS`] empty it still is, byte for byte ([`render`]).
fn substitute(template: &str, env: &[(String, String)]) -> String {
    let mut out = template.to_string();
    for (key, value) in env {
        out = out.replace(&format!("__{key}__"), value);
    }
    out
}

/// The `instance.env` keys `deploy/instance/render.sh` reads for itself (doc 44
/// cut MW.1, and the lode test). None is a `__TOKEN__`: each decides whether a
/// commented line of the template is rendered live.
const RENDER_KEYS: &[&str] = &["MINDS_LAUNCH", "REGISTRY_PULSE_MS", "SURFACE_TRIAL_SITE"];

/// Whether the box's launch document, `<DATA_DIR>/launch.json`, is on disk when
/// the render runs. `render.sh` tests the file; a test says which it means.
#[derive(Clone, Copy, PartialEq, Eq, Debug)]
enum LaunchDocument {
    /// A fresh or wiped store: no document yet.
    Absent,
    /// `deploy/instance/launch-bringup.py` has written it.
    Written,
}

fn env_value<'a>(env: &'a [(String, String)], key: &str) -> &'a str {
    env.iter()
        .find(|(k, _)| k == key)
        .map_or("", |(_, v)| v.as_str())
}

/// Make the one line of `text` that `matches` read `live`. Exactly one line
/// must match, which is `render.sh`'s `uncomment_line` rule: a template whose
/// minds block was reworded is a refusal, not a silently commented launch.
fn uncomment_line(text: &str, matches: impl Fn(&str) -> bool, live: &str) -> String {
    let hits = text.lines().filter(|l| matches(l)).count();
    assert_eq!(
        hits, 1,
        "the template must carry exactly one commented line to render as {live:?}"
    );
    let mut out = String::with_capacity(text.len() + live.len());
    for line in text.split_inclusive('\n') {
        let body = line.strip_suffix('\n').unwrap_or(line);
        if matches(body) {
            out.push_str(live);
            if line.ends_with('\n') {
                out.push('\n');
            }
        } else {
            out.push_str(line);
        }
    }
    out
}

/// Render the template exactly as `deploy/instance/render.sh` does: the
/// substitution, then the keys the script reads for itself.
///
/// - `MINDS_LAUNCH=on` with the launch document written: the `[tacsim.minds]`
///   header and the `launch_path` line go live, the path
///   `<DATA_DIR>/launch.json`. On with no document, or off (or empty): the line
///   stays the template's comment. Anything else is a refusal.
/// - `REGISTRY_PULSE_MS` not empty: the header and the `registry_pulse_ms` line
///   go live with that number.
/// - `SURFACE_TRIAL_SITE` not empty: the `trial_site` line of
///   `[tacsim.surface]` goes live with that port entry.
fn render(template: &str, env: &[(String, String)], document: LaunchDocument) -> String {
    let mut out = substitute(template, env);
    let launch_live = match env_value(env, "MINDS_LAUNCH") {
        "" | "off" => false,
        "on" => document == LaunchDocument::Written,
        other => panic!("MINDS_LAUNCH must be on or off, got {other:?}"),
    };
    let pulse = env_value(env, "REGISTRY_PULSE_MS");
    assert!(
        pulse.chars().all(|c| c.is_ascii_digit()),
        "REGISTRY_PULSE_MS must be empty or a number, got {pulse:?}"
    );
    if launch_live || !pulse.is_empty() {
        out = uncomment_line(&out, |l| l == "# [tacsim.minds]", "[tacsim.minds]");
    }
    if launch_live {
        let data_dir = env_value(env, "DATA_DIR");
        assert!(!data_dir.is_empty(), "MINDS_LAUNCH=on needs DATA_DIR");
        out = uncomment_line(
            &out,
            |l| l.starts_with("# launch_path = "),
            &format!("launch_path = \"{data_dir}/launch.json\""),
        );
    }
    if !pulse.is_empty() {
        out = uncomment_line(
            &out,
            |l| l.starts_with("# registry_pulse_ms = "),
            &format!("registry_pulse_ms = {pulse}"),
        );
    }
    let trial_site = env_value(env, "SURFACE_TRIAL_SITE");
    if !trial_site.is_empty() {
        out = uncomment_line(
            &out,
            |l| l.starts_with("# trial_site = "),
            &format!("trial_site = \"{trial_site}\""),
        );
    }
    out
}

/// Render one shipped instance and hand back the rendered text alongside the
/// parsed config, having first proved the render was complete.
fn rendered_instance(instance: &ShippedInstance) -> (String, Config) {
    let root = repo_root();
    let env_file = instance.env;
    let template = read(&root.join("deploy/instance/mushd.toml.tmpl"));
    let mut env = parse_env(&read(&root.join(env_file)));

    // The deploy's own first step, in one line: the address is resolved into
    // the installed copy of instance.env, and only then is anything rendered.
    for (key, value) in &mut env {
        if key == "EXTERNAL_IP" && value == DEPLOY_TIME_MARKER {
            *value = DOCUMENTATION_IP.to_string();
        }
    }
    // A shipped env is rendered the way a deploy onto a fresh store renders
    // it: no launch document yet, so `launch_path` is commented whatever
    // `MINDS_LAUNCH` says (doc 44 cut MW.1). The written-document render has
    // its own test below.
    let text = render(&template, &env, LaunchDocument::Absent);

    // A key in the template with no line in instance.env would otherwise
    // install a config containing the literal `__START_ROOM__`, which parses as
    // a string where an integer belongs — or, worse, as a plausible-looking
    // path. Name the offenders.
    //
    // The rule is deliberately the deploy's rule, character for character:
    // `grep -n '^[^#]*__'`, i.e. a token in the part of the line before any
    // `#`. The template's own header spells the mechanism out with `__KEY__`
    // tokens, so both sides must exempt comments — and they must exempt the
    // SAME lines, or the shell declares a good render incomplete (or worse,
    // passes a bad one) while this test disagrees.
    let leftovers: Vec<&str> = text.lines().filter(|l| live(l).contains("__")).collect();
    assert!(
        leftovers.is_empty(),
        "{env_file} leaves placeholders unrendered: {leftovers:?}"
    );

    // ...and the deploy-time marker is not a placeholder the grep above can
    // see, so it gets its own rule. `auto` reaching a rendered config means
    // `[ssh].listen = "auto:6789"`, which no preflight refuses — the symptom
    // would be a box that comes up and answers on no port at all.
    let stragglers: Vec<&str> = text
        .lines()
        .filter(|l| live(l).contains(DEPLOY_TIME_MARKER))
        .collect();
    assert!(
        stragglers.is_empty(),
        "{env_file}: the deploy-time marker {DEPLOY_TIME_MARKER:?} reached the \
         rendered config: {stragglers:?}"
    );

    // One directory per CALL, not per process: these tests run as parallel
    // threads in a single binary and three of them render the same env file, so
    // a path keyed only on the file name would have one thread deleting the
    // config another was about to load — and `Config::load` answers a missing
    // file with `Config::default()` (config.rs, the NotFound arm), which is the
    // silent-default failure this whole step exists to close. It must never be
    // the thing that answers here.
    static RENDER: AtomicU64 = AtomicU64::new(0);
    let dir = std::env::temp_dir().join(format!(
        "mush-tmpl-{}-{}-{}",
        env_file.replace(['/', '\\', '.'], "_"),
        std::process::id(),
        RENDER.fetch_add(1, Ordering::Relaxed)
    ));
    std::fs::create_dir_all(&dir).unwrap();
    let path = dir.join("mushd.toml");
    std::fs::write(&path, &text).unwrap();
    assert!(
        path.is_file(),
        "{env_file}: the rendered config vanished before it was loaded, so \
         Config::load would have answered with compiled-in defaults"
    );
    let cfg = Config::load(&path)
        .unwrap_or_else(|e| panic!("the rendered {env_file} config does not parse: {e}"));
    // Only what this call created.
    let _ = std::fs::remove_dir_all(&dir);

    (text, cfg)
}

#[test]
fn the_template_declares_every_section_the_deployed_boxes_lack() {
    for instance in SHIPPED {
        let env_file = instance.env;
        let (text, cfg) = rendered_instance(instance);
        let declared: BTreeSet<String> = declared_sections(&text).into_iter().collect();
        for section in REQUIRED_SECTIONS {
            assert!(
                declared.contains(*section),
                "{env_file}: [{section}] is one of the sections the deployed \
                 boxes omit; the template must declare it, not default it"
            );
        }

        // Declared is not enough: a section written with the value it would
        // have taken by omission documents nothing. Each of these differs from
        // `Config::default()`, so the assertion fails if the block is ever
        // reduced to a header.
        let defaults = Config::default();
        assert!(
            cfg.log.file,
            "{env_file}: [log].file must be on (rotated copies survive a volatile journal)"
        );
        assert_ne!(
            cfg.log.file, defaults.log.file,
            "{env_file}: [log] is the default block again"
        );
        // The FORMAT is the box's to choose — `json` for a box with a log
        // shipper, `pretty` for a box read by eye — so it is asserted against
        // that box's declared choice rather than against one global value. What
        // is NOT the box's to choose is whether the value means anything:
        // `LogCfg::format` recognises exactly two strings and degrades anything
        // else to `Pretty` with a line on stderr, which is a box logging in a
        // format its operator did not pick.
        assert_eq!(
            cfg.log.format, instance.log_format,
            "{env_file}: [log].format is not the format this box chose"
        );
        let intended = match instance.log_format {
            "json" => LogFormat::Json,
            "pretty" => LogFormat::Pretty,
            other => panic!("{env_file}: {other:?} is not a format LogCfg::format knows"),
        };
        assert_eq!(
            cfg.log.format(),
            intended,
            "{env_file}: [log].format does not survive LogCfg::format, so this \
             box is logging in a format nobody chose"
        );
        assert!(
            cfg.store.archive.enabled,
            "{env_file}: [store.archive] must be ENABLED — WS04-S1/S2's \
             LedgerArchive tier is opened by this key and nothing else"
        );
        assert!(
            !defaults.store.archive.enabled,
            "the archive default must stay off, or this assertion proves nothing"
        );

        // [offers]/[resolution] provision two DIFFERENT private key families
        // under the instance data root, rather than letting first boot create
        // them wherever the process happened to be.
        let offers = cfg.offers.key_dir.as_ref().expect("[offers].key_dir");
        let resolution = cfg
            .resolution
            .key_dir
            .as_ref()
            .expect("[resolution].key_dir");
        assert_ne!(
            offers, resolution,
            "{env_file}: the key families must not share a directory"
        );
        // Doc 20 cut SM.1: the geology key family is a third private directory the template
        // names (it has no default — absent, the mining layer reads disabled), distinct from
        // both protocol families and under the same data root.
        let geology = cfg
            .tacsim
            .geology
            .key_dir
            .as_ref()
            .expect("[tacsim.geology].key_dir");
        assert_ne!(
            offers, geology,
            "{env_file}: the geology family must not share the offers directory"
        );
        assert_ne!(
            resolution, geology,
            "{env_file}: the geology family must not share the resolution directory"
        );
        for dir in [offers, resolution, geology] {
            assert!(
                dir.starts_with(&cfg.server.data_dir),
                "{env_file}: {} must live under [server].data_dir {}",
                dir.display(),
                cfg.server.data_dir.display()
            );
        }

        // The raw sections are opaque here, but "declared with content" is
        // exactly what distinguishes them from the empty-table default.
        for (name, raw) in [
            ("discord", &cfg.discord),
            ("web", &cfg.web),
            ("llm", &cfg.llm),
        ] {
            let table = raw
                .as_table()
                .unwrap_or_else(|| panic!("[{name}] is not a table"));
            assert!(
                !table.is_empty(),
                "{env_file}: [{name}] is the empty default"
            );
        }
    }
}

/// Live boot-read numbers must be written even when they equal the defaults.
/// Parsing alone cannot distinguish an omitted knob from an intentional value.
///
/// **16b cut Z.1** (16c N6) put `[tacsim.arena].squad_size` on this list: its
/// default is the shipped four, so the parsed-value assertion in
/// `q7_the_rendered_instances_field_machines_and_the_example_does_not` reads
/// four whether or not either file writes the key, and only the raw table can
/// tell an operator's written lance from a compiled-in one.
///
/// **16b cut AF.1** (16c N16) put `[tacsim.arena].snapshot_ms` here on the same
/// precedent: an integer knob with an operator meaning — `0` is the kill switch
/// that makes a restart void every running match — whose default is the shipped
/// five seconds, so only the raw table tells a written cadence from a compiled
/// one.
#[test]
fn live_ground_sky_and_path_keys_are_explicit_in_every_shipped_config() {
    let mut configs = vec![(
        "mushd.toml.example",
        read(&repo_root().join("mushd.toml.example")),
    )];
    for instance in SHIPPED {
        configs.push((instance.env, rendered_instance(instance).0));
    }
    for (name, text) in configs {
        let raw: toml::Value = toml::from_str(&text).expect("shipped config parses");
        for (path, expected) in [
            ("tacsim.ground_cell_cm", 1000),
            ("tacsim.time.ephemeris.epoch", 0),
            // Doc 19 cut A.6 (§8; doc 18 Q-18-37): the shipped sky moves at real
            // motion; the Rust default stays 0 for the tree's pinned figures.
            ("tacsim.time.ephemeris.rate", 1000),
            ("atlas.path_max_cells", 4096),
            ("tacsim.arena.squad_size", 4),
            // 16b cut AF.1: the snapshot cadence, and its kill switch at `0`.
            ("tacsim.arena.snapshot_ms", 5000),
            // 16b cut AE.3: `[tacsim.arena].max_units_by_class` is deliberately NOT
            // here — it is a map with a compiled default, like `[tacsim.arena.tempo]`'s
            // keys, not an integer knob, and the example writes it while the untouched
            // template does not; its parsed value is asserted beside `squad_size`'s.
        ] {
            let mut found = Some(&raw);
            for key in path.split('.') {
                found = found.and_then(|value| value.get(key));
            }
            assert_eq!(
                found.and_then(toml::Value::as_integer),
                Some(expected),
                "{name}: {path} must be explicit"
            );
        }
    }
}

/// **Doc 20 cut SM.10 (§9.4; lead ruling 9)**: `[tacsim.surface].registry_interlock` is the
/// boolean `true`, written out, in every shipped config — the example and every rendered
/// instance. A new test because the list above is integers only; the host refuses `false` at
/// boot, so an omitted key would silently take a default no operator wrote.
#[test]
fn live_surface_interlock_is_true_in_every_shipped_config() {
    let mut configs = vec![(
        "mushd.toml.example",
        read(&repo_root().join("mushd.toml.example")),
    )];
    for instance in SHIPPED {
        configs.push((instance.env, rendered_instance(instance).0));
    }
    for (name, text) in configs {
        let raw: toml::Value = toml::from_str(&text).expect("shipped config parses");
        assert_eq!(
            raw.get("tacsim")
                .and_then(|tacsim| tacsim.get("surface"))
                .and_then(|surface| surface.get("registry_interlock"))
                .and_then(toml::Value::as_bool),
            Some(true),
            "{name}: [tacsim.surface].registry_interlock must be explicit and true"
        );
    }
}

/// The listeners a rendered instance advertises are ADDRESSES. This is the
/// other half of the deploy-time-marker rule: `rendered_instance` proves the
/// marker is gone, and this proves what replaced it is something a socket can
/// be bound to — neither `[ssh].listen` nor `[web].listen` is on any preflight
/// list, so a bad one is found by a box that comes up serving nothing.
#[test]
fn the_rendered_listeners_are_addresses() {
    for instance in SHIPPED {
        let env_file = instance.env;
        let (_, cfg) = rendered_instance(instance);
        cfg.ssh
            .listen
            .parse::<SocketAddr>()
            .unwrap_or_else(|e| panic!("{env_file}: [ssh].listen {:?}: {e}", cfg.ssh.listen));
        let web = cfg
            .web
            .get("listen")
            .and_then(toml::Value::as_str)
            .unwrap_or_else(|| panic!("{env_file}: [web].listen is missing"));
        web.parse::<SocketAddr>()
            .unwrap_or_else(|e| panic!("{env_file}: [web].listen {web:?}: {e}"));
    }
}

/// Each box's `[web]` table is the shape that box chose, in every live line of
/// it (see [`WebShape`]). The three keys that render it are free per box, so
/// like `[onboarding]` this is asserted against the box's own declaration and
/// not against one rule for all of them — but the two shapes must not be mixed
/// on any box: a loopback listener that still names a cert is a cert nobody
/// reads, and a public listener that trusts a forwarded header is a ban and a
/// rate limit any client can move onto someone else's address.
///
/// `[web]` is a raw `toml::Value` to mush-config; `mush-gateway --check-config`
/// and `mushd --check-config` deserialize it into `mush_net_web::WebConfig`
/// (and CI's provisioning job runs both over every render here), so what THIS
/// test adds is the shape, which no deserializer can know.
#[test]
fn the_web_listener_has_the_shape_its_box_chose() {
    for instance in SHIPPED {
        let env_file = instance.env;
        let (_, cfg) = rendered_instance(instance);
        let table = cfg
            .web
            .as_table()
            .unwrap_or_else(|| panic!("{env_file}: [web] is not a table"));
        let listen: SocketAddr = table
            .get("listen")
            .and_then(toml::Value::as_str)
            .unwrap_or_else(|| panic!("{env_file}: [web].listen is missing"))
            .parse()
            .unwrap_or_else(|e| panic!("{env_file}: [web].listen: {e}"));
        let ssh: SocketAddr = cfg
            .ssh
            .listen
            .parse()
            .unwrap_or_else(|e| panic!("{env_file}: [ssh].listen: {e}"));
        let proxies: Vec<IpAddr> = table
            .get("trusted_proxies")
            .and_then(toml::Value::as_array)
            .unwrap_or_else(|| panic!("{env_file}: [web].trusted_proxies is not an array"))
            .iter()
            .map(|v| {
                v.as_str()
                    .unwrap_or_else(|| {
                        panic!("{env_file}: [web].trusted_proxies entry {v} is not a string")
                    })
                    .parse::<IpAddr>()
                    .unwrap_or_else(|e| panic!("{env_file}: [web].trusted_proxies entry {v}: {e}"))
            })
            .collect();
        let tls = table.get("tls");

        match instance.web {
            WebShape::NativeTls => {
                assert_eq!(
                    listen.ip(),
                    ssh.ip(),
                    "{env_file}: a box that terminates TLS itself binds the web client \
                     on the SAME external address as SSH; it binds {listen}"
                );
                assert!(
                    !listen.ip().is_loopback(),
                    "{env_file}: a native-TLS web listener on loopback serves nobody"
                );
                let tls = tls
                    .and_then(toml::Value::as_table)
                    .unwrap_or_else(|| panic!("{env_file}: native TLS needs a [web].tls table"));
                for key in ["cert", "key"] {
                    assert!(
                        tls.get(key)
                            .and_then(toml::Value::as_str)
                            .is_some_and(|p| !p.is_empty()),
                        "{env_file}: [web].tls.{key} must name a file"
                    );
                }
                assert!(
                    proxies.is_empty(),
                    "{env_file}: nothing is in front of a native-TLS listener, so no \
                     peer may be believed about X-Forwarded-For; it trusts {proxies:?}"
                );
            }
            WebShape::BehindLoopbackProxy => {
                assert!(
                    listen.ip().is_loopback(),
                    "{env_file}: behind a proxy on the same box the web client binds \
                     loopback and nothing public; it binds {listen}"
                );
                assert!(
                    tls.is_none(),
                    "{env_file}: the proxy terminates TLS; a [web].tls key here is a \
                     cert nobody reads (and a gateway built without the tls feature \
                     refuses it): {tls:?}"
                );
                assert!(
                    !proxies.is_empty(),
                    "{env_file}: with no trusted proxy every web client is the proxy's \
                     address to the IP guard, so one address carries every ban and \
                     every auth rate-limit bucket"
                );
                for proxy in &proxies {
                    assert!(
                        proxy.is_loopback(),
                        "{env_file}: the proxy is on this box, so only loopback may be \
                         believed about who the client is; {proxy} is listed"
                    );
                }
            }
        }
    }
}

/// The marker rule inside [`rendered_instance`] is a check on a substitution
/// that has already happened, so on its own it can only ever say yes. This is
/// the negative control for it: render a committed env VERBATIM — the way a
/// hand re-render on the box does, with no deploy script resolving the line
/// first — and watch `auto` land in the SSH listener. (Only that one: the web
/// listener's address is its own key, `WEB_BIND`, since the boxes went behind
/// Caddy, and on every shipped box it is a literal address.)
///
/// What that proves is why the marker is guarded in three places and not one.
/// `[ssh].listen` is on no `--check-config` list, so the
/// unresolved render passes every preflight and installs a box that comes up
/// and answers on no port. The gates that actually stop it are the deploy
/// scripts' `grep -q "^EXTERNAL_IP=$EXT_IP$"` over the env they just wrote and
/// `deploy/instance/render.sh`'s refusal of a live `auto` in what it rendered;
/// this test is what stops the marker quietly ceasing to be load-bearing (an
/// `EXTERNAL_IP` that stopped feeding the listeners would make all three checks
/// vacuous and nothing else would notice).
#[test]
fn the_unresolved_deploy_time_marker_reaches_the_listeners() {
    let root = repo_root();
    let template = read(&root.join("deploy/instance/mushd.toml.tmpl"));
    let mut boxes_with_a_marker = 0;

    for instance in SHIPPED {
        let env_file = instance.env;
        let env = parse_env(&read(&root.join(env_file)));
        if !env
            .iter()
            .any(|(k, v)| k == "EXTERNAL_IP" && v == DEPLOY_TIME_MARKER)
        {
            continue;
        }
        boxes_with_a_marker += 1;

        let text = render(&template, &env, LaunchDocument::Absent);
        let listeners: Vec<&str> = text
            .lines()
            .map(str::trim)
            .filter(|l| live(l).contains(DEPLOY_TIME_MARKER))
            .filter(|l| live(l).trim_start().starts_with("listen"))
            .collect();
        assert!(
            !listeners.is_empty(),
            "{env_file}: rendering the committed env unresolved should put \
             {DEPLOY_TIME_MARKER:?} in the SSH listener, so that the deploy's \
             substitution and render.sh's refusal have something to be about; \
             it put it in {listeners:?}"
        );
        for listener in listeners {
            let value = listener
                .split_once('=')
                .expect("a listen line is a key = value")
                .1
                .trim()
                .trim_matches('"');
            assert!(
                value.parse::<SocketAddr>().is_err(),
                "{env_file}: {value:?} binds, so the marker is an address after \
                 all and this control proves nothing"
            );
        }
    }

    assert!(
        boxes_with_a_marker > 0,
        "no shipped instance.env carries EXTERNAL_IP={DEPLOY_TIME_MARKER:?} any \
         more, so the marker rule in rendered_instance guards nothing — drop it \
         with this test or restore the box that used it"
    );
}

/// The scripts that write an `instance.env` of their own, in a heredoc, and
/// render the shipped template against it. They are not in [`SHIPPED`] (their
/// values are shell variables, so there is nothing here to render), but they
/// owe the template the same thing a committed `instance.env` does: a line for
/// every key it names.
const SCRIPT_ENVS: &[&str] = &[
    "scripts/release-smoke.sh",
    "scripts/launch-bringup-acceptance.sh",
    // Doc 44 unit MW.19: the bot's minds lane stands its own instance up.
    "scripts/bot-minds-lane.sh",
];

/// A key added to the template needs a line in every script that renders it,
/// or `deploy/instance/render.sh` stops that script with `INCOMPLETE`. Doc 44
/// cut MW.1 added `__RAID_DIRECTOR__` and missed the release smoke's heredoc;
/// only the nightly runs that script, so no pull request's CI saw it and
/// main's dispatch failed on it (2026-11-12). This runs on every push.
#[test]
fn every_script_that_renders_the_template_names_every_key_it_carries() {
    let root = repo_root();
    let template = read(&root.join("deploy/instance/mushd.toml.tmpl"));
    let mut keys = BTreeSet::new();
    for line in template.lines() {
        // The deploy's own rule for where a token counts: before any `#`.
        let mut rest = live(line);
        while let Some(start) = rest.find("__") {
            let after = &rest[start + 2..];
            let Some(end) = after.find("__") else { break };
            keys.insert(&after[..end]);
            rest = &after[end + 2..];
        }
    }
    assert!(
        keys.contains("RAID_DIRECTOR")
            && keys.contains("START_ROOM")
            && keys.contains("WAKE_MAJORS"),
        "the template's live tokens were not read: {keys:?}"
    );
    for script in SCRIPT_ENVS {
        let text = read(&root.join(script));
        let missing: Vec<&str> = keys
            .iter()
            .copied()
            .filter(|key| {
                let line = format!("{key}=");
                !text.lines().any(|l| l.starts_with(&line))
            })
            .collect();
        assert!(
            missing.is_empty(),
            "{script} writes an instance.env with no line for {missing:?}; \
             deploy/instance/render.sh would stop it with INCOMPLETE"
        );
    }
}

#[test]
fn the_template_never_points_the_boundary_at_the_store() {
    for instance in SHIPPED {
        let env_file = instance.env;
        let (_, cfg) = rendered_instance(instance);

        // The shipped form is a per-instance Unix socket, which has no port to
        // collide with at all. Off Unix that path cannot even parse, and that
        // one refusal is tolerable — a collision, or a bad address, is not.
        match cfg.ipc_endpoint() {
            Ok(_) => {}
            Err(ConfigError::BadIpcListen { .. }) if !cfg!(unix) => {
                assert!(
                    cfg.ipc.listen.parse::<std::net::SocketAddr>().is_err(),
                    "{env_file}: a TCP [ipc].listen must validate on every \
                     platform, not be refused"
                );
            }
            Err(e) => panic!("{env_file}: the rendered boundary is not usable: {e}"),
        }

        // Verify every shipped instance's `[store].redis_url` is a well-formed
        // Redis URL (Unix socket `redis+unix:///...` on hardened Linux deploys,
        // or TCP `redis://` / `rediss://`).
        let redis_url = &cfg.store.redis_url;
        assert!(
            redis_url.starts_with("redis+unix:///")
                || redis_url.starts_with("redis://")
                || redis_url.starts_with("rediss://"),
            "{env_file}: unexpected [store].redis_url scheme: {redis_url:?}"
        );

        // The bypass: put the boundary back on a TCP store's own port, the way
        // an instance that never wrote an [ipc] section would have inherited it,
        // and the load path must refuse. When the shipped instance uses a TCP
        // `redis_url`, drive the check with its own authority; when it uses a
        // Unix socket (`redis+unix:///...`, which has no TCP port to collide
        // with), also exercise the WS08-S13 refusal explicitly over a TCP store
        // URL on the rendered config so the check stays live.
        let mut collided = cfg.clone();
        if let Some(authority) = redis_url
            .strip_prefix("redis://")
            .or_else(|| redis_url.strip_prefix("rediss://"))
        {
            collided.ipc.listen = authority
                .split(['/', '?', '#'])
                .next()
                .unwrap_or(authority)
                .to_string();
        } else {
            // Unix-socket Redis has no TCP port, so binding a loopback TCP IPC
            // address must not falsely collide with it...
            let mut tcp_ipc = cfg.clone();
            tcp_ipc.ipc.listen = "127.0.0.1:6791".to_string();
            tcp_ipc
                .ipc_endpoint()
                .expect("a Unix-socket redis_url has no TCP port to collide with");

            // ...while a TCP store URL on the same loopback port must still refuse.
            collided.store.redis_url = "redis://127.0.0.1:6791".to_string();
            collided.ipc.listen = "127.0.0.1:6791".to_string();
        }
        let err = collided
            .ipc_endpoint()
            .expect_err("the boundary must never be allowed to bind the store's port");
        assert!(
            matches!(err, ConfigError::IpcStorePortCollision { .. }),
            "{env_file}: expected a port-collision refusal, got {err:?}"
        );
    }
}

/// Each box starts characters where it MEANT to, which is not the same place on
/// every box.
///
/// The reference instance gates chargen and starts characters in two dug rooms,
/// and for it "not Limbo" is the rule: Limbo is the bootstrap room seeded beside
/// God, reserved from housing, and not a place to open a game. dev1 (16b cut
/// F.5) is deliberately the other shape — no gate, both rooms Limbo — which is
/// NOT the rule waived but a different rule applied: that exact combination is
/// `mush_core::OnboardingConfig`'s documented all-default no-op, and it is what
/// a box with no approval staff wants when its starter area hangs straight off
/// Limbo (`#0` carries the `ooc` exit into the OOC Area, whose Welcome Hall has
/// the door into the Simulator Lobby). Asserting it here is what stops that
/// choice decaying into a half-configured gate: a `chargen_required = true` on
/// dev1 with both rooms still `0` would hold every new character in Limbo on
/// the chargen command set with nobody to approve them, and no other gate reads
/// these keys.
#[test]
fn the_shipped_instances_start_characters_where_they_meant_to() {
    for instance in SHIPPED {
        let env_file = instance.env;
        let (_, cfg) = rendered_instance(instance);
        match instance.onboarding {
            Onboarding::Gated => {
                assert!(
                    cfg.onboarding.chargen_required,
                    "{env_file}: a gated instance must actually gate"
                );
                assert_ne!(
                    cfg.onboarding.start_room_id(),
                    mush_core::LIMBO,
                    "{env_file}: [onboarding].start_room is Limbo — the bootstrap room \
                     seeded beside God, reserved from housing, and not a place to open \
                     a game"
                );
                assert_ne!(
                    cfg.onboarding.start_room_unapproved_id(),
                    mush_core::LIMBO,
                    "{env_file}: [onboarding].start_room_unapproved falls back to Limbo"
                );
                assert_ne!(
                    cfg.onboarding.start_room_unapproved_id(),
                    cfg.onboarding.start_room_id(),
                    "{env_file}: the chargen area and the live start room are the same \
                     room, so the gate holds unapproved characters nowhere"
                );
            }
            Onboarding::Open => {
                assert!(
                    !cfg.onboarding.chargen_required,
                    "{env_file}: both start rooms are Limbo, so a gate here holds new \
                     characters in the bootstrap room with nobody to approve them"
                );
                assert_eq!(
                    cfg.onboarding.start_room_id(),
                    mush_core::LIMBO,
                    "{env_file}: an ungated box names Limbo deliberately; any other id \
                     is a room this world does not seed"
                );
                assert_eq!(
                    cfg.onboarding.start_room_unapproved_id(),
                    mush_core::LIMBO,
                    "{env_file}: the unapproved room must be Limbo too — the all-default \
                     no-op is both rooms, not one"
                );
            }
        }
    }
}

#[test]
fn the_shipped_example_and_the_deployed_template_declare_the_same_sections() {
    let root = repo_root();
    let example = declared_sections(&read(&root.join("mushd.toml.example")));
    let template = declared_sections(&read(&root.join("deploy/instance/mushd.toml.tmpl")));

    let example_set: BTreeSet<&String> = example.iter().collect();
    let template_set: BTreeSet<&String> = template.iter().collect();
    let only_example: Vec<_> = example_set.difference(&template_set).collect();
    let only_template: Vec<_> = template_set.difference(&example_set).collect();
    assert!(
        only_example.is_empty() && only_template.is_empty(),
        "mushd.toml.example and deploy/instance/mushd.toml.tmpl have drifted — \
         only in the example: {only_example:?}; only in the template: \
         {only_template:?}"
    );

    // The template is the thing the deployment installs, so it is the one that
    // must be complete; the example is the documentation of the same surface.
    for section in REQUIRED_SECTIONS {
        assert!(
            example_set.contains(&section.to_string()),
            "mushd.toml.example does not document [{section}]"
        );
    }
}

/// The instance parameters are a closed set: every `__KEY__` the template uses
/// has a line in every shipped `instance.env`, and no shipped env carries a key
/// the template does not use. The first half is what stops a half-rendered
/// install; the second is what stops an operator editing a knob that is wired
/// to nothing.
#[test]
fn every_template_placeholder_is_a_shipped_instance_env_key() {
    let root = repo_root();
    let template = read(&root.join("deploy/instance/mushd.toml.tmpl"));

    // Only the live lines: the header's own prose spells the mechanism out with
    // `__KEY__` and `__SOMETHING__`, which are examples, not parameters.
    let mut used = BTreeSet::new();
    for line in template.lines() {
        let mut rest = live(line);
        while let Some(start) = rest.find("__") {
            let after = &rest[start + 2..];
            let Some(end) = after.find("__") else { break };
            let name = &after[..end];
            if !name.is_empty()
                && name
                    .chars()
                    .all(|c| c.is_ascii_uppercase() || c.is_ascii_digit() || c == '_')
            {
                used.insert(name.to_string());
            }
            rest = &after[end + 2..];
        }
    }
    assert!(!used.is_empty(), "the template is not parameterised at all");

    for instance in SHIPPED {
        let env_file = instance.env;
        let env = parse_env(&read(&root.join(env_file)));
        let keys: BTreeSet<String> = env.into_iter().map(|(k, _)| k).collect();
        // Doc 44 cut MW.1: the keys `render.sh` reads for itself are part of
        // the closed set too. Each must have a line (an empty value is a
        // value), and neither is a token the template could use.
        let mut used = used.clone();
        for key in RENDER_KEYS {
            assert!(
                !used.contains(*key),
                "{key} is read by render.sh and must not also be a template token"
            );
            used.insert((*key).to_string());
        }
        let missing: Vec<_> = used.difference(&keys).collect();
        let unused: Vec<_> = keys.difference(&used).collect();
        assert!(
            missing.is_empty(),
            "{env_file} is missing template keys: {missing:?}"
        );
        assert!(
            unused.is_empty(),
            "{env_file} declares keys the template never uses: {unused:?}"
        );
    }
}

/// **16b cut AC.2 (16c T-88): each shipped instance renders the IC clock it
/// chose.**
///
/// The template used to write `ic_ratio = 1` and `ic_epoch = "2020-01-01 00:00"`
/// as literals, so an operator's edit to a rendered `mushd.toml` was reverted by
/// the next deploy's render — and because the world timeline is seeded from
/// `[game]` only on an EMPTY store, a wipe after such a render froze the
/// template's clock into the new world. Now `IC_RATIO` and `IC_EPOCH` are
/// instance keys: this pins that each env's own values reach the PARSED config,
/// that the epoch parses (a hard boot error otherwise), and that the rendered
/// lines are exactly `ic_ratio = N` and `ic_epoch = "…"` — the value the env's,
/// the quotes the template's. `every_template_placeholder_is_a_shipped_instance_env_key`
/// covers the two tokens by construction; this is the pin on the values.
#[test]
fn t88_the_shipped_instances_render_the_clock_they_chose() {
    for instance in SHIPPED {
        let env_file = instance.env;
        let (text, cfg) = rendered_instance(instance);
        assert_eq!(
            cfg.game.ic_ratio, instance.ic_ratio,
            "{env_file}: IC_RATIO does not reach [game].ic_ratio"
        );
        assert_eq!(
            cfg.game.ic_epoch, instance.ic_epoch,
            "{env_file}: IC_EPOCH does not reach [game].ic_epoch"
        );
        assert!(
            cfg.game.game_clock().is_ok(),
            "{env_file}: the rendered epoch must parse: an unquoted render would not \
             even be a TOML string"
        );
        let ratio_line = format!("ic_ratio = {}", instance.ic_ratio);
        assert!(
            text.lines().any(|l| l == ratio_line),
            "{env_file}: the render has no line {ratio_line:?} (IC_RATIO)"
        );
        let epoch_line = format!("ic_epoch = \"{}\"", instance.ic_epoch);
        assert!(
            text.lines().any(|l| l == epoch_line),
            "{env_file}: the render has no line {epoch_line:?} (IC_EPOCH carries the \
             bare value; the quotes are the template's)"
        );
    }
}

/// **16b cut Q.7: the rendered instances turn the AI fill on, and the example
/// does not.**
///
/// The two are deliberately different. `mushd.toml.example` is the reference
/// file a reader learns the shape from, and doc 16 §1's acceptance story A1 is
/// two humans in two tanks; the boxes the owner actually plays on are where one
/// human against the machines is the point.
#[test]
fn q7_the_rendered_instances_field_machines_and_the_example_does_not() {
    let root = repo_root();
    for instance in SHIPPED {
        let env_file = instance.env;
        let (_, cfg) = rendered_instance(instance);
        assert!(
            cfg.tacsim.match_.ai_fill,
            "{env_file}: the rendered box should field machines for a lone pilot"
        );
        assert_eq!(
            cfg.tacsim.arena.reflex.rally_ms, 20_000,
            "{env_file}: 16b §9's rally lull"
        );
        // **16b cut E.1**: and half of `withdraw_permille`, written down rather
        // than defaulted, because a doctrine number an operator may want to move
        // is a number the file has to show them.
        assert_eq!(
            cfg.tacsim.arena.reflex.stand_min_permille, 175,
            "{env_file}: 16b cut E.1's en-route stand floor"
        );
        // **16b cut E.3**: and the traffic hold's horizon, for the same reason —
        // 0 is the pre-cut rule and a box that ran it by accident would stop every
        // follower in every column at the ford.
        assert_eq!(
            cfg.tacsim.arena.occupied_stop_ms, 2_000,
            "{env_file}: 16b cut E.3's traffic hold"
        );
        // **16b cut E.4**: and the two clocks that make a solo match end. A box
        // that ran the search or the hunt off by accident is the match that goes
        // quiet for ever, which is the whole of what the sub-cut was for.
        assert_eq!(
            cfg.tacsim.arena.reflex.search_ms, 60_000,
            "{env_file}: 16b cut E.4's search"
        );
        assert_eq!(
            cfg.tacsim.arena.reflex.hunt_after_ms, 90_000,
            "{env_file}: 16b cut E.4's hunt"
        );
        // **16b cut Z.1** (16c N6): and the lance, written down for the same
        // reason — a box on pairs would be twice the commanders for the same field.
        // The default is four too, so this reads the parsed value only; that the
        // key is *written* is `live_ground_sky_and_path_keys_are_explicit_…`'s.
        assert_eq!(
            cfg.tacsim.arena.squad_size, 4,
            "{env_file}: 16b cut Z.1's squad size"
        );
        // **16b cut AF.1** (16c N16): a snapshot every five seconds of arena time.
        // The default is five seconds too, so this reads the parsed value only;
        // that the key is *written* is `live_ground_sky_and_path_keys_are_explicit_…`'s.
        assert_eq!(
            cfg.tacsim.arena.snapshot_ms, 5_000,
            "{env_file}: 16b cut AF.1's snapshot cadence"
        );
        // **16b cut AF.2** (16c N16): the harness's snapshot bound, measured
        // before it was set. The template writes it with the other bounds under
        // a header that says a box never silently runs a compiled-in default;
        // this reads the rendered value (a harness key is not on the
        // explicit-key list, which is for the live arena's knobs).
        assert_eq!(
            cfg.tacsim.harness.max_snapshot_bytes, 7_340_032,
            "{env_file}: 16b cut AF.2's snapshot bound"
        );
        // **16b cut AI.1** (16c `B-84`): the harness's per-wake A* cell bound,
        // sized on the four-seed measurement, written by the template beside the
        // queries bound; this reads the rendered value.
        assert_eq!(
            cfg.tacsim.harness.max_path_cells_per_pulse, 48_128,
            "{env_file}: 16b cut AI.1's cell bound"
        );
        // **16b cut AE.3** (doc 16 §2 W2): one drone a side. The template writes
        // no key, so this is the compiled default read off the parsed struct.
        assert_eq!(
            cfg.tacsim.arena.max_units_by_class,
            BTreeMap::from([("drone".to_owned(), 1)]),
            "{env_file}: 16b cut AE.3's class caps"
        );
    }
    let example = Config::load(&root.join("mushd.toml.example"))
        .unwrap_or_else(|e| panic!("mushd.toml.example does not parse: {e}"));
    assert!(
        !example.tacsim.match_.ai_fill,
        "the reference example stays off: doc 16 §1's A1 is a two-tank story"
    );
    assert_eq!(example.tacsim.arena.reflex.rally_ms, 20_000);
    assert_eq!(example.tacsim.arena.reflex.stand_min_permille, 175);
    assert_eq!(example.tacsim.arena.occupied_stop_ms, 2_000);
    assert_eq!(example.tacsim.arena.reflex.search_ms, 60_000);
    assert_eq!(example.tacsim.arena.reflex.hunt_after_ms, 90_000);
    assert_eq!(example.tacsim.arena.squad_size, 4);
    // 16b cut AF.1: the example writes the snapshot cadence at its default.
    assert_eq!(example.tacsim.arena.snapshot_ms, 5_000);
    // 16b cut AF.2: and the harness's measured snapshot bound.
    assert_eq!(example.tacsim.harness.max_snapshot_bytes, 7_340_032);
    // 16b cut AI.1: and the harness's measured per-wake A* cell bound.
    assert_eq!(example.tacsim.harness.max_path_cells_per_pulse, 48_128);
    // 16b cut AE.3: the example writes `max_units_by_class = { drone = 1 }` inline
    // under `[tacsim.arena]` (no header of its own: the template declares none).
    assert_eq!(
        example.tacsim.arena.max_units_by_class,
        BTreeMap::from([("drone".to_owned(), 1)])
    );
}

/// **16b cut D.3 (`B-33`): every shipped configuration writes the unattended
/// key, and writes the shipped default.**
///
/// The key decides whether a match every pilot has left ever ends, so a box that
/// ran the arena on a compiled-in number nobody read is exactly the shape of the
/// `[tacsim]`-header defect the readiness review found: green everywhere, and
/// missing on the box the owner plays on.
#[test]
fn d3_every_shipped_configuration_declares_the_unattended_interval() {
    let root = repo_root();
    {
        let relative = "mushd.toml.example";
        let text = read(&root.join(relative));
        assert!(
            text.contains("unattended_ms"),
            "{relative}: [tacsim.match].unattended_ms is missing"
        );
        let cfg = Config::load(&root.join(relative)).unwrap_or_else(|e| panic!("{relative}: {e}"));
        assert_eq!(
            cfg.tacsim.match_.unattended_ms, 300_000,
            "{relative}: the shipped five minutes"
        );
    }
    // The rendered instances take it from the template, so they are read the way
    // every other rendered value is.
    for instance in SHIPPED {
        let (rendered, cfg) = rendered_instance(instance);
        assert!(
            rendered.contains("unattended_ms"),
            "{}: the template never writes the key",
            instance.env
        );
        assert_eq!(
            cfg.tacsim.match_.unattended_ms, 300_000,
            "{}: the shipped five minutes",
            instance.env
        );
    }
}

/// **16b cut M.4 (16c `B-55`, `T-26`): every shipped configuration carries a
/// signature factor of exactly 1.0**, the default beside it.
///
/// The factor also scales the perception pass's candidate cull; 1.0 is the
/// exact cull (no shipped signature row exceeds 1.0) and the host refuses
/// anything below it. The 1.5 every file carried until M.4 was a circle 2.25
/// times the area it needed.
#[test]
fn m4_every_shipped_configuration_carries_the_exact_signature_factor() {
    let exact = |factor: f64| (factor - 1.0).abs() < f64::EPSILON;
    assert!(
        exact(Config::default().tacsim.sensors.max_signature_factor),
        "the compiled-in default is 1.0"
    );
    let root = repo_root();
    let example = Config::load(&root.join("mushd.toml.example"))
        .unwrap_or_else(|e| panic!("mushd.toml.example does not parse: {e}"));
    assert!(
        exact(example.tacsim.sensors.max_signature_factor),
        "mushd.toml.example: [tacsim.sensors].max_signature_factor is 1.0"
    );
    for instance in SHIPPED {
        let env_file = instance.env;
        let (_, cfg) = rendered_instance(instance);
        assert!(
            exact(cfg.tacsim.sensors.max_signature_factor),
            "{env_file}: the rendered [tacsim.sensors].max_signature_factor is 1.0"
        );
    }
}

/// **Doc 44 cut MW.1: the launch switch.** `MINDS_LAUNCH` and
/// `REGISTRY_PULSE_MS` are read by `deploy/instance/render.sh` itself, and
/// [`render`] is that rule. What a box gets from each state:
///
/// - off (the reference instance): the render is the plain substitution, byte
///   for byte, so a box that does not want the launch is rendered as it was
///   before the switch existed;
/// - on with no launch document (a deploy onto a fresh or wiped store):
///   `launch_path` is still commented, so the config loads and the world boots
///   without the launch, where a live path with no file would refuse it;
/// - on with the document written: the line is live and names
///   `<DATA_DIR>/launch.json`;
/// - and no state of either key renders an empty path, which is the boot
///   refusal `launch deployment path is empty`.
#[test]
fn mw1_the_launch_switch_renders_the_path_only_beside_its_document() {
    let root = repo_root();
    let template = read(&root.join("deploy/instance/mushd.toml.tmpl"));
    let load = |text: &str, tag: &str| -> Config {
        static RENDER: AtomicU64 = AtomicU64::new(0);
        let dir = std::env::temp_dir().join(format!(
            "mush-mw1-{tag}-{}-{}",
            std::process::id(),
            RENDER.fetch_add(1, Ordering::Relaxed)
        ));
        std::fs::create_dir_all(&dir).unwrap();
        let path = dir.join("mushd.toml");
        std::fs::write(&path, text).unwrap();
        let cfg =
            Config::load(&path).unwrap_or_else(|e| panic!("the {tag} render does not parse: {e}"));
        let _ = std::fs::remove_dir_all(&dir);
        cfg
    };
    let mut on_somewhere = false;
    for instance in SHIPPED {
        let env_file = instance.env;
        let mut env = parse_env(&read(&root.join(env_file)));
        for (key, value) in &mut env {
            if key == "EXTERNAL_IP" && value == DEPLOY_TIME_MARKER {
                *value = DOCUMENTATION_IP.to_string();
            }
        }
        let switch = env_value(&env, "MINDS_LAUNCH");
        assert_eq!(
            switch,
            if instance.minds_launch { "on" } else { "off" },
            "{env_file}: MINDS_LAUNCH"
        );
        let data_dir = env_value(&env, "DATA_DIR").to_string();
        let live_path = format!("launch_path = \"{data_dir}/launch.json\"");

        // No document: the path is commented in every shipped render.
        let absent = render(&template, &env, LaunchDocument::Absent);
        assert!(
            !absent.lines().any(|l| l.starts_with("launch_path")),
            "{env_file}: a render with no launch document carries a live launch_path"
        );
        let cfg = load(&absent, "absent");
        assert_eq!(
            cfg.tacsim.minds.launch_path, None,
            "{env_file}: no document, no launch"
        );
        assert_eq!(
            cfg.tacsim.minds.bulk_maintenance_ms, instance.registry_pulse_ms,
            "{env_file}: the Registry's pulse"
        );
        assert_eq!(
            cfg.tacsim.field.raid_director, instance.raid_director,
            "{env_file}: the raid director"
        );
        assert_eq!(
            cfg.tacsim.surface.trial_site.as_deref(),
            instance.trial_site,
            "{env_file}: the lode test's site"
        );
        // Doc 44 cut MW.18: the template carries the key, so no box runs the
        // majors on a compiled-in default; the dev boxes wake them.
        assert_eq!(
            cfg.npc.wake_majors, instance.wake_majors,
            "{env_file}: [npc].wake_majors"
        );
        assert!(
            absent
                .lines()
                .any(|l| l == format!("wake_majors = {}", instance.wake_majors)),
            "{env_file}: the render has no live wake_majors line (WAKE_MAJORS)"
        );

        // The document written.
        let written = render(&template, &env, LaunchDocument::Written);
        if instance.minds_launch {
            on_somewhere = true;
            assert!(
                written.lines().any(|l| l == live_path),
                "{env_file}: the written document's render has no line {live_path:?}"
            );
            assert!(
                written.lines().any(|l| l == "[tacsim.minds]"),
                "{env_file}: a live launch_path needs its [tacsim.minds] header live"
            );
            let cfg = load(&written, "written");
            assert_eq!(
                cfg.tacsim.minds.launch_path.as_deref(),
                Some(format!("{data_dir}/launch.json").as_str()),
                "{env_file}: the launch path the server reads"
            );
            // The one line and, where the pulse had not already made it live,
            // the header: nothing else moves.
            let changed: Vec<(&str, &str)> = absent
                .lines()
                .zip(written.lines())
                .filter(|(a, b)| a != b)
                .collect();
            assert!(
                changed.len() <= 2
                    && changed
                        .iter()
                        .all(|(_, b)| *b == live_path || *b == "[tacsim.minds]"),
                "{env_file}: the document moved more than the launch lines: {changed:?}"
            );
            assert_eq!(absent.lines().count(), written.lines().count());
        } else {
            assert_eq!(
                written, absent,
                "{env_file}: with the switch off a launch document changes nothing"
            );
        }

        // Off, no pulse and no trial is the plain substitution.
        if !instance.minds_launch
            && env_value(&env, "REGISTRY_PULSE_MS").is_empty()
            && instance.trial_site.is_none()
        {
            assert_eq!(
                absent,
                substitute(&template, &env),
                "{env_file}: with the switch off the render must be the plain substitution"
            );
        }

        // An empty path is never rendered, by any state.
        for text in [&absent, &written] {
            assert!(
                !text
                    .lines()
                    .any(|l| l.replace(' ', "").starts_with("launch_path=\"\"")),
                "{env_file}: an empty launch_path was rendered"
            );
        }
    }
    assert!(
        on_somewhere,
        "no shipped instance turns MINDS_LAUNCH on any more, so the written-document \
         render above checks nothing"
    );

    // The switch turned off on a box that has it on, with its pulse and its
    // trial emptied, is the plain substitution again: off is a state a box can return to.
    let mut env = parse_env(&read(&root.join("deploy/dev1/instance.env")));
    for (key, value) in &mut env {
        match key.as_str() {
            "MINDS_LAUNCH" => *value = "off".to_string(),
            "REGISTRY_PULSE_MS" | "SURFACE_TRIAL_SITE" => value.clear(),
            _ => {}
        }
    }
    assert_eq!(
        render(&template, &env, LaunchDocument::Written),
        substitute(&template, &env)
    );
}
