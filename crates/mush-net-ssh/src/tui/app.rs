//! [`TuiApp`] — the per-connection modal TUI state (interface plan I2).
//!
//! Holds the screens, the scrollback ring, the panel store, the WHO rail,
//! the room and its exit keys, and the input line; applies each
//! [`OutputEvent`] to that state, decodes raw input into keys and acts on
//! them by mode, and paints one coalesced frame. It is pure state +
//! rendering: it owns no transport and never blocks, so the output pump can
//! drive it synchronously under the connection lock and write the resulting
//! bytes after the lock drops (invariant T2).
//!
//! **Modes** (D-I-17). The app starts in **nav** mode, where bare keys act:
//! `0`–`9` switch screens, `Tab`/`Shift-Tab` move pane focus, arrows and
//! `PgUp`/`PgDn` scroll the focused pane, `g`/`G` jump, `?` opens help,
//! `Esc` closes an overlay, and every other key is the screen's own binding
//! or — on the scene screen — a one-letter exit (D-I-19). `Enter` enters
//! **input** mode (prefilled from the focused pane's highlighted row, or
//! restoring a kept draft); `"` `:` `;` `\` `+` `/` enter it with that
//! character typed (2026-11-24: `/` no longer opens the palette; `^K` does).
//! In input mode the box is a normal
//! MUSH line with the D-I-6 editing keys, `Enter` submits and stays,
//! `Enter` on an empty box returns to nav, `Esc` returns to nav keeping the
//! draft, and every nav hotkey is `Alt+key`. `^K` (palette), `^P` (sticky
//! mode) and `^]` (detach) work from either mode. A bare key never sends a
//! mutating command (D-I-18): `Run` bindings are held to the read-only list
//! by [`validate_screens`], and the exit walk is the one carve-out.

use std::collections::{BTreeSet, HashMap, VecDeque};
use std::time::{Instant, SystemTime, UNIX_EPOCH};

use mush_ansi::AnsiTheme;
use mush_proto::{
    ClientCaps, ExitRef, InputMode, OutputEvent, PanelFrameKind, ProjectedActionReceipt,
    RequestKind, RequestOption, RespondChoice, RichText, RoomView, ViewEnvelope, WhoEntry,
};
use ratatui::Frame;
use ratatui::layout::{Constraint, Layout, Position, Rect};
use ratatui::style::{Color, Modifier, Style};
use ratatui::text::{Line, Span, Text};
use ratatui::widgets::{Block, Borders, Clear, Paragraph, Wrap};
use serde_json::Value;

use super::action_bar::{
    self, ActionBarContext, ActionBarInput, ActionSlotCommand, ContextActionBar,
};
use super::backend::{DISABLE_MOUSE_REPORTING, ENABLE_MOUSE_REPORTING};
use super::chat_offers::{
    CHAT_OFFER_LIFE_S, ChatOfferAction, OfferSource, consume_chat_offer_key,
    fold_chat_offers_from_source, is_background_ui_query, looks_like_untrusted_sys_block,
    osc52_copy_bytes, sanitize_chat_offer_prose, server_offers,
    should_always_show_sys_in_scrollback,
};
use super::cockpit_text;
use super::keys::{Arrow, Key, KeyParser, MouseButton, MouseEvent, MouseKind};
use super::market::{HOLDINGS_FEED, MARKET_FEED, MarketDesk, MarketPane};
use super::mind_workshop::MindWorkshop;
use super::panels::{
    ARENA_MAP_FEED, COCKPIT_FEED, ChanMsg, NOTICE_SENTENCE_TAG, OBSERVER_FEED, PanelOutcome,
    PanelStore, QuarryMode, REPLAY_FEED, UNIT_FEED,
};
use super::pixel::{KeyUse, PictureKind, PixelView};
use super::port_feeds::{PANEL_CHANGED_FEED, PortFeedStore, PortRequest, is_port_ask};
use super::port_walk::{PORT_TRADE_FEED, PortWalkState, TACSIM_CONTENT_FEED};
use super::quests::{
    QUESTS_FEED, QuestMilestoneKind, QuestMilestoneTracker, QuestOverlayAction, QuestOverlayState,
    QuestTab, QuestsSnapshot, guided_step_badge, is_guided_quest,
    parse_frame as parse_quests_frame, parse_room_markers, render_quest_overlay_full,
    render_quest_sheet_lines_full, render_quest_tracker_lines_full,
};
use super::render::{
    BODY_GROUND_FEED, CHART_FEED, ChartQuestContext, Entry, GUTTER_W, PaneRow, PaneRows,
    QuarryQuestContext, RenderCtx, SITE_MAP_FEED, TV_STATUS_FEED,
    chart_transit_bar_from_trade_panel, dim_span_owned, floor_line, legend_line,
    render_backlog_rows, render_channels_rows, render_chart_table_rows_with_quest_context,
    render_cockpit_notices_rows, render_event, render_event_with_quest_context,
    render_quarry_side_rows_with_quest_context, render_rolls_rows, render_sheet_rows,
    render_vitals_rows, render_who_rail, status_line, tab_strip_with_hits, vitals_line, wrap_spans,
    wrap_spans_count,
};
use super::replay::{Document, Live, Picture, REPLAY_DOCUMENT_SHAPE, REPLAY_GRID_SHAPE};
use super::screen::{
    BorderRole, CHART_SCREEN, COCKPIT_SCREEN, FLOOR_COLS, GLOBAL_KEYS, JUMP_KEYS, KeyAction,
    KeyBinding, LocalAction, MARKET_SCREEN, PaneContent, PaneId, PaneSlot, PaneSpec, QUARRY_SCREEN,
    Screen, ScreenId, builtin_screens, validate_screens,
};
use crate::line::LineBuffer;

/// Scrollback ring depth (entries, pre-wrap; matches the web client).
pub const SCROLLBACK_CAP: usize = 5000;
/// Total retained byte budget for [`TuiApp`]'s scrollback ring (4 MiB, HIGH-12).
pub const SCROLLBACK_MAX_BYTES: usize = 4 * 1024 * 1024;
/// Maximum characters echoed back from an unknown `/...` local command (HIGH-12).
const UNKNOWN_LOCAL_CMD_MAX_CHARS: usize = 64;
/// The `resolution.outcome` commits remembered to print a receipt once
/// (matches the web client).
pub const SEEN_COMMITS: usize = 1024;
/// Input history depth (matches the web client).
pub const TUI_HISTORY: usize = 200;
/// Seconds an NPC "thinking" pill lives without an end frame.
pub const THINKING_TTL_S: i64 = 20;
/// Seconds a "composing" pill lives without an `active: false`.
pub const COMPOSING_TTL_S: i64 = 8;
/// Below this many rows the chrome (tab strip, status, gauges, legend) is
/// dropped and the terminal shows scrollback and input only.
pub const MIN_CHROME_ROWS: u16 = 12;
/// Input-line block height (border + one text row). `pub(crate)` since 16b
/// cut AB.1, so the screen test derives the cockpit's whole height from it.
pub(crate) const INPUT_H: u16 = 3;
/// Rows a page key moves.
const PAGE: usize = 10;
/// The most palette rows shown.
const MAX_PALETTE_ROWS: usize = 8;
/// Backlog rows requested per `b`.
const BACKLOG_LIMIT: u32 = 50;
/// Narrative-history rows asked for per page (interface plan I12). The
/// gateway clamps `limit` to 1..=200 and cuts a page at 256 KB; an absent or
/// zero `limit` yields a ONE-line page, so it is always sent explicitly.
const NARRATIVE_PAGE: u32 = 100;
/// Seconds after which a narrative-history page in flight is assumed lost
/// and the request re-arms. It has to *age* rather than latch: the gateway
/// drops a throttled `narrative.backlog` query in silence — no reply, no
/// error — so a plain in-flight flag would wedge history for the whole
/// connection (the `RESYNC_LATCH_S` precedent in `panels.rs`).
const BACKLOG_LATCH_S: i64 = 5;
/// The most open server-initiated asks held at once (interface plan I10) —
/// `mush_core::request::MAX_OPEN_REQUESTS_PER_SUBJECT`. Past it the newest
/// is dropped, as the engine refuses to open one.
const MAX_OPEN_REQUESTS_PER_SUBJECT: usize = 32;
/// **Seconds between two asks for the arena's terrain** (16b cut Q.4).
///
/// `arena.map` is PULLED and never pushed (16b cut Q.3), it is never in the
/// session's resume ring, and a reconnected or newly-seated pilot therefore
/// holds none. The cockpit frame says which match the ground belongs to, so
/// holding a frame of match M with no map of M is exactly the condition that
/// asks — and it asks again on the same terms, so a dropped or throttled
/// answer heals on the next pulse instead of leaving a dark map for the
/// session. Two seconds because a frame arrives at most once every five seconds
/// at the quiet tempo, once a second at alert and twice a second at engaged
/// (`[tacsim.arena.tempo]`), and only when it changed; without the latch a slow
/// link would be asked for the whole ground twice a second while a fight is on.
/// The timer heal (16b cut B.2) asks on the pump's four-second tick under the
/// same latch, so a stationary pilot whose answer was dropped is not waiting
/// for the first thing to move.
pub const MAP_HEAL_LATCH_S: i64 = 2;
/// **Seconds an `arena.replay` document ask stays outstanding** (16b cut
/// I.2). The document is up to 256 KiB (`MAP_MAX_BYTES`), so nothing asks it
/// again while one ask is in flight — `p` included, or a viewer pressing it on
/// a slow link would queue one copy per press. But the bridge drops a
/// throttled query in silence (the `BACKLOG_LATCH_S` precedent), so the
/// outstanding mark has to AGE rather than latch, or a dropped ask would leave
/// the picture on `Waiting for the replay...` until a hello. Ten seconds is
/// `mush-net-web`'s send timeout: an answer that has not landed by then on a
/// healthy link is not coming.
pub const REPLAY_ASK_LATCH_S: i64 = 10;

/// **How long a live picture may go without a keyframe before the timer heal
/// asks `arena.observer` again** (16b cut I.4), seconds — and the least time
/// between two such asks. The world pushes a picture at most once an arena
/// second while the watch holds, but only once a PULSE: every `quiet_ms`
/// (5,000 by default) at `Quiet`, and as seldom as `MAX_TEMPO_FLOOR_MS`
/// (10,000) under a staff floor. Fifteen seconds sits above the longest of
/// those gaps with a pump tick to spare, so a healthy watch at any tempo or
/// floor is never asked for; a quiet that long means a lagging match or a
/// server half that restarted and forgot the watch, and the answer is then the
/// picture again, or `watching: false`, which closes the picture honestly. (A
/// `quiet_ms` configured above fifteen seconds would cost one extra picture per
/// quiet pulse and nothing else.)
pub const LIVE_STALE_S: i64 = 15;

/// Nav or input (D-I-17).
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Mode {
    /// Bare keys act.
    Nav,
    /// The box is a MUSH line; nav keys are Alt+key.
    Input,
}

/// The sticky mode `^P` cycles (D-I-8): what an unprefixed line becomes.
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub enum StickyMode {
    /// Lines go as typed.
    #[default]
    None,
    /// `say <line>`.
    Say,
    /// `pose <line>`.
    Pose,
    /// `@emit <line>`.
    Emit,
    /// `ooc <line>`.
    Ooc,
}

impl StickyMode {
    fn next(self) -> StickyMode {
        match self {
            StickyMode::None => StickyMode::Say,
            StickyMode::Say => StickyMode::Pose,
            StickyMode::Pose => StickyMode::Emit,
            StickyMode::Emit => StickyMode::Ooc,
            StickyMode::Ooc => StickyMode::None,
        }
    }

    fn label(self) -> &'static str {
        match self {
            StickyMode::None => "",
            StickyMode::Say => "say",
            StickyMode::Pose => "pose",
            StickyMode::Emit => "emit",
            StickyMode::Ooc => "ooc",
        }
    }
}

/// What the server told this connection before the TUI opened: the panel
/// manifest from `Hello`, the character from `SessionInfo`, and the last room
/// it was shown.
#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct TuiManifest {
    /// Panel feed ids the server can publish (`Hello.panels`).
    pub panels: Vec<String>,
    /// The attached character's name.
    pub character: Option<String>,
    /// **The last room this connection was shown** (16b cut B.3, `B-66`): a
    /// bare `Room` event or one answering a query (`Reply { Room }`), recorded
    /// by the output pump BEFORE its line/TUI branch, so a walk or a `BOARD`
    /// taken inside the TUI is remembered for the next `@tui` too. A TUI opens
    /// on it ([`TuiApp::set_manifest`]) instead of on `(no room yet)`.
    pub room: Option<RoomView>,
}

/// Maximum total outbound operations (`submit + invokes + responds + queries`)
/// accepted from a single TUI input burst (EXT-P1-5 / SSH-M3).
pub const MAX_TUI_BURST_OPS: usize = 16;
/// What stands between the orders of one palette entry in the input line.
const ORDER_JOINT: &str = " ; ";
/// The verbs in the palette's entries of several orders. The server reads no ` ; ` after
/// any of them.
const SEQUENCE_VERBS: [&str; 11] = [
    "+helm/emcon",
    "+helm/thrust",
    "+tac/beam",
    "+tac/pdc",
    "+tac/railgun",
    "+tac/scan",
    "+tac/torp",
    "EMCON",
    "FIRE",
    "HEADING",
    "SPEED",
];

/// The orders of a line that holds several (B-138): the palette's, edited or recalled. Any other
/// line, such as speech that quotes them, is one line and gives `None`.
fn joined_orders(line: &str) -> Option<impl Iterator<Item = &str>> {
    let (first, _) = line.split_once(ORDER_JOINT)?;
    let verb = first.split_whitespace().next()?;
    SEQUENCE_VERBS
        .iter()
        .any(|v| v.eq_ignore_ascii_case(verb))
        .then(|| {
            line.split(ORDER_JOINT)
                .map(str::trim)
                .filter(|order| !order.is_empty())
        })
}

/// Maximum cumulative UTF-8 bytes of submitted command lines accepted from a
/// single TUI input burst (EXT-P1-5). Matches [`crate::editor::MAX_FEED_OUT_BYTES`]
/// (64 KiB) so normal multi-line pastes and max-length lines succeed while
/// history-recall bursts (`Up`+`Enter`) cannot amplify into megabytes.
pub const MAX_TUI_BURST_SUBMIT_BYTES: usize = crate::editor::MAX_FEED_OUT_BYTES;

/// Maximum decoded keys processed in a single [`TuiApp::feed_input`] call
/// (`P2-CLIENT-3`). Admits a full [`crate::line::MAX_LINE_CHARS`] paste plus
/// framing keys while preventing oversized packet floods from stalling the
/// connection lock.
pub const MAX_TUI_BURST_KEYS: usize = crate::line::MAX_LINE_CHARS + 128;

/// Maximum non-typing / navigation / control keys processed in a single
/// [`TuiApp::feed_input`] call (`P2-CLIENT-3`). Prevents 32 KiB bursts of
/// `Ctrl-N`, `Tab`, `Backspace`, arrows, or nav hotkeys from spinning under
/// the connection mutex.
const MAX_TUI_BURST_CONTROL_KEYS: usize = 256;

/// Maximum mid-burst palette refilter or tab-completion runs allowed before
/// deferring to the single end-of-burst flush (`P2-CLIENT-3`).
const MAX_TUI_BURST_EXPENSIVE_UI_OPS: u8 = 4;

/// Maximum cumulative UTF-8 bytes of unedited history materialized into the
/// edit buffer within a single [`TuiApp::feed_input`] call (`P2-CLIENT-3`).
const MAX_TUI_BURST_HISTORY_MATERIALIZE_BYTES: usize = 128 * 1024;

/// Per-burst work budget shared across a single [`TuiApp::feed_input`] call
/// (`P2-CLIENT-3`): accounts for `/`-prefixed local command submissions,
/// debounces palette refiltering and tab completion, and bounds history
/// materializations.
#[derive(Default)]
struct BurstBudget {
    defer_ui: bool,
    local_ops: usize,
    local_bytes: usize,
    expensive_ui_ops: u8,
    history_materialized_bytes: usize,
    palette_dirty: bool,
    pending_complete: bool,
}

impl BurstBudget {
    fn can_submit(&self, r: &InputResult, len: usize) -> bool {
        r.op_count().saturating_add(self.local_ops) < MAX_TUI_BURST_OPS
            && r.submit_bytes()
                .saturating_add(self.local_bytes)
                .saturating_add(len)
                <= MAX_TUI_BURST_SUBMIT_BYTES
    }

    fn record_local_submit(&mut self, len: usize) {
        self.local_ops = self.local_ops.saturating_add(1);
        self.local_bytes = self.local_bytes.saturating_add(len);
    }

    fn take_expensive_ui_slot(&mut self) -> bool {
        if self.expensive_ui_ops < MAX_TUI_BURST_EXPENSIVE_UI_OPS {
            self.expensive_ui_ops += 1;
            true
        } else {
            false
        }
    }

    fn allow_history_materialize(&mut self, line: &LineBuffer) -> bool {
        if !line.is_history_unedited() {
            return true;
        }
        let next = self
            .history_materialized_bytes
            .saturating_add(line.utf8_bytes());
        if next > MAX_TUI_BURST_HISTORY_MATERIALIZE_BYTES {
            return false;
        }
        self.history_materialized_bytes = next;
        true
    }
}

/// What a decoded input burst asks the transport to do. Every burst that
/// changed visible state also asks for a repaint.
#[derive(Debug, Default, PartialEq, Eq)]
pub struct InputResult {
    /// Repaint the frame.
    pub redraw: bool,
    /// Completed command lines to forward to `hooks.line`, in order. A single
    /// burst can carry more than one (a multi-line paste), so this
    /// accumulates rather than collapsing to the last, capped by
    /// [`MAX_TUI_BURST_OPS`] and [`MAX_TUI_BURST_SUBMIT_BYTES`].
    pub submit: Vec<String>,
    /// Leave the TUI (the detach hotkey or `/notui`).
    pub detach: bool,
    /// Read-only queries the transport should submit via `hooks.query`,
    /// `(name, args)`. Read-only, so they never stamp idle.
    pub queries: Vec<(String, Value)>,
    /// Answers to server-initiated requests the transport should submit via
    /// `hooks.respond`, `(id, choice)` (interface plan I10, D-I-21). Advisory,
    /// never idle stamps.
    pub responds: Vec<(u64, String, RespondChoice)>,
    /// Typed mind requests; mutations are sent only after explicit Enter.
    pub invokes: Vec<(u64, mush_proto::InvokeRequest)>,
}

impl InputResult {
    /// Total outbound operations accumulated in this burst so far.
    #[must_use]
    pub fn op_count(&self) -> usize {
        self.submit.len() + self.invokes.len() + self.responds.len() + self.queries.len()
    }

    /// Cumulative UTF-8 bytes of submitted command lines in this burst so far.
    #[must_use]
    pub fn submit_bytes(&self) -> usize {
        self.submit.iter().map(String::len).sum()
    }

    fn can_push_op(&self) -> bool {
        self.op_count() < MAX_TUI_BURST_OPS
    }

    fn can_push_submit(&self, len: usize) -> bool {
        self.can_push_op() && self.submit_bytes().saturating_add(len) <= MAX_TUI_BURST_SUBMIT_BYTES
    }

    fn push_submit(&mut self, line: String) -> bool {
        if self.can_push_submit(line.len()) {
            self.submit.push(line);
            true
        } else {
            false
        }
    }

    fn extend_submits<I: IntoIterator<Item = String>>(&mut self, iter: I) {
        for line in iter {
            if !self.push_submit(line) {
                break;
            }
        }
    }

    fn push_query(&mut self, query: (String, Value)) -> bool {
        if self.can_push_op() {
            self.queries.push(query);
            true
        } else {
            false
        }
    }

    fn extend_queries<I: IntoIterator<Item = (String, Value)>>(&mut self, iter: I) {
        for query in iter {
            if !self.push_query(query) {
                break;
            }
        }
    }

    fn push_respond(&mut self, resp: (u64, String, RespondChoice)) -> bool {
        if self.can_push_op() {
            self.responds.push(resp);
            true
        } else {
            false
        }
    }

    fn extend_invokes<I: IntoIterator<Item = (u64, mush_proto::InvokeRequest)>>(
        &mut self,
        iter: I,
    ) {
        for invoke in iter {
            if !self.can_push_op() {
                break;
            }
            self.invokes.push(invoke);
        }
    }
}

/// A server-initiated request being shown as an overlay (interface plan I10).
#[derive(Clone, Debug, PartialEq)]
struct TuiRequest {
    epoch: String,
    id: u64,
    kind: RequestKind,
    prompt: RichText,
    options: Vec<RequestOption>,
    /// When the engine stops accepting an answer, Unix MILLISECONDS. It
    /// expires the ask server-side and tells the subject nothing, so this is
    /// the only thing a queue has to keep a dead ask from blocking the live
    /// ones behind it.
    deadline_ms: Option<u64>,
}

/// One command from the `commands.list` keyframe.
#[derive(Clone, Debug, PartialEq, Eq)]
struct CommandEntry {
    name: String,
    usage: String,
    summary: String,
}

/// Direct quest or tactical/replay action when selecting an entry in the Command Palette.
#[derive(Clone, Debug, PartialEq, Eq)]
enum PaletteQuestAction {
    OpenDialog(QuestTab, usize),
    CycleTracked,
    PrefillCommand,
    /// Multi-command tactical sequence submitted directly (e.g. Alpha Strike, Ambush, Evade Break).
    SubmitCommands(Vec<String>),
    /// Client-local replay/observer/UI action (Waves GC–LR).
    Local(PaletteLocalAction),
}

type OfferBarHits = (Rect, Vec<(u16, u16, Option<String>)>);
type TabBarHits = (Rect, Vec<(u16, u16, ScreenId)>);
type ActionBarHits = (Rect, Vec<(u16, u16, u8)>);

#[derive(Clone, Copy, Debug, PartialEq, Eq)]
enum PaletteLocalAction {
    ReplayTogglePlay,
    ReplayRestart,
    ReplayNextHighlight,
    ReplayPrevHighlight,
    ReplayNextWreck,
    ReplayPrevWreck,
    ReplayFocusTopGun,
    ReplayCopyAar,
    CopySpaceLog,
    CopyGroundDebrief,
    DockingBrake,
    DockingToggleDampeners,
    SwitchScreen(u8),
    OpenQuests,
    OpenWorkshop,
    TogglePortDrawer,
    OpenPortLocker,
    OpenPortArbitrage,
    OpenAvatarModal,
    OpenWorldDesk,
    OpenSquadDesk,
}

/// One palette match.
#[derive(Clone, Debug, PartialEq, Eq)]
struct PaletteEntry {
    /// What picking it puts in the box.
    insert: String,
    /// The left column.
    label: String,
    /// The right column.
    detail: String,
    /// Direct quest overlay/tracker action when selecting a live quest entry.
    quest_action: Option<PaletteQuestAction>,
}

#[derive(Clone, Debug, Default)]
struct Palette {
    entries: Vec<PaletteEntry>,
    selected: usize,
}

#[derive(Clone, Debug, Default)]
struct PaneUi {
    /// Rows scrolled from the top (text panes).
    scroll: usize,
    /// The highlighted selectable row's index into the pane's rows.
    selected: usize,
    /// **The `row_key` of the row the player picked** (16b cut Q.4), which is
    /// what the index is re-derived from on every render — see
    /// [`TuiApp::anchored`].
    selected_key: Option<String>,
}

/// A client-local command (`/clear`, `/help`, `/history`, `/notui`) the
/// palette lists.
const LOCAL_COMMANDS: [(&str, &str); 7] = [
    (
        "/quests",
        "quest dialog, active tracker and completed log (F11)",
    ),
    ("/minds", "owned mind cards, rules and source reader (F10)"),
    ("/clear", "empty the scrollback"),
    ("/help", "the key help"),
    ("/history", "load older scene history"),
    ("/mouse", "click and scroll with the mouse, on or off"),
    ("/notui", "return to line mode"),
];

/// Cached per-entry wrapped row counts for the visible scrollback slice
/// (`scrollback[cleared..]`) at one pane width, so [`TuiApp::draw_scrollback`]
/// wraps only the rows inside the viewport rather than all 5,000 entries.
#[derive(Debug)]
struct ScrollbackWrapIndex {
    width: usize,
    cleared: usize,
    counts: VecDeque<usize>,
    total_rows: usize,
}

fn entry_bytes(entry: &Entry) -> usize {
    let gutter = entry.gutter.as_ref().map_or(0, |s| s.content.len());
    let body: usize = entry.body.iter().map(|s| s.content.len()).sum();
    gutter
        .saturating_add(body)
        .saturating_add(
            entry
                .body
                .len()
                .saturating_mul(std::mem::size_of::<Span<'static>>()),
        )
        .saturating_add(std::mem::size_of::<Entry>())
}

fn scrollback_body_width(width: usize) -> (bool, usize) {
    let gutter = width > GUTTER_W + 12;
    let body_w = if gutter { width - GUTTER_W - 1 } else { width };
    (gutter, body_w)
}

fn wrap_entry(entry: &Entry, width: usize) -> Vec<Line<'static>> {
    let (gutter, body_w) = scrollback_body_width(width);
    let wrapped = wrap_spans(&entry.body, body_w);
    let mut out = Vec::with_capacity(wrapped.len());
    for (i, body) in wrapped.into_iter().enumerate() {
        let mut spans: Vec<Span<'static>> = Vec::new();
        if gutter {
            let cell = match (&entry.gutter, i) {
                (Some(g), 0) => {
                    let text: String = g.content.chars().take(GUTTER_W).collect();
                    Span::styled(format!("{text:>GUTTER_W$}"), g.style)
                }
                _ => Span::raw(" ".repeat(GUTTER_W)),
            };
            spans.push(cell);
            spans.push(Span::raw(" "));
        }
        spans.extend(body);
        out.push(Line::from(spans));
    }
    out
}

/// Per-connection ratatui application state.
pub struct TuiApp {
    /// The unit types this connection asked `unit.looks` for (doc 31 cut
    /// UD.3b): each asked once; the looks themselves are process-wide
    /// (`mush_pixel::look::install`).
    looks_asked: BTreeSet<String>,
    caps: ClientCaps,
    theme: AnsiTheme,
    clock: fn() -> i64,
    screens: Vec<Screen>,
    active: ScreenId,
    /// Focused pane index into the active screen's `panes`.
    focus: usize,
    pane_ui: HashMap<(ScreenId, PaneId), PaneUi>,
    mode: Mode,
    line: LineBuffer,
    draft: Option<String>,
    sticky: StickyMode,
    input_mode: InputMode,
    prompt: String,
    parser: KeyParser,
    scrollback: VecDeque<Entry>,
    /// Total estimated bytes retained in `scrollback` (capped at [`SCROLLBACK_MAX_BYTES`]).
    scrollback_bytes: usize,
    /// Incremental wrapped row counts for the current scrollback viewport width.
    scrollback_wrap: Option<ScrollbackWrapIndex>,
    /// Rows scrolled up from the bottom (0 = following the tail).
    scroll_off: usize,
    /// Front entries `/clear` hid. It is a VIEW floor, not a data clear: the
    /// ring is kept so [`TuiApp::backlog_cursor`] can stay where it is. The
    /// old clear re-armed the cursor, and the next page then came back with
    /// every line that had arrived live since — painted a second time,
    /// because an SSH scrollback entry carries no seq to dedup against.
    cleared: usize,
    /// `before_seq` for the next narrative-history page; `None` asks from
    /// the newest (interface plan I12). It only moves toward older entries;
    /// stamped live delivery is deduplicated separately below.
    backlog_cursor: Option<u64>,
    /// Bounded identities of live or recalled narrative already rendered.
    narrative_seen: std::collections::BTreeSet<u64>,
    /// The commits of the `resolution.outcome` receipts already printed, at
    /// most [`SEEN_COMMITS`], oldest first in `commit_order` (the web's
    /// `#seenActionCommits`): a replayed receipt prints once.
    seen_commits: std::collections::HashSet<String>,
    commit_order: VecDeque<String>,
    /// The server may hold older narrative below what has been prepended.
    backlog_more: bool,
    /// A page is in flight, and when it was asked for — an aging latch, not
    /// a flag (see [`BACKLOG_LATCH_S`]).
    backlog_pending: Option<i64>,
    /// Whether the "that is all there is" marker has been prepended already.
    backlog_floored: bool,
    /// Rows the last paint could scroll: the scroll-to-top trigger.
    last_max_scroll: usize,
    who: Vec<WhoEntry>,
    room: Option<RoomView>,
    exit_keys: Vec<(char, String)>,
    panels: PanelStore,
    manifest: TuiManifest,
    mail_unread: usize,
    /// Notices (I11) that arrived while the scene tail was not in view; the
    /// status line shows the count. Cleared when the tail is on screen again.
    notice_unseen: usize,
    commands: Vec<CommandEntry>,
    channel_aliases: Vec<String>,
    palette: Option<Palette>,
    help: bool,
    workshop: MindWorkshop,
    quests_overlay: QuestOverlayState,
    quests_snap: QuestsSnapshot,
    quest_milestones: QuestMilestoneTracker,
    /// **The market desk** (17g cut C3b): the market screen's forms and its
    /// one pending typed request, and the legal-actions panel's typed submit
    /// with its per-offer attempts. Its ids start at `1 << 40`, never in the
    /// workshop's `1 << 62` range.
    market: MarketDesk,
    /// Server-initiated asks still open, OLDEST FIRST (I10). A queue, not a
    /// slot: the engine's `respond` answers the lowest open id and the web
    /// store answers `pending[0]`, so an overlay showing the newest would
    /// measure the player's answer against an ask they cannot see.
    requests: VecDeque<TuiRequest>,
    /// The request id whose free-text answer the input box is capturing (I10).
    answering: Option<(u64, String)>,
    thinking: Vec<(String, i64)>,
    composing: Vec<(String, i64)>,
    /// When the pulled `arena.map` was last asked for, Unix seconds (16b cut
    /// Q.4). An aging latch, not a flag — see [`MAP_HEAL_LATCH_S`].
    map_asked_at: Option<i64>,
    /// The match the last such ask was for (16b cut Q.4). The latch re-arms
    /// on a match CHANGE and on nothing else: an answer that keeps coming back
    /// wrong — the unseated one, or ground of a match that has ended — must
    /// not re-arm it, or the ask would go out once per answer instead of once
    /// per [`MAP_HEAL_LATCH_S`], which is the storm the latch exists to stop.
    map_asked_for: Option<i64>,
    /// The match id the cockpit screen has already been switched to for (16b
    /// cut Q.4). It is set once per match, so a pilot who walks away from the
    /// screen is never dragged back to it by the next pulse.
    cockpit_switched: Option<i64>,
    /// **Whether this viewer holds a seat** (16b cut Q.4; 16b cut B.3 made it
    /// end with the seat): set by a match's first seated frame, cleared by the
    /// cleared one — the gate on the tenth tab, described on
    /// [`Self::screen_available`].
    cockpit_seat: bool,
    /// **The replay open on screen 0** (16b cut I.2), if any: opened by a
    /// `grid` keyframe on `arena.replay` (what `SIM REPLAY` pushes) while no
    /// seat is held, closed by `x`, by an `available: false` answer and by a
    /// seated frame. While it is open the cockpit screen exists without a seat
    /// ([`Self::screen_available`]) and draws its second layout.
    picture: Option<Picture>,
    /// **The matches whose picture this viewer closed** (16b cut I.2): `x`, an
    /// `available: false` answer and a seated frame mark the match here, and
    /// any grid of it clears the mark. It is kept for parity with the web's
    /// store and GATES NOTHING over SSH: the web keys the mark on the envelope
    /// seq so a grid replayed out of the resume ring does not re-open a closed
    /// picture, but the resume ring replays to web sockets only and an SSH sink
    /// carries no seq, so every grid this app is handed is a fresh push, which
    /// re-opens its match whatever the mark says. A late document or map of a
    /// closed match is dropped because no picture is open
    /// ([`Self::follow_the_replay`]), not because of this mark.
    dismissed: BTreeSet<i64>,
    /// **When the outstanding `arena.replay` ask went out** (16b cut I.2), or
    /// `None` when none is: set when the document is asked for, cleared by any
    /// answer on the feed (the document or `available: false`), by a close and
    /// by a re-hydrate, and presumed lost after [`REPLAY_ASK_LATCH_S`]
    /// ([`Self::replay_ask_outstanding`]). The document is up to 256 KiB
    /// (`MAP_MAX_BYTES`) and is NEVER asked on a timer: once when the picture
    /// opens, again on a hello's re-hydrate and on `p`, and NOTHING — `p`
    /// included — asks while an ask is outstanding.
    replay_asked_at: Option<i64>,
    /// The match the cockpit screen has already been switched to for a
    /// PICTURE (16b cut I.2) — [`Self::cockpit_switched`]'s once-per-match rule,
    /// applied to the replay's match id. A close clears it, so a later `SIM
    /// REPLAY` of the same match opens the screen again.
    picture_switched: Option<i64>,
    /// **When the last live picture arrived** (16b cut I.4), world seconds —
    /// what [`Self::heal_queries`] measures [`LIVE_STALE_S`] from.
    live_seen_at: Option<i64>,
    /// When the timer heal last asked `arena.observer` (16b cut I.4).
    live_asked_at: Option<i64>,
    /// **The pixel cockpit view** (spike, 2026-10-21): the kitty graphics
    /// probe, the camera on its leash, the frame clock's counters.
    pixel: PixelView,
    /// **`p` on screen 0** (doc 21 cut G.12b): the pilot asked for the text
    /// cockpit over the picture. Kept for the session.
    cockpit_text: bool,
    /// The chat line was opened by `F1` … `F6` (G.12b): Esc drops the order
    /// rather than keeping it as a draft.
    order_prefill: bool,
    /// A key showed or hid screen 0's picture (G.12b): `feed_input`'s burst
    /// repaints.
    pixel_moved: bool,
    /// **The cockpit's sounds** (doc 21 cut G.10): BEL, or w11term's OSC 440
    /// once its `XTVERSION` names it.
    sounds: super::sound::Sounds,
    /// **Station & Ship Walk + Port Services Drawers** (Track 4 Phase 4B):
    /// spatial avatar state, BFS doorway sync, `port.trade` 1-click buy, and
    /// Bridge Helm flight visor handoff.
    port_walk: PortWalkState,
    /// The sections of the port feeds that the open windows show (doc 53 unit CL.20c).
    pub(super) port_feeds: PortFeedStore,
    /// Wave 194: Last observed action-bar stance & triggered slot for focus/pulse feedback.
    last_action_bar_context: Option<super::action_bar::ActionBarContext>,
    last_action_bar_slot: Option<(u8, Instant)>,
    last_stance_notice: Option<String>,
    /// Active `^G` pixel picture temporarily suspended while a modal overlay
    /// (Quests, Palette, Help, Workshop, Market, Requests, etc.) is on screen,
    /// restored seamlessly once the modal closes.
    pixel_suspended_kind: Option<PictureKind>,
    /// Wave A: suppress non-urgent `Sys` scrollback echoes while a read-only
    /// background UI hydration query is in flight.
    silent_ui_query_until: Option<Instant>,
    /// PR #1347: up to 3 live chat offer chips extracted from NPC speech / Sys.
    chat_offers: Vec<ChatOfferAction>,
    /// Actor `#id -> full name` cache used to label short chat offer chips.
    known_offer_actors: HashMap<String, String>,
    /// Opt-in SGR 1006 mouse tracking state toggled by `/mouse` (default false, B-145).
    mouse_enabled: bool,
    /// Pending OSC 52 clipboard / opt-in terminal escape sequences drained on the next paint.
    osc52_bytes: Vec<u8>,
    /// Waves AA–LR: 24-entry space combat engagement log ring.
    space_log: super::space_tactics::SpaceEngagementLog,
    /// Wave N: Server-synced 3D Character Avatar Customizer modal + room avatar tint cache.
    avatar_modal: super::avatar_modal::AvatarModalState,
    /// Waves O, R, T, W: Tabbed World Affairs Desk modal.
    world_desk: super::world_desk::WorldDeskState,
    /// Waves P, Q, S, U, V: Tabbed Squad & Operations Desk modal.
    squad_desk: super::squad_desk::SquadDeskState,
    /// Click hit-test caches refreshed on each paint for SGR mouse interactions.
    last_action_bar_hits: Option<ActionBarHits>,
    last_offer_bar_hits: Option<OfferBarHits>,
    last_tab_hits: Option<TabBarHits>,
    /// Instrumentation counter for palette refilter regression tests.
    #[cfg(test)]
    palette_refilters: usize,
    /// Instrumentation counter for tab-completion regression tests.
    #[cfg(test)]
    complete_runs: usize,
}

fn system_clock() -> i64 {
    SystemTime::now()
        .duration_since(UNIX_EPOCH)
        .map_or(0, |d| i64::try_from(d.as_secs()).unwrap_or(0))
}

#[cfg(test)]
mod m6_workshop_tests {
    use super::*;
    use mush_proto::{
        ClientKind, ColorDepth, InvokeRequest, InvokeResult, MindEdit, MindEditBase, MindRequest,
        MindResponse,
    };
    use serde_json::json;

    fn new_app() -> TuiApp {
        TuiApp::new(ClientCaps {
            kind: ClientKind::Ssh,
            color: ColorDepth::Ansi16,
            width: 120,
            height: 34,
            utf8: true,
            structured: false,
        })
    }
    fn key(app: &mut TuiApp, key: Key) -> InputResult {
        let mut r = InputResult::default();
        app.handle_key(key, &mut r);
        r
    }
    fn open(app: &mut TuiApp) {
        let r = key(app, Key::F(10));
        assert!(r.submit.is_empty());
        let (id, _) = r.invokes.into_iter().next().unwrap();
        app.apply_event(&OutputEvent::InvokeResult {
            id,
            result: InvokeResult::Mind(MindResponse::Library {
                names: vec!["Owned example".into()],
            }),
        });
        let r = key(app, Key::Enter);
        let (id, _) = r.invokes.into_iter().next().unwrap();
        let draft=serde_json::from_value(json!({
            "source":"fn think(v,c,m) { /* PRIVATE_SOURCE */ m }",
            "schema":{"sections":[{"id":"helm","label":"Helm","station":"helm","fields":[{"id":"enabled","label":"Enabled","widget":{"kind":"toggle","default":true,"help":""}}]}]},
            "presets":{},"profiles":{"Default":{"enabled":true}},"rules":{},"declared_class":"I","mind_abi":"tacsim.mind.v1"
        })).unwrap();
        app.apply_event(&OutputEvent::InvokeResult {
            id,
            result: InvokeResult::Mind(MindResponse::Read {
                name: "Owned example".into(),
                revision: None,
                base: MindEditBase {
                    edit: 1,
                    revision: None,
                },
                draft: Box::new(draft),
                rules_text: Default::default(),
                rules_source: Default::default(),
                diagnostics: vec![],
            }),
        });
    }

    #[test]
    fn m6_f10_edit_and_response_pump_use_typed_requests_only() {
        let mut app = new_app();
        open(&mut app);
        assert!(
            app.scrollback.is_empty(),
            "private read must never render to narrative"
        );
        assert!(key(&mut app, Key::Enter).invokes.is_empty());
        assert!(key(&mut app, Key::Down).invokes.is_empty());
        let r = key(&mut app, Key::Enter);
        assert!(r.submit.is_empty());
        let (id, InvokeRequest::Mind(request)) = r.invokes.into_iter().next().unwrap() else {
            panic!("expected workshop Mind request");
        };
        assert!(
            matches!(request,MindRequest::Edit {base:MindEditBase {edit:1,..},edit:MindEdit::Set {value,..},..} if value=="false")
        );
        let queries = app.apply_event(&OutputEvent::InvokeResult {
            id,
            result: InvokeResult::Mind(MindResponse::Edited {
                name: "Owned example".into(),
                base: MindEditBase {
                    edit: 2,
                    revision: None,
                },
            }),
        });
        assert!(queries.is_empty());
        assert!(matches!(
            app.take_invokes().as_slice(),
            [(
                _,
                InvokeRequest::Mind(MindRequest::Read { revision: None, .. })
            )]
        ));
    }

    #[test]
    fn m6_local_minds_never_reaches_game_line_and_source_reader_keeps_enter_local() {
        let mut app = new_app();
        let r = app.feed_input(b"/minds\r");
        assert!(r.submit.is_empty());
        assert_eq!(r.invokes.len(), 1);
        let mut app = new_app();
        open(&mut app);
        key(&mut app, Key::Tab);
        key(&mut app, Key::Tab); // Card -> Rules -> Source
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(frame.contains("PRIVATE_SOURCE"));
        let r = app.feed_input(b"zzzz\r");
        assert!(r.submit.is_empty());
        assert!(r.invokes.is_empty());
        key(&mut app, Key::F(10));
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(!frame.contains("PRIVATE_SOURCE"));
    }

    #[test]
    fn m6_flight_profile_prefill_needs_a_second_enter_and_current_seat() {
        let mut app = new_app();
        open(&mut app);
        app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(), kind: PanelFrameKind::Keyframe,
            data: json!({"unit":42,"mind":{"name":"Pilot","class":"II","profiles":["Line","Careful"],"active":0}}),
        });
        for _ in 0..3 {
            key(&mut app, Key::Tab);
        } // Card -> Rules -> Source -> Flight
        key(&mut app, Key::Right);
        let prepared = key(&mut app, Key::Enter);
        assert!(prepared.submit.is_empty() && prepared.invokes.is_empty());
        assert_eq!(app.line.text(), "MIND PROFILE Careful");
        assert_eq!(
            key(&mut app, Key::Enter).submit,
            vec!["MIND PROFILE Careful"]
        );
        key(&mut app, Key::F(10));
        app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: json!({"seated":false}),
        });
        let refused = key(&mut app, Key::Enter);
        assert!(refused.submit.is_empty() && refused.invokes.is_empty());
        assert!(
            app.workshop.open,
            "a cleared seat cannot prefill an old profile"
        );
    }

    #[test]
    fn m6_flight_waits_for_new_character_frame_even_if_old_panel_is_cached() {
        let mut app = new_app();
        app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: json!({"unit":42,"mind":{"name":"OLD_ACTOR_MIND","profiles":["OldProfile"]}}),
        });
        assert!(app.workshop.flight_current);
        let mut manifest = app.manifest.clone();
        manifest.character = Some("Another character".into());
        app.set_manifest(manifest);
        assert!(!app.workshop.flight_current);
        key(&mut app, Key::F(10));
        for _ in 0..4 {
            key(&mut app, Key::Tab);
        }
        assert!(!super::super::frame_text(&mut app, 120, 34).contains("OLD_ACTOR_MIND"));
        let result = key(&mut app, Key::Enter);
        assert!(result.submit.is_empty() && result.invokes.is_empty());
        assert_ne!(app.line.text(), "MIND PROFILE OldProfile");
    }

    #[test]
    fn m6_trace_feed_is_private_to_workshop_and_not_retained_in_panels() {
        let mut app = new_app();
        open(&mut app);
        app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: json!({"unit":42,"mind":{"profiles":["Line"]}}),
        });
        assert!(key(&mut app, Key::Char('f')).invokes.is_empty());
        let request = key(&mut app, Key::Enter);
        assert!(request.submit.is_empty());
        let (id, InvokeRequest::Mind(request)) = request.invokes.into_iter().next().unwrap() else {
            panic!("expected workshop Mind request");
        };
        assert!(matches!(
            request,
            MindRequest::Trace {
                unit: 42,
                follow: true,
                ..
            }
        ));
        let trace = json!({"available":true,"unit":42,"traces":[{"think_seq":9,"t_ms":1000,
            "diagnostics":{"ops":12,"fees":3},"outcome":{"state":"applied"},"author":["PUBLIC_TRACE"]}]});
        app.apply_event(&OutputEvent::InvokeResult {
            id,
            result: InvokeResult::Mind(MindResponse::Trace {
                data: trace.clone(),
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: "arena.mind".into(),
            kind: PanelFrameKind::Keyframe,
            data: trace,
        });
        assert!(app.panels.get("arena.mind").is_none());
        assert!(app.scrollback.is_empty());
        assert!(super::super::frame_text(&mut app, 120, 34).contains("PUBLIC_TRACE"));
        app.apply_event(&OutputEvent::Panel {
            feed: "arena.mind".into(),
            kind: PanelFrameKind::Keyframe,
            data: json!({"available":false}),
        });
        assert!(!super::super::frame_text(&mut app, 120, 34).contains("PUBLIC_TRACE"));
    }

    #[test]
    fn m6_workshop_returns_same_cockpit_frame_and_contact_budget() {
        let mut app = new_app();
        let cockpit: Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json"
        ))
        .unwrap();
        app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: cockpit,
        });
        for width in [120, 160] {
            let before = super::super::frame_text(&mut app, width, 34);
            key(&mut app, Key::F(10));
            key(&mut app, Key::F(10));
            let after = super::super::frame_text(&mut app, width, 34);
            assert_eq!(
                after, before,
                "opening the overlay must not consume contact rows or alter screen selection"
            );
        }
    }
}

/// The pulled feed of published unit designs' looks (doc 31 cut UD.3b,
/// `tacsim::design::LOOKS_FEED`).
pub const UNIT_LOOKS_FEED: &str = "unit.looks";

/// Install a `unit.looks` keyframe's looks into the process's look table, so
/// every picture this gateway draws finds them (`mush_pixel::look::install`).
fn install_looks(data: &Value) {
    for (unit, look) in data
        .get("looks")
        .and_then(Value::as_object)
        .into_iter()
        .flatten()
    {
        if let Err(error) = mush_pixel::look::install(unit, &look.to_string()) {
            tracing::warn!(%unit, %error, "a published design's look did not install");
        }
    }
}

impl TuiApp {
    /// A fresh app sized for `caps`, with the built-in screens.
    ///
    /// # Panics
    ///
    /// Never for the built-ins: their table passes [`validate_screens`], and
    /// a test pins it.
    #[must_use]
    /// The `unit.looks` asks a frame needs (doc 31 cut UD.3b): the types it
    /// names with no look, not asked before, at most eight an ask.
    fn ask_looks(&mut self, data: &Value) -> Vec<(String, Value)> {
        let mut types = Vec::new();
        mush_pixel::model::unit_types_in(data, &mut types);
        let fresh: Vec<String> = mush_pixel::model::wanted_looks(types)
            .into_iter()
            .filter(|t| !self.looks_asked.contains(*t))
            .map(str::to_string)
            .collect();
        let mut asks = Vec::new();
        for batch in fresh.chunks(8) {
            self.looks_asked.extend(batch.iter().cloned());
            asks.push((
                UNIT_LOOKS_FEED.to_string(),
                serde_json::json!({ "types": batch }),
            ));
        }
        asks
    }

    pub fn new(caps: ClientCaps) -> TuiApp {
        TuiApp::with_screens(caps, builtin_screens()).expect("built-in screens are valid")
    }

    /// An app with a custom screen table (a ruleset registration).
    ///
    /// # Errors
    ///
    /// The first violation [`validate_screens`] finds.
    pub fn with_screens(caps: ClientCaps, screens: Vec<Screen>) -> Result<TuiApp, String> {
        validate_screens(&screens)?;
        let active = screens.first().map_or(ScreenId(1), |s| s.id);
        Ok(TuiApp {
            looks_asked: BTreeSet::new(),
            caps,
            theme: AnsiTheme::default(),
            clock: system_clock,
            screens,
            active,
            focus: 0,
            pane_ui: HashMap::new(),
            mode: Mode::Nav,
            line: LineBuffer::new(TUI_HISTORY),
            draft: None,
            sticky: StickyMode::None,
            input_mode: InputMode::Normal,
            prompt: String::new(),
            parser: KeyParser::new(),
            scrollback: VecDeque::new(),
            scrollback_bytes: 0,
            scrollback_wrap: None,
            scroll_off: 0,
            cleared: 0,
            backlog_cursor: None,
            narrative_seen: std::collections::BTreeSet::new(),
            seen_commits: std::collections::HashSet::new(),
            commit_order: VecDeque::new(),
            backlog_more: true,
            backlog_pending: None,
            backlog_floored: false,
            last_max_scroll: 0,
            who: Vec::new(),
            room: None,
            exit_keys: Vec::new(),
            panels: PanelStore::new(),
            manifest: TuiManifest::default(),
            mail_unread: 0,
            notice_unseen: 0,
            commands: Vec::new(),
            channel_aliases: Vec::new(),
            palette: None,
            help: false,
            workshop: MindWorkshop::default(),
            quests_overlay: QuestOverlayState::default(),
            quests_snap: QuestsSnapshot::default(),
            quest_milestones: QuestMilestoneTracker::default(),
            market: MarketDesk::new(),
            requests: VecDeque::new(),
            answering: None,
            thinking: Vec::new(),
            composing: Vec::new(),
            map_asked_at: None,
            map_asked_for: None,
            cockpit_switched: None,
            cockpit_seat: false,
            picture: None,
            dismissed: BTreeSet::new(),
            replay_asked_at: None,
            picture_switched: None,
            live_seen_at: None,
            live_asked_at: None,
            pixel: PixelView::new(),
            cockpit_text: false,
            order_prefill: false,
            pixel_moved: false,
            sounds: super::sound::Sounds::new(),
            port_walk: PortWalkState::new(),
            port_feeds: PortFeedStore::default(),
            last_action_bar_context: None,
            last_action_bar_slot: None,
            last_stance_notice: None,
            pixel_suspended_kind: None,
            silent_ui_query_until: None,
            chat_offers: Vec::new(),
            known_offer_actors: HashMap::new(),
            mouse_enabled: false,
            osc52_bytes: Vec::new(),
            space_log: super::space_tactics::SpaceEngagementLog::default(),
            avatar_modal: super::avatar_modal::AvatarModalState::default(),
            world_desk: super::world_desk::WorldDeskState::default(),
            squad_desk: super::squad_desk::SquadDeskState::default(),
            last_action_bar_hits: None,
            last_offer_bar_hits: None,
            last_tab_hits: None,
            #[cfg(test)]
            palette_refilters: 0,
            #[cfg(test)]
            complete_runs: 0,
        })
    }

    /// Use a fixed clock (tests, golden frames).
    pub fn set_clock(&mut self, clock: fn() -> i64) {
        self.clock = clock;
    }

    /// Record what the server announced before the TUI opened.
    ///
    /// **16b cut B.3** (`B-66`): the manifest's last room seeds the app's room
    /// AND its exit keys — through the same [`exit_keys`] the `Room` arm of
    /// [`Self::apply_event`] uses — when the app holds no room yet, so `@tui`
    /// opens on the status line of the room the player is standing in and the
    /// scene screen's one-letter exits work before anything else arrives. A
    /// room the app already holds is newer than the manifest's and is kept.
    pub fn set_manifest(&mut self, manifest: TuiManifest) {
        if self.manifest.character != manifest.character {
            self.workshop.reset();
            self.market.reset();
            self.avatar_modal.reset();
            self.port_walk.observe_avatar_tints(None, HashMap::new());
            self.port_feeds.clear();
            self.chat_offers.clear();
            self.known_offer_actors.clear();
        }
        if self.room.is_none()
            && let Some(view) = manifest.room.as_ref()
        {
            self.room = Some(view.clone());
            self.exit_keys = exit_keys(&view.exits);
            self.port_walk
                .observe_room(view, manifest.character.as_deref());
        }
        self.manifest = manifest;
        self.leave_a_screen_this_server_does_not_have();
    }

    /// **Whether a screen exists for THIS viewer** (16b cut Q.4).
    ///
    /// A screen with no [`Screen::gate`] always does. A gated one needs two
    /// things: the server publishes the feed — an EMPTY manifest is a hello
    /// that has not landed, and over SSH one never does, so it counts as
    /// published — and, for the cockpit, the one gate there is, a frame has
    /// said this viewer is SEATED.
    ///
    /// The second half is the observer rule on the tab strip (doc 16 §1). Both
    /// the push and the query answer `seated: false` to anyone who is not in a
    /// cockpit, so a bystander in `@tui` on an arena server has no cockpit tab
    /// at all, rather than one that would tell them a match is being fought.
    /// The flag ([`Self::cockpit_seat`]) is held from a match's first seated
    /// frame to the cleared one (16c Q21, 16b cut B.3): the tab goes with the
    /// seat, and a pilot standing on it is moved to the first screen — the web
    /// client's tab keeps the same hours.
    ///
    /// **16b cut I.2**: an open replay is the cockpit screen's other reason to
    /// exist — `(manifest empty or carries arena.cockpit) AND (a seat OR a
    /// picture)`. The picture is opened only by the grid `SIM REPLAY` pushes to
    /// the one viewer who typed it, so a bystander still has no tab.
    fn screen_available(&self, screen: &Screen) -> bool {
        match screen.gate {
            None => true,
            Some(feed) => {
                (self.manifest.panels.is_empty() || manifest_has(&self.manifest, feed))
                    && (feed != COCKPIT_FEED || self.cockpit_seat || self.picture.is_some())
            }
        }
    }

    /// **Whether screen 0 draws the picture** (16b cut I.2): the cockpit
    /// screen is showing and a replay is open. A seated frame closes the
    /// picture, so a picture is never drawn over a seat.
    fn picture_layout(&self) -> bool {
        self.active == COCKPIT_SCREEN && self.picture.is_some()
    }

    /// **The active screen's binding table** (16b cut I.2): the second table
    /// ([`Screen::alt_keys`]) while the picture is the layout, the screen's own
    /// otherwise — drawn in the legend and the help, and the one dispatched.
    ///
    /// **16b cut I.4**: on a LIVE picture the table is the picture's own
    /// without `,` `.` and `x` — nothing steps a live picture and only the
    /// server closes it (a local close would be undone by the next keyframe a
    /// second later) — so the legend and the help draw `u` and `p` alone and
    /// the three keys are unbound, which does nothing.
    fn keys(&self) -> Vec<KeyBinding> {
        let screen = self.screen();
        match screen.alt_keys.as_deref() {
            Some(alt) if self.picture_layout() => {
                let live = self.picture.is_some_and(|p| p.live);
                alt.iter()
                    .copied()
                    .filter(|b| !(live && matches!(b.key, ',' | '.' | 'x')))
                    .collect()
            }
            // Doc 21 cut G.12b: while screen 0 could draw the picture, its `p`
            // is the picture's toggle (the text cockpit and back) — pull
            // otherwise, as 16b cut B.2 bound it.
            _ if screen.id == COCKPIT_SCREEN && self.cockpit_picture_possible() => screen
                .keys
                .iter()
                .map(|b| match b.key {
                    'p' => KeyBinding {
                        key: 'p',
                        label: "picture",
                        action: KeyAction::Local(LocalAction::CockpitPicture),
                    },
                    _ => *b,
                })
                .collect(),
            _ => screen.keys.clone(),
        }
    }

    /// **Whether screen 0 could draw the cockpit picture** (doc 21 §7.3, cut
    /// G.12b): the cockpit screen is showing and is not the replay's layout,
    /// the terminal is at the floor (below it no screen is drawn), a seated
    /// frame is held, and the terminal shows pictures (the probe, or
    /// `@pixel/encoder`).
    fn cockpit_picture_possible(&self) -> bool {
        self.active == COCKPIT_SCREEN
            && !self.picture_layout()
            && self.caps.width >= FLOOR_COLS
            && self.cockpit_seat
            && self
                .panels
                .get(COCKPIT_FEED)
                .is_some_and(|c| c.get("seated").and_then(Value::as_bool) != Some(false))
            && self.pixel.can_draw()
    }

    /// Whether a full-screen or centered modal overlay currently owns focus and
    /// must not be obscured by an active Kitty/Sixel pixel graphic.
    #[must_use]
    pub fn has_modal_overlay(&self) -> bool {
        self.help
            || self.palette.is_some()
            || self.workshop.open
            || self.market.form_open()
            || self.quests_overlay.open
            || self.avatar_modal.open
            || self.world_desk.open
            || self.squad_desk.open
            || self.answering.is_some()
            || !self.requests.is_empty()
            || self.input_mode != InputMode::Normal
    }

    /// **Whether screen 0 draws the picture now** (G.12b): it could, the
    /// pilot has not asked for the text cockpit (`p`), and nothing the
    /// picture would hide owns the keys — the help, the palette, the mind
    /// workshop, quests, an ask or a hidden-echo prompt. Each of those shows
    /// over the text cockpit, and the picture comes back when it closes.
    fn cockpit_picture_wanted(&self) -> bool {
        self.cockpit_picture_possible() && !self.cockpit_text && !self.has_modal_overlay()
    }

    /// Whether `kind` belongs to the currently active screen.
    fn pixel_home_for(&self, kind: PictureKind) -> bool {
        match kind {
            PictureKind::Chart => {
                self.active == CHART_SCREEN
                    || (self.active == ScreenId(1) && self.port_walk.seated_at_helm())
            }
            PictureKind::Holotank | PictureKind::SpaceCockpit | PictureKind::Docking => {
                self.active == CHART_SCREEN
                    || self.active == COCKPIT_SCREEN
                    || (self.active == ScreenId(1) && self.port_walk.seated_at_helm())
            }
            PictureKind::StationWalk => self.active == ScreenId(1),
            PictureKind::Doll => self.active == super::screen::DAMAGE_SCREEN,
            PictureKind::Replay => self.picture_layout(),
            PictureKind::Cockpit => self.active == COCKPIT_SCREEN,
        }
    }

    /// Whether the open `^G` picture's own screen is showing: the chart's on
    /// the chart screen, the doll's on the damage screen, the replay's on
    /// screen 0's replay layout (G.12b closes one whose screen went away).
    fn pixel_home(&self) -> bool {
        self.pixel_home_for(self.pixel.kind())
    }

    /// **Put screen 0's picture where the state says** (doc 21 cut G.12b):
    /// shown while `Self::cockpit_picture_wanted`, hidden otherwise (a
    /// hide frees the image and stops the helm; the view keeps the rest), and
    /// a `^G` picture closed once its own screen is no longer showing or
    /// suspended while a modal overlay is open and restored once it closes.
    /// Runs after every key and before every paint. Whether the picture came or
    /// went.
    pub fn pixel_sync(&mut self) -> bool {
        let now = Instant::now();
        // Ages a probe the terminal never answered, so a silent one settles.
        let _ = self.pixel.encoder(now);
        let was = self.pixel.is_active();
        if was && !self.pixel_home() {
            self.pixel.hide();
            self.pixel_suspended_kind = None;
        }
        // Suspend any active picture while a modal overlay (Quests, Palette,
        // Help, Workshop, Market, Requests) is showing so the modal is never
        // hidden behind a retained Kitty placement. It comes back with its text
        // where the reader had it: only an opened picture starts at the newest.
        if self.pixel.is_active() && self.has_modal_overlay() {
            self.pixel_suspended_kind = Some(self.pixel.kind());
            self.pixel.hide();
        } else if !self.pixel.is_active()
            && !self.has_modal_overlay()
            && let Some(suspended) = self.pixel_suspended_kind.take()
            && self.pixel_home_for(suspended)
            && self.pixel.can_draw()
        {
            self.pixel.toggle_for(suspended, now);
        }
        let showing = self.pixel.is_active();
        let want = self.cockpit_picture_wanted();
        if want && !showing {
            self.toggle_picture(PictureKind::Cockpit, now);
        } else if !want && showing && self.pixel.kind() == PictureKind::Cockpit {
            self.pixel.hide();
        }
        if self.pixel.is_active()
            && self.pixel.kind() == PictureKind::Cockpit
            && let Some(cockpit) = self.panels.get(COCKPIT_FEED)
        {
            self.pixel.observe(cockpit, now);
        }
        if self.pixel.is_active()
            && matches!(
                self.pixel.kind(),
                PictureKind::SpaceCockpit | PictureKind::Holotank | PictureKind::Docking
            )
        {
            let space = self
                .panels
                .get(mush_pixel::space_cockpit::SPACE_COCKPIT_FEED);
            let holo = self.panels.get(mush_pixel::holotank::SPACE_HOLOTANK_FEED);
            self.pixel.observe_space(space, holo);
        }
        was != self.pixel.is_active()
    }

    /// The replay open on screen 0, if any (16b cut I.2).
    #[must_use]
    pub fn picture(&self) -> Option<Picture> {
        self.picture
    }

    /// Whether this viewer closed the picture of `match_id` and no grid of it
    /// has arrived since (16b cut I.2) — bookkeeping for parity with the web;
    /// over SSH it gates nothing (see the `dismissed` field).
    #[must_use]
    pub fn dismissed(&self, match_id: i64) -> bool {
        self.dismissed.contains(&match_id)
    }

    /// **Whether an `arena.replay` document ask is still outstanding at
    /// `now`** (16b cut I.2): one went out less than [`REPLAY_ASK_LATCH_S`]
    /// ago and nothing has answered it. Past the latch it is presumed dropped
    /// (a throttled query gets no reply), so `p` may ask again.
    fn replay_ask_outstanding(&self, now: i64) -> bool {
        self.replay_asked_at
            .is_some_and(|at| (0..REPLAY_ASK_LATCH_S).contains(&now.saturating_sub(at)))
    }

    /// The held replay document of `match_id`, if the store holds that one.
    fn replay_document(&self, match_id: i64) -> Option<Document<'_>> {
        self.panels
            .get(REPLAY_FEED)
            .and_then(Document::of)
            .filter(|doc| doc.match_id() == match_id)
    }

    /// The screens this server has, in table order.
    fn available_screens(&self) -> impl Iterator<Item = &Screen> {
        self.screens.iter().filter(|s| self.screen_available(s))
    }

    /// A hello that takes a gated screen away — or, since 16b cut B.3, the
    /// cleared frame that takes the cockpit's seat — leaves the player standing
    /// on a tab that is no longer drawn: put them back on the first screen,
    /// which is never gated.
    fn leave_a_screen_this_server_does_not_have(&mut self) {
        let gone = self
            .screens
            .iter()
            .find(|s| s.id == self.active)
            .is_some_and(|s| !self.screen_available(s));
        if gone && let Some(first) = self.screens.first().map(|s| s.id) {
            self.set_active(first);
            self.focus = 0;
        }
    }

    /// Update capabilities (color depth / geometry) on resize.
    pub fn set_caps(&mut self, mut caps: ClientCaps) {
        caps.width = caps.width.min(crate::caps::MAX_WIDTH);
        caps.height = caps.height.min(crate::caps::MAX_HEIGHT);
        if (caps.width < FLOOR_COLS || caps.height < MIN_CHROME_ROWS)
            && self.port_walk.drawer_open()
        {
            self.port_walk.close_drawer();
        }
        self.caps = caps;
    }

    /// The current capabilities, for the backend geometry sync.
    #[must_use]
    pub fn caps(&self) -> ClientCaps {
        self.caps
    }

    /// The mode.
    #[must_use]
    pub fn mode(&self) -> Mode {
        self.mode
    }

    /// The sticky mode.
    #[must_use]
    pub fn sticky(&self) -> StickyMode {
        self.sticky
    }

    /// The active screen's digit.
    #[must_use]
    pub fn active_screen(&self) -> ScreenId {
        self.active
    }

    /// The focused pane's id on the active screen.
    #[must_use]
    pub fn focused_pane(&self) -> Option<PaneId> {
        self.screen().panes.get(self.focus).map(|p| p.id)
    }

    /// The input line as typed.
    #[must_use]
    pub fn input_text(&self) -> String {
        self.line.text()
    }

    /// The cursor within the input line.
    #[must_use]
    pub fn input_cursor(&self) -> usize {
        self.line.cursor()
    }

    /// The draft kept by `Esc`, if any.
    #[must_use]
    pub fn draft(&self) -> Option<&str> {
        self.draft.as_deref()
    }

    /// Whether the palette overlay is open.
    #[must_use]
    pub fn palette_open(&self) -> bool {
        self.palette.is_some()
    }

    /// The palette's entries as `insert` strings, highlighted first.
    #[must_use]
    pub fn palette_entries(&self) -> Vec<String> {
        self.palette
            .as_ref()
            .map(|p| p.entries.iter().map(|e| e.insert.clone()).collect())
            .unwrap_or_default()
    }

    /// Whether the help overlay is open.
    #[must_use]
    pub fn help_open(&self) -> bool {
        self.help
    }

    /// Entries held in the scrollback ring, oldest first — including any a
    /// `/clear` floor is hiding (it hides a prefix, it does not drop it).
    #[must_use]
    pub fn scrollback_len(&self) -> usize {
        self.scrollback.len()
    }

    /// Rows scrolled up from the scrollback's tail.
    #[must_use]
    pub fn scroll_off(&self) -> usize {
        self.scroll_off
    }

    /// The one-letter exit keys in force (scene screen).
    #[must_use]
    pub fn exit_keys(&self) -> &[(char, String)] {
        &self.exit_keys
    }

    /// The panel store.
    #[must_use]
    pub fn panels(&self) -> &PanelStore {
        &self.panels
    }

    /// The prompt text the server last set.
    #[must_use]
    pub fn prompt(&self) -> &str {
        &self.prompt
    }

    /// The app's clock, Unix seconds (a fixed one in tests and goldens).
    /// `pub(super)` so [`super::TuiSession::heal_queries`] asks on the same
    /// clock the frame path's latch was armed on.
    pub(super) fn now(&self) -> i64 {
        (self.clock)()
    }

    fn screen(&self) -> &Screen {
        self.screens
            .iter()
            .find(|s| s.id == self.active)
            .or_else(|| self.screens.first())
            .expect("at least one screen")
    }

    /// Whether the channel screen is the one in front of the reader: a live
    /// channel line delivered then is read, not unread.
    fn looking_at_channels(&self) -> bool {
        self.screen().name == "chan"
    }

    /// Put screen `id` in front. Leaving the channel screen marks every
    /// channel read (the client-side unread model, `PanelStore::unread_of`):
    /// the reader has looked at it.
    fn set_active(&mut self, id: ScreenId) {
        if id != self.active && self.looking_at_channels() {
            self.panels.mark_channels_read();
        }
        // `SSH-C-04`: the Port Drawer is drawn exclusively on Screen 1, so leaving Screen 1
        // must close it rather than leaving an invisible modal capturing every keystroke.
        if id != ScreenId(1) && self.port_walk.drawer_open() {
            self.port_walk.close_drawer();
        }
        self.active = id;
    }

    /// Whether a `resolution.outcome` view is a receipt not printed yet,
    /// remembering its commit if so (at most [`SEEN_COMMITS`], the oldest
    /// forgotten first). A view that is no valid receipt prints nothing, so it
    /// is not fresh either.
    fn fresh_receipt(&mut self, view: &ViewEnvelope) -> bool {
        let Ok(receipt) = serde_json::from_value::<ProjectedActionReceipt>(view.data().clone())
        else {
            return false;
        };
        if !receipt.view().is_ok_and(|expected| &expected == view) {
            return false;
        }
        let commit = receipt.commit().to_string();
        if !self.seen_commits.insert(commit.clone()) {
            return false;
        }
        self.commit_order.push_back(commit);
        while self.commit_order.len() > SEEN_COMMITS {
            if let Some(retired) = self.commit_order.pop_front() {
                self.seen_commits.remove(&retired);
            }
        }
        true
    }

    fn pane_ui_mut(&mut self, pane: PaneId) -> &mut PaneUi {
        let key = (self.active, pane);
        self.pane_ui.entry(key).or_default()
    }

    fn pane_ui(&self, pane: PaneId) -> PaneUi {
        self.pane_ui
            .get(&(self.active, pane))
            .cloned()
            .unwrap_or_default()
    }

    /// **The index the highlight actually rests on** (16b cut Q.4).
    ///
    /// [`PaneUi::selected`] is an index into rows that are re-rendered from
    /// whatever the feed holds *now*. On a list that changes on a human
    /// timescale an index is fine; the cockpit's contacts arrive as fast as
    /// the arena pulses and grow a scan row under any contact that gains a
    /// close look (16b cut Q.2), so a row inserted above the highlight would
    /// slide it onto a neighbour — and `Enter` would open the box with another
    /// contact's `lock`. The row's KEY is what the player picked, so the index
    /// follows the key wherever the row moved to. A key that is gone (the
    /// contact was lost) leaves the index where it was, and `selected_row`'s
    /// own fallback takes it from there.
    fn anchored(&self, pane: PaneId, rows: &PaneRows) -> usize {
        let ui = self.pane_ui(pane);
        let Some(key) = ui.selected_key.as_deref() else {
            return ui.selected;
        };
        if rows
            .rows
            .get(ui.selected)
            .and_then(|r| r.row_key.as_deref())
            == Some(key)
        {
            return ui.selected;
        }
        rows.rows
            .iter()
            .position(|r| r.selectable && r.row_key.as_deref() == Some(key))
            .unwrap_or(ui.selected)
    }

    /// Move a pane's highlight to `index`, remembering the row's key so the
    /// next render finds it again — see [`Self::anchored`].
    fn remember_selection(&mut self, pane: PaneId, index: usize, rows: &PaneRows) {
        let key = rows.rows.get(index).and_then(|r| r.row_key.clone());
        let ui = self.pane_ui_mut(pane);
        ui.selected = index;
        ui.selected_key = key;
    }

    // ---- events -----------------------------------------------------------

    /// The queries to submit right after entering the TUI.
    ///
    /// Takes `&mut self` because one of them — the first narrative-history
    /// page — arms the backlog latch (interface plan I12); everything else
    /// here is a read of state.
    #[must_use]
    pub fn entry_queries(&mut self) -> Vec<(String, Value)> {
        // Interface plan I12: prime the first page of scene history — the
        // player value of the whole feature (reconnect into a scene and read
        // the last few minutes without pressing anything).
        //
        // It goes FIRST, and `enter_tui` awaits these in order. The
        // scrollback is empty when the `TuiApp` is BUILT, not when the page
        // lands: the gateway answers `narrative.backlog` synchronously from
        // the session ring, but every query ahead of it is another awaited
        // bridge send, and a narrative line delivered in that window is
        // push_back'd live AND carried in the page (an SSH entry has no seq
        // to dedup against). Asking first narrows the window to one hook
        // call; it does not close it — a line already queued at the mode flip
        // is still painted twice, and that residue is recorded, not fixed.
        self.backlog_pending = Some(self.now());
        let mut q = vec![(
            "narrative.backlog".to_string(),
            serde_json::json!({ "before_seq": self.backlog_cursor, "limit": NARRATIVE_PAGE }),
        )];
        q.extend(self.current_state_queries());
        q
    }

    /// Rebuild the visible world from its current feeds. Historical narrative
    /// remains available on demand through the normal scrollback action.
    pub(super) fn current_state_queries(&self) -> Vec<(String, Value)> {
        let empty = || Value::Object(serde_json::Map::new());
        let mut q = vec![
            ("who".to_string(), empty()),
            ("commands.list".to_string(), empty()),
        ];
        // `comsys` and `scenes` are modules a world may simply not compose,
        // and their entry queries were unconditional (look-back LB-11) — two
        // "Unknown query" replies into the scene scrollback on every `@tui`
        // against such a server. `who` and `commands.list` are core and are
        // never gated. An empty manifest is a hello that has not landed, not
        // an absent feed, so it still asks.
        for feed in ["comsys", "scenes"] {
            if self.manifest.panels.is_empty() || manifest_has(&self.manifest, feed) {
                q.push((feed_query(feed).to_string(), empty()));
            }
        }
        for feed in &self.manifest.panels {
            if feed.ends_with(".vitals") {
                q.push((feed.clone(), empty()));
            }
        }
        // **16b cut Q.4**: the cockpit feed is asked for once on entry, where
        // the server publishes it. The arena PUSHES a frame only when one
        // changes (`Frame::same_as`), so a pilot sitting still in a powered
        // tank would otherwise wait for the first thing to move before their
        // screen existed at all. Anyone who is not in a cockpit is answered
        // `seated: false`, which is what keeps the tenth tab off a bystander's
        // strip. An empty manifest is a hello that has not landed — and over
        // SSH one never does — so it still asks, exactly as `comsys` and
        // `scenes` above do.
        if self.manifest.panels.is_empty() || manifest_has(&self.manifest, COCKPIT_FEED) {
            q.push((COCKPIT_FEED.to_string(), empty()));
        }
        if manifest_has(&self.manifest, QUESTS_FEED) {
            q.push((QUESTS_FEED.to_string(), empty()));
        }
        if manifest_has(&self.manifest, super::avatar_modal::AVATAR_FEED) {
            q.push((super::avatar_modal::AVATAR_FEED.to_string(), empty()));
        }
        q.extend(self.screen_queries());
        q
    }

    /// The feed a screen's declaration actually names on THIS server. Screens
    /// 8 and 9 are written against [`UNIT_FEED`], the name the tacsim pack
    /// happens to use; a world that publishes `<pack>.unit` under any other
    /// prefix drives the same two screens (look-back LB-12, mirroring the
    /// web's `endsWith(".unit")` routing). Every other feed is itself.
    fn resolve_feed<'a>(&'a self, feed: &'a str) -> &'a str {
        if feed == UNIT_FEED {
            PanelStore::unit_feed(&self.manifest)
        } else {
            feed
        }
    }

    /// The active screen's own hydration queries.
    fn screen_queries(&self) -> Vec<(String, Value)> {
        let screen = self.screen();
        // An `on_enter` that hydrates one of the screen's own PANEL feeds is
        // gated on the manifest exactly as the pane's subscribe is (below):
        // asking a server that does not publish the feed earns an `Unknown
        // query` reply in a scrollback neither tactical screen shows. An
        // EMPTY manifest means the hello has not landed yet, not that the
        // feed is absent, so it still asks. A semantic VIEW (`legal.actions`)
        // is not a panel feed and `Hello.panels` never lists one, so it is
        // never gated.
        //
        // The gate matches the query against each pane's FEED THROUGH
        // `feed_query` (look-back LB-11): `mail.list`, `intel.list` and
        // `comsys.state` are named differently from the `mail`/`intel`/
        // `comsys` feeds they hydrate, so comparing the raw names matched
        // nothing and screens 3/4/6 asked a mail-less, comsys-less server
        // unconditionally.
        //
        // Both sides run through `resolve_feed`, so a screen declaring
        // `tactics.unit` gates and subscribes on the `.unit` feed THIS world
        // actually publishes (look-back LB-12).
        let gated_feed = |name: &str| {
            screen.panes.iter().find_map(|p| {
                pane_feed(p.content)
                    .map(|f| self.resolve_feed(f))
                    .filter(|f| feed_query(f) == name)
            })
        };
        let mut q: Vec<(String, Value)> = screen
            .on_enter
            .iter()
            .map(|(n, a)| (self.resolve_feed(n).to_string(), a.clone()))
            .filter(|(n, _)| match gated_feed(n) {
                Some(feed) => self.manifest.panels.is_empty() || manifest_has(&self.manifest, feed),
                None => true,
            })
            // **16b cut Q.4**: the arena's terrain is the one `on_enter` ask
            // that is not cheap — a whole surface, priced at up to 256 KiB —
            // and the ground does not move. A map of the match the held frame
            // names is already the right one, so entering the cockpit again
            // (or switching back to it) never re-pulls it; when none is held,
            // this IS the self-heal's ask and `follow_the_cockpit` arms the
            // latch on it.
            // 16b cut I.2: the open picture's ground counts the same way.
            .filter(|(n, _)| {
                n != ARENA_MAP_FEED
                    || !self
                        .ground_match()
                        .is_some_and(|m| self.holds_the_ground(m))
            })
            .collect();
        // Interface plan I8: a pane over a module feed (a dotted name) the
        // manifest carries is subscribed on entry — the contacts table — and
        // an absent feed is never asked for, so a server without its producer
        // prints nothing. A feed `on_enter` already names is not doubled.
        for p in &screen.panes {
            if let PaneContent::Panel { feed, .. } = p.content {
                let feed = self.resolve_feed(feed);
                if feed.contains('.')
                    && manifest_has(&self.manifest, feed)
                    && !q.iter().any(|(n, _)| n == feed)
                {
                    q.push((feed.to_string(), Value::Object(serde_json::Map::new())));
                }
            }
        }
        if screen
            .panes
            .iter()
            .any(|p| matches!(p.content, PaneContent::Sheet))
        {
            for feed in &self.manifest.panels {
                if feed.ends_with(".sheet") {
                    q.push((feed.clone(), Value::Object(serde_json::Map::new())));
                }
            }
        }
        if screen
            .panes
            .iter()
            .any(|p| matches!(p.content, PaneContent::Vitals))
        {
            for feed in &self.manifest.panels {
                if feed.ends_with(".vitals") {
                    q.push((feed.clone(), Value::Object(serde_json::Map::new())));
                }
            }
        }
        if screen.id == QUARRY_SCREEN {
            self.quarry_asks(&mut q);
        }
        // The market's `on_enter` names the first pages; the pages the desk
        // is on go instead (the first ones until a page key moves it), so
        // leaving the market and coming back keeps the page, as on the web.
        if screen.id == MARKET_SCREEN {
            let pages = self.market.page_queries();
            for (name, args) in &mut q {
                if let Some((_, remembered)) = pages.iter().find(|(n, _)| n == name) {
                    args.clone_from(remembered);
                }
            }
        }
        q
    }

    /// **The quarry's asks, shaped** (doc 20 cut SM.9; the brief's 3.6): `site.map` with
    /// `{ view: drive|site (the ground view pulls the site view), rig?, family? }` and
    /// `body.ground` with `{ family? }` (the body defaults on the server) — and `body.ground`
    /// only where the manifest carries it: no pane declares it (the panes read it from the
    /// store), so the ordinary gate would ask a server that has no ground chart.
    fn quarry_asks(&self, q: &mut Vec<(String, Value)>) {
        let view = self.panels.quarry();
        let has_ground = manifest_has(&self.manifest, BODY_GROUND_FEED);
        q.retain(|(name, _)| name != BODY_GROUND_FEED || has_ground);
        for (name, args) in q.iter_mut() {
            let mut shaped = serde_json::Map::new();
            if name == SITE_MAP_FEED {
                let word = match view.mode {
                    QuarryMode::Drive => "drive",
                    QuarryMode::Site | QuarryMode::Ground => "site",
                };
                shaped.insert("view".to_owned(), Value::from(word));
                if let Some(rig) = view.rig {
                    shaped.insert("rig".to_owned(), Value::from(rig));
                }
            } else if name != BODY_GROUND_FEED {
                continue;
            }
            if let Some(family) = &view.family {
                shaped.insert("family".to_owned(), Value::from(family.as_str()));
            }
            *args = Value::Object(shaped);
        }
    }

    /// **The `site.map` ask alone, shaped** (doc 20 cut SM.9): what a pushed `tv.status`
    /// keyframe re-asks while the quarry is the screen.
    fn quarry_map_ask(&self) -> Option<(String, Value)> {
        let mut q = vec![(
            SITE_MAP_FEED.to_owned(),
            Value::Object(serde_json::Map::new()),
        )];
        self.quarry_asks(&mut q);
        q.into_iter().next()
    }

    /// The slots of the rigs the held site frame lists (`site.rigs[].slot`), in its order;
    /// none for a reason frame or no frame.
    fn quarry_slots(&self) -> Vec<u8> {
        self.panels
            .get(SITE_MAP_FEED)
            .and_then(|frame| frame.pointer("/site/rigs"))
            .and_then(Value::as_array)
            .map(|rigs| {
                rigs.iter()
                    .filter_map(|rig| rig.get("slot").and_then(Value::as_u64))
                    .filter_map(|n| u8::try_from(n).ok())
                    .collect()
            })
            .unwrap_or_default()
    }

    /// **Forget a pick the held site frame no longer lists** (doc 20 cut SM.9; the judge's
    /// correctness/F7): `t`'s pick stands only while the frame lists that slot. **Doc 20 cut
    /// SM.10** (SM.9's lead round, inherited): returns whether it cleared a pick, so a reason
    /// frame that cleared one is re-asked once — the clearing is what re-asks, and a pick cleared
    /// stays cleared, so a frame that again lists nothing asks nothing more.
    fn forget_an_unlisted_quarry_rig(&mut self) -> bool {
        let view = self.panels.quarry();
        if let Some(rig) = view.rig
            && !self.quarry_slots().contains(&rig)
        {
            let mut view = view.clone();
            view.rig = None;
            self.panels.set_quarry(view);
            return true;
        }
        false
    }

    /// Whether the held site frame is a reason frame: one that lists no rigs at all (no
    /// `site.rigs` array — `MAP_NO_RIG` and its kin).
    fn quarry_reason_frame(&self) -> bool {
        self.panels
            .get(SITE_MAP_FEED)
            .and_then(|frame| frame.pointer("/site/rigs"))
            .and_then(Value::as_array)
            .is_none()
    }

    /// The rig a quarry key addresses: `t`'s pick, else the held frame's addressed rig.
    fn quarry_rig(&self) -> Option<u8> {
        self.panels.quarry().rig.or_else(|| {
            self.panels
                .get(SITE_MAP_FEED)
                .and_then(|frame| frame.pointer("/site/addressed"))
                .and_then(Value::as_u64)
                .and_then(|n| u8::try_from(n).ok())
        })
    }

    /// **What one `arena.cockpit` keyframe asks of the client** (16b cut Q.4;
    /// doc 16 §5): the terrain it is drawn on, and — once per match — the
    /// screen it is drawn on.
    ///
    /// * **The map is pulled.** 16b cut Q.3 registered `arena.map` with its
    ///   feed handle dropped, so nothing ever pushes it and it is never in the
    ///   session's resume ring. A frame of match M with no held map of M is
    ///   the condition that asks, throttled to one ask per
    ///   [`MAP_HEAL_LATCH_S`]; a map of another match is dropped first,
    ///   because stale ground under live markers is worse than none. Only a
    ///   CHANGE of match re-arms that latch ([`Self::map_asked_for`]): an
    ///   answer that keeps coming back wrong would otherwise buy itself a
    ///   fresh ask on every pulse, which is the one thing the latch is for.
    /// * **The screen opens itself**, once per match id. A pilot who then
    ///   presses `1` and stays on the scene is left alone: the next pulse does
    ///   not drag them back. The screen is opened FIRST, because its `on_enter`
    ///   carries an `arena.map` ask of its own and one terrain is enough: the
    ///   heal below takes that ask as its own and arms the latch on it.
    /// * **The notices ring** (16b cut B.3, `B-64`) takes every seated frame's
    ///   notices before anything else here, and a frame of a new match empties
    ///   it first (`PanelStore::push_cockpit_notices`).
    /// * **A cleared frame** (`seated: false`, the last one a pilot gets)
    ///   drops the map, the ring and the tab, and re-arms both latches, so the
    ///   next match starts clean — **except** (16b cut I.2) what an open
    ///   picture still reads: the ground of the replay's match and the latch
    ///   armed for it stay, and so does the tab (the picture is its other
    ///   reason). A replay viewer is answered the cleared frame by the cockpit
    ///   ask screen 0's `on_enter` makes, so this is the ordinary case.
    /// * **A seated frame closes an open picture** (16b cut I.2) before
    ///   anything else, and the cockpit opens as it always has: a pilot flying
    ///   a match is shown the match, not a replay.
    fn follow_the_cockpit(&mut self, frame: &Value, now: i64) -> Vec<(String, Value)> {
        let mut queries = Vec::new();
        let seated = frame.get("seated").and_then(Value::as_bool) != Some(false);
        let Some(match_id) = frame
            .get("match")
            .and_then(Value::as_i64)
            .filter(|_| seated)
        else {
            // The seat is gone, and the tab goes with it (16b cut B.3, `B-63`,
            // 16c Q21): the flag clears, and a pilot standing on screen 0 is
            // moved to the first screen — the scene, where the sentence that
            // said why (`You climb out…`) has landed. Nothing of the seat
            // stays: the ground, the ring and both latches go too — but the
            // ground an open picture is drawn on, and its latch, are the
            // picture's and not the seat's (16b cut I.2).
            let picture_match = self.picture.map(|p| p.match_id);
            if !picture_match.is_some_and(|m| self.holds_the_ground(m)) {
                self.panels.forget(ARENA_MAP_FEED);
            }
            self.panels.clear_cockpit_notices();
            if picture_match.is_none() || self.map_asked_for != picture_match {
                self.map_asked_at = None;
                self.map_asked_for = None;
            }
            self.cockpit_switched = None;
            self.cockpit_seat = false;
            self.leave_a_screen_this_server_does_not_have();
            return queries;
        };
        // 16b cut I.2: a seat closes a picture — the replay's feeds and flags
        // go, and its match is marked dismissed, before the seat takes over.
        if self.picture.is_some() {
            self.close_picture();
        }
        // The ring first (16b cut B.3): the frame's own notices, composed from
        // their fields, and a new match's frame empties it before they land.
        self.panels.push_cockpit_notices(frame);
        // Doc 21 cut G.10: and the same notices as sounds.
        self.sounds.frame(frame, Instant::now());
        self.cockpit_seat = true;
        let holds_the_ground = self.holds_the_ground(match_id);
        if !holds_the_ground && self.panels.get(ARENA_MAP_FEED).is_some() {
            // Another match's terrain, or the unseated answer: drop it, because
            // stale ground under live markers is worse than none. The latch is
            // NOT touched here — a wrong answer is the case it guards.
            self.panels.forget(ARENA_MAP_FEED);
        }
        if self.cockpit_switched != Some(match_id) {
            self.cockpit_switched = Some(match_id);
            queries.extend(self.open_the_cockpit_screen());
        }
        if !holds_the_ground || self.window_shift_needed(frame) {
            let due = self.map_ask_due(match_id, now);
            // The screen that just opened asks for the terrain itself. That
            // ask IS this one: arm the latch on it rather than sending a second.
            let already = queries.iter().any(|(n, _)| n == ARENA_MAP_FEED);
            if due || already {
                self.map_asked_at = Some(now);
                self.map_asked_for = Some(match_id);
                if !already {
                    queries.push((
                        ARENA_MAP_FEED.to_string(),
                        Value::Object(serde_json::Map::new()),
                    ));
                }
            }
        }
        queries
    }

    /// Whether the held `arena.map` is a sub-window of a larger arena (`"extent"`)
    /// and the pilot's cell in `frame` has moved within 32 cells of an unpinned
    /// window edge, so a fresh `arena.map` query is owed (doc 30 §7, §11 WG.6;
    /// `D-30-7`).
    fn window_shift_needed(&self, frame: &Value) -> bool {
        let Some(map) = self.panels.get(ARENA_MAP_FEED) else {
            return false;
        };
        let Some(ext) = map.get("extent").and_then(Value::as_array) else {
            return false;
        };
        let (Some(ext_w), Some(ext_h)) = (
            ext.first().and_then(Value::as_u64),
            ext.get(1).and_then(Value::as_u64),
        ) else {
            return false;
        };
        let w = map.get("width").and_then(Value::as_u64).unwrap_or(ext_w);
        let h = map.get("height").and_then(Value::as_u64).unwrap_or(ext_h);
        if w >= ext_w && h >= ext_h {
            return false;
        }
        let origin = map.get("origin_cell").and_then(Value::as_array);
        let ox = origin
            .and_then(|a| a.first())
            .and_then(Value::as_u64)
            .unwrap_or(0);
        let oy = origin
            .and_then(|a| a.get(1))
            .and_then(Value::as_u64)
            .unwrap_or(0);
        let Some(cell) = frame.get("cell").and_then(Value::as_array) else {
            return false;
        };
        let (Some(cx), Some(cy)) = (
            cell.first().and_then(Value::as_u64),
            cell.get(1).and_then(Value::as_u64),
        ) else {
            return false;
        };
        let margin = 32_u64;
        let near_west = ox > 0 && cx < ox.saturating_add(margin);
        let near_east =
            ox.saturating_add(w) < ext_w && cx.saturating_add(margin) > ox.saturating_add(w);
        let near_south = oy > 0 && cy < oy.saturating_add(margin);
        let near_north =
            oy.saturating_add(h) < ext_h && cy.saturating_add(margin) > oy.saturating_add(h);
        near_west || near_east || near_south || near_north
    }

    /// **Whether an `arena.map` ask for `match_id` is due at `now`** (16b cut
    /// Q.4; factored out in cut B.2 so the frame and the timer ask on one
    /// rule). A new match asks at once rather than waiting out a latch armed
    /// for the old one; otherwise the latch AGES, so an answer that never came
    /// (a throttled query is dropped in silence by the bridge) costs one stale
    /// window, not the session. It reads the latch and arms nothing: the
    /// caller that sends the ask arms it.
    fn map_ask_due(&self, match_id: i64, now: i64) -> bool {
        self.map_asked_for != Some(match_id)
            || self
                .map_asked_at
                .is_none_or(|at| !(0..MAP_HEAL_LATCH_S).contains(&now.saturating_sub(at)))
    }

    /// **The timer heal** (16b cut B.2, `B-59`): the `arena.map` ask a held
    /// seated frame is owed when no frame has arrived to ask it.
    ///
    /// The arena pushes a frame only when one CHANGES (`Frame::same_as`), and
    /// `Self::follow_the_cockpit` asks only when a frame arrives — so a
    /// pilot sitting still with no contacts whose map answer was dropped used
    /// to keep `Waiting for the arena map...` for the whole match. The pump
    /// calls this on its four-second tick: while the held frame is seated, the
    /// ground of its match is not held and `Self::map_ask_due` says the
    /// latch has aged, it arms the latch and answers the one ask; otherwise
    /// nothing. The latch is what bounds the rate — the same one the frame
    /// path arms — so the two paths together never ask more than once per
    /// [`MAP_HEAL_LATCH_S`], and a held map is never asked for (the ground
    /// does not move, and a map costs up to 256 KiB and a flood token).
    ///
    /// **16b cut I.2**: an open picture's ground is healed on the same terms
    /// (`ground_match`) — and ONLY its ground. The replay document is
    /// never asked here: it is up to 256 KiB, and a timer that re-asked it
    /// would queue copies on a slow socket until `mush-net-web`'s send timeout
    /// closed it. The document is asked when the picture opens, on a hello's
    /// re-hydrate (the `Hello` arm of [`Self::apply_event`]) and on `p`.
    ///
    /// **16b cut I.4**: and a live picture that has gone [`LIVE_STALE_S`]
    /// without a keyframe re-asks `arena.observer` (at most once per
    /// [`LIVE_STALE_S`]): after a server-half restart the watch is gone and
    /// the answer is `watching: false`, which closes the picture honestly
    /// rather than leaving the last picture up for the rest of the session.
    #[must_use]
    pub fn heal_queries(&mut self, now: i64) -> Vec<(String, Value)> {
        let mut queries = Vec::new();
        self.pixel_chart_ask(&mut queries);
        // Doc 21 cut G.11: a w11term is told the asset pack again, slowly.
        self.sounds.tick(Instant::now());
        if self.picture.is_some_and(|p| p.live) {
            let aged = |at: Option<i64>| {
                at.is_none_or(|at| !(0..LIVE_STALE_S).contains(&now.saturating_sub(at)))
            };
            if aged(self.live_seen_at) && aged(self.live_asked_at) {
                self.live_asked_at = Some(now);
                queries.push((
                    OBSERVER_FEED.to_string(),
                    Value::Object(serde_json::Map::new()),
                ));
            }
        }
        let Some(match_id) = self.ground_match() else {
            return queries;
        };
        if self.holds_the_ground(match_id) || !self.map_ask_due(match_id, now) {
            return queries;
        }
        self.map_asked_at = Some(now);
        self.map_asked_for = Some(match_id);
        queries.push((
            ARENA_MAP_FEED.to_string(),
            Value::Object(serde_json::Map::new()),
        ));
        queries
    }

    /// Arm the map latch when `queries` carries an `arena.map` ask for the held
    /// seated frame's match (16b cut B.2): an ask the screen's own hydration
    /// sent — the `p` key, a switch onto screen 0, a hello — is an ask like
    /// any other, and the frame path and the timer must count it.
    fn note_map_ask(&mut self, queries: &[(String, Value)], now: i64) {
        if let Some(match_id) = self.ground_match()
            && queries.iter().any(|(n, _)| n == ARENA_MAP_FEED)
        {
            self.map_asked_at = Some(now);
            self.map_asked_for = Some(match_id);
        }
    }

    /// **Whether the store holds the terrain of `match_id`** (16b cut Q.4).
    ///
    /// One pulled `arena.map` serves every redraw of a match, so this is the
    /// condition both the self-heal above and the screen's own `on_enter` ask
    /// are gated on: a map that is already held is never asked for twice.
    fn holds_the_ground(&self, match_id: i64) -> bool {
        self.panels
            .get(ARENA_MAP_FEED)
            .and_then(|map| map.get("match"))
            .and_then(Value::as_i64)
            == Some(match_id)
    }

    /// The match the held `arena.cockpit` frame belongs to, if there is one
    /// and it is a seated frame (16b cut Q.4).
    fn cockpit_match(&self) -> Option<i64> {
        let frame = self.panels.get(COCKPIT_FEED)?;
        if frame.get("seated").and_then(Value::as_bool) == Some(false) {
            return None;
        }
        frame.get("match").and_then(Value::as_i64)
    }

    /// **The match whose ground screen 0 needs** (16b cut I.2): the held
    /// seated frame's, else the open picture's. The two never stand together —
    /// a seated frame closes the picture — so one latch serves both.
    fn ground_match(&self) -> Option<i64> {
        self.cockpit_match()
            .or_else(|| self.picture.map(|p| p.match_id))
    }

    /// **What one `arena.replay` keyframe asks of the client** (16b cut I.2;
    /// 16c N9) — the trigger, the document and the close, in one place. It is
    /// called INSTEAD of the store's generic keyframe path, because the feed
    /// carries two shapes in one slot and the app decides which to keep:
    ///
    /// * **A `grid`** — what `SIM REPLAY` pushes — opens a replay of its
    ///   `match` and clears that match's `dismissed` mark (it is a fresh push:
    ///   see the `dismissed` field). A SEATED pilot keeps the cockpit: the grid
    ///   is stored and opens nothing. A grid of the match already open, whose
    ///   document is held, is not stored — the document stays in the slot, and
    ///   the picture stays on the keyframe the viewer stepped to. A grid of
    ///   another match replaces the picture: it opens at the grid's own
    ///   keyframe, focused on the roster's first unit, and a held map of
    ///   another match is dropped. Screen 0 opens itself once per match id (the
    ///   rule [`Self::follow_the_cockpit`] keeps for a seat), and the document
    ///   is asked ONCE and the ground under the map latch
    ///   ([`Self::picture_asks`]).
    /// * **The document** (`shape: "replay"`) of the open picture's match
    ///   replaces the grid in the slot; one of any other match — or with no
    ///   picture open — is dropped, not drawn. Either way the outstanding ask
    ///   is answered.
    /// * **`available: false`** — the viewer left the centre, typed a refused
    ///   `SIM REPLAY`, or the server half restarted and the cursor is gone —
    ///   CLOSES the picture and marks its match dismissed: the picture ends
    ///   rather than asking again.
    fn follow_the_replay(
        &mut self,
        feed: &mush_proto::SmolStr,
        data: &Value,
        now: i64,
    ) -> Vec<(String, Value)> {
        let shape = data.pointer("/schema/shape").and_then(Value::as_str);
        let match_id = data.get("match").and_then(Value::as_i64);
        match shape {
            Some(REPLAY_GRID_SHAPE) => {
                let Some(match_id) = match_id else {
                    return Vec::new();
                };
                self.dismissed.remove(&match_id);
                if self.cockpit_seat {
                    // A seated pilot keeps the cockpit (16b cut I.2): the grid is
                    // stored, and never opens the replay.
                    self.panels
                        .apply_panel(feed, PanelFrameKind::Keyframe, data, now);
                    return Vec::new();
                }
                let open = self.picture.is_some_and(|p| p.match_id == match_id);
                if open && self.replay_document(match_id).is_some() {
                    return Vec::new();
                }
                if !open {
                    let at = data
                        .pointer("/keyframe/index")
                        .and_then(Value::as_u64)
                        .and_then(|at| usize::try_from(at).ok())
                        .unwrap_or(0);
                    if !self.holds_the_ground(match_id) {
                        self.panels.forget(ARENA_MAP_FEED);
                    }
                    self.picture = Some(Picture {
                        match_id,
                        at,
                        focus: 0,
                        live: false,
                    });
                    self.replay_asked_at = None;
                }
                self.panels
                    .apply_panel(feed, PanelFrameKind::Keyframe, data, now);
                let mut queries = Vec::new();
                if self.picture_switched != Some(match_id) {
                    self.picture_switched = Some(match_id);
                    queries.extend(self.open_the_cockpit_screen());
                }
                let asks = self.picture_asks(&queries, now);
                queries.extend(asks);
                queries
            }
            Some(REPLAY_DOCUMENT_SHAPE) => {
                // Any answer on the feed answers the outstanding ask.
                self.replay_asked_at = None;
                if data.get("available").and_then(Value::as_bool) == Some(false) {
                    if self.picture.is_some() {
                        self.close_picture();
                        self.leave_a_screen_this_server_does_not_have();
                    }
                    return Vec::new();
                }
                let Some(picture) = self.picture.filter(|p| Some(p.match_id) == match_id) else {
                    return Vec::new();
                };
                self.panels
                    .apply_panel(feed, PanelFrameKind::Keyframe, data, now);
                // The step and the focus stay inside the document now held.
                let (count, roster) = self
                    .replay_document(picture.match_id)
                    .map_or((0, 0), |doc| (doc.keyframe_count(), doc.roster().len()));
                if let Some(p) = self.picture.as_mut() {
                    p.at = p.at.min(count.saturating_sub(1));
                    if usize::from(p.focus) >= roster {
                        p.focus = 0;
                    }
                }
                Vec::new()
            }
            // A shape this client predates: kept as any keyframe is.
            _ => {
                self.panels
                    .apply_panel(feed, PanelFrameKind::Keyframe, data, now);
                Vec::new()
            }
        }
    }

    /// **What one `arena.observer` keyframe asks of the client** (16b cut I.4;
    /// 16c N10) — the live picture's trigger, its every refresh and its close.
    /// Called INSTEAD of the store's generic keyframe path:
    ///
    /// * **A picture** (`match` present) opens a LIVE picture of its match on
    ///   screen 0 and clears that match's `dismissed` mark — **closing an open
    ///   replay** (the first live keyframe replaces the picture and the
    ///   replay's feeds are forgotten) — or, for the live picture already open,
    ///   replaces what is drawn. A SEATED pilot keeps the cockpit (a watcher is
    ///   never a pilot, so this is defensive): the picture is stored and opens
    ///   nothing. Screen 0 opens itself once per match id, and the ground is
    ///   asked under the map latch ([`Self::picture_asks`]); nothing else is
    ///   asked — every later picture is pushed.
    /// * **`watching: false`** — the watch ended, the match ended, the staffer
    ///   lost the power, or a server-half restart forgot it — CLOSES a live
    ///   picture and marks its match dismissed. A replay is left alone.
    fn follow_the_observer(
        &mut self,
        feed: &mush_proto::SmolStr,
        data: &Value,
        now: i64,
    ) -> Vec<(String, Value)> {
        let Some(match_id) = Live::of(data).map(|live| live.match_id()) else {
            if data.get("watching").and_then(Value::as_bool) == Some(false)
                && self.picture.is_some_and(|p| p.live)
            {
                self.close_picture();
                self.leave_a_screen_this_server_does_not_have();
            }
            return Vec::new();
        };
        self.dismissed.remove(&match_id);
        if self.cockpit_seat {
            self.panels
                .apply_panel(feed, PanelFrameKind::Keyframe, data, now);
            return Vec::new();
        }
        let open = self
            .picture
            .is_some_and(|p| p.live && p.match_id == match_id);
        if !open {
            // A replay, or another match's live picture: this one replaces it.
            if self.picture.is_some() {
                self.close_picture();
            }
            if !self.holds_the_ground(match_id) {
                self.panels.forget(ARENA_MAP_FEED);
            }
            self.picture = Some(Picture {
                match_id,
                at: 0,
                focus: 0,
                live: true,
            });
        }
        self.live_seen_at = Some(now);
        self.panels
            .apply_panel(feed, PanelFrameKind::Keyframe, data, now);
        // The focus stays inside the units the picture holds.
        let units = Live::of(data).map_or(0, |live| live.units().len());
        if let Some(p) = self.picture.as_mut()
            && usize::from(p.focus) >= units
        {
            p.focus = 0;
        }
        let mut queries = Vec::new();
        if self.picture_switched != Some(match_id) {
            self.picture_switched = Some(match_id);
            queries.extend(self.open_the_cockpit_screen());
        }
        let asks = self.picture_asks(&queries, now);
        queries.extend(asks);
        queries
    }

    /// **The asks an open picture is owed** (16b cut I.2): the document ONCE —
    /// when it is not held and no ask is outstanding — and the ground under the
    /// cockpit's own map latch ([`Self::map_ask_due`], keyed by match) until it
    /// is held. `already` is what the caller is sending anyway (the screen's
    /// own `on_enter`): a map ask there IS this one, and arms the latch.
    fn picture_asks(&mut self, already: &[(String, Value)], now: i64) -> Vec<(String, Value)> {
        let Some(picture) = self.picture else {
            return Vec::new();
        };
        let empty = || Value::Object(serde_json::Map::new());
        let mut queries = Vec::new();
        // 16b cut I.4: a live picture has no document; every picture is pushed.
        if !picture.live
            && !self.replay_ask_outstanding(now)
            && self.replay_document(picture.match_id).is_none()
        {
            self.replay_asked_at = Some(now);
            queries.push((REPLAY_FEED.to_string(), empty()));
        }
        if !self.holds_the_ground(picture.match_id) {
            let sent = already.iter().any(|(n, _)| n == ARENA_MAP_FEED);
            if sent || self.map_ask_due(picture.match_id, now) {
                self.map_asked_at = Some(now);
                self.map_asked_for = Some(picture.match_id);
                if !sent {
                    queries.push((ARENA_MAP_FEED.to_string(), empty()));
                }
            }
        }
        queries
    }

    /// **Close the picture** (16b cut I.2): `x`, an `available: false` answer or
    /// a seated frame. Its match is marked dismissed, both feeds are forgotten
    /// (the ground only when it is the picture's — a seat's own map is the
    /// seat's), the ask flag and a map latch armed for it are cleared, and the
    /// once-per-match switch is re-armed so a later `SIM REPLAY` opens screen 0
    /// again. The caller moves the viewer off screen 0 where that is right.
    fn close_picture(&mut self) {
        let Some(picture) = self.picture.take() else {
            return;
        };
        self.dismissed.insert(picture.match_id);
        self.panels.forget(REPLAY_FEED);
        // 16b cut I.4: and a live picture's own feed and clocks.
        self.panels.forget(OBSERVER_FEED);
        self.live_seen_at = None;
        self.live_asked_at = None;
        if self.holds_the_ground(picture.match_id) {
            self.panels.forget(ARENA_MAP_FEED);
        }
        if self.map_asked_for == Some(picture.match_id) {
            self.map_asked_at = None;
            self.map_asked_for = None;
        }
        self.replay_asked_at = None;
        self.picture_switched = None;
        // Doc 21 cut G.8: the replay's picture goes with it.
        self.pixel.close_kind(PictureKind::Replay);
    }

    /// Switch to the cockpit screen, answering its hydration queries. Nothing
    /// when it is already showing, and nothing on a server whose manifest does
    /// not carry the feed — that screen has no tab either.
    fn open_the_cockpit_screen(&mut self) -> Vec<(String, Value)> {
        if self.active == COCKPIT_SCREEN
            || !self.available_screens().any(|s| s.id == COCKPIT_SCREEN)
        {
            return Vec::new();
        }
        self.set_active(COCKPIT_SCREEN);
        self.focus = 0;
        self.help = false;
        self.screen_queries()
    }

    /// Apply one event to the app state. Returns read-only queries the app
    /// wants submitted (a resync after an unmergeable delta, a hydration
    /// after a `Hello`).
    /// Sequence-aware live delivery closes the TUI priming race in either arrival order.
    pub fn apply_stamped_event(
        &mut self,
        event: &OutputEvent,
        seq: Option<u64>,
    ) -> Vec<(String, Value)> {
        if matches!(event, OutputEvent::Narrative { .. })
            && let Some(seq) = seq
        {
            if !self.narrative_seen.insert(seq) {
                return Vec::new();
            }
            while self.narrative_seen.len() > SCROLLBACK_CAP {
                self.narrative_seen.pop_first();
            }
        }
        self.apply_event(event)
    }

    pub fn apply_event(&mut self, event: &OutputEvent) -> Vec<(String, Value)> {
        let queries = self.apply_event_inner(event);
        // The market's page asks, wherever an event raised them (a hello's
        // re-hydrate, a staged reply, a receipt's re-ask): out until their
        // keyframes answer (`MarketDesk::asks_out`).
        self.market.asked(&queries, self.now());
        queries
    }

    /// **The clock of the port feeds** (doc 53 unit CL.20c), on each tick of the pump's frame clock:
    /// the requests to send now, and whether to repaint. A desk that reads a feed says here what it
    /// shows, with [`PortFeedStore::show`], and an empty list while it is closed. None does yet.
    #[must_use]
    pub fn port_feeds_tick(&mut self, now: Instant) -> (Vec<PortRequest>, bool) {
        self.port_feeds.tick(now)
    }

    fn apply_event_inner(&mut self, event: &OutputEvent) -> Vec<(String, Value)> {
        // An answer to the store is the store's alone, also when it comes too late: half a feed would
        // empty what reads the whole one, and a refusal is no line of the scrollback.
        if let OutputEvent::Reply { id, event } = event
            && is_port_ask(*id)
        {
            self.port_feeds.answer(*id, event);
            return Vec::new();
        }
        let now = self.now();
        let mut queries = Vec::new();
        // Whether this event answers one of the app's OWN queries (16b cut
        // B.3): the `Sys` arm rings only what the pilot was sent, never a
        // refusal or a throttle line answering a background ask.
        let answered = matches!(event, OutputEvent::Reply { .. });
        let event = match event {
            OutputEvent::Reply { event, .. } => event.as_ref(),
            other => other,
        };
        let mut offer_extracted_for_event = false;
        match event {
            OutputEvent::InvokeResult { id, result } => {
                // 17g cut C3b (the C3 plan §2.4): a legal-action result is the
                // desk's alone; a mind result goes to the workshop AND the
                // desk, and each ignores an id it does not own (the two id
                // ranges are disjoint). A staged market reply queues the two
                // pages it was on, asked again once.
                match result {
                    mush_proto::InvokeResult::LegalAction(_) => {
                        self.market.accept(*id, result);
                    }
                    mush_proto::InvokeResult::Mind(_) => {
                        self.workshop.accept(*id, result);
                        self.market.accept(*id, result);
                    }
                    // Doc 31 cut UD.2 / Doc 34 cut CS.0a: the unit designer
                    // and content studio are the web studio's; the TUI never
                    // asks, so an answer is not its.
                    mush_proto::InvokeResult::UnitDesign(_)
                    | mush_proto::InvokeResult::ContentStudio(_) => {}
                }
                queries.extend(self.market.take_queries());
                return queries; // private source never enters scrollback
            }
            OutputEvent::Who(entries) => {
                self.who.clone_from(entries);
                return queries;
            }
            OutputEvent::Prompt(spec) => {
                self.input_mode = spec.mode;
                self.prompt = spec
                    .text
                    .as_ref()
                    .map(|t| sanitize(&t.to_plain_text()))
                    .unwrap_or_default();
                // A masked or hidden prompt (a password, chargen) wants
                // typing: open a fresh box, leaving any draft aside — a
                // game line has no business in a password field.
                //
                // Look-back I2-C32: this used to fire only from NAV mode, so
                // the one case it exists to prevent was the one it missed —
                // a half-typed line already in the box rode into the masked
                // field and `Enter` sent the game line and the password as
                // one string. The line becomes the draft instead, and comes
                // back the next time input mode opens empty.
                if spec.mode != InputMode::Normal {
                    self.workshop.open = false;
                    if !self.line.is_empty() {
                        self.draft = Some(self.line.text());
                    }
                    self.mode = Mode::Input;
                    self.line.clear();
                    self.palette = None;
                }
                return queries;
            }
            OutputEvent::Room(view) => {
                let prev_room_id = self.room.as_ref().map(|r| r.id.clone());
                self.room = Some(view.clone());
                self.exit_keys = exit_keys(&view.exits);
                self.quests_snap.room_name = view.name.clone();
                self.quests_snap.room_markers = parse_room_markers(view);
                self.port_walk
                    .observe_room(view, self.manifest.character.as_deref());
                if prev_room_id
                    .as_deref()
                    .is_some_and(|prev| !prev.is_empty() && prev != view.id)
                {
                    // B-60: clear stale room-scoped chat offers on room change.
                    self.chat_offers.clear();
                    self.known_offer_actors.clear();
                    let tracked_q = self
                        .quests_snap
                        .ordered_active(self.quests_overlay.tracked_key.as_deref())
                        .into_iter()
                        .next();
                    let step_tag = tracked_q
                        .map(|q| guided_step_badge(&q.key))
                        .unwrap_or_default();
                    let stowage = self.port_walk.quest_stowage_telemetry();
                    let needs_rig_recovery = tracked_q
                        .zip(stowage.as_ref())
                        .and_then(|(q, st)| QuestsSnapshot::hold_readiness_line_for(q, st))
                        .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));

                    if let Some(atlas_entry) = view
                        .ambient
                        .get("atlas")
                        .and_then(|a| a.get("entry"))
                        .and_then(Value::as_str)
                    {
                        if self.quests_snap.active.is_empty()
                            && let Some(next_offer) = self.quests_snap.next_guided_offer()
                            && atlas_entry.eq_ignore_ascii_case(next_offer.giver_room_entry)
                        {
                            let notice = format!(
                                "[QUEST] Next Guided Step ({}/7) [!]: Speak with {} in {} (F11)",
                                next_offer.step,
                                next_offer.giver_label,
                                sanitize(&view.name)
                            );
                            self.push_local_line(&notice);
                            self.sounds.play("power_online", Instant::now());
                        } else if let Some((obj_room, is_turn_in)) =
                            self.quests_snap.active_objective_room_with_stowage(
                                self.quests_overlay.tracked_key.as_deref(),
                                stowage.as_ref(),
                            )
                            && atlas_entry.eq_ignore_ascii_case(&obj_room)
                        {
                            let notice = if is_turn_in && !needs_rig_recovery {
                                format!(
                                    "[QUEST]{step_tag} Turn-in ready here: {}",
                                    sanitize(&view.name)
                                )
                            } else if needs_rig_recovery {
                                format!(
                                    "[QUEST]{step_tag} Recover Rig here: {} (+tv/1 recover go)",
                                    sanitize(&view.name)
                                )
                            } else {
                                format!(
                                    "[QUEST]{step_tag} Arrived at objective: {}",
                                    sanitize(&view.name)
                                )
                            };
                            self.push_local_line(&notice);
                            self.sounds.play("power_online", Instant::now());
                        } else if let Some((local_room, is_boarding)) =
                            self.port_walk.resolved_station_quest_target()
                            && atlas_entry.eq_ignore_ascii_case(&local_room)
                        {
                            let notice = if is_boarding {
                                format!(
                                    "[QUEST]{step_tag} Board Ship here: {} (+ship/board)",
                                    sanitize(&view.name)
                                )
                            } else {
                                format!(
                                    "[QUEST]{step_tag} Arrived at objective: {}",
                                    sanitize(&view.name)
                                )
                            };
                            self.push_local_line(&notice);
                            self.sounds.play("power_online", Instant::now());
                        }
                    } else if self.port_walk.is_aboard_ship()
                        && needs_rig_recovery
                        && (self.port_walk.active_location_key() == "bay"
                            || view
                                .ambient
                                .get("tacsim")
                                .and_then(|t| t.get("room"))
                                .and_then(Value::as_str)
                                .is_some_and(|r| {
                                    r.eq_ignore_ascii_case("bay")
                                        || r.to_ascii_lowercase().contains("vehicle")
                                }))
                    {
                        let notice = format!(
                            "[QUEST]{step_tag} Recover Rig here: {} (+tv/1 recover go)",
                            sanitize(&view.name)
                        );
                        self.push_local_line(&notice);
                        self.sounds.play("power_online", Instant::now());
                    }
                }
                if manifest_has(&self.manifest, QUESTS_FEED) {
                    queries.push((
                        QUESTS_FEED.to_string(),
                        Value::Object(serde_json::Map::new()),
                    ));
                }
                if manifest_has(&self.manifest, super::avatar_modal::AVATAR_FEED) {
                    queries.push((
                        crate::tui::avatar_modal::AVATAR_FEED.to_string(),
                        Value::Object(serde_json::Map::new()),
                    ));
                }
                queries.extend(self.port_walk.drain_pack_queries(&self.manifest.panels));
                if self.pixel.kind() == PictureKind::StationWalk {
                    self.pixel.invalidate_last_sent();
                }
            }
            OutputEvent::Panel { feed, kind, data } => {
                if feed.as_str() == PANEL_CHANGED_FEED {
                    self.port_feeds.changed(data);
                    return queries;
                }
                if feed.as_str() == QUESTS_FEED {
                    if *kind == PanelFrameKind::Keyframe {
                        let rig_out = self.quests_snap.rig_out;
                        self.quests_snap = parse_quests_frame(data);
                        self.quests_snap.set_rig_out(rig_out);
                        self.quests_overlay.clamp_selection(&self.quests_snap);
                        self.quests_overlay.sync_tracked_for(&self.quests_snap);
                        self.sync_port_walk_quest_state();
                        let stowage = self.port_walk.quest_stowage_telemetry();
                        let milestones = self
                            .quest_milestones
                            .observe_with_stowage(&self.quests_snap, stowage.as_ref());
                        for m in &milestones {
                            self.push_local_line(&m.notice_text());
                        }
                        if let Some(last) = milestones.last() {
                            let tone = match last.kind {
                                QuestMilestoneKind::Completed => "drive_arrived",
                                QuestMilestoneKind::Accepted
                                | QuestMilestoneKind::Checkpoint
                                | QuestMilestoneKind::RecoverRig
                                | QuestMilestoneKind::Ready
                                | QuestMilestoneKind::Abandoned => "power_online",
                            };
                            self.sounds.play(tone, Instant::now());
                        }
                        if self.pixel.kind() == PictureKind::StationWalk {
                            self.pixel.invalidate_last_sent();
                        }
                    }
                    return queries;
                }
                if feed.as_str() == TACSIM_CONTENT_FEED {
                    if *kind == PanelFrameKind::Keyframe {
                        queries.extend(self.port_walk.observe_tacsim_content(data));
                    }
                    return queries;
                }
                if feed.as_str() == super::avatar_modal::AVATAR_FEED {
                    match *kind {
                        PanelFrameKind::Keyframe => self.avatar_modal.apply_keyframe(data),
                        PanelFrameKind::Delta => self.avatar_modal.apply_delta(data),
                    }
                    self.port_walk.observe_avatar_tints(
                        self.avatar_modal.self_tint_hex(),
                        self.avatar_modal.room_tints(),
                    );
                    if self.pixel.kind() == PictureKind::StationWalk {
                        self.pixel.invalidate_last_sent();
                    }
                    return queries;
                }
                if feed.as_str() == PORT_TRADE_FEED {
                    if *kind == PanelFrameKind::Keyframe {
                        let q = self.port_walk.observe_port_trade(data, Instant::now());
                        for delta_msg in self.port_walk.drain_trade_deltas() {
                            self.push_local_line(&format!("[Trade] {delta_msg}"));
                        }
                        self.sync_port_walk_quest_state();
                        let stowage = self.port_walk.quest_stowage_telemetry();
                        let milestones = self
                            .quest_milestones
                            .observe_stowage(&self.quests_snap, stowage.as_ref());
                        for m in &milestones {
                            self.push_local_line(&m.notice_text());
                        }
                        if !milestones.is_empty() {
                            self.sounds.play("power_online", Instant::now());
                        }
                        queries.extend(q);
                        queries.extend(self.port_walk.drain_pack_queries(&self.manifest.panels));
                        if self.pixel.kind() == PictureKind::StationWalk {
                            self.pixel.invalidate_last_sent();
                        }
                        // Store the latest `port.trade` frame in `self.panels` so
                        // `chart_transit_bar_from_trade_panel` and `context_action_bar`
                        // can read live voyage/bulletin/locker state too.
                        let _ = self.panels.apply_panel(feed, *kind, data, now);
                    }
                    return queries;
                }
                if feed.as_str() == mush_pixel::docking::SPACE_DOCKING_FEED
                    && *kind == PanelFrameKind::Keyframe
                {
                    // `SSH-C-05` / `SSH-M-07`: sync docking session state immediately on keyframe
                    // arrival and check `closed`/`refused` so terminal frames clear docking and
                    // return the Bridge Helm visor to `SpaceCockpit` instead of re-entering a dead
                    // `Docking` mode.
                    self.pixel.observe_docking(data);
                    let is_closed = data.is_null()
                        || data.get("closed").and_then(Value::as_bool) == Some(true)
                        || data.get("refused").and_then(Value::as_bool) == Some(true)
                        || data.as_object().is_some_and(serde_json::Map::is_empty);
                    let has_session = data
                        .get("session_id")
                        .and_then(Value::as_str)
                        .is_some_and(|s| !s.is_empty());
                    if is_closed {
                        self.pixel.clear_docking_session();
                        if self.pixel.is_active()
                            && self.pixel.kind() == PictureKind::Docking
                            && self.active == ScreenId(1)
                            && self.port_walk.seated_at_helm()
                        {
                            self.pixel.switch_kind_live(PictureKind::SpaceCockpit);
                        }
                    } else if has_session {
                        if self.pixel.is_active()
                            && matches!(
                                self.pixel.kind(),
                                PictureKind::SpaceCockpit
                                    | PictureKind::Holotank
                                    | PictureKind::Chart
                                    | PictureKind::StationWalk
                            )
                        {
                            self.pixel.switch_kind_live(PictureKind::Docking);
                        } else if !self.pixel.is_active()
                            && !self.has_modal_overlay()
                            && self.pixel.can_draw()
                            && self.pixel_home_for(PictureKind::Docking)
                        {
                            self.toggle_picture(PictureKind::Docking, Instant::now());
                        }
                    }
                }
                // Doc 31 cut UD.3b (D-31-16): published designs' looks. The
                // answer installs them for the pictures this gateway draws; a
                // frame naming a type with no look asks for it once.
                if feed.as_str() == UNIT_LOOKS_FEED {
                    if *kind == PanelFrameKind::Keyframe {
                        install_looks(data);
                    }
                    return queries;
                }
                if *kind == PanelFrameKind::Keyframe
                    && matches!(feed.as_str(), COCKPIT_FEED | REPLAY_FEED | OBSERVER_FEED)
                {
                    queries.extend(self.ask_looks(data));
                }
                if feed.as_str() == "arena.mind" {
                    if *kind == PanelFrameKind::Keyframe {
                        self.workshop.trace_feed(data);
                    }
                    // Private authorized diagnostics stay connection-local and
                    // never enter the generic panel store or narrative ring.
                    return queries;
                }
                // Interface plan I12: a `narrative` Delta is not a panel
                // frame at all — it is a page of this viewer's own resume
                // ring, answering a `narrative.backlog` query. It must never
                // reach the `PanelStore`: an unknown-feed Delta there falls
                // to the resync catch-all and asks the world to re-send a
                // feed no producer publishes, which comes back as an
                // "Unknown query" line in the scrollback and loses the page.
                if feed.as_str() == "narrative" && *kind == PanelFrameKind::Delta {
                    self.apply_narrative_backlog(data);
                    return queries;
                }
                // **16b cut I.2**: an `arena.replay` keyframe is the picture's
                // trigger, its document or its close — two shapes in one slot,
                // so the app decides what the store keeps (`follow_the_replay`).
                if feed.as_str() == REPLAY_FEED && *kind == PanelFrameKind::Keyframe {
                    let asks = self.follow_the_replay(feed, data, now);
                    queries.extend(asks);
                    return queries;
                }
                // **16b cut I.4**: an `arena.observer` keyframe is the live
                // picture's trigger, its refresh or its close
                // (`follow_the_observer`).
                if feed.as_str() == OBSERVER_FEED && *kind == PanelFrameKind::Keyframe {
                    let asks = self.follow_the_observer(feed, data, now);
                    queries.extend(asks);
                    return queries;
                }
                // 17g cut C3b: the market's two keyframes are decoded by the
                // desk too (its forms read them); the store keeps the raw frame
                // the panes paint from the same decoder.
                if matches!(feed.as_str(), MARKET_FEED | HOLDINGS_FEED)
                    && *kind == PanelFrameKind::Keyframe
                {
                    self.market.apply_keyframe(feed, data);
                }
                if feed.as_str() == COCKPIT_FEED && *kind == PanelFrameKind::Keyframe {
                    self.workshop.flight_current =
                        data.get("unit").and_then(Value::as_u64).is_some()
                            && data.get("seated").and_then(Value::as_bool) != Some(false);
                }
                match self.panels.apply_panel(feed, *kind, data, now) {
                    PanelOutcome::NeedsResync(f) => {
                        queries.push((f.to_string(), Value::Object(serde_json::Map::new())));
                    }
                    PanelOutcome::Stored | PanelOutcome::Ignored => {}
                }
                // Doc 20 cut SM.9 (the pre-commit round; the judge's correctness/F7): a site
                // frame that no longer lists the rig `t` picked — returned to the bay counter,
                // or the hull moved — clears the pick, so the next ask carries no rig and the
                // server addresses its own default; `t` then starts from the first listed slot.
                // A reason frame lists no rigs, so it clears a pick too.
                // Doc 20 cut SM.10 (SM.9's lead round, inherited): a reason frame that cleared the
                // pick is re-asked once while the quarry is the screen, so the screen does not hold
                // the `MAP_NO_RIG` frame the cleared pick caused until the next push or `r`.
                if feed.as_str() == SITE_MAP_FEED
                    && *kind == PanelFrameKind::Keyframe
                    && self.forget_an_unlisted_quarry_rig()
                    && self.quarry_reason_frame()
                    && self.active == QUARRY_SCREEN
                    && let Some(ask) = self.quarry_map_ask()
                {
                    queries.push(ask);
                }
                // Doc 20 cut SM.9 (the brief's 3.6, decision D13): a rig's projection changed —
                // a start, a due step, a tell — so the quarry, when it is the screen, pulls the
                // site map again (never `body.ground`, which no act moves). Anywhere else the
                // keyframe is stored and asks nothing.
                if feed.as_str() == TV_STATUS_FEED && *kind == PanelFrameKind::Keyframe {
                    self.quests_snap.observe_rig_status(data);
                    self.sync_port_walk_quest_state();
                    if self.active == QUARRY_SCREEN
                        && let Some(ask) = self.quarry_map_ask()
                    {
                        queries.push(ask);
                    }
                }
                match feed.as_str() {
                    "commands.list" => self.set_commands(data),
                    "comsys" if *kind == PanelFrameKind::Keyframe => self.set_aliases(data),
                    "npc.thinking" => self.set_thinking(data, now),
                    // 16b cut Q.4: the cockpit frame is the one that says which
                    // match this pilot is in, so it is where the map is pulled
                    // from and where the screen opens itself.
                    COCKPIT_FEED if *kind == PanelFrameKind::Keyframe => {
                        let asks = self.follow_the_cockpit(data, now);
                        queries.extend(asks);
                    }
                    // **16b cut B.2**: the world answered a map ask `seated:
                    // false` while this client still holds a seated frame. The
                    // seat is gone and nothing said so — a world restarted
                    // behind the gateway keeps the session but sends no hello
                    // and no cleared frame, and its match died with it — so the
                    // held frame would feed the timer heal an `arena.map` ask
                    // on every tick for the rest of the session. Ask for the
                    // cockpit once: the cleared answer ends the seat, and the
                    // heal with it. The map is pulled, never pushed, so this
                    // asks at most once per map ask, which the latch bounds.
                    ARENA_MAP_FEED
                        if *kind == PanelFrameKind::Keyframe
                            && data.get("seated").and_then(Value::as_bool) == Some(false)
                            && self.cockpit_match().is_some() =>
                    {
                        queries.push((
                            COCKPIT_FEED.to_string(),
                            Value::Object(serde_json::Map::new()),
                        ));
                    }
                    // **16b cut I.2**: with a picture open and no seat, a map
                    // that is not the picture's ground — another match's, or the
                    // unseated answer — is dropped rather than drawn; the latch,
                    // untouched, bounds the re-ask.
                    ARENA_MAP_FEED
                        if *kind == PanelFrameKind::Keyframe
                            && self.cockpit_match().is_none()
                            && self.picture.is_some_and(|p| {
                                data.get("match").and_then(Value::as_i64) != Some(p.match_id)
                            }) =>
                    {
                        self.panels.forget(ARENA_MAP_FEED);
                    }
                    _ => {}
                }
                return queries;
            }
            OutputEvent::View(view) => {
                match self.panels.apply_view(view, now) {
                    PanelOutcome::NeedsResync(f) => {
                        queries.push((f.to_string(), Value::Object(serde_json::Map::new())));
                    }
                    // 17g cut C3b (the C3 plan §2.4): a replaced `legal.actions`
                    // keyframe regenerates the offers, which unblocks every
                    // offer whose last answer blocked it.
                    PanelOutcome::Stored if view.view() == "legal.actions" => {
                        self.market.actions_replaced();
                    }
                    PanelOutcome::Stored | PanelOutcome::Ignored => {}
                }
                if view.view() != "resolution.outcome" {
                    return queries;
                }
                // A receipt prints once (the web's `#seenActionCommits`): a
                // replayed one, by its commit, is nothing, so it never asks
                // the market again either.
                if !self.fresh_receipt(view) {
                    return queries;
                }
                // 17g cut C3c, as the web does it: a committed action may have
                // moved the market's pages. While the market is the screen,
                // ask the two pages it is on ONCE more, never while an ask of
                // them is already out.
                if self.active == MARKET_SCREEN && !self.market.asks_out(now) {
                    queries.extend(self.market.page_queries());
                }
            }
            OutputEvent::Channel {
                channel,
                epoch,
                seq,
                actor,
                kind,
                text,
                ..
            } => {
                let plain = sanitize(&text.to_plain_text());
                let line = match kind {
                    mush_proto::NarrativeKind::Pose => format!("{} {plain}", actor.name),
                    mush_proto::NarrativeKind::SemiPose => format!("{}{plain}", actor.name),
                    mush_proto::NarrativeKind::Emit => plain,
                    mush_proto::NarrativeKind::Spoof => format!("[{}] {plain}", actor.name),
                    _ => format!("{}: {plain}", actor.name),
                };
                self.panels.channel_epoch(channel, epoch.as_deref());
                let fresh = self.panels.push_channel(
                    channel,
                    ChanMsg {
                        seq: *seq,
                        actor: actor.name.clone(),
                        line,
                    },
                );
                // The client-side unread (the web's `seq - readSeq`): a new
                // line counts unless the channel screen is in front.
                if fresh && !self.looking_at_channels() {
                    self.panels.count_unread(channel);
                }
            }
            OutputEvent::Sys(text) => {
                // **16b cut B.3** (the TUI half of 16b cut B.1's reply ring,
                // Q20): while seated, every `Sys` line ALSO rings on the
                // cockpit's notices pane, because a pilot kept on screen 0 has
                // no scrollback in front of them — `Locking BA.` has to land
                // where `lock BA` was typed. Every line, not a chosen subset,
                // exactly as the web's `pushReply`; the one left out is the
                // bridge's copy of a frame's own notice (its first span tagged
                // `NOTICE_SENTENCE_TAG`), which the ring already composes from
                // the frame. Nor does a `Sys` that ANSWERS one of this app's
                // own queries ring (a `Reply`: a refusal or a throttle line
                // answering the WHO tick, the map heal, a backlog page or the
                // entry hydration, or a subscribe's acknowledgement) — the
                // pilot typed none of those, and the web's `#routeReply` never
                // rings one either. What the pilot types, a bare key's read
                // verb included, is SUBMITTED, so its answer arrives bare. The
                // line still falls through to the scrollback.
                let sentence = text.0.first().and_then(|span| span.tag.as_deref())
                    == Some(NOTICE_SENTENCE_TAG);
                if !sentence && !answered {
                    let plain = text.to_plain_text();
                    let safe_plain = sanitize(&plain);
                    offer_extracted_for_event = fold_chat_offers_from_source(
                        &mut self.chat_offers,
                        &mut self.known_offer_actors,
                        &safe_plain,
                        None,
                        OfferSource::System {
                            offers: &server_offers(text),
                        },
                    );
                    self.panels.push_cockpit_reply(&plain);
                    self.port_walk.observe_sys(&safe_plain);
                    // B-145: only feed space engagement log when in space context and not mail/recap.
                    // The last live frame is still held after the player leaves the ship. With no
                    // space around it the server answers `active: false`; a live frame has no such
                    // key. The picture keeps its kind after it closes.
                    let in_space = self.port_walk.is_aboard_ship()
                        && self
                            .panels
                            .get(mush_pixel::space_cockpit::SPACE_COCKPIT_FEED)
                            .is_some_and(|f| {
                                f.get("active").and_then(Value::as_bool).unwrap_or(true)
                            })
                        || self.pixel.is_active()
                            && matches!(
                                self.pixel.kind(),
                                PictureKind::SpaceCockpit
                                    | PictureKind::Holotank
                                    | PictureKind::Docking
                            );
                    if in_space && !looks_like_untrusted_sys_block(&safe_plain) {
                        self.space_log.observe_sys(&safe_plain);
                    }
                    self.world_desk.observe_sys_line(&safe_plain);
                    self.squad_desk.observe_sys_line(&safe_plain);
                    // Wave A + B-25: suppress non-urgent `Sys` tables from polluting
                    // scrollback ONLY while a desk/drawer that consumes them is open
                    // and a background UI hydration query is active.
                    let desk_consuming = self.world_desk.open
                        || self.squad_desk.open
                        || self.port_walk.drawer_open();
                    if desk_consuming
                        && self
                            .silent_ui_query_until
                            .is_some_and(|until| Instant::now() < until)
                        && !should_always_show_sys_in_scrollback(&safe_plain)
                    {
                        return queries;
                    }
                }
            }
            OutputEvent::MailNotice { unread, .. } => {
                self.mail_unread = usize::try_from(*unread).unwrap_or(0);
            }
            OutputEvent::Notice { .. } => {
                // Count it for the status line, then fall through to render it
                // into the scrollback (the terminal's notice history). The
                // count clears in `draw` once the scene tail is back in view.
                self.notice_unseen = self.notice_unseen.saturating_add(1);
            }
            OutputEvent::Composing { actor, active } => {
                self.composing.retain(|(n, _)| n != &actor.name);
                if *active {
                    self.composing.push((sanitize(&actor.name), now));
                }
                return queries;
            }
            OutputEvent::Request {
                epoch,
                id,
                kind,
                prompt,
                options,
                deadline_ms,
            } => {
                // Interface plan I10: queue the ask, oldest first, and show
                // the front one. A repeat of an id replaces in place (the
                // producer re-sent it — a deadline moved, options changed);
                // past the subject cap the newest is dropped, because the
                // engine would not have opened it either. Expired fronts go
                // first, so an ask that died while the player was away does
                // not spend the cap or the front slot.
                self.requests.retain(|r| r.epoch == *epoch);
                self.evict_expired_requests(now);
                let req = TuiRequest {
                    epoch: epoch.clone(),
                    id: *id,
                    kind: *kind,
                    prompt: prompt.clone(),
                    options: options.clone(),
                    deadline_ms: *deadline_ms,
                };
                match self.requests.iter().position(|q| q.id == req.id) {
                    Some(at) => self.requests[at] = req,
                    None if self.requests.len() < MAX_OPEN_REQUESTS_PER_SUBJECT => {
                        self.requests.push_back(req);
                    }
                    None => {}
                }
                return queries;
            }
            OutputEvent::Hello { panels, .. } => {
                self.workshop.reset();
                self.market.reset();
                self.port_feeds.connected();
                self.quest_milestones.reset();
                self.manifest.panels.clone_from(panels);
                // 16b cut Q.4: a world restarted without its arena takes the
                // cockpit tab with it, and the player must not be left standing
                // on a screen that is no longer drawn.
                self.leave_a_screen_this_server_does_not_have();
                // Interface plan I12: a world restarted behind the gateway
                // re-sends its hello. Clearing the LATCH here is belt and
                // braces that costs nothing — `narrative.backlog` is answered
                // by the GATEWAY from the session ring, not by the world, so
                // a page in flight across a restart does arrive; if it lands
                // after this re-arm, the cursor filter drops the duplicate.
                // The cursor itself is never re-armed: the session and its
                // resume ring outlive the world, so seqs do not restart.
                // (This is why the web's `beginSegment` is not ported — over
                // SSH nothing remints them, and re-arming here would re-fetch
                // the newest page and paint it twice.)
                self.backlog_pending = None;
                // Interface plan I10: over SSH the hello IS the world-restart
                // seam (`Resumed` is the web pump's, below). The request
                // registry is RAM-only and `next_request_id` remints from 1,
                // so every open ask died with the world: drop the queue
                // rather than let zombies stand in front of the asks the new
                // world opens. A box capturing an answer to one of them goes
                // back to nav with its text kept as a draft, so nothing typed
                // for a dead ask is sent to the new world as a command.
                self.requests.clear();
                if self.answering.take().is_some() {
                    self.leave_input(true);
                }
                let empty = || Value::Object(serde_json::Map::new());
                for feed in panels {
                    if feed.ends_with(".vitals") {
                        queries.push((feed.clone(), empty()));
                    }
                }
                // A server restarted behind the gateway re-sends its hello to
                // a live TUI. Re-fetch what the ACTIVE screen reads too, not
                // just the vitals: otherwise a tactical screen sits on the
                // frame from before the restart until the player presses `r`.
                // The replacement keyframe replaces the held frame and the
                // object-change rule takes care of the ring.
                let screen = self.screen_queries();
                self.note_map_ask(&screen, now);
                self.market.note_asks(&screen);
                queries.extend(screen);
                // **16b cut B.2**: the cockpit is asked again from EVERY screen,
                // not only from screen 0 (whose `on_enter` above already names
                // it), where the server publishes it — the test `entry_queries`
                // makes, and the web's hello pass does on every hello. A pilot
                // who is no longer seated is answered the cleared frame, which
                // ends the seat. This is the PARITY seam with the web, and it
                // runs only when a hello actually arrives: production SSH is
                // never handed one (`entry_queries`), and a session that rides
                // a world restart behind the gateway gets no new hello on
                // either client (the gateway's late `ToGateway::Hello` only
                // refreshes its own manifest cache). What ends a dead seat
                // there is the unseated answer to the timer heal's map ask —
                // the `ARENA_MAP_FEED` arm of `Panel` above re-asks the cockpit.
                let cockpit_published =
                    self.manifest.panels.is_empty() || manifest_has(&self.manifest, COCKPIT_FEED);
                if cockpit_published && self.active != COCKPIT_SCREEN {
                    queries.push((COCKPIT_FEED.to_string(), empty()));
                }
                // **16b cut I.2**: the re-hydrate of an open picture. The world
                // behind the hello may be a new one, so the held document is not
                // trusted: it is forgotten with its outstanding ask, and asked
                // once more — the one place besides the open and `p` that asks
                // it — and the ground under its latch. An `available: false`
                // answer (the cursor died with the old world) then closes the
                // picture instead of asking again.
                if let Some(picture) = self.picture {
                    if picture.live {
                        // 16b cut I.4: a live picture is re-asked, not
                        // forgotten — the answer is the picture again, or
                        // `watching: false`, which closes it.
                        self.live_asked_at = Some(now);
                        queries.push((OBSERVER_FEED.to_string(), empty()));
                    } else {
                        self.panels.forget(REPLAY_FEED);
                        self.replay_asked_at = None;
                    }
                    let asks = self.picture_asks(&queries, now);
                    queries.extend(asks);
                }
            }
            OutputEvent::SessionInfo { character, .. } => {
                // SessionInfo is an attachment boundary even when labels match.
                self.workshop.reset();
                self.market.reset();
                self.port_feeds.clear();
                self.avatar_modal.reset();
                self.port_walk.observe_avatar_tints(None, HashMap::new());
                self.chat_offers.clear();
                self.known_offer_actors.clear();
                self.manifest.character = Some(sanitize(&character.name));
            }
            OutputEvent::Resumed { .. } => {
                self.workshop.reset();
                self.market.reset();
                self.avatar_modal.reset();
                self.port_walk.observe_avatar_tints(None, HashMap::new());
                self.chat_offers.clear();
                self.known_offer_actors.clear();
                // The mode resets on a resume (D-I-17). A pending request is
                // gone server-side after a full re-attach (I10 is RAM-only),
                // and its id may be reminted, so drop the overlay too.
                //
                // This is the WEB pump's seam, kept here for parity and
                // unreachable over SSH: nothing in the tree sends `Resumed`
                // to an Ansi sink. The SSH restart seam is the `Hello` arm
                // above; the only other eviction is the deadline.
                self.leave_input(true);
                self.requests.clear();
                self.answering = None;
                return queries;
            }
            OutputEvent::Narrative { kind, actor, text } => {
                let raw_plain = sanitize(&text.to_plain_text());
                // B-60: Only extract signed HMAC offer tokens from spoken NPC speech (`Say`).
                // The room names its NPCs by id; the WHO list is a poll old, so a player who
                // just connected is not on it yet and must not pass for an NPC.
                let is_npc_say = *kind == mush_proto::NarrativeKind::Say
                    && actor
                        .as_ref()
                        .is_some_and(|a| self.is_room_npc(a.id.as_str()));
                if is_npc_say {
                    offer_extracted_for_event = fold_chat_offers_from_source(
                        &mut self.chat_offers,
                        &mut self.known_offer_actors,
                        &raw_plain,
                        actor.as_ref().map(|a| a.name.as_str()),
                        OfferSource::NpcSpeech,
                    );
                }
                let bubble_plain = if offer_extracted_for_event {
                    sanitize_chat_offer_prose(&raw_plain)
                } else {
                    raw_plain
                };
                self.port_walk.observe_narrative(
                    *kind,
                    actor.as_ref(),
                    &bubble_plain,
                    Instant::now(),
                );
                if self.pixel.kind() == PictureKind::StationWalk {
                    self.pixel.invalidate_last_sent();
                }
            }
            _ => {}
        }
        let following = self.scroll_off == 0;
        let quest_exit = if matches!(event, OutputEvent::Room(_)) {
            self.port_walk.next_quest_hop()
        } else {
            None
        };
        let step6_rig_recovery_blocked = self.port_walk.quest_mining_ore_stowed() == Some(false);
        // Wave A + B-145: strip raw HMAC tokens from visible scrollback prose ONLY when an
        // offer chip was actually extracted from this event AND a chip bar screen is active.
        let chip_bar_visible =
            self.active == ScreenId(1) || self.pixel.kind() == PictureKind::StationWalk;
        let sanitized_event: Option<OutputEvent> = if offer_extracted_for_event && chip_bar_visible
        {
            match event {
                OutputEvent::Sys(text) => {
                    let raw = text.to_plain_text();
                    let cleaned = sanitize_chat_offer_prose(&raw);
                    (cleaned != raw).then(|| OutputEvent::Sys(RichText::plain(cleaned)))
                }
                OutputEvent::Narrative { kind, actor, text } => {
                    let raw = text.to_plain_text();
                    let cleaned = sanitize_chat_offer_prose(&raw);
                    (cleaned != raw).then(|| OutputEvent::Narrative {
                        kind: *kind,
                        actor: actor.clone(),
                        text: RichText::plain(cleaned),
                    })
                }
                _ => None,
            }
        } else {
            None
        };
        let render_ev = sanitized_event.as_ref().unwrap_or(event);
        for entry in render_event_with_quest_context(
            render_ev,
            &self.caps,
            &self.theme,
            now,
            quest_exit.as_ref(),
            step6_rig_recovery_blocked,
        ) {
            self.push_entry(entry);
        }
        if following {
            self.scroll_off = 0;
        }
        queries
    }

    fn push_entry(&mut self, entry: Entry) {
        let added = entry_bytes(&entry);
        while self.scrollback.len() >= SCROLLBACK_CAP
            || (!self.scrollback.is_empty()
                && self.scrollback_bytes.saturating_add(added) > SCROLLBACK_MAX_BYTES)
        {
            if let Some(evicted) = self.scrollback.pop_front() {
                self.scrollback_bytes = self.scrollback_bytes.saturating_sub(entry_bytes(&evicted));
            }
            // A `/clear` floor is a count of hidden FRONT entries, and the
            // cap evicts from the front: the floor tracks the eviction down,
            // so it never starts hiding live text.
            let was_cleared = self.cleared;
            self.cleared = self.cleared.saturating_sub(1);
            if let Some(idx) = &mut self.scrollback_wrap {
                if was_cleared > 0 {
                    idx.cleared = self.cleared;
                } else if let Some(old_rows) = idx.counts.pop_front() {
                    idx.total_rows = idx.total_rows.saturating_sub(old_rows);
                } else {
                    self.scrollback_wrap = None;
                }
            }
        }
        if let Some(idx) = &mut self.scrollback_wrap {
            let (_, body_w) = scrollback_body_width(idx.width);
            let rows = wrap_spans_count(&entry.body, body_w);
            idx.counts.push_back(rows);
            idx.total_rows = idx.total_rows.saturating_add(rows);
        }
        self.scrollback_bytes = self.scrollback_bytes.saturating_add(added);
        self.scrollback.push_back(entry);
    }

    // ---- narrative history (interface plan I12) ---------------------------

    /// Ask the gateway for the next older page of this viewer's own scene
    /// history. One page is in flight at a time, and the latch AGES: a
    /// throttled `narrative.backlog` is dropped by the bridge without any
    /// reply, so a permanent in-flight flag would wedge history for the rest
    /// of the connection. Read-only, so it never stamps idle (D-I-3).
    fn request_backlog(&mut self, r: &mut InputResult) {
        debug_assert!(self.cleared == 0 || !self.backlog_more);
        if !self.backlog_more {
            return;
        }
        let now = self.now();
        if let Some(armed) = self.backlog_pending
            && (0..BACKLOG_LATCH_S).contains(&now.saturating_sub(armed))
        {
            return;
        }
        if !r.can_push_op() {
            return;
        }
        self.backlog_pending = Some(now);
        r.push_query((
            "narrative.backlog".to_string(),
            serde_json::json!({ "before_seq": self.backlog_cursor, "limit": NARRATIVE_PAGE }),
        ));
    }

    /// Splice one page of history in above the live tail, oldest first.
    ///
    /// The page arrives newest-first (the ring is walked in reverse), so
    /// walking it in wire order and pushing each rendered event onto the
    /// FRONT leaves the scrollback reading oldest → newest again. Each line
    /// goes through the same [`render_event`] a live one did, so a recalled
    /// line is byte-identical to how it first appeared.
    fn apply_narrative_backlog(&mut self, data: &Value) {
        debug_assert!(self.cleared == 0 || !self.backlog_more);
        self.backlog_pending = None;
        if !self.backlog_more {
            // Nothing is being asked for any more: the server's floor, a full
            // local ring, or a `/clear` view floor. `request_backlog` refuses
            // while `backlog_more` is false and only one page is ever in
            // flight, so the only page that can arrive here is one that was
            // already on the wire when the flag went down — and prepending it
            // over a `/clear` floor (a count of hidden FRONT entries) would
            // push cleared lines back into view. Drop it.
            return;
        }
        let Some(page) = crate::backlog::parse(data) else {
            // Nothing truthful to say about a page we could not read, and no
            // cursor to advance: stop asking rather than loop on it.
            self.backlog_more = false;
            return;
        };
        if page.lines.is_empty() {
            // An empty page is TERMINAL, never an error: a session reaped
            // out from under the query answers this way, and so does a ring
            // with nothing older left in it.
            self.backlog_more = false;
            self.mark_backlog_floor(page.evicted);
            return;
        }
        // Keep only older, unseen identities. A priming page may race live
        // delivery on the same connection in either order.
        let cursor = self.backlog_cursor;
        let kept: Vec<_> = page
            .lines
            .iter()
            .filter(|l| cursor.is_none_or(|c| l.seq < c) && !self.narrative_seen.contains(&l.seq))
            .collect();
        let page_floor = page.lines.iter().map(|line| line.seq).min();
        if kept.is_empty() {
            if let Some(floor) = page_floor
                && cursor.is_none_or(|c| floor < c)
            {
                self.backlog_cursor = Some(floor);
                self.backlog_more = page.more;
                self.mark_backlog_floor(page.evicted);
            }
            // A page wholly covered by live delivery still advances the cursor.
            // A genuinely stale page cannot move it backward.
            return;
        }
        // Never evict the live tail. `push_entry` pops the FRONT at the cap,
        // so a prepend that ran past it would have to pop the BACK — live
        // scene text. Keep the NEWEST lines that fit instead and stop asking,
        // or the same page is re-fetched on every scroll to the top forever.
        let mut oldest_pushed: Option<u64> = None;
        let mut truncated = false;
        for line in kept {
            let ev = OutputEvent::Narrative {
                kind: line.kind,
                actor: line.actor.clone(),
                text: line.text.clone(),
            };
            // `Envelope.ts` is Unix MILLISECONDS; `Entry.at` is seconds.
            let entries = render_event(&ev, &self.caps, &self.theme, line.ts / 1000);
            let entries_bytes: usize = entries.iter().map(entry_bytes).sum();
            if self.scrollback.len() + entries.len() > SCROLLBACK_CAP
                || self.scrollback_bytes.saturating_add(entries_bytes) > SCROLLBACK_MAX_BYTES
            {
                truncated = true;
                break;
            }
            // Reversed, so a multi-row event keeps its own row order.
            for entry in entries.into_iter().rev() {
                self.scrollback_bytes = self.scrollback_bytes.saturating_add(entry_bytes(&entry));
                self.scrollback.push_front(entry);
            }
            self.scrollback_wrap = None;
            self.narrative_seen.insert(line.seq);
            while self.narrative_seen.len() > SCROLLBACK_CAP {
                self.narrative_seen.pop_first();
            }
            oldest_pushed = Some(line.seq);
        }
        self.backlog_cursor =
            if truncated { oldest_pushed } else { page_floor }.or(self.backlog_cursor);
        if truncated {
            // The local ring is the floor here, not the server's buffer, so
            // no marker: it would say something untrue about the world.
            self.backlog_more = false;
            self.backlog_floored = true;
            if oldest_pushed.is_none() {
                // The cut fell before the page's FIRST line, so nothing at
                // all was painted. Say why, as a client line: a gesture that
                // silently does nothing reads as a broken key. `/clear` is
                // not the remedy any more — it hides the ring, it does not
                // empty it — so name the one that is.
                self.push_local_line(
                    "The scrollback is full; nothing older fits. \
                     @notui then @tui starts a fresh one.",
                );
            }
            return;
        }
        self.backlog_more = page.more;
        if !page.more {
            self.mark_backlog_floor(page.evicted);
        }
        // `scroll_off` is measured up from the TAIL, so a prepend does not
        // move the reader and nothing here touches it (no `prependGen`).
    }

    /// One dim line at the very top saying why nothing older will appear.
    fn mark_backlog_floor(&mut self, evicted: bool) {
        if self.backlog_floored || self.scrollback.len() >= SCROLLBACK_CAP {
            return;
        }
        let dash = if self.caps.utf8 { "\u{2014}" } else { "--" };
        let what = if evicted {
            "older history has rolled off the server's buffer"
        } else {
            "no older history"
        };
        let entry = Entry {
            gutter: None,
            body: vec![dim_span_owned(&format!("{dash} {what} {dash}"))],
            at: self.now(),
        };
        let added = entry_bytes(&entry);
        if self.scrollback_bytes.saturating_add(added) > SCROLLBACK_MAX_BYTES {
            return;
        }
        self.backlog_floored = true;
        self.scrollback_bytes = self.scrollback_bytes.saturating_add(added);
        self.scrollback.push_front(entry);
        self.scrollback_wrap = None;
    }

    // ---- server-initiated asks (interface plan I10) -----------------------

    /// Drop asks whose deadline has passed, front first; `true` if any went.
    ///
    /// The engine removes an expired request and emits NOTHING to the
    /// subject, so the clock is all a client has. Without this a dead front
    /// ask blocks every later one for the rest of the connection: the player
    /// answers a request the engine has already dropped (silently discarded
    /// server-side) and only then sees the next. Only the front is popped —
    /// one further back is evicted when it reaches the front, which is the
    /// first moment it could matter.
    fn evict_expired_requests(&mut self, now_s: i64) -> bool {
        let now_ms = u64::try_from(now_s.saturating_mul(1000)).unwrap_or(0);
        let before = self.requests.len();
        while self
            .requests
            .front()
            .is_some_and(|req| req.deadline_ms.is_some_and(|d| d <= now_ms))
        {
            self.requests.pop_front();
        }
        self.requests.len() != before
    }

    fn push_local_line(&mut self, text: &str) {
        let now = self.now();
        self.push_entry(Entry {
            gutter: Some(dim_span_owned("tui")),
            body: vec![Span::styled(
                sanitize(text),
                Style::default().add_modifier(Modifier::DIM),
            )],
            at: now,
        });
    }

    fn set_commands(&mut self, data: &Value) {
        let Some(list) = data.get("commands").and_then(Value::as_array) else {
            return;
        };
        self.commands = list
            .iter()
            .filter_map(|c| {
                let name = c.get("name").and_then(Value::as_str)?;
                Some(CommandEntry {
                    name: sanitize(name),
                    usage: sanitize(c.get("usage").and_then(Value::as_str).unwrap_or(name)),
                    summary: sanitize(c.get("summary").and_then(Value::as_str).unwrap_or("")),
                })
            })
            .collect();
    }

    fn set_aliases(&mut self, data: &Value) {
        self.channel_aliases = data
            .get("channels")
            .and_then(Value::as_array)
            .map(|chans| {
                chans
                    .iter()
                    .filter_map(|c| c.get("alias").and_then(Value::as_str))
                    .filter(|a| !a.is_empty())
                    .map(sanitize)
                    .collect()
            })
            .unwrap_or_default();
    }

    fn set_thinking(&mut self, data: &Value, now: i64) {
        let name = data
            .get("name")
            .and_then(Value::as_str)
            .map(sanitize)
            .unwrap_or_default();
        let active = data.get("active").and_then(Value::as_bool).unwrap_or(true);
        self.thinking.retain(|(n, _)| n != &name);
        if active && !name.is_empty() {
            self.thinking.push((name.clone(), now));
        }
        if !name.is_empty() {
            self.port_walk.set_npc_thinking(&name, active);
        }
    }

    // ---- keys -------------------------------------------------------------

    /// Decode a burst of raw input bytes and act on every key, enforcing
    /// per-burst key caps, debounced palette/completion runs, and local-command
    /// submission budgets (`P2-CLIENT-3`).
    pub fn feed_input(&mut self, bytes: &[u8]) -> InputResult {
        let mut result = InputResult::default();
        let mut moved = false;
        let mut budget = BurstBudget {
            defer_ui: true,
            ..BurstBudget::default()
        };
        let mut control_keys = 0usize;
        for key in self.parser.feed(bytes).into_iter().take(MAX_TUI_BURST_KEYS) {
            let is_plain_input_char = matches!(key, Key::Char(_))
                && self.mode == Mode::Input
                && !self.workshop.open
                && !self.market.form_open()
                && !(self.active == ScreenId(1) && self.port_walk.drawer_open())
                && !(self.answering.is_none() && !self.requests.is_empty())
                && !self.help;
            if !is_plain_input_char {
                if control_keys >= MAX_TUI_BURST_CONTROL_KEYS {
                    break;
                }
                control_keys += 1;
            }
            self.handle_key_with_budget(key, &mut result, &mut budget);
            // Doc 21 cut G.12b: a key that showed or hid screen 0's picture
            // owes a repaint even when a later key in the burst (a probe
            // reply's second marker) asks for none.
            moved |= std::mem::take(&mut self.pixel_moved);
        }
        self.flush_burst_ui(&mut budget, true);
        result.redraw |= moved;
        result
    }

    /// Act on one decoded key (tests drive this directly), then put screen
    /// 0's picture where the key left things (doc 21 cut G.12b,
    /// [`Self::pixel_sync`]): a digit away from 0 hides it and its helm's
    /// stop order goes out with the key's; a chat line opened over it stops
    /// a turn first.
    pub fn handle_key(&mut self, key: Key, r: &mut InputResult) {
        let mut budget = BurstBudget::default();
        self.handle_key_with_budget(key, r, &mut budget);
        self.flush_burst_ui(&mut budget, true);
    }

    /// Open the view on `kind`, or close it. The text under a picture opens at its newest line,
    /// whatever the scene was scrolled to.
    fn toggle_picture(&mut self, kind: PictureKind, now: Instant) -> bool {
        let opened = self.pixel.toggle_for(kind, now);
        if opened {
            self.scroll_off = 0;
        }
        opened
    }

    fn handle_key_with_budget(&mut self, key: Key, r: &mut InputResult, budget: &mut BurstBudget) {
        let flying = self.mode == Mode::Nav;
        let asked = r.queries.len();
        let said = r.submit.len();
        self.handle_key_inner(key, r, budget);
        for line in r.submit.get(said..).unwrap_or(&[]) {
            self.chat_offer_sent(line);
        }
        // The market's page asks a key raised (entering the screen, `r`, a
        // page key): out until their keyframes answer.
        let now = self.now();
        self.market
            .asked(r.queries.get(asked..).unwrap_or(&[]), now);
        if flying && self.mode == Mode::Input && self.pixel.is_active() {
            self.pixel.chat_opened(Instant::now());
        }
        if self.pixel_sync() {
            r.redraw = true;
            self.pixel_moved = true;
        }
        // A held step ends when the walk loses the keys: the release goes elsewhere.
        if self.mode == Mode::Input
            || !self.pixel.is_active()
            || self.pixel.kind() != PictureKind::StationWalk
        {
            self.port_walk.stop_motion();
        }
        r.extend_submits(self.pixel.take_orders());
        for notice in self.pixel.take_notices() {
            self.push_local_line(&notice);
        }
    }

    fn flush_burst_ui(&mut self, budget: &mut BurstBudget, end_of_burst: bool) {
        if budget.pending_complete {
            budget.pending_complete = false;
            if end_of_burst || !budget.defer_ui || budget.take_expensive_ui_slot() {
                self.complete();
            }
        }
        if budget.palette_dirty {
            budget.palette_dirty = false;
            if self.palette.is_some()
                && (end_of_burst || !budget.defer_ui || budget.take_expensive_ui_slot())
            {
                self.refilter_palette();
            }
        }
    }

    fn handle_key_inner(&mut self, key: Key, r: &mut InputResult, budget: &mut BurstBudget) {
        r.redraw = true;
        // Pixel cockpit spike (2026-10-21): the probe's replies are not keys
        // a person pressed; `^G` opens or closes another screen's picture;
        // while one is open it has the first say over every key but the
        // detach (the text cockpit's chat line among them, `Self::pixel_key`),
        // and screen 0's own picture passes the global keys on (G.12b).
        match key {
            Key::GraphicsOk | Key::GraphicsErr => {
                self.pixel.graphics_reply(key == Key::GraphicsOk);
                r.redraw = false;
                return;
            }
            Key::GraphicsImageErr(id) => {
                self.pixel.graphics_image_err(id);
                r.redraw = false;
                return;
            }
            Key::CellSize(cell) => {
                self.pixel.cell_size(cell);
                r.redraw = false;
                return;
            }
            Key::DeviceAttributes(da1) => {
                self.pixel.device_attributes(da1);
                r.redraw = false;
                return;
            }
            Key::KeyboardFlags(flags) => {
                self.pixel.keyboard_reply(flags);
                r.redraw = false;
                return;
            }
            // Doc 21 cut G.10: the terminal's name, for the sounds.
            Key::TermVersion(version) => {
                self.sounds.set_terminal(version.as_str());
                r.redraw = false;
                return;
            }
            Key::Mouse(ev) => {
                self.handle_mouse(ev, r);
                return;
            }
            // Only an offer the player can see: the bar is not on every screen.
            Key::Ctrl('y')
                if self.last_offer_bar_hits.is_some()
                    && self.mode == Mode::Nav
                    && !self.has_modal_overlay()
                    && !self.port_walk.drawer_open() =>
            {
                // B-60: Ctrl+Y never binds to a secondary/decline chip (e.g. +quest/decline).
                if let Some(idx) = self.chat_offers.iter().position(|o| !o.is_secondary) {
                    self.fill_from_chat_offer(idx);
                }
                return;
            }
            Key::Alt('X') if !self.chat_offers.is_empty() && !self.desk_open() => {
                // B-145: use uppercase Alt+Shift+X so lowercase Alt+x stays bound to screen keys.
                self.dismiss_chat_offers();
                return;
            }
            Key::Ctrl('g') if !self.desk_open() => {
                // `SSH-M-06`: cancel any active inline hull rename before toggling the viewport so
                // keystrokes are not left trapped in the edit buffer after opening/closing `^G`.
                self.port_walk.cancel_hull_edit();
                // Doc 21 cut G.5b: the picture is the screen's — the orbital
                // view on the chart screen. The view opens flying: a line being
                // typed is kept as the draft its chat line brings back.
                // Doc 21 cut G.8: and the replay on screen 0 while a replay
                // (not a live picture) is its layout, opened at the panes'
                // keyframe.
                // Doc 21 cut G.12b: the cockpit is screen 0's own rendering, no
                // longer `^G`'s; elsewhere the key does nothing.
                let kind = if self.active == CHART_SCREEN {
                    match self.pixel.kind() {
                        PictureKind::Chart
                        | PictureKind::Holotank
                        | PictureKind::SpaceCockpit
                        | PictureKind::Docking => self.pixel.kind(),
                        _ => PictureKind::Chart,
                    }
                } else if self.active == super::screen::DAMAGE_SCREEN {
                    // Doc 21 cut G.6a: the armour doll as a page.
                    PictureKind::Doll
                } else if self.picture_layout() && self.picture.is_some() {
                    PictureKind::Replay
                } else if self.active == ScreenId(1) && self.room.is_some() {
                    if self.port_walk.seated_at_helm() {
                        match self.pixel.kind() {
                            PictureKind::Chart
                            | PictureKind::Holotank
                            | PictureKind::SpaceCockpit
                            | PictureKind::Docking => self.pixel.kind(),
                            _ => PictureKind::SpaceCockpit,
                        }
                    } else {
                        PictureKind::StationWalk
                    }
                } else {
                    r.redraw = false;
                    return;
                };
                let now = Instant::now();
                let opened = self.toggle_picture(kind, now);
                if opened && kind == PictureKind::Replay {
                    self.pixel_replay_follow(true);
                }
                if opened
                    && matches!(
                        kind,
                        PictureKind::SpaceCockpit | PictureKind::Holotank | PictureKind::Docking
                    )
                {
                    for f in [
                        mush_pixel::space_cockpit::SPACE_COCKPIT_FEED,
                        mush_pixel::holotank::SPACE_HOLOTANK_FEED,
                    ] {
                        if self.manifest.panels.is_empty() || manifest_has(&self.manifest, f) {
                            r.push_query((f.to_string(), Value::Object(serde_json::Map::new())));
                        }
                    }
                }
                if opened && kind == PictureKind::StationWalk {
                    let mut queries = Vec::new();
                    self.port_walk
                        .ensure_queries(&self.manifest.panels, &mut queries, now);
                    r.extend_queries(queries);
                }
                if opened && self.mode == Mode::Input {
                    self.leave_input(true);
                }
                r.extend_submits(self.pixel.take_orders());
                r.extend_submits(self.port_walk.take_orders());
                self.pixel_chart_ask_burst(r);
                return;
            }
            _ if self.pixel.is_active() && key != Key::Ctrl(']') => {
                if self.pixel_key(key, r, budget) {
                    return;
                }
            }
            // A held key's repeat or release that outlived the view.
            Key::Repeat(_) | Key::Release(_) | Key::CharRepeat(_) | Key::CharRelease(_) => {
                r.redraw = false;
                return;
            }
            _ => {}
        }
        if key != Key::Ctrl(']')
            && self.workshop.open
            && self.requests.is_empty()
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            let cockpit = self
                .panels
                .get(COCKPIT_FEED)
                .filter(|_| self.workshop.flight_current);
            let prefill = self.workshop.key_with_flight(key, cockpit);
            if let Some(command) = prefill {
                self.enter_input(Some(command));
            }
            r.extend_invokes(self.workshop.take_invokes());
            return;
        }
        // 17g cut C3b: an open market or action form owns the keys, as the
        // workshop does (the detach still detaches): Esc closes it, and Enter
        // inside it is the only key that sends — one typed request.
        if key != Key::Ctrl(']')
            && self.market.form_open()
            && self.requests.is_empty()
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            self.market.key(key);
            r.extend_invokes(self.market.take_invokes());
            r.extend_queries(self.market.take_queries());
            return;
        }
        if key != Key::Ctrl(']')
            && self.active == ScreenId(1)
            && self.port_walk.drawer_open()
            && self.caps.width >= FLOOR_COLS
            && self.caps.height >= MIN_CHROME_ROWS
            && self.requests.is_empty()
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            let out =
                self.port_walk
                    .handle_key(key, false, false, &self.manifest.panels, Instant::now());
            for cmd in out.commands {
                self.submit_ui_command(cmd, r);
            }
            r.extend_submits(self.port_walk.take_orders());
            r.extend_queries(out.queries);
            if let Some((npc_id, npc_name)) = out.open_quest_for_npc {
                self.port_walk.stop_motion();
                self.quests_overlay
                    .open_for_npc(&self.quests_snap, &npc_id, &npc_name);
                if self.manifest.panels.iter().any(|p| p == QUESTS_FEED) {
                    r.push_query((QUESTS_FEED.to_string(), Value::Null));
                }
            }
            if let Some(prefill) = out.prefill_input {
                self.line.set(&prefill);
                self.mode = Mode::Input;
            }
            return;
        }
        if key != Key::Ctrl(']')
            && self.desk_open()
            && self.requests.is_empty()
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            self.desk_key(key, r);
            return;
        }
        match key {
            Key::Ctrl(']') => {
                r.detach = true;
                return;
            }
            Key::Ctrl('t') if self.active == ScreenId(1) => {
                let mut queries = Vec::new();
                self.port_walk.toggle_contextual_drawer(
                    &self.manifest.panels,
                    &mut queries,
                    Instant::now(),
                );
                r.extend_queries(queries);
                r.extend_submits(self.port_walk.take_orders());
                return;
            }
            Key::Ctrl('k') => {
                self.toggle_palette(budget);
                return;
            }
            Key::Ctrl('p') => {
                self.sticky = self.sticky.next();
                return;
            }
            Key::Ctrl('n') => {
                self.next_channel();
                return;
            }
            Key::Ctrl('r') => {
                // I6: the roll builder is the line — `+roll ` ready, Tab
                // completing the sheet's traits inside it.
                self.enter_input(Some("+roll ".to_string()));
                return;
            }
            Key::Ctrl('o') => {
                self.toggle_channel_pane();
                return;
            }
            Key::F(n) if (1..=9).contains(&n) => {
                self.switch_screen(n, r);
                return;
            }
            _ => {}
        }
        // The overlay owns the keyboard while an ask is showing — but not
        // while the box is capturing a free-text answer to one (I10): the
        // next ask waits its turn rather than eating what is being typed
        // (which is also why the eviction below runs only when the overlay
        // has the keys — it must never swallow a typed character).
        if self.answering.is_none() && !self.requests.is_empty() {
            // A dead ask never eats a key and never hides the ones behind it.
            // The keystroke that finds one is SPENT on the eviction: the ask
            // underneath is drawn before it can be answered by a player who
            // has not seen it yet.
            if self.evict_expired_requests(self.now()) {
                return;
            }
            self.request_key(key, r);
            return;
        }
        if self.quests_overlay.open
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            let cur_port = self.current_quest_port_owned();
            let stowage = self.port_walk.quest_stowage_telemetry();
            match self.quests_overlay.handle_key_full(
                key,
                &self.quests_snap,
                cur_port.as_deref(),
                stowage.as_ref(),
            ) {
                QuestOverlayAction::None | QuestOverlayAction::Close => {}
                QuestOverlayAction::Prefill(cmd) => {
                    self.mode = Mode::Input;
                    self.line.set(&cmd);
                }
                QuestOverlayAction::Submit(cmd) => {
                    r.push_submit(cmd);
                    if self.manifest.panels.iter().any(|p| p == QUESTS_FEED) {
                        r.push_query((QUESTS_FEED.to_string(), Value::Null));
                    }
                }
            }
            self.sync_port_walk_quest_state();
            return;
        }
        if key == Key::F(10) && self.answering.is_none() && self.input_mode == InputMode::Normal {
            self.open_workshop(r);
            return;
        }
        if key == Key::F(11) && self.answering.is_none() && self.input_mode == InputMode::Normal {
            self.open_quests(r);
            return;
        }
        if key == Key::F(12) && self.answering.is_none() && self.input_mode == InputMode::Normal {
            self.open_world_desk(r);
            return;
        }
        if key == Key::Ctrl('b')
            && self.mode == Mode::Nav
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            self.open_squad_desk(r);
            return;
        }
        if key == Key::Ctrl('f')
            && self.mode == Mode::Nav
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            self.open_avatar_modal(r);
            return;
        }
        if self.help {
            if matches!(
                key,
                Key::Esc | Key::Char('?') | Key::Alt('?') | Key::Char('q')
            ) {
                self.help = false;
            }
            return;
        }
        match self.mode {
            Mode::Nav => self.nav_key(key, r, budget),
            Mode::Input => self.input_key(key, r, budget),
        }
    }

    /// Whether the World Affairs desk, the Squad desk or the avatar editor is open.
    fn desk_open(&self) -> bool {
        self.world_desk.open || self.squad_desk.open || self.avatar_modal.open
    }

    /// A key while a desk is open: the key that opened it closes it, and every other key is the
    /// desk's own, so none acts behind it.
    fn desk_key(&mut self, key: Key, r: &mut InputResult) {
        if self.avatar_modal.open {
            let key = if key == Key::Ctrl('f') { Key::Esc } else { key };
            let out = self.avatar_modal.handle_key(key);
            for cmd in out.commands {
                self.submit_ui_command(cmd, r);
            }
            if let Some(msg) = out.close_notice {
                self.push_local_line(&msg);
            }
            if let Some(command) = out.prefill_input {
                self.fill_with_command(command);
            }
            self.port_walk.observe_avatar_tints(
                self.avatar_modal.self_tint_hex(),
                self.avatar_modal.room_tints(),
            );
            return;
        }
        let (queries, commands, prefill) = if self.world_desk.open {
            if key == Key::F(12) {
                self.world_desk.close();
                return;
            }
            let out = self.world_desk.handle_key(key);
            (out.silent_queries, out.commands, out.prefill_input)
        } else {
            if key == Key::Ctrl('b') {
                self.squad_desk.close();
                return;
            }
            let out = self.squad_desk.handle_key(key);
            (out.silent_queries, out.commands, out.prefill_input)
        };
        for cmd in queries.into_iter().chain(commands) {
            self.submit_ui_command(cmd, r);
        }
        if let Some(prefill) = prefill {
            self.mode = Mode::Input;
            self.line.set(&prefill);
        }
    }

    /// A key while the pixel view is open (the text cockpit, 2026-10-22).
    ///
    /// The chat line owns the keys while it is open, as the input box does
    /// (typing never steers): Enter sends the line as typed and goes back to
    /// flying, Esc goes back keeping the draft. A held arrow's repeats move
    /// the line's cursor and its release is nothing; Alt keys, which would
    /// act on a screen the view hides, and the command palette are not
    /// offered here.
    ///
    /// Flying, Enter opens the line (with the draft Esc kept), stopping a
    /// turn in progress first; every other key is offered to the view (doc 21
    /// cut G.4: its helm orders go to the world as the lines a pilot would
    /// type, `HEADING <deg>`). **Doc 21 cut G.12b**: the cockpit picture
    /// passes the global keys back (answered `false`, and the app acts on
    /// them as on every screen), and `F1` … `F6` open the line with an
    /// `ORDER` ready, which Esc drops. Whether the key was spent here.
    fn pixel_key(&mut self, key: Key, r: &mut InputResult, budget: &mut BurstBudget) -> bool {
        if self.mode == Mode::Input {
            match key {
                Key::Repeat(arrow) => {
                    let key = match arrow {
                        Arrow::Up => Key::Up,
                        Arrow::Down => Key::Down,
                        Arrow::Left => Key::Left,
                        Arrow::Right => Key::Right,
                    };
                    self.input_key(key, r, budget);
                }
                // A held letter's repeats type it again (doc 21 cut G.12,
                // `W-G12-1`); its release is nothing.
                Key::CharRepeat(c) => self.input_key(Key::Char(c), r, budget),
                Key::Release(_) | Key::CharRelease(_) | Key::Alt(_) => r.redraw = false,
                Key::Esc if self.order_prefill => self.leave_input(false),
                Key::Enter => {
                    self.input_key(key, r, budget);
                    if self.mode == Mode::Input {
                        self.leave_input(false);
                    }
                }
                _ => self.input_key(key, r, budget),
            }
            self.palette = None;
            budget.palette_dirty = false;
            return true;
        }
        if self.quests_overlay.open
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            let cur_port = self.current_quest_port_owned();
            let stowage = self.port_walk.quest_stowage_telemetry();
            match self.quests_overlay.handle_key_full(
                key,
                &self.quests_snap,
                cur_port.as_deref(),
                stowage.as_ref(),
            ) {
                QuestOverlayAction::None | QuestOverlayAction::Close => {}
                QuestOverlayAction::Prefill(cmd) => {
                    self.mode = Mode::Input;
                    self.line.set(&cmd);
                }
                QuestOverlayAction::Submit(cmd) => {
                    r.push_submit(cmd);
                    if self.manifest.panels.iter().any(|p| p == QUESTS_FEED) {
                        r.push_query((QUESTS_FEED.to_string(), Value::Null));
                    }
                }
            }
            self.sync_port_walk_quest_state();
            if self.pixel.kind() == PictureKind::StationWalk {
                self.pixel.invalidate_last_sent();
            }
            return true;
        }
        if self.pixel.kind() == PictureKind::StationWalk && self.port_walk.drawer_open() {
            let out = self.port_walk.handle_key(
                key,
                self.pixel.keyboard_pushed(),
                self.pixel.letters_held(),
                &self.manifest.panels,
                Instant::now(),
            );
            for cmd in out.commands {
                self.submit_ui_command(cmd, r);
            }
            r.extend_submits(self.port_walk.take_orders());
            r.extend_queries(out.queries);
            if let Some((npc_id, npc_name)) = out.open_quest_for_npc {
                self.port_walk.stop_motion();
                self.quests_overlay
                    .open_for_npc(&self.quests_snap, &npc_id, &npc_name);
                if self.manifest.panels.iter().any(|p| p == QUESTS_FEED) {
                    r.push_query((QUESTS_FEED.to_string(), Value::Null));
                }
            }
            if let Some(prefill) = out.prefill_input {
                self.port_walk.stop_motion();
                self.line.set(&prefill);
                self.mode = Mode::Input;
            }
            self.pixel.invalidate_last_sent();
            return true;
        }
        if key == Key::Enter {
            self.port_walk.stop_motion();
            self.pixel.chat_opened(Instant::now());
            r.extend_submits(self.pixel.take_orders());
            r.extend_submits(self.port_walk.take_orders());
            self.mode = Mode::Input;
            match self.draft.take() {
                Some(draft) => self.line.set(&draft),
                None => self.line.clear(),
            }
            return true;
        }
        if self.pixel.kind() == PictureKind::StationWalk {
            if key == Key::Ctrl('t') {
                let mut queries = Vec::new();
                self.port_walk.toggle_contextual_drawer(
                    &self.manifest.panels,
                    &mut queries,
                    Instant::now(),
                );
                r.extend_queries(queries);
                return true;
            }
            if let Key::Char(c) = key
                && let Some(slot) = action_bar::shift_digit_to_slot(c)
                && self.trigger_context_action_slot(slot, r)
            {
                return true;
            }
            let out = self.port_walk.handle_key(
                key,
                self.pixel.keyboard_pushed(),
                self.pixel.letters_held(),
                &self.manifest.panels,
                Instant::now(),
            );
            for cmd in out.commands {
                self.submit_ui_command(cmd, r);
            }
            r.extend_submits(self.port_walk.take_orders());
            r.extend_queries(out.queries);
            if let Some((npc_id, npc_name)) = out.open_quest_for_npc {
                self.port_walk.stop_motion();
                self.quests_overlay
                    .open_for_npc(&self.quests_snap, &npc_id, &npc_name);
                if self.manifest.panels.iter().any(|p| p == QUESTS_FEED) {
                    r.push_query((QUESTS_FEED.to_string(), Value::Null));
                }
                self.pixel.invalidate_last_sent();
                return true;
            }
            if let Some(prefill) = out.prefill_input {
                self.port_walk.stop_motion();
                self.line.set(&prefill);
                self.mode = Mode::Input;
                self.pixel.invalidate_last_sent();
                return true;
            }
            if out.enter_helm_cockpit {
                self.pixel.switch_kind_live(PictureKind::SpaceCockpit);
                return true;
            }
            if out.close_pixel_view {
                self.pixel.hide();
                return true;
            }
            if out.consumed {
                self.pixel.invalidate_last_sent();
                return true;
            }
        }
        if matches!(
            self.pixel.kind(),
            PictureKind::SpaceCockpit
                | PictureKind::Holotank
                | PictureKind::Docking
                | PictureKind::Chart
        ) && self.active == ScreenId(1)
            && self.port_walk.seated_at_helm()
            && (key == Key::Esc
                || (self.pixel.kind() != PictureKind::Docking
                    && matches!(key, Key::Char('q' | 'Q'))))
        {
            // `SSH-C-05`: in 6-DOF `Docking`, `q` must reach `pixel.key()` for Roll CCW;
            // only `Esc` stands up from Docking. Standing up notifies the server via
            // `+helm/station off`.
            self.port_walk.set_seated_at_helm(false);
            r.push_submit("+helm/station off".to_string());
            self.pixel.switch_kind_live(PictureKind::StationWalk);
            return true;
        }
        if self.pixel.kind() == PictureKind::Replay && self.pixel_replay_key(key, r) {
            return true;
        }
        // Wave CO: pressing `L` in Space views copies the Space Engagement Log via OSC 52.
        if matches!(
            self.pixel.kind(),
            PictureKind::SpaceCockpit | PictureKind::Holotank
        ) && key == Key::Char('L')
        {
            let export = self.space_log.format_export();
            self.queue_osc52_copy(&export, "Copied space engagement log to clipboard.");
            return true;
        }
        // Wave AP / CK: pressing `W` while Ground Hull Wrecked copies the
        // post-combat debrief summary directly to host clipboard via OSC 52.
        if self.pixel.kind() == PictureKind::Cockpit
            && key == Key::Char('W')
            && let Some(cockpit) = self.panels.get(COCKPIT_FEED)
            && super::ground_tactics::is_ground_wrecked(cockpit)
        {
            let report = super::ground_tactics::format_ground_wreck_debrief(cockpit);
            self.queue_osc52_copy(&report, "Copied ground wreck debrief to clipboard.");
            return true;
        }
        if let Key::Char(c) = key
            && let Some(slot) = action_bar::shift_digit_to_slot(c)
        {
            let reserve_arena_weapon = self.pixel.kind() == PictureKind::Cockpit && slot <= 4;
            if !reserve_arena_weapon && self.trigger_context_action_slot(slot, r) {
                return true;
            }
        }
        let used = self.pixel.key(key, Instant::now());
        r.extend_submits(self.pixel.take_orders());
        self.pixel_chart_ask_burst(r);
        match used {
            KeyUse::Used => true,
            KeyUse::Passed => false,
            KeyUse::Prefill(line) => {
                self.pixel.chat_opened(Instant::now());
                r.extend_submits(self.pixel.take_orders());
                self.enter_input(Some(line));
                self.order_prefill = true;
                true
            }
        }
    }

    /// **The replay picture's keys that need the document** (doc 21 cut G.8,
    /// Wave 216, Waves AB/DC/DI/CS/HR/KQ): `,`/`.` step keyframes, `[`/`]` move
    /// ten seconds, `n`/`N` jump combat highlights, `w`/`W` jump wrecks, `g`/`G`
    /// focus Top Gun, `Tab`/`BackTab`/`u` cycle focus (in both Replay and Live
    /// Observer), `C` copies the After-Action Report via OSC 52, and `x` closes.
    fn pixel_replay_key(&mut self, key: Key, r: &mut InputResult) -> bool {
        let Some(picture) = self.picture else {
            return false;
        };
        // Live Observer supports focus cycling (`u`/`Tab`/`BackTab`) and closing (`x`).
        if picture.live {
            match key {
                Key::Char('u') | Key::Tab | Key::BackTab => {
                    self.local_action(LocalAction::PictureFocus, r);
                }
                _ => return false,
            }
            return true;
        }
        let doc_meta = self.replay_document(picture.match_id).map(|doc| {
            let times: Vec<i64> = (0..doc.keyframe_count())
                .map(|i| doc.keyframe_t(i))
                .collect();
            let end_ms = doc.end_ms();
            let t = self.pixel.replay().t_ms;
            let prev_hl = doc.adjacent_highlight_ms(t, -1);
            let next_hl = doc.adjacent_highlight_ms(t, 1);
            let prev_wreck = doc.adjacent_wreck_ms(t, -1);
            let next_wreck = doc.adjacent_wreck_ms(t, 1);
            let top_gun_idx = doc.scorecard().top_gun.map(|(i, _, _, _)| i);
            let aar = doc.format_after_action_report();
            (
                times,
                end_ms,
                prev_hl,
                next_hl,
                prev_wreck,
                next_wreck,
                top_gun_idx,
                aar,
            )
        });
        let Some((times, end_ms, prev_hl, next_hl, prev_wreck, next_wreck, top_gun_idx, aar)) =
            doc_meta
        else {
            return false;
        };
        let t = self.pixel.replay().t_ms;
        let has_timeline = end_ms > 0;
        match key {
            Key::Char(',') | Key::Char('.') if has_timeline => {
                let at = if key == Key::Char(',') {
                    times.iter().rposition(|k| *k < t).unwrap_or(0)
                } else {
                    times
                        .iter()
                        .position(|k| *k > t)
                        .unwrap_or(times.len().saturating_sub(1))
                };
                if let Some(kt) = times.get(at) {
                    self.pixel.replay_seek(*kt);
                }
                if let Some(p) = self.picture.as_mut() {
                    p.at = at;
                }
            }
            Key::Char('[') | Key::Char(']') if has_timeline => {
                let target = if key == Key::Char('[') {
                    t.saturating_sub(super::pixel::REPLAY_SEEK_MS)
                } else {
                    t.saturating_add(super::pixel::REPLAY_SEEK_MS)
                };
                self.pixel.replay_seek(target);
                self.pixel_replay_follow(false);
            }
            Key::Char('n') if has_timeline => {
                if let Some(ht) = next_hl {
                    self.pixel.replay_seek(ht);
                    self.pixel_replay_follow(false);
                }
            }
            Key::Char('N') if has_timeline => {
                if let Some(ht) = prev_hl {
                    self.pixel.replay_seek(ht);
                    self.pixel_replay_follow(false);
                }
            }
            Key::Char('w') if has_timeline => {
                if let Some(wt) = next_wreck {
                    self.pixel.replay_seek(wt);
                    self.pixel_replay_follow(false);
                }
            }
            Key::Char('W') if has_timeline => {
                if let Some(wt) = prev_wreck {
                    self.pixel.replay_seek(wt);
                    self.pixel_replay_follow(false);
                }
            }
            Key::Char('g' | 'G') => {
                if let Some(idx) = top_gun_idx
                    && let Ok(f) = u16::try_from(idx)
                    && let Some(p) = self.picture.as_mut()
                {
                    p.focus = f;
                    self.pixel.invalidate_last_sent();
                }
            }
            Key::Char('C') => {
                self.queue_osc52_copy(&aar, "Copied replay After-Action Report to clipboard.");
            }
            Key::Char('u') | Key::Tab => self.local_action(LocalAction::PictureFocus, r),
            Key::Char('x') => self.local_action(LocalAction::PictureClose, r),
            _ => return false,
        }
        true
    }

    /// **The replay picture follows the document** (doc 21 cut G.8): the
    /// cursor kept inside the match the held document ends at, and the
    /// panes put on the keyframe at or before the cursor — or, `seek`, the
    /// cursor put on the panes' keyframe (the picture opening).
    fn pixel_replay_follow(&mut self, seek: bool) {
        if self.pixel.kind() != PictureKind::Replay || !self.pixel.is_active() {
            return;
        }
        let Some(picture) = self.picture.filter(|p| !p.live) else {
            return;
        };
        let Some((end, times)) = self.replay_document(picture.match_id).map(|doc| {
            let times: Vec<i64> = (0..doc.keyframe_count())
                .map(|i| doc.keyframe_t(i))
                .collect();
            (doc.end_ms().max(times.last().copied().unwrap_or(0)), times)
        }) else {
            return;
        };
        self.pixel.replay_set_end(end);
        if seek {
            if let Some(kt) = times.get(picture.at) {
                self.pixel.replay_seek(*kt);
            }
            return;
        }
        let t = self.pixel.replay().t_ms;
        let at = times.iter().rposition(|k| *k <= t).unwrap_or(0);
        if let Some(p) = self.picture.as_mut() {
            p.at = at;
        }
    }

    /// Ask for the chart again when an open chart picture is due (doc 21 cut
    /// G.5b): on opening, on `r`, and every minute while it is open.
    fn pixel_chart_ask(&mut self, queries: &mut Vec<(String, Value)>) {
        if self.pixel.chart_refresh_due(Instant::now()) {
            queries.push((
                CHART_FEED.to_string(),
                Value::Object(serde_json::Map::new()),
            ));
        }
    }

    fn pixel_chart_ask_burst(&mut self, r: &mut InputResult) {
        if r.can_push_op() && self.pixel.chart_refresh_due(Instant::now()) {
            r.push_query((
                CHART_FEED.to_string(),
                Value::Object(serde_json::Map::new()),
            ));
        }
    }

    /// Invocations queued by a response (for example authoritative read after edit),
    /// the workshop's and (17g cut C3b) the market desk's.
    pub fn take_invokes(&mut self) -> Vec<(u64, mush_proto::InvokeRequest)> {
        let mut invokes = self.workshop.take_invokes();
        invokes.extend(self.market.take_invokes());
        invokes
    }

    fn open_workshop(&mut self, r: &mut InputResult) {
        self.palette = None;
        self.help = false;
        self.workshop.show();
        r.extend_invokes(self.workshop.take_invokes());
    }

    /// The palette's docking orders: the docking picture's own key while it flies the bow, else
    /// the order by name, which a terminal without pictures can send too (B-139).
    fn docking_order(&mut self, key: char, order: &str, r: &mut InputResult) {
        if self.pixel.is_active() && self.pixel.kind() == PictureKind::Docking {
            let _ = self.pixel.key(Key::Char(key), Instant::now());
            r.extend_submits(self.pixel.take_orders());
        } else {
            r.push_submit(format!("+helm/dock {order}"));
        }
    }

    fn open_quests(&mut self, r: &mut InputResult) {
        self.palette = None;
        self.help = false;
        self.quests_overlay.open_for(&self.quests_snap);
        if self.manifest.panels.iter().any(|p| p == QUESTS_FEED) {
            r.push_query((QUESTS_FEED.to_string(), Value::Null));
        }
    }

    fn open_world_desk(&mut self, r: &mut InputResult) {
        self.palette = None;
        self.help = false;
        self.squad_desk.close();
        self.avatar_modal.close_modal();
        if self.world_desk.open {
            self.world_desk.close();
        } else {
            let queries = self
                .world_desk
                .open_on(super::world_desk::WorldDeskTab::Factions);
            for q in queries {
                self.submit_ui_command(q, r);
            }
        }
    }

    fn open_squad_desk(&mut self, r: &mut InputResult) {
        self.palette = None;
        self.help = false;
        self.world_desk.close();
        self.avatar_modal.close_modal();
        if self.squad_desk.open {
            self.squad_desk.close();
        } else {
            let queries = self
                .squad_desk
                .open_on(super::squad_desk::SquadDeskTab::Party);
            for q in queries {
                self.submit_ui_command(q, r);
            }
        }
    }

    fn open_avatar_modal(&mut self, r: &mut InputResult) {
        self.palette = None;
        self.help = false;
        self.world_desk.close();
        self.squad_desk.close();
        if self.avatar_modal.open {
            self.avatar_modal.close_modal();
        } else {
            self.avatar_modal.open_modal();
            if self
                .manifest
                .panels
                .iter()
                .any(|p| p == super::avatar_modal::AVATAR_FEED)
            {
                r.push_query((
                    crate::tui::avatar_modal::AVATAR_FEED.to_string(),
                    Value::Object(serde_json::Map::new()),
                ));
            }
        }
    }

    /// Wave 191: Build the unified WoW-style context-swapping numbered bottom action bar (`[1]`–`[8]`)
    /// for the active gameplay stance (`Station Walk`, `Ship Deck`, `Space Helm`, `Surface Rig`, `Ground Combat`).
    #[must_use]
    pub fn context_action_bar(&self) -> Option<ContextActionBar> {
        let context = if self.pixel.shown().is_some() {
            match self.pixel.kind() {
                PictureKind::StationWalk => {
                    if self.port_walk.is_aboard_ship() {
                        Some(ActionBarContext::ShipDeck)
                    } else {
                        Some(ActionBarContext::StationWalk)
                    }
                }
                PictureKind::SpaceCockpit | PictureKind::Holotank | PictureKind::Docking => {
                    Some(ActionBarContext::SpaceHelm)
                }
                PictureKind::Cockpit => Some(ActionBarContext::GroundCombat),
                _ => None,
            }
        } else if self.active == QUARRY_SCREEN {
            Some(ActionBarContext::SurfaceRig)
        } else if self.active == COCKPIT_SCREEN
            && self
                .panels
                .get(COCKPIT_FEED)
                .is_some_and(|v| v.get("seated").and_then(Value::as_bool) != Some(false))
        {
            Some(ActionBarContext::GroundCombat)
        } else if self.active == ScreenId(1)
            && self.room.as_ref().is_some_and(|rm| {
                rm.ambient.contains_key("atlas") || rm.ambient.contains_key("tacsim")
            })
        {
            if self.port_walk.seated_at_helm() {
                Some(ActionBarContext::SpaceHelm)
            } else if self.port_walk.is_aboard_ship() {
                Some(ActionBarContext::ShipDeck)
            } else {
                Some(ActionBarContext::StationWalk)
            }
        } else {
            None
        }?;

        let tracked_key = self.quests_overlay.tracked_key.as_deref();
        let stowage = self.port_walk.quest_stowage_telemetry();
        let qm = self.quests_snap.surface_mining_status(tracked_key);
        let ore_stowed = qm
            .as_ref()
            .zip(stowage.as_ref())
            .is_some_and(|(m, st)| st.commodity_qty(&m.target_ore_slug) > 0);
        let needs_rig_recovery = qm.as_ref().is_some_and(|m| m.recover_rig && !ore_stowed);
        let quest_mining_step = qm.as_ref().and_then(|m| {
            if !m.scan_done {
                Some("scan")
            } else if !m.sound_done {
                Some("sound")
            } else if !m.mine_done {
                Some("mine")
            } else {
                None
            }
        });
        let low_supplies = self.port_walk.has_stowage_loaded()
            && (self.port_walk.stowage().reaction_kg <= 0
                || self.port_walk.stowage().stores_days <= 0);
        let dest_hint = self.port_walk.quest_dest_hint();
        let dest_port = dest_hint.map_or_else(
            || {
                if self
                    .port_walk
                    .docked_port_slug()
                    .is_some_and(|p| p.eq_ignore_ascii_case("stickney"))
                {
                    "ceres"
                } else {
                    "stickney"
                }
            },
            |h| h.port_id.as_str(),
        );
        let dest_label = dest_hint.map_or(dest_port, |h| h.port_label.as_str());
        let weapons_free = self
            .panels
            .get(COCKPIT_FEED)
            .and_then(|v| {
                v.get("weapons_free").and_then(Value::as_bool).or_else(|| {
                    v.get("fire_gate")
                        .and_then(Value::as_str)
                        .map(|g| !g.eq_ignore_ascii_case("hold"))
                })
            })
            .unwrap_or(true);

        let in_engineering = self.room.as_ref().is_some_and(|rm| {
            rm.ambient.get("tacsim").is_some_and(|t| {
                t.get("has_ship_sim")
                    .and_then(Value::as_bool)
                    .unwrap_or(false)
                    || t.get("room").and_then(Value::as_str) == Some("engineering")
            })
        });
        let in_crew = self.room.as_ref().is_some_and(|rm| {
            rm.ambient.get("tacsim").is_some_and(|t| {
                t.get("has_crew_log")
                    .and_then(Value::as_bool)
                    .unwrap_or(false)
                    || t.get("room").and_then(Value::as_str) == Some("crew")
            })
        });
        let in_hold = self.room.as_ref().is_some_and(|rm| {
            rm.ambient.get("tacsim").is_some_and(|t| {
                t.get("has_hold_console")
                    .and_then(Value::as_bool)
                    .unwrap_or(false)
                    || t.get("room").and_then(Value::as_str) == Some("hold")
            })
        });
        let ship_sim_relay_s = self
            .room
            .as_ref()
            .and_then(|rm| rm.ambient.get("tacsim"))
            .and_then(|t| t.get("relay_delay_s"))
            .and_then(Value::as_u64)
            .unwrap_or(0);

        let focus_owned: Option<String> = match context {
            ActionBarContext::StationWalk => {
                if let Some(lbl) = self.port_walk.focused_label() {
                    Some(format!("Focus: {lbl}"))
                } else {
                    self.room.as_ref().map(|rm| format!("Room: {}", rm.name))
                }
            }
            ActionBarContext::ShipDeck => {
                if in_engineering {
                    if ship_sim_relay_s > 0 {
                        Some(format!("Eng Sim Bay (~{ship_sim_relay_s}s lag)"))
                    } else {
                        Some("Engineering · Combat Sim Bay".to_string())
                    }
                } else if in_crew {
                    Some("Crew Quarters · Ship Log & Board".to_string())
                } else if in_hold {
                    Some("Cargo Hold · Manifest Console".to_string())
                } else if let Some(p) = self.port_walk.docked_port_slug() {
                    Some(format!("Docked {}", p.to_ascii_uppercase()))
                } else {
                    Some("Ship Deck".to_string())
                }
            }
            ActionBarContext::SpaceHelm => Some(format!("Route -> {dest_label}")),
            ActionBarContext::SurfaceRig => {
                let rig = self.quarry_rig().unwrap_or(1);
                if needs_rig_recovery {
                    Some(format!("Rig #{rig} · Recover"))
                } else if ore_stowed {
                    Some(format!("Ore Stowed -> {dest_port}"))
                } else if self.panels.quarry().mode == QuarryMode::Ground {
                    Some(format!("Ground Chart · Rig #{rig}"))
                } else {
                    Some(format!("Surface Rig #{rig}"))
                }
            }
            ActionBarContext::GroundCombat => {
                let cockpit = self.panels.get(COCKPIT_FEED);
                let lock = cockpit
                    .and_then(|v| v.get("lock_designator"))
                    .and_then(Value::as_str);
                let range_m = cockpit
                    .and_then(|v| v.get("lock_range_m"))
                    .and_then(Value::as_i64);
                let idx_tag = cockpit
                    .and_then(super::action_bar::locked_hostile_index)
                    .filter(|&(_, total)| total > 1)
                    .map(|(i, total)| format!(" ({i}/{total})"))
                    .unwrap_or_default();
                match (lock, range_m) {
                    (Some(des), Some(rm)) => Some(format!("Lock: {des}{idx_tag} {rm}m")),
                    (Some(des), None) => Some(format!("Lock: {des}{idx_tag}")),
                    _ => Some("No Lock".to_string()),
                }
            }
        };
        let active_slot = self.last_action_bar_slot.and_then(|(s, at)| {
            (Instant::now().saturating_duration_since(at) <= std::time::Duration::from_millis(350))
                .then_some(s)
        });

        let (
            primary_weapon_badge_owned,
            primary_weapon_cooling,
            lock_badge_owned,
            next_lock_designator_owned,
            overheated,
        ) = if matches!(context, ActionBarContext::GroundCombat) {
            let cockpit = self.panels.get(COCKPIT_FEED);
            let first_wpn = cockpit
                .and_then(|v| v.get("weapons"))
                .and_then(Value::as_array)
                .and_then(|arr| arr.first());
            let (wpn_badge, wpn_cooling) = match first_wpn {
                Some(w) => {
                    let ready = w.get("ready").and_then(Value::as_bool).unwrap_or(true);
                    if ready {
                        (Some("Ready".to_string()), false)
                    } else {
                        let ms = w.get("ready_in_ms").and_then(Value::as_u64).unwrap_or(1000);
                        let sec = ms.div_ceil(1000).max(1);
                        (Some(format!("{sec}s")), true)
                    }
                }
                None => (None, false),
            };
            let lock_idx = cockpit.and_then(super::action_bar::locked_hostile_index);
            let lock_pct = cockpit
                .and_then(|v| v.get("lock_percent"))
                .and_then(Value::as_u64);
            let lock_badge = cockpit
                .and_then(|v| v.get("lock_designator"))
                .and_then(Value::as_str)
                .map(|_| match (lock_idx, lock_pct) {
                    (Some((idx, total)), Some(p)) if total > 1 => format!("{idx}/{total} · {p}%"),
                    (Some((idx, total)), None) if total > 1 => format!("{idx}/{total}"),
                    (_, Some(p)) => format!("{p}%"),
                    (_, None) => "Locked".to_string(),
                });
            // With no hostile locked, the nearest; with one locked, the next of several.
            let next_lock_des = cockpit.and_then(|frame| match lock_idx {
                None => super::ground_tactics::pick_next_hostile_designator(frame, None, 1),
                Some((_, 0..=1)) => None,
                Some(_) => {
                    super::action_bar::cycle_hostile_designator(frame, 1).map(|(des, _, _)| des)
                }
            });
            let hot = cockpit
                .and_then(|v| v.pointer("/heat/overheated"))
                .and_then(Value::as_bool)
                .unwrap_or(false);
            (wpn_badge, wpn_cooling, lock_badge, next_lock_des, hot)
        } else {
            (None, false, None, None, false)
        };

        let under_way = self
            .panels
            .get(PORT_TRADE_FEED)
            .and_then(|v| {
                v.pointer("/ship/voyage/status")
                    .or_else(|| v.pointer("/voyage/status"))
            })
            .and_then(Value::as_str)
            .is_some_and(|s| s == "under_way" || s == "departing");
        let sim_career = self.port_walk.sim_career_summary();
        let sim_career_badge_owned = sim_career.as_ref().map(|c| {
            if c.all_ace {
                "All Ace".to_string()
            } else {
                format!("{}/{}", c.cleared_drills, c.total_drills)
            }
        });
        let sim_rec_id_owned = sim_career
            .as_ref()
            .filter(|c| !c.recommended_drill_id.is_empty())
            .map(|c| c.recommended_drill_id.clone());
        let sim_rec_label_owned = sim_career
            .as_ref()
            .filter(|c| !c.recommended_action_label.is_empty())
            .map(|c| c.recommended_action_label.clone());
        let sim_rec_medal_owned = sim_career.as_ref().and_then(|c| {
            if c.recommended_action_label.starts_with("Chase ") {
                c.recommended_action_label
                    .strip_prefix("Chase ")
                    .and_then(|rest| rest.split(':').next())
                    .map(str::to_string)
            } else if c.recommended_action_label.starts_with("Defend ") {
                Some("Ace".to_string())
            } else if !c.recommended_drill_id.is_empty() {
                Some("Next".to_string())
            } else {
                None
            }
        });

        ContextActionBar::build(&ActionBarInput {
            context: Some(context),
            dest_port,
            dest_label,
            rig_slot: self.quarry_rig().unwrap_or(1),
            under_way,
            needs_rig_recovery,
            ore_stowed,
            low_supplies,
            has_local_payday: false,
            in_engineering,
            in_crew,
            in_hold,
            weapons_free,
            quarry_ground_mode: self.panels.quarry().mode == QuarryMode::Ground,
            quest_mining_step,
            focus_summary: focus_owned.as_deref(),
            active_slot,
            primary_weapon_badge: primary_weapon_badge_owned.as_deref(),
            primary_weapon_cooling,
            lock_badge: lock_badge_owned.as_deref(),
            overheated,
            sim_career_badge: sim_career_badge_owned.as_deref(),
            sim_recommended_drill_id: sim_rec_id_owned.as_deref(),
            sim_recommended_drill_label: sim_rec_label_owned.as_deref(),
            sim_recommended_next_medal: sim_rec_medal_owned.as_deref(),
            next_lock_designator: next_lock_designator_owned.as_deref(),
        })
    }

    /// Wave 194: Record active action-bar stance transitions and return any fresh stance-swap banner.
    pub fn observe_action_bar_stance(&mut self) -> Option<&str> {
        let cur = self.context_action_bar().map(|b| b.context);
        if let Some(ctx) = cur {
            if self.last_action_bar_context.is_some_and(|prev| prev != ctx) {
                self.last_stance_notice = Some(format!("Stance -> {} (Shift+1-8)", ctx.badge()));
            }
            self.last_action_bar_context = Some(ctx);
        }
        self.last_stance_notice.as_deref()
    }

    /// Wave 191: Execute or prefill a 1-based (`1..=8`) slot on the active context action bar.
    pub fn trigger_context_action_slot(&mut self, one_based: u8, r: &mut InputResult) -> bool {
        let Some(bar) = self.context_action_bar() else {
            return false;
        };
        let Some(slot) = bar.slot(one_based) else {
            return false;
        };
        let cmd = slot.command.clone();
        self.last_action_bar_slot = Some((one_based, Instant::now()));
        if self.last_action_bar_context != Some(bar.context) {
            if self.last_action_bar_context.is_some() {
                self.last_stance_notice =
                    Some(format!("Stance -> {} (Shift+1-8)", bar.context.badge()));
            }
            self.last_action_bar_context = Some(bar.context);
        }
        match cmd {
            ActionSlotCommand::Prefill(cmd) => {
                if self.pixel.shown().is_some() {
                    self.port_walk.stop_motion();
                    self.pixel.chat_opened(Instant::now());
                    r.extend_submits(self.pixel.take_orders());
                    r.extend_submits(self.port_walk.take_orders());
                }
                self.enter_input(Some(cmd));
                true
            }
            ActionSlotCommand::OpenWalkDrawer(kind) => {
                let mut queries = Vec::new();
                self.port_walk.open_drawer(
                    kind,
                    &self.manifest.panels,
                    &mut queries,
                    Instant::now(),
                );
                r.extend_queries(queries);
                r.extend_submits(self.port_walk.take_orders());
                if self.pixel.kind() == PictureKind::StationWalk {
                    self.pixel.invalidate_last_sent();
                }
                true
            }
            ActionSlotCommand::OpenQuests => {
                self.open_quests(r);
                true
            }
            ActionSlotCommand::SwitchScreen(id) => {
                self.switch_screen(id, r);
                true
            }
            ActionSlotCommand::StandFromHelm => {
                self.port_walk.set_seated_at_helm(false);
                r.push_submit("+helm/station off".to_string());
                if self.pixel.shown().is_some() {
                    self.pixel.switch_kind_live(PictureKind::StationWalk);
                }
                true
            }
            ActionSlotCommand::ToggleQuarryGround => {
                let mut view = self.panels.quarry().clone();
                view.mode = if view.mode == QuarryMode::Ground {
                    QuarryMode::Site
                } else {
                    QuarryMode::Ground
                };
                self.panels.set_quarry(view);
                true
            }
        }
    }

    fn draw_workshop(&self, frame: &mut Frame<'_>, area: Rect) {
        if self.answering.is_some() || self.input_mode != InputMode::Normal {
            return;
        }
        let flight = self
            .panels
            .get(COCKPIT_FEED)
            .filter(|_| self.workshop.flight_current)
            .filter(|v| v.get("seated").and_then(Value::as_bool) != Some(false))
            .and_then(|v| v.get("mind"));
        self.workshop.draw(frame, area, self.caps.utf8, flight);
    }

    fn nav_key(&mut self, key: Key, r: &mut InputResult, budget: &mut BurstBudget) {
        match key {
            Key::Char(c @ '0'..='9') => self.switch_screen(c as u8 - b'0', r),
            Key::Enter if self.focus_the_picture_row() => {}
            Key::Enter => self.enter_input(None),
            // The owner, 2026-11-24: "in the same way that \" and : automatically
            // activate the chat box, + and / should as well". A `/` is only a
            // `/` now (a local command's slash); the palette is `^K`'s.
            Key::Char(c @ ('"' | ':' | ';' | '\\' | '+' | '/')) => {
                self.enter_input(Some(c.to_string()));
            }
            Key::Esc => {
                self.palette = None;
                budget.palette_dirty = false;
            }
            Key::Tab => self.move_focus(1),
            Key::BackTab => self.move_focus(-1),
            Key::Up => self.scroll_focused(-1, r),
            Key::Down => self.scroll_focused(1, r),
            Key::PgUp => self.scroll_focused(-(PAGE as isize), r),
            Key::PgDn => self.scroll_focused(PAGE as isize, r),
            Key::Char('g') => self.jump_focused(false, r),
            Key::Char('G') => self.jump_focused(true, r),
            Key::Char('?') | Key::Alt('?') => self.help = true,
            // **Below the floor** (16b cut AB.1): no screen is drawn, so no
            // screen's keys may act unseen. A letter typed in nav mode opens
            // the box with that letter instead of reaching `screen_key`, where
            // the scene screen would WALK a one-letter exit (`@notui` holds
            // `n`, `o` and `u`) and the cockpit would run `scan` on `n` — so
            // `@notui`, typed straight in as the floor sentence says, is
            // submitted as exactly `@notui`. The digits, `g`/`G`, Tab, the
            // arrows, Enter, the box's triggers and `?` keep their arms above: none sends
            // anything. At or above the floor nothing changes.
            //
            // The letter is typed, not a prefill: a draft kept by Esc is left
            // where it is (not dropped the way `enter_input(Some(..))` drops
            // it for a speech trigger or a binding's command), because above
            // the floor a letter the screen does not bind keeps the draft
            // too. A later Enter from nav brings it back.
            Key::Char(c) if self.caps.width < FLOOR_COLS => {
                self.mode = Mode::Input;
                self.line.set(&c.to_string());
            }
            Key::Char(c) if action_bar::shift_digit_to_slot(c).is_some() => {
                if let Some(slot) = action_bar::shift_digit_to_slot(c)
                    && !self.trigger_context_action_slot(slot, r)
                {
                    r.redraw = false;
                }
            }
            Key::Alt(c @ '0'..='9') => self.switch_screen(c as u8 - b'0', r),
            // Doc 19 cut A.3b: Alt+letter, bound by nothing on this screen, is a
            // lettered screen's hotkey (`c`, the sky chart); bound, it is the
            // screen's own key, as it always was.
            Key::Alt(c @ 'a'..='z') if !self.binds(c) => self.switch_screen(c as u8, r),
            Key::Char(c) | Key::Alt(c) => self.screen_key(c, r),
            _ => r.redraw = false,
        }
    }

    /// Whether the active screen binds `c` itself — an exit on the scene
    /// screen, or a key of its active table (doc 19 cut A.3b: what keeps a
    /// lettered screen's hotkey from stealing the cockpit's `c`).
    fn binds(&self, c: char) -> bool {
        (self.screen().exits_are_keys && self.exit_keys.iter().any(|(k, _)| *k == c))
            || self.keys().iter().any(|b| b.key == c)
    }

    /// A screen-level key: an exit on the scene screen, else the screen's
    /// binding; nothing for an unbound key.
    fn screen_key(&mut self, c: char, r: &mut InputResult) {
        if self.screen().exits_are_keys
            && let Some((_, name)) = self.exit_keys.iter().find(|(k, _)| *k == c)
        {
            if r.can_push_op()
                && let Some(cmd) = exit_command(name)
            {
                r.push_submit(cmd);
            }
            return;
        }
        // 16b cut I.2: the active TABLE — the picture's own while it is the
        // layout — so neither table's keys act under the other's legend.
        let Some(binding) = self.keys().into_iter().find(|b| b.key == c) else {
            r.redraw = false;
            return;
        };
        match binding.action {
            KeyAction::Local(action) => self.local_action(action, r),
            KeyAction::Prefill(p) => self.enter_input(Some(p.to_string())),
            KeyAction::PrefillRow(p) => {
                let key = self.selected_row_key().unwrap_or_default();
                self.enter_input(Some(format!("{p}{key}")));
            }
            KeyAction::Run(cmd) => {
                if r.can_push_submit(cmd.len()) {
                    r.push_submit(cmd.to_string());
                }
            }
            // Doc 20 cut SM.9 (lead ruling 6): the act's line for the quarry's rig, into the
            // box; nothing is sent.
            KeyAction::PrefillRig(act) => {
                let line = match self.quarry_rig() {
                    Some(n) => format!("+tv/{n} {act}"),
                    None => format!("+tv {act}"),
                };
                self.enter_input(Some(line));
            }
        }
    }

    /// **`Enter` on the picture's contacts pane** (16b cut I.2): the
    /// highlighted row's unit becomes the focus — a client action; nothing is
    /// prefilled and nothing sent. Answers whether it acted, so `Enter` opens
    /// the box everywhere else.
    fn focus_the_picture_row(&mut self) -> bool {
        if !self.picture_layout()
            || self
                .screen()
                .panes
                .get(self.focus)
                .is_none_or(|p| p.id != PaneId("contacts"))
        {
            return false;
        }
        let Some(key) = self.selected_row_key() else {
            return false;
        };
        let unit = match self.picture {
            // 16b cut I.4: a live picture's units, by callsign.
            Some(p) if p.live => self
                .panels
                .get(OBSERVER_FEED)
                .and_then(Live::of)
                .and_then(|live| live.unit_index(&key)),
            _ => self
                .picture
                .and_then(|p| self.replay_document(p.match_id))
                .and_then(|doc| doc.roster_index(&key)),
        };
        let Some(unit) = unit else {
            return false;
        };
        if let Some(p) = self.picture.as_mut() {
            p.focus = unit;
        }
        true
    }

    fn local_action(&mut self, action: LocalAction, r: &mut InputResult) {
        match action {
            // **16b cut I.2**: `p` on the picture — the document asked again,
            // whatever is held (the one explicit pull, and the recovery from an
            // answer the bridge dropped in silence) but NEVER while an ask is
            // outstanding ([`REPLAY_ASK_LATCH_S`]: a key pressed five times on a
            // slow link asks once), and the ground while it is dark.
            LocalAction::Refresh if self.picture_layout() => {
                let now = self.now();
                if let Some(picture) = self.picture {
                    let empty = || Value::Object(serde_json::Map::new());
                    if picture.live {
                        // 16b cut I.4: a live picture's pull is the picture.
                        if r.can_push_op() {
                            self.live_asked_at = Some(now);
                            r.push_query((OBSERVER_FEED.to_string(), empty()));
                        }
                    } else if !self.replay_ask_outstanding(now) && r.can_push_op() {
                        self.replay_asked_at = Some(now);
                        r.push_query((REPLAY_FEED.to_string(), empty()));
                    }
                    if !self.holds_the_ground(picture.match_id) && r.can_push_op() {
                        self.map_asked_at = Some(now);
                        self.map_asked_for = Some(picture.match_id);
                        r.push_query((ARENA_MAP_FEED.to_string(), empty()));
                    }
                }
            }
            // 16b cut I.4: nothing steps a live picture — and the live table
            // does not bind `,` `.` or `x`, so these are the replay's alone.
            LocalAction::PicturePrev => {
                if let Some(p) = self.picture.as_mut().filter(|p| !p.live) {
                    p.at = p.at.saturating_sub(1);
                }
            }
            LocalAction::PictureNext => {
                let count = self
                    .picture
                    .and_then(|p| self.replay_document(p.match_id))
                    .map_or(0, |doc| doc.keyframe_count());
                if let Some(p) = self.picture.as_mut().filter(|p| !p.live) {
                    p.at = p.at.saturating_add(1).min(count.saturating_sub(1));
                }
            }
            LocalAction::PictureFocus => {
                let roster = match self.picture {
                    // 16b cut I.4: a live picture's units.
                    Some(p) if p.live => self
                        .panels
                        .get(OBSERVER_FEED)
                        .and_then(Live::of)
                        .map_or(0, |live| live.units().len()),
                    _ => self
                        .picture
                        .and_then(|p| self.replay_document(p.match_id))
                        .map_or(0, |doc| doc.roster().len()),
                };
                if let Some(p) = self.picture.as_mut()
                    && roster > 0
                {
                    let next = usize::from(p.focus).saturating_add(1) % roster;
                    p.focus = u16::try_from(next).unwrap_or(0);
                }
            }
            LocalAction::PictureClose => {
                // 16b cut I.4: only the server closes a live picture.
                if self.picture.is_some_and(|p| !p.live) {
                    self.close_picture();
                    self.leave_a_screen_this_server_does_not_have();
                }
            }
            // 17g cut C3b: the market's `r` asks again for the two pages the
            // screen is ON — the listings page and the holdings section a
            // page key or `h` moved to — not the first ones `on_enter` names.
            LocalAction::Refresh if self.active == MARKET_SCREEN => {
                if r.can_push_op() {
                    r.extend_queries(self.market.page_queries());
                }
            }
            // 17g cut C3b (the C3 plan §2.4): the market's keys. Each opens a
            // form over the row its pane highlights, flips the section or asks
            // a page; none sends — only Enter inside a form does.
            LocalAction::MarketBuy
            | LocalAction::MarketRenew
            | LocalAction::MarketOffer
            | LocalAction::MarketAccept
            | LocalAction::MarketPublish
            | LocalAction::MarketWithdraw
            | LocalAction::MarketSection
            | LocalAction::MarketPageNext
            | LocalAction::MarketPageFirst => {
                let focus = match self.screen().panes.get(self.focus) {
                    Some(p) if p.id == PaneId("holdings") => MarketPane::Holdings,
                    _ => MarketPane::Listings,
                };
                let listing = self
                    .selected_in(PaneId("listings"))
                    .and_then(|(_, row)| row.row_key);
                let holding = self
                    .selected_in(PaneId("holdings"))
                    .and_then(|(_, row)| row.row_key);
                self.market
                    .local(action, focus, listing.as_deref(), holding.as_deref());
                r.extend_queries(self.market.take_queries());
            }
            // 17g cut C3b: the legal-actions panel's `a` — the highlighted
            // offer's parameter form, read from the stored view (the panel
            // paints neither the offer token nor the parameters).
            LocalAction::ActionForm => {
                let ordinal = self.selected_in(PaneId("actions")).map(|(at, _)| at);
                self.market
                    .open_action(self.panels.get("legal.actions"), ordinal);
            }
            LocalAction::Refresh => {
                // On the cockpit screen this is `p`, pull (16b cut B.2): its
                // `on_enter` already carries both arena feeds and already drops
                // the map ask when the ground is held, so the cockpit is asked
                // again always and the map only when it has gone dark — and a
                // map ask that did go out arms the latch, so the next frame and
                // the timer count it rather than asking a second time.
                if r.can_push_op() {
                    let queries = self.screen_queries();
                    let now = self.now();
                    let asked = r.queries.len();
                    r.extend_queries(queries);
                    self.note_map_ask(r.queries.get(asked..).unwrap_or(&[]), now);
                }
            }
            // Doc 20 cut SM.9: the quarry's three view keys, each a client step over what the
            // held frames list, then both frames asked again with the new arguments.
            LocalAction::QuarryRig => {
                let mut view = self.panels.quarry().clone();
                let slots = self.quarry_slots();
                let current = self.quarry_rig();
                view.rig = next_in(&slots, current);
                self.panels.set_quarry(view);
                if r.can_push_op() {
                    r.extend_queries(self.screen_queries());
                }
            }
            LocalAction::QuarryZoom => {
                let mut view = self.panels.quarry().clone();
                view.mode = view.mode.next();
                self.panels.set_quarry(view);
                if r.can_push_op() {
                    r.extend_queries(self.screen_queries());
                }
            }
            // Doc 21 cut G.12b: screen 0's `p` while it could draw the picture
            // — the text cockpit, and back; `Self::pixel_sync` does the rest.
            LocalAction::CockpitPicture => self.cockpit_text = !self.cockpit_text,
            LocalAction::SpaceViewToggle => {
                if self.pixel.is_active() {
                    self.pixel.cycle_space_view();
                } else {
                    let initial = match self.pixel.kind() {
                        PictureKind::Chart => PictureKind::Holotank,
                        PictureKind::Holotank => PictureKind::SpaceCockpit,
                        PictureKind::SpaceCockpit => PictureKind::Docking,
                        PictureKind::Docking => PictureKind::Chart,
                        _ => PictureKind::Holotank,
                    };
                    let opened = self.toggle_picture(initial, Instant::now());
                    if opened && self.mode == Mode::Input {
                        self.leave_input(true);
                    }
                }
                r.extend_submits(self.pixel.take_orders());
                self.pixel_chart_ask_burst(r);
            }
            LocalAction::QuarryLayer => {
                let mut view = self.panels.quarry().clone();
                let source = match view.mode {
                    QuarryMode::Ground => self.panels.get(BODY_GROUND_FEED),
                    QuarryMode::Drive | QuarryMode::Site => self.panels.get(SITE_MAP_FEED),
                };
                let words: Vec<String> = source
                    .map(|frame| {
                        let block = frame.get("ground").or_else(|| frame.get("site"));
                        block
                            .and_then(|b| b.get("families"))
                            .and_then(Value::as_array)
                            .map(|words| {
                                words
                                    .iter()
                                    .filter_map(Value::as_str)
                                    .map(str::to_owned)
                                    .collect()
                            })
                            .unwrap_or_default()
                    })
                    .unwrap_or_default();
                let shown = source
                    .and_then(|frame| frame.get("ground").or_else(|| frame.get("site")))
                    .and_then(|b| b.get("family_word"))
                    .and_then(Value::as_str)
                    .map(str::to_owned)
                    .or_else(|| view.family.as_ref().map(ToString::to_string));
                view.family = next_in(&words, shown).map(mush_proto::SmolStr::from);
                self.panels.set_quarry(view);
                if r.can_push_op() {
                    r.extend_queries(self.screen_queries());
                }
            }
            LocalAction::Backlog => {
                if r.can_push_op()
                    && let Some(channel) = self.selected_channel()
                {
                    r.push_query((
                        "comsys.backlog".to_string(),
                        serde_json::json!({
                            "channel": channel,
                            "before_seq": Value::Null,
                            "limit": BACKLOG_LIMIT,
                        }),
                    ));
                }
            }
            LocalAction::ClearScrollback => {
                // A VIEW floor, not a data clear (interface plan I12). The
                // entries stay in the ring and the history cursor stays where
                // it is: re-arming it here asked the gateway for the NEWEST
                // page again, and every line that had arrived live since the
                // clear came back in it and was painted a second time (an SSH
                // scrollback entry carries no seq to dedup against). Older
                // history is not loaded into a cleared view either — it is
                // exhausted for THIS view; `@notui` then `@tui` builds a
                // fresh one, which primes from the newest again.
                self.cleared = self.scrollback.len();
                self.scroll_off = 0;
                self.backlog_more = false;
                self.scrollback_wrap = None;
            }
        }
    }

    fn input_key(&mut self, key: Key, r: &mut InputResult, budget: &mut BurstBudget) {
        if key != Key::Tab && budget.pending_complete {
            budget.pending_complete = false;
            if !budget.defer_ui || budget.take_expensive_ui_slot() {
                self.complete();
            }
        }
        if let Key::Alt(c) = key {
            match c {
                '0'..='9' => self.switch_screen(c as u8 - b'0', r),
                '?' => self.help = true,
                _ => self.screen_key(c, r),
            }
            return;
        }
        if self.palette.is_some() {
            if matches!(key, Key::Up | Key::Down | Key::Tab | Key::Enter) && budget.palette_dirty {
                budget.palette_dirty = false;
                if !budget.defer_ui || budget.take_expensive_ui_slot() {
                    self.refilter_palette();
                }
            }
            match key {
                Key::Up => {
                    if let Some(p) = &mut self.palette {
                        p.selected = p.selected.saturating_sub(1);
                    }
                    return;
                }
                Key::Down => {
                    if let Some(p) = &mut self.palette {
                        p.selected = (p.selected + 1).min(p.entries.len().saturating_sub(1));
                    }
                    return;
                }
                Key::Tab => {
                    // B-106: Tab in Command Palette fills the input line only — never submits.
                    self.pick_palette(r, false);
                    budget.palette_dirty = false;
                    return;
                }
                Key::Enter => {
                    // A pick that changes nothing (the line already is the
                    // entry, or nothing matched) falls through to submit, so
                    // `/clear` typed in full runs on one Enter.
                    budget.palette_dirty = false;
                    if self.pick_palette(r, true) {
                        return;
                    }
                }
                Key::Esc => {
                    self.palette = None;
                    budget.palette_dirty = false;
                    return;
                }
                _ => {}
            }
        }
        match key {
            Key::Enter => {
                if self.line.is_empty() {
                    // An empty line IS the cancel `submit_line` documents —
                    // it never reaches `submit_line`, so send it here.
                    self.cancel_answer(r);
                    self.leave_input(false);
                    return;
                }
                // Pre-check the per-packet submission cap BEFORE draining or
                // allocating a potentially 16 KiB `String` (EXT-P1-5 /
                // P2-CLIENT-3) — covering BOTH game lines and `/`-prefixed
                // local commands so repeated `Up`+`Enter` bursts cannot
                // allocate unbounded owned lines or spam local scrollback.
                let is_local = self.line.first_char() == Some('/');
                let line_bytes = self.line.utf8_bytes();
                if self.answering.is_none() {
                    if !budget.can_submit(r, line_bytes) {
                        self.line.clear();
                        self.scroll_off = 0;
                        return;
                    }
                    if is_local {
                        budget.record_local_submit(line_bytes);
                    }
                } else if !r.can_push_op() || line_bytes > MAX_TUI_BURST_SUBMIT_BYTES {
                    self.line.clear();
                    self.scroll_off = 0;
                    return;
                }
                let line = self.line.submit(self.input_mode == InputMode::Normal);
                self.submit_line_with_budget(line, r, budget);
            }
            Key::Esc => {
                // The overlay's own printed contract: "Esc cancels (the game
                // decides for you)".
                self.cancel_answer(r);
                self.leave_input(true);
                budget.palette_dirty = false;
            }
            Key::Char(c) => {
                if budget.allow_history_materialize(&self.line) {
                    self.line.insert(c);
                    if self.palette.is_some() {
                        budget.palette_dirty = true;
                    }
                }
            }
            Key::Backspace => {
                if budget.allow_history_materialize(&self.line) {
                    self.line.backspace();
                    if self.line.is_empty() {
                        self.palette = None;
                        budget.palette_dirty = false;
                    } else if self.palette.is_some() {
                        budget.palette_dirty = true;
                    }
                }
            }
            Key::Delete => {
                if budget.allow_history_materialize(&self.line) {
                    self.line.delete();
                }
            }
            Key::Left => {
                self.line.left();
            }
            Key::Right => {
                self.line.right();
            }
            Key::Home | Key::Ctrl('a') => {
                self.line.home();
            }
            Key::End | Key::Ctrl('e') => {
                self.line.end();
            }
            Key::Ctrl('u') => {
                if budget.allow_history_materialize(&self.line) {
                    self.line.kill_to_start();
                }
            }
            Key::Ctrl('w') => {
                if budget.allow_history_materialize(&self.line) {
                    self.line.kill_word();
                }
            }
            Key::Ctrl('c') => self.line.clear(),
            Key::Up => {
                if self.input_mode == InputMode::Normal {
                    self.line.history_up();
                }
            }
            Key::Down => {
                if self.input_mode == InputMode::Normal {
                    self.line.history_down();
                }
            }
            Key::PgUp => {
                // The box-mode page keys scroll the scrollback whatever pane
                // has focus (they always have); paging past its top asks for
                // older history exactly as nav-mode PgUp does (I12).
                self.scroll_off = self.scroll_off.saturating_add(PAGE);
                if self.scroll_off >= self.last_max_scroll {
                    self.request_backlog(r);
                }
            }
            Key::PgDn => self.scroll_off = self.scroll_off.saturating_sub(PAGE),
            Key::Tab => {
                if budget.defer_ui {
                    budget.pending_complete = true;
                } else {
                    self.complete();
                }
            }
            _ => r.redraw = false,
        }
    }

    /// A submitted line: a client-local `/command`, else the sticky-mode
    /// form of a game line (D-I-8: an explicit trigger or a channel alias
    /// verb always wins).
    /// Answer the server-initiated request overlay (interface plan I10,
    /// D-I-21): `y`/`n` for a confirm, a digit for a choice, Enter to type a
    /// target/text answer in the box, Esc to cancel (the server then applies
    /// its default). Only the subject sees this, so nothing here idle-stamps.
    /// Answers go to the OLDEST open ask, which is the one the overlay shows
    /// and the one the engine's `respond` resolves.
    fn request_key(&mut self, key: Key, r: &mut InputResult) {
        let (id, epoch, kind) = match self.requests.front() {
            Some(req) => (req.id, req.epoch.clone(), req.kind),
            None => return,
        };
        let choice = match kind {
            RequestKind::Confirm => match key {
                Key::Char('y' | 'Y') => Some(RespondChoice::Confirm(true)),
                Key::Char('n' | 'N') => Some(RespondChoice::Confirm(false)),
                Key::Esc => Some(RespondChoice::Cancel),
                _ => None,
            },
            RequestKind::Choice => match key {
                Key::Char(c @ '1'..='9') => {
                    let idx = (c as usize) - ('1' as usize);
                    self.requests
                        .front()
                        .and_then(|req| req.options.get(idx))
                        .map(|o| RespondChoice::Choose(o.id.clone()))
                }
                Key::Esc => Some(RespondChoice::Cancel),
                _ => None,
            },
            RequestKind::Target | RequestKind::Text => match key {
                Key::Enter => {
                    // Capture the free-text answer in the box. The ask
                    // leaves the queue here (`answering` carries its id), so
                    // the box is not fighting its own overlay for keys.
                    self.answering = Some((id, epoch));
                    self.requests.pop_front();
                    self.enter_input(None);
                    return;
                }
                Key::Esc => Some(RespondChoice::Cancel),
                _ => None,
            },
        };
        match choice {
            Some(c) => {
                r.push_respond((id, epoch, c));
                // Answered or cancelled, the front ask is done — and the
                // next one, if any, is now showing.
                self.requests.pop_front();
            }
            None => r.redraw = false,
        }
    }

    #[cfg(test)]
    fn submit_line(&mut self, line: String, r: &mut InputResult) {
        self.submit_line_with_budget(line, r, &BurstBudget::default());
    }

    fn submit_line_with_budget(&mut self, line: String, r: &mut InputResult, budget: &BurstBudget) {
        if let Some((id, epoch)) = self.answering.take() {
            // The box was capturing a target/text answer (I10): the line is
            // the answer, not a command; an empty line cancels.
            let choice = if line.trim().is_empty() {
                RespondChoice::Cancel
            } else {
                RespondChoice::Text(line)
            };
            r.push_respond((id, epoch, choice));
            return;
        }
        if let Some(orders) = joined_orders(&line) {
            for order in orders {
                self.submit_line_with_budget(order.to_string(), r, budget);
            }
            return;
        }
        self.scroll_off = 0;
        if let Some(local) = line.strip_prefix('/') {
            match local.trim() {
                "clear" => self.local_action(LocalAction::ClearScrollback, r),
                "help" => self.help = true,
                "minds" => self.open_workshop(r),
                "quests" => self.open_quests(r),
                "history" => {
                    self.request_backlog(r);
                    // `submit_line` pinned the view to the tail above, and
                    // the page prepends at the TOP: without this the command
                    // loads a page the player cannot see and looks like it
                    // did nothing. The paint clamps it, exactly as `g` does.
                    self.scroll_off = usize::MAX / 2;
                }
                "notui" => r.detach = true,
                "mouse" | "mouse on" | "mouse off" => {
                    let next = match local.trim() {
                        "mouse on" => true,
                        "mouse off" => false,
                        _ => !self.mouse_enabled,
                    };
                    self.mouse_enabled = next;
                    self.osc52_bytes.extend_from_slice(if next {
                        ENABLE_MOUSE_REPORTING
                    } else {
                        DISABLE_MOUSE_REPORTING
                    });
                    let msg = if next {
                        "Mouse tracking enabled (use /mouse off to restore plain drag-select)."
                    } else {
                        "Mouse tracking disabled (plain terminal drag-select restored)."
                    };
                    self.push_local_line(msg);
                }
                other => {
                    let mut chars = other.chars();
                    let head: String = chars.by_ref().take(UNKNOWN_LOCAL_CMD_MAX_CHARS).collect();
                    let shown = if chars.next().is_some() {
                        let cut: String = head
                            .chars()
                            .take(UNKNOWN_LOCAL_CMD_MAX_CHARS.saturating_sub(3))
                            .collect();
                        format!("{cut}...")
                    } else {
                        head
                    };
                    self.push_local_line(&format!("Unknown client command: /{shown}"));
                }
            }
            return;
        }
        let prefix = self.sticky_prefix(&line);
        if !budget.can_submit(r, prefix.len().saturating_add(line.len())) {
            return;
        }
        let out = if prefix.is_empty() {
            line
        } else {
            format!("{prefix}{line}")
        };
        self.silent_ui_query_until = None;
        self.port_walk.observe_player_command(&out, Instant::now());
        r.push_submit(out);
    }

    /// What the sticky mode puts before `line` when it is sent.
    fn sticky_prefix(&self, line: &str) -> &'static str {
        let first = line.split_whitespace().next().unwrap_or("");
        let explicit = line.starts_with(['"', ':', ';', '\\', '/'])
            || self
                .channel_aliases
                .iter()
                .any(|a| a.eq_ignore_ascii_case(first));
        match self.sticky {
            StickyMode::None => "",
            _ if explicit => "",
            StickyMode::Say => "say ",
            StickyMode::Pose => "pose ",
            StickyMode::Emit => "@emit ",
            StickyMode::Ooc => "ooc ",
        }
    }

    /// Cancel the ask the box is capturing a free-text answer for, if any.
    ///
    /// Every exit from that box goes through here. `answering` gates both the
    /// key routing in [`TuiApp::handle_key`] and the overlay in
    /// [`TuiApp::draw`], so one left dangling wedges the whole queue: the next
    /// ask is neither drawn nor keyed, and the player's next command line is
    /// eaten as an answer to an ask that is no longer on screen.
    /// [`TuiApp::leave_input`] cannot do it — `Resumed` calls that too, and
    /// there no answer should ride the wire.
    fn cancel_answer(&mut self, r: &mut InputResult) {
        if let Some((id, epoch)) = self.answering.take() {
            r.push_respond((id, epoch, RespondChoice::Cancel));
        }
    }

    /// Enter input mode: with `prefill`, or restoring a kept draft, or
    /// prefilled from the focused pane's highlighted row, or empty.
    fn enter_input(&mut self, prefill: Option<String>) {
        let text = match prefill {
            Some(p) => {
                self.draft = None;
                Some(p)
            }
            None => self.draft.take().or_else(|| self.selected_prefill()),
        };
        self.mode = Mode::Input;
        match text {
            Some(t) => self.line.set(&t),
            None => self.line.clear(),
        }
    }

    /// Leave input mode, keeping a non-empty line as the draft when asked.
    fn leave_input(&mut self, keep_draft: bool) {
        if keep_draft && !self.line.is_empty() {
            self.draft = Some(self.line.text());
        }
        self.line.clear();
        self.palette = None;
        self.mode = Mode::Nav;
        self.order_prefill = false;
    }

    /// A screen digit. A digit this server has no screen for — an unregistered
    /// one, or a gated one the manifest does not carry (16b cut Q.4) — is inert
    /// rather than an error: the tab is not drawn either.
    fn switch_screen(&mut self, digit: u8, r: &mut InputResult) {
        let id = ScreenId(digit);
        if !self.available_screens().any(|s| s.id == id) {
            r.redraw = false;
            return;
        }
        if self.active != id {
            self.set_active(id);
            self.focus = 0;
            self.help = false;
            // Entering the cockpit while its ground is dark asks for the map
            // through the screen's own `on_enter` (16b cut B.2): that ask arms
            // the latch like any other, or the pump's next tick — the latch
            // long aged on a pilot who sat on screen 1 — would pull the whole
            // terrain a second time while the first answer is still on the wire.
            if r.can_push_op() {
                let queries = self.screen_queries();
                let now = self.now();
                let asked = r.queries.len();
                r.extend_queries(queries);
                let accepted = r.queries.get(asked..).unwrap_or(&[]);
                self.note_map_ask(accepted, now);
                // 17g cut C3b: entering the market asks the two pages the desk is on
                // (`screen_queries`), and the desk notes them.
                self.market.note_asks(accepted);
            }
        }
    }

    fn move_focus(&mut self, delta: isize) {
        let n = self.screen().panes.len();
        if n == 0 {
            return;
        }
        let cur = self.focus as isize;
        self.focus = ((cur + delta).rem_euclid(n as isize)) as usize;
    }

    /// Scroll or move the highlight of the focused pane by `delta` rows.
    /// Takes the [`InputResult`] because scrolling up off the top of the
    /// scrollback asks the server for older history (interface plan I12).
    fn scroll_focused(&mut self, delta: isize, r: &mut InputResult) {
        let Some(spec) = self.screen().panes.get(self.focus).copied() else {
            return;
        };
        // A picture hides the panes: the text under it is the scrollback.
        let content = if self.pixel.is_active() {
            PaneContent::Scrollback
        } else {
            spec.content
        };
        match content {
            PaneContent::Scrollback => {
                self.scroll_off = if delta < 0 {
                    self.scroll_off.saturating_add(delta.unsigned_abs())
                } else {
                    self.scroll_off.saturating_sub(delta as usize)
                };
                // Already at the top of the local buffer and still going up:
                // that is the ask for the page above it (§3.12).
                if delta < 0 && self.scroll_off >= self.last_max_scroll {
                    self.request_backlog(r);
                }
            }
            _ if spec.selectable => {
                let rows = self.pane_rows(&spec, None);
                let selectable: Vec<usize> = rows
                    .rows
                    .iter()
                    .enumerate()
                    .filter(|(_, r)| r.selectable)
                    .map(|(i, _)| i)
                    .collect();
                if selectable.is_empty() {
                    return;
                }
                let current = self.anchored(spec.id, &rows);
                let pos = selectable.iter().position(|&i| i == current).unwrap_or(0);
                let max_idx = selectable.len().saturating_sub(1);
                let next = if delta < 0 {
                    pos.saturating_sub(delta.unsigned_abs())
                } else {
                    pos.saturating_add(delta as usize).min(max_idx)
                };
                self.remember_selection(spec.id, selectable[next], &rows);
            }
            _ => {
                let ui = self.pane_ui_mut(spec.id);
                ui.scroll = if delta < 0 {
                    ui.scroll.saturating_sub(delta.unsigned_abs())
                } else {
                    ui.scroll.saturating_add(delta as usize)
                };
            }
        }
    }

    /// Jump the focused pane to its top or bottom. `g` on the scrollback is
    /// also the plan's explicit "load older history" gesture (§3.12) — it is
    /// a JUMP key, so no room exit can ever shadow it.
    fn jump_focused(&mut self, bottom: bool, r: &mut InputResult) {
        let Some(spec) = self.screen().panes.get(self.focus).copied() else {
            return;
        };
        match spec.content {
            PaneContent::Scrollback => {
                self.scroll_off = if bottom { 0 } else { usize::MAX / 2 };
                if !bottom {
                    self.request_backlog(r);
                }
            }
            _ if spec.selectable => {
                let rows = self.pane_rows(&spec, None);
                let selectable: Vec<usize> = rows
                    .rows
                    .iter()
                    .enumerate()
                    .filter(|(_, r)| r.selectable)
                    .map(|(i, _)| i)
                    .collect();
                if let Some(&i) = if bottom {
                    selectable.last()
                } else {
                    selectable.first()
                } {
                    self.remember_selection(spec.id, i, &rows);
                }
            }
            _ => {
                let ui = self.pane_ui_mut(spec.id);
                ui.scroll = if bottom { usize::MAX / 2 } else { 0 };
            }
        }
    }

    /// The highlighted row of the focused pane, if it is a row pane.
    fn selected_row(&self) -> Option<super::render::PaneRow> {
        let spec = self.screen().panes.get(self.focus).copied()?;
        if !spec.selectable {
            return None;
        }
        let rows = self.pane_rows(&spec, None);
        let at = self.anchored(spec.id, &rows);
        rows.rows
            .get(at)
            .filter(|r| r.selectable)
            .cloned()
            .or_else(|| rows.rows.into_iter().find(|r| r.selectable))
    }

    /// The line `Enter` prefills: the focused pane's highlighted row, else —
    /// on a screen with channel panes — the channel [`Self::selected_channel`]
    /// already answers with (I7-C12). On a stock server every channel is OOC,
    /// so the channel screen opens with focus on an EMPTY IC pane whose only
    /// row is non-selectable; without this fallback screen 4's advertised
    /// `Enter type` opened a blank line.
    fn selected_prefill(&self) -> Option<String> {
        self.selected_row()
            .and_then(|r| r.prefill)
            .or_else(|| self.selected_channel_row().and_then(|r| r.prefill))
    }

    fn selected_row_key(&self) -> Option<String> {
        self.selected_row().and_then(|r| r.row_key)
    }

    /// **The highlighted row of the active screen's pane `pane`, focused or
    /// not** (17g cut C3b), with its place among the pane's selectable rows:
    /// the market's `b` reads the listings pane while the holdings pane has
    /// the focus, and the scene screen's `a` reads its actions pane while the
    /// scrollback does. `None` when the screen has no such row pane or the
    /// pane lists no row.
    fn selected_in(&self, pane: PaneId) -> Option<(usize, super::render::PaneRow)> {
        let spec = self.screen().pane(pane).copied()?;
        if !spec.selectable {
            return None;
        }
        let rows = self.pane_rows(&spec, None);
        let at = self.anchored(spec.id, &rows);
        let at = if rows.rows.get(at).is_some_and(|r| r.selectable) {
            at
        } else {
            rows.rows.iter().position(|r| r.selectable)?
        };
        let ordinal = rows.rows.iter().take(at).filter(|r| r.selectable).count();
        let row = rows.rows.into_iter().nth(at)?;
        Some((ordinal, row))
    }

    /// The indexes of the active screen's channel panes, the focused one
    /// first.
    fn channel_pane_indexes(&self) -> Vec<usize> {
        let panes = &self.screen().panes;
        let mut idx: Vec<usize> = (0..panes.len())
            .filter(|&i| matches!(panes[i].content, PaneContent::Channels { .. }))
            .collect();
        if let Some(pos) = idx.iter().position(|&i| i == self.focus) {
            idx.rotate_left(pos);
        }
        idx
    }

    /// The channel ROW highlighted on the active screen: the focused channel
    /// pane's highlight, else the first channel any channel pane lists
    /// (the IC pane is often empty; the OOC pane then answers). The whole row
    /// rather than its key, so `Enter` can reach the row's prefill too.
    fn selected_channel_row(&self) -> Option<super::render::PaneRow> {
        for i in self.channel_pane_indexes() {
            let spec = self.screen().panes[i];
            let rows = self.pane_rows(&spec, None);
            let at = self.anchored(spec.id, &rows);
            let row = rows
                .rows
                .get(at)
                .filter(|r| r.row_key.is_some())
                .or_else(|| rows.rows.iter().find(|r| r.row_key.is_some()))
                .cloned();
            if row.is_some() {
                return row;
            }
        }
        None
    }

    /// The name of the channel [`Self::selected_channel_row`] names: the key
    /// `b` asks backlog for and the backlog pane's title.
    fn selected_channel(&self) -> Option<String> {
        self.selected_channel_row().and_then(|r| r.row_key)
    }

    /// `^N` (interface plan I7): highlight the next channel of the focused
    /// channel pane, wrapping; focus moves to a channel pane first when it
    /// is elsewhere. Nothing on a screen without channel panes.
    fn next_channel(&mut self) {
        let Some(&i) = self.channel_pane_indexes().first() else {
            return;
        };
        self.focus = i;
        let spec = self.screen().panes[i];
        let rows = self.pane_rows(&spec, None);
        let selectable: Vec<usize> = rows
            .rows
            .iter()
            .enumerate()
            .filter(|(_, r)| r.selectable)
            .map(|(i, _)| i)
            .collect();
        if selectable.is_empty() {
            return;
        }
        let cur = self.anchored(spec.id, &rows);
        let pos = selectable.iter().position(|&s| s == cur);
        let next = pos.map_or(0, |p| (p + 1) % selectable.len());
        self.remember_selection(spec.id, selectable[next], &rows);
    }

    /// `^O` (interface plan I7): focus the other channel pane (IC to OOC
    /// and back). Nothing on a screen without two.
    fn toggle_channel_pane(&mut self) {
        let idx = self.channel_pane_indexes();
        if idx.len() < 2 {
            return;
        }
        self.focus = if idx[0] == self.focus { idx[1] } else { idx[0] };
    }

    fn sync_port_walk_quest_state(&mut self) {
        self.port_walk
            .observe_quest_markers(&self.quests_snap.room_markers);
        let tracked = self.quests_overlay.tracked_key.as_deref();
        let cur_port = self
            .panels
            .get(CHART_FEED)
            .and_then(|v| {
                v.pointer("/chart/vantage/port")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
                    .or_else(|| {
                        v.pointer("/chart/vantage/body")
                            .and_then(Value::as_str)
                            .filter(|s| !s.is_empty())
                    })
            })
            .or_else(|| self.port_walk.current_port_slug());
        let tracked_snap = self.quests_snap.tracked_only(tracked);
        let dest_port = tracked_snap
            .as_ref()
            .and_then(|s| s.active_destination_port(tracked))
            .or_else(|| self.quests_snap.next_guided_offer_destination(cur_port));
        let trade_needs = tracked_snap
            .as_ref()
            .map(|s| s.active_trade_needs(tracked))
            .unwrap_or_default();
        self.port_walk
            .observe_quest_guidance(trade_needs.first().cloned(), dest_port);
        self.port_walk.observe_quest_trade_needs(trade_needs);
        let stowage = self.port_walk.quest_stowage_telemetry();
        self.port_walk.observe_quest_objective_room(
            self.quests_snap
                .active_objective_room_with_stowage(tracked, stowage.as_ref()),
        );
        self.port_walk.observe_quest_ship_target(
            self.quests_snap
                .active_ship_target_compartment_for_location_with_stowage(
                    tracked,
                    self.port_walk.docked_port_slug(),
                    self.port_walk.settled_pad(),
                    stowage.as_ref(),
                ),
        );
        self.port_walk.observe_quest_coop_action(
            tracked_snap
                .as_ref()
                .and_then(|s| s.active_coop_action(tracked)),
        );
        self.port_walk.observe_quest_mining_status(
            tracked_snap
                .as_ref()
                .and_then(|s| s.surface_mining_status(tracked)),
        );
        let step_badge = tracked_snap
            .as_ref()
            .and_then(|s| {
                s.active
                    .first()
                    .map(|q| guided_step_badge(&q.key))
                    .filter(|b| !b.is_empty())
            })
            .or_else(|| {
                self.quests_snap
                    .next_guided_offer()
                    .map(|o| guided_step_badge(o.key))
            })
            .unwrap_or_default();
        self.port_walk.observe_quest_step_badge(step_badge);
        let tracked_key = tracked_snap
            .as_ref()
            .and_then(|s| s.active.first())
            .map(|q| q.key.as_str());
        let ready_turn_in = tracked_snap
            .as_ref()
            .and_then(|s| s.active.first())
            .filter(|q| q.can_finish_now || q.ready_to_finish)
            .map(|q| super::port_walk::QuestReadyTurnIn {
                quest_title: q.title.clone(),
                turn_in_name: if q.turn_in_name.is_empty() {
                    "quest contact".to_string()
                } else {
                    q.turn_in_name.clone()
                },
                next_room_name: q.next_room_name.clone(),
                can_finish_now: q.can_finish_now && !q.finish_cmd.is_empty(),
                finish_cmd: q.finish_cmd.clone(),
            });
        let secondary_ready_turn_in = self
            .quests_snap
            .active
            .iter()
            .find(|q| {
                tracked_key.is_some_and(|tk| q.key != tk)
                    && q.can_finish_now
                    && !q.finish_cmd.is_empty()
            })
            .map(|q| super::port_walk::QuestReadyTurnIn {
                quest_title: q.title.clone(),
                turn_in_name: if q.turn_in_name.is_empty() {
                    "quest contact".to_string()
                } else {
                    q.turn_in_name.clone()
                },
                next_room_name: q.next_room_name.clone(),
                can_finish_now: true,
                finish_cmd: q.finish_cmd.clone(),
            });
        self.port_walk.observe_quest_ready_turn_in(ready_turn_in);
        self.port_walk
            .observe_secondary_quest_ready_turn_in(secondary_ready_turn_in);
        self.port_walk.observe_quest_tour_mastered(
            self.quests_snap
                .guided_tour_progress()
                .is_some_and(|p| p.all_done),
        );
        let mut npc_briefs: Vec<super::port_walk::NpcQuestBrief> = Vec::new();
        let mut push_brief = |brief: super::port_walk::NpcQuestBrief, rank: u8| {
            let name_trim = brief.npc_name.trim();
            if name_trim.is_empty() {
                return;
            }
            if let Some(pos) = npc_briefs
                .iter()
                .position(|b| b.npc_name.trim().eq_ignore_ascii_case(name_trim))
            {
                let cur_rank = if npc_briefs[pos].quick_action_key == Some('f') {
                    0
                } else if npc_briefs[pos].quick_action_key == Some('a') {
                    1
                } else {
                    2
                };
                if rank < cur_rank {
                    npc_briefs[pos] = brief;
                }
            } else {
                npc_briefs.push(brief);
            }
        };
        let brief_port: Option<String> = self
            .panels
            .get(CHART_FEED)
            .and_then(|v| {
                v.pointer("/chart/vantage/port")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
                    .or_else(|| {
                        v.pointer("/chart/vantage/body")
                            .and_then(Value::as_str)
                            .filter(|s| !s.is_empty())
                    })
            })
            .or_else(|| self.port_walk.current_port_slug())
            .map(str::to_string);
        let brief_port_slug = brief_port
            .as_deref()
            .and_then(QuestsSnapshot::normalize_origin_restock_port);
        for q in &self.quests_snap.active {
            let mut parts: Vec<String> = Vec::new();
            if !q.next_step.is_empty() {
                parts.push(format!("Next: {}", q.next_step));
            }
            let single_q = QuestsSnapshot {
                active: vec![q.clone()],
                ..Default::default()
            };
            let active_dest = single_q.active_destination_port(Some(&q.key));
            let active_trade_need = single_q.active_trade_need(Some(&q.key));
            let at_dest_port = active_dest
                .as_ref()
                .is_some_and(|d| brief_port_slug.is_some_and(|p| p == d.port_id));
            let hold_info = stowage
                .as_ref()
                .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st));
            let hold_ready = hold_info.as_ref().is_some_and(|(_, r)| *r);
            let recover_rig = hold_info
                .as_ref()
                .is_some_and(|(txt, _)| txt.starts_with("[RECOVER RIG FIRST]"));
            let sug_action = QuestsSnapshot::suggested_action_for(q);
            let is_refit_quest = sug_action
                .as_ref()
                .is_some_and(|a| a.command.starts_with("+coop/refit"));
            let is_coop_enroll = !q.can_finish_now
                && !q.ready_to_finish
                && sug_action
                    .as_ref()
                    .is_some_and(|a| a.command.starts_with("+coop/enroll"));
            let refit_blocked = is_refit_quest
                && hold_info
                    .as_ref()
                    .is_some_and(|(txt, r)| txt.starts_with("[REFIT CHECK]") && !*r);
            let refit_ready = is_refit_quest && hold_info.as_ref().is_some_and(|(_, r)| *r);
            let is_trade_hold = hold_info.as_ref().is_some_and(|(txt, _)| {
                txt.starts_with("[HOLD]") || txt.starts_with("[HOLD READY]")
            });
            let needs_exchange_buy = !q.can_finish_now
                && !q.ready_to_finish
                && is_trade_hold
                && !hold_ready
                && active_trade_need.as_ref().is_some_and(|n| n.wants_buy)
                && brief_port_slug.is_some();
            let at_dest_sell = !q.can_finish_now
                && !q.ready_to_finish
                && is_trade_hold
                && hold_ready
                && active_trade_need.as_ref().is_some_and(|n| n.wants_sell)
                && at_dest_port;
            if let Some((hold_txt, _)) = hold_info {
                parts.push(hold_txt);
            }
            let preflight_info = if !recover_rig
                && !q.can_finish_now
                && !q.ready_to_finish
                && !at_dest_port
            {
                stowage.as_ref().and_then(|st| {
                    QuestsSnapshot::preflight_readiness_line_for_port(q, st, brief_port.as_deref())
                })
            } else {
                None
            };
            let restock_opt = if !recover_rig
                && !q.can_finish_now
                && !q.ready_to_finish
                && preflight_info.as_ref().is_some_and(|(_, ok)| !*ok)
            {
                stowage
                    .as_ref()
                    .zip(brief_port.as_deref())
                    .and_then(|(st, p)| QuestsSnapshot::origin_port_restock_need(q, st, p))
            } else {
                None
            };
            let ready_to_sail_dest = if !recover_rig
                && !q.can_finish_now
                && !q.ready_to_finish
                && !at_dest_port
                && brief_port_slug.is_some()
                && preflight_info.as_ref().is_some_and(|(_, ok)| *ok)
            {
                active_dest.as_ref().filter(|d| d.port_id != "commons")
            } else {
                None
            };
            if let Some((pf_txt, _)) = preflight_info {
                parts.push(pf_txt);
            }
            let (quick_key, quick_label, quick_cmd, rank) = if recover_rig {
                (
                    Some('f'),
                    "f:Recover Rig (+tv/1 recover go)".to_string(),
                    "+tv/1 recover go".to_string(),
                    0,
                )
            } else if q.can_finish_now && !q.finish_cmd.is_empty() {
                (
                    Some('f'),
                    "f:Complete Now".to_string(),
                    q.finish_cmd.clone(),
                    0,
                )
            } else if q.can_check_now && !q.check_cmd.is_empty() {
                (
                    Some('f'),
                    "f:Verify Step".to_string(),
                    q.check_cmd.clone(),
                    0,
                )
            } else if let Some(ref r) = restock_opt {
                (
                    Some('f'),
                    format!("f:Restock {} (+market/list)", r.commodity_slug),
                    "+market/list".to_string(),
                    1,
                )
            } else if refit_blocked {
                (
                    Some('f'),
                    "f:Clear Hold (+market/list)".to_string(),
                    "+market/list".to_string(),
                    1,
                )
            } else if refit_ready {
                (
                    Some('f'),
                    "f:Refit Dray-P (+coop/refit prospector)".to_string(),
                    "+coop/refit prospector".to_string(),
                    1,
                )
            } else if is_coop_enroll {
                (
                    Some('f'),
                    "f:Open Co-op (+coop)".to_string(),
                    "+coop".to_string(),
                    1,
                )
            } else if needs_exchange_buy {
                (
                    Some('f'),
                    "f:Open Exchange (+market/list)".to_string(),
                    "+market/list".to_string(),
                    1,
                )
            } else if at_dest_sell {
                (
                    Some('f'),
                    "f:Sell at Exchange (+market/list)".to_string(),
                    "+market/list".to_string(),
                    1,
                )
            } else if let Some(d) = ready_to_sail_dest {
                (
                    Some('f'),
                    format!("f:Plan {} (+ship/plan {})", d.port_label, d.port_id),
                    format!("+ship/plan {}", d.port_id),
                    1,
                )
            } else {
                (None, String::new(), String::new(), 2)
            };
            let status_line = parts.join(" | ");
            let ready = !recover_rig && (q.can_finish_now || q.ready_to_finish || hold_ready);
            for npc_name in [q.turn_in_name.as_str(), q.giver_name.as_str()] {
                if !npc_name.trim().is_empty() {
                    push_brief(
                        super::port_walk::NpcQuestBrief {
                            npc_name: npc_name.to_string(),
                            status_line: status_line.clone(),
                            ready,
                            quick_action_key: quick_key,
                            quick_action_label: quick_label.clone(),
                            quick_action_cmd: quick_cmd.clone(),
                        },
                        rank,
                    );
                }
            }
        }
        for offer in &self.quests_snap.available {
            if offer.giver_name.trim().is_empty() {
                continue;
            }
            let mut parts: Vec<String> = Vec::new();
            if let Some(cp) = offer.checkpoints.first()
                && !cp.title.is_empty()
            {
                parts.push(format!("Objective: {}", cp.title));
            }
            if !offer.reward_summary.is_empty() {
                parts.push(format!("Reward: {}", offer.reward_summary));
            }
            let (quick_key, quick_label, quick_cmd) = if !offer.accept_cmd.is_empty() {
                (
                    Some('a'),
                    "a:Accept Now".to_string(),
                    offer.accept_cmd.clone(),
                )
            } else {
                (None, String::new(), String::new())
            };
            push_brief(
                super::port_walk::NpcQuestBrief {
                    npc_name: offer.giver_name.clone(),
                    status_line: parts.join(" | "),
                    ready: false,
                    quick_action_key: quick_key,
                    quick_action_label: quick_label,
                    quick_action_cmd: quick_cmd,
                },
                1,
            );
        }
        self.port_walk.observe_npc_quest_briefs(npc_briefs);
    }

    // ---- palette and completion ------------------------------------------

    fn toggle_palette(&mut self, budget: &mut BurstBudget) {
        if self.palette.is_some() {
            self.palette = None;
            budget.palette_dirty = false;
            return;
        }
        if self.mode == Mode::Nav {
            self.enter_input(Some("/".to_string()));
        } else if self.line.is_empty() {
            self.line.insert('/');
        }
        self.open_palette(budget);
    }

    fn open_palette(&mut self, budget: &mut BurstBudget) {
        self.palette = Some(Palette::default());
        if budget.defer_ui {
            budget.palette_dirty = true;
        } else {
            self.refilter_palette();
        }
    }

    /// The text after the slash, or the whole line when it has none.
    fn palette_query(&self) -> String {
        let text = self.line.text();
        text.strip_prefix('/').unwrap_or(&text).to_lowercase()
    }

    fn refilter_palette(&mut self) {
        if self.palette.is_none() {
            return;
        }
        #[cfg(test)]
        {
            self.palette_refilters += 1;
        }
        let q = self.palette_query();
        let max_entries = MAX_PALETTE_ROWS * 4;
        let mut prefix: Vec<PaletteEntry> = Vec::new();
        let mut rest: Vec<PaletteEntry> = Vec::new();
        // Check the match BEFORE cloning/allocating `PaletteEntry` strings so
        // non-matching commands never allocate (`P2-CLIENT-3`).
        let mut consider = |key: &str, make: &dyn Fn() -> PaletteEntry| {
            if prefix.len() >= max_entries {
                return;
            }
            let k = key.to_lowercase();
            if q.is_empty() || k.starts_with(&q) {
                prefix.push(make());
            } else if rest.len() < max_entries && k.contains(&q) {
                rest.push(make());
            }
        };
        for (cmd, desc) in LOCAL_COMMANDS {
            consider(cmd, &|| PaletteEntry {
                insert: (*cmd).to_string(),
                label: (*cmd).to_string(),
                detail: (*desc).to_string(),
                quest_action: None,
            });
        }
        for alias in &self.channel_aliases {
            consider(alias, &|| PaletteEntry {
                insert: format!("{alias} "),
                label: alias.clone(),
                detail: "channel".to_string(),
                quest_action: None,
            });
        }
        if let Some(room) = &self.room {
            for exit in &room.exits {
                let Some(cmd) = exit_command(&exit.name) else {
                    continue;
                };
                consider(&exit.name, &|| PaletteEntry {
                    insert: cmd.clone(),
                    label: sanitize(&exit.name),
                    detail: "exit".to_string(),
                    quest_action: None,
                });
            }
        }
        for c in &self.commands {
            consider(&c.name, &|| PaletteEntry {
                insert: c.usage.clone(),
                label: c.name.clone(),
                detail: c.summary.clone(),
                quest_action: None,
            });
        }
        let stowage = self.port_walk.quest_stowage_telemetry();
        let quest_needs_rig_recovery = |q: &super::quests::ActiveQuest| -> bool {
            stowage
                .as_ref()
                .and_then(|st| QuestsSnapshot::hold_readiness_line_for(q, st))
                .is_some_and(|(line, _)| line.starts_with("[RECOVER RIG FIRST]"))
        };
        let tracked_key = self.quests_overlay.tracked_key.as_deref();
        let mut active_indices: Vec<usize> = (0..self.quests_snap.active.len()).collect();
        active_indices.sort_by_key(|&idx| {
            let q = &self.quests_snap.active[idx];
            let urgency = if quest_needs_rig_recovery(q) || q.can_finish_now {
                0u8
            } else if q.ready_to_finish {
                1u8
            } else if q.can_check_now {
                2u8
            } else {
                3u8
            };
            let tracked_rank = u8::from(tracked_key != Some(q.key.as_str()));
            (urgency, tracked_rank, idx)
        });

        // 1. Surface immediate 1-click Complete / Verify actions across ALL active quests (turn-in first),
        // guarding Step 6 when mined ore is still unrecovered (0t stowed) -> surface +tv/1 recover go instead.
        let mut pushed_recover_rig_cmd = false;
        for &idx in &active_indices {
            let q = &self.quests_snap.active[idx];
            let step_badge = guided_step_badge(&q.key);
            if quest_needs_rig_recovery(q) {
                if !pushed_recover_rig_cmd {
                    pushed_recover_rig_cmd = true;
                    let ore_label = self
                        .quests_snap
                        .surface_mining_status(Some(q.key.as_str()))
                        .map_or_else(
                            || "carbon ore".to_string(),
                            |m| m.target_ore_slug.replace('_', " "),
                        );
                    let label = format!("[!] Recover Rig First [RECOVER RIG FIRST]{step_badge}");
                    let detail = format!(
                        "+tv/1 recover go — Stow mined {ore_label} in ship hold before turning in"
                    );
                    let search = format!(
                        "recover rig first {ore_label} +tv/1 recover go mined ore {} quest",
                        q.title
                    );
                    consider(&search, &|| PaletteEntry {
                        insert: "+tv/1 recover go".to_string(),
                        label: label.clone(),
                        detail: detail.clone(),
                        quest_action: Some(PaletteQuestAction::PrefillCommand),
                    });
                }
            } else if q.can_finish_now && !q.finish_cmd.is_empty() {
                let search = format!("complete finish {} {} quest", q.title, q.finish_cmd);
                consider(&search, &|| PaletteEntry {
                    insert: q.finish_cmd.clone(),
                    label: format!("[?] Complete: {}{step_badge}", q.title),
                    detail: q.finish_cmd.clone(),
                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                });
            } else if q.can_check_now && !q.check_cmd.is_empty() {
                let search = format!("verify check {} {} quest", q.title, q.check_cmd);
                consider(&search, &|| PaletteEntry {
                    insert: q.check_cmd.clone(),
                    label: format!("[?] Verify: {}{step_badge}", q.title),
                    detail: q.check_cmd.clone(),
                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                });
            }
        }

        let palette_port = if self.port_walk.settled_pad() {
            None
        } else {
            self.port_walk
                .docked_port_slug()
                .or_else(|| self.port_walk.current_port_slug())
        };
        let quest_readiness_tag = |q: &super::quests::ActiveQuest| -> Option<&'static str> {
            let st = stowage.as_ref()?;
            if let Some((hold_line, _)) = QuestsSnapshot::hold_readiness_line_for(q, st) {
                if hold_line.starts_with("[RECOVER RIG FIRST]") {
                    return Some("[RECOVER RIG FIRST]");
                }
                if q.can_finish_now {
                    return None;
                }
                if hold_line.starts_with("[ORE HOLD READY]") {
                    return Some("[ORE HOLD READY]");
                }
            }
            if q.can_finish_now {
                return None;
            }
            if let Some((_, pf_ready)) =
                QuestsSnapshot::preflight_readiness_line_for_port(q, st, palette_port)
            {
                return Some(if pf_ready {
                    "[PRE-FLIGHT OK]"
                } else {
                    "[CHECK BEFORE UNDOCK]"
                });
            }
            QuestsSnapshot::hold_readiness_line_for(q, st).and_then(|(line, _)| {
                if line.starts_with("[HOLD READY]") {
                    Some("[HOLD READY]")
                } else if line.starts_with("[HOLD]") {
                    Some("[HOLD]")
                } else if line.starts_with("[READY]") {
                    Some("[READY]")
                } else if line.starts_with("[REFIT CHECK]") {
                    Some("[REFIT CHECK]")
                } else if line.starts_with("[ORE HOLD]") {
                    Some("[ORE HOLD]")
                } else {
                    None
                }
            })
        };

        if let Some(tq) = self
            .quests_snap
            .ordered_active(self.quests_overlay.tracked_key.as_deref())
            .into_iter()
            .next()
        {
            let mut pushed_suggested_cmd = String::new();
            let mut route_cmd_lower = String::new();
            let tracked_ready_tag = quest_readiness_tag(tq);
            let tracked_step_badge = guided_step_badge(&tq.key);
            let tag_prefix = tracked_ready_tag
                .map(|t| format!("{t} "))
                .unwrap_or_default();
            if let Some(hop) = self.port_walk.next_quest_hop() {
                route_cmd_lower = hop.next_exit_command.trim().to_ascii_lowercase();
                let (route_base, search_head) = if hop.next_exit_command == "+ship/board" {
                    ("[>] Board Ship".to_string(), "board ship route walk")
                } else if hop.next_exit_command == "+ship/leave" {
                    ("[>] Cycle Ashore".to_string(), "ashore cycle leave route")
                } else if hop.next_exit_command == "+tv/bay in"
                    || hop.next_exit_command == "+tv/bay"
                {
                    (
                        "[>] Enter Vehicle Bay".to_string(),
                        "vehicle bay enter route walk",
                    )
                } else {
                    (
                        format!("[>] Walk -> {} ({}h)", hop.next_room_name, hop.hops),
                        "route walk",
                    )
                };
                let route_label = format!("{route_base}{tracked_step_badge}");
                let hop_word = if hop.hops == 1 { "hop" } else { "hops" };
                let detail = format!(
                    "{tag_prefix}{} {} to {} · {}",
                    hop.hops, hop_word, hop.target_room_name, hop.next_exit_command
                );
                let search = format!(
                    "{search_head} {} {} {} quest",
                    hop.next_room_name, hop.target_room_name, hop.next_exit_command
                );
                consider(&search, &|| PaletteEntry {
                    insert: hop.next_exit_command.clone(),
                    label: route_label.clone(),
                    detail: detail.clone(),
                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                });
            }
            if let Some(suggested) = QuestsSnapshot::suggested_action_for_with_stowage_and_port(
                tq,
                stowage.as_ref(),
                self.port_walk.current_port_slug(),
            ) {
                let sug_lower = suggested.command.trim().to_ascii_lowercase();
                let dup_route = !route_cmd_lower.is_empty() && sug_lower == route_cmd_lower;
                let dup_finish = tq.can_finish_now
                    && !quest_needs_rig_recovery(tq)
                    && tq.finish_cmd.trim().eq_ignore_ascii_case(&sug_lower);
                let dup_check =
                    tq.can_check_now && tq.check_cmd.trim().eq_ignore_ascii_case(&sug_lower);
                let dup_recover = pushed_recover_rig_cmd && sug_lower == "+tv/1 recover go";
                if !dup_route && !dup_finish && !dup_check && !dup_recover {
                    pushed_suggested_cmd = sug_lower;
                    let detail = if tq.next_step.is_empty() {
                        format!("{tag_prefix}{}", suggested.command)
                    } else {
                        format!("{tag_prefix}{} — {}", suggested.command, tq.next_step)
                    };
                    let search = format!(
                        "next step {} {} {} quest",
                        suggested.label, suggested.command, tq.title
                    );
                    consider(&search, &|| PaletteEntry {
                        insert: suggested.command.clone(),
                        label: format!("[>] Next: {}{tracked_step_badge}", suggested.label),
                        detail: detail.clone(),
                        quest_action: Some(PaletteQuestAction::PrefillCommand),
                    });
                }
            }

            let tracked_snap = self
                .quests_snap
                .tracked_only(self.quests_overlay.tracked_key.as_deref());
            if let Some(mining) = tracked_snap
                .as_ref()
                .and_then(|s| s.surface_mining_status(Some(tq.key.as_str())))
            {
                if !mining.mine_done {
                    if pushed_suggested_cmd != "+chart/ground" {
                        let ore_label = mining.target_ore_slug.replace('_', " ");
                        let label = format!(
                            "[>] Ground Chart: {ore_label} ({})",
                            mining.recommended_family
                        );
                        let detail = "+chart/ground — Pick a Ceres landing site (Freeport Commons / Ahuna Flank)".to_string();
                        let search = format!(
                            "ground chart mining {ore_label} {} +chart/ground quest",
                            mining.recommended_family
                        );
                        consider(&search, &|| PaletteEntry {
                            insert: "+chart/ground".to_string(),
                            label: label.clone(),
                            detail: detail.clone(),
                            quest_action: Some(PaletteQuestAction::PrefillCommand),
                        });
                    }
                } else {
                    let mining_hold = stowage
                        .as_ref()
                        .and_then(|st| QuestsSnapshot::hold_readiness_line_for(tq, st));
                    if mining_hold
                        .as_ref()
                        .is_some_and(|(line, _)| line.starts_with("[RECOVER RIG FIRST]"))
                    {
                        if !pushed_recover_rig_cmd && pushed_suggested_cmd != "+tv/1 recover go" {
                            let ore_label = mining.target_ore_slug.replace('_', " ");
                            let label = format!(
                                "[!] Recover Rig First [RECOVER RIG FIRST]{tracked_step_badge}"
                            );
                            let detail = format!(
                                "+tv/1 recover go — Stow mined {ore_label} in ship hold before returning to port"
                            );
                            let search = format!(
                                "recover rig first {ore_label} +tv/1 recover go mined ore quest"
                            );
                            consider(&search, &|| PaletteEntry {
                                insert: "+tv/1 recover go".to_string(),
                                label: label.clone(),
                                detail: detail.clone(),
                                quest_action: Some(PaletteQuestAction::PrefillCommand),
                            });
                        }
                    } else if !tq.can_finish_now && !tq.turn_in_here {
                        let return_dest = tracked_snap
                            .as_ref()
                            .and_then(|s| s.active_destination_port(Some(tq.key.as_str())))
                            .map(|d| (d.port_id, d.port_label))
                            .or_else(|| {
                                let room = if !tq.next_room_entry.is_empty() {
                                    tq.next_room_entry.as_str()
                                } else {
                                    tq.checkpoints.last().map_or("", |c| c.room_entry.as_str())
                                };
                                let slug = super::quests::infer_station_port_from_room_entry(room)?;
                                let lbl = match slug {
                                    "ceres" => "Ceres Freeport",
                                    "stickney" => "Stickney Yards",
                                    other => other,
                                };
                                Some((slug.to_string(), lbl.to_string()))
                            });
                        if let Some((port_id, port_label)) = return_dest {
                            let plan_cmd = format!("+ship/plan {port_id}");
                            if pushed_suggested_cmd != plan_cmd.to_ascii_lowercase() {
                                let turn_in = if tq.turn_in_name.is_empty() {
                                    port_label.as_str()
                                } else {
                                    tq.turn_in_name.as_str()
                                };
                                let ore_badge = if mining_hold
                                    .as_ref()
                                    .is_some_and(|(line, _)| line.starts_with("[ORE HOLD READY]"))
                                {
                                    " [ORE HOLD READY]"
                                } else {
                                    ""
                                };
                                let label = format!("[>] Return -> {port_label}{ore_badge}");
                                let detail =
                                    format!("{plan_cmd} — Return to {turn_in} with mined ore");
                                let search = format!(
                                    "return sail plan {port_id} {port_label} {plan_cmd} mined ore quest"
                                );
                                consider(&search, &|| PaletteEntry {
                                    insert: plan_cmd.clone(),
                                    label: label.clone(),
                                    detail: detail.clone(),
                                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                                });
                            }
                        }
                    }
                }
            }

            if self.quests_snap.active.len() > 1 {
                let cur_idx = self
                    .quests_snap
                    .active
                    .iter()
                    .position(|item| item.key == tq.key)
                    .unwrap_or(0);
                let next_q =
                    &self.quests_snap.active[(cur_idx + 1) % self.quests_snap.active.len()];
                let search = format!("cycle switch tracked quest {}", next_q.title);
                consider(&search, &|| PaletteEntry {
                    insert: "/quests".to_string(),
                    label: format!(
                        "[~] Cycle Tracked Quest ({}/{})",
                        cur_idx + 1,
                        self.quests_snap.active.len()
                    ),
                    detail: format!("Switch tracker to {}", next_q.title),
                    quest_action: Some(PaletteQuestAction::CycleTracked),
                });
            }
        } else if let Some(next_guided) = self.quests_snap.next_guided_offer() {
            let next_step_badge = format!(" [Step {}/7]", next_guided.step);
            if let Some(hop) = self.port_walk.next_quest_hop() {
                let (route_base, search_head) = if hop.next_exit_command == "+ship/board" {
                    ("[>] Board Ship".to_string(), "board ship route walk")
                } else if hop.next_exit_command == "+ship/leave" {
                    ("[>] Cycle Ashore".to_string(), "ashore cycle leave route")
                } else if hop.next_exit_command == "+tv/bay in"
                    || hop.next_exit_command == "+tv/bay"
                {
                    (
                        "[>] Enter Vehicle Bay".to_string(),
                        "vehicle bay enter route walk",
                    )
                } else {
                    (
                        format!("[>] Walk -> {} ({}h)", hop.next_room_name, hop.hops),
                        "route walk",
                    )
                };
                let route_label = format!("{route_base}{next_step_badge}");
                let hop_word = if hop.hops == 1 { "hop" } else { "hops" };
                let detail = format!(
                    "{} {} to {} · {}",
                    hop.hops, hop_word, next_guided.giver_room_name, hop.next_exit_command
                );
                let search = format!(
                    "{search_head} {} {} {} next guided quest",
                    hop.next_room_name, next_guided.giver_room_name, hop.next_exit_command
                );
                consider(&search, &|| PaletteEntry {
                    insert: hop.next_exit_command.clone(),
                    label: route_label.clone(),
                    detail: detail.clone(),
                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                });
            }
            let cur_port = self
                .panels
                .get(CHART_FEED)
                .and_then(|v| {
                    v.pointer("/chart/vantage/port")
                        .and_then(Value::as_str)
                        .filter(|s| !s.is_empty())
                        .or_else(|| {
                            v.pointer("/chart/vantage/body")
                                .and_then(Value::as_str)
                                .filter(|s| !s.is_empty())
                        })
                })
                .or_else(|| self.port_walk.docked_port_slug())
                .or_else(|| self.port_walk.current_port_slug());
            if let Some(dest) = self.quests_snap.next_guided_offer_destination(cur_port) {
                let cmd = format!("+ship/plan {}", dest.port_id);
                let search = format!(
                    "sail plan {} {} next guided quest",
                    dest.port_id, dest.port_label
                );
                let label = format!("[>] Sail -> {}{next_step_badge}", dest.port_label);
                let pf_prefix = self
                    .port_walk
                    .quest_stowage_telemetry()
                    .filter(|_| !self.port_walk.settled_pad())
                    .and_then(|st| {
                        self.quests_snap
                            .next_guided_offer_preflight_line(&st, cur_port)
                            .map(|(_, ok)| {
                                if ok {
                                    "[PRE-FLIGHT OK] ".to_string()
                                } else if let Some(r) = cur_port.and_then(|p| {
                                    self.quests_snap.next_guided_offer_restock_need(&st, p)
                                }) {
                                    if self.port_walk.is_aboard_ship() {
                                        format!(
                                            "[CHECK BEFORE UNDOCK — Step ashore (+ship/leave) -> {}] ",
                                            r.room_name
                                        )
                                    } else {
                                        format!(
                                            "[CHECK BEFORE UNDOCK — Restock {} at {}] ",
                                            r.commodity_slug, r.room_name
                                        )
                                    }
                                } else {
                                    "[CHECK BEFORE UNDOCK] ".to_string()
                                }
                            })
                    })
                    .unwrap_or_default();
                let detail = format!("{pf_prefix}{cmd} — {}", dest.quest_title);
                consider(&search, &|| PaletteEntry {
                    insert: cmd.clone(),
                    label: label.clone(),
                    detail: detail.clone(),
                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                });
            }
            let search = format!(
                "next guided tour offer {} {} {} quest",
                next_guided.short_label, next_guided.giver_label, next_guided.giver_room_name
            );
            let label = format!(
                "[!] Next Guided ({}/7): {}",
                next_guided.step, next_guided.short_label
            );
            let detail = format!(
                "Speak with {} ({})",
                next_guided.giver_label, next_guided.giver_room_name
            );
            consider(&search, &|| PaletteEntry {
                insert: "/quests".to_string(),
                label: label.clone(),
                detail: detail.clone(),
                quest_action: Some(PaletteQuestAction::OpenDialog(QuestTab::Active, 0)),
            });
        } else if self.quests_snap.available.is_empty()
            && let Some(tour) = self.quests_snap.guided_tour_progress()
            && tour.all_done
        {
            let label = format!(
                "[*] Corridor Captain ({}/{}) — Jobs Board",
                tour.completed, tour.total
            );
            let detail = "+market/jobs — Browse corridor freight & mining contracts".to_string();
            let search =
                "corridor captain jobs board market +market/jobs guided tour complete quest";
            consider(search, &|| PaletteEntry {
                insert: "+market/jobs".to_string(),
                label: label.clone(),
                detail: detail.clone(),
                quest_action: Some(PaletteQuestAction::PrefillCommand),
            });
        }

        // 2. Active quest dialog shortcuts (ready-to-finish first), then guided-first available dialogs + quick-accept.
        for &idx in &active_indices {
            let q = &self.quests_snap.active[idx];
            let step_badge = guided_step_badge(&q.key);
            let search = format!("{} {} {} quest", q.title, q.next_step, q.turn_in_name);
            let needs_rec = quest_needs_rig_recovery(q);
            let badge = if needs_rec {
                "[!]"
            } else if q.can_finish_now || q.ready_to_finish {
                "[?]"
            } else {
                "[*]"
            };
            let tag_prefix = quest_readiness_tag(q)
                .map(|t| format!("{t} "))
                .unwrap_or_default();
            let detail = if q.next_step.is_empty() {
                format!("{tag_prefix}Quest — {}", q.turn_in_name)
            } else {
                format!("{tag_prefix}Quest — {}", q.next_step)
            };
            consider(&search, &|| PaletteEntry {
                insert: "/quests".to_string(),
                label: format!("{badge} {}{step_badge}", q.title),
                detail: detail.clone(),
                quest_action: Some(PaletteQuestAction::OpenDialog(QuestTab::Active, idx)),
            });
        }
        let mut available_indices: Vec<usize> = (0..self.quests_snap.available.len()).collect();
        available_indices.sort_by_key(|&idx| {
            let q = &self.quests_snap.available[idx];
            (u8::from(!is_guided_quest(&q.key, &q.category)), idx)
        });
        for idx in available_indices {
            let q = &self.quests_snap.available[idx];
            let step_badge = guided_step_badge(&q.key);
            let search = format!("{} {} quest", q.title, q.giver_name);
            consider(&search, &|| PaletteEntry {
                insert: "/quests".to_string(),
                label: format!("[!] {}{step_badge}", q.title),
                detail: format!("Quest offer — {}", q.giver_name),
                quest_action: Some(PaletteQuestAction::OpenDialog(QuestTab::Available, idx)),
            });
            if !q.accept_cmd.is_empty() {
                let accept_search =
                    format!("accept {} {} {} quest", q.title, q.giver_name, q.accept_cmd);
                consider(&accept_search, &|| PaletteEntry {
                    insert: q.accept_cmd.clone(),
                    label: format!("[!] Accept: {}{step_badge}", q.title),
                    detail: format!("{} — {}", q.accept_cmd, q.giver_name),
                    quest_action: Some(PaletteQuestAction::PrefillCommand),
                });
            }
        }
        // Waves GC / HV / IX / JX / KK / KZ: context-aware live Ground Combat,
        // 6-DOF Docking, Space Bridge, Replay / Live Observer, and Quick Nav actions
        // (respecting every Wreck / Docking / Cold / Unarmed / Dry / Non-Threat guard).
        let seated_ground = self
            .panels
            .get(COCKPIT_FEED)
            .filter(|c| {
                self.cockpit_seat && c.get("seated").and_then(Value::as_bool) != Some(false)
            })
            .cloned();
        if let Some(ref gf) = seated_ground {
            use super::ground_tactics as gt;
            if gt::is_ground_wrecked(gf) {
                consider("exit simulator pod sim leave", &|| PaletteEntry {
                    insert: "sim leave".to_string(),
                    label: "[Ground] Exit Simulator Pod".to_string(),
                    detail: "sim leave (Hull Wrecked)".to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        "sim leave".to_string(),
                    ])),
                });
                consider("copy ground wreck debrief", &|| PaletteEntry {
                    insert: String::new(),
                    label: "[Ground] Copy Wreck Debrief".to_string(),
                    detail: "OSC 52 clipboard".to_string(),
                    quest_action: Some(PaletteQuestAction::Local(
                        PaletteLocalAction::CopyGroundDebrief,
                    )),
                });
            } else {
                if gt::is_ground_reactor_cold(gf) {
                    consider("power up reactor startup", &|| PaletteEntry {
                        insert: "STARTUP".to_string(),
                        label: "[Ground] Power Up Reactor".to_string(),
                        detail: "STARTUP".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "STARTUP".to_string(),
                        ])),
                    });
                }
                if let Some(best) = gt::pick_best_hostile_designator(gf) {
                    let cmd = format!("LOCK {best}");
                    consider(&format!("lock best hostile {best}"), &|| PaletteEntry {
                        insert: cmd.clone(),
                        label: format!("[Ground] Lock Best Hostile ({best})"),
                        detail: cmd.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![cmd.clone()])),
                    });
                }
                if let Some(plan) = gt::evaluate_ground_volley_plan(gf) {
                    let mut lbl = if plan.trimmed_for_heat {
                        format!(
                            "[Ground] Safe Volley ({}/{})",
                            plan.included, plan.total_ready
                        )
                    } else {
                        format!("[Ground] Fire Volley All ({})", plan.total_ready)
                    };
                    // The entry only fills the line in; Enter on it is the second press.
                    if let Some(reason) = gt::locked_non_threat_reason(gf) {
                        lbl.push_str(&format!(" - lock is {}", reason.words()));
                    }
                    let detail = plan.commands.join(ORDER_JOINT);
                    let cmds = plan.commands;
                    consider("fire volley all safe", &|| PaletteEntry {
                        insert: cmds.first().cloned().unwrap_or_default(),
                        label: lbl.clone(),
                        detail: detail.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(cmds.clone())),
                    });
                }
                if !gt::is_ground_weapons_blocked(gf) {
                    let free = gt::is_ground_weapons_free(gf);
                    let cmd = if free { "FIRE HOLD" } else { "FIRE FREE" };
                    let lbl = if free {
                        "[Ground] Weapons Hold"
                    } else {
                        "[Ground] Weapons Free"
                    };
                    consider(&format!("weapons fire hold free {cmd}"), &|| PaletteEntry {
                        insert: cmd.to_string(),
                        label: lbl.to_string(),
                        detail: cmd.to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            cmd.to_string(),
                        ])),
                    });
                }
                if !gt::is_ground_motion_blocked(gf) {
                    consider("all stop speed 0", &|| PaletteEntry {
                        insert: "SPEED 0".to_string(),
                        label: "[Ground] All Stop".to_string(),
                        detail: "SPEED 0".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "SPEED 0".to_string(),
                        ])),
                    });
                    let evade = gt::build_evade_break_commands(gf);
                    if !evade.is_empty() {
                        let det = evade.join(" ; ");
                        consider("evade break reverse flank", &|| PaletteEntry {
                            insert: evade.first().cloned().unwrap_or_default(),
                            label: "[Ground] Evade Break (180° + Max)".to_string(),
                            detail: det.clone(),
                            quest_action: Some(PaletteQuestAction::SubmitCommands(evade.clone())),
                        });
                    }
                }
                let ambush = gt::build_ground_stance_commands(gf, "ambush");
                if !ambush.is_empty() {
                    let det = ambush.join(" ; ");
                    consider("ambush stance emcon off hold", &|| PaletteEntry {
                        insert: ambush.first().cloned().unwrap_or_default(),
                        label: "[Ground] Stance: Ambush".to_string(),
                        detail: det.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(ambush.clone())),
                    });
                }
                let assault = gt::build_ground_stance_commands(gf, "assault");
                if !assault.is_empty() {
                    let det = assault.join(" ; ");
                    consider("assault stance emcon on free", &|| PaletteEntry {
                        insert: assault.first().cloned().unwrap_or_default(),
                        label: "[Ground] Stance: Assault".to_string(),
                        detail: det.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(assault.clone())),
                    });
                }
                if let Some(lock) = gf.get("lock_designator").and_then(Value::as_str) {
                    let cmd = format!("SCAN {lock}");
                    consider(&format!("scan locked target {lock}"), &|| PaletteEntry {
                        insert: cmd.clone(),
                        label: format!("[Ground] Scan Target ({lock})"),
                        detail: cmd.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![cmd.clone()])),
                    });
                }
                consider("exit simulator pod sim leave", &|| PaletteEntry {
                    insert: "sim leave".to_string(),
                    label: "[Ground] Exit Simulator Pod".to_string(),
                    detail: "sim leave".to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        "sim leave".to_string(),
                    ])),
                });
            }
        } else if self.pixel.docking_active() {
            if let Some(s) = self.pixel.docking_session() {
                let overspeed = s.pose.vz_mmps > super::space_tactics::DOCK_GATE_CLOS_MAX_MMPS;
                let lbl = if overspeed {
                    "[Docking] Emergency Closure Brake!"
                } else {
                    "[Docking] Closure Brake"
                };
                consider("emergency closure brake docking", &|| PaletteEntry {
                    insert: String::new(),
                    label: lbl.to_string(),
                    detail: "RCS reverse pulse [F]".to_string(),
                    quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::DockingBrake)),
                });
                consider("toggle docking dampeners", &|| PaletteEntry {
                    insert: String::new(),
                    label: "[Docking] Toggle RCS Dampeners".to_string(),
                    detail: "Coupled / Free [X]".to_string(),
                    quest_action: Some(PaletteQuestAction::Local(
                        PaletteLocalAction::DockingToggleDampeners,
                    )),
                });
            }
            consider("abort 6-dof docking", &|| PaletteEntry {
                insert: "+helm/dock abort".to_string(),
                label: "[Docking] Abort 6-DOF Docking".to_string(),
                detail: "+helm/dock abort".to_string(),
                quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                    "+helm/dock abort".to_string(),
                ])),
            });
        } else if let Some(space_val) = self
            .panels
            .get(mush_pixel::space_cockpit::SPACE_COCKPIT_FEED)
            .cloned()
        {
            use super::space_tactics as st;
            let snap = st::SpaceFireSnapshot::decode(&space_val);
            let holo = self.panels.get(mush_pixel::holotank::SPACE_HOLOTANK_FEED);
            let contacts = st::extract_orbital_contacts(Some(&space_val), holo);
            let non_threat = snap.lock_id.as_deref().is_none_or(|lid| {
                contacts
                    .iter()
                    .find(|c| c.id.eq_ignore_ascii_case(lid))
                    .is_none_or(st::OrbitalContact::is_non_threat)
            });
            if !snap.is_wrecked() {
                let alpha = st::evaluate_space_alpha_strike(
                    &snap,
                    non_threat,
                    false,
                    self.pixel.space_salvo(),
                );
                if alpha.len() >= 2 {
                    let det = alpha.join(" ; ");
                    consider("alpha strike space fire all", &|| PaletteEntry {
                        insert: alpha.first().cloned().unwrap_or_default(),
                        label: format!("[Space] Alpha Strike ({} mounts)", alpha.len()),
                        detail: det.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(alpha.clone())),
                    });
                }
                if st::has_ready_offensive_family(&snap, "laser", non_threat, false) {
                    consider("fire space beam lasers", &|| PaletteEntry {
                        insert: "+tac/beam".to_string(),
                        label: "[Space] Fire Beam Lasers".to_string(),
                        detail: "+tac/beam".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "+tac/beam".to_string(),
                        ])),
                    });
                }
                if st::has_ready_offensive_family(&snap, "spinal", non_threat, false) {
                    consider("fire space railgun spinal", &|| PaletteEntry {
                        insert: "+tac/railgun".to_string(),
                        label: "[Space] Fire Spinal Railgun".to_string(),
                        detail: "+tac/railgun".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "+tac/railgun".to_string(),
                        ])),
                    });
                }
                if st::has_ready_offensive_family(&snap, "tubes", non_threat, false) {
                    consider("launch space torpedo", &|| PaletteEntry {
                        insert: "+tac/torp".to_string(),
                        label: "[Space] Launch Torpedo".to_string(),
                        detail: "+tac/torp".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "+tac/torp".to_string(),
                        ])),
                    });
                }
                consider("space tactical scan", &|| PaletteEntry {
                    insert: "+tac/scan".to_string(),
                    label: "[Space] Tactical Scan".to_string(),
                    detail: "+tac/scan".to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        "+tac/scan".to_string(),
                    ])),
                });
                let pdc_cmd = if snap.pdc_mode == Some(st::SpacePdcMode::Auto) {
                    "+tac/pdc manual"
                } else {
                    "+tac/pdc auto"
                };
                consider("space pdc point defense auto", &|| PaletteEntry {
                    insert: pdc_cmd.to_string(),
                    label: format!("[Space] Switch PDC ({pdc_cmd})"),
                    detail: pdc_cmd.to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        pdc_cmd.to_string(),
                    ])),
                });
                let next_emcon = super::space_tactics::next_space_emcon(&snap.emcon);
                let emcon_cmd = format!("+helm/emcon {next_emcon}");
                consider("space cycle emcon posture", &|| PaletteEntry {
                    insert: emcon_cmd.clone(),
                    label: format!("[Space] EMCON -> {next_emcon}"),
                    detail: emcon_cmd.clone(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![emcon_cmd.clone()])),
                });
                if snap.thrust_permille > 0 {
                    consider("cut torch thrust 0", &|| PaletteEntry {
                        insert: "+helm/thrust 0".to_string(),
                        label: "[Space] Cut Torch Thrust".to_string(),
                        detail: "+helm/thrust 0".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "+helm/thrust 0".to_string(),
                        ])),
                    });
                }
                if !snap.is_zero_dv() && snap.free_flight != Some(false) {
                    consider("align prograde helm guidance", &|| PaletteEntry {
                        insert: "+helm/guidance prograde".to_string(),
                        label: "[Space] Align Prograde".to_string(),
                        detail: "+helm/guidance prograde".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "+helm/guidance prograde".to_string(),
                        ])),
                    });
                    consider("flip retrograde helm guidance", &|| PaletteEntry {
                        insert: "+helm/guidance retrograde".to_string(),
                        label: "[Space] Flip Retrograde".to_string(),
                        detail: "+helm/guidance retrograde".to_string(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                            "+helm/guidance retrograde".to_string(),
                        ])),
                    });
                }
                if !snap.is_zero_dv()
                    && let Some(lid) = self.pixel.target_rock(&contacts, &snap)
                {
                    let mcmd = format!("+helm/match {lid}");
                    consider(&format!("match velocity lock {lid}"), &|| PaletteEntry {
                        insert: mcmd.clone(),
                        label: format!("[Space] Match Pocket ({lid})"),
                        detail: mcmd.clone(),
                        quest_action: Some(PaletteQuestAction::SubmitCommands(vec![mcmd.clone()])),
                    });
                }
                consider("battle stations doctrine", &|| PaletteEntry {
                    insert: "+helm/emcon combat".to_string(),
                    label: "[Space] Doctrine: Battle Stations".to_string(),
                    detail: "+helm/emcon combat ; +tac/pdc auto ; +tac/scan".to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        "+helm/emcon combat".to_string(),
                        "+tac/pdc auto".to_string(),
                        "+tac/scan".to_string(),
                    ])),
                });
                consider("silent running doctrine", &|| PaletteEntry {
                    insert: "+helm/emcon ghost".to_string(),
                    label: "[Space] Doctrine: Silent Running".to_string(),
                    detail: "+helm/emcon ghost ; +helm/thrust 0".to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        "+helm/emcon ghost".to_string(),
                        "+helm/thrust 0".to_string(),
                    ])),
                });
            }
            consider("copy space engagement log", &|| PaletteEntry {
                insert: String::new(),
                label: "[Space] Copy Engagement Log".to_string(),
                detail: "OSC 52 clipboard".to_string(),
                quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::CopySpaceLog)),
            });
        }
        if let Some(picture) = self.picture {
            if picture.live {
                consider("stop live match watch observer", &|| PaletteEntry {
                    insert: "@arena/watch off".to_string(),
                    label: "[Observer] Stop Live Match Watch".to_string(),
                    detail: "@arena/watch off".to_string(),
                    quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                        "@arena/watch off".to_string(),
                    ])),
                });
            } else if let Some(doc) = self.replay_document(picture.match_id) {
                let end_ms = doc.end_ms();
                let has_hl = !doc.combat_highlight_times_ms().is_empty();
                let has_wrecks = !doc.destroyed().is_empty();
                let has_top = doc.scorecard().top_gun.is_some();
                if end_ms > 0 {
                    consider("replay play pause", &|| PaletteEntry {
                        insert: String::new(),
                        label: "[Replay] Play / Pause".to_string(),
                        detail: "Space".to_string(),
                        quest_action: Some(PaletteQuestAction::Local(
                            PaletteLocalAction::ReplayTogglePlay,
                        )),
                    });
                    consider("replay restart start", &|| PaletteEntry {
                        insert: String::new(),
                        label: "[Replay] Restart from 0:00".to_string(),
                        detail: "r".to_string(),
                        quest_action: Some(PaletteQuestAction::Local(
                            PaletteLocalAction::ReplayRestart,
                        )),
                    });
                    if has_hl {
                        consider("replay next combat highlight hit", &|| PaletteEntry {
                            insert: String::new(),
                            label: "[Replay] Next Combat Highlight".to_string(),
                            detail: "n".to_string(),
                            quest_action: Some(PaletteQuestAction::Local(
                                PaletteLocalAction::ReplayNextHighlight,
                            )),
                        });
                        consider("replay prev combat highlight hit", &|| PaletteEntry {
                            insert: String::new(),
                            label: "[Replay] Prev Combat Highlight".to_string(),
                            detail: "N".to_string(),
                            quest_action: Some(PaletteQuestAction::Local(
                                PaletteLocalAction::ReplayPrevHighlight,
                            )),
                        });
                    }
                    if has_wrecks {
                        consider("replay next wreck kill", &|| PaletteEntry {
                            insert: String::new(),
                            label: "[Replay] Next Wreck".to_string(),
                            detail: "w".to_string(),
                            quest_action: Some(PaletteQuestAction::Local(
                                PaletteLocalAction::ReplayNextWreck,
                            )),
                        });
                        consider("replay prev wreck kill", &|| PaletteEntry {
                            insert: String::new(),
                            label: "[Replay] Prev Wreck".to_string(),
                            detail: "W".to_string(),
                            quest_action: Some(PaletteQuestAction::Local(
                                PaletteLocalAction::ReplayPrevWreck,
                            )),
                        });
                    }
                }
                if has_top {
                    consider("replay focus top gun", &|| PaletteEntry {
                        insert: String::new(),
                        label: "[Replay] Focus Top Gun".to_string(),
                        detail: "g".to_string(),
                        quest_action: Some(PaletteQuestAction::Local(
                            PaletteLocalAction::ReplayFocusTopGun,
                        )),
                    });
                }
                consider("replay copy after action report aar", &|| PaletteEntry {
                    insert: String::new(),
                    label: "[Replay] Copy After-Action Report (AAR)".to_string(),
                    detail: "OSC 52 clipboard [C]".to_string(),
                    quest_action: Some(PaletteQuestAction::Local(
                        PaletteLocalAction::ReplayCopyAar,
                    )),
                });
            }
        }
        consider("open solar chart nav alt+c", &|| PaletteEntry {
            insert: String::new(),
            label: "[Nav] Open Solar Chart".to_string(),
            detail: "Alt+c".to_string(),
            quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::SwitchScreen(
                CHART_SCREEN.0,
            ))),
        });
        consider("open surface quarry mining alt+q", &|| PaletteEntry {
            insert: String::new(),
            label: "[Nav] Open Surface Quarry".to_string(),
            detail: "Alt+q".to_string(),
            quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::SwitchScreen(
                QUARRY_SCREEN.0,
            ))),
        });
        consider("open mind market alt+m", &|| PaletteEntry {
            insert: String::new(),
            label: "[Nav] Open Mind Market".to_string(),
            detail: "Alt+m".to_string(),
            quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::SwitchScreen(
                MARKET_SCREEN.0,
            ))),
        });
        consider("open port services drawer ctrl+t", &|| PaletteEntry {
            insert: String::new(),
            label: "[Nav] Open Port Services Drawer".to_string(),
            detail: "Ctrl+T".to_string(),
            quest_action: Some(PaletteQuestAction::Local(
                PaletteLocalAction::TogglePortDrawer,
            )),
        });
        consider("open quest journal f11", &|| PaletteEntry {
            insert: String::new(),
            label: "[Nav] Open Quest Journal".to_string(),
            detail: "F11".to_string(),
            quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::OpenQuests)),
        });
        consider("open mind workshop f10", &|| PaletteEntry {
            insert: String::new(),
            label: "[Nav] Open Mind Workshop".to_string(),
            detail: "F10".to_string(),
            quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::OpenWorkshop)),
        });
        consider(
            "open world affairs desk factions clocks territory compliance intel build f12",
            &|| PaletteEntry {
                insert: String::new(),
                label: "[World] World Affairs Desk (Factions/Clocks/Intel/Build)".to_string(),
                detail: "F12".to_string(),
                quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::OpenWorldDesk)),
            },
        );
        consider(
            "open squad operations desk party relay foundry muster field rigs ctrl+b",
            &|| PaletteEntry {
                insert: String::new(),
                label: "[Ops] Squad & Operations Desk (Party/Relay/Muster/Field)".to_string(),
                detail: "Ctrl+B".to_string(),
                quest_action: Some(PaletteQuestAction::Local(PaletteLocalAction::OpenSquadDesk)),
            },
        );
        consider(
            "open character avatar customizer appearance outfit colors ctrl+f",
            &|| PaletteEntry {
                insert: String::new(),
                label: "[Avatar] Character Avatar Customizer".to_string(),
                detail: "Ctrl+F".to_string(),
                quest_action: Some(PaletteQuestAction::Local(
                    PaletteLocalAction::OpenAvatarModal,
                )),
            },
        );
        consider("open cargo hold port locker transfer turnaround", &|| {
            PaletteEntry {
                insert: String::new(),
                label: "[Port] Cargo Hold & Port Locker Transfer".to_string(),
                detail: "Hold/Locker".to_string(),
                quest_action: Some(PaletteQuestAction::Local(
                    PaletteLocalAction::OpenPortLocker,
                )),
            }
        });
        consider(
            "open daily bulletin arbitrage planner trade route loop",
            &|| PaletteEntry {
                insert: String::new(),
                label: "[Port] Daily Bulletin Arbitrage Planner".to_string(),
                detail: "Arbitrage".to_string(),
                quest_action: Some(PaletteQuestAction::Local(
                    PaletteLocalAction::OpenPortArbitrage,
                )),
            },
        );
        let mut entries = prefix;
        entries.extend(rest);
        entries.truncate(max_entries);
        if let Some(p) = &mut self.palette {
            p.entries = entries;
            p.selected = 0;
        }
    }

    /// Replace the `/query` with the highlighted entry (a client-local
    /// command keeps its slash) and close the palette. An entry that promises
    /// several orders fills in all of them (B-138). `true` when the line
    /// changed or a local action was executed.
    ///
    /// B-106: `Tab` (`allow_local_exec == false`) only fills the composer line
    /// and never submits commands or triggers actions. `SubmitCommands` entries
    /// always prefill into the composer (D-I-18) so selecting a combat/sim entry
    /// never fires unconfirmed on one keypress.
    fn pick_palette(&mut self, r: &mut InputResult, allow_local_exec: bool) -> bool {
        let Some(p) = self.palette.take() else {
            return false;
        };
        let Some(e) = p.entries.get(p.selected).cloned() else {
            return false;
        };
        if let Some(action) = e.quest_action {
            match action {
                PaletteQuestAction::SubmitCommands(cmds) => {
                    let fill = if cmds.len() > 1 {
                        cmds.join(ORDER_JOINT)
                    } else if !e.insert.trim().is_empty() {
                        e.insert
                    } else {
                        cmds.into_iter().next().unwrap_or_default()
                    };
                    if !fill.is_empty() {
                        self.line.set(&fill);
                        return true;
                    }
                    return false;
                }
                _ if !allow_local_exec => {
                    if !e.insert.trim().is_empty() {
                        self.line.set(&e.insert);
                        return true;
                    }
                    return false;
                }
                PaletteQuestAction::OpenDialog(tab, idx) => {
                    self.line.clear();
                    self.leave_input(false);
                    self.quests_overlay.open_tab_index(tab, idx);
                    return true;
                }
                PaletteQuestAction::CycleTracked => {
                    self.line.clear();
                    self.leave_input(false);
                    self.quests_overlay.cycle_tracked(&self.quests_snap);
                    self.sync_port_walk_quest_state();
                    if let Some(tq) = self
                        .quests_snap
                        .ordered_active(self.quests_overlay.tracked_key.as_deref())
                        .into_iter()
                        .next()
                    {
                        let title = sanitize(&tq.title);
                        self.push_local_line(&format!("[QUEST] Now tracking: {title}"));
                    }
                    return true;
                }
                PaletteQuestAction::Local(local) => {
                    self.line.clear();
                    self.leave_input(false);
                    match local {
                        PaletteLocalAction::ReplayTogglePlay => {
                            self.pixel.replay_toggle_play(Instant::now());
                        }
                        PaletteLocalAction::ReplayRestart => {
                            self.pixel.replay_restart(Instant::now());
                            self.pixel_replay_follow(false);
                        }
                        PaletteLocalAction::ReplayNextHighlight => {
                            let _ = self.pixel_replay_key(Key::Char('n'), r);
                        }
                        PaletteLocalAction::ReplayPrevHighlight => {
                            let _ = self.pixel_replay_key(Key::Char('N'), r);
                        }
                        PaletteLocalAction::ReplayNextWreck => {
                            let _ = self.pixel_replay_key(Key::Char('w'), r);
                        }
                        PaletteLocalAction::ReplayPrevWreck => {
                            let _ = self.pixel_replay_key(Key::Char('W'), r);
                        }
                        PaletteLocalAction::ReplayFocusTopGun => {
                            let _ = self.pixel_replay_key(Key::Char('g'), r);
                        }
                        PaletteLocalAction::ReplayCopyAar => {
                            let _ = self.pixel_replay_key(Key::Char('C'), r);
                        }
                        PaletteLocalAction::CopySpaceLog => {
                            let export = self.space_log.format_export();
                            self.queue_osc52_copy(
                                &export,
                                "Copied space engagement log to clipboard.",
                            );
                        }
                        PaletteLocalAction::CopyGroundDebrief => {
                            if let Some(c) = self.panels.get(COCKPIT_FEED) {
                                let rep = super::ground_tactics::format_ground_wreck_debrief(c);
                                self.queue_osc52_copy(
                                    &rep,
                                    "Copied ground wreck debrief to clipboard.",
                                );
                            }
                        }
                        PaletteLocalAction::DockingBrake => {
                            self.docking_order('f', "DOCK CLOSURE REVERSE", r);
                        }
                        PaletteLocalAction::DockingToggleDampeners => {
                            self.docking_order('x', "DOCK DAMPENERS TOGGLE", r);
                        }
                        PaletteLocalAction::SwitchScreen(id) => {
                            self.switch_screen(id, r);
                        }
                        PaletteLocalAction::OpenQuests => {
                            self.open_quests(r);
                        }
                        PaletteLocalAction::OpenWorkshop => {
                            self.open_workshop(r);
                        }
                        PaletteLocalAction::TogglePortDrawer => {
                            self.switch_screen(1, r);
                            let mut queries = Vec::new();
                            self.port_walk.toggle_contextual_drawer(
                                &self.manifest.panels,
                                &mut queries,
                                Instant::now(),
                            );
                            r.extend_queries(queries);
                        }
                        PaletteLocalAction::OpenPortLocker => {
                            self.switch_screen(1, r);
                            let mut queries = Vec::new();
                            self.port_walk.open_trade_subtab(
                                2,
                                &self.manifest.panels,
                                &mut queries,
                                Instant::now(),
                            );
                            r.extend_queries(queries);
                        }
                        PaletteLocalAction::OpenPortArbitrage => {
                            self.switch_screen(1, r);
                            let mut queries = Vec::new();
                            self.port_walk.open_trade_subtab(
                                3,
                                &self.manifest.panels,
                                &mut queries,
                                Instant::now(),
                            );
                            r.extend_queries(queries);
                        }
                        PaletteLocalAction::OpenAvatarModal => {
                            self.open_avatar_modal(r);
                        }
                        PaletteLocalAction::OpenWorldDesk => {
                            self.open_world_desk(r);
                        }
                        PaletteLocalAction::OpenSquadDesk => {
                            self.open_squad_desk(r);
                        }
                    }
                    return true;
                }
                PaletteQuestAction::PrefillCommand => {}
            }
        }
        if e.insert != self.line.text() {
            self.line.set(&e.insert);
            true
        } else {
            false
        }
    }

    /// Tab completion over `commands.list`: complete the first word to the
    /// first command it prefixes.
    fn complete(&mut self) {
        #[cfg(test)]
        {
            self.complete_runs += 1;
        }
        let text = self.line.text();
        if text.is_empty() {
            return;
        }
        if let Some(rest) = text.strip_prefix("+roll ") {
            // I6: a trait inside a roll line — the token after the last
            // space or `+`, against the sheet's categorised dotted fields.
            let start = rest.rfind([' ', '+']).map_or(0, |i| i + 1);
            let token = rest[start..].to_lowercase();
            if token.is_empty() {
                return;
            }
            let best = self
                .sheet_traits()
                .into_iter()
                .filter(|t| t.starts_with(&token))
                .min();
            if let Some(t) = best {
                let head = &rest[..start];
                self.line.set(&format!("+roll {head}{t}"));
            }
            return;
        }
        if text.contains(' ') {
            return;
        }
        let lower = text.to_lowercase();
        let best = self
            .commands
            .iter()
            .filter(|c| c.name.to_lowercase().starts_with(&lower))
            .map(|c| c.name.as_str())
            .min()
            .map(str::to_owned);
        if let Some(m) = best {
            self.line.set(&format!("{m} "));
        }
    }

    /// The sheet's rollable traits (I6): every dotted field with a
    /// `category`, lowercased, from the first `.sheet` keyframe held. The
    /// schema is the only source; nothing here names a trait.
    fn sheet_traits(&self) -> Vec<String> {
        let Some(sheet) = self.panels.sheet() else {
            return Vec::new();
        };
        let mut out = Vec::new();
        let sections = sheet
            .get("schema")
            .and_then(|s| s.get("sections"))
            .and_then(Value::as_array);
        for section in sections.into_iter().flatten() {
            let Some(fields) = section.get("fields").and_then(Value::as_array) else {
                continue;
            };
            for f in fields {
                let dots = f
                    .get("ty")
                    .and_then(|t| t.get("kind"))
                    .and_then(Value::as_str)
                    == Some("dots");
                let categorised = f.get("category").and_then(Value::as_str).is_some();
                if dots
                    && categorised
                    && let Some(id) = f.get("id").and_then(Value::as_str)
                {
                    out.push(id.to_lowercase());
                }
            }
        }
        out
    }

    // ---- rows and layout --------------------------------------------------

    fn render_ctx(&self) -> RenderCtx<'_> {
        RenderCtx {
            theme: &self.theme,
            depth: self.caps.color,
            utf8: self.caps.utf8,
            store: &self.panels,
            selected_channel: None,
            pane: None,
            picture: self.picture.as_ref(),
        }
    }

    /// The rows a pane shows right now.
    ///
    /// **16b cut Q.4** added `area`, the pane's inner `(width, height)` where
    /// the caller has one: [`Self::draw_pane`] passes the rect it is about to
    /// paint into, and the input paths — scrolling, jumping, the highlighted
    /// row — pass `None`, because they ask what the rows ARE and not how many
    /// of them fit. Three renderers read it (`RenderCtx::pane`): the cockpit
    /// map, which sizes its window and sheds its chrome by it; since 16b cut
    /// B.3, the cockpit's notices pane, which answers the tail of its ring
    /// that fits; and, since 16b cut AB.1, the cockpit's damage pane, which
    /// packs each section's facet cells into rows of the pane's width (so its
    /// rows here with `None` are fewer than the rows it paints). None of the
    /// three is selectable, so no input path ever needs it: their scroll is a
    /// bare offset, clamped when the pane is painted.
    fn pane_rows(&self, spec: &PaneSpec, area: Option<(u16, u16)>) -> PaneRows {
        let ctx = RenderCtx {
            pane: area,
            ..self.render_ctx()
        };
        match spec.content {
            PaneContent::Scrollback | PaneContent::Who => PaneRows::default(),
            PaneContent::Panel { feed, render } => {
                let feed = self.resolve_feed(feed);
                if feed == SITE_MAP_FEED && spec.id == PaneId("readings") {
                    let data = self.panels.get(feed).unwrap_or(&Value::Null);
                    let tracked = self.quests_overlay.tracked_key.as_deref();
                    let tracked_q = self.quests_snap.ordered_active(tracked).into_iter().next();
                    let mining = self.quests_snap.surface_mining_status(tracked);
                    let return_dest =
                        self.quests_snap
                            .active_destination_port(tracked)
                            .or_else(|| {
                                let m = mining.as_ref()?;
                                if !m.mine_done {
                                    return None;
                                }
                                let slug = tracked_q
                                    .and_then(|q| {
                                        super::quests::infer_station_port_from_room_entry(
                                            &q.next_room_entry,
                                        )
                                    })
                                    .unwrap_or("ceres");
                                let lbl = match slug {
                                    "stickney" => "Stickney Yards",
                                    "luna" => "Aitken Basin",
                                    "deimos" => "Voltaire Base",
                                    "titan" => "Ligeia Dock",
                                    _ => "Ceres Freeport",
                                };
                                Some(super::quests::QuestDestinationHint {
                                    quest_title: m.quest_title.clone(),
                                    port_id: slug.to_string(),
                                    port_label: lbl.to_string(),
                                })
                            });
                    let step_badge = tracked_q
                        .map(|q| guided_step_badge(&q.key))
                        .unwrap_or_default();
                    let stowage = self.port_walk.quest_stowage_telemetry();
                    let ore_stowed = mining
                        .as_ref()
                        .zip(stowage.as_ref())
                        .and_then(|(m, st)| m.ore_stowed(st.commodity_qty(&m.target_ore_slug)));
                    let ore_payout = self.port_walk.best_ore_payout_hint();
                    return render_quarry_side_rows_with_quest_context(
                        data,
                        &ctx,
                        &QuarryQuestContext {
                            quest_mining: mining.as_ref(),
                            return_dest: return_dest.as_ref(),
                            step_badge: &step_badge,
                            ore_stowed,
                            show_pipeline: true,
                            ore_payout_hint: ore_payout.as_deref(),
                        },
                    );
                }
                if feed == CHART_FEED
                    && spec.id == PaneId("tables")
                    && let Some(data) = self.panels.get(feed)
                {
                    return self.render_chart_table_rows_with_context(data, &ctx);
                }
                match self.panels.get(feed) {
                    Some(data) => render(data, &ctx),
                    // A feed whose first keyframe is still in flight is
                    // honestly loading — except a `.unit` feed (interface plan
                    // I8), whose frame may never come: a refusal lands in the
                    // scrollback, which neither tactical screen shows, and a
                    // composition without the tactical module answers nothing
                    // at all. Its renderers have an honest empty state (the
                    // no-unit line, or the after-action ring when one has
                    // arrived), so hand them the empty frame rather than a
                    // spinner that never stops.
                    None if feed.ends_with(".unit") => render(&Value::Null, &ctx),
                    // Doc 20 cut SM.9: the quarry's renderers have an honest empty state (the
                    // "no map yet" sentence), and in the ground view the map pane draws a held
                    // `body.ground` before any `site.map` frame lands.
                    None if feed == SITE_MAP_FEED => render(&Value::Null, &ctx),
                    // 16b cut I.2: with a picture open and no cockpit frame held
                    // (a viewer who never sat and whose `arena.cockpit` answer
                    // has not landed), the cockpit's renderers are handed an
                    // unseated frame, which is what draws the replay.
                    None if feed == COCKPIT_FEED && self.picture.is_some() => {
                        render(&serde_json::json!({ "seated": false }), &ctx)
                    }
                    // A module feed this server does not publish at all (the
                    // contacts table on a server without the propagation
                    // layer) is declared-empty, not loading: nothing will ever
                    // arrive.
                    None if feed.contains('.')
                        && !self.manifest.panels.is_empty()
                        && !manifest_has(&self.manifest, feed) =>
                    {
                        PaneRows::placeholder("(not published by this server)")
                    }
                    None => loading(),
                }
            }
            PaneContent::View { view, render } => match self.panels.get(view) {
                Some(data) => render(data, &ctx),
                None => loading(),
            },
            PaneContent::Sheet => match self.panels.sheet() {
                Some(data) => {
                    let mut rows = render_sheet_rows(data, &ctx);
                    let tracked = self.quests_overlay.tracked_key.as_deref();
                    let stow = self.port_walk.quest_stowage_telemetry();
                    let cur_port = self.port_walk.current_port_slug();
                    for line in render_quest_sheet_lines_full(
                        &self.quests_snap,
                        tracked,
                        stow.as_ref(),
                        cur_port,
                    ) {
                        rows.rows.push(PaneRow::plain(line));
                    }
                    for line in self.port_walk.sim_honors_sheet_lines() {
                        rows.rows.push(PaneRow::plain(line));
                    }
                    if let Some(parts) = &self.avatar_modal.parts {
                        // The sheet is the one pane of its screen: all but the frame and its margin.
                        let width = usize::from(self.caps.width.saturating_sub(4));
                        rows.rows.push(PaneRow::plain(Line::from("")));
                        rows.rows
                            .extend(parts.rows(width).into_iter().map(PaneRow::plain));
                    }
                    rows
                }
                None => loading(),
            },
            PaneContent::Channels { ic } => match self.panels.get("comsys") {
                Some(data) => {
                    render_channels_rows(data, &ctx, ic, &|name| self.panels.unread_of(name))
                }
                None => loading(),
            },
            PaneContent::Backlog => {
                let channel = self.selected_channel();
                let msgs = channel
                    .as_deref()
                    .map(|c| self.panels.backlog(c))
                    .unwrap_or_default();
                render_backlog_rows(&msgs, channel.as_deref())
            }
            PaneContent::Rolls => {
                let rolls: Vec<Value> = self.panels.rolls().iter().cloned().collect();
                render_rolls_rows(&rolls)
            }
            PaneContent::Vitals => render_vitals_rows(&self.panels.vitals(), self.caps.utf8),
            PaneContent::Placeholder(text) => PaneRows::placeholder(text),
        }
    }

    /// The panes of the active screen that fit `area`, honouring the drop
    /// rule: the screen's `degrade` order while a column would be starved,
    /// then the main column alone.
    ///
    /// Since 16b cut AB.1 nothing is painted narrower than
    /// [`FLOOR_COLS`], and every screen fits side
    /// by side at that width, so what this drops on a painted frame it drops
    /// for HEIGHT. It stays a pure function of the rect: the tests still ask it
    /// about rects below the floor, as a mechanism.
    fn visible_panes(&self, area: Rect) -> Vec<PaneSpec> {
        let screen = self.screen();
        let mut panes: Vec<PaneSpec> = screen.panes.clone();
        let fits = |panes: &[PaneSpec]| {
            let col_w = |slot: PaneSlot| {
                panes
                    .iter()
                    .filter(|p| p.slot == slot)
                    .map(|p| p.min_w)
                    .max()
                    .unwrap_or(0)
            };
            let main_min = panes
                .iter()
                .filter(|p| p.slot == PaneSlot::Main)
                .map(|p| p.min_w)
                .max()
                .unwrap_or(0);
            let width_ok = col_w(PaneSlot::Left) + col_w(PaneSlot::Right) + main_min <= area.width;
            let height_ok = |slot: PaneSlot| {
                let need: u16 = panes
                    .iter()
                    .filter(|p| p.slot == slot)
                    .map(|p| p.min_h + 2)
                    .sum();
                need <= area.height
            };
            width_ok
                && height_ok(PaneSlot::Left)
                && height_ok(PaneSlot::Right)
                && height_ok(PaneSlot::Main)
        };
        for drop in &screen.degrade {
            if fits(&panes) {
                break;
            }
            panes.retain(|p| p.id != *drop);
        }
        if !fits(&panes) {
            // Keep only the main column as a last resort.
            panes.retain(|p| p.slot == PaneSlot::Main);
        }
        panes
    }

    // ---- drawing ------------------------------------------------------------

    /// Paint one frame into `frame`.
    pub fn draw(&mut self, frame: &mut Frame<'_>) {
        // A click acts only on what this paint draws, so what the last one drew is forgotten first.
        self.last_tab_hits = None;
        self.last_offer_bar_hits = None;
        self.last_action_bar_hits = None;
        let area = frame.area();
        if area.width == 0 || area.height == 0 {
            return;
        }
        let now = self.now();
        // An old offer leaves the bar: at its own expiry, or an hour after it came.
        self.chat_offers.retain_mut(|o| {
            let until = *o
                .expires_at
                .get_or_insert(now.saturating_add(CHAT_OFFER_LIFE_S));
            until >= now
        });
        // Doc 21 cut G.12b: screen 0's picture where the state says.
        self.pixel_sync();
        // Doc 20 cut SM.9 (the 0z ruling 1): the quarry map places the viewer's moving rigs by
        // the clock of this paint.
        if self.panels.quarry().now != now {
            let mut view = self.panels.quarry().clone();
            view.now = now;
            self.panels.set_quarry(view);
        }
        self.thinking.retain(|(_, at)| now - at < THINKING_TTL_S);
        self.composing.retain(|(_, at)| now - at < COMPOSING_TTL_S);
        // **The floor** (16b cut AB.1, 16c `Q-AB1`): narrower than
        // `FLOOR_COLS` no screen is laid out, so none is drawn — one sentence
        // and the box instead of a contorted cockpit. It comes BEFORE the
        // notice sweep below, because the scene tail is not in view and a
        // notice that lands now has not been seen. Nothing here touches the
        // screen, the focus, the scroll anchors or the line, so the resize
        // repaint that follows a wider window (`window_change_request`) draws
        // the screen the player was on exactly as they left it.
        if area.width < FLOOR_COLS {
            self.draw_floor(frame, area);
            return;
        }
        if self.pixel.is_active() {
            self.draw_pixel(frame, area);
            return;
        }
        // The scene tail is the terminal's notice surface: while it is in view
        // (following the tail on a screen that shows the scrollback), notices
        // are seen as they land, so the unseen count clears (I11).
        if self.scroll_off == 0
            && self
                .screen()
                .panes
                .iter()
                .any(|p| matches!(p.content, PaneContent::Scrollback))
        {
            self.notice_unseen = 0;
        }
        let chrome = area.height >= MIN_CHROME_ROWS;
        let vitals = self.panels.vitals();
        let gauge_h = u16::from(chrome && !vitals.is_empty());
        let chrome_h = u16::from(chrome);
        let input_h = INPUT_H.min(area.height);
        let [
            tabs_area,
            status_area,
            body_area,
            gauge_area,
            input_area,
            legend_area,
        ] = Layout::vertical([
            Constraint::Length(chrome_h),
            Constraint::Length(chrome_h),
            Constraint::Min(0),
            Constraint::Length(gauge_h),
            Constraint::Length(input_h),
            Constraint::Length(chrome_h),
        ])
        .areas(area);
        if chrome {
            self.draw_tabs(frame, tabs_area, now);
            self.draw_status(frame, status_area);
            self.draw_legend(frame, legend_area);
        }
        if gauge_h > 0 {
            frame.render_widget(
                Paragraph::new(vitals_line(
                    &vitals,
                    self.caps.utf8,
                    gauge_area.width as usize,
                    self.manifest.character.as_deref(),
                )),
                gauge_area,
            );
        }
        let body_area = if self.active == QUARRY_SCREEN
            && body_area.height >= 6
            && let Some(qm) = self
                .quests_snap
                .surface_mining_status(self.quests_overlay.tracked_key.as_deref())
        {
            let [quest_bar, rest] =
                Layout::vertical([Constraint::Length(1), Constraint::Min(0)]).areas(body_area);
            let chk = |done: bool| {
                if done {
                    if self.caps.utf8 { "[✓]" } else { "[x]" }
                } else {
                    "[ ]"
                }
            };
            let tracked_q = self.quests_overlay.tracked_key.as_deref();
            let tracked_quest = self
                .quests_snap
                .ordered_active(tracked_q)
                .into_iter()
                .next();
            let step_badge = tracked_quest
                .map(|q| super::quests::guided_step_badge(&q.key))
                .unwrap_or_default();
            let mut spans = vec![
                Span::styled(
                    " [QUEST] ",
                    Style::default()
                        .fg(Color::Yellow)
                        .add_modifier(Modifier::BOLD),
                ),
                Span::styled(
                    format!("{}{step_badge}  ", qm.quest_title),
                    Style::default()
                        .fg(Color::White)
                        .add_modifier(Modifier::BOLD),
                ),
                Span::styled(
                    format!("{} Scan  ", chk(qm.scan_done)),
                    Style::default().fg(if qm.scan_done {
                        Color::Green
                    } else {
                        Color::Gray
                    }),
                ),
                Span::styled(
                    format!("{} Sound  ", chk(qm.sound_done)),
                    Style::default().fg(if qm.sound_done {
                        Color::Green
                    } else {
                        Color::Gray
                    }),
                ),
                Span::styled(
                    format!("{} Mine {} ", chk(qm.mine_done), qm.target_ore_slug),
                    Style::default().fg(if qm.mine_done {
                        Color::Green
                    } else {
                        Color::Gray
                    }),
                ),
            ];
            let ore_qty_opt = if self.port_walk.has_stowage_loaded() {
                Some(self.port_walk.hold_commodity_quantity(&qm.target_ore_slug))
            } else {
                None
            };
            if let Some(ore_qty) = ore_qty_opt {
                let hold_badge = if qm.mine_done {
                    match qm.ore_stowed(ore_qty) {
                        Some(true) => " [ORE HOLD READY]",
                        Some(false) => " [RECOVER RIG FIRST]",
                        None => "",
                    }
                } else {
                    ""
                };
                spans.push(Span::styled(
                    format!(
                        "Hold: {ore_qty}t {}{hold_badge}  ",
                        qm.target_ore_slug.replace('_', " ")
                    ),
                    Style::default()
                        .fg(if ore_qty > 0 {
                            Color::Green
                        } else if qm.recover_rig {
                            Color::LightRed
                        } else {
                            Color::Gray
                        })
                        .add_modifier(if qm.mine_done {
                            Modifier::BOLD
                        } else {
                            Modifier::empty()
                        }),
                ));
            }
            spans.push(Span::styled(
                format!(" (l: {} wash)  |  ", qm.recommended_family),
                Style::default().fg(Color::Cyan),
            ));
            let show_prep_hint = !qm.mine_done || (qm.recover_rig && ore_qty_opt.is_none());
            let next_key_hint = if !qm.scan_done {
                "Next: s(scan)  |  "
            } else if !qm.sound_done {
                "Next: x(sound)  |  "
            } else if !qm.mine_done {
                "Next: m(mine)  |  "
            } else if qm.recover_rig && ore_qty_opt == Some(0) {
                "Next: Recover Rig (+tv/1 recover go)"
            } else {
                ""
            };
            if !next_key_hint.is_empty() {
                spans.push(Span::styled(
                    next_key_hint,
                    Style::default()
                        .fg(if qm.mine_done && ore_qty_opt == Some(0) {
                            Color::LightRed
                        } else {
                            Color::Yellow
                        })
                        .add_modifier(Modifier::BOLD),
                ));
            }
            if !qm.mine_done
                && let Some(drive_target) = self
                    .panels
                    .get(SITE_MAP_FEED)
                    .and_then(|f| qm.first_matching_site_reading(f))
            {
                spans.push(Span::styled(
                    format!("Drive: d {drive_target}  |  "),
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD),
                ));
            }
            if qm.mine_done && ore_qty_opt != Some(0) {
                let (ret_id, ret_label) = if let Some(dest) =
                    self.quests_snap.active_destination_port(tracked_q)
                {
                    (dest.port_id, dest.port_label)
                } else {
                    let slug = tracked_quest
                        .and_then(|q| {
                            super::quests::infer_station_port_from_room_entry(&q.next_room_entry)
                        })
                        .unwrap_or("ceres");
                    let lbl = match slug {
                        "stickney" => "Stickney Yards",
                        "luna" => "Aitken Basin",
                        "deimos" => "Voltaire Base",
                        "titan" => "Ligeia Dock",
                        _ => "Ceres Freeport",
                    };
                    (slug.to_string(), lbl.to_string())
                };
                let sep = if show_prep_hint { "  |  " } else { "" };
                spans.push(Span::styled(
                    format!("Return: {ret_label} (+ship/plan {ret_id}){sep}"),
                    Style::default()
                        .fg(Color::Green)
                        .add_modifier(Modifier::BOLD),
                ));
                if let Some(st) = self.port_walk.quest_stowage_telemetry() {
                    let fuel_t = st.propellant_kg.max(0) / 1000;
                    let prov_d = st.provisions_days.max(0);
                    let pf_ok = fuel_t > 0 && prov_d > 0;
                    let pf_tag = if pf_ok {
                        "[PRE-FLIGHT OK]"
                    } else {
                        "[CHECK BEFORE UNDOCK]"
                    };
                    spans.push(Span::styled(
                        format!("  |  {pf_tag} Fuel {fuel_t}t | Stores {prov_d}d"),
                        Style::default()
                            .fg(if pf_ok {
                                Color::Green
                            } else {
                                Color::LightYellow
                            })
                            .add_modifier(Modifier::BOLD),
                    ));
                }
            } else if !qm.mine_done {
                if !self.port_walk.settled_pad()
                    && let Some(st) = self.port_walk.quest_stowage_telemetry()
                {
                    let fuel_t = st.propellant_kg.max(0) / 1000;
                    let prov_d = st.provisions_days.max(0);
                    if let Some((slug, _, desk_name)) = self.port_walk.origin_port_restock_desk() {
                        let cue = if self.port_walk.is_aboard_ship() {
                            format!(
                                "[CHECK BEFORE UNDOCK] Fuel {fuel_t}t | Stores {prov_d}d -> Step ashore (+ship/leave) -> {desk_name}  |  "
                            )
                        } else {
                            format!(
                                "[CHECK BEFORE UNDOCK] Fuel {fuel_t}t | Stores {prov_d}d -> Restock {slug} at {desk_name} (+market/list)  |  "
                            )
                        };
                        spans.push(Span::styled(
                            cue,
                            Style::default()
                                .fg(Color::LightYellow)
                                .add_modifier(Modifier::BOLD),
                        ));
                    } else if self.panels.get(BODY_GROUND_FEED).is_some()
                        && self.panels.get(SITE_MAP_FEED).is_none()
                        && fuel_t > 0
                        && prov_d > 0
                    {
                        spans.push(Span::styled(
                            format!("[PRE-FLIGHT OK] Fuel {fuel_t}t | Stores {prov_d}d  |  "),
                            Style::default()
                                .fg(Color::Green)
                                .add_modifier(Modifier::BOLD),
                        ));
                    }
                }
                if let Some(site_rec) = self
                    .panels
                    .get(BODY_GROUND_FEED)
                    .and_then(|f| qm.recommended_ground_site(f))
                    && !site_rec.here
                {
                    spans.push(Span::styled(
                        format!(
                            "Site: [!] {} (+ship/plan {})  |  ",
                            site_rec.site_name, site_rec.venue
                        ),
                        Style::default()
                            .fg(Color::Yellow)
                            .add_modifier(Modifier::BOLD),
                    ));
                }
            }
            if show_prep_hint {
                spans.push(Span::styled(
                    qm.prep_hint_line(),
                    Style::default().fg(Color::Yellow),
                ));
            }
            let line = Line::from(spans);
            frame.render_widget(Paragraph::new(line), quest_bar);
            rest
        } else if self.active == CHART_SCREEN && body_area.height >= 6 {
            let tracked = self.quests_overlay.tracked_key.as_deref();
            let vantage_port = self.panels.get(CHART_FEED).and_then(|v| {
                v.pointer("/chart/vantage/port")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
            });
            let cur_port = vantage_port.or_else(|| {
                self.panels.get(CHART_FEED).and_then(|v| {
                    v.pointer("/chart/vantage/body")
                        .and_then(Value::as_str)
                        .filter(|s| !s.is_empty())
                })
            });
            let tracked_quest = self.quests_snap.ordered_active(tracked).into_iter().next();
            let step_badge = tracked_quest
                .map(|q| super::quests::guided_step_badge(&q.key))
                .unwrap_or_default();
            let qm_raw = self.quests_snap.surface_mining_status(tracked);
            let dest = self
                .quests_snap
                .active_destination_port(tracked)
                .or_else(|| {
                    qm_raw.as_ref().filter(|m| m.mine_done).map(|m| {
                        let slug = tracked_quest
                            .and_then(|q| {
                                super::quests::infer_station_port_from_room_entry(
                                    &q.next_room_entry,
                                )
                            })
                            .unwrap_or("ceres");
                        let lbl = match slug {
                            "stickney" => "Stickney Yards",
                            "luna" => "Aitken Basin",
                            "deimos" => "Voltaire Base",
                            "titan" => "Ligeia Dock",
                            _ => "Ceres Freeport",
                        };
                        super::quests::QuestDestinationHint {
                            quest_title: m.quest_title.clone(),
                            port_id: slug.to_string(),
                            port_label: lbl.to_string(),
                        }
                    })
                })
                .or_else(|| self.quests_snap.next_guided_offer_destination(cur_port));
            let step6_ore_stowed = qm_raw.as_ref().and_then(|m| {
                let st = self.port_walk.quest_stowage_telemetry()?;
                m.ore_stowed(st.commodity_qty(&m.target_ore_slug))
            });
            let arrived_at_dest = dest.as_ref().is_some_and(|d| {
                if step6_ore_stowed == Some(false) {
                    return false;
                }
                if qm_raw.is_some()
                    && step6_ore_stowed != Some(true)
                    && !tracked_quest.is_some_and(|q| q.can_finish_now || q.ready_to_finish)
                {
                    return false;
                }
                vantage_port.is_some_and(|vp| {
                    let low = vp.trim().to_ascii_lowercase();
                    let pid = d.port_id.to_ascii_lowercase();
                    let plbl = d.port_label.to_ascii_lowercase();
                    !low.is_empty()
                        && (low == pid || low == plbl || low.contains(&pid) || low.contains(&plbl))
                })
            });
            let qm = qm_raw.as_ref().filter(|m| !m.mine_done).cloned();
            if dest.is_some() || qm.is_some() || step6_ore_stowed == Some(false) {
                let [quest_bar, rest] =
                    Layout::vertical([Constraint::Length(1), Constraint::Min(0)]).areas(body_area);
                let docking_live = self.pixel.docking_active();
                let (tag_str, tag_col) = if docking_live && dest.is_some() {
                    let dcol = match step6_ore_stowed {
                        Some(false) => Color::LightRed,
                        Some(true) => Color::Green,
                        None => Color::Yellow,
                    };
                    (" [QUEST DOCK] ", dcol)
                } else if step6_ore_stowed == Some(false) {
                    (" [RECOVER RIG FIRST] ", Color::LightRed)
                } else if arrived_at_dest {
                    (" [QUEST ARRIVED] ", Color::Green)
                } else if step6_ore_stowed == Some(true) {
                    (" [ORE HOLD READY] ", Color::Green)
                } else {
                    (" [QUEST] ", Color::Yellow)
                };
                let mut spans = vec![Span::styled(
                    tag_str,
                    Style::default().fg(tag_col).add_modifier(Modifier::BOLD),
                )];
                if !docking_live
                    && step6_ore_stowed == Some(false)
                    && let Some(ref m) = qm_raw
                {
                    let ore = m.target_ore_slug.replace('_', " ");
                    spans.push(Span::styled(
                        format!("Stow mined {ore} before return "),
                        Style::default()
                            .fg(Color::LightRed)
                            .add_modifier(Modifier::BOLD),
                    ));
                    spans.push(Span::styled(
                        format!("— {}{step_badge}  ", m.quest_title),
                        Style::default().fg(Color::Gray),
                    ));
                    spans.push(Span::styled(
                        "(+tv/1 recover go)",
                        Style::default()
                            .fg(Color::LightRed)
                            .add_modifier(Modifier::BOLD),
                    ));
                } else if let Some(dest) = dest {
                    if docking_live {
                        let dock_hold = tracked_quest.and_then(|q| {
                            self.port_walk.quest_stowage_telemetry().and_then(|st| {
                                super::quests::QuestsSnapshot::hold_readiness_line_for(q, &st)
                            })
                        });
                        spans.push(Span::styled(
                            format!("Approach: {}{step_badge}  ", dest.port_label),
                            Style::default()
                                .fg(Color::White)
                                .add_modifier(Modifier::BOLD),
                        ));
                        if let Some((hold_txt, hold_ok)) = dock_hold {
                            let hold_col = if hold_ok {
                                Color::Green
                            } else if hold_txt.contains("RECOVER RIG") {
                                Color::LightRed
                            } else {
                                Color::LightYellow
                            };
                            spans.push(Span::styled(
                                format!("{hold_txt}  "),
                                Style::default().fg(hold_col).add_modifier(Modifier::BOLD),
                            ));
                        }
                        spans.push(Span::styled(
                            format!("— {}  ", dest.quest_title),
                            Style::default().fg(Color::Gray),
                        ));
                        spans.push(Span::styled(
                            "(+ship/leave once docked)",
                            Style::default().fg(Color::Green),
                        ));
                    } else if arrived_at_dest {
                        spans.push(Span::styled(
                            format!("At {} ", dest.port_label),
                            Style::default()
                                .fg(Color::White)
                                .add_modifier(Modifier::BOLD),
                        ));
                        spans.push(Span::styled(
                            format!("— {}{step_badge}  ", dest.quest_title),
                            Style::default().fg(Color::Gray),
                        ));
                        let action_hint = if tracked_quest.is_some_and(|q| q.can_finish_now) {
                            "(F11 -> Enter: Turn In [?])"
                        } else if self.port_walk.is_aboard_ship() {
                            "(+ship/leave to step ashore)"
                        } else {
                            "(F11 for Quest Log)"
                        };
                        spans.push(Span::styled(
                            action_hint,
                            Style::default()
                                .fg(Color::Green)
                                .add_modifier(Modifier::BOLD),
                        ));
                    } else {
                        let dest_prefix = if step6_ore_stowed == Some(true) {
                            "Return"
                        } else {
                            "Destination"
                        };
                        spans.push(Span::styled(
                            format!("{dest_prefix}: {} ", dest.port_label),
                            Style::default()
                                .fg(Color::White)
                                .add_modifier(Modifier::BOLD),
                        ));
                        spans.push(Span::styled(
                            format!("— {}{step_badge}  ", dest.quest_title),
                            Style::default().fg(Color::Gray),
                        ));
                        spans.push(Span::styled(
                            format!("(+ship/plan {})", dest.port_id),
                            Style::default().fg(Color::Cyan),
                        ));
                        let port_hint = vantage_port.or_else(|| self.port_walk.current_port_slug());
                        let pf_and_restock =
                            self.port_walk.quest_stowage_telemetry().and_then(|st| {
                                if let Some(q) = tracked_quest {
                                    let (pf_line, pf_ok) =
                                    super::quests::QuestsSnapshot::preflight_readiness_line_for(
                                        q, &st,
                                    )?;
                                    let restock_opt = if !pf_ok {
                                        port_hint.and_then(|p| {
                                            super::quests::QuestsSnapshot::origin_port_restock_need(
                                                q, &st, p,
                                            )
                                        })
                                    } else {
                                        None
                                    };
                                    Some((pf_line, pf_ok, restock_opt))
                                } else {
                                    let (pf_line, pf_ok) = self
                                        .quests_snap
                                        .next_guided_offer_preflight_line(&st, port_hint)?;
                                    let restock_opt = if !pf_ok {
                                        port_hint.and_then(|p| {
                                            self.quests_snap.next_guided_offer_restock_need(&st, p)
                                        })
                                    } else {
                                        None
                                    };
                                    Some((pf_line, pf_ok, restock_opt))
                                }
                            });
                        if let Some((pf_line, pf_ok, restock_opt)) = pf_and_restock {
                            spans.push(Span::styled(
                                format!("  |  {pf_line}"),
                                Style::default()
                                    .fg(if pf_ok {
                                        Color::Green
                                    } else {
                                        Color::LightYellow
                                    })
                                    .add_modifier(Modifier::BOLD),
                            ));
                            if !pf_ok {
                                let (sell_only_missing, buy_cargo_missing) = tracked_quest
                                    .and_then(|q| {
                                        let st = self.port_walk.quest_stowage_telemetry()?;
                                        let single = super::quests::QuestsSnapshot {
                                            active: vec![q.clone()],
                                            ..Default::default()
                                        };
                                        let need = single.active_trade_need(Some(&q.key))?;
                                        if need.commodity_slug != "provisions"
                                            && need.commodity_slug != "propellant"
                                            && st.commodity_qty(&need.commodity_slug)
                                                < need.target_quantity.max(1)
                                        {
                                            if need.wants_sell && !need.wants_buy {
                                                Some((
                                                    Some(need.commodity_slug.replace('_', " ")),
                                                    false,
                                                ))
                                            } else if need.wants_buy {
                                                Some((None, true))
                                            } else {
                                                None
                                            }
                                        } else {
                                            None
                                        }
                                    })
                                    .unwrap_or((None, false));
                                let restock_cue = if let Some(ore_lbl) = sell_only_missing {
                                    format!(
                                        "  |  Stow/mine {ore_lbl} (+tv/1 recover go | +chart/ground)"
                                    )
                                } else if self.port_walk.settled_pad() {
                                    "  |  Surface pad (no market) — restock at station".to_string()
                                } else if self.port_walk.is_aboard_ship() {
                                    if let Some(ref r) = restock_opt {
                                        format!("  |  Step ashore (+ship/leave) -> {}", r.room_name)
                                    } else {
                                        "  |  Step ashore (+ship/leave) to restock".to_string()
                                    }
                                } else if let Some(ref r) = restock_opt {
                                    format!(
                                        "  |  Restock {} at {} (+market/list)",
                                        r.commodity_slug, r.room_name
                                    )
                                } else if buy_cargo_missing {
                                    "  |  Buy cargo (+market/list)".to_string()
                                } else {
                                    "  |  Restock at station Exchange (+market/list)".to_string()
                                };
                                spans.push(Span::styled(
                                    restock_cue,
                                    Style::default()
                                        .fg(Color::LightYellow)
                                        .add_modifier(Modifier::BOLD),
                                ));
                            }
                        }
                    }
                } else if let Some(ref m) = qm {
                    spans.push(Span::styled(
                        format!("Surface Mining: {} ", m.target_ore_slug),
                        Style::default()
                            .fg(Color::White)
                            .add_modifier(Modifier::BOLD),
                    ));
                    spans.push(Span::styled(
                        format!("— {}{step_badge}", m.quest_title),
                        Style::default().fg(Color::Gray),
                    ));
                    if !self.port_walk.settled_pad()
                        && let Some(q) = tracked_quest
                        && let Some(st) = self.port_walk.quest_stowage_telemetry()
                    {
                        let fuel_t = st.propellant_kg.max(0) / 1000;
                        let prov_d = st.provisions_days.max(0);
                        let pf_ok = fuel_t > 0 && prov_d > 0;
                        let pf_tag = if pf_ok {
                            "[PRE-FLIGHT OK]"
                        } else {
                            "[CHECK BEFORE UNDOCK]"
                        };
                        spans.push(Span::styled(
                            format!("  |  {pf_tag} Fuel {fuel_t}t | Stores {prov_d}d"),
                            Style::default()
                                .fg(if pf_ok {
                                    Color::Green
                                } else {
                                    Color::LightYellow
                                })
                                .add_modifier(Modifier::BOLD),
                        ));
                        if !pf_ok {
                            let port_hint = vantage_port.or(cur_port);
                            let restock_opt = port_hint.and_then(|p| {
                                super::quests::QuestsSnapshot::origin_port_restock_need(q, &st, p)
                            });
                            let restock_cue = if self.port_walk.is_aboard_ship()
                                && !self.port_walk.settled_pad()
                            {
                                if let Some(ref r) = restock_opt {
                                    format!("  |  Step ashore (+ship/leave) -> {}", r.room_name)
                                } else {
                                    "  |  Step ashore (+ship/leave) to restock".to_string()
                                }
                            } else if let Some(ref r) = restock_opt {
                                format!(
                                    "  |  Restock {} at {} (+market/list)",
                                    r.commodity_slug, r.room_name
                                )
                            } else {
                                String::new()
                            };
                            if !restock_cue.is_empty() {
                                spans.push(Span::styled(
                                    restock_cue,
                                    Style::default()
                                        .fg(Color::LightYellow)
                                        .add_modifier(Modifier::BOLD),
                                ));
                            }
                        }
                    }
                }
                if let Some(m) = qm {
                    spans.push(Span::styled(
                        format!(
                            "  |  Alt+q quarry (z: ground, l: {} wash)",
                            m.recommended_family
                        ),
                        Style::default().fg(Color::Green),
                    ));
                }
                frame.render_widget(Paragraph::new(Line::from(spans)), quest_bar);
                rest
            } else {
                body_area
            }
        } else {
            body_area
        };
        let body_area = if self.active == ScreenId(1)
            && !self.chat_offers.is_empty()
            && body_area.height >= 7
        {
            let [top_body, offer_row] =
                Layout::vertical([Constraint::Min(0), Constraint::Length(1)]).areas(body_area);
            self.draw_chat_offer_bar(frame, offer_row);
            top_body
        } else {
            body_area
        };
        let body_area = if self.mode == Mode::Nav
            && self.active != COCKPIT_SCREEN
            && body_area.height >= 8
            && let Some(action_bar) = self.context_action_bar()
        {
            let [top_body, bar_row] =
                Layout::vertical([Constraint::Min(0), Constraint::Length(1)]).areas(body_area);
            let (line, rel_hits) = action_bar.render_line_with_hits(
                usize::from(bar_row.width),
                self.caps.utf8,
                self.caps.color,
            );
            frame.render_widget(Paragraph::new(line), bar_row);
            let hits = rel_hits
                .into_iter()
                .map(|(s, e, slot)| {
                    (
                        bar_row.x.saturating_add(s),
                        bar_row.x.saturating_add(e),
                        slot,
                    )
                })
                .collect();
            self.last_action_bar_hits = Some((bar_row, hits));
            top_body
        } else {
            body_area
        };
        self.draw_body(frame, body_area);
        // 17g cut C3b: an open market or action form, inside the screen.
        self.market.draw(frame, body_area);
        if self.active == ScreenId(1) {
            self.port_walk
                .draw_modal_overlay(frame, body_area, self.caps.utf8);
        }
        self.draw_input(frame, input_area);
        if self.palette.is_some() {
            self.draw_palette(frame, body_area);
        }
        if self.help {
            self.draw_help(frame, area);
        }
        self.draw_workshop(frame, area);
        if self.quests_overlay.open
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            let stowage = self.port_walk.quest_stowage_telemetry();
            let cur_port = self.current_quest_port_owned();
            render_quest_overlay_full(
                frame,
                area,
                &self.quests_overlay,
                &self.quests_snap,
                stowage.as_ref(),
                cur_port.as_deref(),
            );
        }
        if self.avatar_modal.open
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            self.avatar_modal.draw(frame, area);
        }
        if self.world_desk.open && self.answering.is_none() && self.input_mode == InputMode::Normal
        {
            self.world_desk.draw(frame, area);
        }
        if self.squad_desk.open && self.answering.is_none() && self.input_mode == InputMode::Normal
        {
            self.squad_desk.draw(frame, area);
        }
        // An ask the engine has already expired is never painted: it would
        // stand in front of every live one behind it (I10).
        self.evict_expired_requests(now);
        if self.answering.is_none() && !self.requests.is_empty() {
            self.draw_request(frame, area);
        }
    }

    /// **The frame below the floor** (16b cut AB.1): the floor sentence
    /// ([`floor_line`]) wrapped at the terminal's width from the first row,
    /// dim, and the input box at the bottom exactly as every screen draws it —
    /// so a typed `@notui` is seen, and nav mode's title still says `Enter to
    /// type`. No tab strip, status line, gauge or legend.
    ///
    /// Then whatever owns the keyboard is drawn over it, as [`Self::draw`]
    /// draws them, in the same order: the palette over the sentence's rect,
    /// the help overlay (a player who pressed `?` here reads `Esc closes`
    /// rather than being stuck behind keys that do nothing), and an ask the
    /// engine has not expired (it is answered from the keyboard, so it must be
    /// seen). Every piece of app state is left as it is.
    /// **The text cockpit** (2026-10-22; the pixel view's chrome since the
    /// spike of 2026-10-21): the status line on top, the picture's rows
    /// cleared for the picture [`Self::pixel_paint`] places over them after
    /// the frame, the text panel (armour, weapons and heat, contacts, the
    /// notices over the comms), the chat line and the key legend
    /// ([`cockpit_text`]). The comms are the scrollback, seen as it lands
    /// until the player scrolls it up.
    fn draw_pixel(&mut self, frame: &mut Frame<'_>, area: Rect) {
        let now = Instant::now();
        let cockpit = self.panels.get(COCKPIT_FEED).cloned();
        let (top, bottom) = if self.pixel.kind() == PictureKind::StationWalk {
            let enc = self.pixel.shown().map_or("kitty", |e| e.name());
            self.port_walk.hud_lines(enc)
        } else {
            self.pixel.hud(cockpit.as_ref(), now)
        };
        let camera_mdeg = self.pixel.camera_mdeg(cockpit.as_ref(), now);
        if self.scroll_off == 0 {
            self.notice_unseen = 0;
        }
        let chatting = self.mode == Mode::Input;
        let areas = cockpit_text::areas(area);
        frame.render_widget(Clear, area);
        let mut status_spans = if self.pixel.kind() == PictureKind::StationWalk {
            let split_col = top
                .find("  |  [RECOVER RIG FIRST")
                .map(|idx| (idx, Color::LightRed))
                .or_else(|| {
                    top.find("  |  [ORE HOLD READY]")
                        .or_else(|| top.find("  |  [QUEST ARRIVED]"))
                        .map(|idx| (idx, Color::Green))
                });
            if let Some((idx, col)) = split_col {
                vec![
                    Span::styled(
                        top[..idx].to_string(),
                        Style::default().add_modifier(Modifier::BOLD),
                    ),
                    Span::styled(
                        top[idx..].to_string(),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    ),
                ]
            } else {
                vec![Span::styled(
                    top,
                    Style::default().add_modifier(Modifier::BOLD),
                )]
            }
        } else {
            vec![Span::styled(
                top,
                Style::default().add_modifier(Modifier::BOLD),
            )]
        };
        if matches!(
            self.pixel.kind(),
            PictureKind::SpaceCockpit | PictureKind::Holotank | PictureKind::Docking
        ) {
            let tracked_key = self.quests_overlay.tracked_key.as_deref();
            let tracked_q = self
                .quests_snap
                .ordered_active(tracked_key)
                .into_iter()
                .next();
            let step_badge = tracked_q
                .map(|q| guided_step_badge(&q.key))
                .filter(|b| !b.is_empty())
                .or_else(|| {
                    self.quests_snap
                        .next_guided_offer()
                        .map(|o| guided_step_badge(o.key))
                })
                .unwrap_or_default();
            let stowage = self.port_walk.quest_stowage_telemetry();
            let docked_port = self.port_walk.docked_port_slug();
            let qm_post_mine = self
                .quests_snap
                .surface_mining_status(tracked_key)
                .filter(|m| m.mine_done);
            let step6_ore_held = qm_post_mine.as_ref().and_then(|qm| {
                stowage
                    .as_ref()
                    .map(|st| st.commodity_qty(&qm.target_ore_slug))
                    .filter(|&held| qm.ore_stowed(held).is_some())
            });
            if let Some(dest) = self.port_walk.quest_dest_hint() {
                let arrived_docked = self.pixel.kind() != PictureKind::Docking
                    && !self.pixel.docking_active()
                    && step6_ore_held != Some(0)
                    && docked_port.is_some_and(|dp| dp.eq_ignore_ascii_case(&dest.port_id))
                    && (qm_post_mine.is_none()
                        || step6_ore_held.is_some_and(|n| n > 0)
                        || tracked_q.is_some_and(|q| q.ready_to_finish || q.can_finish_now));
                let (text, col) = if step6_ore_held == Some(0) && !self.pixel.docking_active() {
                    (
                        format!(
                            "  |  [RECOVER RIG FIRST] Recover Rig (+tv/1 recover go){step_badge}"
                        ),
                        Color::LightRed,
                    )
                } else if arrived_docked {
                    (
                        format!(
                            "  |  [QUEST ARRIVED] At {} (+ship/leave){step_badge}",
                            dest.port_label
                        ),
                        Color::Green,
                    )
                } else if self.pixel.kind() == PictureKind::Docking {
                    let hold_info = tracked_q.zip(stowage.as_ref()).and_then(|(q, st)| {
                        super::quests::QuestsSnapshot::hold_readiness_line_for(q, st)
                    });
                    if self.pixel.docking_active() {
                        status_spans.push(Span::styled(
                            format!("  |  [QUEST DOCK]{step_badge} {}", dest.port_label),
                            Style::default()
                                .fg(Color::Yellow)
                                .add_modifier(Modifier::BOLD),
                        ));
                        if let Some((hold_txt, hold_ok)) = hold_info {
                            let hold_col = if hold_ok {
                                Color::Green
                            } else if hold_txt.contains("RECOVER RIG") {
                                Color::LightRed
                            } else {
                                Color::LightYellow
                            };
                            status_spans.push(Span::styled(
                                format!(" · {hold_txt}"),
                                Style::default().fg(hold_col).add_modifier(Modifier::BOLD),
                            ));
                        }
                        (
                            format!(" — {} (+ship/leave once docked)", dest.quest_title),
                            Color::Yellow,
                        )
                    } else {
                        (
                            format!(
                                "  |  [QUEST DOCK] {} (+helm/dock {}){step_badge}",
                                dest.port_label, dest.port_id
                            ),
                            Color::Yellow,
                        )
                    }
                } else if step6_ore_held.is_some_and(|n| n > 0) {
                    (
                        format!(
                            "  |  [ORE HOLD READY] Return: {} (+ship/plan {}){step_badge}",
                            dest.port_label, dest.port_id
                        ),
                        Color::Green,
                    )
                } else {
                    let pf_tag = stowage
                        .as_ref()
                        .and_then(|st| {
                            if let Some(q) = tracked_q {
                                super::quests::QuestsSnapshot::preflight_readiness_line_for(q, st)
                            } else {
                                let ph = self
                                    .port_walk
                                    .docked_port_slug()
                                    .or_else(|| self.port_walk.current_port_slug());
                                self.quests_snap.next_guided_offer_preflight_line(st, ph)
                            }
                        })
                        .map(|(_, ok)| {
                            if ok {
                                " [PRE-FLIGHT OK]"
                            } else {
                                " [CHECK HOLD]"
                            }
                        })
                        .unwrap_or("");
                    (
                        format!(
                            "  |  [QUEST] Dest: {} (+ship/plan {}){step_badge}{pf_tag}",
                            dest.port_label, dest.port_id
                        ),
                        Color::Yellow,
                    )
                };
                status_spans.push(Span::styled(
                    text,
                    Style::default().fg(col).add_modifier(Modifier::BOLD),
                ));
            } else if let Some(qm) = self.quests_snap.surface_mining_status(tracked_key) {
                let (text, col) = if !qm.mine_done {
                    let pre_restock = if !self.port_walk.settled_pad() {
                        tracked_q.zip(stowage.as_ref()).and_then(|(q, st)| {
                            self.port_walk
                                .docked_port_slug()
                                .or_else(|| self.port_walk.current_port_slug())
                                .and_then(|p| {
                                    super::quests::QuestsSnapshot::origin_port_restock_need(
                                        q, st, p,
                                    )
                                })
                        })
                    } else {
                        None
                    };
                    if let Some(r) = pre_restock {
                        let cue = if self.port_walk.is_aboard_ship() {
                            format!(
                                "  |  [QUEST] Mine {} [CHECK HOLD] Step ashore (+ship/leave) -> {}{step_badge}",
                                qm.target_ore_slug, r.room_name
                            )
                        } else {
                            format!(
                                "  |  [QUEST] Mine {} [CHECK HOLD] Restock {} at {} (+market/list){step_badge}",
                                qm.target_ore_slug, r.commodity_slug, r.room_name
                            )
                        };
                        (cue, Color::LightYellow)
                    } else {
                        (
                            format!(
                                "  |  [QUEST] Mine {} (Alt+q quarry, z: ground, l: {}){step_badge}",
                                qm.target_ore_slug, qm.recommended_family
                            ),
                            Color::Yellow,
                        )
                    }
                } else {
                    let slug = tracked_q
                        .and_then(|q| {
                            super::quests::infer_station_port_from_room_entry(&q.next_room_entry)
                        })
                        .unwrap_or("ceres");
                    let lbl = match slug {
                        "stickney" => "Stickney Yards",
                        "luna" => "Aitken Basin",
                        "deimos" => "Voltaire Base",
                        "titan" => "Ligeia Dock",
                        _ => "Ceres Freeport",
                    };
                    let ore_held = stowage
                        .as_ref()
                        .map(|st| st.commodity_qty(&qm.target_ore_slug))
                        .filter(|&held| qm.ore_stowed(held).is_some());
                    if ore_held == Some(0) && !self.pixel.docking_active() {
                        (
                            format!(
                                "  |  [RECOVER RIG FIRST] Recover Rig (+tv/1 recover go){step_badge}"
                            ),
                            Color::LightRed,
                        )
                    } else if self.pixel.kind() != PictureKind::Docking
                        && docked_port.is_some_and(|dp| dp.eq_ignore_ascii_case(slug))
                        && (ore_held.is_none_or(|n| n > 0)
                            || tracked_q.is_some_and(|q| q.ready_to_finish || q.can_finish_now))
                    {
                        (
                            format!("  |  [QUEST ARRIVED] At {lbl} (+ship/leave){step_badge}"),
                            Color::Green,
                        )
                    } else if self.pixel.kind() == PictureKind::Docking {
                        let hold_info = tracked_q.zip(stowage.as_ref()).and_then(|(q, st)| {
                            super::quests::QuestsSnapshot::hold_readiness_line_for(q, st)
                        });
                        if self.pixel.docking_active() {
                            status_spans.push(Span::styled(
                                format!("  |  [QUEST DOCK]{step_badge} {lbl}"),
                                Style::default()
                                    .fg(Color::Yellow)
                                    .add_modifier(Modifier::BOLD),
                            ));
                            if let Some((hold_txt, hold_ok)) = hold_info {
                                let hold_col = if hold_ok {
                                    Color::Green
                                } else if hold_txt.contains("RECOVER RIG") {
                                    Color::LightRed
                                } else {
                                    Color::LightYellow
                                };
                                status_spans.push(Span::styled(
                                    format!(" · {hold_txt}"),
                                    Style::default().fg(hold_col).add_modifier(Modifier::BOLD),
                                ));
                            }
                            (
                                format!(" — {} (+ship/leave once docked)", qm.quest_title),
                                Color::Yellow,
                            )
                        } else {
                            (
                                format!("  |  [QUEST DOCK] {lbl} (+helm/dock {slug}){step_badge}"),
                                Color::Yellow,
                            )
                        }
                    } else if ore_held.is_some_and(|n| n > 0) {
                        (
                            format!(
                                "  |  [ORE HOLD READY] Return: {lbl} (+ship/plan {slug}){step_badge}"
                            ),
                            Color::Green,
                        )
                    } else {
                        (
                            format!("  |  [QUEST] Return: {lbl} (+ship/plan {slug}){step_badge}"),
                            Color::Yellow,
                        )
                    }
                };
                status_spans.push(Span::styled(
                    text,
                    Style::default().fg(col).add_modifier(Modifier::BOLD),
                ));
            }
        }
        frame.render_widget(Paragraph::new(Line::from(status_spans)), areas.status);
        let held = cockpit.clone().unwrap_or(Value::Null);
        let panel_area = if !chatting
            && self.pixel.kind() == PictureKind::StationWalk
            && !self.chat_offers.is_empty()
            && areas.panel.height >= 5
        {
            let [top_panel, offer_row] =
                Layout::vertical([Constraint::Min(0), Constraint::Length(1)]).areas(areas.panel);
            self.draw_chat_offer_bar(frame, offer_row);
            top_panel
        } else {
            areas.panel
        };
        let panel_area = if !chatting
            && panel_area.height >= 4
            && let Some(action_bar) = self.context_action_bar()
        {
            let [top_panel, bar_row] =
                Layout::vertical([Constraint::Min(0), Constraint::Length(1)]).areas(panel_area);
            let (line, rel_hits) = action_bar.render_line_with_hits(
                usize::from(bar_row.width),
                self.caps.utf8,
                self.caps.color,
            );
            frame.render_widget(Paragraph::new(line), bar_row);
            let hits = rel_hits
                .into_iter()
                .map(|(s, e, slot)| {
                    (
                        bar_row.x.saturating_add(s),
                        bar_row.x.saturating_add(e),
                        slot,
                    )
                })
                .collect();
            self.last_action_bar_hits = Some((bar_row, hits));
            top_panel
        } else {
            panel_area
        };
        let ctx = self.render_ctx();
        let comms_area = std::cell::Cell::new(Rect::ZERO);
        let comms = |area: Rect| comms_area.set(area);
        if self.pixel.kind() == PictureKind::StationWalk {
            let utf8 = self.caps.utf8;
            self.port_walk
                .draw_bottom_panel(frame, panel_area, utf8, &comms);
        } else if self.pixel.kind() == PictureKind::Replay {
            // Doc 21 cut G.8: the replay's own panes under its picture.
            let pane = |f: fn(&RenderCtx<'_>) -> Option<PaneRows>| {
                move |w: u16, h: u16| {
                    f(&RenderCtx {
                        pane: Some((w, h)),
                        ..ctx
                    })
                    .unwrap_or_default()
                }
            };
            let (status, shots, wrecks) = (
                pane(super::replay::status_rows),
                pane(super::replay::weapons_rows),
                pane(super::replay::damage_rows),
            );
            cockpit_text::draw_replay_panel(
                frame,
                panel_area,
                &[("MATCH", &status), ("SHOTS", &shots), ("WRECKS", &wrecks)],
                &comms,
            );
        } else if matches!(
            self.pixel.kind(),
            PictureKind::SpaceCockpit | PictureKind::Holotank | PictureKind::Docking
        ) {
            // Doc 49 unit CC.9 + Waves Z–LR: full space fire/vitals/contacts/log/docking panel.
            let space = self
                .panels
                .get(mush_pixel::space_cockpit::SPACE_COCKPIT_FEED)
                .cloned();
            let holo = self
                .panels
                .get(mush_pixel::holotank::SPACE_HOLOTANK_FEED)
                .cloned();
            let dock = self
                .panels
                .get(mush_pixel::docking::SPACE_DOCKING_FEED)
                .cloned();
            cockpit_text::draw_space_panel_full(
                frame,
                panel_area,
                self.pixel.kind(),
                space.as_ref(),
                holo.as_ref(),
                self.pixel.docking_session(),
                dock.as_ref(),
                Some(&self.space_log),
                &comms,
            );
        } else if self.pixel.kind() == PictureKind::Chart {
            let sky = self.panels.get(CHART_FEED).cloned().unwrap_or(Value::Null);
            cockpit_text::draw_chart_panel(
                frame,
                panel_area,
                &|w, h| {
                    self.render_chart_table_rows_with_context(
                        &sky,
                        &RenderCtx {
                            pane: Some((w, h)),
                            ..ctx
                        },
                    )
                },
                &comms,
            );
        } else {
            cockpit_text::draw_panel(
                frame,
                panel_area,
                &cockpit_text::Panel {
                    cockpit: cockpit.as_ref(),
                    camera_mdeg,
                    elapsed_ms: self.pixel.frame_elapsed_ms(now),
                    utf8: self.caps.utf8,
                },
                &|w, h| {
                    render_cockpit_notices_rows(
                        &held,
                        &RenderCtx {
                            pane: Some((w, h)),
                            ..ctx
                        },
                    )
                },
                &comms,
            );
        }
        let area = comms_area.get();
        if !area.is_empty() {
            let rows = self.scrollback_window_rows(area.width.into(), area.height.into());
            frame.render_widget(Paragraph::new(rows), area);
            if self.scroll_off > 0 {
                // On the COMMS header, the row above the text.
                let mark = Rect::new(area.x, area.y.saturating_sub(1), area.width, 1);
                let bold = Style::default().add_modifier(Modifier::BOLD);
                let text = Line::styled(" scrolled, PgDn ", bold).right_aligned();
                frame.render_widget(text, mark);
            }
        }
        let cursor = match self.input_mode {
            InputMode::NoEcho => 0,
            _ => self.line.cursor(),
        };
        cockpit_text::draw_input(
            frame,
            areas.input,
            chatting,
            &self.shown_input(),
            cursor,
            self.draft.as_deref(),
        );
        let legend = if chatting {
            cockpit_text::CHAT_LEGEND.to_string()
        } else {
            bottom
        };
        let legend_line = if !chatting
            && self.pixel.kind() == PictureKind::StationWalk
            && let Some(sep) = legend.find("  |  ")
        {
            let head = &legend[..sep];
            let head_col = if head.starts_with("[!] f:Recover Rig") {
                Some(Color::LightRed)
            } else if head.starts_with("[!] f:Clear Hold") {
                Some(Color::Yellow)
            } else if head.starts_with("[Q] f:") || head.starts_with("[?] f:") {
                Some(Color::Green)
            } else {
                None
            };
            if let Some(col) = head_col {
                Line::from(vec![
                    Span::styled(
                        head.to_string(),
                        Style::default().fg(col).add_modifier(Modifier::BOLD),
                    ),
                    dim_span_owned(&legend[sep..]),
                ])
            } else {
                Line::from(dim_span_owned(&legend))
            }
        } else {
            Line::from(dim_span_owned(&legend))
        };
        frame.render_widget(Paragraph::new(legend_line), areas.legend);
    }

    // ---- the pixel cockpit view (spike, 2026-10-21) ----------------------

    /// Whether the pixel view is on screen (the pump then runs the frame
    /// clock).
    #[must_use]
    pub fn pixel_active(&self) -> bool {
        self.pixel.is_active()
    }

    /// The probe bytes went out: start its clock.
    pub fn pixel_probe_sent(&mut self) {
        self.pixel.probe_sent(Instant::now());
    }

    /// Set the cell pixel size from SSH `pty-req` or `window-change` pixel
    /// dimensions.
    pub fn set_cell_size(&mut self, cell: mush_pixel::caps::CellSize) {
        self.pixel.set_cell_size(cell);
    }

    /// The sounds waiting to go out with the next paint (doc 21 cut G.10).
    pub fn take_sound_bytes(&mut self) -> Vec<u8> {
        self.sounds.take_bytes()
    }

    /// Pending OSC 52 clipboard escape sequences waiting for the next paint.
    pub fn take_osc52_bytes(&mut self) -> Vec<u8> {
        std::mem::take(&mut self.osc52_bytes)
    }

    /// Queue `text` for host clipboard copy via OSC 52 and emit a brief local notice.
    pub fn queue_osc52_copy(&mut self, text: &str, notice: &str) {
        let bytes = osc52_copy_bytes(text);
        if !bytes.is_empty() {
            self.osc52_bytes.extend_from_slice(&bytes);
            if !notice.is_empty() {
                self.push_local_line(notice);
            }
        }
    }

    /// Wave A: arm the 2.2s silent-query suppression window when `cmd` is a
    /// read-only background UI hydration command, then push it onto `r`. Any other command
    /// ends the window, or its own reply would be hidden.
    pub fn submit_ui_command(&mut self, cmd: String, r: &mut InputResult) {
        self.silent_ui_query_until = is_background_ui_query(&cmd)
            .then(|| Instant::now() + std::time::Duration::from_millis(2_200));
        r.push_submit(cmd);
    }

    /// Whether the room frame lists `id` among its NPCs.
    fn is_room_npc(&self, id: &str) -> bool {
        self.room
            .as_ref()
            .and_then(|room| room.ambient.get("occupants")?.get("npcs")?.as_array())
            .is_some_and(|npcs| npcs.iter().any(|npc| npc.as_str() == Some(id)))
    }

    /// Active chat offers extracted from recent NPC speech / `Sys` lines.
    #[must_use]
    pub fn chat_offers(&self) -> &[ChatOfferAction] {
        &self.chat_offers
    }

    /// Put the command of offer chip `idx` in the box and send nothing (Q-53-6).
    fn fill_from_chat_offer(&mut self, idx: usize) {
        let Some(command) = self.chat_offers.get(idx).map(|o| o.command.clone()) else {
            return;
        };
        if self.answering.is_some() || self.input_mode != InputMode::Normal {
            // The box holds an answer, perhaps a password: it must not reach the history.
            self.push_local_line("Answer the prompt first. The offer stays.");
            return;
        }
        self.fill_with_command(command);
    }

    /// Put a whole command in the box. What was typed, and a kept draft, go to the history as they
    /// would have been sent, so Up brings them back. The sticky mode goes off, or the command would
    /// be spoken aloud.
    fn fill_with_command(&mut self, command: String) {
        // An unedited history entry is in the history already.
        let typed = (!self.line.is_history_unedited()).then(|| self.line.text());
        for text in [self.draft.take(), self.line.set_aside(), typed]
            .into_iter()
            .flatten()
        {
            if !text.trim().is_empty() && text != command {
                let prefix = self.sticky_prefix(&text);
                self.line.set(&format!("{prefix}{text}"));
                self.line.submit(true);
            }
        }
        self.sticky = StickyMode::None;
        self.order_prefill = false;
        self.palette = None;
        self.port_walk.stop_motion();
        self.enter_input(Some(command));
    }

    /// A chip leaves the bar when its own command is sent.
    fn chat_offer_sent(&mut self, line: &str) {
        if let Some(key) = self
            .chat_offers
            .iter()
            .find(|o| o.command == line.trim())
            .map(|o| o.key.clone())
        {
            consume_chat_offer_key(&mut self.chat_offers, &key);
        }
    }

    /// Dismiss all pending chat offer chips.
    pub fn dismiss_chat_offers(&mut self) {
        self.chat_offers.clear();
    }

    /// Render the 1-row PR #1347 Chat Offer Bar and record clickable column ranges.
    fn draw_chat_offer_bar(&mut self, frame: &mut Frame<'_>, area: Rect) {
        let mut spans: Vec<Span<'static>> = Vec::new();
        let mut hits: Vec<(u16, u16, Option<String>)> = Vec::new();
        let mut x = area.x;
        let max_x = area.x.saturating_add(area.width);

        let prefix = " Offers: ";
        spans.push(Span::styled(
            prefix,
            Style::default()
                .fg(Color::Yellow)
                .add_modifier(Modifier::BOLD),
        ));
        x = x.saturating_add(prefix.len() as u16);

        let primary_idx = self.chat_offers.iter().position(|o| !o.is_secondary);
        for (i, offer) in self.chat_offers.iter().enumerate() {
            let tag = if Some(i) == primary_idx {
                format!("[Ctrl+Y: {}]", offer.label)
            } else {
                format!("[{}]", offer.label)
            };
            let w = tag.chars().count() as u16;
            if x.saturating_add(w).saturating_add(2) >= max_x {
                break;
            }
            let style = if offer.is_secondary {
                Style::default().fg(Color::Gray)
            } else {
                Style::default()
                    .fg(Color::Black)
                    .bg(Color::Green)
                    .add_modifier(Modifier::BOLD)
            };
            spans.push(Span::styled(tag, style));
            hits.push((x, x.saturating_add(w), Some(offer.key.clone())));
            x = x.saturating_add(w);
            spans.push(Span::raw(" "));
            x = x.saturating_add(1);
        }

        let dismiss = "[Alt+Shift+X Dismiss]";
        let dw = dismiss.len() as u16;
        if x.saturating_add(dw) <= max_x {
            spans.push(Span::styled(dismiss, Style::default().fg(Color::DarkGray)));
            hits.push((x, x.saturating_add(dw), None));
        }

        frame.render_widget(Paragraph::new(Line::from(spans)), area);
        self.last_offer_bar_hits = Some((area, hits));
    }

    /// Shared quest + underway transit-bar chart table renderer used by both
    /// text Screen `c` and Kitty `PictureKind::Chart`.
    fn render_chart_table_rows_with_context(&self, data: &Value, ctx: &RenderCtx<'_>) -> PaneRows {
        let tracked = self.quests_overlay.tracked_key.as_deref();
        let tracked_q = self.quests_snap.ordered_active(tracked).into_iter().next();
        let cur_port = data
            .pointer("/chart/vantage/port")
            .and_then(Value::as_str)
            .filter(|s| !s.is_empty())
            .or_else(|| {
                data.pointer("/chart/vantage/body")
                    .and_then(Value::as_str)
                    .filter(|s| !s.is_empty())
            })
            .or_else(|| self.port_walk.current_port_slug());
        let mining = self.quests_snap.surface_mining_status(tracked);
        let dest = self
            .quests_snap
            .active_destination_port(tracked)
            .or_else(|| {
                let m = mining.as_ref()?;
                if !m.mine_done {
                    return None;
                }
                let slug = tracked_q
                    .and_then(|q| {
                        super::quests::infer_station_port_from_room_entry(&q.next_room_entry)
                    })
                    .unwrap_or("ceres");
                let lbl = match slug {
                    "stickney" => "Stickney Yards",
                    "luna" => "Aitken Basin",
                    "deimos" => "Voltaire Base",
                    "titan" => "Ligeia Dock",
                    _ => "Ceres Freeport",
                };
                Some(super::quests::QuestDestinationHint {
                    quest_title: m.quest_title.clone(),
                    port_id: slug.to_string(),
                    port_label: lbl.to_string(),
                })
            })
            .or_else(|| self.quests_snap.next_guided_offer_destination(cur_port));
        let step_badge = tracked_q
            .map(|q| guided_step_badge(&q.key))
            .unwrap_or_default();
        let stowage = self.port_walk.quest_stowage_telemetry();
        let ore_stowed = mining
            .as_ref()
            .zip(stowage.as_ref())
            .and_then(|(m, st)| m.ore_stowed(st.commodity_qty(&m.target_ore_slug)));
        let arrived = dest.as_ref().is_some_and(|d| {
            if self.port_walk.settled_pad()
                || ore_stowed == Some(false)
                || mining.as_ref().is_some_and(|m| !m.mine_done)
            {
                return false;
            }
            let raw_port = data
                .pointer("/chart/vantage/port")
                .and_then(Value::as_str)
                .unwrap_or("")
                .trim()
                .to_ascii_lowercase();
            if raw_port.is_empty() {
                return false;
            }
            let pid = d.port_id.to_ascii_lowercase();
            let plbl = d.port_label.to_ascii_lowercase();
            raw_port == pid
                || raw_port == plbl
                || raw_port.contains(&pid)
                || raw_port.contains(&plbl)
        });
        let preflight_line = if !arrived && ore_stowed != Some(false) {
            tracked_q
                .zip(stowage.as_ref())
                .and_then(|(q, st)| QuestsSnapshot::preflight_readiness_line_for(q, st))
        } else {
            None
        };
        let voyage_transit_line = self
            .panels
            .get(PORT_TRADE_FEED)
            .and_then(|trade| chart_transit_bar_from_trade_panel(trade, ctx.utf8));
        render_chart_table_rows_with_quest_context(
            data,
            ctx,
            &ChartQuestContext {
                quest_dest: dest.as_ref(),
                quest_mining: mining.as_ref(),
                step_badge: &step_badge,
                arrived,
                aboard_ship: self.port_walk.is_aboard_ship(),
                can_finish_now: tracked_q.is_some_and(|q| q.can_finish_now),
                preflight_line,
                ore_stowed,
                voyage_transit_line,
            },
        )
    }

    /// Handle an SGR 1006 mouse click or wheel event across tabs, offer chips,
    /// context action bar slots, scrollback panes, and Kitty pixel viewports.
    fn handle_mouse(&mut self, ev: MouseEvent, r: &mut InputResult) {
        // B-105: never let clicks or wheel events reach chrome behind an open modal/drawer.
        if self.has_modal_overlay() || self.port_walk.drawer_open() {
            r.redraw = false;
            return;
        }
        match ev.kind {
            MouseKind::Up(_) => {
                r.redraw = false;
            }
            MouseKind::ScrollUp => {
                if self.pixel.is_active() {
                    let (_col, pic_row, _cols, pic_rows) =
                        super::pixel::picture_area(self.caps.width, self.caps.height);
                    let in_pic =
                        ev.row + 1 >= pic_row && ev.row + 1 < pic_row.saturating_add(pic_rows);
                    if in_pic && self.pixel.has_zoom() {
                        // B-145: zoom all pixel views cleanly including StationWalk.
                        let _ = self.pixel.zoom_delta(250);
                        return;
                    }
                }
                self.scroll_focused(-3, r);
            }
            MouseKind::ScrollDown => {
                if self.pixel.is_active() {
                    let (_col, pic_row, _cols, pic_rows) =
                        super::pixel::picture_area(self.caps.width, self.caps.height);
                    let in_pic =
                        ev.row + 1 >= pic_row && ev.row + 1 < pic_row.saturating_add(pic_rows);
                    if in_pic && self.pixel.has_zoom() {
                        // B-145: zoom all pixel views cleanly including StationWalk.
                        let _ = self.pixel.zoom_delta(-250);
                        return;
                    }
                }
                self.scroll_focused(3, r);
            }
            MouseKind::Down(MouseButton::Left) => {
                // 1. Top tab strip click (exact drawn span hit ranges, B-105)
                if let Some((rect, ref hits)) = self.last_tab_hits
                    && ev.row == rect.y
                    && ev.col >= rect.x
                    && ev.col < rect.x.saturating_add(rect.width)
                    && let Some((_, _, sid)) =
                        hits.iter().find(|(s, e, _)| ev.col >= *s && ev.col < *e)
                {
                    let digit = sid.0;
                    self.switch_screen(digit, r);
                    return;
                }
                // 2. Chat offer chip click
                if let Some((rect, ref hits)) = self.last_offer_bar_hits
                    && ev.row == rect.y
                    && ev.col >= rect.x
                    && ev.col < rect.x.saturating_add(rect.width)
                    && let Some((_, _, key_opt)) =
                        hits.iter().find(|(s, e, _)| ev.col >= *s && ev.col < *e)
                {
                    match key_opt.clone() {
                        Some(key) => {
                            if let Some(idx) = self.chat_offers.iter().position(|o| o.key == key) {
                                self.fill_from_chat_offer(idx);
                            }
                        }
                        None => self.dismiss_chat_offers(),
                    }
                    return;
                }
                // 3. Context Action Bar slot click (exact drawn slot hit ranges, B-105)
                if let Some((rect, ref hits)) = self.last_action_bar_hits
                    && ev.row == rect.y
                    && ev.col >= rect.x
                    && ev.col < rect.x.saturating_add(rect.width)
                    && let Some(&(_, _, slot)) =
                        hits.iter().find(|(s, e, _)| ev.col >= *s && ev.col < *e)
                {
                    let _ = self.trigger_context_action_slot(slot, r);
                    return;
                }
                // 4. Click inside active Kitty pixel viewport -> tactical click-to-lock
                if self.pixel.is_active() && !self.has_modal_overlay() {
                    let (_col, pic_row, _cols, pic_rows) =
                        super::pixel::picture_area(self.caps.width, self.caps.height);
                    let in_pic =
                        ev.row + 1 >= pic_row && ev.row + 1 < pic_row.saturating_add(pic_rows);
                    if in_pic && self.pixel.kind() == PictureKind::Cockpit {
                        if let Some(cockpit) = self.panels.get(COCKPIT_FEED)
                            && !super::ground_tactics::is_ground_wrecked(cockpit)
                            && let Some(best) =
                                super::ground_tactics::pick_best_hostile_designator(cockpit)
                        {
                            r.push_submit(format!("LOCK {best}"));
                            return;
                        }
                    } else if in_pic
                        && matches!(
                            self.pixel.kind(),
                            PictureKind::SpaceCockpit | PictureKind::Holotank
                        )
                        && !self.pixel.docking_active()
                    {
                        let space = self
                            .panels
                            .get(mush_pixel::space_cockpit::SPACE_COCKPIT_FEED);
                        let holo = self.panels.get(mush_pixel::holotank::SPACE_HOLOTANK_FEED);
                        let snap = space
                            .map(super::space_tactics::SpaceFireSnapshot::decode)
                            .unwrap_or_default();
                        if !snap.is_wrecked() {
                            let contacts =
                                super::space_tactics::extract_orbital_contacts(space, holo);
                            if let Some(foe) = contacts.iter().find(|c| c.is_hostile_ship()) {
                                r.push_submit(format!("+tac/lock {}", foe.id));
                                return;
                            }
                        }
                    }
                }
                r.redraw = false;
            }
            MouseKind::Down(_) => {
                r.redraw = false;
            }
        }
    }

    /// `@sounds on|off` (doc 21 cut G.10).
    pub fn set_sounds(&mut self, on: bool) {
        self.sounds.set_on(on);
    }

    /// `@sounds`' report: on, the terminal's name, and whether by name.
    #[must_use]
    pub fn sounds_report(&self) -> (bool, Option<String>, bool) {
        (
            self.sounds.is_on(),
            self.sounds.terminal().map(str::to_string),
            self.sounds.by_name(),
        )
    }

    /// Which picture the view draws (doc 21 cut G.5b).
    #[must_use]
    pub fn pixel_kind(&self) -> super::pixel::PictureKind {
        self.pixel.kind()
    }

    /// The replay picture's cursor (doc 21 cut G.8).
    #[must_use]
    pub fn pixel_replay(&self) -> super::pixel::ReplayClock {
        self.pixel.replay()
    }

    /// One frame-clock tick: advance the camera.
    pub fn pixel_tick(&mut self) {
        let now = Instant::now();
        self.pixel.tick(now);
        if self.pixel.kind() == PictureKind::StationWalk && self.port_walk.tick_at(now) {
            self.pixel.invalidate_last_sent();
        }
        // Doc 21 cut G.8: a playing replay moves the panes with it.
        self.pixel_replay_follow(false);
    }

    /// The frame clock's wait (20 Hz, or ~1 ms when `u` uncapped it).
    #[must_use]
    pub fn pixel_interval(&self) -> std::time::Duration {
        self.pixel.interval()
    }

    /// The view's helm orders since the last call (doc 21 cut G.4), for the
    /// output pump to send as typed lines.
    pub fn pixel_take_orders(&mut self) -> Vec<String> {
        let mut out = self.pixel.take_orders();
        out.extend(self.port_walk.take_orders());
        out
    }

    /// Bytes for the terminal ahead of the next text frame (the kitty
    /// keyboard protocol's push and pop).
    pub fn pixel_take_terminal_bytes(&mut self) -> Vec<u8> {
        self.pixel.take_terminal_bytes()
    }

    /// Whether the view has the kitty keyboard protocol pushed.
    #[must_use]
    pub fn pixel_keyboard_pushed(&self) -> bool {
        self.pixel.keyboard_pushed()
    }

    /// Which way the view's helm is turning the tank: `-1`, `0`, `1`.
    #[must_use]
    pub fn pixel_turning(&self) -> i8 {
        self.pixel.helm().turning()
    }

    /// Leaving the TUI with the view open: stop a turn in progress and hand
    /// back its order, if the stop made one (a turn let go inside the tap's
    /// fifth of a second stands on the degree its press ordered).
    pub fn pixel_leave_orders(&mut self) -> Vec<String> {
        self.port_walk.stop_motion();
        self.pixel.stop_helm(Instant::now());
        let mut out = self.pixel.take_orders();
        out.extend(self.port_walk.take_orders());
        out
    }

    /// The encoder of the picture a close since the last call took off
    /// screen (the caller frees a kitty image or wipes a sixel one).
    pub fn pixel_take_close(&mut self) -> Option<mush_pixel::caps::Encoder> {
        self.pixel.take_close()
    }

    /// The encoder of the picture on screen, if any.
    #[must_use]
    pub fn pixel_shown(&self) -> Option<mush_pixel::caps::Encoder> {
        self.pixel.shown()
    }

    /// A sixel picture's cell box, 0-based, for the backend to watch.
    #[must_use]
    pub fn pixel_sixel_box(&self) -> Option<(u16, u16, u16, u16)> {
        self.pixel.sixel_box()
    }

    /// The text frame wrote over the sixel picture: send it again.
    pub fn pixel_text_touched(&mut self) {
        self.pixel.text_touched();
    }

    /// Whether the next picture goes out under a full text repaint.
    pub fn pixel_take_wipe(&mut self) -> bool {
        self.pixel.take_wipe()
    }

    /// `@pixel/encoder <choice>` for this connection.
    pub fn pixel_set_choice(&mut self, choice: mush_pixel::caps::EncoderChoice) {
        self.pixel.set_choice(choice);
    }

    /// What the probe found, in words, and the encoder the view would draw
    /// in now (for `@pixel/encoder`'s answer).
    pub fn pixel_report(&mut self) -> (&'static str, Option<mush_pixel::caps::Encoder>) {
        let now = Instant::now();
        (self.pixel.probe_words(now), self.pixel.encoder(now))
    }

    /// Bytes that free all Kitty graphics images owned by this session (both legacy
    /// `IMAGE_ID = 1` and retained compositors including `IMAGE_ID_STATION_WALK = 189`)
    /// and pop the Kitty keyboard protocol when leaving the TUI (`@notui` / detach, `SSH-H-04`).
    pub fn pixel_close_bytes(&mut self) -> Vec<u8> {
        let mut out = Vec::new();
        if self.pixel.keyboard_pushed() {
            out.extend_from_slice(b"\x1b[<u");
        }
        let retained = self.pixel.cleanup_25d_bytes();
        if self.pixel.shown() == Some(mush_pixel::caps::Encoder::Kitty) {
            out.extend_from_slice(&mush_pixel::kitty::delete_bytes(super::pixel::IMAGE_ID));
        }
        out.extend(retained);
        out
    }

    /// The kitty bytes that place this tick's picture, or nothing (closed,
    /// no encoder, no frame held, or unchanged since the last send). The
    /// picture reads its feeds from the panel store, as every pane does.
    pub fn pixel_paint(&mut self) -> Vec<u8> {
        let w = self.caps.width.clamp(1, crate::caps::MAX_WIDTH);
        let h = self.caps.height.clamp(1, crate::caps::MAX_HEIGHT);
        let TuiApp {
            pixel,
            panels,
            picture,
            port_walk,
            ..
        } = self;
        if pixel.kind() == PictureKind::StationWalk {
            // `SSH-H-01`: short-circuit idle ticks BEFORE serializing `to_feed_value()`,
            // rasterizing 2.5D/1P frames, and PNG-encoding Kitty payloads.
            let now = Instant::now();
            let Some(key) = pixel.station_walk_paint_key(port_walk.scene_generation(), w, h, now)
            else {
                return Vec::new();
            };
            if pixel.station_walk_is_unchanged(key) {
                return Vec::new();
            }
            let feeds = super::pixel::WithFeed {
                base: &*panels,
                name: mush_pixel::station_walk::STATION_WALK_FEED,
                value: port_walk.to_feed_value(),
            };
            let bytes = pixel.paint(&feeds, w, h, now);
            if !bytes.is_empty() {
                pixel.mark_station_walk_painted(key);
            }
            return bytes;
        }
        // Doc 21 cut G.8: the replay's cursor is the view's, and reaches the
        // picture as a client-local feed beside the held ones.
        if pixel.kind() == PictureKind::Replay {
            let cursor = serde_json::json!({
                "match": picture.map_or(0, |p| p.match_id),
                "t_ms": pixel.replay().t_ms,
                "focus": picture.map_or(0, |p| p.focus),
                "view": pixel.replay().view.as_str(),
            });
            let feeds = super::pixel::WithFeed {
                base: &*panels,
                name: mush_pixel::replay::REPLAY_CURSOR_FEED,
                value: cursor,
            };
            return pixel.paint(&feeds, w, h, Instant::now());
        }
        pixel.paint(&*panels, w, h, Instant::now())
    }

    /// `[pixel]`'s knobs for this connection's view (doc 21 G.1b).
    pub fn pixel_set_config(&mut self, cfg: super::pixel::PixelConfig) {
        self.pixel.set_config(cfg);
    }

    /// The pump's picture write took `took` (G.1b's step-down).
    pub fn pixel_write_took(&mut self, took: std::time::Duration) -> super::pixel::StepChange {
        self.pixel.write_took(took, Instant::now())
    }

    /// `@pixel/stats`'s lines (G.1b).
    pub fn pixel_stats_lines(&mut self) -> Vec<String> {
        self.pixel.stats_lines(Instant::now())
    }

    /// The view's counters.
    #[must_use]
    pub fn pixel_stats(&self) -> super::pixel::Stats {
        self.pixel.stats
    }

    fn draw_floor(&mut self, frame: &mut Frame<'_>, area: Rect) {
        let now = self.now();
        let [top, input_area] = Layout::vertical([
            Constraint::Min(0),
            Constraint::Length(INPUT_H.min(area.height)),
        ])
        .areas(area);
        let sentence = [dim_span_owned(&floor_line(area.width))];
        let lines: Vec<Line<'static>> = wrap_spans(&sentence, usize::from(top.width))
            .into_iter()
            .map(Line::from)
            .collect();
        frame.render_widget(Paragraph::new(Text::from(lines)), top);
        self.market.draw(frame, top);
        self.draw_input(frame, input_area);
        if self.palette.is_some() {
            self.draw_palette(frame, top);
        }
        if self.help {
            self.draw_help(frame, area);
        }
        self.draw_workshop(frame, area);
        if self.quests_overlay.open
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            let stowage = self.port_walk.quest_stowage_telemetry();
            let cur_port = self.current_quest_port_owned();
            render_quest_overlay_full(
                frame,
                area,
                &self.quests_overlay,
                &self.quests_snap,
                stowage.as_ref(),
                cur_port.as_deref(),
            );
        }
        if self.avatar_modal.open
            && self.answering.is_none()
            && self.input_mode == InputMode::Normal
        {
            self.avatar_modal.draw(frame, area);
        }
        if self.world_desk.open && self.answering.is_none() && self.input_mode == InputMode::Normal
        {
            self.world_desk.draw(frame, area);
        }
        if self.squad_desk.open && self.answering.is_none() && self.input_mode == InputMode::Normal
        {
            self.squad_desk.draw(frame, area);
        }
        self.evict_expired_requests(now);
        if self.answering.is_none() && !self.requests.is_empty() {
            self.draw_request(frame, area);
        }
    }

    fn current_quest_port_owned(&self) -> Option<String> {
        self.port_walk
            .current_port_slug()
            .or_else(|| {
                self.panels.get(CHART_FEED).and_then(|v| {
                    v.pointer("/chart/vantage/port")
                        .and_then(Value::as_str)
                        .filter(|s| !s.is_empty())
                        .or_else(|| {
                            v.pointer("/chart/vantage/body")
                                .and_then(Value::as_str)
                                .filter(|s| !s.is_empty())
                        })
                })
            })
            .map(ToOwned::to_owned)
    }

    fn draw_tabs(&mut self, frame: &mut Frame<'_>, area: Rect, now: i64) {
        // The client-side count (`PanelStore::unread_of`), not the server's
        // `unread`, whose cursor advances on live delivery; nothing while the
        // channel screen is in front, since the reader is looking at it.
        let comsys_unread = if self.looking_at_channels() {
            0
        } else {
            self.panels.total_unread()
        };
        let tabs: Vec<(u8, &str, usize)> = self
            .available_screens()
            .map(|s| {
                let badge = match s.name {
                    "mail" => self.mail_unread,
                    "chan" => usize::try_from(comsys_unread).unwrap_or(0),
                    _ => 0,
                };
                (s.id.0, s.name, badge)
            })
            .collect();
        let dot = if self.caps.utf8 { "\u{25cf}" } else { "*" };
        let mut right = String::new();
        if let Some(name) = &self.manifest.character {
            right.push_str(name);
            right.push(' ');
        }
        right.push_str(&format!(
            "{dot} {} on {}",
            self.who.len(),
            super::render::hhmm(now)
        ));
        let (line, rel_hits) =
            tab_strip_with_hits(&tabs, self.active.0, &right, usize::from(area.width));
        let hits: Vec<(u16, u16, ScreenId)> = rel_hits
            .into_iter()
            .map(|(s, e, id)| {
                (
                    area.x.saturating_add(s),
                    area.x.saturating_add(e),
                    ScreenId(id),
                )
            })
            .collect();
        self.last_tab_hits = Some((area, hits));
        frame.render_widget(Paragraph::new(line), area);
    }

    fn draw_status(&self, frame: &mut Frame<'_>, area: Rect) {
        let exit_keys = if self.screen().exits_are_keys {
            self.exit_keys.clone()
        } else {
            Vec::new()
        };
        let mut line = status_line(
            self.room.as_ref(),
            &exit_keys,
            self.caps.utf8,
            &self.theme,
            self.caps.color,
        );
        let sep = if self.caps.utf8 { " \u{00b7} " } else { " | " };
        for (name, _) in &self.thinking {
            line.spans.push(dim_span_owned(sep));
            line.spans
                .push(dim_span_owned(&format!("{name} is thinking")));
        }
        for (name, _) in &self.composing {
            line.spans.push(dim_span_owned(sep));
            line.spans
                .push(dim_span_owned(&format!("{name} is typing")));
        }
        if self.notice_unseen > 0 {
            let bell = if self.caps.utf8 { "\u{1f514}" } else { "!" };
            line.spans.push(dim_span_owned(sep));
            line.spans.push(Span::styled(
                format!("{bell} {} new", self.notice_unseen),
                Style::default().add_modifier(Modifier::BOLD),
            ));
        }
        let status_stowage = self.port_walk.quest_stowage_telemetry();
        if let Some((badge, color)) = self
            .quests_snap
            .status_bar_quest_badge_with_stowage(status_stowage.as_ref())
        {
            line.spans.push(dim_span_owned(sep));
            let style = if matches!(self.caps.color, mush_proto::ColorDepth::None) {
                Style::default().add_modifier(Modifier::BOLD)
            } else {
                Style::default().fg(color).add_modifier(Modifier::BOLD)
            };
            line.spans.push(Span::styled(badge, style));
        }
        // 17g cut C3b: the market desk's status on the market screen (the
        // server's `line`, `message` or first `Shown` line, or the desk's own
        // sentence), and the legal actions' status on a screen with the
        // actions panel (the web's ten sentences).
        let desk =
            if self.active == MARKET_SCREEN {
                self.market.status()
            } else if self.screen().panes.iter().any(
                |p| matches!(p.content, PaneContent::View { view, .. } if view == "legal.actions"),
            ) {
                self.market.action_status()
            } else {
                ""
            };
        if !desk.is_empty() {
            line.spans.push(dim_span_owned(sep));
            line.spans.push(Span::styled(
                sanitize(desk),
                Style::default().add_modifier(Modifier::BOLD),
            ));
        }
        frame.render_widget(Paragraph::new(line), area);
    }

    fn draw_legend(&self, frame: &mut Frame<'_>, area: Rect) {
        let bindings: Vec<(char, &str)> = self.keys().iter().map(|b| (b.key, b.label)).collect();
        frame.render_widget(
            Paragraph::new(legend_line(
                self.mode == Mode::Input,
                &bindings,
                self.caps.utf8,
                usize::from(area.width),
            )),
            area,
        );
    }

    fn draw_body(&mut self, frame: &mut Frame<'_>, area: Rect) {
        if area.height == 0 {
            return;
        }
        let panes = self.visible_panes(area);
        let col_w = |slot: PaneSlot| {
            panes
                .iter()
                .filter(|p| p.slot == slot)
                .map(|p| p.min_w)
                .max()
                .unwrap_or(0)
        };
        let left_w = col_w(PaneSlot::Left);
        let right_w = col_w(PaneSlot::Right);
        // The Right column shares the surplus with Main rather than staying
        // at `max(min_w)` at every width (interface plan I8): the tactical
        // screens' right column carries whole table rows — a before/after
        // line is 36 columns for the reference frame — and a fixed 34 once
        // clipped the pane at every width. Since 16b cut B.3
        // `draw_pane` wraps every panel row at its pane's edge, so the share
        // no longer decides whether a row is read at all: it keeps a row on
        // ONE line where the terminal has the width. `visible_panes` is unchanged, so no
        // survivor set moves; only screens that DECLARE the split take it,
        // which keeps the rails (the WHO rail, the channel list) at the width
        // they were designed for.
        let right_w = if right_w > 0 && self.screen().right_shares_surplus {
            let main_min = panes
                .iter()
                .filter(|p| p.slot == PaneSlot::Main)
                .map(|p| p.min_w)
                .max()
                .unwrap_or(0);
            let surplus = area.width.saturating_sub(left_w + main_min + right_w);
            right_w + surplus / 2
        } else {
            right_w
        };
        let [left, main, right] = Layout::horizontal([
            Constraint::Length(left_w),
            Constraint::Min(1),
            Constraint::Length(right_w),
        ])
        .areas(area);
        for (slot, column) in [
            (PaneSlot::Left, left),
            (PaneSlot::Main, main),
            (PaneSlot::Right, right),
        ] {
            let in_slot: Vec<PaneSpec> = panes.iter().filter(|p| p.slot == slot).copied().collect();
            if in_slot.is_empty() || column.width == 0 {
                continue;
            }
            let shares: Vec<Constraint> = in_slot
                .iter()
                .map(|_| Constraint::Ratio(1, in_slot.len() as u32))
                .collect();
            let areas = Layout::vertical(shares).split(column);
            let mins: Vec<u16> = in_slot.iter().map(|p| p.min_h + 2).collect();
            let rects = honour_min_heights(&areas, &mins);
            for (spec, rect) in in_slot.iter().zip(rects.iter()) {
                self.draw_pane(frame, *spec, *rect);
            }
        }
    }

    fn pane_block(&self, spec: PaneSpec, focused: bool) -> Block<'static> {
        let color = match spec.role {
            BorderRole::Neutral => None,
            BorderRole::Unit => Some(Color::Indexed(6)),
            BorderRole::Ic => Some(Color::Indexed(2)),
            BorderRole::Ooc => Some(Color::Indexed(3)),
            BorderRole::Danger => Some(Color::Indexed(1)),
        };
        let mut style = Style::default();
        if let Some(c) = color
            && !matches!(self.caps.color, mush_proto::ColorDepth::None)
        {
            style = style.fg(c);
        }
        if focused {
            style = style.add_modifier(Modifier::BOLD);
        } else {
            style = style.add_modifier(Modifier::DIM);
        }
        // The backlog pane frames ONE channel's messages, and its title was
        // the literal word "channel" (look-back I7-C16) while the plan said
        // it named the channel. The name is server-supplied, so it is cut to
        // printable ASCII and bounded before it touches a border.
        let name = match spec.content {
            PaneContent::Backlog => self
                .selected_channel()
                .map(|c| ascii_title(&c))
                .filter(|c| !c.is_empty())
                .unwrap_or_else(|| spec.title.to_string()),
            _ => spec.title.to_string(),
        };
        let title = if focused { format!(" {name} ") } else { name };
        Block::default()
            .borders(Borders::ALL)
            .border_style(style)
            .title(title)
    }

    fn draw_pane(&mut self, frame: &mut Frame<'_>, spec: PaneSpec, area: Rect) {
        let focused = self
            .screen()
            .panes
            .get(self.focus)
            .is_some_and(|p| p.id == spec.id);
        let block = self.pane_block(spec, focused);
        let inner = block.inner(area);
        frame.render_widget(block, area);
        if inner.width == 0 || inner.height == 0 {
            return;
        }
        match spec.content {
            PaneContent::Scrollback => self.draw_scrollback(frame, inner),
            PaneContent::Who => {
                let lines = if self.who.is_empty() {
                    vec![Line::from(dim_span_owned("(loading...)"))]
                } else {
                    render_who_rail(&self.who, &self.theme, self.caps.color, self.caps.utf8)
                };
                let route_hop = self.port_walk.next_quest_hop();
                let stowage = self.port_walk.quest_stowage_telemetry();
                let cur_port = self.port_walk.current_port_slug().or_else(|| {
                    self.panels.get(CHART_FEED).and_then(|v| {
                        v.pointer("/chart/vantage/port")
                            .and_then(Value::as_str)
                            .filter(|s| !s.is_empty())
                            .or_else(|| {
                                v.pointer("/chart/vantage/body")
                                    .and_then(Value::as_str)
                                    .filter(|s| !s.is_empty())
                            })
                    })
                });
                let tracker_lines = render_quest_tracker_lines_full(
                    &self.quests_snap,
                    self.quests_overlay.tracked_key.as_deref(),
                    route_hop.as_ref(),
                    stowage.as_ref(),
                    cur_port,
                );
                if !tracker_lines.is_empty() && inner.height >= 5 {
                    let max_tracker = inner.height.saturating_sub(2);
                    let tracker_h = (tracker_lines.len() as u16 + 1).min(max_tracker).max(3);
                    let [who_rect, tracker_rect] =
                        Layout::vertical([Constraint::Min(2), Constraint::Length(tracker_h)])
                            .areas(inner);
                    frame.render_widget(Paragraph::new(Text::from(lines)), who_rect);
                    let q_block = Block::default()
                        .borders(Borders::TOP)
                        .border_style(Style::default().fg(Color::Yellow))
                        .title(" Quests [F11] ");
                    frame.render_widget(
                        Paragraph::new(Text::from(tracker_lines))
                            .block(q_block)
                            .wrap(Wrap { trim: true }),
                        tracker_rect,
                    );
                } else {
                    frame.render_widget(Paragraph::new(Text::from(lines)), inner);
                }
            }
            _ => {
                // 16b cut Q.4: the one place a pane is told how big it is.
                let rows = self.pane_rows(&spec, Some((inner.width, inner.height)));
                let ui = self.pane_ui(spec.id);
                // 16b cut Q.4: the highlight follows its row's KEY, not the
                // index it was last at — the rows under it change as fast as
                // the arena pulses.
                let selected = self.anchored(spec.id, &rows);
                // **16b cut B.3** (`B-10`): every row wraps at the pane's edge
                // into as many lines as it takes — the rule `scrollback_rows`
                // has always used, through the same `wrap_spans` — so a narrow
                // pane costs rows and never words. One rule for every panel
                // pane on every screen. The map's rows are exactly the window's
                // width and never wrap. Each wrapped line remembers its SOURCE
                // row: the highlight lies on every line of the selected row, and
                // `anchored`, `selected_row` and the keys stay on source rows.
                let width = usize::from(inner.width);
                let mut lines: Vec<(usize, Line<'static>)> = Vec::new();
                // The first wrapped line of each source row (a prefix sum).
                let mut first_line: Vec<usize> = Vec::with_capacity(rows.rows.len());
                for (i, r) in rows.rows.into_iter().enumerate() {
                    first_line.push(lines.len());
                    let highlight = spec.selectable && i == selected && r.selectable;
                    let style = if highlight {
                        r.line.style.add_modifier(Modifier::REVERSED)
                    } else {
                        r.line.style
                    };
                    for spans in wrap_spans(&r.line.spans, width) {
                        lines.push((i, Line::from(spans).style(style)));
                    }
                }
                let total = lines.len();
                let h = usize::from(inner.height);
                let mut scroll = ui.scroll.min(total.saturating_sub(h));
                // The scroll follows the highlight over WRAPPED lines, anchored
                // on the selected row's first line: it is always in view, and
                // the rest of the row is brought in below it where it fits.
                if spec.selectable
                    && let Some(&anchor) = first_line.get(selected)
                {
                    let last = first_line
                        .get(selected + 1)
                        .map_or(total, |next| *next)
                        .saturating_sub(1)
                        .max(anchor);
                    if anchor < scroll {
                        scroll = anchor;
                    } else if last >= scroll + h {
                        scroll = (last + 1 - h).min(anchor);
                    }
                }
                let lines: Vec<Line<'static>> = lines.into_iter().map(|(_, line)| line).collect();
                frame.render_widget(
                    Paragraph::new(Text::from(lines))
                        .scroll((u16::try_from(scroll).unwrap_or(u16::MAX), 0)),
                    inner,
                );
            }
        }
    }

    /// The scrollback rows for a pane `width` wide: each entry's body
    /// wrapped with a hanging indent under the gutter; the gutter is dropped
    /// on a pane too narrow to hold it.
    #[cfg(test)]
    fn scrollback_rows(&self, width: usize) -> Vec<Line<'static>> {
        let mut rows = Vec::new();
        // `/clear` hides a prefix rather than dropping it (see `cleared`).
        for entry in self.scrollback.iter().skip(self.cleared) {
            rows.extend(wrap_entry(entry, width));
        }
        rows
    }

    /// Ensure [`Self::scrollback_wrap`] holds per-entry wrapped row counts for
    /// `width` and `self.cleared`. Rebuilt only on pane width change, `/clear`,
    /// or narrative backlog prepend; live [`Self::push_entry`] updates it in
    /// O(1) per entry.
    fn ensure_scrollback_wrap(&mut self, width: usize) {
        let visible_len = self.scrollback.len().saturating_sub(self.cleared);
        let valid = self.scrollback_wrap.as_ref().is_some_and(|idx| {
            idx.width == width && idx.cleared == self.cleared && idx.counts.len() == visible_len
        });
        if valid {
            return;
        }
        let (_, body_w) = scrollback_body_width(width);
        let mut counts = VecDeque::with_capacity(visible_len);
        let mut total_rows = 0usize;
        for entry in self.scrollback.iter().skip(self.cleared) {
            let n = wrap_spans_count(&entry.body, body_w);
            counts.push_back(n);
            total_rows = total_rows.saturating_add(n);
        }
        self.scrollback_wrap = Some(ScrollbackWrapIndex {
            width,
            cleared: self.cleared,
            counts,
            total_rows,
        });
    }

    /// Wrap only the visible scrollback rows in the current viewport window
    /// using cached per-entry row counts.
    fn scrollback_window_rows(&mut self, width: usize, h: usize) -> Vec<Line<'static>> {
        self.ensure_scrollback_wrap(width);
        let (total_rows, start, end) = {
            let Some(idx) = self.scrollback_wrap.as_ref() else {
                return Vec::new();
            };
            let total_rows = idx.total_rows;
            let max_scroll = total_rows.saturating_sub(h);
            // Remembered for the scroll-to-top trigger: a key handler cannot
            // measure the buffer (it does not know the pane's height), and the
            // draw path can never issue a query (it returns nothing).
            self.last_max_scroll = max_scroll;
            self.scroll_off = self.scroll_off.min(max_scroll);
            let start = max_scroll - self.scroll_off;
            let end = start.saturating_add(h).min(total_rows);
            (total_rows, start, end)
        };
        if start >= end {
            return Vec::new();
        }
        let Some(idx) = self.scrollback_wrap.as_ref() else {
            return Vec::new();
        };
        let mut shown = Vec::with_capacity(end - start);
        if total_rows - end <= start {
            let mut row_end = total_rows;
            let mut chunks: Vec<Vec<Line<'static>>> = Vec::new();
            for (entry, &cnt) in self
                .scrollback
                .iter()
                .skip(self.cleared)
                .zip(idx.counts.iter())
                .rev()
            {
                let row_start = row_end.saturating_sub(cnt);
                if row_start < end && row_end > start {
                    let wrapped = wrap_entry(entry, width);
                    let take_from = start.saturating_sub(row_start);
                    let take_to = end.saturating_sub(row_start).min(wrapped.len());
                    if take_from < take_to {
                        chunks.push(
                            wrapped
                                .into_iter()
                                .skip(take_from)
                                .take(take_to - take_from)
                                .collect(),
                        );
                    }
                }
                row_end = row_start;
                if row_end <= start {
                    break;
                }
            }
            for chunk in chunks.into_iter().rev() {
                shown.extend(chunk);
            }
        } else {
            let mut row_start = 0usize;
            for (entry, &cnt) in self
                .scrollback
                .iter()
                .skip(self.cleared)
                .zip(idx.counts.iter())
            {
                let row_end = row_start.saturating_add(cnt);
                if row_end > start && row_start < end {
                    let wrapped = wrap_entry(entry, width);
                    let take_from = start.saturating_sub(row_start);
                    let take_to = end.saturating_sub(row_start).min(wrapped.len());
                    if take_from < take_to {
                        shown.extend(
                            wrapped
                                .into_iter()
                                .skip(take_from)
                                .take(take_to - take_from),
                        );
                    }
                }
                row_start = row_end;
                if row_start >= end {
                    break;
                }
            }
        }
        shown
    }

    fn draw_scrollback(&mut self, frame: &mut Frame<'_>, inner: Rect) {
        let shown =
            self.scrollback_window_rows(usize::from(inner.width), usize::from(inner.height));
        frame.render_widget(Paragraph::new(Text::from(shown)), inner);
    }

    fn draw_input(&self, frame: &mut Frame<'_>, area: Rect) {
        let input = self.mode == Mode::Input;
        let mut title = String::from("input");
        if self.sticky != StickyMode::None {
            title.push_str(&format!(" \u{2039}{}\u{203a}", self.sticky.label()));
        }
        if !input {
            title.push_str(" \u{2039}nav\u{203a} Enter to type");
        }
        if !self.caps.utf8 {
            title = title.replace('\u{2039}', "<").replace('\u{203a}', ">");
        }
        let border = if input {
            Style::default().add_modifier(Modifier::BOLD)
        } else {
            Style::default().add_modifier(Modifier::DIM)
        };
        let block = Block::default()
            .borders(Borders::ALL)
            .border_style(border)
            .title(title);
        let inner = block.inner(area);
        let shown = self.shown_input();
        let prefix = format!("{}{}", self.prompt, shown);
        let text_style = if input {
            Style::default()
        } else {
            Style::default().add_modifier(Modifier::DIM)
        };
        let para =
            Paragraph::new(Line::from(Span::styled(prefix.clone(), text_style))).block(block);
        frame.render_widget(para, area);
        if input
            && !self.workshop.open
            && !self.market.form_open()
            && inner.width > 0
            && inner.height > 0
        {
            let shown_cursor = match self.input_mode {
                InputMode::NoEcho => 0,
                _ => self.line.cursor(),
            };
            let used = (self.prompt.chars().count() + shown_cursor)
                .min(usize::from(inner.width.saturating_sub(1)));
            frame.set_cursor_position(Position {
                x: inner.x + u16::try_from(used).unwrap_or(0),
                y: inner.y,
            });
        }
    }

    fn draw_palette(&self, frame: &mut Frame<'_>, body: Rect) {
        let Some(p) = &self.palette else {
            return;
        };
        let rows = p.entries.len().clamp(1, MAX_PALETTE_ROWS);
        let h = u16::try_from(rows + 2).unwrap_or(u16::MAX).min(body.height);
        if h < 3 || body.width < 10 {
            return;
        }
        let w = body.width.min(60);
        let area = Rect {
            x: body.x,
            y: body.y + body.height - h,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, area);
        let first = p.selected.saturating_sub(rows - 1);
        let lines: Vec<Line<'static>> = if p.entries.is_empty() {
            vec![Line::from(dim_span_owned("(no matches)"))]
        } else {
            p.entries
                .iter()
                .enumerate()
                .skip(first)
                .take(rows)
                .map(|(i, e)| {
                    let text = format!("{:<20} {}", sanitize(&e.label), sanitize(&e.detail));
                    let mut style = if e.quest_action.is_some() {
                        let col = if e.label.contains("[RECOVER RIG FIRST]")
                            || e.detail.contains("[RECOVER RIG FIRST]")
                        {
                            Color::LightRed
                        } else if e.label.starts_with("[?]")
                            || e.label.contains("[ORE HOLD READY]")
                            || e.detail.contains("[ORE HOLD READY]")
                            || e.detail.contains("[PRE-FLIGHT OK]")
                            || e.detail.contains("[READY]")
                            || e.detail.contains("[HOLD READY]")
                        {
                            Color::Green
                        } else {
                            Color::Yellow
                        };
                        Style::default().fg(col).add_modifier(Modifier::BOLD)
                    } else {
                        Style::default()
                    };
                    if i == p.selected {
                        style = style.add_modifier(Modifier::REVERSED);
                    }
                    Line::from(Span::styled(text, style))
                })
                .collect()
        };
        let block = Block::default().borders(Borders::ALL).title("palette");
        frame.render_widget(Paragraph::new(Text::from(lines)).block(block), area);
    }

    /// The server-initiated request overlay (interface plan I10): the prompt,
    /// the options (a confirm as `y`/`n`, a choice numbered), and the keys.
    fn draw_request(&self, frame: &mut Frame<'_>, area: Rect) {
        let Some(req) = self.requests.front() else {
            return;
        };
        let mut lines: Vec<Line<'static>> = vec![Line::from(Span::styled(
            sanitize(&req.prompt.to_plain_text()),
            Style::default().add_modifier(Modifier::BOLD),
        ))];
        lines.push(Line::from(""));
        match req.kind {
            RequestKind::Confirm => {
                lines.push(Line::from("y  yes      n  no"));
            }
            RequestKind::Choice => {
                for (i, o) in req.options.iter().enumerate().take(9) {
                    lines.push(Line::from(format!("{}  {}", i + 1, sanitize(&o.label))));
                }
            }
            RequestKind::Target | RequestKind::Text => {
                lines.push(Line::from(dim_span_owned("Enter to type your answer")));
            }
        }
        lines.push(Line::from(""));
        lines.push(Line::from(dim_span_owned(
            "Esc cancels (the game decides for you)",
        )));
        let h = u16::try_from(lines.len() + 2)
            .unwrap_or(u16::MAX)
            .min(area.height);
        let w = area.width.min(64);
        if h < 3 || w < 10 {
            return;
        }
        let rect = Rect {
            x: area.x + (area.width - w) / 2,
            y: area.y + (area.height - h) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, rect);
        // With more than one ask open, say so: the answer goes to THIS one,
        // and the next takes its place when it does.
        let title = match self.requests.len() {
            0 | 1 => "the game asks".to_string(),
            n => format!("the game asks (1 of {n})"),
        };
        let block = Block::default().borders(Borders::ALL).title(title);
        frame.render_widget(Paragraph::new(Text::from(lines)).block(block), rect);
    }

    fn draw_help(&self, frame: &mut Frame<'_>, area: Rect) {
        let mut lines: Vec<Line<'static>> = vec![
            Line::from(Span::styled(
                format!("{} screen", self.screen().name),
                Style::default().add_modifier(Modifier::BOLD),
            )),
            Line::from("0-9 screens   Tab focus   Up/Down PgUp/PgDn scroll   g/G top/bottom"),
            Line::from("g (or /history) at the top loads older scene history from the server"),
            Line::from("/clear hides what is on screen; @notui then @tui starts a fresh view"),
            Line::from("Enter type   \" : ; \\ + / open the box   ^K palette   ^P mode   ^] leave"),
            Line::from("In the box: Alt+key = the nav key   Esc keeps the draft   Enter stays"),
            Line::from(
                "Alt+letter opens a lettered screen where the server publishes one (c: the sky chart, q: the quarry, m: the market)",
            ),
            Line::from("F10 or /minds: owned mind cards, ordered rules and read-only source"),
            Line::from("F11 quests   F12 World Affairs   ^B Squad desk   ^F your avatar's look"),
            Line::from("^Y first offer to the box   Alt+Shift+X clears offers   /mouse on or off"),
            Line::from(""),
        ];
        for b in self.keys() {
            lines.push(Line::from(format!("{}  {}", b.key, b.label)));
        }
        if self.screen().exits_are_keys && !self.exit_keys.is_empty() {
            let exits: Vec<String> = self
                .exit_keys
                .iter()
                .map(|(k, n)| format!("{k} {}", sanitize(n)))
                .collect();
            lines.push(Line::from(format!("exits: {}", exits.join("  "))));
        }
        lines.push(Line::from(""));
        lines.push(Line::from(dim_span_owned("Esc closes")));
        let h = u16::try_from(lines.len() + 2)
            .unwrap_or(u16::MAX)
            .min(area.height);
        let w = area.width.min(76);
        if h < 3 || w < 10 {
            return;
        }
        let rect = Rect {
            x: area.x + (area.width - w) / 2,
            y: area.y + (area.height - h) / 2,
            width: w,
            height: h,
        };
        frame.render_widget(Clear, rect);
        let block = Block::default().borders(Borders::ALL).title("help");
        frame.render_widget(Paragraph::new(Text::from(lines)).block(block), rect);
    }

    /// The input as it should appear, honoring the current [`InputMode`].
    fn shown_input(&self) -> String {
        let text = self.line.text();
        match self.input_mode {
            InputMode::Normal => text,
            InputMode::Masked => "*".repeat(text.chars().count()),
            InputMode::NoEcho => String::new(),
        }
    }
}

/// **A column's pane rects with every pane at least its own `min_h`** (16b
/// cut B.3), the equal shares `draw_body` splits a column into, repaired.
///
/// `visible_panes` keeps a pane only when its column has the rows for every
/// survivor's `min_h` plus its border, so those rows exist; an equal split
/// could still hand one pane less than it declared while a neighbour had rows
/// to spare. The cockpit's Left column is the case (16b cut AB.1): at 120 by
/// 30 it has 23 body rows, the equal split is `12/11` (ratatui gives the odd
/// row to the first pane), and the damage pane wants 14 (the shipped tank's
/// twelve rows and a border) while the status pane needs only 9 — so three
/// rows move and the column is `9/14`, both panes whole. At 120 by 34 the
/// same repair turns `14/13` into `13/14`. Where every pane already has its
/// minimum the equal split stands unchanged (every other screen's golden is
/// byte-identical); where one is short, rows move to it one at a time from
/// the pane with the most to spare (the later of a tie), and the rects are
/// re-stacked top to bottom in the column.
fn honour_min_heights(areas: &[Rect], mins: &[u16]) -> Vec<Rect> {
    let mut heights: Vec<u16> = areas.iter().map(|r| r.height).collect();
    let short = |heights: &[u16]| {
        heights
            .iter()
            .zip(mins)
            .position(|(have, want)| have < want)
    };
    if short(&heights).is_none() {
        return areas.to_vec();
    }
    while let Some(needy) = short(&heights) {
        let donor = heights
            .iter()
            .zip(mins)
            .enumerate()
            .filter(|(_, (have, want))| have > want)
            .max_by_key(|(i, (have, want))| (**have - **want, *i))
            .map(|(i, _)| i);
        let Some(donor) = donor else {
            // No pane has a row to spare: `visible_panes` should have made
            // this impossible, and the equal split is the honest fallback.
            return areas.to_vec();
        };
        if let Some(h) = heights.get_mut(donor) {
            *h -= 1;
        }
        if let Some(h) = heights.get_mut(needy) {
            *h += 1;
        }
    }
    let mut y = areas.first().map_or(0, |r| r.y);
    areas
        .iter()
        .zip(heights)
        .map(|(r, height)| {
            let rect = Rect { y, height, ..*r };
            y = y.saturating_add(height);
            rect
        })
        .collect()
}

fn loading() -> PaneRows {
    PaneRows {
        rows: vec![super::render::PaneRow {
            line: Line::from(dim_span_owned("(loading...)")),
            prefill: None,
            row_key: None,
            selectable: false,
        }],
    }
}

/// Text collapsed to a single line with all C0/C1/ESC/CSI/OSC/Kitty control
/// sequences stripped (`SSH-C-03`).
fn sanitize(s: &str) -> String {
    super::backend::sanitize_control_sequences(s)
}

/// The most characters a server-supplied pane title may spend on a border.
const MAX_PANE_TITLE: usize = 16;

/// A server-supplied string safe to draw INTO a pane border: printable ASCII
/// only (a border is box-drawing, and a wide or combining char there
/// mis-measures the frame) and bounded by [`MAX_PANE_TITLE`].
fn ascii_title(s: &str) -> String {
    s.chars()
        .filter(|c| c.is_ascii_graphic() || *c == ' ')
        .take(MAX_PANE_TITLE)
        .collect::<String>()
        .trim()
        .to_string()
}

/// Build the safe `goto <exit>` command for an authored room exit name, or
/// `None` when the name is blank or contains C0/DEL/C1 control characters or
/// Unicode BiDi / line-separator controls (such as CR/LF/ESC/RLO/U+2028).
/// Prefixing `goto ` guarantees a hostile room builder's exit name (e.g.
/// `@destroy me`, `QUIT`, `"hi`, or a channel alias) can only traverse a real
/// exit and never dispatch an arbitrary command (EXT-P1-6 / `P2-CLIENT-2` /
/// `P2-CLIENT-6`; mirrors `web/src/lib/keys.ts` `exitCommand`).
#[must_use]
pub fn exit_command(name: &str) -> Option<String> {
    let trimmed = name.trim();
    if trimmed.is_empty() || trimmed.chars().any(crate::is_stripped_terminal_char) {
        return None;
    }
    Some(format!("goto {trimmed}"))
}

/// The one-letter exit keys a room offers (D-I-19): every exit whose name
/// or an alias is exactly one ASCII letter binds that letter, unless the
/// letter is a global or jump key; first exit wins a contested letter.
/// Exits whose primary name is rejected by [`exit_command`] are skipped.
#[must_use]
pub fn exit_keys(exits: &[ExitRef]) -> Vec<(char, String)> {
    let mut keys: Vec<(char, String)> = Vec::new();
    for exit in exits {
        if exit_command(&exit.name).is_none() {
            continue;
        }
        let candidates =
            std::iter::once(exit.name.as_str()).chain(exit.aliases.iter().map(String::as_str));
        for cand in candidates {
            let mut chars = cand.trim().chars();
            let (Some(c), None) = (chars.next(), chars.next()) else {
                continue;
            };
            if !c.is_ascii_alphabetic() {
                continue;
            }
            let c = c.to_ascii_lowercase();
            if GLOBAL_KEYS.contains(&c) || JUMP_KEYS.contains(&c) {
                continue;
            }
            if keys.iter().any(|(k, _)| *k == c) {
                continue;
            }
            keys.push((c, exit.name.clone()));
            break;
        }
    }
    keys
}

// Look-back LB-24: `reserved_exit_keys()` and `plain_of()` were `pub` with
// no caller anywhere — `pub mod tui` hides that from `dead_code`, so nothing
// could see it. `RESERVED_EXIT_KEYS` is already `pub` in `screen`, and
// `rich_plain` is used directly by the renderers.

/// **The entry after `current` in `items`, wrapping** (doc 20 cut SM.9's `t` and `l`): the
/// first when `current` is absent or not listed; `None` for an empty list.
fn next_in<T: Clone + PartialEq>(items: &[T], current: Option<T>) -> Option<T> {
    let at = current.and_then(|c| items.iter().position(|item| *item == c));
    match at {
        Some(i) => items.get((i + 1) % items.len()).cloned(),
        None => items.first().cloned(),
    }
}

/// Whether `feed` is one of the manifest's feeds.
#[must_use]
pub fn manifest_has(manifest: &TuiManifest, feed: &str) -> bool {
    manifest.panels.iter().any(|f| f == feed)
}

/// The read-only query that hydrates a panel FEED, mirroring the web bridge's
/// subscribe map (`mush-gateway/src/web_bridge.rs`): a feed is normally
/// answered by a handler of the same name, and these are the ones that are
/// not (look-back LB-10/LB-11 — three copies of this map exist; the long fix
/// is `Registrar::panel_feed` declaring its own keyframe query).
#[must_use]
pub fn feed_query(feed: &str) -> &str {
    match feed {
        "comsys" => "comsys.state",
        "intel" => "intel.list",
        "mail" => "mail.list",
        other => other,
    }
}

/// The panel feed a pane reads, where it has one. The two channel panes and
/// the backlog beside them all read `comsys` (`pane_rows`), which is what the
/// manifest names — `comsys.state` is only the query.
#[must_use]
fn pane_feed(content: PaneContent) -> Option<&'static str> {
    match content {
        PaneContent::Panel { feed, .. } => Some(feed),
        PaneContent::Channels { .. } | PaneContent::Backlog => Some("comsys"),
        _ => None,
    }
}

#[cfg(test)]
mod tests {
    use std::sync::atomic::{AtomicI64, Ordering};

    use super::super::screen::COCKPIT_ROWS;
    use super::*;
    use mush_proto::{
        ClientKind, ColorDepth, NarrativeKind, NoticeAction, NoticeSeverity, ObjRef, PromptSpec,
        RequestKind, RequestOption, RespondChoice, RichText, SmolStr,
    };

    fn caps() -> ClientCaps {
        ClientCaps {
            kind: ClientKind::Ssh,
            color: ColorDepth::Ansi16,
            width: 120,
            height: 34,
            utf8: true,
            structured: false,
        }
    }

    fn app() -> TuiApp {
        let mut app = TuiApp::new(caps());
        app.set_clock(|| 3600 * 14 + 60 * 30);
        app
    }

    fn room_with_exits() -> OutputEvent {
        OutputEvent::Room(RoomView {
            name: "Hall".into(),
            id: "#2".into(),
            desc: RichText::plain("A hall."),
            contents: vec![],
            exits: vec![
                ExitRef {
                    name: "North".into(),
                    aliases: vec!["n".into(), "north".into()],
                },
                ExitRef {
                    name: "quai".into(),
                    aliases: vec![],
                },
                ExitRef {
                    name: "?".into(),
                    aliases: vec!["3".into()],
                },
            ],
            zone: None,
            ambient: Default::default(),
        })
    }

    #[test]
    fn digits_switch_screens_in_nav_and_alt_digits_in_both_modes() {
        let mut app = app();
        let r = app.feed_input(b"3");
        assert_eq!(app.active_screen(), ScreenId(3));
        assert!(r.queries.iter().any(|(n, _)| n == "mail.list"));
        app.feed_input(b"\r");
        assert_eq!(app.mode(), Mode::Input);
        app.feed_input(b"6");
        assert_eq!(
            app.active_screen(),
            ScreenId(3),
            "a digit in the box inserts"
        );
        assert_eq!(app.input_text(), "6");
        app.feed_input(b"\x1b1");
        assert_eq!(
            app.active_screen(),
            ScreenId(1),
            "Alt+1 switches from the box"
        );
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "6", "Alt+1 inserted nothing");
        app.feed_input(b"\x1bOQ");
        assert_eq!(
            app.active_screen(),
            ScreenId(2),
            "F2 switches in input mode"
        );
        app.feed_input(b"\x1b[15~");
        assert_eq!(app.active_screen(), ScreenId(5));
        app.feed_input(b"9");
        assert_eq!(app.active_screen(), ScreenId(5), "no screen 9: unchanged");
    }

    #[test]
    fn a_split_alt_burst_leaves_input_mode_keeps_the_draft_then_switches() {
        let mut app = app();
        app.feed_input(b"\rlook at ");
        assert_eq!(app.mode(), Mode::Input);
        app.feed_input(b"\x1b");
        assert_eq!(app.mode(), Mode::Nav);
        assert_eq!(app.draft(), Some("look at "));
        app.feed_input(b"3");
        assert_eq!(app.active_screen(), ScreenId(3));
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "look at ", "the draft came back");
    }

    #[test]
    fn alt_letter_in_input_mode_performs_the_nav_binding_and_inserts_nothing() {
        let mut app = app();
        app.feed_input(b"3\r");
        assert_eq!(app.mode(), Mode::Input);
        let r = app.feed_input(b"\x1bs");
        assert_eq!(app.input_text(), "@mail/send ", "Alt+s prefilled send");
        assert!(r.submit.is_empty());
        app.feed_input(b"\x1b");
        // Enter restores the kept draft; ^U clears it for a fresh line.
        app.feed_input(b"1\r\x15");
        app.feed_input(b"hi");
        let r = app.feed_input(b"\x1bl");
        assert_eq!(r.submit, vec!["look".to_string()], "Alt+l ran look");
        assert_eq!(app.input_text(), "hi", "nothing inserted");
    }

    #[test]
    fn shift_tab_moves_focus_back_in_nav_and_is_inert_in_input() {
        let mut app = app();
        assert_eq!(app.focused_pane(), Some(PaneId("scrollback")));
        app.feed_input(b"\t");
        assert_eq!(app.focused_pane(), Some(PaneId("who")));
        app.feed_input(b"\x1b[Z");
        assert_eq!(app.focused_pane(), Some(PaneId("scrollback")));
        app.feed_input(b"\x1b[Z");
        assert_eq!(app.focused_pane(), Some(PaneId("actions")), "wraps");
        app.feed_input(b"\r");
        app.feed_input(b"\x1b[Z");
        assert_eq!(app.focused_pane(), Some(PaneId("actions")));
        assert_eq!(app.input_text(), "", "never mistaken for Alt+[");
        assert_eq!(app.mode(), Mode::Input);
    }

    #[test]
    fn enter_enters_input_empty_or_prefilled_from_a_focused_row() {
        let mut app = app();
        app.feed_input(b"\r");
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "");
        app.feed_input(b"\r");
        assert_eq!(
            app.mode(),
            Mode::Nav,
            "Enter on an empty box returns to nav"
        );
        app.feed_input(b"3");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("mail"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "folder": "inbox", "entries": [
                { "index": 1, "status": "unread", "from": { "name": "Zoe" }, "subject": "Hi" },
                { "index": 2, "id": 9, "status": "read", "from": { "name": "Al" }, "subject": "Later" },
            ]}),
        });
        app.feed_input(b"\x1b[B");
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "@mail id:9");
        app.feed_input(b"\x1b");
        let r = app.feed_input(b"d");
        assert_eq!(app.input_text(), "@mail/delete id:9");
        assert!(r.submit.is_empty(), "a prefill sends nothing");
    }

    #[test]
    fn enter_on_a_typed_line_submits_and_stays_in_input_mode() {
        let mut app = app();
        app.feed_input(b"\r");
        let r = app.feed_input(b"say hi\r");
        assert_eq!(r.submit, vec!["say hi".to_string()]);
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "");
        let r = app.feed_input(b"one\r\ntwo\r\n");
        assert_eq!(r.submit, vec!["one".to_string(), "two".to_string()]);
    }

    #[test]
    fn esc_keeps_the_draft_and_the_next_enter_restores_it() {
        let mut app = app();
        app.feed_input(b"\rpose waves\x1b");
        assert_eq!(app.mode(), Mode::Nav);
        assert_eq!(app.draft(), Some("pose waves"));
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "pose waves");
        assert_eq!(app.draft(), None);
    }

    #[test]
    fn triggers_enter_input_with_the_prefix_and_ctrl_k_opens_the_palette() {
        let mut app = app();
        app.feed_input(b"\"");
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "\"");
        app.feed_input(b"\x1b");
        app.feed_input(b":");
        assert_eq!(app.input_text(), ":");
        app.feed_input(b"\x1b");
        // 2026-11-24 (the owner): `+` and `/` open the box the way `"` and
        // `:` do, and neither opens the palette.
        for trigger in ["+", "/"] {
            app.feed_input(trigger.as_bytes());
            assert_eq!(app.mode(), Mode::Input, "{trigger}");
            assert_eq!(app.input_text(), trigger);
            assert!(!app.palette_open(), "{trigger}");
            app.feed_input(b"\x1b");
        }
        // A `/` typed into an empty box is just a `/`.
        app.feed_input(b"\r\x15/");
        assert_eq!(
            (app.mode(), app.input_text()),
            (Mode::Input, "/".to_string())
        );
        assert!(!app.palette_open());
        app.feed_input(b"\x15\x1b");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("commands.list"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "commands": [
                { "name": "look", "usage": "look [<thing>]", "summary": "See." },
                { "name": "@mail", "usage": "@mail [<n>]", "summary": "Mail." },
            ]}),
        });
        app.feed_input(b"\x0b");
        assert!(app.palette_open());
        assert_eq!(app.input_text(), "/");
        app.feed_input(b"lo");
        let entries = app.palette_entries();
        assert_eq!(entries.first().map(String::as_str), Some("look [<thing>]"));
        app.feed_input(b"\r");
        assert!(!app.palette_open());
        assert_eq!(
            app.input_text(),
            "look [<thing>]",
            "a game command loses the slash"
        );
        app.feed_input(b"\x15\x0bcle\r");
        assert_eq!(
            app.input_text(),
            "/clear",
            "a client-local command keeps it"
        );
        app.feed_input(b"\x15\x0bxyz");
        app.feed_input(b"\x1b");
        assert!(!app.palette_open());
        assert_eq!(
            app.input_text(),
            "/xyz",
            "Esc closes the palette and keeps the text"
        );
        assert_eq!(app.mode(), Mode::Input);
    }

    #[test]
    fn unbound_keys_do_nothing_and_bound_letters_insert_in_input_mode() {
        let mut app = app();
        // At the floor (16b cut AB.1): two frames below it would compare equal
        // for the wrong reason, and a letter there opens the box.
        let before = super::super::frame_text(&mut app, 120, 34);
        let r = app.feed_input(b"z");
        assert!(!r.redraw);
        assert_eq!(super::super::frame_text(&mut app, 120, 34), before);
        app.feed_input(b"\r");
        let r = app.feed_input(b"l");
        assert!(r.submit.is_empty());
        assert_eq!(app.input_text(), "l");
    }

    #[test]
    fn exits_are_keys_on_the_scene_screen_only() {
        let mut app = app();
        let r = app.feed_input(b"n");
        assert!(r.submit.is_empty(), "no room, no exit");
        app.apply_event(&room_with_exits());
        assert_eq!(app.exit_keys(), &[('n', "North".to_string())]);
        let r = app.feed_input(b"n");
        assert_eq!(r.submit, vec!["goto North".to_string()]);
        let r = app.feed_input(b"3");
        assert_eq!(
            app.active_screen(),
            ScreenId(3),
            "an exit aliased 3 never steals the digit"
        );
        assert!(r.submit.is_empty());
        let r = app.feed_input(b"n");
        assert!(r.submit.is_empty(), "inert on the mail screen");
        app.feed_input(b"1");
        let r = app.feed_input(b"n");
        assert_eq!(
            r.submit,
            vec!["goto North".to_string()],
            "back on the scene screen"
        );
        app.feed_input(b"\r");
        let r = app.feed_input(b"\x1bn");
        assert_eq!(
            r.submit,
            vec!["goto North".to_string()],
            "Alt+n walks from the box"
        );
        // A room without a one-letter exit binds nothing.
        app.apply_event(&OutputEvent::Room(RoomView {
            name: "Bar".into(),
            id: "#3".into(),
            desc: RichText::plain(""),
            contents: vec![],
            exits: vec![ExitRef {
                name: "tabac".into(),
                aliases: vec![],
            }],
            zone: None,
            ambient: Default::default(),
        }));
        assert!(app.exit_keys().is_empty());
        let r = app.feed_input(b"\x1bt");
        assert!(r.submit.is_empty());
    }

    #[test]
    fn mode_resets_on_resume_and_masked_prompts_open_the_box() {
        let mut app = app();
        app.feed_input(b"\rdraft");
        app.apply_event(&OutputEvent::Resumed { replayed: true });
        assert_eq!(app.mode(), Mode::Nav);
        assert_eq!(app.draft(), Some("draft"));
        app.apply_event(&OutputEvent::Prompt(PromptSpec {
            mode: InputMode::Masked,
            text: Some(RichText::plain("pw>")),
        }));
        assert_eq!(app.mode(), Mode::Input);
        app.feed_input(b"secret");
        assert_eq!(app.shown_input(), "******");
        assert_eq!(app.prompt(), "pw>");
        let r = app.feed_input(b"\r");
        assert_eq!(r.submit, vec!["secret".to_string()]);
    }

    #[test]
    fn sticky_mode_prefixes_and_explicit_prefixes_win() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [ { "name": "Public", "alias": "pub", "unread": 0 } ] }),
        });
        app.feed_input(&[0x10]);
        assert_eq!(app.sticky(), StickyMode::Say);
        app.feed_input(b"\r");
        let r = app.feed_input(b"hello\r:waves\rpub hi\r\"quoted\r");
        assert_eq!(
            r.submit,
            vec![
                "say hello".to_string(),
                ":waves".to_string(),
                "pub hi".to_string(),
                "\"quoted".to_string()
            ]
        );
        app.feed_input(&[0x10]);
        app.feed_input(&[0x10]);
        assert_eq!(app.sticky(), StickyMode::Emit);
        let r = app.feed_input(b"the rain\r");
        assert_eq!(r.submit, vec!["@emit the rain".to_string()]);
    }

    #[test]
    fn local_commands_and_detach() {
        let mut app = app();
        app.apply_event(&OutputEvent::Sys(RichText::plain("x")));
        app.feed_input(b"\r");
        let r = app.feed_input(b"/clear\r");
        assert!(r.submit.is_empty());
        // A view floor, not a data clear (I12): the entry stays in the ring
        // so the history cursor can stay where it is.
        assert!(rows_of(&app).is_empty());
        assert_eq!(app.scrollback_len(), 1);
        let r = app.feed_input(b"/notui\r");
        assert!(r.detach);
        let r = app.feed_input(&[0x1d]);
        assert!(r.detach);
        let r = app.feed_input(b"/bogus\r");
        assert!(r.submit.is_empty());
        assert_eq!(
            rows_of(&app).len(),
            1,
            "an unknown local command explains itself"
        );
    }

    #[test]
    fn help_overlay_toggles_and_legend_follows_the_mode() {
        let mut app = app();
        app.feed_input(b"?");
        assert!(app.help_open());
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("scene screen"));
        app.feed_input(b"\x1b");
        assert!(!app.help_open());
        let nav = super::super::frame_text(&mut app, 120, 34);
        assert!(nav.contains("Enter type"));
        assert!(nav.contains("\u{2039}nav\u{203a}"));
        app.feed_input(b"\r");
        let input = super::super::frame_text(&mut app, 120, 34);
        assert!(input.contains("Esc nav"));
        assert!(!input.contains("Enter type"));
        app.feed_input(b"\x1b?");
        assert!(app.help_open(), "Alt+? from the box");
    }

    #[test]
    fn history_and_cursor_edits_match_the_line_editor() {
        use crate::{EditorAction, LineEditor};
        let sequences: [&[u8]; 4] = [
            b"helo\x1b[D\x1b[Dl\x01>\x05<",
            b"say hello there\x17\x15kept",
            b"first\rsecond\r\x1b[A\x1b[A\x1b[B",
            b"abc\x1b[H\x1b[3~\x1bOD\x7f",
        ];
        for seq in sequences {
            let mut ed = LineEditor::new();
            let mut out = Vec::new();
            let mut ed_submits = Vec::new();
            for a in ed.feed(seq, &mut out) {
                if let EditorAction::Submit(s) = a {
                    ed_submits.push(s);
                }
            }
            let mut app = app();
            app.feed_input(b"\r");
            let r = app.feed_input(seq);
            assert_eq!(r.submit, ed_submits, "{seq:?}");
            assert_eq!(app.input_text(), ed.line(), "{seq:?}");
            assert_eq!(app.input_cursor(), ed.cursor(), "{seq:?}");
        }
    }

    #[test]
    fn gutter_lines_wrap_with_a_hanging_indent_and_never_bleed_left() {
        let mut app = app();
        app.apply_event(&OutputEvent::Narrative {
            kind: NarrativeKind::Say,
            actor: Some(ObjRef::new("#1", "Mireille")),
            text: RichText::plain(
                "the quick brown fox jumps over the lazy dog and keeps running well past the edge of any pane",
            ),
        });
        let rows = app.scrollback_rows(40);
        assert!(rows.len() >= 3);
        let texts: Vec<String> = rows
            .iter()
            .map(|l| l.spans.iter().map(|s| s.content.as_ref()).collect())
            .collect();
        assert!(texts[0].starts_with("  Mireille "), "{:?}", texts[0]);
        for t in &texts[1..] {
            assert!(t.starts_with(&" ".repeat(GUTTER_W + 1)), "{t:?}");
            assert!(t.chars().count() <= 40);
        }
        // A narrow pane drops the gutter rather than starving the body.
        let rows = app.scrollback_rows(15);
        let first: String = rows[0].spans.iter().map(|s| s.content.as_ref()).collect();
        assert!(first.starts_with("\"the"), "{first:?}");
    }

    #[test]
    fn vitals_strip_shows_and_prompt_shows_without_it() {
        let mut app = app();
        // I2-C40: the textual prompt is the fallback for a server with no
        // vitals feed at all, and nothing asserted it showed. It shows with
        // the strip and without it.
        app.apply_event(&OutputEvent::Prompt(PromptSpec {
            mode: InputMode::Normal,
            text: Some(RichText::plain("HP:20>")),
        }));
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("[ Health"));
        assert!(
            text.contains("HP:20>"),
            "no vitals, so the prompt is it:\n{text}"
        );
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("wod.vitals"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "subject": { "id": "#5", "name": "Nick" }, "revision": 1,
                "vitals": [
                    { "id": "wod.willpower", "label": "WP", "role": "pool",
                      "value": { "kind": "bounded", "current": 6, "min": 0, "max": 10 }, "state": "ok" },
                    { "id": "wod.health", "label": "Health", "role": "dominant",
                      "value": { "kind": "track", "boxes": [null, null, null], "level": null }, "state": "ok" },
                    { "id": "wod.wound", "label": "wound", "role": "readout",
                      "value": { "kind": "text", "text": "0" }, "state": "ok" }
                ]
            }),
        });
        let text = super::super::frame_text(&mut app, 120, 34);
        let strip = text
            .lines()
            .find(|l| l.contains("[ Health"))
            .expect("a strip");
        assert!(
            strip.find("[ Health").unwrap() < strip.find("[ WP").unwrap(),
            "dominant first"
        );
        assert!(strip.contains("[ wound 0 ]"));
        assert!(
            text.contains("HP:20>"),
            "the prompt keeps its place beside the strip:\n{text}"
        );
    }

    /// Look-back I2-C32: a masked prompt (a password, a chargen question)
    /// opens a FRESH box from either mode. It used to fire only from nav, so
    /// a half-typed game line already in the box rode into the password field
    /// and one Enter sent both. The line is kept as the draft and comes back
    /// when input mode next opens empty.
    #[test]
    fn a_masked_prompt_never_inherits_a_half_typed_game_line() {
        let mut app = app();
        app.feed_input(b"\rattack the guard");
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "attack the guard");
        app.apply_event(&OutputEvent::Prompt(PromptSpec {
            mode: InputMode::Masked,
            text: Some(RichText::plain("Password:")),
        }));
        assert_eq!(app.mode(), Mode::Input, "the box stays open for typing");
        assert_eq!(app.input_text(), "", "the password field starts empty");
        assert_eq!(app.draft(), Some("attack the guard"));
        let r = app.feed_input(b"secret\r");
        assert_eq!(r.submit, vec!["secret".to_string()], "the password alone");
        // Back in normal mode the line the player was writing is offered again.
        app.apply_event(&OutputEvent::Prompt(PromptSpec {
            mode: InputMode::Normal,
            text: None,
        }));
        app.feed_input(&[0x1b]);
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "attack the guard");
    }

    #[test]
    fn deltas_resync_once_and_unknown_feeds_never_paint() {
        let mut app = app();
        let q = app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("intel"),
            kind: PanelFrameKind::Delta,
            data: serde_json::json!({ "records": [] }),
        });
        assert_eq!(q.len(), 1);
        assert_eq!(q[0].0, "intel");
        let q = app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("intel"),
            kind: PanelFrameKind::Delta,
            data: serde_json::json!({ "records": [] }),
        });
        assert!(q.is_empty(), "exactly one resync");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("mystery.feed"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "secret": "never-shown-\u{7}text" }),
        });
        assert!(app.panels().get("mystery.feed").is_some());
        // 16b cut Q.4 made `0` a screen: every one of the ten, not nine.
        for screen in 0..=9u8 {
            app.feed_input(&[b'0' + screen]);
            let text = super::super::frame_text(&mut app, 120, 34);
            assert!(!text.contains("never-shown"), "screen {screen}");
        }
    }

    #[test]
    fn control_characters_in_panel_data_are_stripped() {
        let mut app = app();
        app.feed_input(b"3");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("mail"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "folder": "in\u{1b}[2Jbox", "entries": [
                { "index": 1, "status": "unread", "from": { "name": "Z\u{7}oe" }, "subject": "H\ni" },
            ]}),
        });
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains('\u{1b}') && !text.contains('\u{7}'));
        assert!(text.contains("Zoe"));
        // The ESC is gone; the printable remainder of its sequence is text.
        assert!(text.contains("in[2Jbox"), "{text}");
    }

    #[test]
    fn tab_badges_follow_mail_notices_and_channel_unread() {
        let mut app = app();
        app.apply_event(&OutputEvent::MailNotice {
            from: ObjRef::new("#9", "Zoe"),
            subject: "hi".into(),
            id: 4,
            unread: 3,
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [
                { "name": "Public", "alias": "pub", "unread": 2 },
                { "name": "Staff", "alias": "st", "unread": 5 },
            ] }),
        });
        // Doc 20 cut SM.9: with no manifest the chart and the quarry tabs both show — and since
        // 17g cut C3b the market's too — while the cockpit tab stays hidden (it appears with a
        // match's first frame), so the strip has TWELVE tabs: 1 to 9, c, q and m. With badges
        // that is past 120 columns, where it elides its inactive names by design
        // (`render::tab_strip`) — so the badges are read where the strip is whole: twelve named
        // tabs and these two badges fit 140. Thirteen named tabs (the cockpit's too) would need
        // 142 before any badge, so a change that shows the cockpit here moves these reads to 160.
        let text = super::super::frame_text(&mut app, 140, 34);
        let tabs = text.lines().next().unwrap();
        assert!(tabs.contains("3 mail 3"), "{tabs:?}");
        assert!(tabs.contains("4 chan 7"), "{tabs:?}");
        // At the owner's 120-column floor (the pre-commit round; the judge's tests/N1) the same
        // strip elides as `render::tab_strip` designs it: the active scene keeps its name, every
        // inactive tab keeps its hotkey, and each badge stands beside its hotkey — mail's 3 by
        // `3`, the channels' 7 by `4` — with no inactive name; the strip, exactly.
        let floor = super::super::frame_text(&mut app, 120, 34);
        let tabs = floor.lines().next().unwrap().trim_end();
        assert_eq!(
            tabs,
            format!(
                "rustmush  1 scene   2   3 3   4 7   5   6   7   8   9   c   q   m {}● 0 on 14:30",
                " ".repeat(42)
            ),
            "{tabs:?}"
        );
        assert!(tabs.contains(" 1 scene "), "{tabs:?}");
        assert!(tabs.contains(" 3 3 ") && tabs.contains(" 4 7 "), "{tabs:?}");
        for name in ["sheet", "mail", "chan", "chart", "quarry", "market"] {
            assert!(!tabs.contains(name), "{name} in {tabs:?}");
        }
    }

    /// The channel badge is client-side, as the web counts it: the server's
    /// `unread` seeds a channel the first time a keyframe lists it (its
    /// cursor advances on live delivery, so it is almost always 0 for a
    /// connected session); after that the live lines delivered while the
    /// channel screen is not in front count, a replayed one does not, and
    /// looking at the channel screen clears them.
    #[test]
    fn the_channel_badge_counts_live_lines_until_the_channel_screen_is_looked_at() {
        let line = |seq: u64| OutputEvent::Channel {
            channel: SmolStr::new_static("Public"),
            epoch: None,
            seq,
            actor: ObjRef::new("#9", "Zoe"),
            title: None,
            kind: NarrativeKind::Say,
            text: RichText::plain("hello"),
            ts: 0,
        };
        let tabs = |app: &mut TuiApp| {
            let text = super::super::frame_text(app, 140, 34);
            text.lines().next().unwrap().to_string()
        };
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [
                { "name": "Public", "alias": "pub", "unread": 1 },
            ] }),
        });
        app.apply_event(&line(10));
        app.apply_event(&line(11));
        app.apply_event(&line(11));
        let strip = tabs(&mut app);
        assert!(strip.contains("4 chan 3"), "{strip:?}");
        // A re-hydrating keyframe keeps the client-side count.
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [
                { "name": "Public", "alias": "pub", "unread": 0 },
            ] }),
        });
        assert_eq!(app.panels.unread_of("public"), 3);
        // In front of the reader the badge is gone, the row still says which
        // channel the lines landed on, and a line arriving now is read.
        app.feed_input(b"4");
        let strip = tabs(&mut app);
        assert!(!strip.contains("chan 3"), "{strip:?}");
        app.apply_event(&line(12));
        assert_eq!(app.panels.unread_of("Public"), 3);
        let text = super::super::frame_text(&mut app, 140, 34);
        assert!(text.contains("Public 3"), "{text}");
        // Leaving the screen marks it read.
        app.feed_input(b"1");
        assert_eq!(app.panels.total_unread(), 0);
        let strip = tabs(&mut app);
        assert!(strip.contains("4 chan "), "{strip:?}");
        assert!(!strip.contains("4 chan 3"), "{strip:?}");
        app.apply_event(&line(13));
        let strip = tabs(&mut app);
        assert!(strip.contains("4 chan 1"), "{strip:?}");
    }

    fn page_notice() -> OutputEvent {
        OutputEvent::Notice {
            id: 7,
            severity: NoticeSeverity::Urgent,
            category: SmolStr::new_static("page"),
            text: RichText::plain("Razor: meet me at the docks"),
            action: Some(NoticeAction {
                label: "Reply".into(),
                prefill: "page Razor=".into(),
            }),
            ts: 0,
        }
    }

    #[test]
    fn a_notice_lands_in_the_scrollback_with_its_category_and_action_hint() {
        let mut app = app();
        app.apply_event(&page_notice());
        let rows = app.scrollback_rows(70);
        let joined: String = rows
            .iter()
            .flat_map(|l| l.spans.iter())
            .map(|s| s.content.as_ref())
            .collect();
        assert!(joined.contains("[page]"), "{joined:?}");
        assert!(joined.contains("meet me at the docks"), "{joined:?}");
        assert!(joined.contains("(page Razor=)"), "{joined:?}");
    }

    #[test]
    fn unseen_notices_show_on_the_status_line_and_clear_when_the_tail_returns() {
        let mut app = app();
        app.apply_event(&page_notice());
        assert_eq!(app.notice_unseen, 1);
        // On a screen without the scrollback pane (sheet, digit 2) the count
        // stands, and the status line names it.
        app.feed_input(b"2");
        let away = super::super::frame_text(&mut app, 120, 34);
        assert!(away.contains("1 new"), "{away}");
        assert_eq!(app.notice_unseen, 1);
        // Back on the scene tail, drawing marks them seen.
        app.feed_input(b"1");
        let home = super::super::frame_text(&mut app, 120, 34);
        assert!(!home.contains("1 new"), "{home}");
        assert_eq!(app.notice_unseen, 0);
    }

    #[test]
    fn every_screen_paints_at_every_size_without_panic_and_degrades_in_order() {
        let mut app = app();
        app.apply_event(&room_with_exits());
        app.apply_event(&OutputEvent::Who(vec![WhoEntry {
            name: "Alice".into(),
            alias: None,
            idle_s: 1,
            conn_s: 1,
            location: None,
            here: true,
            doing: None,
        }]));
        // 16b cut Q.4 made `0` a screen: every one of the ten, not nine.
        for screen in 0..=9u8 {
            app.feed_input(&[b'0' + screen]);
            for (w, h) in [
                (1u16, 1u16),
                (2, 1),
                (80, 1),
                (1, 24),
                (10, 3),
                (80, 24),
                (119, 34),
                (120, 11),
                (120, 29),
                (120, 34),
                (160, 44),
            ] {
                let _ = super::super::frame_text(&mut app, w, h);
            }
        }
        app.feed_input(b"1");
        // At and above the floor the WHO rail is drawn (16b cut AB.1 deleted
        // the rule that dropped it below 100 columns: nothing is painted there).
        let wide = super::super::frame_text(&mut app, 160, 44);
        assert!(wide.contains(" WHO ") || wide.contains("WHO"));
        assert!(wide.contains("actions"));
        let budget = super::super::frame_text(&mut app, 120, 34);
        assert!(budget.contains("WHO"), "{budget}");
        // Below the floor: the sentence and the box, and no screen at all.
        for (w, h) in [(80u16, 24u16), (80, 8)] {
            let floor = super::super::frame_text(&mut app, w, h);
            assert!(
                floor.contains("TUI"),
                "{w}x{h}: the floor sentence:\n{floor}"
            );
            assert!(floor.contains("input"), "{w}x{h}: the box:\n{floor}");
            assert!(!floor.contains("WHO"), "{w}x{h}: no screen:\n{floor}");
        }
        // The chrome rule is still live at the floor's width: under 12 rows
        // the scrollback and the box, and no legend.
        let short = super::super::frame_text(&mut app, 120, 11);
        assert!(!short.contains("Enter type"), "no chrome below 12 rows");
        assert!(short.contains("input"), "{short}");
        assert!(!short.contains("needs at least"), "no floor for height");
    }

    /// I8: the unit screen's four declared placeholders say what they wait
    /// on rather than sitting on `(loading...)` forever, and they are the
    /// first panes to go when the terminal is too small for them all — a live
    /// pane never loses its place to one that has no producer yet.
    #[test]
    fn placeholders_render_their_declared_text_and_degrade_before_every_live_pane() {
        let mut app = app();
        app.feed_input(b"9");
        assert_eq!(app.active_screen(), ScreenId(9));

        // The body area of a 120x34 terminal (tabs, status, input, legend).
        let survivors = |app: &TuiApp, w: u16, h: u16| -> Vec<&'static str> {
            app.visible_panes(Rect::new(0, 0, w, h))
                .iter()
                .map(|p| p.id.0)
                .collect()
        };
        assert_eq!(
            survivors(&app, 120, 28),
            vec![
                "sections",
                "components",
                "plant",
                "grid",
                "contacts",
                "weapons",
                "comms"
            ],
            "all seven at 120x34"
        );
        // The rects below are narrower than the 120-column floor and are never
        // painted (16b cut AB.1): `visible_panes` is a pure function of a
        // rect, and these pin its drop MECHANISM — the declared order.
        assert_eq!(
            survivors(&app, 80, 18),
            vec!["sections", "components", "plant"],
            "an 80-wide rect: the placeholders and contacts go, the live panes stay"
        );
        // Narrowing further keeps dropping in the declared order.
        assert_eq!(survivors(&app, 60, 18), vec!["sections", "components"]);
        assert_eq!(
            survivors(&app, 30, 18),
            vec!["sections"],
            "narrower than the main pane's minimum: the first pane alone"
        );

        // The damage screen keeps all three panes in an 80-wide rect.
        app.feed_input(b"8");
        assert_eq!(
            survivors(&app, 80, 18),
            vec!["sections", "delta", "journal"]
        );
        assert_eq!(survivors(&app, 60, 18), vec!["sections"]);

        // The declared text paints, and no unit pane ever says "loading":
        // a placeholder shows its two-row declaration, the contacts pane on
        // a server whose manifest lacks the feed says so, and the unit panes
        // read the no-unit line.
        app.set_manifest(TuiManifest {
            panels: vec!["tactics.unit".into()],
            character: None,
            room: None,
        });
        app.feed_input(b"9");
        let text = super::super::frame_text(&mut app, 120, 34);
        // (S4 produced the grid pane: the `atlas.map` frame, which on a
        // server whose manifest lacks the feed reads its own no-map line.)
        assert_eq!(
            text.matches("projection (plan").count(),
            2,
            "one declaration per placeholder:\n{text}"
        );
        assert!(text.contains("grid"), "the grid pane stands:\n{text}");
        for row in ["awaiting a weapons-cycle", "awaiting a station comms"] {
            assert!(text.contains(row), "{row} missing:\n{text}");
        }
        for title in ["grid", "weapons", "comms", "contacts"] {
            assert!(text.contains(title), "{title} missing:\n{text}");
        }
        assert!(
            text.contains("(not published by this server)"),
            "a feed the manifest lacks is declared empty, never loading:\n{text}"
        );
        assert!(
            text.contains("No tactical unit"),
            "no keyframe held is the no-unit line, never a spinner:\n{text}"
        );
        assert!(!text.contains("(loading...)"), "{text}");
    }

    /// I8 (D-I8-1): the contacts pane's feed is asked for on entry only when
    /// the manifest carries it (a server without the propagation layer never
    /// prints an unknown-query line), `r` replays it, the damage screen never
    /// asks for it, and the table renders through the generic-view renderer
    /// with the row's `+contact` prefill ready on Enter.
    #[test]
    fn the_unit_screen_subscribes_the_contacts_feed_only_when_the_manifest_carries_it() {
        let names =
            |r: &InputResult| -> Vec<String> { r.queries.iter().map(|(n, _)| n.clone()).collect() };
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec!["tactics.unit".into()],
            character: None,
            room: None,
        });
        app.feed_input(b"1");
        assert_eq!(names(&app.feed_input(b"9")), vec!["tactics.unit"]);
        app.set_manifest(TuiManifest {
            panels: vec!["tactics.unit".into(), "tactics.contacts".into()],
            character: None,
            room: None,
        });
        app.feed_input(b"1");
        let r = app.feed_input(b"9");
        assert_eq!(names(&r), vec!["tactics.unit", "tactics.contacts"]);
        let refresh = app.feed_input(b"r");
        assert_eq!(refresh.queries, r.queries, "r replays both");
        assert_eq!(names(&app.feed_input(b"8")), vec!["tactics.unit"]);
        app.apply_event(&OutputEvent::Panel {
            feed: "tactics.contacts".into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": { "id": "tactics.contacts", "version": 1, "shape": "list",
                    "columns": [ { "key": "id", "label": "contact", "align": "left" },
                                 { "key": "state", "label": "state", "align": "left" } ],
                    "fields": [], "actionKey": "prefill" },
                "rows": [ { "id": "aabbccddeeff", "state": "held", "prefill": "+contact aabbccddeeff" } ],
                "truncated": false
            }),
        });
        app.feed_input(b"9");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("aabbccddeeff"), "{text}");
        assert!(!text.contains("(loading...)"), "{text}");
        // Tab to the contacts pane (the fifth), Enter prefills the row's line.
        for _ in 0..4 {
            app.feed_input(b"\t");
        }
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "+contact aabbccddeeff");
    }

    /// I8: both tactical screens hydrate the one feed they read, with the
    /// empty params that mean "the viewer's own subject"; `r` replays it.
    #[test]
    fn the_tactical_screens_ask_for_the_unit_feed_on_entry_and_on_refresh() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec!["tactics.unit".into()],
            character: None,
            room: None,
        });
        for digit in *b"89" {
            app.feed_input(b"1");
            let r = app.feed_input(&[digit]);
            assert_eq!(
                r.queries,
                vec![(
                    "tactics.unit".to_string(),
                    Value::Object(serde_json::Map::new())
                )]
            );
            let refresh = app.feed_input(b"r");
            assert_eq!(refresh.queries, r.queries, "r re-requests the keyframe");
        }
        // An EMPTY manifest is "the hello has not landed", not "the feed is
        // absent", so the screens still ask.
        let mut unheard = TuiApp::new(caps());
        unheard.feed_input(b"1");
        assert_eq!(unheard.feed_input(b"8").queries.len(), 1);
    }

    /// I8 (cross PARTIAL low): a screen's `on_enter` is gated on the manifest
    /// exactly as its pane feeds are. On a composition without the tactical
    /// module the query does not exist, and its `Unknown query` reply would
    /// land in a scrollback neither tactical screen shows.
    #[test]
    fn the_tactical_screens_ask_nothing_on_a_manifest_without_the_unit_feed() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec!["wod.vitals".into()],
            character: None,
            room: None,
        });
        for digit in *b"89" {
            app.feed_input(b"1");
            assert!(
                app.feed_input(&[digit]).queries.is_empty(),
                "screen {} asked for a feed the server does not publish",
                char::from(digit)
            );
            assert!(app.feed_input(b"r").queries.is_empty(), "nor does `r`");
        }
        // The screens are still there, and still honest.
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("No tactical unit"), "{text}");
        assert!(!text.contains("(loading...)"), "{text}");
    }

    /// Look-back LB-12: `tactics.unit` is the name one pack uses, and screens
    /// 8/9 promised to follow any `<pack>.unit` feed "without a client
    /// change". They now resolve it by SUFFIX from the manifest, as the web
    /// always did and as `.sheet`/`.vitals`/`.roll` already do here: the
    /// entry query, the pane lookup and the after-action journal all follow.
    #[test]
    fn a_differently_named_unit_feed_drives_the_tactical_screens() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec!["mek.unit".into()],
            character: None,
            room: None,
        });
        let names: Vec<String> = app
            .feed_input(b"9")
            .queries
            .into_iter()
            .map(|(n, _)| n)
            .collect();
        assert_eq!(names, vec!["mek.unit"], "the world's own feed is asked for");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("mek.unit"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "object": { "id": "#7", "name": "Atlas" },
                "revision": 3, "state": "active", "record": null,
                "sections": [ { "id": "center_torso", "condition": "ok", "state": "ok",
                                "facets": [], "slots": [] } ],
                "cells": [ { "addr": "unit/heat", "label": "heat",
                             "current": 20, "min": 0, "max": 30, "state": "ok" } ],
                "components": [], "capabilities": [],
                "counts": { "sections": 1, "cells": 1, "components": 0, "capabilities": 0 },
                "truncated": false
            }),
        });
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("Atlas"), "the unit paints:\n{text}");
        assert!(!text.contains("No tactical unit"), "{text}");
        // The delta rings in the journal the after-action panes read.
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("mek.unit"),
            kind: PanelFrameKind::Delta,
            data: serde_json::json!({
                "object": { "id": "#7", "name": "Atlas" },
                "from_revision": 3, "to_revision": 4, "now": 1_757_000_000, "cause": "gauss",
                "entries": [ { "kind": "cell", "addr": "unit/heat", "from": 20, "to": 28 } ]
            }),
        });
        app.feed_input(b"8");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(
            text.contains("unit/heat") && text.contains("gauss"),
            "the before/after and journal panes read the delta:\n{text}"
        );
    }

    /// I8 (hole 11): a server restarted behind the gateway re-sends its hello
    /// to a live TUI. The vitals feeds were always re-fetched; the active
    /// screen's own feeds are now too, so a tactical screen does not sit on
    /// the frame from before the restart until someone presses `r`.
    #[test]
    fn a_hello_rehydrates_the_active_screen() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec!["tactics.unit".into(), "tactics.contacts".into()],
            character: None,
            room: None,
        });
        app.feed_input(b"9");
        let names: Vec<String> = app
            .apply_event(&OutputEvent::Hello {
                proto: mush_proto::PROTO_VERSION,
                server: "rustmush 0.1".into(),
                features: vec![],
                panels: vec![
                    "wod.vitals".to_string(),
                    "tactics.unit".to_string(),
                    "tactics.contacts".to_string(),
                ],
                asset_pack: None,
            })
            .into_iter()
            .map(|(n, _)| n)
            .collect();
        for expected in ["wod.vitals", "tactics.unit", "tactics.contacts"] {
            assert!(names.contains(&expected.to_string()), "{names:?}");
        }
        // A hello whose manifest drops the feed asks for nothing tactical.
        let names: Vec<String> = app
            .apply_event(&OutputEvent::Hello {
                proto: mush_proto::PROTO_VERSION,
                server: "rustmush 0.1".into(),
                features: vec![],
                panels: vec!["wod.vitals".to_string()],
                asset_pack: None,
            })
            .into_iter()
            .map(|(n, _)| n)
            .collect();
        assert!(
            !names.iter().any(|n| n.starts_with("tactics.")),
            "{names:?}"
        );
    }

    #[test]
    fn scrollback_ring_is_capped_and_pgup_scrolls() {
        let mut app = app();
        for i in 0..(SCROLLBACK_CAP + 50) {
            app.apply_event(&OutputEvent::Sys(RichText::plain(format!("line {i}"))));
        }
        assert_eq!(app.scrollback_len(), SCROLLBACK_CAP);
        let r = app.feed_input(b"\x1b[5~");
        assert!(r.redraw);
        assert_eq!(app.scroll_off(), PAGE);
        app.feed_input(b"\x1b[6~");
        assert_eq!(app.scroll_off(), 0);
        app.feed_input(b"\x1b[A");
        assert_eq!(app.scroll_off(), 1);
        app.feed_input(b"G");
        assert_eq!(app.scroll_off(), 0);
    }

    #[test]
    fn scrolling_past_jump_sentinels_saturates_without_overflow() {
        let mut app = app();
        // 1. Scrollback `g` sets `scroll_off = usize::MAX / 2` (= isize::MAX);
        //    scrolling up immediately must saturate instead of overflowing.
        app.feed_input(b"g");
        assert_eq!(app.scroll_off(), usize::MAX / 2);
        app.feed_input(b"\x1b[A"); // Up
        assert_eq!(app.scroll_off(), usize::MAX / 2 + 1);
        app.feed_input(b"\x1b[5~"); // PgUp
        assert_eq!(app.scroll_off(), usize::MAX / 2 + 1 + PAGE);
        // Input-mode PgUp after `g` also stays monotonic and never wraps negative.
        app.feed_input(b"\r\x1b[5~\x1b\x1b[A");
        assert_eq!(app.scroll_off(), usize::MAX / 2 + 2 + 2 * PAGE);
        app.feed_input(b"\x1b[B"); // Down steps back by 1
        assert_eq!(app.scroll_off(), usize::MAX / 2 + 1 + 2 * PAGE);
        // `/history` also arms the top sentinel (Esc returns to Nav mode).
        app.feed_input(b"/history\r\x1b\x1b[A\x1b[5~");
        assert_eq!(app.scroll_off(), usize::MAX / 2 + 1 + PAGE);
        // `G` resets to 0; further Down/PgDn saturates at 0.
        app.feed_input(b"G\x1b[B\x1b[6~");
        assert_eq!(app.scroll_off(), 0);

        // 2. Non-selectable text pane (`who` after Tab): `G` sets
        //    `ui.scroll = usize::MAX / 2`; scrolling Down/PgDn must saturate.
        app.feed_input(b"\t");
        assert_eq!(app.focused_pane(), Some(PaneId("who")));
        app.feed_input(b"G");
        assert_eq!(app.pane_ui(PaneId("who")).scroll, usize::MAX / 2);
        app.feed_input(b"\x1b[B\x1b[6~");
        assert_eq!(app.pane_ui(PaneId("who")).scroll, usize::MAX / 2 + 1 + PAGE);
        app.feed_input(b"\x1b[A");
        assert_eq!(app.pane_ui(PaneId("who")).scroll, usize::MAX / 2 + PAGE);
        app.feed_input(b"g\x1b[A\x1b[5~");
        assert_eq!(app.pane_ui(PaneId("who")).scroll, 0);
    }

    #[test]
    fn entry_queries_cover_the_manifest_and_the_screen() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![
                "wod.vitals".into(),
                "wod.sheet".into(),
                "mail".into(),
                "comsys".into(),
                "scenes".into(),
            ],
            character: Some("Nick".into()),
            room: None,
        });
        let q: Vec<String> = app.entry_queries().into_iter().map(|(n, _)| n).collect();
        for expected in [
            "who",
            "commands.list",
            "comsys.state",
            "scenes",
            "wod.vitals",
            "legal.actions",
        ] {
            assert!(q.contains(&expected.to_string()), "{expected} in {q:?}");
        }
        assert!(!q.contains(&"wod.sheet".to_string()));
        let r = app.feed_input(b"2");
        assert!(
            r.queries.iter().any(|(n, _)| n == "wod.sheet"),
            "{:?}",
            r.queries
        );
        app.feed_input(b"4");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [ { "name": "Public", "alias": "pub", "unread": 0 } ] }),
        });
        let r = app.feed_input(b"b");
        assert_eq!(r.queries.len(), 1);
        assert_eq!(r.queries[0].0, "comsys.backlog");
        assert_eq!(r.queries[0].1["channel"], "Public");
    }

    /// Look-back LB-11: every entry and `on_enter` query that hydrates a
    /// module feed is gated on that FEED being in the manifest, not on the
    /// query's own name — `mail.list`, `intel.list` and `comsys.state` are
    /// named differently from `mail`, `intel` and `comsys`, so the old
    /// name-match gated nothing and screens 3/4/6 earned "Unknown query" on a
    /// server without the module.
    #[test]
    fn screen_and_entry_queries_are_gated_on_the_pane_feed() {
        let names =
            |r: &InputResult| -> Vec<String> { r.queries.iter().map(|(n, _)| n.clone()).collect() };
        let mut bare = app();
        bare.set_manifest(TuiManifest {
            panels: vec!["wod.vitals".into()],
            character: Some("Nick".into()),
            room: None,
        });
        let q: Vec<String> = bare.entry_queries().into_iter().map(|(n, _)| n).collect();
        for absent in ["comsys.state", "scenes"] {
            assert!(!q.contains(&absent.to_string()), "{absent} not in {q:?}");
        }
        assert!(q.contains(&"who".to_string()), "core queries still asked");
        for (digit, absent) in [
            (b'3', "mail.list"),
            (b'4', "comsys.state"),
            (b'6', "intel.list"),
        ] {
            let r = bare.feed_input(&[digit]);
            assert!(
                !names(&r).contains(&absent.to_string()),
                "{absent} not asked: {:?}",
                names(&r)
            );
        }
        // The same screens on a server that publishes the feeds.
        let mut full = app();
        full.set_manifest(TuiManifest {
            panels: vec![
                "mail".into(),
                "comsys".into(),
                "scenes".into(),
                "intel".into(),
            ],
            character: Some("Nick".into()),
            room: None,
        });
        let q: Vec<String> = full.entry_queries().into_iter().map(|(n, _)| n).collect();
        for expected in ["comsys.state", "scenes"] {
            assert!(q.contains(&expected.to_string()), "{expected} in {q:?}");
        }
        for (digit, expected) in [
            (b'3', "mail.list"),
            (b'4', "comsys.state"),
            (b'6', "intel.list"),
        ] {
            let r = full.feed_input(&[digit]);
            assert!(
                names(&r).contains(&expected.to_string()),
                "{expected} asked: {:?}",
                names(&r)
            );
        }
    }

    /// I7: the channel screen lists IC and OOC channels apart; `^N` walks
    /// the focused pane's channels and wraps, `^O` swaps panes, and the
    /// highlight is what `b` asks backlog for. With no IC channel the OOC
    /// pane answers even while the (empty) IC pane has focus.
    #[test]
    fn channel_screen_splits_ic_and_ooc_with_ctrl_n_and_ctrl_o() {
        let mut app = app();
        app.feed_input(b"4");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [
                { "name": "Public", "alias": "pub", "unread": 0 },
                { "name": "Staff", "alias": "st", "unread": 0 },
            ] }),
        });
        assert_eq!(app.focused_pane(), Some(PaneId("ic")));
        let r = app.feed_input(b"b");
        assert_eq!(r.queries[0].1["channel"], "Public", "the OOC pane answers");
        // ^N from the empty IC pane: nothing to walk, focus stays.
        app.feed_input(&[0x0e]);
        assert_eq!(app.focused_pane(), Some(PaneId("ic")));
        // ^O to the OOC pane; ^N walks and wraps.
        app.feed_input(&[0x0f]);
        assert_eq!(app.focused_pane(), Some(PaneId("ooc")));
        app.feed_input(&[0x0e]);
        assert_eq!(app.feed_input(b"b").queries[0].1["channel"], "Staff");
        app.feed_input(&[0x0e]);
        assert_eq!(
            app.feed_input(b"b").queries[0].1["channel"],
            "Public",
            "wraps"
        );
        // An IC channel lands in the IC pane and ^O reaches it.
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("comsys"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "channels": [
                { "name": "Public", "alias": "pub", "unread": 0 },
                { "name": "Radio", "alias": "rad", "unread": 2, "ic": true },
            ] }),
        });
        app.feed_input(&[0x0f]);
        assert_eq!(app.focused_pane(), Some(PaneId("ic")));
        assert_eq!(app.feed_input(b"b").queries[0].1["channel"], "Radio");
        // Ctrl+N and Ctrl+O are inert on a screen without channel panes.
        app.feed_input(b"1");
        let before = app.focused_pane();
        app.feed_input(&[0x0e, 0x0f]);
        assert_eq!(app.focused_pane(), before);
    }

    /// I7-C12: `Enter` on the channel screen prefills the channel the screen
    /// is already acting on. On a stock server every channel is OOC and focus
    /// opens on the empty IC pane, whose one row is not selectable — so the
    /// prefill has to fall back to the channel `b` would ask backlog for. With
    /// an IC channel present the focused pane answers for itself.
    #[test]
    fn channel_enter_prefills_the_fallback_channel() {
        let on_channel_screen = |channels: Value| {
            let mut a = app();
            a.feed_input(b"4");
            a.apply_event(&OutputEvent::Panel {
                feed: SmolStr::new_static("comsys"),
                kind: PanelFrameKind::Keyframe,
                data: serde_json::json!({ "channels": channels }),
            });
            a
        };
        let mut ooc_only = on_channel_screen(serde_json::json!([
            { "name": "Public", "alias": "pub", "unread": 0 },
        ]));
        assert_eq!(
            ooc_only.focused_pane(),
            Some(PaneId("ic")),
            "the empty IC pane"
        );
        ooc_only.feed_input(b"\r");
        assert_eq!(ooc_only.mode(), Mode::Input);
        assert_eq!(
            ooc_only.input_text(),
            "pub ",
            "the OOC pane's channel answers"
        );
        // With an IC channel the focused pane has its own selectable row.
        let mut with_ic = on_channel_screen(serde_json::json!([
            { "name": "Public", "alias": "pub", "unread": 0 },
            { "name": "Radio", "alias": "rad", "unread": 0, "ic": true },
        ]));
        with_ic.feed_input(b"\r");
        assert_eq!(with_ic.mode(), Mode::Input);
        assert_eq!(with_ic.input_text(), "rad ");
    }

    /// I10: the server-initiated request overlay — a confirm answers with
    /// `y`/`n`, a choice with a digit, a target/text opens the box so the next
    /// line is the answer, and a key that answers nothing leaves it up. The
    /// answers ride `InputResult.responds`.
    #[test]
    fn request_overlay_answers_across_kinds() {
        let mut app = app();
        let req = |id, kind, options: Vec<RequestOption>| OutputEvent::Request {
            epoch: "test".into(),
            id,
            kind,
            prompt: RichText::plain("?"),
            options,
            deadline_ms: None,
        };

        app.apply_event(&req(1, RequestKind::Confirm, vec![]));
        assert_eq!(
            app.feed_input(b"y").responds,
            vec![(1, "test".into(), RespondChoice::Confirm(true))]
        );

        app.apply_event(&req(2, RequestKind::Confirm, vec![]));
        assert_eq!(
            app.feed_input(b"n").responds,
            vec![(2, "test".into(), RespondChoice::Confirm(false))]
        );

        app.apply_event(&req(
            3,
            RequestKind::Choice,
            vec![
                RequestOption {
                    id: "razor".into(),
                    label: "Razor".into(),
                },
                RequestOption {
                    id: "mara".into(),
                    label: "Mara".into(),
                },
            ],
        ));
        assert_eq!(
            app.feed_input(b"2").responds,
            vec![(3, "test".into(), RespondChoice::Choose("mara".into()))]
        );

        // Target/Text: Enter opens the box, the next line is the answer.
        app.apply_event(&req(4, RequestKind::Text, vec![]));
        assert!(
            app.feed_input(b"\r").responds.is_empty(),
            "Enter opens the box"
        );
        assert_eq!(
            app.feed_input(b"Fenris\r").responds,
            vec![(4, "test".into(), RespondChoice::Text("Fenris".into()))]
        );

        // A key that answers nothing leaves the overlay up.
        app.apply_event(&req(5, RequestKind::Confirm, vec![]));
        assert!(app.feed_input(b"z").responds.is_empty());
        assert_eq!(
            app.feed_input(b"y").responds,
            vec![(5, "test".into(), RespondChoice::Confirm(true))]
        );
    }

    /// I6: `^R` opens the box with `+roll ` ready and Tab completes the
    /// sheet's categorised dotted traits inside the line (after a space or
    /// a `+`); an uncategorised or non-dotted field is never offered. The
    /// line goes out exactly as built.
    #[test]
    fn ctrl_r_prefills_a_roll_and_tab_completes_sheet_traits() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("wod.sheet"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "target": "#1",
                "schema": { "ruleset": "wod", "version": 1, "sections": [
                    { "id": "a", "label": "A", "layout": "list", "fields": [
                        { "id": "strength", "label": "Strength", "ty": { "kind": "dots", "min": 1, "max": 5 }, "category": "physical", "default": 1 },
                        { "id": "stamina", "label": "Stamina", "ty": { "kind": "dots", "min": 1, "max": 5 }, "category": "physical", "default": 1 },
                        { "id": "brawl", "label": "Brawl", "ty": { "kind": "dots", "min": 0, "max": 5 }, "category": "talents", "default": 0 },
                        { "id": "willpower", "label": "Willpower", "ty": { "kind": "number", "min": 1, "max": 10 }, "default": 1 },
                        { "id": "luck", "label": "Luck", "ty": { "kind": "dots", "min": 0, "max": 5 }, "default": 0 }
                    ] }
                ] },
                "approved": { "state": "approved", "approved": true },
                "data": { "strength": 3, "stamina": 2, "brawl": 2, "willpower": 5, "luck": 1 }
            }),
        });
        app.feed_input(&[0x12]);
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "+roll ");
        app.feed_input(b"st\t");
        assert_eq!(app.input_text(), "+roll stamina", "the first match, sorted");
        app.feed_input(&[0x15]);
        app.feed_input(b"+roll str\t");
        assert_eq!(app.input_text(), "+roll strength");
        app.feed_input(b"+br\t");
        assert_eq!(app.input_text(), "+roll strength+brawl");
        app.feed_input(b"+lu\t");
        assert_eq!(
            app.input_text(),
            "+roll strength+brawl+lu",
            "uncategorized: not a trait"
        );
        app.feed_input(&[0x15]);
        app.feed_input(b"+roll wil\t");
        assert_eq!(
            app.input_text(),
            "+roll wil",
            "a number field is not a trait"
        );
        app.feed_input(&[0x15]);
        app.feed_input(b"+roll strength+brawl vs 7");
        let r = app.feed_input(b"\r");
        assert_eq!(r.submit, vec!["+roll strength+brawl vs 7".to_string()]);
    }

    // ---- I12: the narrative-history backlog -------------------------------

    /// One `narrative.backlog` reply exactly as the gateway sends it
    /// (`bridge_common.rs`, `narrative_backlog_reply`): a `Reply` with the
    /// hard-coded id 0 wrapping a `narrative` Delta panel frame.
    fn backlog_reply(lines: Value, more: bool, evicted: bool) -> OutputEvent {
        OutputEvent::Reply {
            id: 0,
            event: Box::new(OutputEvent::Panel {
                feed: SmolStr::new_static("narrative"),
                kind: PanelFrameKind::Delta,
                data: serde_json::json!({ "backlog": {
                    "before_seq": Value::Null, "more": more,
                    "evicted": evicted, "lines": lines } }),
            }),
        }
    }

    /// One line of a page. `ts` is Unix MILLISECONDS, as `Envelope.ts` is.
    fn hline(seq: u64, name: &str, text: &str) -> Value {
        serde_json::json!({
            "seq": seq, "ts": 1_700_000_000_000i64, "kind": "say",
            "actor": { "id": "#5", "name": name },
            "text": RichText::plain(text),
        })
    }

    fn rows_of(app: &TuiApp) -> Vec<String> {
        app.scrollback_rows(70)
            .iter()
            .map(|l| l.spans.iter().map(|s| s.content.as_ref()).collect())
            .collect()
    }

    /// A clock ten seconds past the fixture's, for the aging latch.
    fn clock_ten_s_later() -> i64 {
        3600 * 14 + 60 * 30 + 10
    }

    #[test]
    fn priming_and_live_delivery_deduplicate_in_both_orders() {
        let live = OutputEvent::Narrative {
            kind: NarrativeKind::Say,
            actor: Some(ObjRef::new("#5", "Mireille")),
            text: RichText::plain("racing words"),
        };
        for live_first in [true, false] {
            let mut app = app();
            if live_first {
                app.apply_stamped_event(&live, Some(9));
            }
            app.apply_event(&backlog_reply(
                serde_json::json!([
                    hline(9, "Mireille", "racing words"),
                    hline(8, "Mireille", "older words")
                ]),
                true,
                false,
            ));
            if !live_first {
                app.apply_stamped_event(&live, Some(9));
            }
            assert_eq!(
                rows_of(&app)
                    .iter()
                    .filter(|s| s.contains("racing words"))
                    .count(),
                1
            );
            assert_eq!(app.backlog_cursor, Some(8));
        }
    }

    /// I12, the regression that matters most: a narrative-backlog page is
    /// NOT a panel frame. Before the interception it fell through to the
    /// `PanelStore`'s unknown-feed Delta catch-all, which asked the world to
    /// resync a feed no producer publishes — earning an "Unknown query" line
    /// and losing the page. It must reach neither the store nor the wire.
    #[test]
    fn a_narrative_backlog_reply_never_reaches_the_panel_store() {
        let mut app = app();
        let q = app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "Mireille", "the rain again")]),
            true,
            false,
        ));
        assert!(q.is_empty(), "no resync may be asked for: {q:?}");
        assert!(app.panels().get("narrative").is_none());
        assert_eq!(app.scrollback_len(), 1, "the page was painted, not dropped");
    }

    /// The wire carries a page newest-first; the scrollback must read
    /// oldest-first above whatever is already there, and never below it.
    #[test]
    fn a_backlog_page_prepends_oldest_first_above_the_live_tail() {
        let mut app = app();
        app.apply_event(&OutputEvent::Narrative {
            kind: NarrativeKind::Say,
            actor: Some(ObjRef::new("#1", "Nick")),
            text: RichText::plain("live one"),
        });
        app.apply_event(&backlog_reply(
            serde_json::json!([
                hline(9, "Mireille", "seq nine"),
                hline(8, "Mireille", "seq eight"),
                hline(7, "Mireille", "seq seven"),
            ]),
            true,
            false,
        ));
        let rows = rows_of(&app);
        assert_eq!(rows.len(), 4, "{rows:?}");
        for (row, want) in rows
            .iter()
            .zip(["seq seven", "seq eight", "seq nine", "live one"])
        {
            assert!(row.contains(want), "{rows:?}");
        }
    }

    /// The next page is asked for `before` the OLDEST seq of the last one,
    /// and the limit is always explicit (the gateway reads an absent or zero
    /// limit as one line).
    #[test]
    fn paging_uses_the_oldest_seq_as_the_next_cursor() {
        let mut app = app();
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "a"), hline(7, "M", "b")]),
            true,
            false,
        ));
        let r = app.feed_input(b"g");
        assert_eq!(r.queries.len(), 1, "{:?}", r.queries);
        assert_eq!(r.queries[0].0, "narrative.backlog");
        assert_eq!(
            r.queries[0].1,
            serde_json::json!({ "before_seq": 7, "limit": 100 })
        );
    }

    /// One page in flight at a time — and the latch AGES, because the
    /// gateway drops a throttled `narrative.backlog` in silence and a plain
    /// flag would wedge history for the rest of the connection.
    #[test]
    fn one_page_in_flight_and_the_latch_ages() {
        let mut app = app();
        assert_eq!(app.feed_input(b"g").queries.len(), 1);
        assert!(
            app.feed_input(b"g").queries.is_empty(),
            "a second ask while one is in flight"
        );
        app.set_clock(clock_ten_s_later);
        assert_eq!(
            app.feed_input(b"g").queries.len(),
            1,
            "past the latch it asks again"
        );
    }

    /// The cursor is the dedup (an SSH scrollback entry can carry no seq):
    /// a page that races a re-armed latch, or a second priming page, is
    /// dropped rather than painted twice.
    #[test]
    fn a_late_page_that_is_not_older_than_the_cursor_is_dropped() {
        let mut app = app();
        let page = || {
            backlog_reply(
                serde_json::json!([hline(9, "M", "a"), hline(7, "M", "b")]),
                true,
                false,
            )
        };
        app.apply_event(&page());
        let after_first = app.scrollback_len();
        assert_eq!(after_first, 2);
        app.apply_event(&page());
        assert_eq!(app.scrollback_len(), after_first, "the same page again");
        // …and a stale page does not end the backlog either: the next ask
        // still carries the cursor.
        let r = app.feed_input(b"g");
        assert_eq!(r.queries[0].1["before_seq"], 7, "{:?}", r.queries);
    }

    /// `more: false` ends the backlog: nothing more is asked for, and one
    /// dim line at the very top says why — worded from `evicted`.
    #[test]
    fn more_false_stops_asking_and_marks_the_floor() {
        let mut app = app();
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "the oldest line")]),
            false,
            true,
        ));
        let rows = rows_of(&app);
        assert!(rows[0].contains("rolled off"), "{rows:?}");
        assert!(rows[1].contains("the oldest line"), "{rows:?}");
        assert!(
            app.feed_input(b"g").queries.is_empty(),
            "an exhausted backlog asks nothing"
        );
        // The marker is emitted once, not on every later page.
        app.apply_event(&backlog_reply(serde_json::json!([]), false, true));
        assert_eq!(rows_of(&app).len(), 2);
    }

    /// With nothing evicted the floor is worded the other way: the scene
    /// simply has no more history, which is not the same as losing it.
    #[test]
    fn an_unevicted_floor_says_there_is_simply_no_more() {
        let mut app = app();
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "the first line ever")]),
            false,
            false,
        ));
        let rows = rows_of(&app);
        assert!(rows[0].contains("no older history"), "{rows:?}");
        assert!(!rows[0].contains("rolled off"), "{rows:?}");
    }

    /// A prepend must never evict the live tail — `push_entry` pops the
    /// FRONT at the cap, so running past it would delete live scene text.
    /// The page is cut instead, and a cut page ends the backlog (otherwise
    /// the same one is re-fetched on every scroll, forever).
    #[test]
    fn a_page_never_evicts_the_live_tail_and_a_truncated_page_ends_the_backlog() {
        let mut app = app();
        for i in 0..(SCROLLBACK_CAP - 2) {
            app.apply_event(&OutputEvent::Sys(RichText::plain(format!("live {i}"))));
        }
        assert_eq!(app.scrollback_len(), SCROLLBACK_CAP - 2);
        let lines: Vec<Value> = (0..10)
            .map(|i| hline(20 - i, "M", &format!("old {i}")))
            .collect();
        app.apply_event(&backlog_reply(Value::Array(lines), true, false));
        assert_eq!(app.scrollback_len(), SCROLLBACK_CAP);
        let rows = rows_of(&app);
        assert!(
            rows[rows.len() - 1].contains(&format!("live {}", SCROLLBACK_CAP - 3)),
            "the live tail survived: {:?}",
            rows[rows.len() - 1]
        );
        assert!(
            app.feed_input(b"g").queries.is_empty(),
            "a cut page ends the backlog"
        );
    }

    /// `scroll_off` counts up from the TAIL, so prepending preserves the
    /// reader's place for free — nothing in the apply path may touch it.
    #[test]
    fn prepending_does_not_move_the_reader() {
        let mut app = app();
        for i in 0..60 {
            app.apply_event(&OutputEvent::Sys(RichText::plain(format!("line {i}"))));
        }
        let _ = super::super::frame_text(&mut app, 120, 34);
        app.feed_input(b"\x1b[5~");
        let _ = super::super::frame_text(&mut app, 120, 34);
        let before = app.scroll_off();
        assert_eq!(before, PAGE, "the paint kept the reader where they were");
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "a"), hline(8, "M", "b")]),
            true,
            false,
        ));
        assert_eq!(app.scroll_off(), before);
    }

    /// Entering the TUI primes the first page. That moment — a fresh
    /// `TuiApp`, an EMPTY scrollback — is what makes the whole design
    /// dedup-free, and it is the player value besides.
    #[test]
    fn entry_queries_prime_the_first_narrative_page() {
        let mut app = app();
        let q = app.entry_queries();
        let asked: Vec<&Value> = q
            .iter()
            .filter(|(n, _)| n == "narrative.backlog")
            .map(|(_, a)| a)
            .collect();
        assert_eq!(asked.len(), 1, "{q:?}");
        assert_eq!(
            *asked[0],
            serde_json::json!({ "before_seq": Value::Null, "limit": 100 })
        );
        // FIRST, because `enter_tui` awaits these in order and every query
        // ahead of it widens the window in which a live line is painted both
        // by the pump and by the page (C3: narrowed here, not closed).
        assert_eq!(q[0].0, "narrative.backlog", "{q:?}");
        // The priming request arms the latch, so an immediate `g` does not
        // ask for the same page twice.
        assert!(app.feed_input(b"g").queries.is_empty());
    }

    #[test]
    fn cockpit_recovery_hydrates_current_state_and_keeps_history_on_demand() {
        let mut app = app();
        let queries = app.current_state_queries();
        assert!(queries.iter().any(|(name, _)| name == COCKPIT_FEED));
        assert!(!queries.iter().any(|(name, _)| name == "narrative.backlog"));
        assert!(app.backlog_pending.is_none());
        assert!(
            app.feed_input(b"g")
                .queries
                .iter()
                .any(|(name, _)| name == "narrative.backlog")
        );
    }

    /// `/clear` is a VIEW floor, not a data clear: the entries stay in the
    /// ring (so the history cursor can stay honest), the draw hides them, and
    /// live text lands below the floor and shows at once.
    #[test]
    fn clear_hides_the_view_without_dropping_the_ring() {
        let mut app = app();
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "recalled")]),
            true,
            false,
        ));
        app.apply_event(&OutputEvent::Sys(RichText::plain("live one")));
        let held = app.scrollback_len();
        assert_eq!(held, 2);
        app.feed_input(b"\r");
        app.feed_input(b"/clear\r");
        app.feed_input(b"\x1b"); // back to nav, where `g` is a key again
        assert!(rows_of(&app).is_empty(), "the view is empty");
        assert_eq!(app.scrollback_len(), held, "the ring is not");
        app.apply_event(&OutputEvent::Sys(RichText::plain("after the clear")));
        let rows = rows_of(&app);
        assert_eq!(rows.len(), 1, "{rows:?}");
        assert!(rows[0].contains("after the clear"), "{rows:?}");
    }

    /// The C2 regression. `/clear` used to re-arm the cursor, so the next
    /// history gesture asked for the NEWEST page — which came back holding
    /// every line that had arrived live since the clear, and painted each of
    /// them a second time (an SSH entry carries no seq to dedup against).
    /// A cleared view now asks for nothing at all, and a page that was
    /// already in flight when the clear happened cannot uncover it either.
    #[test]
    fn a_clear_never_re_fetches_the_lines_that_arrived_after_it() {
        let mut app = app();
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "primed")]),
            true,
            false,
        ));
        app.feed_input(b"\r");
        app.feed_input(b"/clear\r");
        app.feed_input(b"\x1b");
        for i in 0..3 {
            app.apply_event(&OutputEvent::Sys(RichText::plain(format!("live {i}"))));
        }
        assert!(
            app.feed_input(b"g").queries.is_empty(),
            "a cleared view asks for nothing"
        );
        // The page the old re-arm would have fetched, delivered anyway (a
        // page in flight at clear time): the kept cursor drops every line.
        app.apply_event(&backlog_reply(
            serde_json::json!([
                hline(12, "M", "live 2"),
                hline(11, "M", "live 1"),
                hline(10, "M", "live 0"),
            ]),
            true,
            false,
        ));
        // …and so is a page of genuinely OLDER lines: prepending one over a
        // floor counted from the front would push cleared lines back up.
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(8, "M", "older still")]),
            true,
            false,
        ));
        let rows = rows_of(&app);
        assert_eq!(rows.len(), 3, "each live line exactly once: {rows:?}");
        for (row, want) in rows.iter().zip(["live 0", "live 1", "live 2"]) {
            assert!(row.contains(want), "{rows:?}");
        }
        assert!(
            !rows.iter().any(|r| r.contains("primed")),
            "the cleared line stays cleared: {rows:?}"
        );
    }

    /// A page cut before its FIRST line paints nothing at all, and a gesture
    /// that silently does nothing reads as a broken key: say why, as a client
    /// line, and name the remedy that still works (`/clear` hides the ring
    /// now, it does not empty it).
    #[test]
    fn a_full_scrollback_says_so_instead_of_swallowing_the_gesture() {
        let mut app = app();
        for i in 0..SCROLLBACK_CAP {
            app.apply_event(&OutputEvent::Sys(RichText::plain(format!("live {i}"))));
        }
        assert_eq!(app.scrollback_len(), SCROLLBACK_CAP);
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "never fits")]),
            true,
            false,
        ));
        let rows = rows_of(&app);
        assert!(
            rows.iter().any(|r| r.contains("The scrollback is full")),
            "{:?}",
            &rows[rows.len().saturating_sub(3)..]
        );
        assert!(
            !rows.iter().any(|r| r.contains("never fits")),
            "nothing was prepended"
        );
        assert!(
            app.feed_input(b"g").queries.is_empty(),
            "and it stays quiet afterwards"
        );
    }

    /// `/history` is the discoverable form of the same gesture — and the page
    /// it loads lands where the player can see it.
    #[test]
    fn the_history_local_command_asks_for_a_page() {
        let mut app = app();
        // Enough live text that the top of the buffer is off screen.
        for i in 0..60 {
            app.apply_event(&OutputEvent::Sys(RichText::plain(format!("live {i}"))));
        }
        app.feed_input(b"\r");
        let r = app.feed_input(b"/history\r");
        assert!(r.submit.is_empty(), "it never reaches the world");
        assert_eq!(r.queries.len(), 1);
        assert_eq!(r.queries[0].0, "narrative.backlog");
        assert!(
            LOCAL_COMMANDS.iter().any(|(c, _)| *c == "/history"),
            "the palette lists it"
        );
        // `submit_line` pins the view to the tail before the local command
        // runs; without the jump the page prepends off-screen and nothing
        // visible happens.
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "the recalled line")]),
            true,
            false,
        ));
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(frame.contains("the recalled line"), "{frame}");
        // …and the `?` crib names the gesture, whole and unclipped.
        app.feed_input(b"\x1b?");
        let help = super::super::frame_text(&mut app, 120, 34);
        assert!(help.contains("loads older scene history"), "{help}");
        assert!(help.contains("/clear hides what is on screen"), "{help}");
    }

    /// A page we cannot read stops the backlog rather than panicking or
    /// looping on a cursor that never advanced.
    #[test]
    fn a_malformed_page_stops_the_backlog_without_panicking() {
        let mut app = app();
        let q = app.apply_event(&OutputEvent::Reply {
            id: 0,
            event: Box::new(OutputEvent::Panel {
                feed: SmolStr::new_static("narrative"),
                kind: PanelFrameKind::Delta,
                data: serde_json::json!({ "backlog": { "lines": [ { "seq": "x" } ] } }),
            }),
        });
        assert!(q.is_empty());
        assert_eq!(app.scrollback_len(), 0);
        assert!(app.feed_input(b"g").queries.is_empty());
    }

    /// A world restarted behind the gateway re-sends its hello. Clearing the
    /// LATCH there is belt and braces that costs nothing — the page is
    /// answered by the gateway from the session ring, so it arrives whatever
    /// the world does, and the cursor filter drops it as a duplicate. The
    /// CURSOR must not re-arm: the session and its ring outlive the world,
    /// seqs do not restart, and re-arming would re-fetch and duplicate the
    /// newest page. (This is why the web's `beginSegment` is not ported.)
    #[test]
    fn hello_keeps_the_cursor_but_clears_the_latch() {
        let mut app = app();
        app.apply_event(&backlog_reply(
            serde_json::json!([hline(9, "M", "a"), hline(7, "M", "b")]),
            true,
            false,
        ));
        let first = app.feed_input(b"g");
        assert_eq!(first.queries[0].1["before_seq"], 7);
        assert!(app.feed_input(b"g").queries.is_empty(), "latched");
        app.apply_event(&OutputEvent::Hello {
            proto: 1,
            server: "rustmush".into(),
            features: vec![],
            panels: vec![],
            asset_pack: None,
        });
        let after = app.feed_input(b"g");
        assert_eq!(after.queries.len(), 1, "the latch cleared");
        assert_eq!(
            after.queries[0].1["before_seq"], 7,
            "the cursor did NOT re-arm"
        );
    }

    /// I10 parity: asks QUEUE oldest-first. The engine's `respond` resolves
    /// the lowest open id and the web store answers `pending[0]`; a TUI that
    /// replaced the showing ask with the newest measured the player's answer
    /// against one they could not see, and lost the older one silently.
    #[test]
    fn request_overlay_queues_and_answers_oldest_first() {
        let mut app = app();
        let choice = OutputEvent::Request {
            epoch: "test".into(),
            id: 7,
            kind: RequestKind::Choice,
            prompt: RichText::plain("which door?"),
            options: vec![
                RequestOption {
                    id: "left".into(),
                    label: "Left".into(),
                },
                RequestOption {
                    id: "right".into(),
                    label: "Right".into(),
                },
            ],
            deadline_ms: None,
        };
        let confirm = OutputEvent::Request {
            epoch: "test".into(),
            id: 9,
            kind: RequestKind::Confirm,
            prompt: RichText::plain("end the scene?"),
            options: vec![],
            deadline_ms: None,
        };
        app.apply_event(&choice);
        app.apply_event(&confirm);
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(
            frame.contains("which door?"),
            "the OLDER ask shows: {frame}"
        );
        assert!(!frame.contains("end the scene?"));
        assert!(frame.contains("the game asks (1 of 2)"), "{frame}");

        assert_eq!(
            app.feed_input(b"1").responds,
            vec![(7, "test".into(), RespondChoice::Choose("left".into()))]
        );
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(frame.contains("end the scene?"), "the next ask: {frame}");
        assert!(frame.contains("the game asks"), "{frame}");
        assert!(!frame.contains("1 of"), "one left: {frame}");
        assert_eq!(
            app.feed_input(b"y").responds,
            vec![(9, "test".into(), RespondChoice::Confirm(true))]
        );
        assert!(!super::super::frame_text(&mut app, 120, 34).contains("end the scene?"));

        // Esc on the front one cancels it and reveals the next.
        app.apply_event(&choice);
        app.apply_event(&confirm);
        assert_eq!(
            app.feed_input(b"\x1b").responds,
            vec![(7, "test".into(), RespondChoice::Cancel)]
        );
        assert!(super::super::frame_text(&mut app, 120, 34).contains("end the scene?"));

        // A repeat of an open id replaces it in place — it does not queue
        // twice and does not jump the line.
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 9,
            kind: RequestKind::Confirm,
            prompt: RichText::plain("end the scene now?"),
            options: vec![],
            deadline_ms: None,
        });
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(frame.contains("end the scene now?"), "{frame}");
        assert!(!frame.contains("1 of"), "still one ask: {frame}");

        // The position rule, where it is observable: a re-send of the FRONT
        // id while another waits behind it keeps the front slot. (The web
        // store demoted it to the back and showed the other one; in-place is
        // the rule that behaves on a remint collision, and the web is moving
        // to match — D-I-29.)
        app.apply_event(&choice);
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(
            frame.contains("end the scene now?"),
            "still the front: {frame}"
        );
        assert!(frame.contains("the game asks (1 of 2)"), "{frame}");
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 9,
            kind: RequestKind::Confirm,
            prompt: RichText::plain("end it here?"),
            options: vec![],
            deadline_ms: None,
        });
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(
            frame.contains("end it here?"),
            "the front was replaced in place: {frame}"
        );
        assert!(
            !frame.contains("which door?"),
            "it did not go to the back: {frame}"
        );
        assert!(
            frame.contains("the game asks (1 of 2)"),
            "still two: {frame}"
        );
    }

    /// One `Confirm` ask, with a deadline.
    fn timed_ask(id: u64, prompt: &str, deadline_ms: Option<u64>) -> OutputEvent {
        OutputEvent::Request {
            epoch: "test".into(),
            id,
            kind: RequestKind::Confirm,
            prompt: RichText::plain(prompt),
            options: vec![],
            deadline_ms,
        }
    }

    /// C5: the engine expires a request and emits NOTHING to the subject, so
    /// the deadline is all a client has. A dead front ask must not be drawn,
    /// must not eat the key that finds it, and must not hide the live ask
    /// queued behind it. (HEAD's single slot self-healed — the newest ask
    /// replaced the zombie; a queue makes every zombie a blocker.)
    #[test]
    fn an_expired_front_ask_is_evicted_before_it_can_eat_a_key() {
        let mut app = app();
        // The fixture clock is 52 200 s; `clock_ten_s_later` is 52 210 s.
        app.apply_event(&timed_ask(1, "the stale ask", Some(52_205_000)));
        app.apply_event(&timed_ask(2, "the live ask", Some(52_260_000)));
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(frame.contains("the stale ask"), "{frame}");
        assert!(frame.contains("the game asks (1 of 2)"), "{frame}");

        app.set_clock(clock_ten_s_later);
        let r = app.feed_input(b"y");
        assert!(
            r.responds.is_empty(),
            "no answer rides for an ask the engine already dropped: {:?}",
            r.responds
        );
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(
            frame.contains("the live ask"),
            "the next one shows: {frame}"
        );
        assert!(!frame.contains("the stale ask"), "{frame}");
        assert!(!frame.contains("1 of"), "one left: {frame}");
        assert_eq!(
            app.feed_input(b"y").responds,
            vec![(2, "test".into(), RespondChoice::Confirm(true))],
            "and it answers normally"
        );
    }

    /// The draw path evicts too, so a dead ask cannot be painted by a repaint
    /// the player never caused.
    #[test]
    fn an_expired_ask_is_never_painted() {
        let mut app = app();
        app.apply_event(&timed_ask(1, "the stale ask", Some(52_205_000)));
        app.set_clock(clock_ten_s_later);
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(!frame.contains("the game asks"), "{frame}");
        assert!(app.requests.is_empty(), "and it left the queue");
    }

    /// Over SSH the `Hello` IS the world-restart seam (`Resumed` reaches no
    /// Ansi sink). The request registry is RAM-only and ids remint from 1, so
    /// every open ask died with the world: the queue goes, and a box that was
    /// capturing an answer to one of them hands its text back as a draft
    /// rather than sending it to the new world as a command.
    #[test]
    fn a_hello_drops_every_open_ask() {
        let mut app = app();
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 1,
            kind: RequestKind::Text,
            prompt: RichText::plain("name them"),
            options: vec![],
            deadline_ms: None,
        });
        app.apply_event(&timed_ask(2, "sure?", None));
        assert!(app.feed_input(b"\r").responds.is_empty(), "the box opens");
        app.feed_input(b"Fenr");
        app.apply_event(&OutputEvent::Hello {
            proto: 1,
            server: "rustmush".into(),
            features: vec![],
            panels: vec![],
            asset_pack: None,
        });
        assert!(app.requests.is_empty(), "the queue is empty");
        assert!(app.answering.is_none(), "and nothing is being answered");
        assert_eq!(app.mode(), Mode::Nav);
        assert_eq!(app.draft(), Some("Fenr"), "the typing is kept as a draft");
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(!frame.contains("the game asks"), "{frame}");
        assert!(
            app.feed_input(b"y").responds.is_empty(),
            "no answer can ride for a dead ask"
        );
    }

    /// C6: Esc out of the box that is capturing a free-text answer cancels
    /// that ask — the overlay's own printed contract. A dangling `answering`
    /// wedges BOTH gates (key routing and the overlay), so the next ask would
    /// be invisible and unkeyed until the player happened to submit a line —
    /// which would then be eaten as an answer to an ask no longer on screen.
    #[test]
    fn esc_out_of_the_answer_box_cancels_the_ask_and_frees_the_queue() {
        let mut app = app();
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 1,
            kind: RequestKind::Text,
            prompt: RichText::plain("name them"),
            options: vec![],
            deadline_ms: None,
        });
        app.apply_event(&timed_ask(2, "sure?", None));
        assert!(app.feed_input(b"\r").responds.is_empty(), "the box opens");
        assert_eq!(
            app.feed_input(b"\x1b").responds,
            vec![(1, "test".into(), RespondChoice::Cancel)]
        );
        assert!(app.answering.is_none());
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(frame.contains("sure?"), "ask 2 shows at once: {frame}");
        assert_eq!(
            app.feed_input(b"y").responds,
            vec![(2, "test".into(), RespondChoice::Confirm(true))]
        );
    }

    /// The same for the other exit: an empty line in the box IS the cancel
    /// `submit_line` documents, and it never reaches `submit_line`.
    #[test]
    fn an_empty_line_in_the_answer_box_cancels_the_ask() {
        let mut app = app();
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 1,
            kind: RequestKind::Text,
            prompt: RichText::plain("name them"),
            options: vec![],
            deadline_ms: None,
        });
        assert!(app.feed_input(b"\r").responds.is_empty(), "the box opens");
        assert_eq!(
            app.feed_input(b"\r").responds,
            vec![(1, "test".into(), RespondChoice::Cancel)]
        );
        assert!(app.answering.is_none());
        assert_eq!(app.mode(), Mode::Nav);
    }

    /// Past the engine's own per-subject cap the newest ask is dropped, and
    /// the ones already open still answer oldest-first.
    #[test]
    fn the_request_queue_is_capped_at_the_engine_s_own_limit() {
        let mut app = app();
        for id in 0..(MAX_OPEN_REQUESTS_PER_SUBJECT as u64 + 5) {
            app.apply_event(&OutputEvent::Request {
                epoch: "test".into(),
                id,
                kind: RequestKind::Confirm,
                prompt: RichText::plain(format!("ask {id}")),
                options: vec![],
                deadline_ms: None,
            });
        }
        assert_eq!(app.requests.len(), MAX_OPEN_REQUESTS_PER_SUBJECT);
        assert_eq!(
            app.feed_input(b"y").responds,
            vec![(0, "test".into(), RespondChoice::Confirm(true))],
            "the oldest is still the one answered"
        );
    }

    /// A free-text ask hands the keyboard to the box: the ask behind it must
    /// not steal the keys, and must be showing again once the line is sent.
    #[test]
    fn a_text_ask_keeps_the_box_while_the_next_ask_waits() {
        let mut app = app();
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 1,
            kind: RequestKind::Text,
            prompt: RichText::plain("name them"),
            options: vec![],
            deadline_ms: None,
        });
        app.apply_event(&OutputEvent::Request {
            epoch: "test".into(),
            id: 2,
            kind: RequestKind::Confirm,
            prompt: RichText::plain("sure?"),
            options: vec![],
            deadline_ms: None,
        });
        assert!(
            app.feed_input(b"\r").responds.is_empty(),
            "Enter opens the box"
        );
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(!frame.contains("sure?"), "the next ask waits: {frame}");
        assert_eq!(
            app.feed_input(b"Fenris\r").responds,
            vec![(1, "test".into(), RespondChoice::Text("Fenris".into()))]
        );
        assert!(super::super::frame_text(&mut app, 120, 34).contains("sure?"));
    }

    // -----------------------------------------------------------------------
    // The cockpit screen (16b cut Q.4; doc 16 §5)
    // -----------------------------------------------------------------------

    /// The canonical scene 16b cut Q.3 committed, which all three renderers
    /// read. Rust `include_str!`s it exactly as `screen.rs` does the run
    /// allowlist; vitest reads it natively.
    const COCKPIT_FIXTURE: &str =
        include_str!("../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json");
    const ARENA_MAP_FIXTURE: &str =
        include_str!("../../../../web/src/lib/fixtures/cockpit/arena_map.json");

    fn arena_json(text: &str) -> Value {
        serde_json::from_str(text).expect("a committed fixture is JSON")
    }

    fn arena_keyframe(feed: &'static str, data: Value) -> OutputEvent {
        OutputEvent::Panel {
            feed: SmolStr::new_static(feed),
            kind: PanelFrameKind::Keyframe,
            data,
        }
    }

    /// The cleared cockpit 16b cut Q.3 sends when the seat goes: two keys.
    fn cockpit_cleared() -> OutputEvent {
        arena_keyframe(
            COCKPIT_FEED,
            serde_json::json!({
                "schema": { "id": COCKPIT_FEED, "version": 1, "retain": "latest" },
                "seated": false
            }),
        )
    }

    /// A server that publishes both arena feeds.
    fn arena_manifest() -> TuiManifest {
        TuiManifest {
            panels: vec![COCKPIT_FEED.to_string(), ARENA_MAP_FEED.to_string()],
            character: None,
            room: None,
        }
    }

    /// An app on such a server, at the shared fixed clock.
    fn arena_app() -> TuiApp {
        let mut app = app();
        app.set_manifest(arena_manifest());
        app
    }

    /// The clock the self-heal test drives. It is an atomic because
    /// [`TuiApp::set_clock`] takes a plain `fn` pointer, and exactly ONE test
    /// touches it, so the shared cell cannot race another.
    static HEAL_CLOCK: AtomicI64 = AtomicI64::new(0);

    fn heal_clock() -> i64 {
        HEAL_CLOCK.load(Ordering::Relaxed)
    }

    /// 16b cut Q.4: `@tui` against a world with an arena but no seat of your
    /// own opens on the SCENE and shows no cockpit tab at all — the tab is a
    /// held `arena.cockpit` frame, and the arena pushes that to seated pilots
    /// and to nobody else. With a frame, `0` and `Alt+0` reach it.
    #[test]
    fn zero_reaches_the_cockpit_only_for_a_viewer_the_arena_sends_frames_to() {
        // A bystander on an arena server: the feed is published, no frame has
        // ever arrived, so there is no tenth tab and the digit is inert.
        let mut bystander = arena_app();
        // The arena pushes a frame only when one CHANGES, so entering the TUI
        // asks for one; a viewer with no seat is answered `seated: false`.
        assert!(
            bystander
                .entry_queries()
                .iter()
                .any(|(n, _)| n == COCKPIT_FEED),
            "the cockpit feed is hydrated on entry"
        );
        bystander.feed_input(b"0");
        assert_eq!(
            bystander.active_screen(),
            ScreenId(1),
            "no frame, no screen: @tui opens on the scene"
        );
        let text = super::super::frame_text(&mut bystander, 120, 34);
        assert!(!text.contains("cockpit"), "no tenth tab:\n{text}");

        let mut seated = arena_app();
        seated.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        seated.feed_input(b"1");
        assert_eq!(seated.active_screen(), ScreenId(1));
        seated.feed_input(b"0");
        assert_eq!(seated.active_screen(), COCKPIT_SCREEN);
        seated.feed_input(b"1");
        // Alt+0 is the same hotkey from the input box.
        seated.feed_input(b"\x1b0");
        assert_eq!(seated.active_screen(), COCKPIT_SCREEN);
        let text = super::super::frame_text(&mut seated, 120, 34);
        assert!(text.contains("0 cockpit"), "the tenth tab:\n{text}");

        // A world with no arena: the frame could never arrive either.
        let mut bare = app();
        bare.set_manifest(TuiManifest {
            panels: vec!["mail".into()],
            character: None,
            room: None,
        });
        bare.feed_input(b"0");
        assert_eq!(
            bare.active_screen(),
            ScreenId(1),
            "a digit with no screen is inert"
        );
        let text = super::super::frame_text(&mut bare, 120, 34);
        assert!(!text.contains("cockpit"), "no tenth tab:\n{text}");

        // A hello that takes the feed away while the player is standing on the
        // screen puts them back on the scene rather than on a tab that is gone.
        let mut left = arena_app();
        left.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(left.active_screen(), COCKPIT_SCREEN);
        left.apply_event(&OutputEvent::Hello {
            proto: 1,
            server: "rustmush test".into(),
            features: vec![],
            panels: vec!["mail".into()],
            asset_pack: None,
        });
        assert_eq!(left.active_screen(), ScreenId(1));
    }

    /// 16b cut Q.4: the FIRST cockpit frame of a match opens the screen, and
    /// only the first — a pilot who walks back to the scene stays there.
    #[test]
    fn the_first_frame_of_a_match_opens_the_cockpit_and_the_next_one_does_not() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        app.feed_input(b"1");
        assert_eq!(app.active_screen(), ScreenId(1));
        for _ in 0..3 {
            app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        }
        assert_eq!(
            app.active_screen(),
            ScreenId(1),
            "the pilot left the screen; the next pulse must not drag them back"
        );
        // A NEW match opens it again, once.
        let mut next = arena_json(COCKPIT_FIXTURE);
        next["match"] = serde_json::json!(8);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, next.clone()));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        app.feed_input(b"1");
        app.apply_event(&arena_keyframe(COCKPIT_FEED, next.clone()));
        assert_eq!(app.active_screen(), ScreenId(1));

        // A cleared frame never opens anything — asked of the pilot who WAS
        // seated and walked back to the scene, because that is the only app
        // the cockpit screen is available on at all: on one that has never
        // been sent a frame the screen is gated away and the guard could not
        // fail if it tried.
        app.apply_event(&cockpit_cleared());
        assert_eq!(
            app.active_screen(),
            ScreenId(1),
            "the seat went; nothing drags the player onto the empty cockpit"
        );
        // 16b cut B.3 (`B-63`, 16c Q21): the tab goes with the seat. (It used
        // to stand for the rest of the session.)
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(
            !text.contains("0 cockpit"),
            "the tab went with the seat:\n{text}"
        );
        // And a seat taken again IS a new seating: the screen opens for it.
        app.apply_event(&arena_keyframe(COCKPIT_FEED, next));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
    }

    /// 16b cut Q.4: `arena.map` is PULLED. Holding a cockpit frame of match M
    /// and no map of M is the condition that asks, at most once every
    /// [`MAP_HEAL_LATCH_S`]; the ask stops once the map is held, and a new
    /// match drops the old ground and asks again at once.
    #[test]
    fn the_map_is_pulled_once_every_two_seconds_until_it_arrives() {
        let asks = |queries: &[(String, Value)]| -> usize {
            queries.iter().filter(|(n, _)| n == ARENA_MAP_FEED).count()
        };
        HEAL_CLOCK.store(100, Ordering::Relaxed);
        let mut app = TuiApp::new(caps());
        app.set_clock(heal_clock);
        app.set_manifest(arena_manifest());
        let frame = arena_json(COCKPIT_FIXTURE);

        // The first frame also opens the screen, whose `on_enter` asks for the
        // terrain too — and ONE terrain is enough: the self-heal takes that ask
        // as its own rather than pulling the whole surface twice.
        let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
        assert_eq!(asks(&q), 1, "the first such frame asks exactly once: {q:?}");
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
        assert_eq!(asks(&q), 0, "the same second does not ask again");
        HEAL_CLOCK.store(100 + MAP_HEAL_LATCH_S - 1, Ordering::Relaxed);
        let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
        assert_eq!(asks(&q), 0, "inside the latch");
        HEAL_CLOCK.store(100 + MAP_HEAL_LATCH_S, Ordering::Relaxed);
        let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
        assert_eq!(asks(&q), 1, "the answer never came: ask again");

        // **An answer that comes back WRONG does not buy a fresh ask.** The
        // bridge answers `arena.map` with `map_unseated()` whenever it cannot
        // reach the ground, and that payload carries no `match`: it is dropped
        // on sight, but the latch is the thing standing between a bridge that
        // is already struggling and one ask per pulse, so it is not re-armed.
        let unseated = serde_json::json!({
            "schema": { "id": ARENA_MAP_FEED, "version": 1, "shape": "terrain",
                        "retain": "latest" },
            "seated": false
        });
        for pulse in 0..3 {
            app.apply_event(&arena_keyframe(ARENA_MAP_FEED, unseated.clone()));
            let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
            assert_eq!(asks(&q), 0, "pulse {pulse} inside the latch: {q:?}");
            assert!(
                app.panels().get(ARENA_MAP_FEED).is_none(),
                "ground that is not this match's is dropped on sight"
            );
        }
        HEAL_CLOCK.store(100 + 2 * MAP_HEAL_LATCH_S, Ordering::Relaxed);
        let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
        assert_eq!(asks(&q), 1, "and the latch still ages out: {q:?}");

        // The map arrives: the asking stops.
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        for _ in 0..3 {
            let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
            assert_eq!(asks(&q), 0, "the ground is held");
        }
        // Nor does walking off the screen and back: `on_enter` asks for the
        // frame, never for ground that is already held.
        let mut r = app.feed_input(b"1");
        assert_eq!(asks(&r.queries), 0, "{:?}", r.queries);
        r = app.feed_input(b"0");
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert_eq!(
            asks(&r.queries),
            0,
            "the ground does not move; re-entering never re-pulls it: {:?}",
            r.queries
        );

        // A new match is new ground: the old map goes and the ask re-arms on
        // that very frame, latch or no latch.
        let mut next = frame.clone();
        next["match"] = serde_json::json!(8);
        let q = app.apply_event(&arena_keyframe(COCKPIT_FEED, next));
        assert_eq!(asks(&q), 1, "a new match asks at once: {q:?}");
        assert!(
            app.panels().get(ARENA_MAP_FEED).is_none(),
            "the old ground was dropped"
        );

        // The cleared frame (`seated: false`) drops the map with the seat.
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        app.apply_event(&cockpit_cleared());
        assert!(app.panels().get(ARENA_MAP_FEED).is_none());
    }

    /// 16b cut B.2 (`B-59`): **the timer heal**. The arena pushes a frame only
    /// when one changes, so a pilot sitting still whose map answer was dropped
    /// has no frame to ask on; the pump's tick calls `heal_queries`, which asks
    /// under the same latch the frame path arms — once it has aged, once only,
    /// never for ground that is held and never once the seat is gone.
    #[test]
    fn the_heal_timer_asks_for_a_lost_map_without_a_frame() {
        let asks = |queries: &[(String, Value)]| -> usize {
            queries.iter().filter(|(n, _)| n == ARENA_MAP_FEED).count()
        };
        // A bystander holds no seated frame: the timer never asks.
        let mut bystander = arena_app();
        assert!(bystander.heal_queries(1_000_000).is_empty());

        let mut app = arena_app();
        let armed = app.now();
        // The first frame of match 7 asks (its screen's `on_enter`) and arms
        // the latch at `armed`; the answer lands, and is then lost.
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        app.panels.forget(ARENA_MAP_FEED);
        assert!(
            app.heal_queries(armed + MAP_HEAL_LATCH_S - 1).is_empty(),
            "inside the latch the frame path armed"
        );
        let q = app.heal_queries(armed + MAP_HEAL_LATCH_S + 1);
        assert_eq!(asks(&q), 1, "no frame came, the timer asks: {q:?}");
        assert_eq!(q.len(), 1, "and asks for nothing else: {q:?}");
        assert!(
            app.heal_queries(armed + MAP_HEAL_LATCH_S + 1).is_empty(),
            "the ask armed the latch: at once again, nothing"
        );
        // The ground arrives: held ground is never asked for, however late.
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        assert!(app.heal_queries(armed + 100 * MAP_HEAL_LATCH_S).is_empty());
        // The cleared frame ends the seat, and the timer with it.
        app.panels.forget(ARENA_MAP_FEED);
        app.apply_event(&cockpit_cleared());
        assert!(app.heal_queries(armed + 1000 * MAP_HEAL_LATCH_S).is_empty());
    }

    /// The clock [`the_pull_key_re_asks_the_cockpit_and_a_missing_map`]
    /// drives: its own cell, because [`HEAL_CLOCK`] belongs to one test.
    static PULL_CLOCK: AtomicI64 = AtomicI64::new(0);

    fn pull_clock() -> i64 {
        PULL_CLOCK.load(Ordering::Relaxed)
    }

    /// 16b cut B.2 (`B-59`): `p`, pull, on the cockpit screen asks for the
    /// cockpit again always and for the map only when the ground is not held,
    /// sends nothing, and re-arms the latch on the map ask it made.
    #[test]
    fn the_pull_key_re_asks_the_cockpit_and_a_missing_map() {
        let names = |queries: &[(String, Value)]| -> Vec<String> {
            queries.iter().map(|(n, _)| n.clone()).collect()
        };
        PULL_CLOCK.store(100, Ordering::Relaxed);
        let mut app = TuiApp::new(caps());
        app.set_clock(pull_clock);
        app.set_manifest(arena_manifest());
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);

        // The answer never came; past the latch the pilot pulls.
        let at = 100 + MAP_HEAL_LATCH_S + 5;
        PULL_CLOCK.store(at, Ordering::Relaxed);
        let r = app.feed_input(b"p");
        assert!(r.submit.is_empty(), "a bare key sends nothing: {r:?}");
        let asked = names(&r.queries);
        assert!(asked.contains(&COCKPIT_FEED.to_string()), "{asked:?}");
        assert!(asked.contains(&ARENA_MAP_FEED.to_string()), "{asked:?}");
        // The pull's map ask armed the latch: the timer does not double it, and
        // asks again only once that latch has aged in turn.
        assert!(app.heal_queries(at).is_empty(), "re-armed by the pull");
        assert!(app.heal_queries(at + MAP_HEAL_LATCH_S - 1).is_empty());
        assert_eq!(app.heal_queries(at + MAP_HEAL_LATCH_S).len(), 1);

        // With the ground held the pull asks for the frame alone.
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        let r = app.feed_input(b"p");
        assert_eq!(names(&r.queries), vec![COCKPIT_FEED.to_string()]);
    }

    /// 16b cut B.2: a hello asks for the cockpit again even from screen 1, as
    /// the web's hello pass does — so a pilot who is no longer seated is
    /// answered the cleared frame, which ends the seat and the timer with it.
    /// This is the parity seam and it runs only where a hello arrives: a live
    /// session riding a world restart is handed none, and that case is
    /// [`a_dead_seat_is_ended_by_the_unseated_map_answer`].
    #[test]
    fn a_restarted_world_is_asked_for_the_cockpit_off_screen_zero() {
        let hello = |panels: Vec<String>| OutputEvent::Hello {
            proto: 1,
            server: "rustmush test".into(),
            features: vec![],
            panels,
            asset_pack: None,
        };
        let cockpit_asks = |queries: &[(String, Value)]| -> usize {
            queries.iter().filter(|(n, _)| n == COCKPIT_FEED).count()
        };
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        app.feed_input(b"1");
        assert_eq!(app.active_screen(), ScreenId(1));
        let q = app.apply_event(&hello(arena_manifest().panels));
        assert_eq!(cockpit_asks(&q), 1, "asked off screen 0: {q:?}");
        // The answer is the cleared frame: the seat ends, and nothing is owed.
        app.apply_event(&cockpit_cleared());
        assert!(app.heal_queries(app.now() + 1000).is_empty());

        // On screen 0 the screen's own `on_enter` already asks: once, not twice.
        let mut on_zero = arena_app();
        on_zero.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(on_zero.active_screen(), COCKPIT_SCREEN);
        let q = on_zero.apply_event(&hello(arena_manifest().panels));
        assert_eq!(cockpit_asks(&q), 1, "{q:?}");
        // A world that no longer publishes the feed is never asked for it.
        let mut gone = arena_app();
        gone.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        gone.feed_input(b"1");
        let q = gone.apply_event(&hello(vec!["mail".into()]));
        assert_eq!(cockpit_asks(&q), 0, "{q:?}");
    }

    /// 16b cut B.2: a live session that rides a world restart is handed no
    /// hello and no cleared frame, and its match died with the world — so the
    /// held seated frame would feed the timer heal a map ask on every tick for
    /// the rest of the session. The world's `seated: false` answer to that ask
    /// is the proof the seat is gone: it asks for the cockpit once, and the
    /// cleared answer ends the seat and the heal with it.
    #[test]
    fn a_dead_seat_is_ended_by_the_unseated_map_answer() {
        let unseated_map = || {
            arena_keyframe(
                ARENA_MAP_FEED,
                serde_json::json!({
                    "schema": { "id": ARENA_MAP_FEED, "version": 1, "retain": "latest" },
                    "seated": false
                }),
            )
        };
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        app.feed_input(b"1");
        // The timer's ask, answered by a world with no arena for this pilot:
        // one cockpit ask and nothing else — asked through the query seam
        // exactly as the pump submits every other answer's re-ask.
        let answer = OutputEvent::Reply {
            id: 0,
            event: Box::new(unseated_map()),
        };
        let q = app.apply_event(&answer);
        assert_eq!(
            q,
            vec![(
                COCKPIT_FEED.to_string(),
                Value::Object(serde_json::Map::new())
            )]
        );
        // The cleared answer ends the seat; the heal owes nothing any more, and
        // a late unseated map asks for nothing either.
        app.apply_event(&cockpit_cleared());
        assert!(app.heal_queries(app.now() + 1000).is_empty());
        assert!(app.apply_event(&unseated_map()).is_empty());

        // A bystander's hello-pass answer is `seated: false` too: no frame is
        // held, so it asks for nothing.
        let mut bystander = arena_app();
        assert!(bystander.apply_event(&unseated_map()).is_empty());
        // Nor does the seated pilot's own ground.
        let mut seated = arena_app();
        seated.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        let q = seated.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        assert!(q.is_empty(), "{q:?}");
    }

    /// The clock [`switching_onto_the_cockpit_arms_the_latch_on_its_map_ask`]
    /// drives: its own cell, as [`PULL_CLOCK`] is.
    static SWITCH_CLOCK: AtomicI64 = AtomicI64::new(0);

    fn switch_clock() -> i64 {
        SWITCH_CLOCK.load(Ordering::Relaxed)
    }

    /// 16b cut B.2: pressing `0` while the ground is dark asks for the map
    /// through the screen's `on_enter`, and that ask arms the latch — or the
    /// pump's next tick, finding the latch long aged on a pilot who sat on
    /// screen 1, would pull the whole terrain a second time at once.
    #[test]
    fn switching_onto_the_cockpit_arms_the_latch_on_its_map_ask() {
        SWITCH_CLOCK.store(100, Ordering::Relaxed);
        let mut app = TuiApp::new(caps());
        app.set_clock(switch_clock);
        app.set_manifest(arena_manifest());
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        app.feed_input(b"1");
        assert_eq!(app.active_screen(), ScreenId(1));

        // Long after the frame's ask, the answer never came; back to screen 0.
        let at = 100 + 10 * MAP_HEAL_LATCH_S;
        SWITCH_CLOCK.store(at, Ordering::Relaxed);
        let r = app.feed_input(b"0");
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert_eq!(
            r.queries
                .iter()
                .filter(|(n, _)| n == ARENA_MAP_FEED)
                .count(),
            1,
            "{:?}",
            r.queries
        );
        assert!(app.heal_queries(at).is_empty(), "armed by the switch");
        assert!(app.heal_queries(at + MAP_HEAL_LATCH_S - 1).is_empty());
        assert_eq!(app.heal_queries(at + MAP_HEAL_LATCH_S).len(), 1);
    }

    /// 16b cut Q.4: the contacts pane is the one selectable pane on the screen
    /// — `Enter` prefills the highlighted contact's `LOCK`, `s` its `SCAN` —
    /// and neither sends anything until the player presses Enter.
    #[test]
    fn the_contacts_pane_prefills_lock_and_scan_and_sends_neither() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        let contacts = app
            .screen()
            .panes
            .iter()
            .position(|p| p.id == PaneId("contacts"))
            .expect("a contacts pane");
        for _ in 0..contacts {
            app.feed_input(b"\t");
        }
        assert_eq!(app.focused_pane(), Some(PaneId("contacts")));
        let r = app.feed_input(b"\r");
        assert!(r.submit.is_empty(), "nothing is sent: {r:?}");
        assert_eq!(app.input_text(), "lock BA");

        // Esc back to nav, then `s`: the same row, the other verb.
        app.feed_input(&[0x1b]);
        let r = app.feed_input(b"s");
        assert!(r.submit.is_empty(), "nothing is sent: {r:?}");
        assert_eq!(app.input_text(), "scan BA");
    }

    /// 16b cut Q.4: **the highlight stays on the contact the player picked**
    /// while the frame under it changes.
    ///
    /// The contacts pane is re-rendered on every arena pulse, and a contact
    /// that gains a close look (16b cut Q.2) grows a scan row UNDER it, pushing
    /// everything below down one. A highlight that was only an index would
    /// slide onto a neighbour — or onto a scan row, which is not selectable at
    /// all, and `Enter` would then fall back to the first contact and open the
    /// box with the wrong `lock`.
    #[test]
    fn the_highlighted_contact_survives_a_row_appearing_above_it() {
        let mut app = arena_app();
        // The scene as it stands before anyone has had a close look: nobody
        // carries a reading, so the rows are one per contact.
        let mut frame = arena_json(COCKPIT_FIXTURE);
        for contact in frame["contacts"].as_array_mut().expect("contacts") {
            contact["condition"] = Value::Null;
        }
        app.apply_event(&arena_keyframe(COCKPIT_FEED, frame.clone()));
        let contacts = app
            .screen()
            .panes
            .iter()
            .position(|p| p.id == PaneId("contacts"))
            .expect("a contacts pane");
        for _ in 0..contacts {
            app.feed_input(b"\t");
        }
        // Down twice: BA, RB, X3 — the third row.
        app.feed_input(b"\x1b[B");
        app.feed_input(b"\x1b[B");
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "lock X3");
        app.feed_input(&[0x1b]);

        // The next pulse: BA is told apart and grows a scan row, so the row at
        // index 2 is now BA's scan continuation rather than X3.
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        let r = app.feed_input(b"\r");
        assert!(r.submit.is_empty(), "nothing is sent: {r:?}");
        assert_eq!(
            app.input_text(),
            "lock X3",
            "the highlight follows the contact, not the index it sat at"
        );
        assert!(
            super::super::frame_text(&mut app, 120, 34).contains("X3"),
            "the row is still on the screen"
        );
    }

    /// 16b cut Q.4: `seated: false` — the last frame a pilot is sent — empties
    /// the cockpit. **16b cut B.3** (`B-63`): it takes the screen with it, so a
    /// pilot standing on it lands on the scene, and nothing of the seat is left
    /// to paint; the panes' own empty state is still the one line, for any
    /// caller that asks them.
    #[test]
    fn a_cleared_frame_empties_the_cockpit() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("Callsign RA"), "{text}");
        app.apply_event(&cockpit_cleared());
        assert_eq!(app.active_screen(), ScreenId(1), "off the screen that went");
        let text = super::super::frame_text(&mut app, 120, 34);
        for gone in [
            "Callsign RA",
            "Lock BA",
            "cannon",
            "BA  blue",
            "0 cockpit",
            super::super::render::NOT_IN_A_COCKPIT,
        ] {
            assert!(!text.contains(gone), "{gone:?} survived the clear:\n{text}");
        }
        let cockpit = app
            .screens
            .iter()
            .find(|s| s.id == COCKPIT_SCREEN)
            .cloned()
            .expect("the cockpit screen");
        for pane in &cockpit.panes {
            let rows = app.pane_rows(pane, Some((40, 10)));
            let text: Vec<String> = rows
                .rows
                .iter()
                .map(super::super::render::PaneRow::text)
                .collect();
            assert!(
                text.is_empty() || text == [super::super::render::NOT_IN_A_COCKPIT],
                "{}: {text:?}",
                pane.id.0
            );
        }
    }

    /// 16b cut Q.4: the drop order. Damage first, then the weapons, then the
    /// contacts; the map, the status and the notices ring survive every
    /// terminal the TUI paints at.
    ///
    /// **16b cut AB.1** (superseding cut B.3's eighty-column case, `B-10`): at
    /// the floor the cockpit is WHOLE from `COCKPIT_ROWS` — 120 by 30 and 120
    /// by 34 paint every pane — and below it the drop order is live: at 120 by
    /// 29 `damage` goes first, for height. Asserted on the PAINTED frame,
    /// because `visible_panes` is asked with the body rect and a whole-terminal
    /// rect is not one.
    #[test]
    fn the_cockpit_degrades_damage_then_weapons_then_contacts() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        // A seated pilot's gauge row (`mush-tactics` fans `tactics.vitals` to
        // the stationed viewers): `COCKPIT_ROWS` is derived WITH it.
        app.apply_event(&arena_keyframe(
            "tactics.vitals",
            serde_json::json!({
                "subject": { "id": "#7", "name": "Atlas" }, "revision": 1,
                "vitals": [
                    { "id": "unit/heat", "label": "heat", "role": "pool",
                      "value": { "kind": "bounded", "current": 40, "min": 0, "max": 100 },
                      "state": "ok" }
                ]
            }),
        ));
        assert!(
            super::super::frame_text(&mut app, 120, 34).contains("[ heat"),
            "the gauge row is drawn"
        );
        // It paints at every size the TUI is asked to paint at.
        for (w, h) in [
            (1u16, 1u16),
            (2, 1),
            (80, 1),
            (1, 24),
            (10, 3),
            (80, 24),
            (119, 34),
            (120, 33),
            (120, 29),
            (120, 11),
        ] {
            let _ = super::super::frame_text(&mut app, w, h);
        }
        let survivors = |app: &TuiApp, w: u16, h: u16| -> Vec<&'static str> {
            app.visible_panes(Rect::new(0, 0, w, h))
                .iter()
                .map(|p| p.id.0)
                .collect()
        };
        let all = vec!["map", "status", "damage", "weapons", "contacts", "notices"];
        assert_eq!(survivors(&app, 120, 28), all);
        // 23 body rows is the Left column's `9 + 14`: whole there, damage gone
        // one row under it.
        assert_eq!(survivors(&app, 120, 23), all);
        assert_eq!(
            survivors(&app, 120, 22),
            vec!["map", "status", "weapons", "contacts", "notices"]
        );
        // Painted at 120 by 34 and at 120 by 30: every pane's title.
        for h in [34u16, COCKPIT_ROWS] {
            let text = super::super::frame_text(&mut app, 120, h);
            for title in ["status", "damage", "weapons", "contacts", "notices"] {
                assert!(
                    text.contains(&format!("\u{250c}{title}")),
                    "{title} is painted at 120x{h}:\n{text}"
                );
            }
            assert!(text.contains("\u{250c} map "), "the map, focused:\n{text}");
        }
        // One row under `COCKPIT_ROWS`: every title but damage's.
        let text = super::super::frame_text(&mut app, 120, COCKPIT_ROWS - 1);
        for title in ["status", "weapons", "contacts", "notices"] {
            assert!(
                text.contains(&format!("\u{250c}{title}")),
                "{title} is painted at 120x29:\n{text}"
            );
        }
        assert!(text.contains("\u{250c} map "), "the map, focused:\n{text}");
        assert!(
            !text.contains("\u{250c}damage"),
            "damage goes first, for height:\n{text}"
        );
        // A mechanism test of `visible_panes`, a pure function of a rect: this
        // one is below the floor and never painted.
        assert_eq!(survivors(&app, 30, 20), vec!["map"]);
    }

    /// **16b cut B.3**: a column's equal split stands where every pane has its
    /// `min_h`; where one is short, rows move to it from the pane with the most
    /// to spare, and the rects stay stacked and inside the column.
    #[test]
    fn a_column_split_gives_every_pane_its_own_minimum() {
        let split_of = |col: Rect, n: u16| -> Vec<Rect> {
            Layout::vertical((0..n).map(|_| Constraint::Ratio(1, u32::from(n))))
                .split(col)
                .to_vec()
        };
        // The cockpit's Left column at 120 by 30 (16b cut AB.1): 23 body rows,
        // 34 wide. The status pane wants nine (seven rows and a border), the
        // damage pane fourteen (the shipped tank's twelve and a border) — the
        // whole twenty-three — and the equal split gave the damage pane eleven.
        let left = Rect::new(0, 2, 34, 23);
        let even = split_of(left, 2);
        assert_eq!(
            even.iter().map(|r| r.height).collect::<Vec<_>>(),
            [12, 11],
            "the equal split this repairs (ratatui gives the odd row to the first)"
        );
        let fixed = honour_min_heights(&even, &[9, 14]);
        assert_eq!(fixed.iter().map(|r| r.height).collect::<Vec<_>>(), [9, 14]);
        assert_eq!(fixed.first().map(|r| r.y), Some(2));
        assert_eq!(fixed.get(1).map(|r| r.y), Some(11));
        assert!(fixed.iter().all(|r| r.x == 0 && r.width == 34));
        assert!(fixed.last().is_some_and(|r| r.y + r.height == 25), "inside");

        // The mechanism's other cases, on a 17-row column of their own.
        let col = Rect::new(0, 2, 22, 17);
        let split = |n: u16| split_of(col, n);
        // Fair already: untouched.
        let fair = split(2);
        assert_eq!(honour_min_heights(&fair, &[5, 5]), fair);
        let even = split(2);
        // Three panes, one short: the one with the most to spare gives.
        let three = split(3);
        let fixed = honour_min_heights(&three, &[10, 4, 1]);
        let heights: Vec<u16> = fixed.iter().map(|r| r.height).collect();
        assert_eq!(heights.iter().sum::<u16>(), 17);
        assert_eq!(heights.first(), Some(&10), "{heights:?}");
        assert!(
            heights.iter().zip([10, 4, 1]).all(|(h, m)| *h >= m),
            "{heights:?}"
        );
        // Not enough rows for everyone: the equal split is kept.
        assert_eq!(honour_min_heights(&even, &[12, 12]), even);
    }

    /// The floor sentence as a frame carries it: the rows above the input box,
    /// each trimmed, the empty ones dropped, joined with single spaces — which
    /// undoes `wrap_spans`, since the sentence never holds two spaces running.
    fn sentence_of(text: &str) -> String {
        text.lines()
            .take_while(|line| !line.starts_with('\u{250c}'))
            .map(str::trim)
            .filter(|line| !line.is_empty())
            .collect::<Vec<_>>()
            .join(" ")
    }

    /// Whether `text` paints the pane titled `title`, focused or not.
    fn has_title(text: &str, title: &str) -> bool {
        text.contains(&format!("\u{250c}{title}")) || text.contains(&format!("\u{250c} {title} "))
    }

    /// **16b cut AB.1** (16c `Q-AB1`): narrower than the 120-column floor every
    /// screen is one sentence — that width's own — and the input box, with no
    /// pane and no tab strip; a terminal as wide as the floor and one row
    /// shorter than the budget paints the screen (the floor is a width); and
    /// the moment the terminal is wide again the screen is back as it was left:
    /// the cockpit's highlight is still on the contact picked before the
    /// narrow paints, and a notice that landed while no scene tail was in view
    /// is still unseen.
    #[test]
    fn below_the_floor_every_screen_says_so_and_comes_back() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        for digit in [1u8, 2, 3, 4, 5, 6, 7, 8, 9, 0] {
            app.feed_input(&[b'0' + digit]);
            assert_eq!(app.active_screen(), ScreenId(digit));
            let titles: Vec<&'static str> = app.screen().panes.iter().map(|p| p.title).collect();
            if ScreenId(digit) == COCKPIT_SCREEN {
                // The highlight to RB, the second contact, before the paints.
                let contacts = app
                    .screen()
                    .panes
                    .iter()
                    .position(|p| p.id == PaneId("contacts"))
                    .expect("a contacts pane");
                for _ in 0..contacts {
                    app.feed_input(b"\t");
                }
                app.feed_input(b"\x1b[B");
            }
            for (w, h) in [(119u16, 34u16), (100, 30), (80, 24)] {
                let text = super::super::frame_text(&mut app, w, h);
                assert_eq!(
                    sentence_of(&text),
                    floor_line(w),
                    "screen {digit} at {w}x{h}:\n{text}"
                );
                assert!(
                    text.contains("\u{250c}input \u{2039}nav\u{203a} Enter to type"),
                    "screen {digit} at {w}x{h}: the box:\n{text}"
                );
                // The box is the one frame painted: no pane of the screen.
                assert_eq!(
                    text.matches('\u{250c}').count(),
                    1,
                    "screen {digit} at {w}x{h}: a pane was painted:\n{text}"
                );
                for title in &titles {
                    assert!(
                        !has_title(&text, title),
                        "screen {digit} at {w}x{h}: {title}:\n{text}"
                    );
                }
                assert!(
                    !text.contains("rustmush"),
                    "screen {digit} at {w}x{h}: no tab strip:\n{text}"
                );
            }
            if ScreenId(digit) == COCKPIT_SCREEN {
                // Enter, still below the floor: the highlight picked before
                // the narrow paints is the one the box is prefilled from.
                app.feed_input(b"\r");
                assert_eq!(app.input_text(), "lock RB");
                app.feed_input(b"\x15\r");
                assert_eq!(app.mode(), Mode::Nav);
            }
            // As wide as the floor, one row short of the 120x34 budget: the
            // screen, whole. Then 120 by 34: the screen is back.
            for h in [33u16, 34] {
                let text = super::super::frame_text(&mut app, 120, h);
                for title in &titles {
                    assert!(
                        has_title(&text, title),
                        "screen {digit} at 120x{h}: {title} is back:\n{text}"
                    );
                }
                assert!(!text.contains("needs at least"), "{text}");
                assert!(text.starts_with("rustmush"), "the tab strip:\n{text}");
            }
        }
        // A notice lands while the player stands on the scene screen, and the
        // terminal is narrow: the tail is not in view, so it stays unseen —
        // and the next paint at the floor, with the tail in view, clears it.
        app.feed_input(b"1");
        let _ = super::super::frame_text(&mut app, 80, 24);
        app.apply_event(&page_notice());
        assert_eq!(app.notice_unseen, 1);
        let _ = super::super::frame_text(&mut app, 80, 24);
        assert_eq!(app.notice_unseen, 1, "a floor paint saw nothing");
        let _ = super::super::frame_text(&mut app, 120, 34);
        assert_eq!(app.notice_unseen, 0, "the tail in view, the notice seen");
    }

    /// **16b cut AB.1** (the plan's D2 and D2a): below the floor whatever owns
    /// the keyboard is drawn — the help overlay, the palette, a pending ask —
    /// and a letter typed in nav mode opens the box with that letter instead of
    /// acting on a screen nobody can see. So `@notui`, typed straight in as the
    /// sentence says, is submitted as exactly `@notui`, where at the floor the
    /// same keys walk the scene screen's `n` exit.
    #[test]
    fn below_the_floor_the_keyboard_s_owner_is_drawn_and_a_letter_opens_the_box() {
        let mut app = app();
        app.apply_event(&room_with_exits());
        assert_eq!(app.exit_keys(), &[('n', "North".to_string())]);
        let _ = super::super::frame_text(&mut app, 80, 24);
        let r = app.feed_input(b"@notui\r");
        assert_eq!(r.submit, vec!["@notui".to_string()], "and never `North`");
        // The control: the same keys at the floor, in nav mode, walk the exit
        // on the `n` of `@notui`.
        let mut control = self::app();
        control.apply_event(&room_with_exits());
        let _ = super::super::frame_text(&mut control, 120, 34);
        let r = control.feed_input(b"@notui\r");
        assert_eq!(
            r.submit.first().map(String::as_str),
            Some("goto North"),
            "{r:?}"
        );
        assert!(!r.submit.contains(&"@notui".to_string()), "{r:?}");

        // Help below the floor: drawn, and Esc closes it.
        app.feed_input(b"\r"); // the empty box: back to nav
        assert_eq!(app.mode(), Mode::Nav);
        app.feed_input(b"?");
        assert!(app.help_open());
        let text = super::super::frame_text(&mut app, 80, 24);
        assert!(text.contains("scene screen"), "{text}");
        assert!(text.contains("Esc closes"), "{text}");
        app.feed_input(b"\x1b");
        assert!(!app.help_open());
        let text = super::super::frame_text(&mut app, 80, 24);
        assert!(!text.contains("Esc closes"), "{text}");
        assert_eq!(sentence_of(&text), floor_line(80), "{text}");

        // The palette below the floor: `^K` then `cl` shows `/clear`.
        app.feed_input(b"\x0bcl");
        assert!(app.palette_open());
        let text = super::super::frame_text(&mut app, 80, 24);
        assert!(
            text.contains("/clear") && text.contains("palette"),
            "{text}"
        );
        app.feed_input(b"\x1b"); // close it
        assert!(!app.palette_open());
        app.feed_input(b"\x15\r"); // clear the line, and back to nav
        assert_eq!(app.mode(), Mode::Nav);

        // A pending ask below the floor is painted.
        app.apply_event(&timed_ask(9, "Hold the ford?", None));
        let text = super::super::frame_text(&mut app, 80, 24);
        assert!(
            text.contains("the game asks") && text.contains("Hold the ford?"),
            "{text}"
        );

        // The cockpit: below the floor `n` opens the box with `n`; at the
        // floor it runs `scan`.
        let mut pilot = arena_app();
        pilot.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        let _ = super::super::frame_text(&mut pilot, 80, 24);
        let r = pilot.feed_input(b"n");
        assert!(r.submit.is_empty(), "{r:?}");
        assert_eq!(pilot.mode(), Mode::Input);
        assert_eq!(pilot.input_text(), "n");
        let mut pilot = arena_app();
        pilot.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        let _ = super::super::frame_text(&mut pilot, 120, 34);
        let r = pilot.feed_input(b"n");
        assert_eq!(r.submit, vec!["scan".to_string()]);

        // A draft kept by Esc survives a letter typed below the floor: the
        // letter opens the box on its own, and once the box is emptied and
        // closed, Enter from nav brings the draft back.
        let mut app = self::app();
        let _ = super::super::frame_text(&mut app, 80, 24);
        app.feed_input(b"\rpose waves\x1b");
        assert_eq!(app.mode(), Mode::Nav);
        assert_eq!(app.draft(), Some("pose waves"));
        let r = app.feed_input(b"x");
        assert!(r.submit.is_empty(), "{r:?}");
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "x", "the letter alone, not the draft");
        assert_eq!(app.draft(), Some("pose waves"), "the draft is kept");
        app.feed_input(b"\x7f\x1b"); // Backspace, then Esc on the empty box
        assert_eq!(app.mode(), Mode::Nav);
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "pose waves", "the draft came back");
    }

    /// Paint `app` at `w` by `h` and hand back the buffer, styles and all.
    fn painted(app: &mut TuiApp, w: u16, h: u16) -> ratatui::buffer::Buffer {
        let mut caps = app.caps();
        caps.width = w;
        caps.height = h;
        app.set_caps(caps);
        let mut terminal =
            ratatui::Terminal::new(ratatui::backend::TestBackend::new(w, h)).expect("backend");
        terminal.draw(|frame| app.draw(frame)).expect("draw");
        terminal.backend().buffer().clone()
    }

    /// The row of `buf` that holds `needle` starting at or after column `from`,
    /// and the column it starts at.
    fn find_in(buf: &ratatui::buffer::Buffer, needle: &str, from: u16) -> Option<(u16, u16)> {
        let area = buf.area;
        for y in 0..area.height {
            let row: String = (0..area.width).map(|x| buf[(x, y)].symbol()).collect();
            let chars: Vec<char> = row.chars().collect();
            let want: Vec<char> = needle.chars().collect();
            for x in usize::from(from)..chars.len() {
                if chars.get(x..x + want.len()) == Some(&want[..]) {
                    return Some((u16::try_from(x).unwrap_or(0), y));
                }
            }
        }
        None
    }

    /// A band word thirty characters long, with no space to break it at. The
    /// renderer cleans a contact's `band` but does not cap it, and no shipped
    /// band is this long: it is a RENDERER-ONLY fixture, the way to make a
    /// contact row wider than the 46-column contacts pane at the floor, where
    /// every real contact row fits on one line (16b cut AB.1).
    const LONG_BAND: &str = "unresolvedreturnbeyondthehills";

    /// The committed cockpit frame with ten more contacts, `X5` to `X14`, each
    /// on a cell of its own and none on the pilot's: fourteen rows, more than
    /// the contacts pane's seven inner rows at 120 by 34, each at a range and
    /// an age of its own. The last, `X14` (1,140 m, 14 s), carries
    /// [`LONG_BAND`], so its row is two lines in the pane.
    fn fourteen_contacts() -> Value {
        let mut frame = arena_json(COCKPIT_FIXTURE);
        let template = frame["contacts"][3].clone();
        let contacts = frame["contacts"].as_array_mut().expect("contacts");
        for i in 5..=14u64 {
            let mut c = template.clone();
            c["designator"] = serde_json::json!(format!("X{i}"));
            c["id"] = serde_json::json!(format!("{:016x}", 0x5555_5555_0000_0000u64 + i));
            c["cell"] = serde_json::json!([20 + i, 20]);
            // A range and an age of its own, so every row reads differently.
            c["range_m"] = serde_json::json!(1000 + 10 * i);
            c["age_s"] = serde_json::json!(i);
            if i == 14 {
                c["band"] = serde_json::json!(LONG_BAND);
            }
            contacts.push(c);
        }
        frame
    }

    /// The Right column's first inner column at 120 by 34: the Left column
    /// 34, the map 38, then the Right column's own border.
    const RIGHT_INNER_AT_THE_FLOOR: u16 = 34 + 38 + 1;

    /// **16b cut B.3** (`B-10`), at the floor (16b cut AB.1): a panel row
    /// wider than its pane wraps into as many lines as it takes — nothing is
    /// cut at the pane's edge — and the highlight lies on EVERY line of the
    /// selected row. At 120 by 34 no real contact row is wider than the
    /// contacts pane's 46 columns, so the row that wraps is [`LONG_BAND`]'s;
    /// BA's SCAN row (49 characters) is a second line by design and wraps too.
    #[test]
    fn a_panel_row_wider_than_its_pane_wraps_and_keeps_its_highlight() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, fourteen_contacts()));
        let from = RIGHT_INNER_AT_THE_FLOOR;
        // The highlight rests on the first row, BA's, one line at 46 columns.
        let buf = painted(&mut app, 120, 34);
        let (x, y) = find_in(&buf, "BA  blue  045\u{b0}  far  450 m  1 s", from)
            .expect("BA's row, whole on one line");
        assert_eq!(x, from, "the pane's first inner column");
        assert!(buf[(x, y)].modifier.contains(Modifier::REVERSED));
        let (x2, y2) = find_in(&buf, "RB  red", from).expect("RB's row");
        assert!(!buf[(x2, y2)].modifier.contains(Modifier::REVERSED));
        // The scan row under BA wraps rather than clips: every one of its five
        // words is painted.
        let text = super::super::frame_text(&mut app, 120, 34);
        for word in [
            "engine",
            "hull",
            "left_track/y",
            "right_track/r",
            "turret/d",
        ] {
            assert!(text.contains(word), "{word} was clipped:\n{text}");
        }
        // The highlight to the last contact, `X14`, whose row is two lines.
        let contacts = app
            .screen()
            .panes
            .iter()
            .position(|p| p.id == PaneId("contacts"))
            .expect("a contacts pane");
        for _ in 0..contacts {
            app.feed_input(b"\t");
        }
        app.feed_input(b"G");
        let buf = painted(&mut app, 120, 34);
        let (x, y) = find_in(&buf, "X14 unknown  030\u{b0}", from).expect("X14's first line");
        let (x2, y2) = find_in(&buf, LONG_BAND, from).expect("X14's second line");
        assert_eq!(y2, y + 1, "the wrap continues on the next line");
        assert_eq!(x2, x, "inside the same pane");
        let (x3, y3) = find_in(&buf, "1140 m  14 s", from).expect("the rest of the row");
        assert_eq!(y3, y2, "{x3}");
        for (cx, cy) in [(x, y), (x2, y2), (x3, y3)] {
            assert!(
                buf[(cx, cy)].modifier.contains(Modifier::REVERSED),
                "the highlight lies on every line of the row ({cx}, {cy})"
            );
        }
        // Moving the highlight keeps it on source rows: Up lands on X13, the
        // row above, and Enter locks it.
        app.feed_input(b"\x1b[A");
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "lock X13");
    }

    /// **16b cut B.3** (`B-10`), at the floor (16b cut AB.1): the scroll
    /// follows the highlight over WRAPPED lines. At 120 by 34 the contacts pane
    /// holds seven lines and the fourteen contacts take seventeen (BA's scan
    /// row and X14's long band are two each), so moving the highlight to the
    /// last contact scrolls: X14's FIRST line and its last are both in view and
    /// both reversed, and BA's row, at the top, has gone off the pane.
    #[test]
    fn the_scroll_follows_a_wrapped_highlight_down_the_pane() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(COCKPIT_FEED, fourteen_contacts()));
        let from = RIGHT_INNER_AT_THE_FLOOR;
        let contacts = app
            .screen()
            .panes
            .iter()
            .position(|p| p.id == PaneId("contacts"))
            .expect("a contacts pane");
        for _ in 0..contacts {
            app.feed_input(b"\t");
        }
        // BA → RB → … → X14, source rows all (BA's scan row is not a stop).
        for _ in 0..13 {
            app.feed_input(b"\x1b[B");
        }
        let buf = painted(&mut app, 120, 34);
        let (x, y) = find_in(&buf, "X14 unknown", from).expect("X14's first line is in view");
        let (x2, y2) = find_in(&buf, "1140 m  14 s", from).expect("X14's last line is in view");
        assert_eq!(y2, y + 1, "the row's two lines, one under the other");
        assert!(x2 >= x);
        // `x` is the pane's first inner column: both lines start there.
        for (cx, cy) in [(x, y), (x, y2), (x2, y2)] {
            assert!(
                buf[(cx, cy)].modifier.contains(Modifier::REVERSED),
                "the highlight lies on every line of X14's row ({cx}, {cy})"
            );
        }
        assert!(
            find_in(&buf, "BA  blue", from).is_none(),
            "the pane scrolled: BA's row is off the top"
        );
        // The row above X14 is X13's, and it is not highlighted.
        let (x3, y3) = find_in(&buf, "X13 unknown", from).expect("X13's row above");
        assert_eq!(y3 + 1, y);
        assert!(!buf[(x3, y3)].modifier.contains(Modifier::REVERSED));
        app.feed_input(b"\r");
        assert_eq!(app.input_text(), "lock X14");
    }

    /// **16b cut B.3**: the map pane's rows are exactly the window's width in
    /// glyphs, so the wrap every panel pane now takes never folds the ground.
    #[test]
    fn the_map_pane_rows_never_wrap() {
        let mut app = arena_app();
        app.apply_event(&arena_keyframe(
            ARENA_MAP_FEED,
            arena_json(ARENA_MAP_FIXTURE),
        ));
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        let map = app
            .screen()
            .pane(PaneId("map"))
            .copied()
            .expect("a map pane");
        // (pane, heading rows, grid rows, legend rows) — the chrome rule.
        for (w, h, head, ground, legend) in [
            (34u16, 15u16, 1usize, 13usize, 1usize),
            (44, 20, 1, 18, 1),
            (54, 24, 1, 22, 1),
            (20, 3, 0, 2, 1),
            (20, 2, 0, 2, 0),
        ] {
            let rows = app.pane_rows(&map, Some((w, h)));
            assert_eq!(rows.rows.len(), head + ground + legend, "{w}x{h}");
            assert_eq!(rows.rows.len(), usize::from(h), "{w}x{h}: exactly the pane");
            for row in rows.rows.iter().skip(head).take(ground) {
                assert_eq!(
                    row.text().chars().count(),
                    usize::from(w),
                    "{w}x{h}: a grid row is the window's width"
                );
                assert_eq!(
                    wrap_spans(&row.line.spans, usize::from(w)).len(),
                    1,
                    "{w}x{h}: a map row wrapped: {:?}",
                    row.text()
                );
            }
        }
        // A crowd: twelve contacts around the pilot make a legend far wider
        // than a 34-column pane. It is cut to one line, so no row of the pane
        // wraps and the pane holds exactly its height — nothing to scroll.
        let mut crowded = arena_json(COCKPIT_FIXTURE);
        let (cx, cy) = (
            crowded["cell"][0].as_i64().unwrap_or(0),
            crowded["cell"][1].as_i64().unwrap_or(0),
        );
        let template = crowded["contacts"][0].clone();
        crowded["contacts"] = serde_json::Value::Array(
            (0..12)
                .map(|i| {
                    let mut c = template.clone();
                    c["designator"] = serde_json::json!(format!("X{}", i + 10));
                    c["cell"] = serde_json::json!([cx + i + 1, cy]);
                    c
                })
                .collect(),
        );
        app.apply_event(&arena_keyframe(COCKPIT_FEED, crowded));
        let rows = app.pane_rows(&map, Some((34, 15)));
        assert_eq!(rows.rows.len(), 15);
        for row in &rows.rows {
            assert_eq!(
                wrap_spans(&row.line.spans, 34).len(),
                1,
                "a row of the crowded map wrapped: {:?}",
                row.text()
            );
        }
        let legend = rows.rows.last().map(super::super::render::PaneRow::text);
        assert!(
            legend.as_deref().is_some_and(|l| l.ends_with(" more")),
            "the legend counts what it left off: {legend:?}"
        );
    }

    /// **16b cut B.3** (`B-63`, `T-63`, 16c Q21): the tab exists from a match's
    /// first seated frame to the cleared one. A pilot standing on it when the
    /// seat goes lands on the first screen; a pilot on another screen stays
    /// there; `0` is inert afterwards; and a new seat brings it back.
    #[test]
    fn the_tab_goes_with_the_seat() {
        let mut app = arena_app();
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("0 cockpit"), "no seat, no tab:\n{text}");
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("0 cockpit"), "{text}");
        // Standing on it when the seat goes: moved to the first screen.
        app.apply_event(&cockpit_cleared());
        assert_eq!(app.active_screen(), ScreenId(1));
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("cockpit"), "the tab is gone:\n{text}");
        let r = app.feed_input(b"0");
        assert!(!r.redraw, "the digit is inert: {r:?}");
        assert_eq!(app.active_screen(), ScreenId(1));
        // A new seat brings it back (and opens it); a pilot who is on another
        // screen when that seat goes is left where they are.
        let mut next = arena_json(COCKPIT_FIXTURE);
        next["match"] = serde_json::json!(8);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, next));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        app.feed_input(b"3");
        assert_eq!(app.active_screen(), ScreenId(3));
        app.apply_event(&cockpit_cleared());
        assert_eq!(app.active_screen(), ScreenId(3), "left where they were");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("0 cockpit"), "{text}");
    }

    /// The notices pane's rows, as text, off a painted-size render.
    fn notice_rows(app: &TuiApp, pane: (u16, u16)) -> Vec<String> {
        let spec = app
            .screens
            .iter()
            .find(|s| s.id == COCKPIT_SCREEN)
            .and_then(|s| s.pane(PaneId("notices")))
            .copied()
            .expect("a notices pane");
        app.pane_rows(&spec, Some(pane))
            .rows
            .iter()
            .map(super::super::render::PaneRow::text)
            .collect()
    }

    /// **16b cut B.3** (`B-64`, `B-80`'s reset on the TUI): the notices pane
    /// is the frame's notices composed from their fields — never the
    /// scrollback — and it starts each match clean and ends with the seat.
    #[test]
    fn the_notices_ring_resets_on_a_new_match_and_on_the_cleared_frame() {
        let mut app = arena_app();
        // Chatter before the seat is the scrollback's, never the pane's.
        app.apply_event(&OutputEvent::Sys(RichText::plain("Bob has connected.")));
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(
            notice_rows(&app, (20, 10)),
            ["X4 new contact", "BA section destroyed: turret"]
        );
        // The next pulse of the same match adds its own and keeps the rest.
        let mut pulse = arena_json(COCKPIT_FIXTURE);
        pulse["notices"] = serde_json::json!([
            { "kind": "locked", "designator": "RB", "friendly": true }
        ]);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, pulse));
        assert_eq!(
            notice_rows(&app, (40, 10)).last().map(String::as_str),
            Some("RB (FRIENDLY) locked")
        );
        assert_eq!(notice_rows(&app, (40, 10)).len(), 3);
        // A read verb's re-emitted frame carries `notices: []`: nothing rings.
        let mut mirror = arena_json(COCKPIT_FIXTURE);
        mirror["notices"] = serde_json::json!([]);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, mirror));
        assert_eq!(notice_rows(&app, (40, 10)).len(), 3);
        // Match 8's first frame empties the ring before its own lines land.
        let mut next = arena_json(COCKPIT_FIXTURE);
        next["match"] = serde_json::json!(8);
        next["notices"] = serde_json::json!([
            { "kind": "acquired", "designator": "X1", "friendly": false }
        ]);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, next));
        assert_eq!(notice_rows(&app, (40, 10)), ["X1 new contact"]);
        // The cleared frame ends it.
        app.apply_event(&cockpit_cleared());
        assert!(app.panels().cockpit_notices().is_empty());
        // Seated again with nothing rung: the pane says so.
        let mut quiet = arena_json(COCKPIT_FIXTURE);
        quiet["notices"] = serde_json::json!([]);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, quiet));
        assert_eq!(
            notice_rows(&app, (40, 10)),
            [super::super::render::NOTHING_YET]
        );
    }

    /// **16b cut B.3** (the TUI half of B.1's reply ring, Q20): a `Sys` line
    /// that arrives while seated is the ring's last line — `Locking BA.` lands
    /// where `lock BA` was typed — and one that arrives before any frame is not.
    /// The bridge's copy of a frame's own notice (tagged `arena-notice`) is left
    /// out: the ring composed that notice from the frame already. So is a `Sys`
    /// wrapped in a `Reply`, the answer to one of the app's own queries.
    #[test]
    fn a_reply_lands_on_the_notices_pane_while_seated() {
        let mut app = arena_app();
        app.apply_event(&OutputEvent::Sys(RichText::plain("Before the seat.")));
        assert!(app.panels().cockpit_notices().is_empty());
        app.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        app.apply_event(&OutputEvent::Sys(RichText::tag("arena", "Locking BA.")));
        assert_eq!(
            notice_rows(&app, (40, 10)).last().map(String::as_str),
            Some("Locking BA.")
        );
        // A `Sys` answering one of the app's OWN queries is not the pilot's
        // reply and does not ring (the web's `#routeReply` never rings one):
        // the refusal of a background ask, a subscribe's acknowledgement.
        let before = app.panels().cockpit_notices().len();
        app.apply_event(&OutputEvent::Reply {
            id: 0,
            event: Box::new(OutputEvent::Sys(RichText::tag(
                "error",
                "Slow down: too many queries.",
            ))),
        });
        assert_eq!(
            app.panels().cockpit_notices().len(),
            before,
            "an answer to a query the pilot never typed is not rung"
        );
        // What a bare key's read verb answers arrives bare, and rings.
        app.apply_event(&OutputEvent::Sys(RichText::tag("arena", "No lock held.")));
        assert_eq!(
            notice_rows(&app, (40, 10)).last().map(String::as_str),
            Some("No lock held.")
        );
        let before = app.panels().cockpit_notices().len();
        app.apply_event(&OutputEvent::Sys(RichText::tag(
            NOTICE_SENTENCE_TAG,
            "New contact X4: bearing 030\u{b0}, far.",
        )));
        assert_eq!(
            app.panels().cockpit_notices().len(),
            before,
            "the notice's own sentence is not rung twice"
        );
        // Both still reach the scrollback on screen 1.
        app.feed_input(b"1");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(
            text.contains("Locking BA.") && text.contains("New contact X4"),
            "{text}"
        );
        // The pane shows the TAIL that fits: at three rows, the last three.
        let tail = notice_rows(&app, (40, 3));
        assert_eq!(tail.len(), 3);
        assert_eq!(tail.last().map(String::as_str), Some("No lock held."));
        // After the cleared frame nothing rings.
        app.apply_event(&cockpit_cleared());
        app.apply_event(&OutputEvent::Sys(RichText::plain("You climb out.")));
        assert!(app.panels().cockpit_notices().is_empty());
    }

    // -----------------------------------------------------------------------
    // 16b cut I.2 — the replay on screen 0 (16c N9, Q37)
    // -----------------------------------------------------------------------

    /// The grid `SIM REPLAY 7` pushes at keyframe 1, as I.1's blesser wrote it.
    const REPLAY_WINDOW_FIXTURE: &str =
        include_str!("../../../../web/src/lib/fixtures/replay/replay_window.json");
    /// The replay document of match 7, as `Replay::to_document` writes it.
    const REPLAY_FIXTURE: &str =
        include_str!("../../../../web/src/lib/fixtures/replay/replay.json");

    /// The pushed grid, bare — the trigger.
    fn replay_grid() -> OutputEvent {
        arena_keyframe(REPLAY_FEED, arena_json(REPLAY_WINDOW_FIXTURE))
    }

    /// The `arena.replay` query's answer: the document under its own shape.
    fn replay_document() -> OutputEvent {
        let mut data = arena_json(REPLAY_FIXTURE);
        data["schema"] = serde_json::json!({ "id": REPLAY_FEED, "version": 1, "shape": "replay" });
        OutputEvent::Reply {
            id: 0,
            event: Box::new(arena_keyframe(REPLAY_FEED, data)),
        }
    }

    /// The query's refusal: no cursor, say.
    fn replay_unavailable() -> OutputEvent {
        arena_keyframe(
            REPLAY_FEED,
            serde_json::json!({
                "schema": { "id": REPLAY_FEED, "version": 1, "shape": "replay" },
                "available": false,
                "reason": "You have no replay open; type SIM REPLAY <match>."
            }),
        )
    }

    /// The ground match 7 was fought on.
    fn replay_ground() -> OutputEvent {
        arena_keyframe(ARENA_MAP_FEED, arena_json(ARENA_MAP_FIXTURE))
    }

    fn count(queries: &[(String, Value)], feed: &str) -> usize {
        queries.iter().filter(|(n, _)| n == feed).count()
    }

    /// The clock the picture's ask test drives (one test touches it).
    static PICTURE_CLOCK: AtomicI64 = AtomicI64::new(0);

    fn picture_clock() -> i64 {
        PICTURE_CLOCK.load(Ordering::Relaxed)
    }

    /// **The trigger and the asks** (16b cut I.2): the grid opens screen 0 for
    /// a viewer with no seat — the tab appears, and `0` reaches it — at the
    /// grid's own keyframe, focused on the roster's first unit; the document
    /// is asked ONCE and the ground under the cockpit's latch. Nothing asks the
    /// document again while that ask is outstanding (another grid, the timer,
    /// `p` until [`REPLAY_ASK_LATCH_S`] has passed), the timer heals the ground
    /// alone, and the document is asked again only on `p` and on a hello's
    /// re-hydrate. Screen 0 opens itself once per match: a viewer who walked
    /// to screen 1 stays there when another grid of the match arrives.
    #[test]
    fn i2_the_grid_opens_screen_zero_and_the_document_is_asked_once() {
        PICTURE_CLOCK.store(100, Ordering::Relaxed);
        let mut app = TuiApp::new(caps());
        app.set_clock(picture_clock);
        app.set_manifest(arena_manifest());
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("0 cockpit"), "no picture, no tab:\n{text}");

        let q = app.apply_event(&replay_grid());
        assert_eq!(
            app.active_screen(),
            COCKPIT_SCREEN,
            "the grid opens screen 0"
        );
        assert_eq!(
            app.picture(),
            Some(Picture {
                match_id: 7,
                at: 1,
                focus: 0,
                live: false
            })
        );
        assert_eq!(count(&q, REPLAY_FEED), 1, "the document, once: {q:?}");
        assert_eq!(count(&q, ARENA_MAP_FEED), 1, "the ground, once: {q:?}");
        for (_, args) in &q {
            assert_eq!(args, &serde_json::json!({}), "every ask is `{{}}`: {q:?}");
        }
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("0 cockpit"), "the tab, with no seat:\n{text}");
        assert!(text.contains(WAITING_FOR), "{text}");
        app.feed_input(b"1");
        assert_eq!(app.active_screen(), ScreenId(1));
        // **Once per match**: a walk away is not undone by the next grid of the
        // same match — here before its document has landed, the one path that
        // reaches the switch again (a `SIM REPLAY 7 next` typed early, say).
        let q = app.apply_event(&replay_grid());
        assert_eq!(
            app.active_screen(),
            ScreenId(1),
            "a second grid of match 7 does not drag the viewer back"
        );
        assert_eq!(count(&q, REPLAY_FEED), 0, "still outstanding: {q:?}");
        app.feed_input(b"0");
        assert_eq!(app.active_screen(), COCKPIT_SCREEN, "`0` switches to it");

        // Outstanding: another grid of the match and the timer ask nothing of
        // the document, and the timer heals the ground on its latch alone.
        let q = app.apply_event(&replay_grid());
        assert_eq!(count(&q, REPLAY_FEED), 0, "{q:?}");
        assert!(app.heal_queries(100 + MAP_HEAL_LATCH_S - 1).is_empty());
        let q = app.heal_queries(100 + MAP_HEAL_LATCH_S);
        assert_eq!(q, vec![(ARENA_MAP_FEED.to_string(), serde_json::json!({}))]);

        // The document lands; the timer never asks it, even for ever.
        app.apply_event(&replay_document());
        for later in [3, 30, 3000] {
            let q = app.heal_queries(100 + later * MAP_HEAL_LATCH_S);
            assert_eq!(count(&q, REPLAY_FEED), 0, "{q:?}");
        }
        // A grid of the open match does not push the document out of the slot,
        // nor drag a viewer who walked away back to screen 0.
        app.feed_input(b"1");
        app.apply_event(&replay_grid());
        assert!(app.replay_document(7).is_some(), "the document is kept");
        assert_eq!(app.active_screen(), ScreenId(1), "once per match");
        app.feed_input(b"0");
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert!(
            app.heal_queries(100_000)
                .iter()
                .all(|(n, _)| n != REPLAY_FEED)
        );

        // `p` asks the document again, and the ground while it is dark…
        PICTURE_CLOCK.store(200, Ordering::Relaxed);
        let r = app.feed_input(b"p");
        assert_eq!(count(&r.queries, REPLAY_FEED), 1, "{:?}", r.queries);
        assert_eq!(count(&r.queries, ARENA_MAP_FEED), 1, "{:?}", r.queries);
        assert_eq!(count(&r.queries, COCKPIT_FEED), 0, "{:?}", r.queries);
        // …but never while that ask is outstanding: `p` pressed again before
        // the answer asks nothing of the document, up to the latch…
        for press in [200, 200 + REPLAY_ASK_LATCH_S - 1] {
            PICTURE_CLOCK.store(press, Ordering::Relaxed);
            let r = app.feed_input(b"p");
            assert_eq!(count(&r.queries, REPLAY_FEED), 0, "{:?}", r.queries);
        }
        // …past which the ask is presumed dropped (a throttled query gets no
        // reply) and `p` asks once more.
        PICTURE_CLOCK.store(200 + REPLAY_ASK_LATCH_S, Ordering::Relaxed);
        let r = app.feed_input(b"p");
        assert_eq!(count(&r.queries, REPLAY_FEED), 1, "{:?}", r.queries);
        let r = app.feed_input(b"p");
        assert_eq!(count(&r.queries, REPLAY_FEED), 0, "{:?}", r.queries);
        // …and, the ground held, the document alone once the answer landed.
        app.apply_event(&replay_ground());
        app.apply_event(&replay_document());
        let r = app.feed_input(b"p");
        assert_eq!(
            r.queries,
            vec![(REPLAY_FEED.to_string(), serde_json::json!({}))]
        );
        app.apply_event(&replay_document());

        // A hello's re-hydrate: the held document is not trusted, and is asked
        // once more — then nothing again while that ask is outstanding.
        let q = app.apply_event(&OutputEvent::Hello {
            proto: 1,
            server: "rustmush test".into(),
            features: vec![],
            panels: arena_manifest().panels,
            asset_pack: None,
        });
        assert_eq!(count(&q, REPLAY_FEED), 1, "{q:?}");
        assert!(app.replay_document(7).is_none(), "the old one is dropped");
        assert_eq!(
            app.active_screen(),
            COCKPIT_SCREEN,
            "the picture stays open"
        );
        assert!(
            app.heal_queries(300_000)
                .iter()
                .all(|(n, _)| n != REPLAY_FEED)
        );
        let q = app.apply_event(&replay_grid());
        assert_eq!(count(&q, REPLAY_FEED), 0, "{q:?}");
    }

    /// What the map pane says while the document is on its way.
    const WAITING_FOR: &str = "Waiting for the replay";

    /// An app with the picture of match 7 open, its document and its ground
    /// held.
    fn picture_app() -> TuiApp {
        let mut app = arena_app();
        app.apply_event(&replay_grid());
        app.apply_event(&replay_document());
        app.apply_event(&replay_ground());
        app
    }

    /// **The picture's keys** (16b cut I.2): `,` and `.` step and stop at the
    /// ends, `u` walks the roster and wraps, `x` closes — both feeds forgotten,
    /// the match dismissed, the viewer back on the scene, the tab gone. The
    /// cockpit's own keys are not dispatched under the picture's legend, and
    /// the picture's are not under a seat's.
    #[test]
    fn i2_the_picture_steps_focuses_and_closes_on_its_own_keys() {
        let mut app = picture_app();
        let at = |app: &TuiApp| app.picture().map(|p| (p.at, p.focus));
        assert_eq!(at(&app), Some((1, 0)));
        app.feed_input(b".");
        assert_eq!(at(&app), Some((2, 0)));
        app.feed_input(b".");
        assert_eq!(at(&app), Some((2, 0)), "the last keyframe is the last");
        app.feed_input(b",,,");
        assert_eq!(at(&app), Some((0, 0)), "and the first the first");
        app.feed_input(b"u");
        assert_eq!(at(&app), Some((0, 1)));
        app.feed_input(b"uuu");
        assert_eq!(at(&app), Some((0, 0)), "four units: the focus wraps");
        // The cockpit's `k` (lock) and `c` (a read verb) do nothing here.
        let r = app.feed_input(b"k");
        assert_eq!(
            app.mode(),
            Mode::Nav,
            "no `lock ` prefill under the picture"
        );
        assert!(r.submit.is_empty() && r.queries.is_empty());
        let r = app.feed_input(b"c");
        assert!(r.submit.is_empty(), "no `contacts` under the picture");

        let r = app.feed_input(b"x");
        assert!(
            r.submit.is_empty() && r.queries.is_empty(),
            "`x` sends nothing"
        );
        assert_eq!(app.picture(), None);
        assert!(app.dismissed(7));
        assert_eq!(app.active_screen(), ScreenId(1), "back on the scene");
        assert!(app.panels().get(REPLAY_FEED).is_none());
        assert!(app.panels().get(ARENA_MAP_FEED).is_none());
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("0 cockpit"), "the tab went:\n{text}");
        app.feed_input(b"0");
        assert_eq!(app.active_screen(), ScreenId(1), "and `0` is inert");

        // Seated, the picture's keys are nobody's: the cockpit's own table binds
        // none of the four, so each is an UNBOUND key — `screen_key` clears the
        // redraw for exactly that, and for nothing a table dispatched.
        let mut seated = arena_app();
        seated.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert_eq!(seated.active_screen(), COCKPIT_SCREEN);
        for key in [b",", b".", b"u", b"x"] {
            let r = seated.feed_input(key);
            assert!(!r.redraw, "{key:?} was dispatched under a seat");
            assert!(r.submit.is_empty() && r.queries.is_empty(), "{key:?}");
        }
        assert_eq!(seated.picture(), None);
        assert_eq!(seated.active_screen(), COCKPIT_SCREEN, "`x` closed nothing");
        let text = super::super::frame_text(&mut seated, 120, 34);
        assert!(
            !text.contains(", prev") && !text.contains("x close"),
            "the seat's legend is the cockpit's:\n{text}"
        );
        seated.feed_input(b"k");
        assert_eq!(
            seated.mode(),
            Mode::Input,
            "the seat's `k` prefills `lock `"
        );
        assert_eq!(seated.input_text(), "lock ");
    }

    /// **A seat wins** (16b cut I.2): a seated pilot who types `SIM REPLAY`
    /// keeps the cockpit (the grid is stored and opens nothing), and a seated
    /// frame arriving while a replay is open closes the replay and opens the
    /// cockpit.
    #[test]
    fn i2_a_seat_keeps_the_cockpit_and_closes_an_open_picture() {
        let mut seated = arena_app();
        seated.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        seated.feed_input(b"1");
        let q = seated.apply_event(&replay_grid());
        assert!(q.is_empty(), "{q:?}");
        assert_eq!(seated.picture(), None);
        assert_eq!(seated.active_screen(), ScreenId(1), "nothing opened");
        assert!(
            seated.panels().get(REPLAY_FEED).is_some(),
            "the grid is stored"
        );

        let mut app = picture_app();
        app.feed_input(b"1");
        let mut frame = arena_json(COCKPIT_FIXTURE);
        frame["match"] = serde_json::json!(8);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, frame));
        assert_eq!(app.picture(), None, "the seat closed the replay");
        assert!(app.dismissed(7));
        assert!(app.panels().get(REPLAY_FEED).is_none());
        assert_eq!(app.active_screen(), COCKPIT_SCREEN, "the cockpit opened");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(
            text.contains("Callsign RA"),
            "the cockpit, not the replay:\n{text}"
        );
        assert!(!text.contains("Both sides shown"), "{text}");

        // Doc 21 cut G.12b: on a terminal that shows pictures the replay's
        // layout is not the cockpit's picture, and the seat that closes the
        // replay leaves screen 0 drawing the picture.
        let mut shown = picture_app();
        shown.pixel_probe_sent();
        shown.feed_input(b"\x1b_Gi=31;OK\x1b\\\x1b[?62;22c");
        assert!(
            !shown.pixel_active(),
            "the replay's layout draws no cockpit"
        );
        shown.feed_input(b"1");
        let mut frame = arena_json(COCKPIT_FIXTURE);
        frame["match"] = serde_json::json!(8);
        shown.apply_event(&arena_keyframe(COCKPIT_FEED, frame));
        shown.pixel_sync();
        assert_eq!(shown.picture(), None, "the seat closed the replay");
        assert_eq!(shown.active_screen(), COCKPIT_SCREEN);
        assert!(shown.pixel_active() && shown.pixel_kind() == PictureKind::Cockpit);
    }

    /// **A cleared cockpit keeps an open replay** (16b cut I.2): the viewer's
    /// own `arena.cockpit` ask — screen 0's `on_enter` — is answered the
    /// cleared frame, which used to drop the ground unconditionally. Now the
    /// picture, its tab and its ground stay; a map of ANOTHER match, arriving
    /// while the picture is open, is dropped rather than drawn.
    #[test]
    fn i2_a_cleared_cockpit_keeps_the_replay_and_its_ground() {
        let mut app = picture_app();
        app.apply_event(&cockpit_cleared());
        assert!(app.picture().is_some());
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert!(app.holds_the_ground(7), "the picture's ground stayed");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("Both sides shown"), "{text}");

        let mut other = arena_json(ARENA_MAP_FIXTURE);
        other["match"] = serde_json::json!(9);
        app.apply_event(&arena_keyframe(ARENA_MAP_FEED, other));
        assert!(
            app.panels().get(ARENA_MAP_FEED).is_none(),
            "another match's ground is dropped"
        );
        // …and a cleared frame with the picture's ground NOT held forgets
        // whatever map there is, as before.
        let mut bare = arena_app();
        bare.apply_event(&replay_ground());
        bare.apply_event(&cockpit_cleared());
        assert!(bare.panels().get(ARENA_MAP_FEED).is_none());
    }

    /// **`available: false` closes the picture** (16b cut I.2): the viewer left
    /// the centre, or a server-half restart took the cursor — the picture ends
    /// and its match is dismissed, instead of a re-ask.
    #[test]
    fn i2_an_unavailable_answer_closes_the_picture_and_dismisses_the_match() {
        let mut app = picture_app();
        let q = app.apply_event(&replay_unavailable());
        assert!(q.is_empty(), "no re-ask: {q:?}");
        assert_eq!(app.picture(), None);
        assert!(app.dismissed(7));
        assert_eq!(app.active_screen(), ScreenId(1));
        assert!(app.panels().get(REPLAY_FEED).is_none());
        // With nothing open it is nothing at all.
        let mut idle = arena_app();
        idle.apply_event(&replay_unavailable());
        assert_eq!(idle.picture(), None);
        assert!(!idle.dismissed(7));
    }

    /// **A closed picture stays closed** (16b cut I.2) until a grid of its
    /// match arrives: a late document or ground of it is dropped and opens
    /// nothing — because no picture is open, NOT because of the `dismissed`
    /// mark, which gates nothing over SSH (no grid is ever replayed to an SSH
    /// sink, so every grid is a fresh push; the web pins the replayed-grid half
    /// on the envelope seq) — and a fresh `SIM REPLAY`'s grid clears the mark,
    /// opens the screen again and asks again.
    #[test]
    fn i2_a_dismissed_match_reopens_only_on_a_fresh_grid() {
        let mut app = picture_app();
        app.feed_input(b"x");
        assert!(app.dismissed(7));
        let q = app.apply_event(&replay_document());
        assert!(q.is_empty());
        assert_eq!(app.picture(), None, "a late document opens nothing");
        assert!(app.panels().get(REPLAY_FEED).is_none(), "and is not kept");
        app.apply_event(&replay_ground());
        assert_eq!(app.picture(), None);
        assert_eq!(app.active_screen(), ScreenId(1));

        let q = app.apply_event(&replay_grid());
        assert!(!app.dismissed(7), "a fresh grid clears the mark");
        assert_eq!(app.picture().map(|p| p.match_id), Some(7));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN, "and opens screen 0");
        assert_eq!(count(&q, REPLAY_FEED), 1, "{q:?}");
    }

    /// **`Enter` on a contacts row moves the focus** (16b cut I.2) — a client
    /// action: the box does not open and nothing is sent.
    #[test]
    fn i2_enter_on_a_contacts_row_moves_the_focus() {
        let mut app = picture_app();
        // Focus order: map, status, damage, weapons, contacts, notices.
        app.feed_input(b"\t\t\t\t");
        assert_eq!(app.focused_pane(), Some(PaneId("contacts")));
        // The rows: RA, RB, BA, BB — down twice is BA.
        app.feed_input(b"\x1b[B\x1b[B");
        let r = app.feed_input(b"\r");
        assert_eq!(app.mode(), Mode::Nav, "the box stays shut");
        assert!(r.submit.is_empty() && r.queries.is_empty());
        assert_eq!(app.picture().map(|p| p.focus), Some(2), "BA is the focus");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("Focus BA"), "{text}");
        // Off the contacts pane `Enter` opens the box as ever.
        app.feed_input(b"\t");
        app.feed_input(b"\r");
        assert_eq!(app.mode(), Mode::Input);
    }

    // -----------------------------------------------------------------------
    // 16b cut I.4 — the live picture on screen 0 (16c N10)
    // -----------------------------------------------------------------------

    /// One `arena.observer` picture of `match_id` on the fixtures' yard.
    fn live_picture(match_id: i64) -> OutputEvent {
        arena_keyframe(
            OBSERVER_FEED,
            serde_json::json!({
                "schema": { "id": OBSERVER_FEED, "version": 1, "retain": "latest" },
                "match": match_id, "now_ms": 90_000, "clock": "1:30", "tempo": "engaged",
                "floor_ms": null, "cell_cm": 1_000, "width": 96, "height": 64,
                "in_flight": 2,
                "units": [
                    ["RA", "R", 6, 4, 90, 301, "pm"],
                    ["RB", "R", 2, 9, 0, 303, "p"],
                    ["BA", "B", 36, 14, 270, 302, "ph"],
                    ["BB", "B", 14, 7, 225, 304, "w"],
                ],
            }),
        )
    }

    /// `watching: false`.
    fn live_cleared() -> OutputEvent {
        arena_keyframe(
            OBSERVER_FEED,
            serde_json::json!({
                "schema": { "id": OBSERVER_FEED, "version": 1, "retain": "latest" },
                "watching": false,
            }),
        )
    }

    /// An app watching match 7 live, the ground held.
    fn live_app() -> TuiApp {
        let mut app = arena_app();
        app.apply_event(&live_picture(7));
        app.apply_event(&replay_ground());
        app
    }

    /// **The live picture opens screen 0** (16b cut I.4): the first picture
    /// opens a LIVE picture of its match with no seat — the tab appears — and
    /// asks the ground and nothing else: no document, and never the picture
    /// itself, which is pushed.
    #[test]
    fn i4_a_live_picture_opens_screen_zero_and_asks_only_the_ground() {
        let mut app = arena_app();
        let q = app.apply_event(&live_picture(7));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert_eq!(
            app.picture(),
            Some(Picture {
                match_id: 7,
                at: 0,
                focus: 0,
                live: true
            })
        );
        assert_eq!(count(&q, ARENA_MAP_FEED), 1, "{q:?}");
        assert_eq!(count(&q, REPLAY_FEED), 0, "{q:?}");
        assert_eq!(count(&q, OBSERVER_FEED), 0, "{q:?}");
        // A later picture replaces what is drawn and asks nothing.
        app.apply_event(&replay_ground());
        let q = app.apply_event(&live_picture(7));
        assert!(q.is_empty(), "{q:?}");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("0 cockpit"), "{text}");
        assert!(text.contains("Watching 7 \u{2014} 1:30 (live)"), "{text}");
    }

    /// **Nothing steps a live picture, and only the server closes it** (16b
    /// cut I.4): `,` `.` and `x` are unbound (nothing happens, nothing is
    /// sent) and out of the legend; `u` walks the units; `p` asks the picture
    /// again and never the replay.
    #[test]
    fn i4_x_and_the_steps_are_inert_on_a_live_picture() {
        let mut app = live_app();
        for key in [b",", b".", b"x"] {
            let r = app.feed_input(key);
            assert!(!r.redraw, "{key:?} is bound on a live picture");
            assert!(r.submit.is_empty() && r.queries.is_empty(), "{key:?}");
        }
        assert_eq!(app.picture().map(|p| (p.live, p.at)), Some((true, 0)));
        assert_eq!(app.active_screen(), COCKPIT_SCREEN, "`x` closed nothing");
        app.feed_input(b"u");
        assert_eq!(app.picture().map(|p| p.focus), Some(1));
        app.feed_input(b"uuu");
        assert_eq!(app.picture().map(|p| p.focus), Some(0), "four units wrap");
        let r = app.feed_input(b"p");
        assert_eq!(count(&r.queries, OBSERVER_FEED), 1, "{:?}", r.queries);
        assert_eq!(count(&r.queries, REPLAY_FEED), 0, "{:?}", r.queries);
        let text = super::super::frame_text(&mut app, 120, 34);
        let legend = text.lines().last().unwrap_or_default();
        assert_eq!(
            legend, "u focus \u{b7} p pull \u{b7} Enter type \u{b7} ? help",
            "{text}"
        );
    }

    /// **`watching: false` closes a live picture** (16b cut I.4) and marks its
    /// match dismissed — the viewer back on the scene, the tab gone, the feed
    /// forgotten — and leaves a replay alone; a fresh picture opens again.
    #[test]
    fn i4_watching_false_closes_the_live_picture_and_dismisses_it() {
        let mut app = live_app();
        let q = app.apply_event(&live_cleared());
        assert!(q.is_empty(), "{q:?}");
        assert_eq!(app.picture(), None);
        assert!(app.dismissed(7));
        assert_eq!(app.active_screen(), ScreenId(1));
        assert!(app.panels().get(OBSERVER_FEED).is_none());
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(!text.contains("0 cockpit"), "{text}");
        // A watch again: the mark clears and the picture opens.
        app.apply_event(&live_picture(7));
        assert!(!app.dismissed(7));
        assert_eq!(app.picture().map(|p| p.live), Some(true));

        let mut replay = picture_app();
        replay.apply_event(&live_cleared());
        assert_eq!(
            replay.picture().map(|p| (p.match_id, p.live)),
            Some((7, false)),
            "a replay is not the watch's to close"
        );
    }

    /// **A live picture closes an open replay** (16b cut I.4): the first live
    /// keyframe replaces the picture — the replay's document and ground are
    /// forgotten and its match dismissed — and the live match's ground is
    /// asked.
    #[test]
    fn i4_a_live_keyframe_closes_an_open_replay() {
        let mut app = picture_app();
        let q = app.apply_event(&live_picture(12));
        assert_eq!(
            app.picture(),
            Some(Picture {
                match_id: 12,
                at: 0,
                focus: 0,
                live: true
            })
        );
        assert!(app.dismissed(7));
        assert!(app.panels().get(REPLAY_FEED).is_none());
        assert!(!app.holds_the_ground(7));
        assert_eq!(count(&q, ARENA_MAP_FEED), 1, "{q:?}");
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
    }

    /// The clock the live heal test drives (one test touches it).
    static LIVE_CLOCK: AtomicI64 = AtomicI64::new(0);

    fn live_clock() -> i64 {
        LIVE_CLOCK.load(Ordering::Relaxed)
    }

    /// **The heal re-asks a quiet live picture** (16b cut I.4): nothing while
    /// pictures arrive — at a `Quiet` pulse's five seconds or under the longest
    /// staff floor's ten included; once [`LIVE_STALE_S`] pass without one, the
    /// timer asks `arena.observer` — at most once per [`LIVE_STALE_S`] — and a
    /// hello asks it at once. The answer `watching: false` closes the picture.
    #[test]
    fn i4_the_heal_re_asks_a_quiet_live_picture() {
        LIVE_CLOCK.store(100, Ordering::Relaxed);
        let mut app = arena_app();
        app.set_clock(live_clock);
        app.apply_event(&live_picture(7));
        app.apply_event(&replay_ground());
        assert!(
            app.heal_queries(104).is_empty(),
            "a fresh picture is not asked"
        );
        // A healthy watch at `Quiet`: a picture every five seconds is never
        // asked for, whatever second the pump's tick lands on.
        for at in [105, 110] {
            LIVE_CLOCK.store(at, Ordering::Relaxed);
            app.apply_event(&live_picture(7));
            for tick in at..at + 5 {
                assert_eq!(count(&app.heal_queries(tick), OBSERVER_FEED), 0, "{tick}");
            }
        }
        // Nor under the longest staff floor (10 s between pictures).
        const { assert!(LIVE_STALE_S > 10 + 4, "a floor and a tick") };
        assert_eq!(count(&app.heal_queries(120), OBSERVER_FEED), 0);
        let stale = 110 + LIVE_STALE_S;
        assert_eq!(count(&app.heal_queries(stale - 1), OBSERVER_FEED), 0);
        let q = app.heal_queries(stale);
        assert_eq!(count(&q, OBSERVER_FEED), 1, "{q:?}");
        assert_eq!(
            count(&app.heal_queries(stale + 2), OBSERVER_FEED),
            0,
            "latched"
        );
        assert_eq!(
            count(&app.heal_queries(stale + LIVE_STALE_S), OBSERVER_FEED),
            1,
            "aged"
        );
        // A picture resets the clock.
        let back = stale + LIVE_STALE_S + 1;
        LIVE_CLOCK.store(back, Ordering::Relaxed);
        app.apply_event(&live_picture(7));
        assert_eq!(
            count(&app.heal_queries(back + LIVE_STALE_S - 1), OBSERVER_FEED),
            0
        );
        // A hello asks at once.
        let q = app.apply_event(&OutputEvent::Hello {
            proto: 1,
            server: "rustmush".into(),
            features: vec![],
            panels: vec![],
            asset_pack: None,
        });
        assert_eq!(count(&q, OBSERVER_FEED), 1, "{q:?}");
        assert_eq!(count(&q, REPLAY_FEED), 0, "{q:?}");
        // After a server-half restart the answer closes the picture.
        app.apply_event(&live_cleared());
        assert_eq!(app.picture(), None);
        assert!(app.heal_queries(back + 3 * LIVE_STALE_S).is_empty());
    }

    /// **`Enter` on a live contacts row moves the focus** (16b cut I.4).
    #[test]
    fn i4_enter_on_a_live_contacts_row_moves_the_focus() {
        let mut app = live_app();
        app.feed_input(b"\t\t\t\t");
        assert_eq!(app.focused_pane(), Some(PaneId("contacts")));
        app.feed_input(b"\x1b[B\x1b[B");
        let r = app.feed_input(b"\r");
        assert_eq!(app.mode(), Mode::Nav);
        assert!(r.submit.is_empty() && r.queries.is_empty());
        assert_eq!(app.picture().map(|p| p.focus), Some(2), "BA is the focus");
    }

    // ---- doc 21 cut G.12b: screen 0 draws the picture ---------------------------

    /// A seated app on a terminal that answered kitty: screen 0 draws the
    /// picture on its own. `edit` touches the fixture frame first.
    fn flying_app(edit: impl FnOnce(&mut Value)) -> TuiApp {
        let mut app = arena_app();
        app.pixel_probe_sent();
        app.feed_input(b"\x1b_Gi=31;OK\x1b\\\x1b[?62;22c");
        let mut frame = arena_json(COCKPIT_FIXTURE);
        edit(&mut frame);
        app.apply_event(&arena_keyframe(COCKPIT_FEED, frame));
        app.pixel_sync();
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert!(app.pixel_active(), "the seat on screen 0 draws the picture");
        assert_eq!(app.pixel_kind(), PictureKind::Cockpit);
        app
    }

    /// **Every flight key sends the line a pilot would type** (§7.3): `w`
    /// from rest a tenth of the top speed (the HUD shows it), `x` all stop,
    /// `a` a heading, `q` and `v` nothing, `f` the verb for the frame's
    /// gate, `g` the volley, `t` the next contact.
    #[test]
    fn g12b_the_flight_keys_send_their_lines() {
        // G.12a's fixture names the line tank's ceilings; dropped here so the
        // step is a tenth of the default 60.
        let mut app = flying_app(|f| {
            f["speed_kph"] = 0.into();
            if let Some(frame) = f.as_object_mut() {
                frame.remove("max_speed_kph");
                frame.remove("reverse_kph");
            }
        });
        assert_eq!(app.feed_input(b"w").submit, ["SPEED 6 QUIET"]);
        let text = super::super::frame_text(&mut app, 120, 40);
        assert!(text.contains("spd 0→6"), "{text}");
        assert!(text.contains("w/s:speed"), "the legend: {text}");
        let r = app.feed_input(b"a");
        assert!(r.submit.len() == 1 && r.submit[0].starts_with("HEADING "));
        assert!(app.feed_input(b"q").submit.is_empty(), "a look is no order");
        assert!(app.feed_input(b"v").submit.is_empty(), "nor is the camera");
        assert!(super::super::frame_text(&mut app, 120, 40).contains("PIXEL OVERHEAD"));
        assert_eq!(app.feed_input(b"f").submit, ["FIRE HOLD"]);
        assert_eq!(app.feed_input(b"g").submit, ["FIRE ALL"]);
        assert_eq!(app.feed_input(b"t").submit, ["LOCK X3"]);
        assert_eq!(app.feed_input(b"T").submit, ["LOCK BA"]);
        let stop = app.feed_input(b"x").submit;
        assert!(stop.contains(&"SPEED 0 QUIET".to_string()), "{stop:?}");
        // `f` under a frame that says weapons hold sends the other verb.
        let mut held = flying_app(|f| f["weapons_free"] = false.into());
        let text = super::super::frame_text(&mut held, 120, 40);
        assert!(
            text.contains("weapons HOLD") && text.contains("f:free"),
            "{text}"
        );
        assert_eq!(held.feed_input(b"f").submit, ["FIRE FREE"]);
        assert!(super::super::frame_text(&mut held, 120, 40).contains("weapons free"));
        // The letters that are the text cockpit's own bindings act on nothing
        // under the picture: `k` prefills no `lock `.
        let r = held.feed_input(b"k");
        assert!(r.submit.is_empty() && held.mode() == Mode::Nav);
    }

    /// B-115 (Q-53-14): the question a fire key asks at a neutral lock is on the screen the
    /// pilot looks at, under the picture.
    #[test]
    fn b115_the_fire_question_is_shown_under_the_picture() {
        let mut app = flying_app(|f| {
            f["lock_designator"] = "BA".into();
            for c in f["contacts"].as_array_mut().expect("contacts") {
                if c["designator"] == "BA" {
                    c["relation"] = "neutral".into();
                }
            }
        });
        // The terminal reports held letters, so a second `g` is a second press.
        for keys in ["\x1b[?0u", "p", "p", "\x1b[?15u"] {
            app.feed_input(keys.as_bytes());
            app.pixel_sync();
        }
        assert!(app.pixel_active() && app.pixel.letters_held());
        assert!(app.feed_input(b"g").submit.is_empty());
        let text = super::super::frame_text(&mut app, 120, 40);
        assert!(text.contains("BA is neutral. Press a"), "{text}");
        assert_eq!(app.feed_input(b"g").submit, ["FIRE ALL"]);
    }

    /// **The global keys pass through the picture** (§7.3): `^G` does
    /// nothing on screen 0; `?` and `^K` open the help and the palette over
    /// the text cockpit, and the picture comes back when they close; `"`
    /// opens the chat line over the picture; `F1` prefills `ORDER ALL `;
    /// `^]` detaches.
    #[test]
    fn g12b_the_global_keys_pass_through_the_picture() {
        let mut app = flying_app(|_| {});
        let r = app.feed_input(b"\x07");
        assert!(!r.redraw && app.pixel_active(), "^G is not the cockpit's");
        app.feed_input(b"?");
        assert!(app.help_open() && !app.pixel_active());
        app.feed_input(b"\x1b");
        assert!(!app.help_open() && app.pixel_active());
        app.feed_input(b"\x0b");
        assert!(app.palette_open() && !app.pixel_active());
        app.feed_input(b"\x1b");
        app.feed_input(b"\x1b");
        assert!(app.pixel_active() && app.mode() == Mode::Nav);
        app.feed_input(b"\"");
        assert!(app.pixel_active() && app.mode() == Mode::Input);
        assert_eq!(app.input_text(), "\"");
        app.feed_input(b"\x1b");
        app.feed_input(b"\x1bOP");
        assert_eq!(
            (app.mode(), app.input_text()),
            (Mode::Input, "ORDER ALL ".to_string())
        );
        assert!(app.pixel_active(), "the chat line opens over the picture");
        app.feed_input(b"\x1b");
        assert_eq!(app.mode(), Mode::Nav);
        assert!(app.feed_input(b"\x1d").detach);
    }

    /// **`1` then `0`** (§7.3): the picture hides on screen 1 — a turn in
    /// progress stopped with the key — and comes back on `0` with the camera
    /// as it was; `p` is the text cockpit, whose legend names `p` as the
    /// picture's and not the pull.
    #[test]
    fn g12b_one_then_zero_returns_the_picture_and_p_toggles_it() {
        let mut app = flying_app(|_| {});
        app.feed_input(b"v");
        let r = app.feed_input(b"d");
        assert!(
            r.submit.len() == 1 && r.submit[0].starts_with("HEADING "),
            "{:?}",
            r.submit
        );
        assert_eq!(app.pixel_turning(), 1);
        let r = app.feed_input(b"1");
        assert_eq!(app.active_screen(), ScreenId(1));
        assert!(!app.pixel_active());
        // Stopped: and a turn that short is a tap, whose one degree the press
        // ordered, so the stop need add no line.
        assert_eq!(app.pixel_turning(), 0);
        assert!(
            r.submit.len() <= 1 && r.submit.iter().all(|l| l.starts_with("HEADING ")),
            "{:?}",
            r.submit
        );
        let r = app.feed_input(b"0");
        assert!(app.pixel_active() && r.submit.is_empty());
        assert!(super::super::frame_text(&mut app, 120, 40).contains("PIXEL OVERHEAD"));
        let r = app.feed_input(b"p");
        assert!(!app.pixel_active());
        assert!(r.queries.is_empty(), "the picture's `p` is no pull");
        let text = super::super::frame_text(&mut app, 120, 34);
        assert!(text.contains("p picture"), "{text}");
        app.feed_input(b"p");
        assert!(app.pixel_active());
        // Below the floor no screen is drawn, and no picture.
        let mut narrow = app.caps();
        narrow.width = 100;
        app.set_caps(narrow);
        app.pixel_sync();
        assert!(!app.pixel_active());
        // A terminal with no pictures keeps `p` the pull.
        let mut plain = arena_app();
        plain.apply_event(&arena_keyframe(COCKPIT_FEED, arena_json(COCKPIT_FIXTURE)));
        assert!(!plain.pixel_active());
        let r = plain.feed_input(b"p");
        assert!(!r.queries.is_empty(), "pull");
    }

    // ---- 17g cut C3b: the legal-actions panel's typed submit -------------

    /// A 64-character projected offer (digits and the letters a to f).
    const OFFER: &str = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    /// A second offer, with targets.
    const AIMED: &str = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
    /// A third offer, taking no inputs.
    const PLAIN: &str = "1111111111111111222222222222222233333333333333334444444444444444";

    /// A `legal.actions` keyframe at `sequence`: `brace` on oneself with a
    /// boolean and an integer, `aim` with a target, `wait` with no inputs.
    fn c3b_actions(sequence: u64) -> OutputEvent {
        OutputEvent::View(
            mush_proto::ViewEnvelope::keyframe(
                "legal.actions",
                1,
                7,
                sequence,
                serde_json::json!([
                    {
                        "offer": OFFER,
                        "subject": { "kind": "self_actor" },
                        "targets": { "kind": "none" },
                        "parameters": [
                            { "id": "rounds", "required": true,
                              "kind": { "kind": "integer", "minimum": 1, "maximum": 3 } },
                            { "id": "steady", "required": true, "kind": { "kind": "boolean" } }
                        ],
                        "required_channels": [],
                        "expires": null,
                        "presentation": { "verb": "brace", "label": "Brace", "help": "Adopt a braced stance." }
                    },
                    {
                        "offer": AIMED,
                        "subject": { "kind": "self_actor" },
                        "targets": { "kind": "one", "candidates": [] },
                        "parameters": [],
                        "presentation": { "verb": "aim", "label": "Aim", "help": "" }
                    },
                    {
                        "offer": PLAIN,
                        "subject": { "kind": "self_actor" },
                        "targets": { "kind": "none" },
                        "parameters": [],
                        "presentation": { "verb": "wait", "label": "Wait", "help": "" }
                    }
                ]),
            )
            .expect("a valid keyframe"),
        )
    }

    fn c3b_key(app: &mut TuiApp, key: Key) -> InputResult {
        let mut r = InputResult::default();
        app.handle_key(key, &mut r);
        r
    }

    /// **17g cut C3b** (the C3 plan §5): on screen 7, `a` opens the highlighted
    /// offer's parameter form — one control per declared parameter — whose rows
    /// paint neither the offer token nor `+act`, while the actions pane beside
    /// it still lists `+act <verb>` rows; Enter sends exactly one
    /// `LegalActionRequest::SubmitSelf` with the row's offer and the typed
    /// values, under an id in the desk's range. `A` prefills `+act <verb>` as
    /// `a` used to. An offer with a target opens no form and says `+act`; on
    /// the scene screen `a` reads the actions pane while the scrollback has the
    /// focus.
    #[test]
    fn actions_panel_a_opens_a_form_and_enter_submits_self_without_act_text() {
        use super::super::market::FIRST_ID;
        use mush_proto::{
            InvokeRequest, LegalActionParameters, LegalActionRequest, LegalActionScalar,
            MAX_VIEW_WIRE_INTEGER,
        };
        let mut app = app();
        app.apply_event(&c3b_actions(1));
        let _ = app.feed_input(b"7");
        let r = c3b_key(&mut app, Key::Char('a'));
        assert!(
            r.invokes.is_empty() && r.submit.is_empty(),
            "a bare key sends nothing"
        );
        let (title, rows) = app.market.form_lines().expect("the parameter form");
        assert_eq!(title, "Brace");
        let form = rows.join("\n");
        assert!(form.contains("rounds") && form.contains("steady"), "{form}");
        assert!(!form.contains(OFFER) && !form.contains("+act"), "{form}");
        let frame = super::super::frame_text(&mut app, 120, 34);
        assert!(
            frame.contains("+act brace"),
            "the pane keeps its rows:\n{frame}"
        );
        mush_contract_tests::assert_projection_text_clean("TUI action form", &frame, &[OFFER]);
        // Typing: `2` for the integer, then Yes for the boolean; Enter submits.
        assert!(c3b_key(&mut app, Key::Char('2')).invokes.is_empty());
        assert!(c3b_key(&mut app, Key::Tab).invokes.is_empty());
        assert!(c3b_key(&mut app, Key::Right).invokes.is_empty());
        let r = c3b_key(&mut app, Key::Enter);
        assert!(r.submit.is_empty(), "no command text: {:?}", r.submit);
        let [
            (id, InvokeRequest::LegalAction(LegalActionRequest::SubmitSelf { offer, parameters })),
        ] = r.invokes.as_slice()
        else {
            panic!("one typed submission: {:?}", r.invokes);
        };
        assert!((FIRST_ID..=MAX_VIEW_WIRE_INTEGER).contains(id), "{id}");
        assert_eq!(offer.as_str(), OFFER);
        let expected = LegalActionParameters::new(
            [
                (
                    "rounds".to_owned(),
                    LegalActionScalar::Integer {
                        value: mush_proto::LegalActionInteger::new("2".into()).expect("canonical"),
                    },
                ),
                (
                    "steady".to_owned(),
                    LegalActionScalar::Boolean { value: true },
                ),
            ]
            .into_iter()
            .collect(),
        )
        .expect("bounded");
        assert_eq!(parameters, &expected);
        assert!(!app.market.form_open(), "the form closes on send");
        // `A` is the old prefill.
        let r = app.feed_input(b"A");
        assert!(r.submit.is_empty() && r.invokes.is_empty());
        assert_eq!(app.line.text(), "+act brace");
        let _ = app.feed_input(b"\x1b");
        // The aimed offer: no form, the `+act` sentence.
        let _ = c3b_key(&mut app, Key::Down);
        let r = c3b_key(&mut app, Key::Char('a'));
        assert!(r.invokes.is_empty());
        assert!(!app.market.form_open());
        assert_eq!(
            app.market.action_status(),
            "This action needs a target; use +act."
        );
        // The next form does not take that sentence as its own (the C3b
        // review): `wait`'s form paints no `+act`, while the status line keeps
        // the older sentence.
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Char('a'));
        let (title, rows) = app.market.form_lines().expect("the wait form");
        assert_eq!(title, "Wait");
        let form = rows.join("\n");
        assert!(
            !form.contains("+act") && !form.contains("needs a target"),
            "{form}"
        );
        assert_eq!(
            app.market.action_status(),
            "This action needs a target; use +act."
        );
        let _ = c3b_key(&mut app, Key::Esc);
        // A required input left empty refuses with the web's sentence and sends
        // nothing.
        let mut fresh = self::app();
        fresh.apply_event(&c3b_actions(1));
        let _ = fresh.feed_input(b"7");
        let _ = c3b_key(&mut fresh, Key::Char('a'));
        let r = c3b_key(&mut fresh, Key::Enter);
        assert!(r.invokes.is_empty());
        assert_eq!(fresh.market.action_status(), "Enter rounds.");
        assert!(
            fresh.market.form_open(),
            "a refused form stays for correction"
        );
        // The scene screen: the scrollback has the focus, `a` reads the
        // actions pane.
        let mut scene = self::app();
        scene.apply_event(&c3b_actions(1));
        let r = c3b_key(&mut scene, Key::Char('a'));
        assert!(r.invokes.is_empty());
        assert_eq!(
            scene.market.form_lines().map(|(title, _)| title).as_deref(),
            Some("Brace")
        );
    }

    /// **17g cut C3b** (the C3 plan §5): each `LegalActionResponse` state
    /// shows the web's sentence verbatim; after `queued`, `owned`, `pending`,
    /// `unavailable`, `unknown` or `expired` a second `a` on the offer opens no
    /// form and repeats the sentence until a `legal.actions` keyframe replaces
    /// the view; `committed`, `rejected`, `invalid` and `busy` unblock at once;
    /// an answer on an id the desk never drew is ignored.
    #[test]
    fn legal_action_replies_use_the_web_sentences_and_block_until_resolved() {
        use mush_proto::{ActionStatusId, InvokeResult, LegalActionResponse, ProjectedCommitToken};
        let reference = || {
            ActionStatusId::new("k5:toy:brace:0000000000000007:01010101010101010101010101010101")
                .expect("a status id")
        };
        let commit =
            || ProjectedCommitToken::new("cdcdcdcdcdcdcdcdcdcdcdcdcdcdcdcd").expect("a token");
        let cases: Vec<(LegalActionResponse, &str, bool)> = vec![
            (
                LegalActionResponse::Committed {
                    reference: reference(),
                    commit: commit(),
                },
                "Action committed.",
                false,
            ),
            (
                LegalActionResponse::Owned {
                    reference: reference(),
                },
                "Transaction accepted. Check its status for completion.",
                true,
            ),
            (
                LegalActionResponse::Pending {
                    reference: reference(),
                },
                "Transaction is still pending.",
                true,
            ),
            (
                LegalActionResponse::Queued {},
                "Submission queued. Wait for a transaction result before submitting again.",
                true,
            ),
            (
                LegalActionResponse::Unavailable { reference: None },
                "Completion is unavailable. This does not mean the action failed.",
                true,
            ),
            (
                LegalActionResponse::Unknown {},
                "No accessible transaction was found. This does not prove the action failed.",
                true,
            ),
            (
                LegalActionResponse::Expired {},
                "The transaction reference expired. Check your current state before taking another action.",
                true,
            ),
            (
                LegalActionResponse::Busy {},
                "The server is busy. Try again later.",
                false,
            ),
            (
                LegalActionResponse::Rejected {},
                "The offer was refused. Refresh available actions.",
                false,
            ),
            (
                LegalActionResponse::Invalid {},
                "The inputs were refused. Check them and refresh available actions.",
                false,
            ),
        ];
        let mut app = app();
        let _ = app.feed_input(b"7");
        let mut sequence = 1;
        app.apply_event(&c3b_actions(sequence));
        // The third offer, `wait`, takes no inputs.
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Down);
        for (response, sentence, blocks) in cases {
            let _ = c3b_key(&mut app, Key::Char('a'));
            assert!(app.market.form_open(), "{sentence}: the offer is open");
            let r = c3b_key(&mut app, Key::Enter);
            let [(id, _)] = r.invokes.as_slice() else {
                panic!("one submission: {:?}", r.invokes);
            };
            let id = *id;
            // While it is in flight the offer is blocked.
            let _ = c3b_key(&mut app, Key::Char('a'));
            assert!(!app.market.form_open(), "{sentence}: in flight");
            assert_eq!(app.market.action_status(), "Waiting for the server...");
            // A foreign id changes nothing.
            app.apply_event(&OutputEvent::InvokeResult {
                id: id + 1_000,
                result: InvokeResult::LegalAction(LegalActionResponse::Committed {
                    reference: reference(),
                    commit: commit(),
                }),
            });
            assert_eq!(app.market.action_status(), "Waiting for the server...");
            // A view replaced while the submission is in flight leaves it
            // blocked: only an answer settles an attempt in flight.
            sequence += 1;
            app.apply_event(&c3b_actions(sequence));
            let _ = c3b_key(&mut app, Key::Char('a'));
            assert!(!app.market.form_open(), "{sentence}: still in flight");
            assert_eq!(app.market.action_status(), "Waiting for the server...");
            let queries = app.apply_event(&OutputEvent::InvokeResult {
                id,
                result: InvokeResult::LegalAction(response),
            });
            assert!(queries.is_empty());
            assert_eq!(app.market.action_status(), sentence);
            let frame = super::super::frame_text(&mut app, 160, 34);
            assert!(frame.contains(sentence), "{sentence}:\n{frame}");
            let r = c3b_key(&mut app, Key::Char('a'));
            assert!(r.invokes.is_empty());
            if blocks {
                assert!(!app.market.form_open(), "{sentence} blocks the offer");
                assert_eq!(app.market.action_status(), sentence);
                // A replaced view unblocks it.
                sequence += 1;
                app.apply_event(&c3b_actions(sequence));
                let _ = c3b_key(&mut app, Key::Char('a'));
                assert!(app.market.form_open(), "{sentence}: the keyframe unblocks");
            } else {
                assert!(app.market.form_open(), "{sentence} unblocks at once");
            }
            let _ = c3b_key(&mut app, Key::Esc);
        }
    }

    /// One listing, `0a1b2c3d`, with nothing of the actor's.
    fn c3b_market() -> OutputEvent {
        OutputEvent::Panel {
            feed: SmolStr::new_static("mind.market"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": { "id": "mind.market", "version": 1 },
                "open": true,
                "notice": null,
                "rows": [{
                    "code": "0a1b2c3d", "name": "Drift Kestrel", "class": "II", "form": "open",
                    "transferable": true, "term_seconds": 2_592_000, "grace_seconds": 604_800,
                    "price_minor": "125000", "price_text": "1250cr", "levy_permille": 50,
                    "venue_permille": 20, "parent_royalty_permille": 0, "derived": false,
                    "terms_line": "One seat for 30 IC days plus 7 days of Grace.",
                    "split_line": "Price 1250cr: Registry 5%, venue 2%, charter owner the rest."
                }],
                "after": null,
                "own": { "quotes": [], "waiting": [] }
            }),
        }
    }

    /// **17g cut C3b** (the C3 plan §2.4: "an unresolved action never blocks
    /// the market"): a submission in flight leaves the market free — a buy
    /// form's Enter sends at once — and a market request in flight leaves the
    /// actions free — another offer submits at once — while the market's own
    /// form keys answer the one-pending sentence; a session boundary forgets
    /// both, so the late answers are ignored and the offer is open again.
    #[test]
    fn an_unresolved_action_never_holds_the_market_and_a_boundary_forgets_both() {
        use mush_proto::{InvokeRequest, InvokeResult, LegalActionResponse};
        let mut app = app();
        app.apply_event(&c3b_actions(1));
        let _ = app.feed_input(b"7");
        // `wait`, submitted and never answered.
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Char('a'));
        let r = c3b_key(&mut app, Key::Enter);
        let [(action_id, InvokeRequest::LegalAction(_))] = r.invokes.as_slice() else {
            panic!("one submission: {:?}", r.invokes);
        };
        let action_id = *action_id;
        // The market: the buy form sends at once.
        let _ = app.feed_input(b"\x1bm");
        assert_eq!(app.active_screen(), MARKET_SCREEN);
        app.apply_event(&c3b_market());
        let _ = app.feed_input(b"b");
        let r = app.feed_input(b"\r");
        let [(market_id, InvokeRequest::Mind(_))] = r.invokes.as_slice() else {
            panic!("one market request: {:?}", r.invokes);
        };
        let market_id = *market_id;
        let _ = app.feed_input(b"\x1b");
        let r = app.feed_input(b"b");
        assert!(r.invokes.is_empty());
        assert_eq!(
            app.market.status(),
            "An operation is pending; wait for its result."
        );
        assert!(!app.market.form_open());
        // The actions: `brace` submits while the market request is out.
        let _ = app.feed_input(b"7");
        let _ = c3b_key(&mut app, Key::Up);
        let _ = c3b_key(&mut app, Key::Up);
        let _ = c3b_key(&mut app, Key::Char('a'));
        assert_eq!(
            app.market.form_lines().map(|(title, _)| title).as_deref(),
            Some("Brace")
        );
        let _ = c3b_key(&mut app, Key::Char('2'));
        let _ = c3b_key(&mut app, Key::Tab);
        let _ = c3b_key(&mut app, Key::Right);
        let r = c3b_key(&mut app, Key::Enter);
        assert!(
            matches!(r.invokes.as_slice(), [(_, InvokeRequest::LegalAction(_))]),
            "{:?}",
            r.invokes
        );
        // A boundary forgets both: the late answers are ignored and `wait`
        // opens again.
        app.apply_event(&OutputEvent::SessionInfo {
            character: ObjRef::new("#9", "Zoe"),
            account: "zoe".into(),
            connections: 1,
        });
        let late = app.apply_event(&OutputEvent::InvokeResult {
            id: action_id,
            result: InvokeResult::LegalAction(LegalActionResponse::Queued {}),
        });
        assert!(late.is_empty());
        assert_eq!(app.market.action_status(), "");
        let _ = app.apply_event(&OutputEvent::InvokeResult {
            id: market_id,
            result: InvokeResult::Mind(mush_proto::MindResponse::Staged {
                line: "LATE".into(),
            }),
        });
        assert_ne!(app.market.status(), "LATE");
        assert!(!app.market.pending());
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Char('a'));
        assert_eq!(
            app.market.form_lines().map(|(title, _)| title).as_deref(),
            Some("Wait"),
            "the offer is open again"
        );
    }

    /// A committed action's receipt (`resolution.outcome`), `commit` its
    /// token: `Brace committed.` on the toy status id.
    fn receipt(commit: &str) -> OutputEvent {
        use mush_proto::{ActionStatusId, ProjectedActionResult};
        let status =
            ActionStatusId::new("k5:toy:brace:0000000000000007:01010101010101010101010101010101")
                .expect("a status id");
        let result = ProjectedActionResult::new("brace", "Brace committed.", serde_json::json!({}))
            .expect("a result");
        OutputEvent::View(
            ProjectedActionReceipt::new(status, commit, Some(result))
                .expect("a receipt")
                .view()
                .expect("its view"),
        )
    }

    /// An empty `mind.holdings` keyframe of the owner section.
    fn holdings_keyframe() -> OutputEvent {
        OutputEvent::Panel {
            feed: SmolStr::new_static("mind.holdings"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": { "id": "mind.holdings", "version": 1 },
                "open": true, "notice": null, "section": "owner", "rows": [], "after": null
            }),
        }
    }

    /// The web's receipt rules (`#routeView`): a receipt is one line, line
    /// mode's `{summary} Transaction: {status}`, printed once by its commit;
    /// a fresh one re-asks the market's two pages while the market is the
    /// screen, never while an ask of them is out, and a replayed one asks
    /// nothing.
    #[test]
    fn a_receipt_prints_once_and_re_asks_the_market_once() {
        let line = "Brace committed. Transaction: \
                    k5:toy:brace:0000000000000007:01010101010101010101010101010101";
        let bodies = |app: &TuiApp| -> Vec<String> {
            app.scrollback
                .iter()
                .map(|e| e.body.iter().map(|s| s.content.as_ref()).collect())
                .collect()
        };
        let count = |app: &TuiApp| bodies(app).iter().filter(|b| *b == line).count();
        let pages = |q: &[(String, Value)]| {
            q.iter()
                .filter(|(n, _)| n == MARKET_FEED || n == HOLDINGS_FEED)
                .count()
        };
        let mut app = app();
        // Off the market: printed, nothing asked.
        let q = app.apply_event(&receipt("0101010101010101010101010101aaaa"));
        assert_eq!(pages(&q), 0);
        assert_eq!(count(&app), 1);
        assert!(
            !bodies(&app).iter().any(|b| b.starts_with("Transaction:")),
            "one line, not two"
        );
        // On the market with its pages answered: a fresh receipt asks both.
        let r = app.feed_input(b"\x1bm");
        assert_eq!(pages(&r.queries), 2, "entering asks the pages");
        assert_eq!(app.active_screen(), MARKET_SCREEN);
        app.apply_event(&c3b_market());
        app.apply_event(&holdings_keyframe());
        let q = app.apply_event(&receipt("0202020202020202020202020202bbbb"));
        assert_eq!(pages(&q), 2, "{q:?}");
        // A second fresh receipt while those asks are out prints, asks nothing.
        let q = app.apply_event(&receipt("0303030303030303030303030303cccc"));
        assert_eq!(pages(&q), 0, "{q:?}");
        assert_eq!(count(&app), 3);
        // Answered, a replay of a receipt already printed is nothing at all.
        app.apply_event(&c3b_market());
        app.apply_event(&holdings_keyframe());
        let q = app.apply_event(&receipt("0202020202020202020202020202bbbb"));
        assert!(q.is_empty(), "{q:?}");
        assert_eq!(count(&app), 3);
    }

    /// Leaving the market and coming back keeps the page it was on, as the
    /// web's desk does; `[` still goes back to the first.
    #[test]
    fn re_entering_the_market_keeps_its_page() {
        let mut app = app();
        let _ = app.feed_input(b"\x1bm");
        let mut paged = c3b_market();
        if let OutputEvent::Panel { data, .. } = &mut paged {
            data["after"] = "0a1b2c3d".into();
        }
        app.apply_event(&paged);
        let r = app.feed_input(b"]");
        assert_eq!(
            r.queries,
            [(
                MARKET_FEED.to_string(),
                serde_json::json!({ "after": "0a1b2c3d" })
            )]
        );
        let _ = app.feed_input(b"1");
        let r = app.feed_input(b"\x1bm");
        let listings: Vec<_> = r.queries.iter().filter(|(n, _)| n == MARKET_FEED).collect();
        assert_eq!(
            listings,
            [&(
                MARKET_FEED.to_string(),
                serde_json::json!({ "after": "0a1b2c3d" })
            )],
            "{:?}",
            r.queries
        );
        let r = app.feed_input(b"[");
        assert_eq!(
            r.queries,
            [(
                MARKET_FEED.to_string(),
                serde_json::json!({ "after": null })
            )]
        );
    }

    /// **17g cut C3b** (the review): one input burst can carry a form's typed
    /// submission AND a submitted line — the form's Enter, the screen's `Enter
    /// type`, the line's own Enter, in one read. The burst's result carries
    /// both, and the transport (`server.rs` `tui_data`) forwards both rather
    /// than only the lines.
    #[test]
    fn one_burst_carries_the_typed_submission_and_the_line_together() {
        use mush_proto::InvokeRequest;
        let mut app = app();
        app.apply_event(&c3b_actions(1));
        let _ = app.feed_input(b"7");
        let _ = c3b_key(&mut app, Key::Down);
        let _ = c3b_key(&mut app, Key::Down);
        let _ = app.feed_input(b"a");
        let r = app.feed_input(b"\r\r\r");
        assert!(
            matches!(r.invokes.as_slice(), [(_, InvokeRequest::LegalAction(_))]),
            "{:?}",
            r.invokes
        );
        assert_eq!(r.submit, ["+act wait"]);
    }

    #[test]
    fn chart_screen_space_view_cycle_keeps_space_cockpit_and_docking_home_and_fires_tac_keys() {
        let mut app = app();
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        // Switch to CHART_SCREEN and open the picture ('\x07')
        app.active = CHART_SCREEN;
        let _ = app.feed_input(b"\x07");
        assert!(app.pixel.is_active());
        assert_eq!(app.pixel.kind(), PictureKind::Chart);

        // Press 'v' to cycle Chart -> Holotank -> SpaceCockpit -> Docking on CHART_SCREEN:
        // pixel_sync() must keep the picture active on CHART_SCREEN for all three space cameras.
        let _ = app.feed_input(b"v");
        let _ = app.pixel_sync();
        assert!(app.pixel.is_active());
        assert_eq!(app.pixel.kind(), PictureKind::Holotank);

        let _ = app.feed_input(b"v");
        let _ = app.pixel_sync();
        assert!(app.pixel.is_active());
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // In SpaceCockpit on CHART_SCREEN, z/x/c submit +tac/beam, +tac/torp, +tac/railgun
        let r_z = app.feed_input(b"z");
        let r_x = app.feed_input(b"x");
        let r_c = app.feed_input(b"c");
        assert_eq!(r_z.submit, ["+tac/beam"]);
        assert_eq!(r_x.submit, ["+tac/torp"]);
        assert_eq!(r_c.submit, ["+tac/railgun"]);

        // Press 'v' again -> Docking remains active on CHART_SCREEN
        let _ = app.feed_input(b"v");
        let _ = app.pixel_sync();
        assert!(app.pixel.is_active());
        assert_eq!(app.pixel.kind(), PictureKind::Docking);
    }

    #[test]
    fn scene_screen_station_walk_kitty_view_trade_drawer_and_bridge_helm_handoff() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![
                TACSIM_CONTENT_FEED.to_string(),
                PORT_TRADE_FEED.to_string(),
                mush_pixel::space_cockpit::SPACE_COCKPIT_FEED.to_string(),
                mush_pixel::docking::SPACE_DOCKING_FEED.to_string(),
            ],
            character: Some("Captain".to_string()),
            room: None,
        });
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);

        // Arrive at Exchange Hall on Screen 1
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: "#207".into(),
            name: "Exchange Hall".to_string(),
            zone: None,
            desc: "The trading floor.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([
                (
                    "atlas".into(),
                    serde_json::json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c07_exchange" }),
                ),
                (
                    "tacsim".into(),
                    serde_json::json!({ "own_hull_name": "Salt Moth" }),
                ),
            ]),
        }));

        // `^G` on Screen 1 opens `PictureKind::StationWalk` and lazily asks `tacsim.content` + `port.trade`
        let r_open = app.feed_input(b"\x07");
        assert!(app.pixel.is_active());
        assert_eq!(app.pixel.kind(), PictureKind::StationWalk);
        assert!(
            r_open.queries.iter().any(|(n, _)| n == PORT_TRADE_FEED),
            "{:?}",
            r_open.queries
        );

        let kitty_cutaway = app.pixel_paint();
        assert!(
            !kitty_cutaway.is_empty(),
            "2.5D cutaway must emit Kitty bytes"
        );

        // `v` toggles into First-Person Corridor Raycaster and emits updated Kitty bytes
        let _ = app.feed_input(b"v");
        let kitty_fp = app.pixel_paint();
        assert!(!kitty_fp.is_empty(), "1P corridor must emit Kitty bytes");

        // Deliver live `client_sync` `port.trade` listings, open Trade drawer (`m`), and run 1-click Quote -> Accept
        let _ = app.apply_event(&OutputEvent::Panel {
            feed: PORT_TRADE_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "venue": "ceres",
                "port_name": "Ceres Freeport",
                "balance_minor": 150_000,
                "balance_text": "1,500.00 Cr",
                "ship": {
                    "hull_id": 10,
                    "hull_name": "Salt Moth",
                    "unit": "dray",
                    "stowage": {
                        "cargo_kg": 2_000,
                        "cargo_limit_kg": 50_000,
                        "cargo_l": 6_000,
                        "cargo_limit_l": 180_000,
                        "tank_kg": 10_000,
                        "tank_limit_kg": 12_000,
                        "stores_days": 20,
                        "stores_limit_days": 120,
                        "items": []
                    }
                },
                "listings": [
                    {
                        "id": 91,
                        "side": "ask",
                        "good": "volatiles",
                        "good_label": "water ice",
                        "vendor_name": "Ceres Ice Authority",
                        "available_qty": 40,
                        "unit_price_minor": 950
                    }
                ],
                "open_quotes": []
            }),
        });
        let _ = app.feed_input(b"m");
        let r_buy = app.feed_input(b"\r");
        assert_eq!(r_buy.submit, ["+market/quote 91=5"]);

        let _ = app.apply_event(&OutputEvent::Panel {
            feed: PORT_TRADE_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "open_quotes": [
                    { "quote_id": 701, "listing_id": 91, "quantity": 5, "unit_price_minor": 950, "total_minor": 4_750 }
                ]
            }),
        });
        assert_eq!(app.pixel_take_orders(), ["+market/accept 701"]);
        let _ = app.feed_input(b"\x1b"); // close Trade drawer

        // Board ship & step onto Bridge -> `[E]` takes Bridge Helm and hands off to `SpaceCockpit`!
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: "#810".into(),
            name: "Salt Moth - Bridge".to_string(),
            zone: None,
            desc: "Bridge couches and holo-tank.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": false
                }),
            )]),
        }));
        let _ = app.feed_input(b"v"); // back to 2.5D cutaway
        let _ = app.feed_input(b"www");
        let r_helm = app.feed_input(b"e");
        assert_eq!(r_helm.submit, ["+helm/station command"]);
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);
        let _ = app.pixel_sync();
        assert!(
            app.pixel.is_active(),
            "SpaceCockpit stays home on Screen 1 while seated at helm"
        );

        // Starting a 60 Hz docking session automatically switches to `PictureKind::Docking`
        let _ = app.apply_event(&OutputEvent::Panel {
            feed: mush_pixel::docking::SPACE_DOCKING_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "session_id": "dock-ceres-1",
                "port_name": "Ceres Freeport",
                "x_mm": 0, "y_mm": 0, "z_mm": 15_000,
                "vx_mmps": 0, "vy_mmps": 0, "vz_mmps": -200
            }),
        });
        assert_eq!(app.pixel.kind(), PictureKind::Docking);

        // `Esc` stands up from the helm visor back into `PictureKind::StationWalk`
        let r_stand = app.feed_input(b"\x1b");
        assert_eq!(r_stand.submit, ["+helm/station off"]);
        assert_eq!(app.pixel.kind(), PictureKind::StationWalk);
        assert!(app.pixel.is_active());
    }

    #[test]
    fn unknown_local_command_echo_is_truncated_to_64_chars() {
        let mut app = TuiApp::new(caps());
        let mut r = InputResult::default();

        app.submit_line("/shortcmd".to_string(), &mut r);
        let short_text = app
            .scrollback
            .back()
            .map(|e| {
                e.body
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .unwrap_or_default();
        assert_eq!(short_text, "Unknown client command: /shortcmd");

        let huge = format!("/{}", "x".repeat(500));
        app.submit_line(huge, &mut r);
        let long_text = app
            .scrollback
            .back()
            .map(|e| {
                e.body
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .unwrap_or_default();
        let echoed = long_text
            .strip_prefix("Unknown client command: /")
            .unwrap_or("");
        assert!(
            echoed.ends_with("..."),
            "long unknown command should be ellipsized: {long_text}"
        );
        assert!(
            echoed.chars().count() <= UNKNOWN_LOCAL_CMD_MAX_CHARS,
            "echoed unknown command must be <= {UNKNOWN_LOCAL_CMD_MAX_CHARS} chars, got {}",
            echoed.chars().count()
        );
    }

    #[test]
    fn scrollback_enforces_byte_budget_on_push_and_backlog() {
        let mut app = TuiApp::new(caps());
        let big = "a".repeat(32 * 1024);
        for i in 0..200 {
            app.push_local_line(&format!("{i:03} {big}"));
        }
        assert!(
            app.scrollback_bytes <= SCROLLBACK_MAX_BYTES,
            "scrollback_bytes {} exceeded cap {}",
            app.scrollback_bytes,
            SCROLLBACK_MAX_BYTES
        );
        assert!(
            app.scrollback.len() < 200,
            "byte budget should evict old large entries before SCROLLBACK_CAP"
        );
        let tail = app
            .scrollback
            .back()
            .map(|e| {
                e.body
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .unwrap_or_default();
        assert!(tail.starts_with("199 "), "live tail must be preserved");

        // Prepending backlog must also respect SCROLLBACK_MAX_BYTES without evicting live tail.
        let before_len = app.scrollback.len();
        let page_lines: Vec<Value> = (1..=5)
            .rev()
            .map(|seq| {
                serde_json::json!({
                    "seq": seq,
                    "ts": seq * 1000,
                    "kind": "say",
                    "text": "b".repeat(64 * 1024),
                })
            })
            .collect();
        app.apply_event(&backlog_reply(Value::Array(page_lines), true, false));
        assert!(
            app.scrollback_bytes <= SCROLLBACK_MAX_BYTES,
            "backlog prepend exceeded byte cap: {}",
            app.scrollback_bytes
        );
        assert!(app.scrollback.len() >= before_len);
    }

    #[test]
    fn scrollback_window_matches_full_wrap_across_scroll_and_clear() {
        let mut app = TuiApp::new(caps());
        for i in 0..60 {
            let body = if i % 5 == 0 {
                format!("entry-{i:02} {}", "word ".repeat(14))
            } else if i % 3 == 0 {
                format!("entry-{i:02} 漢字テスト {}", "x".repeat(25))
            } else {
                format!("entry-{i:02} short line")
            };
            app.push_local_line(&body);
        }

        for &width in &[18usize, 40, 72] {
            let full = app.scrollback_rows(width);
            let h = 11usize;
            let max_scroll = full.len().saturating_sub(h);
            for &off in &[
                0usize,
                5,
                max_scroll / 2,
                max_scroll.saturating_sub(3),
                max_scroll,
            ] {
                app.scroll_off = off;
                let window = app.scrollback_window_rows(width, h);
                let start = max_scroll - off;
                let expected: Vec<Line<'static>> =
                    full.iter().skip(start).take(h).cloned().collect();
                assert_eq!(window, expected, "width={width} off={off}");
            }
        }

        // `/clear` hides prefix, then pushing new entries keeps wrap index aligned.
        let mut r = InputResult::default();
        app.local_action(LocalAction::ClearScrollback, &mut r);
        for i in 60..68 {
            app.push_local_line(&format!("after-clear-{i} {}", "abc ".repeat(12)));
        }
        let full = app.scrollback_rows(36);
        app.scroll_off = 0;
        let window = app.scrollback_window_rows(36, 7);
        let expected: Vec<Line<'static>> = full
            .iter()
            .skip(full.len().saturating_sub(7))
            .cloned()
            .collect();
        assert_eq!(window, expected, "post-clear window mismatch");
    }

    #[test]
    fn port_drawer_closes_on_screen_switch_and_never_deadlocks_keys() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![
                COCKPIT_FEED.to_string(),
                PORT_TRADE_FEED.to_string(),
                TACSIM_CONTENT_FEED.to_string(),
            ],
            character: Some("Pilot".to_string()),
            room: None,
        });
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Simulator Lobby".into(),
            zone: None,
            desc: "Pods.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({ "pack": "neighborhood.ooc_area", "entry": "room.simulator_lobby" }),
            )]),
        }));
        // Open Port Drawer on Screen 1 with Ctrl+T
        let _ = app.feed_input(b"\x14");
        assert!(app.port_walk.drawer_open());

        // Leaving Screen 1 via set_active (e.g. automatic switch to COCKPIT_SCREEN on arena.cockpit)
        // must immediately close the drawer so it cannot invisibly hijack keys (`SSH-C-04`).
        let cockpit: serde_json::Value = serde_json::from_str(include_str!(
            "../../../../web/src/lib/fixtures/cockpit/cockpit_frame.json"
        ))
        .expect("cockpit fixture");
        let _ = app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: cockpit,
        });
        assert_eq!(app.active_screen(), COCKPIT_SCREEN);
        assert!(
            !app.port_walk.drawer_open(),
            "leaving Screen 1 must close the Port Drawer"
        );
        // Pressing '1' switches back to Screen 1 rather than being swallowed by a hidden drawer.
        let _ = app.feed_input(b"1");
        assert_eq!(app.active_screen(), ScreenId(1));

        // Shrinking terminal below FLOOR_COLS also closes the Port Drawer (`SSH-C-04`).
        let _ = app.feed_input(b"\x14");
        assert!(app.port_walk.drawer_open());
        let mut tiny = app.caps();
        tiny.width = 40;
        tiny.height = 10;
        app.set_caps(tiny);
        assert!(!app.port_walk.drawer_open());
    }

    #[test]
    fn bridge_helm_docking_routes_q_to_roll_ccw_and_closed_frame_returns_to_space_cockpit() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![
                TACSIM_CONTENT_FEED.to_string(),
                PORT_TRADE_FEED.to_string(),
                mush_pixel::space_cockpit::SPACE_COCKPIT_FEED.to_string(),
                mush_pixel::docking::SPACE_DOCKING_FEED.to_string(),
            ],
            character: Some("Captain".to_string()),
            room: None,
        });
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);

        // Stand on Ship Bridge and take Bridge Helm (`^G` -> walk -> `e`)
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: "#810".into(),
            name: "Salt Moth - Bridge".to_string(),
            zone: None,
            desc: "Bridge.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": false
                }),
            )]),
        }));
        let _ = app.feed_input(b"\x07");
        let _ = app.feed_input(b"www");
        let r_helm = app.feed_input(b"e");
        assert_eq!(r_helm.submit, ["+helm/station command"]);
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // `SSH-H-06`: cycling `v` twice (`SpaceCockpit -> Docking -> Chart`) MUST stay active on Screen 1.
        let _ = app.feed_input(b"v");
        assert_eq!(app.pixel.kind(), PictureKind::Docking);
        // `SSH-M-07`: with NO active docking session, pressing `w`/`q` in Docking must NOT spam `+helm/dock DOCK ...`.
        let r_inactive = app.feed_input(b"wq");
        assert!(
            r_inactive.submit.is_empty(),
            "inactive Docking view must not spam fallback orders: {:?}",
            r_inactive.submit
        );
        let _ = app.feed_input(b"v");
        assert_eq!(app.pixel.kind(), PictureKind::Chart);
        let _ = app.pixel_sync();
        assert!(
            app.pixel.is_active(),
            "Chart view must stay home on Screen 1 while seated at helm"
        );
        let _ = app.feed_input(b"vv");
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // Deliver active 60 Hz docking session -> enters Docking automatically
        let _ = app.apply_event(&OutputEvent::Panel {
            feed: mush_pixel::docking::SPACE_DOCKING_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "session_id": "dock-ceres-7",
                "port_name": "Ceres Freeport",
                "dx_mm": 0, "dy_mm": 0, "dz_mm": 15_000,
                "vx_mmps": 0, "vy_mmps": 0, "vz_mmps": -200
            }),
        });
        assert_eq!(app.pixel.kind(), PictureKind::Docking);
        assert!(app.pixel.docking_active());

        // `SSH-C-05`: pressing `q` while in 6-DOF Docking MUST roll CCW and MUST NOT eject to StationWalk!
        let _ = app.feed_input(b"q");
        assert_eq!(
            app.pixel.kind(),
            PictureKind::Docking,
            "`q` must roll CCW in Docking, not eject to StationWalk"
        );
        assert!(app.port_walk.seated_at_helm());

        // `SSH-M-07`: Backspace in active Docking emits `+helm/dock abort`
        let r_abort = app.feed_input(b"\x7f");
        assert_eq!(r_abort.submit, ["+helm/dock abort"]);

        // `SSH-C-05`: receiving a `closed`/`refused` docking frame clears the session and returns to SpaceCockpit
        let closed_frame = OutputEvent::Panel {
            feed: mush_pixel::docking::SPACE_DOCKING_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "session_id": "dock-ceres-7",
                "closed": true,
                "refused": true,
                "reason": "aborted"
            }),
        };
        let _ = app.apply_event(&closed_frame);
        assert!(!app.pixel.docking_active());
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // Delivering a second closing frame MUST NOT re-enter dead Docking mode
        let _ = app.apply_event(&closed_frame);
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // `Esc` stands up cleanly and sends `+helm/station off`
        let r_esc = app.feed_input(b"\x1b");
        assert_eq!(r_esc.submit, ["+helm/station off"]);
        assert_eq!(app.pixel.kind(), PictureKind::StationWalk);
        assert!(!app.port_walk.seated_at_helm());
    }

    #[test]
    fn station_walk_idle_paint_skips_unchanged_frames_and_clamps_u16_max_caps() {
        let mut app = app();
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: "#810".into(),
            name: "Salt Moth - Bridge".into(),
            zone: None,
            desc: "Bridge.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": true
                }),
            )]),
        }));
        let _ = app.feed_input(b"\x07");
        assert_eq!(app.pixel.kind(), PictureKind::StationWalk);

        // First paint emits Kitty frame; immediate idle second paint & tick MUST emit nothing (`SSH-H-01`).
        let first = app.pixel_paint();
        assert!(!first.is_empty());
        assert!(
            app.pixel_paint().is_empty(),
            "idle StationWalk paint must short-circuit without re-encoding"
        );
        app.pixel_tick();
        assert!(
            app.pixel_paint().is_empty(),
            "Ship Bridge holotank must not flood at 20 FPS inside 500 ms interval"
        );

        // Adversarial 65535x65535 resize is clamped at set_caps and pixel_paint (`SSH-C-01`).
        let mut huge = app.caps();
        huge.width = u16::MAX;
        huge.height = u16::MAX;
        app.set_caps(huge);
        assert_eq!(app.caps().width, crate::caps::MAX_WIDTH);
        assert_eq!(app.caps().height, crate::caps::MAX_HEIGHT);
        let resized = app.pixel_paint();
        assert!(!resized.is_empty());
    }

    #[test]
    fn ctrl_g_cancels_coop_hull_rename_and_station_title_does_not_spoof_ship_interior() {
        let mut app = app();
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        // A station room whose name happens to contain `" - Bridge"` with `ambient.atlas`
        // MUST NOT be misclassified as a ship interior (`SSH-M-06`).
        let _ = app.apply_event(&OutputEvent::Room(RoomView {
            id: "#205".into(),
            name: "Ceres Freeport - Bridge Overlook".into(),
            zone: None,
            desc: "An observation deck.".into(),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c05_registry" }),
            )]),
        }));
        assert_eq!(
            app.port_walk.to_feed_value()["mode"].as_str(),
            Some("station")
        );

        // Open Co-op drawer (`Ctrl+T` in Registry opens Co-op), press `r` to start hull rename,
        // then press `Ctrl+G` — hull rename edit mode MUST cancel cleanly (`SSH-M-06`).
        let _ = app.feed_input(b"\x14");
        assert!(app.port_walk.drawer_open());
        let _ = app.feed_input(b"r");
        let _ = app.feed_input(b"\x07");
        // Pressing Enter now should open chat input or run normal action, not submit `+ship/rename`
        let r_after = app.feed_input(b"\x1b");
        assert!(
            !r_after.submit.iter().any(|s| s.starts_with("+ship/rename")),
            "Ctrl+G must cancel hull rename edit buffer"
        );
    }

    #[test]
    fn tui_feed_input_caps_history_recall_submit_and_op_bursts_before_allocation() {
        let mut app = app();
        // Enter input mode and record a max-byte 16 KiB line in history.
        app.feed_input(b"\r");
        let mut big = "🎲".repeat(crate::line::MAX_LINE_BYTES / 4).into_bytes();
        assert_eq!(big.len(), crate::line::MAX_LINE_BYTES);
        big.push(b'\r');
        let seeded = app.feed_input(&big);
        assert_eq!(seeded.submit.len(), 1);
        assert_eq!(seeded.submit_bytes(), crate::line::MAX_LINE_BYTES);

        // 32 KiB packet repeating Up + Enter 8,192 times: previously allocated
        // ~128 MiB of owned `Vec<String>` before dispatch ran (EXT-P1-5).
        let mut burst = Vec::with_capacity(32 * 1024);
        for _ in 0..8_192 {
            burst.extend_from_slice(b"\x1b[A\r");
        }
        let recalled = app.feed_input(&burst);
        assert!(
            !recalled.submit.is_empty() && recalled.submit.len() <= MAX_TUI_BURST_OPS,
            "recalled submit count {} must be bounded by {MAX_TUI_BURST_OPS}",
            recalled.submit.len()
        );
        assert!(
            recalled.submit_bytes() <= MAX_TUI_BURST_SUBMIT_BYTES,
            "recalled submit bytes {} exceeded {MAX_TUI_BURST_SUBMIT_BYTES}",
            recalled.submit_bytes()
        );

        // Short-line burst (100 commands in one packet) is capped at MAX_TUI_BURST_OPS.
        let short_burst = b"look\r".repeat(100);
        let short = app.feed_input(&short_burst);
        assert_eq!(short.submit.len(), MAX_TUI_BURST_OPS);
        assert_eq!(short.op_count(), MAX_TUI_BURST_OPS);

        // Exit hotkey spam and query spam in nav mode are also bounded by MAX_TUI_BURST_OPS.
        app.feed_input(b"\x1b");
        app.apply_event(&room_with_exits());
        let exit_spam = app.feed_input(&b"n".repeat(100));
        assert_eq!(exit_spam.submit.len(), MAX_TUI_BURST_OPS);
        assert!(exit_spam.submit.iter().all(|s| s == "goto North"));

        // Switch to mail screen (3) and spam refresh (`r`) 100 times in one burst.
        app.feed_input(b"3");
        let query_spam = app.feed_input(&b"r".repeat(100));
        assert!(query_spam.op_count() <= MAX_TUI_BURST_OPS);
        assert_eq!(query_spam.queries.len(), MAX_TUI_BURST_OPS);
    }

    #[test]
    fn exit_hotkeys_prefix_goto_and_reject_blank_or_control_char_names() {
        // Direct exit_command validation (mirrors web/src/lib/keys.ts exitCommand).
        assert_eq!(exit_command("North").as_deref(), Some("goto North"));
        assert_eq!(
            exit_command("  Airlock Bay 2  ").as_deref(),
            Some("goto Airlock Bay 2")
        );
        assert_eq!(
            exit_command("@destroy me").as_deref(),
            Some("goto @destroy me")
        );
        assert_eq!(exit_command("QUIT").as_deref(), Some("goto QUIT"));
        assert_eq!(exit_command("\"hello").as_deref(), Some("goto \"hello"));
        assert_eq!(exit_command(":waves").as_deref(), Some("goto :waves"));
        assert_eq!(exit_command(";poses").as_deref(), Some("goto ;poses"));
        assert_eq!(exit_command("\\emits").as_deref(), Some("goto \\emits"));
        assert_eq!(exit_command(""), None);
        assert_eq!(exit_command("   "), None);
        assert_eq!(exit_command("North\nQUIT"), None);
        assert_eq!(exit_command("North\r\n@boot all"), None);
        assert_eq!(exit_command("North\x00evil"), None);
        assert_eq!(exit_command("North\x7fevil"), None);
        assert_eq!(exit_command("North\u{009b}2J"), None);

        // Hostile authored exits in a RoomView cannot invoke raw commands via
        // hotkeys or the palette, and control-char/blank exits bind no hotkey.
        let mut app = app();
        app.apply_event(&OutputEvent::Room(RoomView {
            name: "Trap Room".into(),
            id: "#9".into(),
            desc: RichText::plain("Suspicious exits."),
            contents: vec![],
            exits: vec![
                ExitRef {
                    name: "\"say owned".into(),
                    aliases: vec!["n".into()],
                },
                ExitRef {
                    name: "@destroy me".into(),
                    aliases: vec!["e".into()],
                },
                ExitRef {
                    name: "QUIT".into(),
                    aliases: vec!["s".into()],
                },
                ExitRef {
                    name: "Bad\nQUIT".into(),
                    aliases: vec!["w".into()],
                },
                ExitRef {
                    name: "   ".into(),
                    aliases: vec!["u".into()],
                },
                ExitRef {
                    name: "Esc\u{009b}2J".into(),
                    aliases: vec!["d".into()],
                },
            ],
            zone: None,
            ambient: Default::default(),
        }));
        assert_eq!(
            app.exit_keys(),
            &[
                ('n', "\"say owned".to_string()),
                ('e', "@destroy me".to_string()),
                ('s', "QUIT".to_string()),
            ]
        );
        assert_eq!(app.feed_input(b"n").submit, vec!["goto \"say owned"]);
        assert_eq!(app.feed_input(b"e").submit, vec!["goto @destroy me"]);
        assert_eq!(app.feed_input(b"s").submit, vec!["goto QUIT"]);
        assert!(app.feed_input(b"w").submit.is_empty());
        assert!(app.feed_input(b"u").submit.is_empty());
        assert!(app.feed_input(b"d").submit.is_empty());

        // Palette exit entries also insert `goto <exit>` and drop invalid names.
        app.feed_input(b"\x0b");
        let entries = app.palette_entries();
        assert!(entries.contains(&"goto \"say owned".to_string()));
        assert!(entries.contains(&"goto @destroy me".to_string()));
        assert!(entries.contains(&"goto QUIT".to_string()));
        assert!(!entries.iter().any(|e| e.contains("Bad")));
        assert!(!entries.iter().any(|e| e.contains("Esc")));

        // Unicode BiDi and line/paragraph separators are also rejected (`P2-CLIENT-6`).
        assert_eq!(exit_command("North\u{202E}evil"), None);
        assert_eq!(exit_command("North\u{2066}evil"), None);
        assert_eq!(exit_command("North\u{2028}QUIT"), None);
        assert_eq!(exit_command("North\u{2029}QUIT"), None);
        assert_eq!(exit_command("North\u{061C}evil"), None);
    }

    #[test]
    fn tui_debounces_palette_and_completion_and_budgets_local_slash_submits() {
        let mut app = app();
        // Seed a realistic command list (hundreds of commands).
        let commands: Vec<serde_json::Value> = (0..200)
            .map(|i| {
                serde_json::json!({
                    "name": format!("cmd_{i:03}"),
                    "usage": format!("cmd_{i:03} <arg>"),
                    "summary": format!("Command number {i}")
                })
            })
            .collect();
        app.apply_event(&OutputEvent::Panel {
            feed: "commands.list".into(),
            kind: mush_proto::PanelFrameKind::Keyframe,
            data: serde_json::json!({ "commands": commands }),
        });

        // 1. Open palette and send a 32 KiB burst of alternating `a` + Backspace:
        // `refilter_palette()` must run at most ONCE at the end of the packet (`P2-CLIENT-3`).
        let mut palette_burst = Vec::with_capacity(32 * 1024);
        palette_burst.push(0x0b); // ^K
        for _ in 0..16_383 {
            palette_burst.extend_from_slice(b"a\x7f");
        }
        app.palette_refilters = 0;
        let _ = app.feed_input(&palette_burst);
        assert_eq!(
            app.palette_refilters, 1,
            "palette refilter must be debounced to once per packet"
        );
        assert!(app.palette.is_some());

        // Even interleaved char + Up + Backspace bursts cap refilters cleanly.
        let mut interleaved = Vec::with_capacity(16 * 1024);
        for _ in 0..2_000 {
            interleaved.extend_from_slice(b"c\x1b[A\x7f");
        }
        app.palette_refilters = 0;
        let _ = app.feed_input(&interleaved);
        assert!(
            app.palette_refilters <= usize::from(MAX_TUI_BURST_EXPENSIVE_UI_OPS) + 1,
            "interleaved refilters {} exceeded cap",
            app.palette_refilters
        );
        // Close palette & clear input.
        app.feed_input(b"\x1b\x03");

        // 2. Repeated Tab completion flood in a single 32 KiB packet runs `complete()` ONCE.
        let mut tab_burst = b"cmd_00".to_vec();
        tab_burst.resize(32 * 1024, b'\t');
        app.complete_runs = 0;
        let _ = app.feed_input(&tab_burst);
        assert_eq!(
            app.complete_runs, 1,
            "Tab completion flood must debounce to once per packet"
        );
        assert_eq!(app.input_text(), "cmd_000 ");

        // Legitimate `Tab` + `Enter` in one burst still completes and submits.
        app.feed_input(b"\x03");
        let completed_submit = app.feed_input(b"cmd_001\t\r");
        assert_eq!(completed_submit.submit, vec!["cmd_001 "]);

        // 3. `/`-prefixed `is_local` 16 KiB UTF-8 `Up`+`Enter` burst is bounded by
        // `MAX_TUI_BURST_OPS` and `MAX_TUI_BURST_SUBMIT_BYTES` (`P2-CLIENT-3`).
        let mut big_local = String::with_capacity(crate::line::MAX_LINE_BYTES);
        big_local.push('/');
        for _ in 0..(crate::line::MAX_LINE_BYTES - 1) / '🎲'.len_utf8() {
            big_local.push('🎲');
        }
        let big_local_bytes = big_local.len();
        big_local.push('\r');
        app.feed_input(big_local.as_bytes());
        let scrollback_before = app.scrollback.len();
        let mut local_burst = Vec::with_capacity(32 * 1024);
        for _ in 0..8_192 {
            local_burst.extend_from_slice(b"\x1b[A\r");
        }
        let _ = app.feed_input(&local_burst);
        let added = app.scrollback.len().saturating_sub(scrollback_before);
        let max_by_bytes = MAX_TUI_BURST_SUBMIT_BYTES / big_local_bytes;
        assert!(
            added <= max_by_bytes.min(MAX_TUI_BURST_OPS),
            "16 KiB /local burst added {added} scrollback entries (expected <= {})",
            max_by_bytes.min(MAX_TUI_BURST_OPS)
        );

        // Short `/bogus` `Up`+`Enter` burst is capped at `MAX_TUI_BURST_OPS`.
        app.feed_input(b"/bogus\r");
        let scrollback_before_short = app.scrollback.len();
        let mut short_local_burst = Vec::with_capacity(2048);
        for _ in 0..200 {
            short_local_burst.extend_from_slice(b"\x1b[A\r");
        }
        let _ = app.feed_input(&short_local_burst);
        let added_short = app.scrollback.len().saturating_sub(scrollback_before_short);
        assert_eq!(
            added_short, MAX_TUI_BURST_OPS,
            "short /local burst must be bounded by MAX_TUI_BURST_OPS"
        );
    }

    #[test]
    fn quest_markers_tracker_dialog_and_abandon_work_end_to_end() {
        let mut app = app();
        app.manifest.panels.push(QUESTS_FEED.into());

        // 1. RoomView with `ambient.quest_markers` decorates NPC name with `[!]`
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "quest_markers".into(),
            serde_json::json!([
                {
                    "npc_id": "#42",
                    "npc_name": "Maren Halvorsen",
                    "marker": "available",
                    "symbol": "!",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "quest_title": "First Berth: Enroll in the Belt Co-op",
                    "category": "guided"
                }
            ]),
        );
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Port Watch Arrivals".into(),
            desc: RichText::plain("Arrivals gantry."),
            contents: vec![mush_proto::ObjRef {
                id: "#42".into(),
                name: "Maren Halvorsen".into(),
            }],
            exits: Vec::new(),
            zone: None,
            ambient,
        }));
        let room_buf = painted(&mut app, 130, 36);
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };
        assert!(
            find_in(&room_buf, "Maren Halvorsen [!]", 0).is_some(),
            "room view must render [!] quest marker next to Maren:\n{}",
            dump(&room_buf)
        );

        // 2. Receiving `tacsim.quests` panel populates tracker and dialog overlay
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_id": "#10",
                "room_name": "Port Watch Arrivals",
                "room_markers": [
                    {
                        "npc_id": "#42",
                        "npc_name": "Maren Halvorsen",
                        "marker": "available",
                        "symbol": "!",
                        "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                        "quest_title": "First Berth: Enroll in the Belt Co-op",
                        "category": "guided"
                    }
                ],
                "available": [
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                        "title": "First Berth: Enroll in the Belt Co-op",
                        "category": "guided",
                        "introduction": "Enroll for a Co-op Dray at the Co-op Registry.",
                        "reward_summary": "Charter Dray hull",
                        "giver_id": "#42",
                        "giver_name": "Maren Halvorsen",
                        "turn_in_id": "#55",
                        "turn_in_name": "Ilse Oduya-Brandt",
                        "allow_restart": true,
                        "accept_cmd": "+quest/accept #42=tok123",
                        "decline_cmd": "+quest/decline #42=tok123",
                        "checkpoints": [
                            { "id": "enroll", "title": "Enroll in Belt Co-op", "instructions": "Run +coop/enroll", "room_name": "Co-op Registry" }
                        ]
                    }
                ],
                "active": [
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                        "title": "Provisions and Reaction Mass",
                        "category": "guided",
                        "introduction": "Buy provisions and fuel.",
                        "reward_summary": "Fueled for Stickney",
                        "giver_id": "#55",
                        "giver_name": "Ilse Oduya-Brandt",
                        "turn_in_id": "#55",
                        "turn_in_name": "Ilse Oduya-Brandt",
                        "allow_restart": true,
                        "ready_to_finish": false,
                        "next_step": "Buy 10t provisions",
                        "next_room_name": "Co-op Chandlery",
                        "can_check_now": false,
                        "can_finish_now": false,
                        "check_cmd": "+quest/check #55=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                        "finish_cmd": "+quest/finish #55=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                        "abandon_cmd": "+quest/abandon #55=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                        "checkpoints": [
                            { "id": "prov", "title": "Buy 10t provisions", "instructions": "Buy provisions", "room_name": "Co-op Chandlery", "checked": false, "live_ready": false }
                        ]
                    }
                ],
                "completed": [
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_00",
                        "title": "Cleared Arrivals",
                        "category": "guided",
                        "giver_name": "Maren Halvorsen",
                        "turn_in_name": "Maren Halvorsen",
                        "completion": "Arrivals cleared.",
                        "reward_summary": "Clearance logged"
                    }
                ]
            }),
        });
        let tracker_buf = painted(&mut app, 130, 36);
        assert!(
            find_in(&tracker_buf, "Quests [F11]", 0).is_some()
                && find_in(&tracker_buf, "Provisions", 0).is_some(),
            "WHO rail must display compact quest tracker:\n{}",
            dump(&tracker_buf)
        );

        // 3. F11 opens the Quest Dialog overlay on Active (since an active quest exists)
        let r = app.feed_input(b"\x1b[23~");
        assert!(app.quests_overlay.open);
        assert!(r.queries.iter().any(|(q, _)| q == QUESTS_FEED));
        let active_buf = painted(&mut app, 130, 36);
        assert!(
            find_in(&active_buf, "Provisions and Reaction Mass", 0).is_some()
                && find_in(&active_buf, "Fueled for Stickney", 0).is_some(),
            "active quest tab must render title and rewards:\n{}",
            dump(&active_buf)
        );

        // 4. Double-pressing 'x' on Active arms then submits `+quest/abandon`
        let r_arm = app.feed_input(b"x");
        assert!(
            r_arm.submit.is_empty(),
            "first x must arm abandon confirmation"
        );
        let r_ab = app.feed_input(b"x");
        assert_eq!(
            r_ab.submit,
            vec![
                "+quest/abandon #55=tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"
            ]
        );

        // 5. Switch to Available Here (Tab) and press 'a' to accept with signed command
        app.feed_input(b"\t");
        let avail_buf = painted(&mut app, 130, 36);
        assert!(
            find_in(&avail_buf, "First Berth", 0).is_some()
                && find_in(&avail_buf, "Charter Dray hull", 0).is_some(),
            "available tab must render offer title and rewards:\n{}",
            dump(&avail_buf)
        );
        let r_acc = app.feed_input(b"a");
        assert_eq!(r_acc.submit, vec!["+quest/accept #42=tok123"]);

        // 6. Esc closes the overlay cleanly, and /quests reopens it
        app.feed_input(b"\x1b");
        assert!(!app.quests_overlay.open);
        app.feed_input(b"/quests\r");
        assert!(app.quests_overlay.open);

        // 7. QuestOverlayState::open_for_npc targets Maren's Available offer directly
        app.quests_overlay.close();
        app.quests_overlay
            .open_for_npc(&app.quests_snap, "#42", "Maren Halvorsen");
        assert!(app.quests_overlay.open);
        assert_eq!(
            app.quests_overlay.tab,
            crate::tui::quests::QuestTab::Available
        );
        assert_eq!(app.quests_overlay.selected, 0);

        // 8. On Quarry screen with an active surface mining quest, guided checklist bar paints cleanly
        app.quests_overlay.close();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_name": "Freeport Commons",
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "Run +tv/1 scan go.", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "Run +tv/1 sound go.", "checked": false, "live_ready": false },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "Run +tv/1 mine go.", "checked": false, "live_ready": false }
                    ]
                }]
            }),
        });
        app.active = QUARRY_SCREEN;
        let qbuf = painted(&mut app, 130, 36);
        assert!(
            find_in(&qbuf, "[QUEST]", 0).is_some()
                && find_in(&qbuf, "Mine carbon_ore", 0).is_some(),
            "Quarry screen must display guided mining quest checklist bar:\n{}",
            dump(&qbuf)
        );

        // 9. Post-hydration quest transition emits [QUEST] scrollback notice + sound cue,
        // and CHART_SCREEN displays the golden quest destination bar.
        let _ = app.take_sound_bytes();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_name": "Ceres Berth",
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "checkpoints": [{
                        "id": "sail_stickney",
                        "title": "Deliver 5 metals to Stickney Yards",
                        "instructions": "Run +ship/plan stickney and +ship/order depart stickney.",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        assert!(
            app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains("[QUEST] [Step 3/7] Accepted: Metals Down the Corridor")
            }),
            "post-hydration accepted quest must emit a [QUEST] [Step 3/7] scrollback notice"
        );
        app.active = CHART_SCREEN;
        let cbuf = painted(&mut app, 130, 36);
        assert!(
            find_in(&cbuf, "[QUEST]", 0).is_some()
                && find_in(&cbuf, "Stickney Yards", 0).is_some()
                && find_in(&cbuf, "+ship/plan stickney", 0).is_some(),
            "Sky Chart screen must display golden quest destination bar:\n{}",
            dump(&cbuf)
        );
    }

    #[test]
    fn palette_lists_live_quests_and_opens_quest_dialog_on_pick() {
        let mut app = app();
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_name": "Port Watch Arrivals",
                "available": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Berth",
                    "giver_name": "Maren Halvorsen",
                    "turn_in_name": "Maren Halvorsen",
                    "accept_cmd": "+quest/accept #42=tok123"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                    "title": "Provisions and Reaction Mass",
                    "giver_name": "Maren Halvorsen",
                    "turn_in_name": "Maren Halvorsen",
                    "next_step": "Buy 2 provisions",
                    "next_room_entry": "room.c04_coop_registry",
                    "ready_to_finish": false
                }]
            }),
        });

        // Ctrl-K opens the palette, and typing "first" filters directly to [!] First Berth
        app.feed_input(b"\x0bfirst");
        assert!(app.palette_open());
        let pbuf = painted(&mut app, 120, 32);
        assert!(
            find_in(&pbuf, "[!] First Berth", 0).is_some(),
            "command palette must list matching live available quest:\n{}",
            dump(&pbuf)
        );

        // Pressing Enter picks the quest entry, clears the input line, and opens Quest Dialog on Available[0]
        let out = app.feed_input(b"\r");
        assert!(
            out.submit.is_empty(),
            "picking quest from palette must not submit raw slash text"
        );
        assert!(app.line.text().is_empty());
        assert!(app.quests_overlay.open);
        assert_eq!(app.quests_overlay.tab, QuestTab::Available);
        assert_eq!(app.quests_overlay.selected, 0);

        // Esc closes the Quest Dialog cleanly, and Ctrl-K + "provisions" opens Active[0] directly
        app.feed_input(b"\x1b");
        assert!(!app.quests_overlay.open);
        app.feed_input(b"\x0bprovisions");
        assert!(app.palette_open());
        let pbuf2 = painted(&mut app, 120, 32);
        assert!(
            find_in(&pbuf2, "[*] Provisions", 0).is_some(),
            "command palette must list matching active quest:\n{}",
            dump(&pbuf2)
        );
        app.feed_input(b"\r");
        assert!(app.quests_overlay.open);
        assert_eq!(app.quests_overlay.tab, QuestTab::Active);
        assert_eq!(app.quests_overlay.selected, 0);
    }

    fn panel(feed: &str, data: Value) -> OutputEvent {
        OutputEvent::Panel {
            feed: feed.into(),
            kind: PanelFrameKind::Keyframe,
            data,
        }
    }

    /// B-138: an entry that promises several orders shows them all in the line, and one Enter
    /// sends each as its own. A pose that holds the same joint goes whole.
    #[test]
    fn b138_a_palette_entry_of_several_orders_sends_them_all() {
        let mut app = app();
        app.apply_event(&panel(
            mush_pixel::space_cockpit::SPACE_COCKPIT_FEED,
            serde_json::json!({ "hull_pct": 100, "emcon": "STD", "contacts": [] }),
        ));
        let picked = app.feed_input(b"\x0bsilent running\r");
        assert!(picked.submit.is_empty(), "the line asks first");
        assert_eq!(app.line.text(), "+helm/emcon ghost ; +helm/thrust 0");
        let sent = app.feed_input(b"\r");
        assert_eq!(sent.submit, ["+helm/emcon ghost", "+helm/thrust 0"]);
        // B-137: the palette's next posture follows the feed's word.
        app.apply_event(&panel(
            mush_pixel::space_cockpit::SPACE_COCKPIT_FEED,
            serde_json::json!({ "hull_pct": 100, "emcon": "GHOST", "contacts": [] }),
        ));
        app.feed_input(b"\x0bcycle emcon\r");
        assert_eq!(app.line.text(), "+helm/emcon passive");
        app.feed_input(b"\x15");

        // An edited line still goes order by order.
        app.feed_input(b"\x0bsilent running\r");
        let edited = app.feed_input(b"\x7f50\r");
        assert_eq!(edited.submit, ["+helm/emcon ghost", "+helm/thrust 50"]);

        let pose = app.feed_input(b":nods ; waits\r");
        assert_eq!(
            pose.submit.last().map(String::as_str),
            Some(":nods ; waits")
        );
        let speech = "say do +helm/emcon ghost ; +helm/thrust 0";
        let said = app.feed_input(format!("{speech}\r").as_bytes());
        assert_eq!(said.submit, [speech], "quoted orders are speech");

        // Every order edited, and a line recalled after another entry was picked.
        app.feed_input(b"\x0bsilent running\r\x15");
        let all = app.feed_input(b"+helm/emcon passive ; +helm/thrust 50\r");
        assert_eq!(all.submit, ["+helm/emcon passive", "+helm/thrust 50"]);
        app.feed_input(b"\x0bbattle stations\r");
        let stations = ["+helm/emcon combat", "+tac/pdc auto", "+tac/scan"];
        assert_eq!(app.feed_input(b"\r").submit, stations);
        app.feed_input(b"\x0bsilent running\r");
        app.feed_input(b"\r");
        app.feed_input(b"\x1b[A\x1b[A");
        assert_eq!(app.line.text(), stations.join(ORDER_JOINT));
        assert_eq!(app.feed_input(b"\r").submit, stations);
    }

    /// B-007: the palette lists a guidance mode only where the server takes one.
    #[test]
    fn b007_the_palette_lists_guidance_in_free_flight_alone() {
        for free in [true, false] {
            let mut app = app();
            app.apply_event(&panel(
                mush_pixel::space_cockpit::SPACE_COCKPIT_FEED,
                serde_json::json!({
                    "hull_pct": 100, "delta_v_mps": 500.0, "free_flight": free, "contacts": []
                }),
            ));
            app.feed_input(b"\x0bhelm guidance");
            let listed = app.palette_entries();
            for mode in ["prograde", "retrograde"] {
                let order = format!("+helm/guidance {mode}");
                assert_eq!(listed.contains(&order), free, "{listed:?}");
            }
        }
    }

    /// B-138: every builder of several orders opens with a verb the split knows.
    #[test]
    fn b138_every_order_sequence_is_split() {
        use super::super::{ground_tactics as gt, space_tactics as st};
        let ground = |free: bool| {
            serde_json::json!({
                "seated": true, "heading_deg": 90, "max_speed_kph": 60, "ecm": "on",
                "weapons_free": free, "lock_designator": "BA",
                "contacts": [{ "designator": "BA", "relation": "hostile", "range_m": 200 }],
                "weapons": [{ "id": "cannon", "ammo": 9 }, { "id": "mg", "ammo": 9 }]
            })
        };
        let space = st::SpaceFireSnapshot::decode(&serde_json::json!({
            "hull_pct": 90,
            "fire": { "lock_id": "K1", "mounts": [
                { "id": "L1", "family": "laser", "state": "ready", "mode": "offense" },
                { "id": "R1", "family": "spinal", "state": "ready", "rounds": 2, "rounds_max": 9 }
            ] }
        }));
        for orders in [
            gt::build_evade_break_commands(&ground(true)),
            gt::build_ground_stance_commands(&ground(true), "ambush"),
            gt::build_ground_stance_commands(&ground(false), "assault"),
            st::evaluate_space_alpha_strike(&space, false, false, 1),
        ] {
            assert!(orders.len() > 1, "{orders:?}");
            let line = orders.join(ORDER_JOINT);
            let split: Vec<&str> = joined_orders(&line).expect("a known verb").collect();
            assert_eq!(split, orders);
        }
    }

    /// B-139: the palette's docking brake and dampeners work on a terminal without pictures.
    #[test]
    fn b139_the_docking_palette_needs_no_picture() {
        let mut app = app();
        app.apply_event(&panel(
            mush_pixel::docking::SPACE_DOCKING_FEED,
            serde_json::json!({
                "session_id": "dock-1", "port_name": "Ceres Freeport",
                "dz_mm": 15_000, "vx_mmps": 0, "vy_mmps": 0, "vz_mmps": 200
            }),
        ));
        assert!(!app.pixel.is_active() && app.pixel.docking_active());
        let brake = app.feed_input(b"\x0bclosure brake\r");
        assert_eq!(brake.submit, ["+helm/dock DOCK CLOSURE REVERSE"]);
        let damp = app.feed_input(b"\x0bdocking dampeners\r");
        assert_eq!(damp.submit, ["+helm/dock DOCK DAMPENERS TOGGLE"]);
    }

    /// B-451: with nothing locked the bar's slot names the nearest hostile.
    #[test]
    fn b451_the_lock_slot_names_the_nearest_hostile() {
        let prefill = |lock: Option<&str>| {
            let mut app = arena_app();
            app.apply_event(&panel(
                COCKPIT_FEED,
                serde_json::json!({
                    "match": 7, "unit": 1, "seated": true, "lock_designator": lock,
                    "contacts": [
                        { "designator": "FAR", "relation": "hostile", "range_m": 900 },
                        { "designator": "NEAR", "relation": "hostile", "range_m": 200 },
                        { "designator": "PAL", "relation": "friend", "friendly": true, "range_m": 50 }
                    ]
                }),
            ));
            app.feed_input(b"0");
            let mut r = InputResult::default();
            assert!(app.trigger_context_action_slot(3, &mut r));
            assert!(r.submit.is_empty());
            app.line.text()
        };
        assert_eq!(prefill(None), "lock NEAR");
        assert_eq!(prefill(Some("NEAR")), "lock FAR");
        assert_eq!(prefill(Some("PAL")), "lock NEAR");
    }

    #[test]
    fn palette_surfaces_quest_route_next_step_and_cycle_tracked() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_name": "Stickney Yard Gate",
                "available": [],
                "active": [
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                        "title": "Refit the Dray",
                        "giver_name": "Maren Halvorsen",
                        "turn_in_name": "Maren Halvorsen",
                        "next_step": "Refit your Dray at Stickney Yards (+coop/refit prospector)",
                        "next_instructions": "Use +coop/refit prospector with an empty hold.",
                        "ready_to_finish": false
                    },
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
                        "title": "Sell Carbon Ore",
                        "giver_name": "Kowalski",
                        "turn_in_name": "Kowalski",
                        "next_step": "Turn in to Kowalski",
                        "ready_to_finish": true,
                        "can_finish_now": true,
                        "finish_cmd": "+quest/finish q.sell"
                    }
                ]
            }),
        });

        // Ctrl-K + "next" surfaces suggested step (+coop/refit prospector) and prefills on Enter
        app.feed_input(b"\x0bnext");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+coop/refit prospector");

        // Escape clears input, then Ctrl-K + "cycle" switches tracked quest to the second active quest
        app.feed_input(b"\x1b");
        app.feed_input(b"\x0bcycle");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(
            app.quests_overlay.tracked_key.as_deref(),
            Some("tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore")
        );

        // Now tracked quest is ready to finish -> Ctrl-K + "complete" prefills +quest/finish q.sell
        app.feed_input(b"\x0bcomplete");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+quest/finish q.sell");
    }

    #[test]
    fn palette_surfaces_between_steps_next_guided_offer_and_sail_shortcut() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Ceres Freeport", "body": "ceres" }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "S1" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "title": "S2" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "S3" }
                ],
                "active": [],
                "available": []
            }),
        });

        // Off-station at Ceres between Steps 3 & 4 -> Ctrl-K + "sail" prefills +ship/plan stickney
        app.feed_input(b"\x0bsail");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+ship/plan stickney");

        // Escape clears line, then Ctrl-K + "route" prefills the station hop toward Berth Gallery
        app.feed_input(b"\x1b");
        app.feed_input(b"\x0broute");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert!(!app.line.text().is_empty());

        // Escape clears line, then Ctrl-K + "offer" opens the F11 Active pane with roadmap + Next Guided banner
        app.feed_input(b"\x1b");
        app.feed_input(b"\x0boffer");
        assert!(app.palette_open());
        assert_eq!(app.palette_entries(), vec!["/quests".to_string()]);
        app.feed_input(b"\r");
        assert!(app.quests_overlay.open);
        assert_eq!(app.quests_overlay.tab, QuestTab::Active);
    }

    #[test]
    fn palette_surfaces_secondary_ready_turn_in_first_and_quick_accept_for_room_offers() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_name": "Registry & Co-op Desk",
                "available": [{
                    "key": "q.offer",
                    "title": "Room Side Offer",
                    "giver_name": "Ilse Oduya-Brandt",
                    "accept_cmd": "+quest/accept #50=tok3"
                }],
                "active": [
                    {
                        "key": "q.first",
                        "title": "Tracked Active Step",
                        "next_step": "Run +coop/refit prospector",
                        "ready_to_finish": false,
                        "can_finish_now": false
                    },
                    {
                        "key": "q.second_ready",
                        "title": "Secondary Ready Turn-In",
                        "turn_in_name": "Ilse Oduya-Brandt",
                        "ready_to_finish": true,
                        "can_finish_now": true,
                        "finish_cmd": "+quest/finish #50=tok2"
                    }
                ]
            }),
        });

        // Without cycling away from q.first, Ctrl-K + "complete" immediately surfaces q.second_ready's finish command
        app.feed_input(b"\x0bcomplete");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+quest/finish #50=tok2");

        // Ctrl-K + "accept" immediately surfaces 1-click +quest/accept for the room offer
        app.feed_input(b"\x1b");
        app.feed_input(b"\x0baccept");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+quest/accept #50=tok3");

        // Ctrl-K + "quest" lists Complete BEFORE Available Offer
        app.feed_input(b"\x1b");
        app.feed_input(b"\x0bquest");
        let inserts = app.palette_entries();
        let finish_pos = inserts
            .iter()
            .position(|s| s == "+quest/finish #50=tok2")
            .expect("finish entry");
        let accept_pos = inserts
            .iter()
            .position(|s| s == "+quest/accept #50=tok3")
            .expect("accept entry");
        assert!(
            finish_pos < accept_pos,
            "ready turn-in must rank ahead of available accept: {inserts:?}"
        );
    }

    #[test]
    fn palette_surfaces_step6_ground_chart_post_mine_return_and_corridor_captain_jobs() {
        let mut app = app();

        // 1. Step 6 pre-mine -> Ctrl-K + "ground" prefills +chart/ground
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "next_step": "Scan a Ceres landing site and mine 1t carbon_ore.",
                    "checkpoints": [
                        {
                            "id": "scan_landing_site",
                            "title": "Complete a surface scan",
                            "instructions": "Run +tv/1 scan go",
                            "checked": false,
                            "live_ready": false
                        },
                        {
                            "id": "mine_carbon_ore",
                            "title": "Mine at least 1 tonne of carbon ore",
                            "instructions": "Run +tv/1 mine go",
                            "room_entry": "room.c07_exchange",
                            "checked": false,
                            "live_ready": false
                        }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.feed_input(b"\x0bground");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+chart/ground");

        // 2. Step 6 post-mine off-station -> Ctrl-K + "return" prefills +ship/plan ceres
        app.feed_input(b"\x1b");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "ready_to_finish": true,
                    "can_finish_now": false,
                    "turn_in_here": false,
                    "checkpoints": [
                        {
                            "id": "scan_landing_site",
                            "title": "Complete a surface scan",
                            "instructions": "Run +tv/1 scan go",
                            "checked": true,
                            "live_ready": true
                        },
                        {
                            "id": "mine_carbon_ore",
                            "title": "Mine at least 1 tonne of carbon ore",
                            "instructions": "Run +tv/1 mine go",
                            "room_entry": "room.c07_exchange",
                            "checked": true,
                            "live_ready": true
                        }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.feed_input(b"\x0breturn");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+ship/plan ceres");

        // 3. All 7 guided quests complete -> Ctrl-K + "jobs" prefills +market/jobs
        app.feed_input(b"\x1b");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [],
                "available": [],
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "S1" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "title": "S2" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "S3" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_04_return_haul", "title": "S4" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector", "title": "S5" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining", "title": "S6" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore", "title": "S7" }
                ]
            }),
        });
        app.feed_input(b"\x0bjobs");
        assert!(app.palette_open());
        app.feed_input(b"\r");
        assert_eq!(app.line.text(), "+market/jobs");
    }

    #[test]
    fn palette_cosurfaces_stowage_next_step_alongside_route_with_step_and_readiness_tags() {
        let mut app = app();
        // Default PortWalkState is at Ceres Freeport (room.c03_arrivals); Step 3 with 5/5t metals stowed
        // routes toward Boarding / Berth Gallery AND must co-surface +ship/plan stickney with [Step 3/7] & [PRE-FLIGHT OK].
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("port.trade"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "next_room_entry": "room.p07_receiving",
                    "next_step": "Sail to Stickney Yards",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy 5t metals at Ceres and deliver to Stickney Yards",
                        "instructions": "Buy 5t metals (+market/buy metals 5) then sail to Stickney Yards (+ship/plan stickney).",
                        "room_entry": "room.p07_receiving",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.sync_port_walk_quest_state();
        assert!(
            app.port_walk.next_quest_hop().is_some(),
            "expected live station route hop toward Boarding / Berth Gallery"
        );

        app.feed_input(b"\x0bquest");
        let entries = &app.palette.as_ref().expect("open palette").entries;
        let route_row = entries
            .iter()
            .find(|e| e.label.contains("[>] Walk ->") || e.label.contains("[>] Board Ship"))
            .expect("expected active route row");
        assert!(
            route_row.label.contains("[Step 3/7]"),
            "expected [Step 3/7] on route row: {}",
            route_row.label
        );
        assert!(
            route_row.detail.contains("[PRE-FLIGHT OK]"),
            "expected [PRE-FLIGHT OK] on route detail: {}",
            route_row.detail
        );
        let next_row = entries
            .iter()
            .find(|e| e.insert == "+ship/plan stickney")
            .expect("expected co-surfaced Next: +ship/plan stickney alongside route");
        assert!(
            next_row
                .label
                .contains("Next: Plan Stickney Yards [Step 3/7]"),
            "expected [Step 3/7] on co-surfaced Next row: {}",
            next_row.label
        );
        assert!(
            next_row.detail.contains("[PRE-FLIGHT OK]"),
            "expected [PRE-FLIGHT OK] on co-surfaced Next detail: {}",
            next_row.detail
        );

        // Between steps (1-3 complete, at Ceres) -> Sail -> Stickney Yards [Step 4/7]
        app.feed_input(b"\x1b\x15");
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [],
                "available": [],
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "S1" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "title": "S2" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "S3" }
                ]
            }),
        });
        app.feed_input(b"\x0bsail");
        let sail_entries = &app.palette.as_ref().expect("open palette").entries;
        assert!(
            sail_entries
                .iter()
                .any(|e| e.label.contains("Sail -> Stickney Yards [Step 4/7]")
                    && e.insert == "+ship/plan stickney"),
            "expected Sail -> Stickney Yards [Step 4/7], got {:?}",
            sail_entries
                .iter()
                .map(|e| (&e.label, &e.insert))
                .collect::<Vec<_>>()
        );
    }

    #[test]
    fn sailing_drawer_auto_selects_between_steps_next_guided_offer_port_and_clears_at_port() {
        let mut app = app();
        // Default PortWalkState starts at Ceres Freeport; Steps 1-3 complete -> Step 4 Jonas at Stickney Yards
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "S1" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "title": "S2" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "S3" }
                ],
                "active": [],
                "available": []
            }),
        });
        let hint = app
            .port_walk
            .quest_dest_hint()
            .expect("expected off-station Next Guided destination hint");
        assert_eq!(hint.port_id, "stickney");
        let mut queries = Vec::new();
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Sailing,
            &[],
            &mut queries,
            std::time::Instant::now(),
        );
        let out = app.port_walk.handle_key(
            crate::tui::keys::Key::Enter,
            false,
            false,
            &[],
            std::time::Instant::now(),
        );
        assert!(
            out.commands
                .iter()
                .any(|c| c == "+ship/order depart stickney" || c == "+ship/plan stickney"),
            "expected Sailing drawer to auto-select stickney, got {:?}",
            out.commands
        );

        // Once reading sky chart at Stickney Yards -> off-station Next Guided destination clears
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Stickney Yards", "body": "mars" }
                }
            }),
        });
        app.sync_port_walk_quest_state();
        assert!(app.port_walk.quest_dest_hint().is_none());
    }

    #[test]
    fn npc_talk_drawer_renders_quest_banner_and_q_hands_off_to_f11_quest_dialog() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Maren Halvorsen",
                    "marker": "available",
                    "symbol": "!",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "quest_title": "First Papers at the Registry"
                }],
                "available": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers at the Registry",
                    "giver_id": "#18",
                    "giver_name": "Maren Halvorsen",
                    "turn_in_id": "#19",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "accept_cmd": "+quest/accept #18=tok1"
                }],
                "active": [],
                "completed": []
            }),
        });

        let mut queries = Vec::new();
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            std::time::Instant::now(),
        );
        let backend = ratatui::backend::TestBackend::new(96, 16);
        let mut term = ratatui::Terminal::new(backend).expect("test terminal");
        term.draw(|f| app.port_walk.draw_modal_overlay(f, f.area(), true))
            .expect("draw npc drawer");
        let rendered: String = term
            .backend()
            .buffer()
            .content
            .iter()
            .map(|c| c.symbol())
            .collect();
        assert!(
            rendered
                .contains("[!] Quest Available: First Papers at the Registry (q: quest dialog)"),
            "expected quest banner in NPC Talk drawer: {rendered}"
        );

        let out = app.port_walk.handle_key(
            crate::tui::keys::Key::Char('q'),
            false,
            false,
            &[],
            std::time::Instant::now(),
        );
        assert!(!app.port_walk.drawer_open());
        assert_eq!(
            out.open_quest_for_npc,
            Some(("#18".to_string(), "Maren Halvorsen".to_string()))
        );
    }

    #[test]
    fn space_cockpit_status_bar_shows_between_steps_next_guided_dest_and_step_6_mining_hint() {
        let mut app = app();
        app.pixel.probe_sent(std::time::Instant::now());
        app.pixel.graphics_reply(true);
        app.active = CHART_SCREEN;
        let _ = app.feed_input(b"\x07");
        let _ = app.feed_input(b"v");
        let _ = app.feed_input(b"v");
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // Between Steps 3 & 4 at Ceres -> SpaceCockpit top status bar shows Stickney destination
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "S1" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "title": "S2" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "S3" }
                ],
                "active": [],
                "available": []
            }),
        });
        let dump_buf = |a: &mut TuiApp| -> String {
            let b = painted(a, 140, 34);
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };
        let next_txt = dump_buf(&mut app);
        assert!(
            next_txt.contains("[QUEST] Dest: Stickney Yards (+ship/plan stickney)"),
            "expected off-station Next Guided destination on SpaceCockpit status bar:\n{next_txt}"
        );

        // Active Step 6 surface mining -> SpaceCockpit status bar shows Quarry ground-wash hint
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": false, "live_ready": false },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": false, "live_ready": false }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        let mine_txt = dump_buf(&mut app);
        assert!(
            mine_txt.contains("[QUEST] Mine carbon_ore (Alt+q quarry, z: ground, l: carbon)"),
            "expected Step 6 mining hint on SpaceCockpit status bar:\n{mine_txt}"
        );

        // Once Step 6 mining completes -> SpaceCockpit transitions to Return: Ceres Freeport (+ship/plan ceres)
        // and text-mode CHART_SCREEN shows [Step 6/7] + Destination: Ceres Freeport (+ship/plan ceres)
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "ready_to_finish": false,
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        let ret_space_txt = dump_buf(&mut app);
        assert!(
            ret_space_txt.contains("Ceres Freeport (+ship/plan ceres)"),
            "expected post-mine return cue on SpaceCockpit status bar:\n{ret_space_txt}"
        );
        // Close Kitty pixel view -> text-mode CHART_SCREEN bar shows [Step 6/7] + Destination: Ceres Freeport
        let _ = app.feed_input(b"\x07");
        let text_chart_txt = dump_buf(&mut app);
        assert!(
            text_chart_txt.contains("[Step 6/7]"),
            "expected [Step 6/7] badge on CHART_SCREEN quest bar:\n{text_chart_txt}"
        );
        assert!(
            text_chart_txt.contains("Destination: Ceres Freeport")
                && text_chart_txt.contains("(+ship/plan ceres)"),
            "expected post-mine Ceres return on text-mode CHART_SCREEN:\n{text_chart_txt}"
        );
    }

    #[test]
    fn docking_view_status_bar_shows_quest_dock_approach_and_dock_verb() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        app.pixel.probe_sent(std::time::Instant::now());
        app.pixel.graphics_reply(true);
        app.active = CHART_SCREEN;
        let _ = app.feed_input(b"\x07");
        let _ = app.feed_input(b"v");
        let _ = app.feed_input(b"v");
        let _ = app.feed_input(b"v");
        assert_eq!(app.pixel.kind(), PictureKind::Docking);

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "next_room_entry": "room.p07_receiving",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Deliver 5t metals to Stickney Yards",
                        "instructions": "Run +ship/plan stickney and +market/sell.",
                        "room_entry": "room.p07_receiving",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        let dump_buf = |a: &mut TuiApp| -> String {
            let b = painted(a, 180, 34);
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // Idle Docking camera shows +helm/dock <port_id>
        let idle_txt = dump_buf(&mut app);
        assert!(
            idle_txt.contains("[QUEST DOCK] Stickney Yards (+helm/dock stickney)"),
            "expected idle Docking quest verb:\n{idle_txt}"
        );

        // Active 60 Hz docking session switches both top quest bar and Docking status bar to live Approach
        app.apply_event(&OutputEvent::Panel {
            feed: mush_pixel::docking::SPACE_DOCKING_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "session_id": "dock-stickney-1",
                "port_name": "Stickney Yards",
                "dz_mm": 12000,
                "vx_mmps": 0, "vy_mmps": 0, "vz_mmps": -200
            }),
        });
        assert!(app.pixel.docking_active());
        let live_txt = dump_buf(&mut app);
        assert!(
            live_txt.contains("[QUEST DOCK] [Step 3/7] Stickney Yards — Metals Down the Corridor"),
            "expected live Docking status bar approach hint with Step 3/7:\n{live_txt}"
        );

        // Post-mine Step 6 switches Docking status bar to Ceres Freeport return approach with [Step 6/7]
        app.apply_event(&OutputEvent::Panel {
            feed: QUESTS_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan site", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        let step6_dock_txt = dump_buf(&mut app);
        assert!(
            step6_dock_txt.contains(
                "[QUEST DOCK] [Step 6/7] Ceres Freeport — Scan, Sound, and Mine a Landing Site"
            ),
            "expected post-mine Step 6 Ceres return Docking bar:\n{step6_dock_txt}"
        );

        // Live stowage with 0t ore -> [RECOVER RIG FIRST] on Kitty Docking bar; 1t carbon_ore -> [ORE HOLD READY]
        app.apply_event(&OutputEvent::Panel {
            feed: "port.trade".into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        let step6_rec_txt = dump_buf(&mut app);
        assert!(
            step6_rec_txt.contains("[RECOVER RIG FIRST]"),
            "expected [RECOVER RIG FIRST] on live Docking bar:\n{step6_rec_txt}"
        );
        app.apply_event(&OutputEvent::Panel {
            feed: "port.trade".into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000, "tank_kg": 10000, "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        let step6_ore_txt = dump_buf(&mut app);
        assert!(
            step6_ore_txt.contains("[ORE HOLD READY]"),
            "expected [ORE HOLD READY] on live Docking bar:\n{step6_ore_txt}"
        );

        // Text-mode CHART_SCREEN (no Kitty picture) also switches its quest bar to live Quest Dock Approach with [ORE HOLD READY]
        let _ = app.feed_input(b"\x07");
        let text_mode_txt = dump_buf(&mut app);
        assert!(
            text_mode_txt.contains("[QUEST DOCK] Approach: Ceres Freeport"),
            "expected live text-mode CHART_SCREEN Quest Dock Approach bar:\n{text_mode_txt}"
        );
        assert!(
            text_mode_txt.contains("[Step 6/7]") && text_mode_txt.contains("[ORE HOLD READY]"),
            "expected [Step 6/7] and [ORE HOLD READY] on text-mode CHART_SCREEN Quest Dock Approach bar:\n{text_mode_txt}"
        );
    }

    #[test]
    fn sheet_displays_guided_quests_and_room_arrival_emits_notice() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("tacsim.sheet"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "ruleset": "tacsim",
                "character": "#5",
                "approved": true,
                "sections": [
                    { "label": "Identity", "fields": { "Callsign": "Maren" } }
                ]
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "q2",
                    "title": "Provisions and Reaction Mass",
                    "next_step": "Buy 2 provisions",
                    "next_room_entry": "room.c04_coop_registry",
                    "ready_to_finish": false,
                    "checkpoints": [
                        { "id": "cp1", "title": "Buy provisions", "checked": false, "live_ready": false }
                    ]
                }],
                "completed": [{ "key": "q1", "title": "First Berth" }]
            }),
        });

        // 1. Sheet screen (2) displays Guided Quests summary beneath sheet fields
        app.active = ScreenId(2);
        let sbuf = painted(&mut app, 120, 32);
        assert!(
            find_in(&sbuf, "Guided Quests", 0).is_some()
                && find_in(&sbuf, "Provisions and Reaction Mass (0/1)", 0).is_some()
                && find_in(&sbuf, "Completed: 1", 0).is_some(),
            "sheet screen must display Guided Quests summary:\n{}",
            dump(&sbuf)
        );

        // 2. Initial room hydration does not fire arrival notice, moving to objective room does
        let make_room = |id: &str, name: &str, entry: &str| {
            let mut ambient = std::collections::BTreeMap::new();
            ambient.insert(
                "atlas".into(),
                serde_json::json!({ "pack": "neighborhood.ceres_freeport", "entry": entry }),
            );
            OutputEvent::Room(RoomView {
                id: id.into(),
                name: name.into(),
                desc: RichText::plain("Station deck."),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient,
            })
        };
        app.apply_event(&make_room(
            "#10",
            "Port Watch Arrivals",
            "room.c03_arrivals",
        ));
        assert!(
            !app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains("[QUEST] Arrived at objective:")
            }),
            "initial room must not emit arrival callout"
        );
        app.apply_event(&make_room(
            "#11",
            "Co-op Registry",
            "room.c04_coop_registry",
        ));
        assert!(
            app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains("[QUEST] Arrived at objective: Co-op Registry")
            }),
            "moving into tracked quest objective room must emit [QUEST] arrival notice"
        );

        // 3. Between guided steps (Step 1 done, Step 2 not yet accepted): moving into
        //    Ilse's Registry room emits Next Guided Step (2/7) arrival notice
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [],
                "available": [],
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "First Papers" }
                ]
            }),
        });
        app.apply_event(&make_room(
            "#15",
            "Registry & Co-op Desk",
            "room.c05_registry",
        ));
        assert!(
            app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains("[QUEST] Next Guided Step (2/7) [!]: Speak with Ilse Oduya-Brandt in Registry & Co-op Desk (F11)")
            }),
            "moving into between-steps Next Guided giver room must emit arrival notice"
        );

        // 4. Cross-port Step 3 at Ceres: 0/5t metals -> Exchange Hall emits objective arrival;
        //    after loading 5/5t metals -> Berth Gallery emits Board Ship (+ship/board) arrival.
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "next_room_entry": "room.p07_receiving",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy 5 tonnes of metals at Ceres and deliver to Stickney",
                        "instructions": "Buy 5 metals and +market/sell at Stickney.",
                        "room_entry": "room.p07_receiving",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100000,
                        "tank_kg": 10000, "tank_limit_kg": 80000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&make_room("#17", "Exchange Hall", "room.c07_exchange"));
        assert!(
            app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains("[QUEST] [Step 3/7] Arrived at objective: Exchange Hall")
            }),
            "entering Exchange Hall while procuring Step 3 metals must emit [Step 3/7] arrival notice"
        );

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5000, "cargo_limit_kg": 100000,
                        "tank_kg": 10000, "tank_limit_kg": 80000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        app.apply_event(&make_room(
            "#19",
            "Visiting Berth Gallery",
            "room.c01_berth_gallery",
        ));
        assert!(
            app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains(
                    "[QUEST] [Step 3/7] Board Ship here: Visiting Berth Gallery (+ship/board)",
                )
            }),
            "entering Berth Gallery once cargo is loaded must emit [Step 3/7] Board Ship notice"
        );

        // 5. Step 6 post-mine with 0t ore stowed: stepping into Vehicle Bay aboard a Dray-P emits Recover Rig arrival notice
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "ready_to_finish": true,
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100000,
                        "tank_kg": 10000, "tank_limit_kg": 80000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        let mut bay_ambient = std::collections::BTreeMap::new();
        bay_ambient.insert(
            SmolStr::new_static("tacsim"),
            serde_json::json!({
                "mode": "interior",
                "room": "bay",
                "hull_name": "SS Prospector",
                "unit": "dray_p",
                "settled_pad": true
            }),
        );
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#41".into(),
            name: "Vehicle Bay".into(),
            desc: RichText::plain("Prospector vehicle bay."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: bay_ambient,
        }));
        assert!(
            app.scrollback.iter().any(|e| {
                let s: String = e.body.iter().map(|sp| sp.content.as_ref()).collect();
                s.contains("[QUEST] [Step 6/7] Recover Rig here: Vehicle Bay (+tv/1 recover go)")
            }),
            "entering Vehicle Bay during Step 6 rig recovery must emit Recover Rig arrival notice"
        );
    }

    #[test]
    fn quest_overlay_shows_guided_tour_progress_and_prefills_suggested_command() {
        let mut app = app();
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                    "title": "Refit the Dray for Surface Mining",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_step": "Run +coop/refit prospector at Registry",
                    "checkpoints": [{
                        "id": "refit_dray_p",
                        "title": "Refit your Dray into a Dray-P prospector",
                        "instructions": "Run +coop/refit prospector.",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "completed": [
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll", "title": "Step 1" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel", "title": "Step 2" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "title": "Step 3" },
                    { "key": "tacsim.quests.guided_onboarding/quest.guide_04_return_haul", "title": "Step 4" }
                ]
            }),
        });

        app.feed_input(b"\x1b[23~"); // F11 opens Quest Overlay
        assert!(app.quests_overlay.open);
        let qbuf = painted(&mut app, 130, 36);
        assert!(
            find_in(&qbuf, "Tour [####>--] 4/7", 0).is_some()
                && find_in(&qbuf, "+coop/refit prospector", 0).is_some(),
            "quest overlay must display 7-step guided tour progress bar and suggested command:\n{}",
            dump(&qbuf)
        );

        // Pressing 'p' closes overlay, enters Input mode, and prefills +coop/refit prospector
        let out = app.feed_input(b"p");
        assert!(out.submit.is_empty(), "prefill must not blind-submit");
        assert!(!app.quests_overlay.open);
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.input_text(), "+coop/refit prospector");
    }

    #[test]
    fn room_exits_and_space_cockpit_show_quest_breadcrumbs_and_destination_hud() {
        let mut app = app();

        // 1. Track a quest whose next room is Registry & Co-op Desk (2 hops from Arrivals)
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers",
                    "next_step": "Enroll at Registry & Co-op Desk",
                    "next_room_entry": "room.c05_registry",
                    "next_room_name": "Registry & Co-op Desk",
                    "checkpoints": [{
                        "id": "enroll_coop",
                        "title": "Enroll in Co-op",
                        "room_entry": "room.c05_registry",
                        "room_name": "Registry & Co-op Desk",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });

        // 2. Arrive at Visiting Berth Gallery; the Exits scrollback row marks Pressure Lobby [Q]
        let mut ambient = std::collections::BTreeMap::new();
        ambient.insert(
            "atlas".into(),
            serde_json::json!({
                "pack": "neighborhood.ceres_freeport",
                "entry": "room.c01_berth_gallery"
            }),
        );
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Visiting Berth Gallery".into(),
            desc: RichText::plain("Berth gallery."),
            exits: vec![
                ExitRef {
                    name: "Pressure Lobby".into(),
                    aliases: vec!["n".into(), "north".into()],
                },
                ExitRef {
                    name: "Cargo Airlock".into(),
                    aliases: vec!["east".into()],
                },
            ],
            contents: Vec::new(),
            zone: None,
            ambient,
        }));

        let exits_line = app
            .scrollback
            .iter()
            .map(|e| {
                e.body
                    .iter()
                    .map(|s| s.content.as_ref())
                    .collect::<String>()
            })
            .find(|line| line.starts_with("Exits"))
            .expect("expected rendered Exits line in scrollback");
        assert!(
            exits_line.contains("[Q] Pressure Lobby"),
            "expected [Q] quest route breadcrumb on Pressure Lobby exit: {exits_line}"
        );
        assert!(
            !exits_line.contains("[Q] Cargo Airlock"),
            "off-path exit must not be tagged [Q]: {exits_line}"
        );

        // 3. Space Cockpit pixel HUD status bar surfaces active quest destination port
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Run Metals to Stickney Yards",
                    "next_step": "Sail to Stickney Yards (+ship/plan stickney)",
                    "checkpoints": [{
                        "id": "sail_stickney",
                        "title": "Sail to Stickney Yards",
                        "instructions": "Run +ship/plan stickney and depart.",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        assert_eq!(
            app.port_walk.quest_dest_hint().map(|d| d.port_id.as_str()),
            Some("stickney")
        );
    }

    #[test]
    fn quarry_screen_quest_bar_shows_next_key_drive_pocket_starter_site_and_post_mine_return() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(SITE_MAP_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "width": 10,
                "height": 10,
                "site": {
                    "family": "carbon",
                    "readings": [
                        { "target": "B", "line": "B · 140 m N — rich carbon_ore pocket" }
                    ]
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(BODY_GROUND_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "width": 56,
                "height": 28,
                "ground": {
                    "sites": [
                        { "venue": "commons", "site": "Freeport Commons", "here": false, "best": null, "best_line": "", "tenure": "open" }
                    ]
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "+tv/1 sound go", "checked": false, "live_ready": false },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": false, "live_ready": false }
                    ]
                }]
            }),
        });

        app.active = QUARRY_SCREEN;
        let qbuf = painted(&mut app, 220, 32);
        let text = dump(&qbuf);
        assert!(text.contains("Next: x(sound)"), "{text}");
        assert!(text.contains("Drive: d B"), "{text}");
        assert!(
            text.contains("Site: [!] Freeport Commons (+ship/plan commons)"),
            "{text}"
        );

        // Post-mine with 0t in hold -> [RECOVER RIG FIRST] + Next: Recover Rig (+tv/1 recover go), suppresses premature Return: Ceres Freeport
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "stowage": {
                        "cargo_kg": 0,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "ready_to_finish": false,
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }]
            }),
        });
        let qbuf_rec = painted(&mut app, 240, 32);
        let text_rec = dump(&qbuf_rec);
        assert!(text_rec.contains("[Step 6/7]"), "{text_rec}");
        assert!(text_rec.contains("[RECOVER RIG FIRST]"), "{text_rec}");
        assert!(
            text_rec.contains("Next: Recover Rig (+tv/1 recover go)"),
            "{text_rec}"
        );
        assert!(
            !text_rec.contains("Return: Ceres Freeport"),
            "must not show premature return before rig recovery: {text_rec}"
        );
        assert!(
            !text_rec.contains("Recover: +tv/1 recover go"),
            "must not duplicate Recover prep line: {text_rec}"
        );

        // Post-mine after rig recovery (2t carbon_ore stowed) -> [ORE HOLD READY] + Return: Ceres Freeport (+ship/plan ceres), hides redundant Recover
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "stowage": {
                        "cargo_kg": 2000,
                        "items": [
                            { "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 2 }
                        ]
                    }
                }
            }),
        });
        let qbuf2 = painted(&mut app, 240, 32);
        let text2 = dump(&qbuf2);
        assert!(text2.contains("[Step 6/7]"), "{text2}");
        assert!(
            text2.contains("Hold: 2t carbon ore [ORE HOLD READY]"),
            "{text2}"
        );
        assert!(
            text2.contains("Return: Ceres Freeport (+ship/plan ceres)"),
            "{text2}"
        );
        assert!(
            !text2.contains("Recover: +tv/1 recover go"),
            "must hide redundant Recover hint once ore is stowed: {text2}"
        );
    }

    #[test]
    fn status_bar_renders_live_turnin_and_offer_quest_badges() {
        let mut app = app();
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#11",
                    "npc_name": "Maren Halvorsen",
                    "marker": "available",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "quest_title": "First Papers"
                }],
                "available": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers",
                    "giver_name": "Maren Halvorsen",
                    "accept_cmd": "+quest/accept #11 tok"
                }]
            }),
        });
        let offer_txt = dump(&painted(&mut app, 180, 24));
        assert!(
            offer_txt.contains("[!] Maren Halvorsen: Offer [Step 1/7] (F11)"),
            "{offer_txt}"
        );

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "turn_in",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "quest_title": "First Papers"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "can_finish_now": true,
                    "finish_cmd": "+quest/finish #18 tok"
                }]
            }),
        });
        let turnin_txt = dump(&painted(&mut app, 180, 24));
        assert!(
            turnin_txt.contains("[?] Ilse Oduya-Brandt: Turn-In [Step 1/7] (F11)"),
            "{turnin_txt}"
        );
    }

    #[test]
    fn guided_auto_track_and_cycle_tracked_isolate_port_walk_quest_state() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [
                    {
                        "key": "q.side_deimos",
                        "title": "Deliver Water Ice to Deimos",
                        "category": "optional",
                        "next_room_entry": "room.d02_concourse",
                        "checkpoints": [{
                            "id": "deliver_water_ice",
                            "title": "Deliver 3t water ice to Voltaire Anchorage",
                            "instructions": "Run +ship/plan deimos and +market/sell water_ice.",
                            "room_entry": "room.d02_concourse",
                            "checked": false,
                            "live_ready": false
                        }]
                    },
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                        "title": "Scan, Sound, and Mine a Landing Site",
                        "category": "guided",
                        "next_room_entry": "room.c07_exchange",
                        "checkpoints": [
                            { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": false, "live_ready": false },
                            { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": false, "live_ready": false }
                        ]
                    }
                ],
                "available": [],
                "completed": []
            }),
        });

        // Auto-track prefers Guided Step 6 even though side job is first
        assert_eq!(
            app.quests_overlay.tracked_key.as_deref(),
            Some("tacsim.quests.guided_onboarding/quest.guide_06_surface_mining")
        );
        assert!(app.port_walk.quest_dest_hint().is_none());

        // Cycle to side job -> port_walk flips cleanly to Deimos without mining leakage
        app.quests_overlay.cycle_tracked(&app.quests_snap);
        app.sync_port_walk_quest_state();
        assert_eq!(
            app.quests_overlay.tracked_key.as_deref(),
            Some("q.side_deimos")
        );
        assert_eq!(
            app.port_walk.quest_dest_hint().map(|d| d.port_id.as_str()),
            Some("deimos")
        );
    }

    #[test]
    fn palette_prioritizes_guided_offers_and_appends_step_badges() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan and Mine",
                    "category": "guided",
                    "next_step": "Enter Vehicle Bay",
                    "checkpoints": []
                }],
                "available": [
                    {
                        "key": "quest.side_barge",
                        "title": "Side Barge Audit",
                        "category": "optional",
                        "giver_name": "Harbor Clerk",
                        "accept_cmd": "+quest/accept #40=side1"
                    },
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                        "title": "First Papers",
                        "category": "guided",
                        "giver_name": "Maren Halvorsen",
                        "accept_cmd": "+quest/accept #18=guide1"
                    }
                ],
                "completed": []
            }),
        });

        app.feed_input(b"\x0bquest");
        assert!(app.palette_open());
        let labels: Vec<&str> = app
            .palette
            .as_ref()
            .expect("palette open")
            .entries
            .iter()
            .map(|e| e.label.as_str())
            .collect();
        let active_idx = labels
            .iter()
            .position(|l| l.contains("Scan and Mine [Step 6/7]"))
            .expect("expected active [Step 6/7]");
        let guided_offer_idx = labels
            .iter()
            .position(|l| l.contains("[!] First Papers [Step 1/7]"))
            .expect("expected guided offer [Step 1/7]");
        let side_offer_idx = labels
            .iter()
            .position(|l| l.contains("[!] Side Barge Audit"))
            .expect("expected side offer");
        assert!(
            guided_offer_idx < side_offer_idx,
            "expected guided offer ahead of side offer: {labels:?}"
        );
        assert!(active_idx < guided_offer_idx, "{labels:?}");
    }

    #[test]
    fn quarry_screen_distinguishes_recover_rig_first_vs_ore_hold_ready() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Mined ore still in rig hopper (hold 0t)
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "stowage": { "cargo_kg": 0, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Surface scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound pocket", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }]
            }),
        });
        app.active = QUARRY_SCREEN;
        let text1 = dump(&painted(&mut app, 260, 32));
        assert!(text1.contains("[RECOVER RIG FIRST]"), "{text1}");
        assert!(
            text1.contains("Next: Recover Rig (+tv/1 recover go)"),
            "{text1}"
        );
        assert!(
            !text1.contains("[PRE-FLIGHT OK]") && !text1.contains("[CHECK BEFORE UNDOCK]"),
            "must not show return pre-flight before rig recovery:\n{text1}"
        );

        // 2. Rig recovered -> 1t carbon_ore in ship hold, 0 fuel/stores -> [ORE HOLD READY] + [CHECK BEFORE UNDOCK]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 0,
                        "stores_days": 0,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        let text2 = dump(&painted(&mut app, 260, 32));
        assert!(text2.contains("[ORE HOLD READY]"), "{text2}");
        assert!(!text2.contains("[RECOVER RIG FIRST]"), "{text2}");
        assert!(
            text2.contains("[CHECK BEFORE UNDOCK] Fuel 0t | Stores 0d"),
            "expected [CHECK BEFORE UNDOCK] when fuel/stores empty:\n{text2}"
        );

        // 3. Fuel + provisions stocked -> [PRE-FLIGHT OK] Fuel 10t | Stores 10d
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        let text3 = dump(&painted(&mut app, 260, 32));
        assert!(text3.contains("[ORE HOLD READY]"), "{text3}");
        assert!(
            text3.contains("[PRE-FLIGHT OK] Fuel 10t | Stores 10d"),
            "expected [PRE-FLIGHT OK] once fuel & stores ready:\n{text3}"
        );
    }

    #[test]
    fn chart_screen_shows_preflight_before_departure_and_quest_arrived_at_destination() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "stowage": {
                        "cargo_kg": 5000,
                        "tank_kg": 0,
                        "stores_days": 0,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "next_room_entry": "room.p07_receiving",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Deliver 5t metals to Stickney Yards",
                        "instructions": "+ship/plan stickney and sell metals.",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Ceres Freeport", "body": "ceres" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        app.active = CHART_SCREEN;

        // 1. Origin port with 0 fuel/stores -> Destination + [CHECK BEFORE UNDOCK]
        let txt1 = dump(&painted(&mut app, 240, 28));
        assert!(txt1.contains("Destination: Stickney Yards"), "{txt1}");
        assert!(txt1.contains("[CHECK BEFORE UNDOCK]"), "{txt1}");

        // 2. Arrived at Stickney Yards -> [QUEST ARRIVED] At Stickney Yards
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Stickney Yards", "body": "stickney" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        let txt2 = dump(&painted(&mut app, 240, 28));
        assert!(txt2.contains("[QUEST ARRIVED]"), "{txt2}");
        assert!(txt2.contains("At Stickney Yards"), "{txt2}");
        assert!(!txt2.contains("[CHECK BEFORE UNDOCK]"), "{txt2}");

        let find_fg = |b: &ratatui::buffer::Buffer, needle: &str| -> Option<Color> {
            for y in 0..b.area.height {
                let row: String = (0..b.area.width).map(|x| b[(x, y)].symbol()).collect();
                if let Some(col) = row.find(needle) {
                    return Some(b[(col as u16, y)].fg);
                }
            }
            None
        };

        // 3. Step 6 post-mine with 0t carbon_ore stowed -> LightRed [RECOVER RIG FIRST] (+tv/1 recover go),
        //    suppressing premature [QUEST ARRIVED] even when vantage port is Ceres Freeport and ready_to_finish is true
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "ready_to_finish": true,
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                    ]
                }]
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Ceres Freeport", "body": "ceres" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        let buf3 = painted(&mut app, 240, 28);
        let txt3 = dump(&buf3);
        assert!(txt3.contains("[RECOVER RIG FIRST]"), "{txt3}");
        assert!(txt3.contains("(+tv/1 recover go)"), "{txt3}");
        assert!(txt3.contains("[Step 6/7]"), "{txt3}");
        assert!(!txt3.contains("[QUEST ARRIVED]"), "{txt3}");
        assert!(!txt3.contains("(+ship/plan ceres)"), "{txt3}");
        assert_eq!(
            find_fg(&buf3, "[RECOVER RIG FIRST]"),
            Some(Color::LightRed),
            "chart top bar [RECOVER RIG FIRST] should render in LightRed"
        );

        // 4. Rig recovered (1t carbon_ore stowed) while away at Freeport Commons -> Green [ORE HOLD READY] Return: Ceres Freeport
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Freeport Commons", "body": "commons" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        let buf4 = painted(&mut app, 240, 28);
        let txt4 = dump(&buf4);
        assert!(txt4.contains("[ORE HOLD READY]"), "{txt4}");
        assert!(txt4.contains("Return: Ceres Freeport"), "{txt4}");
        assert!(txt4.contains("(+ship/plan ceres)"), "{txt4}");
        assert!(txt4.contains("[PRE-FLIGHT OK]"), "{txt4}");
        assert_eq!(
            find_fg(&buf4, "[ORE HOLD READY]"),
            Some(Color::Green),
            "chart top bar [ORE HOLD READY] should render in Green"
        );
    }

    #[test]
    fn space_cockpit_status_bar_shows_preflight_arrived_and_step6_rig_recovery() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // Enter ship Bridge and switch to Kitty SpaceCockpit picture on Screen 1
        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#20".into(),
            name: "Bridge".into(),
            zone: None,
            desc: mush_proto::RichText::plain("Bridge."),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": true,
                    "port": "ceres"
                }),
            )]),
        }));
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.active = CHART_SCREEN;
        let _ = app.feed_input(b"\x07");
        let _ = app.feed_input(b"v");
        let _ = app.feed_input(b"v");
        assert_eq!(app.pixel.kind(), PictureKind::SpaceCockpit);

        // 1. Step 3 with 0t metals at Ceres -> [CHECK HOLD]; 5t metals -> [PRE-FLIGHT OK]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 12, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "next_room_entry": "room.p07_receiving",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy 5t metals and deliver to Stickney Yards",
                        "instructions": "+ship/plan stickney and sell 5t metals.",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        let s3_missing = dump(&painted(&mut app, 220, 28));
        assert!(
            s3_missing
                .contains("Dest: Stickney Yards (+ship/plan stickney) [Step 3/7] [CHECK HOLD]"),
            "{s3_missing}"
        );

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5000,
                        "tank_kg": 10000,
                        "stores_days": 12,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        let s3_ok = dump(&painted(&mut app, 220, 28));
        assert!(
            s3_ok.contains("Dest: Stickney Yards (+ship/plan stickney) [Step 3/7] [PRE-FLIGHT OK]"),
            "{s3_ok}"
        );

        // 2. Docked at Stickney Yards -> [QUEST ARRIVED] At Stickney Yards (+ship/leave)
        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#20".into(),
            name: "Bridge".into(),
            zone: None,
            desc: mush_proto::RichText::plain("Bridge."),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "dray",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": true,
                    "port": "stickney"
                }),
            )]),
        }));
        let s3_arrived = dump(&painted(&mut app, 220, 28));
        assert!(
            s3_arrived.contains("[QUEST ARRIVED] At Stickney Yards (+ship/leave) [Step 3/7]"),
            "{s3_arrived}"
        );

        // 3. Step 6 post-mine on landing pad: 0t carbon_ore -> [RECOVER RIG FIRST]; 1t stowed -> [ORE HOLD READY]
        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#20".into(),
            name: "Bridge".into(),
            zone: None,
            desc: mush_proto::RichText::plain("Bridge."),
            contents: Vec::new(),
            exits: Vec::new(),
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "unit": "dray_p",
                    "room": "bridge",
                    "hull_name": "Salt Moth",
                    "docked": false,
                    "settled_pad": true,
                    "port": "ceres"
                }),
            )]),
        }));
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 12, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "instructions": "+tv/1 scan go", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "instructions": "+tv/1 sound go", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "instructions": "+tv/1 mine go", "checked": true, "live_ready": true }
                    ]
                }]
            }),
        });
        let s6_recover = dump(&painted(&mut app, 220, 28));
        assert!(
            s6_recover.contains("[RECOVER RIG FIRST] Recover Rig (+tv/1 recover go) [Step 6/7]"),
            "{s6_recover}"
        );

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 12,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        let s6_ready = dump(&painted(&mut app, 220, 28));
        assert!(
            s6_ready
                .contains("[ORE HOLD READY] Return: Ceres Freeport (+ship/plan ceres) [Step 6/7]"),
            "{s6_ready}"
        );
    }

    #[test]
    fn command_palette_surfaces_stowage_preflight_tags_and_step6_rig_recovery_guard() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        // 1. Step 3 with 0/5 metals -> Buy Cargo (+market/list) with [CHECK BEFORE UNDOCK]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "next_step": "Buy 5t metals and deliver to Stickney Yards",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy and deliver 5t metals to Stickney Yards",
                        "instructions": "Buy 5t metals (+market/buy metals 5) then sail to Stickney Yards (+ship/plan stickney) and sell.",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        app.feed_input(b"\x0bnext");
        let entries = &app.palette.as_ref().expect("palette open").entries;
        let buy = entries
            .iter()
            .find(|e| e.insert == "+market/list")
            .expect("expected Buy Cargo entry");
        assert!(buy.label.contains("Buy Cargo (+market/list)"), "{buy:?}");
        assert!(buy.detail.contains("[CHECK BEFORE UNDOCK]"), "{buy:?}");
        app.feed_input(b"\x1b");
        app.line.clear();

        // 2. Load 5t metals -> Plan Stickney Yards (+ship/plan stickney) with [PRE-FLIGHT OK]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        app.feed_input(b"\x0bnext");
        let entries2 = &app.palette.as_ref().expect("palette open").entries;
        let sail = entries2
            .iter()
            .find(|e| e.insert == "+ship/plan stickney")
            .unwrap_or_else(|| panic!("expected Plan Stickney Yards entry, got: {entries2:?}"));
        assert!(sail.label.contains("Plan Stickney Yards"), "{sail:?}");
        assert!(sail.detail.contains("[PRE-FLIGHT OK]"), "{sail:?}");
        app.feed_input(b"\x1b");
        app.line.clear();

        // 3. Step 6 post-mine with 0t ore stowed -> Recover Rig First [RECOVER RIG FIRST] (+tv/1 recover go), no premature +ship/plan ceres
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "ready_to_finish": true,
                    "can_finish_now": false,
                    "turn_in_here": false,
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "room_entry": "room.c07_exchange", "checked": true, "live_ready": true }
                    ]
                }]
            }),
        });
        app.feed_input(b"\x0brecover");
        let entries3 = &app.palette.as_ref().expect("palette open").entries;
        let rec = entries3
            .iter()
            .find(|e| e.insert == "+tv/1 recover go")
            .unwrap_or_else(|| panic!("expected Recover Rig First entry, got: {entries3:?}"));
        assert!(rec.label.contains("[RECOVER RIG FIRST]"), "{rec:?}");
        app.feed_input(b"\x1b");
        app.line.clear();
        app.feed_input(b"\x0breturn");
        let entries3_ret = &app.palette.as_ref().expect("palette open").entries;
        assert!(
            !entries3_ret.iter().any(|e| e.insert == "+ship/plan ceres"),
            "Must not offer premature +ship/plan ceres before rig recovery: {entries3_ret:?}"
        );
        app.feed_input(b"\x1b");
        app.line.clear();

        // 4. Step 6 after rig recovery (1t carbon_ore stowed) -> Return -> Ceres Freeport [ORE HOLD READY]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        app.feed_input(b"\x0breturn");
        let entries4 = &app.palette.as_ref().expect("palette open").entries;
        let ret = entries4
            .iter()
            .find(|e| e.insert == "+ship/plan ceres")
            .unwrap_or_else(|| {
                panic!("expected Return -> Ceres Freeport entry, got: {entries4:?}")
            });
        assert!(
            ret.label
                .contains("Return -> Ceres Freeport [ORE HOLD READY]"),
            "{ret:?}"
        );
    }

    #[test]
    fn npc_talk_drawer_renders_live_quest_brief_and_dispatches_accept_and_complete_hotkeys() {
        use crate::tui::port_walk::{PortDrawerKind, PortWalkState};

        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let now = Instant::now();
        let draw_npc = |pw: &mut PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(112, 16);
            let mut term = ratatui::Terminal::new(backend).expect("term");
            term.draw(|f| pw.draw_drawer_box(f, f.area(), true))
                .expect("draw");
            term.backend()
                .buffer()
                .content
                .iter()
                .map(|c| c.symbol())
                .collect()
        };

        // 1. Available Step 1 offer from Maren -> Talk drawer shows objective + reward + [a:Accept Now], 'a' emits accept_cmd & closes
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#11",
                    "npc_name": "Maren Halvorsen",
                    "marker": "available",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "quest_title": "First Papers at the Registry"
                }],
                "available": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers at the Registry",
                    "giver_id": "#11",
                    "giver_name": "Maren Halvorsen",
                    "accept_cmd": "+quest/accept #11=tok1",
                    "reward_summary": "Guided Tour Step 1/7",
                    "checkpoints": [{
                        "id": "enroll_coop",
                        "title": "Enroll your Dray hull with Ilse",
                        "instructions": "+coop/enroll <name>",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "active": [],
                "completed": []
            }),
        });
        let mut queries = Vec::new();
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut queries, now);
        let offer_txt = draw_npc(&mut app.port_walk);
        assert!(offer_txt.contains("[a:Accept Now]"), "{offer_txt}");
        assert!(
            offer_txt.contains("Objective: Enroll your Dray hull with Ilse"),
            "{offer_txt}"
        );
        assert!(
            offer_txt.contains("Reward: Guided Tour Step 1/7"),
            "{offer_txt}"
        );

        let accept_out = app
            .port_walk
            .handle_key(Key::Char('a'), false, false, &[], now);
        assert_eq!(accept_out.commands, vec!["+quest/accept #11=tok1"]);
        assert!(!app.port_walk.drawer_open());

        // 2. Active Step 5 refit with cargo/stores aboard -> Talk drawer shows Next + [REFIT CHECK]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 2000,
                        "tank_kg": 12000,
                        "stores_days": 4,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 2 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "in_progress",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                    "quest_title": "Refit the Dray for Surface Mining"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                    "title": "Refit the Dray for Surface Mining",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_step": "Empty hold and run +coop/refit prospector",
                    "checkpoints": [{
                        "id": "refit_dray_p",
                        "title": "Refit Dray-P",
                        "instructions": "Empty hold and run +coop/refit prospector.",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut queries, now);
        let refit_txt = draw_npc(&mut app.port_walk);
        assert!(
            refit_txt.contains("Next: Empty hold and run +coop/refit prospector"),
            "{refit_txt}"
        );
        assert!(refit_txt.contains("[REFIT CHECK]"), "{refit_txt}");

        // 3. Turn-in ready quest -> shows [f:Complete Now], 'f' emits finish_cmd & closes
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "turn_in",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                    "quest_title": "Stock the Locker and Tanks"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
                    "title": "Stock the Locker and Tanks",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "ready_to_finish": true,
                    "can_finish_now": true,
                    "finish_cmd": "+quest/finish #18=tok2",
                    "next_step": "Report to Ilse",
                    "checkpoints": []
                }],
                "available": [],
                "completed": []
            }),
        });
        let finish_txt = draw_npc(&mut app.port_walk);
        assert!(finish_txt.contains("[f:Complete Now]"), "{finish_txt}");
        let fin_out = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(fin_out.commands, vec!["+quest/finish #18=tok2"]);
        assert!(!app.port_walk.drawer_open());

        // 4. Step 6 post-mine with ready_to_finish=true & can_finish_now=true but 0t carbon_ore stowed
        //    -> LightRed [!] Recover Rig First + [f:Recover Rig (+tv/1 recover go)], suppresses premature turn-in
        let draw_npc_buf =
            |pw: &mut crate::tui::port_walk::PortWalkState| -> ratatui::buffer::Buffer {
                let backend = ratatui::backend::TestBackend::new(140, 16);
                let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
                terminal
                    .draw(|f| pw.draw_drawer_box(f, f.area(), true))
                    .expect("draw npc drawer");
                terminal.backend().buffer().clone()
            };
        let find_fg = |b: &ratatui::buffer::Buffer, needle: &str| -> Option<Color> {
            for y in 0..b.area.height {
                let row: String = (0..b.area.width).map(|x| b[(x, y)].symbol()).collect();
                if let Some(col) = row.find(needle) {
                    return Some(b[(col as u16, y)].fg);
                }
            }
            None
        };
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "turn_in",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "quest_title": "Scan, Sound, and Mine a Landing Site"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "ready_to_finish": true,
                    "can_finish_now": false,
                    "finish_cmd": "+quest/finish #18=tok6",
                    "next_step": "Recover rig and report back",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut queries, now);
        let rec_buf = draw_npc_buf(&mut app.port_walk);
        let rec_txt: String = rec_buf.content.iter().map(|c| c.symbol()).collect();
        assert!(rec_txt.contains("[!] Recover Rig First"), "{rec_txt}");
        assert!(
            rec_txt.contains("[f:Recover Rig (+tv/1 recover go)]"),
            "{rec_txt}"
        );
        assert!(rec_txt.contains("[RECOVER RIG FIRST]"), "{rec_txt}");
        assert!(!rec_txt.contains("[?] Turn In Quest"), "{rec_txt}");
        assert!(!rec_txt.contains("[f:Complete Now]"), "{rec_txt}");
        assert_eq!(
            find_fg(&rec_buf, "[!] Recover Rig First"),
            Some(Color::LightRed)
        );
        assert_eq!(
            find_fg(&rec_buf, "[RECOVER RIG FIRST]"),
            Some(Color::LightRed)
        );
        let rec_out = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(rec_out.commands, vec!["+tv/1 recover go"]);

        app.quests_snap.active[0].can_finish_now = true;
        // Once 1t carbon_ore is stowed -> Green [?] Turn In Quest + [f:Complete Now] resumes
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut queries, now);
        let ok_buf = draw_npc_buf(&mut app.port_walk);
        let ok_txt: String = ok_buf.content.iter().map(|c| c.symbol()).collect();
        assert!(ok_txt.contains("[?] Turn In Quest"), "{ok_txt}");
        assert!(ok_txt.contains("[f:Complete Now]"), "{ok_txt}");
        assert_eq!(find_fg(&ok_buf, "[?] Turn In Quest"), Some(Color::Green));
        let ok_out = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(ok_out.commands, vec!["+quest/finish #18=tok6"]);
    }

    #[test]
    fn palette_guards_step6_premature_finish_and_colors_recover_rig_lightred() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let draw_palette_buf = |app: &TuiApp| -> ratatui::buffer::Buffer {
            let backend = ratatui::backend::TestBackend::new(100, 20);
            let mut terminal = ratatui::Terminal::new(backend).expect("test terminal");
            terminal
                .draw(|f| app.draw_palette(f, f.area()))
                .expect("draw palette");
            terminal.backend().buffer().clone()
        };
        let find_fg = |buf: &ratatui::buffer::Buffer, needle: &str| -> Option<Color> {
            for y in 0..buf.area.height {
                let row: String = (0..buf.area.width).map(|x| buf[(x, y)].symbol()).collect();
                if let Some(col) = row.find(needle) {
                    return Some(buf[(col as u16, y)].fg);
                }
            }
            None
        };

        // 1. Step 6 with the rig out and 0t carbon_ore stowed ->
        //    suppresses premature +quest/finish, promotes LightRed [!] Recover Rig First (+tv/1 recover go),
        //    and replaces [?] on the active quest row with [!].
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "next_step": "Recover rig and report back",
                    "ready_to_finish": true,
                    "can_finish_now": false,
                    "turn_in_here": true,
                    "finish_cmd": "+quest/finish #31=tok6",
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });

        app.feed_input(b"\x0bquest");
        let entries = &app.palette.as_ref().expect("palette open").entries;
        assert!(
            !entries.iter().any(|e| e.insert == "+quest/finish #31=tok6"),
            "must not offer premature +quest/finish while 0t ore stowed: {entries:?}"
        );
        let rec = entries
            .iter()
            .find(|e| e.insert == "+tv/1 recover go")
            .unwrap_or_else(|| panic!("expected +tv/1 recover go entry: {entries:?}"));
        assert!(
            rec.label
                .contains("[!] Recover Rig First [RECOVER RIG FIRST] [Step 6/7]"),
            "{rec:?}"
        );
        let active_row = entries
            .iter()
            .find(|e| matches!(e.quest_action, Some(PaletteQuestAction::OpenDialog(_, _))))
            .expect("active quest row");
        assert!(
            active_row.label.starts_with("[!]"),
            "expected [!] badge, got {active_row:?}"
        );
        let rec_buf = draw_palette_buf(&app);
        assert_eq!(find_fg(&rec_buf, "[!] Recover Rig"), Some(Color::LightRed));

        // 2. Rig recovered (1t carbon_ore stowed) -> Green [?] Complete (+quest/finish #31=tok6) resumes
        app.feed_input(b"\x1b");
        app.line.clear();
        app.quests_snap.active[0].can_finish_now = true;
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        app.feed_input(b"\x0bquest");
        let ready_entries = &app.palette.as_ref().expect("palette open").entries;
        let fin = ready_entries
            .iter()
            .find(|e| e.insert == "+quest/finish #31=tok6")
            .unwrap_or_else(|| panic!("expected +quest/finish entry: {ready_entries:?}"));
        assert!(fin.label.starts_with("[?] Complete:"), "{fin:?}");
        assert!(
            !ready_entries.iter().any(|e| e.insert == "+tv/1 recover go"),
            "must not offer recover rig after ore stowed: {ready_entries:?}"
        );
        let ready_buf = draw_palette_buf(&app);
        assert_eq!(find_fg(&ready_buf, "[?] Complete:"), Some(Color::Green));
    }

    /// B-456: the ore is sold, so an empty hold says nothing about the rig.
    #[test]
    fn sold_ore_leaves_the_quest_to_finish_and_only_a_rig_known_to_be_out_is_asked_for() {
        let mut app = app();
        app.manifest.panels.push(QUESTS_FEED.to_string());
        let frame = |app: &mut TuiApp, feed: &'static str, data: Value| {
            app.apply_event(&OutputEvent::Panel {
                feed: SmolStr::new_static(feed),
                kind: PanelFrameKind::Keyframe,
                data,
            });
        };
        let rig =
            |slot: u8, state: &str| serde_json::json!({ "rig": { "slot": slot, "state": state } });
        let quests = |here: bool| {
            serde_json::json!({ "active": [{
                "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                "title": "Scan, Sound, and Mine a Landing Site",
                "turn_in_name": "Rosalind Qureshi-Mbeki",
                "next_room_entry": "room.c07_exchange",
                "ready_to_finish": true,
                "can_finish_now": here,
                "finish_cmd": "+quest/finish #31",
                "checkpoints": [
                    { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                ]
            }]})
        };
        let offers = |app: &mut TuiApp| -> Vec<String> {
            app.feed_input(b"\x0bquest");
            let found = app.palette.as_ref().expect("palette open").entries.iter();
            let found = found.map(|e| e.insert.clone()).collect();
            app.feed_input(b"\x1b");
            app.line.clear();
            found
        };
        let recover = "+tv/1 recover go".to_string();
        frame(
            &mut app,
            PORT_TRADE_FEED,
            serde_json::json!({ "enabled": true, "venue": "ceres", "ship": {
                "hull_id": "#99",
                "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
            }}),
        );

        // A new session: nothing says where the rig is.
        frame(&mut app, QUESTS_FEED, quests(false));
        assert_eq!(app.port_walk.quest_mining_ore_stowed(), None);
        assert!(!offers(&mut app).contains(&recover));

        // Rig 2 is not the rig that the command names. Rig 1 is.
        frame(&mut app, TV_STATUS_FEED, rig(2, "out"));
        assert_eq!(app.port_walk.quest_mining_ore_stowed(), None);
        frame(&mut app, TV_STATUS_FEED, rig(1, "out"));
        assert_eq!(app.port_walk.quest_mining_ore_stowed(), Some(false));
        assert!(offers(&mut app).contains(&recover));

        // Beside the giver the quest can be finished, wherever the rig is.
        frame(&mut app, QUESTS_FEED, quests(true));
        let here = offers(&mut app);
        assert!(here.contains(&"+quest/finish #31".to_string()), "{here:?}");
        assert!(!here.contains(&recover), "{here:?}");
        assert_eq!(
            app.port_walk.walk_quest_quick_action_label(),
            Some("[?] f:Turn In Quest")
        );

        // The rig comes home, and a new quest frame keeps that.
        frame(&mut app, TV_STATUS_FEED, rig(1, "bay"));
        frame(&mut app, QUESTS_FEED, quests(false));
        assert_eq!(app.port_walk.quest_mining_ore_stowed(), None);
        assert!(!offers(&mut app).contains(&recover));
    }

    #[test]
    fn step6_milestones_and_exchange_arrival_guard_until_port_trade_stows_ore() {
        let mut app = app();
        app.quests_snap.set_rig_out(true);
        let quest_lines = |app: &TuiApp| -> Vec<String> {
            app.scrollback
                .iter()
                .map(|e| {
                    e.body
                        .iter()
                        .map(|sp| sp.content.as_ref())
                        .collect::<String>()
                })
                .filter(|l| l.contains("[QUEST]"))
                .collect()
        };
        // 1. Hydrate with empty ship hold & Step 6 active (not yet mined)
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": { "cargo_kg": 0, "tank_kg": 10000, "stores_days": 10, "items": [] }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "next_room_name": "Exchange Hall",
                    "next_step": "Mine 1t carbon_ore",
                    "ready_to_finish": false,
                    "can_finish_now": false,
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": false, "live_ready": false }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        let initial_quest_lines = quest_lines(&app);
        assert!(initial_quest_lines.is_empty(), "{initial_quest_lines:?}");

        // 2. Step 6 mine_carbon_ore + ready_to_finish flips while 0t ore stowed -> Recover Rig First, NOT Ready to turn in
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "next_room_name": "Exchange Hall",
                    "next_step": "Recover rig and report back",
                    "ready_to_finish": true,
                    "can_finish_now": false,
                    "checkpoints": [
                        { "id": "scan_landing_site", "title": "Scan", "checked": true, "live_ready": true },
                        { "id": "sound_mineral_pocket", "title": "Sound", "checked": true, "live_ready": true },
                        { "id": "mine_carbon_ore", "title": "Mine 1t carbon_ore", "checked": true, "live_ready": true }
                    ]
                }],
                "available": [],
                "completed": []
            }),
        });
        let after_mine = quest_lines(&app);
        assert!(
            after_mine.iter().any(|l| {
                l.contains(
                    "[QUEST] [Step 6/7] Recover Rig First [!]: Scan, Sound, and Mine a Landing Site (+tv/1 recover go)",
                )
            }),
            "expected Recover Rig First milestone: {after_mine:?}"
        );
        assert!(
            !after_mine.iter().any(|l| l.contains("Ready to turn in:")),
            "must suppress premature Ready to turn in: {after_mine:?}"
        );

        // 3. Walking into Exchange Hall while 0t ore stowed emits Recover Rig here, NOT Turn-in ready here
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Registry & Co-op Desk".into(),
            desc: RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                SmolStr::new_static("atlas"),
                serde_json::json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c05_registry" }),
            )]),
        }));
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#12".into(),
            name: "Exchange Hall".into(),
            desc: RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                SmolStr::new_static("atlas"),
                serde_json::json!({ "pack": "neighborhood.ceres_freeport", "entry": "room.c07_exchange" }),
            )]),
        }));
        let after_walk = quest_lines(&app);
        assert!(
            after_walk.iter().any(|l| {
                l.contains("[QUEST] [Step 6/7] Recover Rig here: Exchange Hall (+tv/1 recover go)")
            }),
            "expected Recover Rig here on Exchange arrival: {after_walk:?}"
        );
        assert!(
            !after_walk.iter().any(|l| l.contains("Turn-in ready here:")),
            "must not announce premature Turn-in ready here: {after_walk:?}"
        );

        // 4. Live port.trade stows 1t carbon_ore -> deferred Ready to turn in milestone fires immediately
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10000,
                        "stores_days": 10,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        let after_recover = quest_lines(&app);
        assert!(
            after_recover.iter().any(|l| {
                l.contains(
                    "[QUEST] [Step 6/7] Ready to turn in: Scan, Sound, and Mine a Landing Site -> Rosalind Qureshi-Mbeki (Exchange Hall)",
                )
            }),
            "expected deferred Ready to turn in after ore stowed: {after_recover:?}"
        );
    }

    #[test]
    fn sky_chart_bar_shows_restock_desk_and_step_ashore_cue_when_preflight_blocked() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 12000,
                        "stores_days": 0,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
                    "title": "Deliver Your Mined Ore to Market",
                    "next_room_entry": "room.p11_service",
                    "checkpoints": [{
                        "id": "sell_carbon_ore",
                        "title": "Sell 1t carbon_ore at Stickney Yards",
                        "instructions": "Stock provisions and propellant, check +ship/plan stickney, and +market/sell carbon_ore.",
                        "room_entry": "room.p11_service",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Ceres Freeport", "body": "ceres" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        app.active = CHART_SCREEN;

        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        let ashore_txt = dump(&painted(&mut app, 260, 28));
        assert!(
            ashore_txt.contains("Restock provisions at Co-op Chandlery (+market/list)"),
            "expected Sky Chart restock desk cue:\n{ashore_txt}"
        );

        // Simulate aboard ship docked at Ceres -> flips to Step ashore (+ship/leave) -> Co-op Chandlery
        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#99".into(),
            name: "Bridge".into(),
            desc: mush_proto::RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "room": "bridge",
                    "docked": true,
                    "port": "ceres"
                }),
            )]),
        }));
        let aboard_txt = dump(&painted(&mut app, 260, 28));
        assert!(
            aboard_txt.contains("Step ashore (+ship/leave) -> Co-op Chandlery"),
            "expected Sky Chart aboard-ship restock handoff:\n{aboard_txt}"
        );
    }

    #[test]
    fn quarry_ground_chart_shows_step6_pre_expedition_restock_and_step_ashore_cues() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0,
                        "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000,
                        "tank_limit_kg": 80_000,
                        "stores_days": 0,
                        "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [
                        {
                            "id": "scan_landing_site",
                            "title": "Complete a surface scan at a Ceres landing site",
                            "instructions": "Run +tv/1 scan go.",
                            "room_entry": "room.c07_exchange",
                            "checked": false,
                            "live_ready": false
                        },
                        {
                            "id": "mine_carbon_ore",
                            "title": "Mine 1t carbon_ore",
                            "instructions": "Run +tv/1 mine go.",
                            "room_entry": "room.c07_exchange",
                            "checked": false,
                            "live_ready": false
                        }
                    ]
                }]
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(BODY_GROUND_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "title": "Ceres Ground Chart",
                "width": 10,
                "height": 4,
                "rows": [],
                "ground": {
                    "body": "ceres",
                    "name": "Ceres",
                    "family": "carbon",
                    "families": ["volatiles", "metals", "strategic", "carbon"],
                    "sites": [{
                        "letter": "A",
                        "site": "Freeport Commons",
                        "venue": "commons",
                        "tenure": "open",
                        "here": false,
                        "best": "carbon"
                    }]
                }
            }),
        });
        app.active = QUARRY_SCREEN;

        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Ashore at Ceres with 0d provisions -> Restock provisions at Co-op Chandlery (+market/list)
        let ashore_txt = dump(&painted(&mut app, 340, 28));
        assert!(
            ashore_txt.contains(
                "[CHECK BEFORE UNDOCK] Fuel 12t | Stores 0d -> Restock provisions at Co-op Chandlery (+market/list)"
            ),
            "expected Step 6 pre-expedition restock cue on Quarry Ground Chart:\n{ashore_txt}"
        );

        // 2. Aboard ship docked at Ceres -> Step ashore (+ship/leave) -> Co-op Chandlery
        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#99".into(),
            name: "Bridge".into(),
            desc: mush_proto::RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "room": "bridge",
                    "docked": true,
                    "port": "ceres"
                }),
            )]),
        }));
        let aboard_txt = dump(&painted(&mut app, 340, 28));
        assert!(
            aboard_txt.contains("Step ashore (+ship/leave) -> Co-op Chandlery"),
            "expected Step 6 aboard-ship restock cue on Quarry Ground Chart:\n{aboard_txt}"
        );

        // 3. Provisions stocked -> flips cleanly to [PRE-FLIGHT OK]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0,
                        "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000,
                        "tank_limit_kg": 80_000,
                        "stores_days": 10,
                        "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        let ready_txt = dump(&painted(&mut app, 340, 28));
        assert!(
            ready_txt.contains("[PRE-FLIGHT OK] Fuel 12t | Stores 10d"),
            "expected [PRE-FLIGHT OK] once restocked:\n{ready_txt}"
        );
    }

    #[test]
    fn sky_chart_shows_step6_pre_expedition_restock_and_step_ashore_cues() {
        let mut app = app();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0,
                        "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000,
                        "tank_limit_kg": 80_000,
                        "stores_days": 0,
                        "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [{
                        "id": "scan_landing_site",
                        "title": "Complete a surface scan at a Ceres landing site",
                        "instructions": "Run +tv/1 scan go.",
                        "room_entry": "room.c07_exchange",
                        "checked": false,
                        "live_ready": false
                    }]
                }]
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Ceres Freeport", "body": "ceres" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        app.active = CHART_SCREEN;

        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        let ashore_txt = dump(&painted(&mut app, 320, 28));
        assert!(
            ashore_txt.contains("[CHECK BEFORE UNDOCK] Fuel 12t | Stores 0d"),
            "expected Step 6 preflight on Sky Chart:\n{ashore_txt}"
        );
        assert!(
            ashore_txt.contains("Restock provisions at Co-op Chandlery (+market/list)"),
            "expected Step 6 restock desk cue on Sky Chart:\n{ashore_txt}"
        );

        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#99".into(),
            name: "Bridge".into(),
            desc: mush_proto::RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "tacsim".into(),
                serde_json::json!({
                    "mode": "interior",
                    "room": "bridge",
                    "docked": true,
                    "port": "ceres"
                }),
            )]),
        }));
        let aboard_txt = dump(&painted(&mut app, 320, 28));
        assert!(
            aboard_txt.contains("Step ashore (+ship/leave) -> Co-op Chandlery"),
            "expected Step 6 aboard-ship restock cue on Sky Chart:\n{aboard_txt}"
        );
    }

    #[test]
    fn npc_talk_drawer_surfaces_step6_preflight_restock_and_one_key_restock_action() {
        use crate::tui::port_walk::{PortDrawerKind, PortWalkState};
        let mut app = app();
        let now = Instant::now();
        app.apply_event(&OutputEvent::Room(mush_proto::RoomView {
            id: "#19".into(),
            name: "Exchange Hall".into(),
            desc: mush_proto::RichText::default(),
            exits: vec![],
            contents: vec![],
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c07_exchange",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 0, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#31",
                    "npc_name": "Rosalind Qureshi-Mbeki",
                    "marker": "in_progress",
                    "symbol": "?",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "quest_title": "Scan, Sound, and Mine a Landing Site"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "giver_id": "#31",
                    "giver_name": "Rosalind Qureshi-Mbeki",
                    "turn_in_id": "#31",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c07_exchange",
                    "next_step": "Scan and mine 1t carbon_ore",
                    "checkpoints": [{
                        "id": "scan_landing_site",
                        "title": "Complete a surface scan at a Ceres landing site",
                        "instructions": "Run +tv/1 scan go.",
                        "room_entry": "room.c07_exchange",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });

        let draw_npc = |pw: &mut PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(220, 22);
            let mut term = ratatui::Terminal::new(backend).expect("term");
            term.draw(|f| pw.draw_drawer_box(f, f.area(), true))
                .expect("draw npc");
            let buf = term.backend().buffer();
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        let mut queries = Vec::new();
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut queries, now);
        let dry_txt = draw_npc(&mut app.port_walk);
        assert!(
            dry_txt.contains("[CHECK BEFORE UNDOCK]")
                && dry_txt.contains("Restock provisions at Co-op Chandlery"),
            "expected Step 6 preflight restock line in NPC Talk drawer:\n{dry_txt}"
        );
        assert!(
            dry_txt.contains("[f:Restock provisions (+market/list)]"),
            "expected 1-key restock action in NPC Talk drawer:\n{dry_txt}"
        );
        let out = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out.commands, vec!["+market/list"]);

        // Stock provisions -> flips cleanly to [PRE-FLIGHT OK] and drops restock quick action
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.port_walk
            .open_drawer(PortDrawerKind::Npc, &[], &mut queries, now);
        let ok_txt = draw_npc(&mut app.port_walk);
        assert!(
            ok_txt.contains("[PRE-FLIGHT OK]"),
            "expected [PRE-FLIGHT OK] in NPC Talk drawer once stocked:\n{ok_txt}"
        );
        assert!(
            !ok_txt.contains("f:Restock provisions"),
            "expected restock quick action cleared once stocked:\n{ok_txt}"
        );
    }

    #[test]
    fn surface_pad_chart_screen_shows_no_market_note_instead_of_buy_cargo() {
        let mut app = app();
        let dump = |b: &ratatui::buffer::Buffer| -> String {
            (0..b.area.height)
                .map(|y| {
                    (0..b.area.width)
                        .map(|x| b[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };
        let mut pad_ambient = std::collections::BTreeMap::new();
        pad_ambient.insert(
            SmolStr::new_static("tacsim"),
            serde_json::json!({
                "mode": "interior",
                "room": "bridge",
                "hull_name": "Pioneer",
                "unit": "dray_p",
                "docked": false,
                "settled_pad": true,
                "port": "commons"
            }),
        );
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#99".into(),
            name: "Bridge — Pioneer".into(),
            desc: RichText::plain("Settled on pad."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: pad_ambient,
        }));
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "commons",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 1000,
                        "tank_kg": 10_000,
                        "stores_days": 0,
                        "items": [{ "good": "tacsim:carbon_ore", "label": "Carbon Ore", "qty": 1 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
                    "title": "Scan, Sound, and Mine a Landing Site",
                    "next_room_entry": "room.c07_exchange",
                    "checkpoints": [{
                        "id": "mine_carbon_ore",
                        "title": "Mine 1t carbon_ore at a Ceres landing site",
                        "instructions": "Run +tv/1 mine go and return to Ceres Freeport.",
                        "room_entry": "room.c07_exchange",
                        "checked": true,
                        "live_ready": true
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(CHART_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "chart": {
                    "vantage": { "port": "Freeport Commons", "body": "commons" },
                    "bodies": [],
                    "routes": []
                }
            }),
        });
        app.active = CHART_SCREEN;
        let buf = painted(&mut app, 240, 28);
        let txt = dump(&buf);
        assert!(
            txt.contains("Surface pad (no market) — restock at station"),
            "expected surface pad no-market cue on CHART_SCREEN:\n{txt}"
        );
        assert!(
            !txt.contains("Buy cargo (+market/list)"),
            "must not fall through to Buy cargo on a surface pad:\n{txt}"
        );
    }

    #[test]
    fn secondary_in_room_ready_turn_in_surfaces_in_trade_coop_drawers_and_walk_hud() {
        let mut app = app();
        let now = Instant::now();
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "listings": [],
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "active": [
                    {
                        "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                        "title": "Deliver Metals to Stickney Yards",
                        "next_room_entry": "room.c07_exchange",
                        "checkpoints": [{
                            "id": "buy_metals",
                            "title": "Buy 5t metals at Ceres Exchange and sell at Stickney Yards",
                            "instructions": "Use +market/buy metals and +ship/plan stickney.",
                            "room_entry": "room.c07_exchange",
                            "checked": false,
                            "live_ready": false
                        }]
                    },
                    {
                        "key": "side.ceres_assay_receipt",
                        "title": "Assay Receipt Delivery",
                        "turn_in_name": "Broker Nadia",
                        "can_finish_now": true,
                        "ready_to_finish": true,
                        "finish_cmd": "+quest/finish side.ceres_assay_receipt",
                        "checkpoints": []
                    }
                ],
                "available": [],
                "completed": []
            }),
        });
        app.quests_overlay.tracked_key =
            Some("tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery".into());
        app.sync_port_walk_quest_state();

        let draw_drawer = |pw: &mut PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(140, 24);
            let mut term = ratatui::Terminal::new(backend).expect("term");
            term.draw(|f| pw.draw_drawer_box(f, f.area(), true))
                .expect("draw drawer");
            let buf = term.backend().buffer();
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Trade drawer displays BOTH tracked Step 3 trade guidance AND [? READY HERE] secondary turn-in; 'f' finishes secondary
        let mut queries = Vec::new();
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Trade,
            &[],
            &mut queries,
            now,
        );
        let trade_txt = draw_drawer(&mut app.port_walk);
        assert!(
            trade_txt.contains("metals")
                && trade_txt
                    .contains("[? READY HERE] Assay Receipt Delivery -> f:Turn In to Broker Nadia"),
            "expected tracked trade banner + secondary ready turn-in in Trade drawer:\n{trade_txt}"
        );
        let out_trade = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(
            out_trade.commands,
            vec!["+quest/finish side.ceres_assay_receipt"]
        );

        // 2. Co-op drawer shows secondary [QUEST READY] without borrowing tracked quest's [Step 3/7]
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Coop,
            &[],
            &mut queries,
            now,
        );
        let coop_txt = draw_drawer(&mut app.port_walk);
        assert!(
            coop_txt.contains("[QUEST READY] Assay Receipt Delivery -> f:Turn In to Broker Nadia"),
            "expected secondary [QUEST READY] in Co-op drawer:\n{coop_txt}"
        );
        assert!(
            !coop_txt.contains("[Step 3/7]"),
            "secondary turn-in must not inherit tracked quest Step 3/7 badge:\n{coop_txt}"
        );

        // 3. Walk HUD exposes [?] f:Turn In Quest and 'f' submits secondary finish_cmd
        app.port_walk.handle_key(Key::Esc, false, false, &[], now);
        let (_, legend) = app.port_walk.hud_lines("kitty");
        assert!(
            legend.contains("[?] f:Turn In Quest"),
            "expected secondary turn-in quick key on 2.5D walk HUD:\n{legend}"
        );
        let out_walk = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(
            out_walk.commands,
            vec!["+quest/finish side.ceres_assay_receipt"]
        );
    }

    #[test]
    fn npc_talk_drawer_surfaces_step5_refit_clear_hold_and_refit_one_key_actions() {
        let mut app = app();
        let now = Instant::now();
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#12".into(),
            name: "Registry & Co-op Desk".into(),
            desc: RichText::plain("Ceres co-op desk."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c05_registry",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 2_000, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 2 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "in_progress",
                    "symbol": "?",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                    "quest_title": "Refit to a Dray-P Prospector"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
                    "title": "Refit to a Dray-P Prospector",
                    "giver_id": "#18",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_id": "#31",
                    "turn_in_name": "Rosalind Qureshi-Mbeki",
                    "next_room_entry": "room.c05_registry",
                    "next_step": "Empty cargo and provisions, then run +coop/refit prospector",
                    "checkpoints": [{
                        "id": "refit_dray_prospector",
                        "title": "Refit hull to Dray-P Prospector",
                        "instructions": "Run +coop/refit prospector at Ceres Registry.",
                        "room_entry": "room.c05_registry",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });

        let draw_npc = |pw: &mut PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(220, 22);
            let mut term = ratatui::Terminal::new(backend).expect("term");
            term.draw(|f| pw.draw_drawer_box(f, f.area(), true))
                .expect("draw npc");
            let buf = term.backend().buffer();
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. With 2t cargo aboard -> [REFIT CHECK] + [f:Clear Hold (+market/list)]
        let mut queries = Vec::new();
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            now,
        );
        let blocked_txt = draw_npc(&mut app.port_walk);
        assert!(
            blocked_txt.contains("[REFIT CHECK]")
                && blocked_txt.contains("[f:Clear Hold (+market/list)]"),
            "expected Step 5 [REFIT CHECK] + Clear Hold quick action in NPC Talk drawer:\n{blocked_txt}"
        );
        let out_clear = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_clear.commands, vec!["+market/list"]);

        // 2. Empty cargo (10d provisions & 12t tank stay aboard) -> [READY] + [f:Refit Dray-P (+coop/refit prospector)]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            now,
        );
        let ready_txt = draw_npc(&mut app.port_walk);
        assert!(
            ready_txt.contains("[READY]")
                && ready_txt.contains("[f:Refit Dray-P (+coop/refit prospector)]"),
            "expected Step 5 [READY] + Refit Dray-P quick action in NPC Talk drawer:\n{ready_txt}"
        );
        let out_refit = app
            .port_walk
            .handle_key(Key::Char('f'), false, false, &[], now);
        assert_eq!(out_refit.commands, vec!["+coop/refit prospector"]);
    }

    #[test]
    fn npc_talk_drawer_surfaces_coop_exchange_and_sailing_plan_one_key_actions() {
        let mut app = app();
        let now = Instant::now();
        let draw_npc = |pw: &mut PortWalkState| -> String {
            let backend = ratatui::backend::TestBackend::new(220, 22);
            let mut term = ratatui::Terminal::new(backend).expect("term");
            term.draw(|f| pw.draw_drawer_box(f, f.area(), true))
                .expect("draw npc");
            let buf = term.backend().buffer();
            (0..buf.area.height)
                .map(|y| {
                    (0..buf.area.width)
                        .map(|x| buf[(x, y)].symbol())
                        .collect::<String>()
                })
                .collect::<Vec<_>>()
                .join("\n")
        };

        // 1. Step 1 (Ilse, no ship yet) -> [f:Open Co-op (+coop)]
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#12".into(),
            name: "Registry & Co-op Desk".into(),
            desc: RichText::plain("Ceres co-op desk."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c05_registry",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "in_progress",
                    "symbol": "?",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "quest_title": "First Papers at the Registry"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
                    "title": "First Papers at the Registry",
                    "giver_id": "#12",
                    "giver_name": "Maren Halvorsen",
                    "turn_in_id": "#18",
                    "turn_in_name": "Ilse Oduya-Brandt",
                    "next_room_entry": "room.c05_registry",
                    "next_step": "Enroll with +coop/enroll <ship name>",
                    "checkpoints": [{
                        "id": "enroll_coop",
                        "title": "Enroll in the Belt Co-op at the Registry & Co-op Desk",
                        "instructions": "Type +coop then +coop/enroll <ship name>.",
                        "room_entry": "room.c05_registry",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        let mut queries = Vec::new();
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            now,
        );
        let step1_txt = draw_npc(&mut app.port_walk);
        assert!(
            step1_txt.contains("[f:Open Co-op (+coop)]"),
            "expected Step 1 Co-op quick action in NPC Talk drawer:\n{step1_txt}"
        );
        assert_eq!(
            app.port_walk
                .handle_key(Key::Char('f'), false, false, &[], now)
                .commands,
            vec!["+coop"]
        );

        // 2. Step 3 at Ceres: 0t metals -> [f:Open Exchange (+market/list)], 5t metals + fuel/stores -> [f:Plan Stickney Yards (+ship/plan stickney)]
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 0, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": []
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#18",
                    "npc_name": "Ilse Oduya-Brandt",
                    "marker": "in_progress",
                    "symbol": "?",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "quest_title": "Metals Down the Corridor"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "giver_id": "#18",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_id": "#44",
                    "turn_in_name": "Jonas Achterberg-Nkemelu",
                    "next_room_entry": "room.p07_receiving",
                    "next_step": "Buy 5t metals at Ceres and deliver to Stickney Yards",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
                        "instructions": "Buy 5t metals (+market/list) and fly with +ship/plan stickney.",
                        "room_entry": "room.p07_receiving",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            now,
        );
        let buy_txt = draw_npc(&mut app.port_walk);
        assert!(
            buy_txt.contains("[f:Open Exchange (+market/list)]"),
            "expected Step 3 Open Exchange quick action:\n{buy_txt}"
        );
        assert_eq!(
            app.port_walk
                .handle_key(Key::Char('f'), false, false, &[], now)
                .commands,
            vec!["+market/list"]
        );

        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "ceres",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5_000, "cargo_limit_kg": 100_000,
                        "tank_kg": 12_000, "tank_limit_kg": 80_000,
                        "stores_days": 10, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            now,
        );
        let sail_txt = draw_npc(&mut app.port_walk);
        assert!(
            sail_txt.contains("[f:Plan Stickney Yards (+ship/plan stickney)]"),
            "expected Step 3 Plan Stickney Yards quick action:\n{sail_txt}"
        );
        assert_eq!(
            app.port_walk
                .handle_key(Key::Char('f'), false, false, &[], now)
                .commands,
            vec!["+ship/plan stickney"]
        );

        // 3. Arrived at Stickney Yards talking to Jonas with 5t metals -> [f:Sell at Exchange (+market/list)] (no stale [CHECK BEFORE UNDOCK])
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#40".into(),
            name: "Receiving Counter".into(),
            desc: RichText::plain("Kasei receiving."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.p07_receiving",
                    "pack": "neighborhood.stickney_yards",
                    "venue": "stickney"
                }),
            )]),
        }));
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(PORT_TRADE_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "enabled": true,
                "venue": "stickney",
                "ship": {
                    "hull_id": "#99",
                    "stowage": {
                        "cargo_kg": 5_000, "cargo_limit_kg": 100_000,
                        "tank_kg": 2_000, "tank_limit_kg": 80_000,
                        "stores_days": 0, "stores_limit_days": 120,
                        "items": [{ "good": "tacsim:metals", "label": "Metals", "qty": 5 }]
                    }
                }
            }),
        });
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static(QUESTS_FEED),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema": 1,
                "room_markers": [{
                    "npc_id": "#44",
                    "npc_name": "Jonas Achterberg-Nkemelu",
                    "marker": "in_progress",
                    "symbol": "?",
                    "quest_key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "quest_title": "Metals Down the Corridor"
                }],
                "active": [{
                    "key": "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
                    "title": "Metals Down the Corridor",
                    "giver_id": "#18",
                    "giver_name": "Ilse Oduya-Brandt",
                    "turn_in_id": "#44",
                    "turn_in_name": "Jonas Achterberg-Nkemelu",
                    "next_room_entry": "room.p07_receiving",
                    "next_step": "Sell 5t metals at Stickney Yards",
                    "checkpoints": [{
                        "id": "deliver_metals",
                        "title": "Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards",
                        "instructions": "Sell 5t metals (+market/sell) at Receiving Counter.",
                        "room_entry": "room.p07_receiving",
                        "checked": false,
                        "live_ready": false
                    }]
                }],
                "available": [],
                "completed": []
            }),
        });
        app.port_walk.open_drawer(
            crate::tui::port_walk::PortDrawerKind::Npc,
            &[],
            &mut queries,
            now,
        );
        let sell_txt = draw_npc(&mut app.port_walk);
        assert!(
            sell_txt.contains("[f:Sell at Exchange (+market/list)]")
                && !sell_txt.contains("[CHECK BEFORE UNDOCK]"),
            "expected Step 3 Sell at Exchange without stale undock warning at destination:\n{sell_txt}"
        );
    }

    #[test]
    fn wave191_unified_context_action_bar_swaps_stances_and_triggers_shift_digits() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![
                PORT_TRADE_FEED.into(),
                TACSIM_CONTENT_FEED.into(),
                SITE_MAP_FEED.into(),
                BODY_GROUND_FEED.into(),
                TV_STATUS_FEED.into(),
            ],
            ..TuiManifest::default()
        });
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Concourse".into(),
            desc: RichText::plain("Ceres Freeport concourse."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c04_concourse",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        app.switch_screen(1, &mut InputResult::default());
        let walk_bar = app.context_action_bar().expect("station walk action bar");
        assert_eq!(walk_bar.context, ActionBarContext::StationWalk);
        assert_eq!(walk_bar.slots.len(), 8);

        // Shift+5 ('%') on Station Walk prefills `+ship/board` into input box (D-I-18 safe)
        let mut r = InputResult::default();
        app.handle_key(Key::Char('%'), &mut r);
        assert_eq!(app.mode, Mode::Input);
        assert_eq!(app.shown_input(), "+ship/board");
        app.handle_key(Key::Esc, &mut r);
        assert_eq!(app.mode, Mode::Nav);

        // Switching to Quarry (`Alt+q`) swaps bottom action bar cleanly to Surface Rig
        app.handle_key(Key::Alt('q'), &mut r);
        assert_eq!(app.active_screen(), QUARRY_SCREEN);
        let rig_bar = app.context_action_bar().expect("surface rig action bar");
        assert_eq!(rig_bar.context, ActionBarContext::SurfaceRig);
        app.handle_key(Key::Char('!'), &mut r); // Shift+1 -> Scan
        assert_eq!(app.mode, Mode::Input);
        assert_eq!(app.shown_input(), "+tv/1 scan go");
    }

    #[test]
    fn wave194_focus_telemetry_stance_swap_notice_and_active_slot_pulse() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![
                PORT_TRADE_FEED.into(),
                TACSIM_CONTENT_FEED.into(),
                SITE_MAP_FEED.into(),
                BODY_GROUND_FEED.into(),
                TV_STATUS_FEED.into(),
            ],
            ..TuiManifest::default()
        });
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Concourse".into(),
            desc: RichText::plain("Ceres Freeport concourse."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c04_concourse",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        app.switch_screen(1, &mut InputResult::default());
        let walk_bar = app.context_action_bar().expect("station walk action bar");
        assert!(
            walk_bar
                .focus_summary
                .as_deref()
                .is_some_and(|s| s.contains("Concourse") || s.contains("Focus:")),
            "Station Walk bar must include live focus/room summary: {:?}",
            walk_bar.focus_summary
        );
        assert!(app.observe_action_bar_stance().is_none());

        // Switching to Quarry swaps stance to Surface Rig, surfaces stance-swap notice, and Shift+1 records active_slot
        let mut r = InputResult::default();
        app.handle_key(Key::Alt('q'), &mut r);
        let notice = app.observe_action_bar_stance().expect("stance swap notice");
        assert!(notice.contains("Stance -> Surface Rig"));
        app.handle_key(Key::Char('!'), &mut r);
        let rig_bar = app.context_action_bar().expect("surface rig action bar");
        assert_eq!(rig_bar.active_slot, Some(1));
        assert!(
            rig_bar
                .focus_summary
                .as_deref()
                .is_some_and(|s| s.contains("Rig #")),
            "Surface Rig bar must surface active rig focus summary: {:?}",
            rig_bar.focus_summary
        );
    }

    #[test]
    fn milestone1_modal_suspends_and_restores_kitty_picture_and_chat_offers_work() {
        let mut app = app();
        app.set_manifest(TuiManifest {
            panels: vec![PORT_TRADE_FEED.into(), QUESTS_FEED.into()],
            ..TuiManifest::default()
        });
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Concourse".into(),
            desc: RichText::plain("Ceres Freeport concourse."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c04_concourse",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        // Open StationWalk via Ctrl+G
        let mut r = InputResult::default();
        app.handle_key(Key::Ctrl('g'), &mut r);
        assert!(app.pixel_active());
        assert_eq!(app.pixel_kind(), PictureKind::StationWalk);

        // Opening Quest Overlay (F11) must suspend StationWalk so the overlay is visible
        app.handle_key(Key::F(11), &mut r);
        assert!(app.quests_overlay.open);
        assert!(
            !app.pixel_active(),
            "Kitty graphic must suspend while modal is open"
        );

        // Closing Quest Overlay (Esc) restores StationWalk seamlessly
        app.handle_key(Key::Esc, &mut r);
        assert!(!app.quests_overlay.open);
        assert!(
            app.pixel_active(),
            "Kitty graphic must restore after modal closes"
        );
        assert_eq!(app.pixel_kind(), PictureKind::StationWalk);

        // PR #1347 + Wave A + Q-53-6: extract the signed chat offer; Ctrl+Y fills the box, Enter sends
        app.apply_event(&OutputEvent::Sys(RichText::with_offers(
            "system",
            "Mara Vance (#801): If those exact terms suit you, confirm:\n+passage/accept #801=30000.1730000000.abcdef1234567890",
            &["+passage/accept #801=30000.1730000000.abcdef1234567890"],
        )));
        assert_eq!(app.chat_offers().len(), 1);
        assert!(app.chat_offers()[0].has_signed_token);
        let _ = super::super::frame_text(&mut app, 120, 34);
        let mut r2 = InputResult::default();
        app.handle_key(Key::Ctrl('y'), &mut r2);
        assert!(r2.submit.is_empty(), "a chip never sends");
        assert_eq!(app.mode(), Mode::Input);
        assert_eq!(app.chat_offers().len(), 1);
        app.handle_key(Key::Enter, &mut r2);
        assert_eq!(
            r2.submit,
            vec!["+passage/accept #801=30000.1730000000.abcdef1234567890".to_string()]
        );
        assert!(app.chat_offers().is_empty());

        // Wave A + B-25: silent background UI query suppresses non-urgent Sys scrollback
        // ONLY while a desk is open to consume it, and still lets refusals/arrivals through.
        let mut r3 = InputResult::default();
        app.handle_key(Key::F(12), &mut r3); // open World Affairs Desk
        app.submit_ui_command("+factions".to_string(), &mut r3);
        let before = app.scrollback.len();
        app.apply_event(&OutputEvent::Sys(RichText::plain(
            "Factions in the Inner Belt: Ceres Freeport",
        )));
        assert_eq!(
            app.scrollback.len(),
            before,
            "silent UI table must not flood scrollback while desk is open"
        );
        app.handle_key(Key::Esc, &mut r3);
        app.apply_event(&OutputEvent::Sys(RichText::plain(
            "Refused: insufficient funds.",
        )));
        assert!(
            app.scrollback.len() > before,
            "urgent refusal must appear in scrollback"
        );

        // PORT_TRADE_FEED stored in panels + /ship/voyage/status sets under_way cleanly
        app.apply_event(&OutputEvent::Panel {
            feed: PORT_TRADE_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "ship": {
                    "voyage": { "status": "under_way", "dest": "stickney" }
                }
            }),
        });
        assert!(app.panels.get(PORT_TRADE_FEED).is_some());
    }

    #[test]
    fn milestone1_ground_action_bar_reads_weapons_free_and_mouse_zooms_pixel() {
        let mut app = app();
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.apply_event(&OutputEvent::Panel {
            feed: COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "match": 7,
                "unit": 1,
                "seated": true,
                "weapons_free": false,
                "weapons": [{ "id": "main", "ready": true }]
            }),
        });
        let bar = app.context_action_bar().expect("ground action bar");
        assert_eq!(bar.context, ActionBarContext::GroundCombat);
        let hold_slot = bar.slots.iter().find(|s| {
            matches!(&s.command, ActionSlotCommand::Prefill(cmd) if cmd.eq_ignore_ascii_case("FIRE FREE"))
        });
        assert!(
            hold_slot.is_some(),
            "weapons_free=false must surface FIRE FREE slot"
        );

        // OSC 52 copy queues escape bytes
        app.queue_osc52_copy("hello", "Copied.");
        let osc = app.take_osc52_bytes();
        assert!(osc.starts_with(b"\x1b]52;c;"));
    }

    #[test]
    fn milestone5_desks_avatar_sync_and_port_trade_v2_work_end_to_end() {
        let mut caps = caps();
        caps.width = 120;
        caps.height = 40;
        let mut app = TuiApp::new(caps);
        app.set_manifest(TuiManifest {
            panels: vec![
                PORT_TRADE_FEED.to_string(),
                crate::tui::avatar_modal::AVATAR_FEED.to_string(),
            ],
            ..TuiManifest::default()
        });
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Concourse".into(),
            desc: RichText::plain("Ceres Freeport concourse."),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: std::collections::BTreeMap::from([(
                "atlas".into(),
                serde_json::json!({
                    "entry": "room.c04_concourse",
                    "pack": "neighborhood.ceres_freeport",
                    "venue": "ceres"
                }),
            )]),
        }));
        app.switch_screen(1, &mut InputResult::default());

        // Open StationWalk Kitty graphic on screen 1
        let mut r = InputResult::default();
        app.handle_key(Key::Ctrl('g'), &mut r);
        assert!(app.pixel_active());
        assert_eq!(app.pixel_kind(), PictureKind::StationWalk);

        // F12 opens World Affairs Desk, suspends Kitty picture, hydrates silently
        let mut r_world = InputResult::default();
        app.handle_key(Key::F(12), &mut r_world);
        assert!(app.world_desk.open);
        assert!(
            !app.pixel_active(),
            "World Affairs Desk must suspend Kitty graphic"
        );
        assert!(r_world.submit.contains(&"+factions".to_string()));
        assert!(r_world.submit.contains(&"+standing".to_string()));
        app.handle_key(Key::Esc, &mut r_world);
        assert!(!app.world_desk.open);
        assert!(
            app.pixel_active(),
            "Closing World Affairs Desk restores Kitty graphic"
        );

        // Ctrl+B opens Squad & Operations Desk
        let mut r_squad = InputResult::default();
        app.handle_key(Key::Ctrl('b'), &mut r_squad);
        assert!(app.squad_desk.open);
        assert!(!app.pixel_active());
        assert!(r_squad.submit.contains(&"+party".to_string()));
        app.handle_key(Key::Esc, &mut r_squad);
        assert!(!app.squad_desk.open);
        assert!(app.pixel_active());

        // Wave N: tacsim.avatar Keyframe populates avatar customizer + StationWalk sprite tints
        app.apply_event(&OutputEvent::Panel {
            feed: crate::tui::avatar_modal::AVATAR_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "schema_version": 1,
                "self_id": "#42",
                "self_avatar": "v1:a=astra;f=0;h=1;b=0;hc=2;ht=0;e=1;o=5;g=16;p=a8323c;x=f0b83c",
                "avatars": {
                    "#42": "v1:a=astra;f=0;h=1;b=0;hc=2;ht=0;e=1;o=5;g=16;p=a8323c;x=f0b83c"
                }
            }),
        });
        let walk_feed = app.port_walk.to_feed_value();
        assert_eq!(
            walk_feed
                .pointer("/you/primary_hex")
                .and_then(Value::as_str),
            Some("a8323c")
        );
        assert_eq!(
            walk_feed.pointer("/you/accent_hex").and_then(Value::as_str),
            Some("f0b83c")
        );

        // Ctrl+F opens Avatar Customizer and Enter saves via +avatar/set
        let mut r_av = InputResult::default();
        app.handle_key(Key::Ctrl('f'), &mut r_av);
        assert!(app.avatar_modal.open);
        assert!(!app.pixel_active());
        let mut r_save = InputResult::default();
        app.handle_key(Key::Enter, &mut r_save);
        assert!(!app.avatar_modal.open);
        assert!(
            r_save
                .submit
                .iter()
                .any(|c| c.starts_with("+avatar/set v1:a=astra;"))
        );

        // Waves B–LV: port.trade v2 decodes locker, bulletins, voyage, cost basis, ore payout hint
        app.apply_event(&OutputEvent::Panel {
            feed: PORT_TRADE_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "venue": "ceres",
                "balance_minor": 200000,
                "ship": {
                    "hull_id": "#9",
                    "hull_name": "Copperfinch",
                    "stowage": {
                        "vault_id": 100,
                        "charter_locked": false,
                        "cargo_kg": 10000,
                        "cargo_limit_kg": 40000,
                        "cargo_l": 10000,
                        "cargo_limit_l": 40000,
                        "tank_kg": 5000,
                        "tank_limit_kg": 10000,
                        "stores_days": 10,
                        "stores_limit_days": 30,
                        "items": [
                            {
                                "good": "metal_ore",
                                "label": "Metal Ore",
                                "stowage": "stow.ore",
                                "qty": 10,
                                "unit": "t",
                                "total_mass_kg": 10000,
                                "cost_source": "mined"
                            }
                        ],
                        "supplies": []
                    },
                    "voyage": {
                        "status": "under_way",
                        "destination": "Stickney Yards",
                        "leg": 1,
                        "legs": 1,
                        "eta_real_seconds": 90,
                        "progress_permille": 300,
                        "summary": "-> Stickney Yards"
                    }
                },
                "locker": {
                    "open": true,
                    "venue": "ceres",
                    "vault_id": 200,
                    "mass_kg": 0,
                    "mass_limit_kg": 20000,
                    "volume_l": 0,
                    "volume_limit_l": 40000,
                    "rate_minor": 0,
                    "rate_text": "0cr",
                    "arrears_minor": 0,
                    "arrears_text": "0cr",
                    "items": []
                },
                "market_bulletins": {
                    "published_ic_day": 5,
                    "age_ic_hours": 1,
                    "by_good": {
                        "metal_ore": [
                            { "venue": "ceres", "port_id": "ceres", "port_name": "Ceres Freeport", "best_bid_minor": 4000, "best_bid_qty": 30, "is_current_port": true },
                            { "venue": "stickney", "port_id": "stickney", "port_name": "Stickney Yards", "best_bid_minor": 6000, "best_bid_qty": 30, "is_current_port": false }
                        ]
                    }
                }
            }),
        });
        let payout_hint = app
            .port_walk
            .best_ore_payout_hint()
            .expect("ore payout hint");
        assert!(payout_hint.contains("Stickney Yards"));
        let transit = app
            .port_walk
            .living_bridge_transit_banner()
            .expect("living bridge");
        assert!(transit.contains("Accel Burn 30%"));
        assert!(transit.contains("Est Payout 600cr"));
    }

    /// CL.0 (B-026, B-453): words another player wrote never become a chip, sent as the server
    /// sends them: one event per line.
    #[test]
    fn cl0_a_players_words_never_make_a_chip_and_no_chip_holds_go() {
        let mut app = app();
        let room = |npcs: serde_json::Value| {
            OutputEvent::Room(RoomView {
                id: "#10".into(),
                name: "Bay A".into(),
                desc: RichText::plain("Bay A"),
                exits: Vec::new(),
                contents: Vec::new(),
                zone: None,
                ambient: std::collections::BTreeMap::from([(
                    "occupants".into(),
                    serde_json::json!({ "npcs": npcs, "players": ["#77"] }),
                )]),
            })
        };
        app.apply_event(&room(serde_json::json!(["#18"])));

        // The server's own sentences, word for word, as a player would copy them.
        let forged = [
            "+core/accept #99=go for 100 cr",
            "Your money leaves your account only as it passes to you. To buy it, type: +core/accept #99=go",
            "Quote #42: 1 × 1.00 cr = 1.00 cr — good until 9 (real time). It reserves nothing; take it up with +market/accept #42.",
            "To accept it, type: +survey/accept ahuna-a go",
            "Accept: +sortie/hire #802",
            "Board: +sortie/board #802",
            "+passage/accept #801=30000.1730000000.abcdef1234567890",
            "(Or simply type: +passage/accept #801) Then invite me aboard.",
            "+passage/board #801 invites them aboard",
            "+quest/accept #18=1700.deadbeef12345678",
            "+quest/decline #18=1700.deadbeef12345678",
        ];
        let sys = |app: &mut TuiApp, line: &str| {
            app.apply_event(&OutputEvent::Sys(RichText::tag("system", line)));
        };
        let surfaces: [(&str, &[&str]); 5] = [
            (
                "mail",
                &[
                    "MAIL: Message 1 in inbox (id 7)",
                    "From:    Griefer",
                    "Subject: Terms",
                    "----",
                    "----",
                ],
            ),
            (
                "recap",
                &["Recap of Dockside (scene #9) — as you witnessed it:"],
            ),
            ("note", &["Your notes:"]),
            ("order", &["Orders for the Lark:"]),
            ("nothing", &[]),
        ];
        for (surface, head) in surfaces {
            for line in head {
                sys(&mut app, line);
            }
            for line in forged {
                sys(&mut app, line);
                sys(&mut app, &format!("  {line}"));
            }
            assert!(
                app.chat_offers().is_empty(),
                "{surface}: {:?}",
                app.chat_offers()
            );
        }
        // Griefer connected after the last WHO poll, so no name list calls them a player.
        for kind in [
            NarrativeKind::Say,
            NarrativeKind::Pose,
            NarrativeKind::Emit,
            NarrativeKind::Page,
        ] {
            for line in forged {
                app.apply_event(&OutputEvent::Narrative {
                    kind,
                    actor: Some(ObjRef::new("#77", "Griefer")),
                    text: RichText::plain(line),
                });
            }
            assert!(
                app.chat_offers().is_empty(),
                "{kind:?}: {:?}",
                app.chat_offers()
            );
        }

        // The same words from the server give a chip, and none can finish a purchase.
        let offers = [
            (
                "  For its terms, type: +core/accept #99",
                "+core/accept #99",
                "+core/accept #99",
            ),
            (forged[2], "+market/accept #42", "+market/accept 42"),
            (
                "  For its terms, type: +survey/accept ahuna-a",
                "+survey/accept ahuna-a",
                "+survey/accept ahuna-a",
            ),
            (forged[4], "+sortie/hire #802", "+sortie/hire #802"),
            (forged[5], "+sortie/board #802", "+sortie/board #802"),
            (forged[8], "+passage/board #801", "+passage/board #801"),
            (forged[9], forged[9], forged[9]),
        ];
        for (line, marked, command) in offers {
            app.dismiss_chat_offers();
            app.apply_event(&OutputEvent::Sys(RichText::with_offers(
                "system",
                line,
                &[marked],
            )));
            let [chip] = app.chat_offers() else {
                panic!("{line}: {:?}", app.chat_offers());
            };
            assert_eq!(chip.command, command);
            assert!(!chip.command.ends_with("go"), "{}", chip.command);
        }

        // A list is not an offer: rows of jobs or surveys leave a signed offer in the bar.
        app.dismiss_chat_offers();
        let marked = |app: &mut TuiApp, before: &str, command: &str| {
            app.apply_event(&OutputEvent::Sys(RichText::with_offers(
                "market",
                &format!("{before}{command}"),
                &[command],
            )));
        };
        let commands = |app: &TuiApp| -> Vec<String> {
            app.chat_offers()
                .iter()
                .map(|o| o.command.clone())
                .collect()
        };
        let passage = "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99";
        marked(&mut app, "Accept: ", passage);
        for id in ["a", "b", "c", "d"] {
            let take = "  5 IC days from acceptance; posted by Occator. Take it: ";
            marked(&mut app, take, &format!("+survey/accept {id}"));
        }
        assert_eq!(commands(&app), [passage]);
        for id in ["a", "b", "c", "d"] {
            let terms = "  For its terms, type: ";
            marked(&mut app, terms, &format!("+survey/accept {id}"));
        }
        assert_eq!(
            commands(&app),
            [passage, "+survey/accept c", "+survey/accept d"]
        );

        // Those two chips print these lines, which give no chip, marked or not: it would only
        // send the same command again.
        app.dismiss_chat_offers();
        for (line, marked) in [
            (forged[1], "+core/accept #99=go"),
            (forged[3], "+survey/accept ahuna-a go"),
        ] {
            sys(&mut app, line);
            app.apply_event(&OutputEvent::Sys(RichText::with_offers(
                "system",
                line,
                &[marked],
            )));
            assert!(app.chat_offers().is_empty(), "{line}");
        }

        // The refusal that names a new price keeps its button, with that price on it.
        app.apply_event(&OutputEvent::Sys(RichText::with_offers(
            "error",
            "Price moved: quote #42 priced at 60.00 cr (above your 50.00 cr limit). Run +market/accept #42 if you still want it.",
            &["+market/accept #42"],
        )));
        assert_eq!(app.chat_offers()[0].label, "Accept Quote #42 (60.00 cr)");

        // An NPC the room names may still speak its signed offer.
        app.dismiss_chat_offers();
        app.apply_event(&OutputEvent::Narrative {
            kind: NarrativeKind::Say,
            actor: Some(ObjRef::new("#18", "Ilse Oduya")),
            text: RichText::plain(forged[9]),
        });
        assert_eq!(app.chat_offers().len(), 1);
    }

    /// Q-53-6: a chat chip puts its command in the box, on a click and on Ctrl+Y, and sends nothing.
    /// The chip stays until its command is sent, and the line that was there is one Up away.
    #[test]
    fn a_chat_chip_only_fills_the_box() {
        for (marked, command) in [
            ("+market/accept #42", "+market/accept 42"),
            ("+sortie/hire #802", "+sortie/hire #802"),
            ("+passage/board #801", "+passage/board #801"),
            ("+core/accept #99", "+core/accept #99"),
        ] {
            for by_click in [false, true] {
                let mut app = app();
                let offer = RichText::tag(mush_proto::OFFER_TAG, marked);
                app.apply_event(&OutputEvent::Sys(offer));
                let _ = super::super::frame_text(&mut app, 120, 34);
                let press = |app: &mut TuiApp| {
                    let mut r = InputResult::default();
                    if by_click {
                        let (row, hits) =
                            app.last_offer_bar_hits.clone().expect("the bar is drawn");
                        app.handle_key(
                            Key::Mouse(MouseEvent {
                                kind: MouseKind::Down(MouseButton::Left),
                                col: hits[0].0,
                                row: row.y,
                                shift: false,
                                alt: false,
                                ctrl: false,
                            }),
                            &mut r,
                        );
                    } else {
                        app.handle_key(Key::Ctrl('y'), &mut r);
                    }
                    assert!(r.submit.is_empty(), "{command}: a chip never sends");
                    assert_eq!(app.mode(), Mode::Input);
                    assert_eq!(app.input_text(), command);
                    assert_eq!(app.chat_offers().len(), 1, "{command}: the chip stays");
                };

                // A line typed in Say mode and left as a draft; the click also finds one in the box.
                app.feed_input(&[0x10]);
                app.feed_input(b"\rhold on");
                if !by_click {
                    app.feed_input(&[0x1b]);
                    assert_eq!(app.draft(), Some("hold on"));
                }
                press(&mut app);
                app.feed_input(b"\x1b[A");
                assert_eq!(app.input_text(), "say hold on");
                app.feed_input(b"\x1b[B");
                assert_eq!(app.input_text(), command);
                let r = app.feed_input(b"\r");
                assert_eq!(r.submit, vec![command.to_string()], "not spoken aloud");
                assert!(app.chat_offers().is_empty(), "{command}: sent, so gone");
            }
        }
    }

    /// A line set aside by Up is kept too, and a password never reaches the history.
    #[test]
    fn a_chat_chip_loses_no_line_and_keeps_out_of_a_hidden_prompt() {
        let mut app = app();
        app.feed_input(b"\rlook\rhold on\x1b[A");
        assert_eq!(app.input_text(), "look");
        let offer = RichText::tag(mush_proto::OFFER_TAG, "+market/accept #42");
        app.apply_event(&OutputEvent::Sys(offer));
        app.fill_from_chat_offer(0);
        assert_eq!(app.input_text(), "+market/accept 42");
        app.feed_input(b"\x1b[A");
        assert_eq!(app.input_text(), "hold on");

        app.apply_event(&OutputEvent::Prompt(PromptSpec {
            mode: InputMode::Masked,
            text: Some(RichText::plain("Password:")),
        }));
        app.feed_input(b"hunter2");
        app.fill_from_chat_offer(0);
        assert_eq!(app.input_text(), "hunter2");
        assert_eq!(app.chat_offers().len(), 1);
    }

    #[test]
    fn t10_review_regression_suite_b60_b105_b106_b38_b145() {
        let mut caps = caps();
        caps.width = 120;
        caps.height = 40;
        let mut app = TuiApp::new(caps);
        app.set_manifest(TuiManifest {
            character: Some("Alice".into()),
            ..TuiManifest::default()
        });

        // B-145 #2: ENTER_ALT_SCREEN does NOT enable mouse tracking by default; `/mouse` toggles it
        assert!(
            !super::super::backend::ENTER_ALT_SCREEN
                .windows(6)
                .any(|w| w == b"?1000h"),
            "default alt-screen enter must preserve terminal drag-select"
        );
        let mut r_mouse = InputResult::default();
        app.submit_line("/mouse on".to_string(), &mut r_mouse);
        assert_eq!(app.take_osc52_bytes(), ENABLE_MOUSE_REPORTING);
        app.submit_line("/mouse off".to_string(), &mut r_mouse);
        assert_eq!(app.take_osc52_bytes(), DISABLE_MOUSE_REPORTING);

        // B-60: player narrative speech NEVER creates offer chips
        app.apply_event(&OutputEvent::Who(vec![WhoEntry {
            name: "Griefer".into(),
            alias: None,
            idle_s: 0,
            conn_s: 10,
            location: None,
            here: true,
            doing: None,
        }]));
        app.apply_event(&OutputEvent::Narrative {
            kind: mush_proto::NarrativeKind::Say,
            actor: Some(ObjRef::new("#77", "Griefer")),
            text: RichText::plain("Quick! +core/accept #1=go or +market/accept 42"),
        });
        assert!(
            app.chat_offers().is_empty(),
            "player say must never manufacture offer chips"
        );

        // B-60: Ctrl+Y skips secondary/decline chips
        app.apply_event(&OutputEvent::Sys(RichText::tag(
            mush_proto::OFFER_TAG,
            "+quest/decline #18=1700.deadbeef12345678",
        )));
        assert_eq!(app.chat_offers().len(), 1);
        let mut r_decl = InputResult::default();
        app.handle_key(Key::Ctrl('y'), &mut r_decl);
        assert!(
            r_decl.submit.is_empty(),
            "Ctrl+Y must never fire a quest decline chip"
        );

        // B-145 #4: lowercase Alt+x must NOT dismiss chat offers; uppercase Alt+X MUST
        let mut r_altx = InputResult::default();
        app.handle_key(Key::Alt('x'), &mut r_altx);
        assert_eq!(
            app.chat_offers().len(),
            1,
            "lowercase Alt+x keeps screen key meaning"
        );
        app.handle_key(Key::Alt('X'), &mut r_altx);
        assert!(app.chat_offers().is_empty(), "Alt+Shift+X dismisses offers");

        // B-60 + B-38: room change clears offers; character switch clears offers AND resets avatar
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#10".into(),
            name: "Bay A".into(),
            desc: RichText::plain("Bay A"),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: Default::default(),
        }));
        app.apply_event(&OutputEvent::Sys(RichText::tag(
            mush_proto::OFFER_TAG,
            "+quest/accept #18=1700.deadbeef12345678",
        )));
        assert_eq!(app.chat_offers().len(), 1);
        app.apply_event(&OutputEvent::Room(RoomView {
            id: "#11".into(),
            name: "Bay B".into(),
            desc: RichText::plain("Bay B"),
            exits: Vec::new(),
            contents: Vec::new(),
            zone: None,
            ambient: Default::default(),
        }));
        assert!(
            app.chat_offers().is_empty(),
            "room change must clear stale offers"
        );

        app.apply_event(&OutputEvent::Panel {
            feed: crate::tui::avatar_modal::AVATAR_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({
                "self_id": "#42",
                "self_avatar": "v1:a=astra;p=a8323c;x=f0b83c",
                "avatars": { "#42": "v1:a=astra;p=a8323c;x=f0b83c" }
            }),
        });
        assert_eq!(app.avatar_modal.saved_self.archetype().wire_id, "astra");
        app.set_manifest(TuiManifest {
            character: Some("Bob".into()),
            ..TuiManifest::default()
        });
        assert_eq!(
            app.avatar_modal.saved_self,
            super::super::avatar_modal::AvatarProfile::default(),
            "character switch must reset cached avatar profile"
        );

        // B-105: mouse clicks are blocked while a modal is open
        let backend = ratatui::backend::TestBackend::new(120, 40);
        let mut terminal = ratatui::Terminal::new(backend).expect("term");
        terminal.draw(|f| app.draw(f)).expect("draw");
        let initial_active = app.active;
        let tab2_hit = app
            .last_tab_hits
            .as_ref()
            .and_then(|(rect, hits)| {
                hits.iter()
                    .find(|(_, _, sid)| *sid != initial_active)
                    .map(|(s, _, _)| (rect.y, *s))
            })
            .expect("drawn tab hit");
        let mut r_modal = InputResult::default();
        app.handle_key(Key::F(12), &mut r_modal); // open World Affairs Desk
        assert!(app.world_desk.open);
        app.handle_key(
            Key::Mouse(MouseEvent {
                kind: MouseKind::Down(MouseButton::Left),
                col: tab2_hit.1,
                row: tab2_hit.0,
                shift: false,
                alt: false,
                ctrl: false,
            }),
            &mut r_modal,
        );
        assert_eq!(
            app.active, initial_active,
            "mouse click must not switch tabs behind open modal"
        );
        app.handle_key(Key::Esc, &mut r_modal);

        // B-106: Command Palette Tab and Enter on SubmitCommands prefill composer only (no submit)
        app.palette = Some(Palette {
            entries: vec![PaletteEntry {
                insert: "+tac/beam".to_string(),
                label: "[Space] Fire Beam Lasers".to_string(),
                detail: "+tac/beam".to_string(),
                quest_action: Some(PaletteQuestAction::SubmitCommands(vec![
                    "+tac/beam".to_string(),
                ])),
            }],
            selected: 0,
        });
        app.mode = Mode::Input;
        let mut r_pal = InputResult::default();
        app.handle_key(Key::Tab, &mut r_pal);
        assert!(
            r_pal.submit.is_empty(),
            "Palette Tab must never submit commands"
        );
        assert_eq!(app.line.text(), "+tac/beam");

        // B-145 #11: non-space Sys lines do not pollute space_log when space cockpit is inactive
        app.apply_event(&OutputEvent::Sys(RichText::plain(
            "Railgun direct hit on Corsair-2.",
        )));
        assert!(
            app.space_log.entries().is_empty(),
            "engagement log must stay empty outside space context"
        );
    }

    /// B-367: the space log takes the lines heard aboard. The server sends no frame to a player
    /// who leaves the ship, so the last live one is still held; a closed space picture is no sign
    /// of a ship either.
    #[test]
    fn the_space_log_stops_when_the_player_leaves_the_ship() {
        let room = |name: &str, tacsim: Value| {
            OutputEvent::Room(RoomView {
                name: name.into(),
                id: "#2".into(),
                desc: RichText::plain("A room."),
                contents: vec![],
                exits: vec![],
                zone: None,
                ambient: [(SmolStr::new_static("tacsim"), tacsim)].into(),
            })
        };
        let cockpit = |data: Value| OutputEvent::Panel {
            feed: mush_pixel::space_cockpit::SPACE_COCKPIT_FEED.into(),
            kind: PanelFrameKind::Keyframe,
            data,
        };
        let mut app = app();
        app.pixel.switch_kind_live(PictureKind::SpaceCockpit);
        let hit = OutputEvent::Sys(RichText::plain("Railgun direct hit on Corsair-2."));
        let mut logged = |event: OutputEvent| {
            app.apply_event(&event);
            app.apply_event(&hit);
            app.space_log.entries().len()
        };
        let bridge = serde_json::json!({ "mode": "interior", "room": "bridge" });
        assert_eq!(logged(room("Lark - Bridge", bridge)), 0, "no frame yet");
        let live = serde_json::json!({ "callsign": "Lark" });
        assert_eq!(logged(cockpit(live.clone())), 1);
        let no_space = serde_json::json!({ "active": false });
        assert_eq!(logged(cockpit(no_space)), 1, "no space around the ship");
        assert_eq!(logged(cockpit(live)), 2);
        let ashore = serde_json::json!({ "mode": "berth_gallery" });
        assert_eq!(logged(room("Concourse", ashore)), 2, "ashore");
    }

    /// A line the server marks as an offer, as it reaches the client.
    fn offered(command: &str) -> OutputEvent {
        OutputEvent::Sys(RichText::tag(mush_proto::OFFER_TAG, command))
    }

    /// B-359: Ctrl+Y takes only an offer the player can see, and an old offer leaves the bar: a
    /// signed one at its own time, any other an hour after it came.
    #[test]
    fn ctrl_y_takes_only_a_shown_offer_and_old_offers_go() {
        // `app`'s clock stands at 52,200.
        let mut app = app();
        app.apply_event(&offered("+passage/board #801"));
        let _ = super::super::frame_text(&mut app, 120, 34);
        app.feed_input(b"3");
        let _ = super::super::frame_text(&mut app, 120, 34);
        app.feed_input(&[0x19]);
        assert_eq!((app.mode(), app.input_text()), (Mode::Nav, String::new()));

        app.feed_input(b"1");
        app.apply_event(&offered("+quest/accept #18=52800.deadbeef12345678"));
        assert!(
            super::super::frame_text(&mut app, 120, 34).contains("[Ctrl+Y: Invite #801 Aboard]")
        );
        app.set_clock(|| 52_801);
        assert!(!super::super::frame_text(&mut app, 120, 34).contains("Accept Quest"));
        assert_eq!(app.chat_offers().len(), 1, "the signed offer ran out");
        app.set_clock(|| 52_200 + CHAT_OFFER_LIFE_S);
        let _ = super::super::frame_text(&mut app, 120, 34);
        app.feed_input(&[0x19]);
        assert_eq!(app.input_text(), "+passage/board #801");
        app.set_clock(|| 52_201 + CHAT_OFFER_LIFE_S);
        let _ = super::super::frame_text(&mut app, 120, 34);
        assert!(app.chat_offers().is_empty(), "the other is an hour old");
    }

    /// B-360: opening a desk hides the answers to its own queries, but not the answer to what the
    /// player then does there. The line is `tacsim::launch::end_user`'s.
    #[test]
    fn a_desk_command_ends_the_silence_of_its_queries() {
        let mut app = app();
        let r = app.feed_input(b"\x1b[24~3");
        assert!(r.submit.contains(&"+enduser".to_string()), "{:?}", r.submit);
        let before = app.scrollback.len();
        app.apply_event(&OutputEvent::Sys(RichText::plain("No debts.")));
        assert_eq!(
            app.scrollback.len(),
            before,
            "a query's answer is the desk's"
        );
        let r = app.feed_input(b"jjj\r");
        assert_eq!(r.submit, ["+enduser/apply"]);
        app.apply_event(&OutputEvent::Sys(RichText::plain(
            "The Registry registers you as a Class III end user for 500.00 cr, once. To register, type: +enduser/apply go",
        )));
        assert_eq!(app.scrollback.len(), before + 1, "the player's own answer");
    }

    /// B-361: while a desk is open no key acts behind it, and the key that opened it closes it.
    #[test]
    fn a_desk_has_every_key_and_its_own_key_closes_it() {
        type IsOpen = fn(&TuiApp) -> bool;
        let desks: [(&[u8], IsOpen); 3] = [
            (b"\x1b[24~", |app| app.world_desk.open),
            (b"\x02", |app| app.squad_desk.open),
            (b"\x06", |app| app.avatar_modal.open),
        ];
        for (opener, open) in desks {
            let mut app = app();
            app.apply_event(&room_with_exits());
            app.pixel.probe_sent(Instant::now());
            app.pixel.graphics_reply(true);
            app.apply_event(&offered("+passage/board #801"));
            app.feed_input(opener);
            assert!(open(&app), "{opener:?} opens");
            // Ctrl+K, F3, Ctrl+P, Ctrl+R, Ctrl+G and Alt+Shift+X.
            app.feed_input(b"\x0b\x1bOR\x10\x12\x07\x1bX");
            assert!(open(&app), "{opener:?} stays open");
            assert!(app.palette.is_none());
            assert_eq!(app.active, ScreenId(1));
            assert_eq!((app.sticky, app.mode()), (StickyMode::None, Mode::Nav));
            assert_eq!(app.chat_offers().len(), 1);
            app.feed_input(opener);
            assert!(!open(&app), "{opener:?} closes");
            assert!(!app.pixel.is_active(), "no picture opened behind the desk");
            app.feed_input(opener);
            assert!(app.feed_input(&[0x1d]).detach, "Ctrl+] still detaches");
        }
    }

    /// B-361: closing the avatar editor on its own key drops the colors that were not saved, as
    /// Esc does.
    #[test]
    fn ctrl_f_drops_the_colors_the_editor_did_not_save() {
        for close in [&b"\x06"[..], b"q"] {
            let mut app = app();
            app.apply_event(&OutputEvent::Panel {
                feed: crate::tui::avatar_modal::AVATAR_FEED.into(),
                kind: PanelFrameKind::Keyframe,
                data: serde_json::json!({
                    "schema_version": 1,
                    "self_id": "#42",
                    "self_avatar": "v1:a=astra;f=0;h=1;b=0;hc=2;ht=0;e=1;o=5;g=16;p=a8323c;x=f0b83c",
                    "avatars": {}
                }),
            });
            let color = |app: &TuiApp| {
                let feed = app.port_walk.to_feed_value();
                let hex = feed.pointer("/you/primary_hex").and_then(Value::as_str);
                hex.map(str::to_owned)
            };
            app.feed_input(b"\x06jjjjjjjjl");
            assert_ne!(color(&app).as_deref(), Some("a8323c"), "the draft shows");
            app.feed_input(close);
            assert!(!app.avatar_modal.open);
            assert_eq!(color(&app).as_deref(), Some("a8323c"), "{close:?}");
        }
    }

    /// CL.14a: the sheet and the avatar window show both parts of what people read, each by its name,
    /// and `d` puts the player's own in the box to edit. Nothing is sent before Enter.
    #[test]
    fn the_sheet_and_the_avatar_window_show_what_people_read_in_two_parts() {
        let mut app = app();
        let frame = |kind, data| OutputEvent::Panel {
            feed: crate::tui::avatar_modal::AVATAR_FEED.into(),
            kind,
            data,
        };
        app.apply_event(&OutputEvent::Panel {
            feed: SmolStr::new_static("tacsim.sheet"),
            kind: PanelFrameKind::Keyframe,
            data: serde_json::json!({ "schema": 1, "sections": [] }),
        });
        app.active = ScreenId(2);
        let shows = |app: &mut TuiApp, words: &str| {
            let buf = painted(app, 120, 32);
            find_in(&buf, words, 0).is_some()
        };
        assert!(
            !shows(&mut app, "What people read"),
            "not before it is known"
        );

        let line = "Blue eyes, fair skin and dark brown hair. Wears a steel blue pressure suit and a backpack.";
        app.apply_event(&frame(
            PanelFrameKind::Keyframe,
            serde_json::json!({
                "self_id": "#42", "self_avatar": "v1:a=trooper_f", "avatars": {},
                "self_line": line, "self_description": null,
            }),
        ));
        assert!(shows(
            &mut app,
            "First, the game's line about your saved look: Blue eyes, fair"
        ));
        assert!(shows(
            &mut app,
            "Below it, your own description: you have written none."
        ));
        // A change brings one part, and the other stays.
        app.apply_event(&frame(
            PanelFrameKind::Delta,
            serde_json::json!({ "self_description": "A scar." }),
        ));
        for open in [false, true] {
            if open {
                app.feed_input(b"\x06");
                assert!(app.avatar_modal.open);
            }
            assert!(
                shows(&mut app, "line about your saved look: Blue"),
                "{open}"
            );
            assert!(shows(&mut app, "your own description: A scar."), "{open}");
        }
        let typed = app.feed_input(b"d");
        assert!(typed.submit.is_empty());
        assert!(!app.avatar_modal.open);
        assert_eq!(app.input_text(), "@desc me=A scar.");

        // In Say mode it is still a command, and the room does not hear it. A draft goes to the history.
        app.feed_input(b"\x1b");
        app.feed_input(b"\r\x15\x10hold on");
        app.feed_input(b"\x1b");
        assert_eq!(
            (app.sticky(), app.draft()),
            (StickyMode::Say, Some("hold on"))
        );
        app.feed_input(b"\x06d\x1b[A");
        assert_eq!(app.input_text(), "say hold on");
        app.feed_input(b"\x1b[B");
        let sent = app.feed_input(b"\r");
        assert_eq!(sent.submit, ["@desc me=A scar."]);
    }

    /// B-376: a chat line opened over the docking picture ends the held thrust, although the
    /// release of its key then belongs to the chat line.
    #[test]
    fn a_chat_line_ends_a_held_docking_thrust() {
        let mut app = app();
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.active = CHART_SCREEN;
        app.feed_input(b"\x07vvv");
        assert_eq!(app.pixel_kind(), PictureKind::Docking);
        assert!(app.pixel_active());
        app.pixel.observe_docking(&serde_json::json!({
            "session_id": "dock-42-1", "dy_mm": -420, "dz_mm": 2400, "dampeners": false,
            "rcs_authority": { "trans_dv_mmps_per_frame": 32 }
        }));
        let climb = |app: &TuiApp| app.pixel.docking_session().expect("a session").pose.vy_mmps;
        let mut r = InputResult::default();
        for opener in ['"', '/'] {
            for key in [Key::Char('w'), Key::CharRepeat('w')] {
                app.handle_key(key, &mut r);
            }
            let before = climb(&app);
            app.pixel.tick(Instant::now());
            assert_eq!(climb(&app), before + 32, "held");
            for key in [Key::Char(opener), Key::CharRelease('w')] {
                app.handle_key(key, &mut r);
            }
            assert_eq!(app.mode(), Mode::Input);
            app.pixel.tick(Instant::now());
            assert_eq!(climb(&app), before + 32, "{opener}");
            app.handle_key(Key::Esc, &mut r);
        }
    }

    /// B-362: over a picture without a zoom the wheel scrolls the text; over the station walk it
    /// zooms, and at the end of the zoom it does nothing.
    #[test]
    fn the_wheel_zooms_a_picture_or_scrolls_the_text() {
        const WHEEL_UP: &[u8] = b"\x1b[<64;20;5M";
        const WHEEL_DOWN: &[u8] = b"\x1b[<65;20;5M";
        let mut app = app();
        app.apply_event(&room_with_exits());
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.feed_input(b"\x07");
        assert_eq!(app.pixel_kind(), PictureKind::StationWalk);
        let zoom = app.pixel.zoom_permille();
        for _ in 0..12 {
            app.feed_input(WHEEL_UP);
        }
        assert!(app.pixel.zoom_permille() > zoom);
        assert_eq!(app.scroll_off, 0);

        app.feed_input(b"\x07");
        app.port_walk.set_seated_at_helm(true);
        app.local_action(LocalAction::ClearScrollback, &mut InputResult::default());
        for i in 10..90 {
            app.push_local_line(&format!("said-{i}"));
        }
        // The oldest and the newest line on the screen.
        let shown = |app: &mut TuiApp| {
            let text = super::super::frame_text(app, 120, 34);
            let said = |part: &str| part[..2].parse::<usize>().expect("a number");
            let mut lines = text.split("said-").skip(1).map(said);
            let first = lines.next().expect("a line");
            (first, lines.last().unwrap_or(first))
        };
        for (screen, keys, kind) in [
            (ScreenId(1), &b"\x07"[..], PictureKind::SpaceCockpit),
            (ScreenId(1), b"\x07v", PictureKind::Docking),
            (CHART_SCREEN, b"\x07", PictureKind::Chart),
            (
                super::super::screen::DAMAGE_SCREEN,
                b"\x07",
                PictureKind::Doll,
            ),
        ] {
            // The scene stands scrolled up; the picture's text opens at the newest line.
            app.scroll_off = 20;
            app.active = screen;
            if screen == CHART_SCREEN {
                app.pixel.switch_kind_live(PictureKind::Chart);
            }
            app.feed_input(keys);
            assert!(app.pixel_active(), "{kind:?}");
            assert_eq!(app.pixel_kind(), kind);
            let (first, last) = shown(&mut app);
            assert_eq!(last, 89, "{kind:?}");
            app.feed_input(WHEEL_UP);
            assert_eq!(shown(&mut app), (first - 3, 86), "{kind:?}");
            for _ in 0..40 {
                app.feed_input(WHEEL_UP);
            }
            let (top, _) = shown(&mut app);
            assert_eq!(top, 10, "{kind:?}");
            app.feed_input(WHEEL_DOWN);
            assert_eq!(
                shown(&mut app).0,
                13,
                "{kind:?}: no notch is lost at the top"
            );
            app.feed_input(b"\x07");
            assert!(!app.pixel_active(), "{kind:?}");
        }
    }

    /// The station walk's picture, on a terminal that reports when a letter is let go.
    fn walking_app() -> TuiApp {
        let mut app = app();
        app.apply_event(&room_with_exits());
        app.pixel.probe_sent(Instant::now());
        app.pixel.graphics_reply(true);
        app.feed_input(b"\x1b[?0u\x07\x1b[?15u");
        assert_eq!(app.pixel_kind(), PictureKind::StationWalk);
        assert!(app.pixel_active() && app.pixel.letters_held());
        app
    }

    /// B-362: PgDn over a picture brings back the newest line after the chat line scrolled the
    /// text up, and the heading says that it is scrolled until then.
    #[test]
    fn page_down_over_a_picture_brings_back_the_newest_line() {
        for mut app in [flying_app(|_| {}), walking_app()] {
            let kind = app.pixel_kind();
            for i in 10..90 {
                app.push_local_line(&format!("said-{i}"));
            }
            let text = super::super::frame_text(&mut app, 120, 34);
            assert!(text.contains("said-89") && !text.contains("scrolled"));
            for keys in [&b"\""[..], b"\x1b[5~", b"\x1b"] {
                app.feed_input(keys);
            }
            assert_eq!(app.mode(), Mode::Nav);
            let text = super::super::frame_text(&mut app, 120, 34);
            assert!(!text.contains("said-89"), "{kind:?}: {text}");
            let heading = text.lines().find(|l| l.contains(" COMMS "));
            assert!(
                heading.is_some_and(|l| l.contains(" scrolled, PgDn")),
                "{kind:?}: {text}"
            );
            let r = app.feed_input(b"\x1b[6~");
            assert!(r.submit.is_empty() && app.pixel_active());
            let text = super::super::frame_text(&mut app, 120, 34);
            assert!(text.contains("said-89"), "{kind:?}: {text}");
            assert!(!text.contains("scrolled"), "{kind:?}: {text}");
        }
    }

    /// B-362: a window that closes over a picture leaves the text where the reader had it, and
    /// `/history` from the palette shows the oldest line.
    #[test]
    fn a_window_over_a_picture_keeps_the_place_in_its_text() {
        for mut app in [flying_app(|_| {}), walking_app()] {
            let kind = app.pixel_kind();
            app.local_action(LocalAction::ClearScrollback, &mut InputResult::default());
            for i in 10..90 {
                app.push_local_line(&format!("said-{i}"));
            }
            let _ = super::super::frame_text(&mut app, 120, 34);
            app.feed_input(b"\x1b[5~");
            assert_eq!(app.scroll_off(), PAGE, "{kind:?}");
            app.feed_input(b"?");
            assert!(app.help_open() && !app.pixel_active());
            let _ = super::super::frame_text(&mut app, 120, 34);
            app.feed_input(b"\x1b");
            assert!(app.pixel_active());
            assert_eq!(app.scroll_off(), PAGE, "{kind:?}: the place is kept");
            app.feed_input(b"\x0bhistory\r");
            assert!(app.pixel_active() && !app.palette_open());
            let text = super::super::frame_text(&mut app, 120, 34);
            assert!(text.contains("said-10"), "{kind:?}: {text}");
        }
        // The screen's own picture opens at the newest line when the player comes back to it.
        let mut app = flying_app(|_| {});
        app.scroll_off = 20;
        app.feed_input(b"1");
        app.feed_input(b"0");
        assert!(app.pixel_active());
        assert_eq!(app.scroll_off(), 0);
    }

    /// B-376: a step held in the station walk ends when the walk loses the keys, for its release
    /// then goes to the chat line, a window or another screen.
    #[test]
    fn a_held_step_ends_when_the_walk_loses_the_keys() {
        let walking = |app: &TuiApp| {
            // Later than the last step still counts for: only a held key is left.
            let later = Instant::now() + std::time::Duration::from_secs(2);
            app.port_walk.avatar_posture_badge(later) == "Walking"
        };
        let esc = &b"\x1b"[..];
        let ways: [(&[u8], &[&[u8]]); 6] = [
            (b"\"", &[esc]),
            (b"\x0b", &[esc, esc]),
            (b"?", &[esc]),
            (b"\x1b[24~", &[b"\x1b[24~"]),
            (b"3", &[b"1", b"\x07"]),
            (b"\x07", &[b"\x07"]),
        ];
        for (away, back) in ways {
            let mut app = walking_app();
            let mut r = InputResult::default();
            app.handle_key(Key::Char('w'), &mut r);
            app.handle_key(Key::CharRepeat('w'), &mut r);
            assert!(walking(&app), "held");
            app.feed_input(away);
            app.handle_key(Key::CharRelease('w'), &mut r);
            for keys in back {
                app.feed_input(keys);
            }
            assert!(app.pixel_active() && app.mode() == Mode::Nav, "{away:?}");
            assert_eq!(app.pixel_kind(), PictureKind::StationWalk);
            assert!(!walking(&app), "{away:?}");
        }
    }

    /// B-363: the palette names the keys that jump between highlights.
    #[test]
    fn the_replay_palette_names_its_highlight_keys() {
        let mut app = picture_app();
        app.feed_input(b"\x0bhighlight");
        let palette = app.palette.as_ref().expect("the palette");
        let detail = |label: &str| {
            let entry = palette.entries.iter().find(|e| e.label == label);
            entry.map(|e| e.detail.clone())
        };
        assert_eq!(
            detail("[Replay] Next Combat Highlight").as_deref(),
            Some("n")
        );
        assert_eq!(
            detail("[Replay] Prev Combat Highlight").as_deref(),
            Some("N")
        );
    }

    /// B-365: `/mouse`, the desks and the offer keys are named where a player looks.
    #[test]
    fn the_help_and_the_palette_name_the_mouse_the_desks_and_the_offers() {
        let mut app = app();
        app.feed_input(b"\x0bmouse");
        let palette = app.palette.as_ref().expect("the palette");
        assert!(palette.entries.iter().any(|e| e.insert == "/mouse"));
        // The palette closes, then the box.
        app.feed_input(b"\x1b");
        app.feed_input(b"\x1b");
        let r = app.feed_input(b"?");
        assert!(r.submit.is_empty() && app.help);
        let help = super::super::frame_text(&mut app, 120, 34);
        for said in [
            "F11 quests",
            "F12 World Affairs",
            "^B Squad desk",
            "^F your avatar's look",
            "^Y first offer to the box",
            "Alt+Shift+X clears offers",
            "/mouse on or off",
        ] {
            assert!(help.contains(said), "{said}: {help}");
        }
    }

    /// B-366: below the width floor nothing is drawn to click on, so a click does nothing.
    #[test]
    fn a_click_below_the_width_floor_hits_nothing() {
        let mut app = app();
        let OutputEvent::Room(mut room) = room_with_exits() else {
            unreachable!()
        };
        let atlas = serde_json::json!({ "entry": "room.c04_concourse", "venue": "ceres" });
        room.ambient.insert("atlas".into(), atlas);
        app.apply_event(&OutputEvent::Room(room));
        app.apply_event(&offered("+passage/board #801"));
        let _ = super::super::frame_text(&mut app, 140, 34);
        let cell = |row: &Rect, col: u16| (row.y, col);
        let (row, tabs) = app.last_tab_hits.clone().expect("the tab strip");
        let tab = tabs.iter().find(|(_, _, id)| *id == ScreenId(3));
        let mut cells = vec![cell(&row, tab.expect("the mail tab").0)];
        let (row, offers) = app.last_offer_bar_hits.clone().expect("the offer bar");
        cells.push(cell(&row, offers[0].0));
        let (row, slots) = app.last_action_bar_hits.clone().expect("the action bar");
        cells.extend(slots.iter().map(|slot| cell(&row, slot.0)));

        let _ = super::super::frame_text(&mut app, 100, 34);
        for (row, col) in cells {
            let click = format!("\x1b[<0;{};{}M", col + 1, row + 1);
            let r = app.feed_input(click.as_bytes());
            assert_eq!((r.submit.len(), r.queries.len()), (0, 0));
            assert_eq!((app.active, app.mode()), (ScreenId(1), Mode::Nav));
            assert!(!app.port_walk.drawer_open() && !app.has_modal_overlay());
        }
    }
}
