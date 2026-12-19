//! Integration tests for the opt-in Content Studio source-tree & PR coordinator
//! (`/api/content-studio/repo-status` and `/api/content-studio/pr`).

mod common;

use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::Arc;
use std::sync::atomic::{AtomicU64, Ordering};

use common::{MockWebHooks, spawn_server, test_config};
use reqwest::StatusCode;
use serde_json::{Value, json};

static TEMP_REPO_SEQ: AtomicU64 = AtomicU64::new(1);

struct TempGitRepo {
    dir: PathBuf,
}

impl TempGitRepo {
    fn create() -> Self {
        let seq = TEMP_REPO_SEQ.fetch_add(1, Ordering::Relaxed);
        let dir = std::env::temp_dir().join(format!(
            "rustmush-content-pr-test-{}-{seq}",
            std::process::id()
        ));
        let _ = std::fs::remove_dir_all(&dir);
        std::fs::create_dir_all(dir.join("crates/tacsim/content/units")).expect("mkdir units");
        std::fs::create_dir_all(dir.join("crates/mush-pixel/looks")).expect("mkdir looks");
        std::fs::write(
            dir.join("crates/tacsim/content/units/dray.json"),
            "{\n  \"label\": \"Dray\"\n}\n",
        )
        .expect("write initial dray.json");

        run_git(&dir, &["init", "-b", "main"]);
        run_git(&dir, &["config", "user.name", "Test Author"]);
        run_git(&dir, &["config", "user.email", "test@rustmush.local"]);
        run_git(&dir, &["add", "."]);
        run_git(&dir, &["commit", "-m", "initial content"]);
        Self { dir }
    }
}

impl Drop for TempGitRepo {
    fn drop(&mut self) {
        let _ = std::fs::remove_dir_all(&self.dir);
    }
}

fn run_git(dir: &Path, args: &[&str]) -> String {
    let out = Command::new("git")
        .args(args)
        .current_dir(dir)
        .env("GIT_TERMINAL_PROMPT", "0")
        .output()
        .expect("run git");
    assert!(
        out.status.success(),
        "git {} failed: {}",
        args.join(" "),
        String::from_utf8_lossy(&out.stderr)
    );
    String::from_utf8_lossy(&out.stdout).trim().to_owned()
}

#[tokio::test]
async fn content_pr_coordinator_disabled_by_default() {
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    let status_resp = client
        .get(format!("http://{addr}/api/content-studio/repo-status"))
        .send()
        .await
        .expect("repo-status");
    assert_eq!(status_resp.status(), StatusCode::OK);
    let body: Value = status_resp.json().await.expect("json");
    assert_eq!(body["enabled"], json!(false));

    let pr_resp = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .json(&json!({
            "branch_slug": "test",
            "title": "test",
            "files": [{ "path": "units/dray.json", "content": "{}" }]
        }))
        .send()
        .await
        .expect("submit pr");
    assert_eq!(pr_resp.status(), StatusCode::SERVICE_UNAVAILABLE);
}

#[tokio::test]
async fn content_pr_coordinator_enforces_auth_allowlist_dry_run_and_isolated_commit() {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some("studio-secret-token-42".to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    cfg.content_studio_pr_push = false;
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // 1. Missing / wrong token rejected with 401
    let unauth = client
        .get(format!("http://{addr}/api/content-studio/repo-status"))
        .send()
        .await
        .expect("unauth repo-status");
    assert_eq!(unauth.status(), StatusCode::UNAUTHORIZED);

    let wrong_tok = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("wrong-token")
        .json(&json!({
            "branch_slug": "bad",
            "files": [{ "path": "units/dray.json", "content": "{}" }]
        }))
        .send()
        .await
        .expect("wrong token");
    assert_eq!(wrong_tok.status(), StatusCode::UNAUTHORIZED);

    // 2. Authorized repo-status returns enabled metadata
    let ok_status = client
        .get(format!("http://{addr}/api/content-studio/repo-status"))
        .bearer_auth("studio-secret-token-42")
        .send()
        .await
        .expect("ok repo-status");
    assert_eq!(ok_status.status(), StatusCode::OK);
    let status_json: Value = ok_status.json().await.expect("status json");
    assert_eq!(status_json["enabled"], json!(true));
    assert_eq!(status_json["base_branch"], json!("main"));
    assert!(
        status_json["head_sha"]
            .as_str()
            .is_some_and(|s| !s.is_empty())
    );

    // 3. Traversal, non-allowlisted paths, and invalid JSON are refused with 400
    for bad_req in [
        json!({ "files": [{ "path": "../Cargo.toml", "content": "{}" }] }),
        json!({ "files": [{ "path": "crates/tacsim/src/lib.rs", "content": "fn main() {}" }] }),
        json!({ "files": [{ "path": "crates/tacsim/content/../src/lib.rs", "content": "{}" }] }),
        json!({ "files": [{ "path": "units/dray.json", "content": "{ not valid json" }] }),
    ] {
        let resp = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth("studio-secret-token-42")
            .json(&bad_req)
            .send()
            .await
            .expect("bad req");
        assert_eq!(
            resp.status(),
            StatusCode::BAD_REQUEST,
            "expected 400 for {bad_req}"
        );
    }

    // 4. Dry-run produces unified diff without creating branches or mutating main
    let updated_dray = "{\n  \"label\": \"Dray Mk2\"\n}\n";
    let dry_resp = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("studio-secret-token-42")
        .json(&json!({
            "branch_slug": "dray-mk2",
            "title": "feat(content): upgrade Dray label",
            "dry_run": true,
            "files": [
                { "path": "units/dray.json", "content": updated_dray }
            ]
        }))
        .send()
        .await
        .expect("dry run");
    assert_eq!(dry_resp.status(), StatusCode::OK);
    let dry_json: Value = dry_resp.json().await.expect("dry json");
    assert_eq!(dry_json["ok"], json!(true));
    assert_eq!(dry_json["dry_run"], json!(true));
    assert!(dry_json["commit_sha"].is_null());
    assert_eq!(
        dry_json["files_changed"],
        json!(["crates/tacsim/content/units/dray.json"])
    );
    assert!(dry_json["diff"].as_str().is_some_and(
        |d| d.contains("-  \"label\": \"Dray\"") && d.contains("+  \"label\": \"Dray Mk2\"")
    ));
    // Main checkout remains untouched and branch was not created
    assert_eq!(run_git(&repo.dir, &["status", "--porcelain"]), "");
    assert_eq!(
        run_git(&repo.dir, &["branch", "--list", "content-studio/*"]),
        ""
    );

    // 5. Real commit creates isolated content-studio/dray-mk2 branch and keeps main clean
    let commit_resp = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("studio-secret-token-42")
        .json(&json!({
            "branch_slug": "dray-mk2",
            "title": "feat(content): upgrade Dray label",
            "body": "Authoring test from Content Studio.",
            "dry_run": false,
            "files": [
                { "path": "units/dray.json", "content": updated_dray },
                { "path": "crates/mush-pixel/looks/dray_mk2.json", "content": "{\"model\":\"freighter\"}\n" }
            ]
        }))
        .send()
        .await
        .expect("commit run");
    assert_eq!(commit_resp.status(), StatusCode::OK);
    let commit_json: Value = commit_resp.json().await.expect("commit json");
    assert_eq!(commit_json["ok"], json!(true));
    assert_eq!(commit_json["branch"], json!("content-studio/dray-mk2"));
    assert_eq!(commit_json["pushed"], json!(false));
    assert!(
        commit_json["commit_sha"]
            .as_str()
            .is_some_and(|s| s.len() >= 7)
    );

    // Host main branch and working tree remain completely clean!
    assert_eq!(
        run_git(&repo.dir, &["rev-parse", "--abbrev-ref", "HEAD"]),
        "main"
    );
    assert_eq!(run_git(&repo.dir, &["status", "--porcelain"]), "");
    // New branch contains the exact updated files
    let branch_dray = run_git(
        &repo.dir,
        &[
            "show",
            "content-studio/dray-mk2:crates/tacsim/content/units/dray.json",
        ],
    );
    assert!(branch_dray.contains("Dray Mk2"));
    let branch_look = run_git(
        &repo.dir,
        &[
            "show",
            "content-studio/dray-mk2:crates/mush-pixel/looks/dray_mk2.json",
        ],
    );
    assert!(branch_look.contains("freighter"));
}

#[tokio::test]
async fn content_pr_preflight_detects_clean_new_unchanged_upstream_drift_and_studio_branches() {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some("preflight-secret-99".to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    cfg.content_studio_pr_push = false;
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // First create one content-studio branch so the branch monitor sees it
    let commit_resp = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("preflight-secret-99")
        .json(&json!({
            "branch_slug": "station-pass",
            "title": "feat(content): station pass",
            "body": "Station pass test.",
            "dry_run": false,
            "files": [
                { "path": "units/dray.json", "content": "{\n  \"label\": \"Dray Branch\"\n}\n" }
            ]
        }))
        .send()
        .await
        .expect("commit branch");
    assert_eq!(commit_resp.status(), StatusCode::OK);

    // Run preflight with clean edit, new file, unchanged file, and drifted baseline
    let pf_resp = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("preflight-secret-99")
        .json(&json!({
            "base_branch": "main",
            "files": [
                {
                    "path": "units/dray.json",
                    "baseline_content": "{\n  \"label\": \"Stale Upstream\"\n}\n",
                    "content": "{\n  \"label\": \"Dray Local Edit\"\n}\n"
                },
                {
                    "path": "crates/mush-pixel/looks/custom.json",
                    "content": "{\n  \"label\": \"Custom\"\n}\n"
                }
            ]
        }))
        .send()
        .await
        .expect("preflight");
    assert_eq!(pf_resp.status(), StatusCode::OK);
    let pf: Value = pf_resp.json().await.expect("pf json");
    assert_eq!(pf["ok"], json!(false));
    assert_eq!(pf["has_conflicts"], json!(true));
    assert_eq!(pf["has_errors"], json!(false));
    assert_eq!(pf["files"][0]["status"], json!("upstream_drift"));
    assert_eq!(pf["files"][1]["status"], json!("new_file"));

    let branches = pf["studio_branches"].as_array().expect("studio_branches");
    assert_eq!(branches.len(), 1);
    assert_eq!(branches[0]["branch"], json!("content-studio/station-pass"));
    assert_eq!(branches[0]["ahead_of_base"], json!(1));

    // When baseline matches upstream main verbatim, status is clean and ok=true
    let clean_resp = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("preflight-secret-99")
        .json(&json!({
            "base_branch": "main",
            "files": [
                {
                    "path": "units/dray.json",
                    "baseline_content": "{\n  \"label\": \"Dray\"\n}\n",
                    "content": "{\n  \"label\": \"Dray Clean Edit\"\n}\n"
                }
            ]
        }))
        .send()
        .await
        .expect("clean preflight");
    assert_eq!(clean_resp.status(), StatusCode::OK);
    let clean: Value = clean_resp.json().await.expect("clean json");
    assert_eq!(clean["ok"], json!(true));
    assert_eq!(clean["has_conflicts"], json!(false));
    assert_eq!(clean["files"][0]["status"], json!("clean"));
}

#[tokio::test]
async fn content_pr_coordinator_accepts_large_corridor_pack_over_256kib_and_rejects_over_1mib() {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some("size-budget-token-51".to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // repo-status publishes the 1 MiB per-file budget and 32-file cap
    let status_resp = client
        .get(format!("http://{addr}/api/content-studio/repo-status"))
        .bearer_auth("size-budget-token-51")
        .send()
        .await
        .expect("repo-status");
    assert_eq!(status_resp.status(), StatusCode::OK);
    let status_json: Value = status_resp.json().await.expect("status json");
    assert_eq!(status_json["max_file_bytes"], json!(1024 * 1024));
    assert_eq!(status_json["max_pr_files"], json!(32));

    // A ~300 KiB corridor pack (larger than the legacy 256 KiB cap) succeeds in preflight & dry-run PR
    let padding_300k = "x".repeat(300 * 1024);
    let large_corridor_json = format!("{{\"note\":\"{padding_300k}\"}}\n");
    let pf_ok = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("size-budget-token-51")
        .json(&json!({
            "base_branch": "main",
            "files": [{ "path": "lane/ceres_phobos.json", "content": large_corridor_json }]
        }))
        .send()
        .await
        .expect("large preflight");
    assert_eq!(pf_ok.status(), StatusCode::OK);
    let pf_json: Value = pf_ok.json().await.expect("pf json");
    assert_eq!(pf_json["ok"], json!(true));
    assert_eq!(pf_json["files"][0]["status"], json!("new_file"));

    let dry_ok = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("size-budget-token-51")
        .json(&json!({
            "branch_slug": "corridor-edit",
            "title": "feat(content): update corridor pack",
            "dry_run": true,
            "files": [{ "path": "lane/ceres_phobos.json", "content": large_corridor_json }]
        }))
        .send()
        .await
        .expect("large dry run");
    assert_eq!(dry_ok.status(), StatusCode::OK);

    // A > 1 MiB file is rejected by both /pr (400) and /preflight (invalid)
    let padding_over_1m = "y".repeat(1024 * 1024 + 64);
    let too_large_json = format!("{{\"note\":\"{padding_over_1m}\"}}\n");
    let pr_reject = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("size-budget-token-51")
        .json(&json!({
            "branch_slug": "oversized",
            "dry_run": true,
            "files": [{ "path": "lane/ceres_phobos.json", "content": too_large_json }]
        }))
        .send()
        .await
        .expect("oversized pr");
    assert_eq!(pr_reject.status(), StatusCode::BAD_REQUEST);

    let pf_reject = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("size-budget-token-51")
        .json(&json!({
            "base_branch": "main",
            "files": [{ "path": "lane/ceres_phobos.json", "content": too_large_json }]
        }))
        .send()
        .await
        .expect("oversized preflight");
    assert_eq!(pf_reject.status(), StatusCode::OK);
    let pf_rej_json: Value = pf_reject.json().await.expect("pf reject json");
    assert_eq!(pf_rej_json["ok"], json!(false));
    assert_eq!(pf_rej_json["has_errors"], json!(true));
    assert_eq!(pf_rej_json["files"][0]["status"], json!("invalid"));
}

#[tokio::test]
async fn content_pr_coordinator_accepts_raw_rhai_and_rejects_json_mind_wrapper_or_empty_manifest_id()
 {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some("rhai-guard-token-69".to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // 1. Raw Rhai source succeeds in both /preflight and /pr
    let raw_rhai = "fn think(s) {\n  // patrol escort mind\n  trace(\"ok\");\n}\n";
    let pf_rhai = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "base_branch": "main",
            "files": [{ "path": "minds/patrol_escort.rhai", "content": raw_rhai }]
        }))
        .send()
        .await
        .expect("preflight rhai");
    assert_eq!(pf_rhai.status(), StatusCode::OK);
    let pf_rhai_json: Value = pf_rhai.json().await.expect("pf rhai json");
    assert_eq!(pf_rhai_json["ok"], json!(true));
    assert_eq!(pf_rhai_json["files"][0]["status"], json!("new_file"));

    let pr_rhai = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "branch_slug": "patrol-mind",
            "title": "feat(content): add patrol mind",
            "dry_run": false,
            "files": [{ "path": "minds/patrol_escort.rhai", "content": raw_rhai }]
        }))
        .send()
        .await
        .expect("commit rhai");
    assert_eq!(pr_rhai.status(), StatusCode::OK);
    let committed_rhai = run_git(
        &repo.dir,
        &[
            "show",
            "content-studio/patrol-mind:crates/tacsim/content/minds/patrol_escort.rhai",
        ],
    );
    assert!(committed_rhai.starts_with("fn think(s)"));

    // 2. Accidental JSON mind_script wrapper sent to a .rhai file is rejected by both /pr and /preflight
    let wrapped = "{\"kind\":\"mind_script\",\"repo_path\":\"minds/patrol_escort.rhai\",\"source\":\"fn think(s) {}\"}\n";
    let pr_bad_rhai = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "branch_slug": "bad-rhai",
            "dry_run": true,
            "files": [{ "path": "minds/patrol_escort.rhai", "content": wrapped }]
        }))
        .send()
        .await
        .expect("bad rhai pr");
    assert_eq!(pr_bad_rhai.status(), StatusCode::BAD_REQUEST);

    let pf_bad_rhai = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "base_branch": "main",
            "files": [{ "path": "minds/patrol_escort.rhai", "content": wrapped }]
        }))
        .send()
        .await
        .expect("bad rhai preflight");
    let pf_bad_json: Value = pf_bad_rhai.json().await.expect("pf bad json");
    assert_eq!(pf_bad_json["ok"], json!(false));
    assert_eq!(pf_bad_json["has_errors"], json!(true));
    assert_eq!(pf_bad_json["files"][0]["status"], json!("invalid"));

    // 3. JSON pack with empty manifest.id is rejected
    let bad_manifest = "{\"manifest\":{\"id\":\"\"},\"entries\":{}}\n";
    let pr_bad_manifest = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "branch_slug": "bad-manifest",
            "dry_run": true,
            "files": [{ "path": "units/broken.json", "content": bad_manifest }]
        }))
        .send()
        .await
        .expect("bad manifest");
    assert_eq!(pr_bad_manifest.status(), StatusCode::BAD_REQUEST);

    // 4. Duplicate paths are flagged as invalid in /preflight (matching /pr rejection)
    let valid_json = "{\"manifest\":{\"id\":\"tacsim.pack.dup\",\"version\":1},\"entries\":{}}\n";
    let pf_dup = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "base_branch": "main",
            "files": [
                { "path": "units/dup.json", "content": valid_json },
                { "path": "crates/tacsim/content/units/dup.json", "content": valid_json }
            ]
        }))
        .send()
        .await
        .expect("dup preflight");
    assert_eq!(pf_dup.status(), StatusCode::OK);
    let pf_dup_json: Value = pf_dup.json().await.expect("pf dup json");
    assert_eq!(pf_dup_json["ok"], json!(false));
    assert_eq!(pf_dup_json["has_errors"], json!(true));
    assert_eq!(pf_dup_json["files"][1]["status"], json!("invalid"));

    // 5. Non-positive manifest.version and .lock base branch are rejected; next_command escapes quotes
    let zero_ver = "{\"manifest\":{\"id\":\"tacsim.pack.zero\",\"version\":0},\"entries\":{}}\n";
    let pr_zero_ver = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "branch_slug": "zero-ver",
            "dry_run": true,
            "files": [{ "path": "units/zero.json", "content": zero_ver }]
        }))
        .send()
        .await
        .expect("zero version pr");
    assert_eq!(pr_zero_ver.status(), StatusCode::BAD_REQUEST);

    let bad_branch = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "base_branch": "main.lock",
            "files": [{ "path": "units/dup.json", "content": valid_json }]
        }))
        .send()
        .await
        .expect("bad branch preflight");
    assert_eq!(bad_branch.status(), StatusCode::BAD_REQUEST);

    let quoted_title_pr = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth("rhai-guard-token-69")
        .json(&json!({
            "branch_slug": "quoted-title",
            "title": "feat(station): update \"Ceres\" $100",
            "dry_run": true,
            "files": [{ "path": "units/dup.json", "content": valid_json }]
        }))
        .send()
        .await
        .expect("quoted title pr");
    assert_eq!(quoted_title_pr.status(), StatusCode::OK);
    let q_json: Value = quoted_title_pr.json().await.expect("quoted title json");
    let cmd = q_json["next_command"].as_str().unwrap_or("");
    assert!(!cmd.contains("\"Ceres\""));
    assert!(!cmd.contains("$100"));
}

#[tokio::test]
async fn content_pr_normalizes_crlf_guards_empty_baseline_missing_base_branch_and_rapid_collisions()
{
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some("hardening-token-102".to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // 1. Explicit nonexistent base_branch in /preflight returns 400 (instead of silently falling back to HEAD)
    let bad_base = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("hardening-token-102")
        .json(&json!({
            "base_branch": "nonexistent-base-branch",
            "files": [{ "path": "units/dray.json", "content": "{\n  \"label\": \"Dray\"\n}\n" }]
        }))
        .send()
        .await
        .expect("bad base preflight");
    assert_eq!(bad_base.status(), StatusCode::BAD_REQUEST);

    // /.hidden and .lock/ ref segments are also refused
    for bad_ref in ["feat/.hidden", "feat.lock/sub"] {
        let resp = client
            .post(format!("http://{addr}/api/content-studio/preflight"))
            .bearer_auth("hardening-token-102")
            .json(&json!({
                "base_branch": bad_ref,
                "files": [{ "path": "units/dray.json", "content": "{\n  \"label\": \"Dray\"\n}\n" }]
            }))
            .send()
            .await
            .expect("bad ref");
        assert_eq!(resp.status(), StatusCode::BAD_REQUEST, "ref={bad_ref}");
    }

    // 2. Empty baseline_content does not trigger false upstream_drift
    let empty_base_pf = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth("hardening-token-102")
        .json(&json!({
            "base_branch": "main",
            "files": [{
                "path": "units/dray.json",
                "baseline_content": "   ",
                "content": "{\n  \"label\": \"Dray Clean\"\n}\n"
            }]
        }))
        .send()
        .await
        .expect("empty baseline pf");
    assert_eq!(empty_base_pf.status(), StatusCode::OK);
    let eb_json: Value = empty_base_pf.json().await.expect("eb json");
    assert_eq!(eb_json["ok"], json!(true));
    assert_eq!(eb_json["files"][0]["status"], json!("clean"));

    // 3. CRLF line endings normalize to LF before git commit so no \r lands in committed blobs,
    // and rapid duplicate slugs within the same second resolve to distinct branches!
    let crlf_dray = "{\r\n  \"label\": \"Dray LF\"\r\n}\r\n";
    let mut created_branches = Vec::new();
    for i in 0..3 {
        let resp = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth("hardening-token-102")
            .json(&json!({
                "branch_slug": "rapid-slug",
                "title": format!("feat(content): rapid {i}\nsecond line"),
                "dry_run": false,
                "files": [{ "path": "units/dray.json", "content": crlf_dray }]
            }))
            .send()
            .await
            .expect("rapid pr");
        assert_eq!(resp.status(), StatusCode::OK, "iteration {i}");
        let body: Value = resp.json().await.expect("rapid json");
        let br = body["branch"].as_str().expect("branch").to_owned();
        created_branches.push(br);
    }
    assert_eq!(created_branches[0], "content-studio/rapid-slug");
    assert_ne!(created_branches[0], created_branches[1]);
    assert_ne!(created_branches[1], created_branches[2]);

    let committed_bytes = Command::new("git")
        .args([
            "show",
            &format!(
                "{}:crates/tacsim/content/units/dray.json",
                created_branches[0]
            ),
        ])
        .current_dir(&repo.dir)
        .output()
        .expect("git show");
    assert!(committed_bytes.status.success());
    assert!(
        !committed_bytes.stdout.contains(&b'\r'),
        "committed blob must contain normalized LF, not CRLF"
    );
    let subject = run_git(
        &repo.dir,
        &["log", "-1", "--format=%s", &created_branches[0]],
    );
    assert_eq!(subject, "feat(content): rapid 0 second line");
}
