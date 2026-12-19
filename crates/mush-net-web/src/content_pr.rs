//! Opt-in Content Studio source-tree & PR coordinator (`/api/content-studio/*`).
//!
//! Coordinates multi-file JSON/Rhai content edits produced in the Web or Unity
//! Content Studio back into a git checkout of the repository inside an isolated
//! temporary `git worktree` (so the host's live working tree is never touched),
//! returning unified diffs, branch/commit metadata, and (when explicitly enabled
//! via [`crate::WebConfig::content_studio_pr_push`]) pushing the branch and
//! opening a GitHub pull request via `gh pr create`.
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
//! - **Isolated worktree with guaranteed cleanup**: every request runs inside a
//!   dedicated temporary `git worktree` removed unconditionally on exit.

use std::collections::BTreeSet;
use std::path::{Component, Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{SystemTime, UNIX_EPOCH};

use axum::Json;
use axum::extract::State;
use axum::http::{HeaderMap, StatusCode, header};
use axum::response::{IntoResponse, Response};
use serde::{Deserialize, Serialize};
use tokio::process::Command;

use crate::app::AppState;

/// Hard request body cap for `POST /api/content-studio/pr` (4 MiB).
pub(crate) const CONTENT_PR_BODY_LIMIT_BYTES: usize = 4 * 1024 * 1024;

/// Maximum files accepted in a single PR submission.
const MAX_PR_FILES: usize = 32;

/// Maximum UTF-8 bytes per staged content file (1 MiB — comfortably covers
/// `crates/tacsim/content/lane/ceres_phobos.json` and arena terrain drafts).
const MAX_FILE_BYTES: usize = 1024 * 1024;

/// Maximum unified diff bytes returned in an HTTP response (256 KiB).
const MAX_DIFF_RESPONSE_BYTES: usize = 256 * 1024;

/// Allowed repository-relative path prefixes for Content Studio edits.
const ALLOWED_PREFIXES: [&str; 2] = ["crates/tacsim/content/", "crates/mush-pixel/looks/"];

/// Allowed file extensions for Content Studio edits.
const ALLOWED_EXTENSIONS: [&str; 2] = [".json", ".rhai"];

static NEXT_WORKTREE_SEQ: AtomicU64 = AtomicU64::new(1);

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
    files: Vec<StagedPrFile>,
}

#[derive(Deserialize)]
struct StagedPrFile {
    path: String,
    content: String,
}

#[derive(Serialize)]
struct RepoStatusResp {
    enabled: bool,
    base_branch: String,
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
    next_command: String,
}

#[derive(Deserialize)]
pub(crate) struct PreflightContentPrReq {
    #[serde(default)]
    base_branch: Option<String>,
    #[serde(default)]
    files: Vec<PreflightPrFile>,
}

#[derive(Deserialize)]
struct PreflightPrFile {
    path: String,
    #[serde(default)]
    baseline_content: Option<String>,
    content: String,
}

#[derive(Serialize)]
struct PreflightFileReport {
    path: String,
    status: String,
    upstream_exists: bool,
    detail: String,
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
    has_conflicts: bool,
    has_errors: bool,
    files: Vec<PreflightFileReport>,
    studio_branches: Vec<StudioBranchSummary>,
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

fn configured_repo_dir(state: &AppState) -> Option<PathBuf> {
    state
        .config
        .content_studio_repo_dir
        .clone()
        .or_else(|| {
            std::env::var("RUSTMUSH_CONTENT_REPO_DIR")
                .ok()
                .map(PathBuf::from)
        })
        .filter(|p| !p.as_os_str().is_empty())
}

fn configured_pr_token(state: &AppState) -> Option<String> {
    state
        .config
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
    let Some(repo_dir) = configured_repo_dir(state) else {
        return Err((
            StatusCode::SERVICE_UNAVAILABLE,
            "Content Studio source-tree PR coordinator is not enabled on this server.",
        ));
    };
    let Some(expected_token) = configured_pr_token(state) else {
        return Err((
            StatusCode::SERVICE_UNAVAILABLE,
            "Content Studio PR token is not configured on this server.",
        ));
    };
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

/// Validate staged `.json` or `.rhai` content before preflight or git commit.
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
        if let Some(manifest) = parsed.get("manifest") {
            let valid_id = manifest
                .get("id")
                .and_then(serde_json::Value::as_str)
                .is_some_and(|s| !s.trim().is_empty());
            if !manifest.is_object() || !valid_id {
                return Err(format!(
                    "File `{norm_path}` manifest must be an object with a non-empty string `id`."
                ));
            }
            if let Some(ver) = manifest.get("version")
                && !ver.as_u64().is_some_and(|v| v >= 1)
            {
                return Err(format!(
                    "File `{norm_path}` manifest `version` must be a positive integer."
                ));
            }
        }
    } else if norm_path.ends_with(".rhai") {
        if content.trim().is_empty() {
            return Err(format!("File `{norm_path}` Rhai source cannot be empty."));
        }
        if let Ok(parsed) = serde_json::from_str::<serde_json::Value>(content)
            && let Some(obj) = parsed.as_object()
        {
            let is_mind_wrapper = obj.get("kind").and_then(serde_json::Value::as_str)
                == Some("mind_script")
                || (obj.contains_key("source") && obj.contains_key("repo_path"));
            if is_mind_wrapper {
                return Err(format!(
                    "File `{norm_path}` contains a JSON mind_script wrapper instead of raw Rhai source."
                ));
            }
        }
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

async fn run_git(repo_dir: &Path, args: &[&str]) -> Result<String, String> {
    let output = Command::new("git")
        .args(args)
        .current_dir(repo_dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .output()
        .await
        .map_err(|e| format!("failed to execute git: {e}"))?;
    if !output.status.success() {
        let stderr = String::from_utf8_lossy(&output.stderr).trim().to_owned();
        let stdout = String::from_utf8_lossy(&output.stdout).trim().to_owned();
        let detail = if !stderr.is_empty() { stderr } else { stdout };
        return Err(format!("git {} failed: {detail}", args.join(" ")));
    }
    Ok(String::from_utf8_lossy(&output.stdout).trim().to_owned())
}

async fn gh_is_available(repo_dir: &Path) -> bool {
    Command::new("gh")
        .arg("--version")
        .current_dir(repo_dir)
        .output()
        .await
        .is_ok_and(|o| o.status.success())
}

async fn cleanup_worktree(repo_dir: &Path, worktree_dir: &Path) {
    let wt_str = worktree_dir.to_string_lossy().to_string();
    let _ = Command::new("git")
        .args(["worktree", "remove", "--force", &wt_str])
        .current_dir(repo_dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .output()
        .await;
    let _ = tokio::fs::remove_dir_all(worktree_dir).await;
}

/// `GET /api/content-studio/repo-status` — reports whether source-tree PR
/// coordination is enabled, the base branch/SHA, allowlisted prefixes, and
/// existing `content-studio/*` branches.
pub(crate) async fn repo_status(State(state): State<AppState>, headers: HeaderMap) -> Response {
    let allowlist: Vec<String> = ALLOWED_PREFIXES.iter().map(|s| (*s).to_owned()).collect();
    if configured_repo_dir(&state).is_none() || configured_pr_token(&state).is_none() {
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
    let head_sha = run_git(&repo_dir, &["rev-parse", "--short", "HEAD"])
        .await
        .ok();
    let branches_out = run_git(
        &repo_dir,
        &[
            "for-each-ref",
            "--format=%(refname:short)",
            "refs/heads/content-studio/*",
        ],
    )
    .await
    .unwrap_or_default();
    let open_studio_branches: Vec<String> = branches_out
        .lines()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .take(32)
        .map(str::to_owned)
        .collect();
    let gh_available = gh_is_available(&repo_dir).await;

    (
        StatusCode::OK,
        Json(RepoStatusResp {
            enabled: true,
            base_branch,
            head_sha,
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
    headers: HeaderMap,
    Json(req): Json<SubmitContentPrReq>,
) -> Response {
    let repo_dir = match authorize_request(&state, &headers) {
        Ok(dir) => dir,
        Err((status, msg)) => return err_json(status, msg),
    };

    if req.files.is_empty() {
        return err_json(
            StatusCode::BAD_REQUEST,
            "At least one staged content file is required.",
        );
    }
    if req.files.len() > MAX_PR_FILES {
        return err_json(
            StatusCode::BAD_REQUEST,
            "Too many files in a single PR submission (maximum 32).",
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

    let mut validated_files: Vec<(String, String)> = Vec::with_capacity(req.files.len());
    let mut seen_paths = BTreeSet::new();
    for file in &req.files {
        let norm_path = match normalize_allowlisted_path(&file.path) {
            Ok(p) => p,
            Err(msg) => return err_json(StatusCode::BAD_REQUEST, &msg),
        };
        if !seen_paths.insert(norm_path.clone()) {
            return err_json(
                StatusCode::BAD_REQUEST,
                &format!("Duplicate path in PR submission: `{norm_path}`."),
            );
        }
        if file.content.len() > MAX_FILE_BYTES {
            return err_json(
                StatusCode::BAD_REQUEST,
                &format!("File `{norm_path}` exceeds 1 MiB limit."),
            );
        }
        if let Err(msg) = validate_staged_file_content(&norm_path, &file.content) {
            return err_json(StatusCode::BAD_REQUEST, &msg);
        }
        let mut normalized_content = file.content.replace("\r\n", "\n");
        if !normalized_content.ends_with('\n') {
            normalized_content.push('\n');
        }
        validated_files.push((norm_path, normalized_content));
    }

    let base_sha = match run_git(&repo_dir, &["rev-parse", &base_branch]).await {
        Ok(sha) => sha,
        Err(err) => {
            return err_json(
                StatusCode::BAD_REQUEST,
                &format!("Cannot resolve base branch `{base_branch}`: {err}"),
            );
        }
    };

    // Provision a unique sequence number for both isolated worktree dir and branch collision suffix.
    let seq = NEXT_WORKTREE_SEQ.fetch_add(1, Ordering::Relaxed);
    let slug = sanitize_branch_slug(if req.branch_slug.trim().is_empty() {
        &req.title
    } else {
        &req.branch_slug
    });
    let mut branch = format!("content-studio/{slug}");
    if !req.dry_run
        && run_git(
            &repo_dir,
            &[
                "show-ref",
                "--verify",
                "--quiet",
                &format!("refs/heads/{branch}"),
            ],
        )
        .await
        .is_ok()
    {
        let ts = SystemTime::now()
            .duration_since(UNIX_EPOCH)
            .map_or(0, |d| d.as_secs());
        branch = format!("content-studio/{slug}-{ts}");
        if run_git(
            &repo_dir,
            &[
                "show-ref",
                "--verify",
                "--quiet",
                &format!("refs/heads/{branch}"),
            ],
        )
        .await
        .is_ok()
        {
            branch = format!("content-studio/{slug}-{ts}-{seq}");
        }
    }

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

    // Provision an isolated temporary worktree so the host checkout is never dirtied.
    let pid = std::process::id();
    let worktree_dir = std::env::temp_dir().join(format!("rustmush-cs-pr-{pid}-{seq}"));
    let wt_str = worktree_dir.to_string_lossy().to_string();

    if let Err(err) = run_git(
        &repo_dir,
        &["worktree", "add", "--detach", &wt_str, &base_sha],
    )
    .await
    {
        return err_json(
            StatusCode::INTERNAL_SERVER_ERROR,
            &format!("Failed to create isolated git worktree: {err}"),
        );
    }

    let result = apply_in_worktree(
        &repo_dir,
        &worktree_dir,
        &branch,
        &base_branch,
        &base_sha,
        &title,
        &body,
        req.dry_run,
        state.config.content_studio_pr_push,
        &validated_files,
    )
    .await;

    cleanup_worktree(&repo_dir, &worktree_dir).await;

    match result {
        Ok(resp) => (StatusCode::OK, Json(resp)).into_response(),
        Err((status, msg)) => err_json(status, &msg),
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
) -> Result<SubmitContentPrResp, (StatusCode, String)> {
    let canonical_wt = tokio::fs::canonicalize(worktree_dir).await.map_err(|e| {
        (
            StatusCode::INTERNAL_SERVER_ERROR,
            format!("Failed to canonicalize worktree path: {e}"),
        )
    })?;

    let mut add_paths: Vec<&str> = Vec::with_capacity(validated_files.len());
    for (rel_path, content) in validated_files {
        let dest = worktree_dir.join(rel_path);
        if let Some(parent) = dest.parent() {
            tokio::fs::create_dir_all(parent).await.map_err(|e| {
                (
                    StatusCode::INTERNAL_SERVER_ERROR,
                    format!("Failed to prepare parent directory for `{rel_path}`: {e}"),
                )
            })?;
            let canonical_parent = tokio::fs::canonicalize(parent).await.map_err(|e| {
                (
                    StatusCode::INTERNAL_SERVER_ERROR,
                    format!("Failed to resolve parent directory for `{rel_path}`: {e}"),
                )
            })?;
            if !canonical_parent.starts_with(&canonical_wt) {
                return Err((
                    StatusCode::BAD_REQUEST,
                    format!("Symlink escape detected for `{rel_path}`."),
                ));
            }
        }
        if let Ok(meta) = tokio::fs::symlink_metadata(&dest).await
            && meta.file_type().is_symlink()
        {
            return Err((
                StatusCode::BAD_REQUEST,
                format!("Refusing to write through symlink `{rel_path}`."),
            ));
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

    let safe_title: String = title
        .chars()
        .map(|c| match c {
            '"' | '`' | '$' | '\\' | '\n' | '\r' => '\'',
            _ => c,
        })
        .collect();
    let next_command = format!(
        "git push -u origin {branch} && gh pr create --base {base_branch} --head {branch} --title \"{safe_title}\""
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
            next_command,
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

    let mut pushed = false;
    let mut pr_url = None;
    if push_enabled {
        run_git(worktree_dir, &["push", "-u", "origin", branch])
            .await
            .map_err(|e| (StatusCode::BAD_GATEWAY, format!("git push failed: {e}")))?;
        pushed = true;

        if gh_is_available(repo_dir).await {
            let gh_out = Command::new("gh")
                .args([
                    "pr",
                    "create",
                    "--base",
                    base_branch,
                    "--head",
                    branch,
                    "--title",
                    title,
                    "--body",
                    body,
                ])
                .current_dir(worktree_dir)
                .output()
                .await
                .map_err(|e| (StatusCode::BAD_GATEWAY, format!("failed to run gh: {e}")))?;
            if gh_out.status.success() {
                let url = String::from_utf8_lossy(&gh_out.stdout).trim().to_owned();
                if !url.is_empty() {
                    pr_url = Some(url);
                }
            } else {
                let err_txt = String::from_utf8_lossy(&gh_out.stderr).trim().to_owned();
                tracing::warn!(%branch, %err_txt, "content-studio: gh pr create failed after push");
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
        pushed,
        pr_url,
        next_command,
    })
}

fn normalize_text_for_compare(raw: &str) -> String {
    let lf = raw.replace("\r\n", "\n");
    lf.strip_suffix('\n').unwrap_or(&lf).to_owned()
}

async fn read_git_blob_at(repo_dir: &Path, rev: &str, rel_path: &str) -> Option<String> {
    let spec = format!("{rev}:{rel_path}");
    let output = Command::new("git")
        .args(["show", &spec])
        .current_dir(repo_dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .output()
        .await
        .ok()?;
    if !output.status.success() {
        return None;
    }
    String::from_utf8(output.stdout).ok()
}

async fn list_studio_branch_summaries(repo_dir: &Path, base_sha: &str) -> Vec<StudioBranchSummary> {
    let raw = run_git(
        repo_dir,
        &[
            "for-each-ref",
            "--sort=-committerdate",
            "--format=%(refname:short)\t%(objectname:short)\t%(subject)",
            "refs/heads/content-studio/*",
        ],
    )
    .await
    .unwrap_or_default();

    let mut out = Vec::new();
    for line in raw.lines().take(24) {
        let mut parts = line.splitn(3, '\t');
        let Some(branch) = parts.next().map(str::trim).filter(|s| !s.is_empty()) else {
            continue;
        };
        let short_sha = parts.next().map_or(String::new(), |s| s.trim().to_owned());
        let subject = parts.next().map_or(String::new(), |s| s.trim().to_owned());
        let range = format!("{base_sha}..{branch}");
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
    file: &PreflightPrFile,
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
            },
            false,
            true,
        );
    }

    let upstream = read_git_blob_at(repo_dir, base_sha, &norm_path).await;
    let Some(upstream_text) = upstream else {
        return (
            PreflightFileReport {
                path: norm_path,
                status: "new_file".to_owned(),
                upstream_exists: false,
                detail: "New content file; does not exist on base branch.".to_owned(),
            },
            false,
            false,
        );
    };

    let norm_upstream = normalize_text_for_compare(&upstream_text);
    let norm_content = normalize_text_for_compare(&file.content);
    if norm_upstream == norm_content {
        return (
            PreflightFileReport {
                path: norm_path,
                status: "unchanged".to_owned(),
                upstream_exists: true,
                detail: "Matches base branch verbatim.".to_owned(),
            },
            false,
            false,
        );
    }

    if let Some(ref baseline) = file.baseline_content
        && !baseline.trim().is_empty()
    {
        let norm_baseline = normalize_text_for_compare(baseline);
        if norm_baseline != norm_upstream {
            return (
                PreflightFileReport {
                    path: norm_path,
                    status: "upstream_drift".to_owned(),
                    upstream_exists: true,
                    detail: "Base branch file changed since baseline was loaded; reload or merge before submitting PR.".to_owned(),
                },
                true,
                false,
            );
        }
    }

    (
        PreflightFileReport {
            path: norm_path,
            status: "clean".to_owned(),
            upstream_exists: true,
            detail: "Clean edit against current base branch.".to_owned(),
        },
        false,
        false,
    )
}

/// `POST /api/content-studio/preflight` — read-only drift, conflict, and branch
/// monitor check comparing staged files against `base_branch` without creating
/// a worktree or mutating git state.
pub(crate) async fn preflight_content_pr(
    State(state): State<AppState>,
    headers: HeaderMap,
    Json(req): Json<PreflightContentPrReq>,
) -> Response {
    let repo_dir = match authorize_request(&state, &headers) {
        Ok(dir) => dir,
        Err((status, msg)) => return err_json(status, msg),
    };

    if req.files.len() > MAX_PR_FILES {
        return err_json(
            StatusCode::BAD_REQUEST,
            "Too many files in preflight request (maximum 32).",
        );
    }

    let explicit_base = req
        .base_branch
        .as_deref()
        .is_some_and(|s| !s.trim().is_empty());
    let base_branch_raw = req
        .base_branch
        .as_deref()
        .filter(|s| !s.trim().is_empty())
        .unwrap_or(state.config.content_studio_pr_base_branch.as_str());
    let base_branch = match validate_ref_name(base_branch_raw) {
        Ok(b) => b,
        Err(msg) => return err_json(StatusCode::BAD_REQUEST, &msg),
    };

    let base_sha = match run_git(
        &repo_dir,
        &[
            "rev-parse",
            "--verify",
            &format!("{base_branch}^{{commit}}"),
        ],
    )
    .await
    {
        Ok(sha) => sha,
        Err(err) if explicit_base => {
            return err_json(
                StatusCode::BAD_REQUEST,
                &format!("Cannot resolve base branch `{base_branch}`: {err}"),
            );
        }
        Err(_) => match run_git(&repo_dir, &["rev-parse", "HEAD"]).await {
            Ok(sha) => sha,
            Err(err) => return err_json(StatusCode::INTERNAL_SERVER_ERROR, &err),
        },
    };

    let mut reports = Vec::with_capacity(req.files.len());
    let mut seen_paths = BTreeSet::new();
    let mut has_conflicts = false;
    let mut has_errors = false;
    for file in &req.files {
        if let Ok(norm_path) = normalize_allowlisted_path(&file.path)
            && !seen_paths.insert(norm_path.clone())
        {
            has_errors = true;
            reports.push(PreflightFileReport {
                path: norm_path.clone(),
                status: "invalid".to_owned(),
                upstream_exists: false,
                detail: format!("Duplicate path in preflight submission: `{norm_path}`."),
            });
            continue;
        }
        let (rep, conflict, invalid) = evaluate_preflight_file(&repo_dir, &base_sha, file).await;
        has_conflicts |= conflict;
        has_errors |= invalid;
        reports.push(rep);
    }

    let studio_branches = list_studio_branch_summaries(&repo_dir, &base_sha).await;
    let short_base = base_sha.get(..12).unwrap_or(&base_sha).to_owned();

    (
        StatusCode::OK,
        Json(PreflightContentPrResp {
            ok: !has_errors && !has_conflicts,
            base_branch,
            base_sha: short_base,
            has_conflicts,
            has_errors,
            files: reports,
            studio_branches,
        }),
    )
        .into_response()
}
