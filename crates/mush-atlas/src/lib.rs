//! # mush-atlas
//!
//! The spatial records (doc 14 §2), the rasterizer (§3.2), the `+atlas` text views
//! (§6) and `@atlas/pack` (§3.1), plus the starter area as shipped content (§2.6).
//! Plan §3.1, cut S1.
//!
//! Rooms stay primary: a room is an object with geometry attached ([`RoomGeo`]), and
//! every other record — region, locality, neighborhood, site, structure, portal,
//! connection, feature, tile — is the substrate that geometry sits in. Nothing here
//! knows who is in a room or what they are doing there.

// WS01-S12: a new crate is born with every panic-shaped restriction lint denied,
// and `crates/mush-contract-tests/tests/ci_policy/restriction_lints.rs` holds it there.
#![deny(
    clippy::unwrap_used,
    clippy::expect_used,
    clippy::indexing_slicing,
    clippy::panic,
    clippy::unreachable,
    clippy::panic_in_result_fn
)]

pub mod apply;
pub mod background;
pub mod cells;
pub mod commands;
pub mod def;
pub mod frame;
pub mod geom;
pub mod hydrate;
pub mod hydrate_cmd;
pub mod interface;
pub mod map_cmd;
pub mod module;
pub mod physics;
pub mod place;
pub mod raster;
pub mod record;
pub mod starter;
pub mod terrain;
pub mod theme;
pub mod theme_cmd;
pub mod trace;
pub mod travel;
pub mod travel_cmd;
mod travel_panel;
pub mod validate;
pub mod view;
pub mod window;
pub mod window_cmd;

pub use apply::{KINDS, put_connection, put_site, register_appliers, retire_record, stage_pack};
pub use background::{Ground, background};
pub use cells::{
    Cell, Cells, CellsError, MAX_COMPOSITE_CELLS, MAX_COMPOSITE_SIDE, MAX_TILE_CELLS,
    MAX_TILE_DOC_BYTES, MAX_TILE_SIDE,
};
pub use frame::{MAP_FEED, MapFeed, delta_for, empty_frame, frame_for, surface_label};
pub use geom::{GeomError, Point2, Point3, PointCm, Polygon2, Rect2, RectCm, Shape};
pub use hydrate::{
    Activation, AtlasHooks, BUILD_HANDLER, BUILD_QUEUE, DEFAULT_HYDRATION_CAP,
    DEFAULT_STRIKES_TO_ZERO, HydrationState, MAX_REQUESTS, MAX_REQUESTS_PER_PLAYER_WINDOW,
    MAX_RETAINED_TERMINAL_REQUESTS, MAX_WITHDRAWS_PER_PLAYER_WINDOW, Placement, ProposeFn,
    ProposeRequest, ProposeScope, ProposeSource, REQUEST_WINDOW_SECS, RequestRec, RequestStatus,
    Requested, StandingRec, StrikeReport, WITHDRAW_COOLDOWN_SECS,
};
pub use module::{
    ATTR_NS, AtlasConfig, AtlasLimits, AtlasModule, AtlasState, MAX_CONFIGURED_PACKS, NS,
    PackSource, is_staff, verify_sources,
};
pub use physics::{
    BASE_LOCOMOTIONS, BASE_MEDIA, BASE_TAGS, BIPED, CLASS_COUNT, Cost, Cover,
    DEFAULT_PATH_MAX_CELLS, Impassable, LOCOMOTION_JSON, LocomotionCosts, LocomotionTable, Opacity,
    Path, PathOutcome, PhysicsError, StepKind, SurfaceProps, move_cost, path, props, slope_pct,
};
pub use place::{PlaceRef, chain_for_room, find_place};
pub use record::{
    Access, BIOMES, Footprint, MAX_KNOWN_PLACES, NeighborhoodRec, PortalRec, RecordError,
    RecordKey, Records, RegionRec, RoomGeo, RoomKind, SiteRec, StructureRec, SurfaceRef, TileRec,
};
pub use terrain::TerrainClass;
pub use theme::{DescLength, Theme, resolve_place_theme, resolve_theme, world_theme};
pub use trace::{
    Blocker, Bresenham, CellGrid, CellSight, CellTrace, Crossed, EYE_HEIGHT_CM, Eye, Hearing,
    Sight, Trace, beam_path, canonical_ends, direct_fire_path, hearing, indirect_fire_path,
    line_cells, line_height_cm, line_of_sight, sight_only, terrain_sight_rule, trace_cells,
};
pub use travel::{
    DEFAULT_DWELL_FLOOR_S, DEFAULT_REAL_CAP_S, End, Heading, HoldReason, JourneyId, JourneyRec,
    JourneyState, MAX_INTERCEPT_HOLD_REAL_S, MAX_JOURNEYS, Node, RESUME_GRACE_S, TICK_TAG,
    TravelState, Traveler, Way, plan_legs,
};
pub use travel_panel::TRAVEL_FEED;
pub use validate::{
    Finding, Severity, ValidateContext, ValidateScope, blocking, check_pack, validate,
};
pub use window::{
    ACTOR_GROW_COOLDOWN_SECS, Compass, Composite, CompositeInput, CompositeJob, CompositeOutcome,
    DEFAULT_ARC_APEX_CM, DEFAULT_CELL_SIZES, DEFAULT_WINDOW_MARGIN_M, DEFAULT_WINDOW_MAX_CELLS,
    FeatureOverlay, MAX_INFLIGHT_COMPOSITES, OpenRequest, STREET_CELL_CM, StepReport, StepTarget,
    SurfaceComposite, WINDOW_PERSIST_DEBOUNCE_SECS, WindowEntry, WindowFrame, Windows,
    arc_geometry, capture, choose_cell, composite, next_through, register_cell_size, resolve_room,
    run_async,
};

#[cfg(test)]
mod help_figures;
