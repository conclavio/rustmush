//! In-game bug report submission and pollable queue (`/api/bug-reports`).
//!
//! Players submit a description, optional context metadata (character, room,
//! stage, client commit, recent log lines), and an optional JPEG/PNG
//! screenshot encoded as base64. Reports are persisted atomically into
//! [`crate::WebConfig::bug_reports_dir`] as `<id>.json` plus optional
//! `<id>.jpg` / `<id>.png` so operators or automated triage agents can poll
//! them either over HTTP (with [`crate::WebConfig::bug_reports_poll_token`] or
//! `RUSTMUSH_BUG_POLL_TOKEN`) or directly from disk.

use std::net::SocketAddr;
use std::path::{Path, PathBuf};
use std::sync::atomic::{AtomicU64, Ordering};
use std::time::{SystemTime, UNIX_EPOCH};

use axum::Json;
use axum::extract::{ConnectInfo, Path as AxumPath, Query, State};
use axum::http::{HeaderMap, HeaderValue, StatusCode, header};
use axum::response::{IntoResponse, Response};
use serde::{Deserialize, Serialize};

use crate::app::AppState;
use crate::hooks::TokenVerdict;
use crate::ip::client_ip;

/// Hard request body cap for `POST /api/bug-reports` (4 MiB — fits base64
/// overhead for a 2.5 MiB screenshot plus metadata JSON).
pub(crate) const BUG_REPORT_BODY_LIMIT_BYTES: usize = 4 * 1024 * 1024;

/// Maximum decoded screenshot size (2.5 MiB).
const MAX_SCREENSHOT_BYTES: usize = 2_621_440;

/// Maximum UTF-8 bytes accepted for the bug description.
const MAX_DESCRIPTION_BYTES: usize = 4_096;

/// Maximum number of queued report JSON files on disk before refusing new
/// submissions (protects server storage from runaway queues).
const MAX_QUEUED_REPORTS: usize = 500;

/// Maximum recent log lines attached to one report.
const MAX_LOG_LINES: usize = 40;

/// Maximum UTF-8 bytes per attached log line.
const MAX_LOG_LINE_BYTES: usize = 400;

static NEXT_REPORT_SEQ: AtomicU64 = AtomicU64::new(1);

#[derive(Deserialize)]
pub(crate) struct SubmitBugReportReq {
    description: String,
    #[serde(default)]
    category: String,
    #[serde(default)]
    character: String,
    #[serde(default)]
    room: String,
    #[serde(default)]
    stage: String,
    #[serde(default)]
    client_version: String,
    #[serde(default)]
    client_commit: String,
    #[serde(default)]
    platform: String,
    #[serde(default)]
    recent_logs: Vec<String>,
    #[serde(default)]
    screenshot_base64: Option<String>,
}

#[derive(Clone, Debug, Serialize, Deserialize)]
pub(crate) struct StoredBugReport {
    pub id: String,
    pub status: String,
    pub received_at_unix: u64,
    pub account: String,
    pub character: String,
    pub category: String,
    pub description: String,
    pub room: String,
    pub stage: String,
    pub client_version: String,
    pub client_commit: String,
    pub platform: String,
    pub recent_logs: Vec<String>,
    pub screenshot_file: Option<String>,
    pub screenshot_mime: Option<String>,
    pub screenshot_bytes: usize,
}

#[derive(Serialize)]
struct SubmitBugReportResp {
    id: String,
    status: String,
    received_at_unix: u64,
    screenshot_bytes: usize,
}

#[derive(Deserialize, Default)]
pub(crate) struct ListBugReportsQuery {
    #[serde(default)]
    status: Option<String>,
}

#[derive(Serialize)]
struct ListBugReportsResp {
    reports: Vec<BugReportListItem>,
}

#[derive(Serialize)]
struct BugReportListItem {
    #[serde(flatten)]
    report: StoredBugReport,
    screenshot_url: Option<String>,
}

enum CallerAuth {
    Operator,
    Account(String),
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

fn configured_poll_token(state: &AppState) -> Option<String> {
    state
        .config
        .bug_reports_poll_token
        .clone()
        .or_else(|| std::env::var("RUSTMUSH_BUG_POLL_TOKEN").ok())
        .map(|s| s.trim().to_owned())
        .filter(|s| !s.is_empty())
}

fn is_valid_report_id(id: &str) -> bool {
    let Some(rest) = id.strip_prefix("br_") else {
        return false;
    };
    let mut parts = rest.split('_');
    let (Some(ts), Some(seq), None) = (parts.next(), parts.next(), parts.next()) else {
        return false;
    };
    !ts.is_empty()
        && ts.len() <= 20
        && ts.bytes().all(|b| b.is_ascii_digit())
        && !seq.is_empty()
        && seq.len() <= 20
        && seq.bytes().all(|b| b.is_ascii_digit())
}

fn truncate_utf8(input: &str, max_bytes: usize) -> String {
    let trimmed = input.trim();
    if trimmed.len() <= max_bytes {
        return trimmed.to_owned();
    }
    let mut end = max_bytes;
    while end > 0 && !trimmed.is_char_boundary(end) {
        end -= 1;
    }
    trimmed[..end].to_owned()
}

fn sanitize_category(raw: &str) -> String {
    let cleaned = raw.trim().to_ascii_lowercase();
    match cleaned.as_str() {
        "ui" | "3d" | "gameplay" | "network" | "web" | "other" => cleaned,
        _ => "gameplay".to_owned(),
    }
}

/// Minimal RFC-4648 standard base64 decoder with whitespace skipping and a
/// strict decoded-size cap. Never panics.
fn decode_base64_capped(input: &str, max_out: usize) -> Result<Vec<u8>, &'static str> {
    let mut out = Vec::with_capacity((input.len() / 4).saturating_mul(3).min(max_out));
    let mut buf = [0_u8; 4];
    let mut len = 0_usize;
    let mut saw_pad = false;

    for b in input.bytes() {
        if b.is_ascii_whitespace() {
            continue;
        }
        if saw_pad {
            return Err("invalid base64 padding");
        }
        let val = match b {
            b'A'..=b'Z' => b - b'A',
            b'a'..=b'z' => b - b'a' + 26,
            b'0'..=b'9' => b - b'0' + 52,
            b'+' => 62,
            b'/' => 63,
            b'=' => {
                buf[len] = 64;
                len += 1;
                if len == 4 {
                    emit_base64_quartet(buf, &mut out, max_out)?;
                    len = 0;
                    saw_pad = true;
                }
                continue;
            }
            _ => return Err("invalid base64 character"),
        };
        buf[len] = val;
        len += 1;
        if len == 4 {
            emit_base64_quartet(buf, &mut out, max_out)?;
            len = 0;
        }
    }
    if len != 0 {
        return Err("truncated base64 input");
    }
    Ok(out)
}

fn emit_base64_quartet(
    buf: [u8; 4],
    out: &mut Vec<u8>,
    max_out: usize,
) -> Result<(), &'static str> {
    if buf[0] >= 64 || buf[1] >= 64 {
        return Err("invalid base64 padding");
    }
    let b0 = (buf[0] << 2) | (buf[1] >> 4);
    if out.len() >= max_out {
        return Err("screenshot exceeds 2.5 MiB limit");
    }
    out.push(b0);
    if buf[2] == 64 {
        if buf[3] != 64 {
            return Err("invalid base64 padding");
        }
        return Ok(());
    }
    let b1 = (buf[1] << 4) | (buf[2] >> 2);
    if out.len() >= max_out {
        return Err("screenshot exceeds 2.5 MiB limit");
    }
    out.push(b1);
    if buf[3] == 64 {
        return Ok(());
    }
    let b2 = (buf[2] << 6) | buf[3];
    if out.len() >= max_out {
        return Err("screenshot exceeds 2.5 MiB limit");
    }
    out.push(b2);
    Ok(())
}

fn detect_image_kind(bytes: &[u8]) -> Option<(&'static str, &'static str)> {
    if bytes.len() >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF {
        return Some(("jpg", "image/jpeg"));
    }
    if bytes.len() >= 8
        && bytes[0] == 0x89
        && bytes[1] == 0x50
        && bytes[2] == 0x4E
        && bytes[3] == 0x47
        && bytes[4] == 0x0D
        && bytes[5] == 0x0A
        && bytes[6] == 0x1A
        && bytes[7] == 0x0A
    {
        return Some(("png", "image/png"));
    }
    None
}

fn write_atomic(target: &Path, bytes: &[u8]) -> std::io::Result<()> {
    let tmp = target.with_extension("tmp");
    std::fs::write(&tmp, bytes)?;
    std::fs::rename(&tmp, target)?;
    Ok(())
}

async fn authenticate_caller(
    state: &AppState,
    headers: &HeaderMap,
    ip: std::net::IpAddr,
    allow_operator_token: bool,
) -> Result<CallerAuth, (StatusCode, &'static str)> {
    let Some(token) = bearer_token(headers) else {
        return Err((StatusCode::UNAUTHORIZED, "missing bearer token"));
    };
    if allow_operator_token
        && let Some(expected) = configured_poll_token(state)
        && ct_eq(token.as_bytes(), expected.as_bytes())
    {
        return Ok(CallerAuth::Operator);
    }
    match state.hooks.validate_token(token).await {
        TokenVerdict::Valid(id) => Ok(CallerAuth::Account(id.account)),
        TokenVerdict::Refused => {
            state.hooks.token_refused(ip);
            Err((StatusCode::UNAUTHORIZED, "invalid session token"))
        }
        TokenVerdict::Unavailable => Err((
            StatusCode::SERVICE_UNAVAILABLE,
            "authentication temporarily unavailable; please retry",
        )),
    }
}

/// `POST /api/bug-reports` — authenticated player submits a bug report +
/// optional screenshot into the server queue directory.
pub(crate) async fn submit_bug_report(
    State(state): State<AppState>,
    ConnectInfo(peer): ConnectInfo<SocketAddr>,
    headers: HeaderMap,
    Json(req): Json<SubmitBugReportReq>,
) -> Response {
    let ip = client_ip(peer.ip(), &headers, &state.config.trusted_proxies);
    let account = match authenticate_caller(&state, &headers, ip, false).await {
        Ok(CallerAuth::Account(acc)) => acc,
        Ok(CallerAuth::Operator) => {
            return err_json(StatusCode::FORBIDDEN, "player session required");
        }
        Err((code, msg)) => return err_json(code, msg),
    };

    let Some(dir) = state.config.bug_reports_dir.clone() else {
        return err_json(
            StatusCode::SERVICE_UNAVAILABLE,
            "bug report queue is not configured on this server",
        );
    };

    let description = truncate_utf8(&req.description, MAX_DESCRIPTION_BYTES);
    if description.is_empty() {
        return err_json(StatusCode::BAD_REQUEST, "description is required");
    }

    let decoded_screenshot = match req.screenshot_base64.as_deref().map(str::trim) {
        Some(b64) if !b64.is_empty() => {
            let bytes = match decode_base64_capped(b64, MAX_SCREENSHOT_BYTES) {
                Ok(b) => b,
                Err(msg) => return err_json(StatusCode::BAD_REQUEST, msg),
            };
            let Some((ext, mime)) = detect_image_kind(&bytes) else {
                return err_json(
                    StatusCode::BAD_REQUEST,
                    "screenshot must be a valid JPEG or PNG image",
                );
            };
            Some((bytes, ext, mime))
        }
        _ => None,
    };

    let now_unix = SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| d.as_secs());
    let seq = NEXT_REPORT_SEQ.fetch_add(1, Ordering::Relaxed);
    let report_id = format!("br_{now_unix}_{seq}");

    let recent_logs: Vec<String> = req
        .recent_logs
        .into_iter()
        .take(MAX_LOG_LINES)
        .map(|l| truncate_utf8(&l, MAX_LOG_LINE_BYTES))
        .filter(|l| !l.is_empty())
        .collect();

    let screenshot_bytes = decoded_screenshot.as_ref().map_or(0, |(b, _, _)| b.len());
    let screenshot_file = decoded_screenshot
        .as_ref()
        .map(|(_, ext, _)| format!("{report_id}.{ext}"));
    let screenshot_mime = decoded_screenshot
        .as_ref()
        .map(|(_, _, mime)| (*mime).to_owned());

    let record = StoredBugReport {
        id: report_id.clone(),
        status: "open".to_owned(),
        received_at_unix: now_unix,
        account,
        character: truncate_utf8(&req.character, 128),
        category: sanitize_category(&req.category),
        description,
        room: truncate_utf8(&req.room, 256),
        stage: truncate_utf8(&req.stage, 64),
        client_version: truncate_utf8(&req.client_version, 128),
        client_commit: truncate_utf8(&req.client_commit, 64),
        platform: truncate_utf8(&req.platform, 64),
        recent_logs,
        screenshot_file: screenshot_file.clone(),
        screenshot_mime,
        screenshot_bytes,
    };

    let save_res =
        tokio::task::spawn_blocking(move || -> Result<(), (StatusCode, &'static str)> {
            std::fs::create_dir_all(&dir)
                .map_err(|_| (StatusCode::INTERNAL_SERVER_ERROR, "cannot open queue dir"))?;
            let queued = std::fs::read_dir(&dir)
                .map_err(|_| (StatusCode::INTERNAL_SERVER_ERROR, "cannot read queue dir"))?
                .flatten()
                .filter(|e| e.path().extension().and_then(|s| s.to_str()) == Some("json"))
                .count();
            if queued >= MAX_QUEUED_REPORTS {
                return Err((
                    StatusCode::TOO_MANY_REQUESTS,
                    "bug report queue is full; please try again later",
                ));
            }
            if let (Some((img_bytes, _, _)), Some(fname)) = (&decoded_screenshot, &screenshot_file)
            {
                write_atomic(&dir.join(fname), img_bytes).map_err(|_| {
                    (
                        StatusCode::INTERNAL_SERVER_ERROR,
                        "failed to save screenshot",
                    )
                })?;
            }
            let json_bytes = serde_json::to_vec_pretty(&record)
                .map_err(|_| (StatusCode::INTERNAL_SERVER_ERROR, "failed to encode report"))?;
            write_atomic(&dir.join(format!("{}.json", record.id)), &json_bytes)
                .map_err(|_| (StatusCode::INTERNAL_SERVER_ERROR, "failed to save report"))?;
            Ok(())
        })
        .await;

    match save_res {
        Ok(Ok(())) => (
            StatusCode::CREATED,
            Json(SubmitBugReportResp {
                id: report_id,
                status: "open".to_owned(),
                received_at_unix: now_unix,
                screenshot_bytes,
            }),
        )
            .into_response(),
        Ok(Err((code, msg))) => err_json(code, msg),
        Err(_) => err_json(StatusCode::INTERNAL_SERVER_ERROR, "queue task failed"),
    }
}

/// `GET /api/bug-reports` — returns queued reports.
///
/// - Operator poll token: returns all matching reports (`?status=open` default,
///   or `?status=all` / `?status=triaged`).
/// - Player session token: returns only reports submitted by that player's own
///   account.
pub(crate) async fn list_bug_reports(
    State(state): State<AppState>,
    ConnectInfo(peer): ConnectInfo<SocketAddr>,
    headers: HeaderMap,
    Query(query): Query<ListBugReportsQuery>,
) -> Response {
    let ip = client_ip(peer.ip(), &headers, &state.config.trusted_proxies);
    let caller = match authenticate_caller(&state, &headers, ip, true).await {
        Ok(c) => c,
        Err((code, msg)) => return err_json(code, msg),
    };

    let Some(dir) = state.config.bug_reports_dir.clone() else {
        return Json(ListBugReportsResp {
            reports: Vec::new(),
        })
        .into_response();
    };

    let status_filter = query
        .status
        .unwrap_or_else(|| "open".to_owned())
        .trim()
        .to_ascii_lowercase();

    let load_res =
        tokio::task::spawn_blocking(move || load_reports(&dir, &caller, &status_filter)).await;

    match load_res {
        Ok(reports) => Json(ListBugReportsResp { reports }).into_response(),
        Err(_) => err_json(StatusCode::INTERNAL_SERVER_ERROR, "queue read failed"),
    }
}

fn load_reports(dir: &Path, caller: &CallerAuth, status_filter: &str) -> Vec<BugReportListItem> {
    let Ok(entries) = std::fs::read_dir(dir) else {
        return Vec::new();
    };
    let mut items = Vec::new();
    for entry in entries.flatten() {
        let path = entry.path();
        if path.extension().and_then(|s| s.to_str()) != Some("json") {
            continue;
        }
        let Ok(bytes) = std::fs::read(&path) else {
            continue;
        };
        let Ok(report) = serde_json::from_slice::<StoredBugReport>(&bytes) else {
            continue;
        };
        if let CallerAuth::Account(acc) = caller
            && !report.account.eq_ignore_ascii_case(acc)
        {
            continue;
        }
        if status_filter != "all" && !report.status.eq_ignore_ascii_case(status_filter) {
            continue;
        }
        let screenshot_url = report
            .screenshot_file
            .as_ref()
            .map(|_| format!("/api/bug-reports/{}/screenshot", report.id));
        items.push(BugReportListItem {
            report,
            screenshot_url,
        });
    }
    items.sort_by(|a, b| {
        b.report
            .received_at_unix
            .cmp(&a.report.received_at_unix)
            .then_with(|| b.report.id.cmp(&a.report.id))
    });
    items
}

/// `GET /api/bug-reports/{id}/screenshot` — fetches a report's screenshot
/// (operator poll token or the report's submitting account only).
pub(crate) async fn get_bug_report_screenshot(
    State(state): State<AppState>,
    ConnectInfo(peer): ConnectInfo<SocketAddr>,
    headers: HeaderMap,
    AxumPath(id): AxumPath<String>,
) -> Response {
    if !is_valid_report_id(&id) {
        return err_json(StatusCode::BAD_REQUEST, "invalid report id");
    }
    let ip = client_ip(peer.ip(), &headers, &state.config.trusted_proxies);
    let caller = match authenticate_caller(&state, &headers, ip, true).await {
        Ok(c) => c,
        Err((code, msg)) => return err_json(code, msg),
    };
    let Some(dir) = state.config.bug_reports_dir.clone() else {
        return err_json(StatusCode::NOT_FOUND, "report not found");
    };

    let fetch_res = tokio::task::spawn_blocking(
        move || -> Result<(Vec<u8>, &'static str), (StatusCode, &'static str)> {
            let meta_path = dir.join(format!("{id}.json"));
            let meta_bytes = std::fs::read(&meta_path)
                .map_err(|_| (StatusCode::NOT_FOUND, "report not found"))?;
            let report: StoredBugReport = serde_json::from_slice(&meta_bytes)
                .map_err(|_| (StatusCode::NOT_FOUND, "report not found"))?;
            if let CallerAuth::Account(ref acc) = caller
                && !report.account.eq_ignore_ascii_case(acc)
            {
                return Err((StatusCode::NOT_FOUND, "report not found"));
            }
            let Some(ref fname) = report.screenshot_file else {
                return Err((StatusCode::NOT_FOUND, "report has no screenshot"));
            };
            let img_path = safe_child_path(&dir, fname)
                .ok_or((StatusCode::NOT_FOUND, "screenshot not found"))?;
            let img_bytes = std::fs::read(&img_path)
                .map_err(|_| (StatusCode::NOT_FOUND, "screenshot not found"))?;
            let mime = match report.screenshot_mime.as_deref() {
                Some("image/png") => "image/png",
                _ => "image/jpeg",
            };
            Ok((img_bytes, mime))
        },
    )
    .await;

    match fetch_res {
        Ok(Ok((bytes, mime))) => (
            StatusCode::OK,
            [(header::CONTENT_TYPE, HeaderValue::from_static(mime))],
            bytes,
        )
            .into_response(),
        Ok(Err((code, msg))) => err_json(code, msg),
        Err(_) => err_json(StatusCode::INTERNAL_SERVER_ERROR, "screenshot read failed"),
    }
}

/// `POST /api/bug-reports/{id}/ack` — marks a queued report as `"triaged"`
/// (operator poll token only).
pub(crate) async fn ack_bug_report(
    State(state): State<AppState>,
    ConnectInfo(peer): ConnectInfo<SocketAddr>,
    headers: HeaderMap,
    AxumPath(id): AxumPath<String>,
) -> Response {
    if !is_valid_report_id(&id) {
        return err_json(StatusCode::BAD_REQUEST, "invalid report id");
    }
    let ip = client_ip(peer.ip(), &headers, &state.config.trusted_proxies);
    match authenticate_caller(&state, &headers, ip, true).await {
        Ok(CallerAuth::Operator) => {}
        Ok(CallerAuth::Account(_)) => {
            return err_json(StatusCode::FORBIDDEN, "operator poll token required");
        }
        Err((code, msg)) => return err_json(code, msg),
    }
    let Some(dir) = state.config.bug_reports_dir.clone() else {
        return err_json(StatusCode::NOT_FOUND, "report not found");
    };

    let id_for_task = id.clone();
    let ack_res = tokio::task::spawn_blocking(move || -> Result<(), (StatusCode, &'static str)> {
        let meta_path = dir.join(format!("{id_for_task}.json"));
        let meta_bytes =
            std::fs::read(&meta_path).map_err(|_| (StatusCode::NOT_FOUND, "report not found"))?;
        let mut report: StoredBugReport = serde_json::from_slice(&meta_bytes)
            .map_err(|_| (StatusCode::NOT_FOUND, "report not found"))?;
        report.status = "triaged".to_owned();
        let encoded = serde_json::to_vec_pretty(&report)
            .map_err(|_| (StatusCode::INTERNAL_SERVER_ERROR, "failed to encode report"))?;
        write_atomic(&meta_path, &encoded)
            .map_err(|_| (StatusCode::INTERNAL_SERVER_ERROR, "failed to update report"))?;
        Ok(())
    })
    .await;

    match ack_res {
        Ok(Ok(())) => Json(serde_json::json!({ "id": id, "status": "triaged" })).into_response(),
        Ok(Err((code, msg))) => err_json(code, msg),
        Err(_) => err_json(StatusCode::INTERNAL_SERVER_ERROR, "ack task failed"),
    }
}

fn safe_child_path(dir: &Path, filename: &str) -> Option<PathBuf> {
    if filename.contains('/') || filename.contains('\\') || filename.contains("..") {
        return None;
    }
    Some(dir.join(filename))
}
