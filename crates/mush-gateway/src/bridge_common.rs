//! The transport-agnostic half of the game bridges: everything the SSH
//! bridge ([`crate::ssh_bridge::SshBridge`]) and the web bridge
//! ([`crate::web_bridge::WebBridge`]) share — account auth/creation over
//! the [`AuthBackend`], the session attach/enter-game flow, input handling
//! (sanitation, `QUIT`, flood), the disconnect/linkdead flow, and the
//! [`IpGuard`] pass-throughs.
//!
//! ## Division of labor (identical for both transports)
//!
//! - The **transport** owns its socket, its wire (ANSI render vs. JSON
//!   envelopes — the [`Sink`](mush_session::Sink) it builds the
//!   [`ConnectionHandle`] with), and closes when the session detaches
//!   (output sender dropped) or a `Disconnect` event arrives.
//! - The **bridge core** owns everything game-side: argon2 checks via the
//!   [`AuthBackend`] (on the blocking pool), the [`SessionManager`]
//!   attach/detach lifecycle, flood control, input sanitation, `QUIT`,
//!   linkdead grace reaping, and the [`IpGuard`].
//! - Failure counting: the core **never** records auth failures itself;
//!   the transport calls [`GameBridge::auth_failed`] for every failed
//!   attempt, so each failure is counted exactly once. Likewise the
//!   transport gates on [`GameBridge::is_ip_blocked`] before every auth
//!   attempt.

mod legal_action;

use std::collections::{BTreeMap, HashMap};
use std::fmt;
use std::net::IpAddr;
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};

use mush_core::{DisconnectKind, ObjId, PerceivedRef, ProjectedLegalAction, ProjectedTargetSchema};
use mush_ipc::{
    ActionSend, ConnectionAdmission, GatewayAction, GatewayLink, InputSend,
    MAX_RESPOND_CHOICE_ID_BYTES, MAX_RESPOND_EPOCH_BYTES, ServiceReq, ServiceResp, ToServer,
    WireInbound,
};
// Shared with the SSH transport's own line cap (`mush-net-ssh::editor`) so
// both agree on one bound (MEDIUM finding).
use mush_net_ssh::MAX_LINE_CHARS;
use mush_proto::{
    ActionStatusId, LegalActionInteger, LegalActionParameters, LegalActionScalar,
    MAX_LEGAL_ACTION_PARAMETER_BYTES, MAX_LEGAL_ACTION_PARAMETERS, MAX_VIEW_WIRE_INTEGER, ObjRef,
    OutputEvent, PanelFrameKind, ProjectedActionReceipt, ProjectedActionStatus,
    ProjectedCommitToken, RespondChoice, RichText, ViewEnvelope,
};
use mush_session::{
    ConnId, ConnectionHandle, DetachOutcome, DetachReason, FloodVerdict, SendToConn, SessId,
    SessionManager, sanitize_line,
};
use serde::{Deserialize, Deserializer, de};
use smol_str::SmolStr;

use mush_config::ipguard::IpGuard;

use crate::accounts::{AuthBackend, AuthCheckOutcome, AuthOutcome, CreateErr};
use crate::delivery::{char_key, char_key_obj, send_event_to_conn};
use crate::drain::{CloseWay, GatewayDrain, GatewaySession, LiveGuard};
use crate::poison::locked;

/// QUIT/boot may wait briefly for an exact delivery acknowledgement, but a
/// wedged world must not hold a transport forever. Busy admission is retried a
/// small, fixed number of times inside one total deadline; every other failure
/// is an explicit degraded teardown.
const DELIVERY_BARRIER_ATTEMPTS: usize = 3;
const DELIVERY_BARRIER_TIMEOUT: Duration = Duration::from_secs(5);
const DELIVERY_BARRIER_RETRY_DELAY: Duration = Duration::from_millis(25);

/// How long, and how patiently, one ordered barrier waits.
#[derive(Clone, Copy, Debug)]
struct BarrierPolicy {
    /// The whole barrier's deadline.
    timeout: Duration,
    /// How many `Busy` answers end it; `None` retries until the deadline.
    busy_attempts: Option<usize>,
    /// The longest pause between `Busy` retries; each pause doubles up to it.
    max_retry_delay: Duration,
}

/// QUIT/boot's bounded teardown barrier: the policy above, as it was.
const TEARDOWN_BARRIER: BarrierPolicy = BarrierPolicy {
    timeout: DELIVERY_BARRIER_TIMEOUT,
    busy_attempts: Some(DELIVERY_BARRIER_ATTEMPTS),
    max_retry_delay: DELIVERY_BARRIER_RETRY_DELAY,
};

/// A command's reply barrier. A world that is alive but working (a match
/// start's commit, a full defer queue) answers `Busy`, which the server
/// documents as retryable, or takes longer than a teardown may wait. Ending the
/// player's connection then costs a session for a slow command, so this retries
/// `Busy` with backoff until a longer deadline; past it, the producer counts as
/// unresponsive and the connection ends as before.
const REPLY_BARRIER: BarrierPolicy = BarrierPolicy {
    timeout: Duration::from_secs(30),
    busy_attempts: None,
    max_retry_delay: Duration::from_millis(250),
};

/// How one ordered delivery barrier ended.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum BarrierEnd {
    /// The exact `Barrier` came back.
    Completed,
    /// The boundary went down under the request: the producer that owed the
    /// reply is gone with it, so none of its output can arrive late.
    LinkLost,
    /// Busy, unavailable, timed out or answered with the wrong response: the
    /// producer may still be live and emitting.
    Failed,
}

/// Hard cap on one narrative-backlog reply (interface plan I12), mirroring the
/// comsys `MAX_BACKLOG_LIMIT`. The ring itself is only `resume_ring` deep, so a
/// single pull can never exceed it.
const MAX_NARRATIVE_BACKLOG: usize = 200;

fn render_legal_action_list(offers: &[ProjectedLegalAction]) -> String {
    let mut text = String::from("Available actions:");
    for offer in offers {
        let presentation = offer.presentation();
        text.push_str("\n  +act ");
        text.push_str(&presentation.verb);
        text.push_str(" — ");
        text.push_str(&presentation.label);
        if !presentation.help.is_empty() {
            text.push_str(": ");
            text.push_str(&presentation.help);
        }
    }
    text
}

#[derive(Debug, PartialEq)]
struct LineActionSelection {
    verb: String,
    subject: PerceivedRef,
    parameters: serde_json::Value,
}

fn strip_ascii_keyword<'a>(input: &'a str, keyword: &str) -> Option<&'a str> {
    let (head, tail) = input.split_once(char::is_whitespace)?;
    head.eq_ignore_ascii_case(keyword).then(|| tail.trim())
}

fn parse_line_subject(argument: &str) -> Result<PerceivedRef, &'static str> {
    let id = argument
        .trim()
        .strip_prefix('#')
        .and_then(|value| value.parse::<u32>().ok())
        .filter(|value| *value != 0)
        .ok_or("Action subjects use #<object>.")?;
    Ok(PerceivedRef::KnownObject {
        id: ObjId(id),
        revision: 1,
    })
}

struct FlatLineScalar(LegalActionScalar);

impl<'de> Deserialize<'de> for FlatLineScalar {
    fn deserialize<D: Deserializer<'de>>(d: D) -> Result<Self, D::Error> {
        struct ScalarVisitor;

        impl de::Visitor<'_> for ScalarVisitor {
            type Value = FlatLineScalar;

            fn expecting(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
                f.write_str("a boolean, exact integer, or bounded text scalar")
            }

            fn visit_bool<E: de::Error>(self, value: bool) -> Result<Self::Value, E> {
                Ok(FlatLineScalar(LegalActionScalar::Boolean { value }))
            }

            fn visit_i64<E: de::Error>(self, value: i64) -> Result<Self::Value, E> {
                LegalActionInteger::new(value.to_string())
                    .map(|value| FlatLineScalar(LegalActionScalar::Integer { value }))
                    .map_err(E::custom)
            }

            fn visit_u64<E: de::Error>(self, value: u64) -> Result<Self::Value, E> {
                let signed =
                    i64::try_from(value).map_err(|_| E::custom("integer is out of range"))?;
                self.visit_i64(signed)
            }

            fn visit_str<E: de::Error>(self, value: &str) -> Result<Self::Value, E> {
                Ok(FlatLineScalar(LegalActionScalar::Text {
                    value: value.to_owned(),
                }))
            }

            fn visit_string<E: de::Error>(self, value: String) -> Result<Self::Value, E> {
                Ok(FlatLineScalar(LegalActionScalar::Text { value }))
            }
        }

        d.deserialize_any(ScalarVisitor)
    }
}

struct FlatLineParameters(LegalActionParameters);

impl<'de> Deserialize<'de> for FlatLineParameters {
    fn deserialize<D: Deserializer<'de>>(d: D) -> Result<Self, D::Error> {
        struct MapVisitor;

        impl<'de> de::Visitor<'de> for MapVisitor {
            type Value = FlatLineParameters;

            fn expecting(&self, f: &mut fmt::Formatter<'_>) -> fmt::Result {
                f.write_str("a flat JSON object of bounded distinct scalar parameters")
            }

            fn visit_map<M: de::MapAccess<'de>>(self, mut map: M) -> Result<Self::Value, M::Error> {
                let mut values = BTreeMap::new();
                while let Some(key) = map.next_key::<String>()? {
                    if values.len() == MAX_LEGAL_ACTION_PARAMETERS || values.contains_key(&key) {
                        return Err(de::Error::custom("too many or duplicate parameters"));
                    }
                    let scalar = map.next_value::<FlatLineScalar>()?;
                    values.insert(key, scalar.0);
                }
                LegalActionParameters::new(values)
                    .map(FlatLineParameters)
                    .map_err(de::Error::custom)
            }
        }

        d.deserialize_map(MapVisitor)
    }
}

fn is_legal_action_line(trimmed: &str) -> bool {
    let command = trimmed
        .split_once(char::is_whitespace)
        .map_or(trimmed, |(cmd, _)| cmd);
    command.eq_ignore_ascii_case("action/status")
        || command.eq_ignore_ascii_case("+action/status")
        || command.eq_ignore_ascii_case("+actions")
        || command.eq_ignore_ascii_case("+act")
}

fn parse_line_action(argument: &str) -> Result<LineActionSelection, &'static str> {
    let argument = argument.trim();
    let (verb, mut rest) = argument
        .split_once(char::is_whitespace)
        .map_or((argument, ""), |(verb, rest)| (verb, rest.trim()));
    if verb.is_empty() {
        return Err("Usage: +act <verb> [on #<object>] [with <json object>]");
    }
    let subject = if let Some(after_on) = strip_ascii_keyword(rest, "on") {
        let (object, after_object) = after_on
            .split_once(char::is_whitespace)
            .map_or((after_on, ""), |(object, tail)| (object, tail.trim()));
        let subject =
            parse_line_subject(object).map_err(|_| "Action subjects use on #<object>.")?;
        rest = after_object;
        subject
    } else {
        PerceivedRef::SelfActor
    };
    if let Some(after_with) = strip_ascii_keyword(rest, "with") {
        rest = after_with.trim();
    }
    let parameters = if rest.is_empty() {
        serde_json::json!({})
    } else {
        if rest.len() > MAX_LEGAL_ACTION_PARAMETER_BYTES {
            return Err("Action parameters must be one flat JSON object of bounded scalar values.");
        }
        let parsed: FlatLineParameters = serde_json::from_str(rest).map_err(
            |_| "Action parameters must be one flat JSON object of bounded scalar values.",
        )?;
        parsed.0.to_json().map_err(
            |_| "Action parameters must be one flat JSON object of bounded scalar values.",
        )?
    };
    Ok(LineActionSelection {
        verb: verb.to_owned(),
        subject,
        parameters,
    })
}

/// One character offered on a character-select surface (welcome screen,
/// web character picker). The `id` is a widened `ObjId`, opaque to
/// transports.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct CharSummary {
    /// Character key (a widened `ObjId`; opaque to the transport).
    pub id: u64,
    /// Character name.
    pub name: String,
}

/// Result of an account credential check.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum AuthResult {
    /// Credentials good.
    Ok {
        /// Account name in registered display case.
        account: String,
        /// The account's characters.
        characters: Vec<CharSummary>,
    },
    /// Unknown account or wrong password (deliberately indistinguishable).
    Denied,
}

/// Result of an account credential check that keeps Argon2id concurrency
/// saturation distinct from bad credentials (HIGH-3).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum AuthCheckResult {
    /// Credentials good.
    Ok {
        /// Account name in registered display case.
        account: String,
        /// The account's characters.
        characters: Vec<CharSummary>,
    },
    /// Unknown account, wrong password, or blocked address.
    Denied,
    /// Argon2id concurrency budget saturated; transient overload.
    Busy,
}

/// Why [`GameBridge::enter_game`] refused.
///
/// (The per-IP concurrent-connection cap is enforced by the transport at
/// accept time via its `connection_opened` hook, not here.)
#[derive(Clone, Debug, PartialEq, Eq, thiserror::Error)]
pub enum ConnectErr {
    #[error("the previous connection's recovery window has ended")]
    ResumeExpired,
    /// The character does not belong to that account.
    #[error("that is not your character")]
    NotYourCharacter,
    /// The world task is gone (shutdown in progress).
    #[error("the game is shutting down")]
    WorldGone,
    /// The split boundary is in its restart gap (doc 33 GG.1): the server is
    /// down and the gateway is waiting for its unit to bring it back.
    #[error("the server is restarting; hold on and try again in a moment")]
    Restarting,
    /// The gap has outlasted the server unit's start limit: staff are paged.
    #[error("the server is down and staff have been paged; please try again later")]
    ServerDown,
    /// The split boundary is live, but bounded lifecycle/IPC custody is full.
    #[error("the game is busy; please try again in a moment")]
    Busy,
    /// The boundary is live and the server answered, but did not bind this
    /// connection to the character: a hard boot or recovery mode refusing
    /// connection hooks, or (doc 33 GG.2) a connection id another gateway
    /// already holds, which the server log names under
    /// `IPC-DUPLICATE-CONN-ID`.
    #[error(
        "the server did not admit this connection; try again, and tell staff if it keeps happening"
    )]
    NotAdmitted,
}

/// What the transport should do after feeding a line.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum LineOutcome {
    /// Keep reading.
    Continue,
    /// Flush pending output and close the connection (player quit).
    Close,
}

/// What [`GameBridge::enter_game`] established.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct EnterOutcome {
    /// The session the connection joined (fresh or existing).
    pub sess: SessId,
    /// The highest envelope seq already stamped for the session **before**
    /// this connection's own entry output (0 for a fresh session) — the
    /// web `SessionStart::resume_from` baseline; meaningless-but-harmless
    /// for ANSI transports.
    pub resume_from: u64,
}

/// The shared game-side bridge core. Both transport bridges hold one and
/// delegate; it is generic over [`AuthBackend`] so the store-backed
/// implementation and test fakes slot in identically.
pub struct GameBridge<A: AuthBackend + 'static> {
    pub(crate) accounts: Arc<A>,
    pub(crate) sessions: Arc<SessionManager>,
    /// The protocol-typed handle to the server half (M16a). The bridges speak
    /// `mush-ipc` [`ToServer`]/[`ServiceReq`] through this trait object, never a
    /// concrete world handle; the in-process impl wraps the world-task mpsc, and
    /// M16b swaps in a socket client.
    pub(crate) link: Arc<dyn GatewayLink>,
    pub(crate) guard: Arc<IpGuard>,
    /// Public semantic-view generation for this gateway lifetime. A gateway
    /// restart changes it, so replayed deltas can never attach to pre-restart
    /// client state accidentally.
    view_generation: u64,
    /// Per-connection/per-view sequence. Entries are removed with the
    /// connection, keeping projection bookkeeping bounded by live transport
    /// state rather than historical connection IDs.
    view_sequences: Mutex<HashMap<(u64, &'static str), u64>>,
    /// The generation's drain (doc 33 §4.5), when the gateway has one: every
    /// attached connection is counted and registered there, so a drain can
    /// warn it, close it, and know when the generation is empty.
    drain: Option<Arc<GatewayDrain>>,
    /// The live guards of this bridge's attached connections, dropped with
    /// the connection ([`GameBridge::disconnected`]).
    live: Mutex<HashMap<ConnId, LiveGuard>>,
}

impl<A: AuthBackend + 'static> GameBridge<A> {
    /// Wire the core. Takes the in-process world handle (any [`GatewayLink`],
    /// e.g. `mush_server::world_task::WorldHandle`) and holds it behind the
    /// trait, so every game-side call crosses the boundary as a `mush-ipc`
    /// protocol message.
    pub fn new(
        accounts: Arc<A>,
        sessions: Arc<SessionManager>,
        world: impl GatewayLink + 'static,
        guard: Arc<IpGuard>,
    ) -> GameBridge<A> {
        Self::with_link(accounts, sessions, Arc::new(world), guard)
    }

    /// Wire the core with an explicit [`GatewayLink`] (M16b). The all-in-one
    /// [`new`](GameBridge::new) wraps an in-process world handle; the forked
    /// `mush-gateway` passes a socket-client link that serializes every
    /// `mush-ipc` message to the server process.
    pub fn with_link(
        accounts: Arc<A>,
        sessions: Arc<SessionManager>,
        link: Arc<dyn GatewayLink>,
        guard: Arc<IpGuard>,
    ) -> GameBridge<A> {
        GameBridge {
            accounts,
            sessions,
            link,
            guard,
            view_generation: (rand::random::<u64>() & MAX_VIEW_WIRE_INTEGER).max(1),
            view_sequences: Mutex::new(HashMap::new()),
            drain: None,
            live: Mutex::new(HashMap::new()),
        }
    }

    /// Count and reach this bridge's attached connections through `drain`
    /// (doc 33 §4.5). The split gateway hands every bridge the one drain of
    /// its generation; `mushd` and the tests have none.
    pub(crate) fn set_drain(&mut self, drain: Arc<GatewayDrain>) {
        self.drain = Some(drain);
    }

    /// An attached connection joins the generation's live set (doc 33 §4.6:
    /// the connection is the unit): counted until it disconnects, reachable
    /// for the drain's warnings and closed its transport's way at the
    /// deadline. Nothing without a drain. Called by the transports once
    /// `enter_game` (or a web resume) has succeeded; a connection still at
    /// the login prompt is not live.
    pub(crate) fn watch_connection(&self, conn: ConnId, close: CloseWay) {
        let Some(drain) = &self.drain else {
            return;
        };
        let guard = drain.enter(conn.0);
        drain.register(
            conn.0,
            GatewaySession::new(conn, Arc::clone(&self.sessions), close),
        );
        let mut live = locked(&self.live, "live connections");
        live.insert(conn, guard);
        // Some server-initiated closes bypass `disconnected` (the note on
        // the view-sequence table): prune against the authoritative session
        // table so no guard outlives its connection and holds the drain open.
        live.retain(|c, _| *c == conn || self.sessions.conn_handle(*c).is_some());
    }

    fn next_view_sequence(&self, conn: ConnId, view: &'static str) -> Option<u64> {
        let mut sequences = locked(&self.view_sequences, "semantic-view sequence table");
        // Some server-initiated closes bypass `GameBridge::disconnected`.
        // Opportunistic exact pruning against the authoritative local
        // connection table keeps this side index bounded in those paths too.
        sequences.retain(|(owned_conn, _), _| {
            self.sessions.session_of_conn(ConnId(*owned_conn)).is_some()
        });
        let sequence = sequences.entry((conn.0, view)).or_insert(0);
        let next = sequence
            .checked_add(1)
            .filter(|next| *next <= MAX_VIEW_WIRE_INTEGER)?;
        *sequence = next;
        Some(next)
    }

    fn forget_view_sequences(&self, conn: ConnId) {
        locked(&self.view_sequences, "semantic-view sequence table")
            .retain(|(owned_conn, _), _| *owned_conn != conn.0);
    }

    /// Await the exact world-delivery barrier used before a local transport
    /// teardown. This is deliberately bounded: an exact `Barrier` is the only
    /// success response, `Busy` gets a few retries, and boundary/protocol/world
    /// failures return `false` for an explicit degraded detach.
    pub(crate) async fn delivery_barrier(&self, conn: ConnId, operation: &'static str) -> bool {
        self.ordered_barrier(conn, operation, ServiceReq::Barrier, TEARDOWN_BARRIER)
            .await
            == BarrierEnd::Completed
    }

    async fn ordered_barrier(
        &self,
        conn: ConnId,
        operation: &'static str,
        request: ServiceReq,
        policy: BarrierPolicy,
    ) -> BarrierEnd {
        let deadline = Instant::now() + policy.timeout;
        let mut delay = DELIVERY_BARRIER_RETRY_DELAY.min(policy.max_retry_delay);
        let mut attempt = 0_usize;
        loop {
            attempt += 1;
            let remaining = deadline.saturating_duration_since(Instant::now());
            if remaining.is_zero() {
                break;
            }
            let response =
                match tokio::time::timeout(remaining, self.link.request(request.clone())).await {
                    Ok(response) => response,
                    Err(_) => {
                        tracing::warn!(conn = conn.0, operation, "delivery barrier timed out");
                        return BarrierEnd::Failed;
                    }
                };
            match response {
                Some(ServiceResp::Barrier) => return BarrierEnd::Completed,
                Some(ServiceResp::Busy)
                    if policy.busy_attempts.is_none_or(|limit| attempt < limit) =>
                {
                    tracing::warn!(
                        conn = conn.0,
                        operation,
                        attempt,
                        "delivery barrier admission busy; retrying"
                    );
                    let remaining = deadline.saturating_duration_since(Instant::now());
                    tokio::time::sleep(delay.min(remaining)).await;
                    delay = delay.saturating_mul(2).min(policy.max_retry_delay);
                }
                Some(ServiceResp::Busy) => {
                    tracing::warn!(
                        conn = conn.0,
                        operation,
                        attempts = attempt,
                        "delivery barrier remained busy; degrading to bounded teardown"
                    );
                    return BarrierEnd::Failed;
                }
                Some(ServiceResp::Unavailable) => {
                    tracing::warn!(
                        conn = conn.0,
                        operation,
                        "delivery barrier unavailable; degrading to bounded teardown"
                    );
                    return BarrierEnd::Failed;
                }
                None => {
                    tracing::warn!(
                        conn = conn.0,
                        operation,
                        "delivery barrier lost its boundary; degrading to bounded teardown"
                    );
                    return BarrierEnd::LinkLost;
                }
                Some(other) => {
                    tracing::error!(
                        conn = conn.0,
                        operation,
                        ?other,
                        "delivery barrier returned the wrong response type"
                    );
                    return BarrierEnd::Failed;
                }
            }
        }
        tracing::warn!(
            conn = conn.0,
            operation,
            "delivery barrier deadline elapsed; degrading to bounded teardown"
        );
        BarrierEnd::Failed
    }

    /// The actor a connection is playing, if attached; for a bare connection
    /// ([`enter_bare`](GameBridge::enter_bare)), the actor it is bound to.
    pub fn actor_of(&self, conn: ConnId) -> Option<ObjId> {
        self.sessions.character_of_conn(conn).map(char_key_obj)
    }

    /// Route a client's answer to a server-initiated request (interface plan
    /// I10, D-I-21). Charges the input flood bucket strictly (never
    /// `flood_exempt`, HIGH-2), bounds `epoch` and sanitizes/bounds choice
    /// text (HIGH-1, SAN-M6), sends via the bounded sheddable `to_server_input`
    /// lane, never idle-stamps, and drops invalid/throttled/unattached answers
    /// silently (the server applies the deadline default).
    pub async fn respond(&self, conn: u64, id: u64, epoch: String, choice: RespondChoice) {
        let conn_id = ConnId(conn);
        if self.sessions.check_act_flood(conn_id) == FloodVerdict::Throttled {
            return;
        }
        if epoch.len() > MAX_RESPOND_EPOCH_BYTES || epoch.chars().any(char::is_control) {
            return;
        }
        let choice = match choice {
            RespondChoice::Confirm(v) => RespondChoice::Confirm(v),
            RespondChoice::Cancel => RespondChoice::Cancel,
            RespondChoice::Choose(opt) => {
                if opt.len() > MAX_RESPOND_CHOICE_ID_BYTES {
                    return;
                }
                let clean = sanitize_line(opt.as_str());
                RespondChoice::Choose(SmolStr::from(clean))
            }
            RespondChoice::Text(text) => {
                if text.len() > MAX_LINE_CHARS.saturating_mul(4) {
                    return;
                }
                let clean = sanitize_line(&text);
                if clean.chars().count() > MAX_LINE_CHARS {
                    return;
                }
                RespondChoice::Text(clean)
            }
        };
        let Some(actor) = self.actor_of(conn_id) else {
            return;
        };
        let _ = self
            .link
            .to_server_input(ToServer::Inbound(WireInbound::Respond {
                epoch,
                conn,
                actor,
                id,
                choice,
            }))
            .await;
    }

    async fn legal_actions_for(
        &self,
        conn: ConnId,
        actor: ObjId,
        subject: PerceivedRef,
    ) -> Result<Vec<ProjectedLegalAction>, ActionSend> {
        match self
            .link
            .request(ServiceReq::LegalActions {
                conn: conn.0,
                actor,
                subject,
            })
            .await
        {
            Some(ServiceResp::LegalActions(Ok(offers))) => Ok(offers),
            Some(ServiceResp::LegalActions(Err(_))) => Err(ActionSend::Rejected),
            Some(ServiceResp::Busy) => Err(ActionSend::Busy),
            Some(ServiceResp::Unavailable) | None => Err(ActionSend::Gone),
            Some(other) => {
                tracing::error!(
                    conn = conn.0,
                    ?other,
                    "legal-action query returned wrong response type"
                );
                Err(ActionSend::Gone)
            }
        }
    }

    fn action_receipt(&self, conn: ConnId, actor: ObjId, receipt: &ProjectedActionReceipt) {
        match receipt.view() {
            Ok(view) => {
                let commit = ProjectedCommitToken::new(receipt.commit())
                    .expect("validated projected receipt has a valid commit token");
                let event = Arc::new(OutputEvent::View(view));
                if self.sessions.send_acknowledgeable_to_conn(
                    conn,
                    commit.clone(),
                    Arc::clone(&event),
                ) == SendToConn::Unknown
                {
                    let _ = self.sessions.retain_acknowledgeable_for_char(
                        char_key(actor),
                        commit,
                        event,
                    );
                }
            }
            Err(error) => {
                tracing::error!(conn = conn.0, error = %error, "projected action receipt frame failed");
                send_event_to_conn(
                    &self.sessions,
                    conn,
                    OutputEvent::Sys(RichText::tag(
                        "error",
                        "The action committed, but its result could not be displayed.",
                    )),
                );
            }
        }
    }

    fn action_error(&self, conn: ConnId, actor: ObjId, outcome: ActionSend) {
        let message = match outcome {
            ActionSend::Accepted => return,
            ActionSend::Owned(status) => {
                send_event_to_conn(
                    &self.sessions,
                    conn,
                    OutputEvent::Sys(RichText::tag(
                        "system",
                        format!("Action accepted. Transaction: {status}"),
                    )),
                );
                return;
            }
            ActionSend::Finished(receipt) => {
                self.action_receipt(conn, actor, &receipt);
                return;
            }
            ActionSend::Busy => "The game is busy; try that action again.",
            ActionSend::Gone if self.link.server_unreachable() => {
                "The server is down and staff have been paged; your action was not submitted."
            }
            ActionSend::Gone if self.link.is_restarting() => {
                "The server is restarting; your action was not submitted."
            }
            ActionSend::Gone => "The game is unavailable; your action was not submitted.",
            ActionSend::Rejected => "That action is no longer available.",
        };
        send_event_to_conn(
            &self.sessions,
            conn,
            OutputEvent::Sys(RichText::tag("error", message)),
        );
    }

    async fn handle_legal_action_line(
        &self,
        conn: ConnId,
        actor: ObjId,
        line: &str,
        forwarded: &mut bool,
    ) -> bool {
        let (command, argument) = line.split_once(char::is_whitespace).unwrap_or((line, ""));
        if command.eq_ignore_ascii_case("action/status")
            || command.eq_ignore_ascii_case("+action/status")
        {
            let status = match ActionStatusId::new(argument.trim()) {
                Ok(status) => status,
                Err(_) => {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "system",
                            "Usage: action/status <transaction>",
                        )),
                    );
                    return true;
                }
            };
            match self
                .link
                .request(ServiceReq::ActionStatus {
                    conn: conn.0,
                    actor,
                    status,
                })
                .await
            {
                Some(ServiceResp::ActionStatus(ProjectedActionStatus::Committed(receipt))) => {
                    self.action_receipt(conn, actor, &receipt);
                }
                Some(ServiceResp::ActionStatus(ProjectedActionStatus::Pending { reference })) => {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "system",
                            format!("Action is still pending. Transaction: {reference}"),
                        )),
                    );
                }
                Some(ServiceResp::ActionStatus(ProjectedActionStatus::Expired)) => {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "system",
                            "That transaction is outside the retained status horizon.",
                        )),
                    );
                }
                Some(ServiceResp::ActionStatus(ProjectedActionStatus::Unavailable {
                    reference,
                })) => {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "error",
                            format!("That transaction needs recovery. Transaction: {reference}"),
                        )),
                    );
                }
                Some(ServiceResp::ActionStatus(ProjectedActionStatus::Unknown)) => {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "error",
                            "No accessible transaction has that reference.",
                        )),
                    );
                }
                Some(ServiceResp::Busy) => self.action_error(conn, actor, ActionSend::Busy),
                Some(ServiceResp::Unavailable) | None => {
                    self.action_error(conn, actor, ActionSend::Gone);
                }
                Some(other) => {
                    tracing::error!(
                        conn = conn.0,
                        ?other,
                        "action status returned wrong response type"
                    );
                    self.action_error(conn, actor, ActionSend::Gone);
                }
            }
            return true;
        }
        if command.eq_ignore_ascii_case("+actions") {
            let subject = if argument.trim().is_empty() {
                PerceivedRef::SelfActor
            } else {
                match parse_line_subject(argument) {
                    Ok(subject) => subject,
                    Err(message) => {
                        send_event_to_conn(
                            &self.sessions,
                            conn,
                            OutputEvent::Sys(RichText::tag(
                                "system",
                                format!("{message} Usage: +actions [#<object>]"),
                            )),
                        );
                        return true;
                    }
                }
            };
            match self.legal_actions_for(conn, actor, subject).await {
                Ok(offers) if offers.is_empty() => send_event_to_conn(
                    &self.sessions,
                    conn,
                    OutputEvent::Sys(RichText::tag("system", "No actions are available.")),
                ),
                Ok(offers) => {
                    let text = render_legal_action_list(&offers);
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag("system", text)),
                    );
                }
                Err(error) => self.action_error(conn, actor, error),
            }
            return true;
        }
        if !command.eq_ignore_ascii_case("+act") {
            return false;
        }
        let selection = match parse_line_action(argument) {
            Ok(selection) => selection,
            Err(message) => {
                send_event_to_conn(
                    &self.sessions,
                    conn,
                    OutputEvent::Sys(RichText::tag("system", message)),
                );
                return true;
            }
        };
        let offers = match self
            .legal_actions_for(conn, actor, selection.subject.clone())
            .await
        {
            Ok(offers) => offers,
            Err(error) => {
                self.action_error(conn, actor, error);
                return true;
            }
        };
        let mut matching = offers.into_iter().filter(|offer| {
            offer
                .presentation()
                .verb
                .eq_ignore_ascii_case(&selection.verb)
        });
        let Some(offer) = matching.next() else {
            self.action_error(conn, actor, ActionSend::Rejected);
            return true;
        };
        if matching.next().is_some() {
            tracing::error!(%actor, verb = selection.verb, "projected legal-action verb is ambiguous");
            self.action_error(conn, actor, ActionSend::Rejected);
            return true;
        }
        if !matches!(offer.targets(), ProjectedTargetSchema::None) {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag(
                    "system",
                    "That action needs a structured target selector.",
                )),
            );
            return true;
        }
        let outcome = self
            .link
            .submit_action(GatewayAction {
                conn: conn.0,
                actor,
                offered_action: offer.offer(),
                subject: offer.subject().clone(),
                targets: Vec::new(),
                parameters: selection.parameters,
            })
            .await;
        *forwarded = matches!(&outcome, ActionSend::Accepted);
        self.action_error(conn, actor, outcome);
        true
    }

    pub(crate) async fn legal_actions_panel(&self, conn: ConnId, id: u64, actor: ObjId) {
        let event = match self
            .legal_actions_for(conn, actor, PerceivedRef::SelfActor)
            .await
        {
            Ok(offers) => match serde_json::to_value(offers).and_then(|data| {
                let sequence = self
                    .next_view_sequence(conn, "legal.actions")
                    .ok_or_else(|| {
                        serde_json::Error::io(std::io::Error::other(
                            "legal-action view sequence exhausted",
                        ))
                    })?;
                ViewEnvelope::keyframe("legal.actions", 1, self.view_generation, sequence, data)
                    .map_err(|error| serde_json::Error::io(std::io::Error::other(error)))
            }) {
                Ok(view) => OutputEvent::View(view),
                Err(error) => {
                    tracing::error!(conn = conn.0, error = %error, "legal-action panel serialization failed");
                    OutputEvent::Sys(RichText::tag("error", "Legal actions are unavailable."))
                }
            },
            Err(ActionSend::Busy) => {
                OutputEvent::Sys(RichText::tag("error", "The game is busy; try again."))
            }
            Err(ActionSend::Gone) => {
                OutputEvent::Sys(RichText::tag("error", "The game is unavailable."))
            }
            Err(ActionSend::Rejected) => {
                OutputEvent::Sys(RichText::tag("error", "Legal actions are unavailable."))
            }
            Err(ActionSend::Accepted | ActionSend::Owned(_) | ActionSend::Finished(_)) => {
                unreachable!("successful disposition is not a legal-action query error")
            }
        };
        send_event_to_conn(
            &self.sessions,
            conn,
            OutputEvent::Reply {
                id,
                event: Box::new(event),
            },
        );
    }

    /// Answer a [`mush_proto::Query::NarrativeBacklog`] locally (interface plan I12) from
    /// the caller's own resume ring — the ring is a per-viewer, already
    /// perceive/@ignore-gated backlog, so the reply carries only lines this
    /// viewer already saw. Read-only and conn-scoped (never re-enters the
    /// ring). The caller has charged the query flood bucket, which ignores
    /// flood-exempt: a locally-answered query has no world-side backpressure.
    pub(crate) fn narrative_backlog_reply(
        &self,
        conn: ConnId,
        id: u64,
        before_seq: Option<u64>,
        limit: u32,
    ) {
        let Some(sess) = self.sessions.session_of_conn(conn) else {
            return;
        };
        let limit = (limit as usize).clamp(1, MAX_NARRATIVE_BACKLOG);
        let bl = self
            .sessions
            .backlog_matching(sess, before_seq, limit, |ev| {
                matches!(ev, OutputEvent::Narrative { .. })
            })
            .unwrap_or_default();
        // A per-page byte budget (I12 verify fold): a ring pre-filled with
        // long lines must not amplify one pull into a multi-megabyte reply
        // multiplied by the connection's queue. Past the budget the page is
        // cut short and `more` set, so the client simply pages again. At
        // least one line always ships, so a single oversized line can never
        // stall paging.
        const MAX_NARRATIVE_BACKLOG_BYTES: usize = 256 * 1024;
        let mut more = bl.more;
        let mut bytes = 0usize;
        let mut lines: Vec<serde_json::Value> = Vec::with_capacity(bl.lines.len());
        for env in &bl.lines {
            let OutputEvent::Narrative { kind, actor, text } = &env.event else {
                continue;
            };
            let size = text.to_plain_text().len();
            if !lines.is_empty() && bytes + size > MAX_NARRATIVE_BACKLOG_BYTES {
                more = true;
                break;
            }
            bytes += size;
            lines.push(serde_json::json!({
                "seq": env.seq,
                "ts": env.ts,
                "kind": kind,
                "actor": actor,
                "text": text,
            }));
        }
        let data = serde_json::json!({
            "backlog": {
                "before_seq": before_seq,
                "more": more,
                "evicted": bl.evicted,
                "lines": lines,
            }
        });
        send_event_to_conn(
            &self.sessions,
            conn,
            OutputEvent::Reply {
                id,
                event: Box::new(OutputEvent::Panel {
                    feed: SmolStr::new_static("narrative"),
                    kind: PanelFrameKind::Delta,
                    data,
                }),
            },
        );
    }

    /// Check account credentials. A blocked address is denied outright.
    /// (The backend runs the argon2id verify on the blocking pool.)
    pub async fn auth_account(&self, account: &str, password: &str, addr: IpAddr) -> AuthResult {
        if self.guard.is_blocked(addr) {
            return AuthResult::Denied;
        }
        match self.accounts.verify(account, password).await {
            AuthOutcome::Ok {
                account,
                characters,
            } => AuthResult::Ok {
                account,
                characters: characters
                    .into_iter()
                    .map(|c| CharSummary {
                        id: u64::from(c.id.0),
                        name: c.name,
                    })
                    .collect(),
            },
            AuthOutcome::BadCredentials => AuthResult::Denied,
        }
    }

    /// Like [`Self::auth_account`], preserving Argon2id concurrency saturation
    /// as [`AuthCheckResult::Busy`] so HTTP login returns 429 without counting
    /// a password failure (HIGH-3).
    pub async fn auth_account_checked(
        &self,
        account: &str,
        password: &str,
        addr: IpAddr,
    ) -> AuthCheckResult {
        if self.guard.is_blocked(addr) {
            return AuthCheckResult::Denied;
        }
        match self.accounts.verify_checked(account, password).await {
            AuthCheckOutcome::Ok {
                account,
                characters,
            } => AuthCheckResult::Ok {
                account,
                characters: characters
                    .into_iter()
                    .map(|c| CharSummary {
                        id: u64::from(c.id.0),
                        name: c.name,
                    })
                    .collect(),
            },
            AuthCheckOutcome::BadCredentials => AuthCheckResult::Denied,
            AuthCheckOutcome::Busy => AuthCheckResult::Busy,
        }
    }

    /// Create an account plus its first character.
    pub async fn create_account(
        &self,
        account: &str,
        password: &str,
        char_name: &str,
        addr: IpAddr,
    ) -> Result<CharSummary, CreateErr> {
        if self.guard.is_blocked(addr) {
            return Err(CreateErr::Io("your address is blocked".to_string()));
        }
        if !self.guard.check_register(addr) {
            return Err(CreateErr::RateLimited);
        }
        // Validation + pre-existence check + bounded argon2 hash + store
        // reservation + ack-gated world round trip.
        match self.accounts.create(account, password, char_name).await {
            Ok(created) => Ok(CharSummary {
                id: u64::from(created.id.0),
                name: created.name,
            }),
            Err(err @ CreateErr::World(_)) => {
                // Transient world-not-up / busy retries during boot do not burn
                // the network's registration budget.
                self.guard.refund_register(addr);
                Err(err)
            }
            Err(err) => Err(err),
        }
    }

    /// Create an additional character on an authenticated account. Cap and
    /// ack gating live in the backend.
    pub async fn create_character(
        &self,
        account: &str,
        char_name: &str,
    ) -> Result<CharSummary, CreateErr> {
        let created = self.accounts.create_character(account, char_name).await?;
        Ok(CharSummary {
            id: u64::from(created.id.0),
            name: created.name,
        })
    }

    /// Attach an already-authenticated, already-authorized connection
    /// handle to a character and bring it into the game: session attach,
    /// world `ConnUp` (announces connect/reconnect), `SessionInfo`, and the
    /// attach look (the core `room` query, answered to this one connection).
    /// The caller has verified the character belongs to
    /// the account and built the handle with the right
    /// [`Sink`](mush_session::Sink) for its wire.
    /// The connect-time refusal for a boundary that is not there: the split
    /// gap's own wording while the gateway is holding for the server (doc 33
    /// GG.1), the shutdown wording otherwise (the all-in-one, where a gone
    /// world is a game going down).
    fn gone(&self) -> ConnectErr {
        if self.link.server_unreachable() {
            ConnectErr::ServerDown
        } else if self.link.is_restarting() {
            ConnectErr::Restarting
        } else {
            ConnectErr::WorldGone
        }
    }

    /// Why the readiness probe did not answer "bound". The boundary is live, so
    /// this is not a gap or a shutdown (which [`gone`] still names when the
    /// boundary went away under the probe). A server that put the question off
    /// behind a commit for too long answers `Busy`: it refused nothing, and the
    /// same login works a moment later, so the player is told that and is not
    /// sent to staff.
    ///
    /// [`gone`]: GameBridge::gone
    fn not_admitted(&self, answer: Option<&ServiceResp>) -> ConnectErr {
        match self.gone() {
            ConnectErr::WorldGone if matches!(answer, Some(ServiceResp::Busy)) => ConnectErr::Busy,
            ConnectErr::WorldGone => ConnectErr::NotAdmitted,
            other => other,
        }
    }

    pub async fn enter_game(
        &self,
        handle: ConnectionHandle,
        actor: ObjId,
        account: &str,
        char_name: &str,
        caps_structured: bool,
    ) -> Result<EnterOutcome, ConnectErr> {
        self.enter_game_with_resume(handle, actor, account, char_name, caps_structured, None)
            .await
            .map(|(outcome, _)| outcome)
    }

    pub(crate) async fn enter_game_with_resume(
        &self,
        handle: ConnectionHandle,
        actor: ObjId,
        account: &str,
        char_name: &str,
        caps_structured: bool,
        previous: Option<(SessId, ConnId)>,
    ) -> Result<(EnterOutcome, Option<mush_session::ResumeWindow>), ConnectErr> {
        let conn_id = handle.id;
        // Reserve split-process lifecycle custody BEFORE `SessionManager`
        // mutation. Once this succeeds, ConnUp is must-deliver; an overloaded
        // boundary refuses here, so a failed admission cannot revive and then
        // accidentally destroy a link-dead session during rollback.
        match self.link.try_reserve_connection(conn_id.0, actor) {
            ConnectionAdmission::Reserved => {}
            ConnectionAdmission::Busy => return Err(ConnectErr::Busy),
            ConnectionAdmission::Gone => return Err(self.gone()),
        }
        let (sess, outcome, window) = if let Some((session, previous)) = previous {
            let window = self
                .sessions
                .resume_linkdead(handle, char_key(actor), account, session, previous)
                .map_err(|reason| {
                    self.link.cancel_connection_reservation(conn_id.0);
                    match reason {
                        mush_session::ResumeRefusal::Expired => ConnectErr::ResumeExpired,
                        mush_session::ResumeRefusal::Busy => ConnectErr::Busy,
                        mush_session::ResumeRefusal::Denied => ConnectErr::NotYourCharacter,
                    }
                })?;
            (
                session,
                mush_session::AttachOutcome::Rejoined {
                    others: 0,
                    from_linkdead: true,
                },
                Some(window),
            )
        } else {
            let (sess, outcome) =
                self.sessions
                    .attach(handle, char_key(actor), account.to_string());
            (sess, outcome, None)
        };
        let rollback_error = |error| {
            if let Some(window) = window {
                self.restore_resume_window(conn_id, window);
            }
            error
        };
        // The resume baseline is captured BEFORE this connection's own
        // entry output advances the session counter.
        let resume_from = self.sessions.last_seq(sess).unwrap_or(0);
        let (connections, from_linkdead) = match outcome {
            mush_session::AttachOutcome::New => (1, false),
            mush_session::AttachOutcome::Rejoined {
                others,
                from_linkdead,
            } => (others + 1, from_linkdead),
            mush_session::AttachOutcome::Duplicate => {
                self.link.cancel_connection_reservation(conn_id.0);
                return Err(ConnectErr::NotAdmitted);
            }
        };

        // World side: connection up (announces connect/reconnect), then the
        // attach look (the `room` query below) so the player sees where they
        // are.
        if !self
            .link
            .to_server(ToServer::Inbound(WireInbound::ConnUp {
                conn: conn_id.0,
                actor,
                caps_structured,
                from_linkdead,
            }))
            .await
        {
            self.link.cancel_connection_reservation(conn_id.0);
            self.rollback_local_attach(conn_id, from_linkdead);
            return Err(rollback_error(self.gone()));
        }
        // `ConnUp` may run persistent connect/reconnect hooks. Fence their
        // exact durable outcome before publishing the local session or asking
        // any gameplay/world-read question: hard-mode correctly refuses those
        // reads while the hook's commit is still pending, and treating that
        // refusal as "not in an input context" would either skip the initial
        // room view or show it over a live input context's prompt.
        if !self.delivery_barrier(conn_id, "connect readiness").await {
            self.compensate_announced_attach(conn_id, actor, from_linkdead)
                .await;
            return Err(rollback_error(self.gone()));
        }

        // A barrier proves ordering/durability, but it does not by itself prove
        // the preceding lifecycle message was admitted (hard boot/recovery
        // modes may refuse connection hooks) or that its actor existed. Require
        // the exact engine-side association before publishing SessionInfo.
        let ready = self
            .link
            .request(ServiceReq::ConnectionReady {
                conn: conn_id.0,
                actor,
            })
            .await;
        if !matches!(ready, Some(ServiceResp::ConnectionReady(true))) {
            self.compensate_announced_attach(conn_id, actor, from_linkdead)
                .await;
            return Err(rollback_error(self.not_admitted(ready.as_ref())));
        }

        send_event_to_conn(
            &self.sessions,
            conn_id,
            OutputEvent::SessionInfo {
                character: ObjRef::new(actor.to_string(), char_name.to_string()),
                account: account.to_string(),
                connections: u8::try_from(connections).unwrap_or(u8::MAX),
            },
        );
        // **The attach look** (16b cut B.4, `B-14`): the player is shown their
        // room by the core `room` QUERY, not by a `look` command. A command runs
        // as the actor and its output goes to the actor — to EVERY connection
        // attached to the character — so a second connection's attach printed
        // the whole room on the first one too. A query's answer is a
        // `Reply { id: 0, event: Room }` the world sends to this one connection
        // (`SendTarget::Conn`, by the query path's own construction); `id` 0 is
        // the server-initiated reply nobody correlates, and it is registered
        // nowhere. The `LookRendered` hook lines a typed `look` appends are not
        // on this view; a typed `look` is unchanged.
        //
        // The guard stands as it stood for the old `look`: skip the view when
        // the `ConnUp` above dropped the actor into an input context (the
        // chargen wizard's connect-time drop; or a mail compose that survived a
        // linkdead drop, on reconnect), and let the context's own prompt stand.
        // Fail closed on Busy/unavailable/unexpected responses: the view is
        // sent only after an exact negative answer.
        if matches!(
            self.link
                .request(ServiceReq::InInputContext { actor })
                .await,
            Some(ServiceResp::InInputContext(false))
        ) {
            self.link
                .to_server(ToServer::Inbound(WireInbound::Query {
                    conn: conn_id.0,
                    actor,
                    id: 0,
                    name: SmolStr::new_static("room"),
                    args: serde_json::json!({}),
                }))
                .await;
        }
        tracing::info!(conn = conn_id.0, %actor, account, "character connected");
        Ok((EnterOutcome { sess, resume_from }, window))
    }

    /// Bind an already-authenticated, already-authorized connection to a
    /// character as a **bare connection** (doc 44 unit MW.24): it can make an
    /// [`invoke`](GameBridge::invoke) as the character and is sent the reply,
    /// and it is not presence. Nothing of [`enter_game`](GameBridge::enter_game)
    /// happens: no session is made, joined or revived, so a player who is
    /// offline stays offline and one whose link is down keeps their grace
    /// where it was; the world is sent a `BareUp`, which announces nothing and
    /// fires no hook; there is no `SessionInfo` and no attach look.
    /// [`disconnected`](GameBridge::disconnected) ends it with a `BareDown`
    /// and leaves nothing link-dead.
    ///
    /// The caller has verified the character belongs to the account, as for
    /// `enter_game`. The SSH `mind` exec is the one caller.
    ///
    /// It takes no slot of the split gateway's lifecycle ledger: that ledger
    /// counts live sessions and the `SessionGone` each may come to owe, and
    /// reserving in it would turn a link-dead player's owed `SessionGone`
    /// into this connection. Its bound is the transport's own (the per-address
    /// connection cap, behind public-key authentication).
    pub async fn enter_bare(
        &self,
        handle: ConnectionHandle,
        actor: ObjId,
    ) -> Result<(), ConnectErr> {
        let conn = handle.id;
        if !self.sessions.attach_bare(handle, char_key(actor)) {
            return Err(ConnectErr::NotAdmitted);
        }
        if !self
            .link
            .to_server(ToServer::Inbound(WireInbound::BareUp {
                conn: conn.0,
                actor,
            }))
            .await
        {
            self.sessions.detach_bare(conn);
            return Err(self.gone());
        }
        // No delivery barrier: a `BareUp` runs no hook and commits nothing, so
        // there is no durable outcome to fence. The probe rides the same
        // ordered path behind it, and its exact answer is still required: a
        // world mode that takes no connection takes no bare one, and a
        // connection id another gateway holds is refused by the server.
        let ready = self
            .link
            .request(ServiceReq::ConnectionReady {
                conn: conn.0,
                actor,
            })
            .await;
        if !matches!(ready, Some(ServiceResp::ConnectionReady(true))) {
            self.leave_bare(conn, actor).await;
            return Err(self.not_admitted(ready.as_ref()));
        }
        tracing::info!(conn = conn.0, %actor, "bare connection bound");
        Ok(())
    }

    /// End a bare connection: forget it locally and tell the world. Nothing
    /// goes link-dead and no reaper is armed.
    async fn leave_bare(&self, conn: ConnId, actor: ObjId) {
        self.sessions.detach_bare(conn);
        self.forget_view_sequences(conn);
        drop(locked(&self.live, "live connections").remove(&conn));
        if !self
            .link
            .to_server(ToServer::Inbound(WireInbound::BareDown {
                conn: conn.0,
                actor,
            }))
            .await
        {
            // No boundary: the server that held the binding is gone with it.
            tracing::debug!(conn = conn.0, %actor, "bare connection ended in a restart gap");
        }
    }

    /// One input line from an attached connection.
    pub async fn line(&self, conn: ConnId, line: &str) -> LineOutcome {
        self.line_framed(conn, line, true).await
    }

    /// Discord's identified channel probe already spent this input token.
    pub(crate) async fn line_prechecked(&self, conn: ConnId, line: &str) -> LineOutcome {
        self.line_framed(conn, line, false).await
    }

    pub(crate) async fn control_line(&self, conn: ConnId, line: &str) {
        let mut forwarded = false;
        self.line_inner(conn, line, true, &mut forwarded).await;
    }

    async fn line_framed(&self, conn: ConnId, line: &str, check_flood: bool) -> LineOutcome {
        let Some(handle) = self.sessions.conn_handle(conn) else {
            return LineOutcome::Continue;
        };
        let _serial = handle.reply_lock().await;
        let generation = self.link.recovery_generation();
        let nonempty = line.len() > MAX_LINE_CHARS.saturating_mul(4) || !line.trim().is_empty();
        if nonempty && let Some(prefix) = handle.output_brackets().prefix {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag(mush_core::OUTPUT_PREFIX_TAG, prefix)),
            );
        }
        let mut forwarded = false;
        let outcome = self
            .line_inner(conn, line, check_flood, &mut forwarded)
            .await;
        // QUIT carries its suffix in the final Disconnect, before transport close.
        if outcome == LineOutcome::Close {
            return outcome;
        }
        let barrier = if forwarded {
            self.ordered_barrier(
                conn,
                "command reply",
                ServiceReq::ReplyBarrier { conn: conn.0 },
                REPLY_BARRIER,
            )
            .await
        } else {
            BarrierEnd::Completed
        };
        let completed = barrier == BarrierEnd::Completed;
        // Observe recovery before closing the reply bracket. An unavailable
        // world can answer before IPC EOF; a fast restart can finish before
        // this task wakes. Neither case should discard the held transport. A
        // boundary that went down under the barrier needs no wait: it left no
        // producer to emit late output, and the session rides the restart (or,
        // on a link with no supervisor, the loss) exactly as it would once a
        // gap is raised.
        let recovering = !completed
            && (barrier == BarrierEnd::LinkLost || self.link.wait_for_recovery(generation).await);
        if !completed {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag(
                    "error",
                    "Reply interrupted: the server could not confirm completion.",
                )),
            );
        }
        if nonempty && let Some(suffix) = handle.output_brackets().suffix {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag(mush_core::OUTPUT_SUFFIX_TAG, suffix)),
            );
        }
        if !completed && !recovering {
            // A live but unresponsive producer could still emit late output. End
            // this physical connection rather than place it inside the next reply.
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Disconnect {
                    reason: RichText::tag(
                        "error",
                        "Reply completion unavailable; reconnect to continue.",
                    ),
                },
            );
            self.disconnected(conn).await;
            return LineOutcome::Close;
        }
        outcome
    }

    async fn line_inner(
        &self,
        conn: ConnId,
        line: &str,
        check_flood: bool,
        forwarded: &mut bool,
    ) -> LineOutcome {
        // Idle bookkeeping first — even a throttled keypress is activity.
        self.sessions.record_input(conn);
        // Cheap byte-length reject BEFORE the O(n) `sanitize_line` scan: a
        // frame whose byte length exceeds `MAX_LINE_CHARS * 4` (the max UTF-8
        // bytes per char) cannot possibly be within the char cap, so drop it
        // without scanning the whole (up to 64 KiB) frame. The SSH editor caps
        // upstream; only the web path can deliver a frame this large here, so
        // this bounds the sanitize cost a client can force per frame.
        if line.len() > MAX_LINE_CHARS.saturating_mul(4) {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag("error", "Line too long.")),
            );
            return LineOutcome::Continue;
        }
        let line = sanitize_line(line);
        // SSH's LineEditor never lets a submitted line grow past
        // `MAX_LINE_CHARS` (bell + drop beyond, mid-typing); the web path
        // has no such gate upstream of this shared entry point — only the
        // 64 KiB WS frame cap — so enforce the same char bound here, where
        // both transports meet (MEDIUM finding). Measured pre-trim so
        // padding can't hide an oversize paste under the cap.
        if line.chars().count() > MAX_LINE_CHARS {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag("error", "Line too long.")),
            );
            return LineOutcome::Continue;
        }
        let trimmed = line.trim();
        if trimmed.is_empty() {
            return LineOutcome::Continue;
        }
        // QUIT is checked before the flood throttle: a flooding client must
        // always be able to leave.
        if trimmed.eq_ignore_ascii_case("QUIT") {
            self.quit(conn).await;
            return LineOutcome::Close;
        }
        let is_legal_action = is_legal_action_line(trimmed);
        if check_flood {
            // Gateway-intercepted legal-action commands (`+act`, `+actions`,
            // `action/status`) never inherit `flood_exempt` (HIGH-2).
            let verdict = if is_legal_action {
                self.sessions.check_act_flood(conn)
            } else {
                self.sessions.check_input(conn)
            };
            if verdict == FloodVerdict::Throttled {
                send_event_to_conn(
                    &self.sessions,
                    conn,
                    OutputEvent::Sys(RichText::tag("error", "You're doing that too fast.")),
                );
                return LineOutcome::Continue;
            }
        } else if is_legal_action && self.sessions.check_act_flood(conn) == FloodVerdict::Throttled
        {
            send_event_to_conn(
                &self.sessions,
                conn,
                OutputEvent::Sys(RichText::tag("error", "You're doing that too fast.")),
            );
            return LineOutcome::Continue;
        }
        let Some(actor) = self.actor_of(conn) else {
            tracing::warn!(conn = conn.0, "line from unattached connection dropped");
            return LineOutcome::Continue;
        };
        if self
            .handle_legal_action_line(conn, actor, trimmed, forwarded)
            .await
        {
            return LineOutcome::Continue;
        }
        match self
            .link
            .to_server_input(ToServer::Inbound(WireInbound::Cmd {
                conn: conn.0,
                actor,
                line: trimmed.to_string(),
            }))
            .await
        {
            InputSend::Sent => {
                *forwarded = true;
            }
            // M18 input-shed: the gateway->server queue is full (a wedged or slow
            // server), so this Cmd was dropped with a logged warn + counter bump.
            // Tell the player it did not land — the connection is NOT dropped.
            // Distinct from the restart-gap and shutdown cases below.
            InputSend::Shed => {
                send_event_to_conn(
                    &self.sessions,
                    conn,
                    OutputEvent::Sys(RichText::tag("system", "The server is busy; try again.")),
                );
            }
            // D3 (M16c): during a server-restart gap the boundary is down, so the
            // send is refused. Surface a clear "restarting" notice instead of
            // silently dropping the line — the connection is NOT dropped. The
            // in-process all-in-one link never reports `is_restarting` (its
            // default is `false`) and never sheds, so its behaviour is unchanged
            // (a `Gone` there is a shutdown, already terminal — stay silent).
            InputSend::Gone => {
                if self.link.server_unreachable() {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "error",
                            "The server is down and staff have been paged; your input was not sent.",
                        )),
                    );
                } else if self.link.is_restarting() {
                    send_event_to_conn(
                        &self.sessions,
                        conn,
                        OutputEvent::Sys(RichText::tag(
                            "system",
                            "The server is restarting; hold on — your input was not sent.",
                        )),
                    );
                }
            }
        }
        LineOutcome::Continue
    }

    /// A read-only world query from an attached connection — the shared half
    /// of the SSH TUI's structured `Inbound::Query` path (milestone M15),
    /// mirroring the web bridge's `request` seam. Unlike [`line`](Self::line)
    /// this does **not** stamp idle (`record_input`): a background panel /
    /// widget refresh is not the player typing, so a WHO-rail poll must never
    /// reset the actor's idle time. For the same reason it draws on a flood
    /// bucket of its own
    /// ([`check_query_flood`](SessionManager::check_query_flood)): a widget
    /// cannot spam the world task past the throttle, and does not use up what
    /// the player may type. A throttled or unattached query is dropped silently
    /// (the widget simply keeps its last data), but a throttled one with a
    /// number of its own is refused: somebody waits for the answer to it.
    ///
    /// The engine answers with an [`OutputEvent::Reply`] addressed to `conn`
    /// only, wrapping the query handler's event; permissions are evaluated as
    /// the connection's own actor, so a widget can never read another actor's
    /// data (invariant T3).
    /// A closed mutation request; actor is selected exclusively by this connection.
    pub async fn invoke(&self, conn: u64, id: u64, request: mush_proto::InvokeRequest) {
        let conn_id = ConnId(conn);
        let Some(actor) = self.actor_of(conn_id) else {
            return;
        };
        if let mush_proto::InvokeRequest::LegalAction(action) = &request {
            // No representable correlation exists for an unsafe JSON integer.
            if id > MAX_VIEW_WIRE_INTEGER {
                return;
            }
            if request.validate().is_err() {
                self.legal_action_reply(
                    conn_id,
                    actor,
                    id,
                    mush_proto::LegalActionResponse::Invalid {},
                );
            } else if self.sessions.check_act_flood(conn_id) == FloodVerdict::Throttled {
                self.legal_action_reply(
                    conn_id,
                    actor,
                    id,
                    mush_proto::LegalActionResponse::Busy {},
                );
            } else {
                self.legal_action_invoke(conn_id, actor, id, action).await;
            }
            return;
        }
        if request.validate().is_err()
            || self.sessions.check_act_flood(conn_id) == FloodVerdict::Throttled
        {
            send_event_to_conn(
                &self.sessions,
                conn_id,
                OutputEvent::InvokeResult {
                    id,
                    result: mush_proto::InvokeResult::error(
                        "invalid",
                        "Invalid, oversized or rate-limited request.",
                    ),
                },
            );
            return;
        }
        if self
            .link
            .to_server_input(ToServer::Inbound(WireInbound::Invoke {
                conn,
                actor,
                id,
                request,
            }))
            .await
            != InputSend::Sent
        {
            send_event_to_conn(
                &self.sessions,
                conn_id,
                OutputEvent::InvokeResult {
                    id,
                    result: mush_proto::InvokeResult::error(
                        "unavailable",
                        "The server is busy or restarting; request was not sent.",
                    ),
                },
            );
        }
    }

    pub async fn query(&self, conn: u64, id: u64, name: SmolStr, args: serde_json::Value) {
        let conn_id = ConnId(conn);
        // Every query — local (`narrative.backlog`) or world-routed — charges
        // the query flood bucket, so that `flood_exempt` (mail compose,
        // chargen) can never be abused to flood queries (HIGH-2).
        if self.sessions.check_query_flood(conn_id) == FloodVerdict::Throttled {
            // A page of history has a number too, and its reader waits for the page alone.
            if id != 0 && name != "narrative.backlog" {
                let line = RichText::tag("error", "You're doing that too fast.");
                let event = Box::new(OutputEvent::Sys(line));
                send_event_to_conn(&self.sessions, conn_id, OutputEvent::Reply { id, event });
            }
            return;
        }
        if name == "narrative.backlog" {
            let before_seq = args.get("before_seq").and_then(serde_json::Value::as_u64);
            let limit = args
                .get("limit")
                .and_then(serde_json::Value::as_u64)
                .and_then(|l| u32::try_from(l).ok())
                .unwrap_or(0);
            self.narrative_backlog_reply(conn_id, id, before_seq, limit);
            return;
        }
        let Some(actor) = self.actor_of(conn_id) else {
            tracing::warn!(conn, "query from unattached connection dropped");
            return;
        };
        if name == "legal.actions" {
            self.legal_actions_panel(conn_id, id, actor).await;
            return;
        }
        self.link
            .to_server(ToServer::Inbound(WireInbound::Query {
                conn,
                actor,
                id,
                name,
                args,
            }))
            .await;
    }

    /// The transport lost (or closed) a connection. (Its IP-guard slot is
    /// released by the transport's own accept/drop accounting, not here.)
    pub async fn disconnected(&self, conn: ConnId) {
        self.disconnect_with(conn, |_| {}).await;
    }

    /// Publish a transport's session transition before waiting on the world link.
    pub(crate) async fn disconnect_with(
        &self,
        conn: ConnId,
        on_detach: impl FnOnce(Option<DetachOutcome>),
    ) {
        let actor = self.actor_of(conn);
        // A bare connection (doc 44 unit MW.24) has no session to detach: its
        // end is a `BareDown` and nothing else.
        if let Some(actor) = actor
            && self.sessions.session_of_conn(conn).is_none()
            && self.sessions.conn_handle(conn).is_some()
        {
            on_detach(None);
            self.leave_bare(conn, actor).await;
            return;
        }
        let outcome = self.sessions.detach(conn, DetachReason::Lost);
        on_detach(outcome);
        self.forget_view_sequences(conn);
        // Doc 33 §4.6: no longer one of the generation's live connections.
        drop(locked(&self.live, "live connections").remove(&conn));
        let (Some(actor), Some(outcome)) = (actor, outcome) else {
            // Already detached (QUIT raced the transport teardown) or never
            // attached: nothing game-side.
            return;
        };
        match outcome {
            DetachOutcome::OthersRemain | DetachOutcome::Linkdead { .. } => {
                // The engine announces "has gone link-dead." when this was
                // the actor's last connection.
                self.link
                    .to_server(ToServer::Inbound(WireInbound::ConnDown {
                        conn: conn.0,
                        actor,
                        reason: DisconnectKind::Lost,
                    }))
                    .await;
            }
            DetachOutcome::Closed => {
                // Session vanished underneath us (e.g. concurrent close):
                // clean scoped cleanup for this connection, then a full
                // disconnect (which the engine ignores if a fresh session's
                // connections are live — treaty ruling 3 re-validation).
                self.link
                    .to_server(ToServer::Inbound(WireInbound::ConnDown {
                        conn: conn.0,
                        actor,
                        reason: DisconnectKind::Boot,
                    }))
                    .await;
                self.link
                    .to_server(ToServer::Inbound(WireInbound::SessionGone { actor }))
                    .await;
            }
        }
        if let DetachOutcome::Linkdead { grace } = outcome {
            tracing::info!(conn = conn.0, %actor, grace_s = grace.as_secs(), "linkdead");
            self.arm_linkdead_reaper(grace);
        }
    }

    /// Auth gate: is the address currently blocked (tempban or siteban)?
    #[must_use]
    pub fn is_ip_blocked(&self, addr: IpAddr) -> bool {
        self.guard.is_blocked(addr)
    }

    /// Record one failed **password** attempt against an IP — the counter
    /// that arms the tempban. A refused web token is not one of these; see
    /// [`GameBridge::token_refused`].
    pub fn auth_failed(&self, addr: IpAddr) {
        self.guard.record_failure(addr);
    }

    /// Record one refused **bearer token** against an IP, on the guard's
    /// separate counter (`mush_config::ipguard`): it may arm a short
    /// cool-off, and can never tempban.
    pub fn token_refused(&self, addr: IpAddr) {
        self.guard.record_token_failure(addr);
    }

    /// Whether the address is inside a refused-token cool-off.
    #[must_use]
    pub fn is_token_throttled(&self, addr: IpAddr) -> bool {
        self.guard.is_token_throttled(addr)
    }

    /// How much of the address's tempban is left, for a transport that tells
    /// a refused client when to come back. `None` when it is not tempbanned
    /// (a siteban answers [`GameBridge::siteban_active`] instead).
    #[must_use]
    pub fn tempban_remaining(&self, addr: IpAddr) -> Option<Duration> {
        self.guard.tempban_remaining(addr)
    }

    /// Whether a persisted siteban currently covers the address.
    #[must_use]
    pub fn siteban_active(&self, addr: IpAddr) -> bool {
        self.guard
            .siteban_active_at(addr, mush_config::unix_now_s())
    }

    /// The `QUIT` flow, serialized through the world task so a quitter's
    /// in-flight output is never dropped:
    ///
    /// 1. `ConnDown(Quit)` is queued **behind** every line the connection
    ///    already sent; the engine processes those first (their output
    ///    reaches this connection's queue), then announces the clean
    ///    disconnect ("has disconnected." on the last connection) and
    ///    forgets the conn.
    /// 2. A world barrier guarantees all of that has been delivered.
    /// 3. Only then the farewell + `Disconnect` event go out and the session
    ///    detaches. Detaching drops the session's `ConnectionHandle` (and
    ///    with it the output sender), which is what tells the transport's
    ///    pump to close the socket after draining.
    pub(crate) async fn quit(&self, conn: ConnId) {
        if let Some(actor) = self.actor_of(conn) {
            self.link
                .to_server(ToServer::Inbound(WireInbound::ConnDown {
                    conn: conn.0,
                    actor,
                    reason: DisconnectKind::Quit,
                }))
                .await;
            self.delivery_barrier(conn, "quit").await;
        }
        let mut farewell = RichText::tag("system", "Goodbye.");
        if let Some(suffix) = self
            .sessions
            .conn_handle(conn)
            .and_then(|handle| handle.output_brackets().suffix)
        {
            farewell.0.extend(RichText::plain("\n").0);
            farewell
                .0
                .extend(RichText::tag(mush_core::OUTPUT_SUFFIX_TAG, suffix).0);
        }
        send_event_to_conn(
            &self.sessions,
            conn,
            OutputEvent::Disconnect { reason: farewell },
        );
        self.sessions.detach(conn, DetachReason::Quit);
        self.forget_view_sequences(conn);
    }

    pub(crate) fn restore_resume_window(
        &self,
        failed: ConnId,
        original: mush_session::ResumeWindow,
    ) {
        // The old timer may already have fired during provisional world admission.
        if let Some(remaining) = self.sessions.restore_resume_window(failed, original) {
            self.arm_linkdead_reaper(remaining);
        }
    }

    /// Arm one reaper for a session that just went linkdead: after the
    /// grace period, every expired linkdead session is closed and its
    /// character fully disconnected. Reattachment in the meantime revives
    /// the session and [`SessionManager::take_expired`] skips it.
    pub(crate) fn arm_linkdead_reaper(&self, grace: std::time::Duration) {
        let sessions = Arc::clone(&self.sessions);
        let link = Arc::clone(&self.link);
        tokio::spawn(async move {
            tokio::time::sleep(grace).await;
            for expired in sessions.take_expired(Instant::now()) {
                let actor = char_key_obj(expired.character);
                tracing::info!(%actor, account = %expired.account, "linkdead grace expired");
                link.to_server(ToServer::Inbound(WireInbound::SessionGone { actor }))
                    .await;
            }
        });
    }

    /// Undo a failed local session attach.
    ///
    /// This helper changes only the local session table; a caller whose
    /// `ConnUp` entered world custody must enqueue its compensating `ConnDown`
    /// first. If the attach had revived a link-dead session, detach it as
    /// unclean so the prior session and resume ring are restored, then re-arm
    /// expiry. A failed brand-new attach is closed cleanly and leaves no
    /// phantom local session.
    pub(crate) fn rollback_local_attach(&self, conn: ConnId, revived_linkdead: bool) {
        let reason = if revived_linkdead {
            DetachReason::Lost
        } else {
            DetachReason::Booted
        };
        if let Some(DetachOutcome::Linkdead { grace }) = self.sessions.detach(conn, reason) {
            tracing::info!(
                conn = conn.0,
                grace_s = grace.as_secs(),
                "failed reconnect rolled back to linkdead"
            );
            self.arm_linkdead_reaper(grace);
        }
        self.forget_view_sequences(conn);
    }

    /// Undo an attach after `ConnUp` entered world custody. The compensating
    /// lifecycle edge is must-deliver once a boundary accepts it; if the
    /// boundary has vanished, restart resynchronization omits the local
    /// connection after the rollback below.
    async fn compensate_announced_attach(
        &self,
        conn: ConnId,
        actor: ObjId,
        revived_linkdead: bool,
    ) {
        let reason = if revived_linkdead {
            DisconnectKind::Lost
        } else {
            DisconnectKind::Boot
        };
        if !self
            .link
            .to_server(ToServer::Inbound(WireInbound::ConnDown {
                conn: conn.0,
                actor,
                reason,
            }))
            .await
        {
            tracing::warn!(
                conn = conn.0,
                %actor,
                "connect cleanup retained only by restart resynchronization"
            );
        }
        self.rollback_local_attach(conn, revived_linkdead);
    }
}

#[cfg(test)]
mod projection_tests {
    use super::{parse_line_action, render_legal_action_list};
    use mush_contract_tests::{
        assert_projection_text_clean, install_toy_focus, toy_brace_offers, toy_definitions,
        toy_world_with_state,
    };
    use mush_core::{GOD, ObjId, OfferKeyRing, OfferSecret, PerceivedRef};

    #[test]
    fn line_action_parser_accepts_self_and_staff_subject_parameters() {
        let own =
            parse_line_action(r#"willpower-roll with {"pool":"strength+brawl","difficulty":6}"#)
                .unwrap();
        assert_eq!(own.verb, "willpower-roll");
        assert_eq!(own.subject, PerceivedRef::SelfActor);
        assert_eq!(own.parameters["pool"], "strength+brawl");

        let staff =
            parse_line_action(r#"condition-damage ON #42 WITH {"amount":3,"kind":"physical"}"#)
                .unwrap();
        assert_eq!(
            staff.subject,
            PerceivedRef::KnownObject {
                id: ObjId(42),
                revision: 1,
            }
        );
        assert_eq!(staff.parameters["amount"], 3);

        assert!(parse_line_action("brace with []").is_err());
        assert!(parse_line_action("condition-damage on Nick with {}").is_err());
    }

    #[test]
    fn line_action_parser_enforces_legal_action_parameter_bounds_and_shapes() {
        // Nested objects, arrays, floats, nulls, duplicate keys, control chars,
        // invalid names, and >32 parameters are all refused (SAN-M7).
        for bad in [
            r#"brace with {"nested":{"a":1}}"#,
            r#"brace with {"arr":[1,2]}"#,
            r#"brace with {"flt":1.5}"#,
            r#"brace with {"nil":null}"#,
            r#"brace with {"a":1,"a":2}"#,
            r#"brace with {"UPPER":1}"#,
            r#"brace with {".lead":1}"#,
            r#"brace with {"a..b":1}"#,
            r#"brace with {"msg":"bad\u001b[31m"}"#,
        ] {
            let err = parse_line_action(bad).unwrap_err();
            assert!(
                err.contains("parameters"),
                "error for {bad} should mention parameters: {err}"
            );
        }

        // > 32 keys rejected.
        let mut too_many = String::from("brace with {");
        for i in 0..33 {
            if i > 0 {
                too_many.push(',');
            }
            too_many.push_str(&format!(r#""k{i}":{i}"#));
        }
        too_many.push('}');
        assert!(parse_line_action(&too_many).is_err());

        // > 4 KiB text scalar rejected.
        let big_text = format!(r#"brace with {{"msg":"{}"}}"#, "x".repeat(4097));
        assert!(parse_line_action(&big_text).is_err());

        // Booleans, integers, and clean text scalars remain accepted.
        let ok = parse_line_action(r#"brace with {"flag":true,"count":-7,"label":"steady"}"#)
            .expect("valid scalar parameters");
        assert_eq!(ok.parameters["flag"], true);
        assert_eq!(ok.parameters["count"], -7);
        assert_eq!(ok.parameters["label"], "steady");
    }

    #[tokio::test]
    async fn flood_exempt_does_not_bypass_query_respond_or_plus_act_and_respond_sanitizes() {
        use super::*;
        use futures::future::BoxFuture;
        use mush_proto::{ClientCaps, ClientKind, ColorDepth};
        use mush_session::{ConnectionHandle, SessionConfig};

        struct RecordingLink {
            input_msgs: Mutex<Vec<ToServer>>,
            raw_msgs: Mutex<Vec<ToServer>>,
            service_reqs: Mutex<Vec<ServiceReq>>,
        }

        impl RecordingLink {
            fn new() -> Arc<Self> {
                Arc::new(Self {
                    input_msgs: Mutex::new(Vec::new()),
                    raw_msgs: Mutex::new(Vec::new()),
                    service_reqs: Mutex::new(Vec::new()),
                })
            }
        }

        impl GatewayLink for RecordingLink {
            fn to_server(&self, msg: ToServer) -> BoxFuture<'_, bool> {
                self.raw_msgs.lock().unwrap().push(msg);
                Box::pin(async { true })
            }
            fn to_server_input(&self, msg: ToServer) -> BoxFuture<'_, InputSend> {
                self.input_msgs.lock().unwrap().push(msg);
                Box::pin(async { InputSend::Sent })
            }
            fn request(&self, req: ServiceReq) -> BoxFuture<'_, Option<ServiceResp>> {
                self.service_reqs.lock().unwrap().push(req);
                Box::pin(async { Some(ServiceResp::LegalActions(Ok(Vec::new()))) })
            }
        }

        struct DummyAuth;
        impl AuthBackend for DummyAuth {
            async fn verify(&self, _: &str, _: &str) -> AuthOutcome {
                AuthOutcome::BadCredentials
            }
            async fn characters(&self, _: &str) -> Vec<crate::accounts::CharSummary> {
                Vec::new()
            }
            async fn create(
                &self,
                _: &str,
                _: &str,
                char_name: &str,
            ) -> Result<crate::accounts::CharSummary, CreateErr> {
                Ok(crate::accounts::CharSummary {
                    id: ObjId(9),
                    name: char_name.to_owned(),
                })
            }
            async fn create_character(
                &self,
                _: &str,
                _: &str,
            ) -> Result<crate::accounts::CharSummary, CreateErr> {
                Err(CreateErr::NoSuchAccount)
            }
        }

        let sessions = Arc::new(SessionManager::with_config(SessionConfig {
            flood_rate: 0.0001,
            flood_burst: 3.0,
            ..SessionConfig::default()
        }));
        let link = RecordingLink::new();
        let guard = Arc::new(IpGuard::new());
        let bridge = GameBridge::with_link(
            Arc::new(DummyAuth),
            Arc::clone(&sessions),
            link.clone(),
            Arc::clone(&guard),
        );

        let (tx, mut rx) = tokio::sync::mpsc::channel(32);
        let caps = ClientCaps {
            kind: ClientKind::Web,
            color: ColorDepth::TrueColor,
            width: 80,
            height: 24,
            utf8: true,
            structured: true,
        };
        let conn = ConnId(1);
        let actor = ObjId(7);
        let _ = sessions.attach(
            ConnectionHandle::new_structured(conn, IpAddr::from([127, 0, 0, 1]), caps, tx),
            char_key(actor),
            "acct".to_string(),
        );
        // Mark actor flood-exempt (as in mail compose).
        sessions.set_flood_exempt(char_key(actor), true);

        // 1. Respond sanitizes control/BiDi chars, uses `to_server_input` (NOT `to_server`),
        //    and drops oversized epochs.
        bridge
            .respond(
                1,
                10,
                "e-1".to_string(),
                RespondChoice::Text("hi\x1b[31m\u{202E}there".to_string()),
            )
            .await;
        assert!(link.raw_msgs.lock().unwrap().is_empty());
        assert_eq!(link.input_msgs.lock().unwrap().len(), 1);
        assert!(matches!(
            link.input_msgs.lock().unwrap().first(),
            Some(ToServer::Inbound(WireInbound::Respond {
                choice: RespondChoice::Text(t),
                ..
            })) if t == "hi[31mthere" || t == "hithere"
        ));

        // 2. Oversized epoch is dropped silently (still consumes 1 input token).
        bridge
            .respond(
                1,
                11,
                "x".repeat(MAX_RESPOND_EPOCH_BYTES + 1),
                RespondChoice::Cancel,
            )
            .await;
        assert_eq!(link.input_msgs.lock().unwrap().len(), 1);

        // 3. One more respond consumes the 3rd (last) token of the burst. Even
        //    though actor is flood-exempt, further acts MUST be throttled:
        //    responds, +act/+actions and structured requests.
        for id in 12..14 {
            bridge
                .respond(1, id, "e-1".to_string(), RespondChoice::Cancel)
                .await;
        }
        assert_eq!(
            link.input_msgs.lock().unwrap().len(),
            2,
            "flood-exempt must not bypass respond flood control"
        );
        let _ = bridge.line(conn, "+actions").await;
        let _ = bridge.line(conn, "+act brace").await;
        let _ = bridge.line_prechecked(conn, "+actions").await;
        let reference =
            ActionStatusId::new("k5:toy:brace:0000000000000007:01010101010101010101010101010101")
                .unwrap();
        let status = mush_proto::LegalActionRequest::Status { reference };
        bridge
            .invoke(1, 14, mush_proto::InvokeRequest::LegalAction(status))
            .await;
        assert!(
            link.service_reqs.lock().unwrap().is_empty(),
            "flood-exempt must not bypass +actions/+act flood control"
        );
        let request = mush_proto::InvokeRequest::Mind(mush_proto::MindRequest::Remove {
            name: "watch".to_owned(),
        });
        request.validate().unwrap();
        bridge.invoke(1, 15, request).await;
        assert_eq!(
            link.input_msgs.lock().unwrap().len(),
            2,
            "flood-exempt must not bypass invoke flood control"
        );

        // 4. The acts left the queries' own bucket full. It is no more exempt than
        //    theirs, so the fourth query is throttled.
        for id in 16..20 {
            bridge
                .query(1, id, SmolStr::new_static("who"), serde_json::json!({}))
                .await;
        }
        assert_eq!(
            link.raw_msgs.lock().unwrap().len(),
            3,
            "flood-exempt must not bypass query flood control"
        );
        // It has a number, so somebody waits for it and is told. A query without one, and a page
        // of history, are dropped without a word.
        for (id, name) in [(0, "who"), (20, "narrative.backlog")] {
            bridge
                .query(1, id, SmolStr::new(name), serde_json::json!({}))
                .await;
        }
        let mut replies = Vec::new();
        while let Ok(envelope) = rx.try_recv() {
            if let OutputEvent::Reply { id, event } = &envelope.event {
                replies.push((*id, event.clone()));
            }
        }
        let [(19, refusal)] = replies.as_slice() else {
            panic!("{replies:?}");
        };
        let OutputEvent::Sys(line) = &**refusal else {
            panic!("{refusal:?}");
        };
        assert_eq!(line.to_plain_text(), "You're doing that too fast.");

        // 5. Per-/64 registration throttle in GameBridge::create_account.
        for i in 1..=mush_config::ipguard::MAX_REGISTERS_PER_WINDOW {
            let ip: IpAddr = format!("2001:db8:99:1::{i:x}").parse().unwrap();
            assert!(
                bridge
                    .create_account(&format!("u{i}acct"), "secret123", &format!("Char{i}"), ip)
                    .await
                    .is_ok()
            );
        }
        let blocked_ip: IpAddr = "2001:db8:99:1::ffff".parse().unwrap();
        assert_eq!(
            bridge
                .create_account("extraacct", "secret123", "ExtraChar", blocked_ip)
                .await,
            Err(CreateErr::RateLimited)
        );
    }

    #[test]
    fn line_action_list_renders_only_projected_presentation() {
        let (mut world, families) = toy_world_with_state();
        install_toy_focus(world.engine_mut(), &families, GOD, 3);
        world.engine_mut().set_offer_keys(
            OfferKeyRing::new(OfferSecret::new(1, [0x53; 32]).unwrap(), []).unwrap(),
        );
        let offers = toy_brace_offers(world.engine(), GOD, 11, 4)
            .unwrap()
            .projected();
        let rendered = render_legal_action_list(&offers);

        assert!(rendered.contains("+act brace — Brace"));
        assert_projection_text_clean(
            "line legal-action list",
            &rendered,
            &["scene_turn", &toy_definitions().brace.digest().to_string()],
        );
    }
}
