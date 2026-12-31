//! [`SessionManager`]: character → connections fan-out, envelope stamping +
//! resume ring buffers, attach/detach, linkdead, WHO, flood control.

use std::collections::{HashMap, VecDeque};
use std::net::IpAddr;
use std::sync::atomic::{AtomicU64, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant, SystemTime, UNIX_EPOCH};

use dashmap::DashMap;
use dashmap::mapref::entry::Entry;
use mush_proto::{
    ClientCaps, Envelope, OutputEvent, PanelFrameKind, ProjectedCommitToken, SmolStr,
};

use crate::conn::{ConnId, ConnectionHandle};
use crate::flood::{FloodBucket, FloodVerdict};
use crate::locked;

/// The wall-clock source for [`Envelope::ts`] stamps: unix **milliseconds**.
/// Injected at construction so tests drive a manual clock; production uses
/// [`system_unix_ms`].
pub type EnvelopeClock = Arc<dyn Fn() -> i64 + Send + Sync>;

/// The default [`EnvelopeClock`]: `SystemTime::now()` as unix milliseconds.
#[must_use]
pub fn system_unix_ms() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| i64::try_from(d.as_millis()).unwrap_or(i64::MAX))
}

/// Identifies one session (one account playing one character, over 1..N
/// connections).
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct SessId(pub u64);

/// Opaque character key. `mushd` maps `mush-core::ObjId` (a `u32`) to and
/// from this by widening (`CharKey(u64::from(id.0))`); the session layer
/// never interprets the value — it is purely a fan-out routing key.
#[derive(Clone, Copy, Debug, PartialEq, Eq, Hash, PartialOrd, Ord)]
pub struct CharKey(pub u64);

/// Tunables for the session layer.
#[derive(Clone, Copy, Debug)]
pub struct SessionConfig {
    /// How long a session stays linkdead after its last connection drops
    /// uncleanly before [`SessionManager::take_expired`] will reap it.
    pub linkdead_grace: Duration,
    /// Sustained input lines per second per connection. What a client reads for
    /// its screen has an allowance of its own, as large as this one.
    pub flood_rate: f64,
    /// Input burst allowance per connection (token-bucket capacity), and that
    /// of the reads.
    pub flood_burst: f64,
    /// Capacity of the per-session resume ring buffer (stamped envelopes
    /// retained for web `Resume { last_seq }` replay). Recording is
    /// **always on** for every session (chosen for simplicity over
    /// per-transport gating): worst-case memory is
    /// `resume_ring × (8-byte seq + Arc<Envelope>)` per session, where each
    /// retained [`Envelope`] owns a full clone of its event — ~512 small
    /// events per session, an acceptable cost at MUSH populations.
    pub resume_ring: usize,
    /// Maximum projected authoritative receipts retained until a structured
    /// client acknowledges their commit token. This is deliberately separate
    /// from the transport resume ring: a socket may advance its sequence and
    /// disappear before the application accepts the semantic result.
    pub receipt_retention: usize,
}

impl Default for SessionConfig {
    fn default() -> Self {
        Self {
            linkdead_grace: Duration::from_secs(300),
            flood_rate: 10.0,
            flood_burst: 30.0,
            resume_ring: 512,
            receipt_retention: 128,
        }
    }
}

/// What [`SessionManager::attach`] found.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum AttachOutcome {
    /// First connection for this character: a fresh session.
    New,
    /// The character already had a session; this connection joined it.
    Rejoined {
        /// How many *other* live connections the session already had
        /// (0 when this is a reconnect out of linkdead).
        others: usize,
        /// `true` when the session was linkdead and this attach revived it
        /// (drivers announce "has reconnected" vs "has connected again").
        from_linkdead: bool,
    },
    /// Refused: the connection id is already live (attached or bare). Neither
    /// `conns` nor any session was modified, preserving the existing
    /// connection's session untouched.
    Duplicate,
}

/// Why a connection is being detached.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DetachReason {
    /// Player typed QUIT: clean close, no linkdead grace.
    Quit,
    /// Staff/@boot or server shutdown: clean close, no linkdead grace.
    Booted,
    /// Transport dropped unexpectedly: linkdead grace applies.
    Lost,
    /// Server dropped a slow client (output buffer overflow): linkdead
    /// grace applies (their link is bad, not their intent).
    SlowClient,
}

impl DetachReason {
    /// Clean reasons close the session immediately; unclean ones leave it
    /// linkdead for the grace period.
    fn is_clean(self) -> bool {
        matches!(self, DetachReason::Quit | DetachReason::Booted)
    }
}

/// What [`SessionManager::detach`] did with the session.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum DetachOutcome {
    /// Other connections remain attached; the session is unaffected.
    OthersRemain,
    /// That was the last connection and the reason was unclean: the session
    /// is now linkdead. The driver should announce it and arrange to call
    /// [`SessionManager::take_expired`] after `grace` (see the crate docs —
    /// this crate runs no timers of its own).
    Linkdead {
        /// Configured grace period before the session may be reaped.
        grace: Duration,
    },
    /// The session closed (clean last-connection detach, or it was already
    /// gone).
    Closed,
}

/// A linkdead session reaped by [`SessionManager::take_expired`].
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ExpiredSession {
    /// The reaped session.
    pub sess: SessId,
    /// Its character (the driver tells the world to sweep it).
    pub character: CharKey,
    /// Its account name.
    pub account: String,
}

/// Result of a fan-out send ([`SessionManager::send_to_char`],
/// [`SessionManager::send_to_session`], [`SessionManager::broadcast_all`]).
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct SendReport {
    /// Connections the event was queued to.
    pub delivered: usize,
    /// Connections whose buffer was full (or transport gone): the event was
    /// dropped for them and their dropped flag is set. The caller may
    /// disconnect them (`detach(conn, DetachReason::SlowClient)`).
    pub dropped: Vec<ConnId>,
}

/// Result of a single-connection send ([`SessionManager::send_to_conn`]).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum SendToConn {
    /// Queued to the connection.
    Delivered,
    /// Buffer full or transport gone; dropped flag set on the connection.
    Dropped,
    /// No such connection.
    Unknown,
}

/// Why [`SessionManager::replay_since`] could not replay.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum ReplayError {
    /// The gap exceeds the ring: at least one event after `last_seq` has
    /// already been evicted. The client must re-hydrate (fresh `Room` +
    /// panel snapshots) instead of replaying.
    TooOld,
    /// No such session (closed, reaped, or never existed).
    UnknownSession,
}

/// A page of [`SessionManager::backlog_matching`] — a bounded, newest-first
/// slice of a session's resume ring (interface plan I12).
#[derive(Clone, Debug, Default)]
pub struct NarrativeBacklog {
    /// The matched envelopes, newest-first, at most the requested `limit`.
    pub lines: Vec<Arc<Envelope>>,
    /// A further match exists below this page (the client may page again).
    pub more: bool,
    /// Older history may have rolled off the ring (conservative — the ring
    /// has evicted at least one envelope and this page reached its oldest
    /// retained match).
    pub evicted: bool,
}

/// One row of [`SessionManager::who`].
#[derive(Clone, Debug)]
pub struct SessionMeta {
    /// Session id.
    pub sess: SessId,
    /// Character being played.
    pub character: CharKey,
    /// Account name.
    pub account: String,
    /// Peer address (primary — earliest-attached — live connection; for a
    /// linkdead session, the last known address).
    pub addr: IpAddr,
    /// When the session's first connection attached.
    pub connected_at: Instant,
    /// Most recent input across all connections (idle = now − this).
    pub last_input: Instant,
    /// Number of live connections (0 while linkdead).
    pub conns: usize,
    /// Whether the session is currently linkdead.
    pub linkdead: bool,
}

#[derive(Clone, Copy, Debug)]
enum SessState {
    Online,
    Linkdead { since: Instant, previous: ConnId },
}

/// Original drop boundary, held until the world confirms a conditional revival.
/// A failed world admission restores this exact deadline and former owner.
#[derive(Clone, Copy)]
pub struct ResumeWindow {
    session: SessId,
    previous: ConnId,
    since: Instant,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum ResumeRefusal {
    /// The previous interval no longer exists or its deadline has passed.
    Expired,
    /// The connection or character already has a live owner.
    Busy,
    /// The authenticated account does not own this session.
    Denied,
}

struct SessEntry {
    character: CharKey,
    account: String,
    /// Live connections in attach order; the first is the "primary" whose
    /// address WHO reports.
    conns: Vec<ConnId>,
    state: SessState,
    first_connected_at: Instant,
    /// Address of the most recently detached/attached connection — WHO's
    /// fallback while linkdead.
    last_addr: IpAddr,
    /// High-water input mark carried over from detached connections.
    last_input_snapshot: Instant,
    /// Highest envelope seq stamped for this session (0 = none yet). Lives
    /// on the session, not the connection, so seqs stay monotonic across
    /// reconnects and multi-connect.
    last_seq: u64,
    /// Resume ring: the newest [`SessionConfig::resume_ring`] session-scoped
    /// stamped envelopes, oldest first. Conn-scoped sends
    /// ([`SessionManager::send_to_conn`]) consume seqs but are **not**
    /// recorded — they must not replay to other/future connections; the
    /// resulting seq gaps are harmless (replay filters `seq > last_seq`).
    ///
    /// **16b cut B.5** (`T-31`): a `Panel` keyframe whose payload carries the
    /// [`RETAIN_LATEST`] marker is never recorded here at all — it goes to
    /// `latest` below — so the ring holds no cockpit frame and the narrative
    /// backlog, which reads the ring alone, never sees one.
    ring: VecDeque<(u64, Arc<Envelope>)>,
    /// Highest seq evicted from the ring (0 = nothing evicted yet) — the
    /// [`ReplayError::TooOld`] boundary.
    evicted_seq: u64,
    /// **The per-feed latest slot** (16b cut B.5, `T-31`, `T-61`): for each feed
    /// whose keyframes carry the [`RETAIN_LATEST`] marker, the newest one
    /// stamped for this session and its seq. A new keyframe of the feed
    /// replaces the slot's entry — one map write, no scan — and
    /// [`SessionManager::replay_since`] merges the slot with the ring by seq.
    /// Bounded by the number of marked feeds that reach a session through
    /// delivery — two today, `arena.cockpit` (the live frame and `VIEW`'s grid)
    /// and, since 16b cut I.1, `arena.replay` (the grid `SIM REPLAY` pushes, one
    /// keyframe at a time, so stepping never pushes the scene out of a
    /// reconnect's window); `arena.map` carries the marker but is only ever a
    /// conn-scoped query reply, never recorded, and `arena.replay`'s
    /// whole-document query answer carries none — never by traffic.
    latest: HashMap<SmolStr, (u64, Arc<Envelope>)>,
    /// Structured presentation awaiting exact client acknowledgement,
    /// oldest first. Durable action status remains the long-horizon recovery
    /// source if this bounded cache rolls over.
    unacked_receipts: VecDeque<(ProjectedCommitToken, Arc<OutputEvent>)>,
}

struct ConnEntry {
    handle: Arc<ConnectionHandle>,
    sess: SessId,
    allowances: Allowances,
}

/// How much one connection may still send. A client asks for panels by itself,
/// so what it reads and what its player does are counted apart: neither uses
/// up the other's.
struct Allowances {
    /// Typed lines and every other act of the player.
    input: Mutex<FloodBucket>,
    /// Queries.
    queries: Mutex<FloodBucket>,
}

impl Allowances {
    fn new(config: &SessionConfig, at: Instant) -> Self {
        let full = || Mutex::new(FloodBucket::new(config.flood_rate, config.flood_burst, at));
        Self {
            input: full(),
            queries: full(),
        }
    }
}

/// A **bare connection** (doc 44 unit MW.24): a transport bound to a
/// character so that it can be sent to and can make a request as them, with no
/// session behind it. See [`SessionManager::attach_bare`].
struct BareEntry {
    handle: Arc<ConnectionHandle>,
    character: CharKey,
    allowances: Allowances,
}

/// The invariant the interface plan I12 narrative backlog leans on: a
/// `Narrative` reaches the resume ring only through the M11-gated resolved-Char
/// fan-out (`send_to_char` / `send_event_to_char`), never a session- or
/// broadcast-scoped writer (whose producers all emit `Sys`). Enforced by
/// `debug_assert` on those writers so the leak proof's hand-audit becomes a
/// tripwire, mirroring the SP1 rule-1 allowlist precedent.
const NARRATIVE_RING_INVARIANT: &str = "Narrative must reach the resume ring only via the M11-gated Char fan-out, \
     never a session/broadcast writer (interface plan I12 leak invariant)";

/// **The `schema.retain` value that makes a panel keyframe supersede its own
/// predecessors for resume** (16b cut Q.3; the slot is 16b cut B.5's).
///
/// The `schema.shape` idiom, applied to retention rather than to rendering: a
/// producer declares a property of its payload in the payload, and the transport
/// honours it with no per-feed table anywhere. A `Panel` **keyframe** whose
/// `data.schema.retain` is this string is a **whole-state keyframe** — the newest
/// one is the whole truth and the ones before it are not history — so
/// `SessionManager::deliver_to_session` keeps only the newest: it lives in a
/// per-feed slot beside the ring, so the ring holds no marked keyframe at all
/// and a frame costs no scan (16b cut B.5, `T-31`). Only a
/// [`PanelFrameKind::Keyframe`] qualifies (`T-61`): a `Delta` carrying the
/// marker is recorded in the ring like any other event, because a delta is
/// history on top of its keyframe and must never evict the base it applies to.
///
/// Why it exists: the arena's cockpit feed sends a keyframe per pilot per pulse,
/// which at `Engaged` tempo is two a second. A 512-entry ring holds about four
/// minutes of that and nothing else — every room description, every page and
/// every channel line a pilot might resume into is evicted by a map they are
/// looking at anyway.
///
/// What it does **not** touch: `evicted_seq`. A slot entry never enters the
/// ring, so it can neither evict nor be evicted, and
/// [`SessionManager::replay_since`] gates only on `evicted_seq` and `last_seq`;
/// a resume across a slot replacement cannot answer [`ReplayError::TooOld`]
/// because of one. The sequence gap a replaced keyframe leaves is the harmless
/// kind [`SessionManager::send_to_conn`] already documents. A frame without the
/// marker — and a frame of a *different* feed — is never touched, and a gateway
/// that has never heard of the marker simply records everything as before.
pub const RETAIN_LATEST: &str = "latest";

/// Whether an output event is ephemeral presence noise (`Composing`) that
/// must never enter the resume ring, never advance session sequence numbers,
/// and drop silently on a full bystander queue instead of flagging slow-client
/// detachment (HIGH-1).
const fn is_ephemeral_event(event: &OutputEvent) -> bool {
    matches!(event, OutputEvent::Composing { .. })
}

/// The feed of a `Panel` **keyframe** whose payload asks to be retained
/// latest-only, or `None` for anything else — a `Delta` included, marker or
/// not (16b cut Q.3; the kind test is 16b cut B.5's, `T-61`; see
/// [`RETAIN_LATEST`]).
fn retained_latest_feed(event: &OutputEvent) -> Option<&SmolStr> {
    let OutputEvent::Panel { feed, kind, data } = event else {
        return None;
    };
    if *kind != PanelFrameKind::Keyframe {
        return None;
    }
    let retain = data.get("schema")?.get("retain")?.as_str()?;
    (retain == RETAIN_LATEST).then_some(feed)
}

/// The session registry. Fully `Send + Sync`; every method is non-blocking
/// and none requires a tokio runtime (delivery uses `mpsc::Sender::try_send`
/// only). See the crate docs for the linkdead and slow-client contracts.
///
/// Lock discipline (DashMap shards): the only method that ever holds two
/// maps at once is `attach`, and acquisition order is always
/// `by_char` → `sessions` → `conns`; everything else holds at most one
/// shard at a time. Do not add code that acquires in a different order.
pub struct SessionManager {
    config: SessionConfig,
    /// Wall-clock source for envelope `ts` stamps (injected; tests use a
    /// manual clock).
    clock: EnvelopeClock,
    sessions: DashMap<SessId, SessEntry>,
    conns: DashMap<ConnId, ConnEntry>,
    /// Bare connections, apart from `conns` on purpose: nothing that walks a
    /// session, counts connections, lists `WHO` or re-announces the roster
    /// can find one. Held alone, never with another map.
    bare: DashMap<ConnId, BareEntry>,
    by_char: DashMap<CharKey, SessId>,
    /// Characters whose input currently bypasses the flood throttle (the
    /// world task marks actors sitting in an input context — multi-line
    /// pastes into mail compose must not lose body lines).
    flood_exempt: DashMap<CharKey, ()>,
    /// O(1) fast-path count of [`Self::flood_exempt`] entries, maintained
    /// under `flood_exempt`'s per-key shard lock so `check_input_at` avoids
    /// walking all `DashMap` shards on every single player input line.
    flood_exempt_count: AtomicUsize,
    next_sess: AtomicU64,
    /// Called synchronously from [`SessionManager::detach`] when a detach
    /// leaves a session **linkdead** (its last connection dropped uncleanly).
    /// The one place every transport's drop passes through, so a driver that
    /// wants to react — the Discord bridge's auto-follow (D-D-4) — hooks
    /// here rather than into each bridge. Must not block; a driver spawns.
    linkdead_hook: Mutex<Option<LinkdeadHook>>,
}

/// A driver's linkdead observer: `(character, grace)` — see
/// [`SessionManager::set_linkdead_hook`].
pub type LinkdeadHook = Arc<dyn Fn(CharKey, Duration) + Send + Sync>;

impl Default for SessionManager {
    fn default() -> Self {
        Self::new()
    }
}

/// Stack-allocated connection fan-out snapshot so the common 0- and 1-connection
/// session paths avoid cloning `Vec<ConnId>` on every delivered event.
enum ConnFanout {
    Empty,
    One(ConnId),
    Many(Vec<ConnId>),
}

impl ConnFanout {
    fn from_slice(conns: &[ConnId]) -> Self {
        match conns {
            [] => Self::Empty,
            [one] => Self::One(*one),
            many => Self::Many(many.to_vec()),
        }
    }

    fn as_slice(&self) -> &[ConnId] {
        match self {
            Self::Empty => &[],
            Self::One(one) => std::slice::from_ref(one),
            Self::Many(many) => many.as_slice(),
        }
    }
}

impl SessionManager {
    /// Manager with default config (300 s grace, 10 lines/s, burst 30,
    /// 512-envelope resume rings) and the system clock.
    pub fn new() -> Self {
        Self::with_config(SessionConfig::default())
    }

    /// Manager with explicit tunables and the system clock.
    pub fn with_config(config: SessionConfig) -> Self {
        Self::with_config_and_clock(config, system_unix_ms)
    }

    /// Manager with explicit tunables and an injected [`EnvelopeClock`]
    /// (unix milliseconds) — deterministic `ts` stamps for tests.
    pub fn with_config_and_clock(
        config: SessionConfig,
        clock: impl Fn() -> i64 + Send + Sync + 'static,
    ) -> Self {
        Self {
            config,
            clock: Arc::new(clock),
            sessions: DashMap::new(),
            conns: DashMap::new(),
            bare: DashMap::new(),
            by_char: DashMap::new(),
            flood_exempt: DashMap::new(),
            flood_exempt_count: AtomicUsize::new(0),
            next_sess: AtomicU64::new(1),
            linkdead_hook: Mutex::new(None),
        }
    }

    /// The active configuration.
    pub fn config(&self) -> SessionConfig {
        self.config
    }

    /// Install (or replace) the linkdead observer: called synchronously,
    /// inside [`SessionManager::detach`], with the character whose last
    /// connection just dropped uncleanly and the grace before it is reaped.
    /// It must return promptly — a driver that wants to do I/O spawns.
    pub fn set_linkdead_hook(&self, hook: LinkdeadHook) {
        *locked(&self.linkdead_hook, "linkdead hook") = Some(hook);
    }

    // ---- attach / detach ------------------------------------------------

    /// Register an authenticated connection as playing `character` under
    /// `account`. Called by the transport after auth + character selection.
    ///
    /// If the character already has a session (multi-connect, or a linkdead
    /// reconnect) the connection joins it and the outcome says so; a
    /// linkdead session is revived. `mushd` guarantees a given `character`
    /// always arrives with the same `account`, so a rejoin keeps the
    /// session's existing account string.
    pub fn attach(
        &self,
        conn: ConnectionHandle,
        character: CharKey,
        account: String,
    ) -> (SessId, AttachOutcome) {
        let conn_id = conn.id;
        let addr = conn.addr;
        let attached_at = conn.connected_at;
        // Reject duplicate live connection IDs (attached or bare) without
        // overwriting `self.conns[conn_id]` or mutating any session (HIGH-9).
        // `bare` is always accessed alone, before entering `by_char`.
        if self.bare.contains_key(&conn_id) {
            tracing::error!(conn = conn_id.0, "attach: duplicate connection id (bare)");
            return (SessId(0), AttachOutcome::Duplicate);
        }
        if let Some(existing) = self.conns.get(&conn_id) {
            let sess = existing.sess;
            tracing::error!(conn = conn_id.0, "attach: duplicate connection id");
            return (sess, AttachOutcome::Duplicate);
        }
        let handle = Arc::new(conn);
        let allowances = Allowances::new(&self.config, attached_at);

        // Lock order: by_char entry held across sessions/conns access — the
        // one sanctioned two-map hold (see the struct docs). Re-check `conns`
        // via `entry(conn_id)` so concurrent duplicate attaches cannot race
        // past the fast check above and overwrite an active connection.
        match self.by_char.entry(character) {
            Entry::Occupied(mut occ) => {
                let sess = *occ.get();
                let joined = self.sessions.get_mut(&sess).map(|mut s| {
                    match self.conns.entry(conn_id) {
                        Entry::Occupied(existing) => {
                            let existing_sess = existing.get().sess;
                            tracing::error!(conn = conn_id.0, "attach: duplicate connection id");
                            Err(existing_sess)
                        }
                        Entry::Vacant(vac_conn) => {
                            // Interface plan I12: a rejoin can read the whole resume
                            // ring (the narrative backlog), so a second principal must
                            // never attach to another account's session. `mushd`
                            // guarantees this by construction (append-only accounts,
                            // no character transfer); assert it so a future transfer
                            // path re-checks the entitlement at this seam.
                            debug_assert_eq!(
                                s.account, account,
                                "attach: rejoin by a different account (I12 ring entitlement)"
                            );
                            let from_linkdead = matches!(s.state, SessState::Linkdead { .. });
                            s.state = SessState::Online;
                            let others = s.conns.len();
                            s.conns.push(conn_id);
                            s.last_addr = addr;
                            vac_conn.insert(ConnEntry {
                                handle: Arc::clone(&handle),
                                sess,
                                allowances: Allowances::new(&self.config, attached_at),
                            });
                            Ok((others, from_linkdead))
                        }
                    }
                });
                match joined {
                    Some(Ok((others, from_linkdead))) => (
                        sess,
                        AttachOutcome::Rejoined {
                            others,
                            from_linkdead,
                        },
                    ),
                    Some(Err(existing_sess)) => (existing_sess, AttachOutcome::Duplicate),
                    None => {
                        // Stale index: the session was reaped between the
                        // by_char lookup and here. Start fresh in place.
                        if let Some(existing) = self.conns.get(&conn_id) {
                            let existing_sess = existing.sess;
                            tracing::error!(conn = conn_id.0, "attach: duplicate connection id");
                            return (existing_sess, AttachOutcome::Duplicate);
                        }
                        let sess =
                            self.insert_session(character, account, addr, attached_at, conn_id);
                        match self.conns.entry(conn_id) {
                            Entry::Vacant(vac_conn) => {
                                occ.insert(sess);
                                vac_conn.insert(ConnEntry {
                                    handle,
                                    sess,
                                    allowances,
                                });
                                (sess, AttachOutcome::New)
                            }
                            Entry::Occupied(existing) => {
                                let existing_sess = existing.get().sess;
                                drop(existing);
                                self.sessions.remove(&sess);
                                tracing::error!(
                                    conn = conn_id.0,
                                    "attach: duplicate connection id"
                                );
                                (existing_sess, AttachOutcome::Duplicate)
                            }
                        }
                    }
                }
            }
            Entry::Vacant(vac) => {
                if let Some(existing) = self.conns.get(&conn_id) {
                    let existing_sess = existing.sess;
                    tracing::error!(conn = conn_id.0, "attach: duplicate connection id");
                    return (existing_sess, AttachOutcome::Duplicate);
                }
                let sess = self.insert_session(character, account, addr, attached_at, conn_id);
                match self.conns.entry(conn_id) {
                    Entry::Vacant(vac_conn) => {
                        vac.insert(sess);
                        vac_conn.insert(ConnEntry {
                            handle,
                            sess,
                            allowances,
                        });
                        (sess, AttachOutcome::New)
                    }
                    Entry::Occupied(existing) => {
                        let existing_sess = existing.get().sess;
                        drop(existing);
                        self.sessions.remove(&sess);
                        tracing::error!(conn = conn_id.0, "attach: duplicate connection id");
                        (existing_sess, AttachOutcome::Duplicate)
                    }
                }
            }
        }
    }

    fn insert_session(
        &self,
        character: CharKey,
        account: String,
        addr: IpAddr,
        attached_at: Instant,
        first_conn: ConnId,
    ) -> SessId {
        let sess = SessId(self.next_sess.fetch_add(1, Ordering::Relaxed));
        self.sessions.insert(
            sess,
            SessEntry {
                character,
                account,
                conns: vec![first_conn],
                state: SessState::Online,
                first_connected_at: attached_at,
                last_addr: addr,
                last_input_snapshot: attached_at,
                last_seq: 0,
                ring: VecDeque::new(),
                evicted_seq: 0,
                latest: HashMap::new(),
                unacked_receipts: VecDeque::new(),
            },
        );
        sess
    }

    // ---- bare connections (doc 44 unit MW.24) ---------------------------

    /// Register a **bare connection**: one bound to `character` and to no
    /// session. It can be sent to by its id
    /// ([`send_to_conn`](Self::send_to_conn)), it has its flood buckets, and
    /// [`character_of_conn`](Self::character_of_conn) answers for it. That is
    /// all. It creates no session and joins none; it does not revive a
    /// linkdead session or move its epoch; it receives nothing addressed to
    /// the character, to a session or to everyone; it is in no
    /// [`who`](Self::who) row, no [`conns_of_session`](Self::conns_of_session)
    /// and not in [`connection_count`](Self::connection_count); and its end
    /// ([`detach_bare`](Self::detach_bare)) leaves nothing linkdead.
    ///
    /// The SSH `mind` exec is the one caller: it must run one request as a
    /// character without logging them in, and without touching the grace of a
    /// player whose link is down.
    ///
    /// Returns `false`, registering nothing, when the id is already attached
    /// (bare or not).
    pub fn attach_bare(&self, conn: ConnectionHandle, character: CharKey) -> bool {
        let conn_id = conn.id;
        if self.conns.contains_key(&conn_id) {
            tracing::error!(conn = conn_id.0, "attach_bare: duplicate connection id");
            return false;
        }
        let allowances = Allowances::new(&self.config, conn.connected_at);
        match self.bare.entry(conn_id) {
            Entry::Occupied(_) => {
                tracing::error!(conn = conn_id.0, "attach_bare: duplicate connection id");
                false
            }
            Entry::Vacant(vacant) => {
                vacant.insert(BareEntry {
                    handle: Arc::new(conn),
                    character,
                    allowances,
                });
                true
            }
        }
    }

    /// Forget a bare connection, returning the character it was bound to.
    /// `None` when `conn` is not one. No session is touched: dropping the
    /// handle closes the transport's queue, and that is the whole of it.
    pub fn detach_bare(&self, conn: ConnId) -> Option<CharKey> {
        self.bare.remove(&conn).map(|(_, entry)| entry.character)
    }

    /// Every bare connection and its character, in id order. For the one
    /// reader that must name them to a restarted server, which
    /// [`who`](Self::who) cannot do.
    #[must_use]
    pub fn bare_conns(&self) -> Vec<(ConnId, CharKey)> {
        let mut conns: Vec<(ConnId, CharKey)> = self
            .bare
            .iter()
            .map(|entry| (*entry.key(), entry.character))
            .collect();
        conns.sort_unstable_by_key(|(conn, _)| *conn);
        conns
    }

    /// Send to a bare connection. Its sink carries no session to stamp a
    /// sequence from, so an envelope sink gets sequence 0, which no resume
    /// reads (a bare connection has no ring to resume).
    fn send_to_bare(&self, conn: ConnId, ev: Arc<OutputEvent>) -> SendToConn {
        let Some(entry) = self.bare.get(&conn) else {
            return SendToConn::Unknown;
        };
        let ephemeral = is_ephemeral_event(&ev);
        let sent = if entry.handle.uses_envelopes() {
            let env = Arc::new(Envelope::new(0, (self.clock)(), (*ev).clone()));
            if ephemeral {
                entry.handle.try_send_envelope_ephemeral(env)
            } else {
                entry.handle.try_send_envelope(env)
            }
        } else if ephemeral {
            entry.handle.try_send_ephemeral(ev)
        } else {
            entry.handle.try_send(ev)
        };
        if sent {
            SendToConn::Delivered
        } else {
            SendToConn::Dropped
        }
    }

    /// Detach a connection "now". See [`SessionManager::detach_at`].
    pub fn detach(&self, conn: ConnId, reason: DetachReason) -> Option<DetachOutcome> {
        self.detach_at(conn, reason, Instant::now())
    }

    /// Detach a connection at an explicit instant (`now` becomes the
    /// linkdead epoch when this was the last connection). Returns `None` if
    /// the connection was not attached.
    pub fn detach_at(
        &self,
        conn: ConnId,
        reason: DetachReason,
        now: Instant,
    ) -> Option<DetachOutcome> {
        let (_, entry) = self.conns.remove(&conn)?;
        let sess = entry.sess;
        let mut close_char: Option<CharKey> = None;
        let mut linkdead_char: Option<CharKey> = None;
        let outcome = match self.sessions.get_mut(&sess) {
            // Session already gone (concurrent close): nothing left to do.
            None => return Some(DetachOutcome::Closed),
            Some(mut s) => {
                s.conns.retain(|c| *c != conn);
                s.last_addr = entry.handle.addr;
                let li = entry.handle.last_input_at();
                if li > s.last_input_snapshot {
                    s.last_input_snapshot = li;
                }
                if !s.conns.is_empty() {
                    DetachOutcome::OthersRemain
                } else if reason.is_clean() {
                    close_char = Some(s.character);
                    DetachOutcome::Closed
                } else {
                    s.state = SessState::Linkdead {
                        since: now,
                        previous: conn,
                    };
                    linkdead_char = Some(s.character);
                    DetachOutcome::Linkdead {
                        grace: self.config.linkdead_grace,
                    }
                }
            }
        };
        if let Some(character) = close_char {
            self.sessions.remove(&sess);
            self.by_char.remove_if(&character, |_, v| *v == sess);
        }
        // Observe AFTER every map borrow above is released: the hook may
        // call back into this manager (a driver attaching a replacement
        // connection) without deadlocking on a shard.
        if let (DetachOutcome::Linkdead { grace }, Some(character)) = (outcome, linkdead_char) {
            let hook = locked(&self.linkdead_hook, "linkdead hook").clone();
            if let Some(hook) = hook {
                hook(character, grace);
            }
        }
        Some(outcome)
    }

    /// Force-close a session: drop it (and its character mapping) and detach
    /// all its connections, returning their handles so the driver can close
    /// the transports. Empty if the session was unknown.
    pub fn close_session(&self, sess: SessId) -> Vec<Arc<ConnectionHandle>> {
        let Some((_, s)) = self.sessions.remove(&sess) else {
            return Vec::new();
        };
        self.by_char.remove_if(&s.character, |_, v| *v == sess);
        s.conns
            .iter()
            .filter_map(|c| self.conns.remove(c).map(|(_, e)| e.handle))
            .collect()
    }

    // ---- linkdead reaping (driver-polled; no internal timers) -----------

    /// Remove and return every linkdead session whose grace period has
    /// elapsed as of `now`. The driver calls this from its own clock (poll
    /// or a timer armed from [`SessionManager::next_linkdead_expiry`]) and
    /// then tells the world to sweep each returned character. A session that
    /// reconnected in the meantime is not returned — reattach cancels
    /// linkdead.
    pub fn take_expired(&self, now: Instant) -> Vec<ExpiredSession> {
        let grace = self.config.linkdead_grace;
        let expired = |state: SessState| match state {
            SessState::Linkdead { since, .. } => now.saturating_duration_since(since) >= grace,
            SessState::Online => false,
        };
        let candidates: Vec<SessId> = self
            .sessions
            .iter()
            .filter(|r| expired(r.state))
            .map(|r| *r.key())
            .collect();
        let mut out = Vec::new();
        for sess in candidates {
            // Re-check under the removal lock: an attach may have revived it.
            let Some((_, s)) = self.sessions.remove_if(&sess, |_, e| expired(e.state)) else {
                continue;
            };
            self.by_char.remove_if(&s.character, |_, v| *v == sess);
            // Linkdead sessions hold no live connections; sweep defensively.
            for c in &s.conns {
                self.conns.remove(c);
            }
            out.push(ExpiredSession {
                sess,
                character: s.character,
                account: s.account,
            });
        }
        out
    }

    /// Earliest instant at which some linkdead session will expire, if any —
    /// lets the driver arm one timer instead of polling blind.
    pub fn next_linkdead_expiry(&self) -> Option<Instant> {
        let grace = self.config.linkdead_grace;
        self.sessions
            .iter()
            .filter_map(|r| match r.state {
                SessState::Linkdead { since, .. } => Some(since + grace),
                SessState::Online => None,
            })
            .min()
    }

    // ---- delivery -------------------------------------------------------
    //
    // Every session-scoped send funnels through `deliver_to_session`, the
    // single stamping path: it allocates the session's next seq, stamps an
    // Envelope (seq + ts from the injected clock + a clone of the event),
    // records it in the resume ring (a `RETAIN_LATEST` keyframe in its feed's
    // latest slot instead, 16b cut B.5), and fans out — the plain
    // Arc<OutputEvent> to ANSI connections, the Arc<Envelope> to structured
    // ones. One semantic event, two renders (treaty ruling 1); the ring is
    // recorded for every session, live connections or not, so output during
    // web linkdead replays on resume.

    /// Fan an event out to every connection of `character`'s session (treaty
    /// ruling 2: the world resolves room → characters, this resolves
    /// character → connections). The `Arc` is cloned per connection; sends
    /// never block. A character with no session reports zero deliveries; a
    /// linkdead session delivers to nobody but still records the resume
    /// ring.
    pub fn send_to_char(&self, character: CharKey, ev: Arc<OutputEvent>) -> SendReport {
        match self.by_char.get(&character).map(|r| *r) {
            Some(sess) => self.deliver_to_session(sess, &ev),
            None => SendReport::default(),
        }
    }

    /// Fan an event out to every connection of one session.
    pub fn send_to_session(&self, sess: SessId, ev: Arc<OutputEvent>) -> SendReport {
        debug_assert!(
            !matches!(*ev, OutputEvent::Narrative { .. }),
            "{NARRATIVE_RING_INVARIANT}"
        );
        self.deliver_to_session(sess, &ev)
    }

    /// Owned-event convenience over [`send_to_char`](Self::send_to_char):
    /// the world task's primary send path. Stamps seq/ts into an
    /// [`Envelope`] for the ring + structured connections and hands the
    /// plain [`OutputEvent`] to ANSI-rendering connections.
    pub fn send_event_to_char(&self, character: CharKey, event: OutputEvent) -> SendReport {
        self.send_to_char(character, Arc::new(event))
    }

    /// Owned-event convenience over
    /// [`send_to_session`](Self::send_to_session).
    pub fn send_event_to_session(&self, sess: SessId, event: OutputEvent) -> SendReport {
        debug_assert!(
            !matches!(event, OutputEvent::Narrative { .. }),
            "{NARRATIVE_RING_INVARIANT}"
        );
        self.deliver_to_session(sess, &Arc::new(event))
    }

    /// Stamp + ring + fan out one session-scoped event (see the section
    /// note above). Unknown sessions report zero deliveries.
    ///
    /// Ephemeral events (currently [`OutputEvent::Composing`]) skip the resume
    /// ring, leave `last_seq` untouched (emitting `seq: 0` to envelope sinks),
    /// and drop silently on full queues instead of flagging a slow client.
    fn deliver_to_session(&self, sess: SessId, ev: &Arc<OutputEvent>) -> SendReport {
        if is_ephemeral_event(ev) {
            let conn_ids = {
                let Some(s) = self.sessions.get(&sess) else {
                    return SendReport::default();
                };
                ConnFanout::from_slice(&s.conns)
            };
            let env = Arc::new(Envelope::new(0, (self.clock)(), (**ev).clone()));
            let mut report = SendReport::default();
            for &id in conn_ids.as_slice() {
                if let Some(e) = self.conns.get(&id) {
                    let sent = if e.handle.uses_envelopes() {
                        e.handle.try_send_envelope_ephemeral(Arc::clone(&env))
                    } else {
                        e.handle.try_send_ephemeral(Arc::clone(ev))
                    };
                    if sent {
                        report.delivered += 1;
                    }
                }
            }
            return report;
        }
        // Stamp under the session shard lock, then release it before
        // touching `conns` (one map at a time — see the struct docs).
        let stamped = {
            let Some(mut s) = self.sessions.get_mut(&sess) else {
                return SendReport::default();
            };
            s.last_seq += 1;
            let seq = s.last_seq;
            // The per-session `Envelope` clone stays — it is the residual half
            // of `T-31`: the stamp is per session, so the event is cloned into
            // each session's own envelope.
            let env = Arc::new(Envelope::new(seq, (self.clock)(), (**ev).clone()));
            // 16b cut B.5 (`T-31`, `T-61`): a whole-state keyframe replaces its
            // own feed's slot entry (see `RETAIN_LATEST`) — one map write, no
            // ring scan — and is NOT recorded in the ring; `evicted_seq` is left
            // exactly where it was. Everything else is recorded as before.
            if let Some(feed) = retained_latest_feed(ev) {
                s.latest.insert(feed.clone(), (seq, Arc::clone(&env)));
            } else {
                s.ring.push_back((seq, Arc::clone(&env)));
                while s.ring.len() > self.config.resume_ring {
                    if let Some((evicted, _)) = s.ring.pop_front() {
                        s.evicted_seq = evicted;
                    }
                }
            }
            (env, ConnFanout::from_slice(&s.conns))
        };
        let (env, conn_ids) = stamped;
        let mut report = SendReport::default();
        for &id in conn_ids.as_slice() {
            if let Some(e) = self.conns.get(&id) {
                let sent = if e.handle.uses_envelopes() {
                    e.handle.try_send_envelope(Arc::clone(&env))
                } else {
                    e.handle.try_send(Arc::clone(ev))
                };
                if sent {
                    report.delivered += 1;
                } else {
                    report.dropped.push(id);
                }
            }
        }
        report
    }

    /// Send to one specific connection (prompts, login banners, echoes).
    ///
    /// A structured connection still receives a stamped [`Envelope`] (its
    /// wire carries nothing else), but conn-scoped envelopes are **not**
    /// recorded in the resume ring — a prompt addressed to one connection
    /// must not replay to the session's other or future connections. The
    /// seq gap this leaves in the ring is harmless.
    pub fn send_to_conn(&self, conn: ConnId, ev: Arc<OutputEvent>) -> SendToConn {
        let Some(e) = self.conns.get(&conn) else {
            return self.send_to_bare(conn, ev);
        };
        if is_ephemeral_event(&ev) {
            let sent = if e.handle.uses_envelopes() {
                e.handle.try_send_envelope_ephemeral(Arc::new(Envelope::new(
                    0,
                    (self.clock)(),
                    (*ev).clone(),
                )))
            } else {
                e.handle.try_send_ephemeral(ev)
            };
            return if sent {
                SendToConn::Delivered
            } else {
                SendToConn::Dropped
            };
        }
        if !e.handle.uses_envelopes() {
            return if e.handle.try_send(ev) {
                SendToConn::Delivered
            } else {
                SendToConn::Dropped
            };
        }
        let sess = e.sess;
        let handle = Arc::clone(&e.handle);
        // Release `conns` before touching `sessions` (one map at a time).
        drop(e);
        let Some(env) = self.stamp_conn_scoped(sess, &ev) else {
            // Session vanished mid-teardown; the connection is going away
            // with it.
            return SendToConn::Unknown;
        };
        if handle.try_send_envelope(env) {
            SendToConn::Delivered
        } else {
            SendToConn::Dropped
        }
    }

    /// Deliver one authoritative result to a connection and, for a
    /// structured sink, retain it by exact commit token until acknowledged.
    ///
    /// Duplicate status lookup or replay consumes no additional retention
    /// slot. ANSI connections use the ordinary best-effort path and retain
    /// nothing because their protocol has no ACK.
    pub fn send_acknowledgeable_to_conn(
        &self,
        conn: ConnId,
        commit: ProjectedCommitToken,
        ev: Arc<OutputEvent>,
    ) -> SendToConn {
        let Some(entry) = self.conns.get(&conn) else {
            // A bare connection has no session to retain a receipt in.
            return self.send_to_bare(conn, ev);
        };
        if !entry.handle.is_structured() {
            drop(entry);
            return self.send_to_conn(conn, ev);
        }
        let sess = entry.sess;
        let handle = Arc::clone(&entry.handle);
        drop(entry);

        let env = {
            let Some(mut session) = self.sessions.get_mut(&sess) else {
                return SendToConn::Unknown;
            };
            Self::retain_receipt(
                &mut session,
                sess,
                self.config.receipt_retention,
                commit,
                Arc::clone(&ev),
            );
            session.last_seq += 1;
            Arc::new(Envelope::new(
                session.last_seq,
                (self.clock)(),
                (*ev).clone(),
            ))
        };
        if handle.try_send_envelope(env) {
            SendToConn::Delivered
        } else {
            SendToConn::Dropped
        }
    }

    /// Retain a projected receipt for a character whose originating
    /// connection has already disappeared. Returns `false` when the session
    /// was closed/reaped; durable `action/status` is then the recovery path.
    pub fn retain_acknowledgeable_for_char(
        &self,
        character: CharKey,
        commit: ProjectedCommitToken,
        ev: Arc<OutputEvent>,
    ) -> bool {
        let Some(sess) = self.by_char.get(&character).map(|entry| *entry) else {
            return false;
        };
        let Some(mut session) = self.sessions.get_mut(&sess) else {
            return false;
        };
        Self::retain_receipt(
            &mut session,
            sess,
            self.config.receipt_retention,
            commit,
            ev,
        );
        true
    }

    fn retain_receipt(
        session: &mut SessEntry,
        sess: SessId,
        capacity: usize,
        commit: ProjectedCommitToken,
        ev: Arc<OutputEvent>,
    ) {
        if capacity == 0
            || session
                .unacked_receipts
                .iter()
                .any(|(retained, _)| retained == &commit)
        {
            return;
        }
        while session.unacked_receipts.len() >= capacity {
            if let Some((evicted, _)) = session.unacked_receipts.pop_front() {
                tracing::warn!(
                    session = sess.0,
                    commit = %evicted,
                    "unacknowledged receipt retention full; durable action/status is required"
                );
            }
        }
        session.unacked_receipts.push_back((commit, ev));
    }

    /// Retire one exact structured presentation receipt for `conn`'s
    /// session. Unknown, duplicate, and cross-session ACKs are harmless
    /// no-ops and reveal no receipt existence.
    pub fn acknowledge_receipt(&self, conn: ConnId, commit: &ProjectedCommitToken) -> bool {
        let Some(entry) = self.conns.get(&conn) else {
            return false;
        };
        if !entry.handle.is_structured() {
            return false;
        }
        let sess = entry.sess;
        drop(entry);
        let Some(mut session) = self.sessions.get_mut(&sess) else {
            return false;
        };
        let before = session.unacked_receipts.len();
        session
            .unacked_receipts
            .retain(|(retained, _)| retained != commit);
        session.unacked_receipts.len() != before
    }

    /// Re-emit every still-unacknowledged semantic receipt to one structured
    /// connection with fresh monotonically increasing envelope sequences.
    /// Frames are not added to the ordinary resume ring: this ACK-gated cache
    /// is their replay authority. A full sink stops the bounded pass and
    /// leaves every receipt retained for the next reconnect.
    pub fn redeliver_unacknowledged(&self, conn: ConnId) -> SendReport {
        let Some(entry) = self.conns.get(&conn) else {
            return SendReport::default();
        };
        if !entry.handle.is_structured() {
            return SendReport::default();
        }
        let sess = entry.sess;
        let handle = Arc::clone(&entry.handle);
        drop(entry);
        let envelopes = {
            let Some(mut session) = self.sessions.get_mut(&sess) else {
                return SendReport::default();
            };
            let events: Vec<Arc<OutputEvent>> = session
                .unacked_receipts
                .iter()
                .map(|(_, event)| Arc::clone(event))
                .collect();
            events
                .into_iter()
                .map(|event| {
                    session.last_seq += 1;
                    Arc::new(Envelope::new(
                        session.last_seq,
                        (self.clock)(),
                        (*event).clone(),
                    ))
                })
                .collect::<Vec<_>>()
        };
        let mut report = SendReport::default();
        for envelope in envelopes {
            if handle.try_send_envelope(envelope) {
                report.delivered += 1;
            } else {
                report.dropped.push(conn);
                break;
            }
        }
        report
    }

    /// Number of projected receipts still awaiting an ACK in `sess`.
    #[must_use]
    pub fn unacknowledged_receipt_count(&self, sess: SessId) -> Option<usize> {
        self.sessions
            .get(&sess)
            .map(|session| session.unacked_receipts.len())
    }

    /// Allocate the session's next seq and stamp an envelope **without**
    /// ring recording (see [`send_to_conn`](Self::send_to_conn)).
    fn stamp_conn_scoped(&self, sess: SessId, ev: &Arc<OutputEvent>) -> Option<Arc<Envelope>> {
        let mut s = self.sessions.get_mut(&sess)?;
        s.last_seq += 1;
        Some(Arc::new(Envelope::new(
            s.last_seq,
            (self.clock)(),
            (**ev).clone(),
        )))
    }

    /// Send to every attached connection (`@wall`, shutdown notices).
    /// Stamped + ring-recorded per session like any session-scoped send.
    pub fn broadcast_all(&self, ev: Arc<OutputEvent>) -> SendReport {
        debug_assert!(
            !matches!(*ev, OutputEvent::Narrative { .. }),
            "{NARRATIVE_RING_INVARIANT}"
        );
        // Collect ids first: `deliver_to_session` takes the same shards
        // `iter()` would hold.
        let sessions: Vec<SessId> = self.sessions.iter().map(|s| *s.key()).collect();
        let mut report = SendReport::default();
        for sess in sessions {
            let r = self.deliver_to_session(sess, &ev);
            report.delivered += r.delivered;
            report.dropped.extend(r.dropped);
        }
        report
    }

    // ---- resume replay --------------------------------------------------

    /// The stamped envelopes a reconnecting structured client is missing:
    /// every **ring-recorded** envelope with `seq > last_seq`, merged with
    /// every per-feed latest-slot keyframe with `seq > last_seq` (16b cut B.5,
    /// see [`RETAIN_LATEST`]), oldest first by seq. `Err(TooOld)` when the gap
    /// exceeds the ring (an event after `last_seq` was already evicted) — the
    /// client must re-hydrate. A `last_seq` exactly at the newest stamp
    /// replays nothing.
    ///
    /// The `evicted_seq`/`last_seq` gate is the ring's alone and is unchanged:
    /// a slot entry is never evicted, however far the ring rolls past its seq,
    /// because it is its feed's whole truth rather than history — so it stays in
    /// the slot, and (the gate refusing any `last_seq` below `evicted_seq`) it
    /// is replayed exactly when it is newer than `last_seq`.
    ///
    /// Also `Err(TooOld)` when `last_seq` is **higher** than anything this
    /// session ever stamped (HIGH finding): per-session seqs restart at 0,
    /// so a client resuming with a seq remembered from a *prior*
    /// incarnation of this character's session (that session was reaped
    /// and a fresh one now exists under the same character) would
    /// otherwise pass the `evicted_seq` check and get `Ok(empty)` — the
    /// client reads that as "already caught up" and silently loses every
    /// event the new session ever stamps. A legitimate client can never
    /// exceed `last_seq`: conn-scoped sends
    /// ([`SessionManager::send_to_conn`]) advance it without ring-recording,
    /// but they still advance it.
    pub fn replay_since(
        &self,
        sess: SessId,
        last_seq: u64,
    ) -> Result<Vec<Arc<Envelope>>, ReplayError> {
        let s = self
            .sessions
            .get(&sess)
            .ok_or(ReplayError::UnknownSession)?;
        if last_seq < s.evicted_seq || last_seq > s.last_seq {
            return Err(ReplayError::TooOld);
        }
        let mut missed: Vec<(u64, Arc<Envelope>)> = s
            .ring
            .iter()
            .chain(s.latest.values())
            .filter(|(seq, _)| *seq > last_seq)
            .map(|(seq, env)| (*seq, Arc::clone(env)))
            .collect();
        // Seqs are unique per session (one stamping counter), so this order is
        // total and the slot's map order never reaches the client.
        missed.sort_unstable_by_key(|(seq, _)| *seq);
        Ok(missed.into_iter().map(|(_, env)| env).collect())
    }

    /// A bounded, newest-first slice of this session's own resume ring — the
    /// ring alone: a per-feed latest-slot keyframe is never backlog (16b cut
    /// B.5) — filtered by `keep` (interface plan I12 — the narrative backlog reuses
    /// the per-viewer, already-gated resume ring: every ring envelope arrived
    /// as a `SendTarget::Char` the world had already run through
    /// exclude/@ignore/perceive, so no re-gating is needed). Read-only: never
    /// touches `last_seq`/`evicted_seq`.
    ///
    /// Pages by the per-session envelope seq: entries with `seq < before_seq`
    /// (or all, when `None`), matching `keep`, newest-first, at most `limit`.
    /// `more` is set when a further match exists below the returned page;
    /// `evicted` is a conservative "older history may have rolled off" flag
    /// (true when the ring has evicted anything and this page reached the
    /// oldest retained match) — monotonic `evicted_seq`, so never a false
    /// negative. An unknown/reaped session yields `Err(UnknownSession)`; the
    /// gateway answers that reap race with an empty page (re-hydration safe).
    /// A connection with no session at all never reaches here — the bridge
    /// drops the query, as it does every unattached query.
    pub fn backlog_matching(
        &self,
        sess: SessId,
        before_seq: Option<u64>,
        limit: usize,
        keep: impl Fn(&OutputEvent) -> bool,
    ) -> Result<NarrativeBacklog, ReplayError> {
        let s = self
            .sessions
            .get(&sess)
            .ok_or(ReplayError::UnknownSession)?;
        // A zero limit would return `lines = []` with `more = true` — a
        // spurious empty terminal page. The bridge clamps to 1..=200; guard
        // here too for any future caller.
        let limit = limit.max(1);
        let mut lines: Vec<Arc<Envelope>> = Vec::new();
        for (seq, env) in s.ring.iter().rev() {
            if before_seq.is_some_and(|b| *seq >= b) {
                continue;
            }
            if keep(&env.event) {
                if lines.len() == limit {
                    // A further match exists below this page.
                    return Ok(NarrativeBacklog {
                        lines,
                        more: true,
                        evicted: false,
                    });
                }
                lines.push(Arc::clone(env));
            }
        }
        Ok(NarrativeBacklog {
            lines,
            more: false,
            evicted: s.evicted_seq > 0,
        })
    }

    /// Highest envelope seq stamped for a session so far (0 = none) — what
    /// a fresh structured connect reports as its resume baseline.
    pub fn last_seq(&self, sess: SessId) -> Option<u64> {
        self.sessions.get(&sess).map(|s| s.last_seq)
    }

    // ---- idle + flood bookkeeping ---------------------------------------

    /// Record an input line on `conn` "now" (WHO idle times).
    pub fn record_input(&self, conn: ConnId) {
        self.record_input_at(conn, Instant::now());
    }

    /// Record an input line at an explicit instant.
    pub fn record_input_at(&self, conn: ConnId, now: Instant) {
        if let Some(e) = self.conns.get(&conn) {
            e.handle.record_input_at(now);
        }
    }

    /// Charge one input line against `conn`'s flood bucket "now".
    pub fn check_input(&self, conn: ConnId) -> FloodVerdict {
        self.check_input_at(conn, Instant::now())
    }

    /// Charge one input line at an explicit instant. Unknown connections are
    /// not throttled (there is nothing to protect; treat as a caller bug).
    /// Connections of a [flood-exempt](SessionManager::set_flood_exempt)
    /// character pass without charging their bucket; bare connections are
    /// never flood-exempt and are charged against their own bucket.
    pub fn check_input_at(&self, conn: ConnId, now: Instant) -> FloodVerdict {
        // Lock discipline: never hold `conns` while touching `sessions` —
        // each map is acquired and released one at a time here.
        if self.flood_exempt_count.load(Ordering::Acquire) != 0 {
            let sess = self.conns.get(&conn).map(|e| e.sess);
            let character = sess.and_then(|s| self.sessions.get(&s).map(|s| s.character));
            if character.is_some_and(|c| self.flood_exempt.contains_key(&c)) {
                return FloodVerdict::Ok;
            }
        }
        self.check_act_flood_at(conn, now)
    }

    /// Like [`check_input`](Self::check_input), on the same bucket, but **does
    /// not honor flood-exempt**: for the player's acts that are no composed
    /// line, such as an answer to a prompt or a structured request. The exempt
    /// (mail compose, chargen) protects a multi-line paste and nothing else.
    pub fn check_act_flood(&self, conn: ConnId) -> FloodVerdict {
        self.check_act_flood_at(conn, Instant::now())
    }

    /// [`check_act_flood`](Self::check_act_flood) at an explicit instant.
    pub fn check_act_flood_at(&self, conn: ConnId, now: Instant) -> FloodVerdict {
        self.charge(conn, now, |allowances| &allowances.input)
    }

    /// Charge one query against `conn`'s bucket of its own for them, which no
    /// typed line draws on. Every kind of query counts, a panel, a content pack
    /// and a page of history alike, and flood-exempt is not honored: some are
    /// answered in the gateway, where nothing else holds them back.
    pub fn check_query_flood(&self, conn: ConnId) -> FloodVerdict {
        self.check_query_flood_at(conn, Instant::now())
    }

    /// [`check_query_flood`](Self::check_query_flood) at an explicit instant.
    pub fn check_query_flood_at(&self, conn: ConnId, now: Instant) -> FloodVerdict {
        self.charge(conn, now, |allowances| &allowances.queries)
    }

    /// Charge the bucket of `conn` that `which` picks. An unknown connection
    /// is not throttled.
    fn charge(
        &self,
        conn: ConnId,
        now: Instant,
        which: fn(&Allowances) -> &Mutex<FloodBucket>,
    ) -> FloodVerdict {
        if let Some(e) = self.conns.get(&conn) {
            return locked(which(&e.allowances), "flood bucket").check(now);
        }
        match self.bare.get(&conn) {
            Some(e) => locked(which(&e.allowances), "flood bucket").check(now),
            None => FloodVerdict::Ok,
        }
    }

    /// Whether `character` is currently [flood-exempt](Self::set_flood_exempt)
    /// (sitting in an input context — mail compose, chargen). The split
    /// gateway's M18 input-shed consults this so an input-context paste is never
    /// shed, mirroring how [`check_input_at`](Self::check_input_at) lets it
    /// bypass the throttle.
    #[must_use]
    pub fn is_char_flood_exempt(&self, character: CharKey) -> bool {
        self.flood_exempt_count.load(Ordering::Acquire) != 0
            && self.flood_exempt.contains_key(&character)
    }

    /// Mark (or clear) a character as flood-exempt: their input lines
    /// bypass the per-connection throttle while set. The world task sets
    /// this while the character sits in an input context (mail compose,
    /// chargen) — multi-line pastes are exactly what those contexts exist
    /// for, and a throttled line would silently vanish from the composed
    /// body. The flag is keyed by character, so it survives reconnects the
    /// way the input-context stack itself does.
    pub fn set_flood_exempt(&self, character: CharKey, exempt: bool) {
        match self.flood_exempt.entry(character) {
            Entry::Vacant(v) if exempt => {
                v.insert(());
                self.flood_exempt_count.fetch_add(1, Ordering::Release);
            }
            Entry::Occupied(o) if !exempt => {
                o.remove();
                self.flood_exempt_count.fetch_sub(1, Ordering::Release);
            }
            _ => {}
        }
    }

    // ---- queries --------------------------------------------------------

    /// One row per session (linkdead sessions included, with `conns == 0`),
    /// ordered by connect time. Feeds the WHO command; idle time is
    /// `now − last_input` at the caller.
    pub fn who(&self) -> Vec<SessionMeta> {
        let mut rows: Vec<SessionMeta> = self
            .sessions
            .iter()
            .map(|s| {
                let mut last_input = s.last_input_snapshot;
                let mut addr = s.last_addr;
                for (i, c) in s.conns.iter().enumerate() {
                    if let Some(e) = self.conns.get(c) {
                        let li = e.handle.last_input_at();
                        if li > last_input {
                            last_input = li;
                        }
                        if i == 0 {
                            addr = e.handle.addr;
                        }
                    }
                }
                SessionMeta {
                    sess: *s.key(),
                    character: s.character,
                    account: s.account.clone(),
                    addr,
                    connected_at: s.first_connected_at,
                    last_input,
                    conns: s.conns.len(),
                    linkdead: matches!(s.state, SessState::Linkdead { .. }),
                }
            })
            .collect();
        rows.sort_by_key(|m| (m.connected_at, m.sess.0));
        rows
    }

    /// The session a connection belongs to.
    pub fn session_of_conn(&self, conn: ConnId) -> Option<SessId> {
        self.conns.get(&conn).map(|e| e.sess)
    }

    /// The character a connection is bound to: its session's, or a bare
    /// connection's own ([`attach_bare`](Self::attach_bare)), which has no
    /// session and so no [`session_of_conn`](Self::session_of_conn).
    pub fn character_of_conn(&self, conn: ConnId) -> Option<CharKey> {
        // One map at a time (see the struct docs).
        let sess = self.conns.get(&conn).map(|e| e.sess);
        match sess {
            Some(sess) => self.character_of(sess),
            None => self.bare.get(&conn).map(|e| e.character),
        }
    }

    /// The live (or linkdead) session for a character.
    pub fn session_of_char(&self, character: CharKey) -> Option<SessId> {
        self.by_char.get(&character).map(|r| *r)
    }

    /// The named account's sole live connection to the requested character.
    pub fn exclusive_session(
        &self,
        conn: ConnId,
        character: CharKey,
        account: &str,
    ) -> Option<SessId> {
        let sess = self.session_of_conn(conn)?;
        let entry = self.sessions.get(&sess)?;
        (entry.character == character
            && entry.account == account
            && entry.conns.as_slice() == [conn])
        .then_some(sess)
    }

    /// Claim the exact previous connection's link-dead interval under the same
    /// session lock as ordinary attach and expiry. This path cannot create a
    /// new character session or join one that already has a live connection.
    pub fn resume_linkdead(
        &self,
        handle: ConnectionHandle,
        character: CharKey,
        account: &str,
        session: SessId,
        previous: ConnId,
    ) -> Result<ResumeWindow, ResumeRefusal> {
        let conn = handle.id;
        if conn == previous || self.bare.contains_key(&conn) {
            return Err(ResumeRefusal::Busy);
        }
        let indexed = self.by_char.get(&character).ok_or(ResumeRefusal::Expired)?;
        if *indexed != session {
            return Err(ResumeRefusal::Expired);
        }
        let mut entry = self
            .sessions
            .get_mut(&session)
            .ok_or(ResumeRefusal::Expired)?;
        if entry.account != account {
            return Err(ResumeRefusal::Denied);
        }
        let SessState::Linkdead {
            since,
            previous: last,
        } = entry.state
        else {
            return Err(ResumeRefusal::Busy);
        };
        if last != previous || since.elapsed() >= self.config.linkdead_grace {
            return Err(ResumeRefusal::Expired);
        }
        if !entry.conns.is_empty() {
            return Err(ResumeRefusal::Busy);
        }
        let Entry::Vacant(vacant) = self.conns.entry(conn) else {
            return Err(ResumeRefusal::Busy);
        };
        entry.last_addr = handle.addr;
        let allowances = Allowances::new(&self.config, handle.connected_at);
        entry.state = SessState::Online;
        entry.conns.push(conn);
        vacant.insert(ConnEntry {
            handle: Arc::new(handle),
            sess: session,
            allowances,
        });
        Ok(ResumeWindow {
            session,
            previous,
            since,
        })
    }

    /// Restore the original grace after a rejected world/transport admission.
    /// An intervening attach, detach, or reap wins over a stale rollback.
    pub fn restore_resume_window(
        &self,
        failed: ConnId,
        original: ResumeWindow,
    ) -> Option<Duration> {
        if let Some(mut entry) = self.sessions.get_mut(&original.session)
            && matches!(entry.state, SessState::Linkdead { previous, .. } if previous == failed)
        {
            entry.state = SessState::Linkdead {
                since: original.since,
                previous: original.previous,
            };
            return Some(
                self.config
                    .linkdead_grace
                    .saturating_sub(original.since.elapsed()),
            );
        }
        None
    }

    /// The character a session is playing.
    pub fn character_of(&self, sess: SessId) -> Option<CharKey> {
        self.sessions.get(&sess).map(|s| s.character)
    }

    /// The shared handle for a connection, bare ones included.
    pub fn conn_handle(&self, conn: ConnId) -> Option<Arc<ConnectionHandle>> {
        if let Some(e) = self.conns.get(&conn) {
            return Some(Arc::clone(&e.handle));
        }
        self.bare.get(&conn).map(|e| Arc::clone(&e.handle))
    }

    /// The live connection handles attached to a session, in attach order;
    /// empty if the session is unknown (or linkdead — no connections).
    /// Lets drivers act on a *subset* of a session's connections (e.g.
    /// `@newpassword` boots the structured/web ones and leaves SSH alone)
    /// where [`SessionManager::close_session`] would take all of them.
    #[must_use]
    pub fn conns_of_session(&self, sess: SessId) -> Vec<Arc<ConnectionHandle>> {
        // Snapshot the id list first, then resolve handles — never hold a
        // `sessions` ref while touching `conns` (see the struct docs on
        // lock order).
        let ids: Vec<ConnId> = match self.sessions.get(&sess) {
            Some(s) => s.conns.clone(),
            None => return Vec::new(),
        };
        ids.into_iter()
            .filter_map(|c| self.conns.get(&c).map(|e| Arc::clone(&e.handle)))
            .collect()
    }

    /// Whether a session is currently linkdead.
    pub fn is_linkdead(&self, sess: SessId) -> bool {
        self.sessions
            .get(&sess)
            .is_some_and(|s| matches!(s.state, SessState::Linkdead { .. }))
    }

    /// Current capabilities of a connection.
    pub fn caps(&self, conn: ConnId) -> Option<ClientCaps> {
        self.conns.get(&conn).map(|e| e.handle.caps())
    }

    /// Replace a connection's capabilities (terminal resize). Returns
    /// whether the connection was known.
    pub fn update_caps(&self, conn: ConnId, caps: ClientCaps) -> bool {
        match self.conns.get(&conn) {
            Some(e) => {
                e.handle.set_caps(caps);
                true
            }
            None => false,
        }
    }

    /// Number of attached connections. A bare connection
    /// ([`attach_bare`](Self::attach_bare)) is not one.
    pub fn connection_count(&self) -> usize {
        self.conns.len()
    }

    /// Number of sessions (linkdead included).
    pub fn session_count(&self) -> usize {
        self.sessions.len()
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::poison::tests::poison_mutex;
    use mush_proto::{ClientKind, ColorDepth};

    fn ansi_caps() -> ClientCaps {
        ClientCaps {
            kind: ClientKind::Ssh,
            color: ColorDepth::Ansi256,
            width: 80,
            height: 24,
            utf8: true,
            structured: false,
        }
    }

    /// The failure this converts away: one connection's flood bucket is
    /// poisoned by a panic, and every *other* connection's next input line
    /// used to panic on its own bucket only if it shared the lock — but this
    /// one's did so immediately, on the gateway task that owns its transport.
    /// Recovery keeps the charge the panicking task left, so the throttle it
    /// had already earned is still enforced.
    #[test]
    fn a_poisoned_flood_bucket_keeps_its_charge_and_its_connection() {
        let sessions = SessionManager::new();
        let (tx, _rx) = tokio::sync::mpsc::channel(4);
        let conn = ConnId(1);
        sessions.attach(
            ConnectionHandle::new(
                conn,
                std::net::IpAddr::from([127, 0, 0, 1]),
                ansi_caps(),
                tx,
            ),
            CharKey(7),
            "acct".to_string(),
        );

        // Spend the burst at a frozen instant so the bucket cannot refill.
        let now = Instant::now();
        let mut charged = 0;
        while sessions.check_input_at(conn, now) == FloodVerdict::Ok {
            charged += 1;
            assert!(charged < 10_000, "the bucket must be exhaustible");
        }

        {
            let entry = sessions.conns.get(&conn);
            let Some(entry) = entry else {
                panic!("the attached connection has a bucket");
            };
            poison_mutex(&entry.allowances.input);
        }

        assert_eq!(
            sessions.check_input_at(conn, now),
            FloodVerdict::Throttled,
            "the charge the panicking task left is still enforced, not reset"
        );
        assert_eq!(
            sessions.check_input_at(conn, now + Duration::from_secs(3_600)),
            FloodVerdict::Ok,
            "and the bucket keeps refilling, so the connection is not stuck"
        );
    }

    /// **16b cut B.5 (`T-61`)**: only a keyframe is ever retained latest-only.
    /// A `Delta` that carries the marker is history on top of its keyframe, so
    /// it answers `None` and is recorded in the ring like any other event —
    /// it can never evict the base it applies to.
    #[test]
    fn a_delta_with_the_retain_marker_is_not_retained_latest() {
        let payload = serde_json::json!({
            "schema": { "id": "arena.cockpit", "version": 1, "retain": RETAIN_LATEST },
        });
        let keyframe = OutputEvent::Panel {
            feed: "arena.cockpit".into(),
            kind: PanelFrameKind::Keyframe,
            data: payload.clone(),
        };
        let delta = OutputEvent::Panel {
            feed: "arena.cockpit".into(),
            kind: PanelFrameKind::Delta,
            data: payload,
        };
        assert_eq!(
            retained_latest_feed(&keyframe).map(SmolStr::as_str),
            Some("arena.cockpit")
        );
        assert_eq!(retained_latest_feed(&delta), None);
    }

    fn structured_caps() -> ClientCaps {
        ClientCaps {
            kind: ClientKind::Web,
            color: ColorDepth::TrueColor,
            width: 80,
            height: 24,
            utf8: true,
            structured: true,
        }
    }

    #[test]
    fn composing_is_ephemeral_and_never_evicts_ring_or_flags_slow_client() {
        let cfg = SessionConfig {
            resume_ring: 4,
            ..SessionConfig::default()
        };
        let sessions = SessionManager::with_config(cfg);
        let (tx_web, mut rx_web) = tokio::sync::mpsc::channel(1);
        let (tx_ansi, mut rx_ansi) = tokio::sync::mpsc::channel(1);
        let addr = std::net::IpAddr::from([127, 0, 0, 1]);
        let alice = mush_proto::ObjRef {
            id: "#1".to_string(),
            name: "Alice".to_string(),
        };

        let (sess, outcome) = sessions.attach(
            ConnectionHandle::new_structured(ConnId(1), addr, structured_caps(), tx_web),
            CharKey(10),
            "acct".to_string(),
        );
        assert_eq!(outcome, AttachOutcome::New);
        let (sess2, _) = sessions.attach(
            ConnectionHandle::new(ConnId(2), addr, ansi_caps(), tx_ansi),
            CharKey(10),
            "acct".to_string(),
        );
        assert_eq!(sess, sess2);

        // Fill both 1-slot queues with a real ring-recorded event.
        let report = sessions.send_event_to_char(
            CharKey(10),
            OutputEvent::Sys(mush_proto::RichText::plain("hello")),
        );
        assert_eq!(report.delivered, 2);
        assert!(report.dropped.is_empty());
        assert_eq!(sessions.last_seq(sess), Some(1));

        // Flood with 20 Composing events while both bystander queues are full.
        for i in 0..20 {
            let r = sessions.send_event_to_char(
                CharKey(10),
                OutputEvent::Composing {
                    actor: alice.clone(),
                    active: i % 2 == 0,
                },
            );
            assert_eq!(r.delivered, 0);
            assert!(
                r.dropped.is_empty(),
                "ephemeral Composing must never report a slow-client drop"
            );
        }

        // Neither connection is flagged as having dropped output.
        for conn in [ConnId(1), ConnId(2)] {
            let handle = sessions.conn_handle(conn);
            assert!(
                handle.is_some_and(|h| !h.output_dropped()),
                "Composing overflow must not set output_dropped on {conn:?}"
            );
        }

        // Sequence counter and resume ring were untouched.
        assert_eq!(sessions.last_seq(sess), Some(1));
        let replayed = sessions.replay_since(sess, 0);
        assert!(
            replayed.as_ref().is_ok_and(|envs| {
                envs.len() == 1 && envs.first().is_some_and(|e| {
                    e.seq == 1
                        && matches!(&e.event, OutputEvent::Sys(rt) if rt.to_plain_text() == "hello")
                })
            }),
            "Composing must never enter or evict the resume ring: {replayed:?}"
        );

        // Drain the queued Sys event; subsequent Composing delivers out-of-band with seq == 0.
        assert!(rx_web.try_recv().is_ok());
        assert!(rx_ansi.try_recv().is_ok());
        let r = sessions.send_event_to_char(
            CharKey(10),
            OutputEvent::Composing {
                actor: alice,
                active: true,
            },
        );
        assert_eq!(r.delivered, 2);
        assert!(r.dropped.is_empty());
        assert_eq!(sessions.last_seq(sess), Some(1));
        let env = rx_web.try_recv();
        assert!(
            env.as_ref().is_ok_and(|e| e.seq == 0
                && matches!(&e.event, OutputEvent::Composing { actor, active } if actor.name == "Alice" && *active)),
            "expected out-of-band seq=0 Composing envelope, got {env:?}"
        );
    }

    #[test]
    fn attach_rejects_duplicate_conn_id_without_overwriting() {
        let sessions = SessionManager::new();
        let addr = std::net::IpAddr::from([127, 0, 0, 1]);
        let (tx1, mut rx1) = tokio::sync::mpsc::channel(4);
        let (tx_dup1, _rx_dup1) = tokio::sync::mpsc::channel(4);
        let (tx_dup2, _rx_dup2) = tokio::sync::mpsc::channel(4);

        let (sess1, out1) = sessions.attach(
            ConnectionHandle::new(ConnId(1), addr, ansi_caps(), tx1),
            CharKey(1),
            "alice".to_string(),
        );
        assert_eq!(out1, AttachOutcome::New);

        // Duplicate ConnId against a different character must be rejected cleanly.
        let (dup_sess, dup_out) = sessions.attach(
            ConnectionHandle::new(ConnId(1), addr, ansi_caps(), tx_dup1),
            CharKey(2),
            "bob".to_string(),
        );
        assert_eq!(dup_out, AttachOutcome::Duplicate);
        assert_eq!(dup_sess, sess1);
        assert_eq!(sessions.session_of_char(CharKey(2)), None);
        assert_eq!(sessions.character_of_conn(ConnId(1)), Some(CharKey(1)));
        assert_eq!(sessions.session_count(), 1);
        assert_eq!(sessions.connection_count(), 1);

        // Duplicate ConnId against the same character must also be rejected cleanly.
        let (dup_same_sess, dup_same_out) = sessions.attach(
            ConnectionHandle::new(ConnId(1), addr, ansi_caps(), tx_dup2),
            CharKey(1),
            "alice".to_string(),
        );
        assert_eq!(dup_same_out, AttachOutcome::Duplicate);
        assert_eq!(dup_same_sess, sess1);
        assert_eq!(sessions.conns_of_session(sess1).len(), 1);

        // Original connection handle is intact and still receives events.
        let rep = sessions.send_event_to_char(
            CharKey(1),
            OutputEvent::Sys(mush_proto::RichText::plain("still-alice")),
        );
        assert_eq!(rep.delivered, 1);
        assert!(rx1.try_recv().is_ok());

        // Duplicate against an existing bare connection must also be rejected.
        let (tx_bare, _rx_bare) = tokio::sync::mpsc::channel(4);
        let (tx_bare_dup, _rx_bare_dup) = tokio::sync::mpsc::channel(4);
        assert!(sessions.attach_bare(
            ConnectionHandle::new(ConnId(2), addr, ansi_caps(), tx_bare),
            CharKey(3),
        ));
        let (_, bare_dup_out) = sessions.attach(
            ConnectionHandle::new(ConnId(2), addr, ansi_caps(), tx_bare_dup),
            CharKey(4),
            "dave".to_string(),
        );
        assert_eq!(bare_dup_out, AttachOutcome::Duplicate);
        assert_eq!(sessions.session_of_char(CharKey(4)), None);
        assert_eq!(sessions.character_of_conn(ConnId(2)), Some(CharKey(3)));
    }

    #[test]
    fn check_input_at_throttles_bare_connections() {
        let sessions = SessionManager::new();
        let (tx, _rx) = tokio::sync::mpsc::channel(4);
        let conn = ConnId(42);
        assert!(sessions.attach_bare(
            ConnectionHandle::new(
                conn,
                std::net::IpAddr::from([127, 0, 0, 1]),
                ansi_caps(),
                tx,
            ),
            CharKey(7),
        ));
        // Even if the bound character is flood-exempt, a bare connection is throttled.
        sessions.set_flood_exempt(CharKey(7), true);
        let now = Instant::now();
        let mut ok_count = 0;
        while sessions.check_input_at(conn, now) == FloodVerdict::Ok {
            ok_count += 1;
            assert!(ok_count < 10_000, "bare flood bucket must be exhaustible");
        }
        assert!(ok_count > 0);
        assert_eq!(sessions.check_input_at(conn, now), FloodVerdict::Throttled);
    }

    #[test]
    fn flood_exempt_count_tracks_repeated_toggles_accurately() {
        let sessions = SessionManager::new();
        let addr = std::net::IpAddr::from([127, 0, 0, 1]);
        let (tx, _rx) = tokio::sync::mpsc::channel(4);
        let (_, outcome) = sessions.attach(
            ConnectionHandle::new(ConnId(1), addr, ansi_caps(), tx),
            CharKey(10),
            "alice".to_string(),
        );
        assert_eq!(outcome, AttachOutcome::New);
        assert!(!sessions.is_char_flood_exempt(CharKey(10)));

        // Duplicate enables and disables must never drift the atomic count.
        sessions.set_flood_exempt(CharKey(10), true);
        sessions.set_flood_exempt(CharKey(10), true);
        assert!(sessions.is_char_flood_exempt(CharKey(10)));
        assert_eq!(sessions.flood_exempt_count.load(Ordering::Acquire), 1);

        sessions.set_flood_exempt(CharKey(11), true);
        assert_eq!(sessions.flood_exempt_count.load(Ordering::Acquire), 2);

        sessions.set_flood_exempt(CharKey(10), false);
        sessions.set_flood_exempt(CharKey(10), false);
        assert!(!sessions.is_char_flood_exempt(CharKey(10)));
        assert!(sessions.is_char_flood_exempt(CharKey(11)));
        assert_eq!(sessions.flood_exempt_count.load(Ordering::Acquire), 1);

        sessions.set_flood_exempt(CharKey(11), false);
        assert!(!sessions.is_char_flood_exempt(CharKey(11)));
        assert_eq!(sessions.flood_exempt_count.load(Ordering::Acquire), 0);
    }
}
