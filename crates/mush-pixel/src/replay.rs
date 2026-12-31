//! **The replay as a picture** (doc 21 cut G.8; bucket B): a finished
//! match's `arena.replay` document (16b cut I.1) drawn as a [`Scene`] over
//! the ground it was fought on — the whole field, north up, every roster unit
//! in its team's colour with its heading and its trail, the shots as lines
//! from shooter to target for a moment after they were fired, the wrecks, the
//! named spots, the unit in focus ringed — and under it a timeline the whole
//! match long, with the keyframes, every shot and every wreck marked on it
//! and the cursor where the picture stands.
//!
//! **Where the cursor stands is the client's** (16b cut I.2: every step of a
//! replay is the client's own, over the document it holds). The viewer's
//! cursor reaches the picture as a client-local feed, [`REPLAY_CURSOR_FEED`]
//! (`{"match", "t_ms", "focus"}`), which no server sends.
//!
//! **Between keyframes the picture is a drawing, and says so** (16c N9's
//! default, the web's rule): the arena recorded where every unit stood every
//! `summary_ms`; strictly between two keyframes each unit moves in a straight
//! line and turns along the shorter arc, and the title reads `DRAWN BETWEEN
//! KEYFRAMES 2 AND 3`. On a keyframe's own time it is that keyframe; past the
//! last, the last keyframe held (`HELD`).
//!
//! **Both sides are shown** (Q37): a replay is of a finished match and names
//! every tank by the callsign the arena gave it; the document carries no
//! object number, no pilot and no contact id, so none reaches the picture.

use std::time::Duration;

use serde_json::Value;

use crate::Frame;
use crate::cockpit::{
    ARENA_MAP_FEED, COCKPIT_FEED, CockpitPicture, map_from_feed, terrain_from_feed,
};
use crate::frame::Rgb;
use crate::iso25d::Iso25DPicture;
use crate::math::Det as _;
use crate::overhead::{biome_ground_rgb, relief, shade};
use crate::overlay::{
    BLUE_TEAM, DIM, PANEL, RED_TEAM, TEXT, WRECK, YOU, draw_card, fill_rect, text,
};
use crate::picture::{BUCKET_B_INTERVAL, Feeds, Look, Picture};
use crate::scene::{Anchor, Item, Scene, Shape, Transform, Viewport};

/// The replay document's feed (16b cut I.1's `arena_bridge::REPLAY_FEED`).
pub const REPLAY_FEED: &str = "arena.replay";

/// The live staff watcher's feed (16b cut I.4's `arena_bridge::OBSERVER_FEED`).
pub const OBSERVER_FEED: &str = "arena.observer";

/// The viewer's cursor over the held document: `{"match", "t_ms", "focus", "view"}`.
/// Client-local — the TUI writes it from its own state for each draw, and no
/// server sends it.
pub const REPLAY_CURSOR_FEED: &str = "replay.cursor";

/// Which camera a match replay or live `@arena/watch` picture draws, cycled by `v`.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum ReplayCamera {
    /// Full-arena north-up overview with trails, shots, and timeline (default).
    #[default]
    Overview,
    /// 2.5D tactical follow-cam centred on the focused unit.
    Iso25d,
    /// First-person ride-along camera from inside the focused unit's cockpit.
    FirstPerson,
}

impl ReplayCamera {
    /// Parse a camera mode name from `replay.cursor`'s `"view"` field.
    #[must_use]
    pub fn from_name(name: &str) -> Option<ReplayCamera> {
        match name.trim() {
            "overview" | "overhead" => Some(ReplayCamera::Overview),
            "iso25d" | "2.5d" | "tactical" => Some(ReplayCamera::Iso25d),
            "first_person" | "cockpit" | "fp" => Some(ReplayCamera::FirstPerson),
            _ => None,
        }
    }

    /// Canonical wire string for `replay.cursor`'s `"view"` field.
    #[must_use]
    pub fn as_str(self) -> &'static str {
        match self {
            ReplayCamera::Overview => "overview",
            ReplayCamera::Iso25d => "iso25d",
            ReplayCamera::FirstPerson => "first_person",
        }
    }

    /// Cycle to the next replay camera (`Overview -> Iso25d -> FirstPerson -> Overview`).
    #[must_use]
    pub fn next(self) -> ReplayCamera {
        match self {
            ReplayCamera::Overview => ReplayCamera::Iso25d,
            ReplayCamera::Iso25d => ReplayCamera::FirstPerson,
            ReplayCamera::FirstPerson => ReplayCamera::Overview,
        }
    }
}

/// How long a shot's line stays drawn after it was fired, arena ms.
pub const SHOT_SHOWN_MS: i64 = 1_500;

/// From what age a trail is drawn faded, arena seconds.
pub const TRAIL_FADES_AFTER_S: u32 = 30;

const RED_TRAIL: Rgb = [150, 56, 48];
const BLUE_TRAIL: Rgb = [62, 100, 160];
const RED_OLD: Rgb = [84, 44, 40];
const BLUE_OLD: Rgb = [44, 62, 94];
const HIT: Rgb = [255, 220, 90];
const MISS: Rgb = [150, 150, 150];
const TRACK: Rgb = [48, 52, 62];
const PLAYED: Rgb = [92, 98, 112];
const FIELD_EDGE: Rgb = [96, 104, 120];
const ZONE: Rgb = [242, 201, 76];

/// Retained Kitty image ID (`170`) for the bottom replay/observer banner and
/// timeline bar overlaid on `Iso25d` and `FirstPerson` follow-cams (`z = -1`).
#[cfg(feature = "encode")]
pub const IMAGE_ID_RP_BAR: u32 = 170;
/// Retained Kitty image ID (`171`) for the full-arena `Overview` view (`z = -50`).
#[cfg(feature = "encode")]
pub const IMAGE_ID_RP_OVERVIEW: u32 = 171;

/// Kitty placement ID (`70`) for `IMAGE_ID_RP_BAR`.
#[cfg(feature = "encode")]
pub const PLACEMENT_RP_BAR: u32 = 70;
/// Kitty placement ID (`71`) for `IMAGE_ID_RP_OVERVIEW`.
#[cfg(feature = "encode")]
pub const PLACEMENT_RP_OVERVIEW: u32 = 71;

#[cfg(feature = "encode")]
const Z_RP_BAR: i32 = -1;
#[cfg(feature = "encode")]
const Z_RP_OVERVIEW: i32 = -50;
#[cfg(feature = "encode")]
const CHROMA_KEY_RP: Rgb = [1, 0, 1];

/// The replay as a [`Picture`]: drawn from the held document, the ground and
/// the cursor, on bucket B's clock (on change; the TUI runs it faster while
/// playing). Keeps the ground drawn at the size it was last drawn at, plus
/// follow-cam instances for [`ReplayCamera::Iso25d`] and [`ReplayCamera::FirstPerson`].
#[derive(Debug, Default)]
pub struct ReplayPicture {
    ground: Option<(GroundKey, Frame)>,
    camera: ReplayCamera,
    iso25d: Iso25DPicture,
    cockpit: CockpitPicture,
    #[cfg(feature = "encode")]
    kitty_last_camera: Option<ReplayCamera>,
    #[cfg(feature = "encode")]
    kitty_overview_hash: Option<u64>,
    #[cfg(feature = "encode")]
    kitty_overview_area: Option<(u16, u16, u16, u16)>,
    #[cfg(feature = "encode")]
    kitty_bar_hash: Option<u64>,
    #[cfg(feature = "encode")]
    kitty_bar_area: Option<(u16, u16, u16, u16)>,
}

/// What a drawn ground was drawn from.
#[derive(Clone, Debug, PartialEq, Eq)]
struct GroundKey {
    match_id: i64,
    surface: String,
    cells: (usize, usize),
    px: (i64, i64),
}

/// Minimal [`Feeds`] adapter for feeding synthesized `arena.cockpit` and
/// `arena.map` payloads into [`Iso25DPicture`] and [`CockpitPicture`].
struct FollowFeeds<'a> {
    cockpit: Value,
    map: Option<&'a Value>,
}

impl Feeds for FollowFeeds<'_> {
    fn feed(&self, name: &str) -> Option<&Value> {
        match name {
            COCKPIT_FEED => Some(&self.cockpit),
            ARENA_MAP_FEED => self.map,
            _ => None,
        }
    }
}

impl ReplayPicture {
    /// A replay picture.
    #[must_use]
    pub fn new() -> ReplayPicture {
        ReplayPicture::default()
    }

    /// Current replay camera mode.
    #[must_use]
    pub fn camera(&self) -> ReplayCamera {
        self.camera
    }

    /// Set the replay camera mode (`Overview`, `Iso25d`, or `FirstPerson`).
    pub fn set_camera(&mut self, camera: ReplayCamera) {
        self.camera = camera;
    }

    /// Cycle to the next replay camera mode.
    pub fn cycle_camera(&mut self) -> ReplayCamera {
        self.camera = self.camera.next();
        self.camera
    }

    /// Return Kitty Graphics escape bytes that delete all retained Replay and
    /// follow-cam image IDs (`170`, `171`, `Iso25DPicture`, and `CockpitPicture`),
    /// and reset cached placement state.
    #[cfg(feature = "encode")]
    pub fn cleanup_kitty_bytes(&mut self) -> Vec<u8> {
        let mut out = Vec::new();
        if self.kitty_bar_hash.is_some() {
            crate::kitty::delete_image_bytes(&mut out, IMAGE_ID_RP_BAR);
        }
        if self.kitty_overview_hash.is_some() {
            crate::kitty::delete_image_bytes(&mut out, IMAGE_ID_RP_OVERVIEW);
        }
        out.extend_from_slice(&self.iso25d.cleanup_kitty_bytes());
        out.extend_from_slice(&self.cockpit.cleanup_kitty_bytes());
        self.kitty_last_camera = None;
        self.kitty_overview_hash = None;
        self.kitty_overview_area = None;
        self.kitty_bar_hash = None;
        self.kitty_bar_area = None;
        out
    }

    /// Invalidate a specific retained Kitty image ID if the terminal evicted it.
    #[cfg(feature = "encode")]
    pub fn invalidate_image(&mut self, image_id: u32) {
        if image_id == IMAGE_ID_RP_BAR {
            self.kitty_bar_hash = None;
            self.kitty_bar_area = None;
        } else if image_id == IMAGE_ID_RP_OVERVIEW {
            self.kitty_overview_hash = None;
            self.kitty_overview_area = None;
        } else {
            self.iso25d.invalidate_image(image_id);
            self.cockpit.invalidate_image(image_id);
        }
    }

    /// Force all retained Kitty placements to re-emit on the next tick.
    #[cfg(feature = "encode")]
    pub fn invalidate_placements(&mut self) {
        self.kitty_overview_area = None;
        self.kitty_bar_area = None;
        self.iso25d.invalidate_placements();
        self.cockpit.invalidate_placements();
    }

    /// Render the Replay or live `@arena/watch` picture as a retained Kitty
    /// Graphics stream at `1280x` (`640x` fallback when `cell` is unknown or
    /// `step_down` is true):
    /// - `ReplayCamera::Iso25d` and `ReplayCamera::FirstPerson` delegate their
    ///   world viewports to [`Iso25DPicture::draw_kitty`] and
    ///   [`CockpitPicture::draw_kitty`], and composite the replay banner +
    ///   timeline bar as a retained RGBA overlay (`IMAGE_ID_RP_BAR = 170`,
    ///   `PLACEMENT_RP_BAR = 70`, `z = -1`).
    /// - `ReplayCamera::Overview` renders at `1280x` (`640x` fallback) and
    ///   retains `IMAGE_ID_RP_OVERVIEW = 171` (`PLACEMENT_RP_OVERVIEW = 71`,
    ///   `z = -50`) when the frame hash is unchanged.
    #[cfg(feature = "encode")]
    pub fn draw_kitty(
        &mut self,
        feeds: &dyn Feeds,
        look: &Look,
        area: (u16, u16, u16, u16),
        cell: Option<crate::caps::CellSize>,
        step_down: bool,
    ) -> Option<(crate::iso25d::Viewport25D, Vec<u8>)> {
        let vp = crate::cockpit_kitty::viewport_fp(area.2, area.3, cell, step_down);
        let (vw, vh) = (vp.width_px, vp.height_px);
        let placed_area = (
            area.0.saturating_add(vp.col_offset),
            area.1.saturating_add(vp.row_offset),
            vp.cols,
            vp.rows,
        );
        let mut ops = Vec::new();

        let Some(doc) = feeds
            .feed(REPLAY_FEED)
            .and_then(Replay::of)
            .or_else(|| feeds.feed(OBSERVER_FEED).and_then(Replay::from_observer))
        else {
            if self.kitty_last_camera.is_some() {
                ops.extend_from_slice(&self.cleanup_kitty_bytes());
            }
            let mut card = Frame::new(vw, vh);
            draw_card(&mut card, "WAITING FOR THE REPLAY");
            let h = card.hash();
            if self.kitty_overview_hash != Some(h) {
                let png = crate::png::encode(&card);
                crate::kitty::transmit_bytes(&mut ops, &png, IMAGE_ID_RP_OVERVIEW);
                self.kitty_overview_hash = Some(h);
                self.kitty_overview_area = None;
            }
            if self.kitty_overview_area != Some(placed_area) {
                crate::overhead::place_kitty_subrect(
                    &mut ops,
                    IMAGE_ID_RP_OVERVIEW,
                    PLACEMENT_RP_OVERVIEW,
                    placed_area,
                    (0, 0, vw as u32, vh as u32),
                    Z_RP_OVERVIEW,
                );
                self.kitty_overview_area = Some(placed_area);
            }
            return Some((vp, crate::overhead::wrap_kitty_sync(ops)));
        };

        let cursor = feeds.feed(REPLAY_CURSOR_FEED);
        let t_ms = cursor
            .and_then(|c| c.get("t_ms"))
            .and_then(Value::as_i64)
            .unwrap_or_else(|| doc.keyframes.first().map_or(0, |k| k.t_ms));
        let focus = cursor
            .and_then(|c| c.get("focus"))
            .and_then(Value::as_u64)
            .and_then(|f| usize::try_from(f).ok())
            .unwrap_or(0);
        let camera = cursor
            .and_then(|c| c.get("view"))
            .and_then(Value::as_str)
            .and_then(ReplayCamera::from_name)
            .unwrap_or(self.camera);
        let ground = feeds
            .feed(ARENA_MAP_FEED)
            .filter(|m| m.get("seated").and_then(Value::as_bool) != Some(false))
            .filter(|m| m.get("match").and_then(Value::as_i64) == Some(doc.match_id));

        if self.kitty_last_camera != Some(camera) {
            ops.extend_from_slice(&self.cleanup_kitty_bytes());
            self.kitty_last_camera = Some(camera);
        }

        match camera {
            ReplayCamera::Overview => {
                let mut frame = Frame::new(vw, vh);
                let scene = replay_scene(&frame, &doc, ground, t_ms, focus, look, &mut self.ground);
                scene.draw(&mut frame);
                let h = frame.hash();
                if self.kitty_overview_hash != Some(h) {
                    let png = crate::png::encode(&frame);
                    crate::kitty::transmit_bytes(&mut ops, &png, IMAGE_ID_RP_OVERVIEW);
                    self.kitty_overview_hash = Some(h);
                    self.kitty_overview_area = None;
                }
                if self.kitty_overview_area != Some(placed_area) {
                    crate::overhead::place_kitty_subrect(
                        &mut ops,
                        IMAGE_ID_RP_OVERVIEW,
                        PLACEMENT_RP_OVERVIEW,
                        placed_area,
                        (0, 0, vw as u32, vh as u32),
                        Z_RP_OVERVIEW,
                    );
                    self.kitty_overview_area = Some(placed_area);
                }
                Some((vp, crate::overhead::wrap_kitty_sync(ops)))
            }
            ReplayCamera::Iso25d | ReplayCamera::FirstPerson => {
                let cell_cm = ground
                    .and_then(|m| m.get("cell_cm"))
                    .and_then(Value::as_i64)
                    .unwrap_or(1_000)
                    .max(100);
                let Some(cockpit) = doc.cockpit_at(t_ms, focus, cell_cm) else {
                    let mut frame = Frame::new(vw, vh);
                    let scene =
                        replay_scene(&frame, &doc, ground, t_ms, focus, look, &mut self.ground);
                    scene.draw(&mut frame);
                    let h = frame.hash();
                    if self.kitty_overview_hash != Some(h) {
                        let png = crate::png::encode(&frame);
                        crate::kitty::transmit_bytes(&mut ops, &png, IMAGE_ID_RP_OVERVIEW);
                        self.kitty_overview_hash = Some(h);
                        self.kitty_overview_area = None;
                    }
                    if self.kitty_overview_area != Some(placed_area) {
                        crate::overhead::place_kitty_subrect(
                            &mut ops,
                            IMAGE_ID_RP_OVERVIEW,
                            PLACEMENT_RP_OVERVIEW,
                            placed_area,
                            (0, 0, vw as u32, vh as u32),
                            Z_RP_OVERVIEW,
                        );
                        self.kitty_overview_area = Some(placed_area);
                    }
                    return Some((vp, crate::overhead::wrap_kitty_sync(ops)));
                };
                let fallback_map;
                let map_val = if let Some(g) = ground {
                    Some(g)
                } else {
                    let (cw, ch) = (doc.cells.0.max(16), doc.cells.1.max(16));
                    let row = serde_json::json!([[".", cw]]);
                    fallback_map = serde_json::json!({
                        "match": doc.match_id,
                        "width": cw,
                        "height": ch,
                        "cell_cm": cell_cm,
                        "legend": [[".", "grass"]],
                        "rows": vec![row; ch],
                    });
                    Some(&fallback_map)
                };
                let follow = FollowFeeds {
                    cockpit,
                    map: map_val,
                };
                let (sub_vp, sub_bytes) = if camera == ReplayCamera::Iso25d {
                    self.iso25d
                        .draw_kitty(&follow, look, area, cell, step_down)?
                } else {
                    self.cockpit
                        .draw_kitty(&follow, look, area, cell, step_down, true)?
                };
                ops.extend_from_slice(&sub_bytes);

                let (bw, bh) = (sub_vp.width_px, sub_vp.height_px);
                let sub_placed = (
                    area.0.saturating_add(sub_vp.col_offset),
                    area.1.saturating_add(sub_vp.row_offset),
                    sub_vp.cols,
                    sub_vp.rows,
                );
                let mut bar_frame = Frame::new(bw, bh);
                fill_rect(&mut bar_frame, 0, 0, bw as i64, bh as i64, CHROMA_KEY_RP);
                draw_follow_banner(&mut bar_frame, &doc, t_ms, focus, camera);
                let rgba = crate::overhead::frame_to_rgba_chroma(&bar_frame, CHROMA_KEY_RP);
                let bar_hash = crate::overhead::fnv1a_bytes(&rgba);
                let mut bar_ops = Vec::new();
                if self.kitty_bar_hash != Some(bar_hash) {
                    let png = crate::png::encode_rgba(bw, bh, &rgba);
                    crate::kitty::transmit_bytes(&mut bar_ops, &png, IMAGE_ID_RP_BAR);
                    self.kitty_bar_hash = Some(bar_hash);
                    self.kitty_bar_area = None;
                }
                if self.kitty_bar_area != Some(sub_placed) {
                    crate::overhead::place_kitty_subrect(
                        &mut bar_ops,
                        IMAGE_ID_RP_BAR,
                        PLACEMENT_RP_BAR,
                        sub_placed,
                        (0, 0, bw as u32, bh as u32),
                        Z_RP_BAR,
                    );
                    self.kitty_bar_area = Some(sub_placed);
                }
                if !bar_ops.is_empty() {
                    ops.extend_from_slice(&crate::overhead::wrap_kitty_sync(bar_ops));
                }
                Some((sub_vp, ops))
            }
        }
    }
}

impl Picture for ReplayPicture {
    fn feeds(&self) -> &'static [&'static str] {
        &[REPLAY_FEED, ARENA_MAP_FEED, REPLAY_CURSOR_FEED]
    }

    fn interval(&self) -> Duration {
        BUCKET_B_INTERVAL
    }

    fn draw(&mut self, frame: &mut Frame, feeds: &dyn Feeds, look: &Look) -> bool {
        let Some(doc) = feeds
            .feed(REPLAY_FEED)
            .and_then(Replay::of)
            .or_else(|| feeds.feed(OBSERVER_FEED).and_then(Replay::from_observer))
        else {
            draw_card(frame, "WAITING FOR THE REPLAY");
            return true;
        };
        let cursor = feeds.feed(REPLAY_CURSOR_FEED);
        let t_ms = cursor
            .and_then(|c| c.get("t_ms"))
            .and_then(Value::as_i64)
            .unwrap_or_else(|| doc.keyframes.first().map_or(0, |k| k.t_ms));
        let focus = cursor
            .and_then(|c| c.get("focus"))
            .and_then(Value::as_u64)
            .and_then(|f| usize::try_from(f).ok())
            .unwrap_or(0);
        let camera = cursor
            .and_then(|c| c.get("view"))
            .and_then(Value::as_str)
            .and_then(ReplayCamera::from_name)
            .unwrap_or(self.camera);
        let ground = feeds
            .feed(ARENA_MAP_FEED)
            .filter(|m| m.get("seated").and_then(Value::as_bool) != Some(false))
            .filter(|m| m.get("match").and_then(Value::as_i64) == Some(doc.match_id));
        match camera {
            ReplayCamera::Overview => {
                let scene = replay_scene(frame, &doc, ground, t_ms, focus, look, &mut self.ground);
                scene.draw(frame);
            }
            ReplayCamera::Iso25d | ReplayCamera::FirstPerson => {
                let cell_cm = ground
                    .and_then(|m| m.get("cell_cm"))
                    .and_then(Value::as_i64)
                    .unwrap_or(1_000)
                    .max(100);
                if let Some(cockpit) = doc.cockpit_at(t_ms, focus, cell_cm) {
                    let fallback_map;
                    let map_val = if let Some(g) = ground {
                        Some(g)
                    } else {
                        let (cw, ch) = (doc.cells.0.max(16), doc.cells.1.max(16));
                        let row = serde_json::json!([[".", cw]]);
                        fallback_map = serde_json::json!({
                            "match": doc.match_id,
                            "width": cw,
                            "height": ch,
                            "cell_cm": cell_cm,
                            "legend": [[".", "grass"]],
                            "rows": vec![row; ch],
                        });
                        Some(&fallback_map)
                    };
                    let follow = FollowFeeds {
                        cockpit,
                        map: map_val,
                    };
                    if camera == ReplayCamera::Iso25d {
                        let _ = self.iso25d.draw(frame, &follow, look);
                    } else {
                        let _ = self.cockpit.draw(frame, &follow, look);
                    }
                    draw_follow_banner(frame, &doc, t_ms, focus, camera);
                } else {
                    let scene =
                        replay_scene(frame, &doc, ground, t_ms, focus, look, &mut self.ground);
                    scene.draw(frame);
                }
            }
        }
        true
    }
}

// ---- the document ----------------------------------------------------------

/// One roster unit.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Unit {
    /// The callsign the arena gave it.
    pub callsign: String,
    /// Whether it flew blue (anything else reads red, as the server's reader
    /// keeps an unreadable side).
    pub blue: bool,
}

/// Where a unit stood: cell `x`, `y` and a heading in degrees.
pub type Slot = (f64, f64, f64);

/// One keyframe: its arena millisecond and a slot a roster unit.
#[derive(Clone, Debug, PartialEq)]
pub struct Keyframe {
    /// The arena millisecond.
    pub t_ms: i64,
    /// One a roster unit; `None` when it is not in the keyframe.
    pub units: Vec<Option<Slot>>,
}

/// One shot: when, who fired at whom, and whether it hit.
#[derive(Clone, Debug, PartialEq, Eq)]
pub struct Shot {
    /// The arena millisecond.
    pub t_ms: i64,
    /// The shooter's roster index.
    pub shooter: usize,
    /// The target's roster index.
    pub target: usize,
    /// Whether the outcome word was `hit`.
    pub hit: bool,
}

/// **A read of an `arena.replay` document** (16b cut I.1's
/// `Replay::to_document`), total over what the wire might carry: a missing or
/// malformed key reads empty, and a keyframe slot that is not three numbers
/// reads as not in the keyframe.
#[derive(Clone, Debug, PartialEq)]
pub struct Replay {
    /// The match it is a replay of.
    pub match_id: i64,
    /// The arena's size, cells.
    pub cells: (usize, usize),
    /// The roster, in roster order.
    pub roster: Vec<Unit>,
    /// The keyframes, in time order.
    pub keyframes: Vec<Keyframe>,
    /// The shots, in firing order.
    pub shots: Vec<Shot>,
    /// The wrecks: arena millisecond and roster index.
    pub destroyed: Vec<(i64, usize)>,
    /// When the match ended.
    pub end_ms: i64,
    /// The outcome word (`red`, `blue`, `draw`, `timeout`, `abort`, `void`).
    pub outcome: String,
    /// The zone of a hold match, its cell and the cells round it. Only a live picture names it.
    pub zone: Option<((f64, f64), f64)>,
}

impl Replay {
    /// The document in `value`, or `None` for anything else — the pushed
    /// grid, `available: false`, or a payload with no match.
    #[must_use]
    pub fn of(value: &Value) -> Option<Replay> {
        if value.pointer("/schema/shape").and_then(Value::as_str) != Some("replay")
            || value.get("available").and_then(Value::as_bool) == Some(false)
        {
            return None;
        }
        let match_id = value.get("match").and_then(Value::as_i64)?;
        let list = |key: &str| {
            value
                .get(key)
                .and_then(Value::as_array)
                .map_or(&[][..], Vec::as_slice)
        };
        let size = |key: &str| {
            value
                .get(key)
                .and_then(Value::as_u64)
                .and_then(|n| usize::try_from(n).ok())
                .unwrap_or(0)
        };
        let index = |v: Option<&Value>| {
            v.and_then(Value::as_u64)
                .and_then(|n| usize::try_from(n).ok())
        };
        let roster = list("roster")
            .iter()
            .map(|u| Unit {
                callsign: u
                    .get("callsign")
                    .and_then(Value::as_str)
                    .unwrap_or("?")
                    .chars()
                    .take(8)
                    .collect(),
                blue: u.get("team").and_then(Value::as_str) == Some("blue"),
            })
            .collect();
        let keyframes = list("keyframes")
            .iter()
            .filter_map(|kf| {
                let t_ms = kf
                    .get(0)
                    .or_else(|| kf.get("t_ms"))
                    .and_then(Value::as_i64)?;
                let raw_units = kf
                    .get(1)
                    .or_else(|| kf.get("units"))
                    .and_then(Value::as_array)?;
                let units = raw_units
                    .iter()
                    .map(|slot| {
                        if let Some(row) = slot.as_array() {
                            let n = |i: usize| row.get(i).and_then(Value::as_f64);
                            Some((n(0)?, n(1)?, n(2)?.rem_euclid(360.0)))
                        } else {
                            let x = slot.get("x").and_then(Value::as_f64)?;
                            let y = slot.get("y").and_then(Value::as_f64)?;
                            let h = slot
                                .get("heading_deg")
                                .and_then(Value::as_f64)
                                .unwrap_or(0.0);
                            Some((x, y, h.rem_euclid(360.0)))
                        }
                    })
                    .collect();
                Some(Keyframe { t_ms, units })
            })
            .collect();
        let shots = list("shots")
            .iter()
            .filter_map(|s| {
                let t_ms = s.get(0).or_else(|| s.get("t_ms")).and_then(Value::as_i64)?;
                let shooter = index(s.get(1).or_else(|| s.get("shooter")))?;
                let target = index(s.get(2).or_else(|| s.get("target")))?;
                let hit = s
                    .get(3)
                    .or_else(|| s.get("outcome"))
                    .and_then(Value::as_str)?
                    == "hit";
                Some(Shot {
                    t_ms,
                    shooter,
                    target,
                    hit,
                })
            })
            .collect();
        let destroyed = list("destroyed")
            .iter()
            .filter_map(|d| Some((d.get(0)?.as_i64()?, index(d.get(1))?)))
            .collect();
        Some(Replay {
            match_id,
            cells: (size("width"), size("height")),
            roster,
            keyframes,
            shots,
            destroyed,
            end_ms: value.get("end_ms").and_then(Value::as_i64).unwrap_or(0),
            outcome: value
                .get("outcome")
                .and_then(Value::as_str)
                .unwrap_or("")
                .to_string(),
            zone: None,
        })
    }

    /// Build a one-keyframe [`Replay`] from a live `@arena/watch` (`arena.observer`)
    /// payload so live matches can be rendered across all three views.
    #[must_use]
    pub fn from_observer(value: &Value) -> Option<Replay> {
        if value.get("watching").and_then(Value::as_bool) == Some(false) {
            return None;
        }
        let match_id = value.get("match").and_then(Value::as_i64)?;
        let now_ms = value.get("now_ms").and_then(Value::as_i64).unwrap_or(0);
        let size = |key: &str| {
            value
                .get(key)
                .and_then(Value::as_u64)
                .and_then(|n| usize::try_from(n).ok())
                .unwrap_or(0)
        };
        let rows = value
            .get("units")
            .and_then(Value::as_array)
            .map_or(&[][..], Vec::as_slice);
        let mut roster = Vec::with_capacity(rows.len());
        let mut slots = Vec::with_capacity(rows.len());
        let mut destroyed = Vec::new();
        for (idx, row) in rows.iter().enumerate() {
            let callsign = row
                .get(0)
                .and_then(Value::as_str)
                .unwrap_or("?")
                .chars()
                .take(8)
                .collect();
            let blue = row.get(1).and_then(Value::as_str) == Some("B");
            let x = row.get(2).and_then(Value::as_f64);
            let y = row.get(3).and_then(Value::as_f64);
            let heading = row
                .get(4)
                .and_then(Value::as_f64)
                .unwrap_or(0.0)
                .rem_euclid(360.0);
            let flags = row.get(6).and_then(Value::as_str).unwrap_or("");
            if flags.contains('w') {
                destroyed.push((now_ms, idx));
            }
            roster.push(Unit { callsign, blue });
            slots.push(x.zip(y).map(|(x, y)| (x, y, heading)));
        }
        Some(Replay {
            match_id,
            cells: (size("width"), size("height")),
            roster,
            keyframes: vec![Keyframe {
                t_ms: now_ms,
                units: slots,
            }],
            shots: Vec::new(),
            destroyed,
            end_ms: now_ms,
            outcome: String::new(),
            zone: value.get("objective").and_then(|zone| {
                let at = |i: usize| zone.get("cell")?.get(i)?.as_f64();
                Some(((at(0)?, at(1)?), zone.get("radius_cells")?.as_f64()?))
            }),
        })
    }

    /// Synthesize an `arena.cockpit` frame at `t_ms` from the perspective of
    /// roster unit `focus` (`cell_cm` is the arena cell size in centimetres).
    #[must_use]
    pub fn cockpit_at(&self, t_ms: i64, focus: usize, cell_cm: i64) -> Option<Value> {
        let idx = if focus < self.roster.len() { focus } else { 0 };
        let focus_unit = self.roster.get(idx)?;
        let at = self.frame_at(t_ms);
        let (fx, fy, fheading) = at.units.get(idx).copied().flatten()?;
        let cell_m = (cell_cm.max(1) as f64) / 100.0;
        let x_cm = ((fx + 0.5) * cell_cm as f64).round() as i64;
        let y_cm = ((fy + 0.5) * cell_cm as f64).round() as i64;
        let heading_mdeg = (fheading * 1_000.0).round() as i64;

        // Estimate ground speed in kph from positional change over a 1s window.
        let at_next = self.frame_at((t_ms + 1_000).min(self.end_ms.max(t_ms)));
        let speed_kph = if let Some((nx, ny, _)) = at_next.units.get(idx).copied().flatten() {
            let dist_m = ((nx - fx) * cell_m).det_hypot((ny - fy) * cell_m);
            (dist_m * 3.6).round() as i64
        } else {
            0
        };

        // Find any recent shot fired by the focused unit so 2.5D & First-Person
        // views render live weapon tracers and target lock boxes.
        let recent_shot = self
            .shots
            .iter()
            .rev()
            .find(|s| s.shooter == idx && s.t_ms <= t_ms && t_ms - s.t_ms < SHOT_SHOWN_MS);
        let lock_id = recent_shot
            .filter(|s| s.target < self.roster.len())
            .map(|s| (s.target + 1) as i64);
        let lock_designator = recent_shot
            .and_then(|s| self.roster.get(s.target))
            .map(|u| u.callsign.clone());

        let mut contacts = Vec::new();
        for (i, u) in self.roster.iter().enumerate() {
            if i == idx {
                continue;
            }
            let Some((ux, uy, uheading)) = at.units.get(i).copied().flatten() else {
                continue;
            };
            let dx_m = (ux - fx) * cell_m;
            let dy_m = (uy - fy) * cell_m;
            let range_m = dx_m.det_hypot(dy_m).round() as i64;
            let bearing_deg = dx_m.det_atan2(dy_m).to_degrees().rem_euclid(360.0).round() as i64;
            let wrecked = self.wrecked_by(i, t_ms);
            let same_side = u.blue == focus_unit.blue;
            let relation = if same_side { "friendly" } else { "hostile" };
            let iff = if wrecked { "wreck" } else { relation };
            let hits_taken = self
                .shots
                .iter()
                .filter(|s| s.target == i && s.hit && s.t_ms <= t_ms)
                .count();
            let health_pct = if wrecked {
                0
            } else {
                100i64.saturating_sub((hits_taken as i64) * 25).max(15)
            };
            let health_word = if wrecked {
                "wreck"
            } else if health_pct <= 35 {
                "crippled"
            } else if health_pct < 85 {
                "damaged"
            } else {
                "intact"
            };
            // Compute contact's presented aspect relative to line-of-sight from focused unit.
            let los_from_target = ((bearing_deg as f64) + 180.0).rem_euclid(360.0);
            let mut rel_face = (los_from_target - uheading).rem_euclid(360.0);
            if rel_face > 180.0 {
                rel_face -= 360.0;
            }
            let facing_word = if rel_face.abs() <= 45.0 {
                "front"
            } else if rel_face.abs() >= 135.0 {
                "rear"
            } else if rel_face > 0.0 {
                "right"
            } else {
                "left"
            };
            let moving = !wrecked
                && at_next
                    .units
                    .get(i)
                    .copied()
                    .flatten()
                    .is_some_and(|(nx, ny, _)| (nx - ux).abs() > 0.01 || (ny - uy).abs() > 0.01);
            contacts.push(serde_json::json!({
                "id": (i + 1) as i64,
                "designator": u.callsign,
                "class": "tank",
                "relation": relation,
                "friendly": !wrecked && same_side,
                "reads_dead": wrecked,
                "party": if u.blue { "B" } else { "R" },
                "iff": iff,
                "quality": "identified",
                "unit_type": "tacsim.unit.line_tank",
                "bearing_deg": bearing_deg,
                "range_m": range_m.max(1),
                "heading_deg": uheading.round() as i64,
                "facing": facing_word,
                "aspect": facing_word,
                "health": health_word,
                "health_pct": health_pct,
                "moving": moving,
            }));
        }

        let mut notices = Vec::new();
        if let Some(shot) = recent_shot {
            let target_call = self
                .roster
                .get(shot.target)
                .map_or("?", |u| u.callsign.as_str());
            let kind = if shot.hit && self.wrecked_by(shot.target, shot.t_ms) {
                "kill"
            } else if shot.hit {
                "hit"
            } else {
                "miss"
            };
            notices.push(serde_json::json!({
                "kind": kind,
                "designator": target_call,
            }));
        }
        if self
            .shots
            .iter()
            .any(|s| s.target == idx && s.hit && s.t_ms <= t_ms && t_ms - s.t_ms < SHOT_SHOWN_MS)
        {
            notices.push(serde_json::json!({
                "kind": if self.wrecked_by(idx, t_ms) { "section_lost" } else { "struck" },
            }));
        }

        let weapon_ready = recent_shot.is_none();
        let weapon_state = if weapon_ready { "ready" } else { "cycling" };
        Some(serde_json::json!({
            "seated": true,
            "match": self.match_id,
            "t_ms": t_ms,
            "callsign": focus_unit.callsign,
            "team": if focus_unit.blue { "blue" } else { "red" },
            "unit_type": "tacsim.unit.line_tank",
            "x_cm": x_cm,
            "y_cm": y_cm,
            "heading_deg": fheading.round() as i64,
            "heading_mdeg": heading_mdeg,
            "speed_kph": speed_kph,
            "max_speed_kph": 60,
            "sight_m": 600.0,
            "lock": lock_id,
            "lock_designator": lock_designator,
            "wreck": self.wrecked_by(idx, t_ms),
            "power": if self.wrecked_by(idx, t_ms) { "off" } else { "online" },
            "weapons_free": true,
            "weapons": [
                {
                    "id": "cannon",
                    "name": "cannon",
                    "ready": weapon_ready,
                    "ready_in_ms": if weapon_ready { 0 } else { 1500 },
                    "state": weapon_state,
                    "rounds": 40,
                    "rounds_max": 40,
                    "ammo": 40,
                    "max_ammo": 40
                }
            ],
            "contacts": contacts,
            "notices": notices,
        }))
    }

    /// Whether roster unit `unit` was a wreck by arena millisecond `t_ms`.
    #[must_use]
    pub fn wrecked_by(&self, unit: usize, t_ms: i64) -> bool {
        self.destroyed.iter().any(|(t, u)| *u == unit && *t <= t_ms)
    }

    /// **Every unit at arena millisecond `t_ms`** — the web's `frameAt`: on
    /// a keyframe's own time that keyframe; strictly between two, each unit
    /// on the straight line from one to the other and turned along the
    /// shorter arc (a unit in only one of them drawn where that one has it);
    /// before the first and after the last, that keyframe held.
    #[must_use]
    pub fn frame_at(&self, t_ms: i64) -> At {
        let kfs = &self.keyframes;
        let (Some(first), Some(last)) = (kfs.first(), kfs.last()) else {
            return At {
                units: vec![None; self.roster.len()],
                drawn: Drawn::Keyframe(0),
            };
        };
        let held = |i: usize, kf: &Keyframe, held: bool| At {
            units: kf.units.clone(),
            drawn: if held {
                Drawn::Held(i)
            } else {
                Drawn::Keyframe(i)
            },
        };
        if t_ms <= first.t_ms {
            return held(0, first, t_ms < first.t_ms);
        }
        if t_ms >= last.t_ms {
            return held(kfs.len() - 1, last, t_ms > last.t_ms);
        }
        let after = kfs
            .iter()
            .position(|k| k.t_ms >= t_ms)
            .unwrap_or(kfs.len() - 1);
        let (Some(a), Some(b)) = (kfs.get(after.saturating_sub(1)), kfs.get(after)) else {
            return held(0, first, false);
        };
        if b.t_ms == t_ms {
            return held(after, b, false);
        }
        let f = (t_ms - a.t_ms) as f64 / (b.t_ms - a.t_ms).max(1) as f64;
        let units = (0..self.roster.len())
            .map(|i| {
                let from = a.units.get(i).copied().flatten();
                let to = b.units.get(i).copied().flatten();
                match (from, to) {
                    (Some((x0, y0, h0)), Some((x1, y1, h1))) => {
                        Some((x0 + (x1 - x0) * f, y0 + (y1 - y0) * f, turn(h0, h1, f)))
                    }
                    (one, other) => one.or(other),
                }
            })
            .collect();
        At {
            units,
            drawn: Drawn::Between(after - 1, after),
        }
    }

    /// The keyframe at or before `t_ms` (the first when before it).
    #[must_use]
    pub fn keyframe_at(&self, t_ms: i64) -> usize {
        self.keyframes
            .iter()
            .rposition(|k| k.t_ms <= t_ms)
            .unwrap_or(0)
    }
}

/// A heading `a` to `b` by `f` along the shorter arc.
fn turn(a: f64, b: f64, f: f64) -> f64 {
    let delta = ((b - a) % 360.0 + 540.0) % 360.0 - 180.0;
    (a + delta * f).rem_euclid(360.0)
}

/// What [`Replay::frame_at`] drew.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Drawn {
    /// A keyframe's own time.
    Keyframe(usize),
    /// Strictly between two keyframes: the renderer's drawing.
    Between(usize, usize),
    /// Before the first or after the last keyframe: that keyframe held.
    Held(usize),
}

/// Every unit at one arena millisecond.
#[derive(Clone, Debug, PartialEq)]
pub struct At {
    /// One a roster unit.
    pub units: Vec<Option<Slot>>,
    /// What was drawn.
    pub drawn: Drawn,
}

/// `m:ss`, as the panes print a match clock.
#[must_use]
pub fn clock(ms: i64) -> String {
    let s = ms.max(0) / 1_000;
    format!("{}:{:02}", s / 60, s % 60)
}

/// The outcome word as the title prints it.
fn outcome_words(outcome: &str) -> &'static str {
    match outcome {
        "red" => "RED WON",
        "blue" => "BLUE WON",
        "draw" => "DRAW",
        "timeout" => "TIMED OUT",
        "abort" => "ABORTED",
        "void" => "VOID",
        _ => "",
    }
}

// ---- the scene -------------------------------------------------------------

/// The replay's scene for `frame` at arena millisecond `t_ms`, focused on
/// roster unit `focus`, over `ground` when it is held (the field is drawn
/// dark until it is). `cache` keeps the drawn ground between draws. At `look`'s
/// zoom over `1.0x` the field box shows the part of the field around the unit in
/// focus; the whole field always fits, so nothing under `1.0x` is drawn.
fn replay_scene(
    frame: &Frame,
    doc: &Replay,
    ground: Option<&Value>,
    t_ms: i64,
    focus: usize,
    look: &Look,
    cache: &mut Option<(GroundKey, Frame)>,
) -> Scene {
    let (w, h) = (frame.width() as i64, frame.height() as i64);
    let s: i64 = if w.min(h) >= 360 { 2 } else { 1 };
    let strip = 11 * s;
    let timeline = 23 * s;
    let map = ground.map(map_from_feed);
    let cells = match &map {
        Some(m) if m.width() > 0 && m.height() > 0 => (m.width(), m.height()),
        _ => doc.cells,
    };
    let (cw, ch) = (cells.0.max(1) as f64, cells.1.max(1) as f64);
    // The field, fitted whole between the strips, aspect kept.
    let room = (w - 4 * s, h - strip - timeline - 2 * s);
    let px_per_cell = (room.0 as f64 / cw).min(room.1 as f64 / ch).max(0.1);
    let fw = (cw * px_per_cell).floor() as i64;
    let fh = (ch * px_per_cell).floor() as i64;
    let fx = (w - fw) / 2;
    let fy = strip + (room.1 - fh).max(0) / 2;
    let at = doc.frame_at(t_ms);
    let zoom = f64::from(look.zoom_permille.clamp(1_000, 4_000)) / 1_000.0;
    let (ww, wh) = (cw / zoom, ch / zoom);
    let (mx, my) = at
        .units
        .get(focus)
        .copied()
        .flatten()
        .map_or((cw / 2.0, ch / 2.0), |slot| (slot.0 + 0.5, slot.1 + 0.5));
    let west = (mx - ww / 2.0).clamp(0.0, cw - ww);
    let south = (my - wh / 2.0).clamp(0.0, ch - wh);
    let mut scene = Scene::new(Viewport {
        world: (west, south, west + ww, south + wh),
        frame: (fx, fy, fw, fh),
        transform: Transform::Linear,
    });
    scene.push(Item::Panel {
        rect: (0, 0, w, h),
        fill: PANEL,
        border: None,
    });
    scene.push(Item::Panel {
        rect: (fx - 1, fy - 1, fw + 2, fh + 2),
        fill: [10, 12, 16],
        border: Some(FIELD_EDGE),
    });
    if let (Some(map), Some(ground)) = (&map, ground) {
        // The whole field at this zoom, so a moving focus only slides it.
        let (gw, gh) = (
            (fw as f64 * zoom).floor() as i64,
            (fh as f64 * zoom).floor() as i64,
        );
        let px_per_cell = px_per_cell * zoom;
        let key = GroundKey {
            match_id: doc.match_id,
            surface: ground
                .get("surface")
                .and_then(Value::as_str)
                .unwrap_or("")
                .to_string(),
            cells,
            px: (gw, gh),
        };
        if cache.as_ref().is_none_or(|(k, _)| *k != key) {
            let biome = map.biome();
            let terrain = terrain_from_feed(ground);
            let mut image = Frame::new(gw.max(0) as usize, gh.max(0) as usize);
            for py in 0..gh.max(0) {
                let cy = ch as i64 - 1 - (py as f64 / px_per_cell) as i64;
                for px in 0..gw.max(0) {
                    let cx = (px as f64 / px_per_cell) as i64;
                    let base = biome_ground_rgb(biome, map.get(cx, cy));
                    let rgb = match terrain.as_ref() {
                        Some(t) => shade(base, relief(t, cx, cy)),
                        None => base,
                    };
                    image.put(px as usize, py as usize, rgb);
                }
            }
            *cache = Some((key, image));
        }
        if let Some((_, image)) = cache.as_ref() {
            scene.push(Item::Image {
                at: scene.viewport.to_px((0.0, ch)),
                frame: image.clone(),
            });
        }
        for spot in ground
            .get("spots")
            .and_then(Value::as_array)
            .into_iter()
            .flatten()
        {
            let cell = spot.get("cell").and_then(Value::as_array);
            let n = |i: usize| cell.and_then(|c| c.get(i)).and_then(Value::as_f64);
            let (Some(x), Some(y)) = (n(0), n(1)) else {
                continue;
            };
            let letter = spot
                .get("letter")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .to_string();
            scene.push(Item::Marker {
                at: (x + 0.5, y + 0.5),
                half: 4 * s,
                shape: Shape::Ring,
                colour: DIM,
            });
            scene.push(Item::Text {
                at: (x + 0.5, y + 0.5),
                offset: (0, 0),
                anchor: Anchor::Centre,
                text: letter,
                colour: TEXT,
                scale: s as usize,
            });
        }
    }

    // The zone of a hold match: a square, for the arena counts whole cells on both axes.
    if let Some(((x, y), r)) = doc.zone {
        let (west, south) = ((x - r).max(0.0), (y - r).max(0.0));
        let (east, north) = ((x + r + 1.0).min(cw), (y + r + 1.0).min(ch));
        scene.push(Item::Polyline {
            points: vec![
                (west, south),
                (east, south),
                (east, north),
                (west, north),
                (west, south),
            ],
            colour: ZONE,
            dash: None,
        });
    }

    let place = |slot: Slot| (slot.0 + 0.5, slot.1 + 0.5);

    // The trails: every keyframe up to the cursor, then where it is drawn;
    // a wreck's ends where it died.
    scene.layer();
    for (i, unit) in doc.roster.iter().enumerate() {
        let died = doc
            .destroyed
            .iter()
            .filter(|(_, u)| *u == i)
            .map(|(t, _)| *t)
            .min();
        let until = died.map_or(t_ms, |d| d.min(t_ms));
        let mut points: Vec<((f64, f64), u32)> = doc
            .keyframes
            .iter()
            .filter(|k| k.t_ms <= until)
            .filter_map(|k| {
                let slot = k.units.get(i).copied().flatten()?;
                let age = u32::try_from((t_ms - k.t_ms).max(0) / 1_000).unwrap_or(u32::MAX);
                Some((place(slot), age))
            })
            .collect();
        if died.is_none_or(|d| d > t_ms)
            && let Some(slot) = at.units.get(i).copied().flatten()
        {
            points.push((place(slot), 0));
        }
        if points.len() > 1 {
            let (colour, old) = if unit.blue {
                (BLUE_TRAIL, BLUE_OLD)
            } else {
                (RED_TRAIL, RED_OLD)
            };
            scene.push(Item::Trail {
                points,
                colour,
                old,
                old_after: TRAIL_FADES_AFTER_S,
            });
        }
    }

    // The shots of the last moment, shooter to target where each stood then.
    for shot in doc
        .shots
        .iter()
        .filter(|s| s.t_ms <= t_ms && t_ms - s.t_ms < SHOT_SHOWN_MS)
    {
        let then = doc.frame_at(shot.t_ms);
        let (Some(from), Some(to)) = (
            then.units.get(shot.shooter).copied().flatten(),
            then.units.get(shot.target).copied().flatten(),
        ) else {
            continue;
        };
        let (colour, dash) = if shot.hit {
            (HIT, None)
        } else {
            (MISS, Some((3, 3)))
        };
        scene.push(Item::Line {
            a: place(from),
            b: place(to),
            colour,
            dash,
        });
        if shot.hit {
            scene.push(Item::Marker {
                at: place(to),
                half: 3 * s,
                shape: Shape::Ring,
                colour: HIT,
            });
        }
    }

    // The units, then the focus ring, then the callsigns over everything.
    scene.layer();
    for (i, unit) in doc.roster.iter().enumerate() {
        let Some(slot) = at.units.get(i).copied().flatten() else {
            continue;
        };
        if doc.wrecked_by(i, t_ms) {
            scene.push(Item::Marker {
                at: place(slot),
                half: 2 * s,
                shape: Shape::Square,
                colour: WRECK,
            });
            continue;
        }
        let colour = if unit.blue { BLUE_TEAM } else { RED_TEAM };
        scene.push(Item::Ray {
            at: place(slot),
            bearing_deg: slot.2 as f32,
            len_px: 7.0 * s as f32,
            colour,
        });
        scene.push(Item::Marker {
            at: place(slot),
            half: 2 * s,
            shape: Shape::Disc,
            colour,
        });
    }
    if let Some(slot) = at.units.get(focus).copied().flatten() {
        scene.push(Item::Marker {
            at: place(slot),
            half: 6 * s,
            shape: Shape::Ring,
            colour: YOU,
        });
    }
    for (i, unit) in doc.roster.iter().enumerate() {
        let Some(slot) = at.units.get(i).copied().flatten() else {
            continue;
        };
        let wreck = doc.wrecked_by(i, t_ms);
        scene.push(Item::Text {
            at: place(slot),
            offset: (5 * s, -9 * s),
            anchor: Anchor::TopLeft,
            text: unit.callsign.to_ascii_uppercase(),
            colour: if wreck { DIM } else { TEXT },
            scale: s as usize,
        });
    }

    // Zoomed in, what lies outside the window is covered again, and the edge redrawn.
    if zoom > 1.0 {
        let (l, t, r, b) = (fx - 1, fy - 1, fx + fw + 1, fy + fh + 1);
        for (rect, fill) in [
            ((0, 0, w, t), PANEL),
            ((0, b, w, h - b), PANEL),
            ((0, t, l, b - t), PANEL),
            ((r, t, w - r, b - t), PANEL),
            ((l, t, r - l, 1), FIELD_EDGE),
            ((l, b - 1, r - l, 1), FIELD_EDGE),
            ((l, t, 1, b - t), FIELD_EDGE),
            ((r - 1, t, 1, b - t), FIELD_EDGE),
        ] {
            scene.push(Item::Panel {
                rect,
                fill,
                border: None,
            });
        }
    }

    // The title strip.
    let drawn = match at.drawn {
        Drawn::Keyframe(i) => format!("KEYFRAME {}/{}", i + 1, doc.keyframes.len()),
        Drawn::Between(a, b) => format!("DRAWN BETWEEN KEYFRAMES {} AND {}", a + 1, b + 1),
        Drawn::Held(i) => format!("KEYFRAME {}/{} HELD", i + 1, doc.keyframes.len()),
    };
    let outcome = outcome_words(&doc.outcome);
    let title = if outcome.is_empty() {
        format!("REPLAY {}", doc.match_id)
    } else {
        format!("REPLAY {} - {outcome}", doc.match_id)
    };
    let clock_words = format!("{} / {}", clock(t_ms), clock(doc.end_ms));
    let cut = |words: String, room: i64| -> String {
        let fits = usize::try_from((room + s) / (6 * s)).unwrap_or(0);
        words.chars().take(fits).collect()
    };
    let left = cut(title, w / 2 - 4 * s);
    scene.push(Item::Label {
        at: (2 * s, 2 * s),
        text: left,
        colour: TEXT,
        scale: s as usize,
    });
    let rw = clock_words.chars().count() as i64 * 6 * s - s;
    scene.push(Item::Label {
        at: (w - 2 * s - rw, 2 * s),
        text: clock_words,
        colour: TEXT,
        scale: s as usize,
    });

    // The timeline: the whole match, the played part lit, the keyframes as
    // ticks under the track, the shots over it in the shooter's colour, the
    // wrecks as tall ticks in the wreck's, the cursor across it all.
    let ty = h - timeline + 6 * s;
    let (tx0, tx1) = (4 * s, w - 4 * s);
    let span = doc
        .end_ms
        .max(doc.keyframes.last().map_or(0, |k| k.t_ms))
        .max(1);
    let x_of = |t: i64| tx0 + (tx1 - tx0) * t.clamp(0, span) / span;
    let rect = |x: i64, y: i64, rw: i64, rh: i64, colour: Rgb| Item::Panel {
        rect: (x, y, rw, rh),
        fill: colour,
        border: None,
    };
    scene.push(rect(tx0, ty, tx1 - tx0, 2 * s, TRACK));
    scene.push(rect(tx0, ty, x_of(t_ms) - tx0, 2 * s, PLAYED));
    for k in &doc.keyframes {
        scene.push(rect(x_of(k.t_ms), ty + 3 * s, s, 2 * s, DIM));
    }
    for shot in &doc.shots {
        let blue = doc.roster.get(shot.shooter).is_some_and(|u| u.blue);
        let colour = if blue { BLUE_TEAM } else { RED_TEAM };
        scene.push(rect(x_of(shot.t_ms), ty - 3 * s, s, 2 * s, colour));
    }
    for (t, unit) in &doc.destroyed {
        let blue = doc.roster.get(*unit).is_some_and(|u| u.blue);
        let colour = if blue { BLUE_TEAM } else { RED_TEAM };
        scene.push(rect(x_of(*t) - s, ty - 6 * s, 2 * s, 11 * s, colour));
    }
    scene.push(rect(x_of(t_ms) - s / 2, ty - 7 * s, s.max(1), 13 * s, YOU));

    // Under it: what the picture is (a keyframe, or the renderer's drawing
    // between two), and the unit in focus.
    let focus_words = doc
        .roster
        .get(focus)
        .map(|u| format!("FOCUS {}", u.callsign.to_ascii_uppercase()))
        .unwrap_or_default();
    let fw_px = focus_words.chars().count() as i64 * 6 * s - s;
    scene.push(Item::Label {
        at: (tx0, ty + 7 * s),
        text: cut(drawn, w - fw_px - 12 * s),
        colour: if matches!(at.drawn, Drawn::Keyframe(_)) {
            TEXT
        } else {
            DIM
        },
        scale: s as usize,
    });
    scene.push(Item::Label {
        at: (tx1 - fw_px, ty + 7 * s),
        text: focus_words,
        colour: TEXT,
        scale: s as usize,
    });
    scene
}

/// Overlay a compact replay timeline and focus indicator along the bottom edge
/// of a 2.5D or First-Person follow-cam frame.
fn draw_follow_banner(
    frame: &mut Frame,
    doc: &Replay,
    t_ms: i64,
    focus: usize,
    camera: ReplayCamera,
) {
    let (w, h) = (frame.width() as i64, frame.height() as i64);
    let s: i64 = if w.min(h) >= 360 { 2 } else { 1 };
    let bar_h = 16 * s;
    let y0 = (h - bar_h).max(0);
    fill_rect(frame, 0, y0, w, bar_h, PANEL);
    let mode_label = match camera {
        ReplayCamera::Iso25d => "2.5D FOLLOW",
        ReplayCamera::FirstPerson => "1ST-PERSON",
        ReplayCamera::Overview => "OVERVIEW",
    };
    let focus_call = doc
        .roster
        .get(focus)
        .map_or("?", |u| u.callsign.as_str())
        .to_ascii_uppercase();
    let label = format!(
        "REPLAY {} [{}] FOCUS {}  {} / {}",
        doc.match_id,
        mode_label,
        focus_call,
        clock(t_ms),
        clock(doc.end_ms)
    );
    text(frame, 4 * s, y0 + 2 * s, &label, TEXT, s as usize);
    let ty = y0 + 11 * s;
    let (tx0, tx1) = (4 * s, (w - 4 * s).max(4 * s + 1));
    let span = doc
        .end_ms
        .max(doc.keyframes.last().map_or(0, |k| k.t_ms))
        .max(1);
    let x_of = |t: i64| tx0 + (tx1 - tx0) * t.clamp(0, span) / span;
    fill_rect(frame, tx0, ty, tx1 - tx0, 2 * s, TRACK);
    fill_rect(frame, tx0, ty, x_of(t_ms) - tx0, 2 * s, PLAYED);
    for shot in &doc.shots {
        let blue = doc.roster.get(shot.shooter).is_some_and(|u| u.blue);
        let c = if blue { BLUE_TEAM } else { RED_TEAM };
        fill_rect(frame, x_of(shot.t_ms), ty - 2 * s, s, 2 * s, c);
    }
    for (t, unit) in &doc.destroyed {
        let blue = doc.roster.get(*unit).is_some_and(|u| u.blue);
        let c = if blue { BLUE_TEAM } else { RED_TEAM };
        fill_rect(
            frame,
            x_of(*t) - s / 2,
            ty - 4 * s,
            (2 * s).max(1),
            6 * s,
            c,
        );
    }
    fill_rect(frame, x_of(t_ms) - s / 2, ty - 3 * s, s.max(1), 6 * s, YOU);
}

#[cfg(test)]
mod tests {
    use std::collections::HashMap;

    use super::*;
    use crate::overlay::ground_rgb;

    fn fixture(name: &str) -> Value {
        let text = match name {
            "replay" => include_str!("../../../web/src/lib/fixtures/replay/replay.json"),
            _ => include_str!("../../../web/src/lib/fixtures/cockpit/arena_map.json"),
        };
        let mut v: Value = serde_json::from_str(text).expect("fixture");
        if name == "replay" {
            // The query's answer carries the document under its own shape.
            v["schema"] = serde_json::json!({"id": REPLAY_FEED, "version": 1, "shape": "replay"});
        }
        v
    }

    fn feeds(t_ms: Option<i64>, ground: bool) -> HashMap<String, Value> {
        let mut f: HashMap<String, Value> = HashMap::new();
        f.insert(REPLAY_FEED.into(), fixture("replay"));
        if ground {
            f.insert(ARENA_MAP_FEED.into(), fixture("map"));
        }
        if let Some(t) = t_ms {
            f.insert(
                REPLAY_CURSOR_FEED.into(),
                serde_json::json!({"match": 7, "t_ms": t, "focus": 0}),
            );
        }
        f
    }

    fn draw(f: &HashMap<String, Value>, w: usize, h: usize) -> Frame {
        let mut frame = Frame::new(w, h);
        assert!(ReplayPicture::new().draw(&mut frame, f, &Look::default()));
        frame
    }

    /// B-146: zoom draws the part of the field around the unit in focus and leaves the title
    /// and the timeline alone; `1.0x` and under is the whole field, pixel for pixel.
    #[test]
    fn b146_the_overview_zooms_on_the_unit_in_focus() {
        let f = feeds(Some(5_000), true);
        let at = |zoom_permille: u16| {
            let mut frame = Frame::new(400, 300);
            let look = Look {
                zoom_permille,
                ..Look::default()
            };
            assert!(ReplayPicture::new().draw(&mut frame, &f, &look));
            frame
        };
        let whole = draw(&f, 400, 300);
        assert!(at(1_000) == whole && at(500) == whole);
        let near = at(2_000);
        let rows = |frame: &Frame, ys: std::ops::Range<usize>| -> Vec<Rgb> {
            ys.flat_map(|y| (0..400).map(move |x| (x, y)))
                .map(|(x, y)| frame.get(x, y))
                .collect()
        };
        assert!(rows(&near, 0..11) == rows(&whole, 0..11), "the title strip");
        assert!(
            rows(&near, 277..300) == rows(&whole, 277..300),
            "the timeline"
        );
        assert!(rows(&near, 11..277) != rows(&whole, 11..277), "the field");
    }

    /// The fixture's document reads whole: four units, three keyframes, two
    /// shots, a wreck.
    #[test]
    fn the_document_reads() {
        let doc = Replay::of(&fixture("replay")).unwrap();
        assert_eq!(doc.match_id, 7);
        assert_eq!(doc.cells, (96, 64));
        assert_eq!(doc.roster.len(), 4);
        assert!(doc.roster[2].blue && !doc.roster[0].blue);
        assert_eq!(doc.keyframes.len(), 3);
        assert_eq!(doc.shots.len(), 2);
        assert!(doc.shots[0].hit && !doc.shots[1].hit);
        assert_eq!(doc.destroyed, vec![(7_000, 3)]);
        assert!(doc.wrecked_by(3, 7_000) && !doc.wrecked_by(3, 6_999));
        assert_eq!(doc.end_ms, 10_000);
        assert!(Replay::of(&serde_json::json!({"available": false})).is_none());
    }

    /// The web's `frameAt`: a keyframe on its time, a straight line and the
    /// shorter arc between, held outside.
    #[test]
    fn frame_at_interpolates_between_keyframes_and_holds_outside() {
        let doc = Replay::of(&fixture("replay")).unwrap();
        let k = doc.frame_at(5_000);
        assert_eq!(k.drawn, Drawn::Keyframe(1));
        assert_eq!(k.units[0], Some((6.0, 4.0, 90.0)));
        let mid = doc.frame_at(2_500);
        assert_eq!(mid.drawn, Drawn::Between(0, 1));
        assert_eq!(mid.units[0], Some((5.0, 4.0, 90.0)));
        // RB turns 90 → 0 the short way, through 45.
        assert_eq!(mid.units[1], Some((2.0, 8.0, 45.0)));
        assert_eq!(doc.frame_at(-1).drawn, Drawn::Held(0));
        assert_eq!(doc.frame_at(10_000).drawn, Drawn::Keyframe(2));
        assert_eq!(doc.keyframe_at(7_400), 1);
        assert_eq!(doc.keyframe_at(-5), 0);
        assert!((turn(350.0, 10.0, 0.5) - 0.0).abs() < 1e-9);
    }

    /// The picture: the ground drawn under the units, each team in its
    /// colour, a moving cursor moving the picture.
    #[test]
    fn the_picture_draws_the_field_the_units_and_the_timeline() {
        let f = draw(&feeds(Some(6_100), true), 640, 400);
        let colours: Vec<Rgb> = (0..400)
            .flat_map(|y| (0..640).map(move |x| (x, y)))
            .map(|(x, y)| f.get(x, y))
            .collect();
        for want in [
            RED_TEAM,
            BLUE_TEAM,
            HIT,
            YOU,
            ground_rgb(crate::raycast::Ground::Grass),
        ] {
            assert!(colours.contains(&want), "{want:?} drawn");
        }
        assert!(f.count_colours(256) <= 64, "a small palette");
        let later = draw(&feeds(Some(9_000), true), 640, 400);
        assert_ne!(f.hash(), later.hash(), "the cursor moves the picture");
        let same = draw(&feeds(Some(6_100), true), 640, 400);
        assert_eq!(f.hash(), same.hash(), "and the same cursor draws the same");
    }

    /// The killing shot's line is drawn only for a moment; the wreck is grey
    /// after it.
    #[test]
    fn shots_fade_and_wrecks_turn_grey() {
        let has =
            |f: &Frame, c: Rgb| (0..f.height()).any(|y| (0..f.width()).any(|x| f.get(x, y) == c));
        assert!(has(&draw(&feeds(Some(6_000), true), 640, 400), HIT));
        assert!(!has(
            &draw(&feeds(Some(6_000 + SHOT_SHOWN_MS), true), 640, 400),
            HIT
        ));
        assert!(has(&draw(&feeds(Some(7_500), true), 640, 400), WRECK));
    }

    /// No document is a card; no ground draws the field dark; no cursor
    /// stands at the first keyframe.
    #[test]
    fn missing_feeds_are_drawn_not_refused() {
        let mut frame = Frame::new(320, 220);
        let empty: HashMap<String, Value> = HashMap::new();
        assert!(ReplayPicture::new().draw(&mut frame, &empty, &Look::default()));
        let dark = draw(&feeds(None, false), 320, 220);
        let first = draw(&feeds(Some(0), false), 320, 220);
        assert_eq!(dark.hash(), first.hash());
        // A ground of another match is not this one's.
        let mut other = feeds(Some(0), true);
        other.get_mut(ARENA_MAP_FEED).unwrap()["match"] = 8.into();
        assert_eq!(draw(&other, 320, 220).hash(), first.hash());
    }

    /// The ground is drawn once a size and re-used.
    #[test]
    fn the_ground_is_cached_by_size() {
        let f = feeds(Some(0), true);
        let mut picture = ReplayPicture::new();
        let mut frame = Frame::new(640, 400);
        picture.draw(&mut frame, &f, &Look::default());
        let key = picture.ground.as_ref().map(|(k, _)| k.clone()).unwrap();
        picture.draw(&mut frame, &f, &Look::default());
        assert_eq!(
            picture.ground.as_ref().map(|(k, _)| k.clone()),
            Some(key.clone())
        );
        let mut small = Frame::new(320, 220);
        picture.draw(&mut small, &f, &Look::default());
        assert_ne!(picture.ground.as_ref().map(|(k, _)| k.clone()), Some(key));
    }

    #[test]
    fn replay_three_views_and_live_observer_render() {
        let mut f = feeds(Some(6_100), true);
        let overview = draw(&f, 640, 400);

        f.insert(
            REPLAY_CURSOR_FEED.into(),
            serde_json::json!({"match": 7, "t_ms": 6_100, "focus": 0, "view": "iso25d"}),
        );
        let iso = draw(&f, 640, 400);
        assert_ne!(
            overview.hash(),
            iso.hash(),
            "2.5D follow-cam differs from overview"
        );

        f.insert(
            REPLAY_CURSOR_FEED.into(),
            serde_json::json!({"match": 7, "t_ms": 6_100, "focus": 0, "view": "first_person"}),
        );
        let fp = draw(&f, 640, 400);
        assert_ne!(
            overview.hash(),
            fp.hash(),
            "1st-person ride-along differs from overview"
        );
        assert_ne!(iso.hash(), fp.hash(), "1st-person differs from 2.5D");

        // Live observer feed renders across all three views.
        let mut live_feeds: HashMap<String, Value> = HashMap::new();
        live_feeds.insert(
            OBSERVER_FEED.into(),
            serde_json::json!({
                "watching": true,
                "match": 7,
                "now_ms": 90_000,
                "width": 96,
                "height": 64,
                "units": [
                    ["RA", "R", 6, 4, 90, 301, "pm"],
                    ["BA", "B", 20, 14, 270, 302, "ph"],
                ],
            }),
        );
        live_feeds.insert(ARENA_MAP_FEED.into(), fixture("map"));
        live_feeds.insert(
            REPLAY_CURSOR_FEED.into(),
            serde_json::json!({"match": 7, "t_ms": 90_000, "focus": 0, "view": "iso25d"}),
        );
        let live_frame = draw(&live_feeds, 320, 220);
        assert!(live_frame.count_colours(256) > 8);
    }

    /// 53a B-468: a running hold match shows its zone to the staff who watch it, and a match
    /// without one shows none.
    #[test]
    fn b468_a_live_hold_match_shows_its_zone() {
        let zone_pixels = |objective: Value| {
            let mut feeds: HashMap<String, Value> = HashMap::new();
            feeds.insert(
                OBSERVER_FEED.into(),
                serde_json::json!({
                    "match": 7, "now_ms": 90_000, "width": 96, "height": 64,
                    "objective": objective,
                    "units": [["RA", "R", 6, 4, 90, 301, "pm"]],
                }),
            );
            feeds.insert(ARENA_MAP_FEED.into(), fixture("map"));
            let frame = draw(&feeds, 640, 400);
            (0..400)
                .flat_map(|y| (0..640).map(move |x| (x, y)))
                .filter(|&(x, y)| frame.get(x, y) == ZONE)
                .count()
        };
        assert_eq!(zone_pixels(Value::Null), 0);
        let zone = serde_json::json!({ "cell": [40, 30], "letter": "B", "radius_cells": 6 });
        assert!(zone_pixels(zone) > 200, "the four sides of the square");
    }

    #[cfg(feature = "encode")]
    #[test]
    fn retained_kitty_replay_scales_to_1280_across_all_three_cameras() {
        use crate::caps::CellSize;
        let mut f = feeds(Some(6_100), true);
        let mut pic = ReplayPicture::new();
        let area = (1, 1, 128, 36);
        let cell = Some(CellSize {
            width: 10,
            height: 20,
        });

        // 1. Overview at 1280x.
        let (vp_ov, bytes_ov1) = pic
            .draw_kitty(&f, &Look::default(), area, cell, false)
            .expect("overview rendered");
        assert_eq!(vp_ov.width_px, 1280);
        let s_ov1 = String::from_utf8_lossy(&bytes_ov1);
        assert!(s_ov1.contains("i=171"), "uploads overview image id=171");
        assert!(s_ov1.contains("p=71"), "places overview placement p=71");
        let (_, bytes_ov2) = pic
            .draw_kitty(&f, &Look::default(), area, cell, false)
            .expect("overview cached");
        assert!(bytes_ov2.is_empty(), "idle overview tick emits 0 bytes");

        // 2. Switch to Iso25d follow-cam -> cleans up previous camera, renders 2.5D + banner overlay (i=170).
        f.insert(
            REPLAY_CURSOR_FEED.into(),
            serde_json::json!({"match": 7, "t_ms": 6_100, "focus": 0, "view": "iso25d"}),
        );
        let (vp_iso, bytes_iso) = pic
            .draw_kitty(&f, &Look::default(), area, cell, false)
            .expect("iso25d rendered");
        assert_eq!(vp_iso.width_px, 1280);
        let s_iso = String::from_utf8_lossy(&bytes_iso);
        assert!(
            s_iso.contains("a=d,d=I,i=171"),
            "cleans up overview image on camera switch"
        );
        assert!(
            s_iso.contains("i=170"),
            "uploads replay banner overlay i=170"
        );
        assert!(s_iso.contains("p=70"), "places replay banner overlay p=70");

        // 3. Switch to FirstPerson ride-along -> cleans up 2.5D, renders FP retained Kitty + banner overlay.
        f.insert(
            REPLAY_CURSOR_FEED.into(),
            serde_json::json!({"match": 7, "t_ms": 6_100, "focus": 0, "view": "first_person"}),
        );
        let (vp_fp, bytes_fp) = pic
            .draw_kitty(&f, &Look::default(), area, cell, false)
            .expect("first_person rendered");
        assert_eq!(vp_fp.width_px, 1280);
        let s_fp = String::from_utf8_lossy(&bytes_fp);
        assert!(s_fp.contains("i=140"), "uploads FP world layer i=140");
        assert!(s_fp.contains("p=70"), "places replay banner overlay p=70");

        // 4. Unknown cell geometry -> 640x fallback.
        let (vp_fb, _) = pic
            .draw_kitty(&f, &Look::default(), area, None, false)
            .expect("fallback rendered");
        assert_eq!(vp_fb.width_px, 640);
    }
}
