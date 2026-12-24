//! The arena cockpit as a [`Picture`] (bucket A): the `arena.cockpit` and
//! `arena.map` keyframes read into the raycaster's map, camera and sprites
//! and the overlay's inputs. This is the one place that reads those
//! frames' JSON for the picture, shared by every renderer and the fixture
//! example.
//!
//! What is drawn over the view is an [`Overlay`]: the flight HUD alone
//! (heading tape, reticle, speed bar, and since doc 21 cut G.13 the
//! overhead's inset in the top-left corner under them) by default — the
//! text cockpit of 2026-10-22 puts the doll, the weapons, the heat and the
//! contacts in terminal text under the picture, and the web's cockpit tab
//! has its own — or every instrument inside the frame, the 640x480 cockpit
//! of 2026-10-21.

use std::time::Duration;

use serde_json::Value;

use crate::Frame;
use crate::heightfield::{self, Terrain};
use crate::look::{self, Facing};
use crate::marks::ContactMarks;
use crate::overhead::{OverheadPicture, Up};
use crate::overlay::{
    self, CanopyGlass, Facet, Health, HealthMark, Heat, Hud, HudLock, LockAt, MapGlyph, MapMark,
    Section, Spot, Status, TapeMark, WeaponRow,
};
use crate::picture::{BUCKET_A_INTERVAL, Feeds, Look, Picture};
use crate::raycast::{
    Biome, Camera, EYE_HEIGHT_CM, Ground, Map, Sprite, SpriteAt, SpriteKind, SpritePose,
    project_from, render_from,
};

/// The pilot's own frame: pose, contacts, hull, weapons, heat.
pub const COCKPIT_FEED: &str = "arena.cockpit";
/// The arena's ground: the cell grid, its legend and the named spots.
pub const ARENA_MAP_FEED: &str = "arena.map";
/// The map drawn while no `arena.map` is held: open ground, big enough that
/// the eye never sees its edge.
const OPEN_MAP_CELLS: usize = 512;
/// Hard ceiling on any `arena.map` dimension (`width`, `height`, `extent`)
/// read from untrusted JSON feeds (P2-CLIENT-15).
pub const MAX_MAP_DIM: usize = 4_096;
/// Which way is up in the HUD's inset (doc 21 cut G.13): the picture's own
/// heading, so what the pilot looks at is up; [`Up::North`] is the one
/// alternative, the camera's way.
pub const INSET_UP: Up = Up::Camera;

/// What a [`CockpitPicture`] draws over the view.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum Overlay {
    /// The flight HUD: heading tape, reticle, speed bar
    /// ([`overlay::draw_hud`]), the overhead's inset under them (G.13,
    /// [`OverheadPicture::draw_inset`] at [`overlay::inset_rect`]).
    #[default]
    Hud,
    /// Every instrument in the frame: minimap, heat, weapons, the armour
    /// doll and the status strip ([`draw_instruments`]).
    Instruments,
}

/// The first-person cockpit: the held arena map drawn with relief where it
/// carries heights (the heightfield over its baked colour map, doc 21 cut
/// G.7b) and by the raycaster where it does not, the contacts as billboards,
/// its [`Overlay`] drawn into the frame.
/// Identity of a held `arena.map` frame: `(match_id, origin_cell, window_size)`.
///
/// Keying the cached map and baked relief on `(match_id, origin_cell, size)`
/// rather than `match_id` alone ensures all three views rebake when a windowed
/// `arena.map` shifts its `origin_cell` (doc 30 §7, §11 WG.6; `D-30-7`).
pub type MapStamp = (Option<i64>, (usize, usize), (usize, usize));

/// Extract the [`MapStamp`] of an optional `arena.map` feed value.
#[must_use]
pub fn map_stamp(map: Option<&Value>) -> MapStamp {
    let Some(m) = map else {
        return (None, (0, 0), (0, 0));
    };
    let match_id = m.get("match").and_then(Value::as_i64);
    let (win_w, win_h, ox, oy, _, _) = map_window_geometry(m);
    (match_id, (ox, oy), (win_w, win_h))
}

/// Extract `(win_w, win_h, ox, oy, ext_w, ext_h)` in cells from an `arena.map`
/// value, honoring `"origin_cell"` and optional `"extent"`.
fn map_window_geometry(map: &Value) -> (usize, usize, usize, usize, usize, usize) {
    let size = |key: &str| {
        map.get(key)
            .and_then(Value::as_u64)
            .and_then(|n| usize::try_from(n).ok())
            .unwrap_or(0)
    };
    let (win_w, win_h) = (size("width"), size("height"));
    let origin = map.get("origin_cell").and_then(Value::as_array);
    let ox = origin
        .and_then(|a| a.first())
        .and_then(Value::as_u64)
        .and_then(|n| usize::try_from(n).ok())
        .unwrap_or(0);
    let oy = origin
        .and_then(|a| a.get(1))
        .and_then(Value::as_u64)
        .and_then(|n| usize::try_from(n).ok())
        .unwrap_or(0);
    let extent = map.get("extent").and_then(Value::as_array);
    let ext_w = extent
        .and_then(|a| a.first())
        .and_then(Value::as_u64)
        .and_then(|n| usize::try_from(n).ok())
        .unwrap_or_else(|| ox.saturating_add(win_w))
        .max(ox.saturating_add(win_w));
    let ext_h = extent
        .and_then(|a| a.get(1))
        .and_then(Value::as_u64)
        .and_then(|n| usize::try_from(n).ok())
        .unwrap_or_else(|| oy.saturating_add(win_h))
        .max(oy.saturating_add(win_h));
    if win_w > MAX_MAP_DIM || win_h > MAX_MAP_DIM || ext_w > MAX_MAP_DIM || ext_h > MAX_MAP_DIM {
        return (0, 0, 0, 0, 0, 0);
    }
    (win_w, win_h, ox, oy, ext_w, ext_h)
}

#[derive(Debug)]
pub struct CockpitPicture {
    /// Where the last picture drew its contacts.
    pub marks: ContactMarks,
    /// What `arena` was built from: `None` before the first draw, then the
    /// held `arena.map`'s [`MapStamp`].
    built_for: Option<MapStamp>,
    /// The arena map, open ground until an `arena.map` is held.
    pub(crate) arena: Map,
    /// The same map with its heights, baked, when the feed carries them
    /// (G.7b): what the picture is drawn from then.
    pub(crate) terrain: Option<Terrain>,
    /// What is drawn over the view.
    overlay: Overlay,
    /// Draws so far: the sprites' animation clock (a moving cycle steps every
    /// [`ANIMATION_DRAWS`] draws).
    pub(crate) draws: usize,
    /// The HUD's inset (G.13): the overhead drawn small, with its own map.
    pub(crate) inset: OverheadPicture,
    /// Last observed `t_ms` so combat FX only trigger on new keyframe pulses.
    pub(crate) last_fx_t_ms: Option<i64>,
    /// Active transient combat FX (weapon tracers, muzzle flash, hit burst, struck ring).
    pub(crate) active_fx: Vec<crate::fx::CombatFx>,
    /// Sub-pulse 20 Hz contact dead-reckoning tracker.
    pub(crate) contact_tracker: crate::fx::ContactTracker,
    /// Retained Kitty compositor state for the First-Person cockpit view.
    #[cfg(feature = "encode")]
    pub(crate) kitty: crate::cockpit_kitty::CockpitKittyState,
}

/// How many draws a moving cycle's frame is held for: three at 20 Hz is a
/// step every 150 ms.
pub const ANIMATION_DRAWS: usize = 3;

impl Default for CockpitPicture {
    fn default() -> Self {
        Self::new()
    }
}

impl CockpitPicture {
    /// A cockpit picture with no map built yet, the flight HUD over it.
    #[must_use]
    pub fn new() -> CockpitPicture {
        CockpitPicture::with(Overlay::Hud)
    }

    /// A cockpit picture with `overlay` over it.
    #[must_use]
    pub fn with(overlay: Overlay) -> CockpitPicture {
        CockpitPicture {
            marks: ContactMarks::default(),
            built_for: None,
            arena: Map::new(OPEN_MAP_CELLS, OPEN_MAP_CELLS, 1000),
            terrain: None,
            overlay,
            draws: 0,
            inset: OverheadPicture::new(),
            last_fx_t_ms: None,
            active_fx: Vec::new(),
            contact_tracker: crate::fx::ContactTracker::new(),
            #[cfg(feature = "encode")]
            kitty: crate::cockpit_kitty::CockpitKittyState::new(),
        }
    }

    /// Build (or keep) the arena map from the held `arena.map`.
    pub(crate) fn ensure_map(&mut self, map: Option<&Value>) -> &Map {
        let wanted = map_stamp(map);
        let keep = self.built_for == Some(wanted) && (map.is_some() || wanted.0.is_none());
        if !keep {
            self.arena = map.map_or_else(
                || Map::new(OPEN_MAP_CELLS, OPEN_MAP_CELLS, 1000),
                map_from_feed,
            );
            // G.7b: relief where the feed carries it, baked once a map.
            self.terrain = map.and_then(terrain_from_feed);
            self.built_for = Some(wanted);
            #[cfg(feature = "encode")]
            self.kitty.invalidate_world();
        }
        &self.arena
    }
}

impl Picture for CockpitPicture {
    fn feeds(&self) -> &'static [&'static str] {
        &[COCKPIT_FEED, ARENA_MAP_FEED]
    }

    fn interval(&self) -> Duration {
        BUCKET_A_INTERVAL
    }

    fn draw(&mut self, frame: &mut Frame, feeds: &dyn Feeds, look: &Look) -> bool {
        self.marks.clear();
        let Some(cockpit) = feeds.feed(COCKPIT_FEED) else {
            return false;
        };
        // Out of the seat (the match ended, or the pilot climbed out), the
        // frame's pose is no pose: the picture says so rather than drawing
        // from the map's corner.
        if cockpit.get("seated").and_then(Value::as_bool) == Some(false) {
            overlay::draw_card(frame, "NOT IN A COCKPIT");
            return true;
        }
        let map = feeds.feed(ARENA_MAP_FEED);
        let mut cam = camera(cockpit, look);
        let base_cam = Camera {
            x_cm: num(cockpit.get("x_cm")),
            y_cm: num(cockpit.get("y_cm")),
            heading_mdeg: cam.heading_mdeg,
        };
        self.draws = self.draws.wrapping_add(1);
        let step = self.draws / ANIMATION_DRAWS;
        self.contact_tracker.step_frame(
            cockpit,
            base_cam.x_cm as f32 * 0.01,
            base_cam.y_cm as f32 * 0.01,
        );
        crate::fx::sync_combat_fx(&mut self.last_fx_t_ms, &mut self.active_fx, cockpit);
        if !self.active_fx.is_empty() {
            let (jolt_dx, _jolt_dy) = crate::fx::combat_jolt_px(&self.active_fx, 1);
            if jolt_dx != 0 {
                cam.heading_mdeg = (i64::from(cam.heading_mdeg) + i64::from(jolt_dx) * 350)
                    .rem_euclid(360_000) as u32;
            }
        }
        let sprites: Vec<Sprite> = cockpit
            .get("contacts")
            .and_then(Value::as_array)
            .into_iter()
            .flatten()
            .enumerate()
            .map(|(ci, c)| {
                let (b_deg, r_m) = self.contact_tracker.contact_bearing_range(c, ci);
                contact_sprite_at_bearing_range(c, &base_cam, step, b_deg, r_m)
            })
            .collect();
        let overlay = self.overlay;
        self.ensure_map(map);
        let arena = &self.arena;
        // G.7b: relief where the feed carries it, seen from the sim's own eye
        // for the unit; on a flat map, seen from the unit's own sensor height
        // above the ground (doc 21a `W-10`).
        let terrain = self.terrain.as_ref();
        let eye = eye_at_cam_cm(cockpit, arena, terrain, look, &cam);
        let sensor_eye = sensor_height_cm(cockpit);
        match terrain {
            Some(terrain) => heightfield::render(frame, terrain, &cam, eye, &sprites),
            None => render_from(frame, arena, &cam, sensor_eye, &sprites),
        }
        let w = frame.width();
        let h = frame.height();
        let contacts_arr = cockpit
            .get("contacts")
            .and_then(Value::as_array)
            .map(Vec::as_slice)
            .unwrap_or_default();
        // Each contact's box, as the picture drew the sprite above and magnifies it below.
        let mut drawn = Vec::new();
        for (c, sprite) in contacts_arr.iter().zip(&sprites) {
            let placed = match terrain {
                Some(t) => heightfield::project(t, &cam, eye, w, h, sprite),
                None => project_from(arena, &cam, sensor_eye, w, h, sprite),
            };
            if let Some(mut at) = placed
                && let Some(name) = c.get("designator").and_then(Value::as_str)
            {
                magnify_sprite(&mut at, (w, h), look.zoom_permille);
                drawn.push((name, at));
            }
        }
        self.marks.sprites(drawn);
        let anim_tick = self.contact_tracker.anim_tick();
        for (ci, c) in contacts_arr.iter().enumerate() {
            let (is_wreck, has_low_hp, is_crippled) = crate::fx::contact_damage_state(c);
            let show_plume = has_low_hp || ((is_wreck || is_crippled) && anim_tick > 0);
            if !show_plume {
                continue;
            }
            let (b_deg, r_m) = self.contact_tracker.contact_bearing_range(c, ci);
            let sp = contact_sprite_at_bearing_range(c, &base_cam, 0, b_deg, r_m);
            let Some(p) = (match terrain {
                Some(t) => heightfield::project(t, &cam, eye, w, h, &sp),
                None => project_from(arena, &cam, sensor_eye, w, h, &sp),
            }) else {
                continue;
            };
            if p.screenx < 0.0 || p.screenx >= w as f32 || p.height < 6.0 {
                continue;
            }
            let tx = p.screenx.round() as i32;
            let top_y = (p.bottom - p.height).round() as i32;
            let sprite_h = p.height.round() as i32;
            let w_i = w as i32;
            let h_i = h as i32;
            crate::fx::paint_damage_plume(
                tx,
                top_y,
                sprite_h,
                anim_tick,
                is_wreck,
                &mut |x, y, col| {
                    if x >= 0 && x < w_i && y >= 0 && y < h_i {
                        frame.put(x as usize, y as usize, crate::fx::rgba_to_frame_rgb(col));
                    }
                },
            );
        }
        if !self.active_fx.is_empty() {
            let gun_xy = (w as i32 / 2, (h as i32 * 6) / 7);
            let struck_xy = (w as i32 / 2, h as i32 / 2);
            let lock_id = cockpit.get("lock").and_then(Value::as_str);
            let lock_desig = cockpit.get("lock_designator").and_then(Value::as_str);
            crate::fx::draw_fx_on_frame(frame, &self.active_fx, gun_xy, struck_xy, |target_key| {
                let found = contacts_arr
                    .iter()
                    .enumerate()
                    .find(|(_, c)| {
                        let cid = c.get("id").and_then(Value::as_str);
                        let cdes = c.get("designator").and_then(Value::as_str);
                        if let Some(tk) = target_key {
                            cid == Some(tk) || cdes == Some(tk)
                        } else {
                            (lock_id.is_some() && cid == lock_id)
                                || (lock_desig.is_some() && cdes == lock_desig)
                        }
                    })
                    .or_else(|| contacts_arr.iter().enumerate().next());
                let (ci, c) = found?;
                let (b_deg, r_m) = self.contact_tracker.contact_bearing_range(c, ci);
                let sp = contact_sprite_at_bearing_range(c, &base_cam, 0, b_deg, r_m);
                let p = match terrain {
                    Some(t) => heightfield::project(t, &cam, eye, w, h, &sp)?,
                    None => project_from(arena, &cam, sensor_eye, w, h, &sp)?,
                };
                if p.screenx < 0.0 || p.screenx >= w as f32 {
                    return None;
                }
                let tx = p.screenx.round() as i32;
                let ty = (p.bottom - p.height * 0.5).round() as i32;
                let tr = (p.height * 0.35).round().clamp(8.0, 24.0) as i32;
                Some((tx, ty, tr))
            });
            if let Some((rel_mdeg, severe)) =
                crate::fx::resolve_threat_arc_mdeg(cockpit, &self.active_fx, cam.heading_mdeg)
            {
                let arc_r = (w.min(h) as i32 / 4).clamp(20, 56);
                let w_i = w as i32;
                let h_i = h as i32;
                crate::fx::draw_threat_arc(
                    w_i / 2,
                    h_i / 2,
                    arc_r,
                    rel_mdeg,
                    severe,
                    &mut |x, y, col| {
                        if x >= 0 && x < w_i && y >= 0 && y < h_i {
                            frame.put(x as usize, y as usize, crate::fx::rgba_to_frame_rgb(col));
                        }
                    },
                );
            }
            crate::fx::step_combat_fx(&mut self.active_fx);
        }
        if look.zoom_permille > 1000 {
            magnify_frame_center(frame, look.zoom_permille);
        }
        match overlay {
            // The inset first, the HUD over it (G.13): the tape, the lock's
            // readout and the speed bar are never covered.
            Overlay::Hud => {
                if let Some(rect) = overlay::inset_rect(frame) {
                    self.inset
                        .draw_inset(frame, cockpit, map, look, rect, INSET_UP);
                    self.marks.inset(&self.inset.marks, inset_box(rect));
                }
                let mut hud_model = hud(frame, arena, terrain, eye, cockpit, look, &cam);
                if self.contact_tracker.anim_tick() > 0
                    && let Some(lock) = hud_model.lock.as_mut()
                {
                    let lock_id = cockpit.get("lock").and_then(Value::as_str);
                    if let Some((ci, c)) = contacts_arr.iter().enumerate().find(|(_, c)| {
                        lock_id.is_some() && c.get("id").and_then(Value::as_str) == lock_id
                    }) {
                        lock.lead_px =
                            self.contact_tracker
                                .contact_lateral_lead_px(c, ci, cam.heading_mdeg);
                    }
                }
                overlay::draw_hud(frame, &hud_model)
            }
            // The owner's 640x480 target of 2026-10-21: minimap, heat,
            // weapons, the armour doll and the status strip, all from the
            // frame the text panes already read.
            Overlay::Instruments => draw_instruments(frame, arena, cockpit, map, &cam),
        }
        true
    }
}

/// The unit's sensor height above the ground, centimetres (doc 21a `W-10`),
/// or `None` when the frame does not name it (which the raycaster takes as
/// the stock [`EYE_HEIGHT_CM`]).
pub(crate) fn sensor_height_cm(cockpit: &Value) -> Option<i64> {
    cockpit.get("sensor_height_cm").and_then(Value::as_i64)
}

/// The eye the relief is seen from (doc 21 cut G.7b): the unit's elevation
/// plus its sensor height (the stock 1.5 m where the frame names none), as
/// the sim traces its sight; `None` for a frame with no `z_cm`, which the
/// heightfield takes as the stock eye over the ground under the camera.
fn eye_cm(cockpit: &Value) -> Option<i64> {
    cockpit
        .get("z_cm")
        .and_then(Value::as_i64)
        .map(|z| z + sensor_height_cm(cockpit).unwrap_or(i64::from(EYE_HEIGHT_CM)))
}

/// Adjust [`eye_cm`] by the ground height delta when dead-reckoning (`look.dx_cm`,
/// `look.dy_cm`) across sloped relief so the camera follows the terrain surface
/// between keyframes without burrowing into hills.
pub(crate) fn eye_at_cam_cm(
    cockpit: &Value,
    arena: &Map,
    terrain: Option<&Terrain>,
    look: &Look,
    cam: &Camera,
) -> Option<i64> {
    let base_eye = eye_cm(cockpit)?;
    if look.dx_cm == 0 && look.dy_cm == 0 {
        return Some(base_eye);
    }
    if let Some(t) = terrain {
        let cell = arena.cell_cm().max(1) as f32;
        let bx = num(cockpit.get("x_cm")) as f32 / cell;
        let by = num(cockpit.get("y_cm")) as f32 / cell;
        let cx = cam.x_cm as f32 / cell;
        let cy = cam.y_cm as f32 / cell;
        let dz_cm = ((t.height(cx, cy) - t.height(bx, by)) * cell).round() as i64;
        return Some(base_eye.saturating_add(dz_cm));
    }
    Some(base_eye)
}

/// The camera: the sim's own pose from the cockpit frame, turned and
/// dead-reckoned by the viewer's local look.
#[must_use]
pub fn camera(cockpit: &Value, look: &Look) -> Camera {
    let heading = (num(cockpit.get("heading_mdeg")) + look.offset_mdeg).rem_euclid(360_000);
    Camera {
        x_cm: num(cockpit.get("x_cm")).saturating_add(look.dx_cm),
        y_cm: num(cockpit.get("y_cm")).saturating_add(look.dy_cm),
        heading_mdeg: u32::try_from(heading).unwrap_or(0),
    }
}

/// An `arena.map` keyframe (run-length rows `[[glyph, run], …]`, the south
/// row first, a legend of `[glyph, word]`) as a raycaster map. A run with no
/// length is one cell; a run past the width is clipped; a malformed run is
/// skipped; a short row is open ground to its end. These are the rules the
/// text renderers' `mush_ansi::window_rows` reads the same rows by.
#[must_use]
pub fn map_from_feed(map: &Value) -> Map {
    let (width, height, ox, oy, ext_w, ext_h) = map_window_geometry(map);
    let cell_cm = map
        .get("cell_cm")
        .and_then(Value::as_u64)
        .and_then(|n| u32::try_from(n).ok())
        .unwrap_or(1000);
    let legend: Vec<(char, Ground)> = map
        .get("legend")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(|pair| {
            let g = pair.get(0)?.as_str()?.chars().next()?;
            let name = pair.get(1)?.as_str()?;
            Some((g, Ground::from_legend_name(name)))
        })
        .collect();
    let ground_of = |g: char| {
        legend
            .iter()
            .find(|(c, _)| *c == g)
            .map_or(Ground::Open, |(_, ground)| *ground)
    };
    let mut out = Map::new(ext_w, ext_h, cell_cm);
    let biome = map
        .get("biome")
        .and_then(Value::as_str)
        .and_then(Biome::from_name)
        .unwrap_or(Biome::Temperate);
    out.set_biome(biome);
    let rows = map.get("rows").and_then(Value::as_array);
    for y in 0..height {
        let runs = rows.and_then(|r| r.get(y)).and_then(Value::as_array);
        let mut col = 0usize;
        for run in runs.into_iter().flatten() {
            if col >= width {
                break;
            }
            let Some(pair) = run.as_array() else {
                continue;
            };
            let glyph = pair.first().map_or(' ', |v| {
                v.as_str().and_then(|s| s.chars().next()).unwrap_or('?')
            });
            let n = pair
                .get(1)
                .and_then(Value::as_u64)
                .and_then(|n| usize::try_from(n).ok())
                .unwrap_or(1);
            let end = col.saturating_add(n).min(width);
            let ground = ground_of(glyph);
            for x in col..end {
                out.set(ox + x, oy + y, ground);
            }
            col = end;
        }
        // The rest of a short row, and a missing row, is spaces.
        let rest = ground_of(' ');
        for x in col..width {
            out.set(ox + x, oy + y, rest);
        }
    }
    if width > 0 && height > 0 && (ox != 0 || oy != 0 || ext_w != width || ext_h != height) {
        let x_max = (ox + width).saturating_sub(1);
        let y_max = (oy + height).saturating_sub(1);
        for y in 0..ext_h {
            let sy = y.clamp(oy, y_max);
            for x in 0..ext_w {
                if (ox..ox + width).contains(&x) && (oy..oy + height).contains(&y) {
                    continue;
                }
                let sx = x.clamp(ox, x_max);
                let g = out.get(sx as i64, sy as i64);
                out.set(x, y, g);
            }
        }
    }
    out
}

/// **The held map with its relief** (doc 21 cut G.7b): [`map_from_feed`]'s
/// cells and the feed's `elev` — every cell's height, the south row first, as
/// zigzag-LEB128 deltas in base64 (`tacsim::match_::cockpit::elev_field`) —
/// as a [`Terrain`] with its colour map baked, seeded by the map's `surface`
/// so the same ground looks the same every match and in every client. `None`
/// for a feed with no `elev`, or one that does not decode to exactly a height
/// a cell (the raycaster draws that ground flat, as before).
#[must_use]
pub fn terrain_from_feed(map: &Value) -> Option<Terrain> {
    let seed = map
        .get("surface")
        .and_then(Value::as_str)
        .or_else(|| map.get("biome").and_then(Value::as_str))
        .unwrap_or("")
        .bytes()
        .fold(0xcbf2_9ce4_8422_2325_u64, |h, b| {
            (h ^ u64::from(b)).wrapping_mul(0x0100_0000_01b3)
        });
    let (w, h, ox, oy, ext_w, ext_h) = map_window_geometry(map);
    let cells = map_from_feed(map);
    if w == 0 || h == 0 || cells.width() == 0 || cells.height() == 0 {
        return None;
    }
    let elev = map.get("elev")?;
    if elev.get("encoding").and_then(Value::as_str) != Some("zigzag-leb128-delta") {
        return None;
    }
    let unit = elev.get("unit_cm").and_then(Value::as_i64).unwrap_or(1);
    let bytes = base64_decode(elev.get("data")?.as_str()?)?;
    let total_cells = w.checked_mul(h)?;
    let heights = decode_elev_deltas(&bytes, total_cells, 0)?;
    let mut terrain = Terrain::new(cells);
    for (i, cm) in heights.into_iter().enumerate() {
        let cm = i32::try_from(cm.saturating_mul(unit)).ok()?;
        terrain.set_elev_cm(ox + (i % w.max(1)), oy + (i / w.max(1)), cm);
    }
    if ox != 0 || oy != 0 || ext_w != w || ext_h != h {
        let x_max = (ox + w).saturating_sub(1);
        let y_max = (oy + h).saturating_sub(1);
        for y in 0..ext_h {
            let sy = y.clamp(oy, y_max);
            for x in 0..ext_w {
                if (ox..ox + w).contains(&x) && (oy..oy + h).contains(&y) {
                    continue;
                }
                let sx = x.clamp(ox, x_max);
                let cm = terrain.elev_cm(sx as i64, sy as i64);
                terrain.set_elev_cm(x, y, cm);
            }
        }
    }
    terrain.bake_window(seed, ox, oy, w, h);
    Some(terrain)
}

/// Decode `total_cells` zigzag-LEB128 elevation deltas starting from `initial`,
/// failing closed on truncated input, trailing bytes, oversized varints, or
/// signed-integer accumulation overflow (P2-CLIENT-15).
fn decode_elev_deltas(bytes: &[u8], total_cells: usize, initial: i64) -> Option<Vec<i64>> {
    // Each zigzag-LEB128 delta consumes at least one byte; reject short buffers
    // before preallocating `heights`.
    if bytes.len() < total_cells {
        return None;
    }
    let mut heights = Vec::with_capacity(total_cells);
    let (mut at, mut last) = (0usize, initial);
    while heights.len() < total_cells {
        let (mut zig, mut shift) = (0u64, 0u32);
        loop {
            let b = *bytes.get(at)?;
            at += 1;
            zig |= u64::from(b & 0x7f) << shift;
            if b & 0x80 == 0 {
                break;
            }
            shift += 7;
            if shift > 35 {
                return None;
            }
        }
        let delta = (zig >> 1) as i64 ^ -((zig & 1) as i64);
        last = last.checked_add(delta)?;
        heights.push(last);
    }
    if at != bytes.len() {
        return None;
    }
    Some(heights)
}

/// Standard base64 (padding optional) to bytes; `None` for anything else.
fn base64_decode(text: &str) -> Option<Vec<u8>> {
    let value = |c: u8| -> Option<u32> {
        Some(u32::from(match c {
            b'A'..=b'Z' => c - b'A',
            b'a'..=b'z' => c - b'a' + 26,
            b'0'..=b'9' => c - b'0' + 52,
            b'+' => 62,
            b'/' => 63,
            _ => return None,
        }))
    };
    let body = text.trim_end_matches('=');
    let mut out = Vec::with_capacity((body.len() / 4).saturating_mul(3).saturating_add(3));
    let (mut acc, mut bits) = (0u32, 0u32);
    for c in body.bytes() {
        acc = (acc << 6) | value(c)?;
        bits += 6;
        if bits >= 8 {
            bits -= 8;
            out.push((acc >> bits) as u8);
            acc &= (1 << bits) - 1;
        }
    }
    Some(out)
}

/// How a contact is drawn (doc 32 cut CF.0, Q-CF-12): a wreck, or by the
/// viewer's relation to it — the row's `relation`, `own` and `friend` in the
/// friend colour, `hostile` in the hostile one, `neutral`, `unknown` (or a
/// row with no word) grey. Never by its party: the party is the letter
/// beside its health gauge ([`contact_party`]).
#[must_use]
pub fn contact_kind(c: &Value) -> SpriteKind {
    if c.get("reads_dead").and_then(Value::as_bool) == Some(true) {
        return SpriteKind::Wreck;
    }
    match c.get("relation").and_then(Value::as_str) {
        Some("own" | "friend") => SpriteKind::Friend,
        Some("hostile") => SpriteKind::Hostile,
        _ => SpriteKind::Unknown,
    }
}

/// **A contact's party letter** (doc 32 cut CF.0, Q-CF-12): the row's
/// `party`, a one-letter string, or `None` while the contact is unclassified
/// (`null`) or the row has none. Drawn beside the health gauge so parties
/// stay distinct inside one relation colour.
#[must_use]
pub fn contact_party(c: &Value) -> Option<char> {
    let s = c.get("party").and_then(Value::as_str)?;
    let mut chars = s.chars();
    let letter = chars.next()?;
    (chars.next().is_none() && letter.is_ascii_alphabetic()).then(|| letter.to_ascii_uppercase())
}

/// A contact as the sprite the picture draws it as: placed by bearing and
/// range from `cam`, in its type's look (doc 22 cut U.3) — the contact's
/// `unit_type` (known from classification, D-22-5) names it, an unclassified
/// contact is drawn with the [`look::UNKNOWN`] look; the face it shows is its
/// `aspect`, it plays its moving cycle while `moving`, at animation `step`. A
/// type whose look has no sheet (or that has no look) is the silhouette. The
/// HUD boxes the lock with the same sprite, so its box is the drawn one's —
/// the sheet's size, not the silhouette's (doc 21a `X-03`).
pub(crate) fn contact_sprite(c: &Value, cam: &Camera, step: usize) -> Sprite {
    contact_sprite_at_bearing_range(
        c,
        cam,
        step,
        c.get("bearing_deg").and_then(Value::as_f64).unwrap_or(0.0),
        c.get("range_m").and_then(Value::as_f64).unwrap_or(0.0),
    )
}

pub(crate) fn contact_sprite_at_bearing_range(
    c: &Value,
    cam: &Camera,
    step: usize,
    bearing_deg: f64,
    range_m: f64,
) -> Sprite {
    let kind = contact_kind(c);
    let look = match c.get("unit_type").and_then(Value::as_str) {
        Some(unit) => look::for_unit(unit),
        None if kind == SpriteKind::Unknown => look::unknown(),
        None => None,
    };
    let facing_word = c
        .get("facing")
        .or_else(|| c.get("aspect"))
        .and_then(Value::as_str)
        .unwrap_or("front");
    let pose = look.and_then(|l| {
        SpritePose::of_look(
            l,
            Facing::from_aspect(facing_word),
            c.get("moving").and_then(Value::as_bool) == Some(true),
            step,
        )
    });
    Sprite {
        pose,
        ..Sprite::at_bearing(cam, bearing_deg, range_m, kind)
    }
}

/// The frame's contacts as sprites, each as `contact_sprite` makes it.
#[must_use]
pub fn contacts_as_sprites(cockpit: &Value, cam: &Camera, step: usize) -> Vec<Sprite> {
    cockpit
        .get("contacts")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .map(|c| contact_sprite(c, cam, step))
        .collect()
}

/// **A contact's health word as the gauge it draws** (doc 21 cut G.14): the
/// row's `health`, which the sim writes only on a row it holds a reading of
/// (`null` on an unidentified return and on a classified one never close
/// enough for a look); a `wreck` draws no gauge, being drawn as a wreck.
#[must_use]
pub fn contact_health(c: &Value) -> Option<Health> {
    if contact_kind(c) == SpriteKind::Wreck {
        return None;
    }
    Health::from_word(c.get("health").and_then(Value::as_str))
}

/// The flight HUD's inputs: the camera's heading, the hull's (the sim's
/// turned by the helm's prediction) and an ordered one from `look`, the
/// speed, the contacts for the tape, the health gauges over the identified
/// contacts in view (G.14), and the lock placed in the picture as
/// the picture drew it — boxed where it stands, an arrow at the top or
/// bottom edge it lies clear over, or off a side. The picture
/// is the heightfield's over `terrain` from the eye at `eye_cm` where the
/// map carries relief (doc 21 cut G.7b; both as [`heightfield::render`]
/// took them), else the raycaster's over flat `arena`; the lock is projected
/// by whichever drew it, so its box lands on the sprite (doc 21a `X-03`).
#[must_use]
pub fn hud(
    frame: &Frame,
    arena: &Map,
    terrain: Option<&Terrain>,
    eye_cm: Option<i64>,
    cockpit: &Value,
    look: &Look,
    cam: &Camera,
) -> Hud {
    let heading = num(cockpit.get("heading_mdeg"));
    let contacts = cockpit
        .get("contacts")
        .and_then(Value::as_array)
        .map(Vec::as_slice)
        .unwrap_or_default();
    let bearing = |c: &Value| c.get("bearing_deg").and_then(Value::as_f64).unwrap_or(0.0);
    let marks = contacts
        .iter()
        .map(|c| TapeMark {
            bearing_mdeg: (bearing(c) * 1_000.0).round() as i64,
            kind: contact_kind(c),
        })
        .collect();
    let (w, h) = (frame.width(), frame.height());
    // A contact placed as the picture draws it — its type's sheet gives its
    // size; the step picks the moving cycle's frame, never the size — by
    // whichever of the heightfield and the raycaster drew the view, so the
    // lock's box and a health gauge land on the drawn sprite.
    let sensor_eye = sensor_height_cm(cockpit);
    let base_cam = Camera {
        x_cm: num(cockpit.get("x_cm")),
        y_cm: num(cockpit.get("y_cm")),
        heading_mdeg: cam.heading_mdeg,
    };
    let place = |c: &Value| {
        let sprite = contact_sprite(c, &base_cam, 0);
        let mut proj = match terrain {
            Some(terrain) => heightfield::project(terrain, cam, eye_cm, w, h, &sprite),
            None => project_from(arena, cam, sensor_eye, w, h, &sprite),
        }?;
        magnify_sprite(&mut proj, (w, h), look.zoom_permille);
        Some(proj)
    };
    // G.14: a gauge over each contact in the view's columns with any of its
    // sprite in the view, where the frame gives a word for it.
    let health = contacts
        .iter()
        .filter_map(|c| {
            let health = contact_health(c)?;
            let p = place(c)?;
            let top = p.bottom - p.height;
            let in_view =
                p.screenx >= 0.0 && p.screenx < w as f32 && p.bottom >= 0.0 && top < h as f32;
            in_view.then_some(HealthMark {
                x: p.screenx as i64,
                top: top as i64,
                health,
                party: contact_party(c),
                kind: contact_kind(c),
            })
        })
        .collect();
    let lock_id = cockpit.get("lock").and_then(Value::as_str);
    let lock = contacts
        .iter()
        .find(|c| lock_id.is_some() && c.get("id").and_then(Value::as_str) == lock_id)
        .map(|c| {
            let range_m = c.get("range_m").and_then(Value::as_f64).unwrap_or(0.0);
            let placed = place(c);
            let at = match placed {
                // In the view's columns: boxed where it stands — or, its
                // whole box over the top edge or under the bottom (close
                // by, up a crest or down a steep slope, where the relief
                // puts it), an arrow at that edge in its column, so the
                // readout is never lost with the box.
                Some(p) if p.screenx >= 0.0 && p.screenx < w as f32 => {
                    let top = p.bottom - p.height;
                    if p.bottom < 0.0 {
                        LockAt::Beyond(p.screenx as i64, -1)
                    } else if top >= h as f32 {
                        LockAt::Beyond(p.screenx as i64, 1)
                    } else {
                        LockAt::Box(
                            (p.screenx - p.width / 2.0) as i64,
                            top as i64,
                            p.width.ceil() as i64,
                            p.height.ceil() as i64,
                        )
                    }
                }
                _ => {
                    let rel = (bearing(c) * 1_000.0).round() as i64 - i64::from(cam.heading_mdeg);
                    LockAt::Off(if (rel + 180_000).rem_euclid(360_000) < 180_000 {
                        -1
                    } else {
                        1
                    })
                }
            };
            HudLock {
                designator: cockpit
                    .get("lock_designator")
                    .and_then(Value::as_str)
                    .or_else(|| c.get("designator").and_then(Value::as_str))
                    .unwrap_or("?")
                    .to_string(),
                range_m: cockpit
                    .get("lock_range_m")
                    .and_then(Value::as_i64)
                    .unwrap_or(range_m.round() as i64),
                percent: cockpit.get("lock_percent").and_then(Value::as_i64),
                at,
                lead_px: 0,
            }
        });
    Hud {
        heading_mdeg: i64::from(cam.heading_mdeg),
        hull_mdeg: (heading + look.hull_offset_mdeg).rem_euclid(360_000),
        ordered_mdeg: look.ordered_mdeg,
        speed_kph: num(cockpit.get("speed_kph")),
        marks,
        lock,
        health,
        zoom_permille: look.zoom_permille,
    }
}

/// Where [`magnify_frame_center`] moves a sprite placed in a `w` by `h` picture.
fn magnify_sprite(at: &mut SpriteAt, (w, h): (usize, usize), zoom_permille: u16) {
    if zoom_permille > 1000 {
        let zf = f32::from(zoom_permille.clamp(1000, 2000)) * 0.001;
        let cx = w as f32 * 0.5;
        let cy = h as f32 * 0.5;
        at.screenx = cx + (at.screenx - cx) * zf;
        at.bottom = cy + (at.bottom - cy) * zf;
        at.width *= zf;
        at.height *= zf;
    }
}

/// The HUD's inset as a box: [`overlay::inset_rect`] gives its corner and its side.
pub(crate) fn inset_box((x, y, side): (i64, i64, usize)) -> (i64, i64, i64, i64) {
    (x, y, side as i64, side as i64)
}

fn magnify_frame_center(frame: &mut Frame, zoom_permille: u16) {
    if zoom_permille <= 1000 {
        return;
    }
    let z = i64::from(zoom_permille.clamp(1000, 2000));
    let w = frame.width();
    let h = frame.height();
    let src = frame.clone();
    let cx = w as i64 / 2;
    let cy = h as i64 / 2;
    for y in 0..h {
        let sy = (cy + ((y as i64 - cy) * 1000) / z).clamp(0, h.saturating_sub(1) as i64) as usize;
        for x in 0..w {
            let sx =
                (cx + ((x as i64 - cx) * 1000) / z).clamp(0, w.saturating_sub(1) as i64) as usize;
            frame.put(x, y, src.get(sx, sy));
        }
    }
}

fn num(v: Option<&Value>) -> i64 {
    v.and_then(Value::as_i64).unwrap_or(0)
}

fn cell_of(v: Option<&Value>) -> Option<(i64, i64)> {
    let pair = v?.as_array()?;
    Some((pair.first()?.as_i64()?, pair.get(1)?.as_i64()?))
}

/// The frame's `sections` as the doll's and the legend's inputs (doc 21 cut
/// G.6a shares it with the doll picture).
#[must_use]
pub fn sections_from(cockpit: &Value) -> Vec<Section> {
    cockpit
        .get("sections")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .map(|sec| Section {
            id: sec
                .get("id")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .to_string(),
            condition: sec
                .get("condition")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .to_string(),
            internals: num(sec.get("internals")),
            internals_max: num(sec.get("internals_max")),
            facets: sec
                .get("facets")
                .and_then(Value::as_array)
                .into_iter()
                .flatten()
                .map(|f| Facet {
                    id: f
                        .get("id")
                        .and_then(Value::as_str)
                        .unwrap_or("?")
                        .to_string(),
                    armor: num(f.get("armor")),
                    armor_max: num(f.get("armor_max")),
                })
                .collect(),
        })
        .collect()
}

/// Build the [`CanopyGlass`] overlay inputs from a held `arena.cockpit` frame
/// and the camera's signed look offset (`look_mdeg`).
#[must_use]
pub fn canopy_glass_from(cockpit: &Value, look_mdeg: i64) -> CanopyGlass {
    canopy_glass_from_with_zoom(cockpit, look_mdeg, 1000)
}

/// Build the [`CanopyGlass`] overlay inputs from a held `arena.cockpit` frame,
/// the camera's signed look offset (`look_mdeg`), and the optical gunner scope
/// magnification (`zoom_permille`).
#[must_use]
pub fn canopy_glass_from_with_zoom(
    cockpit: &Value,
    look_mdeg: i64,
    zoom_permille: u16,
) -> CanopyGlass {
    let sections = sections_from(cockpit);
    let wreck = cockpit.get("wreck").and_then(Value::as_bool) == Some(true);
    let mut has_damaged = false;
    let mut has_destroyed = false;
    let mut low_core = false;
    let mut low_armour = false;
    let mut total_hp = 0i64;
    let mut total_max = 0i64;
    for sec in &sections {
        if sec.condition == "destroyed" {
            has_destroyed = true;
        } else if sec.condition != "intact" {
            has_damaged = true;
        }
        if sec.internals_max > 0 {
            total_max += sec.internals_max;
            if sec.condition != "destroyed" {
                total_hp += sec.internals.clamp(0, sec.internals_max);
            }
        }
        if sec.internals_max > 0
            && matches!(sec.id.as_str(), "hull" | "turret" | "head" | "torso")
            && sec.internals * 10 < sec.internals_max * 6
        {
            low_core = true;
        }
        for f in &sec.facets {
            if f.armor_max > 0 {
                total_max += f.armor_max;
                total_hp += f.armor.clamp(0, f.armor_max);
                if f.armor * 100 < f.armor_max * 65 {
                    low_armour = true;
                }
            }
        }
    }
    let damage = if wreck || has_destroyed || low_core {
        2
    } else if has_damaged || low_armour {
        1
    } else {
        0
    };
    let hull_pct = if wreck {
        0
    } else if total_max > 0 {
        u8::try_from(((total_hp.clamp(0, total_max) * 100) / total_max).clamp(0, 100))
            .unwrap_or(100)
    } else {
        100
    };
    let heat_obj = cockpit.get("heat").filter(|h| !h.is_null());
    let overheated = heat_obj
        .and_then(|h| h.get("overheated"))
        .and_then(Value::as_bool)
        == Some(true);
    let heat_pct = heat_obj.and_then(|h| {
        let max = num(h.get("max"));
        (max > 0).then(|| {
            let cur = num(h.get("heat")).clamp(0, max);
            u8::try_from((cur * 100) / max).unwrap_or(0)
        })
    });
    let weapon_pips: Vec<(bool, u8)> = cockpit
        .get("weapons")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .take(4)
        .map(|w| {
            let ready = w.get("ready").and_then(Value::as_bool) == Some(true);
            let rounds = w.get("rounds").and_then(Value::as_i64).unwrap_or(1);
            let rounds_max = w.get("rounds_max").and_then(Value::as_i64).unwrap_or(0);
            let ready_in_ms = w
                .get("ready_in_ms")
                .and_then(Value::as_i64)
                .unwrap_or(0)
                .max(0);
            let cd_ms = w
                .get("cooldown_ms")
                .or_else(|| w.get("cycle_ms"))
                .and_then(Value::as_i64)
                .unwrap_or(3_000)
                .max(500);
            let has_ammo = rounds_max <= 0 || rounds > 0;
            let fill_pct = if !has_ammo {
                0
            } else if ready || ready_in_ms == 0 {
                100
            } else {
                u8::try_from((((cd_ms - ready_in_ms.min(cd_ms)) * 100) / cd_ms).clamp(10, 95))
                    .unwrap_or(50)
            };
            (ready && has_ammo, fill_pct)
        })
        .collect();
    CanopyGlass {
        look_mdeg,
        power_on: cockpit.get("power").and_then(Value::as_str) != Some("off"),
        weapons_free: cockpit.get("weapons_free").and_then(Value::as_bool) != Some(false),
        lock_designator: cockpit
            .get("lock_designator")
            .and_then(Value::as_str)
            .map(str::to_string),
        damage,
        hull_pct,
        heat_pct,
        overheated,
        weapon_pips,
        zoom_permille,
    }
}

/// Draw the cockpit canopy glass overlay directly onto `frame` from `cockpit`
/// and `look_mdeg`.
pub fn draw_canopy_glass(frame: &mut Frame, cockpit: &Value, look_mdeg: i64) {
    overlay::draw_canopy_glass(frame, &canopy_glass_from(cockpit, look_mdeg));
}

/// Draw the cockpit canopy glass overlay directly onto `frame` from `cockpit`,
/// `look_mdeg`, and `zoom_permille`.
pub fn draw_canopy_glass_with_zoom(
    frame: &mut Frame,
    cockpit: &Value,
    look_mdeg: i64,
    zoom_permille: u16,
) {
    overlay::draw_canopy_glass(
        frame,
        &canopy_glass_from_with_zoom(cockpit, look_mdeg, zoom_permille),
    );
}

/// **The campaign layer an IC field's cockpit frame carries** (doc 32 cut
/// CF.4; Q-CF-48, Q-CF-50): `campaign.marks` (`[x, y, glyph]`) in order, then
/// each `ground` row's glyph at its cell — the same list, in the same order,
/// the TUI's and the web's cockpit maps draw. Empty on a simulator frame.
#[must_use]
pub fn campaign_glyphs(cockpit: &Value) -> Vec<MapGlyph> {
    let one = |v: Option<&Value>| {
        let s = v?.as_str()?;
        let mut chars = s.chars();
        match (chars.next(), chars.next()) {
            (Some(c), None) if !c.is_control() => Some(c),
            _ => None,
        }
    };
    let marks = cockpit
        .pointer("/campaign/marks")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(|mark| {
            let row = mark.as_array()?;
            Some(MapGlyph {
                cell: (row.first()?.as_i64()?, row.get(1)?.as_i64()?),
                glyph: one(row.get(2))?,
            })
        });
    let ground = cockpit
        .get("ground")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(|row| {
            Some(MapGlyph {
                cell: cell_of(row.get("cell"))?,
                glyph: one(row.get("glyph"))?,
            })
        });
    marks.chain(ground).collect()
}

/// Draw the instruments over a rendered frame from the cockpit keyframe and
/// the held `arena.map` (for its named spots): minimap, heat, weapons, the
/// armour doll and the status strip.
pub fn draw_instruments(
    frame: &mut Frame,
    arena: &Map,
    cockpit: &Value,
    map: Option<&Value>,
    cam: &Camera,
) {
    // The minimap.
    let marks: Vec<MapMark> = cockpit
        .get("contacts")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(|c| {
            Some(MapMark {
                cell: cell_of(c.get("cell"))?,
                kind: contact_kind(c),
            })
        })
        .collect();
    let spots: Vec<Spot> = map
        .and_then(|m| m.get("spots"))
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .filter_map(|spot| {
            Some(Spot {
                cell: cell_of(spot.get("cell"))?,
                letter: spot.get("letter")?.as_str()?.chars().next()?,
            })
        })
        .collect();
    let cell = i64::from(arena.cell_cm().max(1));
    let you = cell_of(cockpit.get("cell")).unwrap_or((cam.x_cm / cell, cam.y_cm / cell));
    overlay::draw_minimap_with(
        frame,
        arena,
        (you, cam.heading_mdeg),
        &marks,
        &spots,
        &campaign_glyphs(cockpit),
    );

    // Heat: the stock tanks on dev2 carry no heat model (`heat` is null), so
    // the gauge is drawn empty with a dash rather than left out.
    let heat = cockpit.get("heat").filter(|h| !h.is_null());
    overlay::draw_heat(
        frame,
        &Heat {
            heat: num(heat.and_then(|h| h.get("heat"))),
            max: num(heat.and_then(|h| h.get("max"))),
            overheated: heat
                .and_then(|h| h.get("overheated"))
                .and_then(Value::as_bool)
                == Some(true),
        },
    );

    // Weapons.
    let rows: Vec<WeaponRow> = cockpit
        .get("weapons")
        .and_then(Value::as_array)
        .into_iter()
        .flatten()
        .map(|w| WeaponRow {
            name: w
                .get("id")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .to_string(),
            ready: w.get("ready").and_then(Value::as_bool) == Some(true),
            ready_in_ms: num(w.get("ready_in_ms")),
            rounds: num(w.get("rounds")),
            rounds_max: num(w.get("rounds_max")),
            percent: w.get("percent").and_then(Value::as_u64),
        })
        .collect();
    overlay::draw_weapons(frame, &rows);

    // The doll.
    let sections = sections_from(cockpit);
    let doll = cockpit
        .get("unit_type")
        .and_then(Value::as_str)
        .and_then(crate::look::for_unit)
        .and_then(|look| look.doll.as_ref());
    let condition = doll
        .map(|d| d.condition(cockpit.get("sections").unwrap_or(&Value::Null)))
        .unwrap_or_default();
    overlay::draw_doll(frame, doll.map(|d| (d, condition.as_slice())), &sections);

    // The status strip.
    let lock = cockpit
        .get("lock_designator")
        .and_then(Value::as_str)
        .map(|who| (who.to_string(), num(cockpit.get("lock_range_m"))));
    overlay::draw_status(
        frame,
        &Status {
            callsign: cockpit
                .get("callsign")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .to_string(),
            speed_kph: num(cockpit.get("speed_kph")),
            heading_deg: i64::from(cam.heading_mdeg / 1_000),
            lock,
            power: cockpit
                .get("power")
                .and_then(Value::as_str)
                .unwrap_or("?")
                .to_string(),
        },
    );
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::raycast::{project, render};

    const COCKPIT: &str = include_str!("../../../web/src/lib/fixtures/cockpit/cockpit_frame.json");
    const MAP: &str = include_str!("../../../web/src/lib/fixtures/cockpit/arena_map.json");

    fn parsed(text: &str) -> Value {
        let parsed = serde_json::from_str::<Value>(text);
        assert!(parsed.is_ok(), "fixture: {parsed:?}");
        parsed.unwrap_or_default()
    }

    /// **Doc 32 cut CF.4** (Q-CF-48): the shared `field_frame.json` — keys held to
    /// the server's by the tacsim gate — gives the map window its campaign layer:
    /// every `campaign.marks` entry then every `ground` row, the order the TUI
    /// and the web draw; the window draws them (the crate's square in its own
    /// colour at its cell); a simulator frame has none and draws as before.
    #[test]
    fn cf4_the_map_window_draws_the_campaign_layer() {
        let field = parsed(include_str!(
            "../../../web/src/lib/fixtures/cockpit/field_frame.json"
        ));
        let glyphs = campaign_glyphs(&field);
        let drawn: Vec<char> = glyphs.iter().map(|mark| mark.glyph).collect();
        assert_eq!(drawn, ['D', '#', '#', '#', '3', '%', '&', '&']);
        assert_eq!(glyphs.last().map(|mark| mark.cell), Some((9, 4)));
        assert!(campaign_glyphs(&parsed(COCKPIT)).is_empty());
        let map = map_from_feed(&parsed(MAP));
        let mut with = Frame::new(320, 220);
        let mut without = Frame::new(320, 220);
        let mark = |kind| MapMark {
            cell: (36, 14),
            kind,
        };
        let marks = [mark(SpriteKind::Hostile)];
        overlay::draw_minimap_with(&mut with, &map, ((6, 4), 0), &marks, &[], &glyphs);
        overlay::draw_minimap_with(&mut without, &map, ((6, 4), 0), &marks, &[], &[]);
        assert!(with != without, "the campaign layer is drawn");
        let mut plain = Frame::new(320, 220);
        overlay::draw_minimap(&mut plain, &map, (6, 4), 0, &marks, &[]);
        assert!(plain == without, "no campaign layer, the minimap as before");
        let crate_rgb = [180, 140, 90];
        let found =
            (0..with.height()).any(|y| (0..with.width()).any(|x| with.get(x, y) == crate_rgb));
        assert!(found, "the crate's square, in its color");
    }

    #[test]
    fn the_fixture_map_decodes_its_legend() {
        let m = map_from_feed(&parsed(MAP));
        assert_eq!((m.width(), m.height(), m.cell_cm()), (96, 64, 1000));
        // Row 2 has water at x 20..30 (the fixture's pond), grass elsewhere.
        assert_eq!(m.get(25, 2), Ground::Water);
        assert_eq!(m.get(0, 0), Ground::Grass);
    }

    /// The run-length rules `mush_ansi::window_rows` reads rows by: a run
    /// without a length is one cell, a run past the width is clipped, a
    /// malformed run is skipped, a short row pads, rows past the height are
    /// not read.
    #[test]
    fn the_map_decode_keeps_the_text_renderers_run_rules() {
        let map = serde_json::json!({
            "width": 4, "height": 2, "cell_cm": 500,
            "legend": [["#", "wall"], ["~", "water"]],
            "rows": [
                [["#"], "junk", ["~", 9]],
                [["~", 1]],
                [["#", 4]]
            ]
        });
        let m = map_from_feed(&map);
        assert_eq!(m.cell_cm(), 500);
        let row = |y| (0..4).map(|x| m.get(x, y)).collect::<Vec<_>>();
        assert_eq!(
            row(0),
            [Ground::Wall, Ground::Water, Ground::Water, Ground::Water]
        );
        assert_eq!(
            row(1),
            [Ground::Water, Ground::Open, Ground::Open, Ground::Open]
        );
        assert_eq!(
            m.get(0, 2),
            Ground::Wall,
            "outside the map, not row 2's runs"
        );
    }

    /// Through the seam: no cockpit frame, nothing drawn and the frame
    /// untouched; with one, the picture is drawn and turns with the look.
    #[test]
    fn the_cockpit_picture_draws_from_its_feeds_and_turns_with_the_look() {
        let mut feeds = std::collections::HashMap::new();
        let mut picture = CockpitPicture::new();
        assert_eq!(picture.interval(), BUCKET_A_INTERVAL);
        assert_eq!(picture.feeds(), [COCKPIT_FEED, ARENA_MAP_FEED]);
        let mut frame = Frame::new(320, 220);
        assert!(!picture.draw(&mut frame, &feeds, &Look::default()));
        assert!(frame == Frame::new(320, 220), "untouched");
        feeds.insert(COCKPIT_FEED.to_string(), parsed(COCKPIT));
        feeds.insert(ARENA_MAP_FEED.to_string(), parsed(MAP));
        assert!(picture.draw(&mut frame, &feeds, &Look::default()));
        let ahead = frame.hash();
        let look = Look {
            offset_mdeg: 30_000,
            ..Look::default()
        };
        assert!(picture.draw(&mut frame, &feeds, &look));
        assert_ne!(frame.hash(), ahead, "the look turns the camera");
        assert!(picture.draw(&mut frame, &feeds, &Look::default()));
        assert_eq!(frame.hash(), ahead, "and back");
        let cam = camera(&parsed(COCKPIT), &look);
        assert_eq!(
            cam.heading_mdeg, 75_000,
            "the fixture faces 045, the look adds 30"
        );
    }

    #[test]
    fn the_fixture_frame_draws_every_instrument_inside_the_palette() {
        let cockpit = parsed(COCKPIT);
        let mut arena = Map::new(96, 64, 1000);
        for y in 0..64 {
            for x in 0..96 {
                arena.set(x, y, Ground::Grass);
            }
        }
        let cam = Camera {
            x_cm: 6_500,
            y_cm: 4_500,
            heading_mdeg: 45_000,
        };
        let sprites = contacts_as_sprites(&cockpit, &cam, 0);
        assert_eq!(sprites.len(), 4);
        // Doc 32 cut CF.0, Q-CF-12: by the viewer's relation, not by party —
        // RB (the red pilot's own party) is the friend colour and BA (blue,
        // hostile) the hostile one.
        assert_eq!(
            sprites
                .iter()
                .filter(|s| s.kind == SpriteKind::Hostile)
                .count(),
            1,
            "BA, hostile to the red pilot"
        );
        assert_eq!(
            sprites
                .iter()
                .filter(|s| s.kind == SpriteKind::Friend)
                .count(),
            1,
            "RB, the pilot's own party"
        );
        assert_eq!(
            sprites
                .iter()
                .filter(|s| s.kind == SpriteKind::Unknown)
                .count(),
            2,
            "X3 and X4"
        );
        let mut frame = Frame::new(640, 480);
        render(&mut frame, &arena, &cam, &sprites);
        draw_instruments(&mut frame, &arena, &cockpit, None, &cam);
        assert!(frame.count_colours(256) <= 256);
    }

    /// Doc 21 cut G.13: the flight HUD carries the overhead's inset in the
    /// top-left corner — the tank at its centre, the contacts in their relation
    /// colours around it, the ground under them — at the text cockpit's
    /// 640x256 and the 640x480 target, on the flat yard and on relief, and
    /// the frame stays inside the palette; a look turns the inset (the
    /// picture's heading is up) and the instruments overlay has no inset
    /// (its own minimap is bottom-left).
    #[test]
    fn the_hud_carries_the_overhead_inset() {
        use crate::overlay::{FRIEND, HOSTILE, YOU};
        let mut feeds = std::collections::HashMap::new();
        feeds.insert(COCKPIT_FEED.to_string(), parsed(COCKPIT));
        feeds.insert(ARENA_MAP_FEED.to_string(), parsed(MAP));
        let has_in = |f: &Frame, (x, y, side): (i64, i64, usize), c: [u8; 3]| {
            (y..y + side as i64)
                .any(|yy| (x..x + side as i64).any(|xx| f.get(xx as usize, yy as usize) == c))
        };
        for (w, h) in [(640, 256), (640, 480)] {
            let mut frame = Frame::new(w, h);
            assert!(CockpitPicture::new().draw(&mut frame, &feeds, &Look::default()));
            let rect = overlay::inset_rect(&frame).expect("an inset at {w}x{h}");
            let (x, y, side) = rect;
            let c = (x + side as i64 / 2) as usize;
            assert_eq!(
                frame.get(c, (y + side as i64 / 2) as usize),
                YOU,
                "{w}x{h}: the tank"
            );
            assert_eq!(
                frame.get(c, (y + side as i64 / 2 - 5) as usize),
                YOU,
                "{w}x{h}: its ray up"
            );
            assert!(has_in(&frame, rect, FRIEND) && has_in(&frame, rect, HOSTILE));
            assert!(
                has_in(&frame, rect, overlay::ground_rgb(Ground::Grass)),
                "{w}x{h}: the ground"
            );
            assert!(frame.count_colours(256) <= 256, "{w}x{h}: in the palette");
            // A look swings the picture and the inset turns with it: a
            // colour of the ground (the pond) moves within the square.
            let mut swung = Frame::new(w, h);
            let look = Look {
                offset_mdeg: 90_000,
                ..Look::default()
            };
            assert!(CockpitPicture::new().draw(&mut swung, &feeds, &look));
            let square = |f: &Frame| -> Vec<[u8; 3]> {
                (y..y + side as i64)
                    .flat_map(|yy| (x..x + side as i64).map(move |xx| (xx as usize, yy as usize)))
                    .map(|(xx, yy)| f.get(xx, yy))
                    .collect()
            };
            assert_ne!(square(&frame), square(&swung), "{w}x{h}: the inset turned");
        }
        let mut instruments = Frame::new(640, 480);
        assert!(CockpitPicture::with(Overlay::Instruments).draw(
            &mut instruments,
            &feeds,
            &Look::default()
        ));
        assert_ne!(
            instruments.get(64, 64),
            YOU,
            "no inset under the instruments"
        );
    }

    /// The dev2 smoke of 2026-10-22: out of the seat the picture is a plain
    /// card, not a view from the map's corner, and it does replace the last
    /// picture sent.
    #[test]
    fn an_unseated_frame_draws_a_card() {
        let mut feeds = std::collections::HashMap::new();
        feeds.insert(
            COCKPIT_FEED.to_string(),
            serde_json::json!({ "seated": false }),
        );
        let mut frame = Frame::new(320, 128);
        assert!(CockpitPicture::new().draw(&mut frame, &feeds, &Look::default()));
        assert!(frame.count_colours(8) <= 3, "the card and its words");
    }

    /// The flight HUD (the text cockpit, 2026-10-22): the lock ahead is
    /// boxed where it stands; swung away by a look it is an arrow at the
    /// side it lies off, and the hull is marked where the look parted the
    /// camera from it; an ordered heading rides along; the HUD keeps the
    /// frame inside the palette; and the cockpit picture draws the HUD by
    /// default, the instruments on request.
    #[test]
    fn the_hud_boxes_the_lock_or_points_to_it() {
        let cockpit = parsed(COCKPIT);
        let mut arena = Map::new(96, 64, 1000);
        for y in 0..64 {
            for x in 0..96 {
                arena.set(x, y, Ground::Grass);
            }
        }
        let mut frame = Frame::new(640, 256);
        let ahead = Look::default();
        let cam = camera(&cockpit, &ahead);
        let h = hud(&frame, &arena, None, None, &cockpit, &ahead, &cam);
        assert_eq!(
            (h.heading_mdeg, h.hull_mdeg, h.speed_kph),
            (45_000, 45_000, 43)
        );
        assert_eq!(h.marks.len(), 4);
        let lock = h.lock.clone().expect("BA is locked");
        assert_eq!(
            (lock.designator.as_str(), lock.range_m, lock.percent),
            ("BA", 440, Some(62))
        );
        let LockAt::Box(x, y, w, bh) = lock.at else {
            panic!("BA at 045 is dead ahead: {:?}", lock.at);
        };
        assert!(x <= 320 && x + w >= 320, "boxed at the center column");
        assert!(y < 128 + 8 && y + bh > 128, "on the horizon, 450 m out");

        // A look 90° right: BA lies off to the left; the hull, still at
        // 045, is marked; an order rides along.
        let look = Look {
            offset_mdeg: 90_000,
            hull_offset_mdeg: 0,
            ordered_mdeg: Some(60_000),
            ..Look::default()
        };
        let cam = camera(&cockpit, &look);
        let h = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        assert_eq!((h.heading_mdeg, h.hull_mdeg), (135_000, 45_000));
        assert_eq!(h.ordered_mdeg, Some(60_000));
        assert_eq!(h.lock.as_ref().map(|l| l.at), Some(LockAt::Off(-1)));
        render(&mut frame, &arena, &cam, &[]);
        overlay::draw_hud(&mut frame, &h);
        assert!(frame.count_colours(256) <= 256);

        let mut feeds = std::collections::HashMap::new();
        feeds.insert(COCKPIT_FEED.to_string(), cockpit);
        feeds.insert(ARENA_MAP_FEED.to_string(), parsed(MAP));
        let mut with_hud = Frame::new(640, 480);
        let mut with_instruments = Frame::new(640, 480);
        assert!(CockpitPicture::new().draw(&mut with_hud, &feeds, &ahead));
        assert!(CockpitPicture::with(Overlay::Instruments).draw(
            &mut with_instruments,
            &feeds,
            &ahead
        ));
        assert_ne!(with_hud.hash(), with_instruments.hash());
    }

    /// Doc 21a `X-03`: on relief the lock box stands where the heightfield
    /// drew the sprite — on the ground at its own point, seen from the
    /// unit's own eye — not where flat ground from the stock eye would put
    /// it. The fixture's yard falling away ahead of the tank (a metre a cell
    /// each way), the tank on its own ground: BA, 440 m out, stands some
    /// 60 m below it, and its box sits well under the row the flat
    /// projection boxed it on; on level ground the two agree.
    #[test]
    fn the_lock_box_stands_on_the_relief_where_the_sprite_does() {
        let mut cockpit = parsed(COCKPIT);
        let arena = map_from_feed(&parsed(MAP));
        let mut terrain = Terrain::new(arena.clone());
        for y in 0..arena.height() {
            for x in 0..arena.width() {
                terrain.set_elev_cm(x, y, -((x + y) as i32) * 100);
            }
        }
        // The tank on its own ground (the frame's `z_cm`), its eye the
        // stock 1.5 m over it.
        cockpit["z_cm"] = serde_json::json!(terrain.elev_cm(6, 4));
        let eye = eye_cm(&cockpit);
        assert_eq!(eye, Some(-1_000 + 150));
        let frame = Frame::new(640, 480);
        let look = Look::default();
        let cam = camera(&cockpit, &look);
        let boxed = |h: &Hud| match h.lock.as_ref().expect("BA is locked").at {
            LockAt::Box(x, y, w, h) => (x, y, w, h),
            at => panic!("BA dead ahead is boxed: {at:?}"),
        };
        let flat = boxed(&hud(&frame, &arena, None, None, &cockpit, &look, &cam));
        let relief = boxed(&hud(
            &frame,
            &arena,
            Some(&terrain),
            eye,
            &cockpit,
            &look,
            &cam,
        ));
        assert_eq!(
            (flat.0, flat.2),
            (relief.0, relief.2),
            "dead ahead at the same range: the same column and width"
        );
        assert!(
            relief.1 + relief.3 >= flat.1 + flat.3 + 30,
            "down the slope the box drops: flat bottom {}, relief bottom {}",
            flat.1 + flat.3,
            relief.1 + relief.3
        );
        // Exactly where the heightfield draws the sprite.
        let c = cockpit["contacts"]
            .as_array()
            .and_then(|cs| cs.iter().find(|c| c["id"] == cockpit["lock"]))
            .expect("the locked contact");
        let sprite = contact_sprite(c, &cam, 0);
        let p = heightfield::project(&terrain, &cam, eye, 640, 480, &sprite).expect("in view");
        assert_eq!(
            relief,
            (
                (p.screenx - p.width / 2.0) as i64,
                (p.bottom - p.height) as i64,
                p.width.ceil() as i64,
                p.height.ceil() as i64
            )
        );
        // Level ground from the same eye: the heightfield and the raycaster
        // box it alike (the fixture yard's all-zero heights draw the same
        // picture either way).
        let level = Terrain::new(arena.clone());
        cockpit["z_cm"] = serde_json::json!(0);
        let eye = eye_cm(&cockpit);
        assert_eq!(
            boxed(&hud(
                &frame,
                &arena,
                Some(&level),
                eye,
                &cockpit,
                &look,
                &cam
            )),
            flat
        );
    }

    /// Doc 21a `X-03`, review: the lock box is the drawn sprite's box. BA is
    /// a line tank, drawn from the tracked tank's sheet 7.2 m wide and 3 m
    /// tall, and its box has that shape — not the 5 m by 3.5 m silhouette's
    /// the HUD built its own sprite with, a third narrower and taller than
    /// the tank under it. BA brought in to 100 m, so the two boxes differ in
    /// whole pixels.
    #[test]
    fn the_lock_box_is_the_drawn_sprite_s() {
        let mut cockpit = parsed(COCKPIT);
        cockpit["contacts"][0]["range_m"] = serde_json::json!(100);
        let arena = map_from_feed(&parsed(MAP));
        let frame = Frame::new(640, 480);
        let look = Look::default();
        let cam = camera(&cockpit, &look);
        let flight = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        let LockAt::Box(_, _, w, bh) = flight.lock.expect("BA is locked").at else {
            panic!("BA dead ahead is boxed");
        };
        let c = &cockpit["contacts"][0];
        assert_eq!(c["designator"], "BA");
        let drawn = project(&arena, &cam, 640, 480, &contact_sprite(c, &cam, 0)).expect("in view");
        assert!(drawn.pose.is_some(), "drawn from its sheet");
        assert_eq!(
            (w, bh),
            (drawn.width.ceil() as i64, drawn.height.ceil() as i64)
        );
        let silhouette = Sprite::at_bearing(&cam, 45.0, 100.0, contact_kind(c));
        let s = project(&arena, &cam, 640, 480, &silhouette).expect("in view");
        assert!(
            w > s.width.ceil() as i64 && bh < s.height.ceil() as i64,
            "the sheet's box {w}x{bh} is wider and lower than the silhouette's {}x{}",
            s.width.ceil(),
            s.height.ceil()
        );
    }

    /// Doc 21a `X-03`, review: a lock in the view's columns but clear over
    /// its top edge or under its bottom — close by, up a crest or down a
    /// steep slope, where the relief projection now puts it — keeps its
    /// readout: an arrow at that edge in its column with the designator,
    /// range and hit chance beside it, where the box (and the label under
    /// it) would have been drawn clear of the view and nothing of the lock
    /// shown. And a box running off the bottom edge keeps its readout in the
    /// view, over the box. The text cockpit's wide frame (640 by 256), BA
    /// 60 m out, the yard at one height under the whole map.
    #[test]
    fn the_lock_over_an_edge_keeps_its_readout() {
        let mut cockpit = parsed(COCKPIT);
        cockpit["contacts"][0]["range_m"] = serde_json::json!(60);
        let arena = map_from_feed(&parsed(MAP));
        let look = Look::default();
        let cam = camera(&cockpit, &look);
        let eye = eye_cm(&cockpit);
        assert_eq!(
            eye,
            Some(150),
            "the stock eye over the tank's own ground, z 0"
        );
        let (w, h) = (640usize, 256usize);
        let on = |elev_cm: i32| {
            let mut terrain = Terrain::new(arena.clone());
            for y in 0..arena.height() {
                for x in 0..arena.width() {
                    terrain.set_elev_cm(x, y, elev_cm);
                }
            }
            let frame = Frame::new(w, h);
            let flight = hud(&frame, &arena, Some(&terrain), eye, &cockpit, &look, &cam);
            (flight.lock.clone().expect("BA is locked").at, flight)
        };
        // The rows the lock's colour is drawn on, the HUD alone on the frame.
        let lock_rows = |flight: &Hud| -> Vec<usize> {
            let mut frame = Frame::new(w, h);
            overlay::draw_hud(&mut frame, flight);
            (0..h)
                .filter(|&y| (0..w).any(|x| frame.get(x, y) == overlay::LOCK))
                .collect()
        };

        // 25 m down: the whole box under the bottom edge.
        let (at, flight) = on(-2_500);
        assert_eq!(
            at,
            LockAt::Beyond(320, 1),
            "under the bottom edge, dead ahead"
        );
        let rows = lock_rows(&flight);
        assert!(!rows.is_empty(), "the lock is drawn");
        assert!(
            rows.iter().all(|&y| y >= h - 32),
            "at the bottom edge: {rows:?}"
        );
        // 25 m up: clear over the top edge.
        let (at, flight) = on(2_500);
        assert_eq!(at, LockAt::Beyond(320, -1), "over the top edge, dead ahead");
        let rows = lock_rows(&flight);
        assert!(!rows.is_empty(), "the lock is drawn");
        assert!(rows.iter().all(|&y| y < 32), "at the top edge: {rows:?}");
        // 14 m down: the box runs off the bottom edge, in view; its label,
        // off the view under it, goes over it.
        let (at, flight) = on(-1_400);
        let LockAt::Box(_, y, _, bh) = at else {
            panic!("partly in view is boxed: {at:?}");
        };
        assert!(
            y < h as i64 && y + bh > h as i64 - 20,
            "the box's bottom by the edge: top {y}, height {bh}"
        );
        let rows = lock_rows(&flight);
        assert!(
            rows.iter().any(|&r| (r as i64) < y - 2),
            "the label over the box: rows {rows:?}, box top {y}"
        );
    }

    /// Doc 21 cut G.14: a health gauge over each identified contact in view
    /// the frame gives a word for — the fixture's BA (`crippled`: one red
    /// pip and two grey, centred on its sprite, `4s` over its top and so
    /// `2s` clear of the lock's box) and none for RB (classified, never
    /// read) nor X3 and X4 (unidentified); a word on a wreck draws none, and
    /// a word on a contact behind the camera draws none; and with the lock's
    /// readout over its box (BA 60 m out on the wide frame, the box running
    /// off the bottom) the gauge sits over the readout rather than on it.
    #[test]
    fn the_hud_gauges_an_identified_contact_s_health() {
        let mut cockpit = parsed(COCKPIT);
        let arena = map_from_feed(&parsed(MAP));
        let look = Look::default();
        let cam = camera(&cockpit, &look);
        let frame = Frame::new(640, 480);
        let flight = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        assert_eq!(flight.health.len(), 1, "BA alone: {:?}", flight.health);
        let mark = flight.health[0];
        assert_eq!(mark.health, Health::Crippled);
        let LockAt::Box(x, y, w, _) = flight.lock.as_ref().expect("BA is locked").at else {
            panic!("BA dead ahead is boxed");
        };
        assert_eq!(mark.top, y, "the sprite's own top row");
        assert!(x <= mark.x && mark.x <= x + w, "on the sprite's column");
        // Drawn: one red pip and two grey, 4s over the sprite, the lock's
        // box edge still the lock's under it.
        let mut drawn = Frame::new(640, 480);
        overlay::draw_hud(&mut drawn, &flight);
        let (gx, gy, gw, gh) = overlay::health_rect(&mark, None, 2, 640, 480);
        assert_eq!((gw, gh), (16, 4));
        assert_eq!(gy + gh, mark.top - 8);
        let at = |dx: i64, dy: i64| drawn.get((gx + dx) as usize, (gy + dy) as usize);
        assert_eq!(at(0, 0), overlay::BAD);
        assert_eq!(at(3, 3), overlay::BAD);
        assert_eq!(at(6, 0), overlay::GONE);
        assert_eq!(at(12, 3), overlay::GONE);
        assert_eq!(at(4, 0), [0, 0, 0], "the gap between pips");
        // Doc 32 cut CF.0, Q-CF-12: BA's party letter `B` right of the pips
        // in the hostile colour, its bottom on the gauge's.
        assert_eq!(mark.party, Some('B'));
        assert_eq!(mark.kind, SpriteKind::Hostile);
        let (lx, ly) = overlay::party_letter_at(gx, gy, gh, 2, 640);
        assert_eq!((lx, ly), (gx + gw + 4, gy + gh - 14));
        let letter = |dx: i64, dy: i64| drawn.get((lx + dx) as usize, (ly + dy) as usize);
        assert_eq!(letter(0, 0), overlay::HOSTILE, "the B's top-left");
        assert_eq!(letter(0, 13), overlay::HOSTILE, "the B's bottom-left");
        assert_ne!(letter(8, 0), overlay::HOSTILE, "the B's top-right is open");
        assert_eq!(drawn.get(mark.x as usize, (y - 4) as usize), overlay::LOCK);
        assert!(drawn.count_colours(256) <= 256);

        // A wreck's word draws no gauge; a word on a contact behind the
        // camera (X3, off to the left-rear) draws none.
        cockpit["contacts"][0]["health"] = serde_json::json!("wreck");
        cockpit["contacts"][0]["reads_dead"] = serde_json::json!(true);
        cockpit["contacts"][2]["health"] = serde_json::json!("intact");
        let flight = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        assert!(flight.health.is_empty(), "{:?}", flight.health);
        assert_eq!(contact_health(&cockpit["contacts"][0]), None);
        assert_eq!(
            contact_health(&cockpit["contacts"][2]),
            Some(Health::Intact)
        );
        // X4 is dead ahead: a word on it is a gauge, two pips lit.
        cockpit["contacts"][3]["health"] = serde_json::json!("damaged");
        let flight = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        assert_eq!(
            flight.health.iter().map(|m| m.health).collect::<Vec<_>>(),
            [Health::Damaged]
        );

        // The readout over the box: the gauge over the readout.
        let mut cockpit = parsed(COCKPIT);
        cockpit["contacts"][0]["range_m"] = serde_json::json!(60);
        let cam = camera(&cockpit, &look);
        let eye = eye_cm(&cockpit);
        let mut terrain = Terrain::new(arena.clone());
        for y in 0..arena.height() {
            for x in 0..arena.width() {
                terrain.set_elev_cm(x, y, -1_400);
            }
        }
        let (w, h) = (640usize, 256usize);
        let frame = Frame::new(w, h);
        let flight = hud(&frame, &arena, Some(&terrain), eye, &cockpit, &look, &cam);
        assert!(matches!(
            flight.lock.as_ref().map(|l| l.at),
            Some(LockAt::Box(..))
        ));
        assert_eq!(flight.health.len(), 1);
        let mut drawn = Frame::new(w, h);
        overlay::draw_hud(&mut drawn, &flight);
        let rows = |px: [u8; 3]| -> Vec<usize> {
            (0..h)
                .filter(|&y| (0..w).any(|x| drawn.get(x, y) == px))
                .collect()
        };
        let gauge = rows(overlay::BAD);
        let lock = rows(overlay::LOCK);
        assert_eq!(gauge.len(), 4, "one red pip: {gauge:?}");
        assert!(
            gauge.iter().max() < lock.iter().min(),
            "the gauge over the readout: gauge {gauge:?}, lock {lock:?}"
        );
    }

    /// Doc 22 D-22-9 and doc 21a `W-10`: `contacts_as_sprites` reads the
    /// eight-way `facing` field (falling back to four-way `aspect` when
    /// absent), and on a flat map (`terrain = None`) both `CockpitPicture`
    /// and `hud` use the unit's own `sensor_height_cm`.
    #[test]
    fn d22_9_and_w10_contacts_read_facing_and_flat_maps_use_sensor_height() {
        let mut cockpit = parsed(COCKPIT);
        let arena = map_from_feed(&parsed(MAP));
        let look = Look::default();
        let cam = camera(&cockpit, &look);

        cockpit["contacts"][0]["facing"] = serde_json::json!("front_right");
        cockpit["contacts"][0]["aspect"] = serde_json::json!("right");
        let sprites = contacts_as_sprites(&cockpit, &cam, 0);
        assert_eq!(
            sprites[0].pose.map(|p| p.facing),
            Some(Facing::FrontRight),
            "8-way facing takes precedence over 4-way aspect"
        );
        if let Some(obj) = cockpit["contacts"][0].as_object_mut() {
            obj.remove("facing");
        }
        let sprites = contacts_as_sprites(&cockpit, &cam, 0);
        assert_eq!(
            sprites[0].pose.map(|p| p.facing),
            Some(Facing::Right),
            "4-way aspect remains the fallback when facing is absent"
        );

        // W-10: on a flat map (`terrain = None`), a taller `sensor_height_cm`
        // moves the projected lock box down in the frame and changes the
        // rendered picture.
        let frame = Frame::new(640, 480);
        cockpit["sensor_height_cm"] = serde_json::json!(150);
        let low_hud = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        let mut low_frame = Frame::new(320, 160);
        let low_feeds: std::collections::HashMap<String, Value> = [
            (COCKPIT_FEED.to_string(), cockpit.clone()),
            (ARENA_MAP_FEED.to_string(), parsed(MAP)),
        ]
        .into_iter()
        .collect();
        CockpitPicture::new().draw(&mut low_frame, &low_feeds, &look);

        cockpit["sensor_height_cm"] = serde_json::json!(600);
        let high_hud = hud(&frame, &arena, None, None, &cockpit, &look, &cam);
        let mut high_frame = Frame::new(320, 160);
        let high_feeds: std::collections::HashMap<String, Value> = [
            (COCKPIT_FEED.to_string(), cockpit.clone()),
            (ARENA_MAP_FEED.to_string(), parsed(MAP)),
        ]
        .into_iter()
        .collect();
        CockpitPicture::new().draw(&mut high_frame, &high_feeds, &look);

        let Some(LockAt::Box(_, low_y, _, _)) = low_hud.lock.as_ref().map(|l| l.at) else {
            panic!("BA is boxed at 150 cm eye");
        };
        let Some(LockAt::Box(_, high_y, _, _)) = high_hud.lock.as_ref().map(|l| l.at) else {
            panic!("BA is boxed at 600 cm eye");
        };
        assert!(
            high_y > low_y,
            "a higher sensor eye projects a flat-ground target lower in the frame: {high_y} vs {low_y}"
        );
        assert_ne!(
            low_frame.hash(),
            high_frame.hash(),
            "flat-map CockpitPicture renders from the unit's sensor_height_cm"
        );
    }

    #[test]
    fn canopy_glass_draws_struts_and_cracks_within_palette_budget() {
        let cockpit = parsed(COCKPIT);
        let glass = canopy_glass_from(&cockpit, 0);
        assert_eq!(glass.damage, 2, "fixture has destroyed right_track");
        assert!(glass.power_on);
        assert!(glass.weapons_free);
        assert_eq!(glass.lock_designator.as_deref(), Some("BA"));

        let mut feeds = std::collections::HashMap::new();
        feeds.insert(COCKPIT_FEED.to_string(), cockpit.clone());
        feeds.insert(ARENA_MAP_FEED.to_string(), parsed(MAP));
        let mut plain = Frame::new(640, 276);
        assert!(CockpitPicture::new().draw(&mut plain, &feeds, &Look::default()));
        let mut with_glass = plain.clone();
        draw_canopy_glass(&mut with_glass, &cockpit, 0);
        assert_ne!(
            plain.hash(),
            with_glass.hash(),
            "canopy glass modifies the frame"
        );
        assert!(
            with_glass.count_colours(256) <= 256,
            "canopy glass stays inside the 256-color indexed palette"
        );
        assert!(glass.hull_pct > 0 && glass.hull_pct < 100);
        assert!(!glass.weapon_pips.is_empty());

        // Optical zoom (`zoom_permille = 1500`) modifies the rendered frame and stays inside the palette.
        let mut zoomed = Frame::new(640, 276);
        let zoom_look = Look {
            zoom_permille: 1500,
            ..Look::default()
        };
        assert!(CockpitPicture::new().draw(&mut zoomed, &feeds, &zoom_look));
        assert_ne!(plain.hash(), zoomed.hash(), "1.5x scope zoom modifies view");
        assert!(zoomed.count_colours(256) <= 256);
    }

    #[test]
    fn oversized_arena_map_dimensions_and_elev_overflow_fail_closed() {
        // 1. Oversized width/height/extent/origin_cell are rejected without OOM.
        for bad in [
            serde_json::json!({ "width": MAX_MAP_DIM + 1, "height": 4 }),
            serde_json::json!({ "width": 4, "height": MAX_MAP_DIM + 1 }),
            serde_json::json!({ "width": 4, "height": 4, "extent": [MAX_MAP_DIM + 1, 4] }),
            serde_json::json!({ "width": 4, "height": 4, "origin_cell": [MAX_MAP_DIM, 0] }),
            serde_json::json!({
                "width": u64::MAX,
                "height": u64::MAX,
                "elev": { "encoding": "zigzag-leb128-delta", "data": "AAAA" }
            }),
        ] {
            let map = map_from_feed(&bad);
            assert_eq!((map.width(), map.height()), (0, 0), "bad map: {bad}");
            assert!(
                terrain_from_feed(&bad).is_none(),
                "oversized terrain must return None: {bad}"
            );
        }

        // 2. Short `elev.data` on a max-size 4096x4096 map fails before
        //    allocating 128 MiB of heights.
        let short_max = serde_json::json!({
            "width": MAX_MAP_DIM,
            "height": MAX_MAP_DIM,
            "elev": { "encoding": "zigzag-leb128-delta", "data": "AAAA" }
        });
        assert!(terrain_from_feed(&short_max).is_none());

        // 3. Signed elevation accumulator overflow returns None instead of
        //    panicking under `overflow-checks = true` (P2-CLIENT-15).
        // Zigzag-encoded +1 is 0x02; adding +1 to i64::MAX must return None.
        assert_eq!(decode_elev_deltas(&[0x02], 1, i64::MAX), None);
        // Zigzag-encoded -1 is 0x01; adding -1 to i64::MIN must return None.
        assert_eq!(decode_elev_deltas(&[0x01], 1, i64::MIN), None);
        // Normal deltas decode cleanly.
        assert_eq!(decode_elev_deltas(&[0x02, 0x01], 2, 10), Some(vec![11, 10]));
    }
}
