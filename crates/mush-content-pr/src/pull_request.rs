//! A studio's set, compared with the base branch, committed to a branch of its own, and offered as a
//! pull request.
//!
//! - **Strict path allowlist**: writes are permitted ONLY under `crates/tacsim/content/` and
//!   `crates/mush-pixel/looks/` with `.json` or `.rhai` extensions, no traversal (`..`), no
//!   backslashes, no symlinks, and valid JSON syntax for every `.json` file.
//! - **Isolated worktree**: a commit is made inside a temporary `git worktree` of its own, so the
//!   checkout is never dirtied. It is removed when the step ends. A run that is stopped before that
//!   leaves it behind, and the next run removes it ([`remove_leftover_worktrees`]).
//!
//! A client reads only the values of a JSON file, so the text it sends has lost the layout of the
//! repository's. Its values are applied to the text on the base branch (`content_text`), and only
//! the lines that they change move.

use std::collections::{BTreeMap, BTreeSet};
use std::path::{Path, PathBuf};
use std::time::{Duration, SystemTime, UNIX_EPOCH};

use serde::{Deserialize, Serialize};
use sha2::{Digest as _, Sha256};
use tokio::process::Command;

use crate::bundle::ContentBundle;
use mush_content::shipped::{Recorded, Shipped};

use crate::content_text::{client_canonical_json, patch_json_text, replace_json_string};

/// Timeout for local git subprocesses (`rev-parse`, `worktree`, `add`, `diff`, `commit`).
const LOCAL_GIT_TIMEOUT: Duration = Duration::from_secs(20);

/// Timeout for network-bound subprocesses (`git fetch`, `git push`, `gh pr create`).
const REMOTE_CMD_TIMEOUT: Duration = Duration::from_secs(60);

/// How long a fetch waits for another run that writes the same branches.
const FETCH_AGAIN_AFTER: Duration = Duration::from_secs(1);

/// Maximum UTF-8 bytes per staged content file (1 MiB — comfortably covers
/// `crates/tacsim/content/lane/ceres_phobos.json` and arena terrain drafts).
const MAX_FILE_BYTES: usize = 1024 * 1024;

/// Maximum unified diff bytes in an answer (256 KiB).
const MAX_DIFF_RESPONSE_BYTES: usize = 256 * 1024;

/// The most studio branches that an answer lists.
const MAX_STUDIO_BRANCHES: usize = 24;

/// Allowed repository-relative path prefixes for Content Studio edits.
pub(crate) const ALLOWED_PREFIXES: [&str; 2] =
    ["crates/tacsim/content/", "crates/mush-pixel/looks/"];

/// Allowed file extensions for Content Studio edits.
const ALLOWED_EXTENSIONS: [&str; 2] = [".json", ".rhai"];

/// The start of a worktree folder's name. The id of the process that made it comes next.
const WORKTREE_PREFIX: &str = "rustmush-cs-pr-";

/// Brings the studio branches of `origin` here, for a fetch that also names the base branch.
const STUDIO_BRANCHES_REFSPEC: &str =
    "+refs/heads/content-studio/*:refs/remotes/origin/content-studio/*";

/// What to do with a bundle.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Step {
    /// Compare each file with the base branch, and commit nothing.
    Preflight,
    /// Say what a commit would change, and commit nothing.
    DryRun,
    /// Commit to a new branch of the checkout.
    Commit,
    /// Commit, push the branch and open the pull request.
    Push,
}

/// The reply to a step, as both studio clients read it. A refusal has an `error`.
pub struct Answer {
    pub ok: bool,
    pub body: serde_json::Value,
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

/// One staged file and the text its author started from.
#[derive(Deserialize)]
pub(crate) struct BaselinedPrFile {
    pub(crate) path: String,
    #[serde(default)]
    baseline_content: Option<String>,
    #[serde(default)]
    baseline_sha256: Option<String>,
    pub(crate) content: String,
}

impl BaselinedPrFile {
    pub(crate) fn has_baseline(&self) -> bool {
        self.baseline_hash().is_some() || self.baseline_text().is_some()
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
pub(crate) struct PreflightFileReport {
    path: String,
    status: String,
    upstream_exists: bool,
    pub(crate) detail: String,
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
struct Refusal {
    message: String,
    files: Vec<PreflightFileReport>,
}

impl From<String> for Refusal {
    fn from(message: String) -> Self {
        Self {
            message,
            files: Vec::new(),
        }
    }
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

/// The repository path of a content file, which is taken in its one plain spelling only. The path is
/// the key of the file's pin and is compared as text, so a second spelling of a name would pass the rules
/// that hold for the first.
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

    if normalized.eq_ignore_ascii_case(SHIPPED_PATH) {
        return Err(format!(
            "`{normalized}` is written when a set is applied, so leave it out"
        ));
    }

    // Windows drops the dot at the end of a folder's name.
    let plain = |name: &str| {
        !name.is_empty()
            && !name.starts_with('.')
            && !name.ends_with('.')
            && name
                .bytes()
                .all(|b| b.is_ascii_alphanumeric() || matches!(b, b'_' | b'-' | b'.'))
    };
    if !normalized.split('/').all(plain) {
        return Err(format!(
            "`{normalized}` is not a plain path: each name in it is of letters, digits, `_`, `-` and `.`, with no dot at its start or end"
        ));
    }

    Ok(normalized)
}

/// Why `path` cannot stand beside the paths in `there`: it writes the name of a file or a folder in other
/// capitals. For Windows and macOS the two are one file.
pub(crate) fn other_case<'a>(
    path: &str,
    there: impl IntoIterator<Item = &'a String>,
) -> Option<String> {
    there.into_iter().find_map(|held| {
        let (name, held) = path
            .split('/')
            .zip(held.split('/'))
            .find(|(name, held)| name != held)?;
        name.eq_ignore_ascii_case(held).then(|| {
            format!("it writes `{name}` where `{held}` is there. Write the name as it is there.")
        })
    })
}

/// The repository path of each file, once all of them may be written as they are.
pub(crate) fn validated_paths(files: &[BaselinedPrFile]) -> Result<Vec<String>, String> {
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
    for path in &paths {
        if let Some(fault) = other_case(path, &paths) {
            return Err(format!("`{path}`: {fault}"));
        }
    }
    Ok(paths)
}

/// Where `rel_path` is under `root`. A link on the way may lead out of `root`, so any is refused.
pub(crate) fn destination_under(root: &Path, rel_path: &str) -> Result<PathBuf, String> {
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

pub(crate) fn sha256_hex(bytes: &[u8]) -> String {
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
        let mut fetched = run_git_with_timeout(repo_dir, &fetch, REMOTE_CMD_TIMEOUT).await;
        // Another run may fetch into the same checkout at this moment, and is done with it soon. The words
        // depend on the version of git.
        if fetched.as_ref().is_err_and(|err| {
            ["cannot lock ref", "fetching ref "]
                .iter()
                .any(|words| err.contains(words))
        }) {
            tokio::time::sleep(FETCH_AGAIN_AFTER).await;
            fetched = run_git_with_timeout(repo_dir, &fetch, REMOTE_CMD_TIMEOUT).await;
        }
        if let Err(err) = fetched {
            stale = Some(format!(
                "`{base_branch}` could not be fetched from origin, so its commit may be old: {err}"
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

/// Remove the worktrees that a stopped run left. They are those that the checkout knows under the
/// name that [`pull_request`] gives, and whose process is gone: another run may be at work in the same
/// checkout.
async fn remove_leftover_worktrees(repo_dir: &Path) {
    let listed = run_git(repo_dir, &["worktree", "list", "--porcelain"])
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
        cleanup_worktree(repo_dir, path).await;
    }
}

/// Do `step` with the text of a studio's bundle, in the checkout at `repo_dir`.
pub async fn run(step: Step, bundle: &str, repo_dir: &Path) -> Answer {
    let (ok, mut body) = match answer(step, bundle, repo_dir).await {
        Ok(body) => (true, body),
        Err(Refusal { message, files }) => (
            false,
            serde_json::json!({ "error": message, "files": files }),
        ),
    };
    // A client shows an answer only beside the files that it is about.
    if let (Some(body), Ok(bundle)) = (body.as_object_mut(), ContentBundle::parse(bundle)) {
        body.insert(
            "files_sha256".to_owned(),
            files_sha256(&bundle.files).into(),
        );
    }
    Answer { ok, body }
}

async fn answer(step: Step, bundle: &str, repo_dir: &Path) -> Result<serde_json::Value, Refusal> {
    let bundle = ContentBundle::parse(bundle)?;
    let json = if step == Step::Preflight {
        serde_json::to_value(preflight(&bundle, repo_dir).await?)
    } else {
        remove_leftover_worktrees(repo_dir).await;
        serde_json::to_value(pull_request(step, &bundle, repo_dir).await?)
    };
    json.map_err(|err| format!("The answer cannot be written: {err}").into())
}

/// What an answer says of the files that it is about, so that a client can tell them from others. Both
/// studio clients compute the same.
fn files_sha256(files: &[BaselinedPrFile]) -> String {
    let rows: String = files
        .iter()
        .map(|file| format!("{}\n{}\n", file.path, sha256_hex(file.content.as_bytes())))
        .collect();
    sha256_hex(rows.as_bytes())
}

/// The commit that `bundle` is for, and why it may be old.
async fn base_of(
    bundle: &ContentBundle,
    repo_dir: &Path,
) -> Result<(String, String, Option<String>), String> {
    let wanted = bundle.base_branch.trim();
    let base_branch = validate_ref_name(if wanted.is_empty() { "main" } else { wanted })?;
    let (base_sha, base_stale) = fetch_base_sha(repo_dir, &base_branch)
        .await
        .map_err(|err| format!("Cannot resolve base branch `{base_branch}`: {err}"))?;
    Ok((base_branch, base_sha, base_stale))
}

/// Apply the files of `bundle` in a temporary worktree, and commit, push and offer them as far as `step`
/// says.
async fn pull_request(
    step: Step,
    bundle: &ContentBundle,
    repo_dir: &Path,
) -> Result<SubmitContentPrResp, Refusal> {
    let author = author_name(&bundle.author)?;
    let paths = validated_paths(&bundle.files)?;
    let (base_branch, base_sha, base_stale) = base_of(bundle, repo_dir).await?;
    let base = Base {
        branch: base_branch,
        sha: base_sha,
    };
    let answered = async {
        let (files, mut notes) = files_to_commit(bundle, paths, &base, repo_dir).await?;
        notes.extend(base_stale.clone());
        let message = Message::of(bundle, &author, files.len());
        // The same slug may be taken by a branch that is only on origin, by one that is only here, or by
        // a run at this moment, so every branch gets a suffix of its own.
        let slug = sanitize_branch_slug(
            Some(bundle.branch.trim())
                .map(|name| name.strip_prefix("content-studio/").unwrap_or(name))
                .filter(|name| !name.is_empty())
                .unwrap_or(&bundle.title),
        );
        let branch = format!("content-studio/{slug}-{}", random_hex_suffix(4));

        // An unpredictable folder of its own, so the checkout is never dirtied (B-146).
        let worktree_dir = std::env::temp_dir().join(format!(
            "{WORKTREE_PREFIX}{}-{}",
            std::process::id(),
            random_hex_suffix(8)
        ));
        let result = async {
            run_git(
                repo_dir,
                &[
                    "worktree",
                    "add",
                    "--detach",
                    &worktree_dir.to_string_lossy(),
                    &base.sha,
                ],
            )
            .await
            .map_err(|err| format!("Failed to create isolated git worktree: {err}"))?;
            apply_in_worktree(
                step,
                repo_dir,
                &worktree_dir,
                &branch,
                &base,
                &message,
                &files,
            )
            .await
        }
        .await;
        cleanup_worktree(repo_dir, &worktree_dir).await;
        let mut reply = result?;
        reply.notes = notes;
        // Once it is on origin, the local branch is of no use, and they would pile up (B-146).
        if reply.pushed {
            let _ = run_git(repo_dir, &["branch", "-D", &reply.branch]).await;
        }
        Ok(reply)
    }
    .await;
    answered.map_err(|mut refusal: Refusal| {
        // What is refused here is refused by the commit that may be old.
        if let Some(age) = &base_stale {
            refusal.message = format!("{} {age}", refusal.message);
        }
        refusal
    })
}

/// The path and the text of each file to commit, the data file with the pins among them, and what the
/// author should know. The error is the first reason to refuse them.
async fn files_to_commit(
    bundle: &ContentBundle,
    paths: Vec<String>,
    base: &Base,
    repo_dir: &Path,
) -> Result<(Vec<(String, String)>, Vec<String>), Refusal> {
    let files = &bundle.files;
    let there = content_paths_at(repo_dir, &base.sha).await?;
    for path in &paths {
        if let Some(fault) = other_case(path, &there) {
            return Err(format!("`{path}`: {fault}").into());
        }
    }
    let base_texts = read_base_texts(repo_dir, &base.sha, files).await;
    // A file takes every value that its author sent, so an author who started from an older copy
    // would take back whatever changed there since. A dry run is held to the same rule: it must
    // not promise a pull request that the real run refuses.
    refuse_stale_files(repo_dir, base, files, &paths, &base_texts).await?;
    if let Some(msg) = first_pack_refusal(files, &paths, &base_texts) {
        return Err(msg.into());
    }
    let (texts, mut notes) = texts_to_write(files, &paths, &base_texts);
    let mut written: Vec<(String, String)> = paths.into_iter().zip(texts).collect();
    let held = read_git_blob_at(repo_dir, &base.sha, SHIPPED_PATH).await?;
    let held = held.as_deref().map(Shipped::parse).transpose()?;
    let faults = faults_of_packs(
        repo_dir,
        &base.sha,
        held.as_ref(),
        written
            .iter()
            .map(|(path, text)| (path.as_str(), text.as_str())),
    )
    .await?;
    if !faults.is_empty() {
        let lines: Vec<String> = faults
            .iter()
            .map(|(path, detail)| format!("`{path}`: {detail}"))
            .collect();
        return Err(format!("Refused: {}", lines.join(" ")).into());
    }
    if let Some(held) = held {
        let pinned = pin_files(held, &written, &base_texts)?;
        if let Some((path, reason)) = pinned.refused.first() {
            return Err(format!("`{path}`: {reason}").into());
        }
        notes.extend(pinned.notes);
        written.extend(pinned.text.map(|text| (SHIPPED_PATH.to_owned(), text)));
    }
    Ok((written, notes))
}

/// What the files of a set do to the data file that pins them.
pub(crate) struct Pinned {
    /// Its new text, when it changes.
    pub(crate) text: Option<String>,
    /// The files whose content moved without their version, each with the reason.
    pub(crate) refused: Vec<(String, String)>,
    /// What the author should know of a new file.
    pub(crate) notes: Vec<String>,
}

/// Pin the content files among `written` in the data file, which holds `before`. `base_texts` says of each
/// what was there before.
pub(crate) fn pin_files(
    before: Shipped,
    written: &[(String, String)],
    base_texts: &[BaseText],
) -> Result<Pinned, String> {
    let mut after = before.clone();
    let mut pinned = Pinned {
        text: None,
        refused: Vec::new(),
        notes: Vec::new(),
    };
    for ((path, text), base) in written.iter().zip(base_texts) {
        let Some(name) = path
            .strip_prefix(CONTENT_FOLDER)
            .filter(|name| name.ends_with(".json"))
        else {
            continue;
        };
        match after.record(name, text) {
            Ok(Recorded::Listed(list)) => pinned.notes.push(format!(
                "`{path}` is a new pack, and it joins the list `{list}` of `{SHIPPED_PATH}`, so the next build loads it."
            )),
            Ok(Recorded::Unlisted) => pinned.notes.push(format!(
                "`{path}` is a new pack that no list of `{SHIPPED_PATH}` takes. The game loads it only once a developer names it in the code."
            )),
            Ok(Recorded::NoPack) if matches!(base, Ok(None)) => pinned.notes.push(format!(
                "`{path}` is a new file and no pack, so `{SHIPPED_PATH}` does not list it. The game loads it only once a developer names it in the code."
            )),
            Ok(Recorded::Unchanged | Recorded::Moved | Recorded::Kept | Recorded::NoPack) => {}
            Err(reason) => pinned.refused.push((path.clone(), reason)),
        }
    }
    if after != before {
        pinned.text = Some(
            after
                .to_text()
                .map_err(|err| format!("`{SHIPPED_PATH}` cannot be written: {err}"))?,
        );
    }
    Ok(pinned)
}

/// The name of the person who wrote a set, as the studio knows it. It becomes text of the commit and of
/// the pull request, and never a git identity: a bundle is a file that its sender can edit. So nothing
/// stays that git or GitHub reads as an address, a mention, a link or a line of its own.
fn author_name(raw: &str) -> Result<String, String> {
    let kept: String = raw
        .chars()
        .map(|c| if c.is_control() { ' ' } else { c })
        .filter(|c| c.is_alphanumeric() || matches!(c, ' ' | '-' | '\'' | '.'))
        .collect();
    let words: Vec<&str> = kept.split_whitespace().collect();
    let name: String = words.join(" ").chars().take(MAX_AUTHOR_CHARS).collect();
    if name.is_empty() {
        return Err(
            "The set does not name who wrote it. Log in with a character, and make it again."
                .to_owned(),
        );
    }
    Ok(name)
}

/// The commit that a set starts from.
struct Base {
    branch: String,
    sha: String,
}

/// What the commit and the pull request say.
struct Message {
    title: String,
    /// The author's own words, and after them who wrote the change.
    body: String,
}

impl Message {
    fn of(bundle: &ContentBundle, author: &str, files: usize) -> Self {
        let cleaned: String = bundle
            .title
            .trim()
            .chars()
            .map(|c| if matches!(c, '\r' | '\n') { ' ' } else { c })
            .take(160)
            .collect();
        let title = if cleaned.is_empty() {
            format!("feat(content): update {files} file(s)")
        } else {
            cleaned
        };
        let words: String = bundle.body.trim().chars().take(8_192).collect();
        let words = if words.is_empty() {
            format!("Submitted from Content Studio ({files} file(s)).")
        } else {
            words
        };
        // Git reads `Co-authored-by` and its like from the last paragraph only, so this line also keeps
        // the author's words from naming a git identity.
        let body = format!("{words}\n\n{AUTHOR_LINE}{author}");
        Self { title, body }
    }
}

/// Write `files` into the worktree, and go as far as `step` says. The notes are for the caller.
async fn apply_in_worktree(
    step: Step,
    repo_dir: &Path,
    worktree_dir: &Path,
    branch: &str,
    base: &Base,
    message: &Message,
    files: &[(String, String)],
) -> Result<SubmitContentPrResp, String> {
    let Message { title, body } = message;
    let mut add_args = vec!["add", "--"];
    for (rel_path, content) in files {
        let dest = destination_under(worktree_dir, rel_path)?;
        if let Some(parent) = dest.parent() {
            tokio::fs::create_dir_all(parent)
                .await
                .map_err(|e| format!("Failed to prepare parent directory for `{rel_path}`: {e}"))?;
        }
        tokio::fs::write(&dest, content.as_bytes())
            .await
            .map_err(|e| format!("Failed to write `{rel_path}`: {e}"))?;
        add_args.push(rel_path.as_str());
    }
    run_git(worktree_dir, &add_args).await?;

    let changed_out = run_git(worktree_dir, &["diff", "--cached", "--name-only"]).await?;
    let files_changed: Vec<String> = changed_out
        .lines()
        .map(str::trim)
        .filter(|s| !s.is_empty())
        .map(str::to_owned)
        .collect();

    let raw_diff = run_git(worktree_dir, &["diff", "--cached", "--no-color"]).await?;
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
        shell_single_quote(&base.branch),
        shell_single_quote(branch),
        shell_single_quote(title),
    );
    let mut reply = SubmitContentPrResp {
        ok: true,
        dry_run: step == Step::DryRun,
        branch: branch.to_owned(),
        base_branch: base.branch.clone(),
        base_sha: base.sha.clone(),
        commit_sha: None,
        files_changed,
        diff,
        diff_truncated,
        pushed: false,
        pr_url: None,
        pr_error: None,
        next_command: format!(
            "git push -u origin {} && {pr_command}",
            shell_single_quote(branch)
        ),
        notes: Vec::new(),
    };
    if step == Step::DryRun {
        return Ok(reply);
    }
    if reply.files_changed.is_empty() {
        return Err("No changes detected relative to base branch; nothing to commit.".to_owned());
    }

    run_git(worktree_dir, &["checkout", "-b", branch]).await?;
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
    .await?;
    reply.commit_sha = Some(run_git(worktree_dir, &["rev-parse", "HEAD"]).await?);
    if step != Step::Push {
        return Ok(reply);
    }

    run_git_with_timeout(
        worktree_dir,
        &["push", "-u", "origin", branch],
        REMOTE_CMD_TIMEOUT,
    )
    .await
    .map_err(|e| format!("git push failed: {e}"))?;
    reply.pushed = true;

    // The branch is on origin from here on, so nothing below may fail the run.
    let opened = if gh_is_available(repo_dir).await {
        let mut gh_cmd = Command::new("gh");
        gh_cmd
            .args(["pr", "create", "--base", &base.branch, "--head", branch])
            .args(["--title", title, "--body", body])
            .current_dir(worktree_dir);
        open_pull_request(gh_cmd, REMOTE_CMD_TIMEOUT).await
    } else {
        Err("there is no `gh` command".to_owned())
    };
    match opened {
        Ok(url) => {
            reply.pr_url = Some(url);
            reply.next_command = String::new();
        }
        Err(err) => {
            reply.pr_error = Some(err);
            reply.next_command = pr_command;
        }
    }
    Ok(reply)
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

/// Where the content files of the game are.
const CONTENT_FOLDER: &str = "crates/tacsim/content/";

/// The data file that pins them. A set never holds it: it changes with the files that it is about.
pub(crate) const SHIPPED_PATH: &str = "crates/tacsim/content/shipped.json";

/// What stands before the author's name in a commit and in a pull request.
pub(crate) const AUTHOR_LINE: &str = "Written in the Content Studio by: ";

/// The most characters of an author's name that stay.
const MAX_AUTHOR_CHARS: usize = 64;

/// What the base branch holds of one file: `None` when it has no such file.
pub(crate) type BaseText = Result<Option<String>, String>;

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

/// The path of each file at `rev` that a set may change.
async fn content_paths_at(repo_dir: &Path, rev: &str) -> Result<Vec<String>, String> {
    let mut args = vec!["ls-tree", "-r", "--name-only", rev, "--"];
    args.extend(ALLOWED_PREFIXES);
    let listed = run_git(repo_dir, &args).await?;
    Ok(listed.lines().map(str::to_owned).collect())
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
pub(crate) fn first_pack_refusal(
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
pub(crate) fn texts_to_write(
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
    base: &Base,
    files: &[BaselinedPrFile],
    paths: &[String],
    base_texts: &[BaseText],
) -> Result<(), Refusal> {
    let mut stale = Vec::new();
    for ((file, norm_path), text) in files.iter().zip(paths).zip(base_texts) {
        let (report, conflict, invalid) =
            compare_file_with_base(repo_dir, &base.sha, norm_path.clone(), file, text).await;
        if invalid {
            return Err(format!("File `{norm_path}`: {}", report.detail).into());
        }
        if conflict {
            stale.push(report);
        }
    }
    if stale.is_empty() {
        return Ok(());
    }
    Err(Refusal {
        message: stale_message(&stale, &format!("on `{}`", base.branch)),
        files: stale,
    })
}

pub(crate) fn stale_message(stale: &[PreflightFileReport], place: &str) -> String {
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
            "the checkout is a shallow clone, so it cannot show whether the file was deleted; it needs full history"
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
pub(crate) fn compare_file_with_text(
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

    let drift = if let Some(clean_hash) = file.baseline_hash() {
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

/// A pack and the path of its file.
type PlacedPack = (String, PackPins);

/// Each content pack at `rev`.
async fn packs_at(repo_dir: &Path, rev: &str) -> Result<Vec<PlacedPack>, String> {
    let listed = run_git(
        repo_dir,
        &["ls-tree", "-r", "--name-only", rev, "--", "crates"],
    )
    .await?;
    let paths: Vec<&str> = listed
        .lines()
        .filter(|path| path.contains("/content/") && path.ends_with(".json"))
        .collect();
    let mut packs = Vec::new();
    // One `git show` prints many files, one after the other. Windows limits the length of a command.
    for paths in paths.chunks(100) {
        let blobs: Vec<String> = paths.iter().map(|path| format!("{rev}:{path}")).collect();
        let mut args = vec!["show"];
        args.extend(blobs.iter().map(String::as_str));
        let texts = run_git(repo_dir, &args).await?;
        let docs: Vec<serde_json::Value> = serde_json::Deserializer::from_str(&texts)
            .into_iter()
            .collect::<Result<_, _>>()
            .map_err(|err| format!("a content file there is not JSON: {err}"))?;
        if docs.len() != paths.len() {
            return Err("a content file there does not hold one JSON document".to_owned());
        }
        packs.extend(
            paths
                .iter()
                .zip(&docs)
                .filter_map(|(path, doc)| Some(((*path).to_owned(), pack_pins(doc)?))),
        );
    }
    Ok(packs)
}

/// The newest file of each pack, by its id. An older version that is kept beside it does not count.
fn newest_of(packs: &[PlacedPack]) -> BTreeMap<&str, &PlacedPack> {
    let mut newest: BTreeMap<&str, &PlacedPack> = BTreeMap::new();
    for placed in packs {
        let held = newest.entry(&placed.1.id).or_insert(placed);
        if placed.1.version > held.1.version {
            *held = placed;
        }
    }
    newest
}

/// For each submitted path, why the game would not load with it: a pin on a version that would be in no
/// file, a pack of the base branch that pins the version before it, or an id that another file has. A
/// client cannot judge this: it knows the packs that the game server was built with or holds as a trial, and
/// the base branch may have others. `held` has the pins of the base branch.
async fn faults_of_packs(
    repo_dir: &Path,
    base_sha: &str,
    held: Option<&Shipped>,
    files: impl Iterator<Item = (&str, &str)>,
) -> Result<BTreeMap<String, String>, String> {
    let mut sent: Vec<PlacedPack> = Vec::new();
    let mut kept = BTreeSet::new();
    for (path, content) in files {
        let doc = serde_json::from_str(content).ok();
        let Some(pack) = doc.as_ref().and_then(pack_pins) else {
            continue;
        };
        let is_kept = path
            .strip_prefix(CONTENT_FOLDER)
            .zip(held)
            .is_some_and(|(name, held)| held.is_kept(name, content));
        if is_kept {
            kept.insert(path.to_owned());
        }
        sent.push((path.to_owned(), pack));
    }
    if sent.is_empty() {
        return Ok(BTreeMap::new());
    }
    let there = packs_at(repo_dir, base_sha)
        .await
        .map_err(|err| format!("Cannot compare the packs with the base branch: {err}."))?;
    let (submitted, base) = (newest_of(&sent), newest_of(&there));
    let mut faults: BTreeMap<String, Vec<String>> = BTreeMap::new();
    for (path, pack) in &sent {
        let same_id = |(_, other): &&PlacedPack| other.id == pack.id;
        if kept.contains(path) || there.iter().filter(same_id).any(|(at, _)| at == path) {
            continue;
        }
        // A copy that is kept is no second pack, on either side.
        let other = there
            .iter()
            .chain(&sent)
            .filter(same_id)
            .find(|(at, _)| at != path && !kept.contains(at));
        if let Some((other, _)) = other {
            faults.entry(path.clone()).or_default().push(format!(
                "Has the id {}, which `{other}` has too, and the game does not load two packs of one id. Edit that file, or give this pack an id of its own. An old version is kept only of a text that the base branch ships or shipped.",
                pack.id
            ));
        }
    }
    for (path, pack) in submitted.values() {
        let before = base.get(pack.id.as_str()).map(|(_, held)| held.version);
        if before.is_some_and(|newest| newest > pack.version) {
            continue;
        }
        let wrong: Vec<String> = pack
            .pins
            .iter()
            .filter_map(|(pin, wanted)| {
                let (held, place) = match submitted.get(pin.as_str()) {
                    Some((_, pack)) => (Some(&pack.version), "this pull request"),
                    None => (
                        base.get(pin.as_str()).map(|(_, pack)| &pack.version),
                        "the base branch",
                    ),
                };
                match held {
                    Some(held) if held == wanted => None,
                    Some(held) => Some(format!("{pin}@{wanted}, but {place} has version {held}")),
                    None => Some(format!("{pin}@{wanted}, but {place} has no such pack")),
                }
            })
            .collect();
        if !wrong.is_empty() {
            faults.entry(path.clone()).or_default().push(format!(
                "Pins {}. Pin the version that is there, or add the pinned pack to this pull request.",
                wrong.join("; ")
            ));
        }
        // A pin that was wrong before is not this set's doing.
        if before.is_none_or(|version| version == pack.version) {
            continue;
        }
        let left: Vec<String> = base
            .values()
            .filter(|(_, other)| {
                submitted
                    .get(other.id.as_str())
                    .is_none_or(|(_, sent)| sent.version < other.version)
            })
            .flat_map(|(at, other)| other.pins.iter().map(move |pin| (at, pin)))
            .filter(|(_, (pin, wanted))| *pin == pack.id && *wanted != pack.version)
            .map(|(at, (pin, wanted))| format!("`{at}` pins {pin}@{wanted}"))
            .collect();
        if !left.is_empty() {
            faults.entry(path.clone()).or_default().push(format!(
                "Has version {}, and on the base branch {}. Add each of them to this pull request with the new pin.",
                pack.version,
                left.join("; ")
            ));
        }
    }
    Ok(faults
        .into_iter()
        .map(|(path, reasons)| (path, reasons.join(" ")))
        .collect())
}

/// Compare the files of `bundle` with the base branch, without a worktree and without a commit.
async fn preflight(
    bundle: &ContentBundle,
    repo_dir: &Path,
) -> Result<PreflightContentPrResp, String> {
    let files = &bundle.files;
    let (base_branch, base_sha, base_stale) = base_of(bundle, repo_dir).await?;
    let base_texts = read_base_texts(repo_dir, &base_sha, files).await;
    let mut reports = Vec::with_capacity(files.len());
    let mut seen_paths = BTreeSet::new();
    let mut has_conflicts = false;
    let mut has_errors = false;
    for (file, base) in files.iter().zip(&base_texts) {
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
            evaluate_preflight_file(repo_dir, &base_sha, file, base).await;
        has_conflicts |= conflict;
        has_errors |= invalid;
        reports.push(rep);
    }
    // The author hears of the change on the base branch first. What else is wrong may come from it.
    let mut after_drift = BTreeSet::new();
    for (idx, (file, base)) in files.iter().zip(&base_texts).enumerate() {
        let drifted = |at: usize| {
            reports
                .get(at)
                .is_some_and(|rep| rep.status == "upstream_drift")
        };
        if drifted(idx) || kept_from(file, files).is_some_and(drifted) {
            after_drift.insert(idx);
            continue;
        }
        if reports.get(idx).is_none_or(|rep| rep.status == "invalid") {
            continue;
        }
        if let Some(rep) = reports.get_mut(idx)
            && let Some(msg) = pack_refusal(&rep.path, file, base, files, &base_texts)
        {
            has_errors = true;
            "invalid".clone_into(&mut rep.status);
            rep.detail = msg;
        }
    }

    let submitted = reports
        .iter()
        .zip(files)
        .map(|(report, file)| (report.path.as_str(), file.content.as_str()));
    let held = read_git_blob_at(repo_dir, &base_sha, SHIPPED_PATH).await?;
    let held = held.as_deref().map(Shipped::parse).transpose()?;
    let mut faults = faults_of_packs(repo_dir, &base_sha, held.as_ref(), submitted).await?;
    let mut there = content_paths_at(repo_dir, &base_sha).await?;
    there.extend(reports.iter().map(|report| report.path.clone()));
    for report in &reports {
        if let Some(fault) = other_case(&report.path, &there) {
            faults.insert(report.path.clone(), fault);
        }
    }
    if let Some(held) = held {
        let paths: Vec<String> = reports.iter().map(|report| report.path.clone()).collect();
        let (texts, _) = texts_to_write(files, &paths, &base_texts);
        let written: Vec<(String, String)> = paths.into_iter().zip(texts).collect();
        for (path, reason) in pin_files(held, &written, &base_texts)?.refused {
            faults.entry(path).or_insert(reason);
        }
    }
    for (idx, report) in reports.iter_mut().enumerate() {
        if let Some(detail) = faults.get(&report.path)
            && report.status != "invalid"
            && !after_drift.contains(&idx)
        {
            has_errors = true;
            report.status = "invalid".to_owned();
            report.detail.clone_from(detail);
        }
    }

    Ok(PreflightContentPrResp {
        ok: !has_errors && !has_conflicts,
        base_branch,
        studio_branches: list_studio_branch_summaries(repo_dir, &base_sha).await,
        base_sha: short_sha(&base_sha),
        base_stale,
        has_conflicts,
        has_errors,
        files: reports,
    })
}

#[cfg(test)]
mod tests {
    use super::*;

    fn git(args: &[&str]) -> Command {
        let mut cmd = Command::new("git");
        cmd.args(args);
        cmd
    }

    /// 53a, B-437: only a worktree that this program made in this checkout goes, and only when its process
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

        remove_leftover_worktrees(&repo).await;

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
