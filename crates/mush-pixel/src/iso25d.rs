//! **The fixed-angle 2.5D tactical view and retained Kitty compositor**.
//!
//! Cycling the camera (`v` in the pixel cockpit) steps across three views:
//! first-person (`cockpit`), overhead (`overhead`), and this oblique 2.5D view
//! (`iso25d`).
//!
//! In SSH terminals with Kitty graphics, the 2.5D view drives the Kitty
//! protocol as a **retained hardware sprite and layer compositor**:
//!
//! - **Upload once (`a=t,i=<id>,q=1`)**: unit sprite sheets (8 facings × 6
//!   poses: still, four moving frames, wreck) from each look's `iso` chain
//!   (doc 22 D-22-10: `96, 80, 64, 56, 48, 40, 32, 24` px, baked at this
//!   view's 28°, or the look's text sheet nearest-sampled until it is baked)
//!   are uploaded lazily once per `(look, PaintKey, size)`. A unit draws from
//!   the size nearest above its projected height — its look's height through
//!   the projection and the zoom, the row a depth cue on it — so a drone and
//!   a heavy on one row stand in the ratio of their heights, and 0.5× zoom
//!   halves a unit as it halves the ground wherever the chain has the room
//!   (to its step; the unit scale's note says where it has not). Any number of units sharing a
//!   sheet are placed simultaneously under distinct `placement_id`s (`p=100`,
//!   `p=101`, …).
//! - **Place and move (`a=p,i=<id>,p=<pid>,x=…,y=…,w=…,h=…,X=0,Y=0,z=…,C=1,q=1`)**:
//!   each tick updates every visible unit's position, facing, animation frame,
//!   and depth `z` in a single short escape sequence using padded source-rect
//!   selection (`x,y,w,h`).
//! - **Pure-translation terrain scrolling (`z = -100`) and `a=f` patching**:
//!   because the 2.5D camera is a fixed oblique angle, camera motion over the
//!   voxel terrain is pure 2D translation. An oversized `2.5×` terrain canvas
//!   is baked and uploaded once, then scrolled each tick by moving the
//!   placement's source rectangle `x=<cam_x>,y=<cam_y>,w=<vp_w>,h=<vp_h>`.
//!   When the camera approaches the `16 px` canvas edge margin, a new canvas is
//!   centered on the mech under the alternate terrain image ID and the old one
//!   is deleted. Local terrain modifications patch the stored image in place via
//!   `a=f` ([`kitty::patch_frame_bytes`]).
//!
//! In the web client (`mush-pixel-wasm` / `<canvas>`) and Sixel fallback,
//! [`Iso25DPicture::render_frame`] composites the same `2.5×` cached terrain
//! canvas, the units from their looks' `iso` chains, ground shadows, silhouette rims,
//! per-pixel tree and building occlusion (`occluder_base_y`), hull/look heading
//! vectors, and target-lock brackets directly into an RGB [`Frame`].

use std::collections::BTreeMap;
#[cfg(feature = "encode")]
use std::collections::BTreeSet;

use serde_json::Value;

use crate::bake::{self, material_from_code};
#[cfg(feature = "encode")]
use crate::caps::CellSize;
use crate::cockpit::{
    ARENA_MAP_FEED, COCKPIT_FEED, MapStamp, contact_health, contact_kind, contact_party,
    map_from_feed, map_stamp, terrain_from_feed,
};
use crate::frame::{Frame, Rgb};
use crate::heightfield::Terrain;
#[cfg(feature = "encode")]
use crate::kitty::{self, Placement};
use crate::look::{Facing, Material};
use crate::marks::ContactMarks;
use crate::math::Det as _;
use crate::overlay::{
    self, BORDER, FRIEND, GONE, HEALTH_PIPS, HOSTILE, Health, LOCK, PANEL, TEXT, ground_rgb,
};
use crate::picture::{BUCKET_A_INTERVAL, Feeds, Look, Picture};
#[cfg(feature = "encode")]
use crate::png;
use crate::raycast::{Base, Biome, Ground, Map, SpriteKind};

/// A unit's pixels a metre over the ground's vertical scale (the
/// projection's `z`): units stand larger than the ground they stand on, as on
/// any tactical map, by one factor for every unit, so their heights keep
/// their ratio. At `1.0×` on a 640 px viewport a unit is drawn nine pixels a
/// metre, about the size the 2.5D drew units before U.6. The chain spans 4:1
/// (96 to 24 px) and the baked frames 8:1 (the drone's 2.2 m to the walker's
/// 17.8 m, its arms' turning circle), so no one scale keeps every unit inside
/// the chain at every zoom: at this one the drone draws on the 24 px floor
/// within a chain step of its ratio to the heavy, the tank, heavy and scout
/// halve at 0.5×, and the walker stands on the 96 px ceiling at 1× and steps
/// down to 80 at 0.5×.
const UNIT_SCALE: f32 = 7.2;

/// The depth cue on a unit's size: a unit on the viewport's top row stands at
/// this fraction of one on the bottom row.
const FAR_ROW_CUE: f32 = 0.85;

/// Default cell pixel width when neither SSH `pty-req` nor `CSI 16 t` has
/// reported the terminal's cell size yet.
#[cfg(feature = "encode")]
const DEFAULT_CELL_W: u16 = 8;
/// Default cell pixel height when neither SSH `pty-req` nor `CSI 16 t` has
/// reported the terminal's cell size yet.
#[cfg(feature = "encode")]
const DEFAULT_CELL_H: u16 = 16;

/// Maximum viewport width in pixels at full resolution.
pub const MAX_WIDTH_PX: usize = 1280;
/// Maximum viewport height in pixels at full resolution.
pub const MAX_HEIGHT_PX: usize = 720;
/// Minimum viewport width in pixels.
pub const MIN_WIDTH_PX: usize = 320;
/// Minimum viewport height in pixels.
pub const MIN_HEIGHT_PX: usize = 180;

/// Horizontal transparent padding (in pixels) around each cell in an uploaded
/// sprite sheet so sub-cell horizontal positioning can shift `src_x` without
/// using Kitty's `X=` (which `wezterm-term` applies as per-cell padding).
#[cfg(feature = "encode")]
const SHEET_PAD_X: usize = 16;
/// Vertical transparent padding (in pixels) around each cell in an uploaded
/// sprite sheet so sub-cell vertical positioning can shift `src_y` without
/// using Kitty's `Y=` (which `wezterm-term` applies as per-cell padding).
#[cfg(feature = "encode")]
const SHEET_PAD_Y: usize = 24;

// ---- Stable Kitty Image & Placement IDs ------------------------------------

/// Ping-pong image IDs for the oversized `2.5×` 2.5D terrain ground canvas.
#[cfg(feature = "encode")]
const IMAGE_ID_TERRAIN_A: u32 = 100;
#[cfg(feature = "encode")]
const IMAGE_ID_TERRAIN_B: u32 = 101;
/// Image ID for the compact center tactical HUD vector overlay (`z = -1`).
#[cfg(feature = "encode")]
const IMAGE_ID_HUD: u32 = 130;
/// Image ID for the target-lock bracket overlay (`z = -1`).
#[cfg(feature = "encode")]
const IMAGE_ID_LOCK: u32 = 131;
/// Image ID for transient combat FX (weapon tracers, muzzle flash, impact burst, `z = -1`).
#[cfg(feature = "encode")]
const IMAGE_ID_FX: u32 = 132;
/// Base image ID (`200..`) for lazily uploaded `(look, PaintKey, size)`
/// sprite sheets (one image per `(look, paint, size)` shared by all units via
/// distinct `placement_id`s).
#[cfg(feature = "encode")]
const IMAGE_ID_SHEET_BASE: u32 = 200;

/// Placement ID (`p=1`) for the terrain ground canvas.
#[cfg(feature = "encode")]
const PLACEMENT_TERRAIN: u32 = 1;
/// Placement ID (`p=30`) for the center tactical HUD vector overlay.
#[cfg(feature = "encode")]
const PLACEMENT_HUD: u32 = 30;
/// Placement ID (`p=31`) for the target-lock corner bracket overlay.
#[cfg(feature = "encode")]
const PLACEMENT_LOCK: u32 = 31;
/// Placement ID (`p=32`) for transient combat FX overlay.
#[cfg(feature = "encode")]
const PLACEMENT_FX: u32 = 32;
/// Base unit placement ID (`p=100` = player's own unit, `p=101..` = contacts
/// keyed by contact `"id"`).
const PLACEMENT_UNIT_BASE: u32 = 100;

/// Z-index of the ground terrain placement (below all units and text).
#[cfg(feature = "encode")]
const Z_TERRAIN: i32 = -100;
/// Base Z-index for wrecks (above ground, below all live units).
#[cfg(feature = "encode")]
const Z_WRECK_BASE: i32 = -80;
/// Base Z-index for live units (`-50..-2`).
#[cfg(feature = "encode")]
const Z_DEPTH_BASE: i32 = -50;
/// Z-index for the tactical HUD overlay (above units, below terminal text).
#[cfg(feature = "encode")]
const Z_HUD: i32 = -1;

/// Off-map void colour.
const OFF_MAP_RGB: Rgb = [10, 12, 16];

/// The look (its index, [`crate::look::by_index`]) a 2.5D unit is
/// drawn with: its classified `unit_type`'s, else the `unknown` look's (an
/// unclassified contact, or a type with no look).
fn look_index(unit_type: Option<&str>) -> usize {
    unit_type
        .and_then(crate::look::index_for_unit)
        .or_else(|| crate::look::index_for_unit(crate::look::UNKNOWN))
        .unwrap_or(0)
}

/// Key uniquely identifying one uploaded sprite sheet in terminal storage.
/// All units sharing `(art, paint, size)` reference this single image via
/// distinct `placement_id`s (`p=100`, `p=101`, …). Keyed by the art, not the
/// look (doc 31 D-31-1): the looks on one model upload one sheet.
#[cfg(feature = "encode")]
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Hash)]
struct SheetKey {
    /// What the unit is drawn from: a model's bake or a look's sheet.
    art: bake::Art,
    paint: PaintKey,
    /// The index of the size in the look's `iso` chain.
    size: u8,
}

#[cfg(feature = "encode")]
#[derive(Clone, Copy, Debug, PartialEq, Eq, PartialOrd, Ord, Hash)]
enum PaintKey {
    Hostile = 0,
    Friend = 1,
    Unknown = 2,
    Wreck = 3,
}

#[cfg(feature = "encode")]
impl PaintKey {
    fn from_kind(k: SpriteKind) -> Self {
        match k {
            SpriteKind::Hostile => Self::Hostile,
            SpriteKind::Friend => Self::Friend,
            SpriteKind::Unknown => Self::Unknown,
            SpriteKind::Wreck => Self::Wreck,
        }
    }

    fn to_kind(self) -> SpriteKind {
        match self {
            Self::Hostile => SpriteKind::Hostile,
            Self::Friend => SpriteKind::Friend,
            Self::Unknown => SpriteKind::Unknown,
            Self::Wreck => SpriteKind::Wreck,
        }
    }
}

#[cfg(feature = "encode")]
impl SheetKey {
    /// Deterministic Kitty image ID (`>= 200`) for this `(art, paint, size)`:
    /// a model's slot below 128, a look's sheet 128 up.
    fn image_id(self) -> u32 {
        let l = match self.art {
            bake::Art::Model(slot) => u32::try_from(slot.min(127)).unwrap_or(127),
            bake::Art::Sheet(look) => 128 + u32::try_from(look.min(127)).unwrap_or(127),
        };
        let p = self.paint as u32;
        let size = u32::from(self.size);
        IMAGE_ID_SHEET_BASE + (l * 32) + (p * 8) + size
    }
}

/// A contact's team tones: dark, mid, light — unfogged RGB matching
/// raycast::Paint's sprite palette.
pub(crate) fn team_rgb(kind: SpriteKind) -> (Rgb, Rgb, Rgb) {
    match kind {
        SpriteKind::Hostile => ([120, 36, 32], [178, 54, 48], [214, 98, 84]),
        SpriteKind::Friend => ([40, 78, 140], [64, 124, 204], [118, 166, 228]),
        SpriteKind::Unknown => ([92, 92, 88], [132, 132, 126], [174, 174, 166]),
        SpriteKind::Wreck => ([44, 36, 30], [74, 58, 46], [104, 84, 68]),
    }
}

/// A material at a shade (format 5) in a contact's colours: the retained
/// pictures draw the shade plane's full ramp ([`bake::shaded_rgb`]).
pub(crate) fn material_rgb_shaded(mat: Material, kind: SpriteKind, shade: u8) -> Rgb {
    bake::shaded_rgb(mat, team_rgb(kind), shade)
}

/// The size of shipped look `look`'s `iso` chain at index `size`.
fn iso_size(look: usize, size: u8) -> Option<&'static bake::SizedFrames> {
    bake::iso_chain(look).and_then(|(chain, _)| chain.sizes.get(usize::from(size)))
}

/// Render an RGBA sprite sheet for `(art, paint, size)` with a shared
/// `(SHEET_PAD_X, SHEET_PAD_Y)` transparent margin around each of the `6 × 8`
/// frames, a soft ground shadow under the anchor, and a 1-px dark silhouette rim.
///
/// The transparent margin around every frame allows sub-cell smooth positioning
/// by shifting the placement's source rectangle `(src_x, src_y)` while keeping
/// Kitty's `X=0, Y=0` and `c=cols, r=rows` (avoiding `wezterm-term`'s per-cell
/// `X/Y` padding bug).
#[cfg(feature = "encode")]
fn render_sheet_rgba(key: SheetKey) -> (usize, usize, Vec<u8>) {
    let Some(sized) =
        bake::art_chain(key.art).and_then(|(chain, _)| chain.sizes.get(usize::from(key.size)))
    else {
        return (1, 1, vec![0, 0, 0, 0]);
    };
    let n = usize::from(sized.size);
    let stride_x = n + SHEET_PAD_X;
    let stride_y = n + SHEET_PAD_Y;
    let sheet_w = 6 * stride_x + SHEET_PAD_X;
    let sheet_h = 8 * stride_y + SHEET_PAD_Y;
    let mut rgba = vec![0u8; sheet_w * sheet_h * 4];
    let kind = key.paint.to_kind();

    let rx = (n as i32 * 3 / 10).max(4);
    let ry = (n as i32 / 8).max(2);

    for (fi, &facing) in Facing::ALL.iter().enumerate() {
        let dst_y0 = SHEET_PAD_Y + fi * stride_y;
        for pi in 0..bake::POSES.len() {
            let dst_x0 = SHEET_PAD_X + pi * stride_x;
            let col_kind = if pi == bake::POSE_WRECK {
                SpriteKind::Wreck
            } else {
                kind
            };
            let Some(f) = sized.frame(facing, pi) else {
                continue;
            };

            // 1. Soft dark ground shadow ellipse around each cell's anchor.
            let cx = i32::from(f.anchor.0);
            let cy = i32::from(f.anchor.1);
            for dy in -ry..=ry {
                let ly = cy + dy;
                if ly < 0 || ly >= n as i32 {
                    continue;
                }
                for dx in -rx..=rx {
                    let lx = cx + dx;
                    if lx < 0 || lx >= n as i32 {
                        continue;
                    }
                    let d = (dx * dx * 100) / (rx * rx) + (dy * dy * 100) / (ry * ry);
                    if d <= 100 {
                        let off = ((dst_y0 + ly as usize) * sheet_w + (dst_x0 + lx as usize)) * 4;
                        if let Some(dst) = rgba.get_mut(off..off + 4) {
                            dst.copy_from_slice(&[10, 12, 14, 150]);
                        }
                    }
                }
            }

            // 2. Opaque sprite pixels + 1px dark silhouette rim on immediate neighbors.
            for lr in 0..n {
                let dst_r = dst_y0 + lr;
                for lc in 0..n {
                    let dst_c = dst_x0 + lc;
                    let code = f.code(lc as i64, lr as i64);
                    if let Some(mat) = material_from_code(code) {
                        let [rr, gg, bb] =
                            material_rgb_shaded(mat, col_kind, f.shade(lc as i64, lr as i64));
                        let off = (dst_r * sheet_w + dst_c) * 4;
                        if let Some(dst) = rgba.get_mut(off..off + 4) {
                            dst.copy_from_slice(&[rr, gg, bb, 255]);
                        }
                    } else {
                        let adj = [(-1i64, 0i64), (1, 0), (0, -1), (0, 1)]
                            .iter()
                            .any(|&(dr, dc)| f.code(lc as i64 + dc, lr as i64 + dr) != 0);
                        if adj {
                            let off = (dst_r * sheet_w + dst_c) * 4;
                            if let Some(dst) = rgba.get_mut(off..off + 4) {
                                dst.copy_from_slice(&[12, 14, 18, 220]);
                            }
                        }
                    }
                }
            }
        }
    }

    (sheet_w, sheet_h, rgba)
}

// ---- Dynamic Viewport Sizing (up to 1280px wide) ---------------------------

/// Pixel and cell geometry for the 2.5D viewport inside `picture_area`.
#[cfg(feature = "encode")]
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct Viewport25D {
    /// Viewport width in render pixels (`<= 1280`, exact multiple of `cols` and even).
    pub width_px: usize,
    /// Viewport height in render pixels (`<= 720`, exact multiple of `rows` and even).
    pub height_px: usize,
    /// Viewport width in terminal columns (fills the aspect-preserving box in `picture_area`).
    pub cols: u16,
    /// Viewport height in terminal rows (fills the aspect-preserving box in `picture_area`).
    pub rows: u16,
    /// 0-based column offset from the left of `picture_area`.
    pub col_offset: u16,
    /// 0-based row offset from the top of `picture_area`.
    pub row_offset: u16,
    /// Render pixels per terminal column (`width_px == cols * cell_w`).
    pub cell_w: u16,
    /// Render pixels per terminal row (`height_px == rows * cell_h`).
    pub cell_h: u16,
}

/// Compute the 2.5D viewport dimensions so the cell box `(cols, rows)` fills
/// the player's aspect-preserving `picture_area` (matching `FirstPerson` and
/// `Overhead` even on high-DPI displays), while scaling internal render pixels
/// per cell `(cell_w, cell_h)` cleanly up to `1280×720` (`640×360` when
/// `step_down` is true).
#[cfg(feature = "encode")]
#[must_use]
pub fn viewport_25d(
    area_cols: u16,
    area_rows: u16,
    cell: Option<CellSize>,
    step_down: bool,
) -> Viewport25D {
    let phys_cw = usize::from(cell.map_or(DEFAULT_CELL_W, |c| {
        c.width.clamp(CellSize::MIN_WIDTH, CellSize::MAX_WIDTH)
    }));
    let phys_ch = usize::from(cell.map_or(DEFAULT_CELL_H, |c| {
        c.height.clamp(CellSize::MIN_HEIGHT, CellSize::MAX_HEIGHT)
    }));
    // Hard cap <= 1920x1080 (normal cap 1280x720, step-down 640x360) so
    // unclamped terminal dimensions can never OOM Frame::new.
    let max_w = if step_down {
        640
    } else {
        MAX_WIDTH_PX.min(1920)
    };
    let max_h = if step_down {
        360
    } else {
        MAX_HEIGHT_PX.min(1080)
    };
    // Never allow `box_cols > max_w / 2` or `box_rows > max_h / 2` (or above the
    // 512x256 cell ceiling) so the minimum 2 px/cell render resolution can never
    // multiply past `max_w`/`max_h`.
    let max_box_cols = ((max_w / 2) & !1).min(512);
    let max_box_rows = ((max_h / 2) & !1).min(256);

    let avail_cols = usize::from(area_cols.clamp(2, 512));
    let avail_rows = usize::from(area_rows.clamp(2, 256));
    let avail_w = avail_cols.saturating_mul(phys_cw);
    let avail_h = avail_rows.saturating_mul(phys_ch);

    // Match the 4:1 .. 4:3 aspect-preserving cell box inside `picture_area`
    // so the 2.5D view fills the full terminal viewport box on any DPI.
    let (raw_cols, raw_rows) = if avail_h.saturating_mul(4) < avail_w {
        (
            (avail_h.saturating_mul(4) / phys_cw.max(1)).clamp(2, avail_cols),
            avail_rows,
        )
    } else if avail_h.saturating_mul(4) > avail_w.saturating_mul(3) {
        (
            avail_cols,
            (avail_w.saturating_mul(3) / 4 / phys_ch.max(1)).clamp(2, avail_rows),
        )
    } else {
        (avail_cols, avail_rows)
    };
    let (fit_cols, fit_rows) = {
        let mut c = raw_cols;
        let mut r = raw_rows;
        if c > max_box_cols {
            r = (r * max_box_cols / c.max(1)).clamp(2, max_box_rows);
            c = max_box_cols;
        }
        if r > max_box_rows {
            c = (c * max_box_rows / r.max(1)).clamp(2, max_box_cols);
            r = max_box_rows;
        }
        (c.min(max_box_cols), r.min(max_box_rows))
    };
    let box_cols = (fit_cols & !1).clamp(2, max_box_cols);
    let box_rows = (fit_rows & !1).clamp(2, max_box_rows);

    let max_cw = (max_w / box_cols).clamp(2, SHEET_PAD_X);
    let max_ch = (max_h / box_rows).clamp(2, SHEET_PAD_Y);

    let mut cw_px = phys_cw.clamp(2, max_cw);
    let mut ch_px =
        ((cw_px.saturating_mul(phys_ch) + phys_cw / 2) / phys_cw.max(1)).clamp(2, SHEET_PAD_Y);

    if ch_px > max_ch {
        ch_px = max_ch;
        cw_px = ((ch_px.saturating_mul(phys_cw) + phys_ch / 2) / phys_ch.max(1)).clamp(2, max_cw);
    }

    let width_px = box_cols.saturating_mul(cw_px).clamp(2, max_w);
    let height_px = box_rows.saturating_mul(ch_px).clamp(2, max_h);
    let cols = u16::try_from(box_cols).unwrap_or(area_cols.min(512));
    let rows = u16::try_from(box_rows).unwrap_or(area_rows.min(256));
    let col_offset = area_cols.min(512).saturating_sub(cols) / 2;
    let row_offset = 0;

    Viewport25D {
        width_px,
        height_px,
        cols,
        rows,
        col_offset,
        row_offset,
        cell_w: u16::try_from(cw_px).unwrap_or(DEFAULT_CELL_W),
        cell_h: u16::try_from(ch_px).unwrap_or(DEFAULT_CELL_H),
    }
}

// ---- 2.5D Oblique Voxel Terrain + Occluder Depth Baking --------------------

/// Projection scale for a given viewport width.
#[derive(Clone, Copy, Debug)]
struct IsoProj {
    /// Horizontal pixels per world metre (East).
    px_per_m_x: f32,
    /// Vertical ground-plane pixels per world metre (North).
    px_per_m_y: f32,
    /// Vertical extrusion pixels per metre of elevation (`z`).
    px_per_m_z: f32,
}

impl IsoProj {
    fn for_viewport_zoomed(vp_w: usize, zoom_permille: u16) -> Self {
        let z_raw = if zoom_permille == 0 {
            1000
        } else {
            zoom_permille.clamp(500, 2000)
        };
        let s = (vp_w as f32 / 640.0).sqrt().clamp(0.7, 1.45) * (f32::from(z_raw) * 0.001);
        Self {
            px_per_m_x: 1.15 * s,
            px_per_m_y: 0.78 * s,
            px_per_m_z: 1.25 * s,
        }
    }

    /// A unit's pixels a metre at this projection and zoom, before the row's
    /// depth cue ([`UNIT_SCALE`]).
    fn unit_px_per_m(self) -> f32 {
        self.px_per_m_z * UNIT_SCALE
    }

    /// Map a world position `(wx_cm, wy_cm)` and elevation delta `dz_m` relative
    /// to `(origin_x_cm, origin_y_cm)` onto canvas pixel coordinates `(cx, cy)`
    /// inside a `(canvas_w, canvas_h)` canvas.
    fn world_to_canvas(
        self,
        (wx_cm, wy_cm): (i64, i64),
        dz_m: f32,
        (origin_x_cm, origin_y_cm): (i64, i64),
        (canvas_w, canvas_h): (usize, usize),
    ) -> (i32, i32) {
        let dx_m = (wx_cm - origin_x_cm) as f32 * 0.01;
        let dy_m = (wy_cm - origin_y_cm) as f32 * 0.01;
        let x = (canvas_w as f32 * 0.5) + dx_m * self.px_per_m_x;
        let y = (canvas_h as f32 * 0.5) - dy_m * self.px_per_m_y - dz_m * self.px_per_m_z;
        (x.round() as i32, y.round() as i32)
    }
}

/// Interpolated ground elevation in metres at `(wx_m, wy_m)`.
fn ground_z_m(map: &Map, terrain: Option<&Terrain>, wx_m: f32, wy_m: f32) -> f32 {
    let Some(t) = terrain else {
        return 0.0;
    };
    let cell_m = (map.cell_cm().max(1) as f32) * 0.01;
    let px = wx_m / cell_m;
    let py = wy_m / cell_m;
    t.height(px, py) * cell_m
}

fn scale_rgb(rgb: Rgb, gain: f32) -> Rgb {
    rgb.map(|c| ((f32::from(c) * gain).round().clamp(0.0, 255.0)) as u8)
}

/// Oversized 2.5D terrain ground canvas (`2.5×` viewport, up to `2560×1440`)
/// plus per-pixel `occluder_base_y` depth table for software/WASM compositing.
#[derive(Debug)]
struct TerrainCanvas {
    canvas_w: usize,
    canvas_h: usize,
    vp_w: usize,
    vp_h: usize,
    zoom_permille: u16,
    origin_x_cm: i64,
    origin_y_cm: i64,
    proj: IsoProj,
    ground_frame: Frame,
    /// Base canvas Y (`by`) of any tall feature (`Wall`, `Woods`, `WoodsHeavy`)
    /// drawn at each canvas pixel (`0` for plain ground), enabling pixel-exact
    /// occlusion of units walking behind buildings and trees in `render_frame`.
    occluder_base_y: Vec<u16>,
}

impl TerrainCanvas {
    fn bake(
        map: &Map,
        terrain: Option<&Terrain>,
        origin_x_cm: i64,
        origin_y_cm: i64,
        vp_w: usize,
        vp_h: usize,
        zoom_permille: u16,
    ) -> Self {
        const MAX_CANVAS_W: usize = 2560;
        const MAX_CANVAS_H: usize = 1440;
        let canvas_w = ((vp_w.saturating_mul(5) / 2) & !1)
            .max(vp_w.saturating_add(64))
            .min(MAX_CANVAS_W);
        let canvas_h = ((vp_h.saturating_mul(5) / 2) & !1)
            .max(vp_h.saturating_add(64))
            .min(MAX_CANVAS_H);
        let proj = IsoProj::for_viewport_zoomed(vp_w, zoom_permille);
        let origin_x_m = origin_x_cm as f32 * 0.01;
        let origin_y_m = origin_y_cm as f32 * 0.01;
        let ref_z_m = ground_z_m(map, terrain, origin_x_m, origin_y_m);

        let cell_m = (map.cell_cm().max(1) as f32) * 0.01;
        let map_w_m = (map.width() as f32) * cell_m;
        let map_h_m = (map.height() as f32) * cell_m;

        let mut ground_frame = Frame::new(canvas_w, canvas_h);
        ground_frame.clear(OFF_MAP_RGB);
        let mut occluder_base_y = vec![0u16; canvas_w * canvas_h];
        let biome = map.biome();
        let iso_ground_rgb = |g: Ground| -> Rgb {
            if biome == Biome::Temperate {
                ground_rgb(g)
            } else {
                match g {
                    Ground::Wall => Base::WallLit.rgb_for_biome(biome),
                    Ground::Woods => Base::Woods.rgb_for_biome(biome),
                    Ground::WoodsHeavy => Base::WoodsHeavy.rgb_for_biome(biome),
                    _ => Base::floor(g, false).rgb_for_biome(biome),
                }
            }
        };

        let half_w = canvas_w as f32 * 0.5;
        let half_h = canvas_h as f32 * 0.5;
        let inv_px_x = 1.0 / proj.px_per_m_x;
        let inv_px_y = 1.0 / proj.px_per_m_y;

        // Precompute a 2.5 m sub-cell texel lookup table (4 texels per cell)
        // covering the visible world bounding box so `t.height()`, normal finite
        // differences, and `sun_gain` are evaluated once per 2.5 m texel instead
        // of four times per canvas pixel (~6× faster bakes).
        let tex_m = (cell_m * 0.25).max(0.25);
        let inv_tex_m = 1.0 / tex_m;
        let min_wx_m = (origin_x_m - half_w * inv_px_x - cell_m).max(0.0);
        let max_wx_m = (origin_x_m + half_w * inv_px_x + cell_m).min(map_w_m);
        let min_wy_m = (origin_y_m - (half_h + 32.0) * inv_px_y - cell_m).max(0.0);
        let max_wy_m = (origin_y_m + (half_h + 32.0) * inv_px_y + cell_m).min(map_h_m);

        let tx0 = ((min_wx_m * inv_tex_m).floor() as i32) - 2;
        let tx1 = ((max_wx_m * inv_tex_m).ceil() as i32) + 2;
        let ty0 = ((min_wy_m * inv_tex_m).floor() as i32) - 2;
        let ty1 = ((max_wy_m * inv_tex_m).ceil() as i32) + 2;
        let grid_w = (tx1 - tx0 + 1).max(4) as usize;
        let grid_h = (ty1 - ty0 + 1).max(4) as usize;

        let mut tex_z = vec![0.0f32; grid_w * grid_h];
        if let Some(t) = terrain {
            for gy in 0..grid_h {
                let py = ((ty0 + gy as i32) as f32) * 0.25;
                let row_off = gy * grid_w;
                for gx in 0..grid_w {
                    let px = ((tx0 + gx as i32) as f32) * 0.25;
                    if let Some(slot) = tex_z.get_mut(row_off + gx) {
                        *slot = t.height(px, py) * cell_m;
                    }
                }
            }
        }

        let mut tex_col = vec![OFF_MAP_RGB; grid_w * grid_h];
        for gy in 0..grid_h {
            let ty = ty0 + gy as i32;
            let wy_m = (ty as f32 + 0.5) * tex_m;
            let cell_y = (wy_m / cell_m).floor() as i64;
            let gy_m1 = gy.saturating_sub(1);
            let gy_p1 = (gy + 1).min(grid_h - 1);
            let row_off = gy * grid_w;
            for gx in 0..grid_w {
                let tx = tx0 + gx as i32;
                let wx_m = (tx as f32 + 0.5) * tex_m;
                let cell_x = (wx_m / cell_m).floor() as i64;
                let ground = map.get(cell_x, cell_y);
                let ground_under = match ground {
                    Ground::Wall => Ground::Road,
                    other => other,
                };
                let checker = ((cell_x as i32) ^ (cell_y as i32)) & 1 != 0;
                let h = (tx as u32)
                    .wrapping_mul(0x9E37_79B9)
                    .wrapping_add((ty as u32).wrapping_mul(0x85EB_CA6B));
                let mottle = (((h >> 28) as i32) - 8) as f32 * 0.004;

                let (slope_light, contour_darken) = if terrain.is_some() {
                    let gx_m1 = gx.saturating_sub(1);
                    let gx_p1 = (gx + 1).min(grid_w - 1);
                    let z_e = tex_z.get(row_off + gx_p1).copied().unwrap_or(0.0);
                    let z_w = tex_z.get(row_off + gx_m1).copied().unwrap_or(0.0);
                    let z_n = tex_z.get(gy_p1 * grid_w + gx).copied().unwrap_or(0.0);
                    let z_s = tex_z.get(gy_m1 * grid_w + gx).copied().unwrap_or(0.0);
                    let z_c = tex_z.get(row_off + gx).copied().unwrap_or(0.0);
                    // Scale 2-texel (5 m) difference to match 0.7-cell (7 m) span
                    let dz_dx = (z_e - z_w) * 1.4;
                    let dz_dy = (z_n - z_s) * 1.4;
                    let sun_dot = (dz_dy - dz_dx) * 0.14;
                    let steepness = (dz_dx * dz_dx + dz_dy * dz_dy).sqrt();
                    let steep_penalty = (steepness * 0.04).min(0.18);
                    let in_contour = steepness > 0.25 && z_c.rem_euclid(4.0) < 0.28;
                    (
                        (sun_dot - steep_penalty).clamp(-0.35, 0.28),
                        if in_contour { -0.10 } else { 0.0 },
                    )
                } else {
                    (0.0, 0.0)
                };
                let raw = 1.0
                    + slope_light
                    + contour_darken
                    + mottle
                    + if checker { -0.025 } else { 0.0 };
                let q = ((raw - 0.60) / 0.60 * 7.0).round().clamp(0.0, 7.0);
                let sun = 0.60 + (q / 7.0) * 0.60;
                if let Some(slot) = tex_col.get_mut(row_off + gx) {
                    *slot = scale_rgb(iso_ground_rgb(ground_under), sun);
                }
            }
        }

        // Column-by-column back-to-front (North to South, i.e. top of canvas to
        // bottom of canvas) voxel extrusion so nearer ridges naturally overwrite
        // further ground.
        for cx in 0..canvas_w {
            let wx_m = origin_x_m + ((cx as f32) - half_w) * inv_px_x;
            let mut last_sy: usize = 0;
            let fx = wx_m * inv_tex_m - (tx0 as f32);
            let gx0 = (fx.floor() as i32).clamp(0, grid_w as i32 - 2) as usize;
            let tx_frac = (fx - fx.floor()).clamp(0.0, 1.0);
            let cell_x = (wx_m / cell_m).floor() as i64;

            let steps = canvas_h + 64;
            for step in 0..steps {
                let flat_y = (step as f32) - 32.0;
                let wy_m = origin_y_m + (half_h - flat_y) * inv_px_y;

                if wx_m < 0.0 || wy_m < 0.0 || wx_m >= map_w_m || wy_m >= map_h_m {
                    let sy = (flat_y.round() as i32).clamp(0, canvas_h as i32) as usize;
                    for y in last_sy..sy.min(canvas_h) {
                        ground_frame.put(cx, y, OFF_MAP_RGB);
                    }
                    last_sy = sy.min(canvas_h);
                    continue;
                }

                let fy = wy_m * inv_tex_m - (ty0 as f32);
                let gy0 = (fy.floor() as i32).clamp(0, grid_h as i32 - 2) as usize;
                let ty_frac = (fy - fy.floor()).clamp(0.0, 1.0);
                let r0 = gy0 * grid_w + gx0;
                let r1 = (gy0 + 1) * grid_w + gx0;
                let z00 = tex_z.get(r0).copied().unwrap_or(0.0);
                let z10 = tex_z.get(r0 + 1).copied().unwrap_or(z00);
                let z01 = tex_z.get(r1).copied().unwrap_or(z00);
                let z11 = tex_z.get(r1 + 1).copied().unwrap_or(z00);
                let gz = (z00 * (1.0 - tx_frac) + z10 * tx_frac) * (1.0 - ty_frac)
                    + (z01 * (1.0 - tx_frac) + z11 * tx_frac) * ty_frac;

                let dz = gz - ref_z_m;
                let screen_y_i32 = (flat_y - dz * proj.px_per_m_z).round() as i32;
                let sy = screen_y_i32.clamp(0, canvas_h as i32) as usize;

                let cell_y = (wy_m / cell_m).floor() as i64;
                let ground = map.get(cell_x, cell_y);
                let surf_col = tex_col.get(r0).copied().unwrap_or(OFF_MAP_RGB);

                if sy > last_sy + 2 {
                    // Steep South-facing cliff/escarpment facing the camera:
                    // shade the vertical cliff span with stratified rock/earth tone.
                    let (cliff_base, cliff_dark): (Rgb, Rgb) = match biome {
                        Biome::Temperate => ([64, 72, 54], [50, 58, 44]),
                        Biome::Mars => ([122, 58, 40], [96, 44, 30]),
                        Biome::Lunar => ([84, 88, 96], [64, 68, 76]),
                        Biome::Ice => ([126, 162, 194], [98, 134, 168]),
                    };
                    for y in last_sy..sy.min(canvas_h) {
                        let col = if (y & 2) == 0 { cliff_base } else { cliff_dark };
                        ground_frame.put(cx, y, col);
                    }
                    if sy < canvas_h {
                        ground_frame.put(cx, sy, surf_col);
                    }
                } else if sy >= last_sy {
                    for y in last_sy..=sy.min(canvas_h.saturating_sub(1)) {
                        ground_frame.put(cx, y, surf_col);
                    }
                } else {
                    for y in sy..=last_sy.min(canvas_h.saturating_sub(1)) {
                        ground_frame.put(cx, y, surf_col);
                    }
                }
                last_sy = sy.min(canvas_h);

                // Solid 3D Sci-Fi Bunker / Outpost Wall extrusion (Manufactura K4 style:
                // bevelled perimeter parapets, vertical structural buttresses, recessed
                // blast doors, and hazard-striped base plinths).
                if ground == Ground::Wall {
                    let occ_top_m = (ground.height_cm() as f32) * 0.01;
                    let h_px = ((occ_top_m * proj.px_per_m_z).round() as i32).clamp(4, 48);
                    let y_bot = screen_y_i32.clamp(0, canvas_h as i32 - 1);
                    let y_top = (screen_y_i32 - h_px).clamp(0, canvas_h as i32 - 1);
                    let south_cell_y = ((wy_m - 1.2) / cell_m).floor() as i64;
                    let north_cell_y = ((wy_m + 1.2) / cell_m).floor() as i64;
                    let west_cell_x = ((wx_m - 1.2) / cell_m).floor() as i64;
                    let east_cell_x = ((wx_m + 1.2) / cell_m).floor() as i64;
                    let is_south_face = map.get(cell_x, south_cell_y) != Ground::Wall;
                    let is_parapet = is_south_face
                        || map.get(cell_x, north_cell_y) != Ground::Wall
                        || map.get(west_cell_x, cell_y) != Ground::Wall
                        || map.get(east_cell_x, cell_y) != Ground::Wall;
                    let sub_x_m = wx_m.rem_euclid(cell_m);
                    let is_buttress = sub_x_m < 1.2 || sub_x_m > (cell_m - 1.2);
                    let is_blast_door = is_south_face
                        && ((cell_x ^ cell_y) & 1 == 0)
                        && (3.2..=6.8).contains(&sub_x_m);
                    let checker = ((cell_x as i32) ^ (cell_y as i32)) & 1 != 0;
                    if y_top < y_bot {
                        let base_u16 = u16::try_from(y_bot.max(0)).unwrap_or(0);
                        for y in y_top..=y_bot {
                            let col: Rgb = if y <= y_top + 1 {
                                if is_parapet {
                                    [158, 164, 172]
                                } else {
                                    [140, 144, 150]
                                }
                            } else if !is_south_face {
                                if is_parapet {
                                    [134, 138, 146]
                                } else if checker {
                                    [118, 122, 128]
                                } else {
                                    [124, 128, 134]
                                }
                            } else if y == y_bot - 1 {
                                // Hazard chevron plinth stripe along South-facing outpost base
                                if ((cx + (y as usize)) & 2) == 0 {
                                    [196, 152, 42]
                                } else {
                                    [46, 50, 56]
                                }
                            } else if y >= y_bot - 2 {
                                [62, 66, 72]
                            } else if is_blast_door && y > y_top + 2 {
                                [54, 60, 68]
                            } else if is_buttress {
                                [108, 112, 120]
                            } else {
                                [88, 92, 98]
                            };
                            let uy = y as usize;
                            ground_frame.put(cx, uy, col);
                            if y < y_bot
                                && let Some(occ) = occluder_base_y.get_mut(uy * canvas_w + cx)
                            {
                                *occ = (*occ).max(base_u16);
                            }
                        }
                    }
                }
            }
        }

        // Back-to-front (North-to-South) 3D conifer tree groves (`Woods`, `WoodsHeavy`)
        // and baked Manufactura K4 sci-fi rooftop structures (`Ground::Wall` compounds).
        let cx0 = (min_wx_m / cell_m).floor() as i64;
        let cx1 = (max_wx_m / cell_m).floor() as i64;
        let cy0 = (min_wy_m / cell_m).floor() as i64;
        let cy1 = (max_wy_m / cell_m).floor() as i64;

        for cy in (cy0..=cy1).rev() {
            for cx_cell in cx0..=cx1 {
                let g = map.get(cx_cell, cy);
                if g == Ground::Wall {
                    if let Some((prop_idx, prop_h_m)) =
                        crate::heightfield::scifi_prop_for_cell(map, cx_cell, cy)
                        && let Some(grid) = crate::heightfield::K4_SCIFI_PROPS.get(prop_idx)
                    {
                        let wall_top_m = (Ground::Wall.height_cm() as f32) * 0.01;
                        let pwx_m = (cx_cell as f32 + 0.5) * cell_m;
                        let pwy_m = (cy as f32 + 0.5) * cell_m;
                        let roof_dz_m =
                            ground_z_m(map, terrain, pwx_m, pwy_m) + wall_top_m - ref_z_m;
                        let (bx, by) = proj.world_to_canvas(
                            ((pwx_m * 100.0) as i64, (pwy_m * 100.0) as i64),
                            roof_dz_m,
                            (origin_x_cm, origin_y_cm),
                            (canvas_w, canvas_h),
                        );
                        let base_u16 = u16::try_from(by.clamp(0, u16::MAX as i32)).unwrap_or(0);
                        for (r_idx, row) in grid.iter().enumerate() {
                            let off_y_m = ((7.5 - r_idx as f32) / 16.0) * 6.5;
                            let row_sy = by - (off_y_m * proj.px_per_m_y).round() as i32;
                            for (c_idx, &cell_val) in row.iter().enumerate() {
                                let hq = cell_val & 0x1F;
                                if hq == 0 {
                                    continue;
                                }
                                let shade_q = cell_val >> 5;
                                let off_x_m = ((c_idx as f32 - 7.5) / 16.0) * 6.5;
                                let px = bx + (off_x_m * proj.px_per_m_x).round() as i32;
                                if px < 0 || (px as usize) >= canvas_w {
                                    continue;
                                }
                                let ux = px as usize;
                                let h_m = (f32::from(hq) / 31.0) * prop_h_m;
                                let col_h_px =
                                    ((h_m * proj.px_per_m_z).round() as i32).clamp(1, 18);
                                for dy in 0..=col_h_px {
                                    let py = row_sy - dy;
                                    if py < 0 || (py as usize) >= canvas_h {
                                        continue;
                                    }
                                    let uy = py as usize;
                                    let col: Rgb = if dy == col_h_px && hq >= 28 && prop_idx < 3 {
                                        // Reactor core / cooling conduit status strip
                                        [86, 188, 214]
                                    } else if dy >= col_h_px - 1 || shade_q >= 6 {
                                        [168, 174, 184]
                                    } else if shade_q >= 4 {
                                        [132, 138, 148]
                                    } else if shade_q >= 2 {
                                        [96, 102, 112]
                                    } else {
                                        [68, 72, 80]
                                    };
                                    ground_frame.put(ux, uy, col);
                                    if let Some(occ) = occluder_base_y.get_mut(uy * canvas_w + ux) {
                                        *occ = (*occ).max(base_u16);
                                    }
                                }
                            }
                        }
                    }
                    continue;
                }
                let tree_count: u32 = match g {
                    Ground::Woods => 3,
                    Ground::WoodsHeavy => 6,
                    _ => continue,
                };
                // Generate deterministic sub-cell trees sorted North-to-South (descending oy_m)
                let mut trees: [(f32, f32, u32); 6] = [(0.0, 0.0, 0); 6];
                for k in 0..tree_count {
                    let seed = ((cx_cell as u32).wrapping_mul(0x9E37_79B9))
                        ^ ((cy as u32).wrapping_mul(0x85EB_CA6B))
                        ^ (k.wrapping_mul(0xC2B2_AE35));
                    let h1 = seed.wrapping_mul(0x27D4_EB2D);
                    let h2 = h1.rotate_left(13).wrapping_mul(0x1656_67B1);
                    let ox_m = 1.4 + ((h1 & 0xFF) as f32 / 255.0) * 7.2;
                    let oy_m = 1.4 + (((h1 >> 8) & 0xFF) as f32 / 255.0) * 7.2;
                    if let Some(slot) = trees.get_mut(k as usize) {
                        *slot = (ox_m, oy_m, h2);
                    }
                }
                let n_trees = tree_count as usize;
                if let Some(slice) = trees.get_mut(..n_trees) {
                    slice.sort_unstable_by(|a, b| b.1.total_cmp(&a.1));
                }

                for &(ox_m, oy_m, h2) in trees.iter().take(n_trees) {
                    let twx_m = (cx_cell as f32) * cell_m + ox_m;
                    let twy_m = (cy as f32) * cell_m + oy_m;
                    let tgz_m = ground_z_m(map, terrain, twx_m, twy_m);
                    let (bx, by) = proj.world_to_canvas(
                        ((twx_m * 100.0) as i64, (twy_m * 100.0) as i64),
                        tgz_m - ref_z_m,
                        (origin_x_cm, origin_y_cm),
                        (canvas_w, canvas_h),
                    );
                    let base_h_m = if g == Ground::WoodsHeavy { 8.5 } else { 7.0 };
                    let var_h_m = ((h2 & 0x3F) as f32 / 63.0) * 3.0;
                    let h_px =
                        (((base_h_m + var_h_m) * proj.px_per_m_z).round() as i32).clamp(7, 22);
                    let max_r = (h_px * 3 / 8).clamp(3, 8);
                    let trunk_h = (h_px / 5).clamp(1, 4);
                    let base_u16 = u16::try_from(by.clamp(0, u16::MAX as i32)).unwrap_or(0);
                    let shadow_rgb: Rgb = match biome {
                        Biome::Temperate => [32, 52, 28],
                        Biome::Mars => [84, 40, 28],
                        Biome::Lunar => [44, 48, 54],
                        Biome::Ice => [118, 148, 176],
                    };

                    // 1. Subtle ground shadow ellipse to SE of base
                    for sdy in -1..=2i32 {
                        for sdx in 0..=(max_r + 2) {
                            let sx = bx + sdx;
                            let sy = by + sdy;
                            if sx >= 0
                                && (sx as usize) < canvas_w
                                && sy >= 0
                                && (sy as usize) < canvas_h
                            {
                                ground_frame.put(sx as usize, sy as usize, shadow_rgb);
                            }
                        }
                    }

                    // 2. Trunk
                    for dy in 0..=trunk_h {
                        for dx in -1..=1i32 {
                            let px = bx + dx;
                            let py = by - dy;
                            if px >= 0
                                && (px as usize) < canvas_w
                                && py >= 0
                                && (py as usize) < canvas_h
                            {
                                let col: Rgb = if dx <= 0 { [62, 44, 30] } else { [42, 30, 20] };
                                let ux = px as usize;
                                let uy = py as usize;
                                ground_frame.put(ux, uy, col);
                                if dy > 0
                                    && let Some(occ) = occluder_base_y.get_mut(uy * canvas_w + ux)
                                {
                                    *occ = (*occ).max(base_u16);
                                }
                            }
                        }
                    }

                    // 3. 3-tiered conifer canopy
                    let crown_h = (h_px - trunk_h).max(6);
                    for dy in 0..=crown_h {
                        let t = dy as f32 / crown_h as f32;
                        let tier_local = (t * 3.0).fract();
                        let tier_flare = (1.0 - tier_local * 0.45) * (1.05 - 0.78 * t);
                        let r_row = ((max_r as f32) * tier_flare).round() as i32;
                        let py = by - trunk_h - dy;
                        if py < 0 || (py as usize) >= canvas_h {
                            continue;
                        }
                        let uy = py as usize;
                        for dx in -r_row..=r_row {
                            let px = bx + dx;
                            if px < 0 || (px as usize) >= canvas_w {
                                continue;
                            }
                            let edge_hash = ((dx as u32).wrapping_mul(73856093))
                                ^ ((dy as u32).wrapping_mul(19349663))
                                ^ h2;
                            if dx.abs() == r_row && r_row > 2 && (edge_hash & 1) != 0 {
                                continue;
                            }
                            let nx = (dx as f32) / (r_row.max(1) as f32);
                            let light = -nx * 0.55 + (t - 0.4) * 0.35 + (tier_local - 0.3) * 0.25;
                            let col: Rgb = match biome {
                                Biome::Temperate => {
                                    if tier_local < 0.16 && t < 0.85 {
                                        [24, 50, 24]
                                    } else if light > 0.22 {
                                        [72, 126, 54]
                                    } else if light > -0.08 {
                                        [50, 96, 40]
                                    } else {
                                        [34, 68, 30]
                                    }
                                }
                                Biome::Ice => {
                                    if tier_local < 0.16 && t < 0.85 {
                                        [34, 62, 74]
                                    } else if light > 0.24 {
                                        [196, 224, 242]
                                    } else if light > -0.06 {
                                        [88, 134, 146]
                                    } else {
                                        [52, 88, 102]
                                    }
                                }
                                Biome::Mars => {
                                    if light > 0.22 {
                                        [164, 92, 66]
                                    } else if light > -0.08 {
                                        [126, 68, 48]
                                    } else {
                                        [88, 46, 34]
                                    }
                                }
                                Biome::Lunar => {
                                    if light > 0.22 {
                                        [158, 162, 170]
                                    } else if light > -0.08 {
                                        [116, 120, 128]
                                    } else {
                                        [78, 82, 90]
                                    }
                                }
                            };
                            let ux = px as usize;
                            ground_frame.put(ux, uy, col);
                            if let Some(occ) = occluder_base_y.get_mut(uy * canvas_w + ux) {
                                *occ = (*occ).max(base_u16);
                            }
                        }
                    }
                }
            }
        }

        // Subtle tactical 100 m grid marks on the ground canvas so pure-translation
        // scrolling reads crisply even across open flats.
        let grid_step_cm = 10_000i64; // 100 m
        let min_x_cm = origin_x_cm - ((canvas_w as f32 * inv_px_x * 60.0) as i64);
        let max_x_cm = origin_x_cm + ((canvas_w as f32 * inv_px_x * 60.0) as i64);
        let min_y_cm = origin_y_cm - ((canvas_h as f32 * inv_px_y * 60.0) as i64);
        let max_y_cm = origin_y_cm + ((canvas_h as f32 * inv_px_y * 60.0) as i64);
        let gx0 = (min_x_cm / grid_step_cm) * grid_step_cm;
        let gy0 = (min_y_cm / grid_step_cm) * grid_step_cm;
        let grid_col = iso_ground_rgb(Ground::Road);
        let mut gx = gx0;
        while gx <= max_x_cm {
            let mut gy = gy0;
            while gy <= max_y_cm {
                let wx_m = gx as f32 * 0.01;
                let wy_m = gy as f32 * 0.01;
                if wx_m >= 0.0 && wy_m >= 0.0 && wx_m < map_w_m && wy_m < map_h_m {
                    let dz = ground_z_m(map, terrain, wx_m, wy_m) - ref_z_m;
                    let (px, py) = proj.world_to_canvas(
                        (gx, gy),
                        dz,
                        (origin_x_cm, origin_y_cm),
                        (canvas_w, canvas_h),
                    );
                    for d in -1..=1 {
                        for (x, y) in [(px + d, py), (px, py + d)] {
                            if let (Ok(ux), Ok(uy)) = (usize::try_from(x), usize::try_from(y)) {
                                ground_frame.put(ux, uy, grid_col);
                            }
                        }
                    }
                }
                gy += grid_step_cm;
            }
            gx += grid_step_cm;
        }

        Self {
            canvas_w,
            canvas_h,
            vp_w,
            vp_h,
            zoom_permille,
            origin_x_cm,
            origin_y_cm,
            proj,
            ground_frame,
            occluder_base_y,
        }
    }

    /// Compute the viewport's top-left offset `(cam_x, cam_y)` inside the `2.5×`
    /// canvas for camera world center `(cam_wx_cm, cam_wy_cm)`. Returns `None`
    /// when the camera is within `16 px` of the canvas edge so a fresh canvas
    /// centered on the mech is baked.
    fn camera_window(&self, cam_wx_cm: i64, cam_wy_cm: i64) -> Option<(u32, u32)> {
        let (cx, cy) = self.proj.world_to_canvas(
            (cam_wx_cm, cam_wy_cm),
            0.0,
            (self.origin_x_cm, self.origin_y_cm),
            (self.canvas_w, self.canvas_h),
        );
        let left = cx - (self.vp_w as i32 / 2);
        let top = cy - (self.vp_h as i32 / 2);
        let margin_x = 16i32;
        let margin_y = 16i32;
        let max_left = (self.canvas_w as i32) - (self.vp_w as i32) - margin_x;
        let max_top = (self.canvas_h as i32) - (self.vp_h as i32) - margin_y;
        if left < margin_x || left > max_left || top < margin_y || top > max_top {
            return None;
        }
        Some((
            u32::try_from(left.max(0)).unwrap_or(0),
            u32::try_from(top.max(0)).unwrap_or(0),
        ))
    }

    /// Stamp a world-space [`fx::ScorchMark`] onto `self.ground_frame` (respecting
    /// `occluder_base_y` so craters sit on the ground beneath trees and walls) and
    /// return the affected bounding rectangle `(dst_x, dst_y, w, h)` in canvas pixels.
    fn stamp_scorch(
        &mut self,
        map: &Map,
        terrain: Option<&Terrain>,
        scorch: &fx::ScorchMark,
    ) -> Option<(usize, usize, usize, usize)> {
        let ref_z_m = ground_z_m(
            map,
            terrain,
            self.origin_x_cm as f32 * 0.01,
            self.origin_y_cm as f32 * 0.01,
        );
        let dz_m = ground_z_m(map, terrain, scorch.x_m, scorch.y_m) - ref_z_m;
        let (cx, cy) = self.proj.world_to_canvas(
            ((scorch.x_m * 100.0) as i64, (scorch.y_m * 100.0) as i64),
            dz_m,
            (self.origin_x_cm, self.origin_y_cm),
            (self.canvas_w, self.canvas_h),
        );
        let r_m = if scorch.large { 3.6 } else { 2.4 };
        let r_px = ((r_m * self.proj.px_per_m_x).round() as i32).clamp(4, 24);
        let base_u16 = u16::try_from(cy.clamp(0, u16::MAX as i32)).unwrap_or(0);
        let cw = self.canvas_w;
        let ch = self.canvas_h;
        let mut min_x = cw;
        let mut min_y = ch;
        let mut max_x = 0usize;
        let mut max_y = 0usize;
        let mut touched = false;
        let gf = &mut self.ground_frame;
        let occ = &self.occluder_base_y;
        fx::stamp_scorch_mark(cx, cy, r_px, scorch.large, &mut |px, py, rgb| {
            if px >= 0 && py >= 0 {
                let ux = px as usize;
                let uy = py as usize;
                if ux < cw && uy < ch && occ.get(uy * cw + ux).copied().unwrap_or(0) <= base_u16 {
                    gf.put(ux, uy, rgb);
                    min_x = min_x.min(ux);
                    min_y = min_y.min(uy);
                    max_x = max_x.max(ux);
                    max_y = max_y.max(uy);
                    touched = true;
                }
            }
        });
        if touched {
            Some((min_x, min_y, max_x - min_x + 1, max_y - min_y + 1))
        } else {
            None
        }
    }
}

// ---- Cockpit Pose Helper & Visible Unit Descriptor -------------------------

#[derive(Clone, Copy, Debug)]
struct Pose25D {
    x_cm: i64,
    y_cm: i64,
    body_heading_mdeg: u32,
    moving: bool,
}

fn read_pose_25d(frame: &Value) -> Pose25D {
    let sub = frame.get("pose");
    let get_i64 = |k: &str| -> Option<i64> {
        frame
            .get(k)
            .and_then(Value::as_i64)
            .or_else(|| sub.and_then(|p| p.get(k)).and_then(Value::as_i64))
    };
    let x_cm = get_i64("x_cm").unwrap_or(0);
    let y_cm = get_i64("y_cm").unwrap_or(0);
    let heading_raw = get_i64("heading_mdeg").unwrap_or(0).rem_euclid(360_000);
    let body_heading_mdeg = u32::try_from(heading_raw).unwrap_or(0);
    let speed_cms = get_i64("speed_cms").unwrap_or(0);
    let speed_kph = get_i64("speed_kph").unwrap_or(0);
    let moving = speed_cms.abs() > 5 || speed_kph.abs() > 0;
    Pose25D {
        x_cm,
        y_cm,
        body_heading_mdeg,
        moving,
    }
}

#[derive(Clone, Debug)]
struct Unit25D {
    placement_id: u32,
    contact_id: Option<String>,
    designator: Option<String>,
    /// The contact's party letter (doc 32 cut CF.0, Q-CF-12), the badge's
    /// label where the row has no designator.
    party: Option<char>,
    health: Option<Health>,
    range_m: i64,
    percent: Option<i64>,
    /// The look's index in [`crate::look::shipped`].
    look: usize,
    kind: SpriteKind,
    facing: Facing,
    pose_col: usize,
    /// The index of the size it draws in its look's `iso` chain.
    size_idx: u8,
    /// Anchor screen pixel `(x, y)` relative to the viewport top-left.
    screen_x: i32,
    screen_y: i32,
    locked: bool,
}

use crate::fx::{self, CombatFx, CombatFxKind, ContactTracker};

#[cfg(feature = "encode")]
struct FxOverlayRgba {
    col_off: u16,
    row_off: u16,
    cols: u16,
    rows: u16,
    width_px: usize,
    height_px: usize,
    rgba: Vec<u8>,
}

/// Convert a unit's world heading (`0..360_000` mdeg clockwise from North) into
/// one of the 8 sprite sheet facings (`Facing::Front` = facing South toward the
/// viewer at `180°`).
fn heading_to_facing_25d(heading_mdeg: u32) -> Facing {
    let deg = ((heading_mdeg % 360_000) as f32) / 1000.0;
    let rel = (180.0 - deg).rem_euclid(360.0);
    let sector = (((rel + 22.5) / 45.0).floor() as usize) & 7;
    Facing::ALL.get(sector).copied().unwrap_or(Facing::Front)
}

/// **The size pick** (doc 22 §5): the index of the size, in shipped look
/// `look`'s `iso` chain, nearest above the unit's projected height — its
/// look's pixels a metre through the projection and the zoom
/// ([`IsoProj::unit_px_per_m`]), times the row's depth cue (a unit on the
/// top row of a `vp_h` viewport at [`FAR_ROW_CUE`] of one on the bottom row).
fn pick_iso_size(look: usize, proj: IsoProj, screen_y: i32, vp_h: usize) -> u8 {
    let Some((chain, _)) = bake::iso_chain(look) else {
        return 0;
    };
    let row = (screen_y as f32 / vp_h.max(1) as f32).clamp(0.0, 1.0);
    let cue = FAR_ROW_CUE + (1.0 - FAR_ROW_CUE) * row;
    chain
        .pick(proj.unit_px_per_m() * cue)
        .and_then(|(i, _)| u8::try_from(i).ok())
        .unwrap_or(0)
}

// ---- Retained Kitty & Software/WASM 2.5D Picture Producer ------------------

/// Stateful 2.5D tactical producer and retained Kitty graphics compositor.
#[derive(Debug)]
pub struct Iso25DPicture {
    /// Where the last picture drew its contacts.
    pub marks: ContactMarks,
    match_id: Option<MapStamp>,
    map: Map,
    terrain: Option<Terrain>,
    canvas: Option<TerrainCanvas>,
    /// Stable mapping from contact `"id"` (or designator) to Kitty `placement_id`
    /// (`>= 101`) so gaining or losing a contact never reshuffles existing slots.
    contact_pids: BTreeMap<String, u32>,
    next_contact_pid: u32,
    #[cfg(feature = "encode")]
    terrain_image_id: u32,
    #[cfg(feature = "encode")]
    terrain_uploaded: bool,
    #[cfg(feature = "encode")]
    last_terrain_placement: Option<Placement>,
    /// Set of sheet image IDs (`>= 200`) currently stored in terminal memory.
    #[cfg(feature = "encode")]
    uploaded_sheets: BTreeSet<u32>,
    /// Active unit placements from the previous tick: `placement_id -> Placement`.
    #[cfg(feature = "encode")]
    active_unit_placements: BTreeMap<u32, Placement>,
    /// Whether the center HUD vector overlay has been uploaded since the last reset.
    #[cfg(feature = "encode")]
    hud_uploaded: bool,
    #[cfg(feature = "encode")]
    last_hud_signature: u64,
    #[cfg(feature = "encode")]
    last_hud_placement: Option<Placement>,
    /// Whether the target-lock bracket image has been uploaded since the last reset.
    #[cfg(feature = "encode")]
    lock_uploaded: bool,
    #[cfg(feature = "encode")]
    last_lock_signature: u64,
    #[cfg(feature = "encode")]
    last_lock_placement: Option<Placement>,
    #[cfg(feature = "encode")]
    fx_uploaded: bool,
    #[cfg(feature = "encode")]
    last_fx_signature: u64,
    #[cfg(feature = "encode")]
    last_fx_placement: Option<Placement>,
    #[cfg(feature = "encode")]
    last_viewport: Option<Viewport25D>,
    #[cfg(feature = "encode")]
    last_seated: Option<bool>,
    /// Dead-reckoned ego position offset `(dx_cm, dy_cm)` from the keyframe's `(x_cm, y_cm)`.
    offset_cm: (i64, i64),
    /// Camera zoom in permille (`500..=2000`, `1000` = `1.0×` default).
    zoom_permille: u16,
    /// Last observed `t_ms` so combat FX only trigger on new keyframe pulses.
    last_fx_t_ms: Option<i64>,
    /// Active transient combat FX (weapon tracers, muzzle flash, hit burst, struck ring).
    active_fx: Vec<CombatFx>,
    /// Persistent ground scorch / blast craters accumulated during the current match.
    scorches: Vec<fx::ScorchMark>,
    /// Sub-pulse 20 Hz contact dead-reckoning tracker.
    contact_tracker: ContactTracker,
    anim_tick: usize,
}

impl Iso25DPicture {
    /// Create a new 2.5D tactical producer.
    #[must_use]
    pub fn new() -> Self {
        Self {
            marks: ContactMarks::default(),
            match_id: None,
            map: Map::new(512, 512, 1000),
            terrain: None,
            canvas: None,
            contact_pids: BTreeMap::new(),
            next_contact_pid: PLACEMENT_UNIT_BASE + 1,
            #[cfg(feature = "encode")]
            terrain_image_id: IMAGE_ID_TERRAIN_A,
            #[cfg(feature = "encode")]
            terrain_uploaded: false,
            #[cfg(feature = "encode")]
            last_terrain_placement: None,
            #[cfg(feature = "encode")]
            uploaded_sheets: BTreeSet::new(),
            #[cfg(feature = "encode")]
            active_unit_placements: BTreeMap::new(),
            #[cfg(feature = "encode")]
            hud_uploaded: false,
            #[cfg(feature = "encode")]
            last_hud_signature: 0,
            #[cfg(feature = "encode")]
            last_hud_placement: None,
            #[cfg(feature = "encode")]
            lock_uploaded: false,
            #[cfg(feature = "encode")]
            last_lock_signature: 0,
            #[cfg(feature = "encode")]
            last_lock_placement: None,
            #[cfg(feature = "encode")]
            fx_uploaded: false,
            #[cfg(feature = "encode")]
            last_fx_signature: 0,
            #[cfg(feature = "encode")]
            last_fx_placement: None,
            #[cfg(feature = "encode")]
            last_viewport: None,
            #[cfg(feature = "encode")]
            last_seated: None,
            offset_cm: (0, 0),
            zoom_permille: 1000,
            last_fx_t_ms: None,
            active_fx: Vec::new(),
            scorches: Vec::new(),
            contact_tracker: ContactTracker::new(),
            anim_tick: 0,
        }
    }

    /// Set the dead-reckoned ego position offset `(dx_cm, dy_cm)` from the held
    /// keyframe's `(x_cm, y_cm)` for 20 Hz smooth camera and unit scrolling.
    pub fn set_offset_cm(&mut self, dx_cm: i64, dy_cm: i64) {
        self.offset_cm = (dx_cm, dy_cm);
    }

    /// Set the 2.5D camera zoom in permille (`500..=2000`; `0` or `1000` = `1.0×`).
    pub fn set_zoom_permille(&mut self, zoom_permille: u16) {
        let clamped = if zoom_permille == 0 {
            1000
        } else {
            zoom_permille.clamp(500, 2000)
        };
        if self.zoom_permille != clamped {
            self.zoom_permille = clamped;
            self.canvas = None;
            #[cfg(feature = "encode")]
            {
                self.terrain_uploaded = false;
                self.last_terrain_placement = None;
            }
        }
    }

    /// Current 2.5D camera zoom in permille (`500..=2000`).
    #[must_use]
    pub fn zoom_permille(&self) -> u16 {
        self.zoom_permille
    }

    /// Synchronise the cached heightfield terrain from `feeds` (`arena.map`),
    /// re-baking only when the [`MapStamp`] (`match`, `origin_cell`, `size`)
    /// changes or no map was loaded yet.
    pub fn sync_map(&mut self, feeds: &dyn Feeds) {
        let raw_map = feeds.feed(ARENA_MAP_FEED);
        let wanted = map_stamp(raw_map);
        let keep = self.match_id == Some(wanted) && (raw_map.is_some() || wanted.0.is_none());
        if !keep {
            let same_match = self.match_id.is_some_and(|prev| prev.0 == wanted.0);
            self.map = raw_map.map_or_else(|| Map::new(512, 512, 1000), map_from_feed);
            self.terrain = raw_map.and_then(terrain_from_feed);
            self.match_id = Some(wanted);
            self.canvas = None;
            if !same_match {
                self.contact_pids.clear();
                self.next_contact_pid = PLACEMENT_UNIT_BASE + 1;
                self.last_fx_t_ms = None;
                self.active_fx.clear();
                self.scorches.clear();
            }
            #[cfg(feature = "encode")]
            {
                self.terrain_uploaded = false;
                self.last_terrain_placement = None;
            }
        }
    }

    /// Synchronise feeds and render one tick of the retained Kitty compositor
    /// (`CSI ? 2026 h` … `CSI ? 2026 l`), returning `None` if no cockpit frame
    /// is held in `feeds`. When nothing changed since the previous tick, the
    /// returned byte vector is empty so the caller skips sending a frame.
    #[cfg(feature = "encode")]
    pub fn draw_kitty(
        &mut self,
        feeds: &dyn Feeds,
        look: &Look,
        area: (u16, u16, u16, u16),
        cell: Option<CellSize>,
        step_down: bool,
    ) -> Option<(Viewport25D, Vec<u8>)> {
        let cockpit = feeds.feed(COCKPIT_FEED)?;
        self.sync_map(feeds);
        self.offset_cm = (look.dx_cm, look.dy_cm);
        if look.zoom_permille != 0 {
            self.set_zoom_permille(look.zoom_permille);
        }
        let look_off = i32::try_from(look.offset_mdeg).unwrap_or(0);
        let hull_off = i32::try_from(look.hull_offset_mdeg).unwrap_or(0);
        Some(self.render_kitty_bytes(cockpit, (hull_off, look_off), area, cell, step_down))
    }

    /// Load or replace the arena's map directly.
    pub fn set_map(&mut self, map: Map) {
        self.map = map;
        self.terrain = None;
        self.match_id = Some((None, (0, 0), (0, 0)));
        self.canvas = None;
        self.contact_pids.clear();
        self.next_contact_pid = PLACEMENT_UNIT_BASE + 1;
        self.scorches.clear();
        #[cfg(feature = "encode")]
        {
            self.terrain_uploaded = false;
            self.last_terrain_placement = None;
        }
    }

    /// Force all retained placements to be re-emitted on the next tick (e.g.
    /// after a text overlay or diagnostic clock switch).
    #[cfg(feature = "encode")]
    pub fn invalidate_placements(&mut self) {
        self.last_terrain_placement = None;
        self.active_unit_placements.clear();
        self.last_hud_placement = None;
        self.last_lock_placement = None;
        self.last_fx_placement = None;
    }

    /// Mark an image ID as evicted after a `q=1` terminal error reply so the
    /// next tick re-uploads and re-places it automatically.
    #[cfg(feature = "encode")]
    pub fn invalidate_image(&mut self, image_id: u32) {
        if image_id == self.terrain_image_id {
            self.terrain_uploaded = false;
            self.last_terrain_placement = None;
        } else if image_id == IMAGE_ID_HUD {
            self.hud_uploaded = false;
            self.last_hud_placement = None;
        } else if image_id == IMAGE_ID_LOCK {
            self.lock_uploaded = false;
            self.last_lock_placement = None;
        } else if image_id == IMAGE_ID_FX {
            self.fx_uploaded = false;
            self.last_fx_placement = None;
        } else {
            self.uploaded_sheets.remove(&image_id);
            self.active_unit_placements
                .retain(|_, p| p.image_id != image_id);
        }
    }

    /// Emit Kitty delete commands for every retained image and placement owned
    /// by the 2.5D compositor, resetting terminal state cleanly when switching
    /// views or closing the pixel view.
    #[cfg(feature = "encode")]
    pub fn cleanup_kitty_bytes(&mut self) -> Vec<u8> {
        let mut out = Vec::new();
        for p in self.active_unit_placements.values() {
            kitty::delete_placement_bytes(&mut out, p.image_id, p.placement_id);
        }
        self.active_unit_placements.clear();

        if self.terrain_uploaded || self.last_terrain_placement.is_some() {
            kitty::delete_image_bytes(&mut out, IMAGE_ID_TERRAIN_A);
            kitty::delete_image_bytes(&mut out, IMAGE_ID_TERRAIN_B);
            self.terrain_uploaded = false;
            self.last_terrain_placement = None;
        }
        if self.hud_uploaded || self.last_hud_placement.is_some() {
            kitty::delete_image_bytes(&mut out, IMAGE_ID_HUD);
            self.hud_uploaded = false;
            self.last_hud_placement = None;
        }
        if self.lock_uploaded || self.last_lock_placement.is_some() {
            kitty::delete_image_bytes(&mut out, IMAGE_ID_LOCK);
            self.lock_uploaded = false;
            self.last_lock_placement = None;
        }
        if self.fx_uploaded || self.last_fx_placement.is_some() {
            kitty::delete_image_bytes(&mut out, IMAGE_ID_FX);
            self.fx_uploaded = false;
            self.last_fx_placement = None;
        }
        for &sheet_id in &self.uploaded_sheets {
            kitty::delete_image_bytes(&mut out, sheet_id);
        }
        self.uploaded_sheets.clear();
        self.last_viewport = None;
        self.last_seated = None;
        out
    }

    /// Patch a rectangular region `(dst_x, dst_y, w, h)` of the stored terrain
    /// image in place using Kitty's frame-editing command (`a=f`).
    #[cfg(feature = "encode")]
    pub fn patch_terrain_rect(
        &self,
        out: &mut Vec<u8>,
        dst_x: usize,
        dst_y: usize,
        w: usize,
        h: usize,
    ) {
        let Some(canvas) = &self.canvas else {
            return;
        };
        if !self.terrain_uploaded
            || w == 0
            || h == 0
            || dst_x + w > canvas.canvas_w
            || dst_y + h > canvas.canvas_h
        {
            return;
        }
        let mut sub = Frame::new(w, h);
        for r in 0..h {
            for c in 0..w {
                sub.put(c, r, canvas.ground_frame.get(dst_x + c, dst_y + r));
            }
        }
        let png = png::encode(&sub);
        kitty::patch_frame_bytes(
            out,
            &png,
            self.terrain_image_id,
            u32::try_from(dst_x).unwrap_or(0),
            u32::try_from(dst_y).unwrap_or(0),
        );
    }

    /// Gather the player's own unit and all visible contacts inside the
    /// current 2.5D viewport, assigning each contact a stable `placement_id`
    /// keyed by its `"id"` (or `"designator"`).
    ///
    /// Contacts are anchored in world coordinates at the keyframe's `(pose.x_cm, pose.y_cm)`
    /// while projected relative to the dead-reckoned ego camera `(pose.x_cm + dx_cm, pose.y_cm + dy_cm)`,
    /// so contacts stay fixed to the ground as the player drives at 20 Hz between pulses.
    fn collect_units(
        &mut self,
        frame: &Value,
        pose: &Pose25D,
        hull_offset_mdeg: i32,
        vp_w: usize,
        vp_h: usize,
        step: usize,
    ) -> Vec<Unit25D> {
        let mut units = Vec::new();
        let proj = IsoProj::for_viewport_zoomed(vp_w, self.zoom_permille);
        let base_x_m = pose.x_cm as f32 * 0.01;
        let base_y_m = pose.y_cm as f32 * 0.01;
        let ego_x_cm = pose.x_cm.saturating_add(self.offset_cm.0);
        let ego_y_cm = pose.y_cm.saturating_add(self.offset_cm.1);
        let ego_x_m = ego_x_cm as f32 * 0.01;
        let ego_y_m = ego_y_cm as f32 * 0.01;
        let ref_z_m = ground_z_m(&self.map, self.terrain.as_ref(), ego_x_m, ego_y_m);

        // 1. Player's own unit at the center of the viewport.
        let own_wreck = frame.get("wreck").and_then(Value::as_bool) == Some(true);
        // The own unit is the viewer's own relation: the friend colour,
        // whatever its party (doc 32 cut CF.0, Q-CF-12).
        let own_kind = if own_wreck {
            SpriteKind::Wreck
        } else {
            SpriteKind::Friend
        };
        let own_look = look_index(frame.get("unit_type").and_then(Value::as_str));
        let own_heading = (i64::from(pose.body_heading_mdeg) + i64::from(hull_offset_mdeg))
            .rem_euclid(360_000) as u32;
        let own_facing = heading_to_facing_25d(own_heading);
        let own_moving = pose.moving || (self.offset_cm.0 != 0 || self.offset_cm.1 != 0);
        let own_pose_col = if own_wreck {
            5
        } else if own_moving {
            1 + (step & 3)
        } else {
            0
        };
        let own_sx = (vp_w / 2) as i32;
        let own_sy = (vp_h / 2) as i32;
        units.push(Unit25D {
            placement_id: PLACEMENT_UNIT_BASE,
            contact_id: None,
            designator: None,
            party: None,
            health: None,
            range_m: 0,
            percent: None,
            look: own_look,
            kind: own_kind,
            facing: own_facing,
            pose_col: own_pose_col,
            size_idx: pick_iso_size(own_look, proj, own_sy, vp_h),
            screen_x: own_sx,
            screen_y: own_sy,
            locked: false,
        });

        // 2. Contacts from the cockpit frame.
        let lock_id = frame.get("lock").and_then(Value::as_str).or_else(|| {
            frame
                .get("locked")
                .and_then(|l| l.get("id"))
                .and_then(Value::as_str)
        });
        let lock_desig = frame.get("lock_designator").and_then(Value::as_str);
        let lock_range_override = frame.get("lock_range_m").and_then(Value::as_i64);
        let lock_pct = frame.get("lock_percent").and_then(Value::as_i64);
        let Some(contacts) = frame.get("contacts").and_then(Value::as_array) else {
            return units;
        };
        self.contact_tracker.step_frame(frame, base_x_m, base_y_m);

        let mut drawn = Vec::new();
        for (ci, c) in contacts.iter().enumerate() {
            let Some(bearing_deg) = c.get("bearing_deg").and_then(Value::as_f64) else {
                continue;
            };
            let Some(range_m) = c.get("range_m").and_then(Value::as_f64) else {
                continue;
            };
            let id = c.get("id").and_then(Value::as_str);
            let desig = c.get("designator").and_then(Value::as_str);
            let key_str = id
                .or(desig)
                .map_or_else(|| format!("idx:{ci}"), str::to_owned);
            let pid = if let Some(&existing) = self.contact_pids.get(&key_str) {
                existing
            } else {
                let assigned = self.next_contact_pid;
                self.next_contact_pid = self.next_contact_pid.saturating_add(1);
                self.contact_pids.insert(key_str, assigned);
                assigned
            };

            let kind = contact_kind(c);
            let look = look_index(c.get("unit_type").and_then(Value::as_str));

            let rad = (bearing_deg as f32).to_radians();
            let (sin_b, cos_b) = rad.det_sin_cos();
            let r_f = range_m as f32;
            let (dr_dx_m, dr_dy_m) = self.contact_tracker.contact_offset_m(c, ci);
            let wx_m = base_x_m + r_f * sin_b + dr_dx_m;
            let wy_m = base_y_m + r_f * cos_b + dr_dy_m;
            let dx_m = wx_m - ego_x_m;
            let dy_m = wy_m - ego_y_m;
            let dz_m = ground_z_m(&self.map, self.terrain.as_ref(), wx_m, wy_m) - ref_z_m;

            let sx = ((vp_w as f32 * 0.5) + dx_m * proj.px_per_m_x).round() as i32;
            let sy = ((vp_h as f32 * 0.5) - dy_m * proj.px_per_m_y - dz_m * proj.px_per_m_z).round()
                as i32;

            // Keep contacts within the viewport plus a 96-px margin for partial clipping.
            if sx < -80 || sx > (vp_w as i32 + 80) || sy < -80 || sy > (vp_h as i32 + 80) {
                continue;
            }

            let moving = c.get("moving").and_then(Value::as_bool).unwrap_or(false);
            let facing_word = c
                .get("facing")
                .or_else(|| c.get("aspect"))
                .and_then(Value::as_str)
                .unwrap_or("front");
            let facing = Facing::from_aspect(facing_word);
            let pose_col = if kind == SpriteKind::Wreck {
                5
            } else if moving {
                1 + (step & 3)
            } else {
                0
            };
            let locked = (lock_id.is_some() && lock_id == id)
                || (lock_desig.is_some() && lock_desig == desig);
            let disp_desig = if locked {
                lock_desig.or(desig).or(id).map(str::to_owned)
            } else {
                desig.or(id).map(str::to_owned)
            };
            let live_range_m = ((dx_m * dx_m + dy_m * dy_m).sqrt()).round() as i64;
            let disp_range_m = if locked {
                lock_range_override.unwrap_or(live_range_m)
            } else {
                live_range_m
            };

            let size_idx = pick_iso_size(look, proj, sy, vp_h);
            if let Some(name) = desig
                && let Some(f) =
                    iso_size(look, size_idx).and_then(|sized| sized.frame(facing, pose_col))
            {
                // The baked frame's own box, where its anchor puts it.
                let left = sx - i32::from(f.anchor.0) + i32::from(f.x);
                let top = sy - i32::from(f.anchor.1) + i32::from(f.y);
                let area = (left.into(), top.into(), f.w.into(), f.h.into());
                drawn.push(((kind != SpriteKind::Wreck, sy), name, area));
            }
            units.push(Unit25D {
                placement_id: pid,
                contact_id: id.map(str::to_owned),
                designator: disp_desig,
                party: contact_party(c),
                health: contact_health(c),
                range_m: disp_range_m,
                percent: if locked { lock_pct } else { None },
                look,
                kind,
                facing,
                pose_col,
                size_idx,
                screen_x: sx,
                screen_y: sy,
                locked,
            });
        }

        // Drawn over the wrecks, and the nearer over the farther.
        drawn.sort_by_key(|(order, _, _)| *order);
        for (_, name, area) in drawn {
            self.marks.contact(name, area);
        }
        units
    }

    /// Ingest any new combat `notices` and persistent ground scorches from `frame`
    /// when a new keyframe pulse arrives (`t_ms` advances beyond the previously seen pulse).
    fn sync_combat_fx(
        &mut self,
        frame: &Value,
        base_x_m: f32,
        base_y_m: f32,
    ) -> Vec<fx::ScorchMark> {
        fx::sync_combat_fx(&mut self.last_fx_t_ms, &mut self.active_fx, frame);
        fx::sync_scorch_marks(
            &mut self.scorches,
            frame,
            &self.active_fx,
            &self.contact_tracker,
            base_x_m,
            base_y_m,
        )
    }

    fn step_combat_fx(&mut self) {
        fx::step_combat_fx(&mut self.active_fx);
    }

    /// Render the compact center tactical HUD overlay (`hud_w × hud_h` RGBA,
    /// ~`128×128` px) with 2-px thick hull and look heading lines.
    #[cfg(feature = "encode")]
    fn render_center_hud_rgba(
        &self,
        hud_w: usize,
        hud_h: usize,
        vp_w: usize,
        pose: &Pose25D,
        hull_offset_mdeg: i32,
        look_offset_mdeg: i32,
    ) -> (u64, Vec<u8>) {
        let hull_mdeg = (i64::from(pose.body_heading_mdeg) + i64::from(hull_offset_mdeg))
            .rem_euclid(360_000) as u32;
        let look_mdeg = (i64::from(pose.body_heading_mdeg) + i64::from(look_offset_mdeg))
            .rem_euclid(360_000) as u32;

        let sig: u64 = (u64::from(hull_mdeg / 1000) << 48)
            ^ (u64::from(look_mdeg / 1000) << 32)
            ^ ((hud_w as u64) << 16)
            ^ (hud_h as u64);

        let mut rgba = vec![0u8; hud_w * hud_h * 4];
        let put = |buf: &mut [u8], x: i32, y: i32, col: [u8; 4]| {
            if x >= 0 && x < hud_w as i32 && y >= 0 && y < hud_h as i32 {
                let off = (y as usize * hud_w + x as usize) * 4;
                if let Some(dst) = buf.get_mut(off..off + 4) {
                    dst.copy_from_slice(&col);
                }
            }
        };

        let cx = (hud_w / 2) as i32;
        let cy = (hud_h / 2) as i32;
        let proj = IsoProj::for_viewport_zoomed(vp_w, self.zoom_permille);

        let vectors = [
            (hull_mdeg, 24.0f32, [90u8, 215, 115, 220]),
            (look_mdeg, 32.0f32, [248u8, 216, 72, 235]),
        ];
        for &(mdeg, len_m, _col) in &vectors {
            let rad = ((mdeg as f32) * 0.001).to_radians();
            let (sin_h, cos_h) = rad.det_sin_cos();
            let steps = 80i32;
            for s in 18..=steps {
                let d_m = len_m * (s as f32 / steps as f32);
                let px = cx + (d_m * sin_h * proj.px_per_m_x).round() as i32;
                let py = cy - (d_m * cos_h * proj.px_per_m_y).round() as i32;
                for dy in -1..=1 {
                    for dx in -1..=1 {
                        put(&mut rgba, px + dx, py + dy, [12, 14, 18, 170]);
                    }
                }
            }
        }
        for &(mdeg, len_m, col) in &vectors {
            let rad = ((mdeg as f32) * 0.001).to_radians();
            let (sin_h, cos_h) = rad.det_sin_cos();
            let steps = 80i32;
            for s in 18..=steps {
                let d_m = len_m * (s as f32 / steps as f32);
                let px = cx + (d_m * sin_h * proj.px_per_m_x).round() as i32;
                let py = cy - (d_m * cos_h * proj.px_per_m_y).round() as i32;
                put(&mut rgba, px, py, col);
                put(&mut rgba, px + 1, py, col);
                put(&mut rgba, px, py + 1, col);
            }
        }

        (sig, rgba)
    }

    /// Render a compact target-lock corner bracket image (`lock_w × lock_h` RGBA)
    /// with the locked contact's callsign, range, hit-odds `%`, and 3-pip health
    /// gauge baked into the top header strip.
    #[cfg(feature = "encode")]
    fn render_lock_bracket_rgba(
        lock_w: usize,
        lock_h: usize,
        label: &str,
        health: Option<Health>,
    ) -> Vec<u8> {
        let mut rgba = vec![0u8; lock_w * lock_h * 4];
        let put = |buf: &mut [u8], x: i32, y: i32, col: [u8; 4]| {
            if x >= 0 && x < lock_w as i32 && y >= 0 && y < lock_h as i32 {
                let off = (y as usize * lock_w + x as usize) * 4;
                if let Some(dst) = buf.get_mut(off..off + 4) {
                    dst.copy_from_slice(&col);
                }
            }
        };
        let header_h = 14i32;
        let lx0 = 4i32;
        let ly0 = header_h + 2;
        let lx1 = (lock_w as i32 - 5).max(lx0 + 4);
        let ly1 = (lock_h as i32 - 5).max(ly0 + 4);
        let corner = ((lx1 - lx0).min(ly1 - ly0) / 3).max(5);
        let yel = [248u8, 216, 64, 245];
        for d in 0..=corner {
            for t in 0..=1 {
                put(&mut rgba, lx0 + d, ly0 + t, yel);
                put(&mut rgba, lx0 + t, ly0 + d, yel);
                put(&mut rgba, lx1 - d, ly0 + t, yel);
                put(&mut rgba, lx1 - t, ly0 + d, yel);
                put(&mut rgba, lx0 + d, ly1 - t, yel);
                put(&mut rgba, lx0 + t, ly1 - d, yel);
                put(&mut rgba, lx1 - d, ly1 - t, yel);
                put(&mut rgba, lx1 - t, ly1 - d, yel);
            }
        }

        // Top tactical badge: dark backing pill + 5x7 text + optional 3-pip health bar.
        if !label.is_empty() {
            let text_w = (label.chars().count() as i32) * 6 - 1;
            let pips_w = if health.is_some() { 16 } else { 0 };
            let pill_w = (text_w + pips_w + 6).min(lock_w as i32 - 2);
            let px0 = ((lock_w as i32 - pill_w) / 2).max(1);
            let py0 = 1i32;
            for yy in py0..(py0 + 11) {
                for xx in px0..(px0 + pill_w) {
                    let is_border =
                        yy == py0 || yy == py0 + 10 || xx == px0 || xx == px0 + pill_w - 1;
                    let col = if is_border {
                        [96, 104, 120, 235]
                    } else {
                        [16, 18, 24, 225]
                    };
                    put(&mut rgba, xx, yy, col);
                }
            }
            let mut cx = px0 + 3;
            for ch in label.chars() {
                if cx + 5 > px0 + pill_w - pips_w - 1 {
                    break;
                }
                let rows = overlay::glyph(ch)
                    .or_else(|| overlay::glyph('?'))
                    .unwrap_or([0; 7]);
                for (r, bits) in rows.iter().enumerate() {
                    for col in 0..5 {
                        if bits & (0x10 >> col) != 0 {
                            put(&mut rgba, cx + col, py0 + 2 + r as i32, yel);
                        }
                    }
                }
                cx += 6;
            }
            if let Some(h) = health {
                let lit = h.lit();
                let [hr, hg, hb] = h.rgb();
                let pip_x0 = px0 + pill_w - 15;
                let pip_y0 = py0 + 3;
                for i in 0..HEALTH_PIPS {
                    let c = if i < lit {
                        [hr, hg, hb, 250]
                    } else {
                        [GONE[0], GONE[1], GONE[2], 220]
                    };
                    let sx = pip_x0 + (i as i32) * 4;
                    for dy in 0..5 {
                        for dx in 0..3 {
                            put(&mut rgba, sx + dx, pip_y0 + dy, c);
                        }
                    }
                }
            }
        }
        rgba
    }

    /// Render active combat FX (weapon tracers, muzzle flash, impact burst, struck ring)
    /// and rising smoke/fire plumes on crippled/wrecked units into a bounded RGBA
    /// overlay for the retained Kitty compositor (`IMAGE_ID_FX`).
    #[cfg(feature = "encode")]
    fn render_combat_fx_rgba(
        &self,
        units: &[Unit25D],
        vp: &Viewport25D,
        step: usize,
    ) -> Option<FxOverlayRgba> {
        let plume_units: Vec<&Unit25D> = units
            .iter()
            .filter(|u| u.kind == SpriteKind::Wreck || u.health == Some(Health::Crippled))
            .collect();
        if self.active_fx.is_empty() && plume_units.is_empty() {
            return None;
        }
        let vcx = (vp.width_px / 2) as i32;
        let vcy = (vp.height_px / 2) as i32;
        let gun_x = vcx;
        let gun_y = vcy - 14;

        let mut min_x = vp.width_px as i32;
        let mut max_x = 0i32;
        let mut min_y = vp.height_px as i32;
        let mut max_y = 0i32;

        if !self.active_fx.is_empty() {
            min_x = min_x.min((gun_x - 28).max(0));
            max_x = max_x.max((gun_x + 28).min(vp.width_px as i32 - 1));
            min_y = min_y.min((gun_y - 28).max(0));
            max_y = max_y.max((gun_y + 28).min(vp.height_px as i32 - 1));
        }

        for fx in &self.active_fx {
            if let CombatFxKind::Fire { target_key, .. } = &fx.kind
                && let Some(tu) = Self::find_fx_target(units, target_key.as_deref())
            {
                min_x = min_x.min(tu.screen_x - 28).max(0);
                max_x = max_x.max(tu.screen_x + 28).min(vp.width_px as i32 - 1);
                min_y = min_y.min(tu.screen_y - 36).max(0);
                max_y = max_y.max(tu.screen_y + 20).min(vp.height_px as i32 - 1);
            }
        }
        for pu in &plume_units {
            min_x = min_x.min((pu.screen_x - 22).max(0));
            max_x = max_x.max((pu.screen_x + 22).min(vp.width_px as i32 - 1));
            min_y = min_y.min((pu.screen_y - 44).max(0));
            max_y = max_y.max((pu.screen_y + 6).min(vp.height_px as i32 - 1));
        }
        if min_x > max_x || min_y > max_y {
            return None;
        }

        let cw = i32::from(vp.cell_w.max(1));
        let ch = i32::from(vp.cell_h.max(1));
        let c0 = (min_x / cw).clamp(0, i32::from(vp.cols).saturating_sub(1));
        let r0 = (min_y / ch).clamp(0, i32::from(vp.rows).saturating_sub(1));
        let c1 = ((max_x + cw) / cw).clamp(c0 + 1, i32::from(vp.cols));
        let r1 = ((max_y + ch) / ch).clamp(r0 + 1, i32::from(vp.rows));
        let cols = u16::try_from(c1 - c0).unwrap_or(1);
        let rows = u16::try_from(r1 - r0).unwrap_or(1);
        let ox = c0 * cw;
        let oy = r0 * ch;
        let fx_w = usize::from(cols) * usize::from(vp.cell_w.max(1));
        let fx_h = usize::from(rows) * usize::from(vp.cell_h.max(1));
        let mut rgba = vec![0u8; fx_w * fx_h * 4];

        let mut put = |x: i32, y: i32, col: [u8; 4]| {
            let lx = x - ox;
            let ly = y - oy;
            if lx >= 0 && lx < fx_w as i32 && ly >= 0 && ly < fx_h as i32 {
                let off = (ly as usize * fx_w + lx as usize) * 4;
                if let Some(dst) = rgba.get_mut(off..off + 4) {
                    dst.copy_from_slice(&col);
                }
            }
        };

        for pu in &plume_units {
            fx::paint_damage_plume(
                pu.screen_x,
                pu.screen_y - 14,
                24,
                step as u32,
                pu.kind == SpriteKind::Wreck,
                &mut put,
            );
        }
        Self::paint_combat_fx(&self.active_fx, units, (gun_x, gun_y), &mut put);

        Some(FxOverlayRgba {
            col_off: u16::try_from(c0).unwrap_or(0),
            row_off: u16::try_from(r0).unwrap_or(0),
            cols,
            rows,
            width_px: fx_w,
            height_px: fx_h,
            rgba,
        })
    }

    fn find_fx_target<'a>(units: &'a [Unit25D], target_key: Option<&str>) -> Option<&'a Unit25D> {
        if let Some(tk) = target_key
            && let Some(u) = units.iter().find(|u| {
                u.placement_id != PLACEMENT_UNIT_BASE
                    && (u.contact_id.as_deref() == Some(tk) || u.designator.as_deref() == Some(tk))
            })
        {
            return Some(u);
        }
        units
            .iter()
            .find(|u| u.locked)
            .or_else(|| units.iter().find(|u| u.placement_id != PLACEMENT_UNIT_BASE))
    }

    fn paint_combat_fx<F>(
        active_fx: &[CombatFx],
        units: &[Unit25D],
        (gun_x, gun_y): (i32, i32),
        put: &mut F,
    ) where
        F: FnMut(i32, i32, [u8; 4]),
    {
        for fx_item in active_fx {
            let target_xy = match &fx_item.kind {
                CombatFxKind::Fire { target_key, .. } => {
                    Self::find_fx_target(units, target_key.as_deref())
                        .map(|tu| (tu.screen_x, tu.screen_y - 14, 14))
                }
                CombatFxKind::Struck { .. } => None,
            };
            fx::paint_single_fx(fx_item, (gun_x, gun_y), target_xy, (gun_x, gun_y), put);
        }
    }

    /// Produce one tick's retained Kitty compositor command stream (`CSI ? 2026 h`
    /// … `CSI ? 2026 l`), plus the current [`Viewport25D`] geometry.
    ///
    /// Returns an empty `Vec<u8>` when nothing changed since the previous tick so
    /// stationary scenes send zero bytes and never churn terminal cell state.
    #[cfg(feature = "encode")]
    pub fn render_kitty_bytes(
        &mut self,
        frame: &Value,
        (hull_offset_mdeg, look_offset_mdeg): (i32, i32),
        (area_col, area_row, area_cols, area_rows): (u16, u16, u16, u16),
        cell: Option<CellSize>,
        step_down: bool,
    ) -> (Viewport25D, Vec<u8>) {
        self.marks.clear();
        let vp = viewport_25d(area_cols, area_rows, cell, step_down);
        let mut ops = Vec::new();

        if self.last_viewport != Some(vp) {
            ops.extend_from_slice(&self.cleanup_kitty_bytes());
            self.canvas = None;
            self.last_viewport = Some(vp);
        }

        let seated = frame.get("seated").and_then(Value::as_bool) != Some(false);
        if !seated {
            if self.last_seated != Some(false) {
                ops.extend_from_slice(&self.cleanup_kitty_bytes());
                self.last_viewport = Some(vp);
                self.last_seated = Some(false);
            }
            if ops.is_empty() {
                return (vp, Vec::new());
            }
            let mut out = Vec::with_capacity(ops.len() + 16);
            out.extend_from_slice(kitty::SYNC_BEGIN);
            out.extend_from_slice(&ops);
            out.extend_from_slice(kitty::SYNC_END);
            return (vp, out);
        }
        self.last_seated = Some(true);

        let pose = read_pose_25d(frame);
        let ego_x_cm = pose.x_cm.saturating_add(self.offset_cm.0);
        let ego_y_cm = pose.y_cm.saturating_add(self.offset_cm.1);
        let ego_moving = pose.moving || (self.offset_cm.0 != 0 || self.offset_cm.1 != 0);
        let any_contact_moving =
            frame
                .get("contacts")
                .and_then(Value::as_array)
                .is_some_and(|cs| {
                    cs.iter()
                        .any(|c| c.get("moving").and_then(Value::as_bool) == Some(true))
                });
        let step = self.anim_tick / 3;
        if ego_moving || any_contact_moving {
            self.anim_tick = self.anim_tick.wrapping_add(1);
        }
        let base_x_m = pose.x_cm as f32 * 0.01;
        let base_y_m = pose.y_cm as f32 * 0.01;
        let new_scorches = self.sync_combat_fx(frame, base_x_m, base_y_m);

        let base_col = area_col.saturating_add(vp.col_offset);
        let base_row = area_row.saturating_add(vp.row_offset);

        // 1. Ensure the oversized 2.5× terrain canvas covers the mech's current
        //    position; if within 16 px of the edge, bake a new canvas centered on
        //    the mech and ping-pong the terrain image ID.
        let needs_rebake = self
            .canvas
            .as_ref()
            .filter(|c| c.zoom_permille == self.zoom_permille)
            .and_then(|c| c.camera_window(ego_x_cm, ego_y_cm))
            .is_none();

        if needs_rebake {
            let mut new_canvas = TerrainCanvas::bake(
                &self.map,
                self.terrain.as_ref(),
                ego_x_cm,
                ego_y_cm,
                vp.width_px,
                vp.height_px,
                self.zoom_permille,
            );
            for s in &self.scorches {
                new_canvas.stamp_scorch(&self.map, self.terrain.as_ref(), s);
            }
            let old_id = self.terrain_image_id;
            let new_id = if self.terrain_uploaded && old_id == IMAGE_ID_TERRAIN_A {
                IMAGE_ID_TERRAIN_B
            } else {
                IMAGE_ID_TERRAIN_A
            };
            let png = png::encode(&new_canvas.ground_frame);
            kitty::transmit_bytes(&mut ops, &png, new_id);
            if self.terrain_uploaded && old_id != new_id {
                kitty::delete_image_bytes(&mut ops, old_id);
            }
            self.terrain_image_id = new_id;
            self.terrain_uploaded = true;
            self.last_terrain_placement = None;
            self.canvas = Some(new_canvas);
        } else {
            let mut patch_rects = Vec::new();
            if let Some(canvas) = &mut self.canvas {
                for s in &new_scorches {
                    if let Some(rect) = canvas.stamp_scorch(&self.map, self.terrain.as_ref(), s) {
                        patch_rects.push(rect);
                    }
                }
            }
            if !self.terrain_uploaded {
                if let Some(canvas) = &self.canvas {
                    let png = png::encode(&canvas.ground_frame);
                    kitty::transmit_bytes(&mut ops, &png, self.terrain_image_id);
                    self.terrain_uploaded = true;
                    self.last_terrain_placement = None;
                }
            } else {
                for (rx, ry, rw, rh) in patch_rects {
                    self.patch_terrain_rect(&mut ops, rx, ry, rw, rh);
                }
            }
        }

        let (cam_x, cam_y) = self
            .canvas
            .as_ref()
            .and_then(|c| c.camera_window(ego_x_cm, ego_y_cm))
            .unwrap_or((
                u32::try_from(vp.width_px / 2).unwrap_or(0),
                u32::try_from(vp.height_px / 2).unwrap_or(0),
            ));

        // Place the terrain ground window (`z = -100`, `placement_id = PLACEMENT_TERRAIN`)
        // only when its placement parameters (`cam_x`, `cam_y`, `image_id`, `cols`, `rows`) changed.
        let terrain_p = Placement {
            image_id: self.terrain_image_id,
            placement_id: PLACEMENT_TERRAIN,
            col: base_col,
            row: base_row,
            cols: vp.cols,
            rows: vp.rows,
            cell_x: 0,
            cell_y: 0,
            src_x: cam_x,
            src_y: cam_y,
            src_w: u32::try_from(vp.width_px).unwrap_or(640),
            src_h: u32::try_from(vp.height_px).unwrap_or(360),
            z: Z_TERRAIN,
        };
        if self.last_terrain_placement != Some(terrain_p) {
            kitty::place_bytes(&mut ops, &terrain_p);
            self.last_terrain_placement = Some(terrain_p);
        }

        // 2. Collect visible units, lazily upload needed sprite sheets
        //    (one image per `(look, PaintKey, size)`), and emit retained
        //    `a=p,i=<img_id>,p=<pid>` placements using padded source-rect shifts.
        let units = self.collect_units(
            frame,
            &pose,
            hull_offset_mdeg,
            vp.width_px,
            vp.height_px,
            step,
        );
        let mut next_placements = BTreeMap::new();
        let cw_i32 = i32::from(vp.cell_w.max(1));
        let ch_i32 = i32::from(vp.cell_h.max(1));

        for u in &units {
            let paint = PaintKey::from_kind(u.kind);
            let Some(art) = bake::iso_art(u.look) else {
                continue;
            };
            let key = SheetKey {
                art,
                paint,
                size: u.size_idx,
            };
            let img_id = key.image_id();
            if !self.uploaded_sheets.contains(&img_id) {
                let (sw, sh, rgba) = render_sheet_rgba(key);
                let png = png::encode_rgba(sw, sh, &rgba);
                kitty::transmit_bytes(&mut ops, &png, img_id);
                self.uploaded_sheets.insert(img_id);
            }

            let Some((sized, f)) = iso_size(u.look, u.size_idx)
                .and_then(|sized| sized.frame(u.facing, u.pose_col).map(|f| (sized, f)))
            else {
                continue;
            };
            let n = i32::from(sized.size);
            let top_left_x = u.screen_x - i32::from(f.anchor.0);
            let top_left_y = u.screen_y - i32::from(f.anchor.1);

            let dc = top_left_x.div_euclid(cw_i32);
            let dr = top_left_y.div_euclid(ch_i32);
            let sub_x = top_left_x.rem_euclid(cw_i32);
            let sub_y = top_left_y.rem_euclid(ch_i32);
            let total_cols = (n + sub_x + cw_i32 - 1) / cw_i32;
            let total_rows = (n + sub_y + ch_i32 - 1) / ch_i32;

            let vis_c0 = dc.max(0);
            let vis_r0 = dr.max(0);
            let vis_c1 = (dc + total_cols).min(i32::from(vp.cols));
            let vis_r1 = (dr + total_rows).min(i32::from(vp.rows));
            if vis_c1 <= vis_c0 || vis_r1 <= vis_r0 {
                continue;
            }

            let skip_cols = vis_c0 - dc;
            let skip_rows = vis_r0 - dr;
            let vis_cols = vis_c1 - vis_c0;
            let vis_rows = vis_r1 - vis_r0;

            let stride_x = n + SHEET_PAD_X as i32;
            let stride_y = n + SHEET_PAD_Y as i32;
            let origin_x = (SHEET_PAD_X as i32) + (u.pose_col as i32) * stride_x;
            let origin_y = (SHEET_PAD_Y as i32) + (u.facing as i32) * stride_y;
            let raw_src_x = origin_x - sub_x + skip_cols * cw_i32;
            let raw_src_y = origin_y - sub_y + skip_rows * ch_i32;

            let src_x = u32::try_from(raw_src_x.max(0)).unwrap_or(0);
            let src_y = u32::try_from(raw_src_y.max(0)).unwrap_or(0);
            let src_w = u32::try_from(vis_cols * cw_i32).unwrap_or(1);
            let src_h = u32::try_from(vis_rows * ch_i32).unwrap_or(1);
            let col = base_col.saturating_add(u16::try_from(vis_c0).unwrap_or(0));
            let row = base_row.saturating_add(u16::try_from(vis_r0).unwrap_or(0));
            let unit_cols = u16::try_from(vis_cols).unwrap_or(1);
            let unit_rows = u16::try_from(vis_rows).unwrap_or(1);

            let y_clamped = u.screen_y.clamp(0, vp.height_px as i32);
            let z = if u.kind == SpriteKind::Wreck {
                Z_WRECK_BASE + ((y_clamped * 24) / (vp.height_px.max(1) as i32))
            } else {
                Z_DEPTH_BASE + ((y_clamped * 46) / (vp.height_px.max(1) as i32))
            };

            let unit_p = Placement {
                image_id: img_id,
                placement_id: u.placement_id,
                col,
                row,
                cols: unit_cols,
                rows: unit_rows,
                cell_x: 0,
                cell_y: 0,
                src_x,
                src_y,
                src_w,
                src_h,
                z,
            };

            if let Some(old_p) = self.active_unit_placements.get(&u.placement_id)
                && old_p.image_id != img_id
            {
                kitty::delete_placement_bytes(&mut ops, old_p.image_id, old_p.placement_id);
            }
            if self.active_unit_placements.get(&u.placement_id) != Some(&unit_p) {
                kitty::place_bytes(&mut ops, &unit_p);
            }
            next_placements.insert(u.placement_id, unit_p);
        }

        for (&old_pid, old_p) in &self.active_unit_placements {
            if !next_placements.contains_key(&old_pid) {
                kitty::delete_placement_bytes(&mut ops, old_p.image_id, old_p.placement_id);
            }
        }
        self.active_unit_placements = next_placements;

        // 3. Compact center tactical HUD vector overlay (`z = -1`, `placement_id = PLACEMENT_HUD`).
        let hud_cols = u16::try_from(
            (128usize.div_ceil(usize::from(vp.cell_w.max(1))) & !1)
                .clamp(2, usize::from(vp.cols.max(2))),
        )
        .unwrap_or(12);
        let hud_rows = u16::try_from(
            (128usize.div_ceil(usize::from(vp.cell_h.max(1))) & !1)
                .clamp(2, usize::from(vp.rows.max(2))),
        )
        .unwrap_or(6);
        let hud_col = base_col.saturating_add(vp.cols.saturating_sub(hud_cols) / 2);
        let hud_row = base_row.saturating_add(vp.rows.saturating_sub(hud_rows) / 2);
        let hud_w = usize::from(hud_cols) * usize::from(vp.cell_w.max(1));
        let hud_h = usize::from(hud_rows) * usize::from(vp.cell_h.max(1));

        let (hud_sig, hud_rgba) = self.render_center_hud_rgba(
            hud_w,
            hud_h,
            vp.width_px,
            &pose,
            hull_offset_mdeg,
            look_offset_mdeg,
        );
        let hud_p = Placement {
            image_id: IMAGE_ID_HUD,
            placement_id: PLACEMENT_HUD,
            col: hud_col,
            row: hud_row,
            cols: hud_cols,
            rows: hud_rows,
            cell_x: 0,
            cell_y: 0,
            src_x: 0,
            src_y: 0,
            src_w: u32::try_from(hud_w).unwrap_or(128),
            src_h: u32::try_from(hud_h).unwrap_or(128),
            z: Z_HUD,
        };
        if !self.hud_uploaded
            || hud_sig != self.last_hud_signature
            || self.last_hud_placement != Some(hud_p)
        {
            let png = png::encode_rgba(hud_w, hud_h, &hud_rgba);
            kitty::transmit_bytes(&mut ops, &png, IMAGE_ID_HUD);
            kitty::place_bytes(&mut ops, &hud_p);
            self.hud_uploaded = true;
            self.last_hud_signature = hud_sig;
            self.last_hud_placement = Some(hud_p);
        }

        // 4. Optional target-lock corner bracket (`IMAGE_ID_LOCK`, `placement_id = PLACEMENT_LOCK`)
        //    with baked callsign, range, hit-odds `%`, and 3-pip health gauge.
        if let Some(lu) = units.iter().find(|u| u.locked) {
            let lock_cols = u16::try_from(
                (96usize.div_ceil(usize::from(vp.cell_w.max(1))) & !1)
                    .clamp(2, usize::from(vp.cols.max(2))),
            )
            .unwrap_or(10);
            let lock_rows = u16::try_from(
                (84usize.div_ceil(usize::from(vp.cell_h.max(1))) & !1)
                    .clamp(2, usize::from(vp.rows.max(2))),
            )
            .unwrap_or(5);
            let lock_w = usize::from(lock_cols) * usize::from(vp.cell_w.max(1));
            let lock_h = usize::from(lock_rows) * usize::from(vp.cell_h.max(1));
            let dc = (lu.screen_x / cw_i32 - i32::from(lock_cols) / 2)
                .clamp(0, i32::from(vp.cols.saturating_sub(lock_cols)));
            let dr = (lu.screen_y / ch_i32 - i32::from(lock_rows) * 2 / 3)
                .clamp(0, i32::from(vp.rows.saturating_sub(lock_rows)));
            let desig_str = lu.designator.as_deref().unwrap_or("LOCK");
            let label = match lu.percent {
                Some(pct) => format!("{desig_str} {}M {pct}%", lu.range_m),
                None => format!("{desig_str} {}M", lu.range_m),
            };
            let mut lock_sig = ((lock_w as u64) << 40)
                ^ ((lock_h as u64) << 24)
                ^ (u64::from(lu.health.map_or(0u8, |h| h.lit() as u8)) << 16);
            for b in label.bytes() {
                lock_sig = (lock_sig ^ u64::from(b)).wrapping_mul(0x0100_0000_01B3);
            }
            if !self.lock_uploaded || self.last_lock_signature != lock_sig {
                let lock_rgba = Self::render_lock_bracket_rgba(lock_w, lock_h, &label, lu.health);
                let png = png::encode_rgba(lock_w, lock_h, &lock_rgba);
                kitty::transmit_bytes(&mut ops, &png, IMAGE_ID_LOCK);
                self.lock_uploaded = true;
                self.last_lock_signature = lock_sig;
                // A re-transmit under the same image id does not refresh an
                // existing placement: re-send `a=p` below.
                self.last_lock_placement = None;
            }
            let lock_p = Placement {
                image_id: IMAGE_ID_LOCK,
                placement_id: PLACEMENT_LOCK,
                col: base_col.saturating_add(u16::try_from(dc).unwrap_or(0)),
                row: base_row.saturating_add(u16::try_from(dr).unwrap_or(0)),
                cols: lock_cols,
                rows: lock_rows,
                cell_x: 0,
                cell_y: 0,
                src_x: 0,
                src_y: 0,
                src_w: u32::try_from(lock_w).unwrap_or(96),
                src_h: u32::try_from(lock_h).unwrap_or(84),
                z: Z_HUD,
            };
            if self.last_lock_placement != Some(lock_p) {
                kitty::place_bytes(&mut ops, &lock_p);
                self.last_lock_placement = Some(lock_p);
            }
        } else if self.last_lock_placement.take().is_some() {
            kitty::delete_placement_bytes(&mut ops, IMAGE_ID_LOCK, PLACEMENT_LOCK);
        }

        // 5. Transient combat FX & rising damage plumes overlay (`IMAGE_ID_FX`, `placement_id = PLACEMENT_FX`).
        if let Some(fx) = self.render_combat_fx_rgba(&units, &vp, step) {
            let mut fx_sig = ((fx.width_px as u64) << 32) ^ (fx.height_px as u64);
            for &b in fx.rgba.iter().step_by(7) {
                fx_sig = (fx_sig ^ u64::from(b)).wrapping_mul(0x0100_0000_01B3);
            }
            let fx_p = Placement {
                image_id: IMAGE_ID_FX,
                placement_id: PLACEMENT_FX,
                col: base_col.saturating_add(fx.col_off),
                row: base_row.saturating_add(fx.row_off),
                cols: fx.cols,
                rows: fx.rows,
                cell_x: 0,
                cell_y: 0,
                src_x: 0,
                src_y: 0,
                src_w: u32::try_from(fx.width_px).unwrap_or(64),
                src_h: u32::try_from(fx.height_px).unwrap_or(64),
                z: Z_HUD,
            };
            if !self.fx_uploaded || self.last_fx_signature != fx_sig {
                let png = png::encode_rgba(fx.width_px, fx.height_px, &fx.rgba);
                kitty::transmit_bytes(&mut ops, &png, IMAGE_ID_FX);
                kitty::place_bytes(&mut ops, &fx_p);
                self.fx_uploaded = true;
                self.last_fx_signature = fx_sig;
                self.last_fx_placement = Some(fx_p);
            } else if self.last_fx_placement != Some(fx_p) {
                kitty::place_bytes(&mut ops, &fx_p);
                self.last_fx_placement = Some(fx_p);
            }
            self.step_combat_fx();
        } else if self.last_fx_placement.take().is_some() || self.fx_uploaded {
            kitty::delete_image_bytes(&mut ops, IMAGE_ID_FX);
            self.fx_uploaded = false;
            self.last_fx_signature = 0;
        }

        if ops.is_empty() {
            return (vp, Vec::new());
        }

        let mut out = Vec::with_capacity(ops.len() + 20);
        out.extend_from_slice(kitty::SYNC_BEGIN);
        out.extend_from_slice(b"\x1b7");
        out.extend_from_slice(&ops);
        out.extend_from_slice(b"\x1b8");
        out.extend_from_slice(kitty::SYNC_END);
        (vp, out)
    }

    /// Software & WASM `<canvas>` compositor (`Frame`): draws the cached `2.5×`
    /// terrain window, unit ground shadows, 3D-baked mipmapped unit sprites with
    /// 1px silhouette rims, pixel-exact tree and building occlusion via
    /// `occluder_base_y`, center hull/look heading vectors, and target-lock
    /// corner brackets.
    pub fn render_frame(
        &mut self,
        frame: &Value,
        hull_offset_mdeg: i32,
        look_offset_mdeg: i32,
        width: usize,
        height: usize,
    ) -> Frame {
        self.marks.clear();
        let mut out = Frame::new(width, height);
        let width = out.width();
        let height = out.height();
        if width == 0 || height == 0 {
            return out;
        }
        if frame.get("seated").and_then(Value::as_bool) == Some(false) {
            overlay::draw_card(&mut out, "NOT IN A COCKPIT");
            return out;
        }
        let pose = read_pose_25d(frame);
        let ego_x_cm = pose.x_cm.saturating_add(self.offset_cm.0);
        let ego_y_cm = pose.y_cm.saturating_add(self.offset_cm.1);
        let ego_moving = pose.moving || (self.offset_cm.0 != 0 || self.offset_cm.1 != 0);
        let any_contact_moving =
            frame
                .get("contacts")
                .and_then(Value::as_array)
                .is_some_and(|cs| {
                    cs.iter()
                        .any(|c| c.get("moving").and_then(Value::as_bool) == Some(true))
                });
        let step = self.anim_tick / 3;
        if ego_moving || any_contact_moving {
            self.anim_tick = self.anim_tick.wrapping_add(1);
        }
        let base_x_m = pose.x_cm as f32 * 0.01;
        let base_y_m = pose.y_cm as f32 * 0.01;
        let new_scorches = self.sync_combat_fx(frame, base_x_m, base_y_m);

        let needs_rebake = self
            .canvas
            .as_ref()
            .filter(|c| {
                c.vp_w == width && c.vp_h == height && c.zoom_permille == self.zoom_permille
            })
            .and_then(|c| c.camera_window(ego_x_cm, ego_y_cm))
            .is_none();
        if needs_rebake {
            let mut new_canvas = TerrainCanvas::bake(
                &self.map,
                self.terrain.as_ref(),
                ego_x_cm,
                ego_y_cm,
                width,
                height,
                self.zoom_permille,
            );
            for s in &self.scorches {
                new_canvas.stamp_scorch(&self.map, self.terrain.as_ref(), s);
            }
            self.canvas = Some(new_canvas);
        } else if let Some(canvas) = &mut self.canvas {
            for s in &new_scorches {
                canvas.stamp_scorch(&self.map, self.terrain.as_ref(), s);
            }
        }

        let mut units = self.collect_units(frame, &pose, hull_offset_mdeg, width, height, step);
        units.sort_by_key(|u| (u.kind != SpriteKind::Wreck, u.screen_y));

        let Some(canvas) = &self.canvas else {
            return out;
        };
        let (cam_x, cam_y) = canvas
            .camera_window(ego_x_cm, ego_y_cm)
            .unwrap_or(((width / 2) as u32, (height / 2) as u32));
        let cx0 = cam_x as usize;
        let cy0 = cam_y as usize;

        for r in 0..height {
            for c in 0..width {
                out.put(c, r, canvas.ground_frame.get(cx0 + c, cy0 + r));
            }
        }

        for u in &units {
            let Some((sized, f)) = iso_size(u.look, u.size_idx)
                .and_then(|sized| sized.frame(u.facing, u.pose_col).map(|f| (sized, f)))
            else {
                continue;
            };
            let n = usize::from(sized.size);
            let top_left_x = u.screen_x - i32::from(f.anchor.0);
            let top_left_y = u.screen_y - i32::from(f.anchor.1);
            let unit_canvas_y =
                u16::try_from((cy0 as i32 + u.screen_y).clamp(0, u16::MAX as i32)).unwrap_or(0);

            let is_occluded = |sx: usize, sy: usize| -> bool {
                canvas
                    .occluder_base_y
                    .get((cy0 + sy) * canvas.canvas_w + (cx0 + sx))
                    .copied()
                    .unwrap_or(0)
                    > unit_canvas_y
            };

            // 1. Soft ground shadow ellipse around unit anchor.
            let rx = (n as i32 * 3 / 10).max(4);
            let ry = (n as i32 / 8).max(2);
            for dy in -ry..=ry {
                let sy_i = u.screen_y + dy;
                if sy_i < 0 || sy_i >= height as i32 {
                    continue;
                }
                let sy = sy_i as usize;
                for dx in -rx..=rx {
                    let sx_i = u.screen_x + dx;
                    if sx_i < 0 || sx_i >= width as i32 {
                        continue;
                    }
                    let d = (dx * dx * 100) / (rx * rx) + (dy * dy * 100) / (ry * ry);
                    if d <= 100 {
                        let sx = sx_i as usize;
                        if !is_occluded(sx, sy) {
                            let bg = out.get(sx, sy);
                            out.put(
                                sx,
                                sy,
                                [
                                    (u16::from(bg[0]) * 55 / 100) as u8,
                                    (u16::from(bg[1]) * 55 / 100) as u8,
                                    (u16::from(bg[2]) * 55 / 100) as u8,
                                ],
                            );
                        }
                    }
                }
            }

            // 2. Opaque sprite pixels + 1px dark silhouette rim, occluded by
            //    any nearer 3D trees or building walls (`occluder_base_y > unit_canvas_y`).
            let col_kind = if u.pose_col == bake::POSE_WRECK {
                SpriteKind::Wreck
            } else {
                u.kind
            };
            for r in 0..n {
                let sy_i = top_left_y + r as i32;
                if sy_i < 0 || sy_i >= height as i32 {
                    continue;
                }
                let sy = sy_i as usize;
                for c in 0..n {
                    let sx_i = top_left_x + c as i32;
                    if sx_i < 0 || sx_i >= width as i32 {
                        continue;
                    }
                    let sx = sx_i as usize;
                    if is_occluded(sx, sy) {
                        continue;
                    }
                    let code = f.code(c as i64, r as i64);
                    if let Some(mat) = material_from_code(code) {
                        out.put(
                            sx,
                            sy,
                            material_rgb_shaded(mat, col_kind, f.shade(c as i64, r as i64)),
                        );
                    } else {
                        let adj = [(-1i64, 0i64), (1, 0), (0, -1), (0, 1)]
                            .iter()
                            .any(|&(dr, dc)| f.code(c as i64 + dc, r as i64 + dr) != 0);
                        if adj {
                            out.put(sx, sy, [12, 14, 18]);
                        }
                    }
                }
            }
        }

        // 3. Center hull (emerald) and look (gold) heading vectors.
        let hull_mdeg = (i64::from(pose.body_heading_mdeg) + i64::from(hull_offset_mdeg))
            .rem_euclid(360_000) as u32;
        let look_mdeg = (i64::from(pose.body_heading_mdeg) + i64::from(look_offset_mdeg))
            .rem_euclid(360_000) as u32;
        let vcx = (width / 2) as i32;
        let vcy = (height / 2) as i32;
        let proj = IsoProj::for_viewport_zoomed(width, self.zoom_permille);
        let vectors = [
            (hull_mdeg, 24.0f32, [90u8, 215, 115]),
            (look_mdeg, 32.0f32, [248u8, 216, 72]),
        ];
        for &(mdeg, len_m, _col) in &vectors {
            let rad = ((mdeg as f32) * 0.001).to_radians();
            let (sin_h, cos_h) = rad.det_sin_cos();
            let steps = 80i32;
            for s in 18..=steps {
                let d_m = len_m * (s as f32 / steps as f32);
                let px = vcx + (d_m * sin_h * proj.px_per_m_x).round() as i32;
                let py = vcy - (d_m * cos_h * proj.px_per_m_y).round() as i32;
                for dy in -1..=1 {
                    for dx in -1..=1 {
                        if let (Ok(ux), Ok(uy)) =
                            (usize::try_from(px + dx), usize::try_from(py + dy))
                        {
                            out.put(ux, uy, [12, 14, 18]);
                        }
                    }
                }
            }
        }
        for &(mdeg, len_m, col) in &vectors {
            let rad = ((mdeg as f32) * 0.001).to_radians();
            let (sin_h, cos_h) = rad.det_sin_cos();
            let steps = 80i32;
            for s in 18..=steps {
                let d_m = len_m * (s as f32 / steps as f32);
                let px = vcx + (d_m * sin_h * proj.px_per_m_x).round() as i32;
                let py = vcy - (d_m * cos_h * proj.px_per_m_y).round() as i32;
                for (dx, dy) in [(0, 0), (1, 0), (0, 1)] {
                    if let (Ok(ux), Ok(uy)) = (usize::try_from(px + dx), usize::try_from(py + dy)) {
                        out.put(ux, uy, col);
                    }
                }
            }
        }

        // 4. Rising FORGE3D smoke + ember plumes on wrecks & crippled units,
        //    on-unit callsign & health badges on live contacts, and target-lock
        //    bracket + readout on locked unit.
        for u in &units {
            if u.kind == SpriteKind::Wreck || u.health == Some(Health::Crippled) {
                fx::paint_damage_plume(
                    u.screen_x,
                    u.screen_y - 14,
                    24,
                    step as u32,
                    u.kind == SpriteKind::Wreck,
                    &mut |x, y, col| {
                        if let (Ok(ux), Ok(uy)) = (usize::try_from(x), usize::try_from(y)) {
                            out.put(ux, uy, fx::rgba_to_frame_rgb(col));
                        }
                    },
                );
                if u.kind == SpriteKind::Wreck {
                    continue;
                }
            }
            if u.placement_id == PLACEMENT_UNIT_BASE || u.locked {
                continue;
            }
            // Non-locked live contact badge: compact callsign + 3-pip health
            // gauge. The callsign is the party letter and the unit letter
            // (doc 32 cut CF.0), so the party sits right beside the pips in
            // the relation's colour (Q-CF-12); a row with no designator but a
            // party is labelled with the party letter alone.
            let party_label = u.party.map(String::from);
            let label = u
                .designator
                .as_deref()
                .or(party_label.as_deref())
                .unwrap_or("");
            if label.is_empty() && u.health.is_none() {
                continue;
            }
            let text_w = if label.is_empty() {
                0
            } else {
                (label.chars().count() as i64) * 6 - 1
            };
            let pips_w = if u.health.is_some() { 14 } else { 0 };
            let sep = if text_w > 0 && pips_w > 0 { 3 } else { 0 };
            let pill_w = (text_w + sep + pips_w + 4).max(10);
            let pill_x = i64::from(u.screen_x) - pill_w / 2;
            let pill_y = i64::from(u.screen_y) - 42;
            overlay::fill_rect(&mut out, pill_x, pill_y, pill_w, 9, PANEL);
            let mut cx = pill_x + 2;
            if !label.is_empty() {
                let relation_col = match u.kind {
                    SpriteKind::Hostile => HOSTILE,
                    SpriteKind::Friend => FRIEND,
                    _ => TEXT,
                };
                cx += overlay::text(&mut out, cx, pill_y + 1, label, relation_col, 1) + 2;
            }
            if let Some(h) = u.health {
                let lit = h.lit();
                let h_rgb = h.rgb();
                for i in 0..HEALTH_PIPS {
                    let c = if i < lit { h_rgb } else { GONE };
                    overlay::fill_rect(&mut out, cx + i * 4, pill_y + 2, 3, 5, c);
                }
            }
        }

        if let Some(lu) = units.iter().find(|u| u.locked) {
            let half = 32i32;
            let lx0 = lu.screen_x - half;
            let ly0 = lu.screen_y - half - 8;
            let lx1 = lu.screen_x + half;
            let ly1 = lu.screen_y + half - 8;
            let corner = 12i32;
            for d in 0..=corner {
                for t in 0..=1 {
                    for (px, py) in [
                        (lx0 + d, ly0 + t),
                        (lx0 + t, ly0 + d),
                        (lx1 - d, ly0 + t),
                        (lx1 - t, ly0 + d),
                        (lx0 + d, ly1 - t),
                        (lx0 + t, ly1 - d),
                        (lx1 - d, ly1 - t),
                        (lx1 - t, ly1 - d),
                    ] {
                        if let (Ok(ux), Ok(uy)) = (usize::try_from(px), usize::try_from(py)) {
                            out.put(ux, uy, LOCK);
                        }
                    }
                }
            }
            let desig_str = lu.designator.as_deref().unwrap_or("LOCK");
            let label = match lu.percent {
                Some(pct) => format!("{desig_str} {}M {pct}%", lu.range_m),
                None => format!("{desig_str} {}M", lu.range_m),
            };
            let text_w = (label.chars().count() as i64) * 6 - 1;
            let pips_w = if lu.health.is_some() { 15 } else { 0 };
            let pill_w = text_w + pips_w + 6;
            let pill_x = i64::from(lu.screen_x) - pill_w / 2;
            let pill_y = i64::from(ly0) - 12;
            overlay::fill_rect(&mut out, pill_x, pill_y, pill_w, 11, PANEL);
            overlay::outline_rect(&mut out, pill_x, pill_y, pill_w, 11, BORDER);
            let drawn = overlay::text(&mut out, pill_x + 3, pill_y + 2, &label, LOCK, 1);
            if let Some(h) = lu.health {
                let lit = h.lit();
                let h_rgb = h.rgb();
                let px0 = pill_x + 3 + drawn + 2;
                for i in 0..HEALTH_PIPS {
                    let c = if i < lit { h_rgb } else { GONE };
                    overlay::fill_rect(&mut out, px0 + i * 4, pill_y + 3, 3, 5, c);
                }
            }
        }

        // 5. Active combat FX (weapon tracers, muzzle flash, target impact burst, struck ring).
        if !self.active_fx.is_empty() {
            let mut put_rgb = |x: i32, y: i32, col: [u8; 4]| {
                if let (Ok(ux), Ok(uy)) = (usize::try_from(x), usize::try_from(y)) {
                    out.put(ux, uy, [col[0], col[1], col[2]]);
                }
            };
            Self::paint_combat_fx(&self.active_fx, &units, (vcx, vcy - 14), &mut put_rgb);
            self.step_combat_fx();
        }

        out
    }
}

impl Default for Iso25DPicture {
    fn default() -> Self {
        Self::new()
    }
}

impl Picture for Iso25DPicture {
    fn feeds(&self) -> &'static [&'static str] {
        &[COCKPIT_FEED, ARENA_MAP_FEED]
    }

    fn draw(&mut self, frame: &mut Frame, feeds: &dyn Feeds, look: &Look) -> bool {
        let Some(cockpit) = feeds.feed(COCKPIT_FEED) else {
            return false;
        };
        self.sync_map(feeds);
        self.offset_cm = (look.dx_cm, look.dy_cm);
        if look.zoom_permille != 0 {
            self.set_zoom_permille(look.zoom_permille);
        }
        let hull_off = i32::try_from(look.hull_offset_mdeg).unwrap_or(0);
        let look_off = i32::try_from(look.offset_mdeg).unwrap_or(0);
        *frame = self.render_frame(cockpit, hull_off, look_off, frame.width(), frame.height());
        true
    }

    fn interval(&self) -> std::time::Duration {
        BUCKET_A_INTERVAL
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use serde_json::json;

    /// The unit a cockpit frame's own `unit_type` names, drawn alone at the
    /// viewport's centre: its look's chain size and the height its still
    /// front frame stands at, pixels.
    fn own_unit(unit_type: &str, zoom_permille: u16, vp: (usize, usize)) -> (u16, f32) {
        let mut pic = Iso25DPicture::new();
        pic.set_zoom_permille(zoom_permille);
        let frame = json!({ "seated": true, "party": "B", "unit_type": unit_type });
        let pose = read_pose_25d(&frame);
        let units = pic.collect_units(&frame, &pose, 0, vp.0, vp.1, 0);
        let u = units.first().expect("the own unit");
        let (chain, height_cm) = bake::iso_chain(u.look).expect("a chain");
        let sized = chain.sizes.get(usize::from(u.size_idx)).expect("the size");
        // Drawn at its native size: the unit's metres in this frame's pixels.
        let px_per_m = f32::from(sized.size) / (chain.span_cm as f32 / 100.0);
        (sized.size, height_cm as f32 / 100.0 * px_per_m)
    }

    /// Doc 47 unit CO.10b: the wrecker is drawn from its own bake
    /// (`mc.st.wrecker`), not the `unknown` hump it drew as while lookless,
    /// and stands at its 2.5 m beside the heavy's 2.8 m.
    #[test]
    fn co10b_the_wrecker_is_drawn_from_its_own_bake() {
        let wrecker = look_index(Some("tacsim.unit.tv_wrecker"));
        assert_ne!(
            wrecker,
            look_index(None),
            "the wrecker has a look of its own"
        );
        let look = crate::look::for_unit("tacsim.unit.tv_wrecker").expect("the wrecker's look");
        assert_eq!(look.model.as_deref(), Some("mc.st.wrecker"));
        assert!(
            bake::model("mc.st.wrecker").is_some(),
            "the bake ships in the catalog"
        );
        let (chain, height_cm) = bake::iso_chain(wrecker).expect("a chain");
        assert_eq!(height_cm, 250, "the wrecker's 2.5 m");
        assert!(!chain.sizes.is_empty());
        let vp = (640, 360);
        let (_, at) = own_unit("tacsim.unit.tv_wrecker", 1000, vp);
        let (_, heavy) = own_unit("tacsim.unit.heavy_mk1", 1000, vp);
        let ratio = at / heavy;
        let truth = 250.0 / 280.0;
        assert!(
            ratio > truth * 0.75 && ratio < truth / 0.75,
            "wrecker {at:.1} px, heavy {heavy:.1} px: {ratio:.2}, not {truth:.2}"
        );
    }

    /// Doc 32 cut CF.0, Q-CF-12: the own unit is the friend colour whatever
    /// its party (here red, which drew red by team before), a contact is
    /// drawn by its `relation` (`own` and `friend` alike, `neutral` grey) and
    /// carries its `party` letter for the badge beside its pips, `None`
    /// while unclassified.
    #[test]
    fn units_are_drawn_by_relation_and_carry_their_party() {
        let mut pic = Iso25DPicture::new();
        let row = |relation: &str, party: Value, bearing: f64| {
            json!({
                "relation": relation,
                "party": party,
                "unit_type": "tacsim.unit.line_tank",
                "bearing_deg": bearing,
                "range_m": 20.0,
            })
        };
        let frame = json!({
            "seated": true,
            "party": "R",
            "unit_type": "tacsim.unit.line_tank",
            "x_cm": 50_000,
            "y_cm": 50_000,
            "contacts": [
                row("own", json!("R"), 0.0),
                row("friend", json!("G"), 90.0),
                row("hostile", json!("B"), 180.0),
                row("neutral", json!("N"), 270.0),
                row("unknown", Value::Null, 45.0),
            ],
        });
        let pose = read_pose_25d(&frame);
        let units = pic.collect_units(&frame, &pose, 0, 640, 360, 0);
        let got: Vec<_> = units.iter().map(|u| (u.kind, u.party)).collect();
        assert_eq!(
            got,
            [
                (SpriteKind::Friend, None),
                (SpriteKind::Friend, Some('R')),
                (SpriteKind::Friend, Some('G')),
                (SpriteKind::Hostile, Some('B')),
                (SpriteKind::Unknown, Some('N')),
                (SpriteKind::Unknown, None),
            ]
        );
    }

    /// **The 2.5D's size check** (doc 22 §6): a drone and a heavy on one row
    /// draw in the ratio of their heights — within one chain step (the
    /// largest, 32 to 24), the sizes being a chain — and 0.5× zoom halves a
    /// unit as it halves the ground wherever the chain has the room: not a
    /// unit on the 96 px ceiling at 1× (the walker), nor one on the 24 px
    /// floor at 0.5× (the drone).
    #[test]
    fn a_drone_and_a_heavy_stand_in_the_ratio_of_their_heights_and_half_zoom_halves() {
        let vp = (640, 360);
        let (_, heavy) = own_unit("tacsim.unit.heavy_mk1", 1000, vp);
        let (_, drone) = own_unit("tacsim.unit.drone_mk1", 1000, vp);
        let truth = 280.0 / 100.0;
        let step = 32.0 / 24.0;
        let ratio = heavy / drone;
        assert!(
            ratio > truth / step && ratio < truth * step,
            "heavy {heavy:.1} px, drone {drone:.1} px: {ratio:.2}, not {truth}"
        );
        // Every unit whose frame is inside the chain at both zooms — not on
        // the 96 px ceiling at 1x, not on the 24 px floor at 0.5x — halves.
        let proj = |zoom| IsoProj::for_viewport_zoomed(vp.0, zoom).unit_px_per_m() * 0.925;
        let mut halved = 0;
        for unit in [
            "tacsim.unit.heavy_mk1",
            "tacsim.unit.line_tank",
            "tacsim.unit.scout_mk1",
            "tacsim.unit.biped_mk1",
            "tacsim.unit.drone_mk1",
        ] {
            let (chain, _) = bake::iso_chain(look_index(Some(unit))).expect("a chain");
            if chain.needed_px(proj(1000)) > 96.0 || chain.needed_px(proj(500)) < 24.0 {
                continue;
            }
            let (full, at_full) = own_unit(unit, 1000, vp);
            let (half, at_half) = own_unit(unit, 500, vp);
            // Half, to the chain's step (56 has no half in the chain: 32).
            let ratio = at_half / at_full;
            assert!(
                (0.4..=0.6).contains(&ratio),
                "{unit}: {full} px at 1x, {half} px at 0.5x ({ratio:.2})"
            );
            halved += 1;
        }
        assert!(
            halved >= 1,
            "some unit has the room (the baked tank, heavy and scout do)"
        );
        // The old pick read neither: every unit drew 70..56 px at 1x.
        let (big, _) = own_unit("tacsim.unit.biped_mk1", 1000, vp);
        let (small, _) = own_unit("tacsim.unit.drone_mk1", 1000, vp);
        assert!(
            big >= small * 2,
            "the walker's frame {big}, the drone's {small}"
        );
    }

    /// The far row draws a unit smaller than the near row, by the depth cue.
    #[test]
    fn the_row_is_a_depth_cue_on_the_size() {
        let proj = IsoProj::for_viewport_zoomed(640, 1000);
        let tank = look_index(Some("tacsim.unit.line_tank"));
        let size = |i: u8| iso_size(tank, i).map_or(0, |s| s.size);
        assert!(
            size(pick_iso_size(tank, proj, 0, 360)) <= size(pick_iso_size(tank, proj, 360, 360))
        );
        assert_eq!(look_index(None), look_index(Some(crate::look::UNKNOWN)));
        assert_eq!(
            look_index(Some("tacsim.unit.dray")),
            look_index(None),
            "no look: unknown"
        );
    }

    #[test]
    fn software_compositor_renders_terrain_units_hud_and_occlusion() {
        let mut pic = Iso25DPicture::new();
        pic.set_map(Map::new(128, 128, 1000));
        let frame_json = json!({
            "seated": true,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 50_000,
            "y_cm": 50_000,
            "z_cm": 0,
            "heading_mdeg": 45_000,
            "speed_cms": 800,
            "lock": "RA",
            "contacts": [
                {
                    "id": "RA",
                    "class": "red",
                    "relation": "hostile",
                    "party": "R",
                    "unit_type": "tacsim.unit.line_tank",
                    "bearing_deg": 45.0,
                    "range_m": 40.0,
                    "facing": "front_left",
                    "moving": true
                }
            ]
        });
        let f1 = pic.render_frame(&frame_json, 0, 15_000, 640, 480);
        assert_eq!(f1.width(), 640);
        assert_eq!(f1.height(), 480);
        assert_ne!(f1.hash(), 0);
    }

    #[cfg(feature = "encode")]
    #[test]
    fn viewport_25d_fills_cell_box_and_scales_up_to_1280() {
        let cell = Some(CellSize {
            width: 10,
            height: 20,
        });
        let hi = viewport_25d(180, 50, cell, false);
        assert_eq!(hi.cols, 180);
        assert_eq!(hi.rows, 50);
        assert!(hi.width_px <= 1280 && hi.width_px >= 1080);
        assert!(hi.height_px <= 720);
        assert_eq!(hi.width_px, usize::from(hi.cols) * usize::from(hi.cell_w));
        assert_eq!(hi.height_px, usize::from(hi.rows) * usize::from(hi.cell_h));

        let lo = viewport_25d(180, 50, cell, true);
        assert_eq!(lo.cols, 180);
        assert_eq!(lo.rows, 50);
        assert!(lo.width_px <= 640);
        assert!(lo.height_px <= 360);
    }

    #[cfg(feature = "encode")]
    #[test]
    fn viewport_25d_clamps_adversarial_u16_max_dimensions() {
        for cell in [
            None,
            Some(CellSize {
                width: 8,
                height: 16,
            }),
            Some(CellSize {
                width: 64,
                height: 128,
            }),
        ] {
            for step_down in [false, true] {
                let vp = viewport_25d(u16::MAX, u16::MAX, cell, step_down);
                assert!(
                    vp.width_px <= 1920 && vp.height_px <= 1080,
                    "vp={vp:?} exceeded 1920x1080 cap"
                );
                assert!(vp.width_px <= MAX_WIDTH_PX && vp.height_px <= MAX_HEIGHT_PX);
                assert!(vp.width_px >= 2 && vp.height_px >= 2);
                assert!(vp.cols <= 512 && vp.rows <= 256);
            }
        }
    }

    #[cfg(feature = "encode")]
    #[test]
    fn viewport_25d_enforces_pixel_ceilings_under_hostile_dimensions_and_cells() {
        let cells = [
            None,
            Some(CellSize {
                width: 1,
                height: 1,
            }),
            Some(CellSize {
                width: 1,
                height: u16::MAX,
            }),
            Some(CellSize {
                width: u16::MAX,
                height: 1,
            }),
            Some(CellSize {
                width: 64,
                height: 6,
            }),
            Some(CellSize {
                width: 4,
                height: 128,
            }),
            Some(CellSize {
                width: 10,
                height: 20,
            }),
        ];
        let dims = [
            (0, 0),
            (1, 1),
            (400, 200),
            (641, 361),
            (4000, 2000),
            (u16::MAX, u16::MAX),
            (u16::MAX, 4),
            (4, u16::MAX),
        ];
        for (cols, rows) in dims {
            for cell in cells {
                for step_down in [false, true] {
                    let max_w = if step_down { 640 } else { MAX_WIDTH_PX };
                    let max_h = if step_down { 360 } else { MAX_HEIGHT_PX };
                    let vp = viewport_25d(cols, rows, cell, step_down);
                    assert!(
                        vp.width_px <= max_w && vp.width_px >= 2 && vp.width_px.is_multiple_of(2),
                        "cols={cols} rows={rows} cell={cell:?} step_down={step_down} -> {vp:?}"
                    );
                    assert!(
                        vp.height_px <= max_h
                            && vp.height_px >= 2
                            && vp.height_px.is_multiple_of(2),
                        "cols={cols} rows={rows} cell={cell:?} step_down={step_down} -> {vp:?}"
                    );
                    assert_eq!(vp.width_px, usize::from(vp.cols) * usize::from(vp.cell_w));
                    assert_eq!(vp.height_px, usize::from(vp.rows) * usize::from(vp.cell_h));
                }
            }
        }
    }

    #[test]
    fn terrain_canvas_bake_respects_hard_ceiling_for_oversized_viewport() {
        let map = Map::new(16, 16, 1000);
        let canvas = TerrainCanvas::bake(&map, None, 8_000, 8_000, 131_068, 87_376, 1000);
        assert!(canvas.canvas_w <= 2560, "canvas_w={}", canvas.canvas_w);
        assert!(canvas.canvas_h <= 1440, "canvas_h={}", canvas.canvas_h);
        assert_eq!(
            canvas.ground_frame.width(),
            canvas.canvas_w,
            "ground frame matches bounded canvas"
        );
        assert_eq!(canvas.ground_frame.height(), canvas.canvas_h);
        assert_eq!(
            canvas.occluder_base_y.len(),
            canvas.canvas_w * canvas.canvas_h
        );
    }
    #[cfg(feature = "encode")]
    #[test]
    fn retained_kitty_compositor_scrolls_by_translation_reuses_sheets_and_skips_idle_ticks() {
        let mut pic = Iso25DPicture::new();
        pic.set_map(Map::new(128, 128, 1000));
        let cell = Some(CellSize {
            width: 8,
            height: 16,
        });

        // Put 8 identical red line_tanks at the same depth to verify all 8 share
        // ONE uploaded sheet image via distinct `p=<pid>` placement IDs (`p=101..108`).
        let mut contacts = Vec::new();
        for i in 0..8 {
            contacts.push(json!({
                "id": format!("R{}", i + 1),
                "class": "red",
                "relation": "hostile",
                "party": "R",
                "unit_type": "tacsim.unit.line_tank",
                "bearing_deg": -35.0 + (i as f64) * 10.0,
                "range_m": 40.0,
                "facing": "front_left",
                "moving": false
            }));
        }

        let frame1 = json!({
            "seated": true,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 50_000,
            "y_cm": 50_000,
            "z_cm": 0,
            "heading_mdeg": 0,
            "speed_cms": 0,
            "contacts": contacts
        });

        let (_vp, bytes1) = pic.render_kitty_bytes(&frame1, (0, 0), (1, 2, 120, 40), cell, false);
        let s1 = String::from_utf8_lossy(&bytes1);
        assert!(s1.contains("a=t,f=100,t=d,i=100,q=1"));
        assert!(s1.contains("a=p,i=100,p=1,x="));
        assert!(s1.contains(",p=100,"));
        for pid in 101..=108 {
            assert!(
                s1.contains(&format!(",p={pid},")),
                "missing placement p={pid}"
            );
        }
        assert!(s1.contains("X=0,Y=0,"));
        // Only 2 unit sheets uploaded total: 1 for blue biped + 1 shared by all 8 red tanks!
        assert_eq!(pic.uploaded_sheets.len(), 2);

        // Stationary tick with no changes emits ZERO bytes!
        let (_vp, idle_bytes) =
            pic.render_kitty_bytes(&frame1, (0, 0), (1, 2, 120, 40), cell, false);
        assert!(idle_bytes.is_empty());

        // Moving tick: mech steps north (y_cm = 50_400). Terrain and unit sheets
        // are already uploaded, so steady-state tick emits zero terrain/sheet
        // `a=t` uploads and scrolls via `a=p,i=100,p=1` source-rect!
        let frame2 = json!({
            "seated": true,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 50_000,
            "y_cm": 50_400,
            "z_cm": 0,
            "heading_mdeg": 0,
            "speed_cms": 800,
            "contacts": [
                {
                    "id": "R1",
                    "class": "red",
                    "relation": "hostile",
                    "party": "R",
                    "unit_type": "tacsim.unit.line_tank",
                    "bearing_deg": 45,
                    "range_m": 38,
                    "facing": "front_left",
                    "moving": true
                }
            ]
        });
        let (_vp, bytes2) = pic.render_kitty_bytes(&frame2, (0, 0), (1, 2, 120, 40), cell, false);
        let s2 = String::from_utf8_lossy(&bytes2);
        assert!(!s2.contains("a=t,f=100,t=d,i=100"));
        assert!(s2.contains("a=p,i=100,p=1,x="));
        // Contacts R2..R8 left the contact list -> deleted by placement_id `p=102..108`!
        assert!(s2.contains("a=d,d=i,i="));
        assert!(s2.contains(",p=102,q=2"));
        assert!(bytes2.len() < bytes1.len() / 5);

        // Simulated eviction of a sheet image ID triggers re-upload on the next tick.
        let Some(&evicted_id) = pic.uploaded_sheets.iter().next() else {
            return;
        };
        pic.invalidate_image(evicted_id);
        let (_vp, bytes3) = pic.render_kitty_bytes(&frame2, (0, 0), (1, 2, 120, 40), cell, false);
        let s3 = String::from_utf8_lossy(&bytes3);
        assert!(s3.contains(&format!("a=t,f=100,t=d,i={evicted_id},q=1")));
    }

    #[test]
    fn dead_reckoning_badges_and_combat_fx_render_in_software_and_kitty() {
        let mut pic = Iso25DPicture::new();
        pic.set_map(Map::new(128, 128, 1000));
        let base_frame = json!({
            "seated": true,
            "t_ms": 1000,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 50_000,
            "y_cm": 50_000,
            "z_cm": 0,
            "heading_mdeg": 0,
            "speed_cms": 1200,
            "lock": "c1",
            "lock_designator": "RA",
            "lock_range_m": 45,
            "lock_percent": 68,
            "contacts": [
                {
                    "id": "c1",
                    "designator": "RA",
                    "class": "red",
                    "relation": "hostile",
                    "party": "R",
                    "health": "damaged",
                    "unit_type": "tacsim.unit.line_tank",
                    "bearing_deg": 30.0,
                    "range_m": 45.0,
                    "facing": "front_left",
                    "moving": true
                },
                {
                    "id": "c2",
                    "designator": "RB",
                    "class": "red",
                    "relation": "hostile",
                    "party": "R",
                    "health": "crippled",
                    "unit_type": "tacsim.unit.biped_mk1",
                    "bearing_deg": -25.0,
                    "range_m": 55.0,
                    "facing": "front",
                    "moving": false
                }
            ]
        });

        let f0 = pic.render_frame(&base_frame, 0, 0, 640, 480);
        pic.set_offset_cm(300, 400);
        let f_dr = pic.render_frame(&base_frame, 0, 0, 640, 480);
        // Dead-reckoned ego offset scrolls the 2.5D terrain and shifts world-anchored contacts.
        assert_ne!(f0.hash(), f_dr.hash());

        // Trigger combat FX via a new keyframe pulse carrying `hit` and `struck` notices.
        let fx_frame = json!({
            "seated": true,
            "t_ms": 2000,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 50_000,
            "y_cm": 50_000,
            "z_cm": 0,
            "heading_mdeg": 0,
            "speed_cms": 1200,
            "lock": "c1",
            "lock_designator": "RA",
            "lock_range_m": 45,
            "lock_percent": 68,
            "contacts": base_frame["contacts"],
            "notices": [
                { "kind": "hit", "contact": "c1", "designator": "RA", "weapon": "cannon" },
                { "kind": "struck", "direction": "front" }
            ]
        });
        pic.set_offset_cm(0, 0);
        let f_fx = pic.render_frame(&fx_frame, 0, 0, 640, 480);
        assert_ne!(f0.hash(), f_fx.hash());
        assert_eq!(pic.scorches.len(), 1);

        #[cfg(feature = "encode")]
        {
            let mut kpic = Iso25DPicture::new();
            kpic.set_map(Map::new(128, 128, 1000));
            let cell = Some(CellSize {
                width: 8,
                height: 16,
            });
            let _ = kpic.render_kitty_bytes(&base_frame, (0, 0), (1, 1, 80, 24), cell, false);
            let (_vp, patch_bytes) =
                kpic.render_kitty_bytes(&fx_frame, (0, 0), (1, 1, 80, 24), cell, false);
            let s_patch = String::from_utf8_lossy(&patch_bytes);
            assert!(
                s_patch.contains("a=f,f=100,t=d,i=100,r=1,x="),
                "expected Kitty a=f terrain scorch patch on hit: {s_patch}"
            );
        }
    }

    #[test]
    fn zoom_and_scifi_outpost_props_render_in_25d() {
        let mut pic = Iso25DPicture::new();
        let mut map = Map::new(32, 32, 1000);
        // Place a 6x6 Ground::Wall outpost compound so interior cells receive
        // Manufactura K4 rooftop generators/silos and perimeter cells get blast doors.
        for cy in 12..18 {
            for cx in 12..18 {
                map.set(cx, cy, Ground::Wall);
            }
        }
        pic.set_map(map);
        let frame = json!({
            "seated": true,
            "t_ms": 1000,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 15_000,
            "y_cm": 10_000,
            "z_cm": 0,
            "heading_mdeg": 0,
            "speed_cms": 0,
            "contacts": [
                {
                    "id": "c1",
                    "designator": "RA",
                    "class": "red",
                    "relation": "hostile",
                    "party": "R",
                    "unit_type": "tacsim.unit.line_tank",
                    "bearing_deg": 0.0,
                    "range_m": 40.0,
                    "facing": "front",
                    "moving": false
                }
            ]
        });

        let f_100 = pic.render_frame(&frame, 0, 0, 640, 480);
        assert!(pic.canvas.is_some());

        pic.set_zoom_permille(1500);
        assert_eq!(pic.zoom_permille(), 1500);
        let f_150 = pic.render_frame(&frame, 0, 0, 640, 480);
        assert_ne!(f_100.hash(), f_150.hash());

        pic.set_zoom_permille(500);
        assert_eq!(pic.zoom_permille(), 500);
        let f_50 = pic.render_frame(&frame, 0, 0, 640, 480);
        assert_ne!(f_100.hash(), f_50.hash());
        assert_ne!(f_150.hash(), f_50.hash());
    }

    fn encode_test_elev(w: usize, h: usize) -> Value {
        const TABLE: &[u8; 64] =
            b"ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
        let mut raw = Vec::with_capacity(w * h * 2);
        let mut last = 0i64;
        for y in 0..h {
            for x in 0..w {
                let cm = if y >= 22 {
                    ((y as i64 - 21) * 180) + ((x as i64 % 5) * 40)
                } else if y <= 6 {
                    -200
                } else {
                    ((x as i64 + y as i64) % 4) * 35
                };
                let delta = cm - last;
                last = cm;
                let mut zig = ((delta << 1) ^ (delta >> 63)) as u64;
                loop {
                    let mut b = (zig & 0x7f) as u8;
                    zig >>= 7;
                    if zig != 0 {
                        b |= 0x80;
                    }
                    raw.push(b);
                    if zig == 0 {
                        break;
                    }
                }
            }
        }
        let mut b64 = String::with_capacity(raw.len().div_ceil(3) * 4);
        let mut i = 0;
        while i < raw.len() {
            let b0 = u32::from(raw.get(i).copied().unwrap_or(0));
            let b1 = u32::from(raw.get(i + 1).copied().unwrap_or(0));
            let b2 = u32::from(raw.get(i + 2).copied().unwrap_or(0));
            let triple = (b0 << 16) | (b1 << 8) | b2;
            let rem = raw.len() - i;
            b64.push(char::from(
                TABLE
                    .get(((triple >> 18) & 0x3f) as usize)
                    .copied()
                    .unwrap_or(b'A'),
            ));
            b64.push(char::from(
                TABLE
                    .get(((triple >> 12) & 0x3f) as usize)
                    .copied()
                    .unwrap_or(b'A'),
            ));
            if rem > 1 {
                b64.push(char::from(
                    TABLE
                        .get(((triple >> 6) & 0x3f) as usize)
                        .copied()
                        .unwrap_or(b'A'),
                ));
            } else {
                b64.push('=');
            }
            if rem > 2 {
                b64.push(char::from(
                    TABLE.get((triple & 0x3f) as usize).copied().unwrap_or(b'A'),
                ));
            } else {
                b64.push('=');
            }
            i += 3;
        }
        json!({
            "encoding": "zigzag-leb128-delta",
            "unit_cm": 1,
            "data": b64,
        })
    }

    #[test]
    fn multi_biome_and_supplied_relief_render_across_all_three_views() {
        use crate::cockpit::CockpitPicture;
        use crate::overhead::OverheadPicture;
        use std::collections::HashMap;

        struct MapFeeds(HashMap<String, Value>);
        impl Feeds for MapFeeds {
            fn feed(&self, name: &str) -> Option<&Value> {
                self.0.get(name)
            }
        }

        let cockpit = json!({
            "seated": true,
            "t_ms": 1000,
            "party": "B",
            "unit_type": "tacsim.unit.biped_mk1",
            "x_cm": 16_000,
            "y_cm": 16_000,
            "z_cm": 0,
            "heading_mdeg": 45_000,
            "speed_cms": 800,
            "contacts": [
                {
                    "id": "c1",
                    "designator": "RA",
                    "class": "red",
                    "relation": "hostile",
                    "party": "R",
                    "health": "intact",
                    "unit_type": "tacsim.unit.line_tank",
                    "bearing_deg": 45.0,
                    "range_m": 45.0,
                    "facing": "front",
                    "moving": true
                }
            ]
        });

        let mut fp_hashes = Vec::new();
        let mut ov_hashes = Vec::new();
        let mut iso_hashes = Vec::new();
        let elev = encode_test_elev(32, 32);

        for (match_id, biome) in [(1, "temperate"), (2, "mars"), (3, "lunar"), (4, "ice")] {
            let map_json = json!({
                "match": match_id,
                "surface": format!("sector_{biome}"),
                "biome": biome,
                "width": 32,
                "height": 32,
                "cell_cm": 1000,
                "elev": elev,
                "legend": [
                    ["\"", "grass"],
                    ["~", "water"],
                    ["#", "wall"],
                    ["=", "road"],
                    ["t", "woods_light"],
                    ["T", "woods_heavy"]
                ],
                "rows": (0..32).map(|y| {
                    if y == 16 {
                        json!([["=", 32]])
                    } else if y == 20 {
                        json!([["\"", 10], ["~", 4], ["t", 8], ["#", 6], ["T", 4]])
                    } else {
                        json!([["\"", 32]])
                    }
                }).collect::<Vec<_>>()
            });

            let terrain = terrain_from_feed(&map_json).expect("supplied biome terrain");
            assert!(terrain.is_baked());
            let has_non_zero = (0..32)
                .flat_map(|y| (0..32).map(move |x| (x, y)))
                .any(|(x, y)| terrain.elev_cm(x, y) != 0);
            assert!(has_non_zero, "supplied relief decoded for {biome}");

            let mut feeds = MapFeeds(HashMap::new());
            feeds.0.insert(COCKPIT_FEED.to_string(), cockpit.clone());
            feeds.0.insert(ARENA_MAP_FEED.to_string(), map_json);
            let look = Look::default();

            let mut fp_pic = CockpitPicture::new();
            let mut fp_frame = Frame::new(320, 240);
            assert!(fp_pic.draw(&mut fp_frame, &feeds, &look));
            assert!(
                fp_frame.count_colours(256) <= 256,
                "{biome} first-person stays within 256-color PNG palette budget"
            );
            fp_hashes.push(fp_frame.hash());

            let mut ov_pic = OverheadPicture::new();
            let mut ov_frame = Frame::new(320, 240);
            assert!(ov_pic.draw(&mut ov_frame, &feeds, &look));
            ov_hashes.push(ov_frame.hash());

            let mut iso_pic = Iso25DPicture::new();
            let mut iso_frame = Frame::new(320, 240);
            assert!(iso_pic.draw(&mut iso_frame, &feeds, &look));
            iso_hashes.push(iso_frame.hash());
        }

        // Every biome produces distinct First-Person, Overhead, and 2.5D frames.
        for i in 0..fp_hashes.len() {
            for j in (i + 1)..fp_hashes.len() {
                assert_ne!(fp_hashes.get(i), fp_hashes.get(j));
                assert_ne!(ov_hashes.get(i), ov_hashes.get(j));
                assert_ne!(iso_hashes.get(i), iso_hashes.get(j));
            }
        }
    }

    #[test]
    fn distinct_unit_silhouettes_render_in_25d_and_first_person() {
        use crate::cockpit::CockpitPicture;
        use std::collections::HashMap;

        struct MapFeeds(HashMap<String, Value>);
        impl Feeds for MapFeeds {
            fn feed(&self, name: &str) -> Option<&Value> {
                self.0.get(name)
            }
        }

        let looks: Vec<usize> = [
            "tacsim.unit.biped_mk1",
            "tacsim.unit.line_tank",
            "tacsim.unit.scout_mk1",
            "tacsim.unit.heavy_mk1",
        ]
        .iter()
        .map(|u| look_index(Some(u)))
        .collect();
        for (i, a) in looks.iter().enumerate() {
            assert!(!looks.iter().skip(i + 1).any(|b| b == a), "four looks");
        }

        let map_json = json!({
            "surface": "tacsim.arena.mars_canyon",
            "biome": "mars",
            "width": 16,
            "height": 16,
            "cell_cm": 1000,
            "elev": encode_test_elev(16, 16),
            "legend": [["\"", "grass"]],
            "rows": (0..16).map(|_| json!([["\"", 16]])).collect::<Vec<_>>()
        });

        let unit_types = [
            "tacsim.unit.biped_mk1",
            "tacsim.unit.line_tank",
            "tacsim.unit.scout_mk1",
            "tacsim.unit.heavy_mk1",
        ];
        let mut iso_hashes = Vec::new();
        let mut fp_hashes = Vec::new();

        for ut in unit_types {
            let cockpit = json!({
                "seated": true,
                "party": "B",
                "unit_type": ut,
                "x_cm": 8_500,
                "y_cm": 5_500,
                "z_cm": 0,
                "heading_mdeg": 0,
                "speed_cms": 400,
                "contacts": [
                    {
                        "id": "RA",
                        "class": "red",
                        "relation": "hostile",
                        "party": "R",
                        "unit_type": ut,
                        "bearing_deg": 0.0,
                        "range_m": 32.0,
                        "facing": "front_right",
                        "moving": true
                    }
                ]
            });
            let mut feeds = MapFeeds(HashMap::new());
            feeds.0.insert(COCKPIT_FEED.to_string(), cockpit);
            feeds.0.insert(ARENA_MAP_FEED.to_string(), map_json.clone());
            let look = Look::default();

            let mut iso_pic = Iso25DPicture::new();
            let mut iso_frame = Frame::new(320, 240);
            assert!(iso_pic.draw(&mut iso_frame, &feeds, &look));
            iso_hashes.push(iso_frame.hash());

            let mut fp_pic = CockpitPicture::new();
            let mut fp_frame = Frame::new(320, 240);
            assert!(fp_pic.draw(&mut fp_frame, &feeds, &look));
            assert!(fp_frame.count_colours(256) <= 256);
            fp_hashes.push(fp_frame.hash());
        }

        for i in 0..unit_types.len() {
            for j in (i + 1)..unit_types.len() {
                assert_ne!(iso_hashes.get(i), iso_hashes.get(j));
                assert_ne!(fp_hashes.get(i), fp_hashes.get(j));
            }
        }
    }

    #[cfg(feature = "encode")]
    #[test]
    fn wg6_windowed_512_arena_map_and_eight_tanks_in_a_row_draw_across_all_three_views() {
        use crate::cockpit::CockpitPicture;
        use crate::overhead::OverheadPicture;
        use std::collections::HashMap;

        struct MapFeeds(HashMap<String, Value>);
        impl Feeds for MapFeeds {
            fn feed(&self, name: &str) -> Option<&Value> {
                self.0.get(name)
            }
        }

        // 256×256 window at origin_cell [128, 128] inside a 512×512 arena (`extent: [512, 512]`).
        let make_window = |ox: u32, oy: u32, biome: &str| -> Value {
            json!({
                "match": 77,
                "surface": "tacsim.arena.mega_ground",
                "biome": biome,
                "width": 256,
                "height": 256,
                "origin_cell": [ox, oy],
                "extent": [512, 512],
                "cell_cm": 1000,
                "elev": encode_test_elev(256, 256),
                "legend": [["\"", "grass"], ["=", "road"], [".", "ground"]],
                "spots": [
                    { "letter": "A", "name": "Center Hub", "cell": [256, 256] },
                    { "letter": "B", "name": "South Gate", "cell": [64, 64] }
                ],
                "rows": (0..256)
                    .map(|y| {
                        if y == 128 {
                            json!([["=", 256]])
                        } else {
                            json!([["\"", 256]])
                        }
                    })
                    .collect::<Vec<_>>()
            })
        };

        // 8 contacts in a row + own unit = 9 units sharing one model sheet (`line_tank`)
        // via distinct `p=` placements (`p=100` for own unit, `p=101..=108` for the 8 contacts).
        let contacts: Vec<Value> = (0..8)
            .map(|i| {
                let dx_m = -105.0 + (i as f64) * 30.0;
                let dy_m = 40.0;
                let range_m = (dx_m * dx_m + dy_m * dy_m).sqrt();
                let bearing_deg = (300.0 + (i as f64) * 15.0) % 360.0;
                json!({
                    "id": format!("c-{i}"),
                    "designator": format!("R{}", (b'A' + i as u8) as char),
                    "class": "red",
                    "unit_type": "tacsim.unit.line_tank",
                    "friendly": false,
                    "bearing_deg": bearing_deg,
                    "range_m": range_m,
                    "cell": [(256 + (dx_m / 10.0).round() as i64), 260],
                    "facing": "front",
                    "moving": true,
                    "health": "intact"
                })
            })
            .collect();

        let cockpit = json!({
            "match": 77,
            "seated": true,
            "team": "blue",
            "callsign": "BA",
            "unit_type": "tacsim.unit.line_tank",
            "cell": [256, 256],
            "x_cm": 256_500,
            "y_cm": 256_500,
            "z_cm": 600,
            "heading_mdeg": 0,
            "speed_cms": 800,
            "power": "online",
            "sight_m": 600,
            "contacts": contacts
        });

        let mut feeds = MapFeeds(HashMap::new());
        feeds.0.insert(COCKPIT_FEED.to_string(), cockpit);
        feeds.0.insert(
            ARENA_MAP_FEED.to_string(),
            make_window(128, 128, "temperate"),
        );
        let look = Look::default();

        // 1. First-person (`CockpitPicture`), Overhead (`OverheadPicture`), and 2.5D (`Iso25DPicture`)
        //    all render at world coordinates `(256_500, 256_500)` cm on the 512×512 map.
        let mut fp = CockpitPicture::new();
        let mut fp_frame = Frame::new(320, 200);
        assert!(fp.draw(&mut fp_frame, &feeds, &look));
        let fp_hash_center = fp_frame.hash();

        let mut ov = OverheadPicture::new();
        let mut ov_frame = Frame::new(320, 200);
        assert!(ov.draw(&mut ov_frame, &feeds, &look));
        let ov_hash_center = ov_frame.hash();

        let mut iso = Iso25DPicture::new();
        let mut iso_frame = Frame::new(320, 200);
        assert!(iso.draw(&mut iso_frame, &feeds, &look));
        let iso_hash_center = iso_frame.hash();

        // 2. Kitty retained compositor (`draw_kitty`): 8+ tanks in a row share one `SheetKey`
        //    upload for `line_tank` Red and place all 8 contacts via `p=101..=108` + own unit `p=100`.
        let mut kitty_iso = Iso25DPicture::new();
        let area = (0, 0, 80, 24);
        let cell = Some(CellSize {
            width: 8,
            height: 16,
        });
        let (_vp, bytes_1) = kitty_iso
            .draw_kitty(&feeds, &look, area, cell, false)
            .expect("first kitty tick");
        let text_1 = String::from_utf8_lossy(&bytes_1);
        assert!(text_1.contains("a=p,i=100,p=1,"), "terrain placement p=1");
        assert!(text_1.contains("p=100,"), "own unit placement p=100");
        for pid in 101..=108 {
            assert!(
                text_1.contains(&format!("p={pid},")),
                "contact placement p={pid} present"
            );
        }
        // Only two unit sheets uploaded (1 Blue for own unit + 1 Red shared by all 8 Red tanks).
        assert_eq!(kitty_iso.uploaded_sheets.len(), 2);

        // Steady-state scroll tick stays well within doc 21 §5's SSH byte budget (< 4 KiB/tick).
        let look_scroll = Look {
            dx_cm: 120,
            dy_cm: 80,
            ..Look::default()
        };
        let (_vp, bytes_2) = kitty_iso
            .draw_kitty(&feeds, &look_scroll, area, cell, false)
            .expect("second kitty tick");
        let text_2 = String::from_utf8_lossy(&bytes_2);
        assert!(
            !text_2.contains("a=t,"),
            "scrolling re-uploads zero terrain or unit sheets"
        );
        assert!(
            bytes_2.len() < 4_096,
            "steady-state tick stays well within SSH byte budget: {} B",
            bytes_2.len()
        );

        // 3. Shifting the `arena.map` window (`origin_cell: [0, 0]`) within the same match
        //    triggers a rebake in all three views while keeping contact `placement_id`s stable.
        feeds
            .0
            .insert(ARENA_MAP_FEED.to_string(), make_window(0, 0, "mars"));
        assert!(fp.draw(&mut fp_frame, &feeds, &look));
        assert_ne!(
            fp_frame.hash(),
            fp_hash_center,
            "FP rebaked on window shift"
        );
        assert!(ov.draw(&mut ov_frame, &feeds, &look));
        assert_ne!(
            ov_frame.hash(),
            ov_hash_center,
            "Overhead rebaked on window shift"
        );
        assert!(iso.draw(&mut iso_frame, &feeds, &look));
        assert_ne!(
            iso_frame.hash(),
            iso_hash_center,
            "2.5D rebaked on window shift"
        );
        let (_vp, bytes_3) = kitty_iso
            .draw_kitty(&feeds, &look, area, cell, false)
            .expect("window shift kitty tick");
        let text_3 = String::from_utf8_lossy(&bytes_3);
        assert!(
            text_3.contains("a=t,"),
            "window shift re-uploads the terrain canvas"
        );
        for pid in 101..=108 {
            assert_eq!(
                kitty_iso.contact_pids.get(&format!("c-{}", pid - 101)),
                Some(&pid),
                "contact placement_id stays stable across window shifts"
            );
        }
    }
}
