//! Opt-in Content Studio source-tree & PR coordinator (`/api/content-studio/*`).
//!
//! Coordinates multi-file JSON/Rhai content edits produced in the Web or Unity
//! Content Studio back into a git checkout of the repository inside an isolated
//! temporary `git worktree` (so the host's live working tree is never touched),
//! returning unified diffs, branch/commit metadata, and (when explicitly enabled
//! via [`crate::WebConfig::content_studio_pr_push`]) pushing the branch and
//! opening a GitHub pull request via `gh pr create`.
//!
//! A client reads only the values of a JSON file, so the text it sends has lost the layout of the
//! repository's. Its values are applied to the text on the base branch (`content_text`), and only
//! the lines that they change move.
//!
//! ## Security posture
//!
//! - **Opt-in and fail-closed**: disabled unless BOTH a repo directory
//!   ([`crate::WebConfig::content_studio_repo_dir`] or `RUSTMUSH_CONTENT_REPO_DIR`)
//!   AND a bearer token ([`crate::WebConfig::content_studio_pr_token`] or
//!   `RUSTMUSH_CONTENT_PR_TOKEN`) are configured.
//! - **Constant-time bearer auth**: tokens are compared with `ct_eq` and never
//!   logged.
//! - **Strict path allowlist**: writes are permitted ONLY under
//!   `crates/tacsim/content/` and `crates/mush-pixel/looks/` with `.json` or
//!   `.rhai` extensions, no traversal (`..`), no backslashes, no symlinks, and
//!   valid JSON syntax for every `.json` file.
//! - **Isolated worktree**: every request runs inside a temporary `git worktree` of its own, which is
//!   removed when the request ends. A server that stops before that leaves it behind, and the next
//!   start removes it ([`spawn_leftover_sweep`]).

use std::collections::{BTreeMap, BTreeSet};
use std::path::{Component, Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{Duration, SystemTime, UNIX_EPOCH};

use axum::extract::{FromRequest, Request, State};
use axum::http::{HeaderMap, StatusCode, header};
use axum::response::{IntoResponse, Response};
use axum::{Json, RequestExt as _};
use futures::StreamExt as _;
use serde::de::DeserializeOwned;
use serde::{Deserialize, Serialize};
use sha2::{Digest as _, Sha256};
use tokio::process::Command;

use crate::app::AppState;
use crate::config::WebConfig;
use crate::content_text::{client_canonical_json, patch_json_text, replace_json_string};

pub(crate) mod bundle;

/// Hard request body cap for `POST /api/content-studio/pr` (4 MiB).
pub(crate) const CONTENT_PR_BODY_LIMIT_BYTES: usize = 4 * 1024 * 1024;

/// Minimum length for `RUSTMUSH_CONTENT_PR_TOKEN` (B-111).
const MIN_PR_TOKEN_BYTES: usize = 32;

/// Timeout for local git subprocesses (`rev-parse`, `worktree`, `add`, `diff`, `commit`).
const LOCAL_GIT_TIMEOUT: Duration = Duration::from_secs(20);

/// Timeout for network-bound subprocesses (`git fetch`, `git push`, `gh pr create`).
const REMOTE_CMD_TIMEOUT: Duration = Duration::from_secs(60);

/// How long the body of a refused request may still arrive.
const REFUSED_BODY_TIMEOUT: Duration = Duration::from_secs(10);

/// Maximum files accepted in a single PR submission.
const MAX_PR_FILES: usize = 32;

/// Maximum UTF-8 bytes per staged content file (1 MiB — comfortably covers
/// `crates/tacsim/content/lane/ceres_phobos.json` and arena terrain drafts).
const MAX_FILE_BYTES: usize = 1024 * 1024;

/// Maximum unified diff bytes returned in an HTTP response (256 KiB).
const MAX_DIFF_RESPONSE_BYTES: usize = 256 * 1024;

/// The most studio branches that an answer lists.
const MAX_STUDIO_BRANCHES: usize = 24;

/// Allowed repository-relative path prefixes for Content Studio edits.
const ALLOWED_PREFIXES: [&str; 2] = ["crates/tacsim/content/", "crates/mush-pixel/looks/"];

/// Allowed file extensions for Content Studio edits.
const ALLOWED_EXTENSIONS: [&str; 2] = [".json", ".rhai"];

static NEXT_WORKTREE_SEQ: AtomicU64 = AtomicU64::new(1);

/// The start of a worktree folder's name. The id of the process that made it comes next.
const WORKTREE_PREFIX: &str = "rustmush-cs-pr-";

/// Brings the studio branches of `origin` here, for a fetch that also names the base branch.
const STUDIO_BRANCHES_REFSPEC: &str =
    "+refs/heads/content-studio/*:refs/remotes/origin/content-studio/*";

#[derive(Deserialize)]
pub(crate) struct SubmitContentPrReq {
    #[serde(default)]
    branch_slug: String,
    #[serde(default)]
    title: String,
    #[serde(default)]
    body: String,
    #[serde(default)]
    base_branch: Option<String>,
    #[serde(default)]
    dry_run: bool,
    files: Vec<BaselinedPrFile>,
}

#[derive(Serialize)]
struct RepoStatusResp {
    enabled: bool,
    base_branch: String,
    /// The commit of `base_branch`, and not the one that is checked out.
    head_sha: Option<String>,
    push_enabled: bool,
    gh_available: bool,
    allowlist: Vec<String>,
    open_studio_branches: Vec<String>,
    max_file_bytes: usize,
    max_pr_files: usize,
}

#[derive(Serialize)]
struct SubmitContentPrResp {
    ok: bool,
    dry_run: bool,
    branch: String,
    base_branch: String,
    base_sha: String,
    commit_sha: Option<String>,
    files_changed: Vec<String>,
    diff: String,
    diff_truncated: bool,
    pushed: bool,
    pr_url: Option<String>,
    /// Why the pushed branch has no pull request yet.
    pr_error: Option<String>,
    /// What is left to do by hand; empty once the pull request is open.
    next_command: String,
    /// Where a file differs from what the author sent, or is written whole, and why `base_sha` may
    /// be old.
    notes: Vec<String>,
}

#[derive(Deserialize)]
pub(crate) struct PreflightContentPrReq {
    #[serde(default)]
    base_branch: Option<String>,
    #[serde(default)]
    files: Vec<BaselinedPrFile>,
}

/// One staged file and the text its author started from. `/preflight` and `/pr` read the same
/// shape, so a pull request is held to the comparison that the preflight shows.
#[derive(Deserialize)]
struct BaselinedPrFile {
    path: String,
    #[serde(default)]
    baseline_content: Option<String>,
    #[serde(default)]
    baseline_sha256: Option<String>,
    /// Hashes of other texts that the base branch may hold: those the author has sent in earlier
    /// pull requests, since only the server knows which of them is merged.
    #[serde(default)]
    accepted_sha256: Vec<String>,
    content: String,
}

impl BaselinedPrFile {
    fn has_baseline(&self) -> bool {
        self.baseline_hash().is_some()
            || self.baseline_text().is_some()
            || !self.accepted_sha256.is_empty()
    }

    fn baseline_hash(&self) -> Option<String> {
        self.baseline_sha256
            .as_deref()
            .map(|h| h.trim().to_ascii_lowercase())
            .filter(|h| !h.is_empty())
    }

    fn baseline_text(&self) -> Option<&str> {
        self.baseline_content
            .as_deref()
            .filter(|b| !b.trim().is_empty())
    }
}

#[derive(Serialize)]
struct PreflightFileReport {
    path: String,
    status: String,
    upstream_exists: bool,
    detail: String,
    /// The text of a drifted file on the base branch, for the client to show and to edit from.
    #[serde(skip_serializing_if = "Option::is_none")]
    base_content: Option<String>,
}

#[derive(Serialize)]
struct StudioBranchSummary {
    branch: String,
    short_sha: String,
    subject: String,
    ahead_of_base: usize,
}

#[derive(Serialize)]
struct PreflightContentPrResp {
    ok: bool,
    base_branch: String,
    base_sha: String,
    /// Why `base_sha` may be old, for the client to show.
    base_stale: Option<String>,
    has_conflicts: bool,
    has_errors: bool,
    files: Vec<PreflightFileReport>,
    studio_branches: Vec<StudioBranchSummary>,
}

/// The refusal of a submission, with what the base branch holds for each drifted file.
struct StaleRefusal {
    status: StatusCode,
    message: String,
    files: Vec<PreflightFileReport>,
}

impl IntoResponse for StaleRefusal {
    fn into_response(self) -> Response {
        let body = serde_json::json!({ "error": self.message, "files": self.files });
        (self.status, Json(body)).into_response()
    }
}

fn err_json(status: StatusCode, msg: &str) -> Response {
    (status, Json(serde_json::json!({ "error": msg }))).into_response()
}

fn bearer_token(headers: &HeaderMap) -> Option<&str> {
    let value = headers.get(header::AUTHORIZATION)?.to_str().ok()?;
    let token = value.strip_prefix("Bearer ")?.trim();
    (!token.is_empty()).then_some(token)
}

fn ct_eq(a: &[u8], b: &[u8]) -> bool {
    if a.len() != b.len() {
        return false;
    }
    let mut diff = 0_u8;
    for (&x, &y) in a.iter().zip(b.iter()) {
        diff |= x ^ y;
    }
    diff == 0
}

fn configured_repo_dir(config: &WebConfig) -> Option<PathBuf> {
    config
        .content_studio_repo_dir
        .clone()
        .or_else(|| {
            std::env::var("RUSTMUSH_CONTENT_REPO_DIR")
                .ok()
                .map(PathBuf::from)
        })
        .filter(|p| !p.as_os_str().is_empty())
}

fn configured_pr_token(config: &WebConfig) -> Option<String> {
    config
        .content_studio_pr_token
        .clone()
        .or_else(|| std::env::var("RUSTMUSH_CONTENT_PR_TOKEN").ok())
        .map(|s| s.trim().to_owned())
        .filter(|s| !s.is_empty())
}

fn authorize_request(
    state: &AppState,
    headers: &HeaderMap,
) -> Result<PathBuf, (StatusCode, &'static str)> {
    let Some(repo_dir) = configured_repo_dir(&state.config) else {
        return Err((
            StatusCode::SERVICE_UNAVAILABLE,
            "Content Studio source-tree PR coordinator is not enabled on this server.",
        ));
    };
    let Some(expected_token) = configured_pr_token(&state.config) else {
        return Err((
            StatusCode::SERVICE_UNAVAILABLE,
            "Content Studio PR token is not configured on this server.",
        ));
    };
    if expected_token.len() < MIN_PR_TOKEN_BYTES {
        return Err((
            StatusCode::SERVICE_UNAVAILABLE,
            "Content Studio PR token must be at least 32 bytes.",
        ));
    }
    let Some(presented) = bearer_token(headers) else {
        return Err((
            StatusCode::UNAUTHORIZED,
            "Missing Authorization: Bearer token for Content Studio PR coordinator.",
        ));
    };
    if !ct_eq(presented.as_bytes(), expected_token.as_bytes()) {
        return Err((StatusCode::UNAUTHORIZED, "Invalid Content Studio PR token."));
    }
    Ok(repo_dir)
}

/// A JSON request body, with the checkout that its token opens. The token is checked before the body is
/// read, and the body must arrive within `request_timeout_ms`: the routes here have no other limit on
/// it, since git may take longer than that.
pub(crate) struct Authorized<T> {
    repo_dir: PathBuf,
    req: T,
}

impl<T: DeserializeOwned> FromRequest<AppState> for Authorized<T> {
    type Rejection = Response;

    async fn from_request(request: Request, state: &AppState) -> Result<Self, Response> {
        let repo_dir = match authorize_request(state, request.headers()) {
            Ok(repo_dir) => repo_dir,
            Err((status, msg)) => {
                discard_body(request);
                return Err(err_json(status, msg));
            }
        };
        let read = Json::<T>::from_request(request, state);
        let read = match state.config.request_timeout_ms {
            0 => read.await,
            limit_ms => tokio::time::timeout(Duration::from_millis(limit_ms), read)
                .await
                .map_err(|_| {
                    err_json(
                        StatusCode::REQUEST_TIMEOUT,
                        "The request body took too long to arrive.",
                    )
                })?,
        };
        let Json(req) = read.map_err(IntoResponse::into_response)?;
        Ok(Self { repo_dir, req })
    }
}

/// Read what still arrives of a refused request, and keep none of it. The server closes a connection whose
/// body nobody reads, and a client that is still sending then loses the answer.
fn discard_body(request: Request) {
    let mut body = request.with_limited_body().into_body().into_data_stream();
    tokio::spawn(tokio::time::timeout(REFUSED_BODY_TIMEOUT, async move {
        while let Some(Ok(_)) = body.next().await {}
    }));
}

/// Refuse staged `.json` or `.rhai` content that cannot be read. The digest of a pack is for
/// [`verify_staged_pack`].
fn validate_staged_file_content(norm_path: &str, content: &str) -> Result<(), String> {
    if content.contains('\0') {
        return Err(format!("File `{norm_path}` contains a NUL byte."));
    }
    if norm_path.ends_with(".json") {
        let parsed = serde_json::from_str::<serde_json::Value>(content)
            .map_err(|err| format!("File `{norm_path}` is not valid JSON: {err}"))?;
        if !parsed.is_object() {
            return Err(format!(
                "File `{norm_path}` must contain a JSON object root."
            ));
        }
    } else if norm_path.ends_with(".rhai") {
        if content.trim().is_empty() {
            return Err(format!("File `{norm_path}` Rhai source cannot be empty."));
        }
        // B-67: refuse any `.rhai` payload that parses as a JSON object (e.g. an unwrapped
        // mind_script transport envelope).
        if serde_json::from_str::<serde_json::Value>(content).is_ok_and(|v| v.is_object()) {
            return Err(format!(
                "File `{norm_path}` parses as a JSON object instead of raw Rhai source."
            ));
        }
    }
    Ok(())
}

/// Refuse a pack that does not verify. Call this after the comparison with the base branch: the copy of
/// an old version verifies only while the base branch still has that text, and its author should hear
/// of the change there.
fn verify_staged_pack(norm_path: &str, content: &str) -> Result<(), String> {
    let is_pack = norm_path.ends_with(".json")
        && serde_json::from_str::<serde_json::Value>(content)
            .is_ok_and(|parsed| parsed.get("manifest").is_some());
    if is_pack {
        // B-115 (Decision 4): enforce canonical schema and cryptographic digest via
        // the engine's own pack loader so unsigned or tampered packs cannot enter a PR.
        mush_content::load_pack(content).map_err(|err| {
            format!("File `{norm_path}` failed pack verification (sign with Check first): {err}")
        })?;
    }
    Ok(())
}

/// Normalize and strictly validate a repository-relative content file path.
fn normalize_allowlisted_path(raw: &str) -> Result<String, String> {
    let trimmed = raw.trim();
    if trimmed.is_empty()
        || trimmed.contains('\0')
        || trimmed.contains('\\')
        || trimmed.contains(':')
        || trimmed.starts_with('/')
        || trimmed.ends_with('/')
    {
        return Err(format!("invalid content file path `{trimmed}`"));
    }

    let normalized = if ALLOWED_PREFIXES.iter().any(|p| trimmed.starts_with(p)) {
        trimmed.to_owned()
    } else if !trimmed.starts_with("crates/") {
        format!("crates/tacsim/content/{trimmed}")
    } else {
        return Err(format!(
            "path `{trimmed}` is outside the Content Studio allowlist ({})",
            ALLOWED_PREFIXES.join(", ")
        ));
    };

    if !ALLOWED_PREFIXES.iter().any(|p| normalized.starts_with(p)) {
        return Err(format!(
            "path `{normalized}` is outside the Content Studio allowlist"
        ));
    }
    if !ALLOWED_EXTENSIONS
        .iter()
        .any(|ext| normalized.ends_with(ext))
    {
        return Err(format!(
            "path `{normalized}` must end with one of: {}",
            ALLOWED_EXTENSIONS.join(", ")
        ));
    }

    let rel = Path::new(&normalized);
    for comp in rel.components() {
        match comp {
            Component::Normal(seg) => {
                let Some(seg_str) = seg.to_str() else {
                    return Err(format!("non-UTF-8 path segment in `{normalized}`"));
                };
                if seg_str.is_empty() || seg_str.starts_with('.') {
                    return Err(format!("hidden or empty segment in `{normalized}`"));
                }
            }
            _ => {
                return Err(format!("path traversal is not allowed in `{normalized}`"));
            }
        }
    }

    Ok(normalized)
}

/// The repository path of each file, once all of them may be written as they are.
fn validated_paths(files: &[BaselinedPrFile]) -> Result<Vec<String>, String> {
    if files.is_empty() {
        return Err("At least one staged content file is required.".to_owned());
    }
    let mut paths = Vec::with_capacity(files.len());
    let mut seen_paths = BTreeSet::new();
    for file in files {
        let norm_path = normalize_allowlisted_path(&file.path)?;
        if !seen_paths.insert(norm_path.clone()) {
            return Err(format!("Duplicate path in PR submission: `{norm_path}`."));
        }
        if file.content.len() > MAX_FILE_BYTES {
            return Err(format!("File `{norm_path}` exceeds 1 MiB limit."));
        }
        validate_staged_file_content(&norm_path, &file.content)?;
        paths.push(norm_path);
    }
    Ok(paths)
}

/// Where `rel_path` is under `root`. A link on the way may lead out of `root`, so any is refused.
fn destination_under(root: &Path, rel_path: &str) -> Result<PathBuf, String> {
    let mut dest = root.to_path_buf();
    for segment in Path::new(rel_path).components() {
        dest.push(segment);
        if std::fs::symlink_metadata(&dest).is_ok_and(|meta| meta.file_type().is_symlink()) {
            return Err(format!(
                "Refusing to write `{rel_path}` through the symlink `{}`.",
                dest.display()
            ));
        }
    }
    Ok(dest)
}

fn sanitize_branch_slug(raw: &str) -> String {
    let mut out = String::new();
    let mut prev_dash = false;
    for ch in raw.trim().chars() {
        let low = ch.to_ascii_lowercase();
        if low.is_ascii_alphanumeric() {
            out.push(low);
            prev_dash = false;
        } else if (low == '-' || low == '_' || low == ' ' || low == '/')
            && !out.is_empty()
            && !prev_dash
        {
            out.push('-');
            prev_dash = true;
        }
        if out.len() >= 42 {
            break;
        }
    }
    let cleaned = out.trim_matches('-').to_owned();
    if cleaned.is_empty() {
        let ts = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_or(0, |d| d.as_secs());
        format!("edit-{ts}")
    } else {
        cleaned
    }
}

fn validate_ref_name(raw: &str) -> Result<String, String> {
    let trimmed = raw.trim();
    if trimmed.is_empty()
        || trimmed.len() > 120
        || trimmed.starts_with('-')
        || trimmed.starts_with('/')
        || trimmed.ends_with('/')
        || trimmed.ends_with('.')
        || trimmed.ends_with(".lock")
        || trimmed.contains("/.")
        || trimmed.contains(".lock/")
        || trimmed.contains("..")
        || trimmed.contains("//")
        || trimmed.contains("@{")
        || trimmed.contains('\\')
        || trimmed.contains(' ')
        || trimmed.contains('\0')
    {
        return Err(format!("invalid base branch name `{trimmed}`"));
    }
    if !trimmed
        .chars()
        .all(|c| c.is_ascii_alphanumeric() || matches!(c, '/' | '-' | '_' | '.'))
    {
        return Err(format!("invalid characters in base branch `{trimmed}`"));
    }
    Ok(trimmed.to_owned())
}

fn random_hex_suffix(byte_len: usize) -> String {
    let mut buf = vec![0_u8; byte_len];
    if getrandom::fill(&mut buf).is_err() {
        let ts = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_or(0, |d| d.as_nanos());
        for (idx, slot) in buf.iter_mut().enumerate() {
            *slot = ((ts >> ((idx % 16) * 8)) & 0xff) as u8;
        }
    }
    let mut out = String::with_capacity(byte_len * 2);
    for b in buf {
        use std::fmt::Write as _;
        let _ = write!(&mut out, "{b:02x}");
    }
    out
}

fn shell_single_quote(raw: &str) -> String {
    format!("'{}'", raw.replace('\'', "'\\''"))
}

fn sha256_hex(bytes: &[u8]) -> String {
    let digest: [u8; 32] = Sha256::digest(bytes).into();
    let mut out = String::with_capacity(64);
    for b in digest {
        use std::fmt::Write as _;
        let _ = write!(&mut out, "{b:02x}");
    }
    out
}

async fn run_git_with_timeout(
    repo_dir: &Path,
    args: &[&str],
    timeout: Duration,
) -> Result<String, String> {
    let mut cmd = Command::new("git");
    cmd.args(args)
        .current_dir(repo_dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .kill_on_drop(true);
    let output = tokio::time::timeout(timeout, cmd.output())
        .await
        .map_err(|_| {
            format!(
                "git {} timed out after {}s",
                args.join(" "),
                timeout.as_secs()
            )
        })?
        .map_err(|e| format!("failed to execute git: {e}"))?;
    if !output.status.success() {
        let stderr = String::from_utf8_lossy(&output.stderr).trim().to_owned();
        let stdout = String::from_utf8_lossy(&output.stdout).trim().to_owned();
        let detail = if !stderr.is_empty() { stderr } else { stdout };
        return Err(format!("git {} failed: {detail}", args.join(" ")));
    }
    Ok(String::from_utf8_lossy(&output.stdout).trim().to_owned())
}

async fn run_git(repo_dir: &Path, args: &[&str]) -> Result<String, String> {
    run_git_with_timeout(repo_dir, args, LOCAL_GIT_TIMEOUT).await
}

/// The commit of `base_branch`: that of `origin` as the last fetch left it, or else the local
/// branch's (B-112). Never `HEAD`.
async fn known_base_sha(repo_dir: &Path, base_branch: &str) -> Result<String, String> {
    let remote_spec = format!("refs/remotes/origin/{base_branch}^{{commit}}");
    if let Ok(sha) = run_git(repo_dir, &["rev-parse", "--verify", &remote_spec]).await {
        return Ok(sha);
    }
    let local_spec = format!("{base_branch}^{{commit}}");
    run_git(repo_dir, &["rev-parse", "--verify", &local_spec]).await
}

/// Fetch the base branch and the studio branches from `origin`, if there is one, and give the
/// [`known_base_sha`]. When the fetch fails, the second value tells the author that it may be old.
async fn fetch_base_sha(
    repo_dir: &Path,
    base_branch: &str,
) -> Result<(String, Option<String>), String> {
    let mut stale = None;
    if run_git(repo_dir, &["remote", "get-url", "origin"])
        .await
        .is_ok()
    {
        let fetch = [
            "fetch",
            "--no-tags",
            "--prune",
            "origin",
            base_branch,
            STUDIO_BRANCHES_REFSPEC,
        ];
        if let Err(err) = run_git_with_timeout(repo_dir, &fetch, REMOTE_CMD_TIMEOUT).await {
            tracing::warn!(%base_branch, %err, "content-studio: the base branch may be old");
            stale = Some(format!(
                "The server could not fetch `{base_branch}` from origin, so its commit may be old: {err}"
            ));
        }
    }
    Ok((known_base_sha(repo_dir, base_branch).await?, stale))
}

async fn gh_is_available(repo_dir: &Path) -> bool {
    let mut cmd = Command::new("gh");
    cmd.arg("--version")
        .current_dir(repo_dir)
        .kill_on_drop(true);
    tokio::time::timeout(LOCAL_GIT_TIMEOUT, cmd.output())
        .await
        .ok()
        .and_then(Result::ok)
        .is_some_and(|o| o.status.success())
}

async fn cleanup_worktree(repo_dir: &Path, worktree_dir: &Path) {
    let wt_str = worktree_dir.to_string_lossy().to_string();
    let mut cmd = Command::new("git");
    // The second `--force` is for a worktree that git was still making: it is locked.
    cmd.args(["worktree", "remove", "--force", "--force", &wt_str])
        .current_dir(repo_dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .kill_on_drop(true);
    let _ = tokio::time::timeout(LOCAL_GIT_TIMEOUT, cmd.output()).await;
    let _ = tokio::fs::remove_dir_all(worktree_dir).await;
}

/// The ids of the processes that run, or `None` when the system does not say.
async fn running_processes() -> Option<BTreeSet<u32>> {
    let mut cmd = if cfg!(windows) {
        let mut cmd = Command::new("tasklist");
        cmd.args(["/FO", "CSV", "/NH"]);
        cmd
    } else {
        let mut cmd = Command::new("ps");
        cmd.args(["-A", "-o", "pid="]);
        cmd
    };
    let output = tokio::time::timeout(LOCAL_GIT_TIMEOUT, cmd.kill_on_drop(true).output())
        .await
        .ok()?
        .ok()?;
    // `tasklist` writes `"name","id",…`, and `ps` only the id.
    let column = usize::from(cfg!(windows));
    let running: BTreeSet<u32> = String::from_utf8_lossy(&output.stdout)
        .lines()
        .filter_map(|line| line.split("\",\"").nth(column)?.trim().parse().ok())
        .collect();
    // A list without this process is not the whole list.
    running.contains(&std::process::id()).then_some(running)
}

/// Remove the worktrees that a stopped server left. They are those that the checkout knows under the
/// name that [`submit_content_pr`] gives, and whose process is gone: another server may be at work in
/// the same checkout.
async fn remove_leftover_worktrees(repo_dir: PathBuf) {
    let listed = run_git(&repo_dir, &["worktree", "list", "--porcelain"])
        .await
        .unwrap_or_default();
    let ours: Vec<(u32, &Path)> = listed
        .lines()
        .filter_map(|line| {
            let path = Path::new(line.strip_prefix("worktree ")?);
            let name = path.file_name()?.to_str()?.strip_prefix(WORKTREE_PREFIX)?;
            Some((name.split('-').next()?.parse().ok()?, path))
        })
        .collect();
    if ours.is_empty() {
        return;
    }
    let Some(running) = running_processes().await else {
        return;
    };
    for (_, path) in ours.iter().filter(|(pid, _)| !running.contains(pid)) {
        tracing::info!(path = %path.display(), "content-studio: removing a leftover worktree");
        cleanup_worktree(&repo_dir, path).await;
    }
}

/// At a start with the service on, remove what a stopped server left behind.
pub(crate) fn spawn_leftover_sweep(config: &WebConfig) {
    if let (Some(repo_dir), Some(_)) = (configured_repo_dir(config), configured_pr_token(config)) {
        tokio::spawn(remove_leftover_worktrees(repo_dir));
    }
}

/// `GET /api/content-studio/repo-status` — reports whether source-tree PR
/// coordination is enabled, the base branch/SHA, allowlisted prefixes, and
/// existing `content-studio/*` branches.
pub(crate) async fn repo_status(State(state): State<AppState>, headers: HeaderMap) -> Response {
    let allowlist: Vec<String> = ALLOWED_PREFIXES.iter().map(|s| (*s).to_owned()).collect();
    if configured_repo_dir(&state.config).is_none() || configured_pr_token(&state.config).is_none()
    {
        return (
            StatusCode::OK,
            Json(RepoStatusResp {
                enabled: false,
                base_branch: state.config.content_studio_pr_base_branch.clone(),
                head_sha: None,
                push_enabled: false,
                gh_available: false,
                allowlist,
                open_studio_branches: Vec::new(),
                max_file_bytes: MAX_FILE_BYTES,
                max_pr_files: MAX_PR_FILES,
            }),
        )
            .into_response();
    }

    let repo_dir = match authorize_request(&state, &headers) {
        Ok(dir) => dir,
        Err((status, msg)) => return err_json(status, msg),
    };

    let base_branch = state.config.content_studio_pr_base_branch.clone();
    // No fetch here: this answer must come at once, also when `origin` does not.
    let base_sha = known_base_sha(&repo_dir, &base_branch).await.ok();
    let open_studio_branches = match &base_sha {
        Some(sha) => list_studio_branch_summaries(&repo_dir, sha).await,
        None => Vec::new(),
    }
    .into_iter()
    .map(|summary| summary.branch)
    .collect();
    let gh_available = gh_is_available(&repo_dir).await;

    (
        StatusCode::OK,
        Json(RepoStatusResp {
            enabled: true,
            base_branch,
            head_sha: base_sha.as_deref().map(short_sha),
            push_enabled: state.config.content_studio_pr_push,
            gh_available,
            allowlist,
            open_studio_branches,
            max_file_bytes: MAX_FILE_BYTES,
            max_pr_files: MAX_PR_FILES,
        }),
    )
        .into_response()
}

/// `POST /api/content-studio/pr` — validates staged Content Studio files,
/// applies them in an isolated temporary `git worktree`, returns the unified
/// diff, and optionally commits, pushes, and opens a GitHub PR.
pub(crate) async fn submit_content_pr(
    State(state): State<AppState>,
    Authorized { repo_dir, req }: Authorized<SubmitContentPrReq>,
) -> Response {
    let base_branch_raw = req
        .base_branch
        .as_deref()
        .filter(|s| !s.trim().is_empty())
        .unwrap_or(state.config.content_studio_pr_base_branch.as_str());
    let base_branch = match validate_ref_name(base_branch_raw) {
        Ok(b) => b,
        Err(msg) => return err_json(StatusCode::BAD_REQUEST, &msg),
    };

    if req.files.len() > MAX_PR_FILES {
        return err_json(
            StatusCode::BAD_REQUEST,
            "Too many files in a single PR submission (maximum 32).",
        );
    }
    let paths = match validated_paths(&req.files) {
        Ok(paths) => paths,
        Err(msg) => return err_json(StatusCode::BAD_REQUEST, &msg),
    };

    let (base_sha, base_stale) = match fetch_base_sha(&repo_dir, &base_branch).await {
        Ok(found) => found,
        Err(err) => {
            return err_json(
                StatusCode::BAD_REQUEST,
                &format!("Cannot resolve base branch `{base_branch}`: {err}"),
            );
        }
    };

    // What is refused from here on is refused by the commit that may be old.
    let with_base_age = |msg: &str| match &base_stale {
        Some(age) => format!("{msg} {age}"),
        None => msg.to_owned(),
    };

    let base_texts = read_base_texts(&repo_dir, &base_sha, &req.files).await;
    // A file takes every value that its author sent, so an author who started from an older copy
    // would take back whatever changed there since. A dry run is held to the same rule: it must
    // not promise a pull request that the real run refuses.
    if let Err(mut refusal) = refuse_stale_files(
        &repo_dir,
        &base_branch,
        &base_sha,
        &req.files,
        &paths,
        &base_texts,
    )
    .await
    {
        refusal.message = with_base_age(&refusal.message);
        return refusal.into_response();
    }
    if let Some(msg) = first_pack_refusal(&req.files, &paths, &base_texts) {
        return err_json(StatusCode::BAD_REQUEST, &with_base_age(&msg));
    }
    let (texts, mut notes) = texts_to_write(&req.files, &paths, &base_texts);
    notes.extend(base_stale.clone());
    let validated_files: Vec<(String, String)> = paths.into_iter().zip(texts).collect();
    let submitted = validated_files
        .iter()
        .map(|(path, content)| (path.as_str(), content.as_str()));
    match pins_in_no_file(&repo_dir, &base_sha, submitted).await {
        Ok(faults) if faults.is_empty() => {}
        Ok(faults) => {
            let lines: Vec<String> = faults
                .iter()
                .map(|(path, detail)| format!("`{path}`: {detail}"))
                .collect();
            return err_json(
                StatusCode::BAD_REQUEST,
                &with_base_age(&format!("Refused: {}", lines.join(" "))),
            );
        }
        Err(err) => return err_json(StatusCode::BAD_REQUEST, &with_base_age(&err)),
    }

    // Provision a unique sequence + cryptographic random suffix for the isolated worktree (B-146).
    let seq = NEXT_WORKTREE_SEQ.fetch_add(1, Ordering::Relaxed);
    let rand_tag = random_hex_suffix(8);
    let slug = sanitize_branch_slug(if req.branch_slug.trim().is_empty() {
        &req.title
    } else {
        &req.branch_slug
    });
    // The same slug may be taken by a branch that is only on origin, by one that is only here, or by a
    // request that runs at this moment, so every branch gets a suffix of its own.
    let branch = format!("content-studio/{slug}-{}", random_hex_suffix(4));

    let cleaned_title: String = req
        .title
        .trim()
        .chars()
        .map(|c| if matches!(c, '\r' | '\n') { ' ' } else { c })
        .take(160)
        .collect();
    let title = if cleaned_title.is_empty() {
        format!("feat(content): update {} file(s)", validated_files.len())
    } else {
        cleaned_title
    };
    let body = if req.body.trim().is_empty() {
        format!(
            "Submitted from Content Studio ({} file(s)).",
            validated_files.len()
        )
    } else {
        req.body.trim().chars().take(8_192).collect()
    };

    // Provision an unpredictable isolated temporary worktree so the host checkout is never dirtied (B-146).
    let pid = std::process::id();
    let worktree_dir =
        std::env::temp_dir().join(format!("{WORKTREE_PREFIX}{pid}-{seq}-{rand_tag}"));
    let push_enabled = state.config.content_studio_pr_push;
    let dry_run = req.dry_run;

    // B-110: run the entire worktree lifecycle inside a spawned task so a client
    // disconnect never cancels cleanup_worktree or strands git/gh subprocesses.
    let task_result = tokio::spawn(async move {
        let wt_str = worktree_dir.to_string_lossy().to_string();
        if let Err(err) = run_git(
            &repo_dir,
            &["worktree", "add", "--detach", &wt_str, &base_sha],
        )
        .await
        {
            cleanup_worktree(&repo_dir, &worktree_dir).await;
            return Err((
                StatusCode::INTERNAL_SERVER_ERROR,
                format!("Failed to create isolated git worktree: {err}"),
            ));
        }

        let result = apply_in_worktree(
            &repo_dir,
            &worktree_dir,
            &branch,
            &base_branch,
            &base_sha,
            &title,
            &body,
            dry_run,
            push_enabled,
            &validated_files,
            notes,
        )
        .await;

        cleanup_worktree(&repo_dir, &worktree_dir).await;

        // B-146: once pushed to origin, prune the temporary local branch so branches
        // do not pile up indefinitely in the server checkout.
        if let Ok(ref resp) = result
            && resp.pushed
            && !resp.dry_run
        {
            let _ = run_git(&repo_dir, &["branch", "-D", &resp.branch]).await;
        }

        result
    })
    .await;

    match task_result {
        Ok(Ok(resp)) => (StatusCode::OK, Json(resp)).into_response(),
        Ok(Err((status, msg))) => err_json(status, &with_base_age(&msg)),
        Err(join_err) => err_json(
            StatusCode::INTERNAL_SERVER_ERROR,
            &format!("Content Studio PR task terminated unexpectedly: {join_err}"),
        ),
    }
}

#[allow(clippy::too_many_arguments)]
async fn apply_in_worktree(
    repo_dir: &Path,
    worktree_dir: &Path,
    branch: &str,
    base_branch: &str,
    base_sha: &str,
    title: &str,
    body: &str,
    dry_run: bool,
    push_enabled: bool,
    validated_files: &[(String, String)],
    notes: Vec<String>,
) -> Result<SubmitContentPrResp, (StatusCode, String)> {
    let mut add_paths: Vec<&str> = Vec::with_capacity(validated_files.len());
    for (rel_path, content) in validated_files {
        let dest = destination_under(worktree_dir, rel_path)
            .map_err(|msg| (StatusCode::BAD_REQUEST, msg))?;
        if let Some(parent) = dest.parent() {
            tokio::fs::create_dir_all(parent).await.map_err(|e| {
                (
                    StatusCode::INTERNAL_SERVER_ERROR,
                    format!("Failed to prepare parent directory for `{rel_path}`: {e}"),
                )
            })?;
        }
        tokio::fs::write(&dest, content.as_bytes())
            .await
            .map_err(|e| {
                (
                    StatusCode::INTERNAL_SERVER_ERROR,
                    format!("Failed to write `{rel_path}`: {e}"),
                )
            })?;
        add_paths.push(rel_path.as_str());
    }

    let mut add_args = vec!["add", "--"];
    add_args.extend(add_paths.iter().copied());
    run_git(worktree_dir, &add_args)
        .await
        .map_err(|e| (StatusCode::INTERNAL_SERVER_ERROR, e))?;

    let changed_out = run_git(worktree_dir, &["diff", "--cached", "--name-only"])
        .await
        .map_err(|e| (StatusCode::INTERNAL_SERVER_ERROR, e))?;
    let files_changed: Vec<String> = changed_out
        .lines()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(str::to_owned)
        .collect();

    let raw_diff = run_git(worktree_dir, &["diff", "--cached", "--no-color"])
        .await
        .map_err(|e| (StatusCode::INTERNAL_SERVER_ERROR, e))?;
    let (diff, diff_truncated) = if raw_diff.len() > MAX_DIFF_RESPONSE_BYTES {
        let mut end = MAX_DIFF_RESPONSE_BYTES;
        while end > 0 && !raw_diff.is_char_boundary(end) {
            end -= 1;
        }
        (raw_diff.get(..end).unwrap_or_default().to_owned(), true)
    } else {
        (raw_diff, false)
    };

    let pr_command = format!(
        "gh pr create --base {} --head {} --title {}",
        shell_single_quote(base_branch),
        shell_single_quote(branch),
        shell_single_quote(title),
    );
    let push_and_pr_command = format!(
        "git push -u origin {} && {pr_command}",
        shell_single_quote(branch)
    );

    if dry_run {
        return Ok(SubmitContentPrResp {
            ok: true,
            dry_run: true,
            branch: branch.to_owned(),
            base_branch: base_branch.to_owned(),
            base_sha: base_sha.to_owned(),
            commit_sha: None,
            files_changed,
            diff,
            diff_truncated,
            pushed: false,
            pr_url: None,
            pr_error: None,
            next_command: push_and_pr_command,
            notes,
        });
    }

    if files_changed.is_empty() {
        return Err((
            StatusCode::BAD_REQUEST,
            "No changes detected relative to base branch; nothing to commit.".to_owned(),
        ));
    }

    run_git(worktree_dir, &["checkout", "-b", branch])
        .await
        .map_err(|e| (StatusCode::INTERNAL_SERVER_ERROR, e))?;
    run_git(
        worktree_dir,
        &[
            "-c",
            "user.name=RustMUSH Content Studio",
            "-c",
            "user.email=content-studio@rustmush.local",
            "commit",
            "-m",
            title,
            "-m",
            body,
        ],
    )
    .await
    .map_err(|e| (StatusCode::INTERNAL_SERVER_ERROR, e))?;

    let commit_sha = run_git(worktree_dir, &["rev-parse", "HEAD"])
        .await
        .map_err(|e| (StatusCode::INTERNAL_SERVER_ERROR, e))?;

    let mut pr_url = None;
    let mut pr_error = None;
    let mut next_command = push_and_pr_command;
    if push_enabled {
        run_git_with_timeout(
            worktree_dir,
            &["push", "-u", "origin", branch],
            REMOTE_CMD_TIMEOUT,
        )
        .await
        .map_err(|e| (StatusCode::BAD_GATEWAY, format!("git push failed: {e}")))?;

        // The branch is on origin from here on, so nothing below may fail the request.
        let opened = if gh_is_available(repo_dir).await {
            let mut gh_cmd = Command::new("gh");
            gh_cmd
                .args(["pr", "create", "--base", base_branch, "--head", branch])
                .args(["--title", title, "--body", body])
                .current_dir(worktree_dir);
            open_pull_request(gh_cmd, REMOTE_CMD_TIMEOUT).await
        } else {
            Err("the server has no `gh` command".to_owned())
        };
        match opened {
            Ok(url) => {
                pr_url = Some(url);
                next_command = String::new();
            }
            Err(err) => {
                tracing::warn!(%branch, %err, "content-studio: no pull request after the push");
                pr_error = Some(err);
                next_command = pr_command;
            }
        }
    }

    Ok(SubmitContentPrResp {
        ok: true,
        dry_run: false,
        branch: branch.to_owned(),
        base_branch: base_branch.to_owned(),
        base_sha: base_sha.to_owned(),
        commit_sha: Some(commit_sha),
        files_changed,
        diff,
        diff_truncated,
        pushed: push_enabled,
        pr_url,
        pr_error,
        next_command,
        notes,
    })
}

/// Run `gh pr create`, and answer with the address of the pull request.
async fn open_pull_request(mut gh: Command, limit: Duration) -> Result<String, String> {
    let output = tokio::time::timeout(limit, gh.kill_on_drop(true).output())
        .await
        .map_err(|_| {
            format!(
                "gh pr create timed out after {}s; look on GitHub before you try again, since it may have opened one",
                limit.as_secs()
            )
        })?
        .map_err(|e| format!("failed to run gh: {e}"))?;
    if !output.status.success() {
        let stderr = String::from_utf8_lossy(&output.stderr).trim().to_owned();
        return Err(format!("gh pr create failed: {stderr}"));
    }
    let url = String::from_utf8_lossy(&output.stdout).trim().to_owned();
    if url.is_empty() {
        return Err("gh pr create gave no address".to_owned());
    }
    Ok(url)
}

/// What the base branch holds of one file: `None` when it has no such file.
type BaseText = Result<Option<String>, String>;

/// The base branch's text of each file. A path that is refused later has none.
async fn read_base_texts(
    repo_dir: &Path,
    base_sha: &str,
    files: &[BaselinedPrFile],
) -> Vec<BaseText> {
    let mut texts = Vec::with_capacity(files.len());
    for file in files {
        texts.push(match normalize_allowlisted_path(&file.path) {
            Ok(path) => read_git_blob_at(repo_dir, base_sha, &path).await,
            Err(_) => Ok(None),
        });
    }
    texts
}

/// What a browser reads in a JSON text.
fn client_reading(text: &str) -> Option<String> {
    serde_json::from_str::<serde_json::Value>(text)
        .ok()
        .map(|value| client_canonical_json(&value))
}

/// The base branch's text that `file` repeats, if it does: its own, or that of the edited file that it
/// keeps an old version of. A client can send only the values, and the digest inside is over the
/// numbers as they were written, so a file with a `10.0` in it verifies only as the base branch has it.
fn base_copy<'a>(
    file: &BaselinedPrFile,
    own: &'a BaseText,
    files: &[BaselinedPrFile],
    base_texts: &'a [BaseText],
) -> Option<&'a str> {
    if !file.path.trim().ends_with(".json") {
        return None;
    }
    let sent = client_reading(&file.content)?;
    let edited = files
        .iter()
        .zip(base_texts)
        .filter(|(other, _)| !file.has_baseline() && other.has_baseline())
        .map(|(_, base)| base);
    std::iter::once(own)
        .chain(edited)
        .filter_map(|base| base.as_ref().ok()?.as_deref())
        .find(|base| client_reading(base).as_ref() == Some(&sent))
}

/// The place in `files` of the edited file whose baseline `file` keeps as an old version.
fn kept_from(file: &BaselinedPrFile, files: &[BaselinedPrFile]) -> Option<usize> {
    if file.has_baseline() || !file.path.trim().ends_with(".json") {
        return None;
    }
    let sent = client_reading(&file.content)?;
    let hash = sha256_hex(sent.as_bytes());
    files.iter().position(|edited| {
        edited.baseline_hash().as_ref() == Some(&hash)
            || edited.baseline_text().and_then(client_reading).as_ref() == Some(&sent)
    })
}

/// Why a pack cannot go into a pull request as it was sent. `/pr` and preflight both ask this first,
/// and then check the pins.
fn pack_refusal(
    norm_path: &str,
    file: &BaselinedPrFile,
    base: &BaseText,
    files: &[BaselinedPrFile],
    base_texts: &[BaseText],
) -> Option<String> {
    let copy = base_copy(file, base, files, base_texts);
    let text = copy.unwrap_or(&file.content);
    if let Err(msg) = verify_staged_pack(norm_path, text) {
        // Check cannot sign an old version again.
        return Some(if copy.is_none() && kept_from(file, files).is_some() {
            format!(
                "`{norm_path}`: the base branch no longer has this old version, so its exact text cannot be copied. Leave the kept copy out, or restore the file from the history."
            )
        } else {
            msg
        });
    }
    // A world that holds the newer version refuses the older one, and the newer text would be lost.
    let read = |text: &str| serde_json::from_str(text).ok().as_ref().and_then(pack_pins);
    let held = read(base.as_ref().ok()?.as_deref()?)?;
    let sent = read(text)?;
    (sent.id == held.id && sent.version < held.version).then(|| {
        format!(
            "`{norm_path}`: Version {} of {} is older than the base branch's version {}. Go on from the base branch's text, or raise the version above it and sign with Check.",
            sent.version, sent.id, held.version
        )
    })
}

/// The first [`pack_refusal`] among the files.
fn first_pack_refusal(
    files: &[BaselinedPrFile],
    paths: &[String],
    base_texts: &[BaseText],
) -> Option<String> {
    files
        .iter()
        .zip(paths)
        .zip(base_texts)
        .find_map(|((file, path), base)| pack_refusal(path, file, base, files, base_texts))
}

/// The text to commit for each file, and what the author should know about them.
fn texts_to_write(
    files: &[BaselinedPrFile],
    paths: &[String],
    base_texts: &[BaseText],
) -> (Vec<String>, Vec<String>) {
    let mut texts = Vec::with_capacity(files.len());
    let mut notes = Vec::new();
    for ((file, path), own) in files.iter().zip(paths).zip(base_texts) {
        let mut sent = file.content.replace("\r\n", "\n");
        if !sent.ends_with('\n') {
            sent.push('\n');
        }
        let base = own.as_ref().ok().and_then(Option::as_deref);
        texts.push(match base {
            Some(base) if path.ends_with(".json") => {
                // Another file of the request may name this one by a digest, which only the author can
                // write again.
                let named = |digest: &str| {
                    files
                        .iter()
                        .zip(paths)
                        .find(|(other, at)| *at != path && other.content.contains(digest))
                        .map(|(_, at)| at.as_str())
                };
                match apply_to_base(base, &sent, named) {
                    Ok((text, None)) => text,
                    Ok((text, Some(note))) => {
                        notes.push(format!("`{path}`: {note}"));
                        text
                    }
                    Err(reason) => {
                        notes.push(format!("`{path}` is written whole, because {reason}."));
                        sent
                    }
                }
            }
            Some(_) => sent,
            None => base_copy(file, own, files, base_texts).map_or(sent, str::to_owned),
        });
    }
    (texts, notes)
}

/// Apply the text that an author sent to the base branch's, and say what else had to change. The
/// error says why the file must be written as it was sent. `named` gives the file that holds a digest.
fn apply_to_base<'a>(
    base: &str,
    sent: &str,
    named: impl Fn(&str) -> Option<&'a str>,
) -> Result<(String, Option<String>), String> {
    let text = patch_json_text(base, sent)
        .ok_or("the edit could not be applied to the text on the base branch")?;
    if text == sent {
        return Ok((text, None));
    }
    if let Some(other) = named(&sha256_hex(sent.as_bytes())) {
        return Err(format!("`{other}` holds the digest of that exact text"));
    }
    let Ok(pack) = mush_content::load_pack(sent) else {
        // Not a pack, or one that the caller refuses because it does not verify.
        return Ok((text, None));
    };
    // A `10.0` that stays was signed as the client's `10`, and the digest of a pack is over the
    // numbers as they are written.
    let signed = pack.manifest().digest().to_hex();
    let digest = mush_content::parse_pack(&text)
        .and_then(|pack| pack.computed_digest())
        .map_err(|err| format!("the edited text is no pack: {err}"))?
        .to_hex();
    if digest == signed {
        return Ok((text, None));
    }
    if let Some(other) = named(&signed) {
        return Err(format!("`{other}` holds its digest"));
    }
    let text = replace_json_string(&text, &["manifest", "digest"], &digest)
        .ok_or("its digest could not be written")?;
    Ok((
        text,
        Some(format!(
            "its numbers keep the base branch's spelling, so its digest is `{digest}` and not the one that Check gave"
        )),
    ))
}

/// Refuse a submission that would silently undo work on the base branch: a file that changed there
/// since its baseline was loaded, one that was deleted there, or one that is there while the request
/// names no baseline (as a client older than the baseline fields sends it).
async fn refuse_stale_files(
    repo_dir: &Path,
    base_branch: &str,
    base_sha: &str,
    files: &[BaselinedPrFile],
    paths: &[String],
    base_texts: &[BaseText],
) -> Result<(), StaleRefusal> {
    let mut stale = Vec::new();
    for ((file, norm_path), base) in files.iter().zip(paths).zip(base_texts) {
        let (report, conflict, invalid) =
            compare_file_with_base(repo_dir, base_sha, norm_path.clone(), file, base).await;
        if invalid {
            return Err(StaleRefusal {
                status: StatusCode::BAD_REQUEST,
                message: format!("File `{norm_path}`: {}", report.detail),
                files: Vec::new(),
            });
        }
        if conflict {
            stale.push(report);
        }
    }
    if stale.is_empty() {
        return Ok(());
    }
    Err(StaleRefusal {
        status: StatusCode::CONFLICT,
        message: stale_message(&stale, &format!("on `{base_branch}`")),
        files: stale,
    })
}

fn stale_message(stale: &[PreflightFileReport], place: &str) -> String {
    let details: Vec<String> = stale
        .iter()
        .map(|report| format!("`{}`: {}", report.path, report.detail))
        .collect();
    format!(
        "Refused: {} file(s) would overwrite newer work {place}. {}",
        stale.len(),
        details.join(" ")
    )
}

fn normalize_text_for_compare(raw: &str) -> String {
    let lf = raw.replace("\r\n", "\n");
    lf.strip_suffix('\n').unwrap_or(&lf).to_owned()
}

/// Read `rel_path` at `rev`, or `None` when the commit has no such file. Any other failure is an
/// error: taking it for a missing file would let a submission overwrite the file unseen.
async fn read_git_blob_at(
    repo_dir: &Path,
    rev: &str,
    rel_path: &str,
) -> Result<Option<String>, String> {
    let spec = format!("{rev}:{rel_path}");
    let mut cmd = Command::new("git");
    cmd.args(["show", &spec])
        .current_dir(repo_dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .kill_on_drop(true);
    let output = tokio::time::timeout(LOCAL_GIT_TIMEOUT, cmd.output())
        .await
        .map_err(|_| "git show timed out".to_owned())?
        .map_err(|e| format!("failed to execute git: {e}"))?;
    if output.status.success() {
        return String::from_utf8(output.stdout)
            .map(Some)
            .map_err(|_| "the file on the base branch is not UTF-8 text".to_owned());
    }
    // `git show` fails alike for a missing path and for a broken repository.
    let listed = run_git(repo_dir, &["ls-tree", "--name-only", rev, "--", rel_path]).await?;
    if listed.is_empty() {
        Ok(None)
    } else {
        Err("git could not read the file on the base branch".to_owned())
    }
}

/// A commit as the clients show it.
fn short_sha(sha: &str) -> String {
    sha.get(..12).unwrap_or(sha).to_owned()
}

/// The studio branches that are not merged into the base, the newest first: those here, and those of
/// `origin` as the last fetch left them. A pushed branch is only there.
async fn list_studio_branch_summaries(repo_dir: &Path, base_sha: &str) -> Vec<StudioBranchSummary> {
    let raw = run_git(
        repo_dir,
        &[
            "for-each-ref",
            "--sort=-committerdate",
            "--no-merged",
            base_sha,
            "--format=%(refname:lstrip=2)\t%(objectname:short)\t%(subject)",
            "refs/heads/content-studio/",
            "refs/remotes/origin/content-studio/",
        ],
    )
    .await
    .unwrap_or_default();

    let mut out: Vec<StudioBranchSummary> = Vec::new();
    for line in raw.lines() {
        let mut parts = line.splitn(3, '\t');
        let Some(name) = parts.next().filter(|s| !s.is_empty()) else {
            continue;
        };
        let branch = name.strip_prefix("origin/").unwrap_or(name);
        if out.iter().any(|known| known.branch == branch) {
            continue;
        }
        if out.len() == MAX_STUDIO_BRANCHES {
            break;
        }
        let short_sha = parts.next().map_or(String::new(), |s| s.trim().to_owned());
        let subject = parts.next().map_or(String::new(), |s| s.trim().to_owned());
        let range = format!("{base_sha}..{short_sha}");
        let ahead_of_base = run_git(repo_dir, &["rev-list", "--count", &range])
            .await
            .ok()
            .and_then(|s| s.trim().parse::<usize>().ok())
            .unwrap_or(0);
        out.push(StudioBranchSummary {
            branch: branch.to_owned(),
            short_sha,
            subject,
            ahead_of_base,
        });
    }
    out
}

async fn evaluate_preflight_file(
    repo_dir: &Path,
    base_sha: &str,
    file: &BaselinedPrFile,
    base: &BaseText,
) -> (PreflightFileReport, bool, bool) {
    let norm_path = match normalize_allowlisted_path(&file.path) {
        Ok(p) => p,
        Err(msg) => {
            return (
                PreflightFileReport {
                    path: file.path.clone(),
                    status: "invalid".to_owned(),
                    upstream_exists: false,
                    detail: msg,
                    base_content: None,
                },
                false,
                true,
            );
        }
    };
    if file.content.len() > MAX_FILE_BYTES {
        return (
            PreflightFileReport {
                path: norm_path,
                status: "invalid".to_owned(),
                upstream_exists: false,
                detail: "File exceeds 1 MiB limit.".to_owned(),
                base_content: None,
            },
            false,
            true,
        );
    }
    if let Err(msg) = validate_staged_file_content(&norm_path, &file.content) {
        return (
            PreflightFileReport {
                path: norm_path,
                status: "invalid".to_owned(),
                upstream_exists: false,
                detail: msg,
                base_content: None,
            },
            false,
            true,
        );
    }

    compare_file_with_base(repo_dir, base_sha, norm_path, file, base).await
}

/// The last commit in the history of `base_sha` that touched `norm_path`, or an empty text.
async fn last_change_of(
    repo_dir: &Path,
    base_sha: &str,
    norm_path: &str,
) -> Result<String, String> {
    let shallow = run_git(repo_dir, &["rev-parse", "--is-shallow-repository"]).await?;
    if shallow.trim() == "true" {
        return Err(
            "the server's checkout is a shallow clone, so it cannot show whether the file was deleted; it needs full history"
                .to_owned(),
        );
    }
    // `--full-history`: the default walk may skip the side of a merge that held the file.
    run_git(
        repo_dir,
        &[
            "rev-list",
            "--max-count=1",
            "--full-history",
            base_sha,
            "--",
            norm_path,
        ],
    )
    .await
}

/// Report on a file that the base branch does not have. It is new, unless the author started from a
/// text and the base branch once had the file: then it was deleted or renamed there since, and the
/// submission would bring it back. A baseline alone does not show that, because a client also has one
/// for a pack that was published to the running world, or sent in a pull request that is still open.
async fn compare_missing_file_with_base(
    repo_dir: &Path,
    base_sha: &str,
    norm_path: String,
    file: &BaselinedPrFile,
) -> (PreflightFileReport, bool, bool) {
    let last_change = if file.has_baseline() {
        last_change_of(repo_dir, base_sha, &norm_path).await
    } else {
        Ok(String::new())
    };
    let (status, detail, conflict, invalid) = match last_change {
        Ok(sha) if sha.trim().is_empty() => (
            "new_file",
            "New content file; does not exist on base branch.".to_owned(),
            false,
            false,
        ),
        Ok(_) => (
            "upstream_drift",
            "File was deleted or renamed on the base branch since it was loaded; move the edit to its new place, or start the file again as a new pack.".to_owned(),
            true,
            false,
        ),
        Err(err) => (
            "invalid",
            format!("Cannot compare with the base branch: {err}."),
            false,
            true,
        ),
    };
    (
        PreflightFileReport {
            path: norm_path,
            status: status.to_owned(),
            upstream_exists: false,
            detail,
            base_content: None,
        },
        conflict,
        invalid,
    )
}

/// Compare one validated file, and the baseline its author started from, with the base branch.
/// The two flags say whether the file conflicts with the base and whether the request is unusable.
async fn compare_file_with_base(
    repo_dir: &Path,
    base_sha: &str,
    norm_path: String,
    file: &BaselinedPrFile,
    base: &BaseText,
) -> (PreflightFileReport, bool, bool) {
    match base {
        Ok(Some(text)) => compare_file_with_text(norm_path, file, text),
        Ok(None) => compare_missing_file_with_base(repo_dir, base_sha, norm_path, file).await,
        Err(err) => (
            PreflightFileReport {
                path: norm_path,
                status: "invalid".to_owned(),
                upstream_exists: true,
                detail: format!("Cannot compare with the base branch: {err}."),
                base_content: None,
            },
            false,
            true,
        ),
    }
}

/// [`compare_file_with_base`] for a file that is there, with the text it has there.
fn compare_file_with_text(
    norm_path: String,
    file: &BaselinedPrFile,
    upstream_text: &str,
) -> (PreflightFileReport, bool, bool) {
    let norm_upstream = normalize_text_for_compare(upstream_text);
    let norm_content = normalize_text_for_compare(&file.content);
    let upstream_json = norm_path
        .ends_with(".json")
        .then(|| serde_json::from_str::<serde_json::Value>(upstream_text).ok())
        .flatten();
    let upstream_canonical = upstream_json.as_ref().map(client_canonical_json);
    // B-114: compare parsed JSON values when available so formatting differences alone
    // do not register as edits or false upstream drift.
    let matches_upstream_json = |text: &str| {
        upstream_canonical.as_ref().is_some_and(|canon| {
            serde_json::from_str::<serde_json::Value>(text)
                .is_ok_and(|v| client_canonical_json(&v) == *canon)
        })
    };

    // A pack that was merged with its `10.0` kept has another digest there than the one its author holds.
    let applies_to_nothing = || {
        upstream_json.is_some()
            && apply_to_base(upstream_text, &file.content, |_| None)
                .is_ok_and(|(text, _)| text == upstream_text)
    };

    let same_as_upstream = norm_upstream == norm_content
        || matches_upstream_json(&file.content)
        || applies_to_nothing();
    if same_as_upstream {
        return (
            PreflightFileReport {
                path: norm_path,
                status: "unchanged".to_owned(),
                upstream_exists: true,
                detail: "Matches base branch.".to_owned(),
                base_content: None,
            },
            false,
            false,
        );
    }

    let raw_lf = format!("{norm_upstream}\n");
    let server_form = upstream_json.as_ref().map(ToString::to_string);
    let upstream_hashes: Vec<String> = [
        Some(&norm_upstream),
        Some(&raw_lf),
        server_form.as_ref(),
        upstream_canonical.as_ref(),
    ]
    .into_iter()
    .flatten()
    .map(|form| sha256_hex(form.as_bytes()))
    .collect();
    let accepted = file
        .accepted_sha256
        .iter()
        .any(|hash| upstream_hashes.contains(&hash.trim().to_ascii_lowercase()));

    let drift = if accepted {
        None
    } else if let Some(clean_hash) = file.baseline_hash() {
        if clean_hash.len() != 64
            || !clean_hash
                .bytes()
                .all(|b| matches!(b, b'0'..=b'9' | b'a'..=b'f'))
        {
            return (
                PreflightFileReport {
                    path: norm_path,
                    status: "invalid".to_owned(),
                    upstream_exists: true,
                    detail: "baseline_sha256 must be 64 lowercase hex characters.".to_owned(),
                    base_content: None,
                },
                false,
                true,
            );
        }
        (!upstream_hashes.contains(&clean_hash)).then_some(
            "Base branch file changed since baseline hash was captured; reload or merge before submitting PR.",
        )
    } else if let Some(baseline) = file.baseline_text() {
        let matches = normalize_text_for_compare(baseline) == norm_upstream
            || matches_upstream_json(baseline);
        (!matches).then_some(
            "Base branch file changed since baseline was loaded; reload or merge before submitting PR.",
        )
    } else {
        // Without a baseline nothing shows whether the author ever saw the text that this file
        // would replace.
        Some(
            "File exists on the base branch, but the request carries no baseline to compare; reload it (or update the client) before submitting PR.",
        )
    };
    if let Some(detail) = drift {
        return (
            PreflightFileReport {
                path: norm_path,
                status: "upstream_drift".to_owned(),
                upstream_exists: true,
                detail: detail.to_owned(),
                base_content: Some(upstream_text.to_owned()),
            },
            true,
            false,
        );
    }

    (
        PreflightFileReport {
            path: norm_path,
            status: "clean".to_owned(),
            upstream_exists: true,
            detail: "Clean edit against current base branch.".to_owned(),
            base_content: None,
        },
        false,
        false,
    )
}

/// What a pack's manifest says of its version, and of the version of each pack that it requires.
struct PackPins {
    id: String,
    version: u64,
    pins: Vec<(String, u64)>,
}

fn pack_pins(doc: &serde_json::Value) -> Option<PackPins> {
    let named = |value: &serde_json::Value| {
        let id = value.get("id")?.as_str()?.to_owned();
        Some((id, value.get("version")?.as_u64()?))
    };
    let manifest = doc.get("manifest")?;
    let (id, version) = named(manifest)?;
    let requires = manifest.get("requires").and_then(|pins| pins.as_array());
    let pins = requires.into_iter().flatten().filter_map(named).collect();
    Some(PackPins { id, version, pins })
}

/// The version of each content pack at `rev`. An older version that is kept beside it does not count.
async fn pack_versions_at(repo_dir: &Path, rev: &str) -> Result<BTreeMap<String, u64>, String> {
    let listed = run_git(
        repo_dir,
        &["ls-tree", "-r", "--name-only", rev, "--", "crates"],
    )
    .await?;
    let blobs: Vec<String> = listed
        .lines()
        .filter(|path| path.contains("/content/") && path.ends_with(".json"))
        .map(|path| format!("{rev}:{path}"))
        .collect();
    let mut versions = BTreeMap::new();
    // One `git show` prints many files, one after the other. Windows limits the length of a command.
    for blobs in blobs.chunks(100) {
        let mut args = vec!["show"];
        args.extend(blobs.iter().map(String::as_str));
        let texts = run_git(repo_dir, &args).await?;
        for doc in serde_json::Deserializer::from_str(&texts).into_iter::<serde_json::Value>() {
            let doc = doc.map_err(|err| format!("a content file there is not JSON: {err}"))?;
            if let Some(pack) = pack_pins(&doc) {
                let held = versions.entry(pack.id).or_insert(pack.version);
                *held = pack.version.max(*held);
            }
        }
    }
    Ok(versions)
}

/// For each submitted path, the pins that name a version which would be in no file. A pack loads only
/// with the exact versions that it pins. A client cannot judge this: it knows the versions that the
/// server was built with or holds as a trial, and the base branch may have others.
async fn pins_in_no_file(
    repo_dir: &Path,
    base_sha: &str,
    files: impl Iterator<Item = (&str, &str)>,
) -> Result<BTreeMap<String, String>, String> {
    let mut submitted: BTreeMap<String, (&str, PackPins)> = BTreeMap::new();
    for (path, content) in files {
        let doc = serde_json::from_str(content).ok();
        let Some(pack) = doc.as_ref().and_then(pack_pins) else {
            continue;
        };
        // An older version that is kept beside the new one keeps its old pins.
        if submitted
            .get(&pack.id)
            .is_none_or(|(_, newest)| pack.version > newest.version)
        {
            submitted.insert(pack.id.clone(), (path, pack));
        }
    }
    let in_submission = |(id, version): &(String, u64)| {
        submitted
            .get(id)
            .is_some_and(|(_, pack)| pack.version == *version)
    };
    if submitted
        .values()
        .all(|(_, pack)| pack.pins.iter().all(in_submission))
    {
        return Ok(BTreeMap::new());
    }
    let base = pack_versions_at(repo_dir, base_sha)
        .await
        .map_err(|err| format!("Cannot compare the pins with the base branch: {err}."))?;
    let mut faults = BTreeMap::new();
    for (path, pack) in submitted.values() {
        if base
            .get(&pack.id)
            .is_some_and(|newest| *newest > pack.version)
        {
            continue;
        }
        let wrong: Vec<String> = pack
            .pins
            .iter()
            .filter_map(|(pin, wanted)| {
                let (held, place) = match submitted.get(pin) {
                    Some((_, pack)) => (Some(&pack.version), "this pull request"),
                    None => (base.get(pin), "the base branch"),
                };
                match held {
                    Some(held) if held == wanted => None,
                    Some(held) => Some(format!("{pin}@{wanted}, but {place} has version {held}")),
                    None => Some(format!("{pin}@{wanted}, but {place} has no such pack")),
                }
            })
            .collect();
        if !wrong.is_empty() {
            faults.insert(
                (*path).to_owned(),
                format!(
                    "Pins {}. Pin the version that is there, or add the pinned pack to this pull request.",
                    wrong.join("; ")
                ),
            );
        }
    }
    Ok(faults)
}

/// `POST /api/content-studio/preflight` — read-only drift, conflict, and branch
/// monitor check comparing staged files against `base_branch` without creating
/// a worktree or mutating git state.
pub(crate) async fn preflight_content_pr(
    State(state): State<AppState>,
    Authorized { repo_dir, req }: Authorized<PreflightContentPrReq>,
) -> Response {
    if req.files.len() > MAX_PR_FILES {
        return err_json(
            StatusCode::BAD_REQUEST,
            "Too many files in preflight request (maximum 32).",
        );
    }

    let base_branch_raw = req
        .base_branch
        .as_deref()
        .filter(|s| !s.trim().is_empty())
        .unwrap_or(state.config.content_studio_pr_base_branch.as_str());
    let base_branch = match validate_ref_name(base_branch_raw) {
        Ok(b) => b,
        Err(msg) => return err_json(StatusCode::BAD_REQUEST, &msg),
    };

    // B-112: resolve base branch via remote/local ref and always return 400 if
    // missing instead of silently comparing against HEAD.
    let (base_sha, base_stale) = match fetch_base_sha(&repo_dir, &base_branch).await {
        Ok(found) => found,
        Err(err) => {
            return err_json(
                StatusCode::BAD_REQUEST,
                &format!("Cannot resolve base branch `{base_branch}`: {err}"),
            );
        }
    };

    let base_texts = read_base_texts(&repo_dir, &base_sha, &req.files).await;
    let mut reports = Vec::with_capacity(req.files.len());
    let mut seen_paths = BTreeSet::new();
    let mut has_conflicts = false;
    let mut has_errors = false;
    for (file, base) in req.files.iter().zip(&base_texts) {
        if let Ok(norm_path) = normalize_allowlisted_path(&file.path)
            && !seen_paths.insert(norm_path.clone())
        {
            has_errors = true;
            reports.push(PreflightFileReport {
                path: norm_path.clone(),
                status: "invalid".to_owned(),
                upstream_exists: false,
                detail: format!("Duplicate path in preflight submission: `{norm_path}`."),
                base_content: None,
            });
            continue;
        }
        let (rep, conflict, invalid) =
            evaluate_preflight_file(&repo_dir, &base_sha, file, base).await;
        has_conflicts |= conflict;
        has_errors |= invalid;
        reports.push(rep);
    }
    for (idx, (file, base)) in req.files.iter().zip(&base_texts).enumerate() {
        let drifted = |at: usize| {
            reports
                .get(at)
                .is_some_and(|rep| rep.status == "upstream_drift")
        };
        let refused = reports.get(idx).is_none_or(|rep| rep.status == "invalid");
        if refused || drifted(idx) || kept_from(file, &req.files).is_some_and(drifted) {
            continue;
        }
        if let Some(rep) = reports.get_mut(idx)
            && let Some(msg) = pack_refusal(&rep.path, file, base, &req.files, &base_texts)
        {
            has_errors = true;
            "invalid".clone_into(&mut rep.status);
            rep.detail = msg;
        }
    }

    let submitted = reports
        .iter()
        .zip(&req.files)
        .map(|(report, file)| (report.path.as_str(), file.content.as_str()));
    let faults = match pins_in_no_file(&repo_dir, &base_sha, submitted).await {
        Ok(faults) => faults,
        Err(err) => return err_json(StatusCode::BAD_REQUEST, &err),
    };
    for report in &mut reports {
        if let Some(detail) = faults.get(&report.path)
            && !matches!(report.status.as_str(), "invalid" | "upstream_drift")
        {
            has_errors = true;
            report.status = "invalid".to_owned();
            report.detail.clone_from(detail);
        }
    }

    let studio_branches = list_studio_branch_summaries(&repo_dir, &base_sha).await;
    let short_base = short_sha(&base_sha);

    (
        StatusCode::OK,
        Json(PreflightContentPrResp {
            ok: !has_errors && !has_conflicts,
            base_branch,
            base_sha: short_base,
            base_stale,
            has_conflicts,
            has_errors,
            files: reports,
            studio_branches,
        }),
    )
        .into_response()
}

#[cfg(test)]
mod tests {
    use super::*;

    fn git(args: &[&str]) -> Command {
        let mut cmd = Command::new("git");
        cmd.args(args);
        cmd
    }

    /// 53a, B-437: only a worktree that this service made in this checkout goes, and only when its process
    /// is gone.
    #[tokio::test]
    async fn only_the_worktrees_of_gone_processes_are_leftovers() {
        let folder = mush_storykit::scratch_dir("mush-net-web", "leftovers").expect("a folder");
        let repo = folder.join("repo");
        std::fs::create_dir(&repo).expect("a checkout");
        for args in [
            &["init", "-b", "main"][..],
            &[
                "-c",
                "user.name=Test Author",
                "-c",
                "user.email=test@rustmush.local",
                "commit",
                "--allow-empty",
                "-m",
                "start",
            ],
        ] {
            run_git(&repo, args).await.expect("git");
        }
        // No system gives a process this id.
        let gone = u32::MAX;
        let name = |pid: u32, tag: &str| format!("{WORKTREE_PREFIX}{pid}-1-{tag}");
        let [stopped, half_made, no_folder] =
            ["stopped", "half-made", "no-folder"].map(|tag| folder.join(name(gone, tag)));
        let at_work = folder.join(name(std::process::id(), "at-work"));
        let by_hand = folder.join(format!("by-hand-{gone}"));
        for path in [&stopped, &half_made, &no_folder, &at_work, &by_hand] {
            let path = path.to_string_lossy();
            run_git(&repo, &["worktree", "add", "--detach", &path])
                .await
                .expect("a worktree");
        }
        // Git holds a lock on a worktree while it makes it.
        run_git(&repo, &["worktree", "lock", &half_made.to_string_lossy()])
            .await
            .expect("a lock");
        std::fs::remove_dir_all(&no_folder).expect("a cleared temporary folder");
        let of_another_checkout = folder.join(name(gone, "elsewhere"));
        std::fs::create_dir(&of_another_checkout).expect("a folder");

        remove_leftover_worktrees(repo.clone()).await;

        let listed = run_git(&repo, &["worktree", "list"]).await.expect("a list");
        for (path, stays) in [
            (&stopped, false),
            (&half_made, false),
            (&no_folder, false),
            (&at_work, true),
            (&by_hand, true),
        ] {
            let tag = path.file_name().expect("a name").to_string_lossy();
            assert_eq!(path.exists(), stays, "{tag}");
            assert_eq!(listed.contains(&*tag), stays, "{tag} in {listed}");
        }
        assert!(of_another_checkout.exists());
        std::fs::remove_dir_all(&folder).expect("clean up");
    }

    /// 53a, B-225: whatever becomes of `gh`, the caller gets a reason and not a failed request.
    #[tokio::test]
    async fn a_pull_request_that_is_not_opened_gives_its_reason() {
        // `git` stands in for `gh`: a test cannot count on the one, and needs the other anyway.
        let opened = open_pull_request(git(&["--version"]), REMOTE_CMD_TIMEOUT).await;
        assert!(opened.is_ok_and(|url| url.starts_with("git version")));
        for (cmd, limit, reason) in [
            (
                // A quick command may be over before the limit is looked at.
                git(&["-c", "alias.wait=!sleep 5", "wait"]),
                Duration::ZERO,
                "timed out",
            ),
            (
                git(&["no-such-command"]),
                REMOTE_CMD_TIMEOUT,
                "gh pr create failed: git",
            ),
            (
                Command::new("no-such-program"),
                REMOTE_CMD_TIMEOUT,
                "failed to run gh",
            ),
        ] {
            let err = open_pull_request(cmd, limit).await.expect_err(reason);
            assert!(err.contains(reason), "{err}");
        }
    }
}
