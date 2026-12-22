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
use sha2::{Digest as _, Sha256};

const TEST_TOKEN_1: &str = "studio-secret-token-42-padding-for-32-bytes";
const TEST_TOKEN_2: &str = "preflight-secret-99-padding-for-32-bytes-ok";
const TEST_TOKEN_3: &str = "size-budget-token-51-padding-for-32-bytes!";
const TEST_TOKEN_4: &str = "rhai-guard-token-69-padding-for-32-bytes!!";
const TEST_TOKEN_5: &str = "hardening-token-102-padding-for-32-bytes!!";
const TEST_TOKEN_6: &str = "security-t12-token-padding-at-least-32-chr";
const TEST_TOKEN_7: &str = "stale-base-token-44-padding-for-32-bytes!!";

/// The text of `units/dray.json` on the temporary repository's `main`.
const DRAY_ON_MAIN: &str = "{\n  \"label\": \"Dray\"\n}\n";

fn make_signed_pack_json(id: &str, version: u32) -> String {
    make_signed_pack_with_pins(id, version, &[])
}

fn make_signed_pack_with_pins(id: &str, version: u32, pins: &[(&str, u32)]) -> String {
    let requires: Vec<Value> = pins
        .iter()
        .map(|(id, version)| json!({ "id": id, "version": version }))
        .collect();
    let mut doc = json!({
        "manifest": {
            "id": id,
            "version": version,
            "kind": "rules_definition",
            "digest": "0".repeat(64),
            "requires": requires
        },
        "entries": {}
    });
    let raw = serde_json::to_string_pretty(&doc).expect("serialize unsigned");
    let pack = mush_content::parse_pack(&raw).expect("parse pack");
    let digest = pack.computed_digest().expect("digest").to_hex();
    doc["manifest"]["digest"] = json!(digest);
    format!("{}\n", serde_json::to_string_pretty(&doc).expect("pretty"))
}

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
            DRAY_ON_MAIN,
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
    cfg.content_studio_pr_token = Some(TEST_TOKEN_1.to_owned());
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
        .bearer_auth(TEST_TOKEN_1)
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
            .bearer_auth(TEST_TOKEN_1)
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
        .bearer_auth(TEST_TOKEN_1)
        .json(&json!({
            "branch_slug": "dray-mk2",
            "title": "feat(content): upgrade Dray label",
            "dry_run": true,
            "files": [
                { "path": "units/dray.json", "baseline_content": DRAY_ON_MAIN, "content": updated_dray }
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
        .bearer_auth(TEST_TOKEN_1)
        .json(&json!({
            "branch_slug": "dray-mk2",
            "title": "feat(content): upgrade Dray label",
            "body": "Authoring test from Content Studio.",
            "dry_run": false,
            "files": [
                { "path": "units/dray.json", "baseline_content": DRAY_ON_MAIN, "content": updated_dray },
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
    cfg.content_studio_pr_token = Some(TEST_TOKEN_2.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    cfg.content_studio_pr_push = false;
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // First create one content-studio branch so the branch monitor sees it
    let commit_resp = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth(TEST_TOKEN_2)
        .json(&json!({
            "branch_slug": "station-pass",
            "title": "feat(content): station pass",
            "body": "Station pass test.",
            "dry_run": false,
            "files": [
                {
                    "path": "units/dray.json",
                    "baseline_content": DRAY_ON_MAIN,
                    "content": "{\n  \"label\": \"Dray Branch\"\n}\n"
                }
            ]
        }))
        .send()
        .await
        .expect("commit branch");
    assert_eq!(commit_resp.status(), StatusCode::OK);

    // Run preflight with clean edit, new file, unchanged file, and drifted baseline
    let pf_resp = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth(TEST_TOKEN_2)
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
        .bearer_auth(TEST_TOKEN_2)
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
    cfg.content_studio_pr_token = Some(TEST_TOKEN_3.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // repo-status publishes the 1 MiB per-file budget and 32-file cap
    let status_resp = client
        .get(format!("http://{addr}/api/content-studio/repo-status"))
        .bearer_auth(TEST_TOKEN_3)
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
        .bearer_auth(TEST_TOKEN_3)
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
        .bearer_auth(TEST_TOKEN_3)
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
        .bearer_auth(TEST_TOKEN_3)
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
        .bearer_auth(TEST_TOKEN_3)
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
    cfg.content_studio_pr_token = Some(TEST_TOKEN_4.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // 1. Raw Rhai source succeeds in both /preflight and /pr
    let raw_rhai = "fn think(s) {\n  // patrol escort mind\n  trace(\"ok\");\n}\n";
    let pf_rhai = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth(TEST_TOKEN_4)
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
        .bearer_auth(TEST_TOKEN_4)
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

    // 2. Any JSON object sent to a .rhai file (wrapper or arbitrary JSON) is rejected (B-67)
    for wrapped in [
        "{\"kind\":\"mind_script\",\"repo_path\":\"minds/patrol_escort.rhai\",\"source\":\"fn think(s) {}\"}\n",
        "{\"arbitrary\":123}\n",
    ] {
        let pr_bad_rhai = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth(TEST_TOKEN_4)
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
            .bearer_auth(TEST_TOKEN_4)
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
    }

    // 3. JSON pack with empty manifest.id or unsigned/tampered digest is rejected (B-115)
    let bad_manifest = "{\"manifest\":{\"id\":\"\"},\"entries\":{}}\n";
    let pr_bad_manifest = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth(TEST_TOKEN_4)
        .json(&json!({
            "branch_slug": "bad-manifest",
            "dry_run": true,
            "files": [{ "path": "units/broken.json", "content": bad_manifest }]
        }))
        .send()
        .await
        .expect("bad manifest");
    assert_eq!(pr_bad_manifest.status(), StatusCode::BAD_REQUEST);

    let unsigned_pack = "{\"manifest\":{\"id\":\"tacsim.pack.unsigned\",\"version\":1,\"kind\":\"rules_definition\",\"digest\":\"0000000000000000000000000000000000000000000000000000000000000000\",\"requires\":[]},\"entries\":{}}\n";
    let pr_unsigned = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth(TEST_TOKEN_4)
        .json(&json!({
            "branch_slug": "unsigned-pack",
            "dry_run": true,
            "files": [{ "path": "units/unsigned.json", "content": unsigned_pack }]
        }))
        .send()
        .await
        .expect("unsigned pack");
    assert_eq!(pr_unsigned.status(), StatusCode::BAD_REQUEST);

    // 4. Duplicate paths are flagged as invalid in /preflight (matching /pr rejection)
    let valid_json = make_signed_pack_json("tacsim.pack.dup", 1);
    let pf_dup = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth(TEST_TOKEN_4)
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

    // 5. Non-positive manifest.version and .lock base branch are rejected; next_command uses POSIX single-quoting (B-146)
    let zero_ver = "{\"manifest\":{\"id\":\"tacsim.pack.zero\",\"version\":0},\"entries\":{}}\n";
    let pr_zero_ver = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth(TEST_TOKEN_4)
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
        .bearer_auth(TEST_TOKEN_4)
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
        .bearer_auth(TEST_TOKEN_4)
        .json(&json!({
            "branch_slug": "quoted-title",
            "title": "feat(station): update 'Ceres' $100",
            "dry_run": true,
            "files": [{ "path": "units/dup.json", "content": valid_json }]
        }))
        .send()
        .await
        .expect("quoted title pr");
    assert_eq!(quoted_title_pr.status(), StatusCode::OK);
    let q_json: Value = quoted_title_pr.json().await.expect("quoted title json");
    let cmd = q_json["next_command"].as_str().unwrap_or("");
    assert!(
        cmd.contains("--title 'feat(station): update '\\''Ceres'\\'' $100'"),
        "expected POSIX single-quoted title, got: {cmd}"
    );
}

#[tokio::test]
async fn content_pr_normalizes_crlf_guards_empty_baseline_missing_base_branch_and_rapid_collisions()
{
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some(TEST_TOKEN_5.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // 1. Explicit nonexistent base_branch in /preflight returns 400 (instead of silently falling back to HEAD)
    let bad_base = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth(TEST_TOKEN_5)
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
            .bearer_auth(TEST_TOKEN_5)
            .json(&json!({
                "base_branch": bad_ref,
                "files": [{ "path": "units/dray.json", "content": "{\n  \"label\": \"Dray\"\n}\n" }]
            }))
            .send()
            .await
            .expect("bad ref");
        assert_eq!(resp.status(), StatusCode::BAD_REQUEST, "ref={bad_ref}");
    }

    // 2. An empty baseline_content is no baseline, so an edit to a file on the base is reported
    // rather than passed as clean (53a, B-054)
    let empty_base_pf = client
        .post(format!("http://{addr}/api/content-studio/preflight"))
        .bearer_auth(TEST_TOKEN_5)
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
    assert_eq!(eb_json["ok"], json!(false));
    assert_eq!(eb_json["has_conflicts"], json!(true));
    assert_eq!(eb_json["files"][0]["status"], json!("upstream_drift"));
    assert!(
        eb_json["files"][0]["detail"]
            .as_str()
            .is_some_and(|d| d.contains("no baseline"))
    );

    // 3. CRLF line endings normalize to LF before git commit so no \r lands in committed blobs,
    // and rapid duplicate slugs within the same second resolve to distinct branches!
    let crlf_dray = "{\r\n  \"label\": \"Dray LF\"\r\n}\r\n";
    let mut created_branches = Vec::new();
    for i in 0..3 {
        let resp = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth(TEST_TOKEN_5)
            .json(&json!({
                "branch_slug": "rapid-slug",
                "title": format!("feat(content): rapid {i}\nsecond line"),
                "dry_run": false,
                "files": [{ "path": "units/dray.json", "baseline_content": DRAY_ON_MAIN, "content": crlf_dray }]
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

#[tokio::test]
async fn content_pr_t12_rate_limits_short_token_semantic_preflight_concurrency_and_body_cap() {
    let repo = TempGitRepo::create();

    // 1. Short token (< 32 bytes) is refused with 503 SERVICE_UNAVAILABLE (B-111)
    {
        let hooks = Arc::new(MockWebHooks::new());
        let mut cfg = test_config();
        cfg.auth_burst = 0;
        cfg.content_studio_repo_dir = Some(repo.dir.clone());
        cfg.content_studio_pr_token = Some("too-short-token".to_owned());
        cfg.content_studio_pr_base_branch = "main".to_owned();
        let addr = spawn_server(hooks, cfg).await;
        let client = reqwest::Client::new();
        let resp = client
            .get(format!("http://{addr}/api/content-studio/repo-status"))
            .bearer_auth("too-short-token")
            .send()
            .await
            .expect("short token status");
        assert_eq!(resp.status(), StatusCode::SERVICE_UNAVAILABLE);
    }

    // 2. Rate limiting applies across ALL THREE routes including /repo-status (B-111, T-12)
    {
        let hooks = Arc::new(MockWebHooks::new());
        let mut cfg = test_config();
        cfg.auth_burst = 2;
        cfg.auth_replenish_secs = 60;
        cfg.content_studio_repo_dir = Some(repo.dir.clone());
        cfg.content_studio_pr_token = Some(TEST_TOKEN_6.to_owned());
        cfg.content_studio_pr_base_branch = "main".to_owned();
        let addr = spawn_server(hooks, cfg).await;
        let client = reqwest::Client::new();
        let mut saw_429 = false;
        for _ in 0..8 {
            let r = client
                .get(format!("http://{addr}/api/content-studio/repo-status"))
                .bearer_auth("wrong-guess")
                .send()
                .await
                .expect("rate limit probe");
            if r.status() == StatusCode::TOO_MANY_REQUESTS {
                saw_429 = true;
                break;
            }
        }
        assert!(
            saw_429,
            "expected /api/content-studio/repo-status to enforce rate limiting"
        );
    }

    // 3. Default missing base branch returns 400 (B-112), semantic JSON & baseline_sha256 preflight (B-113/B-114),
    //    concurrent same-slug PRs succeed cleanly with zero leaked worktrees (B-110/B-146), and > 4 MiB body -> 413 (T-12)
    {
        let hooks = Arc::new(MockWebHooks::new());
        let mut cfg = test_config();
        cfg.auth_burst = 0;
        cfg.content_studio_repo_dir = Some(repo.dir.clone());
        cfg.content_studio_pr_token = Some(TEST_TOKEN_6.to_owned());
        cfg.content_studio_pr_base_branch = "does-not-exist-default".to_owned();
        let addr = spawn_server(hooks, cfg).await;
        let client = reqwest::Client::new();

        // Missing default base branch returns 400 rather than falling back to HEAD
        let missing_default_pf = client
            .post(format!("http://{addr}/api/content-studio/preflight"))
            .bearer_auth(TEST_TOKEN_6)
            .json(&json!({
                "files": [{ "path": "units/dray.json", "content": "{\"label\":\"Dray\"}\n" }]
            }))
            .send()
            .await
            .expect("missing default base");
        assert_eq!(missing_default_pf.status(), StatusCode::BAD_REQUEST);

        // Compact JSON matching pretty-printed upstream reports `unchanged` (B-114),
        // and compact baseline + canonical baseline_sha256 report `clean` (B-113/B-114)
        let canon_hash: String = Sha256::digest(b"{\"label\":\"Dray\"}")
            .iter()
            .map(|b| format!("{b:02x}"))
            .collect();
        let sem_pf = client
            .post(format!("http://{addr}/api/content-studio/preflight"))
            .bearer_auth(TEST_TOKEN_6)
            .json(&json!({
                "base_branch": "main",
                "files": [
                    {
                        "path": "units/dray.json",
                        "content": "{\"label\":\"Dray\"}\n"
                    }
                ]
            }))
            .send()
            .await
            .expect("semantic unchanged pf");
        let sem_json: Value = sem_pf.json().await.expect("sem json");
        assert_eq!(sem_json["files"][0]["status"], json!("unchanged"));

        let hash_pf = client
            .post(format!("http://{addr}/api/content-studio/preflight"))
            .bearer_auth(TEST_TOKEN_6)
            .json(&json!({
                "base_branch": "main",
                "files": [
                    {
                        "path": "units/dray.json",
                        "baseline_sha256": canon_hash,
                        "content": "{\"label\":\"Dray Hash Edit\"}\n"
                    }
                ]
            }))
            .send()
            .await
            .expect("hash pf");
        let hash_json: Value = hash_pf.json().await.expect("hash json");
        assert_eq!(hash_json["ok"], json!(true));
        assert_eq!(hash_json["files"][0]["status"], json!("clean"));

        // Two concurrent submissions with the exact same slug produce two distinct branches
        // and leave zero extra git worktrees behind
        let req_body = |label: &str| {
            json!({
                "branch_slug": "concurrent-edit",
                "base_branch": "main",
                "title": format!("feat(content): {label}"),
                "dry_run": false,
                "files": [{
                    "path": "units/dray.json",
                    "baseline_content": DRAY_ON_MAIN,
                    "content": format!("{{\n  \"label\": \"{label}\"\n}}\n")
                }]
            })
        };
        let f1 = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth(TEST_TOKEN_6)
            .json(&req_body("Concurrent A"))
            .send();
        let f2 = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth(TEST_TOKEN_6)
            .json(&req_body("Concurrent B"))
            .send();
        let (r1, r2) = tokio::join!(f1, f2);
        let r1 = r1.expect("r1");
        let r2 = r2.expect("r2");
        assert_eq!(r1.status(), StatusCode::OK);
        assert_eq!(r2.status(), StatusCode::OK);
        let j1: Value = r1.json().await.expect("j1");
        let j2: Value = r2.json().await.expect("j2");
        assert_ne!(j1["branch"], j2["branch"]);

        // Only the primary repo worktree remains registered
        let wt_list = run_git(&repo.dir, &["worktree", "list", "--porcelain"]);
        let wt_count = wt_list
            .lines()
            .filter(|l| l.starts_with("worktree "))
            .count();
        assert_eq!(wt_count, 1, "expected zero leaked worktrees:\n{wt_list}");

        // Request body exceeding 4 MiB is rejected with 413 PAYLOAD_TOO_LARGE
        let oversized_body = "a".repeat(4 * 1024 * 1024 + 256);
        let cap_resp = client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth(TEST_TOKEN_6)
            .header("content-type", "application/json")
            .body(oversized_body)
            .send()
            .await
            .expect("oversized body");
        assert_eq!(cap_resp.status(), StatusCode::PAYLOAD_TOO_LARGE);
    }
}

/// 53a, B-044 and B-054: a submission is held to the comparison that the preflight shows, so an
/// author who started from an older copy cannot take back what changed on the base since.
#[tokio::test]
async fn content_pr_refuses_a_stale_or_missing_baseline_instead_of_reverting_the_base() {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some(TEST_TOKEN_7.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    // The author loaded one row; main then gained a second.
    let loaded = "{\n  \"rows\": [\"ore\"]\n}\n";
    let on_main = "{\n  \"rows\": [\"ore\", \"water\"]\n}\n";
    std::fs::create_dir_all(repo.dir.join("crates/tacsim/content/market")).expect("mkdir market");
    std::fs::write(
        repo.dir.join("crates/tacsim/content/market/goods.json"),
        on_main,
    )
    .expect("write goods");
    run_git(&repo.dir, &["add", "."]);
    run_git(&repo.dir, &["commit", "-m", "add a goods row"]);

    let edited = "{\n  \"rows\": [\"ore, refined\"]\n}\n";
    let submit = |file: Value, dry_run: bool| {
        client
            .post(format!("http://{addr}/api/content-studio/pr"))
            .bearer_auth(TEST_TOKEN_7)
            .json(&json!({
                "branch_slug": "goods-price",
                "title": "feat(content): one price",
                "dry_run": dry_run,
                "files": [file]
            }))
            .send()
    };
    let path = "market/goods.json";
    let stale_hash: String = Sha256::digest(b"{\"rows\":[\"ore\"]}")
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect();
    for (case, file, reason) in [
        (
            "an old text",
            json!({ "path": path, "baseline_content": loaded, "content": edited }),
            "changed since",
        ),
        (
            "an old hash",
            json!({ "path": path, "baseline_sha256": stale_hash, "content": edited }),
            "changed since",
        ),
        (
            "an older client",
            json!({ "path": path, "content": edited }),
            "no baseline",
        ),
    ] {
        for dry_run in [true, false] {
            let resp = submit(file.clone(), dry_run).await.expect("stale submit");
            assert_eq!(
                resp.status(),
                StatusCode::CONFLICT,
                "{case}, dry_run={dry_run}"
            );
            let body: Value = resp.json().await.expect("stale json");
            let error = body["error"].as_str().expect("error text");
            assert!(
                error.contains("market/goods.json") && error.contains(reason),
                "{case}: {error}"
            );
            // The author can go on from what the base has now without the server being rebuilt.
            assert_eq!(body["files"][0]["base_content"], json!(on_main), "{case}");
        }
    }
    assert_eq!(
        run_git(&repo.dir, &["branch", "--list", "content-studio/*"]),
        "",
        "a refused submission leaves no branch"
    );

    // One request offers every text that the author has sent before; one of them is merged.
    let merged_hash: String = Sha256::digest(b"{\"rows\":[\"ore\",\"water\"]}")
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect();
    let other_hash = "0".repeat(64);
    for (accepted, status) in [
        (json!([other_hash, merged_hash]), StatusCode::OK),
        (json!([other_hash]), StatusCode::CONFLICT),
    ] {
        let resp = submit(
            json!({ "path": path, "accepted_sha256": accepted, "content": edited }),
            true,
        )
        .await
        .expect("accepted submit");
        assert_eq!(resp.status(), status, "{accepted}");
    }

    // From the current text the same edit goes through, and a new file needs no baseline.
    let fresh = submit(
        json!({ "path": path, "baseline_content": on_main, "content": edited }),
        false,
    )
    .await
    .expect("fresh submit");
    assert_eq!(fresh.status(), StatusCode::OK);
    let new_file = submit(
        json!({ "path": "market/new_goods.json", "content": edited }),
        false,
    )
    .await
    .expect("new file submit");
    assert_eq!(new_file.status(), StatusCode::OK);
}

/// 53a, B-044: an edit of a file that the base branch has deleted or renamed since must not bring it
/// back. A path that was never on the base stays a new file, also with a baseline: a live publish or
/// an open pull request gives the client one.
#[tokio::test]
async fn content_pr_refuses_to_bring_back_a_file_deleted_on_the_base() {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some(TEST_TOKEN_7.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();
    let units = "crates/tacsim/content/units";
    run_git(
        &repo.dir,
        &[
            "mv",
            &format!("{units}/dray.json"),
            &format!("{units}/hauler.json"),
        ],
    );
    run_git(&repo.dir, &["commit", "-m", "rename the dray"]);

    let submit = |route: &str, path: &str, baseline: Option<&str>| {
        client
            .post(format!("http://{addr}/api/content-studio/{route}"))
            .bearer_auth(TEST_TOKEN_7)
            .json(&json!({
                "branch_slug": "dray-label",
                "title": "feat(content): one label",
                "dry_run": true,
                "files": [{
                    "path": path,
                    "baseline_content": baseline,
                    "content": "{\n  \"label\": \"Dray II\"\n}\n"
                }]
            }))
            .send()
    };
    let resp = submit("pr", "units/dray.json", Some(DRAY_ON_MAIN))
        .await
        .expect("deleted submit");
    assert_eq!(resp.status(), StatusCode::CONFLICT);
    let body: Value = resp.json().await.expect("deleted json");
    let error = body["error"].as_str().expect("error text");
    assert!(error.contains("deleted or renamed"), "{error}");
    let resp = submit("preflight", "units/dray.json", Some(DRAY_ON_MAIN))
        .await
        .expect("deleted preflight");
    let body: Value = resp.json().await.expect("preflight json");
    assert_eq!(body["has_conflicts"], json!(true));
    assert_eq!(body["files"][0]["status"], json!("upstream_drift"));
    assert_eq!(body["files"][0]["upstream_exists"], json!(false));

    for (path, baseline) in [
        ("units/dray.json", None),
        ("units/never_merged.json", Some(DRAY_ON_MAIN)),
    ] {
        let resp = submit("pr", path, baseline).await.expect("new submit");
        assert_eq!(resp.status(), StatusCode::OK, "{path}");
    }

    // A shallow clone has no history to look in, so it must not call the deleted file a new one.
    run_git(&repo.dir, &["commit", "--allow-empty", "-m", "later work"]);
    let head = run_git(&repo.dir, &["rev-parse", "HEAD"]);
    std::fs::write(repo.dir.join(".git/shallow"), format!("{}\n", head.trim()))
        .expect("make the clone shallow");
    let resp = submit("pr", "units/dray.json", Some(DRAY_ON_MAIN))
        .await
        .expect("shallow submit");
    assert_eq!(resp.status(), StatusCode::BAD_REQUEST);
    let body: Value = resp.json().await.expect("shallow json");
    let error = body["error"].as_str().expect("error text");
    assert!(error.contains("full history"), "{error}");
}

/// A pack loads only with the exact versions that it pins, and only the base branch and the submission
/// say which versions those are. The server's build may be older than the base branch, and a trial in
/// the running world is in no file.
#[tokio::test]
async fn content_pr_refuses_a_pin_on_a_version_that_is_in_no_file() {
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some(TEST_TOKEN_7.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();
    let lane = repo.dir.join("crates/tacsim/content/lane");
    std::fs::create_dir_all(&lane).expect("mkdir lane");
    for (file, version) in [("up.json", 3), ("up-v2.json", 2)] {
        std::fs::write(lane.join(file), make_signed_pack_json("lane.up", version)).expect("write");
    }
    run_git(&repo.dir, &["add", "."]);
    run_git(
        &repo.dir,
        &["commit", "-m", "raise the lane, and keep its old text"],
    );

    let dep =
        |version: u32, pins: &[(&str, u32)]| make_signed_pack_with_pins("cast.dep", version, pins);
    let station = make_signed_pack_json("station.new", 1);
    for (case, files, fault) in [
        (
            "the base branch's version",
            json!([{ "path": "cast/dep.json", "content": dep(1, &[("lane.up", 3)]) }]),
            None,
        ),
        (
            "a version that is only kept beside the new one",
            json!([{ "path": "cast/dep.json", "content": dep(1, &[("lane.up", 2)]) }]),
            Some("lane.up@2, but the base branch has version 3"),
        ),
        (
            "a version of the running world alone",
            json!([{ "path": "cast/dep.json", "content": dep(1, &[("lane.up", 4)]) }]),
            Some("lane.up@4, but the base branch has version 3"),
        ),
        (
            "a pack of the running world alone",
            json!([{ "path": "cast/dep.json", "content": dep(1, &[("station.new", 1)]) }]),
            Some("station.new@1, but the base branch has no such pack"),
        ),
        (
            "the same pack in the submission",
            json!([
                { "path": "cast/dep.json", "content": dep(1, &[("lane.up", 3), ("station.new", 1)]) },
                { "path": "atlas/new.json", "content": station },
            ]),
            None,
        ),
        (
            "another version in the submission",
            json!([
                { "path": "cast/dep.json", "content": dep(1, &[("station.new", 2)]) },
                { "path": "atlas/new.json", "content": station },
            ]),
            Some("station.new@2, but this pull request has version 1"),
        ),
        (
            "an old text that the submission keeps",
            json!([
                { "path": "cast/dep.json", "content": dep(2, &[("lane.up", 3)]) },
                { "path": "cast/dep-v1.json", "content": dep(1, &[("lane.up", 2)]) },
            ]),
            None,
        ),
    ] {
        let send = |route: &str| {
            client
                .post(format!("http://{addr}/api/content-studio/{route}"))
                .bearer_auth(TEST_TOKEN_7)
                .json(&json!({ "title": "pins", "dry_run": true, "files": files }))
                .send()
        };
        let resp = send("preflight").await.expect("preflight");
        assert_eq!(resp.status(), StatusCode::OK, "{case}");
        let preflight: Value = resp.json().await.expect("preflight json");
        let resp = send("pr").await.expect("pr");
        let status = resp.status();
        let submitted: Value = resp.json().await.expect("pr json");
        assert_eq!(preflight["has_conflicts"], json!(false), "{case}");
        match fault {
            None => {
                assert_eq!(preflight["ok"], json!(true), "{case}: {preflight}");
                assert_eq!(status, StatusCode::OK, "{case}: {submitted}");
            }
            Some(fault) => {
                assert_eq!(preflight["has_errors"], json!(true), "{case}");
                assert_eq!(preflight["files"][0]["status"], json!("invalid"), "{case}");
                let detail = preflight["files"][0]["detail"].as_str().expect("detail");
                assert!(detail.contains(fault), "{case}: {detail}");
                assert_eq!(status, StatusCode::BAD_REQUEST, "{case}");
                let error = submitted["error"].as_str().expect("error text");
                assert!(
                    error.contains("cast/dep.json") && error.contains(fault),
                    "{case}: {error}"
                );
            }
        }
    }
}

/// A browser reads `10.0` as the number 10, so its baseline hash is over `10`. The same document and
/// hash are pinned in `web/src/lib/content/workspace-pr.test.ts` and in Unity's
/// `TacSimContentPrCoordinatorTests.cs`.
#[tokio::test]
async fn content_pr_takes_a_client_hash_of_whole_number_floats() {
    const CLIENT_HASH: &str = "deb4a117b88c55182e3feea84bee06212918918f5b3355ce2b0a1c89a74490d2";
    let repo = TempGitRepo::create();
    let hooks = Arc::new(MockWebHooks::new());
    let mut cfg = test_config();
    cfg.auth_burst = 0;
    cfg.content_studio_repo_dir = Some(repo.dir.clone());
    cfg.content_studio_pr_token = Some(TEST_TOKEN_7.to_owned());
    cfg.content_studio_pr_base_branch = "main".to_owned();
    let addr = spawn_server(hooks, cfg).await;
    let client = reqwest::Client::new();

    std::fs::write(
        repo.dir.join("crates/tacsim/content/units/dray.json"),
        "{ \"b\": [10.0, -0.5, 0.0, 12, 0.000063129, -1.5e-7, 2e22], \"a\": { \"9\": 1.25, \"10\": \"caf\u{e9}\" } }\n",
    )
    .expect("write floats");
    run_git(&repo.dir, &["commit", "-am", "whole-number floats"]);

    let resp = client
        .post(format!("http://{addr}/api/content-studio/pr"))
        .bearer_auth(TEST_TOKEN_7)
        .json(&json!({
            "branch_slug": "floats",
            "dry_run": true,
            "files": [{
                "path": "units/dray.json",
                "baseline_sha256": CLIENT_HASH,
                "content": "{ \"b\": [11, -0.5, 0, 12, 0.000063129, -1.5e-7, 2e22], \"a\": { \"9\": 1.25, \"10\": \"caf\u{e9}\" } }\n"
            }]
        }))
        .send()
        .await
        .expect("float submit");
    assert_eq!(resp.status(), StatusCode::OK);
}
