//! Embedded SPA serving: `/`, `/assets/*`, and the SPA deep-link fallback.
//!
//! Release builds embed `web/dist` (the Vite build output) into the binary
//! via `rust-embed`; debug builds read the same folder from disk at runtime
//! (rust-embed's default), so frontend iteration needs no server rebuild —
//! though during frontend dev you normally run `vite dev`, which proxies
//! `/api` + `/ws` here instead.
//!
//! Cache policy (design 02 §6.1): Vite content-hashes everything under
//! `assets/`, so those get `public, max-age=31536000, immutable`;
//! `index.html` (and any other non-hashed file) gets `no-cache` so a deploy
//! is picked up on the next load.
//!
//! A browser that asks for it gets the files gzipped ([`compressed`], doc 53
//! unit CL.15), so the first visit is small without a proxy in front too.

use std::borrow::Cow;

use axum::http::{HeaderValue, Method, StatusCode, Uri, header};
use axum::response::{IntoResponse, Response};
use rust_embed::RustEmbed;
use tower_http::compression::CompressionLayer;

/// The Vite build output. The folder is guaranteed to exist by `build.rs`;
/// when the SPA has not been built it is simply empty and the routes 404.
#[derive(RustEmbed)]
#[folder = "../../web/dist"]
struct WebDist;

/// Returns the git source commit stamped into `web/dist/.commit` by
/// `web/scripts/stamp-commit.mjs` when present and well-formed hex.
pub(crate) fn embedded_bundle_commit() -> Option<String> {
    let file = WebDist::get(".commit")?;
    let raw = std::str::from_utf8(file.data.as_ref()).ok()?.trim();
    if (7..=64).contains(&raw.len()) && raw.bytes().all(|b| b.is_ascii_hexdigit()) {
        Some(raw.to_ascii_lowercase())
    } else {
        None
    }
}

/// Cache-Control for content-hashed assets.
const IMMUTABLE: &str = "public, max-age=31536000, immutable";
/// Cache-Control for everything else (index.html above all).
const NO_CACHE: &str = "no-cache";

/// Router fallback: serves the SPA and its assets for anything no explicit
/// route claimed.
///
/// - `/` → `index.html`
/// - `/assets/…` and any other embedded file → that file
/// - unknown non-API path → `index.html` (SPA deep links)
/// - unknown path under `/api/` or `/assets/` (or `/ws`, `/healthz`) → plain
///   404, never the SPA
pub(crate) async fn static_handler(method: Method, uri: Uri) -> Response {
    if method != Method::GET && method != Method::HEAD {
        return StatusCode::METHOD_NOT_ALLOWED.into_response();
    }
    let path = uri.path().trim_start_matches('/');
    let path = if path.is_empty() { "index.html" } else { path };

    if let Some(file) = WebDist::get(path) {
        return file_response(path, file.data);
    }
    if !is_page_path(path) {
        return StatusCode::NOT_FOUND.into_response();
    }
    match WebDist::get("index.html") {
        Some(file) => file_response("index.html", file.data),
        None => (
            StatusCode::NOT_FOUND,
            "web client not built (run `npm run build` in web/)",
        )
            .into_response(),
    }
}

/// Whether an unknown path is a deep link into the SPA. The API namespace never
/// is, and neither is a hashed file of an earlier build: a page still open from
/// before a deploy asks for those, and must learn that they are gone.
fn is_page_path(path: &str) -> bool {
    !(path.starts_with("api/") || path.starts_with("assets/") || path == "ws" || path == "healthz")
}

/// Gzips what [`static_handler`] sends, for a browser that accepts it. Only
/// these files: the API's answers can hold a secret beside a caller's words.
pub(crate) fn compressed() -> CompressionLayer {
    CompressionLayer::new()
}

fn file_response(path: &str, data: Cow<'static, [u8]>) -> Response {
    let cache = if path.starts_with("assets/") {
        IMMUTABLE
    } else {
        NO_CACHE
    };
    (
        [
            (
                header::CONTENT_TYPE,
                HeaderValue::from_static(mime_for(path)),
            ),
            (header::CACHE_CONTROL, HeaderValue::from_static(cache)),
        ],
        data,
    )
        .into_response()
}

/// Content type by extension — the handful Vite actually emits (a tiny
/// static map beats pulling in mime_guess for six file kinds).
fn mime_for(path: &str) -> &'static str {
    match path.rsplit_once('.').map(|(_, ext)| ext) {
        Some("html") => "text/html; charset=utf-8",
        Some("js") => "text/javascript; charset=utf-8",
        Some("css") => "text/css; charset=utf-8",
        Some("json" | "map" | "webmanifest") => "application/json",
        Some("svg") => "image/svg+xml",
        Some("png") => "image/png",
        Some("ico") => "image/x-icon",
        Some("woff2") => "font/woff2",
        Some("txt") => "text/plain; charset=utf-8",
        // Doc 21 cut G.3b: the cockpit picture's module, which a browser
        // streams and compiles only under this type.
        Some("wasm") => "application/wasm",
        _ => "application/octet-stream",
    }
}

#[cfg(test)]
mod tests {
    use axum::Router;

    use super::*;

    #[test]
    fn mime_map_covers_vite_output() {
        assert_eq!(mime_for("index.html"), "text/html; charset=utf-8");
        assert_eq!(
            mime_for("assets/index-DmrAefkR.js"),
            "text/javascript; charset=utf-8"
        );
        assert_eq!(
            mime_for("assets/index-Bl9qK872.css"),
            "text/css; charset=utf-8"
        );
        assert_eq!(mime_for("assets/index.js.map"), "application/json");
        assert_eq!(mime_for("favicon.ico"), "image/x-icon");
        assert_eq!(
            mime_for("assets/mush_pixel-C3d4e5f6.wasm"),
            "application/wasm"
        );
        assert_eq!(mime_for("noextension"), "application/octet-stream");
    }

    #[test]
    fn a_missing_hashed_file_is_not_answered_with_the_page() {
        assert!(is_page_path("some/client/route"));
        for path in ["assets/ContentStudio-0ld.js", "api/nope", "ws", "healthz"] {
            assert!(!is_page_path(path), "{path}");
        }
    }

    /// Asks a real listener, because the embed is empty until the SPA is built.
    #[tokio::test]
    async fn a_script_is_gzipped_for_a_browser_that_asks_and_keeps_its_cache_time() {
        let script = "const desk = 'the same words'; ".repeat(1000);
        let body = script.clone();
        let app = Router::new()
            .fallback(move || async move { file_response("assets/a.js", body.into_bytes().into()) })
            .layer(compressed());
        let listener = tokio::net::TcpListener::bind("127.0.0.1:0").await.unwrap();
        let url = format!("http://{}/assets/a.js", listener.local_addr().unwrap());
        tokio::spawn(async move { axum::serve(listener, app).await });

        let client = reqwest::Client::new();
        let plain = client.get(&url).send().await.unwrap();
        assert!(!plain.headers().contains_key(header::CONTENT_ENCODING));
        assert_eq!(plain.text().await.unwrap(), script);

        let asked = client
            .get(&url)
            .header(header::ACCEPT_ENCODING, "gzip, deflate, br, zstd");
        let small = asked.send().await.unwrap();
        assert_eq!(small.headers()[header::CONTENT_ENCODING], "gzip");
        assert_eq!(small.headers()[header::VARY], "accept-encoding");
        assert_eq!(small.headers()[header::CACHE_CONTROL], IMMUTABLE);
        assert_eq!(small.headers()[header::CONTENT_TYPE], mime_for("a.js"));
        assert!(small.bytes().await.unwrap().len() < script.len() / 10);
    }
}
