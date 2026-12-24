//! [`WebConfig`] — everything the web ingress needs from `mushd.toml`.

use std::net::{IpAddr, Ipv4Addr, SocketAddr};
use std::path::PathBuf;

use serde::{Deserialize, Serialize};

/// Native-TLS material (the optional `tls` cargo feature; prod normally
/// terminates TLS at a reverse proxy instead — see the crate docs).
#[derive(Clone, Debug, PartialEq, Eq, Serialize, Deserialize)]
pub struct TlsConfig {
    /// PEM certificate chain file.
    pub cert: PathBuf,
    /// PEM private key file.
    pub key: PathBuf,
}

/// Configuration for [`serve`](crate::serve) / [`router`](crate::router).
///
/// Every field has a serde default, so a `[web]` TOML table only needs the
/// values it wants to override.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(default)]
pub struct WebConfig {
    /// Listen address. Default `127.0.0.1:8080` (the vite dev proxy's
    /// target); bind a public address or put a reverse proxy in front for
    /// prod.
    pub listen: SocketAddr,
    /// Server software string sent in the `hello` frame.
    pub server_name: String,
    /// Reverse-proxy addresses whose `X-Forwarded-For` is trusted. When
    /// empty (default), forwarded headers are ignored entirely and the peer
    /// address is the client address.
    pub trusted_proxies: Vec<IpAddr>,
    /// Feature identifiers advertised in the `hello` frame (e.g. `"mail"`,
    /// `"channels"`); `mushd` fills these from its module registry.
    pub features: Vec<String>,
    /// Panel feed ids advertised in the `hello` frame.
    pub panels: Vec<String>,
    /// Native TLS material. `Some` requires the `tls` cargo feature;
    /// without it [`serve`](crate::serve) refuses to start.
    pub tls: Option<TlsConfig>,
    /// Auth-route rate limit: bucket capacity (requests that may burst).
    /// Setting this or [`auth_replenish_secs`](Self::auth_replenish_secs)
    /// to `0` disables the limiter (tests only — never in prod).
    pub auth_burst: u32,
    /// Auth-route rate limit: seconds to replenish one bucket element.
    pub auth_replenish_secs: u64,
    /// Bounded per-connection outbound envelope queue (backpressure; the
    /// session layer's `try_send` drops-and-flags when it is full).
    pub send_queue: usize,
    /// App-level keepalive ping interval, milliseconds.
    pub ping_interval_ms: u64,
    /// Unanswered pings tolerated before the connection is closed as dead.
    pub max_missed_pongs: u32,
    /// How long one WS send may block before the client is closed as too
    /// slow, milliseconds.
    pub send_timeout_ms: u64,
    /// Maximum inbound WS message size, bytes; oversize is a protocol
    /// error close.
    pub max_frame_bytes: usize,
    /// Global cap on simultaneous open TCP connections to the HTTP/HTTPS
    /// listener; excess sockets are dropped immediately before reading
    /// HTTP/TLS bytes.
    pub max_connections: usize,
    /// Per-client-network (`/32` IPv4 or `/64` IPv6, with `trusted_proxies`
    /// exempt on the direct-peer check) cap on simultaneous open TCP
    /// connections before acquiring the global [`max_connections`](Self::max_connections)
    /// semaphore (P2-EDGE-2). `0` disables the per-IP cap.
    pub max_connections_per_ip: usize,
    /// Aggregate cap on simultaneous open TCP connections from one IPv6 `/48`
    /// allocation across all of its `/64`s (P2-EDGE-2). `0` disables the `/48`
    /// aggregate cap.
    pub max_connections_per_v6_48: usize,
    /// Maximum time allowed to receive HTTP/1 request headers (and complete
    /// the TLS handshake when `tls` is configured), milliseconds.
    pub header_read_timeout_ms: u64,
    /// Maximum time a single response write may stall without making TCP
    /// progress before the socket is closed (P2-EDGE-2), milliseconds. `0`
    /// disables the write-progress timeout.
    pub write_timeout_ms: u64,
    /// Maximum HTTP/1.1 requests served on one keep-alive connection before
    /// closing it with `Connection: close` (P2-EDGE-2; does not apply after a
    /// WebSocket `101` upgrade). `0` disables the per-connection request cap.
    pub max_keepalive_requests: usize,
    /// Maximum wall-clock lifetime of an un-upgraded HTTP/1.1 connection
    /// before closing it (P2-EDGE-2; disarmed automatically on WebSocket `101`
    /// upgrade), milliseconds. `0` disables the age cap.
    pub max_http_conn_age_ms: u64,
    /// Maximum time allowed for non-upgrade HTTP handlers (excludes `/ws`),
    /// milliseconds. The `/api/content-studio/*` routes are held to it only while
    /// they read a request body. `0` disables the handler timeout.
    pub request_timeout_ms: u64,
    /// Whether `GET /metrics` (Prometheus text exposition) is served.
    /// Default **`false`**: the endpoint binds to this same (possibly public)
    /// listener with no auth, so it is opt-in — an operator running Prometheus
    /// sets it `true` and firewalls the path / keeps it behind the reverse
    /// proxy. It exposes only non-sensitive aggregates (never per-player data
    /// or keys). `/healthz` is always served.
    pub metrics_enabled: bool,
    /// Optional directory containing downloadable standalone 3D client archives
    /// (`.zip` plus optional `<archive>.zip.json` sidecar manifests) served by
    /// the reverse proxy (Caddy `file_server`). When set, `GET /api/client-downloads`
    /// advertises the archive matching the running instance's commit (or the most
    /// recent archive per platform if no exact commit match exists).
    pub client_downloads_dir: Option<PathBuf>,
    /// Public URL prefix under which `client_downloads_dir` is served by the
    /// reverse proxy or static file server (default `"/downloads/clients"`).
    pub client_downloads_url_base: String,
    /// Optional directory where in-game bug reports (`POST /api/bug-reports`)
    /// are persisted as `<id>.json` + optional `<id>.jpg`/`.png` files for
    /// operator or automated agent polling. Auto-defaulted to
    /// `<data_dir>/bug-reports` by `mush-gateway` and `mushd` when unset.
    pub bug_reports_dir: Option<PathBuf>,
    /// Optional secret bearer token granting operator poll/ack access to all
    /// reports on `GET /api/bug-reports` and `POST /api/bug-reports/{id}/ack`
    /// (can also be provided via `RUSTMUSH_BUG_POLL_TOKEN`). Never logged.
    pub bug_reports_poll_token: Option<String>,
    /// Optional path to a local git checkout of the repository for the Content
    /// Studio source-tree PR coordinator (`GET /api/content-studio/repo-status`,
    /// `POST /api/content-studio/pr`). Opt-in and disabled by default (`None`);
    /// can also be provided via `RUSTMUSH_CONTENT_REPO_DIR`.
    pub content_studio_repo_dir: Option<PathBuf>,
    /// Optional secret bearer token authorizing Content Studio source-tree PR
    /// requests (can also be provided via `RUSTMUSH_CONTENT_PR_TOKEN`). Never
    /// logged; both repo dir and token must be set to enable the endpoint.
    pub content_studio_pr_token: Option<String>,
    /// Default base branch targeted by Content Studio PR worktrees (default `"main"`).
    pub content_studio_pr_base_branch: String,
    /// When `true`, `POST /api/content-studio/pr` (with `dry_run: false`) pushes
    /// the created `content-studio/*` branch to `origin` and opens a GitHub PR
    /// via `gh pr create`. Default `false` (local isolated branch commit only).
    pub content_studio_pr_push: bool,
    /// Optional explicit commit SHA override for `/api/client-downloads` matching
    /// (primarily for tests; production reads the embedded `web/dist/.commit`).
    #[serde(skip)]
    pub server_commit: Option<String>,
    /// The asset pack the `hello` frame names (doc 21 cut G.11): filled by
    /// the binary from the pack the SSH server serves, never from TOML.
    #[serde(skip)]
    pub asset_pack: Option<mush_proto::AssetPackInfo>,
}

impl Default for WebConfig {
    fn default() -> Self {
        Self {
            listen: SocketAddr::new(IpAddr::V4(Ipv4Addr::LOCALHOST), 8080),
            server_name: format!("rustmush {}", env!("CARGO_PKG_VERSION")),
            trusted_proxies: Vec::new(),
            features: Vec::new(),
            panels: Vec::new(),
            tls: None,
            auth_burst: 5,
            auth_replenish_secs: 30,
            send_queue: 256,
            ping_interval_ms: 25_000,
            max_missed_pongs: 2,
            send_timeout_ms: 10_000,
            max_frame_bytes: mush_proto::MAX_INVOKE_BYTES,
            max_connections: 2_048,
            max_connections_per_ip: 32,
            max_connections_per_v6_48: 128,
            header_read_timeout_ms: 10_000,
            write_timeout_ms: 15_000,
            max_keepalive_requests: 100,
            max_http_conn_age_ms: 120_000,
            request_timeout_ms: 30_000,
            metrics_enabled: false,
            client_downloads_dir: None,
            client_downloads_url_base: "/downloads/clients".to_string(),
            bug_reports_dir: None,
            bug_reports_poll_token: None,
            content_studio_repo_dir: None,
            content_studio_pr_token: None,
            content_studio_pr_base_branch: "main".to_string(),
            content_studio_pr_push: false,
            server_commit: None,
            asset_pack: None,
        }
    }
}
