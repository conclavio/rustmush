//! What becomes of a studio's set: the steps of `content-pr` over a temporary repository.

use std::path::{Path, PathBuf};
use std::process::Command;
use std::sync::atomic::{AtomicU64, Ordering};

use mush_content::shipped::{Shipped, check_folder};
use mush_content_pr::{AppliedBundle, Step, apply_content_bundle, run};
use serde_json::{Value, json};
use sha2::{Digest as _, Sha256};

/// Who wrote the sets here.
const AUTHOR: &str = "Mira Okonkwo-Vance";

/// The data file with the pins, from the root of the repository.
const PINS: &str = "crates/tacsim/content/shipped.json";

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
        std::fs::write(dir.join(PINS), "{ \"lists\": {}, \"pins\": {} }\n").expect("write pins");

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

/// The set that a studio client gives out for a request: `fields` holds its `files`, and may hold a
/// `title`, a `body`, a `base_branch` and a `branch_slug`.
fn set_of(fields: &Value) -> String {
    let word = |key: &str| fields[key].as_str().unwrap_or_default().to_owned();
    let slug = word("branch_slug");
    pretty(&json!({
        "schema": 1,
        "author": AUTHOR,
        "branch": if slug.is_empty() { slug } else { format!("content-studio/{slug}") },
        "base_branch": word("base_branch"),
        "title": word("title"),
        "body": word("body"),
        "files": fields["files"],
    }))
}

/// Run one step over `repo`: whether it was taken, and the answer.
async fn step(repo: &TempGitRepo, step: Step, fields: &Value) -> (bool, Value) {
    let answer = run(step, &set_of(fields), &repo.dir).await;
    (answer.ok, answer.body)
}

#[tokio::test]
async fn content_pr_enforces_the_allowlist_dry_run_and_isolated_commit() {
    let repo = TempGitRepo::create();

    // 3. Traversal, non-allowlisted paths, and invalid JSON are refused with 400
    for bad_req in [
        json!({ "files": [{ "path": "../Cargo.toml", "content": "{}" }] }),
        json!({ "files": [{ "path": "crates/tacsim/src/lib.rs", "content": "fn main() {}" }] }),
        json!({ "files": [{ "path": "crates/tacsim/content/../src/lib.rs", "content": "{}" }] }),
        json!({ "files": [{ "path": "units/dray.json", "content": "{ not valid json" }] }),
    ] {
        let resp = step(&repo, Step::Commit, &bad_req).await;
        assert!(!resp.0, "expected a refusal of {bad_req}");
    }

    // 4. Dry-run produces unified diff without creating branches or mutating main
    let updated_dray = "{\n  \"label\": \"Dray Mk2\"\n}\n";
    let dry_resp = step(&repo, Step::DryRun, &json!({
            "branch_slug": "dray-mk2",
            "title": "feat(content): upgrade Dray label",
            "files": [
                { "path": "units/dray.json", "baseline_content": DRAY_ON_MAIN, "content": updated_dray }
            ]
        })).await;
    assert!(dry_resp.0, "{}", dry_resp.1);
    let dry_json = dry_resp.1;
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

    // 5. Real commit creates an isolated content-studio/dray-mk2-… branch and keeps main clean
    let commit_resp = step(&repo, Step::Commit, &json!({
            "branch_slug": "dray-mk2",
            "title": "feat(content): upgrade Dray label",
            "body": "Authoring test from Content Studio.",
            "files": [
                { "path": "units/dray.json", "baseline_content": DRAY_ON_MAIN, "content": updated_dray },
                { "path": "crates/mush-pixel/looks/dray_mk2.json", "content": "{\"model\":\"freighter\"}\n" }
            ]
        })).await;
    assert!(commit_resp.0, "{}", commit_resp.1);
    let commit_json = commit_resp.1;
    assert_eq!(commit_json["ok"], json!(true));
    let branch = commit_json["branch"].as_str().expect("branch");
    assert!(branch.starts_with("content-studio/dray-mk2-"), "{branch}");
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
            &format!("{branch}:crates/tacsim/content/units/dray.json"),
        ],
    );
    assert!(branch_dray.contains("Dray Mk2"));
    let branch_look = run_git(
        &repo.dir,
        &[
            "show",
            &format!("{branch}:crates/mush-pixel/looks/dray_mk2.json"),
        ],
    );
    assert!(branch_look.contains("freighter"));
}

#[tokio::test]
async fn content_pr_preflight_detects_clean_new_unchanged_upstream_drift_and_studio_branches() {
    let repo = TempGitRepo::create();

    // First create one content-studio branch so the branch monitor sees it
    let commit_resp = step(
        &repo,
        Step::Commit,
        &json!({
            "branch_slug": "station-pass",
            "title": "feat(content): station pass",
            "body": "Station pass test.",
            "files": [
                {
                    "path": "units/dray.json",
                    "baseline_content": DRAY_ON_MAIN,
                    "content": "{\n  \"label\": \"Dray Branch\"\n}\n"
                }
            ]
        }),
    )
    .await;
    assert!(commit_resp.0, "{}", commit_resp.1);

    // Run preflight with clean edit, new file, unchanged file, and drifted baseline
    let pf_resp = step(
        &repo,
        Step::Preflight,
        &json!({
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
        }),
    )
    .await;
    assert!(pf_resp.0, "{}", pf_resp.1);
    let pf = pf_resp.1;
    assert_eq!(pf["ok"], json!(false));
    assert_eq!(pf["has_conflicts"], json!(true));
    assert_eq!(pf["has_errors"], json!(false));
    assert_eq!(pf["files"][0]["status"], json!("upstream_drift"));
    assert_eq!(pf["files"][1]["status"], json!("new_file"));

    let branches = pf["studio_branches"].as_array().expect("studio_branches");
    assert_eq!(branches.len(), 1);
    assert!(
        branches[0]["branch"]
            .as_str()
            .is_some_and(|name| name.starts_with("content-studio/station-pass-"))
    );
    assert_eq!(branches[0]["ahead_of_base"], json!(1));

    // When baseline matches upstream main verbatim, status is clean and ok=true
    let clean_resp = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [
                {
                    "path": "units/dray.json",
                    "baseline_content": "{\n  \"label\": \"Dray\"\n}\n",
                    "content": "{\n  \"label\": \"Dray Clean Edit\"\n}\n"
                }
            ]
        }),
    )
    .await;
    assert!(clean_resp.0, "{}", clean_resp.1);
    let clean = clean_resp.1;
    assert_eq!(clean["ok"], json!(true));
    assert_eq!(clean["has_conflicts"], json!(false));
    assert_eq!(clean["files"][0]["status"], json!("clean"));
}

#[tokio::test]
async fn content_pr_coordinator_accepts_large_corridor_pack_over_256kib_and_rejects_over_1mib() {
    let repo = TempGitRepo::create();

    // A ~300 KiB corridor pack (larger than the legacy 256 KiB cap) succeeds in preflight & dry-run PR
    let padding_300k = "x".repeat(300 * 1024);
    let large_corridor_json = format!("{{\"note\":\"{padding_300k}\"}}\n");
    let pf_ok = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [{ "path": "lane/ceres_phobos.json", "content": large_corridor_json }]
        }),
    )
    .await;
    assert!(pf_ok.0, "{}", pf_ok.1);
    let pf_json = pf_ok.1;
    assert_eq!(pf_json["ok"], json!(true));
    assert_eq!(pf_json["files"][0]["status"], json!("new_file"));

    let dry_ok = step(
        &repo,
        Step::DryRun,
        &json!({
            "branch_slug": "corridor-edit",
            "title": "feat(content): update corridor pack",
            "files": [{ "path": "lane/ceres_phobos.json", "content": large_corridor_json }]
        }),
    )
    .await;
    assert!(dry_ok.0, "{}", dry_ok.1);

    // A > 1 MiB file is rejected by both /pr (400) and /preflight (invalid)
    let padding_over_1m = "y".repeat(1024 * 1024 + 64);
    let too_large_json = format!("{{\"note\":\"{padding_over_1m}\"}}\n");
    let pr_reject = step(
        &repo,
        Step::DryRun,
        &json!({
            "branch_slug": "oversized",
            "files": [{ "path": "lane/ceres_phobos.json", "content": too_large_json }]
        }),
    )
    .await;
    assert!(!pr_reject.0, "{}", pr_reject.1);

    let pf_reject = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [{ "path": "lane/ceres_phobos.json", "content": too_large_json }]
        }),
    )
    .await;
    assert!(pf_reject.0, "{}", pf_reject.1);
    let pf_rej_json = pf_reject.1;
    assert_eq!(pf_rej_json["ok"], json!(false));
    assert_eq!(pf_rej_json["has_errors"], json!(true));
    assert_eq!(pf_rej_json["files"][0]["status"], json!("invalid"));
}

#[tokio::test]
async fn content_pr_coordinator_accepts_raw_rhai_and_rejects_json_mind_wrapper_or_empty_manifest_id()
 {
    let repo = TempGitRepo::create();

    // 1. Raw Rhai source succeeds in both /preflight and /pr
    let raw_rhai = "fn think(s) {\n  // patrol escort mind\n  trace(\"ok\");\n}\n";
    let pf_rhai = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [{ "path": "minds/patrol_escort.rhai", "content": raw_rhai }]
        }),
    )
    .await;
    assert!(pf_rhai.0, "{}", pf_rhai.1);
    let pf_rhai_json = pf_rhai.1;
    assert_eq!(pf_rhai_json["ok"], json!(true));
    assert_eq!(pf_rhai_json["files"][0]["status"], json!("new_file"));

    let pr_rhai = step(
        &repo,
        Step::Commit,
        &json!({
            "branch_slug": "patrol-mind",
            "title": "feat(content): add patrol mind",
            "files": [{ "path": "minds/patrol_escort.rhai", "content": raw_rhai }]
        }),
    )
    .await;
    assert!(pr_rhai.0, "{}", pr_rhai.1);
    let pr_rhai = pr_rhai.1;
    let branch = pr_rhai["branch"].as_str().expect("branch");
    let committed_rhai = run_git(
        &repo.dir,
        &[
            "show",
            &format!("{branch}:crates/tacsim/content/minds/patrol_escort.rhai"),
        ],
    );
    assert!(committed_rhai.starts_with("fn think(s)"));

    // 2. Any JSON object sent to a .rhai file (wrapper or arbitrary JSON) is rejected (B-67)
    for wrapped in [
        "{\"kind\":\"mind_script\",\"repo_path\":\"minds/patrol_escort.rhai\",\"source\":\"fn think(s) {}\"}\n",
        "{\"arbitrary\":123}\n",
    ] {
        let pr_bad_rhai = step(
            &repo,
            Step::DryRun,
            &json!({
                "branch_slug": "bad-rhai",
                "files": [{ "path": "minds/patrol_escort.rhai", "content": wrapped }]
            }),
        )
        .await;
        assert!(!pr_bad_rhai.0, "{}", pr_bad_rhai.1);

        let pf_bad_rhai = step(
            &repo,
            Step::Preflight,
            &json!({
                "base_branch": "main",
                "files": [{ "path": "minds/patrol_escort.rhai", "content": wrapped }]
            }),
        )
        .await;
        let pf_bad_json = pf_bad_rhai.1;
        assert_eq!(pf_bad_json["ok"], json!(false));
        assert_eq!(pf_bad_json["has_errors"], json!(true));
        assert_eq!(pf_bad_json["files"][0]["status"], json!("invalid"));
    }

    // 3. JSON pack with empty manifest.id or unsigned/tampered digest is rejected (B-115)
    let bad_manifest = "{\"manifest\":{\"id\":\"\"},\"entries\":{}}\n";
    let pr_bad_manifest = step(
        &repo,
        Step::DryRun,
        &json!({
            "branch_slug": "bad-manifest",
            "files": [{ "path": "units/broken.json", "content": bad_manifest }]
        }),
    )
    .await;
    assert!(!pr_bad_manifest.0, "{}", pr_bad_manifest.1);

    let unsigned_pack = "{\"manifest\":{\"id\":\"tacsim.pack.unsigned\",\"version\":1,\"kind\":\"rules_definition\",\"digest\":\"0000000000000000000000000000000000000000000000000000000000000000\",\"requires\":[]},\"entries\":{}}\n";
    let pr_unsigned = step(
        &repo,
        Step::DryRun,
        &json!({
            "branch_slug": "unsigned-pack",
            "files": [{ "path": "units/unsigned.json", "content": unsigned_pack }]
        }),
    )
    .await;
    assert!(!pr_unsigned.0, "{}", pr_unsigned.1);

    // 4. Duplicate paths are flagged as invalid in /preflight (matching /pr rejection)
    let valid_json = make_signed_pack_json("tacsim.pack.dup", 1);
    let pf_dup = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [
                { "path": "units/dup.json", "content": valid_json },
                { "path": "crates/tacsim/content/units/dup.json", "content": valid_json }
            ]
        }),
    )
    .await;
    assert!(pf_dup.0, "{}", pf_dup.1);
    let pf_dup_json = pf_dup.1;
    assert_eq!(pf_dup_json["ok"], json!(false));
    assert_eq!(pf_dup_json["has_errors"], json!(true));
    assert_eq!(pf_dup_json["files"][1]["status"], json!("invalid"));

    // 5. Non-positive manifest.version and .lock base branch are rejected; next_command uses POSIX single-quoting (B-146)
    let zero_ver = "{\"manifest\":{\"id\":\"tacsim.pack.zero\",\"version\":0},\"entries\":{}}\n";
    let pr_zero_ver = step(
        &repo,
        Step::DryRun,
        &json!({
            "branch_slug": "zero-ver",
            "files": [{ "path": "units/zero.json", "content": zero_ver }]
        }),
    )
    .await;
    assert!(!pr_zero_ver.0, "{}", pr_zero_ver.1);

    let bad_branch = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main.lock",
            "files": [{ "path": "units/dup.json", "content": valid_json }]
        }),
    )
    .await;
    assert!(!bad_branch.0, "{}", bad_branch.1);

    let quoted_title_pr = step(
        &repo,
        Step::DryRun,
        &json!({
            "branch_slug": "quoted-title",
            "title": "feat(station): update 'Ceres' $100",
            "files": [{ "path": "units/dup.json", "content": valid_json }]
        }),
    )
    .await;
    assert!(quoted_title_pr.0, "{}", quoted_title_pr.1);
    let q_json = quoted_title_pr.1;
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

    // 1. Explicit nonexistent base_branch in /preflight returns 400 (instead of silently falling back to HEAD)
    let bad_base = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "nonexistent-base-branch",
            "files": [{ "path": "units/dray.json", "content": "{\n  \"label\": \"Dray\"\n}\n" }]
        }),
    )
    .await;
    assert!(!bad_base.0, "{}", bad_base.1);

    // /.hidden and .lock/ ref segments are also refused
    for bad_ref in ["feat/.hidden", "feat.lock/sub"] {
        let resp = step(
            &repo,
            Step::Preflight,
            &json!({
                "base_branch": bad_ref,
                "files": [{ "path": "units/dray.json", "content": "{\n  \"label\": \"Dray\"\n}\n" }]
            }),
        )
        .await;
        assert!(!resp.0, "ref={bad_ref}");
    }

    // 2. An empty baseline_content is no baseline, so an edit to a file on the base is reported
    // rather than passed as clean (53a, B-054)
    let empty_base_pf = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [{
                "path": "units/dray.json",
                "baseline_content": "   ",
                "content": "{\n  \"label\": \"Dray Clean\"\n}\n"
            }]
        }),
    )
    .await;
    assert!(empty_base_pf.0, "{}", empty_base_pf.1);
    let eb_json = empty_base_pf.1;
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
        let resp = step(&repo, Step::Commit, &json!({
                "branch_slug": "rapid-slug",
                "title": format!("feat(content): rapid {i}\nsecond line"),
                "files": [{ "path": "units/dray.json", "baseline_content": DRAY_ON_MAIN, "content": crlf_dray }]
            })).await;
        assert!(resp.0, "iteration {i}: {}", resp.1);
        let body = resp.1;
        let br = body["branch"].as_str().expect("branch").to_owned();
        created_branches.push(br);
    }
    assert!(created_branches[0].starts_with("content-studio/rapid-slug-"));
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
async fn content_pr_t12_semantic_preflight_and_concurrency() {
    let repo = TempGitRepo::create();

    // Compact JSON matching pretty-printed upstream reports `unchanged` (B-114),
    // and compact baseline + canonical baseline_sha256 report `clean` (B-113/B-114)
    let canon_hash: String = Sha256::digest(b"{\"label\":\"Dray\"}")
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect();
    let sem_pf = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [
                {
                    "path": "units/dray.json",
                    "content": "{\"label\":\"Dray\"}\n"
                }
            ]
        }),
    )
    .await;
    let sem_json = sem_pf.1;
    assert_eq!(sem_json["files"][0]["status"], json!("unchanged"));

    let hash_pf = step(
        &repo,
        Step::Preflight,
        &json!({
            "base_branch": "main",
            "files": [
                {
                    "path": "units/dray.json",
                    "baseline_sha256": canon_hash,
                    "content": "{\"label\":\"Dray Hash Edit\"}\n"
                }
            ]
        }),
    )
    .await;
    let hash_json = hash_pf.1;
    assert_eq!(hash_json["ok"], json!(true));
    assert_eq!(hash_json["files"][0]["status"], json!("clean"));

    // Two concurrent submissions with the exact same slug produce two distinct branches
    // and leave zero extra git worktrees behind
    let req_body = |label: &str| {
        json!({
            "branch_slug": "concurrent-edit",
            "base_branch": "main",
            "title": format!("feat(content): {label}"),
            "files": [{
                "path": "units/dray.json",
                "baseline_content": DRAY_ON_MAIN,
                "content": format!("{{\n  \"label\": \"{label}\"\n}}\n")
            }]
        })
    };
    let (a, b) = (req_body("Concurrent A"), req_body("Concurrent B"));
    let (r1, r2) = tokio::join!(step(&repo, Step::Commit, &a), step(&repo, Step::Commit, &b));
    assert!(r1.0, "{}", r1.1);
    assert!(r2.0, "{}", r2.1);
    let j1 = r1.1;
    let j2 = r2.1;
    assert_ne!(j1["branch"], j2["branch"]);

    // Only the primary repo worktree remains registered
    let wt_list = run_git(&repo.dir, &["worktree", "list", "--porcelain"]);
    let wt_count = wt_list
        .lines()
        .filter(|l| l.starts_with("worktree "))
        .count();
    assert_eq!(wt_count, 1, "expected zero leaked worktrees:\n{wt_list}");
}

/// 53a, B-044 and B-054: a submission is held to the comparison that the preflight shows, so an
/// author who started from an older copy cannot take back what changed on the base since.
#[tokio::test]
async fn content_pr_refuses_a_stale_or_missing_baseline_instead_of_reverting_the_base() {
    let repo = TempGitRepo::create();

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
    let submit = async |file: Value, dry_run: bool| {
        let fields = json!({
            "branch_slug": "goods-price",
            "title": "feat(content): one price",
            "files": [file]
        });
        let to = if dry_run { Step::DryRun } else { Step::Commit };
        step(&repo, to, &fields).await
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
            let resp = submit(file.clone(), dry_run).await;
            assert!(!resp.0, "{case}, dry_run={dry_run}");
            let body = resp.1;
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

    // From the current text the same edit goes through, and a new file needs no baseline.
    let fresh = submit(
        json!({ "path": path, "baseline_content": on_main, "content": edited }),
        false,
    )
    .await;
    assert!(fresh.0, "{}", fresh.1);
    let new_file = submit(
        json!({ "path": "market/new_goods.json", "content": edited }),
        false,
    )
    .await;
    assert!(new_file.0, "{}", new_file.1);
}

/// 53a, B-044: an edit of a file that the base branch has deleted or renamed since must not bring it
/// back. A path that was never on the base stays a new file, also with a baseline: a live publish or
/// an open pull request gives the client one.
#[tokio::test]
async fn content_pr_refuses_to_bring_back_a_file_deleted_on_the_base() {
    let repo = TempGitRepo::create();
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

    let submit = async |to: Step, path: &str, baseline: Option<&str>| {
        let fields = json!({
            "branch_slug": "dray-label",
            "title": "feat(content): one label",
            "files": [{
                "path": path,
                "baseline_content": baseline,
                "content": "{\n  \"label\": \"Dray II\"\n}\n"
            }]
        });
        step(&repo, to, &fields).await
    };
    let resp = submit(Step::DryRun, "units/dray.json", Some(DRAY_ON_MAIN)).await;
    assert!(!resp.0, "{}", resp.1);
    let body = resp.1;
    let error = body["error"].as_str().expect("error text");
    assert!(error.contains("deleted or renamed"), "{error}");
    let resp = submit(Step::Preflight, "units/dray.json", Some(DRAY_ON_MAIN)).await;
    let body = resp.1;
    assert_eq!(body["has_conflicts"], json!(true));
    assert_eq!(body["files"][0]["status"], json!("upstream_drift"));
    assert_eq!(body["files"][0]["upstream_exists"], json!(false));

    for (path, baseline) in [
        ("units/dray.json", None),
        ("units/never_merged.json", Some(DRAY_ON_MAIN)),
    ] {
        let resp = submit(Step::DryRun, path, baseline).await;
        assert!(resp.0, "{path}: {}", resp.1);
    }

    // A shallow clone has no history to look in, so it must not call the deleted file a new one.
    run_git(&repo.dir, &["commit", "--allow-empty", "-m", "later work"]);
    let head = run_git(&repo.dir, &["rev-parse", "HEAD"]);
    std::fs::write(repo.dir.join(".git/shallow"), format!("{}\n", head.trim()))
        .expect("make the clone shallow");
    let resp = submit(Step::DryRun, "units/dray.json", Some(DRAY_ON_MAIN)).await;
    assert!(!resp.0, "{}", resp.1);
    let body = resp.1;
    let error = body["error"].as_str().expect("error text");
    assert!(error.contains("full history"), "{error}");
}

/// A pack loads only with the exact versions that it pins, and only the base branch and the submission
/// say which versions those are. The server's build may be older than the base branch, and a trial in
/// the running world is in no file.
#[tokio::test]
async fn content_pr_refuses_a_pin_on_a_version_that_is_in_no_file() {
    let repo = TempGitRepo::create();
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
    let newer = make_signed_pack_with_pins("cast.old", 3, &[("lane.up", 3)]);
    // A browser reads 10.0 as 10, so what it sends of a signed text may not verify.
    let gone = {
        let mut doc: Value =
            serde_json::from_str(&make_signed_pack_json("cast.old", 1)).expect("json");
        doc["manifest"]["digest"] = json!("0".repeat(64));
        pretty(&doc)
    };
    commit_file(&repo, "cast/old.json", &newer);
    let pins = json!({ "lists": {}, "pins": { "cast/old.json": {
        "version": 3,
        "digest": serde_json::from_str::<Value>(&newer).expect("json")["manifest"]["digest"],
    } } });
    commit_file(&repo, "shipped.json", &pins.to_string());
    let lane_on_main = make_signed_pack_json("lane.up", 3);
    let lane = |path: &str| {
        json!({
            "path": path,
            "content": make_signed_pack_json("lane.up", 4),
            "baseline_content": (path == "lane/up.json").then_some(&lane_on_main),
        })
    };
    let old = |version: u32, pins: &[(&str, u32)]| {
        json!({
            "path": "cast/old.json",
            "content": make_signed_pack_with_pins("cast.old", version, pins),
            "baseline_content": newer,
        })
    };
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
                old(4, &[("lane.up", 3)]),
                { "path": "cast/old-v3.json", "content": newer },
            ]),
            None,
        ),
        // R1-09-04: neither of these three loads.
        (
            "an old text that never shipped",
            json!([
                { "path": "cast/dep.json", "content": dep(2, &[("lane.up", 3)]) },
                { "path": "cast/dep-v1.json", "content": dep(1, &[("lane.up", 2)]) },
            ]),
            Some("Has the id cast.dep, which `crates/tacsim/content/cast/dep-v1.json` has too"),
        ),
        (
            "a new file with the id of another",
            json!([lane("lane/up_again.json")]),
            Some("Has the id lane.up, which `crates/tacsim/content/lane/up"),
        ),
        (
            "a raised pack without the pack that pins it",
            json!([lane("lane/up.json")]),
            Some("on the base branch `crates/tacsim/content/cast/old.json` pins lane.up@3"),
        ),
        (
            "a raised pack and the pack that pins it",
            json!([lane("lane/up.json"), old(4, &[("lane.up", 4)])]),
            None,
        ),
        (
            "a text older than the base branch's, over it",
            json!([{
                "path": "cast/old.json",
                "content": make_signed_pack_with_pins("cast.old", 2, &[("lane.up", 2)]),
                "baseline_content": newer,
            }]),
            Some("Version 2 of cast.old is older than the base branch's version 3"),
        ),
        (
            "an old version whose text the base branch no longer has",
            json!([
                { "path": "cast/old-v1.json", "content": gone },
                { "path": "cast/old.json", "content": newer, "baseline_content": gone },
            ]),
            Some("the base branch no longer has this old version"),
        ),
    ] {
        let fields = json!({ "title": "pins", "files": files });
        let (compared, preflight) = step(&repo, Step::Preflight, &fields).await;
        assert!(compared, "{case}: {preflight}");
        let (ok, submitted) = step(&repo, Step::DryRun, &fields).await;
        assert_eq!(preflight["has_conflicts"], json!(false), "{case}");
        match fault {
            None => {
                assert_eq!(preflight["ok"], json!(true), "{case}: {preflight}");
                assert!(ok, "{case}: {submitted}");
            }
            Some(fault) => {
                assert_eq!(preflight["has_errors"], json!(true), "{case}");
                assert_eq!(preflight["files"][0]["status"], json!("invalid"), "{case}");
                let detail = preflight["files"][0]["detail"].as_str().expect("detail");
                assert!(detail.contains(fault), "{case}: {detail}");
                assert!(!ok, "{case}");
                let error = submitted["error"].as_str().expect("error text");
                let path = files[0]["path"].as_str().expect("path");
                assert!(
                    error.contains(path) && error.contains(fault),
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

    std::fs::write(
        repo.dir.join("crates/tacsim/content/units/dray.json"),
        "{ \"b\": [10.0, -0.5, 0.0, 12, 0.000063129, -1.5e-7, 2e22], \"a\": { \"9\": 1.25, \"10\": \"caf\u{e9}\" } }\n",
    )
    .expect("write floats");
    run_git(&repo.dir, &["commit", "-am", "whole-number floats"]);

    let resp = step(&repo, Step::DryRun, &json!({
            "branch_slug": "floats",
            "files": [{
                "path": "units/dray.json",
                "baseline_sha256": CLIENT_HASH,
                "content": "{ \"b\": [11, -0.5, 0, 12, 0.000063129, -1.5e-7, 2e22], \"a\": { \"9\": 1.25, \"10\": \"caf\u{e9}\" } }\n"
            }]
        }))
    .await;
    assert!(resp.0, "{}", resp.1);
}

/// A preflight of a new label for the dray, which is clean while `main` has the old one.
async fn clean_preflight(repo: &TempGitRepo) -> Value {
    let (ok, reply) = step(
        repo,
        Step::Preflight,
        &json!({ "files": [{
            "path": "units/dray.json",
            "baseline_content": DRAY_ON_MAIN,
            "content": pretty(&json!({ "label": "Dray II" }))
        }] }),
    )
    .await;
    assert!(ok, "{reply}");
    assert_eq!(reply["ok"], json!(true), "{reply}");
    reply
}

/// Give `repo` an `origin` that has its `main`: a folder, which is the answer.
fn add_origin(repo: &TempGitRepo) -> PathBuf {
    let origin = repo.dir.join(".git/test-origin.git");
    run_git(&repo.dir, &["init", "--bare", ".git/test-origin.git"]);
    run_git(
        &repo.dir,
        &["remote", "add", "origin", &origin.to_string_lossy()],
    );
    run_git(&repo.dir, &["push", "origin", "main"]);
    origin
}

fn commit_file(repo: &TempGitRepo, path: &str, text: &str) {
    let at = repo.dir.join("crates/tacsim/content").join(path);
    std::fs::create_dir_all(at.parent().expect("folder")).expect("mkdir");
    std::fs::write(at, text).expect("write content");
    run_git(&repo.dir, &["add", "."]);
    run_git(&repo.dir, &["commit", "-m", "content"]);
}

fn committed(repo: &TempGitRepo, reply: &Value, path: &str) -> String {
    let branch = reply["branch"].as_str().expect("branch");
    let out = Command::new("git")
        .args(["show", &format!("{branch}:crates/tacsim/content/{path}")])
        .current_dir(&repo.dir)
        .output()
        .expect("git show");
    assert!(out.status.success(), "{path} on {branch}");
    String::from_utf8(out.stdout).expect("text")
}

fn changed_lines(before: &str, after: &str) -> Vec<String> {
    assert_eq!(before.lines().count(), after.lines().count());
    before
        .lines()
        .zip(after.lines())
        .filter(|(a, b)| a != b)
        .map(|(_, b)| b.trim().to_owned())
        .collect()
}

/// `value` with its whole-number floats as a browser has them.
fn as_browser(value: &Value) -> Value {
    match value {
        Value::Array(items) => items.iter().map(as_browser).collect(),
        Value::Object(map) => map
            .iter()
            .map(|(key, member)| (key.clone(), as_browser(member)))
            .collect::<serde_json::Map<_, _>>()
            .into(),
        Value::Number(num) if num.is_f64() => {
            let float = num.as_f64().expect("float");
            #[allow(clippy::cast_possible_truncation)]
            if float.fract() == 0.0 && float.abs() < 1e9 {
                json!(float as i64)
            } else {
                value.clone()
            }
        }
        other => other.clone(),
    }
}

fn pretty(value: &Value) -> String {
    format!("{}\n", serde_json::to_string_pretty(value).expect("pretty"))
}

/// Sign a pack as the studio's Check does.
fn sign(doc: &mut Value) -> String {
    doc["manifest"]["digest"] = json!("0".repeat(64));
    let pack = mush_content::parse_pack(&doc.to_string()).expect("pack");
    doc["manifest"]["digest"] = json!(pack.computed_digest().expect("digest").to_hex());
    pretty(doc)
}

const LANE: &str = "lane/ceres_phobos.json";

fn shipped_lane() -> String {
    std::fs::read_to_string(
        Path::new(env!("CARGO_MANIFEST_DIR"))
            .join("../tacsim/content")
            .join(LANE),
    )
    .expect("the lane pack")
}

/// Commit the lane pack with its pin.
fn commit_lane(repo: &TempGitRepo, text: &str) {
    commit_file(repo, LANE, text);
    let pack = mush_content::load_pack(text).expect("the lane verifies");
    let pins = json!({ "lists": {}, "pins": { LANE: {
        "version": pack.manifest().version(),
        "digest": pack.manifest().digest().to_hex(),
    } } });
    let pins = Shipped::parse(&pins.to_string()).expect("pins");
    commit_file(repo, "shipped.json", &pins.to_text().expect("text"));
}

/// What a browser sends for one new price in the lane pack, with the old version to keep.
fn lane_edit(shipped: &str) -> (Value, Value) {
    let baseline = as_browser(&serde_json::from_str(shipped).expect("lane JSON"));
    let mut edited = baseline.clone();
    let version = edited["manifest"]["version"].as_u64().expect("version");
    edited["manifest"]["version"] = json!(version + 1);
    let price = price_in(&mut edited["entries"]).expect("a price");
    *price = json!(987_654);
    let files = json!([
        { "path": LANE, "baseline_content": pretty(&baseline), "content": sign(&mut edited) },
        { "path": format!("lane/ceres_phobos-v{version}.json"), "content": pretty(&baseline) }
    ]);
    (edited, files)
}

/// 53a, B-045 and B-216: the shipped lane pack holds numbers such as `10.0` and rows written by hand. A
/// browser sends one new price and the old version to keep; the pull request moves the lines of the
/// price, the version and the digest, and the old version is the file as it was. Once that is merged, the
/// same files are no change, although the author holds another digest.
#[tokio::test]
async fn content_pr_moves_only_the_edited_lines_of_the_lane_pack_and_keeps_its_old_version() {
    let shipped = shipped_lane();
    let repo = TempGitRepo::create();
    commit_lane(&repo, &shipped);
    let (edited, mut files) = lane_edit(&shipped);

    let (ok, preflight) = step(&repo, Step::Preflight, &json!({ "files": files })).await;
    assert!(ok);
    assert_eq!(preflight["ok"], json!(true), "{preflight}");

    let (ok, reply) = step(
        &repo,
        Step::Commit,
        &json!({ "branch_slug": "lane-price", "title": "one price", "files": files }),
    )
    .await;
    assert!(ok, "{reply}");
    let lane = committed(&repo, &reply, LANE);
    let changed = changed_lines(&shipped, &lane);
    assert_eq!(changed.len(), 3, "{changed:?}");
    assert!(changed[0].starts_with("\"version\""), "{changed:?}");
    assert!(changed[1].starts_with("\"digest\""), "{changed:?}");
    assert!(changed[2].contains("987654"), "{changed:?}");
    let pack = mush_content::load_pack(&lane).expect("the committed pack verifies");
    let digest = pack.manifest().digest().to_hex();
    assert_ne!(json!(digest), edited["manifest"]["digest"]);
    let notes = reply["notes"].as_array().expect("notes");
    assert_eq!(notes.len(), 1, "{notes:?}");
    assert!(notes[0].as_str().is_some_and(|note| note.contains(&digest)));
    assert_eq!(
        committed(&repo, &reply, files[1]["path"].as_str().expect("path")),
        shipped
    );

    let branch = reply["branch"].as_str().expect("branch");
    run_git(&repo.dir, &["merge", "--ff-only", branch]);
    files.as_array_mut().expect("files").push(json!({
        "path": "units/dray.json",
        "baseline_content": DRAY_ON_MAIN,
        "content": pretty(&json!({ "label": "Dray II" }))
    }));
    let (_, preflight) = step(&repo, Step::Preflight, &json!({ "files": files })).await;
    let statuses: Vec<_> = (0..3).map(|at| &preflight["files"][at]["status"]).collect();
    assert_eq!(statuses, ["unchanged", "unchanged", "clean"], "{preflight}");
    let (ok, reply) = step(
        &repo,
        Step::Commit,
        &json!({ "title": "one more file", "files": files }),
    )
    .await;
    assert!(ok, "{reply}");
    assert_eq!(
        reply["files_changed"],
        json!(["crates/tacsim/content/units/dray.json"])
    );
}

/// 53a, B-216: when the lane pack changed on the base branch, the author hears that, and not that the
/// old version they keep does not verify: nobody can sign that one.
#[tokio::test]
async fn content_pr_names_the_drift_and_not_the_kept_version_when_the_base_moved_on() {
    let shipped = shipped_lane();
    let repo = TempGitRepo::create();
    let mut moved: Value = serde_json::from_str(&shipped).expect("lane JSON");
    *price_in(&mut moved["entries"]).expect("a price") = json!(123_456);
    let moved = sign(&mut moved);
    commit_lane(&repo, &moved);
    let (_, mut files) = lane_edit(&shipped);

    let (ok, reply) = step(
        &repo,
        Step::Commit,
        &json!({ "title": "one price", "files": files }),
    )
    .await;
    assert!(!ok, "{reply}");
    assert_eq!(reply["files"].as_array().map(Vec::len), Some(1), "{reply}");
    assert_eq!(reply["files"][0]["base_content"], json!(moved));

    let (_, preflight) = step(&repo, Step::Preflight, &json!({ "files": files })).await;
    assert_eq!(preflight["files"][0]["status"], json!("upstream_drift"));
    assert_eq!(preflight["files"][1]["status"], json!("new_file"));
    assert_eq!(preflight["has_errors"], json!(false), "{preflight}");

    // A pack that is no copy of the drifted one still has to verify.
    files[1]["content"] = json!(pretty(&json!({ "manifest": { "id": "tacsim.lane.x" } })));
    let (_, preflight) = step(&repo, Step::Preflight, &json!({ "files": files })).await;
    assert_eq!(preflight["files"][1]["status"], json!("invalid"));
}

/// The first whole-number price in a document.
fn price_in(value: &mut Value) -> Option<&mut Value> {
    match value {
        Value::Object(map) => map.iter_mut().find_map(|(key, member)| {
            if key.starts_with("price") && member.is_u64() {
                Some(member)
            } else {
                price_in(member)
            }
        }),
        Value::Array(items) => items.iter_mut().find_map(price_in),
        _ => None,
    }
}

/// A file that another file of the request names by the digest of its text is written as it was sent,
/// and so is one whose text on the base branch cannot be edited. The reply says so.
#[tokio::test]
async fn content_pr_writes_a_file_whole_when_its_layout_cannot_stay_and_says_so() {
    let repo = TempGitRepo::create();
    let envelope = "{ \"ops\": 1, \"name\": \"drill\" }\n";
    let twice = "{ \"a\": 1, \"a\": 2 }\n";
    commit_file(&repo, "minds/house/drill.envelope.json", envelope);
    commit_file(
        &repo,
        "minds/house/drill.manifest.json",
        "{ \"name\": \"drill\" }\n",
    );
    commit_file(&repo, "minds/twice.json", twice);

    let sent = pretty(&json!({ "name": "drill", "ops": 2 }));
    let hash: String = Sha256::digest(sent.as_bytes())
        .iter()
        .map(|b| format!("{b:02x}"))
        .collect();
    let envelope_file = json!({
        "path": "minds/house/drill.envelope.json", "baseline_content": envelope, "content": sent
    });
    let manifest = pretty(&json!({ "name": "drill", "envelope_sha256": hash }));
    let (ok, reply) = step(&repo, Step::Commit,
        &json!({ "title": "drill", "files": [
            envelope_file,
            { "path": "minds/house/drill.manifest.json", "baseline_content": "{ \"name\": \"drill\" }", "content": manifest },
            { "path": "minds/twice.json", "baseline_content": twice, "content": "{\n  \"a\": 3\n}\n" }
        ] }),
    )
    .await;
    assert!(ok, "{reply}");
    assert_eq!(
        committed(&repo, &reply, "minds/house/drill.envelope.json"),
        sent
    );
    let notes = reply["notes"].to_string();
    assert!(
        notes.contains("drill.manifest.json` holds the digest"),
        "{notes}"
    );
    assert!(notes.contains("twice.json` is written whole"), "{notes}");
    assert_eq!(reply["notes"].as_array().map(Vec::len), Some(2), "{notes}");

    // On its own the same edit keeps the layout.
    let (_, reply) = step(
        &repo,
        Step::Commit,
        &json!({ "title": "drill", "files": [envelope_file] }),
    )
    .await;
    assert_eq!(
        committed(&repo, &reply, "minds/house/drill.envelope.json"),
        "{ \"ops\": 2, \"name\": \"drill\" }\n"
    );
    assert_eq!(reply["notes"], json!([]));
}

/// 53a, B-224 and B-225: with pushing on, a second request under the same name gets a branch of its own,
/// and a push whose pull request could not be opened says both. The remote is a folder, so `gh`, where
/// there is one, refuses it without asking GitHub.
#[tokio::test]
async fn content_pr_pushes_twice_under_one_name_and_reports_a_missing_pull_request() {
    let repo = TempGitRepo::create();
    let origin = add_origin(&repo);

    let mut branches = Vec::new();
    for label in ["Dray II", "Dray III"] {
        let (ok, reply) = step(
            &repo,
            Step::Push,
            &json!({ "branch_slug": "content-update", "title": "one label", "files": [{
                "path": "units/dray.json",
                "baseline_content": DRAY_ON_MAIN,
                "content": pretty(&json!({ "label": label }))
            }] }),
        )
        .await;
        assert!(ok, "{label}: {reply}");
        assert_eq!(reply["pushed"], json!(true));
        assert_eq!(reply["pr_url"], Value::Null);
        assert!(
            reply["pr_error"]
                .as_str()
                .is_some_and(|err| err.contains("gh")),
            "{reply}"
        );
        // The local branch is gone after the push, so only the last step is left to do.
        let next = reply["next_command"].as_str().expect("next command");
        assert!(next.starts_with("gh pr create "), "{next}");
        branches.push(reply["branch"].as_str().expect("branch").to_owned());
    }
    assert_ne!(branches[0], branches[1]);
    let on_origin = run_git(&origin, &["branch", "--list", "content-studio/*"]);
    assert!(
        branches.iter().all(|name| on_origin.contains(name)),
        "{on_origin}"
    );
    assert_eq!(
        run_git(&repo.dir, &["branch", "--list", "content-studio/*"]),
        ""
    );
}

/// 53a, B-433: a pushed branch is only on origin, and its pull request is open until the branch is merged
/// or deleted there.
#[tokio::test]
async fn content_pr_lists_the_studio_branches_of_origin_until_they_are_merged_or_deleted() {
    let repo = TempGitRepo::create();
    let origin = add_origin(&repo);
    let mut pushed = Vec::new();
    for slug in ["first", "second"] {
        let (ok, reply) = step(
            &repo,
            Step::Push,
            &json!({ "branch_slug": slug, "files": [{
                "path": format!("units/{slug}.json"),
                "content": pretty(&json!({ "label": slug }))
            }] }),
        )
        .await;
        assert!(ok, "{reply}");
        assert_eq!(reply["pushed"], json!(true));
        pushed.push(reply["branch"].as_str().expect("branch").to_owned());
    }
    // Another server pushed this one, so the checkout has never seen it.
    let elsewhere = "content-studio/elsewhere".to_owned();
    run_git(&origin, &["branch", &elsewhere, &pushed[0]]);

    let listed = |reply: &Value| -> Vec<String> {
        let mut names: Vec<String> = reply["studio_branches"]
            .as_array()
            .expect("studio_branches")
            .iter()
            .map(|branch| {
                assert_eq!(branch["ahead_of_base"], json!(1), "{branch}");
                branch["branch"].as_str().expect("name").to_owned()
            })
            .collect();
        names.sort();
        names
    };
    let open = vec![elsewhere.clone(), pushed[0].clone(), pushed[1].clone()];
    assert_eq!(listed(&clean_preflight(&repo).await), open);
    // The first is merged and its branch stays; the last is closed and its branch goes.
    run_git(&origin, &["branch", "-f", "main", &pushed[0]]);
    run_git(&origin, &["branch", "-D", &pushed[1]]);
    assert_eq!(listed(&clean_preflight(&repo).await), Vec::<String>::new());
}

/// 53a, B-434: a comparison with a base branch that could not be fetched says that it may be old.
#[tokio::test]
async fn content_pr_says_that_the_base_may_be_old_when_the_fetch_fails() {
    let repo = TempGitRepo::create();
    let origin = add_origin(&repo);
    assert_eq!(clean_preflight(&repo).await["base_stale"], Value::Null);

    std::fs::rename(&origin, origin.with_extension("gone")).expect("take origin away");
    let reply = clean_preflight(&repo).await;
    let said = reply["base_stale"].as_str().expect("a reason");
    assert!(
        said.starts_with("`main` could not be fetched from origin, so its commit may be old: "),
        "{said}"
    );
    let (ok, reply) = step(
        &repo,
        Step::DryRun,
        &json!({ "files": [{ "path": "units/new.json", "content": "{}" }] }),
    )
    .await;
    assert!(ok, "{reply}");
    // A new file that is no pack joins no list, and its author hears that too.
    for (at, said) in ["is a new file and no pack", "its commit may be old"]
        .iter()
        .enumerate()
    {
        assert!(
            reply["notes"][at]
                .as_str()
                .is_some_and(|note| note.contains(said)),
            "{reply}"
        );
    }

    // What the old commit refuses may be right on origin.
    let edit = |baseline: &str, content: &str| {
        json!({ "files": [{
            "path": "units/dray.json", "baseline_content": baseline, "content": content
        }] })
    };
    let newer = pretty(&json!({ "label": "Dray of a newer build" }));
    for request in [edit(&newer, "{}"), edit(DRAY_ON_MAIN, DRAY_ON_MAIN)] {
        let (ok, reply) = step(&repo, Step::Commit, &request).await;
        assert!(!ok, "{reply}");
        assert!(
            reply["error"]
                .as_str()
                .is_some_and(|error| error.contains("its commit may be old")),
            "{reply}"
        );
    }
}

/// A path as a shell reads it, on Windows too.
fn slashes(path: &Path) -> String {
    path.to_string_lossy().replace('\\', "/")
}

/// R1-09-03: two runs may fetch into one checkout at the same moment. The one that finds a branch locked asks
/// again, and works on the new commit.
#[tokio::test]
async fn a_fetch_that_meets_another_run_is_tried_again() {
    let repo = TempGitRepo::create();
    add_origin(&repo);
    let old = run_git(&repo.dir, &["rev-parse", "main"]);
    commit_file(&repo, "units/newer.json", "{}\n");
    let new = run_git(&repo.dir, &["rev-parse", "main"]);
    run_git(&repo.dir, &["push", "origin", "main"]);
    run_git(&repo.dir, &["update-ref", "refs/remotes/origin/main", &old]);
    std::fs::write(repo.dir.join(".git/refs/remotes/origin/main.lock"), "").expect("a lock");
    // The other run is done when origin is asked for the second time.
    let script = "if [ -e asked ]; then rm -f refs/remotes/origin/main.lock; fi\n: > asked\nexec git upload-pack \"$@\"\n";
    let origin = repo.dir.join(".git/origin.sh");
    std::fs::write(
        &origin,
        format!("cd '{}'\n{script}", slashes(&repo.dir.join(".git"))),
    )
    .expect("the script");
    let ask = format!("sh '{}'", slashes(&origin));
    run_git(&repo.dir, &["config", "remote.origin.uploadpack", &ask]);
    let reply = clean_preflight(&repo).await;
    assert_eq!(reply["base_stale"], Value::Null);
    assert_eq!(reply["base_sha"], json!(new[..12]));
}

/// 53a, B-436: preflight names the commit of the base branch, whatever the checkout has checked out.
#[tokio::test]
async fn content_pr_preflight_names_the_commit_of_the_base_branch() {
    let repo = TempGitRepo::create();
    let old_main = run_git(&repo.dir, &["rev-parse", "main"]);
    run_git(&repo.dir, &["checkout", "-b", "work"]);
    commit_file(&repo, "units/work.json", "{}\n");
    assert_eq!(
        clean_preflight(&repo).await["base_sha"],
        json!(old_main[..12])
    );

    // Origin's main is ahead of the local one.
    add_origin(&repo);
    run_git(&repo.dir, &["push", "origin", "work:main"]);
    commit_file(&repo, "units/more_work.json", "{}\n");
    let new_main = run_git(&repo.dir, &["rev-parse", "origin/main"]);
    assert_ne!(new_main, old_main);
    assert_eq!(
        clean_preflight(&repo).await["base_sha"],
        json!(new_main[..12])
    );
}

/// 53a, B-437: a run removes the worktree that a stopped run left. The module's own test says which
/// ones stay.
#[tokio::test]
async fn content_pr_removes_a_leftover_worktree() {
    let repo = TempGitRepo::create();
    // No system gives a process this id.
    let left = std::env::temp_dir().join(format!(
        "rustmush-cs-pr-{}-1-start-of-{}",
        u32::MAX,
        std::process::id()
    ));
    let left_name = left.to_string_lossy().into_owned();
    run_git(&repo.dir, &["worktree", "add", "--detach", &left_name]);
    let fields = json!({ "files": [{ "path": "units/new.json", "content": "{}" }] });
    assert!(step(&repo, Step::DryRun, &fields).await.0);
    assert!(!left.exists());
    assert!(!run_git(&repo.dir, &["worktree", "list"]).contains("start-of-"));
}

/// Apply the bundle that a studio client gives out for `files` to the folder of `repo`.
fn apply_bundle(repo: &TempGitRepo, files: &Value) -> Result<AppliedBundle, String> {
    apply_content_bundle(&bundle_text(files), &repo.dir)
}

fn bundle_text(files: &Value) -> String {
    set_of(&json!({ "files": files }))
}

/// 53a, B-044 and B-045: a bundle applied to the checkout itself. One new price in the shipped lane pack
/// changes the lines of the price, the version and the digest, and applied again it changes nothing.
#[test]
fn an_offline_bundle_moves_only_the_edited_lines_and_the_pin() {
    let shipped = shipped_lane();
    let repo = TempGitRepo::create();
    commit_lane(&repo, &shipped);
    let (_, files) = lane_edit(&shipped);

    let applied = apply_bundle(&repo, &files).expect("applied");
    let lane_path = format!("crates/tacsim/content/{LANE}");
    let kept_path = files[1]["path"].as_str().expect("the kept version");
    let kept_path = format!("crates/tacsim/content/{kept_path}");
    assert_eq!(applied.written, [&*lane_path, &*kept_path, PINS]);
    let read = |path: &str| std::fs::read_to_string(repo.dir.join(path)).expect("read back");
    let lane = read(&lane_path);
    assert_eq!(changed_lines(&shipped, &lane).len(), 3);
    assert_eq!(
        run_git(&repo.dir, &["diff", "--numstat"]),
        format!("3\t3\t{lane_path}\n1\t1\t{PINS}")
    );
    let digest = mush_content::load_pack(&lane)
        .expect("the pack in the checkout verifies")
        .manifest()
        .digest()
        .to_hex();
    assert!(applied.notes[0].contains(&digest), "{:?}", applied.notes);
    assert!(read(PINS).contains(&digest));
    assert_eq!(read(&kept_path), shipped);

    let again = apply_bundle(&repo, &files).expect("applied again");
    assert_eq!(again.written, Vec::<String>::new());
    assert_eq!(again.unchanged, [lane_path.clone(), kept_path]);
    assert_eq!(read(&lane_path), lane);
}

/// 53a, B-044: a bundle that would undo newer work in the checkout names the file and writes nothing, not
/// even its other files.
#[test]
fn an_offline_bundle_is_refused_by_file_name_when_the_checkout_moved_on() {
    // The hash that both clients send for this text; see `content_pr_takes_a_client_hash_of_whole_number_floats`.
    const CLIENT_HASH: &str = "deb4a117b88c55182e3feea84bee06212918918f5b3355ce2b0a1c89a74490d2";
    let shipped = "{ \"b\": [10.0, -0.5, 0.0, 12, 0.000063129, -1.5e-7, 2e22], \"a\": { \"9\": 1.25, \"10\": \"caf\u{e9}\" } }\n";
    let sent = shipped.replace("10.0", "11").replace("0.0,", "0,");
    let repo = TempGitRepo::create();
    let dray = repo.dir.join("crates/tacsim/content/units/dray.json");
    let bundle = json!([
        { "path": "units/new.json", "content": "{}\n" },
        { "path": "units/dray.json", "baseline_sha256": CLIENT_HASH, "content": sent }
    ]);
    let refused = |files: &Value, reasons: &[&str]| {
        let err = apply_bundle(&repo, files).expect_err(reasons[0]);
        for reason in reasons.iter().chain(&["Nothing was written."]) {
            assert!(err.contains(reason), "{reason}: {err}");
        }
        assert_eq!(run_git(&repo.dir, &["status", "--porcelain"]), "", "{err}");
    };

    // Git takes a folder away with its last file, so there is one more.
    commit_file(&repo, "units/other.json", "{}\n");
    // Overnight a row came in that the author never saw.
    let newer = shipped.replace("12,", "12, 13,");
    commit_file(&repo, "units/dray.json", &newer);
    refused(
        &bundle,
        &["`crates/tacsim/content/units/dray.json`: Base branch file changed"],
    );
    // A bundle from a client that sent no baselines cannot say what its author saw.
    refused(
        &json!([{ "path": "units/dray.json", "content": sent }]),
        &["units/dray.json`: File exists", "no baseline"],
    );
    run_git(&repo.dir, &["rm", "crates/tacsim/content/units/dray.json"]);
    run_git(&repo.dir, &["commit", "-m", "dray is gone"]);
    refused(&bundle, &["units/dray.json` started from a text"]);

    commit_file(&repo, "units/dray.json", shipped);
    let applied = apply_bundle(&repo, &bundle).expect("the text that the author started from");
    assert_eq!(applied.written.len(), 2);
    assert_eq!(
        std::fs::read_to_string(&dray).expect("dray"),
        shipped.replace("10.0", "11")
    );
}

/// The paths and packs of a bundle are held to the rules of `/pr`.
#[test]
fn an_offline_bundle_keeps_to_the_content_folders() {
    let repo = TempGitRepo::create();
    let outside = repo.dir.join("outside");
    std::fs::create_dir_all(&outside).expect("mkdir");
    link_folder(&outside, &repo.dir.join("crates/tacsim/content/link"));
    let unsigned = json!({ "manifest": { "id": "tacsim.pack.x", "version": 1 }, "entries": {} });
    for (path, content, reason) in [
        ("../Cargo.toml", "{}".to_owned(), "must end with one of"),
        ("../evil.json", "{}".to_owned(), "not a plain path"),
        ("crates/tacsim/src/x.json", "{}".to_owned(), "allowlist"),
        ("link/x.json", "{}".to_owned(), "through the symlink"),
        ("units/x.json", "{ no".to_owned(), "not valid JSON"),
        ("units/x.json", pretty(&unsigned), "pack verification"),
    ] {
        let err = apply_bundle(&repo, &json!([{ "path": path, "content": content }]))
            .expect_err("refused");
        assert!(err.contains(reason), "{path}: {err}");
    }
    assert_eq!(std::fs::read_dir(&outside).expect("outside").count(), 0);

    let design = json!([{ "path": "units/design_x.json", "content": "{}\n" }]);
    let elsewhere = apply_content_bundle(&bundle_text(&design), &outside).expect_err("no checkout");
    assert!(
        elsewhere.contains("not the root of a checkout"),
        "{elsewhere}"
    );
    let applied = apply_bundle(&repo, &design).expect("a new file");
    assert_eq!(
        applied.written,
        ["crates/tacsim/content/units/design_x.json"]
    );
}

/// R1-09-01: the path is the key of the pin, so a second spelling of a name would write a pinned pack, or
/// the file of the pins, past the rules that hold for it.
#[tokio::test]
async fn a_path_is_taken_in_one_plain_spelling_only() {
    let repo = TempGitRepo::create();
    commit_file(
        &repo,
        "cast/crew.json",
        &make_signed_pack_json("cast.crew", 1),
    );
    let other = make_signed_pack_json("cast.crew_two", 1);
    let one = |path: &str| json!([{ "path": path, "content": other }]);
    let two =
        |a: &str, b: &str| json!([{ "path": a, "content": "{}" }, { "path": b, "content": "{}" }]);
    for (files, reason) in [
        (one("cast//crew.json"), "not a plain path"),
        (one("cast/./crew.json"), "not a plain path"),
        (one("./cast/crew.json"), "not a plain path"),
        (one("cast./crew.json"), "not a plain path"),
        (one("CAST~1/crew.json"), "not a plain path"),
        (one(".//shipped.json"), "not a plain path"),
        (one("Shipped.json"), "is written when a set is applied"),
        (
            one("cast/Crew.json"),
            "`Crew.json` where `crew.json` is there",
        ),
        (one("Cast/new.json"), "`Cast` where `cast` is there"),
        (two("quests/a.json", "quests/A.json"), "is there"),
        (two("quests/a.json", "Quests/b.json"), "is there"),
    ] {
        let fields = json!({ "title": "paths", "files": files });
        let (_, preflight) = step(&repo, Step::Preflight, &fields).await;
        let row = &preflight["files"][0];
        assert_eq!(row["status"], json!("invalid"), "{files}: {preflight}");
        let detail = row["detail"].as_str().expect("detail");
        assert!(detail.contains(reason), "{files}: {detail}");
        let (ok, reply) = step(&repo, Step::DryRun, &fields).await;
        assert!(!ok, "{files}: {reply}");
        let error = reply["error"].as_str().expect("error");
        assert!(error.contains(reason), "{files}: {error}");
        let error = apply_bundle(&repo, &files).expect_err("refused");
        assert!(error.contains(reason), "{files}: {error}");
        assert_eq!(run_git(&repo.dir, &["status", "--porcelain"]), "");
    }
}

/// The commands that a client copies go on only after the program succeeds.
#[test]
fn the_offline_program_fails_when_the_bundle_is_refused() {
    let repo = TempGitRepo::create();
    let bundle = repo.dir.join("content-studio-pr-bundle.json");
    let run = |baseline: &str| {
        let files = json!([{
            "path": "units/dray.json", "baseline_content": baseline, "content": "{ \"label\": \"Dray II\" }"
        }]);
        std::fs::write(&bundle, bundle_text(&files)).expect("write bundle");
        Command::new(env!("CARGO_BIN_EXE_content-pr"))
            .arg("apply")
            .args([&bundle, &repo.dir])
            .output()
            .expect("run the program")
    };
    let refused = run("{ \"label\": \"Dray 0\" }");
    assert!(!refused.status.success());
    let said = String::from_utf8_lossy(&refused.stderr).into_owned();
    assert!(said.contains("units/dray.json"), "{said}");
    let applied = run(DRAY_ON_MAIN);
    assert!(applied.status.success());
    let said = String::from_utf8_lossy(&applied.stdout).into_owned();
    assert_eq!(said.trim(), "wrote crates/tacsim/content/units/dray.json");
}

/// Link a folder: a symlink, or on Windows a junction, which needs no special right.
fn link_folder(target: &Path, link: &Path) {
    #[cfg(unix)]
    std::os::unix::fs::symlink(target, link).expect("symlink");
    #[cfg(windows)]
    {
        // To `cmd` a slash starts a switch.
        let path = |at: &Path| at.to_string_lossy().replace('/', "\\");
        let made = Command::new("cmd")
            .args(["/C", "mklink", "/J", &path(link), &path(target)])
            .output()
            .expect("mklink");
        assert!(made.status.success(), "{made:?}");
    }
}

/// Q-53-23: a commit names who wrote the change, as text. Nothing of the name or of the author's own words
/// becomes an identity that git or GitHub reads.
#[tokio::test]
async fn a_commit_names_its_author_as_text_and_never_as_an_identity() {
    let repo = TempGitRepo::create();
    let set = |author: &str| {
        pretty(&json!({
            "schema": 1,
            "author": author,
            "title": "one label",
            "body": "Why.\n\nCo-authored-by: Someone Else <else@example.com>",
            "files": [{ "path": "units/new.json", "content": "{}\n" }]
        }))
    };
    let log = |reply: &Value, format: &str| {
        let branch = reply["branch"].as_str().expect("branch");
        run_git(
            &repo.dir,
            &["log", "-1", &format!("--format={format}"), branch],
        )
    };
    for (given, shown) in [
        (AUTHOR, AUTHOR),
        (
            "  Zoë\n\nSigned-off-by: @root <root@example.com>",
            "Zoë Signed-off-by root rootexample.com",
        ),
    ] {
        let answer = run(Step::Commit, &set(given), &repo.dir).await;
        assert!(answer.ok, "{}", answer.body);
        let message = log(&answer.body, "%B");
        assert_eq!(
            message.trim_end().lines().last(),
            Some(&*format!("Written in the Content Studio by: {shown}"))
        );
        assert_eq!(
            log(&answer.body, "%an <%ae>"),
            "RustMUSH Content Studio <content-studio@rustmush.local>"
        );
        assert_eq!(log(&answer.body, "%(trailers:key=Co-authored-by)"), "");
    }
    for nobody in ["", " \n", "@<>"] {
        for to in [Step::DryRun, Step::Commit] {
            let answer = run(to, &set(nobody), &repo.dir).await;
            assert!(!answer.ok);
            let error = answer.body["error"].as_str().expect("error").to_owned();
            assert!(error.contains("does not name who wrote it"), "{error}");
        }
    }
}

/// Q-53-25: a set never writes the pins itself, and content that moves without its version is refused by
/// name at every step.
#[tokio::test]
async fn a_digest_that_moves_without_its_version_is_refused() {
    let shipped = shipped_lane();
    let repo = TempGitRepo::create();
    commit_lane(&repo, &shipped);
    let baseline = as_browser(&serde_json::from_str(&shipped).expect("lane JSON"));
    let mut edited = baseline.clone();
    *price_in(&mut edited["entries"]).expect("a price") = json!(987_654);
    let files = json!([
        { "path": LANE, "baseline_content": pretty(&baseline), "content": sign(&mut edited) }
    ]);
    let said = |text: &str| {
        assert!(text.contains("its version did not"), "{text}");
    };
    for to in [Step::DryRun, Step::Commit] {
        let (ok, reply) = step(&repo, to, &json!({ "files": files })).await;
        assert!(!ok, "{reply}");
        let error = reply["error"].as_str().expect("error");
        assert!(error.contains(LANE), "{error}");
        said(error);
    }
    let (_, preflight) = step(&repo, Step::Preflight, &json!({ "files": files })).await;
    assert_eq!(preflight["files"][0]["status"], json!("invalid"));
    said(preflight["files"][0]["detail"].as_str().expect("detail"));
    said(&apply_bundle(&repo, &files).expect_err("refused"));
    assert_eq!(run_git(&repo.dir, &["status", "--porcelain"]), "");

    let pins = json!([{ "path": "shipped.json", "content": "{}" }]);
    let (ok, reply) = step(&repo, Step::DryRun, &json!({ "files": pins })).await;
    assert!(
        !ok && reply["error"]
            .as_str()
            .is_some_and(|e| e.contains("leave it out")),
        "{reply}"
    );
}

/// Put the content folder of the game into `repo`, and commit it.
fn commit_shipped_content(repo: &TempGitRepo) {
    fn copy(from: &Path, to: &Path) {
        std::fs::create_dir_all(to).expect("mkdir");
        for entry in std::fs::read_dir(from).expect("a folder") {
            let entry = entry.expect("an entry");
            let to = to.join(entry.file_name());
            if entry.path().is_dir() {
                copy(&entry.path(), &to);
            } else {
                std::fs::copy(entry.path(), to).expect("copy");
            }
        }
    }
    let content = Path::new(env!("CARGO_MANIFEST_DIR")).join("../tacsim/content");
    copy(&content, &repo.dir.join("crates/tacsim/content"));
    std::fs::remove_file(repo.dir.join("crates/tacsim/content/units/dray.json")).ok();
    copy(
        &content.join("units"),
        &repo.dir.join("crates/tacsim/content/units"),
    );
    run_git(&repo.dir, &["add", "."]);
    run_git(&repo.dir, &["commit", "-m", "the game's content"]);
}

/// Q-53-25, the whole way: a small edit of a pinned pack and a new pack go through the program, and the
/// branch passes the check that CI runs over the content folder
/// (`every_shipped_file_is_the_one_that_its_pin_names` in tacsim), with no change outside the content.
#[tokio::test]
async fn a_studio_set_passes_the_check_of_the_pins_with_no_rust_edit() {
    let repo = TempGitRepo::create();
    commit_shipped_content(&repo);
    let content = repo.dir.join("crates/tacsim/content");
    assert_eq!(check_folder(&content), Ok(Vec::new()));

    let path = "quests/port_connections.json";
    let shipped = std::fs::read_to_string(content.join(path)).expect("the quests");
    let baseline: Value = serde_json::from_str(&shipped).expect("JSON");
    let mut edited = baseline.clone();
    let version = edited["manifest"]["version"].as_u64().expect("version");
    edited["manifest"]["version"] = json!(version + 1);
    let (_, entry) = edited["entries"]
        .as_object_mut()
        .expect("entries")
        .iter_mut()
        .next()
        .expect("a quest");
    entry["def"]["title"] = json!("One Better Title");
    let new = make_signed_pack_json("tacsim.quests.new_arc", 1);
    let set = json!({ "title": "one title and one arc", "files": [
        { "path": path, "baseline_content": pretty(&baseline), "content": sign(&mut edited) },
        { "path": "quests/new_arc.json", "content": new },
    ] });
    let (ok, reply) = step(&repo, Step::Commit, &set).await;
    assert!(ok, "{reply}");
    assert_eq!(
        reply["files_changed"],
        json!([
            "crates/tacsim/content/quests/new_arc.json",
            format!("crates/tacsim/content/{path}"),
            PINS
        ])
    );
    run_git(
        &repo.dir,
        &[
            "merge",
            "--ff-only",
            reply["branch"].as_str().expect("branch"),
        ],
    );
    assert_eq!(check_folder(&content), Ok(Vec::new()));
    let pins =
        Shipped::parse(&std::fs::read_to_string(repo.dir.join(PINS)).expect("pins")).expect("pins");
    assert_eq!(
        pins.lists["quests"].last().map(String::as_str),
        Some("quests/new_arc.json")
    );
    let pin = &pins.pins[path];
    assert_eq!(
        (pin.version, pin.retired[0].version),
        (version + 1, version)
    );

    // The same content by hand: signed again under its old version, it fails, with or without its pin.
    let moved = std::fs::read_to_string(content.join(path)).expect("the quests");
    let mut again: Value = serde_json::from_str(&moved).expect("JSON");
    again["manifest"]["version"] = json!(version);
    std::fs::write(content.join(path), sign(&mut again)).expect("write");
    let faults = check_folder(&content).expect("readable");
    assert!(
        faults.len() == 1 && faults[0].contains("its pin names version"),
        "{faults:?}"
    );
    let mut hand = pins.clone();
    let row = hand.pins.get_mut(path).expect("a pin");
    row.version = version;
    row.digest = again["manifest"]["digest"]
        .as_str()
        .expect("digest")
        .to_owned();
    std::fs::write(repo.dir.join(PINS), hand.to_text().expect("text")).expect("write");
    let faults = check_folder(&content).expect("readable");
    assert!(
        faults.len() == 1 && faults[0].contains("its version did not"),
        "{faults:?}"
    );
}

/// Both studio clients compute this hash for the files that they have staged
/// (`web/src/lib/content/workspace-pr.test.ts` and Unity's `TacSimContentPrCoordinatorTests.cs`), and show an
/// answer only when it is the same.
#[tokio::test]
async fn an_answer_says_which_files_it_is_about() {
    const HASH: &str = "65d084186999d3a2e2f50a1fca0bcbe536434063ce0d935b56077178977ff01c";
    let repo = TempGitRepo::create();
    let set = json!({ "files": [
        { "path": "crates/tacsim/content/units/dray.json", "content": "{}\n" }
    ] });
    // The first is refused, since the file is there and the set names no baseline. The second compares.
    for to in [Step::Commit, Step::Preflight] {
        let (_, reply) = step(&repo, to, &set).await;
        assert_eq!(reply["files_sha256"], json!(HASH), "{to:?}: {reply}");
    }
}

/// Q-53-23: no part of the server links the program or its credentials' way to a checkout.
#[test]
fn no_other_crate_links_the_program() {
    let crates = Path::new(env!("CARGO_MANIFEST_DIR")).join("..");
    for entry in std::fs::read_dir(crates).expect("the crates") {
        let manifest = entry.expect("an entry").path().join("Cargo.toml");
        let Ok(text) = std::fs::read_to_string(&manifest) else {
            continue;
        };
        let own = text.contains("name = \"mush-content-pr\"");
        assert!(
            own || !text.contains("mush-content-pr"),
            "{}",
            manifest.display()
        );
    }
}
