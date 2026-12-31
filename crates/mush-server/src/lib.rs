//! # mush-server — the forked SERVER half (milestone M16b)
//!
//! The single-writer world task and everything behind it (persistence, game
//! modules, rulesets, the LLM layer, staff ops) running as its own process,
//! speaking the [`mush_ipc`] boundary protocol over a socket to
//! [`mush-gateway`]. It owns **no** connection listeners — SSH and web live in
//! the gateway.
//!
//! It reuses the `mushd` library wholesale for boot (store open, migrations,
//! world load, module assembly, the world task itself) and adds only the
//! server-side socket endpoint: a [`ToGateway::Hello`] handshake on connect,
//! then two directions of traffic —
//!
//! - **inbound** ([`ToServer`]): the gateway's live [`WireInbound`], correlated
//!   [`ServiceReq`]s (answered off the world loop, so the loop never blocks on
//!   the boundary — D4), and operator control;
//! - **outbound** ([`ToGateway`]): the world loop's resolved output (via the
//!   socket variant of `mushd`'s `InProcessTransport`), plus fire-and-forget
//!   session control (`SetFloodExempt`, `CloseSession`).
//!
//! The world loop's delivery seam is `mushd`'s
//! `InProcessTransport::new_socket`, so the entire world task is byte-for-byte
//! the same code the all-in-one binary runs; only the sink differs.
//!
//! [`mush-gateway`]: https://docs.rs/mush-gateway
//! [`ToServer`]: mush_ipc::ToServer
//! [`WireInbound`]: mush_ipc::WireInbound
//! [`ServiceReq`]: mush_ipc::ServiceReq

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(clippy::unwrap_used, clippy::panic_in_result_fn)]

use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Mutex, MutexGuard, PoisonError};

use std::time::Duration;

use mush_config::config::{Config, StoreBackend, redact_redis_error};
use mush_config::exit::{ExitClass, ExitFailure};
use mush_config::generation::Generation;
use mush_config::ipguard::IpGuard;
use mush_config::metrics::Metrics;
use mush_core::{ControlMsg, DisconnectKind, Inbound, ObjId, OfferRouteTable, OfferSubmission};
use mush_ipc::{
    BoxRead, BoxWrite, DetachCause, EmissionGate, FrameReader, GatewayInput, GatewayRequest,
    GatewayRequestDisposition, IPC_MIN_PROTO, IPC_PRE_HELLO_VERSION, IPC_VERSION,
    IPC_VERSION_SKEW_MARKER, IpcEndpoint, IpcListener, LegalActionsError, LinkVersion,
    MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES, MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES_PER_CONNECTION,
    MAX_IN_FLIGHT_GATEWAY_INPUTS, MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION,
    MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS, MAX_IN_FLIGHT_SERVICE_REQUESTS, MAX_TOKEN_HASH_BYTES,
    ProtoWindow, RequestUid, ServiceReq, ServiceResp, ToGateway, ToServer,
};
use mush_store::{InMemoryStore, ObjectStore, RedisStore};
use tokio::sync::mpsc;
use tokio::sync::oneshot;
use tokio::sync::{Notify, OwnedSemaphorePermit, Semaphore};

// The deny above has no test exemption, so a test or fixture helper that
// returns `Result` checks with `check!`/`check_eq!`/`check_ne!` — its asserts
// as early `Err` returns. Declared before every other module because
// `macro_rules!` is textually scoped. The module file gates itself to test
// builds; this file names no test cfg this early, because its source
// censuses read the production half as the text before the first one.
#[cfg_attr(test, macro_use)]
mod test_checks;

pub mod accounts_identity;
pub mod action_coordinator;
pub mod archive;
pub mod boot;
pub mod bootstrap;
pub mod config_ext;
/// E7c10 B3: the server-side, audit-only seat attribution log.
// E4c: the economy -> canon evidence bridge (08c §6.1 item 3).
pub mod decision_dispatch;
pub mod decision_llm;
pub mod discord_dm;
pub mod durable_outbox;
pub mod gateway_link;
pub mod gateway_sink;
pub mod help;
pub mod links;
pub mod modules;
// The composition adapters live in `mush-composition` and `tacsim::composition`;
// the paths the integration tests use keep resolving.
pub use mush_composition::{
    campaign_formations, econ_alerts, econ_canon, econ_inbox, industry_recipes, salvage_source,
    seat_audit, sim_routes,
};
pub mod persist;
mod process_fault;
pub mod quarantine;
pub mod retained;
pub mod staff;
pub mod store_read;
pub mod timeline;
pub mod world_task;

use crate::action_coordinator::{
    ActionCoordinator, ActionPreflight, MAX_PREFLIGHT_ATTEMPTS, PREFLIGHT_RETRY_WINDOW,
};
use crate::gateway_sink::{LinkSink, SocketSink};
use crate::links::{Claim, Link, LinkId, LinkRegistry, Release};
use crate::persist::AuthoritativeCommitFailure;
use crate::persist::WorldExitStatus;
use crate::quarantine::QuarantineSpool;
use crate::world_task::{
    CreatePlayerErr, LegalActionReadError, ServerDeps, WorldHandle, WorldOutcome, WorldReadError,
};

pub use gateway_sink::{GatewaySink, SocketSink as ServerSocketSink};
pub use links::IPC_DUPLICATE_CONN_ID_MARKER;

/// WS01-S8's world-turn fault arming, for a supervised proof whose server
/// halves are threads in the test process. Feature-gated; no shipped build
/// carries it.
#[cfg(feature = "fault-injection")]
pub use process_fault::arm_world_turn_panic;

/// A human-readable server identity string, sent in [`ToGateway::Hello`].
fn server_id() -> String {
    format!("mush-server {}", env!("CARGO_PKG_VERSION"))
}

/// Open the narrow pre-boot side of the configured store for quarantine
/// recovery.
///
/// Redis connection setup deliberately skips search-index bootstrap; schema
/// migrations, world seeds, imports, and module boot remain downstream of the
/// exact-match decision. The returned store is kept private and is handed to
/// [`QuarantineSpool`] only through its target-read plus exact-bundle recovery
/// interface.
async fn open_quarantine_recovery_store(config: &Config) -> Result<Arc<dyn ObjectStore>, String> {
    match config.store_backend().map_err(|error| error.to_string())? {
        StoreBackend::Redis => {
            let url = &config.store.redis_url;
            let store = RedisStore::connect_read_only(url).await.map_err(|error| {
                let err = redact_redis_error(url, &error);
                format!("cannot read Redis quarantine targets: {err}")
            })?;
            Ok(Arc::new(store))
        }
        StoreBackend::Memory => Ok(Arc::new(InMemoryStore::new())),
    }
}

/// Resolve exact authoritative matches, then enforce the quarantine gate.
///
/// This is the complete pre-write recovery plane shared by the split server
/// and all-in-one `mushd`. Legacy seals use `module_json_get`; K3 bundle
/// records may invoke only exact token/hash status and idempotent reconcile.
/// Any missing/different/unreadable target, invalid or full evidence archive,
/// or unresolved active record prevents migrations and every other ordinary
/// boot mutation.
///
/// # Errors
///
/// Returns an operator-facing recovery error while the spool's lifetime lock
/// remains held by the caller.
pub async fn prepare_quarantine_for_writable_boot(
    config: &Config,
    spool: &mut QuarantineSpool,
    supplied_store: Option<&dyn ObjectStore>,
) -> Result<(), String> {
    spool
        .require_bound_path(&config.server.data_dir.join("quarantine"))
        .map_err(|error| format!("quarantine spool preflight failed: {error}"))?;
    if spool.opened_state().unresolved_records == 0 {
        return Ok(());
    }

    let report = match supplied_store {
        Some(reader) => spool.reconcile_exact_matches(reader).await,
        None => {
            let reader = open_quarantine_recovery_store(config).await?;
            spool.reconcile_exact_matches(&*reader).await
        }
    }
    .map_err(|error| format!("quarantine exact-target recovery failed: {error}"))?;
    tracing::info!(
        examined = report.examined,
        resolved = report.resolved,
        remaining_records = report.remaining.unresolved_records,
        remaining_bytes = report.remaining.unresolved_bytes,
        "quarantine exact-target recovery pass complete"
    );
    spool
        .require_resolved_for_boot()
        .map_err(|error| format!("quarantine recovery required: {error}"))
}

/// Run the server: boot the world, then bind the IPC socket and serve one
/// gateway connection for the life of the boundary. Returns when the gateway
/// disconnects (clean EOF) or the world shuts down.
///
/// `bound` (when given) is signalled with the actually-bound endpoint once the
/// listener is up — the two-process test binds `127.0.0.1:0` and reads the
/// OS-assigned port back through it.
///
/// # Errors
///
/// Boot failures (store unreachable, bad config, module registration) and
/// fatal I/O on the listener.
pub async fn serve(
    config: Config,
    bound: Option<oneshot::Sender<IpcEndpoint>>,
) -> Result<(), String> {
    serve_with_store(config, bound, None).await
}

/// Like [`serve`], but with a caller-supplied object store instead of opening
/// one from config. `None` opens the configured backend (the [`serve`] path,
/// unchanged). `Some(store)` reuses the given store — the restart-survival test
/// passes ONE shared store across every server (re)boot so world objects +
/// durable module state survive a restart exactly as they would on Redis (R1),
/// without needing a live Redis on the dev box.
///
/// # Errors
///
/// Boot failures (store unreachable, bad config, module registration) and
/// fatal I/O on the listener.
pub async fn serve_with_store(
    config: Config,
    bound: Option<oneshot::Sender<IpcEndpoint>>,
    store: Option<Arc<dyn ObjectStore>>,
) -> Result<(), String> {
    // K0 integrity preflight is deliberately the first filesystem-backed boot
    // action. A partial, unreadable, malformed, or hash-invalid spool prevents
    // migrations, world seeding, and module boot writes.
    let quarantine_spool = QuarantineSpool::open(config.server.data_dir.join("quarantine"))
        .map_err(|e| format!("quarantine spool preflight failed: {e}"))?;
    serve_with_quarantine_spool(config, bound, store, quarantine_spool).await
}

/// Run the server with an already-open quarantine spool.
///
/// The standalone binary uses this entry point so the structurally validated
/// spool and its exclusive lifetime lock survive logging/runtime setup and the
/// transition into recovery and normal service. Library callers normally use
/// [`serve`] or [`serve_with_store`].
///
/// # Errors
///
/// Boot failures (including unresolved quarantine), store failures, and fatal
/// I/O on the listener.
pub async fn serve_with_quarantine_spool(
    config: Config,
    bound: Option<oneshot::Sender<IpcEndpoint>>,
    store: Option<Arc<dyn ObjectStore>>,
    quarantine_spool: QuarantineSpool,
) -> Result<(), String> {
    serve_classified(config, bound, store, quarantine_spool)
        .await
        .map_err(|failure| failure.detail)
}

/// [`serve_with_quarantine_spool`], keeping the exit CLASS of the failure.
///
/// The binary's `main` uses this one: a `String` says the process failed and
/// nothing else, and the two endings an operator most needs to tell apart — a
/// world that died and a world that would not stop — both used to arrive as
/// [`ExitCode::FAILURE`](std::process::ExitCode). The class travels with the
/// text so the site that KNOWS which one it was is the site that says so. Every
/// library caller keeps the `String` form above.
///
/// # Errors
///
/// The same failures as [`serve_with_quarantine_spool`], each carrying the
/// [`ExitClass`] it should exit with.
pub async fn serve_classified(
    config: Config,
    bound: Option<oneshot::Sender<IpcEndpoint>>,
    store: Option<Arc<dyn ObjectStore>>,
    mut quarantine_spool: QuarantineSpool,
) -> Result<(), ExitFailure> {
    let endpoint = config.ipc_endpoint().map_err(|e| e.to_string())?;
    prepare_quarantine_for_writable_boot(&config, &mut quarantine_spool, store.as_deref()).await?;
    let (store, ledger_archive) = match store {
        // A caller who brought their own store owns its tiering: this branch
        // never reaches `open_store`, so `[store.archive]` composes nothing and
        // schedules nothing. That is defensible, but it is also the exact "knob
        // wired into one path only" shape WS04 exists to abolish, so it is said
        // out loud rather than discovered by an operator whose ledger never
        // stopped growing. (See this module's own doc comment.)
        Some(s) => {
            if config.store.archive.enabled {
                tracing::warn!(
                    "[store.archive].enabled is ignored on this boot: the caller supplied \
                     the object store, so no archive tier is attached and no nightly pass \
                     is scheduled"
                );
            }
            (s, None)
        }
        // WS04-S1: the archive tier is attached to the store here, so the READ
        // fall-through is live on this half. WS04-S2: the handle rides along to
        // the nightly WRITE pass below, which needs the booted engine's
        // namespace list and so cannot be scheduled until the engine exists.
        None => {
            let opened = boot::open_store(&config).await?;
            (opened.store, opened.archive)
        }
    };
    let booted = boot::build_engine(&config, &store, &quarantine_spool).await?;
    let offer_routes = Arc::new(
        booted
            .engine
            .registry
            .action_providers()
            .ok_or_else(|| "legal-action provider registry is unavailable".to_owned())?
            .offer_route_table(),
    );

    // The web hello manifest, collected while the registry is still in hand — a
    // verbatim port of `mushd::main`'s assembly (crates/mushd/src/main.rs): every
    // module-registered panel feed plus the engine-side "who", and one feature
    // id per module (comsys advertises as "channels"). Shipped to the gateway in
    // the boot [`ToGateway::Hello`] so the split gateway can build the web
    // client's `hello` frame with the SAME features/panels the all-in-one
    // advertises.
    let (features, panels) = boot::build_hello_manifest(&booted.engine);

    // The server -> gateway boundary (doc 33 §4.3, cut GG.2): every gateway
    // that connects is a LINK of its own — its own reader, writer, Hello,
    // negotiated version and bounded outbox (`[ipc].to_gw_cap`; M18: every
    // `to_gw` frame is must-deliver, so it is NEVER per-message dropped — on
    // overflow THAT link is torn down and its gateway's re-attach re-renders
    // its sessions). The world loop holds ONE [`SocketSink`] over the link
    // registry and routes each message by its target: a connection-addressed
    // frame to the link that owns the connection, a character- or
    // world-addressed one to every link. The world loop still never awaits the
    // boundary (D4): each link's [`LinkSink`] uses `try_send`, and the teardown
    // decision + socket drop live in that link's writer task. The forked server
    // holds no `SessionManager` — the gateway processes own theirs — so the
    // world loop's session control (`@boot`, `@newpassword`) goes out as
    // fire-and-forget `ToGateway` frames to every link too.
    let to_gw_cap = config.ipc_to_gw_cap();
    let write_timeout = Duration::from_millis(config.ipc_write_timeout_ms());
    let high_water_pct = config.ipc_high_water_warn_pct();
    // A link that ends leaves its connections' actors link-dead; the server
    // reaps them after the same grace the gateway would have given them.
    let linkdead_grace = Duration::from_secs(config.game.linkdead_grace_s);

    let guard = Arc::new(IpGuard::new());
    // The one metrics registry of this process (PLAN "Observability"): the
    // link registry and sinks, every link's writer and reader, the archive
    // pass and the world loop all stamp it, and `@stats` reads it back. It used
    // to be the throwaway registry the in-memory deps made, shared by accident;
    // now it is made here and shared on purpose (a parity test counts this
    // line: one registry).
    let metrics = Arc::new(Metrics::new());
    // 16b cut AC.1 (16c B-82): the world task's dependencies through the ONE
    // production constructor `mushd::main` calls too — the booted staff queue
    // (matching the registry handlers), the booted LLM service (what the effect
    // dispatcher runs `Effect::ModuleAsync` against), the unified quarantine spool
    // (a separate failure domain from the store, under the configured data dir:
    // confirmed poison seals and complete K3 bundles are fsynced here before the
    // writer enters its integrity halt), and programme D5's on-call Discord DM
    // adapter when the bot is configured.
    let deps = ServerDeps::production(
        &booted,
        Arc::clone(&store),
        Arc::clone(&guard),
        Arc::clone(&metrics),
        quarantine_spool,
        crate::discord_dm::adapters_from_config(&config),
    );
    let boot::BootedEngine {
        engine,
        decision_workers,
        world_clock_checkpoint_s,
        archive_namespaces,
        ..
    } = booted;

    // The link registry (`links.rs`): every gateway connected to this server,
    // and which connections each one owns. The world's sink routes over it;
    // each link's reader books into it; the accept loop opens links in it and
    // each link's supervisor closes its own.
    let links = Arc::new(LinkRegistry::new(Arc::clone(&metrics)));
    let sink = SocketSink::new(Arc::clone(&links));
    let ingress_store = Arc::clone(&store);
    // J5: the nightly ledger archive pass, once a UTC day inside its window,
    // beside the store writer and never on the world task — the WRITE/purge half
    // of the tier `open_store` attached above. Its handle is HELD, and joined in
    // the shutdown tail below: a detached pass is a task this function returns
    // out from under, mid-copy, with nobody waiting.
    //
    // Scheduled BEFORE the world task spawns, because a malformed
    // `[store.archive].window` refuses the boot: raising that after the world
    // was serving would abandon a live world task to the runtime drop.
    let archive_job = boot::spawn_ledger_archive(
        &config,
        &store,
        ledger_archive,
        archive_namespaces,
        &metrics,
    )?;
    // H2a: the production decision composition. The provider registry is built
    // over the same LLM service the modules were composed with, and the worker
    // limit (`[llm].decision_workers`) comes from the same reading of `[llm]`
    // that built it — this function no longer re-parses the stanza to find it.
    // The provider registry and the effect dispatcher are fed from ONE field on
    // purpose (16c B-82 was these two fed from two places): the same read
    // `mushd::world_task::spawn_persist_with_decision_workers` makes.
    let deps_llm = deps.llm.clone();
    let handles = world_task::spawn_persist_with_gateway_production(
        engine,
        deps,
        deps_llm,
        decision_workers,
        world_clock_checkpoint_s,
        move |_weak_inbound| {
            // The forked server never polices (it owns no connection buffers), so it
            // ignores the loop's inbound weak sender and just serializes to the links.
            Arc::new(sink)
        },
    )?;
    let world = handles.handle;
    let world_join = handles.world_join;
    let store_writer_join = handles.writer_join;
    let outbox_join = handles.outbox_join;
    // 16b cut T.2 (T1): the arena tasks, stopped and joined in the tail below.
    let arenas = handles.arenas;
    // Each reader's shutdown-provenance source. The world loop sets this as
    // the LAST statement of its own function — before its receiver drops — so
    // a reader that finds the channel closed can already tell an ordinary exit
    // from a fault without waiting on the join handle it does not own.
    let world_exit = handles.world_exit.clone();

    let listener = mush_ipc::listen(&endpoint)
        .await
        .map_err(|e| format!("ipc listen on {}: {e}", endpoint.describe()))?;
    let actual = listener
        .tcp_addr()
        .map_or_else(|| endpoint.clone(), IpcEndpoint::Tcp);
    tracing::info!(ipc = %listener.describe(), "mush-server up; accepting gateways");
    // Doc 33 GG.1: the server is its own `Type=notify` unit. READY=1 goes out
    // the moment the socket is bound — a gateway can dial from here on —
    // and never before it (29a §7 H2/H3: a boot that dies first must be a
    // failed start, not a started unit). A no-op outside systemd.
    mush_drain::notify::ready();
    if let Some(tx) = bound {
        let _ = tx.send(actual);
    }

    // The accept loop (doc 33 §4.3, GG.2): every gateway that connects is
    // served as a link of its own for as long as it stays, and the server
    // outlives every one of them. A link's end detaches that link's
    // connections — each as if it had sent `ConnDown { reason: Lost }` — and
    // nothing else: the world runs on, and the next gateway (the same one
    // restarted, or the other generation) re-announces what it holds. Until
    // this cut the server accepted ONE gateway and a gateway EOF was its cue
    // to shut the world down; now the operator stops it with `systemctl stop`
    // (the signal arm below) or the in-game shutdown.
    let tasks = Arc::new(LinkTasks::default());
    let mut accept = tokio::spawn(accept_links(
        listener,
        LinkEnv {
            links: Arc::clone(&links),
            tasks: Arc::clone(&tasks),
            link_slots: Arc::new(Semaphore::new(MAX_CONCURRENT_IPC_LINKS)),
            hello_timeout: IPC_HELLO_TIMEOUT,
            global_service_requests: ServiceRequestLimiter::new(),
            world: world.clone(),
            store: ingress_store,
            offer_routes,
            metrics: Arc::clone(&metrics),
            world_exit,
            features,
            panels,
            to_gw_cap,
            high_water_pct,
            write_timeout,
            linkdead_grace,
        },
    ));
    let mut world_join = world_join;

    // Whichever ends first ends service. The world task ending is a fault or
    // an in-game `@shutdown` (D2: a world that died must not leave this
    // process up with its listener bound, dropping every frame forever and
    // giving systemd nothing to restart). The unit's own stop (doc 33 GG.1) is
    // a SIGTERM to THIS process, and the same orderly drain. The accept task
    // never returns on its own; if it does (a listener broken for good) the
    // server would run a world nobody can reach, so that is a stop too, and
    // a loud one. The signal handler is installed here, right after the bind,
    // so a `systemctl stop` before any gateway has dialed is an orderly exit.
    let end = tokio::select! {
        joined = &mut world_join => BoundaryEnd::World(joined),
        signal = mush_config::signals::shutdown_signal() => BoundaryEnd::Signal(signal),
        ended = &mut accept => BoundaryEnd::AcceptEnded(ended),
    };
    let world_result = match end {
        BoundaryEnd::Signal(signal) => {
            tracing::info!(%signal, links = links.links(), "shutting down on signal");
            // Every link's reader is dropped below, which EOFs each gateway
            // into its gap; each gateway holds its connections and
            // re-attaches when the unit is back.
            stop_world(&world, &mut world_join).await
        }
        BoundaryEnd::AcceptEnded(ended) => {
            match ended {
                Ok(()) => tracing::error!("the ipc accept loop ended; shutting down"),
                Err(e) => tracing::error!(error = %e, "the ipc accept loop died; shutting down"),
            }
            stop_world(&world, &mut world_join).await
        }
        BoundaryEnd::World(joined) => {
            // The world stopped under live links. It is already gone, so this
            // path sends NO second `ControlMsg::Shutdown`: the two arms above
            // are the only ones that ever issue it, and a second teardown here
            // would race it.
            tracing::info!(links = links.links(), "world task ended");
            Some(joined)
        }
    };
    // Stop taking gateways, then end every link: abort each reader (and the
    // link supervisor around it — the world is stopping or stopped, so a
    // link's end detaches nothing into it now) and drain the registry, so
    // each writer sees its outbox close once the world's sink is gone, sends
    // `Bye`, and ends. The writers are waited for in the tail, bounded.
    accept.abort();
    let _ = accept.await;
    tasks.abort_handshakes();
    let link_tasks = tasks.take_all();
    for (supervisor, _) in &link_tasks {
        supervisor.abort();
    }
    drop(world);
    links.drain();
    // 16b cut T.2 (T1): the arena tasks, after the world has stopped (so nothing
    // is starting another match) and before the store writer's drain (an arena
    // task holds no store handle, so it is not something the writer waits for).
    // Each join is individually bounded, like every other step of this tail.
    world_task::arena_shutdown(arenas).await;
    let _ = outbox_join.await;
    // Keep custody of the actual persistence writer (distinct from the IPC
    // writers above) and wait for it to drain before this runtime can return.
    // Detaching it here would let process teardown discard a batch after the
    // world believed shutdown sequencing had transferred custody.
    let _ = store_writer_join.await;
    // Each link's writer: it ends with its `Bye` once every holder of its
    // outbox is gone (the registry drained above, its reader aborted, any
    // request handler finished). A writer wedged on a peer that will not read
    // is abandoned after the write timeout it is itself bounded by.
    for (_, mut writer) in link_tasks {
        if tokio::time::timeout(write_timeout.saturating_mul(2), &mut writer)
            .await
            .is_err()
        {
            tracing::warn!("a link writer did not end in time; aborting it");
            writer.abort();
        }
    }
    // The J5 pass is the last task this function owns, and it is joined like
    // the others. It has no shutdown seam of its own (it sleeps in a loop
    // for the life of the process), so the join is a cancel-then-await; both
    // halves of a pass are idempotent, so a cancelled one costs the next night's
    // pass a re-copy and nothing else.
    boot::stop_ledger_archive(archive_job).await;
    // Only now, with the outbox, the store writer, the link writers and the
    // archive pass all joined, is the failure raised: an exit code is never
    // worth bypassing a
    // drain, and it is never raised by `process::exit`/`abort` from inside a
    // catch handler or a driver.
    let Some(world_result) = world_result else {
        // The tail above still ran, and each of its joins is the unit's stop
        // timeout's problem to bound (WS22-S6); what this process owes an
        // operator is the distinction, and it is a code of its own so an
        // operator can tell a slow stop from a dead world without parsing
        // logs.
        return Err(ExitFailure::new(
            ExitClass::WorldJoinTimeout,
            format!(
                "world task did not join within {}s",
                world_task::WORLD_JOIN_TIMEOUT.as_secs()
            ),
        ));
    };
    world_exit_result(world_result).inspect_err(|detail| {
        tracing::error!(%detail, "mush-server exiting on a world fault");
    })?;
    tracing::info!("mush-server exiting");
    Ok(())
}

/// What ended service.
enum BoundaryEnd {
    /// The world task's join handle resolved (a fault, or the in-game
    /// shutdown) while links were still live.
    World(Result<WorldOutcome, tokio::task::JoinError>),
    /// The operator (or the unit) asked this process to stop (doc 33 GG.1).
    Signal(mush_config::signals::ShutdownSignal),
    /// The accept loop returned, which it never does on its own (doc 33 GG.2).
    AcceptEnded(Result<(), tokio::task::JoinError>),
}

/// Between a failed `accept` and the next: long enough not to spin on an
/// exhausted descriptor table, short enough that a gateway dialing through a
/// transient fault is not kept waiting.
const ACCEPT_RETRY: Duration = Duration::from_millis(250);

/// How long a link's writer is given, after its reader ended, to drain what
/// it holds and send its `Bye` before the supervisor abandons it.
const LINK_WRITER_WAIT: Duration = Duration::from_secs(5);

/// Maximum simultaneous IPC gateway connections (pre-Hello handshakes +
/// registered live links; P2-EDGE-10). Rolling swaps use at most two
/// generations; eight leaves generous headroom for overlap/probes while
/// preventing unbounded link/queue/task multiplication.
const MAX_CONCURRENT_IPC_LINKS: usize = 8;

/// Maximum time an accepted IPC peer is given to send its initial
/// `ToServer::Hello` frame before the socket is dropped without allocating
/// an outbox or registering into [`LinkRegistry`] (P2-EDGE-10).
const IPC_HELLO_TIMEOUT: Duration = Duration::from_secs(5);

/// Everything a link needs beyond its own socket halves; one per server,
/// cloned into each link's supervisor.
#[derive(Clone)]
struct LinkEnv {
    links: Arc<LinkRegistry>,
    tasks: Arc<LinkTasks>,
    link_slots: Arc<Semaphore>,
    hello_timeout: Duration,
    global_service_requests: ServiceRequestLimiter,
    world: WorldHandle,
    store: Arc<dyn ObjectStore>,
    offer_routes: Arc<OfferRouteTable>,
    metrics: Arc<Metrics>,
    world_exit: WorldExitStatus,
    /// The web `hello` manifest every link's greeting carries.
    features: Vec<String>,
    panels: Vec<String>,
    to_gw_cap: usize,
    high_water_pct: u8,
    write_timeout: Duration,
    linkdead_grace: Duration,
}

/// The tasks of every open link — the supervisor (which runs the reader) to
/// abort and the writer to wait for — plus in-flight pre-Hello handshake tasks,
/// so the shutdown tail can end each link the way the single boundary used to
/// be ended: reader dropped, writer drained to its `Bye`.
#[derive(Default)]
struct LinkTasks {
    table: Mutex<HashMap<LinkId, (tokio::task::AbortHandle, tokio::task::JoinHandle<()>)>>,
    handshakes: Mutex<HashMap<u64, tokio::task::AbortHandle>>,
    next_handshake: AtomicU64,
}

impl LinkTasks {
    fn table(
        &self,
    ) -> MutexGuard<'_, HashMap<LinkId, (tokio::task::AbortHandle, tokio::task::JoinHandle<()>)>>
    {
        self.table.lock().unwrap_or_else(PoisonError::into_inner)
    }

    fn handshakes(&self) -> MutexGuard<'_, HashMap<u64, tokio::task::AbortHandle>> {
        self.handshakes
            .lock()
            .unwrap_or_else(PoisonError::into_inner)
    }

    fn alloc_handshake_id(&self) -> u64 {
        self.next_handshake.fetch_add(1, Ordering::Relaxed)
    }

    fn insert_handshake(&self, id: u64, handle: tokio::task::AbortHandle) {
        self.handshakes().insert(id, handle);
    }

    fn remove_handshake(&self, id: u64) {
        self.handshakes().remove(&id);
    }

    fn abort_handshakes(&self) {
        let handles: Vec<_> = self.handshakes().drain().map(|(_, h)| h).collect();
        for handle in handles {
            handle.abort();
        }
    }

    fn insert(
        &self,
        link: LinkId,
        supervisor: tokio::task::AbortHandle,
        writer: tokio::task::JoinHandle<()>,
    ) {
        self.table().insert(link, (supervisor, writer));
    }

    /// A link's writer handle, once its supervisor is done with the reader.
    fn take_writer(&self, link: LinkId) -> Option<tokio::task::JoinHandle<()>> {
        self.table().remove(&link).map(|(_, writer)| writer)
    }

    fn take_all(&self) -> Vec<(tokio::task::AbortHandle, tokio::task::JoinHandle<()>)> {
        self.table().drain().map(|(_, tasks)| tasks).collect()
    }
}

struct HandshakeGuard {
    tasks: Arc<LinkTasks>,
    id: u64,
}

impl Drop for HandshakeGuard {
    fn drop(&mut self) {
        self.tasks.remove_handshake(self.id);
    }
}

/// Accept gateways for the life of the server (doc 33 §4.3): each one must
/// acquire a bounded concurrent-link slot and complete the initial `Hello`
/// handshake within [`LinkEnv::hello_timeout`] before registering into
/// [`LinkRegistry`] or allocating an outbox (P2-EDGE-10). Never returns on its
/// own; a failed `accept` is logged and retried after [`ACCEPT_RETRY`].
async fn accept_links(listener: IpcListener, env: LinkEnv) {
    let link_slots = Arc::clone(&env.link_slots);
    accept_links_with(
        listener,
        link_slots,
        move |reader_half, writer_half, permit| {
            spawn_link_handshake(&env, reader_half, writer_half, permit);
        },
    )
    .await;
}

/// Core IPC accept loop enforcing `link_slots` before handing accepted sockets
/// to `on_admit` (P2-EDGE-10).
async fn accept_links_with<F>(listener: IpcListener, link_slots: Arc<Semaphore>, mut on_admit: F)
where
    F: FnMut(BoxRead, BoxWrite, tokio::sync::OwnedSemaphorePermit),
{
    loop {
        match listener.accept().await {
            Ok((reader_half, writer_half)) => {
                let Ok(link_permit) = Arc::clone(&link_slots).try_acquire_owned() else {
                    tracing::warn!(
                        cap = MAX_CONCURRENT_IPC_LINKS,
                        "ipc concurrent link cap reached; dropping accepted connection"
                    );
                    drop((reader_half, writer_half));
                    continue;
                };
                on_admit(reader_half, writer_half, link_permit);
            }
            Err(e) => {
                // A transient accept failure (descriptors exhausted, a peer
                // reset mid-handshake) is not the end of the server.
                tracing::error!(error = %e, "ipc accept failed; retrying");
                tokio::time::sleep(ACCEPT_RETRY).await;
            }
        }
    }
}

/// Run the server->gateway + gateway->server `Hello` handshake on a freshly
/// accepted socket BEFORE allocating the `to_gw` outbox or registering into
/// [`LinkRegistry`] (P2-EDGE-10).
async fn handshake_ipc_peer(
    reader_half: BoxRead,
    mut writer_half: BoxWrite,
    features: Vec<String>,
    panels: Vec<String>,
    metrics: &Metrics,
    write_timeout: Duration,
    hello_timeout: Duration,
) -> Option<(
    FrameReader<BoxRead>,
    BoxWrite,
    LinkVersion,
    Option<ToServer>,
)> {
    if !write_or_teardown(
        &mut writer_half,
        &ToGateway::Hello {
            proto: IPC_VERSION,
            min_proto: IPC_MIN_PROTO,
            server: server_id(),
            features,
            panels,
        },
        metrics,
        write_timeout,
        "failed to send Hello; boundary down",
    )
    .await
    {
        return None;
    }
    let mut reader = FrameReader::new(reader_half);
    let first = match tokio::time::timeout(hello_timeout, reader.read::<ToServer>()).await {
        Ok(Ok(Some(msg))) => msg,
        Ok(Ok(None)) => {
            tracing::debug!("ipc peer disconnected before Hello");
            return None;
        }
        Ok(Err(error)) => {
            tracing::warn!(%error, "ipc peer failed before Hello");
            return None;
        }
        Err(_) => {
            tracing::warn!(
                timeout_ms = hello_timeout.as_millis() as u64,
                "ipc peer did not send Hello within timeout; dropping connection"
            );
            return None;
        }
    };
    let version = LinkVersion::unknown();
    let pending_first = match first {
        ToServer::Hello { proto, min_proto } => {
            if admit_gateway(&version, proto, Some(min_proto)).is_err() {
                return None;
            }
            None
        }
        other => {
            if admit_gateway(&version, IPC_PRE_HELLO_VERSION, None).is_err() {
                return None;
            }
            Some(other)
        }
    };
    Some((reader, writer_half, version, pending_first))
}

/// Spawn the bounded pre-Hello handshake task; on success, register the link
/// and hand off to its writer and supervisor (retaining `link_permit` until
/// link teardown completes).
fn spawn_link_handshake(
    env: &LinkEnv,
    reader_half: BoxRead,
    writer_half: BoxWrite,
    link_permit: OwnedSemaphorePermit,
) {
    let handshake_id = env.tasks.alloc_handshake_id();
    let env_for_task = env.clone();
    let handle = tokio::spawn(async move {
        let _guard = HandshakeGuard {
            tasks: Arc::clone(&env_for_task.tasks),
            id: handshake_id,
        };
        let Some((reader, writer_half, version, pending_first)) = handshake_ipc_peer(
            reader_half,
            writer_half,
            env_for_task.features.clone(),
            env_for_task.panels.clone(),
            &env_for_task.metrics,
            env_for_task.write_timeout,
            env_for_task.hello_timeout,
        )
        .await
        else {
            drop(link_permit);
            return;
        };
        open_handshaked_link(
            &env_for_task,
            reader,
            writer_half,
            version,
            pending_first,
            link_permit,
        );
    });
    env.tasks
        .insert_handshake(handshake_id, handle.abort_handle());
}

/// Wire one handshaked gateway as a link: its outbox, its writer task and its
/// supervisor (the reader, then the detach).
fn open_handshaked_link(
    env: &LinkEnv,
    reader: FrameReader<BoxRead>,
    writer_half: BoxWrite,
    version: LinkVersion,
    pending_first: Option<ToServer>,
    link_permit: OwnedSemaphorePermit,
) {
    let (to_gw_tx, to_gw_rx) = mpsc::channel::<ToGateway>(env.to_gw_cap);
    // `teardown` is the one-shot this link's [`LinkSink`] notifies on overflow
    // and its writer waits on.
    let teardown = Arc::new(Notify::new());
    let sink = LinkSink::new(
        to_gw_tx,
        Arc::clone(&env.metrics),
        Arc::clone(&teardown),
        env.to_gw_cap,
        env.high_water_pct,
    );
    let link = env.links.open_link(sink, version.clone());
    let id = link.id();
    tracing::info!(link = id, "gateway connected");

    // Writer: drain this link's outbox to its socket (Hello was already sent
    // during `handshake_ipc_peer`). Exits when every holder of the outbox is
    // gone (the registry entry, the reader's handle, any request handler), OR
    // early on a per-frame write timeout / a `teardown` notification (a
    // `to_gw` overflow) — either drops the writer's socket half, EOFing the
    // link: the gateway enters its gap, reconnects, and re-attaches every held
    // session (M18).
    let (writer_done_tx, writer_done) = oneshot::channel::<()>();
    let writer = writer_loop_after_hello(
        writer_half,
        to_gw_rx,
        EmissionGate::new(version),
        Arc::clone(&env.metrics),
        teardown,
        env.write_timeout,
    );
    let writer = tokio::spawn(async move {
        writer.await;
        let _ = writer_done_tx.send(());
    });
    let supervisor = tokio::spawn(supervise_link(
        env.clone(),
        link,
        reader,
        pending_first,
        writer_done,
        link_permit,
    ));
    env.tasks.insert(id, supervisor.abort_handle(), writer);
}

/// Run one link's reader to its end, then detach what the link owned.
///
/// The reader pumps the gateway's `ToServer` traffic into the world until the
/// gateway closes the link (clean EOF), a protocol fault, or the world stops
/// accepting (a closed world channel is permanent, so the reader refuses to
/// keep answering frames it can never deliver). The writer ending first (a
/// write timeout, a `to_gw` overflow) ends the reader too: its socket half is
/// gone, and the link with it. Either way the link's connections go down as
/// `Lost` and the server runs on.
async fn supervise_link(
    env: LinkEnv,
    link: Link,
    reader: FrameReader<BoxRead>,
    pending_first: Option<ToServer>,
    mut writer_done: oneshot::Receiver<()>,
    _link_permit: OwnedSemaphorePermit,
) {
    let id = link.id();
    // Pinned on this task's stack: a `select!` that moved the reader between
    // polls could drop a half-read frame mid-await. The block ends it before
    // the detach, releasing its `Link` (an outbox sender) and its
    // `WorldHandle` clone.
    {
        let reader = reader_loop_inner(
            reader,
            env.world.clone(),
            Arc::clone(&env.store),
            Arc::clone(&env.offer_routes),
            link.clone(),
            &env.metrics,
            env.world_exit.clone(),
            false,
            pending_first,
            Some(env.global_service_requests.clone()),
        );
        tokio::pin!(reader);
        tokio::select! {
            result = &mut reader => match result {
                Ok(()) => tracing::info!(link = id, "gateway disconnected (clean EOF)"),
                // A reader that ended because the world is gone already logged
                // that at its own provenance severity; repeating it as a warn
                // would make every ordinary `@shutdown` look like a fault.
                Err(e) if e.kind() == std::io::ErrorKind::BrokenPipe => {
                    tracing::info!(link = id, error = %e, "ipc reader ended with the world already gone");
                }
                Err(e) => tracing::warn!(link = id, error = %e, "ipc reader ended on error"),
            },
            _ = &mut writer_done => {
                tracing::warn!(link = id, "link writer ended; closing the link");
            }
        }
    }
    drop(link);
    detach_link(&env, id).await;
    // The writer ends with its `Bye` once the outbox's last sender is gone:
    // the registry entry went with the close, the reader's handle above, and
    // any request handler still running finishes shortly. Bounded, so a peer
    // that stopped reading cannot hold this task.
    if let Some(mut writer) = env.tasks.take_writer(id)
        && tokio::time::timeout(LINK_WRITER_WAIT, &mut writer)
            .await
            .is_err()
    {
        tracing::warn!(link = id, "link writer did not end in time; aborting it");
        writer.abort();
    }
}

/// A link ended: detach every connection it owned, each as if its gateway had
/// sent `ConnDown { reason: Lost }`, and reap the actors it leaves link-dead
/// after the grace the gateway would have given them. Under the registry's
/// lifecycle lock, so a link re-announcing one of these connections cannot
/// get its `ConnUp` into the world ahead of this `ConnDown`.
async fn detach_link(env: &LinkEnv, id: LinkId) {
    let _lifecycle = env.links.lifecycle().lock().await;
    let Some(detached) = env.links.close(id) else {
        return;
    };
    for (conn, actor) in &detached.conns {
        if !env
            .world
            .inbound(Inbound::ConnDown {
                conn: *conn,
                actor: *actor,
                reason: DisconnectKind::Lost,
            })
            .await
        {
            // The world is gone; there is nobody to tell.
            return;
        }
    }
    if detached.actors.is_empty() {
        return;
    }
    // The gateway's own reaper would have sent each `SessionGone` after its
    // grace; the gateway is gone, so the server sends them. The world ignores
    // a stale one (the actor reconnected, here or on another link).
    let world = env.world.clone();
    let grace = env.linkdead_grace;
    let actors = detached.actors;
    tokio::spawn(async move {
        tokio::time::sleep(grace).await;
        for actor in actors {
            if !world.inbound(Inbound::SessionGone { actor }).await {
                break;
            }
        }
    });
}

/// Stop the world and wait for it, bounded.
///
/// BOUNDED (WS22-S3): a world that will not stop must not hold this process
/// open in silence. The bound is strictly longer than the world's own
/// shutdown grace, so the designed slow path — waiting out a pending exact
/// commit — is never read as a hung world. `None` is the timeout, which the
/// caller turns into [`ExitClass::WorldJoinTimeout`].
async fn stop_world(
    world: &WorldHandle,
    world_join: &mut tokio::task::JoinHandle<WorldOutcome>,
) -> Option<Result<WorldOutcome, tokio::task::JoinError>> {
    world.inbound(Inbound::Control(ControlMsg::Shutdown)).await;
    match tokio::time::timeout(world_task::WORLD_JOIN_TIMEOUT, world_join).await {
        Ok(joined) => Some(joined),
        Err(_) => {
            tracing::error!(
                bound_s = world_task::WORLD_JOIN_TIMEOUT.as_secs(),
                "world task did not join within its bound; shutting down without it"
            );
            None
        }
    }
}

/// Turn the world task's ending into this process's exit.
///
/// A world that walked out of its own state machine is an ordinary exit —
/// `@shutdown` and the boundary's own `ControlMsg::Shutdown` both land here.
/// Anything else is a fault the process must NOT survive quietly: systemd
/// heals the forked half by restarting the unit (D2; `Restart=on-failure`),
/// and it only knows to do that if this process stops and says so. `main` maps the `Err` to
/// [`ExitCode::FAILURE`](std::process::ExitCode).
fn world_exit_result(result: Result<WorldOutcome, tokio::task::JoinError>) -> Result<(), String> {
    match result {
        Ok(WorldOutcome::Clean) => Ok(()),
        Ok(WorldOutcome::Faulted(fault)) => Err(format!(
            "world task faulted at {}: {}",
            fault.site, fault.detail
        )),
        // The dispatch boundary cannot cover a panic across an `.await`, so the
        // task's own `JoinError` is the net for those — and for a world task
        // that was cancelled out from under this function.
        Err(e) if e.is_panic() => Err(format!(
            "world task panicked outside its dispatch boundary: {e}"
        )),
        Err(e) => Err(format!("world task ended without a value: {e}")),
    }
}

/// The socket writer: send [`ToGateway::Hello`] (carrying the panel manifest
/// and this build's protocol window), then forward each queued message through
/// the link's [`EmissionGate`] (doc 33 §4.1: a frame the gateway's announced
/// version cannot decode is withheld or downgraded, never sent). On the channel
/// closing (world gone) it sends a final [`ToGateway::Bye`] and returns.
///
/// The greeting and the health tick bypass the gate: both predate the window,
/// and the greeting goes out before the gateway has announced anything.
///
/// Two M18 teardown paths return early, each dropping `w` (the link EOFs; the
/// gateway enters its gap, reconnects, and heals the held sessions via
/// ReAnnounce → re-attach; the server and its other links run on, doc 33 GG.2):
///
/// - **write timeout** — each [`write_frame`](mush_ipc::write_frame) is wrapped
///   in `write_timeout`; a connected-but-not-draining peer that blocks past it
///   is wedged, so we count it (`ipc_write_timeouts_total`), warn, and return.
/// - **`to_gw` overflow** — the link's [`LinkSink`] `notify`s `teardown` when it
///   hits a full channel; the drain `select!` takes that arm and returns.
///
/// Never skip-a-message-and-continue: a full socket buffer means the next write
/// blocks too, and skipping could drop a keyframe — the boundary teardown +
/// re-attach is the correct heal.
#[allow(clippy::too_many_arguments, dead_code)]
async fn writer_loop(
    mut w: BoxWrite,
    rx: mpsc::Receiver<ToGateway>,
    gate: EmissionGate,
    features: Vec<String>,
    panels: Vec<String>,
    metrics: Arc<Metrics>,
    teardown: Arc<Notify>,
    write_timeout: Duration,
) {
    if !write_or_teardown(
        &mut w,
        &ToGateway::Hello {
            proto: IPC_VERSION,
            min_proto: IPC_MIN_PROTO,
            server: server_id(),
            features,
            panels,
        },
        &metrics,
        write_timeout,
        "failed to send Hello; boundary down",
    )
    .await
    {
        return;
    }
    writer_loop_after_hello(w, rx, gate, metrics, teardown, write_timeout).await;
}

fn build_world_metrics_snapshot(metrics: &Metrics) -> mush_ipc::WorldMetricsSnapshot {
    let s = metrics.snapshot();
    mush_ipc::WorldMetricsSnapshot {
        commands_total: s.commands_total,
        command_deferred_total: s.command_deferred_total,
        command_defer_timed_out_total: s.command_defer_timed_out_total,
        world_panics_total: s.world_panics_total,
        loop_lag_last_ms: s.loop_lag_last_ms,
        loop_lag_max_ms: s.loop_lag_max_ms,
        lag_buckets: s.lag_buckets,
        lag_count: s.lag_count,
        lag_sum_ms: s.lag_sum_ms,
        world_loop_last_iter_unix: s.world_loop_last_iter_unix,
        scheduler_queue_depth: s.scheduler_queue_depth,
        rooms: s.rooms,
        exits: s.exits,
        things: s.things,
        players: s.players,
        npcs: s.npcs,
        store_read_only: s.store_read_only,
        integrity_frozen: s.integrity_frozen,
        store_write_queue_depth: s.store_write_queue_depth,
        store_legacy_queue_depth: s.store_legacy_queue_depth,
        store_authoritative_queue_depth: s.store_authoritative_queue_depth,
        store_control_queue_depth: s.store_control_queue_depth,
        store_last_ack_unix: s.store_last_ack_unix,
        auth_slot_held: s.auth_slot_held,
        auth_slot_held_since_unix: s.auth_slot_held_since_unix,
        auth_hold_last_ms: s.auth_hold_last_ms,
        auth_hold_max_ms: s.auth_hold_max_ms,
        auth_hold_buckets: s.auth_hold_buckets,
        auth_hold_count: s.auth_hold_count,
        auth_hold_sum_ms: s.auth_hold_sum_ms,
        auth_bytes_last: s.auth_bytes_last,
        auth_bytes_buckets: s.auth_bytes_buckets,
        auth_bytes_count: s.auth_bytes_count,
        auth_bytes_sum: s.auth_bytes_sum,
        auth_writes_last: s.auth_writes_last,
        auth_writes_buckets: s.auth_writes_buckets,
        auth_writes_count: s.auth_writes_count,
        auth_writes_sum: s.auth_writes_sum,
        auth_commits_finalized_total: s.auth_commits_finalized_total,
        auth_commits_refused_total: s.auth_commits_refused_total,
        auth_commits_integrity_total: s.auth_commits_integrity_total,
        auth_commits_quarantined_total: s.auth_commits_quarantined_total,
        auth_phase_reserve_buckets: s.auth_phase_reserve_buckets,
        auth_phase_reserve_count: s.auth_phase_reserve_count,
        auth_phase_reserve_sum_ms: s.auth_phase_reserve_sum_ms,
        auth_phase_reconcile_buckets: s.auth_phase_reconcile_buckets,
        auth_phase_reconcile_count: s.auth_phase_reconcile_count,
        auth_phase_reconcile_sum_ms: s.auth_phase_reconcile_sum_ms,
        auth_phase_checkpoint_buckets: s.auth_phase_checkpoint_buckets,
        auth_phase_checkpoint_count: s.auth_phase_checkpoint_count,
        auth_phase_checkpoint_sum_ms: s.auth_phase_checkpoint_sum_ms,
        store_batch_ms_buckets: s.store_batch_ms_buckets,
        store_batch_ms_count: s.store_batch_ms_count,
        store_batch_ms_sum: s.store_batch_ms_sum,
        store_batch_ops_buckets: s.store_batch_ops_buckets,
        store_batch_ops_count: s.store_batch_ops_count,
        store_batch_ops_sum: s.store_batch_ops_sum,
        npc_active: s.npc_active,
        npc_thinking: s.npc_thinking,
        npc_decisions_ready: s.npc_decisions_ready,
        npc_decisions_leased: s.npc_decisions_leased,
        npc_decisions_resolving: s.npc_decisions_resolving,
        economy_journal_entries: s.economy_journal_entries,
        economy_journal_per_hour: s.economy_journal_per_hour,
        economy_replay_us_per_entry: s.economy_replay_us_per_entry,
        economy_replay_ms: s.economy_replay_ms,
        economy_fetch_ms: s.economy_fetch_ms,
        market_settle_buckets: s.market_settle_buckets,
        market_settle_count: s.market_settle_count,
        market_settle_sum_ms: s.market_settle_sum_ms,
        market_settle_last_ms: s.market_settle_last_ms,
        market_settle_max_ms: s.market_settle_max_ms,
        ledger_archive_chunks: s.ledger_archive_chunks,
        ledger_archive_purged_chunks: s.ledger_archive_purged_chunks,
        ledger_resident_bytes: s.ledger_resident_bytes,
        ledger_archive_last_pass_unix: s.ledger_archive_last_pass_unix,
        ledger_archive_last_pass_ok: s.ledger_archive_last_pass_ok,
        ipc_to_gw_overflow_total: s.ipc_to_gw_overflow_total,
        ipc_reannounce_protocol_violations_total: s.ipc_reannounce_protocol_violations_total,
        ipc_retained_claims_reaped_total: s.ipc_retained_claims_reaped_total,
        coordinator_preflight_deferred_total: s.coordinator_preflight_deferred_total,
        ipc_queue_high_water_to_gw: s.ipc_queue_high_water_to_gw,
        ipc_links: s.ipc_links,
        ipc_links_total: s.ipc_links_total,
        ipc_duplicate_conn_ids_total: s.ipc_duplicate_conn_ids_total,
        ipc_link_detached_conns_total: s.ipc_link_detached_conns_total,
        commit_pending_barrier_refused_total: s.commit_pending_barrier_refused_total,
        commit_pending_reattach_coalesced_total: s.commit_pending_reattach_coalesced_total,
        commit_pending_reattach_rejected_total: s.commit_pending_reattach_rejected_total,
        commit_pending_barriers: s.commit_pending_barriers,
        commit_pending_reattach_records: s.commit_pending_reattach_records,
        commit_pending_operational_bytes: s.commit_pending_operational_bytes,
        commit_pending_sends: s.commit_pending_sends,
        commit_pending_effects: s.commit_pending_effects,
        llm_enabled: s.llm_enabled,
        llm_globally_disabled: s.llm_globally_disabled,
        llm_features: s
            .llm_features
            .into_iter()
            .map(|f| mush_ipc::WorldLlmFeatureStat {
                feature: f.feature,
                provider: f.provider,
                calls: f.calls,
                refusals: f.refusals,
                budget_trips: f.budget_trips,
                disabled: f.disabled,
                errors: f.errors,
                input_tokens: f.input_tokens,
                output_tokens: f.output_tokens,
                cost_usd: f.cost_usd,
            })
            .collect(),
        llm_today_input_tokens: s.llm_today.input_tokens,
        llm_today_output_tokens: s.llm_today.output_tokens,
        llm_today_cost_usd: s.llm_today.cost_usd,
    }
}

/// Maximum already-queued `ToGateway` frames coalesced into one IPC socket
/// `write_all` + `flush` batch (cuts room/channel broadcast syscalls & flushes).
const IPC_TO_GW_BATCH_MAX_FRAMES: usize = 64;
/// Soft byte budget per coalesced `ToGateway` write batch before flushing.
const IPC_TO_GW_BATCH_MAX_BYTES: usize = 256 * 1024;

async fn writer_loop_after_hello(
    mut w: BoxWrite,
    mut rx: mpsc::Receiver<ToGateway>,
    gate: EmissionGate,
    metrics: Arc<Metrics>,
    teardown: Arc<Notify>,
    write_timeout: Duration,
) {
    let mut health_tick = tokio::time::interval(Duration::from_secs(1));
    health_tick.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Skip);
    let mut metrics_tick = tokio::time::interval(Duration::from_secs(5));
    metrics_tick.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Skip);
    let mut scratch = Vec::with_capacity(8192);
    loop {
        tokio::select! {
            _ = health_tick.tick() => {
                let sample = ToGateway::WorldHealth {
                    world_loop_unixtime: metrics.world_loop_last_iter_unix(),
                    loop_lag_ms: metrics.world_loop_lag_ms(),
                    store_ok: metrics.store_ok(),
                    integrity_ok: metrics.integrity_ok(),
                };
                if !write_or_teardown(&mut w, &sample, &metrics, write_timeout,
                    "health write failed; boundary down").await {
                    return;
                }
            }
            _ = metrics_tick.tick() => {
                let msg = ToGateway::WorldMetricsSnapshot(Box::new(build_world_metrics_snapshot(
                    &metrics,
                )));
                let Some(msg) = gate.admit(msg) else {
                    continue;
                };
                if !write_or_teardown(&mut w, &msg, &metrics, write_timeout,
                    "metrics snapshot write failed; boundary down").await {
                    return;
                }
            }
            msg = rx.recv() => match msg {
                Some(msg) => {
                    scratch.clear();
                    let mut encoded_frames = 0_usize;
                    let mut first = Some(msg);
                    while encoded_frames < IPC_TO_GW_BATCH_MAX_FRAMES
                        && scratch.len() < IPC_TO_GW_BATCH_MAX_BYTES
                    {
                        let next_msg = match first.take() {
                            Some(m) => m,
                            None => match rx.try_recv() {
                                Ok(m) => m,
                                Err(_) => break,
                            },
                        };
                        let introduced_at = next_msg.introduced_at();
                        let Some(admitted) = gate.admit(next_msg) else {
                            tracing::debug!(
                                introduced_at,
                                link_version = gate.link().effective(),
                                "frame withheld by the emission gate: the gateway on this link \
                                 predates it"
                            );
                            continue;
                        };
                        if let Err(e) = mush_ipc::encode_frame_into(&admitted, &mut scratch) {
                            tracing::warn!(error = %e, "ipc encode failed; boundary down");
                            return;
                        }
                        encoded_frames += 1;
                    }
                    if encoded_frames == 0 {
                        continue;
                    }
                    if !write_bytes_or_teardown(
                        &mut w,
                        &scratch,
                        &metrics,
                        write_timeout,
                        "ipc write failed; boundary down",
                    )
                    .await
                    {
                        return;
                    }
                    if scratch.capacity() > IPC_TO_GW_BATCH_MAX_BYTES * 2 {
                        scratch = Vec::with_capacity(8192);
                    }
                }
                // Every `to_gw_tx` dropped (world gone): clean shutdown.
                None => break,
            },
            // A `to_gw` overflow: the sink notified us. Drop `w` (return) to EOF
            // the link — the gateway's re-attach re-renders every session.
            () = teardown.notified() => {
                tracing::warn!(dir = "to_gw", "ipc queue overflow; tearing down the link");
                return;
            }
        }
    }
    // Best-effort Bye on a clean shutdown — timeout-guarded so a wedged peer
    // cannot hang the exit.
    let _ = tokio::time::timeout(
        write_timeout,
        mush_ipc::write_frame(&mut w, &ToGateway::Bye),
    )
    .await;
}

/// Write pre-encoded frame bytes under `write_timeout`. Returns `true` on
/// success; on a write error or an elapsed timeout it logs a warn (counting
/// the timeout as an `ipc_write_timeouts_total`) and returns `false` so the
/// caller tears the boundary down by returning (dropping the socket).
async fn write_bytes_or_teardown(
    w: &mut BoxWrite,
    bytes: &[u8],
    metrics: &Metrics,
    write_timeout: Duration,
    err_context: &str,
) -> bool {
    match tokio::time::timeout(write_timeout, mush_ipc::write_bytes(w, bytes)).await {
        Ok(Ok(())) => true,
        Ok(Err(e)) => {
            tracing::warn!(error = %e, "{err_context}");
            false
        }
        Err(_) => {
            metrics.ipc_write_timeout();
            tracing::warn!(
                timeout_ms = write_timeout.as_millis() as u64,
                "ipc write timed out; peer wedged, tearing down boundary"
            );
            false
        }
    }
}

/// Write one frame under `write_timeout`. Returns `true` on success; on a write
/// error or an elapsed timeout it logs a warn (counting the timeout as an
/// `ipc_write_timeouts_total`) and returns `false` so the caller tears the
/// boundary down by returning (dropping the socket).
async fn write_or_teardown(
    w: &mut BoxWrite,
    msg: &ToGateway,
    metrics: &Metrics,
    write_timeout: Duration,
    err_context: &str,
) -> bool {
    match tokio::time::timeout(write_timeout, mush_ipc::write_frame(w, msg)).await {
        Ok(Ok(())) => true,
        Ok(Err(e)) => {
            tracing::warn!(error = %e, "{err_context}");
            false
        }
        Err(_) => {
            metrics.ipc_write_timeout();
            tracing::warn!(
                timeout_ms = write_timeout.as_millis() as u64,
                "ipc write timed out; peer wedged, tearing down boundary"
            );
            false
        }
    }
}

/// The socket reader: decode each [`ToServer`] frame and drive the world.
///
/// Correlated [`ServiceReq`]s are handled in detached tasks so a request whose
/// reply the world produces asynchronously never blocks the reader — and,
/// critically, the world loop itself never awaits the boundary (D4): it only
/// ever *receives* here.
#[derive(Clone)]
struct ServiceRequestLimiter {
    slots: Arc<Semaphore>,
    /// Edge latch so a hostile raw peer cannot convert Busy refusals into a
    /// warning-log flood. A successful admission rearms the warning.
    overload_warned: Arc<AtomicBool>,
}

impl ServiceRequestLimiter {
    fn new() -> Self {
        Self {
            slots: Arc::new(Semaphore::new(MAX_IN_FLIGHT_SERVICE_REQUESTS)),
            overload_warned: Arc::new(AtomicBool::new(false)),
        }
    }

    fn try_admit(&self) -> Result<OwnedSemaphorePermit, ServiceResp> {
        match Arc::clone(&self.slots).try_acquire_owned() {
            Ok(permit) => {
                self.overload_warned.store(false, Ordering::Relaxed);
                Ok(permit)
            }
            Err(_) => {
                if !self.overload_warned.swap(true, Ordering::Relaxed) {
                    tracing::warn!(
                        cap = MAX_IN_FLIGHT_SERVICE_REQUESTS,
                        "ipc service-request handlers full; refusing request"
                    );
                }
                Err(ServiceResp::Busy)
            }
        }
    }
}

#[derive(Clone, Copy, Debug, Default)]
struct ServerConnectionClaims {
    count: usize,
    bytes: usize,
}

/// How many times an exact gateway replay may re-arm one retained claim
/// before the server gives up on it.
///
/// A retained claim is the honest answer to a store or world state that could
/// neither prove nor deny the request's durable fate; the gateway's own replay
/// (its custody copy survives, because retention publishes no disposition) is
/// what re-runs the read-only preflight. This bound is what keeps that from
/// being an unbounded loop: after it, the server surrenders custody and hands
/// the request back with `Rejected { retryable: true }`.
const MAX_CLAIM_REARMS: u8 = 3;

/// How long one claim may sit in [`ClaimState::Retained`] before the reaper
/// frees its custody outright.
///
/// Retention costs the gateway nothing — it publishes no disposition, so the
/// gateway keeps its own replay copy — but it does cost the *server* a custody
/// slot, and only [`ServerInputClaims::dispose`] returns one. Fill a
/// connection's `MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION` slots with
/// retentions and that connection answers `Full` for the life of the boundary;
/// this TTL is the floor under that.
///
/// The number is derived from the gateway's replay cadence, because a replay
/// that re-arms a claim has to win the race against the reaper: a reaped claim
/// the gateway replays returns as a *fresh* `New` admission with a fresh
/// re-arm budget, so a reaper that fired early would be a loop rather than a
/// bound. The gateway re-sends a held request only when it replays its whole
/// input custody onto a fresh boundary, and the slowest heal it can take is
/// roughly `EXIT_WAIT` (5 s) + `BACKOFF_CAP` (5 s) + `RECONNECT_TIMEOUT`
/// (10 s) + `RESYNC_TIMEOUT` (10 s) ≈ 30 s — the same order as the gateway's
/// own `CRASH_WINDOW`. This is **10×** that, so the reaper is the slow path.
const RETAINED_CLAIM_TTL: Duration = Duration::from_secs(300);

/// How often the retained-claim reaper wakes to scan for expired retentions.
///
/// A tenth of [`RETAINED_CLAIM_TTL`], so a reaped claim's real age is within
/// 10% of the TTL. Each pass is one bounded scan of a table the admission cap
/// already holds at `MAX_IN_FLIGHT_GATEWAY_INPUTS`.
const RETAINED_CLAIM_REAP_INTERVAL: Duration = Duration::from_secs(30);

/// The two custody states one server claim can be in.
///
/// `Active` means some handler owns this uid's single disposition. `Retained`
/// means no handler does: the request's durable fate is unproven, both sides
/// still hold it, and the next exact replay re-arms it. The instant is
/// [`tokio::time::Instant`] — `std::time::Instant` does not move under
/// `tokio::time::pause`, so a test could not reach the age this records.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum ClaimState {
    Active {
        rearms: u8,
    },
    Retained {
        since: tokio::time::Instant,
        reason: &'static str,
        rearms: u8,
    },
}

impl ClaimState {
    /// How many times this claim has already been re-armed — carried across
    /// the flip back to `Active`, because it is the *claim's* budget and not
    /// one retention's.
    const fn rearms(self) -> u8 {
        match self {
            ClaimState::Active { rearms } | ClaimState::Retained { rearms, .. } => rearms,
        }
    }
}

#[derive(Clone, Debug)]
struct ServerLegacyClaim {
    request: GatewayRequest,
    bytes: usize,
    state: ClaimState,
}

/// Server-side bounded pre-ownership custody.
///
/// Legacy commands remain here until the gateway releases its replay copy.
/// Coordinator actions remain here until exact intent ownership (or a proven
/// pre-intent refusal). Independent limits defend against a raw IPC peer that
/// ignores the gateway's own custody caps.
#[derive(Default)]
struct ServerInputClaims {
    entries: HashMap<RequestUid, ServerLegacyClaim>,
    per_connection: HashMap<u64, ServerConnectionClaims>,
    bytes: usize,
    capacity_warned: bool,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum ServerClaimAdmission {
    New,
    Duplicate,
    /// An exact replay of a *retained* claim: custody was already held, the
    /// claim is now `Active` again under the same lock that read it, and the
    /// caller owes it one fresh handler. Flipping the state here — rather than
    /// letting the caller do it after the guard drops — is what stops two
    /// concurrent replays from spawning two handlers for one uid.
    Rearm,
    /// A retained claim that has spent its re-arm budget. `admit` has already
    /// disposed of it; the caller owes the gateway a terminal answer.
    Exhausted,
    Full {
        warn: bool,
    },
    Invalid,
    Conflict,
}

/// What a peer-driven `GatewayReleased` did to one claim.
///
/// The claim's kind and its custody state travel together so the reader loop
/// can branch on the outcome without re-matching a payload the table has
/// already classified under the lock.
#[derive(Clone, Debug, PartialEq)]
enum ServerClaimRelease {
    /// No claim under that uid: a duplicate or stale release.
    Unknown,
    /// A legacy command claim. Server custody is surrendered and the request
    /// is the caller's to enqueue exactly once.
    Legacy(GatewayRequest),
    /// A coordinator action claim, still in coordinator custody. The peer does
    /// not own an action's fate: the claim is left in the table for
    /// `handle_authoritative_input` to dispose, and it is never enqueued as
    /// `Inbound`.
    CoordinatorHeld,
}

impl ServerInputClaims {
    fn admit(&mut self, request: GatewayRequest) -> ServerClaimAdmission {
        if !request.has_valid_uid() {
            return ServerClaimAdmission::Invalid;
        }
        let Ok(bytes) = request.input.logical_bytes() else {
            return ServerClaimAdmission::Invalid;
        };
        if let Some(existing) = self.entries.get_mut(&request.uid) {
            if existing.request != request {
                return ServerClaimAdmission::Conflict;
            }
            match existing.state {
                // A handler owns this uid's disposition already.
                ClaimState::Active { .. } => return ServerClaimAdmission::Duplicate,
                ClaimState::Retained {
                    since,
                    reason,
                    rearms,
                } if rearms < MAX_CLAIM_REARMS => {
                    existing.state = ClaimState::Active { rearms: rearms + 1 };
                    tracing::warn!(
                        request = %request.uid,
                        reason,
                        retained_for_ms = since.elapsed().as_millis(),
                        rearms = rearms + 1,
                        "re-arming a retained coordinator claim on an exact replay"
                    );
                    return ServerClaimAdmission::Rearm;
                }
                // Out of re-arms: stop holding a request nobody can resolve.
                ClaimState::Retained { reason, .. } => {
                    tracing::error!(
                        request = %request.uid,
                        reason,
                        max = MAX_CLAIM_REARMS,
                        "retained claim exhausted its re-arm budget; surrendering custody"
                    );
                }
            }
            self.dispose(request.uid);
            return ServerClaimAdmission::Exhausted;
        }

        let conn = request.input.conn();
        let account = self.per_connection.get(&conn).copied().unwrap_or_default();
        let full = self.entries.len() >= MAX_IN_FLIGHT_GATEWAY_INPUTS
            || self.bytes.saturating_add(bytes) > MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES
            || account.count >= MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION
            || account.bytes.saturating_add(bytes)
                > MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES_PER_CONNECTION;
        if full {
            let warn = !self.capacity_warned;
            self.capacity_warned = true;
            return ServerClaimAdmission::Full { warn };
        }

        self.entries.insert(
            request.uid,
            ServerLegacyClaim {
                request,
                bytes,
                state: ClaimState::Active { rearms: 0 },
            },
        );
        self.bytes += bytes;
        let account = self.per_connection.entry(conn).or_default();
        account.count += 1;
        account.bytes += bytes;
        self.capacity_warned = false;
        ServerClaimAdmission::New
    }

    /// Park one claim in [`ClaimState::Retained`]: this handler is finished
    /// but the request's durable fate is *unproven*, so custody is kept rather
    /// than answered with a disposition that would be a lie in one direction
    /// or the other.
    ///
    /// Nothing is published, which is precisely what leaves the gateway's own
    /// replay copy in place: its next replay of this uid re-arms the claim
    /// (see [`ServerInputClaims::admit`]) and re-runs the read-only preflight.
    /// Returns `false` if the claim is already gone — a drifted caller, not a
    /// state to invent.
    fn retain(&mut self, uid: RequestUid, reason: &'static str) -> bool {
        let Some(claim) = self.entries.get_mut(&uid) else {
            return false;
        };
        claim.state = ClaimState::Retained {
            since: tokio::time::Instant::now(),
            reason,
            rearms: claim.state.rearms(),
        };
        true
    }

    /// Free every claim that has been [`ClaimState::Retained`] for longer than
    /// `ttl`, reporting the uids so one pass can be logged as one line.
    ///
    /// A reaped claim is answered with the same silence retention itself keeps:
    /// no disposition at all. That is what makes the reap safe — the gateway
    /// still holds its replay copy, so nothing is lost, and its next replay is
    /// admitted as an ordinary `New` claim. What the reap buys back is the
    /// custody slot, through [`ServerInputClaims::dispose`]'s saturating
    /// accounting, so a connection that filled its budget with retentions is
    /// not `Full` forever.
    ///
    /// `Active` claims are never touched: a handler still owns each one's
    /// single disposition, and an entry taken out from under it would let a
    /// replay of that uid spawn a second handler.
    fn reap_retained(&mut self, ttl: Duration) -> Vec<RequestUid> {
        let expired: Vec<RequestUid> = self
            .entries
            .iter()
            .filter_map(|(uid, claim)| match claim.state {
                ClaimState::Retained { since, .. } if since.elapsed() >= ttl => Some(*uid),
                _ => None,
            })
            .collect();
        for uid in &expired {
            let _ = self.dispose(*uid);
        }
        expired
    }

    /// Free one connection's retained claims because that connection detached.
    ///
    /// A detached connection has no session left to answer, and its retentions
    /// are waiting on a replay that will now never come from it — but the
    /// custody they hold is charged to a `per_connection` account that a
    /// reconnect reuses. `Active` claims survive for the same reason the reap
    /// leaves them alone.
    ///
    /// This is a full scan of `entries`, bounded by the admission cap
    /// `MAX_IN_FLIGHT_GATEWAY_INPUTS`, because `per_connection` keys **counts
    /// only**: there is no uid index on this table and WS03-S15 deliberately
    /// adds none, so anything restructuring the table later should know it is
    /// building that index from scratch.
    fn release_connection_retained(&mut self, conn: u64) -> Vec<RequestUid> {
        let detached: Vec<RequestUid> = self
            .entries
            .iter()
            .filter_map(|(uid, claim)| {
                let retained = matches!(claim.state, ClaimState::Retained { .. });
                (retained && claim.request.input.conn() == conn).then_some(*uid)
            })
            .collect();
        for uid in &detached {
            let _ = self.dispose(*uid);
        }
        detached
    }

    /// Surrender custody of one claim unconditionally and reconcile the
    /// accounting. This is the *owner's* disposal path: the coordinator (and
    /// the legacy release below) already decided this request's fate.
    fn dispose(&mut self, uid: RequestUid) -> Option<GatewayRequest> {
        let held = self.entries.remove(&uid)?;
        let conn = held.request.input.conn();
        self.bytes = self.bytes.saturating_sub(held.bytes);
        if let Some(account) = self.per_connection.get_mut(&conn) {
            account.count = account.count.saturating_sub(1);
            account.bytes = account.bytes.saturating_sub(held.bytes);
            if account.count == 0 {
                self.per_connection.remove(&conn);
            }
        }
        if self.entries.len() < MAX_IN_FLIGHT_GATEWAY_INPUTS
            && self.bytes < MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES
        {
            self.capacity_warned = false;
        }
        Some(held.request)
    }

    /// The peer-driven release: the gateway says it has dropped its replay
    /// copy of one request.
    ///
    /// A legacy command is the only kind the gateway may release this way, and
    /// releasing it is what authorizes execution. A coordinator action is
    /// released by its disposition instead, so a release naming one is refused
    /// twice over: custody stays in the table for the in-flight handler, and
    /// the payload never becomes an `Inbound`.
    fn release(&mut self, uid: RequestUid) -> ServerClaimRelease {
        let Some(held) = self.entries.get(&uid) else {
            return ServerClaimRelease::Unknown;
        };
        if matches!(held.request.input, GatewayInput::Action(_)) {
            return ServerClaimRelease::CoordinatorHeld;
        }
        match self.dispose(uid) {
            Some(request) => ServerClaimRelease::Legacy(request),
            None => ServerClaimRelease::Unknown,
        }
    }

    /// One consistent custody reading: held claims and held bytes taken under
    /// the same guard, so a log line can never pair a count from one instant
    /// with a byte total from another.
    fn capacity_snapshot(&self) -> (usize, usize) {
        (self.entries.len(), self.bytes)
    }
}

/// The crate's single mutex-poison policy for the IPC claim table.
///
/// A panic anywhere in a claim path used to poison this mutex and then abort
/// the reader loop for *every* connection on the next lock. Claim mutations
/// are short, non-reentrant, and already reconciled by [`ServerInputClaims::release`]'s
/// saturating arithmetic, so a poisoned table is recovered rather than
/// escalated — the same policy the writer mailbox already chose in
/// [`crate::world_task`].
pub(crate) fn claims_guard(claims: &Mutex<ServerInputClaims>) -> MutexGuard<'_, ServerInputClaims> {
    claims.lock().unwrap_or_else(PoisonError::into_inner)
}

/// Admit one request and read the resulting custody in a single lock
/// acquisition, so the overload log reports a snapshot that actually existed.
pub(crate) fn admit_with_custody_snapshot(
    claims: &Mutex<ServerInputClaims>,
    request: GatewayRequest,
) -> (ServerClaimAdmission, usize, usize) {
    let mut claims = claims_guard(claims);
    let admission = claims.admit(request);
    let (held, bytes) = claims.capacity_snapshot();
    (admission, held, bytes)
}

fn request_disposition(
    sink: &LinkSink,
    request: RequestUid,
    disposition: GatewayRequestDisposition,
) {
    sink.send(ToGateway::RequestDisposition {
        request,
        disposition,
    });
}

fn release_input_claim(
    claims: &Arc<Mutex<ServerInputClaims>>,
    request: RequestUid,
) -> Option<GatewayRequest> {
    claims_guard(claims).dispose(request)
}

/// Keep custody of one coordinator claim without publishing a disposition,
/// because the request's durable fate could be neither proved nor denied.
///
/// This is the *only* honest answer for an ambiguous outcome: `Busy` and
/// `Rejected` both assert "no intent exists", which a store that never
/// answered cannot support, and `Owned` asserts one does. Retention asserts
/// nothing and costs the gateway nothing — it still holds its replay copy —
/// so its next replay re-arms the claim and re-runs the read-only lookup.
fn retain_input_claim(
    claims: &Arc<Mutex<ServerInputClaims>>,
    request: RequestUid,
    reason: &'static str,
) {
    if claims_guard(claims).retain(request, reason) {
        tracing::warn!(
            %request,
            reason,
            "coordinator custody retained; awaiting an exact gateway replay"
        );
    } else {
        // Only a drifted caller reaches this: the claim was disposed of by
        // some other path while its handler still believed it owned it.
        tracing::error!(
            %request,
            reason,
            "retention named a claim the custody table no longer holds"
        );
    }
}

/// The retained-claim reaper's handle, which aborts the task when it drops.
///
/// The reaper is spawned inside [`reader_loop`] and must not outlive it. That
/// loop has several early `return Err(..)` exits — the raw-input guard, the
/// invalid/conflicting-identity arms, every `world_is_gone` — and `serve` can
/// also drop the reader future outright, so a task cancelled only at the tail
/// of the function would survive most of the ways the boundary actually ends,
/// holding an `Arc` to a claim table nobody else can reach.
///
/// Two independent mechanisms end it, because an abort is scheduling and the
/// stop signal is not: dropping `_stop` closes the reaper's oneshot, which the
/// sleep is selected against, so a reaper parked for the whole interval wakes
/// and returns at once instead of sleeping through the teardown; and the abort
/// covers a reaper caught mid-pass. The claim table is held only by a `Weak`,
/// so even a reaper that somehow outlived both finds nothing to reap.
struct RetainedClaimReaper {
    handle: tokio::task::JoinHandle<()>,
    _stop: tokio::sync::oneshot::Sender<()>,
}

impl Drop for RetainedClaimReaper {
    fn drop(&mut self) {
        self.handle.abort();
    }
}

/// Spawn the boundary's retained-claim reaper.
///
/// Retention (WS03-S4) is the honest answer to an unprovable durable fate, but
/// it is only bounded while replays keep arriving. Within one long-lived
/// boundary no replay ever comes — the gateway re-sends its custody pool on
/// re-attach, and a re-attach means a *new* boundary with an empty table — so
/// without this pass a retained claim holds its slot until the boundary ends.
///
/// The reap publishes nothing: see [`ServerInputClaims::reap_retained`].
fn spawn_retained_claim_reaper(
    claims: &Arc<Mutex<ServerInputClaims>>,
    metrics: &Arc<Metrics>,
) -> RetainedClaimReaper {
    // WEAK on purpose: the reader loop owns the table's lifetime, and a reaper
    // that kept it alive would keep a dead boundary's custody alive with it.
    let claims = Arc::downgrade(claims);
    let metrics = Arc::clone(metrics);
    let (stop, mut stopped) = tokio::sync::oneshot::channel::<()>();
    let handle = tokio::spawn(async move {
        loop {
            tokio::select! {
                () = tokio::time::sleep(RETAINED_CLAIM_REAP_INTERVAL) => {}
                // The reader loop dropped the guard: stop now rather than
                // finish a sleep the boundary has no use for.
                _ = &mut stopped => return,
            }
            let Some(claims) = claims.upgrade() else {
                return;
            };
            // The guard is a statement temporary: the claim table's mutex is
            // never held across the awaits above or below it.
            let reaped = claims_guard(&claims).reap_retained(RETAINED_CLAIM_TTL);
            drop(claims);
            if !reaped.is_empty() {
                metrics.ipc_retained_claims_reaped(reaped.len() as u64);
                tracing::warn!(
                    reaped = reaped.len(),
                    ttl_s = RETAINED_CLAIM_TTL.as_secs(),
                    "freed retained coordinator claims that aged out; the gateway keeps its replay copies"
                );
                for request in reaped {
                    tracing::debug!(%request, "retained claim reaped");
                }
            }
        }
    });
    RetainedClaimReaper {
        handle,
        _stop: stop,
    }
}

async fn handle_authoritative_input(
    request: GatewayRequest,
    routes: Arc<OfferRouteTable>,
    world: WorldHandle,
    store: Arc<dyn ObjectStore>,
    sink: LinkSink,
    claims: Arc<Mutex<ServerInputClaims>>,
    metrics: Arc<Metrics>,
) {
    let uid = request.uid;
    let (conn, actor) = match &request.input {
        GatewayInput::Action(input) => (input.conn, input.actor),
        _ => unreachable!("only action requests enter the coordinator handler"),
    };
    let envelope = match ActionCoordinator::gateway_ingress(&request, &routes) {
        Ok(envelope) => envelope,
        Err(detail) => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: false },
            );
            tracing::warn!(%uid, %detail, "invalid structured coordinator request");
            return;
        }
    };
    let status = match ActionCoordinator::status_id(envelope.idempotency()) {
        Ok(status) => status,
        Err(error) => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: false },
            );
            tracing::error!(%uid, error = %error, "coordinator status identity failed");
            return;
        }
    };
    let Some(authoritative_store) = store.authoritative_store() else {
        // A configuration fault, not an ambiguity: this store will never grow
        // the capability, so retention would hold the claim while every replay
        // failed identically. Answer terminally instead.
        release_input_claim(&claims, uid);
        request_disposition(
            &sink,
            uid,
            GatewayRequestDisposition::Rejected { retryable: false },
        );
        tracing::error!(%uid, "configured store lacks authoritative request capability");
        return;
    };
    let preflight_started = tokio::time::Instant::now();
    let mut preflight_delay = Duration::from_millis(100);
    let mut preflight_attempts = 0u32;
    let preflight = loop {
        preflight_attempts += 1;
        match ActionCoordinator::preflight(authoritative_store, envelope.clone()).await {
            Ok(preflight) => break preflight,
            Err(error) if error.is_transient() => {
                // Busy means "proved no intent" and would be a lie here: this
                // may be a replay whose exact intent already exists. Retry the
                // read-only lookup in place, but only for a bounded window —
                // this loop is the fast path for a store hiccup, not the
                // durable one. The durable one is retention plus the gateway's
                // own replay, which survives even a server restart.
                let spent = preflight_started.elapsed();
                if preflight_attempts >= MAX_PREFLIGHT_ATTEMPTS
                    || spent.saturating_add(preflight_delay) > PREFLIGHT_RETRY_WINDOW
                {
                    tracing::error!(
                        %uid,
                        error = %error,
                        attempts = preflight_attempts,
                        spent_ms = spent.as_millis(),
                        "coordinator preflight stayed transient to the bound"
                    );
                    // Retention is silent to the gateway on purpose, so this
                    // counter is the operator's only view of a store that is
                    // answering neither yes nor no.
                    metrics.coordinator_preflight_deferred();
                    retain_input_claim(&claims, uid, "preflight transient to the bound");
                    return;
                }
                tracing::warn!(%uid, error = %error, attempt = preflight_attempts, "coordinator preflight transient; retrying in place");
                tokio::time::sleep(preflight_delay).await;
                preflight_delay = (preflight_delay * 2).min(Duration::from_secs(5));
            }
            Err(error) => {
                // A deterministic/ambiguous store error cannot prove that no
                // intent exists. Preserve both gateway and server custody and
                // publish no lying rejection.
                tracing::error!(%uid, error = %error, "coordinator preflight could not prove request state");
                retain_input_claim(&claims, uid, "preflight could not prove request state");
                return;
            }
        }
    };

    let permit = match preflight {
        ActionPreflight::Vacant(permit) => permit,
        ActionPreflight::Pending { token, .. } => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Owned {
                    token,
                    status: status.clone(),
                },
            );
            return;
        }
        ActionPreflight::Finalized(receipt) => {
            release_input_claim(&claims, uid);
            match world.project_known_action_receipt(actor, status.clone(), &receipt) {
                Ok(projected) => request_disposition(
                    &sink,
                    uid,
                    GatewayRequestDisposition::Finished {
                        recipient: actor,
                        receipt: projected,
                    },
                ),
                Err(error) => {
                    tracing::error!(%uid, error = %error, "finalized retry projection failed");
                    request_disposition(
                        &sink,
                        uid,
                        GatewayRequestDisposition::Owned {
                            token: receipt.token(),
                            status: status.clone(),
                        },
                    );
                }
            }
            return;
        }
        ActionPreflight::Retired { .. } | ActionPreflight::Conflict => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: false },
            );
            return;
        }
        ActionPreflight::Quarantined(receipt) => {
            // Quarantine is terminal evidence: the request consumed its
            // idempotency binding and must never be planned again. It is not
            // completion, so `Finished` would be a lie — but the intent IS
            // durably owned, and `Owned` says exactly that and no more. The
            // status lookup is the honest follow-up, and it is terminal for
            // the gateway (which drops its replay copy on any disposition),
            // so no new wire variant is needed to say it.
            tracing::error!(
                %uid,
                token = %receipt.token(),
                evidence = %receipt.evidence_hash(),
                "coordinator request is quarantined; answering from the durable record"
            );
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Owned {
                    token: receipt.token(),
                    status: status.clone(),
                },
            );
            return;
        }
    };

    // Exact pending/finalized retries above are already authenticated by the
    // durable binding that created them. Only a genuinely vacant request may
    // enter planning, and that requires the current transport association.
    // This ordering lets a lost ownership acknowledgement converge even if
    // the original connection disappeared before gateway replay.
    match world.connection_ready(conn, actor).await {
        Ok(true) => {}
        Ok(false) => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: false },
            );
            tracing::warn!(%uid, conn, %actor, "coordinator request failed transport authentication");
            return;
        }
        Err(WorldReadError::Busy) => {
            release_input_claim(&claims, uid);
            request_disposition(&sink, uid, GatewayRequestDisposition::Busy);
            return;
        }
        Err(WorldReadError::Unavailable) => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: true },
            );
            return;
        }
    }

    let submission = match &request.input {
        GatewayInput::Action(input) => OfferSubmission {
            offer: input.offered_action,
            subject: input.subject.clone(),
            targets: input.targets.clone(),
            parameters: input.parameters.clone(),
        },
        _ => unreachable!("validated coordinator request changed variants"),
    };

    let watch = match world.authoritative_action(permit, submission).await {
        Ok(watch) => watch,
        Err(world_task::AuthoritativeActionStartError::Busy) => {
            release_input_claim(&claims, uid);
            request_disposition(&sink, uid, GatewayRequestDisposition::Busy);
            return;
        }
        Err(world_task::AuthoritativeActionStartError::Unavailable) => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: true },
            );
            return;
        }
        Err(world_task::AuthoritativeActionStartError::Rejected(detail)) => {
            release_input_claim(&claims, uid);
            request_disposition(
                &sink,
                uid,
                GatewayRequestDisposition::Rejected { retryable: false },
            );
            tracing::warn!(%uid, %detail, "coordinator rejected action before durable ownership");
            return;
        }
    };

    let owned = match watch.owned.await {
        Ok(Ok(staged)) => staged,
        Ok(Err(AuthoritativeCommitFailure::Refused(detail))) => {
            release_input_claim(&claims, uid);
            request_disposition(&sink, uid, GatewayRequestDisposition::Busy);
            tracing::warn!(%uid, %detail, "coordinator action refused before intent reservation");
            return;
        }
        Ok(Err(AuthoritativeCommitFailure::Integrity(detail))) => {
            tracing::error!(%uid, %detail, "coordinator ownership became ambiguous; retaining custody");
            retain_input_claim(&claims, uid, "ownership became ambiguous");
            return;
        }
        Err(_) => {
            tracing::error!(%uid, "world dropped coordinator ownership result; retaining custody");
            retain_input_claim(&claims, uid, "world dropped the ownership result");
            return;
        }
    };
    release_input_claim(&claims, uid);
    request_disposition(
        &sink,
        uid,
        GatewayRequestDisposition::Owned {
            token: owned.token,
            status: status.clone(),
        },
    );

    match watch.finished.await {
        Ok(Ok(finished))
            if finished.staged == owned
                && finished.receipt.token() == owned.token
                && finished.receipt.bundle_hash() == owned.bundle_hash =>
        {
            match world.project_known_action_receipt(actor, status.clone(), &finished.receipt) {
                Ok(receipt) => request_disposition(
                    &sink,
                    uid,
                    GatewayRequestDisposition::Finished {
                        recipient: actor,
                        receipt,
                    },
                ),
                Err(error) => {
                    tracing::error!(%uid, error = %error, "terminal receipt projection failed");
                }
            }
        }
        Ok(Ok(finished)) => tracing::error!(
            %uid,
            owned_token = %owned.token,
            finished_token = %finished.staged.token,
            "coordinator terminal identity differed from owned intent"
        ),
        Ok(Err(failure)) => tracing::error!(
            %uid,
            error = %failure.detail(),
            "owned coordinator request ended in an integrity incident"
        ),
        Err(_) => tracing::error!(%uid, "world dropped coordinator terminal result"),
    }
}

/// The error every closed-world exit raises, logged at a severity that depends
/// on where the shutdown came from.
///
/// A `false` from [`WorldHandle::inbound`] means the world task's receiver is
/// gone. Nothing re-opens it: the world is single-writer and never restarts in
/// place, so the condition is PERMANENT and the reader must end the boundary
/// rather than keep accepting frames it can never deliver.
///
/// Severity is provenance, not damage. An operator `@shutdown` — typed in game
/// or arriving as `ToServer::Control` — is an ordinary exit and logs at INFO;
/// a world that vanished with no shutdown on record is a fault and logs at
/// ERROR. `shutdown_seen` covers the frame this reader forwarded itself;
/// `world_exit` covers the in-game path, and is set by the world loop's own
/// last statement before its receiver drops.
fn world_is_gone(
    site: &'static str,
    shutdown_seen: bool,
    world_exit: &WorldExitStatus,
) -> std::io::Error {
    if shutdown_seen || world_exit.is_clean() {
        tracing::info!(site, "world task has shut down; ending the boundary");
    } else {
        tracing::error!(
            site,
            "world task is gone with no shutdown on record; ending the boundary so the unit restarts this process"
        );
    }
    std::io::Error::new(std::io::ErrorKind::BrokenPipe, "world task is gone")
}

/// Pump one gateway link's `ToServer` traffic into the world.
///
/// The first frame decides the link's protocol version (doc 33 §4.1): a
/// [`ToServer::Hello`] inside this server's window is admitted and recorded in
/// the link's version cell for the writer's emission gate; one outside it is
/// refused with [`IPC_VERSION_SKEW_MARKER`]; any other first frame is a
/// pre-window gateway ([`IPC_PRE_HELLO_VERSION`]), admitted while that version
/// is in the window. See [`admit_gateway`].
///
/// Lifecycle frames book into the link registry (doc 33 §4.3, GG.2): a
/// `ConnUp`, `Attach` or `ReAnnounce` record claims its connection for this
/// link (a connection another live link owns is refused, see
/// [`refuse_duplicate`]); a `ConnDown` or `Detach` releases it (a stranger's
/// is dropped). Correlated replies and request dispositions go back on THIS
/// link's outbox, so a reply reaches the gateway that asked.
///
/// **Exposed only so `tests/world_task/dead_world_reader.rs` can drive it against a world
/// task it has already stopped.** Nothing outside this crate composes a
/// link; [`serve`] is the entry point.
#[doc(hidden)]
pub async fn reader_loop(
    r: mush_ipc::BoxRead,
    world: WorldHandle,
    store: Arc<dyn ObjectStore>,
    offer_routes: Arc<OfferRouteTable>,
    link: Link,
    metrics: &Arc<Metrics>,
    world_exit: WorldExitStatus,
) -> std::io::Result<()> {
    reader_loop_inner(
        FrameReader::new(r),
        world,
        store,
        offer_routes,
        link,
        metrics,
        world_exit,
        true,
        None,
        None,
    )
    .await
}

#[allow(clippy::too_many_arguments)]
async fn reader_loop_inner(
    mut reader: FrameReader<mush_ipc::BoxRead>,
    world: WorldHandle,
    store: Arc<dyn ObjectStore>,
    offer_routes: Arc<OfferRouteTable>,
    link: Link,
    metrics: &Arc<Metrics>,
    world_exit: WorldExitStatus,
    mut first_frame: bool,
    mut pending_first: Option<ToServer>,
    global_service_requests: Option<ServiceRequestLimiter>,
) -> std::io::Result<()> {
    // Replies and dispositions ride this link's own bounded outbox, so a full
    // one tears THIS link down (a dropped `Reply` would hang its `ServiceReq`
    // oneshot — I1) and no other.
    let reply_sink = link.sink().clone();
    let service_requests = ServiceRequestLimiter::new();
    let input_claims = Arc::new(Mutex::new(ServerInputClaims::default()));
    // Held in this function's own state, so EVERY way out of it — the early
    // `return Err(..)` guards below, a clean EOF, or `serve` dropping the
    // reader future — drops the guard and ends the reaper with the boundary.
    let _retained_claim_reaper = spawn_retained_claim_reaper(&input_claims, metrics);
    // Set the moment this reader forwards a `ControlMsg::Shutdown`, so the
    // closed channel that follows reads as the exit it asked for.
    let mut shutdown_seen = false;
    loop {
        let msg = match pending_first.take() {
            Some(first) => first,
            None => match reader.read::<ToServer>().await? {
                Some(msg) => msg,
                None => break,
            },
        };
        if first_frame {
            first_frame = false;
            if let ToServer::Hello { proto, min_proto } = &msg {
                admit_gateway(link.version(), *proto, Some(*min_proto))?;
                continue;
            }
            admit_gateway(link.version(), IPC_PRE_HELLO_VERSION, None)?;
        }
        match msg {
            ToServer::Hello { proto, min_proto } => {
                tracing::error!(
                    proto,
                    min_proto,
                    "a Hello after the first frame: the gateway's version was already settled"
                );
                return Err(std::io::Error::new(
                    std::io::ErrorKind::InvalidData,
                    "Hello is a link's first frame and never repeats",
                ));
            }
            ToServer::Inbound(wire) => {
                if matches!(
                    wire,
                    mush_ipc::WireInbound::Cmd { .. }
                        | mush_ipc::WireInbound::Query { .. }
                        | mush_ipc::WireInbound::Invoke { .. }
                ) {
                    tracing::error!("raw player input bypassed the version-3 custody envelope");
                    return Err(std::io::Error::new(
                        std::io::ErrorKind::InvalidData,
                        "player input requires GatewayRequest custody",
                    ));
                }
                let inbound = Inbound::from(wire);
                // A lifecycle frame (doc 33 §4.3) is booked into the link
                // registry under its lifecycle lock, held across the forward,
                // so another link's end cannot interleave its detach of the
                // same connection with this attach.
                let lifecycle = if is_lifecycle(&inbound) {
                    Some(link.registry().lifecycle().lock().await)
                } else {
                    None
                };
                if !bookkeep_inbound(&link, &inbound) {
                    continue;
                }
                if !world.inbound(inbound).await {
                    return Err(world_is_gone("inbound", shutdown_seen, &world_exit));
                }
                drop(lifecycle);
            }
            ToServer::Input(request) => {
                let uid = request.uid;
                if !request.has_valid_uid() || request.input.logical_bytes().is_err() {
                    tracing::error!(request = %uid, "invalid gateway request envelope");
                    return Err(std::io::Error::new(
                        std::io::ErrorKind::InvalidData,
                        "invalid gateway request envelope",
                    ));
                }
                match &request.input {
                    GatewayInput::Query {
                        conn,
                        actor,
                        id,
                        name,
                        args,
                    } => {
                        // Built from the arm's own fields: the kind is already
                        // decided here, so there is no second, fallible
                        // classification of the payload on this path.
                        let query = Inbound::Query {
                            conn: *conn,
                            actor: *actor,
                            id: *id,
                            name: name.clone(),
                            args: args.clone(),
                        };
                        if !world.inbound(query).await {
                            // A closed world channel is permanent, so this is
                            // the one disposition the gateway must NOT retry:
                            // answering `retryable: true` invited a replay into
                            // a world that will never take it.
                            request_disposition(
                                &reply_sink,
                                uid,
                                GatewayRequestDisposition::Rejected { retryable: false },
                            );
                            return Err(world_is_gone("query", shutdown_seen, &world_exit));
                        }
                        request_disposition(
                            &reply_sink,
                            uid,
                            GatewayRequestDisposition::EphemeralFinished,
                        );
                    }
                    GatewayInput::Cmd { .. } | GatewayInput::Invoke { .. } => {
                        let (admission, held, bytes) =
                            admit_with_custody_snapshot(&input_claims, request);
                        match admission {
                            ServerClaimAdmission::New | ServerClaimAdmission::Duplicate => {
                                request_disposition(
                                    &reply_sink,
                                    uid,
                                    GatewayRequestDisposition::LegacyClaimed,
                                );
                            }
                            ServerClaimAdmission::Rearm | ServerClaimAdmission::Exhausted => {
                                // Unreachable by construction: only the
                                // coordinator retains a claim, and it retains
                                // only its own actions. Fail closed rather
                                // than re-authorize an execution this arm
                                // never classified.
                                tracing::error!(
                                    request = %uid,
                                    "legacy claim reported a coordinator-only custody state"
                                );
                                request_disposition(
                                    &reply_sink,
                                    uid,
                                    GatewayRequestDisposition::Rejected { retryable: false },
                                );
                            }
                            ServerClaimAdmission::Full { warn } => {
                                if warn {
                                    tracing::warn!(
                                        request = %uid,
                                        held,
                                        bytes,
                                        "server legacy-claim custody full; refusing request"
                                    );
                                }
                                request_disposition(
                                    &reply_sink,
                                    uid,
                                    GatewayRequestDisposition::Busy,
                                );
                            }
                            ServerClaimAdmission::Invalid | ServerClaimAdmission::Conflict => {
                                tracing::error!(
                                    request = %uid,
                                    "conflicting or invalid gateway request identity"
                                );
                                return Err(std::io::Error::new(
                                    std::io::ErrorKind::InvalidData,
                                    "conflicting or invalid gateway request identity",
                                ));
                            }
                        }
                    }
                    GatewayInput::Action(_) => {
                        let admission = claims_guard(&input_claims).admit(request.clone());
                        match admission {
                            // `Rearm` is a claim the table just flipped back to
                            // `Active` under its own lock, so exactly one
                            // handler exists for it here too.
                            ServerClaimAdmission::New | ServerClaimAdmission::Rearm => {
                                let world = world.clone();
                                let store = Arc::clone(&store);
                                let routes = Arc::clone(&offer_routes);
                                let sink = reply_sink.clone();
                                let claims = Arc::clone(&input_claims);
                                let metrics = Arc::clone(metrics);
                                tokio::spawn(async move {
                                    handle_authoritative_input(
                                        request, routes, world, store, sink, claims, metrics,
                                    )
                                    .await;
                                });
                            }
                            ServerClaimAdmission::Duplicate => {
                                tracing::debug!(
                                    request = %uid,
                                    "duplicate coordinator input joined server pre-ownership custody"
                                );
                            }
                            ServerClaimAdmission::Exhausted => {
                                // The re-arm budget is spent and `admit` has
                                // already surrendered custody. Hand the
                                // request back through the vocabulary the
                                // gateway already releases its replay copy on,
                                // so no uid can be retained forever.
                                tracing::error!(
                                    request = %uid,
                                    "retained coordinator claim exhausted its re-arms; returning it to the gateway"
                                );
                                request_disposition(
                                    &reply_sink,
                                    uid,
                                    GatewayRequestDisposition::Rejected { retryable: true },
                                );
                            }
                            ServerClaimAdmission::Full { warn } => {
                                if warn {
                                    tracing::warn!(
                                        request = %uid,
                                        "server coordinator custody full; refusing request"
                                    );
                                }
                                request_disposition(
                                    &reply_sink,
                                    uid,
                                    GatewayRequestDisposition::Busy,
                                );
                            }
                            ServerClaimAdmission::Invalid | ServerClaimAdmission::Conflict => {
                                tracing::error!(
                                    request = %uid,
                                    "conflicting or invalid coordinator request identity"
                                );
                                return Err(std::io::Error::new(
                                    std::io::ErrorKind::InvalidData,
                                    "conflicting or invalid gateway request identity",
                                ));
                            }
                        }
                    }
                }
            }
            ToServer::GatewayReleased { request } => {
                // Take the outcome out of the guard before any await: the claim
                // table's mutex is never held across a suspension point.
                let released = claims_guard(&input_claims).release(request);
                let claim = match released {
                    ServerClaimRelease::Legacy(claim) => claim,
                    ServerClaimRelease::Unknown => {
                        tracing::debug!(
                            request = %request,
                            "duplicate or stale legacy release ignored"
                        );
                        continue;
                    }
                    ServerClaimRelease::CoordinatorHeld => {
                        // A conforming gateway releases only what the server
                        // answered `LegacyClaimed`; naming a coordinator action
                        // here is a raw peer's frame. The in-flight handler
                        // still owns this uid's custody and its single
                        // disposition, so publish nothing and take nothing.
                        tracing::error!(
                            request = %request,
                            "peer released a coordinator action; custody stays with the coordinator"
                        );
                        continue;
                    }
                };
                let Ok(inbound) = Inbound::try_from(claim.input) else {
                    // Unreachable by construction — `release` surrenders custody
                    // only for a claim it classified as legacy — so fail closed
                    // on a drifted classification rather than execute it.
                    tracing::error!(
                        request = %request,
                        "released claim is not world input; dropped without execution"
                    );
                    continue;
                };
                // Remove the server claim before enqueueing. From this point a
                // crash can lose the command, but neither this boundary nor a
                // gateway replay can execute it twice.
                if !world.inbound(inbound).await {
                    tracing::warn!(
                        request = %request,
                        "world closed after legacy release; command was not executed"
                    );
                    return Err(world_is_gone(
                        "gateway_released",
                        shutdown_seen,
                        &world_exit,
                    ));
                }
            }
            ToServer::Control(ctrl) => {
                // Record the intent BEFORE the send: an operator shutdown that
                // finds the world already gone is still an ordinary exit, not a
                // fault to relaunch over.
                shutdown_seen |= matches!(ctrl, ControlMsg::Shutdown);
                if !world.inbound(Inbound::Control(ctrl)).await {
                    return Err(world_is_gone("control", shutdown_seen, &world_exit));
                }
            }
            ToServer::Request { id, req } => {
                let admitted = service_requests.try_admit().and_then(|link_permit| {
                    let global_permit = match &global_service_requests {
                        Some(global) => Some(global.try_admit()?),
                        None => None,
                    };
                    Ok((link_permit, global_permit))
                });
                match admitted {
                    Ok((link_permit, global_permit)) => {
                        let world = world.clone();
                        // The `Reply` is must-deliver: `LinkSink::send` tries this
                        // link's bounded `to_gw` and, on a full channel, tears the
                        // link down rather than dropping it (a dropped Reply would
                        // hang the caller's oneshot — I1).
                        let sink = reply_sink.clone();
                        tokio::spawn(async move {
                            // Hold both per-link and global owned permits through
                            // response enqueue so multiple links cannot multiply
                            // in-flight handlers (P2-EDGE-10).
                            let _permits = (link_permit, global_permit);
                            let resp = handle_request(&world, req).await;
                            sink.send(ToGateway::Reply { id, resp });
                        });
                    }
                    Err(resp) => {
                        // The raw peer exceeded bounded admission. It still gets
                        // exactly one correlated, must-deliver reply; no waiter is
                        // stranded and no detached handler is spawned.
                        reply_sink.send(ToGateway::Reply { id, resp });
                    }
                }
            }
            // M16c re-attach: the gateway replays its full held-online roster
            // after (re)connecting to a freshly booted server. Rebuild each
            // connection's world-side state as a SILENT ConnUp and push each
            // session a fresh `look` (D2) — the reloaded world (objects +
            // durable module state from Redis) is intact; only the RAM-only
            // connection map needs restoring.
            ToServer::ReAnnounce(recs) => {
                if recs.len() > MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS {
                    metrics.ipc_reannounce_protocol_violation();
                    tracing::error!(
                        records = recs.len(),
                        cap = MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS,
                        "peer sent an oversized ReAnnounce; tearing down the boundary before applying any record"
                    );
                    return Err(std::io::Error::new(
                        std::io::ErrorKind::InvalidData,
                        format!(
                            "ReAnnounce has {} records; protocol cap is {}",
                            recs.len(),
                            MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS
                        ),
                    ));
                }
                // Each record claims its connection for this link (doc 33
                // §4.3): one another live link owns is refused on this link
                // and left out of the batch, the rest re-attach. Under the
                // lifecycle lock across the forward, like a `ConnUp`.
                let lifecycle = link.registry().lifecycle().lock().await;
                let recs: Vec<world_task::ReAttachRec> = recs
                    .into_iter()
                    .filter_map(|r| match link.claim(r.conn, r.actor) {
                        Claim::Owned => Some(world_task::ReAttachRec {
                            output_brackets: r.output_brackets,
                            conn: r.conn,
                            actor: r.actor,
                            caps_structured: r.caps_structured,
                        }),
                        Claim::Duplicate { owner } => {
                            refuse_duplicate(&link, r.conn, r.actor, owner);
                            None
                        }
                    })
                    .collect();
                if !world.reattach(recs).await {
                    tracing::error!(
                        "world refused ReAnnounce; tearing down the link so the gateway can replay its retained roster"
                    );
                    return Err(std::io::Error::new(
                        std::io::ErrorKind::BrokenPipe,
                        "world unavailable or refused ReAnnounce",
                    ));
                }
                drop(lifecycle);
            }
            // Per-connection session bookkeeping — the forked server keeps no
            // session mirror (the gateway owns it), but the link registry
            // records which link each connection belongs to (doc 33 §4.3), so
            // an attach claims it as a `ConnUp` does, and a duplicate is
            // refused the same way.
            ToServer::Attach { conn, actor, .. } => {
                let _lifecycle = link.registry().lifecycle().lock().await;
                if let Claim::Duplicate { owner } = link.claim(conn, actor) {
                    refuse_duplicate(&link, conn, actor, owner);
                }
            }
            // A detach releases the connection from this link; a stranger's
            // (another link owns the id) is dropped. Then this connection's
            // RETAINED claims: they are waiting on a replay it can no longer
            // send, and their custody is charged to a `per_connection` account
            // a reconnect reuses. Free them here rather than leave them to the
            // TTL. Active claims stay — a handler still owns each one's single
            // disposition — and nothing is published, exactly as at the reaper.
            ToServer::Detach {
                conn,
                actor,
                reason,
            } => {
                let _lifecycle = link.registry().lifecycle().lock().await;
                match link.release(conn) {
                    Release::OtherLink(owner) => {
                        tracing::warn!(
                            conn,
                            %actor,
                            link = link.id(),
                            owner_link = owner,
                            "Detach for a connection another link owns; dropped"
                        );
                        continue;
                    }
                    Release::Owned | Release::Unknown => {
                        if reason == DisconnectKind::Lost {
                            link.note_linkdead(actor);
                        }
                    }
                }
                let released = claims_guard(&input_claims).release_connection_retained(conn);
                if !released.is_empty() {
                    tracing::warn!(
                        conn,
                        released = released.len(),
                        "freed retained coordinator claims for a detached connection"
                    );
                }
            }
            ToServer::RevokeWebToken { token_hash } => {
                if token_hash.is_empty()
                    || token_hash.len() > MAX_TOKEN_HASH_BYTES
                    || !token_hash.bytes().all(|b| b.is_ascii_hexdigit())
                {
                    tracing::warn!(
                        link = link.id(),
                        len = token_hash.len(),
                        "malformed RevokeWebToken hash dropped"
                    );
                    continue;
                }
                let peers = link
                    .registry()
                    .broadcast_except(link.id(), &ToGateway::RevokeWebToken { token_hash });
                tracing::debug!(
                    link = link.id(),
                    peers,
                    "broadcasted cross-generation web token revocation"
                );
            }
        }
    }
    Ok(())
}

/// Whether an inbound frame changes which connections a link owns.
fn is_lifecycle(inbound: &Inbound) -> bool {
    matches!(
        inbound,
        Inbound::ConnUp { .. }
            | Inbound::ConnDown { .. }
            | Inbound::SessionGone { .. }
            | Inbound::BareUp { .. }
            | Inbound::BareDown { .. }
    )
}

/// Book a lifecycle frame into the link registry (doc 33 §4.3). `false` means
/// the frame must NOT reach the world: a `ConnUp` for a connection id another
/// live link owns (refused, see [`refuse_duplicate`]), or a `ConnDown` for one
/// (a stranger's release would take the owner's connection down). A `ConnDown`
/// that went `Lost` leaves the link owing a `SessionGone`, which the server
/// sends in the gateway's stead should the link end first; the link's own
/// `SessionGone` (or a new `ConnUp` for the actor) clears the debt.
fn bookkeep_inbound(link: &Link, inbound: &Inbound) -> bool {
    match inbound {
        Inbound::ConnUp { conn, actor, .. } => match link.claim(*conn, *actor) {
            Claim::Owned => true,
            Claim::Duplicate { owner } => {
                refuse_duplicate(link, *conn, *actor, owner);
                false
            }
        },
        Inbound::ConnDown {
            conn,
            actor,
            reason,
        } => match link.release(*conn) {
            Release::OtherLink(owner) => {
                tracing::warn!(
                    conn,
                    %actor,
                    link = link.id(),
                    owner_link = owner,
                    "ConnDown for a connection another link owns; dropped"
                );
                false
            }
            Release::Owned | Release::Unknown => {
                if *reason == DisconnectKind::Lost {
                    link.note_linkdead(*actor);
                }
                true
            }
        },
        Inbound::SessionGone { actor } => {
            link.clear_linkdead(*actor);
            true
        }
        // A bare connection (doc 44 unit MW.24) is owned by its link like any
        // other, so its reply is routed and a duplicate id is refused; it
        // touches no `SessionGone` debt in either direction.
        Inbound::BareUp { conn, actor } => match link.claim_bare(*conn, *actor) {
            Claim::Owned => true,
            Claim::Duplicate { owner } => {
                refuse_duplicate(link, *conn, *actor, owner);
                false
            }
        },
        Inbound::BareDown { conn, actor } => match link.release(*conn) {
            Release::OtherLink(owner) => {
                tracing::warn!(
                    conn,
                    %actor,
                    link = link.id(),
                    owner_link = owner,
                    "BareDown for a connection another link owns; dropped"
                );
                false
            }
            Release::Owned | Release::Unknown => true,
        },
        _ => true,
    }
}

/// Refuse a connection id announced on this link while another live link owns
/// it (doc 33 §4.3): log it with both links under
/// [`IPC_DUPLICATE_CONN_ID_MARKER`] and close the connection on THIS link (the
/// newer announce) with a [`ToGateway::Detach`]; the owner keeps its connection
/// and the world never hears of the second. The registry counts it
/// (`ipc_duplicate_conn_ids_total`). Two live gateways can only collide this
/// way when they are of one generation — or one was started without
/// `--generation` (doc 33 Q-33-1), which the log line says.
fn refuse_duplicate(link: &Link, conn: u64, actor: ObjId, owner: LinkId) {
    tracing::error!(
        marker = IPC_DUPLICATE_CONN_ID_MARKER,
        conn,
        generation = %Generation::of_conn_id(conn),
        %actor,
        link = link.id(),
        owner_link = owner,
        "a connection id announced on two live links (two gateways of one generation, or \
         `--generation` left off one of them, doc 33 §4.3); closing the connection on the \
         newer link, the owner keeps it"
    );
    link.sink().send(ToGateway::Detach {
        conn,
        cause: DetachCause::Booted,
    });
}

/// Admit or refuse the gateway on a link from what its first frame said (doc
/// 33 §4.1): `announced` is the `proto` of its [`ToServer::Hello`], or
/// [`IPC_PRE_HELLO_VERSION`] for a link whose first frame was anything else
/// (`min_proto` is then `None`). An announced version inside this server's
/// window ([`ProtoWindow::OURS`]) is recorded in `link`, where the writer's
/// emission gate reads it; one outside it is refused, logged with
/// [`IPC_VERSION_SKEW_MARKER`], and the error carries the marker too, so the
/// reader's exit line names it as well.
fn admit_gateway(
    link: &LinkVersion,
    announced: u32,
    min_proto: Option<u32>,
) -> std::io::Result<()> {
    let ours = ProtoWindow::OURS;
    if !ours.contains(announced) {
        tracing::error!(
            marker = IPC_VERSION_SKEW_MARKER,
            gateway_proto = announced,
            gateway_min_proto = min_proto,
            server_window = %ours,
            "the gateway on this link speaks an ipc version outside this server's window; \
             refusing the link (the server upgrades first and serves one version back, \
             doc 33 §4.1)"
        );
        return Err(std::io::Error::new(
            std::io::ErrorKind::InvalidData,
            format!(
                "{IPC_VERSION_SKEW_MARKER}: gateway speaks ipc v{announced}, this server serves \
                 {ours}"
            ),
        ));
    }
    link.record(announced);
    match min_proto {
        Some(min_proto) => tracing::info!(
            gateway_proto = announced,
            gateway_min_proto = min_proto,
            server_window = %ours,
            "gateway hello; link version recorded"
        ),
        None => tracing::info!(
            gateway_proto = announced,
            server_window = %ours,
            "gateway sent no Hello: a pre-window peer (doc 33 §4.1 bootstrap rule); link \
             version recorded"
        ),
    }
    Ok(())
}

/// Answer one [`ServiceReq`] by calling the world handle. Each maps to an
/// existing ack-gated / oneshot world-task round trip; the await happens here
/// (off the world loop), never inside `run`.
///
/// This is the ONE dispatch table both deployments answer from: the forked
/// server's boundary reader calls it directly, and the all-in-one binary
/// reaches it through the in-process [`GatewayLink`](mush_ipc::GatewayLink)
/// impl in [`crate::gateway_link`]. The exhaustive match therefore lives in a
/// single place, so a new variant is a compile error once rather than a
/// silently unanswered request on one of the two links.
///
/// **Exposed only so `tests/split_boundary/gateway_link_parity.rs` can drive it beside the
/// in-process link and prove the two agree** — the same reason
/// [`reader_loop`] is reachable from `tests/world_task/dead_world_reader.rs`. Nothing
/// outside this crate answers a `ServiceReq`; the boundary reader does.
#[doc(hidden)]
pub async fn handle_request(world: &WorldHandle, req: ServiceReq) -> ServiceResp {
    match req {
        ServiceReq::CreatePlayer { name, account } => {
            create_player_response(world.create_player(&name, account).await)
        }
        ServiceReq::UnlinkPlayer { character } => match world.unlink_player(character).await {
            Ok(forgotten) => ServiceResp::UnlinkPlayer(forgotten),
            Err(WorldReadError::Busy) => ServiceResp::Busy,
            Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
        },
        ServiceReq::NameFree { name } => match world.name_free(&name).await {
            Ok(free) => ServiceResp::NameFree(free),
            Err(WorldReadError::Busy) => ServiceResp::Busy,
            Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
        },
        ServiceReq::InInputContext { actor } => match world.in_input_context(actor).await {
            Ok(active) => ServiceResp::InInputContext(active),
            Err(WorldReadError::Busy) => ServiceResp::Busy,
            Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
        },
        ServiceReq::ConnectionReady { conn, actor } => {
            match world.connection_ready(conn, actor).await {
                Ok(ready) => ServiceResp::ConnectionReady(ready),
                Err(WorldReadError::Busy) => ServiceResp::Busy,
                Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
            }
        }
        ServiceReq::LegalActions {
            conn,
            actor,
            subject,
        } => match world.legal_actions(conn, actor, subject).await {
            Ok(offers) => ServiceResp::LegalActions(Ok(offers)),
            Err(LegalActionReadError::Busy) => ServiceResp::Busy,
            Err(LegalActionReadError::Unavailable) => ServiceResp::Unavailable,
            Err(LegalActionReadError::InvalidSubject) => {
                ServiceResp::LegalActions(Err(LegalActionsError::InvalidSubject))
            }
        },
        ServiceReq::ActionStatus {
            conn,
            actor,
            status,
        } => match world.action_status(conn, actor, &status).await {
            Ok(status) => ServiceResp::ActionStatus(status),
            Err(WorldReadError::Busy) => ServiceResp::Busy,
            Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
        },
        ServiceReq::Barrier => barrier_response(world.barrier_result().await),
        ServiceReq::ReplyBarrier { .. } => barrier_response(world.reply_barrier_result().await),
        ServiceReq::DiscordInteraction(interaction) => {
            match world.discord_interaction(interaction).await {
                Ok(result) => ServiceResp::DiscordInteraction(result),
                Err(WorldReadError::Busy) => ServiceResp::Busy,
                Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
            }
        }
        ServiceReq::RelaySpeak(req) => match world.relay_speak(req).await {
            Ok(result) => ServiceResp::RelaySpeak(result),
            Err(WorldReadError::Busy) => ServiceResp::Busy,
            Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
        },
    }
}

/// Map the world task's barrier completion bit without ever promoting failure
/// into an acknowledgement. Shared by split and in-process links so the two
/// deployments cannot drift on this durability/ordering boundary.
fn barrier_response(result: Result<(), WorldReadError>) -> ServiceResp {
    match result {
        Ok(()) => ServiceResp::Barrier,
        Err(WorldReadError::Busy) => ServiceResp::Busy,
        Err(WorldReadError::Unavailable) => ServiceResp::Unavailable,
    }
}

/// Map player creation without collapsing retryable CommitPending overload
/// into a false store failure. The protocol already has a request-level Busy
/// disposition, so no wire-enum extension/version bump is needed.
fn create_player_response(result: Result<mush_core::ObjId, CreatePlayerErr>) -> ServiceResp {
    match result {
        Ok(id) => ServiceResp::CreatePlayer(Ok(id)),
        Err(CreatePlayerErr::Busy) => ServiceResp::Busy,
        Err(CreatePlayerErr::NameTaken) => {
            ServiceResp::CreatePlayer(Err(mush_ipc::CreatePlayerError::NameTaken))
        }
        Err(CreatePlayerErr::World(detail)) => {
            ServiceResp::CreatePlayer(Err(mush_ipc::CreatePlayerError::World(detail)))
        }
        Err(CreatePlayerErr::WorldGone) => {
            ServiceResp::CreatePlayer(Err(mush_ipc::CreatePlayerError::WorldGone))
        }
        Err(CreatePlayerErr::StoreUnavailable) => {
            ServiceResp::CreatePlayer(Err(mush_ipc::CreatePlayerError::StoreUnavailable))
        }
    }
}

#[cfg(test)]
mod world_exit_tests {
    //! What `serve` does with the world task's ending. `main` maps the `Err`
    //! to `ExitCode::FAILURE`, and that exit code is the only thing systemd
    //! can act on — so a fault that classified as `Ok` would leave
    //! the forked half looking healthy while its world was gone.

    use super::{WorldOutcome, world_exit_result};
    use crate::world_task::WorldFault;

    #[test]
    fn a_worlds_own_break_is_an_ordinary_exit() {
        assert_eq!(world_exit_result(Ok(WorldOutcome::Clean)), Ok(()));
    }

    #[test]
    fn a_caught_fault_names_its_site_and_fails_the_process() {
        let result = world_exit_result(Ok(WorldOutcome::Faulted(WorldFault {
            site: "engine.step",
            detail: "module unwrapped a None".to_owned(),
        })));
        let detail = result.expect_err("a faulted world must not exit success");
        assert!(
            detail.contains("engine.step") && detail.contains("module unwrapped a None"),
            "the exit reason carries the fault's site and payload: {detail}"
        );
    }

    #[tokio::test]
    async fn a_panic_across_an_await_fails_the_process_too() {
        // The dispatch boundary cannot cover a panic across an `.await`, so
        // this arrives as a real `JoinError` rather than a `WorldOutcome`.
        let joined = tokio::spawn(async { panic!("a driver panicked mid-await") })
            .await
            .map(|(): ()| WorldOutcome::Clean);
        assert!(
            joined.as_ref().is_err_and(tokio::task::JoinError::is_panic),
            "the rig really panicked the task"
        );
        assert!(
            world_exit_result(joined).is_err(),
            "an uncaught world-task panic is a failure exit"
        );
    }
}

#[cfg(test)]
mod service_request_tests {
    use super::{
        Arc, CreatePlayerErr, GatewayInput, GatewayRequest, LinkSink, MAX_CLAIM_REARMS,
        MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION, MAX_IN_FLIGHT_SERVICE_REQUESTS, Metrics,
        Mutex, Notify, RETAINED_CLAIM_REAP_INTERVAL, RETAINED_CLAIM_TTL, ServerClaimAdmission,
        ServerClaimRelease, ServerInputClaims, ServiceRequestLimiter, ServiceResp, ToGateway,
        WorldReadError, admit_with_custody_snapshot, barrier_response, claims_guard,
        create_player_response, release_input_claim, spawn_retained_claim_reaper,
    };
    use mush_core::{ActionOfferId, CanonicalHash, Inbound, ObjId, PerceivedRef};
    use mush_ipc::GatewayAction;
    use std::sync::atomic::{AtomicBool, Ordering};

    #[test]
    fn failed_world_barrier_is_never_promoted_to_an_ack() {
        assert_eq!(barrier_response(Ok(())), ServiceResp::Barrier);
        assert_eq!(
            barrier_response(Err(WorldReadError::Busy)),
            ServiceResp::Busy
        );
        assert_eq!(
            barrier_response(Err(WorldReadError::Unavailable)),
            ServiceResp::Unavailable
        );
    }

    #[test]
    fn commit_pending_player_create_maps_to_request_busy() {
        assert_eq!(
            create_player_response(Err(CreatePlayerErr::Busy)),
            ServiceResp::Busy
        );
    }

    /// The server independently defends against a nonconforming/raw peer: at
    /// most the fixed number of handler permits can exist, the next admission
    /// gets a typed Busy response, and finishing one handler reopens exactly a
    /// slot instead of permanently wedging service traffic.
    #[test]
    fn detached_service_handlers_have_a_hard_admission_ceiling() {
        let limiter = ServiceRequestLimiter::new();
        let mut permits = Vec::with_capacity(MAX_IN_FLIGHT_SERVICE_REQUESTS);
        for _ in 0..MAX_IN_FLIGHT_SERVICE_REQUESTS {
            permits.push(limiter.try_admit().expect("slot below the ceiling"));
        }
        assert_eq!(limiter.slots.available_permits(), 0);
        assert!(matches!(limiter.try_admit(), Err(ServiceResp::Busy)));

        drop(permits.pop());
        assert!(
            limiter.try_admit().is_ok(),
            "a completed request must release one handler slot"
        );
    }

    fn legacy_request(sequence: u64, conn: u64) -> GatewayRequest {
        GatewayRequest::new(
            19,
            sequence,
            GatewayInput::Cmd {
                conn,
                actor: ObjId(7),
                line: format!("say {sequence}"),
            },
        )
    }

    #[test]
    fn legacy_claim_is_exact_bounded_and_released_before_reuse() {
        let mut claims = ServerInputClaims::default();
        let first = legacy_request(1, 9);
        assert_eq!(claims.admit(first.clone()), ServerClaimAdmission::New);
        assert_eq!(
            claims.admit(first.clone()),
            ServerClaimAdmission::Duplicate,
            "an exact replay must re-emit the claim without taking more custody"
        );

        let mut conflicting = first.clone();
        conflicting.input = GatewayInput::Cmd {
            conn: 9,
            actor: ObjId(7),
            line: "different payload".to_string(),
        };
        assert_eq!(
            claims.admit(conflicting),
            ServerClaimAdmission::Conflict,
            "one UID may never identify two payloads"
        );

        assert_eq!(claims.release(first.uid), ServerClaimRelease::Legacy(first));
        assert!(claims.entries.is_empty());
        assert!(claims.per_connection.is_empty());
        assert_eq!(claims.bytes, 0);
    }

    #[test]
    fn raw_peer_cannot_exceed_per_connection_legacy_claim_cap() {
        let mut claims = ServerInputClaims::default();
        for sequence in 0..MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION as u64 {
            assert_eq!(
                claims.admit(legacy_request(sequence, 9)),
                ServerClaimAdmission::New
            );
        }
        assert_eq!(
            claims.admit(legacy_request(10_000, 9)),
            ServerClaimAdmission::Full { warn: true }
        );
        assert_eq!(
            claims.admit(legacy_request(10_001, 9)),
            ServerClaimAdmission::Full { warn: false },
            "continued overload is edge-logged rather than log-amplified"
        );

        let ServerClaimRelease::Legacy(released) = claims.release(legacy_request(0, 9).uid) else {
            panic!("a legacy claim releases to its request");
        };
        assert_eq!(released.input.conn(), 9);
        assert_eq!(
            claims.admit(legacy_request(10_002, 9)),
            ServerClaimAdmission::New,
            "release must restore exactly one slot"
        );
    }

    /// Every claim below costs the same custody, so `bytes == held * UNIT` is
    /// an invariant of the table that only a torn two-lock read can break.
    const UNIFORM_CLAIM_BYTES: usize = 16 + "say 00000000".len();

    fn uniform_request(sequence: u64, conn: u64) -> GatewayRequest {
        GatewayRequest::new(
            19,
            sequence,
            GatewayInput::Cmd {
                conn,
                actor: ObjId(7),
                line: format!("say {sequence:08}"),
            },
        )
    }

    /// A panic inside any claim path poisons this mutex. The six IPC reader
    /// call sites used to `.expect` on it, so one poisoned lock tore the reader
    /// loop down for *every* connection. The claim table is short-lived,
    /// non-reentrant state reconciled by `release`'s saturating arithmetic, so
    /// the policy is recovery — the retained claims stay usable.
    ///
    /// The panic HOOK is deliberately left alone (W1-B8-FIX, W1-B7-FIX).
    /// Silencing it around the `catch_unwind` reads as tidier, but the hook is
    /// process-global while `cargo test` runs a binary's tests on parallel
    /// threads: two poisonings that overlap interleave their take/set/set-back
    /// (A takes the real hook and installs the silencer, B takes the SILENCER
    /// and installs its own, A restores the real one, B restores the silencer)
    /// and the binary finishes the run with a hook that prints nothing — so
    /// every later panic, in tests that have nothing to do with poisoning,
    /// fails with no message. The cost of not swapping is one deliberate panic
    /// line, which libtest captures and only prints for a test that actually
    /// failed; the benefit is that this test leaves no process-global state
    /// behind at all.
    #[test]
    fn a_poisoned_claim_table_keeps_serving_every_connection() {
        let claims = Arc::new(Mutex::new(ServerInputClaims::default()));
        let first = uniform_request(1, 9);
        assert_eq!(
            claims_guard(&claims).admit(first.clone()),
            ServerClaimAdmission::New
        );

        let poisoner = Arc::clone(&claims);
        let panicked = std::panic::catch_unwind(move || {
            let _held = poisoner.lock().expect("the table starts unpoisoned");
            panic!("a claim path panicked mid-update (expected: this test poisons the table)");
        });
        assert!(panicked.is_err());
        assert!(
            claims.lock().is_err(),
            "the mutex must really be poisoned for this proof to mean anything"
        );

        // All three entry points still see the state the panicking writer left.
        let second = uniform_request(2, 9);
        assert_eq!(
            claims_guard(&claims).admit(second.clone()),
            ServerClaimAdmission::New
        );
        let (admission, held, bytes) = admit_with_custody_snapshot(&claims, first.clone());
        assert_eq!(
            admission,
            ServerClaimAdmission::Duplicate,
            "the retained claim survives the poisoning, so a replay is still exact"
        );
        assert_eq!((held, bytes), (2, 2 * UNIFORM_CLAIM_BYTES));

        assert_eq!(release_input_claim(&claims, first.uid), Some(first));
        assert_eq!(release_input_claim(&claims, second.uid), Some(second));
        assert_eq!(claims_guard(&claims).capacity_snapshot(), (0, 0));
    }

    /// The overload log used to re-lock twice for `held` and `bytes`, pairing a
    /// count from one instant with a byte total from another. One guard now
    /// covers admit + snapshot, so the pair always describes a table that
    /// actually existed.
    #[test]
    fn custody_overload_snapshot_is_taken_under_one_guard() {
        let claims = Arc::new(Mutex::new(ServerInputClaims::default()));
        for sequence in 0..MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION as u64 {
            assert_eq!(
                claims_guard(&claims).admit(uniform_request(sequence, 9)),
                ServerClaimAdmission::New
            );
        }

        let stop = Arc::new(AtomicBool::new(false));
        let churn = {
            let claims = Arc::clone(&claims);
            let stop = Arc::clone(&stop);
            std::thread::spawn(move || {
                let mut sequence = 0u64;
                while !stop.load(Ordering::Relaxed) {
                    let request = uniform_request(1_000 + (sequence % 16), 2);
                    let uid = request.uid;
                    claims_guard(&claims).admit(request);
                    claims_guard(&claims).release(uid);
                    sequence = sequence.wrapping_add(1);
                }
            })
        };

        for sequence in 0..20_000u64 {
            let (admission, held, bytes) =
                admit_with_custody_snapshot(&claims, uniform_request(50_000 + sequence, 9));
            assert!(
                matches!(admission, ServerClaimAdmission::Full { .. }),
                "the connection is at its cap for the whole run"
            );
            assert_eq!(
                bytes,
                held * UNIFORM_CLAIM_BYTES,
                "held and bytes were read from two different instants"
            );
        }

        stop.store(true, Ordering::Relaxed);
        churn.join().expect("churn thread");
    }

    fn action_request(sequence: u64, conn: u64) -> GatewayRequest {
        GatewayRequest::new(
            19,
            sequence,
            GatewayInput::Action(Box::new(GatewayAction {
                conn,
                actor: ObjId(7),
                offered_action: ActionOfferId(CanonicalHash::from_bytes([3; 32])),
                subject: PerceivedRef::SelfActor,
                targets: Vec::new(),
                parameters: serde_json::json!({}),
            })),
        )
    }

    /// A raw peer could admit an authoritative action and then send
    /// `GatewayReleased` for the same uid. The release path used to convert the
    /// released payload with an infallible `From` whose action arm was an
    /// `unreachable!`, so that frame *pair* panicked the IPC reader loop — in
    /// split mode, an abort into a unit restart with every session
    /// dropped. The peer may not take a coordinator claim at all: custody stays
    /// in the table for the in-flight handler to dispose.
    #[test]
    fn a_peer_release_can_neither_enqueue_nor_evict_a_coordinator_claim() {
        let mut claims = ServerInputClaims::default();
        let action = action_request(1, 9);
        assert_eq!(claims.admit(action.clone()), ServerClaimAdmission::New);
        let (held, bytes) = claims.capacity_snapshot();

        assert_eq!(
            claims.release(action.uid),
            ServerClaimRelease::CoordinatorHeld,
            "an action release must report coordinator custody, not hand back a payload"
        );
        assert_eq!(
            claims.capacity_snapshot(),
            (held, bytes),
            "the claim and its custody accounting must survive the peer's release"
        );
        // Still exactly the claim the coordinator is working on: a replay of the
        // same uid is a duplicate, not a fresh admission that would run twice.
        assert_eq!(
            claims.admit(action.clone()),
            ServerClaimAdmission::Duplicate,
            "the refused release must not have freed the uid"
        );

        // Only the coordinator's own disposal clears it.
        assert_eq!(claims.dispose(action.uid), Some(action.clone()));
        assert_eq!(claims.capacity_snapshot(), (0, 0));
        assert_eq!(claims.release(action.uid), ServerClaimRelease::Unknown);

        // And the payload has no world-input form to be enqueued as, either.
        assert!(Inbound::try_from(action.input).is_err());
    }

    /// Five returns out of `handle_authoritative_input` used to leak the claim:
    /// no release, no disposition, and — because `admit` answered `Duplicate`
    /// for the uid forever after — no way for a gateway replay to restart it
    /// either. That silently wedged one connection's coordinator custody until
    /// it reconnected.
    ///
    /// Retention is the state those returns now take, and an exact replay is
    /// what re-arms it. The flip to `Active` happens under the same guard that
    /// read `Retained`, so a gateway replaying twice cannot spawn two handlers
    /// for one uid: the second replay is an ordinary `Duplicate`.
    #[test]
    fn an_identical_replay_of_a_retained_claim_rearms_once_and_then_is_active() {
        let mut claims = ServerInputClaims::default();
        let action = action_request(1, 9);
        assert_eq!(claims.admit(action.clone()), ServerClaimAdmission::New);
        assert_eq!(
            claims.admit(action.clone()),
            ServerClaimAdmission::Duplicate,
            "a replay while a handler owns the uid must not spawn a second one"
        );
        let custody = claims.capacity_snapshot();

        assert!(claims.retain(action.uid, "test retention"));
        assert_eq!(
            claims.admit(action.clone()),
            ServerClaimAdmission::Rearm,
            "a retained claim must be re-armable, not silently swallowed as a duplicate"
        );
        assert_eq!(
            claims.admit(action.clone()),
            ServerClaimAdmission::Duplicate,
            "the re-arm already flipped the claim Active; a second replay owes no handler"
        );
        assert_eq!(
            claims.capacity_snapshot(),
            custody,
            "re-arming takes no extra custody: it is the same claim"
        );
    }

    /// The other half of the bound: retention may not become a way for one uid
    /// to occupy custody forever. After `MAX_CLAIM_REARMS`, `admit` surrenders
    /// the claim itself and tells the caller to answer terminally — the caller
    /// publishes `Rejected { retryable: true }`, which is the vocabulary the
    /// gateway already drops its own replay copy on.
    #[test]
    fn a_retained_claim_stops_rearming_at_the_bound() {
        let mut claims = ServerInputClaims::default();
        let action = action_request(2, 9);
        assert_eq!(claims.admit(action.clone()), ServerClaimAdmission::New);

        for expected in 1..=MAX_CLAIM_REARMS {
            assert!(claims.retain(action.uid, "test retention"));
            assert_eq!(
                claims.admit(action.clone()),
                ServerClaimAdmission::Rearm,
                "re-arm {expected} is inside the budget"
            );
        }

        assert!(claims.retain(action.uid, "test retention"));
        assert_eq!(
            claims.admit(action.clone()),
            ServerClaimAdmission::Exhausted,
            "the budget is spent: the claim must be surrendered, not retained again"
        );
        assert_eq!(
            claims.capacity_snapshot(),
            (0, 0),
            "an exhausted claim releases its custody and its per-connection budget"
        );
        assert_eq!(
            claims.release(action.uid),
            ServerClaimRelease::Unknown,
            "nothing is left in the table to release"
        );
    }

    /// The re-arm budget is the *claim's*, not one retention's: flipping back
    /// to `Active` may not reset it, or an alternating retain/replay pair would
    /// loop forever.
    #[test]
    fn the_rearm_budget_survives_the_flip_back_to_active() {
        let mut claims = ServerInputClaims::default();
        let action = action_request(3, 9);
        assert_eq!(claims.admit(action.clone()), ServerClaimAdmission::New);
        for _ in 0..MAX_CLAIM_REARMS {
            assert!(claims.retain(action.uid, "test retention"));
            assert_eq!(claims.admit(action.clone()), ServerClaimAdmission::Rearm);
            // Between re-arms the claim is Active, exactly as a live handler
            // leaves it. That must not refund the budget.
            assert_eq!(
                claims.admit(action.clone()),
                ServerClaimAdmission::Duplicate
            );
        }
        assert!(claims.retain(action.uid, "test retention"));
        assert_eq!(claims.admit(action), ServerClaimAdmission::Exhausted);
    }

    /// The wedge WS03-S4's retention bought and WS03-S15 pays for. A retained
    /// claim keeps its custody slot and only `dispose` gives one back, so a
    /// connection whose per-connection budget filled with retentions answered
    /// `Full` for the life of the boundary: within one boundary no gateway
    /// replay ever arrives to re-arm them (the gateway replays its custody pool
    /// onto a *fresh* boundary, whose table is empty).
    ///
    /// The reaper is the floor under that. Time is paused, so the retentions
    /// really do reach `RETAINED_CLAIM_TTL` instead of the test waiting five
    /// minutes — `ClaimState::Retained` records a `tokio::time::Instant` for
    /// exactly this reason.
    #[tokio::test(start_paused = true)]
    async fn retained_claims_do_not_wedge_a_connection_forever() {
        let claims = Arc::new(Mutex::new(ServerInputClaims::default()));
        let metrics = Arc::new(Metrics::new());
        {
            let mut table = claims_guard(&claims);
            for sequence in 0..MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION as u64 {
                let request = action_request(sequence, 9);
                assert_eq!(table.admit(request.clone()), ServerClaimAdmission::New);
                assert!(table.retain(request.uid, "test retention"));
            }
            assert_eq!(
                table.admit(action_request(10_000, 9)),
                ServerClaimAdmission::Full { warn: true },
                "the connection is wedged Full by its own retentions"
            );
        }

        let reaper = spawn_retained_claim_reaper(&claims, &metrics);

        // A pass that runs before the TTL frees nothing: the reaper must be the
        // SLOW path, because a claim it reaps early is one the gateway replays
        // as a fresh admission with a fresh re-arm budget.
        tokio::time::advance(RETAINED_CLAIM_REAP_INTERVAL).await;
        tokio::task::yield_now().await;
        assert_eq!(
            claims_guard(&claims).entries.len(),
            MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION,
            "a retention younger than the TTL is not reaped"
        );

        // Past the TTL, one pass frees every one of them.
        for _ in 0..(2 + RETAINED_CLAIM_TTL.as_secs() / RETAINED_CLAIM_REAP_INTERVAL.as_secs()) {
            let empty = claims_guard(&claims).entries.is_empty();
            if empty {
                break;
            }
            tokio::time::advance(RETAINED_CLAIM_REAP_INTERVAL).await;
            tokio::task::yield_now().await;
        }
        assert!(
            claims_guard(&claims).entries.is_empty(),
            "every retention older than the TTL must be freed"
        );
        assert_eq!(
            metrics.snapshot().ipc_retained_claims_reaped_total,
            MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION as u64,
            "a silent reap still has to be countable"
        );
        assert_eq!(
            claims_guard(&claims).admit(action_request(10_000, 9)),
            ServerClaimAdmission::New,
            "the freed slots are real capacity: the wedged request now admits"
        );
        drop(reaper);
    }

    /// A reaped claim is answered with silence, which is the whole reason the
    /// reap is safe: the gateway still holds its replay copy, so the request
    /// can come back as a fresh `New` admission. Publishing `Busy` or
    /// `Rejected` here would make the gateway drop that copy on a request whose
    /// durable fate was never proven either way.
    ///
    /// The reaper is handed no sink by construction; this pins the observable
    /// consequence — the boundary's whole reply path stays empty across a reap.
    #[tokio::test(start_paused = true)]
    async fn the_reaper_publishes_no_disposition() {
        let (tx, mut replies) = super::mpsc::channel::<ToGateway>(8);
        let metrics = Arc::new(Metrics::new());
        // The real reply path every disposition travels, kept alive for the
        // whole test so an empty receiver means "nothing was sent", never "the
        // sink was gone".
        let _sink = LinkSink::new(tx, Arc::clone(&metrics), Arc::new(Notify::new()), 8, 90);

        let claims = Arc::new(Mutex::new(ServerInputClaims::default()));
        let request = action_request(1, 9);
        {
            let mut table = claims_guard(&claims);
            assert_eq!(table.admit(request.clone()), ServerClaimAdmission::New);
            assert!(table.retain(request.uid, "test retention"));
        }

        let reaper = spawn_retained_claim_reaper(&claims, &metrics);
        for _ in 0..(2 + RETAINED_CLAIM_TTL.as_secs() / RETAINED_CLAIM_REAP_INTERVAL.as_secs()) {
            let empty = claims_guard(&claims).entries.is_empty();
            if empty {
                break;
            }
            tokio::time::advance(RETAINED_CLAIM_REAP_INTERVAL).await;
            tokio::task::yield_now().await;
        }
        assert!(
            claims_guard(&claims).entries.is_empty(),
            "the claim is gone"
        );
        assert!(
            replies.try_recv().is_err(),
            "a reap that published anything would take the gateway's replay copy with it, and \
             that copy is the only thing left that can retry the request"
        );
        drop(reaper);
    }

    /// `ToServer::Detach` used to be an empty arm. A detached connection can
    /// never send the replay its retentions are waiting for, so they go with
    /// it — but only *its* retentions: an `Active` claim on the same connection
    /// still has a live handler owning its single disposition, and another
    /// connection's retention is none of this frame's business.
    #[test]
    fn detach_releases_that_connections_retained_claims_only() {
        let mut claims = ServerInputClaims::default();
        let active = action_request(1, 9);
        let retained = action_request(2, 9);
        let elsewhere = action_request(3, 11);
        for request in [&active, &retained, &elsewhere] {
            assert_eq!(claims.admit(request.clone()), ServerClaimAdmission::New);
        }
        assert!(claims.retain(retained.uid, "test retention"));
        assert!(claims.retain(elsewhere.uid, "test retention"));

        assert_eq!(
            claims.release_connection_retained(9),
            vec![retained.uid],
            "exactly the detached connection's retained claim"
        );
        assert_eq!(
            claims.admit(active.clone()),
            ServerClaimAdmission::Duplicate,
            "the in-flight handler on that connection keeps its claim"
        );
        assert_eq!(
            claims.admit(elsewhere.clone()),
            ServerClaimAdmission::Rearm,
            "another connection's retention is untouched and still re-armable"
        );
        assert_eq!(
            claims.admit(retained.clone()),
            ServerClaimAdmission::New,
            "the released uid is free again, custody accounting and all"
        );

        // A connection holding nothing retained loses nothing to a detach.
        assert!(claims.release_connection_retained(9).is_empty());
        assert_eq!(claims.entries.len(), 3);
    }

    /// Retention names a claim the table holds. A caller that retains a uid
    /// already disposed of gets a `false` it can log, and invents no entry —
    /// custody accounting stays exact.
    #[test]
    fn retaining_a_disposed_claim_creates_nothing() {
        let mut claims = ServerInputClaims::default();
        let action = action_request(4, 9);
        assert_eq!(claims.admit(action.clone()), ServerClaimAdmission::New);
        assert_eq!(claims.dispose(action.uid), Some(action.clone()));
        assert!(!claims.retain(action.uid, "test retention"));
        assert_eq!(claims.capacity_snapshot(), (0, 0));
    }
}

#[cfg(test)]
mod writer_tests {
    //! Deterministic proofs of the two M18 server->gateway teardown paths in
    //! [`writer_loop`] (section B teardown-notify + section C write timeout),
    //! isolated from a live world/gateway. The re-attach *survival* that rides
    //! these teardowns is proven by the gateway `restart_survival` suite (any
    //! boundary EOF — which a teardown produces by dropping the writer's socket
    //! half — heals via the unit restart -> the gateway's reconnect ->
    //! ReAnnounce -> re-attach).

    use std::io;
    use std::pin::Pin;
    use std::task::{Context, Poll};
    use std::time::Duration;

    use tokio::io::AsyncWrite;

    use super::{
        Arc, BoxWrite, EmissionGate, IPC_MIN_PROTO, IPC_PRE_HELLO_VERSION, IPC_VERSION,
        IPC_VERSION_SKEW_MARKER, LinkVersion, Metrics, Notify, ToGateway, admit_gateway, mpsc,
        writer_loop,
    };

    /// An [`AsyncWrite`] whose writes NEVER complete — a connected peer that is
    /// not draining. Every `write_frame` against it pends until the writer's
    /// timeout elapses.
    struct WedgedWriter;

    impl AsyncWrite for WedgedWriter {
        fn poll_write(
            self: Pin<&mut Self>,
            _: &mut Context<'_>,
            _: &[u8],
        ) -> Poll<io::Result<usize>> {
            Poll::Pending
        }
        fn poll_flush(self: Pin<&mut Self>, _: &mut Context<'_>) -> Poll<io::Result<()>> {
            Poll::Pending
        }
        fn poll_shutdown(self: Pin<&mut Self>, _: &mut Context<'_>) -> Poll<io::Result<()>> {
            Poll::Pending
        }
    }

    /// A `to_gw` overflow notifies `teardown`; the writer's drain `select!` takes
    /// that arm and returns (dropping its socket half → boundary EOF). The peer
    /// here drains fine, so no write times out — only the teardown ends it.
    #[tokio::test(flavor = "multi_thread", worker_threads = 2)]
    async fn teardown_notify_returns_the_writer() {
        let (a, b) = tokio::io::duplex(64 * 1024);
        // Drain the peer end so the Hello + any frame never blocks.
        let drain = tokio::spawn(async move {
            let mut b = b;
            let mut buf = [0u8; 4096];
            loop {
                use tokio::io::AsyncReadExt;
                if b.read(&mut buf).await.unwrap_or(0) == 0 {
                    break;
                }
            }
        });
        let (_tx, rx) = mpsc::channel::<ToGateway>(8);
        let metrics = Arc::new(Metrics::new());
        let teardown = Arc::new(Notify::new());
        let w: BoxWrite = Box::new(a);
        let join = tokio::spawn(writer_loop(
            w,
            rx,
            EmissionGate::new(LinkVersion::unknown()),
            vec![],
            vec![],
            Arc::clone(&metrics),
            Arc::clone(&teardown),
            Duration::from_secs(30),
        ));
        // Simulate the LinkSink hitting a full channel.
        teardown.notify_one();
        tokio::time::timeout(Duration::from_secs(5), join)
            .await
            .expect("writer must return on a teardown notify")
            .expect("writer join");
        // No frame ever timed out — the teardown, not a wedged write, ended it.
        assert_eq!(metrics.snapshot().ipc_write_timeouts_total, 0);
        drain.abort();
    }

    /// A wedged peer (writes never complete) trips the per-frame write timeout:
    /// the writer counts it (`ipc_write_timeouts_total`), warns, and returns —
    /// tearing the boundary down rather than blocking forever. The Hello write
    /// is the first to hit the wedged socket, so the timeout fires there.
    #[tokio::test(flavor = "multi_thread", worker_threads = 2)]
    async fn wedged_peer_trips_the_write_timeout() {
        let (_tx, rx) = mpsc::channel::<ToGateway>(8);
        let metrics = Arc::new(Metrics::new());
        let teardown = Arc::new(Notify::new());
        let w: BoxWrite = Box::new(WedgedWriter);
        let join = tokio::spawn(writer_loop(
            w,
            rx,
            EmissionGate::new(LinkVersion::unknown()),
            vec![],
            vec![],
            Arc::clone(&metrics),
            Arc::clone(&teardown),
            Duration::from_millis(100),
        ));
        tokio::time::timeout(Duration::from_secs(5), join)
            .await
            .expect("writer must return after the write timeout")
            .expect("writer join");
        assert_eq!(
            metrics.snapshot().ipc_write_timeouts_total,
            1,
            "the wedged write must be counted"
        );
    }

    /// The emission gate in the real writer (doc 33 §4.1), with the test hook
    /// declaring `SetFloodExempt` a version-13 frame: a 12 link never receives
    /// it while every other frame still flows, and once the shared link cell
    /// records 13 the same writer lets it through. Nothing is gated for real
    /// yet; this is the mechanism the next bump will lean on.
    #[tokio::test(flavor = "multi_thread", worker_threads = 2)]
    async fn the_writer_withholds_a_frame_the_link_predates() {
        use mush_ipc::{FrameReader, write_frame};

        fn flood_exempt_is_new(msg: &ToGateway) -> u32 {
            match msg {
                ToGateway::SetFloodExempt { .. } => 13,
                other => other.introduced_at(),
            }
        }
        let (a, b) = tokio::io::duplex(64 * 1024);
        let (tx, rx) = mpsc::channel::<ToGateway>(8);
        let metrics = Arc::new(Metrics::new());
        let teardown = Arc::new(Notify::new());
        let link = LinkVersion::announced(12);
        let w: BoxWrite = Box::new(a);
        let join = tokio::spawn(writer_loop(
            w,
            rx,
            EmissionGate::with_introduction_table(link.clone(), flood_exempt_is_new),
            vec![],
            vec![],
            Arc::clone(&metrics),
            Arc::clone(&teardown),
            Duration::from_secs(30),
        ));
        let mut frames = FrameReader::new(b);
        let gated = ToGateway::SetFloodExempt {
            char: 7,
            exempt: true,
        };
        let marker = ToGateway::Detach {
            conn: 7,
            cause: mush_ipc::DetachCause::Booted,
        };
        tx.send(gated.clone()).await.expect("queue the gated frame");
        tx.send(marker.clone())
            .await
            .expect("queue the marker frame");
        // Everything up to the marker, skipping the health ticks: the gated
        // frame must not be among it.
        let mut seen = Vec::new();
        tokio::time::timeout(Duration::from_secs(10), async {
            loop {
                let frame = frames
                    .read::<ToGateway>()
                    .await
                    .expect("read ok")
                    .expect("a frame");
                let done = frame == marker;
                seen.push(frame);
                if done {
                    break;
                }
            }
        })
        .await
        .expect("the marker frame arrives");
        assert!(
            matches!(seen.first(), Some(ToGateway::Hello { .. })),
            "the greeting is first: {seen:?}"
        );
        assert!(
            !seen.contains(&gated),
            "a 12 link must not receive a 13 frame: {seen:?}"
        );
        // The link announces 13 (the shared cell, as the reader would record
        // it) and the same writer now passes the frame.
        link.record(13);
        tx.send(gated.clone()).await.expect("queue the frame again");
        let passed = tokio::time::timeout(Duration::from_secs(10), async {
            loop {
                let frame = frames
                    .read::<ToGateway>()
                    .await
                    .expect("read ok")
                    .expect("a frame");
                if frame == gated {
                    break;
                }
                assert!(
                    matches!(frame, ToGateway::WorldHealth { .. }),
                    "only health ticks may precede it: {frame:?}"
                );
            }
        })
        .await;
        assert!(passed.is_ok(), "a 13 link receives the 13 frame");
        drop(tx);
        // A clean close: the writer says Bye and returns.
        let mut w_closed = false;
        while let Ok(Some(frame)) = frames.read::<ToGateway>().await {
            if frame == ToGateway::Bye {
                w_closed = true;
            }
        }
        assert!(w_closed, "the writer closes with Bye once the channel ends");
        tokio::time::timeout(Duration::from_secs(5), join)
            .await
            .expect("writer returns")
            .expect("writer join");
        // Silence the unused-import lint for `write_frame` under every cfg.
        let _ = write_frame::<tokio::io::DuplexStream, ToGateway>;
    }

    /// The link decision (doc 33 §4.1): a Hello inside this server's window is
    /// recorded, a first frame that is not a Hello is a pre-window peer and is
    /// recorded as such while that version is served, and a Hello outside the
    /// window is refused with the `IPC-VERSION-SKEW` marker in the error and
    /// the link left unannounced.
    #[test]
    fn admit_gateway_pins_the_window_and_the_marker() {
        let link = LinkVersion::unknown();
        admit_gateway(&link, IPC_VERSION, Some(IPC_MIN_PROTO)).expect("our own version");
        assert_eq!(link.get(), Some(IPC_VERSION));

        let link = LinkVersion::unknown();
        admit_gateway(&link, IPC_MIN_PROTO, Some(IPC_MIN_PROTO - 1))
            .expect("one step back, inside the window");
        assert_eq!(link.get(), Some(IPC_MIN_PROTO));

        // The bootstrap rule has run out (doc 33 §4.1): a first frame that is
        // not a Hello is a 12 peer, and since the bump to 14 (doc 44 unit
        // MW.24) 12 is below the window, so such a link is refused like any
        // other outside it.
        const { assert!(IPC_PRE_HELLO_VERSION < IPC_MIN_PROTO) };
        let link = LinkVersion::unknown();
        let err = admit_gateway(&link, IPC_PRE_HELLO_VERSION, None)
            .expect_err("a gateway with no Hello is below the window");
        assert!(err.to_string().contains(IPC_VERSION_SKEW_MARKER), "{err}");
        assert_eq!(link.get(), None);

        for outside in [IPC_VERSION + 1, IPC_MIN_PROTO - 1] {
            let link = LinkVersion::unknown();
            let err = admit_gateway(&link, outside, Some(outside - 1))
                .expect_err("outside the window is refused");
            assert_eq!(err.kind(), std::io::ErrorKind::InvalidData);
            assert!(
                err.to_string().contains(IPC_VERSION_SKEW_MARKER),
                "the marker names the refusal: {err}"
            );
            assert_eq!(link.get(), None, "a refused link is never announced");
        }
    }

    /// P2-EDGE-10: an accepted IPC peer that never sends `ToServer::Hello`
    /// times out inside `handshake_ipc_peer` before registering into
    /// `LinkRegistry` or allocating a link outbox.
    #[tokio::test]
    async fn p2_edge_10_pre_hello_timeout_drops_silent_ipc_peer() {
        use super::handshake_ipc_peer;
        use mush_ipc::FrameReader;

        let (server_io, mut client_io) = tokio::io::duplex(4096);
        let (server_r, server_w) = tokio::io::split(server_io);
        let metrics = Arc::new(Metrics::new());

        let task = tokio::spawn(async move {
            handshake_ipc_peer(
                Box::new(server_r),
                Box::new(server_w),
                vec![],
                vec![],
                &metrics,
                Duration::from_secs(1),
                Duration::from_millis(80),
            )
            .await
            .is_some()
        });

        // Client reads the server's Hello but deliberately never replies.
        let mut client_reader = FrameReader::new(&mut client_io);
        let hello = client_reader
            .read::<ToGateway>()
            .await
            .expect("client reads server Hello");
        assert!(matches!(hello, Some(ToGateway::Hello { .. })));

        let handshaked = tokio::time::timeout(Duration::from_secs(2), task)
            .await
            .expect("handshake must time out promptly")
            .expect("task join");
        assert!(
            !handshaked,
            "silent peer must be dropped before LinkRegistry registration"
        );
    }

    /// P2-EDGE-10: `accept_links_with` caps concurrent accepted links
    /// (both handshaking and active) so excess links are dropped immediately,
    /// and releasing a timed-out handshake frees its slot for the next peer.
    #[tokio::test]
    async fn p2_edge_10_concurrent_ipc_link_cap_drops_excess_connections() {
        use super::{accept_links_with, handshake_ipc_peer};
        use mush_ipc::{FrameReader, IpcEndpoint};
        use tokio::sync::Semaphore;

        let listener = mush_ipc::listen(&IpcEndpoint::parse("127.0.0.1:0").expect("parse"))
            .await
            .expect("listen");
        let addr = IpcEndpoint::Tcp(listener.tcp_addr().expect("tcp addr"));
        let sem = Arc::new(Semaphore::new(2));
        let metrics = Arc::new(Metrics::new());
        let accepted = Arc::new(std::sync::atomic::AtomicUsize::new(0));
        let accepted_c = Arc::clone(&accepted);
        let sem_accept = Arc::clone(&sem);
        let metrics_c = Arc::clone(&metrics);

        let server = tokio::spawn(accept_links_with(
            listener,
            sem_accept,
            move |r, w, permit| {
                accepted_c.fetch_add(1, std::sync::atomic::Ordering::SeqCst);
                let metrics = Arc::clone(&metrics_c);
                tokio::spawn(async move {
                    let _permit = permit;
                    let _ = handshake_ipc_peer(
                        r,
                        w,
                        vec![],
                        vec![],
                        &metrics,
                        Duration::from_secs(1),
                        Duration::from_millis(200),
                    )
                    .await;
                });
            },
        ));

        let (r1, _w1) = mush_ipc::connect(&addr).await.expect("c1");
        let (r2, _w2) = mush_ipc::connect(&addr).await.expect("c2");
        let mut fr1 = FrameReader::new(r1);
        let mut fr2 = FrameReader::new(r2);
        // Wait until both admitted connections have received the server's Hello
        // (proving both permits are occupied).
        assert!(matches!(
            fr1.read::<ToGateway>().await.expect("r1"),
            Some(ToGateway::Hello { .. })
        ));
        assert!(matches!(
            fr2.read::<ToGateway>().await.expect("r2"),
            Some(ToGateway::Hello { .. })
        ));
        assert_eq!(accepted.load(std::sync::atomic::Ordering::SeqCst), 2);
        assert_eq!(sem.available_permits(), 0);

        // Third connection is dropped immediately by `accept_links_with` while cap is full.
        let (mut r3, _w3) = mush_ipc::connect(&addr).await.expect("c3");
        let mut buf = [0u8; 16];
        let eof = tokio::time::timeout(
            Duration::from_secs(2),
            tokio::io::AsyncReadExt::read(&mut r3, &mut buf),
        )
        .await
        .expect("excess IPC socket must close promptly");
        assert!(matches!(eof, Ok(0) | Err(_)));
        assert_eq!(accepted.load(std::sync::atomic::Ordering::SeqCst), 2);

        // After the two silent handshakes time out (200ms), their slots return
        // and a fourth connection is admitted and receives Hello.
        tokio::time::sleep(Duration::from_millis(300)).await;
        assert_eq!(sem.available_permits(), 2);
        let (r4, _w4) = mush_ipc::connect(&addr).await.expect("c4");
        let mut fr4 = FrameReader::new(r4);
        assert!(matches!(
            tokio::time::timeout(Duration::from_secs(2), fr4.read::<ToGateway>())
                .await
                .expect("fourth peer must be admitted after timeout frees slots")
                .expect("r4"),
            Some(ToGateway::Hello { .. })
        ));

        server.abort();
    }
}
