//! Loopback integration: a real russh client drives a full session against
//! the server on an ephemeral port, with a mock [`SshHooks`] standing in
//! for the game binary.
//!
//! Covers the M1 exit-path: `ssh play@…` (auth-none) → welcome banner →
//! bad credentials counted → `create` → auto-connect → world output
//! rendered through the pump → `say` echo → `QUIT` closes the transport
//! and fires the disconnect hook. A second test takes the account-username
//! password route with auto-connect.

use std::collections::HashMap;
use std::net::IpAddr;
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, AtomicUsize, Ordering};
use std::sync::{Arc, Mutex};
use std::time::Duration;

use futures::future::BoxFuture;
use mush_net_ssh::{
    Admission, AuthResult, BlockReason, CharSummary, CreateErr, NewConn, SshConfig, SshHooks,
    SshServer,
};
use mush_proto::{
    InputMode, NarrativeKind, ObjRef, OutputEvent, PanelFrameKind, PromptSpec, RichText, SmolStr,
    WhoEntry,
};
use mush_storykit::{STEP_TIMEOUT, at_most, round_trip, within};
use russh::ChannelMsg;
use tokio::io::{AsyncReadExt, AsyncWriteExt};
use tokio::sync::mpsc;

// ---- mock game ----------------------------------------------------------

#[derive(Default)]
struct MockHooks {
    brackets: Mutex<mush_proto::OutputBrackets>,
    delayed_line_release: tokio::sync::Notify,
    hold_queries: AtomicBool,
    delayed_query_release: tokio::sync::Notify,
    /// account (lowercase) -> (password, characters)
    accounts: Mutex<HashMap<String, (String, Vec<CharSummary>)>>,
    /// account (lowercase) -> registered OpenSSH public-key lines (M19).
    ssh_keys: Mutex<HashMap<String, Vec<String>>>,
    /// Output queues by conn id (dropping one closes that connection).
    txs: Mutex<HashMap<u64, mpsc::Sender<Arc<OutputEvent>>>>,
    lines: Mutex<Vec<(u64, String)>>,
    invokes: Mutex<Vec<(u64, mush_proto::InvokeRequest)>>,
    /// Every read-only query the transport submitted, with its arguments —
    /// the I12 tests assert the `before_seq`/`limit` actually sent.
    queries: Mutex<Vec<(u64, String, serde_json::Value)>>,
    disconnects: Mutex<Vec<u64>>,
    /// (conn id, character key) for each character actually connected — lets a
    /// test prove which character `account+char` direct-entered.
    connected_chars: Mutex<Vec<(u64, u64)>>,
    auth_failures: AtomicUsize,
    auth_busy: AtomicBool,
    create_addrs: Mutex<Vec<IpAddr>>,
    next_char_key: AtomicUsize,
    /// Set to stand in for a persisted siteban on the peer's address (the
    /// guard's other reason for blocking one).
    sitebanned: AtomicBool,
    /// What the accept gate answers (doc 29a §9); `None` admits everyone.
    admission: Mutex<Option<Admission>>,
    /// Every accepted connection the gate was asked about.
    admitted: AtomicUsize,
    /// Every release, with the admission it balanced — proof that the slot
    /// a connection took is given back when it ends, however it ends.
    released: Mutex<Vec<Admission>>,
    /// Every [`ClientCaps`] snapshot observed on connect or resize.
    caps_history: Mutex<Vec<mush_proto::ClientCaps>>,
    /// The feeds the world publishes now.
    panels: Mutex<Vec<String>>,
}

impl MockHooks {
    fn seed_account(&self, name: &str, password: &str, chars: Vec<CharSummary>) {
        self.accounts
            .lock()
            .unwrap()
            .insert(name.to_ascii_lowercase(), (password.to_owned(), chars));
    }

    /// Register an OpenSSH public-key line on an account (the stage-1 store
    /// method's effect, here in the mock).
    fn register_key(&self, name: &str, openssh: &str) {
        self.ssh_keys
            .lock()
            .unwrap()
            .entry(name.to_ascii_lowercase())
            .or_default()
            .push(openssh.to_owned());
    }

    fn tx_of(&self, conn: u64) -> Option<mpsc::Sender<Arc<OutputEvent>>> {
        self.txs.lock().unwrap().get(&conn).cloned()
    }

    /// Make the accept gate answer `admission` for every connection.
    fn admit_with(&self, admission: Admission) {
        *self.admission.lock().unwrap() = Some(admission);
    }

    fn releases(&self) -> Vec<Admission> {
        self.released.lock().unwrap().clone()
    }

    /// Every `narrative.backlog` query seen so far, with its arguments.
    fn backlog_queries(&self) -> Vec<serde_json::Value> {
        self.queries
            .lock()
            .unwrap()
            .iter()
            .filter(|(_, name, _)| name == "narrative.backlog")
            .map(|(_, _, args)| args.clone())
            .collect()
    }
}

/// One narrative line of a `narrative.backlog` page, shaped exactly as
/// `mush-gateway`'s `narrative_backlog_reply` builds it.
fn backlog_line(seq: u64, text: &str) -> serde_json::Value {
    serde_json::json!({
        "seq": seq, "ts": 1_756_300_000_000i64, "kind": "say",
        "actor": { "id": "#5", "name": "Mireille" },
        "text": [ { "text": text } ],
    })
}

/// The reply the gateway sends for a `narrative.backlog` query: a `Reply`
/// with the hard-coded id 0 wrapping a `narrative` Delta panel frame.
fn backlog_reply(lines: serde_json::Value, more: bool, evicted: bool) -> OutputEvent {
    OutputEvent::Reply {
        id: 0,
        event: Box::new(OutputEvent::Panel {
            feed: SmolStr::new_static("narrative"),
            kind: PanelFrameKind::Delta,
            data: serde_json::json!({ "backlog": {
                "before_seq": serde_json::Value::Null, "more": more,
                "evicted": evicted, "lines": lines } }),
        }),
    }
}

impl SshHooks for MockHooks {
    fn manifest_panels(&self) -> Vec<String> {
        self.panels.lock().unwrap().clone()
    }

    fn begin_local_reply(&self, _conn: u64) -> BoxFuture<'_, mush_net_ssh::LocalReply> {
        let brackets = self.brackets.lock().unwrap().clone();
        Box::pin(async move { mush_net_ssh::LocalReply::with_guard(brackets, ()) })
    }

    fn auth_account<'a>(
        &'a self,
        account: &'a str,
        password: &'a str,
    ) -> BoxFuture<'a, AuthResult> {
        Box::pin(async move {
            if self.auth_busy.load(Ordering::SeqCst) {
                return AuthResult::Busy;
            }
            let key = account.to_ascii_lowercase();
            let accounts = self.accounts.lock().unwrap();
            match accounts.get(&key) {
                Some((pw, chars)) if pw == password => AuthResult::Ok {
                    account: key.clone(),
                    characters: chars.clone(),
                },
                _ => AuthResult::BadCreds,
            }
        })
    }

    fn create_account<'a>(
        &'a self,
        account: &'a str,
        password: &'a str,
        addr: IpAddr,
    ) -> BoxFuture<'a, Result<(), CreateErr>> {
        Box::pin(async move {
            self.create_addrs.lock().unwrap().push(addr);
            let key = account.to_ascii_lowercase();
            let mut accounts = self.accounts.lock().unwrap();
            if accounts.contains_key(&key) {
                return Err(CreateErr::Taken);
            }
            if password.len() < 4 {
                return Err(CreateErr::Weak);
            }
            let char_key = 100 + self.next_char_key.fetch_add(1, Ordering::Relaxed) as u64;
            // M1: creating an account creates a same-named character.
            let mut name = key.clone();
            if let Some(first) = name.get_mut(..1) {
                first.make_ascii_uppercase();
            }
            accounts.insert(
                key,
                (
                    password.to_owned(),
                    vec![CharSummary {
                        key: char_key,
                        name,
                    }],
                ),
            );
            Ok(())
        })
    }

    fn auth_account_key<'a>(
        &'a self,
        account: &'a str,
        openssh_key: &'a str,
    ) -> BoxFuture<'a, AuthResult> {
        Box::pin(async move {
            use russh::keys::ssh_key::PublicKey;
            let key = account.to_ascii_lowercase();
            // Parse the offered key; compare by key material, never raw string.
            let Ok(offered) = PublicKey::from_openssh(openssh_key) else {
                return AuthResult::BadCreds;
            };
            let accounts = self.accounts.lock().unwrap();
            let Some((_, chars)) = accounts.get(&key) else {
                return AuthResult::BadCreds;
            };
            let stored = self.ssh_keys.lock().unwrap();
            let matched = stored.get(&key).is_some_and(|lines| {
                lines.iter().any(|line| {
                    PublicKey::from_openssh(line)
                        .is_ok_and(|pk| pk.key_data() == offered.key_data())
                })
            });
            if matched {
                AuthResult::Ok {
                    account: key.clone(),
                    characters: chars.clone(),
                }
            } else {
                AuthResult::BadCreds
            }
        })
    }

    fn connect_character<'a>(
        &'a self,
        conn: NewConn,
        account: &'a str,
        character: u64,
    ) -> BoxFuture<'a, Result<(), String>> {
        Box::pin(async move {
            let tx = conn.tx.clone();
            self.caps_history.lock().unwrap().push(conn.caps);
            self.connected_chars
                .lock()
                .unwrap()
                .push((conn.id, character));
            self.txs.lock().unwrap().insert(conn.id, conn.tx);
            let ev = Arc::new(OutputEvent::Sys(RichText::plain(format!(
                "Welcome, {account}!"
            ))));
            tx.send(ev).await.map_err(|_| "queue closed".to_owned())?;
            Ok(())
        })
    }

    fn line(&self, conn: u64, line: String) -> BoxFuture<'_, ()> {
        Box::pin(async move {
            self.lines.lock().unwrap().push((conn, line.clone()));
            if line == "hold-reply" {
                let tx = self.tx_of(conn).unwrap();
                tx.send(Arc::new(OutputEvent::Sys(RichText::plain(
                    "reply-progress",
                ))))
                .await
                .unwrap();
                self.delayed_line_release.notified().await;
                tx.send(Arc::new(OutputEvent::Sys(RichText::plain(
                    "reply-complete",
                ))))
                .await
                .unwrap();
                return;
            }
            if line.eq_ignore_ascii_case("quit") {
                // The farewell must drain before the channel closes, as in production.
                if let Some(tx) = self.tx_of(conn) {
                    let _ = tx
                        .send(Arc::new(OutputEvent::Disconnect {
                            reason: RichText::plain("Goodbye."),
                        }))
                        .await;
                }
                self.txs.lock().unwrap().remove(&conn);
            } else if let Some(said) = line.strip_prefix("say ")
                && let Some(tx) = self.tx_of(conn)
            {
                let ev = Arc::new(OutputEvent::Narrative {
                    kind: NarrativeKind::Say,
                    actor: Some(ObjRef::new("#10", "Nick")),
                    text: RichText::plain(said),
                });
                let _ = tx.send(ev).await;
            }
        })
    }

    fn invoke(&self, conn: u64, id: u64, request: mush_proto::InvokeRequest) -> BoxFuture<'_, ()> {
        Box::pin(async move {
            self.invokes.lock().unwrap().push((conn, request.clone()));
            let Some(tx) = self.tx_of(conn) else {
                return;
            };
            let mush_proto::InvokeRequest::Mind(request) = request else {
                panic!("Mind-only fixture")
            };
            use mush_proto::MindResponse;
            let result = match request {
                mush_proto::MindRequest::Read { name, revision } => MindResponse::Read {
                    name,
                    revision,
                    base: mush_proto::MindEditBase {
                        edit: 9,
                        revision: Some(3),
                    },
                    draft: Box::new(exec_draft()),
                    rules_text: Default::default(),
                    rules_source: Default::default(),
                    diagnostics: Vec::new(),
                },
                mush_proto::MindRequest::Replace { name, base, .. } => MindResponse::Edited {
                    name,
                    base: mush_proto::MindEditBase {
                        edit: base.edit + 1,
                        revision: base.revision,
                    },
                },
                mush_proto::MindRequest::Check { .. } => {
                    tx.send(Arc::new(OutputEvent::InvokeResult {
                        id,
                        result: mush_proto::InvokeResult::Mind(MindResponse::Queued { job: 12 }),
                    }))
                    .await
                    .unwrap();
                    tokio::task::yield_now().await;
                    MindResponse::Checked {
                        job: 12,
                        reports: vec![],
                        diagnostics: vec![mush_proto::MindDiagnostic {
                            field: "source".into(),
                            message: "syntax".into(),
                            line: Some(2),
                            column: Some(3),
                        }],
                    }
                }
                _ => MindResponse::Error {
                    code: "refused".into(),
                    message: "unsupported fixture operation".into(),
                },
            };
            tx.send(Arc::new(OutputEvent::InvokeResult {
                id,
                result: mush_proto::InvokeResult::Mind(result),
            }))
            .await
            .unwrap();
        })
    }

    fn query(
        &self,
        conn: u64,
        id: u64,
        name: String,
        args: serde_json::Value,
    ) -> BoxFuture<'_, ()> {
        Box::pin(async move {
            self.queries
                .lock()
                .unwrap()
                .push((conn, name.clone(), args.clone()));
            if self.hold_queries.load(Ordering::SeqCst) {
                self.delayed_query_release.notified().await;
            }
            let Some(tx) = self.tx_of(conn) else {
                return;
            };
            // The TUI widgets submit read-only queries; answer each with the
            // Reply/Panel a real binary would (via the world's query handlers).
            let ev = match name.as_str() {
                "who" => OutputEvent::Who(vec![WhoEntry {
                    name: "Alice".into(),
                    alias: None,
                    idle_s: 0,
                    conn_s: 42,
                    location: None,
                    here: false,
                    doing: None,
                }]),
                "mail.list" => OutputEvent::Panel {
                    feed: SmolStr::new_static("mail"),
                    kind: PanelFrameKind::Keyframe,
                    data: serde_json::json!({
                        "folder": "inbox",
                        "entries": [
                            { "index": 1, "status": "unread",
                              "from": { "name": "Bento" }, "subject": "Welcome" }
                        ],
                    }),
                },
                "intel.list" => OutputEvent::Panel {
                    feed: SmolStr::new_static("intel"),
                    kind: PanelFrameKind::Keyframe,
                    data: serde_json::json!({
                        "count": 1,
                        "records": [
                            { "subject": "Mallory", "kind": "spoke",
                              "detail": "plotting", "provenance": "seen by Snitch",
                              "room": "Bar", "ts": 0 }
                        ],
                    }),
                },
                // Interface plan I12: the per-viewer resume ring, paged.
                // The mock keeps two pages so `@history more` has somewhere
                // to go, and the second one is the floor.
                "narrative.backlog" => match args.get("before_seq").and_then(|v| v.as_u64()) {
                    None => backlog_reply(
                        serde_json::json!([
                            backlog_line(42, "second words"),
                            backlog_line(41, "older words"),
                        ]),
                        true,
                        false,
                    ),
                    Some(41) => backlog_reply(
                        serde_json::json!([backlog_line(30, "oldest words")]),
                        false,
                        true,
                    ),
                    Some(_) => backlog_reply(serde_json::json!([]), false, true),
                },
                _ => return,
            };
            let ev = match ev {
                OutputEvent::Reply { event, .. } => OutputEvent::Reply { id, event },
                other => other,
            };
            let _ = tx.send(Arc::new(ev)).await;
        })
    }

    fn disconnected(&self, conn: u64) -> BoxFuture<'_, ()> {
        Box::pin(async move {
            self.disconnects.lock().unwrap().push(conn);
            self.txs.lock().unwrap().remove(&conn);
        })
    }

    fn create_character<'a>(
        &'a self,
        account: &'a str,
        name: &'a str,
    ) -> BoxFuture<'a, Result<CharSummary, String>> {
        Box::pin(async move {
            let key = account.to_ascii_lowercase();
            let mut accounts = self.accounts.lock().unwrap();
            let Some((_, chars)) = accounts.get_mut(&key) else {
                return Err("No such account.".to_owned());
            };
            // Mirrors the binary's [game].max_characters cap (2 here).
            if chars.len() >= 2 {
                return Err("That account already has the maximum number of characters.".to_owned());
            }
            let char_key = 100 + self.next_char_key.fetch_add(1, Ordering::Relaxed) as u64;
            let c = CharSummary {
                key: char_key,
                name: name.to_owned(),
            };
            chars.push(c.clone());
            Ok(c)
        })
    }

    fn is_ip_blocked(&self, _addr: IpAddr) -> bool {
        // Mirrors the binary's IpGuard policy: 5 failures arm a tempban.
        self.sitebanned.load(Ordering::Relaxed) || self.auth_failures.load(Ordering::Relaxed) >= 5
    }

    fn block_reason(&self, addr: IpAddr) -> Option<BlockReason> {
        if self.sitebanned.load(Ordering::Relaxed) {
            return Some(BlockReason::Siteban);
        }
        // The guard's default ban length, so the sentence the test reads is
        // the sentence a freshly tempbanned player reads.
        self.is_ip_blocked(addr)
            .then_some(BlockReason::TooManyFailures {
                remaining: Duration::from_secs(900),
            })
    }

    fn auth_failed(&self, _addr: IpAddr) {
        self.auth_failures.fetch_add(1, Ordering::Relaxed);
    }

    fn admit_connection(&self, _addr: IpAddr) -> Admission {
        self.admitted.fetch_add(1, Ordering::Relaxed);
        self.admission.lock().unwrap().unwrap_or(Admission::Admit)
    }

    fn release_connection(&self, _addr: IpAddr, admission: Admission) {
        self.released.lock().unwrap().push(admission);
    }

    fn caps_changed(&self, _conn: u64, caps: mush_proto::ClientCaps) {
        self.caps_history.lock().unwrap().push(caps);
    }
}

// ---- client-side plumbing ----------------------------------------------

struct AcceptAll;

impl russh::client::Handler for AcceptAll {
    type Error = russh::Error;

    async fn check_server_key(
        &mut self,
        _key: &russh::keys::PublicKeyOrCertificate,
    ) -> Result<bool, Self::Error> {
        Ok(true)
    }
}

/// [`AcceptAll`] that also keeps the authentication banners the server sent
/// — the ones an OpenSSH client prints before it gives up.
#[derive(Clone, Default)]
struct BannerRecorder(Arc<Mutex<Vec<String>>>);

impl BannerRecorder {
    fn text(&self) -> String {
        self.0.lock().unwrap().concat()
    }
}

impl russh::client::Handler for BannerRecorder {
    type Error = russh::Error;

    async fn check_server_key(
        &mut self,
        _key: &russh::keys::PublicKeyOrCertificate,
    ) -> Result<bool, Self::Error> {
        Ok(true)
    }

    async fn auth_banner(
        &mut self,
        banner: &str,
        _session: &mut russh::client::Session,
    ) -> Result<(), Self::Error> {
        self.0.lock().unwrap().push(banner.to_owned());
        Ok(())
    }
}

struct Term {
    channel: russh::Channel<russh::client::Msg>,
    seen: String,
}

/// Drop ANSI CSI sequences (`ESC [ … final`) so assertions match the text
/// a player reads, not the styling.
fn strip_ansi(s: &str) -> String {
    let mut out = String::with_capacity(s.len());
    let mut chars = s.chars().peekable();
    while let Some(c) = chars.next() {
        if c == '\u{1b}' {
            if chars.peek() == Some(&'[') {
                chars.next();
                for f in chars.by_ref() {
                    if ('\u{40}'..='\u{7e}').contains(&f) {
                        break;
                    }
                }
            }
            continue;
        }
        out.push(c);
    }
    out
}

impl Term {
    /// Read channel data until `needle` shows up in everything seen so far
    /// (ANSI styling stripped).
    async fn expect(&mut self, needle: &str) {
        let deadline = tokio::time::Instant::now() + STEP_TIMEOUT;
        while !strip_ansi(&self.seen).contains(needle) {
            let msg = tokio::time::timeout_at(deadline, self.channel.wait())
                .await
                .unwrap_or_else(|_| {
                    panic!(
                        "timeout waiting for {needle:?}; seen so far: {:?}",
                        self.seen
                    )
                });
            match msg {
                Some(ChannelMsg::Data { data }) => {
                    self.seen.push_str(&String::from_utf8_lossy(&data));
                }
                Some(_) => {}
                None => panic!(
                    "channel closed while waiting for {needle:?}; seen: {:?}",
                    self.seen
                ),
            }
        }
    }

    /// [`Self::expect`], reading only what arrived after `mark` (a byte offset
    /// into `seen`), for a needle that may already be on the screen earlier.
    async fn expect_after(&mut self, mark: usize, needle: &str) {
        let deadline = tokio::time::Instant::now() + STEP_TIMEOUT;
        while !strip_ansi(&self.seen[mark..]).contains(needle) {
            let msg = tokio::time::timeout_at(deadline, self.channel.wait())
                .await
                .unwrap_or_else(|_| {
                    panic!(
                        "timeout waiting for {needle:?}; seen so far: {:?}",
                        self.seen
                    )
                });
            match msg {
                Some(ChannelMsg::Data { data }) => {
                    self.seen.push_str(&String::from_utf8_lossy(&data));
                }
                Some(_) => {}
                None => panic!(
                    "channel closed while waiting for {needle:?}; seen: {:?}",
                    self.seen
                ),
            }
        }
    }

    /// Read until one of `needles` shows after `mark`; which one.
    async fn expect_one_of_after(&mut self, mark: usize, needles: &[&str]) -> usize {
        loop {
            let seen = strip_ansi(&self.seen[mark..]);
            if let Some(at) = needles.iter().position(|needle| seen.contains(needle)) {
                return at;
            }
            match within("one of the needles", self.channel.wait()).await {
                Some(ChannelMsg::Data { data }) => {
                    self.seen.push_str(&String::from_utf8_lossy(&data));
                }
                Some(_) => {}
                None => panic!(
                    "channel closed while waiting for one of {needles:?}; seen: {:?}",
                    self.seen
                ),
            }
        }
    }

    /// Keep reading the terminal until `cond` holds, so a screen that repaints
    /// while the story waits never backs up the channel's window. The wait is
    /// the kit's loop under its one step limit.
    async fn read_until(&mut self, what: &str, cond: impl Fn() -> bool) {
        mush_storykit::wait_until(STEP_TIMEOUT, what, async || {
            // What has already arrived; a zero span reads without waiting.
            while let Some(Some(msg)) = at_most(Duration::ZERO, self.channel.wait()).await {
                if let ChannelMsg::Data { data } = msg {
                    self.seen.push_str(&String::from_utf8_lossy(&data));
                }
            }
            cond()
        })
        .await;
    }

    async fn send_line(&mut self, line: &str) {
        let bytes = format!("{line}\r").into_bytes();
        self.channel.data(&bytes[..]).await.expect("send line");
    }

    /// Send raw bytes (TUI hotkeys, e.g. Tab to cycle the secondary pane).
    async fn send_bytes(&mut self, bytes: &[u8]) {
        self.channel.data(bytes).await.expect("send bytes");
    }

    /// Wait for the server to close the channel/connection.
    async fn expect_close(&mut self) {
        let deadline = tokio::time::Instant::now() + STEP_TIMEOUT;
        loop {
            let msg = tokio::time::timeout_at(deadline, self.channel.wait())
                .await
                .expect("timeout waiting for close");
            match msg {
                None | Some(ChannelMsg::Close) => return,
                Some(ChannelMsg::Data { data }) => {
                    self.seen.push_str(&String::from_utf8_lossy(&data));
                }
                Some(_) => {}
            }
        }
    }
}

/// A host key directory of this run's own, named by no clock (doc 51 rule T).
fn unique_key_path(tag: &str) -> PathBuf {
    mush_storykit::scratch_dir("mush-net-ssh-loopback", tag).expect("a scratch directory")
}

/// **The mark that a deadline has run out** (doc 51 §3.3) for every
/// connection the story's server accepted before [`DeadlineMark::begin`].
///
/// A second server on the same deadline, with hooks of its own, accepts one
/// client. Its deadline began after theirs, so once the second server has
/// given that client's slot back, theirs has run out too. A story asserts
/// "still open" or "still held" then, where it used to sleep past the
/// deadline and hope.
struct DeadlineMark {
    hooks: Arc<MockHooks>,
    _handle: Option<russh::client::Handle<AcceptAll>>,
    _stream: Option<tokio::net::TcpStream>,
}

impl DeadlineMark {
    /// A client that completes the key exchange and never authenticates: the
    /// server disconnects it at the deadline and gives its slot back then.
    async fn begin(tag: &str, deadline: Duration) -> DeadlineMark {
        let hooks = Arc::new(MockHooks::default());
        let addr = start_server_with(tag, Arc::clone(&hooks), deadline).await;
        let config = Arc::new(russh::client::Config::default());
        let handle = russh::client::connect(config, addr, AcceptAll)
            .await
            .expect("connect the mark");
        DeadlineMark {
            hooks,
            _handle: Some(handle),
            _stream: None,
        }
    }

    /// A client that sends its version line and stalls in the key exchange:
    /// its slot comes back only at the cut, a [`mush_net_ssh::DISCONNECT_GRACE`]
    /// after the deadline. Its release marks the deadline and the grace.
    async fn begin_stalled(tag: &str, deadline: Duration) -> DeadlineMark {
        let hooks = Arc::new(MockHooks::default());
        let addr = start_server_with(tag, Arc::clone(&hooks), deadline).await;
        let mut stream = tokio::net::TcpStream::connect(addr)
            .await
            .expect("connect the mark");
        stream
            .write_all(b"SSH-2.0-stall\r\n")
            .await
            .expect("the mark's version line");
        DeadlineMark {
            hooks,
            _handle: None,
            _stream: Some(stream),
        }
    }

    /// Until the mark's slot is back.
    async fn passed(self) {
        wait_until("the mark's release", STEP_TIMEOUT, || {
            self.hooks.releases() == [Admission::Admit]
        })
        .await;
    }
}

async fn start_server(tag: &str, hooks: Arc<MockHooks>) -> std::net::SocketAddr {
    start_server_with(tag, hooks, mush_net_ssh::DEFAULT_AUTH_DEADLINE).await
}

/// [`start_server`] with an explicit accept-time deadline (the tests of the
/// doc 29a §9 gates run it at a second).
async fn start_server_with(
    tag: &str,
    hooks: Arc<MockHooks>,
    auth_deadline: Duration,
) -> std::net::SocketAddr {
    let cfg = SshConfig {
        listen: "127.0.0.1:0".parse().unwrap(),
        host_key_path: unique_key_path(tag).join("host_ed25519"),
        banner: "Welcome to rustmush!\nA MUSH over SSH.".to_owned(),
        auth_deadline,
    };
    let bound = SshServer::bind(cfg, hooks).await.expect("bind");
    let addr = bound.local_addr();
    tokio::spawn(async move {
        let _ = bound.run().await;
    });
    addr
}

async fn open_shell_on(
    handle: &russh::client::Handle<AcceptAll>,
) -> russh::Channel<russh::client::Msg> {
    open_shell_sized(handle, 80, 24).await
}

/// A shell on a PTY of the given size (the TUI test wants the 120-column
/// budget, where the WHO rail is shown).
async fn open_shell_sized(
    handle: &russh::client::Handle<AcceptAll>,
    cols: u32,
    rows: u32,
) -> russh::Channel<russh::client::Msg> {
    let channel = handle.channel_open_session().await.expect("open channel");
    channel
        .request_pty(true, "xterm-256color", cols, rows, 0, 0, &[])
        .await
        .expect("pty");
    channel.request_shell(true).await.expect("shell");
    channel
}

/// Poll `cond` every 25 ms until it holds or `within` elapses; the
/// elapsed time, so a test can also say *when* something happened.
async fn wait_until(what: &str, within: Duration, cond: impl Fn() -> bool) -> Duration {
    let started = tokio::time::Instant::now();
    loop {
        if cond() {
            return started.elapsed();
        }
        assert!(
            started.elapsed() < within,
            "{what} did not happen within {within:?}"
        );
        tokio::time::sleep(Duration::from_millis(25)).await;
    }
}

/// Read from a raw TCP client until the server ends the connection (EOF or
/// a reset), returning everything it sent first.
async fn read_to_end_or_reset(stream: &mut tokio::net::TcpStream, within: Duration) -> Vec<u8> {
    let mut seen = Vec::new();
    let mut buf = [0u8; 1024];
    let deadline = tokio::time::Instant::now() + within;
    loop {
        match tokio::time::timeout_at(deadline, stream.read(&mut buf)).await {
            Ok(Ok(0)) | Ok(Err(_)) => return seen,
            Ok(Ok(n)) => seen.extend_from_slice(&buf[..n]),
            Err(_) => panic!("the server never ended the connection within {within:?}"),
        }
    }
}

// ---- the tests ----------------------------------------------------------

#[tokio::test]
async fn play_flow_create_connect_say_quit() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("play", Arc::clone(&hooks)).await;

    let (handle, mut term) = {
        let config = Arc::new(russh::client::Config::default());
        let mut handle = russh::client::connect(config, addr, AcceptAll)
            .await
            .expect("connect");
        let auth = handle.authenticate_none("play").await.expect("auth-none");
        assert!(auth.success(), "play must be accepted with no auth");
        let channel = open_shell_on(&handle).await;
        (
            handle,
            Term {
                channel,
                seen: String::new(),
            },
        )
    };

    // Classic welcome screen.
    term.expect("Welcome to rustmush!").await;
    term.expect("connect <account> <password>").await;

    // Bad in-band credentials are counted against the IP.
    term.send_line("connect ghost nope").await;
    term.expect("password is wrong").await;
    assert_eq!(hooks.auth_failures.load(Ordering::Relaxed), 1);

    // Unknown verbs get help, not silence.
    term.send_line("frobnicate").await;
    term.expect("Unknown command \"frobnicate\"").await;

    // Create makes account + same-named character and auto-connects.
    term.send_line("create nick s3cretpw").await;
    term.expect("Account created.").await;
    term.expect("Welcome, nick!").await;

    // In-game lines reach the hooks; world output comes back rendered.
    term.send_line("say hi").await;
    term.expect("Nick says, \"hi\"").await;

    // QUIT: the "world" drops the queue; the server closes the transport.
    term.send_line("QUIT").await;
    term.expect("Goodbye.").await;
    term.expect_close().await;

    let lines = hooks.lines.lock().unwrap().clone();
    let texts: Vec<&str> = lines.iter().map(|(_, l)| l.as_str()).collect();
    assert!(texts.contains(&"say hi"), "lines seen: {texts:?}");
    assert!(texts.contains(&"QUIT"), "lines seen: {texts:?}");

    // The disconnect hook fires once the transport is torn down.
    wait_until("the disconnected hook", STEP_TIMEOUT, || {
        !hooks.disconnects.lock().unwrap().is_empty()
    })
    .await;

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// The in-band brute-force gate: once the hooks report the address blocked
/// (5 failures), the *already open* welcome screen refuses further
/// `connect` attempts and closes — the tempban is not just for new TCP
/// connections.
#[tokio::test]
async fn in_band_lockout_closes_open_welcome_screen() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("lockout", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    let auth = handle.authenticate_none("play").await.expect("auth-none");
    assert!(auth.success());
    let channel = open_shell_on(&handle).await;
    let mut term = Term {
        channel,
        seen: String::new(),
    };
    term.expect("Welcome to rustmush!").await;

    // Five bad guesses ride the pre-auth flood burst (burst 5).
    for _ in 0..5 {
        term.send_line("connect victim nope").await;
    }
    // Wait until all five failures registered server-side.
    wait_until("5 in-band failures", STEP_TIMEOUT, || {
        hooks.auth_failures.load(Ordering::Relaxed) >= 5
    })
    .await;
    // Guess again once the flood bucket holds a token: the blocked address is
    // refused outright and the connection closes. The server says when the
    // bucket is empty (a line it throttles is answered "too fast"), so the
    // story types the guess again on that answer instead of sleeping out a
    // refill it would have to restate.
    mush_storykit::wait_until(STEP_TIMEOUT, "the flood bucket's refill", async || {
        let mark = term.seen.len();
        term.send_line("connect victim nope").await;
        let answer = term
            .expect_one_of_after(
                mark,
                &[
                    "You're doing that too fast.",
                    "Too many failed logins from your address",
                ],
            )
            .await;
        answer == 1
    })
    .await;
    term.expect_close().await;
    assert_eq!(
        hooks.auth_failures.load(Ordering::Relaxed),
        5,
        "the blocked attempt must never reach the auth backend"
    );

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// The 2026-09-20 incident, at the front door. A tempbanned address typing
/// `ssh -p 6789 play@…` used to meet a bare `Auth::reject()` at auth-none,
/// fall through to `password`, and sit at a prompt no password could satisfy
/// that said nothing about why. Now it is told in the authentication banner
/// — the one thing an OpenSSH client displays for a connection it never
/// authenticates — and refused with an EMPTY method list, so the client has
/// nothing left to try and never prompts.
#[tokio::test]
async fn a_tempbanned_address_is_told_why_and_offered_no_method() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("blocked-banner", Arc::clone(&hooks)).await;
    // Arm the mock's tempban (5 failures) without a live connection.
    hooks.auth_failures.store(5, Ordering::Relaxed);

    let banners = BannerRecorder::default();
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, banners.clone())
        .await
        .expect("connect");

    // The front door, exactly as the owner typed it.
    let auth = handle.authenticate_none("play").await.expect("auth-none");
    match auth {
        russh::client::AuthResult::Success => panic!("a blocked address must not be admitted"),
        russh::client::AuthResult::Failure {
            remaining_methods, ..
        } => assert!(
            remaining_methods.is_empty(),
            "no method may be offered, or OpenSSH prompts for a password: {remaining_methods:?}"
        ),
    }
    assert_eq!(
        banners.text(),
        "Too many failed logins from your address. Try again in 15 minutes.\r\n"
    );

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// A siteban is a different fact and says so: staff set it, it may be
/// permanent, and promising a countdown would be a lie.
#[tokio::test]
async fn a_sitebanned_address_gets_its_own_wording() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("siteban-banner", Arc::clone(&hooks)).await;
    hooks.sitebanned.store(true, Ordering::Relaxed);

    let banners = BannerRecorder::default();
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, banners.clone())
        .await
        .expect("connect");

    // The account route is refused the same way as the front door.
    let auth = handle
        .authenticate_password("nick", "pw123")
        .await
        .expect("auth-password");
    assert!(!auth.success());
    assert_eq!(
        banners.text(),
        "Connections from your address are not permitted.\r\n"
    );
    assert_eq!(
        hooks.auth_failures.load(Ordering::Relaxed),
        0,
        "the blocked attempt must never reach the auth backend"
    );

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// An unblocked address sees no banner at all: the auth-none front door is
/// unchanged, which is the thing this fix must not break.
#[tokio::test]
async fn the_front_door_is_unchanged_for_an_unblocked_address() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("no-banner", Arc::clone(&hooks)).await;

    let banners = BannerRecorder::default();
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, banners.clone())
        .await
        .expect("connect");
    let auth = handle.authenticate_none("play").await.expect("auth-none");
    assert!(auth.success(), "play is still accepted with no auth");
    assert_eq!(banners.text(), "");

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// The M2 character-select screen: multiple characters show a numbered
/// menu (with the newchar hint), picking by number connects, `newchar`
/// creates-and-connects, the per-account cap refuses politely, and an
/// account with zero characters lands on the same screen instead of a
/// dead end.
#[tokio::test]
async fn char_select_menu_newchar_and_cap() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "duo",
        "pw123",
        vec![
            CharSummary {
                key: 7,
                name: "Zoe".to_owned(),
            },
            CharSummary {
                key: 8,
                name: "Max".to_owned(),
            },
        ],
    );
    hooks.seed_account("fresh", "pw123", vec![]);
    let addr = start_server("charselect", Arc::clone(&hooks)).await;
    let config = Arc::new(russh::client::Config::default());

    // Two characters: numbered menu, pick #2.
    let mut handle = russh::client::connect(Arc::clone(&config), addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_password("duo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("Characters on duo:").await;
    term.expect("1) Zoe").await;
    term.expect("2) Max").await;
    term.expect("newchar <Name>").await;
    term.send_line("2").await;
    term.expect("Welcome, duo!").await;

    // Cap: the mock allows 2 characters; a third is refused and the menu
    // comes back (the select screen survives the error).
    let mut handle2 = russh::client::connect(Arc::clone(&config), addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle2
            .authenticate_password("duo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let mut term2 = Term {
        channel: open_shell_on(&handle2).await,
        seen: String::new(),
    };
    term2.expect("Characters on duo:").await;
    term2.send_line("newchar Trinity").await;
    term2.expect("maximum number of characters").await;
    term2
        .expect("Enter a number, newchar <Name>, or QUIT:")
        .await;
    term2.send_line("Zoe").await; // picking by name still works
    term2.expect("Welcome, duo!").await;

    // Zero characters: the select screen offers newchar instead of a dead
    // end, and creating auto-connects.
    let mut handle3 = russh::client::connect(Arc::clone(&config), addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle3
            .authenticate_password("fresh", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let mut term3 = Term {
        channel: open_shell_on(&handle3).await,
        seen: String::new(),
    };
    term3.expect("has no characters yet").await;
    term3.send_line("newchar").await;
    term3.expect("Usage: newchar <Name>").await;
    term3.send_line("newchar Neo").await;
    term3.expect("Character Neo created.").await;
    term3.expect("Welcome, fresh!").await;

    for h in [handle, handle2, handle3] {
        let _ = h.disconnect(russh::Disconnect::ByApplication, "", "").await;
    }
}

// ---- public-key auth fixtures (M19) -------------------------------------

/// A fixed ed25519 OpenSSH **private** key (test-only; generated once with
/// `ssh-keygen -t ed25519`). Embedding a fixed pair keeps the loopback test
/// deterministic — no RNG, no filesystem. The matching public line is
/// derived at runtime via [`priv_key`]`.public_key()`.
const TEST_PRIV: &str = "\
-----BEGIN OPENSSH PRIVATE KEY-----
b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
QyNTUxOQAAACAimbLmJ8+bw424vILUEi+XY4bI9f/KJQPsh5DzC6fyogAAAKANWMViDVjF
YgAAAAtzc2gtZWQyNTUxOQAAACAimbLmJ8+bw424vILUEi+XY4bI9f/KJQPsh5DzC6fyog
AAAEAxj4SkgEcYjlGJjsCyLFctOcsJ/hm6ZWXlqQgTZw5esSKZsuYnz5vDjbi8gtQSL5dj
hsj1/8olA+yHkPMLp/KiAAAAFmxvb3BiYWNrLXRlc3RAcnVzdG11c2gBAgMEBQYH
-----END OPENSSH PRIVATE KEY-----
";

/// A second, unrelated ed25519 private key — never registered, so it must
/// fall through public-key auth to the password fallback.
const WRONG_PRIV: &str = "\
-----BEGIN OPENSSH PRIVATE KEY-----
b3BlbnNzaC1rZXktdjEAAAAABG5vbmUAAAAEbm9uZQAAAAAAAAABAAAAMwAAAAtzc2gtZW
QyNTUxOQAAACDIklxIsFZ/Zadggeq52MwqDO/a/eFZXR/6b4VgHPcERwAAAJi9ZbfhvWW3
4QAAAAtzc2gtZWQyNTUxOQAAACDIklxIsFZ/Zadggeq52MwqDO/a/eFZXR/6b4VgHPcERw
AAAEAlMRUdks8bgtY+gCvj5eL0OLVEDFKWe3JfaP4GX7rTlsiSXEiwVn9lp2CB6rnYzCoM
79r94VldH/pvhWAc9wRHAAAADndyb25nQHJ1c3RtdXNoAQIDBAUGBw==
-----END OPENSSH PRIVATE KEY-----
";

fn priv_key(pem: &str) -> russh::keys::PrivateKey {
    russh::keys::PrivateKey::from_openssh(pem).expect("parse test private key")
}

/// The OpenSSH public-key line ("type base64 comment") for a private key —
/// what the account registers via `@sshkey/add` / the stage-1 store method.
fn public_line(pem: &str) -> String {
    priv_key(pem)
        .public_key()
        .to_openssh()
        .expect("render public key")
}

/// Wrap a private key for russh's `authenticate_publickey` (ed25519 ignores
/// the hash-alg argument).
fn signing_key(pem: &str) -> russh::keys::PrivateKeyWithHashAlg {
    russh::keys::PrivateKeyWithHashAlg::new(Arc::new(priv_key(pem)), None)
}

/// A stored ed25519 key authenticates and lands in game with no password:
/// `ssh -i key nick@game` → auto-connect (single character).
#[tokio::test]
async fn pubkey_auth_lands_in_game() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "nick",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Nick".to_owned(),
        }],
    );
    hooks.register_key("nick", &public_line(TEST_PRIV));
    let addr = start_server("pubkey", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    let auth = handle
        .authenticate_publickey("nick", signing_key(TEST_PRIV))
        .await
        .expect("auth attempt");
    assert!(auth.success(), "a registered key must authenticate");
    // Not one failure was counted on the happy path.
    assert_eq!(hooks.auth_failures.load(Ordering::Relaxed), 0);

    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    // Single character → auto-connect, straight into the game.
    term.expect("Welcome, nick!").await;
    term.send_line("say hi").await;
    term.expect("Nick says, \"hi\"").await;

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// Regression (M19 deploy): a real OpenSSH client probes with `none` FIRST to
/// discover the method list, so the reject MUST advertise `publickey` — else
/// `ssh -i key <account>@host` never offers the key and drops to password.
/// (The other pubkey tests offer the key directly, bypassing this discovery
/// step, so they cannot catch a missing advertisement.) Also asserts that an
/// unregistered-but-owned key offer is NOT counted as an auth failure (so an
/// ssh-agent with several keys cannot self-trip the tempban).
#[tokio::test]
async fn auth_none_advertises_publickey_and_key_miss_is_not_counted() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "nick",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Nick".to_owned(),
        }],
    );
    hooks.register_key("nick", &public_line(TEST_PRIV));
    let addr = start_server("pk-discovery", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");

    // The none-probe an OpenSSH client does first: the server must offer
    // publickey (so the client goes on to sign its key) plus the password
    // fallback.
    let none = handle.authenticate_none("nick").await.expect("auth-none");
    match none {
        russh::client::AuthResult::Failure {
            remaining_methods, ..
        } => {
            assert!(
                remaining_methods.contains(&russh::MethodKind::PublicKey),
                "publickey must be advertised after the none-probe (else ssh -i never offers the key)"
            );
            assert!(
                remaining_methods.contains(&russh::MethodKind::Password),
                "password fallback must remain advertised"
            );
        }
        other => panic!("expected a Failure with a method list, got {other:?}"),
    }

    // A wrong key the client provably owns is not ban-worthy.
    let wrong = handle
        .authenticate_publickey("nick", signing_key(WRONG_PRIV))
        .await
        .expect("auth attempt");
    assert!(
        !wrong.success(),
        "an unregistered key must not authenticate"
    );
    assert_eq!(
        hooks.auth_failures.load(Ordering::Relaxed),
        0,
        "an unregistered-but-owned key offer must NOT count toward the tempban"
    );

    // The registered key still authenticates on the same connection.
    let ok = handle
        .authenticate_publickey("nick", signing_key(TEST_PRIV))
        .await
        .expect("auth attempt");
    assert!(ok.success(), "the registered key authenticates");
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// `ssh -i key account+char@game` direct-enters the named character (the
/// zero-step login), skipping the character-select screen — and only ever a
/// character the authenticated account owns.
#[tokio::test]
async fn pubkey_plus_char_direct_enters_owned_character() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "duo",
        "pw123",
        vec![
            CharSummary {
                key: 7,
                name: "Zoe".to_owned(),
            },
            CharSummary {
                key: 8,
                name: "Max".to_owned(),
            },
        ],
    );
    hooks.register_key("duo", &public_line(TEST_PRIV));
    let addr = start_server("pubkey-plus", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    let auth = handle
        .authenticate_publickey("duo+Max", signing_key(TEST_PRIV))
        .await
        .expect("auth attempt");
    assert!(auth.success());

    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    // Direct-enter: the game greeting, never the numbered select menu.
    term.expect("Welcome, duo!").await;
    assert!(
        !strip_ansi(&term.seen).contains("Characters on duo:"),
        "a matching +char must skip the character-select screen"
    );
    // Prove it entered Max (key 8), not Zoe.
    let connected = hooks.connected_chars.lock().unwrap().clone();
    assert_eq!(
        connected.iter().map(|(_, k)| *k).collect::<Vec<_>>(),
        vec![8],
        "the +char must direct-enter the named owned character (Max=8)"
    );

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// A `+char` that the account does NOT own (typo, or a cross-account name)
/// falls to *this account's* character-select screen — never auto-enters and
/// never reveals another account (invariant S2).
#[tokio::test]
async fn pubkey_plus_unowned_char_falls_to_char_select() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "duo",
        "pw123",
        vec![
            CharSummary {
                key: 7,
                name: "Zoe".to_owned(),
            },
            CharSummary {
                key: 8,
                name: "Max".to_owned(),
            },
        ],
    );
    hooks.register_key("duo", &public_line(TEST_PRIV));
    let addr = start_server("pubkey-unowned", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    // "Ghost" belongs to no one on this account.
    let auth = handle
        .authenticate_publickey("duo+Ghost", signing_key(TEST_PRIV))
        .await
        .expect("auth attempt");
    assert!(auth.success());

    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    // Lands on this account's own select screen; no character auto-entered.
    term.expect("Characters on duo:").await;
    term.expect("1) Zoe").await;
    term.expect("2) Max").await;
    assert!(
        hooks.connected_chars.lock().unwrap().is_empty(),
        "an unowned +char must not connect any character"
    );

    // Picking an owned character from the menu still works.
    term.send_line("1").await;
    term.expect("Welcome, duo!").await;

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// A wrong (unregistered) key does not grant access and does not kill the
/// fallback: public-key auth fails, then password auth on the same handle
/// succeeds (invariant S1 — a key miss rejects toward password, never a hard
/// reject).
#[tokio::test]
async fn wrong_pubkey_falls_back_to_password() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "nick",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Nick".to_owned(),
        }],
    );
    // Only the correct key is registered.
    hooks.register_key("nick", &public_line(TEST_PRIV));
    let addr = start_server("pubkey-wrong", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");

    // The wrong key is refused (russh verified its signature; our lookup finds
    // no match) and the client is steered toward password.
    let auth = handle
        .authenticate_publickey("nick", signing_key(WRONG_PRIV))
        .await
        .expect("auth attempt");
    assert!(!auth.success(), "an unregistered key must not authenticate");

    // Password fallback on the same handle still works.
    let auth = handle
        .authenticate_password("nick", "pw123")
        .await
        .expect("auth attempt");
    assert!(auth.success(), "password fallback must survive a key miss");

    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("Welcome, nick!").await;

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

// ---- account-username password auth (M2) --------------------------------

#[tokio::test]
async fn account_username_password_auth_auto_connects() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "zoe",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Zoe".to_owned(),
        }],
    );
    let addr = start_server("account", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");

    // Wrong password is refused and counted.
    let auth = handle
        .authenticate_password("zoe", "wrong")
        .await
        .expect("auth attempt");
    assert!(!auth.success());
    assert_eq!(hooks.auth_failures.load(Ordering::Relaxed), 1);

    // Right password: in (russh requires a fresh attempt on same handle).
    let auth = handle
        .authenticate_password("zoe", "pw123")
        .await
        .expect("auth attempt");
    assert!(auth.success());

    let channel = open_shell_on(&handle).await;
    let mut term = Term {
        channel,
        seen: String::new(),
    };
    // Exactly one character: auto-connect, no select screen.
    term.expect("Welcome, zoe!").await;
    term.send_line("say hello").await;
    term.expect("Nick says, \"hello\"").await;

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// The M15 TUI plumbing end-to-end: `@tui` enters the full-screen ratatui
/// frame (WHO rail + main frame + input line), a command typed inside it
/// reaches the world and its output lands in the scrollback, and `@notui`
/// restores byte-for-byte line mode (a subsequent `say` renders the classic
/// way again).
#[tokio::test]
async fn tui_enter_shows_frame_then_notui_restores_line_mode() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("tui", Arc::clone(&hooks)).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_none("play")
            .await
            .expect("auth-none")
            .success()
    );
    let mut term = Term {
        channel: open_shell_sized(&handle, 120, 34).await,
        seen: String::new(),
    };
    term.expect("Welcome to rustmush!").await;
    term.send_line("create nick s3cretpw").await;
    term.expect("Welcome, nick!").await;

    // Enter the TUI: the frame carries the main-frame title, the WHO rail,
    // and (after the auto-submitted `who` query replies) a listed player.
    term.send_line("@tui").await;
    term.expect("rustmush").await; // main-frame block title
    term.expect("WHO").await; // rail block title
    term.expect("Alice").await; // WHO rail entry from the query reply
    // Entering the TUI switches to the alternate screen and hides the cursor.
    assert!(
        term.seen.contains("\u{1b}[?1049h"),
        "expected the alternate-screen enter sequence"
    );

    // The shell is modal (interface plan I2): Enter opens the box, then a
    // command typed there reaches the world and its narrative reply is
    // applied to the scrollback and repainted.
    term.send_bytes(b"\r").await;
    term.send_line("say hello").await;
    term.expect("hello").await;
    assert!(
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .any(|(_, l)| l == "say hello"),
        "the TUI input line must forward commands to the world"
    );

    // Esc returns to nav mode; the bare digit `3` switches to the mail
    // screen, which submits the `mail.list` query — its Panel keyframe reply
    // repaints the pane with the listed message.
    term.send_bytes(b"\x1b").await;
    term.send_bytes(b"3").await;
    term.expect("@mail").await; // the mail pane title
    term.expect("Bento").await; // sender from the mail.list reply

    // `6` switches to the intel screen (submits `intel.list`); its reply
    // repaints the pane with the filed record.
    term.send_bytes(b"6").await;
    term.expect("+intel").await; // the intel pane title
    term.expect("Mallory").await; // subject from the intel.list reply

    // The widget queries reached the world through the read-only query seam.
    assert!(
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .all(|(_, l)| l != "mail.list" && l != "intel.list"),
        "widget refreshes must go through hooks.query, never hooks.line"
    );

    // `@notui` leaves the alternate screen (restoring the cursor) and
    // restores line mode; a fresh `say` renders the classic way again.
    let before_notui = term.seen.len();
    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    term.send_line("say back").await;
    term.expect("Nick says, \"back\"").await;
    assert!(
        term.seen[before_notui..].contains("\u{1b}[?1049l"),
        "expected the alternate-screen leave sequence after @notui"
    );

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

// ---- I12: scene history over the line, and into the TUI -----------------

/// Front-door connect, create, and land in game — the preamble every I12
/// test shares.
async fn play_session(
    tag: &str,
    hooks: &Arc<MockHooks>,
) -> (russh::client::Handle<AcceptAll>, Term) {
    let addr = start_server(tag, Arc::clone(hooks)).await;
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_none("play")
            .await
            .expect("auth-none")
            .success()
    );
    let mut term = Term {
        channel: open_shell_sized(&handle, 120, 34).await,
        seen: String::new(),
    };
    term.expect("Welcome to rustmush!").await;
    term.send_line("create nick s3cretpw").await;
    term.expect("Welcome, nick!").await;
    (handle, term)
}

/// `@history` is answered from the viewer's own resume ring through the
/// read-only query seam: a header, the page OLDEST FIRST (the wire carries
/// it newest first), and a footer naming the next step. It is intercepted
/// transport-side, so the world never sees the verb — the same bargain
/// `@tui` makes, and the reason it never stamps idle.
#[tokio::test]
async fn line_mode_history_prints_the_page_oldest_first() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("hist", &hooks).await;
    assert!(
        hooks.backlog_queries().is_empty(),
        "nothing is asked for until the player asks"
    );

    term.send_line("@history").await;
    term.expect("older words").await;
    term.expect("@history more for older").await;
    let seen = strip_ansi(&term.seen);
    assert!(
        seen.contains("older history: 2 line(s), oldest first"),
        "{seen:?}"
    );
    assert!(
        seen.find("older words") < seen.find("second words"),
        "oldest first: {seen:?}"
    );
    assert_eq!(
        hooks.backlog_queries(),
        vec![serde_json::json!({ "before_seq": serde_json::Value::Null, "limit": 20 })],
        "an explicit, non-zero limit: the gateway reads an absent one as ONE line"
    );
    assert!(
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .all(|(_, l)| !l.eq_ignore_ascii_case("@history")),
        "the world never sees the verb"
    );

    // A tail we cannot read is answered here too, not forwarded.
    term.send_line("@history banana").await;
    term.expect("Usage: @history").await;
    assert_eq!(hooks.backlog_queries().len(), 1, "usage asks nothing");

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// `@history more` carries the cursor — the OLDEST seq of the last page —
/// and stops when the server says there is nothing below it.
#[tokio::test]
async fn line_mode_history_more_pages_from_the_cursor() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("histmore", &hooks).await;

    term.send_line("@history").await;
    term.expect("@history more for older").await;
    term.send_line("@history more").await;
    term.expect("oldest words").await;
    term.expect("older history has rolled off the server").await;
    let q = hooks.backlog_queries();
    assert_eq!(q.len(), 2, "{q:?}");
    assert_eq!(
        q[1],
        serde_json::json!({ "before_seq": 41, "limit": 20 }),
        "the second page continues from the first page's oldest line"
    );

    // Exhausted: a further `more` is refused here rather than re-asked.
    term.send_line("@history more").await;
    term.expect("There is no older history.").await;
    assert_eq!(hooks.backlog_queries().len(), 2);

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// `+history <n>` is the same command for the players who reach for the `+`
/// family first, and the count is honoured.
#[tokio::test]
async fn line_mode_plus_history_is_the_same_command() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("histplus", &hooks).await;

    term.send_line("+history 5").await;
    term.expect("older words").await;
    assert_eq!(
        hooks.backlog_queries(),
        vec![serde_json::json!({ "before_seq": serde_json::Value::Null, "limit": 5 })]
    );

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// A `narrative` Delta nobody asked for prints NOTHING: the page renderer is
/// armed by the request, never by the frame. (A marker event pushed behind
/// it proves the pump really did process the page and drop it.)
#[tokio::test]
async fn an_unsolicited_narrative_panel_prints_nothing_in_line_mode() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("histunsol", &hooks).await;

    let conn = *hooks
        .txs
        .lock()
        .unwrap()
        .keys()
        .next()
        .expect("a connected character");
    let tx = hooks.tx_of(conn).expect("its queue");
    tx.send(Arc::new(backlog_reply(
        serde_json::json!([backlog_line(99, "phantom words")]),
        true,
        false,
    )))
    .await
    .expect("queue open");
    tx.send(Arc::new(OutputEvent::Sys(RichText::plain("marker line"))))
        .await
        .expect("queue open");
    term.expect("marker line").await;
    assert!(
        !strip_ansi(&term.seen).contains("phantom words"),
        "{:?}",
        term.seen
    );

    // The test's clone of the queue would keep the pump alive past QUIT.
    drop(tx);
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// `@tui` primes the first page of history at entry, so a player who
/// reconnects into a running scene reads the last few minutes of it without
/// pressing anything.
#[tokio::test]
async fn tui_entry_surfaces_the_primed_history_page() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("histtui", &hooks).await;

    term.send_line("@tui").await;
    // The frame writer moves the cursor between words, so match one word at
    // a time rather than the phrase.
    term.expect("older").await;
    term.expect("second").await;
    assert_eq!(
        hooks.backlog_queries(),
        vec![serde_json::json!({ "before_seq": serde_json::Value::Null, "limit": 100 })]
    );

    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// B-421: a world that comes back from a restart with other feeds is asked for them at the next
/// `@tui`, on the same connection.
#[tokio::test]
async fn tui_reopened_after_a_restart_asks_for_the_new_feeds() {
    let hooks = Arc::new(MockHooks::default());
    *hooks.panels.lock().unwrap() = vec!["comsys".to_owned()];
    let (handle, mut term) = play_session("new-feeds", &hooks).await;
    let asked = |feed: &str| {
        let queries = hooks.queries.lock().unwrap();
        queries.iter().any(|(_, name, _)| name == feed)
    };

    term.send_line("@tui").await;
    wait_until("the first entry", STEP_TIMEOUT, || asked("comsys.state")).await;
    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    assert!(!asked("tacsim.quests"), "the first world has no quests");

    *hooks.panels.lock().unwrap() = vec!["comsys".to_owned(), "tacsim.quests".to_owned()];
    term.send_line("@tui").await;
    wait_until("the new feed's query", STEP_TIMEOUT, || {
        asked("tacsim.quests")
    })
    .await;

    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// The transport verbs (`@tui`, `@history`, `+history`) are intercepted
/// whatever input context the world has open — a mail body, a chargen
/// answer, a draft edit — exactly as `@tui` has always been. Recorded as a
/// decision, not a bug: `@history` typed at a `Mail>` prompt reads the scene
/// back and is NOT appended to the body. Gating it on the editor's prompt
/// would have to gate `@tui` with it, or the two verbs diverge.
#[tokio::test]
async fn line_mode_history_is_read_inside_a_world_prompt() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("histprompt", &hooks).await;

    let conn = *hooks
        .txs
        .lock()
        .unwrap()
        .keys()
        .next()
        .expect("a connected character");
    let tx = hooks.tx_of(conn).expect("its queue");
    tx.send(Arc::new(OutputEvent::Prompt(PromptSpec {
        mode: InputMode::Normal,
        text: Some(RichText::plain("Mail>")),
    })))
    .await
    .expect("queue open");
    term.expect("Mail>").await;

    term.send_line("@history").await;
    term.expect("older words").await;
    term.expect("@history more for older").await;
    assert_eq!(
        hooks.backlog_queries(),
        vec![serde_json::json!({ "before_seq": serde_json::Value::Null, "limit": 20 })],
        "the page was fetched by the transport"
    );
    assert!(
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .all(|(_, l)| !l.to_ascii_lowercase().starts_with("@history")),
        "the line never reached the world's input stack: {:?}",
        hooks.lines.lock().unwrap()
    );

    // The test's clone of the queue would keep the pump alive past QUIT.
    drop(tx);
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// Invariant T1 restated for I12: a connection that never types `@history`
/// sees nothing of it — no chrome, no query, no change to the classic line
/// flow.
#[tokio::test]
async fn a_connection_that_never_asks_for_history_sees_none_of_it() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("histnone", &hooks).await;

    term.send_line("say hello").await;
    term.expect("Nick says, \"hello\"").await;
    let seen = strip_ansi(&term.seen);
    for absent in [
        "older history",
        "oldest first",
        "@history more",
        "no older history",
    ] {
        assert!(!seen.contains(absent), "{absent:?} in {seen:?}");
    }
    assert!(hooks.backlog_queries().is_empty());

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

// ---- 16b cut B.2: the cockpit's timer heal rides the pump's tick ----------

/// The committed cockpit fixture every renderer reads: a seated frame of
/// match 7.
const COCKPIT_FRAME: &str =
    include_str!("../../../web/src/lib/fixtures/cockpit/cockpit_frame.json");

/// `B-59` over a real session: a TUI pilot holds a seated frame whose
/// `arena.map` answer never comes (the mock answers neither arena feed, as
/// the bridge drops a throttled query in silence), and no frame follows it —
/// the arena pushes one only when it changes. The pump's four-second WHO tick
/// is the only thing left to ask, so the map ask the TUI's heal owes must
/// reach the world through the query seam on that tick, right after `who`.
/// Up to two ticks of wall time: the frame's own ask arms the latch, and a
/// tick inside it asks nothing.
#[tokio::test]
async fn the_pump_tick_re_asks_a_lost_arena_map() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("heal", &hooks).await;
    term.send_line("@tui").await;
    // The WHO rail entry from the entry query reply: the TUI is up (a bare
    // "WHO" could still match line-mode text).
    term.expect("Alice").await;
    let conn = hooks
        .connected_chars
        .lock()
        .unwrap()
        .last()
        .expect("connected")
        .0;
    let tx = hooks.tx_of(conn).expect("the session's output queue");
    let frame: serde_json::Value = serde_json::from_str(COCKPIT_FRAME).expect("fixture JSON");
    tx.send(Arc::new(OutputEvent::Panel {
        feed: SmolStr::new_static("arena.cockpit"),
        kind: PanelFrameKind::Keyframe,
        data: frame,
    }))
    .await
    .expect("queue open");

    let names = || -> Vec<String> {
        hooks
            .queries
            .lock()
            .unwrap()
            .iter()
            .filter(|(c, _, _)| *c == conn)
            .map(|(_, n, _)| n.clone())
            .collect()
    };
    let map_asks = |names: &[String]| names.iter().filter(|n| *n == "arena.map").count();
    // The frame's own ask, answered by nothing.
    term.read_until("the frame's map ask", || map_asks(&names()) >= 1)
        .await;
    // Then the heal's, on a tick: two ticks and the latch.
    term.read_until("the tick's heal of the map", || map_asks(&names()) >= 2)
        .await;
    let seen = names();
    let heal = seen
        .iter()
        .enumerate()
        .filter(|(_, n)| *n == "arena.map")
        .nth(1)
        .map(|(at, _)| at)
        .expect("a second map ask");
    assert_eq!(
        seen.get(heal.wrapping_sub(1)).map(String::as_str),
        Some("who"),
        "the heal rides the WHO tick, right after `who`: {seen:?}"
    );

    // The test's clone of the queue would keep the pump alive past QUIT.
    drop(tx);
    // Back to the scene (the frame opened screen 0), where Enter opens the box.
    term.send_bytes(b"1").await;
    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

// ---- 16b cut B.3: `@tui` opens on the room (`B-66`) ------------------------

/// A room with one one-letter exit, as a `look` or a walk sends it.
fn room_event(name: &str, id: &str) -> OutputEvent {
    OutputEvent::Room(mush_proto::RoomView {
        name: name.into(),
        id: id.into(),
        desc: RichText::plain("Stone walls."),
        contents: vec![],
        exits: vec![mush_proto::ExitRef {
            name: "Up".into(),
            aliases: vec!["u".into()],
        }],
        zone: None,
        ambient: Default::default(),
    })
}

/// TUI text with every space taken out: the TUI paints cells, and the spaces
/// between words are never sent.
fn squeezed(raw: &str) -> String {
    strip_ansi(raw)
        .chars()
        .filter(|c| !c.is_whitespace())
        .collect()
}

/// The session's output queue, by the last character connected.
fn last_tx(hooks: &MockHooks) -> (u64, mpsc::Sender<Arc<OutputEvent>>) {
    let conn = hooks
        .connected_chars
        .lock()
        .unwrap()
        .last()
        .expect("connected")
        .0;
    (conn, hooks.tx_of(conn).expect("the session's output queue"))
}

/// `B-66` in line mode: a room shown before `@tui` is the one the TUI opens on —
/// its status line names it at once, rather than `(no room yet)` until the world
/// happens to send another.
#[tokio::test]
async fn tui_opens_on_the_room_line_mode_was_last_shown() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("room-line", &hooks).await;
    let (_, tx) = last_tx(&hooks);
    tx.send(Arc::new(room_event("Scullery", "#40")))
        .await
        .expect("queue open");
    term.expect("Scullery").await;
    let opened = term.seen.len();
    term.send_line("@tui").await;
    term.expect_after(opened, "Alice").await; // the TUI is up (the WHO rail)
    // The TUI paints cells and never sends the spaces between words, so the
    // screen is read squeezed.
    let screen = squeezed(&term.seen[opened..]);
    assert!(screen.contains("Scullery#40"), "{screen:?}");
    assert!(!screen.contains("noroomyet"), "{screen:?}");

    drop(tx);
    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// `B-66` in TUI mode: the pump records the room BEFORE its line/TUI branch, so a
/// room reached while the TUI is up — a walk, a `BOARD` — is the one a second
/// `@tui` opens on after `@notui`. Before this the manifest was fed by the line
/// renderer alone, which never sees a TUI-mode event, and `leave_tui` copied
/// nothing back: the second TUI opened on the room the player had left.
#[tokio::test]
async fn a_room_seen_in_tui_mode_is_remembered_for_the_next_tui() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("room-tui", &hooks).await;
    let (_, tx) = last_tx(&hooks);
    tx.send(Arc::new(room_event("Scullery", "#40")))
        .await
        .expect("queue open");
    term.expect("Scullery").await;
    term.send_line("@tui").await;
    term.expect("Alice").await;
    // The walk, inside the TUI: a `Reply`-wrapped room too, as the attach look
    // B.4 builds arrives.
    let walked = term.seen.len();
    tx.send(Arc::new(OutputEvent::Reply {
        id: 0,
        event: Box::new(room_event("Pantry", "#41")),
    }))
    .await
    .expect("queue open");
    term.expect_after(walked, "Pantry").await;
    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    // A fresh TUI: its first paint names the room the player walked to.
    let reopened = term.seen.len();
    term.send_line("@tui").await;
    term.expect_after(reopened, "Alice").await;
    let screen = squeezed(&term.seen[reopened..]);
    assert!(screen.contains("Pantry#41"), "{screen:?}");
    assert!(
        !screen.contains("Scullery"),
        "the room the player left: {screen:?}"
    );

    drop(tx);
    term.send_bytes(b"\r").await;
    term.send_line("@notui").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

// ---- M6 typed authoring exec: real signed handshake and chunked stdin ----
fn exec_draft() -> mush_proto::MindDraft {
    mush_proto::MindDraft {
        source: "// exact\r\nfn think(view, card) {}\n".into(),
        schema: serde_json::json!({"sections":[]}),
        presets: serde_json::json!({}),
        profiles: serde_json::json!({"Default":{}}),
        rules: serde_json::json!({}),
        declared_class: "I".into(),
        mind_abi: "fixture".into(),
    }
}
fn exec_hooks() -> Arc<MockHooks> {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "author",
        "pw123",
        vec![CharSummary {
            key: 77,
            name: "Pilot".into(),
        }],
    );
    hooks.register_key("author", &public_line(TEST_PRIV));
    hooks
}
async fn exec_client(
    addr: std::net::SocketAddr,
    user: &str,
    key: bool,
) -> russh::client::Handle<AcceptAll> {
    let mut client =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .expect("connect");
    let auth = if key {
        client
            .authenticate_publickey(user, signing_key(TEST_PRIV))
            .await
            .expect("signed key")
    } else {
        client
            .authenticate_password(user, "pw123")
            .await
            .expect("password")
    };
    assert!(auth.success());
    client
}
async fn exec_result(
    channel: &mut russh::Channel<russh::client::Msg>,
) -> (Vec<mush_proto::InvokeResult>, u32) {
    tokio::time::timeout(STEP_TIMEOUT, async {
        let mut bytes = Vec::new();
        let mut status = None;
        while let Some(message) = channel.wait().await {
            match message {
                ChannelMsg::Data { data } => bytes.extend_from_slice(&data),
                ChannelMsg::ExitStatus { exit_status } => status = Some(exit_status),
                ChannelMsg::Close => break,
                _ => {}
            }
        }
        let records = bytes
            .split(|byte| *byte == b'\n')
            .filter(|line| !line.is_empty())
            .map(|line| serde_json::from_slice(line).expect("only JSON, no room/ANSI output"))
            .collect();
        (records, status.expect("final exit status"))
    })
    .await
    .expect("exec deadline")
}
#[tokio::test]
async fn mind_exec_signed_key_pull_push_check_keep_exact_chunks_and_final_status() {
    let hooks = exec_hooks();
    let addr = start_server("mind-exec", hooks.clone()).await;
    let client = exec_client(addr, "author+Pilot", true).await;
    let mut channel = client.channel_open_session().await.expect("channel");
    channel
        .exec(true, b"mind pull".to_vec())
        .await
        .expect("exec");
    let input = serde_json::to_vec(&mush_proto::MindRequest::Read {
        name: "mine".into(),
        revision: Some("3".into()),
    })
    .expect("json");
    for chunk in input.chunks(3) {
        channel.data(chunk).await.expect("chunk");
    }
    channel.eof().await.expect("stdin eof");
    let (results, status) = exec_result(&mut channel).await;
    assert_eq!(status, 0);
    let Some(mush_proto::InvokeResult::Mind(mush_proto::MindResponse::Read {
        draft,
        revision,
        ..
    })) = results.last()
    else {
        panic!("read response");
    };
    assert_eq!(**draft, exec_draft());
    assert_eq!(revision.as_deref(), Some("3"));
    assert_eq!(
        hooks
            .connected_chars
            .lock()
            .unwrap()
            .first()
            .map(|(_, key)| *key),
        Some(77)
    );

    let client = exec_client(addr, "author", true).await;
    let mut channel = client.channel_open_session().await.expect("channel");
    channel
        .exec(true, b"mind push".to_vec())
        .await
        .expect("exec");
    let request = mush_proto::MindRequest::Replace {
        name: "mine".into(),
        base: mush_proto::MindEditBase {
            edit: 9,
            revision: Some(3),
        },
        draft: Box::new(exec_draft()),
    };
    let bytes = serde_json::to_vec(&request).expect("json");
    for chunk in bytes.chunks(7) {
        channel.data(chunk).await.expect("chunk");
    }
    channel.eof().await.expect("eof");
    assert_eq!(exec_result(&mut channel).await.1, 0);
    assert!(
        hooks
            .invokes
            .lock()
            .unwrap()
            .iter()
            .any(|(_, got)| got == &mush_proto::InvokeRequest::Mind(request.clone()))
    );

    let client = exec_client(addr, "author", true).await;
    let mut channel = client.channel_open_session().await.expect("channel");
    channel
        .exec(true, b"mind check".to_vec())
        .await
        .expect("exec");
    channel
        .data(br#"{"op":"check","name":"mine","base":{"edit":10,"revision":3}}"#.as_slice())
        .await
        .expect("data");
    channel.eof().await.expect("eof");
    let (results, status) = exec_result(&mut channel).await;
    assert_eq!(
        status, 1,
        "queued acknowledgement must not claim check success"
    );
    assert!(matches!(
        results.first(),
        Some(mush_proto::InvokeResult::Mind(
            mush_proto::MindResponse::Queued { .. }
        ))
    ));
    assert!(matches!(
        results.last(),
        Some(mush_proto::InvokeResult::Mind(
            mush_proto::MindResponse::Checked { .. }
        ))
    ));
    assert!(
        hooks.lines.lock().unwrap().is_empty(),
        "never command interpolation"
    );
}
#[tokio::test]
async fn mind_exec_rejects_password_foreign_character_unknown_command_and_oversize() {
    for (tag, user, key, command, oversized) in [
        ("mind-password", "author", false, "mind pull", false),
        ("mind-foreign", "author+Other", true, "mind pull", false),
        ("mind-shell", "author", true, "mind pull; sh", false),
        ("mind-oversize", "author", true, "mind push", true),
    ] {
        let hooks = exec_hooks();
        let addr = start_server(tag, hooks.clone()).await;
        let client = exec_client(addr, user, key).await;
        let mut channel = client.channel_open_session().await.expect("channel");
        channel
            .exec(true, command.as_bytes().to_vec())
            .await
            .expect("exec request");
        if oversized {
            // Aggregate bound applies across packets, before JSON allocation.
            for _ in 0..=mush_proto::MAX_INVOKE_BYTES / 4096 {
                if channel.data(vec![b'x'; 4096].as_slice()).await.is_err() {
                    break;
                }
            }
        }
        let (_, status) = exec_result(&mut channel).await;
        assert_ne!(status, 0);
        assert!(hooks.invokes.lock().unwrap().is_empty());
        assert!(hooks.connected_chars.lock().unwrap().is_empty());
    }
}
#[tokio::test]
async fn mind_exec_close_before_eof_discards_partial_source_without_invocation() {
    let hooks = exec_hooks();
    let addr = start_server("mind-cancel-input", hooks.clone()).await;
    let client = exec_client(addr, "author", true).await;
    let channel = client.channel_open_session().await.expect("channel");
    channel
        .exec(true, b"mind push".to_vec())
        .await
        .expect("exec");
    channel
        .data(br#"{"op":"replace","name":"mine","draft":{"source":"unfinished"#.as_slice())
        .await
        .expect("partial");
    channel.close().await.expect("close");
    client
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await
        .expect("disconnect");
    tokio::task::yield_now().await;
    assert!(hooks.invokes.lock().unwrap().is_empty());
    assert!(hooks.connected_chars.lock().unwrap().is_empty());
}

// ---- doc 20 cut SM.4b: the arrival line and the second principal's map over SSH ----------

/// The events `tacsim`'s `tests/driving.rs` blessed from the world (`TACSIM_BLESS=1 cargo test
/// -p tacsim --test domain_field driving::sm4b_the_site_map_fixtures_are_blessed`): the operator's real
/// `ARRIVED` event and a second principal's real `+tv/map site` events, serialised as the world
/// produced them.
const SITE_EVENTS: &str = include_str!("../../../web/src/lib/fixtures/site/site_events.json");

/// The text a line-mode event prints.
fn event_text(event: &OutputEvent) -> String {
    serde_json::to_value(event)
        .ok()
        .and_then(|value| {
            value["d"].as_array().map(|parts| {
                parts
                    .iter()
                    .filter_map(|part| part["text"].as_str())
                    .collect::<String>()
            })
        })
        .unwrap_or_default()
}

/// **V4 and V5's SSH half — the arrival line and the other principal's map print over SSH**
/// (doc 20 cut SM.4b; lead ruling 8, the brief's decision P10): a real russh client in line mode,
/// the world's own events pushed through the session's queue — the operator's `ARRIVED`, then the
/// second principal's `+tv/map site` lines. The client's screen holds the arrival text verbatim
/// and every line of the map, and no grid line holds an ore glyph (`1`–`3`, `+`, `.`).
#[tokio::test]
async fn sm4b_the_arrival_line_and_the_other_map_print_over_ssh() {
    let events: serde_json::Value = serde_json::from_str(SITE_EVENTS).expect("the fixture");
    let arrival: OutputEvent =
        serde_json::from_value(events["arrival"].clone()).expect("an output event");
    let other_map: Vec<OutputEvent> =
        serde_json::from_value(events["other_map"].clone()).expect("output events");
    let arrival_text = event_text(&arrival);
    // `tacsim`'s D13 blesses exactly the operator's `ARRIVED` ("Rig {n} arrives at {addr}{reading}.").
    assert!(
        arrival_text.starts_with("Rig 1 arrives at ") && arrival_text.ends_with('.'),
        "{arrival_text}"
    );
    let lines: Vec<String> = other_map.iter().map(event_text).collect();
    assert!(lines.len() > 3 + 32, "{lines:?}");
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("sitemap", &hooks).await;
    let conn = *hooks
        .txs
        .lock()
        .unwrap()
        .keys()
        .next()
        .expect("a connected character");
    let tx = hooks.tx_of(conn).expect("its queue");
    let mark = term.seen.len();
    tx.send(Arc::new(arrival)).await.expect("queue open");
    for event in other_map {
        tx.send(Arc::new(event)).await.expect("queue open");
    }
    term.expect_after(mark, &arrival_text).await;
    let last = lines.last().cloned().unwrap_or_default();
    term.expect_after(mark, &last).await;
    let seen = strip_ansi(&term.seen[mark..]);
    for line in &lines {
        assert!(seen.contains(line.as_str()), "{line:?} reached the client");
    }
    // The grid: the 32 rows after the title and the legend's two lines.
    for row in lines.iter().skip(3).take(32) {
        assert_eq!(row.chars().count(), 64, "{row}");
        assert!(
            !row.chars().any(|c| ['1', '2', '3', '+', '.'].contains(&c)),
            "an ore glyph reached the second principal: {row}"
        );
    }
    drop(tx);
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

// ---------------------------------------------------------------------------
// Doc 20 cut SM.7 — the cycle line over SSH
// ---------------------------------------------------------------------------

/// `tacsim`'s M14-blessed mining events: the operator's real `CYCLE_DONE` and `CORED` events.
const MINE_EVENTS: &str = include_str!("../../../web/src/lib/fixtures/site/mine_events.json");

/// **A11 — the cycle line prints over SSH** (doc 20 cut SM.7): a real russh client in line mode,
/// the world's own events pushed through the session's queue — the operator's cycle line, then
/// its blind core's line. The client's screen holds both texts verbatim.
#[tokio::test]
async fn sm7_the_cycle_line_prints_over_ssh() {
    let events: serde_json::Value = serde_json::from_str(MINE_EVENTS).expect("the fixture");
    let cycle: OutputEvent =
        serde_json::from_value(events["cycle"].clone()).expect("an output event");
    let cored: OutputEvent =
        serde_json::from_value(events["cored"].clone()).expect("an output event");
    let (cycle_text, cored_text) = (event_text(&cycle), event_text(&cored));
    // `tacsim`'s M14 blesses exactly `CYCLE_DONE` ("Rig {n}, cycle {k} of {cycles}: {t} t {ore};
    // hopper {hopper}.") and `CORED` ("Rig {n} cored {reading}: {lift}; hopper {hopper}.").
    assert!(
        cycle_text.starts_with("Rig 1, cycle 1 of ") && cycle_text.ends_with(" of 12 t."),
        "{cycle_text}"
    );
    assert!(
        cored_text.starts_with("Rig 1 cored ") && cored_text.ends_with(" of 12 t."),
        "{cored_text}"
    );
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("mining", &hooks).await;
    let conn = *hooks
        .txs
        .lock()
        .unwrap()
        .keys()
        .next()
        .expect("a connected character");
    let tx = hooks.tx_of(conn).expect("its queue");
    let mark = term.seen.len();
    tx.send(Arc::new(cycle)).await.expect("queue open");
    tx.send(Arc::new(cored)).await.expect("queue open");
    term.expect_after(mark, &cycle_text).await;
    term.expect_after(mark, &cored_text).await;
    let seen = strip_ansi(&term.seen[mark..]);
    for line in [&cycle_text, &cored_text] {
        assert!(seen.contains(line.as_str()), "{line:?} reached the client");
    }
    drop(tx);
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// **Doc 21 cut G.11**: a player in game opens a second channel on the same
/// connection, asks for `sftp`, and reads the asset pack's manifest — the
/// bytes the gateway ships, its pack version the one the TUI announces. A
/// connection still at the welcome screen is refused the second channel, and
/// a third channel (or a second `sftp`) is refused too.
#[tokio::test]
async fn the_asset_pack_is_served_over_sftp_to_a_player_in_game() {
    use tokio::io::AsyncReadExt;

    // At the welcome screen: no second channel.
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("sftp-early", Arc::clone(&hooks)).await;
    let config = Arc::new(russh::client::Config::default());
    let mut early = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        early
            .authenticate_none("play")
            .await
            .expect("auth-none")
            .success()
    );
    let mut welcome = Term {
        channel: open_shell_on(&early).await,
        seen: String::new(),
    };
    welcome.expect("Welcome to rustmush!").await;
    assert!(
        early.channel_open_session().await.is_err(),
        "no second channel before the game"
    );
    let _ = early
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;

    // In game: the pack.
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("sftp", &hooks).await;
    let channel = handle
        .channel_open_session()
        .await
        .expect("a second channel");
    channel
        .request_subsystem(true, "sftp")
        .await
        .expect("the sftp subsystem");
    let sftp = russh_sftp::client::SftpSession::new(channel.into_stream())
        .await
        .expect("an sftp session");
    let mut manifest = Vec::new();
    sftp.open("/assets/manifest.json")
        .await
        .expect("open the manifest")
        .read_to_end(&mut manifest)
        .await
        .expect("read it");
    let pack = mush_net_ssh::assets::AssetPack::shipped().expect("the shipped pack");
    assert_eq!(Some(manifest.as_slice()), pack.file("manifest.json"));
    let doc: serde_json::Value = serde_json::from_slice(&manifest).expect("json");
    assert_eq!(doc["pack_version"].as_str(), Some(pack.pack_version()));
    assert!(
        sftp.open_with_flags(
            "/assets/manifest.json",
            russh_sftp::protocol::OpenFlags::WRITE
        )
        .await
        .is_err(),
        "read-only"
    );
    // One pack channel a connection.
    assert!(
        handle.channel_open_session().await.is_err(),
        "no third channel"
    );
    // The game's own channel still answers.
    term.send_line("say still here").await;
    term.expect("Nick says, \"still here\"").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// Exercise the RFC PTY mode through a real SSH handshake, including async redraw.
#[tokio::test]
async fn pty_echo_zero_keeps_input_private_while_delivering_commands() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "echo",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Echo".into(),
        }],
    );
    let addr = start_server("echo-zero", Arc::clone(&hooks)).await;
    let mut handle =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .unwrap();
    assert!(
        handle
            .authenticate_password("echo", "pw123")
            .await
            .unwrap()
            .success()
    );
    let channel = handle.channel_open_session().await.unwrap();
    channel
        .request_pty(true, "xterm", 80, 24, 0, 0, &[(russh::Pty::ECHO, 0)])
        .await
        .unwrap();
    channel.request_shell(true).await.unwrap();
    let mut term = Term {
        channel,
        seen: String::new(),
    };
    term.expect("Welcome, echo!").await;
    let mark = term.seen.len();
    term.send_line("say echo-zero-token").await;
    term.expect_after(mark, "Nick says, \"echo-zero-token\"")
        .await;
    assert!(!strip_ansi(&term.seen[mark..]).contains("say echo-zero-token"));
    let conn = hooks.connected_chars.lock().unwrap()[0].0;
    term.send_bytes(b"private-draft").await;
    hooks
        .tx_of(conn)
        .unwrap()
        .send(Arc::new(OutputEvent::Sys(RichText::plain(
            "asynchronous notice",
        ))))
        .await
        .unwrap();
    term.expect("asynchronous notice").await;
    assert!(!strip_ansi(&term.seen[mark..]).contains("private-draft"));
    // Submit the hidden draft, then observe a later reply as an ordering fence.
    term.send_bytes(b"\r").await;
    term.send_line("say done-token").await;
    term.expect("done-token").await;
    assert!(
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .any(|(_, line)| line == "private-draft")
    );
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

#[tokio::test]
async fn local_reply_markers_surround_history_and_mode_changes() {
    let hooks = Arc::new(MockHooks::default());
    let (_handle, mut term) = play_session("local-frames", &hooks).await;
    *hooks.brackets.lock().unwrap() = mush_proto::OutputBrackets {
        prefix: Some("__BEGIN__".into()),
        suffix: Some("__END__".into()),
    };
    for (command, body) in [
        ("@history 2", "second words"),
        ("@pixel/encoder", "Picture encoder"),
        ("@sounds off", "Sounds are off"),
    ] {
        let mark = term.seen.len();
        term.send_line(command).await;
        term.expect_after(mark, "__END__").await;
        let reply = &term.seen[mark..];
        assert!(
            reply.find("__BEGIN__").unwrap() < reply.find(body).unwrap(),
            "{reply}"
        );
        assert!(
            reply.find(body).unwrap() < reply.find("__END__").unwrap(),
            "{reply}"
        );
    }
    let mark = term.seen.len();
    term.send_line("@tui").await;
    term.expect_after(mark, "__END__").await;
    let reply = &term.seen[mark..];
    assert!(
        reply.find("__BEGIN__").unwrap() < reply.find("\u{1b}[?1049h").unwrap(),
        "{reply}"
    );
    assert!(
        reply.find("\u{1b}[?1049h").unwrap() < reply.find("__END__").unwrap(),
        "{reply}"
    );
    term.send_bytes(b"\r").await;
    let mark = term.seen.len();
    term.send_line("@notui").await;
    term.expect_after(mark, "__END__").await;
    let reply = &term.seen[mark..];
    assert!(
        reply.find("__BEGIN__").unwrap() < reply.find("\u{1b}[?1049l").unwrap(),
        "{reply}"
    );
    assert!(
        reply.find("\u{1b}[?1049l").unwrap() < reply.find("__END__").unwrap(),
        "{reply}"
    );
}

#[tokio::test]
async fn tui_coalescing_preserves_wire_reply_boundaries() {
    let hooks = Arc::new(MockHooks::default());
    let (_handle, mut term) = play_session("tui-wire-frames", &hooks).await;
    term.send_line("@tui").await;
    term.expect("Alice").await; // Term.expect strips ANSI; inspect raw bytes separately.
    assert!(term.seen.contains("\u{1b}[?1049h"));
    let tx = hooks.txs.lock().unwrap().values().next().unwrap().clone();
    let mark = term.seen.len();
    for (tag, text) in [
        ("system", "before-boundary"),
        (mush_proto::OUTPUT_PREFIX_TAG, "__BEGIN__"),
        ("system", "reply-body"),
        (mush_proto::OUTPUT_SUFFIX_TAG, "__END__"),
    ] {
        tx.send(Arc::new(OutputEvent::Sys(RichText::tag(tag, text))))
            .await
            .unwrap();
    }
    term.expect_after(mark, "__END__").await;
    let reply = &term.seen[mark..];
    assert!(
        reply.find("__BEGIN__").unwrap() < reply.find("reply-body").unwrap(),
        "{reply}"
    );
    assert!(
        reply.find("reply-body").unwrap() < reply.find("__END__").unwrap(),
        "{reply}"
    );
    assert_eq!(reply.matches("__BEGIN__").count(), 1);
    assert_eq!(reply.matches("__END__").count(), 1);
}

#[tokio::test]
async fn delayed_command_progress_flushes_before_completion_and_queued_local_reply() {
    let hooks = Arc::new(MockHooks::default());
    let (_handle, mut term) = play_session("delayed-reply", &hooks).await;
    let mark = term.seen.len();
    term.send_bytes(b"hold-reply\r@sounds off\rsay after-completion\r")
        .await;
    // The test releases the command only AFTER its progress reached the client.
    // Awaiting the hook inside russh's data callback deadlocks this handshake.
    term.expect_after(mark, "reply-progress").await;
    assert!(!strip_ansi(&term.seen[mark..]).contains("Sounds are off"));
    assert_eq!(
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .filter(|(_, line)| line == "say after-completion")
            .count(),
        0
    );
    hooks.delayed_line_release.notify_one();
    term.expect_after(mark, "Sounds are off").await;
    term.expect_after(mark, "Nick says").await;
    let text = strip_ansi(&term.seen[mark..]);
    assert!(text.find("reply-complete").unwrap() < text.find("Sounds are off").unwrap());
    assert!(text.find("Sounds are off").unwrap() < text.find("Nick says").unwrap());
}

// ---- doc 29a §9: the accept-time gates ----------------------------------

/// The deadline the gate tests run at: a second, so a test takes seconds,
/// not the production thirty.
const GATE_DEADLINE: Duration = Duration::from_secs(1);

/// A client that completed the key exchange and never authenticates is
/// disconnected at the deadline — politely, so a cooperative client sees
/// its handle close at once, well before the cut — and its slot is
/// released then.
#[tokio::test]
async fn a_connection_that_never_authenticates_is_cut_at_the_deadline() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server_with("auth-deadline", Arc::clone(&hooks), GATE_DEADLINE).await;

    let started = tokio::time::Instant::now();
    let config = Arc::new(russh::client::Config::default());
    let handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert_eq!(hooks.admitted.load(Ordering::Relaxed), 1);
    assert!(!handle.is_closed(), "open until the deadline");

    // Closed by the disconnect at the deadline, not by the cut five seconds
    // later: the bound is well inside the grace.
    wait_until("the disconnect at the deadline", GATE_DEADLINE * 4, || {
        handle.is_closed()
    })
    .await;
    assert!(
        started.elapsed() >= GATE_DEADLINE,
        "cut before its deadline, after {:?}",
        started.elapsed()
    );
    wait_until("the slot's release", GATE_DEADLINE * 4, || {
        hooks.releases() == [Admission::Admit]
    })
    .await;
}

/// A client that connects and never sends its version line never reaches
/// the session task: `run_stream` itself runs under the deadline, and
/// dropping it drops the stream and the handler — the slot is released and
/// the client sees the connection end.
#[tokio::test]
async fn a_client_silent_before_its_version_line_is_cut() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server_with("silent-version", Arc::clone(&hooks), GATE_DEADLINE).await;

    let started = tokio::time::Instant::now();
    let mut stream = tokio::net::TcpStream::connect(addr).await.expect("connect");
    let _seen = read_to_end_or_reset(&mut stream, GATE_DEADLINE * 4).await;
    assert!(
        started.elapsed() >= GATE_DEADLINE,
        "cut before its deadline, after {:?}",
        started.elapsed()
    );
    wait_until("the slot's release", GATE_DEADLINE * 4, || {
        hooks.releases() == [Admission::Admit]
    })
    .await;
}

/// The half-open hole the doorway reviews found (doc 29a §8 F-1, F-3), on
/// this port: a client that sent its version line and then stalls in the
/// key exchange never has the server's disconnect processed — russh takes
/// no message from its handle while a key exchange is active — so the
/// disconnect at the deadline frees nothing. The cut, a grace later, does.
#[tokio::test]
async fn a_client_stalled_in_the_key_exchange_is_released_by_the_cut() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server_with("stalled-kex", Arc::clone(&hooks), GATE_DEADLINE).await;

    let started = tokio::time::Instant::now();
    let mut stream = tokio::net::TcpStream::connect(addr).await.expect("connect");
    stream
        .write_all(b"SSH-2.0-stall\r\n")
        .await
        .expect("version line");

    // Past the deadline: the disconnect has been sent, and the slot is
    // still held, because a client stalled here never processes it.
    DeadlineMark::begin("stalled-kex-mark", GATE_DEADLINE)
        .await
        .passed()
        .await;
    assert!(
        hooks.releases().is_empty(),
        "the disconnect alone must not be what frees the slot"
    );

    let grace = mush_net_ssh::DISCONNECT_GRACE;
    let seen = read_to_end_or_reset(&mut stream, STEP_TIMEOUT).await;
    assert!(
        seen.starts_with(b"SSH-2.0-"),
        "the server's version line was exchanged: {seen:?}"
    );
    assert!(
        started.elapsed() >= GATE_DEADLINE + grace,
        "cut before the grace ran out, after {:?}",
        started.elapsed()
    );
    wait_until("the release by the cut", STEP_TIMEOUT, || {
        hooks.releases() == [Admission::Admit]
    })
    .await;
}

/// Authentication meets the first deadline and starts the second: a client
/// that authenticates and never opens a session channel is disconnected a
/// deadline after it authenticated, and its slot released.
#[tokio::test]
async fn an_authenticated_connection_that_opens_no_channel_is_cut() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server_with("no-channel", Arc::clone(&hooks), GATE_DEADLINE).await;

    let started = tokio::time::Instant::now();
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    // Nothing else goes between the two: this must be done inside the first deadline.
    let auth = handle.authenticate_none("play").await.expect("auth-none");
    assert!(auth.success(), "play is accepted with no auth");

    wait_until(
        "the disconnect at the second deadline",
        GATE_DEADLINE * 4,
        || handle.is_closed(),
    )
    .await;
    assert!(
        started.elapsed() >= GATE_DEADLINE * 2,
        "an authenticated connection must outlive the first deadline: cut after {:?}",
        started.elapsed()
    );
    wait_until("the slot's release", GATE_DEADLINE * 4, || {
        hooks.releases() == [Admission::Admit]
    })
    .await;
}

/// Over the address's cap (doc 29a §7 "Splice and DoS"): the connection is
/// told why in the one place an SSH client shows before giving up, every
/// method is refused, and one that never tries a method is gone within
/// five seconds of accept — on its own clock, whatever `auth_deadline` is.
/// Either way the over-cap slot it held is given back.
#[tokio::test]
async fn an_over_cap_connection_is_told_refused_and_cut_within_five_seconds() {
    let hooks = Arc::new(MockHooks::default());
    hooks.admit_with(Admission::OverCap);
    // The production deadline: the over-cap clock must not depend on it.
    let addr = start_server("over-cap", Arc::clone(&hooks)).await;

    // One that tries: told, refused, shed.
    let banners = BannerRecorder::default();
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(Arc::clone(&config), addr, banners.clone())
        .await
        .expect("connect");
    let auth = handle.authenticate_none("play").await;
    assert!(
        !matches!(auth, Ok(russh::client::AuthResult::Success)),
        "an over-cap connection must not be admitted: {auth:?}"
    );
    assert_eq!(
        banners.text(),
        "Too many connections from your address; try again later.\r\n"
    );
    wait_until("the shed connection's release", STEP_TIMEOUT, || {
        hooks.releases() == [Admission::OverCap]
    })
    .await;

    // One that never tries a method: cut within five seconds of accept (a
    // second's slack for the box), and released.
    let started = tokio::time::Instant::now();
    let idle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    wait_until("the over-cap cut", Duration::from_secs(6), || {
        idle.is_closed()
    })
    .await;
    assert!(
        started.elapsed() >= Duration::from_secs(3),
        "an over-cap connection gets three seconds to try a method, got {:?}",
        started.elapsed()
    );
    wait_until("the idle connection's release", STEP_TIMEOUT, || {
        hooks.releases() == [Admission::OverCap, Admission::OverCap]
    })
    .await;
    assert_eq!(hooks.admitted.load(Ordering::Relaxed), 2);
}

/// A connection the gate drops pays for no key exchange: it is closed with
/// no byte sent — not even the version line — and, holding nothing, is
/// never released.
#[tokio::test]
async fn a_dropped_connection_gets_no_handshake() {
    let hooks = Arc::new(MockHooks::default());
    hooks.admit_with(Admission::Drop);
    let addr = start_server("dropped", Arc::clone(&hooks)).await;

    let mut stream = tokio::net::TcpStream::connect(addr).await.expect("connect");
    let seen = read_to_end_or_reset(&mut stream, STEP_TIMEOUT).await;
    assert!(
        seen.is_empty(),
        "a dropped connection must get no handshake: {seen:?}"
    );
    wait_until("the gate's answer", STEP_TIMEOUT, || {
        hooks.admitted.load(Ordering::Relaxed) == 1
    })
    .await;
    assert!(
        hooks.releases().is_empty(),
        "nothing was held, so nothing is released: {:?}",
        hooks.releases()
    );
}

/// The one thing the deadlines must never do: touch a connection that is
/// in the game. With both deadlines and the grace long gone, the player is
/// still there and still heard.
#[tokio::test]
async fn an_in_game_connection_outlives_every_deadline() {
    let deadline = Duration::from_millis(500);
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server_with("in-game", Arc::clone(&hooks), deadline).await;

    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    let auth = handle.authenticate_none("play").await.expect("auth-none");
    assert!(auth.success());
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("connect <account> <password>").await;
    term.send_line("create nick s3cretpw").await;
    term.expect("Welcome, nick!").await;

    // Both deadlines, and the grace that would have followed them, are past:
    // the mark began after both started and is released only at its cut.
    DeadlineMark::begin_stalled("in-game-mark", deadline)
        .await
        .passed()
        .await;
    assert!(
        !handle.is_closed(),
        "an in-game connection is never put on a clock"
    );
    term.send_line("say hi").await;
    term.expect("Nick says, \"hi\"").await;
    assert!(
        hooks.releases().is_empty(),
        "an in-game connection keeps its slot: {:?}",
        hooks.releases()
    );

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// HIGH-8: a pre-auth packet containing hundreds of `^D` bytes closes cleanly
/// once (stopping after the confirming second `^D`) rather than spawning a
/// timer task and farewell per byte.
#[tokio::test]
async fn preauth_ctrl_d_burst_closes_once_and_stops_processing() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("ctrl-d-burst", Arc::clone(&hooks)).await;
    let config = Arc::new(russh::client::Config::default());
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_none("play")
            .await
            .expect("auth-none")
            .success()
    );
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("connect <account> <password>").await;

    let burst = vec![0x04u8; 512];
    term.channel.data(&burst[..]).await.expect("send ^D burst");
    term.expect("Goodbye.").await;

    // Drain until channel closes cleanly.
    let deadline = tokio::time::Instant::now() + STEP_TIMEOUT;
    loop {
        match tokio::time::timeout_at(deadline, term.channel.wait()).await {
            Ok(Some(ChannelMsg::Data { data })) => {
                term.seen.push_str(&String::from_utf8_lossy(&data));
            }
            Ok(Some(ChannelMsg::Close)) | Ok(None) => break,
            Ok(Some(_)) => {}
            Err(_) => panic!("timed out waiting for channel close after ^D burst"),
        }
    }
    let clean = strip_ansi(&term.seen);
    assert_eq!(
        clean.matches("Goodbye.").count(),
        1,
        "expected exactly one farewell, got: {clean:?}"
    );
    assert_eq!(
        clean.matches("Really disconnect?").count(),
        1,
        "expected exactly one confirmation prompt, got: {clean:?}"
    );
}

/// HIGH-8: `charselect_line` and `begin_quit_confirm` share the pre-auth flood
/// bucket with `welcome_line`.
#[tokio::test]
async fn charselect_and_quit_confirm_are_flood_throttled() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "duo",
        "pw123",
        vec![
            CharSummary {
                key: 7,
                name: "Zoe".to_owned(),
            },
            CharSummary {
                key: 8,
                name: "Max".to_owned(),
            },
        ],
    );
    let addr = start_server("preauth-flood", Arc::clone(&hooks)).await;
    let config = Arc::new(russh::client::Config::default());

    // 1. Char-select flood triggers throttle.
    let mut handle = russh::client::connect(Arc::clone(&config), addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_password("duo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("Characters on duo:").await;
    let spam = "bogus\r".repeat(10);
    term.channel.data(spam.as_bytes()).await.expect("send spam");
    term.expect("You're doing that too fast.").await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;

    // 2. Repeated `^D` + cancel on welcome triggers throttle.
    let mut handle2 = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle2
            .authenticate_none("play")
            .await
            .expect("auth-none")
            .success()
    );
    let mut term2 = Term {
        channel: open_shell_on(&handle2).await,
        seen: String::new(),
    };
    term2.expect("connect <account> <password>").await;
    let quit_spam = "\x04n\r".repeat(8);
    term2
        .channel
        .data(quit_spam.as_bytes())
        .await
        .expect("send ^D cancel spam");
    term2.expect("You're doing that too fast.").await;
    let _ = handle2
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// CRIT-2: oversized SSH PTY dimensions are clamped to `MAX_WIDTH × MAX_HEIGHT`
/// at `pty_request` and `window_change_request`, while `0 × 0` still resolves to
/// `DEFAULT_WIDTH × DEFAULT_HEIGHT`.
#[tokio::test]
async fn pty_and_window_change_clamp_oversized_dims_and_preserve_zero_default() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "solo",
        "pw123",
        vec![CharSummary {
            key: 1,
            name: "Ada".to_owned(),
        }],
    );
    let addr = start_server("pty-clamp", Arc::clone(&hooks)).await;
    let config = Arc::new(russh::client::Config::default());

    // Oversized PTY -> clamped to 400×200; oversized resize -> stays 400×200;
    // zero resize -> defaults to 80×24.
    let mut handle = russh::client::connect(config, addr, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_password("solo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let ch = handle.channel_open_session().await.expect("open");
    ch.request_pty(false, "xterm-256color", 65_535, 65_535, 65_535, 1, &[])
        .await
        .expect("pty");
    ch.request_shell(false).await.expect("shell");
    let mut term = Term {
        channel: ch,
        seen: String::new(),
    };
    term.expect("Welcome, solo!").await;
    assert_eq!(
        hooks
            .caps_history
            .lock()
            .unwrap()
            .first()
            .map(|c| (c.width, c.height)),
        Some((mush_net_ssh::MAX_WIDTH, mush_net_ssh::MAX_HEIGHT))
    );

    term.channel
        .window_change(99_999, 99_999, 1, 99_999)
        .await
        .expect("window_change oversized");
    wait_until("oversized resize recorded", STEP_TIMEOUT, || {
        hooks.caps_history.lock().unwrap().len() >= 2
    })
    .await;
    assert_eq!(
        hooks
            .caps_history
            .lock()
            .unwrap()
            .get(1)
            .map(|c| (c.width, c.height)),
        Some((mush_net_ssh::MAX_WIDTH, mush_net_ssh::MAX_HEIGHT))
    );

    term.channel
        .window_change(0, 0, 0, 0)
        .await
        .expect("window_change zero");
    wait_until("zero resize recorded", STEP_TIMEOUT, || {
        hooks.caps_history.lock().unwrap().len() >= 3
    })
    .await;
    assert_eq!(
        hooks
            .caps_history
            .lock()
            .unwrap()
            .get(2)
            .map(|c| (c.width, c.height)),
        Some((mush_net_ssh::DEFAULT_WIDTH, mush_net_ssh::DEFAULT_HEIGHT))
    );

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// HIGH-6a: sending data on the secondary channel BEFORE `subsystem_request("sftp")`
/// must close the secondary channel without blocking `russh::Session::run`, keep the
/// primary game channel responsive, and release the connection slot on disconnect.
#[tokio::test]
async fn sftp_channel_data_before_subsystem_closes_without_deadlocking_session() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("sftp-pre-subsys", &hooks).await;
    let mut secondary = handle
        .channel_open_session()
        .await
        .expect("secondary channel");

    // Flood well past russh's 100-message internal Channel<Msg> capacity without
    // ever sending `request_subsystem("sftp")`.
    let chunk = vec![b'X'; 2048];
    for _ in 0..250 {
        if secondary.data(chunk.as_slice()).await.is_err() {
            break;
        }
    }

    // Secondary channel must be closed by the server.
    within("the secondary channel's close", async {
        loop {
            match secondary.wait().await {
                None | Some(ChannelMsg::Close) => break,
                Some(_) => {}
            }
        }
    })
    .await;

    // Primary game channel remains responsive and releases slot cleanly.
    term.send_line("say still alive").await;
    term.expect("Nick says, \"still alive\"").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
    wait_until("slot released", STEP_TIMEOUT, || {
        hooks.releases() == [Admission::Admit]
    })
    .await;
}

/// Stream wrapper that pauses ONLY `poll_read` while keeping `poll_write`
/// open, reproducing a hostile SSH peer that keeps sending `CHANNEL_DATA`
/// without draining server output or sending `SSH_MSG_CHANNEL_WINDOW_ADJUST`.
struct PauseReadStream {
    inner: tokio::net::TcpStream,
    pause: Arc<AtomicBool>,
    waker: Arc<Mutex<Option<std::task::Waker>>>,
}

#[derive(Clone)]
struct PauseControl {
    pause: Arc<AtomicBool>,
    waker: Arc<Mutex<Option<std::task::Waker>>>,
}

impl PauseControl {
    fn new(inner: tokio::net::TcpStream) -> (PauseReadStream, Self) {
        let pause = Arc::new(AtomicBool::new(false));
        let waker = Arc::new(Mutex::new(None));
        (
            PauseReadStream {
                inner,
                pause: Arc::clone(&pause),
                waker: Arc::clone(&waker),
            },
            Self { pause, waker },
        )
    }

    fn pause_reads(&self) {
        self.pause.store(true, Ordering::SeqCst);
    }

    fn resume_reads(&self) {
        self.pause.store(false, Ordering::SeqCst);
        if let Some(w) = self.waker.lock().unwrap().take() {
            w.wake();
        }
    }
}

impl tokio::io::AsyncRead for PauseReadStream {
    fn poll_read(
        mut self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
        buf: &mut tokio::io::ReadBuf<'_>,
    ) -> std::task::Poll<std::io::Result<()>> {
        if self.pause.load(Ordering::SeqCst) {
            *self.waker.lock().unwrap() = Some(cx.waker().clone());
            if self.pause.load(Ordering::SeqCst) {
                return std::task::Poll::Pending;
            }
        }
        std::pin::Pin::new(&mut self.inner).poll_read(cx, buf)
    }
}

impl tokio::io::AsyncWrite for PauseReadStream {
    fn poll_write(
        mut self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
        buf: &[u8],
    ) -> std::task::Poll<std::io::Result<usize>> {
        std::pin::Pin::new(&mut self.inner).poll_write(cx, buf)
    }

    fn poll_flush(
        mut self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
    ) -> std::task::Poll<std::io::Result<()>> {
        std::pin::Pin::new(&mut self.inner).poll_flush(cx)
    }

    fn poll_shutdown(
        mut self: std::pin::Pin<&mut Self>,
        cx: &mut std::task::Context<'_>,
    ) -> std::task::Poll<std::io::Result<()>> {
        std::pin::Pin::new(&mut self.inner).poll_shutdown(cx)
    }
}

fn sftp_frame(pkt_type: u8, payload: &[u8]) -> Vec<u8> {
    let mut out = Vec::with_capacity(5 + payload.len());
    out.extend_from_slice(&u32::try_from(1 + payload.len()).unwrap().to_be_bytes());
    out.push(pkt_type);
    out.extend_from_slice(payload);
    out
}

fn sftp_string(buf: &mut Vec<u8>, s: &[u8]) {
    buf.extend_from_slice(&u32::try_from(s.len()).unwrap().to_be_bytes());
    buf.extend_from_slice(s);
}

/// HIGH-6b: client opens a real SFTP file handle, freezes reading (so its SSH
/// window fills on the first 64 KiB read reply and stalls `russh_sftp` writes),
/// and floods > `SFTP_MAX_CHUNKS` read requests. The server must close the SFTP
/// channel cleanly without deadlocking `russh::Session::run`, keep the primary
/// game channel responsive, and release its admission slot on disconnect.
#[tokio::test]
async fn sftp_channel_inbound_flood_closes_cleanly_without_deadlocking_session() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "solo",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Solo".into(),
        }],
    );
    let addr = start_server("sftp-flood", Arc::clone(&hooks)).await;
    let tcp = tokio::net::TcpStream::connect(addr).await.expect("tcp");
    let (stream, ctl) = PauseControl::new(tcp);
    let cfg = russh::client::Config {
        window_size: 2048,
        maximum_packet_size: 1024,
        ..Default::default()
    };
    let mut handle = russh::client::connect_stream(Arc::new(cfg), stream, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_password("solo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("Welcome, solo!").await;

    // Open secondary channel and start SFTP.
    let mut sftp_ch = handle
        .channel_open_session()
        .await
        .expect("secondary channel");
    sftp_ch
        .request_subsystem(true, "sftp")
        .await
        .expect("sftp subsystem");

    // SSH_FXP_INIT (type 1, version 3)
    sftp_ch
        .data(sftp_frame(1, &3u32.to_be_bytes()).as_slice())
        .await
        .expect("init");
    let _ = within("the SFTP version reply", sftp_ch.wait()).await;

    // SSH_FXP_OPEN (type 3, id=1, "/assets/sounds/kill.wav", flags=READ(1), attrs=0)
    let mut open_payload = Vec::new();
    open_payload.extend_from_slice(&1u32.to_be_bytes());
    sftp_string(&mut open_payload, b"/assets/sounds/kill.wav");
    open_payload.extend_from_slice(&1u32.to_be_bytes()); // FXF_READ
    open_payload.extend_from_slice(&0u32.to_be_bytes()); // empty attrs
    sftp_ch
        .data(sftp_frame(3, &open_payload).as_slice())
        .await
        .expect("open");
    // Read SSH_FXP_HANDLE reply to extract handle bytes ("h1").
    let handle_bytes = within("the SFTP handle reply", async {
        loop {
            if let Some(ChannelMsg::Data { data }) = sftp_ch.wait().await
                && data.len() >= 13
                && data[4] == 102
            {
                let hlen = u32::from_be_bytes([data[9], data[10], data[11], data[12]]) as usize;
                return data[13..13 + hlen].to_vec();
            }
        }
    })
    .await;

    // Now freeze client reads so the 2 KiB SSH window fills on the first 64 KiB
    // SFTP read reply, and flood 90 SFTP_READ requests to overflow SftpInbound.
    ctl.pause_reads();
    for id in 2u32..92 {
        let mut read_payload = Vec::new();
        read_payload.extend_from_slice(&id.to_be_bytes());
        sftp_string(&mut read_payload, &handle_bytes);
        read_payload.extend_from_slice(&0u64.to_be_bytes()); // offset 0
        read_payload.extend_from_slice(&(64u32 * 1024).to_be_bytes()); // 64 KiB
        if sftp_ch
            .data(sftp_frame(5, &read_payload).as_slice())
            .await
            .is_err()
        {
            break;
        }
    }

    // The mark (doc 51 §3.3): a line on the game channel, sent after the
    // flood. The session loop takes one connection's packets in order, and
    // the flood's are pushed (and the overflow closes `sftp_ch`) in their own
    // handlers, so once the line has reached the game the overflow is done.
    // Then resume client reads to observe the close and verify the main game
    // channel is completely unblocked.
    term.send_line("say flood-mark").await;
    wait_until("the line sent after the flood", STEP_TIMEOUT, || {
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .any(|(_, line)| line == "say flood-mark")
    })
    .await;
    ctl.resume_reads();

    within(
        "the flooded sftp channel's close (a deadlocked session never closes it)",
        async {
            loop {
                match sftp_ch.wait().await {
                    None | Some(ChannelMsg::Close) => break,
                    Some(_) => {}
                }
            }
        },
    )
    .await;

    // Primary channel still responds and disconnects cleanly.
    term.send_line("say after flood").await;
    term.expect("Nick says, \"after flood\"").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
    wait_until("slot released", STEP_TIMEOUT, || {
        hooks.releases() == [Admission::Admit]
    })
    .await;
}

/// HIGH-7: authenticated in-game line mode must enforce `has_pending_data` +
/// `PENDING_STRIKES` disconnect so a peer that stops adjusting its SSH window
/// cannot grow `pending_data` without bound via echoed keystrokes.
#[tokio::test]
async fn in_game_line_mode_enforces_pending_data_disconnect() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "solo",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Solo".into(),
        }],
    );
    let addr = start_server("high7-pending", Arc::clone(&hooks)).await;
    let tcp = tokio::net::TcpStream::connect(addr).await.expect("tcp");
    let (stream, ctl) = PauseControl::new(tcp);
    let cfg = russh::client::Config {
        window_size: 512,
        maximum_packet_size: 512,
        ..Default::default()
    };
    let mut handle = russh::client::connect_stream(Arc::new(cfg), stream, AcceptAll)
        .await
        .expect("connect");
    assert!(
        handle
            .authenticate_password("solo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("Welcome, solo!").await;

    // Freeze client reads so no `SSH_MSG_CHANNEL_WINDOW_ADJUST` is ever sent,
    // then flood echoed keystrokes in authenticated in-game line mode.
    ctl.pause_reads();
    let payload = vec![b'a'; 128];
    for _ in 0..32 {
        // No pace between writes: the server counts a strike for each packet
        // that finds its window still owed, not for time.
        if term.channel.data(payload.as_slice()).await.is_err() {
            break;
        }
    }

    // Server must have triggered PENDING_STRIKES disconnect and released slot.
    wait_until(
        "in-game pending_data disconnect releases slot",
        STEP_TIMEOUT,
        || hooks.releases() == [Admission::Admit],
    )
    .await;
    ctl.resume_reads();
    drop(handle);
}

/// HIGH-9: data sent before `shell_request` is ignored, a duplicate
/// `shell_request` or `exec_request` on an active shell is refused, and a
/// connection can attach at most once on its `ConnId`.
#[tokio::test]
async fn pre_shell_data_is_ignored_and_duplicate_shell_or_exec_cannot_double_connect() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "solo",
        "pw123",
        vec![CharSummary {
            key: 7,
            name: "Solo".into(),
        }],
    );
    let addr = start_server("high9-shell-state", Arc::clone(&hooks)).await;
    let mut handle =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .expect("connect");
    assert!(
        handle
            .authenticate_password("solo", "pw123")
            .await
            .expect("auth")
            .success()
    );
    let ch = handle.channel_open_session().await.expect("open");
    ch.request_pty(false, "xterm-256color", 80, 24, 0, 0, &[])
        .await
        .expect("pty");

    // Send welcome-style connect data BEFORE `request_shell`: must be ignored.
    ch.data(b"connect solo pw123\r\n".as_slice())
        .await
        .expect("pre-shell data");
    // The server answers a request sent after the data, so it has handled the
    // data: the absence is asserted between the two.
    round_trip(&handle).await;
    assert!(
        hooks.connected_chars.lock().unwrap().is_empty(),
        "pre-shell data must not trigger connect_character"
    );

    // First shell_request succeeds and connects once.
    ch.request_shell(true).await.expect("first shell");
    let mut term = Term {
        channel: ch,
        seen: String::new(),
    };
    term.expect("Welcome, solo!").await;
    assert_eq!(hooks.connected_chars.lock().unwrap().len(), 1);

    // Second shell_request and exec_request on the already-connected channel
    // must be rejected without attaching a second time or breaking the shell.
    let _ = term.channel.request_shell(true).await;
    let _ = term.channel.exec(true, b"mind pull".to_vec()).await;
    round_trip(&handle).await;
    assert_eq!(
        hooks.connected_chars.lock().unwrap().len(),
        1,
        "duplicate shell/exec must not double-connect"
    );

    // Active shell still works and clean QUIT triggers disconnected once.
    term.send_line("say still connected").await;
    term.expect("Nick says, \"still connected\"").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    wait_until("disconnect hook fires once", STEP_TIMEOUT, || {
        hooks.disconnects.lock().unwrap().len() == 1
    })
    .await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// SSH-M3: TUI queries/invokes/responds are offloaded onto the bounded worker
/// without blocking `russh::Session::run`, and burst ops per packet are capped.
#[tokio::test]
async fn tui_data_offloads_queries_without_blocking_and_caps_burst_per_packet() {
    let hooks = Arc::new(MockHooks::default());
    let (handle, mut term) = play_session("sshm3-tui-burst", &hooks).await;
    term.send_line("@tui").await;
    // Wait until TUI has entered and issued its initial WHO query.
    wait_until("tui entered", STEP_TIMEOUT, || {
        !hooks.queries.lock().unwrap().is_empty()
    })
    .await;

    // Switch to screen 3 (mail) so `r` triggers a `mail.list` query.
    term.channel.data(b"3".as_slice()).await.expect("screen 3");
    wait_until("mail screen queried", STEP_TIMEOUT, || {
        hooks
            .queries
            .lock()
            .unwrap()
            .iter()
            .any(|(_, name, _)| name == "mail.list")
    })
    .await;

    // Stall query hooks and fire a single burst packet of 40 `r` refreshes:
    // (1) `Session::run` must NOT block (window_change still succeeds), and
    // (2) at most `MAX_TUI_BURST_OPS` (16) queries are enqueued from one packet.
    let before_mail = hooks
        .queries
        .lock()
        .unwrap()
        .iter()
        .filter(|(_, name, _)| name == "mail.list")
        .count();
    hooks.hold_queries.store(true, Ordering::SeqCst);
    let burst = vec![b'r'; 40];
    term.channel
        .data(burst.as_slice())
        .await
        .expect("send burst");
    within(
        "window_change while the query hook is held (a stalled session never answers)",
        term.channel.window_change(100, 30, 0, 0),
    )
    .await
    .expect("window_change ok");
    wait_until(
        "window_change processed while query held",
        STEP_TIMEOUT,
        || {
            hooks
                .caps_history
                .lock()
                .unwrap()
                .iter()
                .any(|c| c.width == 100 && c.height == 30)
        },
    )
    .await;

    // Release held queries and verify per-packet burst cap <= 16.
    hooks.hold_queries.store(false, Ordering::SeqCst);
    hooks.delayed_query_release.notify_waiters();
    // The mark (doc 51 §3.3): the connection's one command worker takes its
    // queue in order, so a line typed after the burst reaches the game only
    // once every query the burst queued has run. Screen 1 is where Enter
    // opens the input box.
    term.send_bytes(b"1").await;
    term.send_bytes(b"\r").await;
    term.send_line("say drained").await;
    term.read_until("the line typed after the burst", || {
        hooks
            .lines
            .lock()
            .unwrap()
            .iter()
            .any(|(_, line)| line == "say drained")
    })
    .await;
    let after_mail = hooks
        .queries
        .lock()
        .unwrap()
        .iter()
        .filter(|(_, name, _)| name == "mail.list")
        .count();
    let delta = after_mail.saturating_sub(before_mail);
    assert!(
        (1..=16).contains(&delta),
        "single-packet TUI burst must be capped to <= 16 queries, got {delta}"
    );

    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// EXT-P2-2: Argon2id/auth-backend saturation (`AuthResult::Busy`) refuses
/// politely on BOTH SSH password auth and welcome-screen `connect` WITHOUT
/// calling `hooks.auth_failed(addr)` (so legitimate players are never IP-banned
/// during overload).
#[tokio::test]
async fn auth_busy_rejects_without_counting_auth_failure() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "alice",
        "hunter42",
        vec![CharSummary {
            key: 11,
            name: "Alice".to_owned(),
        }],
    );
    hooks.auth_busy.store(true, Ordering::SeqCst);
    let addr = start_server("ext-p2-2-busy", Arc::clone(&hooks)).await;

    // 1. SSH-level password auth rejects politely with 0 failures counted.
    let mut handle =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .expect("ssh connect");
    let res = handle
        .authenticate_password("alice", "hunter42")
        .await
        .expect("password auth");
    assert!(
        matches!(
            res,
            russh::client::AuthResult::Failure {
                ref remaining_methods,
                ..
            } if !remaining_methods.is_empty()
        ),
        "busy SSH password auth must allow retry without permanent block: {res:?}"
    );
    assert_eq!(
        hooks.auth_failures.load(Ordering::SeqCst),
        0,
        "AuthResult::Busy must never call hooks.auth_failed"
    );

    // Once saturation eases, the same connection can retry and authenticate.
    hooks.auth_busy.store(false, Ordering::SeqCst);
    let ok = handle
        .authenticate_password("alice", "hunter42")
        .await
        .expect("retry password auth");
    assert!(ok.success(), "retry after saturation must succeed: {ok:?}");
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;

    // 2. Welcome-screen `connect`: tells the player the service is busy without
    // counting an auth failure or dropping the welcome connection.
    hooks.auth_busy.store(true, Ordering::SeqCst);
    let mut welcome_handle =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .expect("ssh connect play");
    let auth = welcome_handle
        .authenticate_none("play")
        .await
        .expect("auth_none play");
    assert!(auth.success());
    let mut term = Term {
        channel: open_shell_on(&welcome_handle).await,
        seen: String::new(),
    };
    term.expect("connect <account> <password>").await;
    term.send_line("connect alice hunter42").await;
    term.expect("authentication service is busy").await;
    assert_eq!(
        hooks.auth_failures.load(Ordering::SeqCst),
        0,
        "welcome connect Busy must never call hooks.auth_failed"
    );

    // Retrying on the same welcome session once Busy clears succeeds.
    hooks.auth_busy.store(false, Ordering::SeqCst);
    term.send_line("connect alice hunter42").await;
    term.expect("Welcome, alice!").await;
    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = welcome_handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// EXT-P2-3: Pipelined multi-line packets on the welcome screen (e.g.
/// `connect alice hunter42\rsay hello\r`) must never record plaintext
/// credentials into recall history — pressing ↑ in-game recalls nothing.
#[tokio::test]
async fn pipelined_welcome_connect_leaves_empty_recall_history() {
    let hooks = Arc::new(MockHooks::default());
    hooks.seed_account(
        "alice",
        "supersecretpw",
        vec![CharSummary {
            key: 21,
            name: "Alice".to_owned(),
        }],
    );
    let addr = start_server("ext-p2-3-history", Arc::clone(&hooks)).await;

    let mut handle =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .expect("ssh connect play");
    let auth = handle
        .authenticate_none("play")
        .await
        .expect("auth_none play");
    assert!(auth.success());
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("connect <account> <password>").await;

    // Single SSH channel packet containing BOTH `connect` AND a second line.
    term.send_bytes(b"connect alice supersecretpw\rsay pipelined\r")
        .await;
    term.expect("Welcome, alice!").await;
    term.expect("Nick says, \"pipelined\"").await;

    // Now in-game: pressing Up-arrow + Enter must NOT recall or re-echo
    // `supersecretpw`, and must NOT submit the credential line to the world.
    let mark = term.seen.len();
    term.send_bytes(b"\x1b[A\r").await;
    term.send_line("say sentinel").await;
    term.expect_after(mark, "Nick says, \"sentinel\"").await;

    let echoed_after = strip_ansi(&term.seen[mark..]);
    assert!(
        !echoed_after.contains("supersecretpw"),
        "Up-arrow in-game must never recall welcome password: {echoed_after:?}"
    );
    let submitted: Vec<String> = hooks
        .lines
        .lock()
        .unwrap()
        .iter()
        .map(|(_, l)| l.clone())
        .collect();
    assert!(
        submitted.iter().all(|l| !l.contains("supersecretpw")),
        "welcome password must never be submitted in-game via recall: {submitted:?}"
    );

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}

/// EXT-P2-1: `SshHooks::create_account` receives the peer's IP address.
#[tokio::test]
async fn create_account_forwards_peer_ip_address() {
    let hooks = Arc::new(MockHooks::default());
    let addr = start_server("ext-p2-1-addr", Arc::clone(&hooks)).await;

    let mut handle =
        russh::client::connect(Arc::new(russh::client::Config::default()), addr, AcceptAll)
            .await
            .expect("ssh connect play");
    assert!(handle.authenticate_none("play").await.unwrap().success());
    let mut term = Term {
        channel: open_shell_on(&handle).await,
        seen: String::new(),
    };
    term.expect("create <account> <password>").await;
    term.send_line("create newplayer hunter42").await;
    term.expect("Account created.").await;
    term.expect("Welcome, newplayer!").await;
    assert_eq!(
        *hooks.create_addrs.lock().unwrap(),
        vec!["127.0.0.1".parse::<IpAddr>().unwrap()]
    );

    term.send_line("QUIT").await;
    term.expect_close().await;
    let _ = handle
        .disconnect(russh::Disconnect::ByApplication, "", "")
        .await;
}
