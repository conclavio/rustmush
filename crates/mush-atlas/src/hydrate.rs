//! Hydration (doc 14 §4.5; S3, 14-spatial-implementation-plan §3.4): a player asks
//! for a site, the world reserves what the request needs, the building agent plans
//! it, and `+build/go` activates it as a `site` pack under review.
//!
//! What this module owns:
//!
//! - **Standing** — `mod:atlas:standing:<char>` ([`StandingRec`]): the character's
//!   cap on outstanding requests (`None` is the configured default) and their
//!   strikes. At `hydration_strikes_to_zero` strikes the cap is zero until staff
//!   reset it (`@atlas/cap`). All of it is on the character; accounts are not
//!   principals (D-14-25).
//! - **Requests** — `mod:atlas:request:<id>` ([`RequestRec`]): one player's ask for
//!   one site, keyed by an [`IdempotencyKeyText`] derived from `(character,
//!   neighborhood, kind, footprint)`, so a retry, a second tab and a second ask for
//!   the same implied site converge on the first request rather than charging a
//!   second slot. A request reserves three things while it is outstanding: one slot
//!   of the character's cap, one unit of the neighborhood's `max_player_sites`, and
//!   its footprint, which no other request or site may overlap.
//! - **Activation** — [`activate`]: the planner's `site` pack is applied, its sites
//!   marked `origin: Hydrated`, `review: PendingReview`; a `BUILD` ticket carries the
//!   request, the pack digest and the neighborhood to the reviewers; a canon event
//!   records it. Playable at once.
//! - **Review** — the `build.review` payload handler on `+job/approve` (the site is
//!   kept and the slot released), the status observer on `+job/deny` (changes
//!   requested: the site stays live, the slot is still held), and `@atlas/strike`
//!   (the site's pack is retired and the character's strikes rise).
//! - **The hand-off to the planner** — [`AtlasHooks`]: `@atlas/propose` reaches the
//!   worldgen planner through a function it registers at boot, since the atlas has
//!   no LLM edge and never will.
//!
//! The reservations are the request records themselves, re-read on every check:
//! the plan named `ReservationBook` (C8) for the three quantities, and the deviation
//! is recorded in the plan's ledger — they are two small counts and one footprint,
//! all derived from the outstanding set, and the authoritative family arrives when
//! the atlas takes an authoritative action.

use std::collections::{BTreeMap, BTreeSet};
use std::sync::Arc;

use mush_canon::{CanonDraft, CanonScope};
use mush_content::{Pack, PackKind};
use mush_core::{CanonicalId, Ctx, DefinitionDigest, IdempotencyKeyText, ObjId, Role, World};
use mush_jobs::{Job, JobPayload, JobStatus, OpenJob};
use serde::{Deserialize, Serialize};
use smol_str::SmolStr;

use crate::geom::{Point2, Polygon2, Rect2, Shape};
use crate::module::{AtlasState, del_doc, put_doc};
use crate::raster::overlap;
use crate::record::{KIND_SITE, NeighborhoodRec, RecordKey, ReviewState, SiteOrigin, record_key};

/// The review queue.
pub const BUILD_QUEUE: &str = "BUILD";
/// The payload handler `+job/approve` runs on a BUILD ticket.
pub const BUILD_HANDLER: &str = "build.review";
/// The status observer that learns of a deny.
pub const STATUS_OBSERVER: &str = "atlas.build";
/// The default cap on a character's outstanding requests (`[worldgen].hydration_cap`).
pub const DEFAULT_HYDRATION_CAP: u32 = 2;
/// Strikes at which the cap becomes zero (`[worldgen].hydration_strikes_to_zero`).
pub const DEFAULT_STRIKES_TO_ZERO: u32 = 3;
/// The most requests the world keeps.
pub const MAX_REQUESTS: usize = 4096;
/// The most terminal (`Withdrawn` / `Struck`) requests retained before the
/// oldest terminal entries are pruned from RAM and disk (STRAG-M9).
pub const MAX_RETAINED_TERMINAL_REQUESTS: usize = 64;
/// Maximum new non-staff hydration requests one character may place within
/// [`REQUEST_WINDOW_SECS`] (STRAG-M9).
pub const MAX_REQUESTS_PER_PLAYER_WINDOW: usize = 8;
/// Maximum non-staff withdrawals one character may perform within
/// [`REQUEST_WINDOW_SECS`] (STRAG-M9).
pub const MAX_WITHDRAWS_PER_PLAYER_WINDOW: usize = 4;
/// Sliding rate-limit window, in real seconds, for player hydration requests
/// and withdrawals (STRAG-M9).
pub const REQUEST_WINDOW_SECS: i64 = 3_600;
/// Cooldown, in real seconds, enforced after repeated player withdrawals before
/// starting a new request (STRAG-M9).
pub const WITHDRAW_COOLDOWN_SECS: i64 = 60;
/// The most bytes of prose a request carries.
pub const MAX_PROSE_BYTES: usize = 4096;
/// The side, metres, of the square a request without a footprint asks for.
pub const DEFAULT_SITE_M: f64 = 20.0;
/// The step, metres, the free-ground search moves by.
const SEARCH_STEP_M: f64 = 10.0;
/// The BUILD payload's schema version.
pub const REQUEST_SCHEMA_VERSION: u32 = 1;
/// The digest domain of a request id's footprint hash.
const FOOTPRINT_DOMAIN: &str = "mush.atlas.hydration.footprint.v1";
/// The canon source prefix.
const SOURCE_PREFIX: &str = "atlas:request:";

// ---------------------------------------------------------------------------
// Records
// ---------------------------------------------------------------------------

/// The key of a standing document.
#[must_use]
pub fn standing_key(who: ObjId) -> SmolStr {
    SmolStr::new(format!("standing:{}", who.0))
}

/// The key of a request document.
#[must_use]
pub fn request_key(id: &str) -> SmolStr {
    SmolStr::new(format!("request:{id}"))
}

/// Whether a persisted key is this module's.
#[must_use]
pub fn is_hydration_key(key: &str) -> bool {
    key.starts_with("standing:") || key.starts_with("request:")
}

/// A character's standing (doc 14 §4.5, D-14-25).
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct StandingRec {
    /// The character.
    pub character: ObjId,
    /// The cap on outstanding requests; `None` is the configured default.
    #[serde(default)]
    pub cap: Option<u32>,
    /// Strikes taken.
    #[serde(default)]
    pub strikes: u32,
    /// Revision.
    pub revision: u64,
    /// Unix seconds of recent non-staff hydration requests within [`REQUEST_WINDOW_SECS`].
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub request_history: Vec<i64>,
    /// Unix seconds of recent non-staff request withdrawals within [`REQUEST_WINDOW_SECS`].
    #[serde(default, skip_serializing_if = "Vec::is_empty")]
    pub withdraw_history: Vec<i64>,
}

/// Where a request is.
#[derive(Clone, Debug, Eq, PartialEq, Serialize, Deserialize)]
#[serde(tag = "status", rename_all = "snake_case")]
pub enum RequestStatus {
    /// The planner is at work, or the player is answering it.
    Generating,
    /// A proposal stands, ready for `+build/go`.
    Proposed {
        /// The proposal.
        proposal: u64,
    },
    /// The site is live, pending review.
    Activated {
        /// The site.
        site: RecordKey,
        /// The BUILD ticket, when the jobs module is composed.
        #[serde(default)]
        job: Option<u64>,
    },
    /// Reviewed and kept; the slot is released.
    Approved {
        /// The site.
        site: RecordKey,
    },
    /// The reviewer asked for changes; the site stays live and the slot is held.
    NeedsChanges {
        /// The site.
        site: RecordKey,
        /// The BUILD ticket.
        #[serde(default)]
        job: Option<u64>,
    },
    /// Withdrawn before activation, or its pack retired.
    Withdrawn {
        /// Why.
        #[serde(default)]
        reason: String,
    },
    /// Struck: the site retired, the character's strikes raised.
    Struck {
        /// Why.
        reason: String,
    },
}

impl RequestStatus {
    /// Whether the request still holds its slot, its unit and its footprint.
    #[must_use]
    pub fn outstanding(&self) -> bool {
        matches!(
            self,
            RequestStatus::Generating
                | RequestStatus::Proposed { .. }
                | RequestStatus::Activated { .. }
                | RequestStatus::NeedsChanges { .. }
        )
    }

    /// Whether the request's site stands.
    #[must_use]
    pub fn site(&self) -> Option<&RecordKey> {
        match self {
            RequestStatus::Activated { site, .. }
            | RequestStatus::Approved { site }
            | RequestStatus::NeedsChanges { site, .. } => Some(site),
            _ => None,
        }
    }

    /// The word `+build/status` prints.
    #[must_use]
    pub fn label(&self) -> &'static str {
        match self {
            RequestStatus::Generating => "generating",
            RequestStatus::Proposed { .. } => "proposed",
            RequestStatus::Activated { .. } => "pending review",
            RequestStatus::Approved { .. } => "approved",
            RequestStatus::NeedsChanges { .. } => "changes requested",
            RequestStatus::Withdrawn { .. } => "withdrawn",
            RequestStatus::Struck { .. } => "struck",
        }
    }
}

/// One player's request for one site.
#[derive(Clone, Debug, PartialEq, Serialize, Deserialize)]
#[serde(deny_unknown_fields)]
pub struct RequestRec {
    /// The id (an idempotency key over character, neighborhood, kind and footprint).
    pub id: String,
    /// Who asked.
    pub character: ObjId,
    /// Where.
    pub neighborhood: RecordKey,
    /// The site kind asked for.
    pub kind: String,
    /// The footprint reserved, region metres.
    pub footprint: Polygon2,
    /// What they asked for.
    pub prose: String,
    /// Where it is.
    pub status: RequestStatus,
    /// The pack that activated it, if any.
    #[serde(default)]
    pub pack: Option<CanonicalId>,
    /// Unix seconds.
    pub created: i64,
    /// Unix seconds.
    pub updated: i64,
    /// Revision.
    pub revision: u64,
}

impl RequestRec {
    /// Re-check every bound.
    ///
    /// # Errors
    ///
    /// A message.
    pub fn validate(&self) -> Result<(), String> {
        IdempotencyKeyText::parse_canonical(&self.id).map_err(|e| format!("id: {e}"))?;
        if self.kind.trim().is_empty() || self.kind.len() > crate::record::MAX_WORD_BYTES {
            return Err("kind is empty or too long".to_string());
        }
        if self.prose.len() > MAX_PROSE_BYTES {
            return Err(format!("prose is over {MAX_PROSE_BYTES} bytes"));
        }
        self.footprint
            .to_cm()
            .map_err(|e| format!("footprint: {e}"))?;
        Ok(())
    }

    /// The id of the site pack that activates this request.
    #[must_use]
    pub fn pack_id(&self) -> CanonicalId {
        let tail: String = self
            .id
            .rsplit(':')
            .next()
            .unwrap_or("")
            .chars()
            .filter(|c| c.is_ascii_alphanumeric())
            .take(12)
            .collect();
        CanonicalId::new(format!("site.hyd_{}_{tail}", self.character.0))
            .or_else(|_| CanonicalId::new(format!("site.hyd_{}", self.character.0)))
            .unwrap_or_else(|_| self.neighborhood.pack.clone())
    }
}

/// What the world holds of hydration, in RAM, mirrored by the documents.
#[derive(Clone, Debug, Default)]
pub struct HydrationState {
    /// Standing, by character.
    pub standing: BTreeMap<ObjId, StandingRec>,
    /// Requests, by id.
    pub requests: BTreeMap<String, RequestRec>,
}

impl HydrationState {
    /// The character's requests, those that are over too.
    pub fn requests_of(&self, who: ObjId) -> impl Iterator<Item = &RequestRec> {
        self.requests.values().filter(move |r| r.character == who)
    }

    /// The character's outstanding requests.
    pub fn outstanding_of(&self, who: ObjId) -> impl Iterator<Item = &RequestRec> {
        self.requests_of(who).filter(|r| r.status.outstanding())
    }

    /// The outstanding requests in a neighborhood.
    pub fn outstanding_in<'a>(
        &'a self,
        neighborhood: &'a RecordKey,
    ) -> impl Iterator<Item = &'a RequestRec> + 'a {
        self.requests
            .values()
            .filter(move |r| &r.neighborhood == neighborhood && r.status.outstanding())
    }

    /// The request that activated `site`, if any.
    #[must_use]
    pub fn request_of_site(&self, site: &RecordKey) -> Option<&RequestRec> {
        self.requests
            .values()
            .find(|r| r.status.site() == Some(site))
    }

    /// Prune excess terminal (`Withdrawn` / `Struck`) requests down to at most
    /// `max_retained`, evicting `Withdrawn` before `Struck` and oldest `updated`
    /// first. Returns the pruned requests so the caller can delete them on disk.
    pub fn prune_terminal_requests(&mut self, max_retained: usize) -> Vec<RequestRec> {
        let mut prunable: Vec<(u8, i64, String)> = self
            .requests
            .values()
            .filter_map(|r| {
                let priority = match r.status {
                    RequestStatus::Withdrawn { .. } => 0,
                    RequestStatus::Struck { .. } => 1,
                    _ => return None,
                };
                Some((priority, r.updated, r.id.clone()))
            })
            .collect();
        if prunable.len() <= max_retained {
            return Vec::new();
        }
        prunable.sort_unstable();
        let excess = prunable.len().saturating_sub(max_retained);
        let mut evicted = Vec::with_capacity(excess);
        for (_, _, id) in prunable.into_iter().take(excess) {
            evicted.extend(self.requests.remove(&id));
        }
        evicted
    }
}

/// Rebuild the state from the persisted documents, dropping loudly what will not
/// load and pruning excess terminal requests so withdrawn/struck entries cannot
/// permanently exhaust [`MAX_REQUESTS`] across restarts (STRAG-M9).
#[must_use]
pub fn hydrate(kv: &[(SmolStr, serde_json::Value)]) -> (HydrationState, Vec<SmolStr>) {
    let mut state = HydrationState::default();
    let mut dropped = Vec::new();
    let mut decoded_requests: Vec<(SmolStr, RequestRec)> = Vec::new();
    for (key, value) in kv {
        if let Some(rest) = key.strip_prefix("standing:") {
            match serde_json::from_value::<StandingRec>(value.clone()) {
                Ok(rec) if rec.character.0.to_string() == rest => {
                    state.standing.insert(rec.character, rec);
                }
                Ok(_) => {
                    tracing::warn!(%key, "atlas: a standing document's key disagrees with its character; dropped");
                    dropped.push(key.clone());
                }
                Err(error) => {
                    tracing::warn!(%key, %error, "atlas: a standing document was dropped at boot");
                    dropped.push(key.clone());
                }
            }
        } else if let Some(rest) = key.strip_prefix("request:") {
            match serde_json::from_value::<RequestRec>(value.clone())
                .map_err(|e| e.to_string())
                .and_then(|rec| rec.validate().map(|()| rec))
            {
                Ok(rec) if rec.id == rest => {
                    decoded_requests.push((key.clone(), rec));
                }
                Ok(_) => {
                    tracing::warn!(%key, "atlas: a request document's key disagrees with its id; dropped");
                    dropped.push(key.clone());
                }
                Err(error) => {
                    tracing::warn!(%key, %error, "atlas: a request document was dropped at boot");
                    dropped.push(key.clone());
                }
            }
        }
    }
    for (_, rec) in decoded_requests {
        state.requests.insert(rec.id.clone(), rec);
    }
    for rec in state.prune_terminal_requests(MAX_RETAINED_TERMINAL_REQUESTS) {
        dropped.push(request_key(&rec.id));
    }
    if state.requests.len() > MAX_REQUESTS {
        for rec in state.prune_terminal_requests(0) {
            dropped.push(request_key(&rec.id));
        }
    }
    if state.requests.len() > MAX_REQUESTS {
        let mut overflow: Vec<(u8, i64, String)> = state
            .requests
            .values()
            .map(|r| {
                let rank = if r.status.outstanding() { 1 } else { 0 };
                (rank, r.updated, r.id.clone())
            })
            .collect();
        overflow.sort_unstable();
        let excess = state.requests.len().saturating_sub(MAX_REQUESTS);
        for (_, _, id) in overflow.into_iter().take(excess) {
            if state.requests.remove(&id).is_some() {
                tracing::warn!(%id, "atlas: request book exceeded MAX_REQUESTS at boot; oldest non-outstanding dropped");
                dropped.push(request_key(&id));
            }
        }
    }
    (state, dropped)
}

// ---------------------------------------------------------------------------
// Standing
// ---------------------------------------------------------------------------

fn state<'a>(ctx: &'a Ctx<'_>) -> Result<&'a AtlasState, String> {
    ctx.state::<AtlasState>()
        .ok_or_else(|| "The atlas is not composed on this server.".to_string())
}

/// WS03-S14: the hydration API is worldgen's to call — `+build/place` and the
/// planner's activation reach it with a `Ctx` carrying the WORLDGEN module's
/// name — so the checked spelling would refuse the write of our own slot and
/// the request would persist without ever landing in RAM. Same crate, same
/// module, only the context's name differs; the unchecked world accessor is the
/// right spelling here, and `state-slot-owners.toml` wants no row for it.
fn state_mut<'a>(ctx: &'a mut Ctx<'_>) -> Result<&'a mut AtlasState, String> {
    ctx.w
        .module_state_mut::<AtlasState>()
        .ok_or_else(|| "The atlas is not composed on this server.".to_string())
}

/// The cap in force for `who`: their standing's, else the configured default; zero
/// past the strike line until staff reset it.
#[must_use]
pub fn cap_of(st: &AtlasState, who: ObjId) -> u32 {
    let standing = st.hydration.standing.get(&who);
    let strikes = standing.map_or(0, |s| s.strikes);
    if strikes >= st.limits.hydration_strikes_to_zero {
        return 0;
    }
    standing
        .and_then(|s| s.cap)
        .unwrap_or(st.limits.hydration_cap)
}

/// Write a request through, and tell whoever watches for its character's sake.
fn put_request(ctx: &mut Ctx<'_>, rec: &RequestRec) {
    put_doc(ctx, request_key(&rec.id), rec);
    tell_standing_changed(ctx, rec.character);
}

/// Write a standing whose cap or strikes changed through, and tell whoever watches. The times of
/// recent asks are written without a word: nobody is shown them.
fn put_standing(ctx: &mut Ctx<'_>, rec: &StandingRec) {
    put_doc(ctx, standing_key(rec.character), rec);
    tell_standing_changed(ctx, rec.character);
}

fn tell_standing_changed(ctx: &mut Ctx<'_>, who: ObjId) {
    let hooks = ctx.w.module_state::<AtlasHooks>();
    if let Some(told) = hooks.and_then(|h| h.standing_changed.clone()) {
        told(ctx.w, who);
    }
}

/// The standing as `+build/status` and `@atlas/standing` print it.
#[must_use]
pub fn standing_lines(st: &AtlasState, w: &World, who: ObjId) -> Vec<String> {
    let name = mush_core::output::display_name(w, who);
    let standing = st.hydration.standing.get(&who);
    let strikes = standing.map_or(0, |s| s.strikes);
    let cap = cap_of(st, who);
    let outstanding: Vec<&RequestRec> = st.hydration.outstanding_of(who).collect();
    let mut lines = vec![format!(
        "{name}: {} of {cap} request slot{} in use, {strikes} strike{}{}.",
        outstanding.len(),
        if cap == 1 { "" } else { "s" },
        if strikes == 1 { "" } else { "s" },
        if strikes >= st.limits.hydration_strikes_to_zero {
            " — no new requests until staff reset the cap"
        } else {
            ""
        }
    )];
    let mut all: Vec<&RequestRec> = st.hydration.requests_of(who).collect();
    all.sort_by_key(|r| std::cmp::Reverse(r.updated));
    for r in all.iter().take(12) {
        let nb = st
            .records
            .neighborhoods
            .get(&r.neighborhood)
            .map_or_else(|| r.neighborhood.to_string(), |n| n.name.clone());
        lines.push(format!(
            "  {} — {} in {nb}: {}{}",
            r.id,
            r.kind,
            r.status.label(),
            match &r.status {
                RequestStatus::Proposed { proposal } => format!(" (proposal {proposal})"),
                RequestStatus::Activated { job: Some(j), .. }
                | RequestStatus::NeedsChanges { job: Some(j), .. } => format!(" (job {j})"),
                RequestStatus::Struck { reason } | RequestStatus::Withdrawn { reason }
                    if !reason.is_empty() =>
                {
                    format!(": {reason}")
                }
                _ => String::new(),
            }
        ));
    }
    lines
}

/// Staff set a character's cap; the strikes are cleared with it, since a cap set by
/// hand is the reset D-14-25 names.
///
/// # Errors
///
/// A message.
pub fn set_cap(ctx: &mut Ctx<'_>, who: ObjId, cap: u32) -> Result<StandingRec, String> {
    let rec = {
        let st = state_mut(ctx)?;
        let entry = st
            .hydration
            .standing
            .entry(who)
            .or_insert_with(|| StandingRec {
                character: who,
                cap: None,
                strikes: 0,
                revision: 0,
                request_history: Vec::new(),
                withdraw_history: Vec::new(),
            });
        entry.cap = Some(cap);
        entry.strikes = 0;
        entry.request_history.clear();
        entry.withdraw_history.clear();
        entry.revision = entry.revision.saturating_add(1);
        entry.clone()
    };
    put_standing(ctx, &rec);
    Ok(rec)
}

fn add_strike(ctx: &mut Ctx<'_>, who: ObjId) -> Result<StandingRec, String> {
    let rec = {
        let st = state_mut(ctx)?;
        let entry = st
            .hydration
            .standing
            .entry(who)
            .or_insert_with(|| StandingRec {
                character: who,
                cap: None,
                strikes: 0,
                revision: 0,
                request_history: Vec::new(),
                withdraw_history: Vec::new(),
            });
        entry.strikes = entry.strikes.saturating_add(1);
        entry.revision = entry.revision.saturating_add(1);
        entry.clone()
    };
    put_standing(ctx, &rec);
    Ok(rec)
}

fn recent_timestamps(history: &[i64], now: i64, window: i64) -> Vec<i64> {
    let cutoff = now.saturating_sub(window);
    history
        .iter()
        .copied()
        .filter(|&t| t > cutoff && t <= now)
        .collect()
}

fn record_request_timestamp(ctx: &mut Ctx<'_>, who: ObjId, now: i64) {
    let rec = {
        let Ok(st) = state_mut(ctx) else {
            return;
        };
        let entry = st
            .hydration
            .standing
            .entry(who)
            .or_insert_with(|| StandingRec {
                character: who,
                cap: None,
                strikes: 0,
                revision: 0,
                request_history: Vec::new(),
                withdraw_history: Vec::new(),
            });
        let mut recent = recent_timestamps(&entry.request_history, now, REQUEST_WINDOW_SECS);
        recent.push(now);
        if recent.len() > MAX_REQUESTS_PER_PLAYER_WINDOW.saturating_mul(2) {
            let drop_n = recent
                .len()
                .saturating_sub(MAX_REQUESTS_PER_PLAYER_WINDOW.saturating_mul(2));
            recent.drain(0..drop_n);
        }
        entry.request_history = recent;
        entry.revision = entry.revision.saturating_add(1);
        entry.clone()
    };
    put_doc(ctx, standing_key(who), &rec);
}

fn record_withdraw_timestamp(ctx: &mut Ctx<'_>, who: ObjId, now: i64) {
    let rec = {
        let Ok(st) = state_mut(ctx) else {
            return;
        };
        let entry = st
            .hydration
            .standing
            .entry(who)
            .or_insert_with(|| StandingRec {
                character: who,
                cap: None,
                strikes: 0,
                revision: 0,
                request_history: Vec::new(),
                withdraw_history: Vec::new(),
            });
        let mut recent = recent_timestamps(&entry.withdraw_history, now, REQUEST_WINDOW_SECS);
        recent.push(now);
        if recent.len() > MAX_WITHDRAWS_PER_PLAYER_WINDOW.saturating_mul(2) {
            let drop_n = recent
                .len()
                .saturating_sub(MAX_WITHDRAWS_PER_PLAYER_WINDOW.saturating_mul(2));
            recent.drain(0..drop_n);
        }
        entry.withdraw_history = recent;
        entry.revision = entry.revision.saturating_add(1);
        entry.clone()
    };
    put_doc(ctx, standing_key(who), &rec);
}

fn prune_requests(ctx: &mut Ctx<'_>, max_retained: usize) {
    let evicted = state_mut(ctx)
        .map(|st| st.hydration.prune_terminal_requests(max_retained))
        .unwrap_or_default();
    for rec in evicted {
        del_doc(ctx, request_key(&rec.id));
        tell_standing_changed(ctx, rec.character);
    }
}

// ---------------------------------------------------------------------------
// Requests
// ---------------------------------------------------------------------------

/// What a player asks for.
#[derive(Clone, Debug, PartialEq)]
pub struct Placement {
    /// The site kind (`site.park`).
    pub kind: String,
    /// The footprint, or `None` for an unclaimed fitting one.
    pub footprint: Option<Polygon2>,
    /// The brief.
    pub prose: String,
}

/// What [`request`] came to.
#[derive(Clone, Debug, PartialEq)]
pub enum Requested {
    /// A new request holds its slot, its unit and its footprint.
    New(RequestRec),
    /// An outstanding request of the same character for the same site: nothing was
    /// charged twice.
    Converged(RequestRec),
}

impl Requested {
    /// The request either way.
    #[must_use]
    pub fn record(&self) -> &RequestRec {
        match self {
            Requested::New(r) | Requested::Converged(r) => r,
        }
    }
}

/// The request id: an idempotency key over the character, the neighborhood pack,
/// the kind and a hash of the footprint.
///
/// # Errors
///
/// A message, when the parts will not key.
pub fn derive_id(
    who: ObjId,
    neighborhood: &CanonicalId,
    kind: &str,
    footprint: &Polygon2,
) -> Result<String, String> {
    let value = serde_json::to_value(footprint).map_err(|e| e.to_string())?;
    let digest =
        DefinitionDigest::for_canonical_value_with_limit(FOOTPRINT_DOMAIN, &value, 64 * 1024)
            .map_err(|e| e.to_string())?
            .to_hex();
    let short: String = digest.chars().take(12).collect();
    let kind: String = kind
        .trim()
        .to_lowercase()
        .chars()
        .filter(|c| c.is_ascii_alphanumeric() || *c == '.' || *c == '_')
        .collect();
    let id = format!("hyd:{}:{}:{kind}:{short}", who.0, neighborhood);
    IdempotencyKeyText::parse_canonical(&id)
        .map(|k| k.as_str().to_string())
        .map_err(|e| e.to_string())
}

// What [`request`] refuses whatever is asked for. A panel asks the same through [`request_gate`], so
// they take no `Ctx`. `released` names requests that count as withdrawn already.

fn takes_sites(nb: &NeighborhoodRec) -> Result<(), String> {
    if nb.hydration.enabled {
        return Ok(());
    }
    Err(format!(
        "{} does not take player-built sites; ask staff, or build where the policy allows it.",
        nb.name
    ))
}

/// The ground that a request without a footprint gets.
fn unclaimed_ground(
    st: &AtlasState,
    nb: &NeighborhoodRec,
    released: &BTreeSet<String>,
) -> Result<Polygon2, String> {
    free_ground(st, nb, DEFAULT_SITE_M, released).ok_or_else(|| {
        format!(
            "No unclaimed ground of {DEFAULT_SITE_M} m square is left in {}; name a footprint, or build elsewhere.",
            nb.name
        )
    })
}

/// STRAG-M9: per-player non-staff rate limits and withdrawal cooldown.
fn rate_gate(st: &AtlasState, w: &World, who: ObjId) -> Result<(), String> {
    let now = w.now();
    if crate::module::is_staff(w, who) {
        return Ok(());
    }
    let Some(standing) = st.hydration.standing.get(&who) else {
        return Ok(());
    };
    let recent_req = recent_timestamps(&standing.request_history, now, REQUEST_WINDOW_SECS);
    if recent_req.len() >= MAX_REQUESTS_PER_PLAYER_WINDOW {
        return Err(format!(
            "You have placed {} build requests in the last hour (limit {MAX_REQUESTS_PER_PLAYER_WINDOW}). Wait before asking again.",
            recent_req.len()
        ));
    }
    let recent_wd = recent_timestamps(&standing.withdraw_history, now, REQUEST_WINDOW_SECS);
    if recent_wd.len() >= 2
        && let Some(&last_wd) = recent_wd.iter().max()
    {
        let elapsed = now.saturating_sub(last_wd);
        if elapsed < WITHDRAW_COOLDOWN_SECS {
            let wait = WITHDRAW_COOLDOWN_SECS.saturating_sub(elapsed);
            return Err(format!(
                "Please wait {wait}s after withdrawing before starting another build request."
            ));
        }
    }
    Ok(())
}

/// A kind of site for people: `park` for `site.park`.
fn kind_name(kind: &str) -> &str {
    kind.strip_prefix("site.").unwrap_or(kind)
}

/// The character's slot.
fn slot_gate(st: &AtlasState, who: ObjId, released: &BTreeSet<String>) -> Result<(), String> {
    let cap = cap_of(st, who);
    let outstanding = (st.hydration.outstanding_of(who))
        .filter(|r| !released.contains(&r.id))
        .count();
    if outstanding < usize::try_from(cap).unwrap_or(usize::MAX) {
        return Ok(());
    }
    Err(if cap == 0 {
        "Your standing allows no requests until staff reset it. See +build/status.".to_string()
    } else {
        format!(
            "Your standing allows {cap} outstanding request{}; you have {}. See +build/status.",
            if cap == 1 { "" } else { "s" },
            outstanding
        )
    })
}

/// How many of the neighborhood's player-built sites stand or are spoken for.
#[must_use]
pub fn units_used(st: &AtlasState, neighborhood: &RecordKey, released: &BTreeSet<String>) -> usize {
    let standing_sites = st
        .records
        .sites_in(neighborhood)
        .filter(|s| matches!(s.origin, SiteOrigin::Hydrated { .. }))
        .count();
    let generating = st
        .hydration
        .outstanding_in(neighborhood)
        .filter(|r| r.status.site().is_none() && !released.contains(&r.id))
        .count();
    standing_sites.saturating_add(generating)
}

/// The neighborhood's unit.
fn unit_gate(
    st: &AtlasState,
    nb: &NeighborhoodRec,
    released: &BTreeSet<String>,
) -> Result<(), String> {
    let allowed = usize::try_from(nb.hydration.max_player_sites).unwrap_or(usize::MAX);
    if units_used(st, &nb.key, released) < allowed {
        return Ok(());
    }
    Err(format!(
        "{} holds its allowance of {} player-built site{}; build elsewhere, or wait for a review.",
        nb.name,
        nb.hydration.max_player_sites,
        if nb.hydration.max_player_sites == 1 {
            ""
        } else {
            "s"
        }
    ))
}

/// Whether the book has room, once the requests that a prune may drop and those in `released` are gone.
fn book_gate(st: &AtlasState, released: &BTreeSet<String>) -> Result<(), String> {
    let kept = st.hydration.requests.values().filter(|r| {
        !released.contains(&r.id)
            && !matches!(
                r.status,
                RequestStatus::Withdrawn { .. } | RequestStatus::Struck { .. }
            )
    });
    if kept.count() >= MAX_REQUESTS {
        return Err("The request book is full; ask staff.".to_string());
    }
    Ok(())
}

/// **Whether `who` could ask for a site in `nb` now**, without naming a footprint, or the line with
/// which [`request`] refuses. It reserves nothing.
///
/// # Errors
///
/// The refusal, as the player reads it.
pub fn request_gate(
    w: &World,
    st: &AtlasState,
    who: ObjId,
    nb: &NeighborhoodRec,
    released: &BTreeSet<String>,
) -> Result<(), String> {
    takes_sites(nb)?;
    unclaimed_ground(st, nb, released)?;
    rate_gate(st, w, who)?;
    slot_gate(st, who, released)?;
    unit_gate(st, nb, released)?;
    book_gate(st, released)
}

/// Ask for a site. Reserves the character's slot, the neighborhood's unit and the
/// footprint, or says why not; converges on the same character's outstanding request
/// for the same site.
///
/// # Errors
///
/// The refusal, as the player reads it.
pub fn request(
    ctx: &mut Ctx<'_>,
    who: ObjId,
    neighborhood: &RecordKey,
    placement: Placement,
) -> Result<Requested, String> {
    let now = ctx.w.now();
    let staff = crate::module::is_staff(ctx.w, who);
    let released = BTreeSet::new();
    let rec = {
        let st = state(ctx)?;
        let Some(nb) = st.records.neighborhoods.get(neighborhood) else {
            return Err("That neighborhood is not on the atlas.".to_string());
        };
        takes_sites(nb)?;
        let kind = placement.kind.trim().to_lowercase();
        if kind.is_empty() || kind.len() > crate::record::MAX_WORD_BYTES {
            return Err("Name a site kind, like site.park.".to_string());
        }
        if placement.prose.len() > MAX_PROSE_BYTES {
            return Err(format!("Keep the brief under {MAX_PROSE_BYTES} bytes."));
        }
        let footprint = match placement.footprint.clone() {
            Some(f) => f,
            None => unclaimed_ground(st, nb, &released)?,
        };
        let shape = Shape::Polygon(
            footprint
                .to_cm()
                .map_err(|e| format!("The footprint: {e}"))?,
        );
        let nb_poly = nb.footprint.to_cm().map_err(|e| e.to_string())?;
        if !crate::validate::inside(&nb_poly, &shape) {
            return Err(format!("That footprint leaves {}.", nb.name));
        }
        let id = derive_id(who, &nb.key.pack, &kind, &footprint)?;
        if let Some(existing) = st.hydration.requests.get(&id)
            && existing.status.outstanding()
        {
            return Ok(Requested::Converged(existing.clone()));
        }
        rate_gate(st, ctx.w, who)?;
        slot_gate(st, who, &released)?;
        // The footprint: nothing standing and no other request under it.
        // Overlap rejections are returned as `Err(msg)` out of this block so
        // non-staff coordinate probes consume request rate-limit budget (P2-MOD-33).
        let mut overlap_err: Option<String> = None;
        for other in st.hydration.outstanding_in(neighborhood) {
            if let Ok(poly) = other.footprint.to_cm()
                && overlap(&shape, &Shape::Polygon(poly), nb.resolution_cm)
            {
                if other.character == who && other.kind == kind {
                    return Ok(Requested::Converged(other.clone()));
                }
                overlap_err = Some(format!(
                    "That ground is spoken for: the {} that {} asked for is already {} there.",
                    kind_name(&other.kind),
                    mush_core::output::display_name(ctx.w, other.character),
                    other.status.label()
                ));
                break;
            }
        }
        if overlap_err.is_none() {
            for site in st.records.sites_in(neighborhood) {
                if let Ok(poly) = site.footprint.to_cm()
                    && overlap(&shape, &Shape::Polygon(poly), nb.resolution_cm)
                {
                    overlap_err = Some(format!("That ground is {}'s ({}).", site.name, site.key));
                    break;
                }
            }
        }
        if overlap_err.is_none() {
            for room in st.records.rooms_in(neighborhood) {
                if let Ok(other) = room.footprint.shape()
                    && overlap(&shape, &other, nb.resolution_cm)
                {
                    if room.access == crate::record::Access::Restricted
                        && !staff
                        && !mush_core::perm::controls(ctx.w, who, room.room)
                    {
                        overlap_err = Some("That ground is not available.".to_string());
                    } else {
                        overlap_err = Some(format!(
                            "That ground is under {}.",
                            mush_core::output::display_name(ctx.w, room.room)
                        ));
                    }
                    break;
                }
            }
        }
        if let Some(err) = overlap_err {
            Err(err)
        } else {
            unit_gate(st, nb, &released)?;
            Ok(RequestRec {
                id,
                character: who,
                neighborhood: neighborhood.clone(),
                kind,
                footprint,
                prose: placement.prose.trim().to_string(),
                status: RequestStatus::Generating,
                pack: None,
                created: now,
                updated: now,
                revision: 1,
            })
        }
    };
    let rec = match rec {
        Ok(rec) => rec,
        Err(err) => {
            if !staff {
                record_request_timestamp(ctx, who, now);
                // The probe counts after a restart too, though the command is refused.
                ctx.out.pin_deferred();
            }
            return Err(err);
        }
    };
    book_gate(state(ctx)?, &released)?;
    // STRAG-M9: prune terminal requests before enforcing the global MAX_REQUESTS
    // cap so withdrawn/struck entries cannot permanently brick new requests.
    let need_prune = state(ctx).is_ok_and(|st| st.hydration.requests.len() >= MAX_REQUESTS);
    if need_prune {
        prune_requests(ctx, MAX_RETAINED_TERMINAL_REQUESTS);
        if state(ctx).is_ok_and(|st| st.hydration.requests.len() >= MAX_REQUESTS) {
            prune_requests(ctx, 0);
        }
    }
    if let Ok(st) = state_mut(ctx) {
        st.hydration.requests.insert(rec.id.clone(), rec.clone());
    }
    put_request(ctx, &rec);
    if !crate::module::is_staff(ctx.w, who) {
        record_request_timestamp(ctx, who, now);
    }
    Ok(Requested::New(rec))
}

/// An unclaimed square of `side` metres in the neighborhood: the first, scanning
/// from the south-west corner in [`SEARCH_STEP_M`] steps, that lies inside the
/// footprint and overlaps no site, room or outstanding request but those in `released`.
fn free_ground(
    st: &AtlasState,
    nb: &NeighborhoodRec,
    side: f64,
    released: &BTreeSet<String>,
) -> Option<Polygon2> {
    let poly = nb.footprint.to_cm().ok()?;
    let bbox = poly.bbox();
    let taken: Vec<Shape> = st
        .records
        .sites_in(&nb.key)
        .filter_map(|s| s.footprint.to_cm().ok().map(Shape::Polygon))
        .chain(
            st.records
                .rooms_in(&nb.key)
                .filter_map(|r| r.footprint.shape().ok()),
        )
        .chain(
            st.hydration
                .outstanding_in(&nb.key)
                .filter(|r| !released.contains(&r.id))
                .filter_map(|r| r.footprint.to_cm().ok().map(Shape::Polygon)),
        )
        .collect();
    let x0 = crate::geom::metres(bbox.min.x);
    let y0 = crate::geom::metres(bbox.min.y);
    let x1 = crate::geom::metres(bbox.max.x);
    let y1 = crate::geom::metres(bbox.max.y);
    let mut y = y0;
    while y + side <= y1 {
        let mut x = x0;
        while x + side <= x1 {
            let rect = Rect2(Point2(x, y), Point2(x + side, y + side));
            if let Ok(candidate) = rect.to_polygon().to_cm() {
                let shape = Shape::Polygon(candidate);
                if crate::validate::inside(&poly, &shape)
                    && !taken.iter().any(|t| overlap(&shape, t, nb.resolution_cm))
                {
                    return Some(rect.to_polygon());
                }
            }
            x += SEARCH_STEP_M;
        }
        y += SEARCH_STEP_M;
    }
    None
}

fn update_request(
    ctx: &mut Ctx<'_>,
    id: &str,
    mutate: impl FnOnce(&mut RequestRec),
) -> Result<RequestRec, String> {
    let now = ctx.w.now();
    let rec = {
        let st = state_mut(ctx)?;
        let rec = st
            .hydration
            .requests
            .get_mut(id)
            .ok_or_else(|| format!("No request {id}."))?;
        mutate(rec);
        rec.updated = now;
        rec.revision = rec.revision.saturating_add(1);
        rec.clone()
    };
    put_request(ctx, &rec);
    Ok(rec)
}

/// The planner's proposal stands for this request.
///
/// # Errors
///
/// A message.
pub fn set_proposal(ctx: &mut Ctx<'_>, id: &str, proposal: u64) -> Result<RequestRec, String> {
    let current = state(ctx)?
        .hydration
        .requests
        .get(id)
        .ok_or_else(|| format!("No request {id}."))?
        .status
        .clone();
    if !matches!(
        current,
        RequestStatus::Generating | RequestStatus::Proposed { .. }
    ) {
        return Err(format!(
            "Request {id} is {}; it takes no proposal.",
            current.label()
        ));
    }
    update_request(ctx, id, |r| r.status = RequestStatus::Proposed { proposal })
}

/// Withdraw a request before it is activated: the character's own, or staff's call.
///
/// # Errors
///
/// A message.
pub fn withdraw(
    ctx: &mut Ctx<'_>,
    id: &str,
    who: ObjId,
    reason: &str,
) -> Result<RequestRec, String> {
    let (owner, current) = {
        let st = state(ctx)?;
        let rec = st
            .hydration
            .requests
            .get(id)
            .ok_or_else(|| format!("No request {id}."))?;
        (rec.character, rec.status.clone())
    };
    let staff = crate::module::is_staff(ctx.w, who);
    if owner != who && !staff {
        return Err(format!("Request {id} is not yours."));
    }
    if !matches!(
        current,
        RequestStatus::Generating | RequestStatus::Proposed { .. }
    ) {
        return Err(format!(
            "Request {id} is {}; a site that stands is reviewed, not withdrawn.",
            current.label()
        ));
    }
    let now = ctx.w.now();
    if !staff
        && owner == who
        && let Ok(st) = state(ctx)
        && let Some(standing) = st.hydration.standing.get(&who)
    {
        let recent_wd = recent_timestamps(&standing.withdraw_history, now, REQUEST_WINDOW_SECS);
        if recent_wd.len() >= MAX_WITHDRAWS_PER_PLAYER_WINDOW {
            return Err(format!(
                "You have withdrawn {} build requests in the last hour (limit {MAX_WITHDRAWS_PER_PLAYER_WINDOW}). Wait before withdrawing another, or ask staff.",
                recent_wd.len()
            ));
        }
    }
    let rec = update_request(ctx, id, |r| {
        r.status = RequestStatus::Withdrawn {
            reason: reason.trim().to_string(),
        };
    })?;
    if !staff && owner == who {
        record_withdraw_timestamp(ctx, who, now);
    }
    prune_requests(ctx, MAX_RETAINED_TERMINAL_REQUESTS);
    Ok(rec)
}

// ---------------------------------------------------------------------------
// Activation and review
// ---------------------------------------------------------------------------

/// What [`activate`] made.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Activation {
    /// The request as it now stands.
    pub request: String,
    /// The site.
    pub site: RecordKey,
    /// The BUILD ticket, when the jobs module is composed.
    pub job: Option<u64>,
    /// How many entries the pack made.
    pub created: usize,
}

/// HIGH-39: re-validate `rec.footprint` against current neighborhood policy and
/// occupancy, run full `player_build` validation on `pack`, and verify every
/// site, structure, and room in `pack` stays inside `rec.footprint`.
fn validate_activation_pack(ctx: &Ctx<'_>, rec: &RequestRec, pack: &Pack) -> Result<(), String> {
    let st = state(ctx)?;
    let nb = st
        .records
        .neighborhoods
        .get(&rec.neighborhood)
        .ok_or_else(|| "The neighborhood is gone from the atlas.".to_string())?;
    if !nb.hydration.enabled {
        return Err(format!("{} no longer accepts player-built sites.", nb.name));
    }
    let req_poly = rec
        .footprint
        .to_cm()
        .map_err(|e| format!("The reserved footprint is no longer valid: {e}"))?;
    let req_shape = Shape::Polygon(req_poly.clone());
    let nb_poly = nb.footprint.to_cm().map_err(|e| e.to_string())?;
    if !crate::validate::inside(&nb_poly, &req_shape) {
        return Err(format!("The reserved footprint now leaves {}.", nb.name));
    }
    let pack_id = pack.manifest().id();
    for other in st.hydration.outstanding_in(&rec.neighborhood) {
        if other.id == rec.id {
            continue;
        }
        if let Ok(poly) = other.footprint.to_cm()
            && overlap(&req_shape, &Shape::Polygon(poly), nb.resolution_cm)
        {
            return Err(format!(
                "The reserved footprint now overlaps the {} that {} asked for.",
                kind_name(&other.kind),
                mush_core::output::display_name(ctx.w, other.character)
            ));
        }
    }
    for site in st.records.sites_in(&rec.neighborhood) {
        if &site.key.pack == pack_id {
            continue;
        }
        if let Ok(poly) = site.footprint.to_cm()
            && overlap(&req_shape, &Shape::Polygon(poly), nb.resolution_cm)
        {
            return Err(format!(
                "The reserved footprint now overlaps standing site {} ({}).",
                site.name, site.key
            ));
        }
    }
    let requester_staff = crate::module::is_staff(ctx.w, rec.character);
    for room in st.records.rooms_in(&rec.neighborhood) {
        if &room.key.pack == pack_id {
            continue;
        }
        if let Ok(other) = room.footprint.shape()
            && overlap(&req_shape, &other, nb.resolution_cm)
        {
            if room.access == crate::record::Access::Restricted
                && !requester_staff
                && !mush_core::perm::controls(ctx.w, rec.character, room.room)
            {
                return Err("The reserved footprint is no longer available.".to_string());
            }
            return Err(format!(
                "The reserved footprint now overlaps standing room {}.",
                mush_core::output::display_name(ctx.w, room.room)
            ));
        }
    }
    let standing_sites = st
        .records
        .sites_in(&rec.neighborhood)
        .filter(|s| matches!(s.origin, SiteOrigin::Hydrated { .. }) && &s.key.pack != pack_id)
        .count();
    let allowed = usize::try_from(nb.hydration.max_player_sites).unwrap_or(usize::MAX);
    if standing_sites >= allowed {
        return Err(format!(
            "{} already holds its allowance of {} player-built site{}.",
            nb.name,
            nb.hydration.max_player_sites,
            if nb.hydration.max_player_sites == 1 {
                ""
            } else {
                "s"
            }
        ));
    }
    let content = ctx
        .w
        .module_state::<mush_content::ContentState>()
        .ok_or_else(|| "The content module is not composed on this server.".to_string())?;
    let scope = crate::validate::ValidateScope::Neighborhood {
        key: rec.neighborhood.clone(),
    };
    let mut cx = crate::validate::ValidateContext::capture(ctx.w, st, content, &scope);
    cx.player_build = true;
    let report = crate::validate::validate(pack, &cx);
    let errors: Vec<String> = report
        .iter()
        .filter(|f| f.severity == crate::validate::Severity::Error)
        .take(3)
        .map(|f| format!("{}: {}", f.code, f.message))
        .collect();
    if !errors.is_empty() {
        return Err(format!(
            "The pack failed player-build validation: {}",
            errors.join("; ")
        ));
    }
    // Every site, structure, and room in the pack must stay within `rec.footprint`.
    let mut site_count = 0usize;
    for (entry_id, entry) in pack.entries() {
        match entry.kind().as_str() {
            "site" => {
                site_count = site_count.saturating_add(1);
                let def = entry
                    .decode::<crate::def::SiteDef>()
                    .map_err(|e| format!("{entry_id}: {e}"))?;
                let poly = def
                    .footprint
                    .to_cm()
                    .map_err(|e| format!("{entry_id}: {e}"))?;
                if !crate::validate::inside(&req_poly, &Shape::Polygon(poly)) {
                    return Err(format!(
                        "{entry_id}: site footprint leaves the reserved request footprint"
                    ));
                }
            }
            "structure" => {
                let def = entry
                    .decode::<crate::def::StructureDef>()
                    .map_err(|e| format!("{entry_id}: {e}"))?;
                let poly = def
                    .footprint
                    .to_cm()
                    .map_err(|e| format!("{entry_id}: {e}"))?;
                if !crate::validate::inside(&req_poly, &Shape::Polygon(poly)) {
                    return Err(format!(
                        "{entry_id}: structure footprint leaves the reserved request footprint"
                    ));
                }
            }
            "room" => {
                let def = entry
                    .decode::<crate::def::RoomDef>()
                    .map_err(|e| format!("{entry_id}: {e}"))?;
                let within = match &def.footprint {
                    crate::def::FootprintDef::Anchor { point, .. } => {
                        let p = point.to_cm().map_err(|e| format!("{entry_id}: {e}"))?;
                        crate::validate::point_in_or_on(&req_poly, p)
                    }
                    _ => {
                        let shape = def
                            .footprint
                            .to_footprint()
                            .shape()
                            .map_err(|e| format!("{entry_id}: {e}"))?;
                        crate::validate::inside(&req_poly, &shape)
                    }
                };
                if !within {
                    return Err(format!(
                        "{entry_id}: room footprint leaves the reserved request footprint"
                    ));
                }
            }
            _ => {}
        }
    }
    if site_count != 1 {
        return Err(format!(
            "A hydration pack must define exactly one site entry (found {site_count})."
        ));
    }
    Ok(())
}

/// Apply the planner's `site` pack for `id`: the sites are marked hydrated and
/// pending review, a BUILD ticket goes to the reviewers, a canon event records it.
///
/// # Errors
///
/// A message; when the apply stopped part way the pack is latched honestly and the
/// message says so.
pub fn activate(ctx: &mut Ctx<'_>, id: &str, pack: &Pack) -> Result<Activation, String> {
    let (rec, nb_name, reviewers) = {
        let st = state(ctx)?;
        let rec = st
            .hydration
            .requests
            .get(id)
            .ok_or_else(|| format!("No request {id}."))?
            .clone();
        let nb = st
            .records
            .neighborhoods
            .get(&rec.neighborhood)
            .ok_or_else(|| "The neighborhood is gone from the atlas.".to_string())?;
        (rec, nb.name.clone(), nb.reviewers.clone())
    };
    if !matches!(
        rec.status,
        RequestStatus::Generating | RequestStatus::Proposed { .. }
    ) {
        return Err(format!(
            "Request {id} is {}; it is not waiting to be built.",
            rec.status.label()
        ));
    }
    if pack.manifest().kind() != PackKind::Site {
        return Err("A hydration activates a site pack.".to_string());
    }
    if !pack
        .manifest()
        .requires()
        .iter()
        .any(|r| r.id == rec.neighborhood.pack)
    {
        return Err(format!(
            "The pack does not require {}; a site pack adds to the neighborhood it requires.",
            rec.neighborhood.pack
        ));
    }
    // HIGH-39: re-validate `rec.footprint` against current neighborhood policy
    // and occupancy, run full `player_build` validation on `pack`, and verify
    // every site/structure/room footprint in `pack` stays inside `rec.footprint`
    // before touching the world via `apply_pack`.
    validate_activation_pack(ctx, &rec, pack)?;
    let (applied, report) =
        mush_content::module::apply_pack(ctx, pack).map_err(|e| e.to_string())?;
    if let Some(anomaly) = &report.anomaly {
        return Err(format!(
            "The site stopped part way ({anomaly}); what was made is latched under {}. Fix the pack and go again.",
            applied.pack()
        ));
    }
    // The sites the pack made: hydrated, pending review.
    let pack_id = pack.manifest().id().clone();
    let mut sites: Vec<RecordKey> = Vec::new();
    let docs: Vec<(SmolStr, crate::record::SiteRec)> = {
        let st = state_mut(ctx)?;
        let mut docs = Vec::new();
        for site in st.records.sites.values_mut() {
            if site.key.pack != pack_id {
                continue;
            }
            site.origin = SiteOrigin::Hydrated {
                request: id.to_string(),
            };
            site.review = ReviewState::PendingReview;
            site.revision = site.revision.saturating_add(1);
            sites.push(site.key.clone());
            docs.push((record_key(KIND_SITE, &site.key), site.clone()));
        }
        docs
    };
    for (key, site) in &docs {
        put_doc(ctx, key.clone(), site);
    }
    let site = sites
        .first()
        .cloned()
        .ok_or_else(|| "The pack made no site.".to_string())?;
    let site_name = state(ctx)?
        .records
        .sites
        .get(&site)
        .map_or_else(|| site.to_string(), |s| s.name.clone());
    let who_name = mush_core::output::display_name(ctx.w, rec.character);
    // The BUILD ticket, when there is a jobs module to file it in.
    let job = mush_jobs::open_job(
        ctx,
        OpenJob {
            queue: SmolStr::new_static(BUILD_QUEUE),
            title: format!("Review {site_name} by {who_name} in {nb_name}"),
            opener: rec.character,
            text: Some(format!(
                "{} asked for a {} in {nb_name}: {}",
                who_name,
                rec.kind,
                if rec.prose.is_empty() {
                    "(no brief)"
                } else {
                    rec.prose.as_str()
                }
            )),
            payload: Some(JobPayload {
                handler: SmolStr::new_static(BUILD_HANDLER),
                data: serde_json::json!({
                    "request": id,
                    "pack_digest": pack.manifest().digest().to_hex(),
                    "pack": pack_id.as_str(),
                    "neighborhood": rec.neighborhood.to_string(),
                    "site": site.to_string(),
                    "reviewers": reviewers.iter().map(|r| r.0).collect::<Vec<_>>(),
                    "schema_version": REQUEST_SCHEMA_VERSION,
                }),
            }),
            tags: vec![SmolStr::new_static("build")],
        },
    )
    .map_err(|e| {
        tracing::debug!(error = %e, "atlas: no BUILD ticket for the activation");
        e
    })
    .ok();
    let site_for_status = site.clone();
    update_request(ctx, id, |r| {
        r.status = RequestStatus::Activated {
            site: site_for_status,
            job,
        };
        r.pack = Some(pack_id.clone());
    })?;
    event(
        ctx,
        "atlas.site.activated",
        format!("{site_name} was built by {who_name} in {nb_name}, pending review"),
        vec![rec.character],
        id,
        serde_json::json!({ "site": site.to_string(), "pack": pack_id.as_str(), "job": job }),
    );
    if ctx.w.get(rec.character).is_some() {
        ctx.out.info(
            rec.character,
            format!(
                "{site_name} stands in {nb_name}, pending review{}.",
                job.map(|j| format!(" (job {j})")).unwrap_or_default()
            ),
        );
    }
    Ok(Activation {
        request: id.to_string(),
        site,
        job,
        created: report.created,
    })
}

/// The request a BUILD ticket carries.
fn request_of_job(job: &Job) -> Option<String> {
    let payload = job.payload.as_ref()?;
    if payload.handler.as_str() != BUILD_HANDLER {
        return None;
    }
    payload
        .data
        .get("request")
        .and_then(|v| v.as_str())
        .map(ToString::to_string)
}

fn set_site_review(ctx: &mut Ctx<'_>, site: &RecordKey, review: ReviewState) -> Option<String> {
    let doc = {
        let st = state_mut(ctx).ok()?;
        let rec = st.records.sites.get_mut(site)?;
        rec.review = review;
        rec.revision = rec.revision.saturating_add(1);
        (record_key(KIND_SITE, site), rec.clone())
    };
    let name = doc.1.name.clone();
    put_doc(ctx, doc.0, &doc.1);
    Some(name)
}

/// `+job/approve` on a BUILD ticket: the site is kept, the slot released.
///
/// # Errors
///
/// A message; the approval is left undone.
pub fn review_approve(ctx: &mut Ctx<'_>, job: &Job) -> Result<(), String> {
    let id = request_of_job(job).ok_or_else(|| "not a BUILD review".to_string())?;
    let rec = state(ctx)?
        .hydration
        .requests
        .get(&id)
        .ok_or_else(|| format!("request {id} is gone"))?
        .clone();
    let site = match &rec.status {
        RequestStatus::Activated { site, .. } | RequestStatus::NeedsChanges { site, .. } => {
            site.clone()
        }
        other => {
            return Err(format!(
                "request {id} is {}; there is nothing to approve",
                other.label()
            ));
        }
    };
    let name = set_site_review(ctx, &site, ReviewState::Approved)
        .ok_or_else(|| format!("site {site} is gone from the atlas"))?;
    let site_for_status = site.clone();
    update_request(ctx, &id, |r| {
        r.status = RequestStatus::Approved {
            site: site_for_status,
        };
    })?;
    let who = mush_core::output::display_name(ctx.w, ctx.actor);
    event(
        ctx,
        "atlas.site.approved",
        format!("{name} was approved by {who}"),
        vec![rec.character, ctx.actor],
        &id,
        serde_json::json!({ "site": site.to_string(), "job": job.id }),
    );
    if ctx.w.get(rec.character).is_some() && rec.character != ctx.actor {
        ctx.out
            .info(rec.character, format!("{name} was approved by {who}."));
    }
    Ok(())
}

/// The status observer: a BUILD ticket denied is changes requested — the site
/// stays live, the slot stays held.
pub fn on_job_status(ctx: &mut Ctx<'_>, job: &Job, previous: JobStatus) {
    let Some(id) = request_of_job(job) else {
        return;
    };
    if job.status != JobStatus::Denied || previous == JobStatus::Denied {
        return;
    }
    let Some(rec) = state(ctx)
        .ok()
        .and_then(|st| st.hydration.requests.get(&id).cloned())
    else {
        return;
    };
    let RequestStatus::Activated { site, .. } = &rec.status else {
        return;
    };
    let site = site.clone();
    let Some(name) = set_site_review(ctx, &site, ReviewState::NeedsChanges) else {
        return;
    };
    let job_id = job.id;
    let site_for_status = site.clone();
    if update_request(ctx, &id, |r| {
        r.status = RequestStatus::NeedsChanges {
            site: site_for_status,
            job: Some(job_id),
        };
    })
    .is_err()
    {
        return;
    }
    let who = mush_core::output::display_name(ctx.w, ctx.actor);
    let reason = job
        .comments
        .last()
        .map(|c| c.text.clone())
        .unwrap_or_default();
    event(
        ctx,
        "atlas.site.changes_requested",
        format!("{who} asked for changes to {name}"),
        vec![rec.character, ctx.actor],
        &id,
        serde_json::json!({ "site": site.to_string(), "job": job.id, "reason": reason }),
    );
    if ctx.w.get(rec.character).is_some() && rec.character != ctx.actor {
        ctx.out.info(
            rec.character,
            format!("{who} asked for changes to {name}: {reason}"),
        );
    }
}

/// What [`strike`] did.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct StrikeReport {
    /// The request.
    pub request: String,
    /// The character.
    pub character: ObjId,
    /// Their strikes now.
    pub strikes: u32,
    /// Their cap now.
    pub cap: u32,
    /// The pack retired.
    pub pack: CanonicalId,
}

/// Strike a hydrated site: its pack is retired, the request struck, the character's
/// strikes raised (doc 14 §4.5 step 4).
///
/// # Errors
///
/// A message; a site that is not a hydration, or a pack that will not retire (a
/// room occupied, an exit from outside leading in), refuses with the reason.
pub fn strike(ctx: &mut Ctx<'_>, site: &RecordKey, reason: &str) -> Result<StrikeReport, String> {
    let (rec, name) = {
        let st = state(ctx)?;
        let site_rec = st
            .records
            .sites
            .get(site)
            .ok_or_else(|| format!("No site {site} on the atlas."))?;
        let SiteOrigin::Hydrated { request } = &site_rec.origin else {
            return Err(format!(
                "{} is staff-authored; retire its pack with @atlas/pack retire.",
                site_rec.name
            ));
        };
        let rec = st
            .hydration
            .requests
            .get(request)
            .ok_or_else(|| format!("The request behind {} is gone.", site_rec.name))?
            .clone();
        (rec, site_rec.name.clone())
    };
    let reason = reason.trim();
    if reason.is_empty() {
        return Err("A strike carries a reason.".to_string());
    }
    let pack = rec.pack.clone().unwrap_or_else(|| site.pack.clone());
    mush_content::module::retire_pack(ctx, &pack, &format!("struck: {reason}"))
        .map_err(|e| e.to_string())?;
    update_request(ctx, &rec.id, |r| {
        r.status = RequestStatus::Struck {
            reason: reason.to_string(),
        };
    })?;
    prune_requests(ctx, MAX_RETAINED_TERMINAL_REQUESTS);
    let standing = add_strike(ctx, rec.character)?;
    let cap = cap_of(state(ctx)?, rec.character);
    let who = mush_core::output::display_name(ctx.w, ctx.actor);
    event(
        ctx,
        "atlas.site.struck",
        format!("{name} was struck by {who}: {reason}"),
        vec![rec.character, ctx.actor],
        &rec.id,
        serde_json::json!({ "site": site.to_string(), "pack": pack.as_str(), "strikes": standing.strikes }),
    );
    event(
        ctx,
        "atlas.site.retired",
        format!("{name} is gone"),
        vec![rec.character],
        &rec.id,
        serde_json::json!({ "site": site.to_string(), "pack": pack.as_str(), "reason": reason }),
    );
    if ctx.w.get(rec.character).is_some() {
        ctx.out.info(
            rec.character,
            format!(
                "{name} was struck by {who}: {reason}. You have {} strike{}{}.",
                standing.strikes,
                if standing.strikes == 1 { "" } else { "s" },
                if cap == 0 {
                    "; no new requests until staff reset your cap"
                } else {
                    ""
                }
            ),
        );
    }
    Ok(StrikeReport {
        request: rec.id,
        character: rec.character,
        strikes: standing.strikes,
        cap,
        pack,
    })
}

/// A pack was retired by staff: the requests it stood for are withdrawn and the
/// retirement recorded.
pub fn note_pack_retired(ctx: &mut Ctx<'_>, pack: &CanonicalId, reason: &str) {
    let affected: Vec<RequestRec> = state(ctx)
        .map(|st| {
            st.hydration
                .requests
                .values()
                .filter(|r| r.pack.as_ref() == Some(pack) && r.status.outstanding())
                .cloned()
                .collect()
        })
        .unwrap_or_default();
    let had_affected = !affected.is_empty();
    for rec in affected {
        let site = rec.status.site().cloned();
        let _ = update_request(ctx, &rec.id, |r| {
            r.status = RequestStatus::Withdrawn {
                reason: format!("retired: {reason}"),
            };
        });
        event(
            ctx,
            "atlas.site.retired",
            format!(
                "a site built by {} was retired: {reason}",
                mush_core::output::display_name(ctx.w, rec.character)
            ),
            vec![rec.character],
            &rec.id,
            serde_json::json!({ "site": site.map(|s| s.to_string()), "pack": pack.as_str() }),
        );
    }
    if had_affected {
        prune_requests(ctx, MAX_RETAINED_TERMINAL_REQUESTS);
    }
}

/// Record one canon event for a request, when the canon module is composed.
fn event(
    ctx: &mut Ctx<'_>,
    kind: &'static str,
    summary: String,
    entities: Vec<ObjId>,
    request: &str,
    detail: serde_json::Value,
) {
    let ic_time = ctx.w.world_ic_now().at;
    let _ = mush_canon::commit(
        ctx,
        CanonDraft {
            kind: SmolStr::new_static(kind),
            summary,
            entities,
            scope: CanonScope::Public,
            ic_time,
            source: format!("{SOURCE_PREFIX}{request}"),
            detail,
        },
    );
}

/// A staff proposal applied live (doc 14 §4.4): a post-hoc BUILD ticket carrying the
/// pack digest, for the record; nobody has to act on it. `None` when the jobs module
/// is not composed.
pub fn record_staff_apply(ctx: &mut Ctx<'_>, pack: &Pack, author: ObjId) -> Option<u64> {
    let who = mush_core::output::display_name(ctx.w, author);
    mush_jobs::open_job(
        ctx,
        OpenJob {
            queue: SmolStr::new_static(BUILD_QUEUE),
            title: format!(
                "Applied {}@{} by {who}",
                pack.manifest().id(),
                pack.manifest().version()
            ),
            opener: author,
            text: Some(format!(
                "Staff applied {} live; digest {}. For the record — nothing to do.",
                pack.manifest().id(),
                pack.manifest().digest().to_hex()
            )),
            payload: None,
            tags: vec![SmolStr::new_static("build"), SmolStr::new_static("record")],
        },
    )
    .ok()
}

/// Register the BUILD payload handler and the status observer with the jobs module,
/// when it is composed. Called at the atlas's boot.
pub fn register_review(w: &mut World) {
    let handler: mush_jobs::PayloadHandlerFn = Arc::new(review_approve);
    if let Err(error) = mush_jobs::register_payload_handler(w, BUILD_HANDLER, handler) {
        tracing::debug!(%error, "atlas: no BUILD review handler");
    }
    let observer: mush_jobs::StatusObserverFn = Arc::new(on_job_status);
    if let Err(error) = mush_jobs::register_status_observer(w, STATUS_OBSERVER, observer) {
        tracing::debug!(%error, "atlas: no BUILD status observer");
    }
}

/// Whether `who` may review sites in `neighborhood`: a named reviewer, or a Builder.
#[must_use]
pub fn may_review(st: &AtlasState, w: &World, who: ObjId, neighborhood: &RecordKey) -> bool {
    st.records
        .neighborhoods
        .get(neighborhood)
        .is_some_and(|n| n.reviewers.contains(&who))
        || mush_core::perm::has_role(w, who, Role::Builder)
}

// ---------------------------------------------------------------------------
// The hand-off to the planner
// ---------------------------------------------------------------------------

/// The planner's entry, registered by the worldgen module at boot.
pub type ProposeFn =
    Arc<dyn Fn(&mut Ctx<'_>, ProposeRequest) -> Result<String, String> + Send + Sync>;

/// Told of a character when what `+build/status` says of their requests, cap or strikes has changed.
/// The write is done by then.
pub type StandingChangedFn = Arc<dyn Fn(&mut World, ObjId) + Send + Sync>;

/// The functions other modules register with the atlas.
#[derive(Clone, Default)]
pub struct AtlasHooks {
    /// `@atlas/propose`'s planner.
    pub propose: Option<ProposeFn>,
    /// Who hears of a changed standing: the `build` panel feed of mush-worldgen.
    pub standing_changed: Option<StandingChangedFn>,
}

impl std::fmt::Debug for AtlasHooks {
    fn fmt(&self, f: &mut std::fmt::Formatter<'_>) -> std::fmt::Result {
        f.debug_struct("AtlasHooks")
            .field("propose", &self.propose.is_some())
            .field("standing_changed", &self.standing_changed.is_some())
            .finish()
    }
}

/// Where a proposal is for.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ProposeScope {
    /// The world: a region pack.
    World,
    /// A region: a neighborhood pack.
    Region(RecordKey),
    /// A neighborhood: sites, rooms, people.
    Neighborhood(RecordKey),
}

/// What a proposal starts from.
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum ProposeSource {
    /// A brief.
    Prose(String),
    /// A pack on the shelf, reconceptualized (D-14-26).
    FromPack(CanonicalId),
    /// A player's request.
    Request(String),
}

/// A proposal, as `@atlas/propose` or `+build/place` hands it to the planner.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct ProposeRequest {
    /// Who asked.
    pub author: ObjId,
    /// Where.
    pub scope: ProposeScope,
    /// From what.
    pub source: ProposeSource,
}

/// Register the planner. Called from the worldgen module's boot.
///
/// # Errors
///
/// A message when the atlas is not composed or a planner is already registered.
pub fn register_proposer(w: &mut World, f: ProposeFn) -> Result<(), String> {
    let hooks = w
        .module_state_mut::<AtlasHooks>()
        .ok_or_else(|| "the atlas module is not loaded".to_string())?;
    if hooks.propose.is_some() {
        return Err("a planner is already registered".to_string());
    }
    hooks.propose = Some(f);
    Ok(())
}

/// Register who hears of a changed standing. Called from the worldgen module's boot; the last one
/// registered is told.
///
/// # Errors
///
/// A message when the atlas is not composed.
pub fn register_standing_observer(w: &mut World, f: StandingChangedFn) -> Result<(), String> {
    let hooks = w
        .module_state_mut::<AtlasHooks>()
        .ok_or_else(|| "the atlas module is not loaded".to_string())?;
    hooks.standing_changed = Some(f);
    Ok(())
}

/// Hand a proposal to the planner.
///
/// # Errors
///
/// The planner's refusal, or that none is composed.
pub fn propose(ctx: &mut Ctx<'_>, request: ProposeRequest) -> Result<String, String> {
    let planner = ctx
        .state::<AtlasHooks>()
        .and_then(|h| h.propose.clone())
        .ok_or_else(|| "No planner is composed on this server.".to_string())?;
    planner(ctx, request)
}

/// Every request, for `@atlas/standing` without a name and the planner's views.
#[must_use]
pub fn requests(st: &AtlasState) -> Vec<&RequestRec> {
    let mut all: Vec<&RequestRec> = st.hydration.requests.values().collect();
    all.sort_by_key(|r| std::cmp::Reverse(r.updated));
    all
}
