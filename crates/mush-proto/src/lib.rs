//! # mush-proto — the rustmush wire vocabulary
//!
//! The single protocol crate shared by the game core, both renderers, and the
//! web client (treaty ruling 1: **one protocol**). `mush-core` emits
//! [`OutputEvent`] values directly; `mush-ansi` renders them to ANSI bytes for
//! SSH, while the web transport serializes them as JSON — the enum *is* the
//! wire format. Client input arrives as [`ClientCommand`].
//!
//! Design invariants:
//!
//! - **serde only.** No async, no I/O, no game logic. Everything is
//!   `Serialize + Deserialize + Clone + Debug + PartialEq`.
//! - **Self-describing JSON.** Events and commands are adjacently tagged as
//!   `{"t": "<variant>", "d": <payload>}` so clients can route on `t` and
//!   ignore unknown event types.
//! - **Additive evolution.** Unknown fields are tolerated on deserialize
//!   (serde default behavior for established event shapes), while new
//!   authority-bearing `Invoke` payloads use a closed vocabulary. Optional
//!   fields carry `#[serde(default)]`, so new fields and new event
//!   kinds never break older peers. [`PROTO_VERSION`] bumps only on a
//!   breaking change.
//! - **Semantic text.** All player-visible prose is [`RichText`]: spans with
//!   semantic tags (`"exit"`, `"say"`, `"error"`, …), never raw ANSI, never
//!   HTML. Renderers resolve tags to colors/CSS themselves.
//!
//! The full server→client envelope used on the WebSocket wire is
//! [`Envelope`]; the session layer stamps `seq`/`ts`, and the event fields
//! flatten in beside them: `{"seq": 4212, "ts": ..., "t": "...", "d": ...}`.

// WS01-S12: the panic-shaped restriction lints this crate measures zero of,
// held at zero. `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` carries
// the measurement this set was cut from — including the counts of the lints
// NOT named here — and fails if this attribute loses one of them.
#![deny(
    clippy::unwrap_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

// The deny above has no test exemption, so a test or fixture helper that
// returns `Result` checks with `check!`/`check_eq!`/`check_ne!` — its asserts
// as early `Err` returns. Declared before every other module because
// `macro_rules!` is textually scoped.
#[cfg(test)]
#[macro_use]
mod test_checks;

pub mod acts;
mod caps;
mod client;
mod envelope;
mod event;
mod invoke;
mod legal_action;
mod receipt;
mod reply;
pub use reply::{OUTPUT_PREFIX_TAG, OUTPUT_SUFFIX_TAG, OutputBrackets};
mod text;

pub use caps::{ClientCaps, ClientKind, ColorDepth};
pub use client::{
    ClientCommand, MarketOriginalMindsKind, MarketOriginalMindsRequest, MindHoldingsSection,
    MindMarketRequest, PictureKind, Query,
};
pub use envelope::Envelope;
pub use event::{
    AssetPackInfo, AtlasMapDelta, AtlasMapFrame, ExitRef, InputMode, MAX_NOTICE_TEXT_BYTES,
    MAX_REQUEST_OPTIONS, MAX_REQUEST_PROMPT_BYTES, MAX_REQUEST_TEXT_BYTES, MAX_VIEW_COMMIT_BYTES,
    MAX_VIEW_DATA_BYTES, MAX_VIEW_ID_BYTES, MAX_VIEW_WIRE_INTEGER, MAX_VITAL_DETAIL_BYTES,
    MAX_VITAL_NAME_BYTES, MAX_VITALS_PER_FEED, MapSchema, MapUnit, NarrativeKind, NoticeAction,
    NoticeSeverity, ObjRef, OutputEvent, PanelFrameKind, PromptSpec, RequestKind, RequestOption,
    RespondChoice, RoomView, ViewCursor, ViewEnvelope, ViewEnvelopeError, ViewFrameDisposition,
    Vital, VitalRole, VitalState, VitalValue, VitalsFrame, VitalsFrameError, WhoEntry,
};
pub use invoke::{
    ContentStudioRequest, ContentStudioResponse, InvokeRequest, InvokeResult,
    LISTING_CODE_CHARACTERS, ListingCode, ListingCodeError, MAX_CONTENT_STUDIO_BRIEF_BYTES,
    MAX_CONTENT_STUDIO_BYTES, MAX_CONTENT_STUDIO_ID_BYTES, MAX_INVOKE_BYTES, MAX_INVOKE_DEPTH,
    MAX_MARKET_PLAYER_CHARS, MAX_MARKET_PRICE_BYTES, MAX_MARKET_ROYALTY_PERMILLE,
    MAX_MIND_CLAIM_HULLS, MAX_MIND_ENVELOPE_BYTES, MAX_MIND_SOURCE_BYTES, MAX_UNIT_DESIGN_BYTES,
    MAX_UNIT_DESIGN_ID_BYTES, MarketAction, MarketListingForm, MindDiagnostic, MindDraft, MindEdit,
    MindEditBase, MindLifecycle, MindPictureReport, MindRequest, MindResponse,
    REPOSITORY_ID_PREFIX, UnitDesignRequest, UnitDesignResponse, validate_invoke_json,
};
pub use legal_action::{
    LegalActionInteger, LegalActionParameters, LegalActionRequest, LegalActionResponse,
    LegalActionScalar, MAX_LEGAL_ACTION_PARAMETER_BYTES, MAX_LEGAL_ACTION_PARAMETERS,
    MAX_LEGAL_ACTION_TEXT_BYTES, ProjectedOfferId,
};
pub use receipt::{
    ActionStatusId, ActionStatusIdError, MAX_ACTION_STATUS_ID_BYTES,
    MAX_PROJECTED_ACTION_RESULT_BYTES, MAX_PROJECTED_ACTION_SUMMARY_BYTES, ProjectedActionReceipt,
    ProjectedActionReceiptError, ProjectedActionResult, ProjectedActionResultError,
    ProjectedActionStatus, ProjectedCommitToken, ProjectedCommitTokenError,
};
pub use text::{Color, CommandLink, OFFER_TAG, PLAYER_TEXT_TAG, RichText, Span, Style, text_of};

// Re-exported so downstream crates can name span tags / feeds without taking
// their own `smol_str` dependency.
pub use smol_str::SmolStr;

/// Wire protocol version, sent in [`OutputEvent::Hello`].
///
/// Bumped **only** on a breaking change to existing shapes. Additive changes
/// (new event variants, new optional fields) do not bump this: clients are
/// required to ignore unknown `t` values and unknown fields.
pub const PROTO_VERSION: u32 = 1;
