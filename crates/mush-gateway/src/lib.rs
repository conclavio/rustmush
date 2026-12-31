//! # mush-gateway — the forked GATEWAY half (milestone M16b)
//!
//! The connection-owning half of the fork: the SSH (and, later, web) listeners,
//! the [`SessionManager`], account auth + the IP
//! guard, and the KEEPER of the boundary to the [`mush-server`] unit (doc 33
//! GG.1): it dials the server, holds every player connection while the server
//! is away, re-attaches them when it answers, and never starts, stops or
//! restarts it — systemd does. It speaks the [`mush_ipc`] boundary protocol
//! over a socket and holds none of the world / object-store / module code.
//!
//! Two seam objects mirror `mushd`'s in-process pair, but over a socket:
//!
//! - [`SocketGatewayLink`] implements `mushd`'s `GatewayLink` (gateway →
//!   server): one-way [`ToServer`] messages go straight onto the writer queue,
//!   and correlated [`ServiceReq`]s allocate an id, park a oneshot, and await
//!   the matching [`ToGateway::Reply`] the reader routes back. The world loop is
//!   never on the awaiting side (D4) — the gateway task awaits.
//! - the **reader task** (`gateway_reader`) decodes [`ToGateway`] frames and
//!   runs the same `SendTarget` → session routing `mushd`'s `InProcessTransport`
//!   does, plus the fire-and-forget session-control arms (`SetFloodExempt`,
//!   `CloseSession`, `Detach`) — resolving each locally against *its*
//!   `SessionManager` and feeding the resulting `ConnDown` back to the server
//!   as inbound.
//!
//! [`mush-server`]: https://docs.rs/mush-server
//! [`ToServer`]: mush_ipc::ToServer
//! [`ToGateway`]: mush_ipc::ToGateway
//! [`ServiceReq`]: mush_ipc::ServiceReq

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(
    clippy::unwrap_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::panic_in_result_fn
)]

use std::collections::{BTreeMap, HashMap, HashSet};
use std::net::SocketAddr;
use std::path::{Path, PathBuf};
use std::sync::Arc;
use std::sync::Mutex;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::time::{Duration, Instant};

use futures::future::BoxFuture;
use mush_config::config::Config;
use mush_config::generation::Generation;
use mush_config::ipguard::{IpGuard, SITEBAN_REFRESH};
use mush_config::metrics::Metrics;
use mush_core::DisconnectKind;
use mush_drain::lifecycle::{DrainConfig, Signals, Trigger};
use mush_drain::{listen, marker, notify};
use mush_ipc::{
    ActionSend, AttachRec, BoxRead, BoxWrite, ConnectionAdmission, DetachCause, FrameReader,
    GatewayAction, GatewayInput, GatewayLink, GatewayRequest, GatewayRequestDisposition,
    IPC_MIN_PROTO, IPC_VERSION, InputSend, IpcEndpoint, MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES,
    MAX_IN_FLIGHT_GATEWAY_INPUT_BYTES_PER_CONNECTION, MAX_IN_FLIGHT_GATEWAY_INPUTS,
    MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION, MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS,
    MAX_IN_FLIGHT_SERVICE_REQUESTS, ProtoWindow, RequestUid, ServiceReq, ServiceResp, ToGateway,
    ToServer, WireInbound, WireInboundLane,
};
use mush_net_web::{WebConfig, WebHooks};
use mush_proto::{OutputEvent, RichText};
use mush_session::{CharKey, DetachOutcome, DetachReason, SessionConfig, SessionManager};
use mush_store::ObjectStore;
use serde::Deserialize;
use tokio::sync::{mpsc, oneshot};
use tokio::task::JoinHandle;

use crate::accounts::Accounts;
use crate::delivery::{SessionDelivery, char_key, char_key_obj};
use crate::discord_bridge::DiscordRun;
use crate::drain::{GatewayDrain, GatewayHost};
use crate::ssh_bridge::{SshBridge, start_listener_on};
use crate::web_bridge::WebBridge;

pub mod accounts;
pub mod bridge_common;
pub mod composing;
pub mod controls;
pub mod delivery;
pub mod discord_bridge;
pub mod drain;
pub mod ssh_bridge;
pub mod web_bridge;

mod poison;

pub(crate) use crate::poison::locked;

/// Knobs for [`serve`].
///
/// The gateway always dials the server at `[ipc].listen` from its config (doc
/// 33 GG.1); there is no spawn-or-connect choice any more. A test harness
/// points `[ipc].listen` at the endpoint its own server bound.
pub struct GatewayOptions {
    /// The gateway's Redis KV handle (accounts/tokens/bans). Tests inject a
    /// seeded in-memory store; production opens Redis from config.
    pub store: Option<Arc<dyn ObjectStore>>,
    /// Signalled with the bound SSH listen address once it is up (the test's
    /// SSH client connects there).
    pub ssh_ready: Option<oneshot::Sender<SocketAddr>>,
    /// Signalled with the bound WEB listen address once the web listener is up
    /// (the test's WS client connects there). `None` for callers that do not
    /// need it (production reads the configured address). A web bind FAILURE
    /// (W4) leaves this unsent — the sender drops and its receiver resolves to
    /// `Err`, exactly as a never-bound listener would.
    pub web_ready: Option<oneshot::Sender<SocketAddr>>,
    /// How often the siteban mirror is re-seeded from the store. `None` uses
    /// [`SITEBAN_REFRESH`] (production). Tests shorten it so a `@siteban`
    /// issued on the server half bites within the test's patience rather than
    /// within the operator's.
    pub siteban_refresh: Option<Duration>,
    /// How long the boundary may stay in one gap before the gateway stops
    /// expecting the server back on its own and says so — the give-up notice
    /// to the players, `server_ok: false` on `/healthz`, the
    /// [`SERVER_UNREACHABLE_MARKER`] in the log. `None` uses
    /// `SERVER_UNREACHABLE_AFTER` (production: the server unit's start-limit
    /// bound, doc 33 Q-33-5). Tests shorten it.
    pub give_up_after: Option<Duration>,
    /// Which of the two gateway generations this process is (doc 33 §4.3,
    /// `--generation a|b`). Generation `b` sets bit 62 on every connection id
    /// it allocates, across all four transports, so two gateways serving one
    /// server never hand the server the same id; `a` sets none. With a
    /// generation the gateway also runs the two-generation lifecycle (doc 33
    /// §4.5): the signal streams first, the drain marker, `READY=1`, the
    /// per-generation trusted socket, `SIGUSR1` draining and `SIGTERM`
    /// finishing, the Discord lock. `None` (the tests, `mushd`) is `a` for
    /// the id bit and changes nothing else: the gateway stops on `SIGTERM`
    /// and Ctrl-C as it always did.
    pub generation: Option<Generation>,
    /// Where this generation's drain marker, Discord lock and follow
    /// handover live (doc 33 §4.5): the unit's `StateDirectory`, shared by
    /// both generations. `None` reads `$STATE_DIRECTORY`, and without that
    /// uses the data dir. Tests give each rig its own directory.
    pub state_dir: Option<PathBuf>,
    /// The drain's deadline, warnings and grace (doc 33 §4.5). `None` is the
    /// doorway's (24 h, warnings at 12h/6h/2h/1h/15m/1m, a 30 s grace on a
    /// finish; Q-33-2). Tests shorten it.
    pub drain: Option<DrainConfig>,
    /// An in-process stand-in for `SIGUSR1` and `SIGTERM` (the tests, which
    /// run two generations in one process). Only read with a generation.
    pub drain_trigger: Option<mpsc::UnboundedReceiver<Trigger>>,
    /// Serve the trusted ingress from a directory that is not setgid
    /// (`TrustedConfig::allow_own_group`): every process of the gateway's
    /// own user could then connect and forge a login. **Tests only**; the
    /// binary passes `false`.
    pub trusted_allow_own_group: bool,
}

impl Default for GatewayOptions {
    /// Production's shape with no store, no readiness channels and no
    /// generation: what the binary builds, with the fields it sets on top.
    fn default() -> GatewayOptions {
        GatewayOptions {
            store: None,
            ssh_ready: None,
            web_ready: None,
            siteban_refresh: None,
            give_up_after: None,
            generation: None,
            state_dir: None,
            drain: None,
            drain_trigger: None,
            trusted_allow_own_group: false,
        }
    }
}

/// Where a generation keeps its marker, lock and handover (doc 33 §4.5):
/// the explicit directory, else `$STATE_DIRECTORY`, else beside the data.
#[must_use]
pub fn state_directory(explicit: Option<&Path>, data_dir: &Path) -> PathBuf {
    explicit.map_or_else(
        || marker::dir(std::env::var_os("STATE_DIRECTORY").as_deref(), data_dir),
        Path::to_path_buf,
    )
}

/// The bounded shared table of parked service-request waiters, plus a `down`
/// flag the reader raises when the boundary tears down.
///
/// The `down` flag is what makes a mid-request boundary loss fail *fast* instead
/// of hanging forever (F3): the reader ([`gateway_reader`]) sets it and drops
/// every parked sender under the lock when the server EOFs / errors / says Bye,
/// and [`request`](SocketGatewayLink::request) checks it under the *same* lock
/// before parking — so a request can never register into a table that has
/// already been drained and then await a reply that will never come. Both
/// resolve to `None`, which the bridges map to the WorldGone rejection, exactly
/// as the in-process path resolves when the world task drops its oneshot.
/// Admission also happens under this lock, so the table can never exceed
/// [`MAX_IN_FLIGHT_SERVICE_REQUESTS`]; a request above that ceiling gets a
/// typed [`ServiceResp::Busy`] before any must-deliver frame is enqueued.
struct Pending {
    waiters: HashMap<u64, oneshot::Sender<ServiceResp>>,
    /// Raised once the boundary is gone; no further waiters may park.
    down: bool,
    /// Edge latch: an abusive caller at the custody ceiling must not turn the
    /// overload warning itself into an unbounded log flood.
    capacity_warned: bool,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum PendingAdmission {
    Registered,
    Down,
    Busy,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum LifecyclePhase {
    /// Capacity has been reserved, but the local session attach and its
    /// `ConnUp` have not completed yet.
    Reserved,
    /// The matching `ConnUp` was accepted into the writer FIFO.
    Live,
}

#[derive(Clone, Copy, Debug)]
struct ConnectionCustody {
    actor: mush_core::ObjId,
    phase: LifecyclePhase,
    /// Reserving a reconnect converts an existing link-dead obligation into a
    /// connection obligation. If admission is cancelled before `ConnUp`, put
    /// that obligation back rather than silently forgetting its cleanup.
    restore_linkdead_on_cancel: bool,
}

/// Restart-surviving, hard-bounded lifecycle custody.
///
/// A slot is held by each reserved/live physical connection. When the last
/// connection for an actor is lost, its slot is converted (not released) into
/// a pending-linkdead obligation until `SessionGone` is posted. This prevents
/// a churner from accumulating arbitrarily many delayed reapers while the IPC
/// writer is healthy and then releasing all of them into a stalled FIFO.
struct LifecycleCustody {
    connections: HashMap<u64, ConnectionCustody>,
    /// Per-actor total connections (Reserved + Live) for O(1) teardown checks.
    actor_total: HashMap<mush_core::ObjId, usize>,
    /// Per-actor Live connections for O(1) cancel_reserved checks.
    actor_live: HashMap<mush_core::ObjId, usize>,
    /// Per-actor Reserved connection ids for O(1) replacement/expiry lookups.
    actor_reserved: HashMap<mush_core::ObjId, Vec<u64>>,
    pending_linkdead: HashSet<mush_core::ObjId>,
    admission_warned: bool,
    cap: usize,
}

impl LifecycleCustody {
    fn new(queue_cap: usize) -> LifecycleCustody {
        LifecycleCustody {
            connections: HashMap::new(),
            actor_total: HashMap::new(),
            actor_live: HashMap::new(),
            actor_reserved: HashMap::new(),
            pending_linkdead: HashSet::new(),
            admission_warned: false,
            cap: queue_cap.clamp(1, MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS),
        }
    }

    fn obligations(&self) -> usize {
        self.connections.len() + self.pending_linkdead.len()
    }

    fn insert_reserved(
        &mut self,
        conn: u64,
        actor: mush_core::ObjId,
        restore_linkdead_on_cancel: bool,
    ) {
        self.connections.insert(
            conn,
            ConnectionCustody {
                actor,
                phase: LifecyclePhase::Reserved,
                restore_linkdead_on_cancel,
            },
        );
        *self.actor_total.entry(actor).or_insert(0) += 1;
        self.actor_reserved.entry(actor).or_default().push(conn);
    }

    fn promote_live(&mut self, conn: u64) {
        let Some(custody) = self.connections.get_mut(&conn) else {
            return;
        };
        if custody.phase == LifecyclePhase::Live {
            return;
        }
        let actor = custody.actor;
        custody.phase = LifecyclePhase::Live;
        custody.restore_linkdead_on_cancel = false;
        *self.actor_live.entry(actor).or_insert(0) += 1;
        if let Some(reserved) = self.actor_reserved.get_mut(&actor) {
            reserved.retain(|&c| c != conn);
            if reserved.is_empty() {
                self.actor_reserved.remove(&actor);
            }
        }
    }

    fn remove_conn_indexed(&mut self, conn: u64) -> Option<ConnectionCustody> {
        let custody = self.connections.remove(&conn)?;
        let actor = custody.actor;
        if let Some(total) = self.actor_total.get_mut(&actor) {
            *total = total.saturating_sub(1);
            if *total == 0 {
                self.actor_total.remove(&actor);
            }
        }
        match custody.phase {
            LifecyclePhase::Live => {
                if let Some(live) = self.actor_live.get_mut(&actor) {
                    *live = live.saturating_sub(1);
                    if *live == 0 {
                        self.actor_live.remove(&actor);
                    }
                }
            }
            LifecyclePhase::Reserved => {
                if let Some(reserved) = self.actor_reserved.get_mut(&actor) {
                    reserved.retain(|&c| c != conn);
                    if reserved.is_empty() {
                        self.actor_reserved.remove(&actor);
                    }
                }
            }
        }
        Some(custody)
    }

    fn cancel_reserved(&mut self, conn: u64) {
        let Some(custody) = self.connections.get(&conn).copied() else {
            return;
        };
        if custody.phase != LifecyclePhase::Reserved {
            return;
        }
        let _ = self.remove_conn_indexed(conn);
        if custody.restore_linkdead_on_cancel {
            let actor_is_live = self.actor_live.get(&custody.actor).copied().unwrap_or(0) > 0;
            if !actor_is_live {
                let replacement_conn = self
                    .actor_reserved
                    .get(&custody.actor)
                    .and_then(|ids| ids.first().copied());
                if let Some(rep_conn) = replacement_conn
                    && let Some(replacement) = self.connections.get_mut(&rep_conn)
                {
                    // Preserve exactly one restoration responsibility across
                    // concurrent reconnect attempts. If this replacement is
                    // cancelled too, the original link-dead obligation comes
                    // back; if it reaches ConnUp, the obligation is satisfied.
                    replacement.restore_linkdead_on_cancel = true;
                } else {
                    self.pending_linkdead.insert(custody.actor);
                }
            }
        }
        if self.obligations() < self.cap {
            self.admission_warned = false;
        }
    }

    fn observe_conn_down(&mut self, conn: u64, actor: mush_core::ObjId, reason: DisconnectKind) {
        if let Some(custody) = self.remove_conn_indexed(conn) {
            if custody.actor != actor {
                tracing::error!(
                    conn,
                    expected_actor = %custody.actor,
                    actual_actor = %actor,
                    "ConnDown actor disagrees with lifecycle custody"
                );
            }
            let actor_still_live = self.actor_total.get(&custody.actor).copied().unwrap_or(0) > 0;
            if reason == DisconnectKind::Lost && !actor_still_live {
                // Convert the last lost connection's slot into the delayed
                // SessionGone obligation; do not release capacity yet.
                self.pending_linkdead.insert(custody.actor);
            }
        }
        if self.obligations() < self.cap {
            self.admission_warned = false;
        }
    }

    fn observe_session_gone(&mut self, actor: mush_core::ObjId) -> Vec<u64> {
        self.pending_linkdead.remove(&actor);
        let cancelled: Vec<u64> = self.actor_reserved.remove(&actor).unwrap_or_default();
        for &conn in &cancelled {
            let _ = self.remove_conn_indexed(conn);
        }
        if self.obligations() < self.cap {
            self.admission_warned = false;
        }
        cancelled
    }
}

#[derive(Clone, Copy, Debug, Default)]
struct ConnectionInputCustody {
    count: usize,
    bytes: usize,
}

#[derive(Clone, Debug)]
struct CustodiedInput {
    request: GatewayRequest,
    bytes: usize,
}

/// Gateway-process-owned replay pool for player input.
///
/// Entries survive a server restart and remain until an explicit server
/// disposition transfers/releases ownership. The `BTreeMap` follows the
/// epoch/sequence UID ordering, so a reconnect replays the exact accepted FIFO
/// after the attachment barrier. Both global and per-connection count/byte
/// ceilings are enforced before a frame enters the writer queue.
#[derive(Default)]
struct InputCustody {
    changed: Arc<tokio::sync::Notify>,
    entries: BTreeMap<RequestUid, CustodiedInput>,
    per_connection: HashMap<u64, ConnectionInputCustody>,
    bytes: usize,
    capacity_warned: bool,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum InputCustodyAdmission {
    Admitted,
    Full { warn: bool },
    Invalid,
}

impl InputCustody {
    fn admit(&mut self, request: GatewayRequest) -> InputCustodyAdmission {
        if !request.has_valid_uid() || self.entries.contains_key(&request.uid) {
            return InputCustodyAdmission::Invalid;
        }
        let Ok(bytes) = request.input.logical_bytes() else {
            return InputCustodyAdmission::Invalid;
        };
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
            return InputCustodyAdmission::Full { warn };
        }

        self.entries
            .insert(request.uid, CustodiedInput { request, bytes });
        self.bytes += bytes;
        let account = self.per_connection.entry(conn).or_default();
        account.count += 1;
        account.bytes += bytes;
        self.capacity_warned = false;
        InputCustodyAdmission::Admitted
    }

    fn remove(&mut self, uid: RequestUid) -> Option<GatewayRequest> {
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

    fn remove_conn(&mut self, conn: u64) -> usize {
        let doomed: Vec<RequestUid> = self
            .entries
            .iter()
            .filter(|(_, held)| held.request.input.conn() == conn)
            .map(|(uid, _)| *uid)
            .collect();
        let removed = doomed.len();
        for uid in doomed {
            let _ = self.remove(uid);
        }
        removed
    }

    fn snapshot(&self) -> Vec<GatewayRequest> {
        self.entries
            .values()
            .map(|held| held.request.clone())
            .collect()
    }
}

/// A `to_server` sender paired with the shared external depth gauge (M18). The
/// channel stays UNBOUNDED (a single FIFO the must-deliver frames can never be
/// blocked on — `ConnUp` must precede a conn's `Cmd`s), but every enqueue bumps
/// `depth` and [`gateway_writer`] decrements it after each successful
/// `write_frame`, so `depth` tracks the queue's TRUE occupancy. The
/// [`SocketGatewayLink`] input-shed reads it to decide whether to drop a
/// `Cmd`/`Query`; every send also records the `to_server` high-water gauge with
/// an edge-gated warn. Cloned into every producer (the link, the delivery
/// transport, the reader's session-control helpers) so they all bump the SAME
/// gauge.
#[derive(Clone)]
pub(crate) struct ToServerTx {
    tx: mpsc::UnboundedSender<ToServer>,
    /// Shared external depth gauge: `+1` per enqueue here, `-1` per successful
    /// write in [`gateway_writer`].
    depth: Arc<AtomicU64>,
    /// The world loop's registry (records the `to_server` high-water).
    metrics: Arc<Metrics>,
    /// Edge latch for the high-water warn (per-crossing, never per-push).
    hw_warned: Arc<AtomicBool>,
    /// `[ipc].to_server_cap` — the high-water threshold base.
    cap: usize,
    /// `[ipc].high_water_warn_pct` — percent of `cap` at which a crossing warns.
    high_water_pct: u8,
    /// Shared across boundary restarts. Every producer (including reverse
    /// session-control handling) observes the same lifecycle reservations.
    lifecycle: Arc<Mutex<LifecycleCustody>>,
}

impl ToServerTx {
    /// Wrap a fresh boundary's `to_server` sender with a zeroed depth gauge.
    fn new(
        tx: mpsc::UnboundedSender<ToServer>,
        depth: Arc<AtomicU64>,
        metrics: Arc<Metrics>,
        cap: usize,
        high_water_pct: u8,
        lifecycle: Arc<Mutex<LifecycleCustody>>,
    ) -> ToServerTx {
        ToServerTx {
            tx,
            depth,
            metrics,
            hw_warned: Arc::new(AtomicBool::new(false)),
            cap,
            high_water_pct,
            lifecycle,
        }
    }

    /// The current queue occupancy (frames enqueued but not yet written).
    fn depth(&self) -> u64 {
        self.depth.load(Ordering::Relaxed)
    }

    /// Reserve lifecycle capacity before a caller attaches the connection to
    /// its local session table. No frame exists yet, so a refusal here sheds no
    /// must-deliver work.
    fn try_reserve_connection(&self, conn: u64, actor: mush_core::ObjId) -> ConnectionAdmission {
        let queue_cap = self.cap.max(1);
        let queue_depth = self.depth();
        let mut lifecycle = locked(&self.lifecycle, "lifecycle custody");

        if lifecycle.connections.contains_key(&conn) {
            tracing::error!(conn, %actor, "duplicate lifecycle reservation refused");
            return ConnectionAdmission::Busy;
        }

        let reuses_linkdead = lifecycle.pending_linkdead.contains(&actor);
        let at_custody_cap = !reuses_linkdead && lifecycle.obligations() >= lifecycle.cap;
        let at_queue_cap = queue_depth >= queue_cap as u64;
        if at_custody_cap || at_queue_cap {
            if !lifecycle.admission_warned {
                tracing::warn!(
                    conn,
                    %actor,
                    queue_len = queue_depth,
                    queue_cap,
                    lifecycle_obligations = lifecycle.obligations(),
                    lifecycle_cap = lifecycle.cap,
                    "connection admission refused before lifecycle custody"
                );
                lifecycle.admission_warned = true;
            }
            return ConnectionAdmission::Busy;
        }

        if reuses_linkdead {
            lifecycle.pending_linkdead.remove(&actor);
        }
        lifecycle.insert_reserved(conn, actor, reuses_linkdead);
        lifecycle.admission_warned = false;
        ConnectionAdmission::Reserved
    }

    /// Cancel a reservation that never reached `ConnUp`.
    fn cancel_connection_reservation(&self, conn: u64) {
        locked(&self.lifecycle, "lifecycle custody").cancel_reserved(conn);
    }

    /// Enqueue one frame after applying lifecycle bookkeeping. New `ConnUp`
    /// frames require a prior reservation; once reserved they are never shed,
    /// even if other must-deliver traffic fills the queue before the attach is
    /// posted. Teardown converts/releases that bounded custody while preserving
    /// the one FIFO's `ConnUp`-before-input ordering.
    pub(crate) fn send(&self, msg: ToServer) -> bool {
        if let ToServer::Inbound(WireInbound::ConnUp { conn, actor, .. }) = &msg {
            let conn = *conn;
            let actor = *actor;
            let mut lifecycle = locked(&self.lifecycle, "lifecycle custody");
            let valid_reservation = matches!(
                lifecycle.connections.get(&conn),
                Some(ConnectionCustody {
                    actor: reserved_actor,
                    phase: LifecyclePhase::Reserved,
                    ..
                }) if *reserved_actor == actor
            );
            if !valid_reservation {
                tracing::error!(conn, %actor, "ConnUp without matching lifecycle reservation refused");
                return false;
            }

            let sent = self.enqueue_raw(msg);
            if sent {
                lifecycle.promote_live(conn);
            } else {
                lifecycle.cancel_reserved(conn);
            }
            return sent;
        }

        if let ToServer::Inbound(WireInbound::ConnDown {
            conn,
            actor,
            reason,
        }) = &msg
        {
            let conn = *conn;
            let actor = *actor;
            let reason = *reason;
            // Hold the lifecycle lock through enqueue so a concurrent `ConnUp`
            // for this conn/actor cannot overtake its teardown in the FIFO.
            let mut lifecycle = locked(&self.lifecycle, "lifecycle custody");
            lifecycle.observe_conn_down(conn, actor, reason);
            return self.enqueue_raw(msg);
        }

        if let ToServer::Inbound(WireInbound::SessionGone { actor }) = &msg {
            let actor = *actor;
            // Serialize expiry against reservations. If expiry won while a
            // reconnect was merely reserved, invalidate that reservation: its
            // later ConnUp fails and rolls the local attach back, preserving
            // SessionGone-before-any-fresh-ConnUp ordering.
            let mut lifecycle = locked(&self.lifecycle, "lifecycle custody");
            let cancelled = lifecycle.observe_session_gone(actor);
            for conn in cancelled {
                tracing::warn!(conn, %actor, "link-dead expiry canceled an in-progress reconnect reservation");
            }
            return self.enqueue_raw(msg);
        }

        self.enqueue_raw(msg)
    }

    /// Bump the gauge (recording the high-water), then enqueue. Returns `false`
    /// only when the receiver is gone, undoing the gauge bump in that case.
    fn enqueue_raw(&self, msg: ToServer) -> bool {
        let depth = self.depth.fetch_add(1, Ordering::Relaxed) + 1;
        self.observe_depth(depth);
        if self.tx.send(msg).is_ok() {
            true
        } else {
            self.depth.fetch_sub(1, Ordering::Relaxed);
            false
        }
    }

    /// Record a queue-occupancy observation into the high-water gauge and fire an
    /// edge-gated warn on a NEW crossing of `high_water_pct` of `cap`.
    fn observe_depth(&self, depth: u64) {
        self.metrics.observe_ipc_to_server_depth(depth);
        let threshold = self.cap.saturating_mul(self.high_water_pct as usize) / 100;
        if threshold > 0 && depth >= threshold as u64 {
            if !self.hw_warned.swap(true, Ordering::Relaxed) {
                tracing::warn!(
                    dir = "to_server",
                    queue_len = depth,
                    cap = self.cap,
                    "ipc queue high-water crossed"
                );
            }
        } else {
            self.hw_warned.store(false, Ordering::Relaxed);
        }
    }
}

/// One live server boundary: the current connection's `ToServer` writer inbox
/// plus its own correlated-request table. Swapped as a unit each (re)connect so
/// a stale reply table is never reused across a restart (M16c). A fresh table
/// per connection means [`request`](SocketGatewayLink::request) and the reader's
/// teardown drain always agree on the SAME table for one server lifetime.
struct BoundaryConn {
    tx: ToServerTx,
    pending: Arc<Mutex<Pending>>,
}

impl BoundaryConn {
    /// Send one correlated service request over THIS exact boundary.
    ///
    /// Keeping registration and send on the connection lets the restart
    /// supervisor prove a fresh server is resynchronized before publishing it
    /// through `BoundaryHandle`. The ordinary [`SocketGatewayLink`] path uses
    /// the same helper after allocating a process-unique request id.
    fn request_with_id(
        self: &Arc<Self>,
        id: u64,
        req: ServiceReq,
    ) -> BoxFuture<'static, Option<ServiceResp>> {
        let (otx, orx) = oneshot::channel();
        // Park the waiter BEFORE sending so a fast reply can never race ahead
        // of registration. Admission and boundary teardown share this lock, so
        // a waiter cannot slip into an already-drained table.
        let admission = {
            let mut p = locked(&self.pending, "pending table");
            if p.down {
                PendingAdmission::Down
            } else if p.waiters.len() >= MAX_IN_FLIGHT_SERVICE_REQUESTS
                || p.waiters.contains_key(&id)
            {
                if !p.capacity_warned {
                    tracing::warn!(
                        id,
                        pending = p.waiters.len(),
                        cap = MAX_IN_FLIGHT_SERVICE_REQUESTS,
                        "ipc service-request custody full or correlation id already live; refusing request"
                    );
                    p.capacity_warned = true;
                }
                PendingAdmission::Busy
            } else {
                p.waiters.insert(id, otx);
                PendingAdmission::Registered
            }
        };
        match admission {
            PendingAdmission::Down => return Box::pin(async move { None }),
            PendingAdmission::Busy => {
                return Box::pin(async move { Some(ServiceResp::Busy) });
            }
            PendingAdmission::Registered => {}
        }

        // A ServiceReq is must-deliver once its bounded waiter custody has been
        // admitted. A failed enqueue removes that exact waiter immediately.
        let sent = self.tx.send(ToServer::Request { id, req });
        let pending = Arc::clone(&self.pending);
        Box::pin(async move {
            if !sent {
                let mut p = locked(&pending, "pending table");
                p.waiters.remove(&id);
                p.capacity_warned = false;
                return None;
            }
            orx.await.ok()
        })
    }
}

/// Input contexts may absorb one additional queue-capacity burst so a normal
/// pasted mail body is less likely to shed, but exemption from the transport
/// rate limiter must never mean unbounded custody in the IPC queue.
const INPUT_CONTEXT_QUEUE_MULTIPLIER: usize = 2;

/// The gateway's swappable pointer to the CURRENT server boundary, or `None`
/// during a restart gap (D3). Cloned into [`SocketGatewayLink`] so every input
/// path targets the live boundary — or rejects, when the server is down and the
/// keeper is dialing it. Held stable across restarts; only the inner
/// [`BoundaryConn`] swaps, so the bridges never re-wire their `Arc<dyn
/// GatewayLink>`.
#[derive(Clone, Default)]
struct BoundaryHandle {
    inner: Arc<Mutex<Option<Arc<BoundaryConn>>>>,
    /// Raised for the duration of a restart gap (server down, the keeper
    /// dialing), so the input path surfaces a clear "restarting" notice rather
    /// than a generic drop.
    restarting: Arc<AtomicBool>,
    /// Raised, inside a gap, once the keeper has stopped expecting the server
    /// back on its own (doc 33 GG.1): the input path then says "down" rather
    /// than "restarting; hold on". Cleared with the gap.
    unreachable: Arc<AtomicBool>,
    generation: Arc<AtomicU64>,
    changed: Arc<tokio::sync::Notify>,
}

impl BoundaryHandle {
    /// The current live boundary, or `None` during a restart gap.
    fn current(&self) -> Option<Arc<BoundaryConn>> {
        locked(&self.inner, "boundary handle").clone()
    }

    /// Install a freshly (re)connected boundary and clear the restart gap.
    fn connect(&self, conn: Arc<BoundaryConn>) {
        *locked(&self.inner, "boundary handle") = Some(conn);
        self.restarting.store(false, Ordering::SeqCst);
        self.unreachable.store(false, Ordering::SeqCst);
        self.generation.fetch_add(1, Ordering::SeqCst);
        self.changed.notify_waiters();
    }

    /// Enter the restart gap: drop the live boundary and refuse input until the
    /// next [`connect`](BoundaryHandle::connect).
    fn enter_gap(&self) {
        self.restarting.store(true, Ordering::SeqCst);
        *locked(&self.inner, "boundary handle") = None;
        self.generation.fetch_add(1, Ordering::SeqCst);
        self.changed.notify_waiters();
    }

    /// Stop expecting the server back on its own (doc 33 GG.1): the gap
    /// stays a gap, the input path's wording changes. Cleared by
    /// [`connect`](BoundaryHandle::connect).
    fn give_up(&self) {
        self.unreachable.store(true, Ordering::SeqCst);
    }

    /// Whether the keeper has stopped expecting the server back on its own.
    fn server_unreachable(&self) -> bool {
        self.unreachable.load(Ordering::SeqCst)
    }

    /// Whether the boundary is down or the keeper is dialing a replacement.
    fn is_restarting(&self) -> bool {
        // The reader marks its request table down before waking failed fences.
        // Their callers can run before the keeper observes reader exit and
        // enters the explicit gap. Preserve player transports in that interval.
        self.restarting.load(Ordering::SeqCst)
            || self
                .current()
                .is_some_and(|conn| locked(&conn.pending, "pending table").down)
    }
}

/// The gateway's siteban mirror keeper.
///
/// `@siteban` runs in the SERVER half: it writes `ban:{ip}` through the store,
/// waits for the acknowledgement, and mirrors the ban into *its* [`IpGuard`].
/// In the forked deployment that guard admits nothing — the guard the SSH and
/// web listeners consult lives here, in the gateway, and was seeded once at
/// boot. So a staff `@siteban` used to persist correctly and never take effect
/// until the gateway was restarted.
///
/// The fix is deliberately NOT a new `ToGateway` frame. An unknown enum arm is
/// an rmp decode error, which [`gateway_reader`] maps to a boundary teardown
/// that drops every player. Since doc 33 cut GG.0 a new frame can be gated by
/// the link's announced version (`mush_ipc::EmissionGate`), so it is no longer
/// a deploy-order hazard — but it is still a protocol bump and a deploy of
/// both halves, where a fact both halves can read from the store needs
/// neither. Both halves already share the store, so the gateway re-reads it: every
/// [`SitebanMirror::interval`] it replaces the whole mirror from `ban:*`, which
/// propagates a set, a clear and an expiry alike, and then drops any live
/// connection whose peer address the refreshed mirror now blocks. It also reads
/// the five-minute `tempban-lift:*` commands; the guard consumes each ID once,
/// applying only to password failures predating that command.
#[derive(Clone)]
struct SitebanMirror {
    store: Arc<dyn ObjectStore>,
    guard: Arc<IpGuard>,
    sessions: Arc<SessionManager>,
    /// Reporting a drop needs the CURRENT boundary: a detach the server never
    /// hears about would leave it announcing a player who is gone.
    boundary: BoundaryHandle,
    /// Shared lifecycle ledger so a gap-time web-token eviction releases its
    /// slot even while the server boundary is down.
    lifecycle: Arc<Mutex<LifecycleCustody>>,
    /// Shared input replay custody so ejected connections' queued commands are
    /// discarded before any reconnect replay (P2-EDGE-9).
    input_custody: Arc<Mutex<InputCustody>>,
    /// Gateway-side control hooks (used to reconcile live web tokens against
    /// the shared store on periodic refresh and post-gap reconnect).
    controls: Arc<controls::GatewayControls>,
    interval: Duration,
}

impl SitebanMirror {
    /// Re-seed the mirror from the store, enforce it against live
    /// connections, and reconcile live web tokens against the shared store.
    /// Returns the number of connections dropped. A store read failure leaves
    /// the previous mirror (and live web sessions) in place — a transient
    /// Redis blip must never un-ban the site or drop valid sessions.
    async fn refresh(&self) -> usize {
        // Lifts are store commands, not removals from `ban:*`. Read them even
        // when siteban refresh fails; each guard consumes every ID only once.
        match self.store.get_tempban_lifts().await {
            Ok(lifts) => {
                for lift in lifts {
                    self.guard.apply_tempban_lift(
                        lift.ip,
                        &lift.id,
                        lift.issued_unix_ms,
                        lift.expires_unix,
                    );
                }
            }
            Err(error) => tracing::warn!(%error, "tempban lift refresh failed"),
        }
        let mut dropped = 0usize;
        match self.store.get_bans().await {
            Ok(bans) => {
                // `load_sitebans` replaces the mirror wholesale and drops entries that
                // have already expired, so this one call covers set, clear and expiry.
                self.guard.load_sitebans(
                    bans.into_iter()
                        .filter_map(|b| b.ip.parse().ok().map(|ip| (ip, b.until_unix))),
                );
                dropped += self.drop_banned_connections();
            }
            Err(e) => {
                tracing::warn!(error = %e, "siteban refresh failed; keeping the current mirror");
            }
        }
        dropped += self.reconcile_web_tokens().await;
        dropped
    }

    /// Reconcile live web connections' bearer tokens against the shared store
    /// (EXT-P1-3): catches tokens revoked on another gateway generation during
    /// a server restart gap (when IPC broadcast could not cross) as well as
    /// tokens that expired or were deleted by `@newpassword` during a gap.
    async fn reconcile_web_tokens(&self) -> usize {
        let hashes = self.controls.live_web_token_hashes();
        if hashes.is_empty() {
            return 0;
        }
        let presence = match self.store.tokens_present_batch(&hashes).await {
            Ok(presence) => presence,
            Err(e) => {
                tracing::warn!(
                    error = %e,
                    "web token reconciliation read failed; keeping live connections"
                );
                return 0;
            }
        };
        let mut dropped = 0usize;
        for (hash, is_present) in hashes.into_iter().zip(presence) {
            if is_present {
                continue;
            }
            let doomed = self.controls.revoke_web_token(&hash);
            if doomed.is_empty() {
                continue;
            }
            let notice = Arc::new(OutputEvent::Disconnect {
                reason: RichText::tag("system", "You have logged out."),
            });
            let to_server_tx = self.boundary.current().map(|c| c.tx.clone());
            for conn in doomed {
                let conn_id = mush_session::ConnId(conn);
                locked(&self.input_custody, "input custody").remove_conn(conn);
                let _ = self.sessions.send_to_conn(conn_id, Arc::clone(&notice));
                if let Some(tx) = &to_server_tx {
                    detach_one_conn(&self.sessions, tx, conn, DetachCause::Booted);
                } else {
                    let actor = self
                        .sessions
                        .session_of_conn(conn_id)
                        .and_then(|s| self.sessions.character_of(s))
                        .map(char_key_obj);
                    if self
                        .sessions
                        .detach(conn_id, DetachReason::Booted)
                        .is_some()
                        && let Some(actor) = actor
                    {
                        locked(&self.lifecycle, "lifecycle custody").observe_conn_down(
                            conn,
                            actor,
                            DisconnectKind::Boot,
                        );
                    }
                }
                self.controls.forget_web_conn(conn);
                dropped += 1;
            }
        }
        if dropped > 0 {
            tracing::info!(
                dropped,
                "web token reconciliation ejected revoked connections"
            );
        }
        dropped
    }

    /// Close every live connection whose peer address the mirror now blocks
    /// (owner decision: a siteban ejects, it does not merely lock the door
    /// behind the people already inside). Idempotent — the connections it
    /// drops are gone by the next pass. Also detaches locally and discards
    /// queued input custody during a server restart gap (P2-EDGE-9).
    fn drop_banned_connections(&self) -> usize {
        if self.guard.siteban_count() == 0 {
            return 0;
        }
        let to_server_tx = self.boundary.current().map(|c| c.tx.clone());
        let now = mush_config::unix_now_s();
        let mut dropped = 0usize;
        for meta in self.sessions.who() {
            for handle in self.sessions.conns_of_session(meta.sess) {
                if !self.guard.siteban_active_at(handle.addr, now) {
                    continue;
                }
                let conn = handle.id.0;
                locked(&self.input_custody, "input custody").remove_conn(conn);
                if let Some(tx) = &to_server_tx {
                    detach_one_conn(&self.sessions, tx, conn, DetachCause::Booted);
                } else {
                    let conn_id = mush_session::ConnId(conn);
                    let actor = self
                        .sessions
                        .session_of_conn(conn_id)
                        .and_then(|s| self.sessions.character_of(s))
                        .map(char_key_obj);
                    if self
                        .sessions
                        .detach(conn_id, DetachReason::Booted)
                        .is_some()
                        && let Some(actor) = actor
                    {
                        locked(&self.lifecycle, "lifecycle custody").observe_conn_down(
                            conn,
                            actor,
                            DisconnectKind::Boot,
                        );
                    }
                }
                self.controls.forget_web_conn(conn);
                dropped += 1;
            }
        }
        if dropped > 0 {
            tracing::info!(dropped, "siteban refresh ejected live connections");
        }
        dropped
    }
}

/// Log the SSH accept gates' counters once a minute, when there are any
/// (doc 29a §9; the doorway's `summarize_forever`): the refusals by reason,
/// the evictions and the exempt admissions. Taking them resets them, so
/// each line is that minute's.
async fn accept_refusal_summary_loop(guard: Arc<IpGuard>) {
    let mut tick = tokio::time::interval(Duration::from_secs(60));
    tick.tick().await;
    loop {
        tick.tick().await;
        let counters = guard.take_counters();
        if !counters.is_empty() {
            tracing::info!(
                ?counters,
                live = guard.live(),
                "SSH accept refusals in the last minute"
            );
        }
    }
}

/// The refresh task: bounded lift discovery plus the siteban read per interval, for
/// the gateway's whole lifetime.
async fn siteban_refresh_loop(mirror: SitebanMirror) {
    let mut ticker = tokio::time::interval(mirror.interval);
    ticker.set_missed_tick_behavior(tokio::time::MissedTickBehavior::Delay);
    // The first tick completes immediately; the boot seed already happened.
    ticker.tick().await;
    loop {
        ticker.tick().await;
        mirror.refresh().await;
    }
}

/// The web `hello` manifest the server advertises in its [`ToGateway::Hello`]:
/// the per-module `features` (comsys as `"channels"`) and the panel-feed
/// `panels` (module feeds plus `"who"`). Captured at the handshake and shared
/// live with [`WebBridge`] so every web `hello`, `PanelSubscribe`, and `Sheet`
/// query sees the latest manifest even when the gateway booted into a server
/// gap before the first handshake or across a server restart.
#[derive(Clone, Debug, Default)]
pub(crate) struct HelloManifest {
    pub(crate) features: Vec<String>,
    pub(crate) panels: Vec<String>,
}

/// The shared, restart-surviving cache of the latest [`HelloManifest`] the
/// server delivered.
pub(crate) type ManifestCache = Arc<Mutex<HelloManifest>>;

/// The gateway-side [`GatewayLink`]: serializes every gateway → server message
/// onto the CURRENT boundary socket (via the swappable `BoundaryHandle`) and
/// correlates [`ServiceReq`]/[`ServiceResp`] pairs by a monotonic id. A restart
/// swaps the boundary underneath it; the bridges hold the same
/// `Arc<dyn GatewayLink>` for the gateway's whole lifetime.
pub struct SocketGatewayLink {
    boundary: BoundaryHandle,
    next_id: AtomicU64,
    /// Random identity for this gateway process. Combined with
    /// `next_input_sequence` to make restart-replay UIDs unique across gateway
    /// process lifetimes without persistence.
    input_epoch: u64,
    next_input_sequence: AtomicU64,
    /// Stable across server restarts; released only by an explicit server
    /// disposition (or rolled back when the initial enqueue fails).
    input_custody: Arc<Mutex<InputCustody>>,
    /// Stable across server restarts so held sessions and delayed link-dead
    /// cleanup retain the same bounded custody ledger as each fresh writer.
    lifecycle: Arc<Mutex<LifecycleCustody>>,
    /// The gateway's session manager — consulted by the input-shed to never drop
    /// a flood-exempt (input-context) connection's `Cmd`/`Query` (M18), mirroring
    /// how such a paste bypasses the flood throttle.
    sessions: Arc<SessionManager>,
    /// The shared registry: the input-shed bumps `ipc_frames_shed_total` and the
    /// `to_server` high-water here.
    metrics: Arc<Metrics>,
    /// `[ipc].to_server_cap`: at/over this depth a `Cmd`/`Query` is shed (M18).
    to_server_cap: usize,
}

impl SocketGatewayLink {
    /// Allocate a correlation id without ever wrapping back into the live id
    /// space. Exhaustion is practically unreachable, but wrapping could pair
    /// a reply with the wrong parked waiter, so it must fail closed.
    fn allocate_request_id(&self) -> Option<u64> {
        self.next_id
            .fetch_update(Ordering::Relaxed, Ordering::Relaxed, |current| {
                current.checked_add(1)
            })
            .ok()
    }

    /// A fresh, empty pending-request table for one boundary connection.
    fn pending_table() -> Arc<Mutex<Pending>> {
        Arc::new(Mutex::new(Pending {
            waiters: HashMap::new(),
            down: false,
            capacity_warned: false,
        }))
    }

    /// Whether `input` is a flood-exempt connection's composed command line
    /// (an input-context paste — mail/chargen). Such lines receive a bounded
    /// extra burst window; they never bypass IPC custody limits entirely.
    /// Strictly limited to [`GatewayInput::Cmd`] (HIGH-2): queries, invokes,
    /// and structured actions never receive the flood-exempt burst window.
    fn is_input_exempt(&self, input: &GatewayInput) -> bool {
        match input {
            GatewayInput::Cmd { actor, .. } => self.sessions.is_char_flood_exempt(char_key(*actor)),
            GatewayInput::Query { .. } | GatewayInput::Invoke { .. } | GatewayInput::Action(_) => {
                false
            }
        }
    }

    fn allocate_input_request(&self, input: GatewayInput) -> Option<GatewayRequest> {
        self.next_input_sequence
            .fetch_update(Ordering::Relaxed, Ordering::Relaxed, |current| {
                current.checked_add(1)
            })
            .ok()
            .map(|sequence| GatewayRequest::new(self.input_epoch, sequence, input))
    }

    /// The shared send + input-shed decision behind both
    /// [`to_server`](GatewayLink::to_server) and
    /// [`to_server_input`](GatewayLink::to_server_input) (M18). `Cmd`,
    /// `Query`, and pre-custody `Action` are sheddable: ordinary input is dropped at
    /// `to_server_cap`; input-context traffic gets one additional bounded cap
    /// of burst room and is then dropped too. Every must-deliver frame
    /// (lifecycle, control, `ReAnnounce`, ...) always enqueues (I1). A missing
    /// boundary (restart gap / shutdown) resolves to [`InputSend::Gone`].
    fn classify_send(&self, msg: ToServer) -> InputSend {
        let Some(conn) = self.boundary.current() else {
            // Session teardown can race a server restart gap. No peer exists to
            // receive these frames, but the next ReAnnounce snapshot is built
            // from the already-updated SessionManager, so update the stable
            // custody ledger locally or gap-time disconnects would leak slots.
            let mut lifecycle = locked(&self.lifecycle, "lifecycle custody");
            match &msg {
                ToServer::Inbound(WireInbound::ConnUp { conn, .. }) => {
                    lifecycle.cancel_reserved(*conn);
                }
                ToServer::Inbound(WireInbound::ConnDown {
                    conn,
                    actor,
                    reason,
                }) => lifecycle.observe_conn_down(*conn, *actor, *reason),
                ToServer::Inbound(WireInbound::SessionGone { actor }) => {
                    let cancelled = lifecycle.observe_session_gone(*actor);
                    for conn in cancelled {
                        tracing::warn!(
                            conn,
                            %actor,
                            "gap-time link-dead expiry canceled a reconnect reservation"
                        );
                    }
                }
                _ => {}
            }
            return InputSend::Gone;
        };
        let input = match msg {
            ToServer::Inbound(wire) => match wire.classify() {
                WireInboundLane::Custodied(input) => input,
                WireInboundLane::Sheddable(advisory) => {
                    return self.classify_sheddable_on(&conn, advisory);
                }
                WireInboundLane::Lifecycle(lifecycle) => {
                    return if conn.tx.send(ToServer::Inbound(lifecycle)) {
                        InputSend::Sent
                    } else {
                        InputSend::Gone
                    };
                }
            },
            other => {
                return if conn.tx.send(other) {
                    InputSend::Sent
                } else {
                    InputSend::Gone
                };
            }
        };

        self.classify_input_on(&conn, input)
    }

    /// Bounded, sheddable, non-custodied send for advisory player signals
    /// (`WireInbound::Composing`, `WireInbound::Respond`). Never flood-exempt,
    /// never routes onto the unbounded must-deliver lifecycle lane, and
    /// validates payload bounds before queuing (HIGH-1, SAN-M6).
    fn classify_sheddable_on(&self, conn: &BoundaryConn, advisory: WireInbound) -> InputSend {
        let kind = match &advisory {
            WireInbound::Composing { .. } => "composing",
            WireInbound::Respond { .. } => "respond",
            _ => "advisory",
        };
        if let Err(err) = advisory.validate_sheddable() {
            self.metrics.ipc_frame_shed();
            tracing::warn!(
                dir = "to_server",
                kind,
                error = %err,
                "advisory frame exceeded size bounds; shedding"
            );
            return InputSend::Shed;
        }
        let depth = conn.tx.depth();
        if depth >= self.to_server_cap as u64 {
            self.metrics.ipc_frame_shed();
            self.metrics.observe_ipc_to_server_depth(depth);
            tracing::warn!(
                dir = "to_server",
                queue_len = depth,
                cap = self.to_server_cap,
                dropped_total = self.metrics.ipc_frames_shed_total(),
                kind,
                "ipc queue full; shedding advisory frame"
            );
            return InputSend::Shed;
        }
        if conn.tx.send(ToServer::Inbound(advisory)) {
            InputSend::Sent
        } else {
            InputSend::Gone
        }
    }

    fn classify_input(&self, input: GatewayInput) -> InputSend {
        let Some(conn) = self.boundary.current() else {
            return InputSend::Gone;
        };
        self.classify_input_on(&conn, input)
    }

    fn classify_input_on(&self, conn: &BoundaryConn, input: GatewayInput) -> InputSend {
        let depth = conn.tx.depth();
        let exempt = self.is_input_exempt(&input);
        let input_cap = if exempt {
            self.to_server_cap
                .saturating_mul(INPUT_CONTEXT_QUEUE_MULTIPLIER)
        } else {
            self.to_server_cap
        };
        let input_kind = match &input {
            GatewayInput::Cmd { .. } => "cmd",
            GatewayInput::Query { .. } => "query",
            GatewayInput::Invoke { .. } => "invoke",
            GatewayInput::Action(_) => "action",
        };
        if depth >= input_cap as u64 {
            self.metrics.ipc_frame_shed();
            self.metrics.observe_ipc_to_server_depth(depth);
            tracing::warn!(
                dir = "to_server",
                queue_len = depth,
                cap = input_cap,
                input_context = exempt,
                dropped_total = self.metrics.ipc_frames_shed_total(),
                kind = input_kind,
                "ipc queue full; shedding input frame"
            );
            return InputSend::Shed;
        }

        let Some(request) = self.allocate_input_request(input) else {
            tracing::error!("gateway request sequence exhausted; refusing player input");
            return InputSend::Shed;
        };
        let uid = request.uid;
        let admission = locked(&self.input_custody, "input custody").admit(request.clone());
        if admission != InputCustodyAdmission::Admitted {
            self.metrics.ipc_frame_shed();
            if !matches!(admission, InputCustodyAdmission::Full { warn: false }) {
                tracing::warn!(
                    request = %uid,
                    ?admission,
                    conn = request.input.conn(),
                    kind = input_kind,
                    "gateway input custody refused request"
                );
            }
            return InputSend::Shed;
        }

        if conn.tx.send(ToServer::Input(request)) {
            InputSend::Sent
        } else {
            locked(&self.input_custody, "input custody").remove(uid);
            InputSend::Gone
        }
    }
}

impl GatewayLink for SocketGatewayLink {
    fn try_reserve_connection(&self, conn: u64, actor: mush_core::ObjId) -> ConnectionAdmission {
        let Some(boundary) = self.boundary.current() else {
            return ConnectionAdmission::Gone;
        };
        boundary.tx.try_reserve_connection(conn, actor)
    }

    fn cancel_connection_reservation(&self, conn: u64) {
        if let Some(boundary) = self.boundary.current() {
            boundary.tx.cancel_connection_reservation(conn);
        } else {
            locked(&self.lifecycle, "lifecycle custody").cancel_reserved(conn);
        }
    }

    fn to_server(&self, msg: ToServer) -> BoxFuture<'_, bool> {
        // A shed `Cmd`/`Query` or a missing boundary (restart gap / shutdown)
        // resolves `false`, which the bridges map to the WorldGone / busy
        // rejection; only [`InputSend::Sent`] counts as delivered.
        let sent = matches!(self.classify_send(msg), InputSend::Sent);
        Box::pin(async move { sent })
    }

    fn to_server_input(&self, msg: ToServer) -> BoxFuture<'_, InputSend> {
        // The input path wants the precise outcome (Sent / Shed / Gone) so the
        // bridge can pick the right player-facing notice.
        let outcome = self.classify_send(msg);
        Box::pin(async move { outcome })
    }

    fn submit_action(&self, action: GatewayAction) -> BoxFuture<'_, ActionSend> {
        let outcome = match self.classify_input(GatewayInput::Action(Box::new(action))) {
            InputSend::Sent => ActionSend::Accepted,
            InputSend::Shed => ActionSend::Busy,
            InputSend::Gone => ActionSend::Gone,
        };
        Box::pin(async move { outcome })
    }

    fn request(&self, req: ServiceReq) -> BoxFuture<'_, Option<ServiceResp>> {
        // Resolve the CURRENT boundary once; the whole request (park + send +
        // teardown-drain) is scoped to that one connection's table, so a restart
        // that swaps the boundary can never leave a waiter parked in a table the
        // new connection's reader will never drain.
        let Some(conn) = self.boundary.current() else {
            return Box::pin(async move { None });
        };
        let Some(id) = self.allocate_request_id() else {
            tracing::error!("ipc service-request correlation id space exhausted; refusing request");
            return Box::pin(async move { Some(ServiceResp::Unavailable) });
        };
        if let ServiceReq::ReplyBarrier { conn: physical } = req {
            let (pending, changed) = {
                let custody = locked(&self.input_custody, "input custody");
                let pending: Vec<_> = custody
                    .entries
                    .iter()
                    .filter(|(_, held)| held.request.input.conn() == physical)
                    .map(|(uid, _)| *uid)
                    .collect();
                (pending, Arc::clone(&custody.changed))
            };
            return Box::pin(async move {
                loop {
                    let notified = changed.notified();
                    tokio::pin!(notified);
                    notified.as_mut().enable();
                    let held = {
                        let custody = locked(&self.input_custody, "input custody");
                        pending.iter().any(|uid| custody.entries.contains_key(uid))
                    };
                    if !held {
                        break;
                    }
                    notified.await;
                }
                // Legacy release was queued before custody became observable as
                // empty. This fence therefore follows execution admission, not
                // merely the first half of the custody handshake.
                conn.request_with_id(id, req).await
            });
        }
        conn.request_with_id(id, req)
    }

    fn is_restarting(&self) -> bool {
        self.boundary.is_restarting()
    }

    fn server_unreachable(&self) -> bool {
        self.boundary.server_unreachable()
    }

    fn recovery_generation(&self) -> u64 {
        self.boundary.generation.load(Ordering::SeqCst)
    }

    fn wait_for_recovery(&self, generation: u64) -> BoxFuture<'_, bool> {
        Box::pin(async move {
            // A failed world fence may precede EOF. Keep the current reply
            // open while the supervisor observes it, but never wait forever
            // for an unresponsive producer that remains alive.
            tokio::time::timeout(Duration::from_secs(2), async {
                loop {
                    let changed = self.boundary.changed.notified();
                    tokio::pin!(changed);
                    changed.as_mut().enable();
                    if self.recovery_generation() != generation || self.is_restarting() {
                        return;
                    }
                    changed.await;
                }
            })
            .await
            .is_ok()
                || self.recovery_generation() != generation
                || self.is_restarting()
        })
    }
}

/// The socket writer: forward each queued [`ToServer`] to the server. Exits
/// when every sender is dropped (gateway shutting down), a write fails (server
/// gone), or the supervisor fires `close` for a deliberate restart (D1) —
/// dropping `w` on return sends the server EOF, so a still-live server shuts
/// down cleanly and the gateway respawns it.
/// Maximum number of already-queued `ToServer` frames coalesced into one IPC
/// socket `write_all` + `flush` batch.
const IPC_WRITE_BATCH_MAX_FRAMES: usize = 64;
/// Soft byte budget per coalesced IPC write batch before flushing immediately.
const IPC_WRITE_BATCH_MAX_BYTES: usize = 256 * 1024;

async fn gateway_writer(
    mut w: BoxWrite,
    mut rx: mpsc::UnboundedReceiver<ToServer>,
    mut close: oneshot::Receiver<()>,
    depth: Arc<AtomicU64>,
    metrics: Arc<Metrics>,
    write_timeout: Duration,
) {
    let mut scratch = Vec::with_capacity(4096);
    loop {
        let msg = tokio::select! {
            m = rx.recv() => m,
            _ = &mut close => {
                tracing::info!("boundary writer closing (deliberate restart)");
                return;
            }
        };
        let Some(msg) = msg else { return };
        scratch.clear();
        if let Err(e) = mush_ipc::encode_frame_into(&msg, &mut scratch) {
            tracing::warn!(error = %e, "ipc encode to server failed; boundary down");
            return;
        }
        let mut batch_count = 1_u64;
        // Opportunistically coalesce any already-queued frames into the same
        // scratch buffer so bursts pay one syscall, one flush, and one timer.
        while (batch_count as usize) < IPC_WRITE_BATCH_MAX_FRAMES
            && scratch.len() < IPC_WRITE_BATCH_MAX_BYTES
        {
            match rx.try_recv() {
                Ok(next) => {
                    if let Err(e) = mush_ipc::encode_frame_into(&next, &mut scratch) {
                        tracing::warn!(error = %e, "ipc encode to server failed; boundary down");
                        return;
                    }
                    batch_count += 1;
                }
                Err(_) => break,
            }
        }
        // Each flush is bounded by `write_timeout` (M18): a connected-but-not-
        // draining server is wedged, so we count it, warn, and return — dropping
        // `w` EOFs the boundary into the supervisor's relaunch/re-attach heal.
        // Never skip-a-message-and-continue: the socket buffer is full, so the
        // next write blocks too and skipping could drop a must-deliver frame.
        match tokio::time::timeout(write_timeout, mush_ipc::write_bytes(&mut w, &scratch)).await {
            Ok(Ok(())) => {
                // Every frame in the batch left our queue; drop the external
                // depth gauge to track true occupancy for input-shed / high-water.
                depth.fetch_sub(batch_count, Ordering::Relaxed);
            }
            Ok(Err(e)) => {
                tracing::warn!(error = %e, "ipc write to server failed; boundary down");
                return;
            }
            Err(_) => {
                metrics.ipc_write_timeout();
                tracing::warn!(
                    timeout_ms = write_timeout.as_millis() as u64,
                    "ipc write timed out; peer wedged, tearing down boundary"
                );
                return;
            }
        }
        if scratch.capacity() > IPC_WRITE_BATCH_MAX_BYTES * 2 {
            scratch = Vec::with_capacity(4096);
        }
    }
}

/// The socket reader: decode each [`ToGateway`] and route it onto the local
/// session layer. Returns when the server closes the boundary (clean EOF /
/// [`ToGateway::Bye`]) or a protocol fault occurs.
#[allow(clippy::too_many_arguments)] // One boundary and its shared routing/health state.
async fn gateway_reader(
    mut reader: FrameReader<BoxRead>,
    transport: SessionDelivery,
    pending: Arc<Mutex<Pending>>,
    to_server_tx: ToServerTx,
    sessions: Arc<SessionManager>,
    manifest: ManifestCache,
    input_custody: Arc<Mutex<InputCustody>>,
    controls: Arc<controls::GatewayControls>,
    metrics: Arc<Metrics>,
) {
    metrics.set_world_loop_iteration(0);
    loop {
        let msg = match reader.read::<ToGateway>().await {
            Ok(Some(m)) => m,
            Ok(None) => {
                tracing::info!("server closed the boundary (EOF)");
                break;
            }
            Err(e) => {
                tracing::warn!(error = %e, "ipc reader from server ended on error");
                break;
            }
        };
        match msg {
            ToGateway::WorldHealth {
                world_loop_unixtime,
                loop_lag_ms,
                store_ok,
                integrity_ok,
            } => {
                metrics.receive_world_health(
                    world_loop_unixtime,
                    loop_lag_ms,
                    store_ok,
                    integrity_ok,
                );
            }
            ToGateway::Deliver { target, event } => {
                // Same SendTarget → session routing the in-process gateway runs;
                // the world already resolved audience/perception server-side.
                // The transport carries boundary feedback (D5), so it
                // self-polices any overflowed connection here — detaching the
                // slow client and feeding its `ConnDown` (and, on link-dead, a
                // later `SessionGone`) back to the server as inbound — without
                // the world loop ever touching the session layer.
                transport.transmit_one(target, Arc::new(event));
            }
            ToGateway::SetOutputBrackets { conn, brackets } => {
                if let Some(handle) = sessions.conn_handle(mush_session::ConnId(conn)) {
                    handle.set_output_brackets(brackets);
                }
            }
            ToGateway::SetFloodExempt { char, exempt } => {
                transport.set_flood_exempt(char, exempt);
            }
            ToGateway::DiscordControl { char, op } => {
                transport.discord_control(char, op);
            }
            ToGateway::Reply { id, resp } => {
                let waiter = {
                    let mut p = locked(&pending, "pending table");
                    let waiter = p.waiters.remove(&id);
                    if p.waiters.len() < MAX_IN_FLIGHT_SERVICE_REQUESTS {
                        p.capacity_warned = false;
                    }
                    waiter
                };
                if let Some(otx) = waiter {
                    let _ = otx.send(resp);
                } else {
                    tracing::warn!(id, "reply for unknown request id");
                }
            }
            ToGateway::RequestDisposition {
                request,
                disposition,
            } => {
                // Keep removal, release enqueue and disposition output atomic
                // to the reply fence. No await or socket write occurs here.
                let mut custody = locked(&input_custody, "input custody");
                let held = custody.remove(request);
                match (held, disposition) {
                    (Some(_held), GatewayRequestDisposition::LegacyClaimed) => {
                        // Release our exact replay copy BEFORE authorizing
                        // legacy execution. A crash at any point from here may
                        // lose this legacy command, but can never duplicate it.
                        if !to_server_tx.send(ToServer::GatewayReleased { request }) {
                            tracing::warn!(
                                request = %request,
                                "boundary closed after legacy custody release; command may be lost"
                            );
                        }
                    }
                    (Some(held), GatewayRequestDisposition::Rejected { retryable }) => {
                        let text = if retryable {
                            "GAME: The server is busy; please retry that input."
                        } else {
                            "GAME: That input was rejected by the server."
                        };
                        let _ = sessions.send_to_conn(
                            mush_session::ConnId(held.input.conn()),
                            Arc::new(OutputEvent::Sys(RichText::tag("error", text))),
                        );
                    }
                    (Some(held), GatewayRequestDisposition::Busy) => {
                        let _ = sessions.send_to_conn(
                            mush_session::ConnId(held.input.conn()),
                            Arc::new(OutputEvent::Sys(RichText::tag(
                                "error",
                                "GAME: The server is busy; please retry that input.",
                            ))),
                        );
                    }
                    (Some(_), GatewayRequestDisposition::EphemeralFinished) => {}
                    (Some(held), GatewayRequestDisposition::Owned { status, .. }) => {
                        let _ = sessions.send_to_conn(
                            mush_session::ConnId(held.input.conn()),
                            Arc::new(OutputEvent::Sys(RichText::tag(
                                "system",
                                format!("Action accepted. Transaction: {status}"),
                            ))),
                        );
                    }
                    (_, GatewayRequestDisposition::Finished { recipient, receipt }) => {
                        match receipt.view() {
                            Ok(view) => transport.transmit(vec![(
                                mush_ipc::SendTarget::Char(u64::from(recipient.0)),
                                Arc::new(OutputEvent::View(view)),
                            )]),
                            Err(error) => tracing::error!(
                                %recipient,
                                error = %error,
                                "projected action receipt frame is invalid"
                            ),
                        }
                    }
                    (None, disposition) => {
                        // A terminal update may legitimately follow `Owned`,
                        // and a resent disposition may cross a reconnect. Both
                        // are idempotent once gateway custody is already gone.
                        tracing::debug!(
                            request = %request,
                            ?disposition,
                            "request disposition arrived after gateway custody was released"
                        );
                    }
                }
                custody.changed.notify_waiters();
            }
            ToGateway::CloseSession { char, cause } => {
                close_char_sessions(&sessions, &to_server_tx, char, cause);
            }
            ToGateway::Detach { conn, cause } => {
                detach_one_conn(&sessions, &to_server_tx, conn, cause);
            }
            ToGateway::CloseWebSessions {
                chars,
                notice,
                cause,
            } => {
                close_web_sessions(&sessions, &to_server_tx, chars, notice.as_ref(), cause);
            }
            ToGateway::RevokeWebToken { token_hash } => {
                revoke_web_token_conns(
                    &sessions,
                    &to_server_tx,
                    &input_custody,
                    &controls,
                    &token_hash,
                );
            }
            ToGateway::WorldMetricsSnapshot(snap) => {
                let s = *snap;
                metrics.apply_server_metrics(mush_config::metrics::ServerMetricsMirror {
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
                    market_settle: mush_config::metrics::MarketSettleSample {
                        buckets: s.market_settle_buckets,
                        count: s.market_settle_count,
                        sum_ms: s.market_settle_sum_ms,
                        last_ms: s.market_settle_last_ms,
                        max_ms: s.market_settle_max_ms,
                    },
                    ledger_archive_chunks: s.ledger_archive_chunks,
                    ledger_archive_purged_chunks: s.ledger_archive_purged_chunks,
                    ledger_resident_bytes: s.ledger_resident_bytes,
                    ledger_archive_last_pass_unix: s.ledger_archive_last_pass_unix,
                    ledger_archive_last_pass_ok: s.ledger_archive_last_pass_ok,
                    ipc_to_gw_overflow_total: s.ipc_to_gw_overflow_total,
                    ipc_reannounce_protocol_violations_total: s
                        .ipc_reannounce_protocol_violations_total,
                    ipc_retained_claims_reaped_total: s.ipc_retained_claims_reaped_total,
                    coordinator_preflight_deferred_total: s.coordinator_preflight_deferred_total,
                    ipc_queue_high_water_to_gw: s.ipc_queue_high_water_to_gw,
                    ipc_links: s.ipc_links,
                    ipc_links_total: s.ipc_links_total,
                    ipc_duplicate_conn_ids_total: s.ipc_duplicate_conn_ids_total,
                    ipc_link_detached_conns_total: s.ipc_link_detached_conns_total,
                    commit_pending_barrier_refused_total: s.commit_pending_barrier_refused_total,
                    commit_pending_reattach_coalesced_total: s
                        .commit_pending_reattach_coalesced_total,
                    commit_pending_reattach_rejected_total: s
                        .commit_pending_reattach_rejected_total,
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
                        .map(|f| mush_config::metrics::LlmFeatureStat {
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
                    llm_today: mush_config::metrics::LlmTodaySpend {
                        input_tokens: s.llm_today_input_tokens,
                        output_tokens: s.llm_today_output_tokens,
                        cost_usd: s.llm_today_cost_usd,
                    },
                });
            }
            ToGateway::Hello {
                proto,
                min_proto,
                server,
                features,
                panels,
            } => {
                // A steady-state Hello (a freshly (re)started server re-greets
                // over its new boundary): refresh the shared manifest cache so
                // every subsequent web `hello`, `PanelSubscribe`, and `Sheet`
                // query reads the current server's features and panels.
                tracing::info!(
                    proto,
                    min_proto,
                    server,
                    "late Hello (already handshaked); refreshing manifest"
                );
                *locked(&manifest, "manifest cache") = HelloManifest { features, panels };
            }
            ToGateway::Bye => {
                tracing::info!("server said Bye; closing boundary");
                break;
            }
        }
    }
    metrics.set_world_loop_iteration(0);
    // Boundary gone (EOF / error / Bye): fail every in-flight service request
    // fast instead of leaving its bridge task parked on `orx.await` forever
    // (F3). Raise `down` and drop every parked sender under the lock — dropping
    // a `oneshot::Sender` resolves the awaiting `orx` to `Err` → `None`, which
    // the bridges map to the WorldGone rejection, exactly as the in-process
    // path resolves when the world task drops its reply oneshot. The `down`
    // flag then makes any request that races in after this drain fail fast too
    // (it never parks), so no request can hang across a mid-request teardown.
    let dropped = {
        let mut p = locked(&pending, "pending table");
        p.down = true;
        p.capacity_warned = false;
        p.waiters.drain().count()
    };
    if dropped > 0 {
        tracing::warn!(dropped, "boundary down; failed in-flight service requests");
    }
}

/// Map a [`DetachCause`] to the [`DisconnectKind`] the engine announces.
fn cause_to_kind(cause: DetachCause) -> DisconnectKind {
    match cause {
        DetachCause::Booted => DisconnectKind::Boot,
        DetachCause::SlowClient => DisconnectKind::Lost,
    }
}

/// Resolve `char` to its session and close it (the gateway side of `@boot` in
/// split mode), reporting each connection it closed back to the server as a
/// `ConnDown`. Dropping the returned handles closes the transports.
///
/// The server has already ended the boot in the world from its own record
/// (`run_local_staff_ops`), so these reports settle the books and decide
/// nothing there: the link registry releases each connection, and this
/// gateway's lifecycle custody releases its slot.
///
/// A booted session may have no live connection left: the player was
/// link-dead already, or the transport ended itself on the boot's Disconnect
/// and detached as `Lost` before this frame was read (docs/flaky-tests.md row
/// 24). Closing it drops the session its link-dead reaper was armed for, so
/// the `SessionGone` that reaper owed is said here. Without it the actor's
/// expiry slot in the lifecycle custody is held until they log in again, and
/// the server's link keeps a `SessionGone` debt it pays only when the link
/// ends.
///
/// One order is not settled by it: a transport that has detached and not yet
/// queued its `ConnDown(Lost)` (two statements of another task, in
/// `GameBridge::disconnect_with`) queues it behind this `SessionGone`, and
/// the slot that frame opens then waits for the actor's next login as it did
/// before. Only this gateway's slot count is touched by that; the world is
/// not, which is why the server does not wait for these frames.
fn close_char_sessions(
    sessions: &Arc<SessionManager>,
    to_server_tx: &ToServerTx,
    char: u64,
    cause: DetachCause,
) {
    let actor = char_key_obj(CharKey(char));
    let Some(sess) = sessions.session_of_char(CharKey(char)) else {
        return;
    };
    match cause {
        DetachCause::Booted => {
            let handles = sessions.close_session(sess);
            if handles.is_empty() {
                let _ = to_server_tx.send(ToServer::Inbound(WireInbound::SessionGone { actor }));
            }
            for handle in handles {
                let _ = to_server_tx.send(ToServer::Inbound(WireInbound::ConnDown {
                    conn: handle.id.0,
                    actor,
                    reason: DisconnectKind::Boot,
                }));
                // `handle` drops here → its output sender closes → the
                // transport pump closes the socket once its queue drains.
            }
        }
        DetachCause::SlowClient => {
            // Slow-client teardown is unclean. Preserve the session and its
            // resume ring after the final connection is removed, then reap it
            // through the normal grace-window path.
            for handle in sessions.conns_of_session(sess) {
                detach_one_conn(sessions, to_server_tx, handle.id.0, cause);
            }
        }
    }
}

/// Detach one specific connection (`@newpassword`/slow-client in split mode),
/// reporting its `ConnDown` back to the server.
fn detach_one_conn(
    sessions: &Arc<SessionManager>,
    to_server_tx: &ToServerTx,
    conn: u64,
    cause: DetachCause,
) {
    let conn_id = mush_session::ConnId(conn);
    let actor = sessions
        .session_of_conn(conn_id)
        .and_then(|s| sessions.character_of(s))
        .map(char_key_obj);
    let detach_reason = match cause {
        DetachCause::Booted => DetachReason::Booted,
        DetachCause::SlowClient => DetachReason::SlowClient,
    };
    let Some(outcome) = sessions.detach(conn_id, detach_reason) else {
        return;
    };
    if let Some(actor) = actor {
        let _ = to_server_tx.send(ToServer::Inbound(WireInbound::ConnDown {
            conn,
            actor,
            reason: cause_to_kind(cause),
        }));
        if let DetachOutcome::Linkdead { grace } = outcome {
            let reaper_sessions = Arc::clone(sessions);
            let reaper_boundary = to_server_tx.clone();
            crate::delivery::spawn_linkdead_reaper(reaper_sessions, grace, move |expired_actor| {
                let boundary = reaper_boundary.clone();
                async move {
                    let _ = boundary.send(ToServer::Inbound(WireInbound::SessionGone {
                        actor: expired_actor,
                    }));
                    std::ops::ControlFlow::Continue(())
                }
            });
        }
    }
}

/// Account/char-addressed logout-everywhere (`@newpassword` in split mode):
/// close every **structured** (web/token) connection of `chars`, delivering
/// `notice` to each just before it drops, and report each resulting `ConnDown`
/// back to the server as inbound. SSH connections (session-authenticated) are
/// left untouched. Resolves the whole thing locally on the gateway's own
/// `SessionManager`, so the server never needs a reverse session query (D4).
fn close_web_sessions(
    sessions: &Arc<SessionManager>,
    to_server_tx: &ToServerTx,
    chars: Vec<u64>,
    notice: Option<&mush_proto::OutputEvent>,
    cause: DetachCause,
) {
    for char in chars {
        let Some(sess) = sessions.session_of_char(CharKey(char)) else {
            continue;
        };
        for handle in sessions.conns_of_session(sess) {
            if !handle.is_structured() {
                continue;
            }
            let conn = handle.id;
            if let Some(ev) = notice {
                let _ = sessions.send_to_conn(conn, Arc::new(ev.clone()));
            }
            // Dropping the handle (inside `detach_one_conn`) closes its
            // transport once the notice drains. Although the only current
            // producer uses `Booted`, keep the wire cause authoritative here.
            detach_one_conn(sessions, to_server_tx, conn.0, cause);
        }
    }
}

/// Cross-generation single-token logout (`ToGateway::RevokeWebToken`,
/// EXT-P1-3): record the token hash as revoked on this gateway's web bridge
/// (fencing any in-flight attach/resume) and boot every live web connection
/// authenticated by that exact token hash, leaving other tokens and SSH
/// connections untouched.
fn revoke_web_token_conns(
    sessions: &Arc<SessionManager>,
    to_server_tx: &ToServerTx,
    input_custody: &Arc<Mutex<InputCustody>>,
    controls: &controls::GatewayControls,
    token_hash: &str,
) {
    let doomed = controls.revoke_web_token(token_hash);
    if doomed.is_empty() {
        return;
    }
    let notice = Arc::new(OutputEvent::Disconnect {
        reason: RichText::tag("system", "You have logged out."),
    });
    for conn in doomed {
        tracing::info!(conn, "cross-generation logout boots live web connection");
        locked(input_custody, "input custody").remove_conn(conn);
        let _ = sessions.send_to_conn(mush_session::ConnId(conn), Arc::clone(&notice));
        detach_one_conn(sessions, to_server_tx, conn, DetachCause::Booted);
        controls.forget_web_conn(conn);
    }
}

/// Connect to the server's IPC endpoint, retrying until it binds or the
/// deadline passes (the server unit may still be starting, or be down). A
/// deadline is [`BoundaryFailure::Unreachable`]: the keeper paces it
/// differently from a server that answered and then failed.
async fn connect_with_retry(
    endpoint: &IpcEndpoint,
    timeout: Duration,
) -> Result<(BoxRead, BoxWrite), BoundaryFailure> {
    let deadline = tokio::time::Instant::now() + timeout;
    loop {
        // One dial is held to the attempt's deadline too: a connect that
        // stalls must not hold the attempt past its budget (doc 51 FL.7).
        let dial = match tokio::time::timeout_at(deadline, mush_ipc::connect(endpoint)).await {
            Ok(dial) => dial,
            Err(_) => Err(std::io::Error::new(
                std::io::ErrorKind::TimedOut,
                "the dial did not complete inside the attempt's budget",
            )),
        };
        match dial {
            Ok(pair) => return Ok(pair),
            Err(e) => {
                if tokio::time::Instant::now() >= deadline {
                    return Err(BoundaryFailure::Unreachable(format!(
                        "cannot connect to server at {}: {e}",
                        endpoint.describe()
                    )));
                }
                tokio::time::sleep(Duration::from_millis(50)).await;
            }
        }
    }
}

/// One live, wired-up server boundary the keeper is serving over.
struct WiredBoundary {
    /// The swappable unit installed into the `BoundaryHandle`.
    conn: Arc<BoundaryConn>,
    /// The reader task; resolves when the boundary drops (server EOF / error /
    /// Bye) — the keeper's cue to enter the gap (D1a).
    down: JoinHandle<()>,
    /// Fire to close the boundary writer: at the gateway's own stop, and to
    /// abandon an attempt whose resync failed. The server sees EOF and
    /// detaches this gateway's connections (doc 33 GG.2); the world runs on.
    close: oneshot::Sender<()>,
    /// The writer task: awaited (bounded) after `close` fires and before the
    /// next dial, so the old socket's FIN is on the wire before the new SYN
    /// (doc 33 §4.3: the server must see this link end before it sees the
    /// next one re-announce the same connections).
    writer: JoinHandle<()>,
}

/// The M18 IPC-bounding knobs + shared metrics threaded into every (re)wired
/// boundary: the input-shed cap, the high-water warn threshold, the per-frame
/// write timeout, and the registry the shed/timeout/high-water counters land in.
/// Cloned per (re)connect; the registry `Arc` is shared with the SSH/web bridges
/// so `/metrics` + `/healthz` + `@stats` all reflect the same numbers.
#[derive(Clone)]
struct BoundaryTuning {
    metrics: Arc<Metrics>,
    to_server_cap: usize,
    high_water_pct: u8,
    write_timeout: Duration,
}

/// The restart-surviving context every (re)connect needs: the shared Hello
/// manifest cache and the [`BoundaryTuning`]. Threaded through the keeper so
/// each reconnect wires its fresh boundary the same way.
#[derive(Clone)]
struct BoundaryEnv {
    manifest: ManifestCache,
    tuning: BoundaryTuning,
    /// One custody ledger for the gateway process, reused by each reconnected
    /// server boundary.
    lifecycle: Arc<Mutex<LifecycleCustody>>,
    /// Replay custody is gateway-process state and therefore crosses every
    /// server boundary replacement unchanged.
    input_custody: Arc<Mutex<InputCustody>>,
    /// Gateway-side control hooks (the Discord bridge, programme D3): process
    /// state, shared by every boundary the process wires.
    controls: Arc<controls::GatewayControls>,
}

/// The fixed marker an operator greps the gateway log for when the server's
/// protocol window does not contain this gateway's [`IPC_VERSION`] (doc 33
/// §4.1). Since cut GG.0 the text lives in `mush-ipc`, because both halves log
/// it; it stays re-exported here because the proof in
/// `tests/split_halves/server_panic_relaunch.rs` quotes it. Do not reword it.
pub use mush_ipc::IPC_VERSION_SKEW_MARKER;

/// The fixed marker an operator (or an alert rule) greps the gateway log for
/// when the keeper has stopped expecting the server back on its own (doc 33
/// GG.1): the boundary has been in its gap past the server unit's start-limit
/// bound, so systemd has given up restarting it. Stable text, quoted by the
/// proof in `tests/split_halves/server_unit.rs`; do not reword it.
pub const SERVER_UNREACHABLE_MARKER: &str = "SERVER-UNREACHABLE";

/// Why an attempt to wire a server boundary failed.
///
/// The keeper paces the three arms differently, which is the point of the
/// type. A server that is simply not there costs no extra pause: the attempt
/// itself polled for its whole budget, and the next one follows at once. A
/// server that answered and then failed — handshake, resync barrier — is
/// backed off, so a broken build is not hammered. An [`IPC_VERSION`] mismatch
/// is evidence only that an operator deployed mismatched binaries (WS22-S16):
/// backed off on its own streak and told to the players once per streak,
/// never counted as the server being down.
#[derive(Debug)]
enum BoundaryFailure {
    /// Nothing answered at the endpoint inside the attempt's budget: the
    /// server unit is down, restarting, or not yet bound.
    Unreachable(String),
    /// The server answered but the boundary could not be established:
    /// handshake, or the post-reconnect resync barrier.
    Failed(String),
    /// The server half completed its Hello but the window it serves does not
    /// contain this gateway's [`IPC_VERSION`] (doc 33 §4.1). An operator
    /// error, not an outage.
    VersionSkew { server_window: ProtoWindow },
}

impl From<String> for BoundaryFailure {
    fn from(e: String) -> BoundaryFailure {
        BoundaryFailure::Failed(e)
    }
}

impl std::fmt::Display for BoundaryFailure {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        match self {
            BoundaryFailure::Unreachable(e) | BoundaryFailure::Failed(e) => f.write_str(e),
            BoundaryFailure::VersionSkew { server_window } => write!(
                f,
                "{IPC_VERSION_SKEW_MARKER}: server serves ipc {server_window}, \
                 gateway speaks v{IPC_VERSION}"
            ),
        }
    }
}

/// Connect to the server endpoint, run the handshake — read
/// the server's [`ToGateway::Hello`], check that the window it serves contains
/// this gateway's [`IPC_VERSION`] (doc 33 §4.1), answer with the gateway's own
/// [`ToServer::Hello`] as the link's first frame — and wire up the boundary:
/// a fresh `ToServer` channel + reply table, a writer task, and a reader task
/// routing `ToGateway` onto the gateway's stable [`SessionManager`]. Returns the
/// swappable unit plus the reader's completion handle (the boundary-down
/// signal) and the deliberate-close trigger.
async fn connect_and_wire(
    endpoint: &IpcEndpoint,
    sessions: &Arc<SessionManager>,
    connect_timeout: Duration,
    env: &BoundaryEnv,
) -> Result<WiredBoundary, BoundaryFailure> {
    let manifest = &env.manifest;
    // The whole handshake, dial and both Hellos, is held to the attempt's one
    // budget (doc 51 unit FL.7). A peer that accepts and never greets (a
    // server half stopping, or one whose handshake is wedged) used to hold
    // the attempt for ever, and the keeper with it: the held players sat in
    // the gap after the next server had bound. Expiry is `Unreachable`, as a
    // server that is not there, so the next attempt follows at once. Nothing
    // is spawned until the handshake is done, so dropping the attempt here
    // drops its socket and nothing else.
    let deadline = tokio::time::Instant::now() + connect_timeout;
    let (reader_half, mut writer_half) = connect_with_retry(endpoint, connect_timeout).await?;
    let unanswered = || {
        BoundaryFailure::Unreachable(format!(
            "the server at {} accepted but did not complete the handshake within {} ms",
            endpoint.describe(),
            connect_timeout.as_millis()
        ))
    };

    // Handshake: the server greets with Hello before anything else. Capture its
    // panel manifest into the shared cache so `serve` can build the web client's
    // WebConfig (and a restart's fresh Hello refreshes it here again).
    let mut reader = FrameReader::new(reader_half);
    let hello = tokio::time::timeout_at(deadline, reader.read::<ToGateway>())
        .await
        .map_err(|_| unanswered())?;
    match hello.map_err(|e| format!("reading Hello: {e}"))? {
        Some(ToGateway::Hello {
            proto,
            min_proto,
            server,
            features,
            panels,
        }) => {
            // Doc 33 §4.1: the server serves `[min_proto, proto]` and this
            // gateway speaks exactly IPC_VERSION, which must lie inside. A
            // server from before the window (12) announces no `min_proto`,
            // which reads as "12 only".
            let server_window = ProtoWindow::announced(proto, min_proto);
            if !server_window.contains(IPC_VERSION) {
                // Its own arm: the two halves were deployed out of step, which
                // no amount of respawning fixes and which the crash-loop guard
                // must therefore not spend its budget on (WS22-S16).
                return Err(BoundaryFailure::VersionSkew { server_window });
            }
            *locked(manifest, "manifest cache") = HelloManifest { features, panels };
            tracing::info!(proto, min_proto, server, "handshake ok");
        }
        Some(other) => return Err(format!("expected Hello, got {other:?}").into()),
        None => return Err("server closed the boundary before Hello".to_string().into()),
    }
    // The gateway's own Hello is the link's first frame (version 13): written
    // on the raw half before the writer task owns it, so nothing precedes it,
    // and only after the window check, so a server this gateway refuses never
    // receives a frame it may not decode.
    tokio::time::timeout_at(
        deadline,
        mush_ipc::write_frame(
            &mut writer_half,
            &ToServer::Hello {
                proto: IPC_VERSION,
                min_proto: IPC_MIN_PROTO,
            },
        ),
    )
    .await
    .map_err(|_| unanswered())?
    .map_err(|e| format!("sending Hello: {e}"))?;

    let (raw_tx, to_server_rx) = mpsc::unbounded_channel::<ToServer>();
    // The shared external depth gauge for this boundary (M18): every producer
    // bumps it on enqueue; the writer decrements it after each successful write,
    // so it tracks TRUE queue occupancy for the input-shed + high-water gauge.
    let depth = Arc::new(AtomicU64::new(0));
    let to_server_tx = ToServerTx::new(
        raw_tx,
        Arc::clone(&depth),
        Arc::clone(&env.tuning.metrics),
        env.tuning.to_server_cap,
        env.tuning.high_water_pct,
        Arc::clone(&env.lifecycle),
    );
    let pending = SocketGatewayLink::pending_table();
    let conn = Arc::new(BoundaryConn {
        tx: to_server_tx.clone(),
        pending: Arc::clone(&pending),
    });
    // D5: the reader's delivery transport self-polices slow clients and reaps
    // link-dead sessions, feeding the resulting `ConnDown`/`SessionGone` back to
    // THIS server over its own writer inbox.
    let transport = SessionDelivery::new(Arc::clone(sessions), to_server_tx.clone())
        .with_controls(Arc::clone(&env.controls));
    let (close_tx, close_rx) = oneshot::channel();
    let writer = tokio::spawn(gateway_writer(
        writer_half,
        to_server_rx,
        close_rx,
        depth,
        Arc::clone(&env.tuning.metrics),
        env.tuning.write_timeout,
    ));
    let down = tokio::spawn(gateway_reader(
        reader,
        transport,
        pending,
        to_server_tx,
        Arc::clone(sessions),
        Arc::clone(manifest),
        Arc::clone(&env.input_custody),
        Arc::clone(&env.controls),
        Arc::clone(&env.tuning.metrics),
    ));
    Ok(WiredBoundary {
        conn,
        down,
        close: close_tx,
        writer,
    })
}

/// Build the gateway's full snapshot of held ONLINE attachments to replay to a
/// freshly (re)started server (D2). One [`AttachRec`] per live connection of
/// every non-linkdead session — a multi-connected session contributes one rec
/// per connection so the server rebuilds `live_conns` exactly. Linkdead sessions
/// (no live connection) are skipped: the server has no connection to render to,
/// and the linkdead grace timer is gateway-resident and keeps ticking.
fn build_attach_recs(sessions: &SessionManager) -> Vec<AttachRec> {
    let mut recs = Vec::new();
    for meta in sessions.who() {
        if meta.linkdead || meta.conns == 0 {
            continue;
        }
        let actor = char_key_obj(meta.character);
        for handle in sessions.conns_of_session(meta.sess) {
            recs.push(AttachRec {
                output_brackets: handle.output_brackets(),
                conn: handle.id.0,
                actor,
                account: Some(meta.account.clone()),
                // The gateway's SessionManager keys by CharKey, not name; the
                // server resolves the real name from the reloaded world for its
                // logs. Carry the account for the gateway's own trace only.
                char_name: String::new(),
                caps_structured: handle.caps().structured,
            });
        }
    }
    recs
}

/// The gap-start notice broadcast to every connected player when the server link
/// drops (D3): a clear "restarting, hold on" system line. Input is refused for
/// the duration of the gap (the WorldGone reject path), not dropped.
fn restarting_notice() -> OutputEvent {
    OutputEvent::Sys(RichText::tag(
        "system",
        "GAME: The server is restarting; hold on — you will not be disconnected.",
    ))
}

/// The resync notice broadcast only after the fresh server has accepted the
/// full attachment snapshot and crossed an exact world-loop barrier (D2/D3).
/// A player's fresh room render is produced by that replay and may arrive just
/// before this line; once this line arrives, gameplay input is commit-ready.
fn reconnected_notice() -> OutputEvent {
    OutputEvent::Sys(RichText::tag(
        "system",
        "GAME: Reconnected. Resuming where you left off.",
    ))
}

/// The give-up notice (doc 33 GG.1): the boundary has been in its gap longer
/// than the server unit's start-limit bound, so systemd has stopped restarting
/// the server and nothing brings it back until staff act. It replaces the
/// "restarting; hold on" line in the same voice. The keeper keeps dialing, so
/// the heal still asks nothing of the player.
fn server_unreachable_notice() -> OutputEvent {
    OutputEvent::Sys(RichText::tag(
        "error",
        "GAME: The server is down and staff have been paged. You stay connected; play \
         resumes by itself when it is back.",
    ))
}

/// The gap notice when the server half that answered speaks a different
/// [`IPC_VERSION`] (WS22-S16). Not a give-up: the keeper keeps retrying, so
/// the wording names the operator action and promises the session survives
/// it. Broadcast once per skew streak, not once per retry.
fn version_skew_notice() -> OutputEvent {
    OutputEvent::Sys(RichText::tag(
        "error",
        "GAME: The server and gateway halves are built at different protocol versions, so \
         the restart cannot complete. An operator must redeploy the matching server build; \
         you stay connected and play resumes by itself when they do.",
    ))
}

/// Broadcast one system line to every connected session.
fn broadcast(sessions: &SessionManager, event: OutputEvent) {
    let _ = sessions.broadcast_all(Arc::new(event));
}

/// Base pause after a failed attempt to wire a server that ANSWERED (a
/// handshake or resync that failed; doubles up to the cap). A server that is
/// simply down costs no pause: the attempt itself polls for its whole budget.
const BACKOFF_BASE: Duration = Duration::from_millis(200);
/// Cap on that pause.
const BACKOFF_CAP: Duration = Duration::from_secs(5);
/// Connect/handshake budget for the FIRST dial, at boot (doc 33 GG.1). Under
/// the units the server is bound before the gateway starts (`After=` the
/// server unit, which is `Type=notify`), and a test harness awaits its
/// server's bind, so a server that does not answer here is a boot INTO THE
/// GAP — the listeners bind, the notice is served, the keeper heals — and
/// not a boot that fails. Long enough that a slow Hello under a loaded test
/// box is still the first path.
const INITIAL_CONNECT_TIMEOUT: Duration = Duration::from_secs(10);
/// Connect/handshake budget for ONE attempt in the keeper. An attempt that
/// expires is followed by the next, so this bounds how long a wedged
/// handshake can hold one attempt, not how long the gateway waits.
const RECONNECT_TIMEOUT: Duration = Duration::from_secs(10);
/// Maximum time a fresh Hello-speaking server gets to consume the attachment
/// snapshot and cross the world-loop readiness barrier. An alive socket with a
/// wedged world must not strand every held player in the restart gap forever;
/// expiry closes this attempt so boundary teardown drains the parked waiter and
/// the keeper can retry.
const RESYNC_TIMEOUT: Duration = Duration::from_secs(10);
/// How long the boundary may stay in one gap before the keeper stops
/// expecting the server back on its own (doc 33 Q-33-5). The server unit's
/// start limit is five starts in sixty seconds, so a gap past a minute means
/// systemd has given up and an operator is needed: the give-up notice
/// replaces the "restarting" line, `/healthz` reports `server_ok: false`, the
/// marker is logged. The dialing itself never stops.
const SERVER_UNREACHABLE_AFTER: Duration = Duration::from_secs(60);
/// How long a stopping gateway waits for a closed boundary's reader to end.
const KEEPER_STOP_WAIT: Duration = Duration::from_secs(2);
/// **The longest the keeper takes to heal a gap once a server is bound and
/// answering**, on an unloaded box (doc 51 unit FL.7): the old link's writer
/// awaited (`KEEPER_STOP_WAIT`), at most one paced pause after an attempt
/// that failed (`BACKOFF_CAP`), one dial and handshake
/// (`RECONNECT_TIMEOUT`), and the resync to its barrier
/// (`RESYNC_TIMEOUT`). An attempt against a server that is not up yet
/// polls for its whole budget, so the bind ends it rather than waiting it out.
///
/// It is the schedule's figure, not a promise about a loaded box. A story's
/// wait for `Reconnected` after its server half has bound is this under the
/// story kit's load factor, so the limit moves when the schedule does.
pub const HEAL_WITHIN: Duration = KEEPER_STOP_WAIT
    .saturating_add(BACKOFF_CAP)
    .saturating_add(RECONNECT_TIMEOUT)
    .saturating_add(RESYNC_TIMEOUT);
/// Correlation id reserved for the keeper's private resync barrier. The
/// ordinary monotonic allocator can advance TO `u64::MAX`, but then refuses its
/// next allocation, so it never returns this value as a live request id.
const RESYNC_BARRIER_REQUEST_ID: u64 = u64::MAX;

/// The pause before the next attempt after `streak` consecutive failures of
/// the same kind: [`BACKOFF_BASE`] doubling to [`BACKOFF_CAP`].
fn backoff(streak: u32) -> Duration {
    let shift = streak.saturating_sub(1).min(5);
    BACKOFF_BASE.saturating_mul(1u32 << shift).min(BACKOFF_CAP)
}

/// Stop expecting the server back on its own (doc 33 GG.1). Called once per
/// gap, by the keeper, when the gap has outlasted the give-up bound: raise the
/// handle's flag (the input path's wording), raise the gauge (`/healthz`
/// `server_ok`, `/metrics`), log the marker, tell the players. Nothing here
/// stops the dialing; [`BoundaryHandle::connect`] and the keeper undo all of
/// it when a server answers.
fn give_up(
    boundary: &BoundaryHandle,
    sessions: &SessionManager,
    metrics: &Metrics,
    down_for: Duration,
) {
    boundary.give_up();
    metrics.set_server_unreachable(true);
    tracing::error!(
        marker = SERVER_UNREACHABLE_MARKER,
        down_for_s = down_for.as_secs(),
        "the server has been unreachable past its unit's start-limit bound, so systemd has \
         stopped restarting it. Every held session stays connected and input-refused; the \
         gateway keeps dialing and the next server to answer heals the gap. Check \
         `systemctl status <inst>mush-server` and start it"
    );
    broadcast(sessions, server_unreachable_notice());
}

/// Replay the gateway-owned attachment roster onto a fresh server and wait for
/// an exact world-loop barrier before the connection becomes player-visible.
///
/// Both frames use the same FIFO boundary: `ReAnnounce` is therefore accepted
/// by the world before `Barrier`, and a barrier held by CommitPending resolves
/// only after the exact persistence receipt and the coalesced roster have been
/// applied. Until this returns, the public `BoundaryHandle` remains in its
/// restart gap, so no gameplay input can race tentative startup state.
async fn resync_boundary(
    conn: &Arc<BoundaryConn>,
    sessions: &SessionManager,
    input_custody: &Arc<Mutex<InputCustody>>,
) -> Result<usize, String> {
    let recs = build_attach_recs(sessions);
    let count = recs.len();
    if count > MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS {
        return Err(format!(
            "held roster has {count} records; protocol cap is {MAX_IN_FLIGHT_LIFECYCLE_OBLIGATIONS}"
        ));
    }
    // Send even an empty snapshot: this is the explicit full-roster replay for
    // the new server lifetime, not an optional stream of attachment deltas.
    if !conn.tx.send(ToServer::ReAnnounce(recs)) {
        return Err("fresh boundary closed while enqueueing ReAnnounce".to_string());
    }
    // A bare connection (doc 44 unit MW.24) is in no session, so the roster
    // above cannot name it, and it must not: a re-attach is presence. It is
    // announced again as what it is, behind the roster and ahead of the
    // barrier, so the fresh server has its binding before the custody replay
    // below hands it the invoke that was in flight, and an exec caught by a
    // server restart completes as it did when it was an ordinary connection.
    for (bare, character) in sessions.bare_conns() {
        if !conn.tx.send(ToServer::Inbound(WireInbound::BareUp {
            conn: bare.0,
            actor: char_key_obj(character),
        })) {
            return Err("fresh boundary closed while re-announcing a bare connection".to_string());
        }
    }

    match tokio::time::timeout(
        RESYNC_TIMEOUT,
        conn.request_with_id(RESYNC_BARRIER_REQUEST_ID, ServiceReq::Barrier),
    )
    .await
    {
        Ok(Some(ServiceResp::Barrier)) => {
            // The public boundary remains in Gap while this snapshot is
            // enqueued. Existing requests therefore replay after the complete
            // attachment roster, and newly accepted input cannot overtake it.
            let replay = locked(input_custody, "input custody").snapshot();
            for request in &replay {
                if !conn.tx.send(ToServer::Input(request.clone())) {
                    return Err(format!(
                        "fresh boundary closed while replaying request {}",
                        request.uid
                    ));
                }
            }
            tracing::info!(requests = replay.len(), "replayed gateway input custody");
            Ok(count)
        }
        Ok(Some(other)) => Err(format!(
            "fresh server refused the post-ReAnnounce barrier with {other:?}"
        )),
        Ok(None) => Err("fresh boundary closed before the post-ReAnnounce barrier".to_string()),
        Err(_) => Err(format!(
            "fresh server did not cross the post-ReAnnounce barrier within {} ms",
            RESYNC_TIMEOUT.as_millis()
        )),
    }
}

/// The boundary keeper (doc 33 GG.1; D2/D3 unchanged): serve over the current
/// boundary until it drops — the server exited, crashed, or was restarted by
/// its unit — then enter the gap (refuse input, tell players), dial the
/// server until it answers, re-attach the held sessions, and resume. Nothing
/// here starts, stops or respawns the server: that is systemd's job, and a
/// server that stays away is a gap that lasts, never a reason to give up on
/// the connections.
///
/// Three things pace the dialing. A server that is DOWN costs nothing but the
/// attempt itself, which polls for its whole budget. A server that answers
/// but will not wire — a handshake or resync that fails — is paced by a
/// growing backoff, so a broken build is not hammered. A server that answers
/// with the wrong protocol window is paced the same way on its own streak and
/// told to the players once per streak (WS22-S16).
///
/// Past `give_up_after` in one gap the keeper stops expecting the server back
/// on its own ([`give_up`]): the players' line changes to the give-up notice,
/// `/healthz` reports `server_ok: false`, the marker is logged — once per gap.
/// The dialing does not change, and the next server to answer clears all of
/// it. A version-skewed server is reachable, so a skew streak never gives up.
///
/// `stop` is the gateway's own shutdown: the keeper closes the boundary so the
/// server sees EOF, detaches this gateway's connections and runs on (doc 33
/// GG.2), and returns. `first_wired` is `None` for a boot into the gap.
///
/// Before every redial the old boundary's writer is awaited (bounded by
/// [`KEEPER_STOP_WAIT`]) so its socket's FIN is on the wire before the new
/// SYN: the server must see the old link end before the new link re-announces
/// the same connections, or it reads them as a duplicate across two live links
/// (doc 33 §4.3).
#[allow(clippy::too_many_arguments)]
async fn keep_boundary(
    endpoint: IpcEndpoint,
    boundary: BoundaryHandle,
    sessions: Arc<SessionManager>,
    mut stop: oneshot::Receiver<()>,
    first_wired: Option<WiredBoundary>,
    env: BoundaryEnv,
    siteban_mirror: SitebanMirror,
    give_up_after: Duration,
) {
    let metrics = Arc::clone(&env.tuning.metrics);
    let mut wired = first_wired;
    loop {
        // --- SERVING: wait for the boundary to drop, or for the gateway to stop. ---
        if let Some(mut w) = wired.take() {
            tokio::select! {
                _ = &mut stop => {
                    tracing::info!("gateway stopping: closing the server boundary");
                    boundary.enter_gap();
                    let _ = w.close.send(());
                    // The reader ends on the EOF the close produces; bounded,
                    // so a wedged socket cannot hold the stop.
                    let _ = tokio::time::timeout(KEEPER_STOP_WAIT, &mut w.down).await;
                    return;
                }
                _ = &mut w.down => {
                    tracing::warn!(
                        "server boundary down; holding every session until the server answers again"
                    );
                }
            }
            // --- GAP (D3): refuse input, tell players. ---
            boundary.enter_gap();
            broadcast(&sessions, restarting_notice());
            // The reader is already gone (that is what resolved `down`); close
            // the writer too so nothing of the old boundary lingers, and wait
            // for it: its socket half drops when it returns, and that FIN has
            // to precede the dial below (doc 33 §4.3).
            let _ = w.close.send(());
            let _ = tokio::time::timeout(KEEPER_STOP_WAIT, &mut w.writer).await;
        }
        // A boot into the gap arrives here with the handle already in its gap
        // and nobody connected yet to tell.

        // --- RECONNECT: dial until a server answers and the held sessions are
        // re-attached. For ever, if need be. ---
        let gap_began = Instant::now();
        let give_up_at = gap_began + give_up_after;
        let mut gave_up = false;
        let mut failures: u32 = 0;
        let mut skew_streak: u32 = 0;
        let fresh = loop {
            // Until the give-up notice is out, no attempt runs past its
            // deadline, so the notice lands on time rather than up to one
            // attempt late.
            let budget = if gave_up {
                RECONNECT_TIMEOUT
            } else {
                RECONNECT_TIMEOUT
                    .min(give_up_at.saturating_duration_since(Instant::now()))
                    .max(Duration::from_millis(50))
            };
            let attempt = connect_and_wire(&endpoint, &sessions, budget, &env);
            tokio::pin!(attempt);
            let result = tokio::select! {
                _ = &mut stop => {
                    tracing::info!("gateway stopping while the server boundary is down");
                    return;
                }
                result = &mut attempt => result,
            };
            match result {
                Ok(mut w) => {
                    // P2-EDGE-9: refresh sitebans and reconcile web token
                    // revocations BEFORE re-announcing held sessions and
                    // replaying buffered input_custody, so sitebanned or
                    // gap-revoked connections are detached locally and their
                    // queued commands discarded before the fresh world ever
                    // sees them.
                    siteban_mirror.refresh().await;
                    match resync_boundary(&w.conn, &sessions, &env.input_custody).await {
                        Ok(count) => {
                            tracing::info!(
                                count,
                                "re-announced held sessions; fresh world crossed the readiness barrier"
                            );
                            break w;
                        }
                        Err(e) => {
                            // Hello without this exact barrier is not a successful
                            // reconnect: keep the public boundary in its gap, close
                            // this private attempt, and try again.
                            failures = failures.saturating_add(1);
                            skew_streak = 0;
                            tracing::error!(error = %e, "post-reconnect resync failed; retrying");
                            let _ = w.close.send(());
                            let _ = tokio::time::timeout(KEEPER_STOP_WAIT, &mut w.down).await;
                            let _ = tokio::time::timeout(KEEPER_STOP_WAIT, &mut w.writer).await;
                            tokio::time::sleep(backoff(failures)).await;
                        }
                    }
                }
                Err(BoundaryFailure::Unreachable(e)) => {
                    // Nothing there. The attempt polled for its whole budget, so
                    // the next one follows at once; a down server is not a
                    // broken one, so the backoff streaks reset.
                    failures = 0;
                    skew_streak = 0;
                    tracing::warn!(
                        error = %e,
                        down_for_s = gap_began.elapsed().as_secs(),
                        "server unreachable; dialing again"
                    );
                }
                Err(BoundaryFailure::VersionSkew { server_window }) => {
                    // NOT an outage (WS22-S16): the halves were deployed out of
                    // step. Name the operator action, tell the players once,
                    // and pace the next try.
                    skew_streak = skew_streak.saturating_add(1);
                    failures = 0;
                    tracing::error!(
                        marker = IPC_VERSION_SKEW_MARKER,
                        server_window = %server_window,
                        gateway_proto = IPC_VERSION,
                        streak = skew_streak,
                        "the server half serves ipc versions that do not include this \
                         gateway's; deploy a server whose window contains it (the server \
                         upgrades first and serves one version back, doc 33 §4.1) — the \
                         gateway keeps retrying, and holds every session in the restart gap \
                         until such a server answers"
                    );
                    if skew_streak == 1 {
                        broadcast(&sessions, version_skew_notice());
                    }
                    tokio::time::sleep(backoff(skew_streak)).await;
                }
                Err(BoundaryFailure::Failed(e)) => {
                    failures = failures.saturating_add(1);
                    skew_streak = 0;
                    tracing::error!(error = %e, "wiring the server boundary failed; retrying");
                    tokio::time::sleep(backoff(failures)).await;
                }
            }
            if !gave_up && skew_streak == 0 && Instant::now() >= give_up_at {
                gave_up = true;
                give_up(&boundary, &sessions, &metrics, gap_began.elapsed());
            }
        };

        // --- RESUME (D2): resync + its exact barrier completed above. Only now
        // publish the fresh boundary and tell players input is safe again. ---
        boundary.connect(Arc::clone(&fresh.conn));
        if gave_up {
            metrics.set_server_unreachable(false);
            tracing::info!(
                down_for_s = gap_began.elapsed().as_secs(),
                "the server answered after the give-up notice; the gap is healed"
            );
        }
        broadcast(&sessions, reconnected_notice());
        // Sitebans and web token revocations were already refreshed above before
        // `resync_boundary` and `boundary.connect` (P2-EDGE-9).
        wired = Some(fresh);
    }
}

/// The classic welcome banner.
fn banner(name: &str) -> String {
    format!(
        "------------------------------------------------------------------\n\
         \x20  {name}\n\
         \x20  a rustmush server (forked gateway)\n\
         \n\
         \x20  Connect to an existing account, or create a new one:\n\
         ------------------------------------------------------------------"
    )
}

/// Run the gateway: dial the server, handshake, wire the boundary client,
/// bring up the SSH and web listeners, and serve until Ctrl-C / SIGTERM.
///
/// The gateway holds the player connections across every server restart
/// (M16c; doc 33 GG.1): when the boundary drops — the server exited, crashed,
/// or was restarted by its unit — the keeper enters the gap (input refused
/// with a "restarting" line, D3), dials the server until it answers,
/// re-attaches every held online session (D2), and resumes with a
/// "reconnected" line. A server that is not there at boot is the same gap
/// from the start: the listeners come up, the notice is served, and the
/// keeper heals it. Nothing here starts, stops or restarts the server.
///
/// # Errors
///
/// A bad `[ipc]` or `[ipguard]` config, a store open failure, or the SSH bind
/// failing. A server that does not answer is NOT an error.
pub async fn serve(config: Config, opts: GatewayOptions) -> Result<(), String> {
    // Doc 33 §4.5: with `--generation`, the signal streams first, before
    // anything slow (29a §7 M4), then the marker, before anything is bound: a
    // generation that drained and was not swapped back in says READY=1 and
    // exits 0 instead of serving beside its successor (`marker::found`;
    // the swap script clears the marker). Without the flag (the tests,
    // `mushd`) none of this exists and the gateway stops as it always did.
    let mut sigs = match opts.generation {
        Some(_) => Some(Signals::install()?),
        None => None,
    };
    let state_dir = state_directory(opts.state_dir.as_deref(), &config.server.data_dir);
    let marker = opts
        .generation
        .map(|g| state_dir.join(marker::file_name(g.letter())));
    if let Some(marker) = &marker
        && marker::found(marker)
    {
        return Ok(());
    }
    // The generation's drain (`crate::drain`): one registry the SSH, trusted
    // and web bridges count their attached connections into.
    let drain: Arc<GatewayDrain> = GatewayDrain::new();
    // The stable, restart-surviving core: the boundary handle (swapped per
    // connection), the link the bridges hold, and the session manager. None of
    // these are torn down across a server restart.
    let boundary = BoundaryHandle::default();
    let sessions = Arc::new(SessionManager::with_config(SessionConfig {
        linkdead_grace: Duration::from_secs(config.game.linkdead_grace_s),
        ..SessionConfig::default()
    }));
    // The shared metrics registry (M18): the gateway constructs it (unlike the
    // all-in-one, which passes the world loop's own) so the input-shed, the
    // write-timeout, and the `to_server` high-water land in the SAME registry the
    // web ingress serves over `/metrics` + `/healthz` and the SSH/web bridges
    // count connections into.
    let metrics = Arc::new(Metrics::new());
    // The generation's connection-id bit (doc 33 §4.3): set on every id the
    // SSH, trusted, web and Discord transports allocate, so the two gateways
    // of a swap never hand the server the same id. None without the flag.
    let conn_id_bit = opts.generation.map_or(0, Generation::conn_id_bit);
    if let Some(generation) = opts.generation {
        tracing::info!(%generation, conn_id_bit, "gateway generation");
    }
    let lifecycle = Arc::new(Mutex::new(LifecycleCustody::new(
        config.ipc_to_server_cap(),
    )));
    let input_custody = Arc::new(Mutex::new(InputCustody::default()));
    let input_epoch = rand::random::<u64>();
    let link = Arc::new(SocketGatewayLink {
        boundary: boundary.clone(),
        next_id: AtomicU64::new(1),
        input_epoch,
        next_input_sequence: AtomicU64::new(1),
        input_custody: Arc::clone(&input_custody),
        lifecycle: Arc::clone(&lifecycle),
        sessions: Arc::clone(&sessions),
        metrics: Arc::clone(&metrics),
        to_server_cap: config.ipc_to_server_cap(),
    });
    // The restart-surviving cache of the server's web `hello` manifest,
    // populated at the first handshake below and refreshed on each reconnect.
    let manifest: ManifestCache = Arc::new(Mutex::new(HelloManifest::default()));
    // The M18 boundary tuning + manifest, threaded into every (re)connect.
    // Gateway-side control hooks (programme D3): the Discord bridge registers
    // into this once it starts, below; every boundary this process wires
    // routes `ToGateway::DiscordControl` through it.
    let controls = Arc::new(controls::GatewayControls::default());
    let env = BoundaryEnv {
        manifest: Arc::clone(&manifest),
        lifecycle,
        input_custody,
        controls: Arc::clone(&controls),
        tuning: BoundaryTuning {
            metrics: Arc::clone(&metrics),
            to_server_cap: config.ipc_to_server_cap(),
            high_water_pct: config.ipc_high_water_warn_pct(),
            write_timeout: Duration::from_millis(config.ipc_write_timeout_ms()),
        },
    };

    // Dial the server ONCE at boot, briefly (doc 33 GG.1). Under the units it
    // is already bound (`After=` the server unit, which is `Type=notify`), and
    // a test harness awaits its server's bind before starting the gateway, so
    // a server that does not answer here is a boot INTO THE GAP, not a boot
    // that fails: the listeners bind below, a player who connects is told the
    // server is restarting, and the keeper heals the gap when the server
    // answers. A version-skewed server is the same gap, with its marker
    // logged here and on every retry. The web bridge reads the shared
    // `manifest` cache live, so healing a boot-into-gap populates `hello`,
    // `PanelSubscribe`, and `Sheet` automatically without restarting the
    // gateway.
    let endpoint = config.ipc_endpoint().map_err(|e| e.to_string())?;
    let first_wired =
        match connect_and_wire(&endpoint, &sessions, INITIAL_CONNECT_TIMEOUT, &env).await {
            Ok(w) => {
                boundary.connect(Arc::clone(&w.conn));
                Some(w)
            }
            Err(e) => {
                tracing::warn!(
                    error = %e,
                    endpoint = %endpoint.describe(),
                    "no server answered at boot; serving the restart gap until one does"
                );
                boundary.enter_gap();
                None
            }
        };

    // The gateway's own KV store (accounts/tokens/bans).
    let store = match opts.store {
        Some(s) => s,
        None => open_store(&config).await?,
    };

    // The guard from `[ipguard]` (doc 29a §9), validated at the preflight
    // and again here: a zero cap or a bad exempt network is a lockout.
    let guard = Arc::new(IpGuard::with_config(
        config.ipguard.guard_config().map_err(|e| e.to_string())?,
    ));
    let auth_deadline = config.ssh_auth_deadline().map_err(|e| e.to_string())?;
    // The accept gates' refusals, once a minute, so a flood shows up as one
    // line rather than one per dropped connection (the doorway's summary).
    let refusal_summary = tokio::spawn(accept_refusal_summary_loop(Arc::clone(&guard)));
    // Seed the siteban mirror, then keep seeding it. `@siteban` lands in the
    // SERVER half's guard, which admits nothing in a forked deployment; this
    // task is the only thing that carries a staff ban across the fork without
    // a restart (and without a new boundary frame — see `SitebanMirror`).
    let siteban_mirror = SitebanMirror {
        store: Arc::clone(&store),
        guard: Arc::clone(&guard),
        sessions: Arc::clone(&sessions),
        boundary: boundary.clone(),
        lifecycle: Arc::clone(&env.lifecycle),
        input_custody: Arc::clone(&env.input_custody),
        controls: Arc::clone(&controls),
        interval: opts.siteban_refresh.unwrap_or(SITEBAN_REFRESH),
    };
    siteban_mirror.refresh().await;
    let siteban_task = tokio::spawn(siteban_refresh_loop(siteban_mirror.clone()));

    let link_dyn: Arc<dyn GatewayLink> = link;
    let accounts = Arc::new(Accounts::with_link(
        Arc::clone(&store),
        Arc::clone(&link_dyn),
        config.game.max_characters as usize,
    ));
    let bridge = Arc::new(
        SshBridge::with_link(
            Arc::clone(&accounts),
            Arc::clone(&sessions),
            Arc::clone(&link_dyn),
            Arc::clone(&guard),
        )
        .with_metrics(Arc::clone(&metrics))
        .with_pixel(&config.pixel)
        .with_conn_id_bit(conn_id_bit)
        .with_drain(Arc::clone(&drain))
        .with_live_manifest(Arc::clone(&manifest)),
    );

    let data_dir = config.server.data_dir.clone();
    std::fs::create_dir_all(&data_dir)
        .map_err(|e| format!("cannot create data dir {}: {e}", data_dir.display()))?;
    // Doc 33 §4.4: every public port is bound HERE, through mush-drain's
    // reuseport recipe, and handed to its transport pre-bound, so the two
    // generations of a swap share the port while one drains. Without
    // `net.ipv4.tcp_migrate_req = 1` the connections queued on the draining
    // generation's listener are reset when it closes; the warning names it.
    if opts.generation.is_some() {
        listen::warn_if_migrate_req_off();
    }
    let ssh_listen = config.ssh_listen().map_err(|e| e.to_string())?;
    let ssh_socket =
        listen::bind_std(ssh_listen).map_err(|e| format!("SSH listener on {ssh_listen}: {e}"))?;
    let mut listener = start_listener_on(
        ssh_socket,
        &data_dir,
        banner(&config.server.name),
        auth_deadline,
        Arc::clone(&bridge),
    )
    .await
    .map_err(|e| format!("SSH listener on {ssh_listen}: {e}"))?;
    if let Some(configured) = config.ssh.trusted_socket_path() {
        // Per generation (doc 33 §4.4): `<stem>.<gen>.sock` beside the
        // configured name, which is then the symlink only the swap script
        // re-points and no gateway binds. Without the flag, the configured
        // name itself, as before.
        let path = opts
            .generation
            .map_or_else(|| configured.clone(), |g| g.socket_path(&configured));
        listener
            .start_trusted_with(
                path.clone(),
                &data_dir,
                banner(&config.server.name),
                bridge,
                opts.trusted_allow_own_group,
            )
            .await
            .map_err(|e| format!("SSH trusted ingress {}: {e}", path.display()))?;
    }
    let listener = Arc::new(listener);
    let addr = listener.addr();
    tracing::info!(%addr, "gateway SSH listener up");
    if let Some(tx) = opts.ssh_ready {
        let _ = tx.send(addr);
    }

    // The WEB listener (M16d): the SAME session manager, accounts, guard, store,
    // and boundary link the SSH path uses — so a WS session attaches as a
    // structured ConnectionHandle into the shared SessionManager and re-attaches
    // for free across a server restart (build_attach_recs walks it, the
    // ReAnnounce→ConnUp path re-drives it). The web `hello` manifest comes from
    // the cache captured at the handshake, so web users see the SAME
    // features/panels the all-in-one advertises. A web bind/serve failure is
    // loud but NON-FATAL (W4): SSH players keep playing and the keeper keeps
    // running while the operator fixes the [web] config.
    // The web stop is a `Notify`: the drain's host and the shutdown tail may
    // both ask, and the second ask is nothing.
    let web_stop = Arc::new(tokio::sync::Notify::new());
    let web_join = {
        let (features, panels) = {
            let m = locked(&manifest, "manifest cache");
            (m.features.clone(), m.panels.clone())
        };
        match WebConfig::deserialize(config.web.clone()) {
            Ok(mut web_config) => {
                web_config.server_name = format!(
                    "{} (rustmush {})",
                    config.server.name,
                    env!("CARGO_PKG_VERSION")
                );
                web_config.features = features;
                web_config.panels = panels.clone();
                if web_config.bug_reports_dir.is_none() {
                    web_config.bug_reports_dir = Some(data_dir.join("bug-reports"));
                }
                // Doc 21 cut G.11: the hello names the pack the SSH side serves.
                web_config.asset_pack = mush_net_ssh::assets::AssetPack::shipped()
                    .map(mush_net_ssh::assets::AssetPack::hello_info);
                // Bound here (doc 33 §4.4), like the SSH port: reuseport, so
                // the generations share it; the transport serves it pre-bound.
                match listen::bind_std(web_config.listen) {
                    Ok(web_socket) => {
                        let web_bridge_concrete = Arc::new(
                            WebBridge::with_link(
                                Arc::clone(&accounts),
                                Arc::clone(&sessions),
                                Arc::clone(&link_dyn),
                                Arc::clone(&guard),
                                Arc::clone(&store),
                                panels,
                            )
                            .with_live_manifest(Arc::clone(&manifest))
                            .with_metrics(Arc::clone(&metrics))
                            .with_conn_id_bit(conn_id_bit)
                            .with_drain(Arc::clone(&drain)),
                        );
                        let revoker: Arc<dyn controls::WebTokenRevoker> =
                            web_bridge_concrete.clone();
                        controls.set_web_tokens(revoker);
                        let web_bridge: Arc<dyn WebHooks> = web_bridge_concrete;
                        let web_ready = opts.web_ready;
                        let stop = Arc::clone(&web_stop);
                        Some(tokio::spawn(async move {
                            if let Err(e) = mush_net_web::serve_with_shutdown_bound_on(
                                web_bridge,
                                web_config,
                                web_socket,
                                web_ready,
                                async move {
                                    stop.notified().await;
                                },
                            )
                            .await
                            {
                                // Non-fatal: log and let SSH + the keeper carry on.
                                tracing::error!(error = %e, "web server failed; SSH continues");
                            }
                        }))
                    }
                    Err(e) => {
                        tracing::error!(
                            error = %e,
                            listen = %web_config.listen,
                            "web listener bind failed; web client disabled (SSH continues)"
                        );
                        None
                    }
                }
            }
            Err(e) => {
                tracing::error!(error = %e, "[web] config invalid; web client disabled (SSH continues)");
                None
            }
        }
    };

    // The Discord bot (D1/D2): the same accounts, session manager, boundary
    // link, guard and store the SSH and web paths use — a Discord follow is a
    // structured connection of the character's own session, attached through
    // the same `GameBridge` core. Loud but non-fatal, like the web listener.
    // Under a generation it runs in exactly one of the two (doc 33 §4.5): the
    // bot starts once this process holds the flock on `<state dir>/discord.lock`,
    // and a draining generation stops its bot, ends its follows and hands them
    // over through `<state dir>/discord-follows.json` for the new one.
    let discord = {
        let under_lock = opts.generation.is_some() && discord_bridge::configured(&config);
        let config = config.clone();
        let accounts = Arc::clone(&accounts);
        let sessions = Arc::clone(&sessions);
        let link = Arc::clone(&link_dyn);
        let guard = Arc::clone(&guard);
        let store = Arc::clone(&store);
        let controls = Arc::clone(&controls);
        let start = move || {
            discord_bridge::spawn_bot_with_conn_id_bit(
                &config,
                accounts,
                sessions,
                link,
                guard,
                store,
                &controls,
                conn_id_bit,
            )
        };
        if under_lock {
            DiscordRun::under_lock(state_dir.clone(), start)
        } else {
            DiscordRun::immediate(start())
        }
    };

    // SIGHUP is reserved (doc 33 §4.5): logged, nothing else. A deploy of the
    // server half is `systemctl restart <inst>mush-server`. Under a generation
    // the lifecycle below owns the stream (`GatewayHost::reload`).
    if opts.generation.is_none() {
        install_sighup_handler();
    }

    // READY=1 (doc 33 §4.5): the listeners are bound and the boundary is
    // either wired or serving its gap, so the swap script may drain the old
    // generation now. A no-op outside systemd.
    notify::ready();
    if let Some(generation) = opts.generation {
        tracing::info!(%generation, "gateway generation ready");
    }

    // The keeper (doc 33 GG.1): holds the connections across every server
    // restart from here until the gateway stops. `stop_tx` asks it to close
    // the boundary when the gateway itself is stopping.
    let (stop_tx, stop_rx) = oneshot::channel();
    let mut keeper = tokio::spawn(keep_boundary(
        endpoint,
        boundary,
        Arc::clone(&sessions),
        stop_rx,
        first_wired,
        env,
        siteban_mirror,
        opts.give_up_after.unwrap_or(SERVER_UNREACHABLE_AFTER),
    ));
    // Doc 33 §4.5: what this generation does when it stops accepting — at a
    // drain or a finish, or in the tail below. The SSH listeners close (the
    // kernel moves their queues to the other generation), the web server
    // stops accepting and keeps its sockets, the Discord bot stops (and,
    // under a generation, hands its follows over and releases the lock).
    let mut host = GatewayHost::new(opts.drain.clone().unwrap_or_default(), {
        let listener = Arc::clone(&listener);
        let web_stop = Arc::clone(&web_stop);
        let discord_stop = discord.stop_handle();
        Box::new(move || {
            listener.stop_accepting();
            web_stop.notify_one();
            discord_stop.notify_one();
        })
    });
    // The in-process stand-in for the signals (the tests); otherwise a
    // channel nobody sends on, whose sender lives to the end of `serve`.
    let (_never_triggered, never) = mpsc::unbounded_channel::<Trigger>();
    let mut trigger = opts.drain_trigger.unwrap_or(never);
    // Under a generation the lifecycle serves the signals (and the trigger)
    // until the generation should exit: its last session gone after a drain
    // or finish began, or the hard exit a minute after the close. Without
    // one, SIGTERM and Ctrl-C stop the gateway at once, as they always did.
    let lifecycle = async {
        match (sigs.as_mut(), marker.as_ref()) {
            (Some(sigs), Some(marker)) => {
                mush_drain::lifecycle::run_with_trigger(
                    sigs,
                    &mut trigger,
                    &drain,
                    marker,
                    &mut host,
                )
                .await;
            }
            _ => shutdown_signal().await,
        }
    };
    // The keeper never returns on its own: it serves, waits and dials for as
    // long as the gateway lives. If it does end — it must never panic — the
    // gateway would go on holding sessions nothing will ever heal, so that is
    // a gateway that exits non-zero for its unit to restart.
    let mut keeper_done = false;
    let keeper_ended = tokio::select! {
        () = lifecycle => None,
        joined = &mut keeper => {
            keeper_done = true;
            Some(match joined {
                Ok(()) => "returned without a stop".to_string(),
                Err(e) => e.to_string(),
            })
        }
    };
    tracing::info!("gateway shutting down");
    host.stop_now();
    stop_web(&web_stop, web_join).await;
    discord.stop().await;
    // A keeper still serving closes the boundary (bounded inside it); one
    // caught mid-dial returns at once. Either way it is aborted after.
    if !keeper_done {
        let _ = stop_tx.send(());
        if tokio::time::timeout(KEEPER_STOP_WAIT + Duration::from_secs(1), &mut keeper)
            .await
            .is_err()
        {
            tracing::warn!("the boundary keeper did not stop in time; aborting it");
        }
    }
    keeper.abort();
    siteban_task.abort();
    refusal_summary.abort();
    if let Some(why) = keeper_ended {
        tracing::error!(%why, "the boundary keeper ended on its own");
        return Err(format!(
            "the boundary keeper ended ({why}); exiting so the unit restarts the gateway"
        ));
    }
    Ok(())
}

/// Stop the web listener gracefully at shutdown: fire its stop signal and wait a
/// bounded window for the serve task to finish (in-flight requests drain). A
/// no-op when the web listener never started (`[web]` config error / bind
/// failure).
async fn stop_web(web_stop: &tokio::sync::Notify, web_join: Option<JoinHandle<()>>) {
    web_stop.notify_one();
    if let Some(join) = web_join
        && tokio::time::timeout(Duration::from_secs(5), join)
            .await
            .is_err()
    {
        tracing::warn!("web server did not stop in time; continuing shutdown");
    }
}

/// Resolves when the gateway is asked to stop: Ctrl-C (`SIGINT`), or on Unix
/// `SIGTERM` — what systemd sends on `stop` and `restart`. Without the
/// `SIGTERM` arm the signal's default action killed the gateway outright,
/// with the boundary still open under it.
async fn shutdown_signal() {
    #[cfg(unix)]
    {
        match tokio::signal::unix::signal(tokio::signal::unix::SignalKind::terminate()) {
            Ok(mut term) => {
                tokio::select! {
                    _ = tokio::signal::ctrl_c() => {}
                    _ = term.recv() => tracing::info!("SIGTERM received; stopping"),
                }
            }
            Err(e) => {
                tracing::warn!(error = %e, "cannot install SIGTERM handler; only Ctrl-C stops the gateway cleanly");
                let _ = tokio::signal::ctrl_c().await;
            }
        }
    }
    #[cfg(not(unix))]
    {
        let _ = tokio::signal::ctrl_c().await;
    }
}

/// Install the `SIGHUP` handler: reserved (doc 33 §4.5). Until GG.1 a SIGHUP
/// restarted the gateway's server child; the server is its own unit now, so
/// the signal is logged at info and otherwise ignored, and the gateway's unit
/// has no `ExecReload=`. A deploy of the server half is
/// `systemctl restart <inst>mush-server`. Unix-only — `SIGHUP` does not
/// exist on Windows.
#[cfg(unix)]
fn install_sighup_handler() {
    tokio::spawn(async move {
        let mut hup = match tokio::signal::unix::signal(tokio::signal::unix::SignalKind::hangup()) {
            Ok(s) => s,
            Err(e) => {
                tracing::warn!(error = %e, "cannot install SIGHUP handler; the default action would stop the gateway");
                return;
            }
        };
        while hup.recv().await.is_some() {
            tracing::info!(
                "SIGHUP received: reserved (doc 33 §4.5), ignored; restart the server with \
                 `systemctl restart <inst>mush-server`"
            );
        }
    });
}

/// No-op on non-Unix (Windows dev/prod): `SIGHUP` is Linux-only.
#[cfg(not(unix))]
fn install_sighup_handler() {}

/// Open the gateway's KV store from config (Redis, or in-memory for throwaway
/// runs). Mirrors the server's opener but the gateway only ever touches
/// account/token/ban keys.
async fn open_store(config: &Config) -> Result<Arc<dyn ObjectStore>, String> {
    use mush_config::config::{StoreBackend, redact_redis_error, redact_redis_url};
    match config.store_backend().map_err(|e| e.to_string())? {
        StoreBackend::Redis => {
            let url = &config.store.redis_url;
            let safe_url = redact_redis_url(url);
            let store = mush_store::RedisStore::connect(url).await.map_err(|e| {
                let err = redact_redis_error(url, &e);
                format!("cannot reach Redis at {safe_url}: {err}")
            })?;
            Ok(Arc::new(store))
        }
        StoreBackend::Memory => Ok(Arc::new(mush_store::InMemoryStore::new())),
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use std::net::{IpAddr, Ipv4Addr};

    use mush_core::ObjId;
    use mush_ipc::WireInbound;
    use mush_proto::{ClientCaps, ClientKind, ColorDepth, Envelope};
    use mush_session::{ConnId, ConnectionHandle};

    /// Doc 33 GG.1: the give-up flag rides the gap and clears with it.
    #[test]
    fn give_up_is_cleared_by_the_next_connect() {
        let handle = BoundaryHandle::default();
        assert!(!handle.server_unreachable());
        handle.enter_gap();
        handle.give_up();
        assert!(handle.is_restarting());
        assert!(handle.server_unreachable());
        let (tx, _rx) = mpsc::unbounded_channel::<ToServer>();
        let (tx, _metrics, _lifecycle) = test_tx(tx, 8, 0);
        handle.connect(Arc::new(BoundaryConn {
            tx,
            pending: SocketGatewayLink::pending_table(),
        }));
        assert!(!handle.is_restarting());
        assert!(!handle.server_unreachable());
    }

    /// Doc 51 FL.7: a peer that accepts and never greets cannot hold an
    /// attempt past its budget. The soak caught the keeper parked on the
    /// Hello read of a socket the stopping server half had taken, after the
    /// next server had bound, so the held players never heard `Reconnected`.
    #[tokio::test]
    async fn a_peer_that_never_says_hello_ends_the_attempt_inside_its_budget() {
        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let endpoint = IpcEndpoint::Tcp(listener.local_addr().unwrap());
        // Accept, hold the socket, and write nothing.
        let silent = tokio::spawn(async move {
            let (socket, _) = listener.accept().await.unwrap();
            std::future::pending::<()>().await;
            drop(socket);
        });
        let metrics = Arc::new(Metrics::new());
        let env = BoundaryEnv {
            manifest: Arc::new(Mutex::new(HelloManifest::default())),
            lifecycle: Arc::new(Mutex::new(LifecycleCustody::new(16))),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            controls: Arc::new(controls::GatewayControls::default()),
            tuning: BoundaryTuning {
                metrics,
                to_server_cap: 16,
                high_water_pct: 80,
                write_timeout: Duration::from_secs(1),
            },
        };
        let sessions = Arc::new(SessionManager::new());
        let budget = Duration::from_millis(300);
        let outcome = tokio::time::timeout(
            Duration::from_secs(10),
            connect_and_wire(&endpoint, &sessions, budget, &env),
        )
        .await
        .expect("the attempt must end inside its budget, not wait on the Hello for ever");
        assert!(
            matches!(outcome, Err(BoundaryFailure::Unreachable(_))),
            "a peer that never greets is a server that is not there, retried at once"
        );
        silent.abort();
    }

    #[test]
    fn the_heal_figure_covers_every_step_of_one_heal() {
        // Doc 51 FL.7: the stories' restart limit is this figure, so it must
        // hold each step a heal can take once a server answers.
        for step in [
            KEEPER_STOP_WAIT,
            backoff(u32::MAX),
            RECONNECT_TIMEOUT,
            RESYNC_TIMEOUT,
        ] {
            assert!(HEAL_WITHIN > step, "{HEAL_WITHIN:?} must exceed {step:?}");
        }
        assert_eq!(
            HEAL_WITHIN,
            KEEPER_STOP_WAIT + BACKOFF_CAP + RECONNECT_TIMEOUT + RESYNC_TIMEOUT
        );
    }

    /// The pause between attempts of one kind grows and caps (the shape the
    /// crash guard's backoff had; the keeper keeps it for reachable-but-broken
    /// servers and for version skew).
    #[test]
    fn backoff_grows_then_caps() {
        assert_eq!(backoff(0), BACKOFF_BASE);
        assert_eq!(backoff(1), BACKOFF_BASE);
        let mut prev = Duration::ZERO;
        for streak in 1..12 {
            let b = backoff(streak);
            assert!(b >= prev, "backoff must not shrink across a streak");
            assert!(b <= BACKOFF_CAP, "backoff must never exceed the cap");
            prev = b;
        }
        assert_eq!(prev, BACKOFF_CAP, "a sustained streak reaches the cap");
    }

    fn test_tx(
        tx: mpsc::UnboundedSender<ToServer>,
        cap: usize,
        depth: u64,
    ) -> (ToServerTx, Arc<Metrics>, Arc<Mutex<LifecycleCustody>>) {
        let metrics = Arc::new(Metrics::new());
        let gauge = Arc::new(AtomicU64::new(depth));
        let lifecycle = Arc::new(Mutex::new(LifecycleCustody::new(cap)));
        (
            ToServerTx::new(
                tx,
                gauge,
                Arc::clone(&metrics),
                cap,
                80,
                Arc::clone(&lifecycle),
            ),
            metrics,
            lifecycle,
        )
    }

    /// Build a link over a single, already-connected boundary (its own reply
    /// table). The restart machinery swaps the boundary in production; these
    /// unit tests exercise one boundary's request/teardown logic directly. The
    /// input-shed cap is `usize::MAX` (nothing sheds), so the request/teardown
    /// tests are unaffected by M18.
    fn test_link(
        tx: mpsc::UnboundedSender<ToServer>,
        pending: Arc<Mutex<Pending>>,
    ) -> SocketGatewayLink {
        let (to_server, metrics, lifecycle) = test_tx(tx, usize::MAX, 0);
        let boundary = BoundaryHandle::default();
        boundary.connect(Arc::new(BoundaryConn {
            tx: to_server,
            pending,
        }));
        SocketGatewayLink {
            boundary,
            next_id: AtomicU64::new(1),
            input_epoch: 7,
            next_input_sequence: AtomicU64::new(1),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            lifecycle,
            sessions: Arc::new(SessionManager::new()),
            metrics,
            to_server_cap: usize::MAX,
        }
    }

    /// Build a link whose boundary's `to_server` gauge is FORCED at/over `cap`
    /// (M18), sharing `sessions` (for the bounded input-context burst) and one registry.
    /// Returns the link, the writer-side receiver, and the registry.
    fn shedding_link(
        sessions: Arc<SessionManager>,
        cap: usize,
    ) -> (
        SocketGatewayLink,
        mpsc::UnboundedReceiver<ToServer>,
        Arc<Metrics>,
    ) {
        shedding_link_at_depth(sessions, cap, cap as u64)
    }

    fn shedding_link_at_depth(
        sessions: Arc<SessionManager>,
        cap: usize,
        depth: u64,
    ) -> (
        SocketGatewayLink,
        mpsc::UnboundedReceiver<ToServer>,
        Arc<Metrics>,
    ) {
        let (tx, rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server, metrics, lifecycle) = test_tx(tx, cap, depth);
        let pending = SocketGatewayLink::pending_table();
        let boundary = BoundaryHandle::default();
        boundary.connect(Arc::new(BoundaryConn {
            tx: to_server,
            pending,
        }));
        let link = SocketGatewayLink {
            boundary,
            next_id: AtomicU64::new(1),
            input_epoch: 7,
            next_input_sequence: AtomicU64::new(1),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            lifecycle,
            sessions,
            metrics: Arc::clone(&metrics),
            to_server_cap: cap,
        };
        (link, rx, metrics)
    }

    fn ansi_caps(structured: bool) -> ClientCaps {
        ClientCaps {
            kind: if structured {
                ClientKind::Web
            } else {
                ClientKind::Ssh
            },
            color: ColorDepth::Ansi256,
            width: 80,
            height: 24,
            utf8: true,
            structured,
        }
    }

    fn addr(last: u8) -> IpAddr {
        IpAddr::V4(Ipv4Addr::new(127, 0, 0, last))
    }

    /// The refresh replaces the mirror wholesale, so running it repeatedly is
    /// a no-op: entries never multiply, and a clear propagates the same way a
    /// set does.
    #[tokio::test]
    async fn siteban_refresh_reloads_wholesale_and_is_idempotent() {
        let store: Arc<dyn ObjectStore> = Arc::new(mush_store::InMemoryStore::new());
        let guard = Arc::new(IpGuard::new());
        let mirror = SitebanMirror {
            store: Arc::clone(&store),
            guard: Arc::clone(&guard),
            sessions: Arc::new(SessionManager::new()),
            // No boundary: a refresh during a restart gap still updates the
            // mirror, it just cannot report a detach to a server that is gone.
            boundary: BoundaryHandle::default(),
            lifecycle: Arc::new(Mutex::new(LifecycleCustody::new(16))),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            controls: Arc::new(controls::GatewayControls::default()),
            interval: SITEBAN_REFRESH,
        };

        store.set_ban("127.0.0.9", None, "wholesale").await.unwrap();
        for _ in 0..5 {
            assert_eq!(mirror.refresh().await, 0, "no live connections to eject");
        }
        assert_eq!(
            guard.siteban_count(),
            1,
            "repeated reloads must not multiply mirror entries"
        );
        assert!(guard.is_blocked(addr(9)));

        // A clear crosses the same way a set does — the mirror is replaced, not
        // merged into.
        store.clear_ban("127.0.0.9").await.unwrap();
        mirror.refresh().await;
        assert_eq!(guard.siteban_count(), 0);
        assert!(!guard.is_blocked(addr(9)));
    }

    #[tokio::test]
    async fn tempban_lift_reaches_each_guard_once_and_cannot_clear_a_siteban() {
        let store: Arc<dyn ObjectStore> = Arc::new(mush_store::InMemoryStore::new());
        let guard = Arc::new(IpGuard::new());
        let second = Arc::new(IpGuard::new());
        let mirror = SitebanMirror {
            store: Arc::clone(&store),
            guard: Arc::clone(&guard),
            sessions: Arc::new(SessionManager::new()),
            boundary: BoundaryHandle::default(),
            lifecycle: Arc::new(Mutex::new(LifecycleCustody::new(16))),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            controls: Arc::new(controls::GatewayControls::default()),
            interval: SITEBAN_REFRESH,
        };
        let other = SitebanMirror {
            guard: Arc::clone(&second),
            ..mirror.clone()
        };
        let earlier = std::time::Instant::now() - Duration::from_secs(2);
        for g in [&guard, &second] {
            for _ in 0..5 {
                g.record_failure_at(addr(9), earlier);
            }
            assert!(g.is_blocked(addr(9)));
        }
        store.set_ban("127.0.0.8", None, "permanent").await.unwrap();
        let issued = mush_config::unix_now_s() * 1_000;
        store
            .put_tempban_lift(mush_store::TempbanLift {
                ip: addr(9),
                id: "operator-pardon".into(),
                issued_unix_ms: issued,
                expires_unix: issued / 1_000 + 300,
            })
            .await
            .unwrap();
        mirror.refresh().await;
        other.refresh().await;
        for g in [&guard, &second] {
            assert!(!g.is_blocked(addr(9)));
            assert!(g.is_blocked(addr(8)));
            for _ in 0..5 {
                g.record_failure(addr(9));
            }
        }
        mirror.refresh().await;
        other.refresh().await;
        assert!(
            guard.is_blocked(addr(9)),
            "old command never pardons new failures"
        );
        assert!(second.is_blocked(addr(9)));
    }

    /// The eject limb: a refresh that finds a live connection from a banned
    /// address detaches it AND tells the server, so the world announces the
    /// disconnect instead of talking to a socket that is already closing.
    #[tokio::test]
    async fn siteban_refresh_ejects_live_connections_from_banned_addresses() {
        let sessions = Arc::new(SessionManager::new());
        let (output_tx, _output_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(5), addr(9), ansi_caps(false), output_tx);
        sessions.attach(handle, CharKey(42), "boss".to_string());
        let (other_tx, _other_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let other = ConnectionHandle::new(ConnId(6), addr(8), ansi_caps(false), other_tx);
        sessions.attach(other, CharKey(43), "innocent".to_string());

        let (raw_tx, mut raw_rx) = mpsc::unbounded_channel::<ToServer>();
        let (tx, _metrics, _lifecycle) = test_tx(raw_tx, usize::MAX, 0);
        let boundary = BoundaryHandle::default();
        boundary.connect(Arc::new(BoundaryConn {
            tx,
            pending: SocketGatewayLink::pending_table(),
        }));

        let store: Arc<dyn ObjectStore> = Arc::new(mush_store::InMemoryStore::new());
        store.set_ban("127.0.0.9", None, "eject").await.unwrap();
        let guard = Arc::new(IpGuard::new());
        let mirror = SitebanMirror {
            store,
            guard,
            sessions: Arc::clone(&sessions),
            boundary,
            lifecycle: Arc::new(Mutex::new(LifecycleCustody::new(16))),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            controls: Arc::new(controls::GatewayControls::default()),
            interval: SITEBAN_REFRESH,
        };

        assert_eq!(
            mirror.refresh().await,
            1,
            "the banned connection is ejected"
        );
        assert!(sessions.conn_handle(ConnId(5)).is_none());
        assert!(
            sessions.conn_handle(ConnId(6)).is_some(),
            "an unbanned address keeps playing"
        );
        match raw_rx.try_recv() {
            Ok(ToServer::Inbound(WireInbound::ConnDown { conn, reason, .. })) => {
                assert_eq!(conn, 5);
                assert_eq!(reason, DisconnectKind::Boot);
            }
            other => panic!("expected a ConnDown for the ejected connection, got {other:?}"),
        }

        // Idempotent: the second pass has nothing left to eject.
        assert_eq!(mirror.refresh().await, 0);
    }

    /// EXT-P1-3(b): periodic / post-gap `SitebanMirror::refresh` reconciles
    /// live web tokens against the shared store, ejecting connections whose
    /// tokens disappeared (e.g. logged out on another generation during a
    /// server restart gap) both with an active boundary (`ConnDown(Boot)`) and
    /// during a restart gap (local detach + lifecycle custody release), while
    /// leaving connections with valid tokens untouched.
    #[tokio::test]
    async fn siteban_refresh_reconciles_revoked_web_tokens_live_and_during_gap() {
        struct StubRevoker {
            conns: Mutex<HashMap<u64, String>>,
        }
        impl controls::WebTokenRevoker for StubRevoker {
            fn revoke_token_hash(&self, token_hash: &str) -> Vec<u64> {
                let mut map = self.conns.lock().unwrap();
                let doomed: Vec<u64> = map
                    .iter()
                    .filter(|&(_, h)| h == token_hash)
                    .map(|(&c, _)| c)
                    .collect();
                for c in &doomed {
                    map.remove(c);
                }
                doomed
            }
            fn live_token_hashes(&self) -> Vec<String> {
                let map = self.conns.lock().unwrap();
                let mut seen = HashSet::new();
                map.values()
                    .filter(|h| seen.insert((*h).clone()))
                    .cloned()
                    .collect()
            }
        }

        let sessions = Arc::new(SessionManager::new());
        let (tx_revoked_live, mut rx_revoked_live) = mpsc::channel::<Arc<Envelope>>(8);
        let (tx_revoked_gap, mut rx_revoked_gap) = mpsc::channel::<Arc<Envelope>>(8);
        let (tx_valid, _rx_valid) = mpsc::channel::<Arc<Envelope>>(8);
        sessions.attach(
            ConnectionHandle::new_structured(ConnId(11), addr(1), ansi_caps(true), tx_revoked_live),
            CharKey(101),
            "a".to_string(),
        );
        sessions.attach(
            ConnectionHandle::new_structured(ConnId(12), addr(2), ansi_caps(true), tx_revoked_gap),
            CharKey(102),
            "b".to_string(),
        );
        sessions.attach(
            ConnectionHandle::new_structured(ConnId(13), addr(3), ansi_caps(true), tx_valid),
            CharKey(103),
            "c".to_string(),
        );

        let store: Arc<dyn ObjectStore> = Arc::new(mush_store::InMemoryStore::new());
        let now = mush_config::unix_now_s();
        let h_live = crate::web_bridge::token_hash("revoked-while-connected");
        let h_gap = crate::web_bridge::token_hash("revoked-during-gap");
        let h_valid = crate::web_bridge::token_hash("still-valid");
        for hash in [&h_gap, &h_valid] {
            store
                .token_put(
                    hash.clone(),
                    mush_store::TokenRecord {
                        account: "acct".to_string(),
                        created: now,
                        expires: now + 3600,
                    },
                )
                .await
                .unwrap();
        }
        // `h_live` is already absent from the shared store.

        let mut initial_conns = HashMap::new();
        initial_conns.insert(11, h_live);
        initial_conns.insert(12, h_gap.clone());
        initial_conns.insert(13, h_valid);
        let controls = Arc::new(controls::GatewayControls::default());
        controls.set_web_tokens(Arc::new(StubRevoker {
            conns: Mutex::new(initial_conns),
        }));

        let (raw_tx, mut raw_rx) = mpsc::unbounded_channel::<ToServer>();
        let (tx, _metrics, lifecycle) = test_tx(raw_tx, usize::MAX, 0);
        // Register conn 12 in lifecycle custody so we can verify gap-time
        // eviction releases its slot cleanly.
        lifecycle.lock().unwrap().connections.insert(
            12,
            ConnectionCustody {
                actor: ObjId(102),
                phase: LifecyclePhase::Live,
                restore_linkdead_on_cancel: false,
            },
        );
        let boundary = BoundaryHandle::default();
        boundary.connect(Arc::new(BoundaryConn {
            tx,
            pending: SocketGatewayLink::pending_table(),
        }));

        let mirror = SitebanMirror {
            store: Arc::clone(&store),
            guard: Arc::new(IpGuard::new()),
            sessions: Arc::clone(&sessions),
            boundary: boundary.clone(),
            lifecycle: Arc::clone(&lifecycle),
            input_custody: Arc::new(Mutex::new(InputCustody::default())),
            controls,
            interval: SITEBAN_REFRESH,
        };

        // Pass 1 (connected boundary): conn 11's token is absent -> evicted
        // with Disconnect + ConnDown(Boot). Conns 12 & 13 stay live.
        assert_eq!(mirror.refresh().await, 1);
        assert!(sessions.conn_handle(ConnId(11)).is_none());
        assert!(sessions.conn_handle(ConnId(12)).is_some());
        assert!(sessions.conn_handle(ConnId(13)).is_some());
        assert!(matches!(
            rx_revoked_live.try_recv().unwrap().event,
            OutputEvent::Disconnect { .. }
        ));
        match raw_rx.try_recv() {
            Ok(ToServer::Inbound(WireInbound::ConnDown {
                conn: 11,
                reason: DisconnectKind::Boot,
                ..
            })) => {}
            other => panic!("expected ConnDown(Boot) for conn 11, got {other:?}"),
        }

        // Pass 2 (restart gap): enter gap and delete `h_gap` in the shared
        // store -> conn 12 is evicted locally, gets Disconnect, and its
        // lifecycle custody slot is released. Conn 13 stays live.
        boundary.enter_gap();
        store.token_del(&h_gap).await.unwrap();
        assert_eq!(mirror.refresh().await, 1);
        assert!(sessions.conn_handle(ConnId(12)).is_none());
        assert!(sessions.conn_handle(ConnId(13)).is_some());
        assert!(matches!(
            rx_revoked_gap.try_recv().unwrap().event,
            OutputEvent::Disconnect { .. }
        ));
        assert_eq!(
            lifecycle.lock().unwrap().obligations(),
            0,
            "gap-time eviction must release lifecycle custody slot"
        );
    }

    /// P2-EDGE-9: during a server restart gap (before `resync_boundary` and
    /// `boundary.connect`), `SitebanMirror::refresh` must eject newly
    /// sitebanned AND gap-revoked web connections locally, release their
    /// lifecycle custody, and purge their queued `input_custody` commands so
    /// neither is re-announced or replayed onto the freshly booted world.
    #[tokio::test]
    async fn p2_edge_9_pre_resync_refresh_purges_sitebanned_and_revoked_conns_and_custody() {
        struct StubRevoker {
            conns: Mutex<HashMap<u64, String>>,
        }
        impl controls::WebTokenRevoker for StubRevoker {
            fn revoke_token_hash(&self, token_hash: &str) -> Vec<u64> {
                self.conns
                    .lock()
                    .unwrap()
                    .iter()
                    .filter(|&(_, h)| h == token_hash)
                    .map(|(&c, _)| c)
                    .collect()
            }
            fn forget_conn(&self, conn: u64) {
                self.conns.lock().unwrap().remove(&conn);
            }
            fn live_token_hashes(&self) -> Vec<String> {
                let map = self.conns.lock().unwrap();
                let mut seen = HashSet::new();
                map.values()
                    .filter(|h| seen.insert((*h).clone()))
                    .cloned()
                    .collect()
            }
        }

        let sessions = Arc::new(SessionManager::new());
        let (tx_banned, _rx_banned) = mpsc::channel::<Arc<Envelope>>(8);
        let (tx_revoked, _rx_revoked) = mpsc::channel::<Arc<Envelope>>(8);
        let (tx_good, _rx_good) = mpsc::channel::<Arc<Envelope>>(8);
        sessions.attach(
            ConnectionHandle::new_structured(ConnId(21), addr(99), ansi_caps(true), tx_banned),
            CharKey(201),
            "banned_acct".to_string(),
        );
        sessions.attach(
            ConnectionHandle::new_structured(ConnId(22), addr(100), ansi_caps(true), tx_revoked),
            CharKey(202),
            "revoked_acct".to_string(),
        );
        sessions.attach(
            ConnectionHandle::new_structured(ConnId(23), addr(101), ansi_caps(true), tx_good),
            CharKey(203),
            "good_acct".to_string(),
        );

        let store: Arc<dyn ObjectStore> = Arc::new(mush_store::InMemoryStore::new());
        let now = mush_config::unix_now_s();
        let h_revoked = crate::web_bridge::token_hash("gap-revoked");
        let h_good = crate::web_bridge::token_hash("still-good");
        // Only `h_good` remains in the store; `h_revoked` was revoked during
        // the restart gap and `127.0.0.99` was sitebanned during the gap.
        store
            .token_put(
                h_good.clone(),
                mush_store::TokenRecord {
                    account: "good_acct".to_string(),
                    created: now,
                    expires: now + 3600,
                },
            )
            .await
            .unwrap();
        store.set_ban("127.0.0.99", None, "gap ban").await.unwrap();

        let controls = Arc::new(controls::GatewayControls::default());
        controls.set_web_tokens(Arc::new(StubRevoker {
            conns: Mutex::new(HashMap::from([(22, h_revoked), (23, h_good)])),
        }));

        let input_custody = Arc::new(Mutex::new(InputCustody::default()));
        for (seq, (conn, actor, line)) in [
            (1u64, (21u64, ObjId(201), "banned cmd")),
            (2, (22, ObjId(202), "revoked cmd")),
            (3, (23, ObjId(203), "good cmd")),
        ] {
            let req = GatewayRequest::new(
                1,
                seq,
                GatewayInput::Cmd {
                    conn,
                    actor,
                    line: line.to_string(),
                },
            );
            assert!(matches!(
                input_custody.lock().unwrap().admit(req),
                InputCustodyAdmission::Admitted
            ));
        }

        let (raw_tx, mut raw_rx) = mpsc::unbounded_channel::<ToServer>();
        let (tx, _metrics, lifecycle) = test_tx(raw_tx, usize::MAX, 0);
        for (conn, actor) in [(21u64, ObjId(201)), (22, ObjId(202)), (23, ObjId(203))] {
            lifecycle.lock().unwrap().connections.insert(
                conn,
                ConnectionCustody {
                    actor,
                    phase: LifecyclePhase::Live,
                    restore_linkdead_on_cancel: false,
                },
            );
        }

        // Gateway is in a restart gap (boundary has no current server).
        let boundary = BoundaryHandle::default();
        boundary.enter_gap();
        let mirror = SitebanMirror {
            store,
            guard: Arc::new(IpGuard::new()),
            sessions: Arc::clone(&sessions),
            boundary,
            lifecycle: Arc::clone(&lifecycle),
            input_custody: Arc::clone(&input_custody),
            controls,
            interval: SITEBAN_REFRESH,
        };

        // Pre-resync refresh runs while still in Gap: both conn 21 (sitebanned)
        // and conn 22 (revoked token) are detached locally and purged from
        // lifecycle + input_custody.
        assert_eq!(mirror.refresh().await, 2);
        assert!(sessions.conn_handle(ConnId(21)).is_none());
        assert!(sessions.conn_handle(ConnId(22)).is_none());
        assert!(sessions.conn_handle(ConnId(23)).is_some());
        assert_eq!(lifecycle.lock().unwrap().obligations(), 1);

        // Now run resync_boundary on the fresh server connection: ONLY conn 23
        // is re-announced and ONLY conn 23's queued command is replayed.
        let fresh_conn = Arc::new(BoundaryConn {
            tx,
            pending: SocketGatewayLink::pending_table(),
        });
        let resync = tokio::spawn({
            let fresh_conn = Arc::clone(&fresh_conn);
            let sessions = Arc::clone(&sessions);
            let input_custody = Arc::clone(&input_custody);
            async move { resync_boundary(&fresh_conn, &sessions, &input_custody).await }
        });

        let reannounce = raw_rx.recv().await.expect("ReAnnounce");
        match reannounce {
            ToServer::ReAnnounce(recs) => {
                let ids: Vec<u64> = recs.iter().map(|r| r.conn).collect();
                assert_eq!(ids, vec![23], "banned/revoked conns must not re-announce");
            }
            other => panic!("expected ReAnnounce, got {other:?}"),
        }
        let barrier = raw_rx.recv().await.expect("Barrier");
        assert!(matches!(
            barrier,
            ToServer::Request {
                id: RESYNC_BARRIER_REQUEST_ID,
                req: ServiceReq::Barrier
            }
        ));
        let waiter = fresh_conn
            .pending
            .lock()
            .unwrap()
            .waiters
            .remove(&RESYNC_BARRIER_REQUEST_ID)
            .expect("barrier waiter");
        let _ = waiter.send(ServiceResp::Barrier);
        assert_eq!(resync.await.unwrap().expect("resync ok"), 1);

        let replayed = raw_rx.recv().await.expect("replayed input");
        match replayed {
            ToServer::Input(req) => assert_eq!(req.input.conn(), 23),
            other => panic!("expected replayed Input for conn 23, got {other:?}"),
        }
        assert!(
            raw_rx.try_recv().is_err(),
            "no banned or revoked conn input may be replayed"
        );
    }

    /// `CloseWebSessions` resolution (D4): only the **structured** (web)
    /// connection of a multi-connected character is closed, it receives the
    /// notice, and its `ConnDown` is reported back as inbound; the SSH
    /// connection is untouched.
    #[tokio::test]
    async fn close_web_sessions_drops_only_structured_conns() {
        let sessions = Arc::new(SessionManager::new());
        let char: u64 = 7;

        // One SSH (ANSI) connection and one web (structured) connection on the
        // same character.
        let (ssh_tx, _ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let ssh = ConnectionHandle::new(ConnId(1), addr(1), ansi_caps(false), ssh_tx);
        let (web_tx, mut web_rx) = mpsc::channel::<Arc<Envelope>>(8);
        let web = ConnectionHandle::new_structured(ConnId(2), addr(2), ansi_caps(true), web_tx);
        sessions.attach(ssh, CharKey(char), "boss".to_string());
        sessions.attach(web, CharKey(char), "boss".to_string());

        let (to_server_raw, mut to_server_rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server_tx, _metrics, _lifecycle) = test_tx(to_server_raw, usize::MAX, 0);
        let notice = OutputEvent::Disconnect {
            reason: RichText::tag("system", "log in again"),
        };
        close_web_sessions(
            &sessions,
            &to_server_tx,
            vec![char],
            Some(&notice),
            DetachCause::Booted,
        );

        // The web connection is gone; the SSH connection remains.
        assert!(
            sessions.session_of_conn(ConnId(2)).is_none(),
            "web connection must be detached"
        );
        assert!(
            sessions.session_of_conn(ConnId(1)).is_some(),
            "SSH connection must survive @newpassword logout-everywhere"
        );

        // The notice reached the web connection before it closed.
        let env = web_rx.try_recv().expect("web conn got the notice");
        assert!(matches!(env.event, OutputEvent::Disconnect { .. }));

        // Exactly one ConnDown was reported to the server — for the web conn.
        let msg = to_server_rx.try_recv().expect("a ConnDown was reported");
        match msg {
            ToServer::Inbound(WireInbound::ConnDown { conn, reason, .. }) => {
                assert_eq!(conn, 2);
                assert_eq!(reason, DisconnectKind::Boot);
            }
            other => panic!("expected ConnDown for the web conn, got {other:?}"),
        }
        assert!(
            to_server_rx.try_recv().is_err(),
            "only the structured conn should be reported"
        );
    }

    /// Reverse slow-client control is an unclean detach: the last connection
    /// must become link-dead (retaining its resume ring) and report `Lost`, not
    /// be locally destroyed as `Booted`. Its eventual `SessionGone` also
    /// releases the bounded lifecycle obligation.
    #[tokio::test]
    async fn reverse_slow_client_detach_is_linkdead_then_session_gone() {
        let sessions = Arc::new(SessionManager::with_config(SessionConfig {
            linkdead_grace: Duration::ZERO,
            ..SessionConfig::default()
        }));
        let actor = ObjId(7);
        let (web_tx, _web_rx) = mpsc::channel::<Arc<Envelope>>(8);
        let web = ConnectionHandle::new_structured(ConnId(1), addr(1), ansi_caps(true), web_tx);
        let (sess, _) = sessions.attach(web, char_key(actor), "boss".to_string());

        let (to_server_raw, mut to_server_rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server_tx, _metrics, lifecycle) = test_tx(to_server_raw, 1, 0);
        lifecycle.lock().unwrap().connections.insert(
            1,
            ConnectionCustody {
                actor,
                phase: LifecyclePhase::Live,
                restore_linkdead_on_cancel: false,
            },
        );

        detach_one_conn(&sessions, &to_server_tx, 1, DetachCause::SlowClient);

        assert!(sessions.session_of_conn(ConnId(1)).is_none());
        assert_eq!(
            sessions.session_of_char(char_key(actor)),
            Some(sess),
            "the resumable session must survive its last slow connection"
        );
        assert!(matches!(
            to_server_rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::ConnDown {
                conn: 1,
                actor: reported_actor,
                reason: DisconnectKind::Lost,
            })) if reported_actor == actor
        ));
        assert_eq!(
            lifecycle.lock().unwrap().obligations(),
            1,
            "ConnDown(Lost) converts connection custody into expiry custody"
        );

        let expiry = tokio::time::timeout(Duration::from_secs(1), to_server_rx.recv())
            .await
            .expect("zero-grace reaper must run")
            .expect("reaper boundary remains live");
        assert!(matches!(
            expiry,
            ToServer::Inbound(WireInbound::SessionGone {
                actor: reported_actor,
            }) if reported_actor == actor
        ));
        assert!(sessions.session_of_char(char_key(actor)).is_none());
        assert_eq!(
            lifecycle.lock().unwrap().obligations(),
            0,
            "SessionGone releases the delayed lifecycle obligation"
        );
    }

    /// One SSH connection attached for `actor`, with its lifecycle custody
    /// live as a `ConnUp` leaves it. The receiver is the transport's queue.
    fn one_live_ssh_conn(
        sessions: &SessionManager,
        lifecycle: &Mutex<LifecycleCustody>,
        conn: u64,
        actor: ObjId,
    ) -> (mush_session::SessId, mpsc::Receiver<Arc<OutputEvent>>) {
        let (tx, rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(conn), addr(1), ansi_caps(false), tx);
        let (sess, _) = sessions.attach(handle, char_key(actor), "alice".to_string());
        lifecycle.lock().unwrap().connections.insert(
            conn,
            ConnectionCustody {
                actor,
                phase: LifecyclePhase::Live,
                restore_linkdead_on_cancel: false,
            },
        );
        (sess, rx)
    }

    /// The transport's own teardown, as `GameBridge::disconnect_with` runs it
    /// when a pump ends: detach as `Lost`, then say so.
    fn transport_detaches_as_lost(
        sessions: &SessionManager,
        to_server_tx: &ToServerTx,
        conn: u64,
        actor: ObjId,
    ) {
        assert!(matches!(
            sessions.detach(ConnId(conn), DetachReason::Lost),
            Some(DetachOutcome::Linkdead { .. })
        ));
        assert!(to_server_tx.send(ToServer::Inbound(WireInbound::ConnDown {
            conn,
            actor,
            reason: DisconnectKind::Lost,
        })));
    }

    fn drain(rx: &mut mpsc::UnboundedReceiver<ToServer>) -> Vec<ToServer> {
        std::iter::from_fn(|| rx.try_recv().ok()).collect()
    }

    /// `@boot` in split mode when the booted transport moved first
    /// (docs/flaky-tests.md row 24). The SSH pump ends on the boot's
    /// Disconnect on its own task and detaches as `Lost`; if that lands before
    /// the gateway reads the server's `CloseSession`, the session is link-dead
    /// and holds no connection when the boot closes it.
    ///
    /// The gateway then has no `ConnDown(Boot)` to report: `Lost` is all the
    /// server hears for the connection, which is why the server ends a boot
    /// from its own record. What the gateway does owe is the `SessionGone` of
    /// the session it just dropped. Before the fix it said nothing: the
    /// reaper armed for the session found none, and the actor's expiry slot
    /// was held until they logged in again.
    #[tokio::test]
    async fn a_boot_of_a_session_whose_transport_detached_first_reports_session_gone() {
        let sessions = Arc::new(SessionManager::new());
        let actor = ObjId(7);
        let (to_server_raw, mut to_server_rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server_tx, _metrics, lifecycle) = test_tx(to_server_raw, 4, 0);
        let (sess, _transport) = one_live_ssh_conn(&sessions, &lifecycle, 1, actor);

        transport_detaches_as_lost(&sessions, &to_server_tx, 1, actor);
        assert!(
            sessions.is_linkdead(sess),
            "the transport left it link-dead"
        );
        assert_eq!(
            lifecycle.lock().unwrap().obligations(),
            1,
            "the lost connection's slot became the session's expiry slot"
        );

        close_char_sessions(
            &sessions,
            &to_server_tx,
            u64::from(actor.0),
            DetachCause::Booted,
        );

        assert!(
            sessions.session_of_char(char_key(actor)).is_none(),
            "a boot closes the session: there is nothing left to resume"
        );
        let sent = drain(&mut to_server_rx);
        assert!(
            matches!(
                sent.as_slice(),
                [
                    ToServer::Inbound(WireInbound::ConnDown {
                        conn: 1,
                        actor: down,
                        reason: DisconnectKind::Lost,
                    }),
                    ToServer::Inbound(WireInbound::SessionGone { actor: gone }),
                ] if *down == actor && *gone == actor
            ),
            "the transport's own Lost, then the dropped session's SessionGone, and no \
             ConnDown(Boot) for a connection the boot did not close: {sent:?}"
        );
        assert_eq!(
            lifecycle.lock().unwrap().obligations(),
            0,
            "the SessionGone releases the expiry slot"
        );
        assert!(
            sessions
                .take_expired(Instant::now() + Duration::from_secs(3600))
                .is_empty(),
            "no session is left for the reaper to expire"
        );
    }

    /// The ordinary boot, pinned beside the raced one: a session with a live
    /// connection reports that connection as `ConnDown(Boot)` and says no
    /// `SessionGone` (the last clean `ConnDown` is the whole disconnect).
    #[tokio::test]
    async fn a_boot_of_a_live_session_reports_each_connection_and_no_session_gone() {
        let sessions = Arc::new(SessionManager::new());
        let actor = ObjId(7);
        let (to_server_raw, mut to_server_rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server_tx, _metrics, lifecycle) = test_tx(to_server_raw, 4, 0);
        let (_sess, mut transport) = one_live_ssh_conn(&sessions, &lifecycle, 1, actor);

        close_char_sessions(
            &sessions,
            &to_server_tx,
            u64::from(actor.0),
            DetachCause::Booted,
        );

        assert!(sessions.session_of_char(char_key(actor)).is_none());
        let sent = drain(&mut to_server_rx);
        assert!(
            matches!(
                sent.as_slice(),
                [ToServer::Inbound(WireInbound::ConnDown {
                    conn: 1,
                    actor: down,
                    reason: DisconnectKind::Boot,
                })] if *down == actor
            ),
            "one ConnDown(Boot) and nothing else: {sent:?}"
        );
        assert_eq!(lifecycle.lock().unwrap().obligations(), 0);
        assert!(
            matches!(
                transport.try_recv(),
                Err(mpsc::error::TryRecvError::Disconnected)
            ),
            "the handle was dropped, which is what closes the transport"
        );
    }

    /// What a boot must not change: a transport that ended on a Disconnect
    /// for any other reason (a gateway drain, a slow-client close) leaves its
    /// session link-dead for a resume, and a slow-client `CloseSession` for a
    /// session that is already link-dead closes nothing and reports nothing.
    #[tokio::test]
    async fn a_slow_client_close_of_a_link_dead_session_leaves_it_to_resume() {
        let sessions = Arc::new(SessionManager::new());
        let actor = ObjId(7);
        let (to_server_raw, mut to_server_rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server_tx, _metrics, lifecycle) = test_tx(to_server_raw, 4, 0);
        let (sess, _transport) = one_live_ssh_conn(&sessions, &lifecycle, 1, actor);

        transport_detaches_as_lost(&sessions, &to_server_tx, 1, actor);
        drop(drain(&mut to_server_rx));

        close_char_sessions(
            &sessions,
            &to_server_tx,
            u64::from(actor.0),
            DetachCause::SlowClient,
        );

        assert_eq!(
            sessions.session_of_char(char_key(actor)),
            Some(sess),
            "the link-dead session is still there to resume"
        );
        assert!(sessions.is_linkdead(sess));
        let sent = drain(&mut to_server_rx);
        assert!(sent.is_empty(), "nothing is reported: {sent:?}");
        assert_eq!(
            lifecycle.lock().unwrap().obligations(),
            1,
            "its expiry slot is still owed, to the reaper"
        );
    }

    /// F3 (no hang on mid-request teardown): a service request parked in the
    /// pending table must resolve to `None` — not block forever — when the
    /// boundary tears down (the reader raises `down` and drops every waiter)
    /// before the server ever replies. This is the `@newpassword` Barrier /
    /// CreatePlayer / `InInputContext`-probe-during-a-server-crash case.
    #[tokio::test(start_paused = true)]
    async fn boundary_teardown_fails_inflight_request() {
        // A live receiver so the request's `to_server` send succeeds and the
        // waiter actually parks (a dead receiver would fail fast without ever
        // parking, testing nothing).
        let (tx, _rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = test_link(tx, Arc::clone(&pending));

        // Park a request; nobody will ever send its Reply.
        let fut = link.request(ServiceReq::Barrier);
        assert_eq!(
            pending.lock().unwrap().waiters.len(),
            1,
            "the request must have parked a waiter"
        );

        // The reader's teardown drain (EOF / error / Bye): raise `down` and drop
        // every parked sender.
        {
            let mut p = pending.lock().unwrap();
            p.down = true;
            p.waiters.clear();
        }

        // The parked request resolves to None instead of hanging.
        let res = tokio::time::timeout(Duration::from_secs(5), fut)
            .await
            .expect("the request must not hang past the boundary teardown");
        assert!(res.is_none(), "a torn-down request must resolve to None");
    }

    /// A reconnect is not player-ready at Hello. The supervisor must first
    /// enqueue the full held roster and then cross an exact barrier on that
    /// SAME FIFO boundary; only that result permits publishing "Reconnected".
    #[tokio::test]
    async fn resync_orders_full_roster_before_readiness_barrier() {
        let sessions = Arc::new(SessionManager::new());
        let (output_tx, _output_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(77), addr(7), ansi_caps(false), output_tx);
        sessions.attach(handle, CharKey(42), "boss".to_string());
        // Doc 44 unit MW.24: an exec in flight for an offline character. It is
        // in no session, so not in the roster; it is announced again as bare.
        let (exec_tx, _exec_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        assert!(sessions.attach_bare(
            ConnectionHandle::new(ConnId(78), addr(8), ansi_caps(true), exec_tx),
            CharKey(43),
        ));

        let (raw_tx, mut raw_rx) = mpsc::unbounded_channel::<ToServer>();
        let (tx, _metrics, _lifecycle) = test_tx(raw_tx, usize::MAX, 0);
        let pending = SocketGatewayLink::pending_table();
        let conn = Arc::new(BoundaryConn {
            tx,
            pending: Arc::clone(&pending),
        });

        let input_custody = Arc::new(Mutex::new(InputCustody::default()));
        let later = GatewayRequest::new(
            91,
            2,
            GatewayInput::Cmd {
                conn: 77,
                actor: ObjId(42),
                line: "second".to_string(),
            },
        );
        let earlier = GatewayRequest::new(
            91,
            1,
            GatewayInput::Cmd {
                conn: 77,
                actor: ObjId(42),
                line: "first".to_string(),
            },
        );
        {
            let mut custody = input_custody.lock().unwrap();
            assert_eq!(
                custody.admit(later.clone()),
                InputCustodyAdmission::Admitted
            );
            assert_eq!(
                custody.admit(earlier.clone()),
                InputCustodyAdmission::Admitted
            );
        }

        let resync = tokio::spawn({
            let conn = Arc::clone(&conn);
            let sessions = Arc::clone(&sessions);
            let input_custody = Arc::clone(&input_custody);
            async move { resync_boundary(&conn, &sessions, &input_custody).await }
        });

        match raw_rx.recv().await.expect("resync emitted its roster") {
            ToServer::ReAnnounce(recs) => {
                assert_eq!(recs.len(), 1);
                assert_eq!(recs[0].conn, 77);
                assert_eq!(recs[0].actor, ObjId(42));
            }
            other => panic!("expected ReAnnounce first, got {other:?}"),
        }
        assert_eq!(
            raw_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::BareUp {
                conn: 78,
                actor: ObjId(43),
            })),
            "the bare connection is bound again behind the roster and ahead of the barrier"
        );
        let barrier_id = match raw_rx.recv().await.expect("resync emitted its barrier") {
            ToServer::Request {
                id,
                req: ServiceReq::Barrier,
            } => id,
            other => panic!("expected Barrier second, got {other:?}"),
        };
        assert_eq!(barrier_id, RESYNC_BARRIER_REQUEST_ID);
        assert!(
            !resync.is_finished(),
            "Hello + roster enqueue must not be mistaken for world readiness"
        );

        let waiter = pending
            .lock()
            .unwrap()
            .waiters
            .remove(&barrier_id)
            .expect("resync barrier parked one exact waiter");
        waiter.send(ServiceResp::Barrier).unwrap();
        assert_eq!(
            raw_rx.recv().await,
            Some(ToServer::Input(earlier)),
            "oldest accepted request replays immediately after readiness"
        );
        assert_eq!(
            raw_rx.recv().await,
            Some(ToServer::Input(later)),
            "restart replay preserves the gateway FIFO"
        );
        assert_eq!(resync.await.unwrap(), Ok(1));
    }

    /// An alive IPC socket with a wedged world must not strand the supervisor
    /// gap forever. The bounded wait fails the resync attempt, after which the
    /// supervisor closes that boundary and its ordinary teardown drain releases
    /// the one parked correlation waiter.
    #[tokio::test(start_paused = true)]
    async fn resync_readiness_barrier_times_out_and_teardown_drains_waiter() {
        let sessions = Arc::new(SessionManager::new());
        let (raw_tx, mut raw_rx) = mpsc::unbounded_channel::<ToServer>();
        let (tx, _metrics, _lifecycle) = test_tx(raw_tx, usize::MAX, 0);
        let pending = SocketGatewayLink::pending_table();
        let conn = Arc::new(BoundaryConn {
            tx,
            pending: Arc::clone(&pending),
        });

        let resync = tokio::spawn({
            let conn = Arc::clone(&conn);
            let sessions = Arc::clone(&sessions);
            let input_custody = Arc::new(Mutex::new(InputCustody::default()));
            async move { resync_boundary(&conn, &sessions, &input_custody).await }
        });
        assert!(matches!(
            raw_rx.recv().await,
            Some(ToServer::ReAnnounce(recs)) if recs.is_empty()
        ));
        assert!(matches!(
            raw_rx.recv().await,
            Some(ToServer::Request {
                id: RESYNC_BARRIER_REQUEST_ID,
                req: ServiceReq::Barrier,
            })
        ));

        tokio::time::advance(RESYNC_TIMEOUT).await;
        let err = resync
            .await
            .unwrap()
            .expect_err("a wedged readiness barrier must time out");
        assert!(err.contains("did not cross"));
        assert_eq!(
            pending.lock().unwrap().waiters.len(),
            1,
            "the exact waiter remains owned by this boundary until teardown"
        );

        // Mirror gateway_reader teardown after the keeper fires `close`.
        let dropped = {
            let mut p = pending.lock().unwrap();
            p.down = true;
            p.capacity_warned = false;
            p.waiters.drain().count()
        };
        assert_eq!(dropped, 1);
        assert!(pending.lock().unwrap().waiters.is_empty());
    }

    /// A request issued *after* the boundary has already gone down must fail
    /// fast (never park), closing the race where the reader drains the table
    /// between a request's `down` check and its insert.
    #[tokio::test]
    async fn request_after_boundary_down_fails_fast() {
        let (tx, mut rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        pending.lock().unwrap().down = true;
        let link = test_link(tx, Arc::clone(&pending));

        let res = link
            .request(ServiceReq::NameFree { name: "x".into() })
            .await;
        assert!(res.is_none(), "a request past a down boundary must be None");
        assert!(
            pending.lock().unwrap().waiters.is_empty(),
            "no waiter should have parked on a down boundary"
        );
        assert!(
            rx.try_recv().is_err(),
            "nothing should have been queued to the writer for a down boundary"
        );
    }

    /// Correlation ids are never allowed to wrap and alias a still-live
    /// waiter. Once the process-local id space is exhausted, requests fail
    /// closed before reserving custody or emitting a wire frame.
    #[tokio::test]
    async fn service_request_id_exhaustion_fails_before_enqueue() {
        let (tx, mut rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = test_link(tx, Arc::clone(&pending));
        link.next_id.store(u64::MAX, Ordering::Relaxed);

        assert_eq!(
            link.request(ServiceReq::Barrier).await,
            Some(ServiceResp::Unavailable)
        );
        assert!(pending.lock().unwrap().waiters.is_empty());
        assert!(rx.try_recv().is_err());
    }

    /// Correlated requests have their own hard custody ceiling. Reaching it
    /// refuses the next request with a typed Busy response *before* a waiter or
    /// must-deliver wire frame is created; releasing one slot admits the next
    /// request normally and its exact reply still resolves the parked waiter.
    #[tokio::test]
    async fn service_request_waiters_are_bounded_and_refused_before_enqueue() {
        let (tx, mut rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = test_link(tx, Arc::clone(&pending));
        let mut held_receivers = Vec::with_capacity(MAX_IN_FLIGHT_SERVICE_REQUESTS);
        {
            let mut p = pending.lock().unwrap();
            for id in 0..MAX_IN_FLIGHT_SERVICE_REQUESTS as u64 {
                let (reply, receiver) = oneshot::channel();
                p.waiters.insert(id, reply);
                held_receivers.push(receiver);
            }
        }

        assert_eq!(
            link.request(ServiceReq::Barrier).await,
            Some(ServiceResp::Busy),
            "the request above the ceiling must be refused explicitly"
        );
        assert_eq!(
            pending.lock().unwrap().waiters.len(),
            MAX_IN_FLIGHT_SERVICE_REQUESTS,
            "Busy refusal must not grow waiter custody"
        );
        assert!(
            rx.try_recv().is_err(),
            "a request refused before custody must not create a wire frame"
        );

        // The Busy attempt consumed correlation id 1 before custody refused it,
        // so release the allocator's CURRENT next id. Freeing some other slot
        // would correctly exercise the duplicate-id refusal instead.
        let next_id = link.next_id.load(Ordering::Relaxed);
        pending.lock().unwrap().waiters.remove(&next_id);
        let admitted = link.request(ServiceReq::Barrier);
        let id = match rx.try_recv().expect("admitted request was enqueued") {
            ToServer::Request {
                id,
                req: ServiceReq::Barrier,
            } => id,
            other => panic!("expected a Barrier request, got {other:?}"),
        };
        let waiter = pending
            .lock()
            .unwrap()
            .waiters
            .remove(&id)
            .expect("the admitted request parked a waiter");
        waiter.send(ServiceResp::Barrier).unwrap();
        assert_eq!(admitted.await, Some(ServiceResp::Barrier));
        assert!(
            pending.lock().unwrap().waiters.len() < MAX_IN_FLIGHT_SERVICE_REQUESTS,
            "resolved requests release custody"
        );
    }

    // ---- M18 gateway->server input-shed --------------------------------------

    fn cmd(actor: ObjId, line: &str) -> ToServer {
        ToServer::Inbound(WireInbound::Cmd {
            conn: 1,
            actor,
            line: line.to_string(),
        })
    }

    fn query(actor: ObjId) -> ToServer {
        ToServer::Inbound(WireInbound::Query {
            conn: 1,
            actor,
            id: 9,
            name: "who".into(),
            args: serde_json::json!({}),
        })
    }

    /// The input-shed (M18): with the `to_server` gauge at/over cap, `Cmd` and
    /// `Query` shed. A ConnUp reserved *before* the crossing and all teardown /
    /// admitted-service frames remain must-deliver, while a brand-new ConnUp is
    /// refused at the pre-custody admission point.
    #[tokio::test]
    async fn input_shed_drops_cmd_query_but_never_must_deliver() {
        let sessions = Arc::new(SessionManager::new());
        let (link, mut rx, metrics) = shedding_link_at_depth(Arc::clone(&sessions), 8, 7);
        let actor = ObjId(7);

        // Reserve while there is room, then let unrelated must-deliver work
        // take the writer gauge to the cap. The reservation is the admission
        // boundary: its eventual ConnUp may no longer be shed.
        assert_eq!(
            link.try_reserve_connection(1, actor),
            ConnectionAdmission::Reserved
        );
        assert!(
            link.to_server(ToServer::Control(mush_core::ControlMsg::Dump))
                .await
        );

        // A Cmd at/over cap is shed: Shed outcome, counter bump, nothing queued.
        assert_eq!(
            link.to_server_input(cmd(actor, "say hi")).await,
            InputSend::Shed
        );
        assert_eq!(metrics.ipc_frames_shed_total(), 1);
        // `to_server` surfaces the shed as `false` (→ bridge "busy" notice).
        assert!(!link.to_server(cmd(actor, "say hi")).await);
        assert_eq!(metrics.ipc_frames_shed_total(), 2);
        // A Query is shed too (silent at the bridge, but counted here).
        assert_eq!(link.to_server_input(query(actor)).await, InputSend::Shed);
        assert_eq!(metrics.ipc_frames_shed_total(), 3);
        assert!(matches!(rx.try_recv(), Ok(ToServer::Control(_))));
        assert!(rx.try_recv().is_err(), "shed frames must never enqueue");

        // The already-reserved ConnUp and its teardown STILL enqueue at/over
        // cap. ConnUp remains before ConnDown in the single FIFO.
        assert!(
            link.to_server(ToServer::Inbound(WireInbound::ConnUp {
                conn: 1,
                actor,
                caps_structured: false,
                from_linkdead: false,
            }))
            .await
        );
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::ConnUp { .. }))
        ));
        assert!(
            link.to_server(ToServer::Inbound(WireInbound::ConnDown {
                conn: 1,
                actor,
                reason: DisconnectKind::Lost,
            }))
            .await
        );
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::ConnDown { .. }))
        ));

        // New lifecycle custody is refused before local session mutation once
        // the queue is full; no must-deliver frame has been created or dropped.
        assert_eq!(
            link.try_reserve_connection(2, ObjId(8)),
            ConnectionAdmission::Busy
        );

        // A ServiceReq (CreatePlayer) is must-deliver: it enqueues synchronously
        // even over cap (a dropped ServiceReq would hang its oneshot — I1).
        let fut = link.request(ServiceReq::CreatePlayer {
            name: "neo".into(),
            account: None,
        });
        assert!(matches!(rx.try_recv(), Ok(ToServer::Request { .. })));
        drop(fut); // never resolves (no reply); we only assert it enqueued.

        // The shed counter never moved for the must-deliver frames.
        assert_eq!(metrics.ipc_frames_shed_total(), 3);
    }

    /// Live connections plus delayed link-dead cleanup share one hard custody
    /// budget. Reservations allocate no wire frame, and the first request over
    /// the cap is refused before a caller can mutate its SessionManager.
    #[test]
    fn lifecycle_obligations_are_bounded_before_session_custody() {
        let sessions = Arc::new(SessionManager::new());
        let (link, mut rx, _metrics) = shedding_link_at_depth(sessions, 4, 0);

        for conn in 1..=4 {
            assert_eq!(
                link.try_reserve_connection(conn, ObjId(conn as u32)),
                ConnectionAdmission::Reserved
            );
        }
        assert_eq!(
            link.try_reserve_connection(5, ObjId(5)),
            ConnectionAdmission::Busy
        );
        assert!(
            rx.try_recv().is_err(),
            "reservations must not create lifecycle frames"
        );

        link.cancel_connection_reservation(1);
        assert_eq!(
            link.try_reserve_connection(5, ObjId(5)),
            ConnectionAdmission::Reserved,
            "canceling unused custody must make exactly one slot available"
        );
    }

    /// The failure this converts away. Lifecycle custody is shared by every
    /// connection-owning task in the gateway, so `.expect("... poisoned")` on
    /// it meant one task's panic became a panic on *every* other connection's
    /// next reserve/attach/teardown — under D1, the SSH sessions the fork
    /// exists to hold across a server restart. Recovery keeps the custody the
    /// panicking task left and lets everyone else through.
    #[test]
    fn a_poisoned_lifecycle_table_keeps_every_other_connection_alive() {
        let (tx, mut rx) = mpsc::unbounded_channel();
        let (to_server, _metrics, lifecycle) = test_tx(tx, 8, 0);
        assert_eq!(
            to_server.try_reserve_connection(1, ObjId(1)),
            ConnectionAdmission::Reserved
        );

        crate::poison::tests::poison(&lifecycle);

        assert_eq!(
            to_server.try_reserve_connection(1, ObjId(1)),
            ConnectionAdmission::Busy,
            "the reservation the panicking task left is still held, not forgotten"
        );
        assert_eq!(
            to_server.try_reserve_connection(2, ObjId(2)),
            ConnectionAdmission::Reserved,
            "an unrelated connection still gets in over a poisoned table"
        );
        to_server.cancel_connection_reservation(1);
        assert_eq!(
            to_server.try_reserve_connection(1, ObjId(1)),
            ConnectionAdmission::Reserved,
            "and teardown still releases custody"
        );
        assert!(
            rx.try_recv().is_err(),
            "reservations must not create lifecycle frames"
        );
    }

    /// The same proof for the boundary handle, which the supervisor swaps on
    /// every server restart while the reader loop reads it. A poisoning here
    /// used to make the restart gap unrecoverable: `connect` could not install
    /// the new boundary and `current` could not read it.
    #[test]
    fn a_poisoned_boundary_handle_still_swaps_the_boundary() {
        let (tx, _rx) = mpsc::unbounded_channel();
        let (to_server, _metrics, _lifecycle) = test_tx(tx, 8, 0);
        let handle = BoundaryHandle::default();
        let conn = Arc::new(BoundaryConn {
            tx: to_server,
            pending: SocketGatewayLink::pending_table(),
        });
        handle.connect(Arc::clone(&conn));

        crate::poison::tests::poison(&handle.inner);

        assert!(
            handle.current().is_some(),
            "the boundary the panicking task left is still readable"
        );
        handle.enter_gap();
        assert!(handle.current().is_none(), "the restart gap still opens");
        handle.connect(conn);
        assert!(
            handle.current().is_some(),
            "and the reconnect still installs the fresh boundary"
        );
    }

    /// A failed fence can wake before the supervisor consumes reader exit.
    /// The connection-local down marker must already protect live transports.
    #[test]
    fn reader_down_is_a_restart_before_the_supervisor_enters_the_gap() {
        let (tx, _rx) = mpsc::unbounded_channel();
        let (to_server, _metrics, _lifecycle) = test_tx(tx, 8, 0);
        let handle = BoundaryHandle::default();
        let conn = Arc::new(BoundaryConn {
            tx: to_server,
            pending: SocketGatewayLink::pending_table(),
        });
        handle.connect(Arc::clone(&conn));
        assert!(!handle.is_restarting());
        conn.pending.lock().unwrap().down = true;
        assert!(!handle.restarting.load(Ordering::SeqCst));
        assert!(handle.is_restarting());
        handle.enter_gap();
        assert!(handle.is_restarting());
    }

    #[tokio::test]
    async fn failed_reply_waits_for_supervisor_recovery_and_remembers_a_fast_restart() {
        let (tx, _rx) = mpsc::unbounded_channel();
        let link = Arc::new(test_link(tx, SocketGatewayLink::pending_table()));
        let generation = link.recovery_generation();
        let waiting = tokio::spawn({
            let link = Arc::clone(&link);
            async move { link.wait_for_recovery(generation).await }
        });
        tokio::task::yield_now().await;
        assert!(
            !waiting.is_finished(),
            "an unavailable fence can precede EOF"
        );
        let current = link.boundary.current().unwrap();
        link.boundary.enter_gap();
        link.boundary.connect(current);
        assert!(!link.is_restarting(), "the new boundary is already serving");
        assert!(waiting.await.unwrap());
        assert!(link.wait_for_recovery(generation).await);
    }

    #[tokio::test(start_paused = true)]
    async fn failed_reply_recovery_wait_is_bounded_for_a_live_producer() {
        let (tx, _rx) = mpsc::unbounded_channel();
        let link = test_link(tx, SocketGatewayLink::pending_table());
        let start = tokio::time::Instant::now();
        assert!(!link.wait_for_recovery(link.recovery_generation()).await);
        assert_eq!(start.elapsed(), Duration::from_secs(2));
    }

    /// Losing the last connection converts its slot into a link-dead cleanup
    /// obligation. It is not reusable by an unrelated actor until SessionGone,
    /// while the same actor may reconnect by converting that exact slot back.
    #[tokio::test]
    async fn linkdead_cleanup_holds_lifecycle_capacity_until_session_gone() {
        let sessions = Arc::new(SessionManager::new());
        let (link, mut rx, _metrics) = shedding_link_at_depth(sessions, 1, 0);
        let actor = ObjId(7);

        assert_eq!(
            link.try_reserve_connection(1, actor),
            ConnectionAdmission::Reserved
        );
        assert!(
            link.to_server(ToServer::Inbound(WireInbound::ConnUp {
                conn: 1,
                actor,
                caps_structured: false,
                from_linkdead: false,
            }))
            .await
        );
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::ConnUp { .. }))
        ));
        link.boundary
            .current()
            .expect("test boundary")
            .tx
            .depth
            .fetch_sub(1, Ordering::Relaxed);

        assert!(
            link.to_server(ToServer::Inbound(WireInbound::ConnDown {
                conn: 1,
                actor,
                reason: DisconnectKind::Lost,
            }))
            .await
        );
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::ConnDown { .. }))
        ));
        link.boundary
            .current()
            .expect("test boundary")
            .tx
            .depth
            .fetch_sub(1, Ordering::Relaxed);

        assert_eq!(
            link.try_reserve_connection(2, ObjId(8)),
            ConnectionAdmission::Busy,
            "an unrelated actor cannot consume pending cleanup custody"
        );
        assert_eq!(
            link.try_reserve_connection(2, actor),
            ConnectionAdmission::Reserved,
            "the link-dead actor may convert its own obligation into reconnect custody"
        );
        link.cancel_connection_reservation(2);

        assert!(
            link.to_server(ToServer::Inbound(WireInbound::SessionGone { actor }))
                .await
        );
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::SessionGone { .. }))
        ));
        link.boundary
            .current()
            .expect("test boundary")
            .tx
            .depth
            .fetch_sub(1, Ordering::Relaxed);
        assert_eq!(
            link.try_reserve_connection(3, ObjId(8)),
            ConnectionAdmission::Reserved,
            "SessionGone releases the cleanup slot"
        );
    }

    /// A transport can disappear while the supervisor has removed the old
    /// boundary. ReAnnounce will omit it, so no wire frame is needed, but the
    /// restart-surviving custody ledger must still observe both loss and expiry.
    #[tokio::test]
    async fn lifecycle_teardown_during_restart_gap_does_not_leak_custody() {
        let (tx, mut rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = test_link(tx, pending);
        let actor = ObjId(7);

        assert_eq!(
            link.try_reserve_connection(1, actor),
            ConnectionAdmission::Reserved
        );
        assert!(
            link.to_server(ToServer::Inbound(WireInbound::ConnUp {
                conn: 1,
                actor,
                caps_structured: false,
                from_linkdead: false,
            }))
            .await
        );
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::ConnUp { .. }))
        ));

        link.boundary.enter_gap();
        assert!(
            !link
                .to_server(ToServer::Inbound(WireInbound::ConnDown {
                    conn: 1,
                    actor,
                    reason: DisconnectKind::Lost,
                }))
                .await
        );
        assert_eq!(link.lifecycle.lock().unwrap().obligations(), 1);

        assert!(
            !link
                .to_server(ToServer::Inbound(WireInbound::SessionGone { actor }))
                .await
        );
        assert_eq!(link.lifecycle.lock().unwrap().obligations(), 0);
        assert!(
            rx.try_recv().is_err(),
            "gap-time teardown has no stale writer"
        );
    }

    /// A flood-exempt connection's input gets one bounded extra burst window,
    /// but cannot grow the physically unbounded must-deliver FIFO forever.
    #[tokio::test]
    async fn flood_exempt_input_has_a_bounded_burst_window() {
        let sessions = Arc::new(SessionManager::new());
        let actor = ObjId(7);
        sessions.set_flood_exempt(char_key(actor), true);
        let (link, mut rx, metrics) = shedding_link(Arc::clone(&sessions), 8);

        // Over cap, but flood-exempt → enqueued, not shed.
        assert_eq!(
            link.to_server_input(cmd(actor, "pasted line")).await,
            InputSend::Sent
        );
        assert_eq!(metrics.ipc_frames_shed_total(), 0);
        assert!(matches!(
            rx.try_recv(),
            Ok(ToServer::Input(GatewayRequest {
                input: GatewayInput::Cmd { .. },
                ..
            }))
        ));

        let (bounded, mut bounded_rx, metrics) = shedding_link_at_depth(
            Arc::clone(&sessions),
            8,
            (8 * INPUT_CONTEXT_QUEUE_MULTIPLIER) as u64,
        );
        assert_eq!(
            bounded.to_server_input(cmd(actor, "too much paste")).await,
            InputSend::Shed
        );
        assert_eq!(metrics.ipc_frames_shed_total(), 1);
        assert!(bounded_rx.try_recv().is_err());
    }

    #[tokio::test]
    async fn flood_exempt_burst_is_restricted_to_cmd_only() {
        let sessions = Arc::new(SessionManager::new());
        let actor = ObjId(7);
        sessions.set_flood_exempt(char_key(actor), true);
        let (link, mut rx, metrics) = shedding_link(Arc::clone(&sessions), 8);

        // Query, Invoke, and Action are never flood-exempt and shed at cap.
        let query = ToServer::Inbound(WireInbound::Query {
            conn: 4,
            actor,
            id: 1,
            name: "who".into(),
            args: serde_json::json!({}),
        });
        assert_eq!(link.to_server_input(query).await, InputSend::Shed);

        let invoke = ToServer::Inbound(WireInbound::Invoke {
            conn: 4,
            actor,
            id: 2,
            request: mush_proto::InvokeRequest::Mind(mush_proto::MindRequest::List {}),
        });
        assert_eq!(link.to_server_input(invoke).await, InputSend::Shed);

        let action = GatewayAction {
            conn: 4,
            actor,
            offered_action: mush_core::ActionOfferId(mush_ipc::CanonicalHash::from_bytes([1; 32])),
            subject: mush_core::PerceivedRef::SelfActor,
            targets: vec![],
            parameters: serde_json::json!({}),
        };
        assert_eq!(
            link.classify_input(GatewayInput::Action(Box::new(action))),
            InputSend::Shed
        );
        assert_eq!(metrics.ipc_frames_shed_total(), 3);
        assert!(rx.try_recv().is_err());
    }

    #[tokio::test]
    async fn composing_and_respond_shed_at_cap_and_validate_bounds() {
        let sessions = Arc::new(SessionManager::new());
        let actor = ObjId(7);
        sessions.set_flood_exempt(char_key(actor), true);

        // At cap: both Composing and Respond must shed even when actor is flood-exempt.
        let (full, mut full_rx, full_metrics) = shedding_link(Arc::clone(&sessions), 8);
        assert_eq!(
            full.to_server_input(ToServer::Inbound(WireInbound::Composing {
                conn: 4,
                actor,
                active: true,
            }))
            .await,
            InputSend::Shed
        );
        assert_eq!(
            full.to_server_input(ToServer::Inbound(WireInbound::Respond {
                epoch: "e-1".to_string(),
                conn: 4,
                actor,
                id: 1,
                choice: mush_proto::RespondChoice::Cancel,
            }))
            .await,
            InputSend::Shed
        );
        assert_eq!(full_metrics.ipc_frames_shed_total(), 2);
        assert!(full_rx.try_recv().is_err());

        // Under cap: valid Composing/Respond pass, oversized Respond sheds.
        let (open, mut open_rx, open_metrics) = shedding_link_at_depth(sessions, 8, 0);
        assert_eq!(
            open.to_server_input(ToServer::Inbound(WireInbound::Composing {
                conn: 4,
                actor,
                active: true,
            }))
            .await,
            InputSend::Sent
        );
        assert!(matches!(
            open_rx.try_recv(),
            Ok(ToServer::Inbound(WireInbound::Composing {
                active: true,
                ..
            }))
        ));
        assert_eq!(
            open.to_server_input(ToServer::Inbound(WireInbound::Respond {
                epoch: "x".repeat(mush_ipc::MAX_RESPOND_EPOCH_BYTES + 1),
                conn: 4,
                actor,
                id: 2,
                choice: mush_proto::RespondChoice::Cancel,
            }))
            .await,
            InputSend::Shed
        );
        assert_eq!(open_metrics.ipc_frames_shed_total(), 1);
        assert!(open_rx.try_recv().is_err());
    }

    #[test]
    fn replay_custody_is_per_connection_bounded_and_exactly_released() {
        let mut custody = InputCustody::default();
        let actor = ObjId(7);
        for sequence in 0..MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION as u64 {
            let request = GatewayRequest::new(
                88,
                sequence,
                GatewayInput::Cmd {
                    conn: 4,
                    actor,
                    line: format!("say {sequence}"),
                },
            );
            assert_eq!(custody.admit(request), InputCustodyAdmission::Admitted);
        }
        assert_eq!(
            custody.admit(GatewayRequest::new(
                88,
                10_000,
                GatewayInput::Cmd {
                    conn: 4,
                    actor,
                    line: "over cap".to_string(),
                },
            )),
            InputCustodyAdmission::Full { warn: true }
        );
        assert_eq!(
            custody.admit(GatewayRequest::new(
                88,
                10_001,
                GatewayInput::Cmd {
                    conn: 4,
                    actor,
                    line: "still over cap".to_string(),
                },
            )),
            InputCustodyAdmission::Full { warn: false }
        );

        let first_uid = GatewayRequest::new(
            88,
            0,
            GatewayInput::Cmd {
                conn: 4,
                actor,
                line: String::new(),
            },
        )
        .uid;
        assert!(custody.remove(first_uid).is_some());
        assert_eq!(
            custody.entries.len(),
            MAX_IN_FLIGHT_GATEWAY_INPUTS_PER_CONNECTION - 1
        );
        assert_eq!(custody.per_connection[&4].count, custody.entries.len());
    }

    #[tokio::test]
    async fn legacy_claim_drops_replay_copy_before_sending_release() {
        let sessions = Arc::new(SessionManager::new());
        let (raw_tx, mut raw_rx) = mpsc::unbounded_channel::<ToServer>();
        let (to_server, _metrics, _lifecycle) = test_tx(raw_tx, 64, 0);
        let transport = SessionDelivery::new(Arc::clone(&sessions), to_server.clone());
        let custody = Arc::new(Mutex::new(InputCustody::default()));
        let request = GatewayRequest::new(
            44,
            1,
            GatewayInput::Cmd {
                conn: 5,
                actor: ObjId(7),
                line: "look".to_string(),
            },
        );
        assert_eq!(
            custody.lock().unwrap().admit(request.clone()),
            InputCustodyAdmission::Admitted
        );

        let (gateway_io, mut server_io) = tokio::io::duplex(64 * 1024);
        let (read_half, _write_half) = tokio::io::split(gateway_io);
        let read_half: BoxRead = Box::new(read_half);
        let reader = FrameReader::new(read_half);
        let reader_task = tokio::spawn(gateway_reader(
            reader,
            transport,
            SocketGatewayLink::pending_table(),
            to_server,
            sessions,
            Arc::new(Mutex::new(HelloManifest::default())),
            Arc::clone(&custody),
            Arc::new(controls::GatewayControls::default()),
            Arc::clone(&_metrics),
        ));

        mush_ipc::write_frame(
            &mut server_io,
            &ToGateway::WorldHealth {
                world_loop_unixtime: 123,
                loop_lag_ms: 19,
                store_ok: false,
                integrity_ok: true,
            },
        )
        .await
        .unwrap();
        mush_ipc::write_frame(
            &mut server_io,
            &ToGateway::RequestDisposition {
                request: request.uid,
                disposition: GatewayRequestDisposition::LegacyClaimed,
            },
        )
        .await
        .unwrap();
        assert_eq!(
            raw_rx.recv().await,
            Some(ToServer::GatewayReleased {
                request: request.uid
            })
        );
        assert!(
            custody.lock().unwrap().entries.is_empty(),
            "the replay copy must be gone before legacy execution is authorized"
        );

        assert_eq!(_metrics.world_loop_last_iter_unix(), 123);
        assert_eq!(_metrics.world_loop_lag_ms(), 19);
        assert!(!_metrics.store_ok());
        mush_ipc::write_frame(&mut server_io, &ToGateway::Bye)
            .await
            .unwrap();
        reader_task.await.unwrap();
        assert_eq!(_metrics.world_loop_last_iter_unix(), 0);
    }

    #[tokio::test]
    async fn reply_barrier_waits_for_the_legacy_release_round_trip() {
        let (tx, mut rx) = mpsc::unbounded_channel();
        let pending = SocketGatewayLink::pending_table();
        let link = test_link(tx, Arc::clone(&pending));
        assert_eq!(
            link.to_server_input(ToServer::Inbound(WireInbound::Cmd {
                conn: 5,
                actor: ObjId(7),
                line: "OUTPUTSUFFIX done".into(),
            }))
            .await,
            InputSend::Sent
        );
        let Some(ToServer::Input(input)) = rx.recv().await else {
            panic!("input");
        };
        let barrier = link.request(ServiceReq::ReplyBarrier { conn: 5 });
        tokio::pin!(barrier);
        assert!(
            tokio::time::timeout(Duration::from_millis(20), &mut barrier)
                .await
                .is_err()
        );
        assert!(
            rx.try_recv().is_err(),
            "completion cannot overtake custody release"
        );
        let boundary = link.boundary.current().unwrap();
        let (io, mut peer) = tokio::io::duplex(64 * 1024);
        let (read, _write) = tokio::io::split(io);
        let task = tokio::spawn(gateway_reader(
            FrameReader::new(Box::new(read) as BoxRead),
            SessionDelivery::new(Arc::clone(&link.sessions), boundary.tx.clone()),
            pending,
            boundary.tx.clone(),
            Arc::clone(&link.sessions),
            Arc::new(Mutex::new(HelloManifest::default())),
            Arc::clone(&link.input_custody),
            Arc::new(controls::GatewayControls::default()),
            Arc::clone(&link.metrics),
        ));
        mush_ipc::write_frame(
            &mut peer,
            &ToGateway::RequestDisposition {
                request: input.uid,
                disposition: GatewayRequestDisposition::LegacyClaimed,
            },
        )
        .await
        .unwrap();
        assert_eq!(
            rx.recv().await,
            Some(ToServer::GatewayReleased { request: input.uid })
        );
        let respond = async {
            let Some(ToServer::Request {
                id,
                req: ServiceReq::ReplyBarrier { conn: 5 },
            }) = rx.recv().await
            else {
                panic!("reply fence");
            };
            mush_ipc::write_frame(
                &mut peer,
                &ToGateway::Reply {
                    id,
                    resp: ServiceResp::Barrier,
                },
            )
            .await
            .unwrap();
        };
        let (answer, ()) = tokio::join!(barrier, respond);
        assert_eq!(answer, Some(ServiceResp::Barrier));
        task.abort();
    }

    /// A minimal [`AuthBackend`] for the bridge-level notice test.
    /// [`GameBridge::line`] never touches the backend, so every method is a stub.
    struct FakeAuth;
    impl crate::accounts::AuthBackend for FakeAuth {
        async fn verify(&self, _a: &str, _p: &str) -> crate::accounts::AuthOutcome {
            crate::accounts::AuthOutcome::BadCredentials
        }
        async fn characters(&self, _a: &str) -> Vec<crate::accounts::CharSummary> {
            Vec::new()
        }
        async fn create(
            &self,
            _a: &str,
            _p: &str,
            _c: &str,
        ) -> Result<crate::accounts::CharSummary, crate::accounts::CreateErr> {
            Err(crate::accounts::CreateErr::Io("test".into()))
        }
        async fn create_character(
            &self,
            _a: &str,
            _c: &str,
        ) -> Result<crate::accounts::CharSummary, crate::accounts::CreateErr> {
            Err(crate::accounts::CreateErr::Io("test".into()))
        }
    }

    fn answer_request(pending: &Arc<Mutex<Pending>>, id: u64, response: ServiceResp) {
        pending
            .lock()
            .expect("pending table poisoned")
            .waiters
            .remove(&id)
            .expect("request waiter exists")
            .send(response)
            .expect("request receiver remains live");
    }

    /// Connect publication is fenced behind both the exact post-ConnUp
    /// barrier and an engine-side association check. SessionInfo and the
    /// initial world read/the attach `room` query may not overtake either
    /// proof.
    #[tokio::test]
    async fn enter_game_waits_for_durable_and_engine_connection_readiness() {
        use crate::bridge_common::GameBridge;
        use mush_config::ipguard::IpGuard;

        let sessions = Arc::new(SessionManager::new());
        let (tx, mut wire_rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = Arc::new(test_link(tx, Arc::clone(&pending)));
        let link_dyn: Arc<dyn GatewayLink> = link;
        let bridge = Arc::new(GameBridge::with_link(
            Arc::new(FakeAuth),
            Arc::clone(&sessions),
            link_dyn,
            Arc::new(IpGuard::new()),
        ));
        let (ssh_tx, mut ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(77), addr(7), ansi_caps(false), ssh_tx);
        let entered = tokio::spawn({
            let bridge = Arc::clone(&bridge);
            async move {
                bridge
                    .enter_game(handle, ObjId(7), "boss", "Boss", false)
                    .await
            }
        });

        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnUp {
                conn: 77,
                actor: ObjId(7),
                ..
            }))
        ));
        assert!(
            ssh_rx.try_recv().is_err(),
            "SessionInfo overtook ConnUp fence"
        );

        let barrier_id = match wire_rx.recv().await.expect("barrier request") {
            ToServer::Request {
                id,
                req: ServiceReq::Barrier,
            } => id,
            other => panic!("expected Barrier after ConnUp, got {other:?}"),
        };
        assert!(ssh_rx.try_recv().is_err(), "SessionInfo overtook Barrier");
        answer_request(&pending, barrier_id, ServiceResp::Barrier);

        let ready_id = match wire_rx.recv().await.expect("readiness request") {
            ToServer::Request {
                id,
                req:
                    ServiceReq::ConnectionReady {
                        conn: 77,
                        actor: ObjId(7),
                    },
            } => id,
            other => panic!("expected ConnectionReady after Barrier, got {other:?}"),
        };
        assert!(
            ssh_rx.try_recv().is_err(),
            "SessionInfo overtook engine readiness proof"
        );
        answer_request(&pending, ready_id, ServiceResp::ConnectionReady(true));

        let context_id = match wire_rx.recv().await.expect("context request") {
            ToServer::Request {
                id,
                req: ServiceReq::InInputContext { actor: ObjId(7) },
            } => id,
            other => panic!("expected InInputContext after readiness, got {other:?}"),
        };
        assert!(matches!(
            ssh_rx.recv().await.as_deref(),
            Some(OutputEvent::SessionInfo { .. })
        ));
        answer_request(&pending, context_id, ServiceResp::InInputContext(false));
        // 16b cut B.4 (`B-14`): the attach look is the core `room` QUERY with
        // the uncorrelated id 0, answered to this one connection — no longer a
        // `look` command, whose output reached every connection of the actor.
        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Input(GatewayRequest {
                input: GatewayInput::Query {
                    conn: 77,
                    actor: ObjId(7),
                    id: 0,
                    ref name,
                    ref args,
                },
                ..
            })) if name == "room" && *args == serde_json::json!({})
        ));
        assert!(entered.await.expect("enter task panicked").is_ok());
    }

    /// A failed exact fence occurs after ConnUp entered lifecycle custody, so
    /// it must produce a compensating clean ConnDown and erase the local
    /// session without ever publishing SessionInfo.
    #[tokio::test]
    async fn enter_game_barrier_failure_compensates_and_removes_fresh_session() {
        use crate::bridge_common::{ConnectErr, GameBridge};
        use mush_config::ipguard::IpGuard;

        let sessions = Arc::new(SessionManager::new());
        let (tx, mut wire_rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = Arc::new(test_link(tx, Arc::clone(&pending)));
        let lifecycle = Arc::clone(&link.lifecycle);
        let link_dyn: Arc<dyn GatewayLink> = link;
        let bridge = Arc::new(GameBridge::with_link(
            Arc::new(FakeAuth),
            Arc::clone(&sessions),
            link_dyn,
            Arc::new(IpGuard::new()),
        ));
        let (ssh_tx, mut ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(78), addr(8), ansi_caps(false), ssh_tx);
        let entered = tokio::spawn({
            let bridge = Arc::clone(&bridge);
            async move {
                bridge
                    .enter_game(handle, ObjId(7), "boss", "Boss", false)
                    .await
            }
        });

        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnUp { conn: 78, .. }))
        ));
        let barrier_id = match wire_rx.recv().await.expect("barrier request") {
            ToServer::Request {
                id,
                req: ServiceReq::Barrier,
            } => id,
            other => panic!("expected Barrier, got {other:?}"),
        };
        answer_request(&pending, barrier_id, ServiceResp::Unavailable);
        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnDown {
                conn: 78,
                actor: ObjId(7),
                reason: DisconnectKind::Boot,
            }))
        ));
        assert_eq!(
            entered.await.expect("enter task panicked"),
            Err(ConnectErr::WorldGone)
        );
        assert_eq!(sessions.connection_count(), 0);
        assert_eq!(sessions.session_count(), 0);
        assert_eq!(lifecycle.lock().unwrap().obligations(), 0);
        assert!(
            ssh_rx.try_recv().is_err(),
            "failed connect published output"
        );
    }

    /// A successful ordering fence is not enough when the world refused or
    /// ignored ConnUp. The explicit negative engine association must unwind
    /// exactly like a failed fence, before local readiness is published.
    #[tokio::test]
    async fn enter_game_untracked_connection_compensates_without_session_info() {
        // The boundary is live and the server said "not bound": a refusal
        // in its own words, not a shutdown (doc 33 GG.2).
        enter_game_unwinds_on(
            ServiceResp::ConnectionReady(false),
            crate::bridge_common::ConnectErr::NotAdmitted,
        )
        .await;
    }

    /// A server that kept the readiness question waiting behind a commit
    /// answers `Busy`. That unwinds the same way, and the player is told the
    /// game is busy, not to call staff (`docs/flaky-tests.md` row 29).
    #[tokio::test]
    async fn enter_game_on_a_busy_world_compensates_and_says_busy() {
        enter_game_unwinds_on(ServiceResp::Busy, crate::bridge_common::ConnectErr::Busy).await;
    }

    async fn enter_game_unwinds_on(
        answer: ServiceResp,
        expected: crate::bridge_common::ConnectErr,
    ) {
        use crate::bridge_common::GameBridge;
        use mush_config::ipguard::IpGuard;

        let sessions = Arc::new(SessionManager::new());
        let (tx, mut wire_rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = Arc::new(test_link(tx, Arc::clone(&pending)));
        let link_dyn: Arc<dyn GatewayLink> = link;
        let bridge = Arc::new(GameBridge::with_link(
            Arc::new(FakeAuth),
            Arc::clone(&sessions),
            link_dyn,
            Arc::new(IpGuard::new()),
        ));
        let (ssh_tx, mut ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(80), addr(10), ansi_caps(false), ssh_tx);
        let entered = tokio::spawn({
            let bridge = Arc::clone(&bridge);
            async move {
                bridge
                    .enter_game(handle, ObjId(7), "boss", "Boss", false)
                    .await
            }
        });

        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnUp { conn: 80, .. }))
        ));
        let barrier_id = match wire_rx.recv().await.expect("barrier request") {
            ToServer::Request {
                id,
                req: ServiceReq::Barrier,
            } => id,
            other => panic!("expected Barrier, got {other:?}"),
        };
        answer_request(&pending, barrier_id, ServiceResp::Barrier);
        let ready_id = match wire_rx.recv().await.expect("readiness request") {
            ToServer::Request {
                id,
                req: ServiceReq::ConnectionReady { conn: 80, .. },
            } => id,
            other => panic!("expected ConnectionReady, got {other:?}"),
        };
        answer_request(&pending, ready_id, answer);
        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnDown {
                conn: 80,
                reason: DisconnectKind::Boot,
                ..
            }))
        ));
        assert_eq!(entered.await.expect("enter task panicked"), Err(expected));
        assert_eq!(sessions.connection_count(), 0);
        assert_eq!(sessions.session_count(), 0);
        assert!(
            ssh_rx.try_recv().is_err(),
            "failed connect published output"
        );
    }

    /// A failed reconnect fence restores the pre-existing link-dead session
    /// and uses `Lost` for the compensating edge; treating it as a clean boot
    /// would destroy the resume ring/session the reconnect meant to revive.
    #[tokio::test]
    async fn enter_game_barrier_failure_restores_revived_linkdead_session() {
        use crate::bridge_common::{ConnectErr, GameBridge};
        use mush_config::ipguard::IpGuard;

        let sessions = Arc::new(SessionManager::new());
        let (old_tx, _old_rx) = mpsc::channel::<Arc<OutputEvent>>(1);
        let old = ConnectionHandle::new(ConnId(70), addr(7), ansi_caps(false), old_tx);
        let (sess, _) = sessions.attach(old, CharKey(7), "boss".to_string());
        assert!(matches!(
            sessions.detach(ConnId(70), mush_session::DetachReason::Lost),
            Some(mush_session::DetachOutcome::Linkdead { .. })
        ));

        let (tx, mut wire_rx) = mpsc::unbounded_channel::<ToServer>();
        let pending = SocketGatewayLink::pending_table();
        let link = Arc::new(test_link(tx, Arc::clone(&pending)));
        let link_dyn: Arc<dyn GatewayLink> = link;
        let bridge = Arc::new(GameBridge::with_link(
            Arc::new(FakeAuth),
            Arc::clone(&sessions),
            link_dyn,
            Arc::new(IpGuard::new()),
        ));
        let (ssh_tx, mut ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(79), addr(9), ansi_caps(false), ssh_tx);
        let entered = tokio::spawn({
            let bridge = Arc::clone(&bridge);
            async move {
                bridge
                    .enter_game(handle, ObjId(7), "boss", "Boss", false)
                    .await
            }
        });

        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnUp {
                conn: 79,
                from_linkdead: true,
                ..
            }))
        ));
        let barrier_id = match wire_rx.recv().await.expect("barrier request") {
            ToServer::Request {
                id,
                req: ServiceReq::Barrier,
            } => id,
            other => panic!("expected Barrier, got {other:?}"),
        };
        answer_request(&pending, barrier_id, ServiceResp::Unavailable);
        assert!(matches!(
            wire_rx.recv().await,
            Some(ToServer::Inbound(WireInbound::ConnDown {
                conn: 79,
                actor: ObjId(7),
                reason: DisconnectKind::Lost,
            }))
        ));
        assert_eq!(
            entered.await.expect("enter task panicked"),
            Err(ConnectErr::WorldGone)
        );
        assert_eq!(sessions.connection_count(), 0);
        assert_eq!(sessions.session_count(), 1);
        assert_eq!(sessions.session_of_char(CharKey(7)), Some(sess));
        assert!(sessions.is_linkdead(sess));
        assert!(
            ssh_rx.try_recv().is_err(),
            "failed reconnect published output"
        );
    }

    /// Lifecycle overload is decided before SessionManager mutation. This is
    /// especially important for a link-dead reconnect: attaching and then
    /// rolling back as a clean boot would destroy the session/ring it meant to
    /// revive.
    #[tokio::test]
    async fn lifecycle_busy_refuses_before_local_session_attach() {
        use crate::bridge_common::{ConnectErr, GameBridge};
        use mush_config::ipguard::IpGuard;

        let sessions = Arc::new(SessionManager::new());
        let (link, _rx, _metrics) = shedding_link(Arc::clone(&sessions), 1);
        let link_dyn: Arc<dyn GatewayLink> = Arc::new(link);
        let bridge = GameBridge::with_link(
            Arc::new(FakeAuth),
            Arc::clone(&sessions),
            link_dyn,
            Arc::new(IpGuard::new()),
        );
        let (ssh_tx, _ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let handle = ConnectionHandle::new(ConnId(77), addr(7), ansi_caps(false), ssh_tx);

        assert_eq!(
            bridge
                .enter_game(handle, ObjId(7), "boss", "Boss", false)
                .await,
            Err(ConnectErr::Busy)
        );
        assert_eq!(sessions.connection_count(), 0);
        assert_eq!(sessions.session_count(), 0);
    }

    /// End-to-end (M18): a shed `Cmd` through the shared [`GameBridge::line`]
    /// surfaces the "The server is busy; try again." Sys notice to the player,
    /// and the connection is NOT closed (`LineOutcome::Continue`).
    #[tokio::test]
    async fn line_shed_emits_busy_notice() {
        use crate::bridge_common::{GameBridge, LineOutcome};
        use mush_config::ipguard::IpGuard;

        let sessions = Arc::new(SessionManager::new());
        // Attach an ANSI connection so `actor_of` resolves and the notice has a
        // live connection to reach.
        let (ssh_tx, mut ssh_rx) = mpsc::channel::<Arc<OutputEvent>>(8);
        let ssh = ConnectionHandle::new(ConnId(1), addr(1), ansi_caps(false), ssh_tx);
        sessions.attach(ssh, CharKey(7), "boss".to_string());

        let (link, _rx, _metrics) = shedding_link(Arc::clone(&sessions), 8);
        let link_dyn: Arc<dyn GatewayLink> = Arc::new(link);
        let bridge = GameBridge::with_link(
            Arc::new(FakeAuth),
            Arc::clone(&sessions),
            link_dyn,
            Arc::new(IpGuard::new()),
        );

        assert_eq!(bridge.line(ConnId(1), "hello").await, LineOutcome::Continue);

        let ev = ssh_rx
            .try_recv()
            .expect("a notice must reach the connection");
        let rendered = format!("{ev:?}");
        assert!(
            matches!(&*ev, OutputEvent::Sys(_)) && rendered.contains("busy"),
            "the shed must surface the busy notice, got {rendered}"
        );
    }
}
