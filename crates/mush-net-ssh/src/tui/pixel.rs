//! **The pixel view** (doc 21 cuts G.1, G.2, G.4, G.5b, G.6a, G.8, G.12b):
//! the arena cockpit and overhead cameras (bucket A) and the orbital chart,
//! armour doll and match replay diagrams (bucket B), streamed over the kitty
//! graphics protocol or as DEC sixel from the feeds the TUI already holds.
//!
//! What lives here is the per-connection state the SSH TUI keeps for it; the
//! pictures themselves (map, camera, sprites, scenes, instruments) are the
//! engine's (`mush-pixel`):
//!
//! - **The probe**: `@tui` sends a one-pixel kitty query and `CSI c` right
//!   after the first frame, plus `CSI ? u` for the kitty keyboard protocol
//!   (G.4). A graphics OK arriving first means kitty; the
//!   DA1 reply arriving first, or neither within [`PROBE_TIMEOUT`], means
//!   none; the DA1 reply's attributes say whether the terminal draws sixel,
//!   whichever came first, and a `CSI 6 ; h ; w t` reply before it gives the
//!   cell size sixel is drawn in. The result is a [`Graphics`] record; the
//!   view opens only when it, or the player's `@pixel/encoder`
//!   ([`EncoderChoice`]), yields an encoder — kitty, then sixel.
//! - **Two encoders.** Kitty's picture is one image under one id, scaled by
//!   the terminal into the cell box. Sixel's is drawn into the cell grid at
//!   its own pixel size, so the frame is sized to fit the box in the
//!   terminal's cell pixels (up to [`PixelConfig::sixel_max_scale`]), sent
//!   again whenever the text
//!   frame wrote into its box ([`PixelView::text_touched`]), and wiped by a
//!   full text repaint when it closes or its box changes.
//! - **The helm and the look** (G.4, `super::helm`): turning (`Left`/`Right`
//!   or `a`/`d`) sends `HEADING` orders to the sim and predicts the hull's
//!   heading between pulses — held while pressed where the terminal answers
//!   the kitty keyboard protocol (`CSI > 15 u`), toggled otherwise; the look
//!   (`q`/`e` or `,`/`.`, recentred by `c`) is a local camera offset over that
//!   hull heading.
//! - **The frame clock**: the output pump ticks [`FRAME_INTERVAL`]; each
//!   tick advances the turn, renders, and sends the frame only when its
//!   pixels (or the cell box it is scaled into) changed since the last send.
//!
//! **The text cockpit** (2026-10-22, the owner: "the player is going to need
//! to be able to read and send chat messages while navigating"): the
//! picture takes the top two-thirds of the screen ([`picture_area`]) and is
//! drawn at that box's shape ([`frame_size`]), the flight HUD alone over it;
//! the armour doll, weapons and heat, contacts, notices and the chat are
//! terminal text in the bottom third (`super::cockpit_text`). Enter opens
//! the chat line, which owns the keys until Enter sends it or Esc goes back
//! to flying ([`PixelView::chat_opened`] stops a turn first).
//!
//! The picture, the PNG, the sixel stream and the kitty framing are
//! `mush-pixel`; the probe replies arrive through the key parser as
//! [`Key::GraphicsOk`], [`Key::GraphicsErr`], [`Key::CellSize`] and
//! [`Key::DeviceAttributes`].
//!
//! **Screen 0's own rendering** (doc 21 §7.3, cut G.12b): the cockpit picture
//! is no longer a `^G` modal. The app opens it whenever screen `0` is showing,
//! a seated frame is held and the terminal shows pictures, and hides it when
//! the pilot switches away ([`PixelView::hide`], which frees the image and
//! stops the helm) or presses `p` for the text cockpit; everything the view
//! holds — the helm, the throttle, the look, the lock cycle's cursor, the
//! camera — outlives the hide, so coming back to `0` is coming back to the
//! same cockpit. The flight keys ([`PixelView::key`]) send the lines a pilot
//! would type (`HEADING`, `SPEED`, `FIRE HOLD`/`FIRE FREE`, `FIRE ALL`,
//! `LOCK`); the digits, the chat and mode keys and the palette pass to the
//! app as on every screen. `v` cycles the camera, first person to the
//! overhead ([`OverheadPicture`]) to the 2.5D view ([`Iso25DPicture`]) and
//! back, same clock and size. `^G` stays for the
//! chart's, the doll's and the replay's pictures.

use std::collections::VecDeque;
use std::time::{Duration, Instant};

use mush_pixel::caps::{CellSize, DeviceAttributes, Encoder, EncoderChoice, Graphics};
use mush_pixel::chart::ChartPicture;
use mush_pixel::cockpit::CockpitPicture;
use mush_pixel::docking::DockingPicture;
use mush_pixel::doll::DollPicture;
use mush_pixel::holotank::HolotankPicture;
use mush_pixel::iso25d::Iso25DPicture;
use mush_pixel::overhead::OverheadPicture;
use mush_pixel::picture::{BUCKET_A_INTERVAL, Feeds, Look, Picture};
use mush_pixel::replay::ReplayPicture;
use mush_pixel::space_cockpit::SpaceCockpitPicture;
use mush_pixel::station_walk::StationWalkPicture;
use mush_pixel::{Frame, kitty, png, sixel};
use serde_json::Value;

use super::helm::{Helm, Throttle, arc, lock_next, lock_order};
use super::keys::{Arrow, Key};

mod click;

/// The rendered frame's width; its height is the picture box's shape
/// ([`frame_size`]). A kitty terminal scales the frame into the cell box,
/// and a sixel frame is this or the largest of its shape that fits.
/// **640 wide at 20 Hz is the target** (the owner's ruling of 2026-10-21,
/// after the load experiment measured 640x480 at 21 % of a vCPU and
/// 100 KB/s a viewer; the text cockpit's wider box is fewer pixels).
pub const FRAME_W: usize = 640;
/// The narrower frame `r` switches to, a quarter of the pixels and the
/// cost, for a slow link or a loaded box.
pub const FRAME_W_LO: usize = 320;
/// The frame clock's wait when `u` uncaps it: as fast as render, encode
/// and the write allow (tokio's timer floor).
pub const FRAME_INTERVAL_UNCAPPED: Duration = Duration::from_millis(1);
/// The kitty image id the view is placed under (the probe uses 31).
pub const IMAGE_ID: u32 = 1;
/// How long after the probe a silent terminal is taken to lack support.
pub const PROBE_TIMEOUT: Duration = Duration::from_millis(500);
/// The frame clock: 20 frames a second, bucket A's interval. The output
/// pump's idle wait while no view is open.
pub const FRAME_INTERVAL: Duration = BUCKET_A_INTERVAL;
/// Minimum interval between full pixel re-bakes triggered by `GraphicsImageErr`,
/// terminal resize (`window_change_request`), or `CellSize` changes (HIGH-14).
pub const REBAKE_MIN_INTERVAL: Duration = Duration::from_millis(500);
/// Window over which repeated `GraphicsImageErr` replies are counted before
/// disabling the retained Kitty cache for this connection (HIGH-14).
const IMAGE_ERR_WINDOW: Duration = Duration::from_secs(10);
/// Disable the retained Kitty compositor after this many `GraphicsImageErr`
/// replies inside [`IMAGE_ERR_WINDOW`], falling back to the bounded
/// single-frame Kitty path.
const IMAGE_ERR_DISABLE_AFTER: u32 = 8;
/// How fast a toggled look swings the camera, millidegrees a second (45°/s).
const TURN_MDEG_PER_S: i64 = 45_000;
/// Push the kitty keyboard protocol with "disambiguate" (1), "report event
/// types" (2), "report alternate keys" (4) and "report all keys as escape
/// codes" (8): a held cursor key reports its release, which ends a turn
/// (G.4), and so does a held letter (G.12's `W-G12-1`) — flag 8 makes every
/// key an escape code with its release, and flag 4 carries the character
/// shift makes (`T`, `"`, `:`) so the shifted keys still mean what they
/// did. Pushed when the view opens on a terminal that answered `CSI ? u`,
/// and the flags asked for again right after ([`KEYBOARD_QUERY`]): the
/// reply says which the terminal took, and the letters are held only where
/// flag 8 is among them.
const KEYBOARD_PUSH: &[u8] = b"\x1b[>15u";
/// Ask which flags are set, after the push.
const KEYBOARD_QUERY: &[u8] = b"\x1b[?u";
/// Pop it again when the view closes, so the rest of the TUI reads keys as
/// it always has.
const KEYBOARD_POP: &[u8] = b"\x1b[<u";

/// **The view's knobs** (doc 21 cuts G.1b, G.2b), from `[pixel]` in
/// `mushd.toml` through `SshHooks::pixel_config`: the clock, the step-down on
/// a slow link, the sixel upscale cap, and the box-wide staff diagnostics.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct PixelConfig {
    /// The picture's clock (20 Hz).
    pub frame_interval: Duration,
    /// The clock after a step-down (10 Hz).
    pub low_interval: Duration,
    /// Picture writes in a row, each slower than a frame, before stepping
    /// down.
    pub step_down_after: u32,
    /// How long the writes must keep up before stepping back up.
    pub step_up_after: Duration,
    /// How far a sixel frame is scaled up to fill its box, at most (G.2b;
    /// doc 21a `W-22`).
    pub sixel_max_scale: usize,
    /// The staff diagnostics, box-wide (the owner's ruling of 2026-10-22):
    /// the `u` key and the engineering numbers on the status line.
    pub diagnostics: bool,
}

impl Default for PixelConfig {
    fn default() -> Self {
        PixelConfig {
            frame_interval: FRAME_INTERVAL,
            low_interval: Duration::from_millis(100),
            step_down_after: 3,
            step_up_after: Duration::from_secs(10),
            sixel_max_scale: SIXEL_MAX_SCALE,
            diagnostics: false,
        }
    }
}

impl PixelConfig {
    /// The knobs from `[pixel]`'s numbers, held to sane bounds: the clock
    /// 10 ms to a second, the low clock never faster than it, at least one
    /// slow write and a second clean.
    #[must_use]
    pub fn from_millis(
        frame_interval_ms: u64,
        low_interval_ms: u64,
        step_down_after: u32,
        step_up_after_s: u64,
        diagnostics: bool,
    ) -> PixelConfig {
        let frame = frame_interval_ms.clamp(10, 1_000);
        PixelConfig {
            frame_interval: Duration::from_millis(frame),
            low_interval: Duration::from_millis(low_interval_ms.clamp(frame, 2_000)),
            step_down_after: step_down_after.max(1),
            step_up_after: Duration::from_secs(step_up_after_s.max(1)),
            sixel_max_scale: SIXEL_MAX_SCALE,
            diagnostics,
        }
    }

    /// Set the sixel upscale cap from `[pixel].sixel_max_scale`, held to
    /// `1..=8` (doc 21a `W-22`).
    #[must_use]
    pub fn with_sixel_max_scale(mut self, sixel_max_scale: usize) -> PixelConfig {
        self.sixel_max_scale = sixel_max_scale.clamp(1, 8);
        self
    }
}

/// **Which picture the view draws** (doc 21 cut G.5b): `^G` opens the one
/// the screen it is pressed on shows — the orbital view on the chart screen,
/// the doll on the damage screen, the replay on screen 0's replay layout.
/// The cockpit is screen 0's own rendering since G.12b, opened by the app
/// and never by `^G`.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum PictureKind {
    /// The first-person cockpit (bucket A): the helm, the look, the chat.
    #[default]
    Cockpit,
    /// The orbital view (bucket B): the `sky.chart` drawn as a scene,
    /// fetched again every [`CHART_REFRESH`] while open, `r` at once.
    Chart,
    /// The replay (bucket B, doc 21 cut G.8): the held `arena.replay`
    /// document drawn as a scene at the view's own cursor, which space plays
    /// at the arena's own clock (or faster, `f`).
    Replay,
    /// The armour doll as a page (bucket B, doc 21 cut G.6a): the pilot's
    /// own tank, its look's doll large beside a legend of every section.
    Doll,
    /// The 3D Space Holo-Tank (`space.holotank` / `sky.chart`; doc 35 cut SF.7).
    Holotank,
    /// The First-Person Space Bridge Canopy (`space.cockpit`; doc 35 cut SF.7).
    SpaceCockpit,
    /// The Out-of-Time-Loop 6-DOF Bow Docking Camera (`space.docking`; doc 35 cut SF.7).
    Docking,
    /// The 2.5D Cutaway & First-Person Raycast Station/Ship Walk viewport (`station.walk`).
    StationWalk,
}

/// **The cockpit's camera** (doc 21 §7.4, cut G.12b): which of its three
/// pictures the cockpit view draws, swapped by `v` and kept for the session.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum CockpitCamera {
    /// The first-person picture (bucket A): the raycaster or the
    /// heightfield from the tank's own eye.
    #[default]
    FirstPerson,
    /// The overhead: the arena north up around the tank (bucket B's scene
    /// at bucket A's clock).
    Overhead,
    /// The fixed-angle 2.5D tactical view: oblique voxel terrain and 3D-baked
    /// mipmap sprites composited via retained Kitty graphics placements.
    Tactical25D,
}

/// The 2.5D camera's opening zoom, permille: half, two `-` steps under the
/// `1.0x` the other cameras open at (the owner, 2026-11-09: "I always have
/// to zoom out twice to see stuff").
pub const ZOOM_25D_DEFAULT_PERMILLE: u16 = 500;

/// How long the first press of a fire key on a friendly or neutral lock waits for the second.
const FIRE_CONFIRM_WINDOW: Duration = Duration::from_secs(10);

/// Where the terminal does not report held letters, presses of one fire key closer together than
/// this are that key held down. It is longer than the usual wait before a key starts to repeat.
const FIRE_HELD_GAP: Duration = Duration::from_millis(800);

/// How many cameras the cockpit has: the zoom table's first slots.
const CAMERAS: usize = 3;

/// A picture's index into the zoom table: each of the cockpit's cameras has a slot, and every
/// other kind of picture has one of its own.
fn zoom_slot(kind: PictureKind, camera: CockpitCamera) -> usize {
    match (kind, camera) {
        (PictureKind::Cockpit, CockpitCamera::FirstPerson) => 0,
        (PictureKind::Cockpit, CockpitCamera::Overhead) => 1,
        (PictureKind::Cockpit, CockpitCamera::Tactical25D) => 2,
        (kind, _) => CAMERAS - 1 + kind as usize,
    }
}

/// What [`PixelView::key`] made of a key (doc 21 cut G.12b).
#[derive(Clone, Debug, PartialEq, Eq)]
pub enum KeyUse {
    /// The picture's: done (its orders wait in [`PixelView::take_orders`]).
    Used,
    /// Not the picture's: the app acts on it as on every screen.
    Passed,
    /// Open the chat line with this text ready (`F1` … `F6`).
    Prefill(String),
}

/// The replay picture's clock while it plays: a frame a tenth of a second,
/// so a unit moving between keyframes moves smoothly; paused, it is bucket
/// B's and draws on change.
pub const REPLAY_PLAY_INTERVAL: Duration = Duration::from_millis(100);

/// The replay's speeds, cycled by `f`: the arena's own clock, then faster.
pub const REPLAY_SPEEDS: [i64; 3] = [1, 4, 16];

/// How far `[` and `]` move the replay's cursor, arena ms.
pub const REPLAY_SEEK_MS: i64 = 10_000;

/// **The replay's cursor** (G.8): where the picture stands in the match,
/// whether it plays, how fast, where the match ends, and which camera view is
/// active (`Overview`, `Iso25d`, or `FirstPerson`).
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct ReplayClock {
    /// The arena millisecond drawn.
    pub t_ms: i64,
    /// Whether it plays.
    pub playing: bool,
    /// The index into [`REPLAY_SPEEDS`].
    pub speed: usize,
    /// When the match ended (the cursor's end), as the document says.
    pub end_ms: i64,
    /// Which camera view the replay picture renders (`v`).
    pub view: mush_pixel::replay::ReplayCamera,
}

impl ReplayClock {
    /// The speed, times the arena's clock.
    #[must_use]
    pub fn speed(&self) -> i64 {
        REPLAY_SPEEDS.get(self.speed).copied().unwrap_or(1)
    }
}

/// **Feeds with one more** (G.8): the held feeds and a client-local one —
/// the replay's cursor — that no server sends.
pub struct WithFeed<'a> {
    /// The held feeds.
    pub base: &'a dyn Feeds,
    /// The extra feed's name.
    pub name: &'static str,
    /// Its value.
    pub value: Value,
}

impl Feeds for WithFeed<'_> {
    fn feed(&self, feed: &str) -> Option<&Value> {
        if feed == self.name {
            Some(&self.value)
        } else {
            self.base.feed(feed)
        }
    }
}

/// How often an open chart picture asks for the chart again: the planets
/// drift (half a degree a real hour at rate 24), and the chart is pulled,
/// never pushed.
pub const CHART_REFRESH: Duration = Duration::from_secs(60);

/// What a picture write did to the view's step-down (doc 21 cut G.1b), for
/// the box's counters.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum StepChange {
    /// Nothing changed.
    None,
    /// The writes fell behind: the next frame is skipped.
    Skip,
    /// They kept falling behind: the view stepped down to the narrow frame
    /// and the low clock (the next frame is skipped too).
    Down,
    /// They kept up long enough: the view stepped back up.
    Up,
}

/// A size in pixels, `(width, height)`.
pub type Pixels = (usize, usize);
/// A cell box, `(col, row, cols, rows)`, 1-based as `CUP` counts.
pub type CellBox = (u16, u16, u16, u16);
/// What makes two sent pictures the same: the frame hash, the box's
/// `cols` and `rows`, the encoder, the shown size.
type SentKey = (u64, u16, u16, Encoder, Pixels);

/// Where the capability probe stands.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Probe {
    /// Not sent yet (line mode, or a session that never entered the TUI).
    NotSent,
    /// Sent at this instant; waiting on an answer.
    Sent(Instant),
    /// Over: answered (kitty OK or error, or the DA1 reply) or timed out;
    /// what it found is [`PixelView::graphics`].
    Done,
}

/// Counters the HUD prints and the notes record.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Stats {
    /// The last frame's render time, microseconds.
    pub render_us: u128,
    /// The last frame's encode time (PNG or sixel), microseconds.
    pub encode_us: u128,
    /// The last frame's encoded image, bytes: the PNG, or the sixel stream.
    pub image_bytes: usize,
    /// The last frame's bytes on the wire (base64, chunk headers, cursor
    /// move, sync).
    pub wire_bytes: usize,
    /// Frames sent.
    pub sent: u64,
    /// Ticks whose frame matched the last sent one and was skipped.
    pub skipped: u64,
    /// Ticks skipped because the write before was slower than a frame (G.1b).
    pub slow_skips: u64,
    /// Times the view stepped down to the narrow frame and the low clock.
    pub step_downs: u64,
}

/// The view's state for one connection.
#[derive(Debug)]
pub struct PixelView {
    probe: Probe,
    /// What the probe found: kitty from its answer, sixel from the DA1
    /// reply's attributes (recorded even when it follows a kitty OK).
    graphics: Graphics,
    /// The DA1 reply itself, for the HUD and `@pixel/stats` (G.1b).
    da1: Option<DeviceAttributes>,
    /// The cell size the terminal reported, if it did (sixel's box).
    cell: Option<CellSize>,
    /// What `@pixel/encoder` set for this connection.
    choice: EncoderChoice,
    active: bool,
    /// The look (`,` and `.`): `-1` swinging left, `0` still, `1` right.
    look_turn: i8,
    /// The look's offset from the tank's heading, millidegrees: a look, not
    /// a turn (D-21-14).
    look_mdeg: i64,
    /// The tank's helm: the turn keys' orders and the predicted heading.
    helm: Helm,
    /// The tank's throttle: the speed keys' orders and the predicted speed
    /// (G.12b).
    throttle: Throttle,
    /// The cockpit's camera, `v` (G.12b).
    camera: CockpitCamera,
    /// Each camera's and each other picture's zoom, permille, indexed by
    /// [`zoom_slot`]: `+`/`-` step the current one's own, so the 2.5D opens at its
    /// half-zoom default ([`ZOOM_25D_DEFAULT_PERMILLE`]) whatever the first-person was
    /// left at, and the holo-tank's zoom never moves the cockpit's.
    zooms: [u16; CAMERAS + PictureKind::StationWalk as usize],
    /// The first-person picture and retained Kitty compositor.
    cockpit_fp: CockpitPicture,
    /// The overhead picture the camera swaps in (G.12b).
    overhead: OverheadPicture,
    /// The fixed-angle 2.5D picture and retained Kitty compositor.
    iso25d: Iso25DPicture,
    /// The match replay / live observer picture and retained Kitty compositor.
    replay_pic: ReplayPicture,
    /// The orbital sky chart picture and retained Kitty compositor.
    chart_pic: ChartPicture,
    /// The armour doll picture and retained Kitty compositor.
    doll_pic: DollPicture,
    /// The 3D Space Holo-Tank picture and retained Kitty compositor (doc 35 cut SF.7).
    holotank_pic: HolotankPicture,
    /// The First-Person Space Bridge Canopy picture and retained Kitty compositor (doc 35 cut SF.7).
    space_cockpit_pic: SpaceCockpitPicture,
    /// The 6-DOF Bow Docking Camera picture and retained Kitty compositor (doc 35 cut SF.7).
    docking_pic: DockingPicture,
    /// The Station & Ship Interior 2.5D/1P walk picture and retained Kitty compositor.
    station_walk_pic: StationWalkPicture,
    /// Dynamic pixel dimensions of the last rendered retained Kitty viewport (up to 1280×720).
    last_25d_size: Option<(usize, usize)>,
    /// The other orders the flight keys made (`FIRE …`, `LOCK …`), oldest
    /// first (G.12b).
    orders: Vec<String>,
    /// Missing projection preserves legacy keys; invalid projection disables them.
    detachment: Option<Option<super::detachment::Detachment>>,
    /// The frame's contacts in the lock cycle's order (G.12b).
    lock_order: Vec<String>,
    /// The frame's lock, by designator.
    frame_lock: Option<String>,
    /// The contact `t` / `T` last locked, until the frame's lock says so: so
    /// two presses inside a pulse walk two contacts, not one twice.
    lock_cursor: Option<String>,
    /// The frame's master gate (G.12a's `weapons_free`, missing reads free),
    /// flipped by `f` until the next frame says.
    weapons_free: bool,
    /// The frame's match is a range (16c `Q-PT1`: the keyframe's `"mode"`),
    /// so the HUD's top line says `RANGE` beside the gate.
    range: bool,
    /// The arena time of the last frame observed.
    seen_t_ms: Option<i64>,
    /// The terminal answered the kitty keyboard protocol's `CSI ? u`.
    keyboard: bool,
    /// The view pushed the protocol: cursor keys report their release, so
    /// a turn is held, not toggled.
    keyboard_pushed: bool,
    /// The terminal confirmed flag 8 after the push (its reply to the
    /// query that follows it): the letters report their release too, so an
    /// `a` / `d` turn is held. Off until the reply, and where the terminal
    /// took the protocol without that flag.
    letters_held: bool,
    /// Bytes for the terminal ahead of the next text frame: the protocol's
    /// push and pop.
    term_bytes: Vec<u8>,
    last_tick: Option<Instant>,
    /// What the last picture sent was: its frame hash, the cell box it went
    /// into, its encoder and the size it was shown at.
    last_sent: Option<SentKey>,
    /// The size the last picture was shown at: the frame's own for kitty
    /// (the terminal scales it), the box-filling size a sixel frame was
    /// encoded up to.
    shown_size: (usize, usize),
    /// The frame width `r` asks for: 640, or 320.
    want: usize,
    frame: Frame,
    /// The encoder of the picture now on screen, and the cell box it is in
    /// (`col`, `row` 1-based, `cols`, `rows`): what a close or a resize has
    /// to clean up after.
    shown: Option<(Encoder, (u16, u16, u16, u16))>,
    /// Where the last picture drew its contacts, for a click on one.
    clickable: Option<click::Shown>,
    /// A sixel box moved or shrank: the next frame goes out under a full
    /// text repaint, which wipes the old picture's pixels.
    wipe_pending: bool,
    /// What the view draws: the engine's producer, instruments and clock.
    picture: Box<dyn Picture>,
    /// Which picture that is (G.5b).
    kind: PictureKind,
    /// When the chart was last asked for while its picture was open, or
    /// `None` when it is due now (G.5b).
    chart_asked: Option<Instant>,
    /// The replay's cursor (G.8).
    replay: ReplayClock,
    /// The view closed: what was on screen, for the caller to free or wipe.
    closed: Option<Encoder>,
    /// `u`: the frame clock runs as fast as it can instead of 20 Hz.
    uncapped: bool,
    /// The knobs from `[pixel]` (G.1b).
    cfg: PixelConfig,
    /// Picture writes in a row slower than a frame.
    slow_streak: u32,
    /// The write before was slow: skip the next frame.
    skip_next: bool,
    /// Stepped down: the narrow frame and the low clock.
    stepped_down: bool,
    /// Since when the writes have kept up, while stepped down.
    clean_since: Option<Instant>,
    /// When the frames of the last second went out: the HUD's measured
    /// frames-per-second, which is what the wire carries (the `sent` total
    /// says nothing about rate).
    sent_at: VecDeque<Instant>,
    /// Whether the first-person cockpit canopy glass overlay is drawn (`b` toggles).
    glass: bool,
    /// The platform's ECM jamming pod state (`Some(true)` on, `Some(false)` off, `None` no pod).
    ecm: Option<bool>,
    /// Whether a lock rule stands (the auto-target `l` arms as `LOCK nearest
    /// WHEN nolock`): the frame's `rules` when it carries them, read off a new
    /// frame only, and `l`'s flip assumed until then — `weapons_free`'s idiom.
    auto_lock_armed: bool,
    /// Whether a fire rule stands (the auto-fire `F` arms as `FIRE ALL WHEN
    /// odds >= 60`), by the same idiom.
    auto_fire_armed: bool,
    /// The slot the held frame's `rules` shows holding the first lock rule:
    /// what `l` removes, so it never removes another rule.
    lock_rule_slot: Option<u8>,
    /// The slots the held frame's `rules` shows holding fire rules, in slot
    /// order: what `F` removes (a hold rule is not auto-fire, and stays).
    fire_rule_slots: Vec<u8>,
    /// Weapon IDs in the held cockpit frame's slot order (`Shift+1`..`Shift+4`
    /// -> `!`, `@`, `#`, `$`).
    weapon_ids: Vec<String>,
    /// When the current `seen_t_ms` cockpit frame was first observed, for
    /// sub-pulse smooth weapon cooldown countdowns.
    frame_arrived_at: Option<Instant>,
    /// Local 60 Hz 6-DOF client docking session (`SF.R16`, `D-35-14`).
    docking_session: Option<mush_pixel::docking::DockingClientSession>,
    /// Whether an active, unclosed `space.docking` keyframe is currently held (`SSH-M-07`).
    docking_active: bool,
    /// Session ID of the most recently submitted `+helm/dock tape` command.
    docking_submitted_session: Option<String>,
    /// The thruster key held down, which the clock steps on with until its release.
    docking_held: Option<Key>,
    /// Retained Kitty cache disabled after repeated `GraphicsImageErr` replies
    /// (HIGH-14): falls back to the bounded single-frame Kitty path.
    retained_disabled: bool,
    /// `(window_start, count)` for repeated `GraphicsImageErr` replies.
    image_err_window: Option<(Instant, u32)>,
    /// Last time a `GraphicsImageErr` was allowed to invalidate retained images.
    last_image_err_rebake: Option<Instant>,
    /// Last `(cols, rows, cell)` actually applied to pixel rendering; changes
    /// are debounced by [`REBAKE_MIN_INTERVAL`].
    applied_geometry: Option<(u16, u16, Option<CellSize>)>,
    /// Last time a resize / `CellSize` change triggered a pixel geometry re-bake.
    last_geometry_rebake: Option<Instant>,
    /// Last painted `StationWalk` key so idle ticks short-circuit before building JSON/frames (`SSH-H-01`).
    station_walk_last_paint: Option<StationWalkPaintKey>,
    /// Waves F*–LR Ground Combat safety-guard & tactical state cached from `arena.cockpit`.
    ground_wrecked: bool,
    ground_power_not_online: bool,
    ground_immobile: bool,
    ground_armed: bool,
    ground_all_dry: bool,
    /// The lock's name and why it is no plain target, when it is a wreck, friendly or neutral.
    ground_lock_reason: Option<(String, super::ground_tactics::NonThreatReason)>,
    ground_weapon_loaded: Vec<bool>,
    ground_live_hostiles: Vec<String>,
    ground_volley_cmds: Vec<String>,
    ground_ambush_cmds: Vec<String>,
    ground_assault_cmds: Vec<String>,
    /// The evade break's heading (degrees) and speed (kph), or `None` when the hull cannot.
    ground_evade: Option<(i64, i64)>,
    ground_ship_sim: Option<String>,
    ground_alert_badge: Option<String>,
    ground_force_tally: (usize, usize, usize),
    /// Waves Z–LR Space Combat tactical state cached from `space.cockpit` + `space.holotank`.
    /// The last `space.cockpit`, for the rows of its orders (Q-53-1).
    space_frame: Option<Value>,
    space_snap: super::space_tactics::SpaceFireSnapshot,
    space_contacts: Vec<super::space_tactics::OrbitalContact>,
    space_torp: super::space_tactics::TorpedoThreatSummary,
    space_salvo: u8,
    /// The cluster rock `Tab` chose for `h` and `y`.
    rock_chosen: Option<String>,
    /// The fire key that asked about the friendly or neutral lock (Q-53-14), and when it asked
    /// or was last held down since.
    fire_asked: Option<(char, Instant)>,
    /// Lines for the scrollback, until the app takes them.
    notices: Vec<String>,
    /// Counters.
    pub stats: Stats,
}

/// Cache key preventing idle `StationWalk` ticks from rebuilding JSON/frames (`SSH-H-01`).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct StationWalkPaintKey {
    pub scene_gen: u64,
    pub cols: u16,
    pub rows: u16,
    pub look_mdeg: i64,
    pub zoom_permille: u16,
    pub cell: Option<CellSize>,
    pub stepped_down: bool,
    pub encoder: Encoder,
}

struct DockingFeedsOverride<'a> {
    inner: &'a dyn Feeds,
    docking_override: Option<Value>,
}

impl Feeds for DockingFeedsOverride<'_> {
    fn feed(&self, name: &str) -> Option<&Value> {
        if name == mush_pixel::docking::SPACE_DOCKING_FEED
            && let Some(ref ov) = self.docking_override
        {
            return Some(ov);
        }
        self.inner.feed(name)
    }
}

/// The keys the app acts on over every picture: the palette, the desks, the mind workshop, the
/// quests, the help, and the page keys, which scroll the text beside the picture.
fn is_global_key(key: Key) -> bool {
    matches!(
        key,
        Key::Ctrl('k' | 'b' | 'f') | Key::F(10..=12) | Key::Char('?') | Key::PgUp | Key::PgDn
    )
}

/// What one docking key asks of the thrusters for a frame, or `None` for any other key.
fn docking_input(key: Key, vz_mmps: i64) -> Option<mush_pixel::docking::DockingClientInput> {
    use mush_pixel::docking::DockingClientInput;
    let none = DockingClientInput::default();
    let overspeed = vz_mmps > super::space_tactics::DOCK_GATE_CLOS_MAX_MMPS;
    Some(match key {
        Key::Char('w' | 'W') => DockingClientInput { trans_y: 1, ..none },
        Key::Char('s' | 'S') => DockingClientInput {
            trans_y: -1,
            ..none
        },
        Key::Char('a' | 'A') => DockingClientInput {
            trans_x: -1,
            ..none
        },
        Key::Char('d' | 'D') => DockingClientInput { trans_x: 1, ..none },
        Key::Up => DockingClientInput {
            pitch_trim: 1,
            ..none
        },
        Key::Down => DockingClientInput {
            pitch_trim: -1,
            ..none
        },
        Key::Left => DockingClientInput {
            yaw_trim: -1,
            ..none
        },
        Key::Right => DockingClientInput {
            yaw_trim: 1,
            ..none
        },
        Key::Char('q' | 'Q') => DockingClientInput {
            roll_trim: -1,
            ..none
        },
        Key::Char('e' | 'E') => DockingClientInput {
            roll_trim: 1,
            ..none
        },
        // Wave FI / FZ: block Closure Forward when already exceeding 800 mm/s!
        Key::Char('r' | 'R') if !overspeed => DockingClientInput {
            closure_pulse: 1,
            ..none
        },
        Key::Char('f' | 'F') => DockingClientInput {
            closure_pulse: -1,
            ..none
        },
        Key::Char('x' | 'X') => DockingClientInput {
            toggle_dampeners: true,
            ..none
        },
        _ => return None,
    })
}

impl Default for PixelView {
    fn default() -> Self {
        Self::new()
    }
}

impl PixelView {
    /// A closed view with the probe not sent.
    #[must_use]
    pub fn new() -> PixelView {
        PixelView {
            probe: Probe::NotSent,
            graphics: Graphics::default(),
            da1: None,
            cell: None,
            choice: EncoderChoice::Auto,
            active: false,
            look_turn: 0,
            look_mdeg: 0,
            helm: Helm::new(),
            throttle: Throttle::new(),
            camera: CockpitCamera::FirstPerson,
            zooms: {
                let mut zooms = [1000; CAMERAS + PictureKind::StationWalk as usize];
                zooms[zoom_slot(PictureKind::Cockpit, CockpitCamera::Tactical25D)] =
                    ZOOM_25D_DEFAULT_PERMILLE;
                zooms
            },
            cockpit_fp: CockpitPicture::new(),
            overhead: OverheadPicture::new(),
            iso25d: Iso25DPicture::new(),
            replay_pic: ReplayPicture::new(),
            chart_pic: ChartPicture::new(),
            doll_pic: DollPicture::new(),
            holotank_pic: HolotankPicture::new(),
            space_cockpit_pic: SpaceCockpitPicture::new(),
            docking_pic: DockingPicture::new(),
            station_walk_pic: StationWalkPicture::new(),
            last_25d_size: None,
            orders: Vec::new(),
            detachment: None,
            lock_order: Vec::new(),
            frame_lock: None,
            lock_cursor: None,
            weapons_free: true,
            range: false,
            seen_t_ms: None,
            keyboard: false,
            keyboard_pushed: false,
            letters_held: false,
            term_bytes: Vec::new(),
            last_tick: None,
            last_sent: None,
            want: FRAME_W,
            shown_size: (FRAME_W, FRAME_W * 3 / 4),
            frame: Frame::new(FRAME_W, FRAME_W * 3 / 4),
            shown: None,
            clickable: None,
            wipe_pending: false,
            picture: Box::new(CockpitPicture::new()),
            kind: PictureKind::Cockpit,
            chart_asked: None,
            replay: ReplayClock::default(),
            closed: None,
            uncapped: false,
            cfg: PixelConfig::default(),
            slow_streak: 0,
            skip_next: false,
            stepped_down: false,
            clean_since: None,
            sent_at: VecDeque::new(),
            glass: true,
            ecm: None,
            auto_lock_armed: false,
            auto_fire_armed: false,
            lock_rule_slot: None,
            fire_rule_slots: Vec::new(),
            weapon_ids: Vec::new(),
            frame_arrived_at: None,
            docking_session: None,
            docking_active: false,
            docking_submitted_session: None,
            docking_held: None,
            retained_disabled: false,
            image_err_window: None,
            last_image_err_rebake: None,
            applied_geometry: None,
            last_geometry_rebake: None,
            station_walk_last_paint: None,
            ground_wrecked: false,
            ground_power_not_online: false,
            ground_immobile: false,
            ground_armed: true,
            ground_all_dry: false,
            ground_lock_reason: None,
            ground_weapon_loaded: Vec::new(),
            ground_live_hostiles: Vec::new(),
            ground_volley_cmds: Vec::new(),
            ground_ambush_cmds: Vec::new(),
            ground_assault_cmds: Vec::new(),
            ground_evade: None,
            ground_ship_sim: None,
            ground_alert_badge: None,
            ground_force_tally: (0, 0, 0),
            space_frame: None,
            space_snap: super::space_tactics::SpaceFireSnapshot::default(),
            space_contacts: Vec::new(),
            space_torp: super::space_tactics::TorpedoThreatSummary::default(),
            space_salvo: 1,
            rock_chosen: None,
            fire_asked: None,
            notices: Vec::new(),
            stats: Stats::default(),
        }
    }

    /// Synchronize the local 60 Hz [`mush_pixel::docking::DockingClientSession`] with a
    /// `space.docking` keyframe value directly (called on frame arrival so key presses
    /// before the next paint see the live/closed state immediately, `SSH-C-05` / `SSH-M-07`).
    pub fn observe_docking(&mut self, dock_feed: &Value) {
        let is_closed = dock_feed.is_null()
            || dock_feed.get("closed").and_then(Value::as_bool) == Some(true)
            || dock_feed.get("refused").and_then(Value::as_bool) == Some(true)
            || dock_feed.as_object().is_some_and(serde_json::Map::is_empty);
        if is_closed {
            self.docking_session = None;
            self.docking_active = false;
            return;
        }
        self.docking_active = true;
        let Some(feed_sid) = dock_feed
            .get("session_id")
            .and_then(Value::as_str)
            .filter(|s| !s.is_empty())
        else {
            self.docking_session = None;
            return;
        };
        if self
            .docking_session
            .as_ref()
            .is_none_or(|s| s.session_id.as_str() != feed_sid)
        {
            self.docking_session = Some(mush_pixel::docking::DockingClientSession::from_feed(
                dock_feed,
            ));
        }
    }

    /// Synchronize the local 60 Hz [`mush_pixel::docking::DockingClientSession`] with the
    /// `space.docking` feed keyframe (`SF.R16`, `D-35-14`).
    pub fn sync_docking_session(&mut self, feeds: &dyn Feeds) {
        let Some(dock_feed) = feeds.feed(mush_pixel::docking::SPACE_DOCKING_FEED) else {
            self.docking_session = None;
            self.docking_active = false;
            return;
        };
        self.observe_docking(dock_feed);
    }

    /// Synchronize cached Space Combat / Orbital Radar / Mining state from the
    /// latest `space.cockpit` and `space.holotank` keyframes (Waves Z–LR).
    pub fn observe_space(&mut self, space: Option<&Value>, holotank: Option<&Value>) {
        self.space_frame = space.cloned();
        self.space_snap = space
            .map(super::space_tactics::SpaceFireSnapshot::decode)
            .unwrap_or_default();
        self.space_contacts = super::space_tactics::extract_orbital_contacts(space, holotank);
        self.space_torp = super::space_tactics::summarize_torpedo_threat(
            &self.space_snap,
            space,
            holotank,
            self.docking_active,
        );
    }

    /// The cluster rock `h` and `y` act on in `contacts`: the held lock when it is one, the
    /// rock `Tab` chose, or the nearest (B-143: outside a bubble the feed carries no lock).
    #[must_use]
    pub fn target_rock<'a>(
        &self,
        contacts: &'a [super::space_tactics::OrbitalContact],
        snap: &super::space_tactics::SpaceFireSnapshot,
    ) -> Option<&'a str> {
        super::space_tactics::target_rock(
            contacts,
            snap.lock_id.as_deref(),
            self.rock_chosen.as_deref(),
        )
    }

    /// The locked derelict, which `+helm/approach` takes. It takes no other lock.
    fn locked_derelict(&self) -> Option<&str> {
        self.space_snap.lock_id.as_deref().filter(|lid| {
            self.space_contacts
                .iter()
                .any(|c| c.id.eq_ignore_ascii_case(lid) && c.is_derelict())
        })
    }

    /// Whether the server takes `line` now. When it does not, the notice says why, in its words.
    fn may_order(&mut self, line: &str) -> bool {
        let refusal = super::space_orders::order_refusal(self.space_frame.as_ref(), line);
        let open = refusal.is_none();
        self.notices.extend(refusal);
        open
    }

    /// Give an order of the bridge, or say why it is off and send nothing (Q-53-1).
    fn order(&mut self, line: impl Into<String>) {
        let line = line.into();
        if self.may_order(&line) {
            self.orders.push(line);
        }
    }

    /// `h` in an encounter: match speed with the lock. Without one she takes the ship that hails as her
    /// lock first. The server judges the guidance then, since this frame has no lock to judge it by.
    fn match_speed(&mut self) {
        let bridge = &self.space_snap.bridge;
        let hails = bridge.hailed_by.as_ref();
        if let Some(id) = hails.filter(|_| self.space_snap.lock_id.is_none()) {
            let lock = format!("+tac/lock {id}");
            if self.may_order(&lock) && self.may_order("+helm/thrust") {
                self.orders.push(lock);
                self.orders.push("+helm/guidance match".to_owned());
            }
        } else {
            self.order("+helm/guidance match");
        }
    }

    /// Give `verb` for the cluster rock, if there is one. She pays for a burn to the rock she is
    /// matched to already, and an approach drops the match (B-321), so then it only says so. Too near
    /// that rock for a drone launch, the approach is what the server asks for, so it goes out.
    fn order_rock(&mut self, verb: &str, rock: Option<String>) {
        let Some(rock) = rock else { return };
        let mining = self.space_snap.mining.as_ref();
        let matched = mining.and_then(|m| m.matched_rock.as_deref());
        let stands_off = verb == "approach"
            && self.space_contacts.iter().any(|c| {
                c.id.eq_ignore_ascii_case(&rock)
                    && c.range_km < super::space_tactics::DRONE_LAUNCH_STANDOFF_KM
            });
        if matched.is_some_and(|id| id.eq_ignore_ascii_case(&rock)) && !stands_off {
            self.notices
                .push(format!("Already matched to rock {rock}."));
        } else {
            self.order(format!("+helm/{verb} {rock}"));
        }
    }

    /// Choose the next (`dir` 1) or previous rock of the cluster, by name.
    fn choose_rock(&mut self, dir: i8) {
        let mut rocks: Vec<&str> = self
            .space_contacts
            .iter()
            .filter(|c| c.is_rock() && super::space_tactics::is_cluster_pocket_id(&c.id))
            .map(|c| c.id.as_str())
            .collect();
        rocks.sort_unstable();
        let Some(now) = self.target_rock(&self.space_contacts, &self.space_snap) else {
            return;
        };
        let at = rocks.iter().position(|id| *id == now).unwrap_or(0);
        let next = if dir < 0 {
            at + rocks.len() - 1
        } else {
            at + 1
        } % rocks.len();
        self.rock_chosen = Some(rocks[next].to_string());
        self.last_sent = None;
    }

    /// Whether a fire key fires now. At a wreck it says why not; at a friendly or a neutral
    /// the first press names the relation and the second fires (Q-53-14).
    fn fire_confirmed(&mut self, key: char, held_down: bool, now: Instant) -> bool {
        use super::ground_tactics::NonThreatReason;
        let Some((name, reason)) = self.ground_lock_reason.clone() else {
            return true;
        };
        if reason == NonThreatReason::Wreck {
            self.notices
                .push(format!("{name} is {}. Nothing was fired.", reason.words()));
            return false;
        }
        // `g` and `G` are one key: letting go of Shift turns a held `G` into `g`.
        let key = key.to_ascii_lowercase();
        let asked = self
            .fire_asked
            .map(|(by, at)| (by, now.saturating_duration_since(at)))
            .filter(|(_, since)| *since <= FIRE_CONFIRM_WINDOW);
        if let Some((by, since)) = asked {
            // A key held down is still its first press. A terminal that does not report held
            // letters sends the same key again and again.
            if held_down || (!self.letters_held() && by == key && since < FIRE_HELD_GAP) {
                self.fire_asked = Some((key, now));
                return false;
            }
            self.fire_asked = None;
            return true;
        }
        self.fire_asked = Some((key, now));
        let again = if self.letters_held() {
            "Press a fire key again to fire on it."
        } else {
            "Let go, then press a fire key again after a second to fire on it."
        };
        self.notices
            .push(format!("{name} is {}. {again}", reason.words()));
        false
    }

    /// Take the lines the keys had to say, for the scrollback.
    pub fn take_notices(&mut self) -> Vec<String> {
        std::mem::take(&mut self.notices)
    }

    /// Current selected torpedo salvo count (`1`, `2`, or `4`).
    #[must_use]
    pub fn space_salvo(&self) -> u8 {
        self.space_salvo
    }

    /// Clear any live client docking session (e.g. when a `"closed": true` / `"refused": true`
    /// terminal `space.docking` keyframe arrives, `SSH-C-05`).
    pub fn clear_docking_session(&mut self) {
        self.docking_session = None;
        self.docking_active = false;
        self.last_sent = None;
    }

    /// Compute the current `StationWalk` paint key if the view is active and ready to draw.
    pub fn station_walk_paint_key(
        &mut self,
        scene_gen: u64,
        cols: u16,
        rows: u16,
        now: Instant,
    ) -> Option<StationWalkPaintKey> {
        if !self.active || self.kind != PictureKind::StationWalk {
            return None;
        }
        let encoder = self.encoder(now)?;
        Some(StationWalkPaintKey {
            scene_gen,
            cols: cols.min(crate::caps::MAX_WIDTH),
            rows: rows.min(crate::caps::MAX_HEIGHT),
            look_mdeg: self.look_mdeg,
            zoom_permille: self.zoom_permille(),
            cell: self.cell,
            stepped_down: self.stepped_down || self.want == FRAME_W_LO,
            encoder,
        })
    }

    /// Whether the `StationWalk` scene is unchanged since the last paint (`SSH-H-01`).
    #[must_use]
    pub fn station_walk_is_unchanged(&self, key: StationWalkPaintKey) -> bool {
        self.station_walk_last_paint == Some(key)
    }

    /// Record that `StationWalk` was painted for `key` (`SSH-H-01`).
    pub fn mark_station_walk_painted(&mut self, key: StationWalkPaintKey) {
        self.station_walk_last_paint = Some(key);
    }

    /// Inspect the active 60 Hz client docking session, if any (`SF.R16`).
    #[must_use]
    pub fn docking_session(&self) -> Option<&mush_pixel::docking::DockingClientSession> {
        self.docking_session.as_ref()
    }

    /// Whether an active, unclosed `space.docking` session is currently open.
    #[must_use]
    pub fn docking_active(&self) -> bool {
        self.docking_active || self.docking_session.is_some()
    }

    /// The frame clock's wait: `[pixel]`'s clock (20 Hz, in either encoder),
    /// its low clock while stepped down, 60 Hz (`16 ms`) in [`PictureKind::Docking`],
    /// or ~1 ms when uncapped.
    #[must_use]
    pub fn interval(&self) -> Duration {
        if self.uncapped {
            FRAME_INTERVAL_UNCAPPED
        } else if self.kind == PictureKind::Docking && !self.stepped_down {
            Duration::from_millis(16)
        } else if self.kind == PictureKind::Replay && self.replay.playing {
            REPLAY_PLAY_INTERVAL
        } else if matches!(
            self.kind,
            PictureKind::Chart | PictureKind::Replay | PictureKind::Doll
        ) {
            // Bucket B's clock: a diagram, redrawn on change.
            self.picture.interval()
        } else if self.stepped_down {
            self.cfg.low_interval
        } else {
            self.cfg.frame_interval
        }
    }

    /// Take `[pixel]`'s knobs (G.1b). Turning the diagnostics off also
    /// drops an uncapped clock.
    pub fn set_config(&mut self, cfg: PixelConfig) {
        self.cfg = cfg;
        if !cfg.diagnostics {
            self.uncapped = false;
        }
    }

    /// The knobs in force.
    #[must_use]
    pub fn config(&self) -> PixelConfig {
        self.cfg
    }

    /// Whether the view is stepped down.
    #[must_use]
    pub fn stepped_down(&self) -> bool {
        self.stepped_down
    }

    /// **The step-down** (doc 21 §3.4, cut G.1b): a picture write that took
    /// longer than a frame means the link is not keeping up — russh stops
    /// taking a channel's data once the client's window is full, so the write
    /// waits — and the next frame is skipped; [`PixelConfig::step_down_after`]
    /// such writes in a row step the view down to the narrow frame
    /// ([`FRAME_W_LO`]) and the low clock; writes that keep up for
    /// [`PixelConfig::step_up_after`] step it back up. Returns what changed,
    /// for the box's counters.
    pub fn write_took(&mut self, took: Duration, now: Instant) -> StepChange {
        if took > self.interval() {
            self.skip_next = true;
            self.slow_streak = self.slow_streak.saturating_add(1);
            self.clean_since = None;
            if !self.stepped_down && self.slow_streak >= self.cfg.step_down_after {
                self.stepped_down = true;
                self.stats.step_downs += 1;
                self.last_sent = None;
                self.station_walk_last_paint = None;
                return StepChange::Down;
            }
            return StepChange::Skip;
        }
        self.slow_streak = 0;
        if self.stepped_down {
            let since = *self.clean_since.get_or_insert(now);
            if now.saturating_duration_since(since) >= self.cfg.step_up_after {
                self.stepped_down = false;
                self.clean_since = None;
                self.last_sent = None;
                self.station_walk_last_paint = None;
                return StepChange::Up;
            }
        }
        StepChange::None
    }

    /// Whether the clock is uncapped.
    #[must_use]
    pub fn uncapped(&self) -> bool {
        self.uncapped
    }

    /// The size of the frame last drawn, in pixels (`r` takes effect at the
    /// next frame).
    #[must_use]
    pub fn size(&self) -> (usize, usize) {
        if let Some(sz) = self.last_25d_size {
            return sz;
        }
        (self.frame.width(), self.frame.height())
    }

    /// Frames sent in the second before `now`.
    #[must_use]
    pub fn fps(&self, now: Instant) -> usize {
        self.sent_at
            .iter()
            .filter(|at| now.saturating_duration_since(**at) < Duration::from_secs(1))
            .count()
    }

    // ---- the probe -------------------------------------------------------

    /// The probe bytes went out at `now`.
    pub fn probe_sent(&mut self, now: Instant) {
        if self.probe == Probe::NotSent {
            self.probe = Probe::Sent(now);
        }
    }

    /// The graphics query was answered: the probe is over, kitty or not.
    pub fn graphics_reply(&mut self, ok: bool) {
        if matches!(self.probe, Probe::Sent(_)) {
            self.graphics.kitty = ok;
            self.probe = Probe::Done;
        }
    }

    /// The kitty keyboard protocol's flags reply arrived. Before the push
    /// it is the probe's: hold-to-turn is possible on this terminal. After
    /// it, it answers the query that followed the push and says which flags
    /// the terminal took: the `a` / `d` turn is held where flag 8 (all keys
    /// as escape codes) is among them, toggled otherwise (`W-G12-1`).
    pub fn keyboard_reply(&mut self, flags: u16) {
        if self.probe == Probe::NotSent {
            return;
        }
        if self.keyboard_pushed {
            self.letters_held = flags & 8 != 0;
        } else {
            self.keyboard = true;
        }
    }

    /// The cell-size report arrived (it precedes the DA1 reply).
    pub fn cell_size(&mut self, cell: CellSize) {
        if self.probe != Probe::NotSent && self.cell != Some(cell) {
            self.cell = Some(cell);
        }
    }

    /// Set the cell size directly from SSH `pty-req` or `window-change` pixel
    /// dimensions (available even before the `CSI 16 t` probe runs).
    pub fn set_cell_size(&mut self, cell: CellSize) {
        if self.cell != Some(cell) {
            self.cell = Some(cell);
            if self.applied_geometry.is_none() {
                self.last_sent = None;
            }
            self.station_walk_last_paint = None;
        }
    }

    /// Whether repeated `GraphicsImageErr` replies have disabled the retained
    /// Kitty cache for this session (HIGH-14).
    #[must_use]
    pub fn retained_disabled(&self) -> bool {
        self.retained_disabled
    }

    /// A `q=1` Kitty graphics error reply named `image_id` as missing or
    /// evicted from terminal storage quota: mark it for re-upload on the next
    /// tick, rate-limited by [`REBAKE_MIN_INTERVAL`]. Repeated errors disable
    /// the retained Kitty cache for this session (HIGH-14).
    pub fn graphics_image_err(&mut self, image_id: u32) {
        self.graphics_image_err_at(image_id, Instant::now());
    }

    /// [`graphics_image_err`](Self::graphics_image_err) at an explicit clock
    /// instant (used by unit tests).
    pub fn graphics_image_err_at(&mut self, image_id: u32, now: Instant) {
        if self.retained_disabled {
            return;
        }
        let count = match self.image_err_window {
            Some((start, n)) if now.saturating_duration_since(start) < IMAGE_ERR_WINDOW => {
                let next = n.saturating_add(1);
                self.image_err_window = Some((start, next));
                next
            }
            _ => {
                self.image_err_window = Some((now, 1));
                1
            }
        };
        if count >= IMAGE_ERR_DISABLE_AFTER {
            self.retained_disabled = true;
            let cleanup = self.cleanup_25d_bytes();
            if !cleanup.is_empty() {
                self.term_bytes.extend_from_slice(&cleanup);
            }
            self.last_25d_size = None;
            self.last_sent = None;
            return;
        }
        if self
            .last_image_err_rebake
            .is_some_and(|at| now.saturating_duration_since(at) < REBAKE_MIN_INTERVAL)
        {
            return;
        }
        self.last_image_err_rebake = Some(now);
        self.cockpit_fp.invalidate_image(image_id);
        self.overhead.invalidate_image(image_id);
        self.iso25d.invalidate_image(image_id);
        self.replay_pic.invalidate_image(image_id);
        self.chart_pic.invalidate_image(image_id);
        self.doll_pic.invalidate_image(image_id);
        self.holotank_pic.invalidate_image(image_id);
        self.space_cockpit_pic.invalidate_image(image_id);
        self.docking_pic.invalidate_image(image_id);
        self.station_walk_pic.invalidate_image(image_id);
        self.last_sent = None;
        self.station_walk_last_paint = None;
    }

    /// Emit Kitty delete commands for all retained images and placements owned
    /// by the first-person, overhead, 2.5D, replay, chart, doll, and space compositors.
    pub fn cleanup_25d_bytes(&mut self) -> Vec<u8> {
        let mut out = self.cockpit_fp.cleanup_kitty_bytes();
        out.extend(self.overhead.cleanup_kitty_bytes());
        out.extend(self.iso25d.cleanup_kitty_bytes());
        out.extend(self.replay_pic.cleanup_kitty_bytes());
        out.extend(self.chart_pic.cleanup_kitty_bytes());
        out.extend(self.doll_pic.cleanup_kitty_bytes());
        out.extend(self.holotank_pic.cleanup_kitty_bytes());
        out.extend(self.space_cockpit_pic.cleanup_kitty_bytes());
        out.extend(self.docking_pic.cleanup_kitty_bytes());
        out.extend(self.station_walk_pic.cleanup_kitty_bytes());
        out
    }

    /// The DA1 reply arrived: if the graphics answer has not, it never will.
    /// Its attributes are recorded either way, so a terminal that answered
    /// kitty OK first still reports whether it draws sixel.
    pub fn device_attributes(&mut self, da1: DeviceAttributes) {
        if self.probe == Probe::NotSent {
            return;
        }
        self.graphics.sixel = da1.sixel();
        self.da1 = Some(da1);
        self.probe = Probe::Done;
    }

    /// Where the probe stands at `now` (a `Sent` older than
    /// [`PROBE_TIMEOUT`] is `Done`, having found nothing, from here on).
    pub fn probe(&mut self, now: Instant) -> Probe {
        if let Probe::Sent(at) = self.probe
            && now.saturating_duration_since(at) >= PROBE_TIMEOUT
        {
            self.probe = Probe::Done;
        }
        self.probe
    }

    /// What the probe found so far.
    #[must_use]
    pub fn graphics(&self) -> Graphics {
        self.graphics
    }

    /// The encoder this connection's pictures go out in: the player's forced
    /// one, or the probe's once it is over; `None` while the probe runs, when
    /// the terminal showed none we have, or with `@pixel/encoder off`.
    pub fn encoder(&mut self, now: Instant) -> Option<Encoder> {
        self.probe(now);
        self.current_encoder()
    }

    /// [`encoder`](Self::encoder) as it stands, without aging the probe.
    fn current_encoder(&self) -> Option<Encoder> {
        self.choice
            .encoder((self.probe == Probe::Done).then_some(self.graphics))
    }

    /// What `@pixel/encoder` set.
    #[must_use]
    pub fn choice(&self) -> EncoderChoice {
        self.choice
    }

    /// `@pixel/encoder <choice>`: a change closes an open view, so the next
    /// `^G` opens in the new encoder and the old picture is cleaned up as
    /// any close is.
    pub fn set_choice(&mut self, choice: EncoderChoice) {
        if choice != self.choice && self.active {
            self.close();
        }
        self.choice = choice;
    }

    /// What the probe found, in the words the HUD and `@pixel/encoder` use.
    pub fn probe_words(&mut self, now: Instant) -> &'static str {
        match (self.probe(now), self.graphics) {
            (Probe::NotSent, _) => "not probed",
            (Probe::Sent(_), _) => "probing",
            (Probe::Done, Graphics { kitty: true, .. }) => "kitty graphics OK",
            (Probe::Done, Graphics { sixel: true, .. }) => "sixel graphics OK",
            (Probe::Done, _) => "no terminal graphics",
        }
    }

    // ---- open / close / keys ---------------------------------------------

    /// Whether the picture is on screen.
    #[must_use]
    pub fn is_active(&self) -> bool {
        self.active
    }

    /// The chat line opened over the view: a turn in progress stops where
    /// the picture shows the tank, and the look stops swinging, so nothing
    /// steers while the pilot types.
    pub fn chat_opened(&mut self, now: Instant) {
        self.helm.stop(now);
        self.look_turn = 0;
        self.docking_held = None;
    }

    /// The camera's heading as the view draws it, millidegrees: the frame's
    /// heading carried by the helm's prediction, plus the look.
    #[must_use]
    pub fn camera_mdeg(&self, cockpit: Option<&Value>, now: Instant) -> i64 {
        let heading = cockpit
            .and_then(|c| c.get("heading_mdeg"))
            .and_then(Value::as_i64)
            .unwrap_or(0);
        (self.helm.predicted(now).unwrap_or(heading) + self.look_mdeg).rem_euclid(360_000)
    }

    /// Which picture the view draws.
    #[must_use]
    pub fn kind(&self) -> PictureKind {
        self.kind
    }

    /// `^G` on a screen whose picture is `kind`: open the view on it, or
    /// close it.
    pub fn toggle_for(&mut self, kind: PictureKind, now: Instant) -> bool {
        if !self.active && kind != self.kind {
            self.set_kind_internal(kind);
        }
        self.chart_asked = None;
        self.toggle(now)
    }

    /// Switch the picture kind (`Chart`, `Holotank`, `SpaceCockpit`, `Docking`, etc.)
    /// and clean up any previously displayed Kitty graphics for the old kind (`D-35-16`).
    fn set_kind_internal(&mut self, kind: PictureKind) {
        let cleanup_ch = self.chart_pic.cleanup_kitty_bytes();
        if !cleanup_ch.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_ch);
        }
        let cleanup_ht = self.holotank_pic.cleanup_kitty_bytes();
        if !cleanup_ht.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_ht);
        }
        let cleanup_sc = self.space_cockpit_pic.cleanup_kitty_bytes();
        if !cleanup_sc.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_sc);
        }
        let cleanup_dk = self.docking_pic.cleanup_kitty_bytes();
        if !cleanup_dk.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_dk);
        }
        let cleanup_sw = self.station_walk_pic.cleanup_kitty_bytes();
        if !cleanup_sw.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_sw);
        }
        self.kind = kind;
        self.docking_held = None;
        self.picture = match kind {
            PictureKind::Cockpit => Box::new(CockpitPicture::new()),
            PictureKind::Chart => Box::new(ChartPicture::new()),
            PictureKind::Replay => Box::new(ReplayPicture::new()),
            PictureKind::Doll => Box::new(DollPicture::new()),
            PictureKind::Holotank => Box::new(HolotankPicture::new()),
            PictureKind::SpaceCockpit => Box::new(SpaceCockpitPicture::new()),
            PictureKind::Docking => Box::new(DockingPicture::new()),
            PictureKind::StationWalk => Box::new(StationWalkPicture::new()),
        };
        self.last_sent = None;
        self.station_walk_last_paint = None;
        self.chart_asked = None;
    }

    /// Switch the active picture kind in place without closing the viewport
    /// (used for Bridge Helm handoff between `StationWalk` and `SpaceCockpit`).
    pub fn switch_kind_live(&mut self, kind: PictureKind) {
        if kind != self.kind {
            self.set_kind_internal(kind);
        }
    }

    /// Whether the terminal confirmed Kitty keyboard flag 8 for held letter releases.
    #[must_use]
    pub fn letters_held(&self) -> bool {
        self.keyboard_pushed && self.letters_held
    }

    /// Mark the cached frame hash dirty so the next tick repaints immediately.
    pub fn invalidate_last_sent(&mut self) {
        self.last_sent = None;
        self.station_walk_last_paint = None;
    }

    /// Cycle the view mode (`v` toggle) across the orbital/space views (`Chart` $\to$
    /// `Holotank` $\to$ `SpaceCockpit` $\to$ `Docking` $\to$ `Chart`) without consuming
    /// any of the 13 digit screen slots (`SF.R3`, `D-35-16`).
    pub fn cycle_space_view(&mut self) {
        let next = match self.kind {
            PictureKind::Chart => PictureKind::Holotank,
            PictureKind::Holotank => PictureKind::SpaceCockpit,
            PictureKind::SpaceCockpit => PictureKind::Docking,
            PictureKind::Docking => PictureKind::Chart,
            other => other,
        };
        if next != self.kind {
            self.set_kind_internal(next);
        }
    }

    /// Close the view if it is open on `kind` (G.8: the replay closed under
    /// its picture).
    pub fn close_kind(&mut self, kind: PictureKind) {
        if self.active && self.kind == kind {
            self.close();
        }
    }

    /// Whether a picture could be drawn now: a forced encoder, or the probe's
    /// (without aging a probe still running; [`Self::encoder`] does that).
    #[must_use]
    pub fn can_draw(&self) -> bool {
        self.current_encoder().is_some()
    }

    /// **Hide the view** (doc 21 cut G.12b: screen 0 switched away from, or
    /// `p` for the text cockpit): a close — the image freed or wiped, the
    /// keyboard protocol popped, a turn stopped where the picture shows the
    /// tank — with everything else kept for when it shows again.
    pub fn hide(&mut self) {
        if self.active {
            self.close();
        }
    }

    /// **Read the held cockpit frame** (G.12b): the helm's and the throttle's
    /// truth, the lock cycle's contacts and lock, and the master gate and the
    /// standing lock and fire rules — those only off a new frame (by its arena
    /// time), so `f`'s, `l`'s and `F`'s flips stand until the sim has answered
    /// them.
    pub fn observe(&mut self, cockpit: &Value, now: Instant) {
        self.detachment = cockpit.get("detachment").map(super::detachment::decode);
        self.helm.observe(cockpit, now);
        self.throttle.observe(cockpit);
        self.lock_order = lock_order(cockpit);
        self.frame_lock = cockpit
            .get("lock_designator")
            .and_then(Value::as_str)
            .map(str::to_string);
        if self.lock_cursor.is_some() && self.lock_cursor == self.frame_lock {
            self.lock_cursor = None;
        }
        // 16c Q-PT1: the match's public mode, every frame.
        self.range = cockpit.get("mode").and_then(Value::as_str) == Some("range");
        self.ecm = cockpit
            .get("ecm")
            .and_then(Value::as_str)
            .and_then(|s| match s {
                "on" => Some(true),
                "off" => Some(false),
                _ => None,
            });
        self.weapon_ids = cockpit
            .get("weapons")
            .and_then(Value::as_array)
            .into_iter()
            .flatten()
            .filter_map(|w| w.get("id").and_then(Value::as_str).map(str::to_string))
            .collect();
        // Waves F*–LR Ground Combat safety-guard and tactical state cache.
        self.ground_wrecked = super::ground_tactics::is_ground_wrecked(cockpit);
        self.ground_power_not_online = super::ground_tactics::is_ground_power_not_online(cockpit);
        self.ground_immobile = super::ground_tactics::is_ground_immobile(cockpit);
        let has_weapons_field = cockpit.get("weapons").is_some() || cockpit.get("armed").is_some();
        self.ground_armed = if has_weapons_field {
            super::ground_tactics::is_ground_armed(cockpit)
        } else {
            true
        };
        self.ground_all_dry = if has_weapons_field {
            super::ground_tactics::is_ground_all_dry(cockpit)
        } else {
            false
        };
        let lock_reason = super::ground_tactics::locked_non_threat_reason(cockpit)
            .map(|reason| (self.frame_lock.clone().unwrap_or_default(), reason));
        if lock_reason != self.ground_lock_reason {
            // Another lock, or another relation: the question starts over.
            self.fire_asked = None;
            self.ground_lock_reason = lock_reason;
        }
        self.ground_weapon_loaded = cockpit
            .get("weapons")
            .and_then(Value::as_array)
            .into_iter()
            .flatten()
            .map(super::ground_tactics::weapon_has_ammo)
            .collect();
        self.ground_live_hostiles = super::ground_tactics::list_live_hostiles(cockpit)
            .into_iter()
            .filter_map(|c| {
                c.get("designator")
                    .and_then(Value::as_str)
                    .map(str::to_string)
            })
            .collect();
        self.ground_volley_cmds = super::ground_tactics::evaluate_ground_volley_plan(cockpit)
            .map(|p| p.commands)
            .unwrap_or_default();
        self.ground_ambush_cmds =
            super::ground_tactics::build_ground_stance_commands(cockpit, "ambush");
        self.ground_assault_cmds =
            super::ground_tactics::build_ground_stance_commands(cockpit, "assault");
        self.ground_evade = super::ground_tactics::evade_break(cockpit);
        self.ground_ship_sim = super::ground_tactics::format_ship_sim_banner(cockpit);
        self.ground_alert_badge = super::ground_tactics::evaluate_ground_alerts(cockpit)
            .into_iter()
            .next()
            .map(|a| a.label);
        self.ground_force_tally = super::ground_tactics::summarize_force_balance(cockpit);
        let t_ms = cockpit.get("t_ms").and_then(Value::as_i64);
        if t_ms.is_none() || t_ms != self.seen_t_ms {
            self.seen_t_ms = t_ms;
            self.frame_arrived_at = Some(now);
            self.weapons_free = cockpit
                .get("weapons_free")
                .and_then(Value::as_bool)
                .unwrap_or(true);
            // The standing rules, the same way: a frame without `rules` says
            // nothing about them, so `l`'s and `F`'s flips stand.
            if let Some(slots) = super::render::rule_slots(cockpit) {
                let held = |want: &'static str| {
                    (1u8..)
                        .zip(slots)
                        .filter(move |(_, action)| *action == Some(want))
                        .map(|(slot, _)| slot)
                };
                self.lock_rule_slot = held("lock").next();
                self.fire_rule_slots = held("fire").collect();
                self.auto_lock_armed = self.lock_rule_slot.is_some();
                self.auto_fire_armed = !self.fire_rule_slots.is_empty();
            }
        }
    }

    /// Milliseconds elapsed since the current `arena.cockpit` frame arrived,
    /// clamped to `0..=950` for sub-pulse smooth weapon cooldown countdowns.
    #[must_use]
    pub fn frame_elapsed_ms(&self, now: Instant) -> i64 {
        self.frame_arrived_at.map_or(0, |at| {
            i64::try_from(now.saturating_duration_since(at).as_millis())
                .unwrap_or(0)
                .clamp(0, 950)
        })
    }

    /// The current picture's zoom factor in permille (`1000` = `1.0x`).
    #[must_use]
    pub fn zoom_permille(&self) -> u16 {
        self.zooms[zoom_slot(self.kind, self.camera)]
    }

    /// Whether the first-person cockpit canopy glass overlay is enabled.
    #[must_use]
    pub fn glass(&self) -> bool {
        self.glass
    }

    /// The cockpit's camera (G.12b).
    #[must_use]
    pub fn camera(&self) -> CockpitCamera {
        self.camera
    }

    /// The master gate as the view takes it (G.12b).
    #[must_use]
    pub fn weapons_free(&self) -> bool {
        self.weapons_free
    }

    /// The tank's throttle, as the view drives it (G.12b).
    #[must_use]
    pub fn throttle(&self) -> &Throttle {
        &self.throttle
    }

    /// The replay's cursor (G.8).
    #[must_use]
    pub fn replay(&self) -> ReplayClock {
        self.replay
    }

    /// Put the replay's cursor at `t_ms` (clamped to the match) and pause it:
    /// a step, a seek, or the picture opening on the panes' keyframe.
    pub fn replay_seek(&mut self, t_ms: i64) {
        self.replay.t_ms = t_ms.clamp(0, self.replay.end_ms.max(0));
        self.replay.playing = false;
    }

    /// Toggle replay play/pause (guarded on `end_ms > 0`, Wave HR/IG).
    pub fn replay_toggle_play(&mut self, now: Instant) {
        if self.replay.end_ms <= 0 {
            self.replay.playing = false;
            return;
        }
        if !self.replay.playing && self.replay.t_ms >= self.replay.end_ms {
            self.replay.t_ms = 0;
        }
        self.replay.playing = !self.replay.playing;
        self.last_tick = Some(now);
    }

    /// Restart replay from `0:00` playing (guarded on `end_ms > 0`).
    pub fn replay_restart(&mut self, now: Instant) {
        if self.replay.end_ms <= 0 {
            return;
        }
        self.replay.t_ms = 0;
        self.replay.playing = true;
        self.last_tick = Some(now);
    }

    /// Where the replay's match ends (the held document's `end_ms`), the
    /// cursor kept inside it.
    pub fn replay_set_end(&mut self, end_ms: i64) {
        self.replay.end_ms = end_ms.max(0);
        self.replay.t_ms = self.replay.t_ms.clamp(0, self.replay.end_ms);
    }

    /// Whether an open chart picture is due to ask for the chart again — on
    /// opening, `r`, and every [`CHART_REFRESH`] — marking it asked if so.
    pub fn chart_refresh_due(&mut self, now: Instant) -> bool {
        if !self.active || self.kind != PictureKind::Chart {
            return false;
        }
        let due = self
            .chart_asked
            .is_none_or(|at| now.saturating_duration_since(at) >= CHART_REFRESH);
        if due {
            self.chart_asked = Some(now);
        }
        due
    }

    /// `^G`: open the view (only where the probe found an encoder) or close
    /// it. Returns whether it is open afterwards.
    pub fn toggle(&mut self, now: Instant) -> bool {
        if self.active {
            self.close();
        } else if self.encoder(now).is_some() {
            self.active = true;
            self.last_tick = Some(now);
            self.last_sent = None;
            if self.keyboard {
                self.term_bytes.extend_from_slice(KEYBOARD_PUSH);
                self.term_bytes.extend_from_slice(KEYBOARD_QUERY);
                self.keyboard_pushed = true;
                self.letters_held = false;
            }
        }
        self.active
    }

    fn close(&mut self) {
        self.active = false;
        self.look_turn = 0;
        self.docking_held = None;
        // A turn in progress stops where the picture showed the tank, and a
        // speed step still inside its gap goes now (G.12b): the frame clock
        // that would have sent it stops with the view.
        self.helm.stop(Instant::now());
        self.throttle.flush(Instant::now());
        if std::mem::take(&mut self.keyboard_pushed) {
            self.term_bytes.extend_from_slice(KEYBOARD_POP);
        }
        let cleanup_fp = self.cockpit_fp.cleanup_kitty_bytes();
        if !cleanup_fp.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_fp);
        }
        let cleanup_oh = self.overhead.cleanup_kitty_bytes();
        if !cleanup_oh.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_oh);
        }
        let cleanup = self.iso25d.cleanup_kitty_bytes();
        if !cleanup.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup);
        }
        let cleanup_rp = self.replay_pic.cleanup_kitty_bytes();
        if !cleanup_rp.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_rp);
        }
        let cleanup_ch = self.chart_pic.cleanup_kitty_bytes();
        if !cleanup_ch.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_ch);
        }
        let cleanup_dl = self.doll_pic.cleanup_kitty_bytes();
        if !cleanup_dl.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_dl);
        }
        let cleanup_ht = self.holotank_pic.cleanup_kitty_bytes();
        if !cleanup_ht.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_ht);
        }
        let cleanup_sc = self.space_cockpit_pic.cleanup_kitty_bytes();
        if !cleanup_sc.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_sc);
        }
        let cleanup_dk = self.docking_pic.cleanup_kitty_bytes();
        if !cleanup_dk.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_dk);
        }
        let cleanup_sw = self.station_walk_pic.cleanup_kitty_bytes();
        if !cleanup_sw.is_empty() {
            self.term_bytes.extend_from_slice(&cleanup_sw);
        }
        self.last_25d_size = None;
        self.letters_held = false;
        self.last_sent = None;
        self.station_walk_last_paint = None;
        self.wipe_pending = false;
        if let Some((encoder, _)) = self.shown.take() {
            self.closed = Some(encoder);
        }
    }

    /// The encoder of the picture a close since the last call took off
    /// screen, if one was shown: the caller frees a kitty image, or repaints
    /// the whole text frame over a sixel one.
    pub fn take_close(&mut self) -> Option<Encoder> {
        self.closed.take()
    }

    /// The encoder of the picture on screen, if any.
    #[must_use]
    pub fn shown(&self) -> Option<Encoder> {
        self.shown.map(|(e, _)| e)
    }

    /// The least zoom of the picture in permille, or `None` for one that does not zoom. A view
    /// that already shows everything stops at 1.0x.
    fn zoom_floor(&self) -> Option<u16> {
        use mush_pixel::replay::ReplayCamera;
        match self.kind {
            PictureKind::Cockpit if self.camera == CockpitCamera::FirstPerson => Some(1000),
            PictureKind::Replay if self.replay.view != ReplayCamera::Iso25d => Some(1000),
            PictureKind::Cockpit
            | PictureKind::Replay
            | PictureKind::Holotank
            | PictureKind::StationWalk => Some(500),
            _ => None,
        }
    }

    /// Whether the picture zooms at all: over one that does not, the wheel scrolls the text.
    #[must_use]
    pub fn has_zoom(&self) -> bool {
        self.zoom_floor().is_some()
    }

    /// Adjust optical/viewport zoom by `delta` permille (used by keyboard `+`/`-`
    /// and SGR mouse wheel events over the pixel viewport).
    pub fn zoom_delta(&mut self, delta: i16) -> bool {
        let Some(floor) = self.zoom_floor() else {
            return false;
        };
        let cur = self.zoom_permille();
        let next = cur
            .max(floor)
            .saturating_add_signed(delta)
            .clamp(floor, 2000);
        if next == cur {
            return false;
        }
        self.zooms[zoom_slot(self.kind, self.camera)] = next;
        self.last_sent = None;
        self.station_walk_last_paint = None;
        true
    }

    /// The text frame wrote into the picture's cell box ([`sixel_box`](Self::sixel_box))
    /// or cleared the screen. A sixel picture there is gone, so the next
    /// tick sends it again; a kitty image sits above the text and is not
    /// touched unless `terminal.clear()` (`CSI 2 J`) wiped the screen.
    pub fn text_touched(&mut self) {
        if self.shown() == Some(Encoder::Sixel) {
            self.last_sent = None;
            self.station_walk_last_paint = None;
        }
        if self.kind == PictureKind::Cockpit && self.camera == CockpitCamera::Tactical25D {
            self.iso25d.invalidate_placements();
            self.last_sent = None;
        } else if self.shown() == Some(Encoder::Kitty) {
            self.last_sent = None;
            self.station_walk_last_paint = None;
        }
    }

    /// The cell box of a sixel picture on screen, 0-based (`x`, `y`, `w`,
    /// `h`), for the backend to watch: a kitty picture needs no watching.
    #[must_use]
    pub fn sixel_box(&self) -> Option<(u16, u16, u16, u16)> {
        match self.shown {
            Some((Encoder::Sixel, (col, row, c, r))) => {
                Some((col.saturating_sub(1), row.saturating_sub(1), c, r))
            }
            Some((Encoder::Kitty, (col, row, c, r)))
                if self.kind == PictureKind::Cockpit
                    && self.camera == CockpitCamera::Tactical25D =>
            {
                Some((col.saturating_sub(1), row.saturating_sub(1), c, r))
            }
            _ => None,
        }
    }

    /// Whether the next picture must go out under a full text repaint (a
    /// sixel box moved or shrank and left pixels outside the new one).
    pub fn take_wipe(&mut self) -> bool {
        std::mem::take(&mut self.wipe_pending)
    }

    /// Bytes for the terminal ahead of the next text frame: the kitty
    /// keyboard protocol's push when the view opened, its pop when it closed.
    pub fn take_terminal_bytes(&mut self) -> Vec<u8> {
        std::mem::take(&mut self.term_bytes)
    }

    /// Whether the view has the kitty keyboard protocol pushed (a leave must
    /// pop it).
    #[must_use]
    pub fn keyboard_pushed(&self) -> bool {
        self.keyboard_pushed
    }

    /// Stop a turn in progress (leaving the TUI with the view open): the
    /// tank stops where the picture showed it.
    pub fn stop_helm(&mut self, now: Instant) {
        self.helm.stop(now);
    }

    /// The orders the view has made since the last call, to send to the
    /// world as typed lines: the helm's `HEADING`s, the throttle's `SPEED`s,
    /// then the flight keys' `FIRE` and `LOCK` lines (G.12b).
    pub fn take_orders(&mut self) -> Vec<String> {
        let mut out = self.helm.take_orders();
        out.extend(self.throttle.take_orders());
        out.append(&mut self.orders);
        out
    }

    /// A key while the view is open. Answers whether it was the picture's
    /// ([`KeyUse::Used`]), the app's as on every screen ([`KeyUse::Passed`]),
    /// or a line to open the chat with ([`KeyUse::Prefill`]).
    ///
    /// Every picture passes the global keys (`is_global_key`). The chart's, the
    /// replay's and the doll's pictures (`^G`, modal) keep every other key: Esc
    /// and `q` close them. **The cockpit's** (doc 21 §7.3, cut
    /// G.12b — screen `0`'s own rendering, not a modal) are the flight keys:
    ///
    /// - `a` / `d` and ←/→ **turn the tank**: a helm order, the authority the
    ///   `HEADING` verb has. Held (the turn runs while the key is down, a
    ///   release stops it, repeats are nothing) where the terminal reports
    ///   releases — the arrows under the kitty keyboard protocol as pushed,
    ///   the letters once the terminal has confirmed its flag 8
    ///   (`W-G12-1`) — and toggled (press again to stop) elsewhere.
    /// - `w` / `s` step the **speed** ([`Throttle`]), `x` is all stop.
    /// - `q` / `e` (and `,` / `.`) swing the **look**, toggled; `c` recentres
    ///   it; space steadies the turn and the look (the speed stands).
    /// - `v` cycles the camera: first person, overhead, 2.5D
    ///   ([`CockpitCamera`]).
    /// - `f` sends `FIRE HOLD` or `FIRE FREE` by the frame's `weapons_free`
    ///   (missing reads free), the flip assumed until the next frame says;
    ///   `g` the volley `FIRE ALL`, `t` / `T` lock the next / previous
    ///   contact ([`lock_order`]).
    /// - `l` arms the auto-target rule (`LOCK nearest WHEN nolock`) or
    ///   removes the slot the frame's `rules` shows holding a lock rule; `F`
    ///   arms auto-fire at a hostile lock (`FIRE ALL WHEN odds >= 60 AND target =
    ///   best_hostile`, the gate freed first: a rule cannot ask about a neutral) or
    ///   removes the frame's fire-rule slots. Whether either is armed is the
    ///   frame's word, the press's flip assumed until the next frame says.
    /// - `F1` … `F6` prefill `ORDER ALL ` / `ORDER 2 ` … `ORDER 6 `.
    /// - `r` and `u` are the load experiment's switches, staff only.
    ///
    /// The digits, Enter, `"` `:` `;` `\` `/` `?`, `p` (the app's toggle to
    /// the text cockpit), Esc, `F7` and up, and every Ctrl and Alt chord pass
    /// to the app; anything else is swallowed, so no pane the picture hides
    /// acts unseen.
    pub fn key(&mut self, key: Key, now: Instant) -> KeyUse {
        if is_global_key(key) {
            return KeyUse::Passed;
        }
        // The replay's own keys (G.8, Waves AB, HR, IG, LR): zero-duration guards block
        // timeline playback when `end_ms <= 0`; `Space` plays/pauses, `f`/`<`/`>` speed,
        // `0`/`Home`/`End`/`Left`/`Right`/`r` seek/restart, `+`/`-` zoom, `v` camera,
        // `q`/`Esc` close.
        if self.kind == PictureKind::Replay {
            let has_timeline = self.replay.end_ms > 0;
            match key {
                Key::Char(' ') if has_timeline => {
                    self.replay_toggle_play(now);
                }
                Key::Char('f' | '>') if has_timeline => {
                    self.replay.speed = (self.replay.speed + 1) % REPLAY_SPEEDS.len();
                }
                Key::Char('<') if has_timeline => {
                    self.replay.speed =
                        (self.replay.speed + REPLAY_SPEEDS.len() - 1) % REPLAY_SPEEDS.len();
                }
                Key::Home | Key::Char('0') if has_timeline => {
                    self.replay_seek(0);
                    self.last_sent = None;
                }
                Key::End if has_timeline => {
                    self.replay_seek(self.replay.end_ms);
                    self.last_sent = None;
                }
                Key::Char('r') if has_timeline => {
                    self.replay_restart(now);
                    self.last_sent = None;
                }
                Key::Left if has_timeline => {
                    self.replay_seek(self.replay.t_ms.saturating_sub(5_000));
                    self.last_sent = None;
                }
                Key::Right if has_timeline => {
                    self.replay_seek(self.replay.t_ms.saturating_add(5_000));
                    self.last_sent = None;
                }
                Key::Char('+' | '=') => {
                    let _ = self.zoom_delta(250);
                }
                Key::Char('-' | '_') => {
                    let _ = self.zoom_delta(-250);
                }
                Key::Char('a') => {
                    self.look_mdeg = (self.look_mdeg - 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                }
                Key::Char('d') => {
                    self.look_mdeg = (self.look_mdeg + 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                }
                Key::Char('c') => {
                    self.look_mdeg = 0;
                    self.last_sent = None;
                }
                Key::Char('v') => {
                    self.replay.view = self.replay.view.next();
                    self.last_sent = None;
                }
                Key::Esc | Key::Char('q') => self.close(),
                _ => {}
            }
            return KeyUse::Used;
        }
        // The doll's (G.6a): Esc and `q` close; it has nothing to steer.
        if self.kind == PictureKind::Doll {
            if matches!(key, Key::Esc | Key::Char('q')) {
                self.close();
            }
            return KeyUse::Used;
        }
        // The chart's keys (G.5b, SF.R3, D-35-16): `r` fetches it again, `v` cycles
        // orbital/space views (Chart -> Holotank -> SpaceCockpit -> Docking), Esc and `q` close.
        if self.kind == PictureKind::Chart {
            match key {
                Key::Char('r') => self.chart_asked = None,
                Key::Char('v' | 'V') => self.cycle_space_view(),
                Key::Esc | Key::Char('q') => self.close(),
                _ => {}
            }
            return KeyUse::Used;
        }
        // The keys of the bridge, the same on all three clients (`fixtures/space/bridge_keys.json`). A
        // letter means the same with Shift. `m` is the terminal's own: the others have a button for it.
        if matches!(self.kind, PictureKind::Holotank | PictureKind::SpaceCockpit) {
            let tank = self.kind == PictureKind::Holotank;
            match key {
                Key::Char(',') => {
                    self.look_mdeg = (self.look_mdeg - 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                }
                Key::Char('.') => {
                    self.look_mdeg = (self.look_mdeg + 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                }
                Key::Char('a' | 'A') if tank => {
                    self.look_mdeg = (self.look_mdeg - 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                }
                Key::Char('d' | 'D') if tank => {
                    self.look_mdeg = (self.look_mdeg + 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                }
                Key::Char('=') if tank => {
                    let _ = self.zoom_delta(250);
                }
                Key::Char('-' | '_') if tank => {
                    let _ = self.zoom_delta(-250);
                }
                Key::Char('z' | 'Z') if tank => {
                    let delta = match self.zoom_permille() {
                        at @ ..1500 => 1500 - i32::from(at),
                        at @ 1500..2000 => 2000 - i32::from(at),
                        _ => -1000,
                    };
                    let _ = self.zoom_delta(delta as i16);
                }
                Key::Tab | Key::BackTab => {
                    let dir = if key == Key::Tab { 1 } else { -1 };
                    // B-94: never cycle rocks into `+helm/approach` on Tab; only cycle lockable targets.
                    if let Some(target) = super::space_tactics::pick_next_orbital_target(
                        &self.space_contacts,
                        self.space_snap.lock_id.as_deref(),
                        dir,
                        true,
                    ) {
                        self.order(format!("+tac/lock {}", target.id));
                    } else {
                        // Nothing here takes a lock: `Tab` chooses the rock `h` and `y` act on.
                        self.choose_rock(dir);
                    }
                }
                Key::Char(' ') | Key::F(1) => self.order("+tac/beam"),
                Key::Char('t' | 'T') | Key::F(2) => {
                    if self.space_salvo > 1 {
                        self.order(format!("+tac/torp ={}", self.space_salvo));
                    } else {
                        self.order("+tac/torp");
                    }
                }
                Key::Char('f' | 'F') | Key::F(3) => self.order("+tac/railgun"),
                Key::Char('g' | 'G') => {
                    let volley = super::space_tactics::evaluate_space_alpha_strike(
                        &self.space_snap,
                        self.space_salvo,
                    );
                    // The orders that are on. With none, the lasers' row says why.
                    let frame = self.space_frame.as_ref();
                    let volley: Vec<String> = volley
                        .into_iter()
                        .filter(|line| super::space_orders::order_refusal(frame, line).is_none())
                        .collect();
                    if volley.is_empty() {
                        let _ = self.may_order("+tac/beam");
                    }
                    self.orders.extend(volley);
                }
                Key::Char('r' | 'R') => self.order("+tac/scan"),
                // B-04: toggling out of Auto sends `+tac/pdc manual`, not `+tac/pdc point`.
                Key::Char('p' | 'P') => {
                    let auto = Some(super::space_tactics::SpacePdcMode::Auto);
                    self.order(if self.space_snap.pdc_mode == auto {
                        "+tac/pdc manual"
                    } else {
                        "+tac/pdc auto"
                    });
                }
                Key::Char('k' | 'K') => {
                    let next = super::space_tactics::next_space_emcon(&self.space_snap.emcon);
                    self.order(format!("+helm/emcon {next}"));
                }
                Key::Char(c @ ('w' | 'W' | 's' | 'S')) => {
                    let (at, more) = (
                        self.space_snap.thrust_permille,
                        c.eq_ignore_ascii_case(&'w'),
                    );
                    if self.space_snap.bridge.flown_by_hand()
                        && let Some(line) = super::space_tactics::throttle_step_order(at, more)
                    {
                        self.order(line);
                    }
                }
                Key::Char('x' | 'X') => self.order("+helm/thrust 0"),
                Key::Char('u' | 'U') => self.order("+helm/decouple"),
                Key::Char(c @ ('o' | 'O' | 'b' | 'B')) => {
                    let against = c.eq_ignore_ascii_case(&'b');
                    if let Some(line) =
                        super::space_tactics::course_order(&self.space_snap, against)
                    {
                        self.order(line);
                    }
                }
                Key::Char('j' | 'J') => {
                    let (snap, contacts) = (&self.space_snap, &self.space_contacts);
                    if let Some(line) = super::space_tactics::aim_order(snap, contacts) {
                        self.order(line);
                    }
                }
                // Q-53-15: in an encounter `h` matches the lock and `y` intercepts it, or approaches a
                // locked derelict. At a cluster both act on a rock (B-09, B-30).
                Key::Char('h' | 'H') => {
                    if self.space_snap.bridge.in_encounter() {
                        self.match_speed();
                    } else {
                        let rock = self.target_rock(&self.space_contacts, &self.space_snap);
                        self.order_rock("match", rock.map(str::to_owned));
                    }
                }
                Key::Char('y' | 'Y') => {
                    let rock = self.target_rock(&self.space_contacts, &self.space_snap);
                    if let Some(hulk) = self.locked_derelict() {
                        self.order(format!("+helm/approach {hulk}"));
                    } else if rock.is_none() && self.space_snap.bridge.in_encounter() {
                        self.order("+helm/guidance intercept");
                    } else {
                        self.order_rock("approach", rock.map(str::to_owned));
                    }
                }
                Key::Char('m' | 'M') => {
                    self.space_salvo = match self.space_salvo {
                        1 => 2,
                        2 => 4,
                        _ => 1,
                    };
                }
                Key::Char('v' | 'V') => self.cycle_space_view(),
                Key::Esc => self.close(),
                Key::Char('0'..='9' | '"' | ':' | ';' | '\\' | '/' | '?' | '+')
                | Key::Enter
                | Key::F(7..=12)
                | Key::Ctrl(_)
                | Key::Alt(_) => return KeyUse::Passed,
                _ => {}
            }
            return KeyUse::Used;
        }
        // Station & Ship Walk (`StationWalk`): `,`/`.` rotate the cutaway azimuth, `+`/`-`
        // adjust zoom, while movement/interact keys are handled by `TuiApp`'s `port_walk`
        // ahead of `PixelView::key`.
        if self.kind == PictureKind::StationWalk {
            match key {
                Key::Char(',') => {
                    self.look_mdeg = (self.look_mdeg - 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                    self.station_walk_last_paint = None;
                }
                Key::Char('.') => {
                    self.look_mdeg = (self.look_mdeg + 15_000).rem_euclid(360_000);
                    self.last_sent = None;
                    self.station_walk_last_paint = None;
                }
                Key::Char('+' | '=') => {
                    let _ = self.zoom_delta(250);
                }
                Key::Char('-' | '_') => {
                    let _ = self.zoom_delta(-250);
                }
                Key::Char('0'..='9' | '"' | ':' | ';' | '\\' | '/' | '?')
                | Key::Enter
                | Key::F(7..=12)
                | Key::Ctrl(_)
                | Key::Alt(_) => return KeyUse::Passed,
                _ => {}
            }
            return KeyUse::Used;
        }
        // The Out-of-Time-Loop 6-DOF Docking Camera's keys (doc 35 cut SF.7, SF.R16 & SF.R24,
        // Waves AF, FI, LF, LL, LP, LR): supports Kitty held-key continuous RCS thrust, and enforces the
        // row of the session and the over-speed closure guard (`vz > 800 mm/s`).
        if self.kind == PictureKind::Docking {
            if matches!(
                key,
                Key::Char('0'..='9' | '"' | ':' | ';' | '\\' | '/' | '?' | '+' | 'p')
                    | Key::Enter
                    | Key::Esc
                    | Key::F(7..=12)
                    | Key::Ctrl(_)
                    | Key::Alt(_)
            ) {
                return KeyUse::Passed;
            }
            if matches!(key, Key::Char('v' | 'V')) {
                self.cycle_space_view();
                return KeyUse::Used;
            }
            if key == Key::Backspace {
                if self.docking_active() && self.may_order("+helm/dock abort") {
                    self.orders.push("+helm/dock abort".to_string());
                    self.docking_session = None;
                    self.docking_active = false;
                    self.last_sent = None;
                }
                return KeyUse::Used;
            }
            // A held key thrusts on the clock until its release. A held `x` is one press: each
            // repeat would flip the dampeners again.
            if matches!(
                key,
                Key::CharRepeat(_) | Key::Repeat(_) | Key::CharRelease(_) | Key::Release(_)
            ) {
                self.docking_held = match key {
                    Key::CharRepeat(c) if !matches!(c, 'x' | 'X') => Some(Key::Char(c)),
                    Key::Repeat(Arrow::Up) => Some(Key::Up),
                    Key::Repeat(Arrow::Down) => Some(Key::Down),
                    Key::Repeat(Arrow::Left) => Some(Key::Left),
                    Key::Repeat(Arrow::Right) => Some(Key::Right),
                    _ => None,
                };
                return KeyUse::Used;
            }
            // One row stands for the whole session: its pulses, its tape and its end. It is asked only
            // for a key that flies, and only while a session is open (`SSH-M-07`).
            let flies = docking_input(key, 0).is_some();
            if !flies || !self.docking_active() || !self.may_order("+helm/dock tape") {
                return KeyUse::Used;
            }
            if let Some(ref mut session) = self.docking_session {
                if let Some(input) = docking_input(key, session.pose.vz_mmps) {
                    session.step_60fps(input);
                    self.last_sent = None;
                    if session.clamped()
                        && self.docking_submitted_session.as_deref()
                            != Some(session.session_id.as_str())
                    {
                        self.docking_submitted_session = Some(session.session_id.clone());
                        self.orders.push(session.format_tape_command());
                    }
                }
                return KeyUse::Used;
            }
            match key {
                Key::Char('w' | 'W') => self.orders.push("+helm/dock DOCK TRANS UP".to_string()),
                Key::Char('s' | 'S') => self.orders.push("+helm/dock DOCK TRANS DOWN".to_string()),
                Key::Char('a' | 'A') => self.orders.push("+helm/dock DOCK TRANS LEFT".to_string()),
                Key::Char('d' | 'D') => self.orders.push("+helm/dock DOCK TRANS RIGHT".to_string()),
                Key::Up => self.orders.push("+helm/dock DOCK PITCH UP".to_string()),
                Key::Down => self.orders.push("+helm/dock DOCK PITCH DOWN".to_string()),
                Key::Left => self.orders.push("+helm/dock DOCK YAW LEFT".to_string()),
                Key::Right => self.orders.push("+helm/dock DOCK YAW RIGHT".to_string()),
                Key::Char('q' | 'Q') => self.orders.push("+helm/dock DOCK ROLL CCW".to_string()),
                Key::Char('e' | 'E') => self.orders.push("+helm/dock DOCK ROLL CW".to_string()),
                Key::Char('r' | 'R') => self
                    .orders
                    .push("+helm/dock DOCK CLOSURE FORWARD".to_string()),
                Key::Char('f' | 'F') => self
                    .orders
                    .push("+helm/dock DOCK CLOSURE REVERSE".to_string()),
                Key::Char('x' | 'X') => self
                    .orders
                    .push("+helm/dock DOCK DAMPENERS TOGGLE".to_string()),
                _ => {}
            }
            return KeyUse::Used;
        }
        let held = self.keyboard_pushed;
        let letters_held = held && self.letters_held;
        // A held letter's repeats: nothing to a turn already running, the
        // key again to everything else (a held `w` steps on, as a terminal's
        // own repeat always did).
        let held_down = matches!(key, Key::CharRepeat(_));
        let key = match key {
            Key::CharRepeat('a' | 'd') => return KeyUse::Used,
            Key::CharRepeat(c) => Key::Char(c),
            key => key,
        };
        let steer = |helm: &mut Helm, dir: i8, toggle: bool| {
            if helm.turning() == dir {
                if toggle {
                    helm.stop(now);
                }
            } else {
                helm.start(dir, now);
            }
        };
        let swing = |look: &mut i8, dir: i8| *look = if *look == dir { 0 } else { dir };
        let steer_blocked = self.ground_wrecked || self.ground_power_not_online;
        let motion_blocked = steer_blocked || self.ground_immobile;
        let weapons_blocked = steer_blocked || !self.ground_armed || self.ground_all_dry;
        if !weapons_blocked
            && let Key::Char(c @ ('g' | 'G' | '!' | '@' | '#' | '$')) = key
            && !self.fire_confirmed(c, held_down, now)
        {
            return KeyUse::Used;
        }
        match key {
            Key::Left if !steer_blocked => steer(&mut self.helm, -1, !held),
            Key::Right if !steer_blocked => steer(&mut self.helm, 1, !held),
            Key::Char('a') if !steer_blocked => steer(&mut self.helm, -1, !letters_held),
            Key::Char('d') if !steer_blocked => steer(&mut self.helm, 1, !letters_held),
            Key::Release(Arrow::Left) | Key::CharRelease('a') if self.helm.turning() == -1 => {
                self.helm.stop(now);
            }
            Key::Release(Arrow::Right) | Key::CharRelease('d') if self.helm.turning() == 1 => {
                self.helm.stop(now);
            }
            Key::Char('w') if !motion_blocked => self.throttle.bump(1, now),
            Key::Char('s') if !motion_blocked => self.throttle.bump(-1, now),
            Key::Char('x') if !self.ground_wrecked => {
                self.throttle.stop(now);
                self.helm.stop(now);
            }
            Key::Char(',' | 'q') => swing(&mut self.look_turn, -1),
            Key::Char('.' | 'e') => swing(&mut self.look_turn, 1),
            Key::Char(' ') => {
                self.helm.stop(now);
                self.look_turn = 0;
            }
            Key::Char('c') => {
                self.look_turn = 0;
                self.look_mdeg = 0;
            }
            Key::Char('v') => {
                if self.camera == CockpitCamera::FirstPerson {
                    let cleanup = self.cockpit_fp.cleanup_kitty_bytes();
                    self.term_bytes.extend_from_slice(&cleanup);
                    self.last_25d_size = None;
                } else if self.camera == CockpitCamera::Tactical25D {
                    let cleanup = self.iso25d.cleanup_kitty_bytes();
                    self.term_bytes.extend_from_slice(&cleanup);
                    self.last_25d_size = None;
                } else if self.camera == CockpitCamera::Overhead {
                    let cleanup = self.overhead.cleanup_kitty_bytes();
                    self.term_bytes.extend_from_slice(&cleanup);
                    self.last_25d_size = None;
                }
                self.camera = match self.camera {
                    CockpitCamera::FirstPerson => CockpitCamera::Overhead,
                    CockpitCamera::Overhead => CockpitCamera::Tactical25D,
                    CockpitCamera::Tactical25D => CockpitCamera::FirstPerson,
                };
                self.last_sent = None;
            }
            // The master gate (G.12a's verbs), guarded on wreck / power cold / unarmed / all-dry.
            Key::Char('f') if !weapons_blocked => {
                let verb = if self.weapons_free {
                    "FIRE HOLD"
                } else {
                    "FIRE FREE"
                };
                self.orders.push(verb.to_string());
                self.weapons_free = !self.weapons_free;
            }
            // Wave BF / LT: Thermally-safe coordinated volley (or FIRE ALL when safe),
            // guarded on wreck / cold / unarmed / all-dry; `fire_confirmed` has the lock's say.
            Key::Char('g') if !weapons_blocked => {
                if !self.ground_volley_cmds.is_empty() {
                    self.orders.extend(self.ground_volley_cmds.iter().cloned());
                } else {
                    self.orders.push("FIRE ALL".to_string());
                }
            }
            Key::Char('G') if !weapons_blocked => self.orders.push("FIRE ALL".to_string()),
            Key::Char(c @ ('!' | '@' | '#' | '$')) if !weapons_blocked => {
                let slot = match c {
                    '!' => 0,
                    '@' => 1,
                    '#' => 2,
                    _ => 3,
                };
                let loaded = self.ground_weapon_loaded.get(slot).copied().unwrap_or(true);
                if loaded && let Some(id) = self.weapon_ids.get(slot).filter(|s| !s.is_empty()) {
                    self.orders.push(format!("FIRE {id}"));
                }
            }
            Key::Char('b') => {
                self.glass = !self.glass;
                self.last_sent = None;
            }
            Key::Char('n') if !self.ground_wrecked => {
                if let Some(lock) = self.lock_cursor.as_deref().or(self.frame_lock.as_deref()) {
                    self.orders.push(format!("SCAN {lock}"));
                }
            }
            Key::Char('z' | 'P') if !self.ground_wrecked => self.orders.push("STARTUP".to_string()),
            Key::Char('m') if !steer_blocked => {
                if let Some(on) = self.ecm {
                    let cmd = if on { "EMCON off" } else { "EMCON on" };
                    self.orders.push(cmd.to_string());
                    self.ecm = Some(!on);
                }
            }
            // Wave BX / LO: Evade Break (180° + max speed) and Ambush / Assault stance presets.
            Key::Char('K') if !motion_blocked => {
                if let Some((deg, kph)) = self.ground_evade {
                    self.helm.steer_to(deg * 1_000, now);
                    self.throttle.set(kph, now);
                }
            }
            Key::Char('A') => self.order_stance(self.ground_ambush_cmds.clone(), now),
            Key::Char('S') => self.order_stance(self.ground_assault_cmds.clone(), now),
            // The standing rules: guarded on wreck / power / armed state.
            Key::Char('l') if !self.ground_wrecked => {
                if self.auto_lock_armed {
                    self.auto_lock_armed = false;
                    // Taken: once sent, that slot is no longer the rule's.
                    if let Some(slot) = self.lock_rule_slot.take() {
                        self.orders.push(format!("MIND RULE {slot} OFF"));
                    }
                } else {
                    self.auto_lock_armed = true;
                    self.orders.push("LOCK nearest WHEN nolock".to_string());
                }
            }
            Key::Char('F') if !weapons_blocked => {
                if self.auto_fire_armed {
                    self.auto_fire_armed = false;
                    if self.fire_rule_slots.is_empty() {
                        self.orders.push("FIRE ALL OFF".to_string());
                    }
                    for slot in std::mem::take(&mut self.fire_rule_slots) {
                        self.orders.push(format!("MIND RULE {slot} OFF"));
                    }
                } else {
                    self.auto_fire_armed = true;
                    if !self.weapons_free {
                        self.orders.push("FIRE FREE".to_string());
                        self.weapons_free = true;
                    }
                    self.orders
                        .push("FIRE ALL WHEN odds >= 60 AND target = best_hostile".to_string());
                }
            }
            Key::Char('y') if !self.ground_wrecked => {
                if let Some(Some(dt)) = &self.detachment
                    && let Some(cmd) = &dt.wilco_command
                {
                    self.orders.push(cmd.clone());
                }
            }
            Key::Char('N') if !self.ground_wrecked => {
                if let Some(Some(dt)) = &self.detachment
                    && let Some(cmd) = &dt.negative_command
                {
                    self.orders.push(cmd.clone());
                }
            }
            // Wave AI / FQ / HE: Tab / Shift+Tab cycle live hostiles only (skip wrecks/allies/neutrals).
            Key::Tab | Key::BackTab if !self.ground_wrecked => {
                let dir = if key == Key::Tab { 1 } else { -1 };
                let current = self.lock_cursor.as_deref().or(self.frame_lock.as_deref());
                if let Some(next) = lock_next(&self.ground_live_hostiles, current, dir) {
                    self.orders.push(format!("LOCK {next}"));
                    self.lock_cursor = Some(next);
                }
            }
            Key::Char(c @ ('t' | 'T')) if !self.ground_wrecked => {
                let dir = if c == 't' { 1 } else { -1 };
                let current = self.lock_cursor.as_deref().or(self.frame_lock.as_deref());
                if let Some(next) = lock_next(&self.lock_order, current, dir) {
                    self.orders.push(format!("LOCK {next}"));
                    self.lock_cursor = Some(next);
                }
            }
            Key::F(n @ 1..=6) if !self.ground_wrecked => {
                let line = match &self.detachment {
                    None => Some(format!(
                        "ORDER {} ",
                        if n == 1 {
                            "ALL".to_owned()
                        } else {
                            n.to_string()
                        }
                    )),
                    Some(Some(detachment)) => detachment.prefill(u16::from(n)),
                    Some(None) => None,
                };
                return line.map_or(KeyUse::Used, KeyUse::Prefill);
            }
            // The load experiment's two switches (2026-10-21), staff
            // diagnostics both since G.12b (`r` was everyone's): the frame
            // size and the clock cap. Either resets the last-sent key so the
            // next tick sends whatever the new shape is.
            Key::Char('r') if self.cfg.diagnostics => {
                self.want = if self.want == FRAME_W {
                    FRAME_W_LO
                } else {
                    FRAME_W
                };
                self.last_sent = None;
            }
            Key::Char('u') if self.cfg.diagnostics => {
                self.uncapped = !self.uncapped;
                self.last_sent = None;
                self.cockpit_fp.invalidate_placements();
                self.iso25d.invalidate_placements();
                self.overhead.invalidate_placements();
                self.replay_pic.invalidate_placements();
                self.chart_pic.invalidate_placements();
                self.doll_pic.invalidate_placements();
                self.holotank_pic.invalidate_placements();
                self.space_cockpit_pic.invalidate_placements();
                self.docking_pic.invalidate_placements();
                self.station_walk_pic.invalidate_placements();
            }
            Key::Char('+' | '=') => {
                let _ = self.zoom_delta(250);
            }
            Key::Char('-' | '_') => {
                let _ = self.zoom_delta(-250);
            }
            Key::Char('0'..='9' | '"' | ':' | ';' | '\\' | '/' | '?' | 'p')
            | Key::Enter
            | Key::Esc
            | Key::Ctrl(_)
            | Key::Alt(_) => return KeyUse::Passed,
            Key::F(n) if n >= 7 => return KeyUse::Passed,
            _ => {}
        }
        KeyUse::Used
    }

    /// Send a stance's orders, and have the gate, the pod and the throttle follow them: `f` and
    /// `m` go on from there, and no speed step still waiting undoes the stop.
    fn order_stance(&mut self, cmds: Vec<String>, now: Instant) {
        for cmd in cmds {
            match cmd.as_str() {
                "SPEED 0" => {
                    self.throttle.stop(now);
                    continue;
                }
                "FIRE HOLD" => self.weapons_free = false,
                "FIRE FREE" => self.weapons_free = true,
                "EMCON off" => self.ecm = Some(false),
                "EMCON on" => self.ecm = Some(true),
                _ => {}
            }
            self.orders.push(cmd);
        }
    }

    /// The look's offset from the tank's heading, millidegrees in
    /// `-180_000..180_000`.
    #[must_use]
    pub fn look_mdeg(&self) -> i64 {
        (self.look_mdeg + 180_000).rem_euclid(360_000) - 180_000
    }

    /// Which way the look is swinging: `-1`, `0`, `1`.
    #[must_use]
    pub fn look_turn(&self) -> i8 {
        self.look_turn
    }

    /// The tank's helm, as the view drives it.
    #[must_use]
    pub fn helm(&self) -> &Helm {
        &self.helm
    }

    // ---- the frame clock -------------------------------------------------

    /// Advance the look's swing by the time since the last tick, and let a
    /// held turn extend its order.
    pub fn tick(&mut self, now: Instant) {
        let dt = self
            .last_tick
            .map_or(Duration::ZERO, |t| now.saturating_duration_since(t));
        self.last_tick = Some(now);
        if self.kind == PictureKind::Docking
            && let Some(ref mut session) = self.docking_session
            && !session.clamped()
        {
            let held = self
                .docking_held
                .filter(|_| {
                    let frame = self.space_frame.as_ref();
                    super::space_orders::order_refusal(frame, "+helm/dock tape").is_none()
                })
                .and_then(|key| docking_input(key, session.pose.vz_mmps));
            session.step_60fps(held.unwrap_or_default());
            self.last_sent = None;
            self.docking_pic.invalidate_placements();
            if session.clamped()
                && self.docking_submitted_session.as_deref() != Some(session.session_id.as_str())
            {
                self.docking_submitted_session = Some(session.session_id.clone());
                self.orders.push(session.format_tape_command());
            }
        }
        if self.kind == PictureKind::Replay && self.replay.playing {
            let ms = i64::try_from(dt.as_millis()).unwrap_or(0).min(1_000);
            self.replay.t_ms += ms * self.replay.speed();
            if self.replay.t_ms >= self.replay.end_ms {
                self.replay.t_ms = self.replay.end_ms;
                self.replay.playing = false;
            }
        }
        if self.look_turn != 0 {
            let ms = i64::try_from(dt.as_millis()).unwrap_or(0).min(1_000);
            self.look_mdeg += i64::from(self.look_turn) * TURN_MDEG_PER_S * ms / 1_000;
            self.look_mdeg = self.look_mdeg.rem_euclid(360_000);
        }
        self.helm.tick(now);
        self.throttle.tick(now);
    }

    /// Draw the picture from `feeds` (the TUI's held keyframes) and return
    /// the bytes that place it in a terminal `cols` by `rows` — kitty or
    /// sixel — or nothing when the view is closed, has no encoder, the feeds
    /// carry no cockpit frame, or the picture has not changed since the last
    /// send.
    pub fn paint(&mut self, feeds: &dyn Feeds, cols: u16, rows: u16, now: Instant) -> Vec<u8> {
        if !self.active {
            return Vec::new();
        }
        let Some(encoder) = self.encoder(now) else {
            return Vec::new();
        };
        self.sync_docking_session(feeds);
        let docking_override = if self.kind == PictureKind::Docking {
            let base = feeds
                .feed(mush_pixel::docking::SPACE_DOCKING_FEED)
                .cloned()
                .unwrap_or(Value::Null);
            self.docking_session
                .as_ref()
                .map(|s| s.to_feed_value(&base))
        } else {
            None
        };
        let wrapped_feeds = DockingFeedsOverride {
            inner: feeds,
            docking_override,
        };
        let feeds: &dyn Feeds = &wrapped_feeds;
        // G.1b: the write before this tick's was slow; let the link drain.
        if std::mem::take(&mut self.skip_next) {
            self.stats.slow_skips += 1;
            return Vec::new();
        }
        let cols = cols.min(crate::caps::MAX_WIDTH);
        let rows = rows.min(crate::caps::MAX_HEIGHT);
        // HIGH-14: debounce terminal resize (`window_change_request`) and
        // `CellSize` changes so rapid geometry churn cannot trigger 20-60 Hz
        // full re-bakes.
        let req_geom = (cols, rows, self.cell);
        let (eff_cols, eff_rows, eff_cell) = match self.applied_geometry {
            None => {
                self.applied_geometry = Some(req_geom);
                req_geom
            }
            Some(prev) if prev == req_geom => prev,
            Some(prev)
                if prev.2.is_none() && req_geom.2.is_some() && prev.0 == cols && prev.1 == rows =>
            {
                // One-time initial cell-size discovery (`None -> Some`) can
                // occur at most once per connection; apply without burning the
                // resize debounce window.
                self.applied_geometry = Some(req_geom);
                self.last_sent = None;
                req_geom
            }
            Some(prev) => {
                if self
                    .last_geometry_rebake
                    .is_none_or(|at| now.saturating_duration_since(at) >= REBAKE_MIN_INTERVAL)
                {
                    self.applied_geometry = Some(req_geom);
                    self.last_geometry_rebake = Some(now);
                    self.last_sent = None;
                    req_geom
                } else if prev.0 <= cols && prev.1 <= rows {
                    prev
                } else {
                    return Vec::new();
                }
            }
        };
        let cell = eff_cell.unwrap_or(CellSize::DEFAULT);
        let area = picture_area(eff_cols, eff_rows);
        let width = if self.stepped_down {
            self.want.min(FRAME_W_LO)
        } else {
            self.want
        };
        let want = frame_size(width, area, cell);
        let (size, shown, placed) = match encoder {
            Encoder::Kitty => (want, want, image_box(area, want, cell)),
            Encoder::Sixel => sixel_box_scaled(area, want, cell, self.cfg.sixel_max_scale),
        };
        if (self.frame.width(), self.frame.height()) != size {
            self.frame = Frame::new(size.0, size.1);
        }
        // The camera: the tank's heading as the helm predicts it (the frame's,
        // carried toward the order between pulses), plus the look.
        let cockpit = feeds.feed(mush_pixel::cockpit::COCKPIT_FEED);
        let frame_heading = cockpit
            .and_then(|c| c.get("heading_mdeg"))
            .and_then(Value::as_i64)
            .unwrap_or(0);
        if let Some(c) = cockpit.filter(|_| self.kind == PictureKind::Cockpit) {
            self.observe(c, now);
        }
        let predicted = self.helm.predicted(now).unwrap_or(frame_heading);
        let hull_offset_mdeg = arc(frame_heading, predicted);
        let (dx_cm, dy_cm) = self.helm.predicted_offset_cm(now);
        let look = Look {
            offset_mdeg: hull_offset_mdeg + self.look_mdeg,
            hull_offset_mdeg,
            // An order the picture already shows reached is not marked.
            ordered_mdeg: self
                .helm
                .ordered()
                .filter(|o| arc(predicted, *o).abs() > 1_000),
            dx_cm,
            dy_cm,
            zoom_permille: self.zoom_permille(),
        };
        if encoder == Encoder::Kitty && !self.retained_disabled {
            let step_down = self.stepped_down || self.want == FRAME_W_LO;
            let t0 = Instant::now();
            let drawn = match self.kind {
                PictureKind::Replay => self
                    .replay_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::Chart => self
                    .chart_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::Doll => self
                    .doll_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::Holotank => self
                    .holotank_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::SpaceCockpit => self
                    .space_cockpit_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::Docking => self
                    .docking_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::StationWalk => self
                    .station_walk_pic
                    .draw_kitty(feeds, &look, area, eff_cell, step_down),
                PictureKind::Cockpit => match self.camera {
                    CockpitCamera::FirstPerson => self
                        .cockpit_fp
                        .draw_kitty(feeds, &look, area, eff_cell, step_down, self.glass),
                    CockpitCamera::Overhead => self
                        .overhead
                        .draw_kitty(feeds, &look, area, eff_cell, step_down),
                    CockpitCamera::Tactical25D => self
                        .iso25d
                        .draw_kitty(feeds, &look, area, eff_cell, step_down),
                },
            };
            let Some((vp, wire)) = drawn else {
                return Vec::new();
            };
            let elapsed_us = t0.elapsed().as_micros();
            let shown_px = (vp.width_px, vp.height_px);
            let placed_box = (
                area.0.saturating_add(vp.col_offset),
                area.1.saturating_add(vp.row_offset),
                vp.cols,
                vp.rows,
            );
            self.keep_marks(
                (placed_box.0, placed_box.1),
                (vp.cols.into(), vp.rows.into()),
                shown_px,
            );
            self.last_25d_size = Some(shown_px);
            self.shown_size = shown_px;
            if wire.is_empty() {
                self.stats.skipped += 1;
                return Vec::new();
            }
            self.stats.render_us = elapsed_us;
            self.stats.encode_us = 0;
            self.stats.image_bytes = wire.len();
            self.stats.wire_bytes = wire.len();
            self.stats.sent += 1;
            self.sent_at.push_back(now);
            while self
                .sent_at
                .front()
                .is_some_and(|at| now.saturating_duration_since(*at) >= Duration::from_secs(1))
            {
                self.sent_at.pop_front();
            }
            self.shown = Some((encoder, placed_box));
            return wire;
        }
        let t0 = Instant::now();
        // G.12b: the cockpit's camera picks its picture.
        let drawn = if self.kind == PictureKind::Cockpit && self.camera == CockpitCamera::Overhead {
            self.last_25d_size = None;
            self.overhead.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::Cockpit && self.camera == CockpitCamera::Tactical25D {
            self.last_25d_size = None;
            self.iso25d.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::Cockpit {
            self.last_25d_size = None;
            let ok = self.cockpit_fp.draw(&mut self.frame, feeds, &look);
            if ok
                && self.glass
                && let Some(c) = cockpit
            {
                let look_mdeg = self.look_mdeg();
                mush_pixel::cockpit::draw_canopy_glass_with_zoom(
                    &mut self.frame,
                    c,
                    look_mdeg,
                    look.zoom_permille,
                );
            }
            ok
        } else if self.kind == PictureKind::Replay {
            self.last_25d_size = None;
            self.replay_pic.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::Chart {
            self.last_25d_size = None;
            self.chart_pic.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::Doll {
            self.last_25d_size = None;
            self.doll_pic.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::Holotank {
            self.last_25d_size = None;
            self.holotank_pic.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::SpaceCockpit {
            self.last_25d_size = None;
            self.space_cockpit_pic.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::Docking {
            self.last_25d_size = None;
            self.docking_pic.draw(&mut self.frame, feeds, &look)
        } else if self.kind == PictureKind::StationWalk {
            self.last_25d_size = None;
            self.station_walk_pic.draw(&mut self.frame, feeds, &look)
        } else {
            self.last_25d_size = None;
            self.picture.draw(&mut self.frame, feeds, &look)
        };
        if !drawn {
            return Vec::new();
        }
        let render_us = t0.elapsed().as_micros();
        let (col, row, c, r) = placed;
        // A kitty image fills its box; a sixel one is as many cells as its pixels are.
        let cells = match encoder {
            Encoder::Kitty => (c.into(), r.into()),
            Encoder::Sixel => (
                shown.0 as f64 / f64::from(cell.width.max(1)),
                shown.1 as f64 / f64::from(cell.height.max(1)),
            ),
        };
        self.keep_marks((col, row), cells, size);

        let key = (self.frame.hash(), c, r, encoder, shown);
        if self.last_sent == Some(key) {
            self.stats.skipped += 1;
            return Vec::new();
        }
        self.stats.render_us = render_us;
        let t1 = Instant::now();
        let (image, wire) = match encoder {
            Encoder::Kitty => {
                let png = png::encode(&self.frame);
                let wire = kitty::frame_bytes(&png, IMAGE_ID, col, row, c, r);
                (png.len(), wire)
            }
            Encoder::Sixel => {
                let stream = sixel::encode_scaled(&self.frame, shown.0, shown.1);
                let wire = sixel::frame_bytes(&stream, col, row);
                (stream.len(), wire)
            }
        };
        self.stats.encode_us = t1.elapsed().as_micros();
        self.shown_size = shown;
        self.stats.image_bytes = image;
        self.stats.wire_bytes = wire.len();
        self.stats.sent += 1;
        self.sent_at.push_back(now);
        while self
            .sent_at
            .front()
            .is_some_and(|at| now.saturating_duration_since(*at) >= Duration::from_secs(1))
        {
            self.sent_at.pop_front();
        }
        self.last_sent = Some(key);
        // A sixel picture whose box moved or shrank leaves the old pixels
        // outside the new box; a kitty image is replaced whole.
        if let Some((Encoder::Sixel, old)) = self.shown
            && old != placed
        {
            self.wipe_pending = true;
        }
        self.shown = Some((encoder, placed));
        // The picture's bytes move the cursor to its corner: save and restore
        // it around them, so the chat line's cursor stays where the text
        // frame put it.
        let mut out = Vec::with_capacity(wire.len() + 4);
        out.extend_from_slice(b"\x1b7");
        out.extend_from_slice(&wire);
        out.extend_from_slice(b"\x1b8");
        out
    }

    /// The HUD's two lines: the top status and the bottom key legend.
    #[must_use]
    pub fn hud(&mut self, cockpit: Option<&Value>, now: Instant) -> (String, String) {
        if self.kind == PictureKind::Chart {
            return self.chart_hud(now);
        }
        if self.kind == PictureKind::Replay {
            return self.replay_hud(now);
        }
        if self.kind == PictureKind::Doll {
            let probe = self.probe_words(now);
            let drawing = self
                .current_encoder()
                .map_or("nothing".to_string(), |e| e.name().to_string());
            return (
                format!("ARMOR  |  {probe}, drawing {drawing}, redrawn on change"),
                "Enter: chat   Esc/q: close   ^]: detach".to_string(),
            );
        }
        if matches!(
            self.kind,
            PictureKind::SpaceCockpit | PictureKind::Holotank | PictureKind::Docking
        ) {
            let probe = self.probe_words(now);
            let drawing = match (self.current_encoder(), self.choice) {
                (Some(e), EncoderChoice::Forced(_)) => format!("{} (forced)", e.name()),
                (Some(e), _) => e.name().to_string(),
                (None, _) => "nothing".to_string(),
            };
            let (w, h) = self.size();
            let clock = if self.uncapped {
                "uncapped".to_string()
            } else {
                format!("{} Hz", 1_000 / self.interval().as_millis().max(1))
            };
            let slow = if self.stepped_down {
                "  (slow link: stepped down)"
            } else {
                ""
            };
            let reticle_suffix = if self.space_frame.is_some() {
                let reticle = super::space_tactics::evaluate_space_reticle_line(
                    &self.space_snap,
                    &self.space_contacts,
                    &self.space_torp,
                    self.docking_active,
                );
                format!("  {reticle}")
            } else {
                String::new()
            };
            let salvo = self.space_salvo;
            // What `Tab` moves, and the rock `h` and `y` act on.
            let rock = self.target_rock(&self.space_contacts, &self.space_snap);
            let tab = if rock.is_some()
                && !self
                    .space_contacts
                    .iter()
                    .any(|c| !c.is_rock() && !c.is_torpedo())
            {
                "rock"
            } else {
                "lock"
            };
            let rock = rock.map(|id| format!(" {id}")).unwrap_or_default();
            let approach =
                if self.space_snap.bridge.in_encounter() && self.locked_derelict().is_none() {
                    "intercept"
                } else {
                    "appr"
                };
            if let Some(hud) = match self.kind {
                PictureKind::SpaceCockpit => Some((
                    format!(
                        "Bridge Canopy{reticle_suffix}  |  {probe}, drawing {drawing}  {w}x{h} {clock}{slow}"
                    ),
                    format!(
                        "Tab:{tab}  h/y:match/{approach}{rock}  Space:beam  t:torp(x{salvo})  f:rail  g:alpha  r:scan  p:PDC  k:EMCON  v:view  x:cut  j:aim  o/b:pro/retro  m:salvo  L:copy  Esc:close"
                    ),
                )),
                PictureKind::Holotank => Some((
                    format!(
                        "Holo-Tank  az {:+}°{reticle_suffix}  |  {probe}, drawing {drawing}  {w}x{h} {clock}{slow}",
                        self.look_mdeg() / 1_000
                    ),
                    format!(
                        ",/.:rot  z:zoom  Tab:{tab}  h/y:match/{approach}{rock}  Space/t/f:fire(x{salvo})  g:alpha  r:scan  p:PDC  k:EMCON  v:view  x:cut  L:copy  Esc:close"
                    ),
                )),
                PictureKind::Docking => {
                    let top = if let Some(s) = &self.docking_session {
                        let tel = super::space_tactics::evaluate_docking_telemetry(
                            &s.pose,
                            [s.pitch_rate_mdeg_s, s.yaw_rate_mdeg_s, s.roll_rate_mdeg_s],
                            s.frames_stepped(),
                            mush_pixel::docking::MAX_DOCKING_CLIENT_TAPE_FRAMES,
                        );
                        let danger = if tel.collar_scrape_danger {
                            " [SCRAPE DANGER!]"
                        } else if tel.overspeed {
                            " [OVERSPEED!]"
                        } else if tel.timer_danger {
                            " [TIMER LOW!]"
                        } else {
                            ""
                        };
                        format!(
                            "6-DOF Docking  Gates {}/5  dz {:.2}m  vz {:.2}m/s  T-{:.0}s{danger}  {}  |  drawing {drawing}",
                            tel.gates_green,
                            s.pose.dz_mm as f64 / 1000.0,
                            s.pose.vz_mmps as f64 / 1000.0,
                            tel.remaining_sec,
                            tel.coach_hint,
                        )
                    } else {
                        format!(
                            "6-DOF Docking  |  {probe}, drawing {drawing}  {w}x{h} {clock}{slow}"
                        )
                    };
                    Some((
                        top,
                        "WASD: trans   Arrows: pitch/yaw   Q/E: roll   R/F: closure   X: damp   Bksp: abort   v: view   Esc: exit"
                            .to_string(),
                    ))
                }
                _ => None,
            } {
                return hud;
            }
        }
        let heading = cockpit
            .and_then(|c| c.get("heading_mdeg"))
            .and_then(Value::as_i64)
            .unwrap_or(0);
        let tank = self.helm.predicted(now).unwrap_or(heading);
        let camera = (tank + self.look_mdeg).rem_euclid(360_000) / 1_000;
        // An order the picture already shows reached is not news, even while
        // the frame that confirms it is a pulse away; and a held turn's order
        // is its running lead, not a heading anybody chose.
        let ordered = self
            .helm
            .ordered()
            .filter(|o| self.helm.turning() == 0 && arc(tank, *o).abs() > 1_000)
            .map(|o| format!(" → {:03}°", o / 1_000))
            .unwrap_or_default();
        let turning = match self.helm.turning() {
            -1 => "turning left",
            1 => "turning right",
            _ => "steady",
        };
        let probe = self.probe_words(now);
        let drawing = match (self.current_encoder(), self.choice) {
            (Some(e), EncoderChoice::Forced(_)) => format!("{} (forced)", e.name()),
            (Some(e), _) => e.name().to_string(),
            (None, _) => "nothing".to_string(),
        };
        let s = self.stats;
        // The skipped-tick counter is NOT printed: a line that changes every
        // 50 ms would make the text frame repaint on every tick the picture
        // did not, which is twenty small writes a second for nothing (and a
        // slow client's SSH window fills up on them). Everything printed here
        // changes only when a frame is sent or a key is pressed.
        // `fps` is the frames of the last second, read at the last send (the
        // HUD is drawn only under a sent picture, so this never ticks a
        // repaint of its own).
        let fps = self.sent_at.back().map_or(0, |last| self.fps(*last));
        let clock = if self.uncapped {
            "uncapped".to_string()
        } else {
            format!("{} Hz", 1_000 / self.interval().as_millis().max(1))
        };
        let (w, h) = self.size();
        let size = if self.shown_size == (w, h) || self.shown() != Some(Encoder::Sixel) {
            format!("{w}x{h}")
        } else {
            format!("{w}x{h} shown {}x{}", self.shown_size.0, self.shown_size.1)
        };
        let slow = if self.stepped_down {
            "  (slow link: stepped down)"
        } else {
            ""
        };
        // G.12b: the speed the frame says, and the one ordered beside it
        // until they meet; the master gate.
        let kph = cockpit
            .and_then(|c| c.get("speed_kph"))
            .and_then(Value::as_i64)
            .unwrap_or(0);
        let speed = match self.throttle.ordered().filter(|o| (o - kph).abs() > 1) {
            Some(o) => format!("spd {kph}→{o}"),
            None => format!("spd {kph}"),
        };
        let weapons = if self.ground_wrecked {
            "Hull Wrecked"
        } else if !self.ground_armed {
            "Unarmed"
        } else if self.ground_all_dry {
            "Ordnance Dry"
        } else if self.weapons_free {
            "weapons free"
        } else {
            "weapons HOLD"
        };
        // 16c Q-PT1: a range says so beside the gate.
        let range = if self.range { "  RANGE" } else { "" };
        let ecm_tag = match self.ecm {
            Some(true) => "  ECM:On",
            Some(false) => "  ECM:Off",
            None => "",
        };
        let alert_tag = self
            .ground_alert_badge
            .as_deref()
            .map(|a| format!("  [{a}]"))
            .unwrap_or_default();
        let sim_tag = self
            .ground_ship_sim
            .as_deref()
            .map(|s| format!("  |  {s}"))
            .unwrap_or_default();
        // With the diagnostics on, the size and the clock answer `r` and `u`, so they are no part of what a narrow
        // terminal loses first.
        let gap = if self.cfg.diagnostics { "  |  " } else { "  " };
        let mut top = format!(
            "{}  camera {camera:03}° (tank {:03}°{ordered}, look {:+}°)  {turning}  {speed}  {weapons}{range}{ecm_tag}{alert_tag}{sim_tag}  |  {probe}, drawing {drawing}{gap}{size} {clock}{slow}",
            match self.camera {
                CockpitCamera::FirstPerson => "PIXEL VIEW",
                CockpitCamera::Overhead => "PIXEL OVERHEAD",
                CockpitCamera::Tactical25D => "PIXEL 2.5D",
            },
            heading / 1_000,
            self.look_mdeg() / 1_000,
        );
        // G.1b: the engineering numbers are the staff's (`[pixel]
        // diagnostics`); everyone's own are in `@pixel/stats`. G.12b moved
        // the experiment's two keys up here, off the 120-column legend.
        if self.cfg.diagnostics {
            top.push_str(&format!(
                "  render {:.1} ms  encode {:.1} ms  image {} B  wire {} B  sent {}  fps {fps}  r: 640/320 wide  u: clock",
                s.render_us as f64 / 1000.0,
                s.encode_us as f64 / 1000.0,
                s.image_bytes,
                s.wire_bytes,
                s.sent,
            ));
        }
        let bottom = if cockpit.is_some() {
            cockpit_legend(
                self.keyboard_pushed,
                self.keyboard_pushed && self.letters_held,
                self.weapons_free,
            )
        } else {
            super::render::NOT_IN_A_COCKPIT.to_string()
        };
        (top, bottom)
    }
}

impl PixelView {
    /// The chart picture's two lines (G.5b).
    fn replay_hud(&mut self, now: Instant) -> (String, String) {
        let probe = self.probe_words(now);
        let drawing = self
            .current_encoder()
            .map_or("nothing".to_string(), |e| e.name().to_string());
        let r = self.replay;
        let state = if r.end_ms <= 0 {
            "live / 0:00".to_string()
        } else {
            let pct = (r.t_ms.clamp(0, r.end_ms) * 100) / r.end_ms.max(1);
            let rem_s = (r.end_ms.saturating_sub(r.t_ms).max(0) + 999) / 1_000;
            let rem_m = rem_s / 60;
            let rem_sec = rem_s % 60;
            if r.playing {
                format!("playing x{} ({pct}% -{rem_m}:{rem_sec:02})", r.speed())
            } else {
                format!("paused x{} ({pct}% -{rem_m}:{rem_sec:02})", r.speed())
            }
        };
        let top = format!("REPLAY  {state}  |  {probe}, drawing {drawing}");
        let bottom = ",/.:kf  [/]:±10s  n/N:hit  w/W:wreck  g:top gun  space: play  f/<>:spd  Home/End  v:view  u/Tab:focus  x:close  C:copy AAR  Esc:back".to_string();
        (top, bottom)
    }

    fn chart_hud(&mut self, now: Instant) -> (String, String) {
        let probe = self.probe_words(now);
        let drawing = self
            .current_encoder()
            .map_or("nothing".to_string(), |e| e.name().to_string());
        let (w, h) = self.size();
        let top = format!("SKY CHART  |  {probe}, drawing {drawing}  {w}x{h}, redrawn on change");
        let bottom =
            "r: fetch the chart again   Enter: chat   Esc/q: close   ^]: detach".to_string();
        (top, bottom)
    }

    /// **`@pixel/stats`** (doc 21 cut G.1b): this connection's picture in
    /// words — what the terminal showed and what is drawn, the frame and the
    /// clock, the last frame's costs and bytes, and the counts. Everyone's
    /// own numbers; the status line carries them only for staff.
    #[must_use]
    pub fn stats_lines(&mut self, now: Instant) -> Vec<String> {
        let s = self.stats;
        let drawing = self
            .current_encoder()
            .map_or("nothing".to_string(), |e| e.name().to_string());
        let (w, h) = self.size();
        let clock = if self.uncapped {
            "uncapped".to_string()
        } else {
            format!("{} Hz", 1_000 / self.interval().as_millis().max(1))
        };
        let fps = self.sent_at.back().map_or(0, |last| self.fps(*last));
        vec![
            format!(
                "Picture: {}, drawing {drawing}; {}.",
                self.probe_words(now),
                if self.active { "open" } else { "closed" }
            ),
            format!(
                "Frame {w}x{h} at {clock}{}; last frame render {:.1} ms, encode {:.1} ms, image {} B, wire {} B; {fps} frames in the last second.",
                if self.stepped_down {
                    ", stepped down for a slow link"
                } else {
                    ""
                },
                s.render_us as f64 / 1000.0,
                s.encode_us as f64 / 1000.0,
                s.image_bytes,
                s.wire_bytes,
            ),
            format!(
                "Sent {}, unchanged {}, skipped behind a slow write {}, stepped down {} times.",
                s.sent, s.skipped, s.slow_skips, s.step_downs
            ),
        ]
    }
}

/// **The cockpit picture's key legend** (doc 21 §7.3, cut G.12b): every
/// flight key in one line inside the 120-column floor (the owner's ruling:
/// no client surface narrower). The arrows are named held where the view
/// pushed the keyboard protocol, the letters too where the terminal took
/// its flag 8 (`W-G12-1`); `f` names what it will do.
#[must_use]
pub fn cockpit_legend(arrows_held: bool, letters_held: bool, weapons_free: bool) -> String {
    let turn = match (arrows_held, letters_held) {
        (true, true) => "a/d ←/→:hold-turn",
        (true, false) => "←/→:hold-turn a/d:turn",
        _ => "a/d ←/→:turn",
    };
    let gate = if weapons_free { "f:hold" } else { "f:free" };
    format!(
        "{turn} w/s:speed x:stop q/e:look c:center spc:steady v:view {gate} g:volley t/T:lock F1-6:order p:text"
    )
}

/// How far a sixel frame is scaled up to fill its box, at most: three
/// times 640 wide is 1920, and the bytes grow with the rows shown.
pub const SIXEL_MAX_SCALE: usize = 3;

/// **The picture's area** (the text cockpit, 2026-10-22): every column,
/// from under the status line down two-thirds of what is below it; the
/// text panel, the chat line and the key legend take the rest.
/// `(col, row, cols, rows)`, 1-based.
#[must_use]
pub fn picture_area(cols: u16, rows: u16) -> CellBox {
    let cols = cols.clamp(1, crate::caps::MAX_WIDTH);
    let rows = rows.clamp(1, crate::caps::MAX_HEIGHT);
    let below = u32::from(rows.saturating_sub(1));
    let tall = u16::try_from(below * 2 / 3).unwrap_or(u16::MAX).max(1);
    (1, 2, cols, tall)
}

/// The frame a picture `width` pixels wide is drawn at to fill `area`, of
/// `cell`-sized cells: the area's shape, its height between a quarter and
/// three-quarters of its width (a 4:3 frame at most), and even. The
/// renderers' vertical scale follows the width, so a wide frame shows the
/// world a 4:3 one does, cropped above and below.
#[must_use]
pub fn frame_size(width: usize, area: CellBox, cell: CellSize) -> Pixels {
    let (_, _, cols, rows) = area;
    let aw = usize::from(cols.max(1)) * usize::from(cell.width.max(1));
    let ah = usize::from(rows.max(1)) * usize::from(cell.height.max(1));
    let h = (width * ah / aw).clamp(width / 4, width * 3 / 4) & !1;
    (width, h.max(2))
}

/// A sixel picture's render size, shown size and cell box (D-21-10 for
/// sixel; G.2b fills the box). The picture is shown as large as `area`
/// holds at `want`'s shape, in `cell`'s pixels, up to [`SIXEL_MAX_SCALE`]
/// times `want`: a kitty terminal stretches its image over the box, and a
/// sixel one shows pixels as sent, so the encoder scales the frame up. A
/// frame is rendered at `want`, or at the shown size when that is smaller
/// (the HUD's text then drawn at the size it is seen). The box is the shown
/// size in whole cells, centred across the area at its top, so the picture
/// never reaches the text panel and the terminal never scrolls under it.
/// Returns the render size, the shown size and `(col, row, cols, rows)`,
/// 1-based.
#[must_use]
pub fn sixel_box(area: CellBox, want: Pixels, cell: CellSize) -> (Pixels, Pixels, CellBox) {
    sixel_box_scaled(area, want, cell, SIXEL_MAX_SCALE)
}

/// Like [`sixel_box`], capped at `max_scale` times `want` (`[pixel].sixel_max_scale`,
/// doc 21a `W-22`).
#[must_use]
pub fn sixel_box_scaled(
    area: CellBox,
    want: Pixels,
    cell: CellSize,
    max_scale: usize,
) -> (Pixels, Pixels, CellBox) {
    let (col, row, cols, rows) = area;
    let (cw, ch) = (
        usize::from(cell.width.max(1)),
        usize::from(cell.height.max(1)),
    );
    let avail_cols = usize::from(cols.max(1));
    let avail_rows = usize::from(rows.max(1));
    let (w, h) = sixel::fill(want, (avail_cols * cw, avail_rows * ch), max_scale.max(1));
    let render = if w <= want.0 { (w, h) } else { want };
    let c = w.div_ceil(cw).clamp(1, avail_cols);
    let r = h.div_ceil(ch).clamp(1, avail_rows);
    let left = u16::try_from((avail_cols - c) / 2).unwrap_or(0);
    (
        render,
        (w, h),
        (
            col + left,
            row,
            u16::try_from(c).unwrap_or(1),
            u16::try_from(r).unwrap_or(1),
        ),
    )
}

/// The cell box a kitty picture of `size` is scaled into: the largest of its
/// shape `area` holds in `cell`-sized cells, centred across the area at its
/// top. Returns `(col, row, cols, rows)`, 1-based.
#[must_use]
pub fn image_box(area: CellBox, size: Pixels, cell: CellSize) -> CellBox {
    let (col, row, cols, rows) = area;
    let (cw, ch) = (u64::from(cell.width.max(1)), u64::from(cell.height.max(1)));
    let (fw, fh) = (size.0.max(1) as u64, size.1.max(1) as u64);
    let (avail_cols, avail_rows) = (u64::from(cols.max(1)), u64::from(rows.max(1)));
    // As wide as the area's height allows, in cells, or as tall as its width.
    let wide = (avail_rows * ch * fw / fh / cw).max(1);
    let (c, r) = if wide <= avail_cols {
        (wide, avail_rows)
    } else {
        (
            avail_cols,
            (avail_cols * cw * fh / fw / ch).clamp(1, avail_rows),
        )
    };
    let left = u16::try_from((avail_cols - c) / 2).unwrap_or(0);
    (
        col + left,
        row,
        u16::try_from(c).unwrap_or(1),
        u16::try_from(r).unwrap_or(1),
    )
}

#[cfg(test)]
mod bridge_keys;
#[cfg(test)]
mod tests {
    use std::collections::HashMap;

    use super::super::panels::{ARENA_MAP_FEED, COCKPIT_FEED};
    use super::super::space_orders::NO_SUCH_ORDER;
    use super::super::space_orders::testing::with_orders;
    use super::*;

    const COCKPIT: &str =
        include_str!("../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json");
    const MAP: &str = include_str!("../../../../web/src/lib/fixtures/cockpit/arena_map.json");

    fn fixtures() -> (Value, Value) {
        (
            serde_json::from_str(COCKPIT).expect("cockpit fixture"),
            serde_json::from_str(MAP).expect("map fixture"),
        )
    }

    /// The held feeds, by name, as the TUI's panel store would hold them.
    fn feeds(cockpit: Option<&Value>, map: Option<&Value>) -> HashMap<String, Value> {
        let mut held = HashMap::new();
        if let Some(c) = cockpit {
            held.insert(COCKPIT_FEED.to_string(), c.clone());
        }
        if let Some(m) = map {
            held.insert(ARENA_MAP_FEED.to_string(), m.clone());
        }
        held
    }

    fn da1(params: &str) -> DeviceAttributes {
        DeviceAttributes::parse(params).unwrap_or_default()
    }

    fn supported(now: Instant) -> PixelView {
        let mut v = PixelView::new();
        v.probe_sent(now);
        v.graphics_reply(true);
        v
    }

    #[test]
    fn the_probe_is_ok_before_da1_or_nothing() {
        let t0 = Instant::now();
        let kitty = Graphics {
            kitty: true,
            sixel: false,
        };
        // OK first, then DA1: kitty, and DA1 does not undo it.
        let mut v = PixelView::new();
        assert_eq!(v.probe(t0), Probe::NotSent);
        v.probe_sent(t0);
        v.graphics_reply(true);
        v.device_attributes(da1("?62;22"));
        assert_eq!(v.probe(t0 + Duration::from_secs(5)), Probe::Done);
        assert_eq!(v.graphics(), kitty);
        assert_eq!(v.encoder(t0), Some(Encoder::Kitty));
        // DA1 first: nothing, and a late OK does not revive it.
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.device_attributes(da1("?62;22"));
        v.graphics_reply(true);
        assert_eq!(v.probe(t0), Probe::Done);
        assert_eq!((v.graphics(), v.encoder(t0)), (Graphics::default(), None));
        // An error reply.
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(false);
        assert_eq!((v.probe(t0), v.encoder(t0)), (Probe::Done, None));
        // Silence: still pending inside the window, over after it.
        let mut v = PixelView::new();
        v.probe_sent(t0);
        assert_eq!(v.probe(t0 + Duration::from_millis(400)), Probe::Sent(t0));
        assert_eq!(v.encoder(t0 + Duration::from_millis(400)), None);
        assert_eq!(v.probe(t0 + PROBE_TIMEOUT), Probe::Done);
        assert_eq!(v.graphics(), Graphics::default());
        // A reply before any probe went out is ignored.
        let mut v = PixelView::new();
        v.graphics_reply(true);
        v.device_attributes(da1("?62;4"));
        assert_eq!(
            (v.probe(t0), v.graphics()),
            (Probe::NotSent, Graphics::default())
        );
    }

    /// A view probed as Windows Terminal answers: no kitty, DA1 with 4.
    fn windows_terminal(now: Instant) -> PixelView {
        let mut wt = PixelView::new();
        wt.probe_sent(now);
        wt.device_attributes(da1("?61;4;6;7;14;21;22;23;24;28;32;42"));
        wt
    }

    /// Sixel is read off the DA1 reply whichever answer came first — Windows
    /// Terminal (sixel, no kitty), WezTerm and w11term (both) — and drawn
    /// when kitty is not there (G.2).
    #[test]
    fn the_da1_reply_says_sixel_and_the_view_draws_it() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both_feeds = feeds(Some(&cockpit), Some(&map));
        let mut wt = windows_terminal(t0);
        assert_eq!(
            wt.graphics(),
            Graphics {
                kitty: false,
                sixel: true
            }
        );
        assert_eq!(wt.encoder(t0), Some(Encoder::Sixel));
        assert!(wt.toggle(t0));
        assert_eq!(wt.interval(), FRAME_INTERVAL, "sixel runs at 20 Hz too");
        let first = String::from_utf8_lossy(&wt.paint(&both_feeds, 120, 40, t0)).into_owned();
        assert!(
            first.starts_with("\x1b7\x1b[?2026h\x1b[2;1H\x1bP0;1;0q\"1;1;1200;517"),
            "{}",
            &first[..60.min(first.len())]
        );
        assert!(first.ends_with("\x1b\\\x1b[?2026l\x1b8"));
        assert!(
            wt.paint(&both_feeds, 120, 40, t0).is_empty(),
            "unchanged: skipped"
        );
        let (top, _) = wt.hud(Some(&cockpit), t0);
        assert!(top.contains("sixel graphics OK, drawing sixel"), "{top}");
        assert!(top.contains("640x276 shown 1200x517 20 Hz"), "{top}");
        // Both: kitty OK, then DA1 with 4.
        let mut both = supported(t0);
        both.device_attributes(da1("?62;4;22"));
        assert_eq!(
            both.graphics(),
            Graphics {
                kitty: true,
                sixel: true
            }
        );
        assert_eq!(both.encoder(t0), Some(Encoder::Kitty));
    }

    #[test]
    fn the_view_opens_only_on_support_and_closes_with_a_free() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        assert!(!v.toggle(t0), "no probe, no view");
        v.probe_sent(t0);
        assert!(!v.toggle(t0), "probing, no view");
        v.device_attributes(da1("?62;22"));
        assert!(!v.toggle(t0), "no graphics, no view");
        let mut v = supported(t0);
        assert!(v.toggle(t0));
        assert!(v.is_active());
        assert_eq!(v.take_close(), None);
        // Hidden before a picture went out: nothing to free. Esc is not the
        // cockpit picture's (G.12b): it passes to the app, and the app hides.
        assert_eq!(v.key(Key::Esc, t0), KeyUse::Passed);
        assert!(v.is_active());
        v.hide();
        assert!(!v.is_active());
        assert_eq!(v.take_close(), None);
        // Closed with a picture on screen: its encoder, once.
        let (cockpit, map) = fixtures();
        v.toggle(t0);
        assert!(
            !v.paint(&feeds(Some(&cockpit), Some(&map)), 120, 40, t0)
                .is_empty()
        );
        assert_eq!(v.shown(), Some(Encoder::Kitty));
        v.hide();
        assert_eq!(v.take_close(), Some(Encoder::Kitty));
        assert_eq!(v.take_close(), None, "a close is reported once");
        assert_eq!(v.shown(), None);
    }

    /// The text cockpit's geometry: the picture's area is the top
    /// two-thirds under the status line, and the frame is drawn at that
    /// area's shape, 640 (or `r`'s 320) wide, between 4:1 and 4:3.
    #[test]
    fn the_frame_is_shaped_to_the_top_two_thirds() {
        let cell = CellSize::DEFAULT;
        assert_eq!(picture_area(160, 50), (1, 2, 160, 32));
        assert_eq!(picture_area(120, 40), (1, 2, 120, 26));
        assert_eq!(picture_area(1, 1), (1, 2, 1, 1));
        // 160 by 32 cells of 10x20 is 1600 by 640 pixels: 5:2.
        assert_eq!(frame_size(640, picture_area(160, 50), cell), (640, 256));
        assert_eq!(frame_size(320, picture_area(160, 50), cell), (320, 128));
        // 120 by 26: 1200 by 520, kept even.
        assert_eq!(frame_size(640, picture_area(120, 40), cell), (640, 276));
        // Wider than 4:1 is cut to it; taller than 4:3 likewise.
        assert_eq!(frame_size(640, picture_area(120, 20), cell), (640, 160));
        assert_eq!(frame_size(640, picture_area(80, 60), cell), (640, 480));
    }

    /// A sixel picture fills its area at the frame's shape, up to three
    /// times the frame, in the terminal's cell pixels, centred across the
    /// area; the frame is rendered at its own size and scaled up, or
    /// rendered smaller when the area is smaller.
    #[test]
    fn a_sixel_picture_fills_its_cell_box() {
        let ten_by_twenty = CellSize::DEFAULT;
        let at = |cols, rows, width, cell| {
            let area = picture_area(cols, rows);
            sixel_box(area, frame_size(width, area, cell), cell)
        };
        // 160x50 at 10x20: the 640x256 frame shown at 1600x640, every cell.
        assert_eq!(
            at(160, 50, 640, ten_by_twenty),
            ((640, 256), (1600, 640), (1, 2, 160, 32))
        );
        // 120x40: 1200 by 520 of room, the 640x276 frame at 1200x517.
        assert_eq!(
            at(120, 40, 640, ten_by_twenty),
            ((640, 276), (1200, 517), (1, 2, 120, 26))
        );
        // w11term at 240x48 on a high-DPI screen, 15x28 cells: the 4:1
        // frame capped at three times, centred.
        let hidpi = CellSize {
            width: 15,
            height: 28,
        };
        assert_eq!(
            at(240, 48, 640, hidpi),
            ((640, 160), (1920, 480), (57, 2, 128, 18))
        );
        // A short terminal: the area is wider than 4:1, so the picture is
        // height-bound and centred.
        assert_eq!(
            at(120, 20, 640, ten_by_twenty),
            ((640, 160), (960, 240), (13, 2, 96, 12))
        );
        // Room for less than the frame: rendered at the shown size.
        assert_eq!(
            at(60, 20, 640, ten_by_twenty),
            ((600, 240), (600, 240), (1, 2, 60, 12))
        );
        // `r`'s frame, capped at three times its size.
        assert_eq!(
            at(160, 50, 320, ten_by_twenty),
            ((320, 128), (960, 384), (33, 2, 96, 20))
        );
    }

    /// The view uses the reported cell size, sends a sixel picture again
    /// after the text frame wrote over it (a kitty image is not), and asks
    /// for a wipe when its box changes.
    #[test]
    fn a_sixel_picture_is_resent_after_text_and_wiped_when_its_box_moves() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both_feeds = feeds(Some(&cockpit), Some(&map));
        let mut wt = windows_terminal(t0);
        wt.cell_size(CellSize {
            width: 8,
            height: 16,
        });
        wt.toggle(t0);
        assert!(!wt.paint(&both_feeds, 120, 40, t0).is_empty());
        assert_eq!(wt.sixel_box(), Some((0, 1, 120, 26)));
        assert!(!wt.take_wipe(), "the first picture moves nothing");
        assert!(wt.paint(&both_feeds, 120, 40, t0).is_empty());
        wt.text_touched();
        assert!(!wt.paint(&both_feeds, 120, 40, t0).is_empty(), "resent");
        // `r` (a staff diagnostic since G.12b): a smaller frame scaled up
        // into the same box, no wipe.
        wt.set_config(PixelConfig {
            diagnostics: true,
            ..PixelConfig::default()
        });
        wt.key(Key::Char('r'), t0);
        assert!(!wt.paint(&both_feeds, 120, 40, t0).is_empty());
        assert_eq!(wt.size(), (320, 138));
        assert_eq!(wt.sixel_box(), Some((0, 1, 120, 26)));
        assert!(!wt.take_wipe());
        // A taller terminal moves the box: under a wipe.
        assert!(!wt.paint(&both_feeds, 160, 50, t0).is_empty());
        assert_eq!(wt.sixel_box(), Some((20, 1, 120, 24)));
        assert!(wt.take_wipe());
        assert!(!wt.take_wipe(), "once");
        wt.hide();
        assert_eq!(wt.take_close(), Some(Encoder::Sixel));
        assert_eq!(wt.sixel_box(), None);
        // Kitty: the text never touches the image.
        let mut kitty = supported(t0);
        kitty.toggle(t0);
        assert!(!kitty.paint(&both_feeds, 120, 40, t0).is_empty());
        assert_eq!(kitty.sixel_box(), None);
        kitty.text_touched();
        assert!(kitty.paint(&both_feeds, 120, 40, t0).is_empty());
    }

    /// `@pixel/encoder`: a forced encoder opens without the probe, `off`
    /// never opens, and a change closes an open view.
    #[test]
    fn a_forced_encoder_opens_without_the_probe_and_off_never_does() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.set_choice(EncoderChoice::Forced(Encoder::Sixel));
        assert_eq!(v.encoder(t0), Some(Encoder::Sixel), "no probe needed");
        assert!(v.toggle(t0));
        assert!(v.hud(None, t0).0.contains("drawing sixel (forced)"));
        v.set_choice(EncoderChoice::Forced(Encoder::Kitty));
        assert!(!v.is_active(), "a change closes the view");
        v.set_choice(EncoderChoice::Off);
        assert!(!v.toggle(t0));
        // Off beats a probe that found kitty.
        let mut k = supported(t0);
        k.set_choice(EncoderChoice::Off);
        assert_eq!(k.encoder(t0), None);
        k.set_choice(EncoderChoice::Auto);
        assert_eq!(k.encoder(t0), Some(Encoder::Kitty));
        assert_eq!(k.choice(), EncoderChoice::Auto);
    }

    /// The look (`,` and `.`): toggled, 45°/s, capped at a second a tick
    /// so a stalled pump does not spin it, recentred by `c`. It is the
    /// camera's own offset and orders nothing.
    #[test]
    fn the_look_swings_the_camera_and_orders_nothing() {
        let t0 = Instant::now();
        let mut v = supported(t0);
        v.toggle(t0);
        v.key(Key::Char(','), t0);
        assert_eq!(v.look_turn(), -1);
        v.tick(t0 + Duration::from_millis(500));
        assert_eq!(v.look_mdeg(), -22_500, "45°/s for half a second");
        v.key(Key::Char(','), t0);
        assert_eq!(v.look_turn(), 0, "the same key stops the look");
        v.tick(t0 + Duration::from_secs(2));
        assert_eq!(v.look_mdeg(), -22_500, "still");
        v.key(Key::Char('.'), t0);
        v.tick(t0 + Duration::from_secs(3));
        assert_eq!(v.look_mdeg(), 22_500);
        v.tick(t0 + Duration::from_secs(60));
        assert_eq!(v.look_mdeg(), 67_500);
        v.key(Key::Char('c'), t0);
        assert_eq!((v.look_turn(), v.look_mdeg()), (0, 0));
        assert!(v.take_orders().is_empty(), "a look is not an order");
        // `q` and `e` swing it too (G.12b).
        v.key(Key::Char('q'), t0);
        assert_eq!(v.look_turn(), -1);
        v.key(Key::Char('e'), t0);
        assert_eq!(v.look_turn(), 1);
        v.key(Key::Char('e'), t0);
        assert_eq!(v.look_turn(), 0);
        // A digit is the app's (G.12b: the screens, as everywhere); a letter
        // the picture does not bind is swallowed, so no hidden pane acts.
        assert_eq!(v.key(Key::Char('1'), t0), KeyUse::Passed);
        assert_eq!(v.key(Key::Char('k'), t0), KeyUse::Used);
        assert!(v.is_active());
    }

    /// The turn keys steer the tank (doc 21 cut G.4): a `HEADING` order,
    /// toggled where the terminal reports no releases; held
    /// (press, repeat, release) where the view pushed the kitty keyboard
    /// protocol, which it pops again on a hide. `a` / `d` are toggled until
    /// the terminal confirms flag 8 after the push (`W-G12-1`), held — press
    /// starts, repeat is nothing, release stops — once it has.
    #[test]
    fn the_arrows_steer_the_tank_toggled_or_held() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        // Toggled: no keyboard protocol.
        let mut v = supported(t0);
        v.toggle(t0);
        assert!(v.take_terminal_bytes().is_empty(), "nothing pushed");
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        v.key(Key::Right, t0);
        let first = v.take_orders();
        assert_eq!(first.len(), 1);
        assert!(first[0].starts_with("HEADING "), "{first:?}");
        assert_eq!(v.helm().turning(), 1);
        v.key(Key::Right, t0);
        assert_eq!(v.helm().turning(), 0, "pressed again: stopped");
        v.key(Key::Char('a'), t0);
        assert_eq!(v.helm().turning(), -1);
        v.key(Key::Char(' '), t0);
        assert_eq!(v.helm().turning(), 0, "space stops");
        // Held: the terminal answered `CSI ? u`.
        let mut h = supported(t0);
        h.keyboard_reply(0);
        h.toggle(t0);
        assert_eq!(h.take_terminal_bytes(), b"\x1b[>15u\x1b[?u");
        assert!(!h.paint(&both, 120, 40, t0).is_empty());
        h.key(Key::Left, t0);
        assert_eq!(h.helm().turning(), -1);
        h.key(Key::Left, t0);
        h.key(Key::Repeat(Arrow::Left), t0);
        assert_eq!(h.helm().turning(), -1, "a held key keeps turning");
        h.key(Key::Release(Arrow::Right), t0);
        assert_eq!(h.helm().turning(), -1, "another key's release does nothing");
        h.key(Key::Release(Arrow::Left), t0);
        assert_eq!(h.helm().turning(), 0, "released: stopped");
        // The letters before the flags reply: toggled, and a release still
        // stops (the reply may land mid-press).
        h.key(Key::Char('d'), t0);
        assert_eq!(h.helm().turning(), 1);
        h.key(Key::Char('d'), t0);
        assert_eq!(
            h.helm().turning(),
            0,
            "a letter is toggled until flag 8 is confirmed"
        );
        h.key(Key::Char('d'), t0);
        h.key(Key::CharRelease('d'), t0);
        assert_eq!(h.helm().turning(), 0, "a release stops even a toggled turn");
        let (top, bottom) = h.hud(Some(&cockpit), t0);
        assert!(bottom.starts_with("←/→:hold-turn a/d:turn"), "{bottom}");
        assert!(top.contains("(tank 045°"), "{top}");
        // The terminal took flag 8: `a` press starts, repeat is nothing,
        // press again is nothing, release stops; the other letter's release
        // does nothing; the legend names both held.
        h.keyboard_reply(15);
        h.key(Key::Char('a'), t0);
        assert_eq!(h.helm().turning(), -1);
        h.key(Key::CharRepeat('a'), t0);
        h.key(Key::Char('a'), t0);
        assert_eq!(h.helm().turning(), -1, "a held letter keeps turning");
        h.key(Key::CharRelease('d'), t0);
        assert_eq!(
            h.helm().turning(),
            -1,
            "the other letter's release does nothing"
        );
        h.key(Key::CharRelease('a'), t0);
        assert_eq!(h.helm().turning(), 0, "released: stopped");
        h.key(Key::Char('d'), t0);
        h.key(Key::CharRelease('d'), t0);
        assert_eq!(h.helm().turning(), 0);
        // A held `w` still steps (its repeat is the key again).
        let _ = h.take_orders();
        h.key(Key::CharRepeat('w'), t0);
        h.key(Key::CharRepeat('x'), t0);
        assert!(
            h.take_orders().iter().any(|o| o == "SPEED 0 QUIET"),
            "a repeated flight key is the key again"
        );
        let (_, bottom) = h.hud(Some(&cockpit), t0);
        assert!(bottom.starts_with("a/d ←/→:hold-turn"), "{bottom}");
        h.hide();
        let hide_bytes = h.take_terminal_bytes();
        assert!(hide_bytes.starts_with(b"\x1b[<u"), "popped on a hide");
        assert!(
            String::from_utf8_lossy(&hide_bytes).contains("a=d,d=I,i=140"),
            "cleans up retained first-person images on a hide"
        );
        // A terminal that took the protocol without flag 8 keeps the letters
        // toggled.
        let mut t = supported(t0);
        t.keyboard_reply(0);
        t.toggle(t0);
        t.keyboard_reply(3);
        assert!(!t.paint(&both, 120, 40, t0).is_empty());
        t.key(Key::Char('a'), t0);
        t.key(Key::Char('a'), t0);
        assert_eq!(t.helm().turning(), 0, "no flag 8: toggled");
        let (_, bottom) = t.hud(Some(&cockpit), t0);
        assert!(bottom.starts_with("←/→:hold-turn a/d:turn"), "{bottom}");
    }

    #[test]
    fn the_fixture_scene_paints_once_then_skips_until_the_camera_moves() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        let map_only = feeds(None, Some(&map));
        let cockpit_only = feeds(Some(&cockpit), None);
        let mut v = supported(t0);
        // Closed: nothing.
        assert!(v.paint(&both, 120, 40, t0).is_empty());
        v.toggle(t0);
        // No frame held: nothing.
        assert!(v.paint(&map_only, 120, 40, t0).is_empty());
        let first = v.paint(&both, 120, 40, t0);
        assert!(!first.is_empty());
        let s = String::from_utf8(first.clone()).expect("ascii");
        assert!(
            s.starts_with("\x1b[?2026h\x1b7\x1b_Ga=t,f=100,t=d,i=140"),
            "{}",
            &s[..60.min(s.len())]
        );
        assert!(
            s.contains("a=p,i=140,p=40,x=320,y=0,w=640,h=276,c=120,r=26"),
            "retained panoramic world canvas placed at 640x276 fallback"
        );
        assert!(
            s.ends_with("\x1b8\x1b[?2026l"),
            "the cursor is restored where the text frame left it"
        );
        assert_eq!(v.stats.sent, 1);
        assert!(
            v.stats.image_bytes > 0 && v.stats.image_bytes < 40_000,
            "{}",
            v.stats.image_bytes
        );
        // The same picture again: skipped.
        assert!(v.paint(&both, 120, 40, t0).is_empty());
        assert_eq!(v.stats.skipped, 1);
        // A resize re-sends into the new box even though the pixels match.
        assert!(!v.paint(&both, 160, 50, t0).is_empty());
        // Look, tick: pans the retained panoramic world via `a=p` without re-uploading `i=140`.
        v.key(Key::Char('.'), t0);
        v.tick(t0 + Duration::from_millis(200));
        let turned = v.paint(&both, 160, 50, t0);
        assert!(!turned.is_empty());
        let turned_str = String::from_utf8_lossy(&turned);
        assert!(
            turned_str.contains("a=p,i=140,p=40")
                && !turned_str.contains("a=t,f=100,t=d,i=140")
                && !turned_str.contains("a=t,f=100,t=d,i=141"),
            "camera look pans the retained panoramic canvas via a=p without re-uploading world PNG"
        );
        assert_eq!(v.stats.sent, 3);
        assert_eq!(
            v.fps(t0 + Duration::from_millis(200)),
            3,
            "three frames inside a second"
        );
        assert_eq!(v.fps(t0 + Duration::from_secs(2)), 0);
        // Without a map the view still paints (open ground).
        let mut bare = supported(t0);
        bare.toggle(t0);
        assert!(!bare.paint(&cockpit_only, 120, 40, t0).is_empty());
        let (top, bottom) = bare.hud(Some(&cockpit), t0);
        assert!(
            top.contains("camera 045°") && top.contains("kitty graphics OK"),
            "{top}"
        );
        assert!(bottom.starts_with("a/d ←/→:turn w/s:speed"), "{bottom}");
    }

    /// A kitty picture is scaled into the largest box of its shape the
    /// area holds, centred across it: the whole area when the frame was
    /// shaped to it.
    #[test]
    fn the_image_box_keeps_the_aspect_and_fits() {
        let cell = CellSize::DEFAULT;
        let at = |cols, rows| {
            let area = picture_area(cols, rows);
            image_box(area, frame_size(640, area, cell), cell)
        };
        assert_eq!(at(160, 50), (1, 2, 160, 32));
        assert_eq!(at(120, 40), (1, 2, 120, 26));
        // Wider than 4:1: height-bound, centred.
        assert_eq!(at(120, 20), (13, 2, 96, 12));
        // Taller than 4:3: width-bound.
        assert_eq!(at(80, 60), (1, 2, 80, 30));
        assert_eq!(at(1, 1), (1, 2, 1, 1));
    }

    /// The load experiment's switches (2026-10-21): `r` swaps the frame
    /// size and `u` uncaps the clock; either re-sends on the next tick. Both
    /// are staff diagnostics (G.1b `u`, G.12b `r`), named on the top line.
    #[test]
    fn r_swaps_the_size_and_u_uncaps_the_clock() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        let mut v = supported(t0);
        v.toggle(t0);
        assert_eq!(v.size(), (640, 480), "the target frame is the default");
        assert_eq!(v.interval(), FRAME_INTERVAL);
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert!(v.paint(&both, 120, 40, t0).is_empty());
        // No diagnostics: neither does anything, and nothing names them.
        v.key(Key::Char('r'), t0);
        v.key(Key::Char('u'), t0);
        assert!(!v.uncapped(), "no diagnostics: u does nothing");
        assert!(
            v.paint(&both, 120, 40, t0).is_empty(),
            "no diagnostics: r does nothing"
        );
        let (top, bottom) = v.hud(Some(&cockpit), t0);
        assert!(
            !top.contains("u: clock") && !top.contains("render") && !bottom.contains("r:"),
            "{top} / {bottom}"
        );
        v.set_config(PixelConfig {
            diagnostics: true,
            ..PixelConfig::default()
        });
        v.key(Key::Char('r'), t0);
        let small = String::from_utf8_lossy(&v.paint(&both, 120, 40, t0)).into_owned();
        assert_eq!(
            v.size(),
            (320, 138),
            "the next frame drawn is the narrow one, the same shape"
        );
        assert!(small.contains("c=120,r=26"), "{}", &small[..80]);
        assert!(v.stats.image_bytes > 0);
        v.key(Key::Char('u'), t0);
        assert!(v.uncapped());
        assert_eq!(v.interval(), FRAME_INTERVAL_UNCAPPED);
        assert!(
            !v.paint(&both, 120, 40, t0).is_empty(),
            "re-sent after the switch"
        );
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(
            top.contains("320x138 uncapped") && top.contains("render"),
            "{top}"
        );
        assert!(top.contains("640/320 wide") && top.contains("u: clock"));
        v.key(Key::Char('r'), t0);
        v.key(Key::Char('u'), t0);
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert_eq!((v.size(), v.uncapped()), ((640, 276), false));
    }

    /// **Doc 21 cut G.1b, the step-down** (§3.4): a picture write slower than
    /// a frame skips the next frame; three in a row step the view down to
    /// the narrow frame and the low clock; ten seconds of writes that keep
    /// up step it back; `@pixel/stats` tells it.
    #[test]
    fn slow_writes_skip_a_frame_then_step_down_and_clean_ones_step_back_up() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        let mut v = supported(t0);
        v.toggle(t0);
        assert_eq!(v.config(), PixelConfig::default());
        let slow = Duration::from_millis(80);
        let quick = Duration::from_millis(2);
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert_eq!((v.size().0, v.interval()), (640, FRAME_INTERVAL));

        // One slow write: the next tick is skipped, whatever it would draw.
        assert_eq!(v.write_took(slow, t0), StepChange::Skip);
        v.look_turn = 1;
        v.tick(t0 + Duration::from_millis(500));
        assert!(v.paint(&both, 120, 40, t0).is_empty(), "skipped");
        assert_eq!(v.stats.slow_skips, 1);
        assert!(!v.paint(&both, 120, 40, t0).is_empty(), "then drawn again");
        assert_eq!(v.write_took(quick, t0), StepChange::None, "the streak ends");

        // Three in a row: stepped down.
        assert_eq!(v.write_took(slow, t0), StepChange::Skip);
        assert_eq!(v.write_took(slow, t0), StepChange::Skip);
        assert_eq!(v.write_took(slow, t0), StepChange::Down);
        assert!(v.stepped_down());
        assert_eq!(v.interval(), Duration::from_millis(100));
        assert!(v.paint(&both, 120, 40, t0).is_empty(), "the skip first");
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert_eq!(v.size().0, FRAME_W_LO, "the narrow frame");
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(
            top.contains("10 Hz") && top.contains("stepped down"),
            "{top}"
        );

        // Writes that keep up for ten seconds step it back up — not nine.
        assert_eq!(v.write_took(quick, t0), StepChange::None);
        assert_eq!(
            v.write_took(quick, t0 + Duration::from_secs(9)),
            StepChange::None
        );
        assert_eq!(
            v.write_took(quick, t0 + Duration::from_secs(10)),
            StepChange::Up
        );
        assert!(!v.stepped_down());
        assert_eq!(v.interval(), FRAME_INTERVAL);
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert_eq!(v.size().0, FRAME_W);

        let stats = v.stats_lines(t0).join(" ");
        assert!(
            stats.contains("skipped behind a slow write 2")
                && stats.contains("stepped down 1 times"),
            "{stats}"
        );
    }

    /// **Doc 21 cut G.5b**: the chart picture — the orbital view on bucket
    /// B's clock, asked for on opening, on `r` and every minute, deaf to the
    /// helm's keys, closed by Esc.
    #[test]
    fn the_chart_picture_is_drawn_on_change_and_fetched_every_minute() {
        let t0 = Instant::now();
        let sky: Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/chart/sky_chart.json"
        ))
        .expect("chart fixture");
        let feeds: HashMap<String, Value> = [(mush_pixel::chart::SKY_CHART_FEED.to_string(), sky)]
            .into_iter()
            .collect();
        let mut v = supported(t0);
        assert!(v.toggle_for(PictureKind::Chart, t0));
        assert_eq!(v.kind(), PictureKind::Chart);
        assert_eq!(v.interval(), mush_pixel::picture::BUCKET_B_INTERVAL);
        assert!(v.chart_refresh_due(t0), "asked on opening");
        assert!(!v.chart_refresh_due(t0 + Duration::from_secs(59)));
        assert!(
            v.chart_refresh_due(t0 + Duration::from_secs(60)),
            "and every minute"
        );
        v.key(Key::Char('r'), t0);
        assert!(
            v.chart_refresh_due(t0 + Duration::from_secs(61)),
            "and on r"
        );
        // The helm's keys order nothing here.
        v.key(Key::Right, t0);
        v.key(Key::Char('a'), t0);
        assert!(v.take_orders().is_empty());
        assert!(!v.paint(&feeds, 160, 50, t0).is_empty(), "the chart drawn");
        assert!(
            v.paint(&feeds, 160, 50, t0).is_empty(),
            "and not again unchanged"
        );
        let (top, bottom) = v.hud(None, t0);
        assert!(
            top.starts_with("SKY CHART") && bottom.contains("r: fetch"),
            "{top} / {bottom}"
        );
        v.key(Key::Esc, t0);
        assert!(!v.is_active());
        assert!(
            !v.chart_refresh_due(t0 + Duration::from_secs(600)),
            "closed: never"
        );
        // Opening on the cockpit's screen puts the cockpit back.
        assert!(v.toggle_for(PictureKind::Cockpit, t0));
        assert_eq!(
            (v.kind(), v.interval()),
            (PictureKind::Cockpit, FRAME_INTERVAL)
        );
        // And in sixel, for Windows Terminal.
        let mut wt = windows_terminal(t0);
        assert!(wt.toggle_for(PictureKind::Chart, t0));
        let bytes = String::from_utf8_lossy(&wt.paint(&feeds, 160, 50, t0)).into_owned();
        assert!(bytes.contains("\x1bP0;1;0q"), "a sixel chart");
    }

    /// **Doc 21 cut G.8**: the replay's clock — paused on bucket B's clock,
    /// a tenth of a second while it plays, at the arena's own speed and then
    /// `f` faster, stopping at the end and playing from the start again.
    #[test]
    fn the_replay_clock_plays_seeks_and_stops_at_the_end() {
        let t0 = Instant::now();
        let mut v = supported(t0);
        assert!(v.toggle_for(PictureKind::Replay, t0));
        assert_eq!(v.kind(), PictureKind::Replay);
        v.replay_set_end(10_000);
        v.replay_seek(5_000);
        assert_eq!(v.replay().t_ms, 5_000);
        assert_eq!(v.interval(), mush_pixel::picture::BUCKET_B_INTERVAL);
        v.key(Key::Char(' '), t0);
        assert!(v.replay().playing);
        assert_eq!(v.interval(), REPLAY_PLAY_INTERVAL);
        v.tick(t0 + Duration::from_millis(500));
        assert_eq!(v.replay().t_ms, 5_500, "the arena's own clock");
        v.key(Key::Char('f'), t0);
        assert_eq!(v.replay().speed(), 4);
        v.tick(t0 + Duration::from_millis(1_000));
        assert_eq!(v.replay().t_ms, 7_500, "four times");
        v.tick(t0 + Duration::from_millis(2_000));
        assert_eq!(v.replay().t_ms, 10_000, "held at the end");
        assert!(!v.replay().playing, "and stopped");
        v.key(Key::Char(' '), t0 + Duration::from_millis(2_000));
        assert_eq!(
            (v.replay().t_ms, v.replay().playing),
            (0, true),
            "from the start again"
        );
        // A seek pauses; the end bounds it.
        v.replay_seek(99_000);
        assert_eq!((v.replay().t_ms, v.replay().playing), (10_000, false));
        // The helm's keys order nothing here.
        v.key(Key::Right, t0);
        assert!(v.take_orders().is_empty());
        let (top, bottom) = v.hud(None, t0);
        assert!(
            top.starts_with("REPLAY") && bottom.contains("space: play"),
            "{top} / {bottom}"
        );
        // The replay closed under it closes the view.
        v.close_kind(PictureKind::Chart);
        assert!(v.is_active());
        v.close_kind(PictureKind::Replay);
        assert!(!v.is_active());
    }

    /// **Doc 21 cut G.6a**: the doll page — bucket B's clock, deaf to the
    /// helm, its HUD, closed by Esc.
    #[test]
    fn the_doll_page_is_drawn_on_change_and_deaf_to_the_helm() {
        let t0 = Instant::now();
        let cockpit: Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json"
        ))
        .expect("cockpit fixture");
        let feeds: HashMap<String, Value> =
            [(mush_pixel::cockpit::COCKPIT_FEED.to_string(), cockpit)]
                .into_iter()
                .collect();
        let mut v = supported(t0);
        assert!(v.toggle_for(PictureKind::Doll, t0));
        assert_eq!(v.interval(), mush_pixel::picture::BUCKET_B_INTERVAL);
        v.key(Key::Right, t0);
        v.key(Key::Char('a'), t0);
        assert!(v.take_orders().is_empty());
        assert!(!v.paint(&feeds, 160, 50, t0).is_empty(), "drawn");
        assert!(
            v.paint(&feeds, 160, 50, t0).is_empty(),
            "and not again unchanged"
        );
        let (top, bottom) = v.hud(None, t0);
        assert!(
            top.starts_with("ARMOR") && bottom.contains("Esc/q"),
            "{top} / {bottom}"
        );
        v.key(Key::Esc, t0);
        assert!(!v.is_active());
    }

    /// `[pixel]`'s numbers are held to sane bounds.
    #[test]
    fn the_config_is_held_to_sane_bounds() {
        let cfg = PixelConfig::from_millis(1, 5, 0, 0, true).with_sixel_max_scale(0);
        assert_eq!(cfg.frame_interval, Duration::from_millis(10));
        assert_eq!(
            cfg.low_interval,
            Duration::from_millis(10),
            "never faster than the clock"
        );
        assert_eq!(
            (cfg.step_down_after, cfg.step_up_after, cfg.sixel_max_scale),
            (1, Duration::from_secs(1), 1)
        );
        assert_eq!(
            PixelConfig::default()
                .with_sixel_max_scale(99)
                .sixel_max_scale,
            8
        );
        let cfg = PixelConfig::from_millis(50, 100, 3, 10, false);
        assert_eq!(cfg, PixelConfig::default());
    }

    /// The feed names the engine's cockpit picture reads are the ones this
    /// TUI holds its keyframes under.
    #[test]
    fn the_picture_reads_the_feeds_the_tui_holds() {
        assert_eq!(mush_pixel::cockpit::COCKPIT_FEED, COCKPIT_FEED);
        assert_eq!(mush_pixel::cockpit::ARENA_MAP_FEED, ARENA_MAP_FEED);
        assert_eq!(
            CockpitPicture::new().feeds(),
            [COCKPIT_FEED, ARENA_MAP_FEED]
        );
    }

    // ---- doc 21 cut G.12b: the cockpit's keys ---------------------------------

    /// A kitty view open on the fixture frame, with `edit` applied to it and
    /// the frame observed.
    fn flying(edit: impl FnOnce(&mut Value)) -> (PixelView, Value, Instant) {
        let t0 = Instant::now();
        let (mut cockpit, _) = fixtures();
        edit(&mut cockpit);
        let mut v = supported(t0);
        assert!(v.toggle_for(PictureKind::Cockpit, t0));
        v.observe(&cockpit, t0);
        (v, cockpit, t0)
    }

    /// `w` from rest orders a tenth of the top speed and the HUD shows the
    /// order beside the frame's speed; `s` steps back; `x` is all stop. The
    /// frame's `max_speed_kph` sets the step (at least 5 kph).
    #[test]
    fn g12b_w_from_rest_orders_a_tenth_of_the_top_speed() {
        // G.12a's fixture names the line tank's ceilings; dropped here so the
        // step is a tenth of the default 60.
        let (mut v, cockpit, t0) = flying(|c| {
            c["speed_kph"] = 0.into();
            if let Some(frame) = c.as_object_mut() {
                frame.remove("max_speed_kph");
                frame.remove("reverse_kph");
            }
        });
        assert_eq!(v.key(Key::Char('w'), t0), KeyUse::Used);
        assert_eq!(
            v.take_orders(),
            ["SPEED 6 QUIET"],
            "a tenth of the default 60"
        );
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(top.contains("spd 0→6"), "{top}");
        v.key(Key::Char('s'), t0 + super::super::helm::ORDER_GAP);
        assert_eq!(v.take_orders(), ["SPEED 0 QUIET"]);
        // The frame's own ceiling: 43 kph steps by 5.
        let (mut v, cockpit, t0) = flying(|c| {
            c["speed_kph"] = 0.into();
            c["max_speed_kph"] = 43.into();
            c["reverse_kph"] = 12.into();
        });
        v.key(Key::Char('w'), t0);
        assert_eq!(v.take_orders(), ["SPEED 5 QUIET"]);
        // The frame reaches it: the HUD drops the arrow.
        let mut reached = cockpit.clone();
        reached["speed_kph"] = 5.into();
        reached["t_ms"] = 62_250.into();
        v.observe(&reached, t0);
        let (top, _) = v.hud(Some(&reached), t0);
        assert!(top.contains("spd 5 ") && !top.contains('→'), "{top}");
        // `x`: speed zero at once, and a turn stopped where the picture shows
        // the tank.
        v.key(Key::Right, t0);
        let _ = v.take_orders();
        v.key(Key::Char('x'), t0 + Duration::from_millis(10));
        let orders = v.take_orders();
        assert!(orders.contains(&"SPEED 0 QUIET".to_string()), "{orders:?}");
        assert_eq!(v.helm().turning(), 0);
    }

    /// `f` sends the verb that flips the frame's `weapons_free` (missing reads
    /// free), and the flip stands until the next frame says; the HUD and the
    /// legend follow it.
    #[test]
    fn g12b_f_sends_hold_or_free_by_the_frame() {
        let (mut v, cockpit, t0) = flying(|_| {});
        assert!(v.weapons_free(), "a frame without the field reads free");
        v.key(Key::Char('f'), t0);
        assert_eq!(v.take_orders(), ["FIRE HOLD"]);
        let (top, bottom) = v.hud(Some(&cockpit), t0);
        assert!(
            top.contains("weapons HOLD") && bottom.contains("f:free"),
            "{top} / {bottom}"
        );
        v.key(Key::Char('f'), t0);
        assert_eq!(v.take_orders(), ["FIRE FREE"], "the flip stood");
        // The same frame again changes nothing; a new one is the truth.
        v.observe(&cockpit, t0);
        assert!(v.weapons_free());
        let (mut held, _, t0) = flying(|c| c["weapons_free"] = false.into());
        held.key(Key::Char('f'), t0);
        assert_eq!(held.take_orders(), ["FIRE FREE"]);
    }

    /// `l` and `F` read whether their rules stand off the frame's `rules`
    /// (a new frame only, the press's flip assumed until then, as `f`), and
    /// their `OFF` removes the slots the frame shows holding them: the lock
    /// rule wherever it sits, never a guessed slot 1, and the fire rules
    /// alone, leaving a hold rule standing. A frame without `rules` says
    /// nothing, and the flips stand.
    #[test]
    fn standing_rules_follow_the_frame_and_remove_their_own_slots() {
        let rules = |t_ms: i64, rows: Value| {
            move |c: &mut Value| {
                c["t_ms"] = t_ms.into();
                c["rules"] = rows;
            }
        };
        let rows = serde_json::json!([
            { "slot": 1, "rule": { "action": "hold_fire" } },
            { "slot": 2, "rule": { "action": "fire" } },
            { "slot": 3, "rule": { "action": "lock" } },
            { "slot": 4, "rule": { "action": "fire" } },
            { "slot": 4, "rule": { "action": "lock" } },
        ]);
        let (mut v, cockpit, t0) = flying(rules(1_000, rows));
        v.key(Key::Char('l'), t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(
            v.take_orders(),
            ["MIND RULE 3 OFF", "MIND RULE 2 OFF", "MIND RULE 4 OFF"]
        );
        // Pressed again inside the pulse: the flips stand, so both arm.
        v.key(Key::Char('l'), t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(
            v.take_orders(),
            [
                "LOCK nearest WHEN nolock",
                "FIRE ALL WHEN odds >= 60 AND target = best_hostile"
            ]
        );
        // And again before a frame shows the armings: `l` has no slot to
        // name; `F`'s blanket `OFF` reaches the arming still in flight.
        v.key(Key::Char('l'), t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(v.take_orders(), ["FIRE ALL OFF"]);
        // The same frame again changes nothing; a new one is the truth.
        v.observe(&cockpit, t0);
        v.key(Key::Char('l'), t0);
        assert_eq!(v.take_orders(), ["LOCK nearest WHEN nolock"]);
        let mut next = cockpit.clone();
        rules(
            2_000,
            serde_json::json!([{ "slot": 5, "rule": { "action": "lock" } }]),
        )(&mut next);
        v.observe(&next, t0);
        v.key(Key::Char('l'), t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(
            v.take_orders(),
            [
                "MIND RULE 5 OFF",
                "FIRE ALL WHEN odds >= 60 AND target = best_hostile"
            ]
        );
        // A frame without `rules` leaves the flips standing.
        let mut bare = next.clone();
        bare["t_ms"] = 3_000.into();
        if let Some(frame) = bare.as_object_mut() {
            frame.remove("rules");
        }
        v.observe(&bare, t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(v.take_orders(), ["FIRE ALL OFF"]);
    }

    /// **16c Q-PT1**: a range frame puts `RANGE` on the HUD's top line beside
    /// the gate; a skirmish's frame, or one without the key, does not.
    #[test]
    fn q_pt1_the_hud_says_range_on_a_range() {
        let (mut v, cockpit, t0) = flying(|c| c["mode"] = "range".into());
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(top.contains("weapons free  RANGE  |"), "{top}");
        let (mut v, cockpit, t0) = flying(|c| c["mode"] = "skirmish".into());
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(!top.contains("RANGE"), "{top}");
        let (mut v, cockpit, t0) = flying(|c| {
            if let Some(frame) = c.as_object_mut() {
                frame.remove("mode");
            }
        });
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(!top.contains("RANGE"), "{top}");
    }

    /// `g` is the volley: bare `FIRE ALL`.
    #[test]
    fn g12b_g_sends_fire_all() {
        let (mut v, _, t0) = flying(|_| {});
        assert_eq!(v.key(Key::Char('g'), t0), KeyUse::Used);
        assert_eq!(v.take_orders(), ["FIRE ALL"]);
    }

    /// `t` walks the contacts — hostiles, then the unidentified, then
    /// friends, nearest first — from the frame's lock, a press inside a pulse
    /// stepping on from the last one sent; `T` walks back; no lock starts at
    /// the first; no contacts, nothing.
    #[test]
    fn g12b_t_walks_the_contacts_in_order() {
        // The fixture locks BA; the order is BA, X3, X4, RB.
        let (mut v, cockpit, t0) = flying(|_| {});
        let mut sent = Vec::new();
        for _ in 0..4 {
            v.key(Key::Char('t'), t0);
            sent.extend(v.take_orders());
        }
        assert_eq!(sent, ["LOCK X3", "LOCK X4", "LOCK RB", "LOCK BA"]);
        v.key(Key::Char('T'), t0);
        assert_eq!(v.take_orders(), ["LOCK RB"]);
        // The frame confirms RB: the cursor gives way to it.
        let mut on_rb = cockpit.clone();
        on_rb["lock_designator"] = "RB".into();
        v.observe(&on_rb, t0);
        v.key(Key::Char('T'), t0);
        assert_eq!(v.take_orders(), ["LOCK X4"]);
        let (mut free, _, t0) = flying(|c| {
            c["lock"] = Value::Null;
            c["lock_designator"] = Value::Null;
        });
        free.key(Key::Char('T'), t0);
        assert_eq!(free.take_orders(), ["LOCK BA"], "from no lock, the first");
        let (mut empty, _, t0) = flying(|c| c["contacts"] = serde_json::json!([]));
        empty.key(Key::Char('t'), t0);
        assert!(empty.take_orders().is_empty());
    }

    /// `F1` prefills `ORDER ALL `, `F2` … `F6` the squads; `F7` and up are
    /// the app's; nothing is sent.
    #[test]
    fn g12b_the_function_keys_prefill_orders() {
        let (mut v, _, t0) = flying(|_| {});
        assert_eq!(v.key(Key::F(1), t0), KeyUse::Prefill("ORDER ALL ".into()));
        assert_eq!(v.key(Key::F(2), t0), KeyUse::Prefill("ORDER 2 ".into()));
        assert_eq!(v.key(Key::F(6), t0), KeyUse::Prefill("ORDER 6 ".into()));
        assert_eq!(v.key(Key::F(7), t0), KeyUse::Passed);
        assert!(v.take_orders().is_empty());
        // The global keys pass; Esc and `q` close nothing.
        for key in [
            Key::Char('0'),
            Key::Char('"'),
            Key::Char('/'),
            Key::Char('?'),
            Key::Char('p'),
            Key::Enter,
            Key::Esc,
            Key::Ctrl(']'),
        ] {
            assert_eq!(v.key(key, t0), KeyUse::Passed, "{key:?}");
        }
        assert_eq!(v.key(Key::Char('q'), t0), KeyUse::Used);
        assert!(v.is_active(), "q is the look now, not a close");
    }

    #[test]
    fn dt_function_keys_use_projected_slot_versions_and_fail_closed() {
        let projection = serde_json::json!({"id":"7","revision":"8","term":"9","leader_slot":1,
            "slots":[{"slot":1,"callsign":"RA","pilot":"Aster","controller":"player","order_prefill":"ORDER DT:7:8:9 1 "}],
            "all_order_prefill":"ORDER DT:7:8:9 ALL ","my_order":null,"wilco_command":null,"negative_command":null});
        let (mut view, _, now) = flying(|c| c["detachment"] = projection.clone());
        assert_eq!(
            view.key(Key::F(1), now),
            KeyUse::Prefill("ORDER DT:7:8:9 1 ".into())
        );
        assert_eq!(view.key(Key::F(2), now), KeyUse::Used);
        assert!(view.take_orders().is_empty());
        let (mut invalid, _, now) =
            flying(|c| c["detachment"] = serde_json::json!({"malformed":true}));
        assert_eq!(invalid.key(Key::F(1), now), KeyUse::Used);
        assert!(invalid.take_orders().is_empty());
    }

    /// `v` swaps the first-person picture for the overhead, then the 2.5D
    /// tactical view, and back; the camera, the look and the helm outlive a
    /// hide.
    #[test]
    fn g12b_v_swaps_to_the_overhead_and_a_hide_keeps_the_cockpit() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        let mut v = supported(t0);
        v.toggle_for(PictureKind::Cockpit, t0);
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        let first = v.stats.image_bytes;
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::Overhead);
        assert!(!v.paint(&both, 120, 40, t0).is_empty(), "a new picture");
        assert_ne!(v.stats.image_bytes, first);
        assert_eq!(v.size(), (640, 276), "the cockpit picture's own size");
        let (top, _) = v.hud(Some(&cockpit), t0);
        assert!(top.starts_with("PIXEL OVERHEAD"), "{top}");
        // A look and a turn, then a hide and a show: all of it still there
        // (the turn stopped by the hide, as a switch away stops the helm).
        v.key(Key::Char('e'), t0);
        v.tick(t0 + Duration::from_millis(500));
        v.key(Key::Char('e'), t0);
        let look = v.look_mdeg();
        v.key(Key::Right, t0);
        let _ = v.take_orders();
        v.hide();
        assert_eq!(v.helm().turning(), 0);
        assert!(v.take_orders().iter().all(|o| o.starts_with("HEADING ")));
        assert!(v.toggle_for(PictureKind::Cockpit, t0));
        assert_eq!((v.camera(), v.look_mdeg()), (CockpitCamera::Overhead, look));
        assert!(v.helm().ordered().is_some(), "the helm's order stands");
        // Second `v` transitions to the fixed-angle 2.5D tactical view,
        // scaling up to 1280px wide when the terminal cell size permits and
        // emitting retained `a=t` uploads + `a=p` placements.
        v.set_cell_size(CellSize {
            width: 14,
            height: 28,
        });
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::Tactical25D);
        let iso_bytes = v.paint(&both, 120, 40, t0);
        assert!(!iso_bytes.is_empty(), "the 2.5D picture");
        let iso_wire = String::from_utf8_lossy(&iso_bytes);
        assert!(iso_wire.contains("a=t,f=100"), "uploads retained sheets");
        assert!(iso_wire.contains("a=p,i="), "places sprites and terrain");
        assert!(
            iso_wire.contains("c=120,r=26"),
            "fills the full 120x26 cell box"
        );
        assert_eq!(v.size(), (1200, 520), "scaled to terminal pixel size");
        // Stationary second tick in 2.5D mode skips sending any bytes!
        assert!(
            v.paint(&both, 120, 40, t0).is_empty(),
            "unchanged 2.5D tick is skipped"
        );
        let (top_25d, _) = v.hud(Some(&cockpit), t0);
        assert!(top_25d.starts_with("PIXEL 2.5D"), "{top_25d}");
        // Eviction error (`q=1` APC reply) marks the image for re-upload.
        v.graphics_image_err(100);
        let recovery = v.paint(&both, 120, 40, t0);
        assert!(
            String::from_utf8_lossy(&recovery).contains("a=t,f=100,t=d,i=100"),
            "re-uploads evicted terrain image 100"
        );
        // Third `v` returns to first-person, which also scales up to 1280px
        // wide when the terminal cell pixel size is known (640px fallback when None).
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::FirstPerson);
        let fp_hidpi = v.paint(&both, 128, 44, t0);
        assert!(!fp_hidpi.is_empty());
        assert_eq!(
            v.size(),
            (1280, 560),
            "first-person Kitty scales up to 1280px wide with cell size"
        );
        // Fourth `v` steps to Overhead with known cell size -> 1280x560 retained Kitty.
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::Overhead);
        let oh_hidpi = v.paint(&both, 128, 44, t0);
        assert!(!oh_hidpi.is_empty());
        assert!(
            String::from_utf8_lossy(&oh_hidpi).contains("i=160"),
            "uploads retained overhead ground canvas"
        );
        assert_eq!(
            v.size(),
            (1280, 560),
            "overhead Kitty scales up to 1280px wide with cell size"
        );
    }

    /// The legend names every flight key inside the 120-column floor, held
    /// or toggled, free or held fire.
    #[test]
    fn g12b_the_legend_fits_the_floor() {
        for (arrows, letters) in [(false, false), (true, false), (true, true)] {
            for free in [false, true] {
                let legend = cockpit_legend(arrows, letters, free);
                assert!(legend.chars().count() <= 120, "{legend}");
                for key in [
                    "turn",
                    "w/s:speed",
                    "x:stop",
                    "q/e:look",
                    "c:center",
                    "spc:steady",
                    "v:view",
                    "g:volley",
                    "t/T:lock",
                    "F1-6:order",
                    "p:text",
                ] {
                    assert!(legend.contains(key), "{key}: {legend}");
                }
            }
        }
        assert!(cockpit_legend(false, false, true).contains("f:hold"));
        assert!(cockpit_legend(false, false, false).contains("f:free"));
    }

    #[test]
    fn cockpit_glass_toggle_and_direct_flight_hotkeys() {
        let projection = serde_json::json!({
            "id": "7",
            "revision": "8",
            "term": "9",
            "leader_slot": 1,
            "slots": [
                {
                    "slot": 1,
                    "callsign": "RA",
                    "pilot": "Aster",
                    "controller": "player",
                    "order_prefill": "ORDER DT:7:8:9 1 "
                }
            ],
            "all_order_prefill": "ORDER DT:7:8:9 ALL ",
            "my_order": {
                "sequence": "3",
                "from": "RA",
                "objective": "Hold ridge",
                "response": null
            },
            "wilco_command": "WILCO DT:7:8 3",
            "negative_command": "NEGATIVE DT:7:8 3"
        });
        let (mut v, cockpit, t0) = flying(|c| {
            c["ecm"] = "off".into();
            c["detachment"] = projection;
        });
        let (_, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));

        // Canopy glass is on by default; `b` toggles it and triggers a repaint.
        assert!(v.glass());
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert!(v.paint(&both, 120, 40, t0).is_empty(), "unchanged");
        assert_eq!(v.key(Key::Char('b'), t0), KeyUse::Used);
        assert!(!v.glass());
        assert!(
            !v.paint(&both, 120, 40, t0).is_empty(),
            "repainted without glass"
        );

        // `n` scans the current lock (`BA`); `z` sends STARTUP.
        v.key(Key::Char('n'), t0);
        v.key(Key::Char('z'), t0);
        assert_eq!(v.take_orders(), ["SCAN BA", "STARTUP"]);

        // `m` toggles EMCON on/off when the hull carries an ECM pod.
        v.key(Key::Char('m'), t0);
        assert_eq!(v.take_orders(), ["EMCON on"]);
        v.key(Key::Char('m'), t0);
        assert_eq!(v.take_orders(), ["EMCON off"]);

        // `l` toggles auto-target rule; `F` toggles auto-fire rule. The
        // fixture's frame holds a fire rule in slot 1 and no lock rule, so
        // `l` arms and `F` removes that slot; pressed again before a frame,
        // `l` has no slot to name and `F` arms (the full matrix is
        // `standing_rules_follow_the_frame_and_remove_their_own_slots`).
        v.key(Key::Char('l'), t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(
            v.take_orders(),
            ["LOCK nearest WHEN nolock", "MIND RULE 1 OFF"]
        );
        v.key(Key::Char('l'), t0);
        v.key(Key::Char('F'), t0);
        assert_eq!(
            v.take_orders(),
            ["FIRE ALL WHEN odds >= 60 AND target = best_hostile"]
        );

        // `y` and `N` send detachment WILCO and NEGATIVE directly.
        v.key(Key::Char('y'), t0);
        v.key(Key::Char('N'), t0);
        assert_eq!(v.take_orders(), ["WILCO DT:7:8 3", "NEGATIVE DT:7:8 3"]);

        // `Shift+1`..`Shift+4` (`!`, `@`, `#`, `$`) fire individual weapon slots.
        v.key(Key::Char('!'), t0);
        v.key(Key::Char('@'), t0);
        v.key(Key::Char('#'), t0);
        assert_eq!(v.take_orders(), ["FIRE cannon", "FIRE machine_gun"]);

        // `+`/`-` zoom in FirstPerson (`1000..=2000`) and Overhead (`500..=2000`).
        assert_eq!(v.zoom_permille(), 1000);
        v.key(Key::Char('-'), t0);
        assert_eq!(
            v.zoom_permille(),
            1000,
            "first-person zoom clamps at 1.0x floor"
        );
        v.key(Key::Char('+'), t0);
        v.key(Key::Char('='), t0);
        assert_eq!(v.zoom_permille(), 1500);
        // Each camera keeps its own zoom: the overhead opens at 1.0x
        // whatever the first-person was left at, steps below 1000 and floors
        // at 500.
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::Overhead);
        assert_eq!(v.zoom_permille(), 1000, "the overhead's own zoom");
        v.key(Key::Char('-'), t0);
        v.key(Key::Char('-'), t0);
        v.key(Key::Char('-'), t0);
        assert_eq!(
            v.zoom_permille(),
            500,
            "overhead zoom steps below 1000 down to the 500 floor"
        );
        // The 2.5D opens two steps out (half zoom) and steps back in from there.
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::Tactical25D);
        assert_eq!(v.zoom_permille(), ZOOM_25D_DEFAULT_PERMILLE);
        v.key(Key::Char('+'), t0);
        assert_eq!(v.zoom_permille(), 750);
        // Back in first-person, its zoom is where `+`/`=` left it.
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::FirstPerson);
        assert_eq!(v.zoom_permille(), 1500);

        // `frame_elapsed_ms` tracks sub-pulse elapsed time and resets on a new pulse.
        assert_eq!(v.frame_elapsed_ms(t0 + Duration::from_millis(420)), 420);
        let mut next_pulse = cockpit.clone();
        next_pulse["t_ms"] = 63_000.into();
        v.observe(&next_pulse, t0 + Duration::from_millis(1_000));
        assert_eq!(v.frame_elapsed_ms(t0 + Duration::from_millis(1_000)), 0);
    }

    #[test]
    fn sf7_space_views_paint_and_docking_keys_avoid_bare_shift_and_digits() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);

        let mut space_feeds = std::collections::HashMap::new();
        space_feeds.insert(
            mush_pixel::holotank::SPACE_HOLOTANK_FEED.to_string(),
            serde_json::json!({
                "title": "KIRKWOOD PICKET",
                "range_km": 500.0,
                "contacts": [
                    { "id": "raider", "label": "KESTREL", "x_km": 120.0, "y_km": -60.0, "z_km": 45.0, "relation": "hostile" }
                ]
            }),
        );
        space_feeds.insert(
            mush_pixel::space_cockpit::SPACE_COCKPIT_FEED.to_string(),
            serde_json::json!({
                "callsign": "UNS-HALCYON",
                "yaw_deg": 45.0,
                "pitch_deg": 5.0,
                "roll_deg": 0.0,
                "speed_mps": 4820,
                "delta_v_mps": 18500,
                "heat_permille": 240,
                "hull_pct": 94,
                "pdc_mode": "AUTO",
                "emcon": "STD",
                "bodies": [
                    {
                        "id": "neptune",
                        "label": "NEPTUNE",
                        "bearing_deg": 42.0,
                        "pitch_deg": 6.0,
                        "distance_km": 85000.0,
                        "radius_km": 24622.0,
                        "spin_deg": 30.0,
                        "ring_tilt_deg": 22.0
                    }
                ],
                "contacts": []
            }),
        );
        space_feeds.insert(
            mush_pixel::docking::SPACE_DOCKING_FEED.to_string(),
            serde_json::json!({
                "target_label": "DERELICT-KESTREL",
                "target_kind": "disabled_derelict",
                "mandatory": true,
                "paused_from_world_tick": true,
                "dx_mm": 60,
                "dy_mm": -40,
                "dz_mm": 3200,
                "pitch_mdeg": 300,
                "yaw_mdeg": -400,
                "roll_mdeg": 500,
                "vx_mmps": 0,
                "vy_mmps": 0,
                "vz_mmps": 420,
                "dampeners": true,
                "status": "ALIGNED-READY"
            }),
        );

        // 1. Holo-Tank view paints in Kitty and rotates azimuth on `,` / `.`
        assert!(v.toggle_for(PictureKind::Holotank, t0));
        assert!(!v.paint(&space_feeds, 120, 40, t0).is_empty());
        assert_eq!(v.key(Key::Char('.'), t0), KeyUse::Used);
        assert!(!v.paint(&space_feeds, 120, 40, t0).is_empty());
        v.close();

        v.observe_space(Some(&with_orders(serde_json::json!({}), &[])), None);
        // 2. Space Bridge Canopy paints Neptune & Triton in Kitty and dispatches Space, t and f (F1-F3)
        // weapon groups (`D-35-16`)
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        assert!(!v.paint(&space_feeds, 120, 40, t0).is_empty());
        assert_eq!(v.key(Key::Char(' '), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char('t'), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char('f'), t0), KeyUse::Used);
        assert_eq!(v.take_orders(), ["+tac/beam", "+tac/torp", "+tac/railgun"]);
        // `v` cycles SpaceCockpit -> Docking -> Chart -> Holotank -> SpaceCockpit (`D-35-16`)
        assert_eq!(v.key(Key::Char('v'), t0), KeyUse::Used);
        assert_eq!(v.kind(), PictureKind::Docking);
        assert_eq!(v.key(Key::Char('v'), t0), KeyUse::Used);
        assert_eq!(v.kind(), PictureKind::Chart);
        assert_eq!(v.key(Key::Char('v'), t0), KeyUse::Used);
        assert_eq!(v.kind(), PictureKind::Holotank);
        assert_eq!(v.key(Key::Char('v'), t0), KeyUse::Used);
        assert_eq!(v.kind(), PictureKind::SpaceCockpit);
        v.close();

        // 3. 6-DOF Docking view paints and dispatches WASD, Arrows, Q/E, R/F, X while passing digits '0'..'9' (`D-35-16`)
        assert!(v.toggle_for(PictureKind::Docking, t0));
        assert!(!v.paint(&space_feeds, 120, 40, t0).is_empty());
        assert_eq!(v.key(Key::Char('w'), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char('a'), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Up, t0), KeyUse::Used);
        assert_eq!(v.key(Key::Right, t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char('q'), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char('r'), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char('x'), t0), KeyUse::Used);
        assert_eq!(
            v.take_orders(),
            [
                "+helm/dock DOCK TRANS UP",
                "+helm/dock DOCK TRANS LEFT",
                "+helm/dock DOCK PITCH UP",
                "+helm/dock DOCK YAW RIGHT",
                "+helm/dock DOCK ROLL CCW",
                "+helm/dock DOCK CLOSURE FORWARD",
                "+helm/dock DOCK DAMPENERS TOGGLE"
            ]
        );
        // Digits remain global screen switches (`KeyUse::Passed`, `D-35-16`)
        for digit in '0'..='9' {
            assert_eq!(v.key(Key::Char(digit), t0), KeyUse::Passed);
        }
    }

    #[test]
    fn sfr16_tui_docking_client_session_plays_60fps_and_submits_rle_tape() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);

        let mut space_feeds = std::collections::HashMap::new();
        space_feeds.insert(
            mush_pixel::docking::SPACE_DOCKING_FEED.to_string(),
            serde_json::json!({
                "session_id": "dock-42-1",
                "target_label": "CERES CENTRAL PORT",
                "target_kind": "station",
                "paused_from_world_tick": true,
                "dx_mm": -480,
                "dy_mm": -420,
                "dz_mm": 2400,
                "pitch_mdeg": -2880,
                "yaw_mdeg": 2520,
                "roll_mdeg": -3840,
                "vx_mmps": 0,
                "vy_mmps": 0,
                "vz_mmps": 0,
                "dampeners": true,
                "status": "APPROACHING",
                "target_tumble_mdeg_s": [0, 0, 0],
                "rcs_authority": {
                    "trans_dv_mmps_per_frame": 32,
                    "closure_dv_mmps_per_frame": 28,
                    "attitude_rate_mdeg_s_per_frame": 195,
                    "roll_rate_mdeg_s_per_frame": 260,
                    "damp_trans_mmps_per_frame": 16,
                    "damp_attitude_mdeg_s_per_frame": 95,
                    "damp_roll_mdeg_s_per_frame": 130,
                    "kg_per_pulse_batch": 1
                }
            }),
        );

        assert!(v.toggle_for(PictureKind::Docking, t0));
        assert_eq!(v.interval(), Duration::from_millis(16));
        assert!(!v.paint(&space_feeds, 120, 40, t0).is_empty());
        assert_eq!(
            v.docking_session().map(|s| s.session_id.as_str()),
            Some("dock-42-1")
        );

        // Without a frame that says that the session is the player's to fly, nothing thrusts.
        assert_eq!(v.key(Key::Char('d'), t0), KeyUse::Used);
        assert_eq!(v.docking_session().map(|s| s.pose.vx_mmps), Some(0));
        assert_eq!(v.take_notices().len(), 1);
        v.observe_space(Some(&with_orders(serde_json::json!({}), &[])), None);
        // Step one manual 60 Hz frame (`d` -> +X translation) and verify local pose advances:
        assert_eq!(v.key(Key::Char('d'), t0), KeyUse::Used);
        assert_eq!(v.docking_session().map(|s| s.pose.vx_mmps), Some(32));
        assert!(v.take_orders().is_empty(), "not yet clamped");

        // `c` and Space no longer invoke an auto-solver (`SF.R24`):
        let frames_before = v.docking_session().map_or(0, |s| s.frames_stepped());
        assert_eq!(v.key(Key::Char('c'), t0), KeyUse::Used);
        assert_eq!(v.key(Key::Char(' '), t0), KeyUse::Used);
        assert_eq!(
            v.docking_session().map_or(0, |s| s.frames_stepped()),
            frames_before,
            "`c` and Space must not auto-solve or advance the docking session"
        );
        assert!(!v.docking_session().is_some_and(|s| s.clamped()));

        // Drive the TUI 60 Hz session to clamp using real player keys and 60 Hz coast ticks:
        for _ in 0..1_200 {
            if v.docking_session().is_some_and(|s| s.clamped()) {
                break;
            }
            let s = v.docking_session().expect("session active");
            let p = s.pose;
            if p.dx_mm < -80 && p.vx_mmps < 160 {
                let _ = v.key(Key::Char('d'), t0);
            } else if p.dx_mm > 80 && p.vx_mmps > -160 {
                let _ = v.key(Key::Char('a'), t0);
            } else if p.dy_mm < -80 && p.vy_mmps < 160 {
                let _ = v.key(Key::Char('w'), t0);
            } else if p.dy_mm > 80 && p.vy_mmps > -160 {
                let _ = v.key(Key::Char('s'), t0);
            } else if p.pitch_mdeg < -500 && s.pitch_rate_mdeg_s < 350 {
                let _ = v.key(Key::Up, t0);
            } else if p.pitch_mdeg > 500 && s.pitch_rate_mdeg_s > -350 {
                let _ = v.key(Key::Down, t0);
            } else if p.yaw_mdeg > 500 && s.yaw_rate_mdeg_s > -350 {
                let _ = v.key(Key::Left, t0);
            } else if p.yaw_mdeg < -500 && s.yaw_rate_mdeg_s < 350 {
                let _ = v.key(Key::Right, t0);
            } else if p.roll_mdeg < -600 && s.roll_rate_mdeg_s < 450 {
                let _ = v.key(Key::Char('e'), t0);
            } else if p.roll_mdeg > 600 && s.roll_rate_mdeg_s > -450 {
                let _ = v.key(Key::Char('q'), t0);
            } else if p.lateral_aligned()
                && p.attitude_aligned()
                && p.roll_aligned()
                && p.vx_mmps == 0
                && p.vy_mmps == 0
                && s.pitch_rate_mdeg_s == 0
                && s.yaw_rate_mdeg_s == 0
                && s.roll_rate_mdeg_s == 0
                && p.vz_mmps < 300
            {
                let _ = v.key(Key::Char('r'), t0);
            } else {
                v.tick(t0);
            }
        }
        assert!(v.docking_session().is_some_and(|s| s.clamped()));
        let orders = v.take_orders();
        assert_eq!(orders.len(), 1);
        assert!(
            orders[0].starts_with("+helm/dock tape dock-42-1 "),
            "unexpected order: {}",
            orders[0]
        );
    }

    #[test]
    fn space_and_docking_hud_is_not_ground_tank_and_holotank_passes_global_keys() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);

        for kind in [
            PictureKind::SpaceCockpit,
            PictureKind::Holotank,
            PictureKind::Docking,
        ] {
            assert!(v.toggle_for(kind, t0));
            let (top, bottom) = v.hud(None, t0);
            assert!(
                !top.contains("PIXEL VIEW") && !bottom.contains("NOT_IN_A_COCKPIT"),
                "{kind:?} HUD leaked ground-tank text: top={top:?} bottom={bottom:?}"
            );
            v.close();
        }

        // `SSH-H-06`: `Holotank` must pass global screen/overlay keys (`0..=9`, `?`, `"`, `:`, Ctrl, Alt).
        assert!(v.toggle_for(PictureKind::Holotank, t0));
        for digit in '0'..='9' {
            assert_eq!(v.key(Key::Char(digit), t0), KeyUse::Passed);
        }
        // `+` too (2026-11-24): the holotank does not zoom on it, so it opens
        // the box as on every screen.
        for ch in ['?', '"', ':', ';', '/', '\\', '+'] {
            assert_eq!(v.key(Key::Char(ch), t0), KeyUse::Passed);
        }
        assert_eq!(v.key(Key::Ctrl('k'), t0), KeyUse::Passed);
        assert_eq!(v.key(Key::Alt('1'), t0), KeyUse::Passed);
    }

    #[test]
    fn hostile_pty_dims_and_extreme_cell_sizes_stay_bounded_in_kitty_views() {
        assert_eq!(
            picture_area(u16::MAX, u16::MAX),
            (1, 2, crate::caps::MAX_WIDTH, 132)
        );
        assert_eq!(picture_area(0, 0), (1, 2, 1, 1));

        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        let mut v = supported(t0);
        v.set_cell_size(CellSize {
            width: 1,
            height: u16::MAX,
        });
        assert!(v.toggle_for(PictureKind::Cockpit, t0));

        // Paint FirstPerson, Overhead, and Tactical25D at u16::MAX × u16::MAX.
        for _ in 0..3 {
            let bytes = v.paint(&both, u16::MAX, u16::MAX, t0);
            assert!(!bytes.is_empty());
            let (w, h) = v.size();
            assert!(
                w <= mush_pixel::iso25d::MAX_WIDTH_PX && h <= mush_pixel::iso25d::MAX_HEIGHT_PX,
                "rendered size {w}x{h} exceeded Kitty ceiling"
            );
            v.key(Key::Char('v'), t0);
        }
    }

    /// Regression test (HIGH-14): `GraphicsImageErr`, resize, and `CellSize`
    /// churn are rate-limited to [`REBAKE_MIN_INTERVAL`], and repeated
    /// `GraphicsImageErr` replies disable the retained Kitty cache.
    #[test]
    fn high14_rebakes_are_rate_limited_and_repeated_image_errs_disable_retained() {
        let t0 = Instant::now();
        let (cockpit, map) = fixtures();
        let both = feeds(Some(&cockpit), Some(&map));
        let mut v = supported(t0);
        v.set_cell_size(CellSize {
            width: 10,
            height: 20,
        });
        assert!(v.toggle_for(PictureKind::Cockpit, t0));
        // Switch to Tactical25D (retained Kitty compositor).
        v.key(Key::Char('v'), t0);
        v.key(Key::Char('v'), t0);
        assert_eq!(v.camera(), CockpitCamera::Tactical25D);
        assert!(!v.paint(&both, 120, 40, t0).is_empty());
        assert!(v.paint(&both, 120, 40, t0).is_empty());

        // First resize takes effect immediately.
        let r1 = v.paint(&both, 124, 42, t0 + Duration::from_millis(10));
        assert!(
            String::from_utf8_lossy(&r1).contains("a=t,f=100,t=d,i=100"),
            "first resize re-bakes terrain"
        );
        let size_r1 = v.size();
        // Second resize / CellSize churn within REBAKE_MIN_INTERVAL is debounced:
        // geometry stays at `size_r1` and no full terrain re-bake is emitted.
        v.cell_size(CellSize {
            width: 12,
            height: 24,
        });
        let r2 = v.paint(&both, 126, 44, t0 + Duration::from_millis(50));
        assert_eq!(
            v.size(),
            size_r1,
            "rapid resize/CellSize within 500ms must hold prior geometry"
        );
        assert!(
            !String::from_utf8_lossy(&r2).contains("a=t,f=100,t=d,i=100"),
            "rapid resize/CellSize within 500ms must not trigger a terrain re-bake"
        );
        // Once REBAKE_MIN_INTERVAL elapses, the new geometry settles cleanly.
        let r3 = v.paint(
            &both,
            126,
            44,
            t0 + REBAKE_MIN_INTERVAL + Duration::from_millis(20),
        );
        assert!(
            String::from_utf8_lossy(&r3).contains("a=t,f=100,t=d,i=100"),
            "geometry re-bakes terrain after 500ms interval"
        );
        assert_ne!(v.size(), size_r1, "geometry updated after 500ms interval");

        // GraphicsImageErr: first re-uploads, rapid second is ignored, repeated
        // errors disable retained Kitty mode cleanly.
        let t_err = t0 + Duration::from_secs(2);
        v.graphics_image_err_at(100, t_err);
        let rec1 = v.paint(&both, 126, 44, t_err);
        assert!(
            String::from_utf8_lossy(&rec1).contains("a=t,f=100,t=d,i=100"),
            "first GraphicsImageErr re-uploads"
        );
        v.graphics_image_err_at(100, t_err + Duration::from_millis(50));
        let rec2 = v.paint(&both, 126, 44, t_err + Duration::from_millis(50));
        assert!(
            !String::from_utf8_lossy(&rec2).contains("a=t,f=100,t=d,i=100"),
            "second GraphicsImageErr within 500ms must not re-upload i=100"
        );
        assert!(!v.retained_disabled());
        for i in 2..IMAGE_ERR_DISABLE_AFTER {
            v.graphics_image_err_at(100, t_err + Duration::from_millis(50 * u64::from(i)));
        }
        assert!(
            v.retained_disabled(),
            "repeated GraphicsImageErr replies must disable retained Kitty cache"
        );
        // Subsequent paints fall back to the bounded single-frame Kitty path (`i=1`).
        let fallback = v.paint(&both, 126, 44, t_err + Duration::from_secs(1));
        assert!(
            String::from_utf8_lossy(&fallback).contains("i=1"),
            "fallback uses single-frame Kitty image id=1"
        );
    }

    /// **Each key of the bridge asks the row of its order** (CL.8e, Q-53-1): an order that is off sends
    /// nothing and says why, in the server's words. The frame is the server's own, of a gunner.
    #[test]
    fn cl8e_a_key_whose_order_is_off_says_why_and_sends_nothing() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        let frame = super::super::space_orders::testing::space_sample("space_cockpit.json");
        v.observe_space(Some(&frame), None);
        let mut press = |key: Key| {
            let _ = v.key(key, t0);
            (v.take_orders(), v.take_notices())
        };
        let gives = |line: &str| (vec![line.to_owned()], Vec::<String>::new());
        let says = |line: &str| (Vec::<String>::new(), vec![line.to_owned()]);
        let helm = "Your bridge station (tactical) does not control the movement channel.";
        for (key, wants) in [
            (' ', gives("+tac/beam")),
            ('g', gives("+tac/beam")),
            ('r', gives("+tac/scan")),
            ('P', gives("+tac/pdc auto")),
            ('k', gives("+helm/emcon ghost")),
            ('t', says("No torpedo left her tubes: she carries none.")),
            ('f', says("No round left her spinal gun: she carries none.")),
            ('x', says(helm)),
            ('h', says(helm)),
            ('y', says(helm)),
            ('o', says(helm)),
            ('b', says(helm)),
            ('j', says(helm)),
            // Free flight and a passage have this one, and a fight has not.
            ('u', says(NO_SUCH_ORDER)),
        ] {
            assert_eq!(press(Key::Char(key)), wants, "{key}");
        }
        // These are no orders at all.
        for key in ['z', 'c', 'q', 'd', 'D'] {
            assert_eq!(press(Key::Char(key)), (vec![], vec![]), "{key}");
        }
    }

    /// B-94, B-04: `Tab` locks the next ship and never a rock, and `P` leaves the automatic mode.
    #[test]
    fn b94_b04_the_lock_and_the_point_defense_keys() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        let frame = serde_json::json!({
            "hull_pct": 100, "pdc_mode": "AUTO",
            "contacts": [
                { "id": "rock-1", "kind": "rock", "relation": "neutral" },
                { "id": "merchant-1", "kind": "ship", "relation": "neutral" }
            ]
        });
        v.observe_space(Some(&with_orders(frame.clone(), &[])), None);
        let _ = v.key(Key::Char('P'), t0);
        let _ = v.key(Key::Tab, t0);
        assert_eq!(v.take_orders(), ["+tac/pdc manual", "+tac/lock merchant-1"]);
        // The server's word on a lock that is not hostile.
        let friendly = "Cannot fire on a non-hostile contact.";
        v.observe_space(Some(&with_orders(frame, &[("+tac/beam", friendly)])), None);
        let _ = v.key(Key::Char('g'), t0);
        assert_eq!(v.take_notices(), [friendly]);
        assert!(v.take_orders().is_empty());
    }

    /// B-143: in a cluster the feeds carry no `fire`, no lock and no cockpit contacts; the
    /// rocks stand in `space.holotank` alone (`tacsim::space`'s cluster branch).
    #[test]
    fn b143_the_match_and_approach_keys_act_on_a_cluster_rock() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        let space = serde_json::json!({
            "hull_pct": 100, "disabled": false, "delta_v_mps": 500.0, "emcon": "STD",
            "contacts": [],
            "mining": { "cluster": "belt-7", "matched_rock": null, "approaching_rock": null }
        });
        let space = with_orders(space, &[]);
        let holo = serde_json::json!({
            "range_km": 5.0,
            "contacts": [
                { "id": "me", "kind": "ship", "you": true, "x_km": 3.8, "y_km": 0.0, "z_km": 0.0 },
                { "id": "A", "kind": "rock", "label": "ROCK A", "locked": false,
                  "x_km": 1.2, "y_km": 0.0, "z_km": 0.0 },
                { "id": "B", "kind": "rock", "label": "ROCK B", "locked": false,
                  "x_km": 3.0, "y_km": 0.0, "z_km": 0.0 },
                { "id": "C", "kind": "rock", "label": "ROCK C", "locked": false,
                  "x_km": -2.0, "y_km": 0.0, "z_km": 0.0 }
            ]
        });
        v.observe_space(Some(&space), Some(&holo));
        // The nearest rock first, and the key line names it.
        let _ = v.key(Key::Char('y'), t0);
        let _ = v.key(Key::Char('h'), t0);
        assert_eq!(v.take_orders(), ["+helm/approach B", "+helm/match B"]);
        assert!(v.hud(None, t0).1.contains("Tab:rock  h/y:match/appr B"));
        // `Tab` and `Shift+Tab` choose another and send nothing.
        let _ = v.key(Key::Tab, t0);
        assert!(v.take_orders().is_empty());
        assert!(v.hud(None, t0).1.contains("h/y:match/appr C"));
        let _ = v.key(Key::BackTab, t0);
        let _ = v.key(Key::BackTab, t0);
        assert!(v.take_orders().is_empty());
        v.observe_space(Some(&space), Some(&holo));
        let _ = v.key(Key::Char('h'), t0);
        assert_eq!(
            v.take_orders(),
            ["+helm/match A"],
            "the choice outlives a frame"
        );
        // The tank's keys are the same.
        v.kind = PictureKind::Holotank;
        let _ = v.key(Key::Char('y'), t0);
        assert_eq!(v.take_orders(), ["+helm/approach A"]);
    }

    /// B-137: the feed carries the ordered posture in a bubble and out of one, so the key
    /// always goes on from it.
    #[test]
    fn b137_the_emcon_key_cycles_from_the_feeds_posture() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        for (held, next) in [
            ("STD", "combat"),
            ("COMBAT", "ghost"),
            ("GHOST", "passive"),
            ("GHOST", "passive"),
            ("PASSIVE", "standard"),
        ] {
            let feed = serde_json::json!({ "hull_pct": 100, "emcon": held, "contacts": [] });
            v.observe_space(Some(&with_orders(feed, &[])), None);
            let _ = v.key(Key::Char('k'), t0);
            assert_eq!(v.take_orders(), [format!("+helm/emcon {next}")], "{held}");
        }
    }

    /// A ship that hardly moves has no course to point her nose along.
    #[test]
    fn the_course_keys_need_a_course() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        for (speed, orders) in [(4, vec![]), (5, vec!["+helm/heading 20,0"])] {
            let feed = serde_json::json!({
                "hull_pct": 100, "mode": "free_flight", "contacts": [], "speed_mps": speed,
                "prograde_bearing_deg": 20, "prograde_pitch_deg": 0
            });
            v.observe_space(Some(&with_orders(feed, &[])), None);
            let _ = v.key(Key::Char('o'), t0);
            assert_eq!(v.take_orders(), orders, "{speed} m/s");
        }
    }

    /// Q-53-15: in an encounter `h` and `y` order `match` and `intercept` against the lock when the
    /// frame opens them, and say the server's reason when it does not. A locked derelict is approached.
    #[test]
    fn cl8b_the_match_and_approach_keys_steer_against_the_lock() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::SpaceCockpit, t0));
        let why = "Guidance needs a locked contact that your sensors hold.";
        let frame = |can: bool, kind: &str| {
            let blocked = if can { None } else { Some(why) };
            serde_json::json!({
                "hull_pct": 100, "delta_v_mps": 500.0, "mode": "bubble",
                "bridge": {
                    "seat": "helm", "assigned": true, "guidance": "manual", "autopilot": null,
                    "can_intercept": can, "intercept_blocked_text": blocked,
                    "can_match": can, "match_blocked_text": blocked
                },
                "contacts": [{ "id": "corsair-1", "kind": kind, "relation": "hostile", "locked": true }],
                "fire": { "lock_id": "corsair-1", "mounts": [] }
            })
        };
        for (can, kind, orders) in [
            (
                true,
                "ship",
                vec!["+helm/guidance match", "+helm/guidance intercept"],
            ),
            (
                true,
                "derelict",
                vec!["+helm/guidance match", "+helm/approach corsair-1"],
            ),
            (false, "ship", vec![]),
        ] {
            v.observe_space(Some(&with_orders(frame(can, kind), &[])), None);
            let _ = v.key(Key::Char('h'), t0);
            let _ = v.key(Key::Char('y'), t0);
            assert_eq!(v.take_orders(), orders, "{kind}");
            assert_eq!(v.take_notices(), vec![why; 2 - orders.len()]);
            let hint = v.hud(None, t0).1;
            assert_eq!(
                hint.contains("h/y:match/intercept"),
                kind == "ship",
                "{hint}"
            );
        }
    }

    /// B-146: the holo-tank and the replay have zooms of their own.
    #[test]
    fn b146_the_tank_and_the_replay_zoom_by_themselves() {
        let t0 = Instant::now();
        let mut v = supported(t0);
        for kind in [
            PictureKind::Holotank,
            PictureKind::Replay,
            PictureKind::StationWalk,
        ] {
            v.kind = kind;
            v.active = true;
            assert_eq!(v.zoom_permille(), 1000, "{kind:?}");
            let _ = v.key(Key::Char('='), t0);
            assert_eq!(v.zoom_permille(), 1250, "{kind:?}");
        }
        v.kind = PictureKind::Cockpit;
        for (camera, zoom) in [
            (CockpitCamera::FirstPerson, 1000),
            (CockpitCamera::Overhead, 1000),
            (CockpitCamera::Tactical25D, ZOOM_25D_DEFAULT_PERMILLE),
        ] {
            v.camera = camera;
            assert_eq!(v.zoom_permille(), zoom, "{camera:?}");
        }
    }

    /// B-115: a terminal that does not report held letters repeats the key itself. However long
    /// it is held, that is one press; one that does report them takes a quick second press.
    #[test]
    fn b115_a_held_fire_key_never_fires_on_a_neutral() {
        let neutral = |c: &mut Value| {
            c["lock_designator"] = "BA".into();
            for c in c["contacts"].as_array_mut().expect("contacts") {
                c["relation"] = "neutral".into();
                c["friendly"] = false.into();
            }
        };
        let (mut v, _, mut now) = flying(neutral);
        v.key(Key::Char('g'), now);
        now += Duration::from_millis(660);
        for _ in 0..400 {
            v.key(Key::Char('g'), now);
            now += Duration::from_millis(30);
        }
        assert!(v.take_orders().is_empty());
        // The question says to pause, because a quick second press looks like a held key.
        assert_eq!(
            v.take_notices(),
            ["BA is neutral. Let go, then press a fire key again after a second to fire on it."]
        );
        // Letting go of Shift does not make a held key another key.
        v.key(Key::Char('G'), now);
        assert!(v.take_orders().is_empty());
        v.key(Key::Char('g'), now + FIRE_HELD_GAP);
        assert!(!v.take_orders().is_empty());

        // Another fire key is no repeat of the first, so it is the second press at once.
        let (mut v, _, now) = flying(neutral);
        v.key(Key::Char('g'), now);
        v.key(Key::Char('!'), now + Duration::from_millis(300));
        assert_eq!(v.take_orders(), ["FIRE cannon"]);
        assert_eq!(v.take_notices().len(), 1);

        let (mut v, _, now) = flying(neutral);
        v.keyboard_pushed = true;
        v.letters_held = true;
        v.key(Key::Char('G'), now);
        assert_eq!(
            v.take_notices(),
            ["BA is neutral. Press a fire key again to fire on it."]
        );
        v.key(Key::Char('G'), now);
        assert_eq!(v.take_orders(), ["FIRE ALL"]);
    }

    /// B-115 (Q-53-14): on a friendly or a neutral the first press names the relation and the
    /// second fires; a wreck is never fired on, and says so.
    #[test]
    fn b115_a_second_press_fires_on_a_neutral() {
        let relation = |cockpit: &mut Value, relation: &str| {
            for c in cockpit["contacts"].as_array_mut().expect("contacts") {
                if c["designator"] == "BA" {
                    c["relation"] = relation.into();
                    c["friendly"] = (relation == "friend").into();
                }
            }
        };
        let (mut v, mut cockpit, t0) = flying(|c| {
            c["lock_designator"] = "BA".into();
            relation(c, "neutral");
        });
        let ask =
            "BA is neutral. Let go, then press a fire key again after a second to fire on it.";
        v.key(Key::Char('G'), t0);
        assert!(v.take_orders().is_empty());
        assert_eq!(v.take_notices(), [ask]);
        // The next frame says the same: the question stands, and a held key does not answer it.
        v.observe(&cockpit, t0);
        v.key(Key::CharRepeat('G'), t0);
        assert!(v.take_orders().is_empty() && v.take_notices().is_empty());
        let again = t0 + FIRE_HELD_GAP;
        v.key(Key::Char('G'), again);
        assert_eq!(v.take_orders(), ["FIRE ALL"]);
        assert!(v.take_notices().is_empty());
        // The volley and the single mounts ask too, and an old question lapses.
        v.key(Key::Char('g'), again);
        assert_eq!(v.take_notices(), [ask]);
        let late = again + FIRE_CONFIRM_WINDOW + Duration::from_secs(1);
        v.key(Key::Char('!'), late);
        assert_eq!(v.take_notices(), [ask]);
        let late = late + FIRE_HELD_GAP;
        v.key(Key::Char('!'), late);
        assert_eq!(v.take_orders(), ["FIRE cannon"]);
        // Another relation under the same name starts over.
        v.key(Key::Char('G'), late);
        let _ = v.take_notices();
        relation(&mut cockpit, "friend");
        v.observe(&cockpit, late);
        v.key(Key::Char('G'), late);
        assert!(v.take_orders().is_empty());
        assert_eq!(
            v.take_notices(),
            ["BA is friendly. Let go, then press a fire key again after a second to fire on it."]
        );
        // A hostile fires at once; a wreck never does.
        relation(&mut cockpit, "hostile");
        v.observe(&cockpit, late);
        v.key(Key::Char('G'), late);
        assert_eq!(v.take_orders(), ["FIRE ALL"]);
        for c in cockpit["contacts"].as_array_mut().expect("contacts") {
            c["reads_dead"] = true.into();
        }
        v.observe(&cockpit, late);
        v.key(Key::Char('G'), late);
        v.key(Key::Char('G'), late);
        assert!(v.take_orders().is_empty());
        assert_eq!(
            v.take_notices(),
            [
                "BA is a wreck. Nothing was fired.",
                "BA is a wreck. Nothing was fired."
            ]
        );
    }

    /// B-364: the palette, the desks, the workshop, the quests and the help answer their keys
    /// over every picture.
    #[test]
    fn every_picture_passes_the_global_keys() {
        let t0 = Instant::now();
        for kind in [
            PictureKind::Replay,
            PictureKind::Doll,
            PictureKind::Chart,
            PictureKind::Cockpit,
            PictureKind::StationWalk,
            PictureKind::SpaceCockpit,
            PictureKind::Holotank,
            PictureKind::Docking,
        ] {
            let mut v = PixelView::new();
            v.probe_sent(t0);
            v.graphics_reply(true);
            assert!(v.toggle_for(kind, t0));
            for key in [
                Key::Ctrl('k'),
                Key::Ctrl('b'),
                Key::Ctrl('f'),
                Key::F(10),
                Key::F(11),
                Key::F(12),
                Key::Char('?'),
                Key::PgUp,
                Key::PgDn,
            ] {
                assert_eq!(v.key(key, t0), KeyUse::Passed, "{kind:?} {key:?}");
            }
        }
    }

    /// B-375: the evade break ends a turn in hand and a speed step still waiting, and `f` goes on
    /// from what a stance ordered.
    #[test]
    fn evade_ends_the_turn_and_a_stance_moves_the_gate() {
        let gap = super::super::helm::ORDER_GAP;
        let frame = |free: bool| {
            flying(move |c| {
                c["heading_mdeg"] = 90_000.into();
                c["heading_deg"] = 90.into();
                c["max_speed_kph"] = 43.into();
                c["weapons_free"] = free.into();
            })
        };
        let (mut v, _, t0) = frame(true);
        v.key(Key::Char('a'), t0);
        v.key(Key::Char('w'), t0);
        v.key(Key::Char('w'), t0);
        let _ = v.take_orders();
        let t1 = t0 + Duration::from_millis(100);
        v.key(Key::Char('K'), t1);
        assert_eq!(v.take_orders(), ["HEADING 270 QUIET", "SPEED 43 QUIET"]);
        for n in 1..=4 {
            v.tick(t1 + gap * n);
        }
        assert_eq!(
            v.take_orders(),
            Vec::<String>::new(),
            "nothing steers it off"
        );

        let (mut v, _, t0) = frame(true);
        v.key(Key::Char('w'), t0);
        v.key(Key::Char('w'), t0);
        let _ = v.take_orders();
        v.key(Key::Char('A'), t0);
        let ambush = v.take_orders();
        assert!(ambush.contains(&"FIRE HOLD".to_string()), "{ambush:?}");
        assert!(ambush.contains(&"SPEED 0 QUIET".to_string()), "{ambush:?}");
        v.tick(t0 + gap);
        v.key(Key::Char('f'), t0 + gap);
        assert_eq!(v.take_orders(), ["FIRE FREE"]);

        let (mut v, _, t0) = frame(false);
        v.key(Key::Char('S'), t0);
        let assault = v.take_orders();
        assert!(assault.contains(&"FIRE FREE".to_string()), "{assault:?}");
        v.key(Key::Char('f'), t0);
        assert_eq!(v.take_orders(), ["FIRE HOLD"]);
    }

    /// B-376: a held `x` flips the dampeners once, and a held thrust key adds no frame of its
    /// own: the clock thrusts on until the release, or until the chat line opens.
    #[test]
    fn a_held_docking_key_thrusts_on_the_clock_and_x_flips_once() {
        let t0 = Instant::now();
        let mut v = PixelView::new();
        v.probe_sent(t0);
        v.graphics_reply(true);
        assert!(v.toggle_for(PictureKind::Docking, t0));
        v.observe_space(Some(&with_orders(serde_json::json!({}), &[])), None);
        v.observe_docking(&serde_json::json!({
            "session_id": "dock-42-1", "dy_mm": -420, "dz_mm": 2400, "dampeners": true,
            "rcs_authority": { "trans_dv_mmps_per_frame": 32 }
        }));
        // The frames stepped, the vertical speed, and the dampeners.
        let now = |v: &PixelView| {
            let s = v.docking_session().expect("the session");
            (s.frames_stepped(), s.pose.vy_mmps, s.dampeners_on)
        };
        v.key(Key::Char('x'), t0);
        for _ in 0..3 {
            v.key(Key::CharRepeat('x'), t0);
        }
        assert_eq!(now(&v), (1, 0, false));

        v.key(Key::Char('w'), t0);
        assert_eq!(now(&v), (2, 32, false), "the press thrusts at once");
        v.key(Key::CharRepeat('w'), t0);
        v.key(Key::CharRepeat('w'), t0);
        assert_eq!(now(&v), (2, 32, false), "a repeat adds no frame");
        v.tick(t0);
        v.tick(t0);
        assert_eq!(now(&v), (4, 96, false), "the clock thrusts on");
        v.key(Key::CharRelease('w'), t0);
        v.tick(t0);
        assert_eq!(now(&v), (5, 96, false), "until the release");
        v.key(Key::CharRepeat('w'), t0);
        v.chat_opened(t0);
        v.tick(t0);
        assert_eq!(now(&v), (6, 96, false), "or the chat line");
    }
}
